import 'package:flutter_test/flutter_test.dart';
import 'package:flutter/widgets.dart';
import 'package:maqtoop_merchant/main.dart';

void main() {
  testWidgets('merchant starts at Arabic sign-in without commerce actions', (
    tester,
  ) async {
    await tester.pumpWidget(const MyApp());
    expect(find.text('تسجيل الدخول'), findsWidgets);
    expect(find.text('اسم المستخدم'), findsOneWidget);
    expect(find.text('كلمة المرور'), findsOneWidget);
    expect(find.text('شراء'), findsNothing);
    expect(find.text('نشر'), findsNothing);
    await tester.pumpWidget(const SizedBox.shrink());
  });
  testWidgets('connection dialog uses its navigator and rejects unsafe HTTP', (
    tester,
  ) async {
    await tester.pumpWidget(const MyApp());
    await tester.tap(find.text('إعداد الاتصال'));
    await tester.pumpAndSettle();
    expect(find.text('الاتصال بالخادم'), findsOneWidget);
    await tester.enterText(
      find.byType(EditableText).last,
      'http://example.com',
    );
    await tester.tap(find.text('استخدام العنوان'));
    await tester.pumpAndSettle();
    expect(find.textContaining('عنوان الخادم غير صالح'), findsOneWidget);
    await tester.pumpWidget(const SizedBox.shrink());
  });
  testWidgets(
    'Arabic login remains scrollable at narrow width and large text',
    (tester) async {
      tester.view.physicalSize = const Size(360, 760);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      tester.platformDispatcher.textScaleFactorTestValue = 1.5;
      addTearDown(tester.platformDispatcher.clearTextScaleFactorTestValue);
      await tester.pumpWidget(const MyApp());
      expect(find.text('اسم المستخدم'), findsOneWidget);
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
    },
  );
}
