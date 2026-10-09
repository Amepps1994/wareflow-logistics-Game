/**
 * WorldRenderer — the imperative Three.js view of the simulation.
 *
 * Owns the WebGL renderer, scene, lights, camera rig and all render layers,
 * drives the simulation from requestAnimationFrame (the sim itself runs on its
 * own fixed tick), turns pointer input into selection / context commands, and
 * mirrors UI state (selection, hover, settings) into world markers and labels.
 */
import * as THREE from 'three';
import type { EntityRef, GameState, SimEffect, Truck } from '../../types/game';
import { useGameStore } from '../../stores/gameStore';
import { useUiStore } from '../../stores/uiStore';
import { getLayout, FLOOR_Y, LANES, BUILDING, dockX, type SiteLayout } from '../layout/siteLayout';
import { TRUCK_SPECS } from '../config/vehicles';
import { reverseIntoDock, dockLeadZ } from '../layout/truckRoutes';
import { palletWorldPos, specOf } from '../simulation/helpers';
import { audio } from '../audio/audioService';
import { loopLevels } from '../audio/soundscape';
import { CameraRig } from './CameraRig';
import { buildStaticWorld } from './layers/staticWorld';
import { WarehouseLayer } from './layers/warehouse';
import { PICK_LAYER, VehicleLayer } from './layers/vehicles';
import { PalletLayer } from './layers/pallets';
import { StaticPicks } from './layers/picks';
import { MarkerLayer, type Footprint, type PinSpec } from './layers/markers';
import { LabelLayer, type LabelSpec, type LabelTone } from './labels';
import { TouchGestures, type GestureEvent } from './touchGestures';
import { P } from './palette';
import { GeoBuilder, mesh } from './geo';
import { waitForFonts } from './textures';
import {
  DOCK_STATUS_LABEL,
  FORKLIFT_STATUS_LABEL,
  FORKLIFT_STATUS_TONE,
  TRACTOR_STATUS_LABEL,
  TRACTOR_STATUS_TONE,
  TRUCK_STATUS_LABEL,
  TRUCK_STATUS_TONE,
  isInterior,
  truckCargoText,
  entityWorldPos,
  type Tone,
} from '../ui-model/describe';
import { truckProgress } from '../systems/truckSystem';
import { TRACTOR, tractorBody } from '../systems/yardSystem';
import { staffActivity } from '../systems/staffSystem';
import { PeopleLayer } from './layers/people';
import { sampleAt } from '../../utils/math';
import { isSet } from '../../utils/format';
import { siteDef } from '../config/sites';
import { product } from '../../data/products';

export interface PickResult {
  entity: EntityRef | null;
  /** Special targets: 'ground' outside, 'floor' inside the warehouse. */
  surface: 'ground' | 'floor' | null;
  point: THREE.Vector3 | null;
}

export type ContextHandler = (pick: PickResult, screen: { x: number; y: number }) => void;

const PRIORITY: Record<string, number> = {
  truck: 0,
  tractor: 0,
  staff: 0.5,
  forklift: 1,
  pallet: 2,
  charger: 3,
  slot: 4,
  dock: 5,
  stall: 6,
  gate: 7,
  warehouse: 8,
  floor: 9,
  ground: 10,
};

const toneOf = (t: Tone): LabelTone => (t === 'accent' ? 'info' : t);

let instance: WorldRenderer | null = null;
export const getRenderer = () => instance;

export class WorldRenderer {
  private renderer: THREE.WebGLRenderer;
  private scene = new THREE.Scene();
  readonly rig = new CameraRig();
  private sun: THREE.DirectionalLight;
  private warehouse = new WarehouseLayer();
  private vehicles = new VehicleLayer();
  private people = new PeopleLayer();
  private pallets = new PalletLayer();
  private picks = new StaticPicks();
  private markers = new MarkerLayer();
  private labels: LabelLayer;
  private entryArm = new THREE.Group();
  private exitArm = new THREE.Group();
  private raycaster = new THREE.Raycaster();
  private pointer = { x: 0, y: 0, inside: false, moved: false };
  private down: { x: number; y: number; button: number; px: number; py: number; t: number; dragging: boolean } | null = null;
  private raf = 0;
  private last = 0;
  private lastBump = 0;
  private session = -1;
  private camSeq = 0;
  private cutAuto = false;
  private disposed = false;
  private resizeObs: ResizeObserver;
  private time = 0;
  private ready = false;
  private scenery: THREE.Group | null = null;
  private sceneryFor = '';
  /** Touch input: gesture recognition, the last touch time, the long-press ring. */
  private touch = new TouchGestures();
  private lastTouchAt = -1e9;
  private pressRing: HTMLDivElement;
  private lastSoundscape = 0;
  onContext: ContextHandler | null = null;

  constructor(private container: HTMLElement) {
    instance = this;
    this.renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: 'high-performance', preserveDrawingBuffer: false });
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
    this.renderer.outputColorSpace = THREE.SRGBColorSpace;
    this.renderer.toneMapping = THREE.NeutralToneMapping;
    this.renderer.toneMappingExposure = 1.02;
    this.renderer.shadowMap.enabled = true;
    this.renderer.shadowMap.type = THREE.PCFShadowMap;
    const canvas = this.renderer.domElement;
    canvas.className = 'wf-canvas';
    canvas.setAttribute('aria-label', 'Warehouse world view. Click vehicles, docks and pallets to inspect them; right-click to give orders.');
    canvas.tabIndex = 0;
    container.appendChild(canvas);
    this.labels = new LabelLayer(container);
    this.pressRing = document.createElement('div');
    this.pressRing.className = 'wf-press';
    this.pressRing.hidden = true;
    this.pressRing.setAttribute('aria-hidden', 'true');
    container.appendChild(this.pressRing);

    this.scene.background = new THREE.Color(P.background);
    this.scene.fog = new THREE.Fog(P.background, 300, 560);
    const hemi = new THREE.HemisphereLight('#f6f9ff', '#c2cce2', 1.75);
    this.scene.add(hemi);
    this.sun = new THREE.DirectionalLight('#ffffff', 2.15);
    this.sun.castShadow = true;
    this.sun.shadow.mapSize.set(2048, 2048);
    this.sun.shadow.bias = -0.0005;
    this.sun.shadow.normalBias = 0.03;
    this.sun.shadow.radius = 3;
    const sc = this.sun.shadow.camera;
    sc.near = 1;
    sc.far = 420;
    this.scene.add(this.sun, this.sun.target);

    this.scene.add(this.warehouse.group, this.vehicles.group, this.people.group, this.pallets.group, this.picks.group, this.markers.group);
    this.buildGateArms();

    this.resizeObs = new ResizeObserver(() => this.resize());
    this.resizeObs.observe(container);
    this.resize();
    this.bindInput(canvas);
  }

  async init(): Promise<void> {
    await waitForFonts(1400);
    if (this.disposed) return;
    this.setScenery(useGameStore.getState().sim.state.siteId);
    this.ready = true;
    if (import.meta.env.DEV) this.exposeDebug();
    this.last = performance.now();
    this.raf = requestAnimationFrame(this.frame);
  }

  dispose(): void {
    this.disposed = true;
    cancelAnimationFrame(this.raf);
    this.resizeObs.disconnect();
    this.labels.dispose();
    this.pressRing.remove();
    this.renderer.dispose();
    this.renderer.domElement.remove();
    if (instance === this) instance = null;
  }

  /** Swap the surroundings when the site on screen changes. */
  private setScenery(siteId: string): void {
    if (siteId === this.sceneryFor && this.scenery) return;
    if (this.scenery) {
      this.scene.remove(this.scenery);
      this.scenery.traverse((o) => {
        if (o instanceof THREE.Mesh) {
          o.geometry.dispose();
          const mats = Array.isArray(o.material) ? o.material : [o.material];
          for (const m of mats) {
            (m as THREE.MeshBasicMaterial).map?.dispose();
            m.dispose();
          }
        }
      });
    }
    this.scenery = buildStaticWorld(siteId);
    this.sceneryFor = siteId;
    this.scene.add(this.scenery);
  }

  private resize(): void {
    const w = this.container.clientWidth;
    const h = this.container.clientHeight;
    this.renderer.setSize(w, h, false);
    this.renderer.domElement.style.width = `${w}px`;
    this.renderer.domElement.style.height = `${h}px`;
    this.rig.resize(w, h);
  }

  private buildGateArms(): void {
    const arm = (len: number) => {
      const g = new GeoBuilder();
      const seg = len / 6;
      for (let i = 0; i < 6; i++) g.box(seg, 0.14, 0.12, seg * (i + 0.5), 0, 0, i % 2 ? '#ffffff' : '#e0483e');
      return mesh(g.build(), undefined, 'cast');
    };
    const ea = arm(4.6);
    ea.rotation.y = Math.PI; // extends west
    this.entryArm.add(ea);
    this.entryArm.position.set(LANES.spine.x + 5.0, 1.0, LANES.gateZ + 0.3);
    this.exitArm.add(arm(4.6));
    this.exitArm.position.set(LANES.spine.x - 5.0, 1.0, LANES.gateZ - 0.3);
    this.scene.add(this.entryArm, this.exitArm);
  }

  // -------------------------------------------------------------------------
  // Input
  // -------------------------------------------------------------------------

  private bindInput(canvas: HTMLCanvasElement): void {
    // Touch pointers go through the gesture recognizer; mouse and pen use the paths below.
    const isTouch = (e: PointerEvent) => e.pointerType === 'touch';
    const recentTouch = () => performance.now() - this.lastTouchAt < 900;
    // When the event happened (not when a busy frame let us handle it), so taps time correctly.
    const when = (e: PointerEvent) => {
      const now = performance.now();
      return e.timeStamp > now - 5000 && e.timeStamp <= now + 50 ? e.timeStamp : now;
    };
    canvas.addEventListener('pointerdown', (e) => {
      audio.unlock();
      canvas.focus({ preventScroll: true });
      if (isTouch(e)) {
        this.lastTouchAt = performance.now();
        useUiStore.getState().openContextMenu(null);
        this.onGestures(this.touch.down(e.pointerId, e.offsetX, e.offsetY, when(e), performance.now()));
        return;
      }
      if (e.button === 2) return;
      canvas.setPointerCapture(e.pointerId);
      this.down = { x: e.offsetX, y: e.offsetY, button: e.button, px: e.offsetX, py: e.offsetY, t: performance.now(), dragging: false };
      useUiStore.getState().openContextMenu(null);
    });
    canvas.addEventListener('pointermove', (e) => {
      if (isTouch(e)) {
        this.lastTouchAt = performance.now();
        this.onGestures(this.touch.move(e.pointerId, e.offsetX, e.offsetY, when(e)));
        return;
      }
      this.pointer.x = e.offsetX;
      this.pointer.y = e.offsetY;
      this.pointer.inside = true;
      this.pointer.moved = true;
      const d = this.down;
      if (!d) return;
      const dist = Math.hypot(e.offsetX - d.x, e.offsetY - d.y);
      if (!d.dragging && dist > 5) {
        d.dragging = true;
        if (d.button === 0) {
          this.rig.beginDrag();
          useUiStore.getState().setFollowing(false);
        }
      }
      if (d.dragging) {
        const now = performance.now();
        const dt = Math.max(0.001, (now - d.t) / 1000);
        if (d.button === 0) this.rig.dragPan(d.px, d.py, e.offsetX, e.offsetY, dt);
        else if (d.button === 1) this.rig.rotateFree((e.offsetX - d.px) * 0.006);
        d.px = e.offsetX;
        d.py = e.offsetY;
        d.t = now;
      }
    });
    const end = (e: PointerEvent) => {
      if (isTouch(e)) {
        this.lastTouchAt = performance.now();
        this.onGestures(this.touch.up(e.pointerId, e.offsetX, e.offsetY, when(e)));
        return;
      }
      const d = this.down;
      this.down = null;
      if (!d) return;
      if (canvas.hasPointerCapture(e.pointerId)) canvas.releasePointerCapture(e.pointerId);
      if (d.dragging) {
        this.rig.endDrag();
        if (d.button === 1) this.rig.snapYaw();
        return;
      }
      if (d.button === 0) {
        const pick = this.pickAt(e.offsetX, e.offsetY);
        useUiStore.getState().select(pick.entity);
        if (pick.entity) audio.play('click');
      }
    };
    canvas.addEventListener('pointerup', end);
    canvas.addEventListener('pointercancel', (e) => {
      if (isTouch(e)) {
        this.onGestures(this.touch.cancel(e.pointerId));
        return;
      }
      this.down = null;
      this.rig.endDrag();
    });
    canvas.addEventListener('pointerleave', (e) => {
      if (isTouch(e)) return;
      this.pointer.inside = false;
      useUiStore.getState().setHover(null);
    });
    canvas.addEventListener('dblclick', (e) => {
      if (recentTouch()) return; // double taps are handled by the recognizer
      const pick = this.pickAt(e.offsetX, e.offsetY);
      if (pick.entity) this.focusEntity(pick.entity, false, 1.9);
    });
    canvas.addEventListener(
      'wheel',
      (e) => {
        e.preventDefault();
        const delta = e.deltaMode === 1 ? e.deltaY * 32 : e.deltaY;
        this.rig.zoomAt(Math.exp(-delta * 0.0013), e.offsetX, e.offsetY);
      },
      { passive: false },
    );
    canvas.addEventListener('contextmenu', (e) => {
      e.preventDefault();
      if (recentTouch()) return; // a long press opens the orders menu through the recognizer
      audio.unlock();
      const pick = this.pickAt(e.offsetX, e.offsetY);
      this.onContext?.(pick, { x: e.clientX, y: e.clientY });
    });
  }

  /** Act on recognised touch gestures. Positions are canvas-relative pixels. */
  private onGestures(events: GestureEvent[]): void {
    for (const g of events) {
      switch (g.type) {
        case 'tap': {
          useUiStore.getState().openContextMenu(null);
          const pick = this.pickAt(g.x, g.y);
          useUiStore.getState().select(pick.entity);
          if (pick.entity) audio.play('click');
          break;
        }
        case 'doubleTap': {
          const pick = this.pickAt(g.x, g.y);
          if (pick.entity) {
            useUiStore.getState().select(pick.entity);
            this.focusEntity(pick.entity, false, 1.9);
          }
          break;
        }
        case 'longPressProgress':
          this.showPressRing(g.x, g.y, g.progress);
          break;
        case 'longPressCancel':
          this.pressRing.hidden = true;
          break;
        case 'longPress': {
          this.pressRing.hidden = true;
          try {
            navigator.vibrate?.(10);
          } catch {
            /* vibration is optional */
          }
          const pick = this.pickAt(g.x, g.y);
          const rect = this.renderer.domElement.getBoundingClientRect();
          this.onContext?.(pick, { x: rect.left + g.x, y: rect.top + g.y });
          break;
        }
        case 'panStart':
          this.rig.beginDrag();
          useUiStore.getState().setFollowing(false);
          break;
        case 'pan':
          this.rig.dragPan(g.px, g.py, g.x, g.y, g.dt);
          break;
        case 'panEnd':
          this.rig.endDrag();
          break;
        case 'pinch':
          this.rig.zoomAtNow(g.scale, g.x, g.y);
          break;
        case 'rotate':
          this.rig.rotateAt(g.dAngle, g.x, g.y);
          break;
        case 'gestureEnd':
          // no fling after a pinch or twist: two-finger midpoints are too jittery to coast on
          this.rig.stopInertia();
          if (g.rotated) this.rig.snapYaw();
          break;
      }
    }
  }

  private showPressRing(x: number, y: number, progress: number): void {
    const el = this.pressRing;
    el.hidden = false;
    el.style.transform = `translate(${x}px, ${y}px)`;
    el.style.setProperty('--p', String(Math.min(1, Math.max(0, progress))));
  }

  private interiorVisible(): boolean {
    return this.warehouse.cutAmount > 0.5;
  }

  pickAt(sx: number, sy: number): PickResult {
    const ndc = new THREE.Vector2((sx / this.rig.width) * 2 - 1, -(sy / this.rig.height) * 2 + 1);
    this.raycaster.setFromCamera(ndc, this.rig.camera);
    this.raycaster.layers.set(PICK_LAYER);
    const objects: THREE.Object3D[] = [...this.vehicles.pickables, this.pallets.pick, this.people.pick, this.picks.group];
    const hits = this.raycaster.intersectObjects(objects, true);
    const inside = this.interiorVisible();
    let best: { entity: EntityRef | null; surface: PickResult['surface']; pri: number; dist: number; point: THREE.Vector3 } | null = null;
    for (const h of hits) {
      let kind: string | null = null;
      let id: string | null = null;
      let interior = false;
      if (h.object === this.people.pick && h.instanceId !== undefined) {
        kind = 'staff';
        id = this.people.ids[h.instanceId] ?? null;
        interior = !!this.people.indoor[h.instanceId];
      } else if (h.object === this.pallets.pick && h.instanceId !== undefined) {
        kind = 'pallet';
        id = this.pallets.ids[h.instanceId] ?? null;
      } else if (h.object === this.picks.slotMesh && h.instanceId !== undefined) {
        kind = 'slot';
        id = this.picks.slotIds[h.instanceId] ?? null;
        interior = true;
      } else {
        const ent = h.object.userData.entity as { kind: string; id: string } | undefined;
        if (!ent) continue;
        kind = ent.kind;
        id = ent.id;
        interior = !!h.object.userData.interior || kind === 'forklift';
      }
      if (!kind || !id) continue;
      if (interior && !inside) continue;
      if (kind === 'slot' && !inside) continue;
      const pri = PRIORITY[kind] ?? 20;
      if (!best || pri < best.pri || (pri === best.pri && h.distance < best.dist)) {
        const surface = kind === 'ground' ? 'ground' : kind === 'floor' ? 'floor' : null;
        best = {
          entity: surface ? null : ({ kind, id } as EntityRef),
          surface,
          pri,
          dist: h.distance,
          point: h.point.clone(),
        };
      }
    }
    if (!best) return { entity: null, surface: null, point: null };
    return { entity: best.entity, surface: best.surface, point: best.point };
  }

  // -------------------------------------------------------------------------
  // Camera API
  // -------------------------------------------------------------------------

  focusEntity(ref: EntityRef, follow = false, zoom?: number): void {
    const s = useGameStore.getState().sim.state;
    const L = getLayout(s);
    const p = entityWorldPos(s, L, ref);
    if (!p) return;
    this.rig.focus(p.x, p.z, Math.max(this.rig.desiredZoom, zoom ?? 1.6));
    if (follow && (ref.kind === 'truck' || ref.kind === 'forklift')) {
      this.rig.follow = () => {
        const st = useGameStore.getState().sim.state;
        const q = entityWorldPos(st, getLayout(st), ref);
        return q ? new THREE.Vector3(q.x, 0, q.z) : null;
      };
    } else this.rig.follow = null;
  }

  // -------------------------------------------------------------------------
  // Frame
  // -------------------------------------------------------------------------

  /** Debug handle for automated tests (dev builds only). */
  exposeDebug(): void {
    (window as unknown as { __wf?: unknown }).__wf = {
      renderer: this,
      game: useGameStore,
      ui: useUiStore,
      audio,
      layout: () => getLayout(useGameStore.getState().sim.state),
    };
  }

  private frame = (now: number) => {
    if (this.disposed) return;
    this.raf = requestAnimationFrame(this.frame);
    const rawDt = Math.min(0.25, Math.max(0, (now - this.last) / 1000));
    const dt = Math.min(0.1, rawDt);
    this.last = now;
    this.time += dt;
    const store = useGameStore.getState();
    const ui = useUiStore.getState();
    const sim = store.sim;
    if (store.session !== this.session) {
      this.session = store.session;
      this.vehicles.clear();
      this.people.clear();
      this.labels.clear();
      if (this.ready) this.setScenery(sim.state.siteId);
    }
    if (this.touch.active) this.onGestures(this.touch.tick(performance.now()));
    let ticks = 0;
    if (store.started) ticks = store.network.advance(rawDt);
    else this.rig.desiredYaw += dt * 0.035;
    const s = sim.state;
    const L = getLayout(s);
    this.processEffects(store.network.drainEffects());

    // camera requests & settings
    const req = ui.camera;
    if (req && req.seq !== this.camSeq) {
      this.camSeq = req.seq;
      if (req.kind === 'focus') this.focusEntity(req.entity, !!req.follow, 1.7);
      else if (req.kind === 'reset') this.rig.reset();
      else if (req.kind === 'zoom') this.rig.zoomBy(req.factor);
      else if (req.kind === 'rotate') this.rig.rotateStep(req.dir);
      else if (req.kind === 'overview') this.rig.focus(-8, -2, 0.62);
      else if (req.kind === 'point') {
        this.rig.follow = null;
        this.rig.focus(req.x, req.z, req.zoom);
      }
    }
    // follow mode lasts only while the UI says so (drag, Esc or a new selection end it)
    if (!ui.following && this.rig.follow) this.rig.follow = null;
    const ins = ui.insets;
    const ri = this.rig.insets;
    if (ri.left !== ins.left || ri.right !== ins.right || ri.top !== ins.top || ri.bottom !== ins.bottom) this.rig.setInsets({ ...ins });
    this.rig.update(dt);
    audio.listener = { x: this.rig.target.x, z: this.rig.target.z, zoom: this.rig.zoom };
    if (now - this.lastSoundscape > 200) {
      // loops follow the view a few times a second; only the site on screen is heard
      this.lastSoundscape = now;
      audio.setEnabled(ui.settings.sound);
      audio.setVolume(ui.settings.volume);
      audio.setAmbience(ui.settings.ambience);
      const paused = !store.started || store.speed === 0 || s.gameOver;
      audio.setLoopLevels(loopLevels(s, audio.listener, paused));
    }

    // cutaway
    const mode = ui.settings.cutaway;
    if (mode === 'auto') {
      if (!this.cutAuto && this.rig.zoom > 1.2) this.cutAuto = true;
      else if (this.cutAuto && this.rig.zoom < 1.08) this.cutAuto = false;
    }
    const wantInterior = isInterior(s, L, ui.selection) || (s.tutorial.active && s.tutorial.step === 3);
    const cut = mode === 'on' ? 1 : mode === 'off' ? 0 : this.cutAuto || wantInterior ? 1 : 0;
    this.warehouse.setSorter((s.upgrades.automatedSorting ?? 0) > 0, L, s.siteId);
    this.warehouse.sync(L, s.siteId);
    this.picks.sync(L);
    this.warehouse.update(dt, s, this.rig.camDir, cut);

    // dynamic layers
    this.vehicles.update(s, sim.alpha, this.time);
    this.people.update(s, sim.alpha);
    this.pallets.update(s, L, sim.alpha, this.interiorVisible());
    this.entryArm.rotation.z = -s.gate.entryOpen * Math.PI * 0.46;
    this.exitArm.rotation.z = s.gate.exitOpen * Math.PI * 0.46;

    // hover picking (once per frame at most)
    if (this.pointer.moved && this.pointer.inside && !this.down?.dragging) {
      this.pointer.moved = false;
      const pick = this.pickAt(this.pointer.x, this.pointer.y);
      ui.setHover(pick.entity);
      this.renderer.domElement.style.cursor = pick.entity ? 'pointer' : 'default';
    }

    this.updateMarkers(s, L);
    this.updateLabels(s, L);
    this.labels.updateFloats(dt, this.rig);

    // shadow camera follows the view
    const half = Math.min(110, 62 / this.rig.zoom + 18);
    const sc = this.sun.shadow.camera;
    if (sc.right !== half) {
      sc.left = -half;
      sc.right = half;
      sc.top = half;
      sc.bottom = -half;
      sc.updateProjectionMatrix();
    }
    const texel = (half * 2) / 2048;
    const tx = Math.round(this.rig.target.x / texel) * texel;
    const tz = Math.round(this.rig.target.z / texel) * texel;
    this.sun.target.position.set(tx, 0, tz);
    this.sun.position.set(tx - 70, 125, tz + 55);

    if (this.ready) this.renderer.render(this.scene, this.rig.camera);
    if (ticks > 0 && now - this.lastBump > 120) {
      this.lastBump = now;
      store.bump();
    }
  };

  private processEffects(fx: SimEffect[]): void {
    if (!fx.length) return;
    const ui = useUiStore.getState();
    const settings = ui.settings;
    audio.setEnabled(settings.sound);
    audio.setVolume(settings.volume);
    for (const e of fx) {
      if (e.type === 'toast') ui.pushToast({ severity: e.severity, title: e.title, body: e.body, entity: e.entity ?? null, siteId: e.siteId ?? null });
      else if (e.type === 'float') this.labels.addFloat(e.x, e.y, e.z, e.text, e.tone);
      else if (e.type === 'sound') audio.play(e.id, e.x !== undefined ? { x: e.x, z: e.z } : undefined);
    }
  }

  // -------------------------------------------------------------------------
  // Markers & labels
  // -------------------------------------------------------------------------

  private footprint(s: GameState, L: SiteLayout, ref: EntityRef | null): Footprint | null {
    if (!ref) return null;
    const alpha = useGameStore.getState().sim.alpha;
    switch (ref.kind) {
      case 'truck': {
        const t = s.trucks[ref.id];
        if (!t?.spawned || t.pts.length < 2) return null;
        const spec = specOf(t);
        const ip = (i: number) => {
          const a = t.prevPts[i] ?? t.pts[i]!;
          const b = t.pts[i]!;
          return { x: a.x + (b.x - a.x) * alpha, z: a.z + (b.z - a.z) * alpha };
        };
        const n = t.pts.length;
        const f = ip(0);
        const f2 = ip(1);
        const r = ip(n - 1);
        const r2 = ip(n - 2);
        const fd = Math.atan2(f.z - f2.z, f.x - f2.x);
        const rd = Math.atan2(r.z - r2.z, r.x - r2.x);
        const front = { x: f.x + Math.cos(fd) * spec.frontOverhang, z: f.z + Math.sin(fd) * spec.frontOverhang };
        const rear = { x: r.x + Math.cos(rd) * spec.rearOverhang, z: r.z + Math.sin(rd) * spec.rearOverhang };
        return {
          x: (front.x + rear.x) / 2,
          z: (front.z + rear.z) / 2,
          y: 0,
          length: Math.hypot(front.x - rear.x, front.z - rear.z),
          width: spec.width,
          heading: Math.atan2(front.z - rear.z, front.x - rear.x),
        };
      }
      case 'staff': {
        const m = s.staff?.[ref.id];
        if (!m || m.status === 'offsite') return null;
        const f = m.post?.kind === 'forklift' && s.forklifts[m.post.id]?.driverId === m.id ? s.forklifts[m.post.id] : undefined;
        if (f) return this.footprint(s, L, { kind: 'forklift', id: f.id });
        const x = m.prevX + (m.x - m.prevX) * alpha;
        const z = m.prevZ + (m.z - m.prevZ) * alpha;
        return { x, z, y: m.indoor ? FLOOR_Y : 0, length: 0.9, width: 0.9, heading: m.heading };
      }
      case 'tractor': {
        const y = s.yard?.tractor;
        if (!y) return null;
        const ip = (i: number) => {
          const a = y.prevPts[i] ?? y.pts[i]!;
          const b = y.pts[i]!;
          return { x: a.x + (b.x - a.x) * alpha, z: a.z + (b.z - a.z) * alpha };
        };
        const body = tractorBody({ ...y, pts: [ip(0), ip(1)] });
        const [front, rear] = [body[0]!, body[1]!];
        return {
          x: (front.x + rear.x) / 2,
          z: (front.z + rear.z) / 2,
          y: 0,
          length: Math.hypot(front.x - rear.x, front.z - rear.z),
          width: TRACTOR.width,
          heading: Math.atan2(front.z - rear.z, front.x - rear.x),
        };
      }
      case 'forklift': {
        const f = s.forklifts[ref.id];
        if (!f) return null;
        const x = f.prevX + (f.x - f.prevX) * alpha;
        const z = f.prevZ + (f.z - f.prevZ) * alpha;
        return { x: x + Math.cos(f.heading) * 0.35, z: z + Math.sin(f.heading) * 0.35, y: FLOOR_Y, length: 3.3, width: 1.5, heading: f.heading };
      }
      case 'pallet': {
        const p = s.pallets[ref.id];
        if (!p) return null;
        const wp = palletWorldPos(s, L, p, alpha);
        if (!wp.visible) {
          const t = p.loc.kind === 'truck' ? s.trucks[p.loc.truckId] : undefined;
          return t ? this.footprint(s, L, { kind: 'truck', id: t.id }) : null;
        }
        return { x: wp.x, z: wp.z, y: wp.y, length: 1.3, width: 1.3, heading: wp.heading };
      }
      case 'dock':
        return { x: dockX(ref.id), z: BUILDING.z1 + 7.6, y: 0, length: 4.6, width: 15.6, heading: 0 };
      case 'slot': {
        const d = L.slots[ref.id];
        return d ? { x: d.x, z: d.z, y: d.y, length: 1.4, width: 1.5, heading: 0 } : null;
      }
      case 'stall': {
        const p = entityWorldPos(s, L, ref);
        return p ? { x: p.x, z: p.z, y: 0, length: 3.7, width: 15.6, heading: 0 } : null;
      }
      case 'charger': {
        const c = L.chargers.find((k) => k.id === ref.id);
        return c ? { x: c.x + 0.4, z: c.z, y: FLOOR_Y, length: 3, width: 2, heading: 0 } : null;
      }
      case 'warehouse':
        return { x: (BUILDING.x0 + BUILDING.x1) / 2, z: (BUILDING.z0 + BUILDING.z1) / 2, y: 0, length: BUILDING.x1 - BUILDING.x0, width: BUILDING.z1 - BUILDING.z0, heading: 0 };
      case 'gate':
        return { x: LANES.spine.x, z: LANES.gateZ, y: 0, length: 11, width: 7, heading: 0 };
      case 'shipment': {
        const sh = s.shipments[ref.id];
        return sh?.truckId ? this.footprint(s, L, { kind: 'truck', id: sh.truckId }) : null;
      }
      default:
        return null;
    }
  }

  private updateMarkers(s: GameState, L: SiteLayout): void {
    const ui = useUiStore.getState();
    const sel = ui.selection;
    const pulse = Math.sin(this.time * 4.2) * 0.12;
    this.markers.selection.set(this.footprint(s, L, sel), 0.55 + pulse, 0.22);
    const hov = ui.hover && (!sel || sel.kind !== ui.hover.kind || sel.id !== ui.hover.id) ? ui.hover : null;
    this.markers.hover.set(this.footprint(s, L, hov), 0.4, 0.14);
    // command preview: selected truck hovering a dock / selected forklift hovering a slot
    let preview: Footprint | null = null;
    if (sel?.kind === 'truck' && ui.hover?.kind === 'dock') preview = this.footprint(s, L, ui.hover);
    if (sel?.kind === 'forklift' && (ui.hover?.kind === 'slot' || ui.hover?.kind === 'dock' || ui.hover?.kind === 'pallet' || ui.hover?.kind === 'charger'))
      preview = this.footprint(s, L, ui.hover);
    this.markers.preview.set(preview, 0.35, 0.16);
    if (preview) this.markers.hover.set(null, 0, 0);

    // route previews
    let routePts: { x: number; z: number }[] | null = null;
    let dotPts: { x: number; z: number }[] | null = null;
    let routeKey = '';
    let dotKey = '';
    let target: { x: number; y: number; z: number } | null = null;
    let dotY = 0.08;
    if (sel?.kind === 'truck') {
      const t = s.trucks[sel.id];
      if (t?.spawned) {
        const m = t.motion;
        if (m) {
          const smp = sampleAt(m.path, m.cum, m.s);
          const rest = [smp.p, ...m.path.slice(smp.i + 1)];
          if (m.reverse) {
            dotPts = rest;
            dotKey = `${t.id}:${smp.i}:${Math.round(m.s)}`;
          } else {
            routePts = rest;
            routeKey = `${t.id}:${m.cum.length}:${smp.i}:${Math.round(m.s * 2)}`;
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
            dotPts = reverseIntoDock(spec, rear, { x: -dx / l, z: -dz / l }, dockX(t.assignedDock));
            dotKey = `${t.id}:rev:${t.assignedDock}`;
          }
        }
        if (t.assignedDock && (t.status === 'movingToDock' || t.status === 'docking' || t.status === 'queued' || t.status === 'waitingAtGate')) {
          target = { x: dockX(t.assignedDock), y: 0, z: dockLeadZ(specOf(t)) + 3 };
        }
      }
    } else if (sel?.kind === 'forklift') {
      const f = s.forklifts[sel.id];
      if (f) {
        const pts: { x: number; z: number }[] = [{ x: f.x, z: f.z }];
        for (let i = f.stepIndex; i < f.steps.length; i++) {
          const st = f.steps[i]!;
          if (st.op === 'drive') {
            const start = i === f.stepIndex ? Math.max(1, Math.floor(f.stepProgress)) : 0;
            for (let k = start; k < st.path.length; k++) pts.push(st.path[k]!);
          }
        }
        if (pts.length > 1) {
          dotPts = pts;
          dotKey = `${f.id}:${f.stepIndex}:${f.steps.length}:${Math.round(f.x * 2)}:${Math.round(f.z * 2)}`;
          dotY = FLOOR_Y + 0.06;
        }
        const task = f.taskId ? s.tasks[f.taskId] : undefined;
        if (task?.destSlot) {
          const d = L.slots[task.destSlot];
          if (d) target = { x: d.x, y: d.y, z: d.z };
        } else if (task?.to.kind === 'truck' && task.dockId) target = { x: dockX(task.dockId), y: FLOOR_Y, z: BUILDING.z1 - 1 };
      }
    }
    this.markers.route.set(routePts, 0.9, 0.07, routeKey);
    this.markers.routeDots.set(dotPts, 0.95, dotY, dotKey);
    this.markers.setTarget(target, this.time);

    // alert pins
    const pins: PinSpec[] = [];
    const interior = this.interiorVisible();
    for (const t of Object.values(s.trucks)) {
      if (!t.spawned) continue;
      const waitLong =
        (t.status === 'waiting' && s.time - t.statusSince > 8) ||
        (t.status === 'waitingAtGate' && t.checkedIn && s.time - t.statusSince > 20) ||
        (t.status === 'queued' && isSet(t.waitStartAt) && s.time - t.waitStartAt > 90 && !t.motion);
      const tutorialPin = s.tutorial.active && s.tutorial.step === 1 && t.tutorial;
      if (waitLong || tutorialPin) {
        const fp = this.footprint(s, L, { kind: 'truck', id: t.id });
        if (fp) pins.push({ x: fp.x, y: 4.6, z: fp.z, color: tutorialPin ? 'blue' : 'amber' });
      }
    }
    for (const d of Object.values(s.docks)) {
      if (d.status === 'offline') pins.push({ x: dockX(d.id), y: 7.2, z: BUILDING.z1 + 1, color: 'red' });
    }
    if (s.tutorial.active && s.tutorial.step === 2) {
      const d2 = s.docks.D2;
      if (d2 && !d2.truckId) pins.push({ x: dockX('D2'), y: 0.4, z: BUILDING.z1 + 6, color: 'blue' });
    }
    for (const f of Object.values(s.forklifts)) {
      if (f.status === 'broken') pins.push({ x: f.x, y: FLOOR_Y + 3, z: f.z, color: 'red' });
      else if (interior && f.status === 'blocked' && f.blockedFor > 6) pins.push({ x: f.x, y: FLOOR_Y + 3, z: f.z, color: 'amber' });
    }
    if (interior) {
      for (const p of Object.values(s.pallets)) {
        if (!p.damaged) continue;
        const wp = palletWorldPos(s, L, p);
        if (wp.visible) pins.push({ x: wp.x, y: wp.y + 1.5, z: wp.z, color: 'red' });
      }
    }
    this.markers.setPins(pins, this.time);
  }

  private truckLabel(s: GameState, t: Truck, tone: LabelTone, compact: boolean): LabelSpec | null {
    const anchor = this.vehicles.anchorOf('truck', t.id);
    if (!anchor) return null;
    const status = TRUCK_STATUS_LABEL[t.status];
    const docked = t.status === 'loading' || t.status === 'unloading' || t.status === 'waiting';
    return {
      key: `truck:${t.id}`,
      title: t.id,
      sub: docked ? `${status} ${truckCargoText(s, t)}` : status,
      tone,
      pos: anchor,
      progress: docked ? truckProgress({ s }, t) : null,
      compact,
    };
  }

  private updateLabels(s: GameState, L: SiteLayout): void {
    const ui = useUiStore.getState();
    const mode = ui.settings.labels;
    const specs: LabelSpec[] = [];
    const seen = new Set<string>();
    const sel = ui.selection;
    const push = (spec: LabelSpec | null) => {
      if (!spec || seen.has(spec.key)) return;
      seen.add(spec.key);
      specs.push(spec);
    };
    const labelFor = (ref: EntityRef, tone: LabelTone, compact = false): LabelSpec | null => {
      switch (ref.kind) {
        case 'truck': {
          const t = s.trucks[ref.id];
          return t?.spawned ? this.truckLabel(s, t, tone, compact) : null;
        }
        case 'staff': {
          const m = s.staff?.[ref.id];
          if (!m || m.status === 'offsite') return null;
          const onForklift = m.post?.kind === 'forklift' && s.forklifts[m.post.id]?.driverId === m.id;
          const anchor = onForklift ? this.vehicles.anchorOf('forklift', (m.post as { id: string }).id) : this.people.anchorOf(s, m.id);
          if (!anchor) return null;
          if (m.indoor && !this.interiorVisible() && !onForklift) return null;
          return { key: `st:${m.id}`, title: m.name, sub: staffActivity(s, m), tone, pos: anchor, compact };
        }
        case 'tractor': {
          const y = s.yard?.tractor;
          const anchor = this.vehicles.anchorOf('tractor', ref.id);
          if (!y || !anchor) return null;
          const sub = y.status === 'assisting' && y.dockId ? `Guiding in at Dock ${y.dockId.slice(1)}` : TRACTOR_STATUS_LABEL[y.status];
          return { key: 'yt', title: y.id, sub, tone, pos: anchor, compact };
        }
        case 'forklift': {
          const f = s.forklifts[ref.id];
          const anchor = this.vehicles.anchorOf('forklift', ref.id);
          if (!f || !anchor) return null;
          return { key: `fl:${f.id}`, title: f.id, sub: `${FORKLIFT_STATUS_LABEL[f.status]} · ${Math.round(f.battery)}%`, tone, pos: anchor, compact };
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
          return { key: `dock:${d.id}`, title: `Dock ${d.number}`, sub: DOCK_STATUS_LABEL[d.status], tone, pos: new THREE.Vector3(dockX(d.id), 6.6, BUILDING.z1 + 1.2), compact };
        }
        case 'slot': {
          const def = L.slots[ref.id];
          if (!def) return null;
          const occ = s.slots[ref.id]?.palletId;
          return { key: `slot:${ref.id}`, title: def.label, sub: occ ? product(s.pallets[occ]!.sku).name : 'Empty', tone, pos: new THREE.Vector3(def.x, def.y + 1.8, def.z), compact };
        }
        case 'stall': {
          const p = entityWorldPos(s, L, ref);
          const occ = s.stalls[Number(ref.id)];
          return p ? { key: `stall:${ref.id}`, title: `Staging bay ${Number(ref.id) + 1}`, sub: occ ?? 'Free', tone, pos: new THREE.Vector3(p.x, 1.2, p.z), compact } : null;
        }
        case 'charger': {
          const c = L.chargers.find((k) => k.id === ref.id);
          const st = s.chargers[ref.id];
          return c ? { key: `ch:${ref.id}`, title: `Charger ${ref.id}`, sub: st?.forkliftId ? `${st.forkliftId} charging` : 'Free', tone, pos: new THREE.Vector3(c.x + 1.4, FLOOR_Y + 2.2, c.z), compact } : null;
        }
        case 'warehouse':
          return { key: 'wh', title: s.siteName, sub: `Warehouse ${siteDef(s.siteId).code}`, tone, pos: new THREE.Vector3(-16, BUILDING.height + 2.5, -30), compact };
        case 'gate':
          return { key: 'gate', title: 'Site gate', sub: s.gate.entryTruck ? `${s.gate.entryTruck} at barrier` : 'Clear', tone, pos: new THREE.Vector3(LANES.spine.x, 4, LANES.gateZ), compact };
        default:
          return null;
      }
    };
    if (sel) push(labelFor(sel, 'select'));
    if (ui.hover) push(labelFor(ui.hover, 'hover'));
    if (mode !== 'off') {
      for (const t of Object.values(s.trucks)) {
        if (!t.spawned) continue;
        const docked = t.status === 'loading' || t.status === 'unloading' || t.status === 'waiting';
        const alert = t.status === 'waitingAtGate' || t.status === 'waiting';
        if (mode === 'all' || docked || alert || t.status === 'docking') push(this.truckLabel(s, t, toneOf(TRUCK_STATUS_TONE[t.status]), true));
      }
      const yt = s.yard?.tractor;
      if (yt && (mode === 'all' || yt.status === 'assisting')) push(labelFor({ kind: 'tractor', id: yt.id }, toneOf(TRACTOR_STATUS_TONE[yt.status]), true));
      for (const f of Object.values(s.forklifts)) {
        const show = mode === 'all' || f.status === 'broken' || (f.status === 'blocked' && f.blockedFor > 6);
        if (show && this.interiorVisible()) push(labelFor({ kind: 'forklift', id: f.id }, toneOf(FORKLIFT_STATUS_TONE[f.status]), true));
      }
    }
    this.labels.update(specs, this.rig);
  }
}
