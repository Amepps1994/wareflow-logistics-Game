using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Layout.Conveyors;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The inbound conveyors (the original `render/layers/conveyors.ts`): roller lines from the dock doors up over the
    /// aisles to the sorting area, silver rollers between teal side frames, with the boom that reaches into a docked
    /// trailer, a scan arch and a scanning station inside each door, hangers to the roof for the overhead runs (legs at
    /// the parcel hub, never where a forklift drives or someone walks), legs for the low ones, and a chute down to each sort
    /// lane. The loads on the line are drawn as what they are made of (post sacks, parcels, or cartons in the product's
    /// colour) moving along it; the rollers under a stretch that carries a load turn with it; at the hub the run over the
    /// chutes is a loop sorter whose tilt trays go round at the line's speed while the game runs.
    /// </summary>
    public sealed partial class WorldView
    {
        const string C_FRAME = "#1f6e64", C_RAIL = "#2f9483", C_ARCH = "#244a46", C_ROLLER = "#c9ced4", C_BED = "#2a2f37", C_HANGER = "#8e959c", C_TRACK = "#2d343e";
        const float BED_H = 0.12f, ROLLER_R = 0.026f, ROLLER_PITCH = 0.32f, ROLLER_STEP = 0.55f;
        const float TRAY_PITCH = 0.62f, TRAY_LEN = 0.52f, TRAY_W = 0.72f, TRAY_MAX_STEP = 0.27f;
        const string TRAY_COLOR = "#56657a", TRAY_LIP = "#3d4757";
        const float LEG_STEP = 3.2f, LEG_OUT = 0.14f;
        const int MAX_PIECES = 360;
        static readonly int BOOM_ROLLERS = (int)Math.Floor(CONVEYOR.boom / ROLLER_PITCH);
        static readonly string[] PARCEL_COLORS = { "#c99c66", "#e3c093", "#f2f2ee", "#d9b07c" };

        sealed class RollerSpec
        {
            public string seg;
            public Vector3 at;
            public float yaw, pitch;
            public Transform t;
        }

        sealed class Boom
        {
            public Transform mesh;
            public float x, wallZ, outv;
            public int dir, shown;
            public readonly List<Transform> rollers = new List<Transform>();
        }

        Transform lineRoot, pieceRoot;
        string lineKey = "";
        ConveyorNet net;
        readonly List<RollerSpec> rollerSpecs = new List<RollerSpec>();
        readonly Dictionary<string, Boom> booms = new Dictionary<string, Boom>();
        readonly Dictionary<string, float> rollerPhase = new Dictionary<string, float>();
        Dictionary<string, (string seg, double at)> lastAt = new Dictionary<string, (string, double)>();
        Dictionary<string, (string seg, double at)> seenAt = new Dictionary<string, (string, double)>();
        readonly Dictionary<string, double> segMoved = new Dictionary<string, double>();
        readonly Dictionary<string, List<Transform>> piecePool = new Dictionary<string, List<Transform>>();
        /// <summary>Each frame's loads on the line by kind and the stretches whose rollers turned (kept, and cleared each frame).</summary>
        readonly Dictionary<string, int> pieceCounts = new Dictionary<string, int>();
        readonly HashSet<string> turnedSegs = new HashSet<string>();
        readonly List<Transform> trays = new List<Transform>();
        ConveyorSegment trayLoop;
        double trayAt, trayTime = -1;
        SiteLayout lineLayout;
        static Mesh rollerMesh, trayMesh;
        static readonly Dictionary<string, Mesh> pieceMeshes = new Dictionary<string, Mesh>();
        static readonly Dictionary<string, Material> pieceMats = new Dictionary<string, Material>();

        // ------------------------------------------------------------------ helpers

        /// <summary>A rotation given as three.js's Euler XYZ in the plan's frame, as Unity's (rotations about x and y flip under the mirror).</summary>
        static Quaternion ThreeRot(double rx, double ry, double rz) =>
            Quaternion.AngleAxis((float)(-rx * Mathf.Rad2Deg), Vector3.right) * Quaternion.AngleAxis((float)(-ry * Mathf.Rad2Deg), Vector3.up) * Quaternion.AngleAxis((float)(rz * Mathf.Rad2Deg), Vector3.forward);

        /// <summary>The rotation that lays a box along a direction of travel (yaw about y, pitch up), in GeoBuilder's terms.</summary>
        static GeoBuilder.PartOpts Along(double yaw, double pitch) => new GeoBuilder.PartOpts { ry = (float)-yaw, rz = (float)pitch };

        static Mesh RollerMesh(float len)
        {
            if (rollerMesh != null) return rollerMesh;
            var b = new GeoBuilder();
            b.Cyl(ROLLER_R, ROLLER_R, len, 8, 0, 0, 0, C_ROLLER, new GeoBuilder.PartOpts { rx = Mathf.PI / 2 });
            b.Box(ROLLER_R * 0.9f, ROLLER_R * 0.5f, len * 0.94f, 0, ROLLER_R * 0.82f, 0, "#5d636b");
            return rollerMesh = b.Build("Roller");
        }

        static Mesh TrayMesh()
        {
            if (trayMesh != null) return trayMesh;
            var b = new GeoBuilder();
            b.Box(TRAY_LEN, 0.03f, TRAY_W, 0, -0.015f, 0, TRAY_COLOR, new GeoBuilder.PartOpts { top = 1.08f });
            foreach (int s in new[] { -1, 1 }) b.Box(0.03f, 0.05f, TRAY_W - 0.04f, s * TRAY_LEN / 2, 0.01f, 0, TRAY_LIP);
            b.Box(0.26f, 0.07f, 0.24f, 0, -0.065f, 0, C_TRACK);
            return trayMesh = b.Build("Tilt tray");
        }

        /// <summary>A sack, a parcel or a carton, a unit box (scaled to size), white for its tint.</summary>
        static Mesh PieceMesh(string kind)
        {
            if (pieceMeshes.TryGetValue(kind, out var m)) return m;
            var b = new GeoBuilder();
            if (kind == "sack")
            {
                b.RBox(1, 1, 1, 0.38f, 0, 0.5f, 0, "#f4f4f4");
                b.Cyl(0.11f, 0.15f, 0.14f, 8, 0, 1.03f, 0, "#8d96a8");
            }
            else
            {
                b.Box(1, 1, 1, 0, 0.5f, 0, "#ececec", new GeoBuilder.PartOpts { top = 1.06f });
                b.Box(1.002f, 0.06f, 0.22f, 0, 0.98f, 0, kind == "parcel" ? "#d2c8ba" : "#dcd5c8");
                if (kind == "parcel") b.Box(0.22f, 0.06f, 1.002f, 0, 0.985f, 0, "#d2c8ba");
                b.Box(0.012f, 0.3f, 0.42f, 0.506f, 0.55f, 0, "#ffffff");
                b.Box(0.008f, 0.05f, 0.3f, 0.514f, 0.5f, 0, "#4a4a4a");
            }
            return pieceMeshes[kind] = b.Build($"Conveyor {kind}");
        }

        static Material PieceMaterial(string hex)
        {
            if (pieceMats.TryGetValue(hex, out var m) && m != null) return m;
            m = MakeVertexMaterial($"WareFlow load {hex}", 0.3f, 0);
            m.SetColor("_BaseColor", Palette.Hex(hex));
            return pieceMats[hex] = m;
        }

        struct Piece
        {
            public string kind, color;
            public float along, across, w, h, d;
            public Piece(string kind, float along, float across, float w, float h, float d, string color)
            {
                this.kind = kind; this.along = along; this.across = across; this.w = w; this.h = h; this.d = d; this.color = color;
            }
        }

        /// <summary>What one cage or pallet looks like on the belt.</summary>
        static Piece[] PiecesOf(Pallet p)
        {
            var f = Products.FreightOf(p.sku);
            int v = (int)Math.Floor(p.variant * 97);
            if (f == Freight.mail)
                return new[]
                {
                    new Piece("sack", -0.42f, 0.05f, 0.5f, 0.34f, 0.4f, "#dfe3eb"),
                    new Piece("sack", 0.12f, -0.06f, 0.44f, 0.3f, 0.38f, "#cfd5e1"),
                    new Piece("sack", 0.58f, 0.04f, 0.36f, 0.26f, 0.34f, "#e9ecf2"),
                };
            if (f == Freight.parcels)
                return new[]
                {
                    new Piece("parcel", -0.5f, -0.08f, 0.42f, 0.3f, 0.36f, PARCEL_COLORS[v % 4]),
                    new Piece("parcel", -0.02f, 0.1f, 0.3f, 0.2f, 0.26f, PARCEL_COLORS[(v + 1) % 4]),
                    new Piece("parcel", 0.4f, -0.05f, 0.48f, 0.36f, 0.4f, PARCEL_COLORS[(v + 2) % 4]),
                    new Piece("parcel", 0.78f, 0.12f, 0.2f, 0.14f, 0.22f, PARCEL_COLORS[(v + 3) % 4]),
                };
            Products.PRODUCT_BY_SKU.TryGetValue(p.sku, out var pr);
            string color = Products.SKU_COLORS.TryGetValue(p.sku, out var c) ? c : "#d6a96d";
            float big = pr != null && (pr.style == LoadStyle.drums || pr.style == LoadStyle.wrapped || pr.style == LoadStyle.machinery) ? 0.06f : 0;
            return new[]
            {
                new Piece("carton", -0.34f, 0, 0.55f + big, 0.42f + big, 0.5f, color),
                new Piece("carton", 0.32f, 0, 0.55f + big, 0.42f + big, 0.5f, color),
            };
        }

        // ------------------------------------------------------------------ the parcel hub's floor: where nothing may stand

        struct Run
        {
            public double ax, az, bx, bz, half;
        }

        static readonly Dictionary<string, List<Run>> runsCache = new Dictionary<string, List<Run>>();

        /// <summary>Every forklift route and indoor walkway (and the sort stands), with the half-width kept clear either side.</summary>
        static List<Run> RunsOf(SiteLayout L)
        {
            if (runsCache.TryGetValue(L.signature, out var hit)) return hit;
            var runs = new List<Run>();
            var seen = new HashSet<string>();
            bool Driven(NavNode n) => n.zone == "main" || n.entry != null;
            foreach (var kv in L.adj)
            {
                var p = L.nodes[kv.Key];
                if (p == null || !Driven(p)) continue;
                foreach (var e in kv.Value)
                {
                    string key = string.CompareOrdinal(kv.Key, e.to) < 0 ? $"{kv.Key}|{e.to}" : $"{e.to}|{kv.Key}";
                    var q = L.nodes[e.to];
                    if (q == null || !Driven(q) || !seen.Add(key)) continue;
                    runs.Add(new Run { ax = p.x, az = p.z, bx = q.x, bz = q.z, half = 1.3 });
                }
            }
            var g = Walkways.WalkGraphOf(L);
            foreach (var kv in g.adj)
            {
                if (!g.indoor.Contains(kv.Key)) continue;
                var p = g.nodes[kv.Key];
                foreach (var b in kv.Value)
                {
                    string key = string.CompareOrdinal(kv.Key, b) < 0 ? $"w{kv.Key}|{b}" : $"w{b}|{kv.Key}";
                    if (!g.indoor.Contains(b) || !seen.Add(key)) continue;
                    var q = g.nodes[b];
                    runs.Add(new Run { ax = p.x, az = p.z, bx = q.x, bz = q.z, half = 0.6 });
                }
            }
            foreach (var st in L.sortStands) runs.Add(new Run { ax = st.x, az = st.z, bx = st.x, bz = st.z, half = 0.6 });
            if (runsCache.Count > 16) runsCache.Clear();
            runsCache[L.signature] = runs;
            return runs;
        }

        /// <summary>Whether something can stand at (x, z) on the warehouse floor without being in anyone's way (the original's floorClear).</summary>
        static bool FloorClear(SiteLayout L, double x, double z, double r = 0.15)
        {
            foreach (var run in RunsOf(L))
            {
                double dx = run.bx - run.ax, dz = run.bz - run.az;
                double len2 = dx * dx + dz * dz;
                double t = len2 > 1e-9 ? Math.Max(0, Math.Min(1, ((x - run.ax) * dx + (z - run.az) * dz) / len2)) : 0;
                double ex = x - (run.ax + dx * t), ez = z - (run.az + dz * t);
                if (Math.Sqrt(ex * ex + ez * ez) < run.half + r) return false;
            }
            return true;
        }

        // ------------------------------------------------------------------ building the line

        void SyncConveyors(GameState s, SiteLayout L, float alpha, float dt)
        {
            var n = ConveyorSystem.SiteConveyor(s, L);
            string key = n?.key ?? "";
            if (key != lineKey || (lineRoot == null && n != null))
            {
                lineKey = key;
                net = n;
                ClearConveyors();
                if (n != null && n.docks.Count > 0) BuildConveyors(n, L);
            }
            // with reduced motion (Settings) the rollers and trays stand still, as when paused
            UpdateConveyors(s, alpha, dt, (GetComponent<GameRunner>() is GameRunner r && r.speed == 0) || GameSettings.Calm);
        }

        void ClearConveyors()
        {
            if (lineRoot != null) Destroy(lineRoot.gameObject);
            lineRoot = null;
            rollerSpecs.Clear();
            booms.Clear();
            rollerPhase.Clear();
            lastAt.Clear();
            trays.Clear();
            trayLoop = null;
            trayTime = -1;
        }

        static ConveyorSegment LoopSegment(List<Vec3> pts)
        {
            var cum = new List<double> { 0 };
            for (int i = 1; i < pts.Count; i++)
            {
                var a = pts[i - 1];
                var b = pts[i];
                cum.Add(cum[i - 1] + Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.y - a.y) * (b.y - a.y) + (b.z - a.z) * (b.z - a.z)));
            }
            return new ConveyorSegment { id = "LOOP", pts = pts, cum = cum, length = cum[cum.Count - 1] };
        }

        /// <summary>The hub's loop sorter as drawn: the run over the chutes and its return leg, closed; null at the classic building.</summary>
        static List<Vec3> SorterLoop(SiteLayout L, ConveyorNet n)
        {
            if (!L.hub || L.sort == null) return null;
            if (!n.segments.TryGetValue(ROOT, out var root) || !n.segments.TryGetValue(LOOP, out var leg) || root.pts.Count < 5) return null;
            var pts = new List<Vec3> { root.pts[3], root.pts[root.pts.Count - 1] };
            for (int i = 1; i < leg.pts.Count; i++) pts.Add(leg.pts[i]);
            return pts;
        }

        void BuildConveyors(ConveyorNet n, SiteLayout L)
        {
            lineLayout = L;
            lineRoot = new GameObject("Conveyors").transform;
            lineRoot.SetParent(transform, false);
            pieceRoot = new GameObject("Loads on the line").transform;
            pieceRoot.SetParent(lineRoot, false);
            piecePool.Clear();
            var g = new GeoBuilder();
            var lamps = new GeoBuilder();
            float w = (float)CONVEYOR.width;
            var loop = SorterLoop(L, n);
            foreach (var seg in n.segments.Values)
            {
                if (loop != null && seg.id == ROOT)
                {
                    // at the hub the run over the chutes is the loop sorter's: the line's rollers come down onto its trays
                    int k = seg.pts.Count - 2;
                    var land = seg.pts[k];
                    var pts = seg.pts.GetRange(0, k);
                    pts.Add(new Vec3(land.x - 0.05, land.y + 0.04, land.z));
                    Segment(g, new ConveyorSegment { id = seg.id, pts = pts, cum = seg.cum, length = seg.length, next = seg.next, dock = seg.dock });
                }
                else if (seg.id != LOOP) Segment(g, seg);
            }
            if (loop != null)
            {
                trayLoop = LoopSegment(loop);
                SorterTrack(g, trayLoop, L);
                int count = (int)Math.Floor(trayLoop.length / TRAY_PITCH);
                var trayRoot = new GameObject("Sorter trays").transform;
                trayRoot.SetParent(lineRoot, false);
                for (int i = 0; i < count; i++)
                {
                    var t = MeshChild(trayRoot, "tray", TrayMesh(), VertexMaterial());
                    t.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    trays.Add(t);
                }
                PlaceTrays(0);
            }
            // the rollers of the line
            var rollerRoot = new GameObject("Rollers").transform;
            rollerRoot.SetParent(lineRoot, false);
            foreach (var r in rollerSpecs)
            {
                r.t = MeshChild(rollerRoot, "roller", RollerMesh(w - 0.1f), SteelMaterial());
                r.t.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                PlaceRoller(r.t, r.at, r.yaw, r.pitch, 0);
            }
            // the corners where a line turns or two lines meet: a plate under the join
            foreach (var seg in n.segments.Values)
            {
                if (seg.id == LOOP) continue;
                for (int i = 1; i < seg.pts.Count - 1; i++) g.Box(w + 0.12f, BED_H * 1.6f, w + 0.12f, F(seg.pts[i].x), F(seg.pts[i].y) - BED_H, F(seg.pts[i].z), C_FRAME);
                var end = seg.pts[seg.pts.Count - 1];
                if (seg.next != null) g.Box(w + 0.12f, BED_H * 1.6f, w + 0.12f, F(end.x), F(end.y) - BED_H, F(end.z), C_FRAME);
            }
            // at each door: the boom's fixed end, a scan arch with a green light, the scanning station and the crew's mat
            foreach (var dockId in n.docks)
            {
                var seg = n.segments[n.feeder[dockId]];
                var a = seg.pts[0];
                var b = seg.pts[1];
                float x = F(a.x), az = F(a.z);
                float wallZ = F(DockWallZ(dockId));
                int dir = DockDir(dockId);
                float fy = F(FLOOR_Y);
                g.Box(w + 0.16f, 0.22f, Mathf.Abs(wallZ - az) + 0.05f, x, F(CONVEYOR.doorY) - 0.14f, (az + wallZ) / 2, C_FRAME);
                float archZ = (az + F(b.z)) / 2;
                foreach (int sd in new[] { -1, 1 }) g.Block(0.09f, 1.9f, 0.12f, x + sd * (w / 2 + 0.16f), fy, archZ, C_ARCH);
                g.Box(w + 0.42f, 0.16f, 0.2f, x, fy + 1.95f, archZ, C_ARCH);
                lamps.Box(w + 0.1f, 0.05f, 0.06f, x, fy + 1.85f, archZ - dir * 0.08f, "#5fd38d");
                g.Box(0.36f, 0.26f, 0.04f, x + w / 2 + 0.22f, fy + 1.5f, archZ - dir * 0.08f, "#1d222c");
                float kx = x + 1.6f, kz = az - dir * 0.55f;
                g.Block(0.55f, 1.0f, 0.62f, kx, fy, kz, "#c7ced9", new GeoBuilder.PartOpts { ao = 0.88f });
                g.Box(0.6f, 0.04f, 0.68f, kx, fy + 1.02f, kz, "#e9edf5");
                g.Block(0.26f, 0.2f, 0.3f, kx - 0.08f, fy + 1.04f, kz + 0.14f, "#3a414f");
                g.Block(0.08f, 0.14f, 0.05f, kx + 0.12f, fy + 1.04f, kz - 0.2f, "#f2c230");
                g.Block(0.05f, 0.42f, 0.05f, kx + 0.2f, fy + 1.04f, kz - 0.04f, "#7d879a");
                g.Box(0.05f, 0.4f, 0.62f, kx + 0.24f, fy + 1.6f, kz - 0.04f, "#1d222c");
                lamps.Box(0.02f, 0.34f, 0.56f, kx + 0.27f, fy + 1.6f, kz - 0.04f, "#9ec1ff");
                g.Flat(1.0f, 1.4f, x + 2.6f, fy + 0.025f, az - dir * 0.5f, "#f2c230");
                // the telescopic boom that reaches into the trailer: one metre long out of the door, stretched to its reach
                var bg = new GeoBuilder();
                bg.Box(w - 0.04f, 0.16f, 1, 0, -0.08f, 0.5f, C_FRAME);
                foreach (int sd in new[] { -1, 1 }) bg.Box(0.05f, 0.08f, 1, sd * (w / 2 - 0.02f), 0.02f, 0.5f, C_RAIL);
                var bm = OwnedChild(lineRoot, $"boom {dockId}", bg.Build("boom"), VertexMaterial());
                bm.localPosition = W(x, CONVEYOR.doorY, wallZ + dir * 0.05f);
                bm.localRotation = dir < 0 ? Quaternion.Euler(0, 180, 0) : Quaternion.identity;
                bm.localScale = new Vector3(1, 1, 0.001f);
                var boom = new Boom { mesh = bm, x = x, wallZ = wallZ, dir = dir };
                for (int k = 0; k < BOOM_ROLLERS; k++)
                {
                    var rt = MeshChild(rollerRoot, "boom roller", RollerMesh(w - 0.1f), SteelMaterial());
                    rt.gameObject.SetActive(false);
                    boom.rollers.Add(rt);
                }
                booms[dockId] = boom;
            }
            // a chute from the line down into each sort lane
            var rootSeg = n.segments["R"];
            foreach (var id in L.sortSlotIds)
            {
                if (!n.chutes.TryGetValue(id, out var cs)) continue;
                var top = PointAt(rootSeg, cs);
                var foot = ChuteFoot(L, id);
                int side = Math.Sign(foot.z - top.z);
                var from = new Vec3(top.x, top.y - BED_H, top.z + side * (w / 2 + 0.02));
                double dz = foot.z - from.z, dy = foot.y - from.y;
                float len = (float)Math.Sqrt(dz * dz + dy * dy);
                float tilt = (float)(Math.Atan2(-dy, Math.Abs(dz)) * side);
                float mx = F(from.x), my = F((from.y + foot.y) / 2), mz = F((from.z + foot.z) / 2);
                GravityChute(g, mx, my, mz, len, tilt);
            }
            OwnedChild(lineRoot, "line", g.Build("conveyor line"), SteelMaterial());
            if (!lamps.Empty) OwnedChild(lineRoot, "lamps", lamps.Build("conveyor lamps"), GlowMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        const string CHUTE_STEEL = "#c3c9d1", CHUTE_FRAME = "#8e98a8";

        /// <summary>
        /// A gravity chute from the sorter down into a sort lane, `len` long through its middle (mx, my, mz), tilted by `tilt`
        /// about x (GeoBuilder's rx, which lays a part along z): a stainless pan, side walls flared outwards with their top
        /// edges rolled over, and two angles across its underside.
        /// </summary>
        static void GravityChute(GeoBuilder g, float mx, float my, float mz, float len, float tilt)
        {
            const float half = 0.3f, wall = 0.2f, flare = 0.22f, sheet = 0.012f;
            var m = new Vector3(mx, my, mz);
            // the chute's own frame in the plan's: along its fall, out of its pan, across it
            var along = new Vector3(0, -Mathf.Sin(tilt), Mathf.Cos(tilt));
            var up = new Vector3(0, Mathf.Cos(tilt), Mathf.Sin(tilt));
            var across = Vector3.right;
            var steel = new GeoBuilder.PartOpts { rx = tilt, gloss = 0.55f, surface = Surface.Metal };
            g.Box(half * 2, sheet, len, mx, my, mz, CHUTE_STEEL, steel);
            foreach (int s in new[] { -1, 1 })
            {
                var w = steel;
                w.rz = -s * flare;
                var c = m + across * (s * (half + wall / 2 * Mathf.Sin(flare))) + up * (sheet / 2 + wall / 2 * Mathf.Cos(flare));
                g.Box(sheet, wall, len - 0.02f, c.x, c.y, c.z, CHUTE_STEEL, w);
                var lip = m + across * (s * (half + wall * Mathf.Sin(flare))) + up * (sheet / 2 + wall * Mathf.Cos(flare));
                g.Cyl(0.012f, 0.012f, len - 0.02f, 6, lip.x, lip.y, lip.z, CHUTE_STEEL, new GeoBuilder.PartOpts { rx = tilt + Mathf.PI / 2, gloss = 0.6f, surface = Surface.Metal });
            }
            foreach (float k in new[] { -0.3f, 0.3f })
            {
                var c = m - up * 0.024f + along * (k * len);
                g.Box(half * 2 + 0.05f, 0.035f, 0.03f, c.x, c.y, c.z, CHUTE_FRAME, new GeoBuilder.PartOpts { rx = tilt, surface = Surface.Metal });
            }
        }

        /// <summary>One segment of line: bed, rails and rollers along each stretch, and its supports.</summary>
        void Segment(GeoBuilder g, ConveyorSegment seg)
        {
            float w = (float)CONVEYOR.width;
            float fy = F(FLOOR_Y);
            bool hub = lineLayout != null && lineLayout.hub;
            for (int i = 1; i < seg.pts.Count; i++)
            {
                var a = seg.pts[i - 1];
                var b = seg.pts[i];
                double dx = b.x - a.x, dy = b.y - a.y, dz = b.z - a.z;
                double flat = Math.Sqrt(dx * dx + dz * dz);
                double len = Math.Sqrt(flat * flat + dy * dy);
                if (len < 0.05) continue;
                double yaw = Math.Atan2(dz, dx), pitch = Math.Atan2(dy, flat);
                var rot = Along(yaw, pitch);
                float mx = F((a.x + b.x) / 2), my = F((a.y + b.y) / 2), mz = F((a.z + b.z) / 2);
                g.Box((float)len, BED_H, w, mx, my - BED_H, mz, C_BED, rot);
                float nx = (float)-Math.Sin(yaw), nz = (float)Math.Cos(yaw);
                foreach (int s in new[] { -1, 1 }) g.Box((float)len - 0.03f, 0.18f, 0.05f, mx + nx * s * (w / 2), my - 0.05f, mz + nz * s * (w / 2), C_RAIL, rot);
                int nr = Math.Max(1, (int)Math.Floor(len / ROLLER_PITCH));
                for (int k = 0; k < nr; k++)
                {
                    double t = (k + 0.5) / nr;
                    rollerSpecs.Add(new RollerSpec { seg = seg.id, at = W(a.x + dx * t, a.y + dy * t - ROLLER_R - 0.004, a.z + dz * t), yaw = (float)yaw, pitch = (float)pitch });
                }
                // supports: legs where the line is low, hangers to the roof where it runs overhead (legs at the hub)
                bool high = Math.Min(a.y, b.y) - FLOOR_Y > 2.4;
                double step = hub && high ? LEG_STEP : 2.6;
                int m = Math.Max(1, (int)Math.Round(len / step));
                for (int k = 0; k <= m; k++)
                {
                    if ((k == 0 && i > 1) || (k == m && i < seg.pts.Count - 1)) continue;
                    double t = m > 0 ? (double)k / m : 0.5;
                    float px = F(a.x + dx * t), py = F(a.y + dy * t) - BED_H * 1.5f, pz = F(a.z + dz * t);
                    if (seg.dock != null && Math.Abs(pz - DockWallZ(seg.dock)) < 0.8) continue;
                    if (py - fy < 2.2f)
                    {
                        foreach (int s in new[] { -1, 1 }) g.Block(0.06f, py - fy, 0.06f, px + nx * s * (w / 2 - 0.04f), fy, pz + nz * s * (w / 2 - 0.04f), C_FRAME);
                        g.Box(w, 0.05f, 0.06f, px, fy + 0.3f, pz, C_FRAME, new GeoBuilder.PartOpts { ry = (float)(-yaw + Math.PI / 2) });
                    }
                    else if (hub) Legs(g, px, py, pz, yaw, w);
                    else
                    {
                        foreach (int s in new[] { -1, 1 }) g.Block(0.035f, F(ROOF_Y) - py, 0.035f, px + nx * s * (w / 2 + 0.05f), py, pz + nz * s * (w / 2 + 0.05f), C_HANGER);
                        g.Box(w + 0.18f, 0.06f, 0.08f, px, py, pz, C_HANGER, new GeoBuilder.PartOpts { ry = (float)(-yaw + Math.PI / 2) });
                    }
                }
            }
        }

        /// <summary>A goalpost frame under an overhead run at the hub; nothing when a foot would stand in anyone's way.</summary>
        bool Legs(GeoBuilder g, float px, float py, float pz, double yaw, float width)
        {
            var L = lineLayout;
            if (L == null) return false;
            float nx = (float)-Math.Sin(yaw), nz = (float)Math.Cos(yaw);
            float outw = width / 2 + LEG_OUT;
            foreach (int s in new[] { -1, 1 }) if (!FloorClear(L, px + nx * s * outw, pz + nz * s * outw, 0.12)) return false;
            float ry = (float)(-yaw + Math.PI / 2);
            float inner = width / 2 - 0.12f, rise = 0.45f;
            float brace = Mathf.Sqrt((outw - inner) * (outw - inner) + rise * rise);
            float tip = Mathf.Atan2(rise, outw - inner);
            float fy = F(FLOOR_Y);
            foreach (int s in new[] { -1, 1 })
            {
                float lx = px + nx * s * outw, lz = pz + nz * s * outw;
                g.Block(0.09f, py - fy - 0.08f, 0.09f, lx, fy, lz, C_FRAME);
                g.Block(0.24f, 0.032f, 0.24f, lx, fy, lz, C_HANGER);
                float mid = (outw + inner) / 2;
                g.Box(brace, 0.045f, 0.045f, px + nx * s * mid, py - 0.1f - rise / 2, pz + nz * s * mid, C_FRAME, new GeoBuilder.PartOpts { ry = ry, rz = s * tip });
            }
            g.Box(width + 2 * LEG_OUT + 0.12f, 0.1f, 0.09f, px, py - 0.05f, pz, C_FRAME, new GeoBuilder.PartOpts { ry = ry });
            return true;
        }

        /// <summary>The loop sorter's centre track round its oval, on goalpost legs (between the chutes along the run).</summary>
        void SorterTrack(GeoBuilder g, ConveyorSegment loop, SiteLayout L)
        {
            var pts = loop.pts;
            for (int i = 1; i < pts.Count; i++)
            {
                var a = pts[i - 1];
                var b = pts[i];
                double dx = b.x - a.x, dy = b.y - a.y, dz = b.z - a.z;
                double flat = Math.Sqrt(dx * dx + dz * dz), len = Math.Sqrt(flat * flat + dy * dy);
                if (len < 0.02) continue;
                double yaw = Math.Atan2(dz, dx);
                var rot = Along(yaw, Math.Atan2(dy, flat));
                float mx = F((a.x + b.x) / 2), my = F((a.y + b.y) / 2), mz = F((a.z + b.z) / 2);
                g.Box((float)len + 0.04f, 0.22f, 0.46f, mx, my - 0.2f, mz, C_TRACK, rot);
                float nx = (float)-Math.Sin(yaw), nz = (float)Math.Cos(yaw);
                foreach (int s in new[] { -1, 1 }) g.Box((float)len + 0.04f, 0.05f, 0.05f, mx + nx * s * 0.25f, my - 0.1f, mz + nz * s * 0.25f, C_RAIL, rot);
            }
            var run = pts[1];
            var bays = L.sort.lanes[0].bayXs;
            for (int k = 0; k + 1 < bays.Length; k += 2)
            {
                double x = (bays[k] + bays[k + 1]) / 2;
                if (x < pts[0].x || x > run.x) continue;
                Legs(g, F(x), F(run.y) - 0.3f, F(run.z), 0, 0.46f);
            }
            double next = loop.cum[1] + 1.6;
            while (next < loop.length - 0.8)
            {
                var p = PointAt(loop, next);
                Legs(g, F(p.x), F(p.y) - 0.3f, F(p.z), p.yaw, 0.46f);
                next += LEG_STEP;
            }
        }

        // ------------------------------------------------------------------ every frame

        /// <summary>A roller laid like its stretch and turned about its axle by `angle` (a load on top moves forwards).</summary>
        static void PlaceRoller(Transform t, Vector3 at, float yaw, float pitch, float angle)
        {
            t.localPosition = at;
            t.localRotation = ThreeRot(0, -yaw, pitch - angle);
        }

        void PlaceTrays(double at)
        {
            if (trayLoop == null) return;
            for (int i = 0; i < trays.Count; i++)
            {
                double d = (((at + i * TRAY_PITCH) % trayLoop.length) + trayLoop.length) % trayLoop.length;
                var p = PointAt(trayLoop, d);
                trays[i].localPosition = W(p.x, p.y - 0.012, p.z);
                trays[i].localRotation = ThreeRot(0, -p.yaw, p.pitch);
            }
        }

        Transform PiecePooled(string kind, int index)
        {
            if (!piecePool.TryGetValue(kind, out var pool)) piecePool[kind] = pool = new List<Transform>();
            while (pool.Count <= index) pool.Add(MeshChild(pieceRoot, kind, PieceMesh(kind), VertexMaterial()));
            return pool[index];
        }

        /// <summary>Per frame: the booms reach into docked trailers, the loads on the line move along it, its rollers turn under them.</summary>
        void UpdateConveyors(GameState s, float alpha, float dt, bool paused)
        {
            if (lineRoot == null || net == null) return;
            var counts = pieceCounts;
            counts.Clear();
            counts["sack"] = 0;
            counts["parcel"] = 0;
            counts["carton"] = 0;
            segMoved.Clear();
            seenAt.Clear();
            foreach (var p in s.pallets.ValuesInPlace)
            {
                if (!(p.loc is PalletOnConveyor pc) || !net.segments.TryGetValue(pc.seg, out var seg)) continue;
                double at = pc.ps + (pc.s - pc.ps) * alpha;
                if (lastAt.TryGetValue(p.id, out var was) && was.seg == pc.seg && at > was.at)
                    segMoved[pc.seg] = Math.Max(segMoved.TryGetValue(pc.seg, out var mv) ? mv : 0, at - was.at);
                seenAt[p.id] = (pc.seg, at);
                foreach (var piece in PiecesOf(p))
                {
                    int n = counts[piece.kind];
                    if (n >= MAX_PIECES) continue;
                    // each piece rides where its own part of the belt is (round a corner they follow the line)
                    var pos = PointAt(seg, at - piece.along);
                    double cy = Math.Cos(pos.yaw), sy = Math.Sin(pos.yaw);
                    var t = PiecePooled(piece.kind, n);
                    if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
                    t.localPosition = W(pos.x - sy * piece.across, pos.y, pos.z + cy * piece.across);
                    t.localRotation = ThreeRot(0, -pos.yaw, pos.pitch);
                    t.localScale = new Vector3(piece.w, piece.h, piece.d);
                    var mr = t.GetComponent<MeshRenderer>();
                    var mat = PieceMaterial(piece.color);
                    if (mr.sharedMaterial != mat) mr.sharedMaterial = mat;
                    counts[piece.kind] = n + 1;
                }
            }
            foreach (var kv in piecePool)
                for (int i = counts.TryGetValue(kv.Key, out var c) ? c : 0; i < kv.Value.Count; i++)
                    if (kv.Value[i].gameObject.activeSelf) kv.Value[i].gameObject.SetActive(false);
            // keep this frame's positions for the next (the two maps swap)
            (lastAt, seenAt) = (seenAt, lastAt);
            TurnRollers(s, dt, paused);
            MoveTrays(s, alpha, paused);
        }

        void TurnRollers(GameState s, float dt, bool paused)
        {
            var turned = turnedSegs;
            turned.Clear();
            if (!paused)
                foreach (var kv in segMoved)
                {
                    float step = kv.Value > 0 ? Mathf.Min(ROLLER_STEP, (float)kv.Value / ROLLER_R) : 0;
                    if (step <= 0) continue;
                    rollerPhase[kv.Key] = ((rollerPhase.TryGetValue(kv.Key, out var ph) ? ph : 0) + step) % (Mathf.PI * 2);
                    turned.Add(kv.Key);
                }
            if (turned.Count > 0)
                foreach (var r in rollerSpecs)
                    if (turned.Contains(r.seg)) PlaceRoller(r.t, r.at, r.yaw, r.pitch, rollerPhase[r.seg]);
            foreach (var kv in booms)
            {
                var b = kv.Value;
                var d = s.docks[kv.Key];
                var t = d != null && !string.IsNullOrEmpty(d.truckId) ? s.trucks[d.truckId] : null;
                float want = t != null && t.assignedDock == kv.Key && (t.status == TruckStatus.unloading || t.status == TruckStatus.waiting) && t.direction == TruckDirection.inbound ? 1 : 0;
                b.outv += (want - b.outv) * (1 - Mathf.Exp(-dt * 2.5f));
                float reach = b.outv * (float)CONVEYOR.boom;
                b.mesh.localScale = new Vector3(1, 1, Mathf.Max(0.001f, reach));
                string seg = net.feeder.TryGetValue(kv.Key, out var fs) ? fs : null;
                bool spin = seg != null && turned.Contains(seg);
                int shown = Math.Min(BOOM_ROLLERS, (int)Math.Floor(reach / ROLLER_PITCH));
                if (shown == b.shown && !spin) continue;
                float angle = seg != null && rollerPhase.TryGetValue(seg, out var a) ? a : 0;
                for (int k = 0; k < BOOM_ROLLERS; k++)
                {
                    var rt = b.rollers[k];
                    bool on = k < shown;
                    if (rt.gameObject.activeSelf != on) rt.gameObject.SetActive(on);
                    if (!on) continue;
                    float z = b.wallZ + b.dir * (0.05f + (k + 0.5f) * ROLLER_PITCH);
                    // loads travel off the boom towards the door: the stretch runs into the building
                    PlaceRoller(rt, W(b.x, CONVEYOR.doorY + 0.02 - ROLLER_R + 0.006, z), -b.dir * Mathf.PI / 2, 0, angle);
                }
                b.shown = shown;
            }
        }

        /// <summary>The sorter's trays move on with the sim's clock (the line's speed, held below half a pitch a frame), not when paused.</summary>
        void MoveTrays(GameState s, float alpha, bool paused)
        {
            if (trayLoop == null) return;
            double now = s.time - Balance.TICK * (1 - alpha);
            double was = trayTime;
            trayTime = now;
            if (paused || was < 0) return;
            double step = Math.Min(TRAY_MAX_STEP, Math.Max(0, now - was) * CONVEYOR.speed);
            if (step <= 0) return;
            trayAt = (trayAt + step) % trayLoop.length;
            PlaceTrays(trayAt);
        }
    }
}
