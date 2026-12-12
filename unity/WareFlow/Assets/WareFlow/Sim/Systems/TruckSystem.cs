using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// TruckSystem (the original `systems/truckSystem.ts`): spawning, driving, gate check-in, staging, docking and exit.
    /// Each truck is a chain of axle points. The lead point (front axle going forward, rear axle when reversing) follows
    /// a route polyline; every other point is dragged behind its neighbour at a fixed link length (a tractrix). A small
    /// alignment assist pulls the chain straight on final approaches so trucks finish square to docks and stalls.
    /// </summary>
    public static class TruckSystem
    {
        public static void SetTruckStatus(Truck t, TruckStatus status, double now)
        {
            if (t.status != status)
            {
                t.status = status;
                t.statusSince = now;
            }
        }

        public static TruckMotion MakeMotion(List<Vec2> path, bool reverse, OnArrive onArrive) =>
            new TruckMotion { path = path, cum = MathUtil.Cumulative(path), s = 0, reverse = reverse, onArrive = onArrive, holdAt = -1, docking = false, dockX = 0 };

        // -------------------------------------------------------------------------------------------------------------
        // Public helpers used by commands and the dock system
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// What a truck in staging with no dock yet is told: with the autopilot off only the player can send it to one, as with
        /// a truck the guided shift keeps for the player (ProgressionSystem.KeptForThePlayer).
        /// </summary>
        public static string WaitingForDockNote(GameState s, Truck t = null)
        {
            if (!s.settings.autopilot || (t != null && ProgressionSystem.KeptForThePlayer(s, t))) return "Waiting for your dock assignment";
            // held back by the autopilot (dockSystem): the racks could not take its load while an outbound truck waits
            return t?.waitCause == DelayCause.storage ? "Storage too full to unload: free doors go to outbound trucks first" : "Waiting for a free dock";
        }

        public const string AtGate = "gate";
        public const string AtStall = "stall";
        public const string AtDock = "dock";
        public const string AtApproach = "approach";

        /// <summary>
        /// Is the truck parked somewhere it can be given a new destination? 'approach': standing on the north dock lane at
        /// the reverse start of a hub's inbound door, waiting for the truck at it to leave (FollowerMayGo).
        /// </summary>
        public static string TruckAtRest(Truck t)
        {
            if (t.motion != null) return null;
            if (t.status == TruckStatus.waitingAtGate) return t.checkedIn ? AtGate : null;
            if (t.status == TruckStatus.queued && t.stall != null) return AtStall;
            if (t.status == TruckStatus.queued && t.goal is TruckGoalDock g && DockDir(g.dockId) < 0) return AtApproach;
            if (t.status == TruckStatus.loading || t.status == TruckStatus.unloading || t.status == TruckStatus.waiting) return AtDock;
            return null;
        }

        /// <summary>
        /// A hub's inbound doors are a ring road away: a delivery queued first for one sets off while the door is still
        /// another truck's, drives round and waits on the north dock lane at the door's reverse start. It sets off once
        /// the truck before it has reached the north yard (or is at the door). Only the eastmost inbound door takes a follower.
        /// </summary>
        public static bool FollowerMayGo(GameState s, Dock d, Truck t)
        {
            if (!LaneQueueDoor(s, d) || d.truckId == null || d.truckId == t.id || d.queue.At(0) != t.id) return false;
            var holder = s.trucks[d.truckId];
            return holder == null || holder.status != TruckStatus.movingToDock || holder.pts[0].z < HUB.northApronZ1;
        }

        /// <summary>An inbound door at a hub that can take a follower now: a truck has it and nobody is queued for it yet.</summary>
        public static bool NorthLaneQueue(GameState s, Dock d) => LaneQueueDoor(s, d) && d.truckId != null && d.queue.Count == 0;

        /// <summary>The inbound door whose reverse start is east of every other's: the one a truck may queue at on the north lane.</summary>
        static bool LaneQueueDoor(GameState s, Dock d)
        {
            if (d.side != DockSide.north || d.status == DockStatus.offline) return false;
            double x = DockX(d.id);
            return !s.docks.Some(o => o.side == DockSide.north && o.id != d.id && DockX(o.id) > x);
        }

        /// <summary>
        /// Start driving towards the reserved dock from the gate or a stall. To a hub's inbound door another truck is
        /// still unloading at, with this one first in its queue, the truck sets off anyway and waits on the north dock lane.
        /// </summary>
        public static bool DispatchToDock(SimContext ctx, Truck t)
        {
            var s = ctx.s;
            string dockId = t.assignedDock;
            if (dockId == null) return false;
            var d = s.docks[dockId];
            if (d == null || d.status == DockStatus.offline) return false;
            string rest = TruckAtRest(t);
            if (rest == AtApproach)
            {
                if (d.truckId != t.id) return false;
                StartReverse(ctx, t);
                return true;
            }
            if (rest != AtGate && rest != AtStall) return false;
            bool follower = d.truckId != null && d.truckId != t.id;
            if (follower && !FollowerMayGo(s, d, t)) return false;
            var spec = Helpers.SpecOf(t);
            double dx = DockX(dockId);
            int dir = DockDir(dockId);
            if (!follower)
            {
                d.truckId = t.id;
                d.status = DockStatus.reserved;
                d.queue = d.queue.Filter(q => q != t.id);
            }
            List<Vec2> path;
            // a follower waits on the north dock lane clear of the door's way out (3.0)
            double room = follower ? TruckRoutes.FollowerRoom(spec, dx) : 0;
            if (rest == AtGate)
            {
                path = TruckRoutes.GateToDock(spec, t.pts[0], dx, dir, room).path;
                if (s.gate.entryTruck == t.id) s.gate.entryTruck = null;
            }
            else
            {
                path = TruckRoutes.StallToDock(spec, t.stall.Value, t.pts[0], dx, dir, room).path;
                ReleaseStall(ctx, t);
            }
            t.motion = MakeMotion(path, false, OnArrive.dockApproach);
            t.motion.dockX = dx;
            t.goal = new TruckGoalDock(dockId);
            SetTruckStatus(t, TruckStatus.movingToDock, s.time);
            t.note = follower ? $"Heading round to queue for {DockName(d)}" : $"Heading to {DockName(d)}";
            if (Format.IsSet(t.waitStartAt))
            {
                t.waitTotal += s.time - t.waitStartAt;
                t.waitStartAt = Format.NOT_SET;
            }
            return true;
        }

        /// <summary>From the end of the approach (or the wait there on the north dock lane), reverse onto the door.</summary>
        static void StartReverse(SimContext ctx, Truck t)
        {
            var s = ctx.s;
            var spec = Helpers.SpecOf(t);
            string dockId = t.assignedDock;
            int n = t.pts.Count;
            var rear = t.pts[n - 1];
            var backward = MathUtil.Norm(MathUtil.Sub(rear, t.pts[n - 2]));
            double dx = DockX(dockId);
            var path = TruckRoutes.ReverseIntoDock(spec, rear, backward, dx, DockDir(dockId));
            t.motion = MakeMotion(path, true, OnArrive.docked);
            t.motion.docking = true;
            t.motion.dockX = dx;
            SetTruckStatus(t, TruckStatus.docking, s.time);
            var d = s.docks[dockId];
            t.note = $"Reversing onto {(d != null ? DockName(d) : "the dock")}";
            if (Format.IsSet(t.waitStartAt))
            {
                t.waitTotal += s.time - t.waitStartAt;
                t.waitStartAt = Format.NOT_SET;
            }
            ctx.fx.Add(new SoundEffect { id = SoundId.reverseBeep, x = rear.x, z = rear.z });
        }

        public static void ReleaseStall(SimContext ctx, Truck t)
        {
            if (t.stall != null && ctx.s.stalls[t.stall.Value] == t.id) ctx.s.stalls[t.stall.Value] = null;
            t.stall = null;
        }

        public static int? FreeStall(SimContext ctx, double? preferX = null)
        {
            var s = ctx.s;
            int? best = null;
            double bd = double.PositiveInfinity;
            for (int i = 0; i < s.stalls.Count; i++)
            {
                if (s.stalls[i] != null) continue;
                double d = preferX == null ? i : Math.Abs(STALL_XS[i] - preferX.Value);
                if (d < bd)
                {
                    bd = d;
                    best = i;
                }
            }
            return best;
        }

        /// <summary>Send a truck from the gate (or a dock) into a staging stall.</summary>
        public static bool SendToStall(SimContext ctx, Truck t)
        {
            var s = ctx.s;
            string rest = TruckAtRest(t);
            if (rest != AtGate && rest != AtDock) return false;
            double? preferX = t.assignedDock != null ? DockX(t.assignedDock) : (double?)null;
            var stall = FreeStall(ctx, preferX);
            if (stall == null) return false;
            s.stalls[stall.Value] = t.id;
            t.stall = stall;
            var spec = Helpers.SpecOf(t);
            if (rest == AtGate)
            {
                t.motion = MakeMotion(TruckRoutes.GateToStall(spec, t.pts[0], stall.Value), false, OnArrive.stallPark);
                if (s.gate.entryTruck == t.id) s.gate.entryTruck = null;
            }
            else
            {
                t.motion = MakeMotion(TruckRoutes.DockToStall(spec, t.pts[0], stall.Value, t.assignedDock != null ? DockDir(t.assignedDock) : 1), false, OnArrive.stallPark);
                PullOut(ctx, t);
            }
            t.goal = new TruckGoalStall(stall.Value);
            SetTruckStatus(t, TruckStatus.queued, s.time);
            t.note = $"Heading to staging bay {stall.Value + 1}";
            if (!Format.IsSet(t.waitStartAt)) t.waitStartAt = s.time;
            return true;
        }

        /// <summary>Free the dock a truck is leaving.</summary>
        public static void Undock(SimContext ctx, Truck t)
        {
            var s = ctx.s;
            if (t.assignedDock != null)
            {
                var d = s.docks[t.assignedDock];
                if (d != null && d.truckId == t.id)
                {
                    d.truckId = null;
                    if (d.status != DockStatus.offline) d.status = DockStatus.available;
                }
            }
            t.assignedDock = null;
            t.dockedAt = Format.NOT_SET;
        }

        /// <summary>
        /// Pull out of a dock. The dock stays held (reserved) until the truck is clear of the door's approach
        /// (ReleaseClearedDock): handing it over at once let the next truck pull up across the way out and box the leaving one in.
        /// </summary>
        static void PullOut(SimContext ctx, Truck t)
        {
            var d = t.assignedDock != null ? ctx.s.docks[t.assignedDock] : null;
            if (d != null && d.truckId == t.id)
            {
                t.clearingDock = d.id;
                if (d.status != DockStatus.offline) d.status = DockStatus.reserved;
            }
            t.assignedDock = null;
            t.dockedAt = Format.NOT_SET;
        }

        /// <summary>Room a truck pulling out leaves along the lane before its dock is handed on (m), and the longest it may hold it (sim s).</summary>
        const double CLEAR_OF_DOCK_METRES = 13;
        const double CLEAR_OF_DOCK_MAX_HOLD = 90;

        /// <summary>Hand a dock on once the truck that pulled out of it is clear of its approach.</summary>
        static void ReleaseClearedDock(GameState s, Truck t)
        {
            if (t.clearingDock == null) return;
            double x = DockX(t.clearingDock);
            bool north = DockDir(t.clearingDock) < 0;
            bool Away(Vec2 p) => north ? p.x < x - CLEAR_OF_DOCK_METRES || p.z < HUB.northLane.west - 3 : p.x > x + CLEAR_OF_DOCK_METRES || p.z > LANES.dock.east + 3;
            bool clear = !t.spawned || t.pts.All(Away) || s.time - t.statusSince > CLEAR_OF_DOCK_MAX_HOLD;
            if (!clear) return;
            var d = s.docks[t.clearingDock];
            if (d != null && d.truckId == t.id)
            {
                d.truckId = null;
                if (d.status != DockStatus.offline) d.status = DockStatus.available;
            }
            t.clearingDock = null;
        }

        /// <summary>Leave the site from wherever the truck rests.</summary>
        public static bool SendToExit(SimContext ctx, Truck t)
        {
            var s = ctx.s;
            string rest = TruckAtRest(t);
            var spec = Helpers.SpecOf(t);
            if (rest == AtGate)
            {
                t.motion = MakeMotion(TruckRoutes.GateToExitGate(spec, t.pts[0]), false, OnArrive.exitGate);
                if (s.gate.entryTruck == t.id) s.gate.entryTruck = null;
            }
            else if (rest == AtStall)
            {
                t.motion = MakeMotion(TruckRoutes.StallToExitGate(spec, t.stall.Value, t.pts[0]), false, OnArrive.exitGate);
                ReleaseStall(ctx, t);
            }
            else if (rest == AtDock)
            {
                t.motion = MakeMotion(TruckRoutes.DockToExitGate(spec, t.pts[0], t.assignedDock != null ? DockDir(t.assignedDock) : 1), false, OnArrive.exitGate);
                PullOut(ctx, t);
            }
            else if (rest == AtApproach)
            {
                // from the wait on the north dock lane: on along it and round to the exit
                t.motion = MakeMotion(TruckRoutes.DockToExitGate(spec, t.pts[0], -1), false, OnArrive.exitGate);
            }
            else return false;
            // a truck that was queued for a dock gives up its place
            foreach (var d in s.docks.ValuesInPlace) d.queue = d.queue.Filter(q => q != t.id);
            if (t.assignedDock != null)
            {
                var d = s.docks[t.assignedDock];
                if (d != null && d.truckId == t.id)
                {
                    d.truckId = null;
                    if (d.status != DockStatus.offline) d.status = DockStatus.available;
                }
                t.assignedDock = null;
            }
            t.goal = new TruckGoalExit();
            SetTruckStatus(t, TruckStatus.leaving, s.time);
            t.note = "Leaving the site";
            if (Format.IsSet(t.waitStartAt))
            {
                t.waitTotal += s.time - t.waitStartAt;
                t.waitStartAt = Format.NOT_SET;
            }
            return true;
        }

        // -------------------------------------------------------------------------------------------------------------
        // System
        // -------------------------------------------------------------------------------------------------------------

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            var trucks = s.trucks.Values;
            foreach (var t in trucks)
            {
                // trucks enter at the end of the public road one at a time: a truck due while the entry point is still
                // occupied waits off-map (the road queue)
                if ((t.status != TruckStatus.scheduled && t.status != TruckStatus.delayed) || s.time < t.spawnAt) continue;
                // a delivery the yard has no place for waits at the truck stop, off the map
                if (t.direction == TruckDirection.inbound && !t.tutorial && YardFullForDelivery(s))
                {
                    t.note = TRUCK_STOP_NOTE;
                    continue;
                }
                if (t.note == TRUCK_STOP_NOTE) t.note = "";
                if (SpawnPointClear(ctx, t)) Spawn(ctx, t);
            }
            var live = trucks.Filter(t => t.spawned);
            foreach (var t in live)
            {
                if (!s.trucks.ContainsKey(t.id)) continue; // despawned this tick
                if (t.motion != null) Drive(ctx, t, live);
                else IdleLogic(ctx, t);
                if (t.clearingDock != null) ReleaseClearedDock(s, t);
            }
            UpdateBarriers(ctx, live);
        }

        /// <summary>What a delivery held at the truck stop is doing (YardFullForDelivery).</summary>
        public const string TRUCK_STOP_NOTE = "At the truck stop: the yard is full";

        /// <summary>Is this truck due and held at the truck stop off the map, the yard having no place for it?</summary>
        public static bool AtTruckStop(GameState s, Truck t) =>
            !t.spawned && (t.status == TruckStatus.scheduled || t.status == TruckStatus.delayed) && s.time >= t.spawnAt && t.note == TRUCK_STOP_NOTE;

        /// <summary>
        /// Has the yard no place for one more delivery? Every staging bay, and every door a delivery could back onto, is
        /// taken or spoken for by a delivery already on the road in or at the gate (and by a collection with no door of its
        /// own free). A delivery due then waits at the truck stop off the map rather than at the gate: there it would have
        /// nowhere to go, and the gate line is single file, so the collections behind it, whose loading frees the holding
        /// rows and racks the deliveries are waiting on, would stand on the public road with it, across the way out of the
        /// trucks leaving (the parcel hub's yard locked up so for good).
        /// </summary>
        static bool YardFullForDelivery(GameState s)
        {
            int places = 0;
            foreach (var x in s.stalls) if (x == null) places++;
            int freeOut = 0;
            foreach (var d in s.docks.ValuesInPlace)
            {
                if (d.truckId != null || d.status != DockStatus.available || d.queue.Count > 0 || d.conveyor == DockConveyor.fitting) continue;
                if (d.mode == DockMode.outbound) freeOut++;
                else places++;
            }
            int comingIn = 0;
            int comingOut = 0;
            foreach (var o in s.trucks.ValuesInPlace)
            {
                if (!o.spawned || (o.status != TruckStatus.approaching && o.status != TruckStatus.waitingAtGate)) continue;
                if (o.direction == TruckDirection.inbound) comingIn++;
                else comingOut++;
            }
            // (a collection with no outbound door free takes a staging bay or a shared door first)
            places -= Math.Max(0, comingOut - freeOut);
            return comingIn >= places;
        }

        /// <summary>Is the road entry for this truck free of other vehicles?</summary>
        static bool SpawnPointClear(SimContext ctx, Truck t)
        {
            var chain = TruckRoutes.RoadSpawnChain(Helpers.SpecOf(t), t.fromSide);
            var head = chain[0];
            var tail = chain[chain.Count - 1];
            double clearance = TRUCK.spawnClearance;
            foreach (var o in ctx.s.trucks.ValuesInPlace)
            {
                if (!o.spawned || o == t) continue;
                foreach (var p in o.pts)
                    if (MathUtil.Dist(p, head) < clearance || MathUtil.Dist(p, tail) < clearance) return false;
            }
            return true;
        }

        static void Spawn(SimContext ctx, Truck t)
        {
            var s = ctx.s;
            var spec = Helpers.SpecOf(t);
            t.spawned = true;
            t.pts = TruckRoutes.RoadSpawnChain(spec, t.fromSide);
            t.prevPts = new List<Vec2>(t.pts);
            t.motion = MakeMotion(TruckRoutes.RoadToGate(spec, t.fromSide, t.pts[0]), false, OnArrive.gateStop);
            t.speed = TRUCK.roadSpeed * 0.85;
            SetTruckStatus(t, TruckStatus.approaching, s.time);
            t.note = "On the road to the gate";
            var sh = s.shipments[t.shipmentId];
            if (sh != null && sh.type == ShipmentType.inbound && sh.status == ShipmentStatus.inTransit) sh.status = ShipmentStatus.arriving;
        }

        static void IdleLogic(SimContext ctx, Truck t)
        {
            var s = ctx.s;
            var mods = ctx.mods;
            switch (t.status)
            {
                case TruckStatus.waitingAtGate:
                {
                    if (!t.checkedIn)
                    {
                        t.note = "Checking in at the gate";
                        // a delivery whose shipping notice the office booked in ahead checks in quicker
                        double advised = t.direction == TruckDirection.inbound && s.shipments[t.shipmentId]?.advised == true ? mods.advisedCheckIn : 1;
                        if (s.time - t.statusSince >= TRUCK.checkInTime * mods.checkIn * advised * StaffSystem.GateFactor(s))
                        {
                            t.checkedIn = true;
                            t.gateInAt = s.time;
                            t.timer = s.time;
                            // a delivery's arrival (and its paperwork, for one booked before it was kept)
                            var ship = s.shipments[t.shipmentId];
                            if (ship?.type == ShipmentType.inbound)
                            {
                                ship.steps.arrived ??= s.time;
                                ship.steps.recorded ??= ship.steps.confirmed ?? s.time;
                            }
                            if (!Format.IsSet(t.waitStartAt)) t.waitStartAt = s.time;
                            // time it lost on the public road (traffic events), and to the weather
                            if (t.delayMinutes > 0) DelaySystem.AddDelay(s, t, DelayCause.road, t.delayMinutes * SIM_SECONDS_PER_GAME_MINUTE);
                            if ((t.weatherMinutes ?? 0) != 0) DelaySystem.AddDelay(s, t, DelayCause.weather, t.weatherMinutes.Value * SIM_SECONDS_PER_GAME_MINUTE);
                            ctx.fx.Add(new SoundEffect { id = SoundId.click });
                        }
                        return;
                    }
                    if (t.assignedDock != null && !t.hold)
                    {
                        var d = s.docks[t.assignedDock];
                        if (d != null && d.status != DockStatus.offline && (d.truckId == null || d.truckId == t.id || FollowerMayGo(s, d, t)))
                        {
                            DispatchToDock(ctx, t);
                            return;
                        }
                        // its dock is busy: wait in staging instead of blocking the gate
                        if (SendToStall(ctx, t)) return;
                    }
                    // the guided shift's delivery waits at the gate for the player; once the shift has handed the yard over,
                    // the clients' trucks come in behind it, so it waits in staging like any other
                    if (t.tutorial && s.tutorial.handoverAt == null)
                    {
                        t.note = "Waiting for your dock assignment";
                        return;
                    }
                    double waited = s.time - t.timer;
                    if (t.hold || waited >= TRUCK.gateDecisionWindow)
                    {
                        if (SendToStall(ctx, t)) return;
                        t.note = "Staging is full: waiting at the gate";
                    }
                    else
                    {
                        t.note = "Checked in, waiting for a dock";
                    }
                    return;
                }
                case TruckStatus.queued:
                {
                    if (t.stall == null)
                    {
                        // waiting on the north dock lane for a hub's inbound door: back in once it is this truck's
                        if (TruckAtRest(t) == AtApproach && t.assignedDock != null)
                        {
                            var dd = s.docks[t.assignedDock];
                            if (dd != null && dd.status != DockStatus.offline && dd.truckId == t.id) DispatchToDock(ctx, t);
                            else t.note = dd != null ? $"Waiting on the north lane for {DockName(dd)}" : "Waiting on the north lane";
                        }
                        return;
                    }
                    if (t.assignedDock != null && !t.hold)
                    {
                        var d = s.docks[t.assignedDock];
                        if (d != null && d.status != DockStatus.offline && (d.truckId == null || d.truckId == t.id || FollowerMayGo(s, d, t)))
                        {
                            DispatchToDock(ctx, t);
                            return;
                        }
                        t.note = d?.status == DockStatus.offline ? $"{DockName(d)} is offline" : d != null ? $"Queued for {DockName(d)}" : "Queued for a dock";
                    }
                    else
                    {
                        t.note = t.hold ? "On hold in staging" : WaitingForDockNote(s, t);
                    }
                    return;
                }
                case TruckStatus.leaving:
                {
                    // stopped at the exit barrier for check-out
                    if (s.time - t.timer >= TRUCK.exitCheckTime * StaffSystem.GateFactor(s)) LeaveSite(ctx, t);
                    return;
                }
                default:
                    return;
            }
        }

        static void LeaveSite(SimContext ctx, Truck t)
        {
            var s = ctx.s;
            if (Format.IsSet(t.gateInAt))
            {
                double minutes = (s.time - t.gateInAt) / SIM_SECONDS_PER_GAME_MINUTE;
                s.metrics.turnaroundSamples.Add(minutes);
                if (s.metrics.turnaroundSamples.Count > 24) s.metrics.turnaroundSamples.RemoveAt(0);
                s.metrics.waitSamples.Add(t.waitTotal / SIM_SECONDS_PER_GAME_MINUTE);
                if (s.metrics.waitSamples.Count > 24) s.metrics.waitSamples.RemoveAt(0);
            }
            if (t.direction == TruckDirection.outbound) s.metrics.outboundTrucksToday++;
            else s.metrics.inboundTrucksToday++;
            var sh = s.shipments[t.shipmentId];
            if (sh != null && sh.type == ShipmentType.outbound && sh.status != ShipmentStatus.delivered && sh.status != ShipmentStatus.cancelled)
            {
                sh.status = ShipmentStatus.inTransit;
                sh.steps.transit = s.time;
                if (sh.steps.loaded == null) sh.steps.loaded = s.time;
                // shipping and documenting: logistics coordinators send its documents and tracking to the customer
                if (OfficeEffects.Of(s).advised && !sh.collection) sh.tracking = true;
                sh.deliverAt = s.time + sh.transitTime;
                // round 7: a client with back orders has what a short order went without follow on a second truck (BackOrders)
                BackOrders.OnDeparture(ctx, sh, t);
            }
            // 3.0: the turn east crosses the entry lane's mouth, where a lorry at the entry barrier stands out over the road
            // and arrivals turn in: with a truck there it would sweep, the truck turns west instead (off the map either way)
            if (t.exitSide > 0 && YardRightOfWay.EastTurnBlocked(s, t)) t.exitSide = -1;
            t.motion = MakeMotion(TruckRoutes.ExitToRoad(t.pts[0], t.exitSide), false, OnArrive.despawn);
            t.note = t.direction == TruckDirection.outbound ? $"On the way to {t.destination}" : "Returning to the carrier";
            if (t.direction == TruckDirection.outbound) SetTruckStatus(t, TruckStatus.inTransit, s.time);
        }

        static void Despawn(SimContext ctx, Truck t)
        {
            var s = ctx.s;
            foreach (var pid in t.cargo) s.pallets.Remove(pid);
            t.cargo = new List<string>();
            foreach (var d in s.docks.ValuesInPlace)
            {
                d.queue = d.queue.Filter(q => q != t.id);
                if (d.truckId == t.id)
                {
                    d.truckId = null;
                    if (d.status != DockStatus.offline) d.status = DockStatus.available;
                }
            }
            if (t.stall != null && s.stalls[t.stall.Value] == t.id) s.stalls[t.stall.Value] = null;
            if (s.gate.entryTruck == t.id) s.gate.entryTruck = null;
            s.trucks.Remove(t.id);
        }

        static void Arrive(SimContext ctx, Truck t)
        {
            var s = ctx.s;
            var m = t.motion;
            var spec = Helpers.SpecOf(t);
            t.motion = null;
            t.speed = 0;
            switch (m.onArrive)
            {
                case OnArrive.gateStop:
                    SetTruckStatus(t, TruckStatus.waitingAtGate, s.time);
                    s.gate.entryTruck = t.id;
                    t.note = "Checking in at the gate";
                    break;
                case OnArrive.stallPark:
                    if (t.stall != null) t.pts = TruckRoutes.StallChain(spec, t.stall.Value);
                    SetTruckStatus(t, TruckStatus.queued, s.time);
                    if (!Format.IsSet(t.waitStartAt)) t.waitStartAt = s.time;
                    break;
                case OnArrive.dockApproach:
                {
                    var d = t.assignedDock != null ? s.docks[t.assignedDock] : null;
                    if (d != null && d.truckId != null && d.truckId != t.id)
                    {
                        var holder = s.trucks[d.truckId];
                        bool settled = holder != null && (holder.status == TruckStatus.docking || Helpers.IsDockedStatus(holder) || holder.clearingDock == d.id || holder.status == TruckStatus.leaving);
                        if (holder != null && !settled)
                        {
                            // a follower here before the door's own truck (which would otherwise wait behind it for ever): the door
                            // is its, and the other backs in after it
                            var rest = d.queue.Filter(q => q != t.id && q != holder.id);
                            rest.Insert(0, holder.id);
                            d.queue = rest;
                        }
                        else
                        {
                            // the door is still another truck's: wait here on the north dock lane for it (FollowerMayGo)
                            SetTruckStatus(t, TruckStatus.queued, s.time);
                            t.note = $"Waiting on the north lane for {DockName(d)}";
                            if (!Format.IsSet(t.waitStartAt)) t.waitStartAt = s.time;
                            break;
                        }
                    }
                    if (d != null && d.truckId != t.id)
                    {
                        d.truckId = t.id;
                        if (d.status != DockStatus.offline) d.status = DockStatus.reserved;
                        d.queue = d.queue.Filter(q => q != t.id);
                    }
                    StartReverse(ctx, t);
                    break;
                }
                case OnArrive.docked:
                {
                    t.pts = TruckRoutes.DockedChain(spec, m.dockX, t.assignedDock != null ? DockDir(t.assignedDock) : 1);
                    t.dockedAt = s.time;
                    t.lastProgressAt = s.time;
                    SetTruckStatus(t, t.direction == TruckDirection.inbound ? TruckStatus.unloading : TruckStatus.loading, s.time);
                    var d = t.assignedDock != null ? s.docks[t.assignedDock] : null;
                    if (d != null)
                    {
                        if (d.status != DockStatus.offline) d.status = DockStatus.occupied;
                        d.trucksToday++;
                    }
                    var sh = s.shipments[t.shipmentId];
                    if (sh != null)
                    {
                        sh.dockId = t.assignedDock;
                        if (sh.type == ShipmentType.inbound) sh.status = ShipmentStatus.unloading;
                    }
                    t.note = t.direction == TruckDirection.inbound ? "Docked, waiting for forklifts" : "Docked, loading";
                    ctx.fx.Add(new SoundEffect { id = SoundId.loadClunk, x = m.dockX, z = t.assignedDock != null ? DockWallZ(t.assignedDock) + DockDir(t.assignedDock) : -13 });
                    break;
                }
                case OnArrive.exitGate:
                    t.timer = s.time;
                    t.note = "Checking out";
                    break;
                case OnArrive.despawn:
                    Despawn(ctx, t);
                    break;
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Driving
        // -------------------------------------------------------------------------------------------------------------

        sealed class Hit
        {
            public double d;
            public string id;
            public Truck truck;
        }

        static void Drive(SimContext ctx, Truck t, List<Truck> all)
        {
            var s = ctx.s;
            double dt = ctx.dt;
            var mods = ctx.mods;
            var m = t.motion;
            var spec = Helpers.SpecOf(t);
            double total = m.cum[m.cum.Count - 1];
            double remaining = Math.Max(0, total - m.s);
            var lead = m.reverse ? t.pts[t.pts.Count - 1] : t.pts[0];
            bool onRoad = lead.z > LANES.road.z - LANES.road.half - 1.5;

            // YT-1 standing beside the door guides a reversing truck in faster (and it gets going sooner)
            double assist = m.reverse && t.status == TruckStatus.docking && YardSystem.TractorAssisting(s, t.assignedDock) ? YardSystem.TRACTOR.assist : 1;
            double vmax = m.reverse ? TRUCK.reverseSpeed * mods.docking * assist : onRoad ? TRUCK.roadSpeed * mods.roadSpeed : TRUCK.yardSpeed * mods.yardSpeed;
            if (!m.reverse)
            {
                double turn = MathUtil.TurnAhead(m.path, m.cum, m.s, 10);
                vmax = Math.Min(vmax, MathUtil.Lerp(vmax, 2.6, MathUtil.Clamp(turn / (Math.PI / 2), 0, 1)));
            }
            // 3.0: backing up to let another truck past (YardRightOfWay)
            if (t.backTo != null && !m.reverse)
            {
                YardRightOfWay.Back(ctx, t, all);
                return;
            }
            string ghostOf = s.time < t.ghostUntil ? t.ghostOf : null;
            var tractor = s.yard?.tractor;
            var hit = ObstacleAhead(t, spec, m, all, ghostOf, tractor);
            if (tractor != null && ghostOf != tractor.id)
            {
                double reach = Math.Min(16, (t.speed * t.speed) / (2 * TRUCK.decel) + TRUCK.followGap + 4);
                double d = TractorInSweep(t, tractor, reach);
                if (d < (hit?.d ?? double.PositiveInfinity)) hit = new Hit { d = d, id = tractor.id, truck = null };
            }
            // 3.0: hold short where another truck about to cross or join this one's way has the right of way
            bool giving = false;
            if (ghostOf == null)
            {
                var give = YardRightOfWay.GateHold(s, t, all) ?? YardRightOfWay.GiveWay(s, t, all, hit?.d ?? double.PositiveInfinity);
                if (give != null && give.d < (hit?.d ?? double.PositiveInfinity))
                {
                    hit = new Hit { d = give.d, id = give.truck.id, truck = give.truck };
                    giving = true;
                }
            }
            double obstacle = hit != null ? hit.d : double.PositiveInfinity;
            double endStop = Math.Sqrt(2 * TRUCK.decel * remaining) + 0.4;
            double obsStop = double.IsPositiveInfinity(obstacle) ? double.PositiveInfinity : Math.Sqrt(2 * TRUCK.decel * Math.Max(0, obstacle - TRUCK.followGap));
            double target = Math.Min(vmax, Math.Min(endStop, obsStop));
            if (t.speed < target) t.speed = Math.Min(target, t.speed + TRUCK.accel * assist * dt);
            else t.speed = Math.Max(target, t.speed - TRUCK.decel * 1.6 * dt);

            // 3.0: never into another truck. The checks above look along the lead's way; a trailer cutting in on a turn or a
            // cab swinging out as it reverses could still sweep into a truck beside it. It stops before it would touch one
            // (and is held by it, for the right-of-way rules).
            // Near the end of its path the trailing axles are also pulled onto the line behind the lead every tick, moving or
            // not (AdvanceChain's final-approach assist): standing still, that pull is held back while it would touch.
            double step = Math.Min(t.speed * dt, remaining);
            bool hold = false;
            if (step > 1e-9 || remaining < FINAL_APPROACH)
            {
                var next = NextBody(t, spec, m, step);
                var touch = YardRightOfWay.NewTouch(t, next, all, ghostOf);
                if (touch != null && step > 1e-9)
                {
                    t.speed = 0;
                    hit = new Hit { d = 0, id = touch.id, truck = touch };
                    obsStop = 0;
                    giving = false;
                }
                hold = touch != null;
            }

            // 3.0: held a few metres short of where it would start to reverse onto its door (a truck waiting for the next door
            // stands there): it reverses in from where it is, as a driver would, instead of waiting for the spot
            if (hit != null && obsStop < 0.2 && m.onArrive == OnArrive.dockApproach && remaining < YardRightOfWay.RIGHT_OF_WAY.reverseShort
                && t.blockedFor + dt > YardRightOfWay.RIGHT_OF_WAY.reverseShortAfter)
            {
                t.blockedFor = 0;
                t.blockedBy = null;
                t.yielding = null;
                Arrive(ctx, t);
                return;
            }
            if (hit != null && obsStop < 0.2 && remaining > 0.3)
            {
                t.blockedFor += dt;
                t.blockedBy = hit.id;
                t.yielding = giving ? true : (bool?)null;
                // The yard tractor normally backs off a truck it holds up (YardSystem); passing through it is the last resort.
                // A give-way, a line at the barrier or the exit, a truck reversing onto a door: each is waited out. Only a
                // ring of trucks each held by the next is a lock: one of them backs up (YardRightOfWay.Resolve), and only a
                // lock nobody can back out of, or a truck parked in the way for a minute, is passed through as before 3.0.
                bool pass = hit.truck == null ? t.blockedFor > TRUCK.ghostAfter : !giving && YardRightOfWay.Resolve(ctx, t, hit.truck, all, SingleFile(t, hit.truck));
                if (pass)
                {
                    t.ghostUntil = s.time + 4;
                    t.ghostOf = hit.id;
                    t.blockedFor = 0;
                    t.blockedBy = null;
                    t.yielding = null;
                }
            }
            else if (hit != null && obsStop < 0.2)
            {
                // Held by a vehicle a hand's breadth short of the end of its path: it has all but arrived, so it is not
                // named as anyone's blocker, but after the same wait it creeps the last bit through. Without this a truck
                // that pulled up 17 cm short of its dock never started to reverse, and the trucks round it, each waiting
                // on the next, held the yard all night (audit 2.10: spot-market, grow8 player, seed 2, day 4 19:10). The
                // yard tractor is named, though: it backs off a truck it holds up (YardSystem.Run), as on the rest of a path.
                t.blockedFor += dt;
                t.blockedBy = hit.truck == null ? hit.id : null;
                if (t.blockedFor > TRUCK.ghostAfter)
                {
                    t.ghostUntil = s.time + 4;
                    t.ghostOf = hit.id;
                    t.blockedFor = 0;
                }
            }
            else
            {
                t.blockedFor = 0;
                t.blockedBy = null;
                t.yielding = null;
            }

            double ds = Math.Min(t.speed * dt, remaining);
            m.s += ds;
            if (!hold) AdvanceChain(t.pts, spec, m, m.s, ds);
            if (m.s >= total - 1e-3) Arrive(ctx, t);
        }

        /// <summary>Put the lead point at distance `at` along the path (having moved `ds`) and drag the rest of the chain `pts` behind it.</summary>
        static void AdvanceChain(List<Vec2> pts, TruckSpec spec, TruckMotion m, double at, double ds)
        {
            var smp = MathUtil.SampleAt(m.path, m.cum, at);
            int n = pts.Count;
            var links = spec.links;
            double total = m.cum[m.cum.Count - 1];
            double kappa = m.reverse ? 2.2 : 0.7;
            if (!m.reverse)
            {
                pts[0] = smp.p;
                var dir = smp.t;
                for (int i = 1; i < n; i++)
                {
                    pts[i] = MathUtil.DragFollower(pts[i - 1], pts[i], links[i - 1], dir, kappa, ds);
                    dir = MathUtil.Norm(MathUtil.Sub(pts[i - 1], pts[i]));
                }
            }
            else
            {
                pts[n - 1] = smp.p;
                var dir = smp.t; // direction of travel of the rear
                for (int i = n - 2; i >= 0; i--)
                {
                    pts[i] = MathUtil.DragFollower(pts[i + 1], pts[i], links[i], dir, kappa, ds);
                    dir = MathUtil.Norm(MathUtil.Sub(pts[i + 1], pts[i]));
                }
            }
            // Final-approach assist: pull the trailing points onto the straight line behind the lead.
            double remaining = total - at;
            if (remaining < FINAL_APPROACH)
            {
                var end = MathUtil.SampleAt(m.path, m.cum, total);
                double w = m.docking ? MathUtil.Smoothstep(9, 0, remaining) * 0.35 : MathUtil.Smoothstep(9, 0, remaining) * 0.12;
                if (w > 0)
                {
                    int leadIdx = m.reverse ? n - 1 : 0;
                    int step = m.reverse ? -1 : 1;
                    double acc = 0;
                    for (int k = 1; k < n; k++)
                    {
                        int idx = leadIdx + step * k;
                        acc += links[m.reverse ? idx : idx - 1];
                        double ix = pts[leadIdx].x - end.t.x * acc;
                        double iz = pts[leadIdx].z - end.t.z * acc;
                        var p = pts[idx];
                        pts[idx] = new Vec2(p.x + (ix - p.x) * w, p.z + (iz - p.z) * w);
                    }
                }
            }
        }

        /// <summary>The last metres of a path over which AdvanceChain pulls the trailing axles in line behind the lead.</summary>
        const double FINAL_APPROACH = 9;

        [ThreadStatic] static List<Vec2> nextChain, nextBody;

        /// <summary>The truck's outline (bumper to bumper) after its next `step` metres, as Drive() will move it (a scratch list).</summary>
        static List<Vec2> NextBody(Truck t, TruckSpec spec, TruckMotion m, double step)
        {
            nextChain ??= new List<Vec2>();
            nextBody ??= new List<Vec2>();
            nextChain.Clear();
            nextChain.AddRange(t.pts);
            AdvanceChain(nextChain, spec, m, m.s + step, step);
            BodyInto(nextChain, spec, nextBody);
            return nextBody;
        }

        /// <summary>The outline (bumper to bumper) of a truck whose axles are `pts`, written into `o`.</summary>
        internal static void BodyInto(List<Vec2> pts, TruckSpec spec, List<Vec2> o)
        {
            int n = pts.Count;
            var f = pts[0];
            var r = pts[n - 1];
            var fd = MathUtil.Norm(MathUtil.Sub(f, pts[1]));
            var rd = MathUtil.Norm(MathUtil.Sub(r, pts[n - 2]));
            o.Clear();
            o.Add(new Vec2(f.x + fd.x * spec.frontOverhang, f.z + fd.z * spec.frontOverhang));
            for (int i = 1; i < n - 1; i++) o.Add(pts[i]);
            o.Add(new Vec2(r.x + rd.x * spec.rearOverhang, r.z + rd.z * spec.rearOverhang));
        }

        /// <summary>Step used to predict a truck's motion: about one tick's travel at yard speed, as Drive() moves it.</summary>
        const double SWEEP_SUBSTEP = 0.15;

        public struct SweepStep
        {
            public double d;
            public List<Vec2> body;
        }

        /// <summary>
        /// The outlines (bumper to bumper) the truck will have over the next `metres` of its path, one every `every`
        /// metres, with the trailer's swing on turns: its motion replayed on a copy, exactly as Drive() will move it.
        /// </summary>
        public static List<SweepStep> TruckSweep(Truck t, double metres, double every = 0.5)
        {
            var o = new List<SweepStep>();
            var m = t.motion;
            if (m == null) return o;
            var spec = Helpers.SpecOf(t);
            double total = m.cum[m.cum.Count - 1];
            var ghost = new List<Vec2>(t.pts);
            double at = m.s;
            double d = 0;
            double mark = every;
            while (d < metres - 1e-9 && at < total - 1e-9)
            {
                double ds = Math.Min(SWEEP_SUBSTEP, Math.Min(total - at, metres - d));
                at += ds;
                d += ds;
                AdvanceChain(ghost, spec, m, at, ds);
                if (d >= mark - 1e-9 || at >= total - 1e-9 || d >= metres - 1e-9)
                {
                    o.Add(new SweepStep { d = d, body = TruckBodyOf(ghost, spec) });
                    mark = d + every;
                }
            }
            return o;
        }

        /// <summary>Clearance a truck keeps from YT-1's body, trailer swing included (m).</summary>
        const double TRACTOR_CLEARANCE = 0.08;

        /// <summary>
        /// Distance along its path the truck can go before any part of it (the trailer swinging out on a turn included)
        /// would touch YT-1, or Infinity. (ObstacleAhead only looks along the path of the lead axle.)
        /// </summary>
        static double TractorInSweep(Truck t, YardTractor tractor, double metres)
        {
            if (tractor == null) return double.PositiveInfinity;
            var lead = t.pts[0];
            if (Math.Abs(tractor.pts[0].x - lead.x) > 32 || Math.Abs(tractor.pts[0].z - lead.z) > 32) return double.PositiveInfinity;
            var yt = YardSystem.TractorBox(tractor);
            double half = Helpers.SpecOf(t).width / 2;
            bool Touching(List<Vec2> body)
            {
                foreach (var b in MathUtil.ChainBoxes(body, half)) if (MathUtil.BoxGap(b, yt) < TRACTOR_CLEARANCE) return true;
                return false;
            }
            // already touching (YT-1 passing through): leave that to the deadlock rules
            if (Touching(TruckBody(t))) return double.PositiveInfinity;
            foreach (var step in TruckSweep(t, metres)) if (Touching(step.body)) return Math.Max(0, step.d - 0.5);
            return double.PositiveInfinity;
        }

        /// <summary>Body segments (bumper to bumper) of a truck for collision tests.</summary>
        public static List<Vec2> TruckBody(Truck t) => TruckBodyOf(t.pts, Helpers.SpecOf(t));

        /// <summary>A truck's scratch for one look at the yard (Truck.bodyCache): its body, and its way ahead (YardRightOfWay).</summary>
        internal sealed class BodyCache
        {
            public readonly List<Vec2> pts = new List<Vec2>(4);
            public readonly List<Vec2> body = new List<Vec2>(4);
            public TruckKind kind;
            public readonly List<Vec2> way = new List<Vec2>(8);
            public TruckMotion wayMotion;
            public double wayS, waySpeed;
            public bool wayNone;
        }

        internal static BodyCache CacheOf(Truck t) => t.bodyCache as BodyCache ?? (BodyCache)(t.bodyCache = new BodyCache());

        /// <summary>
        /// TruckBody without a new list each call: the body built from the truck's axles as they are now, kept until they
        /// move. For a look within one step of the simulation; do not change or keep the list.
        /// </summary>
        internal static List<Vec2> CachedBody(Truck t)
        {
            var c = t.bodyCache as BodyCache;
            if (c == null) t.bodyCache = c = new BodyCache();
            else if (c.kind == t.kind && c.pts.Count == t.pts.Count && c.pts.Count > 0)
            {
                bool same = true;
                for (int i = 0; i < c.pts.Count && same; i++) same = c.pts[i].x == t.pts[i].x && c.pts[i].z == t.pts[i].z;
                if (same) return c.body;
            }
            c.pts.Clear();
            c.pts.AddRange(t.pts);
            c.kind = t.kind;
            BodyInto(t.pts, Helpers.SpecOf(t), c.body);
            return c.body;
        }

        public static List<Vec2> TruckBodyOf(List<Vec2> pts, TruckSpec spec)
        {
            int n = pts.Count;
            var f = pts[0];
            var f2 = pts[1];
            var r = pts[n - 1];
            var r2 = pts[n - 2];
            var fd = MathUtil.Norm(MathUtil.Sub(f, f2));
            var rd = MathUtil.Norm(MathUtil.Sub(r, r2));
            var o = new List<Vec2>(n) { new Vec2(f.x + fd.x * spec.frontOverhang, f.z + fd.z * spec.frontOverhang) };
            for (int i = 1; i < n - 1; i++) o.Add(pts[i]);
            o.Add(new Vec2(r.x + rd.x * spec.rearOverhang, r.z + rd.z * spec.rearOverhang));
            return o;
        }

        /// <summary>
        /// Both trucks are in the same one-way queue (road → gate, or check-out → road), or the one in the way is backing
        /// onto the door both are for (a follower on a hub's north lane waits for it to clear the lane).
        /// </summary>
        static bool SingleFile(Truck t, Truck by)
        {
            bool GateLine(Truck x) => x.status == TruckStatus.approaching || x.status == TruckStatus.waitingAtGate;
            bool ExitLine(Truck x) => x.status == TruckStatus.leaving || x.status == TruckStatus.inTransit;
            bool sameDoor = t.goal is TruckGoalDock a && by.goal is TruckGoalDock b && a.dockId == b.dockId && by.status == TruckStatus.docking;
            return (GateLine(t) && GateLine(by)) || (ExitLine(t) && ExitLine(by)) || sameDoor;
        }

        [ThreadStatic] static List<Other> scratchOthers;

        struct Other
        {
            public List<Vec2> body;
            public double half;
            public string id;
            public Truck truck;
        }

        /// <summary>Distance along our path to the first other vehicle in the way, and which one (`truck` is null for the yard tractor).</summary>
        static Hit ObstacleAhead(Truck t, TruckSpec spec, TruckMotion m, List<Truck> all, string ignore, YardTractor tractor)
        {
            double lookahead = Math.Min(28, (t.speed * t.speed) / (2 * TRUCK.decel) + 9);
            double leadOffset = m.reverse ? spec.rearOverhang : spec.frontOverhang;
            var lead = m.reverse ? t.pts[t.pts.Count - 1] : t.pts[0];
            double myHalf = spec.width / 2;
            List<Vec2> mine = null;
            // A vehicle this truck already stands well inside (the two passed into each other by the deadlock breaker) is
            // no obstacle: waiting for it frees nothing. With a third in the way of both, the one that had passed into the
            // other found it in its way again as soon as its ghost ran out, and the three stood so for good.
            bool Inside(List<Vec2> body, double half) => BodiesInside(mine ??= CachedBody(t), myHalf, body, half);
            var others = scratchOthers ??= new List<Other>();
            others.Clear();
            foreach (var o in all)
            {
                if (o == t || !o.spawned || o.pts.Count == 0 || o.id == ignore) continue;
                if (Math.Abs(o.pts[0].x - lead.x) > 50 || Math.Abs(o.pts[0].z - lead.z) > 50) continue;
                var body = CachedBody(o);
                double half = Helpers.SpecOf(o).width / 2;
                if (Inside(body, half)) continue;
                others.Add(new Other { body = body, half = half, id = o.id, truck = o });
            }
            if (tractor != null && tractor.id != ignore && Math.Abs(tractor.pts[0].x - lead.x) < 40 && Math.Abs(tractor.pts[0].z - lead.z) < 40)
            {
                var body = YardSystem.TractorBody(tractor);
                double half = YardSystem.TRACTOR.width / 2;
                if (!Inside(body, half)) others.Add(new Other { body = body, half = half, id = tractor.id, truck = null });
            }
            if (others.Count == 0) return null;
            double total = m.cum[m.cum.Count - 1];
            for (double d = 0; d <= lookahead; d += 1.1)
            {
                if (m.s + d > total + leadOffset) break;
                var smp = MathUtil.SampleAt(m.path, m.cum, m.s + d);
                var p = new Vec2(smp.p.x + smp.t.x * leadOffset, smp.p.z + smp.t.z * leadOffset);
                var q = new Vec2(smp.p.x + smp.t.x * (leadOffset - 1.2), smp.p.z + smp.t.z * (leadOffset - 1.2));
                foreach (var o in others)
                {
                    for (int i = 1; i < o.body.Count; i++)
                        if (MathUtil.SegSegDist(q, p, o.body[i - 1], o.body[i]) < myHalf + o.half + 0.25) return new Hit { d = d, id = o.id, truck = o.truck };
                }
            }
            return null;
        }

        /// <summary>
        /// Is one body well inside the other: the two centre lines closer than half the two widths together? Only vehicles
        /// that passed into each other get so close (the deadlock breaker lets them); the obstacle test keeps others apart.
        /// </summary>
        static bool BodiesInside(List<Vec2> a, double aHalf, List<Vec2> b, double bHalf)
        {
            double reach = (aHalf + bHalf) / 2;
            for (int i = 1; i < a.Count; i++)
                for (int j = 1; j < b.Count; j++)
                    if (MathUtil.SegSegDist(a[i - 1], a[i], b[j - 1], b[j]) < reach) return true;
            return false;
        }

        static void UpdateBarriers(SimContext ctx, List<Truck> live)
        {
            var s = ctx.s;
            double dt = ctx.dt;
            bool entry = false;
            bool exit = false;
            foreach (var t in live)
            {
                var f = t.pts[0];
                if (Math.Abs(f.x - LANES.spine.north) < 2.5 && f.z > LANES.gateZ - 22 && f.z < LANES.gateZ + 6 && t.checkedIn && t.motion != null) entry = true;
                if (t.status == TruckStatus.leaving || t.status == TruckStatus.inTransit)
                {
                    var tail = t.pts[t.pts.Count - 1];
                    bool Near(Vec2 p) => Math.Abs(p.x - LANES.spine.south) < 3 && Math.Abs(p.z - LANES.gateZ) < 9;
                    if ((Near(f) || Near(tail)) && (t.motion?.onArrive == OnArrive.despawn || s.time - t.timer > TRUCK.exitCheckTime * StaffSystem.GateFactor(s) * 0.5)) exit = true;
                }
            }
            double rate = dt * 1.8;
            s.gate.entryOpen = MathUtil.Clamp(s.gate.entryOpen + (entry ? rate : -rate), 0, 1);
            s.gate.exitOpen = MathUtil.Clamp(s.gate.exitOpen + (exit ? rate : -rate), 0, 1);
        }

        /// <summary>Trucks on site that are waiting (gate, staging or a blocked dock).</summary>
        public static List<Truck> WaitingTrucks(IEnumerable<Truck> trucks) =>
            trucks.Filter(t => Helpers.IsOnSite(t) && (t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued || t.status == TruckStatus.waiting));

        public static double TruckProgress(GameState s, Truck t)
        {
            var sh = s.shipments[t.shipmentId];
            if (sh == null || sh.totalPallets == 0) return 0;
            if (t.direction == TruckDirection.inbound) return MathUtil.Clamp((double)(sh.totalPallets - t.cargo.Count) / sh.totalPallets, 0, 1);
            return MathUtil.Clamp((double)t.cargo.Count / sh.totalPallets, 0, 1);
        }

        /// <summary>Remaining driving distance on the current route (for ETA readouts).</summary>
        public static double RouteRemaining(Truck t)
        {
            if (t.motion == null) return 0;
            return Math.Max(0, t.motion.cum[t.motion.cum.Count - 1] - t.motion.s);
        }
    }
}
