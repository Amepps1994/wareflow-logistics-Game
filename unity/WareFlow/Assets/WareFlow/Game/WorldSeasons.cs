using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using static WareFlow.Game.P;

namespace WareFlow.Game
{
    /// <summary>
    /// Where the year stands on the site's calendar, and what that does to the trees (real-world pass 7). The game's
    /// calendar runs a month to a game week from October (Config.Weather.CALENDAR), so a career opens in early autumn:
    /// the broadleaves colour through October (UK colour peaks mid to late month), drop their leaves through November,
    /// stand bare through the winter, break bud late in March (the cherries in blossom in early April), green up through
    /// April and May and stay in full leaf until September turns them again. Birches turn and drop a little earlier.
    /// </summary>
    public static class Seasons
    {
        /// <summary>The year's position in months from the start of January (0 to 12), with the day's own hours.</summary>
        public static float MonthPos(GameState s)
        {
            if (s == null) return Weather.CALENDAR.startMonth;
            int day = Mathf.Max(1, s.day);
            int month = Weather.MonthOf(day);
            float inMonth = ((day - 1) % Weather.CALENDAR.daysPerMonth + (float)Format.HourOf(s.time) / 24f) / Weather.CALENDAR.daysPerMonth;
            return month + Mathf.Clamp01(inMonth);
        }

        /// <summary>What the broadleaves look like at a point of the year.</summary>
        public struct Leaves
        {
            /// <summary>How much of the crown is in leaf (0 bare, 1 full).</summary>
            public float cover;
            /// <summary>How far the leaves have turned (0 green, 1 their autumn colour), and how far that colour has browned.</summary>
            public float tint, brown;
            /// <summary>Spring's fresh light green on new leaves (0..1), and a blossom tree's flowers (0..1).</summary>
            public float fresh, blossom;
            /// <summary>Fallen leaves on the ground under the trees (0 none, 1 a full carpet).</summary>
            public float litter;
        }

        static float S(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3 - 2 * t);
        }

        /// <summary>The leaves at month position `m` (0..12); `early` brings the autumn on that many months sooner (a birch's 0.2).</summary>
        public static Leaves At(float m, float early = 0)
        {
            m = Mathf.Repeat(m, 12);
            var l = new Leaves();
            float a = m + early;
            // autumn: turning from late September, full colour by late October, browning in November; leaves falling from
            // mid October to early December; spring: buds late March, blossom early April, full leaf by mid May
            l.tint = S(8.7f, 10.3f, a) * (1 - S(11.6f, 12f, a));
            l.brown = S(10.2f, 11.2f, a);
            float fall = S(9.6f, 11.6f, a);
            float spring = S(2.6f, 4.6f, m);
            l.cover = m < 6 ? spring : 1 - fall;
            l.fresh = m < 6 ? 1 - S(4.2f, 5.6f, m) : 0;
            l.blossom = S(2.85f, 3.15f, m) * (1 - S(3.45f, 3.8f, m));
            // fallen leaves gather as they drop, lie through December and are gone (rotted, swept) by February
            l.litter = m >= 9 ? S(9.7f, 11.0f, a) : 1 - S(0.2f, 1.6f, m);
            if (m >= 2 && m < 9) l.litter = 0;
            return l;
        }
    }

    /// <summary>
    /// The trees through the year (real-world pass 7): every broadleaf's crown is built apart from the rest of the yard's
    /// props, lobe by lobe, so the seasons can thin it, colour it and fill it again; bare branches and twigs stand inside
    /// each crown (drawn only while the crowns are thinner than full summer leaf); and fallen leaves lie in patches under
    /// the trees in autumn and early winter. The conifers stay green. Read from the site's calendar (Seasons) and nothing
    /// else, so it is the same picture at any speed and after a load, and updated only when the season has moved on.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>A month position to draw instead of the calendar's (pictures: HudShot "real7:season:10.4"), or null.</summary>
        [System.NonSerialized] public float? debugMonth;

        sealed class SeasonTree
        {
            /// <summary>The crown's own colour (linear) and its autumn colour; how much sooner it turns; whether it blossoms.</summary>
            public Color col, autumn;
            public float early;
            public bool blossom;
            /// <summary>A birch or a poplar (small leaves on its cards: WorldLeaves).</summary>
            public bool small;
        }

        struct SeasonLobeInfo
        {
            public int tree;
            public Vector3 centre;
            /// <summary>The leaf cover below which this lobe has gone (a crown thins lobe by lobe, the outer and upper ones first).</summary>
            public float threshold;
        }

        GeoBuilder seasonCrowns, seasonTwigs, seasonLitter;
        readonly List<SeasonTree> seasonTrees = new List<SeasonTree>();
        readonly List<SeasonLobeInfo> seasonLobes = new List<SeasonLobeInfo>();
        readonly List<SeasonLobeInfo> litterPatches = new List<SeasonLobeInfo>();
        int seasonTree = -1;
        System.Random seasonRand;
        int seasonDetail;

        // the meshes and what they were built with (each vertex's place, colour and lobe)
        Mesh crownMesh, litterMesh;
        MeshRenderer crownRenderer, twigRenderer, litterRenderer;
        Vector3[] crownBase, crownNow, litterBase, litterNow;
        Color[] crownBaseCol, crownNowCol;
        int[] crownLobe, litterLobe;
        float seasonShown = -100;
        /// <summary>Whether the season has fallen leaves on the ground (WorldWinter hides them under lying snow).</summary>
        bool litterWanted;

        static readonly string[] AUTUMN = { "#d8b23c", "#d98c2b", "#c4552b", "#a83a2c", "#9a6b35" };
        const string FRESH = "#9cc95a", BLOSSOM = "#f1e3e8", LATE_BROWN = "#7a5a33";

        void BeginSeasons(int detail)
        {
            seasonCrowns = new GeoBuilder();
            seasonTwigs = new GeoBuilder();
            seasonLitter = new GeoBuilder();
            seasonTrees.Clear();
            seasonLobes.Clear();
            litterPatches.Clear();
            seasonTree = -1;
            seasonRand = new System.Random(4711);
            seasonDetail = detail;
            crownMesh = litterMesh = null;
            crownRenderer = twigRenderer = litterRenderer = null;
            seasonShown = -100;
        }

        /// <summary>A broadleaf, birch or columnar tree starts (kind 0, 1, 2): its crown's colour and its autumn colour.</summary>
        void SeasonTreeBegin(int kind, string crownHex, int seed)
        {
            var r = new System.Random(seed * 31 + 7);
            var t = new SeasonTree { col = Palette.Hex(crownHex).linear };
            // birches and poplars go yellow; the broadleaves any of the autumn colours (limes and birches yellow, maples
            // orange to red, cherries red, oaks brown); one in seven broadleaves is a blossom tree (a cherry)
            string hue = kind == 0 ? AUTUMN[r.Next(AUTUMN.Length)] : AUTUMN[0];
            t.autumn = Palette.Hex(hue).linear;
            t.early = (kind == 1 ? 0.2f : kind == 2 ? 0.1f : 0) + ((float)r.NextDouble() - 0.45f) * 0.6f;
            t.blossom = kind == 0 && r.Next(7) == 0;
            t.small = kind != 0;
            seasonTrees.Add(t);
            seasonTree = seasonTrees.Count - 1;
        }

        /// <summary>One lobe of the current tree's crown (as GeoBuilder.Blob), its own part of the crown mesh.</summary>
        void SeasonLobe(float r, float x, float y, float z, string color, float amount, int seed, int wSeg, int hSeg, GeoBuilder.PartOpts o, float order)
        {
            // lobes high and far out go first, the middle last; a little chance in it so neighbours differ
            float threshold = Mathf.Clamp(0.1f + 0.5f * order + 0.25f * (float)seasonRand.NextDouble(), 0.05f, 0.9f);
            seasonCrowns.bone = seasonLobes.Count;
            // (with leaf cards round it the lobe itself is the crown's dense middle, a little smaller: the sprays make its edge)
            // (and in their shade: the inside of a crown, seen through the gaps between the sprays, is dark, as a real one is)
            seasonCrowns.Blob(LeafCardsOn ? r * 0.7f : r, x, y, z, LeafCardsOn ? Shade(color, 0.55) : color, amount, seed, wSeg, hSeg, o);
            seasonCrowns.bone = -1;
            seasonLobes.Add(new SeasonLobeInfo { tree = seasonTree, centre = W(x, y, z), threshold = threshold });
            LeafLobe(W(x, y, z), r, Palette.Hex(color).linear, seasonLobes.Count - 1, threshold, seasonTree >= 0 && seasonTrees[seasonTree].small, false);
        }

        /// <summary>
        /// The bare tree inside a crown: from the top of the trunk (or up a birch's or a poplar's stem) branches reaching up
        /// and out, each forking into twigs, to the crown's edge; coarser at lower detail and on the far trees.
        /// </summary>
        void SeasonBranches(int kind, float x, float z, float topY, float reach, float sc, float turn, bool far)
        {
            // (a few hundred triangles a tree at most: the bare trees stand all winter)
            int forks = far || seasonDetail == 0 ? 1 : 2;
            int depth = far || seasonDetail <= 1 ? 1 : 2;
            int seg = 4;
            var bark = Opt(ao: 0.85f);
            bark.surface = Surface.Wood;
            void Branch(Vector3 foot, float len, float r0, float lean, float dir, int level)
            {
                float ux = -Mathf.Sin(lean) * Mathf.Cos(dir), uy = Mathf.Cos(lean), uz = Mathf.Sin(lean) * Mathf.Sin(dir);
                var o = bark;
                o.rz = lean;
                o.ry = dir;
                float r1 = r0 * 0.55f;
                seasonTwigs.Cyl(r1, r0, len, seg, foot.x + ux * len / 2, foot.y + uy * len / 2, foot.z + uz * len / 2, trunk, o);
                if (level >= depth) return;
                var end = new Vector3(foot.x + ux * len, foot.y + uy * len, foot.z + uz * len);
                for (int k = 0; k < forks; k++)
                {
                    float side = k % 2 == 0 ? 1 : -1;
                    float d2 = dir + side * (0.5f + 0.3f * (float)seasonRand.NextDouble());
                    float l2 = Mathf.Clamp(lean + (0.15f + 0.25f * (float)seasonRand.NextDouble()) * (k == 0 ? -1 : 1), 0.15f, 1.35f);
                    float along = 0.55f + 0.4f * k / Mathf.Max(1, forks - 1);
                    var at = new Vector3(foot.x + ux * len * along, foot.y + uy * len * along, foot.z + uz * len * along);
                    Branch(k == forks - 1 ? end : at, len * 0.62f, r1, l2, d2, level + 1);
                }
            }
            if (kind == 2)
            {
                // a poplar: short branches up the length of its stem, held close in
                for (int k = 0; k < (far ? 3 : 6); k++)
                {
                    float y = topY + k * reach / 6;
                    Branch(new Vector3(x, y, z), 0.9f * sc * (1 - k / 9f), 0.04f * sc, 0.45f, turn + k * 2.3f, 1);
                }
                return;
            }
            int limbs = kind == 1 || seasonDetail == 0 || far ? 3 : 4;
            for (int k = 0; k < limbs; k++)
            {
                float dir = turn + 0.6f + k * (Mathf.PI * 2 / limbs);
                float lean = kind == 1 ? 0.75f : 0.6f + 0.25f * (k % 2);
                Branch(new Vector3(x, topY, z), reach * (0.75f + 0.2f * (k % 3) / 2f), (kind == 1 ? 0.04f : 0.07f) * sc, lean, dir, 0);
            }
        }

        /// <summary>Fallen leaves round a tree: patches in its colours, thicker near the trunk, the last to come thin out first.</summary>
        void SeasonLeavesUnder(float x, float z, float sc, bool far)
        {
            if (seasonTree < 0) return;
            var t = seasonTrees[seasonTree];
            int n = far ? (seasonDetail == 0 ? 6 : 10) : seasonDetail >= 2 ? 34 : seasonDetail == 1 ? 24 : 14;
            for (int k = 0; k < n; k++)
            {
                float a = (float)seasonRand.NextDouble() * Mathf.PI * 2;
                float d = (0.35f + 2.2f * Mathf.Sqrt((float)seasonRand.NextDouble())) * sc;
                float px = x + Mathf.Cos(a) * d, pz = z + Mathf.Sin(a) * d;
                float w = (0.2f + 0.28f * (float)seasonRand.NextDouble()) * sc, dd = w * (0.55f + 0.5f * (float)seasonRand.NextDouble());
                // each patch its own share of the tree's colour, the green it fell from and the browns
                Color c = Color.Lerp(t.autumn, Palette.Hex(LATE_BROWN).linear, (float)seasonRand.NextDouble() * 0.7f);
                string hex = "#" + ColorUtility.ToHtmlStringRGB(c.gamma);
                seasonLitter.bone = litterPatches.Count;
                var o = Opt(ry: (float)seasonRand.NextDouble() * Mathf.PI);
                o.surface = Surface.Grass;
                seasonLitter.Face(w, dd, px, 0.058f + 0.002f * (k % 3), pz, hex, o);
                seasonLitter.bone = -1;
                litterPatches.Add(new SeasonLobeInfo { tree = seasonTree, centre = W(px, 0.058f, pz), threshold = Mathf.Clamp01(d / (2.6f * sc)) * 0.8f + 0.1f * (float)seasonRand.NextDouble() });
            }
        }

        /// <summary>The trees' crowns, branches and fallen leaves made into their meshes on the static world.</summary>
        void EndSeasons(Transform root)
        {
            if (seasonCrowns == null) return;
            if (!seasonCrowns.Empty)
            {
                crownMesh = seasonCrowns.Build("tree crowns", true);
                var bw = crownMesh.boneWeights;
                crownLobe = new int[bw.Length];
                for (int i = 0; i < bw.Length; i++) crownLobe[i] = bw[i].boneIndex0;
                crownMesh.boneWeights = new BoneWeight[0];
                crownMesh.MarkDynamic();
                crownBase = crownMesh.vertices;
                crownNow = (Vector3[])crownBase.Clone();
                crownBaseCol = crownMesh.colors;
                crownNowCol = (Color[])crownBaseCol.Clone();
                crownRenderer = OwnedChild(root, "tree crowns", crownMesh, VertexMaterial()).GetComponent<MeshRenderer>();
            }
            if (!seasonTwigs.Empty)
            {
                twigRenderer = OwnedChild(root, "tree branches", seasonTwigs.Build("tree branches"), VertexMaterial()).GetComponent<MeshRenderer>();
            }
            if (!seasonLitter.Empty)
            {
                litterMesh = seasonLitter.Build("fallen leaves", true);
                var bw = litterMesh.boneWeights;
                litterLobe = new int[bw.Length];
                for (int i = 0; i < bw.Length; i++) litterLobe[i] = bw[i].boneIndex0;
                litterMesh.boneWeights = new BoneWeight[0];
                litterMesh.MarkDynamic();
                litterBase = litterMesh.vertices;
                litterNow = (Vector3[])litterBase.Clone();
                litterRenderer = OwnedChild(root, "fallen leaves", litterMesh, VertexMaterial()).GetComponent<MeshRenderer>();
                litterRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            EndLeaves(root);
            seasonCrowns = seasonTwigs = seasonLitter = null;
            seasonShown = -100;
            UpdateSeasons();
        }

        /// <summary>A tree's colour at month position `m` as a ratio to its summer green (what UpdateSeasons multiplies its vertex colours by).</summary>
        static Color SeasonRatio(SeasonTree t, float m, Color fresh, Color blossom, Color late)
        {
            var l = Seasons.At(m, t.early);
            var target = Color.Lerp(t.col, Color.Lerp(t.autumn, late, l.brown * 0.6f), l.tint);
            target = Color.Lerp(target, fresh, l.fresh * 0.7f);
            if (t.blossom) target = Color.Lerp(target, blossom, l.blossom);
            return new Color(target.r / Mathf.Max(0.004f, t.col.r), target.g / Mathf.Max(0.004f, t.col.g), target.b / Mathf.Max(0.004f, t.col.b), 1);
        }

        static float Smooth01(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3 - 2 * t);
        }

        /// <summary>
        /// The trees as the calendar has them now: each lobe shrunk away below its threshold as the leaves go (and grown
        /// back in spring), each crown's colour moved from its green to its autumn colour, browning, or to spring's fresh
        /// green and a cherry's blossom; the bare branches shown while the crowns are thin; the fallen leaves laid and gone.
        /// Made again only when the calendar has moved on by a step (a sixtieth of a month) or the picture asks.
        /// </summary>
        void UpdateSeasons()
        {
            if (sim == null || (crownMesh == null && litterMesh == null && leafMesh == null)) return;
            float m = debugMonth ?? Seasons.MonthPos(sim.state);
            float step = Mathf.Round(m * 60) / 60f;
            if (Mathf.Abs(step - seasonShown) < 1e-4f) return;
            seasonShown = step;
            float minCover = 1;
            if (crownMesh != null)
            {
                int nt = seasonTrees.Count;
                var ratio = new Color[nt];
                var cover = new float[nt];
                var fresh = Palette.Hex(FRESH).linear;
                var blossom = Palette.Hex(BLOSSOM).linear;
                var late = Palette.Hex(LATE_BROWN).linear;
                for (int i = 0; i < nt; i++)
                {
                    var t = seasonTrees[i];
                    var l = Seasons.At(step, t.early);
                    var target = Color.Lerp(t.col, Color.Lerp(t.autumn, late, l.brown * 0.6f), l.tint);
                    target = Color.Lerp(target, fresh, l.fresh * 0.7f);
                    if (t.blossom) target = Color.Lerp(target, blossom, l.blossom);
                    ratio[i] = new Color(target.r / Mathf.Max(0.004f, t.col.r), target.g / Mathf.Max(0.004f, t.col.g), target.b / Mathf.Max(0.004f, t.col.b), 1);
                    // a blossom tree flowers before it leafs: its crown shows while it is in flower
                    cover[i] = t.blossom ? Mathf.Max(l.cover, l.blossom * 0.8f) : l.cover;
                    minCover = Mathf.Min(minCover, cover[i]);
                }
                var size = new float[seasonLobes.Count];
                bool any = false;
                for (int k = 0; k < seasonLobes.Count; k++)
                {
                    var lobe = seasonLobes[k];
                    float c = cover[lobe.tree];
                    // a lobe shrinks away as the cover drops past its threshold; the rest of the crown thins a little too
                    size[k] = Smooth01(lobe.threshold - 0.2f, lobe.threshold + 0.1f, c) * (0.45f + 0.55f * c);
                    // (with leaf cards the lobe is only the crown's shaded middle: it goes as soon as the leaves start to
                    // fall, so a thinning crown is its sprays and the branches between them, not a dark ball: WorldLeaves)
                    if (LeafCardsOn) size[k] *= Smooth01(0.72f, 0.96f, c);
                    if (size[k] > 0.001f) any = true;
                }
                for (int v = 0; v < crownBase.Length; v++)
                {
                    int k = crownLobe[v];
                    if (k < 0 || k >= seasonLobes.Count) continue;
                    var lobe = seasonLobes[k];
                    crownNow[v] = lobe.centre + (crownBase[v] - lobe.centre) * size[k];
                    var r = ratio[lobe.tree];
                    var b = crownBaseCol[v];
                    crownNowCol[v] = new Color(Mathf.Min(1, b.r * r.r), Mathf.Min(1, b.g * r.g), Mathf.Min(1, b.b * r.b), b.a);
                }
                crownMesh.vertices = crownNow;
                crownMesh.colors = crownNowCol;
                crownMesh.RecalculateBounds();
                if (crownRenderer.enabled != any) crownRenderer.enabled = any;
                // the leaf cards (WorldLeaves): each spray turning a little ahead of or behind its tree, and dropping on its own
                UpdateLeafCards(k => seasonLobes[k].tree, cover, (tree, ahead) => SeasonRatio(seasonTrees[tree], step + ahead, fresh, blossom, late));
            }
            // the bare branches, while any crown is thinner than full leaf
            if (twigRenderer != null)
            {
                bool show = minCover < 0.97f;
                if (twigRenderer.enabled != show) twigRenderer.enabled = show;
            }
            if (litterMesh != null)
            {
                var l = Seasons.At(step);
                bool any = false;
                var size = new float[litterPatches.Count];
                for (int k = 0; k < litterPatches.Count; k++)
                {
                    // the patches nearest the trunk come first and go last
                    size[k] = Smooth01(litterPatches[k].threshold, litterPatches[k].threshold + 0.2f, l.litter);
                    if (size[k] > 0.001f) any = true;
                }
                if (any)
                {
                    for (int v = 0; v < litterBase.Length; v++)
                    {
                        int k = litterLobe[v];
                        if (k < 0 || k >= litterPatches.Count) continue;
                        litterNow[v] = litterPatches[k].centre + (litterBase[v] - litterPatches[k].centre) * size[k];
                    }
                    litterMesh.vertices = litterNow;
                    litterMesh.RecalculateBounds();
                }
                litterWanted = any;
                if (litterRenderer.enabled != any) litterRenderer.enabled = any;
            }
        }
    }
}
