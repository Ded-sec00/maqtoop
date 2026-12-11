import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:maqtoop_customer/main.dart' as entry;
import 'package:maqtoop_customer/src/api.dart';
import 'package:maqtoop_customer/src/app.dart';
import 'package:maqtoop_ui/maqtoop_ui.dart';

void main() {
  testWidgets('normal launch opens live customer sign-in', (tester) async {
    entry.main();
    await tester.pump();
    expect(find.byType(CustomerLiveApp), findsOneWidget);
    expect(find.byType(MaqtoopInterfaces), findsNothing);
  });

  test('customer API refuses insecure remote HTTP endpoints', () {
    expect(
      () => validateMaqtoopServerUri('http://example.com'),
      throwsA(isA<CustomerApiException>()),
    );
    expect(
      validateMaqtoopServerUri('https://demo.maqtoop.example').scheme,
      'https',
    );
    expect(validateMaqtoopServerUri('http://127.0.0.1:3000').port, 3000);
  });

  testWidgets('CustomerLiveApp renders Arabic login gate cleanly', (
    tester,
  ) async {
    await tester.pumpWidget(
      const CustomerLiveApp(initialUrl: 'https://demo.maqtoop.example'),
    );
    expect(find.text('مقطوب | بوابة العميل'), findsOneWidget);
    expect(find.text('تسجيل الدخول'), findsOneWidget);
    expect(find.byTooltip('إعداد عنوان الخادم'), findsOneWidget);
    await tester.tap(find.byTooltip('إعداد عنوان الخادم'));
    await tester.pumpAndSettle();
    expect(find.byType(AlertDialog), findsOneWidget);
    await tester.tap(find.text('إلغاء'));
    await tester.pumpAndSettle();
    expect(tester.takeException(), isNull);
  });
}
