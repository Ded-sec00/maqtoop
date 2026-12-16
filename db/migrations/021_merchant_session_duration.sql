-- Apply the merchant shift duration to newly issued sessions.
create or replace function purchase_api.auth_login(account_id uuid, expected_version integer, token_hash text, throttle_key text)
returns jsonb language plpgsql security definer set search_path=pg_catalog,purchase_api,pg_temp as $$
declare a purchase_api.account; p purchase_api.principal; expires timestamptz;
begin
    if token_hash is null or token_hash !~ '^[0-9a-f]{64}$' then raise exception 'INVALID_SESSION' using errcode = '28000'; end if;
    select * into a from purchase_api.account x where x.id = account_id for share;
    if not found or not a.active or a.password_version <> expected_version then raise exception 'INVALID_SESSION' using errcode = '28000'; end if;
    select * into p from purchase_api.principal where login = a.principal_login for share;
    if not found or not p.active or p.actor = 'service' then raise exception 'INVALID_SESSION' using errcode = '28000'; end if;
    expires := clock_timestamp() + case p.actor
        when 'merchant' then interval '10 hours'
        else interval '8 hours'
    end;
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
