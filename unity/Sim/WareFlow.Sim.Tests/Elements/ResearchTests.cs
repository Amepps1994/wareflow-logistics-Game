using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Tests.Elements
{
    /// <summary>
    /// The research programme (round 3, new game elements): one project at a time for the company, paid when it starts,
    /// finished after its hours; tiers by network level, one company focus; each effect one figure on what the simulation
    /// already does, and nothing at all until a project is finished.
    /// </summary>
    public class ResearchTests
    {
        static Network Career(int level = 1, double cash = 200000)
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481, unit = true });
            st.economy.cash = cash;
            var n = new Network(new List<GameState> { st });
            n.progress.level = level;
            return n;
        }

        static void Finish(Network n, params string[] ids)
        {
            var r = n.progress.research ??= new ResearchState();
            foreach (var id in ids) r.done.Add(id);
        }

        static Modifiers Mods(GameState s) => SimContext.ComputeModifiers(s, Layout.Site.GetLayout(s));

        [Fact(DisplayName = "fifteen projects in four tiers, ids unique, three of them focuses with one follow-on each")]
        public void TheProgramme()
        {
            Assert.Equal(15, Research.PROJECTS.Count);
            Assert.Equal(Research.PROJECTS.Count, Research.PROJECTS.Select(p => p.id).Distinct().Count());
            Assert.All(Research.PROJECTS, p => Assert.InRange(p.tier, 1, 4));
            var focuses = Research.PROJECTS.Where(p => p.focus).ToList();
            Assert.Equal(3, focuses.Count);
            Assert.All(focuses, f => Assert.Equal(3, f.tier));
            Assert.All(focuses, f => Assert.Single(Research.PROJECTS, p => p.needs == f.id));
            Assert.All(Research.PROJECTS, p => Assert.True(p.cost > 0 && p.hours > 0 && p.effect.EndsWith(".")));
        }

        [Fact(DisplayName = "with nothing finished every effect is exactly 1 and the modifiers come back untouched")]
        public void NothingUntilFinished()
        {
            var s = Career().Active.state;
            var plain = Mods(s);
            var before = Json.Stringify(plain);
            Assert.Same(plain, ResearchSystem.Perked(s, plain));
            Assert.Equal(before, Json.Stringify(plain));
            s.progress.research = new ResearchState();
            Assert.Equal(before, Json.Stringify(ResearchSystem.Perked(s, plain)));
            Assert.Equal(1, ResearchSystem.DamagedWeight(s));
            Assert.Equal(1, ResearchSystem.BreakdownWeight(s));
            Assert.Equal(1, ResearchSystem.RushWeight(s));
            Assert.Equal(1, ResearchSystem.AccidentFactor(s));
            Assert.Equal(1, ResearchSystem.LateReputationFactor(s));
            Assert.Equal(1, ResearchSystem.OnTimeReputationFactor(s));
            Assert.Equal(1, ResearchSystem.OnTimeBonusFactor(s));
            Assert.Equal(1, ResearchSystem.PriorityPayFactor(s, Priority.rush));
        }

        [Fact(DisplayName = "a finished project changes its one figure: check-in, scans, docking, detention, handling, cards, reputation, pay")]
        public void EachEffect()
        {
            var n = Career(4);
            var s = n.Active.state;
            var plain = Mods(s);
            Finish(n, "gate-cameras", "scanners", "dock-lights", "booking-portal", "focus-lean", "wrap", "maintenance", "near-miss", "eta-alerts");
            var m = ResearchSystem.Perked(s, Mods(s));
            Assert.Equal(plain.checkIn * Research.GATE_CHECK_IN, m.checkIn, 9);
            Assert.Equal(plain.scanPace * Research.SCANNERS_PACE, m.scanPace, 9);
            Assert.Equal(plain.docking * Research.DOCK_LIGHTS_DOCKING, m.docking, 9);
            Assert.Equal(plain.detention * Research.PORTAL_DETENTION, m.detention, 9);
            Assert.Equal(plain.handling * Research.LEAN_HANDLING, m.handling, 9);
            Assert.Equal(plain.yardSpeed, m.yardSpeed, 9);
            Assert.Equal(Research.WRAP_DAMAGED, ResearchSystem.DamagedWeight(s));
            Assert.Equal(Research.MAINTENANCE_BREAKDOWN, ResearchSystem.BreakdownWeight(s));
            Assert.Equal(Research.NEAR_MISS_ACCIDENTS, ResearchSystem.AccidentFactor(s));
            Assert.Equal(Research.ETA_LATE_REPUTATION, ResearchSystem.LateReputationFactor(s));
            // the express focus prices express and rush orders, never standard ones
            Finish(n, "focus-express");
            Assert.Equal(Research.EXPRESS_PAY, ResearchSystem.PriorityPayFactor(s, Priority.express));
            Assert.Equal(1, ResearchSystem.PriorityPayFactor(s, Priority.standard));
            // the context every system is handed carries them
            var ctx = SimContext.Make(s, new List<SimEffect>(), TICK);
            Assert.Equal(plain.checkIn * Research.GATE_CHECK_IN, ctx.mods.checkIn, 9);
        }

        [Fact(DisplayName = "the all-weather yard keeps half of the weather's slow-down and leaves fine weather alone")]
        public void AllWeather()
        {
            var n = Career(4);
            var s = n.Active.state;
            double Kept(double f) => f < 1 ? 1 - (1 - f) * Research.ALL_WEATHER_KEEPS : f;
            // through a stretch of the calendar, rain and fine alike
            for (int h = 0; h < 24 * 6; h += 3)
            {
                s.time = h * 60 * SIM_SECONDS_PER_GAME_MINUTE;
                s.progress.research = null;
                var plain = Mods(s);
                Finish(n, "all-weather");
                var wx = WeatherSystem.WeatherEffects(s);
                var m = ResearchSystem.Perked(s, Mods(s));
                Assert.Equal(plain.yardSpeed / wx.yard * Kept(wx.yard), m.yardSpeed, 9);
                Assert.Equal(plain.docking / wx.docking * Kept(wx.docking), m.docking, 9);
                Assert.Equal(plain.walk / wx.walk * Kept(wx.walk), m.walk, 9);
            }
        }

        [Fact(DisplayName = "starting a project pays for it at once, as a purchase, and it is ready after its hours")]
        public void StartPaysAndWaits()
        {
            var n = Career();
            var s = n.Active.state;
            double cash = s.economy.cash;
            var cmd = new GameCommands(() => n.Active);
            var r = cmd.StartResearch("wrap");
            Assert.True(r.ok, r.message);
            var d = Research.ById("wrap");
            Assert.Equal(cash - d.cost, s.economy.cash);
            Assert.Equal("wrap", n.progress.research.current);
            Assert.Equal(s.time + Format.SimSecondsFromGameMinutes(d.hours * 60), n.progress.research.readyAt.Value, 6);
            var row = s.economy.ledger.Last();
            Assert.Equal(LedgerKind.purchase, row.kind);
            Assert.Equal(-d.cost, row.amount);
            Assert.Equal("Research: Stretch-wrap standards", row.label);
            // one at a time
            var again = cmd.StartResearch("maintenance");
            Assert.False(again.ok);
            Assert.Contains("one project at a time", again.message);
            // not ready a moment early, ready on time, told once, its effect on from then
            s.time = n.progress.research.readyAt.Value - 1;
            n.CheckResearch();
            Assert.Equal("wrap", n.progress.research.current);
            Assert.Equal(1, ResearchSystem.DamagedWeight(s));
            s.time += 1;
            n.CheckResearch();
            Assert.Null(n.progress.research.current);
            Assert.Equal(new List<string> { "wrap" }, n.progress.research.done);
            Assert.Equal("Research complete: Stretch-wrap standards", s.notifications[0].title);
            Assert.Equal(NotificationLink.company, s.notifications[0].link);
            Assert.Equal(Research.WRAP_DAMAGED, ResearchSystem.DamagedWeight(s));
            int notices = s.notifications.Count;
            n.CheckResearch();
            Assert.Equal(notices, s.notifications.Count);
            Assert.True(cmd.StartResearch("maintenance").ok);
        }

        [Fact(DisplayName = "what stops a project: its level, cash, the guided shift, another focus, a follow-on's focus")]
        public void Blockers()
        {
            var n = Career(1, 1000);
            var s = n.Active.state;
            Assert.Equal("Opens at network level 2.", ResearchSystem.Blocker(s, Research.ById("scanners")));
            Assert.Equal("Stretch-wrap standards costs $4,000; $3,000 more needed.", ResearchSystem.Blocker(s, Research.ById("wrap")));
            s.tutorial.active = true;
            Assert.Equal("Opens once the guided shift is over.", ResearchSystem.Blocker(s, Research.ById("wrap")));
            s.tutorial.active = false;
            n.progress.level = 4;
            s.economy.cash = 500000;
            Assert.Null(ResearchSystem.Blocker(s, Research.ById("focus-quality")));
            Assert.Contains("Follows on from Quality assurance", ResearchSystem.Blocker(s, Research.ById("guarantee")));
            var cmd = new GameCommands(() => n.Active);
            Assert.True(cmd.StartResearch("focus-quality").ok);
            // the focus in hand already shuts the other two
            Assert.Contains("only one focus", ResearchSystem.Blocker(s, Research.ById("focus-lean")));
            s.time = n.progress.research.readyAt.Value;
            n.CheckResearch();
            Assert.Equal("focus-quality", ResearchSystem.Focus(n.progress));
            Assert.Contains("only one focus", ResearchSystem.Blocker(s, Research.ById("focus-express")));
            Assert.Contains("another focus", ResearchSystem.Blocker(s, Research.ById("same-day")));
            Assert.Null(ResearchSystem.Blocker(s, Research.ById("guarantee")));
            Assert.Equal("Finished.", ResearchSystem.Blocker(s, Research.ById("focus-quality")));
        }

        [Fact(DisplayName = "the quality focus pays the bigger on-time bonus: 18% instead of 12%")]
        public void QualityBonus()
        {
            var n = Career(3);
            var s = n.Active.state;
            Assert.Equal(1, ResearchSystem.OnTimeBonusFactor(s));
            Finish(n, "focus-quality");
            Assert.Equal(0.18, ECONOMY.onTimeBonusShare * ResearchSystem.OnTimeBonusFactor(s), 9);
        }

        [Fact(DisplayName = "a career without research has no new keys at all; one with research saves and loads with it")]
        public void Saves()
        {
            var n = Career();
            var json = Json.Stringify(n.progress);
            Assert.DoesNotContain("\"research\"", json);
            Assert.DoesNotContain("\"league\"", json);
            Assert.DoesNotContain("\"challenge\"", json);
            Assert.True(new GameCommands(() => n.Active).StartResearch("gate-cameras").ok);
            var s = n.Active.state;
            var back = Save.SaveSystem.RestoreSave(Save.SaveSystem.Serialize(Save.SaveSystem.MakeSaveFile(s, new Newtonsoft.Json.Linq.JObject())));
            Assert.NotNull(back);
            var n2 = new Network(new List<GameState> { back.state });
            Assert.Equal("gate-cameras", n2.progress.research.current);
            Assert.Equal(n.progress.research.readyAt, n2.progress.research.readyAt);
        }

        [Fact(DisplayName = "the view: tiers by level, the one in hand with its share and time, Start only where it can be")]
        public void View()
        {
            var n = Career(2);
            var s = n.Active.state;
            var v = ElementsViews.Research(s);
            Assert.Equal(4, v.tiers.Count);
            Assert.True(v.tiers[1].open);
            Assert.False(v.tiers[2].open);
            Assert.Equal("Opens at network level 3.", v.tiers[2].note);
            Assert.All(v.tiers[0].cards, c => Assert.Equal(ResearchCardState.open, c.state));
            Assert.True(new GameCommands(() => n.Active).StartResearch("scanners").ok);
            s.time += Format.SimSecondsFromGameMinutes(4 * 60);
            v = ElementsViews.Research(s);
            Assert.Equal("Handheld scanners", v.current);
            Assert.Equal(0.5, v.share, 6);
            Assert.EndsWith("in 4 h.", v.ready);
            Assert.All(v.tiers[0].cards, c => Assert.Equal(ResearchCardState.locked, c.state));
        }
    }
}
