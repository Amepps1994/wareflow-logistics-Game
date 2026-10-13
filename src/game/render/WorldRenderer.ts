/**
 * WorldRenderer — the imperative Three.js view of the simulation.
 *
 * Owns the renderer (WebGPU or WebGL, picked by backend.ts before anything
 * else is made), scene, lights, camera rig and all render layers and
 * drives the simulation from requestAnimationFrame (the sim itself runs on its
 * own fixed tick). Pointer input (worldInput), picking (picking), markers
 * (worldMarkers) and labels (worldLabels) live in their own modules; this
 * class wires them together once per frame.
 */
import * as THREE from 'three';
import { RoomEnvironment } from 'three/examples/jsm/environments/RoomEnvironment.js';
import type { EntityRef, SimEffect } from '../../types/game';
import { useGameStore } from '../../stores/gameStore';
import { useUiStore } from '../../stores/uiStore';
import { getLayout, LANES } from '../layout/siteLayout';
import { audio } from '../audio/audioService';
import { loopLevels } from '../audio/soundscape';
import { CameraRig } from './CameraRig';
import { buildStaticWorld } from './layers/staticWorld';
import { WarehouseLayer } from './layers/warehouse';
import { VehicleLayer } from './layers/vehicles';
import { PalletLayer } from './layers/pallets';
import { StaticPicks } from './layers/picks';
import { MarkerLayer } from './layers/markers';
import { LabelLayer } from './labels';
import { PeopleLayer } from './layers/people';
import { P } from './palette';
import { GeoBuilder, materialsOf, mesh, meshesIn, setGroundDetail } from './geo';
import { waitForFonts } from './textures';
import { isInterior, entityWorldPos } from '../ui-model/describe';
import { WorldPicker, type ContextHandler, type PickResult } from './picking';
import { WorldInput } from './worldInput';
import { updateWorldMarkers } from './worldMarkers';
import { worldLabelSpecs, type LabelAnchors } from './worldLabels';
import { FrameLimiter, FrameMeter, GRAPHICS, apiChoiceLabel, pixelRatioFor } from './graphics';
import type { GraphicsQuality } from '../save/saveSystem';
import { daylightAt, FIXED_HOUR, type Daylight } from './daylight';
import { setNight } from './nightLights';
import { createBackend, type Backend } from './backend';
import { HeatMap } from './heatmap';
import { desktop } from '../desktop';
import { hourOf } from '../../utils/format';

export type { ContextHandler, PickResult } from './picking';

/** The renderer on screen (keyboard panning reaches the camera through it). */
export const getRenderer = (): WorldRenderer | null => WorldRenderer.current;

/** How strongly the sky's reflections show by day, and at night. */
const ENVIRONMENT = { day: 0.5, night: 0.12 };

export class WorldRenderer {
  /** The live renderer, if one is mounted. */
  static current: WorldRenderer | null = null;
  private readonly renderer: Backend['renderer'];
  /** No usable GPU: WebGL is drawn by the CPU, so the ground stays plain and surfaces keep the flat shading (see applyGraphics). */
  private readonly software: boolean;
  private scene = new THREE.Scene();
  /** The sky and surroundings as seen by shiny surfaces (PBR tier only). */
  private envMap: THREE.Texture | null = null;
  private envStrength = 0;
  readonly rig = new CameraRig();
  private sun: THREE.DirectionalLight;
  private hemi: THREE.HemisphereLight;
  private fog: THREE.Fog;
  private light: Daylight = daylightAt(FIXED_HOUR);
  /** Hour of the day to light the world for instead of the site clock (screenshots and checks in dev builds). */
  debugHour: number | null = null;
  private warehouse = new WarehouseLayer();
  private vehicles = new VehicleLayer();
  private people = new PeopleLayer();
  private pallets = new PalletLayer();
  private picks = new StaticPicks();
  private markers = new MarkerLayer();
  private heat = new HeatMap();
  private labels: LabelLayer;
  private input: WorldInput;
  private picker: WorldPicker;
  private anchors: LabelAnchors;
  private entryArm = new THREE.Group();
  private exitArm = new THREE.Group();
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
  private lastSoundscape = 0;
  private quality: GraphicsQuality | null = null;
  private dpr = 0;
  private limiter = new FrameLimiter();
  private meter = new FrameMeter();
  // drawing stops while the window is hidden: that gap is a pause, not a slow frame
  private readonly onVisibility = () => {
    if (!document.hidden) this.meter.reset();
  };
  onContext: ContextHandler | null = null;
  /** The GPU device was lost (a graphics driver reset): GameViewport builds the view again on a new one. */
  onLost: (() => void) | null = null;

  /**
   * Starts the renderer for Settings → Graphics API (WebGPU is asynchronous to start) and then builds the
   * world on it: the material tier and the interior light's form are set before the first material is made.
   */
  static async create(container: HTMLElement): Promise<WorldRenderer> {
    return new WorldRenderer(container, await createBackend(desktop?.renderer ?? useUiStore.getState().settings.renderer));
  }

  private constructor(
    private container: HTMLElement,
    readonly backend: Backend,
  ) {
    this.renderer = backend.renderer;
    this.software = backend.software;
    backend.onLost(() => {
      if (!this.disposed) this.onLost?.();
    });
    WorldRenderer.current = this;
    document.addEventListener('visibilitychange', this.onVisibility);
    const canvas = this.renderer.domElement;
    canvas.className = 'wf-canvas';
    // which API draws it, for the desktop self-check (desktop/main.mjs) and the benchmark
    canvas.dataset.api = backend.api;
    canvas.setAttribute('aria-label', 'Warehouse world view. Click vehicles, docks and pallets to inspect them; right-click to give orders.');
    canvas.tabIndex = 0;
    container.appendChild(canvas);
    this.labels = new LabelLayer(container);
    this.picker = new WorldPicker({ vehicles: this.vehicles, pallets: this.pallets, people: this.people, picks: this.picks });
    this.input = new WorldInput(canvas, container, {
      rig: this.rig,
      pickAt: (x, y) => this.pickAt(x, y),
      focusEntity: (ref, follow, zoom) => this.focusEntity(ref, follow, zoom),
      context: (pick, screen) => this.onContext?.(pick, screen),
    });
    this.anchors = {
      vehicle: (kind, id) => this.vehicles.anchorOf(kind, id),
      person: (s, id) => this.people.anchorOf(s, id),
    };

    backend.clearTo(this.scene, new THREE.Color(P.background));
    this.fog = new THREE.Fog(P.background, 300, 560);
    this.scene.fog = this.fog;
    // colours and strengths follow the hour of the day (applyDaylight)
    this.hemi = new THREE.HemisphereLight('#f6f9ff', '#c2cce2', 1.75);
    this.scene.add(this.hemi);
    this.sun = new THREE.DirectionalLight('#ffffff', 2.15);
    this.sun.shadow.bias = -0.0005;
    this.sun.shadow.normalBias = 0.03;
    const sc = this.sun.shadow.camera;
    sc.near = 1;
    sc.far = 420;
    this.scene.add(this.sun, this.sun.target);
    if (!this.software) {
      // physically based materials (the GPU tier): a soft, neutral interior as the environment, enough for the sky
      // to show in paint and sealed floors without mirroring anything in particular (made once, a few ms on the GPU)
      this.envMap = backend.environment(new RoomEnvironment(), 0.04);
    }

    this.scene.add(this.warehouse.group, this.vehicles.group, this.people.group, this.pallets.group, this.picks.group, this.markers.group, this.heat.group);
    this.buildGateArms();

    this.applyGraphics(useUiStore.getState().settings.graphics);
    this.resizeObs = new ResizeObserver(() => this.resize());
    this.resizeObs.observe(container);
    this.resize();
  }

  /** Frames per second drawn recently (Settings → Show FPS). */
  get fps(): number {
    return this.meter.fps;
  }

  /** Render resolution, shadows and ground texture for a quality setting; also follows the display's pixel ratio (another monitor, the interface size). */
  private applyGraphics(quality: GraphicsQuality): void {
    const dpr = window.devicePixelRatio || 1;
    if (quality === this.quality && dpr === this.dpr) return;
    this.quality = quality;
    this.dpr = dpr;
    const preset = GRAPHICS[quality];
    this.renderer.setPixelRatio(pixelRatioFor(quality, dpr));
    this.sun.castShadow = preset.shadows;
    setGroundDetail(preset.groundTexture && !this.software, preset.anisotropy);
    if (this.sun.shadow.mapSize.x !== preset.shadowMapSize) {
      this.sun.shadow.mapSize.set(preset.shadowMapSize, preset.shadowMapSize);
      this.sun.shadow.map?.dispose();
      this.sun.shadow.map = null;
    }
    this.sun.shadow.radius = preset.shadowRadius;
    this.envStrength = this.envMap ? preset.environment : 0;
    this.scene.environment = this.envStrength > 0 ? this.envMap : null;
    this.scene.environmentIntensity = this.envStrength * (ENVIRONMENT.day - (ENVIRONMENT.day - ENVIRONMENT.night) * this.light.night);
    // ambient occlusion, bloom and SMAA, and exhaust and dust, on DirectX 12 / Metal (nothing on the other paths)
    this.backend.setEffects(this.scene, this.rig.camera, preset.effects);
    this.backend.setParticles(this.scene, preset.particles);
  }

  async init(): Promise<void> {
    await waitForFonts(1400);
    if (this.disposed) return;
    this.setScenery(useGameStore.getState().sim.state.siteId);
    // build the shaders now rather than stall the first frames (WebGPU compiles each pipeline on first use)
    await this.renderer.compileAsync(this.scene, this.rig.camera).catch(() => undefined);
    if (this.disposed) return;
    this.ready = true;
    if (import.meta.env.DEV) this.exposeDebug();
    this.last = performance.now();
    this.raf = requestAnimationFrame(this.frame);
  }

  dispose(): void {
    this.disposed = true;
    cancelAnimationFrame(this.raf);
    this.resizeObs.disconnect();
    document.removeEventListener('visibilitychange', this.onVisibility);
    this.input.dispose();
    this.labels.dispose();
    this.heat.dispose();
    this.envMap?.dispose();
    void this.renderer.dispose(); // WebGPU's returns a promise
    this.renderer.domElement.remove();
    if (WorldRenderer.current === this) WorldRenderer.current = null;
  }

  /** Swap the surroundings when the site on screen changes. */
  private setScenery(siteId: string): void {
    if (siteId === this.sceneryFor && this.scenery) return;
    if (this.scenery) {
      this.scene.remove(this.scenery);
      for (const o of meshesIn(this.scenery)) {
        o.geometry.dispose();
        for (const m of materialsOf(o)) {
          if (m.userData.shared) continue; // used by other layers and the next site too
          (m as THREE.MeshBasicMaterial).map?.dispose();
          m.dispose();
        }
      }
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

  private interiorVisible(): boolean {
    return this.warehouse.cutAmount > 0.5;
  }

  /** What is under a canvas position (pixels). */
  pickAt(sx: number, sy: number): PickResult {
    return this.picker.pick(this.rig.camera, sx, sy, this.rig.width, this.rig.height, this.interiorVisible());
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
    const ui = useUiStore.getState();
    if (!this.limiter.allow(now, ui.settings.frameCap)) return;
    const rawDt = Math.min(0.25, Math.max(0, (now - this.last) / 1000));
    const dt = Math.min(0.1, rawDt);
    this.last = now;
    this.time += dt;
    const store = useGameStore.getState();
    const sim = store.sim;
    this.applyGraphics(ui.settings.graphics);
    if (store.session !== this.session) {
      this.session = store.session;
      this.vehicles.clear();
      this.people.clear();
      this.labels.clear();
      this.heat.clear();
      if (this.ready) this.setScenery(sim.state.siteId);
    }
    this.input.tick(performance.now());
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
    this.backend.emit(this.vehicles.emitters, dt);
    this.heat.update(s, dt, ui.settings.trafficMap);
    this.people.update(s, sim.alpha);
    this.pallets.update(s, L, sim.alpha, this.interiorVisible());
    this.entryArm.rotation.z = -s.gate.entryOpen * Math.PI * 0.46;
    this.exitArm.rotation.z = s.gate.exitOpen * Math.PI * 0.46;

    // hover picking (once per frame at most)
    const pointer = this.input.pointer;
    if (pointer.moved && pointer.inside && !this.input.dragging) {
      pointer.moved = false;
      const pick = this.pickAt(pointer.x, pointer.y);
      ui.setHover(pick.entity);
      this.renderer.domElement.style.cursor = pick.entity ? 'pointer' : 'default';
    }

    const interior = this.interiorVisible();
    updateWorldMarkers(this.markers, s, L, { selection: ui.selection, hover: ui.hover, interior, alpha: sim.alpha, time: this.time });
    this.labels.update(worldLabelSpecs(s, L, { mode: ui.settings.labels, selection: ui.selection, hover: ui.hover, interior, anchors: this.anchors }), this.rig);
    this.labels.updateFloats(dt, this.rig);

    this.applyDaylight(this.debugHour ?? (ui.settings.dayNight ? hourOf(s.time) : FIXED_HOUR));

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
    const texel = (half * 2) / this.sun.shadow.mapSize.x;
    const tx = Math.round(this.rig.target.x / texel) * texel;
    const tz = Math.round(this.rig.target.z / texel) * texel;
    this.sun.target.position.set(tx, 0, tz);
    const sd = this.light.sunDir;
    this.sun.position.set(tx + sd.x * 150, sd.y * 150, tz + sd.z * 150);

    if (this.ready) this.backend.render(this.scene, this.rig.camera);
    if (this.meter.frame(now, store.started && store.speed > 0 && !s.gameOver) && ui.settings.graphics !== 'low') {
      ui.pushToast({
        severity: 'info',
        title: 'The game is running slowly',
        body: `About ${Math.round(this.meter.fps)} frames a second. A lower Graphics setting (Settings, top right) should make it smoother${this.backend.api === 'webgpu' ? `, and on integrated graphics Graphics API: ${apiChoiceLabel('webgl')} from the next start` : ''}.`,
      });
    }
    if (ticks > 0 && now - this.lastBump > 120) {
      this.lastBump = now;
      store.bump();
    }
  };

  /** Sun or moon, sky, fog and the lights that come on after dark, for an hour of the day. */
  private applyDaylight(hour: number): void {
    const d = daylightAt(hour, this.light);
    this.sun.color.copy(d.sun);
    this.sun.intensity = d.sunIntensity;
    this.hemi.color.copy(d.sky);
    this.hemi.groundColor.copy(d.ground);
    this.hemi.intensity = d.hemiIntensity;
    this.backend.clearTo(this.scene, d.horizon);
    this.fog.color.copy(d.horizon);
    // reflections dim with the sky after dark
    this.scene.environmentIntensity = this.envStrength * (ENVIRONMENT.day - (ENVIRONMENT.day - ENVIRONMENT.night) * d.night);
    setNight(d.night);
  }

  private processEffects(fx: SimEffect[]): void {
    if (!fx.length) return;
    const ui = useUiStore.getState();
    const settings = ui.settings;
    audio.setEnabled(settings.sound);
    audio.setVolume(settings.volume);
    for (const e of fx) {
      if (e.type === 'toast') ui.pushToast({ severity: e.severity, title: e.title, body: e.body, entity: e.entity ?? null, link: e.link, siteId: e.siteId ?? null });
      else if (e.type === 'float') this.labels.addFloat(e.x, e.y, e.z, e.text, e.tone);
      else if (e.type === 'sound') audio.play(e.id, e.x !== undefined ? { x: e.x, z: e.z } : undefined);
    }
  }
}
