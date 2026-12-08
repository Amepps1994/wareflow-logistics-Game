using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using static WareFlow.Game.P;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The static scenery round the warehouse (the original `render/layers/staticWorld.ts`): open ground, the public road
    /// with its pavements and paint, the yard's asphalt and darker lanes, the concrete apron, footpaths, the staging
    /// stalls' lines, the fence, the gatehouse and the barrier posts, the site sign, containers or drop trailers, pallets
    /// outside, kerbs and hedges, light poles, trees and the town's blocks round it; the river, the harbour or the
    /// interstate beyond the north fence (WorldScenery).
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>The original's seeded generator (a linear congruential one, in doubles as JavaScript runs it).</summary>
        static Func<double> Rng(double seed)
        {
            double s = seed;
            return () =>
            {
                s = (s * 1664525 + 1013904223) % 4294967296;
                return s / 4294967296;
            };
        }

        /// <summary>A fixed hash of a grid point and a seed to [0, 1): the same tone at a place on every build.</summary>
        static float Hash2(int x, int z, int seed)
        {
            unchecked
            {
                uint h = (uint)x * 0x8da6b343u ^ (uint)z * 0xd8163841u ^ (uint)seed * 0xcb1ab31fu;
                h ^= h >> 13;
                h *= 0x5bd1e995u;
                h ^= h >> 15;
                return (h & 0xffffff) / 16777216f;
            }
        }

        /// <summary>Smooth value noise in [0, 1] whose features are about `period` metres across (seeded, never random).</summary>
        static float Noise2(float x, float z, float period, int seed)
        {
            float u = x / period, v = z / period;
            int i = Mathf.FloorToInt(u), j = Mathf.FloorToInt(v);
            float fu = u - i, fv = v - j;
            fu = fu * fu * (3 - 2 * fu);
            fv = fv * fv * (3 - 2 * fv);
            float a = Hash2(i, j, seed), b = Hash2(i + 1, j, seed), c = Hash2(i, j + 1, seed), d = Hash2(i + 1, j + 1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fu), Mathf.Lerp(c, d, fu), fv);
        }

        /// <summary>A palette colour as a vertex colour (linear, as GeoBuilder bakes them).</summary>
        static Color Lin(string hex) => Palette.Hex(hex).linear;

        /// <summary>
        /// The open ground round the site: a rough field's mid green (duller and darker than the mown lawns and verges,
        /// P.grass), lusher in the hollows and drier, sun-bleached on the rises. It carries the Grass surface's photo layer.
        /// </summary>
        const string FIELD = "#88a070", FIELD_LUSH = "#77905f", FIELD_DRY = "#a5a582";

        /// <summary>A linear colour scaled by `k` (kept at or below 1, opaque: no gloss or glow in its alpha).</summary>
        static Color Toned(Color c, float k) => new Color(Mathf.Min(1, c.r * k), Mathf.Min(1, c.g * k), Mathf.Min(1, c.b * k), 1);

        /// <summary>
        /// A flat grid facing up whose corners each take their own colour (a GeoBuilder part takes one colour), so a big
        /// surface (the open ground, the roof's sheets) carries smooth, seeded changes of tone at no cost per pixel and with
        /// no texture. Lines are on the plan (x east, z south); the mesh is made in Unity's frame (z mirrored, wound to face
        /// up), and MergeMeshes folds it into a GeoBuilder mesh, so it draws in the same call.
        /// </summary>
        sealed class TintGrid
        {
            readonly List<Vector3> pos = new List<Vector3>();
            readonly List<Color> col = new List<Color>();
            readonly List<int> tris = new List<int>();

            /// <summary>What the grid is made of, for VertexLit's surface detail (Surface.cs; None: flat), as GeoBuilder writes it into UV0.</summary>
            public Surface surface = Surface.None;

            // a cell's corners in Unity's frame: d (low x, far z on the plan), a (low x, near z), b (high x, near z),
            // c (high x, far z); these two triangles face up there
            void Quad(int d, int a, int b, int c)
            {
                tris.Add(d); tris.Add(a); tris.Add(b);
                tris.Add(d); tris.Add(b); tris.Add(c);
            }

            /// <summary>
            /// Cells between the lines `xs` and `zs` (each ascending) at height y, sharing their corners (so the tone runs on
            /// smoothly), each corner coloured by `colour` (linear); `skip` leaves out a cell something else covers
            /// (given its corners x0, z0, x1, z1).
            /// </summary>
            public TintGrid Shared(float[] xs, float[] zs, float y, Func<float, float, Color> colour, Func<float, float, float, float, bool> skip = null)
            {
                int o = pos.Count, nx = xs.Length;
                foreach (float z in zs)
                    foreach (float x in xs)
                    {
                        pos.Add(new Vector3(x, y, -z));
                        col.Add(colour(x, z));
                    }
                for (int j = 0; j + 1 < zs.Length; j++)
                    for (int i = 0; i + 1 < nx; i++)
                    {
                        if (skip != null && skip(xs[i], zs[j], xs[i + 1], zs[j + 1])) continue;
                        int a = o + j * nx + i;
                        Quad(a + nx, a, a + 1, a + nx + 1);
                    }
                return this;
            }

            /// <summary>
            /// Columns of cells (a column between each pair of `xs`, its cells between the `zs`) whose corners are their
            /// own column's, so the tone may step from one column to the next (the sheets of a roof) and runs on smoothly
            /// along each; `colour(column, x, z)`.
            /// </summary>
            public TintGrid Columns(float[] xs, float[] zs, float y, Func<int, float, float, Color> colour)
            {
                for (int i = 0; i + 1 < xs.Length; i++)
                {
                    int o = pos.Count;
                    foreach (float z in zs)
                    {
                        pos.Add(new Vector3(xs[i], y, -z));
                        col.Add(colour(i, xs[i], z));
                        pos.Add(new Vector3(xs[i + 1], y, -z));
                        col.Add(colour(i, xs[i + 1], z));
                    }
                    for (int j = 0; j + 1 < zs.Length; j++) Quad(o + 2 * (j + 1), o + 2 * j, o + 2 * j + 1, o + 2 * (j + 1) + 1);
                }
                return this;
            }

            /// <summary>The grid as a mesh, normals up; the builder emptied.</summary>
            public Mesh Build(string name)
            {
                var m = new Mesh { name = name };
                if (pos.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                var up = new List<Vector3>(pos.Count);
                for (int i = 0; i < pos.Count; i++) up.Add(Vector3.up);
                m.SetVertices(pos);
                m.SetNormals(up);
                m.SetColors(col);
                if (surface != Surface.None)
                {
                    var kind = new List<Vector2>(pos.Count);
                    for (int i = 0; i < pos.Count; i++) kind.Add(new Vector2((float)surface, 0));
                    m.SetUVs(0, kind);
                }
                m.SetTriangles(tris, 0);
                m.RecalculateBounds();
                pos.Clear();
                col.Clear();
                tris.Clear();
                return m;
            }
        }

        /// <summary>
        /// Two meshes made for one renderer folded into one (one draw call, one material): a GeoBuilder mesh and a
        /// TintGrid, say. Both have positions, normals and colours, so nothing is lost; the two parts are destroyed.
        /// </summary>
        static Mesh MergeMeshes(string name, Mesh a, Mesh b)
        {
            if (b == null || b.vertexCount == 0)
            {
                DestroyMesh(b);
                a.name = name;
                return a;
            }
            var m = new Mesh { name = name };
            if (a.vertexCount + b.vertexCount > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.CombineMeshes(new[]
            {
                new CombineInstance { mesh = a, transform = Matrix4x4.identity },
                new CombineInstance { mesh = b, transform = Matrix4x4.identity },
            }, true, true);
            m.RecalculateBounds();
            DestroyMesh(a);
            DestroyMesh(b);
            return m;
        }

        static void DestroyMesh(Mesh m)
        {
            if (m == null) return;
            if (Application.isPlaying) Destroy(m);
            else DestroyImmediate(m);
        }

        /// <summary>Grid lines from -`outer` to `outer`: every `step` metres within `inner` of the middle, then `outerSteps` wider cells to each edge.</summary>
        static float[] GridLines(float inner, float step, float outer, int outerSteps)
        {
            var o = new List<float>();
            for (int k = 0; k < outerSteps; k++) o.Add(-outer + (outer - inner) * k / outerSteps);
            for (float v = -inner; v < inner - 0.01f; v += step) o.Add(v);
            for (int k = 0; k <= outerSteps; k++) o.Add(inner + (outer - inner) * k / outerSteps);
            return o.ToArray();
        }

        void BuildSite(SiteLayout L, GameState s)
        {
            int detail = GraphicsQuality.Detail;
            // the leaf cards on the hedges, shrubs and trees (graphics round 8: WorldLeaves; made with the seasons' crowns)
            BeginLeaves(detail);
            var scenery = Sites.SiteDef(s.siteId).scenery;
            bool hub = L.hub;
            var SITE = L.site;
            var B = L.building;
            float sx0 = F(SITE.x0), sx1 = F(SITE.x1), sz0 = F(SITE.z0), sz1 = F(SITE.z1);
            var road = LANES.road;
            float gx0 = F(GATE_OPENING.x0), gx1 = F(GATE_OPENING.x1);
            float spineX = F(LANES.spine.x);

            // --- ground and paving (receive shadows only)
            // open ground, lawns, the road and the asphalt of the yard carry a fine grain; the dock apron and the
            // pavements are concrete slabs; paint goes on top untextured
            var land = new GeoBuilder();
            var pave = new GeoBuilder();
            var g = new GeoBuilder();
            land.Flat(sx1 - sx0, sz1 - sz0, (sx0 + sx1) / 2, 0.01f, (sz0 + sz1) / 2, sitePaving);
            // the verges mown in stripes along their length, a band a mower's width (about 1.5 m) a little lighter, the
            // next a little darker; each verge stops where the next begins, so no two stripes lie in one plane
            void Verge(float ax, float az, float bx, float bz, float y, bool alongX)
            {
                float across = alongX ? bz - az : bx - ax;
                int n = Mathf.Max(1, Mathf.RoundToInt(across / 1.5f));
                for (int k = 0; k < n; k++)
                {
                    float p = (alongX ? az : ax) + across * k / n, q = (alongX ? az : ax) + across * (k + 1) / n;
                    string c = n == 1 ? grass : Shade(grass, k % 2 == 0 ? 1.035 : 0.965);
                    if (alongX) land.Flat(bx - ax, q - p, (ax + bx) / 2, y, (p + q) / 2, c);
                    else land.Flat(q - p, bz - az, (p + q) / 2, y, (az + bz) / 2, c);
                }
            }
            Verge(sx0, sz0, sx1, sz0 + 3, 0.015f, true);
            Verge(sx0, sz0 + 3, sx0 + 3, sz1 - 3.2f, 0.015f, false);
            Verge(sx0, sz1 - 3.2f, gx0, sz1, 0.015f, true);
            foreach (var (la, lb) in new[] { (33.1f, 35.3f), (38.0f, 45.0f) }) land.Flat(lb - la, 1.2f, (la + lb) / 2, 0.018f, 22.5f + 0.6f, grass);
            float rlen = F(road.x1 - road.x0) + 200, rz = F(road.z), rh = F(road.half);
            land.Flat(rlen, rh * 2, 0, 0.02f, rz, P.road);
            pave.Flat(rlen, 2.4f, 0, 0.03f, rz - rh - 1.2f, sidewalk);
            pave.Flat(rlen, 2.4f, 0, 0.03f, rz + rh + 1.2f, sidewalk);
            Verge(-rlen / 2, rz + rh + 2.4f, rlen / 2, rz + rh + 5.0f, 0.02f, true);
            // the open ground: rough grass and meadow round the site (a field's mid green, where 2.2 had a pale, paper-like
            // ground), its tone wandering over tens of metres between lusher hollows and drier, sun-bleached rises (the only
            // variety the ground has on Low, where it carries no grain); fine near the site and coarse out to the edge, and
            // none under the yard, the road or the water, which cover it
            TintGrid groundGrid;
            {
                var fieldLin = Lin(FIELD);
                var lushLin = Lin(FIELD_LUSH);
                var dryLin = Lin(FIELD_DRY);
                float bankZ = sz0 - BANK_OFFSET;
                bool water = scenery == Scenery.river || scenery == Scenery.harbour;
                float farZ = scenery == Scenery.river ? -150 : -260;
                Color Tint(float x, float z)
                {
                    float n = 0.65f * Noise2(x, z, 70, 1) + 0.35f * Noise2(x, z, 23, 2);
                    float lush = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.55f, 0.8f, Noise2(x + 300, z - 170, 46, 3)));
                    float dry = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.58f, 0.85f, Noise2(x - 210, z + 90, 61, 4)));
                    var c = Color.Lerp(Color.Lerp(fieldLin, lushLin, 0.75f * lush), dryLin, 0.6f * dry);
                    return Toned(c, 1 + 0.14f * (n - 0.5f));
                }
                bool Covered(float x0, float z0, float x1, float z1)
                {
                    bool Inside(float ax, float az, float bx, float bz) => x0 >= ax && x1 <= bx && z0 >= az && z1 <= bz;
                    return Inside(sx0, sz0, sx1, sz1) || Inside(-rlen / 2, sz1 + 0.2f, rlen / 2, rz + rh + 5.0f)
                        || (water && Inside(-450, farZ, 450, bankZ));
                }
                var lines = GridLines(176, 8, 450, 7);
                groundGrid = new TintGrid { surface = Surface.Grass }.Shared(lines, lines, 0, Tint, Covered);
            }
            float reach = F(road.x1) + 100, lane0 = spineX - 4.5f, lane1 = spineX + 4.5f;
            land.Flat(lane0 + reach, 1.0f, (lane0 - reach) / 2, 0.02f, sz1 + 0.7f, grass);
            land.Flat(reach - lane1, 1.0f, (lane1 + reach) / 2, 0.02f, sz1 + 0.7f, grass);
            float rx0 = F(road.x0), rx1 = F(road.x1);
            g.Dashed(rx0 - 100, rz, rx1 + 100, rz, 0.22f, 0.035f, laneWhite, 4, 4);
            g.Line(rx0 - 100, rz - rh + 0.35f, rx1 + 100, rz - rh + 0.35f, 0.16f, 0.035f, laneWhite);
            g.Line(rx0 - 100, rz + rh - 0.35f, rx1 + 100, rz + rh - 0.35f, 0.16f, 0.035f, laneWhite);
            for (int i = 0; i < 8; i++) g.Flat(0.7f, 2.2f, spineX - 4.2f + i * 1.2f, 0.04f, rz - rh - 1.2f, laneWhite);
            void Lane(float ax, float az, float bx, float bz) => land.Flat(bx - ax, bz - az, (ax + bx) / 2, 0.02f, (az + bz) / 2, apron);
            var dk = LANES.dock;
            var ai = LANES.aisle;
            float dz = F(dk.z), dh = F(dk.half), az0 = F(ai.z), ah = F(ai.half), cx = F(LANES.connector.x);
            Lane(F(dk.x0) - 4.5f, dz - dh, F(dk.x1) + 4.5f, dz + dh);
            Lane(F(ai.x0) - 4.5f, az0 - ah, F(ai.x1) + 4.5f, az0 + ah);
            Lane(spineX - 4.5f, dz - dh, spineX + 4.5f, sz1 + 3.5f);
            Lane(cx - 4.5f, dz - dh, cx + 4.5f, az0 + ah);
            pave.Flat(F(B.x1 - B.x0), F(APRON.z1 - APRON.z0) + 0.3f, F(B.x0 + B.x1) / 2, 0.02f, F(APRON.z0 + APRON.z1 + 0.3) / 2, dockApron);
            if (hub)
            {
                var nl = HUB.northLane;
                float nz = F(nl.z), nh = F(nl.half);
                Lane(F(nl.x0) - 4.5f, nz - nh, F(nl.x1) + 4.5f, nz + nh);
                Lane(cx - 4.5f, nz - nh, cx + 4.5f, dz - dh);
                pave.Flat(F(B.x1 - B.x0), F(HUB.northApronZ0 - HUB.northApronZ1) + 0.3f, F(B.x0 + B.x1) / 2, 0.02f, F(HUB.northApronZ0 + HUB.northApronZ1 - 0.3) / 2, dockApron);
                g.Dashed(F(nl.x0), nz, F(nl.x1) - 5, nz, 0.18f, 0.03f, laneWhite, 2.4f, 2.2f);
                g.Dashed(cx, nz + 5, cx, dz - 5, 0.18f, 0.03f, laneWhite, 2.4f, 2.2f);
            }
            g.Dashed(F(dk.x0), dz, F(dk.x1) - 5, dz, 0.18f, 0.03f, laneWhite, 2.4f, 2.2f);
            g.Dashed(F(ai.x0), az0, F(ai.x1) - 5, az0, 0.18f, 0.03f, laneWhite, 2.4f, 2.2f);
            g.Dashed(spineX, dz + 5, spineX, az0 - 5, 0.18f, 0.03f, laneWhite, 2.4f, 2.2f);
            g.Dashed(spineX, az0 + 5, spineX, sz1 + 1, 0.18f, 0.03f, laneWhite, 2.4f, 2.2f);
            g.Dashed(cx, dz + 5, cx, az0 - 5, 0.18f, 0.03f, laneWhite, 2.4f, 2.2f);
            float gateZ = F(LANES.gateZ);
            g.Line(spineX + 0.3f, gateZ + 0.5f, spineX + 4.3f, gateZ + 0.5f, 0.4f, 0.035f, laneWhite);
            g.Line(spineX - 4.3f, gateZ - 0.5f, spineX - 0.3f, gateZ - 0.5f, 0.4f, 0.035f, laneWhite);
            // staff footpaths: car park → personnel door, and to the gate booth
            void Path(float ax, float az, float bx, float bz)
            {
                bool horiz = Mathf.Abs(az - bz) < 1e-3f;
                float len = (horiz ? Mathf.Abs(bx - ax) : Mathf.Abs(bz - az)) + 1.4f;
                pave.Flat(horiz ? len : 1.4f, horiz ? 1.4f : len, (ax + bx) / 2, 0.025f, (az + bz) / 2, footpath);
                foreach (float o in new[] { -0.7f, 0.7f })
                    if (horiz) g.Line(ax, az + o, bx, bz + o, 0.08f, 0.03f, laneWhite);
                    else g.Line(ax + o, az, bx + o, bz, 0.08f, 0.03f, laneWhite);
            }
            float px = F(Walkways.FootpathX(L));
            Path(33.0f, 27.4f, px, 27.4f);
            Path(px, 27.4f, px, -16.6f);
            Path(px, -16.6f, F(B.x1) + 0.6f, -16.6f);
            Path(33.0f, 27.4f, 33.0f, gateZ - 4.4f);
            Path(34.0f, gateZ - 4.4f, px, gateZ - 4.4f);
            Path(px, -3.75f, 33.6f, -3.75f);
            Path(31.0f, gateZ - 3.0f, 31.0f, gateZ + 2.6f);
            foreach (double x in STALL_XS) g.Outline(F(x) - 1.85f, F(STALL_Z.north), F(x) + 1.85f, F(STALL_Z.south), 0.14f, 0.035f, stallLine);
            // give way at the gate mouth: a double dashed line across the way out, with its triangle before it (pointing
            // at the drivers coming out), short of the pavement's crossing
            {
                float xo0 = spineX - 4.2f, xo1 = spineX - 0.1f, xm = F(LANES.spine.south);
                foreach (float zz in new[] { sz1 + 0.55f, sz1 + 0.85f }) g.Dashed(xo0, zz, xo1, zz, 0.14f, 0.035f, laneWhite, 0.6f, 0.3f);
                float ta = sz1 - 2.4f, tb = sz1 - 0.4f;
                g.Line(xm, ta, xm - 0.75f, tb, 0.14f, 0.035f, laneWhite);
                g.Line(xm, ta, xm + 0.75f, tb, 0.14f, 0.035f, laneWhite);
                g.Line(xm - 0.75f, tb, xm + 0.75f, tb, 0.14f, 0.035f, laneWhite);
            }
            // drains on the dock aprons, between the doors where the apron falls to them (the standing water after rain
            // gathers round them; a metre off the bays' painted guide line, which runs down the middle between doors), and
            // a few manhole covers in the yard's lanes: under the paint, over the asphalt, each layer 5 mm or more over the
            // last so they keep apart in the depth buffer at the farthest zoom
            {
                void Drain(float x, float z)
                {
                    g.Flat(0.78f, 0.52f, x, 0.024f, z, "#6b7076");
                    g.Flat(0.62f, 0.38f, x, 0.029f, z, "#3d4247");
                    if (detail >= 2) for (int k = -2; k <= 2; k++) g.Line(x + k * 0.12f, z - 0.17f, x + k * 0.12f, z + 0.17f, 0.035f, 0.034f, "#5f656b");
                }
                void Manhole(float x, float z)
                {
                    g.Cyl(0.4f, 0.4f, 0.006f, Seg(12, detail), x, 0.021f, z, "#767b80");
                    g.Cyl(0.33f, 0.33f, 0.006f, Seg(12, detail), x, 0.027f, z, "#53585e");
                }
                for (int k = 0; k + 1 < DOCK_XS.Length; k++) Drain(F((DOCK_XS[k] + DOCK_XS[k + 1]) / 2) + 1, F(APRON.z0) + 3.6f);
                if (hub) for (int k = 0; k + 1 < NORTH_DOCK_XS.Length; k++) Drain(F((NORTH_DOCK_XS[k] + NORTH_DOCK_XS[k + 1]) / 2) + 1, F(HUB.northApronZ0) - 3.6f);
                foreach (var (mx, mz) in new[] { (-50f, dz + 1.6f), (-17f, dz - 2.6f), (14f, dz + 2.4f), (-36f, az0 - 2.2f), (2f, az0 + 2.6f), (spineX + 2.0f, 20f) }) Manhole(mx, mz);
            }
            var groundMesh = OwnedChild(staticRoot, "ground", MergeMeshes("ground", land.Build("ground parts"), groundGrid.Build("ground grid")), GroundMaterial());
            groundMesh.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            OwnedChild(staticRoot, "paving", pave.Build("paving"), PavingMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var paintMesh = OwnedChild(staticRoot, "paint", g.Build("paint"), VertexMaterial());
            paintMesh.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // --- fence
            var f = new GeoBuilder();
            var fm = new GeoBuilder();
            const float fenceH = 2.1f;
            void PostsAlong(float ax, float az, float bx, float bz)
            {
                float len = Mathf.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                int n = Mathf.Max(1, Mathf.RoundToInt(len / 3));
                for (int i = 0; i <= n; i++)
                {
                    float t = (float)i / n;
                    f.Block(0.1f, fenceH, 0.1f, ax + (bx - ax) * t, 0, az + (bz - az) * t, fencePost);
                }
                bool horiz = Mathf.Abs(bz - az) < 1e-3f;
                foreach (float y in new[] { 0.25f, fenceH - 0.05f }) f.Box(horiz ? len : 0.06f, 0.06f, horiz ? 0.06f : len, (ax + bx) / 2, y, (az + bz) / 2, fencePost);
                // the mesh between the rails: a pale panel, mostly see-through (the original's plane at 0.32 opacity, seen
                // from both sides: a box of no thickness, whose face towards the camera is the one drawn)
                fm.Box(horiz ? len : 0, fenceH - 0.3f, horiz ? 0 : len, (ax + bx) / 2, fenceH / 2 + 0.05f, (az + bz) / 2, fenceMesh);
            }
            PostsAlong(sx0, sz0, sx1, sz0);
            PostsAlong(sx0, sz0, sx0, sz1);
            PostsAlong(sx1, sz0, sx1, sz1);
            PostsAlong(sx0, sz1, gx0, sz1);
            PostsAlong(gx1, sz1, sx1, sz1);
            OwnedChild(staticRoot, "fence", f.Build("fence"), SteelMaterial());
            // (as the original's, the mesh casts no shadow)
            OwnedChild(staticRoot, "fence mesh", fm.Build("fence mesh"), FenceMeshMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // --- buildings and props
            var b = new GeoBuilder();
            var lit = new GeoBuilder();
            // after dark: pools of lamplight under the yard's lamps and at the gatehouse
            var pools = new List<PoolSpot>();
            // contact shadows round the warehouse, the gatehouse and what stands in the yard; and, softer, under the trees
            // and shrubs, along the hedges and at the foot of the poles, posts and bollards: the grounding the sun's shadows
            // give, strongest on Low, which draws none (`soft` keeps them from doubling the real shadows elsewhere)
            var contact = new ContactShadows();
            const float CY = 0.045f;
            float soft = detail == 0 ? 1 : 0.55f;
            {
                float T = (float)BUILDING.wall;
                contact.Around(F(B.x0) - T / 2, F(B.z0) - T / 2, F(B.x1) + T / 2, F(B.z1) + T / 2, 2.6f, 0.3f, CY);
            }
            // the bollards either side of each dock door (WorldBuilding's), on the apron
            foreach (var dd in L.docks)
            {
                bool north = dd.side == DockSide.north;
                float zW = north ? F(B.z0) : F(B.z1), dir = north ? -1 : 1;
                foreach (int sd in new[] { -1, 1 }) contact.Disc(F(dd.x) + sd * (F(DOOR_WIDTH) / 2 + 0.95f), zW + dir * 0.75f, 0.55f, 0.32f * soft, CY, 8);
            }
            float hx = spineX + 8, hz = gateZ;
            pools.Add(new PoolSpot(hx - 2.5f, hz + 1.5f, 5.5f));
            b.Block(4, 0.25f, 5, hx, 0, hz, curb);
            b.RBox(3.2f, 2.7f, 4, 0.12f, hx, 1.6f, hz, office, Opt(ao: 0.82f));
            b.Box(3.5f, 0.25f, 4.4f, hx, 3.05f, hz, wallBlue);
            lit.Box(0.06f, 1.0f, 2.6f, hx - 1.62f, 2.0f, hz, window);
            lit.Box(2.2f, 1.0f, 0.06f, hx, 2.0f, hz + 2.02f, window);
            b.Box(0.06f, 0.08f, 1.2f, hx - 1.63f, 1.42f, hz, "#9aa5b7");
            // its sign facing the road, over the window drivers pull up to
            WallSign(staticRoot, "Gatehouse", "All drivers report here", 2.0f, 0.44f, W(hx, 2.69f, hz + 2.07f), Facing(0));
            contact.AroundBox(hx, hz, 4, 5, 1.3f, 0.24f, CY);
            b.Block(0.9f, 0.18f, 9, spineX, 0, hz, curb);
            foreach (float zz in new[] { hz - 4, hz + 4 })
            {
                b.Block(0.22f, 0.9f, 0.22f, spineX, 0.18f, zz, laneYellow);
            }
            contact.AroundBox(spineX, hz, 0.9f, 9, 0.5f, 0.2f * soft, CY);
            b.Block(0.5f, 1.1f, 0.5f, spineX + 5.0f, 0, hz + 0.3f, "#e9edf5");
            b.Block(0.5f, 1.1f, 0.5f, spineX - 5.0f, 0, hz - 0.3f, "#e9edf5");
            foreach (var (px0, pz0) in new[] { (spineX + 5.0f, hz + 0.3f), (spineX - 5.0f, hz - 0.3f) }) contact.AroundBox(px0, pz0, 0.5f, 0.5f, 0.6f, 0.26f * soft, CY);
            b.Block(0.2f, 2.4f, 0.2f, gx0 - 3.6f, 0, sz1 + 1.2f, fencePost);
            b.Block(0.2f, 2.4f, 0.2f, gx0 - 0.6f, 0, sz1 + 1.2f, fencePost);
            foreach (float px0 in new[] { gx0 - 3.6f, gx0 - 0.6f }) contact.Disc(px0, sz1 + 1.2f, 0.45f, 0.28f * soft, CY, 8);
            b.Box(3.6f, 1.2f, 0.18f, gx0 - 2.1f, 2.3f, sz1 + 1.2f, wallBlue);
            // the site sign by the entrance: the company's name and the site's, on the road side and the yard side
            foreach (int side in new[] { 1, -1 })
                WallSign(staticRoot, "WareFlow", Sites.SiteDef(s.siteId).name, 3.36f, 0.84f, W(gx0 - 2.1f, 2.3f, sz1 + 1.2f + side * 0.12f), Facing(side < 0 ? Mathf.PI : 0));
            void Container(float x, float z, float y, string color, float rotY = 0)
            {
                // (chamfered edges that catch the light at the finest detail; a touch of weathering in its tone)
                if (detail >= 2) b.CBlock(6.1f, 2.6f, 2.44f, 0.06f, x, y, z, color, Opt(ao: 0.82f, ry: rotY, vary: 0.04f));
                else b.Block(6.1f, 2.6f, 2.44f, x, y, z, color, Opt(ao: 0.82f, ry: rotY, vary: 0.04f));
                if (y == 0) contact.AroundBox(x, z, 6.1f, 2.44f, 1.2f, 0.26f, CY, rotY != 0);
                for (int k = -2; k <= 2; k++)
                {
                    float off = k * 1.15f;
                    b.Box(0.08f, 2.4f, 2.48f, x + Mathf.Cos(rotY) * off, y + 1.3f, z - Mathf.Sin(rotY) * off, Shade(color, 0.82), Opt(ry: rotY, ao: 0.9f));
                }
            }
            void DropTrailer(float tx, float tz, bool red)
            {
                b.Block(12.5f, 3.0f, 2.5f, tx, 1.1f, tz, trailerWhite, Opt(ao: 0.86f));
                contact.AroundBox(tx, tz, 12.5f, 2.5f, 1.0f, 0.2f, CY);
                b.Box(12.6f, 0.35f, 2.55f, tx, 3.0f, tz, red ? hullRed : craneBlue);
                foreach (float x in new[] { tx - 4.6f, tx - 3.4f }) b.Cyl(0.5f, 0.5f, 2.6f, detail == 0 ? 8 : 10, x, 0.5f, tz, tyre, Opt(rx: Mathf.PI / 2));
                b.Block(0.15f, 1.1f, 0.15f, tx + 5.4f, 0, tz - 0.9f, "#8e98ab");
                b.Block(0.15f, 1.1f, 0.15f, tx + 5.4f, 0, tz + 0.9f, "#8e98ab");
            }
            if (hub)
            {
                float fz = sz0 + 3.6f;
                if (scenery == Scenery.harbour)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        Container(22 + k * 8, fz, 0, trailerWhite);
                        b.Box(0.9f, 1.4f, 0.5f, 22 + k * 8 + 3.3f, 1.3f, fz, "#5b7fd6");
                    }
                    Container(22, fz, 2.62f, trailerWhite);
                }
                else if (scenery == Scenery.interstate) for (int k = 0; k < 2; k++) DropTrailer(16 + k * 14, fz, k == 1);
                else
                {
                    Container(22, fz, 0, container1);
                    Container(22, fz, 2.62f, container3);
                    Container(30, fz, 0, container2);
                    Container(38, fz, 0, container1);
                }
                foreach (var (x, z) in new[] { (40.5f, -18f), (42f, -18f), (40.5f, -20f) })
                {
                    CargoModels.Pallet(b, x, 0, z);
                    CargoModels.LoadInto(b, LoadStyle.cartons, x, 0, z, carton);
                    contact.AroundBox(x, z, 1.2f, 1.0f, 0.6f, 0.26f, CY);
                }
                for (int k = 0; k < 5; k++) CargoModels.Pallet(b, 42, k * CargoModels.PALLET_TOP, -28);
                contact.AroundBox(42, -28, 1.2f, 1.0f, 0.6f, 0.26f, CY);
            }
            else
            {
                if (scenery == Scenery.harbour)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        Container(22 + (k % 2) * 8, -45 + (k / 2) * 2.7f, 0, trailerWhite);
                        b.Box(0.9f, 1.4f, 0.5f, 22 + (k % 2) * 8 + 3.3f, 1.3f, -45 + (k / 2) * 2.7f, "#5b7fd6");
                    }
                    Container(22, -45, 2.62f, trailerWhite);
                    foreach (float z in new[] { -46f, -42f }) b.Block(0.35f, 1.2f, 0.35f, 36, 0, z, "#9aa5b7");
                }
                else if (scenery == Scenery.interstate) for (int k = 0; k < 3; k++) DropTrailer(30, -46 + k * 3.4f, k == 1);
                else
                {
                    Container(22, -44, 0, container1);
                    Container(22, -41.3f, 0, container2);
                    Container(22, -44, 2.62f, container3);
                    Container(30, -46, 0, container2);
                    Container(30, -43.3f, 0, container1);
                    Container(38, -38, 0, container3, Mathf.PI / 2);
                }
                foreach (var (x, z) in new[] { (18.5f, -18f), (20f, -18f), (18.5f, -20f) })
                {
                    CargoModels.Pallet(b, x, 0, z);
                    CargoModels.LoadInto(b, LoadStyle.cartons, x, 0, z, carton);
                    contact.AroundBox(x, z, 1.2f, 1.0f, 0.6f, 0.26f, CY);
                }
                for (int k = 0; k < 5; k++) CargoModels.Pallet(b, 24, k * CargoModels.PALLET_TOP, -28);
                contact.AroundBox(24, -28, 1.2f, 1.0f, 0.6f, 0.26f, CY);
            }
            // landscaping round the edges: a kerb along each verge, a clipped hedge, the office's lawns, kerb stones along the
            // road's pavements and low shrubs by the gatehouse, the site sign and the office
            {
                // (chamfered at the finest detail, so their edges catch the light)
                void Stone(float w, float h, float d, float x, float z)
                {
                    if (detail >= 2) b.CBlock(w, h, d, 0.025f, x, 0, z, curb, Opt(top: 1.04f));
                    else b.Block(w, h, d, x, 0, z, curb, Opt(top: 1.04f));
                }
                void Kerb(float ax, float az, float bx, float bz)
                {
                    bool horiz = Mathf.Abs(az - bz) < 1e-3f;
                    float len = horiz ? Mathf.Abs(bx - ax) : Mathf.Abs(bz - az);
                    Stone(horiz ? len : 0.2f, 0.13f, horiz ? 0.2f : len, (ax + bx) / 2, (az + bz) / 2);
                }
                // the road's kerbs stand a hand's height over the carriageway, on the pavement side of its edge, and drop
                // over the gate's bellmouth, wide enough for the lorries' swept turns in and out (TruckRoutes' 7.5 m fillets)
                float kn = rz - rh - 0.08f, ks = rz + rh + 0.08f;
                const float MOUTH = 8;
                Stone(spineX - MOUTH + rlen / 2, 0.1f, 0.16f, (spineX - MOUTH - rlen / 2) / 2, kn);
                Stone(rlen / 2 - (spineX + MOUTH), 0.1f, 0.16f, (spineX + MOUTH + rlen / 2) / 2, kn);
                Stone(rlen, 0.1f, 0.16f, 0, ks);
                var rh2 = Rng(13);
                int hedgeSeed = 0;
                void Hedge(float ax, float az, float bx, float bz)
                {
                    float len = Mathf.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                    // a clipped hedge: rounded runs about 3 m long, each its own height and tone, darker at its foot and
                    // catching the sun on top, with lumps of growth along its top and sides at the finer details
                    var ho = Opt(ao: 0.6f, top: 1.05f, vary: 0.04f);
                    ho.surface = Surface.Grass;
                    int runs = Mathf.Max(1, Mathf.RoundToInt(len / 3));
                    float ang = -Mathf.Atan2(bz - az, bx - ax);
                    for (int i = 0; i < runs; i++)
                    {
                        float t = (i + 0.5f) / runs, k = (float)rh2();
                        float hx2 = ax + (bx - ax) * t, hz2 = az + (bz - az) * t;
                        float hh = 1.0f + k * 0.16f;
                        string c = k < 0.4f ? hedge : k < 0.75f ? Shade(hedge, 1.06) : Shade(hedgeLight, 0.96);
                        var o = ho;
                        o.ry = ang;
                        // (graphics round 8: with sprays of leaves on it, WorldLeaves, the clipped box is their shaded inside)
                        string cb = LeafCardsOn ? Shade(c, 0.72) : c;
                        if (detail >= 1) b.CBox(len / runs + 0.12f, hh, 0.95f, 0.22f, hx2, hh / 2, hz2, cb, o);
                        else b.Box(len / runs + 0.12f, hh, 0.95f, hx2, hh / 2, hz2, cb, o);
                        float ta = (float)i / runs, tb = (float)(i + 1) / runs;
                        HedgeCards(ax + (bx - ax) * ta, az + (bz - az) * ta, ax + (bx - ax) * tb, az + (bz - az) * tb, hh, 0.95f, Palette.Hex(c).linear);
                        // (the leaf cards make its top uneven: no lumps of growth with them)
                        if (detail < 2 || LeafCardsOn) continue;
                        int lumps = 2;
                        for (int j = 0; j < lumps; j++)
                        {
                            float tj = (i + (j + 0.5f) / lumps) / runs, kj = (float)rh2();
                            float lx = ax + (bx - ax) * tj, lz = az + (bz - az) * tj;
                            float side = (j % 2 == 0 ? 1 : -1) * 0.12f;
                            float nx2 = -(bz - az) / Mathf.Max(1e-3f, len), nz2 = (bx - ax) / Mathf.Max(1e-3f, len);
                            b.Blob(0.38f + kj * 0.12f, lx + nx2 * side, hh - 0.12f, lz + nz2 * side, kj < 0.5f ? Shade(c, 1.06) : c, 0.16f, ++hedgeSeed, 6, 4, ho);
                        }
                    }
                    // its shadow along both sides
                    if (len > 1e-3f)
                    {
                        float nx = -(bz - az) / len, nz = (bx - ax) / len;
                        foreach (int sd in new[] { -1, 1 })
                            contact.Edge(ax + sd * nx * 0.35f, az + sd * nz * 0.35f, bx + sd * nx * 0.35f, bz + sd * nz * 0.35f, sd * nx, sd * nz, 0.9f, 0.22f * soft, CY);
                    }
                }
                var rs = Rng(61);
                int shrubSeed = 500;
                void Shrubs(float x, float z, int n, float spread)
                {
                    var so = Opt(ao: 0.66f, top: 1.06f, vary: 0.05f);
                    for (int k = 0; k < n; k++)
                    {
                        float a = (float)rs() * Mathf.PI * 2, dd = (float)rs() * spread;
                        float r = 0.3f + (float)rs() * 0.2f;
                        float px0 = x + Mathf.Cos(a) * dd, pz0 = z + Mathf.Sin(a) * dd;
                        string c = k % 3 == 0 ? hedgeLight : k % 3 == 1 ? "#5d9a45" : Shade(hedge, 1.1);
                        string cs = LeafCardsOn ? Shade(c, 0.6) : c;
                        float rc = LeafCardsOn ? r * 0.75f : r;
                        if (detail >= 1) b.Blob(rc, px0, r * 0.7f, pz0, cs, 0.14f, ++shrubSeed, 7, 5, so);
                        else b.Sphere(rc, px0, r * 0.7f, pz0, cs, 6, 4, so);
                        ShrubCards(px0, r * 0.7f, pz0, r, Palette.Hex(c).linear);
                    }
                    contact.Disc(x, z, spread + 0.75f, 0.24f * soft, CY, 8);
                }
                // south of the gatehouse by the fence, round the site sign's posts, and at the outer ends of the office's lawns
                Shrubs(hx - 1.2f, hz + 3.1f, 3, 0.35f);
                Shrubs(hx + 1.3f, hz + 3.1f, 3, 0.35f);
                Shrubs(gx0 - 3.9f, sz1 + 0.7f, 3, 0.4f);
                Shrubs(gx0 - 0.3f, sz1 + 0.7f, 3, 0.4f);
                Shrubs(33.3f, 23.1f, 2, 0.25f);
                Shrubs(44.8f, 23.1f, 2, 0.25f);
                float vx = sx0 + 3, vzN = sz0 + 3, vzS = sz1 - 3.2f, laneEdge = dz - dh, laneEnd = az0 + ah;
                Kerb(vx, vzN, sx1, vzN);
                Kerb(vx, vzN, vx, laneEdge - 0.2f);
                Kerb(vx, laneEnd + 0.2f, vx, vzS);
                Kerb(sx0, vzS, gx0, vzS);
                Hedge(sx0 + 2.2f, sz0 + 1.5f, sx1 - 2.2f, sz0 + 1.5f);
                Hedge(sx0 + 1.5f, sz0 + 3.4f, sx0 + 1.5f, laneEdge - 1.6f);
                Hedge(sx0 + 1.5f, laneEnd + 1.2f, sx0 + 1.5f, sz1 - 2.4f);
                Hedge(sx0 + 3.0f, sz1 - 1.5f, gx0 - 6.5f, sz1 - 1.5f);
                foreach (var (a, c) in new[] { (33.1f, 35.3f), (38.0f, 45.0f) }) Hedge(a + 0.5f, 22.5f + 0.55f, c - 0.5f, 22.5f + 0.55f);
            }
            // light poles, each on a plinth, the lamp head glowing after dark (vertex glow, so it can bloom)
            void Pole(float x, float z, int dir)
            {
                b.Cyl(0.2f, 0.24f, 0.3f, Seg(8, detail), x, 0.15f, z, "#9ba1a7");
                b.Cyl(0.09f, 0.12f, 7.5f, Seg(8, detail), x, 3.75f, z, "#a9afb5");
                b.Box(1.6f, 0.1f, 0.12f, x + dir * 0.7f, 7.45f, z, "#a9afb5");
                // (a warm white, so the head glows the colour of the pool it throws)
                b.Box(0.7f, 0.16f, 0.36f, x + dir * 1.4f, 7.38f, z, "#f4eee2", Opt(glow: 1));
                pools.Add(new PoolSpot(x + dir * 1.4f, z, 7.5f));
                contact.Disc(x, z, 0.75f, 0.3f * soft, CY, 8);
            }
            foreach (float x in new[] { -48f, -28f, -8f, 12f }) Pole(x, dz + dh + 0.8f, 1);
            foreach (float x in new[] { -48f, -24f, 0f }) Pole(x, az0 + ah + 0.8f, -1);
            Pole(spineX + 5.2f, 28, 1);
            if (hub) foreach (float x in new[] { -44f, -24f, -4f, 16f }) Pole(x, F(HUB.northLane.z - HUB.northLane.half) - 0.8f, 1);
            // trees, grown to a tree's size (5 to 7 m): broadleaves on a tapered trunk with a root flare, three limbs reaching
            // out of its top and a crown of overlapping lumpy lobes round an oval, the odd conifer of five tiers, columnar
            // trees and birches with their pale marked trunks and airy crowns; every crown darkens towards its underside,
            // catches the sun on top and has a soft shadow under it. Trees across the road are built coarser, and the
            // Graphics setting's detail coarsens all of them (fewer lobes and facets).
            var rand = Rng(7);
            // the broadleaves' crowns, their bare branches and their fallen leaves go to the seasons' own meshes (WorldSeasons)
            BeginSeasons(detail);
            int crownW = detail >= 2 ? 10 : detail == 1 ? 8 : 7, crownH = detail >= 2 ? 8 : detail == 1 ? 6 : 5;
            int trunkSeg = detail == 0 ? 5 : 7;
            var crown = Opt(ao: 0.68f, top: 1.06f);
            crown.surface = Surface.Grass;
            var bark = Opt(ao: 0.8f);
            bark.surface = Surface.Wood;
            int treeSeed = 0;
            void Limb(float bx, float by, float bz, float len, float r0, float r1, float lean, float dir)
            {
                // a cylinder leaning `lean` from upright towards `dir`, its foot at (bx, by, bz)
                float ux = -Mathf.Sin(lean) * Mathf.Cos(dir), uy = Mathf.Cos(lean), uz = Mathf.Sin(lean) * Mathf.Sin(dir);
                var o = Opt(rz: lean, ry: dir, ao: 0.85f);
                o.surface = Surface.Wood;
                b.Cyl(r1, r0, len, trunkSeg, bx + ux * len / 2, by + uy * len / 2, bz + uz * len / 2, trunk, o);
            }
            void Tree(float x, float z, float scale = 1, bool far = false)
            {
                double kind = rand();
                float sc = scale * (0.85f + (float)rand() * 0.35f);
                string col = rand() < 0.33 ? treeLight : rand() < 0.5 ? treeDark : tree;
                int cw = far ? (detail == 0 ? 6 : 7) : crownW, ch = far ? (detail == 0 ? 4 : 5) : crownH;
                int cw2 = Mathf.Max(6, cw - 2), ch2 = Mathf.Max(4, ch - 2);
                int lobes = far ? (detail >= 2 ? 4 : 3) : detail >= 2 ? 6 : detail == 1 ? 5 : 4;
                int seed = ++treeSeed * 7;
                float turn = (float)rand() * Mathf.PI * 2;
                // (the far ones only on Low, where nothing else grounds them)
                if (detail == 0 || !far) contact.Disc(x, z, 2.1f * sc, 0.2f * soft, CY, 8);
                if (kind < 0.2)
                {
                    // a conifer: five tiers narrowing up a short trunk, each darker at its foot
                    b.Cyl(0.12f * sc, 0.17f * sc, 1.3f * sc, trunkSeg, x, 0.65f * sc, z, trunk, bark);
                    int cs = far || detail == 0 ? 6 : 9;
                    var needles = Opt(ao: 0.74f);
                    needles.surface = Surface.Grass;
                    for (int t = 0; t < 5; t++)
                    {
                        float r = (1.55f - t * 0.27f) * sc, y = (1.55f + t * 1.05f) * sc;
                        string tc = t % 2 == 0 ? treeDark : Shade(treeDark, 1.08);
                        // (with sprays of needles round it, graphics round 8's WorldLeaves, the tier is their denser core)
                        b.Cone(LeafCardsOn ? r * 0.8f : r, 1.6f * sc, cs, x, y, z, LeafCardsOn ? Shade(tc, 0.6) : tc, needles);
                        NeedleTier(x, y, -z, r, 1.6f * sc, Palette.Hex(tc).linear, far);
                    }
                    return;
                }
                if (kind < 0.3)
                {
                    // a columnar tree: a tall narrow crown of stacked lobes up a short trunk (a poplar: its stem runs on up
                    // through the crown, bare in winter)
                    b.Cyl(0.11f * sc, 0.16f * sc, 1.5f * sc, trunkSeg, x, 0.75f * sc, z, trunk, bark);
                    string cc = Shade(col, 0.92);
                    SeasonTreeBegin(2, cc, seed);
                    int n = far ? 3 : 5;
                    for (int k = 0; k < n; k++)
                    {
                        float t = (float)k / (n - 1);
                        float r = Mathf.Lerp(0.95f, 0.5f, t) * sc;
                        SeasonLobe(r, x + 0.06f * sc * Mathf.Sin(k * 2.1f), (2.1f + t * 3.6f) * sc, z + 0.06f * sc * Mathf.Cos(k * 1.7f), Shade(cc, 1 + 0.04f * k), 0.1f, seed + k, cw2, ch2, crown, 0.3f + 0.7f * t);
                    }
                    b.Cyl(0.05f * sc, 0.11f * sc, 4.6f * sc, trunkSeg, x, 3.8f * sc, z, trunk, bark);
                    SeasonBranches(2, x, z, 1.9f * sc, 3.8f * sc, sc, turn, far);
                    SeasonLeavesUnder(x, z, sc * 0.7f, far);
                    return;
                }
                if (kind < 0.42)
                {
                    // a birch: a slender pale trunk with dark marks, two thin limbs, an airy crown of small light lobes
                    var pale = Opt(ao: 0.85f);
                    pale.surface = Surface.Wood;
                    b.Cyl(0.08f * sc, 0.12f * sc, 4.0f * sc, trunkSeg, x, 2.0f * sc, z, "#e2dfd5", pale);
                    if (detail >= 2 && !far) foreach (float my in new[] { 0.7f, 1.35f, 1.9f, 2.6f, 3.2f }) b.Cyl(0.1f * sc, 0.1f * sc, 0.05f * sc, trunkSeg, x, my * sc, z, "#4a4640");
                    if (!far) for (int k = 0; k < 2; k++) Limb(x, 2.6f * sc, z, 1.3f * sc, 0.06f * sc, 0.03f * sc, 0.6f, turn + k * 2.8f);
                    string bc = Shade(treeLight, 1.04);
                    SeasonTreeBegin(1, bc, seed);
                    int n = Mathf.Max(3, lobes - 2);
                    for (int k = 0; k < n; k++)
                    {
                        float a = turn + k * 2.4f, rr = (0.55f + 0.25f * (k % 2)) * sc;
                        float py = (3.4f + 1.4f * ((k * 0.37f) % 1)) * sc;
                        SeasonLobe(rr, x + Mathf.Cos(a) * 0.65f * sc, py, z + Mathf.Sin(a) * 0.65f * sc, Shade(bc, 0.95 + 0.04 * (k % 3)), 0.14f, seed + k, cw2, ch2, crown, (float)k / n);
                    }
                    SeasonBranches(1, x, z, 2.7f * sc, 1.9f * sc, sc, turn, far);
                    SeasonLeavesUnder(x, z, sc * 0.8f, far);
                    return;
                }
                // a broadleaf
                float th = 2.2f * sc;
                b.Cyl(0.14f * sc, 0.21f * sc, th, trunkSeg, x, th / 2, z, trunk, bark);
                if (!far && detail >= 1) b.Cyl(0.21f * sc, 0.32f * sc, 0.28f * sc, trunkSeg, x, 0.14f * sc, z, trunk, bark);
                if (!far) for (int k = 0; k < 3; k++) Limb(x, th - 0.1f * sc, z, 1.6f * sc, 0.11f * sc, 0.05f * sc, 0.55f, turn + k * 2.1f);
                // the crown: lobes round an oval about the limbs' ends, the biggest in the middle, lighter towards the top
                // (each lobe its own part of the seasons' crown mesh: it thins away in autumn and fills again in spring)
                float cy = th + 1.75f * sc;
                SeasonTreeBegin(0, col, seed);
                SeasonLobe(1.25f * sc, x, cy, z, col, 0.1f, seed, cw, ch, crown, 0);
                for (int k = 0; k < lobes - 1; k++)
                {
                    float a = turn + k * (Mathf.PI * 2 / (lobes - 1)) + 0.4f * Mathf.Sin(k * 1.3f);
                    bool upper = k % 2 == 1;
                    float rad = (upper ? 0.85f : 1.25f) * sc, rr = (upper ? 0.8f : 0.92f) * sc;
                    float py = cy + (upper ? 0.75f : -0.15f) * sc;
                    SeasonLobe(rr, x + Mathf.Cos(a) * rad, py, z + Mathf.Sin(a) * rad, Shade(col, upper ? 1.08 : 0.94), 0.11f, seed + 1 + k, cw2, ch2, crown, upper ? 0.8f : 0.45f);
                }
                if (kind > 0.7) SeasonLobe(0.7f * sc, x + 0.1f * sc, cy + 1.25f * sc, z + 0.1f * sc, Shade(col, 1.1), 0.1f, seed + 9, cw2, ch2, crown, 1);
                // the branches and twigs the leaves hide in summer, out to the crown's edge
                SeasonBranches(0, x, z, th - 0.1f * sc, 2.0f * sc, sc, turn, far);
                SeasonLeavesUnder(x, z, sc, far);
            }
            for (float x = rx0; x <= rx1; x += 9)
            {
                if (Mathf.Abs(x - spineX) < 9) continue;
                Tree(x, rz + rh + 3.6f, 1, true);
                if (x < gx0 - 5 || x > gx1 + 5) Tree(x + 4, sz1 + 1.9f, 0.85f);
            }
            for (float z = sz0 + 4; z < sz1 - 4; z += 8) Tree(sx0 - 3.5f, z, 1.1f);
            for (float x = sx0 + 4; x < sx1; x += 8) Tree(x, sz0 - 3.5f, 1.1f);
            for (float z = sz0 + 4; z < sz1; z += 9) Tree(sx1 + 3.5f, z, 1.05f);
            // (the two by the car park's row beside the gatehouse stand south of its bays, clear of the cars)
            foreach (var (x, z) in new[] { (-58f, 20f), (-58f, 28f), (-58f, -6f), (-58f, -30f), (-58f, -44f), (44.4f, 47.0f), (39.6f, 47.0f), (44f, -24f), (44f, -8f), (16f, -50f) })
            {
                if (hub && ((x == -58 && z < 4) || (x == 16 && z == -50))) continue;
                Tree(x, z, 1);
            }
            EndSeasons(staticRoot);
            // the town's blocks round the site: each in one of five pale tones, its roof darker behind a parapet with a plant
            // room or two on it, a band of windows round every floor; after dark single windows or short runs of them are
            // lit here and there on the faces the site sees (they glow in their own colour, warm or cool), in place of
            // whole floors lit all round
            var rc = Rng(17);
            var rt = Rng(29);
            string[] blockTones = { cityBlock, "#e6e3dc", "#dfe4e7", "#e9e7e1", "#d8dcd9" };
            float litShare = detail >= 2 ? 1 : detail == 1 ? 0.75f : 0.5f;
            // (a lit pane's colour is close to the window band's, so by day it is just another window; its glow, warm or
            // cool, is what shows after dark)
            var lamp = Opt(glow: 1);
            void CityBlock(float x, float z, float w, float d, float h)
            {
                string tone = blockTones[Mathf.Min(blockTones.Length - 1, (int)(rt() * blockTones.Length))];
                var wall = Opt(ao: 0.86f, top: detail >= 1 ? 0.8f : 0);
                wall.surface = Surface.Masonry;
                b.Block(w, h, d, x, 0, z, tone, wall);
                // the faces towards the middle of the site on each axis
                float fx = x > -8 ? -1 : 1, fz = z > -20 ? -1 : 1;
                if (detail >= 1)
                {
                    // a darker plinth and a cornice under the roof's edge
                    b.Block(w + 0.08f, 0.9f, d + 0.08f, x, 0, z, Shade(tone, 0.8), wall);
                    b.Block(w + 0.3f, 0.22f, d + 0.3f, x, h - 0.5f, z, Shade(tone, 1.04));
                }
                for (float y = 2.2f; y < h - 1; y += 3)
                {
                    var glaze = Opt(gloss: 0.8f);
                    glaze.surface = Surface.Glass;
                    b.Box(w + 0.05f, 1.1f, d * 0.86f, x, y, z, cityWindow, glaze);
                    b.Box(w * 0.86f, 1.1f, d + 0.05f, x, y, z, cityWindow, glaze);
                    if (detail >= 2)
                    {
                        // a sill under each band on the two faces the site sees
                        b.Box(0.14f, 0.08f, d * 0.88f, x + fx * (w / 2 + 0.06f), y - 0.58f, z, Shade(tone, 1.05));
                        b.Box(w * 0.88f, 0.08f, 0.14f, x, y - 0.58f, z + fz * (d / 2 + 0.06f), Shade(tone, 1.05));
                    }
                    for (int face = 0; face < 2; face++)
                    {
                        bool xFace = face == 0;
                        float span = (xFace ? d : w) * 0.86f;
                        int slots = Mathf.Max(1, Mathf.FloorToInt(span / 1.6f));
                        float slot = span / slots;
                        for (int run = 0; run < 2; run++)
                        {
                            double roll = rc(), at = rc(), len = rc(), warm = rc();
                            if (roll >= (run == 0 ? 0.55 : 0.25) * litShare) continue;
                            int s0 = Mathf.Min(slots - 1, (int)(at * slots));
                            int n = Mathf.Min(slots - s0, 1 + (int)(len * 3));
                            float off = -span / 2 + (s0 + n / 2f) * slot, paneLen = n * slot - 0.3f;
                            string pane = warm < 0.6 ? "#cbc3ad" : "#bfcad0";
                            if (xFace) b.Box(0.03f, 0.85f, paneLen, x + fx * (w / 2 + 0.04f), y, z + off, pane, lamp);
                            else b.Box(paneLen, 0.85f, 0.03f, x + off, y, z + fz * (d / 2 + 0.04f), pane, lamp);
                        }
                    }
                }
                // the plant on the roof (drawn for the finer details; the dice are thrown either way, so the blocks' tones
                // and windows are the same at every detail)
                int units = 1 + (int)(rt() * 2.2);
                var plant = new (float x, float z, float w, float h, float d)[units];
                for (int k = 0; k < units; k++) plant[k] = (x + ((float)rt() - 0.5f) * (w - 4), z + ((float)rt() - 0.5f) * (d - 4), 1.6f + (float)rt() * 1.6f, 0.9f + (float)rt() * 0.9f, 1.4f + (float)rt());
                if (detail >= 1)
                {
                    const float pt = 0.18f, ph = 0.55f;
                    const string parapet = "#dcdedd";
                    b.Block(w + 0.1f, ph, pt, x, h, z - d / 2 + pt / 2 - 0.05f, parapet);
                    b.Block(w + 0.1f, ph, pt, x, h, z + d / 2 - pt / 2 + 0.05f, parapet);
                    b.Block(pt, ph, d - 2 * pt + 0.1f, x - w / 2 + pt / 2 - 0.05f, h, z, parapet);
                    b.Block(pt, ph, d - 2 * pt + 0.1f, x + w / 2 - pt / 2 + 0.05f, h, z, parapet);
                    for (int k = 0; k < units; k++) b.Block(plant[k].w, plant[k].h, plant[k].d, plant[k].x, h, plant[k].z, k == 0 ? hvac : "#c9cdd0", Opt(ao: 0.85f));
                }
                else b.Block(w + 0.2f, 0.4f, d + 0.2f, x, h, z, "#dcdedd");
            }
            var r2 = Rng(42);
            for (float x = -150; x <= 150; x += 26)
            {
                float h = 6 + (float)r2() * 14;
                CityBlock(x + (float)r2() * 6, 84 + (float)r2() * 6, 14 + (float)r2() * 6, 12 + (float)r2() * 6, h);
                if (r2() > 0.4) CityBlock(x + 8, 112 + (float)r2() * 10, 12, 12, 5 + (float)r2() * 10);
            }
            for (float z = -140; z <= 30; z += 30)
            {
                bool clear = scenery == Scenery.city || z > sz0 - 12;
                if (clear) CityBlock(-100 - (float)r2() * 10, z, 16, 18, 5 + (float)r2() * 12);
                if (scenery != Scenery.harbour && scenery != Scenery.interstate) CityBlock(90 + (float)r2() * 10, z + 8, 16, 16, 5 + (float)r2() * 12);
            }
            if (scenery == Scenery.city) for (float x = -60; x <= 60; x += 34) CityBlock(x, -100 - (float)r2() * 8, 18, 14, 6 + (float)r2() * 10);
            OwnedChild(staticRoot, "props", b.Build("props"), VertexMaterial());
            if (!contact.Empty) contact.Build(staticRoot, "Yard contact shadows");
            if (!lit.Empty) OwnedChild(staticRoot, "windows", lit.Build("windows"), GlowMaterial());
            YardDecals();
            // (the lamp heads stand 7.4 m up on their poles)
            LightPools(staticRoot, pools, "Yard lamplight", 7.3f);
            // the surroundings that depend on the site: the river, the harbour or the interstate (WorldScenery)
            if (scenery == Scenery.river) BuildRiver(sz0);
            else if (scenery == Scenery.harbour) BuildHarbour(sz0);
            else if (scenery == Scenery.interstate) BuildInterstate(sz0);
        }
    }
}
