begin;

-- A branch lot is identified by its purchase batch, independent of online offer reservations.
create table catalog.stock_lot (
 batch uuid primary key references catalog.purchase_batch,
 product text not null check(length(btrim(product)) between 1 and 160)
);
create table catalog.stock_balance (
 branch bigint references purchase.branch, batch uuid references catalog.stock_lot,
 units integer not null check(units>=0), revision integer not null default 1,
 primary key(branch,batch)
);
create table catalog.stock_request (
 id uuid primary key default gen_random_uuid(),
 branch bigint not null, batch uuid not null, destination bigint references purchase.branch,
 expected integer not null, quantity integer not null check(quantity>=0), revision integer not null,
 reason text not null check(length(btrim(reason)) between 1 and 300),
 state text not null default 'pending' check(state in ('pending','received','cancelled','rejected','approved')),
 creator name not null references purchase_api.principal, created timestamptz not null default clock_timestamp(),
 reviewer name references purchase_api.principal, decided timestamptz, decision text,
 foreign key(branch,batch) references catalog.stock_balance,
 check(destination is null or (destination<>branch and quantity>0))
);
create unique index one_open_count on catalog.stock_request(branch,batch) where destination is null and state='pending';
create index stock_inbound on catalog.stock_request(destination,created);
create table catalog.stock_event (
 id bigint generated always as identity primary key, branch bigint not null, batch uuid not null,
 action text not null, delta integer not null, balance integer not null check(balance>=0),
 ref uuid not null, actor name not null references purchase_api.principal, created timestamptz not null default clock_timestamp(),
 foreign key(branch,batch) references catalog.stock_balance
);
create index stock_history on catalog.stock_event(branch,id desc);
create table catalog.stock_retry (
 actor name references purchase_api.principal, key text, branch bigint not null, payload jsonb not null,
 result jsonb not null, primary key(actor,key)
);
revoke all on catalog.stock_lot,catalog.stock_balance,catalog.stock_request,catalog.stock_event,catalog.stock_retry from public;

create function purchase_api.inventory(bid bigint, data jsonb, token_hash text, idem text)
returns jsonb language plpgsql security definer set search_path=pg_catalog,pg_temp as $$
declare
 p purchase_api.principal;
 op text:=data->>'action';
 item uuid; dest bigint; qty integer; prev integer; change integer; ver integer; final_qty integer;
 req catalog.stock_request; retry catalog.stock_retry;
 note text:=btrim(data->>'reason'); product_name text:=btrim(data->>'product');
 event_ref uuid; answer jsonb;
begin
 p:=purchase_api.http_actor(token_hash,'merchant',true);
 perform catalog.branch_access(p,bid,true);
 if idem is null then
  return jsonb_build_object(
   'branchId',bid::text,
   'lots',coalesce((select jsonb_agg(jsonb_build_object('batch',s.batch,'product',l.product,
    'quantity',s.units,'version',s.revision,'invoice',b.invoice_ref,'supplier',b.supplier_name,
    'origin',b.branch_id::text,'cost',b.unit_cost::text,'createdAt',b.created_at) order by b.created_at desc,s.batch)
    from catalog.stock_balance s join catalog.stock_lot l on l.batch=s.batch
    join catalog.purchase_batch b on b.id=s.batch where s.branch=bid and b.merchant_id=p.merchant_id),'[]'::jsonb),
   'requests',coalesce((select jsonb_agg(jsonb_build_object('id',r.id,'batch',r.batch,'product',l.product,
    'from',r.branch::text,'to',r.destination::text,'expected',r.expected,'quantity',r.quantity,
    'state',r.state,'reason',r.reason,'decision',r.decision,'createdAt',r.created,'decided',r.decided,
    'creator',a.display_name,'reviewer',z.display_name,'stale',r.destination is null and r.state='pending' and s.revision<>r.revision)
    order by r.created desc) from catalog.stock_request r join catalog.stock_lot l on l.batch=r.batch
    join catalog.stock_balance s on s.branch=r.branch and s.batch=r.batch
    join purchase_api.principal a on a.login=r.creator left join purchase_api.principal z on z.login=r.reviewer
    where r.branch=bid or r.destination=bid),'[]'::jsonb),
   'events',coalesce((select jsonb_agg(jsonb_build_object('batch',e.batch,'product',l.product,
    'action',e.action,'delta',e.delta,'balance',e.balance,'reference',e.ref,'createdAt',e.created,'actor',a.display_name)
    order by e.id desc) from catalog.stock_event e join catalog.stock_lot l on l.batch=e.batch
    join purchase_api.principal a on a.login=e.actor where e.branch=bid),'[]'::jsonb));
 end if;
 if idem !~ '^[A-Za-z0-9:._-]{1,200}$' or op is null then raise exception 'INVALID_INPUT' using errcode='22023';end if;
 -- Serialize only stock postings of this merchant, including concurrent retries and opposite transfers.
 perform pg_advisory_xact_lock(hashtextextended('inventory:'||p.merchant_id,0));
 if op='send' then
  dest:=(data->>'destination')::bigint;
  perform catalog.branch_access(p,dest,true);
  if dest=bid then raise exception 'INVALID_INPUT' using errcode='22023';end if;
 end if;
 select * into retry from catalog.stock_retry where actor=p.login and key=idem;
 if found then
  if retry.branch<>bid or retry.payload<>data then raise exception 'IDEMPOTENCY_KEY_REUSED';end if;
  return retry.result;
 end if;
 item:=(data->>'batch')::uuid;
 qty:=(data->>'quantity')::integer;
 if op in ('purchase','send','sell','count') and
    (qty is null or qty<0 or (qty=0 and op<>'count')) then raise exception 'INVALID_INPUT' using errcode='22023';end if;
 if op in ('send','count') and coalesce(length(note),0) not between 1 and 300 then
  raise exception 'INVALID_INPUT' using errcode='22023';
 end if;
 if op in ('purchase','assign') then
  if product_name is null or length(product_name) not between 1 and 160 then raise exception 'INVALID_INPUT' using errcode='22023';end if;
  if op='purchase' then
   if coalesce(data->>'unitCost','') !~ '^[0-9]{1,13}([.][0-9]{1,2})?$' then raise exception 'INVALID_INPUT' using errcode='22023';end if;
   if exists(select from catalog.purchase_batch where branch_id=bid and supplier_name=btrim(data->>'supplierName')
      and invoice_ref=btrim(data->>'invoiceRef')) then raise exception 'DUPLICATE_INVOICE';end if;
   insert into catalog.purchase_batch(merchant_id,branch_id,supplier_name,invoice_ref,quantity,unit_cost,created_by)
    values(p.merchant_id,bid,btrim(data->>'supplierName'),btrim(data->>'invoiceRef'),qty,(data->>'unitCost')::numeric,p.login)
    returning id into item;
  else
   select quantity into qty from catalog.purchase_batch where id=item and merchant_id=p.merchant_id and branch_id=bid for update;
   if not found then raise exception 'ACCESS_DENIED' using errcode='42501';end if;
   if exists(select from catalog.stock_lot where batch=item) then raise exception 'STOCK_CHANGED';end if;
  end if;
  insert into catalog.stock_lot values(item,product_name);
  change:=qty; event_ref:=item;
 elsif op in ('send','sell','count') then
  select units,revision into prev,ver from catalog.stock_balance where branch=bid and batch=item for update;
  if not found then raise exception 'ACCESS_DENIED' using errcode='42501';end if;
  if ver is distinct from (data->>'version')::integer then raise exception 'STOCK_CHANGED';end if;
  if op<>'count' and qty>prev then raise exception 'OUT_OF_STOCK';end if;
  if op='sell' then
   if coalesce(data->>'unitAmount','') !~ '^[0-9]{1,13}([.][0-9]{1,2})?$' then raise exception 'INVALID_INPUT' using errcode='22023';end if;
   insert into catalog.pos_sale(merchant_id,branch_id,title,quantity,unit_amount,created_by)
    select p.merchant_id,bid,product,qty,(data->>'unitAmount')::numeric,p.login from catalog.stock_lot where batch=item
    returning id into event_ref;
  else
   if op='count' and exists(select from catalog.stock_request where branch=bid and batch=item and destination is null and state='pending')
     then raise exception 'COUNT_PENDING';end if;
   insert into catalog.stock_request(branch,batch,destination,expected,quantity,revision,reason,creator)
    values(bid,item,dest,prev,qty,ver,note,p.login) returning id into event_ref;
  end if;
  if op<>'count' then change:=-qty;end if;
 elsif op in ('receive','reject','cancel','approve','dismiss') then
  select * into req from catalog.stock_request where id=(data->>'request')::uuid for update;
  if not found or (case when op in ('receive','reject') then req.destination else req.branch end) is distinct from bid
   or ((req.destination is null) <> (op in ('approve','dismiss'))) then raise exception 'ACCESS_DENIED' using errcode='42501';end if;
  if req.state<>'pending' then raise exception 'STOCK_CHANGED';end if;
  if coalesce(length(note),0) not between 1 and 300 then raise exception 'INVALID_INPUT' using errcode='22023';end if;
  item:=req.batch; event_ref:=req.id;
  if op='approve' then
   select revision into ver from catalog.stock_balance where branch=bid and batch=item for update;
   if ver<>req.revision then raise exception 'STOCK_CHANGED';end if;
   change:=req.quantity-req.expected;
  elsif op<>'dismiss' then
   change:=req.quantity;
   if op='reject' then bid:=req.branch;end if;
  end if;
  update catalog.stock_request set state=case op when 'receive' then 'received' when 'cancel' then 'cancelled'
    when 'approve' then 'approved' else 'rejected' end,reviewer=p.login,decided=clock_timestamp(),decision=note where id=req.id;
 else raise exception 'INVALID_INPUT' using errcode='22023';
 end if;
 if change is not null then
  update catalog.stock_balance set units=units+change,revision=revision+1 where branch=bid and batch=item returning units into final_qty;
  if not found then
   insert into catalog.stock_balance(branch,batch,units) values(bid,item,change) returning units into final_qty;
  end if;
  insert into catalog.stock_event(branch,batch,action,delta,balance,ref,actor) values(bid,item,op,change,final_qty,event_ref,p.login);
 end if;
 answer:=jsonb_build_object('id',event_ref,'batch',item,'recorded',true);
 insert into catalog.stock_retry values(p.login,idem,case when op='reject' then req.destination else bid end,data,answer);
 return answer;
end $$;
revoke execute on function purchase_api.inventory(bigint,jsonb,text,text) from public;
-- Older POS and purchase feed functions already filter by merchant. Also apply current branch grants.
create function purchase_api.branch_feed(operation text, token_hash text)
returns jsonb language plpgsql security definer set search_path=pg_catalog,pg_temp as $$
declare p purchase_api.principal; payload jsonb;
begin
 p:=purchase_api.http_actor(token_hash,'merchant',true);
 if operation not in ('merchant/batches-list','merchant/pos-list') then
  raise exception 'ACCESS_DENIED' using errcode='42501';
 end if;
 payload:=purchase_api.demo_ops_read(operation,'{}'::jsonb,token_hash);
 return jsonb_build_object('items',coalesce((select jsonb_agg(item order by pos)
  from jsonb_array_elements(payload->'items') with ordinality as rows(item,pos)
  join purchase_api.principal_branch pb on pb.branch_id=(item->>'branchId')::bigint
  and pb.login=p.login and pb.active),'[]'::jsonb));
end $$;
revoke execute on function purchase_api.branch_feed(text,text) from public;
commit;
