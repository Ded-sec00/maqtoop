# تسليم مقطوب | Windows 0.3.3.57

المصدر 3c21d6a مبني على 428bc84. فرع العمل codex/windows-correction-033. لا تنشر للعميل قبل مراجعة المالك.

## البدء
```powershell
git clone --branch codex/windows-correction-033 --single-branch https://github.com/Ded-sec00/maqtoop.git
Set-Location maqtoop
git status -sb
```

[مرفقات التطوير](https://github.com/Ded-sec00/maqtoop/releases/tag/windows-handoff-033-57) · [البصمات المتوقعة](WINDOWS-SHA256.txt). تأكد من توفر كل ملف ومطابقة Get-FileHash بعد التنزيل. لا تعتبر وجود الصفحة نجاحاً للرفع.

- المثبت Maqtoop-Local-Suite-x64.exe غير موقّع. استخدم حساب Windows اختباريًا ومجلدًا جديدًا. شغّل مركز الاتصال، أنشئ المدير الأول ثم الإدارة والتاجر. لا تستخدم بيانات عملاء حقيقية.
- فك كل أرشيف في مجلد أب واحد دون إضافة مجلد آخر باسمه. Admin يحوي 305 صور و10 إضافية بأسمائها الأصلية. Merchant يحوي 137. Design يجمع صور مراحل التصميم السابقة. احتفظ بالصور المتشابهة حتى مقارنة محتواها.
- افتح QA58/compare316.html بجانب مجلد Admin. راجع QA58/review.html وchecklist.csv وverification.json. سجّل الفروق في نسخة من cases316.csv. Review أرشيف أقدم من QA49 ومعه A11 من QA54. ملف التصميم الأصلي الخاص والبيانات الشخصية وقواعد البيانات ومفاتيح الوصول خارج المستودع.

## إعادة البناء على Windows x64
ثبّت SDK .NET 10.0.404 وNode 24 x64 (اختُبر 24.18.0) وInno Setup 6. استخدم مسار Node الرسمي المفكوك مع الرخصة. تحقق من PostgreSQL 16.16 بعد التجهيز.
```powershell
npm ci --prefix backend
npm ci --prefix db/first_purchase
dotnet build apps/desktop/Maqtoop.Desktop.slnx -c Release
./scripts/dev/verify-desktop.ps1
./scripts/release/stage-demo-runtime.ps1 -NodeDirectory 'D:\tools\node-v24.18.0-win-x64'
./scripts/release/build-demo-installers.ps1 -LocalSuite -Version 0.3.3.57
```
استبدل المسارات بأماكنك. بعد التثبيت استخدم مجلد نتائج جديدًا وأبق سطح المكتب مفتوحًا ولا تشغّل فحص واجهة آخر بالتوازي.
```powershell
node scripts/release/verify-local-demo.mjs 'D:\Suite\Admin\runtime' 'D:\QA\run01' --installed-suite --posting-ui --host-cycle --restore-check
```
لاختبار الترقية أضف --upgrade-from بمسار runtime القديم ذي 27 ترحيلًا على نسخة معزولة.

## نقطة المتابعة
نجح QA58 على التثبيت من بيانات فارغة مع ترقية 27 إلى 29 واستعادة وتشغيل المضيف. تحقق من بيانات الاتصال وصور المنتج وترتيبها والمخزون والدفعات والصندوق والقيود ورفض التكرار والوصول غير المصرح. اختُبرت 11 عملية ترحيل من الواجهة. راجع التنفيذ في scripts/release/verify-local-demo.mjs وHandoverCycleTests.cs.
ابدأ بإعادة اختبار تعليق الجلسة بعد تصغير النافذة وإعادة المحاولة في A86. ثم أعد يدويًا إنشاء التاجر في A11 وإسناد الفرع والدخول كتاجر واختيار صورتين مختلفتين في M37 وتغيير الرئيسية ثم الاعتماد في A08/A09 والطلب والبيع وطباعة الفاتورة وإعادة التشغيل والتحقق من استمرار الصور والأرصدة. افحص الإلغاء وفشل الاتصال وتكرار التأكيد.

- [ملاحظات العميل](WINDOWS-CLIENT-FINDINGS.md) و[سجل التنفيذ](WINDOWS-CORRECTION-PROGRESS.md) و[خطة التحقق](WINDOWS-VERIFICATION-PLAN.md).
- [حالة النماذج](WINDOWS-ADMIN-FUNCTIONS.md). حفظ المسودة لا يثبت الترحيل. أبقِ التنفيذ المالي للطلب الداخلي A05 مقفلاً حتى اعتماد السياسة.
- 316 حالة منها 297 بمرجع و19 بلا صورة. 9 لقطات خاصة و76 عامة و79 لانقطاع قراءة عام من QA55 و152 تحتاج تشغيل وتصوير. لم تعتمد المطابقة البصرية. راجع التكبير 100–200% والطباعة الفعلية وإعادة تشغيل Windows وحسابًا نظيفًا ثم [مراجعة المالك](WINDOWS-HUMAN-REVIEW.md).

## تنزيل المرفقات عند تعثر صفحة الإصدار
المسار المعتمد للأجزاء هو [فرع المرفقات](https://github.com/Ded-sec00/maqtoop/tree/assets/windows-033-57). من مجلد خارج نسخة المصدر شغّل
```powershell
git clone --single-branch --branch assets/windows-033-57 https://github.com/Ded-sec00/maqtoop.git MaqtoopAssets
Set-Location MaqtoopAssets
./Restore.ps1
```
عند ظهور Pending انتظر اكتمال الرفع ثم شغّل git pull --ff-only وأعد تشغيل Restore.ps1. لا يكتمل التسليم حتى ظهور COMPLETE.txt والتحقق من بصمات الملفات الستة. لا تدمج فرع المرفقات بالمصدر.
