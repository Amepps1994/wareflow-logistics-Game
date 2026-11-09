using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Depth
{
    /// <summary>
    /// Reputation that survives a bad evening (the 2.3 plan, phase 2 item 1, the rule Andrew took): a late shipment costs
    /// by how late it was, and the service's own losses at one site are capped per game hour.
    /// </summary>
    public class ReputationRuleTests
    {
        const double HOUR = SIM_SECONDS_PER_GAME_MINUTE * 60;

        [Fact(DisplayName = "a shipment only just late costs a third of one an hour late, and in between in proportion")]
        public void LatenessIsGraded()
        {
            Assert.Equal(REPUTATION.lateMin, LateReputation(0));
            Assert.Equal(-2, LateReputation(30), 9);
            Assert.Equal(REPUTATION.late, LateReputation(REPUTATION.lateFullMinutes));
            Assert.Equal(REPUTATION.late, LateReputation(400));
            Assert.True(LateReputation(5) > LateReputation(20) && LateReputation(20) > LateReputation(50));
            // a delivery a couple of minutes late against one an hour and a half late
            var h = Create();
            Quiet(h.s);
            h.s.reputation = 80;
            var little = h.s.shipments["SHP-78437"];
            little.deadline = h.s.time - 2 * SIM_SECONDS_PER_GAME_MINUTE;
            ShipmentSystem.DeliverOutbound(h.Ctx(), little);
            Assert.Equal(80 + LateReputation(2), h.s.reputation, 9);
            Assert.True(little.late);
            // an hour on, with the whole of that hour's cap to come
            h.s.time += HOUR;
            double before = h.s.reputation;
            var lot = h.s.shipments["SHP-78431"];
            lot.deadline = h.s.time - 90 * SIM_SECONDS_PER_GAME_MINUTE;
            ShipmentSystem.DeliverOutbound(h.Ctx(), lot);
            Assert.Equal(before + REPUTATION.late, h.s.reputation, 9);
        }

        [Fact(DisplayName = "the service's own losses at a site stop at the hourly cap, and what is held back is counted as spared")]
        public void LossesStopAtTheHourlyCap()
        {
            var h = Create();
            Quiet(h.s);
            h.s.reputation = 80;
            h.s.time = 10 * HOUR + 5;
            for (int i = 0; i < 6; i++) Helpers.AdjustReputation(h.s, -1.5, ReputationCause.late);
            Assert.Equal(80 - REPUTATION.hourCap, h.s.reputation, 9);
            Assert.Equal(9 - REPUTATION.hourCap, h.s.metrics.repSparedToday ?? 0, 9);
            Assert.Equal(-REPUTATION.hourCap, h.s.metrics.repToday[ReputationCause.late], 9);
            Assert.Equal(0, Helpers.CapRoom(h.s));
            // short loads and the road queue share the same hour's cap
            Helpers.AdjustReputation(h.s, -2, ReputationCause.@short);
            Helpers.AdjustReputation(h.s, -0.5, ReputationCause.road);
            Assert.Equal(80 - REPUTATION.hourCap, h.s.reputation, 9);
            // gains are never capped
            Helpers.AdjustReputation(h.s, 1, ReputationCause.onTime);
            Assert.Equal(81 - REPUTATION.hourCap, h.s.reputation, 9);
        }

        [Fact(DisplayName = "the cap starts again with each game hour")]
        public void TheCapStartsAgainEachHour()
        {
            var h = Create();
            Quiet(h.s);
            h.s.reputation = 90;
            h.s.time = 20 * HOUR + 1;
            Helpers.AdjustReputation(h.s, -10, ReputationCause.late);
            Assert.Equal(90 - REPUTATION.hourCap, h.s.reputation, 9);
            h.s.time = 21 * HOUR - 1;
            Helpers.AdjustReputation(h.s, -1, ReputationCause.late);
            Assert.Equal(90 - REPUTATION.hourCap, h.s.reputation, 9);
            h.s.time = 21 * HOUR;
            Assert.Equal(REPUTATION.hourCap, Helpers.CapRoom(h.s));
            Helpers.AdjustReputation(h.s, -1, ReputationCause.late);
            Assert.Equal(89 - REPUTATION.hourCap, h.s.reputation, 9);
            Assert.Equal(21, h.s.repHour.hour);
            Assert.Equal(1, h.s.repHour.lost, 9);
        }

        [Fact(DisplayName = "a choice of the player's, a client walking away and an accident cost what they cost, whatever the cap")]
        public void ChoicesClientsAndAccidentsAreNotCapped()
        {
            var h = Create();
            Quiet(h.s);
            h.s.reputation = 80;
            h.s.time = 3 * HOUR;
            Helpers.AdjustReputation(h.s, -REPUTATION.hourCap, ReputationCause.late);
            Assert.Equal(0, Helpers.CapRoom(h.s));
            Helpers.AdjustReputation(h.s, -3, ReputationCause.refused);
            Helpers.AdjustReputation(h.s, REPUTATION.declinedRush, ReputationCause.declined);
            Helpers.AdjustReputation(h.s, -2, ReputationCause.damaged);
            Helpers.AdjustReputation(h.s, Contracts.SLA.terminatedRep, ReputationCause.clients);
            Helpers.AdjustReputation(h.s, SAFETY.reputation, ReputationCause.safety);
            double expected = 80 - REPUTATION.hourCap - 3 + REPUTATION.declinedRush - 2 + Contracts.SLA.terminatedRep + SAFETY.reputation;
            Assert.Equal(expected, h.s.reputation, 9);
            Assert.Null(h.s.metrics.repSparedToday);
            foreach (var c in new[] { ReputationCause.refused, ReputationCause.declined, ReputationCause.damaged, ReputationCause.clients, ReputationCause.safety, ReputationCause.onTime })
                Assert.False(CappedReputationCause(c), c.ToString());
        }

        [Fact(DisplayName = "each site of a network has a cap of its own")]
        public void EachSiteHasItsOwnCap()
        {
            var first = InitialState.CreateInitialState(new NewGameOptions { seed = 20481 });
            first.progress.level = 4;
            var net = new Network(new List<GameState> { first });
            net.Active.state.economy.cash = 400000;
            net.Active.state.reputation = 90;
            net.Spread(net.Active.state);
            Assert.True(net.OpenSite("riverside").ok);
            foreach (var st in net.States) Quiet(st);
            net.Tick();
            double before = net.Active.state.reputation;
            foreach (var st in net.States) Helpers.AdjustReputation(st, -10, ReputationCause.late);
            net.Tick();
            // two sites, a cap each (the on-time gains of the tick aside: the sites are quiet)
            Assert.Equal(before - 2 * REPUTATION.hourCap, net.Active.state.reputation, 6);
            foreach (var st in net.States) Assert.Equal(net.Active.state.reputation, st.reputation, 9);
        }

        [Fact(DisplayName = "a save keeps the hour's count, and a day's spared reputation starts again at midnight")]
        public void SaveKeepsTheHourAndMidnightClearsTheSpared()
        {
            var h = Create();
            Quiet(h.s);
            h.s.reputation = 70;
            h.s.time = 23 * HOUR + 30 * SIM_SECONDS_PER_GAME_MINUTE;
            Helpers.AdjustReputation(h.s, -6, ReputationCause.late);
            var text = SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null));
            var back = SaveSystem.RestoreSave(text).state;
            Assert.Equal(h.s.repHour.hour, back.repHour.hour);
            Assert.Equal(h.s.repHour.lost, back.repHour.lost);
            Assert.Equal(2, back.metrics.repSparedToday ?? 0, 9);
            // midnight: the day's spared count starts again (the hour's own count runs on by the clock)
            var sim = new Simulation(back);
            back.time = 24 * HOUR - TICK / 2;
            back.day = 1;
            sim.Tick();
            sim.Tick();
            Assert.Equal(2, back.day);
            Assert.Equal(0, back.metrics.repSparedToday ?? -1);
        }

        [Fact(DisplayName = "a career saved before the rule loads with no hour counted and the whole cap to come")]
        public void OldSavesLoadWithTheWholeCap()
        {
            var h = Create();
            var text = SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null));
            Assert.DoesNotContain("repHour", text);
            Assert.DoesNotContain("repSparedToday", text);
            var back = SaveSystem.RestoreSave(text).state;
            Assert.Null(back.repHour);
            Assert.Equal(REPUTATION.hourCap, Helpers.CapRoom(back));
        }
    }
}
