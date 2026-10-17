// Launches the desktop app in self-check mode (WAREFLOW_SMOKE_TEST, see
// desktop/main.mjs) and fails unless the game came up each time with WebGL,
// its bundled fonts and sound files and the desktop bridge (preload.cjs), and
// kept what each earlier launch saved, without asking the network for anything.
// Launches 1, 2 and 4 quit by themselves; launch 3 is killed the moment it has
// saved, as Task Manager or a forced shutdown would end it, and launch 4 must
// still find that save.
// A packaged app must also carry app-update.yml, which tells it where to look
// for updates; the Steam build (electron-builder.steam.yml), which Steam
// updates, must carry none and offer the page no update calls. The game keeps
// its data in a temporary folder of its own, never the player's
// %APPDATA%\WareFlow, and the folder is deleted afterwards.
//
//   node scripts/desktop-smoke.mjs                          the app from source (run `vite build` first)
//   node scripts/desktop-smoke.mjs release/win-unpacked/WareFlow.exe
//   node scripts/desktop-smoke.mjs --channel steam release-steam/win-unpacked/WareFlow.exe
//   node scripts/desktop-smoke.mjs --steam-env release/win-unpacked/WareFlow.exe
//
// --channel steam|github fails unless the copy reports that channel. --steam-env
// starts it with the variables the Steam client sets for a game it launches
// (SteamAppId and SteamGameId 480, Valve's public test app, and SteamClientLaunch),
// so any copy must then leave updates to Steam; it talks to no Steam client.
// Arguments after the executable are passed on to it (e.g. --no-sandbox when running as root on Linux).
import { spawn, spawnSync } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const argv = process.argv.slice(2);
let expectChannel = null;
let steamEnv = false;
while (argv[0] === '--channel' || argv[0] === '--steam-env') {
  if (argv.shift() === '--steam-env') steamEnv = true;
  else expectChannel = argv.shift();
}
if (expectChannel !== null && expectChannel !== 'steam' && expectChannel !== 'github') {
  console.error('--channel takes steam or github');
  process.exit(2);
}
if (steamEnv) expectChannel ??= 'steam';
const exe = argv[0]?.startsWith('-') ? undefined : argv.shift();
const command = exe ? path.resolve(exe) : (await import('electron')).default;
const args = exe ? argv : [root, ...argv];
const dir = mkdtempSync(path.join(tmpdir(), 'wareflow-smoke-'));
const expectedVersion = JSON.parse(readFileSync(path.join(root, 'package.json'), 'utf8')).version;
const STEAM_ENV = { SteamAppId: '480', SteamGameId: '480', SteamClientLaunch: '1' };

function launch(run) {
  const started = Date.now();
  const res = spawnSync(command, args, {
    env: { ...process.env, ...(steamEnv ? STEAM_ENV : {}), WAREFLOW_SMOKE_TEST: dir },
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
  console.log(`launch ${run} (${((Date.now() - started) / 1000).toFixed(1)} s, exit code ${res.status}):`, JSON.stringify(result));
  return { ...result, exitCode: res.status };
}

/**
 * A launch held open once it has written its result (WAREFLOW_SMOKE_HOLD), then ended the hard way, as Task
 * Manager, a forced shutdown or a crash would end it: no chance to save on the way out.
 */
async function killedLaunch(run) {
  const started = Date.now();
  const child = spawn(command, args, { env: { ...process.env, ...(steamEnv ? STEAM_ENV : {}), WAREFLOW_SMOKE_TEST: dir, WAREFLOW_SMOKE_HOLD: '1' }, stdio: 'inherit' });
  const exited = new Promise((resolve) => child.once('exit', resolve));
  const file = path.join(dir, 'result.json');
  for (const end = Date.now() + 120_000; !existsSync(file) && child.exitCode === null && Date.now() < end; ) await new Promise((r) => setTimeout(r, 50));
  if (process.platform === 'win32') spawnSync('taskkill', ['/F', '/T', '/PID', String(child.pid)], { stdio: 'ignore' });
  else child.kill('SIGKILL');
  await exited;
  if (!existsSync(file)) throw new Error(`launch ${run}: the app exited without a result`);
  const result = JSON.parse(readFileSync(file, 'utf8'));
  rmSync(file);
  console.log(`launch ${run} (${((Date.now() - started) / 1000).toFixed(1)} s, killed once it had saved): previousRuns ${result.previousRuns}, flushed ${result.flushed}`);
  return result;
}

const failures = [];
try {
  for (const run of [1, 2, 3, 4]) {
    if (run === 3) {
      // what a hard stop keeps: the count this launch saved must be there on the next
      const r = await killedLaunch(run);
      if (r.error) failures.push(`launch ${run}: ${r.error}`);
      if (r.previousRuns !== run - 1) failures.push(`launch ${run}: localStorage remembered ${r.previousRuns} earlier launches, expected ${run - 1}`);
      if (r.flushed !== true) failures.push(`launch ${run}: the desktop bridge has no flushStorage, so a save can be lost to a hard stop`);
      continue;
    }
    const r = launch(run);
    const check = (ok, what) => ok || failures.push(`launch ${run}: ${what}`);
    check(!r.error, r.error);
    check(r.exitCode === 0, `the app quit with exit code ${r.exitCode}`);
    check(r.url?.startsWith('wareflow://game/'), `served from ${r.url}`);
    check(r.rendered, 'the title screen did not render');
    check(r.webgl, 'no WebGL canvas');
    check(r.fonts, 'bundled fonts did not load');
    check(r.audio, 'sound samples did not load');
    check(r.previousRuns === run - 1, `localStorage remembered ${r.previousRuns} earlier launches, expected ${run - 1}`);
    check(r.bridge?.zoom === 1 && r.bridge?.fullscreen === false, `desktop bridge answered ${JSON.stringify(r.bridge)}`);
    check(r.quit, 'the title screen has no Quit button');
    if (expectChannel) check(r.channel === expectChannel, `the app reports the ${r.channel} channel, expected ${expectChannel}`);
    const steam = r.channel === 'steam';
    check(steam ? r.update === 'missing' : r.update === null, `the update check answered ${JSON.stringify(r.update)}${steam ? ' in the Steam build, which should have none' : ''}`);
    if (steam) check(r.updates === false, 'the GitHub updater is on in a copy Steam updates');
    check(r.version === expectedVersion, `the bridge reported version ${r.version}, expected ${expectedVersion}`);
    // a copy the Steam client starts may be the GitHub build, whose app-update.yml then goes unused
    if (steam && !steamEnv) check(!exe || r.updateConfig === false, 'the Steam build carries app-update.yml, so it would update itself from GitHub');
    else if (!steam) check(!exe || r.updateConfig === true, 'the packaged app has no app-update.yml');
    check(Array.isArray(r.network) && r.network.length === 0, `the game asked the network for ${JSON.stringify(r.network)}; it should start offline`);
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
console.log(`Desktop smoke test passed${expectChannel ? ` (${expectChannel} channel${steamEnv ? ', started as Steam starts a game' : ''})` : ''}.`);
