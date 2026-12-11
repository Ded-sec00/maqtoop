# تشغيل تطبيقَي العميل والموصل على Android

استخدم Flutter 3.50.1 وDart 3.14 وAndroid SDK مع Java الذي يحدده `flutter doctor -v`. افتح محاكي Android من Device Manager في Android Studio. يمكن اختيار جهاز Android متصل ومخوّل للتصحيح في أوامر التشغيل نفسها.

## الخادم المحلي

من جذر المشروع، في PowerShell:

```powershell
npm ci --prefix backend
npm ci --prefix db/first_purchase
node db/first_purchase/batch2_commerce_e2e.mjs --mobile-sandbox
```

انتظر `MOBILE_READY`. بعده يظهر مسار ملف إعدادات مؤقت خارج Git. افتحه محليًا لمعرفة حسابَي التجربة ورقم المهمة المسندة ورموزها. بيئة الاختبار تستخدم HTTP على جهازك وPostgreSQL معزولًا، وبيانات شراء ومندوب مصطنعة. لإغلاقها اضغط Enter بعد انتهاء التجربة.

## تشغيل التطبيقين

من جذر المشروع في نافذة PowerShell ثانية:

```powershell
flutter devices
$device = Read-Host 'معرف المحاكي من flutter devices'
$runtimePath = Read-Host 'مسار ملف mobile-runtime.json الذي ظهر بعد MOBILE_READY'
$runtime = Get-Content -Raw -LiteralPath $runtimePath | ConvertFrom-Json
$port = ([uri]$runtime.apiUrl).Port
& "$env:ANDROID_HOME/platform-tools/adb.exe" -s $device reverse "tcp:$port" "tcp:$port"

Push-Location apps/customer
flutter pub get --enforce-lockfile
flutter run -d $device "--dart-define=MAQTOOP_API_URL=$($runtime.apiUrl)"
Pop-Location
```

من نافذة أخرى، كرر تعريف `$device` و`$runtime` من الملف نفسه، وشغّل الموصل:

```powershell
Push-Location apps/courier
flutter pub get --enforce-lockfile
flutter run -d $device "--dart-define=MAQTOOP_API_URL=$($runtime.apiUrl)"
Pop-Location
```

في تطبيق العميل سجّل بحساب `customer`، وابحث في الكتالوج وافتح الطلبات. لتجربة الدفع عند الاستلام اختر الصنف التجريبي للمطعم وعنوانًا مخدومًا مجهزًا في بيئة الاختبار وراجع مبلغ العرض قبل تأكيد الحجز. في الموصل سجّل بحساب `courier`، وافتح المهمة المطابقة لـ`orderId` في الملف. أدخل `pickupCode` ثم `deliveryCode`، وتحقق من ظهور المهمة تحت «المكتملة». حدّث «طلباتي» في تطبيق العميل. عنوان HTTPS هو المطلوب عند استخدام خادم خارج الجهاز. إعداد HTTP لهذا المسار موجود في بناء Android للتصحيح على loopback.

## التحقق

```powershell
dart run scripts/dev/verify-mobile-api.dart $runtimePath
```

يتحقق هذا الأمر من عميلَي Dart مع HTTP وPostgreSQL، بما فيه الكتالوج والصور الخاصة وعزل الدور وتكرار حجز وتأكيد طلب دفع عند الاستلام. نفّذ `flutter analyze --no-pub` و`flutter test --no-pub --concurrency=1` من مجلدي التطبيقين لفحص Dart ومكونات الواجهة. أمر بناء الحزمة المحلية هو `flutter build apk --debug "--dart-define=MAQTOOP_API_URL=$($runtime.apiUrl)"`.

يمكن إضافة `--handoff` إلى فحص Dart لإكمال المهمة التجريبية قبل تجربة الإعادة، ومقارنة حالتها عند العميل والموصل. أعد تشغيل البيئة لتوليد مهمة معلقة جديدة بعد إتمام هذا الفحص.

شاشات مرجع الهاتف تشمل تدفقات مستقبلية مثل رمز SMS للتسجيل، موقع التوصيل عبر الخريطة، مسح الباركود بالكاميرا، وتتبع مسار السائق المباشر. تبقى شاشات هذه التدفقات متاحة في معاينة المرجع. مسار التشغيل يستخدم عقود الحسابات والمخزون والطلبات والتسليم المتاحة، ويميز دفعة المزود المؤكدة من انتظارها. اختبار المزود في البيئة المحلية يستخدم برنامج اختبار.

## نتيجة التجربة في 11 ديسمبر 2026

- بُني تطبيقَا Android بتكوين Debug لـARM64 وثُبّتا على Galaxy Note10 بنظام Android 12. أنشأ تطبيق العميل طلب دفع عند الاستلام بقيمة 5,000 ريال عبر API، وأُسند الطلب إلى حساب الموصل التجريبي. سجّل الموصل الاستلام والتسليم من الهاتف. ظهر الطلب نفسه مسلّمًا في API العميل وفي التطبيق بعد العودة من الموصل.
- نجح 11 اختبار Flutter للعميل و3 للموصل، ونجح تحليل Dart للتطبيقين. نجح اختبار الخادم على PostgreSQL 16.16 بعد تطبيق 14 ترحيلة، ونجح فحص عميلَي Dart المباشر للكتالوج والصورة الخاصة وعزل الدور وإعادة إرسال الحجز وتأكيد الطلب.
- تطابقت بصمة ملف الشركة الخاص مع وصف الشاشات. استخدم مسار الدخول شعار الملف والخط العربي وحدود الحقول والزر السفلي وفق C37 وR01 مع تكييف حقول الدخول لعقد كلمة المرور. تستند صفحة المتجر والمهام وملخص الطلب إلى C01 وR04 وC20. المطابقة الحرفية لكل شاشات التشغيل على Android تحتاج جولة قياس مستقلة.
- تنزيل المحاكي من خادم Google انتهى بالمهلة؛ تحقق التشغيل على الهاتف الفعلي. بناء iOS واختباره يتطلبان بيئة macOS وXcode.
