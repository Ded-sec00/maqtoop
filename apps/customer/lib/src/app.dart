import 'dart:async';
import 'dart:typed_data';

import 'package:maqtoop_ui/mobile_sign_in.dart';
import 'package:material_ui/material_ui.dart';

import 'api.dart';

part 'customer_reference.dart';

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
    await _showCustomerSheet<void>(
      context: _dialogContext,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setSheet) => Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            _referenceRow(
              title: item.title,
              subtitle: 'المتوفر بالمخزون: ${item.availableStock}',
            ),
            if (item.warrantyOptions.isNotEmpty) ...[
              const SizedBox(height: 12),
              const Text(
                'خيار الضمان والسعر المعتمد:',
                style: _referenceHeading,
              ),
              ...item.warrantyOptions.map((w) {
                final selected = selectedOpt?.optionIndex == w.optionIndex;
                return Material(
                  color: selected ? _referenceRose : Colors.white,
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(10),
                    side: const BorderSide(color: _referenceBorder),
                  ),
                  child: InkWell(
                    borderRadius: BorderRadius.circular(10),
                    onTap: () => setSheet(() => selectedOpt = w),
                    child: Padding(
                      padding: const EdgeInsets.all(8),
                      child: _referenceRow(
                        leading: Icon(
                          selected
                              ? Icons.radio_button_checked
                              : Icons.radio_button_off,
                          size: 18,
                          color: selected ? _accentRed : _referenceMuted,
                        ),
                        title:
                            '${w.duration} ${w.unit == 'year'
                                ? 'سنة'
                                : w.unit == 'month'
                                ? 'شهر'
                                : 'يوم'} · ${w.saleAmount} ر.ي',
                        subtitle: '${w.guarantorName} — ${w.coverage}',
                      ),
                    ),
                  ),
                );
              }),
            ],
            const SizedBox(height: 8),
            const Text('عنوان التوصيل في صنعاء:', style: _referenceHeading),
            const SizedBox(height: 5),
            DropdownButtonFormField<String>(
              isExpanded: true,
              initialValue: selectedAddr.addressId,
              decoration: _referenceField(),
              items: _addresses
                  .map(
                    (a) => DropdownMenuItem(
                      value: a.addressId,
                      child: Text(
                        '${a.label}${a.roadDistanceKm != null ? ' (${a.roadDistanceKm} كم)' : ' (بدون مسافة)'}',
                        overflow: TextOverflow.ellipsis,
                        style: _referenceBody,
                      ),
                    ),
                  )
                  .toList(),
              onChanged: (id) {
                if (id == null) return;
                final match = _addresses.firstWhere((a) => a.addressId == id);
                setSheet(() => selectedAddr = match);
              },
            ),
            if (item.codEligible) ...[
              const SizedBox(height: 8),
              const Text('طريقة الدفع:', style: _referenceHeading),
              SegmentedButton<String>(
                style: ButtonStyle(
                  textStyle: const WidgetStatePropertyAll(_referenceBody),
                  visualDensity: VisualDensity.compact,
                  shape: WidgetStatePropertyAll(
                    RoundedRectangleBorder(
                      borderRadius: BorderRadius.circular(8),
                    ),
                  ),
                ),
                segments: const [
                  ButtonSegment(value: 'prepaid', label: Text('دفع مسبق')),
                  ButtonSegment(value: 'cod', label: Text('عند الاستلام COD')),
                ],
                selected: {paymentMethod},
                onSelectionChanged: (v) =>
                    setSheet(() => paymentMethod = v.first),
              ),
            ],
            const SizedBox(height: 16),
            _referencePrimary('مراجعة عرض السعر', () {
              Navigator.pop(ctx);
              _executeCheckoutFlow(
                item: item,
                optionIndex: selectedOpt?.optionIndex,
                address: selectedAddr,
                paymentMethod: paymentMethod,
              );
            }),
          ],
        ),
      ),
    );
  }

  Future<void> _executeCheckoutFlow({
    required CatalogItem item,
    int? optionIndex,
    required CustomerAddress address,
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
        deliveryAddressId: address.addressId,
        optionIndex: optionIndex,
        paymentMethod: paymentMethod,
      );
      if (!mounted || _session != s || _privacyCovered) return;
      final tender = paymentMethod == 'cod'
          ? 'الدفع عند الاستلام'
          : 'الدفع المسبق';
      final accepted = await _navigatorKey.currentState!.push<bool>(
        MaterialPageRoute(
          builder: (_) => _CustomerFormPage(
            title: 'إتمام الطلب',
            submitLabel: 'تأكيد الحجز',
            onSubmit: (context) => Navigator.pop(context, true),
            children: [
              _referenceLabeledPanel(
                'يوصل إلى',
                _referencePanel(
                  radius: 10,
                  padding: const EdgeInsets.all(8),
                  child: _referenceRow(
                    title: address.label,
                    leading: _referenceIcon(
                      'cc2109982ef3a94bdc01',
                      color: _referenceMuted,
                    ),
                  ),
                ),
              ),
              const SizedBox(height: 7),
              _referenceLabeledPanel(
                'المنتجات',
                _referencePanel(
                  radius: 10,
                  padding: const EdgeInsets.all(8),
                  child: _referenceRow(title: item.title, subtitle: 'الكمية ١'),
                ),
              ),
              const SizedBox(height: 7),
              _referenceLabeledPanel(
                'ملخص الدفع',
                Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text(tender, style: _referenceCaption),
                    const Divider(height: 13, color: _referenceBorder),
                    _referenceRow(
                      title: 'الإجمالي',
                      trailing: Text(
                        '${quote['amount']} ر.ي',
                        style: _referenceHeading,
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 7),
              Container(
                padding: const EdgeInsets.all(8),
                decoration: BoxDecoration(
                  color: _referenceBlueSurface,
                  borderRadius: BorderRadius.circular(9),
                ),
                child: Row(
                  children: [
                    _referenceIcon(
                      '67434c2aa0d96b8e7376',
                      size: 14,
                      color: _referenceBlue,
                    ),
                    const SizedBox(width: 6),
                    const Flexible(
                      child: Text(
                        'تُحجز الكمية 15 دقيقة بعد التأكيد.',
                        style: TextStyle(fontSize: 10, color: _referenceBlue),
                      ),
                    ),
                  ],
                ),
              ),
            ],
          ),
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
    final formKey = GlobalKey<FormState>();
    final ok = await _navigatorKey.currentState!.push<bool>(
      MaterialPageRoute(
        builder: (_) => _CustomerFormPage(
          title: 'إضافة عنوان',
          formKey: formKey,
          submitLabel: 'حفظ العنوان',
          onSubmit: (context) {
            if (formKey.currentState!.validate()) Navigator.pop(context, true);
          },
          children: [
            _referenceLabeledPanel(
              'المحافظة',
              const Text('صنعاء', style: _referenceBody),
            ),
            const SizedBox(height: 12),
            _referenceLabeledPanel(
              'وصف الموقع',
              TextFormField(
                onChanged: (value) => addressLabel = value,
                style: _referenceBody,
                decoration: _referenceField(hint: 'مثال: حدة - شارع ١٤'),
                validator: (value) => (value?.trim().length ?? 0) < 2
                    ? 'أدخل وصفًا للعنوان.'
                    : null,
              ),
            ),
          ],
        ),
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
    final formKey = GlobalKey<FormState>();
    final ok = await _navigatorKey.currentState!.push<bool>(
      MaterialPageRoute(
        builder: (_) => _CustomerFormPage(
          title: 'أسعد مندوب التوصيل',
          formKey: formKey,
          submitLabel: 'إرسال إكرامية للمندوب',
          onSubmit: (context) {
            if (formKey.currentState!.validate()) Navigator.pop(context, true);
          },
          children: [
            _referenceLabeledPanel(
              'شكرًا لمندوبك',
              Text(
                'طلب #${order.orderId} · ${order.skuName}',
                style: _referenceBody,
              ),
            ),
            const SizedBox(height: 7),
            _referenceLabeledPanel(
              'قيمة الهدية',
              TextFormField(
                initialValue: amount,
                onChanged: (value) => amount = value,
                keyboardType: TextInputType.number,
                decoration: _referenceField(label: 'المبلغ بالريال اليمني'),
                style: _referenceBody,
                validator: (value) => (value?.trim().isEmpty ?? true)
                    ? 'أدخل مبلغ الإكرامية.'
                    : null,
              ),
            ),
          ],
        ),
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
    title: 'الدخول',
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
      toolbarHeight: 46,
      elevation: 0,
      titleSpacing: 11,
      title: Row(
        children: [
          Image.asset(
            'assets/media/1a21aac70625752c7f8e.png',
            package: 'maqtoop_ui',
            width: 58,
            semanticLabel: 'مقطوب',
          ),
          if (_addresses.isNotEmpty) ...[
            const SizedBox(width: 8),
            _referenceIcon(
              '683dc0fc176e9b42697d',
              size: 14,
              color: _referenceInk,
            ),
            const SizedBox(width: 4),
            Flexible(
              child: Text(
                _addresses.first.label,
                overflow: TextOverflow.ellipsis,
                style: const TextStyle(
                  fontSize: 10,
                  fontWeight: FontWeight.w700,
                ),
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
      height: 51,
      indicatorColor: Colors.transparent,
      selectedIndex: _tabIndex,
      onDestinationSelected: (i) => setState(() => _tabIndex = i),
      destinations: [
        NavigationDestination(
          icon: _referenceIcon(
            'b755ec3cdca5c30d68c4',
            color: _referenceMuted,
            size: 20,
          ),
          selectedIcon: _referenceIcon(
            'b755ec3cdca5c30d68c4',
            color: _accentRed,
            size: 20,
          ),
          label: 'المتجر والمطاعم',
        ),
        NavigationDestination(
          icon: _referenceIcon(
            '67a8f7f049c22bac5113',
            color: _referenceMuted,
            size: 20,
          ),
          selectedIcon: _referenceIcon(
            '67a8f7f049c22bac5113',
            color: _accentRed,
            size: 20,
          ),
          label: 'طلباتي والضمان',
        ),
        NavigationDestination(
          icon: _referenceIcon(
            '770fc01561df5730adfd',
            color: _referenceMuted,
            size: 20,
          ),
          selectedIcon: _referenceIcon(
            '770fc01561df5730adfd',
            color: _accentRed,
            size: 20,
          ),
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
    return LayoutBuilder(
      builder: (context, constraints) {
        final columns =
            constraints.maxWidth >= 300 &&
                MediaQuery.textScalerOf(context).scale(11) <= 16
            ? 2
            : 1;
        return ListView.builder(
          keyboardDismissBehavior: ScrollViewKeyboardDismissBehavior.onDrag,
          padding: const EdgeInsets.all(11),
          itemCount: (visible.length / columns).ceil() + 1,
          itemBuilder: (_, i) {
            if (i == 0) {
              return Padding(
                padding: const EdgeInsets.only(bottom: 9),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    TextField(
                      key: const ValueKey('catalog-search'),
                      controller: _searchController,
                      style: _referenceBody,
                      onChanged: (value) =>
                          setState(() => _catalogQuery = value),
                      decoration: _referenceField(
                        hint: 'ابحث في متجر مقطوب',
                        icon: Center(
                          widthFactor: 1,
                          heightFactor: 1,
                          child: _referenceIcon(
                            '7520f9d4d599b82d4e09',
                            size: 20,
                            color: _accentRed,
                          ),
                        ),
                      ),
                    ),
                    const SizedBox(height: 9),
                    Text(
                      visible.isEmpty ? 'لا توجد نتائج' : 'المنتجات',
                      style: _referenceHeading,
                    ),
                  ],
                ),
              );
            }
            final start = (i - 1) * columns;
            return Padding(
              padding: const EdgeInsets.only(bottom: 7),
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  for (var offset = 0; offset < columns; offset++) ...[
                    if (offset > 0) const SizedBox(width: 7),
                    Expanded(
                      child: start + offset < visible.length
                          ? _buildProductCard(visible[start + offset])
                          : const SizedBox.shrink(),
                    ),
                  ],
                ],
              ),
            );
          },
        );
      },
    );
  }

  Widget _buildProductCard(CatalogItem item) {
    final bytes = item.mediaIds.isNotEmpty
        ? _imageCache[item.mediaIds.first]
        : null;
    final price = item.warrantyOptions.isNotEmpty
        ? '${item.warrantyOptions.first.saleAmount} ر.ي'
        : 'يظهر في عرض السعر';
    return _referencePanel(
      radius: 12,
      padding: EdgeInsets.zero,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          ClipRRect(
            borderRadius: const BorderRadius.vertical(top: Radius.circular(11)),
            child: ColoredBox(
              color: const Color(0xfff0ebe5),
              child: SizedBox(
                height: 74,
                child: bytes != null
                    ? Image.memory(bytes, fit: BoxFit.cover)
                    : const Icon(
                        Icons.image_outlined,
                        color: _referenceMuted,
                        size: 20,
                      ),
              ),
            ),
          ),
          Padding(
            padding: const EdgeInsets.fromLTRB(6, 5, 6, 4),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(
                  item.title,
                  style: _referenceHeading,
                  maxLines: 2,
                  overflow: TextOverflow.ellipsis,
                ),
                Text(
                  price,
                  style: const TextStyle(
                    color: _accentRed,
                    fontSize: 11,
                    fontWeight: FontWeight.w700,
                  ),
                ),
                Text(
                  'المتاح: ${item.availableStock}',
                  style: _referenceCaption,
                ),
                _referencePrimary(
                  item.availableStock > 0 ? 'اختيار والطلب' : 'نفدت الكمية',
                  item.availableStock > 0 && !_busy
                      ? () => _openBuySheet(item)
                      : null,
                ),
              ],
            ),
          ),
        ],
      ),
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
