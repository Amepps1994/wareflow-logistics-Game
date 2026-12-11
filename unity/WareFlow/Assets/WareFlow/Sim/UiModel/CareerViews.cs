using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.UiModel
{
    /// <summary>Where a network level stands for the career.</summary>
    public enum LevelRowState { reached, current, next, ahead }

    /// <summary>One network level on the career's road: its name, the XP it asks for and what it opens.</summary>
    public sealed class LevelRow
    {
        public int level;
        public string name;
        /// <summary>Total XP that reaches it, and the same as text ("70,000 XP").</summary>
        public double xp;
        public string xpText;
        public LevelRowState state;
        /// <summary>What it opens, a line each (CareerViews.Unlocks).</summary>
        public List<string> unlocks = new List<string>();
    }

    /// <summary>The career's level, its bar to the next, how fast it is filling, and every level on the road.</summary>
    public sealed class CareerView
    {
        public int level;
        public string name;
        public double xp;
        /// <summary>0..1 from this level's total to the next (1 at the top level).</summary>
        public double share;
        /// <summary>"54,210 / 70,000 XP", or "Top level · 512,340 XP".</summary>
        public string xpText;
        /// <summary>"15,790 XP to level 5, National Network", or null at the top level.</summary>
        public string nextText;
        /// <summary>The XP the last closed days earned, and when the next level comes at that pace; null before a day has closed or at the top.</summary>
        public string pace;
        /// <summary>The next level's openings in one line ("national contract offers and a perk point"), or null at the top.</summary>
        public string nextBrings;
        /// <summary>Hall of fame stars earned past the top level (round 8: Levels.HallStars); 0 below it.</summary>
        public int stars;
        public List<LevelRow> levels = new List<LevelRow>();
    }

    /// <summary>A perk's state on the board.</summary>
    public enum PerkState { taken, open, waiting, locked }

    public sealed class PerkCard
    {
        public string id;
        public string title;
        public string blurb;
        public string effect;
        public PerkState state;
        /// <summary>Why it cannot be taken now (waiting: no point; locked: its row's level), or null.</summary>
        public string reason;
    }

    public sealed class PerkRowView
    {
        public int row;
        public string name;
        /// <summary>The network level that opens it, and whether the career has it.</summary>
        public int level;
        public bool open;
        public List<PerkCard> cards = new List<PerkCard>();
    }

    /// <summary>The perk board (Config/Perks): the points earned, spent and free, and every perk by row.</summary>
    public sealed class PerkBoardView
    {
        public int points;
        public int taken;
        public int free;
        /// <summary>Why the board is shut (a challenge, the guided shift), or null.</summary>
        public string closed;
        /// <summary>One line on the points: how many to spend, or when the next comes.</summary>
        public string headline;
        public List<PerkRowView> rows = new List<PerkRowView>();
    }

    /// <summary>
    /// The career's levels and its perks (round 7, levels and progression): the Goals tab's Career section, the level-up
    /// card's lines and the network menu's next-level line all read from here, so they say the same thing. What a level
    /// opens is read from the config of what it gates (sites, building sizes, contract tiers, goods, upgrades, research
    /// tiers, league divisions, accreditations, offers, perks), never written twice.
    /// </summary>
    public static class CareerViews
    {
        /// <summary>The level card, the pace and the road of every level for the career.</summary>
        public static CareerView View(IList<GameState> states, Progress p)
        {
            int level = Math.Max(1, p.level);
            var cur = Levels.LevelDef(level);
            var next = Levels.LEVELS.FirstOrDefault(l => l.level == level + 1);
            var v = new CareerView { level = level, name = cur.name, xp = p.xp };
            if (next != null)
            {
                v.share = Math.Max(0, Math.Min(1, (p.xp - cur.xp) / (next.xp - cur.xp)));
                v.xpText = $"{Format.FmtInt(Math.Floor(p.xp))} / {Format.FmtInt(next.xp)} XP";
                v.nextText = $"{Format.FmtInt(Math.Max(0, Math.Ceiling(next.xp - p.xp)))} XP to level {next.level}, {next.name}";
                v.nextBrings = Brings(next.level);
                v.pace = Pace(states, Math.Max(0, next.xp - p.xp), $"level {next.level}");
            }
            else
            {
                // round 8: past the top level the bar fills towards the next hall of fame star
                int stars = Levels.HallStars(level, p.xp);
                double from = Levels.StarXp(stars), to = Levels.StarXp(stars + 1);
                v.stars = stars;
                v.share = Math.Max(0, Math.Min(1, (p.xp - from) / (to - from)));
                v.xpText = $"Hall of fame · {(stars == 0 ? "no stars yet" : stars == 1 ? "1 star" : $"{stars} stars")} · {Format.FmtInt(Math.Floor(p.xp))} XP";
                v.nextText = $"{Format.FmtInt(Math.Max(0, Math.Ceiling(to - p.xp)))} XP to hall of fame star {stars + 1}";
                // the prize as the last month's revenue would pay it now (Levels.StarPrize)
                double prize = Levels.StarPrize(BoardSystem.LastMonthRevenue(states, states.Count > 0 ? states[0].day : 1));
                v.nextBrings = stars + 1 <= Perks.STAR_POINTS ? $"{Format.FmtMoney(prize)} and a perk point" : Format.FmtMoney(prize);
                v.pace = Pace(states, Math.Max(0, to - p.xp), $"star {stars + 1}");
            }
            foreach (var l in Levels.LEVELS)
                v.levels.Add(new LevelRow
                {
                    level = l.level,
                    name = l.name,
                    xp = l.xp,
                    xpText = l.level == 1 ? "Start" : $"{Format.FmtInt(l.xp)} XP",
                    state = l.level < level ? LevelRowState.reached : l.level == level ? LevelRowState.current : l.level == level + 1 ? LevelRowState.next : LevelRowState.ahead,
                    unlocks = Unlocks(l.level),
                });
            return v;
        }

        /// <summary>Days of records the pace is read over.</summary>
        public const int PACE_DAYS = 3;

        /// <summary>
        /// The company's XP a day over its last PACE_DAYS closed days (every site's day records together), and when the next
        /// level comes at that pace; null before any day has closed with XP kept.
        /// </summary>
        static string Pace(IList<GameState> states, double left, string next)
        {
            var byDay = new SortedDictionary<int, double>();
            foreach (var s in states)
                foreach (var d in s.economy.days)
                    if (d.xp != null) byDay[d.day] = (byDay.TryGetValue(d.day, out var x) ? x : 0) + d.xp.Value;
            if (byDay.Count == 0) return null;
            var last = byDay.Reverse().Take(PACE_DAYS).Select(kv => kv.Value).ToList();
            double perDay = last.Average();
            if (perDay < 1) return null;
            double days = left / perDay;
            string when = days < 1 ? "within a day" : days < 1.5 ? "in about a day" : $"in about {Js.S(JsMath.Round(days))} days";
            return $"About {Format.FmtInt(perDay)} XP a day lately{(last.Count < PACE_DAYS ? "" : $" (the last {PACE_DAYS} days)")}: {next} {when} at that pace.";
        }

        /// <summary>The smallest building size that takes contracts of this tier.</summary>
        static SizeDef SizeFor(int tier)
        {
            foreach (var z in Warehouse.SIZES)
                if (z.maxTier >= tier) return z;
            return Warehouse.SIZES[Warehouse.SIZES.Count - 1];
        }

        static string List(List<string> items) =>
            items.Count == 0 ? "" : items.Count == 1 ? items[0] : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[items.Count - 1]}";

        /// <summary>What reaching this network level opens, a line each, in the order a player meets them.</summary>
        public static List<string> Unlocks(int level)
        {
            var o = new List<string>();
            if (level <= 1)
            {
                o.Add("A small van unit at Southfield with two docks, two forklifts and two clients signed");
                o.Add("Small contract offers");
                o.Add($"Research: {Research.TIERS[0].ToLowerInvariant()}");
                var first = Accreditation.SCHEMES.Where(d => d.level <= 1).Select(d => d.@short).ToList();
                if (first.Count > 0) o.Add($"Accreditation: {List(first)}");
                o.Add($"The {League.DIVISIONS[0].name}");
                return o;
            }
            foreach (var site in Sites.SITES)
                if (site.unlockLevel == level && site.openCost > 0)
                    o.Add($"{site.name} can open ({Js.S(site.minReputation)} reputation, {Format.FmtMoney(site.openCost)})");
            foreach (var z in Warehouse.SIZES)
                if (z.requiresLevel == level && z.size > 1)
                    o.Add($"Grow a building into a {z.name.ToLowerInvariant()} ({Js.S(z.requiresReputation)} reputation, {Format.FmtMoney(z.cost)})");
            int tier = Contracts.TopTier(level);
            if (tier > Contracts.TopTier(level - 1))
            {
                var size = SizeFor(tier);
                o.Add($"{Contracts.TierDef(tier).label} contract offers at a {size.name.ToLowerInvariant()}{(size.size < Warehouse.MAX_SIZE ? " or bigger" : "")}");
            }
            var goods = Products.PRODUCTS.Where(x => x.unlockLevel == level && !Accreditation.SPECIALIST_SKUS.Contains(x.sku)).Select(x => x.name.ToLowerInvariant()).ToList();
            if (goods.Count > 0) o.Add($"Clients for {List(goods)}");
            var ups = Upgrades.UPGRADES.Where(u => u.requiresLevel == level).Select(u => u.name.ToLowerInvariant()).ToList();
            if (ups.Count > 0) o.Add($"New upgrades: {List(ups)}");
            if (level <= Research.TIERS.Length)
                o.Add(level == 3 ? "Research: a company focus, one of three" : level == 4 ? "Research: each focus's follow-on, and the all-weather yard" : $"Research: {Research.TIERS[level - 1].ToLowerInvariant()}");
            if (level == Research.SECOND_FOCUS_LEVEL) o.Add("Research: a second company focus, and its follow-on");
            foreach (var d in League.DIVISIONS)
                if (d.fromLevel == level) o.Add($"The {d.name}, from the next month");
            var schemes = Accreditation.SCHEMES.Where(d => d.level == level).Select(d => d.@short).ToList();
            if (schemes.Count > 0) o.Add($"Accreditation: {List(schemes)}");
            if (level == Contracts.FOUR_OFFERS_LEVEL) o.Add($"{Contracts.MaxOpenOffers(level)} contract offers open at a time at every site, not {Contracts.OFFERS.maxOpen}");
            int row = Array.IndexOf(Perks.ROW_LEVELS, level);
            if (row >= 0) o.Add($"The {Perks.ROWS[row].ToLowerInvariant()} row of perks");
            if (level == Goals.NATION_LEVEL) o.Add($"Goals: the {Goals.NATION_CHAPTER} chapter");
            if (level == Levels.LEVELS.Count) o.Add("A place in the trade's hall of fame");
            if (level == Levels.LEVELS.Count) o.Add($"A hall of fame star every {Format.FmtInt(Levels.STAR_XP)} XP after it: {Js.S(JsMath.Round(Levels.STAR_PRIZE_SHARE * 1000) / 10)}% of the last month's revenue, and a perk point for the first {Perks.STAR_POINTS}");
            o.Add(level == Levels.LEVELS.Count ? "The last perk point" : "A perk point");
            return o;
        }

        /// <summary>
        /// The level's main openings in a few words for the network menu and the level card: the site it opens and its
        /// contracts, or what the national stage brings instead, then its perk point ("Riverside Hub, medium contracts and a
        /// perk point"; "national contracts, the know-how perks and a perk point").
        /// </summary>
        public static string Brings(int level)
        {
            if (level <= 1) return null;
            var o = new List<string>();
            var site = Sites.SITES.FirstOrDefault(x => x.unlockLevel == level && x.openCost > 0);
            if (site != null) o.Add(site.name);
            int tier = Contracts.TopTier(level);
            if (tier > Contracts.TopTier(level - 1)) o.Add($"{Contracts.TierDef(tier).label.ToLowerInvariant()} contracts");
            int row = Array.IndexOf(Perks.ROW_LEVELS, level);
            if (row > 0) o.Add($"the {Perks.ROWS[row].ToLowerInvariant()} perks");
            var division = League.DIVISIONS.FirstOrDefault(d => d.fromLevel == level);
            if (o.Count == 0 && division != null) o.Add($"the {division.name}");
            if (level == Research.SECOND_FOCUS_LEVEL) o.Add("a second company focus");
            if (level == Contracts.FOUR_OFFERS_LEVEL) o.Add($"{Contracts.MaxOpenOffers(level)} offers open at a time");
            if (level == Levels.LEVELS.Count) o.Add("the hall of fame");
            o.Add(level == Levels.LEVELS.Count ? "the last perk point" : "a perk point");
            return List(o);
        }

        /// <summary>The perk board for the career: points, rows and every perk's state.</summary>
        public static PerkBoardView Board(GameState s)
        {
            var p = s.progress;
            var v = new PerkBoardView { points = PerkSystem.Points(p), taken = PerkSystem.Taken(p), free = PerkSystem.Free(p) };
            if (p.challenge != null) v.closed = "Perks belong to careers: a challenge plays without them.";
            else if (s.tutorial != null && s.tutorial.active) v.closed = "The perks open once the guided shift is over.";
            int top = Levels.LEVELS.Count;
            v.headline = v.free > 0
                ? $"{(v.free == 1 ? "One perk point" : $"{v.free} perk points")} to spend. Each buys one perk for good, for every site."
                : v.points == 0 ? "The first perk point comes with network level 2, and one more with every level after it."
                : p.level >= top && v.taken >= Perks.ALL.Count ? $"All {v.points} perk points are spent: every perk is the company's."
                : p.level >= top && Levels.HallStars(p.level, p.xp) < Perks.STAR_POINTS ? $"Every point is spent: the next comes with hall of fame star {Levels.HallStars(p.level, p.xp) + 1}."
                : p.level >= top ? $"All {v.points} perk points are spent."
                : $"Every point is spent: the next comes with network level {p.level + 1}.";
            for (int r = 0; r < Perks.ROWS.Length; r++)
            {
                int lvl = Perks.ROW_LEVELS[r];
                var row = new PerkRowView { row = r, name = Perks.ROWS[r], level = lvl, open = p.level >= lvl };
                foreach (var d in Perks.ALL)
                {
                    if (d.row != r) continue;
                    var card = new PerkCard { id = d.id, title = d.title, blurb = d.blurb, effect = d.effect };
                    string why = PerkSystem.Blocker(s, d);
                    if (PerkSystem.Has(p, d.id)) card.state = PerkState.taken;
                    else if (why == null) card.state = PerkState.open;
                    else if (!row.open) { card.state = PerkState.locked; card.reason = why; }
                    else { card.state = PerkState.waiting; card.reason = why; }
                    row.cards.Add(card);
                }
                v.rows.Add(row);
            }
            return v;
        }

        /// <summary>
        /// The goal "Reach network level 4" as the Goals tab shows it: its config line still calls level 4 the top (the views
        /// the TypeScript game recorded read it so, Fixtures/views-ts.json), so the tab says what it brings now that six
        /// levels follow it (round 7). Every other goal's line is its own.
        /// </summary>
        public static string GoalDetail(GoalRow g) =>
            g.id == "level-4" ? "Major contracts, hazardous goods and the Regional Distribution Center. Six more levels follow it, to the hall of fame at level 10." : g.detail;
    }
}
