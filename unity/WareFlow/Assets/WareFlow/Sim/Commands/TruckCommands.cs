using System.Collections.Generic;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Commands
{
    /// <summary>Truck orders (the original `commands/trucks.ts`): assign a dock, hold, prioritise, send to staging, send away.</summary>
    public sealed partial class GameCommands
    {
        public CommandResult AssignDock(string truckId, string dockId)
        {
            var s = S();
            var c = Ctx();
            var t = s.trucks[truckId];
            var d = s.docks[dockId];
            if (t == null) return Fail("That truck has left the site.");
            if (d == null) return Fail("Unknown dock.");
            if (t.assignedDock == dockId) return Ok($"{t.id} is already assigned to {DockName(d)}.");
            string refusal = DockRefusal(s, t, d);
            if (refusal != null) return Fail(refusal);
            // give up any previous reservation or queue place (a dock that went offline meanwhile stays offline)
            if (!string.IsNullOrEmpty(t.assignedDock))
            {
                var prev = s.docks[t.assignedDock];
                if (prev != null)
                {
                    prev.queue = prev.queue.Filter(q => q != t.id);
                    if (prev.truckId == t.id)
                    {
                        prev.truckId = null;
                        if (prev.status != DockStatus.offline) prev.status = DockStatus.available;
                    }
                }
            }
            t.assignedDock = dockId;
            t.manual = true;
            t.hold = false;
            t.tutorial = false;
            if (string.IsNullOrEmpty(d.truckId))
            {
                d.truckId = t.id;
                d.status = DockStatus.reserved;
                if (TruckSystem.TruckAtRest(t) != null) TruckSystem.DispatchToDock(c, t);
                c.fx.Add(new SoundEffect { id = SoundId.click });
                return Ok($"{t.id} → {DockName(d)}");
            }
            if (!d.queue.Contains(t.id))
            {
                if (t.priority) d.queue.Insert(0, t.id);
                else d.queue.Add(t.id);
            }
            // first for a hub's inbound door a truck is unloading at: it drives round and waits on the north lane
            if (TruckSystem.FollowerMayGo(s, d, t) && TruckSystem.DispatchToDock(c, t)) return Ok($"{DockName(d)} is busy: {t.id} drives round to queue for it on the north lane.");
            if (TruckSystem.TruckAtRest(t) == TruckSystem.AtGate) TruckSystem.SendToStall(c, t);
            return Ok($"{DockName(d)} is busy: {t.id} queued (position {d.queue.IndexOf(t.id) + 1}).");
        }

        /// <summary>
        /// Why AssignDock refuses this truck at this door, in the words it refuses it with, or null when it takes the order
        /// (the door the truck already has included). The dock buttons and the orders menu ask it, so they never offer a
        /// door the command would turn down. It changes nothing.
        /// </summary>
        public static string DockRefusal(GameState s, Truck t, Dock d)
        {
            if (t.assignedDock == d.id) return null;
            if (t.status == TruckStatus.movingToDock || t.status == TruckStatus.docking || Helpers.IsDockedStatus(t) || TruckSystem.TruckAtRest(t) == TruckSystem.AtApproach)
                return $"{t.id} is already committed to {(!string.IsNullOrEmpty(t.assignedDock) && s.docks[t.assignedDock] != null ? DockName(s.docks[t.assignedDock]) : "its dock")}.";
            if (t.status == TruckStatus.leaving || t.status == TruckStatus.inTransit || t.status == TruckStatus.completed) return $"{t.id} is leaving the site.";
            if (d.status == DockStatus.offline) return $"{DockName(d)} is offline.";
            // a conveyor dock unloads onto its conveyor: no forklift can load an order there
            if (d.conveyor == DockConveyor.fitted && t.direction == TruckDirection.outbound) return $"{DockName(d)} has a conveyor: it takes deliveries only.";
            // a hub's loading doors take no deliveries: those come in at the inbound doors
            if (d.side == DockSide.south && t.direction == TruckDirection.inbound) return $"{DockName(d)} loads orders: deliveries come in at the inbound doors in the north wall.";
            // being fitted with one: only the order already staged there may still load at it
            if (d.conveyor == DockConveyor.fitting && s.shipments[t.shipmentId]?.plannedDock != d.id) return $"{DockName(d)} is being fitted with a conveyor.";
            return null;
        }

        public CommandResult HoldTruck(string truckId, bool hold)
        {
            var s = S();
            var t = s.trucks[truckId];
            if (t == null) return Fail("That truck has left the site.");
            if (hold && TruckSystem.TruckAtRest(t) == TruckSystem.AtApproach) return Fail($"{t.id} is waiting on the north lane for its door: it can be sent away, not held.");
            t.hold = hold;
            // a release hands the truck back to the autopilot, as its hint promises
            t.manual = hold;
            if (hold && !string.IsNullOrEmpty(t.assignedDock) && !Helpers.IsDockedStatus(t) && t.status != TruckStatus.movingToDock && t.status != TruckStatus.docking)
            {
                var d = s.docks[t.assignedDock];
                if (d != null && d.truckId == t.id)
                {
                    d.truckId = null;
                    if (d.status != DockStatus.offline) d.status = DockStatus.available;
                }
                if (d != null) d.queue = d.queue.Filter(q => q != t.id);
                t.assignedDock = null;
            }
            if (hold && TruckSystem.TruckAtRest(t) == TruckSystem.AtGate) TruckSystem.SendToStall(Ctx(), t);
            return Ok(hold ? $"{t.id} is on hold." : $"{t.id} released.");
        }

        public CommandResult PrioritizeTruck(string truckId)
        {
            var s = S();
            var t = s.trucks[truckId];
            if (t == null) return Fail("That truck has left the site.");
            t.priority = !t.priority;
            if (t.priority)
            {
                foreach (var d in s.docks.ValuesInPlace)
                {
                    if (!d.queue.Contains(t.id)) continue;
                    var q = new List<string> { t.id };
                    q.AddRange(d.queue.Filter(x => x != t.id));
                    d.queue = q;
                }
                foreach (var task in s.tasks.ValuesInPlace) if (task.truckId == t.id || task.shipmentId == t.shipmentId) task.priority += 40;
                return Ok($"{t.id} prioritised: first in line for docks and forklifts.");
            }
            foreach (var task in s.tasks.ValuesInPlace) if (task.truckId == t.id || task.shipmentId == t.shipmentId) task.priority -= 40;
            return Ok($"{t.id} back to normal priority.");
        }

        public CommandResult MoveTruckToStaging(string truckId)
        {
            var s = S();
            var c = Ctx();
            var t = s.trucks[truckId];
            if (t == null) return Fail("That truck has left the site.");
            string rest = TruckSystem.TruckAtRest(t);
            if (rest == TruckSystem.AtStall) return Ok($"{t.id} is already in staging.");
            if (rest == TruckSystem.AtDock)
            {
                bool active = s.tasks.Some(k => k.truckId == t.id && k.status == TaskStatus.active);
                if (active) return Fail($"A forklift is working {t.id}; wait for it to finish.");
                foreach (var k in s.tasks.Values) if (k.truckId == t.id && k.status == TaskStatus.pending) TaskSystem.CancelTask(s, k);
            }
            if (rest != TruckSystem.AtGate && rest != TruckSystem.AtDock) return Fail($"{t.id} can't move to staging right now.");
            if (!TruckSystem.SendToStall(c, t)) return Fail("All staging bays are full.");
            t.manual = true;
            return Ok($"{t.id} → staging bay {(t.stall ?? 0) + 1}");
        }

        /// <summary>Forklifts on their way to unload this truck turn back; one already carrying keeps its pallet and stores it.</summary>
        static void StopUnloading(SimContext c, Truck t)
        {
            var s = c.s;
            foreach (var k in s.tasks.Values)
            {
                if (k.truckId != t.id || k.status != TaskStatus.active || !(k.from is EndpointTruck)) continue;
                var f = !string.IsNullOrEmpty(k.forkliftId) ? s.forklifts[k.forkliftId] : null;
                if (f == null || !string.IsNullOrEmpty(f.carried)) continue;
                ForkliftSystem.CancelTaskBack(c, f, k);
                f.steps = new List<ForkliftStep>();
                f.stepIndex = 0;
                f.stepProgress = 0;
            }
        }

        static void NotifyPartLoaded(SimContext c, Truck t, Shipment sh) =>
            Helpers.Notify(c, NotificationSeverity.warning, $"{t.id} dispatched part-loaded", $"{sh.loaded}/{sh.totalPallets} pallets. Revenue is pro-rated and the customer will notice.", new EntityRef(EntityKind.truck, t.id));

        /// <summary>
        /// An inbound truck leaves before it is empty, from its door or from staging: what came off is received and the rest
        /// goes back; nothing off is a refusal.
        /// </summary>
        static void SendAwayInbound(SimContext c, Truck t, Shipment sh)
        {
            StopUnloading(c, t);
            if (t.cargo.Count > 0)
                Helpers.Notify(c, NotificationSeverity.warning, $"{t.id} sent away with {Format.Plural(t.cargo.Count, "pallet")}", "The rest of the delivery is refused and goes back to the supplier.", new EntityRef(EntityKind.truck, t.id));
            if (sh.picked > 0) ShipmentSystem.DeliverInbound(c, sh, t);
            else if (sh.status != ShipmentStatus.delivered)
            {
                sh.status = ShipmentStatus.cancelled;
                Helpers.AdjustReputation(c.s, -3, ReputationCause.refused);
            }
        }

        public CommandResult DepartTruck(string truckId)
        {
            var s = S();
            var c = Ctx();
            var t = s.trucks[truckId];
            if (t == null) return Fail("That truck has left the site.");
            string rest = TruckSystem.TruckAtRest(t);
            if (string.IsNullOrEmpty(rest)) return Fail($"{t.id} can only leave from the gate, staging or a dock.");
            var sh = s.shipments[t.shipmentId];
            if (rest == TruckSystem.AtDock)
            {
                bool active = s.tasks.Some(k => k.truckId == t.id && k.status == TaskStatus.active && k.to is EndpointTruck);
                if (active) return Fail($"A forklift is loading {t.id}; wait a moment.");
                t.manual = true;
                if (t.direction == TruckDirection.outbound && sh != null && sh.loaded < sh.totalPallets) NotifyPartLoaded(c, t, sh);
                if (t.direction == TruckDirection.inbound && sh != null) SendAwayInbound(c, t, sh);
                DockSystem.FinishAtDock(c, t);
                return Ok($"{t.id} is leaving.");
            }
            if (t.direction == TruckDirection.outbound && sh != null && sh.status != ShipmentStatus.delivered)
            {
                if (sh.loaded > 0)
                {
                    // part-loaded in staging (moved off a door): dispatched like from the dock, so what is on board is delivered and paid
                    NotifyPartLoaded(c, t, sh);
                    TruckSystem.SendToExit(c, t);
                    t.manual = true;
                    return Ok($"{t.id} is leaving.");
                }
                // never loaded: the order is cancelled and its allocations released
                sh.status = ShipmentStatus.cancelled;
                foreach (var pid in sh.palletIds)
                {
                    var p = s.pallets[pid];
                    if (p != null && p.shipmentId == sh.id && !(p.loc is PalletOnTruck)) p.shipmentId = null;
                }
                foreach (var k in s.tasks.Values) if (k.shipmentId == sh.id && k.status == TaskStatus.pending) TaskSystem.CancelTask(s, k);
                Helpers.AdjustReputation(s, -4, ReputationCause.refused);
            }
            else if (t.direction == TruckDirection.inbound && sh != null && sh.status != ShipmentStatus.delivered)
            {
                if (sh.picked > 0)
                {
                    // part-unloaded in staging (moved off a door): sent away like from the dock, so what came off is received and paid
                    SendAwayInbound(c, t, sh);
                    TruckSystem.SendToExit(c, t);
                    t.manual = true;
                    return Ok($"{t.id} is leaving.");
                }
                // nothing came off: the delivery is refused
                sh.status = ShipmentStatus.cancelled;
                Helpers.AdjustReputation(s, -3, ReputationCause.refused);
            }
            TruckSystem.SendToExit(c, t);
            t.manual = true;
            return Ok($"{t.id} turned away.");
        }
    }
}
