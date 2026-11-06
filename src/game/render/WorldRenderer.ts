/**
 * WorldRenderer — the imperative Three.js view of the simulation.
 *
 * Owns the WebGL renderer, scene, lights, camera rig and all render layers and
 * drives the simulation from requestAnimationFrame (the sim itself runs on its
 * own fixed tick). Pointer input (worldInput), picking (picking), markers
 * (worldMarkers) and labels (worldLabels) live in their own modules; this
 * class wires them together once per frame. With an upscaler chosen in
 * Settings (AMD FSR 1 or NVIDIA Image Scaling, render/upscale) the scene is
 * drawn at a lower resolution and brought up to the display by it.
 */
import * as THREE from 'three';
import { RoomEnvironment } from 'three/examples/jsm/environments/RoomEnvironment.js';
import type { EntityRef, GameState, SimEffect } from '../../types/game';
import { useGameStore } from '../../stores/gameStore';
import { useUiStore } from '../../stores/uiStore';
import { getLayout, LANES, ownedEdge } from '../layout/siteLayout';
import { isHub } from '../config/warehouse';
import { setIndoorBuilding } from './nightLights';
import { setWeatherBuilding } from './layers/weather';
import { audio } from '../audio/audioService';
import { soundscape } from '../audio/soundscape';
import { CameraRig } from './CameraRig';
import { OperationsMode, operationsFrame } from './operationsView';
import { buildStaticWorld } from './layers/staticWorld';
import { WarehouseLayer } from './layers/warehouse';
import { SiteLayer } from './layers/site';
import { ApronLayer } from './layers/apron';
import { VehicleLayer } from './layers/vehicles';
import { PalletLayer } from './layers/pallets';
import { StaticPicks } from './layers/picks';
import { MarkerLayer } from './layers/markers';
import { HeatmapLayer } from './layers/heatmap';
import { LabelLayer } from './labels';
import { PeopleLayer } from './layers/people';
import { ConveyorLayer } from './layers/conveyors';
import { HubLayer } from './layers/hub';
import { WeatherLayer } from './layers/weather';
import { currentWeather } from '../systems/weatherSystem';
import { conveyorDocks, conveyorNet } from '../layout/conveyors';
import { P } from './palette';
import { GeoBuilder, materialsOf, mesh, meshesIn, setDetailShadows, setGroundDetail, setGroundWeather } from './geo';
import { waitForFonts } from './textures';
import { isInterior, entityWorldPos } from '../ui-model/describe';
import { WorldPicker, type ContextHandler, type PickResult } from './picking';
import { WorldInput } from './worldInput';
import { updateWorldMarkers } from './worldMarkers';
import { worldLabelSpecs, type LabelAnchors } from './worldLabels';
import { FrameLimiter, FrameMeter, GRAPHICS, describeGpu, lowLatencyCanvas, outputPixelRatio, pixelRatioFor, upscaleLabel, upscaleSetup, type GpuInfo } from './graphics';
import { Upscaler, type UpscaleSetup } from './upscale/pipeline';
import type { UiSettings } from '../save/saveSystem';
import { CLEAR_FOG, daylightAt, FIXED_HOUR, weatherLight, type Daylight, type WeatherLight, type WeatherLook } from './daylight';
import type { WeatherKind } from '../../types/game';
import { setMaterialTier, setNight } from './nightLights';
import { frameProbe } from './frameProbe';
import { hourOf } from '../../utils/format';
import { TUTORIAL_STEP } from '../config/tutorial';

export type { ContextHandler, PickResult } from './picking';

/** The renderer on screen (keyboard panning reaches the camera through it). */
export const getRenderer = (): WorldRenderer | null => WorldRenderer.current;

/**
 * How often (ms) the HUD re-reads the running simulation. The memory check (scripts/desktop-session.mjs --hud-ms)
 * sets `window.__wfHudMs` to try other intervals; players always get this one.
 */
export const HUD_REFRESH_MS = 120;
const hudRefreshMs = (): number => (globalThis as { __wfHudMs?: number }).__wfHudMs ?? HUD_REFRESH_MS;

/**
 * Extra WebGL context attributes for the memory check (scripts/desktop-session.mjs --gl-attrs sets
 * `window.__wfGlAttrs`, e.g. {"desynchronized":true}); players never get any.
 */
const benchGlAttributes = (): WebGLContextAttributes | null => (globalThis as { __wfGlAttrs?: WebGLContextAttributes }).__wfGlAttrs ?? null;

/**
 * The canvas's multisampling is the world's anti-aliasing when it is drawn plainly, and
 * dead weight under an upscaler, whose scene target multisamples instead (it cost an
 * integrated GPU a sixth of the frame at 4K). Only a new context can change it, so the
 * choice is made from the settings up front and the renderer rebuilt when it changes.
 */
function makeRenderer(antialias: boolean, lowLatency: boolean): THREE.WebGLRenderer {
  const params = { antialias, powerPreference: 'high-performance', preserveDrawingBuffer: false } as const;
  const extra = benchGlAttributes();
  let r: THREE.WebGLRenderer;
  if (extra || lowLatency) {
    // a context made here with three's own attributes, low-latency if asked, and the memory check's extra ones over them
    const canvas = document.createElement('canvas');
    const context = canvas.getContext('webgl2', { alpha: false, depth: true, stencil: false, premultipliedAlpha: true, ...params, desynchronized: lowLatency, ...extra });
    r = context ? new THREE.WebGLRenderer({ ...params, canvas, context }) : new THREE.WebGLRenderer(params);
  } else r = new THREE.WebGLRenderer(params);
  r.outputColorSpace = THREE.SRGBColorSpace;
  r.toneMapping = THREE.NeutralToneMapping;
  r.toneMappingExposure = 1.0;
  r.shadowMap.enabled = true;
  r.shadowMap.type = THREE.PCFShadowMap;
  return r;
}

/** Whether the canvas multisamples: only with no upscaler chosen (a software renderer, found later, gets it back; see applyGraphics). */
const wantsCanvasAntialias = (settings: UiSettings): boolean => settings.upscaler === 'off';

const isAntialiased = (r: THREE.WebGLRenderer): boolean => r.getContext().getContextAttributes()?.antialias === true;

/** What draws the WebGL: a GPU's name, or a software rasteriser's. */
function rendererName(r: THREE.WebGLRenderer): string {
  const gl = r.getContext();
  const info = gl.getExtension('WEBGL_debug_renderer_info');
  return String(gl.getParameter(info ? info.UNMASKED_RENDERER_WEBGL : gl.RENDERER) ?? '');
}

/** Physically based materials on a GPU, the cheaper flat shading in software; decided before the first material is made. */
function chooseMaterialTier(software: boolean): boolean {
  setMaterialTier(software ? 'flat' : 'pbr');
  return !software;
}

/** How strongly the sky's reflections show by day, and at night. */
const ENVIRONMENT = { day: 0.5, night: 0.12 };

/** Frame rate while nothing moves (paused, over, or the title screen with the camera at rest): easy on laptops left paused. */
const IDLE_FPS = 30;
/** A resting pointer is picked again this often (ms), so a vehicle driving under it changes the hover. */
const HOVER_REPICK_MS = 150;

export class WorldRenderer {
  /** The live renderer, if one is mounted. */
  static current: WorldRenderer | null = null;
  private renderer = makeRenderer(wantsCanvasAntialias(useUiStore.getState().settings), useUiStore.getState().settings.lowLatency === 'on');
  /** Whether the canvas was asked to be low-latency (lowLatencyCanvas): Auto knows the graphics card only once there is a context. */
  private lowLatency = useUiStore.getState().settings.lowLatency === 'on';
  /** The graphics card drawing the WebGL (Settings → Display shows it; Auto upscaling follows its vendor). */
  readonly gpu: GpuInfo = describeGpu(rendererName(this.renderer));
  /** No usable GPU: WebGL is drawn by the CPU, so the ground stays plain and surfaces keep the flat shading (see applyGraphics). */
  private readonly software = this.gpu.software;
  /** Physically based materials with the sky reflected in them (set before the layers below make their materials). */
  private readonly pbr = chooseMaterialTier(this.software);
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
  /** Weather to draw instead of the site's (screenshots and checks in dev builds). */
  debugWeather: WeatherKind | null = null;
  /** How much of each kind of weather shows, eased towards what the site has (or nothing, with Settings → Weather off). */
  private look: WeatherLook = { overcast: 0, rain: 0, fog: 0, snow: 0, heat: 0 };
  /** Standing water on the yard after rain, and snow lying on it (0..1), which linger after the sky clears. */
  private wet = 0;
  private lying = 0;
  private weatherFog: WeatherLight = { fogNear: CLEAR_FOG.near, fogFar: CLEAR_FOG.far };
  private weatherFx = new WeatherLayer();
  private warehouse = new WarehouseLayer();
  private site = new SiteLayer();
  private apron = new ApronLayer();
  private vehicles = new VehicleLayer();
  private people = new PeopleLayer();
  private conveyors = new ConveyorLayer();
  private hub = new HubLayer();
  private pallets = new PalletLayer();
  private picks = new StaticPicks();
  private markers = new MarkerLayer();
  private heatmap = new HeatmapLayer();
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
  /** The Operations view (render/operationsView): on or off, and the view to go back to. */
  private ops = new OperationsMode();
  private cutAuto = false;
  private disposed = false;
  private resizeObs: ResizeObserver;
  private time = 0;
  private ready = false;
  private scenery: THREE.Group | null = null;
  private sceneryFor = '';
  private lastSoundscape = 0;
  /** The graphics settings and display ratio last applied (applyGraphics). */
  private gfxKey = '';
  /** Build the programs the first roof lift needs once the world is next drawn (warmUp). */
  private warmPending = false;
  /** Draws the world at a lower resolution and upscales it, while an upscaler is chosen (render/upscale). */
  private upscaler: Upscaler | null = null;
  private upscale: UpscaleSetup | null = null;
  private limiter = new FrameLimiter();
  private meter = new FrameMeter();
  /** The HUD insets have reached the rig once (the first framing centres in the free area rather than holding the world still). */
  private insetsSynced = false;
  /** The camera as drawn last frame: the view moving under a still pointer needs a new hover pick, and a view at rest can draw slower. */
  private lastView = new THREE.Matrix4();
  private lastProj = new THREE.Matrix4();
  private lastHoverPick = 0;
  private idle = false;
  /** The OS asks for less motion (`matches` is live). */
  private readonly reducedMotionQuery = typeof window.matchMedia === 'function' ? window.matchMedia('(prefers-reduced-motion: reduce)') : null;
  /** The game was running when the WebGL context went, so it resumes when the context is back. */
  private resumeAfterContextLoss = false;
  // drawing stops while the window is hidden: that gap is a pause, not a slow frame
  private readonly onVisibility = () => {
    if (!document.hidden) this.meter.reset();
  };
  // A driver reset or a GPU switch takes the WebGL context away. three asks for it back; until then the canvas is
  // blank, so the game waits paused and says so rather than running on unseen.
  private readonly onContextLost = () => {
    const store = useGameStore.getState();
    this.resumeAfterContextLoss = store.started && store.speed > 0;
    if (this.resumeAfterContextLoss) store.setSpeed(0);
    useUiStore.getState().pushToast({ severity: 'warning', title: 'Graphics were reset', body: 'The game is paused while the view is restored.' });
  };
  private readonly onContextRestored = () => {
    // three has re-created its GL state; the environment map lived on the GPU only, so it is made again
    if (this.envMap) {
      this.envMap.dispose();
      this.envMap = this.makeEnvironment();
    }
    this.gfxKey = ''; // applyGraphics attaches the new map and the shadow settings again
    this.meter.reset();
    const store = useGameStore.getState();
    if (this.resumeAfterContextLoss && store.speed === 0) store.setSpeed(store.resumeSpeed);
    this.resumeAfterContextLoss = false;
    useUiStore.getState().pushToast({ severity: 'info', title: 'Graphics restored' });
  };
  onContext: ContextHandler | null = null;

  constructor(private container: HTMLElement) {
    WorldRenderer.current = this;
    document.addEventListener('visibilitychange', this.onVisibility);
    const canvas = this.renderer.domElement;
    this.mountCanvas(canvas);
    container.appendChild(canvas);
    this.labels = new LabelLayer(container);
    this.picker = new WorldPicker({ vehicles: this.vehicles, pallets: this.pallets, people: this.people, picks: this.picks });
    this.input = this.makeInput(canvas);
    this.anchors = {
      vehicle: (kind, id) => this.vehicles.anchorOf(kind, id),
      person: (s, id) => this.people.anchorOf(s, id),
    };

    this.scene.background = new THREE.Color(P.background);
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
    if (this.pbr) this.envMap = this.makeEnvironment();

    this.scene.add(
      this.warehouse.group,
      this.site.group,
      this.apron.group,
      this.vehicles.group,
      this.people.group,
      this.pallets.group,
      this.conveyors.group,
      this.hub.group,
      this.picks.group,
      this.markers.group,
      this.heatmap.group,
      this.weatherFx.group,
    );
    this.buildGateArms();

    this.applyGraphics(useUiStore.getState().settings);
    this.resizeObs = new ResizeObserver(() => this.resize());
    this.resizeObs.observe(container);
    this.resize();
  }

  /** The canvas as the world view: labelled, focusable, and watched for a lost context. */
  private mountCanvas(canvas: HTMLCanvasElement): void {
    canvas.className = 'wf-canvas';
    canvas.setAttribute('aria-label', 'Warehouse world view. Click vehicles, docks and pallets to inspect them; right-click to give orders.');
    canvas.tabIndex = 0;
    // after three's own listeners, so its GL state is back before the environment is rebuilt
    canvas.addEventListener('webglcontextlost', this.onContextLost);
    canvas.addEventListener('webglcontextrestored', this.onContextRestored);
  }

  private unmountCanvas(canvas: HTMLCanvasElement): void {
    canvas.removeEventListener('webglcontextlost', this.onContextLost);
    canvas.removeEventListener('webglcontextrestored', this.onContextRestored);
  }

  private makeInput(canvas: HTMLCanvasElement): WorldInput {
    return new WorldInput(canvas, this.container, {
      rig: this.rig,
      pickAt: (x, y) => this.pickAt(x, y),
      focusEntity: (ref, follow, zoom) => this.focusEntity(ref, follow, zoom),
      context: (pick, screen) => this.onContext?.(pick, screen),
    });
  }

  /**
   * A new WebGL context with or without multisampling (makeRenderer). Everything the old
   * context held is made again: the environment map and the shadow map (render targets
   * with no copy on the CPU), the upscaler's targets, and the canvas with its listeners
   * and pointer input; materials and textures upload themselves to the new context. The
   * old context is released at once rather than left to the garbage collector, since a
   * page may hold only so many.
   */
  private rebuildRenderer(antialias: boolean, lowLatency: boolean): void {
    const old = this.renderer;
    const oldCanvas = old.domElement;
    const focused = document.activeElement === oldCanvas;
    this.unmountCanvas(oldCanvas);
    this.input.dispose();
    this.upscaler?.dispose();
    this.upscaler = null;
    this.envMap?.dispose();
    this.envMap = null;
    this.sun.shadow.map?.dispose();
    this.sun.shadow.map = null;
    old.dispose();
    old.forceContextLoss();
    this.renderer = makeRenderer(antialias, lowLatency);
    this.lowLatency = lowLatency;
    const canvas = this.renderer.domElement;
    this.mountCanvas(canvas);
    oldCanvas.replaceWith(canvas);
    if (focused) canvas.focus();
    this.input = this.makeInput(canvas);
    if (this.pbr) this.envMap = this.makeEnvironment();
    this.meter.reset();
  }

  /** Frames per second drawn recently (Settings → Show FPS). */
  get fps(): number {
    return this.meter.fps;
  }

  /** Drawing is held to IDLE_FPS because nothing moves (paused, or the title screen). */
  get idling(): boolean {
    return this.idle;
  }

  /** The upscaler in use and its render scale, for the FPS counter ('' while drawing plainly). */
  get upscaleLabel(): string {
    return upscaleLabel(this.upscale);
  }

  /**
   * A soft, neutral interior as the environment: enough for the sky to show in paint
   * and sealed floors without mirroring anything in particular (a few milliseconds on the GPU).
   */
  private makeEnvironment(): THREE.Texture {
    const pmrem = new THREE.PMREMGenerator(this.renderer);
    const env = pmrem.fromScene(new RoomEnvironment(), 0.04).texture;
    pmrem.dispose();
    return env;
  }

  /**
   * Render resolution, upscaling, shadows and ground texture for the settings; also
   * follows the display's pixel ratio (another monitor, the interface size).
   */
  private applyGraphics(settings: UiSettings): void {
    const quality = settings.graphics;
    const dpr = window.devicePixelRatio || 1;
    const up = this.software ? null : upscaleSetup(settings, this.gpu);
    const key = `${quality}|${dpr}|${up ? `${up.method}|${up.scale}|${up.sharpness}` : 'plain'}|${settings.lowLatency}`;
    if (key === this.gfxKey) return;
    this.gfxKey = key;
    const preset = GRAPHICS[quality];
    // the canvas multisamples only when the world is drawn plainly, and is low-latency on Intel graphics (or as set);
    // changing either takes a new context
    const antialias = !up;
    const lowLatency = lowLatencyCanvas(settings.lowLatency, this.gpu);
    if (isAntialiased(this.renderer) !== antialias || this.lowLatency !== lowLatency) {
      this.rebuildRenderer(antialias, lowLatency);
      this.resize();
    }
    // with an upscaler the canvas stays at the display's resolution and the world is drawn smaller
    this.renderer.setPixelRatio(up ? outputPixelRatio(quality, dpr) : pixelRatioFor(quality, dpr));
    this.setUpscaler(up);
    this.sun.castShadow = preset.shadows;
    setDetailShadows(preset.detailShadows, this.scene);
    this.people.setPacking(preset.packPeople);
    setGroundDetail(preset.groundTexture && !this.software, preset.anisotropy);
    if (this.sun.shadow.mapSize.x !== preset.shadowMapSize) {
      this.sun.shadow.mapSize.set(preset.shadowMapSize, preset.shadowMapSize);
      this.sun.shadow.map?.dispose();
      this.sun.shadow.map = null;
    }
    this.sun.shadow.radius = preset.shadowRadius;
    this.envStrength = this.envMap ? preset.environment : 0;
    this.scene.environment = this.envStrength > 0 ? this.envMap : null;
    // new programs for the new settings (shadows, environment) or the new context: build the roof's and the pins' ahead
    this.warmPending = true;
    this.scene.environmentIntensity = this.envStrength * (ENVIRONMENT.day - (ENVIRONMENT.day - ENVIRONMENT.night) * this.light.night);
  }

  /** An upscaler for the setting, sized to the canvas; none for plain drawing. */
  private setUpscaler(up: UpscaleSetup | null): void {
    this.upscale = up;
    if (!up) {
      this.upscaler?.dispose();
      this.upscaler = null;
      return;
    }
    this.upscaler ??= new Upscaler();
    this.upscaler.configure(up);
    this.fitUpscaler();
  }

  /** The upscaler's targets follow the canvas (device pixels). */
  private fitUpscaler(): void {
    const c = this.renderer.domElement;
    this.upscaler?.setSize(c.width, c.height);
  }

  /** The scene onto the canvas, through the upscaler when one is on. */
  private draw(): void {
    // what one frame draws, every pass (the shadow map's, the scene's, the upscaler's), for scripts/desktop-bench.mjs
    const info = this.renderer.info;
    info.autoReset = false;
    info.reset();
    if (this.upscaler) this.upscaler.render(this.renderer, this.scene, this.rig.camera);
    else this.renderer.render(this.scene, this.rig.camera);
    this.drawn = { calls: info.render.calls, triangles: info.render.triangles };
  }

  /** The last frame's draw calls and triangles (draw()). */
  private drawn = { calls: 0, triangles: 0 };
  /** Frames drawn with the probe on (frameProbe.ts). */
  private probeFrames = 0;

  /**
   * Build ahead what the first press of the Operations view (or the first broken-down forklift) would otherwise make
   * WebGL build mid-frame: the roof's see-through material as it lifts, the pins over the interior and their textures.
   * Measured on v1.15.0 at 52.6-53.5 ms for that one frame (median 18): post-v1.15 report, G6. Asynchronous where the
   * driver can compile in the background (KHR_parallel_shader_compile); again whenever the renderer or the graphics
   * settings change (a new context, or shadows on or off, need programs of their own).
   */
  private warmUp(): void {
    const warm = new THREE.Group();
    for (const o of [...this.warehouse.warmObjects(), ...this.markers.warmObjects()]) warm.add(o);
    const done = () => warm.clear();
    try {
      void this.renderer.compileAsync(warm, this.rig.camera, this.scene).then(done, done);
      for (const t of this.markers.warmTextures()) this.renderer.initTexture(t);
    } catch {
      // a context lost mid-way: the next applyGraphics warms the new one
      done();
    }
  }

  async init(): Promise<void> {
    await waitForFonts(1400);
    if (this.disposed) return;
    this.setScenery(useGameStore.getState().sim.state);
    // the warehouse is built on the first frame's sync; warm what it and the markers will need once it is
    this.warmPending = true;
    this.ready = true;
    if (import.meta.env.DEV) this.exposeDebug();
    // a read-only report for scripts/desktop-bench.mjs: what draws, and at what size
    (window as unknown as { __wfBench?: unknown }).__wfBench = () => ({
      gpu: this.gpu,
      upscale: this.upscaler?.info ?? null,
      canvas: [this.renderer.domElement.width, this.renderer.domElement.height],
      pixelRatio: this.renderer.getPixelRatio(),
      drawCalls: this.drawn.calls,
      triangles: this.drawn.triangles,
      geometries: this.renderer.info.memory.geometries,
      textures: this.renderer.info.memory.textures,
      programs: this.renderer.info.programs?.length ?? 0,
    });
    // the frame-time probe, only when asked for (frameProbe.ts): the bench reads its phases and can hide a part of the scene
    if (frameProbe) {
      const probe = frameProbe;
      (window as unknown as { __wfProbe?: unknown }).__wfProbe = { take: () => probe.take(), hide: (...names: string[]) => probe.hide(this.scene, names) };
    }
    this.last = performance.now();
    this.raf = requestAnimationFrame(this.frame);
  }

  dispose(): void {
    this.disposed = true;
    cancelAnimationFrame(this.raf);
    this.resizeObs.disconnect();
    document.removeEventListener('visibilitychange', this.onVisibility);
    this.renderer.domElement.removeEventListener('webglcontextlost', this.onContextLost);
    this.renderer.domElement.removeEventListener('webglcontextrestored', this.onContextRestored);
    this.input.dispose();
    this.labels.dispose();
    this.weatherFx.dispose();
    this.envMap?.dispose();
    this.upscaler?.dispose();
    this.renderer.dispose();
    this.renderer.domElement.remove();
    if (WorldRenderer.current === this) WorldRenderer.current = null;
  }

  /** Swap the surroundings when the site on screen changes (a parcel hub's are laid out round its longer building). */
  private setScenery(st: GameState): void {
    const hub = isHub(st);
    const siteId = `${st.siteId}:${hub ? 'hub' : 'classic'}`;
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
    this.scenery = buildStaticWorld(st.siteId, hub);
    this.sceneryFor = siteId;
    setIndoorBuilding(getLayout(st).building);
    setWeatherBuilding(getLayout(st).building);
    this.scene.add(this.scenery);
  }

  private resize(): void {
    const w = this.container.clientWidth;
    const h = this.container.clientHeight;
    this.renderer.setSize(w, h, false);
    this.renderer.domElement.style.width = `${w}px`;
    this.renderer.domElement.style.height = `${h}px`;
    this.rig.resize(w, h);
    this.fitUpscaler();
    // setSize clears the drawing buffer and the browser paints before the next frame: draw now so no resize shows an empty canvas
    if (this.ready && !this.disposed) this.draw();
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
    const cap = ui.settings.frameCap;
    if (!this.limiter.allow(now, this.idle ? Math.min(cap || IDLE_FPS, IDLE_FPS) : cap)) return;
    frameProbe?.begin(now);
    const rawDt = Math.min(0.25, Math.max(0, (now - this.last) / 1000));
    const dt = Math.min(0.1, rawDt);
    this.last = now;
    this.time += dt;
    const store = useGameStore.getState();
    const sim = store.sim;
    this.applyGraphics(ui.settings);
    if (store.session !== this.session) {
      this.session = store.session;
      this.vehicles.clear();
      this.people.clear();
      this.labels.clear();
      if (this.ready) this.setScenery(sim.state);
    }
    this.input.tick(performance.now());
    // Settings → Reduced motion, or the OS preference: the camera snaps, nothing coasts, the floats stay put
    const calm = ui.settings.reducedMotion || !!this.reducedMotionQuery?.matches;
    this.rig.reducedMotion = calm;
    let ticks = 0;
    if (store.started) ticks = store.network.advance(rawDt);
    else if (!calm) this.rig.desiredYaw += dt * 0.035;
    const s = sim.state;
    const L = getLayout(s);
    this.processEffects(store.network.drainEffects());
    frameProbe?.mark('sim');

    // camera requests & settings
    const req = ui.camera;
    const opsKey = `${store.session}:${s.siteId}`;
    if (req && req.seq !== this.camSeq) {
      this.camSeq = req.seq;
      // the camera sent somewhere else ends the Operations view (zooming and turning inside it do not)
      if (req.kind !== 'operations' && req.kind !== 'zoom' && req.kind !== 'rotate') this.ops.end();
      if (req.kind === 'operations') {
        const rig = this.rig;
        const go = this.ops.toggle({ x: rig.desired.x, z: rig.desired.z, zoom: rig.desiredZoom, yaw: rig.desiredYaw }, ui.settings.cutaway, opsKey, () =>
          operationsFrame(L, { width: rig.width, height: rig.height, insets: rig.insets, yaw: rig.desiredYaw }),
        );
        if (go) {
          rig.follow = null;
          rig.focus(go.x, go.z, go.zoom);
          rig.desiredYaw = go.yaw;
        }
      } else if (req.kind === 'focus') this.focusEntity(req.entity, !!req.follow, 1.7);
      else if (req.kind === 'reset') this.rig.reset();
      else if (req.kind === 'zoom') this.rig.zoomBy(req.factor);
      else if (req.kind === 'rotate') this.rig.rotateStep(req.dir);
      else if (req.kind === 'overview') {
        this.rig.follow = null;
        this.rig.focus(-8, -2, 0.62);
      } else if (req.kind === 'point') {
        this.rig.follow = null;
        this.rig.focus(req.x, req.z, req.zoom);
      }
    }
    // follow mode lasts only while the UI says so (drag, Esc or a new selection end it)
    if (!ui.following && this.rig.follow) this.rig.follow = null;
    const ins = ui.insets;
    const ri = this.rig.insets;
    if (ri.left !== ins.left || ri.right !== ins.right || ri.top !== ins.top || ri.bottom !== ins.bottom) {
      // a panel coming or going must not slide the world; the first framing and the title screen centre in the free area instead
      this.rig.setInsets({ ...ins }, store.started && this.insetsSynced);
      this.insetsSynced = true;
    }
    this.rig.update(dt);
    // on until the player zooms out of it, takes the roof back or the site changes; the toolbar shows it
    const opsOn = this.ops.check(this.rig.desiredZoom, ui.settings.cutaway, opsKey);
    ui.setOperations(opsOn);
    // ... and the UI says "following" only while the rig is: a reset, the whole-site view, a double click or the vehicle leaving end it
    if (ui.following && !this.rig.follow) ui.setFollowing(false);
    const cam = this.rig.camera;
    const viewMoved = !cam.matrixWorld.equals(this.lastView) || !cam.projectionMatrix.equals(this.lastProj);
    if (viewMoved) {
      this.lastView.copy(cam.matrixWorld);
      this.lastProj.copy(cam.projectionMatrix);
    }
    const paused = !store.started || store.speed === 0 || s.gameOver;
    // inside the warehouse: the roof lifted away and the view over the building (fading out a few metres past its walls)
    const bb = L.building;
    const out = Math.max(bb.x0 - this.rig.target.x, this.rig.target.x - bb.x1, bb.z0 - this.rig.target.z, this.rig.target.z - bb.z1, 0);
    const indoor = this.warehouse.roofLifted * Math.max(0, 1 - out / 8);
    audio.listener = { x: this.rig.target.x, z: this.rig.target.z, zoom: this.rig.zoom, yaw: this.rig.yaw, indoor };
    if (now - this.lastSoundscape > 200) {
      // the bed and the voices follow the view a few times a second; only the site on screen is heard
      this.lastSoundscape = now;
      audio.setEnabled(ui.settings.sound);
      audio.setVolume(ui.settings.volume);
      audio.setAmbience(ui.settings.ambience);
      const sc = soundscape(s, audio.listener, paused, this.look.rain);
      audio.setLoopLevels(sc.levels);
      audio.setVoices(sc.voices);
    }

    // cutaway
    const mode = ui.settings.cutaway;
    if (mode === 'auto') {
      if (!this.cutAuto && this.rig.zoom > 1.2) this.cutAuto = true;
      else if (this.cutAuto && this.rig.zoom < 1.08) this.cutAuto = false;
    }
    const wantInterior = isInterior(s, L, ui.selection) || (s.tutorial.active && s.tutorial.step === TUTORIAL_STEP.unload);
    // the Operations view lifts the roof for itself, whatever the setting (which it leaves as it is)
    const cut = mode === 'on' || opsOn ? 1 : mode === 'off' ? 0 : this.cutAuto || wantInterior ? 1 : 0;
    const belts = conveyorDocks(s.docks);
    const outbound = Object.values(s.docks)
      .filter((d) => !d.conveyor && d.mode === 'outbound')
      .map((d) => d.id)
      .sort();
    this.warehouse.setDecor({ sorter: (s.upgrades.automatedSorting ?? 0) > 0, breakroom: s.upgrades.breakroom ?? 0, conveyors: belts, outbound }, L, s.siteId);
    const net = conveyorNet(L, belts);
    this.conveyors.sync(net, L);
    this.hub.sync(L, net);
    this.warehouse.sync(L, s.siteId, ownedEdge(s));
    this.apron.sync(L);
    this.site.sync(s.siteId, s.upgrades.siteOffice ?? 0, s.upgrades.carPark ?? 0, (s.upgrades.pedestrianBarriers ?? 0) > 0, L.building);
    this.site.updateCars(s);
    this.picks.sync(L);
    this.warehouse.update(dt, s, this.rig.camDir, cut, sim.alpha);
    // the office block opens up with the warehouse, and when someone at a desk there is selected
    const atDesk = ui.selection?.kind === 'staff' && s.staff?.[ui.selection.id]?.post?.kind === 'office';
    this.site.update(dt, this.rig.camDir, mode === 'off' ? 0 : atDesk ? 1 : cut);

    // dynamic layers
    this.vehicles.update(s, sim.alpha, this.time);
    this.people.update(s, sim.alpha, calm);
    this.conveyors.update(s, sim.alpha, dt, calm);
    this.hub.update(s, sim.alpha, calm);
    this.pallets.update(s, L, sim.alpha, this.interiorVisible(), this.hub.hidden);
    this.entryArm.rotation.z = -s.gate.entryOpen * Math.PI * 0.46;
    this.exitArm.rotation.z = s.gate.exitOpen * Math.PI * 0.46;
    frameProbe?.mark('layers');

    // hover picking (once per frame at most); the view or a vehicle moving under a resting pointer needs a fresh pick too
    const pointer = this.input.pointer;
    if (pointer.inside && !this.input.dragging && (viewMoved || now - this.lastHoverPick > HOVER_REPICK_MS)) pointer.moved = true;
    if (pointer.moved && pointer.inside && !this.input.dragging) {
      pointer.moved = false;
      this.lastHoverPick = now;
      const pick = this.pickAt(pointer.x, pointer.y);
      ui.setHover(pick.entity);
      this.renderer.domElement.style.cursor = pick.entity ? 'pointer' : 'default';
    }

    const interior = this.interiorVisible();
    updateWorldMarkers(this.markers, s, L, { selection: ui.selection, hover: ui.hover, interior, alpha: sim.alpha, time: this.time });
    // the traffic heat map: on the floor with the roof lifted, its hot zones named on the floor (not only coloured)
    this.heatmap.update(s, ui.heatmap, interior);
    const heat = ui.heatmap && interior ? this.heatmap.zones : null;
    if (!frameProbe?.skipLabels) {
      this.labels.update(worldLabelSpecs(s, L, { mode: ui.settings.labels, selection: ui.selection, hover: ui.hover, interior, anchors: this.anchors, heat }), this.rig);
      this.labels.updateFloats(dt, this.rig, calm);
    } else this.labels.clear();
    frameProbe?.mark('overlay');

    this.updateWeather(dt, ui.settings.weather, paused);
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
    frameProbe?.mark('light');

    if (this.ready) this.draw();
    if (frameProbe) {
      frameProbe.mark('draw');
      frameProbe.end();
      // what hide() named, held hidden on objects a layer made since (a new load look, a truck); not in the phases
      if (frameProbe.hidden.size && ++this.probeFrames % 30 === 0) frameProbe.apply(this.scene);
    }
    if (this.ready && this.warmPending) {
      this.warmPending = false;
      this.warmUp();
    }
    // the next frame can wait while nothing moves (the title screen's slow turn included)
    this.idle = !store.started || (paused && !viewMoved && !this.input.dragging);
    if (this.meter.frame(now, !paused) && ui.settings.graphics !== 'low') {
      ui.pushToast({
        severity: 'info',
        title: 'The game is running slowly',
        body: `About ${Math.round(this.meter.fps)} frames a second. A lower Graphics setting${this.software ? '' : ' or Render scale'} (Settings, top right) should make it smoother.`,
      });
    }
    if (ticks > 0 && now - this.lastBump > hudRefreshMs()) {
      this.lastBump = now;
      store.bump();
    }
  };

  /**
   * The weather as drawn eases towards the site's (a spell never pops in), with standing water that dries after the
   * rain and snow that lies a while after it stops; the drops and flakes fall around the look-at point.
   */
  private updateWeather(dt: number, on: boolean, paused: boolean): void {
    const sim = useGameStore.getState().sim;
    const kind = this.debugWeather ?? (on ? currentWeather(sim.state).kind : 'clear');
    const strength = this.debugWeather ? 1 : on ? currentWeather(sim.state).intensity : 0;
    const ease = Math.min(1, dt * 0.6);
    const look = this.look;
    for (const k of Object.keys(look) as (keyof WeatherLook)[]) look[k] += ((kind === k ? strength : 0) - look[k]) * ease;
    // real seconds, not game time: a shower's puddles dry in about a minute of watching, snow melts in a few
    this.wet += ((look.rain > 0.05 ? 1 : 0) - this.wet) * Math.min(1, dt * (look.rain > 0.05 ? 0.12 : 0.025));
    this.lying += ((look.snow > 0.05 ? 1 : 0) - this.lying) * Math.min(1, dt * (look.snow > 0.05 ? 0.05 : 0.008));
    setGroundWeather(this.wet * (1 - this.lying), this.lying);
    // the sky does not stop for a pause, but nothing falls while the picture is still
    this.weatherFx.update(paused ? 0 : dt, this.rig.target.x, this.rig.target.z, look.rain, look.snow, this.light.night, this.rig.zoom);
  }

  /** Sun or moon, sky, fog and the lights that come on after dark, for an hour of the day, under the weather. */
  private applyDaylight(hour: number): void {
    const d = daylightAt(hour, this.light);
    const wf = weatherLight(d, this.look, this.weatherFog);
    this.fog.near = wf.fogNear;
    this.fog.far = wf.fogFar;
    this.sun.color.copy(d.sun);
    this.sun.intensity = d.sunIntensity;
    this.hemi.color.copy(d.sky);
    this.hemi.groundColor.copy(d.ground);
    this.hemi.intensity = d.hemiIntensity;
    (this.scene.background as THREE.Color).copy(d.horizon);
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
