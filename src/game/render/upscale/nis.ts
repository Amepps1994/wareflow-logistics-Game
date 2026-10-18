/**
 * NVIDIA Image Scaling (NIS) 1.0.3 for the WebGL renderer: NVScaler scales
 * the picture up to the display with a six-tap filter steered by four
 * directional filters and sharpens it on the way; NVSharpen sharpens a
 * picture already at the display's size. NVIDIA ships both as compute
 * shaders that stage a tile of luma in group memory; WebGL 2 has no compute,
 * so these are the same per-pixel maths as fragment shaders, each pixel
 * reading its own 6×6 (or 5×5) luma window. The filter banks come from
 * NVIDIA's NIS_Config.h as a 4×64 float texture, two texels of scaler taps
 * and two of sharpening taps per phase, and the constants from its
 * NVScalerUpdateConfig for an SDR picture. Ported from NIS_Scaler.h and
 * NIS_Config.h (MIT licence, Copyright (c) 2022 NVIDIA CORPORATION &
 * AFFILIATES, see LICENSE-nis.txt); the shaders run in NVIDIA's frame, row 0
 * at the top of the picture.
 *
 * Both take a display-referred picture (tone-mapped, sRGB-encoded) and give
 * one back, as NVIDIA specifies.
 */

export const NIS_PHASES = 64;

/** The constants NVScaler and NVSharpen take, for one sharpness setting (a type literal, so its entries read as numbers). */
export type NisConfig = {
  kDetectRatio: number;
  kDetectThres: number;
  kMinContrastRatio: number;
  kRatioNorm: number;
  kContrastBoost: number;
  kEps: number;
  kSharpStartY: number;
  kSharpScaleY: number;
  kSharpStrengthMin: number;
  kSharpStrengthScale: number;
  kSharpLimitMin: number;
  kSharpLimitScale: number;
};

/**
 * NVIDIA's NVScalerUpdateConfig for an SDR picture: a sharpness between 0
 * (no sharpening) and 1 (the most), with 0.5 the strength NVIDIA tunes around.
 */
export function nisConfig(sharpness: number): NisConfig {
  const slider = Math.min(1, Math.max(0, sharpness)) - 0.5;
  // different ranges below and above the middle, so 0 means none and 1 does not over-sharpen
  const maxScale = slider >= 0 ? 1.25 : 1.75;
  const minScale = slider >= 0 ? 1.25 : 1.0;
  const limitScale = slider >= 0 ? 1.25 : 1.0;
  const kMinContrastRatio = 2.0;
  const kMaxContrastRatio = 10.0;
  const kSharpStartY = 0.45;
  const kSharpEndY = 0.9;
  const kSharpStrengthMin = Math.max(0, 0.4 + slider * minScale * 1.2);
  const kSharpStrengthMax = 1.6 + slider * maxScale * 1.8;
  const kSharpLimitMin = Math.max(0.1, 0.14 + slider * limitScale * 0.32);
  const kSharpLimitMax = 0.5 + slider * limitScale * 0.6;
  return {
    kDetectRatio: (2 * 1127) / 1024,
    kDetectThres: 64 / 1024,
    kMinContrastRatio,
    kRatioNorm: 1 / (kMaxContrastRatio - kMinContrastRatio),
    kContrastBoost: 1,
    kEps: 1 / 255,
    kSharpStartY,
    kSharpScaleY: 1 / (kSharpEndY - kSharpStartY),
    kSharpStrengthMin,
    kSharpStrengthScale: kSharpStrengthMax - kSharpStrengthMin,
    kSharpLimitMin,
    kSharpLimitScale: kSharpLimitMax - kSharpLimitMin,
  };
}

/** The scaling filter, six taps for each of 64 phases between two input texels (NIS_Config.h coef_scale). */
export const NIS_COEF_SCALE: readonly (readonly number[])[] = [
  [0, 0, 1.0, 0, 0, 0],
  [0.0029, -0.0127, 1.0, 0.0132, -0.0034, 0],
  [0.0063, -0.0249, 0.9985, 0.0269, -0.0068, 0],
  [0.0088, -0.0361, 0.9956, 0.0415, -0.0103, 0.0005],
  [0.0117, -0.0474, 0.9932, 0.0562, -0.0142, 0.0005],
  [0.0142, -0.0576, 0.9897, 0.0713, -0.0181, 0.0005],
  [0.0166, -0.0674, 0.9844, 0.0874, -0.022, 0.001],
  [0.0186, -0.0762, 0.9785, 0.104, -0.0264, 0.0015],
  [0.0205, -0.085, 0.9727, 0.1206, -0.0308, 0.002],
  [0.0225, -0.0928, 0.9648, 0.1382, -0.0352, 0.0024],
  [0.0239, -0.1006, 0.9575, 0.1558, -0.0396, 0.0029],
  [0.0254, -0.1074, 0.9487, 0.1738, -0.0439, 0.0034],
  [0.0264, -0.1138, 0.939, 0.1929, -0.0488, 0.0044],
  [0.0278, -0.1191, 0.9282, 0.2119, -0.0537, 0.0049],
  [0.0288, -0.1245, 0.917, 0.231, -0.0581, 0.0059],
  [0.0293, -0.1294, 0.9058, 0.251, -0.063, 0.0063],
  [0.0303, -0.1333, 0.8926, 0.271, -0.0679, 0.0073],
  [0.0308, -0.1367, 0.8789, 0.2915, -0.0728, 0.0083],
  [0.0308, -0.1401, 0.8657, 0.312, -0.0776, 0.0093],
  [0.0313, -0.1426, 0.8506, 0.333, -0.0825, 0.0103],
  [0.0313, -0.1445, 0.8354, 0.354, -0.0874, 0.0112],
  [0.0313, -0.146, 0.8193, 0.3755, -0.0923, 0.0122],
  [0.0313, -0.147, 0.8022, 0.3965, -0.0967, 0.0137],
  [0.0308, -0.1479, 0.7856, 0.4185, -0.1016, 0.0146],
  [0.0303, -0.1479, 0.7681, 0.4399, -0.106, 0.0156],
  [0.0298, -0.1479, 0.7505, 0.4614, -0.1104, 0.0166],
  [0.0293, -0.147, 0.7314, 0.4829, -0.1147, 0.0181],
  [0.0288, -0.146, 0.7119, 0.5049, -0.1187, 0.019],
  [0.0278, -0.1445, 0.6929, 0.5264, -0.1226, 0.02],
  [0.0273, -0.1431, 0.6724, 0.5479, -0.126, 0.0215],
  [0.0264, -0.1411, 0.6528, 0.5693, -0.1299, 0.0225],
  [0.0254, -0.1387, 0.6323, 0.5903, -0.1328, 0.0234],
  [0.0244, -0.1357, 0.6113, 0.6113, -0.1357, 0.0244],
  [0.0234, -0.1328, 0.5903, 0.6323, -0.1387, 0.0254],
  [0.0225, -0.1299, 0.5693, 0.6528, -0.1411, 0.0264],
  [0.0215, -0.126, 0.5479, 0.6724, -0.1431, 0.0273],
  [0.02, -0.1226, 0.5264, 0.6929, -0.1445, 0.0278],
  [0.019, -0.1187, 0.5049, 0.7119, -0.146, 0.0288],
  [0.0181, -0.1147, 0.4829, 0.7314, -0.147, 0.0293],
  [0.0166, -0.1104, 0.4614, 0.7505, -0.1479, 0.0298],
  [0.0156, -0.106, 0.4399, 0.7681, -0.1479, 0.0303],
  [0.0146, -0.1016, 0.4185, 0.7856, -0.1479, 0.0308],
  [0.0137, -0.0967, 0.3965, 0.8022, -0.147, 0.0313],
  [0.0122, -0.0923, 0.3755, 0.8193, -0.146, 0.0313],
  [0.0112, -0.0874, 0.354, 0.8354, -0.1445, 0.0313],
  [0.0103, -0.0825, 0.333, 0.8506, -0.1426, 0.0313],
  [0.0093, -0.0776, 0.312, 0.8657, -0.1401, 0.0308],
  [0.0083, -0.0728, 0.2915, 0.8789, -0.1367, 0.0308],
  [0.0073, -0.0679, 0.271, 0.8926, -0.1333, 0.0303],
  [0.0063, -0.063, 0.251, 0.9058, -0.1294, 0.0293],
  [0.0059, -0.0581, 0.231, 0.917, -0.1245, 0.0288],
  [0.0049, -0.0537, 0.2119, 0.9282, -0.1191, 0.0278],
  [0.0044, -0.0488, 0.1929, 0.939, -0.1138, 0.0264],
  [0.0034, -0.0439, 0.1738, 0.9487, -0.1074, 0.0254],
  [0.0029, -0.0396, 0.1558, 0.9575, -0.1006, 0.0239],
  [0.0024, -0.0352, 0.1382, 0.9648, -0.0928, 0.0225],
  [0.002, -0.0308, 0.1206, 0.9727, -0.085, 0.0205],
  [0.0015, -0.0264, 0.104, 0.9785, -0.0762, 0.0186],
  [0.001, -0.022, 0.0874, 0.9844, -0.0674, 0.0166],
  [0.0005, -0.0181, 0.0713, 0.9897, -0.0576, 0.0142],
  [0.0005, -0.0142, 0.0562, 0.9932, -0.0474, 0.0117],
  [0.0005, -0.0103, 0.0415, 0.9956, -0.0361, 0.0088],
  [0, -0.0068, 0.0269, 0.9985, -0.0249, 0.0063],
  [0, -0.0034, 0.0132, 1.0, -0.0127, 0.0029],
];

/** The unsharp-mask filter that sharpens as the picture is scaled, per phase (NIS_Config.h coef_usm). */
export const NIS_COEF_USM: readonly (readonly number[])[] = [
  [0, -0.6001, 1.2002, -0.6001, 0, 0],
  [0.0029, -0.6084, 1.1987, -0.5903, -0.0029, 0],
  [0.0049, -0.6147, 1.1958, -0.5791, -0.0068, 0.0005],
  [0.0073, -0.6196, 1.189, -0.5659, -0.0103, 0],
  [0.0093, -0.6235, 1.1802, -0.5513, -0.0151, 0],
  [0.0112, -0.6265, 1.1699, -0.5352, -0.0195, 0.0005],
  [0.0122, -0.627, 1.1582, -0.5181, -0.0259, 0.0005],
  [0.0142, -0.6284, 1.1455, -0.5005, -0.0317, 0.0005],
  [0.0156, -0.6265, 1.1274, -0.479, -0.0386, 0.0005],
  [0.0166, -0.6235, 1.1089, -0.457, -0.0454, 0.001],
  [0.0176, -0.6187, 1.0879, -0.4346, -0.0532, 0.001],
  [0.0181, -0.6138, 1.0659, -0.4102, -0.0615, 0.0015],
  [0.019, -0.6069, 1.0405, -0.3843, -0.0698, 0.0015],
  [0.0195, -0.6006, 1.0161, -0.3574, -0.0796, 0.002],
  [0.02, -0.5928, 0.9893, -0.3286, -0.0898, 0.0024],
  [0.02, -0.582, 0.958, -0.2988, -0.1001, 0.0029],
  [0.02, -0.5728, 0.9292, -0.269, -0.1104, 0.0034],
  [0.02, -0.562, 0.8975, -0.2368, -0.1226, 0.0039],
  [0.0205, -0.5498, 0.8643, -0.2046, -0.1343, 0.0044],
  [0.02, -0.5371, 0.8301, -0.1709, -0.1465, 0.0049],
  [0.0195, -0.5239, 0.7944, -0.1367, -0.1587, 0.0054],
  [0.0195, -0.5107, 0.7598, -0.1021, -0.1724, 0.0059],
  [0.019, -0.4966, 0.7231, -0.0649, -0.1865, 0.0063],
  [0.0186, -0.4819, 0.6846, -0.0288, -0.1997, 0.0068],
  [0.0186, -0.4668, 0.646, 0.0093, -0.2144, 0.0073],
  [0.0176, -0.4507, 0.6055, 0.0479, -0.229, 0.0083],
  [0.0171, -0.437, 0.5693, 0.0859, -0.2446, 0.0088],
  [0.0161, -0.4199, 0.5283, 0.1255, -0.2598, 0.0098],
  [0.0161, -0.4048, 0.4883, 0.1655, -0.2754, 0.0103],
  [0.0151, -0.3887, 0.4497, 0.2041, -0.291, 0.0107],
  [0.0142, -0.3711, 0.4072, 0.2446, -0.3066, 0.0117],
  [0.0137, -0.3555, 0.3672, 0.2852, -0.3228, 0.0122],
  [0.0132, -0.3394, 0.3262, 0.3262, -0.3394, 0.0132],
  [0.0122, -0.3228, 0.2852, 0.3672, -0.3555, 0.0137],
  [0.0117, -0.3066, 0.2446, 0.4072, -0.3711, 0.0142],
  [0.0107, -0.291, 0.2041, 0.4497, -0.3887, 0.0151],
  [0.0103, -0.2754, 0.1655, 0.4883, -0.4048, 0.0161],
  [0.0098, -0.2598, 0.1255, 0.5283, -0.4199, 0.0161],
  [0.0088, -0.2446, 0.0859, 0.5693, -0.437, 0.0171],
  [0.0083, -0.229, 0.0479, 0.6055, -0.4507, 0.0176],
  [0.0073, -0.2144, 0.0093, 0.646, -0.4668, 0.0186],
  [0.0068, -0.1997, -0.0288, 0.6846, -0.4819, 0.0186],
  [0.0063, -0.1865, -0.0649, 0.7231, -0.4966, 0.019],
  [0.0059, -0.1724, -0.1021, 0.7598, -0.5107, 0.0195],
  [0.0054, -0.1587, -0.1367, 0.7944, -0.5239, 0.0195],
  [0.0049, -0.1465, -0.1709, 0.8301, -0.5371, 0.02],
  [0.0044, -0.1343, -0.2046, 0.8643, -0.5498, 0.0205],
  [0.0039, -0.1226, -0.2368, 0.8975, -0.562, 0.02],
  [0.0034, -0.1104, -0.269, 0.9292, -0.5728, 0.02],
  [0.0029, -0.1001, -0.2988, 0.958, -0.582, 0.02],
  [0.0024, -0.0898, -0.3286, 0.9893, -0.5928, 0.02],
  [0.002, -0.0796, -0.3574, 1.0161, -0.6006, 0.0195],
  [0.0015, -0.0698, -0.3843, 1.0405, -0.6069, 0.019],
  [0.0015, -0.0615, -0.4102, 1.0659, -0.6138, 0.0181],
  [0.001, -0.0532, -0.4346, 1.0879, -0.6187, 0.0176],
  [0.001, -0.0454, -0.457, 1.1089, -0.6235, 0.0166],
  [0.0005, -0.0386, -0.479, 1.1274, -0.6265, 0.0156],
  [0.0005, -0.0317, -0.5005, 1.1455, -0.6284, 0.0142],
  [0.0005, -0.0259, -0.5181, 1.1582, -0.627, 0.0122],
  [0.0005, -0.0195, -0.5352, 1.1699, -0.6265, 0.0112],
  [0, -0.0151, -0.5513, 1.1802, -0.6235, 0.0093],
  [0, -0.0103, -0.5659, 1.189, -0.6196, 0.0073],
  [0.0005, -0.0068, -0.5791, 1.1958, -0.6147, 0.0049],
  [0, -0.0029, -0.5903, 1.1987, -0.6084, 0.0029],
];

/**
 * The filter banks as the texels of a 4×64 RGBA float texture, a row per
 * phase: columns 0 and 1 hold the six scaler taps, columns 2 and 3 the six
 * sharpening taps (four in the first texel, two in the second).
 */
export function nisCoefficients(): Float32Array {
  const data = new Float32Array(4 * NIS_PHASES * 4);
  for (let phase = 0; phase < NIS_PHASES; phase++) {
    const row = phase * 16;
    const s = NIS_COEF_SCALE[phase]!;
    const u = NIS_COEF_USM[phase]!;
    data.set([s[0]!, s[1]!, s[2]!, s[3]!, s[4]!, s[5]!, 0, 0], row);
    data.set([u[0]!, u[1]!, u[2]!, u[3]!, u[4]!, u[5]!, 0, 0], row + 8);
  }
  return data;
}

const COMMON = /* glsl */ `
precision highp float;
precision highp int;
precision highp sampler2D;

uniform sampler2D tex;
uniform vec2 inSize;
uniform vec2 outSize;
uniform float kDetectRatio;
uniform float kDetectThres;
uniform float kMinContrastRatio;
uniform float kRatioNorm;
uniform float kContrastBoost;
uniform float kEps;
uniform float kSharpStartY;
uniform float kSharpScaleY;
uniform float kSharpStrengthMin;
uniform float kSharpStrengthScale;
uniform float kSharpLimitMin;
uniform float kSharpLimitScale;

out vec4 fragColor;

float getY(vec3 c) {
  return 0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b;
}

// luma of the input texel (x, y) counted from the top-left, clamped to the picture
float lumaAt(int x, int y) {
  x = clamp(x, 0, int(inSize.x) - 1);
  y = clamp(y, 0, int(inSize.y) - 1);
  return getY(texelFetch(tex, ivec2(x, int(inSize.y) - 1 - y), 0).rgb);
}

// How much of an edge runs at 0, 90, 45 and 135 degrees through the middle of a 3×3 luma window.
vec4 edgeMap(float p00, float p01, float p02, float p10, float p11, float p12, float p20, float p21, float p22) {
  float g0 = abs(p00 + p01 + p02 - p20 - p21 - p22);
  float g45 = abs(p10 + p00 + p01 - p21 - p22 - p12);
  float g90 = abs(p00 + p10 + p20 - p02 - p12 - p22);
  float g135 = abs(p10 + p20 + p21 - p01 - p02 - p12);
  float g0_90max = max(g0, g90);
  float g0_90min = min(g0, g90);
  float g45_135max = max(g45, g135);
  float g45_135min = min(g45, g135);
  if (g0_90max + g45_135max == 0.0) return vec4(0.0);
  float e0_90 = min(g0_90max / (g0_90max + g45_135max), 1.0);
  float e45_135 = 1.0 - e0_90;
  bool c0_90 = (g0_90max > g0_90min * kDetectRatio) && (g0_90max > kDetectThres) && (g0_90max > g45_135min);
  bool c45_135 = (g45_135max > g45_135min * kDetectRatio) && (g45_135max > kDetectThres) && (g45_135max > g0_90min);
  bool cg0_90 = g0_90max == g0;
  bool cg45_135 = g45_135max == g45;
  float fe0_90 = (c0_90 && c45_135) ? e0_90 : 1.0;
  float fe45_135 = (c0_90 && c45_135) ? e45_135 : 1.0;
  float w0 = (c0_90 && cg0_90) ? fe0_90 : 0.0;
  float w90 = (c0_90 && !cg0_90) ? fe0_90 : 0.0;
  float w45 = (c45_135 && cg45_135) ? fe45_135 : 0.0;
  float w135 = (c45_135 && !cg45_135) ? fe45_135 : 0.0;
  return vec4(w0, w90, w45, w135);
}
`;

/** NVScaler: the low-resolution picture in `tex` (inSize texels) scaled and sharpened across outSize pixels. */
export const NIS_SCALER_FRAGMENT = /* glsl */ `${COMMON}
uniform sampler2D coef;

// the 6×6 luma window around the sample, row (from the top) * 6 + column
float P[36];
// the scaler (S) and sharpening (U) taps of one phase
float S[6];
float U[6];

void loadCoef(int phase) {
  vec4 a = texelFetch(coef, ivec2(0, phase), 0);
  vec4 b = texelFetch(coef, ivec2(1, phase), 0);
  vec4 c = texelFetch(coef, ivec2(2, phase), 0);
  vec4 d = texelFetch(coef, ivec2(3, phase), 0);
  S[0] = a.x; S[1] = a.y; S[2] = a.z; S[3] = a.w; S[4] = b.x; S[5] = b.y;
  U[0] = c.x; U[1] = c.y; U[2] = c.z; U[3] = c.w; U[4] = d.x; U[5] = d.y;
}

// less sharpening where the contrast on the two sides of the sample differs a lot (ringing)
float calcLTI(float p0, float p1, float p2, float p3, float p4, float p5, int phase) {
  bool selector = phase <= ${NIS_PHASES / 2};
  float sel = selector ? p0 : p3;
  float aMin = min(min(p1, p2), sel);
  float aMax = max(max(p1, p2), sel);
  sel = selector ? p2 : p5;
  float bMin = min(min(p3, p4), sel);
  float bMax = max(max(p3, p4), sel);
  float aCont = aMax - aMin;
  float bCont = bMax - bMin;
  float contRatio = max(aCont, bCont) / (min(aCont, bCont) + kEps);
  return (1.0 - clamp((contRatio - kMinContrastRatio) * kRatioNorm, 0.0, 1.0)) * kContrastBoost;
}

// six luma samples through the scaler, plus the unsharp mask ramped and limited by luma
float evalPoly6(float pxl[6], int phase) {
  loadCoef(phase);
  float y = 0.0;
  float yUsm = 0.0;
  for (int i = 0; i < 6; ++i) {
    y += S[i] * pxl[i];
    yUsm += U[i] * pxl[i];
  }
  float yScale = 1.0 - clamp((y - kSharpStartY) * kSharpScaleY, 0.0, 1.0);
  float ySharpness = yScale * kSharpStrengthScale + kSharpStrengthMin;
  yUsm *= ySharpness;
  float yLimit = (yScale * kSharpLimitScale + kSharpLimitMin) * y;
  yUsm = min(yLimit, max(-yLimit, yUsm));
  yUsm *= calcLTI(pxl[0], pxl[1], pxl[2], pxl[3], pxl[4], pxl[5], phase);
  return y + yUsm;
}

// the plain separable scaler over the whole window
float filterNormal(int phaseX, int phaseY) {
  float colW[6];
  loadCoef(phaseY);
  for (int i = 0; i < 6; ++i) colW[i] = S[i];
  loadCoef(phaseX);
  float hAcc = 0.0;
  for (int j = 0; j < 6; ++j) {
    float vAcc = 0.0;
    for (int i = 0; i < 6; ++i) vAcc += P[i * 6 + j] * colW[i];
    hAcc += vAcc * S[j];
  }
  return hAcc;
}

// the four directional filters, each weighted by the edge map
float addDirFilters(vec2 fr, int phaseX, int phaseY, vec4 w) {
  float f = 0.0;
  float a[6];
  if (w.x > 0.0) {
    // 0 degrees
    for (int i = 0; i < 6; ++i) a[i] = mix(P[i * 6 + 2], P[i * 6 + 3], fr.x);
    f += evalPoly6(a, phaseY) * w.x;
  }
  if (w.y > 0.0) {
    // 90 degrees
    for (int i = 0; i < 6; ++i) a[i] = mix(P[2 * 6 + i], P[3 * 6 + i], fr.y);
    f += evalPoly6(a, phaseX) * w.y;
  }
  if (w.z > 0.0) {
    // 45 degrees
    float pb = 0.5 + 0.5 * (fr.x - fr.y);
    float t[7];
    t[1] = mix(P[2 * 6 + 1], P[1 * 6 + 2], pb);
    t[3] = mix(P[3 * 6 + 2], P[2 * 6 + 3], pb);
    t[5] = mix(P[4 * 6 + 3], P[3 * 6 + 4], pb);
    pb -= 0.5;
    bool pos = pb >= 0.0;
    float q0 = pos ? P[0 * 6 + 2] : P[2 * 6 + 0];
    float q1 = pos ? P[1 * 6 + 3] : P[3 * 6 + 1];
    float q2 = pos ? P[2 * 6 + 4] : P[4 * 6 + 2];
    float q3 = pos ? P[3 * 6 + 5] : P[5 * 6 + 3];
    t[0] = mix(P[1 * 6 + 1], q0, abs(pb));
    t[2] = mix(P[2 * 6 + 2], q1, abs(pb));
    t[4] = mix(P[3 * 6 + 3], q2, abs(pb));
    t[6] = mix(P[4 * 6 + 4], q3, abs(pb));
    float pp = fr.x + fr.y;
    if (pp >= 1.0) {
      for (int i = 0; i < 6; ++i) a[i] = t[i + 1];
      pp -= 1.0;
    } else {
      for (int i = 0; i < 6; ++i) a[i] = t[i];
    }
    f += evalPoly6(a, min(int(pp * ${NIS_PHASES}.0), ${NIS_PHASES - 1})) * w.z;
  }
  if (w.w > 0.0) {
    // 135 degrees
    float pb = 0.5 * (fr.x + fr.y);
    float t[7];
    t[1] = mix(P[3 * 6 + 1], P[4 * 6 + 2], pb);
    t[3] = mix(P[2 * 6 + 2], P[3 * 6 + 3], pb);
    t[5] = mix(P[1 * 6 + 3], P[2 * 6 + 4], pb);
    pb -= 0.5;
    bool pos = pb >= 0.0;
    float q0 = pos ? P[5 * 6 + 2] : P[3 * 6 + 0];
    float q1 = pos ? P[4 * 6 + 3] : P[2 * 6 + 1];
    float q2 = pos ? P[3 * 6 + 4] : P[1 * 6 + 2];
    float q3 = pos ? P[2 * 6 + 5] : P[0 * 6 + 3];
    t[0] = mix(P[4 * 6 + 1], q0, abs(pb));
    t[2] = mix(P[3 * 6 + 2], q1, abs(pb));
    t[4] = mix(P[2 * 6 + 3], q2, abs(pb));
    t[6] = mix(P[1 * 6 + 4], q3, abs(pb));
    float pp = 1.0 + (fr.x - fr.y);
    if (pp >= 1.0) {
      for (int i = 0; i < 6; ++i) a[i] = t[i + 1];
      pp -= 1.0;
    } else {
      for (int i = 0; i < 6; ++i) a[i] = t[i];
    }
    f += evalPoly6(a, min(int(pp * ${NIS_PHASES}.0), ${NIS_PHASES - 1})) * w.w;
  }
  return f;
}

void main() {
  // the output pixel, rows from the top, and the input position it samples
  vec2 dst = vec2(floor(gl_FragCoord.x), outSize.y - 1.0 - floor(gl_FragCoord.y));
  vec2 src = (dst + 0.5) * (inSize / outSize) - 0.5;
  vec2 fl = floor(src);
  vec2 fr = src - fl;
  ivec2 fi = ivec2(fl);
  ivec2 ph = min(ivec2(fr * ${NIS_PHASES}.0), ivec2(${NIS_PHASES - 1}));
  for (int i = 0; i < 6; ++i) {
    for (int j = 0; j < 6; ++j) P[i * 6 + j] = lumaAt(fi.x - 2 + j, fi.y - 2 + i);
  }
  // the edge map of the 2×2 texels round the sample, interpolated to it
  vec4 e00 = edgeMap(P[7], P[8], P[9], P[13], P[14], P[15], P[19], P[20], P[21]);
  vec4 e01 = edgeMap(P[8], P[9], P[10], P[14], P[15], P[16], P[20], P[21], P[22]);
  vec4 e10 = edgeMap(P[13], P[14], P[15], P[19], P[20], P[21], P[25], P[26], P[27]);
  vec4 e11 = edgeMap(P[14], P[15], P[16], P[20], P[21], P[22], P[26], P[27], P[28]);
  vec4 w = mix(mix(e00, e01, fr.x), mix(e10, e11, fr.x), fr.y);
  float baseWeight = 1.0 - w.x - w.y - w.z - w.w;
  // the new luma: the plain scaler and the directional ones, weighted
  float opY = filterNormal(ph.x, ph.y) * baseWeight + addDirFilters(fr, ph.x, ph.y, w);
  // the colour comes from a bilinear tap, and takes the luma's change
  vec2 uv = vec2((src.x + 0.5) / inSize.x, 1.0 - (src.y + 0.5) / inSize.y);
  vec3 op = texture(tex, uv).rgb;
  op += opY - getY(op);
  fragColor = vec4(clamp(op, 0.0, 1.0), 1.0);
}
`;

/** NVSharpen: the picture in `tex` (outSize pixels, at the display's size) sharpened in place. */
export const NIS_SHARPEN_FRAGMENT = /* glsl */ `${COMMON}
// the 5×5 luma window around the pixel, row (from the top) * 5 + column
float P[25];

float calcLTIFast(float y0, float y1, float y2, float y3, float y4) {
  float aMin = min(min(y0, y1), y2);
  float aMax = max(max(y0, y1), y2);
  float bMin = min(min(y2, y3), y4);
  float bMax = max(max(y2, y3), y4);
  float aCont = aMax - aMin;
  float bCont = bMax - bMin;
  float contRatio = max(aCont, bCont) / (min(aCont, bCont) + kEps);
  return (1.0 - clamp((contRatio - kMinContrastRatio) * kRatioNorm, 0.0, 1.0)) * kContrastBoost;
}

float evalUSM(float y0, float y1, float y2, float y3, float y4, float strength, float limit) {
  float yUsm = -0.6001 * y1 + 1.2002 * y2 - 0.6001 * y3;
  yUsm *= strength;
  yUsm = min(limit, max(-limit, yUsm));
  yUsm *= calcLTIFast(y0, y1, y2, y3, y4);
  return yUsm;
}

// the unsharp mask along each of the four directions
vec4 getDirUSM() {
  float c = P[12];
  float scaleY = 1.0 - clamp((c - kSharpStartY) * kSharpScaleY, 0.0, 1.0);
  float strength = scaleY * kSharpStrengthScale + kSharpStrengthMin;
  float limit = (scaleY * kSharpLimitScale + kSharpLimitMin) * c;
  vec4 r;
  r.x = evalUSM(P[2], P[7], P[12], P[17], P[22], strength, limit);
  r.y = evalUSM(P[10], P[11], P[12], P[13], P[14], strength, limit);
  r.z = evalUSM(P[6], mix(P[11], P[7], 0.5), P[12], mix(P[17], P[13], 0.5), P[18], strength, limit);
  r.w = evalUSM(P[16], mix(P[17], P[11], 0.5), P[12], mix(P[13], P[7], 0.5), P[8], strength, limit);
  return r;
}

void main() {
  ivec2 dst = ivec2(int(gl_FragCoord.x), int(outSize.y) - 1 - int(gl_FragCoord.y));
  for (int i = 0; i < 5; ++i) {
    for (int j = 0; j < 5; ++j) P[i * 5 + j] = lumaAt(dst.x - 2 + j, dst.y - 2 + i);
  }
  vec4 dirUSM = getDirUSM();
  vec4 w = edgeMap(P[6], P[7], P[8], P[11], P[12], P[13], P[16], P[17], P[18]);
  float usmY = dot(dirUSM, w);
  vec3 op = texelFetch(tex, ivec2(gl_FragCoord.xy), 0).rgb;
  fragColor = vec4(clamp(op + usmY, 0.0, 1.0), 1.0);
}
`;
