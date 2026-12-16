-- A merchant identity is bound to the activity of its first classified branch.
-- Mixed historical data requires an explicit reconciliation before this migration.
do $$
begin
    if exists (
        select 1 from catalog.branch_profile p join purchase.branch b on b.id = p.branch_id
        group by b.merchant_id having count(distinct p.is_restaurant) > 1
    ) then
        raise exception 'MERCHANT_MIXED_ACTIVITY_REQUIRES_REVIEW';
    end if;
end $$;

create table catalog.merchant_activity (
    merchant_id bigint primary key references purchase.merchant,
    is_restaurant boolean not null
);

revoke all on catalog.merchant_activity from public;
insert into catalog.merchant_activity (merchant_id, is_restaurant)
select distinct b.merchant_id, p.is_restaurant
from catalog.branch_profile p join purchase.branch b on b.id = p.branch_id;

create function catalog.enforce_merchant_activity() returns trigger
language plpgsql security definer set search_path = pg_catalog, pg_temp as $$
declare
    owner_id bigint;
    owner_activity boolean;
begin
    select merchant_id into strict owner_id from purchase.branch where id = new.branch_id;
    insert into catalog.merchant_activity (merchant_id, is_restaurant)
    values (owner_id, new.is_restaurant)
    on conflict (merchant_id) do nothing;

    select is_restaurant into strict owner_activity
    from catalog.merchant_activity where merchant_id = owner_id;

    if owner_activity <> new.is_restaurant then
        raise exception 'MERCHANT_ACTIVITY_MISMATCH';
    end if;
    return new;
end $$;

revoke all on function catalog.enforce_merchant_activity() from public;
create trigger branch_single_merchant_activity
before insert or update of is_restaurant, branch_id on catalog.branch_profile
for each row execute function catalog.enforce_merchant_activity();
