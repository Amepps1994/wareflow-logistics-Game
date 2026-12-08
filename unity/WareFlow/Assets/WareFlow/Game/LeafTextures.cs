using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// The leaves the trees' leaf cards carry (graphics round 8: WorldLeaves), drawn in code as the other textures are: a
    /// 512² atlas of four sprays, each in a quarter, on a clear ground (A the leaves' coverage, cut at a half by VertexLit's
    /// leaf pass): broadleaf sprays of pointed ovate leaves on their twigs, a birch's or a poplar's small leaves, a
    /// conifer's needles on fanned branchlets, and a few big leaves (the shrubs). R is each leaf's own shade (lighter
    /// towards its tip, darker at its stalk and down its midrib, the leaves under others darker), G and B how the leaf is
    /// tipped (its normal's lean across the card), so the light breaks into leaves rather than lying evenly over a card.
    ///
    /// Each mip keeps the share of the quarter its leaves cover (a coverage-preserving mip chain): an alpha-cut card would
    /// otherwise thin to nothing as it shrinks with distance, and the far trees would go bald.
    /// </summary>
    public static class LeafTextures
    {
        public const int SIZE = 512;
        const int CELL = SIZE / 2;

        /// <summary>The atlas's quarters: where each spray sits (u, v of its lower corner, the quarter's side being 0.5).</summary>
        public static readonly Vector2[] CELLS = { new Vector2(0, 0), new Vector2(0.5f, 0), new Vector2(0, 0.5f), new Vector2(0.5f, 0.5f) };
        public const int BROADLEAF = 0, SMALL = 1, NEEDLES = 2, LARGE = 3;

        static readonly int TEX = Shader.PropertyToID("_WfLeafTex");
        static Texture2D tex;

        /// <summary>The atlas (made the first time), set as VertexLit's global _WfLeafTex.</summary>
        public static Texture2D Get()
        {
            if (tex != null) return tex;
            var px = new Color32[SIZE * SIZE];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(128, 128, 128, 0);
            var rnd = new System.Random(20481);
            Spray(px, 0, 0, rnd, 120, 22, 36, 0.46f, true);
            Spray(px, CELL, 0, rnd, 190, 13, 21, 0.47f, true);
            Needles(px, 0, CELL, rnd);
            Spray(px, CELL, CELL, rnd, 50, 40, 62, 0.46f, false);
            tex = new Texture2D(SIZE, SIZE, TextureFormat.RGBA32, true, true)
            {
                name = "WareFlow leaves",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
            };
            Mips(px, tex);
            tex.Apply(false, true);
            Shader.SetGlobalTexture(TEX, tex);
            return tex;
        }

        static float Rand(System.Random r) => (float)r.NextDouble();

        /// <summary>
        /// One leaf laid over the pixels: from its stalk at (x0, y0) along `angle`, `len` long and at most `width` wide, a
        /// pointed oval widest a little below its middle. Over what is there already (a later leaf lies on top).
        /// </summary>
        static void Leaf(Color32[] px, int ox, int oy, float x0, float y0, float angle, float len, float width, float shade, float tilt)
        {
            float ca = Mathf.Cos(angle), sa = Mathf.Sin(angle);
            float x1 = x0 + ca * len, y1 = y0 + sa * len;
            int bx0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(x0, x1) - width - 2)), bx1 = Mathf.Min(CELL - 1, Mathf.CeilToInt(Mathf.Max(x0, x1) + width + 2));
            int by0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(y0, y1) - width - 2)), by1 = Mathf.Min(CELL - 1, Mathf.CeilToInt(Mathf.Max(y0, y1) + width + 2));
            // the leaf's normal leans across the card one way or the other (G, B: 0.5 flat)
            float tx = 0.5f + 0.5f * tilt * -sa, ty = 0.5f + 0.5f * tilt * ca;
            for (int y = by0; y <= by1; y++)
                for (int x = bx0; x <= bx1; x++)
                {
                    float dx = x + 0.5f - x0, dy = y + 0.5f - y0;
                    float u = (dx * ca + dy * sa) / len, v = -dx * sa + dy * ca;
                    if (u < -0.05f || u > 1.05f) continue;
                    float uc = Mathf.Clamp01(u);
                    // widest at 40 % of its length, pointed at the tip, rounded at the stalk
                    float half = width * 0.5f * Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Pow(uc, 0.85f)), 0.75f);
                    float d = half - Mathf.Abs(v);
                    // (the ends: the distance past them along the leaf)
                    if (u < 0) d = Mathf.Min(d, u * len);
                    if (u > 1) d = Mathf.Min(d, (1 - u) * len);
                    float cov = Mathf.Clamp01(d + 0.5f);
                    if (cov <= 0) continue;
                    // its shade: darker at the stalk and down the midrib, lighter towards the tip and the edges' sheen
                    float s = shade * (0.82f + 0.22f * uc) * (Mathf.Abs(v) < 0.9f ? 0.82f : 1f) * (0.94f + 0.08f * Mathf.Clamp01(Mathf.Abs(v) / Mathf.Max(half, 0.5f)));
                    int i = (oy + y) * SIZE + ox + x;
                    var o = px[i];
                    float a0 = o.a / 255f;
                    // the leaf under this one takes a little of its shade (the light does not reach in)
                    float under = Mathf.Lerp(o.r / 255f, o.r / 255f * 0.86f, cov);
                    float r = Mathf.Lerp(under, s, cov);
                    px[i] = new Color32((byte)Mathf.RoundToInt(Mathf.Clamp01(r) * 255),
                        (byte)Mathf.RoundToInt(Mathf.Lerp(o.g / 255f, tx, cov) * 255), (byte)Mathf.RoundToInt(Mathf.Lerp(o.b / 255f, ty, cov) * 255),
                        (byte)Mathf.RoundToInt(Mathf.Max(a0, cov) * 255));
                }
        }

        /// <summary>A stalk or a twig: a dark line `w` px wide from (x0, y0) to (x1, y1), under the leaves drawn after it.</summary>
        static void Twig(Color32[] px, int ox, int oy, float x0, float y0, float x1, float y1, float w, float shade)
        {
            float len = Mathf.Max(1, Mathf.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)));
            Leaf(px, ox, oy, x0, y0, Mathf.Atan2(y1 - y0, x1 - x0), len, w * 2.2f, shade, 0);
        }

        /// <summary>
        /// A cluster of leaves in a quarter, as a clump of a crown is seen from a little way off: `n` leaves `l0`..`l1` px long
        /// filling a round of `reach` of the quarter, densest in the middle and thinning to a ragged edge of leaves pointing
        /// out (its corners stay clear, so a card never shows as a square). A few twigs under them. The leaves are drawn
        /// from the back to the front, the front ones lightest; the leaves at the edge stand out singly.
        /// </summary>
        static void Spray(Color32[] px, int ox, int oy, System.Random rnd, int n, float l0, float l1, float reach, bool twigs)
        {
            float c = CELL * 0.5f, R = CELL * reach;
            if (twigs)
                for (int a = 0; a < 4; a++)
                {
                    float ang = a * Mathf.PI * 0.5f + (Rand(rnd) - 0.5f) * 0.9f;
                    float r = R * (0.7f + 0.2f * Rand(rnd));
                    Twig(px, ox, oy, c + (Rand(rnd) - 0.5f) * 12, c + (Rand(rnd) - 0.5f) * 12, c + Mathf.Cos(ang) * r, c + Mathf.Sin(ang) * r, 1.8f, 0.3f);
                }
            for (int k = 0; k < n; k++)
            {
                // where its stalk is: anywhere in the round, a little more towards the middle (the front ones last)
                float u = (float)k / n;
                float a = Rand(rnd) * Mathf.PI * 2;
                float d = R * Mathf.Sqrt(Rand(rnd)) * (0.95f - 0.25f * u * Rand(rnd));
                float sx = c + Mathf.Cos(a) * d * 0.85f, sy = c + Mathf.Sin(a) * d * 0.85f;
                // pointing out from the middle, at a slant of its own
                float ang = a + (Rand(rnd) - 0.5f) * 2.0f;
                float len = Mathf.Lerp(l0, l1, Rand(rnd));
                // kept inside the round
                float tipX = sx + Mathf.Cos(ang) * len, tipY = sy + Mathf.Sin(ang) * len;
                float over = Mathf.Sqrt((tipX - c) * (tipX - c) + (tipY - c) * (tipY - c)) - R;
                if (over > 0) len = Mathf.Max(l0 * 0.5f, len - over);
                float shade = 0.5f + 0.5f * u * (0.7f + 0.3f * Rand(rnd));
                Leaf(px, ox, oy, sx, sy, ang, len, len * (0.45f + 0.15f * Rand(rnd)), shade, (Rand(rnd) - 0.5f) * 1.4f);
            }
        }

        /// <summary>A conifer's spray: branchlets fanned out from a stem, each set thick with short needles.</summary>
        static void Needles(Color32[] px, int ox, int oy, System.Random rnd)
        {
            float c = CELL * 0.5f;
            // the stem up the quarter, the branchlets off it to both sides, angled forwards
            Twig(px, ox, oy, c, CELL * 0.1f, c, CELL * 0.9f, 2.2f, 0.3f);
            for (int b = 0; b < 14; b++)
            {
                float y = CELL * (0.14f + 0.052f * b);
                float side = b % 2 == 0 ? 1 : -1;
                float len = CELL * (0.32f - 0.012f * b) * (0.85f + 0.3f * Rand(rnd));
                float ang = Mathf.PI * 0.5f - side * (0.95f + 0.25f * Rand(rnd));
                float ex = c + Mathf.Cos(ang) * len, ey = y + Mathf.Sin(ang) * len;
                Twig(px, ox, oy, c, y, ex, ey, 1.1f, 0.3f);
                int needles = 22;
                for (int k = 0; k < needles; k++)
                {
                    float t = (k + 0.5f) / needles;
                    float nx = c + (ex - c) * t, ny = y + (ey - y) * t;
                    foreach (float s in new[] { -1f, 1f })
                    {
                        float na = ang + s * (0.75f + 0.25f * Rand(rnd));
                        float nl = (13 + 7 * Rand(rnd)) * (1.1f - 0.4f * t);
                        float shade = 0.6f + 0.35f * Rand(rnd) * (0.6f + 0.4f * t);
                        Leaf(px, ox, oy, nx, ny, na, nl, 3.4f, shade, s * 0.5f);
                    }
                }
            }
        }

        /// <summary>
        /// The mip chain: each level the average of the four texels above it (the shade and tilt weighted by coverage, so
        /// the clear ground never darkens a leaf's edge), its coverage scaled so as many of each quarter's texels pass the
        /// cut as at full size.
        /// </summary>
        static void Mips(Color32[] top, Texture2D t)
        {
            var level = new Color[top.Length];
            for (int i = 0; i < top.Length; i++) level[i] = top[i];
            float[] want = new float[4];
            for (int q = 0; q < 4; q++) want[q] = Covered(level, SIZE, q, 1);
            t.SetPixels(level, 0);
            int size = SIZE;
            for (int m = 1; m < t.mipmapCount; m++)
            {
                int n = Mathf.Max(1, size / 2);
                var next = new Color[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        Color s = default;
                        float wa = 0, a = 0;
                        for (int j = 0; j < 2; j++)
                            for (int i = 0; i < 2; i++)
                            {
                                var c = level[Mathf.Min(size - 1, y * 2 + j) * size + Mathf.Min(size - 1, x * 2 + i)];
                                float w = c.a + 1e-3f;
                                s.r += c.r * w; s.g += c.g * w; s.b += c.b * w;
                                wa += w;
                                a += c.a;
                            }
                        next[y * n + x] = new Color(s.r / wa, s.g / wa, s.b / wa, a * 0.25f);
                    }
                // (each quarter's own coverage, kept as the level's own scale)
                if (n >= 4)
                    for (int q = 0; q < 4; q++)
                    {
                        float lo = 0.5f, hi = 4f;
                        for (int it = 0; it < 14; it++)
                        {
                            float mid = (lo + hi) * 0.5f;
                            if (Covered(next, n, q, mid) < want[q]) lo = mid; else hi = mid;
                        }
                        Scale(next, n, q, (lo + hi) * 0.5f);
                    }
                t.SetPixels(next, m);
                level = next;
                size = n;
            }
        }

        static void Quarter(int n, int q, out int x0, out int y0, out int side)
        {
            side = n / 2;
            x0 = q % 2 == 0 ? 0 : side;
            y0 = q < 2 ? 0 : side;
        }

        static float Covered(Color[] c, int n, int q, float scale)
        {
            Quarter(n, q, out int x0, out int y0, out int side);
            int hit = 0;
            for (int y = y0; y < y0 + side; y++)
                for (int x = x0; x < x0 + side; x++)
                    if (c[y * n + x].a * scale >= 0.5f) hit++;
            return (float)hit / (side * side);
        }

        static void Scale(Color[] c, int n, int q, float scale)
        {
            Quarter(n, q, out int x0, out int y0, out int side);
            for (int y = y0; y < y0 + side; y++)
                for (int x = x0; x < x0 + side; x++)
                {
                    int i = y * n + x;
                    c[i].a = Mathf.Min(1, c[i].a * scale);
                }
        }
    }
}
