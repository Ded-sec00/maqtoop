import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:maqtoop_merchant/src/api.dart';

void main() {
  test('draft writes keep expected version and idempotency headers on exact routes',() async {
    final server=await HttpServer.bind(InternetAddress.loopbackIPv4,0);addTearDown(()=>server.close(force:true));
    final api=MerchantApi(Uri.parse('http://127.0.0.1:${server.port}'));addTearDown(api.close);
    final seen=<Map<String,dynamic>>[];
    server.listen((r) async {
      seen.add({'method':r.method,'path':r.uri.path,'key':r.headers.value('idempotency-key'),'body':jsonDecode(await utf8.decoder.bind(r).join())});
      r.response.headers.contentType=ContentType.json;r.response.write(jsonEncode({'id':'id','branchId':'1','state':'draft','version':3,'revision':2,'content':{'brand':'Example'}}));await r.response.close();
    });
    await api.createDraft('t',{'branchId':'1','brand':'Example'},key:'create');
    await api.updateDraft('t','id',{'branchId':'1','brand':'Changed'},expectedVersion:2,key:'edit');
    await api.submitDraft('t','id',expectedVersion:3,key:'submit');await api.withdrawDraft('t','id',expectedVersion:4,key:'withdraw');
    expect(seen.map((x)=>x['method']),['POST','PATCH','POST','POST']);
    expect(seen.map((x)=>x['key']),['create','edit','submit','withdraw']);
    expect(seen[1]['body'],{'branchId':'1','brand':'Changed','expectedVersion':2});expect(seen[2]['body'],{'expectedVersion':3});expect(seen[3]['path'],'/v1/merchant/catalog/submissions/id/withdraw');
  });
  test('upload sends exact private bytes and required scope headers', () async {
    final server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
    addTearDown(() => server.close(force: true));
    final api = MerchantApi(Uri.parse('http://127.0.0.1:${server.port}'));
    addTearDown(api.close);
    final handling = server.first.then((r) async {
      expect(r.method, 'POST');
      expect(r.uri.path, '/v1/merchant/catalog/media');
      expect(r.headers.value('idempotency-key'), 'same');
      expect(r.headers.value('x-catalog-branch-id'), '1');
      expect(r.headers.value('authorization'), 'Bearer token');
      expect(r.headers.contentType?.mimeType, 'image/png');
      expect(await r.fold<List<int>>([], (a, b) => a..addAll(b)), [1, 2, 3]);
      r.response.write(jsonEncode({'assetId': 'asset', 'state': 'private'}));
      await r.response.close();
    });
    expect(
      await api.uploadImage(
        'token',
        '1',
        Uint8List.fromList([1, 2, 3]),
        contentType: 'image/png',
        key: 'same',
      ),
      'asset',
    );
    await handling;
  });
  test(
    '409 decodes known conflict code without exposing server message',
    () async {
      final server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
      addTearDown(() => server.close(force: true));
      final api = MerchantApi(Uri.parse('http://127.0.0.1:${server.port}'));
      addTearDown(api.close);
      server.listen((r) {
        r.response.statusCode = 409;
        r.response.write(
          jsonEncode({
            'code': 'CATALOG_VERSION_CONFLICT',
            'message': 'SQL secret',
          }),
        );
        r.response.close();
      });
      await expectLater(
        api.submitDraft('token', 'id', expectedVersion: 2, key: 'key'),
        throwsA(
          isA<ApiException>()
              .having((e) => e.code, 'code', 'CATALOG_VERSION_CONFLICT')
              .having((e) => e.message, 'safe', isNot(contains('SQL'))),
        ),
      );
    },
  );
}
