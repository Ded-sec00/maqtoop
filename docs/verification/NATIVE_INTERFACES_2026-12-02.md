# تحقق الواجهات الأصلية — 2 ديسمبر 2026

الفرع: `feat/native-reference-interfaces`، أساس العمل `main/376817c`. النطاق: واجهات من مرجع المالك، وتحويل سطح المكتب إلى WPF وفق قراره الأخير. لم يتغير الخادم أو SQL أو قواعد الأموال. [النطاق والتشغيل](../design/NATIVE_INTERFACES.md).

## تم التحقق بدليل

| الإجراء الفعلي | النتيجة | الدليل |
|---|---|---|
| `python scripts/design/test_manifest.py` من جذر المستودع | 6/6؛ 163 شاشة مصدر و8 مكملة، أصول محلية موجودة، هندسة صالحة، وحدود القنوات صحيحة | مخرجات unittest، و`packages/maqtoop_ui/assets/screens.json` ببصمة الأصل |
| `dotnet build apps/desktop/admin/Maqtoop.Admin.csproj --configuration Release` | نجح على .NET SDK 10.0.404؛ صفر أخطاء وتحذيرات | `apps/desktop/admin/bin/Release/net10.0-windows`، محلي وغير متتبع |
| `dotnet build apps/desktop/merchant/Maqtoop.Merchant.csproj --configuration Release` | نجح؛ صفر أخطاء وتحذيرات | `apps/desktop/merchant/bin/Release/net10.0-windows`، محلي وغير متتبع |
| تشغيل DLL الإدارة مع `--capture <private-output>` بواسطة .NET 10 | عرض وحفظ 44 شاشة بمحرك WPF؛ يفشل الأمر إذا نقص العدد المتوقع أو غابت النصوص الأصلية | `E:/مقطوب/output/native-admin-net10/verification.json` ولقطات PNG |
| تشغيل DLL التاجر مع `--capture <private-output>` | عرض وحفظ 15 شاشة بمحرك WPF | `E:/مقطوب/output/native-merchant-net10/verification.json` ولقطات PNG |
| `flutter analyze` في `apps/customer` و`apps/courier` و`apps/merchant` و`packages/maqtoop_ui` | بلا ملاحظات في الفحوص المنفذة | مخرجات الأوامر؛ Flutter 3.50.1 / Dart 3.14.0 |
| `flutter test --no-pub --machine` في `apps/customer` | 3/3؛ واحدة منها تعرض جميع شاشات الهاتف الـ112، وأخرى تفحص التنقل وعزل قائمة الدور والرجوع، وثالثة الوضع الطولي والعرضي | `E:/مقطوب/output/native-phone-tests.jsonl`؛ أدلة الصور `native-phone/{C01,M03,R04,C56}.png` |
| اختبارات التاجر السابقة المحددة أدناه | 50/50؛ فحوص عميل API وحالات controller والتحرير والواجهة. لا تمثل PostgreSQL فعليًا | مخرجات `flutter test` لهذه الجولة |
| `flutter pub get --enforce-lockfile` في التاجر | نجح بعد إضافة الحزمة المحلية، دون تحديث شامل للتبعيات | `apps/merchant/pubspec.lock` |
| `dart format` للملفات الجديدة والمعدلة، و`git diff --check` | اجتازا الفحص المنفذ | مخرجات الأدوات |

أمر فحوص التاجر السابقة، من `apps/merchant`:

```powershell
flutter test --no-pub test/client_test.dart test/controller_test.dart test/editor_api_test.dart test/editor_navigation_test.dart test/editor_state_test.dart test/editor_widget_test.dart test/home_widget_test.dart test/widget_test.dart --reporter expanded
```

لإعادة صور الهاتف، اضبط `MAQTOOP_UI_CAPTURE_DIR` إلى مجلد خاص خارج Git قبل اختبار العميل. يحمل الاختبار الخطوط الأصلية والأصول قبل التقاط الصور؛ وجود ملف صورة فارغ أو نجاح صفر اختبار لا يستخدم دليل قبول.

عُوينت صور WPF للإدارة `A02` والتاجر `M16`، وصور الهاتف `C01` و`R04`، مقابل مرجع الشركة عند توفر نظيره. أصلح انعكاس لوحة WPF، وتوريث تباعد الحروف الذي كان يقص معرفات الطلبات في Flutter، وانتظار تحميل الأصول في الاختبار. حُفظ تعطيل عناصر المصدر الثمانية. لم تنفذ مراجعة بصرية بشرية لكل شاشة، ولا نعتمد تطابقًا بكسليًا بنسبة 100%.

## مخطط للتحقق / غير منفذ

- مراجعة المالك لكامل الواجهات، والتفاعل بلوحة المفاتيح وقارئ الشاشة وتكبير الخط وأحجام اللمس. قياسات المصدر المضغوطة لا تثبت الإتاحة؛ يراجع أي قص أو تزاحم قبل قبول الشاشة.
- بناء APK وتجربة أجهزة Android الحقيقية. عرض widget في محرك Flutter على Windows ليس تشغيل تطبيق Android على جهاز.
- ربط تطبيقَي WPF بالحسابات والمسودات والصور والمراجعة الحالية، مع اختبارات جلسات وصلاحيات وتزامن وإعادة محاولة حقيقية.
- ربط الوحدات المستقبلية بالخادم ومزودي الدفع وAI. واجهات النجاحات والفشل هي أمثلة عرض فقط.
- تشغيل workflow الجديد `native-interfaces.yml` على GitHub بعد رفع العمل ضمن التفويض المناسب؛ وجود YAML ليس نتيجة Actions.
- اختبار نسخ واستعادة فعلي. لوحة النسخ الجديدة تعرض غياب الدليل ولا تُشغّل نسخًا أو استعادة.

## متعذر محليًا

بناء وقبول iOS: البيئة Windows، ولا يتوفر فيها macOS/Xcode. لم تُنشأ حزمة iOS موقعة. لا نستخدم نجاح WPF أو اختبارات الهاتف بديلًا عن هذا القبول.

## الأدوات وحماية العمل السابق

استُخدمت نسختان مستقلتان من المصدر الرسمي في `C:/tmp/maqtoop-flutter-3.50.1` و`C:/tmp/maqtoop-dotnet`، دون تعديل PATH الدائم أو تعطيل الحماية أو استعادة ملفات الحجر. اجتازت أرشيفات التنزيل فحص CRC قبل الاستخراج؛ هذا فحص سلامة نقل، وليس حكمًا بخلو الجهاز من إصابة.

نتيجة التجميع الأولية باستخدام SDK 6 كانت فحص توافق مؤقتًا خارج المستودع؛ **نتائج WPF المقبولة أعلاه أعيدت على .NET 10 المستهدف**. لا يعتمد SDK 6 للإصدار الجديد.

التغييرات المحلية السابقة محفوظة قبل هذه المهمة في `E:/مقطوب/local-backups/before-sync-2026-12-02-161444` وGit stash. لم تحذف قاعدة أو حاوية أو نماذج أو بيانات مستخدم ضمن بناء الواجهات. هذه النتائج محلية، ولا تعني دمج العمل أو نشره.
