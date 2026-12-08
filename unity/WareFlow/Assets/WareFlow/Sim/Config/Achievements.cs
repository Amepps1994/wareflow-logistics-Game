using System;
using System.Collections.Generic;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Config
{
    /// <summary>The achievements' groups; `company` (round 5) covers the long-term game: research, the league, accreditations, clients and people.</summary>
    public enum AchievementGroup { career, mastery, oddities, company }

    public sealed class DayRow
    {
        public int shipments;
        public int late;
        public double net;
        public double xp;
    }

    public sealed class AchievementFacts : GoalFacts
    {
        /// <summary>Goals already met (Goals ids).</summary>
        public HashSet<string> goals;
        public AchievementTally tally;
        /// <summary>The company's day records by day: shipments, late, net, XP.</summary>
        public Dictionary<int, DayRow> days;
        /// <summary>The same days in the order they were first seen.</summary>
        public List<int> dayOrder;
        /// <summary>Best single site-day: shipments, and shipments on a day with none late.</summary>
        public int bestSiteDay;
        public int bestPerfectSiteDay;
        public int peaksReported;
        /// <summary>Some one site has the site office and the yard tractor rented and a sorting area.</summary>
        public bool headOffice;
        /// <summary>Most conveyor docks at one site.</summary>
        public int conveyors;
        /// <summary>Some site has both safety upgrades and no accident in the last SAFETY.accidentDays days, a few days in.</summary>
        public bool safeSite;
        /// <summary>At some site every dock has a truck and every forklift is on the move right now (three or more of each).</summary>
        public bool fullHouse;
        /// <summary>The newest day on record.</summary>
        public int day;
        /// <summary>The company's record and its sites (the company group reads research, the league, accreditations, contracts and staff from them).</summary>
        public Progress progress;
        public IList<GameState> states;
    }

    public sealed class AchievementDef
    {
        public string id;
        public AchievementGroup group;
        public string title;
        /// <summary>How it is earned, in a sentence.</summary>
        public string detail;
        /// <summary>Shown as "A hidden achievement" until earned.</summary>
        public bool hidden;
        public Func<AchievementFacts, bool> done;
    }

    /// <summary>
    /// Achievements (the original `config/achievements.ts`): thirty things a career can be proud of, in three groups. Each
    /// is read from the live state and the day records, like the goals, plus a small tally the shipment system keeps
    /// (Progress.tally). The network checks them once a sim second and announces each once (Network.CheckAchievements); a
    /// career that has used the developer tools earns none. One earned is never taken back.
    /// </summary>
    public static class Achievements
    {
        public static readonly Dictionary<AchievementGroup, string> ACHIEVEMENT_GROUPS = new Dictionary<AchievementGroup, string>
        {
            [AchievementGroup.career] = "The career", [AchievementGroup.mastery] = "Mastery", [AchievementGroup.oddities] = "Oddities", [AchievementGroup.company] = "The company",
        };

        public static AchievementTally EmptyTally() => new AchievementTally { night = 0, rain = 0, fog = 0, snow = 0, heat = 0 };

        /// <summary>Count an on-time shipment under the weather it went in (clear and overcast count for nothing).</summary>
        public static void TallyWeather(AchievementTally tally, WeatherKind kind)
        {
            switch (kind)
            {
                case WeatherKind.rain: tally.rain++; break;
                case WeatherKind.fog: tally.fog++; break;
                case WeatherKind.snow: tally.snow++; break;
                case WeatherKind.heat: tally.heat++; break;
            }
        }

        const int DAY_MIN = 20;

        public static AchievementFacts AchievementFactsOf(IList<GameState> states, Progress progress)
        {
            var f = new AchievementFacts();
            Goals.GoalFactsOf(states, progress).CopyTo(f);
            var days = new Dictionary<int, DayRow>();
            var order = new List<int>();
            int bestSiteDay = 0, bestPerfectSiteDay = 0, day = 0;
            foreach (var s in states)
            {
                day = Math.Max(day, s.day);
                foreach (var d in s.economy.days)
                {
                    if (!days.TryGetValue(d.day, out var row))
                    {
                        row = new DayRow();
                        days[d.day] = row;
                        order.Add(d.day);
                    }
                    row.shipments += d.shipments;
                    row.late += d.late;
                    row.net += d.revenue - d.costs - d.penalties;
                    row.xp += d.xp ?? 0;
                    bestSiteDay = Math.Max(bestSiteDay, d.shipments);
                    if (d.late == 0) bestPerfectSiteDay = Math.Max(bestPerfectSiteDay, d.shipments);
                }
            }
            bool safeSite = false, fullHouse = false, headOffice = false;
            int conveyors = 0;
            foreach (var s in states)
            {
                var acc = s.safety?.accidentDays ?? new List<int>();
                if (SafetySystem.HasBarriers(s) && SafetySystem.HasSafetyTraining(s) && s.day >= SAFETY.accidentDays + 1 && !acc.Any(d => s.day - d < SAFETY.accidentDays)) safeSite = true;
                var docks = s.docks.Values;
                var fls = s.forklifts.Values;
                if (docks.Count >= 3 && fls.Count >= 3 && docks.All(d => !string.IsNullOrEmpty(d.truckId)) && fls.All(fl => Math.Abs(fl.speed) > 0.5)) fullHouse = true;
                if (s.upgrades.Get(UpgradeId.siteOffice) > 0 && s.upgrades.Get(UpgradeId.yardTractor) > 0 && (s.building?.sorting == true || s.upgrades.Get(UpgradeId.sortingArea) > 0)) headOffice = true;
                conveyors = Math.Max(conveyors, s.docks.CountWhere(d => d.conveyor == DockConveyor.fitted));
            }
            f.goals = new HashSet<string>(progress.goals ?? new List<string>());
            f.tally = progress.tally ?? EmptyTally();
            f.days = days;
            f.dayOrder = order;
            f.bestSiteDay = bestSiteDay;
            f.bestPerfectSiteDay = bestPerfectSiteDay;
            f.peaksReported = progress.peak?.reportedYear == null ? 0 : progress.peak.reportedYear.Value + 1;
            f.headOffice = headOffice;
            f.conveyors = conveyors;
            f.safeSite = safeSite;
            f.fullHouse = fullHouse;
            f.day = day;
            f.progress = progress;
            f.states = states;
            return f;
        }

        /// <summary>Seven company days in a row with at least ten shipments each and nine in ten on time.</summary>
        static bool GoldenWeek(AchievementFacts f)
        {
            int run = 0;
            int last = f.day;
            for (int d = Math.Max(1, last - 30); d < last; d++)
            {
                f.days.TryGetValue(d, out var r);
                run = r != null && r.shipments >= 10 && (r.shipments - r.late) / (double)r.shipments >= 0.9 ? run + 1 : 0;
                if (run >= 7) return true;
            }
            return false;
        }

        static bool SomeDay(AchievementFacts f, Func<DayRow, bool> test)
        {
            foreach (var d in f.dayOrder) if (test(f.days[d])) return true;
            return false;
        }

        static AchievementDef A(string id, AchievementGroup g, string title, string detail, Func<AchievementFacts, bool> done, bool hidden = false) =>
            new AchievementDef { id = id, group = g, title = title, detail = detail, done = done, hidden = hidden };

        public static readonly List<AchievementDef> ACHIEVEMENTS = new List<AchievementDef>
        {
            // the career
            A("first-client", AchievementGroup.career, "Open for business", "Sign your first client.", f => f.signed > 0),
            A("first-upgrade", AchievementGroup.career, "Capital expenditure", "Buy your first upgrade.", f => f.upgrades > 0),
            A("level-2", AchievementGroup.career, "Regional operator", "Reach network level 2.", f => f.level >= 2),
            A("level-3", AchievementGroup.career, "Logistics group", "Reach network level 3.", f => f.level >= 3),
            A("level-4", AchievementGroup.career, "National carrier", "Reach network level 4.", f => f.level >= 4),
            A("warehouse", AchievementGroup.career, "Bigger doors", "Grow a building into a warehouse.", f => f.expansions > 0 || f.goals.Contains("grow-warehouse")),
            A("dc", AchievementGroup.career, "Distribution centre", "Grow a building into a distribution centre.", f => f.grownToDc || f.goals.Contains("grow-dc")),
            A("second-site", AchievementGroup.career, "Two sites", "Open a second site.", f => f.sites >= 2),
            A("all-sites", AchievementGroup.career, "The whole network", "Open all four sites.", f => f.sites >= 4),
            A("ship-100", AchievementGroup.career, "A hundred loads", "Complete 100 shipments.", f => f.shipments >= 100),
            A("ship-1000", AchievementGroup.career, "A thousand loads", "Complete 1,000 shipments.", f => f.shipments >= 1000),
            A("ship-5000", AchievementGroup.career, "Five thousand loads", "Complete 5,000 shipments.", f => f.shipments >= 5000),
            A("reputation-90", AchievementGroup.career, "Trusted", "Reach 90 reputation.", f => f.reputation >= 90),
            // mastery
            A("perfect-day", AchievementGroup.mastery, "Perfect day", $"A site day of {DAY_MIN} or more shipments with none late.", f => f.bestPerfectSiteDay >= DAY_MIN),
            A("big-day", AchievementGroup.mastery, "Fifty a day", "A site completes 50 shipments in one day.", f => f.bestSiteDay >= 50),
            A("golden-week", AchievementGroup.mastery, "Golden week", "Seven days in a row with at least ten shipments a day and nine in ten on time.", GoldenWeek),
            A("thirty-k", AchievementGroup.mastery, "A $30,000 day", "A net result of $30,000 in one day across the company.", f => (f.bestDayNet ?? 0) >= 30000),
            A("xp-day", AchievementGroup.mastery, "A thousand XP", "Earn 1,000 XP in one day.", f => SomeDay(f, r => r.xp >= 1000)),
            A("peak", AchievementGroup.mastery, "Peak season", "See a peak season through to its report.", f => f.peaksReported > 0),
            A("ten-experts", AchievementGroup.mastery, "Old hands", "Ten Experts on the payroll at once.", f => f.experts >= 10),
            A("safe-site", AchievementGroup.mastery, "Safe hands", $"Pedestrian barriers and safety training at a site, and no accident for {SAFETY.accidentDays} days.", f => f.safeSite),
            A("two-belts", AchievementGroup.mastery, "Conveyor country", "Two docks with conveyors at one site.", f => f.conveyors >= 2),
            // oddities
            A("night-shift", AchievementGroup.oddities, "Night shift", "25 shipments on time between 22:00 and 06:00.", f => f.tally.night >= 25),
            A("rain", AchievementGroup.oddities, "Right as rain", "25 shipments on time in the rain.", f => f.tally.rain >= 25),
            A("fog", AchievementGroup.oddities, "Fog lights", "10 shipments on time in fog.", f => f.tally.fog >= 10),
            A("snow", AchievementGroup.oddities, "Snow day", "10 shipments on time in snow.", f => f.tally.snow >= 10),
            A("heat", AchievementGroup.oddities, "Heat of the moment", "10 shipments on time in a heatwave.", f => f.tally.heat >= 10),
            A("full-house", AchievementGroup.oddities, "Full house", "Every dock busy and every forklift on the move at once (three or more of each).", f => f.fullHouse, true),
            A("hundred-day", AchievementGroup.oddities, "The hundred club", "100 shipments across the company in one day.", f => SomeDay(f, r => r.shipments >= 100)),
            A("the-office", AchievementGroup.oddities, "Head office", "Rent the site office and the yard tractor at the same site, with a sorting area.", f => f.headOffice, true),
            // the company (round 5): research, the trade league, accreditations, clients and people (CompanyFacts)
            A("research-first", AchievementGroup.company, "Research and development", "Finish a research project.", f => CompanyFacts.Researched(f) >= 1),
            A("research-focus", AchievementGroup.company, "A company with a focus", "Finish a company focus in the research programme.", f => CompanyFacts.FocusDone(f)),
            A("research-ten", AchievementGroup.company, "Fully researched", "Finish ten research projects.", f => CompanyFacts.Researched(f) >= 10),
            A("league-win", AchievementGroup.company, "Top of the table", "Win a month of the trade league.", f => CompanyFacts.Trophies(f, true) >= 1),
            A("league-national", AchievementGroup.company, "The big league", "Play a month in the National Logistics League.", f => CompanyFacts.National(f)),
            A("trade-award", AchievementGroup.company, "Award winner", "Win one of the quarterly trade awards.", f => CompanyFacts.Trophies(f, false) >= 1),
            A("trophy-cabinet", AchievementGroup.company, "Trophy cabinet", "Win ten trophies: league months and trade awards together.", f => CompanyFacts.Trophies(f, true) + CompanyFacts.Trophies(f, false) >= 10),
            A("certified", AchievementGroup.company, "Certified", "Pass an accreditation audit.", f => CompanyFacts.Passed(f, false)),
            A("aa-plus", AchievementGroup.company, "AA+", "Earn grade AA in an unannounced audit.", f => CompanyFacts.Passed(f, true)),
            A("fully-accredited", AchievementGroup.company, "Fully accredited", "Hold all five accreditations at once, at any of your sites.", f => CompanyFacts.SchemesHeld(f) >= Accreditation.SCHEMES.Count),
            A("specialist", AchievementGroup.company, "Specialist", "Sign a client that only works with accredited sites.", f => CompanyFacts.Specialist(f)),
            A("key-account", AchievementGroup.company, "Key account", "Make a client one of your key accounts.", f => CompanyFacts.KeyAccount(f)),
            A("courses", AchievementGroup.company, "Learning culture", "Five people on the payroll who have been on a course.", f => CompanyFacts.Trained(f) >= 5),
            // round 7, the national stage (Config/Levels) and the perks (Config/Perks)
            A("level-6", AchievementGroup.career, "Premier operator", "Reach network level 6.", f => f.level >= 6),
            A("level-8", AchievementGroup.career, "Market leader", "Reach network level 8.", f => f.level >= 8),
            A("level-10", AchievementGroup.career, "Hall of fame", "Reach network level 10, the top of the career.", f => f.level >= 10),
            A("perks-5", AchievementGroup.career, "Shaped by experience", "Take five perks.", f => (f.progress?.perks?.Count ?? 0) >= 5),
            A("premier", AchievementGroup.company, "Top flight", "Play a month in the Premier Logistics League.", f => CompanyFacts.DivisionPlayed(f, League.DIVISIONS.Length - 1)),
            // round 8: the board's monthly targets (Config/Board), Lead the nation (Config/Goals NATION), the hall of fame's
            // stars (Config/Levels) and the perk board filled with them
            A("board-month", AchievementGroup.mastery, "A good month", "Meet all three of the board's targets in one month.", f => (f.progress?.board?.good ?? 0) >= 1),
            A("board-run", AchievementGroup.mastery, "The board's favourite", $"{Board.FAVOURITE_RUN} good months with the board in a row.", f => (f.progress?.board?.best ?? 0) >= Board.FAVOURITE_RUN),
            A("nation", AchievementGroup.career, "Leader of the nation", $"Complete every goal of {Goals.NATION_CHAPTER}.", f => Goals.NationDone(f.progress)),
            A("hall-star", AchievementGroup.career, "Living legend", "Earn a hall of fame star, past network level 10.", f => (f.progress?.hallStars ?? 0) >= 1),
            A("all-perks", AchievementGroup.career, "The complete company", $"Take all {Perks.ALL.Count} perks.", f => (f.progress?.perks?.Count ?? 0) >= Perks.ALL.Count),
        };

        public static readonly Dictionary<string, AchievementDef> ACHIEVEMENT_BY_ID = Index();

        static Dictionary<string, AchievementDef> Index()
        {
            var o = new Dictionary<string, AchievementDef>();
            foreach (var a in ACHIEVEMENTS) o[a.id] = a;
            return o;
        }
    }
}
