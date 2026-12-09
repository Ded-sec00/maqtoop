# CI لاختبارات PostgreSQL وHTTP

**فحوص نسخة التسليم.** يُشغّل التحقق الكامل لنافذتي WPF وHTTP وPostgreSQL محليًا على Windows بحساب عادي. [أوامر التشغيل](../HANDOFF.md). فحوص Flutter تخص التطبيقات السابقة على Windows وتستمر كفحوص توافق.

يبني [فحص WPF على GitHub](../../.github/workflows/wpf.yml) الحل بإعداد Release ويشغّل اختبارات حالة Windows الأربعين. يعمل فحص HTTP وPostgreSQL المستضاف في مهمة Ubuntu. التشغيل المتكامل لواجهتي Windows مع قاعدة محلية موثق في دليل الاستلام.

يبني [فحص تغطية الواجهات](../../.github/workflows/native-interfaces.yml) التطبيقين من مجلدي `Maqtoop.Admin` و`Maqtoop.Merchant` ويشغّل التفاعلات والتقاط الشاشات ويحتفظ بتقاريره لهذه النسخة. تشغّل مهمة الهاتف التحليل والاختبارات للعميل والمندوب. لتجربة التسليم وتحقق الحفظ بعد إعادة تشغيل PostgreSQL، اتبع [أوامر القبول المحلي](../demo/ACCEPTANCE.md#إعادة-التحقق-من-مرشح-windows).

بعد المجموعة الأساسية لـPostgreSQL وHTTP، يشغّل [فحص الخادم](../../.github/workflows/tests.yml) ثلاث تجارب مستقلة للديمو على Ubuntu. تغطي التهيئة والترقية، وتسليم الكتالوج عبر HTTP، والشراء بمزود اختبار محلي. تجربة PITR الحالية تُنفّذ على Windows في بيئة معزولة وفق [خطة التحقق](BACKUP_AND_RECOVERY.md#8-برنامج-التحقق-والأدلة).


## فحوص تطبيق التاجر

أضيف `.github/workflows/merchant.yml` بمهمتين: `Merchant Flutter + HTTP` علىUbuntu24.04 مع البيئة المصطنعة الحقيقية، و`Merchant Windows build` لبناءRelease علىWindows2025. نسخةFlutter3.50.1 مثبتة بمعرفcommit رسمي، وتثبت الاعتماديات بملف القفل. لا نشر أو رفع حزم، ولا رفع بيانات الدخول أو سجلات البيئة الخاصة. تكامل واجهةWindows الأصلي يختبر محليًا؛ لا تدعي مهمة البناء أنها تشغله.

يفحص `scripts/ci/merchant-report.mjs` تقريرFlutter الآلي، ويرفض الفشل والتخطي وغياب الإكمال وتكرار المعرفات وأقل من61اختبارًا ظاهرًا بعد إضافة تحرير المسودات وحجب منتقي الصور؛ يشمل العدد اختباراتHTTP/PostgreSQL الحقيقية للقراءة والكتابة. اختبارات الحارس8/8 قبلت التقرير الحقيقي61/61 محليًا. تشغّل ملفاتFlutter متسلسلة بـ`--concurrency=1` لأن اختباراتlive تستخدم تحكمًا مشتركًا في الجلسات والفروع. نتيجةGitHub المستضافة لهذه الزيادة لم تختبر ضمن التنفيذ المحلي؛ مرجعهاPR وتشغيلActions بعد تفويض الرفع. تبقى نتائج26/26 السابقة أدلة مؤرخة للنسخة الأولى.

يرتبط بالمهمة08 في EXECUTION_PLAN.md وبمتطلب العزل R03 والتحقق الحقيقي في RULES.md. الملف [.github/workflows/tests.yml](../../.github/workflows/tests.yml) يشغّل فحصًا اسمه الثابت **PostgreSQL + HTTP** على Ubuntu24.04 وNode22 عند كل push وpull_request وmerge_group، دون مرشحات مسارات أو تجاوز طلبات المسودة. صلاحية الرمز contents:read فقط، ولا يحتاج أسرارًا أو قاعدة خارجية أو مزود دفع.

كشفت تجربة GitHub الأولى أن عامل Windows يعمل بصلاحيات إدارية ويرفض PostgreSQL بدء التشغيل بهذه الصلاحيات. لذلك اختير عامل Ubuntu بحساب runner العادي. تبقى المجموعة نفسها قابلة للتشغيل محليًا على Windows، دون تخفيف قيود PostgreSQL أو صلاحيات التطبيق.

يثبت الاعتماديات بأمر npm ci لكل من backend وdb/first_purchase، باستخدام ملفات القفل الحالية. إجراءات GitHub الرسمية مثبتة بمعرفات commit، والمهلة20 دقيقة. لا ينفذ CI نشرًا.

## شروط النجاح

1. تنجح اختبارات الحارس بأمر `node --test scripts/ci/run-tests.test.mjs`.
2. يشغّل `node scripts/ci/run-tests.mjs` المجموعة الحقيقية. يحذف التقرير التاريخي أولًا، ويرفض فشل العملية أو انتهاء المهلة أو تعذر تشغيلها حتى إذا ادعى تقريرها النجاح.
3. يكون report.passed=true بلا error، ويطابق عدد النتائج expectedCount مع حد أدنى77، وتنجح كل حالة مع اسم فريد ودليل غير فارغ.

صفر اختبارات، وفشل حالة واحدة، والتقرير المفقود أو غير الصحيح، والنتائج الناقصة كلها تفشل التشغيل. الحد الأدنى77 هو حجم المجموعة عند إضافة CI؛ أي خفض متعمد له يحتاج تعديلًا ومراجعة. الملفات المصطنعة في اختبارات الحارس تثبت سلوك القبول والرفض فقط؛ دليل PostgreSQL الحقيقي يأتي من المجموعة الكاملة.

يمكن تشغيل الأمرين نفسيهما محليًا بعد تثبيت الاعتماديات. تعديل التقرير التاريخي results.json نتيجة متوقعة عند تشغيل المجموعة؛ لا يعتمد CI نسخته المحفوظة في Git.

## قراءة النتائج

افتح Actions ثم PostgreSQL and HTTP tests. يعرض الفحص عدد الحالات في Summary، ويحفظ results.json في artifact اسمه test-results متبوعًا بمعرف التشغيل والمحاولة لمدة14 يومًا. يُحاول رفع التقرير حتى عند فشل الاختبارات، وقد لا يوجد تقرير إن فشل تثبيت الاعتماديات أو بدء المحرك؛ سجلات الخطوة هي الدليل في تلك الحالة.

## تحقق GitHub الفعلي — 27 نوفمبر 2026

نجح [تشغيل طلب المراجعة](https://github.com/Ded-sec00/maqtoop/actions/runs/46002213379) و[تشغيل الرفع](https://github.com/Ded-sec00/maqtoop/actions/runs/46002204141) على commit1bf1337. أثبت السجل15/15 لاختبارات الحارس و77/77 لمجموعة PostgreSQL16.16 وHTTP. نُزّل artifact15198422672 وفُحص تقريره: passed=true وexpectedCount=77 و77 نتيجة ناجحة. المراجعة المستقلة لتغييرات Ubuntu وحارس النتائج لم تجد مشكلة مؤكدة.

فشل [التشغيل الأول على Windows](https://github.com/Ded-sec00/maqtoop/actions/runs/46001657941) قبل الاختبارات. أكد التشخيص رفض PostgreSQL حساب runneradmin الإداري، وعالج نقل CI إلى Ubuntu السبب. بقي الفشل فشلًا رغم خروج العملية التابعة0 دون تقرير؛ رفض الحارس غياب التقرير. تثبت اختبارات الحارس كذلك خروجًا غير صفري في حالتي فشل العملية وصفر الاختبارات، دون الادعاء أنها بديل لتجربة PostgreSQL.

## تفعيل منع الدمج — ينفذه مسؤول المستودع

بعد مراجعة ودمج CI في الفرع المستهدف وظهور الفحص في تشغيل ناجح:

1. افتح المستودع ثم Settings → Rules → Rulesets → New ruleset → New branch ruleset.
2. سمّ القاعدة وفعّل Enforcement status = Active، وحدد Target branches = main. أضف فروع التكامل المستخدمة إذا أردت حمايتها أيضًا، بعد وصول workflow إليها.
3. فعّل Require a pull request before merging واجعل عدد الموافقات المطلوبة1 على الأقل، مع Dismiss stale pull request approvals when new commits are pushed.
4. فعّل Require status checks to pass، ثم Add checks واختر **PostgreSQL + HTTP** من GitHub Actions. فعّل Require branches to be up to date before merging.
5. لا تضف bypass للمستخدمين اليوميين، واحفظ القاعدة. راجع إعدادات الجهات المستثناة إن كانت هناك قاعدة تنظيمية قائمة.

الاختبار الأحمر يمنع الدمج فقط بعد تفعيل القاعدة؛ وجود workflow وحده لا يفرض المنع. الطلبات القديمة التي لا تحتوي workflow تحتاج تحديث فروعها لتشغيل الفحص، وإلا تبقى النتيجة المطلوبة منتظرة. لا يُدمج الطلب من المؤلف وحده وفق RULES.md. لم يغيّر هذا العمل حماية الفروع.

المراجع الرسمية: [إنشاء ruleset](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/creating-rulesets-for-a-repository)، [الفحوص المطلوبة](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/available-rules-for-rulesets)، [تشخيص الفحوص المطلوبة](https://docs.github.com/en/pull-requests/how-tos/merge-and-close-pull-requests/troubleshooting-required-status-checks).
