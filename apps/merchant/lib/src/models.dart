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

class BranchOption {
  const BranchOption({required this.id, required this.label});
  final String id, label;
}

class PageData<T> {
  const PageData({required this.items, this.nextCursor, required this.hasMore});
  final List<T> items;
  final String? nextCursor;
  final bool hasMore;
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
  });
  final String id, branchId, state;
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
      List<String>.from(content['mediaAssetIds'] ?? const <String>[]);
}
