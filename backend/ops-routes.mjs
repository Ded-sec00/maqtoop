import { createHash } from 'node:crypto';
import { AuthError } from './auth.mjs';
import { checkBackupHealth } from './backup.mjs';

const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const digits = /^[1-9][0-9]{0,18}$/;
const maxInt64 = 9223372036854775807n;
const isoDate = /^\d{4}-\d{2}-\d{2}$/;
const sha256Hex = /^[a-f0-9]{64}$/i;
const idempotencyKeyPattern = /^[A-Za-z0-9:._-]{1,200}$/;
const validScreenPattern = /^A[0-9]{2}$/;
const reportTypes = new Set(['trial_balance', 'account_statement', 'inventory_valuation', 'commerce_ledger']);
const ticketStatuses = new Set(['open', 'in_progress', 'waiting_customer', 'resolved', 'closed']);
const ticketChannels = new Set(['internal', 'in_app', 'phone', 'whatsapp_manual', 'sms_manual']);
const ticketPriorities = new Set(['low', 'normal', 'high', 'urgent']);
const withdrawalStatuses = new Set(['pending', 'rejected', 'cancelled']);
const drillStatuses = new Set(['passed', 'failed']);

const hash = v => createHash('sha256').update(v).digest('hex');

function canonical(v) {
  if (Array.isArray(v)) return '[' + v.map(canonical).join(',') + ']';
  if (v && typeof v === 'object') {
    return '{' + Object.keys(v).sort().map(k => JSON.stringify(k) + ':' + canonical(v[k])).join(',') + '}';
  }
  return JSON.stringify(v);
}

const badInput = () => new AuthError(400, 'INVALID_INPUT', 'بيانات الطلب غير صحيحة');
const validBigint = value => typeof value === 'string' && digits.test(value) && BigInt(value) <= maxInt64;
const validIntRange = (value, min, max) => Number.isInteger(value) && value >= min && value <= max;

function validIsoDate(value) {
  if (typeof value !== 'string' || !isoDate.test(value)) return false;
  const [y, m, d] = value.split('-').map(Number);
  const dt = new Date(Date.UTC(y, m - 1, d));
  return dt.getUTCFullYear() === y && dt.getUTCMonth() === m - 1 && dt.getUTCDate() === d;
}

function readAllowedQuery(searchParams, allowedKeys) {
  const out = {};
  for (const key of searchParams.keys()) {
    if (!allowedKeys.includes(key) || searchParams.getAll(key).length !== 1) throw badInput();
    out[key] = searchParams.get(key);
  }
  return out;
}

function checkAllowedKeys(body, required, optional = []) {
  for (const key of required) {
    if (!Object.hasOwn(body, key)) throw badInput();
  }
  for (const key of Object.keys(body)) {
    if (!required.includes(key) && !optional.includes(key)) throw badInput();
  }
}

function matchRoute(method, url) {
  const p = url.pathname;
  if (!p.startsWith('/v1/admin/ops/')) return null;

  if (p === '/v1/admin/ops/permissions') {
    if (method === 'GET') {
      const q = readAllowedQuery(url.searchParams, ['accountId']);
      if ('accountId' in q && !uuid.test(q.accountId)) throw badInput();
      return { mode: 'read', op: 'permissions/list', params: 'accountId' in q ? { accountId: q.accountId.toLowerCase() } : {} };
    }
    if (method === 'POST') {
      if (url.search) throw badInput();
      return {
        mode: 'write',
        op: 'permissions/set',
        prepare(body) {
          checkAllowedKeys(body, ['accountId', 'screen', 'action', 'reason']);
          if (typeof body.accountId !== 'string' || !uuid.test(body.accountId) ||
              typeof body.screen !== 'string' || !validScreenPattern.test(body.screen) ||
              (body.action !== 'grant' && body.action !== 'revoke') ||
              typeof body.reason !== 'string') throw badInput();
          const reason = body.reason.trim();
          if (reason.length < 1 || reason.length > 500) throw badInput();
          const accountId = body.accountId.toLowerCase();
          return {
            resource: 'permissions',
            data: { accountId, screen: body.screen, action: body.action, reason },
          };
        },
      };
    }
    return null;
  }

  if (p === '/v1/admin/ops/preferences') {
    if (method === 'GET') {
      if (url.search) throw badInput();
      return { mode: 'read', op: 'preferences/get', params: {} };
    }
    if (method === 'POST') {
      if (url.search) throw badInput();
      return {
        mode: 'write',
        op: 'preferences/save',
        prepare(body) {
          checkAllowedKeys(body, ['fontSize', 'pageSize'], ['expectedRevision']);
          if (!validIntRange(body.fontSize, 12, 24) || !validIntRange(body.pageSize, 5, 100)) throw badInput();
          const data = { fontSize: body.fontSize, pageSize: body.pageSize };
          if (Object.hasOwn(body, 'expectedRevision')) {
            if (!validIntRange(body.expectedRevision, 0, 2147483647)) throw badInput();
            data.expectedRevision = body.expectedRevision;
          }
          return { resource: 'self', data };
        },
      };
    }
    return null;
  }

  if (p === '/v1/admin/ops/reports' && method === 'GET') {
    const q = readAllowedQuery(url.searchParams, ['reportType', 'account', 'currency', 'from', 'to']);
    if (!q.reportType || !reportTypes.has(q.reportType)) throw badInput();
    const params = { reportType: q.reportType };
    if ('account' in q && q.account.trim() !== '') {
      const acct = q.account.trim();
      if (!/^[A-Za-z0-9_-]{1,32}$/.test(acct) || acct === '-') throw badInput();
      params.account = acct;
    }
    if ('currency' in q && q.currency.trim() !== '') {
      const cur = q.currency.trim();
      if (!/^[A-Z]{3}$/.test(cur)) throw badInput();
      params.currency = cur;
    }
    if ('from' in q && q.from.trim() !== '') {
      const from = q.from.trim();
      if (!validIsoDate(from)) throw badInput();
      params.from = from;
    }
    if ('to' in q && q.to.trim() !== '') {
      const to = q.to.trim();
      if (!validIsoDate(to)) throw badInput();
      params.to = to;
    }
    if (params.from && params.to && params.to < params.from) throw badInput();
    if (params.reportType === 'account_statement' && !params.account) throw badInput();
    return { mode: 'read', op: 'reports/run', params };
  }

  if (p === '/v1/admin/ops/sku-mappings') {
    if (method === 'GET') {
      const q = readAllowedQuery(url.searchParams, ['merchantId', 'branchId']);
      const params = {};
      if ('merchantId' in q) {
        if (!validBigint(q.merchantId)) throw badInput();
        params.merchantId = q.merchantId;
      }
      if ('branchId' in q) {
        if (!validBigint(q.branchId)) throw badInput();
        params.branchId = q.branchId;
      }
      return { mode: 'read', op: 'sku-mappings/list', params };
    }
    if (method === 'POST') {
      if (url.search) throw badInput();
      return {
        mode: 'write',
        op: 'sku-mappings/save',
        prepare(body) {
          checkAllowedKeys(body, ['branchId', 'sourceSystem', 'externalCode', 'skuId', 'active', 'expectedVersion']);
          if (!validBigint(body.branchId) || !validBigint(body.skuId) ||
              typeof body.sourceSystem !== 'string' || typeof body.externalCode !== 'string' ||
              typeof body.active !== 'boolean' || !validIntRange(body.expectedVersion, 0, 2147483647)) {
            throw badInput();
          }
          const sourceSystem = body.sourceSystem.trim();
          const externalCode = body.externalCode.trim();
          if (sourceSystem.length < 1 || sourceSystem.length > 100 ||
              externalCode.length < 1 || externalCode.length > 120) {
            throw badInput();
          }
          return {
            resource: 'sku-mappings',
            data: {
              branchId: body.branchId,
              sourceSystem,
              externalCode,
              skuId: body.skuId,
              active: body.active,
              expectedVersion: body.expectedVersion,
            },
          };
        },
      };
    }
    return null;
  }

  if (p === '/v1/admin/ops/tickets') {
    if (method === 'GET') {
      const q = readAllowedQuery(url.searchParams, ['status', 'ticketId']);
      const params = {};
      if ('status' in q) {
        if (!ticketStatuses.has(q.status)) throw badInput();
        params.status = q.status;
      }
      if ('ticketId' in q) {
        if (!validBigint(q.ticketId)) throw badInput();
        params.ticketId = q.ticketId;
      }
      return { mode: 'read', op: 'tickets/list', params };
    }
    if (method === 'POST') {
      if (url.search) throw badInput();
      return {
        mode: 'write',
        op: 'tickets/create',
        prepare(body) {
          checkAllowedKeys(body, ['issueKind', 'channel', 'priority', 'summary'], ['action', 'orderId', 'claimId']);
          if (Object.hasOwn(body, 'action') && body.action !== 'create') throw badInput();
          if (typeof body.issueKind !== 'string' || !ticketChannels.has(body.channel) ||
              !ticketPriorities.has(body.priority) || typeof body.summary !== 'string') {
            throw badInput();
          }
          const issueKind = body.issueKind.trim();
          const summary = body.summary.trim();
          if (issueKind.length < 1 || issueKind.length > 120 || summary.length < 1 || summary.length > 2000) {
            throw badInput();
          }
          const data = {
            action: 'create',
            issueKind,
            channel: body.channel,
            priority: body.priority,
            summary,
          };
          if (Object.hasOwn(body, 'orderId') && body.orderId !== null && body.orderId !== '') {
            if (!validBigint(body.orderId)) throw badInput();
            data.orderId = body.orderId;
          }
          if (Object.hasOwn(body, 'claimId') && body.claimId !== null && body.claimId !== '') {
            if (typeof body.claimId !== 'string' || !uuid.test(body.claimId)) throw badInput();
            data.claimId = body.claimId.toLowerCase();
          }
          return { resource: 'new', data };
        },
      };
    }
    return null;
  }

  const followupMatch = /^\/v1\/admin\/ops\/tickets\/([1-9][0-9]{0,18})\/followup$/.exec(p);
  if (followupMatch && method === 'POST') {
    if (url.search || !validBigint(followupMatch[1])) throw badInput();
    const ticketId = followupMatch[1];
    return {
      mode: 'write',
      op: 'tickets/followup',
      prepare(body) {
        checkAllowedKeys(
          body,
          ['expectedVersion'],
          ['action', 'status', 'assignedAccountId', 'internalNote', 'customerMessageDraft']
        );
        if (Object.hasOwn(body, 'action') && body.action !== 'followup') throw badInput();
        if (!validIntRange(body.expectedVersion, 1, 2147483647)) throw badInput();
        const data = {
          action: 'followup',
          ticketId,
          expectedVersion: body.expectedVersion,
        };
        if (Object.hasOwn(body, 'status') && body.status !== null && body.status !== '') {
          if (typeof body.status !== 'string' || !ticketStatuses.has(body.status)) throw badInput();
          data.status = body.status;
        }
        if (Object.hasOwn(body, 'assignedAccountId')) {
          if (body.assignedAccountId === null || body.assignedAccountId === '') {
            data.assignedAccountId = null;
          } else if (typeof body.assignedAccountId === 'string' && uuid.test(body.assignedAccountId)) {
            data.assignedAccountId = body.assignedAccountId.toLowerCase();
          } else {
            throw badInput();
          }
        }
        if (Object.hasOwn(body, 'internalNote') && body.internalNote !== null) {
          if (typeof body.internalNote !== 'string' || body.internalNote.trim().length > 2000) throw badInput();
          data.internalNote = body.internalNote.trim();
        }
        if (Object.hasOwn(body, 'customerMessageDraft') && body.customerMessageDraft !== null) {
          if (typeof body.customerMessageDraft !== 'string' || body.customerMessageDraft.trim().length > 2000) throw badInput();
          data.customerMessageDraft = body.customerMessageDraft.trim();
        }
        return { resource: ticketId, data };
      },
    };
  }

  if (p === '/v1/admin/ops/withdrawals' && method === 'GET') {
    const q = readAllowedQuery(url.searchParams, ['branchId', 'status']);
    const params = {};
    if ('branchId' in q) {
      if (!validBigint(q.branchId)) throw badInput();
      params.branchId = q.branchId;
    }
    if ('status' in q) {
      if (!withdrawalStatuses.has(q.status)) throw badInput();
      params.status = q.status;
    }
    return { mode: 'read', op: 'withdrawals/list', params };
  }

  const withdrawalReviewMatch = /^\/v1\/admin\/ops\/withdrawals\/([^/]+)\/review$/.exec(p);
  if (withdrawalReviewMatch && method === 'POST') {
    if (url.search || !uuid.test(withdrawalReviewMatch[1])) throw badInput();
    const requestId = withdrawalReviewMatch[1].toLowerCase();
    return {
      mode: 'write',
      op: 'withdrawals/review',
      prepare(body) {
        checkAllowedKeys(body, ['action'], ['note']);
        if (typeof body.action !== 'string' || !['approve_manual', 'reject', 'execute_payout'].includes(body.action)) {
          throw badInput();
        }
        let note = '';
        if (Object.hasOwn(body, 'note') && body.note !== null) {
          if (typeof body.note !== 'string' || body.note.trim().length > 500) throw badInput();
          note = body.note.trim();
        }
        if (body.action !== 'execute_payout' && note.length < 1) throw badInput();
        return {
          resource: requestId,
          data: { action: body.action, requestId, note },
        };
      },
    };
  }

  if (p === '/v1/admin/ops/restore-drills') {
    if (method === 'GET') {
      if (url.search) throw badInput();
      return { mode: 'read', op: 'restore-drills/list', params: {}, withBackupHealth: true };
    }
    if (method === 'POST') {
      if (url.search) throw badInput();
      return {
        mode: 'write',
        op: 'restore-drills/record',
        prepare(body) {
          if (body.action === 'trigger_live_restore') {
            checkAllowedKeys(body, ['action']);
            return { resource: 'restore-drills', data: { action: 'trigger_live_restore' } };
          }
          checkAllowedKeys(
            body,
            ['action', 'backupRef', 'environment', 'filesStatus', 'reconciliationStatus', 'notes'],
            ['rpoMinutes', 'rtoSeconds', 'manifestSha256']
          );
          if (body.action !== 'record_drill' ||
              typeof body.backupRef !== 'string' ||
              typeof body.environment !== 'string' ||
              !drillStatuses.has(body.filesStatus) ||
              !drillStatuses.has(body.reconciliationStatus) ||
              typeof body.notes !== 'string') {
            throw badInput();
          }
          const backupRef = body.backupRef.trim();
          const environment = body.environment.trim();
          const notes = body.notes.trim();
          if (backupRef.length < 1 || backupRef.length > 200 ||
              environment.length < 1 || environment.length > 120 ||
              notes.length < 1 || notes.length > 2000) {
            throw badInput();
          }
          const data = {
            action: 'record_drill',
            backupRef,
            environment,
            filesStatus: body.filesStatus,
            reconciliationStatus: body.reconciliationStatus,
            notes,
          };
          if (Object.hasOwn(body, 'rpoMinutes') && body.rpoMinutes !== null) {
            if (!validIntRange(body.rpoMinutes, 0, 2147483647)) throw badInput();
            data.rpoMinutes = body.rpoMinutes;
          }
          if (Object.hasOwn(body, 'rtoSeconds') && body.rtoSeconds !== null) {
            if (!validIntRange(body.rtoSeconds, 0, 2147483647)) throw badInput();
            data.rtoSeconds = body.rtoSeconds;
          }
          if (Object.hasOwn(body, 'manifestSha256') && body.manifestSha256 !== null && body.manifestSha256 !== '') {
            if (typeof body.manifestSha256 !== 'string' || !sha256Hex.test(body.manifestSha256.trim())) throw badInput();
            data.manifestSha256 = body.manifestSha256.trim().toLowerCase();
          }
          return { resource: 'restore-drills', data };
        },
      };
    }
    return null;
  }

  const screenReadMatch = /^\/v1\/admin\/ops\/screens\/(A[0-9]{2})$/.exec(p);
  if (screenReadMatch && method === 'GET') {
    if (url.search) throw badInput();
    return { mode: 'read', op: 'screens/read', params: { screen: screenReadMatch[1] } };
  }

  const screenExecMatch = /^\/v1\/admin\/ops\/screens\/(A[0-9]{2})\/execute$/.exec(p);
  if (screenExecMatch && method === 'POST') {
    if (url.search) throw badInput();
    const screen = screenExecMatch[1];
    return {
      mode: 'write',
      op: 'screens/execute-locked',
      prepare(body) {
        if (Object.hasOwn(body, 'screen') && body.screen !== screen) throw badInput();
        return { resource: screen, data: { ...body, screen } };
      },
    };
  }

  return null;
}

function mapOpsError(error) {
  if (error instanceof AuthError) return error;
  if (error?.code === '28000') return new AuthError(401, 'INVALID_SESSION', 'الجلسة غير صالحة');
  if (error?.code === '42501') return new AuthError(403, 'ACCESS_DENIED', 'لا تملك صلاحية تنفيذ هذه العملية');
  if (error?.code === 'P0002') return new AuthError(404, 'NOT_FOUND', 'السجل المطلوب غير موجود');
  if (error?.code === '23505') return new AuthError(409, 'DUPLICATE_DOCUMENT', 'هذا السجل مسجل بالفعل');
  if (error?.code === '40001') return new AuthError(409, 'STALE_DOCUMENT', 'تغيرت بيانات السجل، حدّث الصفحة ثم أعد المحاولة');
  if (['22023', '22003', '22007', '22008', '22P02', '23502', '23503', '23514'].includes(error?.code)) return badInput();
  if (error?.code === 'P0001') {
    if (error.message === 'IDEMPOTENCY_KEY_REUSED') {
      return new AuthError(409, 'IDEMPOTENCY_KEY_REUSED', 'استُخدم مفتاح الطلب ببيانات مختلفة');
    }
    if (error.message === 'SELF_LOCKOUT') {
      return new AuthError(409, 'SELF_LOCKOUT', 'لا يمكن سحب صلاحية إدارة الأدوار من آخر مسؤول فعّال يملك A82');
    }
    if (error.message === 'TARGET_NOT_ADMIN') {
      return new AuthError(409, 'TARGET_NOT_ADMIN', 'إدارة صلاحيات الإدارة متاحة لحسابات الإدارة فقط');
    }
    if (error.message === 'ACCOUNT_INACTIVE') {
      return new AuthError(409, 'ACCOUNT_INACTIVE', 'لا يمكن منح صلاحية لحساب معطّل');
    }
    if (error.message === 'CATALOG_STATE_CONFLICT') {
      return new AuthError(409, 'CATALOG_STATE_CONFLICT', 'الحالة الحالية للسجل تمنع التعديل');
    }
    if (typeof error.message === 'string' && error.message.startsWith('FEATURE_LOCKED:')) {
      const reason = error.message.slice('FEATURE_LOCKED:'.length).trim();
      return new AuthError(409, 'FEATURE_LOCKED', reason || 'هذا الإجراء معطل بانتظار اعتماد المتطلبات أو عقود المزودين');
    }
  }
  return error;
}

export function createOpsRoutes({ gateway, actorPool, configuredLogins, testHooks }) {
  const allowed = new Set(configuredLogins);

  return async function handleOpsRoutes(request, response, { requestId, readBody }) {
    const url = new URL(request.url, 'http://localhost');
    const route = matchRoute(request.method, url);
    if (!route) return null;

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
    if (login !== 'mq_demo_admin') {
      throw new AuthError(403, 'ACCESS_DENIED', 'هذه العمليات متاحة لحساب الإدارة فقط');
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

    const key = request.headers['idempotency-key'];
    if (route.mode === 'write' && (typeof key !== 'string' || !idempotencyKeyPattern.test(key))) {
      throw new AuthError(400, 'INVALID_IDEMPOTENCY_KEY', 'مفتاح الطلب مطلوب وبصيغة صحيحة');
    }

    const prepared = route.mode === 'write' ? route.prepare(body) : null;
    const client = await actorPool(login).connect();
    let tx = false;
    try {
      await client.query('begin');
      tx = true;
      let status = 200;
      let resultBody;

      if (route.mode === 'write') {
        const fingerprint = hash(canonical(prepared.data));
        const res = await client.query(
          'select status, body from purchase_api.admin_ops_write($1,$2,$3::jsonb,$4,$5,$6)',
          [route.op, prepared.resource, JSON.stringify(prepared.data), tokenHash, key, fingerprint]
        );
        status = res.rows[0].status;
        resultBody = res.rows[0].body;
      } else {
        const res = await client.query(
          'select purchase_api.admin_ops_read($1,$2::jsonb,$3) as body',
          [route.op, JSON.stringify(route.params), tokenHash]
        );
        resultBody = res.rows[0].body;
      }

      await client.query('commit');
      tx = false;

      if (route.withBackupHealth && resultBody && typeof resultBody === 'object') {
        const backupManifestPath = process.env.MAQTOOP_BACKUP_MANIFEST?.trim();
        const walArchiveDir = process.env.MAQTOOP_WAL_ARCHIVE_DIR?.trim();
        if (backupManifestPath && walArchiveDir) {
          const health = await checkBackupHealth({ walArchiveDir, backupManifestPath });
          resultBody = { ...resultBody, backupHealth: { configured: true, ...health } };
        } else {
          resultBody = { ...resultBody, backupHealth: { configured: false, healthy: null, alerts: [] } };
        }
      }

      if (!response.destroyed) {
        response.writeHead(status, {
          'cache-control': 'no-store',
          'content-type': 'application/json; charset=utf-8',
          'x-request-id': requestId,
          'x-content-type-options': 'nosniff',
        });
        response.end(JSON.stringify(resultBody));
      }
      return { operation: 'ops/' + route.op, status };
    } catch (error) {
      if (tx) await client.query('rollback').catch(() => {});
      testHooks?.onError?.(error);
      throw mapOpsError(error);
    } finally {
      client.release();
    }
  };
}
