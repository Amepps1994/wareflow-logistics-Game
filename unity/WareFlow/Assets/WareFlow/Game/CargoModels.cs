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

        /// <summary>Moulded plastic: a little gloss, the plastic's own surface detail (tinted colours carry no kind of their own).</summary>
        static GeoBuilder.PartOpts Moulded(float vary = 0, float gloss = 0.3f, float ao = 0) => new GeoBuilder.PartOpts { vary = vary, gloss = gloss, ao = ao, surface = Surface.Plastic };

        /// <summary>
        /// A plastic stacking crate (a 600 × 400 container): its body with chamfered edges, a thicker rim round the top,
        /// the stacking foot set in at the bottom, vertical ribs moulded down its sides and a hand hold in each end.
        /// </summary>
        static void Crate(GeoBuilder b, float x, float y, float z, Func<string, string> c)
        {
            const float w = 0.55f, h = 0.3f, d = 0.46f, foot = 0.016f, rim = 0.034f;
            string body = c("#dfe5ff"), groove = c("#b4bedf"), hold = c("#353a4d");
            b.CBox(w, h - foot - rim + 0.004f, d, 0.012f, x, y + foot + (h - foot - rim) / 2, z, body, Moulded(TONE));
            b.Box(w + 0.012f, rim, d + 0.012f, x, y + h - rim / 2, z, c(WHITE), Moulded(gloss: 0.35f));
            b.Box(w - 0.03f, foot, d - 0.03f, x, y + foot / 2, z, groove, Moulded(ao: 0.8f));
            float gh = h - foot - rim - 0.04f, gy = y + foot + 0.02f + gh / 2;
            var g = Moulded(-1, 0.2f);
            foreach (int s in new[] { -1, 1 })
            {
                // ribs down the long sides (facing ±z) and the ends (facing ±x), then the hand hold under each end's rim
                g.rx = s * PI / 2;
                g.rz = 0;
                foreach (float dx in new[] { -0.2f, -0.1f, 0, 0.1f, 0.2f }) b.Face(0.014f, gh, x + dx, gy, z + s * (d / 2 + 0.0015f), groove, g);
                g.rx = 0;
                g.rz = -s * PI / 2;
                foreach (float dz in new[] { -0.12f, 0.12f }) b.Face(gh, 0.014f, x + s * (w / 2 + 0.0015f), gy, z + dz, groove, g);
                b.Face(0.036f, 0.12f, x + s * (w / 2 + 0.0016f), y + h - rim - 0.035f, z, hold, g);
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

        /// <summary>A hard hat's shell and rim turned round its crown (radius, height; anticlockwise: out, up the side, in over the top), as the staff wear.</summary>
        static readonly List<Vector2> HAT_SHELL = new List<Vector2>
        {
            new Vector2(0, 0.002f), new Vector2(0.133f, 0), new Vector2(0.131f, 0.02f), new Vector2(0.122f, 0.052f), new Vector2(0.105f, 0.083f),
            new Vector2(0.08f, 0.104f), new Vector2(0.045f, 0.115f), new Vector2(0, 0.118f),
        };
        static readonly List<Vector2> HAT_RIM = new List<Vector2> { new Vector2(0.12f, -0.004f), new Vector2(0.143f, -0.006f), new Vector2(0.143f, 0.003f), new Vector2(0.126f, 0.014f) };

        /// <summary>A hard hat lying on the load, its peak turned to `ry`: the glossy oval shell, its rim, the peak and the ridge over the crown.</summary>
        static void Helmet(GeoBuilder b, float x, float y, float z, float ry, Func<string, string> c)
        {
            string shell = c("#fff1b8");
            var o = Moulded(gloss: 0.55f, ao: 0.82f);
            o.ry = ry;
            o.sx = 1.08f;
            o.sz = 0.9f;
            b.Lathe(HAT_SHELL, 10, x, y + 0.006f, z, shell, o);
            o.ao = 0;
            b.Lathe(HAT_RIM, 10, x, y + 0.006f, z, shell, o, 30);
            // the peak juts forward at the front, the ridge runs over the crown front to back
            float fx = Mathf.Cos(ry), fz = -Mathf.Sin(ry);
            var peak = Moulded(gloss: 0.5f);
            peak.ry = ry;
            peak.rz = -0.12f;
            peak.sx = 0.06f;
            peak.sy = 0.01f;
            peak.sz = 0.085f;
            b.Sphere(1, x + 0.135f * fx, y + 0.008f, z + 0.135f * fz, shell, 8, 3, peak);
            var ridge = Moulded(gloss: 0.5f);
            ridge.ry = ry;
            b.Box(0.2f, 0.014f, 0.024f, x, y + 0.118f, z, shell, ridge);
        }

        /// <summary>
        /// Bottled water as it leaves the bottler: packs shrink-wrapped in layers on the pallet (the film bulging over each
        /// layer of bottles and pulled in between), the bottles' caps in rows across the top, corner boards and two straps
        /// over the top. `tiers` 2 is two half-height tiers with a card sheet between them.
        /// </summary>
        static void WaterPacks(GeoBuilder b, float x, float y0, float z, int tiers, Func<string, string> c)
        {
            const float W = 1.16f, D = 0.96f, H = 0.95f;
            float th = tiers == 2 ? (H - 0.02f) / 2 : H;
            int layers = tiers == 2 ? 2 : 4;
            string film = c("#f2f8ff");
            for (int t = 0; t < tiers; t++)
            {
                float ty = y0 + t * (th + 0.02f), lh = th / layers;
                var s = new List<GeoBuilder.LoftSection> { new GeoBuilder.LoftSection(0, 0, W - 0.03f, D - 0.03f, 0.05f), new GeoBuilder.LoftSection(0.025f, 0, W, D, 0.06f) };
                for (int l = 0; l < layers; l++)
                {
                    // the film stands proud over each layer and is drawn in where the layers meet
                    s.Add(new GeoBuilder.LoftSection((l + 0.5f) * lh, 0, W + 0.016f, D + 0.016f, 0.07f));
                    if (l < layers - 1) s.Add(new GeoBuilder.LoftSection((l + 1) * lh, 0, W - 0.006f, D - 0.006f, 0.06f));
                }
                s.Add(new GeoBuilder.LoftSection(th - 0.025f, 0, W - 0.004f, D - 0.004f, 0.06f));
                s.Add(new GeoBuilder.LoftSection(th, 0, W - 0.05f, D - 0.05f, 0.04f));
                b.Loft(s, 2, x, ty, z, film, new GeoBuilder.PartOpts { top = 0.98f, gloss = WRAP_GLOSS, surface = Surface.Plastic });
                if (t < tiers - 1) b.Box(W + 0.02f, 0.012f, D + 0.02f, x, ty + th + 0.01f, z, c("#d9cbb0"), new GeoBuilder.PartOpts { surface = Surface.Cardboard });
            }
            // the caps of the top layer's bottles under the film, a 1.5 litre bottle's pitch apart
            float top = y0 + (tiers == 2 ? 2 * th + 0.02f : th) + 0.002f;
            var cap = new GeoBuilder.PartOpts { vary = -1, gloss = 0.4f, surface = Surface.Plastic };
            const int nx = 12, nz = 10;
            const float pitch = 0.088f;
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz; j++)
                    b.Face(0.036f, 0.036f, x + (i - (nx - 1) / 2f) * pitch, top, z + (j - (nz - 1) / 2f) * pitch, c("#3a6ce8"), cap);
            float h = top - y0;
            // through the film down each side, the dark lines between the columns of bottles
            var seam = new GeoBuilder.PartOpts { vary = -1, gloss = WRAP_GLOSS, surface = Surface.Plastic };
            string gap = c("#d3e1f2");
            float sh = h - 0.07f, sy = y0 + 0.03f + sh / 2;
            foreach (int s in new[] { -1, 1 })
            {
                seam.rz = 0;
                seam.rx = s * PI / 2;
                for (int i = 1; i < nx; i++) b.Face(0.012f, sh, x + (i - nx / 2f) * pitch, sy, z + s * (D / 2 + 0.0095f), gap, seam);
                seam.rx = 0;
                seam.rz = -s * PI / 2;
                for (int j = 1; j < nz; j++) b.Face(sh, 0.012f, x + s * (W / 2 + 0.0095f), sy, z + (j - nz / 2f) * pitch, gap, seam);
            }
            foreach (int sx in new[] { -1, 1 }) foreach (int sz in new[] { -1, 1 }) b.Box(0.06f, h - 0.04f, 0.06f, x + sx * 0.555f, y0 + (h - 0.04f) / 2, z + sz * 0.455f, c("#d9cbb0"), new GeoBuilder.PartOpts { surface = Surface.Cardboard, vary = TONE });
            foreach (float sx in new[] { -0.32f, 0.32f }) b.Box(0.028f, h + 0.03f, D + 0.035f, x + sx, y0 + (h + 0.03f) / 2 - 0.02f, z, c("#5f6a80"), new GeoBuilder.PartOpts { gloss = 0.3f, surface = Surface.Plastic });
        }

        /// <summary>
        /// A filled mail sack standing on y, w × h × d: soft sides bulging out from a narrower base, gathered at the neck
        /// under its tie, the gathered top showing above it. Also the conveyor's sack piece, built at unit size and scaled.
        /// </summary>
        public static void Sack(GeoBuilder b, float w, float h, float d, float x, float y, float z, string colour, string tie)
        {
            float m = Mathf.Min(w, d);
            var s = new List<GeoBuilder.LoftSection>
            {
                new GeoBuilder.LoftSection(0, 0, w * 0.8f, d * 0.78f, m * 0.32f),
                new GeoBuilder.LoftSection(h * 0.12f, 0, w * 0.96f, d * 0.95f, m * 0.42f),
                new GeoBuilder.LoftSection(h * 0.45f, 0, w, d, m * 0.46f),
                new GeoBuilder.LoftSection(h * 0.76f, 0, w * 0.88f, d * 0.86f, m * 0.4f),
                new GeoBuilder.LoftSection(h * 0.9f, 0, w * 0.46f, d * 0.44f, m * 0.2f),
                new GeoBuilder.LoftSection(h * 0.96f, 0, w * 0.16f, d * 0.16f, m * 0.07f),
            };
            var cloth = new GeoBuilder.PartOpts { vary = TONE, gloss = 0.05f, surface = Surface.Fabric };
            b.Loft(s, 2, x, y, z, colour, cloth, true, false);
            b.Cyl(w * 0.07f, w * 0.1f, h * 0.16f, 8, x, y + h * 1.02f, z, colour, cloth);
            b.Cyl(w * 0.105f, w * 0.105f, h * 0.045f, 8, x, y + h * 0.95f, z, tie, new GeoBuilder.PartOpts { surface = Surface.Plastic });
        }

        /// <summary>Load styles that travel in a roll cage with its own wheeled base (no wooden pallet).</summary>
        public static bool IsCage(LoadStyle s) => s == LoadStyle.mailbags || s == LoadStyle.parcels;

        /// <summary>Load styles drawn in their own colours, not their product's.</summary>
        public static bool OwnColour(LoadStyle s) => s == LoadStyle.mailbags || s == LoadStyle.parcels || s == LoadStyle.machinery;

        public const float CAGE_W = 1.1f, CAGE_D = 0.86f, CAGE_H = 1.42f, CAGE_BASE = 0.15f;
        const string CAGE_FRAME = "#b9c1d0";

        static void RollCage(GeoBuilder b)
        {
            // a castor at each corner: the wheel between the plates of its swivel fork, the fork's top plate under the base
            foreach (float x in new[] { -0.46f, 0.46f })
                foreach (float z in new[] { -0.34f, 0.34f })
                {
                    b.Cyl(0.055f, 0.055f, 0.04f, 8, x, 0.055f, z, "#2b2f3a", new GeoBuilder.PartOpts { rx = PI / 2, surface = Surface.Rubber });
                    foreach (int s in new[] { -1, 1 }) b.Box(0.07f, 0.06f, 0.006f, x - 0.01f, 0.07f, z + s * 0.025f, CAGE_FRAME, new GeoBuilder.PartOpts { surface = Surface.Metal });
                    b.Box(0.075f, 0.012f, 0.075f, x, 0.104f, z, CAGE_FRAME, new GeoBuilder.PartOpts { surface = Surface.Metal });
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
                                Sack(b, 0.46f, 0.42f, 0.34f, sx + j, sy - 0.21f, sz - j, sack[k % sack.Length], "#8d96a8");
                                if (k % 3 == 1) b.Box(0.05f, 0.07f, 0.012f, sx + j + 0.1f, sy, sz - j + 0.168f, "#f2c230");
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
                    WaterPacks(b, x, y0, z, look == 1 ? 2 : 1, C);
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
