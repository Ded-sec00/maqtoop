import { createHash } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import pg from 'pg';

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const manifestPath = path.join(repoRoot, 'db/migrations/manifest.json');
const sha256 = value => createHash('sha256').update(value).digest('hex');

export async function runMigrations(db, { root = repoRoot } = {}) {
  const manifest = JSON.parse(await readFile(path.join(root, 'db/migrations/manifest.json'), 'utf8'));
  const hasTable = (await db.query(
    `select to_regclass('purchase_api.schema_migration') is not null as exists`
  )).rows[0].exists;

  const applied = new Map();
  if (hasTable) {
    const existing = await db.query('select version, sha256 from purchase_api.schema_migration order by version');
    for (const row of existing.rows) applied.set(row.version, row.sha256);
  } else {
    // Support upgrading a DB initialized from pre-migration scripts (001..012 already present without log).
    const hasCatalogMatching = (await db.query(
      `select to_regclass('catalog.warranty_commitment') is not null as exists`
    )).rows[0].exists;
    if (hasCatalogMatching) {
      await db.query(`create table if not exists purchase_api.schema_migration (
        version text primary key,
        name text not null,
        sha256 text not null check (sha256 ~ '^[a-f0-9]{64}$'),
        applied_at timestamptz not null default clock_timestamp()
      ); revoke all on purchase_api.schema_migration from public;`);
      for (const m of manifest.migrations.filter(x => Number(x.version) <= 12)) {
        const sql = await readFile(path.join(root, m.path), 'utf8');
        const digest = sha256(sql);
        await db.query(
          'insert into purchase_api.schema_migration(version, name, sha256) values ($1, $2, $3) on conflict do nothing',
          [m.version, m.name, digest]
        );
        applied.set(m.version, digest);
      }
    }
  }

  const executed = [];
  const pendingRecords = [];
  for (const migration of manifest.migrations) {
    const sql = await readFile(path.join(root, migration.path), 'utf8');
    const digest = sha256(sql);
    if (applied.has(migration.version)) {
      if (applied.get(migration.version) !== digest) {
        throw new Error(`Migration ${migration.version} (${migration.name}) checksum mismatch`);
      }
      continue;
    }
    await db.query(sql);
    pendingRecords.push({ version: migration.version, name: migration.name, sha256: digest });
    const canRecord = (await db.query(`select to_regnamespace('purchase_api') is not null as ready`)).rows[0].ready;
    if (canRecord) {
      await db.query(`create table if not exists purchase_api.schema_migration (
        version text primary key,
        name text not null,
        sha256 text not null check (sha256 ~ '^[a-f0-9]{64}$'),
        applied_at timestamptz not null default clock_timestamp()
      ); revoke all on purchase_api.schema_migration from public;`);
      while (pendingRecords.length) {
        const item = pendingRecords.shift();
        await db.query(
          `insert into purchase_api.schema_migration(version, name, sha256) values ($1, $2, $3)
           on conflict (version) do nothing`,
          [item.version, item.name, item.sha256]
        );
        executed.push(item);
      }
    }
  }
  return { total: manifest.migrations.length, applied: executed };
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  const client = new pg.Client();
  try {
    await client.connect();
    const result = await runMigrations(client);
    console.log(JSON.stringify(result, null, 2));
  } finally {
    await client.end().catch(() => {});
  }
}
