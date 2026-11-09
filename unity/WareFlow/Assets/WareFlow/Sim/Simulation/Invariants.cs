using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;

namespace WareFlow.Sim
{
    /// <summary>
    /// The bookkeeping checks (the original tests/invariants.ts, shared there by the unit tests, scripts/traffic.ts and
    /// scripts/peaks.ts): lane locks, pallet locations, task ownership, chargers and finite numbers. Each returns a list of
    /// readable violations, word for word the original's (unity/Sim's Ported/InvariantsTests compares them with the
    /// TypeScript helpers on whole games and on states broken one way at a time): null prints as "null" where the original's
    /// template literal can meet one, and whole numbers as JavaScript writes them, in any culture. Then the forklifts'
    /// footprints: how deep two are inside each other, and whether they overlap at all. The one copy: the tests, the
    /// headless tools (peaks, soak --gate, traffic) and the game's debug panel (UiModel/InvariantWatch) all call these.
    /// Every check only reads the state (map getters, never setters), so running one changes nothing in the game.
    /// </summary>
    public static class Invariants
    {
        /// <summary>A string as a template literal prints it: null as "null".</summary>
        static string T(string x) => x ?? "null";

        static bool Truthy(string x) => !string.IsNullOrEmpty(x);

        /// <summary><c>list.filter((x) => x === id).length</c>.</summary>
        static int Times(List<string> list, string id)
        {
            int n = 0;
            foreach (var x in list)
                if (x == id) n++;
            return n;
        }

        public static List<string> LockViolations(GameState s)
        {
            var o = new List<string>();
            foreach (var kv in s.locks)
            {
                string zone = kv.Key;
                string holder = kv.Value;
                var f = s.forklifts[holder];
                if (f == null) o.Add($"{zone} is held by {T(holder)}, which does not exist");
                else if (!f.locks.Contains(zone)) o.Add($"{zone} is held by {T(holder)}, which does not know it");
            }
            var held = new Dictionary<string, string>();
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                foreach (var z in f.locks)
                {
                    if (s.locks[z] != f.id) o.Add($"{f.id} thinks it holds {z}, held by {s.locks[z] ?? "nobody"}");
                    if (held.TryGetValue(z, out var other) && other != f.id) o.Add($"{z} is held by both {other} and {f.id}");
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
                var loc = p.loc;
                if (loc is PalletInSlot inSlot)
                {
                    if (s.slots[inSlot.slotId]?.palletId != p.id) o.Add($"{p.id} is in {inSlot.slotId}, which holds {s.slots[inSlot.slotId]?.palletId ?? "nothing"}");
                }
                else if (loc is PalletOnTruck onTruck)
                {
                    var t = s.trucks[onTruck.truckId];
                    if (t == null) o.Add($"{p.id} is on {onTruck.truckId}, which does not exist");
                    else
                    {
                        int n = Times(t.cargo, p.id);
                        if (n != 1) o.Add($"{p.id} is on {onTruck.truckId} {Js.S(n)} times");
                    }
                }
                else if (loc is PalletOnForklift onForklift)
                {
                    if (s.forklifts[onForklift.forkliftId]?.carried != p.id) o.Add($"{p.id} is on {onForklift.forkliftId}, which carries {s.forklifts[onForklift.forkliftId]?.carried ?? "nothing"}");
                }
                else if (loc is PalletWithStaff withStaff)
                {
                    var m = s.staff[withStaff.memberId];
                    var inTrain = m?.train?.Find(c => c.id == p.id);
                    if (m?.pushing != p.id && inTrain == null) o.Add($"{p.id} is pushed by {withStaff.memberId}, who pushes {m?.pushing ?? "nothing"}");
                    string to = m?.pushing == p.id ? m.pushTo : inTrain?.to;
                    if (Truthy(to) && s.slots[to]?.reservedBy != $"push:{m.id}") o.Add($"{p.id} is on its way to {to}, which is held for {s.slots[to]?.reservedBy ?? "nobody"}");
                }
                else if (loc is PalletOnConveyor onBelt)
                {
                    if (s.docks[onBelt.dockId]?.conveyor == null) o.Add($"{p.id} is on the conveyor from {onBelt.dockId}, which has none");
                    if (Truthy(onBelt.lane) && s.slots[onBelt.lane]?.reservedBy != $"belt:{p.id}") o.Add($"{p.id} is heading for {onBelt.lane}, which is held for {s.slots[onBelt.lane]?.reservedBy ?? "nobody"}");
                    if (!Js.Finite(onBelt.s) || onBelt.s < 0) o.Add($"{p.id} is {Js.S(onBelt.s)} m along {T(onBelt.seg)}");
                }
                if (Truthy(p.taskId) && s.tasks[p.taskId] == null) o.Add($"{p.id} is reserved by {p.taskId}, which no longer exists");
            }
            foreach (var kv in s.slots)
            {
                string id = kv.Key;
                var st = kv.Value;
                if (!Truthy(st.palletId)) continue;
                var p = s.pallets[st.palletId];
                if (p == null || !(p.loc is PalletInSlot ps) || ps.slotId != id) o.Add($"{id} holds {st.palletId}, which is elsewhere");
            }
            foreach (var t in s.trucks.ValuesInPlace)
            {
                foreach (var pid in t.cargo)
                {
                    var p = s.pallets[pid];
                    if (p == null || !(p.loc is PalletOnTruck pt) || pt.truckId != t.id) o.Add($"{t.id} carries {T(pid)}, which is elsewhere");
                }
            }
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                if (!Truthy(f.carried)) continue;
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
                var f = Truthy(t.forkliftId) ? s.forklifts[t.forkliftId] : null;
                if (f == null || f.taskId != t.id) o.Add($"active {t.type} {t.id} belongs to {t.forkliftId ?? "nobody"}, which works on {f?.taskId ?? "nothing"}");
            }
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                if (!Truthy(f.taskId)) continue;
                var t = s.tasks[f.taskId];
                if (t == null || t.forkliftId != f.id || t.status != TaskStatus.active) o.Add($"{f.id} works on {f.taskId}, which is {(t != null ? $"{t.status} for {T(t.forkliftId)}" : "gone")}");
            }
            foreach (var kv in s.slots)
            {
                string id = kv.Key;
                string rb = kv.Value.reservedBy;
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
                    if (m == null || (m.pushTo != id && !(m.train?.Exists(c => c.to == id) ?? false))) o.Add($"{id} is held for {rb}, who is not pushing a cage to it");
                }
                else if (Truthy(rb) && s.tasks[rb] == null) o.Add($"{id} is reserved by {rb}, which no longer exists");
            }
            foreach (var c in s.chargers.ValuesInPlace)
            {
                if (Truthy(c.forkliftId) && s.forklifts[c.forkliftId]?.chargerId != c.id) o.Add($"charger {c.id} is held for {c.forkliftId}, which is not using it");
            }
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                if (Truthy(f.chargerId) && s.chargers[f.chargerId]?.forkliftId != f.id) o.Add($"{f.id} thinks it has charger {f.chargerId}");
            }
            return o;
        }

        public static List<string> NumberViolations(GameState s)
        {
            var o = new List<string>();
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                CheckFinite(o, f, "x", f.x);
                CheckFinite(o, f, "z", f.z);
                CheckFinite(o, f, "heading", f.heading);
                CheckFinite(o, f, "speed", f.speed);
                CheckFinite(o, f, "fork", f.fork);
                CheckFinite(o, f, "battery", f.battery);
                CheckFinite(o, f, "stepProgress", f.stepProgress);
                if (f.stepIndex < 0 || (f.steps.Count != 0 && f.stepIndex > f.steps.Count)) o.Add($"{f.id} is at step {Js.S(f.stepIndex)} of {Js.S(f.steps.Count)}");
            }
            return o;
        }

        static void CheckFinite(List<string> o, Forklift f, string k, double v)
        {
            if (!Js.Finite(v)) o.Add($"{f.id}.{k} is {Js.S(v)}");
        }

        /// <summary>Every check's violations, locks first, then pallets, tasks and numbers.</summary>
        public static List<string> CheckInvariants(GameState s)
        {
            var o = LockViolations(s);
            o.AddRange(PalletViolations(s));
            o.AddRange(TaskViolations(s));
            o.AddRange(NumberViolations(s));
            return o;
        }

        /// <summary>
        /// How far two forklifts' bodies are inside one another (m): the least overlap along the separating axes of their
        /// footprints, 0 when they do not touch. A few centimetres is a corner grazing a corner; half a metre is one visibly
        /// inside the other. The projections' extremes are taken as Math.max(...xs) / Math.min(...xs) take them (Js.Max,
        /// Js.Min: the first NaN sticks), without the arrays.
        /// </summary>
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
                    double aMax = double.NegativeInfinity, aMin = double.PositiveInfinity, bMax = double.NegativeInfinity, bMin = double.PositiveInfinity;
                    for (int i = 0; i < 4; i++)
                    {
                        double da = pa[i].x * ux + pa[i].z * uz;
                        double db = pb[i].x * ux + pb[i].z * uz;
                        if (da > aMax || double.IsNaN(da)) aMax = da;
                        if (da < aMin || double.IsNaN(da)) aMin = da;
                        if (db > bMax || double.IsNaN(db)) bMax = db;
                        if (db < bMin || double.IsNaN(db)) bMin = db;
                    }
                    double d = Math.Min(aMax - bMin, bMax - aMin);
                    if (d <= 0) return 0;
                    depth = Math.Min(depth, d);
                }
            }
            return depth;
        }

        /// <summary>Corners of a forklift's body (forks and any load in front, counterweight behind), slightly inset.</summary>
        static Vec2[] Corners(Forklift f)
        {
            double front = (Truthy(f.carried) ? FORKLIFT.bodyFront : FORKLIFT.bodyFront - 0.5) - 0.15;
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
                    double amin = double.PositiveInfinity;
                    double amax = double.NegativeInfinity;
                    double bmin = double.PositiveInfinity;
                    double bmax = double.NegativeInfinity;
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
