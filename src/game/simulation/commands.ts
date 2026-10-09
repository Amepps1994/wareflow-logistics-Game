/**
 * Player (and debug) commands. Every action the UI can take goes through here,
 * validates against the current state and returns a human-readable result.
 * Commands mutate the simulation state directly; the store then bumps its
 * version so the HUD refreshes.
 */
import type { DockMode, Forklift, GameState, ShiftId, SlottingStrategy, StaffRole, TaskPolicy, UpgradeId } from '../../types/game';
import type { Simulation } from './Simulation';
import { makeContext, type SimContext } from './context';
import { TICK, ECONOMY, FORKLIFT } from '../config/balance';
import { UPGRADE_BY_ID, upgradeCost } from '../config/upgrades';
import { LEVELS, levelDef } from '../config/levels';
import { effectiveFixtures, upgradeLimit } from '../config/sites';
import { HEADINGS } from '../layout/siteLayout';
import { createForklift, createTask } from '../entities/factories';
import { isDockedStatus, notify, spend, specOf, findStorageSlot, slotAccepts } from './helpers';
import { syncLayoutState } from './createInitialState';
import { dispatchToDock, sendToExit, sendToStall, truckAtRest, setTruckStatus } from '../systems/truckSystem';
import { finishAtDock } from '../systems/dockSystem';
import { resolveEvent as resolveEventImpl } from '../systems/eventSystem';
import {
  cancelTask,
  compileDropSteps,
  compileHoldSteps,
  forkliftAvailable,
  leaveCharger,
  moveSteps,
  startTask,
} from '../systems/taskSystem';
import { cancelTaskBack, doDrop, finishTask, freeCharger, sendToCharger } from '../systems/forkliftSystem';
import { scheduleInbound, scheduleOutbound } from '../systems/scheduleSystem';
import { deliverOutbound } from '../systems/shipmentSystem';
import { nearestNode } from '../pathfinding/navGraph';
import { product } from '../../data/products';
import { refreshActiveSkus } from '../systems/progressionSystem';
import { ensureTractor, returnTractor, sendTractorTo } from '../systems/yardSystem';
import { crewed, syncRoster } from '../systems/staffSystem';
import { ROLES, ROLE_LABEL, ROLE_PLURAL, SHIFT_BY_ID, SHIFT_IDS, STAFF } from '../config/staff';

export interface CommandResult {
  ok: boolean;
  message: string;
}

const ok = (message: string): CommandResult => ({ ok: true, message });
const fail = (message: string): CommandResult => ({ ok: false, message });

export type Commands = ReturnType<typeof createCommands>;

export function createCommands(sim: Simulation) {
  const ctx = (): SimContext => makeContext(sim.state, sim.effects, TICK);
  const S = (): GameState => sim.state;

  // -------------------------------------------------------------------------
  // Trucks
  // -------------------------------------------------------------------------

  function assignDock(truckId: string, dockId: string): CommandResult {
    const s = S();
    const c = ctx();
    const t = s.trucks[truckId];
    const d = s.docks[dockId];
    if (!t) return fail('That truck has left the site.');
    if (!d) return fail('Unknown dock.');
    if (t.assignedDock === dockId) return ok(`${t.id} is already assigned to Dock ${d.number}.`);
    if (t.status === 'movingToDock' || t.status === 'docking' || isDockedStatus(t)) return fail(`${t.id} is already committed to Dock ${t.assignedDock?.slice(1)}.`);
    if (t.status === 'leaving' || t.status === 'inTransit' || t.status === 'completed') return fail(`${t.id} is leaving the site.`);
    if (d.status === 'offline') return fail(`Dock ${d.number} is offline.`);
    // give up any previous reservation or queue place
    if (t.assignedDock) {
      const prev = s.docks[t.assignedDock];
      if (prev) {
        prev.queue = prev.queue.filter((q) => q !== t.id);
        if (prev.truckId === t.id) {
          prev.truckId = null;
          prev.status = 'available';
        }
      }
    }
    t.assignedDock = dockId;
    t.manual = true;
    t.hold = false;
    t.tutorial = false;
    if (!d.truckId) {
      d.truckId = t.id;
      d.status = 'reserved';
      if (truckAtRest(t)) dispatchToDock(c, t);
      c.fx.push({ type: 'sound', id: 'click' });
      return ok(`${t.id} → Dock ${d.number}`);
    }
    if (!d.queue.includes(t.id)) {
      if (t.priority) d.queue.unshift(t.id);
      else d.queue.push(t.id);
    }
    if (truckAtRest(t) === 'gate') sendToStall(c, t);
    return ok(`Dock ${d.number} is busy: ${t.id} queued (position ${d.queue.indexOf(t.id) + 1}).`);
  }

  function holdTruck(truckId: string, hold: boolean): CommandResult {
    const s = S();
    const t = s.trucks[truckId];
    if (!t) return fail('That truck has left the site.');
    t.hold = hold;
    t.manual = true;
    if (hold && t.assignedDock && !isDockedStatus(t) && t.status !== 'movingToDock' && t.status !== 'docking') {
      const d = s.docks[t.assignedDock];
      if (d && d.truckId === t.id) {
        d.truckId = null;
        d.status = 'available';
      }
      if (d) d.queue = d.queue.filter((q) => q !== t.id);
      t.assignedDock = null;
    }
    if (hold && truckAtRest(t) === 'gate') sendToStall(ctx(), t);
    return ok(hold ? `${t.id} is on hold.` : `${t.id} released.`);
  }

  function prioritizeTruck(truckId: string): CommandResult {
    const s = S();
    const t = s.trucks[truckId];
    if (!t) return fail('That truck has left the site.');
    t.priority = !t.priority;
    if (t.priority) {
      for (const d of Object.values(s.docks)) {
        if (d.queue.includes(t.id)) d.queue = [t.id, ...d.queue.filter((q) => q !== t.id)];
      }
      for (const task of Object.values(s.tasks)) if (task.truckId === t.id || task.shipmentId === t.shipmentId) task.priority += 40;
      return ok(`${t.id} prioritised: first in line for docks and forklifts.`);
    }
    for (const task of Object.values(s.tasks)) if (task.truckId === t.id || task.shipmentId === t.shipmentId) task.priority -= 40;
    return ok(`${t.id} back to normal priority.`);
  }

  function moveTruckToStaging(truckId: string): CommandResult {
    const s = S();
    const c = ctx();
    const t = s.trucks[truckId];
    if (!t) return fail('That truck has left the site.');
    const rest = truckAtRest(t);
    if (rest === 'stall') return ok(`${t.id} is already in staging.`);
    if (rest === 'dock') {
      const active = Object.values(s.tasks).some((k) => k.truckId === t.id && k.status === 'active');
      if (active) return fail(`A forklift is working ${t.id}; wait for it to finish.`);
      for (const k of Object.values(s.tasks)) if (k.truckId === t.id && k.status === 'pending') cancelTask(s, k);
    }
    if (rest !== 'gate' && rest !== 'dock') return fail(`${t.id} can't move to staging right now.`);
    if (!sendToStall(c, t)) return fail('All staging bays are full.');
    t.manual = true;
    return ok(`${t.id} → staging bay ${(t.stall ?? 0) + 1}`);
  }

  function departTruck(truckId: string): CommandResult {
    const s = S();
    const c = ctx();
    const t = s.trucks[truckId];
    if (!t) return fail('That truck has left the site.');
    const rest = truckAtRest(t);
    if (!rest) return fail(`${t.id} can only leave from the gate, staging or a dock.`);
    const sh = s.shipments[t.shipmentId];
    if (rest === 'dock') {
      const active = Object.values(s.tasks).some((k) => k.truckId === t.id && k.status === 'active' && k.to.kind === 'truck');
      if (active) return fail(`A forklift is loading ${t.id}; wait a moment.`);
      t.manual = true;
      if (t.direction === 'outbound' && sh && sh.loaded < sh.totalPallets) {
        notify(c, 'warning', `${t.id} dispatched part-loaded`, `${sh.loaded}/${sh.totalPallets} pallets. Revenue is pro-rated and the customer will notice.`, { kind: 'truck', id: t.id });
      }
      if (t.direction === 'inbound' && sh && t.cargo.length > 0) {
        notify(c, 'warning', `${t.id} sent away with ${t.cargo.length} pallets`, 'The rest of the delivery is refused and goes back to the supplier.', { kind: 'truck', id: t.id });
        sh.totalPallets = sh.picked;
        if (sh.status !== 'delivered') {
          sh.status = 'delivered';
          sh.steps.delivered = s.time;
        }
      }
      finishAtDock(c, t);
      return ok(`${t.id} is leaving.`);
    }
    if (t.direction === 'outbound' && sh && sh.status !== 'delivered') {
      // never loaded: the order is cancelled and its allocations released
      sh.status = 'cancelled';
      for (const pid of sh.palletIds) {
        const p = s.pallets[pid];
        if (p && p.shipmentId === sh.id && p.loc.kind !== 'truck') p.shipmentId = null;
      }
      for (const k of Object.values(s.tasks)) if (k.shipmentId === sh.id && k.status === 'pending') cancelTask(s, k);
      s.reputation = Math.max(0, s.reputation - 4);
    } else if (t.direction === 'inbound' && sh && sh.status !== 'delivered') {
      sh.status = 'cancelled';
      s.reputation = Math.max(0, s.reputation - 3);
    }
    sendToExit(c, t);
    t.manual = true;
    return ok(`${t.id} turned away.`);
  }

  // -------------------------------------------------------------------------
  // Forklifts
  // -------------------------------------------------------------------------

  function readyForOrders(s: GameState, f: Forklift): string | null {
    if (f.brokenUntil > s.time) return `${f.id} is broken down.`;
    if (!crewed(s, f)) return `${f.id} has no operator aboard. Crew it in the Staff tab.`;
    if (f.battery <= FORKLIFT.criticalBattery) return `${f.id}'s battery is flat; send it to charge.`;
    return null;
  }

  /** Clear whatever the forklift was doing (only when it carries nothing). */
  function interrupt(c: SimContext, f: Forklift): boolean {
    const s = c.s;
    if (f.carried) return false;
    if (f.taskId) {
      const task = s.tasks[f.taskId];
      if (task) cancelTaskBack(c, f, task);
    } else {
      for (const z of f.locks) if (s.locks[z] === f.id) delete s.locks[z];
      f.locks = [];
      if (f.waitingFor) {
        s.lockQueue[f.waitingFor] = (s.lockQueue[f.waitingFor] ?? []).filter((x) => x !== f.id);
        f.waitingFor = null;
      }
    }
    if (f.chargerId) leaveCharger(s, f);
    f.steps = [];
    f.stepIndex = 0;
    f.stepProgress = 0;
    f.parkedAt = null;
    return true;
  }

  function forkliftPickUp(forkliftId: string, palletId: string): CommandResult {
    const s = S();
    const c = ctx();
    const f = s.forklifts[forkliftId];
    const p = s.pallets[palletId];
    if (!f || !p) return fail('Not available.');
    const why = readyForOrders(s, f);
    if (why) return fail(why);
    if (f.carried) return fail(`${f.id} is already carrying ${f.carried}.`);
    if (p.loc.kind === 'forklift') return fail(`${p.id} is already on ${p.loc.forkliftId}.`);
    if (p.loc.kind === 'truck') {
      const t = s.trucks[p.loc.truckId];
      if (!t || !isDockedStatus(t) || t.direction !== 'inbound') return fail('That pallet is inside a truck that is not unloading.');
    }
    if (p.taskId) {
      const existing = s.tasks[p.taskId];
      if (existing?.status === 'active') return fail(`${existing.forkliftId} is already moving ${p.id}.`);
      if (existing) cancelTask(s, existing);
    }
    if (!interrupt(c, f)) return fail(`${f.id} is carrying a pallet; drop it first.`);
    const from = p.loc.kind === 'truck' ? { kind: 'truck' as const, truckId: p.loc.truckId } : { kind: 'slot' as const, slotId: p.loc.slotId };
    const truck = p.loc.kind === 'truck' ? s.trucks[p.loc.truckId] : undefined;
    const task = createTask(s, 'move', from, { kind: 'storage' }, {
      palletId: p.id,
      manual: true,
      priority: 90,
      truckId: truck?.id ?? null,
      shipmentId: p.shipmentId,
      dockId: truck?.assignedDock ?? null,
    });
    task.status = 'active';
    task.forkliftId = f.id;
    task.startedAt = s.time;
    f.taskId = task.id;
    f.manual = true;
    f.steps = compileHoldSteps(c, f, task, s.time + 40);
    f.stepIndex = 0;
    f.stepProgress = 0;
    c.fx.push({ type: 'sound', id: 'click' });
    return ok(`${f.id} → pick up ${p.id}. Then right-click a rack slot or dock to place it.`);
  }

  /** Drop the carried pallet (or the pallet of the current job) at a slot. */
  function forkliftStoreAt(forkliftId: string, slotId: string): CommandResult {
    const s = S();
    const c = ctx();
    const f = s.forklifts[forkliftId];
    if (!f) return fail('Not available.');
    const def = c.L.slots[slotId];
    const st = s.slots[slotId];
    if (!def || !st) return fail('Unknown location.');
    if (st.palletId) return fail('That position is occupied.');
    if (st.reservedBy) return fail('Another forklift is heading there.');
    const task = f.taskId ? s.tasks[f.taskId] : undefined;
    const pid = f.carried ?? task?.palletId ?? null;
    if (!task || !pid) return fail(`${f.id} has no pallet. Right-click a pallet to pick one up first.`);
    const p = s.pallets[pid]!;
    if (def.kind === 'rack' && !slotAccepts(def, p.sku)) return fail(`${product(p.sku).name} can't be stored there (${product(p.sku).storage} goods).`);
    if (task.destSlot && s.slots[task.destSlot]?.reservedBy === task.id) s.slots[task.destSlot]!.reservedBy = null;
    st.reservedBy = task.id;
    task.destSlot = slotId;
    task.to = { kind: 'slot', slotId };
    task.manual = true;
    if (f.carried) {
      f.steps = compileDropSteps(c, f, task);
      f.stepIndex = 0;
      f.stepProgress = 0;
    } else {
      // not picked yet: keep the pick part, then head for the new destination
      const pickIdx = f.steps.findIndex((x) => x.op === 'pick');
      if (pickIdx >= 0 && f.stepIndex <= pickIdx) {
        f.steps = f.steps.slice(0, pickIdx + 1).concat([{ op: 'hold', until: s.time }]);
      }
    }
    c.fx.push({ type: 'sound', id: 'click' });
    return ok(`${f.id} → store ${p.id} at ${def.label}`);
  }

  function forkliftDeliverToDock(forkliftId: string, dockId: string): CommandResult {
    const s = S();
    const c = ctx();
    const f = s.forklifts[forkliftId];
    const d = s.docks[dockId];
    if (!f || !d) return fail('Not available.');
    const task = f.taskId ? s.tasks[f.taskId] : undefined;
    const pid = f.carried;
    if (!task || !pid) return fail(`${f.id} isn't carrying anything.`);
    const p = s.pallets[pid]!;
    const t = d.truckId ? s.trucks[d.truckId] : undefined;
    if (t && isDockedStatus(t) && t.direction === 'outbound' && p.shipmentId === t.shipmentId) {
      if (task.destSlot && s.slots[task.destSlot]?.reservedBy === task.id) s.slots[task.destSlot]!.reservedBy = null;
      task.destSlot = null;
      task.to = { kind: 'truck', truckId: t.id };
      task.truckId = t.id;
      f.steps = compileDropSteps(c, f, task);
      f.stepIndex = 0;
      f.stepProgress = 0;
      return ok(`${f.id} → load ${p.id} onto ${t.id}`);
    }
    const dockDef = c.L.docks.find((x) => x.id === dockId);
    const free = dockDef?.stageSlots.find((sid) => !s.slots[sid]?.palletId && !s.slots[sid]?.reservedBy);
    if (!free) return fail(`Dock ${d.number}'s staging lane is full.`);
    return forkliftStoreAt(forkliftId, free);
  }

  function forkliftMoveTo(forkliftId: string, x: number, z: number): CommandResult {
    const s = S();
    const c = ctx();
    const f = s.forklifts[forkliftId];
    if (!f) return fail('Not available.');
    const why = readyForOrders(s, f);
    if (why) return fail(why);
    if (f.carried) return fail(`${f.id} is carrying a pallet: right-click a rack slot or dock to set it down.`);
    if (!interrupt(c, f)) return fail(`${f.id} is busy.`);
    const node = nearestNode(c.L, x, z, 'main');
    f.steps = moveSteps(c, f, node.id);
    f.stepIndex = 0;
    f.stepProgress = 0;
    f.manual = true;
    f.idleSince = s.time + 25; // stay put for a while before parking
    return ok(`${f.id} → moving`);
  }

  function forkliftCharge(forkliftId: string, chargerId?: string): CommandResult {
    const s = S();
    const c = ctx();
    const f = s.forklifts[forkliftId];
    if (!f) return fail('Not available.');
    if (f.brokenUntil > s.time) return fail(`${f.id} is broken down.`);
    if (f.chargerId && f.steps.some((x) => x.op === 'charge')) return ok(`${f.id} is already charging.`);
    if (!crewed(s, f)) return fail(`${f.id} has no operator aboard. Crew it in the Staff tab.`);
    if (f.carried) return fail(`${f.id} is carrying a pallet; it will charge after this job.`);
    const cid = chargerId ?? freeCharger(c);
    if (!cid) return fail('All chargers are busy.');
    if (!interrupt(c, f)) return fail(`${f.id} is busy.`);
    if (!sendToCharger(c, f, cid, 100)) return fail('That charger is busy.');
    f.manual = false;
    return ok(`${f.id} → charger ${cid}`);
  }

  function forkliftResume(forkliftId: string): CommandResult {
    const s = S();
    const f = s.forklifts[forkliftId];
    if (!f) return fail('Not available.');
    if (f.carried) return fail(`${f.id} is carrying a pallet; place it first.`);
    const c = ctx();
    interrupt(c, f);
    f.manual = false;
    f.chargeTarget = 0;
    f.idleSince = s.time;
    return ok(`${f.id} is available for work.`);
  }

  // -------------------------------------------------------------------------
  // Docks, settings, inventory
  // -------------------------------------------------------------------------

  function setDockMode(dockId: string, mode: DockMode): CommandResult {
    const d = S().docks[dockId];
    if (!d) return fail('Unknown dock.');
    d.mode = mode;
    return ok(`Dock ${d.number}: ${mode === 'any' ? 'inbound & outbound' : `${mode} only`}`);
  }

  const STRATEGY_TEXT: Record<SlottingStrategy, string> = {
    nearest: 'Storage: nearest free slot',
    demand: 'Storage: by demand (fast movers near the docks)',
    grouped: 'Storage: grouped by product',
  };

  function sendTractor(dockId: string): CommandResult {
    const s = S();
    if (!s.yard?.tractor) return fail('This site has no yard tractor.');
    const d = s.docks[dockId];
    if (!d) return fail('Unknown dock.');
    sendTractorTo(s, dockId);
    return ok(`YT-1 heading for Dock ${d.number}`);
  }

  function returnTractorToBay(): CommandResult {
    const s = S();
    if (!s.yard?.tractor) return fail('This site has no yard tractor.');
    if (s.yard.tractor.at === 'bay') return ok('YT-1 is already in its bay.');
    returnTractor(s);
    return ok('YT-1 returning to its bay');
  }

  // -------------------------------------------------------------------------
  // Staff and shifts
  // -------------------------------------------------------------------------

  function setAutoCrew(on: boolean): CommandResult {
    const s = S();
    const r = s.staffing.roster;
    if (r.autoCrew === on) return ok(on ? 'Every forklift is already crewed.' : 'Operator counts are already set by hand.');
    if (!on) {
      // start from what is crewed now
      const n = Object.keys(s.forklifts).length;
      for (const sh of SHIFT_IDS) r.counts[sh].operator = n;
    }
    r.autoCrew = on;
    syncRoster(s);
    return ok(on ? 'Every forklift crewed on every shift' : 'Set the operators per shift by hand');
  }

  function setStaffCount(shift: ShiftId, role: StaffRole, count: number): CommandResult {
    const s = S();
    const r = s.staffing.roster;
    if (!SHIFT_IDS.includes(shift) || !ROLES.includes(role)) return fail('Unknown shift or role.');
    if (role === 'operator' && r.autoCrew) return fail('Turn off "Crew every forklift" to set operators by hand.');
    const max = role === 'operator' ? Object.keys(s.forklifts).length : role === 'checker' ? STAFF.maxCheckers : STAFF.maxClerks;
    const n = Math.max(0, Math.min(max, Math.round(count)));
    if (n === r.counts[shift][role]) return ok(`${SHIFT_BY_ID[shift].label} shift: ${n} ${n === 1 ? ROLE_LABEL[role].toLowerCase() : ROLE_PLURAL[role].toLowerCase()}`);
    r.counts[shift][role] = n;
    syncRoster(s);
    return ok(`${SHIFT_BY_ID[shift].label} shift: ${n} ${n === 1 ? ROLE_LABEL[role].toLowerCase() : ROLE_PLURAL[role].toLowerCase()}`);
  }

  function setSlotting(strategy: SlottingStrategy): CommandResult {
    const s = S();
    if (!(strategy in STRATEGY_TEXT)) return fail('Unknown storage strategy.');
    s.slotting.strategy = strategy;
    return ok(STRATEGY_TEXT[strategy]);
  }

  function repairDock(dockId: string): CommandResult {
    const s = S();
    const d = s.docks[dockId];
    if (!d || d.status !== 'offline') return fail('Dock is not offline.');
    const ev = d.faultEventId ? s.events.find((e) => e.id === d.faultEventId && !e.resolved) : undefined;
    if (ev) {
      resolveEventImpl(ctx(), ev.id, 'repair');
      return ok(`Repair crew dispatched to Dock ${d.number}.`);
    }
    spend(ctx(), 800, `Repair Dock ${d.number}`);
    d.offlineUntil = Math.min(d.offlineUntil, s.time + 18);
    return ok(`Repair crew dispatched to Dock ${d.number}.`);
  }

  function setAutopilot(on: boolean): CommandResult {
    S().settings.autopilot = on;
    return ok(on ? 'Yard autopilot on: waiting trucks are assigned free docks.' : 'Yard autopilot off: you assign every dock.');
  }

  function setTaskPolicy(policy: TaskPolicy): CommandResult {
    const s = S();
    s.settings.taskPolicy = policy;
    return ok(policy === 'balanced' ? 'Forklifts balance inbound and outbound work.' : `Forklifts favour ${policy} work.`);
  }

  function setChargeThreshold(pct: number): CommandResult {
    S().settings.chargeThreshold = Math.max(10, Math.min(60, Math.round(pct)));
    return ok(`Forklifts charge below ${S().settings.chargeThreshold}%.`);
  }

  function reorderSku(sku: string): CommandResult {
    const s = S();
    const c = ctx();
    if (!s.activeSkus.includes(sku)) return fail('That product is not part of your contracts yet.');
    const pr = product(sku);
    if (pr.storage === 'cold' && !effectiveFixtures(s.siteId, s.upgrades).coldRoom) return fail('Build a cold room first.');
    spend(c, ECONOMY.reorderFee, `Expedited reorder ${sku}`);
    const lvl = levelDef(s.progress.level);
    const id = scheduleInbound(c, { sku, pallets: Math.min(lvl.pallets[1], 6), etaMinutes: 12, expedite: true });
    notify(c, 'info', `Reorder placed: ${pr.name}`, id ? `${id} arrives in about 12 min.` : '', id ? { kind: 'shipment', id } : null, false);
    return ok(`Expedited delivery of ${pr.name} booked ($${ECONOMY.reorderFee}).`);
  }

  // -------------------------------------------------------------------------
  // Upgrades
  // -------------------------------------------------------------------------

  function purchaseUpgrade(id: UpgradeId): CommandResult {
    const s = S();
    const c = ctx();
    const def = UPGRADE_BY_ID[id];
    if (!def) return fail('Unknown upgrade.');
    const level = s.upgrades[id] ?? 0;
    const limit = upgradeLimit(def, s.siteId);
    if (limit === 0) return fail('This site already has it.');
    if (level >= limit) return fail('Already at maximum.');
    if (s.progress.level < def.requiresLevel) return fail(`Unlocks at network level ${def.requiresLevel} (${LEVELS[def.requiresLevel - 1]?.name}).`);
    const cost = upgradeCost(def, level);
    if (s.economy.cash < cost) return fail(`Not enough cash: $${cost.toLocaleString('en-US')} needed.`);
    spend(c, cost, def.name, 'purchase');
    s.upgrades[id] = level + 1;
    let detail = def.effect(level + 1);
    switch (id) {
      case 'expandedStorage':
      case 'coldRoom':
      case 'fastCharger':
        syncLayoutState(s);
        break;
      case 'buyForklift': {
        const n = Object.keys(s.forklifts).length + 1;
        const L = syncLayoutState(s);
        const spot = L.parkSpots[(n - 1) % L.parkSpots.length]!;
        const taken = new Set(Object.values(s.forklifts).map((f) => f.parkedAt));
        const free = L.parkSpots.find((p) => !taken.has(`P:${p.x}`)) ?? spot;
        const f = createForklift(s, n, free.x, free.z, HEADINGS.north);
        f.parked = Math.abs(L.nodes[free.node]!.z - free.z);
        f.parkedAt = `P:${free.x}`;
        f.homeZone = n % 2 ? 'Docks 1–3' : 'Docks 4–6';
        f.operator = 'No operator';
        syncRoster(s);
        detail = s.staffing.roster.autoCrew
          ? `${f.id} joins the fleet. An operator is on the way in to drive it.`
          : `${f.id} joins the fleet. Add an operator in the Staff tab to drive it.`;
        break;
      }
      case 'extraDock': {
        syncLayoutState(s);
        detail = `${def.effect(level + 1)}. Add a dock checker for the new door in the Staff tab.`;
        break;
      }
      case 'yardTractor':
        ensureTractor(s);
        detail = 'YT-1 is in its bay east of the docks. It drives to the door a truck is heading for and guides it in.';
        break;
      default:
        break;
    }
    refreshActiveSkus(s);
    c.fx.push({ type: 'sound', id: 'success' });
    notify(c, 'success', `Upgrade: ${def.name}`, detail, null, false);
    return ok(`${def.name} purchased. ${detail}`);
  }

  // -------------------------------------------------------------------------
  // Events & tutorial
  // -------------------------------------------------------------------------

  function resolveEvent(eventId: string, optionId: string): CommandResult {
    return resolveEventImpl(ctx(), eventId, optionId) ? ok('Decision applied.') : fail('That decision has already been made.');
  }

  function tutorialAdvance(toStep: number): CommandResult {
    const s = S();
    if (!s.tutorial.active) return fail('Tutorial is not running.');
    if (toStep > s.tutorial.step) s.tutorial.step = toStep;
    return ok('');
  }

  function skipTutorial(): CommandResult {
    const s = S();
    s.tutorial.active = false;
    s.tutorial.done = true;
    s.settings.autopilot = true;
    for (const t of Object.values(s.trucks)) t.tutorial = false;
    return ok('Tutorial skipped. Yard autopilot is on.');
  }

  // -------------------------------------------------------------------------
  // Debug
  // -------------------------------------------------------------------------

  const debug = {
    spawnTruck(direction: 'inbound' | 'outbound'): CommandResult {
      const c = ctx();
      const id = direction === 'inbound' ? scheduleInbound(c, { etaMinutes: 1 }) : scheduleOutbound(c, { etaMinutes: 1 });
      return id ? ok(`Booked ${id}: truck arriving now.`) : fail('Could not create a shipment.');
    },
    spawnShipment(): CommandResult {
      const c = ctx();
      const id = scheduleOutbound(c, {});
      return id ? ok(`Order ${id} released for picking.`) : fail('Could not create a shipment.');
    },
    addCash(amount = 10000): CommandResult {
      const s = S();
      s.economy.cash += amount;
      return ok(`+$${amount.toLocaleString('en-US')}`);
    },
    completeCurrentTask(forkliftId?: string): CommandResult {
      const s = S();
      const c = ctx();
      const f = forkliftId ? s.forklifts[forkliftId] : Object.values(s.forklifts).find((x) => x.taskId);
      if (!f || !f.taskId) return fail('No forklift is working on a task.');
      const task = s.tasks[f.taskId]!;
      instantComplete(c, f, task.id);
      return ok(`${f.id}: task completed.`);
    },
    refillBatteries(): CommandResult {
      for (const f of Object.values(S().forklifts)) f.battery = 100;
      return ok('All batteries at 100%.');
    },
    clearTruckQueue(): CommandResult {
      const s = S();
      const c = ctx();
      let n = 0;
      for (const t of Object.values(s.trucks)) {
        const rest = truckAtRest(t);
        if ((rest === 'gate' || rest === 'stall') && !t.assignedDock) {
          const sh = s.shipments[t.shipmentId];
          if (sh && sh.status !== 'delivered') sh.status = 'cancelled';
          if (sh) for (const pid of sh.palletIds) {
            const p = s.pallets[pid];
            if (p && p.shipmentId === sh.id && p.loc.kind !== 'truck') p.shipmentId = null;
          }
          if (sh) for (const k of Object.values(s.tasks)) if (k.shipmentId === sh.id && k.status === 'pending') cancelTask(s, k);
          sendToExit(c, t);
          n++;
        }
        if (t.status === 'approaching' && !t.checkedIn) {
          // leave approaching trucks alone
        }
      }
      return ok(`${n} waiting truck(s) sent away.`);
    },
    levelUp(): CommandResult {
      const s = S();
      const next = LEVELS.find((l) => l.level === s.progress.level + 1);
      if (!next) return fail('Already at the top level.');
      s.progress.xp = Math.max(s.progress.xp, next.xp);
      return ok(`XP set to ${next.xp}; level-up on the next tick.`);
    },
    deliverNow(shipmentId: string): CommandResult {
      const s = S();
      const sh = s.shipments[shipmentId];
      if (!sh || sh.status !== 'inTransit') return fail('Shipment is not in transit.');
      deliverOutbound(ctx(), sh);
      return ok(`${sh.id} delivered.`);
    },
  };

  /** Debug helper: teleport the current pallet to its destination and finish. */
  function instantComplete(c: SimContext, f: Forklift, taskId: string): void {
    const s = c.s;
    const task = s.tasks[taskId];
    if (!task) return;
    const p = task.palletId ? s.pallets[task.palletId] : f.carried ? s.pallets[f.carried] : undefined;
    if (p && p.loc.kind !== 'forklift') {
      if (p.loc.kind === 'truck') {
        const t = s.trucks[p.loc.truckId];
        if (t) {
          t.cargo = t.cargo.filter((x) => x !== p.id);
          t.lastProgressAt = s.time;
          const sh = s.shipments[t.shipmentId];
          if (sh?.type === 'inbound') sh.picked++;
        }
      } else if (p.loc.kind === 'slot') {
        const st = s.slots[p.loc.slotId];
        if (st) st.palletId = null;
        const sh = p.shipmentId ? s.shipments[p.shipmentId] : undefined;
        if (sh?.type === 'outbound' && task.type === 'pick' && c.L.slots[p.loc.slotId]?.kind === 'rack') sh.picked++;
      }
      p.loc = { kind: 'forklift', forkliftId: f.id };
      f.carried = p.id;
    }
    if (p && !task.destSlot && task.to.kind !== 'truck') {
      const slot = findStorageSlot(c, p.sku, f.x, f.z);
      if (slot) {
        s.slots[slot]!.reservedBy = task.id;
        task.destSlot = slot;
      }
    }
    if (p && task.type !== 'recount') doDrop(c, f);
    for (const z of f.locks) if (s.locks[z] === f.id) delete s.locks[z];
    f.locks = [];
    f.steps = [];
    f.stepIndex = 0;
    f.stepProgress = 0;
    finishTask(c, f);
  }

  return {
    assignDock,
    holdTruck,
    prioritizeTruck,
    moveTruckToStaging,
    departTruck,
    forkliftPickUp,
    forkliftStoreAt,
    forkliftDeliverToDock,
    forkliftMoveTo,
    forkliftCharge,
    forkliftResume,
    setDockMode,
    setSlotting,
    setAutoCrew,
    setStaffCount,
    sendTractor,
    returnTractorToBay,
    repairDock,
    setAutopilot,
    setTaskPolicy,
    setChargeThreshold,
    reorderSku,
    purchaseUpgrade,
    resolveEvent,
    tutorialAdvance,
    skipTutorial,
    debug,
    /** Exposed for the debug panel: is the forklift free for automatic work? */
    forkliftAvailable: (id: string) => {
      const f = S().forklifts[id];
      return f ? forkliftAvailable(S(), f) : false;
    },
    startTaskFor: (forkliftId: string, taskId: string) => {
      const s = S();
      const f = s.forklifts[forkliftId];
      const task = s.tasks[taskId];
      if (f && task) startTask(ctx(), f, task);
    },
    specOf,
    setTruckStatus,
  };
}
