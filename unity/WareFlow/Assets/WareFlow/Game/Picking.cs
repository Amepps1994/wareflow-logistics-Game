using System;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// What is under the pointer: a ray from the camera meets the yard (or the warehouse floor, inside the building), and
    /// the nearest truck, forklift, member of staff or dock door to that point on the plan is picked, within reach.
    /// No colliders: the simulation's own positions are the truth.
    /// </summary>
    public static class Picking
    {
        /// <summary>The point on the plan (x east, z south) a screen ray meets: the warehouse floor inside the building, the yard outside.</summary>
        public static Vec2? PlanPoint(Ray ray, SiteLayout L)
        {
            // try the floor first (inside the building), then the yard
            foreach (double h in new[] { FLOOR_Y, 0.0 })
            {
                if (Math.Abs(ray.direction.y) < 1e-5) return null;
                float t = ((float)h - ray.origin.y) / ray.direction.y;
                if (t <= 0) continue;
                var p = ray.origin + ray.direction * t;
                double x = p.x, z = -p.z;
                var b = L.building;
                bool inside = x > b.x0 && x < b.x1 && z > b.z0 && z < b.z1;
                if (h == FLOOR_Y ? inside : !inside) return new Vec2(x, z);
            }
            return null;
        }

        static double SegDist(Vec2 p, Vec2 a, Vec2 b)
        {
            double dx = b.x - a.x, dz = b.z - a.z;
            double len2 = dx * dx + dz * dz;
            double t = len2 > 1e-9 ? Math.Max(0, Math.Min(1, ((p.x - a.x) * dx + (p.z - a.z) * dz) / len2)) : 0;
            double cx = a.x + dx * t - p.x, cz = a.z + dz * t - p.z;
            return Math.Sqrt(cx * cx + cz * cz);
        }

        /// <summary>The nearest thing to pick at a plan point, or null.</summary>
        public static EntityRef Pick(GameState s, SiteLayout L, Vec2 p)
        {
            EntityRef best = null;
            double bd = double.PositiveInfinity;
            void Offer(EntityKind kind, string id, double d, double reach)
            {
                if (d <= reach && d < bd)
                {
                    bd = d;
                    best = new EntityRef(kind, id);
                }
            }
            foreach (var f in s.forklifts.ValuesInPlace) Offer(EntityKind.forklift, f.id, MathUtil.Hypot(f.x - p.x, f.z - p.z), 1.8);
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!t.spawned || t.pts.Count == 0 || t.status == TruckStatus.inTransit || t.status == TruckStatus.completed) continue;
                double d = MathUtil.Hypot(t.pts[0].x - p.x, t.pts[0].z - p.z);
                for (int i = 1; i < t.pts.Count; i++) d = Math.Min(d, SegDist(p, t.pts[i - 1], t.pts[i]));
                Offer(EntityKind.truck, t.id, d, 2.2);
            }
            // the yard tractor (YT-1), along its axles
            var yt = s.yard?.tractor;
            if (yt != null && yt.pts.Count >= 2) Offer(EntityKind.tractor, yt.id, SegDist(p, yt.pts[0], yt.pts[1]), 1.8);
            foreach (var m in s.staff.ValuesInPlace)
            {
                if (m.status == StaffStatus.offsite) continue;
                Offer(EntityKind.staff, m.id, MathUtil.Hypot(m.x - p.x, m.z - p.z), 0.9);
            }
            if (best != null) return best;
            foreach (var d in L.docks) Offer(EntityKind.dock, d.id, MathUtil.Hypot(d.x - p.x, d.wallZ - p.z), 3.5);
            return best;
        }
    }
}
