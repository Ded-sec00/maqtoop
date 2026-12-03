-- Apply once after catalog_options.sql. Approval belongs to one option on one
-- immutable revision. It changes neither the review state nor the sale catalog.
begin;

create table catalog.warranty_approval (
    submission_id uuid not null,
    revision_number integer not null,
    option_index integer not null check (option_index between 0 and 11),
    -- NUMERIC preserves the input scale. A typmod would pad or round the price.
    sale_amount numeric not null check (
        sale_amount > 0 and sale_amount < 1000000000000000000 and scale(sale_amount) <= 8
    ),
    agreement_ref text not null check (length(agreement_ref) <= 200 and agreement_ref ~ '[^[:space:]]'),
    reviewer name not null references purchase_api.principal,
    approved_at timestamptz not null default clock_timestamp(),
    primary key (submission_id, revision_number, option_index),
    foreign key (submission_id, revision_number) references catalog.submission_revision
);

create trigger immutable_warranty_approval before update or delete on catalog.warranty_approval
    for each row execute function catalog.immutable();

create function catalog.valid_warranty_option(option_data jsonb, require_complete boolean)
returns boolean language plpgsql immutable set search_path = pg_catalog, pg_temp as $$
declare
    text_fields constant text[] := array[
        'coverage', 'exclusions', 'guarantorName', 'claimProcedure', 'startTerms', 'replacementTerms'
    ];
    allowed_fields constant text[] := text_fields || array['duration', 'unit', 'guarantorKind'];
    field text;
begin
    if jsonb_typeof(option_data) is distinct from 'object' then return false; end if;
    if (option_data - allowed_fields) <> '{}'::jsonb or (require_complete and not (option_data ?& allowed_fields)) then
        return false;
    end if;
    if option_data ? 'duration' and (jsonb_typeof(option_data->'duration') <> 'number'
        or (option_data->>'duration') !~ '^[1-9][0-9]{0,3}$') then return false; end if;
    if option_data ? 'unit' and (jsonb_typeof(option_data->'unit') <> 'string'
        or option_data->>'unit' not in ('day', 'month', 'year')) then return false; end if;
    if option_data ? 'guarantorKind' and (jsonb_typeof(option_data->'guarantorKind') <> 'string'
        or option_data->>'guarantorKind' not in ('manufacturer', 'agent', 'supplier', 'other')) then return false; end if;
    foreach field in array text_fields loop
        if option_data ? field and (
            jsonb_typeof(option_data->field) <> 'string'
            or length(option_data->>field) > (case when field = 'guarantorName' then 200 else 2000 end)
            or (require_complete and (option_data->>field) !~ '[^[:space:]]')
        ) then return false; end if;
    end loop;
    return true;
end $$;

-- Reuse every existing handset and private media check, including on submission.
alter function catalog.validate_content(jsonb, purchase_api.principal, bigint) rename to validate_handset_fields;
create function catalog.validate_content(data jsonb, p purchase_api.principal, bid bigint)
returns jsonb language plpgsql set search_path = pg_catalog, catalog, pg_temp as $$
declare
    options jsonb := data->'warrantyOptions';
    handset jsonb;
begin
    if jsonb_typeof(data) is distinct from 'object' then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
    handset := catalog.validate_handset_fields(data - 'warrantyOptions', p, bid);
    if options is null then return handset; end if;
    if jsonb_typeof(options) <> 'array' then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
    if jsonb_array_length(options) > 12 or exists (
        select from jsonb_array_elements(options) opt where not catalog.valid_warranty_option(opt.value, false)
    ) then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
    return handset || jsonb_build_object('warrantyOptions', options);
end $$;

-- The existing update path holds the submission row lock before inserting its
-- next revision. Carry forward only an omitted field, never an explicit [].
create function catalog.inherit_warranty_options() returns trigger
language plpgsql set search_path = pg_catalog, catalog, pg_temp as $$
declare previous_options jsonb;
begin
    select r.content->'warrantyOptions' into previous_options
      from catalog.submission_revision r
     where r.submission_id = new.submission_id and r.revision_number = new.revision_number - 1;
    if previous_options is not null then
        new.content := new.content || jsonb_build_object('warrantyOptions', previous_options);
    end if;
    return new;
end $$;
create trigger inherit_warranty_options before insert on catalog.submission_revision
    for each row when (new.revision_number > 1 and not (new.content ? 'warrantyOptions'))
    execute function catalog.inherit_warranty_options();

-- Keep the stable list renderers intact. The legacy detail/write renderer
-- needs a fresh statement snapshot after writes. Both halves of this projection
-- use that same snapshot and the session's server-owned principal.
create or replace function catalog.submission_json(sid uuid) returns jsonb
language sql volatile set search_path = pg_catalog, catalog, pg_temp as $$
    select catalog.merchant_submission_json(s.id) ||
        case when exists (
            select from purchase_api.principal p where p.login = session_user and p.active and p.actor = 'admin'
        ) then jsonb_build_object('warrantyApprovals', (
            select coalesce(jsonb_agg(jsonb_build_object(
                'optionIndex', a.option_index, 'saleAmount', a.sale_amount::text, 'agreementRef', a.agreement_ref
            ) order by a.option_index), '[]'::jsonb)
              from catalog.warranty_approval a
             where a.submission_id = s.id and a.revision_number = s.current_revision
        )) else '{}'::jsonb end
      from catalog.submission s where s.id = sid;
$$;

create function purchase_api.approve_catalog_warranty(data jsonb, token_hash text, request_key text, fingerprint text)
returns table(status integer, body jsonb)
language plpgsql security definer set search_path = pg_catalog, catalog, purchase_api, pg_temp as $$
declare
    operation_name constant text := 'review/warranty-approval';
    reviewer purchase_api.principal;
    submission catalog.submission;
    saved catalog.request_result;
    submission_id uuid;
    option_no integer;
    selected_option jsonb;
    price numeric;
    result jsonb;
begin
    perform purchase_api.http_actor(token_hash, 'admin');
    if jsonb_typeof(data) is distinct from 'object' or jsonb_typeof(data->'id') is distinct from 'string'
        or (data->>'id') !~* '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
        or request_key is null or request_key !~ '^[A-Za-z0-9:._-]{1,200}$'
        or fingerprint is null or fingerprint !~ '^[a-f0-9]{64}$'
    then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;

    submission_id := (data->>'id')::uuid;
    perform pg_advisory_xact_lock(hashtextextended(
        session_user::text || '|catalog|' || operation_name || '|' || submission_id::text || '|' || request_key, 0
    ));
    select s.* into submission from catalog.submission s where s.id = submission_id for update;
    reviewer := purchase_api.http_actor(token_hash, 'admin', true);
    if submission.id is null then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
    select r.* into saved from catalog.request_result r
     where r.login = reviewer.login and r.operation = operation_name and r.resource = submission_id::text
       and r.request_key = approve_catalog_warranty.request_key;
    if found then
        if saved.fingerprint <> fingerprint then raise exception 'IDEMPOTENCY_KEY_REUSED'; end if;
        return query select saved.status, saved.body;
        return;
    end if;

    if (data - array['id','expectedVersion','expectedRevision','optionIndex','saleAmount','agreementRef']) <> '{}'::jsonb
        or jsonb_typeof(data->'expectedVersion') is distinct from 'number' or (data->>'expectedVersion') !~ '^[1-9][0-9]{0,8}$'
        or jsonb_typeof(data->'expectedRevision') is distinct from 'number' or (data->>'expectedRevision') !~ '^[1-9][0-9]{0,8}$'
        or jsonb_typeof(data->'optionIndex') is distinct from 'number' or (data->>'optionIndex') !~ '^([0-9]|1[01])$'
        or jsonb_typeof(data->'saleAmount') is distinct from 'string' or (data->>'saleAmount') !~ '^(0|[1-9][0-9]{0,17})(\.[0-9]{1,8})?$'
        or jsonb_typeof(data->'agreementRef') is distinct from 'string' or length(data->>'agreementRef') > 200
        or (data->>'agreementRef') !~ '[^[:space:]]'
    then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
    price := (data->>'saleAmount')::numeric;
    if price <= 0 then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;
    if submission.version <> (data->>'expectedVersion')::integer then raise exception 'CATALOG_VERSION_CONFLICT'; end if;
    if submission.state <> 'pending_review' or submission.current_revision <> (data->>'expectedRevision')::integer then
        raise exception 'CATALOG_STATE_CONFLICT';
    end if;

    option_no := (data->>'optionIndex')::integer;
    select r.content->'warrantyOptions'->option_no into selected_option
      from catalog.submission_revision r
     where r.submission_id = submission.id and r.revision_number = submission.current_revision;
    if not catalog.valid_warranty_option(selected_option, true) then raise exception 'INVALID_INPUT' using errcode = '22023'; end if;

    insert into catalog.warranty_approval(submission_id, revision_number, option_index, sale_amount, agreement_ref, reviewer)
        values (submission.id, submission.current_revision, option_no, price, data->>'agreementRef', reviewer.login)
        on conflict on constraint warranty_approval_pkey do nothing;
    if not found then raise exception 'CATALOG_STATE_CONFLICT'; end if;
    update catalog.submission s set version = s.version + 1 where s.id = submission.id;
    result := catalog.submission_json(submission.id);
    insert into catalog.audit_event(actor, operation, resource, from_version, to_version, request_key)
        values (reviewer.login, operation_name, submission.id::text, submission.version, submission.version + 1, request_key);
    insert into catalog.request_result(login, operation, resource, request_key, fingerprint, status, body)
        values (reviewer.login, operation_name, submission.id::text, request_key, fingerprint, 200, result);
    return query select 200, result;
end $$;

revoke all on catalog.warranty_approval from public;
revoke all on function catalog.valid_warranty_option(jsonb, boolean) from public;
revoke all on function catalog.validate_handset_fields(jsonb, purchase_api.principal, bigint) from public;
revoke all on function catalog.validate_content(jsonb, purchase_api.principal, bigint) from public;
revoke all on function catalog.inherit_warranty_options() from public;
revoke all on function catalog.submission_json(uuid) from public;
revoke all on function purchase_api.approve_catalog_warranty(jsonb, text, text, text) from public;
commit;
