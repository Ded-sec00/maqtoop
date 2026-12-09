-- Numbered additive migration 014: Batch 2 commerce, customer catalog, COD Sanaa distance rules,
-- per-unit warranty cards, courier assignment & COD custody, merchant POS/batches, gift cards,
-- internal chat, and full pooled-principal support inside HTTP entrypoints.
begin;

alter table purchase_api.delivery_address
    add column if not exists road_distance_km numeric(5,2)
    check (road_distance_km is null or road_distance_km >= 0);

alter table purchase_api.quote_address
    add column if not exists payment_method text not null default 'prepaid'
    check (payment_method in ('prepaid','cod'));
alter table purchase_api.quote_address
    add column if not exists option_index integer;
alter table purchase_api.quote_address
    add column if not exists selected_sale_amount numeric;

create table if not exists purchase_api.warranty_card (
    id uuid primary key default gen_random_uuid(),
    order_id bigint not null references purchase.purchase_order,
    unit_index integer not null check (unit_index >= 1),
    customer_id bigint not null,
    sku_id bigint not null references purchase.sku,
    submission_id uuid references catalog.submission,
    option_index integer,
    serial_number text not null default '',
    sale_amount numeric not null check (sale_amount > 0),
    duration integer not null check (duration > 0),
    unit text not null check (unit in ('day','month','year')),
    guarantor_kind text not null check (guarantor_kind in ('manufacturer','agent','supplier','other')),
    guarantor_name text not null,
    coverage text not null,
    exclusions text not null,
    claim_procedure text not null,
    start_terms text not null,
    replacement_terms text not null,
    agreement_ref text not null,
    status text not null default 'issued' check (status in ('issued','active','claimed','void')),
    issued_at timestamptz not null default clock_timestamp(),
    activated_at timestamptz,
    unique (order_id, unit_index)
);

create table if not exists purchase_api.order_demo_codes (
    order_id bigint primary key references purchase.merchant_share,
    pickup_code text not null,
    delivery_code text not null,
    created_at timestamptz not null default clock_timestamp()
);

create table if not exists purchase_api.courier_custody (
    order_id bigint primary key references purchase.merchant_share,
    courier_login name references purchase_api.principal(login),
    amount_yer numeric not null check (amount_yer >= 0),
    collected boolean not null default false,
    collected_at timestamptz,
    remitted boolean not null default false,
    remitted_at timestamptz,
    remitted_by name references purchase_api.principal(login)
);

create table if not exists purchase_api.courier_tip (
    id uuid primary key default gen_random_uuid(),
    order_id bigint not null unique references purchase.purchase_order,
    customer_id bigint not null,
    courier_login name references purchase_api.principal(login),
    amount_yer numeric not null check (amount_yer > 0 and amount_yer <= 500000),
    created_at timestamptz not null default clock_timestamp()
);

create table if not exists catalog.pos_sale (
    id uuid primary key default gen_random_uuid(),
    merchant_id bigint not null references purchase.merchant,
    branch_id bigint not null references purchase.branch,
    sku_id bigint references purchase.sku,
    title text not null check (length(btrim(title)) between 1 and 200),
    quantity integer not null check (quantity > 0),
    unit_amount numeric not null check (unit_amount > 0),
    created_by name not null references purchase_api.principal(login),
    created_at timestamptz not null default clock_timestamp()
);

create table if not exists catalog.purchase_batch (
    id uuid primary key default gen_random_uuid(),
    merchant_id bigint not null references purchase.merchant,
    branch_id bigint not null references purchase.branch,
    sku_id bigint references purchase.sku,
    supplier_name text not null check (length(btrim(supplier_name)) between 1 and 200),
    invoice_ref text not null check (length(btrim(invoice_ref)) between 1 and 200),
    quantity integer not null check (quantity > 0),
    unit_cost numeric not null check (unit_cost >= 0),
    created_by name not null references purchase_api.principal(login),
    created_at timestamptz not null default clock_timestamp()
);

create table if not exists purchase_api.gift_card (
    code text primary key check (code ~ '^[A-Za-z0-9-]{4,40}$'),
    amount_yer numeric not null check (amount_yer > 0),
    balance_yer numeric not null check (balance_yer >= 0 and balance_yer <= amount_yer),
    owner_customer_id bigint,
    issued_by name not null references purchase_api.principal(login),
    status text not null default 'active' check (status in ('active','redeemed','void')),
    created_at timestamptz not null default clock_timestamp()
);

create table if not exists catalog.internal_message (
    id uuid primary key default gen_random_uuid(),
    sender_login name not null references purchase_api.principal(login),
    sender_role text not null,
    channel text not null check (channel in ('ops','merchant','courier')),
    target_id text not null default '',
    body text not null check (length(btrim(body)) between 1 and 2000),
    created_at timestamptz not null default clock_timestamp()
);

-- Internal helper: snapshot per-unit customer warranty card when an order allocates.
create or replace function purchase_api.issue_warranty_cards(q bigint) returns void
language plpgsql security definer set search_path=pg_catalog,purchase_api,catalog,purchase,pg_temp as $$
declare
    ord purchase.purchase_order;
    itm purchase.order_item;
    sk bigint;
    qa purchase_api.quote_address;
    pub catalog.submission_publication;
    rev catalog.submission_revision;
    appr catalog.warranty_approval;
    opt jsonb;
begin
    select * into ord from purchase.purchase_order where id = q;
    if not found then return; end if;
    select * into itm from purchase.order_item where order_id = q;
    select sku_id into sk from purchase.stock where id = itm.stock_id;
    select * into qa from purchase_api.quote_address where quote_id = q;

    select p.* into pub
      from catalog.submission_publication p
      join catalog.warranty_commitment c
        on c.submission_id = p.submission_id and c.revision_number = p.published_revision
      join purchase.offer o on o.id = c.offer_id and o.stock_id = itm.stock_id
     where p.sku_id = sk
     order by p.approved_at desc limit 1;
    if not found then
        select p.* into pub from catalog.submission_publication p
         where p.sku_id = sk order by p.approved_at desc limit 1;
    end if;
    if not found then return; end if;

    select * into appr from catalog.warranty_approval a
     where a.submission_id = pub.submission_id and a.revision_number = pub.published_revision
       and (qa.option_index is null or a.option_index = qa.option_index)
     order by a.option_index limit 1;
    if not found then return; end if;

    select * into rev from catalog.submission_revision r
     where r.submission_id = pub.submission_id and r.revision_number = pub.published_revision;
    opt := coalesce(rev.content->'warrantyOptions'->appr.option_index, '{}'::jsonb);

    insert into purchase_api.warranty_card(
        order_id, unit_index, customer_id, sku_id, submission_id, option_index,
        serial_number, sale_amount, duration, unit, guarantor_kind, guarantor_name,
        coverage, exclusions, claim_procedure, start_terms, replacement_terms, agreement_ref
    ) values (
        q, 1, ord.customer_id, sk, pub.submission_id, appr.option_index,
        'MQ-' || q::text || '-01',
        coalesce(qa.selected_sale_amount, appr.sale_amount),
        coalesce((opt->>'duration')::integer, 6),
        coalesce(nullif(opt->>'unit', ''), 'month'),
        coalesce(nullif(opt->>'guarantorKind', ''), 'supplier'),
        coalesce(nullif(opt->>'guarantorName', ''), 'الضامن المعتمد'),
        coalesce(nullif(opt->>'coverage', ''), 'تغطية العيوب المصنعية'),
        coalesce(nullif(opt->>'exclusions', ''), 'سوء الاستخدام والكسر'),
        coalesce(nullif(opt->>'claimProcedure', ''), 'مراجعة مقطوب برقم الفاتورة'),
        coalesce(nullif(opt->>'startTerms', ''), 'تبدأ عند التسليم'),
        coalesce(nullif(opt->>'replacementTerms', ''), 'استبدال وفق المعاينة'),
        appr.agreement_ref
    ) on conflict (order_id, unit_index) do nothing;
end $$;

-- Update HTTP read entrypoint to support pooled customer/courier/merchant actors.
create or replace function purchase_api.http_read(operation text, data jsonb, token_hash text) returns jsonb
language plpgsql security definer set search_path=pg_catalog,purchase_api,pg_temp as $$
declare p purchase_api.principal; final_p purchase_api.principal; q bigint; intent purchase_api.payment_intent;
 receipt_ref text; answer jsonb; replacement purchase.replacement; refund purchase_api.refund;
begin
 p := purchase_api.http_actor(token_hash);
 if operation = 'payment/get' then
  if p.actor <> 'customer' then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  select * into intent from purchase_api.payment_intent where id = (data->>'attemptId')::uuid;
  if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
  perform 1 from purchase.quote x where x.id = intent.quote_id and x.customer_id = p.customer_id for share;
  if not found then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  select jsonb_build_object('attemptId', intent.id::text, 'checkoutId', intent.quote_id::text,
    'amount', intent.amount::text, 'currency', intent.currency, 'status', intent.status, 'receiptId', r.id::text)
   into answer from (select 1) v left join purchase_api.receipt r on r.provider_ref = intent.provider_ref;
 else
  q := (data->>'id')::bigint;
  if operation in ('checkout/get','resolution/get','order/get') then
   if p.actor <> 'customer' then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
   perform 1 from purchase.quote x where x.id = q and x.customer_id = p.customer_id for share;
   if not found then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
   if operation = 'checkout/get' then
    answer := purchase_api.checkout_json(q);
   elsif operation = 'order/get' then
    if not exists(select from purchase.purchase_order where id = q) then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
    select jsonb_build_object(
      'orderId', q::text, 'amount', i.price::text, 'currency', 'YER',
      'sku', jsonb_build_object('id', s.id::text, 'name', s.name),
      'pickedUp', exists(select from purchase.handoff where order_id = q and kind = 'pickup'),
      'delivered', exists(select from purchase.handoff where order_id = q and kind = 'delivered'),
      'paymentMethod', coalesce(qa.payment_method, 'prepaid'),
      'deliveryCode', dc.delivery_code,
      'warrantyCards', coalesce((
        select jsonb_agg(jsonb_build_object(
          'cardId', wc.id::text, 'unitIndex', wc.unit_index, 'serialNumber', wc.serial_number,
          'duration', wc.duration, 'unit', wc.unit, 'guarantorKind', wc.guarantor_kind,
          'guarantorName', wc.guarantor_name, 'coverage', wc.coverage, 'exclusions', wc.exclusions,
          'claimProcedure', wc.claim_procedure, 'startTerms', wc.start_terms,
          'replacementTerms', wc.replacement_terms, 'agreementRef', wc.agreement_ref,
          'status', wc.status, 'activatedAt', wc.activated_at
        ) order by wc.unit_index) from purchase_api.warranty_card wc where wc.order_id = q
      ), '[]'::jsonb),
      'tipYer', (select ct.amount_yer::text from purchase_api.courier_tip ct where ct.order_id = q)
    ) into answer
      from purchase.order_item i
      join purchase.stock k on k.id = i.stock_id
      join purchase.sku s on s.id = k.sku_id
      left join purchase_api.quote_address qa on qa.quote_id = q
      left join purchase_api.order_demo_codes dc on dc.order_id = q
     where i.order_id = q;
   else
    select r.provider_ref into receipt_ref from purchase_api.receipt r join purchase.payment t using(provider_ref)
     where r.id = (data->>'receiptId')::uuid and t.quote_id = q;
    if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
    select * into replacement from purchase.replacement where provider_ref = receipt_ref;
    select * into refund from purchase_api.refund where provider_ref = receipt_ref;
    answer := jsonb_build_object('receiptId', data->>'receiptId', 'decision',
      case when replacement.original_quote is not null then 'replacement_accepted'
       when refund.id is not null and exists(select from purchase.unallocated_refund where provider_ref = receipt_ref and confirmation_ref is not null) then 'refunded'
       when refund.id is not null then 'refund_pending' else 'unresolved' end,
      'refundId', refund.id::text, 'orderId', replacement.original_quote::text,
      'replacementQuoteId', replacement.replacement_quote::text);
   end if;
  elsif operation = 'merchant/get' then
   if p.actor <> 'merchant' then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
   perform 1 from purchase.merchant_share s where s.order_id = q and s.merchant_id = p.merchant_id for share;
   if not found then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
   select jsonb_build_object(
     'orderId', i.order_id::text, 'amount', i.price::text, 'supply', i.supply::text,
     'fee', i.fee::text, 'payable', a.amount::text, 'currency', 'YER',
     'pickedUp', exists(select from purchase.handoff where order_id = q and kind = 'pickup'),
     'delivered', exists(select from purchase.handoff where order_id = q and kind = 'delivered'),
     'pickupCode', dc.pickup_code,
     'skuName', s.name,
     'branchId', k.branch_id::text
   ) into answer
     from purchase.order_item i
     join purchase.stock k on k.id = i.stock_id
     join purchase.sku s on s.id = k.sku_id
     left join purchase.payable a on a.order_id = i.order_id
     left join purchase_api.order_demo_codes dc on dc.order_id = i.order_id
    where i.order_id = q;
  elsif operation = 'courier/get' then
   if p.actor <> 'courier' then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
   perform 1 from purchase.merchant_share where order_id = q for share;
   perform 1 from purchase_api.courier_assignment where order_id = q and courier_login = p.login for share;
   if not found then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
   select jsonb_build_object(
     'orderId', q::text, 'destination', a.label, 'city', a.city,
     'roadDistanceKm', a.road_distance_km,
     'paymentMethod', coalesce(qa.payment_method, 'prepaid'),
     'codDueYer', coalesce(cc.amount_yer, 0)::text,
     'codCollected', coalesce(cc.collected, false),
     'branchName', coalesce(bp.name, 'الفرع ' || k.branch_id::text),
     'skuName', s.name,
     'pickedUp', exists(select from purchase.handoff where order_id = q and kind = 'pickup'),
     'delivered', exists(select from purchase.handoff where order_id = q and kind = 'delivered')
   ) into answer
     from purchase_api.quote_address qa
     join purchase_api.delivery_address a on a.id = qa.address_id
     join purchase.order_item oi on oi.order_id = q
     join purchase.stock k on k.id = oi.stock_id
     join purchase.sku s on s.id = k.sku_id
     left join catalog.branch_profile bp on bp.branch_id = k.branch_id
     left join purchase_api.courier_custody cc on cc.order_id = q
    where qa.quote_id = q;
  else raise exception 'UNKNOWN_OPERATION' using errcode = '22023';
  end if;
 end if;
 final_p := purchase_api.http_actor(token_hash, p.actor, true);
 if final_p.login <> p.login or (final_p.customer_id, final_p.merchant_id) is distinct from (p.customer_id, p.merchant_id) then
  raise exception 'ACCESS_DENIED' using errcode = '42501';
 end if;
 if answer is null then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
 return answer;
end $$;

-- Update HTTP execute entrypoint for pooled customer/courier/merchant actors + COD/warranty options.
create or replace function purchase_api.http_execute(operation text, data jsonb, request_key text, fingerprint text, token_hash text)
returns table(status integer, body jsonb) language plpgsql security definer
set search_path=pg_catalog,purchase_api,catalog,purchase,pg_temp as $$
declare p purchase_api.principal; final_p purchase_api.principal; q bigint; selected bigint;
 old purchase_api.http_idempotency; scope text; subject text; answer jsonb; result_status integer := 200;
 address purchase_api.delivery_address; offers bigint[]; intent purchase_api.payment_intent;
 receipt_ref text; refund purchase_api.refund; prior purchase.replacement; event_kind text; actual numeric;
 opt_idx integer; pay_method text; sale_amt numeric; pub catalog.submission_publication; appr catalog.warranty_approval;
 bp catalog.branch_profile; max_km numeric; proof_txt text; q_row purchase.quote; ord_item purchase.order_item; j_id bigint;
begin
 p := purchase_api.http_actor(token_hash);
 if nullif(request_key, '') is null or nullif(fingerprint, '') is null then
  raise exception 'IDEMPOTENCY_KEY_REQUIRED' using errcode = '22023';
 end if;
 scope := coalesce(data->>'id', '') || ':' || coalesce(data->>'receiptId', '') || ':' || coalesce(data->>'attemptId', '');
 subject := p.actor || ':' || coalesce(p.customer_id::text, '') || ':' || coalesce(p.merchant_id::text, '');
 perform pg_advisory_xact_lock(hashtextextended(p.login::text || ':' || operation || ':' || scope || ':' || request_key, 0));
 select * into old from purchase_api.http_idempotency i where i.login = p.login
  and i.operation = http_execute.operation and i.resource = scope and i.request_key = http_execute.request_key;
 if found then
  if old.fingerprint <> fingerprint then raise exception 'IDEMPOTENCY_KEY_REUSED'; end if;
  if old.subject <> subject then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  if operation in ('checkout/reserve','payment/create','refund/create','replacement/create') then
   perform 1 from purchase.quote x where x.id = (data->>'id')::bigint and x.customer_id = p.customer_id for share;
   if not found then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  elsif operation = 'quote/create' then
   perform 1 from purchase.quote x where x.id = (old.body->>'quoteId')::bigint and x.customer_id = p.customer_id for share;
   if not found then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  elsif operation = 'handoff/create' then
   perform 1 from purchase.merchant_share where order_id = (data->>'id')::bigint for share;
   perform 1 from purchase_api.courier_assignment a where a.order_id = (data->>'id')::bigint and a.courier_login = p.login for share;
   if not found then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  end if;
  final_p := purchase_api.http_actor(token_hash, p.actor, true);
  if final_p.login <> p.login or (final_p.customer_id, final_p.merchant_id) is distinct from (p.customer_id, p.merchant_id) then
   raise exception 'ACCESS_DENIED' using errcode = '42501';
  end if;
  return query select old.status, old.body;
  return;
 end if;

 if operation = 'quote/create' then
  if p.actor <> 'customer' then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  if (data->>'quantity')::integer <> 1 then raise exception 'INVALID_QUANTITY' using errcode = '22023'; end if;
  select * into address from purchase_api.delivery_address a
   where a.id = (data->>'deliveryAddressId')::bigint and a.customer_id = p.customer_id;
  if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
  pay_method := coalesce(nullif(data->>'paymentMethod', ''), 'prepaid');
  if pay_method not in ('prepaid', 'cod') then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
  if data ? 'optionIndex' then
   if (data->>'optionIndex') !~ '^([0-9]|1[01])$' then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
   opt_idx := (data->>'optionIndex')::integer;
  end if;
  select array_agg(offer_id) into offers from purchase_api.eligible_offer;
  q := nextval('purchase_api.http_quote_id');
  perform purchase.quote_handset(q, p.customer_id, (data->>'skuId')::bigint, coalesce(offers, '{}'::bigint[]));

  select sp.* into pub from catalog.submission_publication sp
   where sp.sku_id = (data->>'skuId')::bigint order by sp.approved_at desc limit 1;
  if pub.submission_id is not null then
   select * into appr from catalog.warranty_approval a
    where a.submission_id = pub.submission_id and a.revision_number = pub.published_revision
      and (opt_idx is null or a.option_index = opt_idx)
    order by a.option_index limit 1;
   if opt_idx is not null and not found then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
   if found then
    opt_idx := appr.option_index;
    sale_amt := appr.sale_amount;
    update purchase.quote set price = sale_amt where id = q;
   end if;
  end if;

  if pay_method = 'cod' then
   select prof.* into bp
     from purchase.quote x
     join purchase.offer o on o.id = x.offer_id
     join purchase.stock s on s.id = o.stock_id
     left join catalog.branch_profile prof on prof.branch_id = s.branch_id
    where x.id = q;
   if bp.branch_id is null or not bp.cod_enabled or address.city <> 'Sanaa' then
    raise exception 'DELIVERY_OUT_OF_RANGE';
   end if;
   max_km := case when bp.operations_approved then bp.cod_max_road_km else 5.00 end;
   if address.road_distance_km is null or address.road_distance_km > max_km then
    raise exception 'DELIVERY_OUT_OF_RANGE';
   end if;
  end if;

  insert into purchase_api.quote_address(quote_id, address_id, payment_method, option_index, selected_sale_amount)
  values(q, address.id, pay_method, opt_idx, sale_amt);
  answer := (purchase_api.checkout_json(q) - 'checkoutId' - 'holdExpiresAt' - 'holdStatus' - 'orderId' - 'receipts')
    || jsonb_build_object('paymentMethod', pay_method, 'optionIndex', opt_idx);
  result_status := 201;
 elsif operation in ('checkout/reserve','payment/create','refund/create','replacement/create') then
  if p.actor <> 'customer' then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  q := (data->>'id')::bigint;
  perform 1 from purchase.quote x where x.id = q and x.customer_id = p.customer_id for update;
  if not found then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  if operation = 'checkout/reserve' then
   if not purchase.reserve(q) then
    if exists(select from purchase.quote where id = q and expires <= clock_timestamp()) then raise exception 'QUOTE_EXPIRED'; end if;
    raise exception 'OUT_OF_STOCK';
   end if;
   answer := purchase_api.checkout_json(q) || jsonb_build_object(
     'paymentMethod', coalesce((select qa.payment_method from purchase_api.quote_address qa where qa.quote_id = q), 'prepaid'));
  elsif operation = 'payment/create' then
   if exists(select from purchase.payment where quote_id = q) then raise exception 'PAYMENT_ALREADY_COLLECTED'; end if;
   select * into intent from purchase_api.payment_intent i
    where i.quote_id = q and i.status in ('initiated','pending','unknown') for update;
   if not found then
    if exists(select from purchase.quote where id = q and expires <= clock_timestamp()) then raise exception 'QUOTE_EXPIRED'; end if;
    if not exists(select from purchase.hold where quote_id = q and state = 'held' and expires > clock_timestamp()) then
     raise exception 'HOLD_EXPIRED';
    end if;
    insert into purchase_api.payment_intent(quote_id, amount, currency)
     select id, price, 'YER' from purchase.quote where id = q returning * into intent;
    insert into purchase_api.http_outbox(kind, resource_id, provider_key)
     values('payment', intent.id, 'payment:' || intent.id::text);
   end if;
   answer := jsonb_build_object('attemptId', intent.id::text, 'status', intent.status,
    'statusUrl', '/v1/payment-attempts/' || intent.id::text, 'amount', intent.amount::text, 'currency', intent.currency);
   result_status := 202;
  else
   select r.provider_ref into receipt_ref from purchase_api.receipt r join purchase.payment t using(provider_ref)
    where r.id = (data->>'receiptId')::uuid and t.quote_id = q;
   if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
   if operation = 'refund/create' then
    if exists(select from purchase.replacement where provider_ref = receipt_ref) then raise exception 'DECISION_ALREADY_COMMITTED'; end if;
    perform purchase.request_unallocated_refund(q, p.customer_id, receipt_ref);
    insert into purchase_api.refund(provider_ref) values(receipt_ref) on conflict(provider_ref) do nothing;
    select * into refund from purchase_api.refund where provider_ref = receipt_ref;
    insert into purchase_api.http_outbox(kind, resource_id, provider_key)
     values('refund', refund.id, 'refund:' || receipt_ref) on conflict(provider_key) do nothing;
    answer := jsonb_build_object('refundId', refund.id::text, 'receiptId', data->>'receiptId', 'status',
     case when exists(select from purchase.unallocated_refund where provider_ref = receipt_ref and confirmation_ref is not null)
      then 'confirmed' else 'pending' end);
    result_status := 202;
   else
    selected := (data->>'replacementQuoteId')::bigint;
    perform 1 from purchase.quote x where x.id = selected and x.customer_id = p.customer_id for update;
    if not found then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
    select * into prior from purchase.replacement where original_quote = q;
    if prior.original_quote is not null and (prior.provider_ref <> receipt_ref or prior.replacement_quote <> selected) then
     raise exception 'DECISION_ALREADY_COMMITTED';
    end if;
    if exists(select from purchase.unallocated_refund where provider_ref = receipt_ref) then raise exception 'DECISION_ALREADY_COMMITTED'; end if;
    perform purchase.accept_replacement(q, selected, p.customer_id);
    perform purchase_api.issue_warranty_cards(q);
    answer := jsonb_build_object('decisionId', 'replacement:' || q::text, 'receiptId', data->>'receiptId',
     'orderId', q::text, 'replacementQuoteId', selected::text);
   end if;
  end if;
 elsif operation = 'handoff/create' then
  if p.actor <> 'courier' then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  q := (data->>'id')::bigint;
  event_kind := data->>'kind';
  perform 1 from purchase.merchant_share where order_id = q for update;
  perform 1 from purchase_api.courier_assignment a where a.order_id = q and a.courier_login = p.login for share;
  if not found then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  proof_txt := encode(sha256(convert_to(data->>'proofToken', 'UTF8')), 'hex');
  if not exists(select from purchase_api.handoff_proof hp where hp.order_id = q and hp.kind = event_kind
    and hp.token_hash = proof_txt and expires_at > clock_timestamp()) then
   raise exception 'INVALID_PROOF' using errcode = '42501';
  end if;
  perform purchase.record_handoff(q, event_kind, 'proof:' || proof_txt);
  if event_kind = 'delivered' then
   update purchase_api.warranty_card wc set status = 'active', activated_at = clock_timestamp() where wc.order_id = q and wc.status = 'issued';
   update purchase_api.courier_custody cc set collected = true, collected_at = clock_timestamp()
    where cc.order_id = q and cc.courier_login = p.login and not cc.collected;
  end if;
  answer := jsonb_build_object('orderId', q::text, 'kind', event_kind, 'recorded', true);
 elsif operation = 'provider/event' then
  if p.actor <> 'service' then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  if data->>'currency' <> 'YER' then raise exception 'CURRENCY_MISMATCH' using errcode = '22023'; end if;
  event_kind := data->>'type';
  if event_kind = 'payment' then
   select * into intent from purchase_api.payment_intent where id = (data->>'attemptId')::uuid;
   if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
   perform 1 from purchase.quote where id = intent.quote_id for update;
   select * into intent from purchase_api.payment_intent where id = intent.id for update;
   actual := (data->>'amount')::numeric;
   if actual is distinct from intent.amount or data->>'currency' is distinct from intent.currency then
    raise exception 'AMOUNT_MISMATCH' using errcode = '22023';
   end if;
   perform purchase_api.capture(intent.quote_id, data->>'providerRef', data->>'eventId', actual, (data->>'paidAt')::timestamptz);
   perform purchase_api.issue_warranty_cards(intent.quote_id);
   insert into purchase_api.receipt(provider_ref) values(data->>'providerRef') on conflict(provider_ref) do nothing;
   update purchase_api.payment_intent set status = 'collected', provider_ref = coalesce(provider_ref, data->>'providerRef') where id = intent.id;
   update purchase_api.http_outbox set state = 'completed', lease_until = null, last_provider_status = 'succeeded', last_checked_at = clock_timestamp()
    where kind = 'payment' and resource_id = intent.id;
  elsif event_kind = 'refund' then
   select * into refund from purchase_api.refund where id = (data->>'refundId')::uuid;
   if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
   select t.quote_id, t.amount into q, actual from purchase.payment t where t.provider_ref = refund.provider_ref;
   perform 1 from purchase.quote where id = q for update;
   select r.* into refund from purchase_api.refund r where r.id = refund.id for update;
   if actual is distinct from (data->>'amount')::numeric then raise exception 'AMOUNT_MISMATCH' using errcode = '22023'; end if;
   perform purchase_api.confirm_unallocated_refund(refund.provider_ref, data->>'receiptRef', actual);
   update purchase_api.http_outbox set state = 'completed', lease_until = null, last_provider_status = 'succeeded', last_checked_at = clock_timestamp()
    where kind = 'refund' and resource_id = refund.id;
  else raise exception 'INVALID_EVENT' using errcode = '22023';
  end if;
  answer := jsonb_build_object('accepted', true);
 else raise exception 'UNKNOWN_OPERATION' using errcode = '22023';
 end if;
 final_p := purchase_api.http_actor(token_hash, p.actor, true);
 if final_p.login <> p.login or (final_p.customer_id, final_p.merchant_id) is distinct from (p.customer_id, p.merchant_id) then
  raise exception 'ACCESS_DENIED' using errcode = '42501';
 end if;
 if operation = 'handoff/create' then
  perform 1 from purchase_api.courier_assignment a where a.order_id = q and a.courier_login = p.login for share;
  if not found then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
 end if;
 insert into purchase_api.http_idempotency values(p.login, operation, scope, request_key, fingerprint, result_status, answer, subject);
 return query select result_status, answer;
end $$;

-- Batch 2 unified read entrypoint across customer, courier, merchant, and admin ops.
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

-- Batch 2 unified write entrypoint with strict idempotency + actor/tenant isolation.
create or replace function purchase_api.demo_ops_write(operation text, data jsonb, token_hash text, request_key text, fingerprint text)
returns table(status integer, body jsonb) language plpgsql security definer
set search_path=pg_catalog,purchase_api,catalog,purchase,pg_temp as $$
declare p purchase_api.principal; final_p purchase_api.principal; saved catalog.request_result;
 resource_key text; answer jsonb; result_status integer := 200;
 aid bigint; q bigint; courier_pr purchase_api.principal; pick_code text; del_code text;
 h purchase.hold; q_row purchase.quote; qa purchase_api.quote_address;
 o purchase.offer; st purchase.stock; j_id bigint; c_amt numeric;
 gc purchase_api.gift_card; bid bigint;
begin
 p := purchase_api.http_actor(token_hash);
 if jsonb_typeof(data) is distinct from 'object' or request_key is null or request_key !~ '^[A-Za-z0-9:._-]{1,200}$'
    or fingerprint is null or fingerprint !~ '^[a-f0-9]{64}$' then
  raise exception 'INVALID_INPUT' using errcode = '22023';
 end if;
 resource_key := coalesce(data->>'id', data->>'orderId', data->>'code', 'ops');
 perform pg_advisory_xact_lock(hashtextextended(p.login::text || '|demo_ops|' || operation || '|' || resource_key || '|' || request_key, 0));

 select * into saved from catalog.request_result r
  where r.login = p.login and r.operation = demo_ops_write.operation and r.resource = resource_key and r.request_key = demo_ops_write.request_key;
 if found then
  if saved.fingerprint <> fingerprint then raise exception 'IDEMPOTENCY_KEY_REUSED'; end if;
  return query select saved.status, saved.body;
  return;
 end if;

 if operation = 'customer/address-create' then
  if p.actor <> 'customer' then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  if coalesce(nullif(btrim(data->>'city'), ''), 'Sanaa') <> 'Sanaa'
     or length(btrim(coalesce(data->>'label', ''))) not between 2 and 200 then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;
  aid := nextval('purchase_api.delivery_address_id_seq');
  insert into purchase_api.delivery_address(id, customer_id, city, label, road_distance_km)
  values(aid, p.customer_id, 'Sanaa', btrim(data->>'label'), (data->>'roadDistanceKm')::numeric);
  answer := jsonb_build_object('addressId', aid::text, 'city', 'Sanaa', 'label', btrim(data->>'label'),
    'roadDistanceKm', (data->>'roadDistanceKm')::numeric);
  result_status := 201;

 elsif operation = 'checkout/confirm-cod' then
  if p.actor <> 'customer' then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  q := (data->>'id')::bigint;
  select * into q_row from purchase.quote where id = q for update;
  if not found or q_row.customer_id <> p.customer_id then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  select * into qa from purchase_api.quote_address where quote_id = q;
  if not found or qa.payment_method <> 'cod' then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
  if exists(select from purchase.purchase_order where id = q) then
   answer := purchase_api.checkout_json(q) || jsonb_build_object('paymentMethod', 'cod');
  else
   select * into h from purchase.hold where quote_id = q for update;
   if not found or h.state <> 'held' or h.expires <= clock_timestamp() then raise exception 'HOLD_EXPIRED'; end if;
   select * into o from purchase.offer where id = q_row.offer_id;
   select * into st from purchase.stock where id = o.stock_id for update;
   if not found or st.held < 1 then raise exception 'HOLD_EXPIRED'; end if;
   update purchase.hold set state = 'allocated' where quote_id = q;
   update purchase.stock set held = held - 1, allocated = allocated + 1 where id = st.id;
   insert into purchase.purchase_order(id, customer_id) values(q, p.customer_id);
   insert into purchase.merchant_share(order_id, merchant_id)
    select q, b.merchant_id from purchase.branch b where b.id = st.branch_id;
   insert into purchase.order_item(order_id, stock_id, price, supply, fee)
    values(q, st.id, q_row.price, q_row.supply, q_row.fee);
   insert into purchase.journal(quote_id, kind) values(q, 'cod_confirm') returning id into j_id;
   insert into purchase.posting values(j_id, 'clearing', q_row.price), (j_id, 'pending_sales', -q_row.price);
   perform purchase_api.issue_warranty_cards(q);
   answer := purchase_api.checkout_json(q) || jsonb_build_object('paymentMethod', 'cod');
  end if;

 elsif operation = 'customer/tip' then
  if p.actor <> 'customer' then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  q := (data->>'orderId')::bigint;
  perform 1 from purchase.purchase_order po where po.id = q and po.customer_id = p.customer_id for share;
  if not found then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  c_amt := (data->>'amountYer')::numeric;
  if c_amt <= 0 or c_amt > 500000 then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
  insert into purchase_api.courier_tip(order_id, customer_id, courier_login, amount_yer)
  values(q, p.customer_id, (select courier_login from purchase_api.courier_assignment where order_id = q), c_amt)
  on conflict (order_id) do nothing;
  answer := jsonb_build_object('orderId', q::text, 'amountYer', c_amt::text, 'recorded', true);
  result_status := 201;

 elsif operation = 'admin/assign-courier' then
  if p.actor <> 'admin' then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  q := (data->>'orderId')::bigint;
  perform 1 from purchase.purchase_order po join purchase.merchant_share ms on ms.order_id = po.id where po.id = q for update;
  if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
  select pr.* into courier_pr
    from purchase_api.principal pr
    left join purchase_api.account a on a.principal_login = pr.login
   where pr.actor = 'courier' and not pr.is_pool and pr.active
     and (pr.login::text = data->>'courierLogin' or a.login_name = data->>'courierLogin')
   limit 1;
  if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
  insert into purchase_api.courier_assignment(order_id, courier_login)
  values(q, courier_pr.login)
  on conflict (order_id) do update set courier_login = excluded.courier_login;

  select * into qa from purchase_api.quote_address where quote_id = q;
  if qa.payment_method = 'cod' then
   select * into q_row from purchase.quote where id = q;
   insert into purchase_api.courier_custody(order_id, courier_login, amount_yer)
   values(q, courier_pr.login, q_row.price)
   on conflict (order_id) do update set courier_login = excluded.courier_login;
  end if;

  pick_code := 'PK-' || substring(encode(sha256(convert_to(q::text || ':pickup:' || clock_timestamp()::text, 'UTF8')), 'hex'), 1, 8);
  del_code := 'DL-' || substring(encode(sha256(convert_to(q::text || ':deliver:' || clock_timestamp()::text, 'UTF8')), 'hex'), 1, 8);
  insert into purchase_api.order_demo_codes(order_id, pickup_code, delivery_code)
  values(q, pick_code, del_code)
  on conflict (order_id) do update set pickup_code = purchase_api.order_demo_codes.pickup_code
  returning pickup_code, delivery_code into pick_code, del_code;

  delete from purchase_api.handoff_proof where order_id = q and kind in ('pickup','delivered');
  insert into purchase_api.handoff_proof(token_hash, order_id, kind, expires_at) values
    (encode(sha256(convert_to(pick_code, 'UTF8')), 'hex'), q, 'pickup', clock_timestamp() + interval '7 days'),
    (encode(sha256(convert_to(del_code, 'UTF8')), 'hex'), q, 'delivered', clock_timestamp() + interval '7 days');

  answer := jsonb_build_object('orderId', q::text, 'courierLogin', courier_pr.login::text,
    'pickupCode', pick_code, 'deliveryCode', del_code);

 elsif operation = 'merchant/pos-create' then
  if p.actor <> 'merchant' then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  bid := (data->>'branchId')::bigint;
  perform catalog.branch_access(p, bid, false);
  insert into catalog.pos_sale(merchant_id, branch_id, sku_id, title, quantity, unit_amount, created_by)
  values(p.merchant_id, bid, nullif(data->>'skuId', '')::bigint, btrim(data->>'title'),
    (data->>'quantity')::integer, (data->>'unitAmount')::numeric, p.login)
  returning id::text into resource_key;
  answer := jsonb_build_object('id', resource_key, 'branchId', bid::text, 'recorded', true);
  result_status := 201;

 elsif operation = 'merchant/batch-create' then
  if p.actor <> 'merchant' then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  bid := (data->>'branchId')::bigint;
  perform catalog.branch_access(p, bid, false);
  insert into catalog.purchase_batch(merchant_id, branch_id, sku_id, supplier_name, invoice_ref, quantity, unit_cost, created_by)
  values(p.merchant_id, bid, nullif(data->>'skuId', '')::bigint, btrim(data->>'supplierName'),
    btrim(data->>'invoiceRef'), (data->>'quantity')::integer, (data->>'unitCost')::numeric, p.login)
  returning id::text into resource_key;
  answer := jsonb_build_object('id', resource_key, 'branchId', bid::text, 'recorded', true);
  result_status := 201;

 elsif operation = 'gift-cards/create' then
  if p.actor not in ('admin','customer') then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  c_amt := (data->>'amountYer')::numeric;
  if c_amt <= 0 then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
  pick_code := upper(coalesce(nullif(btrim(data->>'code'), ''),
    'MQG-' || substring(encode(sha256(convert_to(clock_timestamp()::text || request_key, 'UTF8')), 'hex'), 1, 8)));
  insert into purchase_api.gift_card(code, amount_yer, balance_yer, owner_customer_id, issued_by)
  values(pick_code, c_amt, c_amt, case when p.actor = 'customer' then p.customer_id else nullif(data->>'customerId', '')::bigint end, p.login)
  returning * into gc;
  answer := jsonb_build_object('code', gc.code, 'amountYer', gc.amount_yer::text, 'balanceYer', gc.balance_yer::text, 'status', gc.status);
  result_status := 201;

 elsif operation = 'messages/send' then
  if length(btrim(coalesce(data->>'body', ''))) not between 1 and 2000 then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
  insert into catalog.internal_message(sender_login, sender_role, channel, target_id, body)
  values(p.login, p.actor, coalesce(nullif(data->>'channel', ''), p.actor), coalesce(data->>'targetId', ''), btrim(data->>'body'))
  returning id::text into resource_key;
  answer := jsonb_build_object('id', resource_key, 'sent', true);
  result_status := 201;
 else
  raise exception 'UNKNOWN_OPERATION' using errcode = '22023';
 end if;

 final_p := purchase_api.http_actor(token_hash, p.actor, true);
 if final_p.login <> p.login or (final_p.customer_id, final_p.merchant_id) is distinct from (p.customer_id, p.merchant_id) then
  raise exception 'ACCESS_DENIED' using errcode = '42501';
 end if;
 insert into catalog.audit_event(actor, operation, resource, from_version, to_version, request_key)
 values(p.login, operation, resource_key, null, null, request_key);
 insert into catalog.request_result(login, operation, resource, request_key, fingerprint, status, body)
 values(p.login, operation, resource_key, request_key, fingerprint, result_status, answer);
 return query select result_status, answer;
end $$;

revoke all on purchase_api.warranty_card, purchase_api.order_demo_codes, purchase_api.courier_custody,
    purchase_api.courier_tip, purchase_api.gift_card, catalog.pos_sale, catalog.purchase_batch, catalog.internal_message from public;
revoke all on function purchase_api.issue_warranty_cards(bigint),
    purchase_api.demo_ops_read(text, jsonb, text),
    purchase_api.demo_ops_write(text, jsonb, text, text, text) from public;
commit;
