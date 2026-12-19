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
const maxWorkspaceDocument = 512 * 1024;

function merchantWorkspaceRoute(method, pathname) {
  const match = /^\/v1\/merchant\/workspace\/([1-9][0-9]{0,18})\/(settings|documents|employees)(?:\/([0-9a-f-]{36}))?$/.exec(pathname);
  if (!match || BigInt(match[1]) > 9223372036854775807n) return null;
  const [, branch, section, id] = match;
  if (id) return method === 'GET' && section === 'documents' && uuid.test(id) ? { branch, op: 'download', id } : null;
  if (method === 'GET') return { branch, op: section };
  if (method === 'POST' && section === 'settings') return { branch, op: 'save-settings' };
  if (method === 'POST' && section === 'documents') return { branch, op: 'upload' };
  return null;
}

function merchantWorkspacePayload(op, body, id) {
  if (op === 'save-settings') {
    if (Object.keys(body).length !== 3 || typeof body.systemName !== 'string' || typeof body.apiUrl !== 'string' ||
        !Number.isInteger(body.version) || body.version < 0 || body.version >= 2147483647) throw badInput();
    const systemName = body.systemName.trim();
    const apiUrl = body.apiUrl.trim();
    let target;
    try { target = new URL(apiUrl); } catch { throw badInput(); }
    if (!systemName || systemName.length > 120 || apiUrl.length > 500 || target.protocol !== 'https:' ||
        target.username || target.password || target.search || target.hash) throw badInput();
    return { systemName, apiUrl, version: body.version };
  }
  if (op === 'upload') {
    if (Object.keys(body).length !== 2 || typeof body.name !== 'string' ||
        typeof body.content !== 'string' || body.content.length > Math.ceil(maxWorkspaceDocument / 3) * 4) throw badInput();
    const name = body.name.trim();
    const content = Buffer.from(body.content, 'base64');
    if (name.length < 5 || name.length > 140 || !/\.pdf$/i.test(name) || /[\\/:<>|?*\x00-\x1f]/.test(name) ||
        content.length > maxWorkspaceDocument || content.toString('base64') !== body.content ||
        content.subarray(0, 5).toString('ascii') !== '%PDF-') throw badInput();
    return { name, content: body.content, checksum: hash(content) };
  }
  return id ? { id } : {};
}
const guarantorLabels = {
  manufacturer: 'الشركة المصنّعة', agent: 'الوكيل المعتمد', supplier: 'المورد المعتمد', other: 'الجهة المعتمدة',
};
const publicWarranty = ({guarantorName, agreementRef, ...fields}) => ({
  ...fields, guarantorName: guarantorLabels[fields.guarantorKind] ?? 'الجهة المعتمدة',
});

export async function customerWarrantyOrders(client, orders, tokenHash) {
  const cards = orders.flatMap(order => order.warrantyCards ?? []);
  if (!cards.length) return orders;
  const {rows:[{body:details}]} = await client.query(
    'select purchase_api.warranty_details($1,$2::uuid[]) as body',
    [tokenHash, cards.map(card => card.cardId)]
  );
  return orders.map(order => ({
    ...order, warrantyCards: (order.warrantyCards ?? []).map(card => publicWarranty({
      ...card, ...details[card.cardId],
    })),
  }));
}

const acceptance = new Map([
  ['/v1/admin/acceptance/road-distance', ['distance/verify', ['addressId','branchId','roadKm','evidenceRef']]],
  ['/v1/admin/acceptance/offer-evidence', ['offer/verify', ['offerId','merchantRegisteredAt','offerListedAt','completedOrders','evidenceRef'], ['reliabilityPercent','courierRoadKm']]],
  ['/v1/admin/acceptance/warranty-policy', ['warranty/start-policy', ['submissionId','revision','optionIndex','startEvent','serialRequired']]],
  ['/v1/admin/acceptance/warranty-unit', ['warranty/unit', ['cardId','evidenceRef'], ['serialNumber','verifyActivation']]],
  ['/v1/customer/warranty-claims', ['claim/open', ['cardId','description']]],
]);

function validateAcceptance(body, required, optional = []) {
  if (required.some(key => !Object.hasOwn(body,key)) ||
      Object.keys(body).some(key => !required.includes(key) && !optional.includes(key))) throw badInput();
  for (const name of ['addressId','branchId','offerId']) {
    if (name in body && (typeof body[name] !== 'string' || !digits.test(body[name]))) throw badInput();
  }
  for (const name of ['submissionId','cardId']) {
    if (name in body && (typeof body[name] !== 'string' || !uuid.test(body[name]))) throw badInput();
  }
  for (const name of ['evidenceRef','description','serialNumber','merchantRegisteredAt','offerListedAt','startEvent']) {
    if (name in body && typeof body[name] !== 'string') throw badInput();
  }
  for (const name of ['revision','optionIndex','completedOrders']) {
    if (name in body && (!Number.isInteger(body[name]) || body[name] < 0 || body[name] > 2147483647)) throw badInput();
  }
  for (const name of ['roadKm','reliabilityPercent','courierRoadKm']) {
    if (name in body && (typeof body[name] !== 'number' || !Number.isFinite(body[name]) || body[name] < 0)) throw badInput();
  }
  for (const name of ['serialRequired','verifyActivation']) {
    if (name in body && typeof body[name] !== 'boolean') throw badInput();
  }
}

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

export function createDemoRoutes({ gateway, actorPool, configuredLogins, localDemo = false, merchantOnly = false, merchantEnabled = merchantOnly, draftsEnabled = false }) {
  const allowed = new Set(configuredLogins);
  const validNoticeId = id => typeof id === 'string' &&
    /^(?:review|published):[0-9a-f-]{36}:[1-9][0-9]{0,9}$|^(?:paid|cod|pickup|delivered):[1-9][0-9]{0,18}$/.test(id);

  return async function handleDemoRoutes(request, response, { requestId, readBody }) {
    const url = new URL(request.url, 'http://localhost');
    const notices = url.pathname === '/v1/merchant/notifications' && request.method === 'GET';
    const markNotice = url.pathname === '/v1/merchant/notifications/read' && request.method === 'POST';
    const workspace = merchantWorkspaceRoute(request.method, url.pathname);
    const acceptanceRoute = request.method === 'POST' ? acceptance.get(url.pathname) : null;
    const localRead = localDemo && request.method === 'GET' && new Map([
      ['/v1/merchant/pos/products', 'merchant/pos-products'], ['/v1/admin/pos', 'admin/pos-list'],
    ]).get(url.pathname);
    const inventory = /^\/v1\/merchant\/inventory\/([1-9][0-9]{0,17})$/.exec(url.pathname);
    const operations = /^\/v1\/merchant\/operations\/([1-9][0-9]{0,17})$/.exec(url.pathname);
    const execute = /^\/v1\/admin\/drafts\/(A[0-9]{2})\/execute$/.exec(url.pathname);
    const draft = execute || /^\/v1\/admin\/drafts\/(A[0-9]{2})$/.exec(url.pathname);
    const route = draft && ['GET','POST'].includes(request.method)
      ? { mode: request.method === 'POST' ? 'write' : 'read', op: 'admin/draft', params: {} }
      : operations && ['GET','POST'].includes(request.method)
      ? { mode: request.method === 'POST' ? 'write' : 'read', op: 'merchant/operations', params: {} }
      : inventory && ['GET','POST'].includes(request.method)
      ? { mode: request.method === 'POST' ? 'write' : 'read', op: 'merchant/inventory', params: {} }
      : notices ? {mode:'read', op:'merchant/notices', params:{}}
      : markNotice ? {mode:'write', op:'merchant/notice-read', params:{}}
      : workspace ? { mode: request.method === 'POST' ? 'write' : 'read', op: 'merchant/workspace/' + workspace.op, params: {} }
      : localRead ? { mode: 'read', op: localRead, params: {} } : acceptanceRoute
      ? {mode:'write', op:acceptanceRoute[0], params:{}}
      : routeDemo(request.method, url.pathname);
    if (!route) return null;
    // Opting in to merchant tools must never expose the simulation, acceptance or consumer endpoints.
    if (merchantOnly && draft && !draftsEnabled) return null;
    if (merchantOnly && !draft && !merchantEnabled) return null;
    if (merchantOnly && !draft && !workspace && !inventory && !operations && !notices && !markNotice &&
        !['merchant/orders','merchant/pos-list','merchant/batches-list','merchant/pos-create'].includes(route.op)) return null;

    const before = url.searchParams.get('before');
    const unread = url.searchParams.get('unread');
    if (notices) {
      for (const key of url.searchParams.keys())
        if (!['before','unread'].includes(key) || url.searchParams.getAll(key).length !== 1) throw badInput();
      if ((before !== null && !validNoticeId(before)) || (unread !== null && unread !== '1')) throw badInput();
    } else if (url.search) throw badInput();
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

    const raw = await readBody(request, workspace?.op === 'upload' ? 710000 : undefined);
    let body = {};
    if (route.mode === 'write') {
      if (request.headers['content-type']?.split(';')[0].trim().toLowerCase() !== 'application/json') {
        throw badInput();
      }
      try { body = JSON.parse(raw.toString('utf8')); } catch { throw badInput(); }
      if (!body || typeof body !== 'object' || Array.isArray(body)) throw badInput();
      if (merchantOnly && route.op==='merchant/pos-create') {
        if (Object.keys(body).some(k=>!['branchId','title','quantity','unitAmount'].includes(k)) ||
            typeof body.branchId!=='string' || !/^[1-9][0-9]{0,17}$/.test(body.branchId) ||
            typeof body.title!=='string' || !body.title.trim() || body.title.length>200 ||
            !Number.isSafeInteger(body.quantity) || body.quantity<1 || body.quantity>2147483647 ||
            typeof body.unitAmount!=='string' || !/^[0-9]{1,18}([.][0-9]{1,8})?$/.test(body.unitAmount) ||
            !/[1-9]/.test(body.unitAmount)) throw badInput();
      }
      if (acceptanceRoute) validateAcceptance(body, acceptanceRoute[1], acceptanceRoute[2]);
      if (route.op === 'customer/address-create' && Object.keys(body).some(key => !['city','label'].includes(key))) throw badInput();
      if (markNotice && (Object.keys(body).length !== 1 || !Object.hasOwn(body, 'id') ||
          (body.id !== null && !validNoticeId(body.id)))) throw badInput();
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
      if (draft) {
        if (login !== 'mq_demo_admin') throw new AuthError(403, 'ACCESS_DENIED', 'للمسؤول فقط');
        const res = await client.query(execute ? 'select purchase_api.admin_execute($1,$2,$3,$4) as body'
          : 'select purchase_api.admin_draft($1,$2,$3,$4) as body',
          [draft[1], JSON.stringify(body), tokenHash, route.mode === 'write' ? key : null]);
        resultBody = res.rows[0].body;
      } else if (operations) {
        if (route.mode === 'write') {
          const fields = {
            open:['amount'],close:['shift','expected','counts','note'],
            supplier:['name','phone','note','contact','city','address','terms'],customer:['name','phone','note'],
            withdraw:['amount','beneficiary'],'cancel-withdraw':['request'],ready:['order'],
            exchange:['invoice','issue','serial','route','condition','quantity'],claim:['invoice','issue','serial','route','date'],
            return:['batch','quantity','reason','version'],offer:['name','product','price','start','end','channel','sponsor']
          };
          if (typeof body.action!=='string' || !Object.hasOwn(fields,body.action)) throw badInput();
          const keys=fields[body.action];
          if (Object.keys(body).length!==keys.length+1 || keys.some(k=>{
            const value=body[k];
            if (k==='counts') return !value || typeof value!=='object' || Array.isArray(value);
            if (['version','quantity'].includes(k)) return !Number.isSafeInteger(value) || value<1 || value>2147483647;
            if (typeof value!=='string' || value.length>500) return true;
            if (['start','end','date'].includes(k)) return !/^[0-9]{4}-[0-9]{2}-[0-9]{2}$/.test(value);
            if (['batch','invoice','request','shift'].includes(k)) return !/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/.test(value);
            return !value.trim() && !['note','phone','contact','address','city','serial'].includes(k);
          })) throw badInput();
        }
        const res=await client.query('select purchase_api.merchant_operations($1,$2,$3,$4) as body',
          [operations[1],JSON.stringify(body),tokenHash,route.mode==='write'?key:null]);
        resultBody=res.rows[0].body;
        if(route.mode==='write') status=201;
      } else if (inventory) {
        if (localDemo && body.action === 'sell') throw badInput();
        if (route.mode === 'write') {
          const fields = {
            purchase: ['product','supplierName','invoiceRef','quantity','unitCost'],
            assign: ['batch','product'], send: ['batch','destination','quantity','version','reason'],
            sell: ['batch','quantity','unitAmount','version'], count: ['batch','quantity','version','reason'],
            receive: ['request','reason'], reject: ['request','reason'], cancel: ['request','reason'],
            approve: ['request','reason'], dismiss: ['request','reason'],
          };
          if (typeof body.action !== 'string' || !Object.hasOwn(fields, body.action)) throw badInput();
          const expected = fields[body.action];
          if (body.action==='purchase' && Object.hasOwn(body,'serials')) {
            if (!Array.isArray(body.serials) || !body.serials.length || body.serials.length>500 ||
                body.serials.length!==body.quantity || body.serials.some(code=>typeof code!=='string' || !/^[A-Z0-9]{6,32}$/.test(code))) throw badInput();
            expected.push('serials');
          }
          if (Object.keys(body).length !== expected.length + 1 || expected.some(k => k==='serials' ? false :
            ['quantity','version'].includes(k) ? !Number.isSafeInteger(body[k]) || body[k]<0 || body[k]>2147483647
              : typeof body[k] !== 'string' || !body[k].trim() || body[k].length>300)) throw badInput();
        }
        const res = await client.query(body.serials ? 'select purchase_api.register_purchase($1,$2,$3,$4) as body' : 'select purchase_api.inventory($1,$2,$3,$4) as body',
          [inventory[1],JSON.stringify(body),tokenHash,route.mode === 'write' ? key : null]);
        resultBody = res.rows[0].body;
        if (route.mode === 'write') status = 201;
      } else if (workspace) {
        const payload = merchantWorkspacePayload(workspace.op, body, workspace.id);
        const result = await client.query('select purchase_api.merchant_workspace($1,$2,$3,$4) as body',
          [workspace.op, workspace.branch, JSON.stringify(payload), tokenHash]);
        resultBody = result.rows[0].body;
        if (!resultBody) throw new AuthError(404, 'NOT_FOUND', 'الوثيقة غير متاحة');
        if (workspace.op === 'upload') status = 201;
      } else if (notices || markNotice) {
        if (markNotice) {
          const updated = await client.query('select purchase_api.mark_merchant_notices($1,$2) as ok', [tokenHash, data.id]);
          if (!updated.rows[0].ok) throw new AuthError(404, 'NOT_FOUND', 'الإشعار غير متاح');
          resultBody = { read: true };
        } else {
          const list = await client.query('select purchase_api.merchant_notices($1,$2,$3) as body', [tokenHash, unread === '1', before]);
          resultBody = list.rows[0].body;
        }
      } else if (route.mode === 'write') {
        const fp = hash(canonical(data));
        const res = localDemo && route.op === 'merchant/pos-create'
          ? await client.query('select * from purchase_api.local_pos_sell($1::jsonb,$2,$3,$4)',
            [JSON.stringify(data), tokenHash, key, fp])
          : await client.query(
          acceptanceRoute ? 'select * from purchase_api.acceptance_write($1,$2::jsonb,$3,$4,$5)'
            : 'select * from purchase_api.demo_ops_write($1,$2::jsonb,$3,$4,$5)',
          [route.op, JSON.stringify(data), tokenHash, key, fp]
        );
        status = res.rows[0].status;
        resultBody = res.rows[0].body;
      } else {
        const catalogRead = ['customer/catalog', 'customer/media'].includes(route.op);
        const res = localDemo && (localRead || route.op === 'merchant/pos-list')
          ? await client.query('select purchase_api.local_pos_read($1,$2) as body', [route.op, tokenHash])
          : ['merchant/pos-list','merchant/batches-list','merchant/orders'].includes(route.op)
          ? await client.query('select purchase_api.branch_feed($1,$2) as body',[route.op,tokenHash])
          : await client.query(
          catalogRead ? 'select purchase_api.customer_catalog_read($1,$2::jsonb,$3) as body'
            : 'select purchase_api.demo_ops_read($1,$2::jsonb,$3) as body',
          [route.op, JSON.stringify(data), tokenHash]
        );
        resultBody = res.rows[0].body;
        if (route.op === 'customer/catalog') {
          resultBody.items = resultBody.items.map(item => ({
            ...item,
            warrantyOptions: item.warrantyOptions.map(publicWarranty),
          }));
        } else if (route.op === 'customer/orders') {
          resultBody.items = await customerWarrantyOrders(client, resultBody.items, tokenHash);
        } else if (route.op === 'customer/addresses') {
          resultBody.items = resultBody.items.map(({roadDistanceKm, ...address}) => address);
        }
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
      if (execute && error.code === '42501') throw new AuthError(403,'ACCESS_DENIED','صلاحية الترحيل مطلوبة');
      if (execute && error.code === '23505') throw new AuthError(409,'DUPLICATE_DOCUMENT','مرجع مكرر أو فترة متداخلة');
      if (execute && error.code === '40001') throw new AuthError(409,'STALE_DOCUMENT','تغيرت النسخة أو كمية المخزون');
      if (execute && error.message==='INSUFFICIENT_CASH') throw new AuthError(409,'INSUFFICIENT_CASH','رصيد الصندوق غير كاف');
      if (execute && error.message==='MISSING_CONTROL') throw new AuthError(409,'MISSING_CONTROL','أكمل حسابات الرقابة لهذه العملة');
      if (draft && ['22023','22003','23514','23503','22007','22008','22P02'].includes(error.code)) throw badInput();
      if (draft && error.code === '40001') throw new AuthError(409,'STALE_DRAFT','استرجع آخر نسخة قبل الحفظ');
      if (operations && error.code==='23505') throw new AuthError(409,'DUPLICATE_RECORD','السجل موجود بالفعل');
      if (operations && ['SHIFT_CHANGED','EXPLAIN_DIFFERENCE','CASE_PENDING','INSUFFICIENT_FUNDS','OFFER_OVERLAP','STOCK_CHANGED'].includes(error.message))
        throw new AuthError(409,error.message,'راجع الرصيد أو الطلب قبل المتابعة');
      if (operations && ['23502','23514','22P02','22003','22023','22007','22008'].includes(error.code)) throw badInput();
      if ((inventory || operations) && error.code === '42501') throw new AuthError(403, 'ACCESS_DENIED', 'الفرع غير مخول');
      if (inventory && error.code==='23505') throw new AuthError(409,'SERIAL_EXISTS','رقم تسلسلي مسجل من قبل');
      if (inventory && ['23502','23514','22P02','22003','22023'].includes(error.code)) throw badInput();
      if (inventory && ['STOCK_CHANGED','DUPLICATE_INVOICE','COUNT_PENDING'].includes(error.message))
        throw new AuthError(409, error.message, 'راجع حالة الدفعة وأعد التحديث');
      if ((notices || markNotice) && error.code === '42501')
        throw new AuthError(403, 'ACCESS_DENIED', 'الإشعارات متاحة لحساب التاجر المخول');
      if (error.code === 'P0001') {
        if (error.message === 'BRANCH_ARCHIVE_LIMIT')
          throw new AuthError(409, 'BRANCH_ARCHIVE_LIMIT', 'بلغ أرشيف الفرع الحد المسموح من الوثائق');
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
