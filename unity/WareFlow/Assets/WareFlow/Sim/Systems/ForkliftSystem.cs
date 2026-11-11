using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// ForkliftSystem (the original `systems/forkliftSystem.ts`): executes compiled steps, moves forklifts, handles zone
    /// locks, battery drain/charging, pallet transfers and idle behaviour.
    /// </summary>
    public static class ForkliftSystem
    {
        /// <summary>
        /// Development and test hook, off (null) in the game: told whenever a forklift breaks a jam by driving through the
        /// one in its way (see RunDrive), with what held the line up.
        /// </summary>
        public static Action<Forklift, Forklift, string> trafficTraceGhost;

        enum StepResult { wait, done, doneYield }

        enum HoldUpWhy { deadlock, stuck, queue, moving }

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            double dt = ctx.dt;
            var all = s.forklifts.Values;
            foreach (var f in all)
            {
                f.totalTime += dt;
                if (f.brokenUntil > s.time)
                {
                    f.status = ForkliftStatus.broken;
                    // limping out of a lane mouth to stop clear of it (breakDown); held up on the way, it stops where it is
                    if (f.pullOver == true && f.steps.Count > 0)
                    {
                        Execute(ctx, f, all);
                        if (f.steps.Count == 0 || f.blockedFor > 4) EndPullOver(f);
                    }
                    else f.speed = 0;
                    Junctions.SettleJunctions(s, ctx.L, f);
                    continue;
                }
                if (f.pullOver == true) EndPullOver(f);
                if (f.status == ForkliftStatus.broken)
                {
                    f.status = ForkliftStatus.idle;
                    // back from a service (systems/maintenance) or a repair
                    if (f.serviceUntil != null && f.serviceUntil.Value == f.brokenUntil) Helpers.Record(ctx, NotificationSeverity.success, $"{f.id} serviced", "Back on the floor: for two days about half of its faults are caught before they stop it.", new EntityRef(EntityKind.forklift, f.id));
                    else Helpers.Record(ctx, NotificationSeverity.success, $"{f.id} repaired", "Back in service.", new EntityRef(EntityKind.forklift, f.id));
                }
                double wasX = f.x, wasZ = f.z, wasH = f.heading;
                string wasOp = f.steps.At(f.stepIndex)?.op;
                Execute(ctx, f, all);
                Junctions.SettleJunctions(s, ctx.L, f);
                // the watchdog's clock: standing still in the middle of a drive, whatever the reason
                bool moved = MathUtil.Hypot(f.x - wasX, f.z - wasZ) > 0.02 || Math.Abs(MathUtil.AngleDiff(f.heading, wasH)) > 0.005;
                f.stalledFor = wasOp == "drive" && f.steps.At(f.stepIndex)?.op == "drive" && !moved ? (f.stalledFor ?? 0) + dt : 0;
                // battery
                bool moving = f.speed > 0.05;
                var step = f.steps.At(f.stepIndex);
                bool lifting = step is StepFork;
                double drain = (moving ? FORKLIFT.drainMove : lifting ? FORKLIFT.drainLift : FORKLIFT.drainIdle) * ctx.mods.batteryDrain * StaffSystem.OperatorPace(s, f).drain;
                // charging, or plugged in at a charger after a charge: no drain
                bool plugged = !string.IsNullOrEmpty(f.chargerId) && f.steps.Count == 0 && AtCharger(ctx, f);
                if (!(step is StepCharge) && !plugged) f.battery = MathUtil.Clamp(f.battery - drain * dt, 0, 100);
                f.status = DeriveStatus(ctx, f);
                bool busy = f.status != ForkliftStatus.idle && f.status != ForkliftStatus.charging && f.status != ForkliftStatus.broken;
                if (busy) f.busyTime += dt;
                // congestion: of the time with work in hand, how much went on waiting for lanes and each other
                if (busy)
                {
                    s.metrics.forkliftWorkToday = (s.metrics.forkliftWorkToday ?? 0) + dt;
                    if (f.status == ForkliftStatus.queued || f.status == ForkliftStatus.blocked) s.metrics.forkliftWaitToday = (s.metrics.forkliftWaitToday ?? 0) + dt;
                }
                // efficiency: busy share with a ~5 game-minute memory, scaled by battery health
                double k = 1 - JsMath.Exp(-dt / (SIM_SECONDS_PER_GAME_MINUTE * 5));
                f.efficiency += ((busy ? 1 : 0) * (0.75 + 0.25 * (f.battery / 100)) - f.efficiency) * k;
            }
            if (s.tick % 10 == 0) IdleBehaviour(ctx, all);
        }

        /// <summary>A broken-down forklift's limp out of a lane mouth is over: it stands still where it got to.</summary>
        static void EndPullOver(Forklift f)
        {
            f.pullOver = false;
            f.steps = new List<ForkliftStep>();
            f.stepIndex = 0;
            f.stepProgress = 0;
            f.speed = 0;
            f.blockedFor = 0;
            f.blockedBy = null;
        }

        static void Execute(SimContext ctx, Forklift f, List<Forklift> all)
        {
            // a queue place is kept only while the forklift is actually at that lane's acquire step
            var now = f.steps.At(f.stepIndex);
            if (f.waitingFor != null && !(now is StepAcquire na && na.zone == f.waitingFor)) TaskSystem.LeaveQueue(ctx.s, f);
            if (!(now is StepDrive) && !(now is StepAdvance)) f.blockedBy = null;
            // nobody aboard: it only finishes charging, and a charge that ends with nobody aboard still clears its
            // finished steps (left listed, the next operator would wait beside it for good, and it would keep the charger)
            if (!StaffSystem.Crewed(ctx.s, f) && !(f.steps.At(f.stepIndex) is StepCharge))
            {
                f.speed = 0;
                if (f.steps.Count > 0 && f.stepIndex >= f.steps.Count) ClearSteps(ctx, f);
                return;
            }
            int guard = 0;
            while (f.stepIndex < f.steps.Count && guard++ < 6)
            {
                var step = f.steps[f.stepIndex];
                var r = RunStep(ctx, f, step, all);
                if (r == StepResult.wait) return;
                f.stepIndex++;
                f.stepProgress = 0;
                if (r == StepResult.doneYield) return;
            }
            if (f.steps.Count > 0 && f.stepIndex >= f.steps.Count) ClearSteps(ctx, f);
        }

        /// <summary>Every step done: the forklift stands where it ended up.</summary>
        static void ClearSteps(SimContext ctx, Forklift f)
        {
            f.steps = new List<ForkliftStep>();
            f.stepIndex = 0;
            f.stepProgress = 0;
            f.speed = 0;
            if (f.taskId == null && f.chargerId == null) f.idleSince = ctx.s.time;
        }

        /// <summary>The truck door a forklift is working at: its steps run into a paperwork step before it drives off.</summary>
        static string DoorAt(Forklift f)
        {
            for (int i = f.stepIndex; i < f.steps.Count && i < f.stepIndex + 8; i++)
            {
                var st = f.steps[i];
                if (st is StepPaperwork pw) return pw.dockId;
                if (st is StepDrive || st is StepAcquire || st is StepRelease || st is StepFinish) return null;
            }
            return null;
        }

        /// <summary>Duration multiplier for fork work: upgrades and storage, the operator's skill and, at a truck door, its dock checker's.</summary>
        static double HandlingFor(SimContext ctx, Forklift f)
        {
            string door = DoorAt(f);
            return ctx.mods.handling / (StaffSystem.OperatorPace(ctx.s, f).handling * (!string.IsNullOrEmpty(door) ? StaffSystem.DoorPace(ctx.s, door) : 1));
        }

        static StepResult RunStep(SimContext ctx, Forklift f, ForkliftStep step, List<Forklift> all)
        {
            var s = ctx.s;
            double dt = ctx.dt;
            var mods = ctx.mods;
            switch (step)
            {
                case StepDrive drive:
                    return RunDrive(ctx, f, drive.path, all);
                case StepTurn turn:
                {
                    f.speed = 0;
                    f.heading = MathUtil.ApproachAngle(f.heading, turn.heading, FORKLIFT.turnRate * StaffSystem.OperatorPace(s, f).drive * dt);
                    return Math.Abs(MathUtil.AngleDiff(f.heading, turn.heading)) < 0.01 ? StepResult.doneYield : StepResult.wait;
                }
                case StepAdvance adv:
                {
                    double total = Math.Abs(adv.dist);
                    if (f.stepProgress == 0)
                    {
                        // backing out of a parking bay onto the cross aisle (or pulling in across it): look both ways first
                        string by = f.blockedFor < BAY_PATIENCE ? Junctions.ManoeuvreBlocker(s, ctx.L, f, adv.dist) : null;
                        if (by != null)
                        {
                            f.speed = 0;
                            f.blockedFor += dt;
                            f.blockedBy = by;
                            // It took a lane while waiting in its bay, and now someone stands across its way out (perhaps
                            // queueing for that very lane): it hands the lane back and waits again, so that one can go.
                            var before = f.steps.At(f.stepIndex - 1);
                            if (f.blockedFor > 2 && f.parked > 0.01 && before is StepAcquire ba && ba.start == true && s.locks[ba.zone] == f.id && Junctions.BayExitBlocked(s, f, adv.dist))
                            {
                                s.locks.Remove(ba.zone);
                                f.locks = f.locks.Filter(z => z != ba.zone);
                                f.stepIndex--;
                                f.blockedFor = 0;
                            }
                            return StepResult.wait;
                        }
                        f.blockedFor = 0;
                        f.blockedBy = null;
                    }
                    double v = FORKLIFT.advanceSpeed / HandlingFor(ctx, f);
                    double d = Math.Min(v * dt, total - f.stepProgress);
                    double sign = MathUtil.Sign(adv.dist);
                    f.x += JsMath.Cos(f.heading) * d * sign;
                    f.z += JsMath.Sin(f.heading) * d * sign;
                    f.stepProgress += d;
                    f.speed = v * 0.5;
                    if (f.stepProgress >= total - 1e-4)
                    {
                        f.parked += adv.dist;
                        if (Math.Abs(f.parked) < 0.02) f.parked = 0;
                        f.speed = 0;
                        return StepResult.doneYield;
                    }
                    return StepResult.wait;
                }
                case StepFork fork:
                {
                    double v = FORKLIFT.forkSpeed / HandlingFor(ctx, f);
                    double diff = fork.height - f.fork;
                    double d = MathUtil.Sign(diff) * Math.Min(Math.Abs(diff), v * dt);
                    // the hydraulics whine while the mast rises (twice a second at most; the sound's own cooldown spaces it further)
                    if (diff > 0.05 && s.tick % 15 == 0) ctx.fx.Add(new SoundEffect { id = SoundId.forkLift, x = f.x, z = f.z });
                    f.fork += d;
                    f.speed = 0;
                    return Math.Abs(fork.height - f.fork) < 0.004 ? StepResult.doneYield : StepResult.wait;
                }
                case StepAcquire acq:
                    return RunAcquire(ctx, f, acq, all);
                case StepRelease rel:
                {
                    if (s.locks[rel.zone] == f.id) s.locks.Remove(rel.zone);
                    f.locks = f.locks.Filter(z => z != rel.zone);
                    return StepResult.done;
                }
                case StepPick _:
                {
                    f.speed = 0;
                    f.stepProgress += dt;
                    if (f.stepProgress < FORKLIFT.transferTime * HandlingFor(ctx, f)) return StepResult.wait;
                    DoPick(ctx, f);
                    return StepResult.doneYield;
                }
                case StepDrop _:
                {
                    f.speed = 0;
                    f.stepProgress += dt;
                    if (f.stepProgress < FORKLIFT.transferTime * HandlingFor(ctx, f)) return StepResult.wait;
                    DoDrop(ctx, f);
                    return StepResult.doneYield;
                }
                case StepScan scan:
                {
                    f.speed = 0;
                    f.stepProgress += dt;
                    if (f.stepProgress < scan.seconds * HandlingFor(ctx, f) * mods.scanPace) return StepResult.wait;
                    DoScan(ctx, f);
                    return StepResult.doneYield;
                }
                case StepCharge charge:
                {
                    f.speed = 0;
                    var c = s.chargers[charge.chargerId];
                    if (c != null)
                    {
                        c.forkliftId = f.id;
                        f.chargerId = c.id;
                    }
                    double target = f.chargeTarget != 0 ? f.chargeTarget : FORKLIFT.chargeTarget;
                    double add = FORKLIFT.chargeRate * mods.chargeRate * dt;
                    double before = f.battery;
                    f.battery = Math.Min(100, f.battery + add);
                    double gained = f.battery - before;
                    if (c != null) c.energyToday += gained * 0.24;
                    // (at the hour's price on a time-of-use contract: PolicySystem)
                    s.economy.costAccumulator += PolicySystem.ChargeCost(s, gained);
                    if (f.battery >= target)
                    {
                        if (c != null) c.sessionsToday++;
                        f.chargeTarget = 0;
                        // stays plugged in at the charger until work arrives
                        return StepResult.doneYield;
                    }
                    return StepResult.wait;
                }
                case StepHold hold:
                {
                    f.speed = 0;
                    var task = f.taskId != null ? s.tasks[f.taskId] : null;
                    var p = f.carried != null ? s.pallets[f.carried] : null;
                    if (task == null || p == null) return StepResult.done;
                    if (task.destSlot != null || task.to is EndpointTruck)
                    {
                        f.steps = TaskSystem.CompileDropSteps(ctx, f, task);
                        f.stepIndex = 0;
                        f.stepProgress = 0;
                        return StepResult.wait;
                    }
                    if (s.time >= hold.until)
                    {
                        // nobody gave an order: put the pallet away automatically, and say where (a pallet the sorting
                        // area scanned goes by demand, as the put-away and StoreElsewhere place it; the 1.x game left the
                        // scan out here)
                        string slot = SlottingSystem.ChooseStorageSlot(ctx, p.sku, f.x, f.z, p.sorted == true) ?? Helpers.FindStageSlot(ctx, ctx.L.docks[0].id);
                        if (slot != null)
                        {
                            s.slots[slot].reservedBy = task.id;
                            task.destSlot = slot;
                            string waited = Format.FmtDuration(Format.GameMinutes(s.time - task.startedAt));
                            string where = task.from is EndpointSlot es && es.slotId == slot ? "returning it to" : "storing it at";
                            Helpers.Notify(ctx, NotificationSeverity.info, $"{f.id} is putting {p.id} away", $"No order came for it in {waited}, so it is {where} {ctx.L.slots[slot].label} and going back to automatic work.", new EntityRef(EntityKind.pallet, p.id));
                        }
                        else hold.until = s.time + 10;
                    }
                    return StepResult.wait;
                }
                case StepFinish _:
                {
                    FinishTask(ctx, f);
                    return StepResult.doneYield;
                }
                case StepReplan _:
                {
                    f.steps = Recompile(ctx, f);
                    f.stepIndex = 0;
                    f.stepProgress = 0;
                    return StepResult.wait;
                }
                case StepPaperwork pw:
                {
                    // a dock checker at the door signs for the pallet; otherwise the operator does it (quicker with IT's scanners)
                    f.speed = 0;
                    if (StaffSystem.CheckerAt(s, pw.dockId) != null) return StepResult.done;
                    f.stepProgress += dt;
                    return f.stepProgress >= STAFF.paperworkSeconds * mods.scanPace ? StepResult.doneYield : StepResult.wait;
                }
                default:
                    return StepResult.done;
            }
        }

        static StepResult RunAcquire(SimContext ctx, Forklift f, StepAcquire step, List<Forklift> all)
        {
            var s = ctx.s;
            double dt = ctx.dt;
            string zone = step.zone;
            // Waiting in a parking bay with a forklift standing across its way out: it does not take the lane yet (that
            // forklift may well be queueing for the same lane, and would never move).
            var @out = step.start == true && f.parked > 0.01 ? f.steps.At(f.stepIndex + 1) : null;
            if (@out is StepAdvance oa && oa.dist < 0 && Junctions.BayExitBlocked(s, f, oa.dist))
            {
                TaskSystem.LeaveQueue(s, f);
                f.speed = 0;
                f.blockedFor += dt;
                return StepResult.wait;
            }
            if (TryLock(s, f, zone))
            {
                f.waitingFor = null;
                f.blockedFor = 0;
                return StepResult.done;
            }
            // not a place to stand and wait (in a lane mouth, or on the way out of the lane it waits for): move up first
            if (f.waitingFor == null && !TaskSystem.CanWaitHere(ctx, f, f.stepIndex))
            {
                var steps = TaskSystem.QueueSpotSteps(ctx, f, f.stepIndex);
                if (steps != null)
                {
                    s.lockQueue[zone] = (s.lockQueue[zone] ?? new List<string>()).Filter(id => id != f.id);
                    f.steps = steps;
                    f.stepIndex = 0;
                    f.stepProgress = 0;
                    return StepResult.wait;
                }
            }
            f.waitingFor = zone;
            f.speed = 0;
            f.blockedFor += dt;
            // The lane is shut by a forklift broken down inside it: with no pallet aboard it hands the job back (the job
            // waits in the list, saying why: see taskSystem) and takes other work meanwhile rather than stand in line
            // until the repair is done. One carrying a pallet into that lane waits for it.
            string holderId = s.locks[zone];
            var holder = !string.IsNullOrEmpty(holderId) ? s.forklifts[holderId] : null;
            var job = f.taskId != null ? s.tasks[f.taskId] : null;
            if (holder != null && holder.brokenUntil > s.time + TaskSystem.BROKEN_LANE_WAIT && f.carried == null && job != null && !job.manual && !f.manual && f.blockedFor > 1)
            {
                CancelTaskBack(ctx, f, job);
                ClearSteps(ctx, f);
                f.blockedFor = 0;
                return StepResult.wait;
            }
            // carrying a pallet to be stored in a lane shut by a breakdown: it is stored somewhere else rather than wait for the repair
            if (holder != null && holder.brokenUntil > s.time + TaskSystem.BROKEN_LANE_WAIT && f.carried != null && job != null && !job.manual && !f.manual && f.blockedFor > 1)
            {
                var steps = StoreElsewhere(ctx, f, job, zone);
                if (steps != null)
                {
                    TaskSystem.LeaveQueue(s, f);
                    f.steps = steps;
                    f.stepIndex = 0;
                    f.stepProgress = 0;
                    f.blockedFor = 0;
                    return StepResult.wait;
                }
            }
            // Waiting on the cross aisle where a forklift with a lane (going into it or coming out) cannot get by: it moves
            // along and waits off this stretch of aisle rather than shut that one in.
            if (step.hold != true && f.parked <= 0.01 && Math.Abs(f.z - INTERIOR.crossZ) < 1.3 && f.blockedFor > 1.5)
            {
                if (all.Any(h => h != f && h.blockedBy == f.id && h.speed < 0.05 && h.blockedFor > 1 && h.locks.Count > 0))
                {
                    var (x0, x1) = Junctions.StretchAround(ctx.L, f.x);
                    var steps = TaskSystem.QueueSpotSteps(ctx, f, f.stepIndex, x0, x1);
                    if (steps != null)
                    {
                        TaskSystem.LeaveQueue(s, f);
                        f.steps = steps;
                        f.stepIndex = 0;
                        f.stepProgress = 0;
                        f.blockedFor = 0;
                        return StepResult.wait;
                    }
                }
            }
            // waiting inside another lane: back out to the cross aisle rather than keep a lane shut
            if (f.locks.Count > 0 && (WaitsOnItself(s, f, zone) || (f.blockedFor > FORKLIFT.giveWayAfter && OthersWaitFor(s, f))))
            {
                var steps = TaskSystem.GiveWaySteps(ctx, f, f.stepIndex);
                if (steps != null)
                {
                    TaskSystem.LeaveQueue(s, f);
                    f.steps = steps;
                    f.stepIndex = 0;
                    f.stepProgress = 0;
                    f.blockedFor = 0;
                }
            }
            return StepResult.wait;
        }

        sealed class Ahead
        {
            public Forklift o;
            public double ux;
            public double uz;
            public double along;
        }

        static StepResult RunDrive(SimContext ctx, Forklift f, List<Vec2> path, List<Forklift> all)
        {
            var s = ctx.s;
            double dt = ctx.dt;
            var mods = ctx.mods;
            if (f.stepProgress == 0)
            {
                double d0 = MathUtil.Hypot(path[0].x - f.x, path[0].z - f.z);
                f.stepProgress = d0 < 0.3 ? 1 : 0.5; // 0.5 marks "heading for path[0] first"
            }
            int i = f.stepProgress == 0.5 ? 0 : (int)Math.Floor(f.stepProgress);
            if (i >= path.Count) return StepResult.done;
            var target = path[i];
            double dx = target.x - f.x;
            double dz = target.z - f.z;
            double d = MathUtil.Hypot(dx, dz);
            if (d < 0.04)
            {
                i++;
                f.stepProgress = i;
                return i >= path.Count ? StepResult.done : StepResult.wait;
            }
            double desired = JsMath.Atan2(dz, dx);
            double diff = MathUtil.AngleDiff(f.heading, desired);
            // a skilled operator (or a lead foot) is quicker everywhere: on the straight, round corners and in turns
            double pace = StaffSystem.OperatorPace(s, f).drive;
            double turnStep = FORKLIFT.turnRate * pace * dt;
            if (Math.Abs(diff) > 0.85)
            {
                // Pivot on the spot before driving off. From a standstill on the cross aisle, not while a forklift stands
                // where it is turning to or within the sweep of its body. One that is waiting on this very forklift to
                // move: it pulls forward out of the way first. Nor into a junction box someone else has the right of way in.
                if (f.speed < 0.05 && Math.Abs(f.z - INTERIOR.crossZ) < 1.3 && f.blockedFor < PIVOT_PATIENCE && (f.stalledFor ?? 0) < FORKLIFT.watchdog)
                {
                    bool Stopped(Forklift g) => g.speed < 0.05 && (g.blockedFor > 0.5 || StandsStill(s, g));
                    bool Near(Forklift g) => MathUtil.Hypot(g.x - f.x, g.z - f.z) < 1.9 || MathUtil.Hypot(g.x - target.x, g.z - target.z) < FORKLIFT.bodyFront + FORKLIFT.bodyRear - 0.4;
                    var o = all.FindFirst(g => g != f && Stopped(g) && Near(g));
                    if (o == null)
                    {
                        string pb = Junctions.PivotBlocker(s, ctx.L, f);
                        o = s.forklifts[pb ?? ""];
                    }
                    if (o != null)
                    {
                        if (all.Any(g => g != f && g.blockedBy == f.id && g.speed < 0.05 && Behind(f, g)))
                        {
                            var steps = MoveOnSteps(ctx, f);
                            if (steps != null)
                            {
                                f.steps = steps;
                                f.stepIndex = 0;
                                f.stepProgress = 0;
                                f.blockedFor = 0;
                                f.blockedBy = null;
                                return StepResult.wait;
                            }
                        }
                        f.blockedFor += dt;
                        f.blockedBy = o.id;
                        return StepResult.wait;
                    }
                }
                f.heading = MathUtil.ApproachAngle(f.heading, desired, turnStep * 1.15);
                f.speed = Math.Max(0, f.speed - 6 * dt);
                return StepResult.wait;
            }
            f.heading = MathUtil.ApproachAngle(f.heading, desired, turnStep);
            double vmax = SimContext.ForkliftBaseSpeed(f.carried != null) * mods.forkliftSpeed * pace * (f.battery < FORKLIFT.criticalBattery || f.pullOver == true ? FORKLIFT.limpFactor : 1);
            vmax *= 1 - Math.Min(0.6, Math.Abs(diff) * 0.7);
            // slow before a sharp corner at the next waypoint, and at the end of the path
            // (unless the route carries straight on: past a lane it hands on, or into one that is free)
            Vec2? next = i + 1 < path.Count ? path[i + 1] : (i == path.Count - 1 ? CarriesOn(ctx, f, d) : null);
            if (next != null)
            {
                double turn = Math.Abs(MathUtil.AngleDiff(desired, JsMath.Atan2(next.Value.z - target.z, next.Value.x - target.x)));
                if (turn > 0.5) vmax = Math.Min(vmax, (1.1 + d * 1.2) * pace);
            }
            else vmax = Math.Min(vmax, (Math.Sqrt(2 * 2.4 * d) + 0.25) * pace);
            bool ghosting = s.time < f.ghostUntil;
            // right of way through the junction boxes ahead: it stops short of one it cannot have yet
            var gate = Junctions.JunctionGate(s, ctx.L, f, LookAhead(s, f, path, i, Junctions.GATE_SIGHT), ghosting);
            if (gate != null) vmax = Math.Min(vmax, Math.Sqrt(2 * 2.4 * gate.stop));
            // (breaking a jam, it drives through the traffic in front of it)
            var ahead = TrafficAhead(f, LookAhead(s, f, path, i, FOLLOW_SIGHT), all);
            var other = ahead?.o;
            var last = path[path.Count - 1];
            if (other != null && ghosting) other = null;
            // held up on the very spot this drive ends at, mid-move (turning round there, say): it moves off within its own patience
            bool HeldOnEnd(Forklift g) => g.speed < 0.05 && g.blockedFor > 0.5 && !StandsStill(s, g) && MathUtil.Hypot(g.x - last.x, g.z - last.z) < FORKLIFT.bodyFront + FORKLIFT.bodyRear;
            // still inside the forklift it drove through when the time was up: it carries on until it is clear
            if (other != null && !ghosting && s.time < f.ghostUntil + 2 && Junctions.BodiesOverlap(f, other)) other = null;
            Forklift blocker = null;
            if (other != null && ahead != null)
            {
                // the room between its forks (or load) and the other's body: centre to centre less both bodies' reach
                double gap = ahead.along - Junctions.BodyReach(f).front - Junctions.BodyBack(other, ahead.ux, ahead.uz);
                // following a forklift that is driving on along the route: keep its pace instead of stopping
                bool driving = other.steps.At(other.stepIndex) is StepDrive && other.speed > 0.05;
                double away = driving ? other.speed * (JsMath.Cos(other.heading) * ahead.ux + JsMath.Sin(other.heading) * ahead.uz) : 0;
                if (away > 0.3)
                {
                    // closer than it should be: slower than the leader until the room is back; further back, it may close up
                    vmax = Math.Min(vmax, FollowSpeed(gap, away));
                }
                else if (gap > STOP_GAP + 0.05)
                {
                    // one standing ahead, not yet close: it brakes to stop with room to spare
                    vmax = Math.Min(vmax, Math.Sqrt(2 * 2.4 * (gap - STOP_GAP)));
                }
                else
                {
                    blocker = other;
                    // held up short of the box by traffic: it is not waiting at the box, so it keeps no place in line for it
                    f.junctionWait = null;
                }
            }
            if (blocker == null && gate != null && gate.stop < 0.05 && gate.by != null) blocker = s.forklifts[gate.by];
            if (blocker != null)
            {
                f.speed = 0;
                f.blockedFor += dt;
                f.blockedBy = blocker.id;
                // Heading for a spot to queue for a lane, and a forklift already stands on it (queueing too, or idle): it
                // picks another spot rather than pull up behind, where it might stand in a junction.
                var nxt = f.steps.At(f.stepIndex + 1);
                var end = last;
                // a forklift standing on the spot this drive ends at (queueing, idle, broken down): go somewhere else
                bool atEnd = StandsStill(s, blocker) && MathUtil.Hypot(blocker.x - end.x, blocker.z - end.z) < FORKLIFT.bodyFront + FORKLIFT.bodyRear;
                // (one holding position for the player moves up for a forklift waiting behind it: it waits for that)
                if (atEnd && nxt is StepAcquire nq && nq.start != true && nq.hold != true && !(MakesWay(s, blocker) && Behind(blocker, f)))
                {
                    var steps = TaskSystem.QueueSpotSteps(ctx, f, f.stepIndex + 1);
                    if (steps != null)
                    {
                        f.steps = steps;
                        f.stepIndex = 0;
                        f.stepProgress = 0;
                        f.blockedFor = 0;
                        f.blockedBy = null;
                        return StepResult.wait;
                    }
                }
                // On its way to hold position for the player, and a forklift already stands on that spot: it holds at the
                // next place free of it instead. (One in the other lane, in its way only as it crosses over, leaves the spot free.)
                var nowStep = f.steps.At(f.stepIndex);
                bool onSpot = Math.Abs(blocker.z - end.z) < FORKLIFT.laneOffset;
                if (atEnd && onSpot && nxt == null && TaskSystem.HoldingPosition(f) && !(nowStep is StepDrive nd && nd.makeWay == true))
                {
                    var taken = TaskSystem.HeldSpots(s, f);
                    double bdir = MathUtil.Sign(blocker.z - INTERIOR.crossZ);
                    taken.Add(new Spot { x = blocker.x, dir = bdir != 0 && !double.IsNaN(bdir) ? bdir : 1 });
                    var spot = TaskSystem.HoldSpot(ctx.L, f, f.holdX.Value, taken);
                    var steps = spot != null ? TaskSystem.MoveSteps(ctx, f, spot.Value) : new List<ForkliftStep>();
                    if (steps.Count > 0)
                    {
                        f.steps = steps;
                        f.stepIndex = 0;
                        f.stepProgress = 0;
                        f.blockedFor = 0;
                        f.blockedBy = null;
                        return StepResult.wait;
                    }
                }
                // Driving out of a lane to pull up clear of it, and a forklift already stands on that spot: it pulls up at
                // the next clear spot beyond instead (or waits where it is, out of the junction).
                if (atEnd && nxt == null && Math.Abs(end.z - INTERIOR.crossZ) < 1.3 && Math.Abs(blocker.z - INTERIOR.crossZ) < 1.3)
                {
                    double dir = OrOne(MathUtil.Sign(end.x - f.x), MathUtil.Sign(JsMath.Cos(f.heading)));
                    var spot = TaskSystem.ClearSpot(ctx.L, blocker.x + dir * (FORKLIFT.bodyFront + FORKLIFT.bodyRear), dir);
                    if (spot != null && (spot.x - end.x) * dir > 0.5)
                    {
                        path.Add(new Vec2(spot.x, end.z));
                        return StepResult.wait;
                    }
                }
                var why = HoldUp(s, f, blocker);
                // stuck behind one standing still in its lane (not queueing for the same lane): pull out and pass when the way is clear
                if (why != HoldUpWhy.queue && f.blockedFor > FORKLIFT.passAfter && f.stepProgress != 0.5 && Overtaking.TryOvertake(ctx, f, path, i, blocker, all)) return StepResult.wait;
                // one held up on the very spot this drive ends at moves off within its own patience: this one gives it that long first
                if (HeldOnEnd(blocker) && f.blockedFor < PIVOT_PATIENCE + 2) return StepResult.wait;
                // Deadlock breaker of last resort: drive through only when the way will not clear by itself, or after a long
                // wait behind one that will not move off and cannot be passed. The watchdog: a forklift that has not moved
                // for a long while drives on, so that no knot of forklifts can hold the warehouse up for good.
                if (f.blockedFor > JamLimit(s, f, blocker) || (f.stalledFor ?? 0) > FORKLIFT.watchdog) BreakJam(s, f, blocker);
                return StepResult.wait;
            }
            f.blockedFor = 0;
            f.blockedBy = null;
            f.speed = f.speed < vmax ? Math.Min(vmax, f.speed + 3.2 * dt) : Math.Max(vmax, f.speed - 6 * dt);
            double stepLen = Math.Min(f.speed * dt, d);
            f.x += (dx / d) * stepLen;
            f.z += (dz / d) * stepLen;
            f.distanceToday += stepLen;
            if (stepLen >= d - 1e-5)
            {
                i++;
                f.stepProgress = i;
                if (i >= path.Count) return StepResult.done;
            }
            return StepResult.wait;
        }

        /// <summary>`a || b || 1` for signs (0 and NaN are falsy).</summary>
        static double OrOne(double a, double b)
        {
            if (a != 0 && !double.IsNaN(a)) return a;
            if (b != 0 && !double.IsNaN(b)) return b;
            return 1;
        }

        static double OrOne(double a) => a != 0 && !double.IsNaN(a) ? a : 1;

        /// <summary>
        /// The stretch of route in front of the forklift, about `reach` long: round the next corner and on into the next
        /// drive when the route carries on through a lane it hands on or already holds.
        /// </summary>
        static List<Vec2> LookAhead(GameState s, Forklift f, List<Vec2> path, int i, double reach)
        {
            var o = new List<Vec2> { new Vec2(f.x, f.z) };
            double len = 0;
            bool Add(List<Vec2> pts, int from)
            {
                for (int k = from; k < pts.Count; k++)
                {
                    var p = pts[k];
                    var lastP = o[o.Count - 1];
                    len += MathUtil.Hypot(p.x - lastP.x, p.z - lastP.z);
                    o.Add(p);
                    if (len >= reach) return true;
                }
                return false;
            }
            if (Add(path, i)) return o;
            for (int k = f.stepIndex + 1; k < f.steps.Count; k++)
            {
                var st = f.steps[k];
                if (st is StepRelease || (st is StepAcquire sa && s.locks[sa.zone] == f.id)) continue;
                if (!(st is StepDrive sd) || Add(sd.path, 0)) break;
            }
            return o;
        }

        /// <summary>The nearest forklift standing on (or driving along) the route ahead, if any, the route's direction where it is, and how far along it is.</summary>
        static Ahead TrafficAhead(Forklift f, List<Vec2> ahead, List<Forklift> all)
        {
            Ahead best = null;
            double bestAlong = double.PositiveInfinity;
            foreach (var o in all)
            {
                if (o == f) continue;
                if (Math.Abs(o.x - f.x) > FOLLOW_SIGHT + 2 || Math.Abs(o.z - f.z) > FOLLOW_SIGHT + 2) continue;
                double s0 = 0;
                for (int k = 1; k < ahead.Count && s0 < FOLLOW_SIGHT; k++)
                {
                    var a = ahead[k - 1];
                    var b = ahead[k];
                    double len = MathUtil.Hypot(b.x - a.x, b.z - a.z);
                    if (len < 1e-6) continue;
                    double ux = (b.x - a.x) / len;
                    double uz = (b.z - a.z) / len;
                    double t = MathUtil.Clamp((o.x - a.x) * ux + (o.z - a.z) * uz, 0, len);
                    double along = s0 + t;
                    if (along > 0.3 && along <= FOLLOW_SIGHT && along < bestAlong && MathUtil.Hypot(o.x - a.x - ux * t, o.z - a.z - uz * t) < 1.2)
                    {
                        bestAlong = along;
                        best = new Ahead { o = o, ux = ux, uz = uz, along = along };
                    }
                    s0 += len;
                }
            }
            return best;
        }

        /// <summary>The rest of the forklift's current job, planned afresh from where it stands.</summary>
        static List<ForkliftStep> Recompile(SimContext ctx, Forklift f)
        {
            var s = ctx.s;
            var L = ctx.L;
            var task = f.taskId != null ? s.tasks[f.taskId] : null;
            if (task != null)
            {
                if (f.carried != null)
                {
                    if (task.destSlot == null && !(task.to is EndpointTruck)) return new List<ForkliftStep> { new StepHold { until = s.time + 40 } };
                    return TaskSystem.CompileDropSteps(ctx, f, task);
                }
                if (task.manual && f.manual) return TaskSystem.CompileHoldSteps(ctx, f, task, s.time + 40);
                return TaskSystem.CompileTaskSteps(ctx, f, task);
            }
            if (f.chargerId != null) return TaskSystem.ChargeSteps(ctx, f, f.chargerId);
            var spot = !string.IsNullOrEmpty(f.parkedAt) ? L.parkSpots.FindFirst(p => "P:" + Js.S(p.x) == f.parkedAt) : null;
            if (spot != null) return TaskSystem.ParkSteps(ctx, f, spot);
            // on its way to where the player sent it: on from here
            var hold = TaskSystem.HoldingPosition(f) ? TaskSystem.HoldSpot(L, f, f.holdX.Value, TaskSystem.HeldSpots(s, f)) : null;
            if (hold != null) return TaskSystem.MoveSteps(ctx, f, hold.Value);
            return new List<ForkliftStep>();
        }

        /// <summary>
        /// Steps that take a forklift standing on the cross aisle forward, the way it faces, to the next spot clear of every
        /// lane mouth (out of the way of whoever waits behind it), and then plan on from there.
        /// </summary>
        static List<ForkliftStep> MoveOnSteps(SimContext ctx, Forklift f)
        {
            double c = JsMath.Cos(f.heading);
            if (Math.Abs(c) < 0.7 || Math.Abs(f.z - INTERIOR.crossZ) > 1.3) return null;
            double dir = MathUtil.Sign(c);
            double z = INTERIOR.crossZ + dir * FORKLIFT.laneOffset;
            // the next clear spot that nobody stands on
            var spot = TaskSystem.MoveOnSpot(ctx.L, f.x, dir);
            for (int k = 0; spot != null && k < 4 && SpotTaken(ctx.s, f, spot.x, z); k++) spot = TaskSystem.MoveOnSpot(ctx.L, spot.x, dir);
            if (spot == null || (spot.x - f.x) * dir < 1.5) return null;
            return new List<ForkliftStep> { new StepDrive { path = new List<Vec2> { new Vec2(f.x, f.z), new Vec2(spot.x, z) } }, new StepReplan() };
        }

        /// <summary>
        /// A pallet on its way into the racks whose rack slot lies in `shut`, a lane a breakdown has shut: the slot is
        /// handed back and the pallet goes to the best free slot elsewhere, as if that lane had no room. The new drop steps
        /// from where the forklift stands, or null when it must wait after all.
        /// </summary>
        static List<ForkliftStep> StoreElsewhere(SimContext ctx, Forklift f, Task task, string shut)
        {
            var s = ctx.s;
            var L = ctx.L;
            var p = f.carried != null ? s.pallets[f.carried] : null;
            string old = task.destSlot;
            if (p == null || old == null || (task.type != TaskType.putaway && task.type != TaskType.unload)) return null;
            var def = L.slots[old];
            if (def == null || def.kind != SlotKind.rack || L.nodes[def.node]?.zone != shut) return null;
            // the shut lane's free slots count as taken while the new slot is chosen
            var blocked = new List<string>();
            foreach (var id in L.rackSlotIds)
            {
                var st = s.slots[id];
                if (st == null || st.reservedBy != null || st.palletId != null || L.nodes[L.slots[id].node]?.zone != shut) continue;
                st.reservedBy = "-";
                blocked.Add(id);
            }
            string slot;
            try
            {
                slot = SlottingSystem.ChooseStorageSlot(ctx, p.sku, f.x, f.z, p.sorted == true);
            }
            finally
            {
                foreach (var id in blocked) s.slots[id].reservedBy = null;
            }
            if (slot == null || slot == old) return null;
            if (s.slots[old]?.reservedBy == task.id) s.slots[old].reservedBy = null;
            s.slots[slot].reservedBy = task.id;
            task.destSlot = slot;
            return TaskSystem.CompileDropSteps(ctx, f, task);
        }

        /// <summary>
        /// A forklift with no bay or charger to go to that stands where it should not wait: inside a lane, holding it, or
        /// on the cross aisle on or right against another forklift in its lane. Steps to the nearest place it may stand by
        /// instead, or null where it stands is fine or there is nowhere.
        /// </summary>
        public static List<ForkliftStep> StandBySteps(SimContext ctx, Forklift f, List<Forklift> all)
        {
            var L = ctx.L;
            if (f.parked > 0.01) return null;
            if (f.locks.Count == 0)
            {
                if (Math.Abs(f.z - INTERIOR.crossZ) > 1.3) return null;
                double dir = OrOne(MathUtil.Sign(JsMath.Cos(f.heading)));
                if (!SpotTaken(ctx.s, f, f.x, INTERIOR.crossZ + dir * FORKLIFT.laneOffset)) return null;
            }
            var taken = new List<Spot>(TaskSystem.HeldSpots(ctx.s, f));
            foreach (var o in all)
            {
                if (o == f || o.parked > 0.01 || Math.Abs(o.z - INTERIOR.crossZ) > 1.4) continue;
                // where it stands, and where a forklift on its way to stand by is heading
                StepDrive lastDrive = null;
                for (int i = o.steps.Count - 1; i >= 0; i--) if (o.steps[i] is StepDrive sd) { lastDrive = sd; break; }
                var p = lastDrive != null && o.taskId == null ? lastDrive.path[lastDrive.path.Count - 1] : new Vec2(o.x, o.z);
                taken.Add(new Spot { x = p.x, dir = OrOne(MathUtil.Sign(p.z - INTERIOR.crossZ)) });
            }
            var spot = TaskSystem.HoldSpot(L, f, f.x, taken);
            if (spot == null || (f.locks.Count == 0 && Math.Abs(spot.Value.x - f.x) < 0.3 && Math.Abs(f.z - (INTERIOR.crossZ + spot.Value.dir * FORKLIFT.laneOffset)) < 0.3)) return null;
            var steps = TaskSystem.MoveSteps(ctx, f, spot.Value);
            return steps.Count > 0 ? steps : null;
        }

        /// <summary>Is another forklift standing on this spot of the cross aisle?</summary>
        static bool SpotTaken(GameState s, Forklift f, double x, double z)
        {
            double reach = FORKLIFT.bodyFront + FORKLIFT.bodyRear + 0.3;
            return s.forklifts.Some(o => o != f && o.speed < 0.05 && Math.Abs(o.z - z) < 1.0 && Math.Abs(o.x - x) < reach);
        }

        /// <summary>How far ahead a driving forklift looks for traffic on its route: room for both bodies, braking from full speed and a margin.</summary>
        const double FOLLOW_SIGHT = 6.5;
        /// <summary>Room a forklift leaves between its front and the body of one standing ahead when it stops behind it (m).</summary>
        const double STOP_GAP = 0.3;

        /// <summary>The pace to follow a leader moving away at `away` with `gap` metres between the bodies.</summary>
        static double FollowSpeed(double gap, double away)
        {
            if (gap <= 0.15) return 0;
            if (gap < 0.8) return (away * (gap - 0.15)) / 0.65;
            return away + Math.Sqrt(2 * 2.4 * (gap - 0.8));
        }

        /// <summary>Seconds held up by `o` before the jam is broken: soon in a ring of forklifts, later behind one that will not move off.</summary>
        static double JamLimit(GameState s, Forklift f, Forklift o)
        {
            var why = HoldUp(s, f, o);
            return why == HoldUpWhy.deadlock ? FORKLIFT.ghostAfter : why == HoldUpWhy.stuck ? FORKLIFT.ghostAfter * 4 : FORKLIFT.ghostAfter * 25;
        }

        /// <summary>Deadlock breaker of last resort: drive through `o` (see RunDrive).</summary>
        static void BreakJam(GameState s, Forklift f, Forklift o)
        {
            if (trafficTraceGhost != null)
            {
                var why = HoldUp(s, f, o);
                double limit = JamLimit(s, f, o);
                var chain = new List<string>();
                HoldUp(s, f, o, chain);
                string label = (f.stalledFor ?? 0) > FORKLIFT.watchdog && f.blockedFor <= limit ? "watchdog" : why == HoldUpWhy.deadlock || why == HoldUpWhy.stuck ? why.ToString() : $"{why} (timed out)";
                trafficTraceGhost(f, o, $"{label} [{f.id}→{string.Join("→", chain)}]");
            }
            f.stalledFor = 0;
            f.ghostUntil = s.time + 2.2;
            f.blockedFor = 0;
        }

        /// <summary>Seconds a forklift holds off turning round beside a stopped forklift before it turns anyway.</summary>
        const double PIVOT_PATIENCE = 5;
        /// <summary>Seconds a forklift waits in its bay for the aisle in front to clear before it backs out anyway.</summary>
        const double BAY_PATIENCE = 12;

        /// <summary>Is `g` behind `f` (on the side `f`'s tail points to)?</summary>
        static bool Behind(Forklift f, Forklift g) => (g.x - f.x) * JsMath.Cos(f.heading) + (g.z - f.z) * JsMath.Sin(f.heading) < 0;

        /// <summary>Stopped and staying stopped for now: queueing for a lane, idle, broken down or without a driver.</summary>
        static bool StandsStill(GameState s, Forklift o)
        {
            if (o.speed > 0.05) return false;
            if (o.steps.Count == 0 || o.brokenUntil > s.time || !StaffSystem.Crewed(s, o)) return true;
            string op = o.steps.At(o.stepIndex)?.op;
            return op == "acquire" || op == "hold";
        }

        /// <summary>Holding position for the player: it pulls forward (or gives up its place) for a forklift waiting behind it.</summary>
        static bool MakesWay(GameState s, Forklift o) => TaskSystem.HoldingPosition(o) && o.taskId == null && o.steps.Count == 0 && o.brokenUntil <= s.time && StaffSystem.Crewed(s, o);

        /// <summary>The next lane this forklift's route queues for (from its current step on), if any.</summary>
        static string NextLane(Forklift f)
        {
            for (int k = f.stepIndex; k < f.steps.Count; k++)
            {
                var st = f.steps[k];
                if (st is StepAcquire sa && !f.locks.Contains(sa.zone)) return sa.zone;
                if (!(st is StepDrive) && !(st is StepRelease) && !(st is StepAcquire)) return null;
            }
            return null;
        }

        /// <summary>
        /// What the line of forklifts in front of `f` (starting with `o`) is held up by: a ring of forklifts each waiting
        /// for the next ('deadlock'), a forklift that will not move off by itself ('stuck'), the lane `f` queues for too
        /// ('queue'), or one still driving or working that will clear the way ('moving').
        /// </summary>
        static HoldUpWhy HoldUp(GameState s, Forklift f, Forklift o, List<string> chain = null)
        {
            string lane = NextLane(f);
            var seen = new HashSet<string> { f.id };
            var cur = o;
            for (int k = 0; cur != null && k < 16; k++)
            {
                chain?.Add(cur.id);
                if (seen.Contains(cur.id)) return HoldUpWhy.deadlock;
                seen.Add(cur.id);
                if (cur.brokenUntil > s.time || cur.steps.Count == 0 || !StaffSystem.Crewed(s, cur)) return HoldUpWhy.stuck;
                string op = cur.steps.At(cur.stepIndex)?.op;
                if (op == "hold") return HoldUpWhy.stuck;
                if (op == "acquire" && !string.IsNullOrEmpty(cur.waitingFor))
                {
                    if (cur.waitingFor == lane) return HoldUpWhy.queue;
                    // it goes once the forklift in that lane has come out
                    string holder = s.locks[cur.waitingFor];
                    if (string.IsNullOrEmpty(holder) || s.forklifts[holder] == null) return HoldUpWhy.moving;
                    cur = s.forklifts[holder];
                    continue;
                }
                if ((op != "drive" && op != "advance") || cur.speed > 0.05 || string.IsNullOrEmpty(cur.blockedBy)) return HoldUpWhy.moving;
                cur = s.forklifts[cur.blockedBy];
            }
            return cur != null ? HoldUpWhy.deadlock : HoldUpWhy.moving;
        }

        /// <summary>Take the lane's lock if it is free and nobody is ahead in its queue (stale places are dropped).</summary>
        static bool TryLock(GameState s, Forklift f, string zone)
        {
            string holder = s.locks[zone];
            if (holder == f.id) return Claim(s, f, zone);
            if (!string.IsNullOrEmpty(holder) && s.forklifts[holder] == null) s.locks.Remove(zone); // stale holder (forklift removed)
            var q = (s.lockQueue[zone] ?? new List<string>()).Filter(id => id == f.id || s.forklifts[id]?.waitingFor == zone);
            s.lockQueue[zone] = q;
            if (!q.Contains(f.id)) q.Add(f.id);
            if (!string.IsNullOrEmpty(s.locks[zone]) || q[0] != f.id) return false;
            return Claim(s, f, zone);
        }

        static bool Claim(GameState s, Forklift f, string zone)
        {
            s.locks[zone] = f.id;
            var q = s.lockQueue[zone];
            if (q != null) s.lockQueue[zone] = q.Filter(id => id != f.id);
            if (!f.locks.Contains(zone)) f.locks.Add(zone);
            return true;
        }

        /// <summary>Could `f` take the lane's lock right now without waiting?</summary>
        static bool LockFree(GameState s, Forklift f, string zone)
        {
            string holder = s.locks[zone];
            if (holder == f.id) return true;
            if (!string.IsNullOrEmpty(holder) && s.forklifts[holder] != null) return false;
            var q = (s.lockQueue[zone] ?? new List<string>()).Filter(id => s.forklifts[id]?.waitingFor == zone && id != f.id);
            return q.Count == 0;
        }

        /// <summary>Does the chain of forklifts holding the lane `zone` (each waiting for the next) lead back to `f`?</summary>
        static bool WaitsOnItself(GameState s, Forklift f, string zone)
        {
            string z = zone;
            var seen = new HashSet<string>();
            for (int k = 0; !string.IsNullOrEmpty(z) && k < 12; k++)
            {
                string h = s.locks[z];
                if (string.IsNullOrEmpty(h)) return false;
                if (h == f.id) return true;
                if (seen.Contains(h)) return false;
                seen.Add(h);
                z = s.forklifts[h]?.waitingFor;
            }
            return false;
        }

        /// <summary>Is anyone queueing for a lane `f` holds?</summary>
        static bool OthersWaitFor(GameState s, Forklift f) =>
            f.locks.Any(z => (s.lockQueue[z] ?? new List<string>()).Any(id => id != f.id && s.forklifts[id]?.waitingFor == z));

        /// <summary>
        /// At the end of a drive, where the route carries on: past a lane it hands on and into one it can take now, the
        /// next drive's first waypoint (so the forklift does not brake to a stop in between). A free lane ahead is claimed
        /// as the forklift closes in, so nobody else takes it at the last moment.
        /// </summary>
        static Vec2? CarriesOn(SimContext ctx, Forklift f, double remaining)
        {
            var s = ctx.s;
            var cur = (StepDrive)f.steps[f.stepIndex];
            var end = cur.path[cur.path.Count - 1];
            for (int k = f.stepIndex + 1; k < f.steps.Count; k++)
            {
                var st = f.steps[k];
                if (st is StepRelease) continue;
                if (st is StepAcquire sa)
                {
                    if (!LockFree(s, f, sa.zone)) return null;
                    double brake = (f.speed * f.speed) / (2 * 2.4) + 1;
                    if (remaining > brake) return null;
                    TryLock(s, f, sa.zone);
                    if (s.locks[sa.zone] != f.id) return null;
                    continue;
                }
                if (!(st is StepDrive sd)) return null;
                foreach (var p in sd.path) if (MathUtil.Hypot(p.x - end.x, p.z - end.z) > 0.05) return p;
                return null;
            }
            return null;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Transfers
        // -------------------------------------------------------------------------------------------------------------

        static void DoPick(SimContext ctx, Forklift f)
        {
            var s = ctx.s;
            var L = ctx.L;
            var task = f.taskId != null ? s.tasks[f.taskId] : null;
            if (task == null) return;
            if (task.from is EndpointTruck et)
            {
                var t = s.trucks[et.truckId];
                // nothing comes off a truck that is no longer at this door (sent away mid-unload)
                if (t == null || !Helpers.IsDockedStatus(t) || (!string.IsNullOrEmpty(task.dockId) && t.assignedDock != task.dockId)) return;
                string pid = !string.IsNullOrEmpty(task.palletId) && t.cargo.Contains(task.palletId) ? task.palletId : null;
                if (pid == null) pid = t.cargo.Last();
                if (string.IsNullOrEmpty(pid)) return;
                t.cargo = t.cargo.Filter(x => x != pid);
                var p = s.pallets[pid];
                p.loc = new PalletOnForklift(f.id);
                p.taskId = task.id;
                // off the reefer: a frozen pallet's clock starts (ColdChain)
                ColdChain.Out(ctx, p);
                task.palletId = pid;
                f.carried = pid;
                t.lastProgressAt = s.time;
                var sh = s.shipments[t.shipmentId];
                if (sh != null && sh.type == ShipmentType.inbound) sh.picked++;
                // counted against its advice note by the dock checker at the door, or signed for unchecked (StockSystem)
                StockSystem.Received(ctx, p, t.assignedDock);
            }
            else if (task.from is EndpointSlot es)
            {
                var st = s.slots[es.slotId];
                string pid = st?.palletId;
                if (st == null || string.IsNullOrEmpty(pid)) return;
                st.palletId = null;
                var p = s.pallets[pid];
                p.loc = new PalletOnForklift(f.id);
                p.taskId = task.id;
                f.carried = pid;
                // out of the freezer rack (or on from a lane, where it was out already): ColdChain
                ColdChain.Out(ctx, p);
                var def = L.slots[es.slotId];
                var sh = !string.IsNullOrEmpty(p.shipmentId) ? s.shipments[p.shipmentId] : null;
                // picked for an order, from the racks or cross-docked from a sort lane
                if (def != null && (def.kind == SlotKind.rack || def.kind == SlotKind.sort || def.kind == SlotKind.repack) && sh?.type == ShipmentType.outbound && task.type == TaskType.pick)
                {
                    sh.picked++;
                    SlottingSystem.RecordDemand(s, p.sku); // slotting: every outbound pick counts towards the product's demand
                }
                // lifting it out of the racks may knock an upright (Racking)
                Racking.Handled(ctx, f, es.slotId);
            }
            double px = f.x + JsMath.Cos(f.heading) * FORKLIFT.reach;
            double pz = f.z + JsMath.Sin(f.heading) * FORKLIFT.reach;
            ctx.fx.Add(new SoundEffect { id = SoundId.loadClunk, x = px, z = pz });
        }

        public static void DoDrop(SimContext ctx, Forklift f)
        {
            var s = ctx.s;
            var L = ctx.L;
            var task = f.taskId != null ? s.tasks[f.taskId] : null;
            string pid = f.carried;
            if (task == null || string.IsNullOrEmpty(pid)) return;
            var p = s.pallets[pid];
            if (p == null)
            {
                f.carried = null;
                return;
            }
            if (!string.IsNullOrEmpty(task.destSlot))
            {
                var st = s.slots[task.destSlot];
                st.palletId = pid;
                if (st.reservedBy == task.id) st.reservedBy = null;
                p.loc = new PalletInSlot(task.destSlot);
                var def = L.slots[task.destSlot];
                // back in the freezer racks: a frozen pallet's clock stops (ColdChain)
                if (def?.kind == SlotKind.rack && def.zone == SlotZone.cold) ColdChain.In(p);
                if (def?.kind == SlotKind.rack)
                {
                    var sh = !string.IsNullOrEmpty(p.shipmentId) ? s.shipments[p.shipmentId] : null;
                    // an inbound tag, or one whose record is already gone, comes off: the pallet is plain stock now
                    if (sh == null || sh.type == ShipmentType.inbound)
                    {
                        if (sh != null)
                        {
                            sh.loaded++;
                            StockedInbound(s, sh);
                        }
                        p.shipmentId = null;
                    }
                    if (task.type == TaskType.unload || task.type == TaskType.putaway)
                    {
                        s.metrics.putawayToday++;
                        p.receivedAt = s.time;
                        var pr = Products.Product(p.sku);
                        ctx.fx.Add(new FloatEffect { x = def.x, y = def.y + 1.6, z = def.z, text = $"+{Js.S(p.recordedUnits)} {pr.name}", tone = FloatTone.info });
                    }
                }
                // setting it down in the racks may knock an upright (Racking)
                Racking.Handled(ctx, f, task.destSlot);
            }
            else if (task.to is EndpointTruck et)
            {
                var t = s.trucks[et.truckId];
                if (t != null)
                {
                    t.cargo.Add(pid);
                    p.loc = new PalletOnTruck(t.id);
                    // in its reefer: the clock stops (ColdChain)
                    ColdChain.In(p);
                    t.lastProgressAt = s.time;
                    var sh = s.shipments[t.shipmentId];
                    if (sh != null && sh.type == ShipmentType.outbound)
                    {
                        sh.loaded++;
                        if (sh.status == ShipmentStatus.orderConfirmed || sh.status == ShipmentStatus.picked) sh.status = ShipmentStatus.loading;
                        if (p.damaged) sh.damagedShipped++;
                        // short of its records: the customer will find it so (StockSystem)
                        StockSystem.Loaded(s, sh, p);
                    }
                }
            }
            p.taskId = null;
            f.carried = null;
            f.movesToday++;
            s.metrics.moveStamps.Add(s.time);
            // a crew on the pallet bonus earns it (PolicySystem)
            PolicySystem.PalletMoved(ctx);
            var wp = Helpers.PalletWorldPos(s, L, p);
            // a pallet landing on a rack's wire deck rings differently from one set down on the floor or in a trailer
            bool onRack = !string.IsNullOrEmpty(task.destSlot) && L.slots[task.destSlot]?.kind == SlotKind.rack;
            ctx.fx.Add(new SoundEffect { id = onRack ? SoundId.rackClunk : SoundId.loadClunk, x = wp.x, z = wp.z });
        }

        static void DoScan(SimContext ctx, Forklift f)
        {
            var s = ctx.s;
            var task = f.taskId != null ? s.tasks[f.taskId] : null;
            if (string.IsNullOrEmpty(task?.palletId)) return;
            var p = s.pallets[task.palletId];
            if (p == null) return;
            double diff = p.recordedUnits - p.units;
            p.recordedUnits = p.units;
            // a cycle count the warehouse system booked says its result quietly (StockSystem)
            bool cycle = StockSystem.Counted(ctx, task, p, diff);
            if (diff != 0)
            {
                s.metrics.shrinkToday += diff;
                if (!cycle) Helpers.Notify(ctx, NotificationSeverity.info, $"Recount done: {p.id}", $"{Products.Product(p.sku).name}: records corrected by {(diff > 0 ? "−" : "+")}{Js.S(Math.Abs(diff))} units.", new EntityRef(EntityKind.pallet, p.id));
            }
            p.taskId = null;
        }

        /// <summary>
        /// A delivery's dock-to-stock time, as a distribution centre measures it: from its arrival at the gate until the
        /// last pallet off it is in the racks (or cross-docked to an order). Booked once, when the last one lands.
        /// </summary>
        public static void StockedInbound(GameState s, Shipment sh)
        {
            if (sh.stocked == true || (sh.status != ShipmentStatus.delivered && sh.status != ShipmentStatus.cancelled)) return;
            if (sh.loaded + (sh.crossDocked ?? 0) < sh.picked) return;
            sh.stocked = true;
            double from = sh.steps.arrived ?? sh.steps.delivered ?? s.time;
            var list = s.metrics.dockToStockSamples ??= new List<double>();
            list.Add(Format.GameMinutes(s.time - from));
            if (list.Count > 24) list.RemoveAt(0);
        }

        public static void FinishTask(SimContext ctx, Forklift f)
        {
            var s = ctx.s;
            var task = f.taskId != null ? s.tasks[f.taskId] : null;
            if (task != null)
            {
                if (!string.IsNullOrEmpty(task.destSlot) && s.slots[task.destSlot]?.reservedBy == task.id) s.slots[task.destSlot].reservedBy = null;
                task.status = TaskStatus.done;
                s.tasks.Remove(task.id);
                // a forklift that has loaded a cage onto a truck stays with that truck while it has more ready (taskSystem)
                f.loadingTruck = task.type == TaskType.load && task.to is EndpointTruck lt && string.IsNullOrEmpty(f.carried) ? lt.truckId : null;
            }
            if (!string.IsNullOrEmpty(f.carried))
            {
                // Destination vanished mid-task (truck left early): set the pallet down in the nearest free staging slot.
                var p = s.pallets[f.carried];
                if (p != null)
                {
                    p.taskId = null;
                    string best = null;
                    double bd = double.PositiveInfinity;
                    foreach (var d in ctx.L.docks)
                    {
                        foreach (var sid in d.stageSlots)
                        {
                            var st = s.slots[sid];
                            if (st == null || st.palletId != null || st.reservedBy != null) continue;
                            var def = ctx.L.slots[sid];
                            double dd = Math.Abs(def.x - f.x) + Math.Abs(def.z - f.z);
                            if (dd < bd)
                            {
                                bd = dd;
                                best = sid;
                            }
                        }
                    }
                    if (best != null)
                    {
                        s.slots[best].palletId = p.id;
                        p.loc = new PalletInSlot(best);
                        if (!string.IsNullOrEmpty(p.shipmentId) && s.shipments[p.shipmentId]?.status == ShipmentStatus.inTransit) p.shipmentId = null;
                    }
                }
                f.carried = null;
            }
            f.taskId = null;
            f.manual = false;
            f.idleSince = s.time;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Status & idle behaviour
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>A player's order shows in the forklift's status at once, also while the game is paused (the tick re-derives it too).</summary>
        public static void RefreshStatus(SimContext ctx, Forklift f)
        {
            if (f.brokenUntil <= ctx.s.time) f.status = DeriveStatus(ctx, f);
        }

        static ForkliftStatus DeriveStatus(SimContext _ctx, Forklift f)
        {
            var step = f.steps.At(f.stepIndex);
            if (step is StepCharge) return ForkliftStatus.charging;
            if (!string.IsNullOrEmpty(f.waitingFor)) return ForkliftStatus.queued;
            if (f.blockedFor > 0.6) return ForkliftStatus.blocked;
            if (f.steps.Count == 0) return ForkliftStatus.idle;
            if (string.IsNullOrEmpty(f.taskId)) return ForkliftStatus.moving;
            // where are we relative to the pick and drop steps?
            int pickIdx = -1;
            int dropIdx = -1;
            for (int k = 0; k < f.steps.Count; k++)
            {
                var st = f.steps[k];
                if ((st is StepPick || st is StepScan) && pickIdx < 0) pickIdx = k;
                if (st is StepDrop) dropIdx = k;
            }
            int i = f.stepIndex;
            bool isDrive = step is StepDrive || step is StepAcquire || step is StepRelease;
            if (!string.IsNullOrEmpty(f.carried))
            {
                if (dropIdx >= 0 && i >= dropIdx - 3 && !isDrive) return ForkliftStatus.droppingOff;
                return ForkliftStatus.carrying;
            }
            if (pickIdx >= 0 && i <= pickIdx && !isDrive) return ForkliftStatus.pickingUp;
            if (pickIdx >= 0 && i > pickIdx && i <= pickIdx + 3 && !isDrive && dropIdx < 0) return ForkliftStatus.pickingUp;
            if (dropIdx >= 0 && i > dropIdx && !isDrive) return ForkliftStatus.droppingOff;
            return ForkliftStatus.moving;
        }

        static void IdleBehaviour(SimContext ctx, List<Forklift> all)
        {
            var s = ctx.s;
            var L = ctx.L;
            foreach (var f in all)
            {
                if (f.brokenUntil > s.time || !string.IsNullOrEmpty(f.taskId) || f.steps.Count > 0) continue;
                // idle on the cross aisle with a forklift held up behind it: it pulls forward out of the way (one holding
                // position for the player also for a forklift backing out of a parking bay across it, or pulling into one)
                bool Waiting(Forklift g) => Behind(f, g) || (TaskSystem.HoldingPosition(f) && g.steps.At(g.stepIndex) is StepAdvance);
                if (string.IsNullOrEmpty(f.chargerId) && string.IsNullOrEmpty(f.parkedAt) && StaffSystem.Crewed(s, f) && all.Any(g => g != f && g.blockedBy == f.id && g.speed < 0.05 && Waiting(g)))
                {
                    var drive = MoveOnSteps(ctx, f)?.At(0) as StepDrive;
                    if (drive != null)
                    {
                        // Holding position for the player, and this would take it a long way from where it was sent: it gives
                        // the place up rather than creep off along the aisle, and still pulls forward to let that one by.
                        double away = TaskSystem.HoldingPosition(f) ? Math.Abs(drive.path[drive.path.Count - 1].x - f.holdX.Value) : 0;
                        if (away > TaskSystem.HOLD_NEAR && away > Math.Abs(f.x - (f.holdX ?? 0)))
                        {
                            f.manual = false;
                            f.holdX = null;
                            Helpers.Notify(ctx, NotificationSeverity.info, $"{f.id} gave up its position", "It had to pull forward a long way from where you sent it to let traffic by, so it went back to automatic work.", new EntityRef(EntityKind.forklift, f.id));
                        }
                        f.steps = new List<ForkliftStep> { new StepDrive { path = drive.path, makeWay = true } };
                        f.stepIndex = 0;
                        f.stepProgress = 0;
                        continue;
                    }
                    // holding position for the player at the end of the line, with no room to pull forward: it gives up the
                    // hold (and drives off to park or work, below) rather than shut that one in
                    if (TaskSystem.HoldingPosition(f) && TaskSystem.CanHoldHere(L, f))
                    {
                        f.manual = false;
                        f.holdX = null;
                        Helpers.Notify(ctx, NotificationSeverity.info, $"{f.id} gave up its position", "It stood in another forklift’s way with no room to pull forward, so it went back to automatic work.", new EntityRef(EntityKind.forklift, f.id));
                    }
                }
                // A charger reservation with no charge under way: carry on charging, or go back to a charger.
                if (!string.IsNullOrEmpty(f.chargerId) && f.battery < FORKLIFT.chargeTarget - 6)
                {
                    if (AtCharger(ctx, f))
                    {
                        f.steps = new List<ForkliftStep> { new StepCharge { chargerId = f.chargerId } };
                        f.stepIndex = 0;
                        f.stepProgress = 0;
                        continue;
                    }
                    TaskSystem.LeaveCharger(s, f);
                }
                // nobody aboard: it stays where it is
                if (!StaffSystem.Crewed(s, f)) continue;
                // its operator is walking round it (PreUseCheck): it stays where it is until that is done
                if (PreUseCheck.Checking(s, f)) continue;
                // A charge ordered while it was carrying: go now the pallet is down, to the charger it was given unless that
                // one has been taken meanwhile (it waits, out of dispatch, until a charger is free).
                if (f.chargeAfterJobSet)
                {
                    string chosen = f.chargeAfterJobCharger != null && ChargerOpen(ctx, f, f.chargeAfterJobCharger) ? f.chargeAfterJobCharger : null;
                    string c = chosen ?? (!string.IsNullOrEmpty(f.chargerId) ? f.chargerId : FreeCharger(ctx, f));
                    if (!string.IsNullOrEmpty(c) && SendToCharger(ctx, f, c, 100))
                    {
                        f.chargeAfterJob = false;
                        continue;
                    }
                }
                // a driver whose shift is over just parks it for the next crew (unless it is holding position, below)
                bool onShift = StaffSystem.CanWork(s, f);
                // Low battery: head for a charger (or wait for one to free up). One holding position for the player goes
                // too, so it never runs flat there; that ends the hold.
                // (raised while the batteries are topped up before a power limit: WarningSystem)
                double threshold = WarningSystem.ChargeThreshold(s);
                if (onShift && string.IsNullOrEmpty(f.chargerId) && f.battery < threshold)
                {
                    string c = FreeCharger(ctx, f);
                    if (c != null)
                    {
                        if (TaskSystem.HoldingPosition(f))
                        {
                            f.manual = false;
                            f.holdX = null;
                            Helpers.Notify(ctx, NotificationSeverity.info, $"{f.id} left its position to charge", $"Battery at {Js.S(JsMath.Round(f.battery))}%. Once charged it goes back to automatic work.", new EntityRef(EntityKind.forklift, f.id));
                        }
                        SendToCharger(ctx, f, c);
                        continue;
                    }
                }
                // Holding position where the player sent it: it stays put (making way, above, when it must) until resumed.
                // Anywhere it may not wait it moves on to the nearest place it may, if that is no further from where it was
                // sent, or failing that goes back to automatic work.
                if (TaskSystem.HoldingPosition(f))
                {
                    if (TaskSystem.CanHoldHere(L, f)) continue;
                    var spot = TaskSystem.HoldSpot(L, f, f.holdX.Value, TaskSystem.HeldSpots(s, f));
                    var steps = spot != null && Math.Abs(spot.Value.x - f.holdX.Value) <= Math.Max(TaskSystem.HOLD_NEAR, Math.Abs(f.x - f.holdX.Value)) ? TaskSystem.MoveSteps(ctx, f, spot.Value) : new List<ForkliftStep>();
                    if (steps.Count > 0)
                    {
                        f.steps = steps;
                        f.stepIndex = 0;
                        f.stepProgress = 0;
                        continue;
                    }
                    f.manual = false;
                    f.holdX = null;
                    Helpers.Notify(ctx, NotificationSeverity.info, $"{f.id} gave up its position", "It had stopped where it may not wait, with nowhere near to move on to, so it went back to automatic work.", new EntityRef(EntityKind.forklift, f.id));
                }
                // Smart dispatch tops up batteries during lulls.
                if (onShift && string.IsNullOrEmpty(f.chargerId) && ctx.mods.smart && f.battery < 45)
                {
                    int pending = s.tasks.CountWhere(t => t.status == TaskStatus.pending);
                    int idleCount = all.Count(o => TaskSystem.ForkliftAvailable(s, o));
                    if (pending == 0 && idleCount > 1)
                    {
                        string c = FreeCharger(ctx, f);
                        if (c != null)
                        {
                            SendToCharger(ctx, f, c);
                            continue;
                        }
                    }
                }
                // Park when idle for a moment (not when already parked or plugged in).
                if (string.IsNullOrEmpty(f.chargerId) && string.IsNullOrEmpty(f.parkedAt) && s.time - f.idleSince > 1.5)
                {
                    // a bay is taken while it is booked, or while a forklift is still in it
                    var taken = new HashSet<string>();
                    foreach (var o in all) if (o != f && !string.IsNullOrEmpty(o.parkedAt)) taken.Add(o.parkedAt);
                    bool Occupied(ParkSpot p) => all.Any(o => o != f && Math.Abs(o.x - p.x) < 1.2 && Math.Abs(o.z - p.z) < 2.2);
                    ParkSpot best = null;
                    double bd = double.PositiveInfinity;
                    foreach (var p in L.parkSpots)
                    {
                        if (taken.Contains("P:" + Js.S(p.x)) || Occupied(p)) continue;
                        double d = Math.Abs(p.x - f.x) + Math.Abs(p.z - f.z);
                        if (d < bd)
                        {
                            bd = d;
                            best = p;
                        }
                    }
                    if (best != null)
                    {
                        f.steps = TaskSystem.ParkSteps(ctx, f, best);
                        f.stepIndex = 0;
                        f.stepProgress = 0;
                        f.parkedAt = "P:" + Js.S(best.x);
                    }
                    else
                    {
                        // every bay taken (a big fleet): it plugs in at a free charger rather than stand on the cross aisle
                        string c = onShift ? FreeCharger(ctx, f) : null;
                        if (c != null) SendToCharger(ctx, f, c);
                        else
                        {
                            // no bay and no charger: it stands by on the cross aisle, but never on another forklift
                            var steps = StandBySteps(ctx, f, all);
                            if (steps != null)
                            {
                                f.steps = steps;
                                f.stepIndex = 0;
                                f.stepProgress = 0;
                            }
                        }
                    }
                }
            }
            // forklifts leaving their parking spot clear the reservation
            foreach (var f in all)
            {
                if (!string.IsNullOrEmpty(f.parkedAt) && !string.IsNullOrEmpty(f.taskId)) f.parkedAt = null;
                if (!string.IsNullOrEmpty(f.chargerId) && !string.IsNullOrEmpty(f.taskId)) TaskSystem.LeaveCharger(s, f);
            }
        }

        /// <summary>Is the forklift standing in its reserved charging bay?</summary>
        static bool AtCharger(SimContext ctx, Forklift f)
        {
            var c = !string.IsNullOrEmpty(f.chargerId) ? ctx.L.chargers.FindFirst(k => k.id == f.chargerId) : null;
            return c != null && MathUtil.Hypot(f.x - c.x, f.z - c.z) < 1.8;
        }

        /// <summary>The charger is open to this forklift: nobody booked on it or standing in its bay, or its own reservation.</summary>
        public static bool ChargerOpen(SimContext ctx, Forklift f, string chargerId)
        {
            var st = ctx.s.chargers[chargerId];
            return st != null && (st.forkliftId == f.id || (string.IsNullOrEmpty(st.forkliftId) && !BayTaken(ctx, chargerId, f)));
        }

        /// <summary>Is another forklift standing in this charger's bay, booked or not?</summary>
        static bool BayTaken(SimContext ctx, string chargerId, Forklift except = null)
        {
            var c = ctx.L.chargers.FindFirst(k => k.id == chargerId);
            return c != null && ctx.s.forklifts.Some(o => o != except && MathUtil.Hypot(o.x - c.x, o.z - c.z) < 1.8);
        }

        public static string FreeCharger(SimContext ctx, Forklift f = null)
        {
            var s = ctx.s;
            foreach (var c in ctx.L.chargers)
            {
                var st = s.chargers[c.id];
                if (st != null && string.IsNullOrEmpty(st.forkliftId) && !BayTaken(ctx, c.id, f)) return c.id;
            }
            return null;
        }

        public static bool SendToCharger(SimContext ctx, Forklift f, string chargerId, double target = FORKLIFT.chargeTarget)
        {
            var s = ctx.s;
            var st = s.chargers[chargerId];
            if (st == null || !ChargerOpen(ctx, f, chargerId)) return false;
            if (!string.IsNullOrEmpty(f.taskId))
            {
                var task = s.tasks[f.taskId];
                if (task != null && string.IsNullOrEmpty(f.carried)) CancelTaskBack(ctx, f, task);
                else return false;
            }
            st.forkliftId = f.id;
            f.chargerId = chargerId;
            f.chargeTarget = target;
            f.parkedAt = null;
            f.steps = TaskSystem.ChargeSteps(ctx, f, chargerId);
            f.stepIndex = 0;
            f.stepProgress = 0;
            return true;
        }

        /// <summary>
        /// A job that goes back in the queue still bound for its own slot, held for it: an automatic move to the place it
        /// was booked for (the slotting system's re-slot, a damaged cage to the repack bench). Nothing chooses a move's
        /// place again when a forklift takes it (TaskSystem.ResolveDestination), so with it dropped no forklift could take
        /// the job again; kept, the job is as it was booked. Every other job finds its place afresh.
        /// </summary>
        public static bool KeepsDestination(Task task) =>
            task.type == TaskType.move && !task.manual && !string.IsNullOrEmpty(task.destSlot) && task.to is EndpointSlot es && es.slotId == task.destSlot;

        /// <summary>Put an un-started task back in the queue (forklift not carrying anything).</summary>
        public static void CancelTaskBack(SimContext ctx, Forklift f, Task task)
        {
            var s = ctx.s;
            task.status = TaskStatus.pending;
            task.forkliftId = null;
            if (!KeepsDestination(task))
            {
                if (!string.IsNullOrEmpty(task.destSlot) && s.slots[task.destSlot]?.reservedBy == task.id) s.slots[task.destSlot].reservedBy = null;
                task.destSlot = null;
            }
            if (task.type == TaskType.pick && task.to is EndpointTruck && !string.IsNullOrEmpty(task.shipmentId)) task.to = new EndpointOutbound(task.shipmentId);
            if (task.manual) TaskSystem.CancelTask(s, task);
            f.taskId = null;
            TaskSystem.DropLocks(ctx, f);
        }

        public static readonly double DOCK_DOOR_Z = INTERIOR.doorNodeZ;
    }
}
