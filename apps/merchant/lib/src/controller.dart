import 'dart:async';

import 'package:flutter/foundation.dart';

import 'api.dart';

/// Memory-only state. Every asynchronous result is tied to its auth and view generation.
class MerchantController extends ChangeNotifier {
  MerchantController(
    this._api, {
    Duration heartbeat = const Duration(seconds: 30),
  }) {
    _heartbeat = Timer.periodic(heartbeat, (_) => unawaited(_revalidate()));
  }
  final MerchantApi _api;
  MerchantApi get api => _api;
  bool nativeFileDialogOpen = false;
  Session? _dialogSession;
  String? _dialogBranch;
  void handleEditorFailure(Object failure, Session captured) {
    if (identical(captured, _session)) _failure(failure, _auth);
  }

  Future<bool> revalidateEditingAccess() => _revalidate();
  bool beginNativeFileDialog() {
    if (_disposed ||
        !signedIn ||
        suspended ||
        busy ||
        selectedBranch == null ||
        nativeFileDialogOpen) {
      return false;
    }
    nativeFileDialogOpen = true;
    _dialogSession = _session;
    _dialogBranch = selectedBranch!.id;
    _notify();
    return true;
  }

  Future<bool> endNativeFileDialog() async {
    final captured = _dialogSession, branch = _dialogBranch;
    if (!nativeFileDialogOpen) return false;
    final verified = await revalidateEditingAccess();
    final accepted =
        verified &&
        identical(captured, _session) &&
        branch == selectedBranch?.id &&
        !suspended;
    nativeFileDialogOpen = false;
    _dialogSession = null;
    _dialogBranch = null;
    _notify();
    return accepted;
  }

  Timer? _heartbeat, _expiry;
  bool _disposed = false;
  int? _checkingAuth, _checkingScope;
  int _auth = 0,
      _scope = 0,
      _branchRequest = 0,
      _listRequest = 0,
      _detailRequest = 0;
  Session? _session;
  Session? get session => _session;
  int get scopeGeneration => _scope;
  bool get signedIn => _session != null;
  List<BranchOption> _branches = [];
  List<BranchOption> get branches => List.unmodifiable(_branches);
  List<DraftItem> _drafts = [];
  List<DraftItem> get drafts => List.unmodifiable(_drafts);
  BranchOption? selectedBranch;
  DraftItem? detail;
  final Map<String, Uint8List> _images = {};
  Map<String, Uint8List> get images => Map.unmodifiable(_images);
  String? error, branchCursor, draftCursor, filterState;
  String query = '';
  String _branchQuery = '';
  bool suspended = false,
      loginBusy = false,
      branchBusy = false,
      listBusy = false,
      detailBusy = false;
  bool get busy => loginBusy || branchBusy || listBusy || detailBusy;
  bool _active(int auth) =>
      !_disposed && auth == _auth && _session != null && !suspended;
  void _notify() {
    if (!_disposed) notifyListeners();
  }

  void closeDetail() {
    _detailRequest++;
    detail = null;
    _images.clear();
    detailBusy = false;
    _notify();
  }

  void _clearScope() {
    nativeFileDialogOpen = false;
    _dialogSession = null;
    _dialogBranch = null;
    _scope++;
    _listRequest++;
    _detailRequest++;
    _drafts = [];
    detail = null;
    _images.clear();
    selectedBranch = null;
    draftCursor = null;
    query = '';
    filterState = null;
    listBusy = false;
    detailBusy = false;
  }

  void _clearProtected() {
    _clearScope();
    _branchRequest++;
    _branches = [];
    branchCursor = null;
    _branchQuery = '';
    branchBusy = false;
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

  void _failure(Object failure, int auth) {
    if (_disposed || auth != _auth) return;
    if (failure is ApiException && failure.status == 401) {
      _clearSession(message: failure.message);
      return;
    }
    if (failure is ApiException && failure.status == 403) _clearProtected();
    error = failure is ApiException
        ? failure.message
        : 'تعذر إتمام الطلب. حاول مرة أخرى.';
    _notify();
  }

  bool _authorizationFailure(Object failure) =>
      failure is ApiException &&
      (failure.status == 401 || failure.status == 403);

  Future<void> login(String user, String pass) async {
    _clearSession();
    suspended = false;
    final auth = _auth;
    loginBusy = true;
    error = null;
    _notify();
    try {
      final result = await _api.login(user, pass);
      if (_disposed || auth != _auth || suspended) return;
      if (result.role != 'merchant' ||
          !result.expiresAt.isAfter(DateTime.now())) {
        unawaited(_api.logout(result.token).catchError((Object _) {}));
        throw const ApiException(
          status: 401,
          code: 'MERCHANT_REQUIRED',
          message: 'يلزم حساب تاجر نشط للدخول.',
        );
      }
      final current = await _api.me(result.token);
      if (_disposed || auth != _auth || suspended) return;
      if (current['role'] != 'merchant' ||
          current['accountId'] != result.accountId) {
        unawaited(_api.logout(result.token).catchError((Object _) {}));
        throw const ApiException(
          status: 401,
          code: 'MERCHANT_REQUIRED',
          message: 'يلزم حساب تاجر نشط للدخول.',
        );
      }
      _session = result;
      final remaining = result.expiresAt.difference(DateTime.now());
      if (remaining <= Duration.zero) {
        _clearSession(message: 'انتهت الجلسة. سجل الدخول مجددًا.');
        return;
      }
      _expiry = Timer(remaining, () {
        if (auth == _auth) {
          _clearSession(message: 'انتهت الجلسة. سجل الدخول مجددًا.');
        }
      });
      await loadBranches();
    } catch (e) {
      _failure(e, auth);
    } finally {
      if (!_disposed && auth == _auth) {
        loginBusy = false;
        _notify();
      }
    }
  }

  Future<void> loadBranches({bool more = false, String q = ''}) async {
    if (!signedIn || suspended || (more && branchCursor == null)) return;
    if (!more) _branchQuery = q;
    final search = _branchQuery;
    final auth = _auth, request = ++_branchRequest;
    final token = _session!.token, cursor = more ? branchCursor : null;
    branchBusy = true;
    error = null;
    if (!more) {
      _branches = [];
      branchCursor = null;
    }
    _notify();
    try {
      final page = await _api.branches(token, q: search, cursor: cursor);
      if (!_active(auth) || request != _branchRequest) return;
      final merged = <String, BranchOption>{
        for (final item in _branches) item.id: item,
        for (final item in page.items) item.id: item,
      };
      _branches = merged.values.toList();
      branchCursor = page.hasMore ? page.nextCursor : null;
    } catch (e) {
      if (request == _branchRequest || _authorizationFailure(e)) {
        _failure(e, auth);
      }
    } finally {
      if (_active(auth) && request == _branchRequest) {
        branchBusy = false;
        _notify();
      }
    }
  }

  Future<void> selectBranch(BranchOption branch) async {
    if (!signedIn || suspended || !_branches.any((x) => x.id == branch.id)) {
      return;
    }
    _clearScope();
    selectedBranch = branch;
    error = null;
    _notify();
    await _loadDrafts();
  }

  Future<void> searchDrafts(String value) async {
    query = value;
    await _loadDrafts();
  }

  Future<void> setStateFilter(String? value) async {
    filterState = value;
    await _loadDrafts();
  }

  Future<void> loadMoreDrafts() => _loadDrafts(more: true);
  Future<void> _loadDrafts({bool more = false}) async {
    if (!signedIn ||
        suspended ||
        selectedBranch == null ||
        (more && draftCursor == null)) {
      return;
    }
    final auth = _auth, scope = _scope, request = ++_listRequest;
    final branch = selectedBranch!.id,
        token = _session!.token,
        cursor = more ? draftCursor : null;
    closeDetail();
    if (!more) {
      _drafts = [];
      draftCursor = null;
    }
    listBusy = true;
    error = null;
    _notify();
    try {
      final page = await _api.drafts(
        token,
        branchId: branch,
        q: query,
        state: filterState,
        cursor: cursor,
      );
      if (!_active(auth) || scope != _scope || request != _listRequest) return;
      if (page.items.any((x) => x.branchId != branch)) {
        throw const ApiException(
          status: 403,
          code: 'SCOPE_MISMATCH',
          message: 'تعذر التحقق من صلاحية الفرع.',
        );
      }
      final merged = <String, DraftItem>{
        for (final item in _drafts) item.id: item,
        for (final item in page.items) item.id: item,
      };
      _drafts = merged.values.toList();
      draftCursor = page.hasMore ? page.nextCursor : null;
    } catch (e) {
      if ((scope == _scope && request == _listRequest) ||
          _authorizationFailure(e)) {
        _failure(e, auth);
      }
    } finally {
      if (_active(auth) && scope == _scope && request == _listRequest) {
        listBusy = false;
        _notify();
      }
    }
  }

  Future<void> openDetail(DraftItem item) async {
    if (!signedIn ||
        suspended ||
        item.branchId != selectedBranch?.id ||
        !_drafts.any((x) => x.id == item.id)) {
      return;
    }
    closeDetail();
    final auth = _auth,
        scope = _scope,
        request = _detailRequest,
        token = _session!.token;
    detailBusy = true;
    error = null;
    _notify();
    bool valid() =>
        _active(auth) && scope == _scope && request == _detailRequest;
    try {
      final result = await _api.detail(token, item.id);
      if (!valid()) return;
      if (result.id != item.id || result.branchId != selectedBranch?.id) {
        throw const ApiException(
          status: 403,
          code: 'SCOPE_MISMATCH',
          message: 'تعذر التحقق من صلاحية المسودة.',
        );
      }
      detail = result;
      _notify();
      for (final id in result.mediaIds) {
        final bytes = await _api.image(token, id);
        if (!valid()) return;
        _images[id] = bytes;
        _notify();
      }
    } catch (e) {
      if (valid() ||
          (e is ApiException && (e.status == 401 || e.status == 403))) {
        _failure(e, auth);
      }
    } finally {
      if (valid()) {
        detailBusy = false;
        _notify();
      }
    }
  }

  Future<void> refresh() async {
    if (!signedIn || suspended) return;
    _clearProtected();
    error = null;
    _notify();
    final auth = _auth;
    final verified = await _revalidate();
    if (verified && _active(auth)) await loadBranches();
  }

  Future<bool> _revalidate() async {
    if (!signedIn ||
        suspended ||
        _disposed ||
        (_checkingAuth == _auth && _checkingScope == _scope)) {
      return false;
    }
    final auth = _auth,
        scope = _scope,
        token = _session!.token,
        account = _session!.accountId;
    _checkingAuth = auth;
    _checkingScope = scope;
    try {
      final current = await _api.me(token);
      if (!_active(auth)) return false;
      if (current['role'] != 'merchant' || current['accountId'] != account) {
        throw const ApiException(
          status: 401,
          code: 'INVALID_SESSION',
          message: 'لم تعد الجلسة مخولة. سجل الدخول مجددًا.',
        );
      }
      final selected = selectedBranch?.id;
      if (selected != null) {
        String? cursor;
        final seen = <String>{};
        var found = false;
        do {
          final page = await _api.branches(token, cursor: cursor);
          if (!_active(auth) || scope != _scope) return false;
          if (page.items.any((b) => b.id == selected)) {
            found = true;
            break;
          }
          cursor = page.hasMore ? page.nextCursor : null;
          if (cursor != null && !seen.add(cursor)) {
            throw const ApiException(
              code: 'INVALID_RESPONSE',
              message: 'تعذر تحديث صلاحيات الفروع.',
            );
          }
        } while (cursor != null);
        if (!found) {
          throw const ApiException(
            status: 403,
            code: 'ACCESS_DENIED',
            message: 'تم سحب صلاحية الفرع. حدّث قائمة الفروع.',
          );
        }
      } else {
        await _api.branches(token);
      }
      return _active(auth) && scope == _scope;
    } catch (e) {
      if (scope == _scope || _authorizationFailure(e)) {
        _failure(e, auth);
      }
      return false;
    } finally {
      if (_checkingAuth == auth && _checkingScope == scope) {
        _checkingAuth = null;
        _checkingScope = null;
      }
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
    if (suspended) return;
    suspended = true;
    _auth++;
    final auth = _auth;
    _expiry?.cancel();
    if (_session != null) {
      final remaining = _session!.expiresAt.difference(DateTime.now());
      _expiry = Timer(remaining.isNegative ? Duration.zero : remaining, () {
        if (auth == _auth) {
          _clearSession(message: 'انتهت الجلسة. سجل الدخول مجددًا.');
        }
      });
    }
    loginBusy = false;
    _clearProtected();
    _notify();
  }

  Future<void> resume() async {
    if (!suspended) return;
    suspended = false;
    _notify();
    if (_session != null) {
      if (!_session!.expiresAt.isAfter(DateTime.now())) {
        _clearSession(message: 'انتهت الجلسة. سجل الدخول مجددًا.');
        return;
      }
      final auth = _auth;
      _expiry?.cancel();
      _expiry = Timer(_session!.expiresAt.difference(DateTime.now()), () {
        if (auth == _auth) {
          _clearSession(message: 'انتهت الجلسة. سجل الدخول مجددًا.');
        }
      });
      await refresh();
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
