using System.Collections.Generic;
using System.Text.RegularExpressions;
using WareFlow.Sim.Systems;
using WareFlow.Sim.Tests.Ported;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The dock panel's word on a truck whose jobs wait in the list with no reason of their own (Waiting.DockWait's last
    /// case, WAIT-1): why the dispatcher (TaskSystem.Run, a round every 6 ticks) has given none of them a forklift, by its
    /// own checks on the state, so it never says forklifts are on the way when none is. Each case is a fresh game: TRK-2206
    /// loading at Dock 1 with its one load back in the list.
    /// </summary>
    public class DockWaitTests
    {
        /// <summary>A fresh game with TRK-2206's load waiting in the list, FL-01 free and FL-02 off the load (free, or on other work).</summary>
        static (SimHarness h, Truck t, Task job, Forklift f1, Forklift f2) AtDock1(bool f2Busy)
        {
            var h = Create();
            Quiet(h.s);
            var t = h.s.trucks["TRK-2206"];
            Assert.Equal("D1", t.assignedDock);
            var job = Assert.Single(h.s.tasks.Values.Filter(k => k.truckId == t.id));
            job.status = TaskStatus.pending;
            job.forkliftId = null;
            job.blockedReason = "";
            var f1 = h.s.forklifts["FL-01"];
            var f2 = h.s.forklifts["FL-02"];
            f2.taskId = f2Busy ? "T-other" : null;
            f2.steps = new List<ForkliftStep>();
            f2.stepIndex = 0;
            f2.status = f2Busy ? ForkliftStatus.moving : ForkliftStatus.idle;
            f2.waitingFor = null;
            Assert.True(TaskSystem.ForkliftAvailable(h.s, f1), "FL-01 is free for work");
            Assert.Equal(!f2Busy, TaskSystem.ForkliftAvailable(h.s, f2));
            return (h, t, job, f1, f2);
        }

        /// <summary>A job elsewhere that outranks any truck's: a recount of a rack pallet at priority 200 (at a door's lane when `dockId` is given).</summary>
        static Task Urgent(SimHarness h, string dockId = null)
        {
            var L = h.L();
            var p = h.s.pallets.Values.FindFirst(x => x.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack && string.IsNullOrEmpty(x.taskId));
            Assert.NotNull(p);
            var at = new EndpointSlot(((PalletInSlot)p.loc).slotId);
            return Factories.CreateTask(h.s, TaskType.recount, at, at, new TaskOpts { palletId = p.id, priority = 200, dockId = dockId });
        }

        static void Cause(EntityRef cause, string forkliftId)
        {
            Assert.NotNull(cause);
            Assert.Equal(EntityKind.forklift, cause.kind);
            Assert.Equal(forkliftId, cause.id);
        }

        [Fact(DisplayName = "free forklifts the next round gives the truck's work to: on the way, in the original's words, or how many of them")]
        public void FreeForkliftsTheNextRoundGivesTheTrucksWorkTo()
        {
            var (h, _, _, _, _) = AtDock1(f2Busy: true);
            var w = Waiting.DockWait(h.s, "D1");
            Assert.Equal("Waiting for a forklift", w.title);
            Assert.Equal("1 forklift is free and on the way to this work.", w.detail);
            Assert.Equal("", w.action);
            Assert.Equal(Tone.info, w.tone);
            Assert.Null(w.cause);
            // two free and one job: only one of them goes to it
            var (both, _, _, _, _) = AtDock1(f2Busy: false);
            Assert.Equal("2 forklifts are free: 1 of them takes this truck's work at the next dispatch round, in a moment.", Waiting.DockWait(both.s, "D1").detail);
        }

        [Fact(DisplayName = "a free forklift that a job ranking higher takes first: it says so, and that the truck waits for the next one")]
        public void AFreeForkliftThatAJobRankingHigherTakesFirst()
        {
            var (h, _, job, _, _) = AtDock1(f2Busy: true);
            Urgent(h);
            var w = Waiting.DockWait(h.s, "D1");
            Assert.Equal($"FL-01 is free, but 1 job that ranks higher takes it first: loading {job.palletId} waits for the next forklift to come free.", w.detail);
            Assert.Equal("Prioritize the truck (its panel) to have its pallets taken first.", w.action);
            Assert.Equal(Tone.info, w.tone);
        }

        [Fact(DisplayName = "a door with all the forklifts it takes on its work: which ones, the setting, and the forklift to look at; reading it changes nothing")]
        public void ADoorWithAllTheForkliftsItTakesOnItsWork()
        {
            var (h, _, job, _, f2) = AtDock1(f2Busy: true);
            h.s.settings.forkliftsPerDoor = 1;
            var other = Urgent(h, "D1");
            other.status = TaskStatus.active;
            other.forkliftId = f2.id;
            f2.taskId = other.id;
            string before = Fingerprint(h.s);
            var w = Waiting.DockWait(h.s, "D1");
            Assert.Equal(before, Fingerprint(h.s));
            Assert.Equal("Waiting for a forklift", w.title);
            Assert.Equal($"Dock 1 already has 1 forklift on its work (FL-02), all a door takes at once with Forklifts per door at One: loading {job.palletId} starts when it is through.", w.detail);
            Assert.Equal("", w.action);
            Assert.Equal(Tone.info, w.tone);
            Cause(w.cause, "FL-02");
            // at two a door the same work leaves room: FL-01 takes the load at the next round
            h.s.settings.forkliftsPerDoor = 2;
            Assert.Equal("1 forklift is free and on the way to this work.", Waiting.DockWait(h.s, "D1").detail);
        }

        [Fact(DisplayName = "every forklift busy: the original's words while the truck is next in line, how many jobs are ahead when it is not")]
        public void EveryForkliftBusy()
        {
            var (h, t, _, f1, _) = AtDock1(f2Busy: true);
            f1.taskId = "T-other";
            f1.status = ForkliftStatus.moving;
            var w = Waiting.DockWait(h.s, "D1");
            Assert.Equal("All 2 forklifts are busy with other work; this truck's pallets are next in line by priority.", w.detail);
            Assert.Equal("Prioritize the truck (its panel) to have its pallets taken first.", w.action);
            Assert.Equal(Tone.warn, w.tone);
            Assert.Null(w.cause);
            Urgent(h);
            Assert.Equal("All 2 forklifts are busy with other work, and 1 job ranks ahead of this truck's pallets.", Waiting.DockWait(h.s, "D1").detail);
            t.priority = true;
            Assert.Equal("", Waiting.DockWait(h.s, "D1").action);
        }

        [Fact(DisplayName = "every forklift busy and a job of another's ranks first at the truck's door, which takes one forklift: that job is named, not every job on the site counted ahead")]
        public void AJobOfAnothersTakesTheDoorFirst()
        {
            var (h, _, job, f1, _) = AtDock1(f2Busy: true);
            f1.taskId = "T-other";
            f1.status = ForkliftStatus.moving;
            h.s.settings.forkliftsPerDoor = 1;
            var urgent = Urgent(h, "D1");
            // a recount elsewhere that ranks below the truck's load
            var L = h.L();
            var p = h.s.pallets.Values.FindFirst(x => x.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack && string.IsNullOrEmpty(x.taskId) && x.id != urgent.palletId);
            Assert.NotNull(p);
            var at = new EndpointSlot(((PalletInSlot)p.loc).slotId);
            Factories.CreateTask(h.s, TaskType.recount, at, at, new TaskOpts { palletId = p.id, priority = 1 });
            var w = Waiting.DockWait(h.s, "D1");
            Assert.Equal($"Recounting {urgent.palletId} ranks first at Dock 1, which takes one forklift at a time with Forklifts per door at One: loading {job.palletId} starts when it is through.", w.detail);
            Assert.Equal("Prioritize the truck (its panel) to have its pallets taken first.", w.action);
            Assert.Equal(Tone.info, w.tone);
        }

        [Fact(DisplayName = "every forklift busy going back to loading another truck that has pallets ready at its door: this truck comes after that, and prioritizing would not change it")]
        public void BusyForkliftsGoingBackToLoadingAnotherTruckComeFirst()
        {
            var (h, _, _, f1, f2) = AtDock1(f2Busy: true);
            // TRK-2481 at Dock 2, being loaded by both forklifts, with one more load ready
            var x = h.s.trucks["TRK-2481"];
            Assert.NotNull(x);
            x.assignedDock = "D2";
            x.status = TruckStatus.loading;
            h.s.docks["D2"].truckId = x.id;
            var L = h.L();
            var used = new List<string>();
            void Load(Forklift f)
            {
                var p = h.s.pallets.Values.FindFirst(q => q.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack && string.IsNullOrEmpty(q.taskId) && !used.Contains(q.id));
                Assert.NotNull(p);
                used.Add(p.id);
                var k = Factories.CreateTask(h.s, TaskType.load, new EndpointSlot(((PalletInSlot)p.loc).slotId), new EndpointTruck(x.id), new TaskOpts { palletId = p.id, truckId = x.id, dockId = "D2" });
                if (f == null) return;
                k.status = TaskStatus.active;
                k.forkliftId = f.id;
                f.taskId = k.id;
                f.status = ForkliftStatus.moving;
            }
            Load(f1);
            Load(f2);
            // one load ready for two forklifts: whichever finishes first takes it, and the other comes to the rank order
            Load(null);
            var one = Waiting.DockWait(h.s, "D1");
            Assert.Equal("All 2 forklifts are busy with other work; this truck's pallets are next in line by priority.", one.detail);
            Assert.Equal("Prioritize the truck (its panel) to have its pallets taken first.", one.action);
            // a load ready for each: both go back to TRK-2481 first, whatever the priorities
            Load(null);
            string before = Fingerprint(h.s);
            var w = Waiting.DockWait(h.s, "D1");
            Assert.Equal(before, Fingerprint(h.s));
            Assert.Equal("All 2 forklifts are busy with other work, and FL-01 and FL-02 go back to loading TRK-2481 while it has pallets ready at the door: this truck's pallets come after that.", w.detail);
            Assert.Equal("", w.action);
            Assert.Equal(Tone.warn, w.tone);
            // and a job that ranks ahead of the truck's after that: the truck's priority can change that part
            Urgent(h);
            var then = Waiting.DockWait(h.s, "D1");
            Assert.Equal("All 2 forklifts are busy with other work, and FL-01 and FL-02 go back to loading TRK-2481 while it has pallets ready at the door; then 1 job ranks ahead of this truck's pallets.", then.detail);
            Assert.Equal("Prioritize the truck (its panel) to have its pallets taken first.", then.action);
        }

        [Fact(DisplayName = "no forklift free, one held for orders, and a job of another's ranking first at the truck's one-forklift door: the fix that frees a forklift comes first, the door after")]
        public void AHeldForkliftsFixComesBeforeTheDoorTakenFirst()
        {
            var (h, _, job, f1, _) = AtDock1(f2Busy: true);
            h.s.settings.forkliftsPerDoor = 1;
            f1.manual = true;
            var urgent = Urgent(h, "D1");
            var w = Waiting.DockWait(h.s, "D1");
            Assert.Equal($"No forklift can start loading {job.palletId} now: FL-02 is on other work; FL-01 is holding position for your orders. Recounting {urgent.palletId} ranks first at Dock 1, which takes one forklift at a time with Forklifts per door at One: loading {job.palletId} starts when it is through.", w.detail);
            Assert.Equal("Send FL-01 back to automatic work (Resume in its panel) to free it for this work.", w.action);
            Assert.Equal(Tone.warn, w.tone);
            Cause(w.cause, "FL-01");
        }

        [Fact(DisplayName = "no forklift free for other reasons: each one named, and the fix that frees one (resume, crew)")]
        public void NoForkliftFreeForOtherReasonsEachOneNamedAndTheFix()
        {
            var (h, _, job, f1, _) = AtDock1(f2Busy: true);
            // on charge: back at work from 90%
            f1.chargerId = "C1";
            h.s.chargers["C1"].forkliftId = f1.id;
            f1.battery = 40;
            var w = Waiting.DockWait(h.s, "D1");
            Assert.Equal($"No forklift can start loading {job.palletId} now: FL-02 is on other work; FL-01 is charging (40%) and takes work again from 90%. This truck's pallets are next in line by priority.", w.detail);
            Assert.Equal("Prioritize the truck (its panel) to have its pallets taken first.", w.action);
            Assert.Equal(Tone.warn, w.tone);
            Assert.Null(w.cause);
            h.s.chargers["C1"].forkliftId = null;
            f1.chargerId = null;
            f1.battery = 80;
            // holding position for the player's orders
            f1.manual = true;
            w = Waiting.DockWait(h.s, "D1");
            Assert.Contains("FL-01 is holding position for your orders", w.detail);
            Assert.Equal("Send FL-01 back to automatic work (Resume in its panel) to free it for this work.", w.action);
            Cause(w.cause, "FL-01");
            f1.manual = false;
            // nobody aboard
            var driver = h.s.staff?[f1.driverId ?? ""];
            if (driver != null) driver.status = StaffStatus.offsite;
            else f1.driverId = null;
            w = Waiting.DockWait(h.s, "D1");
            Assert.Contains("FL-01 has nobody aboard", w.detail);
            Assert.Equal("Put an operator on FL-01 for this shift in the Staff tab.", w.action);
            Cause(w.cause, "FL-01");
        }

        [Fact(DisplayName = "a forklift broken down with its card open: the repair is the fix, and with the card gone the truck's priority")]
        public void AForkliftBrokenDownWithItsCardOpen()
        {
            var (h, _, job, f1, f2) = AtDock1(f2Busy: true);
            var ev = EventSystem.TriggerEvent(h.Ctx(), EventKind.forkliftBreakdown);
            Assert.NotNull(ev);
            // the event picks one of the two at random: make it FL-01 whichever it picked, FL-02 on other work
            ev.data.forkliftId = f1.id;
            ev.entity = new EntityRef(EntityKind.forklift, f1.id);
            f1.brokenUntil = h.s.time + 90;
            f2.brokenUntil = 0;
            f2.taskId = "T-other";
            job.status = TaskStatus.pending;
            job.forkliftId = null;
            job.blockedReason = "";
            var w = Waiting.DockWait(h.s, "D1");
            Assert.Matches(new Regex($"^No forklift can start loading {job.palletId} now: FL-02 is on other work; FL-01 has broken down and is back in service at \\d\\d:\\d\\d\\. This truck's pallets are next in line by priority\\.$"), w.detail);
            Assert.Matches(new Regex(@"^Repair FL-01 now from its breakdown card \(\$\d+\) to have it back sooner\.$"), w.action);
            Cause(w.cause, "FL-01");
            ev.resolved = true;
            Assert.Equal("Prioritize the truck (its panel) to have its pallets taken first.", Waiting.DockWait(h.s, "D1").action);
        }
    }
}
