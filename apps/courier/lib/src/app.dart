import 'package:maqtoop_ui/mobile_sign_in.dart';
import 'package:material_ui/material_ui.dart';

import 'api.dart';

const _defaultApiUrl = String.fromEnvironment(
  'MAQTOOP_API_URL',
  defaultValue: 'https://demo.maqtoop.local',
);

const _accentRed = Color(0xffe60022);

class CourierLiveApp extends StatefulWidget {
  const CourierLiveApp({super.key, this.initialUrl});
  final String? initialUrl;

  @override
  State<CourierLiveApp> createState() => _CourierLiveAppState();
}

class _CourierLiveAppState extends State<CourierLiveApp>
    with WidgetsBindingObserver {
  late CourierApi _api;
  CourierSession? _session;
  bool _privacyCovered = false;
  bool _busy = false;
  String? _statusMessage;
  int _tabIndex = 0;
  int _taskFilter = 0;
  final _handoffAttempts =
      <(String orderId, String kind), (String proof, String key)>{};

  List<CourierTask> _tasks = const [];
  List<Map<String, dynamic>> _messages = const [];

  final _navigatorKey = GlobalKey<NavigatorState>();
  BuildContext get _dialogContext =>
      _navigatorKey.currentState!.overlay!.context;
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
      _navigatorKey.currentState?.popUntil((route) => route.isFirst);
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
      if (mounted && _session == s) {
        setState(() => _privacyCovered = false);
        await _refreshAll();
      }
    } on CourierApiException catch (e) {
      if (!mounted || _session != s) return;
      if (e.status == 401 || e.status == 403) {
        _purgeSession(e.message);
      } else if (mounted) {
        setState(() {
          _statusMessage = e.message;
        });
      }
    }
  }

  void _purgeSession([String? message]) {
    _passwordController.clear();
    _handoffAttempts.clear();
    if (!mounted) return;
    setState(() {
      _session = null;
      _tabIndex = 0;
      _taskFilter = 0;
      _busy = false;
      _privacyCovered = false;
      _tasks = const [];
      _messages = const [];
      _statusMessage = message;
    });
  }

  Future<void> _login() async {
    if (_busy) return;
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
      if (!mounted || _session != s) return;
      if (e.status == 401 || e.status == 403) {
        _purgeSession(e.message);
      } else if (mounted) {
        setState(() => _statusMessage = e.message);
      }
    } finally {
      if (mounted && _session == s) setState(() => _busy = false);
    }
  }

  Future<void> _configureServerDialog() async {
    var enteredUrl = _api.baseUri.toString();
    String? err;
    final next = await showDialog<Uri>(
      context: _dialogContext,
      builder: (context) => StatefulBuilder(
        builder: (context, setDlg) => AlertDialog(
          title: const Text('إعداد عنوان الخادم'),
          content: TextFormField(
            initialValue: enteredUrl,
            onChanged: (value) => enteredUrl = value,
            textDirection: TextDirection.ltr,
            decoration: InputDecoration(
              labelText: 'Server URL (HTTPS)',
              errorText: err,
              border: const OutlineInputBorder(),
            ),
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(context),
              child: const Text('إلغاء'),
            ),
            FilledButton(
              onPressed: () {
                try {
                  Navigator.pop(context, validateCourierServerUri(enteredUrl));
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
    if (s == null || _busy || _privacyCovered) return;
    final operation = (task.orderId, kind);
    final pending = _handoffAttempts[operation];
    var entered = '';
    final title = kind == 'pickup'
        ? 'تأكيد الاستلام من الفرع (طلب #${task.orderId})'
        : 'تأكيد التسليم للعميل (طلب #${task.orderId})';
    final label = kind == 'pickup'
        ? 'رمز الاستلام من التاجر'
        : 'رمز التسليم من العميل';
    final proof = await showDialog<String>(
      context: _dialogContext,
      builder: (ctx) => AlertDialog(
        title: Text(title),
        content: TextField(
          onChanged: (value) => entered = value,
          enabled: pending == null,
          obscureText: true,
          textDirection: TextDirection.ltr,
          decoration: InputDecoration(
            labelText: label,
            border: const OutlineInputBorder(),
          ),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(ctx),
            child: const Text('إلغاء'),
          ),
          FilledButton(
            style: FilledButton.styleFrom(backgroundColor: _accentRed),
            onPressed: () => Navigator.pop(ctx, pending?.$1 ?? entered.trim()),
            child: Text(
              pending == null ? 'تأكيد وإرسال' : 'إعادة إرسال نفس الإثبات',
            ),
          ),
        ],
      ),
    );
    if (proof == null ||
        proof.isEmpty ||
        !mounted ||
        _session != s ||
        _busy ||
        _privacyCovered)
      return;
    final key = pending?.$2 ?? newCourierKey('hnd');
    _handoffAttempts[operation] = (proof, key);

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
        key: key,
      );
      if (mounted && _session == s) {
        _handoffAttempts.remove(operation);
        setState(() {
          _statusMessage = kind == 'pickup'
              ? 'تم تسجيل استلام الطلب #${task.orderId} وخصم المخزون.'
              : 'تم تأكيد تسليم الطلب #${task.orderId} وتحديث العهدة والضمان.';
        });
      }
      if (mounted && _session == s) await _refreshAll();
    } on CourierApiException catch (e) {
      if (!mounted || _session != s) return;
      final status = e.status;
      if (status != null && status >= 400 && status < 500) {
        _handoffAttempts.remove(operation);
      }
      if (e.status == 401 || (e.status == 403 && e.code == 'ACCESS_DENIED')) {
        _purgeSession(e.message);
      } else if (mounted) {
        setState(() => _statusMessage = e.message);
      }
    } finally {
      if (mounted && _session == s) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => MaterialApp(
    title: 'مقطوب | المندوب',
    debugShowCheckedModeBanner: false,
    theme: maqtoopMobileTheme(),
    navigatorKey: _navigatorKey,
    builder: (context, child) =>
        Directionality(textDirection: TextDirection.rtl, child: child!),
    home: _session == null
        ? _buildLoginScreen()
        : _privacyCovered
        ? _buildPrivacyScreen()
        : _buildMainShell(),
  );

  Widget _buildLoginScreen() => MaqtoopMobileSignIn(
    title: 'مقطوب | تطبيق المندوب',
    heading: 'مقطوب للتوصيل',
    description: 'ادخل بحساب المندوب المرتبط بك من الإدارة.',
    accountLabel: 'حساب المندوب',
    submitLabel: 'دخول الوردية',
    account: _loginController,
    password: _passwordController,
    busy: _busy,
    status: _statusMessage,
    onSubmit: _login,
    onConfigureServer: _configureServerDialog,
  );

  Widget _buildPrivacyScreen() => Scaffold(
    body: Center(
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          const Text(
            'البيانات محجوبة لحماية عهدة المندوب',
            style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold),
          ),
          const SizedBox(height: 12),
          FilledButton(
            onPressed: _revalidateSession,
            child: const Text('إعادة التحقق من الجلسة'),
          ),
          TextButton(onPressed: _logout, child: const Text('إنهاء الوردية')),
        ],
      ),
    ),
  );

  Widget _buildMainShell() {
    final completedCount = _tasks.where((task) => task.delivered).length;
    final collectedCount = _tasks.where((task) => task.codCollected).length;

    return Scaffold(
      appBar: AppBar(
        title: const Text('المهام المسندة'),
        actions: [
          IconButton(
            onPressed: _busy ? null : _refreshAll,
            icon: const Icon(Icons.refresh),
          ),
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
              child: Text(
                _statusMessage!,
                style: const TextStyle(color: Color(0xff9b0c22)),
              ),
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
                        leading: const Icon(
                          Icons.payments_outlined,
                          color: _accentRed,
                        ),
                        title: const Text('طلبات سُجّل تحصيلها'),
                        subtitle: Text('$collectedCount'),
                      ),
                    ),
                    Card(
                      child: ListTile(
                        leading: const Icon(Icons.check_circle_outline),
                        title: const Text('الطلبات المنجزة'),
                        subtitle: Text(
                          '$completedCount من أصل ${_tasks.length}',
                        ),
                      ),
                    ),
                    const Divider(height: 24),
                    const Text(
                      'رسائل العمليات',
                      style: TextStyle(fontWeight: FontWeight.bold),
                    ),
                    for (final m in _messages)
                      ListTile(
                        title: Text(m['body'].toString()),
                        subtitle: Text(
                          '${m['senderRole']} · ${m['senderLogin']}',
                        ),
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
          NavigationDestination(
            icon: Icon(Icons.local_shipping),
            label: 'المهام المسندة',
          ),
          NavigationDestination(
            icon: Icon(Icons.account_balance_wallet),
            label: 'السجل والرسائل',
          ),
        ],
      ),
    );
  }

  Widget _buildTasksTab() {
    final tasks = _tasks
        .where(
          (task) => switch (_taskFilter) {
            1 => !task.pickedUp && !task.delivered,
            2 => task.pickedUp && !task.delivered,
            3 => task.delivered,
            _ => true,
          },
        )
        .toList();
    return ListView(
      padding: const EdgeInsets.all(12),
      children: [
        ListTile(
          leading: const Icon(Icons.local_shipping_outlined),
          title: Text(_session!.displayName),
          subtitle: Text('${_tasks.length} مهام مسندة'),
        ),
        Wrap(
          spacing: 8,
          children: [
            for (final (index, label) in [
              'الكل',
              'الجديدة',
              'قيد التنفيذ',
              'المكتملة',
            ].indexed)
              ChoiceChip(
                label: Text(label),
                selected: _taskFilter == index,
                onSelected: (_) => setState(() => _taskFilter = index),
              ),
          ],
        ),
        if (tasks.isEmpty)
          const Padding(
            padding: EdgeInsets.all(20),
            child: Text('لا توجد مهام في هذه القائمة.'),
          ),
        for (final t in tasks)
          Card(
            margin: const EdgeInsets.only(bottom: 12),
            child: Padding(
              padding: const EdgeInsets.all(14),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text(
                    'مهمة #${t.orderId} · ${t.skuName}',
                    style: const TextStyle(
                      fontSize: 16,
                      fontWeight: FontWeight.bold,
                    ),
                  ),
                  Text('نقطة الاستلام: ${t.branchName}'),
                  Text(
                    'وجهة العميل: ${t.city} - ${t.destination}${t.roadDistanceKm != null ? ' (${t.roadDistanceKm} كم)' : ''}',
                  ),
                  Text(
                    t.paymentMethod == 'cod'
                        ? 'الدفع عند الاستلام: ${t.codDueYer} ر.ي ${t.codCollected ? '(تم التحصيل)' : '(مطلوب تحصيله)'}'
                        : 'مدفوع مسبقًا (لا يوجد تحصيل نقدي)',
                  ),
                  const SizedBox(height: 10),
                  if (!t.pickedUp)
                    FilledButton(
                      style: FilledButton.styleFrom(
                        backgroundColor: _accentRed,
                      ),
                      onPressed: _busy
                          ? null
                          : () => _promptHandoff(t, 'pickup'),
                      child: const Text('تأكيد الاستلام من التاجر'),
                    )
                  else if (!t.delivered)
                    FilledButton(
                      style: FilledButton.styleFrom(
                        backgroundColor: const Color(0xff137333),
                      ),
                      onPressed: _busy
                          ? null
                          : () => _promptHandoff(t, 'delivered'),
                      child: const Text('تأكيد التسليم للعميل'),
                    )
                  else
                    const Chip(label: Text('مكتملة التسليم')),
                ],
              ),
            ),
          ),
      ],
    );
  }
}
