/**
 * Which DOM labels float over the world this frame and what they say: the
 * selected and hovered entity always, plus smart status chips (docked and
 * waiting trucks, the yard tractor while it guides a truck in, stuck or broken
 * forklifts) or everything, depending on the Labels setting.
 */
import * as THREE from 'three';
import type { EntityRef, GameState, Truck } from '../../types/game';
import { FLOOR_Y, LANES, dockDir, dockName, dockWallZ, dockX, type SiteLayout } from '../layout/siteLayout';
import { siteDef } from '../config/sites';
import { product } from '../../data/products';
import { palletWorldPos } from '../simulation/helpers';
import { truckProgress } from '../systems/truckSystem';
import { staffActivity } from '../systems/staffSystem';
import {
  DOCK_STATUS_LABEL,
  FORKLIFT_STATUS_TONE,
  forkliftStatusLabel,
  TRACTOR_STATUS_LABEL,
  TRACTOR_STATUS_TONE,
  TRUCK_STATUS_LABEL,
  TRUCK_STATUS_TONE,
  entityWorldPos,
  forkliftHeldUp,
  truckCargoText,
  type Tone,
} from '../ui-model/describe';
import type { UiSettings } from '../save/saveSystem';
import type { LabelSpec, LabelTone } from './labels';
import { HEAT_LABEL, type ZoneHeat } from '../ui-model/traffic';

/** Where a moving thing's label sits (the vehicle and people layers know their meshes). */
export interface LabelAnchors {
  vehicle(kind: 'truck' | 'forklift' | 'tractor', id: string): THREE.Vector3 | null;
  person(s: GameState, id: string): THREE.Vector3 | null;
}

export interface LabelView {
  mode: UiSettings['labels'];
  selection: EntityRef | null;
  hover: EntityRef | null;
  interior: boolean;
  anchors: LabelAnchors;
  /** The heat map's zones while it is on (their band named on the floor of the busy ones), or null. */
  heat?: ZoneHeat[] | null;
}

const toneOf = (t: Tone): LabelTone => (t === 'accent' ? 'info' : t);

/** Heat map zones named on the floor at most (the busiest). */
const HEAT_LABELS = 4;

const isDocked = (t: Truck) => t.status === 'loading' || t.status === 'unloading' || t.status === 'waiting';

function truckLabel(s: GameState, t: Truck, tone: LabelTone, compact: boolean, anchors: LabelAnchors): LabelSpec | null {
  const pos = anchors.vehicle('truck', t.id);
  if (!pos) return null;
  const status = TRUCK_STATUS_LABEL[t.status];
  const docked = isDocked(t);
  return {
    key: `truck:${t.id}`,
    title: t.id,
    sub: docked ? `${status} ${truckCargoText(s, t)}` : status,
    tone,
    pos,
    progress: docked ? truckProgress({ s }, t) : null,
    compact,
  };
}

/** The label for one entity, or null when it has none or is out of sight. */
export function labelFor(s: GameState, L: SiteLayout, ref: EntityRef, tone: LabelTone, view: Pick<LabelView, 'interior' | 'anchors'>, compact = false): LabelSpec | null {
  const { anchors } = view;
  switch (ref.kind) {
    case 'truck': {
      const t = s.trucks[ref.id];
      return t?.spawned ? truckLabel(s, t, tone, compact, anchors) : null;
    }
    case 'staff': {
      const m = s.staff[ref.id];
      if (!m || m.status === 'offsite') return null;
      const post = m.post;
      const onForklift = post?.kind === 'forklift' && s.forklifts[post.id]?.driverId === m.id;
      const pos = onForklift && post?.kind === 'forklift' ? anchors.vehicle('forklift', post.id) : anchors.person(s, m.id);
      if (!pos) return null;
      if (m.indoor && !view.interior && !onForklift) return null;
      return { key: `st:${m.id}`, title: m.name, sub: staffActivity(s, m), tone, pos, compact };
    }
    case 'tractor': {
      const y = s.yard.tractor;
      const pos = anchors.vehicle('tractor', ref.id);
      if (!y || !pos) return null;
      const sub = y.status === 'assisting' && y.dockId ? `Guiding in at Dock ${y.dockId.slice(1)}` : TRACTOR_STATUS_LABEL[y.status];
      return { key: 'yt', title: y.id, sub, tone, pos, compact };
    }
    case 'forklift': {
      const f = s.forklifts[ref.id];
      const pos = anchors.vehicle('forklift', ref.id);
      if (!f || !pos) return null;
      return { key: `fl:${f.id}`, title: f.id, sub: `${forkliftStatusLabel(s, f)} · ${Math.round(f.battery)}%`, tone, pos, compact };
    }
    case 'pallet': {
      const p = s.pallets[ref.id];
      if (!p) return null;
      const wp = palletWorldPos(s, L, p);
      if (!wp.visible) return null;
      return { key: `pal:${p.id}`, title: p.id, sub: product(p.sku).name, tone, pos: new THREE.Vector3(wp.x, wp.y + 1.7, wp.z), compact };
    }
    case 'dock': {
      const d = s.docks[ref.id];
      if (!d) return null;
      return { key: `dock:${d.id}`, title: dockName(d), sub: DOCK_STATUS_LABEL[d.status], tone, pos: new THREE.Vector3(dockX(d.id), 6.6, dockWallZ(d.id) + dockDir(d.id) * 1.2), compact };
    }
    case 'slot': {
      const def = L.slots[ref.id];
      if (!def) return null;
      const occ = s.slots[ref.id]?.palletId;
      const occupant = occ ? s.pallets[occ] : undefined;
      return {
        key: `slot:${ref.id}`,
        title: def.label,
        sub: occupant ? product(occupant.sku).name : 'Empty',
        tone,
        pos: new THREE.Vector3(def.x, def.y + 1.8, def.z),
        compact,
      };
    }
    case 'stall': {
      const p = entityWorldPos(s, L, ref);
      const occ = s.stalls[Number(ref.id)];
      return p ? { key: `stall:${ref.id}`, title: `Staging bay ${Number(ref.id) + 1}`, sub: occ ?? 'Free', tone, pos: new THREE.Vector3(p.x, 1.2, p.z), compact } : null;
    }
    case 'charger': {
      const c = L.chargers.find((k) => k.id === ref.id);
      const st = s.chargers[ref.id];
      return c
        ? { key: `ch:${ref.id}`, title: `Charger ${ref.id}`, sub: st?.forkliftId ? `${st.forkliftId} charging` : 'Free', tone, pos: new THREE.Vector3(c.x + 1.4, FLOOR_Y + 2.2, c.z), compact }
        : null;
    }
    case 'warehouse':
      return { key: 'wh', title: s.siteName, sub: `${L.hub ? 'Parcel hub' : 'Warehouse'} ${siteDef(s.siteId).code}`, tone, pos: new THREE.Vector3(L.hub ? (L.building.x0 + L.building.x1) / 2 : -16, L.building.height + 2.5, L.hub ? (L.building.z0 + L.building.z1) / 2 : -30), compact };
    case 'gate':
      return { key: 'gate', title: 'Site gate', sub: s.gate.entryTruck ? `${s.gate.entryTruck} at barrier` : 'Clear', tone, pos: new THREE.Vector3(LANES.spine.x, 4, LANES.gateZ), compact };
    default:
      return null;
  }
}

/** Every label to show this frame, selection first, without duplicates. */
export function worldLabelSpecs(s: GameState, L: SiteLayout, view: LabelView): LabelSpec[] {
  const specs: LabelSpec[] = [];
  const seen = new Set<string>();
  const push = (spec: LabelSpec | null) => {
    if (!spec || seen.has(spec.key)) return;
    seen.add(spec.key);
    specs.push(spec);
  };
  const { mode, anchors } = view;
  if (view.selection) push(labelFor(s, L, view.selection, 'select', view));
  if (view.hover) push(labelFor(s, L, view.hover, 'hover', view));
  if (mode === 'off') return specs;
  for (const t of Object.values(s.trucks)) {
    if (!t.spawned) continue;
    const alert = t.status === 'waitingAtGate' || t.status === 'waiting';
    if (mode === 'all' || isDocked(t) || alert || t.status === 'docking') push(truckLabel(s, t, toneOf(TRUCK_STATUS_TONE[t.status]), true, anchors));
  }
  const yt = s.yard.tractor;
  if (yt && (mode === 'all' || yt.status === 'assisting')) push(labelFor(s, L, { kind: 'tractor', id: yt.id }, toneOf(TRACTOR_STATUS_TONE[yt.status]), view, true));
  // the heat map's busy zones, by name and band (so the band never rests on colour alone)
  if (view.heat) {
    // the busiest few only (the zones come busiest first): more would bury the trucks and forklifts under labels
    for (const z of view.heat.slice(0, HEAT_LABELS)) {
      if (z.band < 2) continue;
      const waited = Math.round(z.queuedMin + z.jobsMin);
      push({ key: `heat:${z.id}`, title: z.label, sub: `${HEAT_LABEL[z.band]} · ${waited} min held up`, tone: z.band >= 3 ? 'bad' : 'warn', pos: new THREE.Vector3((z.x0 + z.x1) / 2, FLOOR_Y + 0.6, (z.z0 + z.z1) / 2), compact: true });
    }
  }
  if (view.interior) {
    for (const f of Object.values(s.forklifts)) {
      const show = mode === 'all' || f.status === 'broken' || forkliftHeldUp(f);
      if (show) push(labelFor(s, L, { kind: 'forklift', id: f.id }, toneOf(FORKLIFT_STATUS_TONE[f.status]), view, true));
    }
  }
  return specs;
}
