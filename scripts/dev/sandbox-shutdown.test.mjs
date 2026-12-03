import test from 'node:test';
import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { mkdtemp, readFile, access, open } from 'node:fs/promises';
import path from 'node:path';
import os from 'node:os';
import { fileURLToPath } from 'node:url';
import { setTimeout as delay } from 'node:timers/promises';

const root = fileURLToPath(new URL('../../', import.meta.url));
const pgCtl = path.join(root, 'db/first_purchase/node_modules/@embedded-postgres/windows-x64/native/bin/pg_ctl.exe');
const exists = file => access(file).then(() => true, () => false);

for (const role of ['admin', 'merchant']) test(`${role} synthetic fixture shuts down cleanly through authenticated control`, { timeout: 120000 }, async () => {
  assert.equal(process.platform, 'win32', 'Desktop fixture acceptance requires Windows');
  const directory = await mkdtemp(path.join(os.tmpdir(), 'maqtoop-shutdown-check-'));
  const runtimeFile = path.join(directory, 'runtime.json');
  const log = await open(path.join(directory, 'fixture.log'), 'w');
  const child = spawn(process.execPath, [path.join(root, `scripts/dev/${role}-sandbox.mjs`), '--runtime-file', runtimeFile], { windowsHide: true, stdio: ['ignore', log.fd, log.fd] });
  const exited = new Promise(resolve => child.once('exit', (code, signal) => resolve({ code, signal })));
  let runtime;
  try {
    for (let attempt = 0; attempt < 600 && !(await exists(runtimeFile)); attempt++) {
      assert.equal(child.exitCode, null, 'Synthetic fixture exited before readiness; private diagnostics retained');
      await delay(100);
    }
    assert.ok(await exists(runtimeFile), 'Synthetic fixture failed to become ready');
    runtime = JSON.parse(await readFile(runtimeFile, 'utf8'));
    const controller = new URL(runtime.controlUrl);
    assert.equal(controller.hostname, '127.0.0.1');
    const denied = await fetch(new URL('/shutdown', controller), { method: 'POST' });
    assert.equal(denied.status, 401, 'Shutdown must require the private control token');
    await denied.arrayBuffer();
    const response = await fetch(new URL('/shutdown', controller), { method: 'POST', headers: { authorization: `Bearer ${runtime.controlToken}` } });
    assert.equal(response.status, 200, 'Authenticated graceful shutdown must be available');
    assert.equal((await response.json()).stopping, true);
    const result = await Promise.race([exited, delay(20000).then(() => null)]);
    assert.ok(result, 'Synthetic fixture did not finish graceful shutdown');
    assert.equal(result.code, 0, 'Shutdown must complete without an unhandled pool error');
    assert.equal(result.signal, null);
    assert.equal(await exists(path.join(runtime.privateDirectory, 'data/postmaster.pid')), false, 'PostgreSQL must finish shutdown and remove its pid file');
  } finally {
    if (child.exitCode === null && child.signalCode === null) { child.kill(); await exited; }
    if (runtime) {
      const privatePath = path.resolve(runtime.privateDirectory);
      assert.ok(privatePath.startsWith(path.join(os.tmpdir(), `maqtoop-${role}-sandbox-`)));
      if (await exists(path.join(privatePath, 'data/postmaster.pid'))) spawnSync(pgCtl, ['stop', '-D', path.join(privatePath, 'data'), '-m', 'fast', '-w'], { windowsHide: true, stdio: 'ignore', timeout: 20000 });
    }
    await log.close();
  }
});
