/** Runtime-generated canvas textures: signage, decals, door slats, shadows. */
import * as THREE from 'three';

export const FONT = '"Barlow", "Barlow Semi Condensed", "Segoe UI", system-ui, -apple-system, sans-serif';

export async function waitForFonts(timeoutMs = 1500): Promise<void> {
  const fonts = (globalThis.document as Document | undefined)?.fonts;
  if (!fonts) return;
  try {
    await Promise.race([
      Promise.all([fonts.load(`700 48px ${FONT}`), fonts.load(`600 48px ${FONT}`), fonts.load(`800 48px ${FONT}`)]),
      new Promise((r) => setTimeout(r, timeoutMs)),
    ]);
  } catch {
    /* ignore */
  }
}

function canvas(w: number, h: number): [HTMLCanvasElement, CanvasRenderingContext2D] {
  const c = document.createElement('canvas');
  c.width = w;
  c.height = h;
  const ctx = c.getContext('2d')!;
  return [c, ctx];
}

function toTexture(c: HTMLCanvasElement, opts: { repeat?: boolean; aniso?: number } = {}): THREE.CanvasTexture {
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  t.anisotropy = opts.aniso ?? 4;
  if (opts.repeat) {
    t.wrapS = THREE.RepeatWrapping;
    t.wrapT = THREE.RepeatWrapping;
  }
  t.needsUpdate = true;
  return t;
}

const cache = new Map<string, THREE.Texture>();
function cached(key: string, make: () => THREE.Texture): THREE.Texture {
  let t = cache.get(key);
  if (!t) {
    t = make();
    cache.set(key, t);
  }
  return t;
}

function roundRect(ctx: CanvasRenderingContext2D, x: number, y: number, w: number, h: number, r: number) {
  ctx.beginPath();
  ctx.moveTo(x + r, y);
  ctx.arcTo(x + w, y, x + w, y + h, r);
  ctx.arcTo(x + w, y + h, x, y + h, r);
  ctx.arcTo(x, y + h, x, y, r);
  ctx.arcTo(x, y, x + w, y, r);
  ctx.closePath();
}

/** Painted floor number (white, transparent background). */
export function floorNumber(text: string, color = '#ffffff'): THREE.Texture {
  return cached(`floor:${text}:${color}`, () => {
    const [c, ctx] = canvas(256, 256);
    ctx.fillStyle = color;
    ctx.font = `800 190px ${FONT}`;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.fillText(text, 128, 140);
    return toTexture(c);
  });
}

/** A word painted on the floor ("INBOUND", "SORTATION"), four times as wide as it is tall. */
export function floorText(text: string, color = '#ffffff'): THREE.Texture {
  return cached(`floortext:${text}:${color}`, () => {
    const [c, ctx] = canvas(1024, 256);
    ctx.fillStyle = color;
    ctx.font = `800 150px ${FONT}`;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.fillText(text, 512, 138);
    return toTexture(c);
  });
}

/** A plate beside a dock's number saying what the door is for: "GOODS IN" (green) or "GOODS OUT" (blue). */
export function dockModePlate(text: string, color: string): THREE.Texture {
  return cached(`modeplate:${text}:${color}`, () => {
    const [c, ctx] = canvas(512, 128);
    ctx.fillStyle = color;
    roundRect(ctx, 4, 4, 504, 120, 18);
    ctx.fill();
    ctx.fillStyle = '#ffffff';
    ctx.font = `800 62px ${FONT}`;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.fillText(text, 256, 70);
    return toTexture(c);
  });
}

/** Dark navy dock number plate "01". */
export function dockPlate(n: number): THREE.Texture {
  return cached(`plate:${n}`, () => {
    const [c, ctx] = canvas(256, 128);
    ctx.fillStyle = '#18307e';
    roundRect(ctx, 4, 4, 248, 120, 18);
    ctx.fill();
    ctx.fillStyle = '#ffffff';
    ctx.font = `800 84px ${FONT}`;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.fillText(String(n).padStart(2, '0'), 128, 70);
    return toTexture(c);
  });
}

/**
 * The chute numbers of a sorter's put-to-light displays, `n` of them side by side in one strip (white on the display's
 * black): a display shows number k from u = k / n to (k + 1) / n, so every chute's board shares one texture.
 */
export function chuteNumbers(n: number): THREE.Texture {
  return cached(`chutes:${n}`, () => {
    const cell = 96;
    const [c, ctx] = canvas(cell * n, 64);
    ctx.fillStyle = '#14181f';
    ctx.fillRect(0, 0, cell * n, 64);
    ctx.fillStyle = '#ffffff';
    ctx.font = `800 46px ${FONT}`;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    for (let k = 0; k < n; k++) ctx.fillText(String(k + 1), cell * k + cell / 2, 35);
    return toTexture(c);
  });
}

/** Warehouse wall sign. */
export function wallSign(title: string, subtitle: string): THREE.Texture {
  return cached(`sign:${title}:${subtitle}`, () => {
    const [c, ctx] = canvas(1024, 256);
    ctx.fillStyle = '#ffffff';
    roundRect(ctx, 8, 8, 1008, 240, 28);
    ctx.fill();
    // logo cube
    const cx = 120;
    const cy = 128;
    ctx.fillStyle = '#a9c0ff';
    ctx.beginPath();
    ctx.moveTo(cx, cy - 70);
    ctx.lineTo(cx + 62, cy - 34);
    ctx.lineTo(cx, cy + 2);
    ctx.lineTo(cx - 62, cy - 34);
    ctx.closePath();
    ctx.fill();
    ctx.fillStyle = '#2554e8';
    ctx.beginPath();
    ctx.moveTo(cx - 62, cy - 34);
    ctx.lineTo(cx, cy + 2);
    ctx.lineTo(cx, cy + 74);
    ctx.lineTo(cx - 62, cy + 38);
    ctx.closePath();
    ctx.fill();
    ctx.fillStyle = '#1a3cb0';
    ctx.beginPath();
    ctx.moveTo(cx + 62, cy - 34);
    ctx.lineTo(cx, cy + 2);
    ctx.lineTo(cx, cy + 74);
    ctx.lineTo(cx + 62, cy + 38);
    ctx.closePath();
    ctx.fill();
    ctx.fillStyle = '#16244f';
    ctx.font = `800 104px ${FONT}`;
    ctx.textBaseline = 'alphabetic';
    ctx.fillText(title, 220, 132);
    ctx.fillStyle = '#5b6785';
    ctx.font = `600 50px ${FONT}`;
    ctx.fillText(subtitle, 224, 200);
    return toTexture(c, { aniso: 8 });
  });
}

/** Roll-up door slats (tileable vertically). */
export function doorSlats(): THREE.Texture {
  return cached('door', () => {
    const [c, ctx] = canvas(64, 128);
    ctx.fillStyle = '#e4e9f1';
    ctx.fillRect(0, 0, 64, 128);
    for (let y = 0; y < 128; y += 16) {
      ctx.fillStyle = '#c4ccd8';
      ctx.fillRect(0, y, 64, 2);
      ctx.fillStyle = '#f4f6fa';
      ctx.fillRect(0, y + 2, 64, 2);
    }
    return toTexture(c, { repeat: true });
  });
}

/** Corrugated cladding ribs, tileable horizontally. White so it can be tinted. */
export function claddingRibs(): THREE.Texture {
  return cached('ribs', () => {
    const [c, ctx] = canvas(64, 16);
    ctx.fillStyle = '#ffffff';
    ctx.fillRect(0, 0, 64, 16);
    ctx.fillStyle = '#dfe6f7';
    ctx.fillRect(0, 0, 10, 16);
    ctx.fillStyle = '#eef2fb';
    ctx.fillRect(10, 0, 4, 16);
    ctx.fillStyle = '#d2dbf2';
    ctx.fillRect(32, 0, 10, 16);
    ctx.fillStyle = '#eef2fb';
    ctx.fillRect(42, 0, 4, 16);
    return toTexture(c, { repeat: true });
  });
}

/** Soft round contact shadow. */
export function blobShadow(): THREE.Texture {
  return cached('blob', () => {
    const [c, ctx] = canvas(128, 128);
    const g = ctx.createRadialGradient(64, 64, 6, 64, 64, 62);
    g.addColorStop(0, 'rgba(22,24,28,0.55)');
    g.addColorStop(0.55, 'rgba(22,24,28,0.22)');
    g.addColorStop(1, 'rgba(22,24,28,0)');
    ctx.fillStyle = g;
    ctx.fillRect(0, 0, 128, 128);
    const t = toTexture(c);
    t.colorSpace = THREE.NoColorSpace;
    return t;
  });
}

/** Rounded-rectangle soft shadow for long vehicles (stretched). */
export function rectShadow(): THREE.Texture {
  return cached('rectblob', () => {
    const [c, ctx] = canvas(128, 64);
    ctx.filter = 'blur(7px)';
    ctx.fillStyle = 'rgba(22,24,28,0.42)';
    roundRect(ctx, 14, 12, 100, 40, 14);
    ctx.fill();
    const t = toTexture(c);
    t.colorSpace = THREE.NoColorSpace;
    return t;
  });
}

/**
 * The soft shade on the floor or a rack's deck right under a pallet (its footprint, 1.2 by 1.0 m, in the middle of
 * the texture with a little to spare all round): darkest where the boards stand, fading out just past them.
 */
export function palletShadow(): THREE.Texture {
  return cached('palletshadow', () => {
    const [c, ctx] = canvas(128, 128);
    ctx.filter = 'blur(6px)';
    ctx.fillStyle = 'rgba(20,22,26,0.5)';
    roundRect(ctx, 20, 24, 88, 80, 8);
    ctx.fill();
    const t = toTexture(c);
    t.colorSpace = THREE.NoColorSpace;
    return t;
  });
}

/** Trailer side decal for a carrier: name and accent swoosh on transparent. */
export function carrierDecal(name: string, accent: string): THREE.Texture {
  return cached(`decal:${name}`, () => {
    const [c, ctx] = canvas(1024, 256);
    ctx.clearRect(0, 0, 1024, 256);
    // swoosh band
    ctx.fillStyle = accent;
    ctx.beginPath();
    ctx.moveTo(0, 196);
    ctx.bezierCurveTo(260, 168, 520, 214, 1024, 150);
    ctx.lineTo(1024, 256);
    ctx.lineTo(0, 256);
    ctx.closePath();
    ctx.fill();
    // logo mark
    ctx.fillStyle = accent;
    ctx.beginPath();
    ctx.moveTo(70, 60);
    ctx.lineTo(118, 34);
    ctx.lineTo(166, 60);
    ctx.lineTo(118, 86);
    ctx.closePath();
    ctx.fill();
    ctx.globalAlpha = 0.65;
    ctx.beginPath();
    ctx.moveTo(70, 72);
    ctx.lineTo(118, 98);
    ctx.lineTo(118, 140);
    ctx.lineTo(70, 114);
    ctx.closePath();
    ctx.fill();
    ctx.globalAlpha = 1;
    ctx.fillStyle = '#1b2440';
    ctx.font = `800 92px ${FONT}`;
    ctx.textBaseline = 'middle';
    ctx.fillText(name, 196, 92);
    return toTexture(c, { aniso: 8 });
  });
}

/** Painted parking bay for the yard tractor: yellow outline, hatched nose and "YT-1". */
export function tractorBayTexture(): THREE.Texture {
  return cached('tractorBay', () => {
    const [c, ctx] = canvas(256, 512);
    ctx.clearRect(0, 0, 256, 512);
    ctx.strokeStyle = '#f2c230';
    ctx.lineWidth = 14;
    ctx.strokeRect(10, 10, 236, 492);
    // hatched stop band at the top (the nose end)
    ctx.save();
    ctx.beginPath();
    ctx.rect(10, 10, 236, 70);
    ctx.clip();
    ctx.lineWidth = 12;
    for (let x = -80; x < 300; x += 34) {
      ctx.beginPath();
      ctx.moveTo(x, 10);
      ctx.lineTo(x + 70, 80);
      ctx.stroke();
    }
    ctx.restore();
    ctx.fillStyle = '#f2c230';
    ctx.font = `800 76px ${FONT}`;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.save();
    ctx.translate(128, 300);
    ctx.fillText('YT-1', 0, 0);
    ctx.restore();
    return toTexture(c, { aniso: 8 });
  });
}

/** Painted ground arrow. */
export function arrowTexture(): THREE.Texture {
  return cached('arrow', () => {
    const [c, ctx] = canvas(128, 256);
    ctx.fillStyle = '#ffffff';
    ctx.beginPath();
    ctx.moveTo(64, 10);
    ctx.lineTo(118, 90);
    ctx.lineTo(82, 90);
    ctx.lineTo(82, 246);
    ctx.lineTo(46, 246);
    ctx.lineTo(46, 90);
    ctx.lineTo(10, 90);
    ctx.closePath();
    ctx.fill();
    return toTexture(c);
  });
}

/** Map pin sprite (teardrop with white dot). */
export function pinTexture(color: string): THREE.Texture {
  return cached(`pin:${color}`, () => {
    const [c, ctx] = canvas(128, 160);
    ctx.fillStyle = 'rgba(0,0,0,0)';
    ctx.fillRect(0, 0, 128, 160);
    ctx.fillStyle = color;
    ctx.beginPath();
    ctx.arc(64, 58, 46, Math.PI * 0.82, Math.PI * 2.18);
    ctx.lineTo(64, 152);
    ctx.closePath();
    ctx.fill();
    ctx.fillStyle = '#ffffff';
    ctx.beginPath();
    ctx.arc(64, 58, 18, 0, Math.PI * 2);
    ctx.fill();
    return toTexture(c);
  });
}

/** Radial glow used under selected objects and targets. */
export function ringTexture(): THREE.Texture {
  return cached('ring', () => {
    const [c, ctx] = canvas(256, 256);
    const g = ctx.createRadialGradient(128, 128, 60, 128, 128, 126);
    g.addColorStop(0, 'rgba(255,255,255,0)');
    g.addColorStop(0.7, 'rgba(255,255,255,0.55)');
    g.addColorStop(0.86, 'rgba(255,255,255,1)');
    g.addColorStop(1, 'rgba(255,255,255,0)');
    ctx.fillStyle = g;
    ctx.fillRect(0, 0, 256, 256);
    const t = toTexture(c);
    t.colorSpace = THREE.NoColorSpace;
    return t;
  });
}

/** Window grid for office and city blocks (tileable). */
export function windowGrid(): THREE.Texture {
  return cached('windows', () => {
    const [c, ctx] = canvas(64, 64);
    ctx.fillStyle = '#ffffff';
    ctx.fillRect(0, 0, 64, 64);
    ctx.fillStyle = '#9fb6ee';
    ctx.fillRect(10, 14, 44, 30);
    ctx.fillStyle = '#c3d3f6';
    ctx.fillRect(10, 14, 44, 8);
    return toTexture(c, { repeat: true });
  });
}

function seeded(seed: number): () => number {
  let s = seed;
  return () => {
    s = (s * 1664525 + 1013904223) % 4294967296;
    return s / 4294967296;
  };
}

/** Soft blots on a tileable canvas: each drawn at every wrap so the edges join up. */
function blots(ctx: CanvasRenderingContext2D, n: number, size: number, r: () => number, rgb: string, alpha: [number, number], radius: [number, number]): void {
  for (let k = 0; k < n; k++) {
    const x = r() * size;
    const y = r() * size;
    const rad = radius[0] + r() * (radius[1] - radius[0]);
    const a = alpha[0] + r() * (alpha[1] - alpha[0]);
    for (const ox of [-size, 0, size])
      for (const oy of [-size, 0, size]) {
        const g = ctx.createRadialGradient(x + ox, y + oy, 0, x + ox, y + oy, rad);
        g.addColorStop(0, `rgba(${rgb},${a})`);
        g.addColorStop(1, `rgba(${rgb},0)`);
        ctx.fillStyle = g;
        ctx.fillRect(x + ox - rad, y + oy - rad, rad * 2, rad * 2);
      }
  }
}

/** Fine per-pixel grain of ±`amount` (0–255 scale). */
function grain(ctx: CanvasRenderingContext2D, size: number, r: () => number, amount: number): void {
  const img = ctx.getImageData(0, 0, size, size);
  const d = img.data;
  for (let i = 0; i < d.length; i += 4) {
    const v = (r() - 0.5) * 2 * amount;
    d[i] = d[i]! + v;
    d[i + 1] = d[i + 1]! + v;
    d[i + 2] = d[i + 2]! + v;
  }
  ctx.putImageData(img, 0, 0);
}

/**
 * Concrete paving, near white so it only shades the colour underneath: a few
 * tonal differences between slabs, faint stains, fine grain and the saw-cut
 * joints between slabs. Covers two by two slabs; tiles.
 */
export function concreteTexture(): THREE.Texture {
  return cached('concrete', () => {
    const N = 512;
    const [c, ctx] = canvas(N, N);
    const r = seeded(11);
    ctx.fillStyle = '#ffffff';
    ctx.fillRect(0, 0, N, N);
    for (let i = 0; i < 2; i++)
      for (let j = 0; j < 2; j++) {
        ctx.fillStyle = `rgba(58,58,54,${0.01 + r() * 0.03})`;
        ctx.fillRect(i * 256, j * 256, 256, 256);
      }
    blots(ctx, 14, N, r, '58,58,54', [0.012, 0.03], [50, 120]);
    grain(ctx, N, r, 5);
    // joints: a dark cut with a light edge
    for (const p of [0, 256]) {
      ctx.fillStyle = 'rgba(44,44,40,0.22)';
      ctx.fillRect(p, 0, 2, N);
      ctx.fillRect(0, p, N, 2);
      ctx.fillStyle = 'rgba(255,255,255,0.45)';
      ctx.fillRect(p + 2, 0, 1, N);
      ctx.fillRect(0, p + 2, N, 1);
    }
    return toTexture(c, { repeat: true, aniso: 8 });
  });
}

/** Ground grain for asphalt, verges and open ground: broad mottling and fine noise, no joints. Tiles. */
export function grainTexture(): THREE.Texture {
  return cached('grain', () => {
    const N = 256;
    const [c, ctx] = canvas(N, N);
    const r = seeded(29);
    ctx.fillStyle = '#ffffff';
    ctx.fillRect(0, 0, N, N);
    blots(ctx, 6, N, r, '52,52,50', [0.01, 0.03], [50, 110]);
    grain(ctx, N, r, 6);
    return toTexture(c, { repeat: true, aniso: 8 });
  });
}

/**
 * The wear in a dock bay, laid over the concrete in front of a door: the twin tyre tracks of trailers backed up to
 * it, darkest where they stop by the bumpers, with an oil stain or two. Transparent (dark on nothing); the door is
 * at the top of the texture.
 */
export function tyreMarksTexture(): THREE.Texture {
  return cached('tyremarks', () => {
    const W = 128;
    const H = 512;
    const [c, ctx] = canvas(W, H);
    const r = seeded(53);
    ctx.clearRect(0, 0, W, H);
    // the dual wheels' tracks, either side of the middle, fading away from the door
    ctx.filter = 'blur(5px)';
    for (const x of [30, 98]) {
      const g = ctx.createLinearGradient(0, 0, 0, H);
      g.addColorStop(0, 'rgba(24,24,24,0.30)');
      g.addColorStop(0.35, 'rgba(24,24,24,0.16)');
      g.addColorStop(1, 'rgba(24,24,24,0)');
      ctx.fillStyle = g;
      ctx.fillRect(x - 11, 8, 22, H - 16);
    }
    // oil and grime where the tractors stand, near the door
    for (let k = 0; k < 4; k++) {
      const x = 40 + r() * 48;
      const y = 40 + r() * 140;
      const rad = 10 + r() * 16;
      const g = ctx.createRadialGradient(x, y, 0, x, y, rad);
      g.addColorStop(0, `rgba(20,20,18,${0.16 + r() * 0.12})`);
      g.addColorStop(1, 'rgba(20,20,18,0)');
      ctx.fillStyle = g;
      ctx.fillRect(x - rad, y - rad, rad * 2, rad * 2);
    }
    const t = toTexture(c, { aniso: 8 });
    return t;
  });
}

/**
 * Wear on a warehouse floor where forklifts turn and pull up: soft grime in the middle and the faint arcs of tyres
 * scrubbing round as they turn on the spot. Transparent (dark on nothing), laid as a decal at lane mouths, inside the
 * dock doors and at the chargers; neutral grey, so it reads by day and under the night lights alike.
 */
export function floorWearTexture(): THREE.Texture {
  return cached('floorwear', () => {
    const N = 256;
    const [c, ctx] = canvas(N, N);
    const r = seeded(71);
    ctx.clearRect(0, 0, N, N);
    ctx.filter = 'blur(6px)';
    for (let k = 0; k < 4; k++) {
      const x = 80 + r() * 96;
      const y = 80 + r() * 96;
      const rad = 34 + r() * 40;
      const g = ctx.createRadialGradient(x, y, 0, x, y, rad);
      g.addColorStop(0, `rgba(34,34,32,${0.07 + r() * 0.06})`);
      g.addColorStop(1, 'rgba(34,34,32,0)');
      ctx.fillStyle = g;
      ctx.fillRect(x - rad, y - rad, rad * 2, rad * 2);
    }
    // tyre scrub: a few broad, faint arcs off the middle where a forklift pivots (soft, and not round one centre,
    // or they read as a target painted on the floor)
    ctx.filter = 'blur(5px)';
    ctx.lineCap = 'round';
    for (let k = 0; k < 4; k++) {
      const rad = 46 + r() * 50;
      const a0 = r() * Math.PI * 2;
      ctx.strokeStyle = `rgba(26,26,24,${0.03 + r() * 0.03})`;
      ctx.lineWidth = 9 + r() * 8;
      ctx.beginPath();
      ctx.arc(N / 2 + (r() - 0.5) * 90, N / 2 + (r() - 0.5) * 90, rad, a0, a0 + 0.5 + r() * 0.8);
      ctx.stroke();
    }
    // fade to nothing at the edges, so no square shows
    ctx.filter = 'none';
    ctx.globalCompositeOperation = 'destination-in';
    const edge = ctx.createRadialGradient(N / 2, N / 2, N * 0.3, N / 2, N / 2, N * 0.5);
    edge.addColorStop(0, 'rgba(0,0,0,1)');
    edge.addColorStop(1, 'rgba(0,0,0,0)');
    ctx.fillStyle = edge;
    ctx.fillRect(0, 0, N, N);
    ctx.globalCompositeOperation = 'source-over';
    return toTexture(c, { aniso: 4 });
  });
}

/**
 * The worn lane inside a dock door, where forklifts drive straight in and out of the trailer: two faint tracks, a
 * touch darker by the door (the top of the texture), with the scuff of the leveller's edge. Transparent.
 */
export function doorTracksTexture(): THREE.Texture {
  return cached('doortracks', () => {
    const W = 64;
    const H = 128;
    const [c, ctx] = canvas(W, H);
    ctx.clearRect(0, 0, W, H);
    ctx.filter = 'blur(3px)';
    for (const x of [18, 46]) {
      const g = ctx.createLinearGradient(0, 0, 0, H);
      g.addColorStop(0, 'rgba(28,28,26,0.16)');
      g.addColorStop(0.6, 'rgba(28,28,26,0.07)');
      g.addColorStop(1, 'rgba(28,28,26,0)');
      ctx.fillStyle = g;
      ctx.fillRect(x - 6, 4, 12, H - 8);
    }
    const lip = ctx.createLinearGradient(0, 0, 0, 18);
    lip.addColorStop(0, 'rgba(28,28,26,0.14)');
    lip.addColorStop(1, 'rgba(28,28,26,0)');
    ctx.fillStyle = lip;
    ctx.fillRect(6, 0, W - 12, 18);
    return toTexture(c, { aniso: 4 });
  });
}

/**
 * Slow changes of tone across a whole warehouse floor, so the sealed concrete does not read as one even sheet: very
 * faint darker and lighter patches. Transparent; stretched once over the floor (no repeat to give it away).
 */
export function floorToneTexture(): THREE.Texture {
  return cached('floortone', () => {
    const N = 256;
    const [c, ctx] = canvas(N, N);
    const r = seeded(83);
    ctx.clearRect(0, 0, N, N);
    ctx.filter = 'blur(10px)';
    for (let k = 0; k < 26; k++) {
      const x = r() * N;
      const y = r() * N;
      const rad = 18 + r() * 46;
      const light = r() < 0.35;
      const g = ctx.createRadialGradient(x, y, 0, x, y, rad);
      g.addColorStop(0, light ? `rgba(255,255,252,${0.05 + r() * 0.05})` : `rgba(40,40,38,${0.035 + r() * 0.04})`);
      g.addColorStop(1, light ? 'rgba(255,255,252,0)' : 'rgba(40,40,38,0)');
      ctx.fillStyle = g;
      ctx.fillRect(x - rad, y - rad, rad * 2, rad * 2);
    }
    return toTexture(c, { aniso: 2 });
  });
}

/**
 * Where wheels run on a yard lane, laid along it: a soft dark band with the faint grain of rubber polish, a little
 * uneven along its length. Transparent (dark on nothing); the length runs along the texture's v.
 */
export function wheelPathTexture(): THREE.Texture {
  return cached('wheelpath', () => {
    const W = 32;
    const H = 256;
    const [c, ctx] = canvas(W, H);
    const r = seeded(97);
    ctx.clearRect(0, 0, W, H);
    ctx.filter = 'blur(3px)';
    for (let y = 0; y < H; y += 16) {
      const a = 0.11 + r() * 0.08;
      const g = ctx.createLinearGradient(0, 0, W, 0);
      g.addColorStop(0, 'rgba(26,26,24,0)');
      g.addColorStop(0.5, `rgba(26,26,24,${a})`);
      g.addColorStop(1, 'rgba(26,26,24,0)');
      ctx.fillStyle = g;
      ctx.fillRect(2, y, W - 4, 18);
    }
    // the ends fade, so a strip has no hard start
    ctx.filter = 'none';
    ctx.globalCompositeOperation = 'destination-in';
    const along = ctx.createLinearGradient(0, 0, 0, H);
    along.addColorStop(0, 'rgba(0,0,0,0)');
    along.addColorStop(0.12, 'rgba(0,0,0,1)');
    along.addColorStop(0.88, 'rgba(0,0,0,1)');
    along.addColorStop(1, 'rgba(0,0,0,0)');
    ctx.fillStyle = along;
    ctx.fillRect(0, 0, W, H);
    ctx.globalCompositeOperation = 'source-over';
    return toTexture(c, { aniso: 4 });
  });
}

/**
 * A patch of newer asphalt let into a lane where it was dug up: a slightly darker, finer surface with the bitumen
 * seal round its edge. Transparent outside the patch.
 */
export function patchTexture(): THREE.Texture {
  return cached('patch', () => {
    const N = 128;
    const [c, ctx] = canvas(N, N);
    const r = seeded(113);
    ctx.clearRect(0, 0, N, N);
    ctx.fillStyle = 'rgba(40,42,44,0.13)';
    ctx.fillRect(10, 10, N - 20, N - 20);
    for (let k = 0; k < 160; k++) {
      ctx.fillStyle = `rgba(30,30,30,${0.04 + r() * 0.06})`;
      ctx.fillRect(10 + r() * (N - 22), 10 + r() * (N - 22), 2, 2);
    }
    ctx.strokeStyle = 'rgba(18,18,18,0.32)';
    ctx.lineWidth = 3;
    ctx.strokeRect(10, 10, N - 20, N - 20);
    return toTexture(c, { aniso: 4 });
  });
}

/**
 * Standing water after rain: a few soft-edged puddles of different sizes run together, white on nothing (the
 * material gives them their colour and their sheen, and their strength with how wet the yard is: geo.ts).
 */
export function puddleTexture(): THREE.Texture {
  return cached('puddle', () => {
    const N = 256;
    const [c, ctx] = canvas(N, N);
    const r = seeded(131);
    ctx.clearRect(0, 0, N, N);
    // the damp ground round the water first, darker (the material's colour times this grey), its edge soft
    ctx.filter = 'blur(12px)';
    ctx.fillStyle = 'rgba(120,120,120,0.55)';
    ctx.beginPath();
    ctx.ellipse(N / 2, N / 2, N * 0.38, N * 0.27, 0.3, 0, Math.PI * 2);
    ctx.fill();
    // the water: a few shallow pools run together, lighter (they take the sky's sheen), their edges sharper
    ctx.filter = 'blur(3px)';
    for (let k = 0; k < 7; k++) {
      const x = N * (0.32 + r() * 0.36);
      const y = N * (0.34 + r() * 0.32);
      const g = ctx.createRadialGradient(x, y, 0, x, y, N * 0.16);
      g.addColorStop(0, 'rgba(255,255,255,0.95)');
      g.addColorStop(1, 'rgba(225,230,236,0.85)');
      ctx.fillStyle = g;
      ctx.beginPath();
      ctx.ellipse(x, y, N * (0.07 + r() * 0.12), N * (0.04 + r() * 0.07), r() * Math.PI, 0, Math.PI * 2);
      ctx.fill();
    }
    return toTexture(c, { aniso: 4 });
  });
}

/** Round pool of light, bright in the middle and fading to nothing (used with additive blending). */
export function glowTexture(): THREE.Texture {
  return cached('glow', () => {
    const [c, ctx] = canvas(128, 128);
    const g = ctx.createRadialGradient(64, 64, 0, 64, 64, 63);
    g.addColorStop(0, 'rgba(255,255,255,1)');
    g.addColorStop(0.35, 'rgba(255,255,255,0.55)');
    g.addColorStop(0.7, 'rgba(255,255,255,0.16)');
    g.addColorStop(1, 'rgba(255,255,255,0)');
    ctx.fillStyle = g;
    ctx.fillRect(0, 0, 128, 128);
    return toTexture(c);
  });
}

/** Headlight beam on the ground: widens and fades away from the lamp (the lamp at the left edge). */
export function beamTexture(): THREE.Texture {
  return cached('beam', () => {
    const W = 256;
    const H = 128;
    const [c, ctx] = canvas(W, H);
    const along = ctx.createLinearGradient(0, 0, W, 0);
    along.addColorStop(0, 'rgba(255,255,255,0.9)');
    along.addColorStop(0.45, 'rgba(255,255,255,0.45)');
    along.addColorStop(1, 'rgba(255,255,255,0)');
    ctx.fillStyle = along;
    ctx.filter = 'blur(6px)';
    ctx.beginPath();
    ctx.moveTo(4, H * 0.36);
    ctx.lineTo(W - 8, 8);
    ctx.lineTo(W - 8, H - 8);
    ctx.lineTo(4, H * 0.64);
    ctx.closePath();
    ctx.fill();
    return toTexture(c);
  });
}
