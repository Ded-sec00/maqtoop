import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:material_ui/material_ui.dart';

import 'api.dart';
import 'controller.dart';
import 'review_detail.dart';
import 'login_panel.dart';

const brandRed = Color(0xffe60022);
const canvas = Color(0xfff6f6f8);
const stateLabels = <String, String>{
  'pending_review': 'قيد المراجعة',
  'draft': 'مسودة',
  'changes_requested': 'مطلوب تعديل',
  'rejected': 'مرفوضة',
  'withdrawn': 'مسحوبة',
  'all': 'كل الحالات',
};

class AdminApp extends StatefulWidget {
  const AdminApp({super.key, this.controller});
  final AdminController? controller;
  @override
  State<AdminApp> createState() => _AdminAppState();
}

class _AdminAppState extends State<AdminApp> with WidgetsBindingObserver {
  AdminController? c;
  String address =
      Platform.environment['MAQTOOP_API_URL'] ??
      const String.fromEnvironment(
        'MAQTOOP_API_URL',
        defaultValue: 'http://127.0.0.1:3000',
      );
  String? configError;
  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    configure();
  }

  void configure() {
    try {
      c = widget.controller ?? AdminController(AdminApi(Uri.parse(address)));
      c!.addListener(changed);
      configError = null;
    } catch (_) {
      configError = 'عنوان الخادم غير صالح. استخدم HTTPS أو عنوانًا محليًا.';
    }
  }

  void changed() {
    if (c?.signedIn != true || c!.suspended || c!.detail == null) {
      PaintingBinding.instance.imageCache.clear();
      PaintingBinding.instance.imageCache.clearLiveImages();
    }
    if (mounted) setState(() {});
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (c == null) return;
    if (state == AppLifecycleState.resumed) {
      unawaited(c!.resume());
    } else {
      c!.suspend();
    }
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    c?.removeListener(changed);
    if (widget.controller == null) c?.dispose();
    PaintingBinding.instance.imageCache.clear();
    PaintingBinding.instance.imageCache.clearLiveImages();
    super.dispose();
  }

  Future<void> connection(BuildContext context) async {
    final next = await showDialog<String>(
      context: context,
      builder: (_) => _AddressDialog(address: address),
    );
    if (next == null || !mounted) return;
    c?.removeListener(changed);
    if (widget.controller == null) c?.dispose();
    c = null;
    address = next;
    configure();
    setState(() {});
  }

  @override
  Widget build(BuildContext context) => MaterialApp(
    title: 'مقطوب للإدارة',
    debugShowCheckedModeBanner: false,
    locale: const Locale('ar'),
    supportedLocales: const [Locale('ar')],
    localizationsDelegates: GlobalMaterialLocalizations.delegates,
    theme: ThemeData(
      useMaterial3: true,
      fontFamily: 'Segoe UI',
      scaffoldBackgroundColor: canvas,
      appBarTheme: const AppBarTheme(
        backgroundColor: Colors.white,
        surfaceTintColor: Colors.transparent,
        scrolledUnderElevation: 0,
        elevation: 0,
      ),
      colorScheme: ColorScheme.fromSeed(
        seedColor: brandRed,
        primary: brandRed,
        surface: Colors.white,
      ),
      inputDecorationTheme: const InputDecorationTheme(
        border: OutlineInputBorder(
          borderRadius: BorderRadius.all(Radius.circular(10)),
        ),
        enabledBorder: OutlineInputBorder(
          borderRadius: BorderRadius.all(Radius.circular(10)),
          borderSide: BorderSide(color: Color(0xffd9dde5)),
        ),
        focusedBorder: OutlineInputBorder(
          borderRadius: BorderRadius.all(Radius.circular(10)),
          borderSide: BorderSide(color: brandRed, width: 1.5),
        ),
        filled: true,
        fillColor: Colors.white,
        contentPadding: EdgeInsets.symmetric(horizontal: 16, vertical: 16),
      ),
      filledButtonTheme: FilledButtonThemeData(
        style: FilledButton.styleFrom(
          minimumSize: const Size(0, 48),
          shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(10),
          ),
          textStyle: const TextStyle(fontSize: 15, fontWeight: FontWeight.w600),
        ),
      ),
    ),
    home: Builder(
      builder: (context) {
        if (c?.signedIn != true && c?.suspended != true) {
          return _Login(
            c: c,
            address: address,
            configError: configError,
            connection: () => connection(context),
          );
        }
        if (c!.suspended) {
          return Scaffold(
            body: Center(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  const Icon(Icons.lock_outline, size: 48),
                  const SizedBox(height: 16),
                  const Text('المراجعة محجوبة حتى التحقق من الجلسة'),
                  if (c!.error != null) Text(c!.error!),
                  TextButton(
                    onPressed: () => c!.resume(),
                    child: const Text('التحقق والمتابعة'),
                  ),
                  TextButton(
                    onPressed: () => c!.logout(),
                    child: const Text('تسجيل الخروج'),
                  ),
                ],
              ),
            ),
          );
        }
        return _Home(key: ValueKey(c!.session), c: c!);
      },
    ),
  );
}

class _AddressDialog extends StatefulWidget {
  const _AddressDialog({required this.address});
  final String address;
  @override
  State<_AddressDialog> createState() => _AddressDialogState();
}

class _AddressDialogState extends State<_AddressDialog> {
  late final field = TextEditingController(text: widget.address);
  @override
  void dispose() {
    field.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    title: const Text('الاتصال بالخادم'),
    content: SizedBox(
      width: 440,
      child: TextField(
        controller: field,
        textDirection: TextDirection.ltr,
        decoration: const InputDecoration(labelText: 'عنوان API'),
      ),
    ),
    actions: [
      TextButton(
        onPressed: () => Navigator.pop(context),
        child: const Text('رجوع'),
      ),
      FilledButton(
        onPressed: () => Navigator.pop(context, field.text.trim()),
        child: const Text('استخدام العنوان'),
      ),
    ],
  );
}

class _Login extends StatefulWidget {
  const _Login({
    required this.c,
    required this.address,
    required this.configError,
    required this.connection,
  });
  final AdminController? c;
  final String address;
  final String? configError;
  final VoidCallback connection;
  @override
  State<_Login> createState() => _LoginState();
}

class _LoginState extends State<_Login> {
  final user = TextEditingController(), password = TextEditingController();
  final form = GlobalKey<FormState>();
  bool obscure = true;
  @override
  void dispose() {
    user.dispose();
    password.clear();
    password.dispose();
    super.dispose();
  }

  Future<void> login() async {
    if (widget.c == null ||
        widget.c!.loginBusy ||
        !form.currentState!.validate()) {
      return;
    }
    final p = password.text;
    password.clear();
    await widget.c!.login(user.text.trim(), p);
  }

  @override
  Widget build(BuildContext context) => AdminLoginPanel(
    formKey: form,
    user: user,
    password: password,
    busy: widget.c?.loginBusy == true,
    disabled: widget.c == null,
    obscure: obscure,
    address: widget.address,
    error: widget.configError ?? widget.c?.error,
    onToggle: () => setState(() => obscure = !obscure),
    onLogin: login,
    onConfigure: widget.connection,
  );
}

class Notice extends StatelessWidget {
  const Notice(this.text, {super.key});
  final String text;
  @override
  Widget build(BuildContext context) => Container(
    width: double.infinity,
    margin: const EdgeInsets.only(bottom: 12),
    padding: const EdgeInsets.all(12),
    decoration: BoxDecoration(
      color: const Color(0xfffff2f4),
      border: Border.all(color: const Color(0xffebccd2)),
    ),
    child: Text(text, style: const TextStyle(color: Color(0xff94152a))),
  );
}

class PublicationGate extends StatelessWidget {
  const PublicationGate({super.key});
  @override
  Widget build(BuildContext context) => Container(
    margin: const EdgeInsets.fromLTRB(20, 0, 20, 12),
    padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
    decoration: BoxDecoration(
      color: Colors.white,
      border: Border.all(color: const Color(0xffe4e6eb)),
      borderRadius: BorderRadius.circular(10),
    ),
    child: const Row(
      children: [
        Icon(Icons.lock_outline, size: 18, color: Color(0xff5b6069)),
        SizedBox(width: 10),
        Expanded(
          child: Text(
            'النشر والبيع متوقفان — مراجعة داخلية فقط.',
            style: TextStyle(fontSize: 13, color: Color(0xff5b6069)),
          ),
        ),
      ],
    ),
  );
}

class _Home extends StatelessWidget {
  const _Home({super.key, required this.c});
  final AdminController c;
  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(
      title: Row(
        children: [
          Image.asset(
            'assets/maqtoop-logo-transparent.png',
            width: 100,
            height: 48,
            fit: BoxFit.contain,
            semanticLabel: 'مقطوب',
          ),
          const SizedBox(width: 16),
          const Text('المراجعة الداخلية'),
        ],
      ),
      actions: [
        TextButton.icon(
          key: const Key('refresh'),
          onPressed: c.pendingDecision != null || c.decisionBusy
              ? null
              : () => c.refresh(),
          icon: const Icon(Icons.refresh),
          label: const Text('تحديث'),
        ),
        TextButton.icon(
          key: const Key('logout'),
          onPressed: () => c.logout(),
          icon: const Icon(Icons.logout),
          label: const Text('خروج'),
        ),
        const SizedBox(width: 16),
      ],
    ),
    body: Column(
      children: [
        const PublicationGate(),
        if (c.error != null)
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 20),
            child: Notice(c.error!),
          ),
        if (c.notice != null)
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 20),
            child: Text(
              c.notice!,
              style: const TextStyle(color: Color(0xff08794c)),
            ),
          ),
        if (c.pendingDecision != null)
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 20),
            child: Row(
              children: [
                const Expanded(
                  child: Text(
                    'لم نتأكد من نتيجة القرار. أعد المحاولة بالطلب نفسه.',
                  ),
                ),
                FilledButton(
                  key: const Key('decision-retry'),
                  onPressed: c.decisionBusy ? null : c.retryDecision,
                  child: Text(
                    c.decisionBusy ? 'جارٍ التحقق…' : 'إعادة المحاولة',
                  ),
                ),
              ],
            ),
          ),
        Expanded(
          child: LayoutBuilder(
            builder: (context, size) {
              final list = _DraftList(c: c);
              final detail = c.detail == null
                  ? Center(
                      child: c.pendingDecision == null
                          ? const Text(
                              'اختر مسودة لعرض البيانات والصور ومراجعتها.',
                            )
                          : const Text(
                              'تحقق من نتيجة القرار السابق قبل بدء مراجعة جديدة.',
                            ),
                    )
                  : ReviewDetail(
                      key: ValueKey('${c.detail!.id}:${c.detail!.version}'),
                      c: c,
                    );
              if (size.maxWidth >= 1000) {
                return Row(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    SizedBox(width: 390, child: list),
                    const VerticalDivider(width: 1),
                    Expanded(child: detail),
                  ],
                );
              }
              return c.detail != null || c.pendingDecision != null
                  ? Column(
                      children: [
                        Align(
                          alignment: Alignment.centerRight,
                          child: TextButton.icon(
                            onPressed:
                                c.pendingDecision != null || c.decisionBusy
                                ? null
                                : c.closeDetail,
                            icon: const Icon(Icons.arrow_back),
                            label: const Text('قائمة المسودات'),
                          ),
                        ),
                        Expanded(child: detail),
                      ],
                    )
                  : list;
            },
          ),
        ),
      ],
    ),
  );
}

class _DraftList extends StatefulWidget {
  const _DraftList({required this.c});
  final AdminController c;
  @override
  State<_DraftList> createState() => _DraftListState();
}

class _DraftListState extends State<_DraftList> {
  late final search = TextEditingController(text: widget.c.query);
  final merchantSearch = TextEditingController(),
      branchSearch = TextEditingController();
  @override
  void dispose() {
    search.dispose();
    merchantSearch.dispose();
    branchSearch.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = widget.c;
    final blocked = c.pendingDecision != null || c.decisionBusy;
    final merchants = <String, MerchantOption>{
      for (final m in c.merchants) m.id: m,
      if (c.selectedMerchant != null)
        c.selectedMerchant!.id: c.selectedMerchant!,
    }.values.toList();
    final branches = <String, BranchOption>{
      for (final b in c.branches) b.id: b,
      if (c.selectedBranch != null) c.selectedBranch!.id: c.selectedBranch!,
    }.values.toList();
    return ListView(
      key: const Key('draft-scroll'),
      padding: const EdgeInsets.all(20),
      children: [
        const Text(
          'مسودات الجوالات',
          style: TextStyle(fontSize: 24, fontWeight: FontWeight.w700),
        ),
        const SizedBox(height: 16),
        TextField(
          key: const Key('draft-search'),
          controller: search,
          maxLength: 100,
          enabled: !blocked,
          onSubmitted: c.searchDrafts,
          decoration: InputDecoration(
            labelText: 'الماركة أو الموديل',
            suffixIcon: IconButton(
              tooltip: 'بحث المسودات',
              onPressed: blocked ? null : () => c.searchDrafts(search.text),
              icon: const Icon(Icons.search),
            ),
          ),
        ),
        DropdownButtonFormField<String>(
          key: ValueKey('state-${c.filterState}'),
          initialValue: c.filterState ?? 'pending_review',
          decoration: const InputDecoration(labelText: 'الحالة'),
          items: stateLabels.entries
              .map((e) => DropdownMenuItem(value: e.key, child: Text(e.value)))
              .toList(),
          onChanged: blocked ? null : (v) => c.setStateFilter(v!),
        ),
        const SizedBox(height: 12),
        ExpansionTile(
          key: const Key('advanced-filters'),
          initiallyExpanded: c.selectedMerchant != null,
          enabled: !blocked,
          tilePadding: EdgeInsets.zero,
          title: const Text(
            'التاجر والفرع',
            style: TextStyle(fontSize: 15, fontWeight: FontWeight.w600),
          ),
          subtitle: Text(
            c.selectedMerchant == null
                ? 'كل التجار والفروع'
                : '${c.selectedMerchant!.label} • ${c.selectedBranch?.label ?? "كل الفروع"}',
            style: const TextStyle(fontSize: 12),
          ),
          children: [
            TextField(
              controller: merchantSearch,
              maxLength: 100,
              enabled: !blocked,
              onSubmitted: (v) => c.loadMerchants(q: v),
              decoration: InputDecoration(
                labelText: 'بحث التجار',
                suffixIcon: IconButton(
                  tooltip: 'بحث التجار',
                  onPressed: blocked
                      ? null
                      : () => c.loadMerchants(q: merchantSearch.text),
                  icon: const Icon(Icons.search),
                ),
              ),
            ),
            DropdownButtonFormField<String>(
              key: ValueKey(
                'merchant-${c.selectedMerchant?.id}-${merchants.map((e) => e.id).join(',')}',
              ),
              initialValue: c.selectedMerchant?.id ?? '',
              isExpanded: true,
              decoration: const InputDecoration(labelText: 'التاجر'),
              items: [
                const DropdownMenuItem<String>(
                  value: '',
                  child: Text('كل التجار'),
                ),
                ...merchants.map(
                  (m) => DropdownMenuItem(
                    value: m.id,
                    child: Text(m.label, overflow: TextOverflow.ellipsis),
                  ),
                ),
              ],
              onChanged: blocked
                  ? null
                  : (id) {
                      branchSearch.clear();
                      c.selectMerchant(
                        id == null || id.isEmpty
                            ? null
                            : merchants.firstWhere((m) => m.id == id),
                      );
                    },
            ),
            if (c.merchantBusy) const LinearProgressIndicator(),
            if (c.merchantCursor != null)
              TextButton(
                onPressed: blocked || c.merchantBusy
                    ? null
                    : () => c.loadMerchants(more: true),
                child: const Text('تحميل تجار إضافيين'),
              ),
            if (c.selectedMerchant != null) ...[
              const SizedBox(height: 12),
              TextField(
                controller: branchSearch,
                maxLength: 100,
                enabled: !blocked,
                onSubmitted: (v) => c.loadBranches(q: v),
                decoration: InputDecoration(
                  labelText: 'بحث الفروع',
                  suffixIcon: IconButton(
                    tooltip: 'بحث الفروع',
                    onPressed: blocked
                        ? null
                        : () => c.loadBranches(q: branchSearch.text),
                    icon: const Icon(Icons.search),
                  ),
                ),
              ),
              DropdownButtonFormField<String>(
                key: ValueKey(
                  'branch-${c.selectedBranch?.id}-${branches.map((e) => e.id).join(',')}',
                ),
                initialValue: c.selectedBranch?.id ?? '',
                decoration: const InputDecoration(labelText: 'الفرع'),
                items: [
                  const DropdownMenuItem<String>(
                    value: '',
                    child: Text('كل الفروع'),
                  ),
                  ...branches.map(
                    (b) => DropdownMenuItem(value: b.id, child: Text(b.label)),
                  ),
                ],
                onChanged: blocked
                    ? null
                    : (id) => c.selectBranch(
                        id == null || id.isEmpty
                            ? null
                            : branches.firstWhere((b) => b.id == id),
                      ),
              ),
              if (c.branchBusy) const LinearProgressIndicator(),
              if (c.branchCursor != null)
                TextButton(
                  onPressed: blocked || c.branchBusy
                      ? null
                      : () => c.loadBranches(more: true),
                  child: const Text('تحميل فروع إضافية'),
                ),
            ],
          ],
        ),
        const SizedBox(height: 20),
        if (c.listBusy) const LinearProgressIndicator(),
        if (c.drafts.isEmpty && !c.listBusy)
          const Padding(
            padding: EdgeInsets.all(20),
            child: Text('لا توجد مسودات بهذه التصفية.'),
          ),
        ...c.drafts.map(
          (d) => Container(
            margin: const EdgeInsets.only(bottom: 8),
            decoration: BoxDecoration(
              color: Colors.white,
              border: Border(
                right: BorderSide(
                  width: 3,
                  color: c.detail?.id == d.id ? brandRed : Colors.transparent,
                ),
              ),
            ),
            child: Material(
              color: Colors.transparent,
              child: ListTile(
                key: Key('draft-open-${d.id}'),
                selected: c.detail?.id == d.id,
                title: Text(
                  d.title,
                  style: const TextStyle(fontWeight: FontWeight.w600),
                ),
                subtitle: Text(
                  '${d.merchantName ?? 'التاجر ${d.merchantId ?? ''}'} • الفرع ${d.branchId}\n${stateLabels[d.state] ?? d.state} • نسخة ${d.revision}',
                ),
                isThreeLine: true,
                trailing: const Icon(Icons.chevron_left),
                onTap: blocked ? null : () => c.openDetail(d),
              ),
            ),
          ),
        ),
        if (c.draftCursor != null)
          OutlinedButton(
            onPressed: blocked || c.listBusy ? null : () => c.loadMoreDrafts(),
            child: const Text('تحميل مسودات إضافية'),
          ),
      ],
    );
  }
}

String valueText(dynamic value) => value == null
    ? 'غير موجود'
    : value is String
    ? value
    : jsonEncode(value);
