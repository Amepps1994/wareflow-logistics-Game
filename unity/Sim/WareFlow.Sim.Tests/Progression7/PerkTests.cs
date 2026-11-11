using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;

namespace WareFlow.Sim.Tests.Progression7
{
    /// <summary>
    /// Perks (round 7, levels and progression): a point with each network level from 2, a board of fifteen in three rows
    /// opened by levels 2, 5 and 8, one perk a point for good, and each perk's single figure on what the simulation already
    /// does. With none taken every figure is exactly what it was.
    /// </summary>
    public class PerkTests
    {
        static Network Career(int level = 1, bool unit = true)
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481, unit = unit });
            st.economy.cash = 200000;
            var n = new Network(new List<GameState> { st });
            n.progress.level = level;
            n.progress.xp = Levels.LevelXp(level);
            return n;
        }

        static GameCommands Cmd(Network n) => new GameCommands(() => n.Active);

        [Fact(DisplayName = "fifteen perks in three rows of five, a point a level from 2: nine by level 10")]
        public void TheBoard()
        {
            Assert.Equal(15, Perks.ALL.Count);
            Assert.Equal(15, Perks.ALL.Select(p => p.id).Distinct().Count());
            for (int r = 0; r < 3; r++) Assert.Equal(5, Perks.ALL.Count(p => p.row == r));
            Assert.All(Perks.ALL, p => Assert.True(p.effect.EndsWith(".") && p.blurb.EndsWith(".") && p.title.Length > 0, p.id));
            Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, Enumerable.Range(1, 10).Select(Perks.Points));
            Assert.Equal(new[] { 2, 5, 8 }, Perks.ROW_LEVELS);
        }

        [Fact(DisplayName = "what stops a perk: a challenge, the guided shift, its row's level, no point left, taken already")]
        public void Blockers()
        {
            var n = Career(1);
            var s = n.Active.state;
            var sales = Perks.ById("sales-team");
            Assert.Equal("Opens at network level 2.", PerkSystem.Blocker(s, sales));
            n.progress.level = 2;
            Assert.Null(PerkSystem.Blocker(s, sales));
            Assert.Equal("Opens at network level 5.", PerkSystem.Blocker(s, Perks.ById("hard-bargain")));
            s.tutorial.active = true;
            Assert.Equal("Opens once the guided shift is over.", PerkSystem.Blocker(s, sales));
            s.tutorial.active = false;
            Assert.True(Cmd(n).TakePerk("sales-team").ok);
            Assert.Equal("Taken.", PerkSystem.Blocker(s, sales));
            Assert.Equal("No perk point left: the next comes with network level 3.", PerkSystem.Blocker(s, Perks.ById("fleet-care")));
            Assert.False(Cmd(n).TakePerk("fleet-care").ok);
            Assert.False(Cmd(n).TakePerk("nonsense").ok);
            n.progress.level = 10;
            n.progress.perks = Perks.ALL.Take(9).Select(p => p.id).ToList();
            Assert.Equal("Every perk point is spent: the top level has no more to give.", PerkSystem.Blocker(s, Perks.ALL[12]));
            n.progress.challenge = new ChallengeRun { id = "turnaround" };
            Assert.Equal(0, PerkSystem.Points(n.progress));
            Assert.StartsWith("Perks belong to careers", PerkSystem.Blocker(s, Perks.ALL[12]));
        }

        [Fact(DisplayName = "taking one: kept in the progress record, told in the bell, the board shows it and the points left")]
        public void Taking()
        {
            var n = Career(5);
            var s = n.Active.state;
            Assert.Equal(4, PerkSystem.Free(n.progress));
            var r = Cmd(n).TakePerk("dock-drill");
            Assert.True(r.ok, r.message);
            Assert.Equal(new List<string> { "dock-drill" }, n.progress.perks);
            var note = s.notifications.First(); // the bell keeps the newest first
            Assert.Equal("Perk: Banksman on every door", note.title);
            Assert.Equal("Trucks reverse onto the docks 15% quicker. 3 perk points still to spend.", note.body);
            Assert.Equal(NotificationLink.goals, note.link);
            var b = CareerViews.Board(s);
            Assert.Equal((4, 1, 3), (b.points, b.taken, b.free));
            Assert.Equal("3 perk points to spend. Each buys one perk for good, for every site.", b.headline);
            Assert.Equal(PerkState.taken, b.rows[1].cards.Find(c => c.id == "dock-drill").state);
            Assert.Equal(PerkState.open, b.rows[0].cards[0].state);
            Assert.All(b.rows[2].cards, c => Assert.Equal(PerkState.locked, c.state));
            Assert.False(b.rows[2].open);
            // every site shares the record, and it saves and loads
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(s, new Newtonsoft.Json.Linq.JObject())));
            Assert.Equal(new List<string> { "dock-drill" }, back.state.progress.perks);
        }

        [Fact(DisplayName = "with no perk taken every figure is exactly what it was")]
        public void NoneTaken()
        {
            var n = Career(10);
            var s = n.Active.state;
            Assert.Equal(1.0, PerkSystem.DamagedWeight(s));
            Assert.Equal(1.0, PerkSystem.BreakdownWeight(s));
            Assert.Equal(1.0, PerkSystem.AccidentFactor(s));
            Assert.Equal(1.0, PerkSystem.LateReputationFactor(s));
            Assert.Equal(1.0, PerkSystem.OnTimeReputationFactor(s));
            Assert.Equal(1.0, PerkSystem.OnTimeBonusFactor(s));
            Assert.Equal(1.0, PerkSystem.PriorityPayFactor(s, Priority.rush));
            Assert.Equal(1.0, PerkSystem.OfferPace(s));
            Assert.Equal(1.0, PerkSystem.PayFactor(s));
            var L = Site.GetLayout(s);
            Assert.Equal(Json.Stringify(SimContext.ComputeModifiers(s, L)), Json.Stringify(PerkSystem.Apply(s, SimContext.ComputeModifiers(s, L))));
            Assert.DoesNotContain("\"perks\"", Json.Stringify(n.progress));
        }

        [Fact(DisplayName = "each perk's figure, beside the research programme's where both touch the same thing")]
        public void Effects()
        {
            var n = Career(10);
            var s = n.Active.state;
            var L = Site.GetLayout(s);
            var plain = SimContext.ComputeModifiers(s, L);
            n.progress.perks = Perks.ALL.Select(p => p.id).ToList();
            var m = PerkSystem.Apply(s, SimContext.ComputeModifiers(s, L));
            Assert.Equal(plain.checkIn * Perks.GATE_DRILL_CHECK_IN, m.checkIn, 12);
            Assert.Equal(plain.chargeRate * Perks.QUICK_CHARGE_RATE, m.chargeRate, 12);
            Assert.Equal(plain.handling * Perks.SLICK_HANDLING, m.handling, 12);
            Assert.Equal(plain.docking * Perks.DOCK_DRILL_DOCKING, m.docking, 12);
            Assert.Equal(plain.scanPace * Perks.PAPERLESS_PACE, m.scanPace, 12);
            Assert.Equal(plain.detention * Perks.CARRIER_DEAL_DETENTION, m.detention, 12);
            Assert.Equal(Perks.FLEET_CARE_BREAKDOWN, ResearchSystem.BreakdownWeight(s));
            Assert.Equal(Perks.CAREFUL_HANDS_DAMAGED, ResearchSystem.DamagedWeight(s));
            Assert.Equal(Perks.SAFETY_FIRST_ACCIDENTS, ResearchSystem.AccidentFactor(s));
            Assert.Equal(Perks.GOOD_NAME_LATE_REPUTATION, ResearchSystem.LateReputationFactor(s));
            Assert.Equal(Perks.WORD_OF_MOUTH_ON_TIME_REPUTATION, ResearchSystem.OnTimeReputationFactor(s));
            Assert.Equal(Perks.CLIENT_CARE_ON_TIME_BONUS, ResearchSystem.OnTimeBonusFactor(s));
            Assert.Equal(Perks.PREMIUM_SERVICE_PAY, ResearchSystem.PriorityPayFactor(s, Priority.express));
            Assert.Equal(1.0, ResearchSystem.PriorityPayFactor(s, Priority.standard));
            Assert.Equal(Perks.SALES_TEAM_OFFER_PACE, PerkSystem.OfferPace(s));
            Assert.Equal(Perks.HARD_BARGAIN_PAY, PerkSystem.PayFactor(s));
            // with the research that touches the same figures, the two multiply
            n.progress.research = new ResearchState { done = new List<string> { "maintenance", "near-miss", "focus-quality" } };
            Assert.Equal(Research.MAINTENANCE_BREAKDOWN * Perks.FLEET_CARE_BREAKDOWN, ResearchSystem.BreakdownWeight(s), 12);
            Assert.Equal(Research.NEAR_MISS_ACCIDENTS * Perks.SAFETY_FIRST_ACCIDENTS, ResearchSystem.AccidentFactor(s), 12);
            Assert.Equal(Research.QUALITY_ON_TIME_BONUS * Perks.CLIENT_CARE_ON_TIME_BONUS, ResearchSystem.OnTimeBonusFactor(s), 12);
            // and the context every system is handed carries the modifiers with both
            var ctx = SimContext.Make(s, new List<SimEffect>(), Balance.TICK);
            Assert.Equal(plain.checkIn * Perks.GATE_DRILL_CHECK_IN, ctx.mods.checkIn, 12);
        }

        [Fact(DisplayName = "the hard bargainer's offers pay 4% more than the same draw without it")]
        public void HardBargain()
        {
            ContractOffer Draw(bool perk)
            {
                var n = Career(5);
                if (perk) n.progress.perks = new List<string> { "hard-bargain" };
                return ContractSystem.MakeOffer(n.Active.state);
            }
            var a = Draw(false);
            var b = Draw(true);
            Assert.Equal(a.client, b.client);
            Assert.InRange(b.terms.rateIn / a.terms.rateIn, 1.03, 1.05);
            Assert.InRange(b.terms.rateOut / a.terms.rateOut, 1.03, 1.05);
        }

        [Fact(DisplayName = "the sales team brings offers sooner: the gap after an offer is 15% shorter")]
        public void SalesTeam()
        {
            var n = Career(2);
            var s = n.Active.state;
            double plain = ContractSystem.OfferPace(s);
            n.progress.perks = new List<string> { "sales-team" };
            Assert.Equal(plain * Perks.SALES_TEAM_OFFER_PACE, ContractSystem.OfferPace(s), 12);
        }

        [Fact(DisplayName = "a challenge career has no perks, whatever its level")]
        public void Challenge()
        {
            var s = ChallengeSystem.Create(Challenges.ById("the-big-one"), 7);
            Assert.Equal(4, s.progress.level);
            var b = CareerViews.Board(s);
            Assert.Equal(0, b.points);
            Assert.NotNull(b.closed);
            var n = new Network(new List<GameState> { s });
            Assert.False(new GameCommands(() => n.Active).TakePerk("sales-team").ok);
        }

        [Fact(DisplayName = "five perks earn their achievement")]
        public void Achievement()
        {
            var n = Career(6);
            n.progress.perks = Perks.ALL.Take(4).Select(p => p.id).ToList();
            Assert.False(Achievements.ACHIEVEMENT_BY_ID["perks-5"].done(Achievements.AchievementFactsOf(n.States, n.progress)));
            n.progress.perks.Add(Perks.ALL[5].id);
            Assert.True(Achievements.ACHIEVEMENT_BY_ID["perks-5"].done(Achievements.AchievementFactsOf(n.States, n.progress)));
        }
    }
}
