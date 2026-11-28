import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:maqtoop_merchant/src/api.dart';
import 'package:maqtoop_merchant/src/controller.dart';

/// Explicitly opt in to the synthetic, isolated PostgreSQL fixture. The private
/// runtime file and its credentials are never copied into the repository/logs.
void main() {
  final runtimePath = Platform.environment['MAQTOOP_MERCHANT_RUNTIME'];
  test(
    'native client reads real PostgreSQL API and purges revoked scope',
    () async {
      final runtime = Map<String, dynamic>.from(
        jsonDecode(await File(runtimePath!).readAsString()) as Map,
      );
      final api = MerchantApi(Uri.parse(runtime['apiUrl'] as String));
      final controller = MerchantController(
        api,
        heartbeat: const Duration(days: 1),
      );
      final controlClient = HttpClient()
        ..connectionTimeout = const Duration(seconds: 10);
      Future<Map<String, dynamic>> control(
        String path, {
        String method = 'POST',
      }) async {
        final request = await controlClient.openUrl(
          method,
          Uri.parse('${runtime['controlUrl']}$path'),
        );
        request.followRedirects = false;
        request.headers.set(
          HttpHeaders.authorizationHeader,
          'Bearer ${runtime['controlToken']}',
        );
        final response = await request.close().timeout(
          const Duration(seconds: 15),
        );
        expect(
          response.statusCode,
          200,
          reason: 'Isolated fixture control must succeed.',
        );
        return Map<String, dynamic>.from(
          jsonDecode(await utf8.decoder.bind(response).join()) as Map,
        );
      }

      Future<void> login(String key) async {
        final account = runtime[key] as Map;
        await controller.login(
          account['loginName'] as String,
          account['password'] as String,
        );
      }

      try {
        await control('/reset');
        final merchant = runtime['merchant'] as Map;
        await expectLater(
          api.login(merchant['loginName'] as String, 'incorrect-test-password'),
          throwsA(isA<ApiException>().having((e) => e.status, 'status', 401)),
        );
        await login('customer');
        expect(controller.signedIn, false);
        expect(controller.branches, isEmpty);
        await login('merchant');
        expect(controller.signedIn, true);
        expect(controller.error, isNull);
        expect(
          controller.branches.map((b) => b.id),
          containsAll([runtime['branchId'], runtime['secondBranchId']]),
        );
        expect(
          controller.branches.map((b) => b.id),
          isNot(contains(runtime['foreignBranchId'])),
        );
        final token = controller.session!.token;
        final branch = controller.branches.singleWhere(
          (b) => b.id == runtime['branchId'],
        );
        await controller.selectBranch(branch);
        expect(controller.drafts.length, 20);
        expect(controller.draftCursor, isNotNull);
        await controller.loadMoreDrafts();
        expect(controller.drafts.length, greaterThan(20));
        expect(
          controller.drafts.any((d) => d.id == runtime['foreignDraftId']),
          false,
        );
        final own = controller.drafts.singleWhere(
          (d) => d.id == runtime['ownDraftId'],
        );
        await controller.openDetail(own);
        expect(controller.detail?.id, own.id);
        final png = controller.images[runtime['assetId']];
        expect(png, isNotNull);
        expect(png!.take(8), [137, 80, 78, 71, 13, 10, 26, 10]);
        await expectLater(
          api.detail(token, runtime['foreignDraftId'] as String),
          throwsA(isA<ApiException>().having((e) => e.status, 'status', 403)),
        );
        await expectLater(
          api.drafts(token, branchId: runtime['foreignBranchId'] as String),
          throwsA(isA<ApiException>().having((e) => e.status, 'status', 403)),
        );
        await controller.searchDrafts(own.content['brand'] as String);
        expect(controller.drafts, isNotEmpty);
        await controller.setStateFilter(own.state);
        expect(controller.drafts.every((d) => d.state == own.state), true);
        await controller.searchDrafts('');
        final refreshedOwn = controller.drafts.singleWhere(
          (d) => d.id == own.id,
        );
        await controller.openDetail(refreshedOwn);
        expect(controller.images, isNotEmpty);
        await control('/revoke-branch');
        await controller.openDetail(refreshedOwn);
        expect(controller.signedIn, true);
        expect(controller.error, isNotNull);
        expect(controller.drafts, isEmpty);
        expect(controller.detail, isNull);
        expect(controller.images, isEmpty);
        expect(controller.selectedBranch, isNull);
        await control('/grant-branch');
        await controller.refresh();
        expect(controller.branches.map((b) => b.id), contains(branch.id));
        await controller.selectBranch(
          controller.branches.singleWhere((b) => b.id == branch.id),
        );
        expect(controller.drafts, isNotEmpty);
        await control('/expire-session');
        await controller.refresh();
        expect(controller.signedIn, false);
        expect(controller.branches, isEmpty);
        expect(controller.drafts, isEmpty);
        expect(controller.images, isEmpty);
        await control('/reset');
        await login('merchant');
        expect(controller.signedIn, true);
        final invariants = await control('/invariants', method: 'GET');
        expect(invariants['publicationBlocked'], true);
        expect(invariants['stockMoneyUnchanged'], true);
        await controller.logout();
        expect(controller.signedIn, false);
      } finally {
        try {
          await control('/reset');
        } finally {
          controller.dispose();
          controlClient.close(force: true);
        }
      }
    },
    skip: runtimePath == null || runtimePath.isEmpty,
    timeout: const Timeout(Duration(minutes: 2)),
  );
}
