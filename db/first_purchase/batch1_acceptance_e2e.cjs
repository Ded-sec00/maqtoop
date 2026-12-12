// Full Batch 1 two-device acceptance E2E (Admin Win -> Merchant Win -> Merchant Android -> Admin Win
// -> API + DB restart persistence -> Unauthorized 403 -> Optimistic Lock 409 -> Idempotency -> Readiness 503).
const assert = require('node:assert/strict');
const { mkdtemp, rm } = require('node:fs/promises');
const net = require('node:net');
const os = require('node:os');
const path = require('node:path');
const { createRequire } = require('node:module');
const { randomBytes, randomUUID, createHash } = require('node:crypto');
const { pathToFileURL } = require('node:url');
const EmbeddedPostgres = require('embedded-postgres').default;
const { Client } = require('pg');
const root = path.resolve(__dirname, '../..');
const sharp = createRequire(path.join(root, 'backend/package.json'))('sharp');
const secret = () => randomBytes(24).toString('base64url');
const sha256 = b => createHash('sha256').update(b).digest('hex');

async function freePort() {
  const s = net.createServer();
  await new Promise((r, j) => { s.once('error', j); s.listen(0, '127.0.0.1', r); });
  const p = s.address().port;
  await new Promise(r => s.close(r));
  return p;
}

async function req(baseUrl, method, route, token, body, key) {
  const res = await fetch(`${baseUrl}${route}`, {
    method,
    headers: {
      ...(token ? { authorization: `Bearer ${token}` } : {}),
      ...(body !== undefined ? { 'content-type': 'application/json' } : {}),
      ...(key ? { 'idempotency-key': key } : {}),
    },
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });
  const text = await res.text();
  return { status: res.status, data: text ? JSON.parse(text) : null };
}

async function main() {
  const { runMigrations } = await import(pathToFileURL(path.join(root, 'backend/migrate.mjs')));
  const { provisionRoles } = await import(pathToFileURL(path.join(root, 'backend/role-provision.mjs')));
  const { createApi } = await import(pathToFileURL(path.join(root, 'backend/server.mjs')));
  const { hashPassword } = await import(pathToFileURL(path.join(root, 'backend/auth.mjs')));

  const dir = await mkdtemp(path.join(os.tmpdir(), 'maqtoop-batch1-e2e-'));
  const port = await freePort();
  const ownerPassword = secret();
  const dbName = 'maqtoop_batch1';
  const pgCfg = {
    databaseDir: path.join(dir, 'data'),
    port,
    user: 'maq_owner',
    password: ownerPassword,
    initdbFlags: ['--encoding=UTF8', '--locale=C'],
    postgresFlags: ['-c', 'listen_addresses=127.0.0.1'],
    autoRehydrateSymlinks: true,
  };
  let pg = new EmbeddedPostgres(pgCfg);
  let api;
  const rolePasswords = {
    mq_gateway: secret(), mq_demo_admin: secret(), mq_demo_merchant: secret(),
    mq_demo_customer: secret(), mq_demo_courier: secret(), mq_service: secret(),
  };
  const apiConfig = () => ({
    database: { host: '127.0.0.1', port, database: dbName },
    gateway: { user: 'mq_gateway', password: rolePasswords.mq_gateway },
    actors: Object.fromEntries(['mq_demo_admin', 'mq_demo_merchant', 'mq_demo_customer', 'mq_demo_courier', 'mq_service']
      .map(u => [u, { user: u, password: rolePasswords[u] }])),
    serviceLogin: 'mq_service',
    serviceToken: 'svc-' + secret(),
    provider: { baseUrl: 'http://127.0.0.1:1', webhookSecret: secret() },
    catalog: { enabled: true },
    workerIntervalMs: 0,
  });

  try {
    await pg.initialise();
    await pg.start();
    await pg.createDatabase(dbName);

    const db = new Client({ host: '127.0.0.1', port, database: dbName, user: 'maq_owner', password: ownerPassword });
    db.on('error', () => {});
    await db.connect();
    await runMigrations(db, { root });
    await provisionRoles(db, dbName, rolePasswords);

    const adminPass = 'AdminDemo#2026!';
    await db.query(`insert into purchase_api.principal(login, actor, active, pool_login, display_name)
      values ('admin_demo_owner', 'admin', true, 'mq_demo_admin', 'مدير مقطوب')`);
    await db.query(`insert into purchase_api.account(login_name, principal_login, password_hash)
      values ('admin.demo', 'admin_demo_owner', $1)`, [await hashPassword(adminPass)]);
    await db.end();

    api = createApi(apiConfig());
    const addr1 = await api.listen({ host: '127.0.0.1', port: 0 });
    const base1 = `http://127.0.0.1:${addr1.port}`;

    // Step 1: Admin creates Merchant, Branch, Identity + Account, Branch Grant, and Delivery Policy
    const admLog = await req(base1, 'POST', '/v1/auth/login', null, { loginName: 'admin.demo', password: adminPass });
    assert.equal(admLog.status, 200);
    const admTok = admLog.data.accessToken;

    const mRes = await req(base1, 'POST', '/v1/admin/merchants', admTok, { name: 'متجر الريادة' }, 'b1-m1');
    const bRes = await req(base1, 'POST', `/v1/admin/merchants/${mRes.data.merchantId}/branches`, admTok, { name: 'فرع التحرير', isRestaurant: false }, 'b1-b1');
    const idRes = await req(base1, 'POST', '/v1/admin/identities', admTok, { actor: 'merchant', displayName: 'سالم التاجر', merchantId: mRes.data.merchantId }, 'b1-id1');
    const accRes = await req(base1, 'POST', '/v1/accounts', admTok, { identityId: idRes.data.identityId, loginName: 'merchant.riyada', password: 'MerchantDemo#2026!' });
    await req(base1, 'POST', `/v1/admin/accounts/${accRes.data.id}/branches/${bRes.data.branchId}/grant`, admTok, { expectedVersion: 0, reason: 'صلاحية فرع التحرير' }, 'b1-gr1');
    const polRes = await req(base1, 'POST', `/v1/admin/branches/${bRes.data.branchId}/delivery-policy`, admTok, {
      expectedVersion: 1, deliveryMode: 'maqtoop', codEnabled: true, codMaxRoadKm: '5.00', operationsApproved: false, approvalNote: 'سياسة افتراضية',
    }, 'b1-pol1');
    assert.equal(polRes.status, 200);

    // Negative: customer identity & other merchant isolation
    const custId = await req(base1, 'POST', '/v1/admin/identities', admTok, { actor: 'customer', displayName: 'عميل عزل' }, 'b1-cid1');
    const custAcc = await req(base1, 'POST', '/v1/accounts', admTok, { identityId: custId.data.identityId, loginName: 'cust.iso', password: 'CustomerIso#2026!' });
    assert.equal(custAcc.status, 201);
    const custTok = (await req(base1, 'POST', '/v1/auth/login', null, { loginName: 'cust.iso', password: 'CustomerIso#2026!' })).data.accessToken;

    // Step 2 (Device 1: Merchant Windows): upload real PNG + create draft with warrantyOptions
    const winMerTok = (await req(base1, 'POST', '/v1/auth/login', null, { loginName: 'merchant.riyada', password: 'MerchantDemo#2026!' })).data.accessToken;
    const pngBytes = await sharp({ create: { width: 48, height: 48, channels: 3, background: { r: 230, g: 0, b: 34 } } }).png().toBuffer();
    const imgHash = sha256(pngBytes);
    const upRes = await fetch(`${base1}/v1/merchant/catalog/media`, {
      method: 'POST',
      headers: {
        authorization: `Bearer ${winMerTok}`,
        'content-type': 'image/png',
        'x-catalog-branch-id': bRes.data.branchId,
        'idempotency-key': 'b1-img-1',
      },
      body: pngBytes,
    });
    assert.equal(upRes.status, 201);
    const assetId = (await upRes.json()).assetId;

    const draftRes = await req(base1, 'POST', '/v1/merchant/catalog/submissions', winMerTok, {
      branchId: bRes.data.branchId, category: 'phone', condition: 'new',
      brand: 'Apple', model: 'iPhone 15', storageGb: 256, ramGb: 6, color: 'أسود',
      suggestedTitle: 'آيفون 15', description: 'جهاز جديد بضمان المورد',
      supplyAmount: '215000', currency: 'YER', initialQuantity: 2,
      proposedWarranty: 'ضمان ستة أشهر',
      warrantyOptions: [{
        duration: 6, unit: 'month', coverage: 'عيوب المصنع', exclusions: 'الكسر والسوائل',
        guarantorKind: 'supplier', guarantorName: 'متجر الريادة',
        claimProcedure: 'تقديم عبر تطبيق مقطوب', startTerms: 'من تاريخ التسليم', replacementTerms: 'يكمل المدة',
      }],
      mediaAssetIds: [assetId],
    }, 'b1-win-draft');
    assert.equal(draftRes.status, 201);
    const draftId = draftRes.data.id;

    // Step 3 (Device 2: Merchant Android): separate login session opens exact draft, updates, submits
    const andMerTok = (await req(base1, 'POST', '/v1/auth/login', null, { loginName: 'merchant.riyada', password: 'MerchantDemo#2026!' })).data.accessToken;
    const androidGet = await req(base1, 'GET', `/v1/merchant/catalog/submissions/${draftId}`, andMerTok);
    assert.equal(androidGet.status, 200);
    assert.equal(androidGet.data.content.warrantyOptions.length, 1);

    const longArabicDescription = 'الوصف والتغطية باللغة العربية. '.repeat(125).trim();
    assert.ok(longArabicDescription.length > 3500 && longArabicDescription.length <= 4000);
    const androidPatch = await req(base1, 'PATCH', `/v1/merchant/catalog/submissions/${draftId}`, andMerTok, {
      ...androidGet.data.content,
      model: 'iPhone 15 Pro',
      description: longArabicDescription,
      expectedVersion: androidGet.data.version,
    }, 'b1-and-patch');
    assert.equal(androidPatch.status, 200);

    // Conflict check (stale Windows version 1 fails with 409)
    const staleWin = await req(base1, 'PATCH', `/v1/merchant/catalog/submissions/${draftId}`, winMerTok, {
      ...draftRes.data.content, model: 'Stale Win', expectedVersion: 1,
    }, 'b1-win-stale');
    assert.equal(staleWin.status, 409);

    const androidSub = await req(base1, 'POST', `/v1/merchant/catalog/submissions/${draftId}/submit`, andMerTok, {
      expectedVersion: androidPatch.data.version,
    }, 'b1-and-sub');
    assert.equal(androidSub.status, 200);
    assert.equal(androidSub.data.state, 'pending_review');

    // Step 4: Unauthorized customer cannot access draft or admin review
    assert.equal((await req(base1, 'GET', `/v1/admin/catalog/submissions/${draftId}`, custTok)).status, 403);
    assert.equal((await req(base1, 'GET', `/v1/merchant/catalog/submissions/${draftId}`, custTok)).status, 403);

    // Step 5 (Admin Windows): review, approve warranty (with idempotent replay), link SKU + Offer + commit warranty
    const admRead = await req(base1, 'GET', `/v1/admin/catalog/submissions/${draftId}`, admTok);
    assert.equal(admRead.status, 200);
    assert.equal(admRead.data.content.warrantyOptions[0].guarantorName, 'متجر الريادة');

    const wKey = 'b1-war-' + randomUUID();
    const wApprove = await req(base1, 'POST', `/v1/admin/catalog/submissions/${draftId}/warranty-approvals`, admTok, {
      expectedVersion: admRead.data.version, expectedRevision: admRead.data.revision,
      optionIndex: 0, saleAmount: '229000.50', agreementRef: 'AGR-RIYADA-06M',
    }, wKey);
    assert.equal(wApprove.status, 200);
    const wReplay = await req(base1, 'POST', `/v1/admin/catalog/submissions/${draftId}/warranty-approvals`, admTok, {
      expectedVersion: admRead.data.version, expectedRevision: admRead.data.revision,
      optionIndex: 0, saleAmount: '229000.50', agreementRef: 'AGR-RIYADA-06M',
    }, wKey);
    assert.equal(wReplay.data.version, wApprove.data.version);

    const skuRes = await req(base1, 'POST', '/v1/admin/catalog/skus', admTok, { name: 'آيفون 15 برو 256GB' }, 'b1-sku');
    const offRes = await req(base1, 'POST', '/v1/admin/catalog/offers', admTok, {
      branchId: bRes.data.branchId, skuId: skuRes.data.skuId, onHand: 2, supplyAmount: '215000', commissionRate: '0.075',
    }, 'b1-off');
    const lnkRes = await req(base1, 'POST', `/v1/admin/catalog/submissions/${draftId}/product-link`, admTok, {
      expectedVersion: wApprove.data.version, expectedRevision: wApprove.data.revision, skuId: skuRes.data.skuId,
    }, 'b1-lnk');
    const comRes = await req(base1, 'POST', `/v1/admin/catalog/submissions/${draftId}/warranty-commitments`, admTok, {
      expectedVersion: lnkRes.data.version, expectedRevision: lnkRes.data.revision,
      optionIndex: 0, offerId: offRes.data.offerId, merchantId: mRes.data.merchantId, agreementRef: 'AGR-RIYADA-06M',
    }, 'b1-com');
    assert.equal(comRes.status, 200);
    assert.equal(comRes.data.warrantyCommitments.length, 1);

    // Step 6: RESTART BOTH API AND POSTGRESQL ON SAME DATA DIR -> verify full persistence!
    await api.close();
    api = null;
    await pg.stop();

    pg = new EmbeddedPostgres(pgCfg);
    await pg.start();
    api = createApi(apiConfig());
    const addr2 = await api.listen({ host: '127.0.0.1', port: 0 });
    const base2 = `http://127.0.0.1:${addr2.port}`;

    const admTok2 = (await req(base2, 'POST', '/v1/auth/login', null, { loginName: 'admin.demo', password: adminPass })).data.accessToken;
    const persisted = await req(base2, 'GET', `/v1/admin/catalog/submissions/${draftId}`, admTok2);
    assert.equal(persisted.status, 200);
    assert.equal(persisted.data.content.model, 'iPhone 15 Pro');
    assert.equal(persisted.data.content.description, longArabicDescription);
    assert.equal(persisted.data.warrantyApprovals[0].saleAmount, '229000.50');
    assert.equal(persisted.data.warrantyCommitments[0].agreementRef, 'AGR-RIYADA-06M');

    const imgResp2 = await fetch(`${base2}/v1/admin/catalog/media/${assetId}`, { headers: { authorization: `Bearer ${admTok2}` } });
    assert.equal(imgResp2.status, 200);
    const imgBuf2 = Buffer.from(await imgResp2.arrayBuffer());
    assert.equal(sha256(imgBuf2), imgHash);

    // Readiness fails 503 if DB stops while HTTP API stays up
    await pg.stop();
    const rdyDown = await fetch(`${base2}/readyz`);
    assert.equal(rdyDown.status, 503);

    console.log(JSON.stringify({
      passed: true,
      scenario: 'batch1-two-device-warranty-commitment-restart',
      draftId,
      assetId,
      persistedVersion: persisted.data.version,
      approvalAmount: persisted.data.warrantyApprovals[0].saleAmount,
      commitmentAgreementRef: persisted.data.warrantyCommitments[0].agreementRef,
    }, null, 2));
  } finally {
    await api?.close().catch(() => {});
    await pg?.stop().catch(() => {});
    await rm(dir, { recursive: true, force: true }).catch(() => {});
  }
}

main().catch(err => { console.error(err); process.exit(1); });
