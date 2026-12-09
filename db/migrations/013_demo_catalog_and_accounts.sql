-- Numbered additive migration 013: version log, sequences, shared-actor pool binding,
-- admin merchant/branch/identity/sku/offer creation, warranty commitment API, delivery policies,
-- and explicit demo publication gatekeeping. Apply inside transaction after 001..012.
begin;

create table if not exists purchase_api.schema_migration (
    version text primary key,
    name text not null,
    sha256 text not null check (sha256 ~ '^[a-f0-9]{64}$'),
    applied_at timestamptz not null default clock_timestamp()
);
revoke all on purchase_api.schema_migration from public;

-- Monotonic sequences for admin-created business entities while preserving explicit IDs in tests.
create sequence if not exists purchase.merchant_id_seq start with 1;
select setval('purchase.merchant_id_seq', greatest(1, coalesce((select max(id) from purchase.merchant), 0) + 1), false);

create sequence if not exists purchase.branch_id_seq start with 1;
select setval('purchase.branch_id_seq', greatest(1, coalesce((select max(id) from purchase.branch), 0) + 1), false);

create sequence if not exists purchase.sku_id_seq start with 1;
select setval('purchase.sku_id_seq', greatest(1, coalesce((select max(id) from purchase.sku), 0) + 1), false);

create sequence if not exists purchase.stock_id_seq start with 1;
select setval('purchase.stock_id_seq', greatest(1, coalesce((select max(id) from purchase.stock), 0) + 1), false);

create sequence if not exists purchase.offer_id_seq start with 1;
select setval('purchase.offer_id_seq', greatest(1, coalesce((select max(id) from purchase.offer), 0) + 1), false);

create sequence if not exists purchase_api.customer_id_seq start with 1;
select setval('purchase_api.customer_id_seq', greatest(1, coalesce((select max(customer_id) from purchase_api.principal), 0) + 1), false);

create sequence if not exists purchase_api.delivery_address_id_seq start with 1;
select setval('purchase_api.delivery_address_id_seq', greatest(1, coalesce((select max(id) from purchase_api.delivery_address), 0) + 1), false);

-- Allow dynamic per-user principals to bind cleanly to an existing least-privilege DB LOGIN pool
-- without granting CREATEROLE to the application or weakening tenant/actor isolation.
alter table purchase_api.principal add column if not exists pool_login name references purchase_api.principal(login);
alter table purchase_api.principal add column if not exists display_name text not null default '';
alter table purchase_api.principal add column if not exists is_pool boolean not null default false;
alter table purchase_api.principal drop constraint if exists principal_check;
alter table purchase_api.principal add constraint principal_check
    check (is_pool or (actor='customer' and customer_id is not null and merchant_id is null)
        or (actor='merchant' and merchant_id is not null and customer_id is null)
        or (actor in ('courier','service','admin') and customer_id is null and merchant_id is null));

create or replace function purchase_api.authenticate(token_hash text) returns text
language plpgsql security definer set search_path=pg_catalog,purchase_api,pg_temp as $$
declare result text;
begin
    select coalesce(p.pool_login, s.login)::text into result
      from purchase_api.http_session s
      join purchase_api.principal p on p.login = s.login
      left join purchase_api.account a on a.id = s.account_id
     where s.token_hash = authenticate.token_hash
       and not s.revoked
       and s.expires_at > clock_timestamp()
       and p.active
       and ((s.account_id is null and p.actor = 'service')
            or (a.active and a.principal_login = s.login and a.password_version = s.password_version));
    if not found then raise exception 'INVALID_SESSION' using errcode = '28000'; end if;
    return result;
end $$;

create or replace function purchase_api.http_actor(token_hash text, required text default null, locked boolean default false)
returns purchase_api.principal language plpgsql security definer
set search_path=pg_catalog,purchase_api,pg_temp as $$
declare p purchase_api.principal; s purchase_api.http_session; a purchase_api.account;
begin
    if locked then
        select * into s from purchase_api.http_session x where x.token_hash = http_actor.token_hash for share;
    else
        select * into s from purchase_api.http_session x where x.token_hash = http_actor.token_hash;
    end if;
    if s.login is null or s.revoked or s.expires_at <= clock_timestamp() then
        raise exception 'INVALID_SESSION' using errcode = '28000';
    end if;
    if locked then
        select * into p from purchase_api.principal x where x.login = s.login for share;
    else
        select * into p from purchase_api.principal x where x.login = s.login;
    end if;
    if not found or p.is_pool or coalesce(p.pool_login, p.login) <> session_user then
        raise exception 'INVALID_SESSION' using errcode = '28000';
    end if;
    if not p.active or (required is not null and p.actor <> required) then
        raise exception 'ACCESS_DENIED' using errcode = '42501';
    end if;
    if s.account_id is null and p.actor <> 'service' then
        raise exception 'INVALID_SESSION' using errcode = '28000';
    end if;
    if s.account_id is not null then
        if locked then
            select * into a from purchase_api.account x where x.id = s.account_id for share;
        else
            select * into a from purchase_api.account x where x.id = s.account_id;
        end if;
        if not found or not a.active or a.principal_login <> s.login or a.password_version <> s.password_version then
            raise exception 'INVALID_SESSION' using errcode = '28000';
        end if;
    end if;
    return p;
end $$;

create or replace function purchase_api.auth_lookup(login_name text, throttle_key text) returns jsonb
language plpgsql security definer set search_path=pg_catalog,purchase_api,pg_temp as $$
declare tries integer; answer jsonb;
begin
    insert into purchase_api.login_throttle as t values(auth_lookup.throttle_key, 1, clock_timestamp())
    on conflict on constraint login_throttle_pkey do update
       set attempts = case when t.window_start <= clock_timestamp() - interval '15 minutes' then 1 else t.attempts + 1 end,
           window_start = case when t.window_start <= clock_timestamp() - interval '15 minutes' then clock_timestamp() else t.window_start end
    returning attempts into tries;
    if tries > 5 then raise exception 'LOGIN_RATE_LIMIT'; end if;
    select jsonb_build_object(
        'accountId', a.id::text,
        'login', coalesce(p.pool_login, a.principal_login)::text,
        'passwordHash', a.password_hash,
        'passwordVersion', a.password_version
    )
      into answer
      from purchase_api.account a
      join purchase_api.principal p on p.login = a.principal_login
     where a.login_name = auth_lookup.login_name and a.active and p.active and not p.is_pool and p.actor <> 'service';
    return answer;
end $$;

create or replace function purchase_api.auth_login(account_id uuid, expected_version integer, token_hash text, throttle_key text)
returns jsonb language plpgsql security definer set search_path=pg_catalog,purchase_api,pg_temp as $$
declare a purchase_api.account; p purchase_api.principal; expires timestamptz;
begin
    if token_hash is null or token_hash !~ '^[0-9a-f]{64}$' then raise exception 'INVALID_SESSION' using errcode = '28000'; end if;
    select * into a from purchase_api.account x where x.id = account_id for share;
    if not found or not a.active or a.password_version <> expected_version then raise exception 'INVALID_SESSION' using errcode = '28000'; end if;
    select * into p from purchase_api.principal where login = a.principal_login for share;
    if not found or not p.active or p.actor = 'service' then raise exception 'INVALID_SESSION' using errcode = '28000'; end if;
    expires := clock_timestamp() + interval '8 hours';
    insert into purchase_api.http_session(token_hash, login, expires_at, account_id, password_version)
    values(auth_login.token_hash, a.principal_login, expires, a.id, a.password_version);
    delete from purchase_api.login_throttle t where t.throttle_key = auth_login.throttle_key;
    return jsonb_build_object(
        'user', jsonb_build_object(
            'accountId', a.id::text,
            'loginName', a.login_name,
            'role', p.actor,
            'identityId', p.identity_id::text,
            'merchantId', p.merchant_id::text,
            'customerId', p.customer_id::text,
            'displayName', p.display_name
        ),
        'expiresAt', expires
    );
end $$;

create or replace function purchase_api.account_read(operation text, data jsonb, token_hash text) returns jsonb
language plpgsql security definer set search_path=pg_catalog,purchase_api,pg_temp as $$
declare p purchase_api.principal; a purchase_api.account; answer jsonb;
begin
    p := purchase_api.http_actor(token_hash, null, true);
    select x.* into a from purchase_api.http_session s join purchase_api.account x on x.id = s.account_id
     where s.token_hash = account_read.token_hash;
    if not found then raise exception 'INVALID_SESSION' using errcode = '28000'; end if;
    if operation = 'me' then
        return jsonb_build_object(
            'accountId', a.id::text,
            'loginName', a.login_name,
            'role', p.actor,
            'identityId', p.identity_id::text,
            'merchantId', p.merchant_id::text,
            'customerId', p.customer_id::text,
            'displayName', p.display_name
        );
    end if;
    if p.actor <> 'admin' then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
    if operation = 'accounts/list' then
        select coalesce(jsonb_agg(jsonb_build_object(
            'id', x.id::text,
            'loginName', x.login_name,
            'identityId', i.identity_id::text,
            'role', i.actor,
            'active', x.active,
            'merchantId', i.merchant_id::text,
            'customerId', i.customer_id::text,
            'displayName', i.display_name
        ) order by x.login_name), '[]'::jsonb)
          into answer from purchase_api.account x join purchase_api.principal i on i.login = x.principal_login;
    elsif operation = 'identities/list' then
        select coalesce(jsonb_agg(jsonb_build_object(
            'identityId', i.identity_id::text,
            'role', i.actor,
            'merchantId', i.merchant_id::text,
            'customerId', i.customer_id::text,
            'displayName', i.display_name,
            'hasAccount', exists(select from purchase_api.account x where x.principal_login = i.login)
        ) order by i.identity_id), '[]'::jsonb)
          into answer from purchase_api.principal i where i.active and i.actor <> 'service' and not i.is_pool;
    else raise exception 'UNKNOWN_OPERATION' using errcode = '22023'; end if;
    return answer;
end $$;

-- Update catalog_write and branch_access_write idempotency lookup to use p.login cleanly
create or replace function purchase_api.catalog_write(operation text, data jsonb, token_hash text, request_key text, fingerprint text, image_bytes bytea default null)
returns table(status integer, body jsonb) language plpgsql security definer set search_path=pg_catalog,catalog,purchase_api,pg_temp as $$
declare p purchase_api.principal; required text; s catalog.submission; saved catalog.request_result; bid bigint; sid uuid;
 content jsonb; from_version integer; result jsonb; result_status integer := 200; resource_key text; decision text; mid uuid;
begin
    required := case when operation = 'review/decision' then 'admin' else 'merchant' end;
    p := purchase_api.http_actor(token_hash, required);
    if operation not in ('draft/create','draft/update','draft/submit','draft/withdraw','review/decision','media/create') then
        raise exception 'ACCESS_DENIED' using errcode = '42501';
    end if;
    if jsonb_typeof(data) <> 'object' or request_key is null or request_key !~ '^[A-Za-z0-9:._-]{1,200}$'
       or fingerprint is null or fingerprint !~ '^[a-f0-9]{64}$' then
        raise exception 'INVALID_INPUT' using errcode = '22023';
    end if;
    resource_key := coalesce(data->>'id', 'new');
    perform pg_advisory_xact_lock(hashtextextended(p.login::text || '|catalog|' || operation || '|' || resource_key || '|' || request_key, 0));
    if operation in ('draft/create','media/create') then
        if jsonb_typeof(data->'branchId') is distinct from 'string' or (data->>'branchId') !~ '^[1-9][0-9]{0,18}$' then
            raise exception 'INVALID_INPUT' using errcode = '22023';
        end if;
        bid := (data->>'branchId')::bigint;
    else
        sid := (data->>'id')::uuid;
        select * into s from catalog.submission where id = sid for update;
        if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
        bid := s.branch_id;
    end if;
    p := purchase_api.http_actor(token_hash, required, true);
    perform catalog.branch_access(p, bid, true);
    if s.id is not null and p.actor = 'merchant' and (s.created_by <> p.login or s.merchant_id <> p.merchant_id) then
        raise exception 'ACCESS_DENIED' using errcode = '42501';
    end if;
    select * into saved from catalog.request_result r
     where r.login = p.login and r.operation = catalog_write.operation and r.resource = resource_key and r.request_key = catalog_write.request_key;
    if found then
        if saved.fingerprint <> fingerprint then raise exception 'IDEMPOTENCY_KEY_REUSED'; end if;
        return query select saved.status, saved.body; return;
    end if;
    if operation = 'media/create' then
        if data - array['branchId','contentType'] <> '{}'::jsonb or data->>'contentType' not in ('image/png','image/jpeg')
           or image_bytes is null or octet_length(image_bytes) not between 1 and 5242880 then
            raise exception 'INVALID_INPUT' using errcode = '22023';
        end if;
        insert into catalog.media_asset(owner_login, merchant_id, branch_id, content_type, content, checksum)
        values(p.login, p.merchant_id, bid, data->>'contentType', image_bytes, encode(sha256(image_bytes), 'hex')) returning id into mid;
        sid := mid; result := jsonb_build_object('assetId', mid::text, 'state', 'private'); result_status := 201;
    elsif operation = 'draft/create' then
        content := catalog.validate_content(data - 'branchId', p, bid);
        insert into catalog.submission(merchant_id, branch_id, created_by) values(p.merchant_id, bid, p.login) returning id into sid;
        insert into catalog.submission_revision values(sid, 1, content, clock_timestamp()); result_status := 201;
    else
        if jsonb_typeof(data->'expectedVersion') is distinct from 'number' or (data->>'expectedVersion') !~ '^[1-9][0-9]{0,8}$' then
            raise exception 'INVALID_INPUT' using errcode = '22023';
        end if;
        if s.version <> (data->>'expectedVersion')::integer then raise exception 'CATALOG_VERSION_CONFLICT'; end if;
        from_version := s.version;
        if operation = 'draft/update' then
            if s.state not in ('draft','changes_requested','withdrawn') then raise exception 'CATALOG_STATE_CONFLICT'; end if;
            content := catalog.validate_content(data - array['id','expectedVersion','branchId'], p, bid);
            if data ? 'branchId' and data->>'branchId' <> bid::text then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
            insert into catalog.submission_revision values(sid, s.current_revision + 1, content, clock_timestamp());
            update catalog.submission set current_revision = current_revision + 1, state = 'draft', version = version + 1 where id = sid;
        elsif operation = 'draft/submit' then
            if data - array['id','expectedVersion'] <> '{}'::jsonb then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
            if s.state <> 'draft' then raise exception 'CATALOG_STATE_CONFLICT'; end if;
            perform catalog.validate_content(r.content, p, bid) from catalog.submission_revision r where r.submission_id = sid and r.revision_number = s.current_revision;
            update catalog.submission set state = 'pending_review', version = version + 1 where id = sid;
        elsif operation = 'draft/withdraw' then
            if data - array['id','expectedVersion'] <> '{}'::jsonb then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
            if s.state <> 'pending_review' then raise exception 'CATALOG_STATE_CONFLICT'; end if;
            update catalog.submission set state = 'withdrawn', version = version + 1 where id = sid;
        elsif operation = 'review/decision' then
            if data - array['id','expectedVersion','expectedRevision','decision','reason'] <> '{}'::jsonb
               or jsonb_typeof(data->'expectedRevision') is distinct from 'number' or (data->>'expectedRevision') !~ '^[1-9][0-9]{0,8}$'
               or jsonb_typeof(data->'decision') is distinct from 'string' or jsonb_typeof(data->'reason') is distinct from 'string' then
                raise exception 'INVALID_INPUT' using errcode = '22023';
            end if;
            if s.current_revision <> (data->>'expectedRevision')::integer or s.state <> 'pending_review' then
                raise exception 'CATALOG_STATE_CONFLICT';
            end if;
            decision := data->>'decision';
            if decision = 'approve' then raise exception 'CATALOG_POLICY_NOT_CONFIGURED'; end if;
            if decision not in ('request_changes','reject') or length(btrim(data->>'reason')) not between 1 and 2000 then
                raise exception 'INVALID_INPUT' using errcode = '22023';
            end if;
            insert into catalog.review_decision values(sid, s.current_revision, decision, data->>'reason', p.login, clock_timestamp());
            update catalog.submission set state = case when decision = 'reject' then 'rejected' else 'changes_requested' end, version = version + 1 where id = sid;
        end if;
    end if;
    if result is null then result := catalog.submission_json(sid); end if;
    insert into catalog.audit_event(actor, operation, resource, from_version, to_version, request_key)
    values(p.login, operation, sid::text, from_version, (result->>'version')::integer, request_key);
    insert into catalog.request_result values(p.login, operation, resource_key, request_key, fingerprint, result_status, result);
    return query select result_status, result;
end $$;

create or replace function purchase_api.branch_access_write(operation text, data jsonb, token_hash text, request_key text, fingerprint text)
returns table(status integer, body jsonb) language plpgsql security definer set search_path=pg_catalog,catalog,purchase_api,pg_temp as $$
declare actor purchase_api.principal; target purchase_api.principal; a purchase_api.account;
 saved catalog.request_result; bid bigint; resource_key text; previous integer; result jsonb; enabled boolean;
begin
    actor := purchase_api.http_actor(token_hash, 'admin');
    if operation not in ('access/grant','access/revoke') then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;
    if jsonb_typeof(data) is distinct from 'object' or data - array['accountId','branchId','expectedVersion','reason'] <> '{}'::jsonb
       or jsonb_typeof(data->'expectedVersion') is distinct from 'number' or (data->>'expectedVersion') !~ '^(0|[1-9][0-9]{0,8})$'
       or jsonb_typeof(data->'reason') is distinct from 'string' or length(btrim(data->>'reason')) not between 1 and 2000
       or request_key is null or request_key !~ '^[A-Za-z0-9:._-]{1,200}$' or fingerprint is null or fingerprint !~ '^[a-f0-9]{64}$' then
        raise exception 'INVALID_INPUT' using errcode = '22023';
    end if;
    bid := (data->>'branchId')::bigint; resource_key := (data->>'accountId') || '/' || bid::text;
    perform pg_advisory_xact_lock(hashtextextended(actor.login::text || '|branch-access|' || operation || '|' || resource_key || '|' || request_key, 0));
    select * into a from purchase_api.account where id = (data->>'accountId')::uuid;
    if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
    perform pg_advisory_xact_lock(hashtextextended('branch-permission|' || a.principal_login::text || '|' || bid::text, 0));
    actor := purchase_api.http_actor(token_hash, 'admin', true);
    select * into a from purchase_api.account where id = (data->>'accountId')::uuid for share;
    select * into target from purchase_api.principal where login = a.principal_login for share;
    if target.actor <> 'merchant' then raise exception 'BRANCH_TARGET_NOT_ELIGIBLE'; end if;
    perform 1 from purchase.branch where id = bid for share;
    if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
    if not exists(select from purchase.branch where id = bid and merchant_id = target.merchant_id) then
        raise exception 'ACCESS_DENIED' using errcode = '42501';
    end if;
    select * into saved from catalog.request_result r
     where r.login = actor.login and r.operation = branch_access_write.operation and r.resource = resource_key and r.request_key = branch_access_write.request_key;
    if found then
        if saved.fingerprint <> fingerprint then raise exception 'IDEMPOTENCY_KEY_REUSED'; end if;
        return query select saved.status, saved.body; return;
    end if;
    enabled := operation = 'access/grant';
    if enabled and (not a.active or not target.active) then raise exception 'BRANCH_TARGET_NOT_ELIGIBLE'; end if;
    select version into previous from purchase_api.principal_branch where login = target.login and branch_id = bid for update;
    previous := coalesce(previous, 0);
    if previous <> (data->>'expectedVersion')::integer then raise exception 'BRANCH_VERSION_CONFLICT'; end if;
    insert into purchase_api.principal_branch(login, branch_id, active, version) values(target.login, bid, enabled, previous + 1)
    on conflict(login, branch_id) do update set active = excluded.active, version = excluded.version;
    result := jsonb_build_object('accountId', a.id::text, 'branchId', bid::text, 'active', enabled, 'version', previous + 1);
    insert into catalog.branch_access_audit(actor, target_account, target_login, branch_id, action, reason, from_version, to_version, request_key)
    values(actor.login, a.id, target.login, bid, case when enabled then 'grant' else 'revoke' end, data->>'reason', previous, previous + 1, request_key);
    insert into catalog.request_result values(actor.login, operation, resource_key, request_key, fingerprint, 200, result);
    return query select 200, result;
end $$;

-- Branch metadata and delivery policy (Sanaa default 5 km, max 8 km with operations approval).
create table if not exists catalog.branch_profile (
    branch_id bigint primary key references purchase.branch,
    name text not null check (length(btrim(name)) between 1 and 200),
    city text not null default 'Sanaa' check (length(btrim(city)) between 1 and 100),
    is_restaurant boolean not null default false,
    delivery_mode text not null default 'maqtoop' check (delivery_mode in ('self','maqtoop')),
    cod_enabled boolean not null default false,
    cod_max_road_km numeric(5,2) not null default 5.00 check (cod_max_road_km > 0 and cod_max_road_km <= 8.00),
    operations_approved boolean not null default false,
    approval_note text not null default '' check (length(approval_note) <= 500),
    version integer not null default 1 check (version > 0),
    updated_at timestamptz not null default clock_timestamp()
);

create table if not exists catalog.submission_publication (
    submission_id uuid primary key references catalog.submission,
    sku_id bigint not null references purchase.sku,
    published_revision integer not null check (published_revision > 0),
    approved_by name not null references purchase_api.principal,
    approved_at timestamptz not null default clock_timestamp()
);
create trigger immutable_submission_publication before update or delete on catalog.submission_publication
    for each row execute function catalog.immutable();

-- Preserve legacy 'الفرع <id>' when no catalog.branch_profile row exists, otherwise show named branch.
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
         order by b.id limit page_size + 1 for share loop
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

-- Extend submission_json with admin warranty commitments, linked SKU id, and publication status.
create or replace function catalog.submission_json(sid uuid) returns jsonb
language sql volatile set search_path = pg_catalog, catalog, pg_temp as $$
    select catalog.merchant_submission_json(s.id) ||
        case when exists (
            select from purchase_api.principal p
             where coalesce(p.pool_login, p.login) = session_user and p.active and p.actor = 'admin'
        ) then jsonb_build_object(
            'warrantyApprovals', (
                select coalesce(jsonb_agg(jsonb_build_object(
                    'optionIndex', a.option_index,
                    'saleAmount', a.sale_amount::text,
                    'agreementRef', a.agreement_ref
                ) order by a.option_index), '[]'::jsonb)
                  from catalog.warranty_approval a
                 where a.submission_id = s.id and a.revision_number = s.current_revision
            ),
            'productSkuId', (
                select p.sku_id::text from catalog.warranty_product_revision p
                 where p.submission_id = s.id and p.revision_number = s.current_revision
            ),
            'warrantyCommitments', (
                select coalesce(jsonb_agg(jsonb_build_object(
                    'optionIndex', c.option_index,
                    'offerId', c.offer_id::text,
                    'merchantId', c.merchant_id::text,
                    'agreementRef', c.agreement_ref
                ) order by c.option_index, c.offer_id), '[]'::jsonb)
                  from catalog.warranty_commitment c
                 where c.submission_id = s.id and c.revision_number = s.current_revision
            ),
            'published', exists(
                select from catalog.submission_publication pub
                 where pub.submission_id = s.id and pub.published_revision = s.current_revision
            )
        ) else '{}'::jsonb end
      from catalog.submission s where s.id = sid;
$$;

-- Admin demo onboarding & catalog matching endpoints (merchants, branches, delivery policies, identities, skus, offers, commitments, publish).
create function purchase_api.admin_demo_read(operation text, data jsonb, token_hash text) returns jsonb
language plpgsql security definer set search_path = pg_catalog, catalog, purchase, purchase_api, pg_temp as $$
declare answer jsonb;
begin
    perform purchase_api.http_actor(token_hash, 'admin', true);
    if operation = 'skus/list' then
        select coalesce(jsonb_agg(jsonb_build_object('skuId', s.id::text, 'name', s.name) order by s.id), '[]'::jsonb)
          into answer from purchase.sku s;
        return jsonb_build_object('items', answer);
    elsif operation = 'offers/list' then
        select coalesce(jsonb_agg(jsonb_build_object(
            'offerId', o.id::text,
            'stockId', st.id::text,
            'branchId', st.branch_id::text,
            'merchantId', b.merchant_id::text,
            'merchantName', m.name,
            'skuId', st.sku_id::text,
            'onHand', st.on_hand,
            'held', st.held,
            'allocated', st.allocated,
            'supplyAmount', o.supply_yer::text,
            'commissionRate', o.rate::text,
            'eligible', exists(select from purchase_api.eligible_offer e where e.offer_id = o.id)
        ) order by o.id), '[]'::jsonb)
          into answer
          from purchase.offer o
          join purchase.stock st on st.id = o.stock_id
          join purchase.branch b on b.id = st.branch_id
          join purchase.merchant m on m.id = b.merchant_id;
        return jsonb_build_object('items', answer);
    elsif operation = 'audit/list' then
        select coalesce(jsonb_agg(jsonb_build_object(
            'id', e.id::text, 'actor', e.actor::text, 'operation', e.operation,
            'resource', e.resource, 'fromVersion', e.from_version, 'toVersion', e.to_version,
            'recordedAt', e.recorded_at
        ) order by e.id desc), '[]'::jsonb)
          into answer from (select * from catalog.audit_event order by id desc limit 100) e;
        return jsonb_build_object('items', answer);
    end if;
    raise exception 'UNKNOWN_OPERATION' using errcode = '22023';
end $$;

create function purchase_api.admin_demo_write(operation text, data jsonb, token_hash text, request_key text, fingerprint text)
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
        if data - array['name'] <> '{}'::jsonb or jsonb_typeof(data->'name') is distinct from 'string'
           or length(btrim(data->>'name')) not between 1 and 200 then
            raise exception 'INVALID_INPUT' using errcode = '22023';
        end if;
        mid := nextval('purchase.merchant_id_seq');
        insert into purchase.merchant(id, name) values (mid, btrim(data->>'name'));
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

revoke all on catalog.branch_profile, catalog.submission_publication from public;
revoke all on function purchase_api.admin_demo_read(text, jsonb, text) from public;
revoke all on function purchase_api.admin_demo_write(text, jsonb, text, text, text) from public;
commit;
