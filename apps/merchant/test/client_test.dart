import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:maqtoop_merchant/src/api.dart';

void main() {
  test(
    'private image endpoint uses bearer and refuses oversized body',
    () async {
      final server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
      final api = MerchantApi(Uri.parse('http://127.0.0.1:${server.port}'));
      addTearDown(() async {
        api.close();
        await server.close(force: true);
      });
      server.listen((request) async {
        expect(request.uri.path, '/v1/merchant/catalog/media/image-id');
        expect(request.headers.value('authorization'), 'Bearer image-token');
        request.response.headers.contentType = ContentType('image', 'png');
        request.response.contentLength = 5 * 1024 * 1024 + 1;
        request.response.add(List.filled(5 * 1024 * 1024 + 1, 0));
        try {
          await request.response.close();
        } catch (_) {}
      });
      await expectLater(
        api.image('image-token', 'image-id'),
        throwsA(
          isA<ApiException>().having(
            (e) => e.code,
            'code',
            'RESPONSE_TOO_LARGE',
          ),
        ),
      );
    },
  );
  test(
    'oversized 401 still revokes authentication before reading body',
    () async {
      final server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
      final api = MerchantApi(Uri.parse('http://127.0.0.1:${server.port}'));
      addTearDown(() async {
        api.close();
        await server.close(force: true);
      });
      server.listen((request) async {
        request.response.statusCode = 401;
        request.response.contentLength = 2 * 1024 * 1024;
        request.response.add(List.filled(2 * 1024 * 1024, 32));
        try {
          await request.response.close();
        } catch (_) {}
      });
      await expectLater(
        api.me('secret'),
        throwsA(isA<ApiException>().having((e) => e.status, 'status', 401)),
      );
    },
  );
  test('refuses cleartext remote destinations before sending credentials', () {
    expect(
      () => MerchantApi(Uri.parse('http://example.com')),
      throwsArgumentError,
    );
    expect(
      () => MerchantApi(Uri.parse('https://user:pass@example.com')),
      throwsArgumentError,
    );
    expect(
      () => MerchantApi(Uri.parse('https://example.com/?token=x')),
      throwsArgumentError,
    );
    expect(
      () => MerchantApi(Uri.parse('https://example.com/#x')),
      throwsArgumentError,
    );
  });
  test(
    'native requests preserve opaque cursor and bigint IDs with bearer',
    () async {
      final server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
      final api = MerchantApi(Uri.parse('http://127.0.0.1:${server.port}'));
      addTearDown(() async {
        api.close();
        await server.close(force: true);
      });
      server.listen((request) async {
        expect(request.uri.path, '/v1/merchant/catalog/submissions');
        expect(request.uri.queryParameters, {
          'branchId': '9223372036854775807',
          'q': 'A & B',
          'cursor': 'opaque+value/=',
          'limit': '20',
        });
        expect(request.headers.value('authorization'), 'Bearer private-token');
        request.response.headers.contentType = ContentType.json;
        request.response.write(
          jsonEncode({
            'items': [],
            'hasMore': true,
            'nextCursor': 'next+cursor/=',
          }),
        );
        await request.response.close();
      });
      final page = await api.drafts(
        'private-token',
        branchId: '9223372036854775807',
        q: 'A & B',
        cursor: 'opaque+value/=',
      );
      expect(page.nextCursor, 'next+cursor/=');
    },
  );
  test('redirect is refused without leaking bearer to destination', () async {
    final server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
    final api = MerchantApi(Uri.parse('http://127.0.0.1:${server.port}'));
    addTearDown(() async {
      api.close();
      await server.close(force: true);
    });
    var destinationHit = false;
    server.listen((request) async {
      if (request.uri.path == '/stolen') destinationHit = true;
      request.response.statusCode = 302;
      request.response.headers.set('location', '/stolen');
      await request.response.close();
    });
    await expectLater(api.me('secret'), throwsA(isA<ApiException>()));
    expect(destinationHit, false);
  });
  test('server error text never reaches readable exception', () async {
    final server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
    final api = MerchantApi(Uri.parse('http://127.0.0.1:${server.port}'));
    addTearDown(() async {
      api.close();
      await server.close(force: true);
    });
    server.listen((request) async {
      request.response.statusCode = 401;
      request.response.write('{"error":"password=secret SQL internal"}');
      await request.response.close();
    });
    try {
      await api.me('secret');
      fail('must reject');
    } on ApiException catch (e) {
      expect(e.status, 401);
      expect(e.message, isNot(contains('secret')));
    }
  });
}
