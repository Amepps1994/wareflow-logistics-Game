// Launches the desktop app twice in self-check mode (WAREFLOW_SMOKE_TEST, see
// desktop/main.mjs) and fails unless the game came up both times with WebGL,
// its bundled fonts and sound files and the desktop bridge (preload.cjs), and
// kept what the first launch saved. A packaged app must also carry
// app-update.yml, which tells it where to look for updates; the Steam build
// (electron-builder.steam.yml), which Steam updates, must carry none and offer
// the page no update calls.
//
//   node scripts/desktop-smoke.mjs                          the app from source (run `vite build` first)
//   node scripts/desktop-smoke.mjs release/win-unpacked/WareFlow.exe
//   node scripts/desktop-smoke.mjs release-steam/win-unpacked/WareFlow.exe
//
// Arguments after the executable are passed on to it (e.g. --no-sandbox when running as root on Linux).
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const argv = process.argv.slice(2);
const exe = argv[0]?.startsWith('-') ? undefined : argv.shift();
const command = exe ? path.resolve(exe) : (await import('electron')).default;
const args = exe ? argv : [root, ...argv];
const dir = mkdtempSync(path.join(tmpdir(), 'wareflow-smoke-'));
const expectedVersion = JSON.parse(readFileSync(path.join(root, 'package.json'), 'utf8')).version;

function launch(run) {
  const started = Date.now();
  const res = spawnSync(command, args, {
    env: { ...process.env, WAREFLOW_SMOKE_TEST: dir },
    stdio: 'inherit',
    timeout: 120_000,
  });
  if (res.error) throw res.error;
  let result;
  try {
    result = JSON.parse(readFileSync(path.join(dir, 'result.json'), 'utf8'));
  } catch {
    throw new Error(`launch ${run}: the app exited (code ${res.status}) without a result`);
  }
  rmSync(path.join(dir, 'result.json'));
  console.log(`launch ${run} (${((Date.now() - started) / 1000).toFixed(1)} s):`, JSON.stringify(result));
  return result;
}

const failures = [];
try {
  for (const run of [1, 2]) {
    const r = launch(run);
    const check = (ok, what) => ok || failures.push(`launch ${run}: ${what}`);
    check(!r.error, r.error);
    check(r.url?.startsWith('wareflow://game/'), `served from ${r.url}`);
    check(r.rendered, 'the title screen did not render');
    check(r.webgl, 'no WebGL canvas');
    check(r.fonts, 'bundled fonts did not load');
    check(r.audio, 'sound samples did not load');
    check(r.previousRuns === run - 1, `localStorage remembered ${r.previousRuns} earlier launches, expected ${run - 1}`);
    check(r.bridge?.zoom === 1 && r.bridge?.fullscreen === false, `desktop bridge answered ${JSON.stringify(r.bridge)}`);
    check(r.quit, 'the title screen has no Quit button');
    const steam = r.channel === 'steam';
    check(steam ? r.update === 'missing' : r.update === null, `the update check answered ${JSON.stringify(r.update)}${steam ? ' in the Steam build, which should have none' : ''}`);
    check(r.version === expectedVersion, `the bridge reported version ${r.version}, expected ${expectedVersion}`);
    if (steam) check(!exe || r.updateConfig === false, 'the Steam build carries app-update.yml, so it would update itself from GitHub');
    else check(!exe || r.updateConfig === true, 'the packaged app has no app-update.yml');
    check(!r.errors?.length, `console errors: ${r.errors?.join(' | ')}`);
  }
} catch (err) {
  failures.push(err.message);
} finally {
  rmSync(dir, { recursive: true, force: true });
}

if (failures.length) {
  console.error(`Desktop smoke test failed:\n- ${failures.join('\n- ')}`);
  process.exit(1);
}
console.log('Desktop smoke test passed.');
