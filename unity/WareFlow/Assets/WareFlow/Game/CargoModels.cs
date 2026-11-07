using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using static WareFlow.Game.P;

namespace WareFlow.Game
{
    /// <summary>
    /// Cargo (the original `render/models/cargo.ts`): the wooden pallet, what stands on it for each load style and look,
    /// and the roll cages that mail and parcels travel in. A load is drawn in near-whites and greys so the world view can
    /// tint the whole of it with its product's colour (the material's tint multiplies the vertex colours); cages and
    /// machine parts are drawn in their own colours.
    ///
    /// Each carton, crate, drum, sack, parcel and pallet board takes its own small step of brightness (GeoBuilder's vary,
    /// from where it sits, so the same load always looks the same and a part-used pallet keeps its tones), so a stack
    /// stops reading as one copy-pasted box; the product's colour, which tells the stock apart, comes from the tint and
    /// stays as it is, as do labels, ink and the fragile band. Shrink wrap is drawn nearly matte.
    /// </summary>
    public static class CargoModels
    {
        const string WHITE = "#ffffff";
        const string CARD = "#e8e4dc";
        const string TAPE = "#c4b9a6";
        const string INK = "#4a4a4a";
        const float PI = Mathf.PI;
        /// <summary>The brightness step each piece of a load takes (± this share), the pallet's boards', and the shrink wrap's gloss.</summary>
        const float TONE = 0.05f, WOOD_TONE = 0.06f, WRAP_GLOSS = 0.15f;

        static GeoBuilder.PartOpts O(float rx = 0, float ry = 0, float rz = 0, float ao = 0, float top = 0, float vary = 0, float gloss = 0) =>
            new GeoBuilder.PartOpts { rx = rx, ry = ry, rz = rz, ao = ao, top = top, vary = vary, gloss = gloss };

        /// <summary>Two colours multiplied, as a tint multiplies vertex colours.</summary>
        public static string Mul(string a, string b)
        {
            int x = Convert.ToInt32(a.Substring(1), 16), y = Convert.ToInt32(b.Substring(1), 16);
            int Ch(int s) => (int)JsMath.Round((((x >> s) & 255) * ((y >> s) & 255)) / 255.0);
            return $"#{((Ch(16) << 16) | (Ch(8) << 8) | Ch(0)):x6}";
        }

        /// <summary>The top of a pallet's deck above its origin: its load stands here.</summary>
        public const float PALLET_TOP = 0.14f;

        /// <summary>A wooden Euro pallet, 1.2 × 1.0 m: bottom boards, nine blocks, three stringers and five deck boards.</summary>
        public static void Pallet(GeoBuilder b, float x, float y, float z)
        {
            string wood = palletWood;
            string light = Shade(wood, 1.07);
            var board = O(vary: WOOD_TONE);
            foreach (float dz in new[] { -0.42f, 0, 0.42f }) b.Box(1.2f, 0.025f, 0.1f, x, y + 0.0125f, z + dz, Shade(wood, 0.94), board);
            foreach (float dz in new[] { -0.42f, 0, 0.42f }) foreach (float dx in new[] { -0.52f, 0, 0.52f }) b.Box(0.145f, 0.063f, 0.145f, x + dx, y + 0.0565f, z + dz, palletWoodDark, board);
            foreach (float dx in new[] { -0.52f, 0, 0.52f }) b.Box(0.145f, 0.022f, 1.0f, x + dx, y + 0.099f, z, Shade(wood, 0.9), board);
            var deck = new[] { (-0.42f, 0.15f), (-0.215f, 0.1f), (0f, 0.15f), (0.215f, 0.1f), (0.42f, 0.15f) };
            for (int i = 0; i < deck.Length; i++) b.Box(1.2f, 0.03f, deck[i].Item2, x, y + 0.125f, z + deck[i].Item1, i % 2 == 1 ? light : wood, O(top: 1.03f, vary: WOOD_TONE));
        }

        static Mesh palletMesh;

        /// <summary>The pallet on its own (origin on the ground under its middle).</summary>
        public static Mesh PalletMesh()
        {
            if (palletMesh != null) return palletMesh;
            var b = new GeoBuilder();
            Pallet(b, 0, 0, 0);
            palletMesh = b.Build("pallet");
            return palletMesh;
        }

        /// <summary>A carton standing on y: the box, a strip of tape over its flaps and, with `label`, a shipping label on its +x face.</summary>
        public static void Carton(GeoBuilder b, float w, float h, float d, float x, float y, float z, string tint = null, bool label = false)
        {
            string C(string hex) => tint != null ? Mul(hex, tint) : hex;
            b.Box(w, h, d, x, y + h / 2, z, C(CARD), O(top: 1, vary: TONE));
            b.Box(w + 0.004f, 0.006f, Mathf.Min(0.09f, d * 0.2f), x, y + h + 0.003f, z, C(TAPE), O(vary: TONE * 0.6f));
            if (!label) return;
            float lx = x + w / 2;
            b.Box(0.004f, h * 0.26f, Mathf.Min(0.16f, d * 0.34f), lx + 0.002f, y + h * 0.56f, z, C(WHITE));
            foreach (float dy in new[] { -0.025f, 0.02f }) b.Box(0.003f, 0.012f, Mathf.Min(0.11f, d * 0.24f), lx + 0.0055f, y + h * 0.56f + dy, z, C(INK));
        }

        static void Crate(GeoBuilder b, float x, float y, float z, Func<string, string> c)
        {
            const float w = 0.55f, h = 0.3f, d = 0.46f;
            b.Box(w, h, d, x, y + h / 2, z, c("#dfe5ff"), O(vary: TONE));
            b.Box(w + 0.02f, 0.04f, d + 0.02f, x, y + h - 0.015f, z, c(WHITE));
            foreach (int s in new[] { -1, 1 })
            {
                foreach (float dx in new[] { -0.17f, 0, 0.17f }) b.Box(0.03f, h - 0.1f, 0.012f, x + dx, y + h / 2 - 0.03f, z + s * (d / 2 + 0.006f), c("#cdd5f0"));
                b.Box(0.012f, 0.05f, 0.16f, x + s * (w / 2 + 0.006f), y + h - 0.1f, z, c("#5a6480"));
            }
        }

        static void Drum(GeoBuilder b, float x, float y, float z, Func<string, string> c)
        {
            b.Cyl(0.25f, 0.25f, 0.88f, 14, x, y + 0.44f, z, c(WHITE), O(vary: TONE));
            b.Cyl(0.265f, 0.265f, 0.03f, 14, x, y + 0.015f, z, c("#e4e8ef"));
            b.Cyl(0.265f, 0.265f, 0.03f, 14, x, y + 0.87f, z, c("#e4e8ef"));
            foreach (float hy in new[] { 0.3f, 0.6f }) b.Cyl(0.258f, 0.258f, 0.035f, 14, x, y + hy, z, c("#c9ced8"));
            b.Cyl(0.035f, 0.035f, 0.02f, 8, x + 0.12f, y + 0.895f, z, c("#7d879a"));
            b.Cyl(0.025f, 0.025f, 0.02f, 8, x - 0.12f, y + 0.895f, z + 0.04f, c("#7d879a"));
            b.Box(0.008f, 0.2f, 0.16f, x + 0.254f, y + 0.45f, z, c(WHITE));
            b.Box(0.006f, 0.085f, 0.085f, x + 0.262f, y + 0.45f, z, c("#3a3a3a"), O(rx: PI / 4));
        }

        static void Helmet(GeoBuilder b, float x, float y, float z, float ry, Func<string, string> c)
        {
            string shell = c("#fff1b8");
            b.Sphere(0.165f, x, y + 0.07f, z, shell, 10, 6, O(top: 1));
            b.Cyl(0.19f, 0.19f, 0.02f, 14, x, y + 0.03f, z, shell);
            b.Box(0.07f, 0.02f, 0.12f, x + 0.2f * Mathf.Cos(ry), y + 0.03f, z - 0.2f * Mathf.Sin(ry), shell, O(ry: ry));
        }

        /// <summary>Load styles that travel in a roll cage with its own wheeled base (no wooden pallet).</summary>
        public static bool IsCage(LoadStyle s) => s == LoadStyle.mailbags || s == LoadStyle.parcels;

        /// <summary>Load styles drawn in their own colours, not their product's.</summary>
        public static bool OwnColour(LoadStyle s) => s == LoadStyle.mailbags || s == LoadStyle.parcels || s == LoadStyle.machinery;

        public const float CAGE_W = 1.1f, CAGE_D = 0.86f, CAGE_H = 1.42f, CAGE_BASE = 0.15f;
        const string CAGE_FRAME = "#b9c1d0";

        static void RollCage(GeoBuilder b)
        {
            foreach (float x in new[] { -0.46f, 0.46f })
                foreach (float z in new[] { -0.34f, 0.34f })
                {
                    b.Cyl(0.055f, 0.055f, 0.045f, 8, x, 0.055f, z, "#2b2f3a", O(rx: PI / 2));
                    b.Box(0.05f, 0.05f, 0.05f, x, 0.12f, z, CAGE_FRAME);
                }
            b.Box(CAGE_W, 0.04f, CAGE_D, 0, CAGE_BASE - 0.02f, 0, "#9aa3b5");
            float x0 = -CAGE_W / 2 + 0.02f, x1 = CAGE_W / 2 - 0.02f, z0 = -CAGE_D / 2 + 0.02f, z1 = CAGE_D / 2 - 0.02f;
            foreach (float x in new[] { x0, x1 }) foreach (float z in new[] { z0, z1 }) b.Box(0.035f, CAGE_H, 0.035f, x, CAGE_BASE + CAGE_H / 2, z, CAGE_FRAME);
            for (int k = 1; k <= 6; k++)
            {
                float y = CAGE_BASE + (k * CAGE_H) / 6.1f;
                foreach (float x in new[] { x0, x1 }) b.Box(0.018f, 0.018f, CAGE_D - 0.04f, x, y, 0, CAGE_FRAME);
                b.Box(CAGE_W - 0.04f, 0.018f, 0.018f, 0, y, z0, CAGE_FRAME);
            }
            for (int k = 1; k < 5; k++) b.Box(0.014f, CAGE_H, 0.014f, x0 + (k * (x1 - x0)) / 5, CAGE_BASE + CAGE_H / 2, z0, CAGE_FRAME);
            for (int k = 1; k < 4; k++) foreach (float x in new[] { x0, x1 }) b.Box(0.014f, CAGE_H, 0.014f, x, CAGE_BASE + CAGE_H / 2, z0 + (k * (z1 - z0)) / 4, CAGE_FRAME);
        }

        static Mesh emptyCage;

        /// <summary>An empty roll cage (origin on the floor under its middle).</summary>
        public static Mesh EmptyCage()
        {
            if (emptyCage != null) return emptyCage;
            var b = new GeoBuilder();
            RollCage(b);
            emptyCage = b.Build("empty cage");
            return emptyCage;
        }

        static readonly Dictionary<LoadStyle, int> LOAD_LOOKS = new Dictionary<LoadStyle, int>
        {
            [LoadStyle.cartons] = 3, [LoadStyle.crates] = 2, [LoadStyle.wrapped] = 2, [LoadStyle.drums] = 2, [LoadStyle.frozen] = 2, [LoadStyle.helmets] = 1,
            [LoadStyle.machinery] = 2, [LoadStyle.fragile] = 2, [LoadStyle.mailbags] = 1, [LoadStyle.parcels] = 1,
        };

        /// <summary>Which look of its style a pallet takes, from its variation seed (0..1).</summary>
        public static int LoadLook(LoadStyle style, double variant)
        {
            int n = LOAD_LOOKS.TryGetValue(style, out var k) ? k : 1;
            return Math.Min(n - 1, (int)Math.Floor(Math.Max(0, Math.Min(0.9999, variant)) * n));
        }

        /// <summary>The pieces a full load of a style shows in a look, or -1 where it is one piece (drawn shorter) or always whole.</summary>
        public static int LoadPieces(LoadStyle style, int look)
        {
            switch (style)
            {
                case LoadStyle.cartons: return look == 1 ? 18 : 8;
                case LoadStyle.crates: return 12;
                case LoadStyle.drums: return 4;
                case LoadStyle.frozen:
                case LoadStyle.helmets: return 8;
                case LoadStyle.fragile: return look == 1 ? 8 : 12;
                default: return -1;
            }
        }

        /// <summary>A load made safe for the road: corner boards, a board sheet over the top and two straps.</summary>
        static void Secured(GeoBuilder b, float x, float y0, float z, float w, float d, float h, Func<string, string> c)
        {
            foreach (int sx in new[] { -1, 1 }) foreach (int sz in new[] { -1, 1 }) b.Box(0.05f, h - 0.02f, 0.05f, x + sx * (w / 2 + 0.01f), y0 + (h - 0.02f) / 2, z + sz * (d / 2 + 0.01f), c("#d9cbb0"), O(vary: TONE));
            b.Box(w + 0.04f, 0.01f, d + 0.04f, x, y0 + h + 0.011f, z, c("#efe6d6"));
            foreach (float sz in new[] { -0.22f, 0.22f })
            {
                b.Box(w + 0.07f, 0.008f, 0.045f, x, y0 + h + 0.02f, z + sz, c("#5f6a80"));
                foreach (int sx in new[] { -1, 1 }) b.Box(0.008f, h, 0.045f, x + sx * (w / 2 + 0.035f), y0 + h / 2 + 0.01f, z + sz, c("#5f6a80"));
            }
        }

        static void TimberCase(GeoBuilder b, float x, float y0, float z)
        {
            const float w = 1.12f, d = 0.94f, h = 0.86f;
            const string wood = "#c99f66", batten = "#a77d4c";
            b.Box(w, h, d, x, y0 + h / 2, z, wood, O(top: 1.03f));
            foreach (float yy in new[] { 0.1f, h / 2, h - 0.1f })
            {
                foreach (int s in new[] { -1, 1 }) b.Box(w + 0.024f, 0.09f, 0.012f, x, y0 + yy, z + s * (d / 2 + 0.006f), batten, O(vary: WOOD_TONE));
                foreach (int s in new[] { -1, 1 }) b.Box(0.012f, 0.09f, d, x + s * (w / 2 + 0.006f), y0 + yy, z, batten, O(vary: WOOD_TONE));
            }
            float diag = Mathf.Sqrt((w - 0.22f) * (w - 0.22f) + (h - 0.3f) * (h - 0.3f));
            foreach (int s in new[] { -1, 1 }) b.Box(diag, 0.08f, 0.012f, x, y0 + h / 2, z + s * (d / 2 + 0.006f), batten, O(rz: s * Mathf.Atan2(h - 0.3f, w - 0.22f)));
            foreach (float sx in new[] { -0.33f, 0.33f }) b.Box(0.04f, h + 0.02f, d + 0.034f, x + sx, y0 + h / 2 + 0.006f, z, "#5d6470");
            foreach (float sz in new[] { -0.18f, 0.18f })
            {
                b.Box(0.006f, 0.16f, 0.045f, x + w / 2 + 0.016f, y0 + h * 0.6f, z + sz, "#2b2f3a");
                b.Box(0.006f, 0.075f, 0.075f, x + w / 2 + 0.016f, y0 + h * 0.6f + 0.1f, z + sz, "#2b2f3a", O(rx: PI / 4));
            }
            b.Box(0.2f, 0.14f, 0.006f, x + 0.1f, y0 + h * 0.6f, z + d / 2 + 0.017f, "#f4f6fa");
            b.Box(0.16f, 0.025f, 0.004f, x + 0.1f, y0 + h * 0.6f + 0.03f, z + d / 2 + 0.021f, "#c8473d");
        }

        static void SkidMachine(GeoBuilder b, float x, float y0, float z)
        {
            const string metal = "#8e98ab";
            b.Box(1.1f, 0.06f, 0.92f, x, y0 + 0.03f, z, "#c99f66");
            foreach (float sz in new[] { -0.36f, 0.36f }) b.Box(1.12f, 0.07f, 0.12f, x, y0 + 0.095f, z + sz, "#a77d4c");
            b.RBox(0.74f, 0.5f, 0.6f, 0.06f, x - 0.1f, y0 + 0.13f + 0.25f, z, metal, O(ao: 0.85f));
            b.Cyl(0.17f, 0.17f, 0.4f, 14, x + 0.42f, y0 + 0.13f + 0.2f, z, "#6f7a8f", O(rz: PI / 2));
            b.Cyl(0.2f, 0.2f, 0.04f, 14, x + 0.25f, y0 + 0.13f + 0.2f, z, "#5b6577", O(rz: PI / 2));
            b.Cyl(0.1f, 0.1f, 0.08f, 10, x - 0.1f, y0 + 0.13f + 0.54f, z, "#5b6577");
            b.Box(0.05f, 0.1f, 0.03f, x - 0.1f, y0 + 0.13f + 0.63f, z, "#3a414c");
            foreach (float sx in new[] { -0.45f, 0.25f }) foreach (int sz in new[] { -1, 1 }) b.Box(0.12f, 0.04f, 0.1f, x + sx, y0 + 0.15f, z + sz * 0.27f, "#3a414c");
            foreach (float sx in new[] { -0.3f, 0.1f })
            {
                b.Box(0.045f, 0.008f, 0.66f, x + sx, y0 + 0.13f + 0.505f, z, "#e8782d");
                foreach (int s in new[] { -1, 1 }) b.Box(0.045f, 0.52f, 0.008f, x + sx, y0 + 0.13f + 0.25f, z + s * 0.305f, "#e8782d");
            }
        }

        /// <summary>The load of one pallet standing on a pallet at (x, y, z), by style and look; `pieces` draws only so many (a part-used pallet).</summary>
        public static void LoadInto(GeoBuilder b, LoadStyle style, float x, float y, float z, string tint = null, int look = 0, int pieces = int.MaxValue)
        {
            string C(string hex) => tint != null ? Mul(hex, tint) : hex;
            float y0 = y + PALLET_TOP;
            bool Draw(List<Action> all)
            {
                int n = Math.Max(1, Math.Min(all.Count, pieces));
                for (int i = 0; i < n; i++) all[i]();
                return pieces >= all.Count;
            }
            switch (style)
            {
                case LoadStyle.mailbags:
                {
                    RollCage(b);
                    var sack = new[] { "#e7eaf1", "#d5dae4", "#eef0f5", "#cfd5e1" };
                    int k = 0;
                    for (int l = 0; l < 2; l++)
                        foreach (float sx in new[] { -0.25f, 0.25f })
                            foreach (float sz in new[] { -0.19f, 0.19f })
                            {
                                float sy = CAGE_BASE + 0.22f + l * 0.44f;
                                float j = (k % 3) * 0.02f - 0.02f;
                                b.RBox(0.46f, 0.42f, 0.34f, 0.15f, sx + j, sy, sz - j, sack[k % sack.Length], O(vary: TONE));
                                b.Cyl(0.045f, 0.06f, 0.08f, 8, sx + j, sy + 0.24f, sz - j, "#8d96a8");
                                if (k % 3 == 1) b.Box(0.05f, 0.07f, 0.012f, sx + j + 0.12f, sy + 0.02f, sz - j + 0.176f, "#f2c230");
                                k++;
                            }
                    b.Box(0.3f, 0.02f, 0.2f, 0.25f, CAGE_BASE + 0.89f, 0.19f, "#e14b3f");
                    break;
                }
                case LoadStyle.parcels:
                {
                    RollCage(b);
                    var brown = new[] { "#d9b07c", "#c99c66", "#e3c093", "#f2f2ee", "#cfa572" };
                    var boxes = new[]
                    {
                        new[] { 0.5f, 0.36f, 0.4f, -0.26f, 0, -0.18f }, new[] { 0.46f, 0.3f, 0.38f, 0.27f, 0, -0.18f }, new[] { 0.48f, 0.4f, 0.36f, -0.25f, 0, 0.2f },
                        new[] { 0.42f, 0.26f, 0.34f, 0.25f, 0, 0.2f }, new[] { 0.36f, 0.3f, 0.32f, -0.3f, 0.36f, -0.16f }, new[] { 0.58f, 0.24f, 0.36f, 0.18f, 0.3f, -0.2f },
                        new[] { 0.4f, 0.34f, 0.3f, -0.22f, 0.4f, 0.18f }, new[] { 0.44f, 0.22f, 0.4f, 0.26f, 0.26f, 0.18f }, new[] { 0.32f, 0.26f, 0.28f, -0.3f, 0.66f, -0.12f },
                        new[] { 0.5f, 0.3f, 0.34f, 0.15f, 0.54f, -0.14f }, new[] { 0.38f, 0.2f, 0.3f, 0.24f, 0.48f, 0.2f }, new[] { 0.3f, 0.22f, 0.26f, -0.2f, 0.74f, 0.2f },
                    };
                    for (int i = 0; i < boxes.Length; i++)
                    {
                        var q = boxes[i];
                        float bw = q[0], bh = q[1], bd = q[2], bx = q[3], by = q[4], bz = q[5];
                        float yc = CAGE_BASE + by + bh / 2;
                        b.Box(bw, bh, bd, bx, yc, bz, brown[i % brown.Length], O(top: 1, vary: TONE));
                        if (i % 2 == 0) b.Box(0.14f, 0.1f, 0.012f, bx, yc, bz + bd / 2 + 0.006f, "#ffffff");
                        else b.Box(bw + 0.005f, 0.04f, 0.06f, bx, yc + bh / 2 - 0.01f, bz, "#d9d0c4");
                        if (i % 4 == 1) b.Box(bw + 0.006f, 0.03f, 0.012f, bx, yc - bh * 0.2f, bz + bd / 2 + 0.006f, "#e14b3f");
                    }
                    break;
                }
                case LoadStyle.crates:
                {
                    var all = new List<Action>();
                    for (int l = 0; l < 3; l++)
                        foreach (float sx in new[] { -0.29f, 0.29f })
                            foreach (float sz in new[] { -0.24f, 0.24f })
                            {
                                int ll = l;
                                all.Add(() => Crate(b, x + sx, y0 + 0.02f + ll * 0.33f, z + sz, C));
                            }
                    if (Draw(all) && look == 1) Secured(b, x, y0, z, 1.15f, 0.94f, 1.01f, C);
                    break;
                }
                case LoadStyle.wrapped:
                    if (look == 1)
                    {
                        foreach (float ty in new[] { 0f, 0.47f }) b.RBox(1.16f, 0.45f, 0.96f, 0.07f, x, y0 + ty + 0.225f, z, C("#f2f8ff"), O(top: 0.98f, gloss: WRAP_GLOSS));
                        b.Box(1.18f, 0.012f, 0.98f, x, y0 + 0.459f, z, C("#d9cbb0"));
                        for (int i = 0; i < 4; i++) for (int j = 0; j < 3; j++) b.Cyl(0.07f, 0.07f, 0.04f, 6, x - 0.42f + i * 0.28f, y0 + 0.94f, z - 0.3f + j * 0.3f, C("#3a6ce8"));
                        foreach (int sx in new[] { -1, 1 }) foreach (int sz in new[] { -1, 1 }) b.Box(0.06f, 0.91f, 0.06f, x + sx * 0.555f, y0 + 0.465f, z + sz * 0.455f, C("#d9cbb0"));
                        foreach (float sy in new[] { 0.2f, 0.7f }) b.Box(1.18f, 0.03f, 0.98f, x, y0 + sy, z, C("#5f6a80"));
                        break;
                    }
                    b.RBox(1.16f, 0.95f, 0.96f, 0.08f, x, y0 + 0.48f, z, C("#f2f8ff"), O(top: 0.98f, gloss: WRAP_GLOSS));
                    for (int i = 0; i < 4; i++) for (int j = 0; j < 3; j++) b.Cyl(0.07f, 0.07f, 0.06f, 6, x - 0.42f + i * 0.28f, y0 + 0.98f, z - 0.3f + j * 0.3f, C("#3a6ce8"));
                    foreach (int sx in new[] { -1, 1 }) foreach (int sz in new[] { -1, 1 }) b.Box(0.06f, 0.93f, 0.06f, x + sx * 0.555f, y0 + 0.475f, z + sz * 0.455f, C("#d9cbb0"));
                    foreach (float sy in new[] { 0.3f, 0.66f }) b.Box(1.18f, 0.03f, 0.98f, x, y0 + sy, z, C("#5f6a80"));
                    break;
                case LoadStyle.drums:
                {
                    var all = new List<Action>();
                    foreach (float sx in new[] { -0.29f, 0.29f }) foreach (float sz in new[] { -0.24f, 0.24f }) all.Add(() => Drum(b, x + sx, y0, z + sz, C));
                    if (Draw(all) && look == 1)
                        foreach (float hy in new[] { 0.3f, 0.6f })
                        {
                            foreach (int s in new[] { -1, 1 }) b.Box(1.15f, 0.045f, 0.012f, x, y0 + hy, z + s * 0.512f, C("#5f6a80"));
                            foreach (int s in new[] { -1, 1 }) b.Box(0.012f, 0.045f, 1.0f, x + s * 0.562f, y0 + hy, z, C("#5f6a80"));
                        }
                    break;
                }
                case LoadStyle.frozen:
                {
                    var all = new List<Action>();
                    for (int l = 0; l < 2; l++)
                        foreach (float sx in new[] { -0.29f, 0.29f })
                            foreach (float sz in new[] { -0.24f, 0.24f })
                            {
                                float by = y0 + l * 0.48f;
                                all.Add(() =>
                                {
                                    b.Box(0.56f, 0.46f, 0.46f, x + sx, by + 0.23f, z + sz, C("#f7faff"), O(vary: TONE));
                                    b.Box(0.58f, 0.06f, 0.48f, x + sx, by + 0.435f, z + sz, C("#e6edf9"));
                                    b.Box(0.572f, 0.08f, 0.472f, x + sx, by + 0.14f, z + sz, C(frozenBand));
                                    foreach (int a in new[] { -1, 1 }) b.Box(0.006f, 0.1f, 0.016f, x + sx + 0.291f, by + 0.14f, z + sz, C(WHITE), O(rx: (a * PI) / 4));
                                });
                            }
                    if (Draw(all) && look == 1) Secured(b, x, y0, z, 1.18f, 0.98f, 0.96f, C);
                    break;
                }
                case LoadStyle.helmets:
                {
                    var all = new List<Action>();
                    for (int l = 0; l < 2; l++)
                        foreach (float sx in new[] { -0.29f, 0.29f })
                            foreach (float sz in new[] { -0.24f, 0.24f })
                            {
                                int ll = l;
                                all.Add(() => Carton(b, 0.55f, 0.42f, 0.45f, x + sx + (ll == 1 ? 0.01f : -0.01f), y0 + ll * 0.44f, z + sz, tint, ll == 1 && sz > 0));
                            }
                    if (Draw(all))
                    {
                        Helmet(b, x + 0.2f, y0 + 0.88f, z + 0.05f, 0.4f, C);
                        Helmet(b, x - 0.25f, y0 + 0.88f, z - 0.12f, -2.2f, C);
                    }
                    break;
                }
                case LoadStyle.machinery:
                    if (look == 1) SkidMachine(b, x, y0, z);
                    else TimberCase(b, x, y0, z);
                    break;
                case LoadStyle.fragile:
                {
                    var all = new List<Action>();
                    void Box(float w, float h, float d, float bx, float by, float bz, bool label)
                    {
                        Carton(b, w, h, d, bx, by, bz, tint != null ? Mul("#f4f1ea", tint) : "#f4f1ea", label);
                        b.Box(w + 0.006f, 0.04f, d + 0.006f, bx, by + h * 0.5f, bz, C("#d04a3c"));
                    }
                    if (look == 1)
                    {
                        for (int l = 0; l < 2; l++) foreach (float sx in new[] { -0.29f, 0.29f }) foreach (float sz in new[] { -0.24f, 0.24f }) { int ll = l; all.Add(() => Box(0.55f, 0.44f, 0.45f, x + sx, y0 + ll * 0.46f, z + sz, sx > 0)); }
                    }
                    else
                        for (int l = 0; l < 3; l++) foreach (float sx in new[] { -0.29f, 0.29f }) foreach (float sz in new[] { -0.24f, 0.24f }) { int ll = l; all.Add(() => Box(0.55f, 0.29f, 0.45f, x + sx, y0 + ll * 0.31f, z + sz, sx > 0 && ll != 1)); }
                    if (Draw(all)) Secured(b, x, y0, z, 1.13f, 0.93f, look == 1 ? 0.9f : 0.92f, C);
                    break;
                }
                default:
                {
                    var all = new List<Action>();
                    if (look == 1)
                    {
                        for (int l = 0; l < 3; l++)
                            foreach (float sx in new[] { -0.39f, 0, 0.39f })
                                foreach (float sz in new[] { -0.24f, 0.24f })
                                {
                                    int ll = l;
                                    float off = l % 2 == 1 ? 0.012f : -0.012f;
                                    all.Add(() => Carton(b, 0.37f, 0.29f, 0.45f, x + sx + off, y0 + ll * 0.3f, z + sz, tint, sx != 0 && (ll + (sz > 0 ? 1 : 0)) % 2 == 0));
                                }
                        Draw(all);
                        break;
                    }
                    for (int l = 0; l < 2; l++)
                        foreach (float sx in new[] { -0.29f, 0.29f })
                            foreach (float sz in new[] { -0.24f, 0.24f })
                            {
                                int ll = l;
                                // JavaScript's % keeps the sign: a negative product gives a negative jitter
                                float raw = sx * 7 + sz * 13 + l * 5;
                                float jitter = (raw % 1) * 0.03f;
                                all.Add(() => Carton(b, 0.55f, 0.44f, 0.45f, x + sx + jitter, y0 + ll * 0.46f, z + sz - jitter, tint, (ll + (sx > 0 ? 1 : 0) + (sz > 0 ? 1 : 0)) % 2 == 0));
                            }
                    if (Draw(all) && look == 2) Secured(b, x, y0, z, 1.16f, 0.96f, 0.906f, C);
                    break;
                }
            }
        }

        static readonly Dictionary<string, Mesh> loadCache = new Dictionary<string, Mesh>();

        /// <summary>The load of a style in a look, standing on a pallet at the origin (near-white: the world view tints it), whole or with only `pieces`.</summary>
        public static Mesh LoadMesh(LoadStyle style, int look = 0, int pieces = int.MaxValue)
        {
            string key = $"{style}:{look}:{pieces}";
            if (loadCache.TryGetValue(key, out var hit)) return hit;
            var b = new GeoBuilder();
            LoadInto(b, style, 0, 0, 0, null, look, pieces);
            var m = b.Build($"load {key}");
            loadCache[key] = m;
            return m;
        }

        /// <summary>What a pallet's load looks like: its look, how many pieces show (int.MaxValue: all), and how squashed (wrapped water).</summary>
        public static (int look, int pieces, float squash) LoadOf(LoadStyle style, double variant, double fraction)
        {
            int look = LoadLook(style, variant);
            int all = LoadPieces(style, look);
            double f = Math.Max(0, Math.Min(1, fraction));
            if (all < 0) return (look, int.MaxValue, style == LoadStyle.wrapped ? (float)Math.Max(0.38, f) : 1);
            int pieces = Math.Max(1, Math.Min(all, (int)Math.Ceiling(f * all - 1e-9)));
            return (look, pieces >= all ? int.MaxValue : pieces, 1);
        }
    }
}
