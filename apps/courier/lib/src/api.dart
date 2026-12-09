import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:math';

class CourierApiException implements Exception {
  const CourierApiException({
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

class CourierSession {
  const CourierSession({
    required this.token,
    required this.loginName,
    required this.displayName,
    required this.expiresAt,
  });
  final String token;
  final String loginName;
  final String displayName;
  final DateTime expiresAt;
}

class CourierTask {
  const CourierTask({
    required this.orderId,
    required this.skuName,
    required this.branchName,
    required this.city,
    required this.destination,
    required this.roadDistanceKm,
    required this.paymentMethod,
    required this.codDueYer,
    required this.codCollected,
    required this.pickedUp,
    required this.delivered,
  });

  final String orderId;
  final String skuName;
  final String branchName;
  final String city;
  final String destination;
  final double? roadDistanceKm;
  final String paymentMethod;
  final String codDueYer;
  final bool codCollected;
  final bool pickedUp;
  final bool delivered;

  factory CourierTask.fromJson(Map<String, dynamic> j) => CourierTask(
    orderId: (j['orderId'] ?? '').toString(),
    skuName: (j['skuName'] ?? '').toString(),
    branchName: (j['branchName'] ?? '').toString(),
    city: (j['city'] ?? 'Sanaa').toString(),
    destination: (j['destination'] ?? '').toString(),
    roadDistanceKm: (j['roadDistanceKm'] as num?)?.toDouble(),
    paymentMethod: (j['paymentMethod'] ?? 'prepaid').toString(),
    codDueYer: (j['codDueYer'] ?? '0').toString(),
    codCollected: j['codCollected'] == true,
    pickedUp: j['pickedUp'] == true,
    delivered: j['delivered'] == true,
  );
}

String newCourierKey([String prefix = 'cour']) {
  final rnd = Random.secure();
  final bytes = List<int>.generate(12, (_) => rnd.nextInt(256));
  return '$prefix-${base64UrlEncode(bytes).replaceAll('=', '')}';
}

Uri validateCourierServerUri(String raw) {
  final parsed = Uri.tryParse(raw.trim());
  if (parsed == null || !parsed.hasScheme || parsed.host.isEmpty) {
    throw const CourierApiException(
      code: 'INVALID_URL',
      message: 'أدخل عنوان خادم HTTPS صالحًا.',
    );
  }
  final host = parsed.host.toLowerCase();
  final isLoopback = host == '127.0.0.1' || host == 'localhost' || host == '::1';
  if (parsed.scheme == 'https') return parsed;
  if (parsed.scheme == 'http' && isLoopback) return parsed;
  throw const CourierApiException(
    code: 'INSECURE_ORIGIN',
    message: 'يُمنع الاتصال غير المشفر؛ استخدم HTTPS أو خادم التجربة المحلي فقط.',
  );
}

class CourierApi {
  CourierApi({required Uri baseUri})
      : _baseUri = validateCourierServerUri(baseUri.toString()) {
    _client.connectionTimeout = const Duration(seconds: 6);
  }

  Uri _baseUri;
  final HttpClient _client = HttpClient();

  Uri get baseUri => _baseUri;
  void updateBaseUri(Uri next) {
    _baseUri = validateCourierServerUri(next.toString());
  }

  void close() => _client.close(force: true);

  Future<CourierSession> login(String loginName, String password) async {
    final json = await _request(
      'POST',
      '/v1/auth/login',
      body: {'loginName': loginName.trim(), 'password': password},
    );
    final user = Map<String, dynamic>.from(json['user'] as Map);
    final role = (user['role'] ?? '').toString();
    if (role != 'courier') {
      final token = (json['accessToken'] ?? '').toString();
      if (token.isNotEmpty) {
        await logout(token).catchError((_) {});
      }
      throw const CourierApiException(
        status: 403,
        code: 'WRONG_ROLE',
        message: 'هذا الحساب غير مخصص لتطبيق المندوب.',
      );
    }
    return CourierSession(
      token: json['accessToken'].toString(),
      loginName: user['loginName'].toString(),
      displayName: (user['displayName'] ?? user['loginName']).toString(),
      expiresAt: DateTime.parse(json['expiresAt'].toString()),
    );
  }

  Future<void> verifyMe(String token) async {
    final json = await _request('GET', '/v1/accounts/me', token: token);
    if (json['role'] != 'courier') {
      throw const CourierApiException(
        status: 403,
        code: 'WRONG_ROLE',
        message: 'تغيّر دور الحساب؛ أعد تسجيل الدخول.',
      );
    }
  }

  Future<void> logout(String token) async {
    await _request('POST', '/v1/auth/logout', token: token, body: const {});
  }

  Future<List<CourierTask>> fetchOrders(String token) async {
    final res = await _request('GET', '/v1/courier/orders', token: token);
    return ((res['items'] as List?) ?? const [])
        .map((e) => CourierTask.fromJson(Map<String, dynamic>.from(e as Map)))
        .toList();
  }

  Future<void> recordHandoff(
    String token, {
    required String orderId,
    required String kind,
    required String proofToken,
    String? key,
  }) async {
    await _request(
      'POST',
      '/v1/courier/orders/$orderId/handoffs',
      token: token,
      idempotencyKey: key ?? newCourierKey('hnd'),
      body: {'kind': kind, 'proofToken': proofToken.trim()},
    );
  }

  Future<List<Map<String, dynamic>>> fetchMessages(String token) async {
    final res = await _request('GET', '/v1/messages', token: token);
    return ((res['items'] as List?) ?? const [])
        .map((e) => Map<String, dynamic>.from(e as Map))
        .toList();
  }

  Future<void> sendMessage(String token, String bodyText, {String? key}) async {
    await _request(
      'POST',
      '/v1/messages',
      token: token,
      idempotencyKey: key ?? newCourierKey('msg'),
      body: {'channel': 'courier', 'body': bodyText.trim()},
    );
  }

  Future<Map<String, dynamic>> _request(
    String method,
    String path, {
    String? token,
    String? idempotencyKey,
    Map<String, dynamic>? body,
  }) async {
    final target = _baseUri.resolve(path);
    late final HttpClientRequest req;
    try {
      req = await _client.openUrl(method, target).timeout(const Duration(seconds: 10));
    } on TimeoutException {
      throw const CourierApiException(
        code: 'TIMEOUT',
        message: 'انتهت مهلة الاتصال بالخادم؛ تحقق من الحالة قبل إعادة المحاولة.',
      );
    } on SocketException {
      throw const CourierApiException(
        code: 'NETWORK_ERROR',
        message: 'تعذر الوصول إلى الخادم؛ تحقق من الشبكة وعنوان الخادم.',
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
      throw const CourierApiException(
        code: 'TIMEOUT',
        message: 'انقطع الرد من الخادم قبل التأكيد.',
      );
    } on SocketException {
      throw const CourierApiException(
        code: 'NETWORK_ERROR',
        message: 'انقطع الاتصال أثناء العملية.',
      );
    }

    if (res.isRedirect) {
      await res.drain<void>().catchError((_) {});
      throw const CourierApiException(
        status: 302,
        code: 'REDIRECT_REFUSED',
        message: 'تم رفض إعادة التوجيه حفاظًا على أمان الجلسة.',
      );
    }

    final text = await utf8.decodeStream(res);
    final decoded = text.isEmpty
        ? <String, dynamic>{}
        : Map<String, dynamic>.from(jsonDecode(text) as Map);
    if (res.statusCode >= 200 && res.statusCode < 300) return decoded;
    throw CourierApiException(
      status: res.statusCode,
      code: (decoded['code'] ?? 'SERVER_ERROR').toString(),
      message: (decoded['message'] ?? 'تعذر تنفيذ العملية (${res.statusCode}).').toString(),
    );
  }
}
