import 'dart:async';
import 'dart:typed_data';

import 'package:file_selector/file_selector.dart';
import 'package:material_ui/material_ui.dart';

import 'draft_editor.dart';

const _red = Color(0xffe60022);
const _maxImageSize = 5 * 1024 * 1024;

/// Bytes only: local filenames and paths never enter draft content or requests.
class PickedDraftImage {
  PickedDraftImage(Uint8List bytes, this.contentType)
    : bytes = Uint8List.fromList(bytes).asUnmodifiableView();
  final Uint8List bytes;
  final String contentType;
}

class DraftEditorPanel extends StatefulWidget {
  const DraftEditorPanel({
    super.key,
    required this.editor,
    required this.onClose,
    this.pickImage,
    this.openMerchantPage,
  });
  final DraftEditorController editor;
  final VoidCallback onClose;
  final Future<PickedDraftImage?> Function()? pickImage;
  final ValueChanged<String>? openMerchantPage;
  @override
  State<DraftEditorPanel> createState() => _DraftEditorPanelState();
}

class _DraftEditorPanelState extends State<DraftEditorPanel> {
  final _form = GlobalKey<FormState>();
  final _text = <String, TextEditingController>{};
  bool _picking = false;
  String? _pickerError;
  DraftEditorController get e => widget.editor;
  static const _labels = <String, String>{
    'brand': 'الماركة',
    'model': 'الموديل',
    'storageGb': 'السعة (GB)',
    'ramGb': 'الذاكرة (GB)',
    'color': 'اللون',
    'suggestedTitle': 'عنوان المنتج المقترح',
    'description': 'وصف المنتج',
    'supplyAmount': 'سعر التوريد المقترح (ر.ي)',
    'initialQuantity': 'الكمية المقترحة',
    'proposedWarranty': 'وصف ضمان التاجر المقترح — غير معتمد',
  };
  @override
  void initState() {
    super.initState();
    for (final name in _labels.keys) {
      _text[name] = TextEditingController(text: '${e.content[name] ?? ''}');
    }
    e.addListener(_changed);
    unawaited(e.loadImages());
  }

  void _changed() {
    if (!mounted) return;
    for (final entry in _text.entries) {
      final value = e.active ? '${e.content[entry.key] ?? ''}' : '';
      if (entry.value.text != value) entry.value.text = value;
    }
    setState(() {});
  }

  Future<void> _save() async {
    if (!_form.currentState!.validate()) return;
    final editor = e;
    await editor.save();
    if (mounted &&
        editor.active &&
        editor.saved != null &&
        !editor.dirty &&
        editor.error == null) {
      widget.openMerchantPage?.call('M36');
    }
  }

  @override
  void dispose() {
    e.removeListener(_changed);
    for (final c in _text.values) {
      c.clear();
      c.dispose();
    }
    super.dispose();
  }

  bool get _editable =>
      e.active &&
      e.writable &&
      !e.busy &&
      !e.hasPending &&
      !e.conflict &&
      !_picking;

  String? _validate(String name, String? raw) {
    final value = raw ?? '';
    if (['brand', 'model', 'color', 'suggestedTitle'].contains(name)) {
      return value.trim().isEmpty || value.length > 200
          ? 'أدخل نصًا من 1 إلى 200 حرف.'
          : null;
    }
    if (['storageGb', 'ramGb', 'initialQuantity'].contains(name)) {
      return !RegExp(r'^[0-9]{1,9}$').hasMatch(value) || int.parse(value) == 0
          ? 'أدخل عددًا صحيحًا موجبًا حتى 9 خانات.'
          : null;
    }
    if (name == 'supplyAmount') {
      return !RegExp(r'^(0|[1-9][0-9]{0,17})(\.[0-9]{1,8})?$')
                  .hasMatch(value) ||
              !RegExp(r'[1-9]').hasMatch(value)
          ? 'أدخل سعرًا موجبًا حتى 18 خانة و8 خانات عشرية.'
          : null;
    }
    if (name == 'description') {
      return value.trim().isEmpty || value.length > 4000
          ? 'أدخل وصفًا من 1 إلى 4000 حرف.'
          : null;
    }
    const limit = 2000;
    return value.length > limit ? 'الحد الأقصى $limit حرف.' : null;
  }

  Widget _buildWarrantySection() {
    final opts = e.warrantyOptions;
    return Container(
      margin: const EdgeInsets.only(bottom: 18),
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: Colors.white,
        border: Border.all(color: const Color(0xffe4e5e9)),
        borderRadius: BorderRadius.circular(10),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              const Expanded(
                child: Text(
                  'خيارات الضمان المهيكلة (حتى 12 خيارًا)',
                  style: TextStyle(fontSize: 16, fontWeight: FontWeight.bold),
                ),
              ),
              OutlinedButton.icon(
                key: const Key('editor-warranty-add'),
                onPressed: _editable && opts.length < 12
                    ? e.addWarrantyOption
                    : null,
                icon: const Icon(Icons.add),
                label: const Text('إضافة خيار'),
              ),
            ],
          ),
          if (e.warrantyValidationError != null)
            Padding(
              padding: const EdgeInsets.only(top: 8),
              child: Text(
                e.warrantyValidationError!,
                style: const TextStyle(color: _red),
              ),
            ),
          for (var i = 0; i < opts.length; i++) ...[
            const Divider(height: 24),
            Row(
              children: [
                Expanded(
                  child: Text(
                    'خيار الضمان ${i + 1}',
                    style: const TextStyle(fontWeight: FontWeight.w600),
                  ),
                ),
                TextButton(
                  key: Key('editor-warranty-remove-$i'),
                  onPressed: _editable ? () => e.removeWarrantyOption(i) : null,
                  child: const Text('حذف'),
                ),
              ],
            ),
            TextFormField(
              key: Key('editor-warranty-duration-$i'),
              initialValue: '${opts[i]['duration'] ?? ''}',
              enabled: _editable,
              keyboardType: TextInputType.number,
              decoration: const InputDecoration(
                labelText: 'مدة الضمان (1..9999)',
                border: OutlineInputBorder(),
              ),
              onChanged: (v) =>
                  e.setWarrantyField(i, 'duration', int.tryParse(v.trim())),
            ),
            const SizedBox(height: 10),
            DropdownButtonFormField<String>(
              key: Key('editor-warranty-unit-$i'),
              initialValue:
                  const ['day', 'month', 'year'].contains(opts[i]['unit'])
                  ? opts[i]['unit'] as String
                  : '',
              decoration: const InputDecoration(
                labelText: 'وحدة المدة',
                border: OutlineInputBorder(),
              ),
              items: const [
                DropdownMenuItem(value: '', child: Text('غير محددة')),
                DropdownMenuItem(value: 'day', child: Text('يوم')),
                DropdownMenuItem(value: 'month', child: Text('شهر')),
                DropdownMenuItem(value: 'year', child: Text('سنة')),
              ],
              onChanged: _editable
                  ? (v) => e.setWarrantyField(i, 'unit', v)
                  : null,
            ),
            const SizedBox(height: 10),
            DropdownButtonFormField<String>(
              key: Key('editor-warranty-guarantor-kind-$i'),
              initialValue:
                  const [
                    'manufacturer',
                    'agent',
                    'supplier',
                    'other',
                  ].contains(opts[i]['guarantorKind'])
                  ? opts[i]['guarantorKind'] as String
                  : '',
              decoration: const InputDecoration(
                labelText: 'صفة الضامن',
                border: OutlineInputBorder(),
              ),
              items: const [
                DropdownMenuItem(value: '', child: Text('غير محددة')),
                DropdownMenuItem(
                  value: 'manufacturer',
                  child: Text('الشركة المصنّعة'),
                ),
                DropdownMenuItem(value: 'agent', child: Text('وكيل')),
                DropdownMenuItem(value: 'supplier', child: Text('مورّد')),
                DropdownMenuItem(value: 'other', child: Text('جهة أخرى')),
              ],
              onChanged: _editable
                  ? (v) => e.setWarrantyField(i, 'guarantorKind', v)
                  : null,
            ),
            const SizedBox(height: 10),
            for (final pair in const [
              ['guarantorName', 'اسم الجهة الضامنة الفعلي'],
              ['coverage', 'ما يشمله الضمان'],
              ['exclusions', 'الاستثناءات'],
              ['claimProcedure', 'إجراءات المطالبة والأدلة عبر مقطوب'],
              ['startTerms', 'شرط بدء المدة'],
              ['replacementTerms', 'شروط الجهاز البديل'],
            ]) ...[
              TextFormField(
                key: Key('editor-warranty-${pair[0]}-$i'),
                initialValue: '${opts[i][pair[0]] ?? ''}',
                enabled: _editable,
                maxLines: pair[0] == 'guarantorName' ? 1 : 2,
                decoration: InputDecoration(
                  labelText: pair[1],
                  border: const OutlineInputBorder(),
                ),
                onChanged: (v) => e.setWarrantyField(i, pair[0], v),
              ),
              const SizedBox(height: 10),
            ],
          ],
        ],
      ),
    );
  }

  Widget _field(String name) => Padding(
    padding: const EdgeInsets.only(bottom: 16),
    child: TextFormField(
      key: Key('editor-$name'),
      controller: _text[name],
      enabled: _editable,
      maxLines: name == 'description' || name == 'proposedWarranty' ? 3 : 1,
      keyboardType: ['storageGb', 'ramGb', 'initialQuantity'].contains(name)
          ? TextInputType.number
          : name == 'supplyAmount'
          ? const TextInputType.numberWithOptions(decimal: true)
          : TextInputType.text,
      decoration: InputDecoration(
        labelText: _labels[name],
        alignLabelWithHint: true,
        border: const OutlineInputBorder(),
      ),
      validator: (value) => _validate(name, value),
      onChanged: (value) => e.setField(
        name,
        ['storageGb', 'ramGb', 'initialQuantity'].contains(name)
            ? int.tryParse(value) ?? value
            : value,
      ),
    ),
  );
  Future<PickedDraftImage?> _nativePick() async {
    final file = await openFile(
      acceptedTypeGroups: [
        const XTypeGroup(
          label: 'PNG / JPEG',
          extensions: ['png', 'jpg', 'jpeg'],
        ),
      ],
    );
    if (file == null) return null;
    final length = await file.length();
    if (length <= 0 || length > _maxImageSize) throw const FormatException();
    // Bound the read even when the selected file changes after length().
    final builder = BytesBuilder(copy: false);
    await for (final chunk in file.openRead()) {
      if (builder.length + chunk.length > _maxImageSize) {
        throw const FormatException();
      }
      builder.add(chunk);
    }
    final bytes = builder.takeBytes();
    final type = _imageType(bytes);
    if (type == null) throw const FormatException();
    return PickedDraftImage(bytes, type);
  }

  String? _imageType(Uint8List b) {
    if (b.length >= 8 &&
        b[0] == 137 &&
        b[1] == 80 &&
        b[2] == 78 &&
        b[3] == 71 &&
        b[4] == 13 &&
        b[5] == 10 &&
        b[6] == 26 &&
        b[7] == 10) {
      return 'image/png';
    }
    if (b.length >= 3 && b[0] == 255 && b[1] == 216 && b[2] == 255) {
      return 'image/jpeg';
    }
    return null;
  }

  Future<void> _pick() async {
    if (!_editable || !e.owner.beginNativeFileDialog()) return;
    setState(() {
      _picking = true;
      _pickerError = null;
    });
    PickedDraftImage? selected;
    bool failed = false;
    try {
      selected = await (widget.pickImage?.call() ?? _nativePick());
    } catch (_) {
      failed = true;
    }
    final authorized = await e.owner.endNativeFileDialog();
    if (!mounted) return;
    setState(() {
      _picking = false;
    });
    if (!authorized || !e.active) return;
    if (failed ||
        (selected != null &&
            (selected.bytes.isEmpty ||
                selected.bytes.length > _maxImageSize ||
                _imageType(selected.bytes) != selected.contentType))) {
      setState(() {
        _pickerError = 'اختر صورة PNG أو JPEG بحجم لا يتجاوز 5 MiB.';
      });
      return;
    }
    if (selected != null && _editable) {
      await e.upload(selected.bytes, contentType: selected.contentType);
    }
  }

  Future<void> _reload() async {
    final discard = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('إعادة تحميل المسودة؟'),
        content: const Text(
          'سيتم تجاهل التعديلات المحلية وعرض آخر نسخة محفوظة.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: const Text('إلغاء'),
          ),
          FilledButton(
            key: const Key('editor-confirm-reload'),
            onPressed: () => Navigator.pop(context, true),
            child: const Text('تجاهل التعديلات وإعادة التحميل'),
          ),
        ],
      ),
    );
    if (discard == true && mounted && e.active) await e.reload();
  }

  Widget _notice(String text) => Container(
    width: double.infinity,
    margin: const EdgeInsets.only(bottom: 16),
    padding: const EdgeInsets.all(14),
    decoration: BoxDecoration(
      color: const Color(0xfffff6df),
      borderRadius: BorderRadius.circular(8),
    ),
    child: Text(text),
  );
  @override
  Widget build(BuildContext context) {
    if (!e.active) {
      return Center(
        child: TextButton(
          key: const Key('editor-close'),
          onPressed: widget.onClose,
          child: const Text('العودة إلى المسودات'),
        ),
      );
    }
    if (_picking) {
      return const Center(
        child: Text(
          'اختيار صورة خاصة — يجري التحقق من الصلاحية قبل إظهار البيانات.',
        ),
      );
    }
    final ids = List<String>.from(e.content['mediaAssetIds'] ?? const []);
    return Directionality(
      textDirection: TextDirection.rtl,
      child: Column(
        children: [
          Padding(
            padding: const EdgeInsets.all(16),
            child: Row(
              children: [
                Expanded(
                  child: Text(
                    e.saved == null ? 'مسودة جوال جديدة' : 'تعديل المسودة',
                    style: const TextStyle(
                      color: _red,
                      fontSize: 22,
                      fontWeight: FontWeight.bold,
                    ),
                  ),
                ),
                IconButton(
                  key: const Key('editor-close'),
                  tooltip: 'العودة إلى المسودات',
                  onPressed: e.busy || e.hasPending ? null : widget.onClose,
                  icon: const Icon(Icons.close),
                ),
              ],
            ),
          ),
          Expanded(
            child: SingleChildScrollView(
              padding: const EdgeInsets.fromLTRB(16, 0, 16, 24),
              child: Align(
                alignment: Alignment.topCenter,
                child: ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 900),
                  child: Form(
                    key: _form,
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        _notice(
                          'جوال جديد • ريال يمني (YER)\nمسودة ومراجعة داخلية فقط؛ النشر والبيع متوقفان.',
                        ),
                        if (!e.writable)
                          _notice(
                            e.saved?.state == 'pending_review'
                                ? 'قيد المراجعة — اسحب المسودة قبل تعديلها.'
                                : 'هذه المسودة مرفوضة ولا يمكن تعديلها. أنشئ مسودة جديدة.',
                          ),
                        if (e.error != null) _notice(e.error!),
                        if (_pickerError != null) _notice(_pickerError!),
                        if (e.hasPending)
                          _notice(
                            'نتيجة العملية غير مؤكدة. أعد المحاولة للعملية نفسها قبل أي تعديل آخر.',
                          ),
                        if (e.conflict)
                          _notice(
                            'تغيرت نسخة المسودة. أعد تحميل النسخة المحفوظة قبل متابعة التعديل.',
                          ),
                        LayoutBuilder(
                          builder: (context, size) {
                            final fields = [
                              'brand',
                              'model',
                              'storageGb',
                              'ramGb',
                              'color',
                              'suggestedTitle',
                              'supplyAmount',
                              'initialQuantity',
                            ];
                            final wide = size.maxWidth >= 650;
                            return Wrap(
                              spacing: 16,
                              children: [
                                for (final name in fields)
                                  SizedBox(
                                    width: wide
                                        ? (size.maxWidth - 16) / 2
                                        : size.maxWidth,
                                    child: _field(name),
                                  ),
                              ],
                            );
                          },
                        ),
                        _field('description'),
                        _field('proposedWarranty'),
                        _buildWarrantySection(),
                        const Text(
                          'صور خاصة للمراجعة',
                          style: TextStyle(
                            fontSize: 18,
                            fontWeight: FontWeight.bold,
                          ),
                        ),
                        const SizedBox(height: 8),
                        const Text(
                          'PNG أو JPEG • حتى 5 MiB للصورة • 10 صور كحد أقصى. إزالة الصورة تفصلها عن المسودة عند الحفظ.',
                        ),
                        const SizedBox(height: 12),
                        Wrap(
                          spacing: 12,
                          runSpacing: 12,
                          children: [
                            for (final id in ids)
                              SizedBox(
                                key: Key('editor-image-$id'),
                                width: 140,
                                child: Column(
                                  children: [
                                    SizedBox(
                                      height: 110,
                                      width: 140,
                                      child: e.images[id] == null
                                          ? const Center(
                                              child: Icon(Icons.image_outlined),
                                            )
                                          : Image.memory(
                                              e.images[id]!,
                                              fit: BoxFit.contain,
                                              errorBuilder: (_, _, _) =>
                                                  const Center(
                                                    child: Text(
                                                      'تعذر عرض الصورة',
                                                    ),
                                                  ),
                                            ),
                                    ),
                                    TextButton(
                                      key: Key('editor-remove-$id'),
                                      onPressed: _editable
                                          ? () => e.removeImage(id)
                                          : null,
                                      child: const Text('إزالة من المسودة'),
                                    ),
                                  ],
                                ),
                              ),
                          ],
                        ),
                        const SizedBox(height: 12),
                        Align(
                          alignment: AlignmentDirectional.centerStart,
                          child: OutlinedButton.icon(
                            key: const Key('editor-upload'),
                            onPressed: _editable && ids.length < 10
                                ? _pick
                                : null,
                            icon: const Icon(
                              Icons.add_photo_alternate_outlined,
                            ),
                            label: const Text('إضافة صورة خاصة'),
                          ),
                        ),
                        const SizedBox(height: 24),
                        if (widget.openMerchantPage case final open?)
                          Wrap(
                            spacing: 8,
                            children: [
                              TextButton(
                                onPressed: () => open('M11'),
                                child: const Text('توليد وصف'),
                              ),
                              TextButton(
                                onPressed: () => open('M12'),
                                child: const Text('توليد صورة'),
                              ),
                            ],
                          ),
                        Wrap(
                          spacing: 12,
                          runSpacing: 12,
                          children: [
                            FilledButton(
                              key: const Key('editor-save'),
                              style: FilledButton.styleFrom(
                                backgroundColor: _red,
                              ),
                              onPressed: _editable ? _save : null,
                              child: const Text('حفظ المسودة'),
                            ),
                            FilledButton(
                              key: const Key('editor-submit'),
                              onPressed: e.canSubmit && !_picking
                                  ? widget.openMerchantPage == null
                                        ? e.submit
                                        : () => widget.openMerchantPage!('M13')
                                  : null,
                              child: const Text('إرسال للمراجعة الداخلية'),
                            ),
                            if (e.saved?.state == 'pending_review')
                              OutlinedButton(
                                key: const Key('editor-withdraw'),
                                onPressed:
                                    !e.busy && !e.hasPending && !e.conflict
                                    ? e.withdraw
                                    : null,
                                child: const Text('سحب من المراجعة'),
                              ),
                            if (e.hasPending)
                              OutlinedButton(
                                key: const Key('editor-retry'),
                                onPressed: e.busy ? null : e.retry,
                                child: const Text('إعادة محاولة العملية نفسها'),
                              ),
                            if (e.conflict)
                              OutlinedButton(
                                key: const Key('editor-reload'),
                                onPressed: e.busy ? null : _reload,
                                child: const Text(
                                  'إعادة تحميل النسخة المحفوظة',
                                ),
                              ),
                          ],
                        ),
                        if (e.dirty)
                          const Padding(
                            padding: EdgeInsets.only(top: 12),
                            child: Text(
                              'تعديلات غير محفوظة — احفظ المسودة قبل إرسالها للمراجعة.',
                            ),
                          ),
                        if (e.busy)
                          const Padding(
                            padding: EdgeInsets.only(top: 16),
                            child: LinearProgressIndicator(),
                          ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}
