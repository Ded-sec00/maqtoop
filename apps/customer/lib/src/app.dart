import 'dart:async';
import 'dart:typed_data';

import 'package:material_ui/material_ui.dart';

import 'api.dart';

const _defaultApiUrl = String.fromEnvironment(
  'MAQTOOP_API_URL',
  defaultValue: 'https://demo.maqtoop.local',
);

const _accentRed = Color(0xffe60022);
const _bgColor = Color(0xfff6f6f8);

class CustomerLiveApp extends StatelessWidget {
  const CustomerLiveApp({super.key, this.initialUrl});
  final String? initialUrl;

  @override
  Widget build(BuildContext context) => MaterialApp(
    title: 'مقطوب | العميل',
    debugShowCheckedModeBanner: false,
    theme: ThemeData(
      fontFamily: 'packages/maqtoop_ui/Maqtoob',
      scaffoldBackgroundColor: _bgColor,
      colorScheme: ColorScheme.fromSeed(seedColor: _accentRed),
      useMaterial3: true,
    ),
    builder: (context, child) => Directionality(textDirection: TextDirection.rtl, child: child!),
    home: _CustomerLiveHome(initialUrl: initialUrl),
  );
}

class _CustomerLiveHome extends StatefulWidget {
  const _CustomerLiveHome({required this.initialUrl});
  final String? initialUrl;

  @override
  State<_CustomerLiveHome> createState() => _CustomerLiveAppState();
}

class _CustomerLiveAppState extends State<_CustomerLiveHome>
    with WidgetsBindingObserver {
  late CustomerApi _api;
  CustomerSession? _session;
  bool _privacyCovered = false;
  bool _busy = false;
  String? _statusMessage;
  int _tabIndex = 0;

  List<CatalogItem> _catalog = const [];
  List<CustomerAddress> _addresses = const [];
  List<CustomerOrderSummary> _orders = const [];
  List<Map<String, dynamic>> _giftCards = const [];
  final Map<String, Uint8List> _imageCache = {};

  final _loginController = TextEditingController();
  final _passwordController = TextEditingController();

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
    } on CustomerApiException catch (e) {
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
    _imageCache.clear();
    if (!mounted) return;
    setState(() {
      _session = null;
      _privacyCovered = false;
      _catalog = const [];
      _addresses = const [];
      _orders = const [];
      _giftCards = const [];
      _statusMessage = message;
    });
  }

  Future<void> _login() async {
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
            _api.fetchMedia(s.token, item.skuId, assetId).then((bytes) {
              if (mounted && _session?.token == s.token) {
                setState(() => _imageCache[assetId] = bytes);
              }
            }).catchError((_) {});
          }
        }
      }
    } on CustomerApiException catch (e) {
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
          content: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              const Text('أدخل رابط HTTPS لخادم مقطوب التجريبي:'),
              const SizedBox(height: 10),
              TextFormField(
                initialValue: address,
                onChanged: (value) => address = value,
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
                  final u = validateMaqtoopServerUri(address);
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
    if (s == null) return;
    if (_addresses.isEmpty) {
      await _addAddressDialog();
      if (_addresses.isEmpty) return;
    }
    var selectedOpt = item.warrantyOptions.isEmpty
        ? null
        : item.warrantyOptions.first;
    var selectedAddr = _addresses.first;
    var paymentMethod = 'prepaid';
    if (!mounted) return;
    await showModalBottomSheet<void>(
      context: context,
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
                    ...item.warrantyOptions.map(
                      (w) {
                        final selected = selectedOpt?.optionIndex == w.optionIndex;
                        return ListTile(
                          leading: Icon(
                            selected ? Icons.radio_button_checked : Icons.radio_button_off,
                            color: selected ? _accentRed : null,
                          ),
                          onTap: () => setSheet(() => selectedOpt = w),
                          title: Text(
                            '${w.duration} ${w.unit == 'year' ? 'سنة' : w.unit == 'month' ? 'شهر' : 'يوم'} · ${w.saleAmount} ر.ي',
                          ),
                          subtitle: Text('${w.guarantorName} — ${w.coverage}'),
                        );
                      },
                    ),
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
                            child: Text(a.label),
                          ),
                        )
                        .toList(),
                    onChanged: (id) {
                      final match = _addresses.firstWhere((a) => a.addressId == id);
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
                        ButtonSegment(value: 'prepaid', label: Text('دفع مسبق')),
                        ButtonSegment(value: 'cod', label: Text('عند الاستلام COD')),
                      ],
                      selected: {paymentMethod},
                      onSelectionChanged: (v) =>
                          setSheet(() => paymentMethod = v.first),
                    ),
                  ],
                  const SizedBox(height: 16),
                  FilledButton(
                    style: FilledButton.styleFrom(backgroundColor: _accentRed),
                    onPressed: selectedOpt == null || item.publishedRevision < 1 ? null : () {
                      Navigator.pop(ctx);
                      _executeCheckoutFlow(
                        item: item,
                        optionIndex: selectedOpt!.optionIndex,
                        addressId: selectedAddr.addressId,
                        paymentMethod: paymentMethod,
                      );
                    },
                    child: const Text('متابعة الحجز والتأكيد'),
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
    required int optionIndex,
    required String addressId,
    required String paymentMethod,
  }) async {
    final s = _session;
    if (s == null) return;
    setState(() {
      _busy = true;
      _statusMessage = null;
    });
    try {
      final quote = await _api.createQuote(
        s.token,
        skuId: item.skuId,
        submissionId: item.submissionId,
        publishedRevision: item.publishedRevision,
        deliveryAddressId: addressId,
        optionIndex: optionIndex,
        paymentMethod: paymentMethod,
      );
      final quoteId = quote['quoteId'].toString();
      await _api.reserveCheckout(s.token, quoteId);

      if (paymentMethod == 'cod') {
        await _api.confirmCod(s.token, quoteId);
        if (mounted) {
          setState(() {
            _statusMessage = 'تم تأكيد طلب الدفع عند الاستلام (#$quoteId).';
            _tabIndex = 1;
          });
        }
        await _refreshAll();
        return;
      }

      final attempt = await _api.startPayment(s.token, quoteId);
      final attemptId = attempt['attemptId'].toString();
      var state = attempt['status'].toString();
      for (var i = 0; i < 6 && state != 'collected' && state != 'failed'; i++) {
        await Future<void>.delayed(const Duration(milliseconds: 800));
        final polled = await _api.getPaymentAttempt(s.token, attemptId);
        state = polled['status'].toString();
      }
      final checkout = await _api.getCheckout(s.token, quoteId);
      if (mounted) {
        final orderId = checkout['orderId']?.toString();
        setState(() {
          _statusMessage = orderId != null
              ? 'تم الدفع وتأكيد الطلب (#$orderId) وإصدار بطاقة الضمان.'
              : 'تم بدء محاولة الدفع (#$attemptId · $state). تفقد حالة الطلب.';
          if (orderId != null) _tabIndex = 1;
        });
      }
      await _refreshAll();
    } on CustomerApiException catch (e) {
      if (e.status == 401 || e.status == 403) {
        _purgeSession(e.message);
      } else if (mounted) {
        setState(() => _statusMessage = e.message);
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _addAddressDialog() async {
    final s = _session;
    if (s == null) return;
    var label = '';
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('إضافة عنوان في صنعاء'),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            TextField(
              onChanged: (value) => label = value,
              decoration: const InputDecoration(labelText: 'الوصف (مثال: حدة - شارع ١٤)'),
            ),
            const SizedBox(height: 10),
            const Text('يتاح الدفع عند الاستلام بعد اعتماد مسافة الطريق من الإدارة.'),
          ],
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('إلغاء')),
          FilledButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('حفظ')),
        ],
      ),
    );
    if (ok == true && label.trim().length >= 2) {
      try {
        await _api.createAddress(
          s.token,
          label: label,
        );
        await _refreshAll();
      } on CustomerApiException catch (e) {
        if (mounted) setState(() => _statusMessage = e.message);
      }
    }
  }

  Future<void> _openWarrantyClaim(WarrantyCardInfo card) async {
    final session = _session;
    if (session == null) return;
    var description = '';
    var lastDescription = '';
    var key = newIdempotencyKey('warranty-claim');
    var submitting = false;
    String? error;
    final submitted = await showDialog<bool>(
      context: context,
      barrierDismissible: false,
      builder: (dialog) => StatefulBuilder(
        builder: (context, setDialog) => PopScope(
          canPop: !submitting,
          child: AlertDialog(
            title: const Text('فتح مطالبة ضمان'),
            content: TextField(
              onChanged: (value) => description = value,
              enabled: !submitting,
              maxLines: 4,
              maxLength: 1000,
              decoration: InputDecoration(labelText: 'صف المشكلة', errorText: error),
            ),
            actions: [
              TextButton(onPressed: submitting ? null : () => Navigator.pop(dialog), child: const Text('إلغاء')),
              FilledButton(
                onPressed: submitting ? null : () async {
                  final input = description.trim();
                  if (input.length < 10) {
                    setDialog(() => error = 'اكتب وصفًا من ١٠ أحرف على الأقل.');
                    return;
                  }
                  if (lastDescription.isNotEmpty && input != lastDescription) {
                    key = newIdempotencyKey('warranty-claim');
                  }
                  lastDescription = input;
                  setDialog(() { submitting = true; error = null; });
                  try {
                    await _api.openWarrantyClaim(session.token, cardId: card.cardId, description: input, key: key);
                    if (dialog.mounted) Navigator.pop(dialog, true);
                  } on CustomerApiException catch (exception) {
                    if (dialog.mounted) setDialog(() { submitting = false; error = exception.message; });
                  }
                },
                child: Text(submitting ? 'جارٍ الإرسال' : 'إرسال المطالبة'),
              ),
            ],
          ),
        ),
      ),
    );
    if (submitted == true && mounted) await _refreshAll();
  }

  Future<void> _tipCourierDialog(CustomerOrderSummary order) async {
    final s = _session;
    if (s == null) return;
    var amount = '500';
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text('إكرامية للمندوب · طلب #${order.orderId}'),
        content: TextFormField(
          initialValue: amount,
          onChanged: (value) => amount = value,
          keyboardType: TextInputType.number,
          decoration: const InputDecoration(labelText: 'المبلغ بالريال اليمني'),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('إلغاء')),
          FilledButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('إرسال')),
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
                  const Text(
                    'مقطوب | بوابة العميل',
                    style: TextStyle(fontSize: 22, fontWeight: FontWeight.bold),
                  ),
                  const SizedBox(height: 6),
                  Text('الخادم: ${_api.baseUri}', textDirection: TextDirection.ltr),
                  const SizedBox(height: 16),
                  TextField(
                    controller: _loginController,
                    textDirection: TextDirection.ltr,
                    decoration: const InputDecoration(
                      labelText: 'اسم حساب العميل',
                      border: OutlineInputBorder(),
                    ),
                  ),
                  const SizedBox(height: 12),
                  TextField(
                    controller: _passwordController,
                    obscureText: true,
                    textDirection: TextDirection.ltr,
                    decoration: const InputDecoration(
                      labelText: 'كلمة المرور',
                      border: OutlineInputBorder(),
                    ),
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
                        ? const SizedBox(
                            height: 18,
                            width: 18,
                            child: CircularProgressIndicator(strokeWidth: 2, color: Colors.white),
                          )
                        : const Text('تسجيل الدخول'),
                  ),
                  TextButton(
                    onPressed: _busy ? null : _configureServerDialog,
                    child: const Text('إعداد عنوان الخادم'),
                  ),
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
          const Text('البيانات الخاصة محجوبة', style: TextStyle(fontSize: 20, fontWeight: FontWeight.bold)),
          const SizedBox(height: 12),
          FilledButton(onPressed: _revalidateSession, child: const Text('إعادة التحقق')),
          TextButton(onPressed: _logout, child: const Text('تسجيل الخروج')),
        ],
      ),
    ),
  );

  Widget _buildMainShell() => Scaffold(
    appBar: AppBar(
      title: Text('أهلاً ${_session!.displayName}'),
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
        NavigationDestination(icon: Icon(Icons.storefront), label: 'المتجر والمطاعم'),
        NavigationDestination(icon: Icon(Icons.receipt_long), label: 'طلباتي والضمان'),
        NavigationDestination(icon: Icon(Icons.location_on), label: 'العناوين والهدايا'),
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
    return ListView.builder(
      padding: const EdgeInsets.all(12),
      itemCount: _catalog.length,
      itemBuilder: (_, i) {
        final item = _catalog[i];
        final bytes = item.mediaIds.isNotEmpty ? _imageCache[item.mediaIds.first] : null;
        final price = item.warrantyOptions.isNotEmpty
            ? '${item.warrantyOptions.first.saleAmount} ر.ي'
            : 'حسب الاتفاق';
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
                        style: const TextStyle(fontSize: 16, fontWeight: FontWeight.bold),
                      ),
                    ),
                    if (item.isRestaurant)
                      const Chip(label: Text('مطعم مؤهل COD')),
                  ],
                ),
                Text('${item.brand} · ${item.model} · المتاح: ${item.availableStock}'),
                const SizedBox(height: 6),
                Text('السعر: $price', style: const TextStyle(color: _accentRed, fontWeight: FontWeight.bold)),
                const SizedBox(height: 10),
                FilledButton(
                  style: FilledButton.styleFrom(backgroundColor: _accentRed),
                  onPressed: item.availableStock > 0 && !_busy ? () => _openBuySheet(item) : null,
                  child: Text(item.availableStock > 0 ? 'اختيار والطلب' : 'نفدت الكمية'),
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
                Text('طلب #${o.orderId} · ${o.skuName}', style: const TextStyle(fontWeight: FontWeight.bold)),
                Text('المبلغ: ${o.amount} ر.ي · ${o.paymentMethod == 'cod' ? 'عند الاستلام' : 'مدفوع'}'),
                Text('الحالة: ${o.delivered ? 'تم التسليم' : o.pickedUp ? 'في الطريق مع المندوب' : 'قيد التجهيز'}'),
                if (o.deliveryCode != null && !o.delivered)
                  Padding(
                    padding: const EdgeInsets.only(top: 6),
                    child: Text(
                      'رمز تأكيد الاستلام للمندوب: ${o.deliveryCode}',
                      style: const TextStyle(fontWeight: FontWeight.bold, color: _accentRed),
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
                        Text('بطاقة الضمان${wc.serialNumber.isEmpty ? '' : ': ${wc.serialNumber}'}',
                            style: const TextStyle(fontWeight: FontWeight.w600)),
                        Text('الضامن: ${wc.guarantorName} · المدة: ${wc.duration} ${wc.unit}'),
                        Text('التغطية: ${wc.coverage}'),
                        if (wc.activationPending == 'awaiting_policy') const Text('بانتظار اعتماد سياسة بدء الضمان'),
                        if (wc.activationPending == 'awaiting_serial') const Text('بانتظار توثيق الرقم التسلسلي'),
                        if (wc.activationPending == 'awaiting_start_event') const Text('بانتظار تحقق حدث بدء الضمان'),
                        if (wc.activatedAt case final start?) Text('بداية الضمان: ${MaterialLocalizations.of(context).formatMediumDate(start.toLocal())}'),
                        if (wc.expiresAt case final end?) Text('انتهاء الضمان: ${MaterialLocalizations.of(context).formatMediumDate(end.toLocal())}'),
                        if (wc.exclusions.isNotEmpty) Text('الاستثناءات: ${wc.exclusions}'),
                        if (wc.claimProcedure.isNotEmpty) Text('إجراءات المطالبة: ${wc.claimProcedure}'),
                        if (wc.replacementTerms.isNotEmpty) Text('شروط الاستبدال: ${wc.replacementTerms}'),
                        for (final claim in wc.claims)
                          Text('مطالبة ${claim.id} · ${claim.status == 'open' ? 'مفتوحة' : 'مغلقة'} · ${claim.description}'),
                        if (wc.canOpenClaim)
                          OutlinedButton(onPressed: () => _openWarrantyClaim(wc), child: const Text('فتح مطالبة ضمان')),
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
          const Text('عناوين التوصيل (صنعاء)', style: TextStyle(fontSize: 16, fontWeight: FontWeight.bold)),
          FilledButton.tonal(onPressed: _addAddressDialog, child: const Text('عنوان جديد')),
        ],
      ),
      const SizedBox(height: 8),
      for (final a in _addresses)
        ListTile(
          leading: const Icon(Icons.place),
          title: Text(a.label),
          subtitle: Text(a.city),
        ),
      const Divider(height: 24),
      const Text('بطاقات الهدايا', style: TextStyle(fontSize: 16, fontWeight: FontWeight.bold)),
      for (final gc in _giftCards)
        ListTile(
          leading: const Icon(Icons.card_giftcard),
          title: Text('بطاقة ${gc['code']}'),
          subtitle: Text('الرصيد: ${gc['balanceYer']} ر.ي · ${gc['status']}'),
        ),
    ],
  );
}
