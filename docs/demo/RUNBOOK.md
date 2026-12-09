# دليل تشغيل ديمو مقطوب الخاص (Runbook)

هذا الدليل مخصص لمشغّل البيئة التجريبية الخاصة. لا تضع أي كلمات مرور أو مفاتيح أو ملفات `keystore` داخل مستودع Git العام.

## 1. تهيئة قاعدة PostgreSQL 16 فارغة وتطبيق الترحيلات

1. أنشئ قاعدة PostgreSQL 16 نظيفة ومستخدمًا مالكًا للترحيلات فقط (لا يُستخدم لتشغيل الخادم):
   ```sql
   CREATE USER maqtoop_owner WITH LOGIN PASSWORD '<OWNER_STRONG_PASSWORD>';
   CREATE DATABASE maqtoop_demo OWNER maqtoop_owner ENCODING 'UTF8' LC_COLLATE 'C' LC_CTYPE 'C' TEMPLATE template0;
   ```
2. أنشئ ملف إعداد خاص **خارج المستودع** (مثل `C:\maqtoop-private\demo-config.json`):
   ```json
   {
     "dbHost": "127.0.0.1",
     "dbPort": 5432,
     "database": "maqtoop_demo",
     "dbOwnerUser": "maqtoop_owner",
     "dbOwnerPassword": "<OWNER_STRONG_PASSWORD>",
     "listenHost": "127.0.0.1",
     "listenPort": 3000,
     "roles": {
       "mq_gateway": "<>=16-char-secret>",
       "mq_demo_admin": "<>=16-char-secret>",
       "mq_demo_merchant": "<>=16-char-secret>",
       "mq_demo_customer": "<>=16-char-secret>",
       "mq_demo_courier": "<>=16-char-secret>",
       "mq_service": "<>=16-char-secret>"
     },
     "webhookSecret": "<>=24-char-secret>",
     "providerBaseUrl": "https://sandbox-disabled.invalid"
   }
   ```
   - `backend/role-provision.mjs` ينشئ أو يحدّث الأدوار الأقل امتيازًا (`NOCREATEDB NOCREATEROLE NOINHERIT`) تلقائيًا عند الإقلاع.

## 2. إنشاء حساب المدير الأول وتشغيل الخادم

1. شغّل الخادم (يطبق الترحيلات `001`..`014` بصورة ذرية ويعمل بالمنفذ المحدد):
   ```powershell
   $env:MAQTOOP_DEMO_CONFIG = "C:\maqtoop-private\demo-config.json"
   node E:\maqtoop-demo\backend\demo-server.mjs
   ```
2. تحقّق من صحة الخدمة والقاعدة:
   - `GET http://127.0.0.1:3000/healthz` -> `200 {"status":"ok"}`
   - `GET http://127.0.0.1:3000/readyz` -> `200 {"ready":true}` (أو `503 DB_UNAVAILABLE` عند توقف القاعدة).
3. أنشئ حساب المدير الأول باستخدام `backend/provision-account.mjs` (تُمرر بيانات الاتصال من متغيرات البيئة الخاصة)، ثم افتح **تطبيق الإدارة Windows (`Maqtoop.Admin`)** وأنشئ التجار والفروع والموظفين والعملاء والمناديب من داخل التطبيق (الشاشات `A11`, `A46`).

## 3. تعريض عنوان HTTPS واحد آمن

في حزمتَي Windows، ضع `api-url.txt` بجوار الملف التنفيذي وفيه سطر عنوان HTTPS الفعلي. يقرأ التطبيق كذلك عنوانًا حفظه المستخدم من «إعداد الاتصال بالخادم» في ملف خاص بدوره داخل `%LOCALAPPDATA%\Maqtoop`. ترتيب الاختيار هو `MAQTOOP_API_URL` ثم إعداد المستخدم ثم الملف بجوار التطبيق. افتح إعداد الاتصال من شاشة الدخول واختبر جاهزية الخادم. يحفظ التطبيق العنوان فقط، ويتحقق منه بنفس قواعد عميل API.

تطبيقات الهاتف وWPF ترفض الاتصال غير المشفر عبر الشبكات الخارجية (`INSECURE_ORIGIN`). ضع Reverse Proxy مثل Caddy أو Nginx أمام `127.0.0.1:3000` بشهادة TLS صالحة:

```caddyfile
demo.example.com {
    reverse_proxy 127.0.0.1:3000
}
```

## 4. النسخ الاحتياطي والاستعادة لنقطة زمنية (PITR)

1. فعّل في `postgresql.conf` على الخادم:
   - `wal_level = replica`
   - `archive_mode = on`
   - `archive_command` ينسخ مقاطع WAL إلى مخزن مستقل غير قابل للحذف من حساب التطبيق.
2. استخدم `backend/backup.mjs` (`createEncryptedPhysicalBackup`) لأخذ نسخة فيزيائية مشفرة بـ `AES-256-GCM` مع مفتاح من 32 بايت محفوظ خارج الخادم.
3. تحقق دوريًا باستخدام `backend/restore-verify.mjs` (`restoreEncryptedPitr`) على منفذ معزول (`archive_mode = off`، وإيقاف أي مرسل webhook)، ولا تعِد توجيه المرور الإنتاجي قبل مطابقة الأرصدة (`sum(signed_amount) = 0`) وبصمات المرفقات.

## 5. التراجع وإنهاء الديمو وإلغاء الوصول

- **إيقاف النشر أو سحب الوصول فورًا:** من تطبيق الإدارة شاشة `A46` عطّل الحساب أو اسحب تفويض الفرع (`revoke`)؛ تنهار جلسة الحساب فورًا في الطلب التالي (`401/403`).
- **إنهاء الديمو بالكامل:**
  1. أوقف الـReverse Proxy ثم أوقف `node backend/demo-server.mjs`.
  2. أوقف صلاحيات أو احذف سجلات `purchase_api.http_session` وأدر كلمات مرور أدوار PostgreSQL الستة.
  3. أتلف نسخة التجربة وبيانات المستخدمين التجريبيين بعد حفظ الأدلة المنقّحة فقط، وأبقِ ملفات التوقيع الخاصة مفصولة.
