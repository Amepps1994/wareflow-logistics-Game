// Unit tests: Node's test runner with tsx. `npm test` runs every file in tests/;
// `npm test -- staff tractor` runs only the files whose names contain those words.
import { spawnSync } from 'node:child_process';
import { readdirSync } from 'node:fs';

const names = process.argv.slice(2);
const all = readdirSync('tests')
  .filter((f) => f.endsWith('.test.ts'))
  .sort();
const files = names.length ? all.filter((f) => names.some((n) => f.includes(n))) : all;
if (!files.length) {
  console.error(`No test file matches ${names.join(', ')}. Files: ${all.join(', ')}`);
  process.exit(1);
}
const r = spawnSync(process.execPath, ['--import', 'tsx', '--test', ...files.map((f) => `tests/${f}`)], { stdio: 'inherit' });
process.exit(r.status ?? 1);
