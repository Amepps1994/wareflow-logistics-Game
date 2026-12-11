using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Layout
{
    public enum Approach { west, east }

    public struct DockRoute
    {
        public List<Vec2> path;
        public Approach approach;
    }

    /// <summary>
    /// Yard routes for trucks (the original `layout/truckRoutes.ts`). Every builder returns the polyline followed by the
    /// truck's lead point: the front axle when driving forward, the rear axle when reversing onto a dock. Traffic keeps
    /// to the right; lanes are axis aligned, so routes are written as corner lists and rounded with fillets. The docks
    /// in the south wall are reached from the dock lane in front of them (`dir` +1); the parcel hub's inbound doors are
    /// in the north wall (`dir` -1): trucks drive round the west end of the building to the north dock lane.
    /// </summary>
    public static class TruckRoutes
    {
        const double R = 7.5;
        /// <summary>How far past the dock centre the rear axle stops before reversing.</summary>
        const double REVERSE_OFFSET = 4.5;
        static readonly double LANE_MIN_X = LANES.dock.x0 + 2;
        static readonly double LANE_MAX_X = LANES.dock.x1 - 2;
        /// <summary>The north dock lane's room for a reverse start.</summary>
        static readonly double NORTH_MIN_X = HUB.northLane.x0 + 2;
        static readonly double NORTH_MAX_X = HUB.northLane.x1 - 2;

        static double Chain(TruckSpec spec)
        {
            double s = 0;
            foreach (var l in spec.links) s += l;
            return s;
        }

        static List<Vec2> P(params Vec2[] pts) => new List<Vec2>(pts);
        static Vec2 V(double x, double z) => new Vec2(x, z);

        public static double GateStopZ(TruckSpec spec) => LANES.gateZ + 0.7 + spec.frontOverhang; // heading north: the bumper is ahead (smaller z) of the front axle

        public static double ExitStopZ(TruckSpec spec) => LANES.gateZ - 0.7 - spec.frontOverhang;

        public static double StallFrontZ(TruckSpec spec) => STALL_Z.north + spec.frontOverhang;

        /// <summary>Rear axle target when docked: just off the wall, on the yard's side of it.</summary>
        public static double DockLeadZ(TruckSpec spec, int dir = 1) => dir > 0 ? DOCK_WALL_Z + 0.3 + spec.rearOverhang : HUB.building.z0 - 0.3 - spec.rearOverhang;

        /// <summary>Chain points of a truck parked flush against a dock (front axle first).</summary>
        public static List<Vec2> DockedChain(TruckSpec spec, double dockX, int dir = 1)
        {
            var pts = new List<Vec2>();
            double z = DockLeadZ(spec, dir) + dir * Chain(spec);
            pts.Add(V(dockX, z));
            foreach (var l in spec.links)
            {
                z -= dir * l;
                pts.Add(V(dockX, z));
            }
            return pts;
        }

        /// <summary>Chain points of a truck parked in a staging stall, heading north.</summary>
        public static List<Vec2> StallChain(TruckSpec spec, int stall)
        {
            double x = STALL_XS[stall];
            double z = StallFrontZ(spec);
            var pts = new List<Vec2> { V(x, z) };
            foreach (var l in spec.links)
            {
                z += l;
                pts.Add(V(x, z));
            }
            return pts;
        }

        /// <summary>Chain points for a truck spawning on the public road.</summary>
        public static List<Vec2> RoadSpawnChain(TruckSpec spec, int side)
        {
            double x0 = side < 0 ? LANES.road.x0 : LANES.road.x1;
            double z = side < 0 ? LANES.road.east : LANES.road.west;
            int back = side < 0 ? -1 : 1; // trailing direction
            double x = x0;
            var pts = new List<Vec2> { V(x, z) };
            foreach (var l in spec.links)
            {
                x += back * l;
                pts.Add(V(x, z));
            }
            return pts;
        }

        public static List<Vec2> RoadToGate(TruckSpec spec, int side, Vec2 from)
        {
            double laneZ = side < 0 ? LANES.road.east : LANES.road.west;
            return MathUtil.FilletPath(P(from, V(LANES.spine.north, laneZ), V(LANES.spine.north, GateStopZ(spec))), R);
        }

        static double FrontStop(TruckSpec spec, double dockX, Approach approach) =>
            approach == Approach.west ? dockX - REVERSE_OFFSET - Chain(spec) : dockX + REVERSE_OFFSET + Chain(spec);

        static bool ApproachValid(TruckSpec spec, double dockX, Approach approach, int dir = 1)
        {
            double fx = FrontStop(spec, dockX, approach);
            return dir > 0 ? fx >= LANE_MIN_X && fx <= LANE_MAX_X : fx >= NORTH_MIN_X && fx <= NORTH_MAX_X;
        }

        /// <summary>
        /// The way round to the north yard from the dock lane's westbound lane: north up the connector and east along the north
        /// dock lane to the reverse start east of the door (`room` further on for a truck that waits there for the door).
        /// </summary>
        static Vec2[] NorthApproach(TruckSpec spec, double dockX, double room = 0) => new[]
        {
            V(LANES.connector.north, LANES.dock.west),
            V(LANES.connector.north, HUB.northLane.east),
            V(FrontStop(spec, dockX, Approach.east) + room, HUB.northLane.east),
        };

        /// <summary>
        /// How far east of the middle of a north door the truck pulling off it reaches over the north lane's east lane: an
        /// articulated lorry's tractor swings out 2.14 m as it turns west, and its side is 1.28 m from that (3.0, measured
        /// with TruckSweep), with 0.3 m to spare.
        /// </summary>
        const double NORTH_PULL_OFF_REACH = 2.14 + 1.28 + 0.3;

        /// <summary>
        /// How much further east than its reverse start a truck waits on the north dock lane for a door another truck is still
        /// at (3.0): far enough that its rear is clear of the truck pulling off the door. At the usual reverse start a lorry's
        /// rear stood 2.3 m from the door's middle, in the way of the truck leaving it, which then waited on the one waiting
        /// for it (or, before 3.0, drove through it). Never past the end of the lane.
        /// </summary>
        public static double FollowerRoom(TruckSpec spec, double dockX)
        {
            double room = spec.rearOverhang + NORTH_PULL_OFF_REACH + spec.width / 2 - REVERSE_OFFSET;
            return MathUtil.Clamp(room, 0, Math.Max(0, NORTH_MAX_X - FrontStop(spec, dockX, Approach.east)));
        }

        /// <summary>The way back from the north yard: west along the north dock lane, south down the connector, east along the dock lane to the spine.</summary>
        static Vec2[] NorthReturn() => new[]
        {
            V(LANES.connector.south, HUB.northLane.west),
            V(LANES.connector.south, LANES.dock.east),
            V(LANES.spine.south, LANES.dock.east),
        };

        static List<Vec2> Join(Vec2 from, Vec2[] middle, params Vec2[] tail)
        {
            var o = new List<Vec2> { from };
            o.AddRange(middle);
            o.AddRange(tail);
            return o;
        }

        /// <summary>From the gate barrier (heading north) to the reverse start for a dock.</summary>
        public static DockRoute GateToDock(TruckSpec spec, Vec2 from, double dockX, int dir = 1, double room = 0)
        {
            if (dir < 0)
            {
                // an inbound door in the north wall: round the west end of the building to the north yard
                var pts = new List<Vec2> { from, V(LANES.spine.north, LANES.dock.west) };
                pts.AddRange(NorthApproach(spec, dockX, room));
                return new DockRoute { approach = Approach.east, path = MathUtil.FilletPath(pts, R) };
            }
            if (ApproachValid(spec, dockX, Approach.west))
            {
                return new DockRoute
                {
                    approach = Approach.west,
                    path = MathUtil.FilletPath(P(from, V(LANES.spine.north, LANES.dock.west), V(FrontStop(spec, dockX, Approach.west), LANES.dock.west)), R),
                };
            }
            // Long vehicles for the westernmost docks loop round the yard and approach heading east.
            return new DockRoute
            {
                approach = Approach.east,
                path = MathUtil.FilletPath(P(
                    from,
                    V(LANES.spine.north, LANES.aisle.west),
                    V(LANES.connector.north, LANES.aisle.west),
                    V(LANES.connector.north, LANES.dock.east),
                    V(FrontStop(spec, dockX, Approach.east), LANES.dock.east)), R),
            };
        }

        /// <summary>From a staging stall (heading north) to the reverse start for a dock.</summary>
        public static DockRoute StallToDock(TruckSpec spec, int stall, Vec2 from, double dockX, int dir = 1, double room = 0)
        {
            double sx = STALL_XS[stall];
            if (dir < 0)
            {
                // north up to the dock lane, west along it and round to the north yard
                var pts = new List<Vec2> { from, V(sx, LANES.dock.west) };
                pts.AddRange(NorthApproach(spec, dockX, room));
                return new DockRoute { approach = Approach.east, path = MathUtil.FilletPath(pts, R) };
            }
            double west = FrontStop(spec, dockX, Approach.west);
            double east = FrontStop(spec, dockX, Approach.east);
            bool westOk = ApproachValid(spec, dockX, Approach.west) && west <= sx - 9;
            bool eastOk = ApproachValid(spec, dockX, Approach.east) && east >= sx + 9;
            bool useWest = westOk && (!eastOk || Math.Abs(sx - west) <= Math.Abs(east - sx));
            if (useWest)
                return new DockRoute { approach = Approach.west, path = MathUtil.FilletPath(P(from, V(sx, LANES.dock.west), V(west, LANES.dock.west)), 6) };
            if (eastOk)
                return new DockRoute { approach = Approach.east, path = MathUtil.FilletPath(P(from, V(sx, LANES.dock.east), V(east, LANES.dock.east)), 5) };
            // Fallback: go round the ring (east along the dock lane, down the spine, west along the staging aisle, up the connector) and approach heading east.
            return new DockRoute
            {
                approach = Approach.east,
                path = MathUtil.FilletPath(P(
                    from,
                    V(sx, LANES.dock.east),
                    V(LANES.spine.south, LANES.dock.east),
                    V(LANES.spine.south, LANES.aisle.west),
                    V(LANES.connector.north, LANES.aisle.west),
                    V(LANES.connector.north, LANES.dock.east),
                    V(east, LANES.dock.east)), R),
            };
        }

        /// <summary>Reverse path for the rear axle: leaves along the truck's current backward direction and curves into the dock door, finishing straight.</summary>
        public static List<Vec2> ReverseIntoDock(TruckSpec spec, Vec2 rear, Vec2 backward, double dockX, int dir = 1)
        {
            var target = V(dockX, DockLeadZ(spec, dir));
            double d = MathUtil.Dist(rear, target);
            var b = MathUtil.Norm(backward);
            double k1 = MathUtil.Clamp(d * 0.3, 2.5, 6);
            double k2 = MathUtil.Clamp(d * 0.45, 5, 9);
            var p1 = V(rear.x + b.x * k1, rear.z + b.z * k1);
            var p2 = V(dockX, target.z + dir * k2);
            return MathUtil.Bezier(rear, p1, p2, target, 26);
        }

        /// <summary>From the gate to a staging stall.</summary>
        public static List<Vec2> GateToStall(TruckSpec spec, Vec2 from, int stall)
        {
            double sx = STALL_XS[stall];
            return MathUtil.FilletPath(P(from, V(LANES.spine.north, LANES.aisle.west), V(sx, LANES.aisle.west), V(sx, StallFrontZ(spec))), R);
        }

        /// <summary>Pull forward off a dock and head for the exit barrier.</summary>
        public static List<Vec2> DockToExitGate(TruckSpec spec, Vec2 from, int dir = 1)
        {
            if (dir < 0)
            {
                // off a north door: onto the north dock lane heading west, round the west end and along the dock lane to the spine
                return MathUtil.FilletPath(Join(from, new[] { V(from.x, HUB.northLane.west) }, Join(NorthReturn()[0], new[] { NorthReturn()[1], NorthReturn()[2] }, V(LANES.spine.south, ExitStopZ(spec))).ToArray()), 6.5);
            }
            return MathUtil.FilletPath(P(from, V(from.x, LANES.dock.east), V(LANES.spine.south, LANES.dock.east), V(LANES.spine.south, ExitStopZ(spec))), 6.5);
        }

        /// <summary>Pull forward off a dock into a staging stall.</summary>
        public static List<Vec2> DockToStall(TruckSpec spec, Vec2 from, int stall, int dir = 1)
        {
            double sx = STALL_XS[stall];
            if (dir < 0)
            {
                var pts = new List<Vec2> { from, V(from.x, HUB.northLane.west) };
                pts.AddRange(NorthReturn());
                pts.Add(V(LANES.spine.south, LANES.aisle.west));
                pts.Add(V(sx, LANES.aisle.west));
                pts.Add(V(sx, StallFrontZ(spec)));
                return MathUtil.FilletPath(pts, 6.5);
            }
            return MathUtil.FilletPath(P(
                from,
                V(from.x, LANES.dock.east),
                V(LANES.spine.south, LANES.dock.east),
                V(LANES.spine.south, LANES.aisle.west),
                V(sx, LANES.aisle.west),
                V(sx, StallFrontZ(spec))), 6.5);
        }

        /// <summary>Leave a stall for the exit barrier.</summary>
        public static List<Vec2> StallToExitGate(TruckSpec spec, int stall, Vec2 from)
        {
            double sx = STALL_XS[stall];
            return MathUtil.FilletPath(P(from, V(sx, LANES.dock.east), V(LANES.spine.south, LANES.dock.east), V(LANES.spine.south, ExitStopZ(spec))), 5);
        }

        /// <summary>Turn round from the entry barrier: loop the yard and come back to the exit barrier.</summary>
        public static List<Vec2> GateToExitGate(TruckSpec spec, Vec2 from) => MathUtil.FilletPath(P(
            from,
            V(LANES.spine.north, LANES.dock.west),
            V(LANES.connector.south, LANES.dock.west),
            V(LANES.connector.south, LANES.aisle.east),
            V(LANES.spine.south, LANES.aisle.east),
            V(LANES.spine.south, ExitStopZ(spec))), R);

        /// <summary>From the exit barrier onto the public road and off the map.</summary>
        public static List<Vec2> ExitToRoad(Vec2 from, int side)
        {
            double laneZ = side < 0 ? LANES.road.west : LANES.road.east;
            double endX = side < 0 ? LANES.road.x0 - 10 : LANES.road.x1 + 10;
            return MathUtil.FilletPath(P(from, V(LANES.spine.south, laneZ), V(endX, laneZ)), R);
        }
    }
}
