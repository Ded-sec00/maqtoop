begin;

create view catalog.local_pos_product as
select a.submission_id, a.option_index, st.id as stock_id, st.branch_id, st.sku_id,
       sku.name as title, a.sale_amount, c.merchant_id,
       r.content->'warrantyOptions'->a.option_index as warranty
  from catalog.submission_publication pub
  join catalog.submission d on d.id = pub.submission_id and d.current_revision = pub.published_revision
  join catalog.warranty_approval a
    on a.submission_id = pub.submission_id and a.revision_number = pub.published_revision
  join catalog.submission_revision r
    on r.submission_id = a.submission_id and r.revision_number = a.revision_number
  join catalog.warranty_commitment c on c.submission_id = a.submission_id
       and c.revision_number = a.revision_number and c.option_index = a.option_index
  join purchase.offer o on o.id = c.offer_id
  join purchase.stock st on st.id = o.stock_id and st.sku_id = pub.sku_id
  join purchase.sku sku on sku.id = st.sku_id;

create function catalog.local_pos_invoice(s catalog.pos_sale) returns jsonb
language sql stable set search_path = pg_catalog, pg_temp as $$
    select jsonb_build_object(
        'id', s.id::text, 'branchId', s.branch_id::text, 'merchantId', s.merchant_id::text,
        'title', s.title, 'quantity', s.quantity, 'unitAmount', s.unit_amount::text,
        'total', (s.quantity * s.unit_amount)::text, 'createdAt', s.created_at
    )
$$;

create function purchase_api.local_pos_read(operation text, token_hash text) returns jsonb
language plpgsql security definer set search_path = pg_catalog, pg_temp as $$
declare p purchase_api.principal; items jsonb;
begin
    p := purchase_api.http_actor(token_hash, case operation when 'admin/pos-list' then 'admin' else 'merchant' end, true);
    if operation = 'merchant/pos-products' then
        select jsonb_agg(x.item order by x.title, x.submission_id, x.option_index) into items
          from (
            select distinct v.title, v.submission_id, v.option_index, jsonb_build_object(
                'submissionId', v.submission_id, 'optionIndex', v.option_index, 'title', v.title,
                'branchId', v.branch_id::text, 'unitAmount', v.sale_amount::text,
                'available', st.on_hand - st.held - st.allocated,
                'duration', v.warranty->>'duration', 'unit', v.warranty->>'unit'
            ) as item
              from catalog.local_pos_product v
              join purchase.stock st on st.id = v.stock_id
              join purchase_api.principal_branch pb on pb.login = p.login and pb.branch_id = v.branch_id and pb.active
             where v.merchant_id = p.merchant_id and st.on_hand > st.held + st.allocated
          ) x;
    elsif operation in ('merchant/pos-list', 'admin/pos-list') then
        select jsonb_agg(catalog.local_pos_invoice(s) order by s.created_at desc, s.id) into items
          from catalog.pos_sale s
         where p.actor = 'admin' or (s.merchant_id = p.merchant_id and exists (
                   select from purchase_api.principal_branch pb
                    where pb.login = p.login and pb.branch_id = s.branch_id and pb.active
               ));
    else
        raise exception 'INVALID_INPUT' using errcode = '22023';
    end if;
    return jsonb_build_object('items', coalesce(items, '[]'::jsonb));
end $$;

create function purchase_api.local_pos_sell(data jsonb, token_hash text, request_key text, fingerprint text)
returns table(status integer, body jsonb)
language plpgsql security definer set search_path = pg_catalog, pg_temp as $$
declare
    p purchase_api.principal;
    saved catalog.request_result;
    product catalog.local_pos_product;
    invoice catalog.pos_sale;
    bid bigint;
    units integer;
    answer jsonb;
    sold boolean;
begin
    if jsonb_typeof(data) is distinct from 'object'
       or data - array['branchId', 'submissionId', 'optionIndex', 'quantity'] <> '{}'::jsonb
       or coalesce(data->>'branchId', '') !~ '^[1-9][0-9]{0,18}$'
       or coalesce(data->>'submissionId', '') !~* '^[a-f0-9]{8}(-[a-f0-9]{4}){3}-[a-f0-9]{12}$'
       or coalesce(data->>'quantity', '') !~ '^[1-9][0-9]{0,8}$'
       or coalesce(data->>'optionIndex', '') !~ '^([0-9]|1[01])$'
       or coalesce(request_key, '') !~ '^[A-Za-z0-9:._-]{1,200}$'
       or coalesce(fingerprint, '') !~ '^[a-f0-9]{64}$' then
        raise exception 'INVALID_INPUT' using errcode = '22023';
    end if;
    bid := (data->>'branchId')::bigint;
    units := (data->>'quantity')::integer;
    p := purchase_api.http_actor(token_hash, 'merchant');
    perform catalog.branch_access(p, bid);
    perform pg_advisory_xact_lock(hashtextextended(p.login::text || '|local-pos|' || request_key, 0));
    select * into saved from catalog.request_result r
     where r.login = p.login and r.operation = 'local-pos/sell' and r.resource = 'pos'
       and r.request_key = local_pos_sell.request_key;
    if found then
        p := purchase_api.http_actor(token_hash, 'merchant', true);
        perform catalog.branch_access(p, bid, true);
        if saved.fingerprint <> fingerprint then raise exception 'IDEMPOTENCY_KEY_REUSED'; end if;
        return query select saved.status, saved.body;
        return;
    end if;

    select * into product from catalog.local_pos_product v
     where v.submission_id = (data->>'submissionId')::uuid
       and v.option_index = (data->>'optionIndex')::integer
       and v.branch_id = bid and v.merchant_id = p.merchant_id
     order by v.stock_id limit 1;
    if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;

    -- Checkout and POS both serialize on the physical stock row.
    update purchase.stock st set on_hand = st.on_hand - units
     where st.id = product.stock_id and st.on_hand - st.held - st.allocated >= units;
    sold := found;
    p := purchase_api.http_actor(token_hash, 'merchant', true);
    perform catalog.branch_access(p, bid, true);
    if not sold then
        raise exception 'OUT_OF_STOCK';
    end if;

    insert into catalog.pos_sale(merchant_id, branch_id, sku_id, title, quantity, unit_amount, created_by)
        values (p.merchant_id, bid, product.sku_id, product.title, units, product.sale_amount, p.login)
        returning * into invoice;
    answer := catalog.local_pos_invoice(invoice);
    insert into catalog.request_result(login, operation, resource, request_key, fingerprint, status, body)
        values (p.login, 'local-pos/sell', 'pos', request_key, fingerprint, 201, answer);
    insert into catalog.audit_event(actor, operation, resource, request_key)
        values (p.login, 'local-pos/sell', invoice.id::text, request_key);
    return query select 201, answer;
end $$;

revoke all on catalog.local_pos_product from public;
revoke all on function catalog.local_pos_invoice(catalog.pos_sale) from public;
revoke all on function purchase_api.local_pos_read(text, text) from public;
revoke all on function purchase_api.local_pos_sell(jsonb, text, text, text) from public;

commit;
