using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Right of way in the yard (3.0, YARD-LOCK3). Before, a truck looked only at the vehicles standing in its path, and any
    /// truck held 9 s by one outside its own queue drove through it for 4 s. So trucks pulled out of docks and staging
    /// bays across one another, stopped nose to side, and passed through each other many times a game day (most often at
    /// the gate, where the lanes in and out meet the road); and three trucks each in the way of both others could lock the
    /// yard for good, as passing one only put a truck in the way of the next.
    ///
    /// Now, as drivers do:
    ///
    /// - **Give way.** A truck about to cross or join the way another truck is taking holds short of it when the other has
    ///   the right of way (<see cref="GiveWay"/>): a truck pulling out (from a door, a staging bay, the barrier or the start
    ///   of a reverse) gives way to one already under way; a truck already standing in the other's way goes first, to
    ///   clear it; otherwise the one that reaches the crossing first goes first. Nobody gives way to a truck that is itself
    ///   waiting on them, so giving way cannot lock the yard.
    /// - **A lock is a ring of trucks each held by the next** (who waits for whom, <see cref="Resolve"/>), not a truck
    ///   held for a while: a line at the barrier or behind a reversing truck is simply waited out.
    /// - **Back up, do not drive through.** In a lock, the truck that needs the shortest way back to let the one behind
    ///   it past reverses along its own route (only as far as the way behind it is clear), then gives way to that one
    ///   until it has gone past (<see cref="Back"/>). It backs up once for a given truck: a lock one back-up does not
    ///   undo goes on to the last resort below, so the lock's clock cannot be started over and over.
    /// - **Never drive into another truck.** The checks above look along the way the front (or, reversing, the rear) is
    ///   taking; a trailer cutting in on a turn, or a cab swinging out as it reverses onto a door, could still sweep into
    ///   a truck beside the way, and so could the pull that straightens a trailer behind its tractor at the end of a
    ///   route (TruckSystem.AdvanceChain), which went on while a truck stood. A truck now stops before any part of it
    ///   would come within <see cref="RIGHT_OF_WAY.clear"/> of another, its body taken as rectangles square at the
    ///   bumpers (<see cref="NewTouch"/>), and counts as held by that truck, so the rules above see it.
    /// - **Keep the gate's corner clear** (<see cref="GateHold"/>). The lane from the road to the entry barrier holds one
    ///   truck at the barrier and one in the turn behind it. While the one at the barrier has nowhere in the yard to go
    ///   (staging full, its door taken), a second waits on the road instead: halfway round the corner it would stand
    ///   across the way out of the trucks leaving, whose going is what frees the yard. Of two arriving from both sides,
    ///   the one further into the turn goes first. A truck leaving does not turn east across the mouth of the entry
    ///   lane while a truck there would be in its sweep; it turns west (<see cref="EastTurnBlocked"/>).
    /// - Only a lock nobody can back out of, still standing after <see cref="RIGHT_OF_WAY.lastResort"/> seconds, a truck
    ///   held a minute by one parked in its path, or one held <see cref="RIGHT_OF_WAY.chainLastResort"/> seconds by a
    ///   line that does not move, is let through as before, so a career can never lock.
    ///
    /// Everything here reads the state as saved (blockedBy, yielding, backTo, backFor), so a reloaded career plays on
    /// as it would have.
    /// </summary>
    public static class YardRightOfWay
    {
        public static class RIGHT_OF_WAY
        {
            /// <summary>Clearance kept from the way another truck is taking, beyond the two half widths (m).</summary>
            public const double margin = 0.4;
            /// <summary>The way ahead a truck claims: its stopping distance and its length and 4 m, at least and at most (m).</summary>
            public const double claimMin = 8;
            public const double claimMax = 22;
            /// <summary>How far ahead a truck looks for a crossing it might have to give way at (m).</summary>
            public const double lookAhead = 24;
            /// <summary>A truck is under way once it has gone this far along its route or this fast (m, m/s).</summary>
            public const double underWayAfter = 0.5;
            public const double underWaySpeed = 0.2;
            /// <summary>Speed used to time a truck's arrival at a crossing when it is slower (m/s).</summary>
            public const double arrivalSpeed = 1.5;
            /// <summary>Arrivals at a crossing closer than this (s) are a tie, settled by the truck ids.</summary>
            public const double arrivalTie = 0.5;
            /// <summary>Seconds every truck of a lock has stood before one backs up.</summary>
            public const double cycleAfter = 3;
            /// <summary>How often a standing lock is looked at again for a truck that can back out of it (a second).</summary>
            public const double lockLooks = 2;
            /// <summary>The furthest a truck backs up, the step its back-up distance is chosen in (m), and its speed (m/s).</summary>
            public const double backMax = 12;
            public const double backStep = 1;
            public const double backSpeed = 1.4;
            /// <summary>Clearance kept behind a truck backing up, beyond the two half widths (m).</summary>
            public const double backClearance = 0.3;
            /// <summary>The longest a truck that backed up gives way to the one it backed up for (s).</summary>
            public const double backForMax = 60;
            /// <summary>Seconds a lock nobody can back out of stands before one truck of it passes through its blocker.</summary>
            public const double lastResort = 45;
            /// <summary>Seconds a truck held by one parked in its path (no route of its own) stands before passing through it.</summary>
            public const double parkedLastResort = 60;
            /// <summary>Seconds a truck held by one waiting on others (not in its own line) stands before passing through it.</summary>
            public const double chainLastResort = 90;
            /// <summary>How far short of its turn into the gate lane a truck waits on the road (front bumper to the turn, m).</summary>
            public const double gateHoldShort = 0.5;
            /// <summary>Past its hold point by this much a truck is in the gate lane, and goes on to the barrier (m).</summary>
            public const double gateCommit = 4;
            /// <summary>Held this close to its reverse start (m) for this long (s), a truck reverses onto its door from where it is.</summary>
            public const double reverseShort = 3;
            public const double reverseShortAfter = 2;
            /// <summary>The least gap kept between two trucks' bodies (box outlines, mirrors left out) (m).</summary>
            public const double clear = 0.05;
            /// <summary>Two bodies this far into each other are one inside the other (one passed through the other, or an old save): they are left to part (m).</summary>
            public const double overlapping = 0.3;
            /// <summary>A move that brings two bodies no closer than this is sliding along, not into, the other (m).</summary>
            public const double slide = 0.001;
        }

        /// <summary>A stop ahead: where (the lead axle's distance along its path) and for whom.</summary>
        public sealed class Stop
        {
            public double d;
            public Truck truck;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Geometry
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>A polyline with a half width: a truck's body, or the way it is about to take.</summary>
        struct Strip
        {
            public List<Vec2> pts;
            public double half;
            public double x0, x1, z0, z1;

            public Strip(List<Vec2> pts, double half)
            {
                this.pts = pts;
                this.half = half;
                x0 = z0 = double.PositiveInfinity;
                x1 = z1 = double.NegativeInfinity;
                foreach (var p in pts)
                {
                    if (p.x < x0) x0 = p.x;
                    if (p.x > x1) x1 = p.x;
                    if (p.z < z0) z0 = p.z;
                    if (p.z > z1) z1 = p.z;
                }
            }
        }

        static bool Near(in Strip a, in Strip b, double pad) =>
            a.x0 - pad <= b.x1 && b.x0 - pad <= a.x1 && a.z0 - pad <= b.z1 && b.z0 - pad <= a.z1;

        /// <summary>The way a truck is about to take: its lead's path from where it is, as far as it claims (its bumper on).</summary>
        static Strip? WayAhead(Truck t)
        {
            var m = t.motion;
            if (m == null || t.backTo != null || t.pts.Count < 2) return null;
            var spec = Helpers.SpecOf(t);
            double total = m.cum[m.cum.Count - 1];
            if (m.s >= total - 1e-6) return null;
            // built once a step: kept while the truck has neither moved along nor changed speed
            var c = TruckSystem.CacheOf(t);
            if (c.wayMotion != m || c.wayS != m.s || c.waySpeed != t.speed)
            {
                c.wayMotion = m;
                c.wayS = m.s;
                c.waySpeed = t.speed;
                double claim = MathUtil.Clamp(t.speed * t.speed / (2 * TRUCK.decel) + spec.length + 4, RIGHT_OF_WAY.claimMin, RIGHT_OF_WAY.claimMax);
                double lead = m.reverse ? spec.rearOverhang : spec.frontOverhang;
                SubPathInto(m.path, m.cum, m.s, Math.Min(total, m.s + claim), c.way);
                c.wayNone = c.way.Count < 2;
                if (!c.wayNone)
                {
                    var end = MathUtil.SampleAt(m.path, m.cum, Math.Min(total, m.s + claim));
                    c.way[c.way.Count - 1] = new Vec2(end.p.x + end.t.x * lead, end.p.z + end.t.z * lead);
                }
            }
            if (c.wayNone) return null;
            return new Strip(c.way, spec.width / 2);
        }

        /// <summary>MathUtil.SubPath into a list of the caller's.</summary>
        static void SubPathInto(List<Vec2> path, List<double> cum, double from, double to, List<Vec2> o)
        {
            double total = cum.Count > 0 ? cum[cum.Count - 1] : 0;
            double a = MathUtil.Clamp(from, 0, total);
            double b = MathUtil.Clamp(to, a, total);
            o.Clear();
            o.Add(MathUtil.SampleAt(path, cum, a).p);
            for (int i = 0; i < path.Count; i++)
                if (cum[i] > a + 1e-6 && cum[i] < b - 1e-6) o.Add(path[i]);
            o.Add(MathUtil.SampleAt(path, cum, b).p);
        }

        static Strip BodyOf(Truck t) => new Strip(TruckSystem.CachedBody(t), Helpers.SpecOf(t).width / 2);

        /// <summary>
        /// The first distance along `t`'s path (its lead axle's, as ObstacleAhead counts it) at which its bumper comes within
        /// reach of `o`, up to `upTo` metres; or +Infinity. Sampled as ObstacleAhead samples: 1.2 m of bumper every 1.1 m.
        /// </summary>
        static double FirstReach(Truck t, in Strip o, double upTo)
        {
            var m = t.motion;
            var spec = Helpers.SpecOf(t);
            double lead = m.reverse ? spec.rearOverhang : spec.frontOverhang;
            double reach = spec.width / 2 + o.half + RIGHT_OF_WAY.margin;
            double total = m.cum[m.cum.Count - 1];
            for (double d = 0; d <= upTo; d += 1.1)
            {
                if (m.s + d > total + lead) break;
                var smp = MathUtil.SampleAt(m.path, m.cum, m.s + d);
                var p = new Vec2(smp.p.x + smp.t.x * lead, smp.p.z + smp.t.z * lead);
                var q = new Vec2(smp.p.x + smp.t.x * (lead - 1.2), smp.p.z + smp.t.z * (lead - 1.2));
                if (p.x < o.x0 - reach - 1.2 || p.x > o.x1 + reach + 1.2 || p.z < o.z0 - reach - 1.2 || p.z > o.z1 + reach + 1.2) continue;
                for (int i = 1; i < o.pts.Count; i++)
                    if (MathUtil.SegSegDist(q, p, o.pts[i - 1], o.pts[i]) < reach) return d;
            }
            return double.PositiveInfinity;
        }

        /// <summary>Does strip `a` come within reach of strip `b` anywhere (segment against segment, crossings included)?</summary>
        static bool Touch(in Strip a, in Strip b, double margin)
        {
            double reach = a.half + b.half + margin;
            if (!Near(a, b, reach)) return false;
            for (int i = 1; i < a.pts.Count; i++)
                for (int j = 1; j < b.pts.Count; j++)
                    if (SegDist(a.pts[i - 1], a.pts[i], b.pts[j - 1], b.pts[j]) < reach) return true;
            return false;
        }

        /// <summary>Distance between segments ab and cd: 0 where they cross (MathUtil.SegSegDist misses crossings of long segments).</summary>
        static double SegDist(Vec2 a, Vec2 b, Vec2 c, Vec2 d)
        {
            double d1 = Cross(a, b, c), d2 = Cross(a, b, d), d3 = Cross(c, d, a), d4 = Cross(c, d, b);
            if (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0))) return 0;
            return MathUtil.SegSegDist(a, b, c, d);
        }

        static double Cross(Vec2 a, Vec2 b, Vec2 p) => (b.x - a.x) * (p.z - a.z) - (b.z - a.z) * (p.x - a.x);

        /// <summary>A rectangle of a truck's body: corners in order round it.</summary>
        struct Box
        {
            public Vec2 c0, c1, c2, c3;
            public Vec2 this[int i] => i == 0 ? c0 : i == 1 ? c1 : i == 2 ? c2 : c3;
        }

        /// <summary>
        /// One part of a body (segment `i`, from pts[i-1] to pts[i]) as a rectangle of the body's width: square at the
        /// bumpers, and carried on by the half width past a joint (the trailer's front before its kingpin, the tractor's
        /// frame behind it), where the round-ended outline put a disc.
        /// </summary>
        static Box BoxOf(in Strip s, int i)
        {
            var a = s.pts[i - 1];
            var b = s.pts[i];
            double h = s.half;
            double dx = b.x - a.x, dz = b.z - a.z, len = Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-9) { dx = 1; dz = 0; len = 1; }
            double ux = dx / len, uz = dz / len, nx = -uz * h, nz = ux * h;
            if (i > 1) a = new Vec2(a.x - ux * h, a.z - uz * h);
            if (i < s.pts.Count - 1) b = new Vec2(b.x + ux * h, b.z + uz * h);
            return new Box { c0 = new Vec2(a.x + nx, a.z + nz), c1 = new Vec2(b.x + nx, b.z + nz), c2 = new Vec2(b.x - nx, b.z - nz), c3 = new Vec2(a.x - nx, a.z - nz) };
        }

        /// <summary>The gap between two rectangles, or, overlapping, minus the least push that would part them (m).</summary>
        static double BoxGap(in Box a, in Box b)
        {
            double push = double.PositiveInfinity;
            for (int k = 0; k < 4; k++)
            {
                // the axes across each rectangle's sides (two each: the others are parallel)
                Vec2 p0 = k < 2 ? a[k] : b[k - 2], p1 = k < 2 ? a[k + 1] : b[k - 1];
                double ax = -(p1.z - p0.z), az = p1.x - p0.x, al = Math.Sqrt(ax * ax + az * az);
                if (al < 1e-12) continue;
                ax /= al;
                az /= al;
                double amin = double.PositiveInfinity, amax = double.NegativeInfinity, bmin = double.PositiveInfinity, bmax = double.NegativeInfinity;
                for (int i = 0; i < 4; i++)
                {
                    double pa = a[i].x * ax + a[i].z * az;
                    if (pa < amin) amin = pa;
                    if (pa > amax) amax = pa;
                    double pb = b[i].x * ax + b[i].z * az;
                    if (pb < bmin) bmin = pb;
                    if (pb > bmax) bmax = pb;
                }
                double over = Math.Min(amax, bmax) - Math.Max(amin, bmin);
                if (over <= 0)
                {
                    // apart: the gap is the least distance between their sides
                    double gap = double.PositiveInfinity;
                    for (int i = 0; i < 4; i++)
                        for (int j = 0; j < 4; j++)
                            gap = Math.Min(gap, MathUtil.SegSegDist(a[i], a[(i + 1) % 4], b[j], b[(j + 1) % 4]));
                    return gap;
                }
                if (over < push) push = over;
            }
            return -push;
        }

        /// <summary>The gap between two trucks' bodies as rectangles (see <see cref="BoxOf"/>); below 0 they overlap (m).</summary>
        public static double Gap(Truck a, Truck b) => Clearance(BodyOf(a), BodyOf(b));

        /// <summary>The gap between two bodies as rectangles (see <see cref="BoxOf"/>); below 0 they overlap (m).</summary>
        static double Clearance(in Strip a, in Strip b)
        {
            double best = double.PositiveInfinity;
            for (int i = 1; i < a.pts.Count; i++)
            {
                var ra = BoxOf(a, i);
                for (int j = 1; j < b.pts.Count; j++)
                {
                    double g = BoxGap(ra, BoxOf(b, j));
                    if (g < best) best = g;
                }
            }
            return best;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Who waits for whom
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Is `from` waiting on `on`, directly or down a line of trucks each held by the next?</summary>
        static bool WaitsOn(GameState s, Truck from, Truck on)
        {
            var cur = from;
            for (int k = 0; k < 12 && cur != null; k++)
            {
                if (cur.blockedBy == null) return false;
                if (cur.blockedBy == on.id) return true;
                cur = s.trucks[cur.blockedBy];
            }
            return false;
        }

        [ThreadStatic] static List<Truck> ringScratch;

        /// <summary>The ring of trucks `t` is in, each held by the next (t first), or null (a list reused by the next call).</summary>
        static List<Truck> Ring(GameState s, Truck t)
        {
            var ring = ringScratch ??= new List<Truck>();
            ring.Clear();
            ring.Add(t);
            var cur = t.blockedBy != null ? s.trucks[t.blockedBy] : null;
            for (int k = 0; k < 16 && cur != null; k++)
            {
                if (cur == t) return ring;
                if (ring.Contains(cur)) return null; // t waits on a ring it is not in
                ring.Add(cur);
                cur = cur.blockedBy != null && cur.motion != null ? s.trucks[cur.blockedBy] : null;
            }
            return null;
        }

        /// <summary>Has the truck set off on its route yet (it gives way to those that have, when it pulls out)?</summary>
        static bool UnderWay(Truck t) =>
            t.motion != null && (t.motion.s > RIGHT_OF_WAY.underWayAfter || t.speed > RIGHT_OF_WAY.underWaySpeed);

        // -------------------------------------------------------------------------------------------------------------
        // Give way
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Where truck `t` must stop to give way, and to whom, or null: the nearest crossing or joining of another truck's way
        /// ahead where that one has the right of way. `clear` is how far ahead t's own path is free (ObstacleAhead).
        /// </summary>
        public static Stop GiveWay(GameState s, Truck t, List<Truck> all, double clear)
        {
            var m = t.motion;
            if (m == null || t.backTo != null) return null;
            // the truck it backed up for goes first, until that one has gone past (or a minute has gone by)
            Truck backFor = t.backFor != null ? s.trucks[t.backFor] : null;
            if (t.backFor != null && (backFor == null || !backFor.spawned || backFor.motion == null || s.time - (t.backSince ?? s.time) > RIGHT_OF_WAY.backForMax))
            {
                t.backFor = null;
                t.backSince = null;
                backFor = null;
            }
            var mineWay = WayAhead(t);
            if (mineWay == null) return null;
            var mine = mineWay.Value;
            var myBody = BodyOf(t);
            var lead = m.reverse ? t.pts[t.pts.Count - 1] : t.pts[0];
            double look = Math.Min(RIGHT_OF_WAY.lookAhead, clear);
            Stop best = null;
            bool backForStillCrosses = false;
            foreach (var o in all)
            {
                if (o == t || !o.spawned || o.motion == null || o.pts.Count < 2) continue;
                if (Math.Abs(o.pts[0].x - lead.x) > 45 || Math.Abs(o.pts[0].z - lead.z) > 45) continue;
                if (s.time < t.ghostUntil && t.ghostOf == o.id) continue;
                var w = WayAhead(o);
                if (w == null) continue;
                var theirs = w.Value;
                if (!Near(mine, theirs, myBody.half + theirs.half + RIGHT_OF_WAY.margin + 1.2)) continue;
                // where t's bumper first meets the other's way ahead (within what t can see clear)
                double dT = FirstReach(t, theirs, look);
                if (double.IsPositiveInfinity(dT)) continue;
                if (o == backFor) backForStillCrosses = true;
                // the other already stands in t's way: that is ObstacleAhead's (t stops behind it)
                if (Touch(BodyOf(o), mine, RIGHT_OF_WAY.margin)) continue;
                if (!MustGiveWay(s, t, o, dT, mine, myBody, theirs, backFor)) continue;
                if (best == null || dT < best.d) best = new Stop { d = dT, truck = o };
            }
            if (backFor != null && !backForStillCrosses)
            {
                t.backFor = null;
                t.backSince = null;
            }
            return best;
        }

        /// <summary>Must `t`, whose bumper meets `o`'s way `dT` ahead, give way to `o`?</summary>
        static bool MustGiveWay(GameState s, Truck t, Truck o, double dT, in Strip mine, in Strip myBody, in Strip theirs, Truck backFor)
        {
            // never to a truck that is (down the line) waiting on t: that would lock them both
            if (WaitsOn(s, o, t)) return false;
            // the one t backed up for goes first; the one that backed up for t gives way to it
            if (o == backFor) return true;
            if (o.backFor == t.id) return false;
            // t already stands in o's way: it goes on, to clear it
            if (Touch(myBody, theirs, RIGHT_OF_WAY.margin)) return false;
            // a truck held up (by somebody else) is no reason to wait: t goes while it stands
            if (o.speed < 0.05 && o.blockedFor > 1 && o.blockedBy != t.id) return false;
            // a truck pulling out gives way to one under way
            bool tGoing = UnderWay(t), oGoing = UnderWay(o);
            if (tGoing != oGoing) return oGoing;
            // otherwise the one that gets to the crossing first goes first
            var oMine = new Strip(mine.pts, mine.half);
            double dO = FirstReach(o, oMine, RIGHT_OF_WAY.lookAhead);
            if (double.IsPositiveInfinity(dO)) return false; // o's way meets t's only past where o looks: t goes
            double aT = dT / Math.Max(t.speed, RIGHT_OF_WAY.arrivalSpeed);
            double aO = dO / Math.Max(o.speed, RIGHT_OF_WAY.arrivalSpeed);
            if (Math.Abs(aT - aO) > RIGHT_OF_WAY.arrivalTie) return aO < aT;
            return string.CompareOrdinal(o.id, t.id) < 0;
        }

        /// <summary>Distance between two strips' centre lines (0 where they cross).</summary>
        static double MinDist(in Strip a, in Strip b)
        {
            double best = double.PositiveInfinity;
            for (int i = 1; i < a.pts.Count; i++)
                for (int j = 1; j < b.pts.Count; j++)
                    best = Math.Min(best, SegDist(a.pts[i - 1], a.pts[i], b.pts[j - 1], b.pts[j]));
            return best;
        }

        /// <summary>
        /// The truck that truck `t`, moving to body `next` (bumper to bumper), would touch, or come closer to while touching,
        /// or null. Sliding along one it is just touching is allowed, and so is any move while the two overlap (one passed
        /// through the other, or a reloaded old save): moving on is how they part.
        /// </summary>
        public static Truck NewTouch(Truck t, List<Vec2> next, List<Truck> all, string ghostOf)
        {
            double half = Helpers.SpecOf(t).width / 2;
            var a = new Strip(next, half);
            Strip? a0 = null;
            foreach (var o in all)
            {
                if (o == t || !o.spawned || o.pts.Count < 2 || o.id == ghostOf) continue;
                if (Math.Abs(o.pts[0].x - t.pts[0].x) > 40 || Math.Abs(o.pts[0].z - t.pts[0].z) > 40) continue;
                // the other's axles, padded by an overhang and both half widths, against the moved body's box
                var spec = Helpers.SpecOf(o);
                double pad = Math.Max(spec.frontOverhang, spec.rearOverhang) + spec.width / 2 + half;
                bool near = false;
                foreach (var p in o.pts)
                    if (p.x > a.x0 - pad && p.x < a.x1 + pad && p.z > a.z0 - pad && p.z < a.z1 + pad) { near = true; break; }
                if (!near) continue;
                var b = BodyOf(o);
                // round-ended first (cheap): well clear of that, the boxes are clear too
                if (MinDist(a, b) >= half + b.half + RIGHT_OF_WAY.clear + 0.6) continue;
                double cNext = Clearance(a, b);
                if (cNext >= RIGHT_OF_WAY.clear) continue;
                a0 ??= new Strip(TruckSystem.CachedBody(t), half);
                double cNow = Clearance(a0.Value, b);
                if (cNow < -RIGHT_OF_WAY.overlapping) continue; // one inside the other already: let them part
                if (cNext >= cNow - 1e-9) continue; // parting, or alongside
                // sliding along (a trailer's tail past a cab), not into it
                if (cNext >= cNow - RIGHT_OF_WAY.slide && cNext >= 0) continue;
                return o;
            }
            return null;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The gate's corner
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Where on its road-to-gate route (lead axle) a truck arriving on the road waits before it turns into the gate lane,
        /// or NaN when it is not on that route: its front bumper just short of the turn.
        /// </summary>
        static double HoldAt(Truck t)
        {
            var m = t.motion;
            if (t.status != TruckStatus.approaching || m == null || m.reverse || m.onArrive != OnArrive.gateStop || m.path.Count < 3) return double.NaN;
            // the route runs straight along a road lane to the turn (FilletPath's first point after the start)
            if (Math.Abs(m.path[1].z - m.path[0].z) > 1e-6) return double.NaN;
            return m.cum[1] - Helpers.SpecOf(t).frontOverhang - RIGHT_OF_WAY.gateHoldShort;
        }

        /// <summary>
        /// Where an arriving truck `t` stops on the road (and for whom) before it turns into the gate lane, or null. The lane
        /// from the road to the barrier holds one truck; a second may wait in the turn behind it, as always, while the one at
        /// the barrier has a place in the yard to go on to (it is gone in moments). When the yard has no place for it, the
        /// second waits on the road instead: one waiting in the turn would stand across the way out of the trucks leaving,
        /// whose going is what frees the yard.
        /// </summary>
        public static Stop GateHold(GameState s, Truck t, List<Truck> all)
        {
            double at = HoldAt(t);
            if (double.IsNaN(at)) return null;
            // how far past its hold point: once well into the turn it is in the lane, on its way to the barrier
            double mine = t.motion.s - at;
            if (mine > RIGHT_OF_WAY.gateCommit) return null;
            Truck first = null;
            int inLane = 0;
            bool movingOn = true;
            foreach (var o in all)
            {
                if (o == t || !o.spawned) continue;
                bool lane = o.status == TruckStatus.waitingAtGate;
                if (!lane && o.status == TruckStatus.approaching)
                {
                    // past its own hold point, and further past it than t (the two sides of the road meet at the turn)
                    double oAt = HoldAt(o);
                    double theirs = double.IsNaN(oAt) ? double.NegativeInfinity : o.motion.s - oAt;
                    lane = theirs > 1e-6 && (theirs > mine + 1e-9 || (Math.Abs(theirs - mine) <= 1e-9 && string.CompareOrdinal(o.id, t.id) < 0));
                }
                if (!lane) continue;
                inLane++;
                if (first == null || (first.status != TruckStatus.waitingAtGate && o.status == TruckStatus.waitingAtGate)) first = o;
                if (!HasPlace(s, o)) movingOn = false;
            }
            if (inLane == 0 || (inLane == 1 && movingOn)) return null;
            return new Stop { d = Math.Max(0, at - t.motion.s) + TRUCK.followGap, truck = first };
        }

        /// <summary>Has a truck at (or on its way to) the entry barrier somewhere in the yard to go on to once checked in?</summary>
        static bool HasPlace(GameState s, Truck o)
        {
            if (o.tutorial && s.tutorial.handoverAt == null) return false; // the guided shift's delivery waits for the player
            if (o.assignedDock != null && !o.hold)
            {
                var d = s.docks[o.assignedDock];
                if (d != null && d.status != DockStatus.offline && (d.truckId == null || d.truckId == o.id)) return true;
            }
            foreach (var x in s.stalls) if (x == null) return true;
            return false;
        }

        /// <summary>
        /// Would truck `t`, checked out at the exit barrier, sweep into a truck at the entry barrier or turning into its lane
        /// if it turned east onto the road?
        /// </summary>
        public static bool EastTurnBlocked(GameState s, Truck t)
        {
            var probe = new Truck { id = t.id, kind = t.kind, spawned = true, pts = new List<Vec2>(t.pts) };
            probe.motion = TruckSystem.MakeMotion(WareFlow.Sim.Layout.TruckRoutes.ExitToRoad(t.pts[0], 1), false, OnArrive.despawn);
            double half = Helpers.SpecOf(t).width / 2;
            List<TruckSystem.SweepStep> sweep = null;
            foreach (var o in s.trucks.ValuesInPlace)
            {
                if (o == t || !o.spawned || o.pts.Count < 2) continue;
                if (o.status != TruckStatus.waitingAtGate && o.status != TruckStatus.approaching) continue;
                var b = BodyOf(o);
                if (b.z1 < LANES.gateZ || b.x1 < LANES.spine.south - 12 || b.x0 > LANES.spine.north + 12) continue;
                sweep ??= TruckSystem.TruckSweep(probe, 28, 0.5);
                foreach (var step in sweep)
                    if (Clearance(new Strip(step.body, half), b) < RIGHT_OF_WAY.clear) return true;
            }
            return false;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Locks
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Truck `t` stands, held by `by` for blockedFor seconds (`inLine`: both in the line to the barrier or out of the site). If it is in a ring of trucks each held by the next, the one
        /// that needs the shortest way back to let the one behind it past backs up (if that is t, it starts now). Returns
        /// true when t is to pass through `by` (the last resort).
        /// </summary>
        public static bool Resolve(SimContext ctx, Truck t, Truck by, List<Truck> all, bool inLine)
        {
            var s = ctx.s;
            if (t.blockedFor <= RIGHT_OF_WAY.cycleAfter) return false;
            if (by == null) return false;
            if (by.motion == null)
            {
                // held by a truck parked in its path (no route of its own): wait (in the line at the barrier, for good);
                // only a minute of it lets t through
                return !inLine && t.blockedFor > RIGHT_OF_WAY.parkedLastResort;
            }
            var ring = Ring(s, t);
            // waiting in a line, or behind one that waits on others: it clears (and a line that never moves, outside t's
            // own, is passed after a long wait)
            if (ring == null) return !inLine && t.blockedFor > RIGHT_OF_WAY.chainLastResort;
            foreach (var r in ring) if (r.yielding == true || r.blockedFor <= RIGHT_OF_WAY.cycleAfter || r.backTo != null) return false;
            // a lock stands still: it is looked at as it forms and then a few times a second on t's clock, not every tick
            double before = t.blockedFor - ctx.dt;
            if (before > RIGHT_OF_WAY.cycleAfter && Math.Floor(before * RIGHT_OF_WAY.lockLooks) == Math.Floor(t.blockedFor * RIGHT_OF_WAY.lockLooks)) return false;
            Truck who = null;
            Truck forWhom = null;
            double best = double.PositiveInfinity;
            for (int i = 0; i < ring.Count; i++)
            {
                var x = ring[i];
                var behind = ring[(i + ring.Count - 1) % ring.Count]; // the one held by x
                // a truck backs up once for another: if that did not free it, the lock is not one a back-up undoes (and
                // backing again and again would start its clock over each time, so the last resort below never came)
                bool backedFor = x.backFor == behind.id && x.backSince != null && s.time - x.backSince.Value <= RIGHT_OF_WAY.backForMax;
                double d = backedFor ? double.PositiveInfinity : BackUpNeeded(s, x, behind, all);
                if (d < best || (d == best && who != null && string.CompareOrdinal(x.id, who.id) < 0))
                {
                    best = d;
                    who = x;
                    forWhom = behind;
                }
            }
            if (who != null && !double.IsPositiveInfinity(best))
            {
                if (who == t) StartBack(ctx, t, best, forWhom);
                return false;
            }
            // nobody can back out of it: after a long stand the lowest id passes through its blocker, as before 3.0
            Truck lowest = ring[0];
            foreach (var r in ring) if (string.CompareOrdinal(r.id, lowest.id) < 0) lowest = r;
            foreach (var r in ring) if (r.blockedFor <= RIGHT_OF_WAY.lastResort) return false;
            return lowest == t;
        }

        /// <summary>
        /// How far `x` must back up along its route for `behind`'s way ahead to be clear of it, with the way back clear of
        /// every other vehicle; +Infinity when it cannot.
        /// </summary>
        static double BackUpNeeded(GameState s, Truck x, Truck behind, List<Truck> all)
        {
            var m = x.motion;
            if (m == null || m.reverse || x.backTo != null || m.s < RIGHT_OF_WAY.backStep) return double.PositiveInfinity;
            var spec = Helpers.SpecOf(x);
            // Back gives up at once with something right behind it
            if (SomethingBehind(s, x, spec, all, 0)) return double.PositiveInfinity;
            var w = WayAhead(behind);
            if (w == null) return double.PositiveInfinity;
            var theirs = w.Value;
            // and where the rest of `behind` swings over the same stretch (a trailer cutting in, a cab swinging out)
            var swept = sweptScratch ??= new List<Strip>();
            swept.Clear();
            double bHalf = Helpers.SpecOf(behind).width / 2;
            double bClaim = MathUtil.Clamp(Helpers.SpecOf(behind).length + 4, RIGHT_OF_WAY.claimMin, RIGHT_OF_WAY.claimMax);
            foreach (var step in TruckSystem.TruckSweep(behind, bClaim, 1.0)) swept.Add(new Strip(step.body, bHalf));
            double half = spec.width / 2;
            var now = BodyOf(x);
            var ghost = ghostScratch ??= new List<Vec2>();
            ghost.Clear();
            ghost.AddRange(x.pts);
            var others = othersScratch ??= new List<(Strip body, double now)>();
            others.Clear();
            foreach (var o in all)
            {
                if (o == x || !o.spawned || o.pts.Count < 2) continue;
                if (Math.Abs(o.pts[0].x - x.pts[0].x) > 40 || Math.Abs(o.pts[0].z - x.pts[0].z) > 40) continue;
                var b = BodyOf(o);
                others.Add((b, Clearance(now, b)));
            }
            var tractor = s.yard?.tractor;
            if (tractor != null)
            {
                var b = new Strip(YardSystem.TractorBody(tractor), YardSystem.TRACTOR.width / 2);
                others.Add((b, Clearance(now, b)));
            }
            var bodyPts = bodyScratch ??= new List<Vec2>();
            double max = Math.Min(RIGHT_OF_WAY.backMax, m.s);
            for (double d = RIGHT_OF_WAY.backStep; d <= max + 1e-9; d += RIGHT_OF_WAY.backStep)
            {
                ChainBack(ghost, spec, m, m.s - d);
                TruckSystem.BodyInto(ghost, spec, bodyPts);
                var body = new Strip(bodyPts, half);
                // the way back must be clear (behind's body included: x must not back into it): within the clearance of
                // another, it may not come any closer to it
                foreach (var (ob, cNow) in others)
                {
                    if (MinDist(body, ob) >= half + ob.half + RIGHT_OF_WAY.backClearance + 0.6) continue;
                    double c = Clearance(body, ob);
                    if (c < RIGHT_OF_WAY.backClearance && c < cNow - 1e-9) return double.PositiveInfinity;
                }
                if (Touch(body, theirs, RIGHT_OF_WAY.margin)) continue;
                bool hit = false;
                foreach (var sw in swept) if (Touch(body, sw, RIGHT_OF_WAY.backClearance)) { hit = true; break; }
                if (!hit) return d;
            }
            return double.PositiveInfinity;
        }

        [ThreadStatic] static List<Strip> sweptScratch;
        [ThreadStatic] static List<Vec2> ghostScratch;
        [ThreadStatic] static List<Vec2> bodyScratch;
        [ThreadStatic] static List<(Strip body, double now)> othersScratch;

        static void StartBack(SimContext ctx, Truck t, double d, Truck forWhom)
        {
            t.backTo = Math.Max(0, t.motion.s - d);
            t.backFor = forWhom.id;
            t.backSince = ctx.s.time;
            t.blockedFor = 0;
            t.blockedBy = null;
            t.yielding = null;
            t.speed = 0;
            var rear = t.pts[t.pts.Count - 1];
            ctx.fx.Add(new SoundEffect { id = SoundId.reverseBeep, x = rear.x, z = rear.z });
        }

        /// <summary>Put the lead point at distance `at` along the path, behind where it is, and push the rest of the chain straight back.</summary>
        static void ChainBack(List<Vec2> pts, TruckSpec spec, TruckMotion m, double at)
        {
            pts[0] = MathUtil.SampleAt(m.path, m.cum, at).p;
            for (int i = 1; i < pts.Count; i++)
            {
                var u = MathUtil.Norm(MathUtil.Sub(pts[i], pts[i - 1]));
                pts[i] = new Vec2(pts[i - 1].x + u.x * spec.links[i - 1], pts[i - 1].z + u.z * spec.links[i - 1]);
            }
        }

        /// <summary>
        /// One tick of backing up (t.backTo set): reverse along its own route, slowly, as long as the way behind is clear;
        /// then stand and give way to the one it backed up for (GiveWay).
        /// </summary>
        public static void Back(SimContext ctx, Truck t, List<Truck> all)
        {
            var s = ctx.s;
            double dt = ctx.dt;
            var m = t.motion;
            var spec = Helpers.SpecOf(t);
            double rem = m.s - t.backTo.Value;
            if (rem <= 0.02 || SomethingBehind(s, t, spec, all, t.speed))
            {
                t.backTo = null;
                t.speed = 0;
                return;
            }
            double target = Math.Min(RIGHT_OF_WAY.backSpeed, Math.Sqrt(2 * TRUCK.decel * rem) + 0.1);
            if (t.speed < target) t.speed = Math.Min(target, t.speed + TRUCK.accel * dt);
            else t.speed = Math.Max(target, t.speed - TRUCK.decel * 1.6 * dt);
            double ds = Math.Min(t.speed * dt, rem);
            m.s -= ds;
            ChainBack(t.pts, spec, m, m.s);
            t.blockedFor = 0;
            t.blockedBy = null;
            t.yielding = null;
        }

        /// <summary>Is anything within a stopping distance behind the truck's rear bumper?</summary>
        static bool SomethingBehind(GameState s, Truck t, TruckSpec spec, List<Truck> all, double speed)
        {
            int n = t.pts.Count;
            var rd = MathUtil.Norm(MathUtil.Sub(t.pts[n - 1], t.pts[n - 2]));
            var rear = new Vec2(t.pts[n - 1].x + rd.x * spec.rearOverhang, t.pts[n - 1].z + rd.z * spec.rearOverhang);
            double look = 0.6 + speed * speed / (2 * TRUCK.decel);
            var end = new Vec2(rear.x + rd.x * look, rear.z + rd.z * look);
            var probe = new Strip(new List<Vec2> { rear, end }, spec.width / 2);
            foreach (var o in all)
            {
                if (o == t || !o.spawned || o.pts.Count < 2) continue;
                if (Math.Abs(o.pts[0].x - rear.x) > 30 || Math.Abs(o.pts[0].z - rear.z) > 30) continue;
                if (Touch(probe, BodyOf(o), RIGHT_OF_WAY.backClearance)) return true;
            }
            var tractor = s.yard?.tractor;
            if (tractor != null && Touch(probe, new Strip(YardSystem.TractorBody(tractor), YardSystem.TRACTOR.width / 2), RIGHT_OF_WAY.backClearance)) return true;
            return false;
        }
    }
}
