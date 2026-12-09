import { createDecipheriv } from 'node:crypto';
import { mkdir, readFile, rm, writeFile } from 'node:fs/promises';
import { spawnSync } from 'node:child_process';
import net from 'node:net';
import path from 'node:path';
import { createRequire } from 'node:module';
import { pathToFileURL } from 'node:url';
import { sha256Buffer } from './backup.mjs';

async function freePort() {
  const s = net.createServer();
  await new Promise((res, rej) => { s.once('error', rej); s.listen(0, '127.0.0.1', res); });
  const p = s.address().port;
  await new Promise(res => s.close(res));
  return p;
}

export async function restoreEncryptedPitr({
  backupOutDir,
  walArchiveDir,
  restoreDir,
  encryptionKey,
  recoveryTargetTime,
  database = 'postgres',
  user = 'maq_owner',
  password,
  repoRoot = null,
}) {
  const startedAt = Date.now();
  const rootPath = repoRoot || path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '..');
  const requireFixture = createRequire(path.join(rootPath, 'db/first_purchase/package.json'));
  const { pg_ctl } = await import(pathToFileURL(requireFixture.resolve('@embedded-postgres/windows-x64')));
  const { Client } = requireFixture('pg');

  const manifest = JSON.parse(await readFile(path.join(backupOutDir, 'backup-manifest.json'), 'utf8'));
  if (!Array.isArray(manifest.files) || manifest.files.length === 0) {
    throw new Error('BACKUP_MANIFEST_CORRUPT');
  }

  await rm(restoreDir, { recursive: true, force: true });
  await mkdir(restoreDir, { recursive: true });

  // Decrypt & verify SHA-256 of every physical file from base backup.
  const encDir = path.join(backupOutDir, 'encrypted');
  for (const f of manifest.files) {
    const rawEnc = await readFile(path.join(encDir, f.path + '.enc'));
    if (rawEnc.length < 28) throw new Error(`CORRUPT_BACKUP_FILE:${f.path}`);
    const iv = rawEnc.subarray(0, 12);
    const tag = rawEnc.subarray(12, 28);
    const ciphertext = rawEnc.subarray(28);
    const decipher = createDecipheriv('aes-256-gcm', encryptionKey, iv);
    decipher.setAuthTag(tag);
    const plain = Buffer.concat([decipher.update(ciphertext), decipher.final()]);
    if (sha256Buffer(plain) !== f.plainSha256) {
      throw new Error(`CHECKSUM_MISMATCH:${f.path}`);
    }
    const outPath = path.join(restoreDir, f.path);
    await mkdir(path.dirname(outPath), { recursive: true });
    await writeFile(outPath, plain);
  }

  for (const d of [
    'pg_wal/archive_status', 'pg_notify', 'pg_serial', 'pg_snapshots',
    'pg_stat', 'pg_stat_tmp', 'pg_subtrans', 'pg_twophase', 'pg_replslot',
    'pg_commit_ts', 'pg_logical/mappings', 'pg_logical/snapshots', 'pg_tblspc',
  ]) {
    await mkdir(path.join(restoreDir, d), { recursive: true });
  }

  // Configure isolated PITR recovery on a separate loopback port, with workers/archiving off.
  const port = await freePort();
  const safeWalDir = walArchiveDir.replace(/\\/g, '/');
  const safeNode = process.execPath.replace(/\\/g, '/');
  const autoConfPath = path.join(restoreDir, 'postgresql.auto.conf');
  const existingAutoConf = await readFile(autoConfPath, 'utf8').catch(() => '');
  const filteredAutoConf = existingAutoConf
    .split(/\r?\n/)
    .filter(line => !/^(archive_mode|archive_command|restore_command|recovery_target_time|recovery_target_action|port|listen_addresses)\s*=/.test(line.trim()))
    .join('\n');

  const pitrSettings = [
    filteredAutoConf,
    `port = ${port}`,
    `listen_addresses = '127.0.0.1'`,
    `archive_mode = off`,
    `restore_command = '"${safeNode}" -e "const f=require(\\'fs\\');if(!f.existsSync(process.argv[1]))process.exit(1);f.copyFileSync(process.argv[1],process.argv[2])" "${safeWalDir}/%f" "%p"'`,
    `recovery_target_time = '${recoveryTargetTime.replace(/'/g, "''")}'`,
    `recovery_target_inclusive = on`,
    `recovery_target_action = 'promote'`,
    '',
  ].join('\n');

  await writeFile(autoConfPath, pitrSettings, 'utf8');
  await writeFile(path.join(restoreDir, 'recovery.signal'), '', 'utf8');

  const logFile = path.join(path.dirname(restoreDir), 'pitr-restore.log');
  const started = spawnSync(pg_ctl, ['-D', restoreDir, '-l', logFile, '-w', '-t', '30', 'start'], {
    windowsHide: true,
    encoding: 'utf8',
    timeout: 35000,
  });
  if (started.status !== 0) {
    const pgLog = await readFile(logFile, 'utf8').catch(() => '');
    throw new Error(`PITR_START_FAILED: ${started.stderr || started.stdout}\n${pgLog}`);
  }

  const client = new Client({ host: '127.0.0.1', port, database, user, password });
  client.on('error', () => {});
  await client.connect();

  // Wait until PostgreSQL finishes PITR replay & promotes out of recovery mode.
  for (let i = 0; i < 60; i++) {
    const rec = await client.query('select pg_is_in_recovery() as in_rec');
    if (!rec.rows[0].in_rec) break;
    await new Promise(r => setTimeout(r, 100));
  }
  const stillRec = (await client.query('select pg_is_in_recovery() as in_rec')).rows[0].in_rec;
  if (stillRec) {
    await client.end().catch(() => {});
    spawnSync(pg_ctl, ['-D', restoreDir, '-m', 'fast', '-w', 'stop'], { windowsHide: true });
    throw new Error('PITR_STILL_IN_RECOVERY');
  }

  return {
    port,
    client,
    rtoMs: Date.now() - startedAt,
    stop: async () => {
      await client.end().catch(() => {});
      spawnSync(pg_ctl, ['-D', restoreDir, '-m', 'fast', '-w', '-t', '15', 'stop'], {
        windowsHide: true,
        timeout: 20000,
      });
    },
  };
}
