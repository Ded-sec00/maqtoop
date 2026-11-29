import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:maqtoop_admin/src/api.dart';
import 'package:maqtoop_admin/src/controller.dart';

class DropOnceApi extends AdminApi {
  DropOnceApi(super.uri, this.arm);
  final Future<void> Function(DecisionIntent) arm;
  final List<DecisionIntent> attempts = [];
  @override
  Future<DraftItem> decide(
    String token,
    String id,
    DecisionIntent intent,
  ) async {
    attempts.add(intent);
    if (attempts.length == 1) await arm(intent);
    return super.decide(token, id, intent);
  }
}

// This suite must use the isolated synthetic PostgreSQL runtime. No silent skips.
void main() {
  late Map<String, dynamic> runtime;
  late AdminApi api;
  late HttpClient controls;
  late Session admin;
  String id(int index) => (runtime['draftIds'] as List)[index] as String;
  Future<Session> login(String actor) {
    final account = runtime[actor] as Map;
    return api.login(
      account['loginName'] as String,
      account['password'] as String,
    );
  }

  Future<Map<String, dynamic>> control(String path, {bool get = false}) async {
    final request = await controls.openUrl(
      get ? 'GET' : 'POST',
      Uri.parse('${runtime['controlUrl']}$path'),
    );
    request.followRedirects = false;
    request.headers.set(
      HttpHeaders.authorizationHeader,
      'Bearer ${runtime['controlToken']}',
    );
    final response = await request.close().timeout(const Duration(seconds: 15));
    expect(
      response.statusCode,
      200,
      reason: 'Synthetic fixture control failed',
    );
    return Map<String, dynamic>.from(
      jsonDecode(await utf8.decoder.bind(response).join()) as Map,
    );
  }

  DecisionIntent intent(String key, {String decision = 'request_changes'}) =>
      DecisionIntent(
        decision: decision,
        reason: 'Synthetic native admin review',
        version: 2,
        revision: 1,
        key: key,
      );
  Matcher status(int value) =>
      isA<ApiException>().having((e) => e.status, 'HTTP status', value);
  Future<void> exactlyOnce(String draftId) async {
    final counts = await control('/counts?id=$draftId', get: true);
    expect(counts['review_decision'], 1);
    expect(counts['audit_event'], 1);
    expect(counts['request_result'], 1);
    expect(counts['stockMoneyUnchanged'], true);
  }

  setUp(() async {
    final file = Platform.environment['MAQTOOP_ADMIN_RUNTIME'];
    expect(
      file,
      isNotNull,
      reason: 'Start scripts/dev/admin-sandbox.mjs and provide its private runtime file',
    );
    runtime = Map<String, dynamic>.from(
      jsonDecode(await File(file!).readAsString()) as Map,
    );
    api = AdminApi(Uri.parse(runtime['apiUrl'] as String));
    controls = HttpClient()..connectionTimeout = const Duration(seconds: 10);
    await control('/reset');
    admin = await login('admin');
  });
  tearDown(() async {
    await control('/reset');
    api.close();
    controls.close(force: true);
  });

  test(
    'admin reads real queue, merchant options, detail and private history',
    () async {
      final merchants = await api.merchants(admin.token);
      expect(merchants.items.length, 2);
      expect((await api.branches(admin.token, '1')).items.length, 2);
      final first = await api.drafts(admin.token);
      expect(first.items.length, 20);
      expect(first.hasMore, true);
      final second = await api.drafts(admin.token, cursor: first.nextCursor);
      expect(second.items, isNotEmpty);
      expect(
        first.items
            .map((x) => x.id)
            .toSet()
            .intersection(second.items.map((x) => x.id).toSet()),
        isEmpty,
      );
      final draft = await api.detail(
        admin.token,
        runtime['ownDraftId'] as String,
      );
      expect(draft.content['supplyAmount'], '54000.25');
      expect(
        await api.image(admin.token, runtime['assetId'] as String),
        isNotEmpty,
      );
      expect(
        (await api.revisions(admin.token, draft.id)).items.single.revision,
        1,
      );
      expect((await api.revision(admin.token, draft.id, 1)).content, isNotNull);
      expect(
        (await api.compare(admin.token, draft.id, 1, 1))['changes'],
        isEmpty,
      );
      final invariants = await control('/invariants', get: true);
      expect(invariants['publicationBlocked'], true);
      expect(invariants['stockMoneyUnchanged'], true);
    },
  );

  test(
    'merchant and customer cannot access any protected admin catalog route',
    () async {
      for (final actor in ['merchant', 'customer']) {
        final user = await login(actor);
        final token = user.token, draftId = runtime['ownDraftId'] as String;
        for (final request in <Future<Object?> Function()>[
          () => api.merchants(token),
          () => api.branches(token, '1'),
          () => api.drafts(token),
          () => api.detail(token, draftId),
          () => api.image(token, runtime['assetId'] as String),
          () => api.revisions(token, draftId),
          () => api.revision(token, draftId, 1),
          () => api.compare(token, draftId, 1, 1),
          () => api.decide(token, draftId, intent('denied-$actor')),
        ]) {
          await expectLater(request(), throwsA(status(403)));
        }
      }
      expect(
        (await control(
          '/counts?id=${runtime['ownDraftId']}',
          get: true,
        ))['review_decision'],
        0,
      );
    },
  );

  test('real native controller saves review then purges expired session and private views', () async {
    final controller = AdminController(
      AdminApi(Uri.parse(runtime['apiUrl'] as String)),
      heartbeat: const Duration(days: 1),
    );
    addTearDown(controller.dispose);
    final account = runtime['admin'] as Map;
    await controller.login(
      account['loginName'] as String,
      account['password'] as String,
    );
    expect(controller.signedIn, true);
    await controller.openDetail(
      await api.detail(controller.session!.token, id(10)),
    );
    await controller.decide('request_changes', 'Synthetic controller review');
    expect(controller.detail?.state, 'changes_requested');
    expect(controller.pendingDecision, isNull);
    await exactlyOnce(id(10));
    await controller.openDetail(
      await api.detail(
        controller.session!.token,
        runtime['ownDraftId'] as String,
      ),
    );
    expect(controller.images, isNotEmpty);
    await control('/expire-session');
    await controller.loadDrafts();
    expect(controller.signedIn, false);
    expect(controller.detail, isNull);
    expect(controller.images, isEmpty);
    expect(controller.drafts, isEmpty);
  });

  test(
    'identical decision retries return one review, audit and stored result',
    () async {
      final attempt = intent('native-exact-once');
      final result = await api.decide(admin.token, id(5), attempt);
      final retry = await api.decide(admin.token, id(5), attempt);
      expect(result.state, 'changes_requested');
      expect(retry.version, result.version);
      expect(retry.reviews, result.reviews);
      await exactlyOnce(id(5));
    },
  );

  test(
    'two real admin reviewers race to one decision and one conflict',
    () async {
      final reviewer = await login('admin2');
      Future<int> outcome(String token, DecisionIntent attempt) async {
        try {
          await api.decide(token, id(6), attempt);
          return 200;
        } on ApiException catch (error) {
          return error.status ?? 0;
        }
      }

      final results = await Future.wait([
        outcome(admin.token, intent('native-race-a')),
        outcome(reviewer.token, intent('native-race-b', decision: 'reject')),
      ]);
      expect(results..sort(), [200, 409]);
      await exactlyOnce(id(6));
    },
  );

  for (final phase in ['before', 'after']) {
    test(
      'lost decision response $phase commit retries the identical intent once',
      () async {
        final draftId = id(phase == 'before' ? 7 : 8),
            key = 'native-lost-$phase';
        final attempt = intent(key, decision: 'reject');
        await control('/drop?key=$key&phase=$phase');
        await expectLater(
          api.decide(admin.token, draftId, attempt),
          throwsA(isA<ApiException>()),
        );
        final counts = await control('/counts?id=$draftId', get: true);
        expect(counts['review_decision'], phase == 'before' ? 0 : 1);
        expect(
          (await api.decide(admin.token, draftId, attempt)).state,
          'rejected',
        );
        await exactlyOnce(draftId);
      },
    );
  }

  test('session revoked during actual PostgreSQL lock wait yields 401 and no decision', () async {
    final draftId = id(9);
    await control('/lock?id=$draftId');
    final pending = api.decide(
      admin.token,
      draftId,
      intent('native-revoked-wait'),
    );
    // Attach the error handler before releasing the server's blocked request.
    final rejected = expectLater(pending, throwsA(status(401)));
    var waiting = false;
    for (var attempt = 0; attempt < 100; attempt++) {
      if ((await control('/waiting', get: true))['waiting'] > 0) {
        waiting = true;
        break;
      }
      await Future<void>.delayed(const Duration(milliseconds: 25));
    }
    expect(waiting, true, reason: 'Must observe a real PostgreSQL lock wait');
    await control('/revoke-session');
    await control('/unlock');
    await rejected;
    final counts = await control('/counts?id=$draftId', get: true);
    for (final table in ['review_decision', 'audit_event', 'request_result']) {
      expect(counts[table], 0);
    }
    expect(counts['stockMoneyUnchanged'], true);
    final invariants = await control('/invariants', get: true);
    expect(invariants['publicationBlocked'], true);
    expect(invariants['stockMoneyUnchanged'], true);
  });

  for (final phase in ['before', 'after']) {
    test(
      'actual controller recovers $phase commit loss using same immutable decision',
      () async {
        final client = DropOnceApi(
          Uri.parse(runtime['apiUrl'] as String),
          (attempt) => control('/drop?key=${attempt.key}&phase=$phase'),
        );
        final c = AdminController(client, heartbeat: const Duration(days: 1));
        addTearDown(c.dispose);
        final account = runtime['admin2'] as Map;
        await c.login(
          account['loginName'] as String,
          account['password'] as String,
        );
        final draftId = id(phase == 'before' ? 11 : 12);
        await c.openDetail(await client.detail(c.session!.token, draftId));
        await c.decide('reject', 'Synthetic lost-response review');
        expect(c.pendingDecision, isNotNull);
        expect(
          (await control('/counts?id=$draftId', get: true))['review_decision'],
          phase == 'before' ? 0 : 1,
        );
        final pending = c.pendingDecision!;
        await c.retryDecision();
        expect(c.pendingDecision, isNull);
        expect(c.detail?.state, 'rejected');
        expect(client.attempts.length, 2);
        expect(identical(client.attempts.first, pending), isTrue);
        expect(identical(client.attempts.last, pending), isTrue);
        await exactlyOnce(draftId);
      },
    );
  }
  test('actual two reviewer controllers expose one successful decision and one explicit conflict', () async {
    final a = AdminController(
      AdminApi(Uri.parse(runtime['apiUrl'] as String)),
      heartbeat: const Duration(days: 1),
    );
    final b = AdminController(
      AdminApi(Uri.parse(runtime['apiUrl'] as String)),
      heartbeat: const Duration(days: 1),
    );
    addTearDown(a.dispose);
    addTearDown(b.dispose);
    for (final row in [(a, 'admin'), (b, 'admin2')]) {
      final account = runtime[row.$2] as Map;
      await row.$1.login(
        account['loginName'] as String,
        account['password'] as String,
      );
      await row.$1.openDetail(
        await row.$1.api.detail(row.$1.session!.token, id(13)),
      );
    }
    await Future.wait([
      a.decide('reject', 'Reviewer A'),
      b.decide('request_changes', 'Reviewer B'),
    ]);
    expect([a, b].where((c) => c.conflict).length, 1);
    expect([a, b].where((c) => c.detail?.state != 'pending_review').length, 1);
    expect(a.pendingDecision, isNull);
    expect(b.pendingDecision, isNull);
    await exactlyOnce(id(13));
  });
}
