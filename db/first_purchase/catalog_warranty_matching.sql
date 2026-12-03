-- Private matching preview after catalog_warranty.sql. Nothing here grants
-- checkout eligibility, reserves stock or turns an approval into a publication.
begin;

create table catalog.warranty_product_revision (
    submission_id uuid not null,
    revision_number integer not null,
    sku_id bigint not null references purchase.sku,
    primary key (submission_id, revision_number),
    foreign key (submission_id, revision_number) references catalog.submission_revision
);
create trigger immutable_warranty_product before update or delete on catalog.warranty_product_revision
    for each row execute function catalog.immutable();

create table catalog.warranty_commitment (
    submission_id uuid not null,
    revision_number integer not null,
    option_index integer not null,
    offer_id bigint not null references purchase.offer,
    merchant_id bigint not null references purchase.merchant,
    agreement_ref text not null check (length(agreement_ref) <= 200 and agreement_ref ~ '[^[:space:]]'),
    reviewer name not null references purchase_api.principal,
    recorded_at timestamptz not null default clock_timestamp(),
    primary key (submission_id, revision_number, option_index, offer_id),
    foreign key (submission_id, revision_number, option_index) references catalog.warranty_approval,
    foreign key (submission_id, revision_number) references catalog.warranty_product_revision
);

create function catalog.check_warranty_commitment() returns trigger
language plpgsql set search_path = pg_catalog, pg_temp as $$
begin
    perform 1 from purchase_api.principal
     where login = new.reviewer and actor = 'admin' and active for share;
    if not found then raise exception 'active reviewer required' using errcode = '23514'; end if;
    perform 1
      from catalog.warranty_product_revision r
      join purchase.stock s on s.sku_id = r.sku_id
      join purchase.offer o on o.stock_id = s.id
      join purchase.branch b on b.id = s.branch_id and b.merchant_id = new.merchant_id
     where r.submission_id = new.submission_id and r.revision_number = new.revision_number
       and o.id = new.offer_id for share of o, s, b;
    if not found then raise exception 'warranty commitment product mismatch' using errcode = '23514'; end if;
    return new;
end $$;

create trigger validate_warranty_commitment before insert on catalog.warranty_commitment
    for each row execute function catalog.check_warranty_commitment();
create trigger immutable_warranty_commitment before update or delete on catalog.warranty_commitment
    for each row execute function catalog.immutable();

-- All options read the single physical stock row owned by each offer.
-- Equal financial ranks retain all tied candidates for the subsequent
-- distance/age rules. An offer ID does not decide a commercial tie.
create view catalog.warranty_candidates with (security_invoker = true) as
select a.submission_id, a.revision_number, a.option_index, p.sku_id, o.id as offer_id,
       s.id as stock_id, a.sale_amount, o.supply_yer, o.supply_yer * o.rate as fee,
       dense_rank() over (
           partition by a.submission_id, a.revision_number, a.option_index
           order by o.supply_yer, (o.supply_yer * o.rate) desc
       ) as financial_rank
  from catalog.warranty_approval a
  join catalog.submission d on d.id = a.submission_id and d.current_revision = a.revision_number
  join catalog.warranty_product_revision p using (submission_id, revision_number)
  join catalog.warranty_commitment c using (submission_id, revision_number, option_index)
  join purchase.offer o on o.id = c.offer_id
  join purchase_api.eligible_offer e on e.offer_id = o.id
  join purchase.stock s on s.id = o.stock_id and s.sku_id = p.sku_id
  join purchase.branch b on b.id = s.branch_id and b.merchant_id = c.merchant_id
 where d.state = 'pending_review' and s.on_hand > s.held + s.allocated;

revoke all on catalog.warranty_product_revision, catalog.warranty_commitment, catalog.warranty_candidates from public;
revoke all on function catalog.check_warranty_commitment() from public;
commit;
