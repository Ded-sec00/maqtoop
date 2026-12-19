-- Additive admin operations completion, RBAC permission management (A82),
-- UI preferences (A32), scoped financial reports (A77), SKU mapping (A59),
-- support tickets & follow-up (A18/A65), withdrawal review (A74), restore drill log (A50/A86),
-- structured read/lock enforcement for remaining 42 screens, and E2E catalog/POS fixes.
begin;

-- 1) Fix catalog review list to support 'approved' (published current revision) in demo/027+
--    and include published/approval metadata in review list items.
create or replace function catalog.review_submission_json(sid uuid) returns jsonb
language sql volatile set search_path = pg_catalog, catalog, pg_temp as $$
 select catalog.submission_json(s.id) || jsonb_build_object(
  'merchantId', m.id::text,
  'merchantName', m.name,
  'createdAt', to_char(s.created_at at time zone 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"')
 )
 from catalog.submission s
 join purchase.merchant m on m.id = s.merchant_id
 where s.id = sid;
$$;

create or replace function purchase_api.catalog_review_list(data jsonb, token_hash text) returns jsonb
language plpgsql security definer set search_path = pg_catalog, catalog, purchase_api, pg_temp as $$
declare
 mid bigint;
 bid bigint;
 branch_merchant bigint;
 cursor_id uuid;
 cursor_created timestamptz;
 page_size integer;
 query_text text;
 requested_state text;
 items jsonb;
 more boolean;
 key_name text;
begin
 perform purchase_api.http_actor(token_hash, 'admin');
 if jsonb_typeof(data) is distinct from 'object'
  or data - array['q','state','merchantId','branchId','limit','cursor'] <> '{}'::jsonb
  or jsonb_typeof(data->'q') is distinct from 'string' or length(data->>'q') > 100
  or jsonb_typeof(data->'state') is distinct from 'string'
  or data->>'state' not in ('all','draft','pending_review','changes_requested','rejected','withdrawn','approved')
  or jsonb_typeof(data->'limit') is distinct from 'number' or (data->>'limit') !~ '^[1-9][0-9]{0,2}$'
 then
  raise exception 'INVALID_INPUT' using errcode = '22023';
 end if;
 page_size := (data->>'limit')::integer;
 query_text := data->>'q';
 requested_state := data->>'state';
 if page_size > 100 then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
 foreach key_name in array array['merchantId','branchId'] loop
  if data ? key_name and (jsonb_typeof(data->key_name) is distinct from 'string' or (data->>key_name) !~ '^[1-9][0-9]{0,18}$') then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;
 end loop;
 mid := (data->>'merchantId')::bigint;
 bid := (data->>'branchId')::bigint;
 if mid is not null then
  perform 1 from purchase.merchant where id = mid for share;
  if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
 end if;
 if bid is not null then
  select merchant_id into branch_merchant from purchase.branch where id = bid for share;
  if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
  if mid is not null and branch_merchant <> mid then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
 end if;
 if data ? 'cursor' then
  if jsonb_typeof(data->'cursor') is distinct from 'string' then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
  cursor_id := (data->>'cursor')::uuid;
  select created_at into cursor_created from catalog.submission where id = cursor_id for share;
  if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
 end if;
 perform purchase_api.http_actor(token_hash, 'admin', true);
 select coalesce(jsonb_agg(catalog.review_submission_json(x.id) order by x.created_at, x.id), '[]'::jsonb) into items
 from (
  select s.id, s.created_at
  from catalog.submission s
  join catalog.submission_revision r on r.submission_id = s.id and r.revision_number = s.current_revision
  where (
    requested_state = 'all'
    or (requested_state = 'approved' and exists (
      select from catalog.submission_publication pub
      where pub.submission_id = s.id and pub.published_revision = s.current_revision
    ))
    or (requested_state <> 'approved' and s.state = requested_state)
  )
   and (mid is null or s.merchant_id = mid)
   and (bid is null or s.branch_id = bid)
   and (
     query_text = ''
     or strpos(lower(r.content->>'brand'), lower(query_text)) > 0
     or strpos(lower(r.content->>'model'), lower(query_text)) > 0
     or strpos(lower(coalesce(r.content->>'suggestedTitle', '')), lower(query_text)) > 0
   )
   and (cursor_id is null or (s.created_at, s.id) > (cursor_created, cursor_id))
  order by s.created_at, s.id limit page_size + 1
 ) x;
 more := jsonb_array_length(items) > page_size;
 if more then items := items - page_size; end if;
 return jsonb_build_object(
  'items', items,
  'hasMore', more,
  'nextCursor', case when more then items->(page_size - 1)->>'id' else null end,
  'publicationEnabled', false
 );
end $$;

-- 2) Fix warranty/start-policy partial-failure retry safety (preserve immutable trigger).
create or replace function purchase_api.acceptance_write(op text, data jsonb, token_hash text, key text, fingerprint text)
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
            data->>'startEvent', (data->>'serialRequired')::boolean, actor.login)
        on conflict (submission_id, revision_number, option_index) do nothing;
        if not found then
            if not exists (
                select from catalog.warranty_start_policy p
                 where p.submission_id = (data->>'submissionId')::uuid
                   and p.revision_number = (data->>'revision')::int
                   and p.option_index = (data->>'optionIndex')::int
                   and p.start_event = data->>'startEvent'
                   and p.serial_required = (data->>'serialRequired')::boolean
            ) then
                raise exception 'CATALOG_STATE_CONFLICT';
            end if;
        end if;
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

-- 3) Add branchName, skuId, cashier, cashShift to POS invoice payload while keeping existing keys intact.
create or replace function catalog.local_pos_invoice(s catalog.pos_sale) returns jsonb
language sql stable set search_path = pg_catalog, pg_temp as $$
    select jsonb_build_object(
        'id', s.id::text,
        'branchId', s.branch_id::text,
        'merchantId', s.merchant_id::text,
        'branchName', coalesce((select bp.name from catalog.branch_profile bp where bp.branch_id = s.branch_id), 'الفرع ' || s.branch_id::text),
        'skuId', s.sku_id::text,
        'cashier', coalesce((select nullif(pr.display_name, '') from purchase_api.principal pr where pr.login = s.created_by), s.created_by::text),
        'cashShift', s.cash_shift::text,
        'title', s.title,
        'quantity', s.quantity,
        'unitAmount', s.unit_amount::text,
        'total', (s.quantity * s.unit_amount)::text,
        'createdAt', s.created_at
    )
$$;

-- 3b) Fix options/admin-branches outer-join row lock (for share -> for share of b).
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
        select coalesce(jsonb_agg(jsonb_build_object('merchantId', x.id::text, 'merchantName', x.name) order by x.id), '[]'::jsonb)
          into items from (select m.id, m.name from purchase.merchant m where m.id = any(locked_ids) order by m.id limit page_size + 1) x;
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

-- 4) Admin operations completion schema inside admin_ops.
create table admin_ops.ops_request_result (
 actor uuid not null references purchase_api.account(id),
 operation text not null,
 resource text not null,
 request_key text not null,
 fingerprint text not null,
 status integer not null,
 body jsonb not null,
 created_at timestamptz not null default clock_timestamp(),
 primary key (actor, operation, resource, request_key)
);

create table admin_ops.permission_audit (
 id bigint generated always as identity primary key,
 actor_account uuid not null references purchase_api.account(id),
 target_account uuid not null references purchase_api.account(id),
 screen text not null,
 action text not null check (action in ('grant', 'revoke')),
 reason text not null check (length(btrim(reason)) between 1 and 500),
 request_key text not null,
 recorded_at timestamptz not null default clock_timestamp()
);
create trigger immutable_permission_audit before update or delete on admin_ops.permission_audit
 for each row execute function catalog.immutable();

create table admin_ops.user_preference (
 actor uuid primary key references purchase_api.account(id),
 font_size integer not null check (font_size between 12 and 24),
 page_size integer not null check (page_size between 5 and 100),
 revision integer not null default 1 check (revision > 0),
 updated_at timestamptz not null default clock_timestamp()
);

create table admin_ops.sku_mapping (
 id uuid primary key default gen_random_uuid(),
 merchant_id bigint not null references purchase.merchant(id),
 branch_id bigint not null,
 source_system text not null check (length(btrim(source_system)) between 1 and 100),
 external_code text not null check (length(btrim(external_code)) between 1 and 120),
 sku_id bigint not null references purchase.sku(id),
 active boolean not null default true,
 version integer not null default 1 check (version > 0),
 created_by name not null references purchase_api.principal(login),
 updated_by name not null references purchase_api.principal(login),
 created_at timestamptz not null default clock_timestamp(),
 updated_at timestamptz not null default clock_timestamp(),
 foreign key (branch_id, merchant_id) references purchase.branch(id, merchant_id),
 unique (branch_id, source_system, external_code)
);

create sequence admin_ops.support_ticket_seq start with 1;
create table admin_ops.support_ticket (
 id bigint generated always as identity primary key,
 ticket_ref text not null unique,
 order_id bigint references purchase.purchase_order(id),
 claim_id uuid references purchase_api.warranty_claim(id),
 issue_kind text not null check (length(btrim(issue_kind)) between 1 and 120),
 channel text not null check (channel in ('internal','in_app','phone','whatsapp_manual','sms_manual')),
 priority text not null check (priority in ('low','normal','high','urgent')),
 status text not null default 'open' check (status in ('open','in_progress','waiting_customer','resolved','closed')),
 assigned_account uuid references purchase_api.account(id),
 summary text not null check (length(btrim(summary)) between 1 and 2000),
 version integer not null default 1 check (version > 0),
 created_by name not null references purchase_api.principal(login),
 created_at timestamptz not null default clock_timestamp(),
 updated_at timestamptz not null default clock_timestamp()
);

create table admin_ops.support_ticket_note (
 id bigint generated always as identity primary key,
 ticket_id bigint not null references admin_ops.support_ticket(id),
 visibility text not null check (visibility in ('internal','customer_draft')),
 body text not null check (length(btrim(body)) between 1 and 2000),
 author_account uuid not null references purchase_api.account(id),
 created_at timestamptz not null default clock_timestamp()
);
create trigger immutable_support_ticket_note before update or delete on admin_ops.support_ticket_note
 for each row execute function catalog.immutable();

create table admin_ops.withdrawal_review (
 request_id uuid primary key references catalog.merchant_record(id),
 decision text not null check (decision in ('approved_for_manual_payout','rejected')),
 note text not null check (length(btrim(note)) between 1 and 500),
 reviewer_account uuid not null references purchase_api.account(id),
 reviewed_at timestamptz not null default clock_timestamp()
);
create trigger immutable_withdrawal_review before update or delete on admin_ops.withdrawal_review
 for each row execute function catalog.immutable();

create table admin_ops.restore_drill_log (
 id uuid primary key default gen_random_uuid(),
 backup_ref text not null check (length(btrim(backup_ref)) between 1 and 200),
 environment text not null check (length(btrim(environment)) between 1 and 120),
 files_status text not null check (files_status in ('passed','failed')),
 reconciliation_status text not null check (reconciliation_status in ('passed','failed')),
 rpo_minutes integer check (rpo_minutes is null or rpo_minutes >= 0),
 rto_seconds integer check (rto_seconds is null or rto_seconds >= 0),
 manifest_sha256 text check (manifest_sha256 is null or manifest_sha256 ~ '^[a-f0-9]{64}$'),
 notes text not null check (length(btrim(notes)) between 1 and 2000),
 recorded_by uuid not null references purchase_api.account(id),
 recorded_at timestamptz not null default clock_timestamp()
);
create trigger immutable_restore_drill_log before update or delete on admin_ops.restore_drill_log
 for each row execute function catalog.immutable();

revoke all on admin_ops.ops_request_result, admin_ops.permission_audit, admin_ops.user_preference,
 admin_ops.sku_mapping, admin_ops.support_ticket, admin_ops.support_ticket_note,
 admin_ops.withdrawal_review, admin_ops.restore_drill_log from public;
revoke all on sequence admin_ops.support_ticket_seq from public;

-- Canonical 79-screen catalog matching DeskMap.cs (A02..A38, A45..A86).
create function admin_ops.screen_catalog()
returns table(screen text, title text, kind text, executable boolean, batch integer, blocker_code text, locked_reason text)
language sql immutable set search_path = pg_catalog, pg_temp as $$
 values
 ('A02','لوحة إدارة مقطوب','read',true,0,null,null),
 ('A03','الطلبات الرئيسية','read',true,0,null,null),
 ('A04','تفاصيل الطلب','workflow',true,0,null,null),
 ('A05','إضافة طلب داخلي احتياطي','draft_locked',false,1,'ORDER_POLICY_PENDING','إنشاء الطلبات الداخلية بانتظار اعتماد سياسة التسعير والعميل والدفع'),
 ('A06','مخزن مقطوب','read',true,0,null,null),
 ('A07','اعتماد استلام المخزن من التاجر','draft_locked',false,1,'MULTI_CITY_WAREHOUSE_PENDING','استلام مخزن مقطوب خارج صنعاء وتوثيق الباركود بانتظار إطلاق الشحن'),
 ('A08','الكتالوج المركزي والمخزون','workflow',true,0,null,null),
 ('A09','مراجعة منتج','workflow',true,0,null,null),
 ('A10','الأقسام والخصائص','posting_026',true,0,null,null),
 ('A11','قائمة التجار','workflow',true,0,null,null),
 ('A12','ملف تاجر وإعداد العمولات','workflow',true,0,null,null),
 ('A13','نموذج اتفاقية التاجر','draft_locked',false,2,'CONTRACT_POLICY_PENDING','عقود واتفاقيات التجار الرسمية بانتظار اعتماد النموذج القانوني'),
 ('A14','العملاء والموردون','read',true,0,null,null),
 ('A15','لوحة التوصيل والإسناد','read',true,0,null,null),
 ('A16','مراجعة إثبات التسليم','ops_read',false,1,'SMS_PROVIDER_MISSING','تجاوز إثبات التسليم وبديل SMS بانتظار عقد مزود الرسائل وسياسة التحرير'),
 ('A17','مناطق التوصيل وشركات الشحن','draft_locked',false,1,'DEF_01_FEE_SCHEDULE_PENDING','مناطق التوصيل خارج صنعاء وجداول الرسوم بانتظار اعتماد DEF-01'),
 ('A18','الدعم والشكاوى والاستبدال','ops_write',true,3,null,null),
 ('A19','قرار الاستبدال والمسؤولية','draft_locked',false,1,'R17_DECISION_POLICY_PENDING','قرار الاستبدال وتغريم الأطراف بانتظار اعتماد قواعد R17 المالية'),
 ('A20','المدفوعات والمطابقة','read',true,0,null,null),
 ('A21','المستحقات والسحب','read',true,0,null,null),
 ('A22','الحسابات والسندات','read',true,0,null,null),
 ('A23','سند مالي جديد','posting_026',true,0,null,null),
 ('A24','دليل سعر العملات','posting_026',true,0,null,null),
 ('A25','جهات التحصيل والدفع','draft_locked',false,2,'MISSING_PROVIDER_CONTRACT','جهات التحصيل والدفع الحقيقية محجوبة بانتظار عقود المحافظ وSandbox (DEF-06)'),
 ('A26','التسويق والمحتوى','draft_locked',false,3,'MARKETING_POLICY_PENDING','الحملات الترويجية وتوزيع خصم 6123 بانتظار اعتماد قواعد السلة'),
 ('A27','الإشعارات وقوالب الرسائل','draft_locked',false,3,'MISSING_MESSAGING_CONTRACT','إرسال SMS/Push/WhatsApp محجوب بانتظار عقود مزودي الرسائل (DEF-06)'),
 ('A28','التقارير ولوحة المتابعة','read',true,0,null,null),
 ('A29','الموظفون والرواتب','read',true,0,null,null),
 ('A30','نموذج عقد توظيف','draft_locked',false,3,'DEF_05_HR_POLICY_PENDING','أرشفة عقود التوظيف الموقعة بانتظار اعتماد نماذج HR المحمية (DEF-05)'),
 ('A31','الصلاحيات وسجل التدقيق','read',true,0,null,null),
 ('A32','الإعدادات والتشغيل','ops_write',true,3,null,null),
 ('A33','الاستثناءات والضمانات','draft_locked',false,1,'EXCEPTION_POLICY_PENDING','لائحة استثناءات التسليم ومهلة العيوب بانتظار اعتماد التشغيل'),
 ('A34','المشتريات والمبيعات والفواتير','read',true,0,null,null),
 ('A35','مراجعة إجراء مالي','draft_locked',false,2,'APPROVAL_RULE_PENDING','سياسة اعتماد الإجراءات المالية (فردي أم ثنائي) بانتظار القرار'),
 ('A36','مركز العمليات والتنبيهات','read',true,0,null,null),
 ('A37','إعدادات المتجر وقواعد الطلب','workflow',true,0,null,null),
 ('A38','ترتيب واجهة مقطوب','draft_locked',false,3,'STOREFRONT_LAYOUT_PENDING','ترتيب المتجر للتطبيقات المحمولة بانتظار عقد واجهة العميل'),
 ('A45','فروقات التحصيل والتسوية','draft_locked',false,2,'SETTLEMENT_POLICY_PENDING','تسوية فروقات المزودين والحساب 2113 بانتظار عقود المزودين وDEC-01/03'),
 ('A46','أجهزة الموظفين والجلسات','workflow',true,0,null,null),
 ('A47','إدارة بطاقات الهدايا','draft_locked',false,3,'DEF_03_GIFTCARD_PENDING','إصدار بطاقات الهدايا بقيد محاسبي وصلاحية بانتظار حسم DEF-03'),
 ('A48','دردشة خدمة العملاء الداخلية','workflow',true,0,null,null),
 ('A49','مساعد الإدارة','draft_locked',false,3,'MISSING_AI_PROVIDER','مساعد AI عبر الخادم محجوب بانتظار عقد المزود وحدود بيانات الرواتب (DEF-06)'),
 ('A50','النسخ الاحتياطي والاستعادة','ops_read',true,3,null,null),
 ('A51','توزيع الطلب على التجار','draft_locked',false,1,'DEF_05_ALLOCATION_PENDING','إعادة إسناد الطلب بين التجار وقواعد التعادل بانتظار حسم DEC-05'),
 ('A52','البدائل والإلغاء الجزئي','draft_locked',false,1,'PARTIAL_CANCEL_POLICY_PENDING','البدائل بعد الدفع والإلغاء الجزئي بانتظار سياسة التسوية وموافقة العميل'),
 ('A53','بطاقة حركة مخزون مقطوب','read',true,0,null,null),
 ('A54','جرد المخزن وتسوية الفروقات','posting_026',true,0,null,null),
 ('A55','تحويل مخزني داخلي','posting_026',true,0,null,null),
 ('A56','تجميع الطرود وتسليم الشحنة','draft_locked',false,1,'SHIPPING_CARRIER_PENDING','تجميع الطرود وشركات الشحن بانتظار عقود الناقلين ومسار خارج صنعاء'),
 ('A57','مقارنة عروض الموردين','read',true,0,null,null),
 ('A58','فحص الأجهزة والضمان','ops_read',false,2,'R08_USED_DEVICE_PENDING','فحص الأجهزة المستعملة واللوحيات واللابتوبات بانتظار اعتماد معايير R08'),
 ('A59','فروع التاجر وربط المنتجات','ops_write',true,2,null,null),
 ('A60','ملف العميل','read',true,0,null,null),
 ('A61','ملف مورد مقطوب','posting_026',true,0,null,null),
 ('A62','ملف المندوب وعهدته','read',true,0,null,null),
 ('A63','تفاصيل الشحنة والتتبع','workflow',true,0,null,null),
 ('A64','توصيل المطاعم ومسافة الطريق','ops_read',false,1,'DEF_01_MAPS_PENDING','حد المسافة النهائي للمطاعم وعقد الخرائط بانتظار اعتماد DEF-01 وDEF-06'),
 ('A65','ملف الشكوى والتواصل','ops_write',true,3,null,null),
 ('A66','تنفيذ الاستبدال والاسترجاع','draft_locked',false,1,'R17_RETURN_STOCK_PENDING','تنفيذ استلام المرتجع واستبدال الجهاز يعتمد على حسم R17 في A19'),
 ('A67','السلة المشتركة والمكافآت','draft_locked',false,3,'REWARD_POLICY_PENDING','مكافآت السلة المشتركة بانتظار تحديد النسبة وحساب التمويل (R18)'),
 ('A68','محرر الحملات والكوبونات','draft_locked',false,3,'COUPON_POLICY_PENDING','تطبيق الكوبونات على الطلبات بانتظار قواعد توزيع خصم 6123'),
 ('A69','دليل الحسابات','posting_026',true,0,null,null),
 ('A70','القيد المحاسبي والعكس','posting_026',true,0,null,null),
 ('A71','الفترات والإقفال','draft_locked',false,2,'ACCOUNTING_CAP_NOT_CONFIGURED','إقفال الفترات وحساب تقريب 7291 محجوب بانتظار اعتماد السقف والدورية'),
 ('A72','المصارفة وفروق العملة','draft_locked',false,2,'FX_JOURNAL_POLICY_PENDING','ترحيل المصارفة وفروق العملة بانتظار اعتماد حسابات التقاص من المحاسب'),
 ('A73','محفظة العميل وطلبات الشحن','draft_locked',false,2,'WALLET_PROVIDER_PENDING','شحن محفظة العميل بانتظار عقد المزود وضوابط عدم السحب النقدي'),
 ('A74','تفصيل مستحق التاجر والسحب','ops_write',true,2,null,null),
 ('A75','فاتورة شراء واستلام','posting_026',true,0,null,null),
 ('A76','فاتورة بيع ورد المبلغ','ops_read',false,2,'DEC_03_REFUND_PENDING','الرد المالي للفواتير محجوب بانتظار قواعد الاسترداد وعقود المزودين (DEC-03)'),
 ('A77','الكشوف والتقارير المالية','ops_read',true,2,null,null),
 ('A78','ملف الموظف والأرشيف','posting_026',true,0,null,null),
 ('A79','الحضور والإجازات','posting_026',true,0,null,null),
 ('A80','السلف والأقساط','draft_locked',false,2,'DEF_05_ADVANCE_POLICY_PENDING','جدولة سلف الموظفين والخصم من الراتب بانتظار اعتماد لوائح HR (DEF-05)'),
 ('A81','مسير الرواتب','draft_locked',false,2,'DEF_05_PAYROLL_PENDING','اعتماد وصرف مسير الرواتب بانتظار معادلات الاستقطاع والعمولات (DEF-05)'),
 ('A82','محرر الأدوار والصلاحيات','ops_write',true,2,null,null),
 ('A83','مراقبة المزامنة دون اتصال','draft_locked',false,3,'DEF_02_OFFLINE_PENDING','مراقبة تعارض البيع دون اتصال مؤجلة حتى اعتماد حصص R19 في الدفعة F (DEF-02)'),
 ('A84','إدارة التكاملات','draft_locked',false,3,'DEF_06_PROVIDER_CONTRACTS','ربط المحافظ والخرائط والرسائل وAI محجوب بانتظار العقود الرسمية (DEF-06)'),
 ('A85','تفاصيل بطاقة الهدية','draft_locked',false,3,'DEF_03_GIFTCARD_PENDING','تتبع واستهلاك رصيد بطاقات الهدايا بانتظار قواعد DEF-03'),
 ('A86','تفاصيل اختبار الاستعادة','ops_write',true,3,null,null)
$$;
revoke execute on function admin_ops.screen_catalog() from public;

create function admin_ops.has_screen_permission(uid uuid, screen_id text, p purchase_api.principal)
returns boolean language plpgsql stable set search_path = pg_catalog, admin_ops, purchase_api, pg_temp as $$
begin
 if screen_id = 'A82' then
  if exists (select 1 from admin_ops.permission x where x.actor = uid and x.screen = 'A82') then
   return true;
  end if;
  if exists (select 1 from admin_ops.permission_audit pa where pa.target_account = uid and pa.screen = 'A82' and pa.action = 'revoke') then
   return false;
  end if;
  if p.login = 'maqtoop_local_first_admin' then
   return true;
  end if;
  if not exists (select 1 from admin_ops.permission where screen = 'A82')
     and uid = (select a.id from purchase_api.account a join purchase_api.principal pr on pr.login = a.principal_login
                where pr.actor = 'admin' and a.active order by a.created_at, a.id limit 1) then
   return true;
  end if;
  return false;
 end if;
 return exists (select 1 from admin_ops.permission x where x.actor = uid and x.screen = screen_id);
end $$;
revoke execute on function admin_ops.has_screen_permission(uuid, text, purchase_api.principal) from public;

create function purchase_api.admin_ops_read(operation text, params jsonb, token_digest text)
returns jsonb language plpgsql security definer
set search_path = pg_catalog, admin_ops, catalog, purchase, purchase_api, pg_temp as $$
declare
 p purchase_api.principal;
 uid uuid;
 target_id uuid;
 scr text;
 rep_type text;
 cur text;
 acct text;
 from_dt date;
 to_dt date;
 opening_bal numeric := 0;
 screen_row record;
begin
 p := purchase_api.http_actor(token_digest, 'admin', true);
 select account_id into strict uid from purchase_api.http_session where token_hash = token_digest;
 if params is null or jsonb_typeof(params) <> 'object' then
  raise exception 'INVALID_INPUT' using errcode = '22023';
 end if;

 if operation = 'permissions/list' then
  if not admin_ops.has_screen_permission(uid, 'A82', p) then
   raise exception 'ACCESS_DENIED' using errcode = '42501';
  end if;
  if params - array['accountId'] <> '{}'::jsonb then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
  if params ? 'accountId' then
   target_id := (params->>'accountId')::uuid;
   if not exists (select 1 from purchase_api.account a join purchase_api.principal pr on pr.login = a.principal_login
                  where a.id = target_id and pr.actor = 'admin') then
    raise exception 'NOT_FOUND' using errcode = 'P0002';
   end if;
  end if;
  return jsonb_build_object(
   'currentAccountId', uid::text,
   'accounts', coalesce((
    select jsonb_agg(jsonb_build_object(
     'accountId', a.id::text,
     'loginName', a.login_name,
     'displayName', coalesce(nullif(pr.display_name, ''), a.login_name),
     'active', a.active and pr.active,
     'isBootstrapAdmin', pr.login = 'maqtoop_local_first_admin',
     'canManagePermissions', admin_ops.has_screen_permission(a.id, 'A82', pr),
     'screens', coalesce((select jsonb_agg(pm.screen order by pm.screen) from admin_ops.permission pm where pm.actor = a.id), '[]'::jsonb)
    ) order by a.created_at, a.login_name)
    from purchase_api.account a
    join purchase_api.principal pr on pr.login = a.principal_login
    where pr.actor = 'admin' and (target_id is null or a.id = target_id)
   ), '[]'::jsonb),
   'screens', coalesce((
    select jsonb_agg(jsonb_build_object(
     'screen', c.screen, 'title', c.title, 'kind', c.kind, 'executable', c.executable,
     'batch', c.batch, 'blockerCode', c.blocker_code, 'lockedReason', c.locked_reason
    ) order by c.screen)
    from admin_ops.screen_catalog() c
   ), '[]'::jsonb),
   'audit', coalesce((
    select jsonb_agg(jsonb_build_object(
     'id', pa.id::text,
     'actorAccountId', pa.actor_account::text,
     'actorLogin', act.login_name,
     'targetAccountId', pa.target_account::text,
     'targetLogin', tgt.login_name,
     'screen', pa.screen,
     'action', pa.action,
     'reason', pa.reason,
     'recordedAt', pa.recorded_at
    ) order by pa.id desc)
    from (select * from admin_ops.permission_audit order by id desc limit 100) pa
    join purchase_api.account act on act.id = pa.actor_account
    join purchase_api.account tgt on tgt.id = pa.target_account
   ), '[]'::jsonb)
  );

 elsif operation = 'preferences/get' then
  if params <> '{}'::jsonb then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
  return coalesce((
   select jsonb_build_object(
    'fontSize', prf.font_size,
    'pageSize', prf.page_size,
    'revision', prf.revision,
    'updatedAt', prf.updated_at
   ) from admin_ops.user_preference prf where prf.actor = uid
  ), jsonb_build_object('fontSize', 14, 'pageSize', 10, 'revision', 0, 'updatedAt', null));

 elsif operation = 'reports/run' then
  if not admin_ops.has_screen_permission(uid, 'A77', p) then
   raise exception 'ACCESS_DENIED' using errcode = '42501';
  end if;
  if params - array['reportType','account','currency','from','to'] <> '{}'::jsonb then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;
  rep_type := params->>'reportType';
  if rep_type not in ('trial_balance','account_statement','inventory_valuation','commerce_ledger') then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;
  cur := nullif(btrim(params->>'currency'), '');
  if cur is not null and cur !~ '^[A-Z]{3}$' then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
  acct := nullif(btrim(params->>'account'), '');
  if acct is not null and (acct !~ '^[A-Za-z0-9_-]{1,32}$' or acct = '-') then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
  from_dt := nullif(btrim(params->>'from'), '')::date;
  to_dt := nullif(btrim(params->>'to'), '')::date;
  if from_dt is not null and to_dt is not null and to_dt < from_dt then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;

  if rep_type = 'trial_balance' then
   return (
    with scoped as (
     select e.account, e.debit
     from admin_ops.entry e
     join admin_ops.receipt r on r.id = e.receipt
     where (from_dt is null or (r.created_at at time zone 'Asia/Aden')::date >= from_dt)
       and (to_dt is null or (r.created_at at time zone 'Asia/Aden')::date <= to_dt)
    ), opening as (
     select e.account, sum(e.debit) as net
     from admin_ops.entry e
     join admin_ops.receipt r on r.id = e.receipt
     where from_dt is not null and (r.created_at at time zone 'Asia/Aden')::date < from_dt
     group by e.account
    ), closing as (
     select e.account, sum(e.debit) as net
     from admin_ops.entry e
     join admin_ops.receipt r on r.id = e.receipt
     where to_dt is null or (r.created_at at time zone 'Asia/Aden')::date <= to_dt
     group by e.account
    ), period as (
     select account,
            coalesce(sum(debit) filter (where debit > 0), 0) as debits,
            coalesce(sum(-debit) filter (where debit < 0), 0) as credits
     from scoped group by account
    ), rows as (
     select a.code, a.label, a.kind, a.parent, a.currency,
            coalesce(o.net, 0) as opening_net,
            coalesce(pr.debits, 0) as period_debit,
            coalesce(pr.credits, 0) as period_credit,
            coalesce(c.net, 0) as closing_net
     from admin_ops.account a
     left join opening o on o.account = a.code
     left join period pr on pr.account = a.code
     left join closing c on c.account = a.code
     where (cur is null or a.currency = cur) and (acct is null or a.code = acct)
     order by a.currency, a.code
    )
    select jsonb_build_object(
     'reportType', 'trial_balance',
     'filters', jsonb_build_object('account', acct, 'currency', cur, 'from', from_dt, 'to', to_dt),
     'totals', jsonb_build_object(
      'debit', coalesce((select sum(period_debit) from rows), 0)::text,
      'credit', coalesce((select sum(period_credit) from rows), 0)::text,
      'net', coalesce((select sum(closing_net) from rows), 0)::text,
      'balanced', coalesce((select sum(period_debit) = sum(period_credit) from rows), true)
     ),
     'rows', coalesce((select jsonb_agg(jsonb_build_object(
      'code', r.code, 'label', r.label, 'kind', r.kind, 'parent', r.parent, 'currency', r.currency,
      'openingNet', r.opening_net::text, 'periodDebit', r.period_debit::text,
      'periodCredit', r.period_credit::text, 'closingNet', r.closing_net::text
     ) order by r.currency, r.code) from rows r), '[]'::jsonb)
    )
   );

  elsif rep_type = 'account_statement' then
   if acct is null then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
   if not exists (select 1 from admin_ops.account where code = acct and (cur is null or currency = cur)) then
    raise exception 'NOT_FOUND' using errcode = 'P0002';
   end if;
   select coalesce(sum(e.debit), 0) into opening_bal
   from admin_ops.entry e join admin_ops.receipt r on r.id = e.receipt
   where e.account = acct and from_dt is not null and (r.created_at at time zone 'Asia/Aden')::date < from_dt;
   return (
    with lines as (
     select r.id as receipt_id, r.screen, r.created_at, a.currency, e.debit, r.fields,
            opening_bal + sum(e.debit) over (order by r.id, e.line) as running
     from admin_ops.entry e
     join admin_ops.receipt r on r.id = e.receipt
     join admin_ops.account a on a.code = e.account
     where e.account = acct
       and (from_dt is null or (r.created_at at time zone 'Asia/Aden')::date >= from_dt)
       and (to_dt is null or (r.created_at at time zone 'Asia/Aden')::date <= to_dt)
     order by r.id, e.line
    )
    select jsonb_build_object(
     'reportType', 'account_statement',
     'filters', jsonb_build_object('account', acct, 'currency', cur, 'from', from_dt, 'to', to_dt),
     'totals', jsonb_build_object(
      'openingBalance', opening_bal::text,
      'debit', coalesce((select sum(debit) filter (where debit > 0) from lines), 0)::text,
      'credit', coalesce((select sum(-debit) filter (where debit < 0) from lines), 0)::text,
      'closingBalance', coalesce((select l.running from lines l order by l.receipt_id desc limit 1), opening_bal)::text
     ),
     'rows', coalesce((select jsonb_agg(jsonb_build_object(
      'receiptId', l.receipt_id::text, 'screen', l.screen, 'postedAt', l.created_at,
      'currency', l.currency, 'debit', l.debit::text, 'balanceAfter', l.running::text,
      'reference', coalesce(l.fields->>'المرجع', l.fields->>'رقم الفاتورة', l.fields->>'البيان', '')
     ) order by l.receipt_id) from lines l), '[]'::jsonb)
    )
   );

  elsif rep_type = 'inventory_valuation' then
   return (
    with rows as (
     select b.lot, l.sku, l.supplier, s.label as supplier_name, l.invoice, b.warehouse,
            l.currency, b.quantity, l.cost, (b.quantity * l.cost) as total_value
     from admin_ops.balance b
     join admin_ops.lot l on l.id = b.lot
     join admin_ops.supplier s on s.ref = l.supplier
     where cur is null or l.currency = cur
     order by l.id, b.warehouse
    )
    select jsonb_build_object(
     'reportType', 'inventory_valuation',
     'filters', jsonb_build_object('account', acct, 'currency', cur, 'from', from_dt, 'to', to_dt),
     'totals', jsonb_build_object(
      'totalUnits', coalesce((select sum(quantity) from rows), 0),
      'totalValue', coalesce((select sum(total_value) from rows), 0)::text
     ),
     'rows', coalesce((select jsonb_agg(jsonb_build_object(
      'lotId', r.lot::text, 'sku', r.sku, 'supplierRef', r.supplier, 'supplierName', r.supplier_name,
      'invoice', r.invoice, 'warehouse', r.warehouse, 'currency', r.currency,
      'quantity', r.quantity, 'unitCost', r.cost::text, 'totalValue', r.total_value::text
     ) order by r.lot, r.warehouse) from rows r), '[]'::jsonb)
    )
   );

  else
   return (
    with rows as (
     select p2.account,
            coalesce(sum(p2.signed_amount) filter (where p2.signed_amount > 0), 0) as debits,
            coalesce(sum(-p2.signed_amount) filter (where p2.signed_amount < 0), 0) as credits,
            coalesce(sum(p2.signed_amount), 0) as net,
            count(*)::int as postings
     from purchase.posting p2
     group by p2.account
     order by p2.account
    )
    select jsonb_build_object(
     'reportType', 'commerce_ledger',
     'filters', jsonb_build_object('account', acct, 'currency', 'YER', 'from', from_dt, 'to', to_dt),
     'note', 'دفتر طلبات المنصة (purchase.posting) بعملة YER منفصل عن قيود التشغيل في admin_ops حتى اعتماد قيد التسوية.',
     'totals', jsonb_build_object(
      'debit', coalesce((select sum(debits) from rows), 0)::text,
      'credit', coalesce((select sum(credits) from rows), 0)::text,
      'net', coalesce((select sum(net) from rows), 0)::text,
      'balanced', coalesce((select sum(net) = 0 from rows), true)
     ),
     'rows', coalesce((select jsonb_agg(jsonb_build_object(
      'account', r.account, 'currency', 'YER',
      'debit', r.debits::text, 'credit', r.credits::text,
      'net', r.net::text, 'postings', r.postings
     ) order by r.account) from rows r), '[]'::jsonb)
    )
   );
  end if;

 elsif operation = 'sku-mappings/list' then
  if not admin_ops.has_screen_permission(uid, 'A59', p) then
   raise exception 'ACCESS_DENIED' using errcode = '42501';
  end if;
  if params - array['merchantId','branchId'] <> '{}'::jsonb then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
  return jsonb_build_object(
   'items', coalesce((
    select jsonb_agg(jsonb_build_object(
     'id', sm.id::text, 'merchantId', sm.merchant_id::text, 'merchantName', m.name,
     'branchId', sm.branch_id::text,
     'branchName', coalesce(bp.name, 'الفرع ' || sm.branch_id::text),
     'sourceSystem', sm.source_system, 'externalCode', sm.external_code,
     'skuId', sm.sku_id::text, 'skuName', sk.name,
     'active', sm.active, 'version', sm.version, 'updatedAt', sm.updated_at
    ) order by sm.updated_at desc, sm.id)
    from admin_ops.sku_mapping sm
    join purchase.merchant m on m.id = sm.merchant_id
    join purchase.sku sk on sk.id = sm.sku_id
    left join catalog.branch_profile bp on bp.branch_id = sm.branch_id
    where (not (params ? 'merchantId') or sm.merchant_id = (params->>'merchantId')::bigint)
      and (not (params ? 'branchId') or sm.branch_id = (params->>'branchId')::bigint)
   ), '[]'::jsonb),
   'skus', coalesce((select jsonb_agg(jsonb_build_object('skuId', s.id::text, 'name', s.name) order by s.id) from purchase.sku s), '[]'::jsonb),
   'branches', coalesce((
    select jsonb_agg(jsonb_build_object(
     'branchId', b.id::text, 'merchantId', b.merchant_id::text, 'merchantName', m.name,
     'branchName', coalesce(bp.name, 'الفرع ' || b.id::text)
    ) order by b.id)
    from purchase.branch b
    join purchase.merchant m on m.id = b.merchant_id
    left join catalog.branch_profile bp on bp.branch_id = b.id
   ), '[]'::jsonb)
  );

 elsif operation = 'tickets/list' then
  if not (admin_ops.has_screen_permission(uid, 'A18', p) or admin_ops.has_screen_permission(uid, 'A65', p)) then
   raise exception 'ACCESS_DENIED' using errcode = '42501';
  end if;
  if params - array['status','ticketId'] <> '{}'::jsonb then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
  return jsonb_build_object(
   'externalMessagingEnabled', false,
   'lockedReason', 'الإرسال التلقائي عبر SMS أو WhatsApp بانتظار عقود المزودين (DEF-06)؛ تُحفظ المتابعات ومسوّدات الرد داخليًا.',
   'items', coalesce((
    select jsonb_agg(jsonb_build_object(
     'id', t.id::text, 'ticketRef', t.ticket_ref,
     'orderId', t.order_id::text, 'claimId', t.claim_id::text,
     'issueKind', t.issue_kind, 'channel', t.channel, 'priority', t.priority,
     'status', t.status, 'assignedAccountId', t.assigned_account::text,
     'assignedLogin', ass.login_name, 'summary', t.summary,
     'version', t.version, 'createdAt', t.created_at, 'updatedAt', t.updated_at,
     'notes', coalesce((
      select jsonb_agg(jsonb_build_object(
       'id', n.id::text, 'visibility', n.visibility, 'body', n.body,
       'authorLogin', auth.login_name, 'createdAt', n.created_at
      ) order by n.id)
      from admin_ops.support_ticket_note n
      join purchase_api.account auth on auth.id = n.author_account
      where n.ticket_id = t.id
     ), '[]'::jsonb)
    ) order by t.updated_at desc, t.id desc)
    from admin_ops.support_ticket t
    left join purchase_api.account ass on ass.id = t.assigned_account
    where (not (params ? 'status') or t.status = params->>'status')
      and (not (params ? 'ticketId') or t.id = (params->>'ticketId')::bigint)
   ), '[]'::jsonb),
   'warrantyClaims', coalesce((
    select jsonb_agg(jsonb_build_object(
     'claimId', wc.id::text, 'cardId', wc.card_id::text, 'orderId', card.order_id::text,
     'status', wc.status, 'description', wc.description, 'openedAt', wc.opened_at
    ) order by wc.opened_at desc)
    from purchase_api.warranty_claim wc
    join purchase_api.warranty_card card on card.id = wc.card_id
   ), '[]'::jsonb),
   'agents', coalesce((
    select jsonb_agg(jsonb_build_object(
     'accountId', a.id::text, 'loginName', a.login_name,
     'displayName', coalesce(nullif(pr.display_name, ''), a.login_name)
    ) order by a.login_name)
    from purchase_api.account a
    join purchase_api.principal pr on pr.login = a.principal_login
    where pr.actor = 'admin' and a.active and pr.active
   ), '[]'::jsonb)
  );

 elsif operation = 'withdrawals/list' then
  if not admin_ops.has_screen_permission(uid, 'A74', p) then
   raise exception 'ACCESS_DENIED' using errcode = '42501';
  end if;
  if params - array['branchId','status'] <> '{}'::jsonb then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
  return jsonb_build_object(
   'externalPayoutEnabled', false,
   'lockedReason', 'الصرف البنكي الفعلي وقيد الصرف الآلي معطلان بانتظار عقد جهة الصرف واعتماد الرسوم؛ يتاح اعتماد المراجعة اليدوية أو الرفض مع فك حجز الرصيد.',
   'items', coalesce((
    select jsonb_agg(jsonb_build_object(
     'requestId', r.id::text,
     'merchantId', b.merchant_id::text,
     'merchantName', m.name,
     'branchId', r.branch::text,
     'branchName', coalesce(bp.name, 'الفرع ' || r.branch::text),
     'beneficiary', r.data->>'beneficiary',
     'amount', r.data->>'amount',
     'status', r.status,
     'createdAt', r.created,
     'funds', catalog.merchant_funds(r.branch),
     'review', case when wr.request_id is null then null else jsonb_build_object(
      'decision', wr.decision, 'note', wr.note, 'reviewedBy', rev.login_name, 'reviewedAt', wr.reviewed_at
     ) end
    ) order by r.created desc, r.id)
    from catalog.merchant_record r
    join purchase.branch b on b.id = r.branch
    join purchase.merchant m on m.id = b.merchant_id
    left join catalog.branch_profile bp on bp.branch_id = r.branch
    left join admin_ops.withdrawal_review wr on wr.request_id = r.id
    left join purchase_api.account rev on rev.id = wr.reviewer_account
    where r.kind = 'withdraw'
      and (not (params ? 'branchId') or r.branch = (params->>'branchId')::bigint)
      and (not (params ? 'status') or r.status = params->>'status')
   ), '[]'::jsonb)
  );

 elsif operation = 'restore-drills/list' then
  if not (admin_ops.has_screen_permission(uid, 'A50', p) or admin_ops.has_screen_permission(uid, 'A86', p)) then
   raise exception 'ACCESS_DENIED' using errcode = '42501';
  end if;
  if params <> '{}'::jsonb then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
  return jsonb_build_object(
   'liveRestoreDisabled', true,
   'lockedReason', 'الاستعادة الحية فوق قاعدة التشغيل ممنوعة عبر HTTP (R21 / BK01)؛ يوثق هذا المسار تمارين الاستعادة المعزولة ونتائج المصالحة.',
   'drills', coalesce((
    select jsonb_agg(jsonb_build_object(
     'id', d.id::text, 'backupRef', d.backup_ref, 'environment', d.environment,
     'filesStatus', d.files_status, 'reconciliationStatus', d.reconciliation_status,
     'rpoMinutes', d.rpo_minutes, 'rtoSeconds', d.rto_seconds,
     'manifestSha256', d.manifest_sha256, 'notes', d.notes,
     'recordedBy', rec.login_name, 'recordedAt', d.recorded_at
    ) order by d.recorded_at desc, d.id)
    from admin_ops.restore_drill_log d
    join purchase_api.account rec on rec.id = d.recorded_by
   ), '[]'::jsonb)
  );

 elsif operation = 'screens/read' then
  if params - array['screen'] <> '{}'::jsonb or jsonb_typeof(params->'screen') is distinct from 'string' then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;
  scr := params->>'screen';
  select * into screen_row from admin_ops.screen_catalog() c where c.screen = scr;
  if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
  if not admin_ops.has_screen_permission(uid, scr, p) then
   raise exception 'ACCESS_DENIED' using errcode = '42501';
  end if;

  if scr = 'A64' then
   return jsonb_build_object(
    'screen', 'A64', 'title', screen_row.title, 'mode', 'partial_acceptance', 'executable', false,
    'blockerCode', screen_row.blocker_code, 'lockedReason', screen_row.locked_reason,
    'branches', coalesce((
     select jsonb_agg(jsonb_build_object(
      'branchId', b.id::text, 'merchantId', b.merchant_id::text, 'merchantName', m.name,
      'branchName', coalesce(bp.name, 'الفرع ' || b.id::text), 'city', coalesce(bp.city, 'Sanaa'),
      'isRestaurant', coalesce(bp.is_restaurant, false),
      'deliveryMode', coalesce(bp.delivery_mode, 'maqtoop'),
      'codEnabled', coalesce(bp.cod_enabled, false),
      'codMaxRoadKm', coalesce(bp.cod_max_road_km, 5.00)::text,
      'operationsApproved', coalesce(bp.operations_approved, false),
      'version', coalesce(bp.version, 1)
     ) order by b.id)
     from purchase.branch b
     join purchase.merchant m on m.id = b.merchant_id
     left join catalog.branch_profile bp on bp.branch_id = b.id
    ), '[]'::jsonb),
    'verifiedDistances', coalesce((
     select jsonb_agg(jsonb_build_object(
      'addressId', v.address_id::text, 'branchId', v.branch_id::text,
      'roadKm', v.road_km::text, 'evidenceRef', v.evidence_ref, 'verifiedAt', v.verified_at
     ) order by v.verified_at desc)
     from purchase_api.verified_road_distance v
    ), '[]'::jsonb)
   );

  elsif scr = 'A58' then
   return jsonb_build_object(
    'screen', 'A58', 'title', screen_row.title, 'mode', 'partial_new_phones_only', 'executable', false,
    'blockerCode', screen_row.blocker_code, 'lockedReason', screen_row.locked_reason,
    'items', coalesce((
     select jsonb_agg(jsonb_build_object(
      'submissionId', s.id::text, 'title', coalesce(r.content->>'suggestedTitle', ''),
      'brand', r.content->>'brand', 'model', r.content->>'model',
      'category', r.content->>'category', 'condition', r.content->>'condition',
      'state', s.state, 'revision', s.current_revision,
      'published', exists(select from catalog.submission_publication pub where pub.submission_id = s.id and pub.published_revision = s.current_revision),
      'warrantyApprovalsCount', (select count(*)::int from catalog.warranty_approval wa where wa.submission_id = s.id and wa.revision_number = s.current_revision),
      'warrantyCommitmentsCount', (select count(*)::int from catalog.warranty_commitment wc where wc.submission_id = s.id and wc.revision_number = s.current_revision)
     ) order by s.created_at desc)
     from catalog.submission s
     join catalog.submission_revision r on r.submission_id = s.id and r.revision_number = s.current_revision
    ), '[]'::jsonb)
   );

  elsif scr = 'A16' then
   return jsonb_build_object(
    'screen', 'A16', 'title', screen_row.title, 'mode', 'read_only_handoffs', 'executable', false,
    'blockerCode', screen_row.blocker_code, 'lockedReason', screen_row.locked_reason,
    'items', coalesce((
     select jsonb_agg(jsonb_build_object(
      'orderId', po.id::text, 'merchantName', m.name, 'skuName', sk.name,
      'paymentMethod', coalesce(qa.payment_method, 'prepaid'),
      'courierLogin', ca.courier_login::text,
      'pickedUpAt', (select h.recorded_at from purchase.handoff h where h.order_id = po.id and h.kind = 'pickup'),
      'deliveredAt', (select h.recorded_at from purchase.handoff h where h.order_id = po.id and h.kind = 'delivered'),
      'codDueYer', coalesce(cc.amount_yer, 0)::text,
      'codCollected', coalesce(cc.collected, false)
     ) order by po.id desc)
     from purchase.purchase_order po
     join purchase.merchant_share ms on ms.order_id = po.id
     join purchase.merchant m on m.id = ms.merchant_id
     join purchase.order_item oi on oi.order_id = po.id
     join purchase.stock st on st.id = oi.stock_id
     join purchase.sku sk on sk.id = st.sku_id
     left join purchase_api.quote_address qa on qa.quote_id = po.id
     left join purchase_api.courier_assignment ca on ca.order_id = po.id
     left join purchase_api.courier_custody cc on cc.order_id = po.id
    ), '[]'::jsonb)
   );

  elsif scr = 'A76' then
   return jsonb_build_object(
    'screen', 'A76', 'title', screen_row.title, 'mode', 'read_only_invoices', 'executable', false,
    'blockerCode', screen_row.blocker_code, 'lockedReason', screen_row.locked_reason,
    'onlineOrders', coalesce((
     select jsonb_agg(jsonb_build_object(
      'orderId', po.id::text, 'skuName', sk.name, 'price', oi.price::text,
      'payable', py.amount::text, 'paymentMethod', coalesce(qa.payment_method, 'prepaid'),
      'unallocatedRefunds', (select count(*)::int from purchase.unallocated_refund ur where ur.quote_id = po.id)
     ) order by po.id desc)
     from purchase.purchase_order po
     join purchase.order_item oi on oi.order_id = po.id
     join purchase.stock st on st.id = oi.stock_id
     join purchase.sku sk on sk.id = st.sku_id
     left join purchase.payable py on py.order_id = po.id
     left join purchase_api.quote_address qa on qa.quote_id = po.id
    ), '[]'::jsonb),
    'posSales', coalesce((
     select jsonb_agg(catalog.local_pos_invoice(ps) order by ps.created_at desc, ps.id)
     from catalog.pos_sale ps
    ), '[]'::jsonb)
   );

  else
   return jsonb_build_object(
    'screen', scr,
    'title', screen_row.title,
    'mode', screen_row.kind,
    'executable', screen_row.executable,
    'batch', screen_row.batch,
    'blockerCode', screen_row.blocker_code,
    'lockedReason', screen_row.locked_reason,
    'draftEndpoint', '/v1/admin/drafts/' || scr
   );
  end if;
 else
  raise exception 'INVALID_INPUT' using errcode = '22023';
 end if;
end $$;
revoke execute on function purchase_api.admin_ops_read(text, jsonb, text) from public;

create function purchase_api.admin_ops_write(
 operation text, resource text, data jsonb, token_digest text, request_key text, fingerprint text
) returns table(status integer, body jsonb) language plpgsql security definer
set search_path = pg_catalog, admin_ops, catalog, purchase, purchase_api, pg_temp as $$
declare
 p purchase_api.principal;
 p_check purchase_api.principal;
 uid uuid;
 saved admin_ops.ops_request_result;
 required_screen text;
 target_acct purchase_api.account;
 target_pr purchase_api.principal;
 scr text;
 act text;
 rsn text;
 fsz integer;
 psz integer;
 exp_ver integer;
 prf admin_ops.user_preference;
 bid bigint;
 mid bigint;
 skuid bigint;
 existing_map admin_ops.sku_mapping;
 tid bigint;
 t_row admin_ops.support_ticket;
 ord_id bigint;
 clm_id uuid;
 assign_id uuid;
 rec catalog.merchant_record;
 dec text;
 d_id uuid;
 screen_row record;
 out_status integer := 200;
 out_body jsonb;
 audit_op text := 'admin/ops/' || operation;
 audit_res text := resource;
 audit_from integer := null;
 audit_to integer := null;
 changed integer := 0;
begin
 p := purchase_api.http_actor(token_digest, 'admin', true);
 select account_id into strict uid from purchase_api.http_session where token_hash = token_digest;
 if jsonb_typeof(data) is distinct from 'object'
  or request_key is null or request_key !~ '^[A-Za-z0-9:._-]{1,200}$'
  or fingerprint is null or fingerprint !~ '^[a-f0-9]{64}$'
 then
  raise exception 'INVALID_INPUT' using errcode = '22023';
 end if;

 required_screen := case operation
  when 'permissions/set' then 'A82'
  when 'preferences/save' then null
  when 'sku-mappings/save' then 'A59'
  when 'tickets/create' then 'A18'
  when 'tickets/followup' then 'A65'
  when 'withdrawals/review' then 'A74'
  when 'restore-drills/record' then 'A86'
  when 'screens/execute-locked' then data->>'screen'
  else null
 end;

 if operation = 'screens/execute-locked' then
  if required_screen is null then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
  select * into screen_row from admin_ops.screen_catalog() c where c.screen = required_screen;
  if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
 end if;

 perform pg_advisory_xact_lock(hashtextextended(uid::text || '|ops|' || operation || '|' || resource || '|' || request_key, 0));
 p_check := purchase_api.http_actor(token_digest, 'admin', true);
 if p_check.login <> p.login then raise exception 'INVALID_SESSION' using errcode = '28000'; end if;
 if required_screen is not null and not admin_ops.has_screen_permission(uid, required_screen, p_check) then
  raise exception 'ACCESS_DENIED' using errcode = '42501';
 end if;

 select * into saved from admin_ops.ops_request_result r
  where r.actor = uid and r.operation = admin_ops_write.operation
    and r.resource = admin_ops_write.resource and r.request_key = admin_ops_write.request_key;
 if found then
  if saved.fingerprint <> fingerprint then raise exception 'IDEMPOTENCY_KEY_REUSED'; end if;
  return query select saved.status, saved.body;
  return;
 end if;

 if operation = 'permissions/set' then
  if data - array['accountId','screen','action','reason'] <> '{}'::jsonb then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;
  scr := data->>'screen';
  act := data->>'action';
  rsn := btrim(coalesce(data->>'reason', ''));
  if act not in ('grant','revoke') or length(rsn) not between 1 and 500
     or not exists (select 1 from admin_ops.screen_catalog() c where c.screen = scr) then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;
  select * into target_acct from purchase_api.account where id = (data->>'accountId')::uuid for share;
  if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
  select * into target_pr from purchase_api.principal where login = target_acct.principal_login for share;
  if target_pr.actor <> 'admin' then raise exception 'TARGET_NOT_ADMIN'; end if;
  if act = 'grant' and (not target_acct.active or not target_pr.active) then
   raise exception 'ACCOUNT_INACTIVE';
  end if;

  perform pg_advisory_xact_lock(hashtextextended('admin_ops.permission|' || scr, 0));
  p_check := purchase_api.http_actor(token_digest, 'admin', true);
  if not admin_ops.has_screen_permission(uid, 'A82', p_check) then
   raise exception 'ACCESS_DENIED' using errcode = '42501';
  end if;

  if act = 'revoke' and scr = 'A82' then
   if not exists (
     select 1 from admin_ops.permission pm
     join purchase_api.account a on a.id = pm.actor
     join purchase_api.principal pr on pr.login = a.principal_login
     where pm.screen = 'A82' and a.active and pr.active and a.id <> target_acct.id
   ) then
    raise exception 'SELF_LOCKOUT';
   end if;
  end if;

  if act = 'grant' then
   insert into admin_ops.permission(actor, screen) values (target_acct.id, scr) on conflict do nothing;
   get diagnostics changed = row_count;
  else
   delete from admin_ops.permission where actor = target_acct.id and screen = scr;
   get diagnostics changed = row_count;
  end if;
  if changed > 0 or (act = 'revoke' and scr = 'A82') then
   insert into admin_ops.permission_audit(actor_account, target_account, screen, action, reason, request_key)
   values (uid, target_acct.id, scr, act, rsn, request_key);
  end if;
  out_status := 200;
  out_body := jsonb_build_object(
   'accountId', target_acct.id::text,
   'screen', scr,
   'action', act,
   'granted', act = 'grant',
   'screens', coalesce((select jsonb_agg(pm.screen order by pm.screen) from admin_ops.permission pm where pm.actor = target_acct.id), '[]'::jsonb)
  );
  audit_op := 'admin/ops/permissions/' || act;
  audit_res := target_acct.id::text || ':' || scr;

 elsif operation = 'preferences/save' then
  if data - array['fontSize','pageSize','expectedRevision'] <> '{}'::jsonb
     or jsonb_typeof(data->'fontSize') is distinct from 'number'
     or jsonb_typeof(data->'pageSize') is distinct from 'number' then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;
  fsz := (data->>'fontSize')::integer;
  psz := (data->>'pageSize')::integer;
  if fsz not between 12 and 24 or psz not between 5 and 100 then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;
  select * into prf from admin_ops.user_preference where actor = uid for update;
  if data ? 'expectedRevision' then
   if jsonb_typeof(data->'expectedRevision') is distinct from 'number' then
    raise exception 'INVALID_INPUT' using errcode = '22023';
   end if;
   exp_ver := (data->>'expectedRevision')::integer;
   if coalesce(prf.revision, 0) <> exp_ver then
    raise exception 'STALE_DOCUMENT' using errcode = '40001';
   end if;
  end if;
  audit_from := coalesce(prf.revision, 0);
  insert into admin_ops.user_preference as up(actor, font_size, page_size, revision, updated_at)
  values (uid, fsz, psz, 1, clock_timestamp())
  on conflict (actor) do update set font_size = excluded.font_size, page_size = excluded.page_size,
   revision = up.revision + 1, updated_at = clock_timestamp()
  returning * into prf;
  audit_to := prf.revision;
  audit_res := uid::text;
  out_status := 200;
  out_body := jsonb_build_object(
   'fontSize', prf.font_size, 'pageSize', prf.page_size,
   'revision', prf.revision, 'updatedAt', prf.updated_at
  );

 elsif operation = 'sku-mappings/save' then
  if data - array['branchId','sourceSystem','externalCode','skuId','active','expectedVersion'] <> '{}'::jsonb
     or jsonb_typeof(data->'branchId') is distinct from 'string' or (data->>'branchId') !~ '^[1-9][0-9]{0,18}$'
     or jsonb_typeof(data->'skuId') is distinct from 'string' or (data->>'skuId') !~ '^[1-9][0-9]{0,18}$'
     or jsonb_typeof(data->'sourceSystem') is distinct from 'string' or length(btrim(data->>'sourceSystem')) not between 1 and 100
     or jsonb_typeof(data->'externalCode') is distinct from 'string' or length(btrim(data->>'externalCode')) not between 1 and 120
     or jsonb_typeof(data->'active') is distinct from 'boolean'
     or jsonb_typeof(data->'expectedVersion') is distinct from 'number'
     or (data->>'expectedVersion') !~ '^(0|[1-9][0-9]{0,8})$' then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;
  bid := (data->>'branchId')::bigint;
  skuid := (data->>'skuId')::bigint;
  exp_ver := (data->>'expectedVersion')::integer;
  select merchant_id into mid from purchase.branch where id = bid for share;
  if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
  perform 1 from purchase.sku where id = skuid for share;
  if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;

  select * into existing_map from admin_ops.sku_mapping
   where branch_id = bid and source_system = btrim(data->>'sourceSystem') and external_code = btrim(data->>'externalCode')
   for update;
  if exp_ver = 0 then
   if found then raise exception 'DUPLICATE_DOCUMENT' using errcode = '23505'; end if;
   insert into admin_ops.sku_mapping(merchant_id, branch_id, source_system, external_code, sku_id, active, created_by, updated_by)
   values (mid, bid, btrim(data->>'sourceSystem'), btrim(data->>'externalCode'), skuid, (data->>'active')::boolean, p.login, p.login)
   returning * into existing_map;
   out_status := 201;
   audit_from := 0;
   audit_to := 1;
  else
   if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
   if existing_map.version <> exp_ver then raise exception 'STALE_DOCUMENT' using errcode = '40001'; end if;
   audit_from := existing_map.version;
   update admin_ops.sku_mapping
      set sku_id = skuid, active = (data->>'active')::boolean,
          version = version + 1, updated_by = p.login, updated_at = clock_timestamp()
    where id = existing_map.id returning * into existing_map;
   out_status := 200;
   audit_to := existing_map.version;
  end if;
  audit_res := existing_map.id::text;
  out_body := jsonb_build_object(
   'id', existing_map.id::text, 'merchantId', existing_map.merchant_id::text, 'branchId', existing_map.branch_id::text,
   'sourceSystem', existing_map.source_system, 'externalCode', existing_map.external_code,
   'skuId', existing_map.sku_id::text, 'active', existing_map.active,
   'version', existing_map.version, 'updatedAt', existing_map.updated_at
  );

 elsif operation = 'tickets/create' then
  if data - array['action','orderId','claimId','issueKind','channel','priority','summary'] <> '{}'::jsonb
     or length(btrim(coalesce(data->>'issueKind', ''))) not between 1 and 120
     or length(btrim(coalesce(data->>'summary', ''))) not between 1 and 2000
     or (data->>'channel') not in ('internal','in_app','phone','whatsapp_manual','sms_manual')
     or (data->>'priority') not in ('low','normal','high','urgent') then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;
  ord_id := nullif(btrim(coalesce(data->>'orderId', '')), '')::bigint;
  clm_id := nullif(btrim(coalesce(data->>'claimId', '')), '')::uuid;
  if ord_id is not null then
   perform 1 from purchase.purchase_order where id = ord_id for share;
   if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
  end if;
  if clm_id is not null then
   perform 1 from purchase_api.warranty_claim where id = clm_id for share;
   if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
  end if;
  tid := nextval('admin_ops.support_ticket_seq');
  insert into admin_ops.support_ticket(ticket_ref, order_id, claim_id, issue_kind, channel, priority, summary, created_by)
  values ('TKT-' || lpad(tid::text, 6, '0'), ord_id, clm_id, btrim(data->>'issueKind'),
          data->>'channel', data->>'priority', btrim(data->>'summary'), p.login)
  returning * into t_row;
  out_status := 201;
  audit_res := t_row.id::text;
  audit_to := t_row.version;
  out_body := jsonb_build_object(
   'id', t_row.id::text, 'ticketRef', t_row.ticket_ref, 'status', t_row.status,
   'version', t_row.version, 'createdAt', t_row.created_at
  );

 elsif operation = 'tickets/followup' then
  if data - array['action','ticketId','expectedVersion','status','assignedAccountId','internalNote','customerMessageDraft'] <> '{}'::jsonb
     or jsonb_typeof(data->'expectedVersion') is distinct from 'number'
     or (data->>'expectedVersion') !~ '^[1-9][0-9]{0,8}$' then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;
  select * into t_row from admin_ops.support_ticket where id = (data->>'ticketId')::bigint for update;
  if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
  if t_row.version <> (data->>'expectedVersion')::integer then raise exception 'STALE_DOCUMENT' using errcode = '40001'; end if;
  act := coalesce(nullif(btrim(data->>'status'), ''), t_row.status);
  if act not in ('open','in_progress','waiting_customer','resolved','closed') then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;
  if data ? 'assignedAccountId' and nullif(btrim(coalesce(data->>'assignedAccountId', '')), '') is not null then
   assign_id := (data->>'assignedAccountId')::uuid;
   if not exists (select 1 from purchase_api.account a join purchase_api.principal pr on pr.login = a.principal_login
                  where a.id = assign_id and pr.actor = 'admin' and a.active and pr.active) then
    raise exception 'NOT_FOUND' using errcode = 'P0002';
   end if;
  elsif data ? 'assignedAccountId' then
   assign_id := null;
  else
   assign_id := t_row.assigned_account;
  end if;
  if coalesce(length(btrim(data->>'internalNote')), 0) = 0 and coalesce(length(btrim(data->>'customerMessageDraft')), 0) = 0
     and act = t_row.status and assign_id is not distinct from t_row.assigned_account then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;
  audit_from := t_row.version;
  update admin_ops.support_ticket
     set status = act, assigned_account = assign_id, version = version + 1, updated_at = clock_timestamp()
   where id = t_row.id returning * into t_row;
  if coalesce(length(btrim(data->>'internalNote')), 0) > 0 then
   insert into admin_ops.support_ticket_note(ticket_id, visibility, body, author_account)
   values (t_row.id, 'internal', btrim(data->>'internalNote'), uid);
  end if;
  if coalesce(length(btrim(data->>'customerMessageDraft')), 0) > 0 then
   insert into admin_ops.support_ticket_note(ticket_id, visibility, body, author_account)
   values (t_row.id, 'customer_draft', btrim(data->>'customerMessageDraft'), uid);
  end if;
  out_status := 200;
  audit_res := t_row.id::text;
  audit_to := t_row.version;
  out_body := jsonb_build_object(
   'id', t_row.id::text, 'ticketRef', t_row.ticket_ref, 'status', t_row.status,
   'assignedAccountId', t_row.assigned_account::text, 'version', t_row.version, 'updatedAt', t_row.updated_at
  );

 elsif operation = 'withdrawals/review' then
  if data - array['action','requestId','note'] <> '{}'::jsonb
     or (data->>'action') not in ('approve_manual','reject','execute_payout') then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;
  if (data->>'action') = 'execute_payout' then
   raise exception 'FEATURE_LOCKED: الصرف البنكي الفعلي وقيد الصرف الآلي معطلان بانتظار عقد جهة الصرف واعتماد الرسوم.';
  end if;
  rsn := btrim(coalesce(data->>'note', ''));
  if length(rsn) not between 1 and 500 then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
  select * into rec from catalog.merchant_record mr
   where mr.id = (admin_ops_write.data->>'requestId')::uuid and mr.kind = 'withdraw' for update;
  if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
  if rec.status <> 'pending' or exists (select 1 from admin_ops.withdrawal_review wr where wr.request_id = rec.id) then
   raise exception 'STALE_DOCUMENT' using errcode = '40001';
  end if;
  dec := case when (admin_ops_write.data->>'action') = 'approve_manual' then 'approved_for_manual_payout' else 'rejected' end;
  insert into admin_ops.withdrawal_review(request_id, decision, note, reviewer_account)
  values (rec.id, dec, rsn, uid);
  if dec = 'rejected' then
   update catalog.merchant_record mr set status = 'rejected' where mr.id = rec.id;
  end if;
  out_status := 200;
  audit_res := rec.id::text;
  out_body := jsonb_build_object(
   'requestId', rec.id::text,
   'decision', dec,
   'requestStatus', case when dec = 'rejected' then 'rejected' else 'pending' end,
   'funds', catalog.merchant_funds(rec.branch)
  );

 elsif operation = 'restore-drills/record' then
  if (data->>'action') = 'trigger_live_restore' then
   raise exception 'FEATURE_LOCKED: الاستعادة الحية فوق قاعدة التشغيل ممنوعة عبر HTTP (R21 / BK01).';
  end if;
  if data - array['action','backupRef','environment','filesStatus','reconciliationStatus','rpoMinutes','rtoSeconds','manifestSha256','notes'] <> '{}'::jsonb
     or (data->>'action') is distinct from 'record_drill'
     or length(btrim(coalesce(data->>'backupRef', ''))) not between 1 and 200
     or length(btrim(coalesce(data->>'environment', ''))) not between 1 and 120
     or (data->>'filesStatus') not in ('passed','failed')
     or (data->>'reconciliationStatus') not in ('passed','failed')
     or length(btrim(coalesce(data->>'notes', ''))) not between 1 and 2000 then
   raise exception 'INVALID_INPUT' using errcode = '22023';
  end if;
  insert into admin_ops.restore_drill_log(backup_ref, environment, files_status, reconciliation_status,
   rpo_minutes, rto_seconds, manifest_sha256, notes, recorded_by)
  values (
   btrim(data->>'backupRef'), btrim(data->>'environment'), data->>'filesStatus', data->>'reconciliationStatus',
   case when data ? 'rpoMinutes' and data->'rpoMinutes' is not null then (data->>'rpoMinutes')::integer else null end,
   case when data ? 'rtoSeconds' and data->'rtoSeconds' is not null then (data->>'rtoSeconds')::integer else null end,
   nullif(btrim(coalesce(data->>'manifestSha256', '')), ''),
   btrim(data->>'notes'), uid
  ) returning id into d_id;
  out_status := 201;
  audit_res := d_id::text;
  out_body := jsonb_build_object('id', d_id::text, 'recorded', true);

 elsif operation = 'screens/execute-locked' then
  raise exception 'FEATURE_LOCKED: %', coalesce(screen_row.locked_reason, 'هذه الشاشة معطلة بانتظار اعتماد المتطلبات أو عقود المزودين.');

 else
  raise exception 'INVALID_INPUT' using errcode = '22023';
 end if;

 insert into catalog.audit_event(actor, operation, resource, from_version, to_version, request_key)
 values (p.login, audit_op, audit_res, audit_from, audit_to, request_key);
 insert into admin_ops.ops_request_result(actor, operation, resource, request_key, fingerprint, status, body)
 values (uid, operation, resource, request_key, fingerprint, out_status, out_body);
 return query select out_status, out_body;
end $$;
revoke execute on function purchase_api.admin_ops_write(text, text, jsonb, text, text, text) from public;

commit;
