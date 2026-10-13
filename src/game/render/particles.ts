/**
 * Exhaust and dust, simulated on the GPU (WebGPU only: a compute kernel moves
 * every particle each frame, and the same buffers feed the sprites that draw
 * them, so nothing crosses back to the CPU). Each vehicle that can emit holds
 * a slot with a fixed share of the particles; its slot says where its exhaust
 * pipe or rear wheels are and which way it is going, and whether it is moving.
 * Particles age out and respawn at their slot while it is active; an inactive
 * slot lets its puffs drift away and fade.
 */
import { Sprite, SpriteNodeMaterial, Vector4, type Scene, type WebGPURenderer } from 'three/webgpu';
import { Fn, If, compute, float, hash, instanceIndex, instancedArray, mix, select, step, texture, uint, uniform, uniformArray, uv, vec2, vec3 } from 'three/tsl';
import { glowTexture } from './textures';
import type { Emitter } from './layers/vehicles';

/** Vehicles that can emit at once; each gets PER particles. */
export const MAX_EMITTERS = 48;
const PER = 40;
const COUNT = MAX_EMITTERS * PER;

/** Exhaust: a diesel's grey-blue, rising and thinning; dust: the yard's tan, kicked back low and settling. */
const LOOK = {
  exhaust: { colour: [0.44, 0.46, 0.52], start: 0.5, end: 2.2, life: 2.0, lift: 1.1, back: 0.5, opacity: 0.55 },
  dust: { colour: [0.74, 0.69, 0.58], start: 0.6, end: 2.8, life: 1.5, lift: -0.25, back: 1.6, opacity: 0.3 },
};

export interface Particles {
  /** Where the emitters are this frame (world units) and how much real time passed; runs the kernel. */
  update(emitters: readonly Emitter[], dt: number): void;
  dispose(): void;
}

export function createParticles(renderer: WebGPURenderer, scene: Scene): Particles {
  const positions = instancedArray(COUNT, 'vec3');
  const velocities = instancedArray(COUNT, 'vec3');
  /** Age (negative: not born yet) and life, seconds. */
  const states = instancedArray(new Float32Array(COUNT * 2).fill(1), 'vec2');
  const at = Array.from({ length: MAX_EMITTERS }, () => new Vector4());
  const going = Array.from({ length: MAX_EMITTERS }, () => new Vector4());
  /** x, y, z and the kind (0 exhaust, 1 dust). */
  const emitterAt = uniformArray<'vec4'>(at, 'vec4');
  /** Direction of travel (x, y, z) and whether the slot is active. */
  const emitterGoing = uniformArray<'vec4'>(going, 'vec4');
  const dt = uniform(0);
  const seed = uniform(0);

  const kernel = Fn(() => {
    const i = instanceIndex;
    const slot = i.div(uint(PER));
    const pos = positions.element(i);
    const vel = velocities.element(i);
    const st = states.element(i);
    const em = emitterAt.element(slot);
    const dir = emitterGoing.element(slot);
    const exhaust = em.w.lessThan(0.5);
    const age = st.x.add(dt);
    If(age.greaterThanEqual(st.y), () => {
      If(dir.w.greaterThan(0.5), () => {
        // born again at the emitter, a little scattered, each with its own moment and span
        const f = i.toFloat();
        const r1 = hash(f.add(seed));
        const r2 = hash(f.mul(1.37).add(seed.mul(0.91)));
        const r3 = hash(f.mul(2.11).add(seed.mul(1.13)));
        const r4 = hash(f.mul(0.53).add(seed.mul(1.71)));
        const life = select(exhaust, float(LOOK.exhaust.life), float(LOOK.dust.life)).mul(r3.mul(0.5).add(0.75));
        pos.assign(em.xyz.add(vec3(r1.sub(0.5), r4.mul(0.2), r2.sub(0.5)).mul(0.35)));
        const back = select(exhaust, float(LOOK.exhaust.back), float(LOOK.dust.back));
        const lift = select(exhaust, float(LOOK.exhaust.lift), float(LOOK.dust.lift));
        vel.assign(dir.xyz.mul(back.negate()).add(vec3(r2.sub(0.5).mul(0.6), lift.mul(r1.mul(0.4).add(0.8)), r1.sub(0.5).mul(0.6))));
        // staggered births keep a slot that has just woken from puffing all at once
        st.assign(vec2(r4.mul(life).negate(), life));
      }).Else(() => {
        st.assign(vec2(age, st.y));
      });
    }).Else(() => {
      st.assign(vec2(age, st.y));
      If(age.greaterThan(0), () => {
        pos.assign(pos.add(vel.mul(dt)));
        // drag, and exhaust keeps rising while dust settles
        const drift = select(exhaust, float(0.55), float(-0.35));
        vel.assign(vel.mul(float(1).sub(dt.mul(1.3))).add(vec3(0, drift.mul(dt), 0)));
      });
    });
  });
  const update = compute(kernel(), COUNT);

  const material = new SpriteNodeMaterial({ transparent: true, depthWrite: false });
  const st = states.toAttribute();
  const slotOf = instanceIndex.div(uint(PER));
  const kind = emitterAt.element(slotOf).w;
  const exhaust = kind.lessThan(0.5);
  const t = st.x.div(st.y).clamp(0, 1);
  const alive = step(0, st.x).mul(step(st.x, st.y));
  material.positionNode = positions.toAttribute();
  material.scaleNode = mix(select(exhaust, float(LOOK.exhaust.start), float(LOOK.dust.start)), select(exhaust, float(LOOK.exhaust.end), float(LOOK.dust.end)), t).mul(alive);
  material.colorNode = select(exhaust, vec3(...LOOK.exhaust.colour), vec3(...LOOK.dust.colour));
  // a soft disc that fades as it spreads
  const soft = texture(glowTexture(), uv()).a;
  material.opacityNode = soft.mul(float(1).sub(t).pow(1.4)).mul(select(exhaust, float(LOOK.exhaust.opacity), float(LOOK.dust.opacity))).mul(alive);

  const sprites = new Sprite(material);
  sprites.count = COUNT;
  sprites.frustumCulled = false;
  sprites.renderOrder = 5;
  sprites.name = 'particles';
  scene.add(sprites);

  let frame = 0;
  return {
    update(emitters, step) {
      for (let s = 0; s < MAX_EMITTERS; s++) {
        const e = emitters[s];
        if (e) {
          at[s]!.set(e.x, e.y, e.z, e.kind === 'dust' ? 1 : 0);
          going[s]!.set(e.dx, 0, e.dz, e.active ? 1 : 0);
        } else going[s]!.w = 0;
      }
      dt.value = Math.min(step, 0.1);
      seed.value = (frame = (frame + 1) % 100000) * 0.173;
      void renderer.compute(update);
    },
    dispose() {
      scene.remove(sprites);
      material.dispose();
    },
  };
}
