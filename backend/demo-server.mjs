// Standalone Maqtoop Client Demo HTTP + PostgreSQL Server launcher.
// Reads database connection, actor role credentials, and webhook secret from
// environment variables or a private JSON file strictly outside the Git repository.
import { createHash, randomBytes } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { createRequire } from 'node:module';
import { createApi } from './server.mjs';
import { runMigrations } from './migrate.mjs';
import { provisionRoles } from './role-provision.mjs';

const root = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '..');
const requirePg = createRequire(path.join(root, 'db/first_purchase/package.json'));
const { Client } = requirePg('pg');

const sha = v => createHash('sha256').update(v).digest('hex');

async function loadConfig() {
  const cfgPath = process.env.MAQTOOP_DEMO_CONFIG;
  let fileCfg = {};
  if (cfgPath) {
    const resolved = path.resolve(cfgPath);
    const rel = path.relative(root, resolved);
    if (!rel.startsWith('..' + path.sep) && !path.isAbsolute(rel)) {
      throw new Error('MAQTOOP_DEMO_CONFIG must be outside the public Git repository');
    }
    fileCfg = JSON.parse(await readFile(resolved, 'utf8'));
  }

  const dbHost = process.env.PGHOST || fileCfg.dbHost || '127.0.0.1';
  const dbPort = Number(process.env.PGPORT || fileCfg.dbPort || 5432);
  const database = process.env.PGDATABASE || fileCfg.database || 'maqtoop_demo';
  const adminUser = process.env.PGUSER || fileCfg.dbOwnerUser;
  const adminPassword = process.env.PGPASSWORD || fileCfg.dbOwnerPassword;
  if (!adminUser || !adminPassword) {
    throw new Error('Database owner credentials (PGUSER/PGPASSWORD or private config) are required');
  }

  const roles = fileCfg.roles || {
    mq_gateway: process.env.MAQTOOP_PW_GATEWAY,
    mq_demo_admin: process.env.MAQTOOP_PW_ADMIN,
    mq_demo_merchant: process.env.MAQTOOP_PW_MERCHANT,
    mq_demo_customer: process.env.MAQTOOP_PW_CUSTOMER,
    mq_demo_courier: process.env.MAQTOOP_PW_COURIER,
    mq_service: process.env.MAQTOOP_PW_SERVICE,
  };
  for (const [role, pw] of Object.entries(roles)) {
    if (typeof pw !== 'string' || pw.length < 16) {
      throw new Error(`Role password >= 16 chars required for ${role}`);
    }
  }

  return {
    dbHost,
    dbPort,
    database,
    adminUser,
    adminPassword,
    roles,
    listenHost: process.env.MAQTOOP_HOST || fileCfg.listenHost || '127.0.0.1',
    listenPort: Number(process.env.MAQTOOP_PORT || fileCfg.listenPort || 3000),
    webhookSecret: process.env.MAQTOOP_WEBHOOK_SECRET || fileCfg.webhookSecret || randomBytes(24).toString('base64url'),
    providerBaseUrl: process.env.MAQTOOP_PROVIDER_URL || fileCfg.providerBaseUrl || 'https://sandbox-disabled.invalid',
    serviceToken: process.env.MAQTOOP_SERVICE_TOKEN || fileCfg.serviceToken || randomBytes(32).toString('base64url'),
  };
}

const cfg = await loadConfig();
const adminClient = new Client({
  host: cfg.dbHost, port: cfg.dbPort, database: cfg.database,
  user: cfg.adminUser, password: cfg.adminPassword,
});
await adminClient.connect();
const mig = await runMigrations(adminClient, { root });
await provisionRoles(adminClient, cfg.database, cfg.roles);
await adminClient.query(
  `insert into purchase_api.http_session(token_hash, login, expires_at)
   values ($1, 'mq_service', clock_timestamp() + interval '30 days')
   on conflict (token_hash) do update set expires_at = excluded.expires_at, revoked = false`,
  [sha(cfg.serviceToken)]
);
await adminClient.end();

const api = createApi({
  database: { host: cfg.dbHost, port: cfg.dbPort, database: cfg.database },
  gateway: { user: 'mq_gateway', password: cfg.roles.mq_gateway },
  serviceLogin: 'mq_service',
  serviceToken: cfg.serviceToken,
  provider: { baseUrl: cfg.providerBaseUrl, webhookSecret: cfg.webhookSecret },
  catalog: { enabled: true, demo: true },
  actors: {
    mq_demo_admin: { user: 'mq_demo_admin', password: cfg.roles.mq_demo_admin },
    mq_demo_merchant: { user: 'mq_demo_merchant', password: cfg.roles.mq_demo_merchant },
    mq_demo_customer: { user: 'mq_demo_customer', password: cfg.roles.mq_demo_customer },
    mq_demo_courier: { user: 'mq_demo_courier', password: cfg.roles.mq_demo_courier },
    mq_service: { user: 'mq_service', password: cfg.roles.mq_service },
  },
});

await api.listen(cfg.listenPort, cfg.listenHost);
console.log(JSON.stringify({
  status: 'READY',
  listenHost: cfg.listenHost,
  listenPort: api.server.address().port,
  migrationsTotal: mig.total,
  migrationsApplied: mig.applied.length,
}));

const shutdown = async () => {
  await api.close();
  process.exit(0);
};
process.once('SIGINT', shutdown);
process.once('SIGTERM', shutdown);
