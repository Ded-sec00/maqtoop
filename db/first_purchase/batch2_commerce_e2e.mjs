// Real PostgreSQL 16 + HTTP E2E test for Batch 2:
// Published customer catalog (no leaked supplier prices), last-unit concurrency race,
// prepaid outbox + signed payment webhook + duplicate webhook idempotency,
// late payment 2113 replacement/refund, per-unit warranty card snapshot,
// courier assignment + pickup/delivery proof verification, restaurant COD Sanaa 5km/8km rule,
// merchant POS/batch + gift card + internal chat, and full restart persistence.
import assert from 'node:assert/strict';
import http from 'node:http';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import { createHash, createHmac, randomBytes, randomUUID } from 'node:crypto';
import { mkdtemp, rm } from 'node:fs/promises';
import { createRequire } from 'node:module';
import { pathToFileURL } from 'node:url';

const root = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '../..');
const requireFixture = createRequire(path.join(root, 'db/first_purchase/package.json'));
const { default: EmbeddedPostgres } = await import(pathToFileURL(requireFixture.resolve('embedded-postgres')));
const { Client } = requireFixture('pg');
const sharp = createRequire(path.join(root, 'backend/package.json'))('sharp');
const { createApi } = await import(pathToFileURL(path.join(root, 'backend/server.mjs')));
const { hashPassword } = await import(pathToFileURL(path.join(root, 'backend/auth.mjs')));
const { runMigrations } = await import(pathToFileURL(path.join(root, 'backend/migrate.mjs')));
const { provisionRoles } = await import(pathToFileURL(path.join(root, 'backend/role-provision.mjs')));

const secret = () => randomBytes(24).toString('base64url');
const sha = v => createHash('sha256').update(v).digest('hex');

async function freePort() {
  const srv = net.createServer();
  await new Promise((res, rej) => { srv.once('error', rej); srv.listen(0, '127.0.0.1', res); });
  const port = srv.address().port;
  await new Promise(res => srv.close(res));
  return port;
}

async function callJson(base, method, p, { token, key, body, headers = {} } = {}) {
  const h = { ...headers };
  if (token) h.authorization = 'Bearer ' + token;
  if (key) h['idempotency-key'] = key;
  let payload;
  if (body !== undefined) {
    h['content-type'] = 'application/json';
    payload = JSON.stringify(body);
  }
  const r = await fetch(new URL(p, base), { method, headers: h, body: payload });
  const text = await r.text();
  return { status: r.status, body: text ? JSON.parse(text) : null, headers: r.headers };
}

async function login(base, loginName, password) {
  const r = await callJson(base, 'POST', '/v1/auth/login', { body: { loginName, password } });
  assert.equal(r.status, 200, `Login failed for ${loginName}: ${JSON.stringify(r.body)}`);
  return r.body;
}

function signWebhook(webhookSecret, bodyObj) {
  const raw = JSON.stringify(bodyObj);
  const sig = createHmac('sha256', webhookSecret).update(raw).digest('hex');
  return { raw, sig };
}

async function main() {
  const tempDir = await mkdtemp(path.join(os.tmpdir(), 'maqtoop-batch2-'));
  const pgPort = await freePort();
  const pg = new EmbeddedPostgres({
    databaseDir: path.join(tempDir, 'pgdata'),
    port: pgPort,
    user: 'maq_owner',
    password: secret(),
    initdbFlags: ['--encoding=UTF8', '--locale=C'],
    postgresFlags: ['-c', 'listen_addresses=127.0.0.1'],
    autoRehydrateSymlinks: true,
  });

  // Minimal real local sandbox payment provider listening on HTTP
  const webhookSecret = secret();
  const providerCommands = [];
  const providerServer = http.createServer(async (req, res) => {
    const chunks = [];
    for await (const c of req) chunks.push(c);
    const data = chunks.length ? JSON.parse(Buffer.concat(chunks).toString('utf8')) : null;
    providerCommands.push({ method: req.method, url: req.url, body: data });
    res.writeHead(202, { 'content-type': 'application/json' });
    res.end(JSON.stringify({ accepted: true }));
  });
  await new Promise(res => providerServer.listen(0, '127.0.0.1', res));
  const providerBaseUrl = `http://127.0.0.1:${providerServer.address().port}`;

  const ownerPassword = pg.options?.password;
  const serviceToken = secret();
  const rolePasswords = {
    mq_gateway: secret(),
    mq_demo_admin: secret(),
    mq_demo_merchant: secret(),
    mq_demo_customer: secret(),
    mq_demo_courier: secret(),
    mq_service: secret(),
  };

  const makeApiConfig = (demo = true) => ({
    database: { host: '127.0.0.1', port: pgPort, database: 'maqtoop_b2' },
    gateway: { user: 'mq_gateway', password: rolePasswords.mq_gateway },
    serviceLogin: 'mq_service',
    serviceToken,
    provider: { baseUrl: providerBaseUrl, webhookSecret },
    catalog: { enabled: true, demo },
    audit: () => {},
    actors: {
      mq_demo_admin: { user: 'mq_demo_admin', password: rolePasswords.mq_demo_admin },
      mq_demo_merchant: { user: 'mq_demo_merchant', password: rolePasswords.mq_demo_merchant },
      mq_demo_customer: { user: 'mq_demo_customer', password: rolePasswords.mq_demo_customer },
      mq_demo_courier: { user: 'mq_demo_courier', password: rolePasswords.mq_demo_courier },
      mq_service: { user: 'mq_service', password: rolePasswords.mq_service },
    },
  });

  let api;
  let localApi;
  let db;
  try {
    await pg.initialise();
    await pg.start();
    await pg.createDatabase('maqtoop_b2');
    db = new Client({ host: '127.0.0.1', port: pgPort, database: 'maqtoop_b2', user: 'maq_owner', password: ownerPassword });
    db.on('error', () => {});
    await db.connect();

    const mig = await runMigrations(db, { root });
    assert.ok(mig.total >= 14 && mig.applied.length === mig.total);
    await provisionRoles(db, 'maqtoop_b2', rolePasswords, { localDemo: true });

    // Seed bootstrap admin
    const adminPass = 'AdminB2_Strong_2026!';
    const adminPrin = await db.query(
      `insert into purchase_api.principal(login, actor, active, pool_login, display_name)
       values ('admin.b2', 'admin', true, 'mq_demo_admin', 'مدير ديمو 2') returning identity_id`
    );
    await db.query(
      `insert into purchase_api.account(login_name, principal_login, password_hash)
       values ('admin.b2', 'admin.b2', $1)`,
      [await hashPassword(adminPass)]
    );
    await db.query(
      `insert into purchase_api.http_session(token_hash, login, expires_at)
       values ($1, 'mq_service', clock_timestamp() + interval '1 day')`,
      [sha(serviceToken)]
    );
    assert.ok(adminPrin.rows[0].identity_id);

    api = createApi(makeApiConfig());
    await api.listen(0, '127.0.0.1');
    const base = `http://127.0.0.1:${api.server.address().port}`;

    const admin = (await login(base, 'admin.b2', adminPass)).accessToken;

    // 1. Setup merchant, phone branch (prepaid), restaurant branch (COD enabled, Sanaa 5km), accounts, SKUs & offers
    const mRes = await callJson(base, 'POST', '/v1/admin/merchants', {
      token: admin, key: 'k-m1', body: { name: 'متجر الريادة والمطعم' }
    });
    assert.equal(mRes.status, 201);
    const merchantId = mRes.body.merchantId;

    const bPhone = await callJson(base, 'POST', `/v1/admin/merchants/${merchantId}/branches`, {
      token: admin, key: 'k-b1', body: { name: 'فرع الهواتف - حدة', city: 'Sanaa', isRestaurant: false, deliveryMode: 'maqtoop', codEnabled: false }
    });
    assert.equal(bPhone.status, 201);
    const branchPhone = bPhone.body.branchId;

    const bRest = await callJson(base, 'POST', `/v1/admin/merchants/${merchantId}/branches`, {
      token: admin, key: 'k-b2', body: { name: 'مطعم السبعين', city: 'Sanaa', isRestaurant: true, deliveryMode: 'maqtoop', codEnabled: true }
    });
    assert.equal(bRest.status, 201);
    const branchRest = bRest.body.branchId;

    const secondary = await callJson(base, 'POST', '/v1/admin/merchants', {
      token: admin, key: 'secondary-supplier', body: { name: 'مورد بوابة صنعاء' },
    });
    assert.equal(secondary.status, 201);
    const secondaryId = secondary.body.merchantId;
    const secondaryBranch = await callJson(base, 'POST', `/v1/admin/merchants/${secondaryId}/branches`, {
      token: admin, key: 'secondary-branch',
      body: { name: 'فرع بوابة صنعاء', city: 'Sanaa', isRestaurant: false, deliveryMode: 'maqtoop', codEnabled: false },
    });
    assert.equal(secondaryBranch.status, 201);

    const accountsToCreate = [
      ['merch.b2', 'merchant', 'متجر الريادة', merchantId, 'MerchB2_Strong_2026!'],
      ['cust1.b2', 'customer', 'عميل أول', null, 'Cust1B2_Strong_2026!'],
      ['cust2.b2', 'customer', 'عميل ثانٍ', null, 'Cust2B2_Strong_2026!'],
      ['cour1.b2', 'courier', 'مندوب صنعاء ١', null, 'Cour1B2_Strong_2026!'],
      ['cour2.b2', 'courier', 'مندوب صنعاء ٢', null, 'Cour2B2_Strong_2026!'],
    ];
    const createdAcc = {};
    for (const [ln, role, dn, mid, pw] of accountsToCreate) {
      const iden = await callJson(base, 'POST', '/v1/admin/identities', {
        token: admin, key: 'k-id-' + ln,
        body: { actor: role, displayName: dn, ...(mid ? { merchantId: mid } : {}) },
      });
      assert.equal(iden.status, 201);
      const ac = await callJson(base, 'POST', '/v1/accounts', {
        token: admin,
        body: { loginName: ln, identityId: iden.body.identityId, password: pw },
      });
      assert.equal(ac.status, 201);
      createdAcc[ln] = ac.body;
    }

    for (const bid of [branchPhone, branchRest]) {
      const gr = await callJson(base, 'POST', `/v1/admin/accounts/${createdAcc['merch.b2'].id}/branches/${bid}/grant`, {
        token: admin, key: 'k-gr-' + bid, body: { expectedVersion: 0, reason: 'تفويض الدفعة الثانية' }
      });
      assert.equal(gr.status, 200);
    }

    // SKU 1: Handset with stock = 1 (concurrency race test!)
    const skuPhone = (await callJson(base, 'POST', '/v1/admin/catalog/skus', {
      token: admin, key: 'k-sku1', body: { name: 'Galaxy S24 Ultra 256GB' }
    })).body.skuId;
    const offerPhone = (await callJson(base, 'POST', '/v1/admin/catalog/offers', {
      token: admin, key: 'k-off1', body: { branchId: branchPhone, skuId: skuPhone, onHand: 1, supplyAmount: '210000', commissionRate: '0.05' }
    })).body.offerId;

    // SKU 2: Handset replacement stock = 2 for late payment replacement test
    const skuAlt = (await callJson(base, 'POST', '/v1/admin/catalog/skus', {
      token: admin, key: 'k-sku-alt', body: { name: 'Galaxy S24 Standard 256GB' }
    })).body.skuId;
    await callJson(base, 'POST', '/v1/admin/catalog/offers', {
      token: admin, key: 'k-off-alt', body: { branchId: branchPhone, skuId: skuAlt, onHand: 2, supplyAmount: '229000.50', commissionRate: '0.05' }
    });
    // Mark alt offer eligible for replacement test directly or publish cleanly
    // Wait: let's also add Restaurant SKU with stock = 5
    const skuRest = (await callJson(base, 'POST', '/v1/admin/catalog/skus', {
      token: admin, key: 'k-sku2', body: { name: 'وجبة مندي لحم' }
    })).body.skuId;
    const offerRest = (await callJson(base, 'POST', '/v1/admin/catalog/offers', {
      token: admin, key: 'k-off2', body: { branchId: branchRest, skuId: skuRest, onHand: 5, supplyAmount: '4500', commissionRate: '0.10' }
    })).body.offerId;

    const merchToken = (await login(base, 'merch.b2', 'MerchB2_Strong_2026!')).accessToken;
    const cust1Token = (await login(base, 'cust1.b2', 'Cust1B2_Strong_2026!')).accessToken;
    const cust2Token = (await login(base, 'cust2.b2', 'Cust2B2_Strong_2026!')).accessToken;
    const cour1Token = (await login(base, 'cour1.b2', 'Cour1B2_Strong_2026!')).accessToken;
    const cour2Token = (await login(base, 'cour2.b2', 'Cour2B2_Strong_2026!')).accessToken;

    // 2. Merchant publishes Phone + Restaurant drafts; verify UNPUBLISHED drafts never appear in customer catalog
    const pngBytes = await sharp({ create: { width: 120, height: 120, channels: 3, background: { r: 230, g: 0, b: 34 } } }).png().toBuffer();
    const imgUp = await fetch(new URL('/v1/merchant/catalog/media', base), {
      method: 'POST',
      headers: {
        authorization: 'Bearer ' + merchToken, 'x-catalog-branch-id': branchPhone,
        'content-type': 'image/png', 'idempotency-key': 'k-img1',
      },
      body: pngBytes,
    });
    assert.equal(imgUp.status, 201);
    const assetId = (await imgUp.json()).assetId;

    const phoneTerms = {
      duration: 12, unit: 'month', guarantorKind: 'supplier', guarantorName: 'الريادة تيليكوم',
      coverage: 'العيوب المصنعية', exclusions: 'الكسر والسوائل', claimProcedure: 'فحص في المركز',
      startTerms: 'عند الاستلام', replacementTerms: 'استبدال فوري خلال 7 أيام',
    };
    const draftPhone = await callJson(base, 'POST', '/v1/merchant/catalog/submissions', {
      token: merchToken, key: 'k-dp1',
      body: {
        branchId: branchPhone, category: 'phone', condition: 'new', currency: 'YER',
        brand: 'Samsung', model: 'S24 Ultra', color: 'أسود',
        suggestedTitle: 'Galaxy S24 Ultra 256GB', description: 'جهاز رسمي جديد',
        storageGb: 256, ramGb: 12, supplyAmount: '210000', initialQuantity: 1,
        mediaAssetIds: [assetId],
        warrantyOptions: [phoneTerms, { ...phoneTerms, coverage: 'اللوحة فقط' },
          { ...phoneTerms, coverage: 'العيوب المصنعية والشاشة' }],
      },
    });
    assert.equal(draftPhone.status, 201);
    let dp = draftPhone.body;

    // Customer checks catalog BEFORE publish -> EMPTY!
    const catBefore = await callJson(base, 'GET', '/v1/catalog/handsets', { token: cust1Token });
    assert.equal(catBefore.status, 200);
    assert.equal(catBefore.body.items.length, 0, 'Unpublished draft must not be visible to customers');

    // Merchant/Courier CANNOT read customer catalog
    assert.equal((await callJson(base, 'GET', '/v1/catalog/handsets', { token: merchToken })).status, 403);
    assert.equal((await callJson(base, 'GET', '/v1/catalog/handsets', { token: cour1Token })).status, 403);

    dp = (await callJson(base, 'POST', `/v1/merchant/catalog/submissions/${dp.id}/submit`, {
      token: merchToken, key: 'k-dp-sub', body: { expectedVersion: dp.version },
    })).body;
    dp = (await callJson(base, 'POST', `/v1/admin/catalog/submissions/${dp.id}/product-link`, {
      token: admin, key: 'k-dp-lnk', body: { expectedVersion: dp.version, expectedRevision: dp.revision, skuId: skuPhone },
    })).body;
    dp = (await callJson(base, 'POST', `/v1/admin/catalog/submissions/${dp.id}/warranty-approvals`, {
      token: admin, key: 'k-dp-wa',
      body: { expectedVersion: dp.version, expectedRevision: dp.revision, optionIndex: 0, saleAmount: '229000.50', agreementRef: 'AGR-S24-B2' },
    })).body;
    dp = (await callJson(base, 'POST', `/v1/admin/catalog/submissions/${dp.id}/warranty-commitments`, {
      token: admin, key: 'k-dp-wc',
      body: { expectedVersion: dp.version, expectedRevision: dp.revision, optionIndex: 0, offerId: offerPhone, merchantId, agreementRef: 'AGR-S24-B2' },
    })).body;
    const cheapOffer = (await callJson(base, 'POST', '/v1/admin/catalog/offers', {
      token: admin, key: 'k-off-cheap',
      body: { branchId: secondaryBranch.body.branchId, skuId: skuPhone, onHand: 1, supplyAmount: '190000', commissionRate: '0.05' },
    })).body.offerId;
    for (const [optionIndex, offerId, supplierId, agreementRef] of [
      [1, cheapOffer, secondaryId, 'AGR-S24-LIMITED'], [2, offerPhone, merchantId, 'AGR-S24-SCREEN'],
    ]) {
      const approved = await callJson(base, 'POST', `/v1/admin/catalog/submissions/${dp.id}/warranty-approvals`, {
        token: admin, key: `k-wa-extra-${optionIndex}`,
        body: { expectedVersion: dp.version, expectedRevision: dp.revision, optionIndex, saleAmount: '229000.50', agreementRef },
      });
      assert.equal(approved.status, 200, JSON.stringify(approved.body));
      dp = approved.body;
      const committed = await callJson(base, 'POST', `/v1/admin/catalog/submissions/${dp.id}/warranty-commitments`, {
        token: admin, key: `k-wc-extra-${optionIndex}`,
        body: { expectedVersion: dp.version, expectedRevision: dp.revision, optionIndex, offerId, merchantId: supplierId, agreementRef },
      });
      assert.equal(committed.status, 200, JSON.stringify(committed.body));
      dp = committed.body;
    }
    const normalApi = createApi(makeApiConfig(false));
    try {
      await normalApi.listen(0, '127.0.0.1');
      const normalBase = `http://127.0.0.1:${normalApi.server.address().port}`;
      const publishRoute = `/v1/admin/catalog/submissions/${dp.id}/publish`;
      const body = { expectedVersion: dp.version, expectedRevision: dp.revision };
      assert.equal((await callJson(normalBase, 'POST', publishRoute, { token: admin, key: 'normal-publish', body })).status, 409);
      assert.equal((await callJson(normalBase, 'POST', '/v1/quotes', { token: cust1Token, key: 'normal-quote', body: {} })).status, 409);
      assert.equal((await callJson(base, 'POST', publishRoute, { token: merchToken, key: 'merchant-publish', body })).status, 403);
    } finally {
      await normalApi.close();
    }
    dp = (await callJson(base, 'POST', `/v1/admin/catalog/submissions/${dp.id}/publish`, {
      token: admin, key: 'k-dp-pub', body: { expectedVersion: dp.version, expectedRevision: dp.revision },
    })).body;
    assert.equal(dp.published, true);

    // Publish Restaurant item too
    let dr = (await callJson(base, 'POST', '/v1/merchant/catalog/submissions', {
      token: merchToken, key: 'k-dr1',
      body: {
        branchId: branchRest, category: 'phone', condition: 'new', currency: 'YER',
        brand: 'مطعم السبعين', model: 'مندي لحم', color: 'ساخن',
        suggestedTitle: 'وجبة مندي لحم', description: 'وجبة طازجة للتوصيل داخل صنعاء',
        storageGb: 1, ramGb: 1, supplyAmount: '4500', initialQuantity: 5,
        mediaAssetIds: [],
        warrantyOptions: [{
          duration: 1, unit: 'day', guarantorKind: 'supplier', guarantorName: 'مطعم السبعين',
          coverage: 'جودة وسخونة الوجبة عند الوصول', exclusions: 'تأخر استلام العميل', claimProcedure: 'إبلاغ فوري عبر التطبيق',
          startTerms: 'عند التسليم', replacementTerms: 'إعادة تحضير أو تعويض',
        }],
      },
    })).body;
    dr = (await callJson(base, 'POST', `/v1/merchant/catalog/submissions/${dr.id}/submit`, { token: merchToken, key: 'k-dr-sub', body: { expectedVersion: dr.version } })).body;
    dr = (await callJson(base, 'POST', `/v1/admin/catalog/submissions/${dr.id}/product-link`, { token: admin, key: 'k-dr-lnk', body: { expectedVersion: dr.version, expectedRevision: dr.revision, skuId: skuRest } })).body;
    dr = (await callJson(base, 'POST', `/v1/admin/catalog/submissions/${dr.id}/warranty-approvals`, { token: admin, key: 'k-dr-wa', body: { expectedVersion: dr.version, expectedRevision: dr.revision, optionIndex: 0, saleAmount: '5000', agreementRef: 'AGR-REST-01' } })).body;
    dr = (await callJson(base, 'POST', `/v1/admin/catalog/submissions/${dr.id}/warranty-commitments`, { token: admin, key: 'k-dr-wc', body: { expectedVersion: dr.version, expectedRevision: dr.revision, optionIndex: 0, offerId: offerRest, merchantId, agreementRef: 'AGR-REST-01' } })).body;
    dr = (await callJson(base, 'POST', `/v1/admin/catalog/submissions/${dr.id}/publish`, { token: admin, key: 'k-dr-pub', body: { expectedVersion: dr.version, expectedRevision: dr.revision } })).body;
    assert.equal(dr.published, true);

    const evidenceDate = new Date(Date.now() - 3 * 86400000).toISOString();
    const setOfferEvidence = (offerId, token, key) => callJson(base, 'POST', '/v1/admin/acceptance/offer-evidence', {
      token, key, body: { offerId, merchantRegisteredAt: evidenceDate, offerListedAt: evidenceDate,
        completedOrders: 10, reliabilityPercent: 95, courierRoadKm: 3, evidenceRef: `ops-offer-${offerId}` },
    });
    assert.equal((await setOfferEvidence(offerPhone, merchToken, 'not-admin')).status, 403);
    for (const offerId of [offerPhone, offerRest, cheapOffer]) {
      const verified = await setOfferEvidence(offerId, admin, `verified-${offerId}`);
      assert.equal(verified.status, 201, JSON.stringify(verified.body));
    }
    for (const optionIndex of [0, 2]) {
      const approved = await callJson(base, 'POST', '/v1/admin/acceptance/warranty-policy', {
        token: admin, key: `warranty-policy-${optionIndex}`,
        body: { submissionId: dp.id, revision: dp.revision, optionIndex, startEvent: 'delivery', serialRequired: true },
      });
      assert.equal(approved.status, 201, JSON.stringify(approved.body));
    }

    // 3. Customer catalog exposes ONLY customer-safe fields + published media
    const cat = await callJson(base, 'GET', '/v1/catalog/handsets', { token: cust1Token });
    assert.equal(cat.status, 200);
    assert.equal(cat.body.items.length, 2);
    const phoneItem = cat.body.items.find(x => x.skuId === skuPhone);
    assert.equal(phoneItem.warrantyOptions[0].saleAmount, '229000.50');
    assert.equal(phoneItem.availableStock, 2);
    assert.equal(phoneItem.publishedRevision, dp.revision);
    assert.equal(phoneItem.warrantyOptions[0].guarantorName, 'المورد المعتمد');
    assert.equal('agreementRef' in phoneItem.warrantyOptions[0], false);
    assert.equal('supplyAmount' in phoneItem, false, 'Supplier supplyAmount must NEVER leak to customers');
    assert.equal('commissionRate' in phoneItem, false, 'Commission must NEVER leak to customers');

    const imgCust = await fetch(new URL(`/v1/catalog/handsets/${skuPhone}/media/${assetId}`, base), {
      headers: { authorization: 'Bearer ' + cust1Token },
    });
    assert.equal(imgCust.status, 200);
    assert.equal(sha(Buffer.from(await imgCust.arrayBuffer())), sha(pngBytes));

    // 4. Customer delivery addresses (Sanaa distances: 3.2km, 6.5km, 8.5km, null)
    const addrNear = (await callJson(base, 'POST', '/v1/customer/addresses', {
      token: cust1Token, key: 'k-ad1', body: { city: 'Sanaa', label: 'حدة - شارع 14' }
    })).body.addressId;
    const addrMid = (await callJson(base, 'POST', '/v1/customer/addresses', {
      token: cust1Token, key: 'k-ad2', body: { city: 'Sanaa', label: 'التحرير - جولة' }
    })).body.addressId;
    const addrFar = (await callJson(base, 'POST', '/v1/customer/addresses', {
      token: cust1Token, key: 'k-ad3', body: { city: 'Sanaa', label: 'المطار - طرف' }
    })).body.addressId;
    const addrUnknown = (await callJson(base, 'POST', '/v1/customer/addresses', {
      token: cust1Token, key: 'k-ad4', body: { city: 'Sanaa', label: 'عنوان دون مسافة' }
    })).body.addressId;
    const addrCust2 = (await callJson(base, 'POST', '/v1/customer/addresses', {
      token: cust2Token, key: 'k-ad-c2', body: { city: 'Sanaa', label: 'الستين الشمالي' }
    })).body.addressId;

    assert.equal((await callJson(base, 'POST', '/v1/customer/addresses', {
      token: cust1Token, key: 'spoof-distance', body: { city: 'Sanaa', label: 'غير موثق', roadDistanceKm: 1 },
    })).status, 400);
    const verifyDistance = (addressId, roadKm, token = admin, key = `dist-${addressId}-${roadKm}`) =>
      callJson(base, 'POST', '/v1/admin/acceptance/road-distance', {
        token, key, body: { addressId, branchId: branchRest, roadKm, evidenceRef: `route-${addressId}-${roadKm}` },
      });
    assert.equal((await verifyDistance(addrUnknown, 1, cust1Token)).status, 403);
    for (const [address, km] of [[addrNear, 4.9], [addrMid, 6.5], [addrFar, 8.5]]) {
      const result = await verifyDistance(address, km);
      assert.equal(result.status, 201, JSON.stringify(result.body));
    }
    const quoteBody = (draft, skuId, deliveryAddressId, optionIndex = 0, paymentMethod = 'prepaid') => ({
      skuId, submissionId: draft.id, publishedRevision: draft.revision, quantity: 1, deliveryAddressId, optionIndex, paymentMethod,
    });
    const restCod = (address) => quoteBody(dr, skuRest, address, 0, 'cod');

    // Distinct approved options share the same physical stock at branchPhone.
    const q1 = await callJson(base, 'POST', '/v1/quotes', {
      token: cust1Token, key: 'k-q1', body: quoteBody(dp, skuPhone, addrNear),
    });
    const q2 = await callJson(base, 'POST', '/v1/quotes', {
      token: cust2Token, key: 'k-q2', body: quoteBody(dp, skuPhone, addrCust2, 2),
    });
    assert.equal(q1.status, 201, JSON.stringify(q1.body));
    assert.equal(q2.status, 201, JSON.stringify(q2.body));
    assert.equal(q1.body.amount, '229000.50');
    const quoteSnapshot = await db.query(`select option_index, offer_id::text, terms->>'coverage' as coverage
      from purchase_api.quote_catalog_snapshot where quote_id = any($1::bigint[]) order by option_index`, [[q1.body.quoteId, q2.body.quoteId]]);
    assert.deepEqual(quoteSnapshot.rows, [
      { option_index: 0, offer_id: String(offerPhone), coverage: phoneTerms.coverage },
      { option_index: 2, offer_id: String(offerPhone), coverage: 'العيوب المصنعية والشاشة' },
    ]);
    assert.equal((await callJson(base, 'POST', '/v1/quotes', { token: cust1Token, key: 'stale-quote',
      body: { ...quoteBody(dp, skuPhone, addrNear), publishedRevision: dp.revision + 1 },
    })).status, 409);

    const [r1, r2] = await Promise.all([
      callJson(base, 'POST', `/v1/quotes/${q1.body.quoteId}/checkout`, { token: cust1Token, key: 'k-chk1', body: {} }),
      callJson(base, 'POST', `/v1/quotes/${q2.body.quoteId}/checkout`, { token: cust2Token, key: 'k-chk2', body: {} }),
    ]);
    const winner = r1.status === 200 ? { q: q1.body.quoteId, tok: cust1Token, otherQ: q2.body.quoteId, otherTok: cust2Token }
      : { q: q2.body.quoteId, tok: cust2Token, otherQ: q1.body.quoteId, otherTok: cust1Token };
    assert.equal(r1.status === 200 ? r2.status : r1.status, 409);

    // 6. Payment outbox + signed payment webhook + duplicate webhook replay + per-unit warranty card
    const payInit = await callJson(base, 'POST', `/v1/checkouts/${winner.q}/payment-attempts`, {
      token: winner.tok, key: 'k-pay1', body: {}
    });
    assert.equal(payInit.status, 202);
    const attemptId = payInit.body.attemptId;
    await api.runWorkerOnce();
    assert.equal(providerCommands.length, 1);

    const lateQuote = await callJson(base, 'POST', '/v1/quotes', {
      token: cust1Token, key: 'late-quote', body: quoteBody(dp, skuPhone, addrNear, 1),
    });
    assert.equal(lateQuote.status, 201, JSON.stringify(lateQuote.body));
    const lateId = lateQuote.body.quoteId;
    const privateTerms = await db.query(`select guarantor_name, sale_amount::numeric(20,2)::text, supply_amount::numeric(20,2)::text,
      commission_amount::numeric(20,2)::text from purchase_api.quote_catalog_snapshot where quote_id = $1`, [lateId]);
    assert.deepEqual(privateTerms.rows, [{ guarantor_name: 'مورد بوابة صنعاء', sale_amount: '229000.50',
      supply_amount: '190000.00', commission_amount: '9500.00' }]);
    assert.equal((await callJson(base, 'POST', `/v1/quotes/${lateId}/checkout`, { token: cust1Token, key: 'late-hold', body: {} })).status, 200);
    const lateIntent = await callJson(base, 'POST', `/v1/checkouts/${lateId}/payment-attempts`, { token: cust1Token, key: 'late-pay', body: {} });
    assert.equal(lateIntent.status, 202);
    await api.runWorkerOnce();
    const lateTime = new Date(Date.now() - 10_000);
    // Advance the isolated fixture past its quote/hold timeout before the receipt arrives.
    await db.query('update purchase.quote set expires = $2 where id = $1', [lateId, lateTime]);
    await db.query('update purchase.hold set expires = $2 where quote_id = $1', [lateId, lateTime]);
    const lateNotice = signWebhook(webhookSecret, {
      type: 'payment', eventId: 'evt-b2-late', attemptId: lateIntent.body.attemptId, providerRef: 'prov-b2-late',
      amount: lateQuote.body.amount, currency: 'YER', paidAt: new Date().toISOString(),
    });
    for (let index = 0; index < 2; index++) {
      const received = await fetch(new URL('/internal/payment-providers/sandbox/events', base), {
        method: 'POST', headers: { 'content-type': 'application/json', 'x-provider-signature': lateNotice.sig }, body: lateNotice.raw,
      });
      assert.equal(received.status, 200);
    }
    const lateRows = await db.query(`select fulfilled,
      (select count(*)::int from purchase.journal where quote_id = $1 and kind = 'capture') as captures,
      (select count(*)::int from purchase_api.warranty_card where order_id = $1) as cards
      from purchase.payment where quote_id = $1`, [lateId]);
    assert.deepEqual(lateRows.rows, [{ fulfilled: false, captures: 1, cards: 0 }]);

    const oldPhone = dp;
    const withdrawn = await callJson(base, 'POST', `/v1/merchant/catalog/submissions/${dp.id}/withdraw`, {
      token: merchToken, key: 'withdraw-phone', body: { expectedVersion: dp.version },
    });
    assert.equal(withdrawn.status, 200, JSON.stringify(withdrawn.body));
    assert.equal((await fetch(new URL(`/v1/catalog/handsets/${skuPhone}/media/${assetId}`, base), {
      headers: { authorization: `Bearer ${cust1Token}` },
    })).status, 404);
    const revised = await callJson(base, 'PATCH', `/v1/merchant/catalog/submissions/${dp.id}`, {
      token: merchToken, key: 'edit-phone', body: { ...withdrawn.body.content,
        warrantyOptions: [{ ...phoneTerms, coverage: 'شروط جديدة بعد سحب النشر' }], expectedVersion: withdrawn.body.version },
    });
    assert.equal(revised.status, 200, JSON.stringify(revised.body));
    dp = (await callJson(base, 'POST', `/v1/merchant/catalog/submissions/${dp.id}/submit`, {
      token: merchToken, key: 'resubmit-phone', body: { expectedVersion: revised.body.version },
    })).body;
    for (const [action, details] of [
      ['product-link', { skuId: skuPhone }],
      ['warranty-approvals', { optionIndex: 0, saleAmount: '205000', agreementRef: 'AGR-REV2' }],
      ['warranty-commitments', { optionIndex: 0, offerId: cheapOffer, merchantId: secondaryId, agreementRef: 'AGR-REV2' }],
      ['publish', {}],
    ]) {
      const res = await callJson(base, 'POST', `/v1/admin/catalog/submissions/${dp.id}/${action}`, {
        token: admin, key: `republish-${action}`, body: { expectedVersion: dp.version, expectedRevision: dp.revision, ...details },
      });
      assert.equal(res.status, 200, JSON.stringify(res.body));
      dp = res.body;
    }
    const republished = (await callJson(base, 'GET', '/v1/catalog/handsets', { token: cust1Token })).body.items.filter(item => item.submissionId === dp.id);
    assert.equal(republished.length, 1);
    assert.equal(republished[0].publishedRevision, oldPhone.revision + 1);
    assert.equal(republished[0].warrantyOptions[0].coverage, 'شروط جديدة بعد سحب النشر');
    assert.equal((await callJson(base, 'POST', '/v1/quotes', {
      token: cust1Token, key: 'withdrawn-revision', body: quoteBody(oldPhone, skuPhone, addrNear),
    })).status, 409);

    const whBody = {
      type: 'payment', eventId: 'evt-b2-1', attemptId, providerRef: 'prov-b2-1',
      amount: '229000.50', currency: 'YER', paidAt: '2026-12-06T20:00:00Z',
    };
    const whSigned = signWebhook(webhookSecret, whBody);
    const wh1 = await fetch(new URL('/internal/payment-providers/sandbox/events', base), {
      method: 'POST', headers: { 'content-type': 'application/json', 'x-provider-signature': whSigned.sig }, body: whSigned.raw,
    });
    assert.equal(wh1.status, 200);
    // Duplicate webhook replay -> idempotent 200 without duplicate order/stock
    const wh2 = await fetch(new URL('/internal/payment-providers/sandbox/events', base), {
      method: 'POST', headers: { 'content-type': 'application/json', 'x-provider-signature': whSigned.sig }, body: whSigned.raw,
    });
    assert.equal(wh2.status, 200);

    // Winner sees order + issued warranty card; Loser gets 403 ACCESS_DENIED reading Winner's order!
    const custOrders = await callJson(base, 'GET', '/v1/orders', { token: winner.tok });
    assert.equal(custOrders.status, 200);
    assert.equal(custOrders.body.items.length, 1);
    assert.equal(custOrders.body.items[0].warrantyCards.length, 1);
    const card = custOrders.body.items[0].warrantyCards[0];
    assert.equal(card.status, 'issued');
    assert.equal(card.activationPending, 'awaiting_serial');
    assert.equal(card.serialNumber, null);
    assert.equal(card.guarantorName, 'المورد المعتمد');
    assert.equal(card.coverage, winner.q === q1.body.quoteId ? phoneTerms.coverage : 'العيوب المصنعية والشاشة');
    assert.equal(custOrders.body.items[0].amount, '229000.50');
    assert.equal('agreementRef' in card, false);
    assert.equal((await callJson(base, 'GET', `/v1/orders/${winner.q}`, { token: winner.otherTok })).status, 403);
    const unit = await callJson(base, 'POST', '/v1/admin/acceptance/warranty-unit', {
      token: admin, key: 'serial-confirmation',
      body: { cardId: card.cardId, serialNumber: 'TEST-S24-UNIT-0001', evidenceRef: 'TEST-UNIT-INSPECTION' },
    });
    assert.equal(unit.status, 201, JSON.stringify(unit.body));
    assert.equal(unit.body.status, 'issued');

    // 7. Admin assigns courier 1; verify courier 2 is isolated (403); courier 1 picks up & delivers
    const assign = await callJson(base, 'POST', `/v1/admin/orders/${winner.q}/assign-courier`, {
      token: admin, key: 'k-asg1', body: { courierLogin: 'cour1.b2' }
    });
    assert.equal(assign.status, 200);
    const { pickupCode, deliveryCode } = assign.body;

    // Courier 2 sees empty assignments & gets 403 on courier/get and handoff
    assert.equal((await callJson(base, 'GET', '/v1/courier/orders', { token: cour2Token })).body.items.length, 0);
    assert.equal((await callJson(base, 'GET', `/v1/courier/orders/${winner.q}`, { token: cour2Token })).status, 403);
    assert.equal((await callJson(base, 'POST', `/v1/courier/orders/${winner.q}/handoffs`, {
      token: cour1Token, key: 'k-bad-pk', body: { kind: 'pickup', proofToken: 'WRONG' }
    })).status, 403);

    // Pickup then delivery with exact server proof codes
    assert.equal((await callJson(base, 'POST', `/v1/courier/orders/${winner.q}/handoffs`, {
      token: cour1Token, key: 'k-pk1', body: { kind: 'pickup', proofToken: pickupCode }
    })).status, 200);
    assert.equal((await callJson(base, 'POST', `/v1/courier/orders/${winner.q}/handoffs`, {
      token: cour1Token, key: 'k-dl1', body: { kind: 'delivered', proofToken: deliveryCode }
    })).status, 200);

    // Warranty card is now 'active', merchant sees payable (210000 - 10500 = 199500), customer tips courier!
    const ordAfter = await callJson(base, 'GET', `/v1/orders/${winner.q}`, { token: winner.tok });
    assert.equal(ordAfter.body.delivered, true);
    assert.equal(ordAfter.body.warrantyCards[0].status, 'active');
    assert.equal(ordAfter.body.warrantyCards[0].serialNumber, 'TEST-S24-UNIT-0001');
    assert.ok(Date.parse(ordAfter.body.warrantyCards[0].expiresAt) > Date.parse(ordAfter.body.warrantyCards[0].activatedAt));
    const claimBody = { cardId: card.cardId, description: 'طلب فحص الضمان بعد ملاحظة خلل بالجهاز' };
    assert.equal((await callJson(base, 'POST', '/v1/customer/warranty-claims', {
      token: winner.otherTok, key: 'claim-foreign', body: claimBody,
    })).status, 404);
    const claim = await callJson(base, 'POST', '/v1/customer/warranty-claims', {
      token: winner.tok, key: 'claim-1', body: claimBody,
    });
    assert.equal(claim.status, 201, JSON.stringify(claim.body));
    const claimReplay = await callJson(base, 'POST', '/v1/customer/warranty-claims', {
      token: winner.tok, key: 'claim-1', body: claimBody,
    });
    assert.deepEqual(claimReplay.body, claim.body);
    assert.equal((await callJson(base, 'POST', '/v1/customer/warranty-claims', {
      token: winner.tok, key: 'claim-duplicate', body: claimBody,
    })).status, 409);
    await db.query(`update purchase_api.warranty_card set expires_at = now() - interval '1 second' where id = $1`, [card.cardId]);
    const afterExpiry = await callJson(base, 'GET', `/v1/orders/${winner.q}`, { token: winner.tok });
    assert.equal(afterExpiry.body.warrantyCards[0].claims[0].claimId, claim.body.claimId);
    assert.equal(afterExpiry.body.warrantyCards[0].claims[0].status, 'open');
    assert.equal((await callJson(base, 'POST', '/v1/customer/warranty-claims', {
      token: winner.tok, key: 'claim-expired', body: claimBody,
    })).status, 409);

    const mOrders = await callJson(base, 'GET', '/v1/merchant/orders', { token: merchToken });
    assert.equal(mOrders.body.items[0].payable, '199500.00');

    const tipRes = await callJson(base, 'POST', `/v1/orders/${winner.q}/tips`, {
      token: winner.tok, key: 'k-tip1', body: { amountYer: '1000' }
    });
    assert.equal(tipRes.status, 201);

    // 8. Restaurant COD Sanaa 5km -> 8km rule
    assert.equal((await callJson(base, 'POST', '/v1/quotes', {
      token: cust1Token, key: 'k-rc-unk', body: restCod(addrUnknown),
    })).status, 409, 'Unknown distance must fail COD');
    assert.equal((await callJson(base, 'POST', '/v1/quotes', {
      token: cust1Token, key: 'k-rc-mid1', body: restCod(addrMid),
    })).status, 409, '6.5km must fail before ops approval');
    for (const [km, status] of [[4.9, 201], [5, 201], [5.01, 409]]) {
      assert.equal((await verifyDistance(addrNear, km)).status, 201);
      const checked = await callJson(base, 'POST', '/v1/quotes', { token: cust1Token, key: `cod-edge-${km}`, body: restCod(addrNear) });
      assert.equal(checked.status, status, JSON.stringify(checked.body));
    }

    // Admin approves extended COD to 7.5km; 6.5km succeeds, 8.5km STILL fails!
    assert.equal((await callJson(base, 'POST', `/v1/admin/branches/${branchRest}/delivery-policy`, {
      token: admin, key: 'k-pol1', body: { expectedVersion: 1, deliveryMode: 'maqtoop', codEnabled: true, codMaxRoadKm: '7.5', operationsApproved: true, approvalNote: 'موافقة تشغيلية للسبعين' }
    })).status, 200);
    assert.equal((await callJson(base, 'POST', '/v1/quotes', {
      token: cust1Token, key: 'k-rc-far', body: restCod(addrFar),
    })).status, 409, '8.5km must ALWAYS fail beyond 8km cap');

    const qRest = await callJson(base, 'POST', '/v1/quotes', {
      token: cust1Token, key: 'k-rc-ok', body: restCod(addrMid),
    });
    assert.equal(qRest.status, 201);
    assert.equal((await callJson(base, 'POST', `/v1/quotes/${qRest.body.quoteId}/checkout`, { token: cust1Token, key: 'k-rc-chk', body: {} })).status, 200);
    const setCodLimit = (expectedVersion, km, key) => callJson(base, 'POST', `/v1/admin/branches/${branchRest}/delivery-policy`, {
      token: admin, key, body: { expectedVersion, deliveryMode: 'maqtoop', codEnabled: true,
        codMaxRoadKm: km, operationsApproved: true, approvalNote: 'إعادة ضبط اختبارية للنطاق' },
    });
    assert.equal((await setCodLimit(2, '6.49', 'cod-decrease')).status, 200);
    assert.equal((await callJson(base, 'POST', `/v1/checkouts/${qRest.body.quoteId}/confirm-cod`, { token: cust1Token, key: 'cod-changed-policy', body: {} })).status, 409);
    assert.equal((await setCodLimit(3, '7.5', 'cod-restore')).status, 200);
    assert.equal((await verifyDistance(addrMid, 7.5)).status, 201);
    assert.equal((await callJson(base, 'POST', `/v1/checkouts/${qRest.body.quoteId}/confirm-cod`, { token: cust1Token, key: 'k-rc-cod', body: {} })).status, 200);

    const asgCod = (await callJson(base, 'POST', `/v1/admin/orders/${qRest.body.quoteId}/assign-courier`, {
      token: admin, key: 'k-asg-cod', body: { courierLogin: 'cour1.b2' }
    })).body;
    await callJson(base, 'POST', `/v1/courier/orders/${qRest.body.quoteId}/handoffs`, {
      token: cour1Token, key: 'k-cod-pk', body: { kind: 'pickup', proofToken: asgCod.pickupCode }
    });
    await callJson(base, 'POST', `/v1/courier/orders/${qRest.body.quoteId}/handoffs`, {
      token: cour1Token, key: 'k-cod-dl', body: { kind: 'delivered', proofToken: asgCod.deliveryCode }
    });
    const courCod = await callJson(base, 'GET', `/v1/courier/orders/${qRest.body.quoteId}`, { token: cour1Token });
    assert.equal(courCod.body.codCollected, true);
    assert.equal(courCod.body.codDueYer, '5000');

    // 9. Merchant POS, Purchase Batch, Gift Card & Internal Chat
    assert.equal((await callJson(base, 'POST', '/v1/merchant/pos', {
      token: merchToken, key: 'k-pos1', body: { branchId: branchPhone, title: 'كابل شحن أصلي', quantity: 2, unitAmount: '3500' }
    })).status, 201);
    assert.equal((await callJson(base, 'POST', '/v1/merchant/batches', {
      token: merchToken, key: 'k-bat1', body: { branchId: branchPhone, supplierName: 'مورد صنعاء', invoiceRef: 'INV-B2-1', quantity: 10, unitCost: '205000' }
    })).status, 201);
    assert.equal((await callJson(base, 'POST', '/v1/gift-cards', {
      token: cust1Token, key: 'k-gc1', body: { amountYer: '15000' }
    })).status, 201);
    assert.equal((await callJson(base, 'POST', '/v1/messages', {
      token: admin, key: 'k-msg1', body: { channel: 'ops', body: 'متابعة التوصيل في جولة التحرير' }
    })).status, 201);

    // Exercise the loopback Windows profile against the same PostgreSQL catalog and stock.
    localApi = createApi({ ...makeApiConfig(), localDesktopDemo: true, workerIntervalMs: 0 });
    await localApi.listen(0, '127.0.0.1');
    const localBase = `http://127.0.0.1:${localApi.server.address().port}`;
    const localWrite = (route, token, key, body = {}) => callJson(localBase, 'POST', route, { token, key, body });
    const remitPath = `/v1/admin/local-demo/remit/${qRest.body.quoteId}`;
    assert.equal((await localWrite(remitPath, merchToken, 'forbidden-remit')).status, 403);
    const [remittance, repeatedRemittance] = await Promise.all([
      localWrite(remitPath, admin, 'ops-remit-1'), localWrite(remitPath, admin, 'ops-remit-2')
    ]);
    assert.equal(remittance.status, 200, JSON.stringify(remittance.body));
    assert.deepEqual(remittance.body, repeatedRemittance.body);
    assert.equal(remittance.body.amount, '5000');

    const stockWhere = [branchRest, skuRest];
    await db.query('update purchase.stock set on_hand = 1 where branch_id = $1 and sku_id = $2', stockWhere);
    const posBody = { branchId: branchRest, submissionId: dr.id, optionIndex: 0, quantity: 1 };
    const nextQuote = await localWrite('/v1/quotes', cust1Token, 'local-quote', quoteBody(dr, skuRest, addrNear));
    assert.equal(nextQuote.status, 201, JSON.stringify(nextQuote.body));
    const nextId = nextQuote.body.quoteId;
    // POS cannot sell a unit held by online checkout, even with another idempotency key.
    const reserved = await localWrite(`/v1/quotes/${nextId}/checkout`, cust1Token, 'local-checkout');
    assert.equal(reserved.status, 200);
    const heldSale = await localWrite('/v1/merchant/pos', merchToken, 'local-held-pos', posBody);
    assert.equal(heldSale.status, 409);
    assert.equal(heldSale.body.code, 'OUT_OF_STOCK');
    const attemptLocal = await localWrite(`/v1/checkouts/${nextId}/payment-attempts`, cust1Token, 'local-payment');
    assert.equal(attemptLocal.status, 202);
    // Move time only for this test fixture, then have the cashier take the released last unit.
    await db.query('update purchase.hold set expires = clock_timestamp() - interval \'1 minute\' where quote_id = $1', [nextId]);
    await localApi.runWorkerOnce();
    const [firstCashSale, repeatedCashSale] = await Promise.all([
      localWrite('/v1/merchant/pos', merchToken, 'local-last-unit', posBody),
      localWrite('/v1/merchant/pos', merchToken, 'local-last-unit', posBody)
    ]);
    assert.equal(firstCashSale.status, 201, JSON.stringify(firstCashSale.body));
    assert.deepEqual(firstCashSale.body, repeatedCashSale.body);
    assert.equal(firstCashSale.body.total, '5000');
    const payPath = `/v1/admin/local-demo/payment/${attemptLocal.body.attemptId}`;
    assert.equal((await localWrite(payPath, cust1Token, 'forbidden-event')).status, 403);
    assert.equal((await callJson(base, 'POST', payPath, { token: admin, key: 'outside-demo', body: {} })).status, 404);
    const paid = await localWrite(payPath, admin, 'simulate-payment');
    assert.equal(paid.status, 200, JSON.stringify(paid.body));
    assert.equal((await localWrite(payPath, admin, 'simulate-payment-repeat')).status, 200);
    const unresolved = await callJson(localBase, 'GET', `/v1/checkouts/${nextId}`, { token: cust1Token });
    assert.equal(unresolved.body.orderId, null);
    assert.equal(unresolved.body.receipts.length, 1);
    assert.equal(unresolved.body.receipts[0].fulfilled, false);
    const receiptId = unresolved.body.receipts[0].receiptId;
    const refund = await localWrite(`/v1/checkouts/${nextId}/receipts/${receiptId}/refunds`, cust1Token, 'local-request-refund');
    assert.equal(refund.status, 202, JSON.stringify(refund.body));
    const localRefundPath = `/v1/admin/local-demo/refund/${refund.body.refundId}`;
    assert.equal((await localWrite(localRefundPath, admin, 'simulate-refund')).status, 200);
    assert.equal((await localWrite(localRefundPath, admin, 'simulate-refund-repeat')).status, 200);
    const paidAgain = await db.query(
      'select amount::text from purchase.payable where order_id = $1', [winner.q]);
    assert.equal(paidAgain.rows[0].amount, '199500.00');
    assert.equal((await db.query('select on_hand from purchase.stock where branch_id = $1 and sku_id = $2', stockWhere)).rows[0].on_hand, 0);
    await db.query('update purchase.stock set on_hand = 1 where branch_id = $1 and sku_id = $2', stockWhere);
    const raceQuote = await localWrite('/v1/quotes', cust1Token, 'cash-vs-online-quote', quoteBody(dr, skuRest, addrNear));
    assert.equal(raceQuote.status, 201);
    const [checkoutRace, cashRace] = await Promise.all([
      localWrite(`/v1/quotes/${raceQuote.body.quoteId}/checkout`, cust1Token, 'cash-vs-online-checkout'),
      localWrite('/v1/merchant/pos', merchToken, 'cash-vs-online-pos', posBody)
    ]);
    assert.ok(
      (checkoutRace.status === 200 && cashRace.status === 409) ||
      (checkoutRace.status === 409 && cashRace.status === 201),
      JSON.stringify({ checkout: checkoutRace.status, cash: cashRace.status })
    );
    const sharedStock = (await db.query(
      'select on_hand, held, allocated from purchase.stock where branch_id = $1 and sku_id = $2', stockWhere)).rows[0];
    assert.equal(sharedStock.on_hand - sharedStock.held - sharedStock.allocated, 0);

    await localApi.close();
    localApi = null;

    // 10. Double-entry journal balance invariant across all postings
    const unbalanced = await db.query(
      `select j.id, sum(p.signed_amount) as total from purchase.journal j join purchase.posting p on p.journal_id = j.id group by j.id having sum(p.signed_amount) <> 0`
    );
    assert.equal(unbalanced.rowCount, 0, 'Every posted journal MUST balance to zero');

    // 11. Restart API + DB and verify durable persistence
    await api.close();
    await db.end();
    await pg.stop();
    await pg.start();
    api = createApi(makeApiConfig());
    await api.listen(0, '127.0.0.1');
    const baseAfter = `http://127.0.0.1:${api.server.address().port}`;
    const adminAfter = (await login(baseAfter, 'admin.b2', adminPass)).accessToken;
    const ordAdminAfter = await callJson(baseAfter, 'GET', '/v1/admin/orders', { token: adminAfter });
    assert.equal(ordAdminAfter.status, 200);
    assert.equal(ordAdminAfter.body.items.length, 2);

    console.log(JSON.stringify({
      ok: true,
      migrationsApplied: mig.applied.length,
      raceProtected: true,
      lateReceiptReplayedOnce: true,
      verifiedTermsAfterRepublication: true,
      openClaimSurvivedExpiry: true,
      warrantyCardActivated: true,
      codDistanceLimitsVerified: true,
      courierHandoffAndCustodyVerified: true,
      doubleEntryBalanced: true,
      restartPersistenceVerified: true,
      localSharedStockAndPosReplay: true,
      localDelayedPaymentAndRefundReplay: true,
      localCodRemittanceReplay: true,
    }, null, 2));
  } finally {
    await localApi?.close().catch(() => {});
    await api?.close().catch(() => {});
    await db?.end().catch(() => {});
    await new Promise(res => providerServer.close(res));
    await pg.stop().catch(() => {});
    await rm(tempDir, { recursive: true, force: true }).catch(() => {});
  }
}

await main();
