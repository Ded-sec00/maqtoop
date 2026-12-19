import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';

// Called only on the fresh isolated database after the handover tests.
export async function verifyPosting(db, settings) {
  const {apiUrl,adminLogin,adminPassword,merchantLogin,merchantPassword}=settings;
  assert.equal(new URL(apiUrl).hostname,'127.0.0.1');
  const login=async (loginName,password)=>{
    const r=await fetch(apiUrl+'/v1/auth/login',{method:'POST',headers:{'content-type':'application/json'},body:JSON.stringify({loginName,password})});
    assert.equal(r.status,200);
    return (await r.json()).accessToken;
  };
  const admin=await login(adminLogin,adminPassword);
  const merchant=await login(merchantLogin,merchantPassword);
  async function call(path,body,status=200,token=admin,key=randomUUID()){
    const res=await fetch(apiUrl+'/v1/admin/drafts/'+path,{method:body?'POST':'GET',
      headers:{authorization:'Bearer '+token,...(body?{'content-type':'application/json','idempotency-key':key}:{})},
      body:body?JSON.stringify(body):undefined});
    const result=await res.json();
    assert.equal(res.status,status,path+' expected '+status+' got '+res.status+' '+(result.code??result.error?.code??''));
    return result;
  }
  async function save(page,fields){
    const {revision}=await call(page);
    const saved=await call(page,{revision,fields});
    return {revision:saved.revision,fields};
  }
  const post=async(page,fields,status=200)=>call(page+'/execute',await save(page,fields),status);
  const screens='A10 A23 A24 A54 A55 A61 A69 A70 A75 A78 A79'.split(' ');
  const granted=await db.query(`select screen from admin_ops.permission p join purchase_api.account a
      on p.actor=a.id where a.login_name=$1 order by screen`,[adminLogin]);
  assert.deepEqual(granted.rows.map(r=>r.screen),screens);
  const removed=await db.query(`delete from admin_ops.permission where screen='A69'
      and actor=(select id from purchase_api.account where login_name=$1) returning actor`,[adminLogin]);
  try { await call('A69/execute',null,403); }
  finally { await db.query("insert into admin_ops.permission(actor,screen) values($1,'A69')",[removed.rows[0].actor]); }
  await call('A69/execute',null,403,merchant);
  for(const [code,kind] of Object.entries({INV:'مخزون',AP:'ذمم الموردين',CASH:'صندوق',DIFF:'فروق الجرد',EQ:'حقوق ملكية',BANK:'أصل'}))
    await post('A69',{'الحساب الأب':'-','رمز الحساب':code,'اسم الحساب':kind,'النوع':kind,'العملة':'YER'});
  const entry={'الحساب المدين':'CASH','الحساب الدائن':'EQ','مدين':'1000','دائن':'1000','العملة':'YER','البيان':'افتتاح'};
  await post('A70',{...entry,'دائن':'999'},400);
  await post('A70',entry);
  await post('A23',{'نوع السند':'تحويل','من حساب':'CASH','إلى حساب':'BANK','المبلغ':'100','العملة':'YER','المرجع':'TX1','البيان':'نقل'});
  await post('A61',{'اسم المورد':'مورد اختبار','الهاتف':'000','العنوان':'تجريبي','العملة':'YER','مرجع الاتفاق':'SUP'});
  const invoice={'المورد':'SUP','رقم الفاتورة':'QA-1','المخزن':'WH1','الصنف':'SKU','الكمية':'١٢','تكلفة الوحدة':'100','المدفوع':'300','العملة':'YER'};
  await post('A75',{...invoice,'المدفوع':'1000'},409);
  const saved=await save('A75',invoice);
  await call('A75/execute',saved,403,merchant);
  const [a,b]=await Promise.all([call('A75/execute',saved),call('A75/execute',saved)]);
  assert.ok(a.receipt && a.receipt===b.receipt && a.replayed!==b.replayed);
  await post('A75',invoice,409);
  const key=a.receipt+':WH1:1';
  const transfer={'مخزن المصدر':'WH1','مخزن الوجهة':'WH2','رقم الدفعة':key,'الكمية المرسلة':'4','الكمية المستلمة':'4','سبب الفرق':'مطابق'};
  await post('A55',{...transfer,'الكمية المستلمة':'3'},400);
  await post('A55',transfer);
  await post('A55',transfer,409);
  await post('A54',{'رمز الصنف':a.receipt+':WH1:2','الكمية الدفترية':'8','الكمية الفعلية':'7','سبب الفرق':'تالف','المسؤول':'فاحص'});
  const {stock}=await call('A54/execute');
  assert.deepEqual(stock.map(x=>[x.warehouse,x.quantity]),[['WH1',7],['WH2',4]]);
  const {balances}=await call('A69/execute');
  assert.deepEqual(Object.fromEntries(balances.map(x=>[x.code,Number(x.net)])),{INV:1100,DIFF:100,CASH:600,AP:-900,EQ:-1000,BANK:100});
  await post('A10',{'اسم القسم':'ملحقات','القسم الأب':'-','ترتيب العرض':'1','خصائص الصنف':'لون','وحدة القياس':'قطعة'});
  await post('A24',{'عملة المصدر':'USD','عملة الهدف':'YER','سعر الصرف':'500','تاريخ السريان':'2026-01-01','المصدر':'اختبار'});
  await post('A78',{'اسم الموظف':'موظف اختبار','الوظيفة':'مدقق','الفرع':'الرئيسي','أساس الأجر':'شهري','الأجر':'500','تاريخ السريان':'2026-01-01'});
  const leave={'اسم الموظف':'موظف اختبار','نوع الإجازة':'سنوية','تاريخ البداية':'2026-06-01','تاريخ النهاية':'2026-06-07','السبب':'اختبار'};
  await post('A79',leave);
  await post('A79',leave,409);
  assert.equal((await db.query('select count(*)::int n from admin_ops.receipt')).rows[0].n,16);
  return {screens,stockVerified:true,ledgerVerified:true,concurrentReplay:true,unauthorizedDenied:true};
}