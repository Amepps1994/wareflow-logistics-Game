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
            public float open;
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
                    g.Block(Mathf.Abs(nx) > 0 ? 0.06f : 0.16f, h1 - h0, Mathf.Abs(nz) > 0 ? 0.06f : 0.16f, x, h0, z, Clad(x).light);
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
                        g.Block(len, WALL_TOP, T, cx, 0, czz, c.wall, Opt(ao: 0.72f));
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
                    g.Block(T, WALL_TOP, len, ax, 0, czz, c.wall, Opt(ao: 0.72f));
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
                var g = new GeoBuilder();
                float px = wx + nx * (T / 2 + 0.14f);
                foreach (float pz in new[] { z0 + 0.6f, z1 - 0.6f })
                {
                    g.Cyl(0.07f, 0.07f, H - 0.5f, 8, px, (H - 0.5f) / 2, pz, coping);
                    g.Box(0.2f, 0.22f, 0.2f, px, H - 0.39f, pz, coping);
                }
                if (nx > 0)
                {
                    float lx = wx + nx * (T / 2 + 0.2f), lz = z0 + 3;
                    foreach (int sd in new[] { -1, 1 }) g.Box(0.05f, H + 0.2f, 0.05f, lx, (H + 0.2f) / 2 + 0.5f, lz + sd * 0.22f, "#a9afb5");
                    for (float y = 0.9f; y < H + 0.5f; y += 0.32f) g.Box(0.04f, 0.03f, 0.4f, lx, y, lz, "#a9afb5");
                }
                OwnedChild(ws.details, "pipes", g.Build("pipes"), VertexMaterial());
            }
            // the dock walls: the south wall with its doors, and at the hub the north wall with the inbound doors
            Wall DockWall(WallSideId side, float zW, int dir, double[] slots, List<DockDef> docks)
            {
                var ws = MkSide(side);
                var g = new GeoBuilder();
                var d = new GeoBuilder();
                var posts = new GeoBuilder();
                var lamps = new GeoBuilder();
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
                        g.Block(q - p, WALL_TOP, T, (p + q) / 2, 0, zW, c.wall, Opt(ao: 0.72f));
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
                            posts.Cyl(0.12f, 0.13f, 1.15f, 10, bx, 0.575f, zW + dir * 0.75f, hazard, Opt(ao: 0.8f));
                            foreach (float by in new[] { 0.62f, 0.92f }) posts.Cyl(0.125f, 0.125f, 0.1f, 10, bx, by, zW + dir * 0.75f, hazardDark);
                        }
                        posts.Box(0.36f, 0.12f, 0.36f, o.x + DW / 2 + 0.95f, 1.2f, zW + dir * 0.75f, trimNavy);
                        lamps.Box(0.35f, 0.22f, 0.35f, o.x + DW / 2 + 0.9f, top - 0.3f, zW + dir * 0.4f, "#e9edf5");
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
                OwnedChild(ws.details, "portals", d.Build("portals"), VertexMaterial());
                if (!lamps.Empty) OwnedChild(ws.details, "floodlights", lamps.Build("floodlights"), GlowMaterial());
                // the floodlights' pools are on the apron, so they stay when the wall is cut away
                LightPools(staticRoot, pools, $"Dock lamplight {side}");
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
                    var lamp = new GeoBuilder();
                    lamp.Sphere(0.17f, 0, 0, 0, "#ffffff", 10, 8);
                    var light = OwnedChild(ws.details, "status", lamp.Build("status lamp"), Lamp("#1f9d62"));
                    light.localPosition = new Vector3(F(dk.x) - DW / 2 - 0.9f, fy + DH - 0.3f, -(zW + dir * 0.45f));
                    var sig = new GeoBuilder();
                    sig.Sphere(0.21f, 0, 0, 0, "#ffffff", 12, 8);
                    var signal = OwnedChild(staticRoot, $"signal {dk.id}", sig.Build("signal"), Lamp("#1f9d62"));
                    signal.localPosition = new Vector3(F(dk.x) + DW / 2 + 0.95f, 1.42f, -(zW + dir * 0.75f));
                    doorPanels.Add(new DoorPanel { dockId = dk.id, door = hang, light = light, signal = signal });
                }
                return ws;
            }
            var south = DockWall(WallSideId.S, z1, 1, DOCK_XS, L.docks.FindAll(k => k.side != DockSide.north));
            var northDocks = L.docks.FindAll(k => k.side == DockSide.north);
            if (northDocks.Count > 0) DockWall(WallSideId.N, z0, -1, NORTH_DOCK_XS, northDocks);
            else PlainWall(WallSideId.N, x0, z0, x1, z0);
            // the parcel hub's steel frame inside its walls (WorldShellDetail)
            if (L.hub) BuildHubFrame(L);
            // the personnel door in the east wall, with a canopy and a step
            {
                var pd = new GeoBuilder();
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
                OwnedChild(east.details, "staff door", pd.Build("staff door"), VertexMaterial());
                WallSign(east.details, "Staff", "Hi-vis past this door", 2.2f, 0.55f, W(x1 + T / 2 + 0.03f, fy + 3.1f, dz0), Facing(Mathf.PI / 2));
            }
            // the company's signs: on its end of the dock wall (west of Dock 1 when it has only part of the building),
            // standing off the wall in front of the cladding's ribs; the big one on the east wall only once the whole
            // building is the company's (the end it has not grown into stays plain)
            WallSign(south.details, "WareFlow", $"{siteDef.code} · {siteDef.@short}", 4.6f, 1.15f, W(partial ? x0 + 3.0f : -0.75f, fy + DH - 0.4f, z1 + T / 2 + 0.08f), Facing(0));
            if (!partial) WallSign(east.details, "WareFlow", siteDef.name, 9, 2.25f, W(x1 + T / 2 + 0.08f, H - 2.2f, -27), Facing(Mathf.PI / 2));

            // --- roof
            var r = new GeoBuilder();
            var hvacs = new List<(float x, float z)> { (-38, -40), (-26, -40), (-14, -40), (-4, -40), (-32, -19), (-8, -19) };
            if (L.hub) hvacs.AddRange(new[] { (7.75f, -40f), (22.75f, -40f), (15.25f, -19f) });
            hvacs = hvacs.FindAll(hv => hv.x + 1.3f <= edge);
            float hatchX = Mathf.Min(x1, edge) - 2.2f;
            var ends = new List<float> { hatchX - 0.65f, hatchX - 0.6f, hatchX + 0.6f, hatchX + 0.65f };
            foreach (var hv in hvacs) { ends.Add(hv.x - 1.3f); ends.Add(hv.x + 1.3f); }
            void RoofPart(float a, float b, bool mine, bool trimA = true)
            {
                float w = b - a, mid = (a + b) / 2;
                string trim = mine ? roofTrim : roofTrimGrey, sheet = mine ? P.roof : roofGrey;
                r.Block(w, 0.3f, z1 - z0 + T, mid, H - 0.05f, (z0 + z1) / 2, sheet, Opt(top: 1.03f));
                float ta = trimA ? a - 0.1f : a + 0.15f;
                foreach (float z in new[] { z1 + T / 2, z0 - T / 2 }) r.Block(b + 0.1f - ta, 0.55f, 0.3f, (ta + b + 0.1f) / 2, H, z, trim);
                if (trimA) r.Block(0.3f, 0.55f, z1 - z0 + T - 0.3f, a, H, (z0 + z1) / 2, trim);
                r.Block(0.3f, 0.55f, z1 - z0 + T - 0.3f, b, H, (z0 + z1) / 2, trim);
                var lights = new List<float>();
                for (float x = x0 + 5; x < x1 - 4; x += 7.5f) if (x - 1.1f > a + 0.4f && x + 1.1f < b - 0.4f) lights.Add(x);
                foreach (float x in lights) r.Block(2.2f, 0.18f, 22, x, H + 0.25f, (z0 + z1) / 2 - 1, mine ? skylight : P.hvac, Opt(top: 1.05f));
                string rib = mine ? roofRib : Shade(roofGrey, 1.06);
                for (float x = a + 0.75f; x < b - 0.6f; x += 0.9f)
                {
                    if (lights.Exists(sl => Mathf.Abs(x - sl) < 1.3f) || ends.Exists(e => Mathf.Abs(x - e) < 0.12f)) continue;
                    r.Block(0.1f, 0.04f, z1 - z0 + T - 0.8f, x, H + 0.25f, (z0 + z1) / 2, rib);
                }
            }
            if (partial)
            {
                RoofPart(x0 - T / 2, edge, true);
                RoofPart(edge, x1 + T / 2, false, false);
            }
            else RoofPart(x0 - T / 2, x1 + T / 2, true);
            foreach (var (hx, hz) in hvacs)
            {
                r.Block(2.6f, 1.2f, 1.8f, hx, H + 0.25f, hz, P.hvac, Opt(ao: 0.85f));
                r.Cyl(0.55f, 0.55f, 0.06f, 14, hx - 0.6f, H + 1.48f, hz, hvacDark);
                r.Cyl(0.55f, 0.55f, 0.06f, 14, hx + 0.6f, H + 1.48f, hz, hvacDark);
            }
            var vents = new List<float> { -44, -36, -22, -12, 0 };
            if (L.hub) vents.AddRange(new[] { 12f, 26f });
            foreach (float vx in vents)
            {
                if (vx + 0.4f > edge) continue;
                r.Cyl(0.28f, 0.28f, 0.6f, 10, vx, H + 0.35f, -16.5f, P.hvac);
                r.Cone(0.36f, 0.2f, 10, vx, H + 0.75f, -16.5f, hvacDark);
            }
            // the hub's solar array over the east half of its roof (WorldShellDetail)
            if (L.hub) HubSolar(r, L, H, hatchX);
            r.Block(1.2f, 0.5f, 1.2f, hatchX, H + 0.1f, z0 + 3, P.hvac, Opt(ao: 0.9f));
            r.Box(1.3f, 0.06f, 1.3f, hatchX, H + 0.63f, z0 + 3, hvacDark);
            float logoX = partial ? (x0 + edge) / 2 : L.hub ? (x0 + x1) / 2 : -20;
            float logoZ = L.hub ? (z0 + z1) / 2 : -30;
            r.Cyl(3.2f, 3.2f, 0.06f, 32, logoX, H + 0.27f, logoZ, roofTrim);
            r.Cyl(2.5f, 2.5f, 0.06f, 32, logoX, H + 0.3f, logoZ, wallBlue);
            roof = new GameObject("roof").transform;
            roof.SetParent(staticRoot, false);
            roofRenderer = OwnedChild(roof, "roof", r.Build("roof"), RoofMaterial()).GetComponent<MeshRenderer>();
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
                string colour = dock.status == DockStatus.available ? "#1f9d62" : dock.status == DockStatus.reserved ? "#f0a020" : "#e0483e";
                var m = Lamp(colour);
                var lr = d.light.GetComponent<MeshRenderer>();
                if (lr.sharedMaterial != m) lr.sharedMaterial = m;
                var sr = d.signal.GetComponent<MeshRenderer>();
                if (sr.sharedMaterial != m) sr.sharedMaterial = m;
            }
            // the chargers' screens: lit while their forklift charges, the bar at its battery (WorldChargers)
            SyncChargerScreens(s);
        }

        bool cutAuto;

        /// <summary>For pictures (HudShot): the Cutaway setting's on, off or auto in place of the player's, or null for theirs.</summary>
        [System.NonSerialized] public string debugCutaway;
    }
}
