import 'package:flutter_test/flutter_test.dart';
import 'package:maqtoop_courier/src/api.dart';
import 'package:maqtoop_courier/src/app.dart';
import 'package:maqtoop_ui/maqtoop_ui.dart';
import 'package:material_ui/material_ui.dart';

void main() {
  test('courier API refuses insecure remote HTTP endpoints', () {
    expect(
      () => validateCourierServerUri('http://courier.remote.example'),
      throwsA(isA<CourierApiException>()),
    );
    expect(validateCourierServerUri('https://api.maqtoop.example').scheme, 'https');
    expect(validateCourierServerUri('http://127.0.0.1:3000').port, 3000);
  });

  testWidgets('CourierLiveApp renders Arabic login gate and reference shell loads R01', (tester) async {
    await tester.pumpWidget(
      const CourierLiveApp(initialUrl: 'https://demo.maqtoop.example'),
    );
    expect(find.text('مقطوب | تطبيق المندوب'), findsOneWidget);
    expect(find.text('دخول الوردية'), findsOneWidget);

    await tester.runAsync(() => NativeScreenCatalog.load());
    await tester.pumpWidget(const MaqtoopInterfaces(role: 'courier'));
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 100));
    expect(find.byType(MaqtoopInterfaces), findsOneWidget);
  });

  testWidgets('courier login can update the server after a validation error', (tester) async {
    await tester.pumpWidget(const CourierLiveApp(initialUrl: 'https://demo.maqtoop.example'));
    await tester.tap(find.text('إعداد عنوان الخادم'));
    await tester.pumpAndSettle();
    final serverAddress = find.descendant(of: find.byType(AlertDialog), matching: find.byType(TextField));
    await tester.enterText(serverAddress, 'http://unsafe.example');
    await tester.tap(find.text('حفظ'));
    await tester.pumpAndSettle();
    expect(tester.widget<TextField>(serverAddress).decoration?.errorText, isNotEmpty);
    await tester.enterText(serverAddress, 'https://accepted.maqtoop.example');
    await tester.tap(find.text('حفظ'));
    await tester.pumpAndSettle();
    expect(find.byType(AlertDialog), findsNothing);
    expect(find.text('دخول الوردية'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });
}
