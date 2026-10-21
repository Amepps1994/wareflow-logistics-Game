// Desktop benchmark: plays a busy saved game in Electron on the current dist/
// build at each Graphics setting and reports frames per second and frame
// times. Run `vite build` first. Development only.
//
//   node scripts/desktop-bench.mjs [qualities=ultra,high,balanced,low] [seconds=15] [--vsync] [--json=<file>] [--shots=<folder>] [--settings=<json>] [--save=<file>] [-- extra Chromium switches]
//
// --save plays that saved game instead of making a fresh bench save, so two builds can be timed on the very same
// scene (scripts/bench-save.ts writes one; its `conveyor` variant has loads on the conveyors).
//
// The frame rate is uncapped (no vsync) so a fast GPU shows its headroom; pass
// --vsync to measure what a 60 Hz display shows instead. Chromium switches
// after `--` pick the GPU, e.g. --use-adapter-luid=0,<low part> for a second
// graphics chip (chrome://gpu lists each GPU's LUID). --settings adds to the
// game settings of every run, e.g. --settings={"upscaler":"fsr","renderScale":67};
// --local=<json> seeds other localStorage keys (development switches). --dist=<folder> times another build's dist/
// (a second checkout's, built there) with this checkout's harness; --click=<css selector> clicks that element once the
// game is on screen, before the warm-up, e.g. --click=button[aria-label^="Traffic heat map"] for the heat map on.
import { execFileSync, spawnSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const all = process.argv.slice(2);
const split = all.indexOf('--');
const own = split < 0 ? all : all.slice(0, split);
const switches = split < 0 ? [] : all.slice(split + 1);
const vsync = own.includes('--vsync');
const settings = own.find((a) => a.startsWith('--settings='))?.slice(11) ?? '{}';
const local = own.find((a) => a.startsWith('--local='))?.slice(8) ?? '{}';
const distDir = own.find((a) => a.startsWith('--dist='))?.slice(7);
const click = own.find((a) => a.startsWith('--click='))?.slice(8) ?? '';
const [qualityArg, secondsArg] = own.filter((a) => !a.startsWith('--'));
const qualities = (qualityArg ?? 'ultra,high,balanced,low').split(',');
const seconds = Number(secondsArg ?? 15);
const electron = (await import('electron')).default;

const dir = mkdtempSync(path.join(tmpdir(), 'wareflow-bench-'));
const given = own.find((a) => a.startsWith('--save='))?.slice(7);
const save = given ? path.resolve(given) : path.join(dir, 'save.json');
try {
  if (!given) execFileSync(process.execPath, [path.join(root, 'node_modules', 'tsx', 'dist', 'cli.mjs'), path.join(root, 'scripts', 'bench-save.ts'), save], { stdio: 'inherit' });
  const rows = [];
  for (const quality of qualities) {
    const runDir = mkdtempSync(path.join(dir, `${quality}-`));
    const args = [path.join(root, 'scripts', 'bench', 'main.mjs'), ...(vsync ? [] : ['--disable-gpu-vsync', '--disable-frame-rate-limit']), ...switches];
    spawnSync(electron, args, {
      env: { ...process.env, WAREFLOW_BENCH_DIR: runDir, WAREFLOW_BENCH_SAVE: save, WAREFLOW_BENCH_QUALITY: quality, WAREFLOW_BENCH_SECONDS: String(seconds), WAREFLOW_BENCH_SETTINGS: settings, WAREFLOW_BENCH_LOCAL: local, WAREFLOW_BENCH_DIST: distDir ? path.resolve(distDir) : '', WAREFLOW_BENCH_CLICK: click },
      stdio: 'inherit',
      timeout: (seconds + 120) * 1000,
    });
    let r;
    try {
      r = JSON.parse(readFileSync(path.join(runDir, 'bench.json'), 'utf8'));
    } catch {
      r = { quality, error: 'no result' };
    }
    rows.push(r);
    const shots = own.find((a) => a.startsWith('--shots='));
    if (shots && existsSync(path.join(runDir, 'shot.png'))) {
      mkdirSync(shots.slice(8), { recursive: true });
      copyFileSync(path.join(runDir, 'shot.png'), path.join(shots.slice(8), `${quality}.png`));
    }
    const f = (n) => (typeof n === 'number' ? n.toFixed(1) : '-');
    console.log(
      `${quality.padEnd(9)} ${r.error ? `ERROR ${r.error}` : `${f(r.fps)} fps  p50 ${f(r.p50)} ms  p95 ${f(r.p95)} ms  p99 ${f(r.p99)} ms  worst ${f(r.worst)} ms${typeof r.slow === 'number' ? `  slow ${(r.slow * 100).toFixed(1)} %` : ''}  canvas ${r.canvas?.join('x')} @${r.dpr}${r.clicked === false ? '  (click target not found)' : ''}`}`,
    );
    if (r.renderer) console.log(`          ${JSON.stringify(r.renderer)}`);
    else if (r.gl) console.log(`          ${r.gl}`);
    if (r.errors?.length) console.log(`          console: ${r.errors.join(' | ')}`);
  }
  const json = own.find((a) => a.startsWith('--json='));
  if (json) writeFileSync(json.slice(7), JSON.stringify({ switches, vsync, rows }, null, 2));
} finally {
  rmSync(dir, { recursive: true, force: true });
}
