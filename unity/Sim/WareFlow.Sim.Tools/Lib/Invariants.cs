using System;
using System.Collections.Generic;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Tools
{
    /// <summary>
    /// State invariants (the original tests/invariants.ts, shared by its tests, the traffic check and the multi-day
    /// suite): lane locks, pallet locations, task ownership, chargers and finite numbers. Each returns a list of readable
    /// violations. Also the forklift footprint tests the traffic check uses.
    /// </summary>
    public static class Invariants
    {
        static string Or(string s, string fallback) => s ?? fallback;

        public static List<string> LockViolations(GameState s)
        {
            var o = new List<string>();
            foreach (var kv in s.locks)
            {
                string zone = kv.Key, holder = kv.Value;
                var f = s.forklifts[holder];
                if (f == null) o.Add($"{zone} is held by {holder}, which does not exist");
                else if (!f.locks.Contains(zone)) o.Add($"{zone} is held by {holder}, which does not know it");
            }
            var held = new Dictionary<string, string>();
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                foreach (var z in f.locks)
                {
                    if (s.locks[z] != f.id) o.Add($"{f.id} thinks it holds {z}, held by {Or(s.locks[z], "nobody")}");
                    if (held.TryGetValue(z, out var h) && h != f.id) o.Add($"{z} is held by both {h} and {f.id}");
                    held[z] = f.id;
                }
            }
            return o;
        }

        public static List<string> PalletViolations(GameState s)
        {
            var o = new List<string>();
            foreach (var p in s.pallets.ValuesInPlace)
            {
                switch (p.loc)
                {
                    case PalletInSlot loc:
                        if (s.slots[loc.slotId]?.palletId != p.id) o.Add($"{p.id} is in {loc.slotId}, which holds {Or(s.slots[loc.slotId]?.palletId, "nothing")}");
                        break;
                    case PalletOnTruck loc:
                    {
                        var t = s.trucks[loc.truckId];
                        if (t == null) o.Add($"{p.id} is on {loc.truckId}, which does not exist");
                        else
                        {
                            int n = t.cargo.Count(x => x == p.id);
                            if (n != 1) o.Add($"{p.id} is on {loc.truckId} {n} times");
                        }
                        break;
                    }
                    case PalletOnForklift loc:
                        if (s.forklifts[loc.forkliftId]?.carried != p.id) o.Add($"{p.id} is on {loc.forkliftId}, which carries {Or(s.forklifts[loc.forkliftId]?.carried, "nothing")}");
                        break;
                    case PalletWithStaff loc:
                    {
                        var m = s.staff[loc.memberId];
                        var inTrain = m?.train?.FindFirst(t => t.id == p.id);
                        if (m?.pushing != p.id && inTrain == null) o.Add($"{p.id} is pushed by {loc.memberId}, who pushes {Or(m?.pushing, "nothing")}");
                        string to = m?.pushing == p.id ? m.pushTo : inTrain?.to;
                        if (!string.IsNullOrEmpty(to) && s.slots[to]?.reservedBy != $"push:{m.id}") o.Add($"{p.id} is on its way to {to}, which is held for {Or(s.slots[to]?.reservedBy, "nobody")}");
                        break;
                    }
                    case PalletOnConveyor loc:
                        if (s.docks[loc.dockId]?.conveyor == null) o.Add($"{p.id} is on the conveyor from {loc.dockId}, which has none");
                        if (!string.IsNullOrEmpty(loc.lane) && s.slots[loc.lane]?.reservedBy != $"belt:{p.id}") o.Add($"{p.id} is heading for {loc.lane}, which is held for {Or(s.slots[loc.lane]?.reservedBy, "nobody")}");
                        if (!Js.Finite(loc.s) || loc.s < 0) o.Add($"{p.id} is {Js.S(loc.s)} m along {loc.seg}");
                        break;
                }
                if (!string.IsNullOrEmpty(p.taskId) && s.tasks[p.taskId] == null) o.Add($"{p.id} is reserved by {p.taskId}, which no longer exists");
            }
            foreach (var kv in s.slots)
            {
                var st = kv.Value;
                if (string.IsNullOrEmpty(st.palletId)) continue;
                var p = s.pallets[st.palletId];
                if (p == null || !(p.loc is PalletInSlot ps) || ps.slotId != kv.Key) o.Add($"{kv.Key} holds {st.palletId}, which is elsewhere");
            }
            foreach (var t in s.trucks.ValuesInPlace)
            {
                foreach (var pid in t.cargo)
                {
                    var p = s.pallets[pid];
                    if (p == null || !(p.loc is PalletOnTruck pt) || pt.truckId != t.id) o.Add($"{t.id} carries {pid}, which is elsewhere");
                }
            }
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                if (string.IsNullOrEmpty(f.carried)) continue;
                var p = s.pallets[f.carried];
                if (p == null || !(p.loc is PalletOnForklift pf) || pf.forkliftId != f.id) o.Add($"{f.id} carries {f.carried}, which is elsewhere");
            }
            return o;
        }

        public static List<string> TaskViolations(GameState s)
        {
            var o = new List<string>();
            foreach (var t in s.tasks.ValuesInPlace)
            {
                if (t.status != TaskStatus.active) continue;
                var f = !string.IsNullOrEmpty(t.forkliftId) ? s.forklifts[t.forkliftId] : null;
                if (f == null || f.taskId != t.id) o.Add($"active {t.type} {t.id} belongs to {Or(NullIfEmpty(t.forkliftId), "nobody")}, which works on {Or(NullIfEmpty(f?.taskId), "nothing")}");
            }
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                if (string.IsNullOrEmpty(f.taskId)) continue;
                var t = s.tasks[f.taskId];
                if (t == null || t.forkliftId != f.id || t.status != TaskStatus.active) o.Add($"{f.id} works on {f.taskId}, which is {(t != null ? $"{t.status} for {t.forkliftId}" : "gone")}");
            }
            foreach (var kv in s.slots)
            {
                string id = kv.Key;
                var st = kv.Value;
                string rb = st.reservedBy;
                // a sort lane held for a cage on the conveyor, by that cage
                if (rb != null && rb.StartsWith("belt:", StringComparison.Ordinal))
                {
                    var p = s.pallets[rb.Substring(5)];
                    if (!(p?.loc is PalletOnConveyor pc) || pc.lane != id) o.Add($"{id} is held for {rb}, which is not heading for it");
                    continue;
                }
                if (rb != null && rb.StartsWith("push:", StringComparison.Ordinal))
                {
                    var m = s.staff[rb.Substring(5)];
                    if (m == null || (m.pushTo != id && !(m.train?.Any(t => t.to == id) ?? false))) o.Add($"{id} is held for {rb}, who is not pushing a cage to it");
                }
                else if (!string.IsNullOrEmpty(rb) && s.tasks[rb] == null) o.Add($"{id} is reserved by {rb}, which no longer exists");
            }
            foreach (var c in s.chargers.ValuesInPlace)
            {
                if (!string.IsNullOrEmpty(c.forkliftId) && s.forklifts[c.forkliftId]?.chargerId != c.id) o.Add($"charger {c.id} is held for {c.forkliftId}, which is not using it");
            }
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                if (!string.IsNullOrEmpty(f.chargerId) && s.chargers[f.chargerId]?.forkliftId != f.id) o.Add($"{f.id} thinks it has charger {f.chargerId}");
            }
            return o;
        }

        static string NullIfEmpty(string x) => string.IsNullOrEmpty(x) ? null : x;

        public static List<string> NumberViolations(GameState s)
        {
            var o = new List<string>();
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                void Check(string k, double v)
                {
                    if (!Js.Finite(v)) o.Add($"{f.id}.{k} is {Js.S(v)}");
                }
                Check("x", f.x);
                Check("z", f.z);
                Check("heading", f.heading);
                Check("speed", f.speed);
                Check("fork", f.fork);
                Check("battery", f.battery);
                Check("stepProgress", f.stepProgress);
                if (f.stepIndex < 0 || (f.steps.Count > 0 && f.stepIndex > f.steps.Count)) o.Add($"{f.id} is at step {f.stepIndex} of {f.steps.Count}");
            }
            return o;
        }

        public static List<string> Check(GameState s)
        {
            var o = LockViolations(s);
            o.AddRange(PalletViolations(s));
            o.AddRange(TaskViolations(s));
            o.AddRange(NumberViolations(s));
            return o;
        }

        /// <summary>Corners of a forklift's body (forks and any load in front, counterweight behind), slightly inset.</summary>
        static Vec2[] Corners(Forklift f)
        {
            double front = (!string.IsNullOrEmpty(f.carried) ? FORKLIFT.bodyFront : FORKLIFT.bodyFront - 0.5) - 0.15;
            double rear = FORKLIFT.bodyRear - 0.15;
            const double half = 0.5;
            double c = JsMath.Cos(f.heading);
            double sn = JsMath.Sin(f.heading);
            var pts = new[] { (front, half), (front, -half), (-rear, -half), (-rear, half) };
            var o = new Vec2[4];
            for (int i = 0; i < 4; i++)
            {
                var (a, b) = pts[i];
                o[i] = new Vec2(f.x + c * a - sn * b, f.z + sn * a + c * b);
            }
            return o;
        }

        /// <summary>How far two forklifts' bodies are inside one another (m), 0 when they do not touch.</summary>
        public static double FootprintDepth(Forklift a, Forklift b)
        {
            if (Math.Abs(a.x - b.x) > 5 || Math.Abs(a.z - b.z) > 5) return 0;
            var pa = Corners(a);
            var pb = Corners(b);
            double depth = double.PositiveInfinity;
            foreach (var f in new[] { a, b })
            {
                foreach (var (ux, uz) in new[] { (JsMath.Cos(f.heading), JsMath.Sin(f.heading)), (-JsMath.Sin(f.heading), JsMath.Cos(f.heading)) })
                {
                    double amax = double.NegativeInfinity, amin = double.PositiveInfinity, bmax = double.NegativeInfinity, bmin = double.PositiveInfinity;
                    foreach (var p in pa)
                    {
                        double d0 = p.x * ux + p.z * uz;
                        amax = Math.Max(amax, d0);
                        amin = Math.Min(amin, d0);
                    }
                    foreach (var p in pb)
                    {
                        double d0 = p.x * ux + p.z * uz;
                        bmax = Math.Max(bmax, d0);
                        bmin = Math.Min(bmin, d0);
                    }
                    double d = Math.Min(amax - bmin, bmax - amin);
                    if (d <= 0) return 0;
                    depth = Math.Min(depth, d);
                }
            }
            return depth;
        }

        /// <summary>Do two forklifts' bodies overlap (separating axis test on their footprints)?</summary>
        public static bool FootprintsOverlap(Forklift a, Forklift b)
        {
            if (Math.Abs(a.x - b.x) > 5 || Math.Abs(a.z - b.z) > 5) return false;
            var pa = Corners(a);
            var pb = Corners(b);
            foreach (var poly in new[] { pa, pb })
            {
                for (int i = 0; i < 4; i++)
                {
                    var p = poly[i];
                    var q = poly[(i + 1) % 4];
                    double nx = -(q.z - p.z);
                    double nz = q.x - p.x;
                    double amin = double.PositiveInfinity, amax = double.NegativeInfinity, bmin = double.PositiveInfinity, bmax = double.NegativeInfinity;
                    foreach (var v in pa)
                    {
                        double d = v.x * nx + v.z * nz;
                        amin = Math.Min(amin, d);
                        amax = Math.Max(amax, d);
                    }
                    foreach (var v in pb)
                    {
                        double d = v.x * nx + v.z * nz;
                        bmin = Math.Min(bmin, d);
                        bmax = Math.Max(bmax, d);
                    }
                    if (amax <= bmin || bmax <= amin) return false;
                }
            }
            return true;
        }
    }
}
