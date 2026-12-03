# Windows WPF migration implementation plan

> **For agentic workers:** Use superpowers:subagent-driven-development for independent app tasks, with independent final review.

**Goal:** نقل كامل وظائف التاجر والإدارة الحالية على Windows إلى WPF دون تغيير عقود الخادم أو فتح النشر والبيع.
**Architecture:** apps/desktop solution: Core لعميلHTTP وDTO والجلسة، UI للهوية المشتركة، Merchant وAdmin لتطبيقَيWPF، وTests لقبول C# وHTTP/PostgreSQL. Flutter للجوال فقط بعد الانتقال.
**Tech Stack:** C#/XAML وWPF/.NET10 LTS، BCL HttpClient/System.Text.Json، اختبارات تشغيل حقيقية علىWindows وقواعد مصطنعة.
**Spec:** docs/decisions/WINDOWS_WPF_2026-12-01.md، طلب المستخدم الأحدث، R02/R03، عقود CATALOG_API وCATALOG_HISTORY_API وCATALOG_OPTIONS_API وADMIN_REVIEW_LIST_API وACCOUNTS_API، ومسارات التطبيقين فيPR12/13.

## Global constraints
- جميع واجهات Windows هنا WPF، دون WebView أو استضافة Flutter داخلWPF؛ لا تطبيق ويب.
- لا تعديل backend أوSQL أو سياسة ضمان/7291؛ يبقى approve مرفوضًا وقائمة العميل خالية.
- أصل الشعار الشفاف والألوان الحالية؛ النص العربيRTL، الأرقام والمعرفات بالنص دونfloat.
- جلسة فيRAM فقط، صلاحياتالخادم إلزامية؛ الجيل القديم لا يعيد بيانات أو يمسح محاولة جلسةجديدة.
- النية الغامضة ثابتة المفتاح والجسم؛409 يعرض تعارضًا ويتطلب إعادة تحميل؛ لا إعادة قرار تلقائية على نسخةأحدث.
- لاcommit/push/merge أو نشر ضمن هذاالطلب؛ المستندات المحلية السابقة محفوظة.

## Review focus
- إعادة التركيز أثناء تحقق مؤجل أو دخول مؤجل لا تكشف بيانات؛ إلغاءالجلسة يمسح الصور والنموذج.
- نافذة اختيار الصور مملوكة وتحجب البيانات، ثم تتحققمنالصلاحية قبل قبول bytes.
- رد ضائع قبل/بعدCOMMIT وتنافسجهازين يثبتان أثرًاواحدًا لا مجرد تعطيل زر.
- صفحات وخياراتمرشحات وردودمتأخرة لا تخلط أدوارًا أوفروعًا أوصفحات.
- قبولWPF مستقل: بناء وتشغيل نافذتَيWPF فعليتين، وفحوصHTTP/PostgreSQL وCI ترفض الصفر والفشل.

## Tasks
- [x] Foundation/root: إعدادSDK10.0.404 متحققSHA512، CoreHTTP/DTO/SessionGuard وUITheme، solution وأوامرتشغيل؛ Release0warnings/errors.
- [x] Admin/agent: نقل كل مساراتالمراجعة إلىWPF وViewModel واختباراتحالة بمايطابقAPI الحالي؛ قبول.NET10 الفعلي مكتمل.
- [x] Merchant/agent: نقل الدخولوالفروعوالمسوداتوتحريرهاوالصوروالإرسالوالسحب إلىWPF واختباراتها؛ قبول.NET10 الفعلي مكتمل.
- [x] Integration/root: قبول55/55 على.NET10Release معHTTP/PostgreSQL مصطنع حقيقي، نافذتاWPF ومعاينةبصرية، وتشغيلملفيRelease2/2؛ مجموعةالخادم87/87.
- [ ] Transition/root: تصحيحالوثائقوCI لتحديدWPFلـWindows وFlutterللجوال، وتعطيل تسليمFlutterلـWindows معحفظالمراجع؛ مراجعةمستقلةوتوثيقالنتائج.

## Execution ledger
- Latest actual verification: SDK10.0.404 SHA512 verified, runtime10.0.15; Release build5projects0warnings/errors;55/55 on .NET10 (28state/25realHTTPPostgreSQL/2WPF),87/87 backend,17/17 desktop report guard +15/15 backend guard. Actual Release executables initialized2/2. See docs/verification/WPF_DESKTOP.md.
- Cleanup regression: authenticated fixture shutdown2/2 after red404 and Windows forced-kill/PID failures. Windows fixture clients/API drain beforepg_ctl. Repeated full.NET10acceptance55/55 withbothclean shutdowns andscript exit0; finalprivate report suffixda47537fc34c4cfbac86ad5c0ca7009c.
- Initial verification (historical):55/55 using provisionalSDK8 targets; source targets/global then restored10.0.404. These results no longer satisfy the strengthened .NET10/Release report guard.
- Resolved blocker: slowSDKdownload/parallel600s timeout. Resumed verified prefix through Microsoft CDN, verified fullSHA512 and installed locally; no active download remains.
- Transition partial: current platform docs corrected; existingFlutter CI retained until WPF accepted. ProposedWindowsCI kept outside workflows because elevated-host PostgreSQL startup is a documented unresolved constraint. No hostedCIclaim.
- Ruling: SDK10 LTS بدلاً من SDK8 المثبت، لأن الدعم الحالي10مستمر؛ الإصداروالبصمة يثبتان منmetadata Microsoft الرسمية قبل التنزيل. كلفةالقرار: تجهيزSDK محلي إضافي لا تغيير للنظام أو الخادم.
- Ruling: إعادة استخدام الخادم والعقود والهوية الحالية، مع تنفيذ C# جديد واختباراتقبول جديدة؛ تبقىبياناتالتجربة والأسرار خارجGit.
