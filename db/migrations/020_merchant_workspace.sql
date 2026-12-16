begin;

create table catalog.branch_integration_settings (
    branch_id bigint primary key references purchase.branch,
    system_name text not null check (length(btrim(system_name)) between 1 and 120),
    api_url text not null check (length(api_url) between 1 and 500),
    version integer not null default 1 check (version > 0),
    updated_at timestamptz not null default clock_timestamp(),
    updated_by name not null references purchase_api.principal
);

create table catalog.branch_integration_document (
    id uuid primary key default gen_random_uuid(),
    branch_id bigint not null references purchase.branch,
    name text not null check (length(name) between 1 and 140),
    content bytea not null check (octet_length(content) between 5 and 524288),
    checksum text not null check (checksum ~ '^[0-9a-f]{64}$'),
    created_at timestamptz not null default clock_timestamp(),
    created_by name not null references purchase_api.principal,
    unique (branch_id, checksum)
);
revoke all on catalog.branch_integration_settings, catalog.branch_integration_document from public;

create function purchase_api.merchant_workspace(operation text, branch bigint, payload jsonb, token_hash text)
returns jsonb language plpgsql security definer set search_path = pg_catalog, pg_temp as $$
declare
    p purchase_api.principal;
    settings catalog.branch_integration_settings;
    requested_version integer;
    document_id uuid;
begin
    p := purchase_api.http_actor(token_hash, 'merchant', true);
    perform 1 from purchase_api.principal_branch pb
    join purchase.branch b on b.id = pb.branch_id
    where pb.login = p.login and pb.branch_id = branch and pb.active and b.merchant_id = p.merchant_id
    for share of pb;
    if not found then raise exception 'ACCESS_DENIED' using errcode = '42501'; end if;

    if operation = 'employees' then
        return jsonb_build_object('items', coalesce((select jsonb_agg(jsonb_build_object(
            'displayName', member.display_name,
            'loginName', account.login_name,
            'active', account.active and member.active,
            'isCurrent', member.login = p.login
        ) order by account.login_name)
        from purchase_api.principal_branch assigned
        join purchase_api.principal member on member.login = assigned.login
        join purchase_api.account account on account.principal_login = member.login
        where assigned.branch_id = branch and assigned.active and member.actor = 'merchant'
          and member.merchant_id = p.merchant_id and not member.is_pool), '[]'::jsonb));
    elsif operation = 'save-settings' then
        requested_version := (payload->>'version')::integer;
        -- Serialize competing edits of this branch without holding a lock during any external call.
        perform pg_advisory_xact_lock(hashtextextended('merchant-settings:' || branch::text, 0));
        select * into settings from catalog.branch_integration_settings m where m.branch_id = branch;
        if coalesce(settings.version, 0) <> requested_version then
            if settings.system_name = payload->>'systemName' and settings.api_url = payload->>'apiUrl' then
                return jsonb_build_object('version', settings.version, 'systemName', settings.system_name, 'apiUrl', settings.api_url, 'updatedAt', settings.updated_at);
            end if;
            raise exception 'CATALOG_VERSION_CONFLICT';
        end if;
        insert into catalog.branch_integration_settings (branch_id, system_name, api_url, updated_by)
        values (branch, payload->>'systemName', payload->>'apiUrl', p.login)
        on conflict (branch_id) do update set system_name = excluded.system_name, api_url = excluded.api_url,
            version = branch_integration_settings.version + 1, updated_at = clock_timestamp(), updated_by = p.login
        returning * into settings;
    elsif operation = 'settings' then
        select * into settings from catalog.branch_integration_settings m where m.branch_id = branch;
    elsif operation = 'documents' then
        return jsonb_build_object('items', coalesce((select jsonb_agg(jsonb_build_object(
            'id', d.id, 'name', d.name, 'bytes', octet_length(d.content), 'createdAt', d.created_at
        ) order by d.created_at desc, d.id)
        from catalog.branch_integration_document d where d.branch_id = branch), '[]'::jsonb));
    elsif operation = 'upload' then
        perform pg_advisory_xact_lock(hashtextextended('merchant-documents:' || branch::text, 0));
        select d.id into document_id from catalog.branch_integration_document d
            where d.branch_id = branch and d.checksum = payload->>'checksum';
        if document_id is null then
            if (select count(*) from catalog.branch_integration_document d where d.branch_id = branch) >= 50 then
                raise exception 'BRANCH_ARCHIVE_LIMIT';
            end if;
            insert into catalog.branch_integration_document (branch_id, name, content, checksum, created_by)
            values (branch, payload->>'name', decode(payload->>'content','base64'), payload->>'checksum', p.login)
            returning id into document_id;
        end if;
        return jsonb_build_object('id', document_id);
    elsif operation = 'download' then
        return (select jsonb_build_object('name', d.name, 'content', encode(d.content, 'base64'))
            from catalog.branch_integration_document d where d.branch_id = branch and d.id = (payload->>'id')::uuid);
    else
        raise exception 'INVALID_INPUT' using errcode = '22023';
    end if;
    return jsonb_build_object('version', coalesce(settings.version, 0), 'systemName', settings.system_name,
        'apiUrl', settings.api_url, 'updatedAt', settings.updated_at);
end $$;
revoke execute on function purchase_api.merchant_workspace(text,bigint,jsonb,text) from public;

commit;
