import 'dart:async';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:maqtoop_admin/src/api.dart';
import 'package:maqtoop_admin/src/controller.dart';

import 'test_support.dart';

class WaitingBranchApi extends FakeApi {
  final response = Completer<PageData<BranchOption>>();
  @override
  Future<PageData<BranchOption>> branches(
    String token,
    String merchantId, {
    String q = '',
    String? cursor,
  }) => response.future;
}

void main() {
  test(
    'late old-session denial cannot erase a new-session ambiguous decision',
    () async {
      final api = FakeApi();
      final c = AdminController(api, heartbeat: const Duration(days: 1));
      addTearDown(c.dispose);
      await c.login('admin', 'p');
      await c.openDetail(c.drafts.first);
      final old = Completer<DraftItem>();
      api.decisionCall = (_) => old.future;
      final waiting = c.decide('reject', 'Old session');
      await c.logout();
      await c.login('admin-new', 'p');
      await c.openDetail(c.drafts.first);
      api.decisionCall = (_) async =>
          throw const ApiException(code: 'TIMEOUT', message: 'lost');
      await c.decide('request_changes', 'New session');
      final pending = c.pendingDecision;
      expect(pending, isNotNull);
      old.completeError(
        const ApiException(
          status: 401,
          code: 'INVALID_SESSION',
          message: 'old',
        ),
      );
      await waiting;
      expect(identical(c.pendingDecision, pending), isTrue);
      expect(c.session?.loginName, 'admin-new');
    },
  );
  test(
    'merchant filter immediately clears old review while branch options wait',
    () async {
      final api = WaitingBranchApi();
      final c = AdminController(api, heartbeat: const Duration(days: 1));
      addTearDown(c.dispose);
      await c.login('admin', 'p');
      await c.openDetail(c.drafts.first);
      final changing = c.selectMerchant(c.merchants.last);
      expect(c.detail, isNull);
      expect(c.drafts, isEmpty);
      expect(c.images, isEmpty);
      api.response.complete(const PageData(items: [], hasMore: false));
      await changing;
    },
  );
  test(
    'another inactive event invalidates a pending resume verification',
    () async {
      final api = FakeApi();
      final c = AdminController(api, heartbeat: const Duration(days: 1));
      addTearDown(c.dispose);
      await c.login('admin', 'p');
      c.suspend();
      final check = Completer<Map<String, dynamic>>();
      api.check = () => check.future;
      final resuming = c.resume();
      c.suspend();
      check.complete({'role': 'admin', 'accountId': 'admin'});
      await resuming;
      expect(c.suspended, isTrue);
      expect(c.drafts, isEmpty);
      expect(c.detail, isNull);
    },
  );
  test(
    'failed resume verification keeps private pending intent covered',
    () async {
      final api = FakeApi();
      final c = AdminController(api, heartbeat: const Duration(days: 1));
      addTearDown(c.dispose);
      await c.login('admin', 'p');
      await c.openDetail(c.drafts.first);
      api.decisionCall = (_) async =>
          throw const ApiException(code: 'CONNECTION_FAILED', message: 'lost');
      await c.decide('reject', 'Missing image');
      c.suspend();
      api.check = () async =>
          throw const ApiException(code: 'TIMEOUT', message: 'offline');
      await c.resume();
      expect(c.suspended, isTrue);
      expect(c.detail, isNull);
      expect(c.pendingDecision, isNotNull);
    },
  );
  late FakeApi api;
  late AdminController c;
  setUp(() {
    api = FakeApi();
    c = AdminController(api, heartbeat: const Duration(days: 1));
  });
  tearDown(() => c.dispose());
  Future<void> ready() async {
    await c.login('admin', 'pass');
    await c.openDetail(c.drafts.first);
  }

  test('successful review removes the row from pending queue without closing current result', () async {
    await ready();
    api.decisionCall = (_) async => const DraftItem(
      id: 'd1',
      branchId: '1',
      state: 'changes_requested',
      version: 4,
      revision: 2,
      content: {},
    );
    await c.decide('request_changes', 'Add clearer images');
    expect(c.drafts, isEmpty);
    expect(c.detail?.state, 'changes_requested');
  });

  test('reject non-admin before loading protected data', () async {
    api.role = 'merchant';
    await c.login('x', 'x');
    expect(c.signedIn, isFalse);
    expect(c.drafts, isEmpty);
  });
  test('purge all protected state on 403', () async {
    await ready();
    api.list = () async => throw const ApiException(
      status: 403,
      code: 'ACCESS_DENIED',
      message: 'denied',
    );
    await c.loadDrafts();
    expect(c.signedIn, isFalse);
    expect(c.detail, isNull);
    expect(c.images, isEmpty);
    expect(c.merchants, isEmpty);
  });
  test(
    'late list response cannot restore prior filter or signed-out state',
    () async {
      await c.login('admin', 'x');
      final old = Completer<PageData<DraftItem>>();
      api.list = () => old.future;
      final waiting = c.searchDrafts('old');
      api.list = () async => const PageData(items: [], hasMore: false);
      await c.searchDrafts('new');
      old.complete(const PageData(items: [draft], hasMore: false));
      await waiting;
      expect(c.drafts, isEmpty);
      expect(c.query, 'new');
    },
  );
  test('late private picture after logout cannot repopulate cache', () async {
    await c.login('admin', 'x');
    final old = Completer<Uint8List>();
    api.picture = () => old.future;
    final waiting = c.openDetail(c.drafts.first);
    await Future<void>.delayed(Duration.zero);
    await c.logout();
    old.complete(Uint8List.fromList([9]));
    await waiting;
    expect(c.images, isEmpty);
    expect(c.detail, isNull);
  });
  test(
    'ambiguous decision freezes intent and retry preserves exact key and body',
    () async {
      await ready();
      final intents = <DecisionIntent>[];
      api.decisionCall = (i) async {
        intents.add(i);
        if (intents.length == 1) {
          throw const ApiException(code: 'CONNECTION_FAILED', message: 'lost');
        }
        return draft;
      };
      await c.decide('reject', 'reason');
      expect(c.pendingDecision, isNotNull);
      await c.decide('request_changes', 'changed');
      expect(intents.length, 1);
      await c.retryDecision();
      expect(intents.length, 2);
      expect(identical(intents[0], intents[1]), isTrue);
      expect(intents[1].version, 3);
      expect(intents[1].revision, 2);
      expect(intents[1].reason, 'reason');
      expect(c.pendingDecision, isNull);
    },
  );
  test('409 requires explicit reload before another decision', () async {
    await ready();
    int calls = 0;
    api.decisionCall = (i) async {
      calls++;
      throw const ApiException(
        status: 409,
        code: 'CATALOG_VERSION_CONFLICT',
        message: 'conflict',
      );
    };
    await c.decide('reject', 'reason');
    expect(c.conflict, isTrue);
    await c.decide('reject', 'reason');
    expect(calls, 1);
    await c.reloadDetail();
    expect(c.conflict, isFalse);
  });
  test(
    'invalid decisions and empty/overlong reasons do not reach API',
    () async {
      await ready();
      var calls = 0;
      api.decisionCall = (i) async {
        calls++;
        return draft;
      };
      await c.decide('approve', 'reason');
      await c.decide('reject', ' ');
      await c.decide('reject', 'x' * 2001);
      expect(calls, 0);
    },
  );
  test(
    'suspension clears data and failed revalidation never reloads it',
    () async {
      await ready();
      c.suspend();
      expect(c.images, isEmpty);
      expect(c.detail, isNull);
      api.check = () async => throw const ApiException(
        status: 401,
        code: 'INVALID_SESSION',
        message: 'expired',
      );
      await c.resume();
      expect(c.signedIn, isFalse);
      expect(c.drafts, isEmpty);
    },
  );
  test('merchant selection resets branch and draft cursor', () async {
    await c.login('admin', 'x');
    await c.selectMerchant(c.merchants.first);
    await c.selectBranch(c.branches.first);
    await c.selectMerchant(c.merchants.last);
    expect(c.selectedBranch, isNull);
    expect(c.draftCursor, isNull);
  });
  test('ambiguous decision retains stable retry through suspend and successful resume', () async {
    await ready();
    final seen = <DecisionIntent>[];
    api.decisionCall = (i) async {
      seen.add(i);
      if (seen.length == 1) {
        throw const ApiException(code: 'TIMEOUT', message: 'lost');
      }
      return draft;
    };
    await c.decide('reject', 'reason');
    final original = c.pendingDecision;
    c.suspend();
    expect(c.images, isEmpty);
    await c.resume();
    expect(c.pendingDecision, same(original));
    await c.retryDecision();
    expect(seen.length, 2);
    expect(seen.last, same(original));
    expect(c.pendingDecision, isNull);
  });
  test('image views cannot mutate retained private bytes', () async {
    await ready();
    expect(() => c.images['m1']![0] = 8, throwsUnsupportedError);
    expect(c.images['m1']![0], 1);
  });
  test(
    'late detail across logout and new login cannot replace new view',
    () async {
      await c.login('admin', 'x');
      final old = Completer<DraftItem>();
      api.getDetail = () => old.future;
      final waiting = c.openDetail(c.drafts.first);
      await c.logout();
      api.getDetail = null;
      await c.login('new-admin', 'x');
      await c.openDetail(c.drafts.first);
      old.complete(
        const DraftItem(
          id: 'old',
          branchId: '1',
          state: 'pending_review',
          version: 1,
          revision: 1,
          content: {},
        ),
      );
      await waiting;
      expect(c.session!.accountId, 'new-admin');
      expect(c.detail!.id, 'd1');
    },
  );
  test('expired session purges data locally', () async {
    api.expiry = const Duration(milliseconds: 50);
    await ready();
    await Future<void>.delayed(const Duration(milliseconds: 70));
    expect(c.signedIn, isFalse);
    expect(c.images, isEmpty);
  });
}
