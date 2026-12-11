import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:material_ui/material_ui.dart';

import 'api.dart';
import 'controller.dart';
import 'draft_editor.dart';
import 'draft_editor_panel.dart';

part 'mobile_home.dart';
part 'mobile_history.dart';

const brandRed = Color(0xffe60022);
const ink = Color(0xff171a20);
const canvas = Color(0xfff6f6f8);
const stateLabels = <String, String>{
  'draft': 'مسودة',
  'pending_review': 'قيد المراجعة',
  'changes_requested': 'مطلوب تعديل',
  'withdrawn': 'مسحوبة',
  'rejected': 'مرفوضة',
};

class MyApp extends StatefulWidget {
  const MyApp({super.key, this.controller, this.imagePicker, this.mobile});
  final MerchantController? controller;
  final Future<PickedDraftImage?> Function()? imagePicker;
  final bool? mobile;
  @override
  State<MyApp> createState() => _MyAppState();
}

class _MyAppState extends State<MyApp> with WidgetsBindingObserver {
  bool get _mobile => widget.mobile ?? (Platform.isAndroid || Platform.isIOS);
  MerchantController? _controller;
  String _address =
      Platform.environment['MAQTOOP_API_URL'] ??
      const String.fromEnvironment(
        'MAQTOOP_API_URL',
        defaultValue: 'http://127.0.0.1:3000',
      );
  String? _configurationError;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    _configureController();
  }

  void _configureController() {
    try {
      _controller =
          widget.controller ??
          MerchantController(MerchantApi(Uri.parse(_address)));
      _controller!.addListener(_changed);
      _configurationError = null;
    } catch (_) {
      _configurationError =
          'عنوان الخادم غير صالح. استخدم HTTPS أو عنوانًا محليًا للتجربة.';
    }
  }

  void _changed() {
    if (_controller?.signedIn != true ||
        _controller?.detail == null ||
        _controller!.suspended) {
      PaintingBinding.instance.imageCache.clear();
      PaintingBinding.instance.imageCache.clearLiveImages();
    }
    if (mounted) setState(() {});
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    final controller = _controller;
    if (controller == null || !controller.signedIn) return;
    // The owned file dialog covers all private content. Its completion performs
    // a fresh authorization check before accepting any selected bytes.
    if (controller.nativeFileDialogOpen &&
        (state == AppLifecycleState.inactive ||
            state == AppLifecycleState.resumed)) {
      return;
    }
    if (state == AppLifecycleState.resumed) {
      unawaited(controller.resume());
    } else {
      controller.suspend();
    }
  }

  Future<void> _editAddress(BuildContext dialogContext) async {
    final result = await showDialog<String>(
      context: dialogContext,
      builder: (_) => _ConnectionDialog(address: _address),
    );
    if (!mounted || result == null) return;
    _controller?.removeListener(_changed);
    if (widget.controller == null) _controller?.dispose();
    _controller = null;
    _address = result;
    _configureController();
    setState(() {});
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _controller?.removeListener(_changed);
    if (widget.controller == null) _controller?.dispose();
    PaintingBinding.instance.imageCache.clear();
    PaintingBinding.instance.imageCache.clearLiveImages();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => MaterialApp(
    debugShowCheckedModeBanner: false,
    title: 'مقطوب للتجار',
    locale: const Locale('ar'),
    supportedLocales: const [Locale('ar')],
    localizationsDelegates: GlobalMaterialLocalizations.delegates,
    theme: ThemeData(
      useMaterial3: true,
      scaffoldBackgroundColor: canvas,
      fontFamily: _mobile ? 'packages/maqtoop_ui/Maqtoob' : 'Segoe UI',
      fontFamilyFallback: _mobile
          ? const ['packages/maqtoop_ui/MaqtoobLatin']
          : null,
      colorScheme: ColorScheme.fromSeed(
        seedColor: brandRed,
        primary: brandRed,
        surface: Colors.white,
      ),
      inputDecorationTheme: const InputDecorationTheme(
        border: OutlineInputBorder(),
        filled: true,
        fillColor: Colors.white,
        contentPadding: EdgeInsets.symmetric(horizontal: 16, vertical: 16),
      ),
    ),
    home: Builder(
      builder: (homeContext) => _controller?.signedIn == true
          ? Stack(
              fit: StackFit.expand,
              children: [
                Offstage(
                  offstage: _controller!.nativeFileDialogOpen,
                  child: _MerchantHome(
                    controller: _controller!,
                    imagePicker: widget.imagePicker,
                    mobile: _mobile,
                  ),
                ),
                if (_controller!.nativeFileDialogOpen)
                  const Material(
                    color: canvas,
                    child: Center(
                      child: Text(
                        'اختيار صورة خاصة — نتحقق من الصلاحية عند العودة',
                      ),
                    ),
                  ),
              ],
            )
          : _Login(
              controller: _controller,
              error: _configurationError,
              address: _address,
              configure: () => _editAddress(homeContext),
              mobile: _mobile,
            ),
    ),
  );
}

class _ConnectionDialog extends StatefulWidget {
  const _ConnectionDialog({required this.address});
  final String address;
  @override
  State<_ConnectionDialog> createState() => _ConnectionDialogState();
}

class _ConnectionDialogState extends State<_ConnectionDialog> {
  late final TextEditingController field = TextEditingController(
    text: widget.address,
  );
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
        decoration: const InputDecoration(
          labelText: 'عنوان API',
          hintText: 'https://api.example.com',
        ),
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
    required this.controller,
    required this.error,
    required this.address,
    required this.configure,
    required this.mobile,
  });
  final MerchantController? controller;
  final String? error;
  final String address;
  final Future<void> Function() configure;
  final bool mobile;
  @override
  State<_Login> createState() => _LoginState();
}

class _LoginState extends State<_Login> {
  final _user = TextEditingController();
  final _password = TextEditingController();
  final _form = GlobalKey<FormState>();
  bool _obscure = true;
  Future<void> _login() async {
    if (widget.controller == null ||
        widget.controller!.loginBusy ||
        !_form.currentState!.validate()) {
      return;
    }
    final password = _password.text;
    _password.clear();
    await widget.controller!.login(_user.text.trim(), password);
  }

  @override
  void dispose() {
    _user.dispose();
    _password.clear();
    _password.dispose();
    super.dispose();
  }

  Widget _mobileLogin(bool busy) => Scaffold(
    key: const Key('merchant-M01'),
    appBar: AppBar(
      title: const Text(
        'دخول التاجر',
        style: TextStyle(fontSize: 13, fontWeight: FontWeight.w700),
      ),
      centerTitle: true,
      toolbarHeight: 46,
      backgroundColor: Colors.white,
      surfaceTintColor: Colors.transparent,
      actions: [
        IconButton(
          tooltip: 'إعداد الاتصال',
          onPressed: busy ? null : widget.configure,
          icon: const _MerchantIcon('b771326021fb6333fe8c'),
        ),
      ],
    ),
    body: SafeArea(
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 440),
          child: Column(
            children: [
              Expanded(
                child: SingleChildScrollView(
                  padding: const EdgeInsets.all(11),
                  child: Form(
                    key: _form,
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        const _PhoneCard(
                          child: Padding(
                            padding: EdgeInsets.all(11),
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text(
                                  'دخول إلى نظام التاجر',
                                  style: TextStyle(
                                    fontSize: 12,
                                    fontWeight: FontWeight.w700,
                                  ),
                                ),
                                SizedBox(height: 4),
                                Text(
                                  'استخدم حساب متجرك المعتمد لدى مقطوب.',
                                  style: TextStyle(
                                    fontSize: 10,
                                    color: Color(0xff626775),
                                  ),
                                ),
                              ],
                            ),
                          ),
                        ),
                        const Text(
                          'اسم المستخدم',
                          style: TextStyle(
                            fontSize: 10,
                            fontWeight: FontWeight.w700,
                          ),
                        ),
                        const SizedBox(height: 3),
                        TextFormField(
                          key: const Key('loginName'),
                          controller: _user,
                          enabled: !busy,
                          textDirection: TextDirection.ltr,
                          textInputAction: TextInputAction.next,
                          autofillHints: const [AutofillHints.username],
                          style: const TextStyle(fontSize: 11),
                          decoration: _merchantLoginField(
                            'اسم المستخدم',
                            const _MerchantIcon('c2fba95f479cb092b420'),
                          ),
                          validator: (value) => (value ?? '').trim().isEmpty
                              ? 'أدخل اسم المستخدم'
                              : null,
                        ),
                        const SizedBox(height: 7),
                        const Text(
                          'كلمة المرور',
                          style: TextStyle(
                            fontSize: 10,
                            fontWeight: FontWeight.w700,
                          ),
                        ),
                        const SizedBox(height: 3),
                        TextFormField(
                          key: const Key('password'),
                          controller: _password,
                          enabled: !busy,
                          obscureText: _obscure,
                          textDirection: TextDirection.ltr,
                          autofillHints: const [AutofillHints.password],
                          style: const TextStyle(fontSize: 11),
                          decoration: _merchantLoginField(
                            'كلمة المرور',
                            IconButton(
                              tooltip: _obscure
                                  ? 'إظهار كلمة المرور'
                                  : 'إخفاء كلمة المرور',
                              onPressed: busy
                                  ? null
                                  : () => setState(() => _obscure = !_obscure),
                              icon: _obscure
                                  ? const _MerchantIcon('72e5d2858739d65a5e67')
                                  : const Icon(
                                      Icons.visibility_off_outlined,
                                      size: 16,
                                    ),
                            ),
                          ),
                          onFieldSubmitted: (_) => _login(),
                          validator: (value) =>
                              (value ?? '').isEmpty ? 'أدخل كلمة المرور' : null,
                        ),
                        if (widget.error ?? widget.controller?.error
                            case final String error) ...[
                          const SizedBox(height: 8),
                          _Notice(error, error: true),
                        ],
                        TextButton(
                          onPressed: busy
                              ? null
                              : () => Navigator.of(context).push(
                                  MaterialPageRoute<void>(
                                    builder: (_) => const _AccountApproval(),
                                  ),
                                ),
                          child: const Text(
                            'حالة اعتماد الحساب',
                            style: TextStyle(fontSize: 11),
                          ),
                        ),
                        const DecoratedBox(
                          decoration: BoxDecoration(
                            color: Color(0xffeaf0ff),
                            borderRadius: BorderRadius.all(Radius.circular(9)),
                          ),
                          child: Padding(
                            padding: EdgeInsets.all(9),
                            child: Text(
                              'إذا كان حسابك بانتظار الاعتماد، تواصل مع إدارة مقطوب.',
                              style: TextStyle(
                                fontSize: 10,
                                color: Color(0xff2454aa),
                              ),
                            ),
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
              Container(
                width: double.infinity,
                color: Colors.white,
                padding: const EdgeInsets.fromLTRB(11, 8, 11, 9),
                child: FilledButton(
                  key: const Key('signIn'),
                  style: FilledButton.styleFrom(
                    minimumSize: const Size.fromHeight(31),
                    shape: RoundedRectangleBorder(
                      borderRadius: BorderRadius.circular(8),
                    ),
                    textStyle: const TextStyle(
                      fontSize: 11,
                      fontWeight: FontWeight.w700,
                      fontFamily: 'packages/maqtoop_ui/Maqtoob',
                    ),
                  ),
                  onPressed: busy || widget.controller == null ? null : _login,
                  child: Text(busy ? 'جارٍ تسجيل الدخول…' : 'دخول'),
                ),
              ),
            ],
          ),
        ),
      ),
    ),
  );

  InputDecoration _merchantLoginField(String label, Widget icon) {
    final border = OutlineInputBorder(
      borderSide: const BorderSide(color: Color(0xffdedfe6)),
      borderRadius: BorderRadius.circular(8),
    );
    return InputDecoration(
      label: Semantics(label: label, child: const SizedBox.shrink()),
      isDense: true,
      filled: true,
      fillColor: Colors.white,
      contentPadding: const EdgeInsets.symmetric(horizontal: 9, vertical: 7),
      suffixIcon: Center(widthFactor: 1, child: icon),
      suffixIconConstraints: const BoxConstraints(minWidth: 30, minHeight: 30),
      border: border,
      enabledBorder: border,
    );
  }

  @override
  Widget build(BuildContext context) {
    final busy = widget.controller?.loginBusy == true;
    if (widget.mobile) return _mobileLogin(busy);
    return Scaffold(
      key: widget.mobile ? const Key('merchant-M01') : null,
      body: Center(
        child: SingleChildScrollView(
          padding: const EdgeInsets.all(24),
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 960),
            child: LayoutBuilder(
              builder: (context, size) {
                final form = Container(
                  constraints: const BoxConstraints(maxWidth: 460),
                  padding: const EdgeInsets.all(28),
                  color: Colors.white,
                  child: Form(
                    key: _form,
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        if (widget.mobile)
                          const _MerchantBrand()
                        else
                          const Text(
                            'مقطوب',
                            style: TextStyle(
                              fontSize: 42,
                              color: brandRed,
                              fontWeight: FontWeight.w800,
                            ),
                          ),
                        const SizedBox(height: 8),
                        Text(
                          widget.mobile
                              ? 'دخول إلى نظام التاجر'
                              : 'مساحة التاجر',
                          style: const TextStyle(
                            fontSize: 25,
                            fontWeight: FontWeight.bold,
                            color: ink,
                          ),
                        ),
                        const SizedBox(height: 8),
                        const Text('سجّل الدخول لعرض فروعك ومسودات الجوالات.'),
                        const SizedBox(height: 28),
                        TextFormField(
                          key: const Key('loginName'),
                          controller: _user,
                          enabled: !busy,
                          textDirection: TextDirection.ltr,
                          autofillHints: const [AutofillHints.username],
                          decoration: const InputDecoration(
                            labelText: 'اسم المستخدم',
                          ),
                          validator: (value) => (value ?? '').trim().isEmpty
                              ? 'أدخل اسم المستخدم'
                              : null,
                        ),
                        const SizedBox(height: 18),
                        TextFormField(
                          key: const Key('password'),
                          controller: _password,
                          enabled: !busy,
                          obscureText: _obscure,
                          textDirection: TextDirection.ltr,
                          autofillHints: const [AutofillHints.password],
                          decoration: InputDecoration(
                            labelText: 'كلمة المرور',
                            suffixIcon: IconButton(
                              tooltip: _obscure
                                  ? 'إظهار كلمة المرور'
                                  : 'إخفاء كلمة المرور',
                              onPressed: busy
                                  ? null
                                  : () => setState(() => _obscure = !_obscure),
                              icon: Icon(
                                _obscure
                                    ? Icons.visibility_outlined
                                    : Icons.visibility_off_outlined,
                              ),
                            ),
                          ),
                          onFieldSubmitted: (_) => _login(),
                          validator: (value) =>
                              (value ?? '').isEmpty ? 'أدخل كلمة المرور' : null,
                        ),
                        if (widget.error ?? widget.controller?.error
                            case final String error) ...[
                          const SizedBox(height: 16),
                          _Notice(error, error: true),
                        ],
                        const SizedBox(height: 24),
                        FilledButton(
                          key: const Key('signIn'),
                          onPressed: busy || widget.controller == null
                              ? null
                              : _login,
                          child: Padding(
                            padding: const EdgeInsets.all(13),
                            child: busy
                                ? const SizedBox(
                                    width: 20,
                                    height: 20,
                                    child: CircularProgressIndicator(
                                      strokeWidth: 2,
                                      color: Colors.white,
                                    ),
                                  )
                                : const Text('تسجيل الدخول'),
                          ),
                        ),
                        const SizedBox(height: 16),
                        const Text(
                          'تبقى الجلسة في ذاكرة التطبيق فقط. يلزم الدخول مجددًا عند إغلاقه.',
                          style: TextStyle(fontSize: 12, color: Colors.black54),
                        ),
                        TextButton(
                          onPressed: busy ? null : widget.configure,
                          child: const Text('إعداد الاتصال'),
                        ),
                        if (widget.mobile)
                          TextButton(
                            onPressed: busy
                                ? null
                                : () => Navigator.of(context).push(
                                    MaterialPageRoute<void>(
                                      builder: (_) => const _AccountApproval(),
                                    ),
                                  ),
                            child: const Text('حالة اعتماد الحساب'),
                          ),
                        Text(
                          widget.address,
                          textDirection: TextDirection.ltr,
                          textAlign: TextAlign.center,
                          style: const TextStyle(
                            fontSize: 11,
                            color: Colors.black54,
                          ),
                        ),
                      ],
                    ),
                  ),
                );
                if (size.maxWidth < 760) return form;
                return Row(
                  children: [
                    Expanded(child: form),
                    const SizedBox(width: 28),
                    Expanded(
                      child: Container(
                        padding: const EdgeInsets.all(32),
                        color: ink,
                        child: const Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Icon(
                              Icons.phone_android_rounded,
                              size: 80,
                              color: Colors.white,
                            ),
                            SizedBox(height: 28),
                            Text(
                              'الجوالات، من مسودتك إلى المراجعة',
                              style: TextStyle(
                                fontSize: 30,
                                color: Colors.white,
                                fontWeight: FontWeight.bold,
                              ),
                            ),
                            SizedBox(height: 20),
                            Text(
                              'الفروع المخوّلة\nالمواصفات والصور الخاصة\nملاحظات المراجعة',
                              style: TextStyle(
                                fontSize: 17,
                                color: Colors.white70,
                                height: 2,
                              ),
                            ),
                            SizedBox(height: 28),
                            Text(
                              'عرض داخلي فقط؛ النشر والبيع متوقفان.',
                              style: TextStyle(color: Colors.white70),
                            ),
                          ],
                        ),
                      ),
                    ),
                  ],
                );
              },
            ),
          ),
        ),
      ),
    );
  }
}

class _MerchantHome extends StatefulWidget {
  const _MerchantHome({
    required this.controller,
    this.imagePicker,
    required this.mobile,
  });
  final MerchantController controller;
  final Future<PickedDraftImage?> Function()? imagePicker;
  final bool mobile;
  @override
  State<_MerchantHome> createState() => _MerchantHomeState();
}

class _MerchantHomeState extends State<_MerchantHome> {
  final _branchSearch = TextEditingController();
  final _draftSearch = TextEditingController();
  Timer? _branchDebounce;
  Timer? _draftDebounce;
  bool _detailRequested = false;
  DraftEditorController? _editor;
  final _phoneRoutes = <String>['M03'];
  bool _history = false;
  MerchantController get c => widget.controller;
  @override
  void didUpdateWidget(covariant _MerchantHome oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (c.detail == null && !c.detailBusy) _detailRequested = false;
    if (_editor != null && !_editor!.active) _disposeEditor();
    if (c.suspended || c.selectedBranch == null) {
      _history = false;
      _phoneRoutes
        ..clear()
        ..add('M03');
    }
  }

  void _editorChanged() {
    if (mounted) setState(() {});
  }

  void _disposeEditor() {
    _editor?.removeListener(_editorChanged);
    _editor?.dispose();
    _editor = null;
  }

  void _startEditor([DraftItem? initial]) {
    final branchId = c.selectedBranch?.id;
    if (branchId == null || c.suspended) return;
    _disposeEditor();
    c.closeDetail();
    _editor = DraftEditorController(
      owner: c,
      branchId: branchId,
      initial: initial,
    )..addListener(_editorChanged);
    setState(() {
      _detailRequested = false;
      _history = false;
      if (widget.mobile && _phoneRoutes.last != 'M09') _phoneRoutes.add('M09');
    });
  }

  void _closeEditor() {
    _disposeEditor();
    setState(() => _detailRequested = false);
    if (c.selectedBranch != null && !c.suspended) {
      unawaited(c.searchDrafts(c.query));
    }
  }

  void _routePhone(String id, {bool replace = false}) {
    setState(() {
      _history = false;
      if (replace) _phoneRoutes.clear();
      if (_phoneRoutes.isEmpty || _phoneRoutes.last != id) _phoneRoutes.add(id);
    });
  }

  Future<void> _backPhone() async {
    if (_history) {
      setState(() => _history = false);
    } else if (_editor != null && _phoneRoutes.last != 'M09') {
      if (_editor!.busy) return;
      setState(() => _phoneRoutes.removeLast());
    } else if (_editor != null) {
      if (_editor!.busy || _editor!.hasPending) return;
      if (_editor!.dirty) {
        final leave = await showDialog<bool>(
          context: context,
          builder: (dialog) => AlertDialog(
            title: const Text('تعديلات غير محفوظة'),
            content: const Text('ستُفقد تعديلات النموذج الحالية عند الرجوع.'),
            actions: [
              TextButton(
                onPressed: () => Navigator.pop(dialog),
                child: const Text('متابعة التحرير'),
              ),
              FilledButton(
                onPressed: () => Navigator.pop(dialog, true),
                child: const Text('تجاهل والرجوع'),
              ),
            ],
          ),
        );
        if (!mounted || leave != true || _editor == null) return;
      }
      _closeEditor();
    } else if (_detailRequested && _phoneRoutes.last == 'M09') {
      _back();
    } else if (_phoneRoutes.length > 1) {
      setState(() => _phoneRoutes.removeLast());
    } else {
      _routePhone('M03', replace: true);
    }
  }

  Future<void> _submitPhoneDraft(
    DraftEditorController editor, {
    bool retry = false,
  }) async {
    await (retry ? editor.retry() : editor.submit());
    final saved = editor.saved;
    if (!mounted ||
        !editor.active ||
        saved?.state != 'pending_review' ||
        _phoneRoutes.last != 'M13') {
      return;
    }
    setState(() {
      _phoneRoutes
        ..clear()
        ..addAll(['M09', 'M14']);
    });
  }

  @override
  void dispose() {
    _disposeEditor();
    _branchDebounce?.cancel();
    _draftDebounce?.cancel();
    _branchSearch.dispose();
    _draftSearch.dispose();
    super.dispose();
  }

  void _choose(BranchOption branch) {
    _draftDebounce?.cancel();
    _draftSearch.clear();
    setState(() {
      _detailRequested = false;
      _history = false;
      if (widget.mobile) {
        _phoneRoutes
          ..clear()
          ..add('M03');
      }
    });
    unawaited(c.selectBranch(branch));
  }

  void _open(DraftItem item) {
    setState(() => _detailRequested = true);
    unawaited(c.openDetail(item));
  }

  void _back() {
    c.closeDetail();
    setState(() {
      _detailRequested = false;
      _history = false;
    });
  }

  Future<void> _refresh() async {
    if (_editor != null) {
      await c.revalidateEditingAccess();
      return;
    }
    _branchDebounce?.cancel();
    _draftDebounce?.cancel();
    _branchSearch.clear();
    _draftSearch.clear();
    _detailRequested = false;
    await c.refresh();
  }

  Future<void> _showMerchantOrders() async {
    final session = c.session;
    if (session == null || c.suspended) return;
    try {
      final orders = await c.api.orders(session.token);
      if (!mounted) return;
      await showModalBottomSheet<void>(
        context: context,
        isScrollControlled: true,
        builder: (ctx) => SafeArea(
          child: SizedBox(
            height: MediaQuery.sizeOf(ctx).height * .7,
            child: Column(
              children: [
                const Padding(
                  padding: EdgeInsets.all(16),
                  child: Text(
                    'طلبات العملاء والمستحقات',
                    style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold),
                  ),
                ),
                Expanded(
                  child: orders.isEmpty
                      ? const Center(
                          child: Text('لا توجد طلبات مخصصة لمتجرك بعد.'),
                        )
                      : ListView.builder(
                          itemCount: orders.length,
                          itemBuilder: (_, i) {
                            final o = orders[i];
                            return ListTile(
                              title: Text(
                                'طلب #${o['orderId']} · ${o['skuName']}',
                              ),
                              subtitle: Text(
                                '${o['branchName']} · المبلغ: ${o['price']} · المستحق: ${o['payable'] ?? 'عند التسليم'}'
                                '${o['pickupCode'] != null ? ' · رمز الاستلام: ${o['pickupCode']}' : ''}',
                              ),
                              trailing: Text(
                                o['delivered'] == true
                                    ? 'مسلّم'
                                    : o['pickedUp'] == true
                                    ? 'مع المندوب'
                                    : 'جاهز',
                              ),
                            );
                          },
                        ),
                ),
              ],
            ),
          ),
        ),
      );
    } catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text(e.toString())));
      }
    }
  }

  Widget _branches() => Column(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      const Text(
        'الفروع المخوّلة',
        style: TextStyle(fontSize: 19, fontWeight: FontWeight.bold),
      ),
      const SizedBox(height: 14),
      TextField(
        key: const Key('branchSearch'),
        controller: _branchSearch,
        decoration: const InputDecoration(
          labelText: 'ابحث عن فرع',
          prefixIcon: Icon(Icons.search),
        ),
        onChanged: (value) {
          _branchDebounce?.cancel();
          _branchDebounce = Timer(
            const Duration(milliseconds: 350),
            () => c.loadBranches(q: value),
          );
        },
      ),
      const SizedBox(height: 12),
      Expanded(
        child: ListView(
          children: [
            for (final branch in c.branches)
              Padding(
                padding: const EdgeInsets.only(bottom: 6),
                child: ListTile(
                  key: Key('branch-${branch.id}'),
                  selected: c.selectedBranch?.id == branch.id,
                  selectedTileColor: brandRed.withValues(alpha: .08),
                  leading: const Icon(Icons.storefront_outlined),
                  title: Text(branch.label),
                  onTap: () => _choose(branch),
                ),
              ),
            if (c.branchBusy)
              const Padding(
                padding: EdgeInsets.all(20),
                child: Center(child: CircularProgressIndicator()),
              ),
            if (!c.branchBusy && c.branches.isEmpty)
              const Padding(
                padding: EdgeInsets.all(16),
                child: Text('لا توجد فروع ظاهرة لك بهذه التصفية.'),
              ),
            if (c.branchCursor != null)
              TextButton(
                onPressed: c.branchBusy
                    ? null
                    : () => c.loadBranches(more: true, q: _branchSearch.text),
                child: const Text('المزيد من الفروع'),
              ),
          ],
        ),
      ),
    ],
  );

  Widget _list() {
    if (c.selectedBranch == null) {
      return const _Empty(Icons.storefront_outlined, 'اختر فرعًا لعرض مسوداتك');
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Row(
          children: [
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    widget.mobile ? 'منتجات التاجر' : 'مسوداتي',
                    style: Theme.of(context).textTheme.headlineSmall,
                  ),
                  Text(
                    c.selectedBranch!.label,
                    style: const TextStyle(color: Colors.black54),
                  ),
                ],
              ),
            ),
            const SizedBox(width: 8),
            FilledButton.icon(
              key: const Key('newDraft'),
              onPressed: () => _startEditor(),
              icon: const Icon(Icons.add),
              label: const Text('مسودة جديدة'),
            ),
          ],
        ),
        const SizedBox(height: 16),
        TextField(
          key: const Key('draftSearch'),
          controller: _draftSearch,
          decoration: const InputDecoration(
            labelText: 'ابحث بالماركة أو الموديل',
            prefixIcon: Icon(Icons.search),
          ),
          onChanged: (value) {
            _draftDebounce?.cancel();
            _draftDebounce = Timer(
              const Duration(milliseconds: 350),
              () => c.searchDrafts(value),
            );
          },
        ),
        const SizedBox(height: 10),
        Row(
          children: [
            const Text('الحالة: '),
            const SizedBox(width: 12),
            Expanded(
              child: DropdownButton<String>(
                key: const Key('stateFilter'),
                isExpanded: true,
                value: c.filterState ?? '',
                items: [
                  const DropdownMenuItem(value: '', child: Text('كل الحالات')),
                  ...stateLabels.entries.map(
                    (e) => DropdownMenuItem(value: e.key, child: Text(e.value)),
                  ),
                ],
                onChanged: (value) =>
                    c.setStateFilter(value == '' ? null : value),
              ),
            ),
          ],
        ),
        const SizedBox(height: 8),
        Expanded(
          child: c.drafts.isEmpty
              ? c.listBusy
                    ? const Center(child: CircularProgressIndicator())
                    : const _Empty(
                        Icons.drafts_outlined,
                        'لا توجد مسودات بهذه التصفية',
                      )
              : ListView.separated(
                  key: const Key('draftList'),
                  itemCount: c.drafts.length + 1,
                  separatorBuilder: (_, _) => const SizedBox(height: 8),
                  itemBuilder: (context, index) {
                    if (index == c.drafts.length) {
                      return Padding(
                        padding: const EdgeInsets.all(12),
                        child: c.listBusy
                            ? const Center(child: CircularProgressIndicator())
                            : c.draftCursor != null
                            ? OutlinedButton(
                                key: const Key('moreDrafts'),
                                onPressed: c.loadMoreDrafts,
                                child: const Text('تحميل المزيد'),
                              )
                            : const SizedBox.shrink(),
                      );
                    }
                    final item = c.drafts[index];
                    return Material(
                      color: Colors.white,
                      borderRadius: BorderRadius.circular(10),
                      child: ListTile(
                        key: Key('draft-${item.id}'),
                        contentPadding: const EdgeInsets.symmetric(
                          horizontal: 16,
                          vertical: 10,
                        ),
                        leading: const Icon(
                          Icons.phone_android,
                          color: brandRed,
                        ),
                        title: Text(
                          item.title,
                          style: const TextStyle(fontWeight: FontWeight.w600),
                        ),
                        subtitle: Padding(
                          padding: const EdgeInsets.only(top: 8),
                          child: Wrap(
                            spacing: 12,
                            runSpacing: 8,
                            children: [
                              Text(
                                '${item.content['storageGb']} GB • ${item.content['color']}',
                              ),
                              _StateBadge(item.state),
                            ],
                          ),
                        ),
                        trailing: const Icon(Icons.chevron_left),
                        onTap: () => _open(item),
                      ),
                    );
                  },
                ),
        ),
      ],
    );
  }

  Widget _details() {
    final draft = c.detail;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Row(
          children: [
            IconButton(
              key: const Key('closeDetail'),
              tooltip: 'العودة للمسودات',
              onPressed: _back,
              icon: const Icon(Icons.arrow_forward),
            ),
            const Expanded(
              child: Text(
                'تفاصيل المسودة',
                style: TextStyle(fontSize: 20, fontWeight: FontWeight.bold),
              ),
            ),
          ],
        ),
        if (draft != null &&
            const [
              'draft',
              'changes_requested',
              'withdrawn',
              'pending_review',
            ].contains(draft.state))
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 8),
            child: OutlinedButton.icon(
              key: Key(
                draft.state == 'pending_review' ? 'reviewDraft' : 'editDraft',
              ),
              onPressed: c.detailBusy ? null : () => _startEditor(draft),
              icon: Icon(
                draft.state == 'pending_review'
                    ? Icons.rate_review
                    : Icons.edit,
              ),
              label: Text(
                draft.state == 'pending_review'
                    ? 'متابعة المراجعة الداخلية'
                    : 'تعديل المسودة',
              ),
            ),
          ),
        if (widget.mobile && draft != null && !c.detailBusy)
          Wrap(
            spacing: 8,
            children: [
              OutlinedButton(
                onPressed: () => setState(() => _history = true),
                child: const Text('سجل النسخ والمقارنة'),
              ),
              OutlinedButton(
                onPressed: () => _routePhone('M15'),
                child: const Text('سعر الصنف وسعر الصرف'),
              ),
            ],
          ),
        Expanded(
          child: c.detailBusy
              ? const Center(child: CircularProgressIndicator())
              : draft == null
              ? const _Empty(Icons.phone_android, 'اختر مسودة لعرض تفاصيلها')
              : SingleChildScrollView(
                  key: const Key('detailPane'),
                  padding: const EdgeInsets.all(16),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Text(
                        draft.title,
                        style: const TextStyle(
                          fontSize: 24,
                          fontWeight: FontWeight.bold,
                        ),
                      ),
                      const SizedBox(height: 12),
                      Wrap(
                        spacing: 12,
                        runSpacing: 8,
                        children: [
                          _StateBadge(draft.state),
                          Text('نسخة المحتوى ${draft.revision}'),
                        ],
                      ),
                      const SizedBox(height: 20),
                      for (final id in draft.mediaIds)
                        Padding(
                          padding: const EdgeInsets.only(bottom: 14),
                          child: c.images[id] != null
                              ? Container(
                                  height: 240,
                                  color: canvas,
                                  child: Image.memory(
                                    c.images[id]!,
                                    key: Key('image-$id'),
                                    fit: BoxFit.contain,
                                    semanticLabel: 'صورة خاصة للجوال',
                                    errorBuilder: (_, _, _) => const Center(
                                      child: Text('تعذر عرض الصورة'),
                                    ),
                                  ),
                                )
                              : const SizedBox(
                                  height: 70,
                                  child: Center(
                                    child: Text('الصورة غير متاحة حاليًا'),
                                  ),
                                ),
                        ),
                      if (draft.mediaIds.isEmpty)
                        const Padding(
                          padding: EdgeInsets.all(20),
                          child: Text('لم ترفق صور بهذه المسودة.'),
                        ),
                      _Info(
                        'الماركة والموديل',
                        '${draft.content['brand']} — ${draft.content['model']}',
                      ),
                      _Info(
                        'التخزين والذاكرة',
                        '${draft.content['storageGb']} GB / ${draft.content['ramGb']} GB RAM',
                      ),
                      _Info('اللون', '${draft.content['color']}'),
                      _Info('الوصف', '${draft.content['description']}'),
                      _Info(
                        'سعر التوريد المقترح',
                        '${draft.content['supplyAmount']} ر.ي',
                      ),
                      _Info(
                        'الكمية المقترحة',
                        '${draft.content['initialQuantity']}',
                      ),
                      const SizedBox(height: 14),
                      const _Notice(
                        'سعر بيع العميل والضمان النهائي بانتظار اعتماد السياسات. بيانات المسودة لا تنشئ مخزونًا قابلًا للبيع.',
                      ),
                      const SizedBox(height: 18),
                      if ('${draft.content['proposedWarranty'] ?? ''}'
                          .isNotEmpty)
                        _Info(
                          'وصف ضمان التاجر المقترح — غير معتمد',
                          '${draft.content['proposedWarranty']}',
                        ),
                      const Text(
                        'ملاحظات المراجعة',
                        style: TextStyle(
                          fontSize: 19,
                          fontWeight: FontWeight.bold,
                        ),
                      ),
                      if (draft.reviews.isEmpty)
                        const Padding(
                          padding: EdgeInsets.symmetric(vertical: 12),
                          child: Text('لا توجد ملاحظات مراجعة حتى الآن.'),
                        ),
                      for (final review in draft.reviews)
                        _Info(
                          'النسخة ${review['revision']} • ${review['decision'] == 'reject' ? 'رفض' : 'طلب تعديل'}',
                          '${review['reason']}',
                        ),
                    ],
                  ),
                ),
        ),
      ],
    );
  }

  @override
  Widget build(BuildContext context) =>
      widget.mobile ? _mobileHome(this, context) : _desktopHome(context);

  Widget _desktopHome(BuildContext context) => Scaffold(
    appBar: AppBar(
      title: const Text(
        'مقطوب للتجار',
        style: TextStyle(color: brandRed, fontWeight: FontWeight.bold),
      ),
      actions: [
        if (MediaQuery.sizeOf(context).width >= 700)
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 8),
            child: Center(
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 180),
                child: Text(
                  c.session?.loginName ?? '',
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                ),
              ),
            ),
          ),
        IconButton(
          key: const Key('merchantOrders'),
          tooltip: 'الطلبات والمستحقات',
          onPressed: _editor != null || c.suspended
              ? null
              : _showMerchantOrders,
          icon: const Icon(Icons.receipt_long),
        ),
        IconButton(
          key: const Key('refresh'),
          tooltip: 'تحديث والتحقق من الصلاحيات',
          onPressed: _editor?.busy == true ? null : _refresh,
          icon: const Icon(Icons.refresh),
        ),
        IconButton(
          key: const Key('logout'),
          tooltip: 'تسجيل الخروج',
          onPressed: c.logout,
          icon: const Icon(Icons.logout),
        ),
        const SizedBox(width: 8),
      ],
    ),
    body: Column(
      children: [
        const Padding(
          padding: EdgeInsets.fromLTRB(16, 8, 16, 0),
          child: _Notice('النشر والبيع متوقفان — مسودات ومراجعة داخلية فقط.'),
        ),
        if (c.error case final String error)
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 8, 16, 0),
            child: _Notice(error, error: true),
          ),
        Expanded(
          child: c.suspended
              ? Center(
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      const Text('يلزم التحقق من الصلاحية قبل عرض البيانات.'),
                      const SizedBox(height: 16),
                      FilledButton(
                        onPressed: c.resume,
                        child: const Text('إعادة التحقق'),
                      ),
                    ],
                  ),
                )
              : _editor != null
              ? DraftEditorPanel(
                  key: ValueKey(_editor),
                  editor: _editor!,
                  onClose: _closeEditor,
                  pickImage: widget.imagePicker,
                )
              : LayoutBuilder(
                  builder: (context, size) {
                    if (size.maxWidth < 760) {
                      return Column(
                        children: [
                          SizedBox(
                            height: 180,
                            child: Padding(
                              padding: const EdgeInsets.all(16),
                              child: _branches(),
                            ),
                          ),
                          const Divider(height: 1),
                          Expanded(
                            child: Padding(
                              padding: const EdgeInsets.all(16),
                              child: _detailRequested ? _details() : _list(),
                            ),
                          ),
                        ],
                      );
                    }
                    return Row(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        SizedBox(
                          width: 230,
                          child: Padding(
                            padding: const EdgeInsets.all(18),
                            child: _branches(),
                          ),
                        ),
                        const VerticalDivider(width: 1),
                        Expanded(
                          child: Padding(
                            padding: const EdgeInsets.all(20),
                            child: _detailRequested && size.maxWidth < 1180
                                ? _details()
                                : _list(),
                          ),
                        ),
                        if (_detailRequested && size.maxWidth >= 1180) ...[
                          const VerticalDivider(width: 1),
                          SizedBox(width: 430, child: _details()),
                        ],
                      ],
                    );
                  },
                ),
        ),
      ],
    ),
  );
}

class _Notice extends StatelessWidget {
  const _Notice(this.message, {this.error = false});
  final String message;
  final bool error;
  @override
  Widget build(BuildContext context) => Container(
    width: double.infinity,
    padding: const EdgeInsets.all(13),
    decoration: BoxDecoration(
      color: error ? const Color(0xffffeeee) : const Color(0xfffff6df),
      borderRadius: BorderRadius.circular(8),
    ),
    child: Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Icon(
          error ? Icons.error_outline : Icons.lock_outline,
          size: 20,
          color: error ? const Color(0xffab142a) : const Color(0xff755300),
        ),
        const SizedBox(width: 10),
        Expanded(child: Text(message)),
      ],
    ),
  );
}

class _StateBadge extends StatelessWidget {
  const _StateBadge(this.state);
  final String state;
  @override
  Widget build(BuildContext context) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 9, vertical: 3),
    decoration: BoxDecoration(
      color: state == 'rejected'
          ? const Color(0xffffeeee)
          : const Color(0xffeef2fa),
      borderRadius: BorderRadius.circular(6),
    ),
    child: Text(
      stateLabels[state] ?? 'حالة غير معروفة',
      style: const TextStyle(fontSize: 12),
    ),
  );
}

class _Info extends StatelessWidget {
  const _Info(this.label, this.value);
  final String label, value;
  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.symmetric(vertical: 9),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          label,
          style: const TextStyle(color: Colors.black54, fontSize: 12),
        ),
        const SizedBox(height: 4),
        SelectableText(value),
      ],
    ),
  );
}

class _Empty extends StatelessWidget {
  const _Empty(this.icon, this.message);
  final IconData icon;
  final String message;
  @override
  Widget build(BuildContext context) => Center(
    child: Padding(
      padding: const EdgeInsets.all(24),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(icon, size: 42, color: Colors.black38),
          const SizedBox(height: 14),
          Text(message, textAlign: TextAlign.center),
        ],
      ),
    ),
  );
}
