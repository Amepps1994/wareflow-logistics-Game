/**
 * The Operations view: one press frames the working warehouse (the docks with a trailer's tail, the staging rows,
 * the cross aisle, the rack fronts and the sorting area where there is one) as close as the screen allows, with the
 * roof lifted. The framing comes from the site's own layout (its docks, rack lines and sorting area), the camera's
 * rotation and the part of the screen the HUD leaves free, so a van unit, a grown warehouse and a distribution centre
 * each get their own. Pure: the renderer asks for a frame and glides there (snaps, with reduced motion).
 */
import { DOOR_WIDTH, INTERIOR, RACK_FACES, type SiteLayout } from '../layout/siteLayout';
import { PITCH, VIEW_HEIGHT, type Insets } from './CameraRig';

export interface FrameView {
  width: number;
  height: number;
  insets: Insets;
  yaw: number;
}

export interface OpsFrame {
  /** Ground point to look at, and the zoom. */
  x: number;
  z: number;
  zoom: number;
  /** Whether the whole working area fits at that zoom (false: the closest zoom allowed was kept, centred on it). */
  fits: boolean;
}

/** Zoom range for the view: close enough to lift the roof and see people and cartons, never closer than this. */
export const OPS_ZOOM = { min: 1.35, max: 2.3 };
/** Margin kept round the working area (share of its size). */
const MARGIN = 0.08;
/** Rack bays from the cross aisle the view keeps in: the fronts where forklifts put away and pick. */
const RACK_FRONT_BAYS = 5;

export interface P3 {
  x: number;
  y: number;
  z: number;
}

/** The points the view keeps on screen: each dock (door, trailer tail, staging rows), the rack fronts, the sorting area. */
export function operationsPoints(L: SiteLayout): P3[] {
  const pts: P3[] = [];
  const box = (x0: number, x1: number, z0: number, z1: number, y1: number) => {
    for (const x of [x0, x1]) for (const z of [z0, z1]) for (const y of [0, y1]) pts.push({ x, y, z });
  };
  const lastRow = INTERIOR.stageRows[INTERIOR.stageRows.length - 1]!;
  for (const d of L.docks) {
    // a hub's inbound door: the door and the feeder's climb behind it, no staging rows
    if (d.side === 'north') box(d.x - DOOR_WIDTH / 2 - 0.6, d.x + DOOR_WIDTH / 2 + 0.6, d.wallZ - 3.5, d.wallZ + 8.6, 4.2);
    else box(d.x - DOOR_WIDTH / 2 - 0.6, d.x + DOOR_WIDTH / 2 + 0.6, d.wallZ + 3.5, lastRow - 0.8, 4.2);
  }
  const faces = RACK_FACES.slice(0, Math.max(0, Math.min(RACK_FACES.length, L.rackFaces)));
  if (faces.length) {
    const x0 = Math.min(...faces.map((f) => f.x)) - 0.8;
    const x1 = Math.max(...faces.map((f) => f.x)) + 0.8;
    const bays = INTERIOR.rackBays.slice(0, RACK_FRONT_BAYS);
    box(x0, x1, INTERIOR.crossZ, bays[bays.length - 1]! - 0.8, 3.6);
  }
  if (L.sort) {
    const first = L.sort.lanes[0]!;
    const last = L.sort.lanes[L.sort.lanes.length - 1]!;
    box(first.spurX - 1, last.bayXs[last.bayXs.length - 1]! + 1.2, L.sort.slotZ.north + 1.2, L.sort.slotZ.south - 1.2, 2.4);
  }
  if (L.hold) box(L.hold.spurX - 1, L.hold.bayXs[L.hold.bayXs.length - 1]! + 1.2, L.hold.slotZ.north - 1.2, L.hold.slotZ.south + 1.2, 2.4);
  return pts;
}

/**
 * Where to look and how close, so `points` fill the free part of the screen (the HUD insets taken off) at the camera's
 * rotation. The orthographic camera's screen axes: right = (sin yaw, 0, −cos yaw), up = (−sin p · cos yaw, cos p,
 * −sin p · sin yaw) for pitch p (as CameraRig places it).
 */
export function frameFor(points: P3[], view: FrameView, zoomRange = OPS_ZOOM): OpsFrame {
  if (!points.length) return { x: 0, z: 0, zoom: zoomRange.min, fits: false };
  const sy = Math.sin(view.yaw);
  const cy = Math.cos(view.yaw);
  const sp = Math.sin(PITCH);
  const cp = Math.cos(PITCH);
  let a = Infinity;
  let b = -Infinity;
  let c = Infinity;
  let d = -Infinity;
  for (const p of points) {
    const sx = p.x * sy - p.z * cy;
    const su = -sp * cy * p.x + cp * p.y - sp * sy * p.z;
    a = Math.min(a, sx);
    b = Math.max(b, sx);
    c = Math.min(c, su);
    d = Math.max(d, su);
  }
  // the ground point that sits at the centre of the box on screen
  const across = (a + b) / 2;
  const along = -((c + d) / 2) / sp;
  const x = along * cy + across * sy;
  const z = along * sy - across * cy;
  const w = Math.max(1, view.width);
  const h = Math.max(1, view.height);
  const freeW = Math.max(80, w - view.insets.left - view.insets.right);
  const freeH = Math.max(80, h - view.insets.top - view.insets.bottom);
  // world units across the screen's height at zoom 1 are VIEW_HEIGHT; a pixel is VIEW_HEIGHT / (zoom · h)
  const zw = (freeW * VIEW_HEIGHT) / (h * Math.max(1e-6, (b - a) * (1 + MARGIN)));
  const zh = (freeH * VIEW_HEIGHT) / (h * Math.max(1e-6, (d - c) * (1 + MARGIN)));
  const fit = Math.min(zw, zh);
  const zoom = Math.min(zoomRange.max, Math.max(zoomRange.min, fit));
  return { x, z, zoom, fits: fit >= zoomRange.min };
}

/** The Operations view's frame for a site's layout. */
export function operationsFrame(L: SiteLayout, view: FrameView): OpsFrame {
  return frameFor(operationsPoints(L), view);
}

/** Where the camera looks: the ground point, zoom and rotation. */
export interface Pose {
  x: number;
  z: number;
  zoom: number;
  yaw: number;
}

/** Below this zoom the player has left the Operations view (the roof's automatic setting closes it there too). */
export const OPS_LEAVE_ZOOM = 1.08;

/**
 * Whether the Operations view is on, and what to give back when it ends: the view the player came from (for the
 * second press) and the roof setting it found (it lifts the roof for itself and never changes the setting, so a
 * changed setting means the player took the roof back). Not saved: a new game, another site or another camera
 * request (reset, the whole site, a focus) ends it.
 */
export class OperationsMode {
  private state: { prev: Pose; roof: string; key: string } | null = null;

  get active(): boolean {
    return this.state !== null;
  }

  /** Turn it on from `pose` (the view now), or off: the pose to go to either way (null: stay where you are). */
  toggle(pose: Pose, roof: string, key: string, frame: () => OpsFrame): Pose | null {
    if (this.state) {
      const back = this.state.key === key ? this.state.prev : null;
      this.state = null;
      return back;
    }
    const f = frame();
    this.state = { prev: { ...pose }, roof, key };
    return { x: f.x, z: f.z, zoom: f.zoom, yaw: pose.yaw };
  }

  end(): void {
    this.state = null;
  }

  /** Each frame: still on? Off once the player zooms out past OPS_LEAVE_ZOOM, changes the roof setting or the site changes. */
  check(desiredZoom: number, roof: string, key: string): boolean {
    const st = this.state;
    if (!st) return false;
    if (desiredZoom < OPS_LEAVE_ZOOM || roof !== st.roof || key !== st.key) this.state = null;
    return this.state !== null;
  }
}
