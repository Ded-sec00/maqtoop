// Private per-Windows-user launcher for the two desktop demo installers.
import { execFile } from 'node:child_process';
import { createHash, randomBytes, timingSafeEqual } from 'node:crypto';
import { existsSync } from 'node:fs';
import { mkdir, mkdtemp, readFile, rename, unlink, writeFile } from 'node:fs/promises';
import http from 'node:http';
import { createRequire } from 'node:module';
import net from 'node:net';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { promisify } from 'node:util';
import pg from 'pg';
import { hashPassword } from './auth.mjs';
import { runMigrations } from './migrate.mjs';
import { provisionRoles } from './role-provision.mjs';
import { createApi } from './server.mjs';

const host = '127.0.0.1';
const isX86 = process.arch === 'ia32';
const apiPort = isX86 ? 43653 : 43651;
const controlPort = isX86 ? 43654 : 43652;
const database = 'maqtoop_local_demo';
const owner = 'maqtoop_local_owner';
const poolNames = ['mq_gateway', 'mq_demo_admin', 'mq_demo_merchant', 'mq_demo_customer', 'mq_demo_courier', 'mq_service'];
const exec = promisify(execFile);
const runtime = fileURLToPath(new URL('../', import.meta.url));
const requirePg = createRequire(path.join(runtime, 'db/first_purchase/package.json'));
const localAppData = process.env.LOCALAPPDATA;
if (process.platform !== 'win32' || !localAppData || (!isX86 && process.arch !== 'x64')) throw new Error('Windows x86 or x64 user profile required');
const { initdb, pg_ctl } = isX86
  ? { initdb: path.join(runtime, 'postgres/bin/initdb.exe'), pg_ctl: path.join(runtime, 'postgres/bin/pg_ctl.exe') }
  : await import(pathToFileURL(requirePg.resolve('@embedded-postgres/windows-x64')).href);
const dataHome = path.resolve(process.env.MAQTOOP_LOCAL_DEMO_HOME || path.join(localAppData, 'Maqtoop', isX86 ? 'Demo-x86' : 'Demo'));
const data = path.join(dataHome, 'postgres');
const configPath = path.join(dataHome, 'local-runtime.json');
const secret = () => randomBytes(32).toString('base64url');
const native = (command, args, timeout = 30000) => exec(command, args, { windowsHide: true, timeout });

class DemoError extends Error {
  constructor(code) { super(code); this.code = code; }
}

function listen(server, port) {
  return new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(port, host, () => { server.removeListener('error', reject); resolve(); });
  });
}

async function loadConfig() {
  const config = JSON.parse(await readFile(configPath, 'utf8'));
  const validSecret = value => typeof value === 'string' && /^[A-Za-z0-9_-]{43}$/.test(value);
  if (config.version !== 1 || !Number.isInteger(config.port) || config.port < 1024 || config.port > 65535 ||
      ![config.ownerPassword, config.controlToken, ...poolNames.map(role => config.roles?.[role])].every(validSecret)) {
    throw new DemoError('NOT_READY');
  }
  return config;
}

async function createConfig() {
  await mkdir(dataHome, { recursive: true });
  if (existsSync(configPath)) return loadConfig();
  if (existsSync(data)) throw new DemoError('STARTUP_FAILED');
  const probe = net.createServer();
  await listen(probe, 0);
  const port = probe.address().port;
  await new Promise(resolve => probe.close(resolve));
  const config = {
    version: 1, port, ownerPassword: secret(), controlToken: secret(),
    roles: Object.fromEntries(poolNames.map(role => [role, secret()])),
  };
  const tempConfig = path.join(dataHome, `config-${randomBytes(6).toString('hex')}.tmp`);
  await writeFile(tempConfig, JSON.stringify(config), { flag: 'wx', mode: 0o600 });
  await rename(tempConfig, configPath);
  return config;
}

function ownerClient(config, db = database) {
  return new pg.Client({ host, port: config.port, database: db, user: owner,
    password: config.ownerPassword, connectionTimeoutMillis: 3000, statement_timeout: 20000 });
}

async function withOwner(config, db, action) {
  const client = ownerClient(config, db);
  try {
    await client.connect();
    return await action(client);
  } finally {
    await client.end().catch(() => {});
  }
}

async function prepareDatabase(config) {
  if (!existsSync(path.join(data, 'PG_VERSION'))) {
    if (existsSync(data)) throw new DemoError('STARTUP_FAILED');
    const temporary = await mkdtemp(path.join(dataHome, 'init-'));
    const newData = path.join(temporary, 'postgres');
    const passwordFile = path.join(temporary, 'pg-password');
    await writeFile(passwordFile, `${config.ownerPassword}\n`, { mode: 0o600 });
    try {
      await native(initdb, ['-D', newData, '-U', owner, '-A', 'scram-sha-256', '--encoding=UTF8', '--locale=C', '--pwfile', passwordFile], 90000);
      await rename(newData, data);
    } finally {
      await unlink(passwordFile).catch(() => {});
    }
  }

  const running = await native(pg_ctl, ['status', '-D', data]).then(() => true, error => {
    if (error.code !== 3) throw error;
    return false;
  });
  if (!running) {
    await native(pg_ctl, ['start', '-D', data, '-l', path.join(dataHome, 'postgres.log'), '-w', '-t', '20',
      '-o', `-p ${config.port} -c listen_addresses=${host}`]);
  }
  await withOwner(config, 'postgres', async client => {
    const { rows: [info] } = await client.query('show data_directory');
    if (path.resolve(info.data_directory).toLowerCase() !== data.toLowerCase()) throw new DemoError('STARTUP_FAILED');
    if (!(await client.query('select 1 from pg_database where datname = $1', [database])).rowCount) {
      await client.query('create database maqtoop_local_demo');
    }
  });
}

const accountExists = `select exists(select 1 from purchase_api.account a join purchase_api.principal p
  on p.login = a.principal_login where p.actor = 'admin') as present`;

async function start() {
  let config, api, ready = false, stopping = false, databasePrepared = false;
  const control = http.createServer(async (request, response) => {
    const authorization = Buffer.from(request.headers.authorization || '');
    const expected = Buffer.from(`Bearer ${config?.controlToken || ''}`);
    if (!config || authorization.length !== expected.length || !timingSafeEqual(authorization, expected)) {
      response.writeHead(404).end();
      return;
    }
    if (request.method === 'POST' && request.url === '/stop') {
      response.writeHead(ready ? 202 : 503).end();
      if (ready) void shutdown();
      return;
    }
    if (request.method !== 'GET' || request.url !== '/status' || !ready) {
      response.writeHead(503).end();
      return;
    }
    try {
      const status = await withOwner(config, database, client => client.query(accountExists));
      response.writeHead(200, { 'content-type': 'application/json', 'cache-control': 'no-store' })
        .end(JSON.stringify({ needsAdmin: !status.rows[0].present }));
    } catch {
      response.writeHead(503).end();
    }
  });
  // The control socket also serializes simultaneous launches across both applications.
  await listen(control, controlPort);
  async function shutdown() {
    if (stopping) return;
    stopping = true;
    ready = false;
    try {
      if (api) await api.close();
      if (databasePrepared) await native(pg_ctl, ['stop', '-D', data, '-m', 'fast', '-w', '-t', '20']);
    } catch {
      process.exitCode = 1;
    } finally {
      control.close();
      control.closeAllConnections();
    }
  }
  try {
    config = await createConfig();
    await prepareDatabase(config);
    databasePrepared = true;
    const serviceToken = secret();
    await withOwner(config, database, async client => {
      try {
        await runMigrations(client, { root: runtime });
      } catch (error) {
        throw new DemoError('MIGRATION_FAILED', error?.message);
      }
      await provisionRoles(client, database, config.roles, { localDemo: true });
      await client.query(`delete from purchase_api.http_session where login = 'mq_service'`);
      await client.query(`insert into purchase_api.http_session(token_hash, login, expires_at)
        values ($1, 'mq_service', clock_timestamp() + interval '1 day')`,
      [createHash('sha256').update(serviceToken).digest('hex')]);
    });
    const credentials = user => ({ user, password: config.roles[user] });
    api = createApi({
      database: { host, port: config.port, database },
      gateway: credentials('mq_gateway'),
      actors: Object.fromEntries(poolNames.slice(1).map(role => [role, credentials(role)])),
      serviceLogin: 'mq_service', serviceToken,
      provider: { baseUrl: 'https://sandbox-disabled.invalid', webhookSecret: secret() },
      catalog: { enabled: true, demo: true }, localDesktopDemo: true, workerIntervalMs: 1000,
      audit: () => {},
    });
    await api.listen({ host, port: apiPort });
    ready = true;
    process.once('SIGINT', shutdown);
    process.once('SIGTERM', shutdown);
    process.stdout.write('{"ready":true}\n');
  } catch (error) {
    await shutdown();
    throw error;
  }
}

async function controlRequest(command) {
  const config = await loadConfig();
  const response = await fetch(`http://${host}:${controlPort}/${command}`, {
    method: command === 'stop' ? 'POST' : 'GET',
    headers: { authorization: `Bearer ${config.controlToken}` },
    signal: AbortSignal.timeout(3500),
  });
  if (!response.ok) throw new DemoError('NOT_READY');
  if (command === 'status') return response.json();
  const deadline = Date.now() + 25000;
  while (Date.now() < deadline) {
    const open = await native(pg_ctl, ['status', '-D', data]).then(() => true, error => {
      if (error.code !== 3) throw error;
      return false;
    });
    if (!open) return {};
    await new Promise(resolve => setTimeout(resolve, 300));
  }
  throw new DemoError('STARTUP_FAILED');
}

async function stop() {
  if (!existsSync(configPath) && !existsSync(data)) return {};
  try {
    return await controlRequest('stop');
  } catch (error) {
    if (error?.cause?.code !== 'ECONNREFUSED') throw error;
    if (!existsSync(path.join(data, 'postmaster.pid'))) return {};
    throw new DemoError('NOT_READY');
  }
}

async function bootstrap() {
  let input = '';
  for await (const chunk of process.stdin.setEncoding('utf8')) {
    input += chunk;
    if (input.length > 4096) throw new DemoError('INVALID_INPUT');
  }
  let account;
  try { account = JSON.parse(input); } catch { throw new DemoError('INVALID_INPUT'); }
  const loginName = typeof account?.loginName === 'string' ? account.loginName.trim().toLowerCase() : '';
  if (!/^[a-z0-9][a-z0-9._+@-]{2,79}$/.test(loginName)) throw new DemoError('INVALID_INPUT');
  const passwordHash = await hashPassword(account.password);
  await controlRequest('status');
  const config = await loadConfig();
  await withOwner(config, database, async client => {
    await client.query('begin');
    try {
      await client.query(`select pg_advisory_xact_lock(hashtext('maqtoop-local-admin-bootstrap'))`);
      if ((await client.query(accountExists)).rows[0].present) throw new DemoError('ALREADY_INITIALIZED');
      await client.query(`insert into purchase_api.principal(login, actor, active, pool_login, display_name)
         values ('maqtoop_local_first_admin', 'admin', true, 'mq_demo_admin', $1)`, [loginName]);
      await client.query(`insert into purchase_api.account(login_name, principal_login, password_hash)
         values ($1, 'maqtoop_local_first_admin', $2)`, [loginName, passwordHash]);
      // Local bootstrap only. Later logins and migrations must not restore revoked grants.
      await client.query(`insert into admin_ops.permission(actor,screen)
          select id,unnest($1::text[]) from purchase_api.account
          where principal_login='maqtoop_local_first_admin'`,
        [['A10','A23','A24','A54','A55','A61','A69','A70','A75','A78','A79']]);
      await client.query('commit');
    } catch (error) {
      await client.query('rollback');
      throw error;
    }
  });
  return {};
}

const command = process.argv[2];
try {
  if (command === 'start') await start();
  else if (command === 'bootstrap' || command === 'status' || command === 'stop') {
    const result = command === 'bootstrap' ? await bootstrap() : command === 'stop' ? await stop() : await controlRequest(command);
    process.stdout.write(`${JSON.stringify(result)}\n`);
  } else throw new DemoError('INVALID_INPUT');
} catch (error) {
  const safeCodes = ['INVALID_INPUT', 'ALREADY_INITIALIZED', 'MIGRATION_FAILED', 'STARTUP_FAILED', 'NOT_READY'];
  const code = safeCodes.includes(error?.code) ? error.code : command === 'start' ? 'STARTUP_FAILED' : 'NOT_READY';
  process.stdout.write(`${JSON.stringify({ code })}\n`);
  process.exitCode = 1;
}
