// Updates an installed copy of the Windows app the way a player's copy would be
// (desktop/updates.mjs), from start to finish:
//
//   1. installs the build in release/ silently, as a player would with the setup .exe;
//   2. packages the same game as the next patch version into release-next/
//      (installer, .blockmap and latest.yml, as a GitHub release has them);
//   3. serves release-next/ over HTTP in place of GitHub and launches the
//      installed game in self-check mode with WAREFLOW_UPDATE_FEED pointing at
//      it: the game must find the new version and download it, and its
//      installer runs as the game quits;
//   4. launches the installed game again: it must be the new version and still
//      have what the first launch saved.
//
//   node scripts/desktop-update-test.mjs [arguments for the game]    on Windows, after npm run desktop:win
//
// It really installs the game for this Windows user, where a player's copy lives
// (%LOCALAPPDATA%\Programs\WareFlow, or wherever an earlier install was put), and
// updates it to a test build, so it runs only on a CI runner (CI set, as GitHub
// Actions sets it) or with --allow-install on a PC kept for testing. Its saves go
// to a temporary folder either way, never %APPDATA%\WareFlow.
import { spawn, spawnSync } from 'node:child_process';
import { createReadStream, existsSync, mkdtempSync, readdirSync, readFileSync, rmSync, statSync } from 'node:fs';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const allowInstall = process.argv.includes('--allow-install');
const gameArgs = process.argv.slice(2).filter((a) => a !== '--allow-install');
if (!process.env.CI && !allowInstall) {
  console.error(
    'This test installs WareFlow over the copy installed for this Windows user and updates it to a test build.\n' +
      'It runs on CI (the Windows app workflow). To run it on a PC kept for testing: node scripts/desktop-update-test.mjs --allow-install',
  );
  process.exit(2);
}
const current = JSON.parse(readFileSync(path.join(root, 'package.json'), 'utf8')).version;
const [major, minor, patch] = current.split('.').map(Number);
const next = `${major}.${minor}.${patch + 1}`;
const installer = path.join(root, 'release', `WareFlow-Setup-${current}.exe`);
const nextDir = path.join(root, 'release-next');
const installed = path.join(process.env.LOCALAPPDATA ?? '', 'Programs', 'WareFlow', 'WareFlow.exe');
// where the game downloads to (updaterCacheDirName in desktop/updates.mjs's stand-in feed)
const pending = path.join(process.env.LOCALAPPDATA ?? '', 'wareflow-updater-test', 'pending');
const dir = mkdtempSync(path.join(tmpdir(), 'wareflow-update-'));

const failures = [];
const check = (ok, what) => ok || failures.push(what);
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

function run(command, args, options = {}) {
  const res = spawnSync(command, args, { stdio: 'inherit', ...options });
  if (res.error) throw res.error;
  if (res.status !== 0) throw new Error(`${path.basename(command)} ${args.join(' ')} exited with code ${res.status}`);
}

/** The installed game's version, as Windows reads it from the .exe ("1.2.0.0" → "1.2.0"). */
function installedVersion() {
  const res = spawnSync('powershell', ['-NoProfile', '-Command', `(Get-Item -LiteralPath '${installed}').VersionInfo.ProductVersion`], { encoding: 'utf8' });
  return (res.stdout ?? '').trim().split('.').slice(0, 3).join('.');
}

const installerRunning = () => spawnSync('tasklist', ['/FI', `IMAGENAME eq WareFlow-Setup-${next}.exe`, '/NH'], { encoding: 'utf8' }).stdout?.includes(`WareFlow-Setup-${next}`);

/** One self-check launch of the installed game; resolves with its result.json. */
function launch(name, env) {
  return new Promise((resolve, reject) => {
    const started = Date.now();
    const child = spawn(installed, gameArgs, { env: { ...process.env, WAREFLOW_SMOKE_TEST: dir, ...env }, stdio: 'inherit' });
    // the first launch waits for the download, which a CI runner without a GPU makes slow
    const timer = setTimeout(() => child.kill(), 960_000);
    child.on('error', reject);
    child.on('exit', (code) => {
      clearTimeout(timer);
      const file = path.join(dir, 'result.json');
      if (!existsSync(file)) return reject(new Error(`${name}: the game exited (code ${code}) without a result`));
      const result = JSON.parse(readFileSync(file, 'utf8'));
      rmSync(file);
      console.log(`${name} (${((Date.now() - started) / 1000).toFixed(1)} s):`, JSON.stringify(result));
      resolve(result);
    });
  });
}

const MB = (bytes) => `${(bytes / 1e6).toFixed(1)} MB`;
/** What the server was asked for and how much of it went out, to tell a stalled server from a stalled game. */
const requests = [];
const describeRequests = () => requests.map((r) => `${r.url}: ${MB(r.sent)} of ${MB(r.size)} sent, ${r.state} after ${((Date.now() - r.started) / 1000).toFixed(0)} s`);

/** How much the game has written of the installer it is downloading. */
function downloaded() {
  try {
    return readdirSync(pending).map((f) => `${f} ${MB(statSync(path.join(pending, f)).size)}`);
  } catch {
    return [];
  }
}

/** A plain file server for release-next/, standing in for the GitHub release. */
function serve() {
  const server = createServer((req, res) => {
    const name = decodeURIComponent(new URL(req.url ?? '/', 'http://localhost').pathname).replace(/^\/+/, '');
    const file = path.join(nextDir, path.basename(name));
    if (!name || !existsSync(file)) {
      res.writeHead(404).end();
      return;
    }
    const entry = { url: req.url, size: statSync(file).size, sent: 0, started: Date.now(), state: 'sending' };
    requests.push(entry);
    res.writeHead(200, { 'Content-Length': entry.size, 'Content-Type': 'application/octet-stream' });
    const stream = createReadStream(file);
    stream.on('data', (chunk) => (entry.sent += chunk.length));
    res.on('finish', () => (entry.state = 'finished'));
    res.on('close', () => entry.state === 'sending' && (entry.state = 'closed by the game'));
    stream.pipe(res);
  });
  return new Promise((resolve) => server.listen(0, '127.0.0.1', () => resolve(server)));
}

let server = null;
try {
  // a release carries latest.yml naming its installer: that is what installed copies read
  const latest = path.join(root, 'release', 'latest.yml');
  check(existsSync(latest) && readFileSync(latest, 'utf8').includes(`path: WareFlow-Setup-${current}.exe`), `release/latest.yml is missing or does not name WareFlow-Setup-${current}.exe`);

  console.log(`Packaging the game as version ${next} into release-next/ ...`);
  rmSync(nextDir, { recursive: true, force: true });
  run('npx', ['electron-builder', '--win', 'nsis', '--x64', '--publish', 'never', `-c.extraMetadata.version=${next}`, '-c.directories.output=release-next'], {
    cwd: root,
    shell: true,
  });
  for (const f of ['latest.yml', `WareFlow-Setup-${next}.exe`, `WareFlow-Setup-${next}.exe.blockmap`]) check(existsSync(path.join(nextDir, f)), `release-next/${f} was not built`);

  console.log(`Installing ${path.basename(installer)} ...`);
  run(installer, ['/S']);
  if (!existsSync(installed)) throw new Error(`the installer did not put the game in ${installed}`);
  check(installedVersion() === current, `the installed game is version ${installedVersion()}, expected ${current}`);

  server = await serve();
  const feed = `http://127.0.0.1:${server.address().port}/`;
  const progress = setInterval(() => console.log(`  server: ${describeRequests().join('; ') || 'nothing asked yet'} | game's download: ${downloaded().join(', ') || 'nothing yet'}`), 20_000);
  const first = await launch(`version ${current}, update feed ${feed}`, { WAREFLOW_UPDATE_FEED: feed }).finally(() => clearInterval(progress));
  check(!first.error, first.error);
  check(first.version === current, `the first launch was version ${first.version}, expected ${current}`);
  check(first.canInstallUpdates === true, 'the installed game says it cannot install updates');
  check(first.update?.state === 'ready' && first.update?.version === next, `the update did not download: ${JSON.stringify(first.update)}`);
  check(!first.errors?.length, `console errors: ${first.errors?.join(' | ')}`);

  // the installer runs on its own once the game has quit
  console.log('Waiting for the update to install ...');
  const end = Date.now() + 180_000;
  while (Date.now() < end && (installedVersion() !== next || installerRunning())) await sleep(2000);
  check(installedVersion() === next, `after quitting, the installed game is version ${installedVersion()}, expected ${next}`);
  check(!installerRunning(), 'the update installer was still running after 3 minutes');

  const second = await launch(`after the update`, {});
  check(!second.error, second.error);
  check(second.version === next, `after the update the game is version ${second.version}, expected ${next}`);
  check(second.previousRuns === 1, `after the update the game remembered ${second.previousRuns} earlier launches, expected 1 (the save did not carry over)`);
  check(second.rendered && second.webgl, 'after the update the title screen did not render');
  check(!second.errors?.length, `console errors: ${second.errors?.join(' | ')}`);
} catch (err) {
  failures.push(err.message);
} finally {
  server?.close();
  if (failures.length) {
    console.log(`Requests: ${describeRequests().join('; ') || 'none'}`);
    console.log(`Download folder: ${downloaded().join(', ') || 'empty'}`);
    if (existsSync(path.join(dir, 'update.log'))) console.log(`update.log:\n${readFileSync(path.join(dir, 'update.log'), 'utf8')}`);
  }
  rmSync(dir, { recursive: true, force: true });
}

if (failures.length) {
  console.error(`Desktop update test failed:\n- ${failures.join('\n- ')}`);
  process.exit(1);
}
console.log(`Desktop update test passed: ${current} updated itself to ${next} and kept its save.`);
