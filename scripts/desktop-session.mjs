// Long-session check: plays the busy saved game (scripts/bench-save.ts) in
// Electron on the current dist/ build for a while at a game speed, and
// reports, every sample, the frame rate, the worst frame, the page's
// JavaScript heap and the memory of all the game's processes, so a leak or a
// slowdown over a long session shows as a trend. Run `vite build` first.
// Development only.
//
//   node scripts/desktop-session.mjs [minutes=10] [quality=high] [speed key 1-4 = 4 (8×)] [--size=1920x1080] [--json=<file>] [-- Chromium switches]
//
// It runs with vsync, as a player's game does, so the frame rate tops out at
// the display's refresh rate. The window opens without taking focus. --size
// sets the window's content size and the device scale factor to 1, as on a
// screen of that resolution at 100 % scaling.
import { execFileSync, spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const all = process.argv.slice(2);
const split = all.indexOf('--');
const own = split < 0 ? all : all.slice(0, split);
const switches = split < 0 ? [] : all.slice(split + 1);
const [minutesArg, quality = 'high', speed = '4'] = own.filter((a) => !a.startsWith('--'));
const minutes = Number(minutesArg ?? 10);
const every = minutes >= 10 ? 30 : 15;
const size = own.find((a) => a.startsWith('--size='))?.slice(7);
if (size) switches.push('--force-device-scale-factor=1');
const electron = (await import('electron')).default;

const dir = mkdtempSync(path.join(tmpdir(), 'wareflow-session-'));
try {
  const save = path.join(dir, 'save.json');
  execFileSync(process.execPath, [path.join(root, 'node_modules', 'tsx', 'dist', 'cli.mjs'), path.join(root, 'scripts', 'bench-save.ts'), save], { stdio: 'inherit' });
  spawnSync(electron, [path.join(root, 'scripts', 'bench', 'session.mjs'), ...switches], {
    env: { ...process.env, WAREFLOW_BENCH_DIR: dir, WAREFLOW_BENCH_SAVE: save, WAREFLOW_BENCH_QUALITY: quality, WAREFLOW_SESSION_MINUTES: String(minutes), WAREFLOW_SESSION_SPEED: speed, WAREFLOW_SESSION_EVERY: String(every), WAREFLOW_SESSION_SIZE: size ?? '' },
    stdio: 'inherit',
    timeout: (minutes * 60 + 180) * 1000,
  });
  const r = JSON.parse(readFileSync(path.join(dir, 'session.json'), 'utf8'));
  console.log(`${quality}, speed key ${speed}, ${minutes} min: ${r.gl ?? 'renderer unknown'}, canvas ${r.canvas?.join('x')} @${r.dpr}`);
  if (r.error) console.log(`ERROR ${r.error}`);
  const mb = (b) => (b === null ? '-' : (b / 1e6).toFixed(0));
  const gpuPrivate = (s) => s.processes.filter((p) => p.type === 'GPU').reduce((n, p) => n + (p.privateMb ?? 0), 0);
  for (const s of r.samples) console.log(`${String(s.t).padStart(5)} s  ${s.fps.toFixed(1).padStart(6)} fps  worst ${s.worst.toFixed(0).padStart(4)} ms  heap ${mb(s.heap).padStart(4)} MB  all processes ${String(s.totalMb).padStart(5)} MB  GPU process private ${String(gpuPrivate(s)).padStart(5)} MB  clock ${s.clock}  DOM ${s.nodes}${s.lost ? `  CONTEXT LOST ${s.lost}` : ''}`);
  const first = r.samples[0];
  const last = r.samples.at(-1);
  if (first && last) console.log(`heap ${mb(first.heap)} → ${mb(last.heap)} MB, all processes ${first.totalMb} → ${last.totalMb} MB, context lost ${r.samples.reduce((n, s) => n + s.lost, 0)} times, console errors ${r.errors.length}`);
  const json = own.find((a) => a.startsWith('--json='));
  if (json) writeFileSync(json.slice(7), JSON.stringify(r, null, 2));
} finally {
  rmSync(dir, { recursive: true, force: true });
}
