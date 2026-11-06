using System;
using System.Collections.Generic;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Layout
{
    public struct Vec3
    {
        public double x, y, z;
        public Vec3(double x, double y, double z)
        {
            this.x = x; this.y = y; this.z = z;
        }
    }

    /// <summary>A point along a conveyor segment and the direction it runs there (yaw about y, pitch up).</summary>
    public struct ConveyorPoint
    {
        public double x, y, z, yaw, pitch;
    }

    public sealed class ConveyorSegment
    {
        public string id;
        /// <summary>Polyline the consignments follow, and the arc length at each point.</summary>
        public List<Vec3> pts;
        public List<double> cum;
        public double length;
        /// <summary>The segment a consignment moves on to at the end; null for the root, which it leaves by a chute.</summary>
        public string next;
        /// <summary>The dock whose feeder this is, if it is one.</summary>
        public string dock;
    }

    public sealed class ConveyorNet
    {
        public string key;
        public Dictionary<string, ConveyorSegment> segments = new Dictionary<string, ConveyorSegment>();
        /// <summary>The feeder of each conveyor dock.</summary>
        public Dictionary<string, string> feeder = new Dictionary<string, string>();
        /// <summary>Segments downstream first: the root, then the pieces nearest it, then what feeds them.</summary>
        public List<string> order = new List<string>();
        /// <summary>Segments feeding into each segment.</summary>
        public Dictionary<string, List<string>> inputs = new Dictionary<string, List<string>>();
        /// <summary>Arc length along the root where each sort lane's chute leaves the line.</summary>
        public Dictionary<string, double> chutes = new Dictionary<string, double>();
        /// <summary>Arc length along the root by which a consignment must know its sort lane (it waits here for one).</summary>
        public double decideAt;
        /// <summary>The hub's loop sorter: the return leg (segment LOOP) comes onto the root again at this arc length. Null elsewhere.</summary>
        public double? loopEntersAt;
        /// <summary>The conveyor docks, west to east.</summary>
        public List<string> docks = new List<string>();

        public bool HasLoop => loopEntersAt != null;
    }

    /// <summary>
    /// The inbound conveyors (the original `layout/conveyors.ts`): roller lines that carry deliveries from the dock
    /// doors to the sorting area, the way a parcel hub runs (no forklift at the door). The line is a small tree of
    /// segments: a feeder per dock, a trunk piece from each dock's junction to the next one towards the sorting area,
    /// and the root over the sort lane; the hub adds the loop sorter's return leg. Positions are world metres.
    /// </summary>
    public static class Conveyors
    {
        /// <summary>Conveyor geometry and tuning. Units: metres, sim seconds.</summary>
        public static class CONVEYOR
        {
            /// <summary>Height of the rollers at the door, overhead, and over the sort lane.</summary>
            public const double doorY = FLOOR_Y + 0.62;
            public const double highY = FLOOR_Y + 4.5;
            public const double sortY = FLOOR_Y + 3.6;
            /// <summary>The feeder starts just inside the door and runs flat to here, then climbs to the overhead run (the south wall's doors).</summary>
            public static readonly double startZ = DOCK_WALL_Z - 0.45;
            public static readonly double flatZ = DOCK_WALL_Z - 2.0;
            public const double climbZ = -21.4;
            /// <summary>The overhead run, east–west above the walkway behind the staging lanes.</summary>
            public const double highZ = -22.5;
            /// <summary>Where every line goes into the sorting area (the classic building's; a layout's own come from its sort hall).</summary>
            public const double rootX = INTERIOR.sortSpurX;
            public const double sortZ = INTERIOR.sortLaneZ;
            public static readonly double endX = INTERIOR.sortBayXs[INTERIOR.sortBayXs.Length - 1] + 0.9;
            /// <summary>Width of the roller bed.</summary>
            public const double width = 0.78;
            /// <summary>How far the boom reaches into a docked trailer.</summary>
            public const double boom = 2.6;
            /// <summary>Belt speed (m per sim second) and the room each cage or pallet takes on it.</summary>
            public const double speed = 2.2;
            public const double gap = 1.9;
            /// <summary>Sim seconds the dock crew takes to lift one cage or pallet onto the boom: a rookie dock checker (the driver alone takes `noCrew` times as long).</summary>
            public const double unloadSeconds = 3;
            public const double noCrew = 2.2;
            /// <summary>Fitting a conveyor to another dock (the sorting area comes with its first).</summary>
            public const double fitCost = 6000;
        }

        public struct FeederZs
        {
            public double startZ, flatZ, climbZ, highZ;
        }

        /// <summary>A door's feeder geometry in z, by the wall it is in.</summary>
        public static FeederZs FeederZsOf(DockSide side)
        {
            if (side == DockSide.north)
            {
                double z0 = HUB.building.z0;
                return new FeederZs { startZ = z0 + 0.45, flatZ = z0 + 2.0, climbZ = z0 + 7.4, highZ = z0 + 8.5 };
            }
            return new FeederZs { startZ = CONVEYOR.startZ, flatZ = CONVEYOR.flatZ, climbZ = CONVEYOR.climbZ, highZ = CONVEYOR.highZ };
        }

        public const string ROOT = "R";
        /// <summary>The hub loop sorter's return leg (SorterLoopPoints).</summary>
        public const string LOOP = "LOOP";

        /// <summary>
        /// The hub's loop sorter's return leg: from the east end of the run over the chutes, round a half circle at that
        /// end (a little higher), back west along the bank's north side, and round a half circle at the west end down
        /// onto the run where it starts (the root's fourth point).
        /// </summary>
        public static List<Vec3> SorterLoopPoints(List<Vec3> root, double laneZ)
        {
            var start = root[3];
            var end = root[root.Count - 1];
            double r = 1.3;
            double zc = laneZ - r;
            double y0 = end.y;
            double ry = y0 + 0.2;
            int n = 12;
            var pts = new List<Vec3> { new Vec3(end.x, y0, laneZ) };
            for (int k = 1; k <= n; k++)
            {
                double f = ((double)k / n) * Math.PI;
                pts.Add(new Vec3(end.x + r * JsMath.Sin(f), y0 + (ry - y0) * ((double)k / n), zc + r * JsMath.Cos(f)));
            }
            for (int k = 0; k <= n; k++)
            {
                double f = ((double)k / n) * Math.PI;
                pts.Add(new Vec3(start.x - r * JsMath.Sin(f), ry + (y0 - ry) * ((double)k / n), zc - r * JsMath.Cos(f)));
            }
            pts[pts.Count - 1] = new Vec3(start.x, start.y, start.z);
            return pts;
        }

        static ConveyorSegment Polyline(string id, List<Vec3> pts, string next, string dock = null)
        {
            var cum = new List<double>(pts.Count) { 0 };
            for (int i = 1; i < pts.Count; i++)
            {
                var a = pts[i - 1];
                var b = pts[i];
                cum.Add(cum[i - 1] + JsMath.Hypot(b.x - a.x, b.y - a.y, b.z - a.z));
            }
            return new ConveyorSegment { id = id, pts = pts, cum = cum, length = cum[cum.Count - 1], next = next, dock = dock };
        }

        /// <summary>The point `s` metres along a segment, and the direction it runs there (yaw about y, pitch up).</summary>
        public static ConveyorPoint PointAt(ConveyorSegment seg, double s)
        {
            double d = Math.Max(0, Math.Min(seg.length, s));
            int k = 1;
            while (k < seg.cum.Count - 1 && seg.cum[k] < d) k++;
            var a = seg.pts[k - 1];
            var b = seg.pts[k];
            double len = seg.cum[k] - seg.cum[k - 1];
            double t = len > 1e-9 ? (d - seg.cum[k - 1]) / len : 0;
            double dx = b.x - a.x;
            double dy = b.y - a.y;
            double dz = b.z - a.z;
            return new ConveyorPoint
            {
                x = a.x + dx * t,
                y = a.y + dy * t,
                z = a.z + dz * t,
                yaw = JsMath.Atan2(dz, dx),
                pitch = JsMath.Atan2(dy, MathUtil.Hypot(dx, dz)),
            };
        }

        /// <summary>The feeder of a dock at `x` in wall `side`: along the boom's end inside the door, flat to the scan arch, up to the overhead run.</summary>
        static List<Vec3> FeederPoints(double x, DockSide side)
        {
            var z = FeederZsOf(side);
            return new List<Vec3>
            {
                new Vec3(x, CONVEYOR.doorY, z.startZ),
                new Vec3(x, CONVEYOR.doorY, z.flatZ),
                new Vec3(x, CONVEYOR.highY, z.climbZ),
                new Vec3(x, CONVEYOR.highY, z.highZ),
            };
        }

        struct SortRun
        {
            public double rootX, sortZ, endX;
        }

        /// <summary>Where a layout's line goes into its sorting area: over the first lane's spur, then east above the lanes to past the last bay.</summary>
        static SortRun SortRunOf(SiteLayout L)
        {
            var sort = L.sort;
            if (sort == null) return new SortRun { rootX = CONVEYOR.rootX, sortZ = CONVEYOR.sortZ, endX = CONVEYOR.endX };
            var first = sort.lanes[0];
            var last = sort.lanes[sort.lanes.Length - 1];
            return new SortRun { rootX = first.spurX, sortZ = sort.laneZ, endX = last.bayXs[last.bayXs.Length - 1] + 0.9 };
        }

        /// <summary>The root: from the overhead run over the spur, across the cross aisle (the classic building) or down from the run behind the north wall (the hub), then down a little and east above the sort lane.</summary>
        static List<Vec3> RootPoints(SiteLayout L, double highZ)
        {
            var run = SortRunOf(L);
            int towards = highZ < run.sortZ ? 1 : -1;
            return new List<Vec3>
            {
                new Vec3(run.rootX, CONVEYOR.highY, highZ),
                new Vec3(run.rootX, CONVEYOR.highY, run.sortZ - towards * 1.2),
                new Vec3(run.rootX + 0.6, CONVEYOR.sortY + 0.35, run.sortZ),
                new Vec3(run.rootX + 1.0, CONVEYOR.sortY, run.sortZ),
                new Vec3(run.endX, CONVEYOR.sortY, run.sortZ),
            };
        }

        /// <summary>
        /// The conveyor line for a site whose docks `docks` (ids) have a conveyor fitted, or null with none (or without a
        /// sorting area to run to). Cached per layout and dock list.
        /// </summary>
        public static ConveyorNet ConveyorNetOf(SiteLayout L, List<string> docks)
        {
            if (!L.sortingArea || docks.Count == 0) return null;
            var defs = new List<DockDef>();
            foreach (var d in L.docks) if (docks.Contains(d.id)) defs.Add(d);
            if (defs.Count == 0) return null;
            defs.Sort((a, b) => a.x.CompareTo(b.x));
            var ids = new List<string>();
            foreach (var d in defs) ids.Add(d.id);
            string key = L.signature + "|" + string.Join(",", ids);
            // locked as GetLayout's cache is: a layout is shared by every game on the same fixtures, and the tests run
            // games on several threads at once (the game itself reads it from one)
            lock (L.conveyorCache)
            {
                if (L.conveyorCache.TryGetValue(key, out var hit)) return hit;
                var built = BuildNet(L, defs, ids, key);
                if (L.conveyorCache.Count > 32) L.conveyorCache.Clear();
                L.conveyorCache[key] = built;
                return built;
            }
        }

        /// <summary>The conveyor line ConveyorNetOf caches, for the docks `defs` (by x) with ids `ids`.</summary>
        static ConveyorNet BuildNet(SiteLayout L, List<DockDef> defs, List<string> ids, string key)
        {
            var side = defs[0].side;
            double highZ = FeederZsOf(side).highZ;
            var run = SortRunOf(L);
            var net = new ConveyorNet { key = key, docks = ids };
            void Add(ConveyorSegment seg)
            {
                net.segments[seg.id] = seg;
                if (!net.inputs.ContainsKey(seg.id)) net.inputs[seg.id] = new List<string>();
                if (seg.next != null)
                {
                    if (!net.inputs.TryGetValue(seg.next, out var list)) net.inputs[seg.next] = list = new List<string>();
                    list.Add(seg.id);
                }
            }
            Add(Polyline(ROOT, RootPoints(L, highZ), null));
            // the docks either side of the spur, each side flowing towards it; a dock right by the spur feeds the root itself
            bool Near(double x) => Math.Abs(x - run.rootX) < 0.75;
            var west = new List<DockDef>();
            var east = new List<DockDef>();
            foreach (var d in defs)
            {
                if (Near(d.x)) continue;
                if (d.x < run.rootX) west.Add(d);
                else if (d.x > run.rootX) east.Add(d);
            }
            east.Reverse();
            foreach (var group in new[] { west, east })
            {
                for (int i = 0; i < group.Count; i++)
                {
                    var d = group[i];
                    var nextDock = i + 1 < group.Count ? group[i + 1] : null;
                    string trunk = $"T:{d.id}";
                    double toX = nextDock != null ? nextDock.x : run.rootX;
                    Add(Polyline(trunk, new List<Vec3> { new Vec3(d.x, CONVEYOR.highY, highZ), new Vec3(toX, CONVEYOR.highY, highZ) }, nextDock != null ? $"T:{nextDock.id}" : ROOT));
                    string f = $"F:{d.id}";
                    Add(Polyline(f, FeederPoints(d.x, d.side), trunk, d.id));
                    net.feeder[d.id] = f;
                }
            }
            foreach (var d in defs)
            {
                if (!Near(d.x)) continue;
                string f = $"F:{d.id}";
                var pts = FeederPoints(d.x, d.side);
                pts.Add(new Vec3(run.rootX, CONVEYOR.highY, highZ));
                Add(Polyline(f, pts, ROOT, d.id));
                net.feeder[d.id] = f;
            }
            // downstream first: walk up from the root
            var queue = new Queue<string>();
            queue.Enqueue(ROOT);
            while (queue.Count > 0)
            {
                string id = queue.Dequeue();
                net.order.Add(id);
                if (net.inputs.TryGetValue(id, out var ups)) foreach (var up in ups) queue.Enqueue(up);
            }
            // the chutes: where the root passes over each sort lane's bay
            var root = net.segments[ROOT];
            double Along(double x)
            {
                for (int k = 3; k < root.pts.Count; k++)
                {
                    var a = root.pts[k - 1];
                    var b = root.pts[k];
                    if (x > b.x && k < root.pts.Count - 1) continue;
                    double t = Math.Max(0, Math.Min(1, (x - a.x) / Math.Max(1e-6, b.x - a.x)));
                    return root.cum[k - 1] + t * (root.cum[k] - root.cum[k - 1]);
                }
                return root.length;
            }
            foreach (var id in L.sortSlotIds) net.chutes[id] = Along(L.slots[id].x);
            net.decideAt = root.cum[2] - 0.05;
            // the hub's loop sorter: what finds no free chute goes round again (conveyorSystem)
            if (L.hub && L.sort != null && root.pts.Count >= 5)
            {
                net.segments[LOOP] = Polyline(LOOP, SorterLoopPoints(root.pts, L.sort.laneZ), null);
                net.order.Add(LOOP);
                net.loopEntersAt = root.cum[3];
            }
            return net;
        }

        /// <summary>The docks of a site that have a conveyor fitted (working), by id.</summary>
        public static List<string> ConveyorDocks(OrderedMap<Dock> docks)
        {
            var o = new List<string>();
            foreach (var d in docks.ValuesInPlace) if (d.conveyor == DockConveyor.fitted) o.Add(d.id);
            o.Sort(string.CompareOrdinal);
            return o;
        }

        /// <summary>The world point where a chute drops into a sort lane: over the lane's far half, a little above a cage's top.</summary>
        public static Vec3 ChuteFoot(SiteLayout L, string slotId)
        {
            var def = L.slots[slotId];
            double laneZ = L.sort?.laneZ ?? CONVEYOR.sortZ;
            double toward = MathUtil.Sign(def.z - laneZ);
            if (toward == 0) toward = 1;
            return new Vec3(def.x, FLOOR_Y + 1.95, def.z + toward * 0.15);
        }

        /// <summary>The building's roof underside, for the hangers of the overhead runs.</summary>
        public static readonly double ROOF_Y = BUILDING.height - 0.3;
    }
}
