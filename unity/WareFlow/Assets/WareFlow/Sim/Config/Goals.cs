using System;
using System.Collections.Generic;
using WareFlow.Sim.UiModel;

namespace WareFlow.Sim.Config
{
    /// <summary>What the goals are measured against: the whole company, every open site.</summary>
    public class GoalFacts
    {
        public int shipments;
        public int level;
        public double xp;
        public int sites;
        /// <summary>Contracts the player signed (not the sites' opening clients), active or finished.</summary>
        public int signed;
        /// <summary>Shipments completed for those clients.</summary>
        public int signedShipments;
        /// <summary>Clients under contract right now, across the company.</summary>
        public int clients;
        /// <summary>Upgrade levels bought, all sites together.</summary>
        public int upgrades;
        public int experts;
        public double reputation;
        /// <summary>Some site stores by demand.</summary>
        public bool byDemand;
        /// <summary>Best day's net result for the company (null before the first midnight).</summary>
        public double? bestDayNet;
        /// <summary>The same, counting only days that closed at least SIGNED_DAY_HOURS after the player signed their first client.</summary>
        public double? bestSignedDayNet;
        /// <summary>Best on-time share of one site's day with at least ON_TIME_DAY_MIN shipments, among the days that count.</summary>
        public double? bestOnTimeDay;
        /// <summary>Company cash as the player sees it.</summary>
        public double cash;
        /// <summary>Price of the cheapest upgrade any site can still buy at this network level (null when there is none).</summary>
        public double? cheapestUpgrade;
        /// <summary>The first site not yet open and what it takes to open it (null once all four are).</summary>
        public NextSiteInfo nextSite;
        /// <summary>Times the player has grown a building, all sites together.</summary>
        public int expansions;
        /// <summary>Some site was grown into a distribution centre.</summary>
        public bool grownToDc;
        /// <summary>Why the first site that can still grow cannot now (level, reputation or cash), or null.</summary>
        public string growthBlocker;
        /// <summary>The longest run of daily targets met in a row (the current run or the best before it).</summary>
        public int dailyStreak;
        /// <summary>The longest run of company days in the record (the last 14) each at least PUNCTUAL_DAY_SHARE on time with PUNCTUAL_DAY_MIN shipments.</summary>
        public int punctualRun;
        /// <summary>Peak seasons reported with a grade of B or better (Progress.peak.history).</summary>
        public int goodPeaks;

        public void CopyTo(GoalFacts o)
        {
            o.shipments = shipments; o.level = level; o.xp = xp; o.sites = sites; o.signed = signed; o.signedShipments = signedShipments;
            o.clients = clients; o.upgrades = upgrades; o.experts = experts; o.reputation = reputation; o.byDemand = byDemand;
            o.bestDayNet = bestDayNet; o.bestSignedDayNet = bestSignedDayNet; o.bestOnTimeDay = bestOnTimeDay; o.cash = cash;
            o.cheapestUpgrade = cheapestUpgrade; o.nextSite = nextSite; o.expansions = expansions; o.grownToDc = grownToDc; o.growthBlocker = growthBlocker;
            o.dailyStreak = dailyStreak; o.punctualRun = punctualRun; o.goodPeaks = goodPeaks;
        }
    }

    public sealed class NextSiteInfo
    {
        public string name;
        public int unlockLevel;
        public double minReputation;
        public double openCost;
    }

    public enum GoalFormat { count, money, percent, flag }

    public struct GoalMeasure
    {
        public double value;
        public double target;
        /// <summary>Set when "done" is not simply value >= target.</summary>
        public bool? done;
    }

    public sealed class GoalStatusInfo
    {
        public double value;
        public double target;
        public bool done;
    }

    public sealed class GoalDef
    {
        public string id;
        /// <summary>0 Find your feet, 1 Grow the business, 2 Run the network.</summary>
        public int chapter;
        public string title;
        /// <summary>How to get there, in a sentence.</summary>
        public string detail;
        public double reward;
        public GoalFormat format;
        public Func<GoalFacts, GoalMeasure> measure;
        /// <summary>Why the goal cannot be reached right now (a level or cash the player does not have, or no client of their own yet).</summary>
        public Func<GoalFacts, string> blocker;
        /// <summary>What the reward still waits for while the progress already counts (a client of the player's own).</summary>
        public Func<GoalFacts, string> waitsFor;
    }

    /// <summary>
    /// Career goals (the original `config/goals.ts`): a checklist that walks a new player through the game's systems and
    /// gives a long career something to aim for after the last network level. Each pays a cash reward once, to the
    /// company, when its condition is first met (Network.CheckGoals). Goals are measured from the live state of every open
    /// site. A goal the opening clients would meet on their own counts only once the player has signed a client of their own.
    /// </summary>
    public static class Goals
    {
        /// <summary>The goals' chapters; the fourth (round 8, NATION) opens at network level 5 and its goals are kept apart from the first eighteen.</summary>
        public static readonly string[] GOAL_CHAPTERS = { "Find your feet", "Grow the business", "Run the network", NATION_CHAPTER };

        /// <summary>A day only counts for the on-time goal with at least this many shipments.</summary>
        public const int ON_TIME_DAY_MIN = 20;
        /// <summary>The two day goals count a day only if the player's first client was signed at least this many game hours before it closed.</summary>
        public const double SIGNED_DAY_HOURS = 8;
        /// <summary>The day's last signing time that still counts, for the goal texts ("16:00").</summary>
        static readonly string SIGNED_BY = $"{24 - SIGNED_DAY_HOURS}:00";

        static GoalMeasure Flag(bool on) => new GoalMeasure { value = on ? 1 : 0, target = 1 };

        /// <summary>A measure that is only done once the player has signed a client (the progress shows either way).</summary>
        static GoalMeasure SignedOnly(GoalFacts f, GoalMeasure m) => new GoalMeasure { value = m.value, target = m.target, done = f.signed > 0 && (m.done ?? m.value >= m.target) };

        static Func<GoalFacts, GoalMeasure> LevelGoal(int level) => f =>
        {
            double target = Levels.LEVELS[level - 1].xp;
            return new GoalMeasure { value = Math.Min(f.xp, target), target = target, done = f.level >= level };
        };

        /// <summary>Opening the next site needs its network level and reputation first, then its opening cost.</summary>
        static string NextSiteBlocker(GoalFacts f) =>
            f.nextSite != null
                ? Blockers.LevelBlocker(f.level, f.nextSite.unlockLevel) ?? Blockers.ReputationBlocker(f.reputation, f.nextSite.minReputation) ?? Blockers.CashBlocker(f.cash, f.nextSite.openCost, f.nextSite.name)
                : null;

        /// <summary>Goals about growing a building: a career from before warehouse sizes counts them as met.</summary>
        public static readonly string[] GROWTH_GOALS = { "grow-warehouse", "grow-dc" };

        /// <summary>Goals the opening clients would meet on their own count once the player has signed a client.</summary>
        static string SignedBlocker(GoalFacts f) => f.signed > 0 ? null : "Counts once you sign a client (Contracts tab).";

        /// <summary>The same for a goal whose progress counts from the start (XP, reputation): only its reward waits.</summary>
        static string SignedPayout(GoalFacts f) => f.signed > 0 ? null : "Pays out once you sign a client (Contracts tab).";

        public static readonly List<GoalDef> GOALS = new List<GoalDef>
        {
            new GoalDef { id = "sign", chapter = 0, title = "Sign a new client", detail = "Offers arrive in the Contracts tab every few hours. Take one that keeps the rush-hour workload under 85%.", reward = 1000, format = GoalFormat.flag, measure = f => Flag(f.signed > 0) },
            new GoalDef { id = "ship-10", chapter = 0, title = "Complete 10 shipments for new clients", detail = "Every delivery and every order for a client you signed counts: dock its trucks and let the forklifts work.", reward = 500, format = GoalFormat.count, measure = f => new GoalMeasure { value = Math.Min(f.signedShipments, 10), target = 10 }, blocker = SignedBlocker },
            new GoalDef { id = "upgrade", chapter = 0, title = "Buy an upgrade", detail = "The Upgrades tab: another forklift or dock is the usual first buy.", reward = 1000, format = GoalFormat.flag, measure = f => Flag(f.upgrades > 0), blocker = f => f.cheapestUpgrade == null ? null : Blockers.CashBlocker(f.cash, f.cheapestUpgrade.Value, "The cheapest upgrade") },
            new GoalDef { id = "profit-day", chapter = 0, title = "Close a day in profit", detail = $"Revenue beats wages, running costs and penalties by midnight, on the day you sign your first client (by {SIGNED_BY}) or any day after.", reward = 1000, format = GoalFormat.flag, measure = f => Flag((f.bestSignedDayNet ?? 0) > 0), blocker = SignedBlocker },
            new GoalDef { id = "by-demand", chapter = 0, title = "Store by demand", detail = "Stock tab → Storage: fast movers go nearest the docks, so every pick is a shorter trip.", reward = 500, format = GoalFormat.flag, measure = f => Flag(f.byDemand) },
            new GoalDef { id = "level-2", chapter = 0, title = "Reach network level 2", detail = "On-time shipments earn the most XP; level 2 brings bigger clients and Riverside Hub.", reward = 1000, format = GoalFormat.count, measure = f => SignedOnly(f, LevelGoal(2)(f)), waitsFor = SignedPayout },
            new GoalDef { id = "grow-warehouse", chapter = 1, title = "Grow into a warehouse", detail = "Upgrades tab → Warehouse size: at level 2 with 65 reputation, the unit gets a third dock, more racks and lorry-height doors.", reward = 2500, format = GoalFormat.flag, measure = f => Flag(f.expansions > 0), blocker = f => f.expansions > 0 ? null : f.growthBlocker },
            new GoalDef { id = "clients-5", chapter = 1, title = "Have 5 clients at once", detail = "Grow the client list, but only as far as forklifts and docks keep up.", reward = 2500, format = GoalFormat.count, measure = f => new GoalMeasure { value = Math.Min(f.clients, 5), target = 5 } },
            new GoalDef { id = "rep-90", chapter = 1, title = "Reach 90 reputation", detail = "On-time work and happy clients raise it; late orders and queues on the road cost it.", reward = 2500, format = GoalFormat.count, measure = f => SignedOnly(f, new GoalMeasure { value = Math.Min(Math.Floor(f.reputation), 90), target = 90 }), waitsFor = SignedPayout },
            new GoalDef { id = "expert", chapter = 1, title = "Have an Expert on the team", detail = "Staff become Experts after 48 hours at their post, or sooner with training in the Staff tab.", reward = 2500, format = GoalFormat.flag, measure = f => Flag(f.experts > 0) },
            new GoalDef { id = "second-site", chapter = 1, title = "Open a second site", detail = "The site menu in the top bar: Riverside Hub opens at level 2 for $30,000.", reward = 4000, format = GoalFormat.count, measure = f => new GoalMeasure { value = Math.Min(f.sites, 2), target = 2 }, blocker = NextSiteBlocker },
            new GoalDef { id = "grow-dc", chapter = 1, title = "Grow into a distribution centre", detail = "At level 3 with 75 reputation, a warehouse grows into a distribution centre: artics, another dock and bigger contracts.", reward = 5000, format = GoalFormat.flag, measure = f => Flag(f.grownToDc), blocker = f => f.grownToDc ? null : f.growthBlocker },
            new GoalDef { id = "on-time-day", chapter = 1, title = "A day 95% on time", detail = $"Close a day at one site with at least {ON_TIME_DAY_MIN} shipments and 95% of them on time, on the day you sign your first client (by {SIGNED_BY}) or any day after.", reward = 3000, format = GoalFormat.percent, measure = f => new GoalMeasure { value = Math.Min(f.bestOnTimeDay ?? 0, 0.95), target = 0.95, done = (f.bestOnTimeDay ?? 0) >= 0.95 }, blocker = SignedBlocker },
            new GoalDef { id = "level-4", chapter = 2, title = "Reach network level 4", detail = "The top level: major contracts, hazardous goods and the Regional Distribution Center.", reward = 8000, format = GoalFormat.count, measure = LevelGoal(4) },
            new GoalDef { id = "all-sites", chapter = 2, title = "Run all four sites", detail = "Southfield, Riverside, Eastport and Regional, all open at once.", reward = 12000, format = GoalFormat.count, measure = f => new GoalMeasure { value = Math.Min(f.sites, 4), target = 4 }, blocker = NextSiteBlocker },
            new GoalDef { id = "big-day", chapter = 2, title = "A $30,000 day", detail = "Close a day $30,000 in profit across the company.", reward = 10000, format = GoalFormat.money, measure = f => new GoalMeasure { value = Math.Max(0, Math.Min(f.bestDayNet ?? 0, 30000)), target = 30000 } },
            new GoalDef { id = "experts-10", chapter = 2, title = "Have 10 Experts", detail = "Train your best people and keep them: when a shift is cut, the least skilled go first.", reward = 8000, format = GoalFormat.count, measure = f => new GoalMeasure { value = Math.Min(f.experts, 10), target = 10 } },
            new GoalDef { id = "ship-2000", chapter = 2, title = "Complete 2,000 shipments", detail = "Every site counts towards it.", reward = 10000, format = GoalFormat.count, measure = f => new GoalMeasure { value = Math.Min(f.shipments, 2000), target = 2000 } },
        };

        public static readonly Dictionary<string, GoalDef> GOAL_BY_ID = Index();

        static Dictionary<string, GoalDef> Index()
        {
            var o = new Dictionary<string, GoalDef>();
            foreach (var g in GOALS) o[g.id] = g;
            return o;
        }

        public static GoalFacts GoalFactsOf(IList<GameState> states, Progress progress)
        {
            var f = new GoalFacts();
            int signed = 0, signedShipments = 0, clients = 0, upgrades = 0, experts = 0, expansions = 0;
            // sim time the player signed their first client (Infinity before one)
            double firstSigned = double.PositiveInfinity;
            bool byDemand = false, grownToDc = false, growable = false;
            double? cheapestUpgrade = null;
            string growthBlocker = null;
            // the company's days: each site's net result for the same day added together
            var dayKeys = new List<int>();
            var days = new Dictionary<int, double>();
            foreach (var s in states)
            {
                foreach (var c in s.contracts.active.ValuesInPlace) if (c.status == ContractStatus.active) clients++;
                var all = new List<Contract>(s.contracts.active.Values);
                all.AddRange(s.contracts.past);
                foreach (var c in all)
                {
                    if (c.starter) continue;
                    signed++;
                    signedShipments += c.shipments;
                    firstSigned = Math.Min(firstSigned, c.signedAt);
                }
                foreach (var kv in s.upgrades) upgrades += kv.Value;
                foreach (var u in Upgrades.UPGRADES)
                {
                    int level = s.upgrades.Get(u.id);
                    if (u.requiresLevel > progress.level || level >= Sites.UpgradeLimit(u, s)) continue;
                    double cost = Upgrades.UpgradeCost(u, level);
                    if (cheapestUpgrade == null || cost < cheapestUpgrade.Value) cheapestUpgrade = cost;
                }
                foreach (var p in s.staff.ValuesInPlace) if (!p.dismissed && Staff.SkillLevel(p.xp) == 3) experts++;
                if (s.slotting.strategy == SlottingStrategy.demand) byDemand = true;
                if (s.building != null)
                {
                    expansions += s.building.expansions;
                    if (s.building.size == 3 && s.building.expansions > 0) grownToDc = true;
                    var next = Warehouse.NextSize(s);
                    if (next != null && !growable)
                    {
                        growable = true;
                        growthBlocker = Warehouse.GrowBlocker(s, progress.level, s.reputation) ?? Blockers.CashBlocker(s.economy.cash, next.cost, $"Growing {Sites.SiteDef(s.siteId).@short} into a {Warehouse.SizeDef(next.size).name.ToLowerInvariant()}");
                    }
                }
                foreach (var d in s.economy.days)
                {
                    if (!days.ContainsKey(d.day))
                    {
                        days[d.day] = 0;
                        dayKeys.Add(d.day);
                    }
                    days[d.day] += d.revenue - d.costs - d.penalties;
                }
            }
            double? Best(double? a, double b) => a == null ? b : Math.Max(a.Value, b);
            // the first day that closes more than SIGNED_DAY_HOURS after the first signing (Infinity before one)
            double signedDay = double.IsPositiveInfinity(firstSigned) ? double.PositiveInfinity : Format.DayOf(firstSigned + Format.SimSecondsFromGameMinutes(SIGNED_DAY_HOURS * 60));
            double? bestDayNet = null, bestSignedDayNet = null;
            foreach (var day in dayKeys)
            {
                double net = days[day];
                bestDayNet = Best(bestDayNet, net);
                if (day >= signedDay) bestSignedDayNet = Best(bestSignedDayNet, net);
            }
            // the on-time day is each site's own
            double? bestOnTimeDay = null;
            foreach (var s in states)
                foreach (var d in s.economy.days)
                {
                    if (d.day < signedDay || d.shipments < ON_TIME_DAY_MIN) continue;
                    bestOnTimeDay = Best(bestOnTimeDay, Math.Max(0, d.shipments - d.late) / (double)d.shipments);
                }
            SiteDef nextSite = null;
            foreach (var def in Sites.SITES)
            {
                bool open = false;
                foreach (var s in states) if (s.siteId == def.id) open = true;
                if (!open)
                {
                    nextSite = def;
                    break;
                }
            }
            f.shipments = progress.shipmentsCompleted;
            f.level = progress.level;
            f.xp = progress.xp;
            f.sites = states.Count;
            f.signed = signed;
            f.signedShipments = signedShipments;
            f.clients = clients;
            f.upgrades = upgrades;
            f.experts = experts;
            f.reputation = states.Count > 0 ? states[0].reputation : 0;
            f.byDemand = byDemand;
            f.bestDayNet = bestDayNet;
            f.bestSignedDayNet = bestSignedDayNet;
            f.bestOnTimeDay = bestOnTimeDay;
            f.cash = states.Count > 0 ? states[0].economy.cash : 0;
            f.cheapestUpgrade = cheapestUpgrade;
            f.nextSite = nextSite != null ? new NextSiteInfo { name = nextSite.name, unlockLevel = nextSite.unlockLevel, minReputation = nextSite.minReputation, openCost = nextSite.openCost } : null;
            f.expansions = expansions;
            f.grownToDc = grownToDc;
            f.growthBlocker = growthBlocker;
            f.dailyStreak = progress.daily != null ? Math.Max(progress.daily.best, progress.daily.streak) : 0;
            f.punctualRun = PunctualRun(states);
            f.goodPeaks = progress.peak?.history?.Count(r => Peak.GradeRank(r.grade) <= 1) ?? 0;
            return f;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Career milestones: what the goals card offers once the 18 goals are done (the 2.3 plan, phase 2 item 2). Each is
        // a ladder of rungs that keeps rising, paid once per rung like a goal; a rung met is kept in Progress.goals as
        // "milestone:<ladder>:<rung>". They never show, and nothing is checked for them, before every goal is done, so a
        // career short of that plays and saves exactly as before.
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>The goals card's heading for the milestones.</summary>
        public const string MILESTONES_CHAPTER = "Career milestones";

        /// <summary>A punctual day for the milestones: at least this share of the company's shipments on time, with at least this many.</summary>
        public const double PUNCTUAL_DAY_SHARE = 0.95;
        public const int PUNCTUAL_DAY_MIN = 30;

        /// <summary>
        /// The longest run of company days in a row in the sites' records (each site keeps its last 14) with at least
        /// PUNCTUAL_DAY_MIN shipments and PUNCTUAL_DAY_SHARE of them on time.
        /// </summary>
        public static int PunctualRun(IList<GameState> states)
        {
            var shipments = new SortedDictionary<int, int>();
            var late = new Dictionary<int, int>();
            foreach (var s in states)
                foreach (var d in s.economy.days)
                {
                    shipments[d.day] = (shipments.TryGetValue(d.day, out var n) ? n : 0) + d.shipments;
                    late[d.day] = (late.TryGetValue(d.day, out var l) ? l : 0) + d.late;
                }
            int best = 0, run = 0, last = int.MinValue;
            foreach (var kv in shipments)
            {
                bool punctual = kv.Value >= PUNCTUAL_DAY_MIN && (kv.Value - late[kv.Key]) / (double)kv.Value >= PUNCTUAL_DAY_SHARE;
                run = punctual ? (kv.Key == last + 1 ? run + 1 : 1) : 0;
                last = kv.Key;
                best = Math.Max(best, run);
            }
            return best;
        }

        public sealed class LadderDef
        {
            public string id;
            public GoalFormat format;
            /// <summary>Rung n's target (1-based), or null when the ladder has no more rungs.</summary>
            public Func<int, double?> target;
            /// <summary>What rung n pays, given its target.</summary>
            public Func<int, double, double> reward;
            /// <summary>Rung n's title, given its target.</summary>
            public Func<double, string> title;
            /// <summary>How to get there, in a sentence.</summary>
            public string detail;
            public Func<GoalFacts, double> value;
        }

        static double? FromTable(double[] table, int n, Func<int, double?> after = null) => n >= 1 && n <= table.Length ? table[n - 1] : after?.Invoke(n - table.Length);

        static double RoundTo(double x, double step) => JsMath.Round(x / step) * step;

        public static readonly List<LadderDef> LADDERS = new List<LadderDef>
        {
            new LadderDef
            {
                id = "best-day", format = GoalFormat.money,
                target = n => FromTable(new double[] { 45000, 60000, 80000, 100000 }, n, k => 100000 + 25000 * k),
                reward = (n, t) => RoundTo(t * 0.25, 500),
                title = t => $"A {Format.FmtMoney(t)} day",
                detail = "Close a day this far in profit across the company.",
                value = f => Math.Max(0, f.bestDayNet ?? 0),
            },
            new LadderDef
            {
                id = "clients", format = GoalFormat.count,
                target = n => 5 + 3 * n,
                reward = (n, t) => 3000 + 1500 * n,
                title = t => $"{Js.S(t)} clients at once",
                detail = "Clients under contract at the same time, all sites together.",
                value = f => f.clients,
            },
            new LadderDef
            {
                id = "experts", format = GoalFormat.count,
                target = n => 10 + 5 * n,
                reward = (n, t) => 4000 + 2000 * n,
                title = t => $"{Js.S(t)} Experts on the team",
                detail = "Train and keep your best people across the sites.",
                value = f => f.experts,
            },
            new LadderDef
            {
                id = "streak", format = GoalFormat.count,
                target = n => FromTable(new double[] { 5, 7, 10, 14 }, n, k => 14 + 7 * k),
                reward = (n, t) => 2500 * n,
                title = t => $"{Js.S(t)} daily targets in a row",
                detail = "Meet the day's target, day after day.",
                value = f => f.dailyStreak,
            },
            new LadderDef
            {
                id = "punctual-run", format = GoalFormat.count,
                // the sites keep 14 days of records: the ladder ends there
                target = n => FromTable(new double[] { 2, 3, 5, 7, 10, 14 }, n),
                reward = (n, t) => 6000 * n,
                title = t => $"{Js.S(t)} punctual days in a row",
                detail = $"Company days with at least {PUNCTUAL_DAY_MIN} shipments and {Js.S(JsMath.Round(PUNCTUAL_DAY_SHARE * 100))}% of them on time, one after another.",
                value = f => f.punctualRun,
            },
            new LadderDef
            {
                id = "peak", format = GoalFormat.count,
                target = n => n,
                reward = (n, t) => 5000 * n,
                title = t => t == 1 ? "A peak season graded B or better" : $"{Js.S(t)} peak seasons graded B or better",
                detail = "Keep nine in ten of the peak's shipments on time; each year's peak is heavier than the last.",
                value = f => f.goodPeaks,
            },
        };

        /// <summary>The id a ladder's rung is kept under in Progress.goals.</summary>
        public static string RungId(LadderDef l, int n) => $"milestone:{l.id}:{n}";

        /// <summary>Every one of the 18 goals is done (or carried): the milestones are open.</summary>
        public static bool AllGoalsDone(Progress progress)
        {
            var done = progress.goals;
            if (done == null) return false;
            foreach (var g in GOALS) if (!done.Contains(g.id)) return false;
            return true;
        }

        /// <summary>The ladder's next rung to reach (1-based): one past the rungs already met.</summary>
        public static int NextRung(Progress progress, LadderDef l)
        {
            int n = 1;
            while (progress.goals != null && progress.goals.Contains(RungId(l, n))) n++;
            return n;
        }

        /// <summary>Rungs met on every ladder, and what they paid.</summary>
        public static int MilestonesMet(Progress progress, out double earned)
        {
            int count = 0;
            earned = 0;
            foreach (var l in LADDERS)
                for (int n = 1; progress.goals != null && progress.goals.Contains(RungId(l, n)); n++)
                {
                    count++;
                    double? t = l.target(n);
                    if (t != null) earned += l.reward(n, t.Value);
                }
            return count;
        }

        public static GoalStatusInfo GoalStatus(GoalDef g, GoalFacts f)
        {
            var m = g.measure(f);
            return new GoalStatusInfo { value = m.value, target = m.target, done = m.done ?? m.value >= m.target };
        }

        /// <summary>Goals already met (for a career from before goals existed: they count as done, without paying out).</summary>
        public static List<string> GoalsMet(IList<GameState> states, Progress progress)
        {
            var f = GoalFactsOf(states, progress);
            var o = new List<string>();
            foreach (var g in GOALS) if (GoalStatus(g, f).done) o.Add(g.id);
            return o;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Round 8, levels and progression: Lead the nation, the goals chapter for the national stage (network levels 5 to
        // 10). The first eighteen goals end at level 4, so a career past it had only the milestone ladders to aim for; these
        // eight walk it through what the national stage opens (national and flagship contracts, the know-how perks, the
        // Premier league, a second company focus) and up to the hall of fame. They are kept apart from GOALS: the chapter
        // opens at NATION_LEVEL (Progress.nation, Network.OpenNation), the milestones still open once the first eighteen
        // are done, and a career short of level 5 shows and saves exactly as before.
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>The network level that opens the chapter, and its name.</summary>
        public const int NATION_LEVEL = Contracts.NATIONAL_LEVEL;
        public const string NATION_CHAPTER = "Lead the nation";

        /// <summary>The contract size classes the chapter asks for: national (5) and flagship (6) (Config/Contracts TIERS).</summary>
        public const int NATIONAL_TIER = 5;
        public const int FLAGSHIP_TIER = 6;

        /// <summary>What the chapter's goals are measured against, beside the goals' own facts.</summary>
        public sealed class NationFacts : GoalFacts
        {
            /// <summary>A national (and a flagship) contract signed, running or finished (Contract.tier).</summary>
            public bool national;
            public bool flagship;
            /// <summary>A perk of the board's second row taken.</summary>
            public bool knowHow;
            /// <summary>A month played in the Premier league.</summary>
            public bool premier;
            /// <summary>Company focuses finished in the research programme.</summary>
            public int focuses;
            /// <summary>Accreditations held now, at any site.</summary>
            public int schemes;
            /// <summary>Weeks with all three of the board's targets met.</summary>
            public int goodWeeks;
        }

        static NationFacts Nf(GoalFacts f) => f as NationFacts ?? new NationFacts();

        public static readonly List<GoalDef> NATION = new List<GoalDef>
        {
            new GoalDef { id = "nation-contract", chapter = 3, title = "Sign a national contract", detail = "National clients make offers at a distribution centre: fuller artics, more than half as much again as the standard pay, and tighter windows.", reward = 15000, format = GoalFormat.flag, measure = f => Flag(Nf(f).national) },
            new GoalDef { id = "nation-perk", chapter = 3, title = "Take a know-how perk", detail = "Level 5 opens the perk board's second row: the Perks section above.", reward = 10000, format = GoalFormat.flag, measure = f => Flag(Nf(f).knowHow) },
            new GoalDef { id = "nation-board", chapter = 3, title = "Delight the board", detail = "Meet all three of the board's targets in one month: the board sets them as each month begins, from the career's second.", reward = 12000, format = GoalFormat.flag, measure = f => Flag(Nf(f).goodWeeks > 0) },
            new GoalDef { id = "nation-certs", chapter = 3, title = "Hold three accreditations at once", detail = "Book audits on the Company tab: ISO 9001, BRCGS, TAPA, GDP and ADR, at any of your sites.", reward = 15000, format = GoalFormat.count, measure = f => new GoalMeasure { value = Math.Min(Nf(f).schemes, 3), target = 3 } },
            new GoalDef { id = "nation-premier", chapter = 3, title = "Play a month in the Premier league", detail = "Level 6 puts the company in the Premier Logistics League from the next month: the country's best firms and the biggest prizes.", reward = 20000, format = GoalFormat.flag, measure = f => Flag(Nf(f).premier), blocker = f => Blockers.LevelBlocker(f.level, League.DIVISIONS[League.DIVISIONS.Length - 1].fromLevel) },
            new GoalDef { id = "nation-focus", chapter = 3, title = "Finish a second company focus", detail = "Level 7 lets the research programme take a second focus, with its follow-on (Company tab).", reward = 20000, format = GoalFormat.count, measure = f => new GoalMeasure { value = Math.Min(Nf(f).focuses, 2), target = 2 }, blocker = f => Nf(f).focuses >= 2 ? null : Blockers.LevelBlocker(f.level, Research.SECOND_FOCUS_LEVEL) },
            new GoalDef { id = "nation-flagship", chapter = 3, title = "Sign a flagship contract", detail = $"Level {Contracts.FLAGSHIP_LEVEL} brings the largest contracts the trade has: full artics by the dozen, and nine loads in ten on time expected.", reward = 25000, format = GoalFormat.flag, measure = f => Flag(Nf(f).flagship), blocker = f => Blockers.LevelBlocker(f.level, Contracts.FLAGSHIP_LEVEL) },
            new GoalDef { id = "nation-hall", chapter = 3, title = "Reach the hall of fame", detail = "Network level 10, the top of the career. Its stars keep coming after it.", reward = 50000, format = GoalFormat.count, measure = LevelGoal(10) },
        };

        /// <summary>Every goal of every chapter: the first eighteen and the national stage's.</summary>
        public static int TOTAL => GOALS.Count + NATION.Count;

        /// <summary>The chapter's goal with this id, or null.</summary>
        public static GoalDef NationById(string id) => NATION.FindFirst(g => g.id == id);

        /// <summary>A month has been played, or is being played, in this league division or a higher one.</summary>
        public static bool DivisionPlayed(Progress p, int division)
        {
            var lg = p?.league;
            if (lg == null) return false;
            if ((lg.division ?? -1) >= division) return true;
            foreach (var m in lg.months)
                if (m.division >= division) return true;
            return false;
        }

        /// <summary>The goals' facts and the chapter's own.</summary>
        public static NationFacts NationFactsOf(IList<GameState> states, Progress progress)
        {
            var f = new NationFacts();
            GoalFactsOf(states, progress).CopyTo(f);
            foreach (var s in states)
            {
                var all = new List<Contract>(s.contracts.active.Values);
                all.AddRange(s.contracts.past);
                foreach (var c in all)
                {
                    if (c.starter) continue;
                    if ((c.tier ?? 0) >= NATIONAL_TIER) f.national = true;
                    if ((c.tier ?? 0) >= FLAGSHIP_TIER) f.flagship = true;
                }
            }
            if (progress.perks != null)
                foreach (var id in progress.perks)
                    if (Perks.ById(id)?.row >= 1) f.knowHow = true;
            f.premier = DivisionPlayed(progress, League.DIVISIONS.Length - 1);
            if (progress.research?.done != null)
                foreach (var id in progress.research.done)
                    if (Research.ById(id)?.focus == true) f.focuses++;
            if (progress.accreditation != null && states.Count > 0) f.schemes = Systems.AccreditationSystem.SchemesHeld(progress, states[0].time).Count;
            f.goodWeeks = progress.board?.good ?? 0;
            return f;
        }

        /// <summary>The chapter's goals already met (a save from before the chapter, past level 5: they count as done, unpaid).</summary>
        public static List<string> NationMet(IList<GameState> states, Progress progress)
        {
            var f = NationFactsOf(states, progress);
            var o = new List<string>();
            foreach (var g in NATION) if (GoalStatus(g, f).done) o.Add(g.id);
            return o;
        }

        /// <summary>Every goal of the chapter is done.</summary>
        public static bool NationDone(Progress progress)
        {
            if (progress?.goals == null) return false;
            foreach (var g in NATION) if (!progress.goals.Contains(g.id)) return false;
            return true;
        }
    }
}
