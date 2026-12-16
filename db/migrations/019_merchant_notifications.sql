begin;

create table purchase_api.merchant_notice_read (
    login name not null references purchase_api.principal,
    event_id text not null,
    read_at timestamptz not null default clock_timestamp(),
    primary key (login, event_id)
);
revoke all on purchase_api.merchant_notice_read from public;

-- The event sources are committed records. Their identifiers survive retries and restarts.
create function purchase_api.merchant_notice_events(merchant_login name, owner_id bigint)
returns table(event_id text, kind text, reference_id text, branch_id bigint, label text, detail text, occurred_at timestamptz)
language sql stable set search_path = pg_catalog, pg_temp as $$
    with branches as (
        select pb.branch_id from purchase_api.principal_branch pb
        join purchase.branch b on b.id = pb.branch_id
        where pb.login = merchant_login and pb.active and b.merchant_id = owner_id
    ), orders as (
        select ms.order_id, st.branch_id, sk.name
        from purchase.merchant_share ms
        join purchase.order_item oi on oi.order_id = ms.order_id
        join purchase.stock st on st.id = oi.stock_id
        join purchase.sku sk on sk.id = st.sku_id
        join branches b on b.branch_id = st.branch_id
        where ms.merchant_id = owner_id
    )
    select 'review:' || d.submission_id || ':' || d.revision_number, d.decision,
           d.submission_id::text, s.branch_id, r.content->>'suggestedTitle', d.reason, d.decided_at
    from catalog.review_decision d join catalog.submission s on s.id = d.submission_id
    join branches b on b.branch_id = s.branch_id
    join catalog.submission_revision r on r.submission_id = d.submission_id and r.revision_number = d.revision_number
    where s.merchant_id = owner_id
    union all
    select 'published:' || s.id || ':' || p.published_revision, 'published', s.id::text, s.branch_id,
           r.content->>'suggestedTitle', null, p.approved_at
    from catalog.submission_publication p join catalog.submission s on s.id = p.submission_id
    join branches b on b.branch_id = s.branch_id
    join catalog.submission_revision r on r.submission_id = s.id and r.revision_number = p.published_revision
    where s.merchant_id = owner_id
    union all
    select 'paid:' || o.order_id, 'paid', o.order_id::text, o.branch_id, o.name, null, pay.paid_at
    from orders o join purchase.payment pay on pay.quote_id = o.order_id and pay.fulfilled
    union all
    select 'cod:' || o.order_id, 'cod', o.order_id::text, o.branch_id, o.name, null, codes.created_at
    from orders o join purchase_api.quote_address address on address.quote_id = o.order_id and address.payment_method = 'cod'
    join purchase_api.order_demo_codes codes on codes.order_id = o.order_id
    union all
    select h.kind || ':' || o.order_id, h.kind, o.order_id::text, o.branch_id, o.name, null, h.recorded_at
    from orders o join purchase.handoff h on h.order_id = o.order_id
$$;
revoke execute on function purchase_api.merchant_notice_events(name,bigint) from public;

create function purchase_api.merchant_notices(token_hash text, unread_only boolean, before_event text)
returns jsonb language plpgsql security definer set search_path = pg_catalog, pg_temp as $$
declare principal purchase_api.principal;
begin
    principal := purchase_api.http_actor(token_hash, 'merchant', true);
    return (
        with events as materialized (
            select e.*, r.read_at is not null as seen
            from purchase_api.merchant_notice_events(principal.login, principal.merchant_id) e
            left join purchase_api.merchant_notice_read r on r.login = principal.login and r.event_id = e.event_id
        ), page as materialized (
            select e.* from events e
            where (not unread_only or not e.seen)
              and (before_event is null or (e.occurred_at, e.event_id) <
                  (select c.occurred_at, c.event_id from events c where c.event_id = before_event))
            order by e.occurred_at desc, e.event_id desc limit 26
        )
        select jsonb_build_object(
            'unreadCount', (select count(*) from events where not seen),
            'hasMore', (select count(*) > 25 from page),
            'items', coalesce((select jsonb_agg(jsonb_build_object(
                'id', e.event_id, 'kind', e.kind, 'referenceId', e.reference_id, 'branchId', e.branch_id::text,
                'branchName', coalesce(b.name, 'الفرع ' || e.branch_id::text),
                'label', e.label, 'detail', e.detail, 'occurredAt', e.occurred_at, 'read', e.seen
            ) order by e.occurred_at desc, e.event_id desc)
            from (select * from page order by occurred_at desc, event_id desc limit 25) e
            left join catalog.branch_profile b on b.branch_id = e.branch_id), '[]'::jsonb)
        )
    );
end $$;
revoke execute on function purchase_api.merchant_notices(text,boolean,text) from public;

create function purchase_api.mark_merchant_notices(token_hash text, target_event text)
returns boolean language plpgsql security definer set search_path = pg_catalog, pg_temp as $$
declare principal purchase_api.principal;
begin
    principal := purchase_api.http_actor(token_hash, 'merchant', true);
    if target_event is not null and not exists (
        select 1 from purchase_api.merchant_notice_events(principal.login, principal.merchant_id) e where e.event_id = target_event
    ) then return false; end if;
    insert into purchase_api.merchant_notice_read(login, event_id)
        select principal.login, e.event_id from purchase_api.merchant_notice_events(principal.login, principal.merchant_id) e
        where target_event is null or e.event_id = target_event
        on conflict do nothing;
    return true;
end $$;
revoke execute on function purchase_api.mark_merchant_notices(text,text) from public;

commit;
