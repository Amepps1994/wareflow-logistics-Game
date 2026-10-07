/**
 * Headless acceptance test for the WareFlow simulation (brief section 41).
 * Run with `npm run sim:test`. Prints the event timeline and a pass/fail list.
 */
import { createInitialState } from '../src/game/simulation/createInitialState';
import { Simulation } from '../src/game/simulation/Simulation';
import { createCommands } from '../src/game/simulation/commands';
import { getLayout } from '../src/game/layout/siteLayout';
import { stockOnHand } from '../src/game/simulation/helpers';
import { onTimeRate, dockUtilization } from '../src/game/systems/metricsSystem';
import { clockString } from '../src/utils/format';

const sim = new Simulation(createInitialState({ tutorial: true }));
const cmd = createCommands(sim);
const s = () => sim.state;
const L = () => getLayout(s().upgrades);
const log = (msg: string) => console.log(`[${s().time.toFixed(1).padStart(6)}s ${clockString(s().time)}] ${msg}`);
const checks: { name: string; ok: boolean; note?: string }[] = [];
const check = (name: string, ok: boolean, note = '') => checks.push({ name, ok, note });

// --- starting state ---------------------------------------------------------------
const st = s();
check('Starting cash is $25,000', st.economy.cash === 25000, `$${st.economy.cash}`);
check('Dock 1 occupied', st.docks.D1?.status === 'occupied');
check('Dock 2 available', st.docks.D2?.status === 'available');
check('Dock 3 available', st.docks.D3?.status === 'available');
check('FL-01 idle', st.forklifts['FL-01']?.taskId === null);
const fl2Task = st.forklifts['FL-02']?.taskId ? st.tasks[st.forklifts['FL-02']!.taskId!] : undefined;
check('FL-02 loading Dock 1', fl2Task?.type === 'load' && fl2Task.dockId === 'D1');
check('TRK-2481 inbound with 8 pallets', st.trucks['TRK-2481']?.cargo.length === 8 && st.trucks['TRK-2481']?.direction === 'inbound');
log(`start: stock=${stockOnHand(st, L())} units, cash=$${st.economy.cash}`);

cmd.tutorialAdvance(2); // player clicked the truck

const trk = () => s().trucks['TRK-2481'];
const shipId = st.trucks['TRK-2481']!.shipmentId;
let lastStatus = '';
let lastFl = '';
let lastStock = stockOnHand(s(), L());
let assignedAt = -1;
let arrivedGate = false;
let drovePositions: number[] = [];
let unloadPicks = 0;
let fl1GotUnload = false;
let stockIncreases = 0;
let stockIncreasedWhileOnForks = false;
let revenueBefore = 0;
let deliveredAt = -1;
let leftAt = -1;
let dock2FreeAt = -1;
let progressSeen = 0;
let completedBefore = s().metrics.completedToday;
let maxCargoDropPerTick = 0;

for (let i = 0; i < 30 * 60 * 12; i++) {
  const prevCargo = trk()?.cargo.length ?? 0;
  sim.tick();
  const t = trk();
  const sh = s().shipments[shipId];
  if (t) {
    const drop = prevCargo - t.cargo.length;
    maxCargoDropPerTick = Math.max(maxCargoDropPerTick, drop);
    if (t.status !== lastStatus) {
      log(`TRK-2481 → ${t.status} @ (${t.pts[0]!.x.toFixed(1)}, ${t.pts[0]!.z.toFixed(1)}) dock=${t.assignedDock ?? '-'} cargo=${t.cargo.length}`);
      lastStatus = t.status;
    }
    if (t.status === 'waitingAtGate' && t.checkedIn && assignedAt < 0) {
      arrivedGate = true;
      revenueBefore = s().economy.revenueTotal;
      const r = cmd.assignDock('TRK-2481', 'D2');
      log(`PLAYER: Assign Dock 2 → ${r.ok ? 'ok' : 'FAILED'}: ${r.message}`);
      assignedAt = s().time;
    }
    if (t.status === 'movingToDock' || t.status === 'docking') drovePositions.push(t.pts[0]!.x + t.pts[0]!.z);
    const prog = sh ? (sh.totalPallets - t.cargo.length) / sh.totalPallets : 0;
    progressSeen = Math.max(progressSeen, prog);
  }
  const f1 = s().forklifts['FL-01']!;
  const task = f1.taskId ? s().tasks[f1.taskId] : undefined;
  if (task?.type === 'unload' && task.truckId === 'TRK-2481') fl1GotUnload = true;
  const fl = `${f1.status}:${task?.type ?? '-'}`;
  if (fl !== lastFl) {
    log(`FL-01 → ${f1.status}${task ? ` (${task.type} ${task.palletId ?? ''})` : ''} battery=${f1.battery.toFixed(0)}% pos=(${f1.x.toFixed(1)}, ${f1.z.toFixed(1)})`);
    lastFl = fl;
  }
  const stock = stockOnHand(s(), L());
  if (stock !== lastStock) {
    const onForks = Object.values(s().forklifts).filter((f) => f.carried && s().pallets[f.carried]?.shipmentId === shipId).length;
    log(`  stock ${lastStock} → ${stock} (${stock > lastStock ? '+' : ''}${stock - lastStock})`);
    if (stock > lastStock) stockIncreases++;
    void onForks;
    lastStock = stock;
  }
  // pallets in flight must not be counted
  for (const f of Object.values(s().forklifts)) {
    if (f.carried && s().pallets[f.carried]?.shipmentId === shipId && stock !== lastStock) stockIncreasedWhileOnForks = true;
  }
  if (sh && sh.status === 'delivered' && deliveredAt < 0) {
    deliveredAt = s().time;
    log(`SHP ${sh.id} → delivered; revenue +$${s().economy.revenueTotal - revenueBefore}`);
  }
  if (t && t.status === 'leaving' && leftAt < 0) {
    leftAt = s().time;
    log(`TRK-2481 pulling out; Dock 2 = ${s().docks.D2!.status}`);
  }
  if (leftAt > 0 && dock2FreeAt < 0 && s().docks.D2!.truckId !== 'TRK-2481') {
    dock2FreeAt = s().time;
    log(`Dock 2 → ${s().docks.D2!.status}`);
  }
  if (!t && leftAt > 0) {
    log('TRK-2481 left the map');
    break;
  }
}

const sh = s().shipments[shipId];
unloadPicks = sh?.picked ?? 0;
check('A. TRK-2481 arrives at the gate', arrivedGate);
check('C/D. Assign Dock 2 accepted, truck drives there', assignedAt > 0 && drovePositions.length > 30);
check('E. FL-01 receives unloading tasks', fl1GotUnload);
check('G. Pallets unloaded one at a time', maxCargoDropPerTick <= 1 && unloadPicks === 8, `picked=${unloadPicks}`);
check('H/I. Stock rises only as pallets reach storage', stockIncreases >= 8 && !stockIncreasedWhileOnForks, `${stockIncreases} increases`);
check('J. Truck progress reaches 100%', progressSeen >= 1);
check('K. Shipment delivered', deliveredAt > 0);
check('L. TRK-2481 leaves', leftAt > 0 && !s().trucks['TRK-2481']);
check('M. Revenue added', s().economy.revenueTotal > revenueBefore, `+$${s().economy.revenueTotal - revenueBefore}`);
check('N. Dock 2 available again', dock2FreeAt > 0 && (s().docks.D2!.truckId === null || s().docks.D2!.truckId !== 'TRK-2481'));
check('O. Metrics updated', s().metrics.completedToday > completedBefore && s().metrics.turnaroundSamples.length > 6, `completed=${s().metrics.completedToday} onTime=${(onTimeRate(s()) * 100).toFixed(1)}% dockUtil=${(dockUtilization(s()) * 100).toFixed(0)}%`);
check('Tutorial reached step 4', s().tutorial.step >= 4, `step=${s().tutorial.step}`);

console.log('\n' + checks.map((c) => `${c.ok ? 'PASS' : 'FAIL'}  ${c.name}${c.note ? `  (${c.note})` : ''}`).join('\n'));
const failed = checks.filter((c) => !c.ok).length;
console.log(`\n${checks.length - failed}/${checks.length} checks passed`);
const proc = (globalThis as { process?: { exitCode?: number } }).process;
if (failed && proc) proc.exitCode = 1;
