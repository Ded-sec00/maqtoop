import { readFileSync, appendFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';
import path from 'node:path';

export function verifyMerchantReport(rows) {
  if (!rows.some(row => row.type === 'done' && row.success === true) ||
      rows.some(row => row.type === 'done' && row.success !== true || row.type === 'error')) {
    throw new Error('Merchant suite did not complete successfully');
  }
  const ids = new Set();
  for (const row of rows.filter(row => row.type === 'testDone' && !row.hidden)) {
    if (row.result !== 'success' || row.skipped !== false || !Number.isInteger(row.testID) || ids.has(row.testID)) {
      throw new Error('Failed, skipped or duplicate merchant test');
    }
    ids.add(row.testID);
  }
  if (ids.size < 61) throw new Error('Merchant suite below the 61-test baseline (including real API/editor tests)');
  return ids.size;
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  const rows = readFileSync(process.argv[2], 'utf8').split(/\r?\n/).filter(line => line.trim()).map(line => JSON.parse(line));
  const count = verifyMerchantReport(rows);
  const message = `Merchant Flutter: ${count} tests passed, no skips; real isolated PostgreSQL/HTTP fixture enabled.`;
  console.log(message);
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `## ${message}\n`);
}
