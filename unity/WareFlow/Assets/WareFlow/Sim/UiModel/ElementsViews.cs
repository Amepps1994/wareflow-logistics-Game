using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.UiModel
{
    public enum ResearchCardState { done, current, open, locked }

    public sealed class ResearchCard
    {
        public string id;
        public string title;
        public string blurb;
        public string effect;
        public double cost;
        public double hours;
        public ResearchCardState state;
        /// <summary>Why it cannot be started (locked), or the cash it still needs (open but not affordable); null when it can.</summary>
        public string reason;
        public bool affordable;
        public bool focus;
    }

    public sealed class ResearchTier
    {
        public int tier;
        public string name;
        /// <summary>The tier's line under its heading ("Opens at network level 3.", "Choose one: ...").</summary>
        public string note;
        public bool open;
        public List<ResearchCard> cards = new List<ResearchCard>();
    }

    public sealed class ResearchView
    {
        /// <summary>The project in hand (null between projects), how far along it is (0-1), and when it is ready, in words.</summary>
        public string current;
        public string currentEffect;
        public double share;
        public string ready;
        public int done;
        public int total;
        /// <summary>The company's focus, or null before one is chosen.</summary>
        public string focus;
        public List<ResearchTier> tiers = new List<ResearchTier>();
        /// <summary>The programme is closed for now (the guided shift), and why; null when open.</summary>
        public string closed;
    }

    public sealed class LeagueTableRow
    {
        public int place;
        public string name;
        public bool you;
        public double score;
        /// <summary>Share on time, whole percent.</summary>
        public double onTime;
        public double reputation;
        public int accidents;
        public int shipments;
        /// <summary>What the firm is like (a rival's), for its tooltip.</summary>
        public string style;
    }

    public sealed class LeagueView
    {
        /// <summary>Why there is no league here (a challenge career, the guided shift), or null.</summary>
        public string closed;
        public string division;
        public string month;
        /// <summary>"Day 3 of 7: the table closes at midnight on day 14."</summary>
        public string when;
        public List<LeagueTableRow> rows = new List<LeagueTableRow>();
        /// <summary>Where the company stands, in a sentence.</summary>
        public string standing;
        /// <summary>The last closed month's result, or null before the first.</summary>
        public string last;
        /// <summary>What the places pay, in words.</summary>
        public string prizes;
        /// <summary>When the trade awards come next, in words.</summary>
        public string awards;
        /// <summary>Every trophy won, newest first, and how many.</summary>
        public List<Trophy> trophies = new List<Trophy>();
    }

    public sealed class ChallengeTarget
    {
        public string text;
        public bool done;
    }

    public sealed class ChallengeView
    {
        public string title;
        public string briefing;
        /// <summary>The measure now and the best so far, in words.</summary>
        public string now;
        public string best;
        public int stars;
        public List<ChallengeTarget> targets = new List<ChallengeTarget>();
        /// <summary>"1 day 6 h left", or how it ended.</summary>
        public string left;
        public bool over;
        /// <summary>How far through its time it is, 0-1.</summary>
        public double share;
    }

    /// <summary>The Company tab's view models (round 3, new game elements): the research programme, the trade league and a challenge.</summary>
    public static class ElementsViews
    {
        static string Hours(double gameHours)
        {
            int minutes = (int)Math.Ceiling(Math.Max(0, gameHours) * 60);
            int h = minutes / 60, m = minutes % 60;
            if (h >= 24) return $"{h / 24} day{(h / 24 == 1 ? "" : "s")} {h % 24} h";
            return h > 0 ? (m > 0 ? $"{h} h {m} min" : $"{h} h") : $"{m} min";
        }

        static double GameHours(double simSeconds) => simSeconds / (60 * SIM_SECONDS_PER_GAME_MINUTE);

        public static ResearchView Research(GameState s)
        {
            var p = s.progress;
            var r = p.research;
            // (round 7: from network level 7 a second focus, named after the first)
            var focuses = ResearchSystem.Focuses(p).ConvertAll(id => Config.Research.ById(id)?.title ?? id);
            var v = new ResearchView { total = Config.Research.PROJECTS.Count, done = r?.done.Count ?? 0, focus = focuses.Count > 0 ? string.Join(" and ", focuses) : null };
            if (s.tutorial != null && s.tutorial.active) v.closed = "The research programme opens once the guided shift is over.";
            if (r?.current != null)
            {
                var d = Config.Research.ById(r.current);
                v.current = d?.title ?? r.current;
                v.currentEffect = d?.effect;
                double start = r.startedAt ?? s.time, end = r.readyAt ?? s.time;
                v.share = end > start ? Math.Max(0, Math.Min(1, (s.time - start) / (end - start))) : 1;
                v.ready = $"Ready on day {Format.DayOf(end)} at {Format.ClockString(end)}, in {Hours(GameHours(end - s.time))}.";
            }
            for (int t = 1; t <= Config.Research.TIERS.Length; t++)
            {
                var tier = new ResearchTier { tier = t, name = Config.Research.TIERS[t - 1], open = p.level >= t };
                tier.note = !tier.open ? Blockers.LevelBlocker(p.level, t)
                    : t == 3 ? FocusNote(p, focuses)
                    : t == 4 ? "Each focus has its follow-on here, and one project is open to every company."
                    : null;
                foreach (var d in Config.Research.PROJECTS)
                {
                    if (d.tier != t) continue;
                    var card = new ResearchCard { id = d.id, title = d.title, blurb = d.blurb, effect = d.effect, cost = d.cost, hours = d.hours, focus = d.focus };
                    string why = ResearchSystem.Blocker(s, d);
                    if (ResearchSystem.Has(p, d.id)) card.state = ResearchCardState.done;
                    else if (r?.current == d.id) card.state = ResearchCardState.current;
                    else if (why == null || why == Blockers.CashBlocker(s.economy.cash, d.cost, d.title))
                    {
                        card.state = ResearchCardState.open;
                        card.reason = why;
                    }
                    else
                    {
                        card.state = ResearchCardState.locked;
                        card.reason = why;
                    }
                    card.affordable = s.economy.cash >= d.cost;
                    tier.cards.Add(card);
                }
                v.tiers.Add(tier);
            }
            return v;
        }

        /// <summary>The focus tier's line: the focus taken (or both), or the choice still to make, and when a second one opens (round 7).</summary>
        static string FocusNote(Progress p, List<string> focuses)
        {
            int second = Config.Research.SECOND_FOCUS_LEVEL;
            if (focuses.Count == 0) return "Choose one: the company can research only one focus, and each has a follow-on at level 4.";
            if (focuses.Count >= 2) return $"Your company's focuses: {string.Join(" and ", focuses)}.";
            return p.level >= second
                ? $"Your company's focus: {focuses[0]}. At network level {second} the company can take a second one."
                : $"Your company's focus: {focuses[0]}. A second one opens at network level {second}.";
        }

        public static LeagueView League(IList<GameState> states, Progress p, GameState lead)
        {
            var v = new LeagueView();
            if (p.challenge != null)
            {
                v.closed = "A challenge career plays outside the trade league: its results are the challenge's stars.";
                return v;
            }
            int month = Config.League.MonthOf(lead.day);
            int division = LeagueSystem.DivisionNow(p, month);
            var div = Config.League.DIVISIONS[division];
            int seed = LeagueSystem.SeedOf(states);
            var company = LeagueSystem.CompanyMonth(states, month);
            bool ranked = LeagueSystem.Ranked(company);
            var rows = LeagueSystem.Table(seed, division, month, LeagueSystem.MonthShare(month, lead.time), company, LeagueSystem.COMPANY);
            v.division = div.name;
            v.month = Config.League.MonthName(month);
            int dayOf = lead.day - Config.League.FirstDay(month) + 1;
            v.when = $"Day {dayOf} of {Config.League.MONTH_DAYS} of {v.month}: the table closes at midnight on day {Config.League.LastDay(month)}.";
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                bool you = r.you == true;
                string style = null;
                if (!you)
                    foreach (var rd in div.rivals)
                        if (rd.name == r.name) style = rd.style;
                v.rows.Add(new LeagueTableRow
                {
                    place = you && !ranked ? 0 : i + 1,
                    name = r.name,
                    you = you,
                    score = r.score,
                    onTime = JsMath.Round(r.onTime * 100),
                    reputation = Math.Floor(r.reputation),
                    accidents = r.accidents,
                    shipments = r.shipments,
                    style = style,
                });
            }
            int place = LeagueSystem.PlaceOf(rows, ranked);
            if (!ranked) v.standing = $"Not ranked yet: the company needs {Config.League.MIN_SHIPMENTS} shipments this month to count ({company.shipments} so far).";
            else if (place == 1)
            {
                var second = rows.Find(x => x.you != true);
                v.standing = $"Top of the table, {Js.S(JsMath.Round((rows[0].score - (second?.score ?? 0)) * 10) / 10)} points ahead of {second?.name}.";
            }
            else
            {
                var above = rows[place - 2];
                var me = rows[place - 1];
                v.standing = $"{LeagueSystem.Ordinal(place)}, {Js.S(JsMath.Round((above.score - me.score) * 10) / 10)} points behind {above.name}. On-time work counts most, then reputation, volume and safety.";
            }
            int promotion = Config.League.DivisionOf(p.level);
            if (promotion > division) v.standing += $" Promoted: from next month the company plays in the {Config.League.DIVISIONS[promotion].name}.";
            v.prizes = $"1st pays {Format.FmtMoney(div.prizes[0])}, 2nd {Format.FmtMoney(div.prizes[1])}, 3rd {Format.FmtMoney(div.prizes[2])}; the trade awards pay {Format.FmtMoney(div.award)} each.";
            int quarterEnd = month + (2 - month % 3);
            v.awards = $"The trade awards for {Config.League.QuarterName(quarterEnd)} come at the end of {Config.League.MonthName(quarterEnd)}.";
            var lg = p.league;
            var lastMonth = lg?.months != null && lg.months.Count > 0 ? lg.months[lg.months.Count - 1] : null;
            if (lastMonth != null)
            {
                string name = Config.League.MonthName(lastMonth.month);
                string divName = Config.League.DIVISIONS[Math.Max(0, Math.Min(Config.League.DIVISIONS.Length - 1, lastMonth.division))].name;
                v.last = lastMonth.place > 0
                    ? $"{name}: {LeagueSystem.Ordinal(lastMonth.place)} of {lastMonth.rows.Count} in the {divName}{(lastMonth.prize > 0 ? $", {Format.FmtMoney(lastMonth.prize)}" : "")}."
                    : $"{name}: not ranked (too few shipments).";
            }
            if (lg?.trophies != null)
                for (int i = lg.trophies.Count - 1; i >= 0; i--) v.trophies.Add(lg.trophies[i]);
            return v;
        }

        public static ChallengeView Challenge(IList<GameState> states, Progress p, GameState lead)
        {
            var run = p.challenge;
            var d = Challenges.ById(run?.id);
            if (d == null) return null;
            var v = new ChallengeView { title = d.title, briefing = d.briefing, stars = run.stars, over = run.over };
            v.now = Challenges.Value(d, ChallengeSystem.Measure(d, run, states));
            v.best = Challenges.Value(d, run.best);
            for (int i = 0; i < d.stars.Length; i++) v.targets.Add(new ChallengeTarget { text = $"{new string('★', i + 1)} {Challenges.Target(d, d.stars[i])}", done = run.stars > i });
            double total = run.endsAt - run.startedAt;
            v.share = total > 0 ? Math.Max(0, Math.Min(1, (lead.time - run.startedAt) / total)) : 1;
            v.left = run.over
                ? $"Over: {run.stars} of {d.stars.Length} stars. Play on as long as you like; the title screen keeps your best."
                : $"{Hours(ChallengeSystem.HoursLeft(run, lead.time))} left (until day {Format.DayOf(run.endsAt)} at {Format.ClockString(run.endsAt)}).";
            return v;
        }
    }
}
