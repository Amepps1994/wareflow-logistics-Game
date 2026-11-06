using System;
using System.Collections.Generic;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Systems
{
    public enum TrafficZoneKind { aisle, dock, sort, hold, cold, hazard, charge, cross }

    public sealed class TrafficZone
    {
        public string id;
        public string label;
        public TrafficZoneKind kind;
        /// <summary>Its floor area (for the overlay), padded to the lane's width.</summary>
        public double x0;
        public double x1;
        public double z0;
        public double z1;
    }

    public struct TrafficSumInfo
    {
        public double secs, held, queued, jobs, went;
    }

    /// <summary>
    /// The forklift traffic meter behind the heat map (the original `systems/trafficMeter.ts`): once a sim second it reads,
    /// for every lane a forklift has to itself and for the cross aisle in three stretches, whether a forklift is in it,
    /// how many queue for it, how many jobs it holds back, and how many went in; the readings go into ten-game-minute
    /// buckets, the last six game hours kept. Passive: nothing in the simulation reads the record, and reading it draws
    /// no random number, so a game plays the same with or without it.
    /// </summary>
    public static class TrafficMeter
    {
        /// <summary>Sim seconds in a bucket (ten game minutes).</summary>
        public const double bucketSeconds = 60;
        /// <summary>Buckets kept: six game hours.</summary>
        public const int keep = 36;
        /// <summary>Half the cross aisle's width, for the stretches' areas and who is on them (m).</summary>
        public const double crossHalf = 1.6;

        public static TrafficRecord EmptyTraffic() => new TrafficRecord { buckets = new List<TrafficBucket>(), holders = new OrderedMap<string>() };

        const double LANE_HALF = 1.25;

        static (string label, TrafficZoneKind kind) LabelOf(string id)
        {
            if (id.StartsWith("aisle:", StringComparison.Ordinal)) return ($"Aisle {Tail(id, 7)}", TrafficZoneKind.aisle);
            if (id.StartsWith("dock:", StringComparison.Ordinal)) return ($"Dock {Tail(id, 6)} lane", TrafficZoneKind.dock);
            if (id == "sort") return ("Sorting area", TrafficZoneKind.sort);
            if (id == "sort2") return ("Sorting area, east lane", TrafficZoneKind.sort);
            if (id == "hold") return ("Holding strip", TrafficZoneKind.hold);
            if (id == "cold") return ("Cold room", TrafficZoneKind.cold);
            if (id == "hazard") return ("Hazard cage", TrafficZoneKind.hazard);
            return (id, TrafficZoneKind.charge);
        }

        static string Tail(string s, int from) => from < s.Length ? s.Substring(from) : "";

        static readonly Dictionary<string, List<TrafficZone>> zoneCache = new Dictionary<string, List<TrafficZone>>();

        sealed class Bounds
        {
            public double x0 = double.PositiveInfinity, x1 = double.NegativeInfinity, z0 = double.PositiveInfinity, z1 = double.NegativeInfinity;
        }

        /// <summary>
        /// The zones of a layout: every lockable lane (bounded by its nodes and padded to a lane's width) and the cross aisle
        /// in three stretches, west to east. Ids are the lanes' own and 'cross:W', 'cross:M', 'cross:E'.
        /// </summary>
        public static List<TrafficZone> TrafficZones(SiteLayout L)
        {
            // the cache is locked: the game reads it from one thread, the tests from several at once
            lock (zoneCache)
                if (zoneCache.TryGetValue(L.signature, out var hit)) return hit;
            var bounds = new Dictionary<string, Bounds>();
            var order = new List<string>();
            double cx0 = double.PositiveInfinity;
            double cx1 = double.NegativeInfinity;
            foreach (var n in L.nodes.ValuesInPlace)
            {
                if (n.zone == "main")
                {
                    cx0 = Math.Min(cx0, n.x);
                    cx1 = Math.Max(cx1, n.x);
                    continue;
                }
                // lanes a forklift has to itself only (the charger lane and parking are open to all)
                if (!NavGraph.IsLockedZone(n.zone)) continue;
                if (!bounds.TryGetValue(n.zone, out var b))
                {
                    b = new Bounds();
                    bounds[n.zone] = b;
                    order.Add(n.zone);
                }
                b.x0 = Math.Min(b.x0, n.x);
                b.x1 = Math.Max(b.x1, n.x);
                b.z0 = Math.Min(b.z0, n.z);
                b.z1 = Math.Max(b.z1, n.z);
            }
            var o = new List<TrafficZone>();
            order.StableSort((a, c) => string.CompareOrdinal(a, c) < 0 ? -1 : 1);
            foreach (var id in order)
            {
                var b = bounds[id];
                // stop a lane at the cross aisle's edge, so the two never overlap on the floor
                double cz = INTERIOR.crossZ;
                double z0 = b.z0 - LANE_HALF;
                double z1 = b.z1 + LANE_HALF;
                if (z1 > cz - crossHalf && z0 < cz - crossHalf) z1 = Math.Min(z1, cz - crossHalf);
                if (z0 < cz + crossHalf && z1 > cz + crossHalf) z0 = Math.Max(z0, cz + crossHalf);
                var (label, kind) = LabelOf(id);
                o.Add(new TrafficZone { id = id, label = label, kind = kind, x0 = b.x0 - LANE_HALF, x1 = b.x1 + LANE_HALF, z0 = z0, z1 = z1 });
            }
            if (Js.Finite(cx0))
            {
                double x0 = Math.Max(cx0, BUILDING.x0);
                double x1 = Math.Min(cx1, BUILDING.x1);
                double third = (x1 - x0) / 3;
                string[] ids = { "cross:W", "cross:M", "cross:E" };
                string[] labels = { "Cross aisle, west", "Cross aisle, middle", "Cross aisle, east" };
                for (int k = 0; k < 3; k++)
                    o.Add(new TrafficZone { id = ids[k], label = labels[k], kind = TrafficZoneKind.cross, x0 = x0 + k * third, x1 = x0 + (k + 1) * third, z0 = INTERIOR.crossZ - crossHalf, z1 = INTERIOR.crossZ + crossHalf });
            }
            lock (zoneCache)
            {
                // made meanwhile on another thread: keep the one already handed out
                if (zoneCache.TryGetValue(L.signature, out var made)) return made;
                if (zoneCache.Count > 32) zoneCache.Clear();
                zoneCache[L.signature] = o;
                return o;
            }
        }

        /// <summary>The bucket the reading at this sim time goes in (made, and the oldest dropped, when a new one starts).</summary>
        static TrafficBucket BucketFor(TrafficRecord rec, double time)
        {
            int at = (int)Math.Floor(time / bucketSeconds);
            var last = rec.buckets.Last();
            if (last != null && last.at == at) return last;
            var b = new TrafficBucket { at = at, secs = 0, zones = new OrderedMap<double[]>() };
            rec.buckets.Add(b);
            if (rec.buckets.Count > keep) rec.buckets.RemoveRange(0, rec.buckets.Count - keep);
            return b;
        }

        /// <summary>Once a sim second: read every zone into the current bucket.</summary>
        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            if (s.tick % 30 != 0) return;
            var rec = s.traffic ??= EmptyTraffic();
            var zones = TrafficZones(GetLayout(s));
            var b = BucketFor(rec, s.time);
            b.secs++;
            void Add(string id, double held, double queuedN, double jobsN, double went)
            {
                var z = b.zones[id];
                if (z == null)
                {
                    z = new double[] { 0, 0, 0, 0 };
                    b.zones[id] = z;
                }
                z[0] += held;
                z[1] += queuedN;
                z[2] += jobsN;
                z[3] += went;
            }
            // jobs each lane holds back, and who queues for which lane
            var jobs = new Dictionary<string, int>();
            foreach (var t in s.tasks.ValuesInPlace) if (t.status == TaskStatus.pending && !string.IsNullOrEmpty(t.heldBy)) jobs[t.heldBy] = (jobs.TryGetValue(t.heldBy, out var n) ? n : 0) + 1;
            var queued = new Dictionary<string, int>();
            var cross = new Dictionary<string, double[]> { ["W"] = new double[] { 0, 0 }, ["M"] = new double[] { 0, 0 }, ["E"] = new double[] { 0, 0 } };
            var crossZones = zones.Filter(z => z.kind == TrafficZoneKind.cross);
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                if (!string.IsNullOrEmpty(f.waitingFor)) queued[f.waitingFor] = (queued.TryGetValue(f.waitingFor, out var q) ? q : 0) + 1;
                if (Math.Abs(f.z - INTERIOR.crossZ) > crossHalf) continue;
                var seg = crossZones.FindFirst(z => f.x >= z.x0 && f.x < z.x1);
                if (seg == null) continue;
                var c = cross[seg.id.Substring(6)];
                c[0] = 1;
                // held up on the cross aisle: by traffic, or at a junction box
                if (f.status == ForkliftStatus.blocked || f.junctionWait != null) c[1]++;
            }
            foreach (var z in zones)
            {
                if (z.kind == TrafficZoneKind.cross)
                {
                    var c = cross[z.id.Substring(6)];
                    Add(z.id, c[0], c[1], 0, 0);
                    continue;
                }
                string holder = s.locks[z.id];
                bool has = !string.IsNullOrEmpty(holder);
                double went = has && rec.holders[z.id] != holder ? 1 : 0;
                if (has) rec.holders[z.id] = holder;
                else rec.holders.Remove(z.id);
                Add(z.id, has ? 1 : 0, queued.TryGetValue(z.id, out var qn) ? qn : 0, jobs.TryGetValue(z.id, out var jn) ? jn : 0, went);
            }
        }

        /// <summary>Sum of a zone's readings over buckets [from, to) counted back from the newest (0 = the one filling now).</summary>
        public static TrafficSumInfo TrafficSum(GameState s, string zone, int back, int span)
        {
            var bs = s.traffic?.buckets ?? new List<TrafficBucket>();
            var sum = new TrafficSumInfo();
            for (int k = bs.Count - 1 - back; k >= Math.Max(0, bs.Count - back - span); k--)
            {
                var b = bs[k];
                sum.secs += b.secs;
                var z = b.zones[zone];
                if (z == null) continue;
                sum.held += z[0];
                sum.queued += z[1];
                sum.jobs += z[2];
                sum.went += z[3];
            }
            return sum;
        }
    }
}
