import assert from 'node:assert/strict';
import { createHash, randomBytes, randomUUID } from 'node:crypto';
import { copyFile, mkdir, mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { hashPassword } from '../../backend/auth.mjs';
import { runMigrations } from '../../backend/migrate.mjs';
import { provisionRoles } from '../../backend/role-provision.mjs';
import { createApi } from '../../backend/server.mjs';
import { verifyPosting } from '../release/verify-admin-posting.mjs';

const repoRoot = fileURLToPath(new URL('../../', import.meta.url));
const requireFp = createRequire(path.join(repoRoot, 'db/first_purchase/package.json'));
const requireBackend = createRequire(path.join(repoRoot, 'backend/package.json'));
const EmbeddedPostgres = requireFp('embedded-postgres').default;
const pg = requireFp('pg');
const sharp = requireBackend('sharp');

const secret = () => randomBytes(32).toString('base64url');
const sha256 = value => createHash('sha256').update(value).digest('hex');

async function getFreePort() {
  const server = net.createServer();
  await new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(0, '127.0.0.1', resolve);
  });
  const port = server.address().port;
  await new Promise(resolve => server.close(resolve));
  return port;
}

async function setupServerOnDb(port, database, roles, ownerClient) {
  const serviceToken = secret();
  await ownerClient.query(`delete from purchase_api.http_session where login = 'mq_service'`);
  await ownerClient.query(
    `insert into purchase_api.http_session(token_hash, login, expires_at)
     values ($1, 'mq_service', clock_timestamp() + interval '1 day')`,
    [sha256(serviceToken)]
  );
  const credentials = role => ({ user: role, password: roles[role] });
  const poolNames = ['mq_gateway', 'mq_demo_admin', 'mq_demo_merchant', 'mq_demo_customer', 'mq_demo_courier', 'mq_service'];
  const api = createApi({
    database: { host: '127.0.0.1', port, database },
    gateway: credentials('mq_gateway'),
    actors: Object.fromEntries(poolNames.slice(1).map(role => [role, credentials(role)])),
    serviceLogin: 'mq_service',
    serviceToken,
    provider: { baseUrl: 'https://sandbox-disabled.invalid', webhookSecret: secret() },
    catalog: { enabled: true, demo: true },
    localDesktopDemo: true,
    workerIntervalMs: 1000,
    audit: () => {},
    testHooks: {
      onError: e => {
        if (!['28000', '42501', 'P0002', '40001', '23505', '22023', 'P0001'].includes(e?.code)) {
          console.error('OPS_TEST_ERR:', e?.code, e?.message, e?.detail, e?.where);
        }
      },
    },
  });
  try {
    const address = await api.listen({ host: '127.0.0.1', port: 0 });
    return { api, apiUrl: `http://127.0.0.1:${address.port}` };
  } catch (error) {
    await api.close().catch(() => {});
    throw error;
  }
}

async function jsonReq(baseUrl, pathname, { method = 'GET', token, body, key = randomUUID() } = {}) {
  const headers = {};
  if (token) headers.authorization = `Bearer ${token}`;
  if (body !== undefined) {
    headers['content-type'] = 'application/json';
    headers['idempotency-key'] = key;
  }
  const response = await fetch(`${baseUrl}${pathname}`, {
    method,
    headers,
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });
  const text = await response.text();
  return { status: response.status, data: text ? JSON.parse(text) : null };
}

async function login(baseUrl, loginName, password) {
  const res = await jsonReq(baseUrl, '/v1/auth/login', {
    method: 'POST',
    body: { loginName, password },
  });
  assert.equal(res.status, 200, JSON.stringify(res));
  return res.data.accessToken;
}

test('029 migration upgrade from 026 + full /v1/admin/ops/*, merchant desktop fixes, warranty retry & approval flows', { timeout: 120000 }, async () => {
  const pgPort = await getFreePort();
  const clusterDir = await mkdtemp(path.join(os.tmpdir(), 'maqtoop-ops-test-'));
  const pgPass = randomBytes(24).toString('hex');
  const postgres = new EmbeddedPostgres({
    databaseDir: path.join(clusterDir, 'data'),
    port: pgPort,
    user: 'maqtoop_local_owner',
    password: pgPass,
    initdbFlags: ['--encoding=UTF8', '--locale=C'],
    postgresFlags: ['-c', 'listen_addresses=127.0.0.1'],
    autoRehydrateSymlinks: true,
    onLog: () => {},
    onError: () => {},
  });

  const poolNames = ['mq_gateway', 'mq_demo_admin', 'mq_demo_merchant', 'mq_demo_customer', 'mq_demo_courier', 'mq_service'];
  const roles = Object.fromEntries(poolNames.map(r => [r, secret()]));

  let started = false;
  try {
    await postgres.initialise();
    await postgres.start();
    started = true;

    const dbName = 'maqtoop_ops_upgrade';
    await postgres.createDatabase(dbName);
    const owner = new pg.Client({ host: '127.0.0.1', port: pgPort, database: dbName, user: 'maqtoop_local_owner', password: pgPass });
    owner.on('error', () => {});
    await owner.connect();

    let api;
    let apiUrl;
    try {
      // 1. Simulate upgrading an existing 026 database -> 028.
      const stage026 = path.join(clusterDir, 'stage-026');
      await mkdir(path.join(stage026, 'db/migrations'), { recursive: true });
      const fullManifest = JSON.parse(await readFile(path.join(repoRoot, 'db/migrations/manifest.json'), 'utf8'));
      const migrations026 = fullManifest.migrations.filter(m => Number(m.version) <= 26);
      assert.equal(migrations026.length, 26);
      for (const m of migrations026) {
        const dest = path.join(stage026, m.path);
        await mkdir(path.dirname(dest), { recursive: true });
        await copyFile(path.join(repoRoot, m.path), dest);
      }
      await writeFile(path.join(stage026, 'db/migrations/manifest.json'), JSON.stringify({ migrations: migrations026 }, null, 2));

      const res026 = await runMigrations(owner, { root: stage026 });
      assert.equal(res026.applied.length, 26);
      await provisionRoles(owner, dbName, roles, { localDemo: true });

      const admin1Login = 'ops-admin-one';
      const admin1Pass = 'StrongAdminOnePass123!';
      await owner.query(`insert into purchase_api.principal(login, actor, active, pool_login, display_name)
         values ('maqtoop_local_first_admin', 'admin', true, 'mq_demo_admin', $1)`, [admin1Login]);
      const admin1AccountId = (await owner.query(`insert into purchase_api.account(login_name, principal_login, password_hash)
         values ($1, 'maqtoop_local_first_admin', $2) returning id`, [admin1Login, await hashPassword(admin1Pass)])).rows[0].id;
      await owner.query(`insert into admin_ops.permission(actor, screen) select $1, unnest($2::text[])`,
        [admin1AccountId, ['A10', 'A23', 'A24', 'A54', 'A55', 'A61', 'A69', 'A70', 'A75', 'A78', 'A79']]);

      const upgraded = await runMigrations(owner, { root: repoRoot });
      assert.equal(upgraded.total, 29);
      assert.deepEqual(upgraded.applied.map(m => m.version), ['027','028','029']);
      await provisionRoles(owner, dbName, roles, { localDemo: true });

      // Idempotency + tamper rejection checks
      const resIdem = await runMigrations(owner, { root: repoRoot });
      assert.equal(resIdem.applied.length, 0);
      const stageTamper = path.join(clusterDir, 'stage-tamper');
      await mkdir(path.join(stageTamper, 'db/migrations'), { recursive: true });
      for (const m of fullManifest.migrations) {
        const dest = path.join(stageTamper, m.path);
        await mkdir(path.dirname(dest), { recursive: true });
        await copyFile(path.join(repoRoot, m.path), dest);
      }
      await writeFile(path.join(stageTamper, 'db/migrations/manifest.json'), JSON.stringify(fullManifest, null, 2));
      await writeFile(path.join(stageTamper, 'db/migrations/027_admin_ops_completion.sql'), 'select 1;\n');
      await assert.rejects(runMigrations(owner, { root: stageTamper }), /checksum mismatch/i);

      ({ api, apiUrl } = await setupServerOnDb(pgPort, dbName, roles, owner));
      const admin1Token = await login(apiUrl, admin1Login, admin1Pass);

      // Provision merchant, branch, accounts (merchant, admin2, customer, courier)
      const createKey = randomUUID();
      const merchantContact = { name:'متجر مقطوب للاختبار',phone:'+967777123456',city:'تعز',agreementStatus:'pending' };
      const createContact=(body,key=randomUUID())=>jsonReq(apiUrl,'/v1/admin/merchants',{
        method:'POST', token:admin1Token, body, key
      });
      for (const invalid of [{phone:'123'}, {phone:'bad'}, {city:'   '}, {agreementStatus:'approved'}, {phone:null}]) {
        assert.equal((await createContact({...merchantContact,...invalid})).status,400);
      }
      const mCreate = await createContact(merchantContact,createKey);
      assert.equal(mCreate.status, 201, JSON.stringify(mCreate));
      const merchantId = mCreate.data.merchantId;
      assert.equal((await createContact(merchantContact,createKey)).data.merchantId,merchantId);
      assert.equal((await createContact({...merchantContact,city:'عدن'},createKey)).status,409);
      const merchants = await jsonReq(apiUrl,'/v1/admin/catalog/merchants',{token:admin1Token});
      const contacts=merchants.data.items.filter(item=>item.merchantName===merchantContact.name);
      assert.equal(contacts.length,1);
      for(const field of ['phone','city','agreementStatus'])assert.equal(contacts[0][field],merchantContact[field]);

      const bCreate = await jsonReq(apiUrl, `/v1/admin/merchants/${merchantId}/branches`, {
        method: 'POST', token: admin1Token, body: { name: 'فرع صنعاء الرئيسي', isRestaurant: false },
      });
      assert.equal(bCreate.status, 201, JSON.stringify(bCreate));
      const branchId = bCreate.data.branchId;

      // Regression test for #24/#25: GET /v1/admin/catalog/merchants/:id/branches must work both WITH and WITHOUT catalog.branch_profile!
      const bareBranchId = String((await owner.query(
        `insert into purchase.branch(id, merchant_id) values (nextval('purchase.branch_id_seq'), $1) returning id`, [merchantId]
      )).rows[0].id);
      const adminBranches = await jsonReq(apiUrl, `/v1/admin/catalog/merchants/${merchantId}/branches`, { token: admin1Token });
      assert.equal(adminBranches.status, 200, JSON.stringify(adminBranches));
      const withProfile = adminBranches.data.items.find(x => x.branchId === branchId);
      const withoutProfile = adminBranches.data.items.find(x => x.branchId === bareBranchId);
      assert.equal(withProfile?.displayName, 'فرع صنعاء الرئيسي');
      assert.equal(withoutProfile?.displayName, `الفرع ${bareBranchId}`);
      assert.equal(withoutProfile?.city, 'Sanaa');

      const idMerchant = await jsonReq(apiUrl, '/v1/admin/identities', {
        method: 'POST', token: admin1Token, body: { actor: 'merchant', displayName: 'تاجر الاختبار', merchantId },
      });
      assert.equal(idMerchant.status, 201, JSON.stringify(idMerchant));
      const merchantLogin = 'ops-merchant-1';
      const merchantPass = 'StrongMerchantPass123!';
      const accMerchant = await jsonReq(apiUrl, '/v1/accounts', {
        method: 'POST', token: admin1Token, body: { identityId: idMerchant.data.identityId, loginName: merchantLogin, password: merchantPass },
      });
      assert.equal(accMerchant.status, 201);
      const grantBranch = await jsonReq(apiUrl, `/v1/admin/accounts/${accMerchant.data.id}/branches/${branchId}/grant`, {
        method: 'POST', token: admin1Token, body: { expectedVersion: 0, reason: 'تفويض فرع الاختبار' },
      });
      assert.equal(grantBranch.status, 200);

      const idAdmin2 = await jsonReq(apiUrl, '/v1/admin/identities', {
        method: 'POST', token: admin1Token, body: { actor: 'admin', displayName: 'مشرف العمليات الثاني' },
      });
      assert.equal(idAdmin2.status, 201);
      const admin2Login = 'ops-admin-two';
      const admin2Pass = 'StrongAdminTwoPass123!';
      const accAdmin2 = await jsonReq(apiUrl, '/v1/accounts', {
        method: 'POST', token: admin1Token, body: { identityId: idAdmin2.data.identityId, loginName: admin2Login, password: admin2Pass },
      });
      assert.equal(accAdmin2.status, 201);
      const admin2AccountId = accAdmin2.data.id;

      const idCustomer = await jsonReq(apiUrl, '/v1/admin/identities', {
        method: 'POST', token: admin1Token, body: { actor: 'customer', displayName: 'عميل التجربة' },
      });
      assert.equal(idCustomer.status, 201);
      const customerLogin = 'ops-cust-1';
      const customerPass = 'StrongCustPass123!';
      assert.equal((await jsonReq(apiUrl, '/v1/accounts', {
        method: 'POST', token: admin1Token, body: { identityId: idCustomer.data.identityId, loginName: customerLogin, password: customerPass },
      })).status, 201);

      const idCourier = await jsonReq(apiUrl, '/v1/admin/identities', {
        method: 'POST', token: admin1Token, body: { actor: 'courier', displayName: 'مندوب صنعاء' },
      });
      assert.equal(idCourier.status, 201);
      const courierLogin = 'ops-cour-1';
      const courierPass = 'StrongCourPass123!';
      assert.equal((await jsonReq(apiUrl, '/v1/accounts', {
        method: 'POST', token: admin1Token, body: { identityId: idCourier.data.identityId, loginName: courierLogin, password: courierPass },
      })).status, 201);

      const merchantToken = await login(apiUrl, merchantLogin, merchantPass);
      const admin2Token = await login(apiUrl, admin2Login, admin2Pass);
      const customerToken = await login(apiUrl, customerLogin, customerPass);
      const courierToken = await login(apiUrl, courierLogin, courierPass);

      // Run verifyPosting() verbatim — ensures original 11 screens & 16 YER receipts still pass on 027!
      const postingResult = await verifyPosting(owner, {
        apiUrl, adminLogin: admin1Login, adminPassword: admin1Pass, merchantLogin, merchantPassword: merchantPass,
      });
      assert.equal(postingResult.ledgerVerified, true);

      // Verify localDesktopDemo allows workspace/notifications while keeping gift-cards blocked!
      const forbiddenContact=await jsonReq(apiUrl,'/v1/admin/catalog/merchants',{token:merchantToken});
      assert.equal(forbiddenContact.status,403);
      assert.ok(!JSON.stringify(forbiddenContact.data).includes(merchantContact.phone));
      const blockedGift = await jsonReq(apiUrl, '/v1/gift-cards', { method: 'POST', token: merchantToken, body: { amount: 100 } });
      assert.equal(blockedGift.status, 403);
      assert.equal(blockedGift.data.code, 'DEMO_OPERATION_DISABLED');

      const wsSettingsGet = await jsonReq(apiUrl, `/v1/merchant/workspace/${branchId}/settings`, { token: merchantToken });
      assert.equal(wsSettingsGet.status, 200);
      const wsSettingsSave = await jsonReq(apiUrl, `/v1/merchant/workspace/${branchId}/settings`, {
        method: 'POST', token: merchantToken,
        body: { systemName: 'نظام المحاسبة', apiUrl: 'https://erp.example.com/sync', version: wsSettingsGet.data.version },
      });
      assert.equal(wsSettingsSave.status, 200);

      const wsDocSave = await jsonReq(apiUrl, `/v1/merchant/workspace/${branchId}/documents`, {
        method: 'POST', token: merchantToken,
        body: { name: 'trade-license.pdf', content: Buffer.from('%PDF-1.4\n%%EOF\n', 'ascii').toString('base64') },
      });
      assert.equal(wsDocSave.status, 201);

      // Full catalog -> warranty -> start-policy retry safety -> publish -> state=approved -> order -> POS invoice
      const pngBytes = await sharp({ create: { width: 32, height: 32, channels: 3, background: { r: 230, g: 0, b: 34 } } }).png().toBuffer();
      const mediaRes = await fetch(`${apiUrl}/v1/merchant/catalog/media`, {
        method: 'POST',
        headers: { authorization: `Bearer ${merchantToken}`, 'content-type': 'image/png', 'x-catalog-branch-id': branchId, 'idempotency-key': randomUUID() },
        body: pngBytes,
      });
      assert.equal(mediaRes.status, 201);
      const { assetId } = await mediaRes.json();

      const draftCreate = await jsonReq(apiUrl, '/v1/merchant/catalog/submissions', {
        method: 'POST', token: merchantToken,
        body: {
          branchId, category: 'phone', condition: 'new',
          brand: 'TestBrand', model: 'ProX', storageGb: 256, ramGb: 8, color: 'أسود',
          suggestedTitle: 'هاتف اختباري احترافي', description: 'جهاز بضمان الوكيل المعتمد',
          supplyAmount: '200000', currency: 'YER', initialQuantity: 5, proposedWarranty: 'ضمان سنة كاملة',
          warrantyOptions: [{
            duration: 12, unit: 'month', coverage: 'عيوب المصنع', exclusions: 'الكسر',
            guarantorKind: 'agent', guarantorName: 'الوكيل', claimProcedure: 'عبر التطبيق',
            startTerms: 'عند التسليم', replacementTerms: 'يكمل المدة',
          }],
          mediaAssetIds: [assetId],
        },
      });
      assert.equal(draftCreate.status, 201, JSON.stringify(draftCreate));
      let sub = draftCreate.data;

      const submitted = await jsonReq(apiUrl, `/v1/merchant/catalog/submissions/${sub.id}/submit`, {
        method: 'POST', token: merchantToken, body: { expectedVersion: sub.version },
      });
      assert.equal(submitted.status, 200);
      sub = submitted.data;

      const skuRes = await jsonReq(apiUrl, '/v1/admin/catalog/skus', {
        method: 'POST', token: admin1Token, body: { name: 'هاتف اختباري 256 جيجا' },
      });
      assert.equal(skuRes.status, 201);
      const skuId = skuRes.data.skuId;

      const offerRes = await jsonReq(apiUrl, '/v1/admin/catalog/offers', {
        method: 'POST', token: admin1Token,
        body: { branchId, skuId, onHand: 5, supplyAmount: '200000', commissionRate: '0.05' },
      });
      assert.equal(offerRes.status, 201);
      const offerId = offerRes.data.offerId;

      sub = (await jsonReq(apiUrl, `/v1/admin/catalog/submissions/${sub.id}/product-link`, {
        method: 'POST', token: admin1Token, body: { expectedVersion: sub.version, expectedRevision: sub.revision, skuId },
      })).data;
      sub = (await jsonReq(apiUrl, `/v1/admin/catalog/submissions/${sub.id}/warranty-approvals`, {
        method: 'POST', token: admin1Token,
        body: { expectedVersion: sub.version, expectedRevision: sub.revision, optionIndex: 0, saleAmount: '220000', agreementRef: 'AGR-TEST-1' },
      })).data;
      sub = (await jsonReq(apiUrl, `/v1/admin/catalog/submissions/${sub.id}/warranty-commitments`, {
        method: 'POST', token: admin1Token,
        body: { expectedVersion: sub.version, expectedRevision: sub.revision, optionIndex: 0, offerId, merchantId, agreementRef: 'AGR-TEST-1' },
      })).data;

      // Start-policy retry safety + conflict detection
      assert.equal((await jsonReq(apiUrl, '/v1/admin/acceptance/warranty-policy', {
        method: 'POST', token: admin1Token,
        body: { submissionId: sub.id, revision: sub.revision, optionIndex: 0, startEvent: 'delivery', serialRequired: false },
      })).status, 201);
      assert.equal((await jsonReq(apiUrl, '/v1/admin/acceptance/warranty-policy', {
        method: 'POST', token: admin1Token,
        body: { submissionId: sub.id, revision: sub.revision, optionIndex: 0, startEvent: 'delivery', serialRequired: false },
      })).status, 201);
      const spConflict = await jsonReq(apiUrl, '/v1/admin/acceptance/warranty-policy', {
        method: 'POST', token: admin1Token,
        body: { submissionId: sub.id, revision: sub.revision, optionIndex: 0, startEvent: 'verified_activation', serialRequired: false },
      });
      assert.equal(spConflict.status, 409);
      assert.equal(spConflict.data.code, 'CATALOG_STATE_CONFLICT');

      const pubRes = await jsonReq(apiUrl, `/v1/admin/catalog/submissions/${sub.id}/publish`, {
        method: 'POST', token: admin1Token, body: { expectedVersion: sub.version, expectedRevision: sub.revision },
      });
      assert.equal(pubRes.status, 200, JSON.stringify(pubRes));

      // Notification read in localDesktopDemo succeeds after admin publish!
      const noticesRes = await jsonReq(apiUrl, '/v1/merchant/notifications?unread=1', { token: merchantToken });
      assert.equal(noticesRes.status, 200);
      assert.ok(noticesRes.data.items.length >= 1);
      const noticeRead = await jsonReq(apiUrl, '/v1/merchant/notifications/read', {
        method: 'POST', token: merchantToken, body: { id: noticesRes.data.items[0].id },
      });
      assert.equal(noticeRead.status, 200);
      assert.equal(noticeRead.data.read, true);

      const approvedList = await jsonReq(apiUrl, '/v1/admin/catalog/submissions?state=approved', { token: admin1Token });
      assert.equal(approvedList.status, 200);
      assert.equal(approvedList.data.items.length, 1);
      assert.equal(approvedList.data.items[0].published, true);

      const offerDate = new Date(Date.now() - 3 * 86400000).toISOString();
      assert.equal((await jsonReq(apiUrl, '/v1/admin/acceptance/offer-evidence', {
        method: 'POST', token: admin1Token,
        body: {
          offerId, merchantRegisteredAt: offerDate, offerListedAt: offerDate,
          completedOrders: 10, reliabilityPercent: 98, courierRoadKm: 2, evidenceRef: `ev-${offerId}`,
        },
      })).status, 201);

      // Customer prepaid order -> simulated payment -> courier handoffs -> merchant funds & YER ledger populated!
      const custAddrs = await jsonReq(apiUrl, '/v1/customer/addresses', { token: customerToken });
      const addrId = custAddrs.data.items[0].addressId;
      const quoteRes = await jsonReq(apiUrl, '/v1/quotes', {
        method: 'POST', token: customerToken,
        body: { skuId, quantity: 1, deliveryAddressId: addrId, optionIndex: 0, paymentMethod: 'prepaid', submissionId: sub.id, publishedRevision: pubRes.data.revision },
      });
      assert.equal(quoteRes.status, 201, JSON.stringify(quoteRes));
      const quoteId = quoteRes.data.quoteId;

      assert.equal((await jsonReq(apiUrl, `/v1/quotes/${quoteId}/checkout`, { method: 'POST', token: customerToken, body: {} })).status, 200);
      const payAttempt = await jsonReq(apiUrl, `/v1/checkouts/${quoteId}/payment-attempts`, { method: 'POST', token: customerToken, body: {} });
      assert.equal(payAttempt.status, 202);
      await api.runWorkerOnce();
      assert.equal((await jsonReq(apiUrl, `/v1/admin/local-demo/payment/${payAttempt.data.attemptId}`, { method: 'POST', token: admin1Token, body: {} })).status, 200);

      const custOrdersPre = await jsonReq(apiUrl, '/v1/orders', { token: customerToken });
      const cardId = custOrdersPre.data.items[0].warrantyCards[0].cardId;
      const unitRes = await jsonReq(apiUrl, '/v1/admin/acceptance/warranty-unit', {
        method: 'POST', token: admin1Token,
        body: { cardId, serialNumber: 'OPS-TEST-0001', evidenceRef: 'OPS-UNIT-1' },
      });
      assert.equal(unitRes.status, 201, JSON.stringify(unitRes));

      const assignRes = await jsonReq(apiUrl, `/v1/admin/orders/${quoteId}/assign-courier`, {
        method: 'POST', token: admin1Token, body: { courierLogin },
      });
      assert.equal(assignRes.status, 200);
      assert.equal((await jsonReq(apiUrl, `/v1/courier/orders/${quoteId}/handoffs`, {
        method: 'POST', token: courierToken, body: { kind: 'pickup', proofToken: assignRes.data.pickupCode },
      })).status, 200);
      assert.equal((await jsonReq(apiUrl, `/v1/courier/orders/${quoteId}/handoffs`, {
        method: 'POST', token: courierToken, body: { kind: 'delivered', proofToken: assignRes.data.deliveryCode },
      })).status, 200);

      const claimRes = await jsonReq(apiUrl, '/v1/customer/warranty-claims', {
        method: 'POST', token: customerToken, body: { cardId, description: 'اختبار مطالبة الضمان للعميل' },
      });
      assert.equal(claimRes.status, 201, JSON.stringify(claimRes));
      const claimId = claimRes.data.claimId;

      // Local POS sale -> verify enriched invoice fields!
      const shiftOpen = await jsonReq(apiUrl, `/v1/merchant/operations/${branchId}`, {
        method: 'POST', token: merchantToken, body: { action: 'open', amount: '500' },
      });
      assert.equal(shiftOpen.status, 201);
      const posSale = await jsonReq(apiUrl, '/v1/merchant/pos', {
        method: 'POST', token: merchantToken, body: { branchId, submissionId: sub.id, optionIndex: 0, quantity: 1 },
      });
      assert.equal(posSale.status, 201, JSON.stringify(posSale));
      assert.equal(posSale.data.skuId, skuId);
      assert.ok(posSale.data.branchName);
      assert.ok(posSale.data.cashier);
      assert.ok(posSale.data.cashShift);

      const adminPosList = await jsonReq(apiUrl, '/v1/admin/pos', { token: admin1Token });
      assert.equal(adminPosList.status, 200);
      assert.equal(adminPosList.data.items[0].skuId, skuId);

      // --- A82 Permissions (RBAC + Self-lockout + Permanent Revoke + AuthZ) ---
      assert.equal((await jsonReq(apiUrl, '/v1/admin/ops/permissions')).status, 401);
      assert.equal((await jsonReq(apiUrl, '/v1/admin/ops/permissions', { token: merchantToken })).status, 403);
      assert.equal((await jsonReq(apiUrl, '/v1/admin/ops/permissions', { token: admin2Token })).status, 403);

      const permList1 = await jsonReq(apiUrl, '/v1/admin/ops/permissions', { token: admin1Token });
      assert.equal(permList1.status, 200);
      assert.equal(permList1.data.screens.length, 79);

      const nonAdminGrant = await jsonReq(apiUrl, '/v1/admin/ops/permissions', {
        method: 'POST', token: admin1Token,
        body: { accountId: accMerchant.data.id, screen: 'A77', action: 'grant', reason: 'غير مسؤول' },
      });
      assert.equal(nonAdminGrant.status, 409);
      assert.equal(nonAdminGrant.data.code, 'TARGET_NOT_ADMIN');

      const lockoutRes = await jsonReq(apiUrl, '/v1/admin/ops/permissions', {
        method: 'POST', token: admin1Token,
        body: { accountId: admin1AccountId, screen: 'A82', action: 'revoke', reason: 'اختبار القفل' },
      });
      assert.equal(lockoutRes.status, 409);
      assert.equal(lockoutRes.data.code, 'SELF_LOCKOUT');

      for (const scr of ['A82', 'A77', 'A59', 'A18', 'A65', 'A74', 'A50', 'A86', 'A64', 'A05']) {
        assert.equal((await jsonReq(apiUrl, '/v1/admin/ops/permissions', {
          method: 'POST', token: admin1Token,
          body: { accountId: admin2AccountId, screen: scr, action: 'grant', reason: `منح ${scr}` },
        })).status, 200);
      }

      const idemKey = 'perm-idem-key-1';
      assert.equal((await jsonReq(apiUrl, '/v1/admin/ops/permissions', {
        method: 'POST', token: admin1Token, key: idemKey,
        body: { accountId: admin2AccountId, screen: 'A58', action: 'grant', reason: 'منح' },
      })).status, 200);
      const reused = await jsonReq(apiUrl, '/v1/admin/ops/permissions', {
        method: 'POST', token: admin1Token, key: idemKey,
        body: { accountId: admin2AccountId, screen: 'A16', action: 'grant', reason: 'مختلف' },
      });
      assert.equal(reused.status, 409);
      assert.equal(reused.data.code, 'IDEMPOTENCY_KEY_REUSED');

      // Revoke bootstrap A82 -> permanent deny even before/after restart!
      assert.equal((await jsonReq(apiUrl, '/v1/admin/ops/permissions', {
        method: 'POST', token: admin1Token,
        body: { accountId: admin1AccountId, screen: 'A82', action: 'revoke', reason: 'تسليم الصلاحية' },
      })).status, 200);
      assert.equal((await jsonReq(apiUrl, '/v1/admin/ops/permissions', { token: admin1Token })).status, 403);
      assert.equal((await jsonReq(apiUrl, '/v1/admin/ops/permissions', { token: admin2Token })).status, 200);

      // --- A32 User Preferences ---
      const pref0 = await jsonReq(apiUrl, '/v1/admin/ops/preferences', { token: admin1Token });
      assert.equal(pref0.status, 200);
      assert.equal(pref0.data.revision, 0);
      const pref1 = await jsonReq(apiUrl, '/v1/admin/ops/preferences', {
        method: 'POST', token: admin1Token, body: { fontSize: 18, pageSize: 25, expectedRevision: 0 },
      });
      assert.equal(pref1.status, 200);
      assert.equal(pref1.data.revision, 1);
      const prefStale = await jsonReq(apiUrl, '/v1/admin/ops/preferences', {
        method: 'POST', token: admin1Token, body: { fontSize: 16, pageSize: 15, expectedRevision: 0 },
      });
      assert.equal(prefStale.status, 409);
      assert.equal(prefStale.data.code, 'STALE_DOCUMENT');

      // --- A77 Scoped Financial Reports ---
      assert.equal((await jsonReq(apiUrl, '/v1/admin/ops/reports?reportType=trial_balance', { token: admin1Token })).status, 403);
      assert.equal((await jsonReq(apiUrl, '/v1/admin/ops/reports?reportType=trial_balance&from=2026-05-10&to=2026-05-01', { token: admin2Token })).status, 400);

      const tb = await jsonReq(apiUrl, '/v1/admin/ops/reports?reportType=trial_balance&currency=YER', { token: admin2Token });
      assert.equal(tb.status, 200);
      assert.equal(tb.data.totals.balanced, true);
      assert.deepEqual(Object.fromEntries(tb.data.rows.map(r => [r.code, Number(r.closingNet)])),
        { INV: 1100, DIFF: 100, CASH: 600, AP: -900, EQ: -1000, BANK: 100 });

      const stmt = await jsonReq(apiUrl, '/v1/admin/ops/reports?reportType=account_statement&account=CASH&currency=YER', { token: admin2Token });
      assert.equal(stmt.status, 200);
      assert.equal(Number(stmt.data.totals.closingBalance), 600);

      const invVal = await jsonReq(apiUrl, '/v1/admin/ops/reports?reportType=inventory_valuation&currency=YER', { token: admin2Token });
      assert.equal(invVal.status, 200);
      assert.equal(invVal.data.totals.totalUnits, 11);

      const commLedger = await jsonReq(apiUrl, '/v1/admin/ops/reports?reportType=commerce_ledger', { token: admin2Token });
      assert.equal(commLedger.status, 200);
      assert.equal(commLedger.data.totals.balanced, true);
      assert.ok(commLedger.data.rows.length > 0);

      // --- A59 SKU Mappings + Duplicate + Concurrency ---
      const mapCreate = await jsonReq(apiUrl, '/v1/admin/ops/sku-mappings', {
        method: 'POST', token: admin2Token,
        body: { branchId, sourceSystem: 'Odoo-POS', externalCode: 'EXT-900', skuId, active: true, expectedVersion: 0 },
      });
      assert.equal(mapCreate.status, 201);
      assert.equal((await jsonReq(apiUrl, '/v1/admin/ops/sku-mappings', {
        method: 'POST', token: admin2Token,
        body: { branchId, sourceSystem: 'Odoo-POS', externalCode: 'EXT-900', skuId, active: true, expectedVersion: 0 },
      })).status, 409);

      const [mA, mB] = await Promise.all([
        jsonReq(apiUrl, '/v1/admin/ops/sku-mappings', {
          method: 'POST', token: admin2Token,
          body: { branchId, sourceSystem: 'Odoo-POS', externalCode: 'EXT-900', skuId, active: false, expectedVersion: 1 },
        }),
        jsonReq(apiUrl, '/v1/admin/ops/sku-mappings', {
          method: 'POST', token: admin2Token,
          body: { branchId, sourceSystem: 'Odoo-POS', externalCode: 'EXT-900', skuId, active: true, expectedVersion: 1 },
        }),
      ]);
      assert.deepEqual([mA.status, mB.status].sort(), [200, 409]);

      // --- A18/A65 Support Tickets & Follow-ups (including warrantyClaims!) ---
      const tktCreate = await jsonReq(apiUrl, '/v1/admin/ops/tickets', {
        method: 'POST', token: admin2Token,
        body: { issueKind: 'ضمان جهاز', channel: 'phone', priority: 'high', summary: 'متابعة مطالبة ضمان', claimId },
      });
      assert.equal(tktCreate.status, 201);
      const tktFollow = await jsonReq(apiUrl, `/v1/admin/ops/tickets/${tktCreate.data.id}/followup`, {
        method: 'POST', token: admin2Token,
        body: {
          expectedVersion: 1, status: 'waiting_customer', assignedAccountId: admin2AccountId,
          internalNote: 'تم الفحص', customerMessageDraft: 'سنوافيك بالرد',
        },
      });
      assert.equal(tktFollow.status, 200);
      assert.equal(tktFollow.data.version, 2);

      const tktList = await jsonReq(apiUrl, `/v1/admin/ops/tickets?ticketId=${tktCreate.data.id}`, { token: admin2Token });
      assert.equal(tktList.status, 200);
      assert.equal(tktList.data.externalMessagingEnabled, false);
      assert.equal(tktList.data.items[0].notes.length, 2);
      assert.equal(tktList.data.warrantyClaims.length, 1);

      // --- A74 Withdrawals Review ---
      const wdCreate = await jsonReq(apiUrl, `/v1/merchant/operations/${branchId}`, {
        method: 'POST', token: merchantToken, body: { action: 'withdraw', amount: '100', beneficiary: 'بنك اليمن الدولي' },
      });
      assert.equal(wdCreate.status, 201, JSON.stringify(wdCreate));

      const wdList = await jsonReq(apiUrl, `/v1/admin/ops/withdrawals?branchId=${branchId}&status=pending`, { token: admin2Token });
      assert.equal(wdList.status, 200);
      assert.equal(wdList.data.externalPayoutEnabled, false);
      assert.equal(wdList.data.items.length, 1);
      const reqId = wdList.data.items[0].requestId;

      const wdLocked = await jsonReq(apiUrl, `/v1/admin/ops/withdrawals/${reqId}/review`, {
        method: 'POST', token: admin2Token, body: { action: 'execute_payout' },
      });
      assert.equal(wdLocked.status, 409);
      assert.equal(wdLocked.data.code, 'FEATURE_LOCKED');

      const wdReject = await jsonReq(apiUrl, `/v1/admin/ops/withdrawals/${reqId}/review`, {
        method: 'POST', token: admin2Token, body: { action: 'reject', note: 'رفض لعدم مطابقة الحساب' },
      });
      assert.equal(wdReject.status, 200);
      assert.equal(wdReject.data.requestStatus, 'rejected');

      // --- A50/A86 Restore Drills + Backup Health ---
      const walDir = path.join(clusterDir, 'wal-archive');
      const manifestFile = path.join(clusterDir, 'backup-manifest.json');
      await mkdir(walDir, { recursive: true });
      await writeFile(path.join(walDir, '000000010000000000000001'), 'wal');
      await writeFile(manifestFile, JSON.stringify({ createdAt: new Date().toISOString() }));
      process.env.MAQTOOP_WAL_ARCHIVE_DIR = walDir;
      process.env.MAQTOOP_BACKUP_MANIFEST = manifestFile;
      try {
        const liveLocked = await jsonReq(apiUrl, '/v1/admin/ops/restore-drills', {
          method: 'POST', token: admin2Token, body: { action: 'trigger_live_restore' },
        });
        assert.equal(liveLocked.status, 409);
        assert.equal(liveLocked.data.code, 'FEATURE_LOCKED');

        assert.equal((await jsonReq(apiUrl, '/v1/admin/ops/restore-drills', {
          method: 'POST', token: admin2Token,
          body: {
            action: 'record_drill', backupRef: 'BKP-2026-12-19', environment: 'isolated-win11',
            filesStatus: 'passed', reconciliationStatus: 'passed', rpoMinutes: 3, rtoSeconds: 30,
            manifestSha256: 'b'.repeat(64), notes: 'اختبار استعادة ناجح',
          },
        })).status, 201);

        const drills = await jsonReq(apiUrl, '/v1/admin/ops/restore-drills', { token: admin2Token });
        assert.equal(drills.status, 200);
        assert.equal(drills.data.drills.length, 1);
        assert.equal(drills.data.backupHealth.configured, true);
        assert.equal(drills.data.backupHealth.healthy, true);
      } finally {
        delete process.env.MAQTOOP_WAL_ARCHIVE_DIR;
        delete process.env.MAQTOOP_BACKUP_MANIFEST;
      }

      // --- Remaining / Partial / Locked screens (A64 read, A05 409 FEATURE_LOCKED, A19 403, A99 404) ---
      const a64Read = await jsonReq(apiUrl, '/v1/admin/ops/screens/A64', { token: admin2Token });
      assert.equal(a64Read.status, 200);
      assert.equal(a64Read.data.executable, false);
      assert.equal(a64Read.data.mode, 'partial_acceptance');
      assert.ok(a64Read.data.branches.length >= 1);

      const a05Locked = await jsonReq(apiUrl, '/v1/admin/ops/screens/A05/execute', {
        method: 'POST', token: admin2Token, body: { confirm: true },
      });
      assert.equal(a05Locked.status, 409);
      assert.equal(a05Locked.data.code, 'FEATURE_LOCKED');

      assert.equal((await jsonReq(apiUrl, '/v1/admin/ops/screens/A19', { token: admin2Token })).status, 403);
      assert.equal((await jsonReq(apiUrl, '/v1/admin/ops/screens/A99', { token: admin2Token })).status, 404);

      // Restart API server -> confirm revoked A82 & data persist
      await api.close();
      ({ api, apiUrl } = await setupServerOnDb(pgPort, dbName, roles, owner));
      const admin1ReToken = await login(apiUrl, admin1Login, admin1Pass);
      assert.equal((await jsonReq(apiUrl, '/v1/admin/ops/permissions', { token: admin1ReToken })).status, 403);
    } finally {
      if (api) await api.close().catch(() => {});
      await owner.end().catch(() => {});
    }
  } finally {
    if (started) await postgres.stop().catch(() => {});
    await rm(clusterDir, { recursive: true, force: true }).catch(() => {});
  }
});
