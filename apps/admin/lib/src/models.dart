class Session {
  const Session({
    required this.token,
    required this.expiresAt,
    required this.loginName,
    required this.role,
    required this.accountId,
  });
  final String token, loginName, role, accountId;
  final DateTime expiresAt;
}

class MerchantOption {
  const MerchantOption({required this.id, required this.label});
  final String id, label;
}

class BranchOption {
  const BranchOption({required this.id, required this.label});
  final String id, label;
}

class PageData<T> {
  const PageData({required this.items, required this.hasMore, this.nextCursor});
  final List<T> items;
  final bool hasMore;
  final String? nextCursor;
}

class DraftItem {
  const DraftItem({
    required this.id,
    required this.branchId,
    required this.state,
    required this.version,
    required this.revision,
    required this.content,
    this.reviews = const [],
    this.createdAt,
    this.merchantId,
    this.merchantName,
  });
  final String id, branchId, state;
  final String? merchantId, merchantName;
  final int version, revision;
  final Map<String, dynamic> content;
  final List<Map<String, dynamic>> reviews;
  final DateTime? createdAt;
  String get title =>
      (content['suggestedTitle'] ??
              '${content['brand'] ?? ''} ${content['model'] ?? ''}')
          .toString()
          .trim();
  List<String> get mediaIds =>
      List<String>.unmodifiable(content['mediaAssetIds'] ?? const <String>[]);
}

class RevisionItem {
  const RevisionItem({
    required this.revision,
    required this.createdAt,
    this.review,
    this.content,
  });
  final int revision;
  final DateTime createdAt;
  final Map<String, dynamic>? review, content;
  List<String> get mediaIds =>
      List<String>.unmodifiable(content?['mediaAssetIds'] ?? const <String>[]);
}

class DecisionIntent {
  const DecisionIntent({
    required this.decision,
    required this.reason,
    required this.version,
    required this.revision,
    required this.key,
  });
  final String decision, reason, key;
  final int version, revision;
  Map<String, dynamic> get body => {
    'decision': decision,
    'reason': reason,
    'expectedVersion': version,
    'expectedRevision': revision,
  };
}
