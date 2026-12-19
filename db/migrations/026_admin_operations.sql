begin;
create schema admin_ops;
revoke all on schema admin_ops from public;

-- Scope is the platform's own books. Merchant assets are never platform assets.
create table admin_ops.permission(
 actor uuid references purchase_api.account, screen text, primary key(actor,screen)
);
create table admin_ops.receipt(
 id bigint generated always as identity primary key,
 actor uuid not null references purchase_api.account,
 screen text not null, revision int not null, request_key text not null,
 fields jsonb not null, created_at timestamptz not null default clock_timestamp(),
 unique(actor,screen,revision), unique(actor,request_key)
);
create table admin_ops.account(
 code text primary key check(code ~ '^[A-Za-z0-9_-]{1,32}$' and code<>'-'),
 parent text references admin_ops.account, label text not null,
 kind text not null check(kind in ('أصل','التزام','إيراد','مصروف','حقوق ملكية','مخزون','ذمم الموردين','صندوق','فروق الجرد','رواتب','مستحقات الموظفين','سلف الموظفين')),
 currency text not null check(currency ~ '^[A-Z]{3}$'), receipt bigint unique not null references admin_ops.receipt
);
create unique index control_per_currency on admin_ops.account(kind,currency)
 where kind in ('مخزون','ذمم الموردين','صندوق','فروق الجرد','رواتب','مستحقات الموظفين','سلف الموظفين');
create table admin_ops.entry(
 receipt bigint references admin_ops.receipt, line int, primary key(receipt,line),
 account text not null references admin_ops.account, debit numeric(30,8) not null check(debit<>0)
);
create table admin_ops.supplier(
 ref text primary key, label text not null, phone text not null, address text not null,
 currency text not null check(currency ~ '^[A-Z]{3}$'), receipt bigint unique not null references admin_ops.receipt
);
create table admin_ops.lot(
 id bigint primary key references admin_ops.receipt, supplier text not null references admin_ops.supplier,
 invoice text not null, sku text not null, cost numeric(24,8) not null check(cost>0),
 currency text not null, unique(supplier,invoice)
);
create table admin_ops.balance(
 lot bigint references admin_ops.lot, warehouse text check(warehouse ~ '^[A-Za-z0-9_-]{1,40}$'),
 quantity int not null check(quantity>=0), revision int not null default 1,
 primary key(lot,warehouse)
);
create table admin_ops.movement(
 receipt bigint references admin_ops.receipt, lot bigint not null, warehouse text not null, delta int not null check(delta<>0),
 primary key(receipt,warehouse), foreign key(lot,warehouse) references admin_ops.balance
);
create table admin_ops.category(
 label text primary key, parent text references admin_ops.category, position int not null,
 attributes text not null, unit text not null, receipt bigint unique references admin_ops.receipt
);
create table admin_ops.exchange_rate(
 source text, target text, effective date, rate numeric(24,8) not null check(rate>0),
 reference text not null, receipt bigint unique references admin_ops.receipt,
 primary key(source,target,effective), check(source<>target and source ~ '^[A-Z]{3}$' and target ~ '^[A-Z]{3}$')
);
create table admin_ops.employee(
 name text primary key, job text not null, office text not null, basis text not null,
 wage numeric(24,8) not null check(wage>0), effective date not null, receipt bigint unique references admin_ops.receipt
);
create table admin_ops.leave_request(
 receipt bigint primary key references admin_ops.receipt, employee text not null references admin_ops.employee,
 kind text not null, starts date not null, ends date not null check(ends>=starts), reason text not null
);

create function admin_ops.amount(val text) returns numeric language plpgsql immutable as $$
declare n text:=translate(val,'٠١٢٣٤٥٦٧٨٩٫','0123456789.');
begin
 if n is null or n !~ '^[0-9]{1,13}([.][0-9]{1,8})?$' or n::numeric>1000000000000
 then raise exception 'INVALID_AMOUNT' using errcode='22023'; end if;
 return n::numeric;
end $$;

create function admin_ops.units(val text) returns int language plpgsql immutable as $$
declare n numeric:=admin_ops.amount(val);
begin
 if n<>trunc(n) or n>2147483647 then raise exception 'INVALID_QUANTITY' using errcode='22023'; end if;
 return n::int;
end $$;

create function admin_ops.control(k text,c text) returns text language plpgsql as $$
declare ac text;
begin
 select code into ac from admin_ops.account where kind=k and currency=c;
 if ac is null then raise exception 'MISSING_CONTROL' using errcode='22023'; end if;
 return ac;
end $$;

create function admin_ops.validate_journal() returns trigger language plpgsql security definer set search_path=pg_catalog,pg_temp as $$
begin
 if (select sum(debit)<>0 or count(distinct account)<2 or count(distinct currency)<>1
     from admin_ops.entry join admin_ops.account on code=account where entry.receipt=new.receipt)
 then raise exception 'UNBALANCED_JOURNAL' using errcode='23514'; end if;
 return null;
end $$;
create constraint trigger validate_journal after insert on admin_ops.entry
 deferrable initially deferred for each row execute function admin_ops.validate_journal();

create function purchase_api.admin_execute(page text, data jsonb, digest text, idem text)
returns jsonb language plpgsql security definer set search_path=pg_catalog,pg_temp as $$
declare
 uid uuid; doc purchase_api.admin_form_draft; f jsonb; required jsonb;
 rec admin_ops.receipt; lotrow admin_ops.lot; bal admin_ops.balance;
 seq bigint; cur text; dr text; cr text; src text; dst text; qty int; delta int;
 value numeric; paid numeric; cost numeric; cash text; name_ text; st date; en date;
begin
 perform purchase_api.http_actor(digest,'admin',true);
 select account_id into strict uid from purchase_api.http_session where token_hash=digest;
 perform 1 from admin_ops.permission where actor=uid and screen=page for share;
 if not found then raise exception 'ACCESS_DENIED' using errcode='42501'; end if;
 required:=$schema${
 "A10": [
  "اسم القسم",
  "القسم الأب",
  "ترتيب العرض",
  "خصائص الصنف",
  "وحدة القياس"
 ],
 "A23": [
  "نوع السند",
  "من حساب",
  "إلى حساب",
  "المبلغ",
  "العملة",
  "المرجع",
  "البيان"
 ],
 "A24": [
  "عملة المصدر",
  "عملة الهدف",
  "سعر الصرف",
  "تاريخ السريان",
  "المصدر"
 ],
 "A54": [
  "رمز الصنف",
  "الكمية الدفترية",
  "الكمية الفعلية",
  "سبب الفرق",
  "المسؤول"
 ],
 "A55": [
  "مخزن المصدر",
  "مخزن الوجهة",
  "رقم الدفعة",
  "الكمية المرسلة",
  "الكمية المستلمة",
  "سبب الفرق"
 ],
 "A61": [
  "اسم المورد",
  "الهاتف",
  "العنوان",
  "العملة",
  "مرجع الاتفاق"
 ],
 "A69": [
  "الحساب الأب",
  "رمز الحساب",
  "اسم الحساب",
  "النوع",
  "العملة"
 ],
 "A70": [
  "الحساب المدين",
  "الحساب الدائن",
  "مدين",
  "دائن",
  "العملة",
  "البيان"
 ],
 "A75": [
  "المورد",
  "رقم الفاتورة",
  "المخزن",
  "الصنف",
  "الكمية",
  "تكلفة الوحدة",
  "المدفوع",
  "العملة"
 ],
 "A78": [
  "اسم الموظف",
  "الوظيفة",
  "الفرع",
  "أساس الأجر",
  "الأجر",
  "تاريخ السريان"
 ],
 "A79": [
  "اسم الموظف",
  "نوع الإجازة",
  "تاريخ البداية",
  "تاريخ النهاية",
  "السبب"
 ]
}$schema$::jsonb->page;
 if required is null then raise exception 'UNKNOWN_PAGE' using errcode='22023'; end if;
 if idem is null then
  return jsonb_build_object('items',coalesce((select jsonb_agg(x) from
   (select id::text as id,created_at as posted,fields from admin_ops.receipt
    where screen=page order by id desc limit 50) x),'[]'::jsonb),
   'stock',case when page in ('A54','A55','A75') then
    coalesce((select jsonb_agg(x) from (select lot::text as lot,sku,warehouse,quantity,revision
     from admin_ops.balance join admin_ops.lot on id=lot order by lot desc,warehouse limit 100) x),'[]'::jsonb) end,
   'balances',case when page in ('A23','A69','A70') then
    coalesce((select jsonb_agg(x) from (select code,label,currency,coalesce(sum(debit),0)::text as net
     from admin_ops.account left join admin_ops.entry e on e.account=code group by code order by code limit 200) x),'[]'::jsonb) end);
 end if;
 if data is null or jsonb_typeof(data)<>'object' or not (data ?& array['revision','fields'])
    or data-'revision'-'fields'<>'{}'::jsonb or jsonb_typeof(data->'revision')<>'number'
    or (data->>'revision') !~ '^[1-9][0-9]{0,8}$' or jsonb_typeof(data->'fields')<>'object'
    or idem !~ '^[A-Za-z0-9:._-]{1,200}$' then raise exception 'INVALID_DOCUMENT' using errcode='22023'; end if;
 -- One writer per platform ledger. Recheck both saved content and revision under lock.
 perform pg_advisory_xact_lock(hashtextextended('admin_ops.platform',0));
 select * into rec from admin_ops.receipt where actor=uid and
   (request_key=idem or (screen=page and revision=(data->>'revision')::int)) order by (request_key=idem) desc limit 1;
 if found then
  if rec.screen<>page or rec.revision<>(data->>'revision')::int or rec.fields<>data->'fields'
   then raise exception 'REVISION_CHANGED' using errcode='40001'; end if;
  return jsonb_build_object('receipt',rec.id::text,'replayed',true);
 end if;
 select * into doc from purchase_api.admin_form_draft where owner_id=uid and screen=page for update;
 if not found or doc.revision<>(data->>'revision')::int or doc.fields<>data->'fields'
 then raise exception 'REVISION_CHANGED' using errcode='40001'; end if;
 f:=doc.fields;
 if exists(select from jsonb_array_elements_text(required) k where not (f ? k) or length(btrim(f->>k))=0)
 then raise exception 'MISSING_FIELD' using errcode='22023'; end if;
 insert into admin_ops.receipt(actor,screen,revision,request_key,fields)
 values(uid,page,doc.revision,idem,f) returning id into seq;
 cur:=f->>'العملة';
 case page
 when 'A69' then
  if f->>'الحساب الأب'<>'-' and not exists(select from admin_ops.account where code=f->>'الحساب الأب' and currency=cur)
   then raise exception 'UNKNOWN_PARENT' using errcode='22023'; end if;
  insert into admin_ops.account values(f->>'رمز الحساب',nullif(f->>'الحساب الأب','-'),f->>'اسم الحساب',f->>'النوع',cur,seq);
 when 'A61' then
  insert into admin_ops.supplier values(f->>'مرجع الاتفاق',f->>'اسم المورد',f->>'الهاتف',f->>'العنوان',cur,seq);
 when 'A23','A70' then
  if page='A23' then
   dr:=f->>'إلى حساب'; cr:=f->>'من حساب'; value:=admin_ops.amount(f->>'المبلغ');
   if f->>'نوع السند' not in ('قبض','صرف','تحويل') then raise exception 'BAD_KIND' using errcode='22023';end if;
   if exists(select from admin_ops.receipt where screen=page and fields->>'المرجع'=f->>'المرجع' and id<>seq)
    then raise exception 'DUPLICATE_REF' using errcode='23505';end if;
  else
   dr:=f->>'الحساب المدين'; cr:=f->>'الحساب الدائن'; value:=admin_ops.amount(f->>'مدين');
   if value<>admin_ops.amount(f->>'دائن') then raise exception 'UNBALANCED' using errcode='22023'; end if;
  end if;
  if value<=0 or (select count(*) from admin_ops.account where code in (dr,cr) and currency=cur
   and kind not in ('مخزون','ذمم الموردين','فروق الجرد'))<>2 then raise exception 'INVALID_ACCOUNTS' using errcode='22023'; end if;
  insert into admin_ops.entry values(seq,1,dr,value),(seq,2,cr,-value);
 when 'A75' then
  qty:=admin_ops.units(f->>'الكمية'); cost:=admin_ops.amount(f->>'تكلفة الوحدة'); paid:=admin_ops.amount(f->>'المدفوع');
  value:=qty*cost; src:=f->>'المخزن';
  if value<=0 or paid>value or not exists(select from admin_ops.supplier where ref=f->>'المورد' and currency=cur)
   then raise exception 'INVALID_INVOICE' using errcode='22023';end if;
  insert into admin_ops.lot values(seq,f->>'المورد',f->>'رقم الفاتورة',f->>'الصنف',cost,cur);
  insert into admin_ops.balance(lot,warehouse,quantity) values(seq,src,qty);
  insert into admin_ops.movement values(seq,seq,src,qty);
  insert into admin_ops.entry values(seq,1,admin_ops.control('مخزون',cur),value);
  if paid>0 then insert into admin_ops.entry values(seq,2,admin_ops.control('صندوق',cur),-paid);end if;
  if paid<value then insert into admin_ops.entry values(seq,3,admin_ops.control('ذمم الموردين',cur),paid-value);end if;
 when 'A54','A55' then
  name_:=case when page='A54' then f->>'رمز الصنف' else f->>'رقم الدفعة' end;
  if name_ !~ '^[1-9][0-9]{0,17}:[A-Za-z0-9_-]{1,40}:[1-9][0-9]{0,8}$'
   then raise exception 'INVALID_LOT' using errcode='22023'; end if;
  src:=split_part(name_,':',2);
  select * into bal from admin_ops.balance where lot=split_part(name_,':',1)::bigint and warehouse=src for update;
  if not found or bal.revision<>split_part(name_,':',3)::int then raise exception 'STALE_STOCK' using errcode='40001';end if;
  select * into strict lotrow from admin_ops.lot where id=bal.lot;
  if page='A54' then
   if bal.quantity<>admin_ops.units(f->>'الكمية الدفترية') then raise exception 'STALE_STOCK' using errcode='40001';end if;
   delta:=admin_ops.units(f->>'الكمية الفعلية')-bal.quantity;
   if delta=0 then raise exception 'UNCHANGED' using errcode='22023'; end if;
   value:=delta*lotrow.cost;cur:=lotrow.currency;
   insert into admin_ops.entry values(seq,1,admin_ops.control('مخزون',cur),value),(seq,2,admin_ops.control('فروق الجرد',cur),-value);
  else
   dst:=f->>'مخزن الوجهة';qty:=admin_ops.units(f->>'الكمية المرسلة');
   if src<>f->>'مخزن المصدر' or src=dst or qty=0 or qty>bal.quantity or qty<>admin_ops.units(f->>'الكمية المستلمة')
    then raise exception 'INVALID_TRANSFER' using errcode='22023'; end if;
   delta:=-qty;
   insert into admin_ops.balance as b(lot,warehouse,quantity) values(bal.lot,dst,qty)
    on conflict(lot,warehouse) do update set quantity=b.quantity+qty,revision=b.revision+1;
   insert into admin_ops.movement values(seq,bal.lot,dst,qty);
  end if;
  update admin_ops.balance set quantity=quantity+delta,revision=revision+1 where lot=bal.lot and warehouse=src;
  insert into admin_ops.movement values(seq,bal.lot,src,delta);
 when 'A10' then
  insert into admin_ops.category values(f->>'اسم القسم',nullif(f->>'القسم الأب','-'),admin_ops.units(f->>'ترتيب العرض'),f->>'خصائص الصنف',f->>'وحدة القياس',seq);
 when 'A24' then
  insert into admin_ops.exchange_rate values(f->>'عملة المصدر',f->>'عملة الهدف',(f->>'تاريخ السريان')::date,admin_ops.amount(f->>'سعر الصرف'),f->>'المصدر',seq);
 when 'A78' then
  insert into admin_ops.employee values(f->>'اسم الموظف',f->>'الوظيفة',f->>'الفرع',f->>'أساس الأجر',admin_ops.amount(f->>'الأجر'),(f->>'تاريخ السريان')::date,seq);
 when 'A79' then
  st:=(f->>'تاريخ البداية')::date; en:=(f->>'تاريخ النهاية')::date; name_:=f->>'اسم الموظف';
  if exists(select from admin_ops.leave_request where employee=name_ and starts<=en and ends>=st)
   then raise exception 'LEAVE_OVERLAP' using errcode='23505'; end if;
  insert into admin_ops.leave_request values(seq,name_,f->>'نوع الإجازة',st,en,f->>'السبب');
 else raise exception 'UNKNOWN_PAGE' using errcode='22023';
 end case;
 if exists(select from admin_ops.account a join admin_ops.entry e on e.account=a.code where a.kind='صندوق'
           group by a.code having sum(e.debit)<0) then raise exception 'INSUFFICIENT_CASH' using errcode='22023';end if;
 return jsonb_build_object('receipt',seq::text,'replayed',false);
end $$;
revoke all on all tables in schema admin_ops from public;
revoke all on all functions in schema admin_ops from public;
revoke execute on function purchase_api.admin_execute(text,jsonb,text,text) from public;
commit;
