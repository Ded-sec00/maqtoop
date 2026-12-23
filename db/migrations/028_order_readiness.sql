-- Preserve the entry point and grants from 014. Only the admin/orders projection gains branch readiness.
begin;
create or replace function purchase_api.demo_ops_read(operation text, data jsonb, token_hash text) returns jsonb
language plpgsql security definer set search_path=pg_catalog,purchase_api,catalog,purchase,pg_temp as $$
declare p purchase_api.principal; answer jsonb; sub catalog.submission; img catalog.media_asset;
begin
 if operation = 'customer/catalog' then
  p := purchase_api.http_actor(token_hash, 'customer');
  select jsonb_build_object('items', coalesce(jsonb_agg(item order by item->>'approvedAt' desc), '[]'::jsonb)) into answer
  from (
    select jsonb_build_object(
      'submissionId', sp.submission_id::text,
      'skuId', sp.sku_id::text,
      'skuName', sk.name,
      'title', coalesce(rev.content->>'suggestedTitle', sk.name),
      'brand', rev.content->>'brand',
      'model', rev.content->>'model',
      'color', rev.content->>'color',
      'storageGb', rev.content->'storageGb',
      'ramGb', rev.content->'ramGb',
      'description', rev.content->>'description',
      'mediaIds', coalesce(rev.content->'mediaAssetIds', '[]'::jsonb),
      'approvedAt', sp.approved_at,
      'availableStock', coalesce((
        select sum(greatest(st.on_hand - st.held - st.allocated, 0))
          from catalog.warranty_commitment c
          join purchase.offer o on o.id = c.offer_id
          join purchase.stock st on st.id = o.stock_id and st.sku_id = sp.sku_id
         where c.submission_id = sp.submission_id and c.revision_number = sp.published_revision
      ), 0),
      'codEligible', coalesce((
        select bool_or(bp.cod_enabled)
          from catalog.warranty_commitment c
          join purchase.offer o on o.id = c.offer_id
          join purchase.stock st on st.id = o.stock_id and st.sku_id = sp.sku_id
          join catalog.branch_profile bp on bp.branch_id = st.branch_id
         where c.submission_id = sp.submission_id and c.revision_number = sp.published_revision
      ), false),
      'isRestaurant', coalesce((
        select bool_or(bp.is_restaurant)
          from catalog.warranty_commitment c
          join purchase.offer o on o.id = c.offer_id
          join purchase.stock st on st.id = o.stock_id and st.sku_id = sp.sku_id
          join catalog.branch_profile bp on bp.branch_id = st.branch_id
         where c.submission_id = sp.submission_id and c.revision_number = sp.published_revision
      ), false),
      'codMaxRoadKm', coalesce((
        select max(case when bp.operations_approved then bp.cod_max_road_km else 5.00 end)
          from catalog.warranty_commitment c
          join purchase.offer o on o.id = c.offer_id
          join purchase.stock st on st.id = o.stock_id and st.sku_id = sp.sku_id
          join catalog.branch_profile bp on bp.branch_id = st.branch_id
         where c.submission_id = sp.submission_id and c.revision_number = sp.published_revision and bp.cod_enabled
      ), 5.00),
      'warrantyOptions', coalesce((
        select jsonb_agg(jsonb_build_object(
          'optionIndex', a.option_index,
          'saleAmount', a.sale_amount::text,
          'duration', (rev.content->'warrantyOptions'->a.option_index)->'duration',
          'unit', (rev.content->'warrantyOptions'->a.option_index)->>'unit',
          'guarantorKind', (rev.content->'warrantyOptions'->a.option_index)->>'guarantorKind',
          'guarantorName', (rev.content->'warrantyOptions'->a.option_index)->>'guarantorName',
          'coverage', (rev.content->'warrantyOptions'->a.option_index)->>'coverage',
          'exclusions', (rev.content->'warrantyOptions'->a.option_index)->>'exclusions',
          'claimProcedure', (rev.content->'warrantyOptions'->a.option_index)->>'claimProcedure',
          'startTerms', (rev.content->'warrantyOptions'->a.option_index)->>'startTerms',
          'replacementTerms', (rev.content->'warrantyOptions'->a.option_index)->>'replacementTerms'
        ) order by a.option_index)
          from catalog.warranty_approval a
         where a.submission_id = sp.submission_id and a.revision_number = sp.published_revision
           and exists(
             select from catalog.warranty_commitment c
              where c.submission_id = a.submission_id and c.revision_number = a.revision_number and c.option_index = a.option_index
           )
      ), '[]'::jsonb)
    ) as item
      from catalog.submission_publication sp
      join purchase.sku sk on sk.id = sp.sku_id
      join catalog.submission_revision rev
        on rev.submission_id = sp.submission_id and rev.revision_number = sp.published_revision
  ) rows;
  return answer;

 elsif operation = 'customer/media' then
  p := purchase_api.http_actor(token_hash, 'customer');
  select m.* into img
    from catalog.media_asset m
    join catalog.submission_publication sp on true
    join catalog.submission_revision r on r.submission_id = sp.submission_id and r.revision_number = sp.published_revision
   where m.id = (data->>'assetId')::uuid
     and sp.sku_id = (data->>'skuId')::bigint
     and r.content->'mediaAssetIds' ? m.id::text
   limit 1;
  if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
  return jsonb_build_object('contentType', img.content_type, 'bytes', encode(img.content, 'base64'));

 elsif operation = 'customer/addresses' then
  p := purchase_api.http_actor(token_hash, 'customer');
  select jsonb_build_object('items', coalesce(jsonb_agg(jsonb_build_object(
    'addressId', a.id::text, 'city', a.city, 'label', a.label, 'roadDistanceKm', a.road_distance_km
  ) order by a.id), '[]'::jsonb)) into answer
    from purchase_api.delivery_address a where a.customer_id = p.customer_id;
  return answer;

 elsif operation = 'customer/orders' then
  p := purchase_api.http_actor(token_hash, 'customer');
  select jsonb_build_object('items', coalesce(jsonb_agg(jsonb_build_object(
    'orderId', po.id::text,
    'skuId', st.sku_id::text,
    'skuName', sk.name,
    'amount', oi.price::text,
    'paymentMethod', coalesce(qa.payment_method, 'prepaid'),
    'pickedUp', exists(select from purchase.handoff h where h.order_id = po.id and h.kind = 'pickup'),
    'delivered', exists(select from purchase.handoff h where h.order_id = po.id and h.kind = 'delivered'),
    'deliveryCode', dc.delivery_code,
    'warrantyCards', coalesce((
      select jsonb_agg(jsonb_build_object(
        'cardId', wc.id::text, 'serialNumber', wc.serial_number, 'duration', wc.duration, 'unit', wc.unit,
        'guarantorName', wc.guarantor_name, 'coverage', wc.coverage, 'status', wc.status, 'agreementRef', wc.agreement_ref
      ) order by wc.unit_index) from purchase_api.warranty_card wc where wc.order_id = po.id
    ), '[]'::jsonb),
    'tipYer', (select ct.amount_yer::text from purchase_api.courier_tip ct where ct.order_id = po.id)
  ) order by po.id desc), '[]'::jsonb)) into answer
    from purchase.purchase_order po
    join purchase.order_item oi on oi.order_id = po.id
    join purchase.stock st on st.id = oi.stock_id
    join purchase.sku sk on sk.id = st.sku_id
    left join purchase_api.quote_address qa on qa.quote_id = po.id
    left join purchase_api.order_demo_codes dc on dc.order_id = po.id
   where po.customer_id = p.customer_id;
  return answer;

 elsif operation = 'courier/orders' then
  p := purchase_api.http_actor(token_hash, 'courier');
  select jsonb_build_object('items', coalesce(jsonb_agg(jsonb_build_object(
    'orderId', ca.order_id::text,
    'skuName', sk.name,
    'branchName', coalesce(bp.name, 'الفرع ' || st.branch_id::text),
    'city', da.city,
    'destination', da.label,
    'roadDistanceKm', da.road_distance_km,
    'paymentMethod', coalesce(qa.payment_method, 'prepaid'),
    'codDueYer', coalesce(cc.amount_yer, 0)::text,
    'codCollected', coalesce(cc.collected, false),
    'pickedUp', exists(select from purchase.handoff h where h.order_id = ca.order_id and h.kind = 'pickup'),
    'delivered', exists(select from purchase.handoff h where h.order_id = ca.order_id and h.kind = 'delivered')
  ) order by ca.order_id desc), '[]'::jsonb)) into answer
    from purchase_api.courier_assignment ca
    join purchase.order_item oi on oi.order_id = ca.order_id
    join purchase.stock st on st.id = oi.stock_id
    join purchase.sku sk on sk.id = st.sku_id
    join purchase_api.quote_address qa on qa.quote_id = ca.order_id
    join purchase_api.delivery_address da on da.id = qa.address_id
    left join catalog.branch_profile bp on bp.branch_id = st.branch_id
    left join purchase_api.courier_custody cc on cc.order_id = ca.order_id
   where ca.courier_login = p.login;
  return answer;

 elsif operation = 'merchant/orders' then
  p := purchase_api.http_actor(token_hash, 'merchant');
  select jsonb_build_object('items', coalesce(jsonb_agg(jsonb_build_object(
    'orderId', ms.order_id::text,
    'branchId', st.branch_id::text,
    'branchName', coalesce(bp.name, 'الفرع ' || st.branch_id::text),
    'skuName', sk.name,
    'price', oi.price::text,
    'supply', oi.supply::text,
    'fee', oi.fee::text,
    'payable', py.amount::text,
    'paymentMethod', coalesce(qa.payment_method, 'prepaid'),
    'pickedUp', exists(select from purchase.handoff h where h.order_id = ms.order_id and h.kind = 'pickup'),
    'delivered', exists(select from purchase.handoff h where h.order_id = ms.order_id and h.kind = 'delivered'),
    'pickupCode', dc.pickup_code
  ) order by ms.order_id desc), '[]'::jsonb)) into answer
    from purchase.merchant_share ms
    join purchase.order_item oi on oi.order_id = ms.order_id
    join purchase.stock st on st.id = oi.stock_id
    join purchase.sku sk on sk.id = st.sku_id
    left join catalog.branch_profile bp on bp.branch_id = st.branch_id
    left join purchase.payable py on py.order_id = ms.order_id
    left join purchase_api.quote_address qa on qa.quote_id = ms.order_id
    left join purchase_api.order_demo_codes dc on dc.order_id = ms.order_id
   where ms.merchant_id = p.merchant_id;
  return answer;

 elsif operation in ('merchant/pos-list','merchant/batches-list') then
  p := purchase_api.http_actor(token_hash, 'merchant');
  if operation = 'merchant/pos-list' then
   select jsonb_build_object('items', coalesce(jsonb_agg(jsonb_build_object(
     'id', ps.id::text, 'branchId', ps.branch_id::text, 'title', ps.title,
     'quantity', ps.quantity, 'unitAmount', ps.unit_amount::text, 'createdAt', ps.created_at
   ) order by ps.created_at desc), '[]'::jsonb)) into answer
     from catalog.pos_sale ps where ps.merchant_id = p.merchant_id;
  else
   select jsonb_build_object('items', coalesce(jsonb_agg(jsonb_build_object(
     'id', pb.id::text, 'branchId', pb.branch_id::text, 'supplierName', pb.supplier_name,
     'invoiceRef', pb.invoice_ref, 'quantity', pb.quantity, 'unitCost', pb.unit_cost::text, 'createdAt', pb.created_at
   ) order by pb.created_at desc), '[]'::jsonb)) into answer
     from catalog.purchase_batch pb where pb.merchant_id = p.merchant_id;
  end if;
  return answer;

 elsif operation = 'admin/orders' then
  p := purchase_api.http_actor(token_hash, 'admin');
  select jsonb_build_object('items', coalesce(jsonb_agg(jsonb_build_object(
    'orderId', po.id::text,
    'skuName', sk.name,
    'merchantId', ms.merchant_id::text,
    'merchantName', m.name,
    'branchId', st.branch_id::text,
    'price', oi.price::text,
    'supply', oi.supply::text,
    'fee', oi.fee::text,
    'payable', py.amount::text,
    'paymentMethod', coalesce(qa.payment_method, 'prepaid'),
    'courierLogin', ca.courier_login::text,
    'merchantReady', exists(select from catalog.merchant_record mr
      where mr.kind = 'ready' and mr.branch = st.branch_id and mr.data->>'order' = po.id::text),
    'pickedUp', exists(select from purchase.handoff h where h.order_id = po.id and h.kind = 'pickup'),
    'delivered', exists(select from purchase.handoff h where h.order_id = po.id and h.kind = 'delivered'),
    'pickupCode', dc.pickup_code,
    'deliveryCode', dc.delivery_code,
    'codDueYer', coalesce(cc.amount_yer, 0)::text,
    'codCollected', coalesce(cc.collected, false)
  ) order by po.id desc), '[]'::jsonb)) into answer
    from purchase.purchase_order po
    join purchase.merchant_share ms on ms.order_id = po.id
    join purchase.merchant m on m.id = ms.merchant_id
    join purchase.order_item oi on oi.order_id = po.id
    join purchase.stock st on st.id = oi.stock_id
    join purchase.sku sk on sk.id = st.sku_id
    left join purchase.payable py on py.order_id = po.id
    left join purchase_api.quote_address qa on qa.quote_id = po.id
    left join purchase_api.courier_assignment ca on ca.order_id = po.id
    left join purchase_api.order_demo_codes dc on dc.order_id = po.id
    left join purchase_api.courier_custody cc on cc.order_id = po.id;
  return answer;

 elsif operation = 'admin/couriers' then
  p := purchase_api.http_actor(token_hash, 'admin');
  select jsonb_build_object('items', coalesce(jsonb_agg(jsonb_build_object(
    'login', a.login_name,
    'principalLogin', pr.login::text,
    'displayName', pr.display_name,
    'active', a.active and pr.active
  ) order by a.login_name), '[]'::jsonb)) into answer
    from purchase_api.principal pr
    join purchase_api.account a on a.principal_login = pr.login
   where pr.actor = 'courier' and not pr.is_pool;
  return answer;

 elsif operation = 'messages/list' then
  p := purchase_api.http_actor(token_hash);
  select jsonb_build_object('items', coalesce(jsonb_agg(jsonb_build_object(
    'id', im.id::text, 'senderLogin', im.sender_login::text, 'senderRole', im.sender_role,
    'channel', im.channel, 'targetId', im.target_id, 'body', im.body, 'createdAt', im.created_at
  ) order by im.created_at desc), '[]'::jsonb)) into answer
    from catalog.internal_message im
   where p.actor = 'admin' or im.sender_login = p.login or im.channel = p.actor;
  return answer;

 elsif operation = 'gift-cards/list' then
  p := purchase_api.http_actor(token_hash);
  select jsonb_build_object('items', coalesce(jsonb_agg(jsonb_build_object(
    'code', gc.code, 'amountYer', gc.amount_yer::text, 'balanceYer', gc.balance_yer::text,
    'status', gc.status, 'createdAt', gc.created_at
  ) order by gc.created_at desc), '[]'::jsonb)) into answer
    from purchase_api.gift_card gc
   where p.actor = 'admin' or (p.actor = 'customer' and (gc.owner_customer_id = p.customer_id or gc.owner_customer_id is null));
  return answer;
 else
  raise exception 'UNKNOWN_OPERATION' using errcode = '22023';
 end if;
end $$;
commit;
