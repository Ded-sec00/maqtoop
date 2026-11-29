import 'package:material_ui/material_ui.dart';

import 'controller.dart';
import 'app.dart' show Notice, brandRed, stateLabels, valueText;

const fieldLabels = <String, String>{
  'mediaAssetIds': 'الصور المرتبطة',
  'brand': 'الماركة',
  'model': 'الموديل',
  'storageGb': 'التخزين GB',
  'ramGb': 'الذاكرة RAM GB',
  'color': 'اللون',
  'suggestedTitle': 'العنوان المقترح',
  'description': 'الوصف',
  'supplyAmount': 'سعر التوريد الداخلي',
  'currency': 'العملة',
  'initialQuantity': 'الكمية المقترحة',
  'proposedWarranty': 'ضمان التاجر المقترح — داخلي وغير معتمد',
  'category': 'النوع',
  'condition': 'الحالة',
};

class ReviewDetail extends StatefulWidget {
  const ReviewDetail({super.key, required this.c});
  final AdminController c;
  @override
  State<ReviewDetail> createState() => _ReviewDetailState();
}

String comparisonValue(Map change, String side) {
  if (change['${side}Present'] == false) return 'الحقل غير موجود';
  if (change[side] == null) return 'قيمة فارغة';
  if (change['field'] == 'mediaAssetIds') {
    return '${(change[side] as List).length} صورة، بحسب الترتيب المعروض أدناه';
  }
  return valueText(change[side]);
}

String revisionTime(BuildContext context, DateTime timestamp) {
  final local = timestamp.toLocal();
  final labels = MaterialLocalizations.of(context);
  return '${labels.formatMediumDate(local)}، ${labels.formatTimeOfDay(TimeOfDay.fromDateTime(local), alwaysUse24HourFormat: true)}';
}

class _ReviewDetailState extends State<ReviewDetail> {
  String tab = 'detail';
  String? decision;
  bool preview = false;
  int? from, to;
  final reason = TextEditingController();
  String? reasonError;
  @override
  void dispose() {
    reason.clear();
    reason.dispose();
    super.dispose();
  }

  void selectTab(String next) {
    setState(() => tab = next);
    if (next != 'detail' && widget.c.revisions.isEmpty) {
      widget.c.loadRevisions();
    }
  }

  Widget contentFields(Map<String, dynamic> content) => LayoutBuilder(
    builder: (context, size) {
      const longFields = {'description', 'proposedWarranty'};
      Widget field(MapEntry<String, dynamic> entry) {
        final value = switch ((entry.key, entry.value)) {
          ('category', 'phone') => 'جوال',
          ('condition', 'new') => 'جديد',
          ('currency', 'YER') => 'ريال يمني (YER)',
          _ => valueText(entry.value),
        };
        return Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              fieldLabels[entry.key] ?? entry.key,
              style: const TextStyle(fontSize: 13, color: Color(0xff6c717b)),
            ),
            const SizedBox(height: 6),
            SelectableText(
              value.isEmpty ? 'لم يذكر التاجر تفاصيل إضافية' : value,
              style: const TextStyle(
                fontSize: 16,
                height: 1.6,
                fontWeight: FontWeight.w500,
              ),
            ),
          ],
        );
      }

      return Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Wrap(
            spacing: 24,
            runSpacing: 22,
            children: [
              for (final entry in content.entries.where(
                (e) => e.key != 'mediaAssetIds' && !longFields.contains(e.key),
              ))
                SizedBox(
                  width: size.maxWidth < 520
                      ? size.maxWidth
                      : (size.maxWidth - 24) / 2,
                  child: field(entry),
                ),
            ],
          ),
          for (final entry in content.entries.where(
            (e) => longFields.contains(e.key),
          ))
            Padding(
              padding: const EdgeInsets.only(top: 24, bottom: 8),
              child: field(entry),
            ),
          const SizedBox(height: 16),
        ],
      );
    },
  );
  Widget photo(String id) {
    final bytes = widget.c.images[id];
    return SizedBox(
      width: 180,
      height: 150,
      child: bytes == null
          ? const Center(child: Text('تعذر عرض الصورة الخاصة'))
          : Image.memory(
              key: Key('private-photo-$id'),
              bytes,
              fit: BoxFit.contain,
              errorBuilder: (_, _, _) =>
                  const Center(child: Text('تعذر فك الصورة')),
            ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = widget.c;
    final d = c.detail!;
    // The detail DTO may omit merchant display fields; use the same server list
    // row only when both submission and branch match, without inventing a name.
    final listed = c.drafts
        .where((row) => row.id == d.id && row.branchId == d.branchId)
        .firstOrNull;
    final merchantName = d.merchantName ?? listed?.merchantName;
    final merchantId = d.merchantId ?? listed?.merchantId;
    final contextLabel = [
      if (merchantName?.trim().isNotEmpty == true)
        merchantName!
      else if (merchantId != null)
        'التاجر $merchantId',
      'الفرع ${d.branchId}',
      stateLabels[d.state] ?? d.state,
    ].join(' • ');
    final frozen = c.pendingDecision != null || c.decisionBusy;
    return ListView(
      key: const Key('review-scroll'),
      padding: const EdgeInsets.all(24),
      children: [
        Row(
          children: [
            Expanded(
              child: Text(
                d.title,
                style: const TextStyle(
                  fontSize: 26,
                  fontWeight: FontWeight.w700,
                ),
              ),
            ),
            IconButton(
              key: const Key('detail-refresh'),
              tooltip: 'إعادة تحميل المسودة',
              onPressed: frozen ? null : () => c.reloadDetail(),
              icon: const Icon(Icons.refresh),
            ),
          ],
        ),
        Text(contextLabel),
        const SizedBox(height: 6),
        Text(
          'نسخة المحتوى ${d.revision} • إصدار السجل ${d.version}',
          style: const TextStyle(color: Color(0xff5b6069)),
        ),
        const SizedBox(height: 20),
        Wrap(
          spacing: 8,
          children: [
            for (final item in const {
              'detail': 'البيانات والصور',
              'revisions': 'سجل النسخ',
              'compare': 'مقارنة النسخ',
            }.entries)
              ChoiceChip(
                key: Key('${item.key}-tab'),
                selected: tab == item.key,
                label: Text(item.value),
                onSelected: frozen ? null : (_) => selectTab(item.key),
              ),
          ],
        ),
        const SizedBox(height: 20),
        if (c.detailBusy || c.historyBusy) const LinearProgressIndicator(),
        if (tab == 'detail') ...[
          contentFields(d.content),
          const Divider(),
          const Text(
            'صور خاصة للمراجعة',
            style: TextStyle(fontSize: 18, fontWeight: FontWeight.w600),
          ),
          const SizedBox(height: 12),
          if (d.mediaIds.isEmpty) const Text('لا توجد صور مرفقة.'),
          Wrap(
            spacing: 12,
            runSpacing: 12,
            children: d.mediaIds.map(photo).toList(),
          ),
          const SizedBox(height: 20),
          if (d.reviews.isNotEmpty) ...[
            const Text(
              'قرارات المراجعة',
              style: TextStyle(fontSize: 18, fontWeight: FontWeight.w600),
            ),
            for (final r in d.reviews)
              ListTile(
                contentPadding: EdgeInsets.zero,
                title: Text(r['decision'] == 'reject' ? 'رفض' : 'طلب تعديل'),
                subtitle: Text(valueText(r['reason'])),
              ),
          ],
          const Divider(),
          const Text(
            'سعر بيع العميل والضمان النهائي ينتظران اعتماد السياسة. النشر متوقف.',
          ),
          const SizedBox(height: 16),
          if (c.conflict)
            const Notice(
              'تغيرت المسودة أو سبق اتخاذ قرار عليها. أعد تحميلها وراجعها قبل قرار جديد.',
            ),
          if (c.pendingDecision != null) ...[
            const Notice(
              'لم نتأكد من نتيجة القرار. أعد المحاولة للتحقق باستخدام الطلب نفسه.',
            ),
          ] else if (d.state == 'pending_review' && !c.conflict) ...[
            if (decision == null)
              Wrap(
                spacing: 12,
                children: [
                  OutlinedButton(
                    key: const Key('decision-request_changes'),
                    onPressed: () =>
                        setState(() => decision = 'request_changes'),
                    child: const Text('طلب تعديل'),
                  ),
                  OutlinedButton(
                    key: const Key('decision-reject'),
                    onPressed: () => setState(() => decision = 'reject'),
                    child: const Text('رفض المسودة'),
                  ),
                ],
              )
            else ...[
              Text(
                decision == 'reject' ? 'رفض المسودة' : 'طلب تعديل',
                style: const TextStyle(
                  fontSize: 20,
                  fontWeight: FontWeight.w700,
                  color: brandRed,
                ),
              ),
              const SizedBox(height: 12),
              if (decision == 'reject')
                const Notice('لن يمكن تعديل هذه المسودة بعد رفضها.'),
              if (!preview) ...[
                TextField(
                  key: const Key('decision-reason'),
                  controller: reason,
                  maxLength: 2000,
                  minLines: 3,
                  maxLines: 6,
                  decoration: InputDecoration(
                    labelText: 'سبب القرار',
                    errorText: reasonError,
                  ),
                ),
                const SizedBox(height: 12),
                FilledButton(
                  key: const Key('decision-preview'),
                  onPressed: () {
                    final text = reason.text.trim();
                    if (text.isEmpty) {
                      setState(() => reasonError = 'اكتب سبب القرار');
                      return;
                    }
                    setState(() {
                      preview = true;
                      reasonError = null;
                    });
                  },
                  child: const Text('معاينة القرار'),
                ),
              ] else ...[
                const Text(
                  'معاينة ما سيظهر للتاجر',
                  style: TextStyle(fontWeight: FontWeight.bold),
                ),
                SelectableText(reason.text.trim()),
                const SizedBox(height: 12),
                Text(
                  'على نسخة المحتوى ${d.revision} وإصدار السجل ${d.version}',
                ),
                const SizedBox(height: 12),
                FilledButton(
                  key: const Key('decision-confirm'),
                  onPressed: frozen
                      ? null
                      : () => c.decide(decision!, reason.text.trim()),
                  child: Text(
                    c.decisionBusy
                        ? 'جارٍ الإرسال…'
                        : decision == 'reject'
                        ? 'تأكيد الرفض'
                        : 'تأكيد طلب التعديل',
                  ),
                ),
              ],
              TextButton(
                key: const Key('decision-back'),
                onPressed: frozen
                    ? null
                    : () => setState(() {
                        if (preview) {
                          preview = false;
                        } else {
                          decision = null;
                          reason.clear();
                        }
                      }),
                child: const Text('رجوع'),
              ),
            ],
          ],
        ],
        if (tab == 'revisions') ...[
          const Text(
            'نسخ المحتوى المحفوظة',
            style: TextStyle(fontSize: 20, fontWeight: FontWeight.w600),
          ),
          ...c.revisions.map(
            (r) => ListTile(
              key: Key('revision-${r.revision}'),
              title: Text('نسخة ${r.revision}'),
              subtitle: Text(
                '${revisionTime(context, r.createdAt)}${r.review == null ? '' : ' • ${r.review!['reason']}'}',
              ),
              onTap: () => c.openRevision(r.revision),
            ),
          ),
          if (c.revisionCursor != null)
            TextButton(
              onPressed: c.historyBusy
                  ? null
                  : () => c.loadRevisions(more: true),
              child: const Text('تحميل نسخ إضافية'),
            ),
          if (c.revisionDetail != null) ...[
            const Divider(),
            Text(
              'محتوى نسخة ${c.revisionDetail!.revision}',
              style: const TextStyle(fontSize: 18, fontWeight: FontWeight.w600),
            ),
            contentFields(c.revisionDetail!.content ?? {}),
            Wrap(
              spacing: 12,
              children: List<String>.from(
                c.revisionDetail!.content?['mediaAssetIds'] ?? const [],
              ).map(photo).toList(),
            ),
          ],
        ],
        if (tab == 'compare') ...[
          const Text(
            'مقارنة نسختين',
            style: TextStyle(fontSize: 20, fontWeight: FontWeight.w600),
          ),
          const SizedBox(height: 12),
          Wrap(
            spacing: 16,
            runSpacing: 12,
            children: [
              SizedBox(
                width: 180,
                child: DropdownButtonFormField<int>(
                  key: const Key('from-revision'),
                  initialValue: from ?? c.revisions.firstOrNull?.revision,
                  decoration: const InputDecoration(labelText: 'من النسخة'),
                  items: c.revisions
                      .map(
                        (r) => DropdownMenuItem(
                          value: r.revision,
                          child: Text('${r.revision}'),
                        ),
                      )
                      .toList(),
                  onChanged: (v) => setState(() => from = v),
                ),
              ),
              SizedBox(
                width: 180,
                child: DropdownButtonFormField<int>(
                  key: const Key('to-revision'),
                  initialValue: to ?? c.revisions.lastOrNull?.revision,
                  decoration: const InputDecoration(labelText: 'إلى النسخة'),
                  items: c.revisions
                      .map(
                        (r) => DropdownMenuItem(
                          value: r.revision,
                          child: Text('${r.revision}'),
                        ),
                      )
                      .toList(),
                  onChanged: (v) => setState(() => to = v),
                ),
              ),
              FilledButton(
                key: const Key('compare-submit'),
                onPressed: c.historyBusy || c.revisions.isEmpty
                    ? null
                    : () => c.compare(
                        from ?? c.revisions.first.revision,
                        to ?? c.revisions.last.revision,
                      ),
                child: const Text('عرض المقارنة'),
              ),
            ],
          ),
          if (c.revisionCursor != null)
            TextButton(
              onPressed: c.historyBusy
                  ? null
                  : () => c.loadRevisions(more: true),
              child: const Text('تحميل نسخ إضافية'),
            ),
          if (c.comparison case final Map<String, dynamic> result) ...[
            const SizedBox(height: 20),
            Text(
              'من نسخة ${(result['from'] as Map)['revision']} إلى ${(result['to'] as Map)['revision']}',
            ),
            if ((result['changes'] as List).isEmpty)
              const Padding(
                padding: EdgeInsets.symmetric(vertical: 12),
                child: Text('لا اختلافات في المحتوى.'),
              ),
            for (final change in result['changes'] as List)
              Container(
                margin: const EdgeInsets.only(top: 12),
                padding: const EdgeInsets.all(16),
                color: Colors.white,
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      fieldLabels[change['field']] ?? change['field'],
                      style: const TextStyle(fontWeight: FontWeight.w700),
                    ),
                    const SizedBox(height: 8),
                    SelectableText(
                      'قبل: ${comparisonValue(change, 'before')}\nبعد: ${comparisonValue(change, 'after')}',
                    ),
                  ],
                ),
              ),
            for (final side in const ['from', 'to']) ...[
              const SizedBox(height: 12),
              Text(
                side == 'from' ? 'صور النسخة السابقة' : 'صور النسخة المقارنة',
              ),
              Wrap(
                spacing: 12,
                children: List<String>.from(
                  (result[side]['content'] as Map)['mediaAssetIds'] ?? const [],
                ).map(photo).toList(),
              ),
            ],
          ],
        ],
        const SizedBox(height: 24),
      ],
    );
  }
}
