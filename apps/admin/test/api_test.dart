import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:maqtoop_admin/src/api.dart';

void main() {
  late HttpServer server;
  late AdminApi api;
  setUp(() async {
    server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
    api = AdminApi(Uri.parse('http://127.0.0.1:${server.port}'));
  });
  tearDown(() async {
    api.close();
    await server.close(force: true);
  });
  test('revision detail unwraps nested revision DTO', () async {
    server.listen((r) {
      expect(r.uri.path, '/v1/admin/catalog/submissions/d1/revisions/2');
      expect(r.headers.value('Authorization'), 'Bearer token');
      r.response.headers.contentType = ContentType.json;
      r.response.write(
        jsonEncode({
          'submissionId': 'd1',
          'branchId': '1',
          'version': 3,
          'currentRevision': 2,
          'state': 'pending_review',
          'publicationEnabled': false,
          'revision': {
            'revision': 2,
            'createdAt': '2026-11-29T00:00:00.000000Z',
            'review': null,
            'content': {'model': 'Phone', 'mediaAssetIds': []},
          },
        }),
      );
      r.response.close();
    });
    final result = await api.revision('token', 'd1', 2);
    expect(result.revision, 2);
    expect(result.content!['model'], 'Phone');
  });
  test(
    'admin draft filters and opaque cursor sent without identity claims',
    () async {
      server.listen((r) {
        expect(r.uri.queryParameters, {
          'limit': '20',
          'q': '%_',
          'merchantId': '9007199254740993',
          'branchId': '2',
          'state': 'all',
          'cursor': 'opaque/+=',
        });
        r.response.headers.contentType = ContentType.json;
        r.response.write(
          '{"items":[],"hasMore":false,"nextCursor":null,"publicationEnabled":false}',
        );
        r.response.close();
      });
      final result = await api.drafts(
        'token',
        q: '%_',
        merchantId: '9007199254740993',
        branchId: '2',
        state: 'all',
        cursor: 'opaque/+=',
      );
      expect(result.items, isEmpty);
    },
  );
  test(
    'decision sends expected revision/version and idempotency header exactly',
    () async {
      server.listen((r) async {
        expect(r.method, 'POST');
        expect(r.uri.path, '/v1/admin/catalog/submissions/d1/decision');
        expect(r.headers.value('Idempotency-Key'), 'stable-key');
        expect(jsonDecode(await utf8.decoder.bind(r).join()), {
          'decision': 'reject',
          'reason': 'missing photo',
          'expectedVersion': 7,
          'expectedRevision': 3,
        });
        r.response.headers.contentType = ContentType.json;
        r.response.write(
          '{"id":"d1","branchId":"1","state":"rejected","version":8,"revision":3,"content":{},"reviews":[]}',
        );
        await r.response.close();
      });
      final result = await api.decide(
        'token',
        'd1',
        const DecisionIntent(
          decision: 'reject',
          reason: 'missing photo',
          version: 7,
          revision: 3,
          key: 'stable-key',
        ),
      );
      expect(result.state, 'rejected');
      expect(result.version, 8);
    },
  );
  test('redirect never forwards bearer authorization', () async {
    var reached = false;
    server.listen((r) {
      if (r.uri.path == '/private') {
        reached = true;
        r.response.close();
        return;
      }
      r.response.statusCode = 302;
      r.response.headers.set('location', '/private');
      r.response.close();
    });
    await expectLater(api.image('token', 'm1'), throwsA(isA<ApiException>()));
    expect(reached, isFalse);
  });
  test('private image rejects oversized declared response', () async {
    server.listen((r) {
      r.response.headers.contentType = ContentType('image', 'png');
      r.response.contentLength = 6 * 1024 * 1024;
      r.response.add(Uint8List(6 * 1024 * 1024));
      r.response.close().catchError((Object _) {});
    });
    await expectLater(
      api.image('token', 'm1'),
      throwsA(
        isA<ApiException>().having((e) => e.code, 'code', 'RESPONSE_TOO_LARGE'),
      ),
    );
  });
}
