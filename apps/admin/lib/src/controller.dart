import 'dart:async';
import 'dart:math';

import 'package:flutter/foundation.dart';

import 'api.dart';

/// Private in-memory review state; stale requests cannot restore cleared views.
class AdminController extends ChangeNotifier {
  AdminController(
    this._api, {
    Duration heartbeat = const Duration(seconds: 30),
  }) {
    _heartbeat = Timer.periodic(heartbeat, (_) => unawaited(_revalidate()));
  }
  final AdminApi _api;
  AdminApi get api => _api;
  Session? _session;
  Session? get session => _session;
  bool get signedIn => _session != null;
  Timer? _heartbeat, _expiry;
  bool _disposed = false;
  int _auth = 0,
      _view = 0,
      _merchantsRequest = 0,
      _branchesRequest = 0,
      _listRequest = 0,
      _historyRequest = 0;
  bool suspended = false,
      loginBusy = false,
      merchantBusy = false,
      branchBusy = false,
      listBusy = false,
      detailBusy = false,
      historyBusy = false,
      decisionBusy = false,
      conflict = false;
  bool get busy =>
      loginBusy ||
      merchantBusy ||
      branchBusy ||
      listBusy ||
      detailBusy ||
      historyBusy ||
      decisionBusy;
  String? error,
      notice,
      merchantCursor,
      branchCursor,
      draftCursor,
      revisionCursor;
  String query = '', _merchantQuery = '', _branchQuery = '';
  String? filterState;
  MerchantOption? selectedMerchant;
  BranchOption? selectedBranch;
  List<MerchantOption> _merchants = [];
  List<MerchantOption> get merchants => List.unmodifiable(_merchants);
  List<BranchOption> _branches = [];
  List<BranchOption> get branches => List.unmodifiable(_branches);
  List<DraftItem> _drafts = [];
  List<DraftItem> get drafts => List.unmodifiable(_drafts);
  List<RevisionItem> _revisions = [];
  List<RevisionItem> get revisions => List.unmodifiable(_revisions);
  DraftItem? detail;
  RevisionItem? revisionDetail;
  Map<String, dynamic>? comparison;
  final Map<String, Uint8List> _images = {};
  Map<String, Uint8List> get images => Map.unmodifiable(_images);
  DecisionIntent? pendingDecision;
  String? _pendingId;
  bool _active(int a) => !_disposed && a == _auth && signedIn && !suspended;
  bool _valid(int a, int v) => _active(a) && v == _view;
  void _notify() {
    if (!_disposed) notifyListeners();
  }

  bool _denied(Object e) =>
      e is ApiException && (e.status == 401 || e.status == 403);
  void _failure(Object e, int a) {
    if (_disposed || a != _auth) return;
    if (_denied(e)) {
      _clearSession(message: (e as ApiException).message);
      return;
    }
    error = e is ApiException ? e.message : 'تعذر إتمام الطلب. حاول مرة أخرى.';
    _notify();
  }

  void _clearDetail() {
    _view++;
    _historyRequest++;
    detail = null;
    revisionDetail = null;
    comparison = null;
    _images.clear();
    _revisions = [];
    revisionCursor = null;
    detailBusy = false;
    historyBusy = false;
    conflict = false;
    pendingDecision = null;
    _pendingId = null;
    decisionBusy = false;
  }

  void closeDetail() {
    if (pendingDecision != null || decisionBusy) return;
    _clearDetail();
    _notify();
  }

  void _clearProtected() {
    _clearDetail();
    _merchantsRequest++;
    _branchesRequest++;
    _listRequest++;
    _merchants = [];
    _branches = [];
    _drafts = [];
    selectedMerchant = null;
    selectedBranch = null;
    merchantCursor = null;
    branchCursor = null;
    draftCursor = null;
    query = '';
    _merchantQuery = '';
    _branchQuery = '';
    filterState = null;
    merchantBusy = false;
    branchBusy = false;
    listBusy = false;
    notice = null;
  }

  void _clearSession({String? message}) {
    _auth++;
    _expiry?.cancel();
    _session = null;
    loginBusy = false;
    _clearProtected();
    error = message;
    _notify();
  }

  void _armExpiry() {
    _expiry?.cancel();
    final a = _auth;
    final remaining = _session!.expiresAt.difference(DateTime.now());
    _expiry = Timer(remaining.isNegative ? Duration.zero : remaining, () {
      if (a == _auth) {
        _clearSession(message: 'انتهت الجلسة. سجل الدخول مجددًا.');
      }
    });
  }

  Future<void> login(String user, String password) async {
    _clearSession();
    suspended = false;
    final a = _auth;
    loginBusy = true;
    _notify();
    Session? candidate;
    try {
      candidate = await _api.login(user, password);
      if (_disposed || a != _auth || suspended) return;
      if (candidate.role != 'admin' ||
          !candidate.expiresAt.isAfter(DateTime.now())) {
        throw const ApiException(
          status: 401,
          code: 'ADMIN_REQUIRED',
          message: 'يلزم حساب إدارة نشط.',
        );
      }
      final me = await _api.me(candidate.token);
      if (_disposed || a != _auth || suspended) return;
      if (me['role'] != 'admin' || me['accountId'] != candidate.accountId) {
        throw const ApiException(
          status: 401,
          code: 'ADMIN_REQUIRED',
          message: 'يلزم حساب إدارة نشط.',
        );
      }
      _session = candidate;
      _armExpiry();
      await loadMerchants();
      if (_active(a)) await loadDrafts();
    } catch (e) {
      _failure(e, a);
    } finally {
      if (candidate != null && !identical(candidate, _session)) {
        unawaited(_api.logout(candidate.token).catchError((Object _) {}));
      }
      if (a == _auth && !_disposed) {
        loginBusy = false;
        _notify();
      }
    }
  }

  Future<void> loadMerchants({bool more = false, String q = ''}) async {
    if (!signedIn || suspended || (more && merchantCursor == null)) return;
    final a = _auth, r = ++_merchantsRequest;
    if (!more) {
      _merchantQuery = q;
      _merchants = [];
      merchantCursor = null;
    }
    merchantBusy = true;
    error = null;
    _notify();
    try {
      final page = await _api.merchants(
        _session!.token,
        q: _merchantQuery,
        cursor: more ? merchantCursor : null,
      );
      if (!_active(a) || r != _merchantsRequest) return;
      _merchants = {
        for (final i in _merchants) i.id: i,
        for (final i in page.items) i.id: i,
      }.values.toList();
      merchantCursor = page.hasMore ? page.nextCursor : null;
    } catch (e) {
      if (r == _merchantsRequest || _denied(e)) _failure(e, a);
    } finally {
      if (_active(a) && r == _merchantsRequest) {
        merchantBusy = false;
        _notify();
      }
    }
  }

  Future<void> loadBranches({bool more = false, String q = ''}) async {
    if (!signedIn ||
        suspended ||
        selectedMerchant == null ||
        (more && branchCursor == null)) {
      return;
    }
    final a = _auth, r = ++_branchesRequest, m = selectedMerchant!.id;
    if (!more) {
      _branchQuery = q;
      _branches = [];
      branchCursor = null;
    }
    branchBusy = true;
    error = null;
    _notify();
    try {
      final page = await _api.branches(
        _session!.token,
        m,
        q: _branchQuery,
        cursor: more ? branchCursor : null,
      );
      if (!_active(a) || r != _branchesRequest || selectedMerchant?.id != m) {
        return;
      }
      _branches = {
        for (final i in _branches) i.id: i,
        for (final i in page.items) i.id: i,
      }.values.toList();
      branchCursor = page.hasMore ? page.nextCursor : null;
    } catch (e) {
      if (r == _branchesRequest || _denied(e)) _failure(e, a);
    } finally {
      if (_active(a) && r == _branchesRequest) {
        branchBusy = false;
        _notify();
      }
    }
  }

  Future<void> selectMerchant(MerchantOption? merchant) async {
    if (!signedIn || suspended || pendingDecision != null || decisionBusy) {
      return;
    }
    selectedMerchant = merchant;
    final selection = ++_filterRequest, auth = _auth;
    _clearDetail();
    _listRequest++;
    _drafts = [];
    draftCursor = null;
    listBusy = false;
    selectedBranch = null;
    _branchesRequest++;
    _branches = [];
    branchCursor = null;
    _branchQuery = '';
    branchBusy = false;
    _notify();
    if (merchant != null) await loadBranches();
    if (_active(auth) && selection == _filterRequest) await loadDrafts();
  }

  int _filterRequest = 0;

  Future<void> selectBranch(BranchOption? branch) async {
    if (!signedIn || suspended || pendingDecision != null || decisionBusy) {
      return;
    }
    selectedBranch = branch;
    _filterRequest++;
    await loadDrafts();
  }

  Future<void> searchDrafts(String value) async {
    if (pendingDecision != null || decisionBusy) return;
    query = value;
    _filterRequest++;
    await loadDrafts();
  }

  Future<void> setStateFilter(String? value) async {
    if (pendingDecision != null || decisionBusy) return;
    filterState = value;
    _filterRequest++;
    await loadDrafts();
  }

  Future<void> loadMoreDrafts() => loadDrafts(more: true);
  Future<void> loadDrafts({bool more = false}) async {
    if (!signedIn ||
        suspended ||
        pendingDecision != null ||
        decisionBusy ||
        (more && draftCursor == null)) {
      return;
    }
    _clearDetail();
    final a = _auth, r = ++_listRequest;
    if (!more) {
      _drafts = [];
      draftCursor = null;
    }
    listBusy = true;
    error = null;
    _notify();
    try {
      final page = await _api.drafts(
        _session!.token,
        q: query,
        merchantId: selectedMerchant?.id,
        branchId: selectedBranch?.id,
        state: filterState,
        cursor: more ? draftCursor : null,
      );
      if (!_active(a) || r != _listRequest) return;
      _drafts = {
        for (final i in _drafts) i.id: i,
        for (final i in page.items) i.id: i,
      }.values.toList();
      draftCursor = page.hasMore ? page.nextCursor : null;
    } catch (e) {
      if (r == _listRequest || _denied(e)) _failure(e, a);
    } finally {
      if (_active(a) && r == _listRequest) {
        listBusy = false;
        _notify();
      }
    }
  }

  Future<void> openDraft(DraftItem item) => openDetail(item);
  Future<void> openDetail(DraftItem item) async {
    if (!signedIn || suspended || pendingDecision != null || decisionBusy) {
      return;
    }
    _clearDetail();
    await _readDetail(item.id);
  }

  Future<void> reloadDetail() async {
    if (!signedIn ||
        suspended ||
        pendingDecision != null ||
        decisionBusy ||
        detail == null) {
      return;
    }
    final id = detail!.id;
    _clearDetail();
    await _readDetail(id);
  }

  Future<void> _readDetail(String id) async {
    final a = _auth, v = _view, token = _session!.token;
    detailBusy = true;
    error = null;
    _notify();
    try {
      final result = await _api.detail(token, id);
      if (!_valid(a, v)) return;
      if (result.id != id) {
        throw const ApiException(
          status: 403,
          code: 'SCOPE_MISMATCH',
          message: 'تعذر التحقق من المسودة.',
        );
      }
      detail = result;
      _notify();
      await _loadImages(result.mediaIds, a, v);
      if (_valid(a, v)) await loadRevisions();
    } catch (e) {
      if (_valid(a, v) || _denied(e)) _failure(e, a);
    } finally {
      if (_valid(a, v)) {
        detailBusy = false;
        _notify();
      }
    }
  }

  Future<void> _loadImages(List<String> ids, int a, int v) async {
    final token = _session!.token;
    for (final id in ids) {
      if (_images.containsKey(id)) continue;
      final bytes = await _api.image(token, id);
      if (!_valid(a, v)) return;
      _images[id] = Uint8List.fromList(bytes).asUnmodifiableView();
      _notify();
    }
  }

  Future<void> loadRevisions({bool more = false}) async {
    if (!signedIn ||
        suspended ||
        detail == null ||
        (more && revisionCursor == null)) {
      return;
    }
    final a = _auth, v = _view, r = ++_historyRequest, id = detail!.id;
    historyBusy = true;
    if (!more) {
      _revisions = [];
      revisionCursor = null;
    }
    _notify();
    try {
      final page = await _api.revisions(
        _session!.token,
        id,
        cursor: more ? revisionCursor : null,
      );
      if (!_valid(a, v) || r != _historyRequest) return;
      _revisions = {
        for (final i in _revisions) i.revision: i,
        for (final i in page.items) i.revision: i,
      }.values.toList();
      revisionCursor = page.hasMore ? page.nextCursor : null;
    } catch (e) {
      if ((_valid(a, v) && r == _historyRequest) || _denied(e)) _failure(e, a);
    } finally {
      if (_valid(a, v) && r == _historyRequest) {
        historyBusy = false;
        _notify();
      }
    }
  }

  Future<void> openRevision(int number) async {
    if (!signedIn || suspended || detail == null) return;
    final a = _auth, v = _view, r = ++_historyRequest;
    historyBusy = true;
    revisionDetail = null;
    comparison = null;
    _notify();
    try {
      final result = await _api.revision(_session!.token, detail!.id, number);
      if (!_valid(a, v) || r != _historyRequest) return;
      revisionDetail = result;
      await _loadImages(result.mediaIds, a, v);
    } catch (e) {
      if ((_valid(a, v) && r == _historyRequest) || _denied(e)) _failure(e, a);
    } finally {
      if (_valid(a, v) && r == _historyRequest) {
        historyBusy = false;
        _notify();
      }
    }
  }

  Future<void> compare(int from, int to) async {
    if (!signedIn || suspended || detail == null) return;
    final a = _auth, v = _view, r = ++_historyRequest;
    historyBusy = true;
    comparison = null;
    revisionDetail = null;
    _notify();
    try {
      final result = await _api.compare(_session!.token, detail!.id, from, to);
      if (!_valid(a, v) || r != _historyRequest) return;
      comparison = result;
      final ids = <String>{};
      for (final side in ['from', 'to']) {
        final content = (result[side] as Map)['content'] as Map;
        ids.addAll(List<String>.from(content['mediaAssetIds'] ?? []));
      }
      await _loadImages(ids.toList(), a, v);
    } catch (e) {
      if ((_valid(a, v) && r == _historyRequest) || _denied(e)) _failure(e, a);
    } finally {
      if (_valid(a, v) && r == _historyRequest) {
        historyBusy = false;
        _notify();
      }
    }
  }

  Future<void> decide(String decision, String reason) async {
    if (!signedIn ||
        suspended ||
        decisionBusy ||
        pendingDecision != null ||
        conflict ||
        detail?.state != 'pending_review') {
      return;
    }
    if (!const ['request_changes', 'reject'].contains(decision) ||
        reason.trim().isEmpty ||
        reason.runes.length > 2000) {
      error = 'أدخل سببًا من 1 إلى 2000 حرف.';
      _notify();
      return;
    }
    final key = List.generate(
      24,
      (_) => Random.secure().nextInt(256).toRadixString(16).padLeft(2, '0'),
    ).join();
    pendingDecision = DecisionIntent(
      decision: decision,
      reason: reason,
      version: detail!.version,
      revision: detail!.revision,
      key: key,
    );
    _pendingId = detail!.id;
    await retryDecision();
  }

  Future<void> retryDecision() async {
    if (!signedIn || suspended || decisionBusy || pendingDecision == null) {
      return;
    }
    final a = _auth, v = _view, intent = pendingDecision!, id = _pendingId!;
    decisionBusy = true;
    error = null;
    notice = null;
    _notify();
    try {
      final result = await _api.decide(_session!.token, id, intent);
      if (!_valid(a, v)) return;
      pendingDecision = null;
      _pendingId = null;
      detail = result;
      notice = 'حُفظ قرار المراجعة.';
      final state = filterState ?? 'pending_review';
      _drafts = [
        for (final row in _drafts)
          if (row.id != result.id)
            row
          else if (state == 'all' || state == result.state)
            result,
      ];
      _images.clear();
      _revisions = [];
      revisionDetail = null;
      comparison = null;
      await _loadImages(result.mediaIds, a, v);
      if (_valid(a, v)) await loadRevisions();
    } catch (e) {
      if (_disposed || a != _auth) return;
      if (!_valid(a, v) && !_denied(e)) return;
      if (e is ApiException &&
          e.status != null &&
          e.status! >= 400 &&
          e.status! < 500) {
        pendingDecision = null;
        _pendingId = null;
        if (e.status == 409) {
          conflict = true;
          notice = 'تغيرت المسودة. أعد تحميلها وراجعها قبل قرار جديد.';
        }
      }
      _failure(e, a);
    } finally {
      if (_valid(a, v)) {
        decisionBusy = false;
        _notify();
      }
    }
  }

  Future<bool> _revalidate() async {
    if (!signedIn || suspended || _disposed) return false;
    final a = _auth;
    try {
      final me = await _api.me(_session!.token);
      if (!_active(a)) return false;
      if (me['role'] != 'admin' || me['accountId'] != _session!.accountId) {
        throw const ApiException(
          status: 401,
          code: 'INVALID_SESSION',
          message: 'لم تعد الجلسة مخولة.',
        );
      }
      return true;
    } catch (e) {
      _failure(e, a);
      return false;
    }
  }

  Future<void> refresh() async {
    if (!signedIn || suspended || pendingDecision != null || decisionBusy) {
      return;
    }
    if (await _revalidate()) {
      await loadMerchants();
      await loadDrafts();
    }
  }

  Future<void> logout() async {
    final token = _session?.token;
    _clearSession();
    if (token != null) {
      try {
        await _api.logout(token);
      } catch (_) {}
    }
  }

  void suspend() {
    _resumeRequest++;
    _resuming = false;
    if (suspended) {
      _auth++;
      if (signedIn) _armExpiry();
      _notify();
      return;
    }
    final intent = pendingDecision, id = _pendingId;
    suspended = true;
    _auth++;
    loginBusy = false;
    _clearProtected();
    pendingDecision = intent;
    _pendingId = id;
    if (signedIn) _armExpiry();
    _notify();
  }

  bool _resuming = false;
  int _resumeRequest = 0;
  Future<void> resume() async {
    if (!suspended || _resuming) return;
    if (!signedIn) {
      suspended = false;
      _notify();
      return;
    }
    if (!_session!.expiresAt.isAfter(DateTime.now())) {
      _clearSession(message: 'انتهت الجلسة. سجل الدخول مجددًا.');
      return;
    }
    final a = _auth, captured = _session!, request = ++_resumeRequest;
    _resuming = true;
    try {
      // Keep the private screen covered until the current server identity is verified.
      final me = await _api.me(captured.token);
      if (_disposed ||
          a != _auth ||
          request != _resumeRequest ||
          !identical(captured, _session)) {
        return;
      }
      if (me['role'] != 'admin' || me['accountId'] != captured.accountId) {
        throw const ApiException(
          status: 401,
          code: 'INVALID_SESSION',
          message: 'لم تعد الجلسة مخولة.',
        );
      }
      suspended = false;
      _armExpiry();
      _notify();
      if (pendingDecision != null) {
        await _readDetail(_pendingId!);
      } else {
        await loadMerchants();
        if (_active(a)) await loadDrafts();
      }
    } catch (e) {
      _failure(e, a);
    } finally {
      if (request == _resumeRequest) {
        _resuming = false;
        _notify();
      }
    }
  }

  @override
  void dispose() {
    _disposed = true;
    _auth++;
    _heartbeat?.cancel();
    _expiry?.cancel();
    _session = null;
    _clearProtected();
    _api.close();
    super.dispose();
  }
}
