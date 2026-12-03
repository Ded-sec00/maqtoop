import { readFileSync, appendFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';
import path from 'node:path';

export const minimumTests = 55;
const keys = ['publicationBlocked', 'stockAndMoneyUnchanged', 'realPostgreSqlHttp', 'merchantWpfRendered', 'adminWpfRendered'];
export function verifyDesktopReport(report) {
  if (report?.schema !== 1 || report.completed !== true || report.failed !== 0 || report.skipped !== 0 ||
      typeof report.runtime !== 'string' || !/^\.NET 10\.0\.\d+$/.test(report.runtime) ||
      report.targetFramework !== '.NETCoreApp,Version=v10.0' || report.configuration !== 'Release' ||
      !Array.isArray(report.tests) || report.tests.length < minimumTests || report.count !== report.tests.length) {
    throw new Error('Desktop acceptance report incomplete, failed, skipped, or below baseline');
  }
  const ids = new Set();
  const categories = { state: 0, http: 0, wpf: 0 };
  for (const row of report.tests) {
    if (row.passed !== true || typeof row.id !== 'string' || !/^[a-z0-9-]+$/.test(row.id) || ids.has(row.id) || !Object.hasOwn(categories, row.category)) {
      throw new Error('Invalid, failed, or duplicate desktop acceptance case');
    }
    ids.add(row.id); categories[row.category]++;
  }
  if (categories.state < 28 || categories.http < 25 || categories.wpf !== 2 ||
      keys.some(key => report.evidence?.[key] !== true)) throw new Error('Required real HTTP, WPF, or invariant evidence missing');
  return report.count;
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  const count = verifyDesktopReport(JSON.parse(readFileSync(process.argv[2], 'utf8').replace(/^\uFEFF/, '')));
  const message = `WPF desktop: ${count} passed on .NET 10 Release, no skips; real PostgreSQL/HTTP, both native windows, publication and stock/money invariants verified.`;
  console.log(message);
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `## ${message}\n`);
}
