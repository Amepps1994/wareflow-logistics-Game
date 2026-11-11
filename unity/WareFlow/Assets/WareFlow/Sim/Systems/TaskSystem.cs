using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Systems
{
    /// <summary>The lane holding a job back, and why.</summary>
    public sealed class LaneHoldInfo
    {
        public string zone;
        public string why;
    }

    public struct Spot
    {
        public double x;
        public double dir;
    }

    public sealed class ClearSpotInfo
    {
        public double x;
        public string beyond;
        public string before;
    }

    /// <summary>
    /// TaskSystem (the original `systems/taskSystem.ts`): the forklift work queue. Tasks are created by the dock,
    /// shipment and inventory systems or by the player. Every few ticks pending tasks are matched to available forklifts:
    /// highest priority first, and for each task the nearest suitable forklift wins. Destinations that need a slot are
    /// reserved at assignment time. The task is then compiled into primitive forklift steps that the ForkliftSystem runs.
    /// </summary>
    public static class TaskSystem
    {
        // -------------------------------------------------------------------------------------------------------------
        // Priorities
        // -------------------------------------------------------------------------------------------------------------

        static double BasePriority(TaskType t)
        {
            switch (t)
            {
                case TaskType.load: return 62;
                case TaskType.unload: return 58;
                case TaskType.pick: return 48;
                case TaskType.putaway: return 42;
                case TaskType.move: return 70;
                default: return 30;
            }
        }

        public static double TaskPriority(GameState s, TaskType type, Truck truck, Shipment sh)
        {
            double p = BasePriority(type);
            var policy = s.settings.taskPolicy;
            bool inbound = type == TaskType.unload || type == TaskType.putaway;
            bool outbound = type == TaskType.pick || type == TaskType.load;
            if (policy == TaskPolicy.inbound && inbound) p += 18;
            if (policy == TaskPolicy.outbound && outbound) p += 18;
            if (sh?.priority == Priority.rush) p += 30;
            else if (sh?.priority == Priority.express) p += 10;
            if (truck?.priority == true) p += 40;
            // a collection has no deadline: its picks wait behind every order and put-away until its truck is at the door
            if (type == TaskType.pick && sh?.collection == true) p -= 25;
            return p;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Dispatch
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Priority used for dispatch: the stored priority plus live urgency. Picks for a truck that is already on a dock
        /// jump ahead; a planned order also weighs how close its deadline is (for an outbound load, its leave-by time).
        /// </summary>
        public static double EffectivePriority(SimContext ctx, Task task)
        {
            var s = ctx.s;
            double p = task.priority;
            var sh = task.shipmentId != null ? s.shipments[task.shipmentId] : null;
            if (task.type == TaskType.pick && sh?.truckId != null)
            {
                var t = s.trucks[sh.truckId];
                if (t != null && (Helpers.IsDockedStatus(t) || t.status == TruckStatus.docking || t.status == TruckStatus.movingToDock)) p += 22;
            }
            // the longer a truck has stood at its door, the more its work counts (no truck is starved)
            var truck = task.truckId != null ? s.trucks[task.truckId] : null;
            if (truck != null && Helpers.IsDockedStatus(truck) && Format.IsSet(truck.dockedAt)) p += Math.Min(DOCKED_AGING_MAX, Format.GameMinutes(s.time - truck.dockedAt) * DOCKED_AGING_PER_MINUTE);
            // a key account's work goes ahead of other clients' (KeyAccountSystem; nothing at a site that names none)
            p += KeyAccountSystem.KeyBoost(s, sh);
            // frozen goods first, the more urgently the longer they are out of the cold chain (ColdChain)
            p += ColdChain.Urgency(s, task);
            if (ctx.mods.planned && sh != null)
            {
                // an outbound load must be done by its leave-by time, a road trip before the customer's deadline
                double left = Helpers.LeaveBy(sh) - s.time;
                p += Math.Max(0, Math.Min(25, (600 - left) / 24));
            }
            return p;
        }

        /// <summary>Priority a docked truck's jobs gain per game minute at the door, up to a cap.</summary>
        public const double DOCKED_AGING_PER_MINUTE = 0.5;
        public const double DOCKED_AGING_MAX = 20;

        public static bool ForkliftAvailable(GameState s, Forklift f)
        {
            if (f.brokenUntil > s.time || f.taskId != null || f.manual) return false;
            // a charge the player ordered comes before the next job
            if (f.chargeAfterJobSet) return false;
            // nobody aboard (or the driver's shift is over): it takes no new work
            if (!StaffSystem.CanWork(s, f)) return false;
            // its operator is walking round it first (PreUseCheck)
            if (PreUseCheck.Checking(s, f)) return false;
            if (f.battery <= FORKLIFT.criticalBattery) return false;
            // charging forklifts stay put unless nearly full
            if (f.chargerId != null && f.battery < Math.Min(f.chargeTarget != 0 ? f.chargeTarget : FORKLIFT.chargeTarget, 90)) return false;
            // below the charge threshold it goes to charge rather than start another job, if a charger is free
            if (f.chargerId == null && f.battery < WarningSystem.ChargeThreshold(s) && s.chargers.Some(c => c.forkliftId == null)) return false;
            // parking manoeuvres can be interrupted only on the open floor
            if (f.steps.Count > 0 && (f.locks.Count > 0 || f.waitingFor != null)) return false;
            // still driving out of a junction, breaking a jam, or not yet clear of a forklift it drove through
            if (f.steps.Count > 0 && (Junctions.InAnyBox(GetLayout(s), f) || s.time < f.ghostUntil + 1.5 || s.forklifts.Some(o => o != f && Junctions.BodiesOverlap(f, o)))) return false;
            return true;
        }

        static Vec2? PickupPoint(GameState s, SiteLayout L, Task task)
        {
            if (task.from is EndpointTruck et)
            {
                var t = s.trucks[et.truckId];
                if (t?.assignedDock == null) return null;
                return new Vec2(DockX(t.assignedDock), INTERIOR.doorNodeZ);
            }
            if (task.from is EndpointSlot es)
            {
                var def = L.slots[es.slotId];
                return def != null ? new Vec2(def.x, def.z) : (Vec2?)null;
            }
            return null;
        }

        /// <summary>Is the job's pallet still where the job picks it up (on its truck, or in its slot)?</summary>
        static bool AtPickup(Task task, Pallet p)
        {
            if (task.from is EndpointTruck et) return p.loc is PalletOnTruck pt && pt.truckId == et.truckId;
            if (task.from is EndpointSlot es) return p.loc is PalletInSlot ps && ps.slotId == es.slotId;
            return true;
        }

        /// <summary>Can this task start right now? Sets `blockedReason` when it cannot.</summary>
        static bool Assignable(SimContext ctx, Task task)
        {
            var s = ctx.s;
            var L = ctx.L;
            task.blockedReason = "";
            var pallet = task.palletId != null ? s.pallets[task.palletId] : null;
            if (task.palletId != null && pallet == null) return false;
            if (task.dockId != null && s.docks[task.dockId]?.status == DockStatus.offline)
            {
                task.blockedReason = $"Dock {s.docks[task.dockId].number} is offline";
                return false;
            }
            switch (task.type)
            {
                case TaskType.unload:
                {
                    var t = task.truckId != null ? s.trucks[task.truckId] : null;
                    if (t == null || !Helpers.IsDockedStatus(t) || pallet == null || !(pallet.loc is PalletOnTruck)) return false;
                    return true;
                }
                case TaskType.load:
                {
                    var t = task.truckId != null ? s.trucks[task.truckId] : null;
                    if (t == null || !Helpers.IsDockedStatus(t)) return false;
                    return pallet != null && pallet.loc is PalletInSlot;
                }
                case TaskType.pick:
                    // a frozen order is picked to the door: once its truck is on its way in (ColdChain)
                    if (ColdChain.HoldPick(s, task, pallet))
                    {
                        task.blockedReason = "Frozen goods: picked once the truck is on its way in";
                        return false;
                    }
                    return pallet != null && pallet.loc is PalletInSlot pps && L.slots[pps.slotId] != null;
                case TaskType.putaway:
                case TaskType.move:
                case TaskType.recount:
                    return pallet != null && pallet.loc is PalletInSlot ps && L.slots[ps.slotId] != null;
                default:
                    return false;
            }
        }

        /// <summary>Reserve the drop location. Returns false (with a reason) when there is nowhere to go.</summary>
        static bool ResolveDestination(SimContext ctx, Task task)
        {
            var s = ctx.s;
            var L = ctx.L;
            var pallet = task.palletId != null ? s.pallets[task.palletId] : null;
            if (pallet == null) return false;
            void Reserve(string slotId)
            {
                s.slots[slotId].reservedBy = task.id;
                task.destSlot = slotId;
            }
            switch (task.type)
            {
                case TaskType.unload:
                {
                    double dx = task.dockId != null ? DockX(task.dockId) : 0;
                    // with a sorting area a delivery goes into a sort lane first, to be scanned (a full area falls back to the
                    // racks); frozen goods are checked at the door and go straight into the freezer (ColdChain)
                    if (L.sortingArea && pallet.sorted != true && !ColdChain.SkipsSorting(L, pallet))
                    {
                        string lane = Helpers.FindSortSlot(ctx, dx);
                        if (lane != null)
                        {
                            Reserve(lane);
                            return true;
                        }
                    }
                    string slot = SlottingSystem.ChooseStorageSlot(ctx, pallet.sku, dx, INTERIOR.crossZ, pallet.sorted == true);
                    if (slot != null)
                    {
                        Reserve(slot);
                        return true;
                    }
                    string stage = task.dockId != null ? Helpers.FindStageSlot(ctx, task.dockId) : null;
                    if (stage != null)
                    {
                        Reserve(stage);
                        return true;
                    }
                    task.blockedReason = "Storage full: nowhere to put pallets";
                    return false;
                }
                case TaskType.putaway:
                {
                    var def = pallet.loc is PalletInSlot ps ? L.slots[ps.slotId] : null;
                    string slot = SlottingSystem.ChooseStorageSlot(ctx, pallet.sku, def?.x ?? 0, INTERIOR.crossZ, pallet.sorted == true);
                    if (slot == null)
                    {
                        task.blockedReason = "Storage full";
                        return false;
                    }
                    Reserve(slot);
                    return true;
                }
                case TaskType.pick:
                {
                    var sh = task.shipmentId != null ? s.shipments[task.shipmentId] : null;
                    if (sh == null) return false;
                    var t = sh.truckId != null ? s.trucks[sh.truckId] : null;
                    // straight onto its truck once that is locked on at the door (DockLock), else to the staging lane
                    if (t != null && Helpers.IsDockedStatus(t) && t.assignedDock != null && s.docks[t.assignedDock]?.status != DockStatus.offline && DockLock.Open(s, t))
                    {
                        task.to = new EndpointTruck(t.id);
                        task.truckId = t.id;
                        task.dockId = t.assignedDock;
                        task.destSlot = null;
                        return true;
                    }
                    string dock = sh.plannedDock ?? L.docks[0].id;
                    // staged in its door's lane; at the hub an order whose truck is not on site yet overflows into the holding
                    // strip when its door's lane is full, so a full lane never stops the picking
                    string stage = Helpers.FindStageSlot(ctx, dock) ?? (L.holdSlotIds.Count > 0 && (t == null || !Helpers.IsOnSite(t)) ? Helpers.FindHoldSlot(ctx, DockX(dock)) : null);
                    if (stage == null)
                    {
                        task.blockedReason = L.holdSlotIds.Count > 0 ? "Staging lanes and the holding strip are full" : "Staging lanes are full";
                        return false;
                    }
                    task.to = new EndpointOutbound(sh.id);
                    Reserve(stage);
                    return true;
                }
                case TaskType.load:
                    return true;
                case TaskType.move:
                {
                    if (task.destSlot != null)
                    {
                        var st = s.slots[task.destSlot];
                        if (st == null || st.palletId != null || (st.reservedBy != null && st.reservedBy != task.id))
                        {
                            task.blockedReason = "Destination is occupied";
                            return false;
                        }
                        st.reservedBy = task.id;
                        return true;
                    }
                    return task.to is EndpointTruck;
                }
                case TaskType.recount:
                    return true;
                default:
                    return false;
            }
        }

        sealed class Queued
        {
            public Task t;
            public double p;
            public string d;
        }

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            // drop stale tasks whose pallet vanished (truck left etc.), or has already gone where the job would take it from
            foreach (var task in s.tasks.Values)
            {
                if (task.status != TaskStatus.pending || task.palletId == null) continue;
                var p = s.pallets[task.palletId];
                if (p == null)
                {
                    if (task.destSlot != null && s.slots[task.destSlot]?.reservedBy == task.id) s.slots[task.destSlot].reservedBy = null;
                    s.tasks.Remove(task.id);
                }
                else if (!(p.loc is PalletOnForklift) && !AtPickup(task, p)) CancelTask(s, task);
            }
            if (s.tick % 6 != 0) return;
            // Forklifts in each lane or with it still ahead of them, and the jobs a full or shut lane holds back
            // (LANE_ADMIT), judged every round whether or not a forklift is free, so the job list and the dock panels say why a job waits.
            var claims = LaneClaims(s);
            foreach (var t in s.tasks.Values)
            {
                if (t.status != TaskStatus.pending) continue;
                var pick = PickupPoint(s, ctx.L, t);
                if (pick != null) HoldBack(ctx, claims, t, pick.Value);
            }
            var available = s.forklifts.Values.Filter(f => ForkliftAvailable(s, f));
            if (available.Count == 0) return;
            // forklifts already working each dock lane (see DOCK_LANE)
            var atDock = new Dictionary<string, int>();
            foreach (var t in s.tasks.ValuesInPlace)
            {
                if (t.status != TaskStatus.active) continue;
                string d = LaneOf(s, t);
                if (d != null) atDock[d] = (atDock.TryGetValue(d, out var n) ? n : 0) + 1;
            }
            var queue = new List<Queued>();
            foreach (var t in s.tasks.ValuesInPlace) if (t.status == TaskStatus.pending) queue.Add(new Queued { t = t, p = EffectivePriority(ctx, t), d = LaneOf(s, t) });
            // A forklift that has started loading a truck keeps loading it: its next job is that truck's next cage that is
            // ready at the door, ahead of everything else, until the truck is loaded or nothing more is ready for it.
            foreach (var f in new List<Forklift>(available))
            {
                if (f.loadingTruck == null) continue;
                var t = s.trucks[f.loadingTruck];
                if (t == null || !Helpers.IsDockedStatus(t) || t.assignedDock == null)
                {
                    f.loadingTruck = null;
                    continue;
                }
                Queued best = null;
                foreach (var q in queue)
                {
                    if (q.t.type != TaskType.load || !(q.t.to is EndpointTruck qt) || qt.truckId != t.id) continue;
                    if (q.t.manual && q.t.forkliftId != null && q.t.forkliftId != f.id) continue;
                    // (round 7: its side of the work: ForkliftRoles)
                    if (!ForkliftRoles.Takes(f, q.t)) continue;
                    if (!Assignable(ctx, q.t) || PickupPoint(s, ctx.L, q.t) == null) continue;
                    if (best == null || q.p > best.p || (q.p == best.p && q.t.createdAt < best.t.createdAt)) best = q;
                }
                if (best == null || !ResolveDestination(ctx, best.t))
                {
                    f.loadingTruck = null;
                    continue;
                }
                StartTask(ctx, f, best.t);
                available.RemoveAt(available.IndexOf(f));
                queue.RemoveAt(queue.IndexOf(best));
                string lane = LaneOf(s, best.t);
                if (lane != null) atDock[lane] = (atDock.TryGetValue(lane, out var n) ? n : 0) + 1;
                foreach (var z in PlannedLanes(f)) claims[z] = (claims.TryGetValue(z, out var c) ? c : 0) + 1;
            }
            double Rank(Queued x) => x.p - (x.d != null ? LanePenalty(atDock.TryGetValue(x.d, out var n) ? n : 0) : 0);
            while (available.Count > 0 && queue.Count > 0)
            {
                int bi = 0;
                for (int i = 1; i < queue.Count; i++)
                {
                    var a = queue[i];
                    var b = queue[bi];
                    double diff = Rank(a) - Rank(b);
                    if (diff > 0 || (diff == 0 && a.t.createdAt < b.t.createdAt)) bi = i;
                }
                var picked = queue[bi];
                queue.RemoveAt(bi);
                var task = picked.t;
                string lane = picked.d;
                // a door with its forklifts on its work already takes no more for now: a third would only stand on the cross
                // aisle, where there is seldom room to wait near the door
                if (lane != null && (atDock.TryGetValue(lane, out var working) ? working : 0) >= ForkliftsPerDoor(s)) continue;
                if (!Assignable(ctx, task)) continue;
                var pick = PickupPoint(s, ctx.L, task);
                if (pick == null) continue;
                // A lane already taken by as many forklifts as it can take, or shut by a breakdown, admits no more work for
                // now: the job waits here instead and the forklift takes other work.
                if (HoldBack(ctx, claims, task, pick.Value)) continue;
                // nearest suitable forklift (smart dispatch also weighs battery)
                Forklift bestF = null;
                double bestScore = double.PositiveInfinity;
                foreach (var f in available)
                {
                    if (task.manual && task.forkliftId != null && task.forkliftId != f.id) continue;
                    // round 7: a forklift on goods in or goods out takes only that side's jobs (ForkliftRoles)
                    if (!ForkliftRoles.Takes(f, task)) continue;
                    double score = Math.Abs(f.x - pick.Value.x) + Math.Abs(f.z - pick.Value.z);
                    if (ctx.mods.smart) score += (100 - f.battery) * 0.35;
                    if (f.chargerId != null) score += 25;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestF = f;
                    }
                }
                if (bestF == null) continue;
                if (!ResolveDestination(ctx, task)) continue;
                StartTask(ctx, bestF, task);
                available.RemoveAt(available.IndexOf(bestF));
                if (lane != null) atDock[lane] = (atDock.TryGetValue(lane, out var n) ? n : 0) + 1;
                foreach (var z in PlannedLanes(bestF)) claims[z] = (claims.TryGetValue(z, out var c) ? c : 0) + 1;
            }
        }

        /// <summary>Is the lane a job's pick-up point lies in full: one forklift inside and one queueing for it?</summary>
        static bool LaneBusy(SimContext ctx, Vec2 pick)
        {
            var s = ctx.s;
            string zone = NavGraph.NearestNode(ctx.L, pick.x, pick.z).zone;
            if (!NavGraph.IsLockedZone(zone) || s.locks[zone] == null) return false;
            var q = s.lockQueue[zone];
            return q != null && q.Any(id => s.forklifts[id]?.waitingFor == zone);
        }

        /// <summary>Forklifts a lane admits work for at once: the one inside it and one on its way or queueing at its mouth.</summary>
        public const int LANE_ADMIT = 2;

        /// <summary>A test switch, never changed by the game: false brings back 1.10.0's admission (see the original).</summary>
        public static bool ADMISSION_ownDoorRule = true;

        /// <summary>Lanes a forklift's plan still has to queue for (not those it holds), once each.</summary>
        public static List<string> PlannedLanes(Forklift f)
        {
            var o = new List<string>();
            for (int k = f.stepIndex; k < f.steps.Count; k++)
                if (f.steps[k] is StepAcquire a && !f.locks.Contains(a.zone) && !o.Contains(a.zone)) o.Add(a.zone);
            return o;
        }

        /// <summary>For every lane: the forklift inside it (if any) and those with it still ahead in their plans.</summary>
        public static Dictionary<string, int> LaneClaims(GameState s)
        {
            var o = new Dictionary<string, int>();
            foreach (var kv in s.locks) if (s.forklifts[kv.Value] != null) o[kv.Key] = 1;
            foreach (var f in s.forklifts.ValuesInPlace) foreach (var z in PlannedLanes(f)) o[z] = (o.TryGetValue(z, out var n) ? n : 0) + 1;
            return o;
        }

        /// <summary>
        /// Hold a job back in the list while a lane it needs cannot take another forklift, saying why, and let it go
        /// (forgetting the reason) once it can. True while it is held.
        /// </summary>
        static bool HoldBack(SimContext ctx, Dictionary<string, int> claims, Task task, Vec2 pick)
        {
            if (task.manual) return LaneBusy(ctx, pick);
            var full = CrowdedLane(ctx, claims, task, pick);
            if (full != null)
            {
                task.heldBy = full.zone;
                task.blockedReason = full.why;
                return true;
            }
            if (!string.IsNullOrEmpty(task.heldBy))
            {
                task.heldBy = null;
                task.blockedReason = "";
            }
            return false;
        }

        /// <summary>
        /// The lane a job would have to queue for that cannot take it yet, and why: shut by a forklift broken down inside
        /// it, or already taken by as many forklifts as it admits. Null when it can go.
        /// </summary>
        static LaneHoldInfo CrowdedLane(SimContext ctx, Dictionary<string, int> claims, Task task, Vec2 pick)
        {
            var s = ctx.s;
            var L = ctx.L;
            LaneHoldInfo Check(string zone)
            {
                string holderId = s.locks[zone];
                var holder = holderId != null ? s.forklifts[holderId] : null;
                if (holder != null && holder.brokenUntil > s.time + BROKEN_LANE_WAIT)
                    return new LaneHoldInfo { zone = zone, why = $"{LaneLabel(zone)} is shut: {holder.id} has broken down in it (back in service at {Format.ClockString(holder.brokenUntil)})" };
                int n = claims.TryGetValue(zone, out var c) ? c : 0;
                // A truck's own work at the door it stands at keeps 1.9's rule there: held only while one forklift is inside
                // and another queueing.
                if (ADMISSION_ownDoorRule && zone == OwnDoorLane(s, task))
                {
                    var q = s.lockQueue[zone];
                    bool queued = s.locks[zone] != null && q != null && q.Any(id => s.forklifts[id]?.waitingFor == zone);
                    return queued ? new LaneHoldInfo { zone = zone, why = $"{LaneLabel(zone)} has a forklift in it and another queueing: the job starts when one is through" } : null;
                }
                if (n >= LANE_ADMIT) return new LaneHoldInfo { zone = zone, why = $"{LaneLabel(zone)} has {n} forklifts in it or on their way, all it takes at once: the job starts when one is through" };
                return null;
            }
            string z0 = NavGraph.NearestNode(L, pick.x, pick.z).zone;
            var here = NavGraph.IsLockedZone(z0) ? Check(z0) : null;
            if (here != null) return here;
            // a delivery goes to a sort lane first (ResolveDestination), when there is one free
            var pallet = task.palletId != null ? s.pallets[task.palletId] : null;
            if (task.type == TaskType.unload && L.sortingArea && pallet != null && pallet.sorted != true) return Check("sort");
            return null;
        }

        /// <summary>The lane of the door where the truck a job serves stands (its load or unload, or a pick going onto it), if it does.</summary>
        static string OwnDoorLane(GameState s, Task task)
        {
            var sh = task.shipmentId != null ? s.shipments[task.shipmentId] : null;
            string id = task.truckId ?? (task.type == TaskType.pick ? sh?.truckId : null);
            var t = id != null ? s.trucks[id] : null;
            return t != null && Helpers.IsDockedStatus(t) && t.assignedDock != null ? $"dock:{t.assignedDock}" : null;
        }

        /// <summary>The lane holding an automatic job back now, and why, as dispatch judges it with these claims (null: it may go).</summary>
        public static LaneHoldInfo LaneHold(SimContext ctx, Dictionary<string, int> claims, Task task)
        {
            var pick = PickupPoint(ctx.s, ctx.L, task);
            return pick != null ? CrowdedLane(ctx, claims, task, pick.Value) : null;
        }

        /// <summary>Seconds of a repair still to run for which a lane with a broken-down forklift in it counts as shut.</summary>
        public const double BROKEN_LANE_WAIT = 6;

        /// <summary>"Dock 2's lane", "Aisle 3", "The sorting area".</summary>
        static string LaneLabel(string zone)
        {
            if (zone == "sort") return "The sorting area";
            if (zone == "sort2") return "The sorting area's east lane";
            if (zone == "hold") return "The holding strip";
            // as the forklift panel names them (ui-model/waiting's laneTitle)
            if (zone.StartsWith("dock:", StringComparison.Ordinal)) return $"Dock {zone.Substring(Math.Min(6, zone.Length))}'s lane";
            if (zone.StartsWith("aisle:", StringComparison.Ordinal)) return $"Aisle {zone.Substring(Math.Min(7, zone.Length))}";
            if (zone == "cold") return "The cold room";
            if (zone == "hazard") return "The hazard cage";
            return "Its lane";
        }

        /// <summary>A dock lane takes one forklift at a time: from the second forklift on, further work at that door ranks lower.</summary>
        public const int DOCK_LANE_comfortable = 2;
        public const double DOCK_LANE_penalty = 14;

        /// <summary>Forklifts a door takes on its work at once: the site's setting (1 or 2), two for a save from before it.</summary>
        public static int ForkliftsPerDoor(GameState s) => s.settings.forkliftsPerDoor == 1 ? 1 : DOCK_LANE_comfortable;

        /// <summary>Priority lost by a job at a door that `working` forklifts are already serving.</summary>
        public static double LanePenalty(int working) => Math.Max(0, working - DOCK_LANE_comfortable + 1) * DOCK_LANE_penalty;

        /// <summary>The dock lane a task works in (a truck door or a staging lane), if any.</summary>
        public static string LaneOf(GameState s, Task task)
        {
            if (task.dockId != null) return task.dockId;
            if (task.type == TaskType.pick && task.shipmentId != null) return s.shipments[task.shipmentId]?.plannedDock;
            return null;
        }

        public static void StartTask(SimContext ctx, Forklift f, Task task)
        {
            var s = ctx.s;
            task.status = TaskStatus.active;
            task.forkliftId = f.id;
            task.startedAt = s.time;
            task.blockedReason = "";
            task.heldBy = null;
            f.taskId = task.id;
            if (f.chargerId != null) LeaveCharger(s, f);
            SlottingSystem.NoteTripStart(s, f, task.id, task.type);
            var steps = CompileTaskSteps(ctx, f, task);
            f.steps = steps;
            f.stepIndex = 0;
            f.stepProgress = 0;
        }

        /// <summary>Leave whatever lane queue the forklift is in.</summary>
        public static void LeaveQueue(GameState s, Forklift f)
        {
            if (f.waitingFor == null) return;
            var q = s.lockQueue[f.waitingFor] ?? new List<string>();
            s.lockQueue[f.waitingFor] = q.Filter(x => x != f.id);
            f.waitingFor = null;
        }

        /// <summary>
        /// A forklift's plans were cut short (a new order, a breakdown): it leaves any lane queue and hands on its locks,
        /// except the lane it is standing in. That one it keeps until it has driven out.
        /// </summary>
        public static void DropLocks(SimContext ctx, Forklift f)
        {
            var s = ctx.s;
            var L = ctx.L;
            string here = L.nodes[CurrentNode(L, f)]?.zone;
            foreach (var z in f.locks) if (z != here && s.locks[z] == f.id) s.locks.Remove(z);
            f.locks = f.locks.Filter(z => z == here && s.locks[z] == f.id);
            LeaveQueue(s, f);
        }

        public static void LeaveCharger(GameState s, Forklift f)
        {
            if (f.chargerId != null)
            {
                var c = s.chargers[f.chargerId];
                if (c != null && c.forkliftId == f.id) c.forkliftId = null;
            }
            f.chargerId = null;
            f.chargeTarget = 0;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Step compiler
        // -------------------------------------------------------------------------------------------------------------

        sealed class WorkPoint
        {
            public string node;
            public double heading;
            public double advance;
            public double fork;
            /// <summary>At a truck door: the pallet is checked and signed for here.</summary>
            public string dockId;
        }

        static WorkPoint WorkPointFrom(SimContext ctx, Task task)
        {
            var s = ctx.s;
            var L = ctx.L;
            if (task.from is EndpointTruck et)
            {
                var t = s.trucks[et.truckId];
                if (t?.assignedDock == null) return null;
                var dock = L.docks.FindFirst(d => d.id == t.assignedDock);
                if (dock == null) return null;
                return new WorkPoint { node = dock.doorNode, heading = HEADINGS.south, advance = INTERIOR.truckPalletZ - FORKLIFT.reach - INTERIOR.doorNodeZ, fork = 0.08, dockId = dock.id };
            }
            if (task.from is EndpointSlot es)
            {
                var def = L.slots[es.slotId];
                if (def == null) return null;
                return new WorkPoint { node = def.node, heading = def.heading, advance = def.advance, fork = def.y - FLOOR_Y };
            }
            return null;
        }

        static WorkPoint WorkPointTo(SimContext ctx, Task task)
        {
            var s = ctx.s;
            var L = ctx.L;
            if (task.destSlot != null)
            {
                var def = L.slots[task.destSlot];
                if (def == null) return null;
                return new WorkPoint { node = def.node, heading = def.heading, advance = def.advance, fork = def.y - FLOOR_Y + 0.04 };
            }
            if (task.to is EndpointTruck et)
            {
                var t = s.trucks[et.truckId];
                if (t?.assignedDock == null) return null;
                var dock = L.docks.FindFirst(d => d.id == t.assignedDock);
                if (dock == null) return null;
                return new WorkPoint { node = dock.doorNode, heading = HEADINGS.south, advance = INTERIOR.truckPalletZ - FORKLIFT.reach - INTERIOR.doorNodeZ, fork = 0.1, dockId = dock.id };
            }
            return null;
        }

        /// <summary>Node the forklift is effectively standing on (after backing out of a spot).</summary>
        public static string CurrentNode(SiteLayout L, Forklift f) =>
            NavGraph.NearestNode(L, f.x - JsMath.Cos(f.heading) * f.parked, f.z - JsMath.Sin(f.heading) * f.parked).id;

        /// <summary>
        /// Where a route out of the forklift's position starts. Standing on the cross aisle between two junctions, it sets
        /// off towards whichever of them makes the shorter trip instead of first doubling back to the nearer one.
        /// </summary>
        static (string node, Vec2? startAt) Departure(SimContext ctx, Forklift f, string toNode)
        {
            var L = ctx.L;
            string node = CurrentNode(L, f);
            if (f.parked > 0.01 || Math.Abs(f.z - INTERIOR.crossZ) > 1.3) return (node, null);
            NavNode west = null;
            NavNode east = null;
            foreach (var n in L.nodes.ValuesInPlace)
            {
                if (n.zone != "main") continue;
                if (n.x <= f.x && (west == null || n.x > west.x)) west = n;
                if (n.x >= f.x && (east == null || n.x < east.x)) east = n;
            }
            if (west == null || east == null || west == east || Math.Min(f.x - west.x, east.x - f.x) < 0.3) return (node, null);
            string best = node;
            double bestCost = double.PositiveInfinity;
            foreach (var n in new[] { west, east })
            {
                var ids = NavGraph.FindPath(L, n.id, toNode);
                if (ids == null) continue;
                double cost = Math.Abs(f.x - n.x) + NavGraph.PathLength(L, ids);
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = n.id;
                }
            }
            return (best, new Vec2(f.x, f.z));
        }

        /// <summary>Does a forklift standing at `x` on the cross aisle, facing `dir`, keep clear of every lane mouth (by `slack` more at each end of its body)?</summary>
        static bool ClearOfMouths(SiteLayout L, double x, double dir, double slack = 0)
        {
            double a = x - dir * (FORKLIFT.bodyRear + slack);
            double b = x + dir * (FORKLIFT.bodyFront + slack);
            double lo = Math.Min(a, b);
            double hi = Math.Max(a, b);
            foreach (var m in NavGraph.Mouths(L))
                if (!(hi <= m.x - FORKLIFT.mouthHalf || lo >= m.x + FORKLIFT.mouthHalf)) return false;
            return true;
        }

        /// <summary>Cross-aisle node coordinates west to east.</summary>
        static List<double> MainXs(SiteLayout L)
        {
            var xs = new List<double>();
            foreach (var n in L.nodes.ValuesInPlace) if (n.zone == "main") xs.Add(n.x);
            xs.StableSort((a, b) => a - b);
            return xs;
        }

        static double? FirstAtLeast(List<double> xs, double x)
        {
            foreach (var v in xs) if (v >= x) return v;
            return null;
        }

        static double? LastAtMost(List<double> xs, double x)
        {
            for (int i = xs.Count - 1; i >= 0; i--) if (xs[i] <= x) return xs[i];
            return null;
        }

        static double? FirstAbove(List<double> xs, double x)
        {
            foreach (var v in xs) if (v > x) return v;
            return null;
        }

        static double? LastBelow(List<double> xs, double x)
        {
            for (int i = xs.Count - 1; i >= 0; i--) if (xs[i] < x) return xs[i];
            return null;
        }

        static NavNode MainNodeAt(SiteLayout L, double x)
        {
            foreach (var n in L.nodes.ValuesInPlace) if (n.zone == "main" && n.x == x) return n;
            return null;
        }

        /// <summary>
        /// The nearest place on the cross aisle, driving from `fromX` in direction `dir`, where a forklift can stop without
        /// standing in any lane mouth (by `slack` to spare), and the cross-aisle nodes just beyond it and just before it.
        /// </summary>
        public static ClearSpotInfo ClearSpot(SiteLayout L, double fromX, double dir, double slack = 0)
        {
            var xs = MainXs(L);
            double min = xs[0] + FORKLIFT.bodyRear;
            double max = xs[xs.Count - 1] - FORKLIFT.bodyRear;
            for (double o = FORKLIFT.releaseClear; o < 24; o += 0.1)
            {
                double x = fromX + dir * o;
                if (x < min || x > max) return null;
                if (!ClearOfMouths(L, x, dir, slack)) continue;
                double? beyond = dir > 0 ? FirstAtLeast(xs, x) : LastAtMost(xs, x);
                double? before = dir > 0 ? LastBelow(xs, x) : FirstAbove(xs, x);
                if (beyond == null || before == null) return null;
                return new ClearSpotInfo { x = x, beyond = MainNodeAt(L, beyond.Value).id, before = MainNodeAt(L, before.Value).id };
            }
            return null;
        }

        /// <summary>
        /// Where a forklift standing at `x` on the cross aisle, facing `dir`, pulls forward to when it is in someone's way
        /// (the next spot clear of the lane mouths ahead, with the margin a held forklift keeps), or null at the end of the line.
        /// </summary>
        public static ClearSpotInfo MoveOnSpot(SiteLayout L, double x, double dir) => ClearSpot(L, x + dir * 0.5, dir, HOLD_MARGIN);

        /// <summary>A point of a route polyline, with the index of the path node it belongs to (-1: the start position).</summary>
        struct RoutePoint
        {
            public double x;
            public double z;
            public int n;
            public RoutePoint(double x, double z, int n)
            {
                this.x = x;
                this.z = z;
                this.n = n;
            }
        }

        /// <summary>A polyline with arc lengths, for cutting a route into drive steps at chosen distances.</summary>
        sealed class Route
        {
            public readonly List<double> s = new List<double> { 0 };
            public readonly List<RoutePoint> pts;

            public Route(List<RoutePoint> pts)
            {
                this.pts = pts;
                for (int k = 1; k < pts.Count; k++) s.Add(s[k - 1] + MathUtil.Hypot(pts[k].x - pts[k - 1].x, pts[k].z - pts[k - 1].z));
            }

            public double Length => s[s.Count - 1];

            /// <summary>Segment containing arc length `d` (the earlier one at a vertex).</summary>
            public int Seg(double d)
            {
                for (int k = 1; k < s.Count; k++) if (d <= s[k] + 1e-9) return k - 1;
                return Math.Max(0, s.Count - 2);
            }

            public Vec2 At(double d)
            {
                if (pts.Count < 2) return new Vec2(pts[0].x, pts[0].z);
                int k = Seg(d);
                var a = pts[k];
                var b = pts[k + 1];
                double len = s[k + 1] - s[k];
                double t = len > 1e-9 ? Math.Min(1, Math.Max(0, (d - s[k]) / len)) : 0;
                return new Vec2(a.x + (b.x - a.x) * t, a.z + (b.z - a.z) * t);
            }

            public List<Vec2> Slice(double d0, double d1)
            {
                var o = new List<Vec2> { At(d0) };
                for (int k = 0; k < pts.Count; k++) if (s[k] > d0 + 1e-6 && s[k] < d1 - 1e-6) o.Add(new Vec2(pts[k].x, pts[k].z));
                o.Add(At(d1));
                var kept = new List<Vec2>(o.Count);
                for (int i = 0; i < o.Count; i++) if (i == 0 || MathUtil.Hypot(o[i].x - o[i - 1].x, o[i].z - o[i - 1].z) > 0.01) kept.Add(o[i]);
                return kept;
            }
        }

        sealed class RouteEvent
        {
            public double d;
            public int order;
            public ForkliftStep step;
        }

        /// <summary>
        /// Drive steps between two graph nodes, with zone lock acquire/release steps. Only one forklift at a time may be
        /// inside a dock lane, rack aisle, cold room or hazard cage, so a forklift heading into one queues for it first, on
        /// the cross aisle clear of every lane mouth, inside the lane it is leaving when there is no room between them, or
        /// where it is with no room at all. A lane it leaves is handed on once it is `releaseClear` from the junction.
        /// </summary>
        public static List<ForkliftStep> RouteSteps(SimContext ctx, Forklift _f, string fromNode, string toNode, HashSet<string> held, Vec2? startAt = null, double? endX = null)
        {
            var L = ctx.L;
            var ids = NavGraph.FindPath(L, fromNode, toNode);
            if (ids == null) return new List<ForkliftStep>();
            string ZoneOf(int n) => L.nodes[ids[Math.Max(0, n)]].zone;
            var lp = NavGraph.LanePoints(L, ids, FORKLIFT.laneOffset);
            var pts = new List<RoutePoint>(lp.Count + 2);
            for (int n = 0; n < lp.Count; n++) pts.Add(new RoutePoint(lp[n].x, lp[n].z, n));
            if (startAt != null && MathUtil.Hypot(startAt.Value.x - pts[0].x, startAt.Value.z - pts[0].z) > 0.3) pts.Insert(0, new RoutePoint(startAt.Value.x, startAt.Value.z, -1));
            if (endX != null) pts = CutAt(pts, ZoneOf, endX.Value);
            pts = ChangeLaneAtStart(pts, ZoneOf);
            var route = new Route(pts);
            int Where(int n)
            {
                for (int i = 0; i < pts.Count; i++) if (pts[i].n == n) return i;
                return -1;
            }
            bool OnMain(int k) => ZoneOf(pts[k].n) == "main" && ZoneOf(pts[k + 1].n) == "main";

            var events = new List<RouteEvent>();
            var holding = new HashSet<string>(held);
            // stopped inside a lane it does not hold (a player's order cut a job short): claim it before moving
            string z0 = ZoneOf(0);
            if (NavGraph.IsLockedZone(z0) && !holding.Contains(z0))
            {
                events.Add(new RouteEvent { d = 0, order = 1, step = new StepAcquire { zone = z0, wait = new Vec2(pts[0].x, pts[0].z), start = true } });
                holding.Add(z0);
            }
            // Arc length where the open floor of the current stretch begins.
            double openFrom = 0;
            // The held lane this route most recently left, and the point inside it where it could wait.
            double? leftInside = null;
            for (int i = 1; i < ids.Count; i++)
            {
                string za = ZoneOf(i - 1);
                string zb = ZoneOf(i);
                if (za == zb) continue;
                int ka = Where(i - 1);
                int kb = Where(i);
                if (ka < 0 || kb < 0) break; // cut off by endX
                if (NavGraph.IsLockedZone(za) && holding.Contains(za))
                {
                    var j = L.nodes[ids[i]];
                    double d = route.s[kb];
                    while (d < route.Length && MathUtil.Hypot(route.At(d).x - j.x, route.At(d).z - j.z) < FORKLIFT.releaseClear) d = Math.Min(route.Length, d + 0.1);
                    events.Add(new RouteEvent { d = d, order = 0, step = new StepRelease { zone = za } });
                    holding.Remove(za);
                    leftInside = route.s[ka];
                    openFrom = d;
                }
                if (NavGraph.IsLockedZone(zb) && !holding.Contains(zb))
                {
                    double? waitD = null;
                    bool hold = false, start = false;
                    for (double d = route.s[ka]; d >= openFrom - 1e-6; d -= 0.1)
                    {
                        int k = route.Seg(d);
                        if (!OnMain(k)) continue;
                        var a = pts[k];
                        var b = pts[k + 1];
                        if (Math.Abs(b.z - a.z) > 0.3 || Math.Abs(b.x - a.x) < 0.2) continue;
                        if (!ClearOfMouths(L, route.At(d).x, MathUtil.Sign(b.x - a.x))) continue;
                        waitD = d;
                        break;
                    }
                    if (waitD == null && leftInside != null)
                    {
                        waitD = leftInside.Value;
                        hold = true;
                    }
                    if (waitD == null)
                    {
                        waitD = 0;
                        start = true;
                    }
                    var p = route.At(waitD.Value);
                    var step = new StepAcquire { zone = zb, wait = p };
                    if (hold) step.hold = true;
                    if (start) step.start = true;
                    events.Add(new RouteEvent { d = waitD.Value, order = 1, step = step });
                    holding.Add(zb);
                }
            }
            events.StableSort((a, b) =>
            {
                double c = a.d - b.d;
                return c != 0 ? c : a.order - b.order;
            });

            var steps = new List<ForkliftStep>();
            double cur = 0;
            void Drive(double to)
            {
                if (to <= cur + 1e-3) return;
                var path = route.Slice(cur, to);
                if (path.Count >= 2) steps.Add(new StepDrive { path = path });
                cur = to;
            }
            foreach (var ev in events)
            {
                Drive(ev.d);
                steps.Add(ev.step);
            }
            Drive(route.Length);
            for (int i = 0; i < steps.Count; i++)
            {
                if (!(steps[i] is StepAcquire st)) continue;
                st.to = toNode;
                st.rest = steps.Count - 1 - i;
            }
            held.Clear();
            foreach (var z in holding) held.Add(z);
            return steps;
        }

        /// <summary>
        /// Setting off along the cross aisle from the wrong lane (it stopped facing the other way): cross over to the right
        /// lane where it stands rather than cutting across further on, perhaps right in a lane mouth.
        /// </summary>
        static List<RoutePoint> ChangeLaneAtStart(List<RoutePoint> pts, Func<int, string> zoneOf)
        {
            var start = pts[0];
            if (pts.Count < 2) return pts;
            var first = pts[1];
            if (start.n != -1 || zoneOf(0) != "main" || Math.Abs(start.z - INTERIOR.crossZ) > 1.3) return pts;
            if (Math.Abs(first.z - start.z) < 0.3 || Math.Abs(first.z - INTERIOR.crossZ) < 0.3) return pts;
            // the lane `first` is on runs in this direction
            double dir = MathUtil.Sign(first.z - INTERIOR.crossZ);
            double x = start.x + dir * 1.0;
            if ((first.x - x) * dir < 0.3) return pts;
            var o = new List<RoutePoint>(pts.Count + 1) { start, new RoutePoint(x, first.z, -1) };
            for (int i = 1; i < pts.Count; i++) o.Add(pts[i]);
            return o;
        }

        /// <summary>Shorten (or lengthen) a route so it ends on the cross aisle at `x`.</summary>
        static List<RoutePoint> CutAt(List<RoutePoint> pts, Func<int, string> zoneOf, double x)
        {
            for (int k = pts.Count - 2; k >= 0; k--)
            {
                var a = pts[k];
                var b = pts[k + 1];
                if (zoneOf(a.n) != "main" || zoneOf(b.n) != "main") continue;
                if ((x - a.x) * (x - b.x) > 1e-9 || Math.Abs(b.x - a.x) < 1e-6) continue;
                double t = (x - a.x) / (b.x - a.x);
                var o = pts.GetRange(0, k + 1);
                o.Add(new RoutePoint(x, a.z + (b.z - a.z) * t, a.n));
                return o;
            }
            var last = pts[pts.Count - 1];
            var all = new List<RoutePoint>(pts) { new RoutePoint(x, last.z, last.n) };
            return all;
        }

        /// <summary>Steps that leave the locked zone the forklift is standing in and pull up on the cross aisle clear of every lane mouth.</summary>
        static List<ForkliftStep> ExitZoneSteps(SimContext ctx, Forklift f, string node, HashSet<string> held)
        {
            var L = ctx.L;
            var n = L.nodes[node];
            if (n == null || !NavGraph.IsLockedZone(n.zone)) return new List<ForkliftStep>();
            string entry = NavGraph.MainEntry(L, node);
            if (entry == null) return new List<ForkliftStep>();
            double ex = L.nodes[entry].x;
            var spots = new List<ClearSpotInfo>();
            var e1 = ClearSpot(L, ex, 1);
            var e2 = ClearSpot(L, ex, -1);
            if (e1 != null) spots.Add(e1);
            if (e2 != null) spots.Add(e2);
            spots.StableSort((a, b) => Math.Abs(a.x - ex) - Math.Abs(b.x - ex));
            var spot = spots.At(0);
            if (spot == null) return RouteSteps(ctx, f, node, entry, held);
            return RouteSteps(ctx, f, node, spot.beyond, held, null, spot.x);
        }

        /// <summary>The job is done once the forklift is out of the lane: the drive to a clear spot can be cut short by the next job.</summary>
        static List<ForkliftStep> FinishOnceClear(List<ForkliftStep> steps)
        {
            int last = steps.Count - 1;
            if (!(steps.At(last) is StepFinish)) return steps;
            int k = last - 1;
            while (k >= 0 && steps[k] is StepDrive) k--;
            if (k < 0 || k == last - 1 || !(steps[k] is StepRelease)) return steps;
            var o = steps.GetRange(0, k + 1);
            o.Add(new StepFinish());
            o.AddRange(steps.GetRange(k + 1, last - (k + 1)));
            return o;
        }

        /// <summary>
        /// Back out of a parking or charging spot, then route. Out of a charging bay, a forklift that must first wait for a
        /// lane waits in the bay. Out of a parking bay it backs out first and queues on the cross aisle like everyone else.
        /// </summary>
        static List<ForkliftStep> SetOff(SimContext ctx, Forklift f, string toNode, HashSet<string> held, double? endX = null)
        {
            var dep = Departure(ctx, f, toNode);
            var route = RouteSteps(ctx, f, dep.node, toNode, held, dep.startAt, endX);
            if (f.parked <= 0.01) return route;
            var first = route.At(0);
            var @out = new StepAdvance { dist = -f.parked };
            bool chargingBay = ctx.L.nodes[dep.node]?.zone != "main";
            if (chargingBay && first is StepAcquire fa && fa.start == true)
            {
                var o = new List<ForkliftStep> { first, @out };
                o.AddRange(route.GetRange(1, route.Count - 1));
                return o;
            }
            var all = new List<ForkliftStep> { @out };
            all.AddRange(route);
            return all;
        }

        enum WorkAction { pick, drop, scan }

        static List<ForkliftStep> WorkSteps(WorkPoint wp, WorkAction action)
        {
            var o = new List<ForkliftStep> { new StepTurn { heading = wp.heading }, new StepFork { height = wp.fork } };
            if (Math.Abs(wp.advance) > 0.02) o.Add(new StepAdvance { dist = wp.advance });
            if (action == WorkAction.scan) o.Add(new StepScan { seconds = 2.5 });
            else if (action == WorkAction.pick) o.Add(new StepPick());
            else o.Add(new StepDrop());
            if (action == WorkAction.pick) o.Add(new StepFork { height = wp.fork + 0.12 });
            if (Math.Abs(wp.advance) > 0.02) o.Add(new StepAdvance { dist = -wp.advance });
            // at a truck door the pallet is signed for (quick with a dock checker there)
            if (wp.dockId != null && action != WorkAction.scan) o.Add(new StepPaperwork { dockId = wp.dockId });
            o.Add(new StepFork { height = FORKLIFT.travelForkHeight });
            return o;
        }

        public static List<ForkliftStep> CompileTaskSteps(SimContext ctx, Forklift f, Task task)
        {
            var steps = new List<ForkliftStep>();
            var held = new HashSet<string>(f.locks);
            var from = WorkPointFrom(ctx, task);
            if (from == null) return new List<ForkliftStep> { new StepFinish() };
            steps.AddRange(SetOff(ctx, f, from.node, held));
            if (task.type == TaskType.recount)
            {
                steps.AddRange(WorkSteps(from, WorkAction.scan));
                steps.AddRange(ExitZoneSteps(ctx, f, from.node, held));
                steps.Add(new StepFinish());
                return FinishOnceClear(steps);
            }
            steps.AddRange(WorkSteps(from, WorkAction.pick));
            var to = WorkPointTo(ctx, task);
            if (to == null)
            {
                steps.Add(new StepFinish());
                return steps;
            }
            steps.AddRange(RouteSteps(ctx, f, from.node, to.node, held));
            steps.AddRange(WorkSteps(to, WorkAction.drop));
            steps.AddRange(ExitZoneSteps(ctx, f, to.node, held));
            steps.Add(new StepFinish());
            return FinishOnceClear(steps);
        }

        /// <summary>Steps from wherever the forklift is (carrying a pallet) to the task's destination.</summary>
        public static List<ForkliftStep> CompileDropSteps(SimContext ctx, Forklift f, Task task)
        {
            var held = new HashSet<string>(f.locks);
            var to = WorkPointTo(ctx, task);
            if (to == null) return new List<ForkliftStep> { new StepFinish() };
            var steps = SetOff(ctx, f, to.node, held);
            // a pallet still up at beam height (re-planned mid-pick) comes down to travel height before the first drive
            if (f.fork > FORKLIFT.travelForkHeight + 0.05)
            {
                int k = steps.FindIndexOf(x => x is StepDrive);
                steps.Insert(k < 0 ? steps.Count : k, new StepFork { height = FORKLIFT.travelForkHeight });
            }
            steps.AddRange(WorkSteps(to, WorkAction.drop));
            steps.AddRange(ExitZoneSteps(ctx, f, to.node, held));
            steps.Add(new StepFinish());
            return FinishOnceClear(steps);
        }

        /// <summary>Pick-up-and-hold steps for a manual "Pick up" order.</summary>
        public static List<ForkliftStep> CompileHoldSteps(SimContext ctx, Forklift f, Task task, double holdUntil)
        {
            var held = new HashSet<string>(f.locks);
            var from = WorkPointFrom(ctx, task);
            if (from == null) return new List<ForkliftStep> { new StepFinish() };
            var steps = SetOff(ctx, f, from.node, held);
            steps.AddRange(WorkSteps(from, WorkAction.pick));
            steps.Add(new StepHold { until = holdUntil });
            return steps;
        }

        /// <summary>Steps to drive to a charger and plug in.</summary>
        public static List<ForkliftStep> ChargeSteps(SimContext ctx, Forklift f, string chargerId)
        {
            var c = ctx.L.chargers.FindFirst(x => x.id == chargerId);
            if (c == null) return new List<ForkliftStep>();
            var held = new HashSet<string>(f.locks);
            var steps = SetOff(ctx, f, c.node, held);
            steps.Add(new StepTurn { heading = c.heading });
            steps.Add(new StepFork { height = 0.05 });
            steps.Add(new StepAdvance { dist = c.advance });
            steps.Add(new StepCharge { chargerId = chargerId });
            return steps;
        }

        /// <summary>
        /// Steps to park in an idle spot facing the racks. It pulls in from wherever its route leaves it on the cross aisle
        /// (one lane or the other), all the way into the bay.
        /// </summary>
        public static List<ForkliftStep> ParkSteps(SimContext ctx, Forklift f, ParkSpot spot)
        {
            var held = new HashSet<string>(f.locks);
            var steps = SetOff(ctx, f, spot.node, held);
            double endZ = f.z;
            foreach (var st in steps)
            {
                if (st is StepDrive dr) endZ = dr.path[dr.path.Count - 1].z;
                else if (st is StepAdvance ad) endZ += JsMath.Sin(f.heading) * ad.dist;
            }
            steps.Add(new StepTurn { heading = HEADINGS.north });
            steps.Add(new StepFork { height = 0.05 });
            steps.Add(new StepAdvance { dist = Math.Abs(endZ - spot.z) });
            steps.Add(new StepFinish());
            return steps;
        }

        /// <summary>Room a forklift sent to wait on the cross aisle keeps from every lane mouth, beyond its body.</summary>
        const double HOLD_MARGIN = 0.05;
        /// <summary>Shortest run along the cross aisle for a forklift that has to turn onto it, so it ends up square to the aisle.</summary>
        const double HOLD_RUN = 2;
        /// <summary>How far (m) from where the player sent it a forklift holding position still counts as there: about a lane's width.</summary>
        public const double HOLD_NEAR = 6;

        /// <summary>The way the forklift faces along the cross aisle (+1 east, -1 west) when it stands square in it, else 0.</summary>
        static double AisleFacing(Forklift f)
        {
            double c = JsMath.Cos(f.heading);
            if (f.parked > 0.01 || Math.Abs(f.z - INTERIOR.crossZ) > 1.3 || Math.Abs(c) < 0.7) return 0;
            return MathUtil.Sign(c);
        }

        /// <summary>
        /// Where a player's "drive here" order takes the forklift: the point on the cross aisle nearest `x` where it can
        /// wait facing the way it arrives (`dir`), its body clear of every lane mouth and with a clear spot ahead to pull
        /// forward to, nor where another forklift holds or is heading to hold (`taken`). Null if there is nowhere.
        /// </summary>
        public static Spot? HoldSpot(SiteLayout L, Forklift f, double x, List<Spot> taken = null)
        {
            taken ??= new List<Spot>();
            var xs = MainXs(L);
            var node = L.nodes[CurrentNode(L, f)];
            double facing = AisleFacing(f);
            // where it sets off along the cross aisle: where it stands, or the junction of the lane or bay it comes out of
            double from = facing != 0 ? f.x : L.nodes[NavGraph.MainEntry(L, node.id) ?? node.id].x;
            double lo = xs[0] + FORKLIFT.bodyRear;
            double hi = xs[xs.Count - 1] - FORKLIFT.bodyRear;
            double tx = Math.Min(hi, Math.Max(lo, x));
            // outwards from the point asked for; of two as near, the one it reaches sooner
            for (int k = 0; k * 0.1 <= hi - lo; k++)
            {
                double bx = 0, bdir = 0, brun = 0;
                bool found = false;
                var cands = k != 0 ? new[] { tx - k * 0.1, tx + k * 0.1 } : new[] { tx };
                foreach (var c in cands)
                {
                    if (c < lo || c > hi) continue;
                    double d = c - from;
                    // straight on the way it faces (or staying put), else turning onto the aisle with room to straighten up
                    bool straightOn = facing != 0 && (Math.Abs(d) < 0.3 || MathUtil.Sign(d) == facing);
                    if (!straightOn && Math.Abs(d) < HOLD_RUN) continue;
                    double dir = straightOn ? facing : MathUtil.Sign(d);
                    // clear of the lane mouths, and with room ahead to pull forward when it is in someone's way
                    if (!ClearOfMouths(L, c, dir, HOLD_MARGIN) || MoveOnSpot(L, c, dir) == null) continue;
                    // not where another forklift holds (or is heading to hold) in the same lane
                    if (taken.Any(t => t.dir == dir && Math.Abs(t.x - c) < FORKLIFT.bodyFront + FORKLIFT.bodyRear + 0.5)) continue;
                    if (!found || Math.Abs(d) < brun)
                    {
                        bx = c;
                        bdir = dir;
                        brun = Math.Abs(d);
                        found = true;
                    }
                }
                if (found) return new Spot { x = bx, dir = bdir };
            }
            return null;
        }

        /// <summary>Can a forklift wait where it stands for the player: on the cross aisle, square to it and clear of every lane mouth?</summary>
        public static bool CanHoldHere(SiteLayout L, Forklift f)
        {
            double dir = AisleFacing(f);
            return dir != 0 && ClearOfMouths(L, f.x, dir, -0.2);
        }

        /// <summary>Sent somewhere by a player's "drive here" order: holding position there (or on its way) until resumed.</summary>
        public static bool HoldingPosition(Forklift f) => f.manual && f.holdX != null;

        /// <summary>Where the other forklifts holding position for the player stand, or are heading to (and the lane: +1 east, -1 west).</summary>
        public static List<Spot> HeldSpots(GameState s, Forklift f)
        {
            var o = new List<Spot>();
            foreach (var other in s.forklifts.ValuesInPlace)
            {
                if (other == f || !HoldingPosition(other)) continue;
                StepDrive last = null;
                for (int i = other.steps.Count - 1; i >= 0; i--) if (other.steps[i] is StepDrive dr) { last = dr; break; }
                var p = last != null ? last.path[last.path.Count - 1] : new Vec2(other.x, other.z);
                double dir = MathUtil.Sign(p.z - INTERIOR.crossZ);
                o.Add(new Spot { x = p.x, dir = dir != 0 ? dir : 1 });
            }
            return o;
        }

        /// <summary>
        /// Steps for a player's "drive here" order: to the spot on the cross aisle that HoldSpot chose, pulling up in the lane
        /// for the way it arrives. It has no finish step: the forklift holds position until told to resume.
        /// </summary>
        public static List<ForkliftStep> MoveSteps(SimContext ctx, Forklift f, Spot spot)
        {
            var L = ctx.L;
            if (AisleFacing(f) == spot.dir && Math.Abs(f.x - spot.x) < 0.3) return new List<ForkliftStep>(); // already there
            var xs = MainXs(L);
            double? beyond = spot.dir > 0 ? FirstAtLeast(xs, spot.x) : LastAtMost(xs, spot.x);
            var node = beyond != null ? MainNodeAt(L, beyond.Value) : null;
            if (node == null) return new List<ForkliftStep>();
            var held = new HashSet<string>(f.locks);
            var steps = SetOff(ctx, f, node.id, held, spot.x);
            // square in its lane at the end (not part way across, when it set off from the other lane)
            for (int k = steps.Count - 1; k >= 0; k--)
            {
                if (!(steps[k] is StepDrive st)) continue;
                st.path[st.path.Count - 1] = new Vec2(spot.x, INTERIOR.crossZ + spot.dir * FORKLIFT.laneOffset);
                break;
            }
            return steps;
        }

        /// <summary>How far ahead along its route a forklift looks for traffic (see forkliftSystem).</summary>
        public const double LOOK_AHEAD = FORKLIFT.followGap + 1.2;

        /// <summary>
        /// Could a forklift standing at `x` on the cross aisle, facing `dir`, wait there for the lane entered at `jx`? Its
        /// body must be clear of every lane mouth, and facing away from the lane it must stand beyond where the lane's last
        /// user hands it on and looks ahead.
        /// </summary>
        static bool QueueSpotOk(SiteLayout L, double x, double dir, double jx)
        {
            if (!ClearOfMouths(L, x, dir)) return false;
            bool away = dir * (x - jx) > 0;
            return !away || Math.Abs(x - jx) >= FORKLIFT.releaseClear + LOOK_AHEAD + 0.3;
        }

        /// <summary>The cross-aisle junction of the lane a route ends in.</summary>
        static double? JunctionX(SiteLayout L, string node)
        {
            string e = NavGraph.MainEntry(L, node);
            return e != null ? L.nodes[e].x : (double?)null;
        }

        /// <summary>May the forklift wait where it stands for the lane its acquire step at `at` asks for?</summary>
        public static bool CanWaitHere(SimContext ctx, Forklift f, int at)
        {
            var L = ctx.L;
            if (!(f.steps.At(at) is StepAcquire step) || step.start != true || step.settled == true || step.to == null) return true;
            // tucked into a parking or charging bay, or not on the cross aisle at all
            if (f.parked > 0.01 || Math.Abs(f.z - INTERIOR.crossZ) > 1.3) return true;
            var jx = JunctionX(L, step.to);
            if (jx == null) return true;
            double c = JsMath.Cos(f.heading);
            return Math.Abs(c) >= 0.7 && QueueSpotOk(L, f.x, MathUtil.Sign(c), jx.Value);
        }

        /// <summary>
        /// The forklift has to wait for a lane but stands where it would be in the way: it pulls up at the nearest good spot
        /// on the cross aisle (turning round to face the lane when that is closer), queues there, then carries on.
        /// </summary>
        public static List<ForkliftStep> QueueSpotSteps(SimContext ctx, Forklift f, int at, double? avoidX0 = null, double? avoidX1 = null)
        {
            var L = ctx.L;
            if (!(f.steps.At(at) is StepAcquire step) || step.to == null || step.rest == null) return null;
            var jx = JunctionX(L, step.to);
            if (jx == null) return null;
            var xs = MainXs(L);
            double facing = MathUtil.Sign(JsMath.Cos(f.heading));
            if (facing == 0) facing = 1;
            // spots other forklifts already stand on (in that lane) are taken
            var others = ctx.s.forklifts.Values.Filter(o => o != f && Math.Abs(o.z - INTERIOR.crossZ) < 1.4);
            bool Taken(double x, double dir) => others.Any(o => MathUtil.Sign(o.z - INTERIOR.crossZ) == dir && Math.Abs(o.x - x) < FORKLIFT.bodyFront + FORKLIFT.bodyRear + 0.4);
            bool found = false;
            double bx = 0, bdir = 0, bcost = 0;
            foreach (double dir in new double[] { 1, -1 })
            {
                for (double x = xs[0] + FORKLIFT.bodyRear; x <= xs[xs.Count - 1] - FORKLIFT.bodyRear; x += 0.1)
                {
                    if (!QueueSpotOk(L, x, dir, jx.Value) || Taken(x, dir) || (avoidX0 != null && x > avoidX0.Value && x < avoidX1.Value)) continue;
                    // reached facing `dir`: from behind it, or by turning round in front of it
                    bool behind = dir * (x - f.x) >= 0;
                    double cost = Math.Abs(x - f.x) + Math.Abs(x - jx.Value) + (dir == facing && behind ? 0 : 4);
                    if (!found || cost < bcost)
                    {
                        bx = x;
                        bdir = dir;
                        bcost = cost;
                        found = true;
                    }
                }
            }
            if (!found) return null;
            double z = INTERIOR.crossZ + bdir * FORKLIFT.laneOffset;
            var spot = new Vec2(bx, z);
            // arrive along the lane, so it stands square to it
            var lead = new Vec2(bx - bdir * 1.2, z);
            var path = new List<Vec2> { new Vec2(f.x, f.z) };
            if (MathUtil.Hypot(lead.x - f.x, lead.z - f.z) > 0.3 && (bdir * (bx - f.x) < 1.2 || Math.Abs(f.z - z) > 0.3)) path.Add(lead);
            path.Add(spot);
            double toward = MathUtil.Sign(jx.Value - bx);
            if (toward == 0) toward = bdir;
            var startNodes = L.nodes.Values.Filter(n => n.zone == "main" && toward * (n.x - bx) >= 0);
            startNodes.StableSort((a, b) => Math.Abs(a.x - bx) - Math.Abs(b.x - bx));
            var startNode = startNodes.At(0);
            if (startNode == null) return null;
            var held = new HashSet<string>(f.locks);
            var route = RouteSteps(ctx, f, startNode.id, step.to, held, spot);
            if (route.At(0) is StepAcquire first && first.start == true) first.settled = true;
            var o2 = new List<ForkliftStep> { new StepDrive { path = path } };
            o2.AddRange(route);
            int from = at + step.rest.Value + 1;
            if (from < f.steps.Count) o2.AddRange(f.steps.GetRange(from, f.steps.Count - from));
            return o2;
        }

        /// <summary>
        /// A forklift waiting inside one lane for another gives way: it drives out to the cross aisle, clear of both lanes'
        /// mouths, hands its lane on and queues there instead, then carries on with the rest of its job. Null when there is
        /// nowhere to go.
        /// </summary>
        public static List<ForkliftStep> GiveWaySteps(SimContext ctx, Forklift f, int at)
        {
            var L = ctx.L;
            if (!(f.steps.At(at) is StepAcquire step) || step.to == null || step.rest == null) return null;
            string here = CurrentNode(L, f);
            string j1 = NavGraph.MainEntry(L, here);
            string j2 = NavGraph.MainEntry(L, step.to);
            if (j1 == null || j2 == null) return null;
            double x1 = L.nodes[j1].x;
            double x2 = L.nodes[j2].x;
            double away = x1 == x2 ? (x1 < -20 ? 1 : -1) : MathUtil.Sign(x1 - x2);
            var spot = ClearSpot(L, x1, away) ?? ClearSpot(L, x1, -away);
            if (spot == null) return null;
            var held = new HashSet<string>(f.locks);
            var @out = RouteSteps(ctx, f, here, spot.beyond, held, null, spot.x);
            Vec2? end = null;
            foreach (var x in @out) if (x is StepDrive dr) end = dr.path[dr.path.Count - 1];
            if (end == null) return null;
            var back = RouteSteps(ctx, f, spot.before, step.to, held, end);
            var o = new List<ForkliftStep>(@out);
            o.AddRange(back);
            int from = at + step.rest.Value + 1;
            if (from < f.steps.Count) o.AddRange(f.steps.GetRange(from, f.steps.Count - from));
            return o;
        }

        public static void CancelTask(GameState s, Task task)
        {
            if (task.destSlot != null && s.slots[task.destSlot]?.reservedBy == task.id) s.slots[task.destSlot].reservedBy = null;
            var p = task.palletId != null ? s.pallets[task.palletId] : null;
            if (p != null && p.taskId == task.id) p.taskId = null;
            s.tasks.Remove(task.id);
        }
    }
}
