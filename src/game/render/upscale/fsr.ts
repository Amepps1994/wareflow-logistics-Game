/**
 * AMD FidelityFX Super Resolution 1.0 for the WebGL renderer. EASU (edge
 * adaptive spatial upsampling) scales the picture up to the display, and RCAS
 * (robust contrast adaptive sharpening) sharpens it; at a render scale of
 * 100% only RCAS runs. Both are fragment shaders here: WebGL 2 has no
 * textureGather, so EASU reads its twelve taps one by one. The maths follows
 * AMD's ffx_fsr1.h (MIT licence, Copyright (c) 2021 Advanced Micro Devices,
 * Inc., see LICENSE-fsr.txt), including its approximate lanczos window and
 * its deringing against the four nearest texels, and runs in AMD's frame:
 * row 0 is the top of the picture. The two reciprocals AMD leaves to the
 * hardware are guarded against zero, as GLSL leaves 0 × ∞ undefined.
 *
 * Both passes take a display-referred picture (tone-mapped, sRGB-encoded)
 * and give one back, as AMD specifies.
 */

const COMMON = /* glsl */ `
precision highp float;
precision highp int;
precision highp sampler2D;

uniform sampler2D tex;

out vec4 fragColor;

// luma times two, in two multiply-adds (AMD's simplest multi-channel approximation)
float lumaOf(vec3 c) {
  return c.b * 0.5 + (c.r * 0.5 + c.g);
}
`;

/** EASU: the low-resolution picture in `tex` (inSize texels) drawn across outSize pixels. */
export const EASU_FRAGMENT = /* glsl */ `${COMMON}
uniform vec2 inSize;
uniform vec2 outSize;

// an input texel at (x, y) counted from the top-left, clamped to the picture
vec3 tap(ivec2 p) {
  p = clamp(p, ivec2(0), ivec2(inSize) - 1);
  return texelFetch(tex, ivec2(p.x, int(inSize.y) - 1 - p.y), 0).rgb;
}

// Direction and length of the local gradient, weighted for one of the four nearest texels.
//    a
//  b c d
//    e
void easuSet(inout vec2 dir, inout float len, float w, float lA, float lB, float lC, float lD, float lE) {
  float dc = lD - lC;
  float cb = lC - lB;
  float lenX = 1.0 / max(max(abs(dc), abs(cb)), 1e-5);
  float dirX = lD - lB;
  dir.x += dirX * w;
  lenX = clamp(abs(dirX) * lenX, 0.0, 1.0);
  lenX *= lenX;
  len += lenX * w;
  float ec = lE - lC;
  float ca = lC - lA;
  float lenY = 1.0 / max(max(abs(ec), abs(ca)), 1e-5);
  float dirY = lE - lA;
  dir.y += dirY * w;
  lenY = clamp(abs(dirY) * lenY, 0.0, 1.0);
  lenY *= lenY;
  len += lenY * w;
}

// One tap of the filter: the offset is rotated into the gradient's frame and
// stretched along it, then weighted with AMD's lanczos2 approximation
//   (25/16 (2/5 x² - 1)² - (25/16 - 1)) (1/4 x² - 1)²
void easuTap(inout vec3 aC, inout float aW, vec2 off, vec2 dir, vec2 len, float lob, float clp, vec3 c) {
  vec2 v = vec2(off.x * dir.x + off.y * dir.y, off.x * (-dir.y) + off.y * dir.x);
  v *= len;
  float d2 = min(dot(v, v), clp);
  float wB = 0.4 * d2 - 1.0;
  float wA = lob * d2 - 1.0;
  wB *= wB;
  wA *= wA;
  wB = 1.5625 * wB - 0.5625;
  float w = wB * wA;
  aC += c * w;
  aW += w;
}

void main() {
  // the output pixel, rows counted from the top, and where it lands in the input (f's corner)
  vec2 ip = vec2(floor(gl_FragCoord.x), outSize.y - 1.0 - floor(gl_FragCoord.y));
  vec2 pp = (ip + 0.5) * (inSize / outSize) - 0.5;
  vec2 fp = floor(pp);
  pp -= fp;
  ivec2 f = ivec2(fp);
  // the twelve taps
  //    b c
  //  e f g h
  //  i j k l
  //    n o
  vec3 cB = tap(f + ivec2(0, -1));
  vec3 cC = tap(f + ivec2(1, -1));
  vec3 cE = tap(f + ivec2(-1, 0));
  vec3 cF = tap(f);
  vec3 cG = tap(f + ivec2(1, 0));
  vec3 cH = tap(f + ivec2(2, 0));
  vec3 cI = tap(f + ivec2(-1, 1));
  vec3 cJ = tap(f + ivec2(0, 1));
  vec3 cK = tap(f + ivec2(1, 1));
  vec3 cL = tap(f + ivec2(2, 1));
  vec3 cN = tap(f + ivec2(0, 2));
  vec3 cO = tap(f + ivec2(1, 2));
  float bL = lumaOf(cB);
  float cL_ = lumaOf(cC);
  float eL = lumaOf(cE);
  float fL = lumaOf(cF);
  float gL = lumaOf(cG);
  float hL = lumaOf(cH);
  float iL = lumaOf(cI);
  float jL = lumaOf(cJ);
  float kL = lumaOf(cK);
  float lL = lumaOf(cL);
  float nL = lumaOf(cN);
  float oL = lumaOf(cO);
  // the gradient around f, g, j and k, blended bilinearly
  vec2 dir = vec2(0.0);
  float len = 0.0;
  easuSet(dir, len, (1.0 - pp.x) * (1.0 - pp.y), bL, eL, fL, gL, jL);
  easuSet(dir, len, pp.x * (1.0 - pp.y), cL_, fL, gL, hL, kL);
  easuSet(dir, len, (1.0 - pp.x) * pp.y, fL, iL, jL, kL, nL);
  easuSet(dir, len, pp.x * pp.y, gL, jL, kL, lL, oL);
  // normalise, and treat a flat area as horizontal
  float dirR = dot(dir, dir);
  bool zro = dirR < (1.0 / 32768.0);
  dirR = zro ? 1.0 : inversesqrt(dirR);
  dir.x = zro ? 1.0 : dir.x;
  dir *= dirR;
  // from {0 to 2} to {0 to 1}, shaped with a square
  len = len * 0.5;
  len *= len;
  // the kernel stretches to sqrt(2) on a diagonal, and the window widens with the edge
  float stretch = dot(dir, dir) / max(abs(dir.x), abs(dir.y));
  vec2 len2 = vec2(1.0 + (stretch - 1.0) * len, 1.0 - 0.5 * len);
  float lob = 0.5 + ((1.0 / 4.0 - 0.04) - 0.5) * len;
  float clp = 1.0 / lob;
  // dering against the four nearest texels
  vec3 min4 = min(min(cF, cG), min(cJ, cK));
  vec3 max4 = max(max(cF, cG), max(cJ, cK));
  vec3 aC = vec3(0.0);
  float aW = 0.0;
  easuTap(aC, aW, vec2(0.0, -1.0) - pp, dir, len2, lob, clp, cB);
  easuTap(aC, aW, vec2(1.0, -1.0) - pp, dir, len2, lob, clp, cC);
  easuTap(aC, aW, vec2(-1.0, 1.0) - pp, dir, len2, lob, clp, cI);
  easuTap(aC, aW, vec2(0.0, 1.0) - pp, dir, len2, lob, clp, cJ);
  easuTap(aC, aW, vec2(0.0, 0.0) - pp, dir, len2, lob, clp, cF);
  easuTap(aC, aW, vec2(-1.0, 0.0) - pp, dir, len2, lob, clp, cE);
  easuTap(aC, aW, vec2(1.0, 1.0) - pp, dir, len2, lob, clp, cK);
  easuTap(aC, aW, vec2(2.0, 1.0) - pp, dir, len2, lob, clp, cL);
  easuTap(aC, aW, vec2(2.0, 0.0) - pp, dir, len2, lob, clp, cH);
  easuTap(aC, aW, vec2(1.0, 0.0) - pp, dir, len2, lob, clp, cG);
  easuTap(aC, aW, vec2(1.0, 2.0) - pp, dir, len2, lob, clp, cO);
  easuTap(aC, aW, vec2(0.0, 2.0) - pp, dir, len2, lob, clp, cN);
  fragColor = vec4(min(max4, max(min4, aC / aW)), 1.0);
}
`;

/** RCAS: the picture in `tex` (size pixels, the output's) sharpened in place; `sharp` is exp2(-attenuation). */
export const RCAS_FRAGMENT = /* glsl */ `${COMMON}
uniform vec2 size;
uniform float sharp;

// the most any pixel's lobe can reach (AMD's FSR_RCAS_LIMIT)
const float RCAS_LIMIT = 0.25 - (1.0 / 16.0);

vec3 tap(ivec2 p) {
  p = clamp(p, ivec2(0), ivec2(size) - 1);
  return texelFetch(tex, p, 0).rgb;
}

void main() {
  // a cross of five pixels
  //    b
  //  d e f
  //    h
  ivec2 sp = ivec2(gl_FragCoord.xy);
  vec3 b = tap(sp + ivec2(0, 1));
  vec3 d = tap(sp + ivec2(-1, 0));
  vec3 e = tap(sp);
  vec3 f = tap(sp + ivec2(1, 0));
  vec3 h = tap(sp + ivec2(0, -1));
  float bL = lumaOf(b);
  float dL = lumaOf(d);
  float eL = lumaOf(e);
  float fL = lumaOf(f);
  float hL = lumaOf(h);
  // noise detection: a centre far from the mean of its ring sharpens less
  float nz = 0.25 * (bL + dL + fL + hL) - eL;
  float mx = max(max(bL, dL), max(eL, max(fL, hL)));
  float mn = min(min(bL, dL), min(eL, min(fL, hL)));
  nz = clamp(abs(nz) / max(mx - mn, 1e-4), 0.0, 1.0);
  nz = -0.5 * nz + 1.0;
  // the min and max of the ring limit the negative lobe so nothing clips
  vec3 mn4 = min(min(b, d), min(f, h));
  vec3 mx4 = max(max(b, d), max(f, h));
  vec3 hitMin = mn4 / max(4.0 * mx4, vec3(1e-4));
  vec3 hitMax = (1.0 - mx4) / min(4.0 * mn4 - 4.0, vec3(-1e-4));
  vec3 lobe3 = max(-hitMin, hitMax);
  float lobe = max(-RCAS_LIMIT, min(max(lobe3.r, max(lobe3.g, lobe3.b)), 0.0)) * sharp;
  lobe *= nz;
  float rcpL = 1.0 / (4.0 * lobe + 1.0);
  fragColor = vec4((lobe * (b + d + f + h) + e) * rcpL, 1.0);
}
`;

/**
 * RCAS's `sharp` uniform for a sharpness between 0 and 1: AMD measures
 * sharpening in stops of attenuation, 0 the sharpest and 2 the softest, so
 * 1 is AMD's sharpest and 0.5 sits one stop below it.
 */
export function rcasSharpness(sharpness: number): number {
  const s = Math.min(1, Math.max(0, sharpness));
  return Math.pow(2, -2 * (1 - s));
}
