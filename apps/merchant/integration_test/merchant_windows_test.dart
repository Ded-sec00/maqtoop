import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:maqtoop_merchant/main.dart';
import 'package:maqtoop_merchant/src/api.dart';
import 'package:maqtoop_merchant/src/controller.dart';

void main() {
  IntegrationTestWidgetsFlutterBinding.ensureInitialized();
  testWidgets('real merchant UI, PostgreSQL authorization and session expiry', (
    tester,
  ) async {
    const defined = String.fromEnvironment('MAQTOOP_TEST_RUNTIME');
    final path = Platform.environment['MAQTOOP_MERCHANT_RUNTIME'] ?? defined;
    expect(
      path.isNotEmpty,
      true,
      reason: 'Set private MAQTOOP_MERCHANT_RUNTIME for the isolated fixture.',
    );
    final runtime =
        jsonDecode(await File(path).readAsString()) as Map<String, dynamic>;
    final controller = MerchantController(
      MerchantApi(Uri.parse(runtime['apiUrl'] as String)),
      heartbeat: const Duration(days: 1),
    );
    final controlClient = HttpClient();
    Future<Map<String, dynamic>> control(
      String endpoint, {
      String method = 'POST',
    }) async {
      final req = await controlClient.openUrl(
        method,
        Uri.parse('${runtime['controlUrl']}$endpoint'),
      );
      req.headers.set('authorization', 'Bearer ${runtime['controlToken']}');
      final response = await req.close();
      expect(response.statusCode, 200, reason: 'Isolated test control failed.');
      return jsonDecode(await utf8.decoder.bind(response).join())
          as Map<String, dynamic>;
    }

    Future<void> waitFor(bool Function() ready) async {
      var reached = false;
      await tester.runAsync(() async {
        final deadline = DateTime.now().add(const Duration(seconds: 25));
        while (!ready()) {
          if (DateTime.now().isAfter(deadline)) {
            break;
          }
          await Future<void>.delayed(const Duration(milliseconds: 25));
        }
        reached = ready();
      });
      expect(
        reached,
        true,
        reason:
            'Native state timeout: signedIn=${controller.signedIn}, '
            'suspended=${controller.suspended}, busy=${controller.busy}, '
            'drafts=${controller.drafts.length}, detail=${controller.detail != null}, '
            'error=${controller.error}',
      );
      await tester.pumpAndSettle();
    }

    Future<void> enter(
      Map<String, dynamic> account, {
      bool wrong = false,
    }) async {
      await tester.enterText(
        find.byKey(const Key('loginName')),
        account['loginName'] as String,
      );
      await tester.enterText(
        find.byKey(const Key('password')),
        wrong ? 'incorrect-test-password' : account['password'] as String,
      );
      await tester.tap(find.byKey(const Key('signIn')));
      await waitFor(() => !controller.loginBusy && !controller.branchBusy);
    }

    try {
      await control('/reset');
      await tester.pumpWidget(MyApp(controller: controller));
      await tester.pumpAndSettle();
      await enter(runtime['merchant'] as Map<String, dynamic>, wrong: true);
      expect(controller.signedIn, false);
      expect(controller.error, isNotNull);
      await enter(runtime['customer'] as Map<String, dynamic>);
      expect(controller.signedIn, false);
      expect(controller.drafts, isEmpty);
      await enter(runtime['merchant'] as Map<String, dynamic>);
      expect(controller.signedIn, true);
      expect(controller.branches.map((b) => b.id), containsAll(['1', '2']));
      expect(controller.branches.map((b) => b.id), isNot(contains('3')));
      await tester.tap(find.byKey(const Key('branch-1')));
      await waitFor(() => !controller.listBusy && controller.drafts.isNotEmpty);
      expect(controller.drafts.length, 20);
      expect(
        controller.drafts.any((d) => d.id == runtime['foreignDraftId']),
        false,
      );
      final listScroll = find
          .descendant(
            of: find.byKey(const Key('draftList')),
            matching: find.byType(Scrollable),
          )
          .first;
      await tester.scrollUntilVisible(
        find.byKey(const Key('moreDrafts')),
        350,
        scrollable: listScroll,
      );
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.byKey(const Key('moreDrafts')));
      await tester.pumpAndSettle();
      expect(find.byKey(const Key('moreDrafts')).hitTestable(), findsOneWidget);
      await tester.tap(find.byKey(const Key('moreDrafts')));
      await waitFor(
        () => !controller.listBusy && controller.drafts.length > 20,
      );
      final own = controller.drafts.firstWhere(
        (d) => d.id == runtime['ownDraftId'],
      );
      // Return to the first actual UI row after paging.
      await tester.drag(
        find.byKey(const Key('draftList')),
        const Offset(0, 3000),
      );
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.byKey(Key('draft-${own.id}')));
      // Scrollable.ensureVisible changes the offset; lay out the new viewport
      // before deriving the tap position in the native window.
      await tester.pumpAndSettle();
      expect(find.byKey(Key('draft-${own.id}')).hitTestable(), findsOneWidget);
      await tester.tap(find.byKey(Key('draft-${own.id}')));
      await waitFor(() => !controller.detailBusy && controller.detail != null);
      expect(controller.images[runtime['assetId']], isNotEmpty);
      expect(find.byKey(Key('image-${runtime['assetId']}')), findsOneWidget);
      expect(find.text('شراء'), findsNothing);
      expect(find.text('اعتماد ونشر'), findsNothing);
      // Server revocation, not a fabricated client role, removes the visible private data.
      await control('/revoke-branch');
      await tester.runAsync(() async => controller.openDetail(own));
      await tester.pumpAndSettle();
      expect(controller.detail, isNull);
      expect(controller.images, isEmpty);
      expect(controller.drafts, isEmpty);
      await control('/grant-branch');
      await tester.runAsync(controller.refresh);
      await tester.pumpAndSettle();
      await tester.tap(find.byKey(const Key('branch-1')));
      await waitFor(() => !controller.listBusy && controller.drafts.isNotEmpty);
      // Shorten the real PostgreSQL session; the next HTTP response must be401.
      await control('/expire-session');
      await tester.tap(find.byKey(const Key('refresh')));
      await waitFor(() => !controller.signedIn);
      expect(controller.branches, isEmpty);
      expect(controller.drafts, isEmpty);
      expect(controller.images, isEmpty);
      expect(find.byKey(const Key('loginName')), findsOneWidget);
      await control('/reset');
      await enter(runtime['merchant'] as Map<String, dynamic>);
      expect(controller.signedIn, true);
      final invariants = await control('/invariants', method: 'GET');
      expect(invariants['publicationBlocked'], true);
      expect(invariants['stockMoneyUnchanged'], true);
      await tester.tap(find.byKey(const Key('logout')));
      await waitFor(() => !controller.signedIn);
      expect(controller.images, isEmpty);
    } finally {
      await tester.pumpWidget(const SizedBox.shrink());
      controller.dispose();
      controlClient.close(force: true);
    }
  });
}
