using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Tests.Depth
{
    /// <summary>
    /// Difficulty at New game (the proposal's deeper-management item 15) and the career's seed (item 17): Standard is the
    /// game as it always was; Relaxed and Demanding change the starting cash, the penalties, reputation losses and how
    /// often the incident cards come; the same seed starts the same career.
    /// </summary>
    public class DifficultyTests
    {
        static GameState New(Difficulty? d, int seed = 20481, bool unit = true) =>
            InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = seed, unit = unit, difficulty = d });

        [Fact(DisplayName = "Standard is the game as it always was, to the last value, and is kept as no difficulty at all")]
        public void StandardIsAsBefore()
        {
            var plain = new Simulation(New(null));
            var standard = new Simulation(New(Difficulty.standard));
            Assert.Null(standard.state.progress.difficulty);
            for (int i = 0; i < 6000; i++)
            {
                plain.Tick();
                standard.Tick();
            }
            Assert.Empty(Fixture.Diff(Fixture.ToJson(plain.state), Fixture.ToJson(standard.state)));
            Assert.DoesNotContain("difficulty", SaveSystem.Serialize(SaveSystem.MakeSaveFile(standard.state, null)));
        }

        [Fact(DisplayName = "Relaxed starts with $40,000, charges less, loses reputation more slowly and spaces the cards out")]
        public void Relaxed()
        {
            var s = New(Difficulty.relaxed);
            Assert.Equal(Difficulty.relaxed, s.progress.difficulty);
            Assert.Equal(40000, s.economy.cash);
            Assert.Equal(DIFFICULTY.RELAXED, DIFFICULTY.Of(s.progress));
            s.reputation = 80;
            Helpers.AdjustReputation(s, SAFETY.reputation, ReputationCause.safety);
            Assert.Equal(80 + SAFETY.reputation * DIFFICULTY.RELAXED.reputationLoss, s.reputation, 9);
            Helpers.AdjustReputation(s, 1, ReputationCause.onTime);
            Assert.Equal(81 + SAFETY.reputation * DIFFICULTY.RELAXED.reputationLoss, s.reputation, 9);
        }

        [Fact(DisplayName = "an order's late penalty is the difficulty's share of the standard one")]
        public void PenaltiesFollowTheDifficulty()
        {
            (double revenue, double penalty) Of(Difficulty? d)
            {
                var s = New(d, unit: false);
                var ctx = SimContext.Make(s, new List<SimEffect>(), TICK);
                var id = ScheduleSystem.ScheduleOutbound(ctx, new OutboundOpts { sku = "WTR-24", pallets = 3 });
                return (s.shipments[id].revenue, s.shipments[id].penalty);
            }
            var standard = Of(null);
            var relaxed = Of(Difficulty.relaxed);
            var demanding = Of(Difficulty.demanding);
            Assert.Equal(standard.revenue, relaxed.revenue);
            Assert.Equal(JsMath.Round(standard.revenue * ECONOMY.latePenaltyShare), standard.penalty);
            Assert.Equal(JsMath.Round(relaxed.revenue * ECONOMY.latePenaltyShare * DIFFICULTY.RELAXED.penalties), relaxed.penalty);
            Assert.Equal(JsMath.Round(demanding.revenue * ECONOMY.latePenaltyShare * DIFFICULTY.DEMANDING.penalties), demanding.penalty);
            Assert.True(relaxed.penalty < standard.penalty && standard.penalty < demanding.penalty);
        }

        [Fact(DisplayName = "Demanding starts with $20,000, and its cards come closer together")]
        public void DemandingCardsComeCloser()
        {
            double Gap(Difficulty? d)
            {
                var s = New(d, unit: false);
                var sim = new Simulation(s);
                // the first card, then the gap to the next
                for (int i = 0; i < 40000 && s.events.Count == 0; i++) sim.Tick();
                Assert.NotEmpty(s.events);
                return s.scheduler.nextEventAt - s.events[0].createdAt;
            }
            Assert.Equal(20000, New(Difficulty.demanding).economy.cash);
            double standard = Gap(null);
            double demanding = Gap(Difficulty.demanding);
            Assert.Equal(standard * DIFFICULTY.DEMANDING.eventGap, demanding, 6);
        }

        [Fact(DisplayName = "the difficulty is the company's: kept in the save and carried to a site opened later")]
        public void KeptAndCarried()
        {
            var s = New(Difficulty.demanding, unit: false);
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(s, null))).state;
            Assert.Equal(Difficulty.demanding, back.progress.difficulty);
            var net = new Network(new List<GameState> { back });
            net.progress.level = 4;
            net.Active.state.economy.cash = 400000;
            net.Active.state.reputation = 90;
            net.Spread(net.Active.state);
            Assert.True(net.OpenSite("riverside").ok);
            Assert.All(net.States, st => Assert.Equal(Difficulty.demanding, st.progress.difficulty));
        }

        [Fact(DisplayName = "the same seed starts the same career, and another seed another")]
        public void TheSameSeedTheSameCareer()
        {
            var a = new Simulation(New(Difficulty.relaxed, 4242));
            var b = new Simulation(New(Difficulty.relaxed, 4242));
            var c = new Simulation(New(Difficulty.relaxed, 4243));
            for (int i = 0; i < 4000; i++)
            {
                a.Tick();
                b.Tick();
                c.Tick();
            }
            Assert.Equal(4242, a.state.seed);
            Assert.Empty(Fixture.Diff(Fixture.ToJson(a.state), Fixture.ToJson(b.state)));
            Assert.NotEmpty(Fixture.Diff(Fixture.ToJson(a.state), Fixture.ToJson(c.state)));
        }

        [Fact(DisplayName = "the career's seed (Settings' Career seed) is the first site's, with a later site on screen too")]
        public void TheCareerSeedIsTheFirstSites()
        {
            var net = new Network(new List<GameState> { New(null, 4242, unit: false) });
            net.progress.level = 4;
            net.Active.state.economy.cash = 400000;
            net.Active.state.reputation = 90;
            net.Spread(net.Active.state);
            Assert.True(net.OpenSite("riverside").ok);
            Assert.True(net.SwitchTo("riverside"));
            Assert.Equal("riverside", net.Active.state.siteId);
            Assert.NotEqual(4242, net.Active.state.seed);
            Assert.Equal(4242, net.CareerSeed);
        }
    }
}
