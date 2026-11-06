/**
 * Runs the TypeScript simulation headless from some of the view tests' openings and dumps what the soundscape
 * (src/game/audio/soundscape.ts) makes of the state at a few ticks, for the C# port's SoundscapeTests to compare value
 * for value:
 *   npx.cmd tsx unity/Sim/Dump/soundscape-dump.ts <out.json>   (from the repository root; gzip the output for the fixtures)
 * At each checkpoint the soundscape is read for several listener views: the reset view, the whole site, the building's
 * middle (part inside, in the rain), the first forklift at work, the first truck on the map and the first load moving on
 * a conveyor (each zoomed in, turned, some inside and in the rain), and the reset view paused in the rain. Each view is
 * written beside what it heard, so the C# test reads the same views back. Keep the two in step.
 */
import { writeFileSync } from 'node:fs';
import { createInitialState } from '../../../src/game/simulation/createInitialState';
import { Simulation } from '../../../src/game/simulation/Simulation';
import type { GameState } from '../../../src/types/game';
import { getLayout } from '../../../src/game/layout/siteLayout';
import { conveyorDocks, conveyorNet, pointAt } from '../../../src/game/layout/conveyors';
import { conveyorLevel, loopLevels, soundscape, type ListenerView } from '../../../src/game/audio/soundscape';

const outPath = process.argv[2] ?? 'soundscape-ts.json';

const DAY = 259200;

/** Ticks at which the soundscape is read: the yard filling up, then every sixteenth of the first day. */
const CHECKPOINTS = [600, 3000, 10000, ...Array.from({ length: 16 }, (_, k) => ((k + 1) * DAY) / 16)];

const scenarios: { name: string; make: () => GameState }[] = [
  { name: 'classic', make: () => createInitialState({ tutorial: false, seed: 20481 }) },
  { name: 'classic-77', make: () => createInitialState({ tutorial: false, seed: 77 }) },
  { name: 'unit', make: () => createInitialState({ tutorial: false, seed: 20481, start: 'unit' }) },
  { name: 'unit-5', make: () => createInitialState({ tutorial: false, seed: 5, start: 'unit' }) },
];

interface Heard {
  view: ListenerView;
  paused: boolean;
  rain: number;
}

/** The views read at a checkpoint (SoundscapeTests reads them back from the fixture). */
function views(s: GameState): Heard[] {
  const L = getLayout(s);
  const b = L.building;
  const o: Heard[] = [
    { view: { x: -21, z: -8, zoom: 1.12, yaw: Math.PI / 4 }, paused: false, rain: 0 },
    { view: { x: -8, z: -2, zoom: 0.62 }, paused: false, rain: 0 },
    { view: { x: (b.x0 + b.x1) / 2, z: (b.z0 + b.z1) / 2, zoom: 1.4, yaw: 2.2, indoor: 0.7 }, paused: false, rain: 0.8 },
  ];
  const f = Object.values(s.forklifts).find((x) => Math.abs(x.speed) > 0.3) ?? Object.values(s.forklifts)[0];
  if (f) o.push({ view: { x: f.x + 3, z: f.z - 2, zoom: 1.8, yaw: Math.PI / 4 + Math.PI, indoor: 1 }, paused: false, rain: 0.35 });
  const t = Object.values(s.trucks).find((x) => x.spawned && x.pts.length);
  if (t) o.push({ view: { x: t.pts[0]!.x - 4, z: t.pts[0]!.z + 6, zoom: 2.4, yaw: 1 }, paused: false, rain: 0 });
  // a load moving on a conveyor, if any is: the rollers' sound
  const docks = conveyorDocks(s.docks);
  const net = docks.length ? conveyorNet(L, docks) : null;
  for (const p of Object.values(s.pallets)) {
    if (!net || p.loc.kind !== 'conveyor' || p.loc.s === p.loc.ps) continue;
    const seg = net.segments[p.loc.seg];
    if (!seg) continue;
    const at = pointAt(seg, p.loc.s);
    o.push({ view: { x: at.x + 1.5, z: at.z, zoom: 1.6, yaw: 0.4, indoor: 0.9 }, paused: false, rain: 0.2 });
    break;
  }
  o.push({ view: { x: -21, z: -8, zoom: 1.12, yaw: Math.PI / 4, indoor: 0.3 }, paused: true, rain: 0.5 });
  return o;
}

function heard(s: GameState): unknown {
  return views(s).map((h) => ({
    ...h,
    soundscape: soundscape(s, h.view, h.paused, h.rain),
    loopLevels: loopLevels(s, h.view, h.paused, h.rain),
    conveyor: conveyorLevel(s, h.view),
  }));
}

const out: Record<string, { tick: number; heard: unknown }[]> = {};
for (const sc of scenarios) {
  const sim = new Simulation(sc.make());
  const shots: { tick: number; heard: unknown }[] = [];
  let i = 0;
  const started = Date.now();
  for (const at of CHECKPOINTS) {
    while (i < at) {
      sim.tick();
      if (i % 60 === 0) sim.drainEffects();
      i++;
    }
    shots.push({ tick: at, heard: JSON.parse(JSON.stringify(heard(sim.state))) });
  }
  out[sc.name] = shots;
  console.log(`${sc.name}: ${shots.length} snapshots to tick ${i} in ${((Date.now() - started) / 1000).toFixed(1)} s`);
}
writeFileSync(outPath, JSON.stringify(out));
console.log(`wrote ${outPath}`);
