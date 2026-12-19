begin;
-- Only private, editable drafts. No business operation or approval is implied.
create table purchase_api.admin_form_draft (
 owner_id uuid not null references purchase_api.account(id),
 screen text not null,
 revision integer not null check (revision > 0),
 fields jsonb not null,
 last_key text not null,
 changed_at timestamptz not null default clock_timestamp(),
 primary key(owner_id,screen)
);
revoke all on purchase_api.admin_form_draft from public;

create function purchase_api.admin_draft(screen_id text, payload jsonb, token_digest text, request_key text)
returns jsonb language plpgsql security definer set search_path=pg_catalog,pg_temp as $$
declare
 actor_id uuid;
 rec purchase_api.admin_form_draft;
 allowed jsonb := $fields${
  "A05": [
    "اسم العميل",
    "رقم الهاتف",
    "المنطقة",
    "الصنف",
    "الكمية",
    "طريقة الدفع",
    "سبب إنشاء الطلب"
  ],
  "A07": [
    "باركود الطرد",
    "رقم الطلب",
    "الكمية المستلمة",
    "حالة الاستلام",
    "ملاحظات المخزن"
  ],
  "A10": [
    "اسم القسم",
    "القسم الأب",
    "ترتيب العرض",
    "خصائص الصنف",
    "وحدة القياس"
  ],
  "A13": [
    "اسم التاجر",
    "المنشأة",
    "الفرع",
    "نسبة العمولة",
    "تاريخ السريان",
    "الشروط"
  ],
  "A16": [
    "مرجع الشحنة",
    "مرجع الإثبات",
    "نتيجة الفحص",
    "سبب القرار"
  ],
  "A17": [
    "المحافظة",
    "المنطقة",
    "شركة الشحن",
    "رسوم التوصيل",
    "نطاق الخدمة"
  ],
  "A18": [
    "رقم الطلب",
    "نوع المشكلة",
    "القناة",
    "الأولوية",
    "وصف الشكوى"
  ],
  "A19": [
    "رقم البلاغ",
    "نتيجة الفحص",
    "جهة التحمل",
    "تكلفة التوصيل",
    "سبب القرار"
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
  "A25": [
    "اسم الجهة",
    "نوع الخدمة",
    "العملة",
    "مرجع حساب التحصيل"
  ],
  "A26": [
    "اسم الحملة",
    "نوع العرض",
    "تاريخ البداية",
    "تاريخ النهاية",
    "مصدر التمويل",
    "قيمة الخصم"
  ],
  "A27": [
    "عنوان الرسالة",
    "القناة",
    "الجمهور",
    "نص الرسالة"
  ],
  "A30": [
    "اسم الموظف",
    "الوظيفة",
    "الفرع",
    "أساس الأجر",
    "الأجر",
    "العملة",
    "تاريخ البداية",
    "الشروط"
  ],
  "A32": [
    "حجم النص",
    "عدد الصفوف"
  ],
  "A33": [
    "رقم الطلب",
    "نوع الاستثناء",
    "الطرف المعني",
    "مرجع الإثبات",
    "السبب"
  ],
  "A35": [
    "المرجع",
    "المستفيد",
    "المبلغ",
    "الرسوم",
    "العملة",
    "ملاحظة الاعتماد"
  ],
  "A38": [
    "اسم المجموعة",
    "موضع العرض",
    "ترتيب العرض",
    "عنوان القسم"
  ],
  "A45": [
    "مرجع الجهة",
    "المبلغ المتوقع",
    "المبلغ المستلم",
    "العملة",
    "سبب التسوية"
  ],
  "A47": [
    "القيمة",
    "العملة",
    "مصدر الإصدار",
    "تاريخ الانتهاء"
  ],
  "A49": [
    "موضوع الاستعلام",
    "السؤال"
  ],
  "A50": [
    "مرجع النسخة",
    "تاريخ آخر فحص",
    "بيئة الاختبار"
  ],
  "A51": [
    "رقم الطلب",
    "الصنف",
    "التاجر البديل",
    "سبب الاختيار"
  ],
  "A52": [
    "رقم الطلب",
    "الصنف الأصلي",
    "الصنف البديل",
    "السعر الأصلي",
    "السعر البديل",
    "موافقة العميل"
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
  "A56": [
    "رقم الطلب",
    "رقم الشحنة",
    "عدد الطرود المطلوبة",
    "عدد الطرود المستلمة",
    "الناقل"
  ],
  "A58": [
    "نوع الجهاز",
    "الموديل",
    "الحالة",
    "نتيجة الفحص",
    "الضمان",
    "ملاحظات المراجع"
  ],
  "A59": [
    "اسم الفرع",
    "مصدر المنتجات",
    "رمز الصنف الخارجي",
    "رمز الصنف الداخلي"
  ],
  "A61": [
    "اسم المورد",
    "الهاتف",
    "العنوان",
    "العملة",
    "مرجع الاتفاق"
  ],
  "A64": [
    "اسم المطعم",
    "منفذ التوصيل",
    "مسافة الطريق",
    "حد المسافة"
  ],
  "A65": [
    "رقم التذكرة",
    "الموظف المسؤول",
    "رسالة العميل",
    "ملاحظة داخلية"
  ],
  "A66": [
    "رقم القرار",
    "الصنف",
    "الكمية",
    "حالة الاستلام",
    "الطرف المسؤول"
  ],
  "A67": [
    "مرجع السلة",
    "عدد الطلبات",
    "عدد الطلبات المسلّمة",
    "الجهة الممولة"
  ],
  "A68": [
    "رمز الكوبون",
    "تاريخ البداية",
    "تاريخ النهاية",
    "السعر الأصلي",
    "قيمة الخصم",
    "مصدر التمويل"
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
  "A71": [
    "الفترة",
    "عدد القيود المعلقة",
    "نتيجة المطابقة",
    "المراجع"
  ],
  "A72": [
    "صندوق المصدر",
    "صندوق الوجهة",
    "عملة المصدر",
    "عملة الهدف",
    "المبلغ",
    "سعر الصرف",
    "الرسوم"
  ],
  "A73": [
    "مرجع الحساب",
    "جهة الدفع",
    "مرجع الإثبات",
    "المبلغ",
    "العملة"
  ],
  "A74": [
    "اسم التاجر",
    "الرصيد المتاح",
    "المبلغ",
    "الرسوم",
    "جهة الصرف"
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
  "A76": [
    "رقم الطلب",
    "الصنف",
    "السعر الأصلي",
    "قيمة الخصم",
    "المبلغ المردود",
    "العملة"
  ],
  "A77": [
    "نوع التقرير",
    "الحساب",
    "العملة",
    "تاريخ البداية",
    "تاريخ النهاية"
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
  ],
  "A80": [
    "اسم الموظف",
    "قيمة السلفة",
    "المدفوع",
    "عدد الأقساط",
    "العملة"
  ],
  "A81": [
    "اسم الموظف",
    "الفترة",
    "الأجر",
    "العمولات",
    "الاستقطاعات",
    "العملة"
  ],
  "A82": [
    "الدور",
    "الفرع",
    "القسم",
    "الصلاحية",
    "سبب التعديل"
  ],
  "A83": [
    "الفرع",
    "معرف الجهاز",
    "مرجع العملية",
    "وصف التعارض"
  ],
  "A84": [
    "اسم المزود",
    "نطاق الخدمة",
    "بيئة الاختبار"
  ],
  "A85": [
    "مرجع البطاقة",
    "قيمة البطاقة",
    "المبلغ المستخدم",
    "العملة"
  ],
  "A86": [
    "مرجع النسخة",
    "بيئة الاختبار",
    "نتيجة فحص الملفات",
    "نتيجة المصالحة",
    "الملاحظات"
  ]
}$fields$::jsonb -> screen_id;
begin
 perform purchase_api.http_actor(token_digest,'admin',true);
 select account_id into strict actor_id from purchase_api.http_session where token_hash=token_digest;
 if actor_id is null or allowed is null then raise exception 'INVALID_DRAFT' using errcode='22023'; end if;
 if request_key is not null then
  if payload is null or jsonb_typeof(payload) <> 'object' or
     not (payload ?& array['revision','fields']) or payload - 'revision' - 'fields' <> '{}'::jsonb or
     jsonb_typeof(payload->'revision') <> 'number' or (payload->>'revision') !~ '^[0-9]{1,9}$' or
     jsonb_typeof(payload->'fields') <> 'object' or octet_length(payload::text)>32768 or
     request_key !~ '^[A-Za-z0-9:._-]{1,200}$'
  then raise exception 'INVALID_DRAFT' using errcode='22023'; end if;
  if (payload->'fields')='{}'::jsonb or exists(
    select from jsonb_each(payload->'fields') e where not (allowed ? e.key)
    or jsonb_typeof(e.value)<>'string' or length(e.value#>>'{}')>1000
    or (e.value#>>'{}') !~ '[^[:space:]]'
  ) then raise exception 'INVALID_DRAFT' using errcode='22023'; end if;
  perform pg_advisory_xact_lock(hashtextextended(actor_id::text||screen_id,0));
 end if;
 select * into rec from purchase_api.admin_form_draft where owner_id=actor_id and screen=screen_id;
 if request_key is not null then
  if rec.last_key=request_key then
   if rec.fields <> payload->'fields' or rec.revision-1<>(payload->>'revision')::integer then
    raise exception 'STALE_DRAFT' using errcode='40001'; end if;
  elsif coalesce(rec.revision,0)<>(payload->>'revision')::integer then
   raise exception 'STALE_DRAFT' using errcode='40001';
  else
   insert into purchase_api.admin_form_draft as d(owner_id,screen,revision,fields,last_key)
   values(actor_id,screen_id,1,payload->'fields',request_key)
   on conflict(owner_id,screen) do update set revision=d.revision+1,fields=excluded.fields,
     last_key=excluded.last_key,changed_at=clock_timestamp() returning * into rec;
  end if;
 end if;
 return jsonb_build_object('revision',coalesce(rec.revision,0),'fields',coalesce(rec.fields,'{}'::jsonb),'changedAt',rec.changed_at);
end $$;
revoke execute on function purchase_api.admin_draft(text,jsonb,text,text) from public;
commit;
