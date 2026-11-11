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
    /// The hall fitted out as a working warehouse is (world pass 5, November 2026; drawn only, nothing in the simulation).
    /// The 2.5.0 pictures showed the classic building's walls bare inside apart from their kick wall and lamps, and the
    /// floor's corners empty. A UK distribution centre's walls carry the kit its fire risk assessment, its loading bays
    /// and its welfare rules ask for (HSE: workplace transport, loading bays; the Regulatory Reform (Fire Safety) Order's
    /// fire points and exits; first aid at work), so:
    ///
    /// - At every dock door inside: steel jambs and a lintel round the opening, the door's and the leveller's control
    ///   panels (up, down and stop; the leveller's raise button) with their conduit up to the cable tray, and the loading
    ///   bay's traffic light, which shows red until a lorry is on the door and green while it is docked (safe to drive
    ///   into the trailer: the interlock real bays have). A forklift-warning triangle on the other side.
    /// - Fire points along the walls: the red FIRE POINT board, the manual call point, and where the floor in front is
    ///   free the stand with its two extinguishers (water and CO2); at the hub, whose columns carry extinguishers already,
    ///   the board and the call point.
    /// - Fire exits: a steel door with its push bar and the green running-man sign over it inside, the floor in front of
    ///   it hatched KEEP CLEAR, and outside, as the hall floor stands at dock height, a galvanised landing and stair down
    ///   to the yard with handrails. The kick wall (and at the hub the columns) leave room for them.
    /// - The welfare point by the break area: a first aid box, an eye-wash station, the defibrillator's cabinet, the notice
    ///   board, and a wall clock whose hands keep the site's time.
    /// - Cable trays along the dock wall and to the chargers, gas-fired warm-air heaters high on the far wall with their
    ///   flues, the blue PPE signs inside the staff door and the 5 mph roundel at the cross aisle.
    /// - At each aisle's mouth a convex safety mirror on the rack end for the cross aisle, and on every run's end its load
    ///   notice; hand pallet trucks parked by the dock wall and a cardboard cage and a wrap bin where the floor is free
    ///   (never in a forklift's lane or a walkway: FloorClear).
    ///
    /// The wall kit goes into each wall's fittings, so it hides with the wall when the cutaway drops it; the floor kit is
    /// one mesh. The traffic lights (one small renderer each) and the clock's hands are the only parts that move.
    /// </summary>
    public sealed partial class WorldView
    {
        sealed class Interlock
        {
            public string dockId;
            public Transform lamp;
            public MeshRenderer r;
            /// <summary>0 red, 1 green, -1 before the first frame.</summary>
            public int state = -1;
            public float redY, greenY;
        }

        readonly List<Interlock> interlocks = new List<Interlock>();
        Transform clockHour, clockMinute;
        static Mesh interlockLens;

        /// <summary>The fire exits a hall has: on which wall, and where along it (x for the north wall, z for the west).</summary>
        static List<(WallSideId side, float u)> FireExits(SiteLayout L)
        {
            var o = new List<(WallSideId, float)> { (WallSideId.W, -20.6f) };
            if (!L.hub) o.Add((WallSideId.N, F(AISLE_XS[1])));
            else o.Add((WallSideId.N, F(AISLE_XS[0])));
            return o;
        }

        /// <summary>Whether a wall's stretch at `u` (along it) is within `w` of one of its fire exits (the kick wall and the hub's columns leave room).</summary>
        static bool NearFireExit(SiteLayout L, WallSideId side, double u, double w)
        {
            foreach (var (s, eu) in FireExits(L)) if (s == side && Math.Abs(u - eu) < w) return true;
            return false;
        }

        /// <summary>[a, b] stretches with the fire exits' doorways on `side` cut out of them.</summary>
        static List<(float a, float b)> CutFireExits(SiteLayout L, WallSideId side, List<(float a, float b)> runs)
        {
            var o = new List<(float a, float b)>();
            foreach (var (a, b) in runs)
            {
                var xs = new List<float>();
                foreach (var (s, u) in FireExits(L)) if (s == side && u > a && u < b) xs.Add(u);
                xs.Sort();
                o.AddRange(GapsBetween(a, b, xs, 1.7f));
            }
            return o;
        }

        static Mesh LensMesh()
        {
            if (interlockLens != null) return interlockLens;
            var g = new GeoBuilder();
            g.Cyl(0.05f, 0.05f, 0.025f, 12, 0, 0, 0, "#ffffff", new GeoBuilder.PartOpts { rx = Mathf.PI / 2 });
            return interlockLens = g.Build("interlock lens");
        }

        /// <summary>
        /// A spot on a wall's inside face: `alongX` for the north and south walls, `face` its plan coordinate, `inward`
        /// the way into the hall. Put(u, n) is the plan point `n` metres in from the face at `u` along it.
        /// </summary>
        readonly struct WallFace
        {
            public readonly bool alongX;
            public readonly float face;
            public readonly int inward;
            public WallFace(bool alongX, float face, int inward) { this.alongX = alongX; this.face = face; this.inward = inward; }
            public Vector2 Put(float u, float n) => alongX ? new Vector2(u, face + inward * n) : new Vector2(face + inward * n, u);
            /// <summary>A box `along` wide on the wall, `h` high, standing `depth` off it with its back `n` in from the face.</summary>
            public void Box(GeoBuilder g, float u, float y, float along, float h, float depth, float n, string colour, GeoBuilder.PartOpts o = default)
            {
                var p = Put(u, n + depth / 2);
                g.Box(alongX ? along : depth, h, alongX ? depth : along, p.x, y, p.y, colour, o);
            }
            /// <summary>A part's turn so that its +x faces into the hall (for discs and lathes built facing +x).</summary>
            public float IntoHall => alongX ? (inward > 0 ? -Mathf.PI / 2 : Mathf.PI / 2) : (inward > 0 ? 0 : Mathf.PI);
        }

        /// <summary>
        /// The hall's kit (see the class's summary), built with the shell: the walls' part into each wall's fittings (`fit`),
        /// the floor's part into one mesh, the traffic lights and the clock's hands on the walls' details.
        /// </summary>
        void BuildHallKit(SiteLayout L, GameState s, Func<WallSideId, GeoBuilder> fit, float edge, int detail)
        {
            interlocks.Clear();
            clockHour = clockMinute = null;
            float x0 = F(L.building.x0), x1 = F(L.building.x1), z0 = F(L.building.z0), z1 = F(L.building.z1);
            float T = F(BUILDING.wall), fy = F(FLOOR_Y), DW = F(DOOR_WIDTH), DH = F(DOOR_HEIGHT), H = F(BUILDING.height);
            bool hub = L.hub;
            bool partial = !hub && edge < x1 - 0.01f;
            // the classic building's kick wall (0.15 m) and liner (0.02 m) stand off the face; the hub's walls are bare
            float kick = hub ? 0 : 0.15f, liner = hub ? 0 : 0.02f;
            var south = new WallFace(true, z1 - T / 2, -1);
            var north = new WallFace(true, z0 + T / 2, 1);
            var west = new WallFace(false, x0 + T / 2, 1);
            var east = new WallFace(false, x1 - T / 2, -1);
            Wall WallOf(WallSideId id) => walls.Find(w => w.side == id);
            var floor = new GeoBuilder();
            const string steel = "#8a95a6", panelGrey = "#d5d9df", red = "#c8312a", green = "#1f9d62", tray = "#a9b1bc";

            // --- the dock doors from inside
            foreach (var d in L.docks)
            {
                bool onNorth = d.side == DockSide.north;
                var wf = onNorth ? north : south;
                var g = fit(onNorth ? WallSideId.N : WallSideId.S);
                float dx = F(d.x);
                // jambs and lintel round the opening (on the face, clear of the opening itself)
                foreach (int sd in new[] { -1, 1 }) wf.Box(g, dx + sd * (DW / 2 + 0.07f), fy + DH / 2, 0.12f, DH, 0.09f, 0, steel, Opt(ao: 0.9f));
                wf.Box(g, dx, fy + DH + 0.09f, DW + 0.26f, 0.18f, 0.09f, 0, steel, Opt(ao: 0.9f));
                // the control panels on the side towards the next door east: the door's (grey: up, down, the stop
                // mushroom) and the leveller's below it (blue-grey: its raise button)
                float cu = dx + DW / 2 + 0.55f;
                float back = liner;
                wf.Box(g, cu, fy + 1.62f, 0.32f, 0.46f, 0.13f, back, panelGrey, Opt(ao: 0.92f));
                wf.Box(g, cu, fy + 1.72f, 0.07f, 0.07f, 0.03f, back + 0.13f, green);
                wf.Box(g, cu, fy + 1.6f, 0.07f, 0.07f, 0.03f, back + 0.13f, "#e9edf5");
                var stop = wf.Put(cu, back + 0.17f);
                g.Cyl(0.045f, 0.045f, 0.04f, Seg(10, detail), stop.x, fy + 1.47f, stop.y, red, Opt(rx: wf.alongX ? Mathf.PI / 2 : 0, rz: wf.alongX ? 0 : Mathf.PI / 2));
                wf.Box(g, cu, fy + 1.3f, 0.26f, 0.2f, 0.11f, back, "#5d6b82", Opt(ao: 0.9f));
                wf.Box(g, cu, fy + 1.3f, 0.08f, 0.08f, 0.03f, back + 0.11f, "#f0b429");
                // its conduit up the wall to the cable tray
                var cd = wf.Put(cu + 0.1f, back + 0.03f);
                g.Cyl(0.016f, 0.016f, 2.4f, 6, cd.x, fy + 1.85f + 1.2f, cd.y, tray);
                // the bay's traffic light over the panels: a housing with a red lens over a green one (the lit one is a
                // lamp of its own, moved to the lens it shows: SyncHallKit)
                wf.Box(g, cu, fy + 2.45f, 0.17f, 0.34f, 0.1f, back, "#1d222c", Opt(ao: 0.9f));
                foreach (float ly in new[] { 0.08f, -0.08f })
                {
                    var lp = wf.Put(cu, back + 0.105f);
                    g.Cyl(0.05f, 0.05f, 0.012f, Seg(12, detail), lp.x, fy + 2.45f + ly, lp.y, ly > 0 ? "#4a1612" : "#123a24", Opt(rx: wf.alongX ? Mathf.PI / 2 : 0, rz: wf.alongX ? 0 : Mathf.PI / 2, gloss: 0.8f));
                }
                var wd = WallOf(onNorth ? WallSideId.N : WallSideId.S);
                if (wd != null)
                {
                    var lampAt = wf.Put(cu, back + 0.115f);
                    var lamp = MeshChild(wd.details, $"interlock {d.id}", LensMesh(), Lamp(STATUS_COLOURS[2]));
                    lamp.localRotation = Quaternion.Euler(0, wf.alongX ? 0 : 90, 0);
                    lamp.localPosition = W(lampAt.x, fy + 2.53f, lampAt.y);
                    var mr = lamp.GetComponent<MeshRenderer>();
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    interlocks.Add(new Interlock { dockId = d.id, lamp = lamp, r = mr, redY = fy + 2.53f, greenY = fy + 2.37f });
                }
                // the forklift-warning triangle on the door's other side
                WarningSign(g, wf, dx - DW / 2 - 0.6f, fy + 2.3f, liner, detail);
            }

            // --- cable trays: along the dock wall at 4.2 m (over the doors), and down the west wall to the chargers
            {
                float ty = fy + 4.25f;
                float a = x0 + T / 2 + 0.3f, b = (partial ? edge - 0.5f : x1 - T / 2 - 0.3f);
                foreach (var wf in hub ? new[] { south, north } : new[] { south })
                {
                    var g = fit(wf.face == south.face ? WallSideId.S : WallSideId.N);
                    Tray(g, wf, a, b, ty, liner);
                }
                var gw = fit(WallSideId.W);
                float za = z1 - T / 2 - 0.3f, zb = za;
                foreach (var c in L.chargers) zb = Mathf.Min(zb, F(c.z) - 0.5f);
                if (L.chargers.Count > 0)
                {
                    Tray(gw, west, zb, za, ty, liner);
                    // a drop down to each charger
                    foreach (var c in L.chargers)
                    {
                        var p = west.Put(F(c.z), liner + 0.06f);
                        gw.Cyl(0.02f, 0.02f, ty - (fy + 1.7f), 6, p.x, (ty + fy + 1.7f) / 2, p.y, tray);
                    }
                    // the charging bay's distribution board beside the first charger, and its signs over the chargers
                    float dz = zb - 0.9f;
                    if (!NearFireExit(L, WallSideId.W, dz, 1.4f))
                    {
                        west.Box(gw, dz, fy + 1.9f, 0.7f, 1.1f, 0.25f, liner, "#c9ced6", Opt(ao: 0.9f));
                        west.Box(gw, dz, fy + 2.0f, 0.5f, 0.15f, 0.01f, liner + 0.25f, "#f0b429");
                        var cdp = west.Put(dz, liner + 0.12f);
                        gw.Cyl(0.03f, 0.03f, ty - (fy + 2.45f), 6, cdp.x, (ty + fy + 2.45f) / 2, cdp.y, tray);
                    }
                    foreach (var c in L.chargers)
                    {
                        // NO SMOKING (red ring and bar) and the battery-charging warning (yellow triangle)
                        ProhibitionSign(gw, west, F(c.z) - 0.35f, fy + 2.7f, liner, detail);
                        WarningSign(gw, west, F(c.z) + 0.35f, fy + 2.7f, liner, detail);
                    }
                }
            }

            // --- fire points: the board, the call point, and the extinguisher stand where the floor in front is free
            {
                var spots = new List<(WallSideId side, WallFace wf, float u)>();
                var doorXs = new List<float>();
                foreach (var d in L.docks) if (d.side != DockSide.north) doorXs.Add(F(d.x));
                doorXs.Sort();
                // between the dock doors (mid-way), and at the dock wall's west end
                // (at the hub a metre and a half east of the middle, clear of the steel frame's column there)
                for (int i = 0; i + 1 < doorXs.Count; i++) spots.Add((WallSideId.S, south, (doorXs[i] + doorXs[i + 1]) / 2 + (hub ? 1.5f : 0)));
                spots.Add((WallSideId.S, south, x0 + T / 2 + 2.2f));
                // the far wall, clear of the cold room and the hazard cage
                foreach (float u in hub ? new[] { -37.25f, -22.25f, 22.75f, 30.25f } : new[] { -36.5f, -22f, -4f })
                {
                    if (L.cold != null && u > F(L.cold.room.x0) - 1 && u < F(L.cold.room.x1) + 1) continue;
                    if (hub && L.docks.Exists(d => d.side == DockSide.north && Math.Abs(d.x - u) < DW / 2 + 1.4)) continue;
                    if (partial && u > edge - 1) continue;
                    spots.Add((WallSideId.N, north, u));
                }
                // the west wall by the chargers
                spots.Add((WallSideId.W, west, -25.4f));
                if (!partial) spots.Add((WallSideId.E, east, -26.2f));
                foreach (var (side, wf, u) in spots)
                {
                    if (NearFireExit(L, side, u, 1.6f)) continue;
                    var g = fit(side);
                    // the board (red, a white band where FIRE POINT is printed) and the call point under it
                    wf.Box(g, u, fy + 2.35f, 0.42f, 0.3f, 0.015f, liner, red);
                    wf.Box(g, u, fy + 2.35f, 0.34f, 0.07f, 0.004f, liner + 0.015f, "#f4f6fa");
                    wf.Box(g, u + 0.35f, fy + 1.45f, 0.1f, 0.1f, 0.05f, liner, red);
                    wf.Box(g, u + 0.35f, fy + 1.45f, 0.06f, 0.06f, 0.006f, liner + 0.05f, "#f4f6fa");
                    if (hub) continue;
                    // the stand on the floor in front of the kick wall: a red back board and base, a water and a CO2 extinguisher
                    var at = wf.Put(u, kick + 0.22f);
                    if (!FloorClear(L, at.x, at.y, 0.25)) continue;
                    wf.Box(floor, u, fy + 0.02f, 0.6f, 0.04f, 0.32f, kick + 0.04f, red);
                    wf.Box(floor, u, fy + 0.62f, 0.56f, 1.2f, 0.02f, kick + 0.02f, red);
                    foreach (int k in new[] { -1, 1 })
                    {
                        var e = wf.Put(u + k * 0.14f, kick + 0.18f);
                        floor.Cyl(0.08f, 0.08f, 0.52f, Seg(10, detail), e.x, fy + 0.31f, e.y, red, Opt(gloss: 0.6f));
                        // a water extinguisher's band is red, a CO2's black (and it has a horn)
                        floor.Cyl(0.082f, 0.082f, 0.08f, Seg(10, detail), e.x, fy + 0.45f, e.y, k < 0 ? "#c8312a" : "#16181d");
                        floor.Cyl(0.025f, 0.03f, 0.08f, 6, e.x, fy + 0.61f, e.y, "#2b2f3a");
                    }
                }
            }

            // --- the fire exits: inside, the door with its push bar, the running man over it, KEEP CLEAR hatched in front;
            // outside, the landing and the stair down to the yard
            foreach (var (side, u) in FireExits(L))
            {
                var wf = side == WallSideId.N ? north : side == WallSideId.W ? west : south;
                var outer = new WallFace(wf.alongX, wf.face - wf.inward * T, -wf.inward);
                var g = fit(side);
                // the frame and the leaf inside, the bar across it
                foreach (int sd in new[] { -1, 1 }) wf.Box(g, u + sd * 0.56f, fy + 1.08f, 0.08f, 2.16f, 0.06f, 0, "#7d858e");
                wf.Box(g, u, fy + 2.2f, 1.2f, 0.08f, 0.06f, 0, "#7d858e");
                wf.Box(g, u, fy + 1.07f, 1.04f, 2.12f, 0.04f, 0, "#9aa5b7", Opt(ao: 0.9f));
                wf.Box(g, u, fy + 1.0f, 0.86f, 0.06f, 0.05f, 0.04f, "#2b8a52");
                foreach (int sd in new[] { -1, 1 }) wf.Box(g, u + sd * 0.44f, fy + 1.0f, 0.05f, 0.12f, 0.06f, 0.04f, "#7d858e");
                ExitSign(g, wf, u, fy + 2.48f, 0);
                // KEEP CLEAR: a yellow and black hatched box on the floor in front
                var c = wf.Put(u, 0.85f);
                float hw = wf.alongX ? 1.3f : 1.1f, hd = wf.alongX ? 1.1f : 1.3f;
                floor.Box(hw, 0.004f, hd, c.x, fy + 0.016f, c.y, "#e2b53a");
                for (int k = -3; k <= 3; k++)
                {
                    float off = k * 0.18f;
                    floor.Box(wf.alongX ? 0.07f : 1.0f, 0.004f, wf.alongX ? 1.0f : 0.07f, c.x + (wf.alongX ? off : 0), fy + 0.0175f, c.y + (wf.alongX ? 0 : off), "#1d222c", Opt(ry: Mathf.PI / 4));
                }
                // outside: the leaf (the cladding's navy trim), its sign, then a galvanised landing at the floor's height
                // and a stair down to the yard along the wall, with handrails
                foreach (int sd in new[] { -1, 1 }) outer.Box(g, u + sd * 0.56f, fy + 1.08f, 0.08f, 2.16f, 0.06f, 0.06f, coping);
                outer.Box(g, u, fy + 1.07f, 1.04f, 2.12f, 0.04f, 0.06f, trimNavy, Opt(ao: 0.9f));
                ExitSign(g, outer, u, fy + 2.48f, 0.06f);
                const string galv = "#a9b1bc";
                var land = outer.Put(u, 0.66f);
                g.Block(outer.alongX ? 1.4f : 1.2f, 0.06f, outer.alongX ? 1.2f : 1.4f, land.x, fy - 0.06f, land.y, galv);
                // five steps down along the wall (towards +u), each a rise of a sixth of the floor's height
                const int STEPS = 5;
                float rise = fy / (STEPS + 1), going = 0.28f, run = going * STEPS;
                for (int k = 1; k <= STEPS; k++)
                {
                    var st = outer.Put(u + 0.7f + going * k - going / 2, 0.66f);
                    g.Block(outer.alongX ? going : 1.0f, 0.04f, outer.alongX ? 1.0f : going, st.x, fy - rise * k - 0.04f, st.y, galv);
                }
                // the rail's posts at the landing's corners and at the stair's foot, its rail round the landing and down the stair
                var pa = outer.Put(u - 0.7f, 1.22f);
                var pb = outer.Put(u + 0.7f, 1.22f);
                var pc = outer.Put(u + 0.7f + run, 1.22f);
                g.Cyl(0.024f, 0.024f, 1.05f, 6, pa.x, fy + 0.52f, pa.y, galv);
                g.Cyl(0.024f, 0.024f, 1.05f, 6, pb.x, fy + 0.52f, pb.y, galv);
                g.Cyl(0.024f, 0.024f, 1.05f, 6, pc.x, rise + 0.52f, pc.y, galv);
                g.Box(outer.alongX ? 1.4f : 0.05f, 0.05f, outer.alongX ? 0.05f : 1.4f, (pa.x + pb.x) / 2, fy + 1.04f, (pa.y + pb.y) / 2, galv);
                float drop = fy - rise;
                float slope = Mathf.Atan2(drop, run), len = Mathf.Sqrt(run * run + drop * drop);
                // (it falls towards +u: along x a turn about z, along the plan's z a turn about x the same way, the builder
                // mirroring z for Unity)
                g.Box(outer.alongX ? len : 0.05f, 0.05f, outer.alongX ? 0.05f : len, (pb.x + pc.x) / 2, (fy + rise) / 2 + 1.04f, (pb.y + pc.y) / 2, galv,
                    outer.alongX ? Opt(rz: -slope) : Opt(rx: slope));
            }

            // --- the welfare point by the break area, on the dock wall's inside near the staff door
            {
                float wu = x1 - T / 2 - 2.6f;
                var g = fit(WallSideId.S);
                // the first aid box (green, white cross), the eye-wash station (green board, two bottles), the defibrillator's
                // cabinet (green, the heart on it), the notice board (cork, papers pinned up) and the clock over them
                south.Box(g, wu - 1.45f, fy + 1.7f, 0.42f, 0.36f, 0.14f, liner, green, Opt(ao: 0.92f));
                south.Box(g, wu - 1.45f, fy + 1.7f, 0.06f, 0.22f, 0.006f, liner + 0.14f, "#f4f6fa");
                south.Box(g, wu - 1.45f, fy + 1.7f, 0.22f, 0.06f, 0.006f, liner + 0.14f, "#f4f6fa");
                south.Box(g, wu - 0.9f, fy + 1.6f, 0.36f, 0.5f, 0.012f, liner, green);
                foreach (float bx in new[] { -0.08f, 0.08f })
                {
                    var bp = south.Put(wu - 0.9f + bx, liner + 0.06f);
                    g.Cyl(0.04f, 0.045f, 0.2f, Seg(8, detail), bp.x, fy + 1.55f, bp.y, "#e9edf5");
                    g.Cyl(0.018f, 0.018f, 0.05f, 6, bp.x, fy + 1.68f, bp.y, "#2a6fd6");
                }
                south.Box(g, wu - 0.35f, fy + 1.65f, 0.38f, 0.48f, 0.16f, liner, "#24a05f", Opt(ao: 0.92f));
                south.Box(g, wu - 0.35f, fy + 1.7f, 0.1f, 0.1f, 0.006f, liner + 0.16f, "#e0483e", Opt(rz: Mathf.PI / 4));
                south.Box(g, wu + 0.55f, fy + 1.75f, 1.1f, 0.8f, 0.03f, liner, "#7d858e");
                south.Box(g, wu + 0.55f, fy + 1.75f, 1.02f, 0.72f, 0.006f, liner + 0.03f, "#b98a5a");
                var rng = new System.Random(4242);
                for (int k = 0; k < 7; k++)
                {
                    float px = wu + 0.1f + (float)rng.NextDouble() * 0.9f, py = fy + 1.5f + (float)rng.NextDouble() * 0.5f;
                    string paper = k % 3 == 0 ? "#f6e58d" : k % 3 == 1 ? "#f4f6fa" : "#c7ecee";
                    south.Box(g, px, py, 0.16f, 0.22f, 0.003f, liner + 0.036f, paper);
                }
                // the clock: a white face in a black rim, its hour marks; the hands are its own (SyncHallKit)
                var cc = south.Put(wu + 0.55f, liner + 0.02f);
                float cy = fy + 3.05f;
                var turn = Opt(rx: Mathf.PI / 2);
                g.Cyl(0.21f, 0.21f, 0.04f, Seg(20, detail), cc.x, cy, cc.y, "#1d222c", turn);
                var cf = south.Put(wu + 0.55f, liner + 0.042f);
                g.Cyl(0.19f, 0.19f, 0.004f, Seg(20, detail), cf.x, cy, cf.y, "#f4f6fa", turn);
                for (int k = 0; k < 12; k++)
                {
                    float a = k * Mathf.PI / 6;
                    var mk = south.Put(wu + 0.55f + Mathf.Sin(a) * 0.16f, liner + 0.045f);
                    g.Box(0.012f, k % 3 == 0 ? 0.04f : 0.025f, 0.004f, mk.x, cy + Mathf.Cos(a) * 0.16f, mk.y, "#1d222c", Opt(rz: 0));
                }
                var ws = WallOf(WallSideId.S);
                if (ws != null)
                {
                    var hp = south.Put(wu + 0.55f, liner + 0.05f);
                    clockHour = Hand(ws.details, "clock hour", 0.1f, 0.016f, W(hp.x, cy, hp.y));
                    var mp = south.Put(wu + 0.55f, liner + 0.055f);
                    clockMinute = Hand(ws.details, "clock minute", 0.15f, 0.011f, W(mp.x, cy, mp.y));
                }
            }

            // --- warm-air heaters high on the far wall, each with its flue up to the roof
            foreach (float u in hub ? new[] { -36f, -20f, 18f, 30f } : new[] { -38f, -26f, -9f })
            {
                if (L.cold != null && u > F(L.cold.room.x0) - 1.2f && u < F(L.cold.room.x1) + 1.2f) continue;
                if (partial && u > edge - 1.5f) continue;
                if (hub && L.docks.Exists(d => d.side == DockSide.north && Math.Abs(d.x - u) < DW / 2 + 1.2)) continue;
                var g = fit(WallSideId.N);
                float hy = fy + 5.55f;
                north.Box(g, u, hy, 0.8f, 0.72f, 0.6f, 0.12f, "#c9ced6", Opt(ao: 0.88f));
                for (int k = 0; k < 5; k++) north.Box(g, u, hy - 0.24f + k * 0.12f, 0.66f, 0.03f, 0.01f, 0.72f, "#3d434c");
                foreach (int sd in new[] { -1, 1 }) north.Box(g, u + sd * 0.32f, hy + 0.3f, 0.05f, 0.05f, 0.12f, 0, "#7d858e");
                var fl = north.Put(u + 0.22f, 0.42f);
                float top = H - 0.35f;
                g.Cyl(0.06f, 0.06f, top - (hy + 0.36f), Seg(8, detail), fl.x, (top + hy + 0.36f) / 2, fl.y, "#9aa1aa");
            }

            // --- signs: blue PPE signs inside the staff door, the 5 mph roundel at the cross aisle on the west wall
            {
                var door = Walkways.StaffDoor(L).@in;
                var ge = fit(WallSideId.E);
                float du = F(door.z) - 0.95f;
                MandatorySign(ge, east, du, fy + 1.85f, 0, detail);
                MandatorySign(ge, east, du - 0.45f, fy + 1.85f, 0, detail);
                SpeedSign(fit(WallSideId.W), west, F(INTERIOR.crossZ), fy + 2.6f, liner, detail);
            }

            // --- the racks' ends: a convex mirror at each aisle's mouth, a load notice on every run's end
            if (!hub)
            {
                float endZ = F(INTERIOR.rackBays[0] + INTERIOR.bayLength / 2);
                var faces = RackFacesOf(false, L.rackFaces);
                var mirrored = new HashSet<int>();
                foreach (var f in faces)
                {
                    float fx = F(f.x);
                    // the load notice: white, a blue header band
                    floor.Box(0.25f, 0.34f, 0.01f, fx, fy + 1.55f, endZ + 0.07f, "#f4f6fa");
                    floor.Box(0.25f, 0.07f, 0.012f, fx, fy + 1.685f, endZ + 0.07f, "#2554e8");
                    if (!mirrored.Add(f.aisle)) continue;
                    // the mirror on the aisle's west run, turned to show the cross aisle to someone leaving the aisle
                    float mx = fx - f.side * 0.55f, mz = endZ + 0.3f;
                    floor.Box(0.04f, 0.04f, 0.3f, mx, fy + 2.75f, endZ + 0.15f, "#2b2f3a");
                    float face = f.side < 0 ? Mathf.PI * 0.2f : -Mathf.PI * 0.2f;
                    floor.Cyl(0.27f, 0.27f, 0.03f, Seg(18, detail), mx, fy + 2.75f, mz, "#f0a020", Opt(rx: Mathf.PI / 2, ry: face));
                    floor.Sphere(1, mx, fy + 2.75f, mz + 0.02f, "#dfe6ee", Seg(14, detail), 6, new GeoBuilder.PartOpts { sx = 0.25f, sy = 0.25f, sz = 0.06f, ry = face, gloss = 0.95f });
                }
            }

            // --- on the floor by the dock wall: hand pallet trucks parked in a pair, a cardboard cage and a wrap bin
            {
                var doorXs = new List<float>();
                foreach (var d in L.docks) if (d.side != DockSide.north) doorXs.Add(F(d.x));
                doorXs.Sort();
                // the stretches of the dock wall's foot where nothing else is: clear of the doors (their pits and the forklifts
                // through them), the fire points' stands, the welfare point, the hub's columns, and every lane and walkway
                // (FloorClear), searched in quarter metres from the west
                float wallZ = F(z1 - T / 2) - kick;
                float from = x0 + T / 2 + kick + 1.0f, to = (partial ? edge - 1.5f : x1 - T / 2 - 0.8f);
                bool Free(float x, float halfWidth, float depth)
                {
                    foreach (float dxx in doorXs) if (Mathf.Abs(x - dxx) < DW / 2 + 0.6f + halfWidth) return false;
                    if (Mathf.Abs(x - (x0 + T / 2 + 2.2f)) < 0.5f + halfWidth) return false;
                    for (int i = 0; i + 1 < doorXs.Count; i++) if (Mathf.Abs(x - ((doorXs[i] + doorXs[i + 1]) / 2 + (hub ? 1.5f : 0))) < 0.5f + halfWidth) return false;
                    float wu = x1 - T / 2 - 2.6f;
                    if (x > wu - 2.1f - halfWidth && x < wu + 1.2f + halfWidth) return false;
                    if (hub) for (float cx = x0 + 5; cx < x1 - 2.5f; cx += 7.5f) if (Mathf.Abs(x - cx) < 1.2f + halfWidth) return false;
                    for (float dz = 0.3f; dz <= depth; dz += 0.4f)
                        for (float dxx = -halfWidth; dxx <= halfWidth + 1e-3f; dxx += halfWidth)
                            if (!FloorClear(L, x + dxx, wallZ - dz, 0.12)) return false;
                    return true;
                }
                float trucksAt = float.NaN;
                for (float x = from; x < to; x += 0.25f)
                    if (Free(x, 0.75f, 1.9f)) { trucksAt = x; break; }
                if (!float.IsNaN(trucksAt))
                {
                    // two pallet trucks side by side, handles to the wall, forks out
                    float pz = wallZ - 1.1f;
                    PalletTruck(floor, trucksAt - 0.42f, fy, pz, -Mathf.PI / 2, detail, "#d3342b");
                    PalletTruck(floor, trucksAt + 0.42f, fy, pz, -Mathf.PI / 2, detail, "#e9b52a");
                }
                for (float x = float.IsNaN(trucksAt) ? from : trucksAt + 2.5f; x < to; x += 0.25f)
                {
                    if (!Free(x, 1.0f, 1.0f)) continue;
                    float cz = wallZ - 0.5f;
                    CardboardCage(floor, x - 0.35f, fy, cz, detail);
                    WrapBin(floor, x + 0.62f, fy, cz, detail);
                    if (Application.isBatchMode) Debug.Log($"WareFlow hall kit: pallet trucks at x {trucksAt:0.00}, waste cage at x {x:0.00}");
                    break;
                }
            }
            if (!floor.Empty) OwnedChild(staticRoot, "hall kit", floor.Build("hall kit"), VertexMaterial());
        }

        static Transform Hand(Transform parent, string name, float len, float w, Vector3 at)
        {
            var pivot = new GameObject(name).transform;
            pivot.SetParent(parent, false);
            pivot.localPosition = at;
            var g = new GeoBuilder();
            g.Box(w, len, 0.006f, 0, len / 2 - 0.02f, 0, "#1d222c");
            var t = MeshChild(pivot, "hand", g.Build(name), VertexMaterial());
            OwnedMesh.Own(t, t.GetComponent<MeshFilter>().sharedMesh);
            t.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return pivot;
        }

        /// <summary>A cable tray along a wall from `a` to `b` at height `y`: a galvanised channel on brackets, some cables in it.</summary>
        static void Tray(GeoBuilder g, WallFace wf, float a, float b, float y, float back)
        {
            if (b - a < 1) return;
            float mid = (a + b) / 2, len = b - a;
            wf.Box(g, mid, y, len, 0.02f, 0.3f, back + 0.08f, "#a9b1bc");
            wf.Box(g, mid, y + 0.04f, len, 0.06f, 0.012f, back + 0.08f, "#a9b1bc");
            wf.Box(g, mid, y + 0.04f, len, 0.06f, 0.012f, back + 0.368f, "#a9b1bc");
            wf.Box(g, mid, y + 0.025f, len, 0.025f, 0.18f, back + 0.14f, "#2b2f3a");
            for (float u = a + 0.4f; u < b; u += 1.5f) wf.Box(g, u, y - 0.03f, 0.04f, 0.04f, 0.4f, back, "#7d858e");
        }

        static void SignPanel(GeoBuilder g, WallFace wf, float u, float y, float back, float w, float h)
        {
            wf.Box(g, u, y, w, h, 0.008f, back, "#f4f6fa");
        }

        static GeoBuilder.PartOpts DiscFacing(WallFace wf) => wf.alongX ? Opt(rx: Mathf.PI / 2) : Opt(rz: Mathf.PI / 2);

        /// <summary>A yellow warning triangle in a black border (forklift trucks; battery charging).</summary>
        static void WarningSign(GeoBuilder g, WallFace wf, float u, float y, float back, int detail)
        {
            SignPanel(g, wf, u, y, back, 0.34f, 0.32f);
            var p = wf.Put(u, back + 0.01f);
            var o = DiscFacing(wf);
            g.Cyl(0.15f, 0.15f, 0.006f, 3, p.x, y - 0.015f, p.y, "#1d222c", o);
            var q = wf.Put(u, back + 0.013f);
            g.Cyl(0.115f, 0.115f, 0.006f, 3, q.x, y - 0.015f, q.y, "#f0c419", o);
            var r = wf.Put(u, back + 0.016f);
            g.Box(wf.alongX ? 0.035f : 0.005f, 0.07f, wf.alongX ? 0.005f : 0.035f, r.x, y - 0.025f, r.y, "#1d222c");
        }

        /// <summary>A prohibition sign: a red ring with its bar on white (no smoking at the chargers).</summary>
        static void ProhibitionSign(GeoBuilder g, WallFace wf, float u, float y, float back, int detail)
        {
            SignPanel(g, wf, u, y, back, 0.32f, 0.32f);
            var o = DiscFacing(wf);
            var p = wf.Put(u, back + 0.01f);
            g.Cyl(0.13f, 0.13f, 0.006f, Seg(16, detail), p.x, y, p.y, "#d0342c", o);
            var q = wf.Put(u, back + 0.013f);
            g.Cyl(0.1f, 0.1f, 0.006f, Seg(16, detail), q.x, y, q.y, "#f4f6fa", o);
            var r = wf.Put(u, back + 0.016f);
            g.Box(wf.alongX ? 0.21f : 0.005f, 0.03f, wf.alongX ? 0.005f : 0.21f, r.x, y, r.y, "#d0342c", Opt(rz: wf.alongX ? 0.78f : 0, rx: wf.alongX ? 0 : 0.78f));
        }

        /// <summary>A blue mandatory sign (hi-vis, safety boots) on white.</summary>
        static void MandatorySign(GeoBuilder g, WallFace wf, float u, float y, float back, int detail)
        {
            SignPanel(g, wf, u, y, back, 0.34f, 0.4f);
            var p = wf.Put(u, back + 0.01f);
            g.Cyl(0.13f, 0.13f, 0.006f, Seg(16, detail), p.x, y + 0.04f, p.y, "#1d5fb8", DiscFacing(wf));
            var q = wf.Put(u, back + 0.013f);
            g.Box(wf.alongX ? 0.08f : 0.005f, 0.12f, wf.alongX ? 0.005f : 0.08f, q.x, y + 0.04f, q.y, "#f4f6fa");
            g.Box(wf.alongX ? 0.26f : 0.005f, 0.05f, wf.alongX ? 0.005f : 0.26f, q.x, y - 0.14f, q.y, "#1d5fb8");
        }

        /// <summary>The site's speed limit for forklifts: a red ring round a 5 on white.</summary>
        static void SpeedSign(GeoBuilder g, WallFace wf, float u, float y, float back, int detail)
        {
            var o = DiscFacing(wf);
            var p = wf.Put(u, back + 0.005f);
            g.Cyl(0.22f, 0.22f, 0.01f, Seg(20, detail), p.x, y, p.y, "#d0342c", o);
            var q = wf.Put(u, back + 0.009f);
            g.Cyl(0.17f, 0.17f, 0.006f, Seg(20, detail), q.x, y, q.y, "#f4f6fa", o);
            var r = wf.Put(u, back + 0.012f);
            // a 5 in strokes: the top bar, the upright down its left, the middle bar, the upright down its right, the foot
            // (the reader's left, facing the wall from the hall: for a wall along x its -inward x, else its +inward z)
            float s = wf.alongX ? 1 : 0, t = 1 - s;
            var left = wf.alongX ? new Vector2(-wf.inward, 0) : new Vector2(0, wf.inward);
            g.Box(0.11f * s + 0.004f * t, 0.025f, 0.11f * t + 0.004f * s, r.x, y + 0.08f, r.y, "#1d222c");
            g.Box(0.025f * s + 0.004f * t, 0.07f, 0.025f * t + 0.004f * s, r.x + left.x * 0.045f, y + 0.045f, r.y + left.y * 0.045f, "#1d222c");
            g.Box(0.1f * s + 0.004f * t, 0.025f, 0.1f * t + 0.004f * s, r.x, y + 0.005f, r.y, "#1d222c");
            g.Box(0.025f * s + 0.004f * t, 0.08f, 0.025f * t + 0.004f * s, r.x - left.x * 0.045f, y - 0.04f, r.y - left.y * 0.045f, "#1d222c");
            g.Box(0.1f * s + 0.004f * t, 0.025f, 0.1f * t + 0.004f * s, r.x, y - 0.085f, r.y, "#1d222c");
        }

        /// <summary>The green fire exit sign: a lit box with a white running man and arrow (a pale panel and two strokes here).</summary>
        static void ExitSign(GeoBuilder g, WallFace wf, float u, float y, float back)
        {
            wf.Box(g, u, y, 0.5f, 0.2f, 0.06f, back, "#1f9d62", Opt(glow: 0.35f));
            wf.Box(g, u - 0.1f, y, 0.06f, 0.13f, 0.004f, back + 0.06f, "#e9fff3", Opt(glow: 0.35f));
            wf.Box(g, u + 0.08f, y, 0.16f, 0.035f, 0.004f, back + 0.06f, "#e9fff3", Opt(glow: 0.35f));
        }

        /// <summary>A hand pallet truck at (x, z) on the floor, its forks along `heading`: two forks, the pump unit and its wheel, the tiller raised.</summary>
        static void PalletTruck(GeoBuilder g, float x, float y, float z, float heading, int detail, string colour)
        {
            float c = Mathf.Cos(heading), sn = Mathf.Sin(heading);
            Vector2 P(float along, float across) => new Vector2(x + c * along - sn * across, z + sn * along + c * across);
            var o = Opt(ry: -heading);
            foreach (int sd in new[] { -1, 1 })
            {
                var f = P(0.15f, sd * 0.2f);
                g.Box(1.15f, 0.07f, 0.16f, f.x, y + 0.05f, f.y, "#5d636c", o);
                var w = P(0.66f, sd * 0.2f);
                g.Cyl(0.04f, 0.04f, 0.12f, 6, w.x, y + 0.04f, w.y, "#2b2f3a", Opt(rx: Mathf.PI / 2, ry: -heading));
            }
            var u = P(-0.5f, 0);
            g.Box(0.24f, 0.22f, 0.56f, u.x, y + 0.17f, u.y, colour, o);
            g.Cyl(0.07f, 0.07f, 0.24f, Seg(8, detail), u.x, y + 0.36f, u.y, colour);
            g.Cyl(0.085f, 0.085f, 0.08f, Seg(10, detail), u.x, y + 0.085f, u.y, "#2b2f3a", Opt(rx: Mathf.PI / 2, ry: -heading));
            // the tiller, up against the wall side, its loop handle
            var t = P(-0.6f, 0);
            g.Box(0.04f, 1.0f, 0.04f, t.x, y + 0.85f, t.y, colour, Opt(ry: -heading, rz: -0.12f));
            var hdl = P(-0.66f, 0);
            g.Box(0.05f, 0.05f, 0.3f, hdl.x, y + 1.36f, hdl.y, "#1d222c", o);
        }

        /// <summary>A mesh roll cage of flattened cardboard waiting for the baler.</summary>
        static void CardboardCage(GeoBuilder g, float x, float y, float z, int detail)
        {
            const float w = 1.0f, d = 0.75f, h = 1.25f;
            const string wire = "#9aa1aa";
            foreach (int sx in new[] { -1, 1 }) foreach (int sz in new[] { -1, 1 }) g.Box(0.03f, h, 0.03f, x + sx * w / 2, y + h / 2 + 0.1f, z + sz * d / 2, wire);
            for (int k = 0; k <= 5; k++)
            {
                float yy = y + 0.12f + k * h / 5;
                g.Box(w, 0.012f, 0.012f, x, yy, z - d / 2, wire);
                g.Box(w, 0.012f, 0.012f, x, yy, z + d / 2, wire);
                g.Box(0.012f, 0.012f, d, x - w / 2, yy, z, wire);
                g.Box(0.012f, 0.012f, d, x + w / 2, yy, z, wire);
            }
            for (int k = 1; k < 6; k++)
            {
                g.Box(0.012f, h, 0.012f, x - w / 2 + k * w / 6, y + h / 2 + 0.1f, z - d / 2, wire);
                g.Box(0.012f, h, 0.012f, x - w / 2 + k * w / 6, y + h / 2 + 0.1f, z + d / 2, wire);
            }
            g.Box(w, 0.04f, d, x, y + 0.1f, z, "#7d858e");
            foreach (int sx in new[] { -1, 1 }) foreach (int sz in new[] { -1, 1 }) g.Cyl(0.04f, 0.04f, 0.04f, 6, x + sx * (w / 2 - 0.08f), y + 0.05f, z + sz * (d / 2 - 0.08f), "#2b2f3a", Opt(rx: Mathf.PI / 2));
            // the flattened boxes, stacked unevenly
            var rng = new System.Random((int)(x * 31 + z * 17));
            for (int k = 0; k < 7; k++)
            {
                float t = 0.03f + (float)rng.NextDouble() * 0.03f;
                g.Box(w - 0.12f - (float)rng.NextDouble() * 0.1f, t, d - 0.12f - (float)rng.NextDouble() * 0.1f, x + ((float)rng.NextDouble() - 0.5f) * 0.06f, y + 0.14f + k * 0.075f, z, k % 2 == 0 ? "#b98a5a" : "#c99c66", Opt(ry: ((float)rng.NextDouble() - 0.5f) * 0.12f));
            }
        }

        /// <summary>A wrap bin: a hoop frame holding a clear sack of used stretch film.</summary>
        static void WrapBin(GeoBuilder g, float x, float y, float z, int detail)
        {
            g.Cyl(0.32f, 0.32f, 0.03f, Seg(14, detail), x, y + 0.95f, z, "#2b8a52");
            foreach (int k in new[] { 0, 1, 2 })
            {
                float a = k * Mathf.PI * 2 / 3;
                g.Box(0.03f, 0.95f, 0.03f, x + Mathf.Cos(a) * 0.3f, y + 0.475f, z + Mathf.Sin(a) * 0.3f, "#2b8a52");
            }
            g.Blob(0.3f, x, y + 0.5f, z, "#dfe7ee", 0.12f, 7, Seg(10, detail), 8, Opt(gloss: 0.7f));
        }

        /// <summary>
        /// Each frame: the bays' traffic lights (red until a lorry stands on the door, green while it is docked), and the
        /// clock's hands at the site's time.
        /// </summary>
        void SyncHallKit(GameState s)
        {
            foreach (var il in interlocks)
            {
                if (il.lamp == null) continue;
                var d = s.docks[il.dockId];
                var t = d != null && !string.IsNullOrEmpty(d.truckId) ? s.trucks[d.truckId] : null;
                int st = t != null && (t.status == TruckStatus.loading || t.status == TruckStatus.unloading || t.status == TruckStatus.waiting) ? 1 : 0;
                if (st == il.state) continue;
                il.state = st;
                il.r.sharedMaterial = Lamp(STATUS_COLOURS[st == 1 ? 0 : 2]);
                var p = il.lamp.localPosition;
                il.lamp.localPosition = new Vector3(p.x, st == 1 ? il.greenY : il.redY, p.z);
            }
            if (clockHour != null && clockMinute != null)
            {
                double hour = Format.HourOf(s.time);
                float minutes = (float)((hour - Math.Floor(hour)) * 60);
                // the hands turn about the wall's normal: the clock hangs on the dock wall and is read from the hall, looking
                // south (Unity's -z), from where a turn about +z runs clockwise
                clockHour.localRotation = Quaternion.Euler(0, 0, (float)(hour % 12) * 30);
                clockMinute.localRotation = Quaternion.Euler(0, 0, minutes * 6);
            }
        }
    }
}
