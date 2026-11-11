using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>What a pick found: a thing, or the open floor inside the warehouse or the yard outside, and where the ray met it.</summary>
    public sealed class PickResult
    {
        /// <summary>The thing under the pointer, or null for the floor, the yard or nothing.</summary>
        public EntityRef entity;
        /// <summary>"floor" inside the warehouse, "ground" outside (entity null), or null.</summary>
        public string surface;
        /// <summary>The plan point (x east, y up, z south) where the ray met what was picked.</summary>
        public double x, y, z;
        public bool hasPoint;
    }

    /// <summary>
    /// What is under the pointer (the original render/picking.ts and layers/picks.ts). A ray from the camera is tested
    /// against invisible boxes that stand where things are drawn: the docks (the door and the apron in front of it), the
    /// staging bays, the chargers, the warehouse, the gate, the warehouse floor, every rack, staging and sort position, the
    /// pallets, the trucks (tractor unit and trailer), the forklifts, the yard tractor and the people, plus the yard's
    /// ground. When several are hit the most specific wins (a truck over the dock it stands on), then the nearest. Things
    /// inside count only while the roof is cut away, and with the roof on the building hides what stands behind it.
    /// No colliders: the simulation's own positions are the truth.
    /// </summary>
    public static class Picking
    {
        /// <summary>Lower wins when one ray hits several things.</summary>
        static double Priority(string kind)
        {
            switch (kind)
            {
                case "truck": return 0;
                case "tractor": return 0;
                case "staff": return 0.5;
                case "forklift": return 1;
                case "pallet": return 2;
                case "charger": return 3;
                case "slot": return 4;
                case "dock": return 5;
                case "stall": return 6;
                case "gate": return 7;
                case "warehouse": return 8;
                case "floor": return 9;
                case "ground": return 10;
                default: return 20;
            }
        }

        /// <summary>Things in the yard that the building's walls and roof can stand in front of.</summary>
        static bool Outdoor(string kind) => kind == "truck" || kind == "tractor" || kind == "staff" || kind == "pallet" || kind == "dock" || kind == "stall" || kind == "gate";

        struct Hit
        {
            public string kind, id;
            public bool interior;
            public double dist;
            public double px, py, pz;
        }

        /// <summary>A ray on the plan (x east, y up, z south).</summary>
        struct PlanRay
        {
            public double ox, oy, oz, dx, dy, dz;
        }

        /// <summary>
        /// Where the ray enters a box `w` × `h` × `d` (along its heading, up, across) centred at (cx, cy, cz) and turned to
        /// `heading` (from +x towards +z), or null when it misses. A ray starting inside meets it where it leaves.
        /// </summary>
        static double? Enter(in PlanRay r, double cx, double cy, double cz, double w, double h, double d, double heading = 0)
        {
            double c = Math.Cos(heading), s = Math.Sin(heading);
            double rx = r.ox - cx, ry = r.oy - cy, rz = r.oz - cz;
            // into the box's own frame: its x along the heading, its z across
            double lox = rx * c + rz * s, loz = -rx * s + rz * c, loy = ry;
            double ldx = r.dx * c + r.dz * s, ldz = -r.dx * s + r.dz * c, ldy = r.dy;
            double t0 = double.NegativeInfinity, t1 = double.PositiveInfinity;
            if (!Slab(lox, ldx, w / 2, ref t0, ref t1)) return null;
            if (!Slab(loy, ldy, h / 2, ref t0, ref t1)) return null;
            if (!Slab(loz, ldz, d / 2, ref t0, ref t1)) return null;
            if (t1 < 0) return null;
            return t0 >= 0 ? t0 : t1;
        }

        static bool Slab(double o, double dir, double half, ref double t0, ref double t1)
        {
            if (Math.Abs(dir) < 1e-12) return o >= -half && o <= half;
            double a = (-half - o) / dir, b = (half - o) / dir;
            if (a > b)
            {
                double k = a;
                a = b;
                b = k;
            }
            if (a > t0) t0 = a;
            if (b < t1) t1 = b;
            return t0 <= t1;
        }

        static double Lerp(double a, double b, double t) => a + (b - a) * t;

        static Vec2 Pt(List<Vec2> pts, List<Vec2> prev, int i, double alpha)
        {
            var a = i < prev.Count ? prev[i] : pts[i];
            var b = pts[i];
            return new Vec2(Lerp(a.x, b.x, alpha), Lerp(a.z, b.z, alpha));
        }

        /// <summary>
        /// Pick along a screen ray. `interior` is whether the roof is cut away (WorldView.RoofOff); `alpha` how far the
        /// drawing is between the last tick and the next (the simulation's alpha), so moving things are picked where
        /// they are drawn.
        /// </summary>
        public static PickResult PickAt(GameState s, SiteLayout L, Ray ray, bool interior, double alpha = 1)
        {
            var r = new PlanRay { ox = ray.origin.x, oy = ray.origin.y, oz = -ray.origin.z, dx = ray.direction.x, dy = ray.direction.y, dz = -ray.direction.z };
            var hits = new List<Hit>();
            void Offer(string kind, string id, bool inside, double? t)
            {
                if (t == null) return;
                double d = t.Value;
                hits.Add(new Hit { kind = kind, id = id, interior = inside, dist = d, px = r.ox + r.dx * d, py = r.oy + r.dy * d, pz = r.oz + r.dz * d });
            }
            var b = L.building;

            // the static proxies (layers/picks.ts)
            foreach (var d in L.docks)
            {
                int dir = d.side == DockSide.north ? -1 : 1;
                Offer("dock", d.id, false, Min(Enter(r, d.x, 2.8, d.wallZ + dir * 0.2, 4.6, 5.6, 4.2), Enter(r, d.x, 0.15, d.wallZ + dir * 8.6, 4.6, 0.3, 16.5)));
            }
            for (int i = 0; i < STALL_XS.Length; i++)
                Offer("stall", i.ToString(), false, Enter(r, STALL_XS[i], 0.15, (STALL_Z.north + STALL_Z.south) / 2, 3.6, 0.3, STALL_Z.south - STALL_Z.north));
            foreach (var c in L.chargers) Offer("charger", c.id, true, Enter(r, INTERIOR.chargerX + 0.4, FLOOR_Y + 0.9, c.z, 3.2, 1.9, 2.2));
            Offer("warehouse", "site", false, Enter(r, (b.x0 + b.x1) / 2, (b.height + 1) / 2, (b.z0 + b.z1) / 2, b.x1 - b.x0, b.height + 1, b.z1 - b.z0));
            Offer("gate", "gate", false, Enter(r, LANES.spine.x + 2, 1.5, LANES.gateZ, 10, 3, 10));
            if (r.dy < 0)
            {
                // the yard's ground, 800 m square
                double t = -r.oy / r.dy;
                double gx = r.ox + r.dx * t, gz = r.oz + r.dz * t;
                if (Math.Abs(gx) <= 400 && Math.Abs(gz) <= 400) Offer("ground", "ground", false, t);
            }
            // the floor of the warehouse (for "drive here")
            Offer("floor", "floor", true, Enter(r, (b.x0 + b.x1) / 2, FLOOR_Y, (b.z0 + b.z1) / 2, b.x1 - b.x0 - 1, 0.1, b.z1 - b.z0 - 1));
            // rack, staging and sort positions: only with the roof cut away
            if (interior)
                foreach (var def in L.slots.ValuesInPlace)
                    Offer("slot", def.id, true, Enter(r, def.x, def.y + 0.72, def.z, 1.3, 1.45, 1.3));

            // the pallets, where they are drawn (not those aboard a truck: the truck is picked)
            foreach (var p in s.pallets.ValuesInPlace)
            {
                if (p.loc is PalletOnTruck) continue;
                bool indoor = p.loc is PalletInSlot || p.loc is PalletOnForklift || p.loc is PalletWithStaff;
                if (indoor && !interior) continue;
                var wp = Helpers.PalletWorldPos(s, L, p, alpha);
                if (!wp.visible) continue;
                // across the forks and the rack depth
                Offer("pallet", p.id, false, Enter(r, wp.x, wp.y + 0.6, wp.z, 1.25, 1.2, 1.1, wp.heading + Math.PI / 2));
            }

            // the vehicles (layers/vehicles.ts pick boxes)
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!t.spawned || t.pts.Count < 2 || t.status == TruckStatus.inTransit || t.status == TruckStatus.completed) continue;
                var spec = Vehicles.TRUCK_SPECS[t.kind];
                var p0 = Pt(t.pts, t.prevPts, 0, alpha);
                var p1 = Pt(t.pts, t.prevPts, 1, alpha);
                double h0 = Math.Atan2(p0.z - p1.z, p0.x - p1.x);
                double? hit;
                if (spec.links.Length >= 2 && t.pts.Count >= 3)
                {
                    // the tractor unit, and the trailer from its king pin
                    double bl = spec.links[0] + spec.frontOverhang + 0.6, bc = (spec.frontOverhang - spec.links[0] - 0.6) / 2;
                    hit = Enter(r, p0.x + Math.Cos(h0) * bc, 1.8, p0.z + Math.Sin(h0) * bc, bl, 3.3, spec.width, h0);
                    var p2 = Pt(t.pts, t.prevPts, 2, alpha);
                    double h1 = Math.Atan2(p1.z - p2.z, p1.x - p2.x);
                    double tl = spec.links[1] + spec.rearOverhang + 1.25, tc = 1.25 - tl / 2;
                    hit = Min(hit, Enter(r, p1.x + Math.Cos(h1) * tc, 2.4, p1.z + Math.Sin(h1) * tc, tl, 3, spec.width, h1));
                }
                else
                {
                    double len = spec.length, mc = spec.frontOverhang - len / 2;
                    hit = Enter(r, p0.x + Math.Cos(h0) * mc, 1.8, p0.z + Math.Sin(h0) * mc, len, 3.2, spec.width, h0);
                }
                Offer("truck", t.id, false, hit);
            }
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                double fx = Lerp(f.prevX, f.x, alpha), fz = Lerp(f.prevZ, f.z, alpha);
                double h = f.prevHeading + MathUtil.WrapAngle(f.heading - f.prevHeading) * alpha;
                Offer("forklift", f.id, true, Enter(r, fx + Math.Cos(h) * 0.3, FLOOR_Y + 1.3, fz + Math.Sin(h) * 0.3, 3.2, 2.6, 1.6, h));
            }
            var y = s.yard?.tractor;
            if (y != null && y.pts.Count >= 2)
            {
                var f = Pt(y.pts, y.prevPts, 0, alpha);
                var rr = Pt(y.pts, y.prevPts, 1, alpha);
                double h = Math.Atan2(f.z - rr.z, f.x - rr.x);
                double len = YardSystem.TRACTOR.frontOverhang + YardSystem.TRACTOR.wheelbase + YardSystem.TRACTOR.rearOverhang;
                double mid = YardSystem.TRACTOR.frontOverhang - len / 2;
                Offer("tractor", y.id, false, Enter(r, f.x + Math.Cos(h) * mid, 1.6, f.z + Math.Sin(h) * mid, len + 0.3, 3.2, YardSystem.TRACTOR.width + 0.2, h));
            }
            // the people on foot, at desks and on the benches (a driver is picked with the forklift)
            foreach (var m in s.staff.ValuesInPlace)
            {
                if (m.status == StaffStatus.offsite) continue;
                if (m.post is PostForklift pf && (m.status == StaffStatus.working || m.status == StaffStatus.handover) && s.forklifts[pf.id]?.driverId == m.id) continue;
                double px = Lerp(m.prevX, m.x, alpha), pz = Lerp(m.prevZ, m.z, alpha);
                // in the office at work: where the office's day has them (round 7)
                if (m.post is PostOffice && m.status == StaffStatus.working)
                {
                    var od = OfficeDay.At(s, m, s.time + alpha * Sim.Config.Balance.TICK);
                    (px, pz) = (od.x, od.z);
                }
                double py = m.indoor ? FLOOR_Y : OfficeDesks.InOfficeBlock(new Vec2(px, pz)) ? OfficeDesks.OFFICE_BLOCK.floorY : 0;
                Offer("staff", m.id, m.indoor, Enter(r, px, py + 0.95, pz, 0.8, 1.9, 0.8));
            }

            hits.Sort((a, c) => a.dist.CompareTo(c.dist));
            // with the roof on, the building is solid: a truck or dock behind it must not win on priority through the wall
            double occluder = double.PositiveInfinity;
            bool entered = false;
            double ez = 0;
            if (!interior)
                foreach (var h in hits)
                    if (h.kind == "warehouse")
                    {
                        occluder = h.dist;
                        entered = true;
                        ez = h.pz;
                        break;
                    }
            bool throughDockWall = entered && (ez >= b.z1 - 1e-3 || (L.hub && ez <= b.z0 + 1e-3));
            Hit? best = null;
            double bestPri = 0;
            foreach (var h in hits)
            {
                if (h.interior && !interior) continue;
                if (h.kind == "slot" && !interior) continue;
                // the half of a dock proxy inside the footprint only counts when the ray came in through the dock wall (the
                // door seen from the yard); from behind or the side the roof or another wall is in front of it
                bool inBuilding = h.px >= b.x0 && h.px <= b.x1 && h.pz >= b.z0 && h.pz <= b.z1;
                if (h.dist > occluder && Outdoor(h.kind) && !(inBuilding && throughDockWall)) continue;
                // with the roof cut away the open floor is where a forklift is sent; the building only wins where there is no floor (its walls)
                double pri = h.kind == "warehouse" && interior ? Priority("floor") + 0.5 : Priority(h.kind);
                if (best != null && (pri > bestPri || (pri == bestPri && h.dist >= best.Value.dist))) continue;
                best = h;
                bestPri = pri;
            }
            var o = new PickResult();
            if (best == null) return o;
            var w = best.Value;
            o.surface = w.kind == "ground" ? "ground" : w.kind == "floor" ? "floor" : null;
            if (o.surface == null && Enum.TryParse<EntityKind>(w.kind, out var kind)) o.entity = new EntityRef(kind, w.id);
            o.x = w.px;
            o.y = w.py;
            o.z = w.pz;
            o.hasPoint = true;
            return o;
        }

        static double? Min(double? a, double? b) => a == null ? b : b == null ? a : Math.Min(a.Value, b.Value);

        // -------------------------------------------------------------------------------------------------------------
        // The plan-point pick the HUD used before (kept for any caller that has only a ground point)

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
                bool inside = x > L.building.x0 && x < L.building.x1 && z > L.building.z0 && z < L.building.z1;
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

        /// <summary>The nearest truck, forklift, member of staff or dock to a plan point, within reach, or null.</summary>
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
                var at = m.post is PostOffice && m.status == StaffStatus.working ? OfficeDay.At(s, m, s.time) : default;
                double mx = m.post is PostOffice && m.status == StaffStatus.working ? at.x : m.x, mz = m.post is PostOffice && m.status == StaffStatus.working ? at.z : m.z;
                Offer(EntityKind.staff, m.id, MathUtil.Hypot(mx - p.x, mz - p.z), 0.9);
            }
            if (best != null) return best;
            foreach (var d in L.docks) Offer(EntityKind.dock, d.id, MathUtil.Hypot(d.x - p.x, d.wallZ - p.z), 3.5);
            return best;
        }
    }
}
