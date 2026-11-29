# Admin Windows internal review implementation plan

> **For agentic workers:** Use superpowers:subagent-driven-development for independent components and independent final review.

**Goal:** تطبيق Windows للإدارة يراجع مسودات الجوالات عبر API القائم دون نشر أو بيع.
**Architecture:** Flutter Windows مستقل في apps/admin، عميل HTTP محدود + controller بحالة جلسة مؤقتة وطلبات مرتبطة بجيل الجلسة/الشاشة، واجهة RTL بهوية الشركة. لا ترحيلة أو تعديل قواعد المنتج.
**Tech Stack:** Flutter 3.50.1، dart:io، API الحالي، PostgreSQL16.16 مع sandbox معزول للاختبار.
**Spec:** طلب المستخدم الحالي، R01/R02/R03، docs/design/CATALOG_API.md وADMIN_REVIEW_LIST_API.md وCATALOG_HISTORY_API.md وCATALOG_OPTIONS_API.md؛ تصميم A01/A02/A03 المحلي الخاص في ../Maqtoop-private/company-ui/2026-11-28/CATALOG_INTERNAL_UI_DESIGN.md.

## Global constraints
- Windows فقط؛ لا واجهة ويب. لا نسخ مرفقات/خطوط/بيانات الشركة إلى Git.
- لا approve؛ يبقى CATALOG_POLICY_NOT_CONFIGURED، لا SKU/stock/ledger/offer جديد.
- decision=request_changes/reject مع سبب 1–2000 ومعاينة وتأكيد وexpectedVersion/expectedRevision.
- جلسة في الذاكرة فقط؛ expiry/401/403 يمسح البيانات والصور، والتعليق يحجب البيانات ثم يعيد التحقق.
- محاولة غامضة تجمد القرار وتعيد نفس المفتاح والجسم؛ 409 يحتاج إعادة تحميل ومعاينة جديدة، دون إعادة تطبيق تلقائية.
- تفويض التنفيذ الأول كان محليًا؛ التفويض الأحدث يسمح commit/push/PR ومتابعةCI فقط. يبقى الدمج والنشر منفصلين، ويحفظ توثيق السياسات المحلي السابق خارج التسليم.

## Review focus
1. رد قديم بعد logout/login أو تغيير مرشح/مسودة لا يعيد بيانات خاصة.
2. تبديل التاجر يمسح الفرع والمؤشر؛ خيارات التجار والفروع قابلة للبحث والتحميل اللاحق.
3. صور النسخ القديمة والفروق محمية، بأحجام محدودة وbytes ثابتة غير قابلة للتعديل.
4. فقد رد القرار قبل/بعد التثبيت وتنافس مراجعين لا يكرران review/audit.
5. انتهاء/إلغاء جلسة أثناء انتظار قفل يرفض القرار دون أثر مالي أو مخزون.

## Tasks and ownership
- [x] Task1 client/controller: apps/admin/lib/src/{api,models,controller}.dart + tests. اختبارات RED ثم GREEN للتحقق من العقد والدور والجلسة والتكرار والتعارض والردود المتأخرة.
- [x] Task2 UI/root: apps/admin/lib/{main,src/app}.dart + widget tests. دخول، قائمة مع بحث/تاجر/فرع/حالة وصفحات، تفاصيل/صور، نسخ ومقارنة، نافذة سبب ومعاينة وتأكيد. اختبار الحجب وانتهاء الجلسة وتعطيل القرار المعلق، ثم تشغيل Windows.
- [x] Task3 runtime/tests: scripts/dev/admin-sandbox.mjs + apps/admin/test/live_api_test.dart + integration_test/admin_windows_test.dart. HTTP/PostgreSQL حقيقيان: قرارات وتنافس وتكرار وقطع الرد قبل/بعد التنفيذ وقفل ثم إلغاء الجلسة؛ عد الآثار وفحص المال والمخزون والنشر.
- [x] Task4 verification: analyze + جميع الاختبارات دون skips/zero + Windows integration/build + فحص بصري + مراجعة مستقلة وتصحيح نتائجها. توثيق الأوامر والنتائج والحدود وتحديث الدليل.

## Execution ledger
- Ruling: استخدام التطبيق والتصميم الداخلي الموصوفين والمطلوب تنفيذهما مباشرة؛ لا إعادة سؤال المستخدم عن منصة أو سياسات حُسمت. الهوية البصرية #E60022/#171A20/#F6F6F8 وخط النظام مؤقتًا حتى ترخيص الخط الأصلي.
- Ruling: إبقاء مصدر الواجهات الخاص خارج Git؛ استُخرج شعار الشركة PNG وحده إلى أصل التطبيق وفق طلب الحفاظ على الشعار، دون تعديل الرسم أو نسخ HTML أو PDF أو الخط المضمّن.
- Review fixes: اختبارات RED/GREEN لتعليق النافذة أثناء login وresume، ورد قرار قديم بعد تسجيل دخول حساب آخر؛ يرفض الجيل القديم قبل أي تغيير لحالة الجلسة الجديدة. تبديل التاجر يمسح تفاصيله فورًا، والبحث في خيارات المرشحات يحافظ على تسمية الاختيار النشط؛ تميز المقارنة الغياب عن null.
- Verified: التحليل نظيف، 41/41 دون تخطي على قاعدة جديدة، منها11 حالة HTTP/PostgreSQL فعلية. Windows الأصلي1/1 في8ثوانٍ بعد البناء؛ أعاد المراجع المستقل فحص التصحيحات دونP1/P2 متبقية. قبولRelease والفحص البصري يوثقان في تقرير التسليم بعد اكتمالهما.

- Visual acceptance: عُوينت تسع شاشات من تشغيل Windows حقيقي؛ صحح سياق التاجر وتنسيق التاريخ وثبات لون الرأس. بعد التصحيح تحليل نظيف، واجهة7/7، ومعاينةWindows1/1، ودون تغيير قرارات الكتالوج أو المال أو المخزون. التقرير ADMIN_WINDOWS_REVIEW.md يوثق الأدلة وحدودها؛ لاcommit/push.

- Handoff authorization: طلب المستخدم تثبيت تطبيق الإدارة وتحسينات الواجهات والشعار والاختبارات فيcommit ورفعه فيPR مع متابعةCI. يحل هذا محل حدود الرفع المحلية السابقة؛ لا دمج أو نشر.
