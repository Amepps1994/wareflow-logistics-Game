using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.UiModel;

namespace WareFlow.Sim.Tools
{
    /// <summary>
    /// Career run (the original scripts/career.ts): the career check's player (CareerPlayer) on top of the autopilot, for
    /// pacing the progression and the economy. Reports every few game hours (level, XP, cash, profit, on-time share,
    /// workload, clients, and what moved reputation that day) and, at the end, when each level was reached; the last line,
    /// `summary-json: {...}`, has the run's numbers for tables.
    ///
    ///   career [gameHours=48] [seed=20481] [maxLoad=0.85] [reportEvery=4] [unit|classic] [decide|defaults]
    ///          [grow|save|expand|hybrid] [network] [--player=forecast] [--save=&lt;file&gt;] [--trace=&lt;d&gt;:&lt;h&gt;-&lt;d&gt;:&lt;h&gt;]
    ///          [--business]   (the real business's books: each report adds the debtors and the bank's limit, and the end
    ///                          prints every month's profit and loss account)
    /// </summary>
    public static class Career
    {
        static string S(double x) => Js.S(x);

        public static int Run(Args a)
        {
            var rawArgv = a.all;
            string saveOut = rawArgv.FirstOrDefault(x => x.StartsWith("--save=", StringComparison.Ordinal))?.Substring(7);
            bool forecastPlayer = rawArgv.Contains("--player=forecast");
            bool business = rawArgv.Contains("--business");
            // `--trace=1:23.5-2:3`: snapshots every ten game minutes from day 1 23:30 to day 2 03:00 (as day × 24 + hour)
            double[] traceWin = rawArgv.FirstOrDefault(x => x.StartsWith("--trace=", StringComparison.Ordinal))?.Substring(8).Split('-').Select(x =>
            {
                var p = x.Split(':').Select(Args.Number).ToArray();
                return p[0] * 24 + (p.Length > 1 ? p[1] : 0);
            }).ToArray();
            var argv = rawArgv.Where(x => !x.StartsWith("--save=", StringComparison.Ordinal) && !x.StartsWith("--player=", StringComparison.Ordinal) && !x.StartsWith("--trace=", StringComparison.Ordinal) && x != "--business").ToArray();
            string Arg(int i) => i < argv.Length ? argv[i] : null;
            double hours = Args.NumberOrMissing(Arg(0), 48);
            int seed = (int)Args.NumberOr(Arg(1), 20481);
            double maxLoad = Args.NumberOr(Arg(2), 0.85);
            double reportEvery = Args.NumberOr(Arg(3), 4);
            string start = Arg(4) == "classic" ? "classic" : "unit";
            bool decide = Arg(5) == "decide";
            bool hybrid = Arg(6) == "hybrid";
            bool expand = Arg(6) == "expand" || hybrid;
            bool saveForSite = Arg(6) == "save" || expand;

            var first = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = seed, unit = start == "unit", business = business });
            // the site network, as the game runs a career (null: the first site's simulation on its own)
            var net = expand || Arg(7) == "network" ? new Network(new List<GameState> { first }) : null;
            var home = net != null ? net.Active : new Simulation(first);
            var player = new CareerPlayer(new PlayerOptions { maxLoad = maxLoad, decide = decide, policy = hybrid ? PlayerPolicy.hybrid : expand ? PlayerPolicy.expand : saveForSite ? PlayerPolicy.save : PlayerPolicy.grow }, home, net) { useForecast = forecastPlayer };
            var second = player.second;
            var log = player.log;
            GameState St() => home.state;
            List<Simulation> Sims() => player.Sims();
            const double HOUR = 60 * Balance.SIM_SECONDS_PER_GAME_MINUTE;

            var levelAt = new SortedDictionary<int, double> { [1] = 0 };
            double? firstPaid = null;
            // when something new to decide came up (a card, an offer, a level, an upgrade or a size within reach), and the same without the offers
            var choiceAt = new List<double> { 0 };
            var majorAt = new List<double> { 0 };
            var seenEvents = new HashSet<string>();
            var seenOffers = new HashSet<string>();
            var affordable = new HashSet<string>();
            double minCash = double.PositiveInfinity;

            (double rev, double cost) Totals()
            {
                double rev = 0, cost = 0;
                foreach (var x in Sims())
                {
                    rev += x.state.economy.revenueTotal;
                    cost += x.state.economy.costsTotal + x.state.economy.penaltiesTotal;
                }
                return (rev, cost);
            }

            var t0 = Stopwatch.StartNew();
            var watch = new ProgressWatch(St(), 2 * HOUR);
            bool stuckWarned = false;
            int quietSpells = 0;
            (int n, double at) traced = (-1, 0);
            double lastCash = St().economy.cash;
            double lastRev = Totals().rev;
            double lastCost = Totals().cost;
            Console.WriteLine($"career: {S(hours)} game hours, seed {seed}, accept offers up to {S(JsMath.Round(maxLoad * 100))}% rush-hour workload, {(start == "unit" ? "from the small van unit" : "from the classic three-dock building")}");
            Console.WriteLine("time     lvl    xp     cash   rev/h  cost/h profit/h onTime  rep  fl%  dk%  clients offers");
            long totalTicks = (long)JsMath.Round(hours * HOUR * 30);
            long reportTicks = (long)JsMath.Round(reportEvery * HOUR * 30);
            long traceEvery = (long)JsMath.Round(HOUR * 5);
            for (int i = 0; i < totalTicks; i++)
            {
                if (net != null) net.Tick();
                else home.Tick();
                if (i % 60 == 0)
                {
                    if (net != null) net.DrainEffects();
                    else home.DrainEffects();
                }
                player.HandleEvents();
                if (business) WatchFees(St());
                if (St().progress.level > levelAt.Count)
                {
                    levelAt[St().progress.level] = St().time;
                    choiceAt.Add(St().time);
                    majorAt.Add(St().time);
                }
                if (firstPaid == null && St().progress.shipmentsCompleted > 0 && St().economy.revenueTotal > 0) firstPaid = St().time;
                if (i % 300 == 0 && St().time > HOUR) minCash = Math.Min(minCash, St().economy.cash);
                if (i % 300 == 0)
                {
                    // new things to decide: a card, an offer, an upgrade or the next size the cash now reaches
                    bool fresh = false;
                    bool offer = false;
                    foreach (var ev in St().events) if (seenEvents.Add(ev.id) && ev.options.Count > 1) fresh = true;
                    foreach (var o in St().contracts.offers) if (seenOffers.Add(o.id)) offer = true;
                    foreach (var def in Upgrades.UPGRADES)
                    {
                        int lvl = St().upgrades.Get(def.id);
                        string key = $"{def.id}:{lvl}";
                        if (affordable.Contains(key) || lvl >= def.maxLevel || !Sites.CanBuyUpgrade(St(), def.id) || St().progress.level < def.requiresLevel) continue;
                        if (St().economy.cash >= Upgrades.UpgradeCost(def, lvl))
                        {
                            affordable.Add(key);
                            fresh = true;
                        }
                    }
                    var grow = Warehouse.NextSize(St());
                    if (grow != null && !affordable.Contains($"size:{grow.name}") && string.IsNullOrEmpty(Warehouse.GrowBlocker(St(), St().progress.level, St().reputation)) && St().economy.cash >= grow.cost)
                    {
                        affordable.Add($"size:{grow.name}");
                        fresh = true;
                    }
                    if (fresh || offer) choiceAt.Add(St().time);
                    if (fresh) majorAt.Add(St().time);
                }
                player.CheckAfford();
                // expanding: open it as soon as the cash is there with a cushion for wages
                player.MaybeOpen(i);
                // a yard where nothing has finished for two game hours while a truck waited through them is stuck; two hours
                // with nothing to finish (a quiet night) are a quiet spell (ProgressWatch)
                if (i % 300 == 0)
                {
                    var seen = watch.Observe(St());
                    if (seen?.kind == WatchKind.quiet)
                    {
                        quietSpells++;
                        log.Add($"  {Format.ClockString(St().time)} d{St().day} quiet: nothing finished since {Format.ClockString(seen.since)} and no truck waited through it{(seen.trucks.Count > 0 ? $"; arrived since: {string.Join(", ", seen.trucks.Select(t => $"{t.id} {t.status}"))}" : "")}");
                    }
                    else if (seen?.kind == WatchKind.stuck && !stuckWarned)
                    {
                        stuckWarned = true;
                        log.Add($"  {Format.ClockString(St().time)} d{St().day} STUCK: nothing finished since {Format.ClockString(seen.since)} while trucks waited on site; waiting: {string.Join(", ", seen.trucks.Select(t => $"{t.id} {t.status}"))}");
                        foreach (var f in St().forklifts.ValuesInPlace)
                        {
                            var st = f.steps.At(f.stepIndex);
                            var bits = new List<string> { $"{f.id} {f.status} at ({Js.Fixed(f.x, 1)}, {Js.Fixed(f.z, 1)}) heading {Js.Fixed(f.heading, 2)} op={st?.op ?? "none"}" };
                            if (st is StepDrive drive)
                            {
                                int from = f.stepProgress == 0.5 ? 0 : (int)Math.Floor(f.stepProgress);
                                var next = new List<string>();
                                for (int k = from; k < Math.Min(3, drive.path.Count); k++) next.Add($"({Js.Fixed(drive.path[k].x, 1)},{Js.Fixed(drive.path[k].z, 1)})");
                                bits.Add($"next {string.Join(" ", next)}");
                            }
                            if (!string.IsNullOrEmpty(f.waitingFor)) bits.Add($"waitingFor={f.waitingFor}");
                            if (f.locks.Count > 0) bits.Add($"locks={string.Join("+", f.locks)}");
                            if (!string.IsNullOrEmpty(f.taskId)) bits.Add($"task={f.taskId}");
                            if (!string.IsNullOrEmpty(f.blockedBy)) bits.Add($"blockedBy={f.blockedBy} for {Js.Fixed(f.blockedFor, 0)}s");
                            if (f.junctions != null && f.junctions.Count > 0) bits.Add($"boxes={string.Join("+", f.junctions.Select(j => $"{j.box}:{j.cells}/{j.dir}"))}");
                            if (string.IsNullOrEmpty(f.driverId)) bits.Add("no driver");
                            if (f.brokenUntil > St().time) bits.Add("broken");
                            log.Add($"      {string.Join(" ", bits)}");
                        }
                    }
                }
                if (traceWin != null && i % traceEvery == 0)
                {
                    double at = St().day * 24 + Format.HourOf(St().time);
                    if (at >= traceWin[0] && at <= traceWin[1])
                    {
                        int n = NightTrace.Completions(St());
                        foreach (var l in NightTrace.Snapshot(St())) Console.WriteLine($"trace {l}");
                        Console.WriteLine($"trace   completions {n}{(n == traced.n ? $" (none since {Format.ClockString(traced.at)})" : "")}");
                        if (n != traced.n) traced = (n, St().time);
                    }
                }
                // the same player's rules at every open site
                player.Decide(i);
                if (i > 0 && i % reportTicks == 0)
                {
                    var e = St().economy;
                    var now = Totals();
                    double rev = (now.rev - lastRev) / reportEvery;
                    double cost = (now.cost - lastCost) / reportEvery;
                    var w = ContractSystem.WorkloadOf(St());
                    var row = new[]
                    {
                        $"{Format.ClockString(St().time)} d{St().day}".PadRight(8),
                        S(St().progress.level).PadLeft(3),
                        S(St().progress.xp).PadLeft(6),
                        S(JsMath.Round(e.cash)).PadLeft(8),
                        S(JsMath.Round(rev)).PadLeft(6),
                        S(JsMath.Round(cost)).PadLeft(6),
                        S(JsMath.Round((e.cash - lastCash) / reportEvery)).PadLeft(8),
                        $"{Js.Fixed(MetricsSystem.OnTimeRate(St()) * 100, 0)}%".PadLeft(6),
                        Js.Fixed(St().reputation, 0).PadLeft(4),
                        S(JsMath.Round(w.peakForklifts * 100)).PadLeft(4),
                        S(JsMath.Round(w.peakDocks * 100)).PadLeft(4),
                        S(St().contracts.active.Count).PadLeft(7),
                        S(St().contracts.offers.Count).PadLeft(6),
                    };
                    string late = string.Join(", ", (St().metrics.lateByCause ?? new Dictionary<DelayCause, int>()).ToList().Sorted((x, y) => y.Value - x.Value).Select(kv => $"{kv.Key} {kv.Value}"));
                    // what moved reputation today, biggest first
                    string rep = string.Join(", ", (St().metrics.repToday ?? new Dictionary<ReputationCause, double>()).ToList()
                        .Where(kv => Math.Abs(kv.Value) >= 0.05)
                        .ToList()
                        .Sorted((x, y) => Math.Abs(y.Value) - Math.Abs(x.Value))
                        .Select(kv => $"{kv.Key} {(kv.Value > 0 ? "+" : "")}{Js.Fixed(kv.Value, 1)}"));
                    if (business) Console.WriteLine(BusinessLine(Sims().Select(x => x.state).ToList(), St()));
                    Console.WriteLine($"{string.Join(" ", row)}  {(late.Length > 0 ? $"late today: {late}" : "")}  util fl {S(JsMath.Round(MetricsSystem.ForkliftUtilization(St()) * 100))}% dk {S(JsMath.Round(MetricsSystem.DockUtilization(St()) * 100))}%{(rep.Length > 0 ? $"  rep today: {rep}" : "")}");
                    foreach (var l in log) Console.WriteLine(l);
                    log.Clear();
                    lastCash = e.cash;
                    lastRev = now.rev;
                    lastCost = now.cost;
                }
                if (St().gameOver)
                {
                    Console.WriteLine("GAME OVER");
                    break;
                }
            }
            foreach (var l in log) Console.WriteLine(l);
            log.Clear();
            if (stuckWarned) Console.WriteLine("WARNING: the yard got stuck at least once (see STUCK above)");
            if (quietSpells > 0) Console.WriteLine($"quiet spells (two hours or more with nothing to finish and no truck waiting): {quietSpells}");
            string levels = string.Join(", ", levelAt.Select(kv => $"L{kv.Key} at {Js.Fixed(kv.Value / HOUR, 1)} h"));
            var past = St().contracts.past;
            int Outcome(ContractStatus k) => past.Count(c => c.status == k);
            Console.WriteLine($"levels: {levels}");
            // round 8: the board's months (Config/Board), each month's targets and whether they were met
            var board = net?.progress.board;
            if (board != null)
            {
                string Fig(double v) => Math.Abs(v) < 1 ? Js.Fixed(v, 3) : S(JsMath.Round(v));
                string Month(BoardResult r) => $"{League.MonthName(r.month)} {r.met}/{r.kinds.Count} ({string.Join(", ", r.kinds.Select((k, i) => $"{k}{(i < r.hits.Count && r.hits[i] ? "+" : "-")} {(i < r.values.Count ? Fig(r.values[i]) : "?")}/{(i < r.targets.Count ? Fig(r.targets[i]) : "?")}"))})";
                string now = board.current != null ? $"; in hand {League.MonthName(board.current.month)}: {string.Join(", ", board.current.targets.Select(t => $"{Board.Title(t)}{(t.met ? " (met)" : "")}"))}" : "";
                Console.WriteLine($"board: {board.months} months judged, {board.good} good, {board.met} targets met, ${S(board.paid)} and {S(board.xpPaid)} XP paid; {string.Join("; ", board.history.Select(Month))}{now}");
            }
            var days = St().economy.days;
            var firstProfit = days.FindFirst(d => d.revenue - d.costs - d.penalties > 0);
            string daysNet = string.Join(", ", days.Select(d => $"d{d.day} {S(JsMath.Round((d.revenue - d.costs - d.penalties) / 100) / 10)}k"));
            Console.WriteLine(
                $"first profitable day: {(firstProfit != null ? $"day {firstProfit.day} (net ${S(JsMath.Round(firstProfit.revenue - firstProfit.costs - firstProfit.penalties))})" : "none yet")}; " +
                $"days net: {(daysNet.Length > 0 ? daysNet : "none closed")}; " +
                $"{second.name} (${S(second.openCost)}, level {second.unlockLevel}, rep {S(second.minReputation)}) affordable: {(player.affordAt == null ? "not within the run" : $"at {Js.Fixed(player.affordAt.Value / HOUR, 1)} h")}");
            Console.WriteLine($"clients: {St().contracts.active.Count} active, signed {player.accepted}, renewed {player.renewed}; ended {Outcome(ContractStatus.ended)}, walked away {Outcome(ContractStatus.terminated)}, cancelled {Outcome(ContractStatus.cancelled)} (last {past.Count} past)");
            Console.WriteLine($"bought: {(player.bought.Count > 0 ? string.Join(", ", player.bought) : "nothing")}");
            {
                var e = St().economy;
                string At(double? t) => t == null ? "not within the run" : $"{Js.Fixed(t.Value / HOUR, 1)} h";
                // stretches without anything new to decide, longest first, and the share of the run spent 2+ game hours from the last
                double end = St().time;
                string Stretches(List<double> at, string label)
                {
                    var marks = at.Concat(new[] { end }).ToList();
                    marks.StableSort((x, y) => x - y);
                    var gaps = marks.Skip(1).Select((t, k) => (from: marks[k], len: t - marks[k])).ToList();
                    gaps.StableSort((x, y) => y.len - x.len);
                    double quiet = 0;
                    foreach (var g in gaps) quiet += Math.Max(0, g.len - 2 * HOUR);
                    return $"{label}: {at.Count} in {Js.Fixed(end / HOUR, 0)} h, longest stretches without one {string.Join(", ", gaps.Take(3).Select(g => $"{Js.Fixed(g.len / HOUR, 1)} h from {Js.Fixed(g.from / HOUR, 1)} h"))}, time 2+ h after the last {Js.Fixed((quiet / end) * 100, 0)}%";
                }
                Console.WriteLine($"first paid delivery: {At(firstPaid)}; first contract signed: {At(player.firstContract)}; revenue ${S(JsMath.Round(e.revenueTotal))}, costs ${S(JsMath.Round(e.costsTotal))} (wages included), penalties ${S(JsMath.Round(e.penaltiesTotal))}");
                if (net != null)
                {
                    var t = Totals();
                    var each = Sims().Select(x => $"{x.state.siteId} ${S(JsMath.Round(x.state.economy.revenueTotal))} revenue, on-time {Js.Fixed(MetricsSystem.OnTimeRate(x.state) * 100, 0)}%");
                    Console.WriteLine($"network: {second.name} opened {At(player.openedAt)}; all sites: revenue ${S(JsMath.Round(t.rev))}, costs and penalties ${S(JsMath.Round(t.cost))}; {string.Join("; ", each)}");
                }
                Console.WriteLine(Stretches(choiceAt, "new choices (offers included)"));
                Console.WriteLine(Stretches(majorAt, "new choices besides offers (cards, levels, upgrades or a size in reach)"));
            }
            Console.WriteLine($"final: cash ${S(JsMath.Round(St().economy.cash))}, reputation {Js.Fixed(St().reputation, 1)}, on-time {Js.Fixed(MetricsSystem.OnTimeRate(St()) * 100, 1)}%");
            if (business) BusinessReport(Sims().Select(x => x.state).ToList(), St());
            {
                var t = Totals();
                var e = home.state.economy;
                var levelsJ = new JObject();
                foreach (var kv in levelAt) levelsJ[S(kv.Key)] = JsMath.Round((kv.Value / HOUR) * 10) / 10;
                var summary = new JObject
                {
                    ["seed"] = seed,
                    ["policy"] = hybrid ? "hybrid" : expand ? "expand" : saveForSite ? "save" : net != null ? "grow network" : "grow",
                    ["hours"] = hours,
                    ["levels"] = levelsJ,
                    ["secondSite"] = new JObject
                    {
                        ["affordableAt"] = player.affordAt == null ? JValue.CreateNull() : JsMath.Round((player.affordAt.Value / HOUR) * 10) / 10,
                        ["openedAt"] = player.openedAt == null ? JValue.CreateNull() : JsMath.Round((player.openedAt.Value / HOUR) * 10) / 10,
                    },
                    ["revenue"] = JsMath.Round(t.rev),
                    ["costsAndPenalties"] = JsMath.Round(t.cost),
                    ["net"] = JsMath.Round(t.rev - t.cost),
                    ["firstSite"] = new JObject { ["revenue"] = JsMath.Round(e.revenueTotal), ["costs"] = JsMath.Round(e.costsTotal), ["penalties"] = JsMath.Round(e.penaltiesTotal) },
                    ["capitalSpent"] = JsMath.Round(player.capitalSpent),
                    ["minCash"] = Js.Finite(minCash) ? JsMath.Round(minCash) : JValue.CreateNull(),
                    ["cash"] = JsMath.Round(St().economy.cash),
                    ["reputation"] = JsMath.Round(St().reputation * 10) / 10,
                    ["onTimePct"] = JsMath.Round(MetricsSystem.OnTimeRate(St()) * 1000) / 10,
                    ["stuck"] = stuckWarned,
                    ["quietSpells"] = quietSpells,
                    ["gameOver"] = St().gameOver,
                };
                Console.WriteLine($"summary-json: {JsJson.Stringify(summary)}");
            }
            if (saveOut != null)
            {
                var others = Sims().Filter(x => x != home).Map(x => x.state);
                File.WriteAllText(saveOut, JsJson.Stringify(JsJson.From(SaveSystem.MakeSaveFile(home.state, Meter.DefaultSettings(), others))));
                Console.WriteLine($"saved the career to {saveOut}");
            }
            Console.WriteLine($"done in {Js.Fixed(t0.Elapsed.TotalSeconds, 0)}s real");
            return 0;
        }

        /// <summary>One-off fees by kind over the run (the ledger's fee lines as they arrive), for the --business report.</summary>
        static readonly Dictionary<string, double> fees = new Dictionary<string, double>();
        static LedgerEntry lastSeen;

        static void WatchFees(GameState s)
        {
            var l = s.economy.ledger;
            int i = l.Count - 1;
            while (i >= 0 && !ReferenceEquals(l[i], lastSeen)) i--;
            for (int k = i + 1; k < l.Count; k++)
            {
                var x = l[k];
                if (x.kind != LedgerKind.fee && x.kind != LedgerKind.cost) continue;
                string key = $"{x.kind} {x.label.Split(':')[0].Split(' ')[0]}";
                fees[key] = fees.Get(key) - x.amount;
            }
            if (l.Count > 0) lastSeen = l[l.Count - 1];
        }

        /// <summary>The real books at a report: debtors (overdue), the bank's limit, vacancies and people leaving.</summary>
        static string BusinessLine(List<GameState> states, GameState lead)
        {
            var b = lead.progress.business;
            double owed = 0, overdue = BusinessViews.Overdue(b, lead.time);
            foreach (var x in b.invoices) if (BusinessViews.Owing(x)) owed += Math.Max(0, x.Net);
            int vacancies = 0, leaving = 0, agency = 0;
            foreach (var s in states)
            {
                vacancies += s.staffing.vacancies?.Count ?? 0;
                foreach (var m in s.staff.ValuesInPlace)
                {
                    if (m.leavesAt != null) leaving++;
                    if (m.agency == true && !m.dismissed) agency++;
                }
            }
            return $"  books: debtors ${S(JsMath.Round(owed))} (overdue ${S(JsMath.Round(overdue))}), bank limit ${S(JsMath.Round(Helpers.CreditLimit(lead)))}, vacancies {vacancies}, agency {agency}, resigned {leaving}, pay x{Js.Fixed(b.wageIndex, 3)} prices x{Js.Fixed(b.priceIndex, 3)}";
        }

        /// <summary>Every month's profit and loss account, and the clients' troubles.</summary>
        static void BusinessReport(List<GameState> states, GameState lead)
        {
            var b = lead.progress.business;
            int now = League.MonthOf(lead.day);
            foreach (var m in b.months)
            {
                var v = BusinessViews.Month(states, b, m.month, m.month == now);
                Console.WriteLine($"month {v.title} ({v.progress}): revenue ${S(JsMath.Round(v.revenue))}, EBITDA ${S(JsMath.Round(v.ebitda))}, operating profit ${S(JsMath.Round(v.profit))} ({(v.margin != null ? S(v.margin.Value) + "%" : "-")}), pallets {v.pallets}");
                foreach (var l in v.lines)
                    if (l.row != PnlRow.head && l.amount != 0) Console.WriteLine($"    {l.label.PadRight(46)} {l.value.PadLeft(10)}{(l.share != null ? "  " + l.share : "")}");
            }
            if (b.clients != null)
                foreach (var kv in b.clients) Console.WriteLine($"client trouble: {kv.Key} trouble at {(kv.Value.troubleAt != null ? Format.ClockString(kv.Value.troubleAt.Value) + " d" + Format.DayOf(kv.Value.troubleAt.Value) : "-")}, failed {(kv.Value.failedAt != null ? "d" + Format.DayOf(kv.Value.failedAt.Value) : "-")}, owed ${S(kv.Value.owed ?? 0)}");
            var acc = BusinessViews.Accounts(states, lead.progress, lead);
            foreach (var r in acc.margins) Console.WriteLine($"client margin: {r.client.PadRight(24)} billed ${S(r.billed)} credits ${S(r.credits)} costs ${S(r.costs)} margin ${S(r.margin)} ({(r.share != null ? S(r.share.Value) + "%" : "-")}) pallets {r.pallets}");
            foreach (var k in acc.kpis) Console.WriteLine($"kpi: {k.label}: {k.value}");
            foreach (var kv in fees.OrderByDescending(kv => kv.Value)) Console.WriteLine($"ledger {kv.Key}: ${S(JsMath.Round(kv.Value))}");
        }
    }
}
