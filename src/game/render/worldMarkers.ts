/**
 * What the marker layer shows each frame: selection, hover and order-preview
 * rings, the selected vehicle's route and destination, what holds a selected
 * forklift or dock up, and alert pins over anything stuck, broken or offline.
 * The specs are worked out from the state here; the marker layer only draws
 * them.
 */
import type { EntityRef, GameState, Vec2 } from '../../types/game';
import { TRUCK_SPECS } from '../config/vehicles';
import { FLOOR_Y, dockDir, dockWallZ, dockX, type SiteLayout } from '../layout/siteLayout';
import { dockLeadZ, reverseIntoDock } from '../layout/truckRoutes';
import { palletWorldPos, specOf } from '../simulation/helpers';
import { isSet } from '../../utils/format';
import { sampleAt } from '../../utils/math';
import { forkliftHeldUp } from '../ui-model/describe';
import { inService } from '../systems/maintenance';
import { dockWait, forkliftWait } from '../ui-model/waiting';
import { footprintOf } from './footprints';
import type { Footprint, MarkerLayer, PinSpec } from './layers/markers';
import { TUTORIAL_STEP } from '../config/tutorial';

export interface MarkerView {
  selection: EntityRef | null;
  hover: EntityRef | null;
  /** The roof is cut away (interior pins and forklift states are visible). */
  interior: boolean;
  /** Interpolation between ticks. */
  alpha: number;
  /** Seconds since the renderer started (animations). */
  time: number;
}

export interface RoutePreview {
  /** Solid ribbon: where the selected vehicle drives forward. */
  route: Vec2[] | null;
  routeKey: string;
  /** Dotted line: reversing moves and forklift paths. */
  dots: Vec2[] | null;
  dotKey: string;
  dotY: number;
  /** Where it is ultimately heading (a dock or a slot). */
  target: { x: number; y: number; z: number } | null;
}

/** The route, reverse and destination previews for the selected truck or forklift. */
export function routePreview(s: GameState, L: SiteLayout, sel: EntityRef | null): RoutePreview {
  const out: RoutePreview = { route: null, routeKey: '', dots: null, dotKey: '', dotY: 0.08, target: null };
  if (sel?.kind === 'truck') {
    const t = s.trucks[sel.id];
    if (!t?.spawned) return out;
    const m = t.motion;
    if (m) {
      const smp = sampleAt(m.path, m.cum, m.s);
      const rest = [smp.p, ...m.path.slice(smp.i + 1)];
      if (m.reverse) {
        out.dots = rest;
        out.dotKey = `${t.id}:${smp.i}:${Math.round(m.s)}`;
      } else {
        out.route = rest;
        out.routeKey = `${t.id}:${m.cum.length}:${smp.i}:${Math.round(m.s * 2)}`;
      }
      if (m.onArrive === 'dockApproach' && t.assignedDock) {
        // preview the reverse onto the dock from the end of the approach
        const spec = TRUCK_SPECS[t.kind];
        const end = m.path[m.path.length - 1]!;
        const prev = m.path[m.path.length - 2]!;
        const dx = end.x - prev.x;
        const dz = end.z - prev.z;
        const l = Math.hypot(dx, dz) || 1;
        const chain = spec.links.reduce((a, b) => a + b, 0);
        const rear = { x: end.x - (dx / l) * chain, z: end.z - (dz / l) * chain };
        out.dots = reverseIntoDock(spec, rear, { x: -dx / l, z: -dz / l }, dockX(t.assignedDock), dockDir(t.assignedDock));
        out.dotKey = `${t.id}:rev:${t.assignedDock}`;
      }
    }
    if (t.assignedDock && (t.status === 'movingToDock' || t.status === 'docking' || t.status === 'queued' || t.status === 'waitingAtGate')) {
      out.target = { x: dockX(t.assignedDock), y: 0, z: dockLeadZ(specOf(t), dockDir(t.assignedDock)) + 3 * dockDir(t.assignedDock) };
    }
  } else if (sel?.kind === 'forklift') {
    const f = s.forklifts[sel.id];
    if (!f) return out;
    const pts: Vec2[] = [{ x: f.x, z: f.z }];
    for (let i = f.stepIndex; i < f.steps.length; i++) {
      const st = f.steps[i]!;
      if (st.op !== 'drive') continue;
      const start = i === f.stepIndex ? Math.max(1, Math.floor(f.stepProgress)) : 0;
      for (let k = start; k < st.path.length; k++) pts.push(st.path[k]!);
    }
    if (pts.length > 1) {
      out.dots = pts;
      out.dotKey = `${f.id}:${f.stepIndex}:${f.steps.length}:${Math.round(f.x * 2)}:${Math.round(f.z * 2)}`;
      out.dotY = FLOOR_Y + 0.06;
    }
    const task = f.taskId ? s.tasks[f.taskId] : undefined;
    if (task?.destSlot) {
      const d = L.slots[task.destSlot];
      if (d) out.target = { x: d.x, y: d.y, z: d.z };
    } else if (task?.to.kind === 'truck' && task.dockId) out.target = { x: dockX(task.dockId), y: FLOOR_Y, z: dockWallZ(task.dockId) - dockDir(task.dockId) };
  }
  return out;
}

/** Pins over trucks waiting too long, offline docks, broken or stuck forklifts and damaged or miscounted pallets. */
export function alertPins(s: GameState, L: SiteLayout, interior: boolean, alpha: number): PinSpec[] {
  const pins: PinSpec[] = [];
  for (const t of Object.values(s.trucks)) {
    if (!t.spawned) continue;
    const waitLong =
      (t.status === 'waiting' && s.time - t.statusSince > 8) ||
      (t.status === 'waitingAtGate' && t.checkedIn && s.time - t.statusSince > 20) ||
      (t.status === 'queued' && isSet(t.waitStartAt) && s.time - t.waitStartAt > 90 && !t.motion);
    const tutorialPin = s.tutorial.active && s.tutorial.step === TUTORIAL_STEP.arrival && t.tutorial;
    if (waitLong || tutorialPin) {
      const fp = footprintOf(s, L, { kind: 'truck', id: t.id }, alpha);
      if (fp) pins.push({ x: fp.x, y: 4.6, z: fp.z, color: tutorialPin ? 'blue' : 'amber' });
    }
  }
  for (const d of Object.values(s.docks)) {
    if (d.status === 'offline') pins.push({ x: dockX(d.id), y: 7.2, z: dockWallZ(d.id) + dockDir(d.id), color: 'red' });
  }
  if (s.tutorial.active && s.tutorial.step === TUTORIAL_STEP.dock) {
    // the door the guided shift's delivery should go to: the inbound door at a hub, Dock 2 in the classic building
    const id = s.docks.N1 ? 'N1' : 'D2';
    const d2 = s.docks[id];
    if (d2 && !d2.truckId) pins.push({ x: dockX(id), y: 0.4, z: dockWallZ(id) + dockDir(id) * 6, color: 'blue' });
  }
  for (const f of Object.values(s.forklifts)) {
    // a breakdown shows at any zoom: with the roof on, the pin floats above it over the forklift (not a service the player booked)
    if (f.status === 'broken' && !inService(s, f)) pins.push({ x: f.x, y: interior ? FLOOR_Y + 3 : L.building.height + 1.2, z: f.z, color: 'red' });
    else if (interior && forkliftHeldUp(f)) pins.push({ x: f.x, y: FLOOR_Y + 3, z: f.z, color: 'amber' });
  }
  if (interior) {
    // a miscounted pallet (records and count disagree until a recount) has no tint of its own: an amber pin finds it
    for (const p of Object.values(s.pallets)) {
      const miscounted = p.recordedUnits !== p.units && p.loc.kind !== 'truck';
      if (!p.damaged && !miscounted) continue;
      const wp = palletWorldPos(s, L, p);
      if (wp.visible) pins.push({ x: wp.x, y: wp.y + 1.5, z: wp.z, color: p.damaged ? 'red' : 'amber' });
    }
  }
  return pins;
}

/**
 * What holds the selected forklift up (the forklift at the root of its wait, as its panel names it), or, for a selected
 * dock, the forklift its truck's load waits on or for. Null when nothing does, or it is the selection itself.
 */
export function causeOf(s: GameState, sel: EntityRef | null): EntityRef | null {
  let cause: EntityRef | null = null;
  if (sel?.kind === 'forklift') {
    const f = s.forklifts[sel.id];
    cause = f ? (forkliftWait(s, f)?.cause ?? null) : null;
  } else if (sel?.kind === 'dock') cause = dockWait(s, sel.id)?.cause ?? null;
  return cause && !(cause.kind === sel?.kind && cause.id === sel.id) ? cause : null;
}

/** Order preview: a selected truck over a dock, or a selected forklift over somewhere it can take a pallet. */
function previewTarget(sel: EntityRef | null, hover: EntityRef | null): EntityRef | null {
  if (!sel || !hover) return null;
  if (sel.kind === 'truck' && hover.kind === 'dock') return hover;
  if (sel.kind === 'forklift' && (hover.kind === 'slot' || hover.kind === 'dock' || hover.kind === 'pallet' || hover.kind === 'charger')) return hover;
  return null;
}

export function updateWorldMarkers(markers: MarkerLayer, s: GameState, L: SiteLayout, view: MarkerView): void {
  const { selection: sel, hover, alpha, time } = view;
  const pulse = Math.sin(time * 4.2) * 0.12;
  markers.selection.set(footprintOf(s, L, sel, alpha), 0.55 + pulse, 0.22);
  const hov = hover && (!sel || sel.kind !== hover.kind || sel.id !== hover.id) ? hover : null;
  const previewRef = previewTarget(sel, hover);
  const preview: Footprint | null = previewRef ? footprintOf(s, L, previewRef, alpha) : null;
  markers.preview.set(preview, 0.35, 0.16);
  if (preview) markers.hover.set(null, 0, 0);
  else markers.hover.set(footprintOf(s, L, hov, alpha), 0.4, 0.14);
  const r = routePreview(s, L, sel);
  markers.route.set(r.route, 0.9, 0.07, r.routeKey);
  markers.routeDots.set(r.dots, 0.95, r.dotY, r.dotKey);
  // what holds it up: steady amber brackets (no pulse) and a dotted line from the selection to it
  const cause = causeOf(s, sel);
  const cfp = cause ? footprintOf(s, L, cause, alpha) : null;
  const from = cfp && sel ? footprintOf(s, L, sel, alpha) : null;
  markers.cause.set(cfp, 0.35, 0.14);
  // the forklift at the root of a wait often stands deep in an aisle, behind the racks from the camera: with the roof
  // lifted its corners show through them (steady, no glow); with the roof on they stay under it like everything inside
  markers.cause.seeThrough = view.interior;
  markers.causeDots.set(
    cfp && from ? [{ x: from.x, z: from.z }, { x: cfp.x, z: cfp.z }] : null,
    0.75,
    (cfp?.y ?? 0) + 0.1,
    cfp && from ? `${Math.round(from.x * 4)}:${Math.round(from.z * 4)}:${Math.round(cfp.x * 4)}:${Math.round(cfp.z * 4)}` : '',
  );
  markers.setTarget(r.target, time);
  markers.setPins(alertPins(s, L, view.interior, alpha), time);
}
