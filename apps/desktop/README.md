# تطبيقات Windows — WPF

**التشغيل اليدوي من نسخة جديدة.** لإنشاء بيئة مشتركة للتاجر والإدارة والحصول على كلمات مرور التجربة، اتبع [دليل الاستلام](../../docs/HANDOFF.md). النسخة الحالية تضيف خيارات الضمان والمراجعة الداخلية. نتائج نقل WPF أدناه مؤرخة قبل هذه الإضافة.


قرار المستخدم في 1 ديسمبر 2026: جميع واجهات Windows بـC#/XAML وWPF. تطبيق التاجر للجوال يبقى Flutter؛ تطبيق الإدارة Windows فقط. هذا النقل لا يضيف شاشة نشر أو بيع، ولا يغير API أو PostgreSQL.

## التشغيل

يتطلب Windows و.NET SDK **10.0.404** المطابق لـ`global.json`. افتح مجلد المستودع في VS Code مع امتداد C#، أو افتح `Maqtoop.Desktop.slnx` في Visual Studio الداعم لـ.NET10 وWPF. لا توجد حزم NuGet خارجية لهذه التطبيقات؛ مراجع Windows Desktop تأتي مع SDK Windows.

يتوفر `scripts/dev/install-desktop-sdk.ps1` لتجهيز SDK الرسمي داخل `.tools/dotnet` فقط مع بصمة SHA512 مثبتة واستكمال تنزيل منقطع. لا يغير SDK النظام. اكتمل التثبيت والتحقق والبناء المحلي بإعدادRelease علىSDK10.0.404 وRuntime10.0.15؛ نجحت55/55حالة و87/87للخادم. راجع تقريرالتحقق للحدود والأدلة.

من PowerShell في جذر المستودع:

```powershell
./scripts/dev/start-desktop.ps1 -App merchant -ApiUrl http://127.0.0.1:3000
./scripts/dev/start-desktop.ps1 -App admin -ApiUrl http://127.0.0.1:3000
```

شغّل الـAPI الحقيقي أو البيئة التجريبية المعزولة أولًا؛ لا يُنشئ التطبيق حسابات ولا يقرأ بيانات دخول من ملفات الاختبارات. عنوان الخادم قابل للتعديل قبل الدخول، وHTTP مسموح للاتصال المحلي فقط. الجلسة والصور الخاصة في الذاكرة، ولا توجد كلمة مرور ثابتة في المصدر.

## التحقق

```powershell
./.tools/dotnet/dotnet.exe build apps/desktop/Maqtoop.Desktop.slnx -c Release
node --test scripts/ci/desktop-report.test.mjs
node --test scripts/dev/sandbox-shutdown.test.mjs
./scripts/dev/verify-desktop.ps1
```

مشغل `Maqtoop.Desktop.Tests` يحتاج مساري `MAQTOOP_ADMIN_RUNTIME` و`MAQTOOP_MERCHANT_RUNTIME` لبيئتي PostgreSQL/HTTP مصطنعتين منفصلتين ينشئهما مشغلا `scripts/dev` الموجودان. يُرفض التشغيل بلا البيئتين؛ لا يُفسر نجاح فحص حالة وهمي على أنه قبول PostgreSQL. لا ترفع ملفات runtime أو سجلاتها الخاصة.

`verify-desktop.ps1` ينفذ البناء والحارس ويجهز البيئتين تلقائيًا علىWindows، ثم يشغّل المجموعة ويوقف بيئاته فيfinally مع حفظ التقرير والصور فيمجلدمؤقتخاص. يتطلب تثبيت اعتمادياتالخادم والاختبارات الموجودة بملفاتالقفل. حارس القبول يشترط.NET10 وRelease ويمنع تمرير تقرير.NET8 أو تشغيلصفري. سكريبتاالتشغيل والقبول يختارانSDKالمحلي تلقائيًا؛ لا يلزم تغييرPATH النظام.

اختبارshutdown مستقل علىWindows: يثبترفضإيقافالبيئة دونرمزالتحكم، وتصريفاتصالاتها قبلإيقافPostgreSQL، وخروجNode0 دونتركpostmaster.pid. هذاالمسار فيمتحكمبيئةالاختبار فقط، ولا يضيفعمليةإيقاف إلىAPIالمنتج.

ملفات Flutter القديمة تبقى مؤقتًا للمقارنة، ولا تعد تسليم Windows المعتمد. لا تحذفها أو توقف اختبارات التسليم السابقة حتى يُقبل بناء WPF واختباره بالكامل. نتيجة التحقق الفعلية وحدوده تُسجل في `docs/verification/WPF_DESKTOP.md`.

يشغّل GitHub بناء WPF Release واختبارات حالة Windows من [ملف الفحص](../../.github/workflows/wpf.yml). تعمل مجموعة الخادم وPostgreSQL على Ubuntu، ويُنفّذ القبول المتكامل لنافذتي Windows محليًا بحساب Windows عادي. [دليل فحوص GitHub](../../docs/operations/CI.md).
