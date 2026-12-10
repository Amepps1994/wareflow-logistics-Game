using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;
using Box = WareFlow.Sim.MathUtil.Box;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// YardSystem (the original `systems/yardSystem.ts`): YT-1, the yard tractor (Yard tractor upgrade). A terminal
    /// tractor that helps trucks onto the docks: when a truck heads for a dock, YT-1 drives to the gap beside that door
    /// and waits there; while it stands there the truck reverses onto the dock 60% faster. It gives way to trucks, and
    /// when it holds one up it gets out of the way by the shortest route that clears everything the truck will sweep.
    /// </summary>
    public static class YardSystem
    {
        public static class TRACTOR
        {
            public const string id = "YT-1";
            public const double wheelbase = 2.9;
            public const double frontOverhang = 0.9;
            public const double rearOverhang = 0.8;
            public const double width = 2.4;
            public const double speed = 4.4;
            public const double reverseSpeed = 1.9;
            public const double accel = 2.6;
            public const double decel = 5;
            /// <summary>Reverse speed multiplier for a truck docking while YT-1 is beside the door.</summary>
            public const double assist = 1.6;
            /// <summary>Sim seconds with no truck on its way to a dock before it heads back to the bay (3 game minutes).</summary>
            public const double quietBeforeBay = 18;
            public const double turnRadius = 3;
            /// <summary>Clearance it keeps from truck bodies.</summary>
            public const double margin = 0.3;
        }

        /// <summary>The strip of apron it drives along (between docked noses at z = 1 and lane traffic from z = 4.5).</summary>
        public const double STRIP_Z = 2.75;
        /// <summary>Front-axle z when parked nose to the wall in a gap, and in the bay.</summary>
        const double GAP_FRONT_Z = -9.4;
        const double BAY_X = 10;
        const double BAY_FRONT_Z = -6;

        /// <summary>Statuses of trucks that still need a dock.</summary>
        static bool NeedsDock(TruckStatus st) => st == TruckStatus.approaching || st == TruckStatus.waitingAtGate || st == TruckStatus.queued || st == TruckStatus.movingToDock || st == TruckStatus.docking;

        public sealed class Gap
        {
            public string id;
            public double x;
        }

        /// <summary>Gap spots between (and beside) the dock doors.</summary>
        public static readonly List<Gap> GAPS = MakeGaps();

        static List<Gap> MakeGaps()
        {
            var o = new List<Gap>();
            for (int i = 0; i < DOCK_XS.Length + 1; i++) o.Add(new Gap { id = $"G{i}", x = DOCK_XS[0] - 4 + 8 * i });
            return o;
        }

        public static double SpotX(string spot)
        {
            if (spot == "bay") return BAY_X;
            foreach (var g in GAPS) if (g.id == spot) return g.x;
            return BAY_X;
        }

        static double SpotFrontZ(string spot) => spot == "bay" ? BAY_FRONT_Z : GAP_FRONT_Z;

        /// <summary>The two gaps beside a dock: [west, east].</summary>
        public static (string west, string east) DockGaps(string dockId)
        {
            int k = int.Parse(dockId.Substring(1), System.Globalization.CultureInfo.InvariantCulture) - 1;
            return ($"G{k}", $"G{k + 1}");
        }

        static bool InGaps(string dockId, string spot)
        {
            var (w, e) = DockGaps(dockId);
            return spot == w || spot == e;
        }

        /// <summary>The gap a truck reversing onto `dockId` leaves clear: the one away from its approach.</summary>
        public static string AssistGap(string dockId, Approach approach)
        {
            var (west, east) = DockGaps(dockId);
            return approach == Approach.west ? east : west;
        }

        /// <summary>Body outline of a tractor with its axles at f and r, bumper to bumper.</summary>
        static List<Vec2> BodyOf(Vec2 f, Vec2 r)
        {
            var d = MathUtil.Norm(MathUtil.Sub(f, r));
            return new List<Vec2>
            {
                new Vec2(f.x + d.x * TRACTOR.frontOverhang, f.z + d.z * TRACTOR.frontOverhang),
                new Vec2(r.x - d.x * TRACTOR.rearOverhang, r.z - d.z * TRACTOR.rearOverhang),
            };
        }

        /// <summary>Body outline of the tractor as a segment chain (bumper to bumper).</summary>
        public static List<Vec2> TractorBody(YardTractor y) => BodyOf(y.pts[0], y.pts[1]);

        public static Box TractorBox(YardTractor y) => MathUtil.ChainBoxes(TractorBody(y), TRACTOR.width / 2)[0];

        public static List<Box> TruckBoxes(Truck t, double extra = 0) => MathUtil.ChainBoxes(TruckSystem.TruckBody(t), Vehicles.TRUCK_SPECS[t.kind].width / 2 + extra);

        /// <summary>Parked chain (front axle first), facing north.</summary>
        static List<Vec2> ParkedChain(string spot)
        {
            double x = SpotX(spot);
            double fz = SpotFrontZ(spot);
            return new List<Vec2> { new Vec2(x, fz), new Vec2(x, fz + TRACTOR.wheelbase) };
        }

        public static YardTractor CreateTractor(GameState s)
        {
            var pts = ParkedChain("bay");
            return new YardTractor
            {
                id = TRACTOR.id,
                status = TractorStatus.parked,
                pts = pts,
                prevPts = new List<Vec2>(pts),
                speed = 0,
                plan = new List<TractorPlanStep>(),
                leg = null,
                s = 0,
                at = "bay",
                dest = null,
                dockId = null,
                truckId = null,
                manual = false,
                quietSince = s.time,
                blockedFor = 0,
                ghostUntil = 0,
                trail = new List<Vec2>(),
                helpedToday = 0,
                savedToday = 0,
                helped = new List<string>(),
            };
        }

        /// <summary>Park YT-1 straight away at a spot ('bay' or a gap), dropping any trip (tests and the debug panel).</summary>
        public static void PlaceTractor(GameState s, string spot)
        {
            var y = s.yard?.tractor;
            if (y == null) return;
            y.pts = ParkedChain(spot);
            y.prevPts = new List<Vec2>(y.pts);
            y.plan = new List<TractorPlanStep>();
            y.leg = null;
            y.s = 0;
            y.speed = 0;
            y.at = spot;
            y.dest = null;
            y.trail = new List<Vec2>();
            y.blockedFor = 0;
        }

        /// <summary>Put YT-1 in its bay if the site owns the upgrade and has no tractor yet.</summary>
        public static void EnsureTractor(GameState s)
        {
            s.yard ??= new YardState { tractor = null };
            if (s.upgrades.Get(UpgradeId.yardTractor) > 0 && s.yard.tractor == null) s.yard.tractor = CreateTractor(s);
        }

        /// <summary>Is YT-1 standing beside this dock's door, ready to guide a truck in?</summary>
        public static bool TractorAssisting(GameState s, string dockId)
        {
            var y = s.yard?.tractor;
            if (y == null || dockId == null || y.leg != null || y.plan.Count > 0 || y.at == null || y.at == "bay") return false;
            return InGaps(dockId, y.at);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Traffic
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Extra room for a trailer cutting the corner (off-tracking) and the cab swinging out.</summary>
        static double OffTrack(Truck t) => t.kind == TruckKind.semi ? 2.2 : t.kind == TruckKind.box ? 1.2 : 0.9;

        /// <summary>
        /// The area a moving truck will sweep soon: its body and the next 20 m of its path, as rectangles. Straight
        /// driving claims the truck's width plus a margin; where the path turns, and for any reversing, the claim widens.
        /// </summary>
        static List<Box> TruckClaim(Truck t)
        {
            var m = t.motion;
            if (m == null || !t.spawned) return null;
            double half = Vehicles.TRUCK_SPECS[t.kind].width / 2 + 0.4;
            double wide = half + OffTrack(t);
            double total = m.cum[m.cum.Count - 1];
            var o = TruckBoxes(t, (m.reverse || MathUtil.TurnAhead(m.path, m.cum, m.s, 8) > 0.3 ? wide : half) - Vehicles.TRUCK_SPECS[t.kind].width / 2);
            var prev = MathUtil.SampleAt(m.path, m.cum, m.s).p;
            for (double d = 2; d <= 20 && m.s + d <= total + 2; d += 2)
            {
                double at = Math.Min(m.s + d, total);
                var p = MathUtil.SampleAt(m.path, m.cum, at).p;
                bool turning = m.reverse || MathUtil.TurnAhead(m.path, m.cum, Math.Max(0, at - 4), 8) > 0.3;
                if (MathUtil.Dist(p, prev) > 0.2) o.AddRange(MathUtil.ChainBoxes(new List<Vec2> { prev, p }, turning ? wide : half));
                prev = p;
            }
            return o;
        }

        const double AHEAD_STEP = 0.25;
        const double AHEAD_SUBSTEP = 0.1;

        sealed class BodyAhead
        {
            public double d;
            public Box box;
            public Vec2 f;
            public Vec2 r;
        }

        /// <summary>
        /// The body rectangles the tractor will occupy over the next `metres` of a leg from distance `from` along it (every
        /// quarter metre), with the trailing axle dragged as Drive() drags it.
        /// </summary>
        static List<BodyAhead> BodiesAlong(YardTractor y, TractorLeg leg, double from, double metres)
        {
            double total = leg.cum[leg.cum.Count - 1];
            var f = y.pts[0];
            var r = y.pts[1];
            double at = from;
            var o = new List<BodyAhead>();
            for (double d = AHEAD_STEP; d <= metres + 1e-6 && at < total - 1e-6; d += AHEAD_STEP)
            {
                // drag in small steps, as Drive() does tick by tick: coarse steps under-estimate the tail's swing
                double end = Math.Min(at + AHEAD_STEP, total);
                while (at < end - 1e-9)
                {
                    double ds = Math.Min(AHEAD_SUBSTEP, end - at);
                    at += ds;
                    var smp = MathUtil.SampleAt(leg.path, leg.cum, at);
                    if (!leg.reverse)
                    {
                        f = smp.p;
                        r = MathUtil.DragFollower(f, r, TRACTOR.wheelbase, smp.t, 0.9, ds);
                    }
                    else
                    {
                        r = smp.p;
                        f = MathUtil.DragFollower(r, f, TRACTOR.wheelbase, smp.t, 0.9, ds);
                    }
                }
                o.Add(new BodyAhead { d = d, box = MathUtil.ChainBoxes(BodyOf(f, r), TRACTOR.width / 2)[0], f = f, r = r });
            }
            return o;
        }

        /// <summary>The body rectangles over the next `metres` of the current leg.</summary>
        static List<BodyAhead> BodiesAhead(YardTractor y, double metres) => BodiesAlong(y, y.leg, y.s, metres);

        /// <summary>Clearance YT-1 keeps from a truck: room to carry on for one on the move, very little from one standing still.</summary>
        static double MarginFor(Truck t) => t.motion != null && t.speed > 0.3 ? TRACTOR.margin : 0.05;

        struct Limited
        {
            public Box box;
            public double limit;
        }

        /// <summary>
        /// Distance along a stretch of bodies to the first truck it would come too close to, or Infinity. Already closer
        /// than the margin to a truck, it may still move, but never to within 2 cm of it.
        /// </summary>
        static double FirstContact(YardTractor y, List<Truck> trucks, List<BodyAhead> ahead)
        {
            if (ahead.Count == 0) return double.PositiveInfinity;
            var lead = ahead[0].r;
            var now = TractorBox(y);
            var boxes = new List<Limited>();
            foreach (var t in trucks)
            {
                if (Math.Abs(t.pts[0].x - lead.x) > 40 || Math.Abs(t.pts[0].z - lead.z) > 40) continue;
                double margin = MarginFor(t);
                foreach (var box in TruckBoxes(t))
                {
                    double g = MathUtil.BoxGap(now, box);
                    boxes.Add(new Limited { box = box, limit = g >= 0.02 ? Math.Min(margin, Math.Max(0.02, g - 0.01)) : g - 1e-6 });
                }
            }
            if (boxes.Count == 0) return double.PositiveInfinity;
            foreach (var a in ahead)
                foreach (var b in boxes)
                    if (MathUtil.BoxGap(a.box, b.box) < b.limit) return a.d - AHEAD_STEP;
            return double.PositiveInfinity;
        }

        /// <summary>Distance along its leg to the first truck body its own body would come too close to, or Infinity.</summary>
        static double ObstacleAhead(YardTractor y, List<Truck> trucks, List<BodyAhead> ahead) => FirstContact(y, trucks, ahead);

        /// <summary>
        /// Gap acceptance: would the next few metres take YT-1 into the area a moving truck is about to sweep? It only
        /// refuses to enter: if it is already inside a truck's area it keeps going, to get out of the way, and a truck that
        /// has stopped for YT-1 is not waited for.
        /// </summary>
        static bool MustYield(YardTractor y, List<Truck> trucks, List<BodyAhead> bodies)
        {
            var ahead = new List<Box>();
            foreach (var b in bodies) if (b.d <= 7) ahead.Add(b.box);
            if (ahead.Count == 0) return false;
            var body = TractorBox(y);
            foreach (var t in trucks)
            {
                // a truck standing still because YT-1 is in its way: its area is not about to be swept, and YT-1 holding back
                // for it would hold them both until the truck passed through (audit 2.10: a truck for Dock 2 met YT-1 backing
                // out of a gap; each waited for the other)
                if (t.blockedBy == TRACTOR.id && t.speed < 0.05) continue;
                var claim = TruckClaim(t);
                if (claim == null) continue;
                bool inside = false;
                foreach (var c in claim) if (MathUtil.BoxGap(c, body) < 0) { inside = true; break; }
                if (inside) continue; // already in its way: keep moving
                foreach (var c in claim)
                    foreach (var a in ahead)
                        if (MathUtil.BoxGap(c, a) < 0) return true;
            }
            return false;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Planning
        // -------------------------------------------------------------------------------------------------------------

        static TractorLeg LegOf(string kind, List<Vec2> path, bool reverse) => new TractorLeg { kind = kind, path = path, cum = MathUtil.Cumulative(path), reverse = reverse };

        /// <summary>Build the path for the next plan step from where the tractor is now.</summary>
        static TractorLeg BuildLeg(YardTractor y, TractorPlanStep step)
        {
            double R = TRACTOR.turnRadius;
            var front = y.pts[0];
            var rear = y.pts[1];
            switch (step)
            {
                case TractorBackOut bo:
                {
                    // rear axle reverses south out of the spot and curves to the -dir side, so the tractor ends on the strip facing `dir`
                    double x = rear.x;
                    var path = MathUtil.FilletPath(new List<Vec2> { rear, new Vec2(x, STRIP_Z), new Vec2(x - bo.dir * (R + 3.5), STRIP_Z) }, R);
                    return path.Count >= 2 ? LegOf("backOut", path, true) : null;
                }
                case TractorDriveTo dt:
                {
                    double tx = SpotX(dt.to);
                    double fz = SpotFrontZ(dt.to);
                    var pts = new List<Vec2> { front };
                    int h = StripHeading(y);
                    if (h != 0 && (tx - front.x) * h > 0 && Math.Abs(front.z - STRIP_Z) > 0.05)
                    {
                        // already driving along the strip, a little off its line: merge back gently ahead
                        pts.Add(new Vec2(front.x + h * Math.Min(4, Math.Abs(tx - front.x) / 2), STRIP_Z));
                    }
                    else if (Math.Abs(front.z - STRIP_Z) > 0.5) pts.Add(new Vec2(front.x, STRIP_Z));
                    pts.Add(new Vec2(tx, STRIP_Z));
                    pts.Add(new Vec2(tx, fz));
                    var path = MathUtil.FilletPath(pts, R);
                    return path.Count >= 2 ? LegOf("driveTo", path, false) : null;
                }
                case TractorBackOff boff:
                {
                    var (path, used) = TrailBack(y, boff.metres);
                    if (used >= 0) y.trail = y.trail.GetRange(0, used);
                    return LegOf("backOff", path, true);
                }
                case TractorEscape esc:
                {
                    // worked out a moment ago from where it stands (PlanEscape); drop the trail it reverses over
                    if (esc.reverse) y.trail = new List<Vec2>();
                    return esc.path.Count >= 2 ? LegOf("escape", esc.path, esc.reverse) : null;
                }
            }
            return null;
        }

        /// <summary>
        /// Path for reversing `metres` the way it came, rear axle leading, and the index of the oldest trail point used
        /// (-1 without a trail). With no trail (it has only just moved off) the path goes straight back.
        /// </summary>
        static (List<Vec2> path, int used) TrailBack(YardTractor y, double metres)
        {
            var front = y.pts[0];
            var rear = y.pts[1];
            var back = new List<Vec2> { rear };
            double fromFront = 0;
            int used = -1;
            var prev = front;
            for (int i = y.trail.Count - 1; i >= 0; i--)
            {
                var p = y.trail[i];
                fromFront += MathUtil.Dist(p, prev);
                prev = p;
                if (fromFront <= TRACTOR.wheelbase + 0.3) continue;
                back.Add(p);
                used = i;
                if (fromFront > TRACTOR.wheelbase + metres) break;
            }
            if (back.Count < 2)
            {
                var d = MathUtil.Norm(MathUtil.Sub(rear, front));
                back.Add(new Vec2(rear.x + d.x * metres, rear.z + d.z * metres));
                used = -1;
            }
            return (back, used);
        }

        /// <summary>Which way along the strip it is facing (+1 east, -1 west), or 0 when it is not on the strip.</summary>
        static int StripHeading(YardTractor y)
        {
            var f = y.pts[0];
            var r = y.pts[1];
            if (Math.Abs(f.z - STRIP_Z) > 1.2 || Math.Abs(r.z - STRIP_Z) > 1.2) return 0;
            return f.x >= r.x ? 1 : -1;
        }

        /// <summary>The first spot far enough ahead along the strip to turn into.</summary>
        static string SpotAhead(double x, int h)
        {
            double room = TRACTOR.turnRadius + 1;
            var spots = new List<Gap>();
            foreach (var g in GAPS) spots.Add(new Gap { id = g.id, x = g.x });
            spots.Add(new Gap { id = "bay", x = BAY_X });
            spots = spots.Filter(g => (g.x - x) * h >= room);
            spots.StableSort((a, b) => (a.x - b.x) * h);
            return spots.Count > 0 ? spots[0].id : null;
        }

        /// <summary>
        /// Plan a trip from wherever the tractor is to `to`. Parked, it backs out first. Moving, it never turns on the
        /// spot: a leg already turning into a spot (or reversing) is finished first.
        /// </summary>
        static void PlanTrip(YardTractor y, string to)
        {
            y.dest = to;
            int dir = SpotX(to) >= y.pts[0].x ? 1 : -1;
            if (y.at != null)
            {
                y.plan = new List<TractorPlanStep> { new TractorBackOut { dir = dir }, new TractorDriveTo { to = to } };
                y.leg = null;
                y.s = 0;
                return;
            }
            var leg = y.leg;
            // nose already dipping off the strip towards a spot: a fresh leg from there would swing the tail into a docked truck
            bool turningIn = leg != null && !leg.reverse && y.pts[0].z < STRIP_Z - 0.5;
            if (leg != null && (leg.reverse || StripHeading(y) == 0 || turningIn))
            {
                // finish this leg (reversing, or already turning into a spot), then go
                y.plan = leg.reverse
                    ? new List<TractorPlanStep> { new TractorDriveTo { to = to } }
                    : new List<TractorPlanStep> { new TractorBackOut { dir = dir }, new TractorDriveTo { to = to } };
                return;
            }
            y.plan = new List<TractorPlanStep> { new TractorDriveTo { to = to } };
            y.leg = null;
            y.s = 0;
        }

        /// <summary>Start the next planned leg; a destination behind it means turning round in a gap ahead first.</summary>
        static void StartLeg(YardTractor y)
        {
            var step = y.plan.Shift();
            var next = y.plan.At(0);
            if (step is TractorDriveTo dt && y.at == null)
            {
                int h = StripHeading(y);
                if (h == 0 && y.pts[0].z < y.pts[1].z - 0.5)
                {
                    // nose towards the building, off the strip (it pulled back into a gap to let a truck by): back out first
                    y.plan.Insert(0, step);
                    step = new TractorBackOut { dir = SpotX(dt.to) >= y.pts[1].x ? 1 : -1 };
                }
                else if (h != 0 && (SpotX(dt.to) - y.pts[0].x) * h < TRACTOR.turnRadius + 1)
                {
                    string turn = SpotAhead(y.pts[0].x, h);
                    if (turn != null)
                    {
                        y.plan.InsertRange(0, new TractorPlanStep[] { new TractorBackOut { dir = h == 1 ? -1 : 1 }, step });
                        step = new TractorDriveTo { to = turn };
                    }
                }
            }
            else if (step is TractorBackOut && next is TractorDriveTo nd)
            {
                // face the way the next leg goes
                step = new TractorBackOut { dir = SpotX(nd.to) >= y.pts[1].x ? 1 : -1 };
            }
            y.leg = BuildLeg(y, step);
            y.s = 0;
            if (y.leg != null) y.at = null;
            else if (y.plan.Count == 0) Arrive(y);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Jobs
        // -------------------------------------------------------------------------------------------------------------

        sealed class Job
        {
            public Truck truck;
            public string dockId;
            public string gap;
            /// <summary>Sim seconds until it starts reversing (0 once it has) and until it is on the dock.</summary>
            public double start;
            public double end;
            /// <summary>Stretch of the strip (x from…to) the truck sweeps while it reverses.</summary>
            public double sweep0;
            public double sweep1;
        }

        /// <summary>Rough length of the reverse onto a dock (m).</summary>
        const double REVERSE_LENGTH = 22;

        /// <summary>Trucks on their way onto a dock, soonest first, with the gap YT-1 should use for each.</summary>
        static List<Job> Jobs(GameState s)
        {
            var o = new List<Job>();
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!t.spawned || t.assignedDock == null || t.motion == null) continue;
                if (t.status != TruckStatus.movingToDock && t.status != TruckStatus.docking) continue;
                // a hub's inbound doors are in the north wall, behind the building: YT-1 works the yard in front of it
                if (DockSideOf(t.assignedDock) == DockSide.north) continue;
                int di = int.Parse(t.assignedDock.Substring(1), System.Globalization.CultureInfo.InvariantCulture) - 1;
                if (di < 0 || di >= DOCK_XS.Length) continue;
                double dx = DOCK_XS[di];
                var m = t.motion;
                double remaining = m.cum[m.cum.Count - 1] - m.s;
                // approach side: where the rear axle starts its reverse (the reverse path's start), or where the front stops at the end of the approach
                var @ref = t.status == TruckStatus.docking ? m.path[0] : m.path[m.path.Count - 1];
                string gap = AssistGap(t.assignedDock, @ref.x < dx ? Approach.west : Approach.east);
                double start = t.status == TruckStatus.docking ? 0 : remaining / (TRUCK.yardSpeed * 0.75);
                double end = t.status == TruckStatus.docking ? remaining / TRUCK.reverseSpeed : start + REVERSE_LENGTH / TRUCK.reverseSpeed;
                double fx = t.status == TruckStatus.docking ? t.pts[0].x : @ref.x;
                o.Add(new Job { truck = t, dockId = t.assignedDock, gap = gap, start = start, end = end, sweep0 = Math.Min(dx, fx) - 3, sweep1 = Math.Max(dx, fx) + 3 });
            }
            o.StableSort((a, b) => a.start - b.start);
            return o;
        }

        /// <summary>Rough sim seconds for YT-1 to get to a spot from where it is.</summary>
        static double TravelTime(YardTractor y, string spot)
        {
            if (y.at == spot) return 0;
            double dx = Math.Abs(SpotX(spot) - y.pts[0].x);
            return (y.at != null ? 7 : 1.5) + dx / (TRACTOR.speed * 0.85) + 4;
        }

        /// <summary>Seconds the way along the strip to `spot` stays shut by trucks reversing across it, or 0.</summary>
        static double RouteBlockedFor(YardTractor y, string spot, List<Job> list, Job except = null)
        {
            double x0 = y.pts[0].x;
            double x1 = SpotX(spot);
            double lo = Math.Min(x0, x1);
            double hi = Math.Max(x0, x1);
            double eta = TravelTime(y, spot);
            double wait = 0;
            foreach (var j in list)
            {
                if (j == except && j.start > eta + 3) continue; // gets past before that truck starts backing up
                bool crosses = j.sweep0 < hi && j.sweep1 > lo;
                if (!crosses) continue;
                if (j.start < eta + 3) wait = Math.Max(wait, j.end);
            }
            return wait;
        }

        /// <summary>Is a truck in the yard (or on the road to it) still waiting for, or heading for, a dock?</summary>
        static bool YardBusy(GameState s)
        {
            foreach (var t in s.trucks.ValuesInPlace) if (t.spawned && NeedsDock(t.status)) return true;
            return false;
        }

        /// <summary>
        /// Where to wait for the next truck: beside the dock most likely to take it (the one it is booked for, else for an
        /// outbound truck the free door its order is staged at, else the lowest-numbered free dock, else the dock closest to
        /// finishing), on the side away from its approach.
        /// </summary>
        static (string dockId, string gap)? WaitingGap(SimContext ctx)
        {
            var s = ctx.s;
            var docks = s.docks.Values.Filter(d => d.status != DockStatus.offline && d.side != DockSide.north);
            docks.StableSort((a, b) => a.number - b.number);
            if (docks.Count == 0) return null;
            // (at a hub the deliveries go round to the north wall, out of YT-1's reach: only the orders' trucks count here)
            bool hub = s.docks.Some(d => d.side == DockSide.north);
            var resting = s.trucks.Values.Filter(t => t.spawned && t.motion == null && (t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued) && (!hub || t.direction == TruckDirection.outbound));
            resting.StableSort((a, b) =>
            {
                double c = (b.assignedDock != null ? 1 : 0) - (a.assignedDock != null ? 1 : 0);
                return c != 0 ? c : a.statusSince - b.statusSince;
            });
            var next = resting.At(0);
            bool Fits(Dock d) => next == null || d.mode == DockMode.any || (d.mode == DockMode.inbound ? next.direction == TruckDirection.inbound : next.direction == TruckDirection.outbound);
            Dock dock = next?.assignedDock != null ? s.docks[next.assignedDock] : null;
            // an outbound truck takes the door its order is staged at when that one is free (DockSystem.YardAutopilot, 2.10)
            if (dock == null && next != null && next.direction == TruckDirection.outbound && !string.IsNullOrEmpty(next.shipmentId))
            {
                var sh = s.shipments[next.shipmentId];
                var staged = sh != null && !string.IsNullOrEmpty(sh.plannedDock) ? s.docks[sh.plannedDock] : null;
                if (staged != null && docks.Contains(staged) && staged.truckId == null && staged.status == DockStatus.available && Fits(staged)) dock = staged;
            }
            dock ??= docks.FindFirst(d => d.truckId == null && d.status == DockStatus.available && Fits(d));
            if (dock == null)
            {
                double best = -1;
                foreach (var d in docks)
                {
                    var t = d.truckId != null ? s.trucks[d.truckId] : null;
                    double p = t != null ? TruckSystem.TruckProgress(s, t) : 0;
                    if (Fits(d) && p > best)
                    {
                        best = p;
                        dock = d;
                    }
                }
            }
            if (dock == null) return null;
            if (dock.number - 1 < 0 || dock.number - 1 >= DOCK_XS.Length) return null;
            double dx = DOCK_XS[dock.number - 1];
            var spec = Vehicles.TRUCK_SPECS[next?.kind ?? TruckKind.box];
            var approach = next != null && next.stall != null && next.status == TruckStatus.queued
                ? TruckRoutes.StallToDock(spec, next.stall.Value, next.pts[0], dx).approach
                : TruckRoutes.GateToDock(spec, new Vec2(LANES.spine.north, LANES.gateZ), dx).approach;
            return (dock.id, AssistGap(dock.id, approach));
        }

        static void ChooseJob(SimContext ctx, YardTractor y)
        {
            var s = ctx.s;
            var list = Jobs(s);
            bool busy = list.Count > 0 || YardBusy(s);
            if (busy) y.quietSince = s.time;
            // jobs it can still reach before the truck is on the dock (without crossing a truck that is backing up)
            var useful = list.Filter(j => InGaps(j.dockId, y.at ?? "") || (TravelTime(y, j.gap) < j.end - 2 && RouteBlockedFor(y, j.gap, list, j) == 0));
            // beside a dock a truck is coming to: stay (moving now could cross its path)
            var here = useful.FindFirst(j => y.at != null && InGaps(j.dockId, y.at));
            // on the way to help: carry on
            var going = useful.FindFirst(j => y.dest != null && InGaps(j.dockId, y.dest));
            var job = here ?? going ?? useful.At(0);
            if (job != null)
            {
                y.dockId = job.dockId;
                y.truckId = job.truck.id;
                y.manual = false;
                if (job != here && job != going) PlanTrip(y, job.gap);
                return;
            }
            y.truckId = null;
            if (y.manual) return;
            if (busy)
            {
                // trucks on their way, nothing to do yet: wait by the dock the next one will probably use
                var next = list.Count > 0 ? (list[0].dockId, list[0].gap) : WaitingGap(ctx);
                if (next == null || y.at == next.Value.gap || y.dest == next.Value.gap) return;
                // already beside that dock on its other side, with nothing moving yet: good enough
                if (list.Count == 0 && y.at != null && InGaps(next.Value.dockId, y.at)) return;
                // parked, and the way there is shut by a truck backing up: wait where it is
                if (y.at != null && RouteBlockedFor(y, next.Value.gap, list) > 0) return;
                y.dockId = null;
                PlanTrip(y, next.Value.gap);
                return;
            }
            // quiet for a while: go home
            if (s.time - y.quietSince > TRACTOR.quietBeforeBay && y.at != "bay" && y.dest != "bay")
            {
                y.dockId = null;
                PlanTrip(y, "bay");
            }
        }

        /// <summary>Player order: go and stand beside this dock.</summary>
        public static bool SendTractorTo(GameState s, string dockId)
        {
            var y = s.yard?.tractor;
            if (y == null || s.docks[dockId] == null) return false;
            var (west, east) = DockGaps(dockId);
            double fx = y.pts[0].x;
            string gap = Math.Abs(SpotX(west) - fx) <= Math.Abs(SpotX(east) - fx) ? west : east;
            y.manual = true;
            y.dockId = dockId;
            y.quietSince = s.time;
            if (y.at != gap && y.dest != gap) PlanTrip(y, gap);
            return true;
        }

        /// <summary>Player order: back to the bay, and wait there until a truck needs it.</summary>
        public static bool ReturnTractor(GameState s)
        {
            var y = s.yard?.tractor;
            if (y == null) return false;
            y.manual = true;
            y.dockId = null;
            y.truckId = null;
            y.quietSince = -1e9;
            if (y.at != "bay" && y.dest != "bay") PlanTrip(y, "bay");
            return true;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Driving
        // -------------------------------------------------------------------------------------------------------------

        static void Drive(SimContext ctx, YardTractor y, List<Truck> trucks)
        {
            var s = ctx.s;
            double dt = ctx.dt;
            var leg = y.leg;
            double total = leg.cum[leg.cum.Count - 1];
            double remaining = Math.Max(0, total - y.s);
            bool ghost = s.time < y.ghostUntil;
            double lookahead = Math.Min(12, (y.speed * y.speed) / (2 * TRACTOR.decel) + 7.5);
            var bodies = ghost ? new List<BodyAhead>() : BodiesAhead(y, lookahead);
            bool yieldNow = !ghost && MustYield(y, trucks, bodies);
            double obstacle = ghost ? double.PositiveInfinity : ObstacleAhead(y, trucks, bodies);
            double vmax = leg.reverse ? TRACTOR.reverseSpeed : TRACTOR.speed;
            double endStop = Math.Sqrt(2 * TRACTOR.decel * remaining) + 0.3;
            double obsStop = double.IsPositiveInfinity(obstacle) ? double.PositiveInfinity : Math.Sqrt(2 * TRACTOR.decel * Math.Max(0, obstacle - 0.6));
            if (!leg.reverse)
            {
                double turn = MathUtil.TurnAhead(leg.path, leg.cum, y.s, 5);
                vmax = Math.Min(vmax, TRACTOR.speed - (TRACTOR.speed - 2.2) * MathUtil.Clamp(turn / (Math.PI / 2), 0, 1));
            }
            vmax = Math.Min(vmax, Math.Min(endStop, obsStop));
            if (yieldNow) vmax = 0;
            if (y.speed < vmax) y.speed = Math.Min(vmax, y.speed + TRACTOR.accel * dt);
            else y.speed = Math.Max(vmax, y.speed - TRACTOR.decel * 1.6 * dt);
            bool stuck = (yieldNow || obsStop < 0.2) && remaining > 0.3;
            if (stuck)
            {
                y.blockedFor += dt;
                y.status = TractorStatus.yielding;
                if (y.blockedFor > 30)
                {
                    // last-resort deadlock breaker, as for trucks (it normally backs off long before)
                    y.ghostUntil = s.time + 4;
                    y.blockedFor = 0;
                }
            }
            else y.blockedFor = 0;
            double ds = Math.Min(y.speed * dt, remaining);
            y.s += ds;
            var smp = MathUtil.SampleAt(leg.path, leg.cum, y.s);
            if (!leg.reverse)
            {
                y.pts[0] = smp.p;
                y.pts[1] = MathUtil.DragFollower(y.pts[0], y.pts[1], TRACTOR.wheelbase, smp.t, 0.9, ds);
            }
            else
            {
                y.pts[1] = smp.p;
                y.pts[0] = MathUtil.DragFollower(y.pts[1], y.pts[0], TRACTOR.wheelbase, smp.t, 0.9, ds);
            }
            if (ds > 0.01 && !leg.reverse)
            {
                bool hasLast = y.trail.Count > 0;
                if (!hasLast || MathUtil.Dist(y.trail[y.trail.Count - 1], y.pts[0]) > 0.5)
                {
                    y.trail.Add(y.pts[0]);
                    if (y.trail.Count > 40) y.trail.RemoveAt(0);
                }
            }
            if (y.s >= total - 1e-3)
            {
                y.leg = null;
                y.s = 0;
                y.speed = leg.reverse ? 0 : y.speed;
                if (y.plan.Count == 0) Arrive(y);
            }
        }

        static void Arrive(YardTractor y)
        {
            y.speed = 0;
            y.at = y.dest;
            y.dest = null;
            if (y.at != null)
            {
                // settle exactly into the spot so assists and the bay are tidy
                var chain = ParkedChain(y.at);
                if (MathUtil.Dist(chain[0], y.pts[0]) < 1.2 && MathUtil.Dist(chain[1], y.pts[1]) < 1.6) y.pts = chain;
            }
            y.trail = new List<Vec2>();
        }

        /// <summary>How far it looks for a way out of a truck's path (m), and the room it leaves the truck.</summary>
        const double ESCAPE_REACH = 14;
        const double ESCAPE_CLEARANCE = 0.35;

        sealed class Way
        {
            public List<Vec2> path;
            public bool reverse;
        }

        /// <summary>
        /// Ways out of a truck's path while on the move: carry on along the current leg, or go back the way it came.
        /// </summary>
        static List<Way> WaysOut(YardTractor y)
        {
            var o = new List<Way>();
            var leg = y.leg;
            if (leg != null)
            {
                double total = leg.cum[leg.cum.Count - 1];
                if (total - y.s > 0.3) o.Add(new Way { path = MathUtil.SubPath(leg.path, leg.cum, y.s, total), reverse = leg.reverse });
            }
            if (leg != null && leg.reverse)
            {
                // nose first over the ground the rear axle has just covered; the front is a wheelbase ahead of it
                var covered = MathUtil.SubPath(leg.path, leg.cum, 0, y.s);
                covered.Reverse();
                var path = new List<Vec2> { y.pts[0] };
                double acc = 0;
                for (int i = 1; i < covered.Count; i++)
                {
                    acc += MathUtil.Dist(covered[i], covered[i - 1]);
                    if (acc > TRACTOR.wheelbase + 0.3) path.Add(covered[i]);
                }
                if (path.Count >= 2) o.Add(new Way { path = path, reverse = false });
            }
            else o.Add(new Way { path = TrailBack(y, ESCAPE_REACH).path, reverse = true });
            return o;
        }

        /// <summary>
        /// A truck is waiting for YT-1 to clear its way: take the shortest way out that gets clear of everything the truck
        /// will sweep, without touching another vehicle, leaving the yard or driving into another moving truck's area.
        /// Returns false when there is none (the old back-off is used then).
        /// </summary>
        static bool PlanEscape(YardTractor y, Truck held, List<Truck> trucks)
        {
            double half = Vehicles.TRUCK_SPECS[held.kind].width / 2;
            var swept = new List<Box>();
            swept.AddRange(MathUtil.ChainBoxes(TruckSystem.TruckBody(held), half));
            foreach (var st in TruckSystem.TruckSweep(held, 28)) swept.AddRange(MathUtil.ChainBoxes(st.body, half));
            bool Clear(Box box)
            {
                foreach (var b in swept) if (!(MathUtil.BoxGap(b, box) > ESCAPE_CLEARANCE)) return false;
                return true;
            }
            var now = TractorBox(y);
            // areas of other moving trucks it is not already in: it must not drive into them on the way out
            var claims = new List<List<Box>>();
            foreach (var t in trucks)
            {
                if (t == held) continue;
                var c = TruckClaim(t);
                if (c == null) continue;
                bool inside = false;
                foreach (var b in c) if (MathUtil.BoxGap(b, now) < 0) { inside = true; break; }
                if (!inside) claims.Add(c);
            }
            bool Allowed(BodyAhead b)
            {
                if (!InYard(b.f) || !InYard(b.r)) return false;
                foreach (var c in claims)
                    foreach (var k in c)
                        if (MathUtil.BoxGap(k, b.box) < 0) return false;
                return true;
            }
            Way bestWay = null;
            double bestEnd = double.PositiveInfinity;
            foreach (var way in WaysOut(y))
            {
                var leg = LegOf("escape", way.path, way.reverse);
                var bodies = BodiesAlong(y, leg, 0, ESCAPE_REACH);
                double contact = FirstContact(y, trucks, bodies);
                for (int i = 0; i < bodies.Count; i++)
                {
                    var b = bodies[i];
                    if (b.d > contact || !Allowed(b)) break;
                    if (!Clear(b.box)) continue;
                    // clear: go a step further if that is fine too, for a little room
                    var next = i + 1 < bodies.Count ? bodies[i + 1] : null;
                    double end = next != null && next.d <= contact && Allowed(next) ? next.d : b.d;
                    if (end < (bestWay != null ? bestEnd : double.PositiveInfinity))
                    {
                        bestWay = way;
                        bestEnd = end;
                    }
                    break;
                }
            }
            if (bestWay == null) return false;
            var bl = LegOf("escape", bestWay.path, bestWay.reverse);
            y.plan = new List<TractorPlanStep> { new TractorEscape { path = MathUtil.SubPath(bl.path, bl.cum, 0, bestEnd), reverse = bestWay.reverse } };
            if (y.dest != null) y.plan.Add(new TractorDriveTo { to = y.dest });
            y.leg = null;
            y.s = 0;
            return true;
        }

        /// <summary>Parked in a gap and in a truck's way: move to the next gap away from it.</summary>
        static string EscapeGap(YardTractor y, Truck t)
        {
            if (y.at == null || y.at == "bay") return null;
            int k = int.Parse(y.at.Substring(1), System.Globalization.CultureInfo.InvariantCulture);
            var lead = t.motion?.reverse == true ? t.pts[t.pts.Count - 1] : t.pts[0];
            int away = lead.x < SpotX(y.at) ? k + 1 : k - 1;
            int alt = away >= 0 && away < GAPS.Count ? away : k + (away < 0 ? 1 : -1);
            return $"G{alt}";
        }

        // -------------------------------------------------------------------------------------------------------------

        static bool Clearing(TractorPlanStep p) => p is TractorBackOff || p is TractorEscape;

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            double dt = ctx.dt;
            EnsureTractor(s);
            var y = s.yard.tractor;
            if (y == null) return;
            for (int i = 0; i < y.pts.Count; i++)
            {
                if (i < y.prevPts.Count) y.prevPts[i] = y.pts[i];
                else y.prevPts.Add(y.pts[i]);
            }
            var trucks = s.trucks.Values.Filter(t => t.spawned && t.pts.Count >= 2);
            // getting out of a truck's way (unless that has stalled too: then think again)
            bool legClearing = y.leg != null && (y.leg.kind == "backOff" || y.leg.kind == "escape");
            bool backingOff = (legClearing || y.plan.Any(Clearing)) && y.blockedFor < 3;

            if (s.tick % 15 == 0 && !backingOff) ChooseJob(ctx, y);

            // a truck held up by YT-1 for a moment: get out of its way
            if (!backingOff && (y.leg == null || y.status == TractorStatus.yielding || y.speed < 0.2))
            {
                var held = trucks.FindFirst(t => t.blockedBy == TRACTOR.id && t.blockedFor > 1.2);
                if (held != null && y.at == null)
                {
                    if (!PlanEscape(y, held, trucks))
                    {
                        y.plan = new List<TractorPlanStep> { new TractorBackOff { metres = 7 } };
                        if (y.dest != null) y.plan.Add(new TractorDriveTo { to = y.dest });
                        y.leg = null;
                        y.s = 0;
                    }
                }
                else if (held != null && y.at != null && y.leg == null)
                {
                    string gap = EscapeGap(y, held);
                    if (gap != null) PlanTrip(y, gap);
                }
            }

            // start the next leg
            if (y.leg == null && y.plan.Count > 0) StartLeg(y);
            if (y.leg != null) Drive(ctx, y, trucks);
            else y.speed = 0;

            // status for panels and labels
            var reversing = trucks.Filter(t => t.status == TruckStatus.docking && t.motion?.reverse == true && TractorAssisting(s, t.assignedDock));
            if (y.leg != null)
            {
                if (y.status != TractorStatus.yielding || y.blockedFor == 0) y.status = y.dest == "bay" ? TractorStatus.returning : TractorStatus.driving;
            }
            else if (y.at == "bay") y.status = TractorStatus.parked;
            else if (y.at != null)
            {
                y.status = reversing.Count > 0 ? TractorStatus.assisting : TractorStatus.waiting;
                if (reversing.Count > 0)
                {
                    y.dockId = reversing[0].assignedDock;
                    y.truckId = reversing[0].id;
                }
            }

            // count help given: trucks reversing onto a dock YT-1 stands beside
            foreach (var t in reversing)
            {
                y.savedToday += dt * (TRACTOR.assist - 1);
                if (!y.helped.Contains(t.id))
                {
                    y.helped.Add(t.id);
                    y.helpedToday++;
                    if (y.helped.Count > 30) y.helped.RemoveAt(0);
                }
            }
        }

        /// <summary>Is a point inside the yard area YT-1 may use (sanity check for tests).</summary>
        public static bool InYard(Vec2 p) => p.x > LANES.dock.x0 - 6 && p.x < LANES.spine.x - 3 && p.z > BUILDING.z1 - 1 && p.z < LANES.dock.z;
    }
}
