import 'dart:async';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:maqtoop_admin/src/api.dart';

const draft = DraftItem(
  id: 'd1',
  branchId: '1',
  state: 'pending_review',
  version: 3,
  revision: 2,
  content: {
    'suggestedTitle': 'Phone',
    'mediaAssetIds': ['m1'],
  },
);

class FakeApi extends AdminApi {
  FakeApi() : super(Uri.parse('http://localhost'));
  String role = 'admin';
  Duration expiry = const Duration(hours: 1);
  Future<Map<String, dynamic>> Function()? check;
  Future<PageData<DraftItem>> Function()? list;
  Future<DraftItem> Function()? getDetail;
  Future<Uint8List> Function()? picture;
  Future<DraftItem> Function(DecisionIntent)? decisionCall;
  @override
  Future<Session> login(String user, String password) async => Session(
    token: user,
    expiresAt: DateTime.now().add(expiry),
    loginName: user,
    role: role,
    accountId: user,
  );
  @override
  Future<Map<String, dynamic>> me(String token) async =>
      check != null ? await check!() : {'role': role, 'accountId': token};
  @override
  Future<void> logout(String token) async {}
  @override
  Future<PageData<MerchantOption>> merchants(
    String token, {
    String q = '',
    String? cursor,
  }) async => const PageData(
    items: [
      MerchantOption(id: '1', label: 'Shop'),
      MerchantOption(id: '2', label: 'Other'),
    ],
    hasMore: false,
  );
  @override
  Future<PageData<BranchOption>> branches(
    String token,
    String merchantId, {
    String q = '',
    String? cursor,
  }) async => const PageData(
    items: [BranchOption(id: '1', label: 'Branch')],
    hasMore: false,
  );
  @override
  Future<PageData<DraftItem>> drafts(
    String token, {
    String q = '',
    String? merchantId,
    String? branchId,
    String? state,
    String? cursor,
  }) =>
      list?.call() ??
      Future.value(const PageData(items: [draft], hasMore: false));
  @override
  Future<DraftItem> detail(String token, String id) =>
      getDetail?.call() ?? Future.value(draft);
  @override
  Future<Uint8List> image(String token, String id) =>
      picture?.call() ?? Future.value(Uint8List.fromList([1, 2, 3]));
  @override
  Future<PageData<RevisionItem>> revisions(
    String token,
    String id, {
    String? cursor,
  }) async => const PageData(items: [], hasMore: false);
  @override
  Future<DraftItem> decide(String token, String id, DecisionIntent intent) =>
      decisionCall?.call(intent) ?? Future.value(draft);
}
