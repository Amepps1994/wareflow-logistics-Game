/** Site operations: docks, the yard tractor, staff, storage strategy, settings, reorders, damaged and miscounted pallets, upgrades, events, tutorial. */
import type { DockMode, FloorRole, Forklift, GameState, OfficeRole, ShiftId, SlottingStrategy, TaskPolicy, UpgradeId } from '../../../types/game';
import { DOCK_REPAIR, ECONOMY, EVENTS, FORKLIFT } from '../../config/balance';
import { UPGRADE_BY_ID, upgradeCost } from '../../config/upgrades';
import { LEVELS } from '../../config/levels';
import { effectiveFixtures, upgradeEffectText, upgradeLimit } from '../../config/sites';
import { HEADINGS, INTERIOR, dockName, forkliftDocks, forkliftHomeZone, type SiteLayout } from '../../layout/siteLayout';
import { DOCK_LANE, clearSpot } from '../../systems/taskSystem';
import { createForklift } from '../../entities/factories';
import { product } from '../../../data/products';
import { creditLeft, dockRepairing, inboundFor, isDockedStatus, notify, record, spend } from '../helpers';
import { creditBlocker } from '../../ui-model/blockers';
import { growBlocker, isHub, nextSize, sizeNames, siteTrucks } from '../../config/warehouse';
import { gameMinutes } from '../../../utils/format';
import { hubSorters, syncLayoutState } from '../createInitialState';
import { openPalletEvent, recountPallet as recountPalletImpl, repackPallet as repackPalletImpl, resolveEvent as resolveEventImpl } from '../../systems/eventSystem';
import { restartStarterFlows } from '../../systems/contractSystem';
import { bookingForSku, scheduleInbound } from '../../systems/scheduleSystem';
import { refreshActiveSkus, TUTORIAL_STEP, tutorialSystem } from '../../systems/progressionSystem';
import { ensureTractor, returnTractor, sendTractorTo } from '../../systems/yardSystem';
import { agencyCrewAdds, emptyOffice, levelledUp, members, syncRoster, trainUp, trainingCost } from '../../systems/staffSystem';
import { FLOOR_ROLES, ROLE_LABEL, ROLE_PLURAL, SHIFT_BY_ID, SHIFT_IDS, STAFF, skillLabel } from '../../config/staff';
import { PEAK, peakInfo, peakSpan } from '../../config/peak';
import { OFFICE_LEVELS, OFFICE_ROLE_DEFS, isOfficeRole, officeDesks, roleWords } from '../../config/office';
import { CAR_PARK_LEVELS, carParkCapacity } from '../../layout/carPark';
import { BREAKROOM_LEVELS } from '../../config/welfare';
import { fail, ok, type CommandEnv, type CommandResult } from './result';
import { CONVEYOR } from '../../layout/conveyors';
import { conveyorDockFor, conveyorIn, dockClear, onConveyors, startFitting } from '../../systems/conveyorSystem';
import { choosePlannedDock } from '../../systems/shipmentSystem';

/**
 * Where a newly bought forklift starts: a free parking bay, else plugged in at a free charger, else
 * on the cross aisle clear of every lane mouth. Never on top of another forklift (two used to share
 * a bay once the bays ran out, and stood inside each other).
 */
function placeNewForklift(s: GameState, L: SiteLayout, n: number): Forklift {
  const near = (x: number, z: number) => Object.values(s.forklifts).some((o) => Math.hypot(o.x - x, o.z - z) < 2.4);
  const taken = new Set(Object.values(s.forklifts).map((f) => f.parkedAt));
  const spot = L.parkSpots.find((p) => !taken.has(`P:${p.x}`) && !near(p.x, p.z));
  if (spot) {
    const f = createForklift(s, n, spot.x, spot.z, HEADINGS.north);
    f.parked = Math.abs(L.nodes[spot.node]!.z - spot.z);
    f.parkedAt = `P:${spot.x}`;
    return f;
  }
  for (const c of L.chargers) {
    const st = s.chargers[c.id];
    const node = L.nodes[c.node];
    if (!st || st.forkliftId || !node) continue;
    const x = node.x + Math.cos(c.heading) * c.advance;
    const z = node.z + Math.sin(c.heading) * c.advance;
    if (near(x, z)) continue;
    const f = createForklift(s, n, x, z, c.heading);
    f.parked = c.advance;
    f.chargerId = c.id;
    st.forkliftId = f.id;
    return f;
  }
  const xs = Object.values(L.nodes)
    .filter((k) => k.zone === 'main')
    .map((k) => k.x);
  const z = INTERIOR.crossZ - FORKLIFT.laneOffset;
  for (let from = Math.min(...xs); from < Math.max(...xs); from += 0.5) {
    const c = clearSpot(L, from, 1);
    if (c && !near(c.x, z)) return createForklift(s, n, c.x, z, HEADINGS.east);
  }
  return createForklift(s, n, L.parkSpots[0]!.x, INTERIOR.crossZ, HEADINGS.east);
}

export function operationsCommands({ S, ctx }: CommandEnv) {
  function setDockMode(dockId: string, mode: DockMode): CommandResult {
    const d = S().docks[dockId];
    if (!d) return fail('Unknown dock.');
    if (d.side) return fail(`${dockName(d)} is built for ${d.side === 'north' ? 'deliveries' : 'orders'} only: a parcel hub's doors keep to their wall.`);
    if (d.conveyor && mode !== 'inbound') return fail(`Dock ${d.number} has a conveyor: it takes deliveries only. Take the conveyor out first.`);
    d.mode = mode;
    return ok(`Dock ${d.number}: ${mode === 'any' ? 'inbound & outbound' : `${mode} only`}`);
  }

  /**
   * Fit an inbound conveyor to a dock (layout/conveyors.ts): its deliveries ride to the sorting area and no forklift
   * works the door. The fitters start once the door is clear (conveyorSystem); meanwhile no new truck or order goes there.
   */
  function fitConveyor(dockId: string, free = false): CommandResult {
    const s = S();
    const c = ctx();
    const d = s.docks[dockId];
    if (!d) return fail('Unknown dock.');
    if (isHub(s)) return fail(d.conveyor ? `${dockName(d)} has its conveyor.` : `${dockName(d)} loads orders: the hub's deliveries come in on the conveyors at the inbound doors (Upgrades → Additional inbound door for more).`);
    if (!effectiveFixtures(s).sortingArea) return fail('Build the sorting area first (Upgrades → Warehouse): the conveyors run to it.');
    if (d.conveyor) return fail(d.conveyor === 'fitting' ? `Dock ${d.number}'s conveyor is being fitted.` : `Dock ${d.number} already has a conveyor.`);
    const docks = Object.values(s.docks);
    if (!docks.some((o) => o !== d && !o.conveyor)) return fail('Keep at least one dock for the forklifts to load orders at.');
    if (!free) {
      if (s.economy.cash < CONVEYOR.fitCost) return fail(`Not enough cash: $${CONVEYOR.fitCost.toLocaleString('en-US')} needed.`);
      spend(c, CONVEYOR.fitCost, `Conveyor at Dock ${d.number}`, 'purchase');
    }
    startFitting(c, d, (id) => choosePlannedDock(c, s.shipments[id]!));
    c.fx.push({ type: 'sound', id: 'success' });
    // a clear door is fitted at once; a busy one as soon as it is clear (conveyorSystem)
    if (dockClear(c, d)) {
      conveyorIn(c, d);
      return ok(`Conveyor working at Dock ${d.number}.`);
    }
    return ok(`Dock ${d.number} gets a conveyor as soon as its door is clear: no new trucks or orders go there meanwhile.`);
  }

  /** Take a dock's conveyor out (nothing on its part of the line, no truck at the door): forklifts can work it again. */
  function removeConveyor(dockId: string): CommandResult {
    const s = S();
    const d = s.docks[dockId];
    if (!d) return fail('Unknown dock.');
    if (d.side === 'north') return fail(`${dockName(d)} is a conveyor door: the hub's deliveries come in on it.`);
    if (!d.conveyor) return fail(`Dock ${d.number} has no conveyor.`);
    if (d.conveyor === 'fitted') {
      if (d.truckId) return fail(`A truck is at Dock ${d.number}: take the conveyor out once it has gone.`);
      const own = [`F:${d.id}`, `T:${d.id}`];
      if (onConveyors(s).some((p) => p.loc.kind === 'conveyor' && (p.loc.dockId === d.id || own.includes(p.loc.seg)))) {
        return fail(`Wait for Dock ${d.number}'s conveyor to run empty.`);
      }
    }
    delete d.conveyor;
    delete d.beltAt;
    d.mode = 'any';
    return ok(`Dock ${d.number}: conveyor out. Forklifts load and unload there again.`);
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
    return ok(`YT-1 heading for ${dockName(d)}`);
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

  function setStaffCount(shift: ShiftId, role: FloorRole, count: number): CommandResult {
    const s = S();
    const r = s.staffing.roster;
    if (!SHIFT_IDS.includes(shift) || !FLOOR_ROLES.includes(role)) return fail('Unknown shift or role.');
    if (role === 'operator' && r.autoCrew) return fail('Turn off "Crew every forklift" to set operators by hand.');
    if (role === 'sorter' && count > 0 && !effectiveFixtures(s).sortingArea) return fail('Build the sorting area first (Upgrades → Warehouse).');
    const max = role === 'operator' ? Object.keys(s.forklifts).length : role === 'checker' ? STAFF.maxCheckers : role === 'sorter' ? STAFF.maxSorters : STAFF.maxClerks;
    const n = Math.max(0, Math.min(max, Math.round(count)));
    if (n === r.counts[shift][role]) return ok(`${SHIFT_BY_ID[shift].label} shift: ${n} ${n === 1 ? ROLE_LABEL[role].toLowerCase() : ROLE_PLURAL[role].toLowerCase()}`);
    r.counts[shift][role] = n;
    syncRoster(s);
    return ok(`${SHIFT_BY_ID[shift].label} shift: ${n} ${n === 1 ? ROLE_LABEL[role].toLowerCase() : ROLE_PLURAL[role].toLowerCase()}`);
  }

  /**
   * Fill (or empty) desks in the site office: so many people in an office role, within what the role takes and the
   * desks the office has. They work the day shift; someone let go stays on the books for a day like anyone else.
   */
  function setOfficeCount(role: OfficeRole, count: number): CommandResult {
    const s = S();
    if (!isOfficeRole(role)) return fail('Unknown office role.');
    const desks = officeDesks(s.upgrades.siteOffice ?? 0);
    if (!desks) return fail('Rent the site office first (Upgrades → Site).');
    const def = OFFICE_ROLE_DEFS[role];
    const office = (s.staffing.office ??= emptyOffice());
    const others = Object.entries(office).reduce((a, [r, n]) => a + (r === role ? 0 : n), 0);
    const n = Math.max(0, Math.min(def.max, desks - others, Math.round(count)));
    const words = (k: number) => roleWords(k === 1 ? def.label : def.plural);
    if (n === office[role]) {
      if (Math.round(count) > n) return fail(n >= def.max ? `The office takes at most ${def.max} ${words(def.max)}.` : `Every desk is taken (${desks}). Rent more of the office block in Upgrades.`);
      return ok(`${n} ${words(n)} in the office`);
    }
    office[role] = n;
    syncRoster(s);
    return ok(`${n} ${words(n)} in the office`);
  }

  /**
   * Agency crews for the peak season (config/peak.ts): each adds a sorter to every shift where the site sorts, and
   * the first a second gate clerk, rookies at a premium. Taken on only in the run-up to the peak and during it; let
   * go at any time, and released when it is over (Network.checkPeak).
   */
  function setAgencyCrews(count: number): CommandResult {
    const s = S();
    const have = s.staffing.agency ?? 0;
    const n = Math.max(0, Math.min(PEAK.maxCrews, Math.round(count)));
    if (n > have && peakInfo(s.day).phase === 'none') return fail(`Agency crews are taken on for the peak season only (${peakSpan()}).`);
    const crews = (k: number) => `${k} agency crew${k === 1 ? '' : 's'}`;
    if (n === have) return ok(n ? crews(n) : 'No agency crews');
    s.staffing.agency = n;
    syncRoster(s);
    if (n < have) return ok(n ? `${crews(n)}: the rest go home at the end of their shift` : 'Agency crews released: they go home at the end of their shift');
    return ok(`${crews(n)}: ${agencyCrewAdds(s)}`);
  }

  /** Pay for someone to be trained up one level (rookie to skilled, skilled to expert). */
  function trainStaff(id: string): CommandResult {
    const s = S();
    const m = s.staff?.[id];
    if (!m) return fail('Nobody by that name works here.');
    if (m.dismissed) return fail(`${m.name} has been taken off the roster.`);
    const cost = trainingCost(s, m);
    if (cost === null) return fail(`${m.name} is already an expert.`);
    if (s.economy.cash < cost) return fail(`Not enough cash: $${cost.toLocaleString('en-US')} needed.`);
    const c = ctx();
    spend(c, cost, `Training: ${m.name}`, 'fee');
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
    spend(c, total, `Training: ${SHIFT_BY_ID[shift].label.toLowerCase()} shift`, 'fee');
    for (const m of crew) trainUp(m);
    c.fx.push({ type: 'sound', id: 'success' });
    record(c, 'success', `${SHIFT_BY_ID[shift].label} shift trained`, `${crew.length} ${crew.length === 1 ? 'person' : 'people'} up a level.`);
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
      const why = creditBlocker(creditLeft(s), ev.options.find((o) => o.id === 'repair')?.cost ?? 0);
      if (why) return fail(why);
      resolveEventImpl(ctx(), ev.id, 'repair');
      return ok(`Repair crew dispatched to ${dockName(d)}.`);
    }
    // a crew already on its way cannot be hurried: a second click is not a second bill
    if (dockRepairing(s, d)) return ok(`${dockName(d)} is already due back in ${Math.max(1, Math.ceil(d.offlineUntil - s.time))} s.`);
    const why = creditBlocker(creditLeft(s), DOCK_REPAIR.cost);
    if (why) return fail(why);
    spend(ctx(), DOCK_REPAIR.cost, `Repair ${dockName(d)}`, 'fee');
    d.offlineUntil = Math.min(d.offlineUntil, s.time + DOCK_REPAIR.seconds);
    return ok(`Repair crew dispatched to ${dockName(d)}.`);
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

  /** How many forklifts a dock door takes on its work at once: 2 (a relay) or 1 (a calmer aisle). */
  function setForkliftsPerDoor(n: number): CommandResult {
    const per = Math.round(n) === 1 ? 1 : DOCK_LANE.comfortable;
    S().settings.forkliftsPerDoor = per;
    return ok(per === 1 ? 'One forklift per door: each unloads and puts away alone, so the aisle stays calmer.' : 'Two forklifts per door: one at the door while the other puts away and comes back.');
  }

  function reorderSku(sku: string): CommandResult {
    const s = S();
    const c = ctx();
    const pr = product(sku);
    if (pr.storage === 'cold' && !effectiveFixtures(s).coldRoom) return fail('Build a cold room first.');
    if (!s.activeSkus.includes(sku)) return fail(`No active client takes ${pr.name}: it is not under contract right now.`);
    // a delivery already booked brings the stock; a second truck is a fee for nothing
    const pending = inboundFor(s, sku);
    if (pending) {
      const when = pending.eta > s.time ? `arrives in about ${Math.max(1, Math.round(gameMinutes(pending.eta - s.time)))} min` : 'is at the site now';
      return fail(`${pending.id} already brings ${pr.name} and ${when}.`);
    }
    const why = creditBlocker(creditLeft(s), ECONOMY.reorderFee);
    if (why) return fail(why);
    spend(c, ECONOMY.reorderFee, `Expedited reorder ${sku}`, 'fee');
    const booking = bookingForSku(s, sku);
    const id = scheduleInbound(c, { booking, sku, pallets: Math.min(booking.pallets[1], 6), etaMinutes: 12, expedite: true });
    record(c, 'info', `Reorder placed: ${pr.name}`, id ? `${id} arrives in about 12 min.` : '', id ? { kind: 'shipment', id } : null);
    return ok(`Expedited delivery of ${pr.name} booked ($${ECONOMY.reorderFee}).`);
  }

  // -------------------------------------------------------------------------
  // Damaged and miscounted pallets (also once their decision card has gone)
  // -------------------------------------------------------------------------

  /**
   * Repack a damaged pallet where it stands: in the racks, picked for an order and waiting in a staging lane, on
   * a forklift's forks, or aboard a truck still at its dock (the claim booked at loading is withdrawn).
   */
  function repackPallet(palletId: string): CommandResult {
    const s = S();
    const p = s.pallets[palletId];
    if (!p) return fail('That pallet has left the site.');
    if (!p.damaged) return fail(`${p.id} is not damaged.`);
    if (p.loc.kind === 'truck') {
      const t = s.trucks[p.loc.truckId];
      if (!t || !isDockedStatus(t)) return fail(`${p.id} is aboard ${p.loc.truckId}, which has left its dock.`);
    }
    const why = creditBlocker(creditLeft(s), ECONOMY.repackCost);
    if (why) return fail(why);
    // a card still open about it is answered, so the repack is paid once
    const ev = openPalletEvent(s, 'damagedPallet', p.id);
    if (ev) resolveEventImpl(ctx(), ev.id, 'repack');
    else repackPalletImpl(ctx(), p);
    return ok(`${p.id} repacked: good as new.`);
  }

  /**
   * Recount a pallet whose records disagree with what is on it, as its card does: standing in the racks a
   * forklift is sent to count it; picked for an order or on the move, its records are fixed at once.
   */
  function recountPallet(palletId: string): CommandResult {
    const s = S();
    const c = ctx();
    const p = s.pallets[palletId];
    if (!p) return fail('That pallet has left the site.');
    if (p.recordedUnits === p.units) return fail(`${p.id} matches its records.`);
    const task = p.taskId ? s.tasks[p.taskId] : undefined;
    if (task?.type === 'recount') return fail(`A recount of ${p.id} is already booked.`);
    if (p.loc.kind === 'truck') return fail(`${p.id} is already aboard ${p.loc.truckId}.`);
    const why = creditBlocker(creditLeft(s), ECONOMY.recountCost);
    if (why) return fail(why);
    const ev = openPalletEvent(s, 'inventoryMismatch', p.id);
    if (ev) resolveEventImpl(c, ev.id, 'recount');
    else recountPalletImpl(c, p);
    return ok(p.recordedUnits === p.units ? `${p.id} recounted: its records are fixed.` : `Recount booked: a forklift will count ${p.id}.`);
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
    const limit = upgradeLimit(def, s);
    if (limit === 0) return fail('This site already has it.');
    if (level >= limit) return fail('Already at maximum.');
    if (s.progress.level < def.requiresLevel) return fail(`Unlocks at network level ${def.requiresLevel} (${LEVELS[def.requiresLevel - 1]?.name}).`);
    const cost = upgradeCost(def, level);
    if (s.economy.cash < cost) return fail(`Not enough cash: $${cost.toLocaleString('en-US')} needed.`);
    spend(c, cost, def.name, 'purchase');
    s.upgrades[id] = level + 1;
    // the toast says what the card said: the dock, rack face or charger this site actually gets
    let detail = upgradeEffectText(def, level + 1, s);
    switch (id) {
      case 'expandedStorage':
      case 'coldRoom':
      case 'fastCharger':
        syncLayoutState(s);
        break;
      case 'buyForklift': {
        const n = Object.keys(s.forklifts).length + 1;
        const L = syncLayoutState(s);
        const f = placeNewForklift(s, L, n);
        f.homeZone = forkliftHomeZone(forkliftDocks(L).length, n);
        f.operator = 'No operator';
        syncRoster(s);
        detail = s.staffing.roster.autoCrew
          ? `${f.id} joins the fleet. An operator is on the way in to drive it.`
          : `${f.id} joins the fleet. Add an operator in the Staff tab to drive it.`;
        break;
      }
      case 'extraDock': {
        syncLayoutState(s);
        detail = `${upgradeEffectText(def, level + 1, s)}. Add a dock checker for the new door in the Staff tab.`;
        break;
      }
      case 'inboundDock': {
        syncLayoutState(s);
        detail = `${upgradeEffectText(def, level + 1, s)}: deliveries unload onto it and ride the line to the sort hall. Add a dock checker for the new door in the Staff tab.`;
        break;
      }
      case 'yardTractor':
        ensureTractor(s);
        detail = 'YT-1 is in its bay east of the docks. It drives to the door a truck is heading for and guides it in.';
        break;
      case 'siteOffice': {
        const lvl = OFFICE_LEVELS[level]!;
        detail = `${lvl.name}: ${lvl.desks} desks. Fill them in the Staff tab: an operations manager, logistics coordinators, accountants, IT technicians and account managers each do something for the business.`;
        break;
      }
      case 'carPark': {
        const lvl = CAR_PARK_LEVELS[level]!;
        detail = `${lvl.name}: ${carParkCapacity(level + 1)} bays now, ${lvl.blurb}. Nobody has to park on the road while they last.`;
        break;
      }
      case 'breakroom': {
        const lvl = BREAKROOM_LEVELS[level]!;
        detail = `${lvl.name}: ${lvl.seats} seats, ${lvl.blurb}. Staff welfare is up (Staff tab), and with it the pace of everyone's work.`;
        break;
      }
      case 'sortingArea': {
        syncLayoutState(s);
        // a sorter joins every shift, so the lanes are cleared from the start
        for (const sh of SHIFT_IDS) if (s.staffing.roster.counts[sh].sorter === 0) s.staffing.roster.counts[sh].sorter = 1;
        syncRoster(s);
        // its first conveyor comes with it, at the dock nearest the sorting area that is not the site's only one
        const dock = conveyorDockFor(s);
        if (dock) fitConveyor(dock.id, true);
        detail = `Eight sort lanes in the east hall, a sorter on every shift${dock ? ` and a conveyor from Dock ${dock.number}` : ''}. Deliveries ride the conveyor to the lanes and are scanned, checked and labelled before a forklift puts them away by demand. More sorters in the Staff tab.`;
        break;
      }
      case 'pedestrianBarriers':
        detail = 'Guard rails and marked walkways keep people on foot apart from the forklifts: most close passes are behind a rail now. The safety score is in the Staff tab.';
        break;
      case 'safetyTraining':
        detail = 'Every crew is trained and every new hire briefed: a near miss is less than half as likely to end in an accident. The safety score is in the Staff tab.';
        break;
      default:
        break;
    }
    refreshActiveSkus(s);
    c.fx.push({ type: 'sound', id: 'success' });
    // shown as well as logged: it says what this site got, and what is left to do (an operator, a dock checker)
    notify(c, 'success', `Upgrade: ${def.name}`, detail, null, true, /Staff tab/.test(detail) ? 'staff' : undefined);
    // the guided shift's upgrade step is done once something is bought
    if (s.tutorial.active && s.tutorial.step === TUTORIAL_STEP.upgrades) s.tutorial.step = TUTORIAL_STEP.contracts;
    return ok(`${def.name} purchased. ${detail}`);
  }

  /**
   * Grow the building to its next size: another dock and more rack lines are built, and bigger trucks can come in
   * (lorries at Warehouse size, artics at Distribution centre size). Bigger contract offers follow.
   */
  function expandWarehouse(): CommandResult {
    const s = S();
    const c = ctx();
    const why = growBlocker(s, s.progress.level, s.reputation);
    if (why) return fail(why);
    const next = nextSize(s)!;
    if (s.economy.cash < next.cost) return fail(`Not enough cash: $${next.cost.toLocaleString('en-US')} needed.`);
    const before = Object.values(s.docks);
    spend(c, next.cost, `Grew into a ${next.name.toLowerCase()}`, 'purchase');
    s.building = { ...s.building, size: next.size, expansions: (s.building?.expansions ?? 0) + 1 };
    const L = syncLayoutState(s);
    // a hub's bigger hall takes a bigger sorting crew: a sorter more on every shift
    if (s.building.hub) {
      const n = hubSorters(s);
      for (const sh of SHIFT_IDS) s.staffing.roster.counts[sh].sorter = Math.max(s.staffing.roster.counts[sh].sorter, n);
      syncRoster(s);
    }
    // at a hub the new doors are loading docks in the south wall and inbound doors in the north wall, named apart
    const added = L.docks.filter((d) => !before.some((b) => b.id === d.id));
    const newDocks = added.length;
    const words = (ds: typeof added, one: string, many: string) => (ds.length === 1 ? `${one} ${ds[0]!.number}` : ds.length > 1 ? `${ds.length} ${many}` : '');
    const built = [
      words(added.filter((d) => d.side !== 'north'), 'Dock', 'docks'),
      words(added.filter((d) => d.side === 'north'), 'Inbound door', 'inbound doors'),
      `${next.adds.rackFaces} more rack line${next.adds.rackFaces === 1 ? '' : 's'}`,
    ]
      .filter(Boolean)
      .join(', ')
      .replace(/, ([^,]*)$/, ' and $1');
    const detail = `${built} built, and ${sizeNames(siteTrucks(s))} can come in now. Bigger contract offers will follow.${newDocks > 0 ? ` Add a dock checker for the new door${newDocks === 1 ? '' : 's'} in the Staff tab.` : ''}`;
    c.fx.push({ type: 'sound', id: 'success' });
    notify(c, 'success', `${s.siteName} is now a ${next.name.toLowerCase()}`, detail, null, true, newDocks > 0 ? 'staff' : 'contracts');
    return ok(`Grew into a ${next.name.toLowerCase()}. ${detail}`);
  }

  // -------------------------------------------------------------------------
  // Events & tutorial
  // -------------------------------------------------------------------------

  function resolveEvent(eventId: string, optionId: string): CommandResult {
    const s = S();
    // a paid option past the credit line is refused and the card stays open; the defaults are all free
    const ev = s.events.find((e) => e.id === eventId && !e.resolved);
    const why = ev ? creditBlocker(creditLeft(s), ev.options.find((o) => o.id === optionId)?.cost ?? 0) : null;
    if (why) return fail(why);
    return resolveEventImpl(ctx(), eventId, optionId) ? ok('Decision applied.') : fail('That decision has already been made.');
  }

  function tutorialAdvance(toStep: number): CommandResult {
    const s = S();
    if (!s.tutorial.active) return fail('Tutorial is not running.');
    if (toStep > s.tutorial.step) s.tutorial.step = Math.min(TUTORIAL_STEP.done, toStep);
    // the last step ends the shift now, not at the next progression check
    if (s.tutorial.step >= TUTORIAL_STEP.done) tutorialSystem(ctx());
    return ok('');
  }

  /** End the guided shift early. Harmless when it is not running: the state is already as a skip leaves it. */
  function skipTutorial(): CommandResult {
    const s = S();
    const wasActive = s.tutorial.active;
    s.tutorial.active = false;
    s.tutorial.done = true;
    s.settings.autopilot = true;
    for (const t of Object.values(s.trucks)) t.tutorial = false;
    // a quiet landing: the first random decision waits the normal gap instead of landing on the skip
    if (wasActive) {
      s.scheduler.nextEventAt = Math.max(s.scheduler.nextEventAt, s.time + EVENTS.minGap);
      restartStarterFlows(ctx());
    }
    return ok('Tutorial skipped. Yard autopilot is on.');
  }

  return {
    setDockMode,
    fitConveyor: (dockId: string) => fitConveyor(dockId),
    removeConveyor,
    sendTractor,
    returnTractorToBay,
    setAutoCrew,
    setStaffCount,
    setOfficeCount,
    setAgencyCrews,
    trainStaff,
    trainShift,
    setSlotting,
    repairDock,
    setAutopilot,
    setTaskPolicy,
    setChargeThreshold,
    setForkliftsPerDoor,
    reorderSku,
    repackPallet,
    recountPallet,
    purchaseUpgrade,
    expandWarehouse,
    resolveEvent,
    tutorialAdvance,
    skipTutorial,
  };
}
