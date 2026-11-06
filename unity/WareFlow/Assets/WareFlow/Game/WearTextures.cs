using System;
using System.Collections.Generic;
using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// The floor's and the yard's wear, drawn in code as the original drew them on a canvas (`render/textures.ts`): soft
    /// grime where forklifts turn, the worn lane inside a dock door, slow changes of tone over a warehouse floor, wheel
    /// paths on the yard's lanes, patches of newer asphalt and standing water after rain. A small painter with the
    /// canvas's few operations they use (gradients, ellipses, arcs, a blur filter, destination-in), each texture made
    /// once.
    /// </summary>
    public static class WearTextures
    {
        /// <summary>A canvas: premultiplied RGBA in sRGB, (0, 0) at the top left, y down (written to the texture flipped, as three.js uploads a canvas).</summary>
        sealed class Canvas
        {
            public readonly int W, H;
            public readonly float[] r, g, b, a;

            public Canvas(int w, int h)
            {
                W = w;
                H = h;
                r = new float[w * h];
                g = new float[w * h];
                b = new float[w * h];
                a = new float[w * h];
            }

            /// <summary>Source-over a straight colour (0..255 rgb, 0..1 alpha) at pixel i.</summary>
            public void Over(int i, float cr, float cg, float cb, float ca)
            {
                if (ca <= 0) return;
                float k = 1 - ca;
                r[i] = cr / 255f * ca + r[i] * k;
                g[i] = cg / 255f * ca + g[i] * k;
                b[i] = cb / 255f * ca + b[i] * k;
                a[i] = ca + a[i] * k;
            }

            /// <summary>Paint each pixel whose centre is inside the rectangle with what `paint` gives there (x, y the centre).</summary>
            public void Fill(float x0, float y0, float w, float h, Func<float, float, Color> paint, Func<float, float, bool> inside = null)
            {
                int ix0 = Mathf.Max(0, Mathf.CeilToInt(x0 - 0.5f)), ix1 = Mathf.Min(W - 1, Mathf.FloorToInt(x0 + w - 0.5f));
                int iy0 = Mathf.Max(0, Mathf.CeilToInt(y0 - 0.5f)), iy1 = Mathf.Min(H - 1, Mathf.FloorToInt(y0 + h - 0.5f));
                for (int y = iy0; y <= iy1; y++)
                    for (int x = ix0; x <= ix1; x++)
                    {
                        float px = x + 0.5f, py = y + 0.5f;
                        if (inside != null && !inside(px, py)) continue;
                        var c = paint(px, py);
                        Over(y * W + x, c.r, c.g, c.b, c.a);
                    }
            }

            /// <summary>Source-over another canvas onto this one.</summary>
            public void Draw(Canvas src)
            {
                for (int i = 0; i < a.Length; i++)
                {
                    float k = 1 - src.a[i];
                    r[i] = src.r[i] + r[i] * k;
                    g[i] = src.g[i] + g[i] * k;
                    b[i] = src.b[i] + b[i] * k;
                    a[i] = src.a[i] + a[i] * k;
                }
            }

            /// <summary>The canvas's blur filter: a gaussian of standard deviation `sigma` px (transparent beyond the edges).</summary>
            public void Blur(float sigma)
            {
                int rad = Mathf.CeilToInt(sigma * 3);
                var k = new float[rad * 2 + 1];
                float sum = 0;
                for (int i = -rad; i <= rad; i++) sum += k[i + rad] = Mathf.Exp(-(i * i) / (2 * sigma * sigma));
                for (int i = 0; i < k.Length; i++) k[i] /= sum;
                foreach (var ch in new[] { r, g, b, a })
                {
                    var tmp = new float[ch.Length];
                    for (int y = 0; y < H; y++)
                        for (int x = 0; x < W; x++)
                        {
                            float s = 0;
                            for (int j = -rad; j <= rad; j++)
                            {
                                int xx = x + j;
                                if (xx >= 0 && xx < W) s += ch[y * W + xx] * k[j + rad];
                            }
                            tmp[y * W + x] = s;
                        }
                    for (int y = 0; y < H; y++)
                        for (int x = 0; x < W; x++)
                        {
                            float s = 0;
                            for (int j = -rad; j <= rad; j++)
                            {
                                int yy = y + j;
                                if (yy >= 0 && yy < H) s += tmp[yy * W + x] * k[j + rad];
                            }
                            ch[y * W + x] = s;
                        }
                }
            }

            /// <summary>Destination-in: keep what is drawn as much as `mask` (0..1 at each pixel centre) covers.</summary>
            public void Keep(Func<float, float, float> mask)
            {
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                    {
                        float m = mask(x + 0.5f, y + 0.5f);
                        int i = y * W + x;
                        r[i] *= m;
                        g[i] *= m;
                        b[i] *= m;
                        a[i] *= m;
                    }
            }

            /// <summary>Draw with the blur filter on: what `draw` paints goes on a layer of its own, blurred, then over this.</summary>
            public void Blurred(float sigma, Action<Canvas> draw)
            {
                var layer = new Canvas(W, H);
                draw(layer);
                layer.Blur(sigma);
                Draw(layer);
            }

            public Texture2D ToTexture(string name, int aniso, TextureWrapMode wrap = TextureWrapMode.Clamp)
            {
                var t = new Texture2D(W, H, TextureFormat.RGBA32, true, false) { name = name, wrapMode = wrap, filterMode = FilterMode.Trilinear, anisoLevel = aniso };
                var px = new Color32[W * H];
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                    {
                        int i = y * W + x;
                        float al = a[i];
                        // straight colour from premultiplied, the row flipped (the canvas's top is the texture's v = 1)
                        float inv = al > 1e-5f ? 1 / al : 0;
                        px[(H - 1 - y) * W + x] = new Color32((byte)Mathf.Clamp(Mathf.RoundToInt(r[i] * inv * 255), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(g[i] * inv * 255), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(b[i] * inv * 255), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(al * 255), 0, 255));
                    }
                t.SetPixels32(px);
                t.Apply(true, true);
                return t;
            }
        }

        /// <summary>The original's seeded generator for its textures (the same draws, so the same pictures).</summary>
        static Func<float> Seeded(long seed)
        {
            ulong s = (ulong)seed;
            return () =>
            {
                s = (s * 1664525UL + 1013904223UL) % 4294967296UL;
                return (float)(s / 4294967296.0);
            };
        }

        /// <summary>A gradient's colour at t (0..1) through its stops, each (offset, r, g, b, a).</summary>
        static Color Stops(float t, (float at, float r, float g, float b, float a)[] stops)
        {
            if (t <= stops[0].at) return new Color(stops[0].r, stops[0].g, stops[0].b, stops[0].a);
            for (int i = 1; i < stops.Length; i++)
            {
                if (t > stops[i].at) continue;
                var p = stops[i - 1];
                var q = stops[i];
                float k = (t - p.at) / Mathf.Max(1e-6f, q.at - p.at);
                return new Color(Mathf.Lerp(p.r, q.r, k), Mathf.Lerp(p.g, q.g, k), Mathf.Lerp(p.b, q.b, k), Mathf.Lerp(p.a, q.a, k));
            }
            var l = stops[stops.Length - 1];
            return new Color(l.r, l.g, l.b, l.a);
        }

        static Func<float, float, Color> Radial(float cx, float cy, float rad, params (float, float, float, float, float)[] stops) =>
            (x, y) => Stops(Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / rad, stops);

        static Func<float, float, Color> Linear(float x0, float y0, float x1, float y1, params (float, float, float, float, float)[] stops)
        {
            float dx = x1 - x0, dy = y1 - y0, len2 = Mathf.Max(1e-6f, dx * dx + dy * dy);
            return (x, y) => Stops(Mathf.Clamp01(((x - x0) * dx + (y - y0) * dy) / len2), stops);
        }

        static Func<float, float, Color> Solid(float r, float g, float b, float a) => (x, y) => new Color(r, g, b, a);

        static Func<float, float, bool> Ellipse(float cx, float cy, float rx, float ry, float rot)
        {
            float c = Mathf.Cos(rot), s = Mathf.Sin(rot);
            return (x, y) =>
            {
                float dx = x - cx, dy = y - cy;
                float u = dx * c + dy * s, v = -dx * s + dy * c;
                return (u * u) / (rx * rx) + (v * v) / (ry * ry) <= 1;
            };
        }

        static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();

        static Texture2D Cached(string key, Func<Texture2D> make)
        {
            if (cache.TryGetValue(key, out var t) && t != null) return t;
            return cache[key] = make();
        }

        /// <summary>Soft blots on a tileable canvas: each drawn at every wrap so the edges join up.</summary>
        static void Blots(Canvas c, int n, int size, Func<float> r, float cr, float cg, float cb, float a0, float a1, float rad0, float rad1)
        {
            for (int k = 0; k < n; k++)
            {
                float x = r() * size, y = r() * size, rad = rad0 + r() * (rad1 - rad0), al = a0 + r() * (a1 - a0);
                foreach (int ox in new[] { -size, 0, size })
                    foreach (int oy in new[] { -size, 0, size })
                        c.Fill(x + ox - rad, y + oy - rad, rad * 2, rad * 2, Radial(x + ox, y + oy, rad, (0, cr, cg, cb, al), (1, cr, cg, cb, 0)));
            }
        }

        /// <summary>Fine per-pixel grain of ±`amount` (0–255 scale), on an opaque canvas.</summary>
        static void Grain(Canvas c, Func<float> r, float amount)
        {
            for (int i = 0; i < c.a.Length; i++)
            {
                float v = (r() - 0.5f) * 2 * amount / 255f;
                c.r[i] = Mathf.Clamp01(c.r[i] + v);
                c.g[i] = Mathf.Clamp01(c.g[i] + v);
                c.b[i] = Mathf.Clamp01(c.b[i] + v);
            }
        }

        /// <summary>
        /// Concrete paving, near white so it only shades the colour underneath: a few tonal differences between slabs,
        /// faint stains, fine grain and the saw-cut joints between slabs. Covers two by two slabs; tiles.
        /// </summary>
        public static Texture2D Concrete() => Cached("concrete", () =>
        {
            const int N = 512;
            var c = new Canvas(N, N);
            var r = Seeded(11);
            c.Fill(0, 0, N, N, Solid(255, 255, 255, 1));
            for (int i = 0; i < 2; i++)
                for (int j = 0; j < 2; j++)
                    c.Fill(i * 256, j * 256, 256, 256, Solid(58, 58, 54, 0.01f + r() * 0.03f));
            Blots(c, 14, N, r, 58, 58, 54, 0.012f, 0.03f, 50, 120);
            Grain(c, r, 5);
            // joints: a dark cut with a light edge
            foreach (int p in new[] { 0, 256 })
            {
                c.Fill(p, 0, 2, N, Solid(44, 44, 40, 0.22f));
                c.Fill(0, p, N, 2, Solid(44, 44, 40, 0.22f));
                c.Fill(p + 2, 0, 1, N, Solid(255, 255, 255, 0.45f));
                c.Fill(0, p + 2, N, 1, Solid(255, 255, 255, 0.45f));
            }
            return c.ToTexture("Concrete", 8, TextureWrapMode.Repeat);
        });

        /// <summary>Ground grain for asphalt, verges and open ground: broad mottling and fine noise, no joints. Tiles.</summary>
        public static Texture2D GroundGrain() => Cached("grain", () =>
        {
            const int N = 256;
            var c = new Canvas(N, N);
            var r = Seeded(29);
            c.Fill(0, 0, N, N, Solid(255, 255, 255, 1));
            Blots(c, 6, N, r, 52, 52, 50, 0.01f, 0.03f, 50, 110);
            Grain(c, r, 6);
            return c.ToTexture("Ground grain", 8, TextureWrapMode.Repeat);
        });

        /// <summary>Wear on a warehouse floor where forklifts turn and pull up: soft grime in the middle and the faint arcs of tyres scrubbing round. Transparent.</summary>
        public static Texture2D FloorWear() => Cached("floorwear", () =>
        {
            const int N = 256;
            var c = new Canvas(N, N);
            var r = Seeded(71);
            c.Blurred(6, l =>
            {
                for (int k = 0; k < 4; k++)
                {
                    float x = 80 + r() * 96, y = 80 + r() * 96, rad = 34 + r() * 40, al = 0.07f + r() * 0.06f;
                    l.Fill(x - rad, y - rad, rad * 2, rad * 2, Radial(x, y, rad, (0, 34, 34, 32, al), (1, 34, 34, 32, 0)));
                }
            });
            // tyre scrub: a few broad, faint arcs off the middle where a forklift pivots
            for (int k = 0; k < 4; k++)
            {
                float rad = 46 + r() * 50, a0 = r() * Mathf.PI * 2, al = 0.03f + r() * 0.03f, lw = 9 + r() * 8;
                float cx = N / 2 + (r() - 0.5f) * 90, cy = N / 2 + (r() - 0.5f) * 90, a1 = a0 + 0.5f + r() * 0.8f;
                c.Blurred(5, l => l.Fill(0, 0, N, N, Solid(26, 26, 24, al), (x, y) =>
                {
                    float dx = x - cx, dy = y - cy;
                    float ang = Mathf.Atan2(dy, dx);
                    // the angle along the arc from its start (canvas angles run clockwise on screen, as atan2 here)
                    float along = Mathf.Repeat(ang - a0, Mathf.PI * 2);
                    if (along <= a1 - a0) return Mathf.Abs(Mathf.Sqrt(dx * dx + dy * dy) - rad) <= lw / 2;
                    // round caps at its ends
                    foreach (float e in new[] { a0, a1 })
                    {
                        float ex = cx + Mathf.Cos(e) * rad, ey = cy + Mathf.Sin(e) * rad;
                        if ((x - ex) * (x - ex) + (y - ey) * (y - ey) <= lw * lw / 4) return true;
                    }
                    return false;
                }));
            }
            // fade to nothing at the edges, so no square shows
            c.Keep((x, y) => Stops(Mathf.Sqrt((x - N / 2f) * (x - N / 2f) + (y - N / 2f) * (y - N / 2f)) / (N * 0.5f), new[] { (0f, 0f, 0f, 0f, 1f), (0.6f, 0f, 0f, 0f, 1f), (1f, 0f, 0f, 0f, 0f) }).a);
            return c.ToTexture("Floor wear", 4);
        });

        /// <summary>The worn lane inside a dock door: two faint tracks, a touch darker by the door (the top of the texture), with the scuff of the leveller's edge.</summary>
        public static Texture2D DoorTracks() => Cached("doortracks", () =>
        {
            const int W = 64, H = 128;
            var c = new Canvas(W, H);
            c.Blurred(3, l =>
            {
                foreach (float x in new[] { 18f, 46f })
                    l.Fill(x - 6, 4, 12, H - 8, Linear(0, 0, 0, H, (0, 28, 28, 26, 0.16f), (0.6f, 28, 28, 26, 0.07f), (1, 28, 28, 26, 0)));
                l.Fill(6, 0, W - 12, 18, Linear(0, 0, 0, 18, (0, 28, 28, 26, 0.14f), (1, 28, 28, 26, 0)));
            });
            return c.ToTexture("Door tracks", 4);
        });

        /// <summary>Slow changes of tone across a whole warehouse floor: very faint darker and lighter patches.</summary>
        public static Texture2D FloorTone() => Cached("floortone", () =>
        {
            const int N = 256;
            var c = new Canvas(N, N);
            var r = Seeded(83);
            c.Blurred(10, l =>
            {
                for (int k = 0; k < 26; k++)
                {
                    float x = r() * N, y = r() * N, rad = 18 + r() * 46;
                    bool light = r() < 0.35f;
                    float al = light ? 0.05f + r() * 0.05f : 0.035f + r() * 0.04f;
                    l.Fill(x - rad, y - rad, rad * 2, rad * 2, light ? Radial(x, y, rad, (0, 255, 255, 252, al), (1, 255, 255, 252, 0)) : Radial(x, y, rad, (0, 40, 40, 38, al), (1, 40, 40, 38, 0)));
                }
            });
            return c.ToTexture("Floor tone", 2);
        });

        /// <summary>Where wheels run on a yard lane, laid along it: a soft dark band, a little uneven along its length. The length runs along v.</summary>
        public static Texture2D WheelPath() => Cached("wheelpath", () =>
        {
            const int W = 32, H = 256;
            var c = new Canvas(W, H);
            var r = Seeded(97);
            c.Blurred(3, l =>
            {
                for (int y = 0; y < H; y += 16)
                {
                    float al = 0.11f + r() * 0.08f;
                    l.Fill(2, y, W - 4, 18, Linear(0, 0, W, 0, (0, 26, 26, 24, 0), (0.5f, 26, 26, 24, al), (1, 26, 26, 24, 0)));
                }
            });
            // the ends fade, so a strip has no hard start
            c.Keep((x, y) => Stops(y / H, new[] { (0f, 0f, 0f, 0f, 0f), (0.12f, 0f, 0f, 0f, 1f), (0.88f, 0f, 0f, 0f, 1f), (1f, 0f, 0f, 0f, 0f) }).a);
            return c.ToTexture("Wheel path", 4);
        });

        /// <summary>A patch of newer asphalt let into a lane: a slightly darker, finer surface with the bitumen seal round its edge.</summary>
        public static Texture2D Patch() => Cached("patch", () =>
        {
            const int N = 128;
            var c = new Canvas(N, N);
            var r = Seeded(113);
            c.Fill(10, 10, N - 20, N - 20, Solid(40, 42, 44, 0.13f));
            for (int k = 0; k < 160; k++)
            {
                float al = 0.04f + r() * 0.06f;
                c.Fill(10 + r() * (N - 22), 10 + r() * (N - 22), 2, 2, Solid(30, 30, 30, al));
            }
            // the seal: a stroke 3 px wide on the patch's edge
            c.Fill(8.5f, 8.5f, N - 17, N - 17, Solid(18, 18, 18, 0.32f), (x, y) => x < 11.5f || x > N - 11.5f || y < 11.5f || y > N - 11.5f);
            return c.ToTexture("Asphalt patch", 4);
        });

        /// <summary>
        /// The wear in a dock bay, laid over the concrete in front of a door: the twin tyre tracks of trailers backed up
        /// to it, darkest where they stop by the bumpers, with an oil stain or two. The door is at the top of the texture.
        /// </summary>
        public static Texture2D TyreMarks() => Cached("tyremarks", () =>
        {
            const int W = 128, H = 512;
            var c = new Canvas(W, H);
            var r = Seeded(53);
            // the dual wheels' tracks, either side of the middle, fading away from the door
            foreach (float x in new[] { 30f, 98f })
                c.Blurred(5, l => l.Fill(x - 11, 8, 22, H - 16, Linear(0, 0, 0, H, (0, 24, 24, 24, 0.30f), (0.35f, 24, 24, 24, 0.16f), (1, 24, 24, 24, 0))));
            // oil and grime where the tractors stand, near the door
            for (int k = 0; k < 4; k++)
            {
                float x = 40 + r() * 48, y = 40 + r() * 140, rad = 10 + r() * 16, al = 0.16f + r() * 0.12f;
                c.Blurred(5, l => l.Fill(x - rad, y - rad, rad * 2, rad * 2, Radial(x, y, rad, (0, 20, 20, 18, al), (1, 20, 20, 18, 0))));
            }
            return c.ToTexture("Tyre marks", 8);
        });

        /// <summary>Standing water after rain: a few soft-edged puddles run together, white on nothing (the material gives them their colour and strength).</summary>
        public static Texture2D Puddle() => Cached("puddle", () =>
        {
            const int N = 256;
            var c = new Canvas(N, N);
            var r = Seeded(131);
            // the damp ground round the water first, darker, its edge soft
            c.Blurred(12, l => l.Fill(0, 0, N, N, Solid(120, 120, 120, 0.55f), Ellipse(N / 2f, N / 2f, N * 0.38f, N * 0.27f, 0.3f)));
            // the water: a few shallow pools run together, lighter, their edges sharper
            c.Blurred(3, l =>
            {
                for (int k = 0; k < 7; k++)
                {
                    float x = N * (0.32f + r() * 0.36f), y = N * (0.34f + r() * 0.32f);
                    float rx = N * (0.07f + r() * 0.12f), ry = N * (0.04f + r() * 0.07f), rot = r() * Mathf.PI;
                    l.Fill(0, 0, N, N, Radial(x, y, N * 0.16f, (0, 255, 255, 255, 0.95f), (1, 225, 230, 236, 0.85f)), Ellipse(x, y, rx, ry, rot));
                }
            });
            return c.ToTexture("Puddle", 4);
        });
    }
}
