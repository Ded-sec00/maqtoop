-- Additive checkout acceptance. Existing receipts, holds, and ledger rows are preserved.
begin;

-- Keep historical publications immutable while permitting the next reviewed revision.
alter table catalog.submission_publication drop constraint submission_publication_pkey,
    add primary key (submission_id, published_revision),
    add foreign key (submission_id, published_revision) references catalog.submission_revision;

create table catalog.offer_selection_evidence (
    offer_id bigint primary key references purchase.offer,
    merchant_registered_at timestamptz not null,
    offer_listed_at timestamptz not null,
    completed_orders integer not null check (completed_orders >= 0),
    reliability_percent numeric check (reliability_percent between 0 and 100),
    courier_road_km numeric check (courier_road_km between 0 and 10000),
    evidence_ref text not null check (length(btrim(evidence_ref)) between 1 and 200),
    verified_by name not null references purchase_api.principal,
    verified_at timestamptz not null default clock_timestamp(),
    check (offer_listed_at >= merchant_registered_at)
);

create table purchase_api.verified_road_distance (
    address_id bigint not null references purchase_api.delivery_address,
    branch_id bigint not null references purchase.branch,
    road_km numeric not null check (road_km between 0 and 10000),
    evidence_ref text not null check (length(btrim(evidence_ref)) between 1 and 200),
    verified_by name not null references purchase_api.principal,
    verified_at timestamptz not null default clock_timestamp(),
    primary key (address_id, branch_id)
);

create table catalog.warranty_start_policy (
    submission_id uuid not null,
    revision_number integer not null,
    option_index integer not null,
    start_event text not null check (start_event in ('delivery','verified_activation')),
    serial_required boolean not null,
    approved_by name not null references purchase_api.principal,
    primary key (submission_id, revision_number, option_index),
    foreign key (submission_id, revision_number, option_index) references catalog.warranty_approval
);
create trigger immutable_warranty_start_policy before update or delete on catalog.warranty_start_policy
    for each row execute function catalog.immutable();

create table purchase_api.quote_catalog_snapshot (
    quote_id bigint primary key references purchase.quote,
    submission_id uuid not null,
    revision_number integer not null,
    option_index integer not null,
    offer_id bigint not null,
    sku_id bigint not null references purchase.sku,
    sale_amount numeric not null check (sale_amount > 0),
    supply_amount numeric not null check (supply_amount > 0),
    commission_amount numeric not null check (commission_amount between 0 and supply_amount),
    guarantor_name text not null check (length(btrim(guarantor_name)) > 0),
    terms jsonb not null check (jsonb_typeof(terms) = 'object'),
    agreement_ref text not null,
    start_event text check (start_event in ('delivery','verified_activation')),
    serial_required boolean not null,
    road_km numeric check (road_km >= 0),
    foreign key (submission_id, revision_number, option_index, offer_id) references catalog.warranty_commitment
);
create trigger immutable_quote_catalog_snapshot before update or delete on purchase_api.quote_catalog_snapshot
    for each row execute function catalog.immutable();

create function purchase_api.cod_allowed(address_key bigint, branch_key bigint) returns boolean
language sql stable set search_path = pg_catalog, pg_temp as $$
    select exists (
        select from purchase_api.delivery_address a
        join purchase_api.verified_road_distance v on v.address_id = a.id and v.branch_id = branch_key
        join catalog.branch_profile bp on bp.branch_id = v.branch_id
        where a.id = address_key and a.city = 'Sanaa' and bp.city = 'Sanaa'
          and bp.is_restaurant and bp.cod_enabled
          and v.road_km <= case when bp.operations_approved then bp.cod_max_road_km else least(bp.cod_max_road_km, 5) end
    )
$$;

-- Quote eligibility precedes ranking. The old purchase experiment retains its isolated entry path.
create function purchase_api.create_published_quote(q bigint, customer bigint, address_key bigint, data jsonb)
returns void language plpgsql set search_path = pg_catalog, pg_temp as $$
declare
    publication catalog.submission_publication;
    chosen record;
    approved catalog.warranty_approval;
    policy catalog.warranty_start_policy;
    terms jsonb;
    method text := coalesce(data->>'paymentMethod', 'prepaid');
    selected_index integer := (data->>'optionIndex')::integer;
    minimum_distance numeric;
    ambiguous_distance boolean;
    approved_at timestamptz := clock_timestamp();
begin
    select sp.* into publication
      from catalog.submission_publication sp
      join catalog.submission d on d.id = sp.submission_id and d.current_revision = sp.published_revision
     where sp.submission_id = (data->>'submissionId')::uuid and sp.sku_id = (data->>'skuId')::bigint
       and sp.published_revision = (data->>'publishedRevision')::integer and d.state = 'pending_review'
       for share of sp, d;
    if not found then raise exception 'CATALOG_PUBLICATION_STALE'; end if;

    select a.* into approved from catalog.warranty_approval a
     where a.submission_id = publication.submission_id and a.revision_number = publication.published_revision
       and a.option_index = selected_index;
    if not found then raise exception 'WARRANTY_OPTION_UNAVAILABLE'; end if;

    select r.content->'warrantyOptions'->selected_index into terms from catalog.submission_revision r
     where r.submission_id = publication.submission_id and r.revision_number = publication.published_revision;
    select * into policy from catalog.warranty_start_policy w
     where w.submission_id = publication.submission_id and w.revision_number = publication.published_revision
       and w.option_index = selected_index;

    -- Rank the available committed offers. A missing verified distance only blocks a financial tie.
    with eligible as (
        select o.id, s.branch_id, o.supply_yer, o.supply_yer * o.rate as fee, b.merchant_id, merchant.name as supplier_name,
               c.agreement_ref, ev.merchant_registered_at, ev.offer_listed_at, ev.courier_road_km,
               dense_rank() over (order by o.supply_yer, o.supply_yer * o.rate desc) as financial_rank
          from catalog.warranty_commitment c
          join purchase.offer o on o.id = c.offer_id
          join purchase.stock s on s.id = o.stock_id and s.sku_id = publication.sku_id
          join purchase.branch b on b.id = s.branch_id and b.merchant_id = c.merchant_id
          join purchase.merchant merchant on merchant.id = c.merchant_id
          join purchase_api.eligible_offer e on e.offer_id = o.id
          join catalog.offer_selection_evidence ev on ev.offer_id = o.id
         where c.submission_id = publication.submission_id and c.revision_number = publication.published_revision
           and c.option_index = selected_index and s.on_hand > s.held + s.allocated
           and ((ev.completed_orders < 10 and ev.merchant_registered_at > approved_at - interval '30 days')
                or ev.reliability_percent >= 90)
           and (method <> 'cod' or purchase_api.cod_allowed(address_key, s.branch_id))
    ), top_rank as (
        select *, min(courier_road_km) over () as nearest,
               count(*) over () > 1 and count(courier_road_km) over () <> count(*) over () as missing_distance
          from eligible where financial_rank = 1
    )
    select t.* into chosen from top_rank t
     where t.nearest is null or t.courier_road_km is null or t.courier_road_km <= t.nearest + 0.5
     order by t.offer_listed_at, t.merchant_registered_at, t.merchant_id, t.id limit 1;

    if not found then
        if method = 'cod' then raise exception 'DELIVERY_OUT_OF_RANGE'; end if;
        raise exception 'WARRANTY_OFFER_UNAVAILABLE';
    end if;
    if chosen.missing_distance then raise exception 'CATALOG_TIE_DATA_REQUIRED'; end if;

    insert into purchase.quote(id, customer_id, offer_id, price, supply, fee, expires)
    values(q, customer, chosen.id, approved.sale_amount, chosen.supply_yer, chosen.fee, approved_at + interval '1 hour');
    insert into purchase.candidate values (q, chosen.id, chosen.supply_yer, chosen.fee);
    insert into purchase_api.quote_address(quote_id, address_id, payment_method, option_index, selected_sale_amount)
    values(q, address_key, method, selected_index, approved.sale_amount);
    insert into purchase_api.quote_catalog_snapshot(
        quote_id, submission_id, revision_number, option_index, offer_id, sku_id,
        sale_amount, supply_amount, commission_amount, guarantor_name, terms,
        agreement_ref, start_event, serial_required, road_km
    ) values(
        q, publication.submission_id, publication.published_revision, selected_index, chosen.id, publication.sku_id,
        approved.sale_amount, chosen.supply_yer, chosen.fee,
        case when terms->>'guarantorKind' = 'supplier' then chosen.supplier_name else terms->>'guarantorName' end,
        terms, chosen.agreement_ref, policy.start_event, coalesce(policy.serial_required, true),
        (select v.road_km from purchase_api.verified_road_distance v where v.address_id = address_key and v.branch_id = chosen.branch_id)
    );
end $$;

revoke all on catalog.offer_selection_evidence, catalog.warranty_start_policy,
    purchase_api.verified_road_distance, purchase_api.quote_catalog_snapshot from public;
revoke all on function purchase_api.cod_allowed(bigint,bigint),
    purchase_api.create_published_quote(bigint,bigint,bigint,jsonb) from public;

-- Replaces the version 014 HTTP dispatcher, preserving purchase, retry, and settlement paths.
create or replace function purchase_api.http_execute(operation text, data jsonb, request_key text, fingerprint text, token_hash text)
returns table(status integer, body jsonb) language plpgsql security definer
set search_path=pg_catalog,purchase_api,catalog,purchase,pg_temp as $$
declare p purchase_api.principal; final_p purchase_api.principal; q bigint; selected bigint;
 old purchase_api.http_idempotency; scope text; subject text; answer jsonb; result_status integer := 200;
 address purchase_api.delivery_address; offers bigint[]; intent purchase_api.payment_intent;
 receipt_ref text; refund purchase_api.refund; prior purchase.replacement; event_kind text; actual numeric;
 opt_idx integer; pay_method text; proof_txt text; q_row purchase.quote; ord_item purchase.order_item; j_id bigint;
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
  q := nextval('purchase_api.http_quote_id');
  if data ? 'submissionId' then
   perform purchase_api.create_published_quote(q, p.customer_id, address.id, data);
   opt_idx := (data->>'optionIndex')::integer;
   pay_method := coalesce(data->>'paymentMethod', 'prepaid');
  else
   -- Only the explicit internal purchase experiment reaches this compatibility branch.
   if exists (select from catalog.submission_publication sp where sp.sku_id = (data->>'skuId')::bigint) then
    raise exception 'CATALOG_PUBLICATION_REQUIRED';
   end if;
   if coalesce(data->>'paymentMethod', 'prepaid') <> 'prepaid' then raise exception 'DELIVERY_OUT_OF_RANGE'; end if;
   select array_agg(offer_id) into offers from purchase_api.eligible_offer;
   perform purchase.quote_handset(q, p.customer_id, (data->>'skuId')::bigint, coalesce(offers, '{}'::bigint[]));
   pay_method := 'prepaid';
   insert into purchase_api.quote_address(quote_id, address_id, payment_method) values(q, address.id, pay_method);
  end if;
  answer := (purchase_api.checkout_json(q) - 'checkoutId' - 'holdExpiresAt' - 'holdStatus' - 'orderId' - 'receipts')
    || jsonb_build_object('paymentMethod', pay_method, 'optionIndex', opt_idx);
  result_status := 201;
 elsif operation in ('checkout/reserve','payment/create','refund/create','replacement/create') then
  if p.actor <> 'customer' then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  q := (data->>'id')::bigint;
  perform 1 from purchase.quote x where x.id = q and x.customer_id = p.customer_id for update;
  if not found then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
  if operation = 'checkout/reserve' then
   if exists (
       select from purchase_api.quote_address qa join purchase.quote x on x.id = qa.quote_id
       join purchase.offer o on o.id = x.offer_id join purchase.stock s on s.id = o.stock_id
       where x.id = q and qa.payment_method = 'cod' and not purchase_api.cod_allowed(qa.address_id, s.branch_id)
   ) then raise exception 'DELIVERY_OUT_OF_RANGE'; end if;
   if not purchase.reserve(q) then
    if exists(select from purchase.quote where id = q and expires <= clock_timestamp()) then raise exception 'QUOTE_EXPIRED'; end if;
    raise exception 'OUT_OF_STOCK';
   end if;
   answer := purchase_api.checkout_json(q) || jsonb_build_object(
     'paymentMethod', coalesce((select qa.payment_method from purchase_api.quote_address qa where qa.quote_id = q), 'prepaid'));
  elsif operation = 'payment/create' then
   if exists(select from purchase_api.quote_address qa where qa.quote_id = q and qa.payment_method = 'cod') then
    raise exception 'INVALID_INPUT' using errcode = '22023';
   end if;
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

commit;
