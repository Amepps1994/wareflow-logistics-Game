/**
 * Isometric orthographic camera with damped pan, cursor-anchored zoom,
 * 90° rotation steps (or free middle-drag rotation), focus/follow and inertia.
 * The projection is shifted with setViewOffset so the look-at target sits in
 * the middle of the part of the screen not covered by HUD panels.
 */
import * as THREE from 'three';
import { clamp, damp } from '../../utils/math';

export interface Insets {
  left: number;
  right: number;
  top: number;
  bottom: number;
}

export const CAMERA_DEFAULT = { x: -21, z: -8, zoom: 1.12, yaw: Math.PI / 4 };
export const PITCH = (37 * Math.PI) / 180;
export const VIEW_HEIGHT = 66;
/** How far the camera sits from its look-at point (fog distances are measured from the camera: daylight.ts). */
export const CAMERA_DISTANCE = 260;
const DIST = CAMERA_DISTANCE;
export const ZOOM_MIN = 0.42;
export const ZOOM_MAX = 3.4;
const BOUNDS = { x0: -110, x1: 90, z0: -90, z1: 100 };
/** A pointer still for this long (ms) before release ends the drag without a glide. */
const HOLD_MS = 80;

export class CameraRig {
  readonly camera: THREE.OrthographicCamera;
  readonly target = new THREE.Vector3(CAMERA_DEFAULT.x, 0, CAMERA_DEFAULT.z);
  readonly desired = new THREE.Vector3(CAMERA_DEFAULT.x, 0, CAMERA_DEFAULT.z);
  yaw = CAMERA_DEFAULT.yaw;
  desiredYaw = CAMERA_DEFAULT.yaw;
  zoom = CAMERA_DEFAULT.zoom;
  desiredZoom = CAMERA_DEFAULT.zoom;
  width = 1;
  height = 1;
  insets: Insets = { left: 0, right: 0, top: 0, bottom: 0 };
  /** World position to follow each frame (focus/follow mode). */
  follow: (() => THREE.Vector3 | null) | null = null;
  /** Reduced motion: focus, reset, rotation and zoom snap instead of gliding, and a drag never coasts. */
  reducedMotion = false;
  private velocity = new THREE.Vector2();
  private dragging = false;
  /** When the pan last moved (ms); a release after holding still must not coast. */
  private lastPanAt = 0;
  /** A focus or reset glide is under way, so new HUD insets shape its framing instead of being compensated. */
  private framing = false;
  private zoomAnchor: { sx: number; sy: number; world: THREE.Vector3 } | null = null;
  private ray = new THREE.Raycaster();
  private plane = new THREE.Plane(new THREE.Vector3(0, 1, 0), 0);
  private ndc = new THREE.Vector2();
  private tmp = new THREE.Vector3();

  constructor() {
    this.camera = new THREE.OrthographicCamera(-1, 1, 1, -1, 1, 900);
    this.apply();
  }

  resize(w: number, h: number): void {
    this.width = Math.max(1, w);
    this.height = Math.max(1, h);
    this.apply();
  }

  /**
   * New HUD insets. The view offset moves the look-at target to the middle of the
   * uncovered area; with `keepWorld` the ground stays where it is on screen (the
   * target shifts instead), so a panel appearing or hiding does not slide the yard.
   * A focus or reset glide in progress keeps its destination and is framed by the
   * new insets.
   */
  setInsets(i: Insets, keepWorld = true): void {
    const sx = this.width / 2;
    const sy = this.height / 2;
    const before = new THREE.Vector3();
    const hit = keepWorld && this.screenToGround(sx, sy, before);
    this.insets = i;
    this.apply();
    if (!hit) return;
    const after = new THREE.Vector3();
    if (!this.screenToGround(sx, sy, after)) return;
    // orthographic: the offset is the same shift for every ground point
    const dx = before.x - after.x;
    const dz = before.z - after.z;
    this.target.x += dx;
    this.target.z += dz;
    if (!this.framing) {
      this.desired.x += dx;
      this.desired.z += dz;
    }
    this.clampTarget();
    this.apply();
  }

  /** Horizontal unit vector from the target towards the camera. */
  get camDir(): { x: number; z: number } {
    return { x: Math.cos(this.yaw), z: Math.sin(this.yaw) };
  }

  apply(): void {
    const cam = this.camera;
    const aspect = this.width / this.height;
    cam.left = (-VIEW_HEIGHT * aspect) / 2;
    cam.right = (VIEW_HEIGHT * aspect) / 2;
    cam.top = VIEW_HEIGHT / 2;
    cam.bottom = -VIEW_HEIGHT / 2;
    cam.zoom = this.zoom;
    const cx = (this.insets.left + this.width - this.insets.right) / 2;
    const cy = (this.insets.top + this.height - this.insets.bottom) / 2;
    cam.setViewOffset(this.width, this.height, this.width / 2 - cx, this.height / 2 - cy, this.width, this.height);
    cam.position.set(
      this.target.x + Math.cos(PITCH) * Math.cos(this.yaw) * DIST,
      this.target.y + Math.sin(PITCH) * DIST,
      this.target.z + Math.cos(PITCH) * Math.sin(this.yaw) * DIST,
    );
    cam.lookAt(this.target);
    cam.updateProjectionMatrix();
    cam.updateMatrixWorld();
  }

  /** Ground point (y = level) under a screen position; false if the ray misses. */
  screenToGround(sx: number, sy: number, out: THREE.Vector3, level = 0): boolean {
    this.ndc.set((sx / this.width) * 2 - 1, -(sy / this.height) * 2 + 1);
    this.ray.setFromCamera(this.ndc, this.camera);
    this.plane.constant = -level;
    return this.ray.ray.intersectPlane(this.plane, out) !== null;
  }

  worldToScreen(p: THREE.Vector3, out: { x: number; y: number; visible: boolean }): void {
    this.tmp.copy(p).project(this.camera);
    out.x = (this.tmp.x * 0.5 + 0.5) * this.width;
    out.y = (-this.tmp.y * 0.5 + 0.5) * this.height;
    out.visible = this.tmp.z > -1 && this.tmp.z < 1 && out.x > -60 && out.x < this.width + 60 && out.y > -60 && out.y < this.height + 60;
  }

  beginDrag(): void {
    this.dragging = true;
    this.follow = null;
    this.velocity.set(0, 0);
    // a zoom still easing in would keep pulling its anchor back under the cursor
    this.zoomAnchor = null;
  }

  /** `now` is when the release happened (ms, same clock as dragPan). */
  endDrag(now = performance.now()): void {
    this.dragging = false;
    // the speed is sampled on pointer moves only: a pointer held still before letting go must not coast on its last move
    if (this.reducedMotion || now - this.lastPanAt > HOLD_MS) this.velocity.set(0, 0);
  }

  /** Cancel any glide left over from a drag. */
  stopInertia(): void {
    this.velocity.set(0, 0);
  }

  /** Direct-manipulation pan: keep the ground point under the cursor fixed. `now` is when the move happened (ms). */
  dragPan(px: number, py: number, x: number, y: number, dt: number, now = performance.now()): void {
    const a = new THREE.Vector3();
    const b = new THREE.Vector3();
    if (!this.screenToGround(px, py, a) || !this.screenToGround(x, y, b)) return;
    const dx = a.x - b.x;
    const dz = a.z - b.z;
    this.target.x += dx;
    this.target.z += dz;
    this.desired.copy(this.target);
    this.clampTarget();
    if (dt > 0) this.velocity.lerp(new THREE.Vector2(dx / dt, dz / dt), 0.5);
    this.lastPanAt = now;
    this.apply();
  }

  zoomAt(factor: number, sx: number, sy: number): void {
    const w = new THREE.Vector3();
    if (this.screenToGround(sx, sy, w)) this.zoomAnchor = { sx, sy, world: w };
    this.desiredZoom = clamp(this.desiredZoom * factor, ZOOM_MIN, ZOOM_MAX);
  }

  zoomBy(factor: number): void {
    this.zoomAnchor = null;
    this.desiredZoom = clamp(this.desiredZoom * factor, ZOOM_MIN, ZOOM_MAX);
  }

  /** Shift the view so the ground point `before` sits under screen (sx, sy) again. */
  private pin(before: THREE.Vector3, sx: number, sy: number): void {
    const after = new THREE.Vector3();
    if (!this.screenToGround(sx, sy, after)) return;
    this.target.x += before.x - after.x;
    this.target.z += before.z - after.z;
    this.desired.copy(this.target);
    this.clampTarget();
    this.apply();
  }

  /** Pinch: zoom immediately, keeping the ground under (sx, sy) in place. */
  zoomAtNow(factor: number, sx: number, sy: number): void {
    const before = new THREE.Vector3();
    const hit = this.screenToGround(sx, sy, before);
    this.zoomAnchor = null;
    this.zoom = this.desiredZoom = clamp(this.zoom * factor, ZOOM_MIN, ZOOM_MAX);
    this.apply();
    if (hit) this.pin(before, sx, sy);
  }

  /**
   * Twist: turn the view by a screen angle (radians, clockwise positive as
   * screen y grows downwards) around (sx, sy), so the world turns with the fingers.
   */
  rotateAt(dAngle: number, sx: number, sy: number): void {
    const before = new THREE.Vector3();
    const hit = this.screenToGround(sx, sy, before);
    this.yaw = this.desiredYaw = this.yaw - dAngle;
    this.apply();
    if (hit) this.pin(before, sx, sy);
  }

  rotateStep(dir: 1 | -1): void {
    this.desiredYaw += (dir * Math.PI) / 2;
  }

  rotateFree(delta: number): void {
    this.desiredYaw += delta;
    this.yaw = this.desiredYaw;
    this.apply();
  }

  /** Snap free rotation to the nearest 90° step (diagonal). */
  snapYaw(): void {
    const step = Math.PI / 2;
    this.desiredYaw = Math.round((this.desiredYaw - Math.PI / 4) / step) * step + Math.PI / 4;
  }

  panBy(dxScreen: number, dzScreen: number): void {
    // move along the camera's screen axes projected on the ground
    const fx = -Math.cos(this.yaw);
    const fz = -Math.sin(this.yaw);
    const rx = -fz;
    const rz = fx;
    const speed = 1 / this.zoom;
    this.desired.x += (rx * dxScreen + fx * dzScreen) * speed;
    this.desired.z += (rz * dxScreen + fz * dzScreen) * speed;
    this.follow = null;
    this.clampTarget();
  }

  focus(x: number, z: number, zoom?: number): void {
    this.framing = true;
    this.desired.set(x, 0, z);
    if (zoom !== undefined) this.desiredZoom = clamp(zoom, ZOOM_MIN, ZOOM_MAX);
    this.zoomAnchor = null;
    this.clampTarget();
  }

  reset(): void {
    this.follow = null;
    this.framing = true;
    this.desired.set(CAMERA_DEFAULT.x, 0, CAMERA_DEFAULT.z);
    this.desiredZoom = CAMERA_DEFAULT.zoom;
    const step = Math.PI * 2;
    this.desiredYaw = CAMERA_DEFAULT.yaw + Math.round((this.desiredYaw - CAMERA_DEFAULT.yaw) / step) * step;
    this.zoomAnchor = null;
  }

  private clampTarget(): void {
    this.desired.x = clamp(this.desired.x, BOUNDS.x0, BOUNDS.x1);
    this.desired.z = clamp(this.desired.z, BOUNDS.z0, BOUNDS.z1);
    this.target.x = clamp(this.target.x, BOUNDS.x0, BOUNDS.x1);
    this.target.z = clamp(this.target.z, BOUNDS.z0, BOUNDS.z1);
  }

  update(dt: number): void {
    if (this.follow) {
      const p = this.follow();
      if (p) this.desired.set(p.x, 0, p.z);
      else this.follow = null;
    }
    if (!this.dragging && this.velocity.lengthSq() > 0.01) {
      this.desired.x += this.velocity.x * dt;
      this.desired.z += this.velocity.y * dt;
      this.velocity.multiplyScalar(Math.exp(-dt * 6));
      this.clampTarget();
    }
    // reduced motion: no easing, everything lands this frame (keyboard and edge pans stay smooth, they move `desired` a little per frame)
    const snap = this.reducedMotion;
    const kz = snap ? 1 : damp(9, dt);
    this.zoom += (this.desiredZoom - this.zoom) * kz;
    if (Math.abs(this.desiredZoom - this.zoom) < 1e-4) this.zoom = this.desiredZoom;
    const ky = snap ? 1 : damp(7, dt);
    this.yaw += (this.desiredYaw - this.yaw) * ky;
    if (Math.abs(this.desiredYaw - this.yaw) < 1e-4) this.yaw = this.desiredYaw;
    if (this.framing && Math.hypot(this.desired.x - this.target.x, this.desired.z - this.target.z) < 0.01) this.framing = false;
    if (!this.dragging) {
      const kt = snap ? 1 : damp(this.follow ? 6 : 8, dt);
      this.target.x += (this.desired.x - this.target.x) * kt;
      this.target.z += (this.desired.z - this.target.z) * kt;
    }
    this.apply();
    if (this.zoomAnchor) {
      const w = new THREE.Vector3();
      if (this.screenToGround(this.zoomAnchor.sx, this.zoomAnchor.sy, w)) {
        const dx = this.zoomAnchor.world.x - w.x;
        const dz = this.zoomAnchor.world.z - w.z;
        this.target.x += dx;
        this.target.z += dz;
        this.desired.x += dx;
        this.desired.z += dz;
        this.clampTarget();
        this.apply();
      }
      if (this.zoom === this.desiredZoom) this.zoomAnchor = null;
    }
  }
}
