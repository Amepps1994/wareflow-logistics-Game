// Desktop benchmark: plays a busy saved game in Electron on the current dist/
// build at each Graphics setting and reports frames per second and frame
// times. Run `vite build` first. Development only.
//
//   node scripts/desktop-bench.mjs [qualities=ultra,high,balanced,low] [seconds=15] [--renderer=auto|webgpu|webgl] [--minutes=150] [--size=1920x1080] [--settings=<json>] [--vsync] [--json=<file>] [--shots=<folder>] [-- extra Chromium switches]
//
// The frame rate is uncapped (no vsync) so a fast GPU shows its headroom; pass
// --vsync to measure what a 60 Hz display shows instead. Chromium switches
// after `--` pick the GPU, e.g. --use-adapter-luid=0,<low part> for a second
// graphics chip (chrome://gpu lists each GPU's LUID).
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
const renderer = own.find((a) => a.startsWith('--renderer='))?.slice(11) ?? 'auto';
// how long the save is played headless first: the default ends mid-morning, about 800 ends at night
const minutes = own.find((a) => a.startsWith('--minutes='))?.slice(10) ?? '150';
const size = own.find((a) => a.startsWith('--size='))?.slice(7) ?? '';
const settings = own.find((a) => a.startsWith('--settings='))?.slice(11) ?? '';
const [qualityArg, secondsArg] = own.filter((a) => !a.startsWith('--'));
const qualities = (qualityArg ?? 'ultra,high,balanced,low').split(',');
const seconds = Number(secondsArg ?? 15);
const electron = (await import('electron')).default;

const dir = mkdtempSync(path.join(tmpdir(), 'wareflow-bench-'));
const save = path.join(dir, 'save.json');
try {
  execFileSync(process.execPath, [path.join(root, 'node_modules', 'tsx', 'dist', 'cli.mjs'), path.join(root, 'scripts', 'bench-save.ts'), save, minutes], { stdio: 'inherit' });
  const rows = [];
  for (const quality of qualities) {
    const runDir = mkdtempSync(path.join(dir, `${quality}-`));
    const args = [path.join(root, 'scripts', 'bench', 'main.mjs'), ...(vsync ? [] : ['--disable-gpu-vsync', '--disable-frame-rate-limit']), ...switches];
    spawnSync(electron, args, {
      env: { ...process.env, WAREFLOW_BENCH_DIR: runDir, WAREFLOW_BENCH_SAVE: save, WAREFLOW_BENCH_QUALITY: quality, WAREFLOW_BENCH_RENDERER: renderer, WAREFLOW_BENCH_SIZE: size, WAREFLOW_BENCH_SETTINGS: settings, WAREFLOW_BENCH_SECONDS: String(seconds) },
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
      `${quality.padEnd(9)} ${r.error ? `ERROR ${r.error}` : `${f(r.fps)} fps  p50 ${f(r.p50)} ms  p95 ${f(r.p95)} ms  p99 ${f(r.p99)} ms  worst ${f(r.worst)} ms  canvas ${r.canvas?.join('x')} @${r.dpr}`}`,
    );
    console.log(`          ${r.api ?? '?'}${r.gl ? `  ${r.gl}` : ''}`);
    if (r.errors?.length) console.log(`          console: ${r.errors.join(' | ')}`);
  }
  const json = own.find((a) => a.startsWith('--json='));
  if (json) writeFileSync(json.slice(7), JSON.stringify({ switches, renderer, vsync, rows }, null, 2));
} finally {
  rmSync(dir, { recursive: true, force: true });
}
