// World screenshots for before-and-after comparisons of the art: loads one saved game in the development
// build, pauses it, and photographs the world from fixed cameras at fixed hours and weather, with the HUD
// hidden, so two runs on different code differ only in how the world is drawn. Development only.
//
//   node scripts/world-shots.mjs <out folder> [--save=<file>] [--quality=high] [--only=<name,...>] [--hud] [--toggles=N]
//
// The conveyor views need a save with conveyors (scripts/bench-save.ts <file> 150 20481 conveyor); a view with
// `motion` also writes <name>-motion.png, the pixels that changed between two frames a moment apart.
//
// --save reuses a saved game (scripts/bench-save.ts writes one there first if the file does not exist yet),
// so a later run photographs the very same moment. --hud keeps the HUD on. Each shot is <out>/<name>.png.
import { execFileSync, spawn } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const args = process.argv.slice(2);
const opt = (name) => args.find((a) => a.startsWith(`--${name}=`))?.slice(name.length + 3);
const out = path.resolve(args.find((a) => !a.startsWith('--')) ?? path.join(root, '.cache', 'world-shots'));
mkdirSync(out, { recursive: true });
const quality = opt('quality') ?? 'high';
const only = opt('only')?.split(',');
const hud = args.includes('--hud');
/** --toggles=N: press the Operations view N times first and print what the renderer holds before and after. */
const toggles = opt('toggles') ?? '';

/**
 * The cameras: look-at point (x, z), zoom and yaw (CameraRig: the default view is x -21, z -8, zoom 1.12,
 * yaw π/4), the hour, the weather and the roof (cutaway 'off' keeps it on, 'on' lifts it).
 */
const Q = Math.PI / 4;
const SHOTS = [
  { name: 'a-day-default', x: -21, z: -8, zoom: 1.12, yaw: Q, hour: 11, weather: 'clear', cutaway: 'off' },
  { name: 'b-day-roof-off', x: -21, z: -8, zoom: 1.12, yaw: Q, hour: 11, weather: 'clear', cutaway: 'on' },
  { name: 'c-dock-close', x: -24, z: -13, zoom: 2.6, yaw: Q, hour: 11, weather: 'clear', cutaway: 'on' },
  { name: 'd-yard', x: -6, z: 16, zoom: 0.95, yaw: Q, hour: 15, weather: 'clear', cutaway: 'off' },
  { name: 'e-night', x: -21, z: -8, zoom: 1.12, yaw: Q, hour: 22.5, weather: 'clear', cutaway: 'on' },
  { name: 'f-overview', x: -8, z: -2, zoom: 0.62, yaw: Q, hour: 11, weather: 'clear', cutaway: 'on' },
  { name: 'g-rain', x: -21, z: -8, zoom: 1.12, yaw: Q, hour: 14, weather: 'rain', cutaway: 'on' },
  { name: 'h-racks-close', x: -27, z: -32, zoom: 2.4, yaw: Q, hour: 11, weather: 'clear', cutaway: 'on' },
  { name: 'i-office-carpark', x: 34, z: 16, zoom: 1.5, yaw: Q, hour: 10, weather: 'clear', cutaway: 'off' },
  { name: 'j-dusk-west', x: -21, z: -8, zoom: 1.12, yaw: Q + Math.PI / 2, hour: 18.6, weather: 'clear', cutaway: 'on' },
  // `prep`: run in the page before the shot (with the game held), to stage a state the save may not have
  {
    name: 'k-break-area',
    x: -1,
    z: -19.5,
    zoom: 3.2,
    yaw: Q,
    hour: 11,
    weather: 'clear',
    cutaway: 'on',
    prep: `const s = wf.game.getState().sim.state; const on = Object.values(s.staff).filter((m) => m.status !== 'offsite' && m.post?.kind !== 'office');
      [[0, -1.75, -18.5], [2, -1.75, -20.4], [1, -0.25, -18.5]].forEach(([slot, x, z], i) => { const m = on[i]; if (!m) return;
        m.post = { kind: 'break', slot }; m.status = 'idle'; m.speed = 0; m.path = []; m.x = m.prevX = x; m.z = m.prevZ = z; m.indoor = true; });`,
  },
  // `run`: seconds the game plays (at 2x) before the shot, so moving vehicles are caught mid-move
  { name: 'l-forklifts-live', x: -26, z: -25, zoom: 2.6, yaw: Q, hour: 11, weather: 'clear', cutaway: 'on', run: 6 },
  // the conveyors (a save with them: scripts/bench-save.ts <file> 150 20481 conveyor): the climb from the doors and the
  // run over the cross aisle; `motion` also records what changes between two frames that far apart at 1x
  { name: 'm-conveyor-doors', x: -10, z: -18, zoom: 3.0, yaw: Q, hour: 11, weather: 'clear', cutaway: 'on', run: 2, motion: 0.2 },
  { name: 'n-conveyor-run', x: -12, z: -25, zoom: 2.2, yaw: Q, hour: 11, weather: 'clear', cutaway: 'on' },
  // the warehouse floor up close at a lane mouth and the doors, by day and at night
  { name: 'o-floor-mouths', x: -30, z: -22, zoom: 3.4, yaw: Q, hour: 11, weather: 'clear', cutaway: 'on' },
  { name: 'p-floor-night', x: -30, z: -22, zoom: 3.4, yaw: Q, hour: 22.5, weather: 'clear', cutaway: 'on' },
  // a forklift queueing for aisle 2 while another works in it, the queueing one selected: what the world shows of
  // what holds it up (staged on the bench save; the game is held, so the staging stays)
  {
    name: 'q-held-selected',
    x: -28,
    z: -26.5,
    zoom: 2.4,
    yaw: Q,
    hour: 11,
    weather: 'clear',
    cutaway: 'on',
    prep: `const s = wf.game.getState().sim.state; const a = s.forklifts['FL-01']; const b = s.forklifts['FL-02'];
      for (const k of Object.values(s.forklifts)) if (k !== a && k !== b && Math.hypot(k.x + 28, k.z + 26.5) < 9) Object.assign(k, { x: -6 - k.id.charCodeAt(4) * 2.6, z: -27.5, prevX: -6 - k.id.charCodeAt(4) * 2.6, prevZ: -27.5, heading: -Math.PI / 2, prevHeading: -Math.PI / 2 });
      Object.assign(b, { x: -30.4, z: -29.2, prevX: -30.4, prevZ: -29.2, heading: -Math.PI / 2, prevHeading: -Math.PI / 2, speed: 0, locks: ['aisle:A2'], waitingFor: null, status: 'moving', parked: 0, parkedAt: null, chargerId: null });
      s.locks['aisle:A2'] = b.id;
      Object.assign(a, { x: -27.0, z: -25.05, prevX: -27.0, prevZ: -25.05, heading: Math.PI, prevHeading: Math.PI, speed: 0, locks: [], waitingFor: 'aisle:A2', status: 'queued', blockedFor: 14, parked: 0, parkedAt: null, chargerId: null, steps: [], stepIndex: 0 });
      s.lockQueue['aisle:A2'] = [a.id];
      wf.ui.getState().select({ kind: 'forklift', id: a.id });`,
  },
  // a dock whose truck's load waits for that full aisle, the dock selected (with --hud: its panel says why)
  {
    name: 'r-dock-waits',
    x: -28,
    z: -21,
    zoom: 1.9,
    yaw: Q,
    hour: 11,
    weather: 'clear',
    cutaway: 'on',
    prep: `const s = wf.game.getState().sim.state; const b = s.forklifts['FL-02'];
      Object.assign(b, { x: -30.4, z: -29.2, prevX: -30.4, prevZ: -29.2, heading: -Math.PI / 2, prevHeading: -Math.PI / 2, speed: 0, locks: ['aisle:A2'], waitingFor: null, status: 'moving', parked: 0, parkedAt: null, chargerId: null });
      s.locks['aisle:A2'] = b.id;
      const t = Object.values(s.trucks).find((x) => x.assignedDock && ['loading', 'unloading', 'waiting'].includes(x.status) && Object.values(s.tasks).some((k) => k.truckId === x.id));
      if (t) {
        t.status = 'waiting';
        for (const k of Object.values(s.tasks)) if (k.truckId === t.id) Object.assign(k, { status: 'pending', forkliftId: null, heldBy: 'aisle:A2', blockedReason: 'Aisle 2 has 2 forklifts in it or on their way, all it takes at once: the job starts when one is through' });
        for (const f of Object.values(s.forklifts)) if (f.taskId && s.tasks[f.taskId]?.truckId === t.id) f.taskId = null;
        wf.ui.getState().select({ kind: 'dock', id: t.assignedDock });
      }`,
  },
  // the Operations view (the camera bar's warehouse button, I) from the default view, the roof setting left closed: it
  // frames the site from its layout and lifts the roof for itself
  ...[
    { name: 's-operations', hour: 11, weather: 'clear' },
    { name: 't-operations-night', hour: 22.5, weather: 'clear' },
    { name: 'u-operations-rain', hour: 14, weather: 'rain' },
    { name: 'v-operations-yaw2', hour: 11, weather: 'clear', yaw: Q + Math.PI / 2 },
    { name: 'w-operations-live', hour: 11, weather: 'clear', run: 6 },
  ].map((o) => ({ x: -21, z: -8, zoom: 1.12, yaw: Q, cutaway: 'off', prep: "wf.ui.getState().requestCamera({ kind: 'operations' });", ...o })),
  // the traffic heat map over the Operations view after two game hours of the save's own play (the game is held, so
  // the record is the save's plus those two hours; with --hud the busiest zones are named on the floor)
  {
    name: 'x-heatmap',
    x: -21,
    z: -8,
    zoom: 1.12,
    yaw: Q,
    hour: 11,
    weather: 'clear',
    cutaway: 'off',
    prep: `const g = wf.game.getState(); for (let i = 0; i < 21600; i++) { g.network.tick(); if (i % 60 === 0) g.network.drainEffects(); } g.bump();
      wf.ui.getState().setHeatmap(true); wf.ui.getState().requestCamera({ kind: 'operations' });`,
  },
];
// The amber "what holds it up" marker from other angles, further out and with the roof kept on (`--only=` picks them):
// the forklift at the root of the wait stands deep in aisle 2, behind the racks from some angles.
for (const base of SHOTS.filter((x) => x.name === 'q-held-selected' || x.name === 'r-dock-waits')) {
  const tag = base.name[0];
  SHOTS.push(
    { ...base, name: `${tag}-yaw2`, yaw: Q + Math.PI / 2 },
    { ...base, name: `${tag}-yaw3`, yaw: Q + Math.PI },
    { ...base, name: `${tag}-yaw4`, yaw: Q + (3 * Math.PI) / 2 },
    { ...base, name: `${tag}-far`, zoom: 1.3 },
    { ...base, name: `${tag}-roof-on`, zoom: 1.3, cutaway: 'off' },
  );
}
const PICKED = SHOTS.filter((s) => !only || only.includes(s.name));

const dir = mkdtempSync(path.join(tmpdir(), 'wareflow-shots-'));
const save = path.resolve(opt('save') ?? path.join(dir, 'save.json'));
if (!existsSync(save)) execFileSync(process.execPath, [path.join(root, 'node_modules', 'tsx', 'dist', 'cli.mjs'), path.join(root, 'scripts', 'bench-save.ts'), save], { stdio: 'inherit' });

const { createServer } = await import('vite');
const server = await createServer({ root, configFile: path.join(root, 'vite.config.ts'), server: { port: 5199, strictPort: true, open: false }, logLevel: 'warn' });
await server.listen();
try {
  const shots = path.join(dir, 'shots.json');
  writeFileSync(shots, JSON.stringify(PICKED));
  const electron = (await import('electron')).default;
  // not spawnSync: the development server answers the game's requests from this process meanwhile
  const child = spawn(electron, [path.join(root, 'scripts', 'world-shots', 'main.mjs'), '--force-device-scale-factor=1'], {
    env: { ...process.env, SHOTS_URL: 'http://localhost:5199/', SHOTS_SAVE: save, SHOTS_OUT: out, SHOTS_LIST: shots, SHOTS_QUALITY: quality, SHOTS_HUD: hud ? '1' : '', SHOTS_TOGGLES: toggles, SHOTS_PROFILE: path.join(dir, 'profile') },
    stdio: 'inherit',
  });
  const timer = setTimeout(() => child.kill(), 300_000);
  const code = await new Promise((done) => child.on('exit', (c, sig) => done(c ?? sig)));
  clearTimeout(timer);
  if (code !== 0) console.log(`electron exited with ${code}`);
} finally {
  await server.close();
  rmSync(dir, { recursive: true, force: true, maxRetries: 5, retryDelay: 400 });
}
