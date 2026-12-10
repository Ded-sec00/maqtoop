import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:maqtoop_customer/src/api.dart';
import 'package:maqtoop_customer/src/app.dart';

void main() {
  test('customer API refuses insecure remote HTTP endpoints', () {
    expect(
      () => validateMaqtoopServerUri('http://example.com'),
      throwsA(isA<CustomerApiException>()),
    );
    expect(validateMaqtoopServerUri('https://demo.maqtoop.example').scheme, 'https');
    expect(validateMaqtoopServerUri('http://127.0.0.1:3000').port, 3000);
  });

  testWidgets('CustomerLiveApp renders Arabic login gate cleanly', (tester) async {
    await tester.pumpWidget(
      const CustomerLiveApp(initialUrl: 'https://demo.maqtoop.example'),
    );
    expect(find.text('مقطوب | بوابة العميل'), findsOneWidget);
    expect(find.text('تسجيل الدخول'), findsOneWidget);
    expect(find.text('إعداد عنوان الخادم'), findsOneWidget);
  });

  testWidgets('login can recover after an invalid server URL', (tester) async {
    await tester.pumpWidget(const CustomerLiveApp(initialUrl: 'https://demo.maqtoop.example'));
    await tester.tap(find.text('إعداد عنوان الخادم'));
    await tester.pumpAndSettle();
    final serverAddress = find.descendant(of: find.byType(AlertDialog), matching: find.byType(TextField));
    await tester.enterText(serverAddress, 'http://unsafe.example');
    await tester.tap(find.text('حفظ'));
    await tester.pumpAndSettle();
    expect(find.byType(AlertDialog), findsOneWidget);
    expect(tester.widget<TextField>(serverAddress).decoration?.errorText, isNotEmpty);
    await tester.enterText(serverAddress, 'https://accepted.maqtoop.example');
    await tester.tap(find.text('حفظ'));
    await tester.pumpAndSettle();
    expect(find.byType(AlertDialog), findsNothing);
    expect(find.text('الخادم: https://accepted.maqtoop.example'), findsOneWidget);
    expect(find.text('تسجيل الدخول'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });
}
