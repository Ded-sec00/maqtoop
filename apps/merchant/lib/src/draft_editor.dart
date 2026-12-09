import 'dart:convert';
import 'dart:math';

import 'package:flutter/foundation.dart';

import 'api.dart';
import 'controller.dart';

/// An intent survives ambiguous transport outcomes unchanged, in memory only.
class _Intent {
  _Intent(
    this.kind,
    this.key,
    this.body,
    this.id,
    this.version, {
    this.bytes,
    this.contentType,
  });
  final String kind, key;
  final Map<String, dynamic> body;
  final String? id, contentType;
  final int? version;
  final Uint8List? bytes;
}

class DraftEditorController extends ChangeNotifier {
  DraftEditorController({
    required this.owner,
    required this.branchId,
    DraftItem? initial,
  }) : _session = owner.session {
    _saved = initial;
    _content = initial == null
        ? {
            'branchId': branchId,
            'category': 'phone',
            'condition': 'new',
            'currency': 'YER',
            'description': '',
            'proposedWarranty': '',
            'mediaAssetIds': <String>[],
          }
        : _copy(initial.content);
    _content['branchId'] = branchId;
    _baseline = jsonEncode(_content);
    owner.addListener(_ownerChanged);
    if (!active || (initial != null && initial.branchId != branchId)) _purge();
  }
  final MerchantController owner;
  final String branchId;
  final Session? _session;
  bool _disposed = false, _purged = false, _busy = false, _conflict = false;
  int _generation = 0;
  Map<String, dynamic> _content = {};
  final Map<String, Uint8List> _images = {};
  DraftItem? _saved;
  String _baseline = '';
  String? _error;
  _Intent? _pending;
  Map<String, dynamic> get content => Map.unmodifiable(_copy(_content));
  Map<String, Uint8List> get images => Map.unmodifiable(_images);
  DraftItem? get saved => _saved;
  bool get active =>
      !_disposed &&
      !_purged &&
      _session != null &&
      identical(owner.session, _session) &&
      !owner.suspended &&
      owner.selectedBranch?.id == branchId &&
      _session.expiresAt.isAfter(DateTime.now());
  bool get busy => _busy;
  bool get conflict => _conflict;
  bool get hasPending => _pending != null;
  String? get error => _error;
  bool get writable =>
      active &&
      (_saved == null ||
          const [
            'draft',
            'changes_requested',
            'withdrawn',
          ].contains(_saved!.state));
  bool get dirty =>
      active && (_saved == null || jsonEncode(_content) != _baseline);
  bool get valid {
    if (!active) return false;
    for (final field in [
      'brand',
      'model',
      'color',
      'suggestedTitle',
      'description',
    ]) {
      final v = _content[field];
      if (v is! String ||
          v.trim().isEmpty ||
          v.length > (field == 'description' ? 4000 : 200)) {
        return false;
      }
    }
    for (final field in ['storageGb', 'ramGb', 'initialQuantity']) {
      final v = _content[field];
      if (v is! int || v < 1 || v > 999999999) return false;
    }
    final amount = _content['supplyAmount'];
    if (amount is! String ||
        !RegExp(r'^(0|[1-9][0-9]{0,17})(\.[0-9]{1,8})?$').hasMatch(amount) ||
        !RegExp('[1-9]').hasMatch(amount)) {
      return false;
    }
    return (_content['description'] ?? '').toString().length <= 4000 &&
        (_content['proposedWarranty'] ?? '').toString().length <= 2000 &&
        warrantyValidationError == null &&
        _ids.length <= 10;
  }

  List<Map<String, dynamic>> get warrantyOptions {
    final raw = _content['warrantyOptions'];
    if (raw is! List) return const [];
    return raw
        .whereType<Map>()
        .map((m) => Map<String, dynamic>.from(m))
        .toList(growable: false);
  }

  String? get warrantyValidationError {
    final raw = _content['warrantyOptions'];
    if (raw == null) return null;
    if (raw is! List || raw.length > 12) return 'الحد الأقصى 12 خيار ضمان.';
    for (var i = 0; i < raw.length; i++) {
      final item = raw[i];
      if (item is! Map) return 'تحقق من خيار الضمان ${i + 1}.';
      final duration = item['duration'];
      if (duration != null && (duration is! int || duration < 1 || duration > 9999)) {
        return 'أدخل مدة صحيحة بين 1 و9999 في خيار الضمان ${i + 1}.';
      }
      final unit = item['unit'];
      if (unit != null && !const ['day', 'month', 'year'].contains(unit)) {
        return 'وحدة المدة غير صالحة في خيار الضمان ${i + 1}.';
      }
      final gk = item['guarantorKind'];
      if (gk != null && !const ['manufacturer', 'agent', 'supplier', 'other'].contains(gk)) {
        return 'صفة الضامن غير صالحة في خيار الضمان ${i + 1}.';
      }
      for (final field in const ['coverage', 'exclusions', 'guarantorName', 'claimProcedure', 'startTerms', 'replacementTerms']) {
        final v = item[field];
        final limit = field == 'guarantorName' ? 200 : 2000;
        if (v != null && (v is! String || v.runes.length > limit)) {
          return 'يتجاوز الحقل $field الحد المسموح ($limit حرفًا) في الخيار ${i + 1}.';
        }
      }
    }
    return null;
  }

  void addWarrantyOption() {
    if (!_editable) return;
    final list = List<Map<String, dynamic>>.from(warrantyOptions);
    if (list.length >= 12) return;
    list.add(<String, dynamic>{});
    _content['warrantyOptions'] = list;
    _error = null;
    _notify();
  }

  void removeWarrantyOption(int index) {
    if (!_editable) return;
    final list = List<Map<String, dynamic>>.from(warrantyOptions);
    if (index < 0 || index >= list.length) return;
    list.removeAt(index);
    _content['warrantyOptions'] = list;
    _error = null;
    _notify();
  }

  void setWarrantyField(int index, String key, Object? value) {
    if (!_editable) return;
    final list = List<Map<String, dynamic>>.from(warrantyOptions);
    if (index < 0 || index >= list.length) return;
    final item = Map<String, dynamic>.from(list[index]);
    if (value == null || (value is String && value.trim().isEmpty)) {
      item.remove(key);
    } else {
      item[key] = value is String ? value : value;
    }
    list[index] = item;
    _content['warrantyOptions'] = list;
    _error = null;
    _notify();
  }

  bool get canSubmit =>
      writable &&
      valid &&
      _saved?.state == 'draft' &&
      !dirty &&
      !_busy &&
      !hasPending &&
      !_conflict &&
      !owner.nativeFileDialogOpen;
  List<String> get _ids =>
      List<String>.from(_content['mediaAssetIds'] ?? <String>[]);
  static Map<String, dynamic> _copy(Map<String, dynamic> x) =>
      Map<String, dynamic>.from(jsonDecode(jsonEncode(x)) as Map);
  void _notify() {
    if (!_disposed) notifyListeners();
  }

  void _ownerChanged() {
    if (!active) _purge();
  }

  void _purge() {
    _purged = true;
    _generation++;
    _content.clear();
    _images.clear();
    _saved = null;
    _pending = null;
    _busy = false;
    _conflict = false;
    _error = null;
    _notify();
  }

  bool get _editable =>
      writable &&
      !_busy &&
      !hasPending &&
      !_conflict &&
      !owner.nativeFileDialogOpen;
  void setField(String field, Object? value) {
    if (!_editable ||
        !const [
          'brand',
          'model',
          'color',
          'suggestedTitle',
          'description',
          'storageGb',
          'ramGb',
          'initialQuantity',
          'supplyAmount',
          'proposedWarranty',
        ].contains(field)) {
      return;
    }
    _content[field] = value;
    _error = null;
    _notify();
  }

  String _key() => List.generate(
    24,
    (_) => Random.secure().nextInt(256).toRadixString(16).padLeft(2, '0'),
  ).join();
  Future<void> save() async {
    if (!_editable || !valid || !dirty) return;
    await _start(
      _Intent('save', _key(), _copy(_content), _saved?.id, _saved?.version),
    );
  }

  Future<void> upload(Uint8List bytes, {required String contentType}) async {
    if (!_editable || _ids.length >= 10) return;
    if (!const ['image/png', 'image/jpeg'].contains(contentType) ||
        bytes.isEmpty ||
        bytes.length > 5 * 1024 * 1024) {
      _error = 'اختر صورة PNG أو JPEG حتى 5MiB.';
      _notify();
      return;
    }
    await _start(
      _Intent(
        'upload',
        _key(),
        {},
        null,
        null,
        bytes: Uint8List.fromList(bytes),
        contentType: contentType,
      ),
    );
  }

  Future<void> removeImage(String id) async {
    if (!_editable) return;
    _content['mediaAssetIds'] = _ids..remove(id);
    _images.remove(id);
    _notify();
  }

  Future<void> submit() async {
    if (!canSubmit) return;
    await _start(_Intent('submit', _key(), {}, _saved!.id, _saved!.version));
  }

  Future<void> withdraw() async {
    if (!active ||
        _busy ||
        hasPending ||
        _conflict ||
        owner.nativeFileDialogOpen ||
        _saved?.state != 'pending_review') {
      return;
    }
    await _start(_Intent('withdraw', _key(), {}, _saved!.id, _saved!.version));
  }

  Future<void> _start(_Intent intent) async {
    _pending = intent;
    await _execute(intent);
  }

  Future<void> retry() async {
    if (!active ||
        _busy ||
        _conflict ||
        _pending == null ||
        owner.nativeFileDialogOpen) {
      return;
    }
    await _execute(_pending!);
  }

  Future<void> _execute(_Intent intent) async {
    _busy = true;
    _error = null;
    final generation = _generation;
    _notify();
    bool current() => active && generation == _generation;
    try {
      if (intent.kind == 'upload') {
        final id = await owner.api.uploadImage(
          _session!.token,
          branchId,
          Uint8List.fromList(intent.bytes!),
          contentType: intent.contentType!,
          key: intent.key,
        );
        if (!current()) return;
        _content['mediaAssetIds'] = [..._ids, id];
        _images[id] = Uint8List.fromList(intent.bytes!).asUnmodifiableView();
      } else {
        final token = _session!.token;
        final DraftItem result;
        if (intent.kind == 'save') {
          result = intent.id == null
              ? await owner.api.createDraft(
                  token,
                  _copy(intent.body),
                  key: intent.key,
                )
              : await owner.api.updateDraft(
                  token,
                  intent.id!,
                  _copy(intent.body),
                  expectedVersion: intent.version!,
                  key: intent.key,
                );
        } else if (intent.kind == 'submit') {
          result = await owner.api.submitDraft(
            token,
            intent.id!,
            expectedVersion: intent.version!,
            key: intent.key,
          );
        } else {
          result = await owner.api.withdrawDraft(
            token,
            intent.id!,
            expectedVersion: intent.version!,
            key: intent.key,
          );
        }
        if (!current()) return;
        if (result.branchId != branchId ||
            (intent.id != null && result.id != intent.id)) {
          throw const ApiException(
            status: 403,
            code: 'SCOPE_MISMATCH',
            message: 'تعذر التحقق من صلاحية المسودة.',
          );
        }
        _accept(result);
      }
      _pending = null;
    } catch (e) {
      if (!current()) return;
      owner.handleEditorFailure(e, _session!);
      if (!current()) return;
      _error = e is ApiException
          ? e.message
          : 'تعذر إتمام الطلب. أعد المحاولة بنفس العملية.';
      final ambiguous =
          e is! ApiException || e.status == null || (e.status ?? 0) >= 500;
      if (!ambiguous) _pending = null;
      if (e is ApiException && e.status == 409) {
        _conflict = true;
        _pending = null;
      }
    } finally {
      if (current()) {
        _busy = false;
        _notify();
      }
    }
  }

  void _accept(DraftItem result) {
    _saved = result;
    _content = _copy(result.content)..['branchId'] = branchId;
    _baseline = jsonEncode(_content);
  }

  Future<void> reload() async {
    if (!active ||
        _busy ||
        hasPending ||
        _saved == null ||
        owner.nativeFileDialogOpen) {
      return;
    }
    _busy = true;
    final generation = _generation;
    _notify();
    try {
      final result = await owner.api.detail(_session!.token, _saved!.id);
      if (!active || generation != _generation) return;
      if (result.branchId != branchId || result.id != _saved!.id) {
        throw const ApiException(
          status: 403,
          code: 'SCOPE_MISMATCH',
          message: 'تعذر التحقق من المسودة.',
        );
      }
      _accept(result);
      _images.clear();
      _conflict = false;
      _error = null;
    } catch (e) {
      if (active && generation == _generation) {
        owner.handleEditorFailure(e, _session!);
        if (active) {
          _error = e is ApiException ? e.message : 'تعذر إعادة التحميل.';
        }
      }
    } finally {
      if (active && generation == _generation) {
        _busy = false;
        _notify();
      }
    }
    if (active) await loadImages();
  }

  Future<void> loadImages() async {
    if (!active) return;
    final generation = _generation;
    for (final id in _ids) {
      try {
        final bytes = await owner.api.image(_session!.token, id);
        if (!active || generation != _generation || !_ids.contains(id)) return;
        _images[id] = Uint8List.fromList(bytes).asUnmodifiableView();
        _notify();
      } catch (e) {
        if (!active || generation != _generation) return;
        owner.handleEditorFailure(e, _session!);
        if (active) {
          _error = e is ApiException ? e.message : 'تعذر تحميل الصورة.';
          _notify();
        }
        return;
      }
    }
  }

  @override
  void dispose() {
    owner.removeListener(_ownerChanged);
    _disposed = true;
    _purge();
    super.dispose();
  }
}
