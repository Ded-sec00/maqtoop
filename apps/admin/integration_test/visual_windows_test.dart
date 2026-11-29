import 'dart:convert';
import 'dart:io';
import 'dart:ui' as ui;

import 'package:flutter/rendering.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:maqtoop_admin/src/api.dart';
import 'package:maqtoop_admin/src/app.dart';
import 'package:maqtoop_admin/src/controller.dart';

/// Real Windows render captures for visual review, against the existing test API.
/// Reads only: decision is previewed, never confirmed; no weakening of lifecycle.
void main() {
  IntegrationTestWidgetsFlutterBinding.ensureInitialized();
  testWidgets('Windows visual acceptance of internal admin screens', (
    tester,
  ) async {
    expect(Platform.isWindows, isTrue);
    final runtimeFile = Platform.environment['MAQTOOP_ADMIN_RUNTIME'];
    final output = Platform.environment['MAQTOOP_ADMIN_VISUAL_DIR'];
    expect(runtimeFile, isNotNull);
    expect(output, isNotNull);
    expect(Directory(output!).isAbsolute, isTrue);
    final runtime = jsonDecode(
      await File(runtimeFile!).readAsString(),
    ) as Map<String, dynamic>;
    await Directory(output).create(recursive: true);
    final c = AdminController(
      AdminApi(Uri.parse(runtime['apiUrl'] as String)),
      heartbeat: const Duration(days: 1),
    );
    addTearDown(c.dispose);
    final capture = GlobalKey();
    await tester.pumpWidget(
      RepaintBoundary(
        key: capture,
        child: AdminApp(controller: c),
      ),
    );
    Future<void> shot(String name) async {
      await tester.pumpAndSettle();
      final boundary =
          capture.currentContext!.findRenderObject()! as RenderRepaintBoundary;
      final bitmap = await boundary.toImage(pixelRatio: 1);
      try {
        final data = await bitmap.toByteData(format: ui.ImageByteFormat.png);
        await File('$output/$name.png')
            .writeAsBytes(data!.buffer.asUint8List());
      } finally {
        bitmap.dispose();
      }
    }

    Future<void> reveal(Finder target, {double delta = 300}) async {
      await tester.scrollUntilVisible(
        target,
        delta,
        scrollable: find
            .descendant(
              of: find.byKey(const Key('review-scroll')),
              matching: find.byType(Scrollable),
            )
            .first,
        maxScrolls: 30,
      );
      await tester.pumpAndSettle();
      expect(target.hitTestable(), findsOneWidget);
    }

    await shot('01-login');
    await c.login(
      runtime['admin']['loginName'] as String,
      runtime['admin']['password'] as String,
    );
    expect(c.signedIn, isTrue);
    await shot('02-queue');
    await tester.tap(find.text('التاجر والفرع'));
    await tester.pumpAndSettle();
    await shot('02b-filters');
    await tester.tap(find.text('التاجر والفرع'));
    await tester.pumpAndSettle();
    await c.setStateFilter('all');
    await c.searchDrafts('NativeReview');
    await tester.pumpAndSettle();
    expect(c.drafts.length, 1);
    await c.openDetail(c.drafts.single);
    expect(c.images, isNotEmpty);
    await shot('03-detail');
    await reveal(find.byKey(Key('private-photo-${runtime['assetId']}')));
    await shot('04-images');
    await reveal(find.byKey(const Key('revisions-tab')), delta: -300);
    await tester.tap(find.byKey(const Key('revisions-tab')));
    await tester.pumpAndSettle();
    expect(c.revisions.length, 2);
    await shot('05-history');
    await tester.tap(find.byKey(const Key('compare-tab')));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('compare-submit')));
    await tester.pumpAndSettle();
    expect(c.comparison, isNotNull);
    await shot('06-comparison');
    c.closeDetail();
    await c.searchDrafts('Handset 3');
    await c.openDetail(c.drafts.firstWhere((d) => d.state == 'pending_review'));
    await tester.pumpAndSettle();
    await reveal(find.byKey(const Key('decision-reject')));
    await tester.tap(find.byKey(const Key('decision-reject')));
    await tester.pumpAndSettle();
    await reveal(find.byKey(const Key('decision-reason')));
    await tester.enterText(
      find.byKey(const Key('decision-reason')),
      'يرجى إرفاق صورة توضح حالة الجوال.',
    );
    await reveal(find.byKey(const Key('decision-preview')));
    await tester.tap(find.byKey(const Key('decision-preview')));
    await tester.pumpAndSettle();
    await reveal(find.byKey(const Key('decision-confirm')));
    await shot('07-decision-preview');
    expect(c.pendingDecision, isNull);
    await c.logout();
    await tester.pumpAndSettle();
    await shot('08-logout');
    expect(c.images, isEmpty);
    expect(c.detail, isNull);
  });
}
