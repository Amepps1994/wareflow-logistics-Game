/** Site operations: docks, the yard tractor, staff, storage strategy, settings, reorders, upgrades, events, tutorial. */
import type { DockMode, ShiftId, SlottingStrategy, StaffRole, TaskPolicy, UpgradeId } from '../../../types/game';
import { ECONOMY } from '../../config/balance';
import { UPGRADE_BY_ID, upgradeCost } from '../../config/upgrades';
import { LEVELS } from '../../config/levels';
import { effectiveFixtures, upgradeLimit } from '../../config/sites';
import { HEADINGS } from '../../layout/siteLayout';
import { createForklift } from '../../entities/factories';
import { product } from '../../../data/products';
import { notify, spend } from '../helpers';
import { syncLayoutState } from '../createInitialState';
import { resolveEvent as resolveEventImpl } from '../../systems/eventSystem';
import { bookingForSku, scheduleInbound } from '../../systems/scheduleSystem';
import { refreshActiveSkus } from '../../systems/progressionSystem';
import { ensureTractor, returnTractor, sendTractorTo } from '../../systems/yardSystem';
import { levelledUp, members, syncRoster, trainUp, trainingCost } from '../../systems/staffSystem';
import { ROLES, ROLE_LABEL, ROLE_PLURAL, SHIFT_BY_ID, SHIFT_IDS, STAFF, skillLabel } from '../../config/staff';
import { fail, ok, type CommandEnv, type CommandResult } from './result';

export function operationsCommands({ S, ctx }: CommandEnv) {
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

  /** Pay for someone to be trained up one level (rookie to skilled, skilled to expert). */
  function trainStaff(id: string): CommandResult {
    const s = S();
    const m = s.staff?.[id];
    if (!m) return fail('Nobody by that name works here.');
    if (m.dismissed) return fail(`${m.name} is leaving at the end of this visit.`);
    const cost = trainingCost(s, m);
    if (cost === null) return fail(`${m.name} is already an expert.`);
    if (s.economy.cash < cost) return fail(`Not enough cash: $${cost.toLocaleString('en-US')} needed.`);
    const c = ctx();
    spend(c, cost, `Training: ${m.name}`);
    const level = trainUp(m);
    levelledUp(c, m, level, 'training');
    c.fx.push({ type: 'sound', id: 'success' });
    return ok(`${m.name} trained: now ${skillLabel(level)}.`);
  }

  /** Train everyone on a shift's crew up one level, if the cash covers all of it. */
  function trainShift(shift: ShiftId): CommandResult {
    const s = S();
    if (!SHIFT_IDS.includes(shift)) return fail('Unknown shift.');
    const crew = members(s).filter((m) => m.shift === shift && !m.dismissed && trainingCost(s, m) !== null);
    if (!crew.length) return fail(`Everyone on the ${SHIFT_BY_ID[shift].label.toLowerCase()} shift is an expert already.`);
    const total = crew.reduce((a, m) => a + trainingCost(s, m)!, 0);
    if (s.economy.cash < total) return fail(`Not enough cash: $${total.toLocaleString('en-US')} needed.`);
    const c = ctx();
    spend(c, total, `Training: ${SHIFT_BY_ID[shift].label.toLowerCase()} shift`);
    for (const m of crew) trainUp(m);
    c.fx.push({ type: 'sound', id: 'success' });
    notify(c, 'success', `${SHIFT_BY_ID[shift].label} shift trained`, `${crew.length} ${crew.length === 1 ? 'person' : 'people'} up a level.`, null, false);
    return ok(`${SHIFT_BY_ID[shift].label} shift trained: ${crew.length} ${crew.length === 1 ? 'person' : 'people'} up a level for $${total.toLocaleString('en-US')}.`);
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
    const booking = bookingForSku(s, sku);
    const id = scheduleInbound(c, { booking, sku, pallets: Math.min(booking.pallets[1], 6), etaMinutes: 12, expedite: true });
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

  return { setDockMode, sendTractor, returnTractorToBay, setAutoCrew, setStaffCount, trainStaff, trainShift, setSlotting, repairDock, setAutopilot, setTaskPolicy, setChargeThreshold, reorderSku, purchaseUpgrade, resolveEvent, tutorialAdvance, skipTutorial };
}
