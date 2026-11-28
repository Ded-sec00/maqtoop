import 'dart:async';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:maqtoop_merchant/src/api.dart';
import 'package:maqtoop_merchant/src/controller.dart';

const branch = BranchOption(id: '1', label: 'الفرع 1');
const other = BranchOption(id: '2', label: 'الفرع 2');
const draft = DraftItem(
  id: 'draft-1',
  branchId: '1',
  state: 'draft',
  version: 1,
  revision: 1,
  content: {
    'suggestedTitle': 'Phone',
    'mediaAssetIds': ['image-1'],
  },
);

class FakeApi extends MerchantApi {
  FakeApi() : super(Uri.parse('http://localhost'));
  String role = 'merchant';
  Duration expiry = const Duration(hours: 1);
  bool failMe = false;
  Future<Map<String, dynamic>> Function(String)? check;
  Future<PageData<DraftItem>> Function(String, String)? list;
  Future<Uint8List> Function()? picture;
  @override
  Future<Session> login(String loginName, String password) async => Session(
    token: loginName,
    expiresAt: DateTime.now().add(expiry),
    loginName: loginName,
    role: role,
    accountId: loginName,
  );
  @override
  Future<Map<String, dynamic>> me(String token) async {
    if (check != null) return check!(token);
    if (failMe) {
      throw const ApiException(
        code: 'CONNECTION_FAILED',
        message: 'تعذر الاتصال',
      );
    }
    return {'role': role, 'accountId': token};
  }

  @override
  Future<PageData<BranchOption>> branches(
    String token, {
    String q = '',
    String? cursor,
  }) async => const PageData(items: [branch, other], hasMore: false);
  @override
  Future<PageData<DraftItem>> drafts(
    String token, {
    required String branchId,
    String q = '',
    String? state,
    String? cursor,
  }) =>
      list?.call(token, branchId) ??
      Future.value(
        PageData(items: branchId == '1' ? [draft] : [], hasMore: false),
      );
  @override
  Future<DraftItem> detail(String token, String id) async => draft;
  @override
  Future<Uint8List> image(String token, String assetId) =>
      picture?.call() ?? Future.value(Uint8List.fromList([1, 2, 3]));
  @override
  Future<void> logout(String token) async {}
}

class PagingApi extends FakeApi {
  @override
  Future<PageData<BranchOption>> branches(
    String token, {
    String q = '',
    String? cursor,
  }) async {
    if (q == 'match' && cursor == null) {
      return const PageData(
        items: [branch],
        hasMore: true,
        nextCursor: 'opaque',
      );
    }
    if (q == 'match' && cursor == 'opaque') {
      return const PageData(items: [other], hasMore: false);
    }
    return const PageData(items: [], hasMore: false);
  }

  @override
  Future<PageData<DraftItem>> drafts(
    String token, {
    required String branchId,
    String q = '',
    String? state,
    String? cursor,
  }) async {
    if (cursor == 'next+cursor/=') {
      return const PageData(
        items: [
          DraftItem(
            id: 'draft-2',
            branchId: '1',
            state: 'draft',
            version: 1,
            revision: 1,
            content: {'suggestedTitle': 'second'},
          ),
        ],
        hasMore: false,
      );
    }
    if (state == 'rejected') return const PageData(items: [], hasMore: false);
    return const PageData(
      items: [draft],
      hasMore: true,
      nextCursor: 'next+cursor/=',
    );
  }
}

void main() {
  test(
    'resume revalidates while previous heartbeat is still in flight',
    () async {
      final api = FakeApi();
      final c = MerchantController(
        api,
        heartbeat: const Duration(milliseconds: 20),
      );
      addTearDown(c.dispose);
      await c.login('a', 'password');
      await c.selectBranch(branch);
      final started = Completer<void>();
      final old = Completer<Map<String, dynamic>>();
      api.check = (token) {
        if (!started.isCompleted) {
          started.complete();
          return old.future;
        }
        return Future.value({'role': 'merchant', 'accountId': token});
      };
      await started.future.timeout(const Duration(seconds: 2));
      c.suspend();
      try {
        await c.resume();
        expect(c.branches.map((b) => b.id), ['1', '2']);
        expect(c.signedIn, true);
      } finally {
        old.complete({'role': 'admin', 'accountId': 'a'});
      }
      await Future<void>.delayed(Duration.zero);
      expect(c.signedIn, true);
      expect(c.branches.map((b) => b.id), ['1', '2']);
      expect(c.error, isNull);
    },
  );
  test(
    'refresh revalidates while previous heartbeat is still in flight',
    () async {
      final api = FakeApi();
      final c = MerchantController(
        api,
        heartbeat: const Duration(milliseconds: 20),
      );
      addTearDown(c.dispose);
      await c.login('a', 'password');
      final started = Completer<void>();
      final old = Completer<Map<String, dynamic>>();
      api.check = (token) {
        if (!started.isCompleted) {
          started.complete();
          return old.future;
        }
        return Future.value({'role': 'merchant', 'accountId': token});
      };
      await started.future.timeout(const Duration(seconds: 2));
      try {
        await c.refresh();
        expect(c.branches.map((b) => b.id), ['1', '2']);
      } finally {
        old.complete({'role': 'merchant', 'accountId': 'a'});
      }
      await Future<void>.delayed(Duration.zero);
      expect(c.branches.map((b) => b.id), ['1', '2']);
    },
  );
  test(
    'branch pagination retains search while draft filters reset cursor',
    () async {
      final c = MerchantController(PagingApi());
      addTearDown(c.dispose);
      await c.login('a', 'password');
      await c.loadBranches(q: 'match');
      await c.loadBranches(more: true);
      expect(c.branches.map((b) => b.id), ['1', '2']);
      await c.selectBranch(branch);
      await c.loadMoreDrafts();
      expect(c.drafts.map((d) => d.id), ['draft-1', 'draft-2']);
      await c.setStateFilter('rejected');
      expect(c.drafts, isEmpty);
      expect(c.draftCursor, isNull);
    },
  );
  test(
    'obsolete list error cannot overwrite current selection success',
    () async {
      final api = FakeApi();
      final c = MerchantController(api);
      addTearDown(c.dispose);
      await c.login('a', 'password');
      final late = Completer<PageData<DraftItem>>();
      api.list = (token, id) => id == '1'
          ? late.future
          : Future.value(const PageData(items: [], hasMore: false));
      final pending = c.selectBranch(branch);
      await c.selectBranch(other);
      late.completeError(
        const ApiException(code: 'TIMEOUT', message: 'طلب قديم'),
      );
      await pending;
      expect(c.error, isNull);
      expect(c.selectedBranch?.id, '2');
    },
  );
  test(
    'heartbeat removes visible data when merchant role is revoked',
    () async {
      final api = FakeApi();
      final c = MerchantController(
        api,
        heartbeat: const Duration(milliseconds: 20),
      );
      addTearDown(c.dispose);
      await c.login('a', 'password');
      await c.selectBranch(branch);
      await c.openDetail(draft);
      api.role = 'admin';
      await Future<void>.delayed(const Duration(milliseconds: 65));
      expect(c.signedIn, false);
      expect(c.images, isEmpty);
      expect(c.drafts, isEmpty);
    },
  );
  test('expiry also clears suspended session at the actual deadline', () async {
    final api = FakeApi()..expiry = const Duration(milliseconds: 70);
    final c = MerchantController(api);
    addTearDown(c.dispose);
    await c.login('a', 'password');
    expect(c.signedIn, true);
    c.suspend();
    await Future<void>.delayed(const Duration(milliseconds: 110));
    expect(c.signedIn, false);
  });
  test(
    'resume leaves protected content hidden if role revalidation fails',
    () async {
      final api = FakeApi();
      final c = MerchantController(api);
      addTearDown(c.dispose);
      await c.login('a', 'password');
      c.suspend();
      api.failMe = true;
      await c.resume();
      expect(c.branches, isEmpty);
    },
  );
  test('late private image cannot reopen closed detail', () async {
    final api = FakeApi();
    final c = MerchantController(api);
    addTearDown(c.dispose);
    await c.login('a', 'password');
    await c.selectBranch(branch);
    final bytes = Completer<Uint8List>();
    api.picture = () => bytes.future;
    final pending = c.openDetail(draft);
    await Future<void>.delayed(Duration.zero);
    c.closeDetail();
    bytes.complete(Uint8List.fromList([1, 2]));
    await pending;
    expect(c.detail, isNull);
    expect(c.images, isEmpty);
  });
  test('other role never exposes merchant protected content', () async {
    final api = FakeApi()..role = 'admin';
    final c = MerchantController(api);
    addTearDown(c.dispose);
    await c.login('a', 'password');
    expect(c.signedIn, false);
    expect(c.branches, isEmpty);
    expect(c.error, isNotNull);
  });
  test('branch change rejects delayed list from previous selection', () async {
    final api = FakeApi();
    final c = MerchantController(api);
    addTearDown(c.dispose);
    await c.login('a', 'password');
    final late = Completer<PageData<DraftItem>>();
    api.list = (token, id) => id == '1'
        ? late.future
        : Future.value(const PageData(items: [], hasMore: false));
    final pending = c.selectBranch(branch);
    await c.selectBranch(other);
    late.complete(const PageData(items: [draft], hasMore: false));
    await pending;
    expect(c.selectedBranch?.id, '2');
    expect(c.drafts, isEmpty);
  });
  test(
    'late 401 from old account cannot clear newly logged in session',
    () async {
      final api = FakeApi();
      final c = MerchantController(api);
      addTearDown(c.dispose);
      await c.login('old', 'password');
      final late = Completer<PageData<DraftItem>>();
      api.list = (token, id) => token == 'old'
          ? late.future
          : Future.value(const PageData(items: [], hasMore: false));
      final pending = c.selectBranch(branch);
      await c.login('new', 'password');
      late.completeError(
        const ApiException(
          status: 401,
          code: 'INVALID_SESSION',
          message: 'انتهت الجلسة',
        ),
      );
      await pending;
      expect(c.session?.loginName, 'new');
    },
  );
  test('403 clears all protected branch data and images', () async {
    final api = FakeApi();
    final c = MerchantController(api);
    addTearDown(c.dispose);
    await c.login('a', 'password');
    await c.selectBranch(branch);
    await c.openDetail(draft);
    expect(c.images, isNotEmpty);
    api.list = (token, id) => Future.error(
      const ApiException(
        status: 403,
        code: 'ACCESS_DENIED',
        message: 'لا صلاحية',
      ),
    );
    await c.searchDrafts('x');
    expect(c.drafts, isEmpty);
    expect(c.detail, isNull);
    expect(c.images, isEmpty);
    expect(c.selectedBranch, isNull);
    expect(c.signedIn, true);
  });
  test('expiry removes session and private images without request', () async {
    final api = FakeApi()..expiry = const Duration(milliseconds: 70);
    final c = MerchantController(api);
    addTearDown(c.dispose);
    await c.login('a', 'password');
    await c.selectBranch(branch);
    await c.openDetail(draft);
    await Future<void>.delayed(const Duration(milliseconds: 110));
    expect(c.signedIn, false);
    expect(c.images, isEmpty);
    expect(c.drafts, isEmpty);
  });
  test('suspend hides content and resume rejects changed role', () async {
    final api = FakeApi();
    final c = MerchantController(api);
    addTearDown(c.dispose);
    await c.login('a', 'password');
    await c.selectBranch(branch);
    await c.openDetail(draft);
    c.suspend();
    expect(c.images, isEmpty);
    expect(c.drafts, isEmpty);
    expect(c.branches, isEmpty);
    api.role = 'admin';
    await c.resume();
    expect(c.signedIn, false);
  });
}
