part of 'app.dart';

class _MerchantRevisionHistory extends StatefulWidget {
  const _MerchantRevisionHistory({
    super.key,
    required this.controller,
    required this.draft,
  });
  final MerchantController controller;
  final DraftItem draft;

  @override
  State<_MerchantRevisionHistory> createState() =>
      _MerchantRevisionHistoryState();
}

class _MerchantRevisionHistoryState extends State<_MerchantRevisionHistory> {
  final _revisions = <MerchantRevision>[];
  List<MerchantRevisionChange>? _changes;
  String? _cursor, _error;
  int? _from, _to;
  bool _loading = false;

  @override
  void initState() {
    super.initState();
    unawaited(_load());
  }

  Future<void> _read<T>(
    Future<T> Function(Session) request,
    void Function(T) accept,
  ) async {
    final controller = widget.controller;
    final session = controller.session;
    final scope = controller.scopeGeneration;
    bool current() =>
        mounted &&
        !controller.suspended &&
        identical(controller.session, session) &&
        controller.scopeGeneration == scope &&
        controller.detail?.id == widget.draft.id &&
        controller.selectedBranch?.id == widget.draft.branchId;
    if (session == null || !current() || _loading) return;
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final result = await request(session);
      if (current()) setState(() => accept(result));
    } catch (error) {
      if (!current()) return;
      if (error is ApiException &&
          (error.status == 401 || error.status == 403)) {
        controller.handleEditorFailure(error, session);
      } else {
        setState(
          () => _error = error is ApiException
              ? error.message
              : 'تعذر قراءة سجل النسخ.',
        );
      }
    } finally {
      if (current()) setState(() => _loading = false);
    }
  }

  Future<void> _load({bool more = false}) => _read(
    (session) => widget.controller.api.revisions(
      session.token,
      widget.draft.id,
      cursor: more ? _cursor : null,
    ),
    (PageData<MerchantRevision> page) {
      if (!more) _revisions.clear();
      _revisions.addAll(page.items);
      _cursor = page.hasMore ? page.nextCursor : null;
      if (_revisions.isNotEmpty) {
        _from ??= _revisions.first.number;
        _to ??= _revisions.last.number;
      }
    },
  );

  Future<void> _compare() {
    final from = _from, to = _to;
    if (from == null || to == null) return Future.value();
    return _read(
      (session) => widget.controller.api.compareRevisions(
        session.token,
        widget.draft.id,
        from,
        to,
      ),
      (List<MerchantRevisionChange> changes) => _changes = changes,
    );
  }

  String _value(Object? value) => switch (value) {
    null => 'غير مسجل',
    Map() || List() => const JsonEncoder.withIndent('  ').convert(value),
    _ => value.toString(),
  };

  Widget _selector(String label, int? value, ValueChanged<int?> update) =>
      DropdownButtonFormField<int>(
        initialValue: value,
        isExpanded: true,
        decoration: InputDecoration(labelText: label),
        items: [
          for (final revision in _revisions)
            DropdownMenuItem(
              value: revision.number,
              child: Text('النسخة ${revision.number}'),
            ),
        ],
        onChanged: _loading
            ? null
            : (selection) => setState(() {
                update(selection);
                _changes = null;
              }),
      );

  @override
  Widget build(BuildContext context) => ListView(
    key: const Key('merchant-revision-history'),
    padding: const EdgeInsets.only(bottom: 16),
    children: [
      Text(
        'سجل النسخ والمقارنة',
        style: Theme.of(context).textTheme.titleLarge,
      ),
      Text(widget.draft.title),
      if (_error case final error?) ...[
        _Notice(error, error: true),
        if (_revisions.isEmpty)
          TextButton(onPressed: _load, child: const Text('إعادة تحميل السجل')),
      ],
      if (_loading) const LinearProgressIndicator(),
      for (final revision in _revisions)
        ListTile(
          title: Text('النسخة ${revision.number}'),
          subtitle: Text(
            [
              MaterialLocalizations.of(context)
                  .formatMediumDate(revision.createdAt.toLocal()),
              ?revision.reason,
            ].join('\n'),
          ),
        ),
      if (_cursor != null)
        TextButton(
          onPressed: _loading ? null : () => _load(more: true),
          child: const Text('المزيد من النسخ'),
        ),
      if (_revisions.isNotEmpty) ...[
        _selector('من النسخة', _from, (n) => _from = n),
        const SizedBox(height: 8),
        _selector('إلى النسخة', _to, (n) => _to = n),
        const SizedBox(height: 8),
        FilledButton(
          onPressed: _loading ? null : _compare,
          child: const Text('قارن النسختين'),
        ),
      ],
      if (_changes case final changes?)
        if (changes.isEmpty)
          const _Notice('لا توجد فروق بين النسختين.')
        else
          for (final change in changes)
            Card(
              child: Padding(
                padding: const EdgeInsets.all(12),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text(
                      _fieldLabels[change.field] ?? change.field,
                      style: const TextStyle(fontWeight: FontWeight.bold),
                    ),
                    _Info('قبل', _value(change.before)),
                    _Info('بعد', _value(change.after)),
                  ],
                ),
              ),
            ),
    ],
  );
}

const _fieldLabels = {
  'brand': 'الماركة',
  'model': 'الموديل',
  'color': 'اللون',
  'storageGb': 'سعة التخزين',
  'ramGb': 'الذاكرة',
  'suggestedTitle': 'عنوان المنتج',
  'description': 'الوصف',
  'supplyAmount': 'سعر التوريد',
  'initialQuantity': 'الكمية',
  'mediaAssetIds': 'الصور',
  'warrantyOptions': 'خيارات الضمان',
};
