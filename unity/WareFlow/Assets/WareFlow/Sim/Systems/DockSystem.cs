using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// DockSystem (the original `systems/dockSystem.ts`): runs each dock: creates unload/load work for the docked truck,
    /// decides when it is finished, releases the dock to the next queued truck and runs the yard autopilot that assigns
    /// waiting trucks to free docks.
    /// </summary>
    public static class DockSystem
    {
        /// <summary>One pass over the task list per tick, instead of one per docked truck.</summary>
        sealed class TaskScan
        {
            /// <summary>Trucks a forklift is working on right now.</summary>
            public HashSet<string> activeTrucks = new HashSet<string>();
            /// <summary>Shipments with work not finished yet.</summary>
            public HashSet<string> liveShipments = new HashSet<string>();
            /// <summary>Shipments with pick jobs (queued or under way).</summary>
            public HashSet<string> pickingShipments = new HashSet<string>();
            /// <summary>Queued jobs per truck.</summary>
            public Dictionary<string, List<Task>> pendingByTruck = new Dictionary<string, List<Task>>();
        }

        static TaskScan ScanTasks(IEnumerable<Task> tasks)
        {
            var scan = new TaskScan();
            foreach (var k in tasks) NoteTask(scan, k);
            return scan;
        }

        static void NoteTask(TaskScan scan, Task k)
        {
            if (k.status == TaskStatus.active && k.truckId != null) scan.activeTrucks.Add(k.truckId);
            if (k.shipmentId != null && k.status != TaskStatus.done) scan.liveShipments.Add(k.shipmentId);
            if (k.shipmentId != null && k.type == TaskType.pick) scan.pickingShipments.Add(k.shipmentId);
            if (k.status == TaskStatus.pending && k.truckId != null)
            {
                if (scan.pendingByTruck.TryGetValue(k.truckId, out var list)) list.Add(k);
                else scan.pendingByTruck[k.truckId] = new List<Task> { k };
            }
        }

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            double dt = ctx.dt;
            TaskScan scan = null;
            foreach (var d in s.docks.Values)
            {
                if (d.status == DockStatus.offline && d.offlineUntil > 0 && s.time >= d.offlineUntil)
                {
                    d.offlineUntil = 0;
                    d.faultEventId = null;
                    var th = d.truckId != null ? s.trucks[d.truckId] : null;
                    d.status = th != null ? (Helpers.IsDockedStatus(th) ? DockStatus.occupied : DockStatus.reserved) : DockStatus.available;
                    // works at the door (WarningSystem) are over too
                    bool works = d.works != null;
                    d.works = null;
                    Helpers.Record(ctx, NotificationSeverity.success, $"{DockName(d)} back online", works ? "The contractor has finished the works at the door." : "The door fault has been repaired.", new EntityRef(EntityKind.dock, d.id));
                }
                var t = d.truckId != null ? s.trucks[d.truckId] : null;
                if (d.truckId != null && t == null)
                {
                    d.truckId = null;
                    if (d.status != DockStatus.offline) d.status = DockStatus.available;
                }
                bool docked = t != null && Helpers.IsDockedStatus(t) && t.assignedDock == d.id;
                double target = docked ? 1 : 0;
                double was = d.door;
                d.door = MathUtil.Clamp(d.door + (target > d.door ? dt * 0.9 : -dt * 0.9), 0, 1);
                // the roll-up door is heard as it starts to open for a docked truck and as it starts to close after one
                if ((was <= 0 && d.door > 0) || (was >= 1 && d.door < 1))
                {
                    var at = ctx.L.docks.FindFirst(k => k.id == d.id);
                    if (at != null) ctx.fx.Add(new SoundEffect { id = SoundId.dockDoor, x = at.x, z = DockWallZ(d.id) });
                }
                if (t != null) t.doors = MathUtil.Clamp(t.doors + (docked ? dt * 1.2 : -dt * 1.2), 0, 1);
                if (docked)
                {
                    d.busyTime += dt;
                    scan ??= ScanTasks(s.tasks.Values);
                    ServiceDockedTruck(ctx, d, t, scan);
                }
                // (a door kept clear for works due there gives nobody queued for it the door: WarningSystem)
                if (d.truckId == null && d.status != DockStatus.offline && !WarningSystem.KeepClear(s, d))
                {
                    while (d.queue.Count > 0)
                    {
                        var q = s.trucks[d.queue[0]];
                        d.queue.RemoveAt(0);
                        if (q != null && q.assignedDock == d.id && TruckSystem.TruckAtRest(q) != TruckSystem.AtDock && q.status != TruckStatus.leaving)
                        {
                            d.truckId = q.id;
                            d.status = DockStatus.reserved;
                            break;
                        }
                    }
                }
            }
            if (s.tick % 15 == 0) YardAutopilot(ctx);
        }

        static void ServiceDockedTruck(SimContext ctx, Dock d, Truck t, TaskScan scan)
        {
            var s = ctx.s;
            // locked on before any work at the door, and let go once it is done (DockLock: chock, leveller, seal)
            if (DockLock.Hold(ctx, d, t)) return;
            var sh = s.shipments[t.shipmentId];
            if (sh == null) return;
            bool offline = d.status == DockStatus.offline;
            // at a conveyor dock the dock crew unloads onto the conveyor (conveyorSystem): no forklift work at its door
            bool belt = d.conveyor == DockConveyor.fitted;
            if (t.direction == TruckDirection.inbound)
            {
                if (!offline && !belt)
                {
                    foreach (var pid in t.cargo)
                    {
                        var p = s.pallets[pid];
                        if (p != null && p.taskId == null)
                        {
                            var k = Factories.CreateTask(s, TaskType.unload, new EndpointTruck(t.id), new EndpointStorage(), new TaskOpts
                            {
                                palletId = pid,
                                truckId = t.id,
                                shipmentId = sh.id,
                                dockId = d.id,
                                priority = TaskSystem.TaskPriority(s, TaskType.unload, t, sh),
                            });
                            NoteTask(scan, k);
                        }
                    }
                }
                if (t.cargo.Count == 0)
                {
                    ShipmentSystem.DeliverInbound(ctx, sh, t);
                    DockLock.StartRelease(ctx, d, t);
                    return;
                }
            }
            else
            {
                if (!offline)
                {
                    foreach (var pid in sh.palletIds)
                    {
                        var p = s.pallets[pid];
                        if (p == null || p.taskId != null || !(p.loc is PalletInSlot ps)) continue;
                        var def = ctx.L.slots[ps.slotId];
                        if (def?.kind != SlotKind.stage && def?.kind != SlotKind.hold) continue;
                        var k = Factories.CreateTask(s, TaskType.load, new EndpointSlot(ps.slotId), new EndpointTruck(t.id), new TaskOpts
                        {
                            palletId = pid,
                            truckId = t.id,
                            shipmentId = sh.id,
                            dockId = d.id,
                            priority = TaskSystem.TaskPriority(s, TaskType.load, t, sh),
                        });
                        NoteTask(scan, k);
                    }
                }
                if (sh.loaded >= sh.totalPallets)
                {
                    sh.status = ShipmentStatus.loaded;
                    if (sh.steps.loaded == null) sh.steps.loaded = s.time;
                    if (sh.steps.picked == null) sh.steps.picked = s.time;
                    DockLock.StartRelease(ctx, d, t);
                    return;
                }
                if (sh.loaded > 0 && sh.status != ShipmentStatus.loading) sh.status = ShipmentStatus.loading;
                // Autopilot gives up on stock-outs in the tick the order's leave-by time passes (so it is never shown late
                // before it goes), and what it sends still reaches the customer by the deadline. A truck under the
                // player's orders is theirs to dispatch, so they are told once that it is waiting.
                bool inFlight = scan.liveShipments.Contains(sh.id);
                // (it must be let go from the door by then: DockLock)
                if (sh.@short > 0 && !inFlight && s.time + ctx.dt + DockLock.LetGoAllowance(s) > Helpers.LeaveBy(sh))
                {
                    if (s.settings.autopilot && !t.manual)
                    {
                        Helpers.Notify(ctx, NotificationSeverity.warning, $"{t.id} left part-loaded", $"{Format.Plural(sh.@short, "pallet")} short for {sh.id}. Autopilot dispatched what was ready.", new EntityRef(EntityKind.truck, t.id));
                        DockLock.StartRelease(ctx, d, t);
                        return;
                    }
                    if (t.missedDepartureNoticed != true)
                    {
                        t.missedDepartureNoticed = true;
                        Helpers.Notify(ctx, NotificationSeverity.warning, $"{t.id} has missed its departure",
                            $"{Format.Plural(sh.@short, "pallet")} short for {sh.id}, and the autopilot won't dispatch a truck you are handling. Dispatch it part-loaded or wait for stock.",
                            new EntityRef(EntityKind.truck, t.id));
                    }
                }
            }
            // Waiting vs working status and the reason shown to the player.
            // (at a conveyor door each cage or pallet lifted onto the boom is progress: conveyorSystem)
            bool working = scan.activeTrucks.Contains(t.id);
            if (working) t.lastProgressAt = Math.Max(t.lastProgressAt, s.time - 1);
            bool stalled = s.time - t.lastProgressAt > 18 && !working;
            if (offline)
            {
                TruckSystem.SetTruckStatus(t, TruckStatus.waiting, s.time);
                t.note = $"{DockName(d)} is offline";
                t.waitCause = DelayCause.fault;
            }
            else if (stalled)
            {
                TruckSystem.SetTruckStatus(t, TruckStatus.waiting, s.time);
                var why = WaitReason(ctx, t, scan);
                t.note = why.note;
                t.waitCause = why.cause;
            }
            else
            {
                TruckSystem.SetTruckStatus(t, t.direction == TruckDirection.inbound ? TruckStatus.unloading : TruckStatus.loading, s.time);
                t.note = t.direction == TruckDirection.inbound ? "Unloading" : "Loading";
                t.waitCause = null;
            }
        }

        static bool Has(string text, string word) => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>What a blocked job's reason says about the cause.</summary>
        static DelayCause CauseOfBlock(string reason)
        {
            if (Has(reason, "offline")) return DelayCause.fault;
            if (Has(reason, "storage")) return DelayCause.storage;
            if (Has(reason, "staging")) return DelayCause.picking;
            return DelayCause.forklift;
        }

        /// <summary>Why a docked truck is not being worked, for the player and the delay breakdown.</summary>
        static (string note, DelayCause cause) WaitReason(SimContext ctx, Truck t, TaskScan scan)
        {
            var s = ctx.s;
            var sh = s.shipments[t.shipmentId];
            // a conveyor door stops unloading only when the line has backed up to it: every sort lane is full
            // (or the rest of the load is goods whose cold room or hazard cage has no position for them: ConveyorSystem.NextOff)
            if (t.direction == TruckDirection.inbound && t.assignedDock != null && s.docks[t.assignedDock]?.conveyor == DockConveyor.fitted)
            {
                string room = ConveyorSystem.HeldFor(ctx, t);
                if (room != null) return ($"{room} is full: the rest of the load stays on the truck until there is room", DelayCause.storage);
                return ("The conveyor has backed up to the door: every sort lane is full", DelayCause.sorting);
            }
            var tasks = scan.pendingByTruck.TryGetValue(t.id, out var list) ? list : new List<Task>();
            var blocked = tasks.FindFirst(k => !string.IsNullOrEmpty(k.blockedReason));
            if (blocked != null) return (blocked.blockedReason, !string.IsNullOrEmpty(blocked.heldBy) ? DelayCause.lanes : CauseOfBlock(blocked.blockedReason));
            if (t.direction == TruckDirection.outbound && sh != null)
            {
                if (sh.@short > 0) return ($"Waiting for stock: {Format.Plural(sh.@short, "pallet")} short", DelayCause.stock);
                if (scan.pickingShipments.Contains(sh.id)) return ("Waiting for picks", DelayCause.picking);
            }
            if (tasks.Count > 0) return ("Waiting for a free forklift", DelayCause.forklift);
            return ("Waiting", t.direction == TruckDirection.outbound ? DelayCause.picking : DelayCause.forklift);
        }

        /// <summary>Truck is done at the dock: pull away and free the door.</summary>
        public static void FinishAtDock(SimContext ctx, Truck t)
        {
            var s = ctx.s;
            var d = t.assignedDock != null ? s.docks[t.assignedDock] : null;
            // (let go, however it was done: DockLock)
            t.releaseAt = null;
            // cancel any work still referencing this truck (e.g. partial departures)
            foreach (var k in s.tasks.Values)
            {
                if (k.truckId == t.id && k.status == TaskStatus.pending)
                {
                    if (k.destSlot != null && s.slots[k.destSlot]?.reservedBy == k.id) s.slots[k.destSlot].reservedBy = null;
                    var p = k.palletId != null ? s.pallets[k.palletId] : null;
                    if (p != null && p.taskId == k.id) p.taskId = null;
                    s.tasks.Remove(k.id);
                }
            }
            var c = Helpers.TruckCenter(t);
            ctx.fx.Add(new PulseEffect { entity = new EntityRef(EntityKind.truck, t.id) });
            ctx.fx.Add(new SoundEffect { id = SoundId.success, x = c.x, z = c.z });
            TruckSystem.SendToExit(ctx, t);
            if (d != null) d.door = Math.Min(d.door, 1);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Yard autopilot
        // -------------------------------------------------------------------------------------------------------------

        static double WaitStart(Truck t) => Format.IsSet(t.waitStartAt) ? t.waitStartAt : t.statusSince;

        /// <summary>The rack zone a product is stored in (fragile and oversize goods use the general racks, on their low levels).</summary>
        static SlotZone RackZone(string sku)
        {
            var st = Products.Product(sku).storage;
            return st == StorageType.cold ? SlotZone.cold : st == StorageType.hazard ? SlotZone.hazard : SlotZone.general;
        }

        /// <summary>
        /// Room for this inbound truck's pallets: free rack slots that take its cargo (zone and level) and free staging
        /// slots, less what the inbound trucks already at or heading for a door will take first.
        /// </summary>
        public static int StorageRoom(SimContext ctx, Truck t)
        {
            var s = ctx.s;
            var L = ctx.L;
            var mine = new List<string>();
            foreach (var pid in t.cargo)
            {
                var p = s.pallets[pid];
                if (p != null && !mine.Contains(p.sku)) mine.Add(p.sku);
            }
            var zones = new HashSet<SlotZone>();
            foreach (var sku in mine) zones.Add(RackZone(sku));
            var freeByZone = new Dictionary<SlotZone, int>();
            int room = 0;
            foreach (var id in L.rackSlotIds)
            {
                if (!Helpers.SlotFree(s, id)) continue;
                var def = L.slots[id];
                freeByZone[def.zone] = freeByZone.Get(def.zone) + 1;
                if (mine.Any(sku => Helpers.SlotAccepts(def, sku))) room++;
            }
            foreach (var d in L.docks) foreach (var sid in d.stageSlots) if (Helpers.SlotFree(s, sid)) room++;
            // a free sort lane takes a pallet off the truck too
            foreach (var sid in L.sortSlotIds) if (Helpers.SlotFree(s, sid)) room++;
            var ahead = new Dictionary<SlotZone, int>();
            var aheadOrder = new List<SlotZone>();
            foreach (var o in s.trucks.ValuesInPlace)
            {
                if (o == t || o.direction != TruckDirection.inbound || o.assignedDock == null) continue;
                foreach (var pid in o.cargo)
                {
                    var p = s.pallets[pid];
                    if (p == null || (p.taskId != null && s.tasks[p.taskId]?.destSlot != null)) continue;
                    var z = RackZone(p.sku);
                    if (!ahead.ContainsKey(z)) aheadOrder.Add(z);
                    ahead[z] = ahead.Get(z) + 1;
                }
            }
            foreach (var z in aheadOrder)
            {
                int n = ahead[z];
                room -= zones.Contains(z) ? n : Math.Max(0, n - freeByZone.Get(z));
            }
            return room;
        }

        static bool ModeFits(Dock d, Truck t) => d.mode == DockMode.any || (d.mode == DockMode.inbound ? t.direction == TruckDirection.inbound : t.direction == TruckDirection.outbound);

        /// <summary>
        /// Every door an outbound truck could use holds an inbound truck, and an outbound truck with pallets to load
        /// waits: one of those that cannot unload for lack of storage is parked in a staging bay. With every bay full
        /// too, and every one of those doors stuck, the yard is jammed; once that has lasted TRUCK.jamSendAway seconds
        /// one delivery is sent away, a part-unloaded one first and the one with the fewest pallets left among those.
        /// </summary>
        static bool FreeDoorForOutbound(SimContext ctx, List<Dock> doors)
        {
            var s = ctx.s;
            bool Blocked(Truck tr) =>
                tr.status == TruckStatus.waiting && tr.waitCause == DelayCause.storage && TruckSystem.TruckAtRest(tr) == TruckSystem.AtDock &&
                !s.tasks.Some(k => k.truckId == tr.id && k.status == TaskStatus.active);
            var atDoors = doors.Map(d => s.trucks[d.truckId]);
            // a door the player has queued another truck for would go to that one, not to the outbound truck
            var stuck = atDoors.Filter(tr => Blocked(tr) && !tr.manual && !tr.hold && !ProgressionSystem.KeptForThePlayer(s, tr) && s.docks[tr.assignedDock].queue.Count == 0);
            stuck.StableSort((a, b) => s.docks[a.assignedDock].number - s.docks[b.assignedDock].number);
            var t = stuck.At(0);
            int number = t != null ? s.docks[t.assignedDock].number : 0;
            if (t != null && TruckSystem.SendToStall(ctx, t))
            {
                s.yardJamSince = Format.NOT_SET;
                foreach (var k in s.tasks.Values) if (k.truckId == t.id && k.status == TaskStatus.pending) TaskSystem.CancelTask(s, k);
                Helpers.Notify(ctx, NotificationSeverity.info, $"{t.id} moved to staging bay {(t.stall ?? 0) + 1}",
                    $"Storage is full, so it could not unload at Dock {number}; the door goes to an outbound truck, whose loading frees rack space.",
                    new EntityRef(EntityKind.truck, t.id));
                return true;
            }
            // an outbound truck at a door, even one that went offline under it, frees rack space as it loads
            bool outboundAtDoor = s.docks.Some(d => d.truckId != null && s.trucks[d.truckId]?.direction == TruckDirection.outbound);
            if (t == null || outboundAtDoor || !atDoors.All(Blocked))
            {
                s.yardJamSince = Format.NOT_SET;
                return false;
            }
            if (!Format.IsSet(s.yardJamSince)) s.yardJamSince = s.time;
            if (s.time - s.yardJamSince < TRUCK.jamSendAway) return false;
            bool Picked(Truck o) => (s.shipments[o.shipmentId]?.picked ?? 0) > 0;
            var cands = stuck.Filter(o => !o.priority);
            cands.StableSort((a, b) =>
            {
                double c = (Picked(b) ? 1 : 0) - (Picked(a) ? 1 : 0);
                return c != 0 ? c : a.cargo.Count - b.cargo.Count;
            });
            var last = cands.At(0);
            var sh = last != null ? s.shipments[last.shipmentId] : null;
            if (last == null || sh == null) return false;
            s.yardJamSince = Format.NOT_SET;
            Helpers.Notify(ctx, NotificationSeverity.warning, $"{last.id} sent away with {Format.Plural(last.cargo.Count, "pallet")}",
                $"Storage and every staging bay are full, so the autopilot freed Dock {s.docks[last.assignedDock].number} for an outbound truck. The rest of the delivery is refused and goes back to the supplier.",
                new EntityRef(EntityKind.truck, last.id));
            if (sh.picked > 0) ShipmentSystem.DeliverInbound(ctx, sh, last);
            else if (sh.status != ShipmentStatus.delivered)
            {
                sh.status = ShipmentStatus.cancelled;
                Helpers.AdjustReputation(s, -3, ReputationCause.refused);
            }
            FinishAtDock(ctx, last);
            return true;
        }

        /// <summary>An outbound truck whose whole order is picked and waiting for it: it can load the moment it has a door.</summary>
        static bool ReadyToLoad(GameState s, Truck t)
        {
            var sh = s.shipments[t.shipmentId];
            return t.direction == TruckDirection.outbound && sh != null && sh.@short == 0 && sh.picked >= sh.totalPallets;
        }

        /// <summary>
        /// A yard manager's rule for the outbound doors: a truck standing at a door waiting for stock it cannot have yet
        /// gives the door up to a truck that is ready to load when one waits in the yard with no other door it could use.
        /// </summary>
        static void FreeDoorForReady(SimContext ctx)
        {
            var s = ctx.s;
            var ready = s.trucks.Values.Filter(t =>
            {
                if (t.assignedDock != null || t.hold || ProgressionSystem.KeptForThePlayer(s, t) || !ReadyToLoad(s, t)) return false;
                string rest = TruckSystem.TruckAtRest(t);
                return rest == TruckSystem.AtGate || rest == TruckSystem.AtStall;
            });
            if (ready.Count == 0) return;
            bool Fits(Dock d, Truck t) => d.status != DockStatus.offline && d.conveyor != DockConveyor.fitting && d.conveyor == null && ModeFits(d, t) && !WarningSystem.KeepClear(s, d);
            // a door one of them could have anyway: no need to clear one
            if (s.docks.Some(d => d.truckId == null && d.queue.Count == 0 && ready.Any(t => Fits(d, t)))) return;
            foreach (var d in s.docks.Values)
            {
                var t = d.truckId != null ? s.trucks[d.truckId] : null;
                if (t == null || t.direction != TruckDirection.outbound || t.assignedDock != d.id || t.status != TruckStatus.waiting || t.waitCause != DelayCause.stock) continue;
                if (t.manual || t.hold || ProgressionSystem.KeptForThePlayer(s, t) || d.queue.Count > 0) continue;
                var sh = s.shipments[t.shipmentId];
                if (sh == null || sh.@short == 0 || s.time >= Helpers.LeaveBy(sh)) continue;
                if (s.tasks.Some(k => k.truckId == t.id && k.status == TaskStatus.active)) continue;
                if (!ready.Any(o => Fits(d, o))) continue;
                if (!TruckSystem.SendToStall(ctx, t)) continue;
                foreach (var k in s.tasks.Values) if (k.truckId == t.id && k.status == TaskStatus.pending) TaskSystem.CancelTask(s, k);
                Helpers.Notify(ctx, NotificationSeverity.info, $"{t.id} moved to staging bay {(t.stall ?? 0) + 1}",
                    $"Its order is {Format.Plural(sh.@short, "pallet")} short of stock, so it gives Dock {d.number} up to a truck that is ready to load. It gets a door back once its stock is in.",
                    new EntityRef(EntityKind.truck, t.id));
                return;
            }
        }

        /// <summary>
        /// Basic autopilot: first come, first served, an outbound truck to the dock where its order's pallets are staged when
        /// that one is free, otherwise the lowest numbered free dock. With Operations Software it also serves priority/rush
        /// loads first and balances by deadline.
        /// The guided shift holds it until its loading step, unless a step has waited so long that the shift handed the yard
        /// over (ProgressionSystem.TUTORIAL_WAIT_YARD); the trucks it keeps for the player are left alone either way.
        /// </summary>
        public static void YardAutopilot(SimContext ctx)
        {
            var s = ctx.s;
            var mods = ctx.mods;
            if (!s.settings.autopilot || (s.tutorial.active && s.tutorial.step < Tutorial.TUTORIAL_STEP.load && s.tutorial.handoverAt == null))
            {
                s.yardJamSince = Format.NOT_SET;
                return;
            }
            bool outboundWaiting = s.trucks.Some(t =>
            {
                if (t.direction != TruckDirection.outbound || t.assignedDock != null || t.hold || ProgressionSystem.KeptForThePlayer(s, t)) return false;
                string rest = TruckSystem.TruckAtRest(t);
                if (rest != TruckSystem.AtGate && rest != TruckSystem.AtStall) return false;
                // an order wholly short of stock has nothing to load, so its truck frees no rack space
                var sh = s.shipments[t.shipmentId];
                return sh != null && sh.totalPallets - sh.loaded - sh.@short > 0;
            });
            // every door an outbound truck could use is held by an inbound one: if those cannot unload, one makes way
            var doors = s.docks.Values.Filter(d => d.mode != DockMode.inbound && d.status != DockStatus.offline);
            bool allInbound = outboundWaiting && doors.Count > 0 && doors.All(d =>
            {
                var t = d.truckId != null ? s.trucks[d.truckId] : null;
                return t != null && t.direction == TruckDirection.inbound && t.assignedDock == d.id;
            });
            if (!allInbound) s.yardJamSince = Format.NOT_SET;
            else if (FreeDoorForOutbound(ctx, doors)) return;
            FreeDoorForReady(ctx);
            // a delivery held back for storage is no longer held once no outbound truck waits or its load fits
            foreach (var t in s.trucks.Values)
            {
                if (t.direction != TruckDirection.inbound || t.waitCause != DelayCause.storage || t.assignedDock != null) continue;
                if (!outboundWaiting || StorageRoom(ctx, t) >= t.cargo.Count) t.waitCause = null;
            }
            // a door being fitted with a conveyor (or kept clear for works: WarningSystem) takes nobody new; a hub's eastmost
            // inbound door takes one follower while a truck has it, which drives round and waits on the north dock lane
            // (truckSystem FollowerMayGo)
            var free = s.docks.Values.Filter(d => ((d.truckId == null && d.status == DockStatus.available && d.queue.Count == 0 && d.conveyor != DockConveyor.fitting) || TruckSystem.NorthLaneQueue(s, d)) && !WarningSystem.KeepClear(s, d));
            free.StableSort((a, b) =>
            {
                double c = (a.truckId != null ? 1 : 0) - (b.truckId != null ? 1 : 0);
                return c != 0 ? c : a.number - b.number;
            });
            if (free.Count == 0) return;
            var candidates = s.trucks.Values.Filter(t =>
            {
                if (t.assignedDock != null || t.hold || ProgressionSystem.KeptForThePlayer(s, t)) return false;
                string rest = TruckSystem.TruckAtRest(t);
                if (rest != TruckSystem.AtGate && rest != TruckSystem.AtStall) return false;
                // a delivery booked in from its shipping notice (logistics coordinators) was expected: it is sent to a door as soon as it is in
                return s.time - WaitStart(t) >= (s.shipments[t.shipmentId]?.advised == true ? 0 : mods.autopilotDelay);
            });
            if (candidates.Count == 0) return;
            double Urgency(Truck t)
            {
                var sh = s.shipments[t.shipmentId];
                double u = 0;
                if (t.priority) u += 1000;
                if (sh?.priority == Priority.rush) u += 500;
                if (sh?.priority == Priority.express) u += 120;
                // how close the time its panel counts down to is (an outbound load's leave-by, not delivery at the customer)
                if (sh != null) u += MathUtil.Clamp(400 - (Helpers.LeaveBy(sh) - s.time), 0, 400) * 0.4;
                return u;
            }
            candidates.StableSort((a, b) =>
            {
                double c = mods.smart ? Urgency(b) - Urgency(a) : 0;
                return c != 0 && !double.IsNaN(c) ? c : WaitStart(a) - WaitStart(b);
            });
            // an outbound truck short of stock (and not yet late) lets a truck that is ready to load have a door first
            bool readyWaiting = candidates.Any(t => ReadyToLoad(s, t));
            // Only an outbound truck frees rack space. While one waits, an inbound truck whose whole load would not fit is
            // kept to inbound-only doors, so the doors the outbound truck can use are not taken by trucks that cannot unload.
            foreach (var t in candidates)
            {
                if (free.Count == 0) break;
                var sh = s.shipments[t.shipmentId];
                if (t.direction == TruckDirection.outbound && sh != null && sh.@short > 0 && readyWaiting && !ReadyToLoad(s, t) && s.time < Helpers.LeaveBy(sh)) continue;
                var fits = free.Filter(d => ModeFits(d, t));
                // round 7: an express door goes to the hot loads first, and to nobody else while one is due (ExpressDoor)
                fits = ExpressDoor.Fits(s, fits, t);
                if (t.direction == TruckDirection.inbound)
                {
                    bool @short = outboundWaiting && t.cargo.Count > 0 && StorageRoom(ctx, t) < t.cargo.Count;
                    if (@short) fits = fits.Filter(d => d.mode == DockMode.inbound);
                    t.waitCause = @short && fits.Count == 0 ? DelayCause.storage : (DelayCause?)null;
                }
                if (fits.Count == 0) continue;
                // a delivery goes to a conveyor door before one the forklifts would have to unload (the fewest moves, the quickest turnaround)
                if (t.direction == TruckDirection.inbound) fits.StableSort((a, b) => (b.conveyor == DockConveyor.fitted ? 1 : 0) - (a.conveyor == DockConveyor.fitted ? 1 : 0));
                var dock = fits[0];
                // An outbound truck takes the door its order is staged at when that one is free and fits: its pallets are a
                // few metres from there, not across the hall. Until 2.10 only planning (operations software, logistics
                // coordinators) did this, and the basic autopilot docked 52-68 % of loads at another door than their staging
                // door, each pallet then driven loaded across the hall and through a second lane (audit 2.10, ops lane).
                if (sh != null && t.direction == TruckDirection.outbound && !string.IsNullOrEmpty(sh.plannedDock))
                {
                    var planned = fits.FindFirst(d => d.id == sh.plannedDock);
                    // (an express order's truck takes the express door it was given first over its staging door)
                    if (planned != null && !(ExpressDoor.Kept(dock) && !ExpressDoor.Kept(planned) && ExpressDoor.Urgent(s, t))) dock = planned;
                }
                t.assignedDock = dock.id;
                if (dock.truckId != null) dock.queue.Add(t.id);
                else
                {
                    dock.truckId = t.id;
                    dock.status = DockStatus.reserved;
                }
                free.RemoveAt(free.IndexOf(dock));
            }
        }
    }
}
