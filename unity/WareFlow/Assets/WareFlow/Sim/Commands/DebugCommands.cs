using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Commands
{
    /// <summary>
    /// Debug tools (the original `commands/debug.ts`: the debug panel and scripted tests): spawn work, add cash, finish
    /// tasks, level up. Each one that does something marks the career (Progress.devToolsUsed) for good.
    /// </summary>
    public sealed class DebugCommands
    {
        readonly GameCommands owner;
        internal DebugCommands(GameCommands owner) => this.owner = owner;

        GameState S() => owner.State();
        SimContext Ctx() => owner.Context();

        /// <summary>A command that did something marks the career (one that failed changed nothing).</summary>
        CommandResult Mark(CommandResult r)
        {
            if (r.ok) S().progress.devToolsUsed = true;
            return r;
        }

        public CommandResult SpawnTruck(TruckDirection direction)
        {
            var c = Ctx();
            string id = direction == TruckDirection.inbound ? ScheduleSystem.ScheduleInbound(c, new InboundOpts { etaMinutes = 1 }) : ScheduleSystem.ScheduleOutbound(c, new OutboundOpts { etaMinutes = 1 });
            return Mark(id != null ? CommandResult.Ok($"Booked {id}: truck arriving now.") : CommandResult.Fail("Could not create a shipment."));
        }

        public CommandResult SpawnShipment()
        {
            string id = ScheduleSystem.ScheduleOutbound(Ctx(), new OutboundOpts());
            return Mark(id != null ? CommandResult.Ok($"Order {id} released for picking.") : CommandResult.Fail("Could not create a shipment."));
        }

        public CommandResult AddCash(double amount = 10000)
        {
            S().economy.cash += amount;
            return Mark(CommandResult.Ok($"+${Format.FmtInt(amount)}"));
        }

        public CommandResult CompleteCurrentTask(string forkliftId = null)
        {
            var s = S();
            var c = Ctx();
            var f = forkliftId != null ? s.forklifts[forkliftId] : s.forklifts.Find(x => !string.IsNullOrEmpty(x.taskId));
            if (f == null || string.IsNullOrEmpty(f.taskId)) return Mark(CommandResult.Fail("No forklift is working on a task."));
            InstantComplete(c, f, f.taskId);
            return Mark(CommandResult.Ok($"{f.id}: task completed."));
        }

        public CommandResult RefillBatteries()
        {
            foreach (var f in S().forklifts.ValuesInPlace) f.battery = 100;
            return Mark(CommandResult.Ok("All batteries at 100%."));
        }

        public CommandResult ClearTruckQueue()
        {
            var s = S();
            var c = Ctx();
            int n = 0;
            foreach (var t in s.trucks.Values)
            {
                string rest = TruckSystem.TruckAtRest(t);
                if ((rest == TruckSystem.AtGate || rest == TruckSystem.AtStall) && string.IsNullOrEmpty(t.assignedDock))
                {
                    var sh = s.shipments[t.shipmentId];
                    if (sh != null && sh.status != ShipmentStatus.delivered) sh.status = ShipmentStatus.cancelled;
                    if (sh != null)
                    {
                        foreach (var pid in sh.palletIds)
                        {
                            var p = s.pallets[pid];
                            if (p != null && p.shipmentId == sh.id && !(p.loc is PalletOnTruck)) p.shipmentId = null;
                        }
                        foreach (var k in s.tasks.Values) if (k.shipmentId == sh.id && k.status == TaskStatus.pending) TaskSystem.CancelTask(s, k);
                    }
                    TruckSystem.SendToExit(c, t);
                    n++;
                }
            }
            return Mark(CommandResult.Ok($"{n} waiting truck(s) sent away."));
        }

        public CommandResult ContractOffer()
        {
            var offer = ContractSystem.ForceOffer(Ctx());
            return Mark(offer != null ? CommandResult.Ok($"Offer from {offer.client} added to the Contracts tab.") : CommandResult.Fail("No client has an offer for this site right now."));
        }

        public CommandResult LevelUp()
        {
            var s = S();
            var next = Levels.LEVELS.FindFirst(l => l.level == s.progress.level + 1);
            if (next == null) return Mark(CommandResult.Fail("Already at the top level."));
            s.progress.xp = System.Math.Max(s.progress.xp, next.xp);
            return Mark(CommandResult.Ok($"XP set to {Js.S(next.xp)}; level-up on the next tick."));
        }

        /// <summary>
        /// Break this forklift down now, as the breakdown event does to the forklift it picks: out of service, its job
        /// back in the queue (or a pick-up order of the player's over), and the card to repair it or wait. No service
        /// catches the fault. Not for a forklift the event never picks: one broken down already, carrying or charging.
        /// </summary>
        public CommandResult BreakDownForklift(string forkliftId)
        {
            var s = S();
            var f = !string.IsNullOrEmpty(forkliftId) ? s.forklifts[forkliftId] : null;
            if (f == null) return Mark(CommandResult.Fail("No such forklift."));
            if (f.brokenUntil > s.time) return Mark(CommandResult.Fail($"{f.id} is broken down already."));
            if (!string.IsNullOrEmpty(f.carried)) return Mark(CommandResult.Fail($"{f.id} is carrying {f.carried}: a breakdown only comes to a forklift with its forks empty."));
            if (f.status == ForkliftStatus.charging) return Mark(CommandResult.Fail($"{f.id} is on a charger."));
            var ev = EventSystem.ForceBreakdown(Ctx(), f);
            return Mark(ev != null ? CommandResult.Ok($"{f.id} broke down.") : CommandResult.Fail($"{f.id} cannot break down now."));
        }

        /// <summary>A warned incident told now (sickCall, dockWorks or powerLimit): its card goes up, and it starts after its usual warning.</summary>
        public CommandResult WarnNow(EventKind kind)
        {
            var w = WarningSystem.Now(Ctx(), kind);
            return Mark(w != null ? CommandResult.Ok($"{kind} warned: it starts at {Format.ClockString(w.at)}.") : CommandResult.Fail($"No {kind} could come now."));
        }

        /// <summary>
        /// Someone on the floor (the first at work, or `staffId`) made an Expert at the end of their strain: they hand in
        /// their notice now if no other decision is open, else at the next look.
        /// </summary>
        public CommandResult StrainExpert(string staffId = null)
        {
            var s = S();
            var m = !string.IsNullOrEmpty(staffId) ? s.staff?[staffId]
                : StaffSystem.Members(s).FindFirst(x => StaffRoles.IsFloor(x.role) && !x.dismissed && x.agency != true && x.status == StaffStatus.working);
            if (m == null || !StaffRoles.IsFloor(m.role) || m.dismissed || m.agency == true) return Mark(CommandResult.Fail("Nobody on the floor to strain."));
            if (m.noticeUntil != null) return Mark(CommandResult.Fail($"{m.name} has handed in their notice already."));
            m.xp = System.Math.Max(m.xp, Staff.SKILL.xpFor[2]);
            m.strain = MoraleSystem.Threshold(m);
            StaffSystem.OfficeChanged(s);
            if (!s.events.Any(e => !e.resolved)) MoraleSystem.HandInNotice(Ctx(), m);
            return Mark(CommandResult.Ok($"{m.name} is an Expert at the end of their strain."));
        }

        public CommandResult DeliverNow(string shipmentId)
        {
            var s = S();
            var sh = s.shipments[shipmentId];
            if (sh == null || sh.status != ShipmentStatus.inTransit) return Mark(CommandResult.Fail("Shipment is not in transit."));
            ShipmentSystem.DeliverOutbound(Ctx(), sh);
            return Mark(CommandResult.Ok($"{sh.id} delivered."));
        }

        /// <summary>Debug helper: teleport the current pallet to its destination and finish.</summary>
        static void InstantComplete(SimContext c, Forklift f, string taskId)
        {
            var s = c.s;
            var task = s.tasks[taskId];
            if (task == null) return;
            var p = !string.IsNullOrEmpty(task.palletId) ? s.pallets[task.palletId] : !string.IsNullOrEmpty(f.carried) ? s.pallets[f.carried] : null;
            if (p != null && !(p.loc is PalletOnForklift))
            {
                if (p.loc is PalletOnTruck pt)
                {
                    var t = s.trucks[pt.truckId];
                    if (t != null)
                    {
                        t.cargo = t.cargo.Filter(x => x != p.id);
                        t.lastProgressAt = s.time;
                        var sh = s.shipments[t.shipmentId];
                        if (sh?.type == ShipmentType.inbound) sh.picked++;
                    }
                }
                else if (p.loc is PalletInSlot ps)
                {
                    var st = s.slots[ps.slotId];
                    if (st != null) st.palletId = null;
                    var sh = !string.IsNullOrEmpty(p.shipmentId) ? s.shipments[p.shipmentId] : null;
                    if (sh?.type == ShipmentType.outbound && task.type == TaskType.pick && c.L.slots[ps.slotId]?.kind == SlotKind.rack) sh.picked++;
                }
                p.loc = new PalletOnForklift(f.id);
                f.carried = p.id;
            }
            if (p != null && string.IsNullOrEmpty(task.destSlot) && !(task.to is EndpointTruck))
            {
                string slot = Helpers.FindStorageSlot(c, p.sku, f.x, f.z);
                if (slot != null)
                {
                    s.slots[slot].reservedBy = task.id;
                    task.destSlot = slot;
                }
            }
            if (p != null && task.type != TaskType.recount) ForkliftSystem.DoDrop(c, f);
            foreach (var z in f.locks) if (s.locks[z] == f.id) s.locks.Remove(z);
            f.locks = new List<string>();
            f.steps = new List<ForkliftStep>();
            f.stepIndex = 0;
            f.stepProgress = 0;
            ForkliftSystem.FinishTask(c, f);
        }
    }

    public sealed partial class GameCommands
    {
        DebugCommands debug;

        /// <summary>The debug panel's tools (each that does something marks the career).</summary>
        public DebugCommands Debug => debug ??= new DebugCommands(this);

        internal GameState State() => S();
        internal SimContext Context() => Ctx();
    }
}
