using System;
using System.Collections.Generic;
using System.Globalization;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.UiModel
{
    /// <summary>
    /// done: met. locked: a level or cash the player does not have stands in the way (see `reason`). active: some
    /// progress towards the target already. available: can be worked on now, nothing counted yet.
    /// </summary>
    public enum GoalState { done, active, available, locked }

    public sealed class GoalRow
    {
        public string id;
        public int chapter;
        public string title;
        public string detail;
        public double reward;
        public bool done;
        public GoalState state;
        /// <summary>Why it is locked, in one line (null in every other state).</summary>
        public string reason;
        /// <summary>What its reward still waits for while the progress counts, or null.</summary>
        public string note;
        /// <summary>0..1 towards the target.</summary>
        public double share;
        /// <summary>"4 / 10", "$12.4k / $30k", "92% / 95%"; empty for a yes-or-no goal.</summary>
        public string progress;
        /// <summary>Already met when a career from before goals first loaded: done, but its reward was never paid.</summary>
        public bool carried;
    }

    public sealed class GoalsView
    {
        public int done;
        public int total;
        public List<GoalRow> rows = new List<GoalRow>();
        /// <summary>The first few not yet done (what the card shows): the ones that can be worked on first, locked ones last.</summary>
        public List<GoalRow> next = new List<GoalRow>();
        public string chapter;
        public double earned;
        public int carried;
        /// <summary>
        /// Once every goal is done: each career milestone ladder's next rung (Goals.LADDERS), in the ladders' order, and
        /// the rungs met so far with what they paid. Null and 0 before then.
        /// </summary>
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)] public List<GoalRow> milestones;
        [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)] public int milestonesDone;
        [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)] public double milestonesEarned;
    }

    public sealed class UpgradeImpact
    {
        /// <summary>"At the busiest hour: Forklifts 92% → about 81% (estimate).", or '' where the forecast does not model it.</summary>
        public string load = "";
        public Tone loadTone = Tone.neutral;
        /// <summary>Whether it goes at today's biggest hold-up, or would add to one ('' when there is nothing to say).</summary>
        public string fit = "";
        public Tone fitTone = Tone.neutral;
    }

    /// <summary>Career goals (the original `ui-model/goals.ts`) and what an upgrade would change (`ui-model/upgradeImpact.ts`).</summary>
    public static class GoalViews
    {
        static readonly CultureInfo EnUs = CultureInfo.GetCultureInfo("en-US");

        /// <summary>JavaScript's `n.toLocaleString('en-US')`: grouped, up to three decimals.</summary>
        public static string Locale(double n) => n.ToString("#,##0.###", EnUs);

        static string ProgressText(GoalDef g, double value, double target)
        {
            switch (g.format)
            {
                case GoalFormat.flag: return "";
                case GoalFormat.money: return $"{Format.FmtMoney(value, false, true)} / {Format.FmtMoney(target, false, true)}";
                case GoalFormat.percent: return $"{Js.S(Math.Floor(value * 100))}% / {Js.S(JsMath.Round(target * 100))}%";
                default: return $"{Locale(value)} / {Locale(target)}";
            }
        }

        /// <summary>Card order: locked goals, and those whose reward waits for something else first, wait at the end.</summary>
        static int CardRank(GoalRow r) => (r.state == GoalState.locked || r.note != null ? 100 : 0) + r.chapter * 10 + (r.state == GoalState.active ? 0 : 1);

        public static GoalsView View(IList<GameState> states, Progress progress, int show = 3)
        {
            // the national stage's chapter (round 8) once it has opened: its facts are the goals' and its own
            bool nation = progress.nation == true;
            var facts = nation ? Goals.NationFactsOf(states, progress) : Goals.GoalFactsOf(states, progress);
            var met = new HashSet<string>(progress.goals ?? new List<string>());
            var carriedSet = new HashSet<string>(progress.goalsCarried ?? new List<string>());
            var rows = new List<GoalRow>();
            var defs = new List<GoalDef>(Goals.GOALS);
            if (nation) defs.AddRange(Goals.NATION);
            foreach (var g in defs)
            {
                var st = Goals.GoalStatus(g, facts);
                bool done = met.Contains(g.id);
                // a goal whose condition is already met (paid, or waiting for the next check) is never locked
                string reason = done || st.done ? null : g.blocker?.Invoke(facts);
                string note = done || st.done || reason != null ? null : g.waitsFor?.Invoke(facts);
                var state = done ? GoalState.done : reason != null ? GoalState.locked : g.format != GoalFormat.flag && st.value > 0 ? GoalState.active : GoalState.available;
                rows.Add(new GoalRow
                {
                    id = g.id,
                    chapter = g.chapter,
                    title = g.title,
                    detail = g.detail,
                    reward = g.reward,
                    done = done,
                    state = state,
                    reason = reason,
                    note = note,
                    // whole percent keeps the card from re-rendering on every bit of XP
                    share = done ? 1 : st.target > 0 ? JsMath.Round(Math.Max(0, Math.Min(1, st.value / st.target)) * 100) / 100 : 0,
                    progress = done ? "" : ProgressText(g, st.value, st.target),
                    carried = done && carriedSet.Contains(g.id),
                });
            }
            // a stable sort, so GOALS order holds inside each group
            var open = rows.Filter(r => !r.done);
            open.StableSort((a, b) => CardRank(a) - CardRank(b));
            double earned = 0;
            foreach (var r in rows) earned += r.done && !r.carried ? r.reward : 0;
            var next = new List<GoalRow>();
            for (int i = 0; i < open.Count && i < show; i++) next.Add(open[i]);
            var view = new GoalsView
            {
                done = rows.Count - open.Count,
                total = rows.Count,
                rows = rows,
                next = next,
                chapter = open.Count > 0 ? Goals.GOAL_CHAPTERS[open[0].chapter] : null,
                earned = earned,
                carried = rows.Count(r => r.carried),
            };
            // every goal done: the card carries on with the career milestones (each ladder's next rung); with the national
            // stage's chapter still open, its goals lead the card and the rungs fill what room is left
            if (Goals.AllGoalsDone(progress))
            {
                if (open.Count == 0) Milestones(view, facts, progress, show);
                else
                {
                    var keep = view.next;
                    string chapter = view.chapter;
                    Milestones(view, facts, progress, show);
                    var rungs = view.next;
                    view.next = keep;
                    for (int i = 0; i < rungs.Count && view.next.Count < show; i++) view.next.Add(rungs[i]);
                    view.chapter = chapter;
                }
            }
            return view;
        }

        /// <summary>The chapter number the milestones' rows carry (after the goals' three).</summary>
        public static int MILESTONES_CHAPTER_INDEX => Goals.GOAL_CHAPTERS.Length;

        /// <summary>Each ladder's next rung as a row (closest to done first on the card), and the rungs met so far.</summary>
        static void Milestones(GoalsView v, GoalFacts facts, Progress progress, int show)
        {
            v.milestonesDone = Goals.MilestonesMet(progress, out double paid);
            v.milestonesEarned = paid;
            var rungs = new List<GoalRow>();
            foreach (var l in Goals.LADDERS)
            {
                int n = Goals.NextRung(progress, l);
                double? target = l.target(n);
                if (target == null) continue;
                double value = Math.Min(l.value(facts), target.Value);
                double share = target.Value > 0 ? JsMath.Round(Math.Max(0, Math.Min(1, value / target.Value)) * 100) / 100 : 0;
                rungs.Add(new GoalRow
                {
                    id = Goals.RungId(l, n),
                    chapter = MILESTONES_CHAPTER_INDEX,
                    title = l.title(target.Value),
                    detail = l.detail,
                    reward = l.reward(n, target.Value),
                    done = false,
                    state = value > 0 ? GoalState.active : GoalState.available,
                    share = share,
                    progress = ProgressText(new GoalDef { format = l.format }, value, target.Value),
                });
            }
            v.milestones = new List<GoalRow>(rungs);
            rungs.StableSort((a, b) => b.share - a.share);
            v.next = new List<GoalRow>();
            for (int i = 0; i < rungs.Count && i < show; i++) v.next.Add(rungs[i]);
            v.chapter = Goals.MILESTONES_CHAPTER;
        }

        static double? Whole(double? x) => x == null ? (double?)null : JsMath.Round(x.Value * 100);
        static string WholeS(double? x) => x == null ? "null" : Js.S(JsMath.Round(x.Value * 100));

        public sealed class LimitChange
        {
            public CapacityId id;
            public double? a;
            public double? b;
        }

        /// <summary>The limits whose whole-percent figure the upgrade moves, before and after (null: the site has no such limit).</summary>
        public static List<LimitChange> UpgradeChanges(CapacityForecastResult now, CapacityForecastResult then)
        {
            var o = new List<LimitChange>();
            foreach (var d in now.dimensions)
            {
                var e = then.Dim(d.id);
                double? a = d.applicable ? Whole(d.utilisation) : null;
                double? b = e.applicable ? Whole(e.utilisation) : null;
                if (a != b) o.Add(new LimitChange { id = d.id, a = a, b = b });
            }
            return o;
        }

        /// <summary>"Wait for the order door at the rush: about 9 min → a few minutes (estimate)." for each door queue a change shortens by 2+ minutes.</summary>
        public static string QueueEase(CapacityForecastResult now, CapacityForecastResult then)
        {
            List<DirectionQueue> Qs(CapacityForecastResult f) => f.Dim(CapacityId.docks)?.queue ?? new List<DirectionQueue>();
            var after = Qs(then);
            var parts = new List<string>();
            foreach (var q in Qs(now))
            {
                if (q.risk == QueueRisk.low) continue;
                double b = after.FindFirst(x => x.direction == q.direction)?.waitMinutes ?? 0;
                if (q.waitMinutes - b < 2) continue;
                string where = q.shared ? "a door" : $"{(q.doors == 1 ? "the" : "an")} {(q.direction == QueueDirection.inbound ? "delivery" : "order")} door";
                string line = $"Wait for {where} at the rush: {Capacity.WaitText(q.waitMinutes)} → {Capacity.WaitText(b)}";
                if (!parts.Contains(line)) parts.Add(line);
            }
            return parts.Count > 0 ? $"{string.Join("; ", parts)} (estimate)." : "";
        }

        /// <summary>What an upgrade would change, before it is bought: the forecast now and with it, and whether it goes at today's hold-up.</summary>
        public static UpgradeImpact Impact(GameState s, UpgradeId id)
        {
            var o = new UpgradeImpact();
            bool signed = s.contracts.active.Some(c => c.status == ContractStatus.active);
            var now = signed ? CapacityForecast.Forecast(s) : null;
            if (now != null && CapacityForecast.UpgradeModelled(id))
            {
                var then = CapacityForecast.Forecast(s, new ForecastChange { upgrade = id });
                var changes = UpgradeChanges(now, then);
                if (changes.Count == 0)
                    o.load = $"No limit moves at the busiest hour{(id == UpgradeId.buyForklift && !s.staffing.roster.autoCrew ? ": no operator is rostered for another forklift" : "")} (estimate).";
                else
                {
                    var parts = changes.Map(c => c.a == null ? $"{Capacity.LIMIT_LABEL[c.id]} about {(c.b == null ? "null" : Js.S(c.b.Value))}% (new)" : $"{Capacity.LIMIT_LABEL[c.id]} {Js.S(c.a.Value)}% → about {(c.b == null ? "null" : Js.S(c.b.Value))}%");
                    o.load = $"At the busiest hour: {string.Join(", ", parts)} (estimate).";
                }
                // a door queue the upgrade shortens (another dock): the wait, apart from the share of door time
                string waits = QueueEase(now, then);
                if (waits != "") o.load += $" {waits}";
                // say so when the limit that gives first stays where it is
                var top = now.bottleneck != null ? now.Dim(now.bottleneck.Value) : null;
                bool queueEased = top?.id == CapacityId.docks && waits != "";
                if (top != null && now.status != CapacityStatus.room && !queueEased && !changes.Any(c => c.id == top.id)) o.load += $" It leaves the likely bottleneck as it is: {Capacity.LIMIT_LABEL[top.id]} about {WholeS(top.utilisation)}%.";
                o.loadTone = then.overall == null ? Tone.neutral : Capacity.LoadTone(then.overall.Value);
            }
            // does it go at what held the site up today?
            var jam = DelayViews.Congestion(s);
            var delays = DelayViews.View(s);
            var adv = delays.advice;
            var row = adv != null ? delays.rows.FindFirst(r => r.cause == adv.cause) : null;
            // the forecast's likely bottleneck takes one forklift at a time (or is the sorters): another forklift does not ease it
            bool laneLimit = now != null && now.status != CapacityStatus.room && (now.bottleneck == CapacityId.sorting || now.bottleneck == CapacityId.doorLanes || now.bottleneck == CapacityId.sorters);
            if (id == UpgradeId.buyForklift && now != null && now.status != CapacityStatus.room && now.bottleneck == CapacityId.docks)
            {
                o.fit = "The doors are the likely bottleneck: trucks wait for a free door, and another forklift does not add one.";
                o.fitTone = Tone.warn;
            }
            else if (id == UpgradeId.buyForklift && laneLimit)
            {
                o.fit = now.bottleneck == CapacityId.sorters
                    ? "The sorters are the likely bottleneck: another forklift would not scan pallets any faster."
                    : $"{(now.bottleneck == CapacityId.sorting ? "The sorting area" : "A door lane")} is the likely bottleneck, and it takes one forklift at a time: another forklift would queue for it.";
                o.fitTone = Tone.warn;
            }
            else if (id == UpgradeId.buyForklift && jam.congested)
            {
                o.fit = $"Your forklifts spent {Js.S(JsMath.Round(jam.share * 100))}% of their working time today waiting on each other: another one adds to the queues.";
                o.fitTone = Tone.warn;
            }
            else if (id == UpgradeId.buyForklift && adv?.cause == DelayCause.lanes && row != null)
            {
                // jobs held back for full lanes: the lanes are the limit, not the forklifts
                o.fit = $"Trucks lost {DelayViews.LostText(row.minutes)} today while their jobs waited for lanes that had all the forklifts they take: another one would mostly wait too.";
                o.fitTone = Tone.warn;
            }
            else if (adv != null && row != null && adv.congested != true && adv.upgrade == id)
            {
                o.fit = $"Goes at today's biggest hold-up: {row.label.ToLowerInvariant()}, {DelayViews.LostText(row.minutes)} lost so far.";
                o.fitTone = Tone.good;
            }
            else if (adv?.congested == true && adv.upgrade == id)
            {
                o.fit = "Spreads the forklift traffic that held trucks up today over more lanes.";
                o.fitTone = Tone.good;
            }
            return o;
        }
    }
}
