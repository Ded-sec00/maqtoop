import { createHash } from 'node:crypto';
import { AuthError } from './auth.mjs';

const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const digits = /^[1-9][0-9]{0,18}$/;
const hash = v => createHash('sha256').update(v).digest('hex');

function canonical(v) {
  if (Array.isArray(v)) return '[' + v.map(canonical).join(',') + ']';
  if (v && typeof v === 'object') {
    return '{' + Object.keys(v).sort().map(k => JSON.stringify(k) + ':' + canonical(v[k])).join(',') + '}';
  }
  return JSON.stringify(v);
}

const badInput = () => new AuthError(400, 'INVALID_INPUT', 'بيانات الطلب غير صحيحة');

function routeDemo(method, pathname) {
  const routes = [
    ['GET', /^\/v1\/catalog\/handsets$/, 'read', 'customer/catalog', () => ({})],
    ['GET', /^\/v1\/catalog\/handsets\/([^/]+)\/media\/([^/]+)$/, 'read', 'customer/media', m => {
      if (!digits.test(m[1]) || !uuid.test(m[2])) throw badInput();
      return { skuId: m[1], assetId: m[2] };
    }],
    ['GET', /^\/v1\/customer\/addresses$/, 'read', 'customer/addresses', () => ({})],
    ['POST', /^\/v1\/customer\/addresses$/, 'write', 'customer/address-create', () => ({})],
    ['GET', /^\/v1\/orders$/, 'read', 'customer/orders', () => ({})],
    ['POST', /^\/v1\/checkouts\/([^/]+)\/confirm-cod$/, 'write', 'checkout/confirm-cod', m => {
      if (!digits.test(m[1])) throw badInput();
      return { id: m[1] };
    }],
    ['POST', /^\/v1\/orders\/([^/]+)\/tips$/, 'write', 'customer/tip', m => {
      if (!digits.test(m[1])) throw badInput();
      return { orderId: m[1] };
    }],
    ['GET', /^\/v1\/courier\/orders$/, 'read', 'courier/orders', () => ({})],
    ['GET', /^\/v1\/merchant\/orders$/, 'read', 'merchant/orders', () => ({})],
    ['GET', /^\/v1\/merchant\/pos$/, 'read', 'merchant/pos-list', () => ({})],
    ['POST', /^\/v1\/merchant\/pos$/, 'write', 'merchant/pos-create', () => ({})],
    ['GET', /^\/v1\/merchant\/batches$/, 'read', 'merchant/batches-list', () => ({})],
    ['POST', /^\/v1\/merchant\/batches$/, 'write', 'merchant/batch-create', () => ({})],
    ['GET', /^\/v1\/admin\/orders$/, 'read', 'admin/orders', () => ({})],
    ['GET', /^\/v1\/admin\/couriers$/, 'read', 'admin/couriers', () => ({})],
    ['POST', /^\/v1\/admin\/orders\/([^/]+)\/assign-courier$/, 'write', 'admin/assign-courier', m => {
      if (!digits.test(m[1])) throw badInput();
      return { orderId: m[1] };
    }],
    ['GET', /^\/v1\/gift-cards$/, 'read', 'gift-cards/list', () => ({})],
    ['POST', /^\/v1\/gift-cards$/, 'write', 'gift-cards/create', () => ({})],
    ['GET', /^\/v1\/messages$/, 'read', 'messages/list', () => ({})],
    ['POST', /^\/v1\/messages$/, 'write', 'messages/send', () => ({})],
  ];
  for (const [m, re, mode, op, paramsFn] of routes) {
    if (method !== m) continue;
    const match = pathname.match(re);
    if (!match) continue;
    return { mode, op, params: paramsFn(match) };
  }
  return null;
}

export function createDemoRoutes({ gateway, actorPool, configuredLogins }) {
  const allowed = new Set(configuredLogins);

  return async function handleDemoRoutes(request, response, { requestId, readBody }) {
    const url = new URL(request.url, 'http://localhost');
    const route = routeDemo(request.method, url.pathname);
    if (!route) return null;

    if (url.search) throw badInput();
    const auth = request.headers.authorization;
    if (typeof auth !== 'string' || !/^Bearer [A-Za-z0-9_-]{20,256}$/.test(auth)) {
      throw new AuthError(401, 'INVALID_SESSION', 'الجلسة غير صالحة');
    }
    const tokenHash = hash(auth.slice(7));
    const authRow = await gateway.query('select purchase_api.authenticate($1) as login', [tokenHash]);
    const login = authRow.rows[0]?.login;
    if (!login || !allowed.has(login)) {
      throw new AuthError(401, 'INVALID_SESSION', 'الجلسة غير صالحة');
    }

    const raw = await readBody(request);
    let body = {};
    if (route.mode === 'write') {
      if (request.headers['content-type']?.split(';')[0].trim().toLowerCase() !== 'application/json') {
        throw badInput();
      }
      try { body = JSON.parse(raw.toString('utf8')); } catch { throw badInput(); }
      if (!body || typeof body !== 'object' || Array.isArray(body)) throw badInput();
    } else if (raw.length) {
      throw badInput();
    }

    const data = { ...body, ...route.params };
    const key = request.headers['idempotency-key'];
    if (route.mode === 'write' && (typeof key !== 'string' || !/^[A-Za-z0-9:._-]{1,200}$/.test(key))) {
      throw new AuthError(400, 'INVALID_IDEMPOTENCY_KEY', 'مفتاح الطلب مطلوب وبصيغة صحيحة');
    }

    const client = await actorPool(login).connect();
    let tx = false;
    try {
      await client.query('begin');
      tx = true;
      let status = 200;
      let resultBody;
      if (route.mode === 'write') {
        const fp = hash(canonical(data));
        const res = await client.query(
          'select * from purchase_api.demo_ops_write($1,$2::jsonb,$3,$4,$5)',
          [route.op, JSON.stringify(data), tokenHash, key, fp]
        );
        status = res.rows[0].status;
        resultBody = res.rows[0].body;
      } else {
        const res = await client.query(
          'select purchase_api.demo_ops_read($1,$2::jsonb,$3) as body',
          [route.op, JSON.stringify(data), tokenHash]
        );
        resultBody = res.rows[0].body;
      }
      await client.query('commit');
      tx = false;

      if (!response.destroyed) {
        const headers = {
          'cache-control': 'no-store',
          'x-request-id': requestId,
          'x-content-type-options': 'nosniff',
        };
        if (route.op === 'customer/media') {
          response.writeHead(200, {
            ...headers,
            'content-type': resultBody.contentType,
            'content-disposition': 'inline; filename="catalog-image"',
          });
          response.end(Buffer.from(resultBody.bytes, 'base64'));
        } else {
          response.writeHead(status, { ...headers, 'content-type': 'application/json; charset=utf-8' });
          response.end(JSON.stringify(resultBody));
        }
      }
      return { operation: 'demo/' + route.op, status };
    } catch (error) {
      if (tx) await client.query('rollback').catch(() => {});
      if (error.code === 'P0001') {
        if (error.message === 'DELIVERY_OUT_OF_RANGE') {
          throw new AuthError(409, 'DELIVERY_OUT_OF_RANGE', 'الموقع خارج نطاق التوصيل المعتمد في صنعاء (٥ كم أو ٨ كم بموافقة العمليات)');
        }
        if (['HOLD_EXPIRED', 'OUT_OF_STOCK', 'IDEMPOTENCY_KEY_REUSED', 'CATALOG_VERSION_CONFLICT', 'CATALOG_STATE_CONFLICT'].includes(error.message)) {
          throw new AuthError(409, error.message, 'تعذر إتمام الطلب بالحالة الحالية');
        }
      }
      throw error;
    } finally {
      client.release();
    }
  };
}
