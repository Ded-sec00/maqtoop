import 'package:flutter_test/flutter_test.dart';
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
}
