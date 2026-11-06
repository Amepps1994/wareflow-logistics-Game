using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Systems
{
    public sealed class JunctionBox
    {
        public string id;
        public double x0;
        public double x1;
    }

    /// <summary>One junction box on a stretch of route: the cells it needs and where the centre enters and leaves it.</summary>
    public sealed class Passage
    {
        public JunctionBox box;
        public int cells;
        /// <summary>+1/-1: straight along one lane eastwards/westwards; 0: a turn (both cells).</summary>
        public int dir;
        /// <summary>Arc length where the forklift's centre enters / leaves the box (Infinity: the route ends inside it).</summary>
        public double dIn;
        public double dOut;
    }

    public sealed class GateResult
    {
        public double stop;
        public string by;
    }

    /// <summary>
    /// Junction boxes (the original `systems/junctions.ts`): right of way where the side lanes meet the cross aisle.
    /// Every junction (lanes whose mouths touch share one) is a box with two cells, one per lane of the cross aisle:
    /// north (westbound, the rack side) and south (eastbound, the dock side). A forklift is given the cells its route
    /// uses before its body reaches the box, and lets go of the box once its body is out again. Forklifts driving
    /// straight along the same lane in the same direction share a cell; any other two moves that use a cell take turns,
    /// first come first served. A forklift that cannot have the box, or would have to stop inside it, stops short of it.
    /// </summary>
    public static class Junctions
    {
        public const int CELL_NORTH = 1;
        public const int CELL_SOUTH = 2;
        public const int CELL_BOTH = 3;

        /// <summary>How far a box reaches either side of the cross aisle's centre line: both lanes, and a body's half-width.</summary>
        public const double BOX_DEPTH = FORKLIFT.laneOffset + 0.6;
        /// <summary>Half the width of a forklift's body, for overlap tests.</summary>
        const double HALF_WIDTH = 0.55;
        /// <summary>Deceleration used to stop short of a box (m/s²), as for the end of a route.</summary>
        const double BRAKE = 2.4;
        /// <summary>How much route ahead a driving forklift checks for boxes (forkliftSystem passes this much).</summary>
        public const double GATE_SIGHT = 22;

        sealed class Note
        {
            public string text;
        }

        static readonly ConditionalWeakTable<Forklift, Note> gateNotes = new ConditionalWeakTable<Forklift, Note>();

        static void SetNote(Forklift f, string text) => gateNotes.GetOrCreateValue(f).text = text;

        /// <summary>For the traffic check: why the forklift last stopped short of a box.</summary>
        public static string GateNote(Forklift f) => gateNotes.TryGetValue(f, out var n) ? n.text : null;

        static readonly ConditionalWeakTable<SiteLayout, List<JunctionBox>> boxCache = new ConditionalWeakTable<SiteLayout, List<JunctionBox>>();

        /// <summary>The junction boxes of a layout, west to east (lane mouths closer than a body's width share one).</summary>
        public static List<JunctionBox> JunctionBoxes(SiteLayout L)
        {
            if (boxCache.TryGetValue(L, out var cached)) return cached;
            var o = new List<JunctionBox>();
            foreach (var m in NavGraph.Mouths(L))
            {
                double x0 = m.x - FORKLIFT.mouthHalf;
                double x1 = m.x + FORKLIFT.mouthHalf;
                var last = o.Last();
                if (last != null && x0 <= last.x1 + 0.3)
                {
                    last.x1 = Math.Max(last.x1, x1);
                    continue;
                }
                o.Add(new JunctionBox { id = $"J{Js.Fixed(m.x, 1)}", x0 = x0, x1 = x1 });
            }
            // (a layout is shared by every game of its size: two games building it at once must not trip over each other)
            boxCache.AddOrUpdate(L, o);
            return o;
        }

        static JunctionBox BoxById(SiteLayout L, string id) => JunctionBoxes(L).FindFirst(b => b.id == id);

        static bool Inside(JunctionBox b, double x, double z) => x >= b.x0 && x <= b.x1 && Math.Abs(z - INTERIOR.crossZ) <= BOX_DEPTH;

        /// <summary>How far a forklift's body reaches ahead of its position (forks, and any load) and behind it (counterweight).</summary>
        public static (double front, double rear) BodyReach(Forklift f) => BodyReach(f.carried != null);

        static (double front, double rear) BodyReach(bool carried) => (carried ? FORKLIFT.bodyFront : FORKLIFT.bodyFront - 0.5, FORKLIFT.bodyRear);

        static readonly double[,] CORNER_SIGNS = { { 1, 1 }, { 1, -1 }, { -1, -1 }, { -1, 1 } };

        /// <summary>Does any part of the forklift's body overlap the box (oriented body against the box, separating axes)?</summary>
        public static bool BodyInBox(Forklift f, JunctionBox b) => BodyInBox(f.x, f.z, f.heading, f.carried != null, b);

        static bool BodyInBox(double fx, double fz, double heading, bool carried, JunctionBox b)
        {
            var (front, rear) = BodyReach(carried);
            double c = JsMath.Cos(heading);
            double sn = JsMath.Sin(heading);
            Span<double> cx = stackalloc double[4];
            Span<double> cz = stackalloc double[4];
            double[] aa = { front, front, -rear, -rear };
            double[] ww = { HALF_WIDTH, -HALF_WIDTH, -HALF_WIDTH, HALF_WIDTH };
            for (int i = 0; i < 4; i++)
            {
                cx[i] = fx + c * aa[i] - sn * ww[i];
                cz[i] = fz + sn * aa[i] + c * ww[i];
            }
            double z0 = INTERIOR.crossZ - BOX_DEPTH;
            double z1 = INTERIOR.crossZ + BOX_DEPTH;
            if (MaxOf(cx) <= b.x0 || MinOf(cx) >= b.x1) return false;
            if (MaxOf(cz) <= z0 || MinOf(cz) >= z1) return false;
            // the body's own axes: along it (rear to front) and across it
            double[] rx = { b.x0, b.x1, b.x1, b.x0 };
            double[] rz = { z0, z0, z1, z1 };
            Span<double> along = stackalloc double[4];
            Span<double> across = stackalloc double[4];
            for (int i = 0; i < 4; i++)
            {
                along[i] = (rx[i] - fx) * c + (rz[i] - fz) * sn;
                across[i] = -(rx[i] - fx) * sn + (rz[i] - fz) * c;
            }
            if (MaxOf(along) <= -rear || MinOf(along) >= front) return false;
            if (MaxOf(across) <= -HALF_WIDTH || MinOf(across) >= HALF_WIDTH) return false;
            return true;
        }

        static double MaxOf(ReadOnlySpan<double> xs)
        {
            double m = double.NegativeInfinity;
            foreach (var v in xs) if (v > m || double.IsNaN(v)) m = v;
            return m;
        }

        static double MinOf(ReadOnlySpan<double> xs)
        {
            double m = double.PositiveInfinity;
            foreach (var v in xs) if (v < m || double.IsNaN(v)) m = v;
            return m;
        }

        /// <summary>The cells a standing forklift's body takes up: its lane, or both when it is not lined up with the aisle.</summary>
        static int CellsTaken(Forklift f)
        {
            if (Math.Abs(JsMath.Cos(f.heading)) < 0.9) return CELL_BOTH;
            double dz = f.z - INTERIOR.crossZ;
            return dz < -0.3 ? CELL_NORTH : dz > 0.3 ? CELL_SOUTH : CELL_BOTH;
        }

        /// <summary>Point at arc length `d` along a polyline.</summary>
        public static Vec2 PointAlong(List<Vec2> path, double d)
        {
            double acc = 0;
            for (int k = 1; k < path.Count; k++)
            {
                var a = path[k - 1];
                var b = path[k];
                double len = MathUtil.Hypot(b.x - a.x, b.z - a.z);
                if (acc + len >= d)
                {
                    double t = len > 1e-9 ? (d - acc) / len : 0;
                    return new Vec2(a.x + (b.x - a.x) * t, a.z + (b.z - a.z) * t);
                }
                acc += len;
            }
            return path[path.Count - 1];
        }

        sealed class Run
        {
            public JunctionBox box;
            public double dIn;
            public double zMin;
            public double zMax;
            public int cells;
            public bool east;
            public bool west;
            public bool across;
        }

        /// <summary>The junction boxes a route passes through within `maxLen`, in order.</summary>
        public static List<Passage> Passages(SiteLayout L, List<Vec2> path, double maxLen)
        {
            var boxes = JunctionBoxes(L);
            var o = new List<Passage>();
            if (boxes.Count == 0 || path.Count < 2) return o;
            Run run = null;
            void Close(double dOut)
            {
                var r = run;
                // straight along one lane: no sideways movement inside the box, however short the stretch
                bool straight = !double.IsPositiveInfinity(dOut) && r.zMax - r.zMin < 0.4 && !r.across && r.east != r.west && (r.cells == CELL_NORTH || r.cells == CELL_SOUTH);
                o.Add(new Passage { box = r.box, cells = straight ? r.cells : CELL_BOTH, dir = straight ? (r.east ? 1 : -1) : 0, dIn = r.dIn, dOut = dOut });
                run = null;
            }
            // a point of the route at arc length `d`, on a segment heading `ux` along the aisle
            void Visit(double px, double pz, double d, double ux)
            {
                var b = run != null && Inside(run.box, px, pz) ? run.box : boxes.FindFirst(x => Inside(x, px, pz));
                if (run != null && b != run.box) Close(d);
                if (b == null) return;
                if (run == null) run = new Run { box = b, dIn = d, zMin = pz, zMax = pz };
                run.zMin = Math.Min(run.zMin, pz);
                run.zMax = Math.Max(run.zMax, pz);
                if (Math.Abs(ux) < 0.95) run.across = true;
                else if (ux > 0) run.east = true;
                else run.west = true;
                double dz = pz - INTERIOR.crossZ;
                run.cells |= dz < -0.3 ? CELL_NORTH : dz > 0.3 ? CELL_SOUTH : CELL_BOTH;
            }
            double dd = 0;
            for (int k = 1; k < path.Count && dd <= maxLen; k++)
            {
                var a = path[k - 1];
                var b = path[k];
                double len = MathUtil.Hypot(b.x - a.x, b.z - a.z);
                if (len < 1e-6) continue;
                double ux = (b.x - a.x) / len;
                if (dd == 0) Visit(a.x, a.z, 0, ux);
                int n = Math.Max(1, (int)Math.Ceiling(len / 0.2));
                for (int j = 1; j <= n; j++) Visit(a.x + ((b.x - a.x) * j) / n, a.z + ((b.z - a.z) * j) / n, dd + (len * j) / n, ux);
                dd += len;
            }
            if (run != null) Close(dd > maxLen ? dd : double.PositiveInfinity);
            return o;
        }

        /// <summary>Do two moves through a box get in each other's way? Only straight moves along the same lane, the same way, share.</summary>
        static bool Conflicts(int aCells, int aDir, int bCells, int bDir)
        {
            if ((aCells & bCells) == 0) return false;
            return !(aDir != 0 && aDir == bDir && aCells == bCells);
        }

        /// <summary>
        /// Does `f`'s body, driving `path` from arc length `from` to `to`, come close to the body of `o` where it stands?
        /// (The centre line swept, against o's body axis, with both half-widths and a margin.)
        /// </summary>
        static bool SweepHits(List<Vec2> path, double from, double to, Forklift o)
        {
            var (front, rear) = BodyReach(o);
            double c = JsMath.Cos(o.heading);
            double sn = JsMath.Sin(o.heading);
            double ax = o.x - c * rear;
            double az = o.z - sn * rear;
            double len = front + rear;
            double clear = HALF_WIDTH * 2 + 0.15;
            for (double d = Math.Max(0, from); d <= to; d += 0.25)
            {
                var p = PointAlong(path, d);
                double t = Math.Max(0, Math.Min(len, (p.x - ax) * c + (p.z - az) * sn));
                if (MathUtil.Hypot(p.x - ax - c * t, p.z - az - sn * t) < clear) return true;
            }
            return false;
        }

        /// <summary>Stopped and not about to move off: held up, at work, or idle.</summary>
        static bool Standing(Forklift o) => o.speed < 0.05 && (o.blockedFor > 0.5 || !(o.steps.At(o.stepIndex) is StepDrive));

        public enum AlreadyIn { none, centre, body }

        /// <summary>
        /// Who stands in the way of `f` taking these boxes now: a forklift with a conflicting right of way, one standing in
        /// the box, or one that asked first. A forklift standing still in a box only keeps out those whose way through
        /// would touch it: the others may go round it.
        /// </summary>
        public static string BoxBlocker(GameState s, Forklift f, List<Passage> want, List<Vec2> path, AlreadyIn alreadyIn = AlreadyIn.none)
        {
            var (front, rear) = BodyReach(f);
            foreach (var p in want)
            {
                double mine = f.junctionWait?.box == p.box.id ? f.junctionWait.since : s.time;
                double sweepTo = double.IsPositiveInfinity(p.dOut) ? p.dIn + front + rear + 2 : p.dOut + rear + front;
                bool InWay(Forklift o) => !Standing(o) || SweepHits(path, p.dIn - front - rear, sweepTo, o);
                foreach (var o in s.forklifts.ValuesInPlace)
                {
                    if (o == f) continue;
                    var h = o.junctions?.FindFirst(x => x.box == p.box.id);
                    if (alreadyIn != AlreadyIn.none)
                    {
                        if (h == null || !Conflicts(h.cells, h.dir, p.cells, p.dir)) continue;
                        // in the box already: it gives way to one driving through across its way
                        if (!Standing(o) && SweepHits(path, 0, sweepTo, o)) return o.id;
                        // only its nose in the box: the holder keeps it
                        if (alreadyIn == AlreadyIn.body) return o.id;
                        continue;
                    }
                    if (h != null)
                    {
                        if (Conflicts(h.cells, h.dir, p.cells, p.dir) && InWay(o)) return o.id;
                        continue;
                    }
                    // in the box without the right of way (it stopped there before it had to ask, broke down, or drove through a jam)
                    if (Inside(p.box, o.x, o.z) && (CellsTaken(o) & p.cells) != 0 && InWay(o)) return o.id;
                    var w = o.junctionWait;
                    if (w != null && w.box == p.box.id && Conflicts(w.cells, w.dir, p.cells, p.dir) && (w.since < mine || (w.since == mine && string.CompareOrdinal(o.id, f.id) < 0))) return o.id;
                }
            }
            return null;
        }

        static JunctionHold Holds(Forklift f, Passage p) => f.junctions?.FindFirst(h => h.box == p.box.id);

        /// <summary>Already has the right of way this move needs: the same straight pass, or these cells for any move.</summary>
        static bool Covered(Forklift f, Passage p)
        {
            var h = Holds(f, p);
            if (h == null) return false;
            if (h.dir == 0 && (h.cells & p.cells) == p.cells) return true;
            return h.cells == p.cells && h.dir == p.dir;
        }

        /// <summary>Give `f` the right of way through these boxes.</summary>
        public static void TakeBoxes(GameState s, Forklift f, List<Passage> ps)
        {
            f.junctions ??= new List<JunctionHold>();
            foreach (var p in ps)
            {
                var h = Holds(f, p);
                if (h != null)
                {
                    h.cells |= p.cells;
                    h.dir = h.cells == p.cells && h.dir == p.dir ? h.dir : 0;
                }
                else f.junctions.Add(new JunctionHold { box = p.box.id, cells = p.cells, dir = p.dir, entered = false, at = s.time });
            }
            f.junctionWait = null;
        }

        /// <summary>Is `q` within a body's width of `path` between arc lengths `from` and `to`?</summary>
        static bool NearPath(List<Vec2> path, double from, double to, double qx, double qz)
        {
            double acc = 0;
            for (int k = 1; k < path.Count && acc <= to; k++)
            {
                var a = path[k - 1];
                var b = path[k];
                double len = MathUtil.Hypot(b.x - a.x, b.z - a.z);
                if (len > 1e-6)
                {
                    double ux = (b.x - a.x) / len;
                    double uz = (b.z - a.z) / len;
                    double t = Math.Max(0, Math.Min(len, (qx - a.x) * ux + (qz - a.z) * uz));
                    double along = acc + t;
                    if (along >= from && along <= to && MathUtil.Hypot(qx - a.x - ux * t, qz - a.z - uz * t) < 1.2) return true;
                }
                acc += len;
            }
            return false;
        }

        /// <summary>
        /// A forklift in the way along `path` between arc lengths `from` and `to`: one stopped or slowing there, or one
        /// whose drive ends there (it is about to stop), within a body's width of the route.
        /// </summary>
        static Forklift StandingOn(GameState s, Forklift f, List<Vec2> path, double from, double to)
        {
            foreach (var o in s.forklifts.ValuesInPlace)
            {
                if (o == f) continue;
                if (Math.Abs(o.x - f.x) > to + 6 || Math.Abs(o.z - f.z) > to + 6) continue;
                if (o.speed <= 1.2 && NearPath(path, from, to, o.x, o.z)) return o;
                // ahead on the route and about to pull up in the zone
                if (o.steps.At(o.stepIndex) is StepDrive st && !(o.steps.At(o.stepIndex + 1) is StepDrive) && NearPath(path, 0.3, to, o.x, o.z))
                {
                    var e = st.path[st.path.Count - 1];
                    if (NearPath(path, from, to, e.x, e.z)) return o;
                }
            }
            return null;
        }

        static string HoldText(Forklift b)
        {
            if (b?.junctions == null) return "";
            return string.Join("+", b.junctions.Map(h => $"{h.box}:{h.cells}/{h.dir}"));
        }

        /// <summary>
        /// Right of way through the junction boxes ahead of a driving forklift. `ahead` is its route from where it stands.
        /// Boxes it will reach soon are asked for (several at once where it could not stop between them); when one cannot
        /// be had, the result says how far it may still drive (to stop short of the box) and who it waits for. Null: carry on.
        /// </summary>
        public static GateResult JunctionGate(GameState s, SiteLayout L, Forklift f, List<Vec2> ahead, bool force = false)
        {
            var (front, rear) = BodyReach(f);
            double reach = (f.speed * f.speed) / (2 * BRAKE) + front + 1.0;
            var ps = Passages(L, ahead, reach + front + rear + 14);
            if (force)
            {
                // breaking a jam: it drives on regardless, but others still see it has the boxes
                var near = ps.Filter(p => p.dIn - front <= reach && !Covered(f, p));
                if (near.Count > 0) TakeBoxes(s, f, near);
                return null;
            }
            // Already in a box (its plans changed there, or it turned round with its nose in one): it carries on through
            // whatever it needs, unless the box is held by someone else who is not waiting on it, or someone is driving
            // through across its way.
            var here = ps.Filter(p => !Covered(f, p) && (p.dIn < 0.05 || BodyInBox(f, p.box)));
            if (here.Count > 0)
            {
                var by0 = BoxBlocker(s, f, here, ahead, Inside(here[0].box, f.x, f.z) ? AlreadyIn.centre : AlreadyIn.body);
                if (by0 != null)
                {
                    SetNote(f, $"in {here[0].box.id}, gives way to {by0}");
                    return new GateResult { stop = 0, by = by0 };
                }
                TakeBoxes(s, f, here);
            }
            // where the route really ends (it stops there), if within sight
            double routeLen = 0;
            for (int j = 1; j < ahead.Count; j++) routeLen += MathUtil.Hypot(ahead[j].x - ahead[j - 1].x, ahead[j].z - ahead[j - 1].z);
            bool ends = routeLen < GATE_SIGHT - 0.01;
            int k = 0;
            while (k < ps.Count)
            {
                var first = ps[k];
                if (first.dIn - front > reach) break;
                // boxes it could not stop between (no room for its body in the gap): asked for together
                var chain = new List<Passage> { first };
                while (k + chain.Count < ps.Count)
                {
                    var q = ps[k + chain.Count];
                    if (q.dIn - chain[chain.Count - 1].dOut >= front + rear + 0.2) break;
                    chain.Add(q);
                }
                k += chain.Count;
                var need = chain.Filter(p => !Covered(f, p));
                if (need.Count == 0) continue;
                double stop = Math.Max(0, need[0].dIn - front - 0.15);
                // room to clear the last box: nobody standing where the body will be once it is through
                // (or, where the route stops soon after, where it stops)
                var last = chain[chain.Count - 1];
                if (!double.IsPositiveInfinity(last.dOut))
                {
                    double to = last.dOut + rear + front + 0.6;
                    if (ends && routeLen < to + front) to = routeLen + front + 0.6;
                    var o = StandingOn(s, f, ahead, last.dIn, to);
                    if (o != null)
                    {
                        SetNote(f, $"no room past {last.box.id} ({o.id})");
                        return new GateResult { stop = stop, by = o.id };
                    }
                }
                var by = BoxBlocker(s, f, need, ahead);
                if (by != null)
                {
                    var b = s.forklifts[by];
                    SetNote(f, $"waits for {string.Join("+", need.Map(p => $"{p.box.id}:{p.cells}/{p.dir}"))} ({by}: {HoldText(b)} {(b?.junctionWait != null ? $"waiting {b.junctionWait.box}" : "")})");
                    // its place in line for the box, once it is about to stop for it
                    var p0 = need[0];
                    if (stop < 1.5)
                    {
                        if (f.junctionWait?.box != p0.box.id) f.junctionWait = new JunctionWait { box = p0.box.id, cells = p0.cells, dir = p0.dir, since = s.time };
                        else
                        {
                            f.junctionWait.cells = p0.cells;
                            f.junctionWait.dir = p0.dir;
                        }
                    }
                    return new GateResult { stop = stop, by = by };
                }
                TakeBoxes(s, f, need);
            }
            return null;
        }

        /// <summary>
        /// Once a tick for every forklift: let go of the boxes its body has left (or never reached: it was held up before
        /// getting there, or its plans changed), and forget a wait it no longer has.
        /// </summary>
        public static void SettleJunctions(GameState s, SiteLayout L, Forklift f)
        {
            string op = f.steps.At(f.stepIndex)?.op;
            if (f.junctionWait != null && op != "drive") f.junctionWait = null;
            if (f.junctions == null || f.junctions.Count == 0) return;
            f.junctions = f.junctions.Filter(h =>
            {
                var b = BoxById(L, h.box);
                if (b == null) return false;
                if (BodyInBox(f, b))
                {
                    h.entered = true;
                    return true;
                }
                if (h.entered) return false;
                return (op == "drive" || op == "advance" || op == "turn") && !(f.speed < 0.05 && f.blockedFor > 1.5) && s.time - h.at < 20;
            });
        }

        /// <summary>A rectangle along a heading: from `rear` behind (x, z) to `front` ahead, `half` to either side.</summary>
        struct Footprint
        {
            public double x;
            public double z;
            public double heading;
            public double front;
            public double rear;
            public double half;
        }

        static Footprint FootprintOf(Forklift f, double grow = 0)
        {
            var (front, rear) = BodyReach(f);
            return new Footprint { x = f.x, z = f.z, heading = f.heading, front = front + grow, rear = rear + grow, half = HALF_WIDTH + grow };
        }

        static Vec2[] CornersOf(Footprint r)
        {
            double c = JsMath.Cos(r.heading);
            double sn = JsMath.Sin(r.heading);
            double[] aa = { r.front, r.front, -r.rear, -r.rear };
            double[] ww = { r.half, -r.half, -r.half, r.half };
            var o = new Vec2[4];
            for (int i = 0; i < 4; i++) o[i] = new Vec2(r.x + c * aa[i] - sn * ww[i], r.z + sn * aa[i] + c * ww[i]);
            return o;
        }

        /// <summary>Do two footprints overlap (separating axes)?</summary>
        static bool FootprintsMeet(Footprint a, Footprint b)
        {
            var pa = CornersOf(a);
            var pb = CornersOf(b);
            Span<double> ia = stackalloc double[4];
            Span<double> ib = stackalloc double[4];
            foreach (var r in new[] { a, b })
            {
                double ch = JsMath.Cos(r.heading);
                double sh = JsMath.Sin(r.heading);
                for (int axis = 0; axis < 2; axis++)
                {
                    double ux = axis == 0 ? ch : -sh;
                    double uz = axis == 0 ? sh : ch;
                    for (int i = 0; i < 4; i++)
                    {
                        ia[i] = pa[i].x * ux + pa[i].z * uz;
                        ib[i] = pb[i].x * ux + pb[i].z * uz;
                    }
                    if (MaxOf(ia) <= MinOf(ib) || MaxOf(ib) <= MinOf(ia)) return false;
                }
            }
            return true;
        }

        static Passage WholeBox(JunctionBox b) => new Passage { box = b, cells = CELL_BOTH, dir = 0, dIn = 0, dOut = double.PositiveInfinity };

        /// <summary>
        /// Before a forklift turns on the spot on the cross aisle: the junction boxes its body swings into, taken if they
        /// can be had. Returns the forklift it must wait for, or null when it may turn.
        /// </summary>
        public static string PivotBlocker(GameState s, SiteLayout L, Forklift f)
        {
            var (front, rear) = BodyReach(f);
            double r = Math.Max(front, rear) + 0.2;
            double z0 = INTERIOR.crossZ - BOX_DEPTH;
            double z1 = INTERIOR.crossZ + BOX_DEPTH;
            var need = new List<Passage>();
            foreach (var b in JunctionBoxes(L))
            {
                if (!(f.x + r > b.x0 && f.x - r < b.x1 && f.z + r > z0 && f.z - r < z1)) continue;
                if (f.junctions != null && f.junctions.Any(h => h.box == b.id && h.cells == CELL_BOTH)) continue;
                need.Add(WholeBox(b));
            }
            if (need.Count == 0) return null;
            var by = BoxBlocker(s, f, need, new List<Vec2> { new Vec2(f.x, f.z), new Vec2(f.x + 0.1, f.z) });
            if (by != null) return by;
            TakeBoxes(s, f, need);
            return null;
        }

        /// <summary>How far a forklift's body reaches back from its centre against the direction (ux, uz): its rear, or its side when it stands across.</summary>
        public static double BodyBack(Forklift o, double ux, double uz)
        {
            var (front, rear) = BodyReach(o);
            double c = JsMath.Cos(o.heading);
            double sn = JsMath.Sin(o.heading);
            double back = 0;
            double[] aa = { front, front, -rear, -rear };
            double[] ww = { HALF_WIDTH, -HALF_WIDTH, HALF_WIDTH, -HALF_WIDTH };
            for (int i = 0; i < 4; i++) back = Math.Max(back, -((c * aa[i] - sn * ww[i]) * ux + (sn * aa[i] + c * ww[i]) * uz));
            return back;
        }

        /// <summary>Do two forklifts' bodies overlap where they stand?</summary>
        public static bool BodiesOverlap(Forklift a, Forklift b)
        {
            if (Math.Abs(a.x - b.x) > 5 || Math.Abs(a.z - b.z) > 5) return false;
            return FootprintsMeet(FootprintOf(a), FootprintOf(b));
        }

        static Footprint SweepOf(Forklift f, double dist)
        {
            var (front, rear) = BodyReach(f);
            return new Footprint { x = f.x, z = f.z, heading = f.heading, front = Math.Max(front, front + dist), rear = Math.Max(rear, rear - dist), half = HALF_WIDTH + 0.15 };
        }

        /// <summary>Is a forklift standing where this one's body would sweep backing `dist` out of its bay?</summary>
        public static bool BayExitBlocked(GameState s, Forklift f, double dist)
        {
            var sweep = SweepOf(f, dist);
            var here = FootprintOf(f);
            // (one already overlapping it where it stands cannot be waited out)
            return s.forklifts.Some(o => o != f && o.speed < 0.05 && FootprintsMeet(sweep, FootprintOf(o)) && !FootprintsMeet(here, FootprintOf(o)));
        }

        /// <summary>
        /// Before a straight manoeuvre that crosses the cross aisle without driving (backing out of a parking bay, or
        /// pulling into one): it looks both ways. Returns the forklift it waits for, one standing where its body will sweep
        /// or one coming along the aisle towards it, or null when clear. A junction box it would reach is taken like any other.
        /// </summary>
        public static string ManoeuvreBlocker(GameState s, SiteLayout L, Forklift f, double dist)
        {
            var sweep = SweepOf(f, dist);
            var ends = CornersOf(sweep);
            double zLo = double.PositiveInfinity, zHi = double.NegativeInfinity, xLo = double.PositiveInfinity, xHi = double.NegativeInfinity;
            foreach (var p in ends)
            {
                zLo = Math.Min(zLo, p.z);
                zHi = Math.Max(zHi, p.z);
                xLo = Math.Min(xLo, p.x);
                xHi = Math.Max(xHi, p.x);
            }
            if (zHi < INTERIOR.crossZ - BOX_DEPTH || zLo > INTERIOR.crossZ + BOX_DEPTH) return null; // not onto the aisle
            var here = FootprintOf(f);
            foreach (var o in s.forklifts.ValuesInPlace)
            {
                if (o == f || Math.Abs(o.x - f.x) > 14 || Math.Abs(o.z - f.z) > 14) continue;
                // (one already overlapping it where it stands cannot be waited out)
                if (FootprintsMeet(sweep, FootprintOf(o)) && !FootprintsMeet(here, FootprintOf(o))) return o.id;
                // coming along the cross aisle towards the sweep, close enough to arrive while it is under way
                if (o.speed > 0.1 && Math.Abs(o.z - INTERIOR.crossZ) < BOX_DEPTH)
                {
                    bool toward = o.x < xLo ? JsMath.Cos(o.heading) > 0.3 : o.x > xHi ? JsMath.Cos(o.heading) < -0.3 : true;
                    double gap = o.x < xLo ? xLo - o.x : o.x > xHi ? o.x - xHi : 0;
                    if (toward && gap < 2.5 + o.speed * 2.2) return o.id;
                }
            }
            var to = new Vec2(f.x + JsMath.Cos(f.heading) * dist, f.z + JsMath.Sin(f.heading) * dist);
            var need = new List<Passage>();
            foreach (var b in JunctionBoxes(L))
            {
                if (!BodyInBox(to.x, to.z, f.heading, f.carried != null, b)) continue;
                if (f.junctions != null && f.junctions.Any(h => h.box == b.id && h.cells == CELL_BOTH)) continue;
                need.Add(WholeBox(b));
            }
            if (need.Count == 0) return null;
            var by = BoxBlocker(s, f, need, new List<Vec2> { new Vec2(f.x, f.z), to });
            if (by != null) return by;
            TakeBoxes(s, f, need);
            return null;
        }

        /// <summary>The stretch of cross aisle between the junction boxes either side of `x`.</summary>
        public static (double x0, double x1) StretchAround(SiteLayout L, double x)
        {
            double x0 = double.NegativeInfinity;
            double x1 = double.PositiveInfinity;
            foreach (var b in JunctionBoxes(L))
            {
                if (b.x1 <= x) x0 = Math.Max(x0, b.x1);
                if (b.x0 >= x) x1 = Math.Min(x1, b.x0);
            }
            return (x0, x1);
        }

        /// <summary>Is the forklift's body in any junction box?</summary>
        public static bool InAnyBox(SiteLayout L, Forklift f) => JunctionBoxes(L).Any(b => BodyInBox(f, b));
    }
}
