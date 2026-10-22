// Long-session check: plays the busy saved game (scripts/bench-save.ts) in
// Electron on the current dist/ build for a while at a game speed, and
// reports, every sample, the frame rate, the worst frame, the page's
// JavaScript heap and the memory of all the game's processes, so a leak or a
// slowdown over a long session shows as a trend. Run `vite build` first.
// Development only.
//
//   node scripts/desktop-session.mjs [minutes=10] [quality=high] [speed key 1-4 = 4 (8×)] [--size=1920x1080] [--json=<file>]
//        [--save=<file>] [--settings=<json>] [--keys=<k1,k2>] [--orbit] [--hud-ms=<n>] [--hide-hud] [--no-blur]
//        [--gl-attrs=<json>] [--css=<style sheet>] [--shots=<folder>] [--click=<css selector>] [--dist=<folder>] [-- Chromium switches]
//
// It runs with vsync, as a player's game does, so the frame rate tops out at
// the display's refresh rate. The window opens without taking focus. --size
// sets the window's content size and the device scale factor to 1, as on a
// screen of that resolution at 100 % scaling. For the memory check's
// one-thing-at-a-time runs: --save plays a given save instead of a fresh busy
// one, --settings merges game settings over the run's (e.g.
// {"labels":"off"}), --keys presses keys once the game runs (`space` pauses,
// `v` opens a management page), --orbit turns the camera all the while, and
// --hud-ms sets how often the HUD re-reads the running game (the game's own
// HUD_REFRESH_MS otherwise); --hide-hud draws nothing of the page over the 3D view
// (it keeps updating, unseen); --no-blur draws the HUD without its backdrop-filter blur; --gl-attrs gives the game's
// WebGL context extra attributes (e.g. {"desynchronized":true}) and --css adds a style sheet, one change at a time;
// --shots saves the page and the window as shown at the first and last sample (page-<s>.png, window-<s>.png);
// --click clicks an element once after the keys (e.g. --click=button[aria-label^="Traffic heat map"], which opens the
// Operations view with it); --dist plays another build's dist/ (a second checkout's) with this checkout's harness.
// Every sample also counts the WebGL work since the last: bytes uploaded to
// textures and buffers, and textures, buffers, programs and framebuffers made
// and deleted.
import { execFileSync, spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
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
const given = own.find((a) => a.startsWith('--save='))?.slice(7);
const settings = own.find((a) => a.startsWith('--settings='))?.slice(11) ?? '';
const keys = own.find((a) => a.startsWith('--keys='))?.slice(7) ?? '';
const orbit = own.includes('--orbit');
const hudMs = own.find((a) => a.startsWith('--hud-ms='))?.slice(9) ?? '';
const hideHud = own.includes('--hide-hud');
const noBlur = own.includes('--no-blur');
const glAttrs = own.find((a) => a.startsWith('--gl-attrs='))?.slice(11) ?? '';
const css = own.find((a) => a.startsWith('--css='))?.slice(6) ?? '';
const shots = own.find((a) => a.startsWith('--shots='))?.slice(8);
const click = own.find((a) => a.startsWith('--click='))?.slice(8) ?? '';
const distDir = own.find((a) => a.startsWith('--dist='))?.slice(7);
if (shots) mkdirSync(path.resolve(shots), { recursive: true });
const electron = (await import('electron')).default;

const dir = mkdtempSync(path.join(tmpdir(), 'wareflow-session-'));
try {
  const save = given ? path.resolve(given) : path.join(dir, 'save.json');
  if (!given) execFileSync(process.execPath, [path.join(root, 'node_modules', 'tsx', 'dist', 'cli.mjs'), path.join(root, 'scripts', 'bench-save.ts'), save], { stdio: 'inherit' });
  spawnSync(electron, [path.join(root, 'scripts', 'bench', 'session.mjs'), ...switches], {
    env: {
      ...process.env,
      WAREFLOW_BENCH_DIR: dir,
      WAREFLOW_BENCH_SAVE: save,
      WAREFLOW_BENCH_QUALITY: quality,
      WAREFLOW_SESSION_MINUTES: String(minutes),
      WAREFLOW_SESSION_SPEED: speed,
      WAREFLOW_SESSION_EVERY: String(every),
      WAREFLOW_SESSION_SIZE: size ?? '',
      WAREFLOW_SESSION_SETTINGS: settings,
      WAREFLOW_SESSION_KEYS: keys,
      WAREFLOW_SESSION_ORBIT: orbit ? '1' : '',
      WAREFLOW_SESSION_HUD_MS: hudMs,
      WAREFLOW_SESSION_HIDE_HUD: hideHud ? '1' : '',
      WAREFLOW_SESSION_NO_BLUR: noBlur ? '1' : '',
      WAREFLOW_SESSION_GL_ATTRS: glAttrs,
      WAREFLOW_SESSION_CSS: css,
      WAREFLOW_SESSION_SHOTS: shots ? path.resolve(shots) : '',
      WAREFLOW_SESSION_CLICK: click,
      WAREFLOW_BENCH_DIST: distDir ? path.resolve(distDir) : '',
    },
    stdio: 'inherit',
    timeout: (minutes * 60 + 180) * 1000,
  });
  const r = JSON.parse(readFileSync(path.join(dir, 'session.json'), 'utf8'));
  console.log(`${quality}, speed key ${speed}, ${minutes} min: ${r.gl ?? 'renderer unknown'}, canvas ${r.canvas?.join('x')} @${r.dpr}${r.clicked === false ? ' (click target not found)' : ''}`);
  if (r.error) console.log(`ERROR ${r.error}`);
  const mb = (b) => (b === null ? '-' : (b / 1e6).toFixed(0));
  const gpuPrivate = (s) => s.processes.filter((p) => p.type === 'GPU').reduce((n, p) => n + (p.privateMb ?? 0), 0);
  for (const s of r.samples) {
    const gl = s.gl ? `  uploads ${(s.gl.texBytes / 1e6).toFixed(1)}+${(s.gl.bufBytes / 1e6).toFixed(1)} MB tex+buf, made/deleted tex ${s.gl.tex[0]}/${s.gl.tex[1]} buf ${s.gl.buf[0]}/${s.gl.buf[1]}` : '';
    console.log(`${String(s.t).padStart(5)} s  ${s.fps.toFixed(1).padStart(6)} fps  p95/p99 ${s.p95?.toFixed(1) ?? '-'}/${s.p99?.toFixed(1) ?? '-'} ms  worst ${s.worst.toFixed(0).padStart(4)} ms  heap ${mb(s.heap).padStart(4)} MB  all processes ${String(s.totalMb).padStart(5)} MB  GPU process private ${String(gpuPrivate(s)).padStart(5)} MB  clock ${s.clock}  DOM ${s.nodes}  mutations ${s.mutations ?? '-'}${s.lost ? `  CONTEXT LOST ${s.lost}` : ''}${gl}`);
  }
  const first = r.samples[0];
  const last = r.samples.at(-1);
  if (first && last) {
    console.log(`heap ${mb(first.heap)} → ${mb(last.heap)} MB, all processes ${first.totalMb} → ${last.totalMb} MB, context lost ${r.samples.reduce((n, s) => n + s.lost, 0)} times, console errors ${r.errors.length}`);
    const g0 = gpuPrivate(first);
    const g1 = gpuPrivate(last);
    console.log(`GPU process private ${g0} → ${g1} MB, ${((g1 - g0) / Math.max(1, last.t - first.t)).toFixed(2)} MB/s`);
  }
  const json = own.find((a) => a.startsWith('--json='));
  if (json) writeFileSync(json.slice(7), JSON.stringify(r, null, 2));
} finally {
  rmSync(dir, { recursive: true, force: true });
}
