using System;
using System.Collections.Generic;

namespace WareFlow.Sim
{
    /// <summary>Geometry helpers (the original `utils/math.ts`), free of any engine type.</summary>
    public static class MathUtil
    {
        public const double TAU = Math.PI * 2;

        public static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
        public static double Lerp(double a, double b, double t) => a + (b - a) * t;

        public static double Smoothstep(double e0, double e1, double x)
        {
            double t = Clamp((x - e0) / (e1 - e0), 0, 1);
            return t * t * (3 - 2 * t);
        }

        /// <summary>JavaScript's `Math.hypot(a, b)`, computed as V8 does (JsMath).</summary>
        public static double Hypot(double a, double b) => JsMath.Hypot(a, b);

        public static double Dist(Vec2 a, Vec2 b) => Hypot(a.x - b.x, a.z - b.z);
        public static double Dist2(Vec2 a, Vec2 b) => (a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z);
        public static Vec2 V2(double x, double z) => new Vec2(x, z);
        public static Vec2 Add(Vec2 a, Vec2 b) => new Vec2(a.x + b.x, a.z + b.z);
        public static Vec2 Sub(Vec2 a, Vec2 b) => new Vec2(a.x - b.x, a.z - b.z);
        public static Vec2 Scale(Vec2 a, double s) => new Vec2(a.x * s, a.z * s);
        public static double Len(Vec2 a) => Hypot(a.x, a.z);

        public static Vec2 Norm(Vec2 a)
        {
            double l = Hypot(a.x, a.z);
            return l > 1e-9 ? new Vec2(a.x / l, a.z / l) : new Vec2(1, 0);
        }

        public static double Dot(Vec2 a, Vec2 b) => a.x * b.x + a.z * b.z;

        /// <summary>Direction vector for a heading (0 = +x/east, π/2 = +z/south).</summary>
        public static Vec2 Dir(double heading) => new Vec2(JsMath.Cos(heading), JsMath.Sin(heading));

        public static double HeadingOf(Vec2 v) => JsMath.Atan2(v.z, v.x);

        /// <summary>JavaScript's `%` on doubles: the remainder keeps the dividend's sign (C#'s `%` does the same).</summary>
        public static double Mod(double a, double b) => a % b;

        /// <summary>Wrap an angle to (-π, π].</summary>
        public static double WrapAngle(double a)
        {
            double r = a % TAU;
            if (r <= -Math.PI) r += TAU;
            else if (r > Math.PI) r -= TAU;
            return r;
        }

        public static double AngleDiff(double from, double to) => WrapAngle(to - from);

        /// <summary>Rotate `from` towards `to` by at most `maxStep` radians.</summary>
        public static double ApproachAngle(double from, double to, double maxStep)
        {
            double d = AngleDiff(from, to);
            if (Math.Abs(d) <= maxStep) return to;
            return WrapAngle(from + Math.Sign(d) * maxStep);
        }

        public static double LerpAngle(double a, double b, double t) => a + AngleDiff(a, b) * t;

        /// <summary>Exponential smoothing factor for frame-rate independent damping.</summary>
        public static double Damp(double lambda, double dt) => 1 - JsMath.Exp(-lambda * dt);

        /// <summary>Cumulative arc lengths of a polyline.</summary>
        public static List<double> Cumulative(List<Vec2> path)
        {
            var o = new List<double>(path.Count) { 0 };
            for (int i = 1; i < path.Count; i++) o.Add(o[i - 1] + Dist(path[i - 1], path[i]));
            return o;
        }

        public struct Sample
        {
            public Vec2 p;
            public Vec2 t;
            public int i;
        }

        /// <summary>Point and tangent at arc length `s` along a polyline.</summary>
        public static Sample SampleAt(List<Vec2> path, List<double> cum, double s)
        {
            double total = cum[cum.Count - 1];
            if (path.Count < 2) return new Sample { p = path[0], t = new Vec2(1, 0), i = 0 };
            double ss = Clamp(s, 0, total);
            int lo = 0;
            int hi = cum.Count - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (cum[mid] <= ss) lo = mid;
                else hi = mid;
            }
            Vec2 a = path[lo];
            Vec2 b = path[hi];
            double segLen = cum[hi] - cum[lo];
            if (segLen == 0) segLen = 1e-6;
            double t = (ss - cum[lo]) / segLen;
            return new Sample { p = new Vec2(Lerp(a.x, b.x, t), Lerp(a.z, b.z, t)), t = Norm(Sub(b, a)), i = lo };
        }

        /// <summary>The stretch of a polyline between arc lengths `from` and `to` (ends interpolated).</summary>
        public static List<Vec2> SubPath(List<Vec2> path, List<double> cum, double from, double to)
        {
            double total = cum.Count > 0 ? cum[cum.Count - 1] : 0;
            double a = Clamp(from, 0, total);
            double b = Clamp(to, a, total);
            var o = new List<Vec2> { SampleAt(path, cum, a).p };
            for (int i = 0; i < path.Count; i++)
                if (cum[i] > a + 1e-6 && cum[i] < b - 1e-6) o.Add(path[i]);
            o.Add(SampleAt(path, cum, b).p);
            return o;
        }

        /// <summary>Curvature-ish measure: turning angle within the next `ahead` metres.</summary>
        public static double TurnAhead(List<Vec2> path, List<double> cum, double s, double ahead)
        {
            Vec2 a = SampleAt(path, cum, s).t;
            Vec2 b = SampleAt(path, cum, s + ahead).t;
            return Math.Abs(AngleDiff(HeadingOf(a), HeadingOf(b)));
        }

        /// <summary>Cubic Bézier sampled into a polyline.</summary>
        public static List<Vec2> Bezier(Vec2 p0, Vec2 p1, Vec2 p2, Vec2 p3, int segments = 20)
        {
            var o = new List<Vec2>(segments + 1);
            for (int i = 0; i <= segments; i++)
            {
                double t = (double)i / segments;
                double u = 1 - t;
                o.Add(new Vec2(
                    u * u * u * p0.x + 3 * u * u * t * p1.x + 3 * u * t * t * p2.x + t * t * t * p3.x,
                    u * u * u * p0.z + 3 * u * u * t * p1.z + 3 * u * t * t * p2.z + t * t * t * p3.z));
            }
            return o;
        }

        /// <summary>
        /// Round the corners of a polyline with circular-ish fillets (quadratic Bézier through each corner).
        /// `radius` is the distance trimmed from each side of a corner.
        /// </summary>
        public static List<Vec2> FilletPath(List<Vec2> points, double radius, int segments = 6)
        {
            if (points.Count < 3) return new List<Vec2>(points);
            var o = new List<Vec2> { points[0] };
            for (int i = 1; i < points.Count - 1; i++)
            {
                Vec2 prev = points[i - 1];
                Vec2 cur = points[i];
                Vec2 next = points[i + 1];
                double dIn = Dist(prev, cur);
                double dOut = Dist(cur, next);
                double r = Math.Min(radius, Math.Min(dIn * 0.5, dOut * 0.5));
                Vec2 a = Sub(cur, Scale(Norm(Sub(cur, prev)), r));
                Vec2 b = Add(cur, Scale(Norm(Sub(next, cur)), r));
                double turn = Math.Abs(AngleDiff(HeadingOf(Sub(cur, prev)), HeadingOf(Sub(next, cur))));
                if (r < 0.05 || turn < 0.02)
                {
                    o.Add(cur);
                    continue;
                }
                for (int k = 0; k <= segments; k++)
                {
                    double t = (double)k / segments;
                    double u = 1 - t;
                    o.Add(new Vec2(u * u * a.x + 2 * u * t * cur.x + t * t * b.x, u * u * a.z + 2 * u * t * cur.z + t * t * b.z));
                }
            }
            o.Add(points[points.Count - 1]);
            // drop near-duplicate points
            var kept = new List<Vec2>(o.Count);
            for (int i = 0; i < o.Count; i++)
                if (i == 0 || Dist(o[i], o[i - 1]) > 0.02) kept.Add(o[i]);
            return kept;
        }

        /// <summary>Distance from point p to segment ab.</summary>
        public static double PointSegDist(Vec2 p, Vec2 a, Vec2 b)
        {
            Vec2 ab = Sub(b, a);
            double l2 = ab.x * ab.x + ab.z * ab.z;
            double t = l2 > 0 ? Clamp(Dot(Sub(p, a), ab) / l2, 0, 1) : 0;
            return Dist(p, new Vec2(a.x + ab.x * t, a.z + ab.z * t));
        }

        /// <summary>Minimum distance between segments ab and cd.</summary>
        public static double SegSegDist(Vec2 a, Vec2 b, Vec2 c, Vec2 d) =>
            Math.Min(Math.Min(PointSegDist(a, c, d), PointSegDist(b, c, d)), Math.Min(PointSegDist(c, a, b), PointSegDist(d, a, b)));

        /// <summary>An oriented rectangle: centre, unit axis along its length, half length and half width.</summary>
        public struct Box
        {
            public Vec2 c;
            public Vec2 u;
            public double hl;
            public double hw;
        }

        /// <summary>Rectangles covering a vehicle outline given as a chain of points (bumper to bumper), `hw` either side.</summary>
        public static List<Box> ChainBoxes(List<Vec2> chain, double hw)
        {
            var o = new List<Box>(Math.Max(0, chain.Count - 1));
            for (int i = 1; i < chain.Count; i++)
            {
                Vec2 a = chain[i - 1];
                Vec2 b = chain[i];
                double dx = a.x - b.x;
                double dz = a.z - b.z;
                double l = Hypot(dx, dz);
                if (l == 0) l = 1e-6;
                o.Add(new Box { c = new Vec2((a.x + b.x) / 2, (a.z + b.z) / 2), u = new Vec2(dx / l, dz / l), hl = l / 2, hw = hw });
            }
            return o;
        }

        /// <summary>A rectangle `length` long whose front edge is at `front`, facing `u`.</summary>
        public static Box BoxBehind(Vec2 front, Vec2 u, double length, double hw) =>
            new Box { c = new Vec2(front.x - (u.x * length) / 2, front.z - (u.z * length) / 2), u = u, hl = length / 2, hw = hw };

        static double BoxRadius(in Box b, Vec2 ax) =>
            Math.Abs(b.u.x * ax.x + b.u.z * ax.z) * b.hl + Math.Abs(-b.u.z * ax.x + b.u.x * ax.z) * b.hw;

        /// <summary>
        /// Clearance between two rectangles along their best separating axis: positive when apart (a lower bound on
        /// the true gap), negative when they overlap.
        /// </summary>
        public static double BoxGap(in Box a, in Box b)
        {
            double dx = b.c.x - a.c.x;
            double dz = b.c.z - a.c.z;
            double best = double.NegativeInfinity;
            Span<Vec2> axes = stackalloc Vec2[4];
            axes[0] = a.u;
            axes[1] = new Vec2(-a.u.z, a.u.x);
            axes[2] = b.u;
            axes[3] = new Vec2(-b.u.z, b.u.x);
            for (int i = 0; i < 4; i++)
            {
                Vec2 ax = axes[i];
                double sep = Math.Abs(dx * ax.x + dz * ax.z) - BoxRadius(a, ax) - BoxRadius(b, ax);
                if (sep > best) best = sep;
            }
            return best;
        }

        /// <summary>
        /// Drag `follower` behind `leader` at distance `len` (a tractrix). `leaderDir` is the leader's direction of
        /// travel; `kappa` adds alignment beyond the plain tractrix so trailers and axles straighten out a little faster
        /// than physics would.
        /// </summary>
        public static Vec2 DragFollower(Vec2 leader, Vec2 follower, double len, Vec2 leaderDir, double kappa, double ds)
        {
            double ux = follower.x - leader.x;
            double uz = follower.z - leader.z;
            double d = Hypot(ux, uz);
            if (d == 0) d = 1e-6;
            ux /= d;
            uz /= d;
            double k = 1 - JsMath.Exp((-kappa * ds) / len);
            ux += (-leaderDir.x - ux) * k;
            uz += (-leaderDir.z - uz) * k;
            double l = Hypot(ux, uz);
            if (l == 0) l = 1e-6;
            return new Vec2(leader.x + (ux / l) * len, leader.z + (uz / l) * len);
        }

        /// <summary>JavaScript's `Math.sign`.</summary>
        public static double Sign(double v) => v > 0 ? 1 : v < 0 ? -1 : 0;

        /// <summary>JavaScript's `Math.round`: halves round up (towards +∞), unlike C#'s banker's rounding.</summary>
        public static double Round(double v) => JsMath.Round(v);

        public static double Floor(double v) => Math.Floor(v);
        public static double Ceil(double v) => Math.Ceiling(v);
        public static double Trunc(double v) => Math.Truncate(v);
        public static int FloorInt(double v) => (int)Math.Floor(v);
        public static int RoundInt(double v) => (int)JsMath.Round(v);
        public static int CeilInt(double v) => (int)Math.Ceiling(v);
    }
}
