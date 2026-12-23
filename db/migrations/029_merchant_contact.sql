-- A11. Keep grants and all existing operations on the original entry points.
-- The agreement field is descriptive only. It never approves sales, credit or transfers.
begin;
create table catalog.merchant_contact(
    merchant_id bigint primary key references purchase.merchant(id),
    phone text check(phone ~ '^[+]?[0-9]{7,15}$'),
    city text check(length(btrim(city)) between 1 and 100),
    agreement_status text not null check(agreement_status in ('unspecified','pending','signed'))
);
revoke all on catalog.merchant_contact from public;

create or replace function purchase_api.admin_demo_write(operation text, data jsonb, token_hash text, request_key text, fingerprint text)
returns table(status integer, body jsonb) language plpgsql security definer
set search_path = pg_catalog, catalog, purchase, purchase_api, pg_temp as $$
declare actor purchase_api.principal; saved catalog.request_result;
 resource_key text; mid bigint; bid bigint; skuid bigint; stid bigint; offid bigint; cid bigint;
 new_login name; pool_name name; sub catalog.submission; bp catalog.branch_profile;
 km numeric; rate numeric; supply numeric; qty integer; ver integer;
 answer jsonb; result_status integer := 200;
begin
    actor := purchase_api.http_actor(token_hash, 'admin');
    if jsonb_typeof(data) is distinct from 'object' or request_key is null or request_key !~ '^[A-Za-z0-9:._-]{1,200}$'
       or fingerprint is null or fingerprint !~ '^[a-f0-9]{64}$' then
        raise exception 'INVALID_INPUT' using errcode = '22023';
    end if;
    resource_key := coalesce(data->>'id', data->>'merchantId', data->>'branchId', 'new');
    perform pg_advisory_xact_lock(hashtextextended(actor.login::text || '|admin_demo|' || operation || '|' || resource_key || '|' || request_key, 0));
    actor := purchase_api.http_actor(token_hash, 'admin', true);
    select * into saved from catalog.request_result r
     where r.login = actor.login and r.operation = admin_demo_write.operation
       and r.resource = resource_key and r.request_key = admin_demo_write.request_key;
    if found then
        if saved.fingerprint <> fingerprint then raise exception 'IDEMPOTENCY_KEY_REUSED'; end if;
        return query select saved.status, saved.body; return;
    end if;

    if operation = 'merchants/create' then
        if data - array['name','phone','city','agreementStatus'] <> '{}'::jsonb
           or jsonb_typeof(data->'name') is distinct from 'string'
           or length(btrim(data->>'name')) not between 1 and 200
           or (data ? 'phone' and (jsonb_typeof(data->'phone') is distinct from 'string'
               or data->>'phone' !~ '^[+]?[0-9]{7,15}$'))
           or (data ? 'city' and (jsonb_typeof(data->'city') is distinct from 'string'
               or length(btrim(data->>'city')) not between 1 and 100))
           or (data ? 'agreementStatus' and (jsonb_typeof(data->'agreementStatus') is distinct from 'string'
               or data->>'agreementStatus' not in ('unspecified','pending','signed'))) then
            raise exception 'INVALID_INPUT' using errcode = '22023';
        end if;
        mid := nextval('purchase.merchant_id_seq');
        insert into purchase.merchant(id, name) values (mid, btrim(data->>'name'));
        insert into catalog.merchant_contact(merchant_id, phone, city, agreement_status)
        values(mid, data->>'phone', btrim(data->>'city'), coalesce(data->>'agreementStatus','unspecified'));
        answer := jsonb_build_object('merchantId', mid::text, 'merchantName', btrim(data->>'name'));
        result_status := 201;

    elsif operation = 'branches/create' then
        if data - array['merchantId','name','city','isRestaurant','deliveryMode','codEnabled','codMaxRoadKm','operationsApproved','approvalNote'] <> '{}'::jsonb
           or jsonb_typeof(data->'merchantId') is distinct from 'string' or (data->>'merchantId') !~ '^[1-9][0-9]{0,18}$'
           or jsonb_typeof(data->'name') is distinct from 'string' or length(btrim(data->>'name')) not between 1 and 200 then
            raise exception 'INVALID_INPUT' using errcode = '22023';
        end if;
        mid := (data->>'merchantId')::bigint;
        perform 1 from purchase.merchant where id = mid for share;
        if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
        if data ? 'city' and (jsonb_typeof(data->'city') is distinct from 'string'
            or length(btrim(data->>'city')) not between 1 and 100) then
            raise exception 'INVALID_INPUT' using errcode = '22023';
        end if;
        bid := nextval('purchase.branch_id_seq');
        insert into purchase.branch(id, merchant_id) values (bid, mid);
        insert into catalog.branch_profile(branch_id, name, city, is_restaurant, delivery_mode, cod_enabled, cod_max_road_km, operations_approved, approval_note)
        values (
            bid,
            btrim(data->>'name'),
            coalesce(nullif(btrim(data->>'city'), ''), 'Sanaa'),
            coalesce((data->>'isRestaurant')::boolean, false),
            coalesce(nullif(data->>'deliveryMode', ''), 'maqtoop'),
            coalesce((data->>'codEnabled')::boolean, false),
            coalesce((data->>'codMaxRoadKm')::numeric, 5.00),
            coalesce((data->>'operationsApproved')::boolean, false),
            coalesce(data->>'approvalNote', '')
        );
        answer := jsonb_build_object('branchId', bid::text, 'merchantId', mid::text, 'displayName', btrim(data->>'name'));
        result_status := 201;

    elsif operation = 'branches/delivery-policy' then
        if data - array['branchId','expectedVersion','deliveryMode','codEnabled','codMaxRoadKm','operationsApproved','approvalNote'] <> '{}'::jsonb
           or (data->>'branchId') !~ '^[1-9][0-9]{0,18}$'
           or jsonb_typeof(data->'expectedVersion') is distinct from 'number'
           or (data->>'deliveryMode') not in ('self','maqtoop') then
            raise exception 'INVALID_INPUT' using errcode = '22023';
        end if;
        bid := (data->>'branchId')::bigint;
        perform 1 from purchase.branch where id = bid for update;
        if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
        select * into bp from catalog.branch_profile where branch_id = bid for update;
        if not found then
            insert into catalog.branch_profile(branch_id, name) values (bid, 'الفرع ' || bid::text) returning * into bp;
        end if;
        if (data->>'expectedVersion')::integer <> bp.version then raise exception 'BRANCH_VERSION_CONFLICT'; end if;
        km := (data->>'codMaxRoadKm')::numeric;
        if km <= 0 or km > 8 then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
        if km > 5 and not coalesce((data->>'operationsApproved')::boolean, false) then
            raise exception 'OPERATIONS_APPROVAL_REQUIRED' using errcode = '22023';
        end if;
        if coalesce((data->>'codEnabled')::boolean, false) and bp.city <> 'Sanaa' then
            raise exception 'COD_ONLY_SANAA' using errcode = '22023';
        end if;
        update catalog.branch_profile
           set delivery_mode = data->>'deliveryMode',
               cod_enabled = coalesce((data->>'codEnabled')::boolean, false),
               cod_max_road_km = km,
               operations_approved = coalesce((data->>'operationsApproved')::boolean, false),
               approval_note = coalesce(data->>'approvalNote', ''),
               version = bp.version + 1,
               updated_at = clock_timestamp()
         where branch_id = bid;
        answer := jsonb_build_object('branchId', bid::text, 'deliveryMode', data->>'deliveryMode',
            'codEnabled', coalesce((data->>'codEnabled')::boolean, false),
            'codMaxRoadKm', km::text, 'version', bp.version + 1);

    elsif operation = 'identities/create' then
        if (data->>'actor') not in ('admin','merchant','customer','courier')
           or jsonb_typeof(data->'displayName') is distinct from 'string' or length(btrim(data->>'displayName')) not between 1 and 200 then
            raise exception 'INVALID_INPUT' using errcode = '22023';
        end if;
        pool_name := ('mq_demo_' || (data->>'actor'))::name;
        if not exists(select from purchase_api.principal pr where pr.login = pool_name and pr.active and pr.actor = (data->>'actor')) then
            raise exception 'DEMO_POOL_NOT_CONFIGURED';
        end if;
        if (data->>'actor') = 'merchant' then
            if (data->>'merchantId') !~ '^[1-9][0-9]{0,18}$' then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
            mid := (data->>'merchantId')::bigint;
            perform 1 from purchase.merchant where id = mid for share;
            if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
            cid := null;
        elsif (data->>'actor') = 'customer' then
            mid := null;
            cid := nextval('purchase_api.customer_id_seq');
            insert into purchase_api.delivery_address(id, customer_id, city, label)
            values (nextval('purchase_api.delivery_address_id_seq'), cid, 'Sanaa', coalesce(nullif(btrim(data->>'addressLabel'), ''), 'صنعاء - عنوان افتراضي'));
        else
            mid := null; cid := null;
        end if;
        new_login := ('acct_' || replace(gen_random_uuid()::text, '-', ''))::name;
        insert into purchase_api.principal(login, actor, active, customer_id, merchant_id, pool_login, display_name)
        values (new_login, data->>'actor', true, cid, mid, pool_name, btrim(data->>'displayName'));
        answer := (select jsonb_build_object('identityId', p.identity_id::text, 'actor', p.actor,
            'merchantId', p.merchant_id::text, 'customerId', p.customer_id::text, 'displayName', p.display_name)
          from purchase_api.principal p where p.login = new_login);
        result_status := 201;

    elsif operation = 'skus/create' then
        if data - array['name'] <> '{}'::jsonb or jsonb_typeof(data->'name') is distinct from 'string'
           or length(btrim(data->>'name')) not between 1 and 200 then
            raise exception 'INVALID_INPUT' using errcode = '22023';
        end if;
        skuid := nextval('purchase.sku_id_seq');
        insert into purchase.sku(id, name) values (skuid, btrim(data->>'name'));
        answer := jsonb_build_object('skuId', skuid::text, 'name', btrim(data->>'name'));
        result_status := 201;

    elsif operation = 'offers/create' then
        bid := (data->>'branchId')::bigint;
        skuid := (data->>'skuId')::bigint;
        qty := (data->>'onHand')::integer;
        supply := (data->>'supplyAmount')::numeric;
        rate := (data->>'commissionRate')::numeric;
        if qty < 0 or supply <= 0 or rate < 0 or rate > 1 then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
        perform 1 from purchase.branch where id = bid for share;
        if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
        perform 1 from purchase.sku where id = skuid for share;
        if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
        select id into stid from purchase.stock where branch_id = bid and sku_id = skuid for update;
        if not found then
            stid := nextval('purchase.stock_id_seq');
            insert into purchase.stock(id, branch_id, sku_id, on_hand) values (stid, bid, skuid, qty);
        else
            update purchase.stock set on_hand = qty where id = stid and qty >= held + allocated;
            if not found then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
        end if;
        offid := nextval('purchase.offer_id_seq');
        insert into purchase.offer(id, stock_id, supply_yer, rate) values (offid, stid, supply, rate);
        answer := jsonb_build_object('offerId', offid::text, 'stockId', stid::text, 'branchId', bid::text, 'skuId', skuid::text,
            'onHand', qty, 'supplyAmount', supply::text, 'commissionRate', rate::text);
        result_status := 201;

    elsif operation = 'review/product-link' then
        select * into sub from catalog.submission where id = (data->>'id')::uuid for update;
        if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
        if sub.version <> (data->>'expectedVersion')::integer then raise exception 'CATALOG_VERSION_CONFLICT'; end if;
        if sub.state <> 'pending_review' or sub.current_revision <> (data->>'expectedRevision')::integer then
            raise exception 'CATALOG_STATE_CONFLICT';
        end if;
        skuid := (data->>'skuId')::bigint;
        perform 1 from purchase.sku where id = skuid for share;
        if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
        insert into catalog.warranty_product_revision(submission_id, revision_number, sku_id)
        values (sub.id, sub.current_revision, skuid) on conflict do nothing;
        if not found then raise exception 'CATALOG_STATE_CONFLICT'; end if;
        update catalog.submission set version = sub.version + 1 where id = sub.id;
        answer := catalog.submission_json(sub.id);

    elsif operation = 'review/warranty-commitment' then
        if data - array['id','expectedVersion','expectedRevision','optionIndex','offerId','merchantId','agreementRef'] <> '{}'::jsonb
           or (data->>'optionIndex') !~ '^([0-9]|1[01])$'
           or (data->>'offerId') !~ '^[1-9][0-9]{0,18}$'
           or (data->>'merchantId') !~ '^[1-9][0-9]{0,18}$'
           or jsonb_typeof(data->'agreementRef') is distinct from 'string'
           or length(data->>'agreementRef') > 200 or (data->>'agreementRef') !~ '[^[:space:]]' then
            raise exception 'INVALID_INPUT' using errcode = '22023';
        end if;
        select * into sub from catalog.submission where id = (data->>'id')::uuid for update;
        if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
        if sub.version <> (data->>'expectedVersion')::integer then raise exception 'CATALOG_VERSION_CONFLICT'; end if;
        if sub.state <> 'pending_review' or sub.current_revision <> (data->>'expectedRevision')::integer then
            raise exception 'CATALOG_STATE_CONFLICT';
        end if;
        insert into catalog.warranty_commitment(submission_id, revision_number, option_index, offer_id, merchant_id, agreement_ref, reviewer)
        values (sub.id, sub.current_revision, (data->>'optionIndex')::integer, (data->>'offerId')::bigint,
            (data->>'merchantId')::bigint, btrim(data->>'agreementRef'), actor.login)
        on conflict on constraint warranty_commitment_pkey do nothing;
        if not found then raise exception 'CATALOG_STATE_CONFLICT'; end if;
        update catalog.submission set version = sub.version + 1 where id = sub.id;
        answer := catalog.submission_json(sub.id);

    elsif operation = 'review/publish' then
        if data - array['id','expectedVersion','expectedRevision'] <> '{}'::jsonb
           or jsonb_typeof(data->'expectedVersion') is distinct from 'number'
           or jsonb_typeof(data->'expectedRevision') is distinct from 'number' then
            raise exception 'INVALID_INPUT' using errcode = '22023';
        end if;
        select * into sub from catalog.submission where id = (data->>'id')::uuid for update;
        if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
        if sub.version <> (data->>'expectedVersion')::integer then raise exception 'CATALOG_VERSION_CONFLICT'; end if;
        if sub.state <> 'pending_review' or sub.current_revision <> (data->>'expectedRevision')::integer then
            raise exception 'CATALOG_STATE_CONFLICT';
        end if;
        select sku_id into skuid from catalog.warranty_product_revision
         where submission_id = sub.id and revision_number = sub.current_revision;
        if not found or not exists(
            select from catalog.warranty_approval a
            join catalog.warranty_commitment c using (submission_id, revision_number, option_index)
            join purchase.offer o on o.id = c.offer_id
            join purchase.stock s on s.id = o.stock_id and s.sku_id = skuid
            where a.submission_id = sub.id and a.revision_number = sub.current_revision
              and s.on_hand > s.held + s.allocated
        ) then
            raise exception 'CATALOG_POLICY_NOT_CONFIGURED';
        end if;
        insert into purchase_api.eligible_offer(offer_id)
        select distinct c.offer_id
          from catalog.warranty_approval a
          join catalog.warranty_commitment c using (submission_id, revision_number, option_index)
         where a.submission_id = sub.id and a.revision_number = sub.current_revision
        on conflict do nothing;
        insert into catalog.submission_publication(submission_id, sku_id, published_revision, approved_by)
        values (sub.id, skuid, sub.current_revision, actor.login) on conflict do nothing;
        if not found then raise exception 'CATALOG_STATE_CONFLICT'; end if;
        update catalog.submission set version = sub.version + 1 where id = sub.id;
        answer := catalog.submission_json(sub.id);
    else
        raise exception 'UNKNOWN_OPERATION' using errcode = '22023';
    end if;

    ver := case when answer ? 'version' then (answer->>'version')::integer else null end;
    insert into catalog.audit_event(actor, operation, resource, from_version, to_version, request_key)
    values (actor.login, operation, resource_key, null, ver, request_key);
    insert into catalog.request_result(login, operation, resource, request_key, fingerprint, status, body)
    values (actor.login, operation, resource_key, request_key, fingerprint, result_status, answer);
    return query select result_status, answer;
end $$;

create or replace function purchase_api.catalog_options(operation text, data jsonb, token_hash text) returns jsonb
language plpgsql security definer set search_path=pg_catalog,catalog,purchase_api,pg_temp as $$
declare p purchase_api.principal; required_role text; query_text text; page_size integer; after_id bigint := 0;
 mid bigint; row_id bigint; locked_ids bigint[] := '{}'; items jsonb; more boolean; key_name text;
begin
    if operation = 'options/merchant-branches' then required_role := 'merchant';
    elsif operation in ('options/merchants','options/admin-branches') then required_role := 'admin';
    else raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
    p := purchase_api.http_actor(token_hash, required_role);
    if jsonb_typeof(data) is distinct from 'object' or data - array['q','limit','cursor','merchantId'] <> '{}'::jsonb
       or jsonb_typeof(data->'q') is distinct from 'string' or length(data->>'q') > 100
       or jsonb_typeof(data->'limit') is distinct from 'number' or (data->>'limit') !~ '^[1-9][0-9]{0,2}$' then
        raise exception 'INVALID_INPUT' using errcode = '22023';
    end if;
    query_text := data->>'q'; page_size := (data->>'limit')::integer;
    if page_size > 100 or (operation = 'options/admin-branches' and not data ? 'merchantId')
       or (operation <> 'options/admin-branches' and data ? 'merchantId') then
        raise exception 'INVALID_INPUT' using errcode = '22023';
    end if;
    foreach key_name in array array['cursor','merchantId'] loop
        if data ? key_name and (jsonb_typeof(data->key_name) is distinct from 'string' or (data->>key_name) !~ '^[1-9][0-9]{0,18}$') then
            raise exception 'INVALID_INPUT' using errcode = '22023';
        end if;
    end loop;
    after_id := coalesce((data->>'cursor')::bigint, 0); mid := (data->>'merchantId')::bigint;
    if operation = 'options/merchant-branches' then
        for row_id in select b.id from purchase.branch b left join catalog.branch_profile bp on bp.branch_id = b.id
         where b.merchant_id = p.merchant_id and b.id > after_id
           and (query_text = '' or strpos(lower(coalesce(bp.name, 'الفرع ' || b.id::text)), lower(query_text)) > 0)
           and exists(select from purchase_api.principal_branch g where g.login = p.login and g.branch_id = b.id and g.active)
         order by b.id for share of b loop
            perform 1 from purchase_api.principal_branch g where g.login = p.login and g.branch_id = row_id and g.active for share;
            if found then locked_ids := array_append(locked_ids, row_id); end if;
        end loop;
    elsif operation = 'options/merchants' then
        for row_id in select m.id from purchase.merchant m where m.id > after_id
           and (query_text = '' or strpos(lower(m.name), lower(query_text)) > 0)
         order by m.id limit page_size + 1 for share loop
            locked_ids := array_append(locked_ids, row_id);
        end loop;
    else
        perform 1 from purchase.merchant where id = mid for share;
        if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
        for row_id in select b.id from purchase.branch b left join catalog.branch_profile bp on bp.branch_id = b.id
         where b.merchant_id = mid and b.id > after_id
           and (query_text = '' or strpos(lower(coalesce(bp.name, 'الفرع ' || b.id::text)), lower(query_text)) > 0)
         order by b.id limit page_size + 1 for share of b loop
            locked_ids := array_append(locked_ids, row_id);
        end loop;
    end if;
    p := purchase_api.http_actor(token_hash, required_role, true);
    if operation = 'options/merchants' then
        select coalesce(jsonb_agg(jsonb_build_object('merchantId', x.id::text, 'merchantName', x.name,
            'phone', x.phone, 'city', x.city, 'agreementStatus', coalesce(x.agreement_status,'unspecified')) order by x.id), '[]'::jsonb)
          into items from (select m.id, m.name, c.phone, c.city, c.agreement_status
            from purchase.merchant m left join catalog.merchant_contact c on c.merchant_id=m.id
            where m.id = any(locked_ids) order by m.id limit page_size + 1) x;
    else
        select coalesce(jsonb_agg(
            jsonb_build_object(
                'branchId', x.id::text,
                'displayName', coalesce(x.branch_name, 'الفرع ' || x.id::text)
            ) || case when required_role = 'admin' then jsonb_build_object(
                'merchantId', x.merchant_id::text,
                'city', coalesce(x.city, 'Sanaa'),
                'deliveryMode', coalesce(x.delivery_mode, 'maqtoop'),
                'codEnabled', coalesce(x.cod_enabled, false),
                'codMaxRoadKm', coalesce(x.cod_max_road_km, 5.00)::text,
                'version', coalesce(x.profile_version, 1)
            ) else '{}'::jsonb end
            order by x.id
        ), '[]'::jsonb) into items
        from (
            select b.id, b.merchant_id, bp.name as branch_name, bp.city, bp.delivery_mode, bp.cod_enabled, bp.cod_max_road_km, bp.version as profile_version
              from purchase.branch b
              left join catalog.branch_profile bp on bp.branch_id = b.id
             where b.id = any(locked_ids) and b.merchant_id = case when required_role = 'merchant' then p.merchant_id else mid end
             order by b.id limit page_size + 1
        ) x;
    end if;
    more := jsonb_array_length(items) > page_size;
    if more then items := items - page_size; end if;
    return jsonb_build_object(
        'items', items,
        'hasMore', more,
        'nextCursor', case when more then items->(page_size - 1)->>(case when operation = 'options/merchants' then 'merchantId' else 'branchId' end) else null end,
        'publicationEnabled', false
    );
end $$;
commit;
