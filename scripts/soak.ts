/**
 * Long-run stability test: autopilot only, events auto-resolved.
 * Usage: npm run sim:soak -- [simMinutes=60] [upgrades=a,b] [seed] [storage=nearest|demand|grouped] [level]
 */
import { createInitialState } from '../src/game/simulation/createInitialState';
import { Simulation } from '../src/game/simulation/Simulation';
import { createCommands } from '../src/game/simulation/commands';
import { getLayout } from '../src/game/layout/siteLayout';
import { stockOnHand, storageCounts } from '../src/game/simulation/helpers';
import { onTimeRate, throughputPerHour, average, dockUtilization, forkliftUtilization } from '../src/game/systems/metricsSystem';
import { clockString } from '../src/utils/format';
import type { SlottingStrategy, UpgradeId } from '../src/types/game';
import { travelPerMove } from '../src/game/systems/slottingSystem';

const argv = ((globalThis as { process?: { argv: string[] } }).process?.argv ?? []).slice(2);
const minutes = Number(argv[0] ?? 60);
const upgrades = (argv[1] ?? '').split(',').filter(Boolean) as UpgradeId[];
const seed = Number(argv[2] || 20481);
const storage = (argv[3] || 'nearest') as SlottingStrategy;
const level = Number(argv[4] || 0);

const sim = new Simulation(createInitialState({ tutorial: false, seed }));
const cmd = createCommands(sim);
const s = () => sim.state;
if (level > s().progress.level) {
  s().progress.level = level;
  console.log('network level', level);
}
if (storage !== 'nearest') console.log('storage', storage, cmd.setSlotting(storage).message);
for (const u of upgrades) {
  s().economy.cash += 60000;
  console.log('upgrade', u, cmd.purchaseUpgrade(u).message);
}
const t0 = Date.now();
let lastReport = 0;
const lastChange = new Map<string, { key: string; since: number }>();
let stuckReports = 0;

for (let i = 0; i < minutes * 60 * 30; i++) {
  sim.tick();
  sim.drainEffects();
  for (const ev of s().events) {
    if (!ev.resolved && s().time - ev.createdAt > 6) cmd.resolveEvent(ev.id, ev.options[(ev.id.length + i) % ev.options.length]!.id);
  }
  if (i % 30 === 0) {
    for (const t of Object.values(s().trucks)) {
      if (!t.spawned) continue;
      const key = `${t.status}|${t.pts[0]!.x.toFixed(0)},${t.pts[0]!.z.toFixed(0)}|${t.cargo.length}`;
      const prev = lastChange.get(t.id);
      if (!prev || prev.key !== key) lastChange.set(t.id, { key, since: s().time });
    }
    for (const f of Object.values(s().forklifts)) {
      const key = `${f.status}|${f.x.toFixed(0)},${f.z.toFixed(0)}|${f.taskId}|${f.stepIndex}`;
      const prev = lastChange.get(f.id);
      if (!prev || prev.key !== key) lastChange.set(f.id, { key, since: s().time });
    }
  }
  if (s().time - lastReport >= 120) {
    lastReport = s().time;
    const L = getLayout(s());
    const trucks = Object.values(s().trucks).filter((t) => t.spawned);
    const by: Record<string, number> = {};
    for (const t of trucks) by[t.status] = (by[t.status] ?? 0) + 1;
    const fl = Object.values(s().forklifts).map((f) => `${f.id}:${f.status}:${f.battery.toFixed(0)}%`).join(' ');
    const pending = Object.values(s().tasks).filter((t) => t.status === 'pending');
    const reasons: Record<string, number> = {};
    for (const p of pending) reasons[`${p.type}:${p.blockedReason || 'ok'}`] = (reasons[`${p.type}:${p.blockedReason || 'ok'}`] ?? 0) + 1;
    const c = storageCounts(s(), L);
    console.log(
      `[${clockString(s().time)} d${s().day}] cash=$${Math.round(s().economy.cash)} rev=${Math.round(s().economy.revenueTotal)} cost=${Math.round(s().economy.costsTotal)} pen=${Math.round(s().economy.penaltiesTotal)} rep=${s().reputation.toFixed(1)} lvl=${s().progress.level} xp=${s().progress.xp} onTime=${(onTimeRate(s()) * 100).toFixed(1)}% stock=${stockOnHand(s(), L)} util=${c.used}/${c.capacity} thr=${throughputPerHour(s())}/h turn=${average(s().metrics.turnaroundSamples).toFixed(0)}min dock=${(dockUtilization(s()) * 100).toFixed(0)}% fl=${(forkliftUtilization(s()) * 100).toFixed(0)}%`,
    );
    console.log(`     trucks ${JSON.stringify(by)} | ${fl}`);
    console.log(`     pending ${JSON.stringify(reasons)} | pallets=${Object.keys(s().pallets).length} tasks=${Object.keys(s().tasks).length} ships=${Object.keys(s().shipments).length} events=${s().events.length}`);
    for (const [id, st] of lastChange) {
      const idle = st.key.startsWith('idle') || st.key.startsWith('charging') || st.key.includes('queued') || st.key.startsWith('waitingAtGate');
      if (s().time - st.since > 300 && !idle && (s().trucks[id] || s().forklifts[id])) {
        console.log(`     STUCK? ${id} ${st.key} for ${(s().time - st.since).toFixed(0)}s ${s().trucks[id]?.note ?? ''}`);
        stuckReports++;
      }
    }
  }
  if (s().gameOver) {
    console.log('GAME OVER');
    break;
  }
}
const tpm = travelPerMove(s());
console.log(`travel per pallet move: today ${tpm.today?.toFixed(1) ?? '—'} m over ${s().metrics.travelMovesToday} moves (yesterday ${tpm.yesterday?.toFixed(1) ?? '—'} m); re-slots today ${s().slotting.movesToday}`);
console.log(`done: ${minutes} sim minutes in ${((Date.now() - t0) / 1000).toFixed(1)}s real; stuck reports=${stuckReports}`);
console.log(s().notifications.slice(0, 14).map((n) => `  ${n.severity}: ${n.title} — ${n.body}`).join('\n'));
