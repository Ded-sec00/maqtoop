import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:maqtoop_courier/main.dart' as entry;
import 'package:maqtoop_courier/src/api.dart';
import 'package:maqtoop_courier/src/app.dart';
import 'package:maqtoop_ui/maqtoop_ui.dart';

void main() {
  testWidgets('normal launch opens live courier sign-in', (tester) async {
    entry.main();
    await tester.pump();
    expect(find.byType(CourierLiveApp), findsOneWidget);
    expect(find.byType(MaqtoopInterfaces), findsNothing);
  });

  test('courier API refuses insecure remote HTTP endpoints', () {
    expect(
      () => validateCourierServerUri('http://courier.remote.example'),
      throwsA(isA<CourierApiException>()),
    );
    expect(
      validateCourierServerUri('https://api.maqtoop.example').scheme,
      'https',
    );
    expect(validateCourierServerUri('http://127.0.0.1:3000').port, 3000);
  });

  testWidgets(
    'CourierLiveApp renders Arabic login gate and reference shell loads R01',
    (tester) async {
      await tester.pumpWidget(
        const CourierLiveApp(initialUrl: 'https://demo.maqtoop.example'),
      );
      expect(find.text('مقطوب | تطبيق المندوب'), findsOneWidget);
      expect(find.text('دخول الوردية'), findsOneWidget);
      expect(find.byTooltip('إعداد عنوان الخادم'), findsOneWidget);
      await tester.tap(find.byTooltip('إعداد عنوان الخادم'));
      await tester.pumpAndSettle();
      expect(find.byType(AlertDialog), findsOneWidget);
      await tester.tap(find.text('إلغاء'));
      await tester.pumpAndSettle();
      expect(tester.takeException(), isNull);

      await tester.runAsync(() => NativeScreenCatalog.load());
      await tester.pumpWidget(const MaqtoopInterfaces(role: 'courier'));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 100));
      expect(find.byType(MaqtoopInterfaces), findsOneWidget);
    },
  );
}
