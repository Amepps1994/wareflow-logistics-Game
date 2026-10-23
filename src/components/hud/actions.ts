/**
 * Player actions for selected entities and right-click targets.
 *
 * Both the detail panels and the context menu are built from these helpers,
 * so a command is offered (and validated) the same way everywhere. Every
 * action ultimately calls a simulation command through `runCommand`, which
 * validates against the live state and returns a human-readable result.
 */
import type { Dock, EntityRef, Forklift, GameState, NotificationLink, Pallet, Truck } from '../../types/game';
import { runCommand, useGameStore } from '../../stores/gameStore';
import { clockString, fmtDuration, fmtMoney, gameMinutes, isSet, plural } from '../../utils/format';
import { useUiStore, type MenuItem } from '../../stores/uiStore';
import type { CommandResult } from '../../game/simulation/commands';
import { truckAtRest } from '../../game/systems/truckSystem';
import { crewed } from '../../game/systems/staffSystem';
import { creditLeft, dockRepairing, isDockedStatus, palletWorldPos } from '../../game/simulation/helpers';
import { getLayout, dockName, dockWallZ, dockX, type SiteLayout } from '../../game/layout/siteLayout';
import { DOCK_REPAIR, ECONOMY, FORKLIFT } from '../../game/config/balance';
import { product } from '../../data/products';
import { TRUCK_STATUS_LABEL, entityLabel } from '../../game/ui-model/describe';
import { bottleneckTab, bottlenecks } from '../../game/ui-model/views';
import { inService, nextNight, serviceBlock } from '../../game/systems/maintenance';
import { SERVICE } from '../../game/config/maintenance';
import { creditBlocker } from '../../game/ui-model/blockers';
import { audio } from '../../game/audio/audioService';
import { effectiveFixtures, type SiteId } from '../../game/config/sites';
import { CONVEYOR } from '../../game/layout/conveyors';
import { boundKey, keyCap } from '../../game/config/keys';

export type ActionIcon =
  | 'tractor'
  | 'dock'
  | 'hold'
  | 'release'
  | 'priority'
  | 'staging'
  | 'depart'
  | 'focus'
  | 'follow'
  | 'shipment'
  | 'charge'
  | 'resume'
  | 'pickup'
  | 'store'
  | 'deliver'
  | 'move'
  | 'repair'
  | 'repack'
  | 'recount'
  | 'mode'
  | 'details'
  | 'truck'
  | 'conveyor';

export interface Action {
  id: string;
  label: string;
  hint?: string;
  icon: ActionIcon;
  primary?: boolean;
  danger?: boolean;
  disabled?: boolean;
  run: () => CommandResult | null;
}

const ui = () => useUiStore.getState();
const state = () => useGameStore.getState().sim.state;

/** Run an action and show its result near the pointer (or as a toast). */
export function perform(action: Action, at?: { x: number; y: number }): void {
  if (action.disabled) return;
  const r = action.run();
  if (!r) return;
  if (r.ok) audio.play('click');
  if (at && r.message) ui().showPing(at.x, at.y, r.message, r.ok);
  else if (!r.ok) ui().pushToast({ severity: 'warning', title: r.message });
}

/** Mouse/keyboard event → screen point for command feedback. */
export function pointOf(e: { clientX: number; clientY: number; currentTarget: EventTarget | null }): { x: number; y: number } {
  if (e.clientX || e.clientY) return { x: e.clientX, y: e.clientY };
  const el = e.currentTarget as HTMLElement | null;
  const r = el?.getBoundingClientRect();
  return r ? { x: r.left + r.width / 2, y: r.top } : { x: window.innerWidth / 2, y: window.innerHeight / 2 };
}

// ---------------------------------------------------------------------------
// Camera helpers
// ---------------------------------------------------------------------------

export function focusAction(ref: EntityRef): Action {
  return {
    id: 'focus',
    label: 'Focus camera',
    hint: 'F',
    icon: 'focus',
    run: () => {
      ui().requestCamera({ kind: 'focus', entity: ref });
      return null;
    },
  };
}

export function followAction(ref: EntityRef): Action {
  const following = ui().following && ui().selection?.id === ref.id;
  return {
    id: 'follow',
    label: following ? 'Stop following' : 'Follow with camera',
    icon: 'follow',
    run: () => {
      const u = ui();
      u.select(ref);
      u.setFollowing(!following);
      if (!following) u.requestCamera({ kind: 'focus', entity: ref, follow: true });
      return null;
    },
  };
}

export function selectAndFocus(ref: EntityRef): void {
  const u = ui();
  u.select(ref);
  // picked from a list, a card or a link: its details are what the player asked for
  u.setRightCollapsed(false);
  if (ref.kind === 'shipment') u.trackShipment(ref.id);
  else u.requestCamera({ kind: 'focus', entity: ref });
}

/** Follow a notification's link: the Contracts tab, or the goals list. */
export function openLink(link: NotificationLink): void {
  if (link === 'goals') ui().setOverlay('goals');
  else ui().openTab(link);
}

/** Switch the view (and the HUD) to another open site. */
export function goToSite(id: SiteId, then?: () => void): void {
  const u = ui();
  u.select(null);
  u.setHover(null);
  u.openContextMenu(null);
  u.setFollowing(false);
  u.trackShipment(null);
  u.setOverlay('none');
  useGameStore.getState().switchSite(id);
  then?.();
}

let lastIssue = '';

/**
 * The N key: go to the next thing that needs attention (the Overview tab's
 * list, most severe first), or the previous one with Shift. Shows "2/5: …"
 * at the top of the world so the player knows how many are left.
 */
export function jumpToIssue(dir: 1 | -1): void {
  const u = ui();
  const items = bottlenecks(state());
  if (!items.length) {
    lastIssue = '';
    pingTop('Nothing needs attention');
    return;
  }
  const i = items.findIndex((b) => b.id === lastIssue);
  const next = i < 0 ? (dir > 0 ? 0 : items.length - 1) : (i + dir + items.length) % items.length;
  const b = items[next]!;
  lastIssue = b.id;
  const tab = bottleneckTab(b);
  if (b.entity) selectAndFocus(b.entity);
  else if (tab) u.openTab(tab);
  else u.openTab('overview');
  pingTop(`${next + 1}/${items.length}: ${b.title}`);
}

/** Feedback for a keyboard command: a short note at the top of the world view. */
export function pingTop(text: string): void {
  const u = ui();
  u.showPing((window.innerWidth - u.insets.right) / 2, u.insets.top + 56, text, true);
}

// ---------------------------------------------------------------------------
// Trucks
// ---------------------------------------------------------------------------

export function canTakeDock(t: Truck): boolean {
  if (!t.spawned) return false;
  return t.status === 'approaching' || t.status === 'waitingAtGate' || t.status === 'queued';
}

export interface DockOption {
  dockId: string;
  number: number;
  state: 'free' | 'busy' | 'offline' | 'assigned';
  detail: string;
  recommended: boolean;
  action: Action;
}

/** One "Assign Dock N" option per dock, with availability and a recommendation. */
export function dockOptionsForTruck(s: GameState, t: Truck): DockOption[] {
  const sh = s.shipments[t.shipmentId];
  const docks = Object.values(s.docks).sort((a, b) => a.number - b.number);
  const free = docks.filter((d) => d.status !== 'offline' && !d.truckId);
  const staged = t.direction === 'outbound' ? sh?.plannedDock ?? null : null;
  const fits = (d: Dock) => d.mode === 'any' || d.mode === t.direction;
  const best = (staged && free.find((d) => d.id === staged)) || free.find(fits) || free[0] || null;
  return docks.map((d) => {
    let st: DockOption['state'] = 'free';
    let detail = d.mode === 'any' ? 'Free' : `Free · ${d.mode} only`;
    if (t.assignedDock === d.id) {
      st = 'assigned';
      detail = isDockedStatus(t) ? 'Docked here' : 'Assigned';
    } else if (d.status === 'offline') {
      st = 'offline';
      detail = 'Offline';
    } else if (d.truckId) {
      st = 'busy';
      const other = s.trucks[d.truckId];
      detail = other ? `${other.id} ${TRUCK_STATUS_LABEL[other.status].toLowerCase()}` : 'Busy';
      if (d.queue.length) detail += ` · ${d.queue.length} queued`;
    }
    if (staged === d.id && st !== 'assigned') detail += ' · order staged here';
    const queue = st === 'busy';
    const action: Action = {
      id: `assign:${d.id}`,
      label: queue ? `Queue for ${dockName(d)}` : `Assign ${dockName(d)}`,
      hint: detail,
      icon: 'dock',
      primary: best?.id === d.id,
      disabled: st === 'offline' || st === 'assigned' || !canTakeDock(t),
      run: () => runCommand('assignDock', t.id, d.id),
    };
    return { dockId: d.id, number: d.number, state: st, detail, recommended: best?.id === d.id, action };
  });
}

export function truckActions(s: GameState, t: Truck): Action[] {
  const out: Action[] = [];
  const rest = truckAtRest(t);
  const docked = isDockedStatus(t);
  const committed = t.status === 'movingToDock' || t.status === 'docking' || docked || rest === 'approach';
  const leaving = t.status === 'leaving' || t.status === 'inTransit' || t.status === 'completed';
  const sh = s.shipments[t.shipmentId];
  if (!committed && !leaving && t.spawned) {
    out.push({
      id: 'hold',
      label: t.hold ? 'Release hold' : 'Hold in yard',
      hint: t.hold ? 'Let the autopilot dock it again' : 'Keep it out of the autopilot',
      icon: t.hold ? 'release' : 'hold',
      run: () => runCommand('holdTruck', t.id, !t.hold),
    });
  }
  if (!leaving) {
    out.push({
      id: 'priority',
      label: t.priority ? 'Remove priority' : 'Prioritize',
      hint: t.priority ? 'Back to normal order' : 'First in line for docks and forklifts',
      icon: 'priority',
      run: () => runCommand('prioritizeTruck', t.id),
    });
  }
  if (rest === 'gate' || rest === 'dock') {
    out.push({ id: 'staging', label: 'Move to staging', hint: 'Park in a staging bay', icon: 'staging', run: () => runCommand('moveTruckToStaging', t.id) });
  }
  if (rest) {
    let label = 'Depart site';
    let hint = 'Leave through the exit gate';
    let danger = false;
    // an outbound truck with pallets aboard is dispatched with them wherever it stands; only an empty one is turned away
    if (t.direction === 'outbound' && sh && sh.status !== 'delivered' && (docked || sh.loaded > 0) && sh.loaded < sh.totalPallets) {
      label = `Dispatch part-loaded (${sh.loaded}/${sh.totalPallets})`;
      hint = 'Revenue is pro-rated';
      danger = true;
    } else if (t.direction === 'inbound' && t.cargo.length && sh && sh.status !== 'delivered' && sh.picked > 0) {
      // part-unloaded, at its door or moved to staging since: what came off is received, the rest goes back
      label = 'Send away unfinished';
      hint = `${plural(t.cargo.length, 'pallet')} ${t.cargo.length === 1 ? 'goes' : 'go'} back to the supplier`;
      danger = true;
    } else if ((!docked || t.direction === 'inbound') && sh && sh.status !== 'delivered') {
      // nothing off it yet (at its door too): the delivery is refused
      label = 'Turn away';
      hint = 'Cancels the shipment and costs reputation';
      danger = true;
    }
    out.push({ id: 'depart', label, hint, icon: 'depart', danger, run: () => runCommand('departTruck', t.id) });
  }
  if (sh) {
    out.push({
      id: 'shipment',
      label: `View shipment #${sh.id}`,
      icon: 'shipment',
      run: () => {
        ui().trackShipment(sh.id);
        ui().select({ kind: 'shipment', id: sh.id });
        return null;
      },
    });
  }
  return out;
}

// ---------------------------------------------------------------------------
// Forklifts
// ---------------------------------------------------------------------------

export function forkliftReady(s: GameState, f: Forklift): string | null {
  if (f.brokenUntil > s.time) return inService(s, f) ? 'in service' : 'broken down';
  if (f.battery <= FORKLIFT.criticalBattery) return 'battery flat';
  return null;
}

export function forkliftActions(s: GameState, f: Forklift): Action[] {
  const out: Action[] = [];
  const charging = !!f.chargerId && f.steps.some((x) => x.op === 'charge');
  if (!charging) {
    const manned = crewed(s, f);
    out.push({
      id: 'charge',
      label: 'Charge now',
      hint: !manned ? 'No operator aboard' : f.carried ? 'Will charge after it sets down this pallet' : `${Math.round(f.battery)}% battery`,
      icon: 'charge',
      disabled: f.brokenUntil > s.time || !manned,
      run: () => runCommand('forkliftCharge', f.id),
    });
  }
  if (f.manual || charging || f.chargeAfterJob || f.steps.some((x) => x.op === 'hold')) {
    out.push({
      id: 'resume',
      label: 'Resume automatic work',
      hint: 'Let dispatch assign jobs again',
      icon: 'resume',
      disabled: !!f.carried,
      run: () => runCommand('forkliftResume', f.id),
    });
  }
  // preventive service (systems/maintenance): now if it is free, or booked for tonight at the lower rate
  if (!inService(s, f)) {
    if (f.serviceAt !== undefined) {
      out.push({ id: 'service-cancel', label: 'Call off its service', hint: `Booked from ${clockString(f.serviceAt)}`, icon: 'repair', run: () => runCommand('forkliftCancelService', f.id) });
    } else {
      const block = serviceBlock(s, f);
      out.push({ id: 'service-now', label: `Service now · $${SERVICE.feeNow}`, hint: block ?? `Off the floor for ${SERVICE.minutes} min`, icon: 'repair', disabled: !!block, run: () => runCommand('forkliftService', f.id, 'now') });
      out.push({ id: 'service-night', label: `Service tonight · $${SERVICE.feeNight}`, hint: `From ${clockString(nextNight(s))}, once it is free`, icon: 'repair', run: () => runCommand('forkliftService', f.id, 'tonight') });
    }
  }
  return out;
}

/** Forklifts that could take a manual pick-up of this pallet: idle ones first, nearest first, one with nobody aboard last. */
export function forkliftsForPallet(s: GameState, L: SiteLayout, p: Pallet): { f: Forklift; dist: number; note: string }[] {
  const wp = palletWorldPos(s, L, p);
  const list: { f: Forklift; dist: number; note: string }[] = [];
  for (const f of Object.values(s.forklifts)) {
    if (forkliftReady(s, f) || f.carried) continue;
    const dist = Math.hypot(f.x - wp.x, f.z - wp.z);
    // a parked forklift with no operator has no task either, so it would otherwise read "idle" and lead the list
    const note = !crewed(s, f) ? 'no operator' : f.taskId ? 'busy' : f.chargerId ? 'charging' : 'idle';
    list.push({ f, dist, note });
  }
  const rank = (note: string) => (note === 'idle' ? 0 : note === 'no operator' ? 2 : 1);
  return list.sort((a, b) => rank(a.note) - rank(b.note) || a.dist - b.dist);
}

export function palletPickActions(s: GameState, p: Pallet): Action[] {
  const L = getLayout(s);
  if (p.loc.kind === 'forklift' || p.loc.kind === 'staff' || p.loc.kind === 'conveyor') return [];
  // a recount already paid for is not lost: the pick-up puts the records right (once a forklift is counting it, it is left to finish)
  const task = p.taskId ? s.tasks[p.taskId] : undefined;
  const recount = task?.type === 'recount' && task.status !== 'active';
  return forkliftsForPallet(s, L, p)
    .slice(0, 3)
    .map(({ f, dist, note }) => ({
      id: `pick:${f.id}`,
      label: `Pick up with ${f.id}`,
      hint: note === 'no operator' ? 'No operator aboard' : `${note} · ${Math.round(dist)} m away${recount ? ' · does the booked recount' : ''}`,
      icon: 'pickup' as const,
      disabled: note === 'no operator',
      run: () => {
        const r = runCommand('forkliftPickUp', f.id, p.id);
        if (r.ok) ui().select({ kind: 'forklift', id: f.id });
        return r;
      },
    }));
}

/** What keeps a forklift from a pick-up order (forkliftsForPallet leaves it out), as "FL-01 is …" / "FL-01 and FL-02 are …". */
const UNFIT: Record<string, [string, string]> = {
  carrying: ['is carrying a pallet', 'are carrying pallets'],
  'broken down': ['is broken down', 'are broken down'],
  'in service': ['is in service', 'are in service'],
  'battery flat': ['has a flat battery', 'have flat batteries'],
};

/** "FL-01", "FL-01 and FL-02", "FL-01, FL-02 and FL-03". */
const andList = (xs: string[]): string => (xs.length > 1 ? `${xs.slice(0, -1).join(', ')} and ${xs.at(-1)}` : (xs[0] ?? ''));

/** Why the pallet panel has no pick-up button for a pallet (palletPickActions is empty), or '' when it has one. */
export function palletPickBlocked(s: GameState, p: Pallet): string {
  if (p.loc.kind === 'forklift') return `${p.loc.forkliftId} is carrying it.`;
  if (p.loc.kind === 'staff') return `${s.staff[p.loc.memberId]?.name ?? 'A sorter'} is pushing it to a holding row.`;
  if (p.loc.kind === 'conveyor') return 'It is on the conveyor: it drops into a sort lane in the sorting area.';
  if (palletPickActions(s, p).length) return '';
  const by = new Map<string, string[]>();
  for (const f of Object.values(s.forklifts)) {
    const why = f.carried ? 'carrying' : forkliftReady(s, f);
    if (why) by.set(why, [...(by.get(why) ?? []), f.id]);
  }
  const parts = [...by].map(([why, ids]) => `${andList(ids)} ${UNFIT[why]![ids.length === 1 ? 0 : 1]}`);
  return parts.length ? `No forklift can pick it up now: ${andList(parts)}.` : 'No forklift can pick it up now.';
}

/**
 * Repack a damaged pallet, recount one whose records disagree: the same orders as its decision card, still there
 * once the card has gone. Past the credit line, or once a recount is booked, the button says why instead.
 */
export function palletFixActions(s: GameState, p: Pallet): Action[] {
  const out: Action[] = [];
  // on the forks too, and aboard a truck still at its dock (the claim booked at loading is withdrawn)
  const truck = p.loc.kind === 'truck' ? s.trucks[p.loc.truckId] : undefined;
  if (p.damaged && (p.loc.kind !== 'truck' || (truck && isDockedStatus(truck)))) {
    const broke = creditBlocker(creditLeft(s), ECONOMY.repackCost);
    out.push({
      id: 'repack',
      label: `Repack · ${fmtMoney(ECONOMY.repackCost)}`,
      hint: broke ?? 'Good as new: no claim when it ships',
      icon: 'repack',
      primary: true,
      disabled: !!broke,
      run: () => runCommand('repackPallet', p.id),
    });
  }
  if (p.recordedUnits !== p.units && p.loc.kind !== 'truck') {
    const task = p.taskId ? s.tasks[p.taskId] : undefined;
    const booked = task?.type === 'recount';
    const broke = booked ? null : creditBlocker(creditLeft(s), ECONOMY.recountCost);
    // standing in the racks a forklift counts it; picked for an order or on the move, the records are fixed at once
    const scan = !task && p.loc.kind === 'slot' && getLayout(s).slots[p.loc.slotId]?.kind === 'rack';
    out.push({
      id: 'recount',
      label: `Recount · ${fmtMoney(ECONOMY.recountCost)}`,
      hint: booked ? 'Booked: a forklift will count it' : broke ?? (scan ? 'A forklift checks the slot and fixes the records' : 'The records are fixed at once'),
      icon: 'recount',
      primary: true,
      disabled: booked || !!broke,
      run: () => runCommand('recountPallet', p.id),
    });
  }
  return out;
}

// ---------------------------------------------------------------------------
// Docks
// ---------------------------------------------------------------------------

export function waitingTrucksFor(s: GameState): Truck[] {
  return Object.values(s.trucks)
    .filter((t) => canTakeDock(t) && !t.assignedDock)
    .sort((a, b) => (isSet(a.waitStartAt) ? a.waitStartAt : a.statusSince) - (isSet(b.waitStartAt) ? b.waitStartAt : b.statusSince));
}

export function dockActions(s: GameState, d: Dock): Action[] {
  const out: Action[] = [];
  if (d.status === 'offline') {
    const repairing = dockRepairing(s, d);
    // past the credit line the command refuses it: the button says why instead of offering it
    const broke = repairing ? null : creditBlocker(creditLeft(s), DOCK_REPAIR.cost);
    out.push({
      id: 'repair',
      label: `Repair now · ${fmtMoney(DOCK_REPAIR.cost)}`,
      hint: repairing ? `Back ${clockString(d.offlineUntil)}: a repair would not be any sooner` : broke ?? `Back online in about ${fmtDuration(gameMinutes(DOCK_REPAIR.seconds))}`,
      icon: 'repair',
      primary: true,
      disabled: repairing || !!broke,
      run: () => runCommand('repairDock', d.id),
    });
  }
  if (!d.truckId && d.status !== 'offline' && d.conveyor !== 'fitting') {
    // a conveyor door takes deliveries only
    for (const t of waitingTrucksFor(s)
      .filter((k) => d.conveyor !== 'fitted' || k.direction === 'inbound')
      .slice(0, 4)) {
      out.push({
        id: `assign:${t.id}`,
        label: `Assign ${t.id}`,
        hint: `${t.direction} · ${TRUCK_STATUS_LABEL[t.status].toLowerCase()}`,
        icon: 'truck',
        run: () => runCommand('assignDock', t.id, d.id),
      });
    }
  }
  out.push(...conveyorActions(s, d));
  return out;
}

/** Fit a conveyor to the dock (or take it out): the sorting area's conveyors carry its deliveries to the sort lanes. */
export function conveyorActions(s: GameState, d: Dock): Action[] {
  if (!effectiveFixtures(s).sortingArea) return [];
  // a parcel hub's doors keep to their wall: the inbound doors have their conveyors, the loading doors never get one
  if (d.side) return [];
  if (d.conveyor) {
    return [
      {
        id: 'conveyor:out',
        label: d.conveyor === 'fitting' ? 'Stop fitting the conveyor' : 'Take the conveyor out',
        // nothing is refunded either way (the command takes it out as it stands): said before the press, not after
        hint: d.conveyor === 'fitting' ? 'Forklifts work this door again; the fitting fee is not refunded' : 'Forklifts load and unload at this door again',
        icon: 'conveyor',
        run: () => runCommand('removeConveyor', d.id),
      },
    ];
  }
  const others = Object.values(s.docks).filter((o) => o !== d && !o.conveyor).length;
  const broke = creditBlocker(creditLeft(s), CONVEYOR.fitCost);
  return [
    {
      id: 'conveyor:fit',
      label: `Fit a conveyor · ${fmtMoney(CONVEYOR.fitCost)}`,
      hint: others ? (broke ?? 'Deliveries here ride a conveyor to the sorting area; no forklift works the door') : 'Keep one dock for the forklifts to load orders at',
      icon: 'conveyor',
      disabled: !others || !!broke,
      run: () => runCommand('fitConveyor', d.id),
    },
  ];
}

// ---------------------------------------------------------------------------
// Yard tractor
// ---------------------------------------------------------------------------

/** "Send YT-1 to Dock N" for one dock (`short` labels it "To Dock N" for the panel). */
export function sendTractorAction(s: GameState, dockId: string, primary = false, short = false): Action | null {
  const y = s.yard?.tractor;
  const d = s.docks[dockId];
  if (!y || !d) return null;
  const there = !!y.at && y.at !== 'bay' && y.dockId === dockId && !y.leg;
  return {
    id: `tractor:${dockId}`,
    label: short ? `To ${dockName(d)}` : `Send ${y.id} to ${dockName(d)}`,
    hint: there ? 'Already there' : 'Wait beside this door',
    icon: 'tractor',
    primary,
    disabled: there,
    run: () => runCommand('sendTractor', dockId),
  };
}

/** Orders for YT-1: back to the bay, or to a dock (`short` labels for the panel's buttons). */
export function tractorActions(s: GameState, short = true): Action[] {
  const y = s.yard?.tractor;
  if (!y) return [];
  const home = y.at === 'bay' && !y.leg;
  const out: Action[] = [
    {
      id: 'tractorBay',
      label: 'Return to bay',
      hint: home ? 'Already in its bay' : y.dest === 'bay' ? 'On its way' : 'Park until the next truck',
      icon: 'staging',
      disabled: home || y.dest === 'bay',
      run: () => runCommand('returnTractorToBay'),
    },
  ];
  for (const d of Object.values(s.docks).sort((a, b) => a.number - b.number)) {
    const a = sendTractorAction(s, d.id, false, short);
    if (a) out.push(a);
  }
  return out;
}

// ---------------------------------------------------------------------------
// Right-click context menu
// ---------------------------------------------------------------------------

export interface PickTarget {
  entity: EntityRef | null;
  surface: 'ground' | 'floor' | null;
  point: { x: number; y: number; z: number } | null;
}

function toItem(a: Action): MenuItem {
  return { id: a.id, label: a.label, hint: a.hint, icon: a.icon, danger: a.danger, disabled: a.disabled, run: () => perform(a, lastMenuPoint) };
}

let lastMenuPoint = { x: 0, y: 0 };

const selectItem = (ref: EntityRef, label = 'Show details'): MenuItem => ({
  id: 'select',
  label,
  icon: 'details',
  run: () => ui().select(ref),
});

/** Commands for a selected forklift aimed at the right-clicked target. */
function forkliftOrders(s: GameState, L: SiteLayout, f: Forklift, target: PickTarget): Action[] {
  const out: Action[] = [];
  const ref = target.entity;
  const carrying = f.carried ? s.pallets[f.carried] : undefined;
  const task = f.taskId ? s.tasks[f.taskId] : undefined;
  const hasJobPallet = !!carrying || (!!task?.palletId && task.manual);
  if (ref?.kind === 'pallet') {
    const p = s.pallets[ref.id];
    if (p && p.loc.kind !== 'forklift' && p.loc.kind !== 'conveyor') {
      out.push({
        id: 'pickup',
        label: `Pick up ${p.id}`,
        hint: product(p.sku).name,
        icon: 'pickup',
        primary: true,
        disabled: !!f.carried,
        run: () => runCommand('forkliftPickUp', f.id, p.id),
      });
    }
  } else if (ref?.kind === 'slot') {
    const st = s.slots[ref.id];
    const def = L.slots[ref.id];
    // a slot can name a pallet that is gone (a damaged save): nothing to pick up there
    const p = st?.palletId ? s.pallets[st.palletId] : undefined;
    if (p) {
      out.push({ id: 'pickup', label: `Pick up ${p.id}`, hint: product(p.sku).name, icon: 'pickup', primary: true, disabled: !!f.carried, run: () => runCommand('forkliftPickUp', f.id, p.id) });
    } else if (hasJobPallet) {
      out.push({ id: 'store', label: 'Store here', hint: def?.label, icon: 'store', primary: true, run: () => runCommand('forkliftStoreAt', f.id, ref.id) });
    } else if (def) {
      out.push({ id: 'move', label: 'Drive here', hint: def.label, icon: 'move', run: () => runCommand('forkliftMoveTo', f.id, def.x, def.z) });
    }
  } else if (ref?.kind === 'dock') {
    const d = s.docks[ref.id];
    // (no forklift works a hub's inbound doors: their deliveries ride the conveyors)
    if (d && d.side !== 'north') {
      if (carrying) out.push({ id: 'deliver', label: `Deliver to ${dockName(d)}`, hint: product(carrying.sku).name, icon: 'deliver', primary: true, run: () => runCommand('forkliftDeliverToDock', f.id, d.id) });
      else out.push({ id: 'move', label: `Drive to ${dockName(d)}`, icon: 'move', run: () => runCommand('forkliftMoveTo', f.id, dockX(d.id), dockWallZ(d.id) - 2.5) });
    }
  } else if (ref?.kind === 'truck') {
    const t = s.trucks[ref.id];
    if (t && isDockedStatus(t) && t.assignedDock) {
      const last = t.cargo[t.cargo.length - 1];
      const top = last ? s.pallets[last] : undefined;
      if (t.direction === 'inbound' && top && !f.carried) {
        out.push({ id: 'unload', label: `Unload a pallet from ${t.id}`, hint: product(top.sku).name, icon: 'pickup', primary: true, run: () => runCommand('forkliftPickUp', f.id, top.id) });
      }
      if (t.direction === 'outbound' && carrying) {
        out.push({ id: 'load', label: `Load onto ${t.id}`, icon: 'deliver', primary: true, run: () => runCommand('forkliftDeliverToDock', f.id, t.assignedDock!) });
      }
    }
  } else if (ref?.kind === 'charger') {
    const occupant = s.chargers[ref.id]?.forkliftId;
    const busy = !!occupant && occupant !== f.id;
    out.push({ id: 'charge', label: `Charge at ${ref.id}`, hint: busy ? `In use by ${occupant}` : undefined, icon: 'charge', primary: true, disabled: busy, run: () => runCommand('forkliftCharge', f.id, ref.id) });
  } else if (target.surface === 'floor' && target.point) {
    const { x, z } = target.point;
    out.push({ id: 'move', label: 'Drive here', icon: 'move', primary: true, run: () => runCommand('forkliftMoveTo', f.id, x, z) });
  }
  return out;
}

/** Commands for a selected truck aimed at the right-clicked target. */
function truckOrders(s: GameState, t: Truck, target: PickTarget): Action[] {
  const ref = target.entity;
  if (ref?.kind === 'dock') {
    const opt = dockOptionsForTruck(s, t).find((o) => o.dockId === ref.id);
    return opt ? [{ ...opt.action, primary: true }] : [];
  }
  const all = truckActions(s, t);
  if (ref?.kind === 'stall') return all.filter((a) => a.id === 'staging').map((a) => ({ ...a, primary: true }));
  if (ref?.kind === 'gate') return all.filter((a) => a.id === 'depart').map((a) => ({ ...a, primary: true }));
  if (target.surface === 'ground' && !ref) return all.filter((a) => a.id === 'staging' || a.id === 'depart');
  return [];
}

/** Everything that can be done to an entity itself (no selection involved). */
function ownActions(s: GameState, ref: EntityRef): Action[] {
  switch (ref.kind) {
    case 'truck': {
      const t = s.trucks[ref.id];
      if (!t) return [];
      const docks = canTakeDock(t) ? dockOptionsForTruck(s, t).filter((o) => !o.action.disabled).map((o) => o.action) : [];
      return [...docks, ...truckActions(s, t).filter((a) => a.id !== 'shipment')];
    }
    case 'forklift': {
      const f = s.forklifts[ref.id];
      return f ? forkliftActions(s, f) : [];
    }
    case 'dock': {
      const d = s.docks[ref.id];
      return d ? dockActions(s, d) : [];
    }
    case 'pallet': {
      const p = s.pallets[ref.id];
      return p ? [...palletFixActions(s, p), ...palletPickActions(s, p)] : [];
    }
    case 'tractor':
      return tractorActions(s, false).filter((a) => !a.disabled);
    case 'charger': {
      const c = s.chargers[ref.id];
      if (!c || c.forkliftId) return [];
      const low = Object.values(s.forklifts)
        .filter((f) => !f.chargerId && !forkliftReady(s, f) && !f.carried && crewed(s, f))
        .sort((a, b) => a.battery - b.battery)[0];
      return low ? [{ id: 'charge', label: `Send ${low.id} to charge`, hint: `${Math.round(low.battery)}% battery`, icon: 'charge', run: () => runCommand('forkliftCharge', low.id, ref.id) }] : [];
    }
    default:
      return [];
  }
}

/** Build the context menu for a right-click at `screen` on `target`. */
export function buildContextMenu(target: PickTarget, screen: { x: number; y: number }): { title: string; subtitle?: string; items: MenuItem[] } | null {
  const s = state();
  const L = getLayout(s);
  lastMenuPoint = screen;
  const sel = ui().selection;
  const ref = target.entity;
  const items: MenuItem[] = [];
  let title = ref ? (ref.kind === 'slot' ? L.slots[ref.id]?.label ?? ref.id : entityLabel(s, ref)) : target.surface === 'floor' ? 'Warehouse floor' : 'Yard';
  let subtitle: string | undefined;

  const selIsTarget = !!sel && !!ref && sel.kind === ref.kind && sel.id === ref.id;
  // 1. orders for the selected unit aimed at the target
  if (sel && !selIsTarget) {
    let cmds: Action[] = [];
    if (sel.kind === 'forklift' && s.forklifts[sel.id]) cmds = forkliftOrders(s, L, s.forklifts[sel.id]!, target);
    else if (sel.kind === 'truck' && s.trucks[sel.id]) cmds = truckOrders(s, s.trucks[sel.id]!, target);
    else if (sel.kind === 'tractor' && ref?.kind === 'dock') {
      const a = sendTractorAction(s, ref.id, true);
      if (a) cmds = [a];
    }
    if (cmds.length) {
      subtitle = `Orders for ${sel.id}`;
      items.push(...cmds.map(toItem));
    }
  }
  // 2. the target's own actions
  if (ref) {
    // the target's own actions, minus any that duplicate an order for the selected unit
    const dup = (a: Action) => !!sel && items.length > 0 && (a.id === `pick:${sel.id}` || a.id === `assign:${sel.id}`);
    const own = ownActions(s, ref).filter((a) => !dup(a));
    if (own.length && items.length) items.push({ id: 'sep', label: '', run: () => undefined, disabled: true });
    items.push(...own.map(toItem));
    if (!selIsTarget) items.push(selectItem(ref));
    items.push(toItem(focusAction(ref)));
    // with the roof closed a click inside lands on the building: the floor a forklift is sent to is under it
    const roofOn = ref.kind === 'warehouse' && sel?.kind === 'forklift' && ui().settings.cutaway === 'off';
    if (!subtitle) subtitle = sel && !selIsTarget ? (roofOn ? `Open the roof (${keyCap(boundKey('roof', ui().settings.keybinds))}) to give ${sel.id} orders inside` : `No orders for ${sel.id} here`) : undefined;
  } else if (!items.length) {
    if (sel?.kind === 'forklift' && target.surface === 'ground') subtitle = 'Forklifts work inside the warehouse';
    else if (sel) subtitle = `No orders for ${sel.id} here`;
    if (target.point) {
      const { x, z } = target.point;
      items.push({
        id: 'center',
        label: 'Center camera here',
        icon: 'focus',
        run: () => ui().requestCamera({ kind: 'point', x, z }),
      });
    }
    if (sel) items.push({ id: 'deselect', label: 'Clear selection', hint: 'Esc', icon: 'release', run: () => ui().select(null) });
  }
  if (!items.length) return null;
  if (!ref && !title) title = 'Site';
  return { title, subtitle, items };
}

