import 'dart:async';
import 'dart:typed_data';

import 'package:maqtoop_ui/mobile_sign_in.dart';
import 'package:material_ui/material_ui.dart';

import 'api.dart';

const _defaultApiUrl = String.fromEnvironment(
  'MAQTOOP_API_URL',
  defaultValue: 'https://demo.maqtoop.local',
);

const _accentRed = Color(0xffe60022);

class _Checkout {
  _Checkout(this.quoteId, this.paymentMethod);

  final String quoteId;
  final String paymentMethod;
  final reservationKey = newIdempotencyKey('chk');
  final confirmationKey = newIdempotencyKey('confirm');
  String? attemptId;
}

class CustomerLiveApp extends StatefulWidget {
  const CustomerLiveApp({super.key, this.initialUrl});
  final String? initialUrl;

  @override
  State<CustomerLiveApp> createState() => _CustomerLiveAppState();
}

class _CustomerLiveAppState extends State<CustomerLiveApp>
    with WidgetsBindingObserver {
  late CustomerApi _api;
  CustomerSession? _session;
  bool _privacyCovered = false;
  bool _busy = false;
  String? _statusMessage;
  int _tabIndex = 0;
  String _catalogQuery = '';
  _Checkout? _pendingCheckout;

  List<CatalogItem> _catalog = const [];
  List<CustomerAddress> _addresses = const [];
  List<CustomerOrderSummary> _orders = const [];
  List<Map<String, dynamic>> _giftCards = const [];
  final Map<String, Uint8List> _imageCache = {};

  final _navigatorKey = GlobalKey<NavigatorState>();
  BuildContext get _dialogContext =>
      _navigatorKey.currentState!.overlay!.context;
  final _loginController = TextEditingController();
  final _passwordController = TextEditingController();
  final _searchController = TextEditingController();

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    final raw = widget.initialUrl ?? _defaultApiUrl;
    Uri uri;
    try {
      uri = validateMaqtoopServerUri(raw);
    } catch (_) {
      uri = Uri.parse('https://demo.maqtoop.local');
    }
    _api = CustomerApi(baseUri: uri);
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _loginController.dispose();
    _passwordController.dispose();
    _searchController.dispose();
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
    } on CustomerApiException catch (e) {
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
    _searchController.clear();
    _imageCache.clear();
    if (!mounted) return;
    setState(() {
      _session = null;
      _pendingCheckout = null;
      _tabIndex = 0;
      _catalogQuery = '';
      _busy = false;
      _privacyCovered = false;
      _catalog = const [];
      _addresses = const [];
      _orders = const [];
      _giftCards = const [];
      _statusMessage = message;
    });
  }

  Future<void> _login() async {
    if (_busy) return;
    final user = _loginController.text.trim();
    final pass = _passwordController.text;
    _passwordController.clear();
    if (user.isEmpty || pass.isEmpty) {
      setState(() => _statusMessage = 'أدخل اسم الحساب وكلمة المرور.');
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
    } on CustomerApiException catch (e) {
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
      final results = await Future.wait([
        _api.fetchCatalog(s.token),
        _api.fetchAddresses(s.token),
        _api.fetchOrders(s.token),
        _api.fetchGiftCards(s.token),
      ]);
      if (!mounted || _session?.token != s.token) return;
      final items = results[0] as List<CatalogItem>;
      setState(() {
        _catalog = items;
        _addresses = results[1] as List<CustomerAddress>;
        _orders = results[2] as List<CustomerOrderSummary>;
        _giftCards = results[3] as List<Map<String, dynamic>>;
      });
      for (final item in items) {
        if (item.mediaIds.isNotEmpty) {
          final assetId = item.mediaIds.first;
          if (!_imageCache.containsKey(assetId)) {
            _api
                .fetchMedia(s.token, item.skuId, assetId)
                .then((bytes) {
                  if (mounted && _session?.token == s.token) {
                    setState(() => _imageCache[assetId] = bytes);
                  }
                })
                .catchError((_) {});
          }
        }
      }
    } on CustomerApiException catch (e) {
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
          content: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              const Text('أدخل رابط HTTPS لخادم مقطوب التجريبي:'),
              const SizedBox(height: 10),
              TextFormField(
                initialValue: enteredUrl,
                onChanged: (value) => enteredUrl = value,
                textDirection: TextDirection.ltr,
                decoration: InputDecoration(
                  labelText: 'Server URL',
                  errorText: err,
                  border: const OutlineInputBorder(),
                ),
              ),
            ],
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(context),
              child: const Text('إلغاء'),
            ),
            FilledButton(
              onPressed: () {
                try {
                  final u = validateMaqtoopServerUri(enteredUrl);
                  Navigator.pop(context, u);
                } on CustomerApiException catch (e) {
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

  Future<void> _openBuySheet(CatalogItem item) async {
    final s = _session;
    if (s == null || _busy) return;
    if (_pendingCheckout != null) {
      await _resumeCheckout();
      return;
    }
    if (_addresses.isEmpty) {
      await _addAddressDialog();
      if (_addresses.isEmpty || _session != s) return;
    }
    var selectedOpt = item.warrantyOptions.isEmpty
        ? null
        : item.warrantyOptions.first;
    var selectedAddr = _addresses.first;
    var paymentMethod = 'prepaid';
    if (!mounted) return;
    await showModalBottomSheet<void>(
      context: _dialogContext,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setSheet) => SafeArea(
          child: Padding(
            padding: EdgeInsets.fromLTRB(
              18,
              18,
              18,
              MediaQuery.of(ctx).viewInsets.bottom + 18,
            ),
            child: SingleChildScrollView(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text(
                    item.title,
                    style: const TextStyle(
                      fontSize: 18,
                      fontWeight: FontWeight.bold,
                    ),
                  ),
                  const SizedBox(height: 6),
                  Text('المتوفر بالمخزون: ${item.availableStock}'),
                  if (item.warrantyOptions.isNotEmpty) ...[
                    const SizedBox(height: 12),
                    const Text(
                      'خيار الضمان والسعر المعتمد:',
                      style: TextStyle(fontWeight: FontWeight.w600),
                    ),
                    ...item.warrantyOptions.map((w) {
                      final selected =
                          selectedOpt?.optionIndex == w.optionIndex;
                      return ListTile(
                        leading: Icon(
                          selected
                              ? Icons.radio_button_checked
                              : Icons.radio_button_off,
                          color: selected ? _accentRed : null,
                        ),
                        onTap: () => setSheet(() => selectedOpt = w),
                        title: Text(
                          '${w.duration} ${w.unit == 'year'
                              ? 'سنة'
                              : w.unit == 'month'
                              ? 'شهر'
                              : 'يوم'} · ${w.saleAmount} ر.ي',
                        ),
                        subtitle: Text('${w.guarantorName} — ${w.coverage}'),
                      );
                    }),
                  ],
                  const SizedBox(height: 8),
                  const Text(
                    'عنوان التوصيل في صنعاء:',
                    style: TextStyle(fontWeight: FontWeight.w600),
                  ),
                  DropdownButton<String>(
                    isExpanded: true,
                    value: selectedAddr.addressId,
                    items: _addresses
                        .map(
                          (a) => DropdownMenuItem(
                            value: a.addressId,
                            child: Text(
                              '${a.label}${a.roadDistanceKm != null ? ' (${a.roadDistanceKm} كم)' : ' (بدون مسافة)'}',
                            ),
                          ),
                        )
                        .toList(),
                    onChanged: (id) {
                      final match = _addresses.firstWhere(
                        (a) => a.addressId == id,
                      );
                      setSheet(() => selectedAddr = match);
                    },
                  ),
                  if (item.codEligible) ...[
                    const SizedBox(height: 8),
                    const Text(
                      'طريقة الدفع:',
                      style: TextStyle(fontWeight: FontWeight.w600),
                    ),
                    SegmentedButton<String>(
                      segments: const [
                        ButtonSegment(
                          value: 'prepaid',
                          label: Text('دفع مسبق'),
                        ),
                        ButtonSegment(
                          value: 'cod',
                          label: Text('عند الاستلام COD'),
                        ),
                      ],
                      selected: {paymentMethod},
                      onSelectionChanged: (v) =>
                          setSheet(() => paymentMethod = v.first),
                    ),
                  ],
                  const SizedBox(height: 16),
                  FilledButton(
                    style: FilledButton.styleFrom(backgroundColor: _accentRed),
                    onPressed: () {
                      Navigator.pop(ctx);
                      _executeCheckoutFlow(
                        item: item,
                        optionIndex: selectedOpt?.optionIndex,
                        addressId: selectedAddr.addressId,
                        paymentMethod: paymentMethod,
                      );
                    },
                    child: const Text('مراجعة عرض السعر'),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }

  Future<void> _executeCheckoutFlow({
    required CatalogItem item,
    int? optionIndex,
    required String addressId,
    required String paymentMethod,
  }) async {
    final s = _session;
    if (s == null || _busy || _pendingCheckout != null) return;
    setState(() {
      _busy = true;
      _statusMessage = null;
    });
    try {
      final quote = await _api.createQuote(
        s.token,
        skuId: item.skuId,
        deliveryAddressId: addressId,
        optionIndex: optionIndex,
        paymentMethod: paymentMethod,
      );
      if (!mounted || _session != s || _privacyCovered) return;
      final accepted = await showDialog<bool>(
        context: _dialogContext,
        builder: (context) => AlertDialog(
          title: const Text('إتمام الطلب'),
          content: Text(
            '${item.title}\n'
            'الإجمالي ${quote['amount']} ر.ي\n'
            '${paymentMethod == 'cod' ? 'الدفع عند الاستلام' : 'الدفع المسبق'}\n'
            'تُحجز الكمية 15 دقيقة بعد التأكيد.',
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(context, false),
              child: const Text('رجوع'),
            ),
            FilledButton(
              onPressed: () => Navigator.pop(context, true),
              child: const Text('تأكيد الحجز'),
            ),
          ],
        ),
      );
      if (accepted != true || !mounted || _session != s || _privacyCovered) {
        return;
      }
      _pendingCheckout = _Checkout(quote['quoteId'].toString(), paymentMethod);
    } on CustomerApiException catch (e) {
      if (!mounted || _session != s) return;
      if (e.status == 401 || e.status == 403) {
        _purgeSession(e.message);
      } else if (mounted) {
        setState(() => _statusMessage = e.message);
      }
    } finally {
      if (mounted && _session == s) setState(() => _busy = false);
    }
    if (_pendingCheckout != null) await _resumeCheckout();
  }

  Future<void> _resumeCheckout() async {
    final s = _session;
    final pending = _pendingCheckout;
    if (s == null || pending == null || _busy || _privacyCovered) return;
    setState(() => _busy = true);
    try {
      if (pending.attemptId == null) {
        await _api.reserveCheckout(
          s.token,
          pending.quoteId,
          key: pending.reservationKey,
        );
        if (!mounted || _session != s || _privacyCovered) return;
        if (pending.paymentMethod == 'cod') {
          await _api.confirmCod(
            s.token,
            pending.quoteId,
            key: pending.confirmationKey,
          );
        } else {
          final started = await _api.startPayment(
            s.token,
            pending.quoteId,
            key: pending.confirmationKey,
          );
          pending.attemptId = started['attemptId'] as String;
        }
      }
      if (!mounted || _session != s) return;
      String? paymentStatus;
      if (pending.attemptId case final id?) {
        final attempt = await _api.getPaymentAttempt(s.token, id);
        paymentStatus = attempt['status'] as String?;
      }
      if (!mounted || _session != s) return;
      final result = await _api.getCheckout(s.token, pending.quoteId);
      if (!mounted || _session != s) return;
      final orderId = result['orderId'];
      final unallocated = orderId == null && paymentStatus == 'collected';
      setState(() {
        if (orderId != null) {
          _pendingCheckout = null;
          _tabIndex = 1;
        } else if (paymentStatus == 'failed') {
          _pendingCheckout = null;
        }
        _statusMessage = switch ((orderId, paymentStatus, unallocated)) {
          (final id?, _, _) => 'تم تأكيد الطلب #$id.',
          (_, 'failed', _) => 'أفادت جهة الدفع بفشل المحاولة.',
          (_, _, true) =>
            'تم تحصيل الدفعة ولم يُنشأ الطلب. راجع خدمة العملاء برقم ${pending.quoteId}.',
          _ => 'الطلب ينتظر تأكيد الدفع من الجهة المعتمدة.',
        };
      });
      if (orderId != null) await _refreshAll();
    } on CustomerApiException catch (e) {
      if (!mounted || _session != s) return;
      if (e.status == 401 || e.status == 403) {
        _purgeSession(e.message);
      } else {
        setState(() {
          if (pending.attemptId == null &&
              (e.code == 'QUOTE_EXPIRED' || e.code == 'OUT_OF_STOCK')) {
            _pendingCheckout = null;
          }
          _statusMessage = e.message;
        });
      }
    } finally {
      if (mounted && _session == s) setState(() => _busy = false);
    }
  }

  Future<void> _addAddressDialog() async {
    final s = _session;
    if (s == null) return;
    var addressLabel = '';
    final ok = await showDialog<bool>(
      context: _dialogContext,
      builder: (ctx) => AlertDialog(
        title: const Text('إضافة عنوان في صنعاء'),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            TextField(
              onChanged: (value) => addressLabel = value,
              decoration: const InputDecoration(
                labelText: 'الوصف (مثال: حدة - شارع ١٤)',
              ),
            ),
          ],
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(ctx, false),
            child: const Text('إلغاء'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(ctx, true),
            child: const Text('حفظ'),
          ),
        ],
      ),
    );
    if (ok == true &&
        mounted &&
        _session == s &&
        !_privacyCovered &&
        addressLabel.trim().length >= 2) {
      try {
        await _api.createAddress(s.token, label: addressLabel);
        await _refreshAll();
      } on CustomerApiException catch (e) {
        if (mounted) setState(() => _statusMessage = e.message);
      }
    }
  }

  Future<void> _tipCourierDialog(CustomerOrderSummary order) async {
    final s = _session;
    if (s == null) return;
    var amount = '500';
    final ok = await showDialog<bool>(
      context: _dialogContext,
      builder: (ctx) => AlertDialog(
        title: Text('إكرامية للمندوب · طلب #${order.orderId}'),
        content: TextFormField(
          initialValue: amount,
          onChanged: (value) => amount = value,
          keyboardType: TextInputType.number,
          decoration: const InputDecoration(labelText: 'المبلغ بالريال اليمني'),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(ctx, false),
            child: const Text('إلغاء'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(ctx, true),
            child: const Text('إرسال'),
          ),
        ],
      ),
    );
    if (ok == true && amount.trim().isNotEmpty) {
      try {
        await _api.sendTip(s.token, order.orderId, amount.trim());
        await _refreshAll();
      } on CustomerApiException catch (e) {
        if (mounted) setState(() => _statusMessage = e.message);
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'مقطوب | العميل',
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
  }

  Widget _buildLoginScreen() => MaqtoopMobileSignIn(
    title: 'مقطوب | بوابة العميل',
    heading: 'أهلًا بك في مقطوب',
    description: 'ادخل بحساب العميل للمتابعة.',
    accountLabel: 'اسم حساب العميل',
    submitLabel: 'تسجيل الدخول',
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
            'البيانات الخاصة محجوبة',
            style: TextStyle(fontSize: 20, fontWeight: FontWeight.bold),
          ),
          const SizedBox(height: 12),
          FilledButton(
            onPressed: _revalidateSession,
            child: const Text('إعادة التحقق'),
          ),
          TextButton(onPressed: _logout, child: const Text('تسجيل الخروج')),
        ],
      ),
    ),
  );

  Widget _buildMainShell() => Scaffold(
    appBar: AppBar(
      backgroundColor: Colors.white,
      title: Row(
        children: [
          Image.asset(
            'assets/media/1a21aac70625752c7f8e.png',
            package: 'maqtoop_ui',
            width: 58,
            semanticLabel: 'مقطوب',
          ),
          if (_addresses.isNotEmpty) ...[
            const SizedBox(width: 12),
            Flexible(
              child: Text(
                _addresses.first.label,
                overflow: TextOverflow.ellipsis,
                style: const TextStyle(fontSize: 13),
              ),
            ),
          ],
        ],
      ),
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
        if (_pendingCheckout != null)
          TextButton(
            onPressed: _busy ? null : _resumeCheckout,
            child: const Text('متابعة الطلب الحالي'),
          ),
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
              _buildCatalogTab(),
              _buildOrdersTab(),
              _buildAddressesAndGiftsTab(),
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
          icon: Icon(Icons.storefront),
          label: 'المتجر والمطاعم',
        ),
        NavigationDestination(
          icon: Icon(Icons.receipt_long),
          label: 'طلباتي والضمان',
        ),
        NavigationDestination(
          icon: Icon(Icons.location_on),
          label: 'العناوين والهدايا',
        ),
      ],
    ),
  );

  Widget _buildCatalogTab() {
    if (_catalog.isEmpty) {
      return const Center(
        child: Padding(
          padding: EdgeInsets.all(24),
          child: Text('لا توجد أصناف منشورة للبيع حتى الآن.'),
        ),
      );
    }
    final query = _catalogQuery.trim().toLowerCase();
    final visible = _catalog.where((item) {
      return '${item.title} ${item.brand} ${item.model}'.toLowerCase().contains(
        query,
      );
    }).toList();
    return ListView.builder(
      padding: const EdgeInsets.all(12),
      itemCount: visible.length + 1,
      itemBuilder: (_, i) {
        if (i == 0) {
          return Padding(
            padding: const EdgeInsets.only(bottom: 12),
            child: TextField(
              key: const ValueKey('catalog-search'),
              controller: _searchController,
              onChanged: (value) => setState(() => _catalogQuery = value),
              decoration: InputDecoration(
                hintText: 'ابحث في متجر مقطوب',
                prefixIcon: const Icon(Icons.search),
                helperText: visible.isEmpty ? 'لا توجد نتائج' : null,
                filled: true,
                fillColor: Colors.white,
                border: OutlineInputBorder(
                  borderRadius: BorderRadius.circular(9),
                ),
              ),
            ),
          );
        }
        final item = visible[i - 1];
        final bytes = item.mediaIds.isNotEmpty
            ? _imageCache[item.mediaIds.first]
            : null;
        final price = item.warrantyOptions.isNotEmpty
            ? '${item.warrantyOptions.first.saleAmount} ر.ي'
            : 'يظهر في عرض السعر';
        return Card(
          margin: const EdgeInsets.only(bottom: 12),
          child: Padding(
            padding: const EdgeInsets.all(14),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                if (bytes != null)
                  ClipRRect(
                    borderRadius: BorderRadius.circular(10),
                    child: Image.memory(bytes, height: 150, fit: BoxFit.cover),
                  ),
                const SizedBox(height: 8),
                Row(
                  children: [
                    Expanded(
                      child: Text(
                        item.title,
                        style: const TextStyle(
                          fontSize: 16,
                          fontWeight: FontWeight.bold,
                        ),
                      ),
                    ),
                    if (item.isRestaurant) const Chip(label: Text('مطعم')),
                  ],
                ),
                Text(
                  '${item.brand} · ${item.model} · المتاح: ${item.availableStock}',
                ),
                const SizedBox(height: 6),
                Text(
                  'السعر: $price',
                  style: const TextStyle(
                    color: _accentRed,
                    fontWeight: FontWeight.bold,
                  ),
                ),
                const SizedBox(height: 10),
                FilledButton(
                  style: FilledButton.styleFrom(backgroundColor: _accentRed),
                  onPressed: item.availableStock > 0 && !_busy
                      ? () => _openBuySheet(item)
                      : null,
                  child: Text(
                    item.availableStock > 0 ? 'اختيار والطلب' : 'نفدت الكمية',
                  ),
                ),
              ],
            ),
          ),
        );
      },
    );
  }

  Widget _buildOrdersTab() {
    if (_orders.isEmpty) {
      return const Center(child: Text('لا توجد طلبات مسجلة بعد.'));
    }
    return ListView.builder(
      padding: const EdgeInsets.all(12),
      itemCount: _orders.length,
      itemBuilder: (_, i) {
        final o = _orders[i];
        return Card(
          margin: const EdgeInsets.only(bottom: 12),
          child: Padding(
            padding: const EdgeInsets.all(14),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(
                  'طلب #${o.orderId} · ${o.skuName}',
                  style: const TextStyle(fontWeight: FontWeight.bold),
                ),
                Text(
                  'المبلغ: ${o.amount} ر.ي · ${o.paymentMethod == 'cod' ? 'عند الاستلام' : 'مدفوع'}',
                ),
                Text(
                  'الحالة: ${o.delivered
                      ? 'تم التسليم'
                      : o.pickedUp
                      ? 'في الطريق مع المندوب'
                      : 'قيد التجهيز'}',
                ),
                if (o.deliveryCode != null && !o.delivered)
                  Padding(
                    padding: const EdgeInsets.only(top: 6),
                    child: Text(
                      'رمز تأكيد الاستلام للمندوب: ${o.deliveryCode}',
                      style: const TextStyle(
                        fontWeight: FontWeight.bold,
                        color: _accentRed,
                      ),
                    ),
                  ),
                for (final wc in o.warrantyCards)
                  Container(
                    margin: const EdgeInsets.only(top: 8),
                    padding: const EdgeInsets.all(10),
                    decoration: BoxDecoration(
                      color: const Color(0xfff7f8fb),
                      borderRadius: BorderRadius.circular(8),
                      border: Border.all(color: const Color(0xffe1e4ec)),
                    ),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          'بطاقة الضمان: ${wc.serialNumber} (${wc.status == 'active' ? 'سارية' : 'صادرة'})',
                          style: const TextStyle(fontWeight: FontWeight.w600),
                        ),
                        Text(
                          'الضامن: ${wc.guarantorName} · المدة: ${wc.duration} ${wc.unit}',
                        ),
                        Text('التغطية: ${wc.coverage}'),
                      ],
                    ),
                  ),
                if (o.delivered && o.tipYer == null) ...[
                  const SizedBox(height: 8),
                  OutlinedButton(
                    onPressed: () => _tipCourierDialog(o),
                    child: const Text('إرسال إكرامية للمندوب'),
                  ),
                ] else if (o.tipYer != null)
                  Padding(
                    padding: const EdgeInsets.only(top: 6),
                    child: Text('تم تسجيل إكرامية: ${o.tipYer} ر.ي'),
                  ),
              ],
            ),
          ),
        );
      },
    );
  }

  Widget _buildAddressesAndGiftsTab() => ListView(
    padding: const EdgeInsets.all(12),
    children: [
      Row(
        mainAxisAlignment: MainAxisAlignment.spaceBetween,
        children: [
          const Text(
            'عناوين التوصيل (صنعاء)',
            style: TextStyle(fontSize: 16, fontWeight: FontWeight.bold),
          ),
          FilledButton.tonal(
            onPressed: _addAddressDialog,
            child: const Text('عنوان جديد'),
          ),
        ],
      ),
      const SizedBox(height: 8),
      for (final a in _addresses)
        ListTile(
          leading: const Icon(Icons.place),
          title: Text(a.label),
          subtitle: Text(
            '${a.city} · المسافة: ${a.roadDistanceKm ?? 'غير محددة'} كم',
          ),
        ),
      const Divider(height: 24),
      const Text(
        'بطاقات الهدايا',
        style: TextStyle(fontSize: 16, fontWeight: FontWeight.bold),
      ),
      for (final gc in _giftCards)
        ListTile(
          leading: const Icon(Icons.card_giftcard),
          title: Text('بطاقة ${gc['code']}'),
          subtitle: Text('الرصيد: ${gc['balanceYer']} ر.ي · ${gc['status']}'),
        ),
    ],
  );
}
