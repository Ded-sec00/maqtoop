begin;
create table catalog.serial_register(
 merchant bigint references purchase.merchant, batch uuid not null references catalog.stock_lot, code text not null,
 primary key(merchant,code), check(code ~ '^[0-9A-Z]{6,32}$')
);
revoke all on catalog.serial_register from public;
create function purchase_api.register_purchase(bid bigint, payload jsonb, token_hash text, idem_key text)
returns jsonb language plpgsql security definer set search_path=pg_catalog,pg_temp as $$
declare p purchase_api.principal; result jsonb; codes jsonb:=payload->'serials'; uid uuid;
begin
 p:=purchase_api.http_actor(token_hash,'merchant',true);
 perform catalog.branch_access(p,bid,true);
 if payload->>'action' is distinct from 'purchase' or jsonb_typeof(codes) is distinct from 'array'
   or jsonb_array_length(codes) not between 1 and 500 or jsonb_array_length(codes)<>(payload->>'quantity')::integer
   or idem_key is null then raise exception 'INVALID_INPUT' using errcode='22023';end if;
 result:=purchase_api.inventory(bid,payload,token_hash,idem_key);
 uid:=(result->>'batch')::uuid;
 if not exists(select from catalog.serial_register where batch=uid) then
  insert into catalog.serial_register select p.merchant_id,uid,upper(code) from jsonb_array_elements_text(codes) as t(code);
 end if;
 return result;
end $$;
revoke execute on function purchase_api.register_purchase(bigint,jsonb,text,text) from public;

create table catalog.cash_shift (
 id uuid primary key default gen_random_uuid(), branch bigint not null references purchase.branch,
 cashier name not null references purchase_api.principal, opened timestamptz not null default clock_timestamp(),
 opening numeric not null check(opening>=0), closed timestamptz, counted numeric check(counted>=0),
 expected numeric, denominations jsonb, note text
);
create unique index cashier_open on catalog.cash_shift(cashier,branch) where closed is null;
alter table catalog.pos_sale add column cash_shift uuid references catalog.cash_shift;
create index pos_shift_index on catalog.pos_sale(cash_shift);
create function catalog.attach_shift() returns trigger language plpgsql
set search_path=pg_catalog,pg_temp as $$
begin
 perform pg_advisory_xact_lock(hashtextextended('cash:'||new.created_by::text||':'||new.branch_id,0));
 select id into new.cash_shift from catalog.cash_shift where branch=new.branch_id and cashier=new.created_by and closed is null;
 return new;
end $$;
create trigger sale_shift before insert on catalog.pos_sale for each row execute function catalog.attach_shift();

create table catalog.merchant_record(
 id uuid primary key default gen_random_uuid(), branch bigint not null references purchase.branch,
 actor name not null references purchase_api.principal, kind text not null, data jsonb not null,
 created timestamptz not null default clock_timestamp(), status text not null default 'pending',
 idem text not null, request jsonb not null, unique(actor,idem)
);
create index record_feed on catalog.merchant_record(branch,kind,created desc);
create unique index contact_name on catalog.merchant_record(branch,kind,lower(data->>'name')) where kind in ('customer','supplier');
create unique index contact_phone on catalog.merchant_record(branch,kind,(data->>'phone')) where kind in ('customer','supplier') and data->>'phone'<>'';
create unique index ready_order on catalog.merchant_record(branch,(data->>'order')) where kind='ready';
revoke all on catalog.merchant_record,catalog.cash_shift from public;
revoke execute on function catalog.attach_shift() from public;

-- A posted payable is distinct from a pending order or a cash counter sale.
create function catalog.merchant_funds(bid bigint) returns jsonb language sql stable
set search_path=pg_catalog,pg_temp as $$
 with orders as (
  select i.order_id,i.supply-i.fee net,
    case when a.city='Sanaa' and coalesce(qa.payment_method,'prepaid')='prepaid'
     and exists(select from purchase.payment pm where pm.quote_id=i.order_id and pm.fulfilled)
     and exists(select from purchase.handoff h where h.order_id=i.order_id and h.kind='delivered')
     and exists(select from purchase.journal j join purchase.posting p on p.journal_id=j.id
      where j.quote_id=i.order_id and j.kind='release' and p.account='merchant_payable' and p.signed_amount=-py.amount)
     then py.amount end released
  from purchase.order_item i join purchase.stock s on s.id=i.stock_id
  left join purchase.payable py on py.order_id=i.order_id
  left join purchase_api.quote_address qa on qa.quote_id=i.order_id
  left join purchase_api.delivery_address a on a.id=qa.address_id where s.branch_id=bid
 ), totals as (
  select coalesce(sum(released),0) credited,coalesce(sum(net) filter(where released is null),0) pending from orders
 ), reserved as (
  select coalesce(sum((data->>'amount')::numeric),0) amount from catalog.merchant_record
   where branch=bid and kind='withdraw' and status in ('pending','paid')
 )
 select jsonb_build_object('credited',credited::text,'pending',pending::text,'reserved',amount::text,
 'available',(credited-amount)::text) from totals,reserved
$$;
revoke execute on function catalog.merchant_funds(bigint) from public;

create function purchase_api.merchant_operations(bid bigint, payload jsonb, token_hash text, idem_key text)
returns jsonb language plpgsql security definer set search_path=pg_catalog,pg_temp as $$
declare
 p purchase_api.principal; op text:=payload->>'action'; d jsonb:=payload-'action';
 prior catalog.merchant_record; sh catalog.cash_shift; sale catalog.pos_sale; lot catalog.stock_balance;
 orig catalog.purchase_batch; n integer; already bigint; val numeric; actual numeric; expected_amount numeric;
 rid uuid:=gen_random_uuid(); state text:='pending'; entries jsonb; shifts jsonb;
begin
 p:=purchase_api.http_actor(token_hash,'merchant',true);
 perform catalog.branch_access(p,bid,true);
 if idem_key is null then
  select coalesce(jsonb_agg(jsonb_build_object('id',s.id,'opened',s.opened,'closed',s.closed,
   'opening',s.opening::text,'counted',s.counted::text,'note',s.note,
   'expected',coalesce(s.expected,s.opening+t.sales)::text,'sales',t.sales::text,'invoices',t.invoices) order by s.opened desc),'[]'::jsonb)
  into shifts from catalog.cash_shift s cross join lateral
   (select count(*) invoices,coalesce(sum(quantity*unit_amount),0) sales from catalog.pos_sale where cash_shift=s.id) t
   where s.branch=bid and s.cashier=p.login;
  select coalesce(jsonb_agg(m.data||jsonb_build_object('id',m.id,'action',m.kind,'state',m.status,'createdAt',m.created)
    order by m.created desc),'[]'::jsonb) into entries from catalog.merchant_record m
   where m.branch=bid and m.kind not in ('open','close');
  return jsonb_build_object('branchId',bid::text,'shifts',shifts,'records',entries,'funds',catalog.merchant_funds(bid),
   'serials',coalesce((select jsonb_agg(jsonb_build_object('batch',r.batch,'serial',r.code,'invoice',b.invoice_ref,'product',l.product))
     from catalog.serial_register r join catalog.purchase_batch b on b.id=r.batch join catalog.stock_lot l on l.batch=r.batch
     where r.merchant=p.merchant_id and b.branch_id=bid),'[]'::jsonb));
 end if;
 if idem_key !~ '^[A-Za-z0-9:._-]{1,200}$' or op is null or octet_length(payload::text)>12000 then
  raise exception 'INVALID_INPUT' using errcode='22023';end if;
 perform pg_advisory_xact_lock(hashtextextended('inventory:'||p.merchant_id,0));
 select * into prior from catalog.merchant_record where actor=p.login and idem=idem_key;
 if found then
  if prior.branch<>bid or prior.request<>payload then raise exception 'IDEMPOTENCY_KEY_REUSED';end if;
  return jsonb_build_object('id',prior.id,'recorded',true);
 end if;
 if op in ('open','close') then
  perform pg_advisory_xact_lock(hashtextextended('cash:'||p.login::text||':'||bid,0));
  select * into sh from catalog.cash_shift where branch=bid and cashier=p.login and closed is null for update;
  if op='open' then
   if found then raise exception 'SHIFT_CHANGED';end if;
   if coalesce(d->>'amount','') !~ '^[0-9]{1,13}([.][0-9]{1,8})?$' then raise exception 'INVALID_INPUT' using errcode='22023';end if;
   insert into catalog.cash_shift(id,branch,cashier,opening) values(rid,bid,p.login,(d->>'amount')::numeric);
  else
   if not found or sh.id is distinct from (d->>'shift')::uuid then raise exception 'SHIFT_CHANGED';end if;
   select sh.opening+coalesce(sum(quantity*unit_amount),0) into expected_amount from catalog.pos_sale where cash_shift=sh.id;
   if expected_amount is distinct from (d->>'expected')::numeric then raise exception 'SHIFT_CHANGED';end if;
   if jsonb_typeof(d->'counts') is distinct from 'object' or
    not (d->'counts' ?& array['1000','500','250','200','100','50','20','10']) or
    exists(select from jsonb_each_text(d->'counts') where key not in ('1000','500','250','200','100','50','20','10')
     or coalesce(value,'') !~ '^[0-9]{1,9}$') then raise exception 'INVALID_INPUT' using errcode='22023';end if;
   select sum(key::numeric*value::numeric) into actual from jsonb_each_text(d->'counts');
   if actual<>expected_amount and coalesce(length(btrim(d->>'note')),0)=0 then raise exception 'EXPLAIN_DIFFERENCE';end if;
   update catalog.cash_shift set closed=clock_timestamp(),counted=actual,expected=expected_amount,
     denominations=d->'counts',note=d->>'note' where id=sh.id;
  end if;
  state:='recorded';
 elsif op in ('customer','supplier') then
  if coalesce(length(btrim(d->>'name')),0) not between 2 and 140 or
     ((op='supplier' or d->>'phone'<>'') and coalesce(d->>'phone','') !~ '^[0-9]{7,15}$')
    then raise exception 'INVALID_INPUT' using errcode='22023';end if;
  d:=d||jsonb_build_object('name',btrim(d->>'name')); state:='recorded';
 elsif op='ready' then
  perform 1 from purchase.order_item i join purchase.stock s on s.id=i.stock_id
    where i.order_id=(d->>'order')::bigint and s.branch_id=bid for update of i;
  if not found then raise exception 'ACCESS_DENIED' using errcode='42501';end if;
  perform 1 from purchase.merchant_share where order_id=(d->>'order')::bigint for update;
  if exists(select from purchase.handoff where order_id=(d->>'order')::bigint) then raise exception 'STOCK_CHANGED';end if;
  state:='ready';
 elsif op='withdraw' then
  if coalesce(d->>'amount','') !~ '^[0-9]{1,13}([.][0-9]{1,8})?$' or coalesce(length(btrim(d->>'beneficiary')),0)<2 then
   raise exception 'INVALID_INPUT' using errcode='22023';end if;
  val:=(d->>'amount')::numeric;
  if val<=0 or val>(catalog.merchant_funds(bid)->>'available')::numeric then raise exception 'INSUFFICIENT_FUNDS';end if;
 elsif op='cancel-withdraw' then
  update catalog.merchant_record set status='cancelled' where id=(d->>'request')::uuid
    and actor=p.login and branch=bid and status='pending' and kind='withdraw';
  if not found then raise exception 'STOCK_CHANGED';end if;
  state:='recorded';
 elsif op in ('claim','exchange') then
  select * into sale from catalog.pos_sale where id=(d->>'invoice')::uuid and branch_id=bid and merchant_id=p.merchant_id for update;
  if not found then raise exception 'ACCESS_DENIED' using errcode='42501';end if;
  if coalesce(length(btrim(d->>'issue')),0)<1 or coalesce(length(btrim(d->>'route')),0)<1 then raise exception 'INVALID_INPUT' using errcode='22023';end if;
  if op='claim' then
   if coalesce(length(d->>'serial'),0) not between 6 and 32 or (d->>'date')::date not between
      (sale.created_at at time zone 'Asia/Aden')::date and (clock_timestamp() at time zone 'Asia/Aden')::date
     then raise exception 'INVALID_INPUT' using errcode='22023';end if;
   if exists(select from catalog.merchant_record where branch=bid and kind='claim' and data->>'invoice'=sale.id::text
      and lower(data->>'serial')=lower(d->>'serial') and status='pending') then raise exception 'CASE_PENDING';end if;
  else
   n:=(d->>'quantity')::integer;
   select coalesce(sum((data->>'quantity')::integer),0) into already from catalog.merchant_record
    where branch=bid and kind='exchange' and data->>'invoice'=sale.id::text and status not in ('rejected','cancelled');
   if n is null or n<1 or n+already>sale.quantity or d->>'route' not in ('inspection','replacement') then raise exception 'OUT_OF_STOCK';end if;
  end if;
  d:=d||jsonb_build_object('product',sale.title);
 elsif op='return' then
  n:=(d->>'quantity')::integer;
  select * into orig from catalog.purchase_batch where id=(d->>'batch')::uuid and merchant_id=p.merchant_id and branch_id=bid;
  if not found then raise exception 'ACCESS_DENIED' using errcode='42501';end if;
  select * into lot from catalog.stock_balance where branch=bid and batch=orig.id for update;
  if not found or lot.revision is distinct from (d->>'version')::integer then raise exception 'STOCK_CHANGED';end if;
  select coalesce(sum((data->>'quantity')::integer),0) into already from catalog.merchant_record
    where branch=bid and kind='return' and data->>'batch'=orig.id::text;
  if n is null or n<=0 or n>lot.units or n+already>orig.quantity then raise exception 'OUT_OF_STOCK';end if;
  update catalog.stock_balance set units=units-n,revision=revision+1 where branch=bid and batch=orig.id;
  insert into catalog.stock_event(branch,batch,action,delta,balance,ref,actor) values(bid,orig.id,op,-n,lot.units-n,rid,p.login);
  d:=d||jsonb_build_object('amount',(n*orig.unit_cost)::text,'supplier',orig.supplier_name,'invoice',orig.invoice_ref);
  state:='returned';
 elsif op='offer' then
  if coalesce(d->>'price','') !~ '^[0-9]{1,13}([.][0-9]{1,12})?$' or (d->>'start')::date>(d->>'end')::date
   or length(btrim(d->>'name'))=0 or length(btrim(d->>'product'))=0 then raise exception 'INVALID_INPUT' using errcode='22023';end if;
  if exists(select from catalog.merchant_record where branch=bid and kind='offer'
    and lower(data->>'product')=lower(d->>'product') and (data->>'start')::date<=(d->>'end')::date
    and (data->>'end')::date>=(d->>'start')::date and (data->>'channel'=d->>'channel'
      or data->>'channel'='كل القنوات' or d->>'channel'='كل القنوات')) then raise exception 'OFFER_OVERLAP';end if;
  state:='draft';
 else raise exception 'INVALID_INPUT' using errcode='22023';
 end if;
 insert into catalog.merchant_record(id,branch,actor,kind,data,status,idem,request)
 values(rid,bid,p.login,op,d,state,idem_key,payload);
 return jsonb_build_object('id',rid,'recorded',true);
end $$;
revoke execute on function purchase_api.merchant_operations(bigint,jsonb,text,text) from public;

create or replace function purchase_api.branch_feed(operation text, token_hash text)
returns jsonb language plpgsql security definer set search_path=pg_catalog,pg_temp as $$
declare p purchase_api.principal; payload jsonb;
begin
 p:=purchase_api.http_actor(token_hash,'merchant',true);
 if operation not in ('merchant/batches-list','merchant/pos-list','merchant/orders') then
  raise exception 'ACCESS_DENIED' using errcode='42501';
 end if;
 payload:=purchase_api.demo_ops_read(operation,'{}'::jsonb,token_hash);
 return jsonb_build_object('items',coalesce((select jsonb_agg(item order by pos)
  from jsonb_array_elements(payload->'items') with ordinality as rows(item,pos)
  join purchase_api.principal_branch pb on pb.branch_id=(item->>'branchId')::bigint
  and pb.login=p.login and pb.active),'[]'::jsonb));
end $$;
commit;
