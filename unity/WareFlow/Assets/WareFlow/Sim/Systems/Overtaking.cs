using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Overtaking on the cross aisle (the original `systems/overtaking.ts`). A forklift standing still in a lane of the
    /// cross aisle (queueing, broken down, without a driver, or idle) used to hold up everyone behind it. Now the one
    /// behind pulls out into the oncoming lane, drives past and pulls back in: only when the oncoming lane is clear well
    /// ahead, nobody is about to come out of a side lane into it, and every junction box on the way can be had.
    /// </summary>
    public static class Overtaking
    {
        /// <summary>Sideways distance over which a forklift changes lane (it drives at most about 40° off the aisle).</summary>
        const double LANE_CHANGE = 2.0;
        /// <summary>Most forklifts passed in one go.</summary>
        const int MAX_LINE = 3;

        /// <summary>Which lane of the cross aisle a point is in: +1 the eastbound lane (nearer the docks), -1 the westbound one, 0 neither.</summary>
        static int LaneAt(double z)
        {
            double dz = z - INTERIOR.crossZ;
            if (Math.Abs(Math.Abs(dz) - FORKLIFT.laneOffset) > 0.35) return 0;
            return dz > 0 ? 1 : -1;
        }

        static int LaneOf(Forklift f) => LaneAt(f.z);

        /// <summary>
        /// Will this forklift stay where it is for a while (so passing it is worth it)? Queueing for a lane, broken down,
        /// without a driver, idle, holding a pallet for orders, or itself held up.
        /// </summary>
        static bool StaysPut(SimContext ctx, Forklift o)
        {
            if (o.speed > 0.05) return false;
            if (o.brokenUntil > ctx.s.time || !StaffSystem.Crewed(ctx.s, o) || o.steps.Count == 0) return true;
            string op = o.steps.At(o.stepIndex)?.op;
            return op == "acquire" || op == "hold" || (op == "drive" && o.blockedFor > 0.8);
        }

        /// <summary>The x-extent of a forklift's body along the aisle in direction `dir`: [rearmost, foremost] in dir·x.</summary>
        static (double rear, double front) Extent(Forklift o, double dir)
        {
            var (front, rear) = Junctions.BodyReach(o);
            double c = JsMath.Cos(o.heading);
            double a = (o.x + c * front) * dir;
            double b = (o.x - c * rear) * dir;
            double w = Math.Abs(JsMath.Sin(o.heading)) * 0.6;
            return (Math.Min(a, b) - w, Math.Max(a, b) + w);
        }

        /// <summary>
        /// Try to pass `o` (and any forklifts standing close in front of it in the same lane). On success the forklift's
        /// current drive is replaced by the pass and the junction boxes on it are taken. `path` is the current drive's
        /// path and `i` the index of the point it is heading for.
        /// </summary>
        public static bool TryOvertake(SimContext ctx, Forklift f, List<Vec2> path, int i, Forklift o, List<Forklift> all)
        {
            var s = ctx.s;
            var L = ctx.L;
            // the lane its route runs along from here (it may still be turning into it, coming out of a side lane)
            if (i < 0 || i >= path.Count) return false;
            var next = path[i];
            bool hasAfter = i + 1 < path.Count;
            var after = hasAfter ? path[i + 1] : default;
            int laneNext = LaneAt(next.z);
            int laneF = LaneOf(f);
            int lane = laneNext != 0 && hasAfter && LaneAt(after.z) == laneNext && Math.Abs(after.z - next.z) < 0.3 ? laneNext : laneF != 0 && laneNext == laneF ? laneF : 0;
            if (lane == 0 || LaneOf(o) != lane) return false;
            double dir = lane; // the eastbound lane is the one nearer the docks
            if (JsMath.Cos(f.heading) * dir < 0.3 || (o.x - f.x) * dir < 0.3) return false;
            if (!StaysPut(ctx, o)) return false;
            double zOwn = INTERIOR.crossZ + lane * FORKLIFT.laneOffset;
            double zOpp = INTERIOR.crossZ - lane * FORKLIFT.laneOffset;
            double fu = f.x * dir;

            // the line of forklifts standing in front
            var line = new List<Forklift> { o };
            double far = Extent(o, dir).front;
            for (bool added = true; added && line.Count < MAX_LINE;)
            {
                added = false;
                foreach (var g in all)
                {
                    if (g == f || line.Contains(g) || LaneOf(g) != lane) continue;
                    var (rear, front) = Extent(g, dir);
                    if (rear < far - 0.2 || rear > far + FORKLIFT.followGap + 0.8) continue;
                    if (!StaysPut(ctx, g)) return false; // one moving off just ahead: follow it instead
                    line.Add(g);
                    far = Math.Max(far, front);
                    added = true;
                }
            }
            if (far - fu > 16) return false;

            double uOut = fu + LANE_CHANGE;
            double uBack = Math.Max(far + 0.8, uOut + 0.3);
            // the planned route from here: how far it carries on along this lane, and where it turns off
            var rest = path.GetRange(i, path.Count - i);
            int j = 0;
            while (j < rest.Count && Math.Abs(rest[j].z - zOwn) < 0.3 && rest[j].x * dir >= fu - 0.6) j++;
            if (j == 0) return false;
            var lastInLane = rest[j - 1];
            var tail = new List<Vec2>();
            double uEnd;
            if (lastInLane.x * dir >= uBack + LANE_CHANGE + 0.3)
            {
                // pull back in past the line, then on as planned
                uEnd = uBack + LANE_CHANGE;
                tail.Add(new Vec2(uEnd * dir, zOwn));
                for (int q = 0; q < j; q++) if (rest[q].x * dir > uEnd + 0.05) tail.Add(rest[q]);
                for (int q = j; q < rest.Count; q++) tail.Add(rest[q]);
            }
            else if (j < rest.Count && lastInLane.x * dir >= uBack + 0.3)
            {
                // its turn off the aisle comes right after the line: it turns in from the oncoming lane
                uEnd = lastInLane.x * dir;
                tail.Add(new Vec2(lastInLane.x, zOpp));
                for (int q = j; q < rest.Count; q++) tail.Add(rest[q]);
            }
            else return false;
            var pass = new List<Vec2> { new Vec2(f.x, f.z), new Vec2(uOut * dir, zOpp), new Vec2(uBack * dir, zOpp) };
            pass.AddRange(tail);

            // the oncoming lane: clear along the pass, nobody coming the other way in time to meet it, and nobody about
            // to come out of a side lane onto it
            double reach = (uEnd - fu) * 1.2 + 8;
            foreach (var g in all)
            {
                if (g == f || line.Contains(g)) continue;
                double gu = g.x * dir;
                double dz = g.z - INTERIOR.crossZ;
                if (Math.Abs(g.z - zOpp) < 1.3 && gu > fu - 1.5 && gu < uEnd + 2) return false;
                if (Math.Abs(g.z - zOpp) < 0.6 && gu >= uEnd + 2 && gu < uEnd + reach && !(JsMath.Cos(g.heading) * dir > 0.5 && g.speed > 0.3)) return false;
                if (Math.Abs(dz) > 1.3 && Math.Abs(dz) < 6 && gu > fu - 2 && gu < uEnd + 6 && g.steps.At(g.stepIndex) is StepDrive && g.speed > 0.05 && JsMath.Sin(g.heading) * MathUtil.Sign(-dz) > 0.5) return false;
            }
            // every junction box on the way, taken now for the whole pass
            double len = 0;
            for (int k = 1; k < pass.Count; k++) len += MathUtil.Hypot(pass[k].x - pass[k - 1].x, pass[k].z - pass[k - 1].z);
            double along = Math.Min(len, uEnd - fu + 0.5);
            var boxes = Junctions.Passages(L, pass, along).Filter(p => p.dIn <= along);
            if (boxes.Count > 0 && Junctions.BoxBlocker(s, f, boxes, pass) != null) return false;
            Junctions.TakeBoxes(s, f, boxes);
            f.steps = new List<ForkliftStep>(f.steps);
            f.steps[f.stepIndex] = new StepDrive { path = pass };
            f.stepProgress = 1;
            f.blockedFor = 0;
            f.blockedBy = null;
            return true;
        }
    }
}
