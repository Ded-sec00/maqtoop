import 'dart:convert';
import 'dart:io';
import 'dart:ui' as ui;

import 'package:material_ui/material_ui.dart';
import 'package:flutter/rendering.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:maqtoop_ui/maqtoop_ui.dart';

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  late Map<String, dynamic> loadedManifest;
  final captureDirectory = Platform.environment['MAQTOOP_UI_CAPTURE_DIR'];
  setUpAll(() async {
    await NativeScreenCatalog.load();
    loadedManifest = jsonDecode(
      await rootBundle.loadString('packages/maqtoop_ui/assets/screens.json'),
    ) as Map<String, dynamic>;
    if (captureDirectory != null) {
      for (final family in ['Maqtoob', 'MaqtoobLatin']) {
        final loader = FontLoader('packages/maqtoop_ui/$family');
        for (final font in loadedManifest['fonts'] as List) {
          if (font['family'] == family)
            loader.addFont(
              rootBundle.load('packages/maqtoop_ui/assets/${font['path']}'),
            );
        }
        await loader.load();
      }
    }
  });

  testWidgets(
    'Customer opens, routes only within its role, and navigates back',
    (tester) async {
      tester.view.physicalSize = const Size(375, 812);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      await tester.pumpWidget(const MaqtoopInterfaces(role: 'customer'));
      await tester.runAsync(
        () => Future<void>.delayed(const Duration(milliseconds: 200)),
      );
      await tester.pump();
      await tester.pumpAndSettle();
      expect(find.text('تجربة تفاعلية • بيانات محلية'), findsNothing);
      await tester.longPress(find.byKey(const ValueKey('review-menu-gesture')));
      await tester.pumpAndSettle();
      await tester.tap(find.text('كل الشاشات'));
      await tester.pumpAndSettle();
      expect(find.text('C01'), findsOneWidget);
      expect(find.text('A01'), findsNothing);
      await tester.enterText(find.byType(TextField), 'C56');
      await tester.pumpAndSettle();
      await tester.tap(
        find.descendant(of: find.byType(ListTile), matching: find.text('C56')),
      );
      await tester.pumpAndSettle();
      expect(find.text('بطاقات هدايا مقطوب'), findsOneWidget);
      expect(tester.takeException(), isNull);
      await tester.binding.handlePopRoute();
      await tester.pumpAndSettle();
      expect(find.text('بطاقات هدايا مقطوب'), findsNothing);
    },
  );

  testWidgets('Original product card and nested cart button remain reachable', (
    tester,
  ) async {
    tester.view.physicalSize = const Size(375, 812);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);
    await tester.pumpWidget(const MaqtoopInterfaces(role: 'customer'));
    await tester.runAsync(
      () => Future<void>.delayed(const Duration(milliseconds: 200)),
    );
    await tester.pumpAndSettle();
    final add = find
        .byWidgetPredicate(
          (w) => w is Semantics && w.properties.label == 'أضف إلى السلة',
        )
        .first;
    await tester.tap(add);
    await tester.pumpAndSettle();
    expect(find.textContaining('أضيف حقيبة يد سوداء'), findsOneWidget);
    final product = find
        .byWidgetPredicate(
          (w) =>
              w is Semantics &&
              w.properties.label == 'حذاء رياضي يومي٢٤٬٥٠٠ ر.ي',
        )
        .first;
    await tester.tap(product);
    await tester.pumpAndSettle();
    expect(find.text('حذاء رياضي يومي'), findsWidgets);
    expect(find.text('٢٤٬٥٠٠ ر.ي'), findsOneWidget);
    final plus = find.byWidgetPredicate(
      (w) => w is Semantics && w.properties.label == 'زيادة الكمية',
    );
    await tester.tap(plus);
    await tester.pumpAndSettle();
    expect(find.text('2'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  for (final journey in [
    ('merchant', 'M03', '#MQ-2041 / حصة ٠١', 'تجهيز الحصة'),
    ('courier', 'R04', 'شحن محافظات · MQ-2039', 'مهمة شحن المحافظات'),
  ]) {
    testWidgets('Original card opens its matching details for ${journey.$1}', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(375, 812);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      await tester.pumpWidget(MaqtoopInterfaces(role: journey.$1));
      await tester.runAsync(
        () => Future<void>.delayed(const Duration(milliseconds: 200)),
      );
      await tester.pumpAndSettle();
      await tester.longPress(find.byKey(const ValueKey('review-menu-gesture')));
      await tester.pumpAndSettle();
      await tester.tap(find.text('كل الشاشات'));
      await tester.pumpAndSettle();
      await tester.enterText(find.byType(TextField), journey.$2);
      await tester.pumpAndSettle();
      await tester.tap(
        find.descendant(
          of: find.byType(ListTile),
          matching: find.text(journey.$2),
        ),
      );
      await tester.pumpAndSettle();
      await tester.tap(
        find.byWidgetPredicate(
          (w) => w is Semantics && w.properties.label == journey.$3,
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text(journey.$4), findsOneWidget);
      expect(tester.takeException(), isNull);
    });
  }

  testWidgets('Every phone screen renders natively without layout exceptions', (
    tester,
  ) async {
    final manifest = loadedManifest;
    final screens = (manifest['screens'] as List)
        .cast<Map<String, dynamic>>()
        .where((s) => s['platform'] == 'mobile');
    expect(screens.length, greaterThan(100));
    for (final screen in screens) {
      final boundary = GlobalKey();
      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: SingleChildScrollView(
                child: RepaintBoundary(
                  key: boundary,
                  child: NativeScreen(
                    screen: screen,
                    edits: const {},
                    onAction: (_) {},
                  ),
                ),
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();
      expect(tester.takeException(), isNull, reason: 'Screen ${screen['id']}');
      await tester.runAsync(() async {
        for (final asset
            in (screen['layers'] as List)
                .where((n) => n['type'] == 'image')
                .map((n) => n['asset'])
                .toSet()) {
          await precacheImage(
            AssetImage('packages/maqtoop_ui/assets/$asset'),
            boundary.currentContext!,
            onError: (error, stack) => throw StateError('Image $asset: $error'),
          );
        }
      });
      await tester.pumpAndSettle();
      if (captureDirectory != null && screen['platform'] == 'mobile') {
        await tester.runAsync(() async {
          final image =
              await (boundary.currentContext!.findRenderObject()!
                      as RenderRepaintBoundary)
                  .toImage(pixelRatio: 2);
          final data = await image.toByteData(format: ui.ImageByteFormat.png);
          await Directory(captureDirectory).create(recursive: true);
          await File('$captureDirectory/${screen['id']}.png')
              .writeAsBytes(data!.buffer.asUint8List());
          image.dispose();
        });
      }
    }
  });

  testWidgets('Portrait and landscape retain review controls', (tester) async {
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);
    for (final size in [const Size(375, 812), const Size(812, 375)]) {
      tester.view.physicalSize = size;
      await tester.pumpWidget(const MaqtoopInterfaces(role: 'courier'));
      await tester.runAsync(
        () => Future<void>.delayed(const Duration(milliseconds: 200)),
      );
      await tester.pump();
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('review-menu-gesture')), findsOneWidget);
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
    }
  });

  testWidgets(
    'Trial form validates, previews, edits and returns confirmed values',
    (tester) async {
      Map<String, String>? result;
      await tester.pumpWidget(
        MaterialApp(
          home: Builder(
            builder: (context) => Scaffold(
              body: TextButton(
                onPressed: () async {
                  result = await showDialog<Map<String, String>>(
                    context: context,
                    builder: (_) => const TrialFormDialog(
                      title: 'إضافة سجل',
                      fields: {'البيان': ''},
                    ),
                  );
                },
                child: const Text('فتح النموذج'),
              ),
            ),
          ),
        ),
      );
      await tester.tap(find.text('فتح النموذج'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('معاينة البيانات'));
      await tester.pumpAndSettle();
      expect(find.text('أدخل البيانات أولًا'), findsOneWidget);
      await tester.enterText(find.byType(TextField), 'سجل تجربة');
      await tester.tap(find.text('معاينة البيانات'));
      await tester.pumpAndSettle();
      expect(find.text('تأكيد الحفظ في التجربة'), findsOneWidget);
      await tester.tap(find.text('تعديل'));
      await tester.pumpAndSettle();
      await tester.enterText(find.byType(TextField), 'سجل معدل');
      await tester.tap(find.text('معاينة البيانات'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('تأكيد الحفظ في التجربة'));
      await tester.pumpAndSettle();
      expect(result, {'البيان': 'سجل معدل'});
    },
  );

  testWidgets(
    'Trial form rejects invalid amounts and accepts Arabic numerals',
    (tester) async {
      Map<String, String>? result;
      await tester.pumpWidget(
        MaterialApp(
          home: Builder(
            builder: (context) => Scaffold(
              body: TextButton(
                onPressed: () async {
                  result = await showDialog<Map<String, String>>(
                    context: context,
                    builder: (_) => const TrialFormDialog(
                      title: 'أسعد مندوب التوصيل',
                      fields: {'قيمة الهدية': ''},
                    ),
                  );
                },
                child: const Text('فتح الهدية'),
              ),
            ),
          ),
        ),
      );
      await tester.tap(find.text('فتح الهدية'));
      await tester.pumpAndSettle();
      await tester.enterText(find.byType(TextField), '-500');
      await tester.tap(find.text('معاينة البيانات'));
      await tester.pumpAndSettle();
      expect(find.textContaining('رقمًا موجبًا'), findsOneWidget);
      await tester.enterText(find.byType(TextField), '١٬٥٠٠');
      await tester.tap(find.text('معاينة البيانات'));
      await tester.pumpAndSettle();
      expect(find.text('تأكيد الحفظ في التجربة'), findsOneWidget);
      await tester.tap(find.text('تأكيد الحفظ في التجربة'));
      await tester.pumpAndSettle();
      expect(result, {'قيمة الهدية': '١٬٥٠٠'});
    },
  );
}
