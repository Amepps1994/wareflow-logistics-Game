using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Achievements;
using static WareFlow.Sim.Tests.Ported.Group2Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/achievements.test.ts: the thirty achievements, how the network awards them, and what they read.</summary>
    public class AchievementsTests
    {
        static GameState UnitState()
        {
            var state = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481, unit = true });
            Quiet(state);
            return state;
        }

        static AchievementTally Tally(int night, int rain, int fog, int snow, int heat) => new AchievementTally { night = night, rain = rain, fog = fog, snow = snow, heat = heat };

        static void SameJson(object expected, object actual, string what)
        {
            var d = Fixture.Diff(Fixture.ToJson(expected), Fixture.ToJson(actual));
            Assert.True(d.Count == 0, what + ":\n  " + string.Join("\n  ", d));
        }

        [Fact(DisplayName = "thirty achievements with distinct ids in three groups, none earned by a new career apart from what it starts with")]
        public void ThirtyAchievementsWithDistinctIdsInThreeGroups()
        {
            // the original's thirty, the company group round 5 added after them (Features5/CompanyAchievementTests), and round 7's
            // four for the national stage and the perks (Progression7/LevelsTests), and round 8's five for the board, Lead the
            // nation, the hall of fame's stars and the full perk board (Progression8/BoardTests)
            Assert.Equal(39, ACHIEVEMENTS.Count(a => a.group != AchievementGroup.company));
            Assert.Equal(ACHIEVEMENTS.Count, ACHIEVEMENTS.Select(a => a.id).Distinct().Count());
            foreach (var group in new[] { AchievementGroup.career, AchievementGroup.mastery, AchievementGroup.oddities }) Assert.Contains(ACHIEVEMENTS, a => a.group == group);
            var net = new Network(new List<GameState> { UnitState() });
            var facts = AchievementFactsOf(net.States, net.progress);
            var done = ACHIEVEMENTS.Where(a => a.done(facts)).Select(a => a.id).ToList();
            Assert.True(done.Count == 0, $"a new career has earned {string.Join(", ", done)}");
        }

        [Fact(DisplayName = "the network announces each achievement once, with its day, and hands it to the desktop bridge")]
        public void TheNetworkAnnouncesEachAchievementOnceWithItsDay()
        {
            var net = new Network(new List<GameState> { UnitState() });
            var s = net.Active.state;
            net.CheckAchievements();
            Assert.True(net.progress.achievements?.Count == 0, "nothing yet, but the list exists");
            net.progress.level = 2;
            s.progress.shipmentsCompleted = 120;
            net.CheckAchievements();
            var ids = net.progress.achievements.Select(a => a.id).ToList();
            Assert.True(ids.Contains("level-2") && ids.Contains("ship-100"));
            Assert.Contains(s.notifications, n => n.title == "Achievement: Regional operator" && n.link == NotificationLink.goals);
            Assert.Contains(s.notifications, n => n.title == "Achievement: A hundred loads");
            Assert.Contains(net.Active.effects, e => e is ToastEffect t && t.title.StartsWith("Achievement:", StringComparison.Ordinal));
            net.CheckAchievements();
            Assert.True(net.progress.achievements.Count(a => a.id == "level-2") == 1, "once");
            Assert.Equal(1, s.notifications.Count(n => n.title == "Achievement: Regional operator"));
            var v = SiteViews.AchievementsOf(net.States, net.progress);
            Assert.Equal(2, v.done);
            // every achievement, the company group's (round 5) with the original's thirty
            Assert.Equal(ACHIEVEMENTS.Count, v.total);
            var row = v.groups.Find(g => g.group == AchievementGroup.career).rows.Find(r => r.id == "level-2");
            Assert.True(row.done);
            Assert.Equal(s.day, row.day);
            var hidden = v.groups.Find(g => g.group == AchievementGroup.oddities).rows.Find(r => r.id == "full-house");
            Assert.Equal("A hidden achievement", hidden.title);
        }

        [Fact(DisplayName = "a career from before achievements gets the ones it has earned quietly, and one that used the developer tools earns none")]
        public void ACareerFromBeforeAchievementsGetsTheOnesItHasEarnedQuietly()
        {
            var net = new Network(new List<GameState> { UnitState() });
            var s = net.Active.state;
            net.progress.level = 3;
            // a career from before achievements has no list
            net.progress.achievements = null;
            net.Active.DrainEffects();
            net.CheckAchievements();
            var ids = (net.progress.achievements ?? new List<AchievementRecord>()).Select(a => a.id).ToList();
            Assert.True(ids.Contains("level-2") && ids.Contains("level-3"));
            Assert.True(!s.notifications.Any(n => n.title.StartsWith("Achievement:", StringComparison.Ordinal)), "quietly");
            Assert.True(!net.Active.effects.Any(e => e.type == "toast"), "no toast");
            net.progress.devToolsUsed = true;
            net.progress.level = 4;
            net.CheckAchievements();
            Assert.True(!net.progress.achievements.Any(a => a.id == "level-4"), "a career with the developer tools used earns no more");
            Assert.True(SiteViews.AchievementsOf(net.States, net.progress).barred);
        }

        [Fact(DisplayName = "shipments on time by night and in the weather are tallied for the oddities, and the tally survives a save")]
        public void ShipmentsOnTimeByNightAndInTheWeatherAreTallied()
        {
            var h = Create();
            Quiet(h.s);
            double t = h.s.time;
            h.s.weather.spells = new List<WeatherSpell> { new WeatherSpell { kind = WeatherKind.rain, from = t - 10, to = t + 1e6, intensity = 1 } };
            h.s.weather.plannedToDay = 1000000;
            // 23:00 on the site clock, in the rain
            h.s.time = WeatherSystem.DayStartTime(1) + 23 * 360;
            var sh = h.s.shipments[ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { pallets = 2, priority = Priority.standard })];
            sh.loaded = sh.totalPallets;
            sh.deadline = h.s.time + 1000;
            ShipmentSystem.DeliverOutbound(h.Ctx(), sh);
            SameJson(Tally(1, 1, 0, 0, 0), h.s.progress.tally, "the tally");
            // late: nothing counts
            var late = h.s.shipments[ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { pallets = 2, priority = Priority.standard })];
            late.loaded = late.totalPallets;
            late.deadline = h.s.time - 1;
            ShipmentSystem.DeliverOutbound(h.Ctx(), late);
            Assert.Equal(1, h.s.progress.tally.night);
            h.s.progress.achievements = new List<AchievementRecord> { new AchievementRecord { id = "first-client", at = 1, day = 1 } };
            var res = SaveSystem.RestoreSave(SaveFile(h.s));
            Assert.NotNull(res);
            SameJson(Tally(1, 1, 0, 0, 0), res.state.progress.tally, "the tally loaded");
            SameJson(new List<AchievementRecord> { new AchievementRecord { id = "first-client", at = 1, day = 1 } }, res.state.progress.achievements, "the achievements loaded");
            var facts = AchievementFactsOf(new List<GameState> { h.s }, h.s.progress);
            facts.tally = Tally(0, 25, 0, 0, 0);
            Assert.True(ACHIEVEMENT_BY_ID["rain"].done(facts));
        }

        [Fact(DisplayName = "mastery reads the day records: a perfect site day, a golden week, a hundred-shipment company day")]
        public void MasteryReadsTheDayRecords()
        {
            var h = Create();
            Quiet(h.s);
            AchievementFacts Facts() => AchievementFactsOf(new List<GameState> { h.s }, h.s.progress);
            Assert.False(ACHIEVEMENT_BY_ID["perfect-day"].done(Facts()));
            h.s.economy.days.Add(new DayRecord { day = 1, revenue = 9000, costs = 3000, penalties = 0, shipments = 24, late = 0, xp = 1200 });
            Assert.True(ACHIEVEMENT_BY_ID["perfect-day"].done(Facts()));
            Assert.True(ACHIEVEMENT_BY_ID["xp-day"].done(Facts()));
            Assert.False(ACHIEVEMENT_BY_ID["hundred-day"].done(Facts()));
            Assert.False(ACHIEVEMENT_BY_ID["golden-week"].done(Facts()));
            for (int d = 2; d <= 8; d++) h.s.economy.days.Add(new DayRecord { day = d, revenue = 1000, costs = 500, penalties = 0, shipments = 12, late = 1 });
            h.s.day = 9;
            Assert.True(ACHIEVEMENT_BY_ID["golden-week"].done(Facts()));
            h.s.economy.days.Add(new DayRecord { day = 9, revenue = 1000, costs = 500, penalties = 0, shipments = 100, late = 20 });
            Assert.True(ACHIEVEMENT_BY_ID["hundred-day"].done(Facts()));
        }

        /// <summary>A site of the career with the given upgrades rented (createSiteState opens a site with its sorting area built in).</summary>
        static GameState SiteWith(string id, params (UpgradeId id, int n)[] upgrades)
        {
            var bas = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481, unit = true });
            var s = id == "southfield" ? bas : InitialState.CreateSiteState(id, new SiteOpening { seed = 20481, time = 0, tick = 0, day = 1, cash = 50000, reputation = 80, progress = bas.progress });
            if (id == "southfield") s.building = new BuildingState { size = s.building.size, expansions = s.building.expansions, sorting = false, hub = s.building.hub };
            Quiet(s);
            foreach (var (k, n) in upgrades) s.upgrades[k] = n;
            return s;
        }

        static AchievementDef HeadOffice => ACHIEVEMENT_BY_ID["the-office"];

        [Fact(DisplayName = "Head office: the site office, the yard tractor and a sorting area at one site earn it")]
        public void HeadOfficeTheSiteOfficeTheYardTractorAndASortingAreaAtOneSiteEarnIt()
        {
            var one = SiteWith("southfield", (UpgradeId.siteOffice, 1), (UpgradeId.yardTractor, 1), (UpgradeId.sortingArea, 1));
            Assert.True(HeadOffice.done(AchievementFactsOf(new List<GameState> { one }, one.progress)));
            // a site opened with its sorting area built in needs only the office and the tractor
            var opened = SiteWith("riverside", (UpgradeId.siteOffice, 1), (UpgradeId.yardTractor, 1));
            Assert.True(HeadOffice.done(AchievementFactsOf(new List<GameState> { opened }, opened.progress)));
            // two of the three are not enough
            var two = SiteWith("southfield", (UpgradeId.siteOffice, 1), (UpgradeId.yardTractor, 1));
            Assert.False(HeadOffice.done(AchievementFactsOf(new List<GameState> { two }, two.progress)));
        }

        [Fact(DisplayName = "Head office: the three spread over separate sites do not earn it, nor on loading such a career")]
        public void HeadOfficeTheThreeSpreadOverSeparateSitesDoNotEarnIt()
        {
            var a = SiteWith("southfield", (UpgradeId.siteOffice, 1));
            var b = SiteWith("riverside");
            var c = SiteWith("eastport", (UpgradeId.yardTractor, 1));
            // the office at Southfield, the sorting area at Riverside, the tractor at Eastport (with its own sorting area, but no office)
            Assert.False(HeadOffice.done(AchievementFactsOf(new List<GameState> { a, b, c }, a.progress)));
            // a career from before achievements is given what it has earned quietly when it first loads: not this one
            var net = new Network(new List<GameState> { a, b, c });
            net.progress.achievements = null;
            net.CheckAchievements();
            Assert.True(!(net.progress.achievements ?? new List<AchievementRecord>()).Any(x => x.id == "the-office"), "no cross-site award on load");
            // and once the three are at one site, it is earned
            c.upgrades[UpgradeId.siteOffice] = 1;
            net.CheckAchievements();
            Assert.Contains(net.progress.achievements, x => x.id == "the-office");
        }

        [Fact(DisplayName = "Head office: one awarded by the old cross-site rule stays awarded (records and Steam unlocks are never taken back)")]
        public void HeadOfficeOneAwardedByTheOldCrossSiteRuleStaysAwarded()
        {
            var a = SiteWith("southfield", (UpgradeId.siteOffice, 1));
            var b = SiteWith("riverside", (UpgradeId.yardTractor, 1));
            a.progress.achievements = new List<AchievementRecord> { new AchievementRecord { id = "the-office", at = 5, day = 1 } };
            var res = SaveSystem.RestoreSave(SaveFile(a));
            Assert.NotNull(res);
            var net = new Network(new List<GameState> { res.state, b });
            net.CheckAchievements();
            SameJson(new List<AchievementRecord> { new AchievementRecord { id = "the-office", at = 5, day = 1 } }, net.progress.achievements.Where(x => x.id == "the-office").ToList(), "the old award");
        }

        [Fact(DisplayName = "the achievement ids Steam uses are unchanged")]
        public void TheAchievementIdsSteamUsesAreUnchanged()
        {
            Assert.Equal(
                new[]
                {
                    "first-client", "first-upgrade", "level-2", "level-3", "level-4", "warehouse", "dc", "second-site", "all-sites", "ship-100",
                    "ship-1000", "ship-5000", "reputation-90", "perfect-day", "big-day", "golden-week", "thirty-k", "xp-day", "peak", "ten-experts",
                    "safe-site", "two-belts", "night-shift", "rain", "fog", "snow", "heat", "full-house", "hundred-day", "the-office",
                    // round 5's company group, appended after the original thirty
                    "research-first", "research-focus", "research-ten", "league-win", "league-national", "trade-award", "trophy-cabinet",
                    "certified", "aa-plus", "fully-accredited", "specialist", "key-account", "courses",
                    // round 7's, appended after those: the national stage's levels, the perks and the Premier division
                    "level-6", "level-8", "level-10", "perks-5", "premier",
                    // round 8's: the board's months, Lead the nation, the hall of fame's stars and the full perk board
                    "board-month", "board-run", "nation", "hall-star", "all-perks",
                },
                ACHIEVEMENTS.Select(a => a.id).ToArray());
        }
    }
}
