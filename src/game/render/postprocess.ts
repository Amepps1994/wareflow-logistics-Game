/**
 * Post-processing on the WebGPU renderer (Direct3D 12, Metal): what the
 * Graphics setting adds on High and Ultra, built from Three.js's TSL display
 * nodes. One pass draws the world into a half-float buffer with its normals
 * (and, for bloom, its emissive light) alongside, then:
 *
 * - ambient occlusion (GTAO) from that depth and those normals darkens the
 *   corners where racks, pallets, walls and vehicles meet the ground, at full
 *   or half resolution and denoised on Ultra;
 * - bloom (Ultra) softens what glows: lamp heads, lit windows and headlights
 *   after dark; by day nothing is emissive enough to bloom;
 * - SMAA smooths the edges, in place of the MSAA the plain path uses, after
 *   tone mapping so it works on what the screen will show.
 *
 * The WebGL path has none of this (webgpu.ts, backend.ts).
 */
import { RenderPipeline, type Camera, type Node, type Scene, type WebGPURenderer } from 'three/webgpu';
import { emissive, mrt, nodeObject, normalView, output, pass, renderOutput, vec4 } from 'three/tsl';
import { ao } from 'three/addons/tsl/display/GTAONode.js';
import { denoise } from 'three/addons/tsl/display/DenoiseNode.js';
import { bloom } from 'three/addons/tsl/display/BloomNode.js';
import { smaa } from 'three/addons/tsl/display/SMAANode.js';
import type { Effects } from './graphics';

export interface Post {
  render(): void;
  dispose(): void;
}

/** How far the occlusion reaches, in metres: a pallet's height, so the corners read without the whole floor going grey. */
const AO_RADIUS = 1.4;
/** Bloom: only the brightest emissive light (lamp heads and lit windows at 1.1), spread softly, at a fraction of its strength. */
const BLOOM = { strength: 0.45, radius: 0.35, threshold: 0.7 };

export function createPost(renderer: WebGPURenderer, scene: Scene, camera: Camera, effects: Effects): Post {
  const disposables: { dispose(): void }[] = [];
  // no MSAA on the pass: its depth has to be readable by the occlusion, and SMAA takes over the edges
  const scenePass = pass(scene, camera, { samples: 0 });
  disposables.push(scenePass);
  scenePass.setMRT(mrt({ output, normal: normalView, ...(effects.bloom ? { emissive } : {}) }));
  const colour = scenePass.getTextureNode('output');
  const depth = scenePass.getTextureNode('depth');
  const normal = scenePass.getTextureNode('normal');

  let composite: Node<'vec4'> = colour;
  if (effects.ao) {
    const occlusion = ao(depth, normal, camera);
    disposables.push(occlusion);
    occlusion.radius.value = AO_RADIUS;
    occlusion.samples.value = effects.ao.samples;
    occlusion.resolutionScale = effects.ao.resolution;
    let aoTexture: Node<'vec4'> = occlusion.getTextureNode();
    if (effects.ao.denoise) {
      const clean = denoise(aoTexture, depth, normal, camera);
      disposables.push(clean);
      // the addon classes come bare (and typed bare): the wrapper gives them .r and the rest
      aoTexture = nodeObject(clean) as unknown as Node<'vec4'>;
    }
    composite = vec4(composite.rgb.mul(aoTexture.r), composite.a);
  }
  if (effects.bloom) {
    const glow = bloom(scenePass.getTextureNode('emissive'), BLOOM.strength, BLOOM.radius, BLOOM.threshold);
    disposables.push(glow);
    composite = composite.add(glow);
  }
  // tone mapping and sRGB as the renderer is set up (backend.ts), then the edges, on what the screen shows
  let final: Node<'vec4'> = renderOutput(composite);
  if (effects.smaa) {
    const edges = smaa(final);
    disposables.push(edges);
    final = nodeObject(edges) as unknown as Node<'vec4'>;
  }
  const pipeline = new RenderPipeline(renderer, final);
  pipeline.outputColorTransform = false;
  return {
    render: () => pipeline.render(),
    dispose: () => {
      for (const d of disposables) d.dispose();
    },
  };
}
