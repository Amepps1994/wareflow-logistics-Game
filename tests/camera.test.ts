/**
 * The camera rig, the mouse input layer, picking and the vehicle label anchors,
 * run headlessly: the rig is pure maths, the input layer gets a fake canvas and
 * picking a scene of pick proxies. Modules that paint canvas textures when they
 * load get a stub document first, so they are imported after it.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { harness } from './harness';
import { CameraRig } from '../src/game/render/CameraRig';
import type { PickSources } from '../src/game/render/picking';
import { BUILDING, DOCK_XS, FLOOR_Y } from '../src/game/layout/siteLayout';

// --- stub DOM: a canvas whose 2D context accepts anything, and plain elements for the press ring ---
const ctx2d = new Proxy(
  {},
  {
    get(_t, k) {
      if (k === 'measureText') return () => ({ width: 10, actualBoundingBoxAscent: 8, actualBoundingBoxDescent: 2 });
      if (k === 'createLinearGradient' || k === 'createRadialGradient' || k === 'createPattern') return () => ({ addColorStop() {} });
      if (k === 'getImageData') return (_x: number, _y: number, w: number, h: number) => ({ data: new Uint8ClampedArray(w * h * 4), width: w, height: h });
      if (k === 'createImageData') return (w: number, h: number) => ({ data: new Uint8ClampedArray(w * h * 4), width: w, height: h });
      return () => {};
    },
    set: () => true,
  },
);
const element = (tag: string) => ({
  tagName: tag.toUpperCase(),
  width: 0,
  height: 0,
  hidden: false,
  className: '',
  style: { setProperty() {} },
  getContext: () => ctx2d,
  setAttribute() {},
  appendChild() {},
  append() {},
  remove() {},
});
(globalThis as { document?: unknown }).document = { createElement: element, addEventListener() {}, removeEventListener() {} };
const { WorldInput } = await import('../src/game/render/worldInput');
const { WorldPicker } = await import('../src/game/render/picking');
const { StaticPicks } = await import('../src/game/render/layers/picks');
const { VehicleLayer, PICK_LAYER } = await import('../src/game/render/layers/vehicles');
// the input layer watches the window losing focus; the store modules above were loaded while there was no window
(globalThis as { window?: unknown }).window = { addEventListener() {}, removeEventListener() {} };

const W = 1366;
const H = 768;
const settle = (rig: CameraRig, frames = 120) => {
  for (let i = 0; i < frames; i++) rig.update(1 / 60);
};
const screen = (rig: CameraRig, p: THREE.Vector3) => {
  const o = { x: 0, y: 0, visible: false };
  rig.worldToScreen(p, o);
  return o;
};
const near = (a: number, b: number, tol = 0.01) => assert.ok(Math.abs(a - b) <= tol, `${a} is not within ${tol} of ${b}`);

/** A 240 px drag at 60 Hz, then a release `hold` ms after the last move; how far the view went on afterwards. */
function dragThenRelease(rig: CameraRig, hold: number): number {
  rig.beginDrag();
  let t = 1000;
  let x = 600;
  for (let i = 0; i < 8; i++) {
    rig.dragPan(x, 400, x + 30, 400, 1 / 60, t);
    x += 30;
    t += 1000 / 60;
    rig.update(1 / 60);
  }
  rig.endDrag(t + hold);
  const released = rig.target.clone();
  settle(rig, 180);
  return released.distanceTo(rig.target);
}

test('a HUD panel appearing or hiding leaves the world where it is on screen', () => {
  const rig = new CameraRig();
  rig.resize(W, H);
  rig.setInsets({ left: 0, right: 0, top: 80, bottom: 0 }, false);
  settle(rig);
  const p = new THREE.Vector3(-20, 0, -14);
  const before = screen(rig, p);
  const still = (what: string) => {
    const now = screen(rig, p);
    assert.ok(Math.abs(now.x - before.x) < 0.01 && Math.abs(now.y - before.y) < 0.01, `${what}: moved from ${before.x},${before.y} to ${now.x},${now.y}`);
  };
  rig.setInsets({ left: 0, right: 356, top: 80, bottom: 0 }); // the operations panel slides in on a selection
  still('select, same frame');
  settle(rig);
  still('select, two seconds on');
  rig.setInsets({ left: 0, right: 0, top: 80, bottom: 0 }); // deselect
  settle(rig);
  still('deselect');
  rig.setInsets({ left: 350, right: 0, top: 80, bottom: 0 }); // a decision card arrives on its own
  settle(rig);
  still('decision card');

  // a focus in the same frame as the panel change: the entity lands in the middle of the new free area
  rig.setInsets({ left: 0, right: 0, top: 80, bottom: 0 });
  const e = new THREE.Vector3(-35, 0, 10);
  rig.focus(e.x, e.z);
  rig.setInsets({ left: 0, right: 356, top: 80, bottom: 0 });
  settle(rig, 240);
  near(screen(rig, e).x, (W - 356) / 2, 0.5);
  near(screen(rig, e).y, (80 + H) / 2, 0.5);

  // the first framing (and the title screen) centre in the free area instead
  const fresh = new CameraRig();
  fresh.resize(W, H);
  fresh.setInsets({ left: 0, right: 0, top: 80, bottom: 0 }, false);
  settle(fresh);
  const centred = screen(fresh, p).x;
  fresh.setInsets({ left: 0, right: 356, top: 80, bottom: 0 }, false);
  near(screen(fresh, p).x, centred - 178, 0.5);
});

test('letting go after holding the pointer still does not send the view coasting', () => {
  const held = new CameraRig();
  held.resize(W, H);
  settle(held);
  assert.ok(dragThenRelease(held, 1000) < 1e-6, 'held a second: the view stays put');
  const flung = new CameraRig();
  flung.resize(W, H);
  settle(flung);
  assert.ok(dragThenRelease(flung, 0) > 1, 'released on the move: the view glides on');
});

test('reduced motion: focus, rotation and zoom land at once and a drag never coasts', () => {
  const rig = new CameraRig();
  rig.resize(W, H);
  rig.reducedMotion = true;
  settle(rig);
  rig.focus(40, 40, 2);
  rig.rotateStep(1);
  rig.update(1 / 60);
  near(rig.target.x, 40, 1e-9);
  near(rig.target.z, 40, 1e-9);
  near(rig.zoom, 2, 1e-9);
  near(rig.yaw, rig.desiredYaw, 1e-9);
  assert.ok(dragThenRelease(rig, 0) < 1e-6, 'no fling');
});

class FakeCanvas extends EventTarget {
  private captured = new Set<number>();
  setPointerCapture(id: number) {
    this.captured.add(id);
  }
  hasPointerCapture(id: number) {
    return this.captured.has(id);
  }
  releasePointerCapture(id: number) {
    this.captured.delete(id);
  }
  focus() {}
  getBoundingClientRect() {
    return { left: 0, top: 0, width: W, height: H };
  }
}

/** A settled rig with the mouse input layer on a fake canvas, and a left-button pointer event sender (`ago`: the event's own time, ms before now). */
function mouseRig() {
  const rig = new CameraRig();
  rig.resize(W, H);
  settle(rig);
  const canvas = new FakeCanvas();
  new WorldInput(canvas as unknown as HTMLCanvasElement, element('div') as unknown as HTMLElement, {
    rig,
    pickAt: () => ({ entity: null, surface: null, point: null }),
    focusEntity() {},
    context() {},
  });
  const ptr = (type: string, x: number, y: number, buttons: number, ago = 0) => {
    const e = new Event(type);
    Object.defineProperty(e, 'timeStamp', { value: performance.now() - ago });
    Object.assign(e, { pointerType: 'mouse', pointerId: 1, offsetX: x, offsetY: y, clientX: x, clientY: y, buttons, button: 0 });
    canvas.dispatchEvent(e);
  };
  return { rig, ptr };
}

test('a drag whose release never arrives ends on the next move without the button held', () => {
  const { rig, ptr } = mouseRig();
  const start = rig.target.clone();
  ptr('pointerdown', 600, 400, 1);
  ptr('pointermove', 620, 400, 1);
  ptr('pointermove', 660, 400, 1);
  const dragged = rig.target.clone();
  assert.ok(dragged.distanceTo(start) > 0.5, 'the drag panned');
  // the release was lost (focus left the window); the mouse comes back with no button down
  ptr('pointermove', 700, 420, 0);
  ptr('pointermove', 760, 440, 0);
  assert.ok(rig.target.distanceTo(dragged) < 1e-9, 'no panning with the button up');
  // and the rig is out of drag mode: a focus request moves the view again
  rig.stopInertia();
  rig.focus(40, 40);
  settle(rig, 240);
  near(rig.target.x, 40, 0.05);
  near(rig.target.z, 40, 0.05);
});

test('a pause before letting go is measured by the events’ own times, not by when a busy frame handled them', () => {
  const { rig, ptr } = mouseRig();
  // the moves happened 130 ms ago and the release 30 ms ago; one stalled frame delivers them all now
  ptr('pointerdown', 600, 400, 1, 200);
  ptr('pointermove', 640, 400, 1, 150);
  ptr('pointermove', 680, 400, 1, 130);
  ptr('pointerup', 680, 400, 0, 30);
  const released = rig.target.clone();
  settle(rig, 180);
  assert.ok(rig.target.distanceTo(released) < 1e-6, 'the mouse was still for 100 ms before letting go: no coasting');
});

test('with the roof on, the building hides a truck standing behind it from the pick', () => {
  const h = harness();
  const picks = new StaticPicks();
  picks.sync(h.L()); // the building, docks, gate, stalls and ground
  picks.group.updateMatrixWorld(true);
  const tx = (DOCK_XS[0]! + DOCK_XS[1]!) / 2;
  // a truck's pick box, nose at the dock wall, parked along z like a docked truck
  const truck = new THREE.Mesh(new THREE.BoxGeometry(2.6, 3.2, 14), new THREE.MeshBasicMaterial({ visible: false }));
  truck.position.set(tx, 1.8, BUILDING.z1 + 7.5);
  truck.layers.set(PICK_LAYER);
  truck.userData.entity = { kind: 'truck', id: 'TRK-1' };
  truck.updateMatrixWorld();
  const none = () => new THREE.Mesh();
  const picker = new WorldPicker({
    vehicles: { pickables: [truck] },
    pallets: { pick: none(), ids: [] },
    people: { pick: none(), ids: [], indoor: [] },
    picks,
  } as unknown as PickSources);
  const rig = new CameraRig();
  rig.resize(W, H);
  rig.target.set(tx, 0, BUILDING.z1);
  rig.zoom = 1;
  // a point low on the truck's flank close to the wall: seen from behind the building, the roof is in the way
  const spot = new THREE.Vector3(tx, 1, BUILDING.z1 + 4);
  const pickFrom = (yaw: number, interior: boolean) => {
    rig.yaw = yaw;
    rig.apply();
    const o = screen(rig, spot);
    return picker.pick(rig.camera, o.x, o.y, W, H, interior).entity?.kind;
  };
  assert.equal(pickFrom(Math.PI / 4, false), 'truck', 'docks facing the camera');
  assert.notEqual(pickFrom((5 * Math.PI) / 4, false), 'truck', 'docks turned away: the truck is behind the building');
  assert.equal(pickFrom((5 * Math.PI) / 4, true), 'truck', 'with the roof cut away it shows through');
});

test('with the roof on, a dock is picked at its door from the yard but not through the roof from behind', () => {
  const h = harness();
  const picks = new StaticPicks();
  picks.sync(h.L());
  picks.group.updateMatrixWorld(true);
  const none = () => new THREE.Mesh();
  const picker = new WorldPicker({
    vehicles: { pickables: [] },
    pallets: { pick: none(), ids: [] },
    people: { pick: none(), ids: [], indoor: [] },
    picks,
  } as unknown as PickSources);
  const rig = new CameraRig();
  rig.resize(W, H);
  const dx = DOCK_XS[2]!;
  rig.target.set(dx, 0, BUILDING.z1);
  rig.zoom = 1.6;
  const pickFrom = (yaw: number, spot: THREE.Vector3) => {
    rig.yaw = yaw;
    rig.apply();
    const o = screen(rig, spot);
    return picker.pick(rig.camera, o.x, o.y, W, H, false).entity?.kind;
  };
  const front = Math.PI / 4;
  const behind = (5 * Math.PI) / 4;
  // in the door opening: the dock's own face
  const door = new THREE.Vector3(dx, 1.5, BUILDING.z1 + 0.5);
  assert.equal(pickFrom(front, door), 'dock', 'the door from the yard');
  // the top of the dock proxy's half inside the footprint: from the yard the ray reaches it through the wall above the
  // door, from behind through the roof, which is what the player sees there
  const inside = new THREE.Vector3(dx, 5.6, BUILDING.z1 - 1);
  assert.equal(pickFrom(front, inside), 'dock', 'the wall above the door from the yard');
  assert.equal(pickFrom(behind, inside), 'warehouse', 'the roof from behind');
  // and nowhere along the roof’s south edge is a dock under the cursor from behind
  rig.yaw = behind;
  rig.apply();
  for (let x = BUILDING.x0 + 1; x <= BUILDING.x1 - 1; x += 1) {
    for (const z of [BUILDING.z1 - 0.2, BUILDING.z1 - 1, BUILDING.z1 - 2]) {
      const o = screen(rig, new THREE.Vector3(x, BUILDING.height, z));
      const kind = picker.pick(rig.camera, o.x, o.y, W, H, false).entity?.kind;
      assert.notEqual(kind, 'dock', `a dock under the cursor over the roof at (${x}, ${z})`);
    }
  }
});

test('with the roof cut away, a click on the bare warehouse floor picks the floor, not the building', () => {
  const h = harness();
  const picks = new StaticPicks();
  picks.sync(h.L());
  picks.group.updateMatrixWorld(true);
  const none = () => new THREE.Mesh();
  const picker = new WorldPicker({
    vehicles: { pickables: [] },
    pallets: { pick: none(), ids: [] },
    people: { pick: none(), ids: [], indoor: [] },
    picks,
  } as unknown as PickSources);
  const rig = new CameraRig();
  rig.resize(W, H);
  const cx = (BUILDING.x0 + BUILDING.x1) / 2;
  rig.target.set(cx, 0, (BUILDING.z0 + BUILDING.z1) / 2);
  rig.zoom = 1.6;
  rig.yaw = Math.PI / 4;
  rig.apply();
  const pickAt = (spot: THREE.Vector3, interior: boolean) => {
    const o = screen(rig, spot);
    return picker.pick(rig.camera, o.x, o.y, W, H, interior);
  };
  // open floor between the racks and the cross aisle: where "Drive here" is given (it used to pick the building)
  const floor = new THREE.Vector3(-18, FLOOR_Y + 0.05, -17);
  const open = pickAt(floor, true);
  assert.equal(open.surface, 'floor');
  assert.equal(open.entity, null);
  assert.equal(pickAt(floor, false).entity?.kind, 'warehouse', 'with the roof on it is the building');
  // the top of a wall, where there is no floor under the cursor, is still the building
  assert.equal(pickAt(new THREE.Vector3(cx, 2.5, BUILDING.z0), true).entity?.kind, 'warehouse', 'the north wall');
});

test('a truck’s label is anchored to the truck on the frame its view is made', () => {
  const h = harness();
  const layer = new VehicleLayer();
  layer.update(h.s, 1, 0); // the first frame: nothing has been drawn yet
  const t = h.s.trucks['TRK-2206']!;
  const anchor = layer.anchorOf('truck', t.id)!;
  assert.ok(anchor, 'the docked truck has a view');
  const at = t.kind === 'semi' ? t.pts[1]! : t.pts[0]!;
  near(anchor.x, at.x, 1e-6);
  near(anchor.z, at.z, 1e-6);
  assert.ok(anchor.y > 4, 'above the trailer');
});

// --- the Operations view (render/operationsView) ---------------------------------------------------------------

const { operationsFrame, operationsPoints, OperationsMode, OPS_ZOOM, OPS_LEAVE_ZOOM } = await import('../src/game/render/operationsView');
const { createInitialState: newGame, createSiteState: newSite } = await import('../src/game/simulation/createInitialState');
const { getLayout: layoutOf } = await import('../src/game/layout/siteLayout');

/** The van unit, the classic three-dock warehouse (no sorting area) and Regional (five docks, eight rack lines, sorting). */
function opsSites() {
  const base = newGame({ tutorial: false, seed: 1 });
  return [
    ['the van unit', newGame({ tutorial: false, seed: 1, start: 'unit' })],
    ['the classic warehouse', newGame({ tutorial: false, seed: 1, start: 'classic' })],
    ['Regional', newSite('regional', { seed: 1, time: 0, tick: 0, day: 1, cash: 1, reputation: 80, progress: { ...base.progress, level: 4 } })],
  ] as const;
}

test('the Operations view frames each site’s docks, rack fronts and sorting area inside the free part of the screen, close enough to lift the roof', () => {
  const screens = [
    { w: 1920, h: 1080, ins: { left: 16, right: 380, top: 72, bottom: 0 } },
    { w: 1280, h: 720, ins: { left: 16, right: 380, top: 72, bottom: 0 } },
    { w: 1366, h: 768, ins: { left: 0, right: 0, top: 72, bottom: 0 } },
  ];
  for (const [name, s] of opsSites()) {
    const L = layoutOf(s);
    for (const sc of screens) {
      for (const yaw of [Math.PI / 4, (3 * Math.PI) / 4, -Math.PI / 4]) {
        const rig = new CameraRig();
        rig.resize(sc.w, sc.h);
        rig.setInsets(sc.ins, false);
        rig.yaw = rig.desiredYaw = yaw;
        const f = operationsFrame(L, { width: sc.w, height: sc.h, insets: sc.ins, yaw });
        assert.ok(f.zoom >= OPS_ZOOM.min && f.zoom <= OPS_ZOOM.max, `${name}: zoom ${f.zoom}`);
        // the roof's automatic setting lifts it from 1.2 up
        assert.ok(f.zoom > 1.2, `${name}: zoom ${f.zoom} would leave the roof on`);
        rig.focus(f.x, f.z, f.zoom);
        settle(rig, 400);
        if (!f.fits) continue;
        for (const p of operationsPoints(L)) {
          const o = screen(rig, new THREE.Vector3(p.x, p.y, p.z));
          const where = `${name} ${sc.w}×${sc.h} yaw ${yaw.toFixed(2)}: (${p.x}, ${p.y}, ${p.z}) at ${o.x.toFixed(0)}, ${o.y.toFixed(0)}`;
          assert.ok(o.x >= sc.ins.left - 1 && o.x <= sc.w - sc.ins.right + 1, where);
          assert.ok(o.y >= sc.ins.top - 1 && o.y <= sc.h - sc.ins.bottom + 1, where);
        }
      }
    }
  }
});

test('the Operations view adapts to the site: Regional’s five docks frame wider than the van unit’s two, and only a site with a sorting area frames one', () => {
  const view = { width: 1920, height: 1080, insets: { left: 16, right: 380, top: 72, bottom: 0 }, yaw: Math.PI / 4 };
  const [[, unit], [, classic], [, regional]] = opsSites();
  const fu = operationsFrame(layoutOf(unit), view);
  const fr = operationsFrame(layoutOf(regional), view);
  assert.ok(fr.zoom < fu.zoom, `Regional ${fr.zoom} should frame wider than the unit ${fu.zoom}`);
  const sortX = (L: ReturnType<typeof layoutOf>) => operationsPoints(L).some((p) => p.x > -16 && p.z < -29 && p.z > -35);
  assert.equal(layoutOf(classic).sortingArea, false);
  assert.ok(!sortX(layoutOf(classic)), 'no sorting area, nothing framed there');
  assert.ok(sortX(layoutOf(regional)), 'Regional’s sorting area is in the frame');
  // a page open on the right moves the frame's centre, so the work sits in the uncovered part of the screen
  const open = operationsFrame(layoutOf(regional), view);
  const closed = operationsFrame(layoutOf(regional), { ...view, insets: { ...view.insets, right: 16 } });
  assert.ok(Number.isFinite(open.x) && Number.isFinite(open.z) && Number.isFinite(closed.zoom));
  assert.ok(closed.zoom >= open.zoom, 'more free screen, at least as close');
});

test('Operations view: a second press goes back to the view the player came from; zooming out, taking the roof back or another site ends it', () => {
  const m = new OperationsMode();
  const frame = () => ({ x: -24, z: -24, zoom: 1.9, fits: true });
  const from = { x: -21, z: -8, zoom: 1.12, yaw: Math.PI / 4 };
  const go = m.toggle(from, 'auto', 'g1:southfield', frame);
  assert.deepEqual(go, { x: -24, z: -24, zoom: 1.9, yaw: Math.PI / 4 });
  assert.ok(m.active && m.check(1.9, 'auto', 'g1:southfield'));
  // turning and zooming in keep it on
  assert.ok(m.check(2.4, 'auto', 'g1:southfield'));
  assert.deepEqual(m.toggle({ x: -30, z: -20, zoom: 2.4, yaw: 0 }, 'auto', 'g1:southfield', frame), from, 'back where the player was');
  assert.ok(!m.active);
  // the player zooms out of it
  m.toggle(from, 'off', 'g1:southfield', frame);
  assert.ok(!m.check(OPS_LEAVE_ZOOM - 0.01, 'off', 'g1:southfield'));
  // the player sets the roof themselves: the view stops lifting it and leaves the setting alone
  m.toggle(from, 'off', 'g1:southfield', frame);
  assert.ok(!m.check(1.9, 'auto', 'g1:southfield'));
  // another site or another game: off, and no way back into a view of a different site
  m.toggle(from, 'auto', 'g1:southfield', frame);
  assert.ok(!m.check(1.9, 'auto', 'g1:riverside'));
  m.toggle(from, 'auto', 'g1:southfield', frame);
  assert.equal(m.toggle(from, 'auto', 'g2:southfield', frame), null, 'a new game: it ends where it is');
  assert.ok(!m.active);
  // a hundred presses leave nothing behind
  for (let i = 0; i < 200; i++) m.toggle(from, 'auto', 'g1:southfield', frame);
  assert.ok(!m.active);
});
