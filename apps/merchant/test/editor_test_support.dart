import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:maqtoop_merchant/src/api.dart';

/// Only used by opt-in live tests against the isolated synthetic fixture.
class EditorFixture {
  EditorFixture(this.runtime);
  final Map<String, dynamic> runtime;
  final HttpClient client = HttpClient();
  MerchantApi get api => MerchantApi(Uri.parse(runtime['apiUrl'] as String));
  Future<Map<String, dynamic>> control(
    String path, {
    String method = 'POST',
  }) async {
    final request = await client.openUrl(
      method,
      Uri.parse('${runtime['controlUrl']}$path'),
    );
    request.followRedirects = false;
    request.headers.set(
      HttpHeaders.authorizationHeader,
      'Bearer ${runtime['controlToken']}',
    );
    final response = await request.close().timeout(const Duration(seconds: 15));
    expect(response.statusCode, 200, reason: 'Private fixture control');
    return Map<String, dynamic>.from(
      jsonDecode(await utf8.decoder.bind(response).join()) as Map,
    );
  }

  Future<Session> login(MerchantApi api, [String label = 'merchant']) {
    final account = runtime[label] as Map;
    return api.login(
      account['loginName'] as String,
      account['password'] as String,
    );
  }

  Future<Map<String, dynamic>> counts() => control('/counts', method: 'GET');
  Future<void> waitForBlockedRequest() async {
    final end = DateTime.now().add(const Duration(seconds: 8));
    while (DateTime.now().isBefore(end)) {
      if ((await control('/waiting', method: 'GET'))['waiting'] as int > 0) {
        return;
      }
      await Future<void>.delayed(const Duration(milliseconds: 25));
    }
    fail(
      'PostgreSQL never observed the HTTP mutation waiting on the fixture lock',
    );
  }

  void close() => client.close(force: true);
}

/// Drops exactly one mutation before forwarding, or after the real upstream
/// response has been fully received (therefore after its DB commit). Never logs
/// headers, credentials, content, filenames or token values.
class ResponseLossProxy {
  ResponseLossProxy._(this.server, this.upstream) {
    server.listen(_handle);
  }
  final HttpServer server;
  final Uri upstream;
  final HttpClient client = HttpClient();
  String? drop;
  int forwardedMutations = 0, completedMutations = 0;
  final List<String?> mutationKeys = [];
  Uri get uri => Uri.parse('http://127.0.0.1:${server.port}');
  static Future<ResponseLossProxy> start(Uri upstream) async =>
      ResponseLossProxy._(
        await HttpServer.bind(InternetAddress.loopbackIPv4, 0),
        upstream,
      );
  Future<void> _handle(HttpRequest incoming) async {
    try {
      final bytes = await incoming.fold<List<int>>(
        [],
        (all, chunk) => all..addAll(chunk),
      );
      final mutation =
          ['POST', 'PATCH'].contains(incoming.method) &&
          incoming.uri.path.contains('/catalog/');
      final mode = mutation ? drop : null;
      if (mutation) {
        mutationKeys.add(incoming.headers.value('idempotency-key'));
        drop = null;
      }
      if (mode == 'before') {
        (await incoming.response.detachSocket(writeHeaders: false)).destroy();
        return;
      }
      final outgoing = await client.openUrl(
        incoming.method,
        upstream.resolveUri(incoming.uri),
      );
      outgoing.followRedirects = false;
      incoming.headers.forEach((name, values) {
        if (![
          'host',
          'content-length',
          'connection',
          'transfer-encoding',
        ].contains(name)) {
          outgoing.headers.set(name, values);
        }
      });
      outgoing.add(bytes);
      if (mutation) forwardedMutations++;
      final response = await outgoing.close();
      final responseBytes = await response.fold<List<int>>(
        [],
        (all, chunk) => all..addAll(chunk),
      );
      if (mutation && response.statusCode >= 200 && response.statusCode < 300) {
        completedMutations++;
      }
      if (mode == 'after') {
        (await incoming.response.detachSocket(writeHeaders: false)).destroy();
        return;
      }
      incoming.response.statusCode = response.statusCode;
      response.headers.forEach((name, values) {
        if (![
          'content-length',
          'connection',
          'transfer-encoding',
        ].contains(name)) {
          incoming.response.headers.set(name, values);
        }
      });
      incoming.response.add(responseBytes);
      await incoming.response.close();
    } catch (_) {
      try {
        (await incoming.response.detachSocket(writeHeaders: false)).destroy();
      } catch (_) {
        /* Client already disconnected. */
      }
    }
  }

  Future<void> close() async {
    client.close(force: true);
    await server.close(force: true);
  }
}

Map<String, dynamic> syntheticContent(String branchId) => {
  'branchId': branchId,
  'category': 'phone',
  'condition': 'new',
  'brand': 'Synthetic',
  'model': 'Editor test',
  'storageGb': 128,
  'ramGb': 8,
  'color': 'black',
  'suggestedTitle': 'Synthetic editor handset',
  'description': 'Invented isolated test content',
  'supplyAmount': '54000.25',
  'currency': 'YER',
  'initialQuantity': 1,
  'proposedWarranty': '',
  'mediaAssetIds': <String>[],
};

void expectDelta(
  Map<String, dynamic> before,
  Map<String, dynamic> after, {
  int submissions = 0,
  int revisions = 0,
  int media = 0,
  int audits = 0,
}) {
  for (final entry in {
    'submission': submissions,
    'submission_revision': revisions,
    'media_asset': media,
    'audit_event': audits,
  }.entries) {
    expect(
      after[entry.key],
      (before[entry.key] as int) + entry.value,
      reason: entry.key,
    );
  }
  expect(after['stockMoneyUnchanged'], true);
}
