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
    g.addColorStop(0, 'rgba(20,30,60,0.55)');
    g.addColorStop(0.55, 'rgba(20,30,60,0.22)');
    g.addColorStop(1, 'rgba(20,30,60,0)');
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
    ctx.fillStyle = 'rgba(20,30,60,0.42)';
    roundRect(ctx, 14, 12, 100, 40, 14);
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
