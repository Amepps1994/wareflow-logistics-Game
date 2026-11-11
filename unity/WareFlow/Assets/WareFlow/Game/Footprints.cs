using System;
using WareFlow.Sim;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>The rectangle on the ground (or floor) a thing occupies, in the plan's frame: centre, height, length along its heading, width.</summary>
    public struct Footprint
    {
        public double x, z, y, length, width, heading;
    }

    /// <summary>
    /// Footprints (the original `render/footprints.ts`): the rectangle each kind of thing occupies, for the selection,
    /// hover and order-preview brackets. Pure functions of the state and the interpolation factor between ticks.
    /// </summary>
    public static class Footprints
    {
        static Vec2 LerpPoint(Vec2? prev, Vec2 cur, double alpha)
        {
            var a = prev ?? cur;
            return new Vec2(a.x + (cur.x - a.x) * alpha, a.z + (cur.z - a.z) * alpha);
        }

        static Vec2? At(System.Collections.Generic.List<Vec2> pts, int i) => i < pts.Count ? pts[i] : (Vec2?)null;

        /// <summary>The box spanned by a front and a rear point.</summary>
        static Footprint SpanBox(Vec2 front, Vec2 rear, double width) => new Footprint
        {
            x = (front.x + rear.x) / 2,
            z = (front.z + rear.z) / 2,
            y = 0,
            length = Math.Sqrt((front.x - rear.x) * (front.x - rear.x) + (front.z - rear.z) * (front.z - rear.z)),
            width = width,
            heading = Math.Atan2(front.z - rear.z, front.x - rear.x),
        };

        public static Footprint? Of(GameState s, SiteLayout L, EntityRef r, double alpha)
        {
            if (r == null) return null;
            switch (r.kind)
            {
                case EntityKind.truck:
                {
                    var t = s.trucks[r.id];
                    if (t == null || !t.spawned || t.pts.Count < 2) return null;
                    var spec = Helpers.SpecOf(t);
                    Vec2 Ip(int i) => LerpPoint(At(t.prevPts, i), t.pts[i], alpha);
                    int n = t.pts.Count;
                    var f = Ip(0);
                    var f2 = Ip(1);
                    var rr = Ip(n - 1);
                    var r2 = Ip(n - 2);
                    double fd = Math.Atan2(f.z - f2.z, f.x - f2.x);
                    double rd = Math.Atan2(rr.z - r2.z, rr.x - r2.x);
                    var front = new Vec2(f.x + Math.Cos(fd) * spec.frontOverhang, f.z + Math.Sin(fd) * spec.frontOverhang);
                    var rear = new Vec2(rr.x + Math.Cos(rd) * spec.rearOverhang, rr.z + Math.Sin(rd) * spec.rearOverhang);
                    return SpanBox(front, rear, spec.width);
                }
                case EntityKind.staff:
                {
                    var m = s.staff[r.id];
                    if (m == null || m.status == StaffStatus.offsite) return null;
                    if (m.post is PostForklift pf && s.forklifts[pf.id] is Forklift fk && fk.driverId == m.id)
                        return Of(s, L, new EntityRef(EntityKind.forklift, fk.id), alpha);
                    double x = m.prevX + (m.x - m.prevX) * alpha;
                    double z = m.prevZ + (m.z - m.prevZ) * alpha;
                    double heading = m.heading;
                    // in the office at work: where the office's day has them, on the office's floor (round 7)
                    if (m.post is PostOffice && m.status == StaffStatus.working)
                    {
                        var od = OfficeDay.At(s, m, s.time + alpha * Sim.Config.Balance.TICK);
                        (x, z, heading) = (od.x, od.z, od.heading);
                    }
                    double y = m.indoor ? FLOOR_Y : OfficeDesks.InOfficeBlock(new Vec2(x, z)) ? OfficeDesks.OFFICE_BLOCK.floorY : 0;
                    return new Footprint { x = x, z = z, y = y, length = 0.9, width = 0.9, heading = heading };
                }
                case EntityKind.tractor:
                {
                    var y = s.yard.tractor;
                    if (y == null || y.pts.Count < 2) return null;
                    var lerped = new YardTractor { pts = new System.Collections.Generic.List<Vec2> { LerpPoint(At(y.prevPts, 0), y.pts[0], alpha), LerpPoint(At(y.prevPts, 1), y.pts[1], alpha) } };
                    var body = YardSystem.TractorBody(lerped);
                    return SpanBox(body[0], body[1], YardSystem.TRACTOR.width);
                }
                case EntityKind.forklift:
                {
                    var f = s.forklifts[r.id];
                    if (f == null) return null;
                    double x = f.prevX + (f.x - f.prevX) * alpha;
                    double z = f.prevZ + (f.z - f.prevZ) * alpha;
                    return new Footprint { x = x + Math.Cos(f.heading) * 0.35, z = z + Math.Sin(f.heading) * 0.35, y = FLOOR_Y, length = 3.3, width = 1.5, heading = f.heading };
                }
                case EntityKind.pallet:
                {
                    var p = s.pallets[r.id];
                    if (p == null) return null;
                    var wp = Helpers.PalletWorldPos(s, L, p, alpha);
                    if (!wp.visible)
                    {
                        // inside a truck: ring the truck
                        return p.loc is PalletOnTruck it && s.trucks[it.truckId] != null ? Of(s, L, new EntityRef(EntityKind.truck, it.truckId), alpha) : null;
                    }
                    return new Footprint { x = wp.x, z = wp.z, y = wp.y, length = 1.3, width = 1.3, heading = wp.heading };
                }
                case EntityKind.dock:
                    return new Footprint { x = DockX(r.id), z = DockWallZ(r.id) + DockDir(r.id) * 7.6, y = 0, length = 4.6, width = 15.6, heading = 0 };
                case EntityKind.slot:
                {
                    var d = L.slots[r.id];
                    return d != null ? new Footprint { x = d.x, z = d.z, y = d.y, length = 1.4, width = 1.5, heading = 0 } : (Footprint?)null;
                }
                case EntityKind.stall:
                {
                    var p = Describe.EntityWorldPos(s, L, r);
                    return p != null ? new Footprint { x = p.Value.x, z = p.Value.z, y = 0, length = 3.7, width = 15.6, heading = 0 } : (Footprint?)null;
                }
                case EntityKind.charger:
                {
                    var c = L.chargers.Find(k => k.id == r.id);
                    return c != null ? new Footprint { x = c.x + 0.4, z = c.z, y = FLOOR_Y, length = 3, width = 2, heading = 0 } : (Footprint?)null;
                }
                case EntityKind.warehouse:
                    return new Footprint
                    {
                        x = (L.building.x0 + L.building.x1) / 2,
                        z = (L.building.z0 + L.building.z1) / 2,
                        y = 0,
                        length = L.building.x1 - L.building.x0,
                        width = L.building.z1 - L.building.z0,
                        heading = 0,
                    };
                case EntityKind.gate:
                    return new Footprint { x = LANES.spine.x, z = LANES.gateZ, y = 0, length = 11, width = 7, heading = 0 };
                case EntityKind.shipment:
                {
                    var sh = s.shipments[r.id];
                    return sh != null && !string.IsNullOrEmpty(sh.truckId) ? Of(s, L, new EntityRef(EntityKind.truck, sh.truckId), alpha) : null;
                }
                default:
                    return null;
            }
        }
    }
}
