using System;
using System.Collections.Generic;
using System.Globalization;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Layout
{
    public sealed class WalkGraph
    {
        public OrderedMap<Vec2> nodes = new OrderedMap<Vec2>();
        public Dictionary<string, List<string>> adj = new Dictionary<string, List<string>>();
        public HashSet<string> indoor = new HashSet<string>();
    }

    public sealed class Box4
    {
        public double x0, x1, z0, z1;
    }

    public struct Seat
    {
        public double heading;
        public double y;
    }

    /// <summary>
    /// Walkways for staff on foot (the original `layout/walkways.ts`): a small pedestrian graph, separate from the
    /// forklift lanes. Outside, a footpath runs from the staff car park north beside the truck road to the personnel
    /// door in the warehouse's east wall, and a branch leads south to the gate booth and the pavement outside the gate.
    /// Inside, people come in by the break area and use a walkway along the back of the dock staging area, with spurs
    /// to each dock door, the forklift parking spots, the chargers, the sort benches and (at the hub) the holding rows
    /// and the corridor behind the inbound doors. Where a walkway crosses a forklift lane, walkers give way.
    /// </summary>
    public static class Walkways
    {
        /// <summary>Fixed points on the walkways (the classic building's; see the helpers below for a layout's own).</summary>
        public static class WALK
        {
            /// <summary>The footpath's junction by the car park's first row, where a walk in from a bay joins the path.</summary>
            public static readonly Vec2 car = CarPark.AISLES.car;
            /// <summary>The office block's door, on its south face by the car park: office staff go in here and work at their desks.</summary>
            public static readonly Vec2 officeDoor = new Vec2(36.5, 22.7);
            /// <summary>Personnel door in the east wall: outside and inside.</summary>
            public static readonly Vec2 doorOut = new Vec2(BUILDING.x1 + 0.9, -16.6);
            public static readonly Vec2 doorIn = new Vec2(BUILDING.x1 - 1.0, -16.6);
            /// <summary>The break area just inside the door.</summary>
            public static readonly Box4 breakArea = new Box4 { x0 = -2.4, x1 = BUILDING.x1 - BUILDING.wall, z0 = -22.2, z1 = -17.4 };
            /// <summary>Walkway behind the staging lanes (between the last staging row and the main aisle).</summary>
            public const double corridorZ = -22.6;
            /// <summary>Spot beside a dock door: this far east of the door centre, just inside the wall.</summary>
            public const double checkerDx = 2.6;
            public static readonly double checkerZ = BUILDING.z1 - 0.9;
            /// <summary>Gate booth: inside at the window, and by the entry barrier.</summary>
            public static readonly Vec2[] gateSlots = { new Vec2(LANES.spine.x + 8, LANES.gateZ - 0.6), new Vec2(LANES.spine.x + 5.6, LANES.gateZ - 1.6) };
            /// <summary>The sort benches: where a sorter stands, along the north edge of the sorting area, one stand per sort bay.</summary>
            public const double sortStandZ = SORT_STAND_Z;
            /// <summary>The hub's second corridor, behind the inbound doors in the north wall (z), and the walk up the east wall to it (x from the wall).</summary>
            public const double northCorridorDz = 6.4;
            public const double eastWalkDx = 1.0;
        }

        /// <summary>How far east of the classic building's east wall a layout's stands: 0 for it, the hub's extra length for the hub.</summary>
        public static double BreakDx(SiteLayout L) => L.building.x1 - BUILDING.x1;

        /// <summary>The staff door in a layout's east wall, just outside and just inside.</summary>
        public static (Vec2 @out, Vec2 @in) StaffDoor(SiteLayout L)
        {
            double dx = BreakDx(L);
            return (new Vec2(WALK.doorOut.x + dx, WALK.doorOut.z), new Vec2(WALK.doorIn.x + dx, WALK.doorIn.z));
        }

        /// <summary>The break area by a layout's staff door.</summary>
        public static Box4 BreakAreaOf(SiteLayout L)
        {
            double dx = BreakDx(L);
            return new Box4 { x0 = WALK.breakArea.x0 + dx, x1 = WALK.breakArea.x1 + dx, z0 = WALK.breakArea.z0, z1 = WALK.breakArea.z1 };
        }

        /// <summary>Where a sorter stands to work lane bay `b` of the sorting area (the north edge, facing the lanes).</summary>
        public static Vec2 SortStand(SiteLayout L, int b)
        {
            var xs = L.sortStands;
            if (xs.Count == 0) return new Vec2(INTERIOR.sortBayXs[0], SORT_STAND_Z);
            int n = xs.Count;
            return xs[((b % n) + n) % n];
        }

        /// <summary>
        /// Seats and standing spots in the break area (people idling there use them in turn): the first eight as built,
        /// four more with the breakroom, four more again with the welfare suite. The classic building's coordinates.
        /// </summary>
        public static readonly Vec2[] BREAK_SLOTS =
        {
            new Vec2(-1.75, -18.5), new Vec2(-0.25, -18.5), new Vec2(-1.75, -20.4), new Vec2(-0.25, -20.4),
            new Vec2(-2.0, -21.6), new Vec2(-0.9, -21.7), new Vec2(-2.0, -17.8), new Vec2(-0.6, -17.8),
            new Vec2(0.75, -20.7), new Vec2(0.75, -18.9), new Vec2(0.3, -21.7), new Vec2(-1.3, -21.0),
            new Vec2(0.25, -17.75), new Vec2(-1.3, -17.75), new Vec2(1.1, -19.8), new Vec2(-0.95, -19.0),
        };

        /// <summary>Break slot `i` (wrapping) in a layout's break area.</summary>
        public static Vec2 BreakSlotAt(SiteLayout L, int i)
        {
            int n = BREAK_SLOTS.Length;
            var slot = BREAK_SLOTS[((i % n) + n) % n];
            return new Vec2(slot.x + BreakDx(L), slot.z);
        }

        /// <summary>The table in the middle of the break area (render and footprint; the classic coordinates, see BreakDx).</summary>
        public static class BREAK_TABLE
        {
            public const double x = -1.0, z = -19.45, w = 2.2, d = 0.62;
        }

        /// <summary>The break slots that are seats, with the way someone sits on them (heading) and the seat's height above the warehouse floor.</summary>
        public static readonly Dictionary<int, Seat> BREAK_SEATS = new Dictionary<int, Seat>
        {
            [0] = new Seat { heading = -Math.PI / 2, y = 0.46 },
            [1] = new Seat { heading = -Math.PI / 2, y = 0.46 },
            [2] = new Seat { heading = Math.PI / 2, y = 0.46 },
            [3] = new Seat { heading = Math.PI / 2, y = 0.46 },
            [12] = new Seat { heading = -Math.PI / 2, y = 0.42 },
            [13] = new Seat { heading = -Math.PI / 2, y = 0.42 },
        };

        /// <summary>Where a dock checker stands: beside the door, just inside the wall it is in.</summary>
        public static Vec2 CheckerSpot(DockDef d) => new Vec2(d.x + WALK.checkerDx, d.side == DockSide.north ? d.wallZ + 0.9 : WALK.checkerZ);

        /// <summary>Where an operator stands to climb onto a forklift parked in a park spot, or plugged in at a charger.</summary>
        public static Vec2 ParkSide(double parkX) => new Vec2(parkX + 1.25, INTERIOR.parkZ);

        public static Vec2 ChargerSide(double chargerZ) => new Vec2(INTERIOR.chargerX + 0.3, chargerZ - 1.3);

        /// <summary>Lane between the westmost rack face and the charger lane, used to walk to the chargers.</summary>
        const double CHARGER_WALK_X = -40.0;

        /// <summary>The footpath down the east of the yard: beside the entrance lane at the classic building, east of the hub's longer building.</summary>
        public static double FootpathX(SiteLayout L) => Math.Max(31.6, L.building.x1 + 1.5);

        static string F2(double x) => x.ToString("F2", CultureInfo.InvariantCulture);

        /// <summary>The pedestrian graph for a site layout.</summary>
        public static WalkGraph WalkGraphOf(SiteLayout L)
        {
            if (L.walkGraphCache != null) return L.walkGraphCache;
            var g = new WalkGraph();
            var nodes = g.nodes;
            var adj = g.adj;
            string Add(string id, Vec2 p, bool inside)
            {
                nodes[id] = new Vec2(p.x, p.z);
                if (!adj.ContainsKey(id)) adj[id] = new List<string>();
                if (inside) g.indoor.Add(id);
                return id;
            }
            void Link(string a, string b)
            {
                if (!adj[a].Contains(b)) adj[a].Add(b);
                if (!adj[b].Contains(a)) adj[b].Add(a);
            }
            var door = StaffDoor(L);

            // --- outside -----------------------------------------------------------------
            double pathX = FootpathX(L);
            Add("car", WALK.car, false);
            Add("o1", new Vec2(pathX, WALK.car.z), false);
            // the north car park's aisle joins the footpath part way up
            Add("o3", new Vec2(pathX, CarPark.AISLES.N.z), false);
            Add("o2", new Vec2(pathX, door.@out.z), false);
            Add("doorOut", door.@out, false);
            Link("car", "o1");
            Link("o1", "o3");
            Link("o3", "o2");
            Link("o2", "doorOut");
            Add("aisleN", CarPark.AISLES.N, false);
            Link("o3", "aisleN");
            Add("officeDoor", WALK.officeDoor, false);
            Link("car", "officeDoor");
            // south past the car park's second row to the gate, and on through the gate to the pavement outside
            double gy = LANES.gateZ - 4.4;
            Add("aisleB", CarPark.AISLES.B, false);
            Add("g1", new Vec2(WALK.car.x, gy), false);
            Add("g2", new Vec2(WALK.gateSlots[0].x, gy), false);
            Add("g3", new Vec2(WALK.gateSlots[1].x, gy), false);
            Add("gateDoor", new Vec2(WALK.gateSlots[0].x, LANES.gateZ - 2.8), false);
            Add("gate0", WALK.gateSlots[0], false);
            Add("gate1", WALK.gateSlots[1], false);
            Add("aisleC", CarPark.AISLES.C, false);
            Add("gateSide", new Vec2(31.0, LANES.gateZ - 3.0), false);
            Add("gateIn", new Vec2(31.0, LANES.gateZ + 2.6), false);
            Add("roadPark", CarPark.ROAD.stand, false);
            Link("car", "aisleB");
            Link("aisleB", "g1");
            Link("g1", "g2");
            Link("g1", "g3");
            Link("g2", "gateDoor");
            Link("gateDoor", "gate0");
            Link("g3", "gate1");
            Link("g2", "aisleC");
            Link("g2", "gateSide");
            Link("gateSide", "gateIn");
            Link("gateIn", "roadPark");

            // --- inside ------------------------------------------------------------------
            Add("doorIn", door.@in, true);
            Link("doorOut", "doorIn");
            double spineX = door.@in.x;
            Add("brk", new Vec2(spineX, -19.6), true);
            Link("doorIn", "brk");
            for (int i = 0; i < BREAK_SLOTS.Length; i++)
            {
                Add($"seat{i}", BreakSlotAt(L, i), true);
                Link("brk", $"seat{i}");
            }
            // corridor: a chain of nodes ordered by x along the back of the staging area
            double cz = WALK.corridorZ;
            var xs = new HashSet<double> { spineX };
            var southDocks = new List<DockDef>();
            foreach (var d in L.docks) if (d.side == DockSide.south) southDocks.Add(d);
            foreach (var d in southDocks) xs.Add(d.x + 4);
            if (southDocks.Count > 0) xs.Add(southDocks[0].x - 4);
            double[] parkXs = L.hub ? HUB.parkXs : INTERIOR.parkXs;
            foreach (var px in parkXs) if (px + 1.25 < spineX - 0.3) xs.Add(px + 1.25);
            if (L.chargers.Count > 0) xs.Add(CHARGER_WALK_X);
            var sorted = new List<double>(xs);
            sorted.Sort((a, b) => b.CompareTo(a)); // east to west
            string Cid(double x) => "c:" + F2(x);
            for (int i = 0; i < sorted.Count; i++)
            {
                Add(Cid(sorted[i]), new Vec2(sorted[i], cz), true);
                if (i > 0) Link(Cid(sorted[i - 1]), Cid(sorted[i]));
            }
            Link("brk", Cid(spineX));
            // dock checker spots: up the gap east of each door's staging lane, then along the wall
            foreach (var d in southDocks)
            {
                double gapX = d.x + 4;
                string top = Add($"dk:{d.id}:top", new Vec2(gapX, WALK.checkerZ), true);
                Link(Cid(gapX), top);
                string spot = Add($"dk:{d.id}", CheckerSpot(d), true);
                Link(top, spot);
            }
            // forklift parking spots, across the main aisle
            foreach (var px in parkXs)
            {
                var side = ParkSide(px);
                string id = Add("pk:" + F2(px), side, true);
                string from = side.x < spineX - 0.3 ? Cid(side.x) : Cid(spineX);
                Link(from, id);
            }
            string NearestPk(Vec2 p)
            {
                string best = "";
                double bd = double.PositiveInfinity;
                foreach (var kv in nodes)
                {
                    if (!kv.Key.StartsWith("pk:", StringComparison.Ordinal)) continue;
                    double d = MathUtil.Hypot(kv.Value.x - p.x, kv.Value.z - p.z);
                    if (d < bd)
                    {
                        bd = d;
                        best = kv.Key;
                    }
                }
                return best;
            }
            // the sort benches, south of the parking row: a chain of stands reached from the nearest parking spur at each end
            // (at the hub, lane by lane: each lane's stands, and the repack bench's stand on from the last)
            if (L.sortingArea && L.sortStands.Count > 0)
            {
                var stands = L.sortStands;
                for (int b = 0; b < stands.Count; b++)
                {
                    Add($"srt{b}", stands[b], true);
                    if (b > 0) Link($"srt{b - 1}", $"srt{b}");
                }
                string west = NearestPk(stands[0]);
                string east = NearestPk(stands[stands.Count - 1]);
                if (west != "") Link(west, "srt0");
                if (east != "") Link(east, $"srt{stands.Count - 1}");
                if (L.repack != null)
                {
                    Add("rpk", L.repack.stand, true);
                    Link($"srt{stands.Count - 1}", "rpk");
                    string near = NearestPk(L.repack.stand);
                    if (near != "") Link(near, "rpk");
                }
            }
            // the hub's holding rows: across the cross aisle at each aisle's mouth, then down the aisle, a spot at every position
            if (L.hub && L.rackFaces > 0)
            {
                var aisles = new List<int>();
                foreach (var f in RackFacesOf(true, L.rackFaces)) if (!aisles.Contains(f.aisle)) aisles.Add(f.aisle);
                aisles.Sort();
                // the mouths in a chain along the north edge of the cross aisle, joined to the parking spur nearest the bank at
                // the east end: the sorters' way from the bank to the rows
                string east = "";
                foreach (var a in aisles)
                {
                    string id = Add($"am:A{a + 1}", new Vec2(AISLE_XS[a], HUB.rowBays[0] + 1.5), true);
                    if (east != "") Link(east, id);
                    east = id;
                }
                if (east != "")
                {
                    string near = NearestPk(nodes[east]);
                    if (near != "") Link(near, east);
                }
                foreach (var a in aisles)
                {
                    double ax = AISLE_XS[a];
                    // the corridor's nearest node west of the spine
                    string from = Cid(spineX);
                    double bd = double.PositiveInfinity;
                    foreach (var x in sorted)
                    {
                        double d = Math.Abs(x - ax);
                        if (d < bd)
                        {
                            bd = d;
                            from = Cid(x);
                        }
                    }
                    string prev = $"am:A{a + 1}";
                    Link(from, prev);
                    for (int b = 0; b < HUB.rowBays.Length; b++)
                    {
                        string n = Add($"w:A{a + 1}:b{b}", new Vec2(ax, HUB.rowBays[b]), true);
                        Link(prev, n);
                        prev = n;
                    }
                }
            }
            // chargers along the west wall
            if (L.chargers.Count > 0)
            {
                string prev = Cid(CHARGER_WALK_X);
                foreach (var c in L.chargers)
                {
                    var side = ChargerSide(c.z);
                    string lane = Add($"cw:{c.id}", new Vec2(CHARGER_WALK_X, side.z), true);
                    Link(prev, lane);
                    prev = lane;
                    string at = Add($"ch:{c.id}", side, true);
                    Link(lane, at);
                }
            }
            // the hub's inbound doors: up the east wall from the break area to a corridor behind the north wall, then west
            // along it with a spur to the checker's spot at each door
            var northDocks = new List<DockDef>();
            foreach (var d in L.docks) if (d.side == DockSide.north) northDocks.Add(d);
            if (northDocks.Count > 0)
            {
                double ex = L.building.x1 - WALK.eastWalkDx;
                double nz = L.building.z0 + WALK.northCorridorDz;
                string up = Add("ne", new Vec2(ex, nz), true);
                Link(Cid(spineX), up);
                string Nid(double x) => "n:" + F2(x);
                var nxsSet = new HashSet<double> { ex };
                foreach (var d in northDocks) nxsSet.Add(d.x + 4);
                var nxs = new List<double>(nxsSet);
                nxs.Sort((a, b) => b.CompareTo(a));
                string prev = up;
                foreach (var x in nxs)
                {
                    if (Math.Abs(x - ex) < 1e-6) continue;
                    string n = Add(Nid(x), new Vec2(x, nz), true);
                    Link(prev, n);
                    prev = n;
                }
                foreach (var d in northDocks)
                {
                    string spot = Add($"dk:{d.id}", CheckerSpot(d), true);
                    Link(Nid(d.x + 4), spot);
                }
            }
            L.walkGraphCache = g;
            return g;
        }

        /// <summary>Nearest node to a point, on the same side of the warehouse wall.</summary>
        public static string NearestWalkNode(WalkGraph g, Vec2 p, bool inside)
        {
            string best = "";
            double bd = double.PositiveInfinity;
            foreach (var kv in g.nodes)
            {
                if (g.indoor.Contains(kv.Key) != inside) continue;
                var n = kv.Value;
                double d = (n.x - p.x) * (n.x - p.x) + (n.z - p.z) * (n.z - p.z);
                if (d < bd)
                {
                    bd = d;
                    best = kv.Key;
                }
            }
            return best;
        }

        /// <summary>Shortest node path (Dijkstra; the graph is tiny).</summary>
        static List<string> Shortest(WalkGraph g, string from, string to)
        {
            if (from == to) return new List<string> { from };
            var dist = new Dictionary<string, double> { [from] = 0 };
            var prev = new Dictionary<string, string>();
            // the open set in insertion order, as a JS Set iterates
            var open = new OrderedMap<bool> { [from] = true };
            var done = new HashSet<string>();
            while (open.Count > 0)
            {
                string cur = "";
                double cd = double.PositiveInfinity;
                foreach (var kv in open)
                {
                    if (dist[kv.Key] < cd)
                    {
                        cd = dist[kv.Key];
                        cur = kv.Key;
                    }
                }
                open.Remove(cur);
                if (cur == to) break;
                done.Add(cur);
                var a = g.nodes[cur];
                if (!g.adj.TryGetValue(cur, out var nbs)) continue;
                foreach (var nb in nbs)
                {
                    if (done.Contains(nb)) continue;
                    var b = g.nodes[nb];
                    double nd = cd + MathUtil.Hypot(a.x - b.x, a.z - b.z);
                    if (nd < (dist.TryGetValue(nb, out var old) ? old : double.PositiveInfinity))
                    {
                        dist[nb] = nd;
                        prev[nb] = cur;
                        open[nb] = true;
                    }
                }
            }
            if (!dist.ContainsKey(to)) return null;
            var ids = new List<string> { to };
            while (ids[0] != from) ids.Insert(0, prev[ids[0]]);
            return ids;
        }

        /// <summary>
        /// Waypoints from a point (indoors or out) to a walkway node, and optionally on to an exact spot near that
        /// node. The first waypoint is the nearest walkway node unless the walker is already standing on it.
        /// </summary>
        public static List<Vec2> WalkRoute(WalkGraph g, Vec2 from, bool inside, string toNode, Vec2? finalSpot = null)
        {
            string start = NearestWalkNode(g, from, inside);
            var ids = Shortest(g, start, toNode) ?? new List<string> { start };
            var o = new List<Vec2>(ids.Count + 1);
            foreach (var id in ids) o.Add(g.nodes[id]);
            if (o.Count > 1 && MathUtil.Hypot(o[0].x - from.x, o[0].z - from.z) < 0.4) o.RemoveAt(0);
            // skip a first node that lies behind us on the way to the second one
            if (o.Count > 1)
            {
                var a = o[0];
                var b = o[1];
                double ab = MathUtil.Hypot(b.x - a.x, b.z - a.z);
                double fb = MathUtil.Hypot(b.x - from.x, b.z - from.z);
                double fa = MathUtil.Hypot(a.x - from.x, a.z - from.z);
                if (fb < ab && fa < 3) o.RemoveAt(0);
            }
            if (finalSpot != null) o.Add(finalSpot.Value);
            return o;
        }

        /// <summary>The walkway node nearest to an indoor spot (for spots that are not nodes themselves).</summary>
        public static string NodeNear(WalkGraph g, Vec2 p) => NearestWalkNode(g, p, true);
    }
}
