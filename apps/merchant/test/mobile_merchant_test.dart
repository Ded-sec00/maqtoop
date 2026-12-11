import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:ui' as ui;

import 'package:flutter/rendering.dart';
import 'package:flutter/services.dart';

import 'package:flutter_test/flutter_test.dart';
import 'package:maqtoop_merchant/main.dart';
import 'package:maqtoop_merchant/src/api.dart';
import 'package:maqtoop_merchant/src/controller.dart';
import 'package:material_ui/material_ui.dart';

import 'home_widget_test.dart' show LayoutApi;

class MobileApi extends LayoutApi {
  MobileApi() {
    current = item;
  }
  late DraftItem current;
  Completer<PageData<MerchantRevision>>? historyReply;
  int submitted = 0;

  @override
  Future<PageData<DraftItem>> drafts(
    String token, {
    required String branchId,
    String q = '',
    String? state,
    String? cursor,
  }) async => PageData(items: [current], hasMore: false);

  @override
  Future<DraftItem> detail(String token, String id) async => current;

  @override
  Future<DraftItem> updateDraft(
    String token,
    String id,
    Map<String, dynamic> content, {
    required int expectedVersion,
    required String key,
  }) async {
    return current = DraftItem(
      id: id,
      branchId: '1',
      state: 'draft',
      version: expectedVersion + 1,
      revision: 2,
      content: content,
    );
  }

  @override
  Future<DraftItem> submitDraft(
    String token,
    String id, {
    required int expectedVersion,
    required String key,
  }) async {
    submitted++;
    return current = DraftItem(
      id: id,
      branchId: '1',
      state: 'pending_review',
      version: expectedVersion + 1,
      revision: current.revision,
      content: current.content,
    );
  }

  @override
  Future<PageData<MerchantRevision>> revisions(
    String token,
    String id, {
    String? cursor,
  }) async =>
      historyReply?.future ??
      PageData(
        items: [
          MerchantRevision(1, DateTime.utc(2026), null),
          MerchantRevision(2, DateTime.utc(2026, 2), null),
        ],
        hasMore: false,
      );

  @override
  Future<List<MerchantRevisionChange>> compareRevisions(
    String token,
    String id,
    int from,
    int to,
  ) async => const [
    MerchantRevisionChange('model', 'Galaxy S24', 'Galaxy S25'),
  ];
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  final captureDirectory =
      Platform.environment['MAQTOOP_MERCHANT_MOBILE_CAPTURES'];
  final captureBoundary = GlobalKey();

  if (captureDirectory != null && captureDirectory.isNotEmpty) {
    setUpAll(() async {
      final families =
          jsonDecode(await rootBundle.loadString('FontManifest.json')) as List;
      for (final family in families.cast<Map<String, dynamic>>()) {
        final loader = FontLoader(family['family'] as String);
        for (final font
            in (family['fonts'] as List).cast<Map<String, dynamic>>()) {
          loader.addFont(rootBundle.load(font['asset'] as String));
        }
        await loader.load();
      }
    });
  }

  Future<void> capture(WidgetTester tester, String id) async {
    if (captureDirectory == null || captureDirectory.isEmpty) return;
    final boundary =
        captureBoundary.currentContext!.findRenderObject()!
            as RenderRepaintBoundary;
    await tester.runAsync(() async {
      final image = await boundary.toImage(pixelRatio: 2);
      try {
        final png = (await image.toByteData(format: ui.ImageByteFormat.png))!;
        await File('$captureDirectory/$id.png')
            .writeAsBytes(png.buffer.asUint8List(), flush: true);
      } finally {
        image.dispose();
      }
    });
  }

  Future<void> tap(WidgetTester tester, Finder finder) async {
    await tester.ensureVisible(finder);
    await tester.tap(finder);
    await tester.pumpAndSettle();
  }

  Future<void> key(WidgetTester tester, String value) =>
      tap(tester, find.byKey(Key(value)));
  Future<void> page(WidgetTester tester, String id) async {
    expect(find.byKey(Key('merchant-$id')), findsOneWidget);
    await capture(tester, id);
  }

  Future<void> openApp(
    WidgetTester tester,
    MerchantController controller,
    Size size,
  ) async {
    tester.view.physicalSize = captureDirectory == null
        ? size
        : const Size(312, 626);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);
    addTearDown(controller.dispose);
    await tester.pumpWidget(
      RepaintBoundary(
        key: captureBoundary,
        child: MyApp(controller: controller, mobile: true),
      ),
    );
    await tester.pumpAndSettle();
    if (captureDirectory != null && captureDirectory.isNotEmpty) {
      await tester.runAsync(() async {
        final context = captureBoundary.currentContext!;
        await precacheImage(
          const AssetImage('assets/merchant-logo.png'),
          context,
        );
        for (final asset in [
          'b755ec3cdca5c30d68c4',
          'ae58a5f7b2767a6a8794',
          '1210565da52dfdce8374',
          '27d5a4376ef00d594fdd',
          'bfc2250336bd138c684d',
        ]) {
          await precacheImage(
            AssetImage('assets/media/$asset.png', package: 'maqtoop_ui'),
            context,
          );
        }
      });
      await tester.pumpAndSettle();
    }
  }

  Future<void> signIn(WidgetTester tester) async {
    await page(tester, 'M01');
    await tester.enterText(
      find.byKey(const Key('loginName')),
      'merchant.synthetic',
    );
    await tester.enterText(
      find.byKey(const Key('password')),
      'fixture-only-password',
    );
    await key(tester, 'signIn');
    await page(tester, 'M02');
    await key(tester, 'branch-1');
    await page(tester, 'M03');
  }

  testWidgets(
    'mobile account signs in, selects an authorized branch, and navigates gated screens',
    (tester) async {
      final api = MobileApi();
      final controller = MerchantController(api);
      await openApp(tester, controller, const Size(340, 760));
      if (captureDirectory == null) {
        tester.platformDispatcher.textScaleFactorTestValue = 1.25;
        addTearDown(tester.platformDispatcher.clearTextScaleFactorTestValue);
      }
      expect(find.byKey(const Key('loginName')), findsOneWidget);
      await tap(tester, find.text('حالة اعتماد الحساب'));
      await page(tester, 'M40');
      await tap(tester, find.byType(BackButton));
      await signIn(tester);

      await key(tester, 'open-M06');
      await page(tester, 'M06');
      await key(tester, 'open-M07');
      await page(tester, 'M07');
      await tap(tester, find.byType(BackButton));
      await tap(tester, find.byType(BackButton));
      await key(tester, 'tab-M04');
      await page(tester, 'M04');
      await key(tester, 'open-M05');
      await page(tester, 'M05');
      await key(tester, 'open-M08');
      await page(tester, 'M08');
      await tap(tester, find.byType(BackButton));
      await tap(tester, find.byType(BackButton));
      await key(tester, 'tab-M22');
      await page(tester, 'M22');
      await key(tester, 'open-M23');
      await page(tester, 'M23');
      await key(tester, 'open-M41');
      await page(tester, 'M41');
      await key(tester, 'open-M42');
      await page(tester, 'M42');
      await key(tester, 'open-M25');
      await page(tester, 'M25');
      for (var step = 0; step < 4; step++) {
        await tap(tester, find.byType(BackButton));
      }
      await key(tester, 'tab-M30');
      await page(tester, 'M30');
      for (final id in ['M27', 'M28', 'M34']) {
        await key(tester, 'open-$id');
        await page(tester, id);
        await tap(tester, find.byType(BackButton));
      }
      expect(api.submitted, 0);
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets(
    'draft price, assistant states, save receipt and review confirmation are native routes',
    (tester) async {
      final api = MobileApi();
      final controller = MerchantController(api);
      await openApp(tester, controller, const Size(414, 900));
      await signIn(tester);
      await key(tester, 'tab-M09');
      await page(tester, 'M09');
      await key(tester, 'draft-sample');
      await page(tester, 'M14');
      await tap(tester, find.text('سعر الصنف وسعر الصرف'));
      await page(tester, 'M15');
      expect(find.textContaining('54000.25'), findsOneWidget);
      await tap(tester, find.byType(BackButton));
      await key(tester, 'editDraft');
      await page(tester, 'M10');
      await tester.enterText(
        find.byKey(const Key('editor-model')),
        'Galaxy S24',
      );
      await tap(tester, find.text('توليد وصف'));
      await page(tester, 'M11');
      await key(tester, 'open-M35');
      await page(tester, 'M35');
      await tap(tester, find.byType(BackButton));
      await tap(tester, find.byType(BackButton));
      expect(find.text('Galaxy S24'), findsOneWidget);
      await tap(tester, find.text('توليد صورة'));
      await page(tester, 'M12');
      await tap(tester, find.byType(BackButton));
      await key(tester, 'editor-save');
      await page(tester, 'M36');
      await tap(tester, find.text('متابعة للمراجعة'));
      await page(tester, 'M13');
      expect(api.submitted, 0);
      await key(tester, 'confirm-mobile-submit');
      await page(tester, 'M14');
      expect(api.submitted, 1);
      expect(api.current.state, 'pending_review');
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets(
    'history shows both values and discards a pending reply after logout',
    (tester) async {
      final api = MobileApi();
      final controller = MerchantController(api);
      await openApp(tester, controller, const Size(312, 660));
      await signIn(tester);
      await key(tester, 'tab-M09');
      await key(tester, 'draft-sample');
      await tap(tester, find.text('سجل النسخ والمقارنة'));
      await tap(tester, find.text('قارن النسختين'));
      expect(find.text('Galaxy S24'), findsOneWidget);
      expect(find.text('Galaxy S25'), findsOneWidget);
      await tap(tester, find.byType(BackButton));
      api.historyReply = Completer();
      await tester.tap(find.text('سجل النسخ والمقارنة'));
      await tester.pump();
      await controller.logout();
      api.historyReply!.complete(
        PageData(
          items: [
            MerchantRevision(9, DateTime.utc(2026), 'Private revision reason'),
          ],
          hasMore: false,
        ),
      );
      await tester.pumpAndSettle();
      expect(find.byKey(const Key('loginName')), findsOneWidget);
      expect(find.text('Private revision reason'), findsNothing);
      expect(tester.takeException(), isNull);
    },
  );
}
