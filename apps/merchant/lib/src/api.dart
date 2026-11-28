import 'dart:typed_data';
import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'models.dart';
export 'models.dart';

class ApiException implements Exception {
  const ApiException({this.status, required this.code, required this.message});
  final int? status;
  final String code, message;
  @override
  String toString() => message;
}

class MerchantApi {
  MerchantApi(this.baseUri) {
    final loopback = const [
      'localhost',
      '127.0.0.1',
      '::1',
      '[::1]',
    ].contains(baseUri.host);
    if (!baseUri.hasAuthority ||
        baseUri.host.isEmpty ||
        baseUri.userInfo.isNotEmpty ||
        baseUri.hasQuery ||
        baseUri.hasFragment ||
        (baseUri.scheme != 'https' &&
            !(baseUri.scheme == 'http' && loopback))) {
      throw ArgumentError('استخدم عنوان HTTPS صالحًا أو خادمًا محليًا.');
    }
    _client.connectionTimeout = const Duration(seconds: 15);
  }
  final Uri baseUri;
  final HttpClient _client = HttpClient();
  static const _timeout = Duration(seconds: 20);
  Future<Uint8List> _request(
    String method,
    List<String> path, {
    String? token,
    Map<String, String>? query,
    Map<String, dynamic>? body,
    bool picture = false,
  }) async {
    HttpClientRequest? request;
    try {
      final uri = baseUri.replace(
        pathSegments: [
          ...baseUri.pathSegments.where((s) => s.isNotEmpty),
          ...path,
        ],
        queryParameters: query,
      );
      request = await _client.openUrl(method, uri).timeout(_timeout);
      request.followRedirects = false;
      request.headers.set(
        HttpHeaders.acceptHeader,
        picture ? 'image/png,image/jpeg' : 'application/json',
      );
      if (token != null) {
        request.headers.set(HttpHeaders.authorizationHeader, 'Bearer $token');
      }
      if (body != null) {
        request.headers.contentType = ContentType.json;
        request.add(utf8.encode(jsonEncode(body)));
      }
      return await (() async {
        final response = await request!.close();
        if (response.statusCode < 200 || response.statusCode >= 300) {
          final status = response.statusCode;
          throw ApiException(
            status: status,
            code: status == 401
                ? 'INVALID_SESSION'
                : status == 403
                ? 'ACCESS_DENIED'
                : 'HTTP_ERROR',
            message: switch (status) {
              401 => 'بيانات الدخول غير صحيحة أو انتهت الجلسة.',
              403 => 'لا تملك صلاحية الوصول. حدّث قائمة الفروع.',
              404 => 'لم يعد العنصر متاحًا.',
              429 => 'محاولات كثيرة. انتظر قليلًا ثم أعد المحاولة.',
              _ => 'تعذر إتمام الطلب. حاول مرة أخرى.',
            },
          );
        }
        final limit = picture && response.statusCode == 200
            ? 5 * 1024 * 1024
            : 1024 * 1024;
        if (response.contentLength > limit) {
          throw const ApiException(
            code: 'RESPONSE_TOO_LARGE',
            message: 'حجم الاستجابة أكبر من المسموح.',
          );
        }
        final bytes = BytesBuilder(copy: false);
        await for (final chunk in response) {
          if (bytes.length + chunk.length > limit) {
            throw const ApiException(
              code: 'RESPONSE_TOO_LARGE',
              message: 'حجم الاستجابة أكبر من المسموح.',
            );
          }
          bytes.add(chunk);
        }
        if (picture &&
            !const [
              'image/png',
              'image/jpeg',
            ].contains(response.headers.contentType?.mimeType)) {
          throw const ApiException(
            code: 'INVALID_IMAGE',
            message: 'صيغة الصورة غير مدعومة.',
          );
        }
        return bytes.takeBytes();
      })().timeout(_timeout);
    } on ApiException {
      request?.abort();
      rethrow;
    } on TimeoutException {
      request?.abort();
      throw const ApiException(
        code: 'TIMEOUT',
        message: 'انتهت مهلة الاتصال. حاول مرة أخرى.',
      );
    } catch (_) {
      request?.abort();
      throw const ApiException(
        code: 'CONNECTION_FAILED',
        message: 'تعذر الاتصال بالخادم. تحقق من العنوان والاتصال.',
      );
    }
  }

  Future<Map<String, dynamic>> _json(
    String method,
    List<String> path, {
    String? token,
    Map<String, String>? query,
    Map<String, dynamic>? body,
  }) async {
    final bytes = await _request(
      method,
      path,
      token: token,
      query: query,
      body: body,
    );
    try {
      return Map<String, dynamic>.from(jsonDecode(utf8.decode(bytes)) as Map);
    } catch (_) {
      throw const ApiException(
        code: 'INVALID_RESPONSE',
        message: 'استجابة الخادم غير صالحة.',
      );
    }
  }

  Future<T> _decode<T>(
    Future<Map<String, dynamic>> response,
    T Function(Map<String, dynamic>) parse,
  ) async {
    final data = await response;
    try {
      return parse(data);
    } catch (_) {
      throw const ApiException(
        code: 'INVALID_RESPONSE',
        message: 'استجابة الخادم غير صالحة.',
      );
    }
  }

  @override
  String toString() => 'MerchantApi';
  Future<Session> login(String loginName, String password) => _decode(
    _json(
      'POST',
      ['v1', 'auth', 'login'],
      body: {'loginName': loginName, 'password': password},
    ),
    (data) {
      final user = data['user'] as Map;
      return Session(
        token: data['accessToken'] as String,
        expiresAt: DateTime.parse(data['expiresAt'] as String),
        loginName: user['loginName'] as String,
        role: user['role'] as String,
        accountId: user['accountId'] as String,
      );
    },
  );
  Future<Map<String, dynamic>> me(String token) =>
      _json('GET', ['v1', 'auth', 'me'], token: token);
  Future<void> logout(String token) async {
    await _json('POST', ['v1', 'auth', 'logout'], token: token, body: {});
  }

  Future<PageData<BranchOption>> branches(
    String token, {
    String q = '',
    String? cursor,
  }) => _decode(
    _json(
      'GET',
      ['v1', 'merchant', 'catalog', 'branches'],
      token: token,
      query: {'limit': '20', if (q.isNotEmpty) 'q': q, 'cursor': ?cursor},
    ),
    (data) => _page(
      data,
      (item) => BranchOption(
        id: item['branchId'] as String,
        label: item['displayName'] as String,
      ),
    ),
  );
  Future<PageData<DraftItem>> drafts(
    String token, {
    required String branchId,
    String q = '',
    String? state,
    String? cursor,
  }) => _decode(
    _json(
      'GET',
      ['v1', 'merchant', 'catalog', 'submissions'],
      token: token,
      query: {
        'branchId': branchId,
        'limit': '20',
        if (q.isNotEmpty) 'q': q,
        'state': ?state,
        'cursor': ?cursor,
      },
    ),
    (data) => _page(data, _draft),
  );
  Future<DraftItem> detail(String token, String id) => _decode(
    _json('GET', [
      'v1',
      'merchant',
      'catalog',
      'submissions',
      id,
    ], token: token),
    _draft,
  );
  Future<Uint8List> image(String token, String assetId) => _request(
    'GET',
    ['v1', 'merchant', 'catalog', 'media', assetId],
    token: token,
    picture: true,
  );
  PageData<T> _page<T>(
    Map<String, dynamic> data,
    T Function(Map<String, dynamic>) parse,
  ) => PageData(
    items: (data['items'] as List)
        .map((item) => parse(Map<String, dynamic>.from(item as Map)))
        .toList(),
    nextCursor: data['nextCursor'] as String?,
    hasMore: data['hasMore'] as bool,
  );
  DraftItem _draft(Map<String, dynamic> d) => DraftItem(
    id: d['id'] as String,
    branchId: d['branchId'] as String,
    state: d['state'] as String,
    version: d['version'] as int,
    revision: d['revision'] as int,
    content: Map<String, dynamic>.from(d['content'] as Map),
    reviews: ((d['reviews'] ?? []) as List)
        .map((x) => Map<String, dynamic>.from(x as Map))
        .toList(),
    createdAt: d['createdAt'] == null
        ? null
        : DateTime.parse(d['createdAt'] as String),
  );
  void close() {
    _client.close(force: true);
  }
}
