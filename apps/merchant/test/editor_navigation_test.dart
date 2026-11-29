import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:maqtoop_merchant/main.dart';
import 'package:maqtoop_merchant/src/controller.dart';

import 'home_widget_test.dart' show LayoutApi;

void main() {
  testWidgets(
    'owned picker covers private form and restores it after verification',
    (tester) async {
      final controller = MerchantController(LayoutApi());
      try {
        await controller.login('synthetic-navigation', 'synthetic-only');
        await controller.selectBranch(controller.branches.single);
        await tester.pumpWidget(MyApp(controller: controller));
        await tester.pumpAndSettle();
        await tester.tap(find.byKey(const Key('newDraft')));
        await tester.pumpAndSettle();
        await tester.enterText(
          find.byKey(const Key('editor-brand')),
          'Private form value',
        );
        expect(controller.beginNativeFileDialog(), true);
        await tester.pumpAndSettle();
        const message = 'اختيار صورة خاصة — نتحقق من الصلاحية عند العودة';
        expect(find.text(message), findsOneWidget);
        expect(find.text('Private form value'), findsNothing);
        final style = DefaultTextStyle.of(tester.element(find.text(message)))
            .style;
        expect(style.fontSize, lessThanOrEqualTo(20));
        expect(await controller.endNativeFileDialog(), true);
        await tester.pumpAndSettle();
        expect(find.text('Private form value'), findsOneWidget);
      } finally {
        await tester.pumpWidget(const SizedBox.shrink());
        controller.dispose();
      }
    },
  );

  testWidgets('new draft requires selected branch and disappears on logout', (
    tester,
  ) async {
    final controller = MerchantController(LayoutApi());
    try {
      await controller.login('synthetic-navigation', 'synthetic-only');
      await tester.pumpWidget(MyApp(controller: controller));
      await tester.pumpAndSettle();
      expect(find.byKey(const Key('newDraft')), findsNothing);
      await tester.tap(find.byKey(const Key('branch-1')));
      await tester.pumpAndSettle();
      expect(find.byKey(const Key('newDraft')), findsOneWidget);
      await tester.tap(find.byKey(const Key('newDraft')));
      await tester.pumpAndSettle();
      expect(find.byKey(const Key('editor-brand')), findsOneWidget);
      await tester.enterText(
        find.byKey(const Key('editor-brand')),
        'Private unsaved brand',
      );
      await controller.logout();
      await tester.pumpAndSettle();
      expect(find.byKey(const Key('loginName')), findsOneWidget);
      expect(find.text('Private unsaved brand'), findsNothing);
      expect(find.byKey(const Key('editor-save')), findsNothing);
    } finally {
      await tester.pumpWidget(const SizedBox.shrink());
      controller.dispose();
    }
  });
}
