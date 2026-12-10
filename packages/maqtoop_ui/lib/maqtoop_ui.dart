library;

import 'dart:convert';
import 'dart:math' as math;

import 'package:material_ui/material_ui.dart';
import 'package:flutter/services.dart';

const maqtoopRed = Color(0xffe60022);
const maqtoopCanvas = Color(0xfff6f6f8);

class NativeScreenCatalog {
  static Future<List<Map<String, dynamic>>>? _loading;
  static Future<List<Map<String, dynamic>>> load() => _loading ??= _read();
  static Future<List<Map<String, dynamic>>> _read() async {
    final manifest = jsonDecode(
      await rootBundle.loadString('packages/maqtoop_ui/assets/screens.json'),
    ) as Map<String, dynamic>;
    return (manifest['screens'] as List).cast<Map<String, dynamic>>();
  }
}

/// Native Flutter widgets. No HTML engine, WebView, JavaScript or remote fonts.
class MaqtoopInterfaces extends StatefulWidget {
  const MaqtoopInterfaces({super.key, required this.role, this.liveBuilder});
  final String role;
  final WidgetBuilder? liveBuilder;
  @override
  State<MaqtoopInterfaces> createState() => _InterfacesState();
}

class _InterfacesState extends State<MaqtoopInterfaces> {
  final List<String> history = [];
  final Map<String, String> edits = {};
  final List<Map<String, String>> records = [];
  final Map<String, int> cart = {};
  List<Map<String, dynamic>> screens = [];
  String? current;
  String? error;
  Map<String, dynamic>? selectedProduct;
  int selectedQuantity = 1;

  @override
  void initState() {
    super.initState();
    load();
  }

  Future<void> load() async {
    try {
      final all = await NativeScreenCatalog.load();
      if (!mounted) return;
      setState(() {
        screens = all
            .where((s) => s['role'] == widget.role && s['platform'] == 'mobile')
            .toList();
        current = screens.first['id'] as String;
      });
    } catch (_) {
      if (mounted)
        setState(() => error = 'تعذر تحميل الواجهات. أعد فتح التطبيق.');
    }
  }

  void go(String id) {
    if (!screens.any((s) => s['id'] == id) || id == current) return;
    setState(() {
      if (current != null) history.add(current!);
      current = id;
    });
  }

  @override
  Widget build(BuildContext context) => MaterialApp(
    title: 'مقطوب',
    debugShowCheckedModeBanner: false,
    locale: const Locale('ar'),
    supportedLocales: const [Locale('ar'), Locale('en')],
    localizationsDelegates: GlobalMaterialLocalizations.delegates,
    theme: ThemeData(
      fontFamily: 'packages/maqtoop_ui/Maqtoob',
      scaffoldBackgroundColor: maqtoopCanvas,
      colorScheme: ColorScheme.fromSeed(seedColor: maqtoopRed),
      useMaterial3: true,
    ),
    builder: (context, child) =>
        Directionality(textDirection: TextDirection.rtl, child: child!),
    home: Builder(
      builder: (context) => PopScope(
        canPop: history.isEmpty,
        onPopInvokedWithResult: (didPop, result) {
          if (!didPop && history.isNotEmpty)
            setState(() => current = history.removeLast());
        },
        child: Scaffold(
          resizeToAvoidBottomInset: true,
          body: SafeArea(
            child: error != null
                ? Center(child: Text(error!))
                : screens.isEmpty
                ? const Center(child: CircularProgressIndicator())
                : LayoutBuilder(
                    builder: (context, constraints) {
                      final screen = screens.firstWhere(
                        (s) => s['id'] == current,
                      );
                      final width = (screen['width'] as num).toDouble();
                      final height = (screen['height'] as num).toDouble();
                      final scale = math.min(
                        constraints.maxWidth / width,
                        1.65,
                      );
                      return SingleChildScrollView(
                        keyboardDismissBehavior:
                            ScrollViewKeyboardDismissBehavior.onDrag,
                        child: Center(
                          child: SizedBox(
                            width: width * scale,
                            height: height * scale,
                            child: Stack(
                              children: [
                                Positioned.fill(
                                  child: FittedBox(
                                    fit: BoxFit.fill,
                                    child: NativeScreen(
                                      screen: productScreen(screen),
                                      edits: edits,
                                      onAction: (n) => action(context, n),
                                    ),
                                  ),
                                ),
                                Positioned(
                                  top: 0,
                                  left: 0,
                                  right: 0,
                                  height: 26 * scale,
                                  child: Semantics(
                                    label: 'خيارات تجربة مقطوب',
                                    onLongPress: () => reviewMenu(context),
                                    child: GestureDetector(
                                      key: const ValueKey(
                                        'review-menu-gesture',
                                      ),
                                      excludeFromSemantics: true,
                                      behavior: HitTestBehavior.opaque,
                                      onLongPress: () => reviewMenu(context),
                                    ),
                                  ),
                                ),
                              ],
                            ),
                          ),
                        ),
                      );
                    },
                  ),
          ),
        ),
      ),
    ),
  );

  Map<String, dynamic> productScreen(Map<String, dynamic> screen) {
    if (screen['id'] != 'C10') return screen;
    final layers = (screen['layers'] as List).map((raw) {
      final node = Map<String, dynamic>.from(raw as Map);
      final box = (node['box'] as List).cast<num>();
      if (node['type'] == 'text') {
        if (node['text'] == '١' && box[1] > 350 && box[1] < 400) {
          node['text'] = selectedQuantity.toString();
        }
        if (selectedProduct != null) {
          if (node['text'] == 'حقيبة يد سوداء')
            node['text'] = selectedProduct!['name'];
          if (node['text'] == '٣٠٬٤٠٠ ر.ي')
            node['text'] = selectedProduct!['price'];
          if (node['text'] == 'حقيبة بجيب داخلي وحزام قابل للتعديل.' &&
              selectedProduct!['name'] != 'حقيبة يد سوداء') {
            node['text'] = selectedProduct!['name'];
          }
        }
      }
      if (node['type'] == 'image' &&
          box[2] > 150 &&
          selectedProduct?['asset'] != null) {
        node['asset'] = selectedProduct!['asset'];
      }
      return node;
    }).toList();
    return {...screen, 'layers': layers};
  }

  Future<void> reviewMenu(BuildContext context) async {
    final selected = await showModalBottomSheet<String>(
      context: context,
      builder: (context) => SafeArea(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            const ListTile(title: Text('تجربة تفاعلية • بيانات محلية')),
            ListTile(
              leading: const Icon(Icons.grid_view_rounded),
              title: const Text('كل الشاشات'),
              onTap: () => Navigator.pop(context, 'screens'),
            ),
            ListTile(
              leading: const Icon(Icons.receipt_long),
              title: const Text('سجل التجربة'),
              onTap: () => Navigator.pop(context, 'journal'),
            ),
            if (widget.role == 'customer')
              ListTile(
                leading: const Icon(Icons.shopping_cart_outlined),
                title: const Text('سلة التجربة'),
                onTap: () => Navigator.pop(context, 'cart'),
              ),
            if (widget.liveBuilder != null)
              ListTile(
                title: const Text('المسودات الفعلية'),
                onTap: () => Navigator.pop(context, 'live'),
              ),
          ],
        ),
      ),
    );
    if (!context.mounted) return;
    switch (selected) {
      case 'screens':
        await directory(context);
      case 'journal':
        await journal(context);
      case 'cart':
        await basket(context);
      case 'live':
        await Navigator.of(context)
            .push(MaterialPageRoute<void>(builder: widget.liveBuilder!));
    }
  }

  Future<void> directory(BuildContext context) async {
    String query = '';
    final selected = await showModalBottomSheet<String>(
      context: context,
      isScrollControlled: true,
      builder: (context) => StatefulBuilder(
        builder: (context, update) => SafeArea(
          child: SizedBox(
            height: MediaQuery.sizeOf(context).height * .8,
            child: Column(
              children: [
                Padding(
                  padding: const EdgeInsets.all(16),
                  child: TextField(
                    decoration: const InputDecoration(
                      labelText: 'ابحث عن شاشة',
                      prefixIcon: Icon(Icons.search),
                    ),
                    onChanged: (value) => update(() => query = value),
                  ),
                ),
                Expanded(
                  child: ListView(
                    children: screens
                        .where(
                          (s) => '${s['id']} ${s['title']}'.contains(query),
                        )
                        .map(
                          (s) => ListTile(
                            title: Text(s['title'] as String),
                            trailing: Text(s['id'] as String),
                            selected: s['id'] == current,
                            onTap: () =>
                                Navigator.pop(context, s['id'] as String),
                          ),
                        )
                        .toList(),
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
    if (selected != null) go(selected);
  }

  Future<void> action(BuildContext context, Map<String, dynamic> node) async {
    final key = '$current:${node['id']}';
    final label = (node['label'] as String).trim();
    if (label == 'خيارات') {
      await reviewMenu(context);
      return;
    }
    if (widget.liveBuilder != null &&
        (current == 'M01' || current == 'C01' || current == 'C37' || current == 'R01') &&
        (label.contains('دخول') || label == 'حسابي')) {
      await Navigator.of(context)
          .push(MaterialPageRoute<void>(builder: widget.liveBuilder!));
      return;
    }
    if (widget.role == 'customer' && label == 'السلة' && cart.isNotEmpty) {
      await basket(context);
      return;
    }
    if (label.contains('أضف') && label.contains('السلة')) {
      final product =
          node['product'] as Map<String, dynamic>? ?? selectedProduct;
      final name = product?['name'] as String? ?? 'حقيبة يد سوداء';
      setState(() => cart[name] = (cart[name] ?? 0) + selectedQuantity);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text('أضيف $name إلى سلة التجربة'),
          action: SnackBarAction(
            label: 'عرض السلة',
            onPressed: () => basket(context),
          ),
        ),
      );
      return;
    }
    if (current == 'C10' &&
        (label == 'زيادة الكمية' || label == 'إنقاص الكمية')) {
      setState(() {
        selectedQuantity = label == 'زيادة الكمية'
            ? selectedQuantity + 1
            : math.max(1, selectedQuantity - 1);
      });
      return;
    }
    if (node['product'] is Map && node['target'] == 'C10') {
      selectedProduct = Map<String, dynamic>.from(node['product'] as Map);
      selectedQuantity = 1;
    }
    if (label.contains('للمفضلة')) {
      setState(() => edits[key] = edits[key] == null ? 'محفوظ' : '');
      return;
    }
    if (node['behavior'] == 'back') {
      if (history.isNotEmpty) setState(() => current = history.removeLast());
      return;
    }
    if (label == 'رجوع' && history.isNotEmpty) {
      setState(() => current = history.removeLast());
      return;
    }
    if (node['kind'] == 'field') {
      final controller = TextEditingController(text: edits[key] ?? '');
      final value = await showDialog<String>(
        context: context,
        builder: (context) => AlertDialog(
          title: Text(
            (node['fieldLabel'] as String?) ??
                (label.isEmpty ? 'إدخال البيانات' : label),
          ),
          content: TextField(
            controller: controller,
            obscureText: isSensitiveField('${node['fieldLabel']} $label'),
            maxLength: 400,

            autofocus: true,
            decoration: const InputDecoration(labelText: 'القيمة'),
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(context),
              child: const Text('إلغاء'),
            ),
            FilledButton(
              onPressed: () => Navigator.pop(context, controller.text),
              child: const Text('تطبيق في المعاينة'),
            ),
          ],
        ),
      );
      final fieldLabel = '${node['fieldLabel']} $label';
      if (value != null && mounted && !isSensitiveField(fieldLabel)) {
        setState(() => edits[key] = value);
      }
      // Dispose after the dialog's exit animation has released the field.
      Future<void>.delayed(
        const Duration(milliseconds: 300),
        controller.dispose,
      );
      return;
    }
    final target =
        mobileRoute(current!, label) ?? node['target'] as String? ?? '';
    if (target.isNotEmpty && screens.any((s) => s['id'] == target)) {
      go(target);
      return;
    }
    final next = inferredRoute(current!, label);
    if (next != null) {
      go(next);
      return;
    }
    if (node['kind'] == 'tab') {
      setState(() => edits[key] = label);
      return;
    }
    if (node['behavior'] == 'choice') {
      final options = label.contains('عملة')
          ? ['YER', 'USD', 'SAR']
          : label.contains('فرع')
          ? ['فرع حدة', 'فرع التحرير', 'كل الفروع']
          : label.contains('فترة')
          ? ['اليوم', 'هذا الأسبوع', 'هذا الشهر']
          : ['الكل', 'الأحدث', 'قيد المراجعة', 'مكتمل'];
      final choice = await showDialog<String>(
        context: context,
        builder: (context) => SimpleDialog(
          title: Text(label),
          children: options
              .map(
                (v) => SimpleDialogOption(
                  onPressed: () => Navigator.pop(context, v),
                  child: Text(v),
                ),
              )
              .toList(),
        ),
      );
      if (choice != null && mounted) setState(() => edits[key] = choice);
      return;
    }
    final page = screens.firstWhere((s) => s['id'] == current);
    final fields = <String, String>{};
    for (final field in (page['layers'] as List).where(
      (n) => n['kind'] == 'field',
    )) {
      final name = (field['fieldLabel'] ?? field['label']).toString();
      if (isSensitiveField(name)) continue;
      fields[name] = edits['$current:${field['id']}'] ?? '';
    }
    if (fields.isEmpty) fields['البيان / سبب الإجراء'] = '';
    final saved = await showDialog<Map<String, String>>(
      context: context,
      builder: (_) => TrialFormDialog(title: label, fields: fields),
    );
    if (saved != null && mounted) {
      setState(
        () => records.add({'الشاشة': current!, 'الإجراء': label, ...saved}),
      );
      if (context.mounted)
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(content: Text('حُفظت النتيجة في سجل التجربة المحلية')),
        );
    }
  }

  Future<void> journal(BuildContext context) => showModalBottomSheet<void>(
    context: context,
    isScrollControlled: true,
    builder: (context) => SafeArea(
      child: SizedBox(
        height: MediaQuery.sizeOf(context).height * .75,
        child: Column(
          children: [
            const Padding(
              padding: EdgeInsets.all(16),
              child: Text('سجل الجلسة المحلية — يُمسح عند إغلاق التطبيق'),
            ),
            Expanded(
              child: records.isEmpty
                  ? const Center(child: Text('لا توجد سجلات بعد'))
                  : ListView(
                      children: records
                          .map(
                            (r) => ListTile(
                              title: Text(r['الإجراء']!),
                              subtitle: Text(
                                r.entries
                                    .map((e) => '${e.key}: ${e.value}')
                                    .join('\n'),
                              ),
                            ),
                          )
                          .toList(),
                    ),
            ),
          ],
        ),
      ),
    ),
  );

  Future<void> basket(BuildContext context) => showModalBottomSheet<void>(
    context: context,
    isScrollControlled: true,
    builder: (context) => StatefulBuilder(
      builder: (context, update) => SafeArea(
        child: SizedBox(
          height: MediaQuery.sizeOf(context).height * .65,
          child: Column(
            children: [
              const Padding(
                padding: EdgeInsets.all(16),
                child: Text('سلة التجربة • لم ينشأ طلب أو دفع'),
              ),
              Expanded(
                child: cart.isEmpty
                    ? const Center(child: Text('السلة فارغة'))
                    : ListView(
                        children: cart.entries
                            .toList()
                            .map(
                              (e) => ListTile(
                                title: Text(e.key),
                                subtitle: Text('الكمية: ${e.value}'),
                                trailing: Row(
                                  mainAxisSize: MainAxisSize.min,
                                  children: [
                                    IconButton(
                                      tooltip: 'زيادة الكمية',
                                      icon: const Icon(Icons.add),
                                      onPressed: () {
                                        setState(
                                          () => cart[e.key] = e.value + 1,
                                        );
                                        update(() {});
                                      },
                                    ),
                                    IconButton(
                                      tooltip: 'إنقاص الكمية',
                                      icon: const Icon(Icons.remove),
                                      onPressed: () {
                                        setState(() {
                                          if (e.value > 1) {
                                            cart[e.key] = e.value - 1;
                                          } else {
                                            cart.remove(e.key);
                                          }
                                        });
                                        update(() {});
                                      },
                                    ),
                                  ],
                                ),
                              ),
                            )
                            .toList(),
                      ),
              ),
              FilledButton(
                onPressed: () {
                  Navigator.pop(context);
                  go('C13');
                },
                child: const Text('متابعة إلى السلة'),
              ),
            ],
          ),
        ),
      ),
    ),
  );
}

class TrialFormDialog extends StatefulWidget {
  const TrialFormDialog({super.key, required this.title, required this.fields});
  final String title;
  final Map<String, String> fields;
  @override
  State<TrialFormDialog> createState() => _TrialFormState();
}

class _TrialFormState extends State<TrialFormDialog> {
  late final controllers = widget.fields.map(
    (k, v) => MapEntry(k, TextEditingController(text: v)),
  );
  bool preview = false;
  String? error;
  @override
  void dispose() {
    for (final c in controllers.values) c.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    title: Text(widget.title.isEmpty ? 'تفاصيل السجل' : widget.title),
    content: SizedBox(
      width: 420,
      child: SingleChildScrollView(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            const Text(
              'تجربة محلية: الحفظ هنا لا يرسل عملية إلى الخادم أو جهة الدفع.',
            ),
            for (final e in controllers.entries)
              Padding(
                padding: const EdgeInsets.only(top: 12),
                child: preview
                    ? ListTile(title: Text(e.key), subtitle: Text(e.value.text))
                    : TextField(
                        controller: e.value,
                        decoration: InputDecoration(
                          labelText: e.key,
                          border: const OutlineInputBorder(),
                        ),
                      ),
              ),
            if (error != null)
              Text(error!, style: const TextStyle(color: maqtoopRed)),
          ],
        ),
      ),
    ),
    actions: [
      TextButton(
        onPressed: () => Navigator.pop(context),
        child: const Text('إلغاء'),
      ),
      if (preview)
        TextButton(
          onPressed: () => setState(() => preview = false),
          child: const Text('تعديل'),
        ),
      FilledButton(
        onPressed: () {
          if (!controllers.values.any((c) => c.text.trim().isNotEmpty)) {
            setState(() => error = 'أدخل البيانات أولًا');
            return;
          }
          for (final entry in controllers.entries) {
            final key = entry.key;
            final val = entry.value.text.trim();
            if ((key.contains('مبلغ') ||
                    key.contains('قيمة') ||
                    key.contains('سعر')) &&
                val.isNotEmpty &&
                !_isPositiveMobileAmount(val)) {
              setState(
                () => error = 'القيمة المالية في «$key» يجب أن تكون رقمًا موجبًا.',
              );
              return;
            }
          }
          if (!preview) {
            setState(() {
              preview = true;
              error = null;
            });
            return;
          }
          Navigator.pop(
            context,
            controllers.map((k, v) => MapEntry(k, v.text)),
          );
        },
        child: Text(preview ? 'تأكيد الحفظ في التجربة' : 'معاينة البيانات'),
      ),
    ],
  );
}

bool _isPositiveMobileAmount(String raw) {
  final normalized = raw
      .trim()
      .split('')
      .map((c) {
        final code = c.codeUnitAt(0);
        if (code >= 0x0660 && code <= 0x0669) {
          return String.fromCharCode(0x30 + code - 0x0660);
        }
        return c;
      })
      .join()
      .replaceAll('٬', '')
      .replaceAll(',', '')
      .replaceAll('٫', '.')
      .replaceAll(RegExp(r'\s*(ر\.ي|ريال يمني|YER|USD|SAR)\s*$'), '')
      .trim();
  final parsed = double.tryParse(normalized);
  return parsed != null && parsed > 0;
}

bool isSensitiveField(String label) => [
  'مرور',
  'مفتاح',
  'API',
  'رمز التحقق',
  'رمز الدخول',
  'PIN',
].any(label.contains);

String? mobileRoute(String page, String label) => switch ((page, label)) {
  ('C13', 'تابع لإتمام الطلب') => 'C19',
  ('C15', 'راجع السلة') => 'C13',
  ('C18', 'حفظ العنوان') => 'C19',
  ('C01', 'أزياء') || ('C01', 'مقاضي') => 'C05',
  _ => null,
};

String? inferredRoute(String current, String label) {
  if (current.startsWith('C')) {
    if (label.contains('المفضلة')) return 'C09';
    if (label.contains('السلة')) return 'C13';
    if (label.contains('تسوّق') || label.contains('إلكترونيات')) return 'C05';
    if (current == 'C13' &&
        (label.contains('متابعة') || label.contains('إتمام')))
      return 'C19';
    if (current == 'C19' && label.contains('تأكيد')) return 'C20';
    if (current == 'C20' && label.contains('الدفع')) return 'C21';
  }
  return null;
}

Color parseColor(dynamic value) {
  final s = '$value';
  if (s.startsWith('#')) {
    var hex = s.substring(1);
    if (hex.length == 3) hex = hex.split('').map((x) => '$x$x').join();
    return Color(int.parse('ff$hex', radix: 16));
  }
  final parts = RegExp(r'[\d.]+')
      .allMatches(s)
      .map((x) => double.parse(x[0]!))
      .toList();
  if (parts.length < 3) return Colors.transparent;
  return Color.fromRGBO(
    parts[0].round(),
    parts[1].round(),
    parts[2].round(),
    parts.length > 3 ? parts[3] : 1,
  );
}

class NativeScreen extends StatelessWidget {
  const NativeScreen({
    super.key,
    required this.screen,
    required this.edits,
    required this.onAction,
  });
  final Map<String, dynamic> screen;
  final Map<String, String> edits;
  final void Function(Map<String, dynamic>) onAction;

  @override
  Widget build(BuildContext context) => SizedBox(
    width: (screen['width'] as num).toDouble(),
    height: (screen['height'] as num).toDouble(),
    child: ColoredBox(
      color: Colors.white,
      child: ClipRect(
        child: Stack(
          textDirection: TextDirection.ltr,
          children: (screen['layers'] as List)
              .cast<Map<String, dynamic>>()
              .map(layer)
              .toList(),
        ),
      ),
    ),
  );

  Widget layer(Map<String, dynamic> n) {
    final b = (n['box'] as List).cast<num>();
    final w = math.max(.1, b[2].toDouble());
    final h = math.max(.1, b[3].toDouble());
    Widget child;
    switch (n['type']) {
      case 'rect':
        child = DecoratedBox(
          decoration: BoxDecoration(
            color: parseColor(n['color']),
            border: (n['borderWidth'] as num? ?? 0) > 0
                ? Border.all(
                    color: parseColor(n['border']),
                    width: (n['borderWidth'] as num).toDouble(),
                  )
                : null,
            borderRadius: BorderRadius.circular(
              math.min(
                (n['radius'] as num? ?? 0).toDouble(),
                math.min(w, h) / 2,
              ),
            ),
          ),
        );
        child = Opacity(
          opacity: (n['opacity'] as num? ?? 1).toDouble().clamp(0, 1),
          child: child,
        );
      case 'image':
        child = ClipRRect(
          borderRadius: BorderRadius.circular(
            (n['radius'] as num? ?? 0).toDouble(),
          ),
          child: Image.asset(
            'packages/maqtoop_ui/assets/${n['asset']}',
            fit: n['fit'] == 'cover' ? BoxFit.cover : BoxFit.fill,
            errorBuilder: (_, error, stack) => const SizedBox.shrink(),
          ),
        );
      case 'text':
        final size = (n['size'] as num).toDouble();
        final lineHeight = (n['lineHeight'] as num).toDouble();
        final singleLine = h < lineHeight * 1.6;
        child = OverflowBox(
          alignment: Alignment.topRight,
          minHeight: 0,
          maxHeight: h + size * 2,
          child: SizedBox(
            width: w + 1,
            child: Text(
              n['text'] as String,
              maxLines: singleLine ? 1 : null,
              textDirection: n['direction'] == 'ltr'
                  ? TextDirection.ltr
                  : TextDirection.rtl,
              textAlign: n['align'] == 'center'
                  ? TextAlign.center
                  : n['direction'] == 'ltr'
                  ? TextAlign.left
                  : TextAlign.right,
              style: TextStyle(
                fontFamily: 'packages/maqtoop_ui/Maqtoob',
                fontFamilyFallback: const [
                  'packages/maqtoop_ui/MaqtoobLatin',
                  'Segoe UI Symbol',
                  'Roboto',
                  'sans-serif',
                ],
                fontSize: size,
                letterSpacing: 0,
                wordSpacing: 0,
                height: (singleLine ? h : lineHeight) / size,
                color: parseColor(n['color']),
                fontWeight: (n['weight'] as num) >= 600
                    ? FontWeight.w700
                    : FontWeight.w400,
              ),
            ),
          ),
        );
      case 'action':
        final value = edits['${screen['id']}:${n['id']}'];
        child = Semantics(
          enabled: n['disabled'] != true,
          button: true,
          label: n['label'] as String,
          child: Material(
            color: Colors.transparent,
            child: InkWell(
              onTap: n['disabled'] == true ? null : () => onAction(n),
              borderRadius: BorderRadius.circular(8),
              child: value == null
                  ? null
                  : Container(
                      alignment: Alignment.centerRight,
                      padding: const EdgeInsets.all(5),
                      color: Colors.white,
                      child: Text(value, style: const TextStyle(fontSize: 11)),
                    ),
            ),
          ),
        );
      default:
        child = const SizedBox.shrink();
    }
    final c = (n['clip'] as List).cast<num>();
    return Positioned(
      left: b[0].toDouble(),
      top: b[1].toDouble(),
      width: w,
      height: h,
      child: ClipRect(
        clipper: _BoundsClipper(
          Rect.fromLTWH(
            c[0].toDouble() - b[0],
            c[1].toDouble() - b[1],
            c[2].toDouble(),
            c[3].toDouble(),
          ),
        ),
        child: child,
      ),
    );
  }
}

class _BoundsClipper extends CustomClipper<Rect> {
  const _BoundsClipper(this.rect);
  final Rect rect;
  @override
  Rect getClip(Size size) => rect.intersect(Offset.zero & size);
  @override
  bool shouldReclip(_BoundsClipper oldClipper) => oldClipper.rect != rect;
}
