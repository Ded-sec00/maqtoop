import 'package:maqtoop_ui/mobile_sign_in.dart';
import 'package:material_ui/material_ui.dart';

import 'api.dart';
import 'reference_widgets.dart';

const _defaultApiUrl = String.fromEnvironment(
  'MAQTOOP_API_URL',
  defaultValue: 'https://demo.maqtoop.local',
);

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
  String? _selectedOrderId;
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
      _selectedOrderId = null;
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
    final proof = await showModalBottomSheet<String>(
      context: _dialogContext,
      isScrollControlled: true,
      useSafeArea: true,
      barrierColor: courierScrim,
      backgroundColor: Colors.white,
      shape: const RoundedRectangleBorder(
        borderRadius: BorderRadius.vertical(top: Radius.circular(19)),
      ),
      builder: (_) => CourierProofSheet(
        orderId: task.orderId,
        isPickup: kind == 'pickup',
        pendingProof: pending?.$1,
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
    title: 'دخول المندوب',
    heading: 'مقطوب للتوصيل',
    description: 'ادخل بحساب المندوب المرتبط بك من الإدارة.',
    accountLabel: 'اسم حساب المندوب',
    submitLabel: 'تسجيل الدخول',
    showLogo: false,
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

  CourierTask? get _selectedTask =>
      _tasks.where((task) => task.orderId == _selectedOrderId).firstOrNull;

  void _selectTab(int tab) {
    setState(() {
      _selectedOrderId = null;
      _tabIndex = tab;
    });
  }

  Future<void> _confirmLogout() async {
    final confirmed = await showDialog<bool>(
      context: _dialogContext,
      barrierColor: courierScrim,
      builder: (context) => Dialog(
        insetPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 24),
        backgroundColor: Colors.white,
        surfaceTintColor: Colors.transparent,
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(15)),
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 269),
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(12),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Row(
                  children: [
                    const Expanded(
                      child: Text(
                        'إنهاء الوردية؟',
                        style: TextStyle(
                          fontSize: 14,
                          fontWeight: FontWeight.bold,
                        ),
                      ),
                    ),
                    IconButton(
                      tooltip: 'إغلاق',
                      onPressed: () => Navigator.pop(context),
                      icon: courierGlyph('e3c75d4ab4028043565b'),
                    ),
                  ],
                ),
                const CourierReferenceNotice(
                  'راجع المهام التي لم تكتمل قبل إنهاء الوردية.',
                  warning: true,
                ),
                const SizedBox(height: 9),
                CourierReferenceAction(
                  'عرض مهامي',
                  glyph: '73038264a38ce777b598',
                  onPressed: () {
                    Navigator.pop(context);
                    _selectTab(0);
                  },
                ),
                const SizedBox(height: 9),
                CourierReferenceAction(
                  'إنهاء الوردية',
                  glyph: '1fabaa52b9d30c38b3a6',
                  primary: false,
                  onPressed: () => Navigator.pop(context, true),
                ),
              ],
            ),
          ),
        ),
      ),
    );
    if (confirmed == true && mounted && !_privacyCovered) await _logout();
  }

  Widget _buildMainShell() {
    final task = _selectedTask;
    final title = task != null
        ? 'تفاصيل المهمة'
        : const [
            'المهام المسندة',
            'المسار',
            'الإشعارات',
            'حساب المندوب',
          ][_tabIndex];

    return PopScope(
      canPop: task == null && _tabIndex == 0,
      onPopInvokedWithResult: (didPop, _) {
        if (didPop) return;
        if (task != null) {
          setState(() => _selectedOrderId = null);
        } else {
          _selectTab(0);
        }
      },
      child: Scaffold(
        appBar: AppBar(
          centerTitle: true,
          toolbarHeight: 46,
          backgroundColor: Colors.white,
          surfaceTintColor: Colors.transparent,
          title: Text(
            title,
            style: const TextStyle(fontSize: 13, fontWeight: FontWeight.bold),
          ),
          leading: task == null
              ? null
              : IconButton(
                  tooltip: 'عودة إلى المهام',
                  onPressed: () => setState(() => _selectedOrderId = null),
                  icon: courierGlyph('02ff1ecf81e1d4da4615'),
                ),
          actions: [
            IconButton(
              tooltip: 'تحديث المهام',
              onPressed: _busy ? null : _refreshAll,
              icon: courierGlyph('b771326021fb6333fe8c'),
            ),
          ],
        ),
        body: SafeArea(
          top: false,
          bottom: false,
          child: Column(
            children: [
              if (_statusMessage case final message?)
                Padding(
                  padding: const EdgeInsets.fromLTRB(11, 7, 11, 0),
                  child: Semantics(
                    liveRegion: true,
                    child: CourierReferenceNotice(message),
                  ),
                ),
              Expanded(
                child: task == null
                    ? IndexedStack(
                        index: _tabIndex,
                        children: [
                          _buildTasksTab(),
                          _buildRouteTab(),
                          _buildMessagesTab(),
                          _buildAccountTab(),
                        ],
                      )
                    : _buildTaskDetail(task),
              ),
            ],
          ),
        ),
        bottomNavigationBar: task == null
            ? _buildNavigation()
            : _buildTaskFooter(task),
      ),
    );
  }

  Widget _buildNavigation() => DecoratedBox(
    decoration: const BoxDecoration(
      color: Colors.white,
      border: Border(top: BorderSide(color: courierLine)),
    ),
    child: SafeArea(
      top: false,
      child: Row(
        children: [
          for (final (index, (label, asset)) in const [
            ('مهامي', 'aadfa6b5112bcfad3979'),
            ('المسار', '83d8d835980a7b600d6f'),
            ('الإشعارات', '8328b478cc587046c2aa'),
            ('حسابي', '4a71aea392378685b546'),
          ].indexed)
            Expanded(
              child: Semantics(
                selected: _tabIndex == index,
                button: true,
                child: InkWell(
                  onTap: () => _selectTab(index),
                  child: ConstrainedBox(
                    constraints: const BoxConstraints(minHeight: 45),
                    child: Padding(
                      padding: const EdgeInsets.symmetric(vertical: 4),
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          courierGlyph(
                            asset,
                            size: 20,
                            color: _tabIndex == index
                                ? courierRed
                                : courierMuted,
                          ),
                          const SizedBox(height: 2),
                          Text(
                            label,
                            style: TextStyle(
                              fontSize: 8,
                              color: _tabIndex == index
                                  ? courierRed
                                  : courierMuted,
                              fontWeight: _tabIndex == index
                                  ? FontWeight.bold
                                  : FontWeight.normal,
                            ),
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
    ),
  );

  Widget _shiftRow() => CourierReferenceRow(
    title: 'الوردية نشطة',
    subtitle: '${_session!.displayName} · ${_tasks.length} مهام مسندة',
    glyph: 'b55a7b907546699fa09a',
    glyphColor: referenceGreen,
    trailing: const CourierReferenceBadge(
      'متصل',
      foreground: referenceGreen,
      background: Color(0xffe6f7ee),
      glyph: 'd07069887ccab77475a7',
    ),
  );

  Widget _buildTasksTab() {
    final filtered = _tasks.where(
      (task) => switch (_taskFilter) {
        0 => !task.pickedUp && !task.delivered,
        1 => task.pickedUp && !task.delivered,
        _ => task.delivered,
      },
    );
    return ListView(
      padding: const EdgeInsets.all(11),
      children: [
        _shiftRow(),
        const SizedBox(height: 7),
        _buildFilter(),
        const SizedBox(height: 15),
        if (filtered.isEmpty)
          const CourierReferenceNotice('لا توجد مهام في هذه القائمة.'),
        for (final task in filtered) ...[
          _taskRow(
            task,
            onTap: () => setState(() => _selectedOrderId = task.orderId),
          ),
          const SizedBox(height: 5),
        ],
        if (_tasks.any((task) => !task.delivered)) ...[
          const SizedBox(height: 2),
          CourierReferenceAction(
            'عرض المسار',
            glyph: '4b4e0b72027c738400ab',
            primary: false,
            onPressed: () => _selectTab(1),
          ),
        ],
      ],
    );
  }

  Widget _buildFilter() => DecoratedBox(
    decoration: BoxDecoration(
      color: const Color(0xffeeeef2),
      borderRadius: BorderRadius.circular(9),
    ),
    child: Padding(
      padding: const EdgeInsets.all(3),
      child: Row(
        children: [
          for (final (index, label) in const [
            'الجديدة',
            'قيد التنفيذ',
            'المكتملة',
          ].indexed)
            Expanded(
              child: Semantics(
                selected: index == _taskFilter,
                button: true,
                child: InkWell(
                  onTap: () => setState(() => _taskFilter = index),
                  borderRadius: BorderRadius.circular(7),
                  child: DecoratedBox(
                    decoration: BoxDecoration(
                      color: index == _taskFilter
                          ? Colors.white
                          : Colors.transparent,
                      borderRadius: BorderRadius.circular(7),
                    ),
                    child: Padding(
                      padding: const EdgeInsets.symmetric(vertical: 4),
                      child: Text(
                        label,
                        textAlign: TextAlign.center,
                        style: TextStyle(
                          color: index == _taskFilter
                              ? const Color(0xffae102c)
                              : courierMuted,
                          fontSize: 9,
                          fontWeight: FontWeight.bold,
                        ),
                      ),
                    ),
                  ),
                ),
              ),
            ),
        ],
      ),
    ),
  );

  Widget _taskRow(CourierTask task, {VoidCallback? onTap}) {
    final insideSanaa = ['sanaa', 'صنعاء'].contains(task.city.toLowerCase());
    return CourierReferenceRow(
      title: '${task.skuName} · #${task.orderId}',
      subtitle: task.delivered
          ? 'تم تسليم الطلب'
          : task.pickedUp
          ? task.destination
          : 'استلام من ${task.branchName}',
      glyph: insideSanaa ? '7422f6da8bbe6b7e1b45' : 'ab959d6a504d9e7b148b',
      glyphColor: insideSanaa ? const Color(0xffb80e2b) : referenceBlue,
      trailing: insideSanaa
          ? const CourierReferenceBadge('داخل صنعاء')
          : const CourierReferenceBadge(
              'خارج صنعاء',
              foreground: referenceBlue,
              background: Color(0xffeaf0ff),
              glyph: '894cb019f1df6fd9fb59',
            ),
      onTap: onTap,
    );
  }

  Widget _buildRouteTab() => ListView(
    padding: const EdgeInsets.all(11),
    children: [
      if (_tasks.every((task) => task.delivered))
        const CourierReferenceNotice('لا توجد وجهات متبقية.'),
      for (final task in _tasks.where((task) => !task.delivered)) ...[
        _taskRow(
          task,
          onTap: () => setState(() => _selectedOrderId = task.orderId),
        ),
        const SizedBox(height: 5),
      ],
    ],
  );

  Widget _buildMessagesTab() => ListView(
    padding: const EdgeInsets.all(11),
    children: [
      if (_messages.isEmpty)
        const CourierReferenceNotice('لا توجد إشعارات حتى الآن.'),
      for (final message in _messages) ...[
        CourierReferenceRow(
          title: message['body'].toString(),
          subtitle: '${message['senderRole']} · ${message['senderLogin']}',
          glyph: '8328b478cc587046c2aa',
        ),
        const SizedBox(height: 5),
      ],
    ],
  );

  Widget _buildAccountTab() => ListView(
    padding: const EdgeInsets.all(11),
    children: [
      _shiftRow(),
      const SizedBox(height: 7),
      CourierReferenceRow(
        title: 'المهام المكتملة',
        subtitle: '${_tasks.where((task) => task.delivered).length} مهام',
        glyph: 'c31aa4ca0556b4b3cd04',
        onTap: () {
          setState(() => _taskFilter = 2);
          _selectTab(0);
        },
      ),
      const SizedBox(height: 5),
      CourierReferenceRow(
        title: 'طلبات سُجّل تحصيلها',
        subtitle: '${_tasks.where((task) => task.codCollected).length} طلبات',
        glyph: '4a71aea392378685b546',
      ),
      const SizedBox(height: 7),
      CourierReferenceAction(
        'إنهاء الوردية',
        primary: false,
        glyph: '1fabaa52b9d30c38b3a6',
        onPressed: _busy ? null : _confirmLogout,
      ),
    ],
  );

  Widget _buildTaskDetail(CourierTask task) => ListView(
    padding: const EdgeInsets.all(11),
    children: [
      _taskRow(task),
      const SizedBox(height: 7),
      _station(
        'المحطة ١ · استلام',
        CourierReferenceRow(
          title: task.branchName,
          subtitle: task.pickedUp ? 'تم استلام الطرد' : 'نقطة استلام الطرد',
          glyph: 'ecbc45bdb22284632520',
        ),
      ),
      const SizedBox(height: 7),
      _station(
        'المحطة ٢ · تسليم',
        CourierReferenceRow(
          title: task.destination,
          subtitle: task.roadDistanceKm == null
              ? task.city
              : '${task.city} · ${task.roadDistanceKm} كم',
          glyph: 'cc2109982ef3a94bdc01',
        ),
      ),
      const SizedBox(height: 7),
      CourierReferenceNotice(
        task.paymentMethod == 'cod'
            ? 'الدفع عند الاستلام · ${task.codDueYer} ر.ي · ${task.codCollected ? 'تم التحصيل' : 'مطلوب التحصيل'}'
            : 'مدفوع مسبقًا. التسليم يتطلب إثباتًا مرتبطًا بالطلب.',
      ),
      if (task.delivered) ...[
        const SizedBox(height: 7),
        const CourierReferenceNotice('تم تأكيد تسليم الطلب.'),
      ],
    ],
  );

  Widget _station(String label, Widget child) => Container(
    decoration: courierSurface(radius: 14),
    padding: const EdgeInsets.all(11),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Text(
          label,
          style: const TextStyle(fontSize: 12, fontWeight: FontWeight.bold),
        ),
        const SizedBox(height: 5),
        child,
      ],
    ),
  );

  Widget _buildTaskFooter(CourierTask task) => DecoratedBox(
    decoration: const BoxDecoration(
      color: Colors.white,
      border: Border(top: BorderSide(color: courierLine)),
    ),
    child: SafeArea(
      top: false,
      child: Padding(
        padding: const EdgeInsets.fromLTRB(11, 8, 11, 9),
        child: CourierReferenceAction(
          task.delivered
              ? 'عرض مهامي'
              : task.pickedUp
              ? 'تأكيد التسليم للعميل'
              : 'تأكيد الاستلام من التاجر',
          glyph: '3a2bcce180c9655066ad',
          onPressed: _busy
              ? null
              : task.delivered
              ? () => setState(() => _selectedOrderId = null)
              : () => _promptHandoff(
                  task,
                  task.pickedUp ? 'delivered' : 'pickup',
                ),
        ),
      ),
    ),
  );
}
