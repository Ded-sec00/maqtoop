# استلام مشروع مقطوب

**نتيجة القبول المحلي.** نجح 89/89 للخادم وPostgreSQL، و15/15 لحارس نتيجة المجموعة. اجتاز تطبيقَا Windows القبول مجددًا بنتيجة 68/68 بإعداد Release، ومنها 26 تجربة HTTP واختبارا نافذتين أصليتين، ونجح إغلاق بيئتي الاختبار. [نتيجة الخادم](../db/first_purchase/results.json) و[دليل تحقق الواجهات](verification/WPF_DESKTOP.md).

آخر تحديث في 3 ديسمبر 2026. عند العمل من طلب المراجعة استخدم فرعه `codex/wpf-desktop`. بعد دمجه ابدأ من `main`. عنوان المستودع [Ded-sec00/maqtoop](https://github.com/Ded-sec00/maqtoop).

## ابدأ هنا

| أين تشتغل؟ | نقطة الدخول |
|---|---|
| Windows للتاجر والإدارة | [مشروع WPF و.NET 10](../apps/desktop/README.md). افتح المجلد الجذري في VS Code أو الحل في Visual Studio. |
| جوال التاجر | [تطبيق Flutter](../apps/merchant/README.md). مجلد Flutter الخاص بالإدارة مرجع لتسليم Windows السابق. |
| الخادم والبيانات | [خادم HTTP](../backend/README.md)، [تجربة PostgreSQL](../db/first_purchase/README.md)، [عقد الضمان الداخلي](design/WARRANTY_INTERNAL_API.md). |
| قرارات المنتج | [سعر البيع](decisions/CATALOG_POLICY_2026-11-29.md)، [الضمان وإقفال 7291](decisions/CATALOG_POLICY_2026-12-01.md)، [الشراء والحجز والاسترداد](decisions/TASK01_2026-11-25.md). |
| طريقة العمل | [قواعد الفريق](../RULES.md)، [دليل المشروع](../PROJECT_GUIDE.md)، [الخطة الأصلية](../EXECUTION_PLAN.md)، [فحوص الدمج](operations/CI.md). |

## تشغيل أول تجربة على Windows

لاستلام الشغل قبل الدمج، نفّذ أوامر الاستنساخ التالية. إذا عندك نسخة محلية، اجلب آخر التغييرات وافتح فرع التسليم فيها.

```powershell
git clone --branch codex/wpf-desktop https://github.com/Ded-sec00/maqtoop.git
cd maqtoop
code .
```

من جذر المشروع في PowerShell، بحساب Windows عادي، مع Git وNode.js 22 أو إصدار متوافق. ينزّل npm الاعتماديات المثبتة بملفات القفل. يجهّز سكربت SDK نسخة .NET المطلوبة داخل المشروع.

```powershell
npm ci --prefix backend
npm ci --prefix db/first_purchase
./scripts/dev/install-desktop-sdk.ps1
./scripts/dev/verify-desktop.ps1
```

للتجربة باليد، شغّل الأمر التالي واترك النافذة مفتوحة. يشغّل PostgreSQL وAPI محليين ببيانات مصطنعة. بعد ظهور `READY` انسخ مسار ملف التشغيل الذي يعرضه.

```powershell
node scripts/dev/admin-sandbox.mjs
```

في نافذة PowerShell ثانية من جذر المستودع، اقرأ ملف التشغيل الخاص بك. يعرض الأمر بيانات الحساب التجريبي المختار على جهازك فقط. اختر أحد التطبيقين، واستخدم نفس مسار الملف في نافذة ثالثة إذا أردت تجربة الدورين معًا.

```powershell
$fixture = Get-Content -LiteralPath (Read-Host 'أدخل مسار ملف التشغيل بعد READY') -Raw | ConvertFrom-Json
$fixture.merchant | Select-Object loginName,password
./scripts/dev/start-desktop.ps1 -App merchant -ApiUrl $fixture.apiUrl
# لتشغيل الإدارة من نافذة أخرى بعد تعريف $fixture بنفس الطريقة
$fixture.admin | Select-Object loginName,password
./scripts/dev/start-desktop.ps1 -App admin -ApiUrl $fixture.apiUrl
```

افتح فرعًا مخوّلًا في تطبيق التاجر، أنشئ مسودة جوال، أدخل شروط الضمان وأرسلها للمراجعة. في تطبيق الإدارة افتح نفس المسودة، وراجع الخيار وسعر العميل ومرجع الاتفاق قبل تأكيده. افحص أن المسودة ما زالت بانتظار المراجعة وأن اعتماد الخيار مسجل بعد إعادة فتحها. أوقف بيئة التجربة بـ Ctrl+C في نافذة الخادم. يبقى ملف التشغيل وكلمات المرور محليًا.

## التحقق قبل متابعة التطوير

```powershell
node --test scripts/ci/run-tests.test.mjs
node scripts/ci/run-tests.mjs
./scripts/dev/verify-desktop.ps1
```

تغطي مجموعة الخادم HTTP وPostgreSQL مع جلسات وأدوار فعلية في قاعدة مؤقتة. يختبر مشغّل Windows البناء والتطبيقين وقاعدة تجريبية، ويصدر تقريرًا خاصًا. [تقرير نقل WPF](verification/WPF_DESKTOP.md) يحفظ أدلة مرحلة النقل. تعرض صفحة طلب المراجعة الفحوص المستضافة لكل نسخة.

## المهمة التالية

طبقة مطابقة خيار الضمان بالمورد موجودة الآن في PostgreSQL التجريبي. المهمة التالية تسجيل التزام مورد بصنف وخيار معتمد من تطبيق الإدارة عبر API، مع معاينة الاتفاق قبل التأكيد وفحص الصلاحية والنسخة عند الحفظ. بعدها يستخدم مسار عرض السعر اختيار العميل ويحفظ نسخة شروطه. [حدود المطابقة والاختبار](design/WARRANTY_INTERNAL_API.md) و[مثال المفاضلة وبطاقة كل قطعة](design/WARRANTY_PRODUCT_REVIEW_2026-12-01.md).

ابدأ من [ترحيلة المطابقة](../db/first_purchase/catalog_warranty_matching.sql) و[مسارات الكتالوج في الخادم](../backend/catalog.mjs) و[لوحة اعتماد الضمان](../apps/desktop/Maqtoop.Admin/AdminViewModel.Warranty.cs). معيار قبول المهمة هو تسجيل الالتزام مرة واحدة عند تكرار الطلب، ورفض غير الإدارة أو الجلسة الملغاة أو النسخة المتغيرة، وإعادة تشغيل فحص أهلية المورد على PostgreSQL مع بقاء الكتالوج مقفلًا. استخدم اتفاقًا مصطنعًا في الاختبارات.

بعد ذلك يأتي حفظ الشروط لكل قطعة في تفاصيل مشتريات العميل على Android وiOS، ثم فتح المطالبة ومتابعتها. معالجة 7291 مسار مالي مستقل، يبقى فيه الفرق على حساب العميل إلى الإقفال المعتمد ضمن السقف. تستمر بوابة منع نشر المسودات والبيع منها حتى اختبار المسار وقبول تفعيله. تستخدم بيانات الضمان والسعر من الاتفاق الخاص بالعرض الفعلي عند تجهيزه.

## أوامر بدء مهمة التزام المورد

الفريق يراجع [طلب #14](https://github.com/Ded-sec00/maqtoop/pull/14) على `codex/wpf-desktop`. ينفّذ المطوّر مهمة ربط التزام المورد بخيار الضمان المعتمد على فرع مستقل. يحتاج حسابه صلاحية الكتابة في المستودع حتى يرفع فرع المهمة إليه.

### افتح فرع المهمة

إذا هذه أول نسخة على جهازك، شغّل من المجلد الذي تريد حفظ المشروع فيه:

```powershell
git clone https://github.com/Ded-sec00/maqtoop.git
cd maqtoop
```

من مجلد المشروع في PowerShell، افحص `git status --short --branch`. إذا عندك تعديلات محلية، احفظ شغلك قبل تبديل الفرع. طالما #14 مفتوح، نفّذ:

```powershell
git fetch origin
git switch --no-track -c codex/supplier-warranty-commitment origin/codex/wpf-desktop
code .
```

إذا كان #14 مدموجًا عند **إنشاء** فرع المهمة، استخدم `origin/main` بدل `origin/codex/wpf-desktop`. إذا سبق أن أنشأت فرع المهمة محليًا، افتحه بـ `git switch codex/supplier-warranty-commitment`. يمكن فتح المجلد من داخل VS Code إذا كان أمر `code` غير متاح.

### جهّز بيئة Windows وابدأ التطوير

شغّل من جذر المشروع بحساب Windows عادي:

```powershell
npm ci --prefix backend
npm ci --prefix db/first_purchase
./scripts/dev/install-desktop-sdk.ps1
./scripts/dev/verify-desktop.ps1
```

للتجربة التفاعلية، اتبع [تشغيل أول تجربة على Windows](#تشغيل-أول-تجربة-على-windows) لبدء PostgreSQL والخادم وفتح تطبيق الإدارة بالحساب التجريبي. ابدأ التنفيذ من [المهمة التالية](#المهمة-التالية) وملفاتها. استخدم مرجع اتفاق مصطنعًا واترك النشر والبيع مقفلين أثناء التطوير.

### اختبر وارفع فرعك

```powershell
node --test scripts/ci/run-tests.test.mjs
node scripts/ci/run-tests.mjs
./scripts/dev/verify-desktop.ps1
git diff --check
git status --short
```

أضف ملفات المهمة المقصودة بالاسم باستخدام `git add --` متبوعًا بمساراتها. راجع محتوى الـcommit قبل تثبيته. اترك ملفات التشغيل والحسابات التجريبية خارج Git.

```powershell
git diff --cached --check
git diff --cached --stat
git commit -m "Add admin supplier warranty commitment"
git push -u origin codex/supplier-warranty-commitment
```

افتح طلب مراجعة من فرع المهمة. إذا #14 مفتوح، اختر `codex/wpf-desktop` فرعًا أساسيًا حتى يظهر فرق المهمة وحده. بعد دمج #14 حدّث فرع المهمة مع `main`، ثم غيّر وجهة طلب المراجعة إلى `main` وتحقق في **Files changed** من أن الفرق يحتوي تغييرات المهمة فقط.

## فهرس ملفات المشروع

ترجع سجلات الاختبارات والخطط إلى تاريخ كل ملف. عند اختلاف وصف قديم مع قرار أحدث، يُرجع إلى سجل القرار.

### مراجع الفريق والمنصات

- [Agent entry point — مقطوب](../AGENTS.md)
- [Maqtoop project entry point](../CLAUDE.md)
- [خطة تنفيذ مقطوب المتكاملة وفق SDLC](../EXECUTION_PLAN.md)
- [نقطة دخول وكيل Antigravity / Gemini — مقطوب](../GEMINI.md)
- [لغة المجال في مقطوب](../GLOSSARY.md)
- [مقطوب — دليل المشروع والعمل للوكلاء والفريق](../PROJECT_GUIDE.md)
- [مقطوب | Maqtoop](../README.md)
- [قواعد العمل لوكلاء مقطوب](../RULES.md)
- [تطبيق مقطوب للإدارة — Windows](../apps/admin/README.md)
- [مقطوب — إدارة Windows باستخدام WPF](../apps/desktop/Maqtoop.Admin/README.md)
- [تطبيقات Windows — WPF](../apps/desktop/README.md)
- [تطبيق مقطوب للتاجر — أول مسار قراءة](../apps/merchant/README.md)
- [Launch Screen Assets](../apps/merchant/ios/Runner/Assets.xcassets/LaunchImage.imageset/README.md)
- [أول مسار شراء عبر HTTP](../backend/README.md)
- [تشغيل اختبارات أول مسار شراء](../db/first_purchase/README.md)

### قرارات المنتج

- [رد سعر البيع ومراجعة الضمان وحساب7291](decisions/CATALOG_POLICY_2026-11-29.md)
- [توجيه الشركة النهائي: الضمان وحساب 7291](decisions/CATALOG_POLICY_2026-12-01.md)
- [حزمة قرارات التنفيذ والاعتماد — مقطوب (المهمة 01 وBK01)](decisions/IMPLEMENTATION_DECISIONS.md)
- [محضر المهمة 01 — 25 نوفمبر 2026](decisions/TASK01_2026-11-25.md)
- [تصحيح تقنية سطح المكتب — WPF](decisions/WINDOWS_WPF_2026-12-01.md)

### التصميم وعقود الواجهات

- [الحسابات وتسجيل الدخول — 26 نوفمبر 2026](design/ACCOUNTS_API.md)
- [عقد قائمة مراجعة الإدارة الموسعة](design/ADMIN_REVIEW_LIST_API.md)
- [واجهة الإدارة للمراجعة الداخلية](design/ADMIN_WINDOWS_UI.md)
- [عقد إدارة صلاحيات الفروع](design/BRANCH_PERMISSIONS_API.md)
- [عقد الكتالوج — المرحلة A](design/CATALOG_API.md)
- [تصميم أول إضافة جوال واعتماده في الكتالوج](design/CATALOG_FIRST_HANDSET.md)
- [عقد سجل نسخ المسودة والمقارنة](design/CATALOG_HISTORY_API.md)
- [مصادر خيارات الفروع والتجار — المرحلة A](design/CATALOG_OPTIONS_API.md)
- [تصميم قاعدة بيانات أول شراء في مقطوب](design/FIRST_PURCHASE.md)
- [عقد API لأول مسار شراء](design/FIRST_PURCHASE_API.md)
- [خيارات الضمان في المراجعة الداخلية](design/WARRANTY_INTERNAL_API.md)
- [نموذج مراجعة المنتج وخيار الضمان وبطاقة القطعة](design/WARRANTY_PRODUCT_REVIEW_2026-12-01.md)
- [WPF desktop implementation seams](design/WPF_CLIENT_CONTRACT.md)

### التشغيل والتعليمات

- [برومبتات تشغيل ومراجعة مقطوب](agents/ANTIGRAVITY_PROMPTS.md)
- [خطة النسخ الاحتياطي والاستعادة لمقطوب](operations/BACKUP_AND_RECOVERY.md)
- [CI لاختبارات PostgreSQL وHTTP](operations/CI.md)

### خطط المهام المؤرخة

- [خطة إدارة صلاحيات الفروع](superpowers/plans/2026-11-27-branch-permissions.md)
- [خطة تنفيذ أول مسار للكتالوج](superpowers/plans/2026-11-27-catalog-first-handset.md)
- [PostgreSQL CI Implementation Plan](superpowers/plans/2026-11-27-ci.md)
- [تنفيذ قائمة مراجعة الإدارة](superpowers/plans/2026-11-28-admin-review-list.md)
- [تنفيذ فروع التاجر ومصادر مرشحات الإدارة](superpowers/plans/2026-11-28-catalog-options.md)
- [تنفيذ سجل نسخ المسودة والمقارنة](superpowers/plans/2026-11-28-catalog-revision-history.md)
- [تنفيذ قائمة مسودات التاجر](superpowers/plans/2026-11-28-merchant-draft-list.md)
- [تطبيق التاجر — أول مسار قراءة Windows](superpowers/plans/2026-11-28-merchant-windows-read.md)
- [Admin Windows internal review implementation plan](superpowers/plans/2026-11-29-admin-windows-review.md)
- [Merchant draft editing on Windows — Implementation Plan](superpowers/plans/2026-11-29-merchant-draft-editor.md)
- [Windows WPF migration implementation plan](superpowers/plans/2026-12-01-wpf-desktop.md)

### سجلات الاختبارات المؤرخة

- [تحقق الحسابات عبر HTTP — تحديث 27 نوفمبر 2026](verification/ACCOUNTS_HTTP.md)
- [تحقق قائمة مراجعة الإدارة](verification/ADMIN_REVIEW_LIST_HTTP.md)
- [قبول تطبيق الإدارة على Windows — المراجعة الداخلية](verification/ADMIN_WINDOWS_REVIEW.md)
- [تقرير جاهزية بيئة العمل وقواعد الوكلاء لمشروع مقطوب](verification/ANTIGRAVITY_READINESS.md)
- [تحقق إدارة صلاحيات الفروع](verification/BRANCH_PERMISSIONS_HTTP.md)
- [سجل تنفيذ المرحلة A — 27 نوفمبر 2026](verification/CATALOG_A_LEDGER.md)
- [تحقق سجل نسخ المسودة والمقارنة](verification/CATALOG_HISTORY_HTTP.md)
- [تحقق المرحلة A للكتالوج عبر HTTP وPostgreSQL](verification/CATALOG_HTTP.md)
- [تحقق مصادر خيارات الفروع والتجار](verification/CATALOG_OPTIONS_HTTP.md)
- [نتائج تشغيل مجموعة الاختبارات — 27 نوفمبر 2026](verification/COMPLETE_TEST_RUN_2026-11-27.md)
- [خطة تهيئة بيئة التطوير والتحقق الهندسي — مقطوب](verification/ENVIRONMENT_SETUP_PLAN.md)
- [مراجعة نموذج أول شراء — إصلاح نتائج 26 نوفمبر 2026](verification/FIRST_PURCHASE_REVIEW.md)
- [تحقق HTTP لأول شراء — 26 نوفمبر 2026](verification/HTTP_PURCHASE.md)
- [تحقق قائمة مسودات التاجر](verification/MERCHANT_DRAFT_LIST_HTTP.md)
- [تطبيق التاجر — تحرير المسودات والصور والمراجعة الداخلية](verification/MERCHANT_WINDOWS_EDITOR.md)
- [تطبيق التاجر — قبول أول مسار قراءة على Windows](verification/MERCHANT_WINDOWS_READ.md)
- [تحقق نقل Windows إلى WPF — 1 ديسمبر 2026](verification/WPF_DESKTOP.md)
