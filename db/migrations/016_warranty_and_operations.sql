begin;

alter table purchase_api.warranty_card
    add column source_quote_id bigint references purchase_api.quote_catalog_snapshot,
    add column expires_at timestamptz,
    add column activation_verified_at timestamptz,
    add column proof_ref text;
create unique index warranty_serial_per_sku on purchase_api.warranty_card(sku_id, serial_number)
    where source_quote_id is not null and serial_number <> '';

create table purchase_api.warranty_claim (
    id uuid primary key default gen_random_uuid(),
    card_id uuid not null references purchase_api.warranty_card,
    customer_id bigint not null,
    description text not null check (length(btrim(description)) between 5 and 2000),
    status text not null default 'open' check (status in ('open','closed')),
    opened_at timestamptz not null default clock_timestamp()
);
create unique index one_open_claim_per_card on purchase_api.warranty_claim(card_id) where status = 'open';

create or replace function purchase_api.issue_warranty_cards(q bigint) returns void
language plpgsql security definer set search_path = pg_catalog, pg_temp as $$
declare
    source_quote bigint;
    snapshot purchase_api.quote_catalog_snapshot;
begin
    -- A replacement uses the terms of the offer the customer accepted for that replacement.
    select replacement_quote into source_quote from purchase.replacement where original_quote = q;
    select * into snapshot from purchase_api.quote_catalog_snapshot where quote_id = coalesce(source_quote, q);
    if not found then return; end if;

    insert into purchase_api.warranty_card(
        order_id, unit_index, customer_id, sku_id, submission_id, option_index,
        sale_amount, duration, unit, guarantor_kind, guarantor_name, coverage, exclusions,
        claim_procedure, start_terms, replacement_terms, agreement_ref, source_quote_id
    )
    select q, 1, o.customer_id, snapshot.sku_id, snapshot.submission_id, snapshot.option_index,
           snapshot.sale_amount, (snapshot.terms->>'duration')::int, snapshot.terms->>'unit',
           snapshot.terms->>'guarantorKind', snapshot.guarantor_name, snapshot.terms->>'coverage',
           snapshot.terms->>'exclusions', snapshot.terms->>'claimProcedure', snapshot.terms->>'startTerms',
           snapshot.terms->>'replacementTerms', snapshot.agreement_ref, snapshot.quote_id
      from purchase.purchase_order o where o.id = q
    on conflict (order_id, unit_index) do nothing;
end $$;

create function purchase_api.check_card_activation() returns trigger
language plpgsql set search_path = pg_catalog, pg_temp as $$
declare
    start_event text;
    needs_serial boolean;
    starts timestamptz;
begin
    if old.status <> 'issued' or new.status <> 'active' then return new; end if;
    select coalesce(s.start_event, p.start_event),
           case when s.start_event is null then p.serial_required else s.serial_required end
      into start_event, needs_serial
      from purchase_api.quote_catalog_snapshot s left join catalog.warranty_start_policy p
        using (submission_id, revision_number, option_index)
     where s.quote_id = new.source_quote_id;
    if start_event = 'delivery' then
        select recorded_at into starts from purchase.handoff where order_id = new.order_id and kind = 'delivered';
    elsif start_event = 'verified_activation' then
        starts := new.activation_verified_at;
    end if;
    if starts is null or (needs_serial and new.serial_number = '') then
        new.status := 'issued';
        new.activated_at := null;
        new.expires_at := null;
        return new;
    end if;
    new.activated_at := starts;
    new.expires_at := ((starts at time zone 'UTC') + case new.unit
        when 'day' then make_interval(days => new.duration)
        when 'month' then make_interval(months => new.duration)
        when 'year' then make_interval(years => new.duration)
    end) at time zone 'UTC';
    return new;
end $$;
create trigger check_card_activation before update on purchase_api.warranty_card
    for each row execute function purchase_api.check_card_activation();

create function purchase_api.check_cod_order() returns trigger
language plpgsql set search_path = pg_catalog, pg_temp as $$
begin
    if exists (
        select from purchase_api.quote_address qa join purchase.quote q on q.id = qa.quote_id
        join purchase.offer o on o.id = q.offer_id join purchase.stock s on s.id = o.stock_id
        where q.id = new.id and qa.payment_method = 'cod'
          and not purchase_api.cod_allowed(qa.address_id, s.branch_id)
    ) then raise exception 'DELIVERY_OUT_OF_RANGE'; end if;
    return new;
end $$;
create trigger check_cod_order before insert on purchase.purchase_order
    for each row execute function purchase_api.check_cod_order();

-- Operator-only evidence entry and customer-owned claim opening share the standard replay journal.
create function purchase_api.acceptance_write(op text, data jsonb, token_hash text, key text, fingerprint text)
returns table(status integer, body jsonb) language plpgsql security definer
set search_path = pg_catalog, pg_temp as $$
declare
    actor purchase_api.principal;
    final_actor purchase_api.principal;
    replay catalog.request_result;
    card purchase_api.warranty_card;
    claim purchase_api.warranty_claim;
    proof text := btrim(data->>'evidenceRef');
    serial text;
    now_at timestamptz;
    answer jsonb;
begin
    actor := purchase_api.http_actor(token_hash, case when op = 'claim/open' then 'customer' else 'admin' end);
    if key is null or key !~ '^[A-Za-z0-9:._-]{1,200}$' or fingerprint is null or fingerprint !~ '^[a-f0-9]{64}$'
       or jsonb_typeof(data) <> 'object' then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
    perform pg_advisory_xact_lock(hashtextextended(actor.login::text || '|acceptance|' || op || '|' || key, 0));
    final_actor := purchase_api.http_actor(token_hash, actor.actor, true);
    if final_actor.login <> actor.login or final_actor.customer_id is distinct from actor.customer_id then
        raise exception 'ACCESS_DENIED' using errcode = '42501';
    end if;
    select * into replay from catalog.request_result r
     where r.login = actor.login and r.operation = 'acceptance/' || op and r.resource = 'acceptance' and r.request_key = key;
    if found then
        if replay.fingerprint <> fingerprint then raise exception 'IDEMPOTENCY_KEY_REUSED'; end if;
        return query select replay.status, replay.body;
        return;
    end if;
    now_at := clock_timestamp();

    if op = 'distance/verify' then
        insert into purchase_api.verified_road_distance(address_id, branch_id, road_km, evidence_ref, verified_by)
        values ((data->>'addressId')::bigint, (data->>'branchId')::bigint, (data->>'roadKm')::numeric, proof, actor.login)
        on conflict (address_id, branch_id) do update set road_km = excluded.road_km, evidence_ref = excluded.evidence_ref,
            verified_at = now_at, verified_by = actor.login;
        answer := jsonb_build_object('verified', true);
    elsif op = 'offer/verify' then
        if (data->>'offerListedAt')::timestamptz > now_at then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
        insert into catalog.offer_selection_evidence(offer_id, merchant_registered_at, offer_listed_at, completed_orders,
            reliability_percent, courier_road_km, evidence_ref, verified_by)
        values ((data->>'offerId')::bigint, (data->>'merchantRegisteredAt')::timestamptz,
            (data->>'offerListedAt')::timestamptz, (data->>'completedOrders')::int,
            (data->>'reliabilityPercent')::numeric, (data->>'courierRoadKm')::numeric, proof, actor.login)
        on conflict (offer_id) do update set merchant_registered_at = excluded.merchant_registered_at,
            offer_listed_at = excluded.offer_listed_at, completed_orders = excluded.completed_orders,
            reliability_percent = excluded.reliability_percent, courier_road_km = excluded.courier_road_km,
            evidence_ref = excluded.evidence_ref, verified_at = now_at, verified_by = actor.login;
        answer := jsonb_build_object('verified', true);
    elsif op = 'warranty/start-policy' then
        insert into catalog.warranty_start_policy(submission_id, revision_number, option_index, start_event, serial_required, approved_by)
        values ((data->>'submissionId')::uuid, (data->>'revision')::int, (data->>'optionIndex')::int,
            data->>'startEvent', (data->>'serialRequired')::boolean, actor.login);
        answer := jsonb_build_object('approved', true);
    elsif op = 'warranty/unit' then
        if proof is null or length(proof) not between 1 and 200 then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
        select * into card from purchase_api.warranty_card w where w.id = (data->>'cardId')::uuid for update;
        if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
        serial := coalesce(nullif(btrim(data->>'serialNumber'), ''), card.serial_number);
        if card.status <> 'issued' or card.source_quote_id is null or length(serial) > 100 or
            (card.serial_number <> '' and serial <> card.serial_number) then raise exception 'WARRANTY_STATE_CONFLICT'; end if;
        update purchase_api.warranty_card w
           set serial_number = serial, proof_ref = proof, status = 'active',
               activation_verified_at = case when data->'verifyActivation' = 'true'::jsonb
                    then coalesce(w.activation_verified_at, now_at) else w.activation_verified_at end
         where w.id = card.id returning * into card;
        answer := jsonb_build_object('cardId', card.id, 'status', card.status);
    elsif op = 'claim/open' then
        select * into card from purchase_api.warranty_card w
         where w.id = (data->>'cardId')::uuid and w.customer_id = actor.customer_id for update;
        if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
        if card.status not in ('active', 'claimed') or card.expires_at is null or card.activated_at is null or card.activated_at > now_at
           or card.expires_at <= now_at then raise exception 'WARRANTY_CLAIM_OUTSIDE_TERM'; end if;
        insert into purchase_api.warranty_claim(card_id, customer_id, description)
        values (card.id, actor.customer_id, btrim(data->>'description')) returning * into claim;
        answer := jsonb_build_object('claimId', claim.id, 'status', claim.status, 'openedAt', claim.opened_at);
    else
        raise exception 'INVALID_INPUT' using errcode = '22023';
    end if;
    insert into catalog.request_result(login, operation, resource, request_key, fingerprint, status, body)
    values (actor.login, 'acceptance/' || op, 'acceptance', key, fingerprint, 201, answer);
    return query select 201, answer;
end $$;

create function purchase_api.warranty_details(token_hash text, ids uuid[]) returns jsonb
language plpgsql security definer set search_path = pg_catalog, pg_temp as $$
declare
    actor purchase_api.principal := purchase_api.http_actor(token_hash, 'customer');
    answer jsonb;
begin
    select coalesce(jsonb_object_agg(w.id, jsonb_build_object(
        'serialNumber', case when w.source_quote_id is not null then nullif(w.serial_number, '') end,
        'activatedAt', w.activated_at, 'expiresAt', w.expires_at, 'guarantorKind', w.guarantor_kind,
        'exclusions', w.exclusions, 'claimProcedure', w.claim_procedure, 'startTerms', w.start_terms,
        'replacementTerms', w.replacement_terms,
        'activationPending', case when w.status = 'issued' then
            case when coalesce(s.start_event, p.start_event) is null then 'awaiting_policy'
                 when (case when s.start_event is null then p.serial_required else s.serial_required end)
                       and w.serial_number = '' then 'awaiting_serial'
                 else 'awaiting_start_event' end end,
        'claims', coalesce((select jsonb_agg(jsonb_build_object('claimId', c.id, 'status', c.status,
                     'description', c.description, 'openedAt', c.opened_at) order by c.opened_at)
             from purchase_api.warranty_claim c where c.card_id = w.id and c.customer_id = actor.customer_id), '[]'::jsonb)
    )), '{}'::jsonb) into answer
      from purchase_api.warranty_card w
      left join purchase_api.quote_catalog_snapshot s on s.quote_id = w.source_quote_id
      left join catalog.warranty_start_policy p on p.submission_id = s.submission_id and p.revision_number = s.revision_number
        and p.option_index = s.option_index
     where w.customer_id = actor.customer_id and w.id = any(ids);
    return answer;
end $$;

create function purchase_api.customer_catalog_read(op text, data jsonb, token_hash text) returns jsonb
language plpgsql security definer set search_path = pg_catalog, pg_temp as $$
declare image catalog.media_asset;
begin
    perform purchase_api.http_actor(token_hash, 'customer');
    if op = 'customer/media' then
        select m.* into image from catalog.media_asset m
        join catalog.submission_publication p on p.sku_id = (data->>'skuId')::bigint
        join catalog.submission s on s.id = p.submission_id and s.current_revision = p.published_revision
        join catalog.submission_revision r on r.submission_id = s.id and r.revision_number = s.current_revision
        where m.id = (data->>'assetId')::uuid and s.state = 'pending_review'
          and r.content->'mediaAssetIds' ? m.id::text limit 1;
        if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
        return jsonb_build_object('contentType', image.content_type, 'bytes', encode(image.content, 'base64'));
    end if;
    if op <> 'customer/catalog' then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;

    return (select jsonb_build_object('items', coalesce(jsonb_agg(jsonb_build_object(
        'submissionId', p.submission_id, 'publishedRevision', p.published_revision,
        'skuId', sk.id::text, 'skuName', sk.name, 'title', coalesce(r.content->>'suggestedTitle', sk.name),
        'brand', r.content->>'brand', 'model', r.content->>'model', 'color', r.content->>'color',
        'storageGb', r.content->'storageGb', 'ramGb', r.content->'ramGb', 'description', r.content->>'description',
        'mediaIds', coalesce(r.content->'mediaAssetIds', '[]'::jsonb), 'approvedAt', p.approved_at,
        'availableStock', stock.available, 'codEligible', stock.cod, 'isRestaurant', stock.restaurant,
        'codMaxRoadKm', stock.cod_limit, 'warrantyOptions', options.items
    ) order by p.approved_at desc, p.submission_id), '[]'::jsonb))
    from catalog.submission_publication p
    join catalog.submission s on s.id = p.submission_id and s.current_revision = p.published_revision
    join catalog.submission_revision r on r.submission_id = s.id and r.revision_number = s.current_revision
    join purchase.sku sk on sk.id = p.sku_id
    cross join lateral (
        select coalesce(sum(st.on_hand - st.held - st.allocated), 0) as available,
            coalesce(bool_or(bp.is_restaurant and bp.city = 'Sanaa' and bp.cod_enabled), false) as cod,
            coalesce(bool_or(bp.is_restaurant), false) as restaurant,
            coalesce(max(case when bp.operations_approved then bp.cod_max_road_km else least(bp.cod_max_road_km, 5) end)
                filter (where bp.is_restaurant and bp.city = 'Sanaa' and bp.cod_enabled), 5) as cod_limit
        from purchase.stock st left join catalog.branch_profile bp on bp.branch_id = st.branch_id
        where st.sku_id = p.sku_id and exists (
            select from catalog.warranty_commitment c
            join purchase.offer o on o.id = c.offer_id
            join purchase_api.eligible_offer e on e.offer_id = o.id
            join catalog.offer_selection_evidence v on v.offer_id = o.id
            where c.submission_id = p.submission_id and c.revision_number = p.published_revision and o.stock_id = st.id
              and ((v.completed_orders < 10 and v.merchant_registered_at > statement_timestamp() - interval '30 days')
                   or v.reliability_percent >= 90)
        )
    ) stock
    cross join lateral (
        select coalesce(jsonb_agg(jsonb_build_object(
            'optionIndex', a.option_index, 'saleAmount', a.sale_amount::text,
            'duration', w.terms->'duration', 'unit', w.terms->>'unit', 'guarantorKind', w.terms->>'guarantorKind',
            'coverage', w.terms->>'coverage', 'exclusions', w.terms->>'exclusions',
            'claimProcedure', w.terms->>'claimProcedure', 'startTerms', w.terms->>'startTerms',
            'replacementTerms', w.terms->>'replacementTerms'
        ) order by a.option_index), '[]'::jsonb) as items
        from catalog.warranty_approval a
        cross join lateral (select r.content->'warrantyOptions'->a.option_index as terms) w
        where a.submission_id = p.submission_id and a.revision_number = p.published_revision and exists (
            select from catalog.warranty_commitment c where c.submission_id = a.submission_id
                and c.revision_number = a.revision_number and c.option_index = a.option_index
        )
    ) options where s.state = 'pending_review');
end $$;

revoke all on purchase_api.warranty_claim from public;
revoke all on function purchase_api.check_card_activation(), purchase_api.check_cod_order(),
    purchase_api.acceptance_write(text,jsonb,text,text,text), purchase_api.warranty_details(text,uuid[]),
    purchase_api.customer_catalog_read(text,jsonb,text) from public;
commit;
