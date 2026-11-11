using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Layout;
using static WareFlow.Game.P;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The warehouse's shell (the slab, floor, walls, dock doors and roof of the original `render/layers/warehouse.ts`):
    /// a raised slab with a pit at each dock door, pale profiled cladding over a charcoal base with WareFlow's blue stripe
    /// under a white coping (the end of the building the company has not grown into in grey), dark door portals with
    /// their shelters, bollards and status lamps, roll-up doors that open with the simulation's doors, and a slate roof
    /// with skylights, HVAC units, vents and the roundel (and at the parcel hub its solar array and the steel frame
    /// inside the walls: WorldShellDetail; the paint on the floor: WorldFloorPaint). Cutaway: walls facing the camera
    /// drop to a sill and the roof lifts away, fading as it goes, when the camera is close or something inside is
    /// selected, so the work inside stays in view.
    /// </summary>
    public sealed partial class WorldView
    {
        enum WallSideId { N, S, E, W }

        sealed class Wall
        {
            public WallSideId side;
            public Transform solid, details;
            public float cut;
        }

        sealed class DoorPanel
        {
            public string dockId;
            public Transform door, light, signal;
            public MeshRenderer lightR, signalR;
            public MeshFilter lightF, signalF;
            public float open;
            /// <summary>The status its lamps show now (StatusIndex), -1 before the first frame.</summary>
            public int status = -1;
        }

        /// <summary>
        /// A dock's status as a shape as well as a colour, for players who cannot tell green, amber and red apart (rule [9]
        /// of the brief): round while it is free, a pyramid (a triangle from any side) while it is reserved, a cross while
        /// it is occupied or offline. 0, 1, 2 in that order.
        /// </summary>
        static int StatusIndex(DockStatus s) => s == DockStatus.available ? 0 : s == DockStatus.reserved ? 1 : 2;

        /// <summary>
        /// How brightly the company's skylights glow from its lit hall after dark (their pale glass times the night's
        /// glow): the hall's high-bay lamps burn all night, and from above a lit shed's rooflights read as pale lit strips
        /// across its dark roof (2.5.0's 0.05 left them a faint sheen, as if the hall were dark), well under the bloom.
        /// </summary>
        const float SKYLIGHT_GLOW = 0.2f;

        static readonly string[] STATUS_COLOURS = { "#1f9d62", "#f0a020", "#e0483e" };
        static readonly Mesh[] statusShapes = new Mesh[6];
        static readonly Material[] statusMats = new Material[3];

        /// <summary>The shape for a status (StatusIndex), the wall lamp's size or the bollard signal's: shared meshes, kept between worlds.</summary>
        static Mesh StatusShape(int status, bool signal)
        {
            int i = status * 2 + (signal ? 1 : 0);
            if (statusShapes[i] != null) return statusShapes[i];
            float s = signal ? 1.22f : 1;
            var g = new GeoBuilder();
            if (status == 0) g.Sphere(0.17f * s, 0, 0, 0, "#ffffff", signal ? 12 : 10, 8);
            else if (status == 1) g.Cone(0.25f * s, 0.4f * s, 3, 0, 0, 0, "#ffffff");
            else
            {
                float l = 0.44f * s, t = 0.12f * s;
                g.Box(l, t, t, 0, 0, 0, "#ffffff");
                g.Box(t, l, t, 0, 0, 0, "#ffffff");
                g.Box(t, t, l, 0, 0, 0, "#ffffff");
            }
            return statusShapes[i] = g.Build($"dock status {status}{(signal ? " signal" : "")}");
        }

        /// <summary>
        /// A status lamp's flat self-lit colour, a material of its own per status. It keeps its own colour at night: a
        /// brightness boost for the bloom turned the green pale mint and the red pink, and the colour is the message.
        /// </summary>
        static Material StatusLamp(int status)
        {
            var m = statusMats[status];
            if (m != null) return m;
            m = Overlay(STATUS_COLOURS[status], 1, 0);
            m.name = $"WareFlow dock status {STATUS_COLOURS[status]}";
            statusMats[status] = m;
            return m;
        }

        readonly List<Wall> walls = new List<Wall>();
        readonly List<DoorPanel> doorPanels = new List<DoorPanel>();
        Transform roof;
        float roofCut;

        /// <summary>The roof is lifted off (the cutaway is open): pins and states inside show.</summary>
        public bool RoofOff => roofCut > 0.5f;
        static Material claddingMat, roofMat;
        static readonly Dictionary<string, Material> lightMats = new Dictionary<string, Material>();

        static Material CladdingMaterial() => claddingMat != null ? claddingMat : claddingMat = MakeVertexMaterial("WareFlow cladding", 0.38f, 0.18f);

        static Material RoofMaterial() => roofMat != null ? roofMat : roofMat = MakeVertexMaterial("WareFlow roof", 0.38f, 0.18f);

        /// <summary>A flat, self-lit colour for a lamp (a status light, a floodlight's lens).</summary>
        static Material Lamp(string hex)
        {
            if (lightMats.TryGetValue(hex, out var m) && m != null) return m;
            // the game's own unlit shader (its material is in Resources, so a player build has it; URP's Unlit
            // found by name is stripped from builds)
            m = Overlay(hex, 1, 0);
            m.name = $"WareFlow lamp {hex}";
            lightMats[hex] = m;
            return m;
        }

        const float COPING = 0.32f;
        const float STRIPE = 0.3f;

        /// <summary>The stretches of [a, b] between holes `w` wide centred at `xs` (sorted).</summary>
        static List<(float a, float b)> GapsBetween(float a, float b, List<float> xs, float w)
        {
            var o = new List<(float, float)>();
            float cur = a;
            foreach (float x in xs)
            {
                if (x - w / 2 > cur) o.Add((cur, x - w / 2));
                cur = Mathf.Max(cur, x + w / 2);
            }
            if (b > cur) o.Add((cur, b));
            return o;
        }

        void BuildShell(SiteLayout L, GameState s)
        {
            // a rebuild keeps the cutaway as it stands (each wall as far down as it was, the roof as far lifted), so it
            // never snaps shut and eases open again
            var keepCut = new float[4];
            foreach (var w in walls) keepCut[(int)w.side] = w.cut;
            walls.Clear();
            doorPanels.Clear();
            rooflights.Clear();
            // the dock doors' machinery first: the walls hang each door's curtains on it
            BuildDockGear(L);
            // the doors kept to one kind of truck, whose plates say so
            var conveyorDocks = Conveyors.ConveyorDocks(s.docks);
            var outboundDocks = new List<string>();
            foreach (var dd in s.docks.ValuesInPlace) if (dd.mode == DockMode.outbound) outboundDocks.Add(dd.id);
            var siteDef = Sim.Config.Sites.SiteDef(s.siteId);
            float fy = F(FLOOR_Y);
            float H = F(BUILDING.height), T = F(BUILDING.wall);
            float WALL_TOP = H - COPING / 2, PLINTH = fy - 0.01f, BAND = fy + 0.5f, STRIPE_Y = H - COPING - STRIPE, RIB_TOP = STRIPE_Y - 0.06f;
            float x0 = F(L.building.x0), x1 = F(L.building.x1), z0 = F(L.building.z0), z1 = F(L.building.z1);
            float DW = F(DOOR_WIDTH), DH = F(DOOR_HEIGHT);
            const float PIT_W = 2.26f, PIT_L = 2.035f, PIT_D = 0.45f;
            var southXs = new List<float>();
            var northXs = new List<float>();
            foreach (var d in L.docks) (d.side == DockSide.north ? northXs : southXs).Add(F(d.x));
            southXs.Sort();
            northXs.Sort();
            float zPit = z1 - PIT_L;
            float zPitN = northXs.Count > 0 ? z0 + PIT_L : z0;
            var door = Walkways.StaffDoor(L).@in;
            float edge = F(OwnedEdge(s));
            bool partial = edge < x1 - 0.01f;
            int detail = GraphicsQuality.Detail;
            // each wall's fittings (its downpipes, portals, the lamps over the doors, the staff door, and inside the hub's
            // steel frame or the classic building's kick wall, liner and lamps) in one mesh per wall, built at the end
            var fittings = new Dictionary<WallSideId, GeoBuilder>();
            GeoBuilder Fit(WallSideId side) => fittings.TryGetValue(side, out var fb) ? fb : fittings[side] = new GeoBuilder();

            // --- slab and floor (side by side, never one on another), a pit inside each dock door
            var slab = new GeoBuilder();
            var ao8 = Opt(ao: 0.8f);
            slab.Block(x1 - x0, fy, zPit - zPitN, (x0 + x1) / 2, 0, (zPitN + zPit) / 2, P.slab, ao8);
            foreach (var (a, b) in GapsBetween(x0, x1, southXs, PIT_W)) slab.Block(b - a, fy, PIT_L, (a + b) / 2, 0, (zPit + z1) / 2, P.slab, ao8);
            foreach (float dx in southXs) slab.Block(PIT_W, fy - PIT_D, PIT_L, dx, 0, (zPit + z1) / 2, P.slab, ao8);
            if (northXs.Count > 0)
            {
                foreach (var (a, b) in GapsBetween(x0, x1, northXs, PIT_W)) slab.Block(b - a, fy, PIT_L, (a + b) / 2, 0, (z0 + zPitN) / 2, P.slab, ao8);
                foreach (float dx in northXs) slab.Block(PIT_W, fy - PIT_D, PIT_L, dx, 0, (z0 + zPitN) / 2, P.slab, ao8);
            }
            var floorB = new GeoBuilder();
            float fx0 = x0 + 0.4f, fx1 = x1 - 0.4f, fz0 = northXs.Count > 0 ? zPitN : z0 + 0.4f;
            floorB.Flat(fx1 - fx0, zPit - fz0, (fx0 + fx1) / 2, fy + 0.005f, (fz0 + zPit) / 2, P.floor);
            foreach (var (a, b) in GapsBetween(fx0, fx1, southXs, PIT_W)) floorB.Flat(b - a, z1 - 0.4f - zPit, (a + b) / 2, fy + 0.005f, (zPit + z1 - 0.4f) / 2, P.floor);
            if (northXs.Count > 0) foreach (var (a, b) in GapsBetween(fx0, fx1, northXs, PIT_W)) floorB.Flat(b - a, zPitN - (z0 + 0.4f), (a + b) / 2, fy + 0.005f, (z0 + 0.4f + zPitN) / 2, P.floor);
            OwnedChild(staticRoot, "floor", floorB.Build("floor"), FloorMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // the paint on it (WorldFloorPaint)
            BuildFloorPaint(L, s);
            // the dock face: rubber bumpers on steel plates either side of each door, each pit lined dark
            void DockFace(float dx, float zW, int dir)
            {
                foreach (int sd in new[] { -1, 1 })
                {
                    slab.Box(0.46f, 0.62f, 0.02f, dx + sd * 1.35f, 0.8f, zW + dir * 0.01f, "#7d858e");
                    slab.Block(0.34f, 0.5f, 0.28f, dx + sd * 1.35f, 0.55f, zW + dir * 0.16f, bumper);
                    foreach (float y in new[] { 0.68f, 0.8f, 0.92f }) slab.Box(0.36f, 0.018f, 0.29f, dx + sd * 1.35f, y, zW + dir * 0.16f, "#2c3037");
                }
                float pitMid = zW - dir * (PIT_L / 2);
                slab.Flat(PIT_W - 0.02f, PIT_L - 0.02f, dx, fy - PIT_D + 0.004f, pitMid, "#3b4047");
                // its back and side walls lined too
                slab.Box(PIT_W - 0.02f, PIT_D - 0.02f, 0.008f, dx, fy - PIT_D / 2, zW - dir * (PIT_L - 0.005f), "#4a5058");
                foreach (int sd in new[] { -1, 1 }) slab.Box(0.008f, PIT_D - 0.02f, PIT_L - 0.02f, dx + sd * (PIT_W / 2 - 0.005f), fy - PIT_D / 2, pitMid, "#4a5058");
                // (the leveller's deck over it moves: WorldDockGear)
            }
            foreach (float dx in southXs) DockFace(dx, z1, 1);
            foreach (float dx in northXs) DockFace(dx, z0, -1);
            OwnedChild(staticRoot, "slab", slab.Build("slab"), VertexMaterial());

            // --- walls
            (string wall, string dark, string light, string stripe) Clad(float x) =>
                x > edge + 0.01f ? (wallGrey, wallGreyDark, wallGreyLight, wallGreyDark) : (clad, cladBase, cladRib, wallBlue);
            Wall MkSide(WallSideId side)
            {
                var w = new Wall { side = side, cut = keepCut[(int)side] };
                w.solid = new GameObject($"wall {side}").transform;
                w.solid.SetParent(staticRoot, false);
                w.details = new GameObject($"wall {side} details").transform;
                w.details.SetParent(staticRoot, false);
                walls.Add(w);
                return w;
            }
            // profile ribs along a wall run, none where something is fixed to the wall (`gaps`: stretches along the run)
            void Ribs(GeoBuilder g, float ax, float az, float bx, float bz, float nx, float nz, float h0, float h1, List<(float a, float b)> gaps = null)
            {
                float len = Mathf.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                int n = Mathf.FloorToInt(len / 1.1f);
                for (int k = 1; k < n; k++)
                {
                    float t = (float)k / n;
                    float along = Mathf.Abs(nz) > 0 ? ax + (bx - ax) * t : az + (bz - az) * t;
                    if (gaps != null && gaps.Exists(gp => along > gp.a && along < gp.b)) continue;
                    float x = ax + (bx - ax) * t + nx * (T / 2 + 0.03f);
                    float z = az + (bz - az) * t + nz * (T / 2 + 0.03f);
                    g.Block(Mathf.Abs(nx) > 0 ? 0.06f : 0.16f, h1 - h0, Mathf.Abs(nz) > 0 ? 0.06f : 0.16f, x, h0, z, Clad(x).light, Opt(vary: 0.02f));
                }
            }
            // a wall's body as sheets about a rib's pitch wide (twice that at Low), each its own tone (a few per cent either
            // way), as cladding fitted sheet by sheet weathers
            float sheetW = detail == 0 ? 2.2f : 1.1f;
            var sheetOpt = Opt(ao: 0.72f, vary: 0.022f);
            void Sheets(GeoBuilder g, float a, float b, bool alongX, float at, string colour)
            {
                int n = Mathf.Max(1, Mathf.RoundToInt((b - a) / sheetW));
                for (int k = 0; k < n; k++)
                {
                    float p = a + (b - a) * k / n, q = a + (b - a) * (k + 1) / n;
                    if (alongX) g.Block(q - p, WALL_TOP, T, (p + q) / 2, 0, at, colour, sheetOpt);
                    else g.Block(T, WALL_TOP, q - p, at, 0, (p + q) / 2, colour, sheetOpt);
                }
            }
            // faint streaks of grime hanging under the coping here and there (Balanced and up): dark at the top and
            // fading down (the part turned over, so its fake AO runs the other way), 4 mm proud of the wall's face
            var streakRng = Rng(31);
            void Streak(GeoBuilder g, float u, float w, float h, bool alongX, float face, string colour, float ao)
            {
                var o = Opt(rz: Mathf.PI, ao: ao);
                if (alongX) g.Box(w, h, 0.006f, u, STRIPE_Y - h / 2, face, colour, o);
                else g.Box(0.006f, h, w, face, STRIPE_Y - h / 2, u, colour, o);
            }
            void Streaks(GeoBuilder g, float a, float b, bool alongX, float at, float nOut, string colour, List<(float a, float b)> gaps = null)
            {
                if (detail == 0) return;
                float face = at + nOut * (T / 2 + 0.004f);
                for (float u = a + 1.5f + (float)streakRng() * 4; u < b - 1.5f; u += 4 + (float)streakRng() * 7)
                {
                    float w = 0.16f + (float)streakRng() * 0.22f, h = 0.8f + (float)streakRng() * 1.6f;
                    if (gaps != null && gaps.Exists(gp => u > gp.a - 0.5f && u < gp.b + 0.5f)) continue;
                    Streak(g, u, w, h, alongX, face, colour, 0.86f);
                }
            }
            Wall PlainWall(WallSideId side, float ax, float az, float bx, float bz, List<(float a, float b)> gaps = null)
            {
                var ws = MkSide(side);
                var g = new GeoBuilder();
                float nx = side == WallSideId.E ? 1 : side == WallSideId.W ? -1 : 0;
                float nz = side == WallSideId.S ? 1 : side == WallSideId.N ? -1 : 0;
                bool horiz = Mathf.Abs(bz - az) < 1e-3f;
                float czz = (az + bz) / 2;
                if (horiz)
                {
                    float lo = Mathf.Min(ax, bx) - T / 2, hi = Mathf.Max(ax, bx) + T / 2;
                    var runs = partial && lo < edge && hi > edge ? new[] { (lo, edge), (edge, hi) } : new[] { (lo, hi) };
                    foreach (var (ra, rb) in runs)
                    {
                        float len = rb - ra, cx = (ra + rb) / 2;
                        var c = Clad(cx);
                        Sheets(g, ra, rb, true, czz, c.wall);
                        Streaks(g, ra, rb, true, czz, nz, c.wall);
                        float pa = ra == lo ? ra - 0.01f : ra, pb = rb == hi ? rb + 0.01f : rb;
                        g.Block(pb - pa, COPING, T + 0.06f, (pa + pb) / 2, H - COPING, czz, coping);
                        g.Block(pb - pa, STRIPE, T + 0.03f, (pa + pb) / 2, STRIPE_Y, czz, c.stripe);
                        g.Block(pb - pa, BAND, T + 0.04f, (pa + pb) / 2, 0, czz, c.dark);
                        Ribs(g, Mathf.Max(ra, Mathf.Min(ax, bx)), az, Mathf.Min(rb, Mathf.Max(ax, bx)), bz, nx, nz, BAND, RIB_TOP);
                    }
                }
                else
                {
                    float len = Mathf.Abs(bz - az) - T;
                    var c = Clad(ax);
                    float za = Mathf.Min(az, bz) + T / 2, zb = Mathf.Max(az, bz) - T / 2;
                    Sheets(g, za, zb, false, ax, c.wall);
                    Streaks(g, za, zb, false, ax, nx, c.wall, gaps);
                    // and the grime beside each downpipe near the corners (WorldBuilding's pipes below)
                    if (detail > 0) foreach (float u in new[] { z0 + 0.95f, z1 - 0.95f }) Streak(g, u, 0.3f, 3.0f, false, ax + nx * (T / 2 + 0.004f), c.wall, 0.84f);
                    g.Block(T + 0.06f, COPING, len - 0.06f, ax, H - COPING, czz, coping);
                    g.Block(T + 0.03f, STRIPE, len - 0.03f, ax, STRIPE_Y, czz, c.stripe);
                    g.Block(T + 0.04f, BAND, len - 0.04f, ax, 0, czz, c.dark);
                    Ribs(g, ax, az, bx, bz, nx, nz, BAND, RIB_TOP, gaps);
                }
                OwnedChild(ws.solid, "cladding", g.Build($"wall {side}"), CladdingMaterial());
                return ws;
            }
            var west = PlainWall(WallSideId.W, x0, z0, x0, z1);
            float dz0 = F(door.z);
            var east = PlainWall(WallSideId.E, x1, z0, x1, z1, new List<(float, float)> { (dz0 - 1.2f, dz0 + 1.2f) });
            // downpipes near the corners of the end walls, and the roof ladder on the east end
            foreach (var (ws, wx, nx) in new[] { (west, x0, -1f), (east, x1, 1f) })
            {
                var g = Fit(ws.side);
                float px = wx + nx * (T / 2 + 0.14f);
                foreach (float pz in new[] { z0 + 0.6f, z1 - 0.6f })
                {
                    g.Cyl(0.07f, 0.07f, H - 0.5f, Seg(8, detail), px, (H - 0.5f) / 2, pz, coping);
                    g.Box(0.2f, 0.22f, 0.2f, px, H - 0.39f, pz, coping);
                }
                if (nx > 0)
                {
                    float lx = wx + nx * (T / 2 + 0.2f), lz = z0 + 3;
                    foreach (int sd in new[] { -1, 1 }) g.Box(0.05f, H + 0.2f, 0.05f, lx, (H + 0.2f) / 2 + 0.5f, lz + sd * 0.22f, "#a9afb5");
                    for (float y = 0.9f; y < H + 0.5f; y += 0.32f) g.Box(0.04f, 0.03f, 0.4f, lx, y, lz, "#a9afb5");
                }
            }
            // the dock walls: the south wall with its doors, and at the hub the north wall with the inbound doors
            Wall DockWall(WallSideId side, float zW, int dir, double[] slots, List<DockDef> docks)
            {
                var ws = MkSide(side);
                var g = new GeoBuilder();
                var d = Fit(side);
                var posts = new GeoBuilder();
                var pools = new List<PoolSpot>();
                float cursor = x0 - T / 2;
                float top = fy + DH;
                var openings = new List<(float x, bool open)>();
                for (int i = 0; i < slots.Length; i++) openings.Add((F(slots[i]), docks.Exists(k => k.number - 1 == i)));
                List<(float, float)> Split(float a, float b) => partial && a < edge && b > edge ? new List<(float, float)> { (a, edge), (edge, b) } : new List<(float, float)> { (a, b) };
                void Solid(float a, float b)
                {
                    foreach (var (p, q) in Split(a, b))
                    {
                        var c = Clad((p + q) / 2);
                        Sheets(g, p, q, true, zW, c.wall);
                        Streaks(g, p, q, true, zW, dir, c.wall);
                        bool IsDoor(float x) => openings.Exists(o => o.open && Mathf.Abs(Mathf.Abs(x - o.x) - DW / 2) < 1e-4f);
                        float bp = p <= x0 - T / 2 + 1e-4f ? p - 0.01f : IsDoor(p) ? p + 0.01f : p;
                        float bq = q >= x1 + T / 2 - 1e-4f ? q + 0.01f : IsDoor(q) ? q - 0.01f : q;
                        g.Block(bq - bp, BAND, T + 0.04f, (bp + bq) / 2, 0, zW, c.dark);
                    }
                }
                foreach (var o in openings)
                {
                    float left = o.x - DW / 2, right = o.x + DW / 2;
                    if (left > cursor) Solid(cursor, left);
                    if (o.open)
                    {
                        d.Block(DW, WALL_TOP - top, T, o.x, top, zW, Clad(o.x).wall, Opt(ao: 0.95f));
                        g.Block(DW, PLINTH, T, o.x, 0, zW, Clad(o.x).dark);
                        d.Block(DW + 0.5f, 0.25f, 0.3f, o.x, top, zW + dir * 0.2f, trimNavy);
                        foreach (int sd in new[] { -1, 1 }) d.Block(0.25f, DH, 0.3f, o.x + sd * (DW / 2 + 0.12f), fy, zW + dir * 0.2f, trimNavy);
                        d.Block(DW + 1.1f, 0.5f, 0.7f, o.x, top + 0.25f, zW + dir * 0.5f, shelter);
                        foreach (int sd in new[] { -1, 1 }) d.Block(0.45f, DH - 0.4f, 0.7f, o.x + sd * (DW / 2 + 0.32f), fy + 0.2f, zW + dir * 0.5f, shelter);
                        foreach (int sd in new[] { -1, 1 })
                        {
                            float bx = o.x + sd * (DW / 2 + 0.95f);
                            posts.Cyl(0.12f, 0.13f, 1.15f, Seg(10, detail), bx, 0.575f, zW + dir * 0.75f, hazard, Opt(ao: 0.8f));
                            foreach (float by in new[] { 0.62f, 0.92f }) posts.Cyl(0.125f, 0.125f, 0.1f, Seg(10, detail), bx, by, zW + dir * 0.75f, hazardDark);
                        }
                        posts.Box(0.36f, 0.12f, 0.36f, o.x + DW / 2 + 0.95f, 1.2f, zW + dir * 0.75f, trimNavy);
                        // the floodlight over the door, glowing after dark (vertex glow, with the wall's other fittings)
                        d.Box(0.35f, 0.22f, 0.35f, o.x + DW / 2 + 0.9f, top - 0.3f, zW + dir * 0.4f, "#f4eee2", Opt(glow: 1));
                        pools.Add(new PoolSpot(o.x, zW + dir * 3.6f, 5));
                    }
                    else Solid(left, right);
                    cursor = right;
                }
                if (x1 + T / 2 > cursor) Solid(cursor, x1 + T / 2);
                g.Block(x1 - x0 + T + 0.02f, COPING, T + 0.06f, (x0 + x1) / 2, H - COPING, zW, coping);
                foreach (var (p, q) in Split(x0 - T / 2 - 0.01f, x1 + T / 2 + 0.01f)) g.Block(q - p, STRIPE, T + 0.03f, (p + q) / 2, STRIPE_Y, zW, Clad((p + q) / 2).stripe);
                float c2 = x0;
                foreach (var o in openings)
                {
                    float l = o.x - DW / 2 - (o.open ? 0.7f : 0);
                    if (l > c2 + 1.2f) Ribs(g, c2, zW, l, zW, 0, dir, BAND, RIB_TOP);
                    c2 = o.x + DW / 2 + (o.open ? 0.7f : 0);
                }
                Ribs(g, c2, zW, x1, zW, 0, dir, BAND, RIB_TOP);
                OwnedChild(ws.solid, "cladding", g.Build($"wall {side}"), CladdingMaterial());
                // (the portals and floodlights are this wall's fittings, built with the rest at the end)
                // the floodlights' pools are on the apron, so they stay when the wall is cut away
                // (the floodlights sit high on the dock wall)
                LightPools(staticRoot, pools, $"Dock lamplight {side}", 6.2f);
                // on the apron, so they stay when the wall is cut away
                if (!posts.Empty) OwnedChild(staticRoot, "bollards", posts.Build("bollards"), VertexMaterial());
                // roll-up doors and status lamps per dock
                foreach (var dk in docks)
                {
                    AddCurtains(dk.id, F(dk.x), zW, dir, ws.details);
                    // the number plate over the door, and GOODS IN or GOODS OUT beside it for a door kept to one kind of truck
                    var face = Facing(dir < 0 ? Mathf.PI : 0);
                    Plate(ws.details, dk.number.ToString("00"), "#18307e", 1.5f, 0.75f, 0.35f, W(dk.x, fy + DH + 1.15f, zW + dir * 0.9f), face);
                    string mode = conveyorDocks.Contains(dk.id) ? "GOODS IN" : outboundDocks.Contains(dk.id) ? "GOODS OUT" : null;
                    if (mode != null) Plate(ws.details, mode, mode == "GOODS IN" ? "#1f9d62" : "#2554e8", 1.6f, 0.4f, 0.14f, W(dk.x + dir * 1.7f, fy + DH + 1.15f, zW + dir * 0.9f), face);
                    var panel = new GeoBuilder();
                    panel.Box(DW - 0.06f, DH - 0.05f, 0.04f, 0, -(DH - 0.05f) / 2, 0, doorSlat);
                    int slatsN = 12;
                    for (int k = 1; k < slatsN; k++) panel.Box(DW - 0.08f, 0.02f, 0.05f, 0, -k * (DH - 0.05f) / slatsN, dir * 0.005f, Shade(doorSlat, 0.82));
                    var hang = new GameObject($"door {dk.id}").transform;
                    hang.SetParent(ws.details, false);
                    hang.localPosition = new Vector3(F(dk.x), fy + DH, -(zW + dir * (T / 2 + 0.03f)));
                    OwnedChild(hang, "slats", panel.Build("door"), VehicleMaterial());
                    // the status lamp beside the door and the signal on the bollard: a shape per status as well as a
                    // colour (shared meshes, swapped with the material when the status changes: UpdateShell)
                    var light = MeshChild(ws.details, "status", StatusShape(0, false), StatusLamp(0));
                    light.localPosition = new Vector3(F(dk.x) - DW / 2 - 0.9f, fy + DH - 0.3f, -(zW + dir * 0.45f));
                    var signal = MeshChild(staticRoot, $"signal {dk.id}", StatusShape(0, true), StatusLamp(0));
                    signal.localPosition = new Vector3(F(dk.x) + DW / 2 + 0.95f, 1.42f, -(zW + dir * 0.75f));
                    var panelOf = new DoorPanel { dockId = dk.id, door = hang, light = light, signal = signal };
                    panelOf.lightR = light.GetComponent<MeshRenderer>();
                    panelOf.signalR = signal.GetComponent<MeshRenderer>();
                    panelOf.lightF = light.GetComponent<MeshFilter>();
                    panelOf.signalF = signal.GetComponent<MeshFilter>();
                    panelOf.lightR.shadowCastingMode = panelOf.signalR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    doorPanels.Add(panelOf);
                }
                return ws;
            }
            var south = DockWall(WallSideId.S, z1, 1, DOCK_XS, L.docks.FindAll(k => k.side != DockSide.north));
            var northDocks = L.docks.FindAll(k => k.side == DockSide.north);
            if (northDocks.Count > 0) DockWall(WallSideId.N, z0, -1, NORTH_DOCK_XS, northDocks);
            else PlainWall(WallSideId.N, x0, z0, x1, z0);
            // inside the walls (WorldShellDetail): the parcel hub's steel frame, or the classic building's kick wall, liner
            // band, foot line and wall lamps
            if (L.hub) BuildHubFrame(L, Fit, detail);
            else ClassicInnerWalls(L, s, Fit, edge, detail);
            // and the kit a working hall has on its walls and floor: the doors' controls and bay lights, fire points and
            // exits, the welfare point and its clock, trays, heaters, signs, mirrors, pallet trucks (WorldHallKit)
            BuildHallKit(L, s, Fit, edge, detail);
            // the personnel door in the east wall, with a canopy and a step
            {
                var pd = Fit(WallSideId.E);
                foreach (int sx in new[] { 1, -1 })
                {
                    float fxx = x1 + sx * (T / 2 + 0.03f);
                    pd.Block(0.06f, 2.25f, 1.15f, fxx, fy, dz0, trimNavy);
                    pd.Block(0.07f, 0.1f, 1.35f, fxx, fy + 2.25f, dz0, coping);
                    foreach (int sd in new[] { -1, 1 }) pd.Block(0.07f, 2.25f, 0.1f, fxx, fy, dz0 + sd * 0.62f, coping);
                    pd.Box(0.03f, 0.5f, 0.36f, fxx + sx * 0.02f, fy + 1.55f, dz0, window);
                    pd.Box(0.05f, 0.05f, 0.16f, fxx + sx * 0.04f, fy + 1.05f, dz0 - 0.38f, "#e9edf5");
                }
                pd.Block(1.1f, 0.08f, 1.7f, x1 + T / 2 + 0.55f, fy + 2.55f, dz0, wallBlueDark);
                pd.Block(1.0f, fy, 1.5f, x1 + T / 2 + 0.5f, 0, dz0, curb);
                WallSign(east.details, "Staff", "Hi-vis past this door", 2.2f, 0.55f, W(x1 + T / 2 + 0.03f, fy + 3.1f, dz0), Facing(Mathf.PI / 2));
            }
            // each wall's fittings as one mesh on its details (they hide with the wall when it is cut away)
            foreach (var w in walls)
                if (fittings.TryGetValue(w.side, out var fb) && !fb.Empty) OwnedChild(w.details, "fittings", fb.Build($"fittings {w.side}"), VertexMaterial());
            // the company's signs: on its end of the dock wall (west of Dock 1 when it has only part of the building),
            // standing off the wall in front of the cladding's ribs; the big one on the east wall only once the whole
            // building is the company's (the end it has not grown into stays plain)
            WallSign(south.details, "WareFlow", $"{siteDef.code} · {siteDef.@short}", 4.6f, 1.15f, W(partial ? x0 + 3.0f : -0.75f, fy + DH - 0.4f, z1 + T / 2 + 0.08f), Facing(0));
            if (!partial) WallSign(east.details, "WareFlow", siteDef.name, 9, 2.25f, W(x1 + T / 2 + 0.08f, H - 2.2f, -27), Facing(Mathf.PI / 2));

            // --- roof
            // the biggest surface at the opening view, so it carries the most: its sheets in columns between the ribs, each
            // a shade of its own and all weathered by place (TintGrid: darker towards the gutters and the gable ends, a
            // streak down the odd sheet from the eaves, darker round the plant and the vents, the middle a little bleached
            // by the sun, the odd newer sheet); a box gutter inside each eave and a gutter outside it; the plant, the hatch,
            // the vents and the skylights with soft shadows round them; yellow walkways from the hatch to each unit; and
            // the skylights glowing from the lit hall after dark
            var r = new GeoBuilder();
            var sheets = new TintGrid { surface = Surface.Roof };
            var roofShade = new ContactShadows();
            // the sheets' top, the soft shadows just over the ribs (4 cm), the walkway pads over those
            float RY = H + 0.25f, SHADE_Y = RY + 0.052f, WALK_Y = RY + 0.066f;
            var hvacs = new List<(float x, float z)> { (-38, -40), (-26, -40), (-14, -40), (-4, -40), (-32, -19), (-8, -19) };
            if (L.hub) hvacs.AddRange(new[] { (7.75f, -40f), (22.75f, -40f), (15.25f, -19f) });
            hvacs = hvacs.FindAll(hv => hv.x + 1.3f <= edge);
            float hatchX = Mathf.Min(x1, edge) - 2.2f, hatchZ = z0 + 3;
            var ends = new List<float> { hatchX - 0.65f, hatchX - 0.6f, hatchX + 0.6f, hatchX + 0.65f };
            foreach (var hv in hvacs) { ends.Add(hv.x - 1.3f); ends.Add(hv.x + 1.3f); }
            var vents = new List<float> { -44, -36, -22, -12, 0 };
            if (L.hub) vents.AddRange(new[] { 12f, 26f });
            vents = vents.FindAll(vx => vx + 0.4f <= edge);
            const float VENT_Z = -16.5f;
            float logoX = partial ? (x0 + edge) / 2 : L.hub ? (x0 + x1) / 2 : -20;
            float logoZ = L.hub ? (z0 + z1) / 2 : -30;
            var skylights = new List<float>();
            float skyZ = (z0 + z1) / 2 - 1;
            float zA = z0 - T / 2, zB = z1 + T / 2, roofX0 = x0 - T / 2, roofX1 = x1 + T / 2;
            const float GUT = 0.55f;
            float midX = (roofX0 + roofX1) / 2, midZ = (zA + zB) / 2;
            // how weathered the roof is at a point (a multiplier on the sheet's colour)
            float Weather(float x, float z)
            {
                float dz = Mathf.Min(z - zA, zB - z) - GUT;
                float k = 1 - 0.09f * Mathf.Clamp01(1 - dz / 3.5f);
                float dx = Mathf.Min(x - roofX0, roofX1 - x);
                k *= 1 - 0.04f * Mathf.Clamp01(1 - dx / 2.5f);
                float u = Mathf.Abs(x - midX) / ((roofX1 - roofX0) / 2), v = Mathf.Abs(z - midZ) / ((zB - zA) / 2);
                float mid = Mathf.Clamp01(1 - Mathf.Max(u, v));
                k *= 1 + 0.05f * mid * mid * (3 - 2 * mid);
                foreach (var (hx, hz) in hvacs)
                {
                    float ex = Mathf.Max(0, Mathf.Abs(x - hx) - 1.3f), ez = Mathf.Max(0, Mathf.Abs(z - hz) - 0.9f);
                    k *= 1 - 0.08f * Mathf.Clamp01(1 - Mathf.Sqrt(ex * ex + ez * ez) / 2.2f);
                }
                foreach (float vx in vents)
                {
                    float dv = Mathf.Sqrt((x - vx) * (x - vx) + (z - VENT_Z) * (z - VENT_Z)) - 0.36f;
                    k *= 1 - 0.06f * Mathf.Clamp01(1 - dv / 1.4f);
                }
                return k * (1 + 0.07f * (Noise2(x, z, 9, 11) - 0.5f));
            }
            int sheetSeed = 0;
            void RoofSheets(float a, float b, bool mine)
            {
                // columns two ribs wide (their joins under a rib), rows about 1.5 m, between the box gutters
                var xs = new List<float> { a };
                for (float x = a + 0.75f + 0.9f; x < b - 0.6f; x += 1.8f) xs.Add(x);
                if (b - xs[xs.Count - 1] < 0.6f && xs.Count > 1) xs.RemoveAt(xs.Count - 1);
                xs.Add(b);
                int rows = Mathf.Max(1, Mathf.RoundToInt((zB - zA - 2 * GUT) / 1.5f));
                var zs = new float[rows + 1];
                for (int j = 0; j <= rows; j++) zs[j] = zA + GUT + (zB - zA - 2 * GUT) * j / rows;
                var baseC = Lin(mine ? P.roof : roofGrey);
                int c0 = sheetSeed;
                sheets.Columns(xs.ToArray(), zs, RY, (i, x, z) =>
                {
                    int ci = c0 + i;
                    float tone = 1 + 0.03f * (Hash2(ci, 7, 5) * 2 - 1);
                    // a streak down this sheet from one eave, fading over 8 m
                    float st = Hash2(ci, 13, 3);
                    if (st < 0.3f)
                    {
                        float dz = Hash2(ci, 17, 4) < 0.5f ? z - zA : zB - z;
                        tone *= 1 - (0.03f + 0.05f * st / 0.3f) * Mathf.Clamp01(1 - (dz - GUT) / 8);
                    }
                    // the odd newer sheet over part of its length
                    if (Hash2(ci, 19, 6) < 0.07f)
                    {
                        float p0 = zA + (zB - zA) * 0.7f * Hash2(ci, 23, 7);
                        if (z >= p0 && z <= p0 + 7) tone *= 1.06f;
                    }
                    return Toned(baseC, 1.03f * tone * Weather(x, z));
                });
                sheetSeed += xs.Count;
                // the box gutter inside each eave, darker
                string gutter = Shade(mine ? P.roof : roofGrey, 0.74);
                r.Flat(b - a, GUT, (a + b) / 2, RY, zA + GUT / 2, gutter);
                r.Flat(b - a, GUT, (a + b) / 2, RY, zB - GUT / 2, gutter);
            }
            void RoofPart(float a, float b, bool mine, bool trimA = true)
            {
                string trim = mine ? roofTrim : roofTrimGrey;
                // the sheets alone make the roof (the trims, coping and gutters close its edges): no deck under them, which
                // would show through them as a second layer while the cutaway fades the roof
                RoofSheets(a, b, mine);
                float ta = trimA ? a - 0.1f : a + 0.15f;
                foreach (float z in new[] { z1 + T / 2, z0 - T / 2 }) r.Block(b + 0.1f - ta, 0.55f, 0.3f, (ta + b + 0.1f) / 2, H, z, trim);
                if (trimA) r.Block(0.3f, 0.55f, z1 - z0 + T - 0.3f, a, H, (z0 + z1) / 2, trim);
                r.Block(0.3f, 0.55f, z1 - z0 + T - 0.3f, b, H, (z0 + z1) / 2, trim);
                var lights = new List<float>();
                // (none where a rooftop unit stands on its run: it would glow round and under the unit after dark)
                for (float x = x0 + 5; x < x1 - 4; x += 7.5f)
                    if (x - 1.1f > a + 0.4f && x + 1.1f < b - 0.4f && !hvacs.Exists(h => Mathf.Abs(h.x - x) < 1.1f + 1.3f && Mathf.Abs(h.z - skyZ) < 11 + 0.9f))
                        lights.Add(x);
                // (the company's skylights glow from its lit hall after dark; the end it has not grown into stays dark)
                foreach (float x in lights)
                {
                    r.Block(2.2f, 0.18f, 22, x, RY, skyZ, mine ? skylight : P.hvac, Opt(top: 1.05f, glow: mine ? SKYLIGHT_GLOW : 0));
                    roofShade.AroundBox(x, skyZ, 2.2f, 22, 0.45f, 0.14f, SHADE_Y);
                    skylights.Add(x);
                    // the daylight and the sun come into the hall through it (WorldHallLight)
                    rooflights.Add(new Vector4(x, skyZ, 2.2f, 22));
                }
                string rib = mine ? roofRib : Shade(roofGrey, 1.06);
                var ribOpt = Opt(vary: 0.02f);
                for (float x = a + 0.75f; x < b - 0.6f; x += 0.9f)
                {
                    if (lights.Exists(sl => Mathf.Abs(x - sl) < 1.3f) || ends.Exists(e => Mathf.Abs(x - e) < 0.12f)) continue;
                    r.Block(0.1f, 0.04f, z1 - z0 + T - 0.8f, x, RY, (z0 + z1) / 2, rib, ribOpt);
                }
            }
            if (partial)
            {
                RoofPart(x0 - T / 2, edge, true);
                RoofPart(edge, x1 + T / 2, false, false);
            }
            else RoofPart(x0 - T / 2, x1 + T / 2, true);
            // the gutters outside the eaves, at the foot of the trims
            foreach (float zg in new[] { zA - 0.235f, zB + 0.235f }) r.Box(roofX1 - roofX0 + 0.2f, 0.15f, 0.17f, midX, H + 0.02f, zg, "#9aa1a8", Opt(ao: 0.8f));
            foreach (var (hx, hz) in hvacs)
            {
                // chamfered at the finest detail; louvred panels down its long sides and the frame it stands on
                if (detail >= 2) r.CBlock(2.6f, 1.2f, 1.8f, 0.07f, hx, RY, hz, P.hvac, Opt(ao: 0.85f, vary: 0.03f));
                else r.Block(2.6f, 1.2f, 1.8f, hx, RY, hz, P.hvac, Opt(ao: 0.85f, vary: 0.03f));
                int fan = detail == 0 ? 8 : 14;
                r.Cyl(0.55f, 0.55f, 0.06f, fan, hx - 0.6f, H + 1.48f, hz, hvacDark);
                r.Cyl(0.55f, 0.55f, 0.06f, fan, hx + 0.6f, H + 1.48f, hz, hvacDark);
                if (detail >= 1) foreach (int sd in new[] { -1, 1 }) r.Box(2.0f, 0.5f, 0.02f, hx, RY + 0.5f, hz + sd * 0.905f, hvacDark);
                if (detail >= 2) r.Box(2.7f, 0.06f, 1.9f, hx, RY + 0.03f, hz, "#7d858e");
                roofShade.AroundBox(hx, hz, 2.6f, 1.8f, 0.9f, 0.3f, SHADE_Y);
                // the fans' plumes in cold, damp air (WorldEffects)
                RoofPlant(W(hx - 0.6f, H + 1.55f, hz), 1);
                RoofPlant(W(hx + 0.6f, H + 1.55f, hz), 1);
            }
            foreach (float vx in vents)
            {
                r.Cyl(0.28f, 0.28f, 0.6f, Seg(10, detail), vx, H + 0.35f, VENT_Z, P.hvac);
                r.Cone(0.36f, 0.2f, Seg(10, detail), vx, H + 0.75f, VENT_Z, hvacDark);
                roofShade.Disc(vx, VENT_Z, 0.75f, 0.26f, SHADE_Y, 8);
                RoofPlant(W(vx, H + 0.8f, VENT_Z), 0.5f);
            }
            // the hub's solar array over the east half of its roof (WorldShellDetail)
            if (L.hub) HubSolar(r, L, H, hatchX);
            if (detail >= 2) r.CBlock(1.2f, 0.5f, 1.2f, 0.04f, hatchX, H + 0.1f, hatchZ, P.hvac, Opt(ao: 0.9f));
            else r.Block(1.2f, 0.5f, 1.2f, hatchX, H + 0.1f, hatchZ, P.hvac, Opt(ao: 0.9f));
            r.Box(1.3f, 0.06f, 1.3f, hatchX, H + 0.63f, hatchZ, hvacDark);
            roofShade.AroundBox(hatchX, hatchZ, 1.2f, 1.2f, 0.6f, 0.26f, SHADE_Y);
            int logoSeg = detail == 0 ? 20 : 32;
            r.Cyl(3.2f, 3.2f, 0.06f, logoSeg, logoX, H + 0.27f, logoZ, roofTrim);
            r.Cyl(2.5f, 2.5f, 0.06f, logoSeg, logoX, H + 0.3f, logoZ, wallBlue);
            // the walkways (WorldShellDetail's RoofWalkways): yellow pads half a metre wide on the ribs
            {
                var blocked = new List<(float x0, float z0, float x1, float z1)>();
                // (margins kept tight: at the hub the way west from the hatch is the strip between the solar rows and the
                // skylights' ends)
                foreach (float sx in skylights) blocked.Add((sx - 1.3f, skyZ - 11.2f, sx + 1.3f, skyZ + 11.2f));
                foreach (var (hx, hz) in hvacs) blocked.Add((hx - 1.6f, hz - 1.2f, hx + 1.6f, hz + 1.2f));
                foreach (float vx in vents) blocked.Add((vx - 0.7f, VENT_Z - 0.7f, vx + 0.7f, VENT_Z + 0.7f));
                blocked.Add((hatchX - 0.9f, hatchZ - 0.9f, hatchX + 0.9f, hatchZ + 0.9f));
                blocked.Add((logoX - 3.5f, logoZ - 3.5f, logoX + 3.5f, logoZ + 3.5f));
                if (L.hub) foreach (var row in HubSolarRows(L, hatchX)) blocked.Add((row.xa - 0.3f, row.z - 0.65f, row.xb + 0.3f, row.z + 0.65f));
                var goals = new List<(float x, float z)>(hvacs);
                goals.Sort((p, q) => ((p.x - hatchX) * (p.x - hatchX) + (p.z - hatchZ) * (p.z - hatchZ)).CompareTo((q.x - hatchX) * (q.x - hatchX) + (q.z - hatchZ) * (q.z - hatchZ)));
                float wx1 = Mathf.Min(roofX1, edge) - 1.0f;
                RoofWalkways(r, roofX0 + 1.0f, zA + 1.0f, wx1, zB - 1.0f, blocked, (hatchX, hatchZ + 1.2f), goals, WALK_Y);
            }
            roof = new GameObject("roof").transform;
            roof.SetParent(staticRoot, false);
            roofRenderer = OwnedChild(roof, "roof", MergeMeshes("roof", r.Build("roof parts"), sheets.Build("roof sheets")), RoofMaterial()).GetComponent<MeshRenderer>();
            // the soft shadows on it go with it as it lifts, and hide while it fades (FadeRoof)
            roofContact = roofShade.Empty ? null : roofShade.Build(roof, "Roof contact shadows").gameObject;
            // drawn as far cut away as it was from the first frame (the cutaway eases on from there)
            foreach (var w in walls) PoseWall(w);
            PoseRoof();
        }

        /// <summary>A wall as far cut away as it is: dropped towards its sill, its fittings hidden once it is well down.</summary>
        static void PoseWall(Wall w)
        {
            float H = F(BUILDING.height);
            float cutH = F(FLOOR_Y) + 0.9f;
            w.solid.localScale = new Vector3(1, 1 - (1 - cutH / H) * w.cut, 1);
            w.details.gameObject.SetActive(w.cut < 0.35f);
        }

        /// <summary>The roof as far lifted as it is: raised, faded, and gone once it is all but off.</summary>
        void PoseRoof()
        {
            roof.gameObject.SetActive(roofCut < 0.985f);
            roof.localPosition = new Vector3(0, roofCut * 6, 0);
            // solid while it is on, see-through while it lifts and fades (WorldShellDetail)
            FadeRoof(roofCut);
        }

        /// <summary>The cutaway, the doors and the status lamps, every frame.</summary>
        void UpdateShell(GameState s, float dt, Vector3 camForward, bool wantInterior)
        {
            if (roof == null) return;
            var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
            // cut away close in (the original's zoom past 1.2, back below 1.08), or with something inside selected
            if (rig != null)
            {
                if (!cutAuto && rig.distance < 70) cutAuto = true;
                else if (cutAuto && rig.distance > 79) cutAuto = false;
            }
            // the Cutaway setting: always, never, or close in and for something inside (auto)
            string mode = debugCutaway ?? GameSettings.Cutaway;
            // (the Operations view lifts the roof for itself, whatever the setting, which it leaves as it is)
            float target = mode == "on" || operationsView ? 1 : mode == "off" ? 0 : cutAuto || wantInterior ? 1 : 0;
            cutTarget = target;
            float k = 1 - Mathf.Exp(-dt * 7);
            // the camera's heading on the plan (x east, z south)
            float cx = camForward.x, cz = -camForward.z;
            foreach (var w in walls)
            {
                float nx = w.side == WallSideId.E ? 1 : w.side == WallSideId.W ? -1 : 0;
                float nz = w.side == WallSideId.S ? 1 : w.side == WallSideId.N ? -1 : 0;
                // a wall whose outside faces the camera (the camera looks against its normal)
                bool facing = -(nx * cx + nz * cz) > 0.18f;
                float t = facing ? target : 0;
                w.cut += (t - w.cut) * k;
                if (Mathf.Abs(t - w.cut) < 0.002f) w.cut = t;
                PoseWall(w);
            }
            roofCut += (target - roofCut) * k;
            if (Mathf.Abs(target - roofCut) < 0.002f) roofCut = target;
            PoseRoof();
            foreach (var d in doorPanels)
            {
                var dock = s.docks[d.dockId];
                if (dock == null) continue;
                d.open += ((float)dock.door - d.open) * k;
                d.door.localScale = new Vector3(1, 1 - 0.86f * d.open, 1);
                // the lamps' colour and shape for the status, changed only when it changes
                int st = StatusIndex(dock.status);
                if (st != d.status)
                {
                    d.status = st;
                    var m = StatusLamp(st);
                    d.lightR.sharedMaterial = m;
                    d.signalR.sharedMaterial = m;
                    d.lightF.sharedMesh = StatusShape(st, false);
                    d.signalF.sharedMesh = StatusShape(st, true);
                }
            }
            // the chargers' screens: lit while their forklift charges, the bar at its battery (WorldChargers)
            SyncChargerScreens(s);
        }

        bool cutAuto;

        /// <summary>For pictures (HudShot): the Cutaway setting's on, off or auto in place of the player's, or null for theirs.</summary>
        [System.NonSerialized] public string debugCutaway;
    }
}
