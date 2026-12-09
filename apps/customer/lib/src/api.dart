import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:math';
import 'dart:typed_data';

class CustomerApiException implements Exception {
  const CustomerApiException({
    this.status,
    required this.code,
    required this.message,
  });
  final int? status;
  final String code;
  final String message;

  @override
  String toString() => message;
}

class CustomerSession {
  const CustomerSession({
    required this.token,
    required this.loginName,
    required this.role,
    required this.displayName,
    required this.expiresAt,
  });
  final String token;
  final String loginName;
  final String role;
  final String displayName;
  final DateTime expiresAt;
}

class CustomerWarrantyOption {
  const CustomerWarrantyOption({
    required this.optionIndex,
    required this.saleAmount,
    required this.duration,
    required this.unit,
    required this.guarantorKind,
    required this.guarantorName,
    required this.coverage,
    required this.exclusions,
    required this.claimProcedure,
    required this.startTerms,
    required this.replacementTerms,
  });

  final int optionIndex;
  final String saleAmount;
  final int duration;
  final String unit;
  final String guarantorKind;
  final String guarantorName;
  final String coverage;
  final String exclusions;
  final String claimProcedure;
  final String startTerms;
  final String replacementTerms;

  factory CustomerWarrantyOption.fromJson(Map<String, dynamic> j) =>
      CustomerWarrantyOption(
        optionIndex: (j['optionIndex'] as num).toInt(),
        saleAmount: (j['saleAmount'] ?? '').toString(),
        duration: (j['duration'] as num?)?.toInt() ?? 0,
        unit: (j['unit'] ?? 'month').toString(),
        guarantorKind: (j['guarantorKind'] ?? '').toString(),
        guarantorName: (j['guarantorName'] ?? '').toString(),
        coverage: (j['coverage'] ?? '').toString(),
        exclusions: (j['exclusions'] ?? '').toString(),
        claimProcedure: (j['claimProcedure'] ?? '').toString(),
        startTerms: (j['startTerms'] ?? '').toString(),
        replacementTerms: (j['replacementTerms'] ?? '').toString(),
      );
}

class CatalogItem {
  const CatalogItem({
    required this.submissionId,
    required this.publishedRevision,
    required this.skuId,
    required this.skuName,
    required this.title,
    required this.brand,
    required this.model,
    required this.color,
    required this.description,
    required this.mediaIds,
    required this.availableStock,
    required this.codEligible,
    required this.isRestaurant,
    required this.codMaxRoadKm,
    required this.warrantyOptions,
  });

  final String submissionId;
  final int publishedRevision;
  final String skuId;
  final String skuName;
  final String title;
  final String brand;
  final String model;
  final String color;
  final String description;
  final List<String> mediaIds;
  final int availableStock;
  final bool codEligible;
  final bool isRestaurant;
  final double codMaxRoadKm;
  final List<CustomerWarrantyOption> warrantyOptions;

  factory CatalogItem.fromJson(Map<String, dynamic> j) => CatalogItem(
    submissionId: (j['submissionId'] ?? '').toString(),
    publishedRevision: (j['publishedRevision'] as num?)?.toInt() ?? 0,
    skuId: (j['skuId'] ?? '').toString(),
    skuName: (j['skuName'] ?? '').toString(),
    title: (j['title'] ?? j['skuName'] ?? '').toString(),
    brand: (j['brand'] ?? '').toString(),
    model: (j['model'] ?? '').toString(),
    color: (j['color'] ?? '').toString(),
    description: (j['description'] ?? '').toString(),
    mediaIds: ((j['mediaIds'] as List?) ?? const [])
        .map((e) => e.toString())
        .toList(),
    availableStock: (j['availableStock'] as num?)?.toInt() ?? 0,
    codEligible: j['codEligible'] == true,
    isRestaurant: j['isRestaurant'] == true,
    codMaxRoadKm: (j['codMaxRoadKm'] as num?)?.toDouble() ?? 5.0,
    warrantyOptions: ((j['warrantyOptions'] as List?) ?? const [])
        .map((e) => CustomerWarrantyOption.fromJson(Map<String, dynamic>.from(e as Map)))
        .toList(),
  );
}

class CustomerAddress {
  const CustomerAddress({
    required this.addressId,
    required this.city,
    required this.label,
  });

  final String addressId;
  final String city;
  final String label;

  factory CustomerAddress.fromJson(Map<String, dynamic> j) => CustomerAddress(
    addressId: (j['addressId'] ?? '').toString(),
    city: (j['city'] ?? 'Sanaa').toString(),
    label: (j['label'] ?? '').toString(),
  );
}

class WarrantyCardInfo {
  const WarrantyCardInfo({
    required this.cardId,
    required this.serialNumber,
    required this.duration,
    required this.unit,
    required this.guarantorName,
    required this.coverage,
    required this.status,
    required this.activatedAt,
    required this.expiresAt,
    required this.activationPending,
    required this.exclusions,
    required this.claimProcedure,
    required this.replacementTerms,
    required this.claims,
  });

  final String cardId;
  final String serialNumber;
  final int duration;
  final String unit;
  final String guarantorName;
  final String coverage;
  final String status;
  final DateTime? activatedAt;
  final DateTime? expiresAt;
  final String activationPending;
  final String exclusions;
  final String claimProcedure;
  final String replacementTerms;
  final List<WarrantyClaimInfo> claims;

  bool get canOpenClaim => status == 'active' &&
      (expiresAt?.isAfter(DateTime.now()) ?? false) &&
      !claims.any((claim) => claim.status == 'open');

  factory WarrantyCardInfo.fromJson(Map<String, dynamic> j) =>
      WarrantyCardInfo(
        cardId: (j['cardId'] ?? '').toString(),
        serialNumber: (j['serialNumber'] ?? '').toString(),
        duration: (j['duration'] as num?)?.toInt() ?? 0,
        unit: (j['unit'] ?? '').toString(),
        guarantorName: (j['guarantorName'] ?? '').toString(),
        coverage: (j['coverage'] ?? '').toString(),
        status: (j['status'] ?? 'issued').toString(),
        activatedAt: DateTime.tryParse((j['activatedAt'] ?? '').toString()),
        expiresAt: DateTime.tryParse((j['expiresAt'] ?? '').toString()),
        activationPending: (j['activationPending'] ?? '').toString(),
        exclusions: (j['exclusions'] ?? '').toString(),
        claimProcedure: (j['claimProcedure'] ?? '').toString(),
        replacementTerms: (j['replacementTerms'] ?? '').toString(),
        claims: ((j['claims'] as List?) ?? const [])
            .map((e) => WarrantyClaimInfo.fromJson(Map<String, dynamic>.from(e as Map)))
            .toList(),
      );
}

class WarrantyClaimInfo {
  const WarrantyClaimInfo(this.id, this.status, this.description);

  final String id;
  final String status;
  final String description;

  factory WarrantyClaimInfo.fromJson(Map<String, dynamic> json) =>
      WarrantyClaimInfo(
        (json['claimId'] ?? '').toString(),
        (json['status'] ?? '').toString(),
        (json['description'] ?? '').toString(),
      );
}

class CustomerOrderSummary {
  const CustomerOrderSummary({
    required this.orderId,
    required this.skuId,
    required this.skuName,
    required this.amount,
    required this.paymentMethod,
    required this.pickedUp,
    required this.delivered,
    required this.deliveryCode,
    required this.warrantyCards,
    required this.tipYer,
  });

  final String orderId;
  final String skuId;
  final String skuName;
  final String amount;
  final String paymentMethod;
  final bool pickedUp;
  final bool delivered;
  final String? deliveryCode;
  final List<WarrantyCardInfo> warrantyCards;
  final String? tipYer;

  factory CustomerOrderSummary.fromJson(Map<String, dynamic> j) =>
      CustomerOrderSummary(
        orderId: (j['orderId'] ?? '').toString(),
        skuId: (j['skuId'] ?? '').toString(),
        skuName: (j['skuName'] ?? '').toString(),
        amount: (j['amount'] ?? '').toString(),
        paymentMethod: (j['paymentMethod'] ?? 'prepaid').toString(),
        pickedUp: j['pickedUp'] == true,
        delivered: j['delivered'] == true,
        deliveryCode: j['deliveryCode']?.toString(),
        warrantyCards: ((j['warrantyCards'] as List?) ?? const [])
            .map((e) => WarrantyCardInfo.fromJson(Map<String, dynamic>.from(e as Map)))
            .toList(),
        tipYer: j['tipYer']?.toString(),
      );
}

String newIdempotencyKey([String prefix = 'cust']) {
  final rnd = Random.secure();
  final bytes = List<int>.generate(12, (_) => rnd.nextInt(256));
  return '$prefix-${base64UrlEncode(bytes).replaceAll('=', '')}';
}

Uri validateMaqtoopServerUri(String raw) {
  final parsed = Uri.tryParse(raw.trim());
  if (parsed == null || !parsed.hasScheme || parsed.host.isEmpty) {
    throw const CustomerApiException(
      code: 'INVALID_URL',
      message: 'أدخل عنوان خادم HTTPS صالحًا.',
    );
  }
  final host = parsed.host.toLowerCase();
  final isLoopback = host == '127.0.0.1' || host == 'localhost' || host == '::1';
  if (parsed.scheme == 'https') return parsed;
  if (parsed.scheme == 'http' && isLoopback) return parsed;
  throw const CustomerApiException(
    code: 'INSECURE_ORIGIN',
    message: 'يُمنع الاتصال غير المشفر؛ استخدم HTTPS أو خادم التجربة المحلي فقط.',
  );
}

class CustomerApi {
  CustomerApi({required Uri baseUri}) : _baseUri = validateMaqtoopServerUri(baseUri.toString()) {
    _client.connectionTimeout = const Duration(seconds: 6);
  }

  Uri _baseUri;
  final HttpClient _client = HttpClient();

  Uri get baseUri => _baseUri;
  void updateBaseUri(Uri next) {
    _baseUri = validateMaqtoopServerUri(next.toString());
  }

  void close() => _client.close(force: true);

  Future<CustomerSession> login(String loginName, String password) async {
    final json = await _request(
      'POST',
      '/v1/auth/login',
      body: {'loginName': loginName.trim(), 'password': password},
    );
    final user = Map<String, dynamic>.from(json['user'] as Map);
    final role = (user['role'] ?? '').toString();
    if (role != 'customer') {
      final token = (json['accessToken'] ?? '').toString();
      if (token.isNotEmpty) {
        await logout(token).catchError((_) {});
      }
      throw const CustomerApiException(
        status: 403,
        code: 'WRONG_ROLE',
        message: 'هذا الحساب غير مخصص لتطبيق العميل.',
      );
    }
    return CustomerSession(
      token: json['accessToken'].toString(),
      loginName: user['loginName'].toString(),
      role: role,
      displayName: (user['displayName'] ?? user['loginName']).toString(),
      expiresAt: DateTime.parse(json['expiresAt'].toString()),
    );
  }

  Future<void> verifyMe(String token) async {
    final json = await _request('GET', '/v1/accounts/me', token: token);
    if (json['role'] != 'customer') {
      throw const CustomerApiException(
        status: 403,
        code: 'WRONG_ROLE',
        message: 'تغيّر دور الحساب؛ أعد تسجيل الدخول.',
      );
    }
  }

  Future<void> logout(String token) async {
    await _request('POST', '/v1/auth/logout', token: token, body: const {});
  }

  Future<List<CatalogItem>> fetchCatalog(String token) async {
    final res = await _request('GET', '/v1/catalog/handsets', token: token);
    return ((res['items'] as List?) ?? const [])
        .map((e) => CatalogItem.fromJson(Map<String, dynamic>.from(e as Map)))
        .toList();
  }

  Future<Uint8List> fetchMedia(String token, String skuId, String assetId) async {
    final bytes = await _requestBytes(
      'GET',
      '/v1/catalog/handsets/$skuId/media/$assetId',
      token: token,
    );
    return bytes;
  }

  Future<List<CustomerAddress>> fetchAddresses(String token) async {
    final res = await _request('GET', '/v1/customer/addresses', token: token);
    return ((res['items'] as List?) ?? const [])
        .map((e) => CustomerAddress.fromJson(Map<String, dynamic>.from(e as Map)))
        .toList();
  }

  Future<CustomerAddress> createAddress(
    String token, {
    required String label,
    String? key,
  }) async {
    final res = await _request(
      'POST',
      '/v1/customer/addresses',
      token: token,
      idempotencyKey: key ?? newIdempotencyKey('addr'),
      body: {
        'city': 'Sanaa',
        'label': label.trim(),
      },
    );
    return CustomerAddress.fromJson(res);
  }

  Future<Map<String, dynamic>> createQuote(
    String token, {
    required String skuId,
    required String submissionId,
    required int publishedRevision,
    required String deliveryAddressId,
    required int optionIndex,
    String paymentMethod = 'prepaid',
    String? key,
  }) => _request(
    'POST',
    '/v1/quotes',
    token: token,
    idempotencyKey: key ?? newIdempotencyKey('quote'),
    body: {
      'skuId': skuId,
      'submissionId': submissionId,
      'publishedRevision': publishedRevision,
      'quantity': 1,
      'deliveryAddressId': deliveryAddressId,
      'optionIndex': optionIndex,
      'paymentMethod': paymentMethod,
    },
  );

  Future<Map<String, dynamic>> openWarrantyClaim(
    String token, {
    required String cardId,
    required String description,
    required String key,
  }) => _request(
    'POST',
    '/v1/customer/warranty-claims',
    token: token,
    idempotencyKey: key,
    body: {'cardId': cardId, 'description': description},
  );

  Future<Map<String, dynamic>> reserveCheckout(
    String token,
    String quoteId, {
    String? key,
  }) => _request(
    'POST',
    '/v1/quotes/$quoteId/checkout',
    token: token,
    idempotencyKey: key ?? newIdempotencyKey('chk'),
    body: const {},
  );

  Future<Map<String, dynamic>> confirmCod(
    String token,
    String quoteId, {
    String? key,
  }) => _request(
    'POST',
    '/v1/checkouts/$quoteId/confirm-cod',
    token: token,
    idempotencyKey: key ?? newIdempotencyKey('cod'),
    body: const {},
  );

  Future<Map<String, dynamic>> startPayment(
    String token,
    String quoteId, {
    String? key,
  }) => _request(
    'POST',
    '/v1/checkouts/$quoteId/payment-attempts',
    token: token,
    idempotencyKey: key ?? newIdempotencyKey('pay'),
    body: const {},
  );

  Future<Map<String, dynamic>> getCheckout(String token, String quoteId) =>
      _request('GET', '/v1/checkouts/$quoteId', token: token);

  Future<Map<String, dynamic>> getPaymentAttempt(
    String token,
    String attemptId,
  ) => _request('GET', '/v1/payment-attempts/$attemptId', token: token);

  Future<Map<String, dynamic>> requestRefund(
    String token,
    String quoteId,
    String receiptId, {
    String? key,
  }) => _request(
    'POST',
    '/v1/checkouts/$quoteId/receipts/$receiptId/refunds',
    token: token,
    idempotencyKey: key ?? newIdempotencyKey('ref'),
    body: const {},
  );

  Future<Map<String, dynamic>> acceptReplacement(
    String token,
    String quoteId,
    String receiptId,
    String replacementQuoteId, {
    String? key,
  }) => _request(
    'POST',
    '/v1/checkouts/$quoteId/receipts/$receiptId/replacement',
    token: token,
    idempotencyKey: key ?? newIdempotencyKey('rep'),
    body: {'replacementQuoteId': replacementQuoteId},
  );

  Future<List<CustomerOrderSummary>> fetchOrders(String token) async {
    final res = await _request('GET', '/v1/orders', token: token);
    return ((res['items'] as List?) ?? const [])
        .map((e) => CustomerOrderSummary.fromJson(Map<String, dynamic>.from(e as Map)))
        .toList();
  }

  Future<void> sendTip(
    String token,
    String orderId,
    String amountYer, {
    String? key,
  }) async {
    await _request(
      'POST',
      '/v1/orders/$orderId/tips',
      token: token,
      idempotencyKey: key ?? newIdempotencyKey('tip'),
      body: {'amountYer': amountYer.trim()},
    );
  }

  Future<List<Map<String, dynamic>>> fetchGiftCards(String token) async {
    final res = await _request('GET', '/v1/gift-cards', token: token);
    return ((res['items'] as List?) ?? const [])
        .map((e) => Map<String, dynamic>.from(e as Map))
        .toList();
  }

  Future<Map<String, dynamic>> createGiftCard(
    String token,
    String amountYer, {
    String? key,
  }) => _request(
    'POST',
    '/v1/gift-cards',
    token: token,
    idempotencyKey: key ?? newIdempotencyKey('gc'),
    body: {'amountYer': amountYer.trim()},
  );

  Future<Map<String, dynamic>> _request(
    String method,
    String path, {
    String? token,
    String? idempotencyKey,
    Map<String, dynamic>? body,
  }) async {
    final bytes = await _requestBytes(
      method,
      path,
      token: token,
      idempotencyKey: idempotencyKey,
      body: body,
      maxBytes: 1024 * 1024,
    );
    if (bytes.isEmpty) return <String, dynamic>{};
    return Map<String, dynamic>.from(jsonDecode(utf8.decode(bytes)) as Map);
  }

  Future<Uint8List> _requestBytes(
    String method,
    String path, {
    String? token,
    String? idempotencyKey,
    Map<String, dynamic>? body,
    int maxBytes = 6 * 1024 * 1024,
  }) async {
    final target = _baseUri.resolve(path);
    late final HttpClientRequest req;
    try {
      req = await _client.openUrl(method, target).timeout(const Duration(seconds: 10));
    } on TimeoutException {
      throw const CustomerApiException(
        code: 'TIMEOUT',
        message: 'انتهت مهلة الاتصال بالخادم؛ تحقق من النتيجة قبل إعادة الطلب.',
      );
    } on SocketException {
      throw const CustomerApiException(
        code: 'NETWORK_ERROR',
        message: 'تعذر الوصول إلى الخادم؛ تحقق من اتصال الإنترنت وعنوان الخادم.',
      );
    }
    req.followRedirects = false;
    req.headers.set('accept', 'application/json');
    if (token != null) req.headers.set('authorization', 'Bearer $token');
    if (idempotencyKey != null) req.headers.set('idempotency-key', idempotencyKey);
    if (body != null) {
      req.headers.set('content-type', 'application/json; charset=utf-8');
      req.add(utf8.encode(jsonEncode(body)));
    }
    late final HttpClientResponse res;
    try {
      res = await req.close().timeout(const Duration(seconds: 15));
    } on TimeoutException {
      throw const CustomerApiException(
        code: 'TIMEOUT',
        message: 'انقطع الرد من الخادم قبل التأكيد.',
      );
    } on SocketException {
      throw const CustomerApiException(
        code: 'NETWORK_ERROR',
        message: 'انقطع الاتصال أثناء العملية.',
      );
    }

    if (res.isRedirect) {
      await res.drain<void>().catchError((_) {});
      throw const CustomerApiException(
        status: 302,
        code: 'REDIRECT_REFUSED',
        message: 'تم رفض إعادة التوجيه حفاظًا على أمان الجلسة.',
      );
    }

    final builder = BytesBuilder(copy: false);
    await for (final chunk in res) {
      if (builder.length + chunk.length > maxBytes) {
        throw const CustomerApiException(
          code: 'RESPONSE_TOO_LARGE',
          message: 'حجم رد الخادم يتجاوز الحد المسموح.',
        );
      }
      builder.add(chunk);
    }
    final data = builder.takeBytes();
    if (res.statusCode >= 200 && res.statusCode < 300) {
      return data;
    }

    String code = 'SERVER_ERROR';
    String msg = 'تعذر تنفيذ الطلب (${res.statusCode}).';
    try {
      final err = jsonDecode(utf8.decode(data)) as Map;
      code = (err['code'] ?? code).toString();
      msg = (err['message'] ?? msg).toString();
    } catch (_) {}
    throw CustomerApiException(status: res.statusCode, code: code, message: msg);
  }
}
