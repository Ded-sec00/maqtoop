import { createCipheriv, createHash, randomBytes } from 'node:crypto';
import { cp, mkdir, readdir, readFile, rm, stat, writeFile } from 'node:fs/promises';
import path from 'node:path';

export const sha256Buffer = buf => createHash('sha256').update(buf).digest('hex');

export async function sha256File(filePath) {
  return sha256Buffer(await readFile(filePath));
}

function assertOutsideRepo(targetPath, repoRoot) {
  if (!repoRoot) return;
  const rel = path.relative(path.resolve(repoRoot), path.resolve(targetPath));
  if (!rel.startsWith('..' + path.sep) && rel !== '..' && !path.isAbsolute(rel)) {
    throw new Error('Backup destination MUST reside outside the public Git repository');
  }
}

async function listFilesRecursive(dir, base = dir) {
  const entries = await readdir(dir, { withFileTypes: true });
  const files = [];
  for (const e of entries) {
    const full = path.join(dir, e.name);
    if (e.isDirectory()) {
      files.push(...await listFilesRecursive(full, base));
    } else if (e.isFile()) {
      const rel = path.relative(base, full).replace(/\\/g, '/');
      files.push({ full, rel });
    }
  }
  return files;
}

export async function createEncryptedPhysicalBackup({
  client,
  dataDir,
  walArchiveDir,
  backupOutDir,
  encryptionKey,
  label = 'maqtoop-base-backup',
  repoRoot = null,
}) {
  if (repoRoot) assertOutsideRepo(backupOutDir, repoRoot);
  if (!Buffer.isBuffer(encryptionKey) || encryptionKey.length !== 32) {
    throw new Error('32-byte AES-256 encryptionKey required');
  }
  const startedAt = Date.now();
  await mkdir(backupOutDir, { recursive: true });
  const stageDir = path.join(backupOutDir, 'stage');
  const encDir = path.join(backupOutDir, 'encrypted');
  await rm(stageDir, { recursive: true, force: true });
  await rm(encDir, { recursive: true, force: true });
  await mkdir(stageDir, { recursive: true });
  await mkdir(encDir, { recursive: true });

  // Use PostgreSQL 16 online non-exclusive low-level physical backup protocol.
  const startRes = await client.query('select pg_backup_start($1, true) as lsn', [label]);
  const startLsn = startRes.rows[0].lsn;
  let backupLabelContent;
  let tablespaceMap;
  try {
    await cp(dataDir, stageDir, {
      recursive: true,
      filter: src => {
        const rel = path.relative(dataDir, src).replace(/\\/g, '/');
        if (!rel) return true;
        if (rel === 'postmaster.pid' || rel === 'postmaster.opts' || rel === 'pg_internal.init') return false;
        if (rel.startsWith('pg_wal/') || rel === 'pg_wal') return false;
        if (rel.startsWith('pg_stat_tmp/') || rel === 'pg_stat_tmp') return false;
        return true;
      },
    });
    await mkdir(path.join(stageDir, 'pg_wal', 'archive_status'), { recursive: true });
  } finally {
    const stopRes = await client.query('select lsn, labelfile, spcmapfile from pg_backup_stop(true)');
    backupLabelContent = stopRes.rows[0].labelfile;
    tablespaceMap = stopRes.rows[0].spcmapfile;
  }

  await writeFile(path.join(stageDir, 'backup_label'), backupLabelContent, 'utf8');
  if (tablespaceMap && tablespaceMap.length > 0) {
    await writeFile(path.join(stageDir, 'tablespace_map'), tablespaceMap, 'utf8');
  }
  // Force WAL segment switch so the ending checkpoint WAL reaches archive_command cleanly.
  await client.query('select pg_switch_wal()');

  // Encrypt each base-backup file cleanly with AES-256-GCM while keeping manifest outside the DB role.
  const rawFiles = await listFilesRecursive(stageDir);
  const manifestFiles = [];
  for (const item of rawFiles) {
    const plain = await readFile(item.full);
    const iv = randomBytes(12);
    const cipher = createCipheriv('aes-256-gcm', encryptionKey, iv);
    const enc = Buffer.concat([cipher.update(plain), cipher.final()]);
    const tag = cipher.getAuthTag();
    const outFile = path.join(encDir, item.rel + '.enc');
    await mkdir(path.dirname(outFile), { recursive: true });
    await writeFile(outFile, Buffer.concat([iv, tag, enc]));
    manifestFiles.push({
      path: item.rel,
      plainSha256: sha256Buffer(plain),
      bytes: plain.length,
    });
  }
  await rm(stageDir, { recursive: true, force: true });

  // Snapshot archived WAL files present at backup completion + wait briefly if flush pending
  let walFiles = (await readdir(walArchiveDir).catch(() => [])).filter(f => !f.endsWith('.tmp')).sort();
  if (walFiles.length === 0) {
    await new Promise(r => setTimeout(r, 400));
    walFiles = (await readdir(walArchiveDir).catch(() => [])).filter(f => !f.endsWith('.tmp')).sort();
  }

  const walChecksums = {};
  for (const wf of walFiles) {
    const st = await stat(path.join(walArchiveDir, wf));
    if (st.isFile() && st.size > 0) {
      walChecksums[wf] = await sha256File(path.join(walArchiveDir, wf));
    }
  }

  const manifest = {
    schema: 1,
    createdAt: new Date().toISOString(),
    label,
    startLsn,
    walArchiveDir,
    walCount: Object.keys(walChecksums).length,
    walChecksums,
    files: manifestFiles,
    durationMs: Date.now() - startedAt,
  };
  await writeFile(path.join(backupOutDir, 'backup-manifest.json'), JSON.stringify(manifest, null, 2), 'utf8');
  return manifest;
}

export async function checkBackupHealth({ walArchiveDir, backupManifestPath, maxArchiveAgeMinutes = 15 }) {
  const alerts = [];
  let manifest;
  try {
    manifest = JSON.parse(await readFile(backupManifestPath, 'utf8'));
  } catch {
    return { healthy: false, alerts: [{ severity: 'CRITICAL', code: 'BACKUP_MANIFEST_MISSING' }] };
  }
  const walFiles = await readdir(walArchiveDir).catch(() => []);
  if (walFiles.length === 0) {
    alerts.push({ severity: 'CRITICAL', code: 'WAL_ARCHIVE_EMPTY' });
  }
  const ageMin = (Date.now() - Date.parse(manifest.createdAt)) / 60000;
  if (!Number.isFinite(ageMin) || ageMin > maxArchiveAgeMinutes) {
    alerts.push({ severity: 'CRITICAL', code: 'BACKUP_STALE', ageMinutes: ageMin });
  }
  return { healthy: alerts.length === 0, alerts, manifestCreatedAt: manifest.createdAt, walCount: walFiles.length };
}
