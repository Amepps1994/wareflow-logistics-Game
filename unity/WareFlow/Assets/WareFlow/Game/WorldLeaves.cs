using System.Collections.Generic;
using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// Leaves on the trees (graphics round 8). A crown was a cluster of smooth, faceted lobes: from the game's camera the
    /// trees read as green balloons, their outlines hard polygons and their shadows round blots. Now each lobe carries a
    /// shell of leaf cards, sprays of leaves cut out of a drawn atlas (LeafTextures) and set round it facing out at random
    /// tilts, over a smaller lobe that keeps the crown from showing through: so a crown has a ragged, leafy outline with the
    /// sky and the ground showing between its sprays, its shadow is dappled, and the light falls leaf by leaf. A conifer's
    /// tiers carry sprays of needles, drooping a little.
    ///
    /// The cards move with the tree in the wind (VertexLit's WfWind, as the crowns do) and each flutters about itself in a
    /// motion of its own (its corners a few centimetres, more in a gust), so a crown in a breeze shimmers. They go through
    /// the year with their crown (WorldSeasons): in autumn each spray turns at its own time, some ahead of the rest, and
    /// drops on its own, the crown thinning spray by spray rather than lobe by lobe, until the bare branches stand; in
    /// spring they come back.
    ///
    /// One mesh for every card on the site, in VertexLit's leaf pass (_WF_LEAVES: the cut, the leaves' shade and their
    /// glow with the sun behind them); fewer cards a lobe on Balanced and Low, and on the far trees.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>The bench's and the pictures' switch (-wareflowBenchOff leaves, HudShot leaves:off): the crowns as before, no cards.</summary>
        public static bool NoLeafCards;

        // the cards as they are built: corners, normals, colours, (kind, seed), the atlas's place; per card its lobe (-1:
        // none, a conifer's, which keeps its needles), the cover it drops below, and how far ahead of its tree it turns
        List<Vector3> leafPos, leafNrm;
        List<Color> leafCol;
        List<Vector2> leafKind, leafUV;
        List<int> leafTris;
        readonly List<int> cardLobe = new List<int>();
        readonly List<float> cardDrop = new List<float>();
        readonly List<float> cardTurn = new List<float>();
        readonly List<Vector3> cardCentre = new List<Vector3>();
        System.Random leafRand;
        float leafDensity;
        /// <summary>Whether the world was last built with the cards' switch off (WorldGraphics8 builds it again when it changes).</summary>
        bool leavesBuiltOff;

        Mesh leafMesh;
        MeshRenderer leafRenderer;
        Vector3[] leafBase, leafNow;
        Color[] leafBaseCol, leafNowCol;

        static Material leafMat;

        /// <summary>VertexLit with its leaf pass (_WF_LEAVES): the cut-out sprays, their shade and the sun through them.</summary>
        static Material LeafMaterial()
        {
            if (leafMat != null) return leafMat;
            LeafTextures.Get();
            leafMat = MakeVertexMaterial("WareFlow leaves", 0.3f, 0);
            leafMat.EnableKeyword("_WF_LEAVES");
            // both faces: a card seen from behind is still leaves (lit as the crown round it is, whichever face shows)
            leafMat.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            return leafMat;
        }

        /// <summary>Whether this build of the world has leaf cards (their switch off: the crowns as before).</summary>
        bool LeafCardsOn => leafPos != null;

        void BeginLeaves(int detail)
        {
            leafPos = leafNrm = null;
            leafMesh = null;
            leafRenderer = null;
            leavesBuiltOff = NoLeafCards;
            // (the falling leaves' trees are gathered again from the new crowns: WorldPrecip)
            ForgetPrecipTrees();
            if (NoLeafCards) return;
            leafPos = new List<Vector3>();
            leafNrm = new List<Vector3>();
            leafCol = new List<Color>();
            leafKind = new List<Vector2>();
            leafUV = new List<Vector2>();
            leafTris = new List<int>();
            cardLobe.Clear();
            cardDrop.Clear();
            cardTurn.Clear();
            cardCentre.Clear();
            leafRand = new System.Random(8191);
            leafDensity = detail >= 2 ? 1f : detail == 1 ? 0.8f : 0.6f;
            // (integrated graphics: fewer sprays, a little bigger each, so a crown is as full for less overdraw)
            if (GraphicsQuality.Integrated) leafDensity *= 0.65f;
        }

        float LeafRand() => (float)leafRand.NextDouble();

        Vector3 LeafUnit()
        {
            // a direction at random, evenly over the sphere
            float z = LeafRand() * 2 - 1, a = LeafRand() * Mathf.PI * 2, s = Mathf.Sqrt(1 - z * z);
            return new Vector3(s * Mathf.Cos(a), z, s * Mathf.Sin(a));
        }

        /// <summary>
        /// One card: a square `side` across at `p` facing `n` (turned `spin` about it), its corners lit as the lobe round
        /// `centre` is (each corner's normal out from the middle of the lobe, a little up: the crown shades as one mass),
        /// in `col` darkened towards the lobe's underside, from the atlas's quarter `cell`.
        /// </summary>
        void LeafCard(Vector3 p, Vector3 n, float spin, float side, Vector3 centre, float lobeR, Color col, int cell, int lobe, float drop, float turn)
        {
            n.Normalize();
            var t = Vector3.Cross(n, Mathf.Abs(n.y) < 0.95f ? Vector3.up : Vector3.right).normalized;
            var b = Vector3.Cross(n, t);
            float cs = Mathf.Cos(spin), sn = Mathf.Sin(spin);
            var u = (t * cs + b * sn) * (side * 0.5f);
            var v = (b * cs - t * sn) * (side * 0.5f);
            var corners = new[] { p - u - v, p - u + v, p + u + v, p + u - v };
            var uvs = new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) };
            var o = LeafTextures.CELLS[cell];
            float seed = LeafRand();
            int i0 = leafPos.Count;
            for (int k = 0; k < 4; k++)
            {
                var c = corners[k];
                var outward = (c - centre).normalized;
                leafPos.Add(c);
                leafNrm.Add((outward * 0.78f + Vector3.up * 0.22f).normalized);
                // the crown's own shading (as GeoBuilder gives a lobe: ao 0.68 at its foot, the top a touch brighter)
                float h = Mathf.Clamp01((c.y - (centre.y - lobeR)) / (2 * lobeR));
                float k2 = Mathf.Lerp(0.68f, 1.0f, h) * (outward.y > 0.5f ? 1.06f : 1f);
                leafCol.Add(new Color(Mathf.Min(1, col.r * k2), Mathf.Min(1, col.g * k2), Mathf.Min(1, col.b * k2), 1));
                leafKind.Add(new Vector2((float)Surface.Grass, seed));
                // (a hair inside the quarter, so its neighbours never bleed in)
                leafUV.Add(o + new Vector2(0.004f + uvs[k].x * 0.492f, 0.004f + uvs[k].y * 0.492f));
            }
            // facing out (Unity's front faces wind clockwise as seen)
            bool flip = Vector3.Dot(Vector3.Cross(corners[1] - corners[0], corners[2] - corners[0]), n) < 0;
            if (!flip) leafTris.AddRange(new[] { i0, i0 + 1, i0 + 2, i0, i0 + 2, i0 + 3 });
            else leafTris.AddRange(new[] { i0, i0 + 2, i0 + 1, i0, i0 + 3, i0 + 2 });
            cardLobe.Add(lobe);
            cardDrop.Add(drop);
            cardTurn.Add(turn);
            cardCentre.Add(p);
        }

        /// <summary>
        /// The cards round one lobe of a broadleaf's crown (WorldSeasons.SeasonLobe): at `centre` (Unity's frame), `r` across,
        /// in its colour; the lobe's own cover threshold `threshold` (the cards drop round it, each at its own time).
        /// </summary>
        void LeafLobe(Vector3 centre, float r, Color col, int lobe, float threshold, bool small, bool far)
        {
            if (leafNrm == null) return;
            float dens = leafDensity * (far ? 0.65f : 1f);
            int n = Mathf.Clamp(Mathf.RoundToInt(dens * (small ? 26f : 22f) * r * r), 5, 40);
            int cell = small ? LeafTextures.SMALL : LeafTextures.BROADLEAF;
            for (int k = 0; k < n; k++)
            {
                // over the lobe, most on its top and sides (few underneath, where the crown is seen least)
                var d = LeafUnit();
                if (d.y < -0.3f) d.y = -0.3f - (d.y + 0.3f) * 0.25f;
                d.Normalize();
                float dist = r * (0.45f + 0.42f * LeafRand());
                var p = centre + d * dist;
                float side = r * (small ? 1.0f : 1.15f) * (0.85f + 0.35f * LeafRand()) * (GraphicsQuality.Integrated ? 1.15f : 1f);
                var face = (d + LeafUnit() * 0.55f).normalized;
                float drop = Mathf.Clamp(threshold + (LeafRand() - 0.5f) * 0.5f, 0.03f, 0.95f);
                float turn = (LeafRand() - 0.5f) * 0.5f;
                LeafCard(p, face, LeafRand() * Mathf.PI * 2, side, centre, r, col, cell, lobe, drop, turn);
            }
        }

        /// <summary>
        /// A conifer's tier (WorldSite.Tree): the cone `r` round at its foot, `h` tall, its middle at `y` over (x, z)
        /// (Unity's frame), ringed with sprays of needles that stand out from it and droop.
        /// </summary>
        void NeedleTier(float x, float y, float z, float r, float h, Color col, bool far)
        {
            if (leafNrm == null) return;
            float dens = leafDensity * (far ? 0.65f : 1f);
            int n = Mathf.Clamp(Mathf.RoundToInt(dens * 13f * r), 5, 22);
            float turn0 = LeafRand() * Mathf.PI * 2;
            var apex = new Vector3(x, y + h * 0.5f, z);
            for (int k = 0; k < n; k++)
            {
                float a = turn0 + k * Mathf.PI * 2 / n + (LeafRand() - 0.5f) * 0.4f;
                // down the tier's slope, mostly towards its foot where the branches reach out furthest
                float t = 0.35f + 0.6f * LeafRand();
                float rr = r * t * 0.92f;
                var p = new Vector3(x + Mathf.Cos(a) * rr, y + h * 0.5f - h * t, z + Mathf.Sin(a) * rr);
                var outward = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                // facing out and up the slope, drooping a little
                var face = (outward * 0.55f + Vector3.up * 0.8f + LeafUnit() * 0.25f).normalized;
                float side = Mathf.Max(0.7f, r * 1.05f) * (0.85f + 0.3f * LeafRand());
                // the spray's stem points down the slope: turned so the atlas's stem (up the quarter) runs outwards
                LeafCard(p, face, a + LeafRand() * 0.5f, side, new Vector3(x, y, z), Mathf.Max(r, h * 0.5f), col, LeafTextures.NEEDLES, -1, 0, 0);
            }
            // a spray or two on top of the tier, round its apex
            if (r > 0.6f) LeafCard(apex - Vector3.up * h * 0.15f, (Vector3.up + LeafUnit() * 0.3f).normalized, LeafRand() * 6.28f, r * 0.7f, new Vector3(x, y, z), Mathf.Max(r, h * 0.5f), col, LeafTextures.NEEDLES, -1, 0, 0);
        }

        /// <summary>
        /// A run of clipped hedge (WorldSite.Hedge) from plan point (ax, az) to (bx, bz), `h` tall and `w` thick: its top and
        /// both sides set with sprays of small leaves standing a little proud of it, so its outline and its faces are leaves
        /// rather than a smooth box. Evergreen: the cards keep their leaves through the year.
        /// </summary>
        void HedgeCards(float ax, float az, float bx, float bz, float h, float w, Color col)
        {
            if (leafNrm == null) return;
            var a = WorldView.W(ax, 0, az);
            var b = WorldView.W(bx, 0, bz);
            var along = b - a;
            float len = along.magnitude;
            if (len < 0.2f) return;
            along /= len;
            var across = new Vector3(-along.z, 0, along.x);
            var mid = (a + b) * 0.5f + Vector3.up * (h * 0.5f);
            int nTop = Mathf.Clamp(Mathf.RoundToInt(leafDensity * len * w * 13), 2, 60);
            int nSide = Mathf.Clamp(Mathf.RoundToInt(leafDensity * len * h * 9), 2, 60);
            for (int k = 0; k < nTop; k++)
            {
                var p = a + along * (len * (0.04f + 0.92f * LeafRand())) + across * (w * (LeafRand() - 0.5f) * 0.9f) + Vector3.up * (h + 0.02f + 0.08f * LeafRand());
                var face = (Vector3.up + LeafUnit() * 0.5f).normalized;
                LeafCard(p, face, LeafRand() * 6.28f, 0.6f + 0.25f * LeafRand(), mid, Mathf.Max(h, w) * 0.6f, col, LeafTextures.SMALL, -1, 0, 0);
            }
            foreach (int sd in new[] { -1, 1 })
                for (int k = 0; k < nSide; k++)
                {
                    var p = a + along * (len * (0.04f + 0.92f * LeafRand())) + across * (sd * (w * 0.5f + 0.03f + 0.07f * LeafRand())) + Vector3.up * (0.12f + (h - 0.1f) * LeafRand());
                    var face = (across * sd + LeafUnit() * 0.5f).normalized;
                    LeafCard(p, face, LeafRand() * 6.28f, 0.55f + 0.25f * LeafRand(), mid, Mathf.Max(h, w) * 0.6f, col, LeafTextures.SMALL, -1, 0, 0);
                }
        }

        /// <summary>A shrub (WorldSite.Shrubs) `r` across round plan point (x, y, z): sprays of leaves round it, evergreen.</summary>
        void ShrubCards(float x, float y, float z, float r, Color col)
        {
            if (leafNrm == null) return;
            var c = WorldView.W(x, y, z);
            int n = Mathf.Clamp(Mathf.RoundToInt(leafDensity * 40 * r * r), 4, 12);
            for (int k = 0; k < n; k++)
            {
                var d = LeafUnit();
                if (d.y < -0.2f) d.y = -d.y * 0.4f;
                d.Normalize();
                var p = c + d * (r * (0.45f + 0.4f * LeafRand()));
                LeafCard(p, (d + LeafUnit() * 0.5f).normalized, LeafRand() * 6.28f, r * (1.0f + 0.4f * LeafRand()), c, r, col, LeafTextures.SMALL, -1, 0, 0);
            }
        }

        /// <summary>Every card on the site made into one mesh on the static world (after the seasons' crowns).</summary>
        void EndLeaves(Transform root)
        {
            if (leafPos == null || leafPos.Count == 0)
            {
                leafPos = null;
                return;
            }
            leafMesh = new Mesh { name = "leaf cards", indexFormat = leafPos.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            leafMesh.SetVertices(leafPos);
            leafMesh.SetNormals(leafNrm);
            leafMesh.SetColors(leafCol);
            leafMesh.SetUVs(0, leafKind);
            leafMesh.SetUVs(1, leafUV);
            leafMesh.SetTriangles(leafTris, 0);
            leafMesh.RecalculateBounds();
            leafMesh.MarkDynamic();
            leafBase = leafPos.ToArray();
            leafNow = (Vector3[])leafBase.Clone();
            leafBaseCol = leafCol.ToArray();
            leafNowCol = (Color[])leafBaseCol.Clone();
            leafRenderer = OwnedChild(root, "leaf cards", leafMesh, LeafMaterial()).GetComponent<MeshRenderer>();
            Debug.Log($"WareFlow leaves: {cardLobe.Count} cards on the site's trees.");
            leafNrm = null;
            leafCol = null;
            leafKind = leafUV = null;
            leafTris = null;
        }

        /// <summary>
        /// The cards as the year has them (from WorldSeasons.UpdateSeasons): each broadleaf's spray turned towards its
        /// tree's colour of the moment, some ahead of the rest (`look(tree, ahead)`: the tree's colour as a ratio to its
        /// summer green, `ahead` months on), and gone once its tree's cover (`cover`) drops below its own threshold, growing
        /// back in spring; a conifer's needles stay.
        /// </summary>
        void UpdateLeafCards(System.Func<int, int> treeOf, float[] cover, System.Func<int, float, Color> look)
        {
            if (leafMesh == null || leafRenderer == null) return;
            bool any = false;
            for (int c = 0; c < cardLobe.Count; c++)
            {
                int lobe = cardLobe[c];
                int v0 = c * 4;
                if (lobe < 0)
                {
                    any = true;
                    continue;
                }
                int tree = treeOf(lobe);
                float cv = cover[tree];
                float drop = cardDrop[c];
                float size = Mathf.Clamp01((cv - (drop - 0.12f)) / 0.24f);
                size = size * size * (3 - 2 * size);
                var ratio = look(tree, cardTurn[c]);
                var mid = cardCentre[c];
                for (int k = 0; k < 4; k++)
                {
                    int v = v0 + k;
                    leafNow[v] = mid + (leafBase[v] - mid) * size;
                    var b = leafBaseCol[v];
                    leafNowCol[v] = new Color(Mathf.Min(1, b.r * ratio.r), Mathf.Min(1, b.g * ratio.g), Mathf.Min(1, b.b * ratio.b), b.a);
                }
                if (size > 0.001f) any = true;
            }
            leafMesh.vertices = leafNow;
            leafMesh.colors = leafNowCol;
            if (leafRenderer.enabled != any) leafRenderer.enabled = any;
        }
    }
}
