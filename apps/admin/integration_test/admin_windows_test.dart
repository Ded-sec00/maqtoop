import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:maqtoop_admin/src/api.dart';
import 'package:maqtoop_admin/src/controller.dart';
import 'package:maqtoop_admin/src/app.dart';

void main() {
  IntegrationTestWidgetsFlutterBinding.ensureInitialized();
  testWidgets(
    'Windows reviews private draft and confirms one internal decision',
    (tester) async {
      const defined = String.fromEnvironment('MAQTOOP_TEST_RUNTIME');
      final path = Platform.environment['MAQTOOP_ADMIN_RUNTIME'] ?? defined;
      expect(path.isNotEmpty, isTrue, reason: 'Real isolated runtime required');
      final runtime =
          jsonDecode(await File(path).readAsString()) as Map<String, dynamic>;
      final c = AdminController(
        AdminApi(Uri.parse(runtime['apiUrl'] as String)),
        heartbeat: const Duration(days: 1),
      );
      addTearDown(c.dispose);
      await tester.pumpWidget(AdminApp(controller: c));
      await tester.enterText(
        find.byKey(const Key('login-name')),
        runtime['admin']['loginName'] as String,
      );
      await tester.enterText(
        find.byKey(const Key('login-password')),
        runtime['admin']['password'] as String,
      );
      await tester.tap(find.byKey(const Key('login-submit')));
      Future<void> until(bool Function() done) async {
        final end = DateTime.now().add(const Duration(seconds: 30));
        while (!done() && DateTime.now().isBefore(end)) {
          await tester.pump(const Duration(milliseconds: 100));
        }
        expect(done(), isTrue);
        await tester.pump();
      }

      Future<void> reveal(
        Finder target, {
        String area = 'review-scroll',
        double delta = 300,
      }) async {
        final scrollable = find
            .descendant(
              of: find.byKey(Key(area)),
              matching: find.byType(Scrollable),
            )
            .first;
        await tester.scrollUntilVisible(
          target,
          delta,
          scrollable: scrollable,
          maxScrolls: 30,
        );
        await tester.pumpAndSettle();
        expect(target.hitTestable(), findsOneWidget);
      }

      await until(() => c.signedIn && !c.listBusy && c.drafts.isNotEmpty);
      await c.searchDrafts('NativeReview');
      await tester.pump();
      final id = c.drafts.single.id;
      await reveal(find.byKey(Key('draft-open-$id')), area: 'draft-scroll');
      await tester.tap(find.byKey(Key('draft-open-$id')));
      await until(
        () => c.detail != null && !c.detailBusy && c.images.isNotEmpty,
      );
      await reveal(find.byKey(Key('private-photo-${runtime['assetId']}')));
      expect(
        find.byKey(Key('private-photo-${runtime['assetId']}')),
        findsOneWidget,
      );
      await reveal(find.byKey(const Key('revisions-tab')), delta: -300);
      await tester.tap(find.byKey(const Key('revisions-tab')));
      await until(() => c.revisions.isNotEmpty && !c.historyBusy);
      expect(c.revisions.length, 2);
      await reveal(find.byKey(const Key('revision-1')));
      await tester.tap(find.byKey(const Key('revision-1')));
      await until(() => c.revisionDetail?.revision == 1 && !c.historyBusy);
      await tester.tap(find.byKey(const Key('compare-tab')));
      await tester.pump();
      await tester.ensureVisible(find.byKey(const Key('compare-submit')));
      await tester.tap(find.byKey(const Key('compare-submit')));
      await until(() => c.comparison != null && !c.historyBusy);
      expect(c.comparison!['changes'], isNotEmpty);
      await tester.tap(find.byKey(const Key('detail-tab')));
      await tester.pump();
      await reveal(find.byKey(const Key('decision-request_changes')));
      await tester.tap(find.byKey(const Key('decision-request_changes')));
      await tester.pump();
      await tester.enterText(
        find.byKey(const Key('decision-reason')),
        'أضف صورة أوضح للخلفية',
      );
      await reveal(find.byKey(const Key('decision-preview')));
      await tester.tap(find.byKey(const Key('decision-preview')));
      await tester.pump();
      expect(find.textContaining('سيظهر للتاجر'), findsOneWidget);
      await reveal(find.byKey(const Key('decision-confirm')));
      await tester.tap(find.byKey(const Key('decision-confirm')));
      await until(
        () =>
            !c.decisionBusy &&
            c.pendingDecision == null &&
            c.detail?.state == 'changes_requested',
      );
      expect(find.text('اعتماد ونشر'), findsNothing);
      await c.logout();
      await tester.pump();
      expect(find.byKey(const Key('login-submit')), findsOneWidget);
      expect(c.images, isEmpty);
      expect(c.detail, isNull);
    },
  );
}
