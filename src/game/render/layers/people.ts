/**
 * Staff on foot and forklift drivers: low-poly people drawn with instancing,
 * each with a face and hair of their own (picked from their staff number, like
 * their name). On the floor they wear a hi-vis vest (orange operators, lime
 * dock checkers, blue clerks, yellow sorters) and a white hard hat, and the
 * dock checkers and sorters carry a hand scanner at their posts. Walkers
 * swing their legs and arms as they go, and bob a little with each step. At their posts they are posed from their
 * work (workPose): a checker with a docked truck at the door holds a tablet, and turns to scan each pallet a forklift
 * brings out of or into the trailer; a sorter scans, labels and confirms the pallet on the bench, in step with the
 * sort itself; with nothing to check they hold the scanner low at their side. A driver sits on every crewed
 * forklift with both hands on the wheel (an uncrewed forklift has an empty
 * seat); the office staff sit at their desks in the office block in shirt
 * sleeves and a lanyard, no hard hat (layout/officeDesks.ts).
 */
import * as THREE from 'three';
import type { GameState, StaffMember } from '../../../types/game';
import { FLOOR_Y } from '../../layout/siteLayout';
import { OFFICE_SHIRT, vestColor } from '../../config/staff';
import { OFFICE_BLOCK, inOfficeBlock } from '../../layout/officeDesks';
import { personHash } from '../../../data/people';
import { GeoBuilder, uploadIfChanged } from '../geo';
import { litMaterial } from '../nightLights';
import { lerpAngle } from '../../../utils/math';
import { PICK_LAYER } from './vehicles';
import { FORKLIFT_SEAT_Y } from '../models/vehicles';
import { BREAK_SEATS, BREAK_SLOTS, breakDx } from '../../layout/walkways';
import { DOCK_WALL_Z, getLayout } from '../../layout/siteLayout';
import { FORKLIFT } from '../../config/balance';
import { STAFF } from '../../config/staff';
import { sortPace } from '../../systems/staffSystem';

/**
 * Someone resting on a seat in the break area: a bench by the table, or the welfare suite's sofa, sat facing the
 * way the seat faces with their hips at its height (layout/walkways.ts BREAK_SEATS). Null while they stand at a
 * standing spot, are still walking to the seat, or are not on a break at all.
 */
export function restSeat(m: Pick<StaffMember, 'post' | 'status' | 'speed' | 'x' | 'z'>, dx = 0): { heading: number; y: number } | null {
  if (m.post?.kind !== 'break' || m.status !== 'idle' || m.speed > 0.05) return null;
  const slot = m.post.slot % BREAK_SLOTS.length;
  const seat = BREAK_SEATS[slot];
  if (!seat) return null;
  const spot = BREAK_SLOTS[slot]!;
  return Math.hypot(m.x - spot.x - dx, m.z - spot.z) > 0.35 ? null : seat;
}

const HIP = 0.86;
/** The shoulder joint, where the arms hang from and swing. */
const SHOULDER = HIP + 0.56;
const SHIRT = '#2b3550';
const TROUSERS = '#30384a';
const BOOT = '#1d222c';
const EYE = '#1d222c';
/** Geometry drawn white takes its colour per instance. */
const TINT = '#ffffff';

/** Skin tones and hair colours, picked per person. */
const SKIN_TONES = ['#f3d2b3', '#e6b98f', '#c99a73', '#b07d55', '#8a5a3a', '#5e3b26'];
const HAIR_COLORS = ['#1d1b1a', '#3a2a20', '#5a3d27', '#8a5a2b', '#b98a4a', '#d8c39a', '#7e7e7e', '#2a2f3d'];

/** A straight leg hanging from the hip (its origin), swung from there while walking. */
function legGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.box(0.17, HIP - 0.08, 0.16, 0, -(HIP - 0.08) / 2, 0, TROUSERS);
  b.box(0.27, 0.09, 0.17, 0.04, -HIP + 0.045, 0, BOOT); // boot
  return b.build();
}

/** Both legs of someone sitting: thighs forward from the hips, shins down to the floor half a metre below. */
function seatedLegsGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  for (const z of [-0.11, 0.11]) {
    b.box(0.46, 0.14, 0.16, 0.2, HIP - 0.05, z, TROUSERS);
    b.box(0.16, 0.3, 0.16, 0.5, HIP - 0.27, z, TROUSERS);
    b.box(0.27, 0.08, 0.17, 0.55, HIP - 0.46, z, BOOT);
  }
  return b.build();
}

/** A sleeve hanging from the shoulder (its origin). */
function armGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.rbox(0.13, 0.5, 0.12, 0.04, 0, -0.26, 0, SHIRT);
  return b.build();
}

/** The hand under a sleeve, in the person's own skin tone. */
function handGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.box(0.1, 0.09, 0.09, 0.01, -0.55, 0, TINT);
  return b.build();
}

function vestGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.rbox(0.3, 0.6, 0.47, 0.07, 0, HIP + 0.31, 0, TINT);
  return b.build();
}

function bandGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.box(0.315, 0.06, 0.485, 0, HIP + 0.17, 0, TINT);
  b.box(0.315, 0.05, 0.485, 0, HIP + 0.4, 0, TINT);
  return b.build();
}

/** The eyes, on the front of the face (the model faces +x). */
function eyes(b: GeoBuilder): void {
  for (const z of [-0.045, 0.045]) b.box(0.035, 0.035, 0.04, 0.11, HIP + 0.79, z, EYE);
}

/** The hard hat with its peak, and the eyes: someone on the floor. */
function bodyGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.sphere(0.145, 0, HIP + 0.84, 0, '#f6f8fc', 12, 6, { top: 1 });
  b.cyl(0.165, 0.165, 0.025, 14, 0, HIP + 0.83, 0, '#e9edf5');
  b.box(0.09, 0.02, 0.17, 0.19, HIP + 0.828, 0, '#e9edf5');
  eyes(b);
  return b.build();
}

/** The skin of someone on the floor: the neck and the face under the hat (the hands hang with the arms). */
function skinGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.box(0.1, 0.08, 0.1, 0, HIP + 0.64, 0, TINT); // neck
  b.sphere(0.125, 0, HIP + 0.78, 0, TINT, 10, 8);
  return b.build();
}

/** Hair showing under the hard hat's brim, at the back and sides. */
function hairBandGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.cyl(0.132, 0.128, 0.07, 12, -0.015, HIP + 0.775, 0, TINT);
  return b.build();
}

/** Shirt sleeves, forearms forward onto the desk, a lanyard and the eyes: someone at a desk in the office. */
function officeBodyGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  for (const z of [-0.29, 0.29]) {
    b.box(0.13, 0.3, 0.12, 0, HIP + 0.42, z, '#e9edf5');
    b.box(0.32, 0.1, 0.1, -0.16, HIP + 0.24, z * 0.85, '#e9edf5');
  }
  // the lanyard and badge down the front of the shirt (the model faces +x)
  b.box(0.02, 0.3, 0.02, 0.16, HIP + 0.4, 0.04, '#2554e8');
  b.box(0.02, 0.1, 0.07, 0.165, HIP + 0.22, 0.04, '#f4f6fa');
  eyes(b);
  return b.build();
}

/** The skin of someone at a desk: hands forward on the keyboard, the neck and the face. */
function officeSkinGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  for (const z of [-0.29, 0.29]) b.box(0.09, 0.08, 0.09, -0.33, HIP + 0.24, z * 0.8, TINT);
  b.box(0.1, 0.08, 0.1, 0, HIP + 0.64, 0, TINT);
  b.sphere(0.125, 0, HIP + 0.78, 0, TINT, 10, 8);
  return b.build();
}

/** A full head of hair for the office, no hat. */
function hairCapGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.sphere(0.134, -0.02, HIP + 0.815, 0, TINT, 10, 6, { top: 1 });
  return b.build();
}

/** A tablet held flat in the left hand, its screen lit, for checking a truck's load off its list. */
function tabletGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.box(0.2, 0.02, 0.27, 0.12, -0.56, 0.06, '#1d222c');
  b.box(0.17, 0.004, 0.23, 0.12, -0.548, 0.06, '#8fc3e8');
  return b.build();
}

/** A shipping label held in the left hand, about to go on the pallet. */
function labelGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.box(0.1, 0.004, 0.14, 0.08, -0.6, 0.02, '#f4f6fa');
  return b.build();
}

/** A hand scanner, held in the right hand: placed with the right arm, so it swings and lifts with it. */
function scannerGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.box(0.08, 0.16, 0.06, 0.07, -0.53, 0, '#1d222c');
  b.box(0.05, 0.05, 0.02, 0.07, -0.47, 0.035, '#5fd38d');
  return b.build();
}

/** Seat height of an office chair (the cushion's top above the office floor). */
const CHAIR_SEAT = 0.5;

/** How far the arms swing against the legs while walking, and where they go on a forklift's wheel, resting on a table or holding a scanner up. */
const ARM_SWING = 0.6;
const ARMS_ON_WHEEL = 1.05;
const ARMS_RESTING = 0.8;
const ARM_SCANNING = 0.95;
/** A checker or sorter at their post with nothing to check: the scanner held low at their side. */
const ARM_READY = 0.18;
/**
 * The arms (right, left; radians forward from hanging) for each kind of work: ready (scanner low), checking a docked
 * truck's load on the tablet, scanning a pallet, putting a label on one, confirming it at the bench's screen.
 */
const ARMS: Record<WorkPose, { right: number; left: number }> = {
  ready: { right: ARM_READY, left: 0 },
  check: { right: 0.32, left: 1.0 },
  scan: { right: ARM_SCANNING, left: 0.25 },
  label: { right: 0.62, left: 0.82 },
  confirm: { right: 1.18, left: 0.1 },
};
/** How far someone at their post turns to face the pallet they scan (radians each way, at most). */
const TURN_MAX = 1.2;
/** The scanning arm's small rise and fall while scanning (radians), and how fast it goes (a cycle a sim second, frozen when paused). */
const SCAN_NOD = 0.12;
const SCAN_RATE = Math.PI * 2;

const MAX_START = 48;
const Z_AXIS = new THREE.Vector3(0, 0, 1);

export type WorkPose = 'ready' | 'check' | 'scan' | 'label' | 'confirm';

/**
 * What a checker or sorter at their post is doing, from the game's own state alone, and where they look while they
 * scan (`face`, a point on the floor, or null to keep facing as they stand); null for anyone else.
 *
 *  - A dock checker with no truck docked at their door: 'ready' (the scanner held low). With one docked: 'check' (the
 *    load on the tablet), and 'scan' while a forklift on that truck's work is at the door with a pallet on its forks or
 *    taking one (turned to it); at a conveyor door, 'scan' while the crew lift the load onto the conveyor.
 *  - A sorter with a pallet on the bench: 'scan', then 'label', then 'confirm', in step with the sort's own timer
 *    (STAFF.sortSeconds at their pace); 'ready' with none, or while walking to the stand.
 */
export function workPose(s: GameState, m: StaffMember): { pose: WorkPose; face: { x: number; z: number } | null } | null {
  if (m.status !== 'working') return null;
  if (m.role === 'checker' && m.post?.kind === 'dock') {
    const d = s.docks[m.post.id];
    const t = d?.truckId ? s.trucks[d.truckId] : undefined;
    if (!d || !t || !(t.status === 'loading' || t.status === 'unloading' || t.status === 'waiting')) return { pose: 'ready', face: null };
    if (d.conveyor === 'fitted') return { pose: t.status === 'unloading' ? 'scan' : 'check', face: null };
    for (const f of Object.values(s.forklifts)) {
      const k = f.taskId ? s.tasks[f.taskId] : undefined;
      if (!k || k.truckId !== t.id || f.z < DOCK_WALL_Z - 3.6 || Math.hypot(f.x - m.x, f.z - m.z) > 4.6) continue;
      const handling = f.status === 'pickingUp' || f.status === 'droppingOff' || !!f.carried;
      if (handling) return { pose: 'scan', face: { x: f.x + Math.cos(f.heading) * FORKLIFT.reach, z: f.z + Math.sin(f.heading) * FORKLIFT.reach } };
    }
    return { pose: 'check', face: null };
  }
  if (m.role === 'sorter' && m.post?.kind === 'sort') {
    if (!m.sorting || m.speed > 0.05 || !s.pallets[m.sorting]) return { pose: 'ready', face: null };
    const k = (s.time - m.timer) / (STAFF.sortSeconds / sortPace(s, m));
    return { pose: k < 0.35 ? 'scan' : k < 0.8 ? 'label' : 'confirm', face: null };
  }
  return null;
}

/** The turn (radians, at most TURN_MAX either way) from heading `h` at (x, z) towards a point, for someone at their post. */
export function turnTowards(h: number, x: number, z: number, face: { x: number; z: number } | null): number {
  if (!face) return 0;
  let d = Math.atan2(face.z - z, face.x - x) - h;
  while (d > Math.PI) d -= Math.PI * 2;
  while (d < -Math.PI) d += Math.PI * 2;
  return Math.max(-TURN_MAX, Math.min(TURN_MAX, d));
}

/** The staff number in an id (ST-012 → 12). */
const numberOf = (id: string) => Number(id.slice(3)) || 0;

export class PeopleLayer {
  readonly group = new THREE.Group();
  /** Invisible pick boxes (layer 1); instance i belongs to ids[i]. */
  pick: THREE.InstancedMesh;
  ids: string[] = [];
  /** Indoor flag per pick instance (picking inside needs the cutaway). */
  indoor: boolean[] = [];
  private body: THREE.InstancedMesh;
  private skin: THREE.InstancedMesh;
  private hairBand: THREE.InstancedMesh;
  private officeBody: THREE.InstancedMesh;
  private officeSkin: THREE.InstancedMesh;
  private hairCap: THREE.InstancedMesh;
  private scanner: THREE.InstancedMesh;
  private tablet: THREE.InstancedMesh;
  private label: THREE.InstancedMesh;
  private vest: THREE.InstancedMesh;
  private band: THREE.InstancedMesh;
  private legL: THREE.InstancedMesh;
  private legR: THREE.InstancedMesh;
  private seated: THREE.InstancedMesh;
  private armL: THREE.InstancedMesh;
  private armR: THREE.InstancedMesh;
  private handL: THREE.InstancedMesh;
  private handR: THREE.InstancedMesh;
  private capacity = 0;
  /**
   * At High and Ultra (GraphicsPreset.packPeople), every part's matrices in one buffer, a part's block after another
   * (instance i of part k at (k * capacity + i) * 16): each part's mesh reads its own block of it. One buffer goes to
   * the GPU a frame, and only when someone moved, where eighteen did before: on the Intel at High, re-sending eighteen
   * buffers a frame made frames uneven, the p95 frame time about a sixth longer than 1.15.0's. At Balanced and Low the
   * one bigger upload made more frames late instead, so there each part keeps its own buffer, sent when it changed
   * (post-v1.16 K3). Blocks, not interleaved: WebGL allows a stride of at most 255 bytes, three matrices.
   */
  private packed: THREE.InstancedInterleavedBuffer | null = null;
  /** What the packed buffer held when it was last sent (to send it again only when it changed). */
  private sent: Float32Array | null = null;
  /** Each part's block in the packed buffer. */
  private slots = new Map<THREE.InstancedMesh, number>();
  /** Whether the parts' matrices are packed (see `packed`). */
  private packing = false;

  /** Pack the parts' matrices into one buffer or not (the graphics setting's packPeople); rebuilds the meshes on a change. */
  setPacking(on: boolean): void {
    if (on === this.packing) return;
    this.packing = on;
    this.grow(this.capacity);
  }
  private m = new THREE.Matrix4();
  private q = new THREE.Quaternion();
  private e = new THREE.Euler();
  private v = new THREE.Vector3();
  private one = new THREE.Vector3(1, 1, 1);
  private color = new THREE.Color();
  private q2 = new THREE.Quaternion();
  private swingQ = new THREE.Quaternion();
  private joint = new THREE.Vector3();
  private zero = new THREE.Matrix4().makeScale(0, 0, 0);

  constructor() {
    this.group.name = 'people';
    const lit = () => litMaterial({ vertexColors: true });
    this.body = this.make(bodyGeometry(), lit());
    this.skin = this.make(skinGeometry(), lit());
    this.hairBand = this.make(hairBandGeometry(), lit());
    this.officeBody = this.make(officeBodyGeometry(), lit());
    this.officeSkin = this.make(officeSkinGeometry(), lit());
    this.hairCap = this.make(hairCapGeometry(), lit());
    this.scanner = this.make(scannerGeometry(), lit());
    this.tablet = this.make(tabletGeometry(), lit());
    this.label = this.make(labelGeometry(), lit());
    this.vest = this.make(vestGeometry(), lit());
    this.band = this.make(bandGeometry(), new THREE.MeshBasicMaterial({ color: '#e6edf7' }));
    this.legL = this.make(legGeometry(), lit());
    this.legR = this.make(legGeometry(), lit());
    this.seated = this.make(seatedLegsGeometry(), lit());
    this.armL = this.make(armGeometry(), lit());
    this.armR = this.make(armGeometry(), lit());
    this.handL = this.make(handGeometry(), lit());
    this.handR = this.make(handGeometry(), lit());
    this.pick = this.makePick();
    this.grow(MAX_START);
  }

  private make(geo: THREE.BufferGeometry, mat: THREE.Material): THREE.InstancedMesh {
    const im = new THREE.InstancedMesh(geo, mat, 1);
    im.castShadow = true;
    im.frustumCulled = false;
    im.count = 0;
    return im;
  }

  private makePick(): THREE.InstancedMesh {
    const im = new THREE.InstancedMesh(new THREE.BoxGeometry(0.8, 1.9, 0.8).translate(0, 0.95, 0), new THREE.MeshBasicMaterial({ visible: false }), 1);
    im.layers.set(PICK_LAYER);
    im.count = 0;
    return im;
  }

  /** Every drawn part (not the pick boxes), in their blocks' order in the packed buffer. */
  private get parts(): THREE.InstancedMesh[] {
    return [this.body, this.skin, this.hairBand, this.officeBody, this.officeSkin, this.hairCap, this.scanner, this.tablet, this.label, this.vest, this.band, this.legL, this.legR, this.seated, this.armL, this.armR, this.handL, this.handR];
  }

  /** Part `im`'s matrix for person `i`, into the packed buffer. */
  private put(im: THREE.InstancedMesh, i: number, m: THREE.Matrix4): void {
    if (this.packed) m.toArray(this.packed.array as Float32Array, (this.slots.get(im)! * this.capacity + i) * 16);
    else im.setMatrixAt(i, m);
  }

  /** The instanced meshes with a colour per person. */
  private get colored(): THREE.InstancedMesh[] {
    return [this.vest, this.skin, this.officeSkin, this.hairBand, this.hairCap, this.handL, this.handR];
  }

  private get plain(): THREE.InstancedMesh[] {
    return [this.body, this.officeBody, this.scanner, this.tablet, this.label, this.band, this.legL, this.legR, this.seated, this.armL, this.armR, this.pick];
  }

  /** Re-create the instanced meshes with room for `n` people. */
  private grow(n: number): void {
    const swap = (old: THREE.InstancedMesh, colored = false) => {
      const im = new THREE.InstancedMesh(old.geometry, old.material, n);
      im.castShadow = old.castShadow;
      im.frustumCulled = false;
      im.layers.mask = old.layers.mask;
      im.count = 0;
      if (colored) im.instanceColor = new THREE.InstancedBufferAttribute(new Float32Array(n * 3).fill(1), 3);
      this.group.remove(old);
      this.group.add(im);
      return im;
    };
    this.body = swap(this.body);
    this.skin = swap(this.skin, true);
    this.hairBand = swap(this.hairBand, true);
    this.officeBody = swap(this.officeBody);
    this.officeSkin = swap(this.officeSkin, true);
    this.hairCap = swap(this.hairCap, true);
    this.scanner = swap(this.scanner);
    this.tablet = swap(this.tablet);
    this.label = swap(this.label);
    this.vest = swap(this.vest, true);
    this.band = swap(this.band);
    this.legL = swap(this.legL);
    this.legR = swap(this.legR);
    this.seated = swap(this.seated);
    this.armL = swap(this.armL);
    this.armR = swap(this.armR);
    this.handL = swap(this.handL, true);
    this.handR = swap(this.handR, true);
    this.pick = swap(this.pick);
    const parts = this.parts;
    this.sent = null;
    this.slots.clear();
    this.packed = this.packing ? new THREE.InstancedInterleavedBuffer(new Float32Array(n * parts.length * 16), 16, 1) : null;
    if (this.packed) {
      parts.forEach((im, k) => {
        this.slots.set(im, k);
        im.instanceMatrix = new THREE.InterleavedBufferAttribute(this.packed!, 16, k * n * 16) as unknown as THREE.InstancedBufferAttribute;
      });
    }
    // instances move every frame: keep the raycast bounds wide open
    this.pick.boundingSphere = new THREE.Sphere(new THREE.Vector3(), 1e5);
    this.capacity = n;
  }

  /** A limb hung from `joint` (in the person's frame) and swung forward by `angle`, placed on instance `i` of each mesh. */
  private limb(i: number, angle: number, jx: number, jy: number, jz: number, ...meshes: THREE.InstancedMesh[]): void {
    this.q2.copy(this.q).multiply(this.swingQ.setFromAxisAngle(Z_AXIS, angle));
    this.joint.set(jx, jy, jz).applyQuaternion(this.q).add(this.v);
    this.m.compose(this.joint, this.q2, this.one);
    for (const im of meshes) this.put(im, i, this.m);
  }

  update(s: GameState, alpha: number, calm = false): void {
    const people = Object.values(s.staff ?? {});
    const seatDx = breakDx(getLayout(s));
    const shown: { m: StaffMember; x: number; y: number; z: number; h: number; seated: boolean; desk?: boolean; bench?: boolean }[] = [];
    for (const m of people) {
      if (m.status === 'offsite') continue;
      // at their desk in the office block: seated on the chair, facing the screen
      if (m.post?.kind === 'office' && m.status === 'working') {
        shown.push({ m, x: m.x, y: OFFICE_BLOCK.floorY + CHAIR_SEAT - HIP, z: m.z, h: m.heading, seated: true, desk: true });
        continue;
      }
      // on a break, sat on a bench by the table or on the sofa
      const seat = restSeat(m, seatDx);
      if (seat) {
        shown.push({ m, x: m.x, y: FLOOR_Y + seat.y - HIP, z: m.z, h: seat.heading, seated: true, bench: true });
        continue;
      }
      const aboard = m.post?.kind === 'forklift' && (m.status === 'working' || m.status === 'handover') && s.forklifts[m.post.id]?.driverId === m.id;
      if (aboard) {
        const f = s.forklifts[(m.post as { id: string }).id]!;
        const x = f.prevX + (f.x - f.prevX) * alpha;
        const z = f.prevZ + (f.z - f.prevZ) * alpha;
        const h = lerpAngle(f.prevHeading, f.heading, alpha);
        // the seat is 0.38 m behind the forklift's centre; the hips go on its cushion
        shown.push({ m, x: x - Math.cos(h) * 0.38, y: FLOOR_Y + FORKLIFT_SEAT_Y - HIP, z: z - Math.sin(h) * 0.38, h, seated: true });
        continue;
      }
      const x = m.prevX + (m.x - m.prevX) * alpha;
      const z = m.prevZ + (m.z - m.prevZ) * alpha;
      const h = lerpAngle(m.prevHeading, m.heading, alpha);
      // on the warehouse floor, the office block's floor, or the ground
      shown.push({ m, x, y: m.indoor ? FLOOR_Y : inOfficeBlock(m) ? OFFICE_BLOCK.floorY : 0.02, z, h, seated: false });
    }
    if (shown.length > this.capacity) this.grow(Math.max(shown.length, this.capacity * 2));
    this.ids.length = 0;
    this.indoor.length = 0;
    shown.forEach((p, i) => {
      const n = numberOf(p.m.id);
      const desk = !!p.desk;
      // legs swing from the hips while walking, and the body rises a little on each step
      const walking = !p.seated && p.m.speed > 0.05;
      const phase = Math.sin(p.m.stride * 4.2);
      const swing = walking ? phase * 0.55 : 0;
      // at their post: posed from their work, turned to face the pallet they scan (never while walking or sitting)
      const work = p.seated || walking ? null : workPose(s, p.m);
      const turn = work ? turnTowards(p.h, p.x, p.z, work.face) : 0;
      this.q.setFromEuler(this.e.set(0, -(p.h + turn), 0));
      this.v.set(p.x, p.y + (walking ? Math.abs(phase) * 0.02 : 0), p.z);
      this.m.compose(this.v, this.q, this.one);
      // the floor kit (hard hat, hi-vis bands) or the office one (shirt sleeves, lanyard, no hat)
      this.put(this.vest, i, this.m);
      this.vest.setColorAt(i, this.color.set(desk ? OFFICE_SHIRT[p.m.role] : vestColor(p.m.role)));
      this.put(this.body, i, desk ? this.zero : this.m);
      this.put(this.skin, i, desk ? this.zero : this.m);
      this.put(this.hairBand, i, desk ? this.zero : this.m);
      this.put(this.band, i, desk ? this.zero : this.m);
      this.put(this.officeBody, i, desk ? this.m : this.zero);
      this.put(this.officeSkin, i, desk ? this.m : this.zero);
      this.put(this.hairCap, i, desk ? this.m : this.zero);
      // sitting: thighs forward on the seat; walking or standing: a leg each side
      this.put(this.seated, i, p.seated ? this.m : this.zero);
      // their own face and hair
      this.color.set(SKIN_TONES[personHash(s.seed ^ 0x51ed27, n) % SKIN_TONES.length]!);
      this.skin.setColorAt(i, this.color);
      this.officeSkin.setColorAt(i, this.color);
      this.handL.setColorAt(i, this.color);
      this.handR.setColorAt(i, this.color);
      this.color.set(HAIR_COLORS[personHash(s.seed ^ 0x2c6b1f, n) % HAIR_COLORS.length]!);
      this.hairBand.setColorAt(i, this.color);
      this.hairCap.setColorAt(i, this.color);
      // a hand scanner while a checker or a sorter is at their post: up to scan (with a small nod, from the sim clock, so
      // it holds when the game is paused, and none with reduced motion), low at their side with nothing to check; a
      // tablet in the other hand while checking a load, a label while labelling
      const pose = work?.pose ?? null;
      const nod = pose === 'scan' && !calm ? Math.sin(s.time * SCAN_RATE + n) * SCAN_NOD : 0;
      for (const [leg, side, sign] of [
        [this.legL, -0.11, 1],
        [this.legR, 0.11, -1],
      ] as const) {
        if (p.seated) this.put(leg, i, this.zero);
        else this.limb(i, swing * sign, 0, HIP, side, leg);
      }
      // the arms: hidden at a desk (the office kit has them on the desk), on the wheel of a forklift, swinging against
      // the legs on foot; the right one lifts the scanner
      for (const [arm, hand, side, sign] of [
        [this.armL, this.handL, -0.29, 1],
        [this.armR, this.handR, 0.29, -1],
      ] as const) {
        if (desk) {
          this.put(arm, i, this.zero);
          this.put(hand, i, this.zero);
          (sign < 0 ? [this.scanner] : [this.tablet, this.label]).forEach((k) => this.put(k, i, this.zero));
          continue;
        }
        const angle = p.seated ? (p.bench ? ARMS_RESTING : ARMS_ON_WHEEL) : pose ? (sign < 0 ? ARMS[pose].right + nod : ARMS[pose].left) : -sign * swing * ARM_SWING;
        this.limb(i, angle, 0, SHOULDER, side, arm, hand);
        if (sign < 0) this.put(this.scanner, i, pose ? this.m : this.zero);
        else {
          this.put(this.tablet, i, pose === 'check' ? this.m : this.zero);
          this.put(this.label, i, pose === 'label' ? this.m : this.zero);
        }
      }
      // pick box (walkers, people at desks and on the benches: drivers are picked with their forklift)
      if (p.seated && !p.desk && !p.bench) this.m.makeScale(0, 0, 0);
      else this.m.compose(this.v, this.q, this.one);
      this.pick.setMatrixAt(i, this.m);
      this.ids.push(p.m.id);
      this.indoor.push(p.m.indoor);
    });
    // to the GPU only when it changed (geo.uploadIfChanged): people at their posts hold still
    for (const im of [...this.colored, ...this.plain]) {
      im.count = shown.length;
      if (im.instanceColor) uploadIfChanged(im.instanceColor, im.count);
    }
    this.pick.instanceMatrix.needsUpdate = true;
    // the matrices: to the GPU only when someone moved (people at their posts and on the benches hold still)
    if (!this.packed) {
      for (const im of this.parts) uploadIfChanged(im.instanceMatrix, im.count);
      return;
    }
    const a = this.packed.array as Float32Array;
    const used = a.length;
    let changed = !this.sent || this.sent.length !== a.length;
    if (!changed) for (let k = 0; k < used; k++) if (a[k] !== this.sent![k]) {
      changed = true;
      break;
    }
    if (changed) {
      if (!this.sent || this.sent.length !== a.length) this.sent = new Float32Array(a.length);
      this.sent.set(a.subarray(0, used));
      this.packed.needsUpdate = true;
    }
  }

  /** Where a label above someone's head goes. */
  anchorOf(s: GameState, id: string): THREE.Vector3 | null {
    const i = this.ids.indexOf(id);
    if (i < 0) return null;
    this.pick.getMatrixAt(i, this.m);
    const p = new THREE.Vector3().setFromMatrixPosition(this.m);
    const m = s.staff?.[id];
    if (!m) return null;
    return p.add(new THREE.Vector3(0, 2.3, 0));
  }

  clear(): void {
    for (const im of [...this.colored, ...this.plain]) im.count = 0;
    this.ids.length = 0;
  }
}
