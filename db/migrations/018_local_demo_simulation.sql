begin;

create function purchase_api.local_demo_provider_event(event_kind text, event_resource uuid, token_hash text)
returns jsonb language plpgsql security definer set search_path = pg_catalog, pg_temp as $$
declare event_payload jsonb;
begin
    perform purchase_api.http_actor(token_hash, 'admin', true);
    if event_kind = 'payment' then
        select jsonb_build_object(
            'type', 'payment', 'eventId', 'local-payment:' || i.id, 'attemptId', i.id,
            'providerRef', 'local-payment:' || i.id, 'amount', i.amount::text, 'currency', i.currency,
            'paidAt', to_char(i.created_at at time zone 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"')
        ) into event_payload from purchase_api.payment_intent i
        where i.id = event_resource and i.status <> 'failed';
    elsif event_kind = 'refund' then
        select jsonb_build_object(
            'type', 'refund', 'eventId', 'local-refund:' || r.id, 'refundId', r.id,
            'receiptRef', 'local-refund:' || r.id, 'amount', p.amount::text, 'currency', 'YER'
        ) into event_payload from purchase_api.refund r join purchase.payment p using (provider_ref)
        where r.id = event_resource;
    end if;
    if event_payload is null then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
    return event_payload;
end $$;

create function purchase_api.local_demo_remit(order_key bigint, token_hash text, request_key text)
returns jsonb language plpgsql security definer set search_path = pg_catalog, pg_temp as $$
declare actor purchase_api.principal; custody purchase_api.courier_custody;
begin
    perform purchase_api.http_actor(token_hash, 'admin');
    select * into custody from purchase_api.courier_custody c where c.order_id = order_key for update;
    if not found then raise exception 'NOT_FOUND' using errcode = 'P0002'; end if;
    actor := purchase_api.http_actor(token_hash, 'admin', true);
    if not custody.collected then raise exception 'CUSTODY_NOT_COLLECTED'; end if;
    if not custody.remitted then
        update purchase_api.courier_custody c set remitted = true, remitted_at = clock_timestamp(), remitted_by = actor.login
         where c.order_id = order_key returning * into custody;
        insert into catalog.audit_event(actor, operation, resource, request_key)
            values (actor.login, 'local-cod/remit', order_key::text, request_key);
    end if;
    return jsonb_build_object('orderId', order_key::text, 'amount', custody.amount_yer::text,
        'remitted', custody.remitted, 'remittedAt', custody.remitted_at);
end $$;

revoke all on function purchase_api.local_demo_provider_event(text, uuid, text) from public;
revoke all on function purchase_api.local_demo_remit(bigint, text, text) from public;

commit;
