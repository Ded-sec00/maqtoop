import 'package:material_ui/material_ui.dart';

import 'api.dart';

const _defaultApiUrl = String.fromEnvironment(
  'MAQTOOP_API_URL',
  defaultValue: 'https://demo.maqtoop.local',
);

const _accentRed = Color(0xffe60022);
const _bgColor = Color(0xfff6f6f8);

class CourierLiveApp extends StatelessWidget {
  const CourierLiveApp({super.key, this.initialUrl});
  final String? initialUrl;

  @override
  Widget build(BuildContext context) => MaterialApp(
    title: 'مقطوب | المندوب',
    debugShowCheckedModeBanner: false,
    theme: ThemeData(
      fontFamily: 'packages/maqtoop_ui/Maqtoob',
      scaffoldBackgroundColor: _bgColor,
      colorScheme: ColorScheme.fromSeed(seedColor: _accentRed),
      useMaterial3: true,
    ),
    builder: (context, child) => Directionality(textDirection: TextDirection.rtl, child: child!),
    home: _CourierLiveHome(initialUrl: initialUrl),
  );
}

class _CourierLiveHome extends StatefulWidget {
  const _CourierLiveHome({required this.initialUrl});
  final String? initialUrl;

  @override
  State<_CourierLiveHome> createState() => _CourierLiveAppState();
}

class _CourierLiveAppState extends State<_CourierLiveHome>
    with WidgetsBindingObserver {
  late CourierApi _api;
  CourierSession? _session;
  bool _privacyCovered = false;
  bool _busy = false;
  String? _statusMessage;
  int _tabIndex = 0;

  List<CourierTask> _tasks = const [];
  List<Map<String, dynamic>> _messages = const [];

  final _loginController = TextEditingController();
  final _passwordController = TextEditingController();

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    final raw = widget.initialUrl ?? _defaultApiUrl;
    Uri uri;
    try {
      uri = validateCourierServerUri(raw);
    } catch (_) {
      uri = Uri.parse('https://demo.maqtoop.local');
    }
    _api = CourierApi(baseUri: uri);
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _loginController.dispose();
    _passwordController.dispose();
    _api.close();
    super.dispose();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (_session == null) return;
    if (state == AppLifecycleState.inactive ||
        state == AppLifecycleState.paused ||
        state == AppLifecycleState.hidden) {
      _passwordController.clear();
      if (mounted) setState(() => _privacyCovered = true);
    } else if (state == AppLifecycleState.resumed) {
      _revalidateSession();
    }
  }

  Future<void> _revalidateSession() async {
    final s = _session;
    if (s == null) return;
    try {
      await _api.verifyMe(s.token);
      if (mounted) setState(() => _privacyCovered = false);
    } on CourierApiException catch (e) {
      if (e.status == 401 || e.status == 403) {
        _purgeSession(e.message);
      } else if (mounted) {
        setState(() {
          _privacyCovered = false;
          _statusMessage = e.message;
        });
      }
    }
  }

  void _purgeSession([String? message]) {
    _passwordController.clear();
    if (!mounted) return;
    setState(() {
      _session = null;
      _privacyCovered = false;
      _tasks = const [];
      _messages = const [];
      _statusMessage = message;
    });
  }

  Future<void> _login() async {
    final user = _loginController.text.trim();
    final pass = _passwordController.text;
    _passwordController.clear();
    if (user.isEmpty || pass.isEmpty) {
      setState(() => _statusMessage = 'أدخل اسم حساب المندوب وكلمة المرور.');
      return;
    }
    setState(() {
      _busy = true;
      _statusMessage = null;
    });
    try {
      final session = await _api.login(user, pass);
      if (!mounted) return;
      setState(() => _session = session);
      await _refreshAll();
    } on CourierApiException catch (e) {
      if (mounted) setState(() => _statusMessage = e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _logout() async {
    final s = _session;
    if (s != null) await _api.logout(s.token).catchError((_) {});
    _purgeSession();
  }

  Future<void> _refreshAll() async {
    final s = _session;
    if (s == null) return;
    setState(() => _busy = true);
    try {
      final res = await Future.wait([
        _api.fetchOrders(s.token),
        _api.fetchMessages(s.token),
      ]);
      if (!mounted || _session?.token != s.token) return;
      setState(() {
        _tasks = res[0] as List<CourierTask>;
        _messages = res[1] as List<Map<String, dynamic>>;
      });
    } on CourierApiException catch (e) {
      if (e.status == 401 || e.status == 403) {
        _purgeSession(e.message);
      } else if (mounted) {
        setState(() => _statusMessage = e.message);
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _configureServerDialog() async {
    var address = _api.baseUri.toString();
    String? err;
    final next = await showDialog<Uri>(
      context: context,
      builder: (context) => StatefulBuilder(
        builder: (context, setDlg) => AlertDialog(
          title: const Text('إعداد عنوان الخادم'),
          content: TextFormField(
            initialValue: address,
            onChanged: (value) => address = value,
            textDirection: TextDirection.ltr,
            decoration: InputDecoration(
              labelText: 'Server URL (HTTPS)',
              errorText: err,
              border: const OutlineInputBorder(),
            ),
          ),
          actions: [
            TextButton(onPressed: () => Navigator.pop(context), child: const Text('إلغاء')),
            FilledButton(
              onPressed: () {
                try {
                  Navigator.pop(context, validateCourierServerUri(address));
                } on CourierApiException catch (e) {
                  setDlg(() => err = e.message);
                }
              },
              child: const Text('حفظ'),
            ),
          ],
        ),
      ),
    );
    if (next != null && mounted) {
      setState(() {
        _api.updateBaseUri(next);
        _statusMessage = 'تم تحديث عنوان الخادم: $next';
      });
    }
  }

  Future<void> _promptHandoff(CourierTask task, String kind) async {
    final s = _session;
    if (s == null) return;
    var enteredProof = '';
    final title = kind == 'pickup'
        ? 'تأكيد الاستلام من الفرع (طلب #${task.orderId})'
        : 'تأكيد التسليم للعميل (طلب #${task.orderId})';
    final label = kind == 'pickup' ? 'رمز الاستلام من التاجر' : 'رمز التسليم من العميل';
    final proof = await showDialog<String>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text(title),
        content: TextField(
          onChanged: (value) => enteredProof = value,
          textDirection: TextDirection.ltr,
          decoration: InputDecoration(labelText: label, border: const OutlineInputBorder()),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('إلغاء')),
          FilledButton(
            style: FilledButton.styleFrom(backgroundColor: _accentRed),
            onPressed: () => Navigator.pop(ctx, enteredProof.trim()),
            child: const Text('تأكيد وإرسال'),
          ),
        ],
      ),
    );
    if (!mounted || proof == null || proof.isEmpty) return;

    setState(() {
      _busy = true;
      _statusMessage = null;
    });
    try {
      await _api.recordHandoff(
        s.token,
        orderId: task.orderId,
        kind: kind,
        proofToken: proof,
      );
      if (mounted) {
        setState(() {
          _statusMessage = kind == 'pickup'
              ? 'تم تسجيل استلام الطلب #${task.orderId} وخصم المخزون.'
              : 'تم تأكيد تسليم الطلب #${task.orderId} وتحديث العهدة والضمان.';
        });
      }
      await _refreshAll();
    } on CourierApiException catch (e) {
      if (e.status == 401 || (e.status == 403 && e.code == 'ACCESS_DENIED')) {
        _purgeSession(e.message);
      } else if (mounted) {
        setState(() => _statusMessage = e.message);
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => _session == null
      ? _buildLoginScreen()
      : _privacyCovered ? _buildPrivacyScreen() : _buildMainShell();

  Widget _buildLoginScreen() => Scaffold(
    body: SafeArea(
      child: Center(
        child: SingleChildScrollView(
          padding: const EdgeInsets.all(24),
          child: Card(
            child: Padding(
              padding: const EdgeInsets.all(20),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  const Text('مقطوب | تطبيق المندوب',
                      style: TextStyle(fontSize: 22, fontWeight: FontWeight.bold)),
                  const SizedBox(height: 6),
                  Text('الخادم: ${_api.baseUri}', textDirection: TextDirection.ltr),
                  const SizedBox(height: 16),
                  TextField(
                    controller: _loginController,
                    textDirection: TextDirection.ltr,
                    decoration: const InputDecoration(labelText: 'حساب المندوب', border: OutlineInputBorder()),
                  ),
                  const SizedBox(height: 12),
                  TextField(
                    controller: _passwordController,
                    obscureText: true,
                    textDirection: TextDirection.ltr,
                    decoration: const InputDecoration(labelText: 'كلمة المرور', border: OutlineInputBorder()),
                  ),
                  if (_statusMessage != null) ...[
                    const SizedBox(height: 10),
                    Text(_statusMessage!, style: const TextStyle(color: _accentRed)),
                  ],
                  const SizedBox(height: 16),
                  FilledButton(
                    style: FilledButton.styleFrom(backgroundColor: _accentRed),
                    onPressed: _busy ? null : _login,
                    child: _busy
                        ? const SizedBox(height: 18, width: 18, child: CircularProgressIndicator(strokeWidth: 2, color: Colors.white))
                        : const Text('دخول الوردية'),
                  ),
                  TextButton(onPressed: _busy ? null : _configureServerDialog, child: const Text('إعداد عنوان الخادم')),
                ],
              ),
            ),
          ),
        ),
      ),
    ),
  );

  Widget _buildPrivacyScreen() => Scaffold(
    body: Center(
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          const Text('البيانات محجوبة لحماية عهدة المندوب', style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold)),
          const SizedBox(height: 12),
          FilledButton(onPressed: _revalidateSession, child: const Text('إعادة التحقق من الجلسة')),
          TextButton(onPressed: _logout, child: const Text('إنهاء الوردية')),
        ],
      ),
    ),
  );

  Widget _buildMainShell() {
    double codCash = 0;
    int completedCount = 0;
    for (final t in _tasks) {
      if (t.delivered) completedCount++;
      if (t.codCollected) codCash += double.tryParse(t.codDueYer) ?? 0;
    }

    return Scaffold(
      appBar: AppBar(
        title: Text('مندوب: ${_session!.displayName}'),
        actions: [
          IconButton(onPressed: _busy ? null : _refreshAll, icon: const Icon(Icons.refresh)),
          IconButton(onPressed: _logout, icon: const Icon(Icons.logout)),
        ],
      ),
      body: Column(
        children: [
          if (_statusMessage != null)
            Container(
              width: double.infinity,
              color: const Color(0xfffff2f4),
              padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
              child: Text(_statusMessage!, style: const TextStyle(color: Color(0xff9b0c22))),
            ),
          Expanded(
            child: IndexedStack(
              index: _tabIndex,
              children: [
                _buildTasksTab(),
                ListView(
                  padding: const EdgeInsets.all(16),
                  children: [
                    Card(
                      child: ListTile(
                        leading: const Icon(Icons.payments_outlined, color: _accentRed),
                        title: const Text('عهدة النقد المحصلة (COD)'),
                        subtitle: Text('${codCash.toStringAsFixed(0)} ر.ي'),
                      ),
                    ),
                    Card(
                      child: ListTile(
                        leading: const Icon(Icons.check_circle_outline),
                        title: const Text('الطلبات المنجزة'),
                        subtitle: Text('$completedCount من أصل ${_tasks.length}'),
                      ),
                    ),
                    const Divider(height: 24),
                    const Text('رسائل العمليات', style: TextStyle(fontWeight: FontWeight.bold)),
                    for (final m in _messages)
                      ListTile(
                        title: Text(m['body'].toString()),
                        subtitle: Text('${m['senderRole']} · ${m['senderLogin']}'),
                      ),
                  ],
                ),
              ],
            ),
          ),
        ],
      ),
      bottomNavigationBar: NavigationBar(
        selectedIndex: _tabIndex,
        onDestinationSelected: (i) => setState(() => _tabIndex = i),
        destinations: const [
          NavigationDestination(icon: Icon(Icons.local_shipping), label: 'المهام المسندة'),
          NavigationDestination(icon: Icon(Icons.account_balance_wallet), label: 'العهدة والرسائل'),
        ],
      ),
    );
  }

  Widget _buildTasksTab() {
    if (_tasks.isEmpty) {
      return const Center(child: Text('لا توجد مهام توصيل مسندة إليك حاليًا.'));
    }
    return ListView.builder(
      padding: const EdgeInsets.all(12),
      itemCount: _tasks.length,
      itemBuilder: (_, i) {
        final t = _tasks[i];
        return Card(
          margin: const EdgeInsets.only(bottom: 12),
          child: Padding(
            padding: const EdgeInsets.all(14),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text('مهمة #${t.orderId} · ${t.skuName}',
                    style: const TextStyle(fontSize: 16, fontWeight: FontWeight.bold)),
                Text('نقطة الاستلام: ${t.branchName}'),
                Text('وجهة العميل: ${t.city} - ${t.destination}${t.roadDistanceKm != null ? ' (${t.roadDistanceKm} كم)' : ''}'),
                Text(t.paymentMethod == 'cod'
                    ? 'الدفع عند الاستلام: ${t.codDueYer} ر.ي ${t.codCollected ? '(تم التحصيل)' : '(مطلوب تحصيله)'}'
                    : 'مدفوع مسبقًا (لا يوجد تحصيل نقدي)'),
                const SizedBox(height: 10),
                if (!t.pickedUp)
                  FilledButton(
                    style: FilledButton.styleFrom(backgroundColor: _accentRed),
                    onPressed: _busy ? null : () => _promptHandoff(t, 'pickup'),
                    child: const Text('تأكيد الاستلام من التاجر'),
                  )
                else if (!t.delivered)
                  FilledButton(
                    style: FilledButton.styleFrom(backgroundColor: const Color(0xff137333)),
                    onPressed: _busy ? null : () => _promptHandoff(t, 'delivered'),
                    child: const Text('تأكيد التسليم للعميل'),
                  )
                else
                  const Chip(label: Text('مكتملة التسليم')),
              ],
            ),
          ),
        );
      },
    );
  }
}
