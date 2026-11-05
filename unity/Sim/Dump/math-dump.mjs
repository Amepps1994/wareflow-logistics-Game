// Sample inputs and Node's results for the maths functions the simulation uses, for the C# port's JsMath tests.
// node unity/Sim/Dump/math-dump.mjs <out.json>   (writes .json, gzip it for the fixtures)
import { writeFileSync } from 'node:fs';
let t = 777;
const rnd = () => { t = (t + 0x6d2b79f5) | 0; let r = Math.imul(t ^ (t >>> 15), t | 1); r ^= r + Math.imul(r ^ (r >>> 7), r | 61); return ((r ^ (r >>> 14)) >>> 0) / 4294967296; };
const out = { sin: [], cos: [], atan2: [], exp: [], hypot: [], hypot3: [], round: [] };
for (let i = 0; i < 4000; i++) {
  const a = i < 2000 ? (rnd() - 0.5) * 8 : (rnd() - 0.5) * 2000;
  out.sin.push([a, Math.sin(a)]); out.cos.push([a, Math.cos(a)]);
  const b = (rnd() - 0.5) * 200, c = (rnd() - 0.5) * (i % 3 ? 200 : 1e-3);
  out.atan2.push([b, c, Math.atan2(b, c)]);
  const e = -rnd() * 40 + (i % 5 === 0 ? 5 : 0); out.exp.push([e, Math.exp(e)]);
  out.hypot.push([b, c, Math.hypot(b, c)]);
  const d = (rnd() - 0.5) * 9; out.hypot3.push([b, d, c, Math.hypot(b, d, c)]);
  const r = (rnd() - 0.5) * 1000 + (i % 7 === 0 ? 0.5 : 0); out.round.push([r, Math.round(r)]);
}
for (const v of [0, -0, 1, -1, Math.PI, -Math.PI, Math.PI / 2, Math.PI / 4, 1e-9, 0.5, 2.5, -2.5, 0.49999999999999994]) {
  out.sin.push([v, Math.sin(v)]); out.cos.push([v, Math.cos(v)]); out.round.push([v, Math.round(v)]); out.exp.push([v, Math.exp(v)]);
  out.atan2.push([v, 1, Math.atan2(v, 1)]); out.atan2.push([v, -1, Math.atan2(v, -1)]); out.atan2.push([1, v, Math.atan2(1, v)]);
}
// JSON has no -0: write it as the string '-0' so the sign survives
writeFileSync(process.argv[2], JSON.stringify(out, (k, v) => (Object.is(v, -0) ? '-0' : v)));
