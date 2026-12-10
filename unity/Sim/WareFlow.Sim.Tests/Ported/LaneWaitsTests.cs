using System.Collections.Generic;
using System.Text.RegularExpressions;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/laneWaits.test.ts: jobs held back for a lane (dispatch admission, taskSystem's LANE_ADMIT) in the player's
    /// words. The dock panel says which lane its truck's load waits for and why, with the repair or the conveyor where one
    /// helps; Needs attention counts them apart from jobs waiting for a forklift; the delay breakdown books the truck's wait
    /// to the lanes; and neither it nor the forklift upgrade card offers another forklift as the answer.
    /// </summary>
    public class LaneWaitsTests
    {
        /// <summary>A fresh game: TRK-2206 loading at Dock 1, its load in jobs, both forklifts on other work.</summary>
        static (SimHarness h, Truck t, Task job) LoadingAtDock1()
        {
            var h = Create();
            Quiet(h.s);
            var t = h.s.trucks["TRK-2206"];
            Assert.Equal("D1", t.assignedDock);
            var mine = h.s.tasks.Values.Filter(k => k.truckId == t.id);
            Assert.True(mine.Count > 0, "its load is in jobs");
            foreach (var k in mine)
            {
                k.status = TaskStatus.pending;
                k.forkliftId = null;
                k.blockedReason = "";
            }
            foreach (var f in h.s.forklifts.Values)
            {
                f.taskId = "T-other";
                f.status = ForkliftStatus.moving;
                f.waitingFor = null;
            }
            return (h, t, mine[0]);
        }

        /// <summary>Hold `job` for `zone` as dispatch does (taskSystem's holdBack), with `holder` inside the lane.</summary>
        static void Hold(SimHarness h, Task job, string zone, string holder, string why)
        {
            h.s.locks[zone] = holder;
            job.heldBy = zone;
            job.blockedReason = why;
        }

        [Fact]
        public void TheSortingAreaIsNamedAsThePlayerSeesIt()
        {
            Assert.Equal("the sorting area", Waiting.LaneTitle("sort"));
            Assert.Equal("aisle 3", Waiting.LaneTitle("aisle:A3"));
        }

        [Fact]
        public void ADockWhoseTruckWaitsForAFullLaneSaysWhichAndWhyPointsAtTheForkliftInItAndOffersNothingToBuy()
        {
            var (h, _, job) = LoadingAtDock1();
            Hold(h, job, "aisle:A2", "FL-02", "Aisle 2 has 2 forklifts in it or on their way, all it takes at once: the job starts when one is through");
            var w = Waiting.DockWait(h.s, "D1");
            Assert.Equal("Waiting for aisle 2", w.title);
            Assert.Equal("Aisle 2 has 2 forklifts in it or on their way, all it takes at once: the job starts when one is through.", w.detail);
            Assert.True(w.action == "", "it clears by itself");
            Assert.Equal(Tone.info, w.tone);
            Fixture.Same(Fixture.ToJson(new EntityRef(EntityKind.forklift, "FL-02")), w.cause, "the cause");
        }

        [Fact]
        public void ALaneShutByABreakdownTheDockOffersTheRepairWhileTheBreakdownCardIsOpen()
        {
            var (h, _, job) = LoadingAtDock1();
            var ev = EventSystem.TriggerEvent(h.Ctx(), EventKind.forkliftBreakdown);
            var broken = h.s.forklifts[ev.data.forkliftId];
            Hold(h, job, "aisle:A1", broken.id, $"Aisle 1 is shut: {broken.id} has broken down in it (back in service at 09:00)");
            var w = Waiting.DockWait(h.s, "D1");
            Assert.Equal("Waiting for aisle 1", w.title);
            Assert.Equal(Tone.warn, w.tone);
            Assert.Matches(new Regex($"^Repair {broken.id} now from its breakdown card \\(\\${FORKLIFT_REPAIR.cost}\\) to open it sooner\\.$"), w.action);
            ev.resolved = true;
            Assert.True(Waiting.DockWait(h.s, "D1").action == "", "no card, no repair to offer");
        }

        [Fact]
        public void NeedsAttentionCountsHeldJobsApartItNeverCallsThemJobsWaitingForAForkliftNorOffersOne()
        {
            var (h, t, _) = LoadingAtDock1();
            // every forklift busy, and plenty of work waiting, all of it held back for one lane
            foreach (var f in h.s.forklifts.Values) f.busyTime = f.totalTime = 1e6;
            var jobs = h.s.tasks.Values.Filter(k => k.truckId == t.id);
            while (jobs.Count < 6) jobs.Add(Factories.CreateTask(h.s, TaskType.recount, jobs[0].from, jobs[0].from, new TaskOpts { truckId = t.id }));
            foreach (var k in jobs) Hold(h, k, "aisle:A2", "FL-02", "Aisle 2 has 2 forklifts in it or on their way, all it takes at once: the job starts when one is through");
            var list = Views.Bottlenecks(h.s);
            Assert.True(!list.Any(b => b.id == "fleet"), "no \"jobs waiting for a free forklift\"");
            var lanes = list.FindFirst(b => b.id == "lanes");
            Assert.True(lanes != null, "the held jobs are listed");
            Assert.Equal($"{jobs.Count} jobs wait for a lane", lanes.title);
            Assert.Matches(new Regex(@"^\d+ for aisle 2, which has all the forklifts it takes\. .*another forklift would only wait too\."), lanes.detail);
            Assert.Null(lanes.upgrade);
            // a couple held now and then is the normal run of work
            for (int i = Views.HELD_NOTICE - 1; i < jobs.Count; i++) jobs[i].heldBy = null;
            Assert.False(Views.Bottlenecks(h.s).Any(b => b.id == "lanes"));
        }

        [Fact]
        public void ADayLostToFullLanesTheAdviceSaysWhyAndNamesNoUpgradeAndTheForkliftCardWarnsAgainstBuyingOne()
        {
            var h = Create();
            Quiet(h.s);
            h.s.metrics.delayToday = new Dictionary<DelayCause, double> { [DelayCause.lanes] = 90 * SIM_SECONDS_PER_GAME_MINUTE, [DelayCause.forklift] = 10 * SIM_SECONDS_PER_GAME_MINUTE };
            var v = DelayViews.View(h.s);
            Assert.Equal(DelayCause.lanes, v.advice?.cause);
            Assert.Matches(new Regex(@"^Waiting for a lane: 1\.5 h lost today$"), v.advice.title);
            Assert.Matches(new Regex("more forklifts would only wait too"), v.advice.detail);
            Assert.DoesNotMatch(new Regex("Buy another forklift"), v.advice.detail);
            Assert.Null(v.advice.upgrade);
            var fit = GoalViews.Impact(h.s, UpgradeId.buyForklift);
            Assert.Equal(Tone.warn, fit.fitTone);
            Assert.Matches(new Regex(@"^Trucks lost 1\.5 h today while their jobs waited for lanes that had all the forklifts they take: another one would mostly wait too\.$"), fit.fit);
        }
    }
}
