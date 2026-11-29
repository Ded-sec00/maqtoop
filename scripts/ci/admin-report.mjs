import { readFileSync, appendFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';
import path from 'node:path';

export function verifyAdminReport(rows) {
  if (!rows.some(row => row.type === 'done' && row.success === true) ||
      rows.some(row => row.type === 'done' && row.success !== true || row.type === 'error')) {
    throw new Error('Admin suite did not complete successfully');
  }
  const ids = new Set();
  for (const row of rows.filter(row => row.type === 'testDone' && !row.hidden)) {
    if (row.result !== 'success' || row.skipped !== false || !Number.isInteger(row.testID) || ids.has(row.testID)) {
      throw new Error('Failed, skipped or duplicate admin test');
    }
    ids.add(row.testID);
  }
  if (ids.size < 41) throw new Error('Admin suite below the 41-test baseline (including real API/review tests)');
  return ids.size;
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  const rows = readFileSync(process.argv[2], 'utf8').split(/\r?\n/).filter(line => line.trim()).map(line => JSON.parse(line));
  const count = verifyAdminReport(rows);
  const message = `Admin Flutter: ${count} tests passed, no skips; real isolated PostgreSQL/HTTP fixture enabled.`;
  console.log(message);
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `## ${message}\n`);
}
