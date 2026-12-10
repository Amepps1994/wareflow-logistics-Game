using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Commands
{
    /// <summary>Direct forklift control (the original `commands/forklifts.ts`): pick up, store, deliver to a dock, drive, charge, back to automatic work.</summary>
    public sealed partial class GameCommands
    {
        /// <summary>A side lane's name for the player (null for the cross aisle and the parking bays beside it).</summary>
        static string LaneName(string zone)
        {
            if (zone.StartsWith("dock:", StringComparison.Ordinal)) return $"Dock {(zone.Length > 6 ? zone.Substring(6) : "")}";
            if (zone.StartsWith("aisle:", StringComparison.Ordinal)) return $"aisle {(zone.Length > 7 ? zone.Substring(7) : "")}";
            if (zone == "cold") return "the cold room";
            if (zone == "hazard") return "the hazard cage";
            if (zone == "chargelane") return "the charging lane";
            return null;
        }

        static string ReadyForOrders(GameState s, Forklift f)
        {
            if (Maintenance.InService(s, f)) return $"{f.id} is in service until {Format.ClockString(f.serviceUntil.Value)}.";
            if (f.brokenUntil > s.time) return $"{f.id} is broken down.";
            if (!StaffSystem.Crewed(s, f)) return NoOperator(s, f);
            if (f.battery <= FORKLIFT.criticalBattery) return $"{f.id}'s battery is flat; send it to charge.";
            return null;
        }

        /// <summary>Why a forklift with nobody aboard takes no order: its operator's rest break, or no operator at all.</summary>
        static string NoOperator(GameState s, Forklift f)
        {
            var away = StaffSystem.OnBreakFrom(s, f);
            return away != null
                ? $"{f.id} is parked while {away.name.Split(' ')[0]} has their rest break, back at {Format.ClockString(away.restUntil.Value)}."
                : $"{f.id} has no operator aboard. Crew it in the Staff tab.";
        }

        /// <summary>Clear whatever the forklift was doing (only when it carries nothing).</summary>
        static bool Interrupt(SimContext c, Forklift f)
        {
            var s = c.s;
            if (!string.IsNullOrEmpty(f.carried)) return false;
            if (!string.IsNullOrEmpty(f.taskId))
            {
                var task = s.tasks[f.taskId];
                if (task != null) ForkliftSystem.CancelTaskBack(c, f, task);
            }
            else TaskSystem.DropLocks(c, f);
            if (!string.IsNullOrEmpty(f.chargerId)) TaskSystem.LeaveCharger(s, f);
            f.steps = new List<ForkliftStep>();
            f.stepIndex = 0;
            f.stepProgress = 0;
            f.parkedAt = null;
            f.holdX = null;
            return true;
        }

        public CommandResult ForkliftPickUp(string forkliftId, string palletId)
        {
            var s = S();
            var c = Ctx();
            var f = s.forklifts[forkliftId];
            var p = s.pallets[palletId];
            if (f == null || p == null) return Fail("Not available.");
            string why = ReadyForOrders(s, f);
            if (why != null) return Fail(why);
            if (!string.IsNullOrEmpty(f.carried)) return Fail($"{f.id} is already carrying {f.carried}.");
            if (p.loc is PalletOnForklift pf) return Fail($"{p.id} is already on {pf.forkliftId}.");
            if (p.loc is PalletOnConveyor) return Fail($"{p.id} is on the conveyor to the sorting area.");
            if (p.loc is PalletOnTruck pt0)
            {
                var t0 = s.trucks[pt0.truckId];
                if (t0 == null || !Helpers.IsDockedStatus(t0) || t0.direction != TruckDirection.inbound) return Fail("That pallet is inside a truck that is not unloading.");
                // at a conveyor door the dock crew unloads, onto the conveyor
                if (!string.IsNullOrEmpty(t0.assignedDock) && s.docks[t0.assignedDock]?.conveyor != null) return Fail($"{t0.id} unloads onto the conveyor at Dock {t0.assignedDock.Substring(1)}: no forklift works that door.");
            }
            if (!string.IsNullOrEmpty(p.taskId))
            {
                var existing = s.tasks[p.taskId];
                if (existing?.status == TaskStatus.active) return Fail(existing.type == TaskType.recount ? $"{existing.forkliftId} is counting {p.id}." : $"{existing.forkliftId} is already moving {p.id}.");
                // a recount booked and paid for is done as it is lifted, as for a pallet already on the move
                if (existing?.type == TaskType.recount) p.recordedUnits = p.units;
                if (existing != null) TaskSystem.CancelTask(s, existing);
            }
            if (!Interrupt(c, f)) return Fail($"{f.id} is carrying a pallet; drop it first.");
            if (p.loc is PalletWithStaff pw) return Fail($"{p.id} is being pushed by {s.staff[pw.memberId]?.name ?? "a sorter"}.");
            TaskEndpoint from = p.loc is PalletOnTruck pt ? (TaskEndpoint)new EndpointTruck(pt.truckId) : new EndpointSlot(((PalletInSlot)p.loc).slotId);
            var truck = p.loc is PalletOnTruck pt2 ? s.trucks[pt2.truckId] : null;
            var task = Factories.CreateTask(s, TaskType.move, from, new EndpointStorage(), new TaskOpts
            {
                palletId = p.id,
                manual = true,
                priority = 90,
                truckId = truck?.id,
                shipmentId = p.shipmentId,
                dockId = truck?.assignedDock,
            });
            task.status = TaskStatus.active;
            task.forkliftId = f.id;
            task.startedAt = s.time;
            f.taskId = task.id;
            f.manual = true;
            f.steps = TaskSystem.CompileHoldSteps(c, f, task, s.time + 40);
            f.stepIndex = 0;
            f.stepProgress = 0;
            ForkliftSystem.RefreshStatus(c, f);
            c.fx.Add(new SoundEffect { id = SoundId.click });
            return Ok($"{f.id} → pick up {p.id}. Then right-click a rack slot or dock to place it.");
        }

        /// <summary>Drop the carried pallet (or the pallet of the current job) at a slot.</summary>
        public CommandResult ForkliftStoreAt(string forkliftId, string slotId)
        {
            var s = S();
            var c = Ctx();
            var f = s.forklifts[forkliftId];
            if (f == null) return Fail("Not available.");
            var def = c.L.slots[slotId];
            var st = s.slots[slotId];
            if (def == null || st == null) return Fail("Unknown location.");
            if (!string.IsNullOrEmpty(st.palletId)) return Fail("That position is occupied.");
            if (!string.IsNullOrEmpty(st.reservedBy)) return Fail("Another forklift is heading there.");
            if (st.isOut == true) return Fail("That bay's racking is damaged: it is out of use until the contractor repairs it.");
            var task = !string.IsNullOrEmpty(f.taskId) ? s.tasks[f.taskId] : null;
            string pid = f.carried ?? task?.palletId;
            if (task == null || string.IsNullOrEmpty(pid)) return Fail($"{f.id} has no pallet. Right-click a pallet to pick one up first.");
            // past its pick with empty forks: the pallet is already down (on the truck or in its slot), only the backing out is left
            // (audit 2.10: the order was taken, the slot held, and nothing came)
            if (string.IsNullOrEmpty(f.carried) && f.steps.FindIndexOf(x => x is StepPick) is int picked && picked >= 0 && f.stepIndex > picked)
                return Fail($"{f.id} has already put its pallet down.");
            var p = s.pallets[pid];
            if (def.kind == SlotKind.rack && !Helpers.SlotAccepts(def, p.sku)) return Fail($"{Products.Product(p.sku).name} can't be stored there ({Products.Product(p.sku).storage} goods).");
            if (!string.IsNullOrEmpty(task.destSlot) && s.slots[task.destSlot]?.reservedBy == task.id) s.slots[task.destSlot].reservedBy = null;
            st.reservedBy = task.id;
            task.destSlot = slotId;
            task.to = new EndpointSlot(slotId);
            task.manual = true;
            if (!string.IsNullOrEmpty(f.carried))
            {
                TaskSystem.DropLocks(c, f);
                f.steps = TaskSystem.CompileDropSteps(c, f, task);
                f.stepIndex = 0;
                f.stepProgress = 0;
            }
            else
            {
                // not picked yet: keep the pick part (lifting off and lowering to travel height included), then head for the new destination
                int pickIdx = f.steps.FindIndexOf(x => x is StepPick);
                if (pickIdx >= 0 && f.stepIndex <= pickIdx)
                {
                    int lowered = -1;
                    for (int i = pickIdx + 1; i < f.steps.Count; i++)
                        if (f.steps[i] is StepFork sf && sf.height == FORKLIFT.travelForkHeight) { lowered = i; break; }
                    var keep = f.steps.GetRange(0, (lowered >= 0 ? lowered : pickIdx) + 1);
                    keep.Add(new StepHold { until = s.time });
                    f.steps = keep;
                }
            }
            ForkliftSystem.RefreshStatus(c, f);
            c.fx.Add(new SoundEffect { id = SoundId.click });
            return Ok($"{f.id} → store {p.id} at {def.label}");
        }

        public CommandResult ForkliftDeliverToDock(string forkliftId, string dockId)
        {
            var s = S();
            var c = Ctx();
            var f = s.forklifts[forkliftId];
            var d = s.docks[dockId];
            if (f == null || d == null) return Fail("Not available.");
            var task = !string.IsNullOrEmpty(f.taskId) ? s.tasks[f.taskId] : null;
            string pid = f.carried;
            if (task == null || string.IsNullOrEmpty(pid)) return Fail($"{f.id} isn't carrying anything.");
            var p = s.pallets[pid];
            var t = !string.IsNullOrEmpty(d.truckId) ? s.trucks[d.truckId] : null;
            if (t != null && Helpers.IsDockedStatus(t) && t.direction == TruckDirection.outbound && p.shipmentId == t.shipmentId)
            {
                if (!string.IsNullOrEmpty(task.destSlot) && s.slots[task.destSlot]?.reservedBy == task.id) s.slots[task.destSlot].reservedBy = null;
                task.destSlot = null;
                task.to = new EndpointTruck(t.id);
                task.truckId = t.id;
                TaskSystem.DropLocks(c, f);
                f.steps = TaskSystem.CompileDropSteps(c, f, task);
                f.stepIndex = 0;
                f.stepProgress = 0;
                ForkliftSystem.RefreshStatus(c, f);
                return Ok($"{f.id} → load {p.id} onto {t.id}");
            }
            var dockDef = c.L.docks.FindFirst(x => x.id == dockId);
            string free = dockDef?.stageSlots.FindFirst(sid => string.IsNullOrEmpty(s.slots[sid]?.palletId) && string.IsNullOrEmpty(s.slots[sid]?.reservedBy));
            if (free == null) return Fail($"Dock {d.number}'s staging lane is full.");
            return ForkliftStoreAt(forkliftId, free);
        }

        public CommandResult ForkliftMoveTo(string forkliftId, double x, double z)
        {
            var s = S();
            var c = Ctx();
            var f = s.forklifts[forkliftId];
            if (f == null) return Fail("Not available.");
            string why = ReadyForOrders(s, f);
            if (why != null) return Fail(why);
            if (!string.IsNullOrEmpty(f.carried)) return Fail($"{f.id} is carrying a pallet: right-click a rack slot or dock to set it down.");
            // low on battery with a charger to go to: it would leave to charge as soon as it got there
            bool low = f.battery < WarningSystem.ChargeThreshold(s);
            if (low && StaffSystem.CanWork(s, f) && (!string.IsNullOrEmpty(f.chargerId) || ForkliftSystem.FreeCharger(c, f) != null))
                return Fail($"{f.id}'s battery is low ({Js.S(JsMath.Round(f.battery))}%), so it would go straight back to charge. Let it charge first, or lower the Auto-charge below setting (Settings, top right).");
            // not where another forklift holds position, or is on its way to
            var spot = TaskSystem.HoldSpot(c.L, f, x, TaskSystem.HeldSpots(s, f));
            if (spot == null) return Fail($"{f.id} has nowhere clear to wait near there.");
            if (!Interrupt(c, f)) return Fail($"{f.id} is busy.");
            f.steps = TaskSystem.MoveSteps(c, f, spot.Value);
            f.stepIndex = 0;
            f.stepProgress = 0;
            f.manual = true;
            f.holdX = x;
            ForkliftSystem.RefreshStatus(c, f);
            // Say where it will wait: by the lane the player pointed at, or on the cross aisle there, unless the nearest
            // place it may wait is further off, or has another lane's mouth between it and that lane.
            var node = Math.Abs(z - INTERIOR.crossZ) > Junctions.BOX_DEPTH ? NavGraph.NearestNode(c.L, x, z) : null;
            string lane = node != null ? LaneName(node.zone) : null;
            double @ref = lane != null && node != null ? c.L.nodes[NavGraph.MainEntry(c.L, node.id) ?? node.id].x : x;
            bool across = lane != null && NavGraph.Mouths(c.L).Any(m => Math.Abs(m.x - @ref) > 0.5 && (m.x - spot.Value.x) * (m.x - @ref) < 0);
            bool near = Math.Abs(spot.Value.x - @ref) <= TaskSystem.HOLD_NEAR && !across;
            string where = near ? $"the cross aisle {(lane != null ? $"by {lane}" : "there")}" : $"the nearest clear spot on the cross aisle{(lane != null ? $" to {lane}" : "")}";
            string how = lane != null ? "it waits there, out of the lane," : "it holds position";
            string later = low ? $" Its battery is low ({Js.S(JsMath.Round(f.battery))}%), so it leaves to charge once a charger is free." : "";
            return Ok($"{f.id} → {where}: {how} until you resume automatic work. It gives way to traffic, and goes back to automatic work if it would have to move far.{later}");
        }

        public CommandResult ForkliftCharge(string forkliftId, string chargerId = null)
        {
            var s = S();
            var c = Ctx();
            var f = s.forklifts[forkliftId];
            if (f == null) return Fail("Not available.");
            if (f.brokenUntil > s.time) return Fail(ReadyForOrders(s, f));
            if (!string.IsNullOrEmpty(f.chargerId) && f.steps.Any(x => x is StepCharge)) return Ok($"{f.id} is already charging.");
            if (!StaffSystem.Crewed(s, f)) return Fail(NoOperator(s, f));
            // the chosen charger is checked before anything is interrupted: a refused order changes nothing
            if (!string.IsNullOrEmpty(chargerId))
            {
                var st = s.chargers[chargerId];
                if (st == null) return Fail("Unknown charger.");
                if (!string.IsNullOrEmpty(st.forkliftId) && st.forkliftId != f.id) return Fail($"{chargerId} is in use by {st.forkliftId}.");
                if (!ForkliftSystem.ChargerOpen(c, f, chargerId)) return Fail($"Another forklift is standing in {chargerId}'s bay.");
            }
            if (!string.IsNullOrEmpty(f.carried))
            {
                // it goes once the pallet is down, to the charger chosen here or any free one
                f.chargeAfterJob = !string.IsNullOrEmpty(chargerId) ? (object)chargerId : true;
                return Ok($"{f.id} will charge{(!string.IsNullOrEmpty(chargerId) ? $" at {chargerId}" : "")} after it sets down {f.carried}.");
            }
            // its own reserved charger counts as free (a forklift plugged in after a charge can be topped up)
            string cid = !string.IsNullOrEmpty(chargerId) ? chargerId : !string.IsNullOrEmpty(f.chargerId) ? f.chargerId : ForkliftSystem.FreeCharger(c, f);
            if (string.IsNullOrEmpty(cid)) return Fail("All chargers are busy.");
            if (!Interrupt(c, f)) return Fail($"{f.id} is busy.");
            if (!ForkliftSystem.SendToCharger(c, f, cid, 100)) return Fail("That charger is busy.");
            f.chargeAfterJob = false;
            f.manual = false;
            ForkliftSystem.RefreshStatus(c, f);
            return Ok($"{f.id} → charger {cid}");
        }

        public CommandResult ForkliftResume(string forkliftId)
        {
            var s = S();
            var f = s.forklifts[forkliftId];
            if (f == null) return Fail("Not available.");
            if (!string.IsNullOrEmpty(f.carried)) return Fail($"{f.id} is carrying a pallet; place it first.");
            var c = Ctx();
            Interrupt(c, f);
            f.manual = false;
            f.chargeTarget = 0;
            f.chargeAfterJob = false;
            f.idleSince = s.time;
            ForkliftSystem.RefreshStatus(c, f);
            return Ok($"{f.id} is available for work.");
        }

        /// <summary>A preventive service now (the forklift must be free) or booked for tonight (Maintenance).</summary>
        /// <summary>Sell a forklift the site bought back (the newest first, when it stands free).</summary>
        public CommandResult SellForklift(string id)
        {
            var r = Maintenance.SellForklift(Ctx(), id);
            return r.ok ? Ok(r.message) : Fail(r.message);
        }

        public CommandResult ForkliftService(string id, bool tonight)
        {
            var c = Ctx();
            var r = Maintenance.ServiceForklift(c, id, tonight);
            if (r.ok) c.fx.Add(new SoundEffect { id = SoundId.click });
            return r.ok ? Ok(r.message) : Fail(r.message);
        }

        public CommandResult ForkliftCancelService(string id)
        {
            var r = Maintenance.CancelService(Ctx(), id);
            return r.ok ? Ok(r.message) : Fail(r.message);
        }
    }
}
