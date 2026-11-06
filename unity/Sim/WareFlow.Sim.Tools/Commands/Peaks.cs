using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.UiModel;

namespace WareFlow.Sim.Tools
{
    /// <summary>
    /// The multi-day regression suite (the original scripts/peaks.ts): the evening dock peaks of a grown site, over
    /// several game days, played by the career check's player and measured by the Meter (reputation by day and cause,
    /// late shipments, dock occupancy and dwell, job waits, feasible starvation, and the safety nets: invariants, orphaned
    /// jobs, economy faults, save/reload fidelity). Scenarios (PeakScenarios): grow (12 seeds), grow-reload, grown,
    /// regional4 and regional10 (6 each), 36 runs in all.
    ///
    ///   peaks [scenarios=all] [--seeds=N] [--hours=H] [--par=8] [--json=&lt;file&gt;] [--baseline=&lt;file&gt;]
    ///         [--baseline-out=&lt;file&gt; --label=&lt;text&gt;] [--reintroduce=v1.10-admission] [--player=...]
    ///   peaks replay &lt;scenario&gt; &lt;seed&gt; [--hours=H] [--save=&lt;file&gt;] [--trucks=1] [--moves=1] [--classic=1]
    ///   peaks save &lt;scenario&gt; &lt;seed&gt; &lt;day&gt; &lt;hour&gt; &lt;file&gt; [--busy=N]
    ///
    /// With `--baseline` (tests/fixtures/peaks/baseline-hub.json for the parcel hub), the gates are judged against that
    /// file's medians and counts and the run fails (exit 1) if one is not met. Runs go to parallel child processes of
    /// this program (`--one=&lt;scenario&gt;:&lt;seed&gt;`), as the original spawns itself.
    /// </summary>
    public static class Peaks
    {
        /// <summary>A reputation collapse: the run ends below `below`, or some day's lowest is under `dayBelow`.</summary>
        public static class COLLAPSE
        {
            public const double below = 50;
            public const double dayBelow = 40;
        }

        /// <summary>Release gates against a baseline run of the same scenarios and seeds (see the original).</summary>
        public static class GATES
        {
            public const double points = 3;
            public const double share = 0.05;
        }

        /// <summary>With --player=appointments: game minutes between the player's looks at the Dock schedule.</summary>
        public const int APPOINTMENT_EVERY = 5;

        const double MIN = Balance.SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MIN;
        static readonly int TICKS_PER_SEC = (int)JsMath.Round(1 / Balance.TICK);

        static Args A = new Args(new string[0]);

        static string Flag(string name) => A.Flag(name);

        static string Clock(double t) => Format.ClockString(t);

        static string S(double x) => Js.S(x);

        // -------------------------------------------------------------------------------------------------------------
        // Measuring one run

        public sealed class Final
        {
            public double reputation, onTimePct, revenue, costs, penalties, net;
            public int shipments, late;
            public double cash, minCash;
        }

        public sealed class Drop2
        {
            public double drop;
            public string at;
        }

        public sealed class Drop6
        {
            public double drop;
            public string at;
            public double from;
        }

        public sealed class RepFigures
        {
            public double min;
            public Dictionary<string, double> dayMins;
            public Drop2 worst2h;
            public Drop6 worst6h;
            public bool collapsed;
            public Dictionary<ReputationCause, double> lostByCause;
        }

        public sealed class JobFigures
        {
            public double waitingP95, waitingMax, heldToStartP95, heldToStartMax, ownDoorP95, ownDoorMax;
            public int starved30, ownDoorStarved30;
            public List<string> starvedExamples;
        }

        public sealed class Counted
        {
            public int count;
            public List<string> examples;
        }

        public sealed class Appointments
        {
            public int moves, free, charged;
            public double fees;
            public int skipped, plans;
        }

        public sealed class MaintenanceFigures
        {
            public int breakdowns, services;
            public double fees;
            public int caught;
            public double predicted;
            public int callOuts;
        }

        public sealed class ReloadFigures
        {
            public string at;
            public bool identical;
            public string firstDifference;
        }

        public sealed class RunResult
        {
            public string scenario;
            public int seed;
            public double hours;
            public string reintroduced;
            public List<string> staged;
            public Final final;
            public RepFigures rep;
            public Dictionary<string, Dictionary<DelayCause, int>> lateByDay;
            public Dictionary<DelayCause, int> lateTotal;
            public DockFigures docks;
            public JobFigures jobs;
            public Counted invariants;
            public Counted orphans;
            public Counted economy;
            public Appointments appointments;
            public MaintenanceFigures maintenance;
            public ReloadFigures reload;
            public double secs;
        }

        static Run CloneRun(Run run)
        {
            var loaded = SaveSystem.RestoreSave(JsJson.Parse(JsJson.Stringify(Meter.SaveJson(run.net))));
            if (loaded == null) throw new InvalidOperationException("the save did not load");
            var states = new List<GameState> { loaded.state };
            states.AddRange(loaded.others);
            var net = new Network(states, loaded.selectedSite);
            var home = net.Active;
            var player = new CareerPlayer(run.player.opts, home, net) { affordAt = run.player.affordAt, openedAt = run.player.openedAt, useForecast = run.player.useForecast };
            return new Run { net = net, home = home, player = player };
        }

        /// <summary>Is this the moment to save in an evening peak (from day 3): a pallet aboard a forklift, a truck being unloaded and (strict) a job held by a lane?</summary>
        static bool ReloadMoment(GameState s, bool strict)
        {
            double h = Format.HourOf(s.time);
            if (s.day < 3 || h < 17 || h >= 23) return false;
            // (deliveries ride the conveyors at most doors, so an unload is a truck being emptied, not a forklift job)
            bool aboard = s.forklifts.Some(f => !string.IsNullOrEmpty(f.carried)) && s.trucks.Some(t => t.status == TruckStatus.unloading);
            return aboard && (!strict || s.tasks.Some(t => t.status == TaskStatus.pending && !string.IsNullOrEmpty(t.heldBy)));
        }

        static readonly Regex MOVED = new Regex(@"Moved (\d+)", RegexOptions.CultureInvariant);

        public static RunResult RunOne(Scenario sc, int seed, double hours, Action<Run, Meter> trace = null)
        {
            var t0 = Stopwatch.StartNew();
            var run = sc.build(seed);
            // an experiment, not a gate: --classic=1 plays a new career in the classic building (the parcel hub's A/B)
            if (!string.IsNullOrEmpty(Flag("classic")) && run.home.state.building?.hub == true) InitialState.ToClassicUnit(run.home.state);
            // an experiment, not a gate: the player judges offers by the capacity forecast instead of the 1.12 estimate
            if (Flag("player") == "forecast") run.player.useForecast = true;
            var m = new Meter();
            var staged = new List<string>();
            var stage = sc.stager?.Invoke();
            Run twin = null;
            string reloadAt = null;
            string twinDiff = null;
            long ticks = (long)JsMath.Round(hours * HOUR * TICKS_PER_SEC);
            // an experiment, not a gate: the player spreads booked arrivals in the Dock schedule (free changes only, or paid too)
            string appt = Flag("player") == "appointments" ? "free" : Flag("player") == "appointments-paid" ? "paid" : null;
            var tally = new Appointments();
            // an experiment, not a gate: the player books every forklift's service for the night before its cover runs out
            bool maint = Flag("player") == "maintenance";
            // an experiment, not a gate: the player agrees off-peak deliveries with every client (from the next midnight)
            bool offPeak = Flag("player") == "offpeak";
            // experiments, not gates: the player follows the service advice, or does the opposite of it
            string advised = Flag("player") == "service-advice" ? "advise" : Flag("player") == "service-weigh" ? "weigh" : null;
            bool poorService = Flag("player") == "service-poor";
            // an experiment, not a gate: with --callouts=pay the player pays the call-out for every forklift breakdown
            bool payCallOuts = Flag("callouts") == "pay";
            var mt = new MaintenanceFigures();
            void CallOut(Run r)
            {
                foreach (var sim in r.player.Sims())
                {
                    var events = sim.state.events;
                    for (int k = 0; k < events.Count; k++)
                    {
                        var ev = events[k];
                        if (!ev.resolved && ev.kind == EventKind.forkliftBreakdown && r.player.CommandsFor(sim).ResolveEvent(ev.id, "repair").ok && r == run) mt.callOuts++;
                    }
                }
            }
            // experiments, not gates: the player asks for off-peak deliveries as the off-peak advice says, or asks the
            // client costing the most a day whatever the advice (a deliberately poor choice)
            string offAdvice = Flag("player") == "offpeak-advice" ? "advice" : Flag("player") == "offpeak-poor" ? "poor" : null;
            void FollowOffPeak(Run r)
            {
                foreach (var sim in r.player.Sims())
                {
                    var s = sim.state;
                    double h = Format.HourOf(s.time);
                    if (h < 23 || h >= 23.2) continue;
                    if (s.contracts.active.Some(c => c.offPeakChange != null)) continue;
                    var a = OffPeakViews.Advice(s);
                    string pick = offAdvice == "advice"
                        ? a.best.At(0)
                        : a.cards.Filter(k => k.status == OffPeakStatus.any).Sorted((x, y) => y.costPerDay - x.costPerDay).At(0)?.contractId;
                    if (!string.IsNullOrEmpty(pick)) r.player.CommandsFor(sim).SetContractOffPeak(pick, true);
                }
            }
            // the hour the player looks at the advice from (21: before the night rate starts at 22:00; 0: after midnight)
            double lookFrom = Args.NumberOrMissing(Flag("service-hour"), 21);
            void FollowAdvice(Run r)
            {
                foreach (var sim in r.player.Sims())
                {
                    var s = sim.state;
                    double h = Format.HourOf(s.time);
                    if (lookFrom >= 12 ? h < lookFrom : h < lookFrom || h >= lookFrom + 2) continue;
                    var a = ServiceAdviceViews.ServiceAdvice(s);
                    if (a.verdict == ServiceVerdict.none || (a.verdict == ServiceVerdict.weigh && advised != "weigh")) continue;
                    foreach (var p in a.picks)
                        if (p.night <= s.time + 4 * HOUR && r.player.CommandsFor(sim).ForkliftService(p.id, true).ok && r == run) mt.predicted += p.caught;
                }
            }
            void ServiceBusiest(Run r)
            {
                foreach (var sim in r.player.Sims())
                {
                    var s = sim.state;
                    double h = Format.HourOf(s.time);
                    if (h < 10 || h >= 10.05) continue;
                    var free = s.forklifts.Values.Filter(f => string.IsNullOrEmpty(Maintenance.ServiceBlock(s, f)));
                    free.StableSort((a, b) => b.busyTime - a.busyTime);
                    var busiest = free.At(0);
                    if (busiest != null) r.player.CommandsFor(sim).ForkliftService(busiest.id, false);
                }
            }
            void ServiceFleet(Run r)
            {
                foreach (var sim in r.player.Sims())
                {
                    var s = sim.state;
                    if (Format.HourOf(s.time) < 21) continue;
                    foreach (var f in s.forklifts.Values)
                    {
                        double left = f.servicedAt == null ? -1 : f.servicedAt.Value + SERVICE.coverHours * HOUR - s.time;
                        if (f.serviceAt == null && left < 12 * HOUR) r.player.CommandsFor(sim).ForkliftService(f.id, true);
                    }
                }
            }
            var seenEvents = new HashSet<string>();
            var seenLog = new HashSet<string>();
            void CountMaintenance()
            {
                foreach (var sim in run.player.Sims())
                {
                    var s = sim.state;
                    foreach (var ev in s.events)
                        if (ev.kind == EventKind.forkliftBreakdown && seenEvents.Add($"{s.siteId}:{ev.id}")) mt.breakdowns++;
                    if (s.maintenance?.log == null) continue;
                    foreach (var e in s.maintenance.log)
                    {
                        string key = $"{s.siteId}:{S(e.at)}:{e.forkliftId}:{e.kind}";
                        if (!seenLog.Add(key)) continue;
                        if (e.kind == MaintenanceKind.caught) mt.caught++;
                        if (e.kind == MaintenanceKind.serviced)
                        {
                            mt.services++;
                            mt.fees += e.cost;
                        }
                    }
                }
            }
            void Spread(Run r, bool count)
            {
                foreach (var sim in r.player.Sims())
                {
                    // --planner=strict: an experiment on a more careful planner (a move must save twice as much, a later one wait longer)
                    bool strict = Flag("planner") == "strict";
                    var plan = strict ? DoorTimeline.PlanSpread(sim.state, appt == "paid", 10, 15) : DoorTimeline.PlanSpread(sim.state, appt == "paid");
                    if (plan.moves.Count == 0) continue;
                    double before = sim.state.economy.feesTotal;
                    var res = r.player.CommandsFor(sim).ApplyArrivalPlan(plan.moves, appt == "paid");
                    r.net.Spread(sim.state);
                    if (!count) continue;
                    tally.plans++;
                    int moved = 0;
                    if (res.ok)
                    {
                        var mm = MOVED.Match(res.message ?? "");
                        moved = mm.Success ? int.Parse(mm.Groups[1].Value) : 0;
                    }
                    tally.moves += moved;
                    tally.skipped += plan.moves.Count - moved;
                    double fees = sim.state.economy.feesTotal - before;
                    tally.fees += fees;
                    tally.charged += (int)JsMath.Round(fees / APPOINTMENTS.fee);
                    tally.free += moved - (int)JsMath.Round(fees / APPOINTMENTS.fee);
                }
            }
            void Step(Run r, int i)
            {
                if (appt != null && i % (APPOINTMENT_EVERY * (int)MIN * TICKS_PER_SEC) == 0) Spread(r, r == run);
                if (maint && i % TICKS_PER_SEC == 0) ServiceFleet(r);
                if (advised != null && i % (10 * (int)MIN * TICKS_PER_SEC) == 0) FollowAdvice(r);
                if (poorService && i % TICKS_PER_SEC == 0) ServiceBusiest(r);
                if (offAdvice != null && i % (5 * (int)MIN * TICKS_PER_SEC) == 0) FollowOffPeak(r);
                if (offPeak && i % (60 * TICKS_PER_SEC) == 0)
                    foreach (var sim in r.player.Sims())
                        foreach (var c in sim.state.contracts.active.Values)
                            if (c.status == ContractStatus.active && c.terms.inPerDay > 0 && c.terms.offPeak != true && c.offPeakChange == null) r.player.CommandsFor(sim).SetContractOffPeak(c.id, true);
                r.net.Tick();
                if (i % 60 == 0) r.net.DrainEffects();
                // before the player's own handling lets the decision lapse to its default (waiting it out)
                if (payCallOuts) CallOut(r);
                r.player.HandleEvents();
                r.player.CheckAfford();
                r.player.MaybeOpen(i);
                r.player.Decide(i);
            }
            for (int i = 0; i < ticks; i++)
            {
                if (i % TICKS_PER_SEC == 0 && stage != null) stage(run, staged);
                Step(run, i);
                if (twin != null)
                {
                    Step(twin, i);
                    // compare every game hour; the first difference is kept
                    if (twinDiff == null && i % ((int)HOUR * TICKS_PER_SEC) == 0)
                    {
                        string a = Meter.Digest(run.net), b = Meter.Digest(twin.net);
                        if (a != b) twinDiff = $"d{run.home.state.day} {Clock(run.home.state.time)} {Meter.FirstDiff(JsJson.Parse(a), JsJson.Parse(b))}";
                    }
                }
                if (i % TICKS_PER_SEC == 0)
                {
                    CountMaintenance();
                    m.Second(run.home, run.player.Sims());
                    trace?.Invoke(run, m);
                    // the first evening from day 3 with a job held by a lane as well; from day 5, any evening moment with a
                    // pallet aboard during an unload (a small site seldom holds a job back)
                    if (sc.reload && twin == null && ReloadMoment(run.home.state, run.home.state.day < 5))
                    {
                        twin = CloneRun(run);
                        reloadAt = $"d{run.home.state.day} {Clock(run.home.state.time)}{(run.home.state.tasks.Some(t => t.status == TaskStatus.pending && !string.IsNullOrEmpty(t.heldBy)) ? " (a job held by a lane)" : "")}";
                    }
                }
                if (run.net.GameOver) break;
            }
            if (twin != null && twinDiff == null)
            {
                string a = Meter.Digest(run.net), b = Meter.Digest(twin.net);
                if (a != b) twinDiff = $"end {Meter.FirstDiff(JsJson.Parse(a), JsJson.Parse(b))}";
            }
            var sims = run.player.Sims();
            double rev = 0, cost = 0, pen = 0;
            foreach (var x in sims)
            {
                rev += x.state.economy.revenueTotal;
                cost += x.state.economy.costsTotal;
                pen += x.state.economy.penaltiesTotal;
            }
            var home = run.home.state;
            var lateTotal = new Dictionary<DelayCause, int>();
            foreach (var day in m.lateByDay.Values) foreach (var kv in day) lateTotal[kv.Key] = lateTotal.Get(kv.Key) + kv.Value;
            var lostByCause = new Dictionary<ReputationCause, double>();
            foreach (var day in m.repByDay.Values) foreach (var kv in day) if (kv.Value < 0) lostByCause[kv.Key] = Meter.R1(lostByCause.Get(kv.Key) + kv.Value);
            var worst6h = Meter.WorstDrop(m.rep, 6 * HOUR);
            var worst2h = Meter.WorstDrop(m.rep, 2 * HOUR);
            int late = 0;
            foreach (var x in sims) foreach (var d in x.state.economy.days) late += d.late;
            foreach (var x in sims) late += x.state.metrics.lateToday;
            double repMin = home.reputation;
            foreach (var x in m.rep) repMin = Math.Min(repMin, x.v);
            var dayMins = new Dictionary<string, double>();
            foreach (var kv in m.dayMins) dayMins[kv.Key] = Meter.R1(kv.Value);
            return new RunResult
            {
                scenario = sc.name,
                seed = seed,
                hours = hours,
                reintroduced = TaskSystem.ADMISSION_ownDoorRule ? null : "v1.10-admission",
                staged = staged.Take(12).ToList(),
                final = new Final
                {
                    reputation = Meter.R1(home.reputation),
                    onTimePct = Meter.R1(MetricsSystem.OnTimeRate(home) * 100),
                    revenue = JsMath.Round(rev),
                    costs = JsMath.Round(cost),
                    penalties = JsMath.Round(pen),
                    net = JsMath.Round(rev - cost - pen),
                    shipments = home.progress.shipmentsCompleted,
                    late = late,
                    cash = JsMath.Round(home.economy.cash),
                    minCash = Js.Finite(m.minCash) ? JsMath.Round(m.minCash) : 0,
                },
                rep = new RepFigures
                {
                    min = Meter.R1(repMin),
                    dayMins = dayMins,
                    worst2h = new Drop2 { drop = worst2h.drop, at = worst2h.at },
                    worst6h = new Drop6 { drop = worst6h.drop, at = worst6h.at, from = worst6h.from },
                    collapsed = home.reputation < COLLAPSE.below || m.dayMins.Values.Any(v => v < COLLAPSE.dayBelow),
                    lostByCause = lostByCause,
                },
                lateByDay = m.lateByDay,
                lateTotal = lateTotal,
                docks = m.Docks(),
                jobs = new JobFigures
                {
                    waitingP95 = Meter.R1(Meter.Pct(m.waiting, 95)),
                    waitingMax = Meter.R1(Meter.Max0(m.waiting)),
                    heldToStartP95 = Meter.R1(Meter.Pct(m.heldToStart, 95)),
                    heldToStartMax = Meter.R1(Meter.Max0(m.heldToStart)),
                    ownDoorP95 = Meter.R1(Meter.Pct(m.ownDoorWait, 95)),
                    ownDoorMax = Meter.R1(Meter.Max0(m.ownDoorWait)),
                    starved30 = m.starved30,
                    ownDoorStarved30 = m.ownDoorStarved30,
                    starvedExamples = m.starvedExamples,
                },
                invariants = new Counted { count = m.invariantCount, examples = m.invariants },
                orphans = new Counted { count = m.orphanCount, examples = m.orphanExamples },
                economy = new Counted { count = m.economyCount, examples = m.economyExamples },
                appointments = appt != null ? tally : null,
                maintenance = mt,
                reload = sc.reload ? new ReloadFigures { at = reloadAt ?? "never (no such moment found)", identical = reloadAt != null && twinDiff == null, firstDifference = reloadAt != null ? twinDiff : "not reloaded" } : null,
                secs = JsMath.Round(t0.Elapsed.TotalMilliseconds / 1000),
            };
        }

        // -------------------------------------------------------------------------------------------------------------
        // The suite: runs in parallel child processes, a table, and the gates

        public sealed class Summary
        {
            public string scenario;
            public int runs;
            public int collapsed;
            public double repMedian, repMin, onTimeMedian, revenueMedian, shipmentsMedian, netMedian, penaltiesMedian, worst6hMedian, dwellP95Median, occupiedMedian, ownDoorP95Median;
            public int starved30, ownDoorStarved30, invariants, orphans, economy, reloadDifferent;
            /// <summary>Reputation lost per run on average, by cause (biggest first).</summary>
            public Dictionary<string, double> repLost;
        }

        static double Median(IEnumerable<double> xs0)
        {
            var a = xs0.ToList();
            if (a.Count == 0) return 0;
            a.StableSort((x, y) => x - y);
            int k = a.Count / 2;
            return a.Count % 2 == 1 ? a[k] : Meter.R1((a[k - 1] + a[k]) / 2);
        }

        public static List<Summary> Summarise(List<RunResult> results)
        {
            var names = new List<string>();
            foreach (var r in results) if (!names.Contains(r.scenario)) names.Add(r.scenario);
            return names.ConvertAll(scenario =>
            {
                var rs = results.Where(r => r.scenario == scenario).ToList();
                var lost = new Dictionary<string, double>();
                foreach (var r in rs) foreach (var kv in r.rep.lostByCause) lost[kv.Key.ToString()] = lost.Get(kv.Key.ToString()) + kv.Value / rs.Count;
                var sortedLost = lost.ToList().Sorted((a, b) => a.Value - b.Value);
                var repLost = new Dictionary<string, double>();
                foreach (var kv in sortedLost) repLost[kv.Key] = Meter.R1(kv.Value);
                return new Summary
                {
                    scenario = scenario,
                    runs = rs.Count,
                    collapsed = rs.Count(r => r.rep.collapsed),
                    repMedian = Median(rs.Select(r => r.final.reputation)),
                    repMin = Js.Min(rs.Select(r => r.final.reputation)),
                    onTimeMedian = Median(rs.Select(r => r.final.onTimePct)),
                    revenueMedian = Median(rs.Select(r => r.final.revenue)),
                    shipmentsMedian = Median(rs.Select(r => (double)r.final.shipments)),
                    netMedian = Median(rs.Select(r => r.final.net)),
                    penaltiesMedian = Median(rs.Select(r => r.final.penalties)),
                    worst6hMedian = Median(rs.Select(r => r.rep.worst6h.drop)),
                    dwellP95Median = Median(rs.Select(r => r.docks.dwellP95)),
                    occupiedMedian = Median(rs.Select(r => r.docks.occupiedPct)),
                    ownDoorP95Median = Median(rs.Select(r => r.jobs.ownDoorP95)),
                    starved30 = rs.ISum(r => r.jobs.starved30),
                    ownDoorStarved30 = rs.ISum(r => r.jobs.ownDoorStarved30),
                    invariants = rs.ISum(r => r.invariants.count),
                    orphans = rs.ISum(r => r.orphans.count),
                    economy = rs.ISum(r => r.economy.count),
                    reloadDifferent = rs.Count(r => r.reload != null && !r.reload.identical),
                    repLost = repLost,
                };
            });
        }

        /// <summary>The gates for one scenario against its baseline: the failures, as readable lines.</summary>
        public static List<string> GateFailures(Summary now, Summary bas)
        {
            var o = new List<string>();
            string s = now.scenario;
            if (now.invariants != 0) o.Add($"{s}: {now.invariants} invariant violations");
            if (now.orphans != 0) o.Add($"{s}: {now.orphans} orphaned jobs");
            if (now.economy != 0) o.Add($"{s}: {now.economy} economy faults");
            if (now.reloadDifferent != 0) o.Add($"{s}: {now.reloadDifferent} reloaded runs ended differently");
            if (bas == null) return o;
            if (now.collapsed > bas.collapsed) o.Add($"{s}: {now.collapsed} of {now.runs} runs collapsed (baseline {bas.collapsed})");
            if (now.ownDoorStarved30 > bas.ownDoorStarved30) o.Add($"{s}: {now.ownDoorStarved30} own-door jobs startable but waiting 30+ game min (baseline {bas.ownDoorStarved30})");
            if (now.repMedian < bas.repMedian - GATES.points) o.Add($"{s}: median reputation {S(now.repMedian)} (baseline {S(bas.repMedian)})");
            if (now.onTimeMedian < bas.onTimeMedian - GATES.points) o.Add($"{s}: median on time {S(now.onTimeMedian)}% (baseline {S(bas.onTimeMedian)}%)");
            if (now.revenueMedian < bas.revenueMedian * (1 - GATES.share)) o.Add($"{s}: median revenue ${S(now.revenueMedian)} (baseline ${S(bas.revenueMedian)})");
            if (now.shipmentsMedian < bas.shipmentsMedian * (1 - GATES.share)) o.Add($"{s}: median shipments {S(now.shipmentsMedian)} (baseline {S(bas.shipmentsMedian)})");
            if (now.dwellP95Median > bas.dwellP95Median * (1 + GATES.share)) o.Add($"{s}: median dock dwell p95 {S(now.dwellP95Median)} game min (baseline {S(bas.dwellP95Median)})");
            return o;
        }

        static string Table(List<Summary> sums, List<Summary> bas)
        {
            var cols = new (string name, Func<Summary, string> f)[]
            {
                ("runs", x => S(x.runs)),
                ("collapsed", x => S(x.collapsed)),
                ("rep median (min)", x => $"{S(x.repMedian)} ({S(x.repMin)})"),
                ("worst 6 h fall (median)", x => S(x.worst6hMedian)),
                ("on time %", x => S(x.onTimeMedian)),
                ("revenue $", x => S(x.revenueMedian)),
                ("penalties $", x => S(x.penaltiesMedian)),
                ("shipments", x => S(x.shipmentsMedian)),
                ("door occupied %", x => S(x.occupiedMedian)),
                ("dwell p95 (gm)", x => S(x.dwellP95Median)),
                ("own-door wait p95 (gm)", x => S(x.ownDoorP95Median)),
                ("starved 30 (own door)", x => $"{x.starved30} ({x.ownDoorStarved30})"),
                ("invariants / orphans / economy", x => $"{x.invariants} / {x.orphans} / {x.economy}"),
                ("reload differs", x => S(x.reloadDifferent)),
                ("rep lost a run, by cause", x => string.Join(", ", x.repLost.Take(3).Select(kv => $"{kv.Key} {S(kv.Value)}"))),
            };
            var lines = new List<string>
            {
                $"| scenario | {string.Join(" | ", cols.Select(c => c.name))} |",
                $"| --- | {string.Join(" | ", cols.Select(_ => "---:"))} |",
            };
            foreach (var x in sums)
            {
                var b = bas?.FindFirst(y => y.scenario == x.scenario);
                lines.Add($"| {x.scenario} | {string.Join(" | ", cols.Select(c => b != null && c.f(b) != c.f(x) ? $"{c.f(b)} → {c.f(x)}" : c.f(x)))} |");
            }
            return string.Join("\n", lines);
        }

        static readonly JsonSerializer serializer = JsonSerializer.Create(Json.Settings);

        static JObject GatesJson() => new JObject
        {
            ["COLLAPSE"] = new JObject { ["below"] = COLLAPSE.below, ["dayBelow"] = COLLAPSE.dayBelow },
            ["GATES"] = new JObject { ["points"] = GATES.points, ["share"] = GATES.share },
        };

        static int Suite(Args a)
        {
            var want = a.Pos(0) != null && a.Pos(0) != "all" ? a.Pos(0).Split(',').ToList() : PeakScenarios.Names();
            int? nSeeds = a.Flag("seeds") != null ? (int)Args.Number(a.Flag("seeds")) : (int?)null;
            int par = (int)Args.NumberOrMissing(a.Flag("par"), 8);
            var jobs = new List<(string sc, int seed)>();
            foreach (var name in want)
            {
                var sc = PeakScenarios.Find(name);
                if (sc == null) throw new ArgumentException($"no scenario {name} ({string.Join(", ", PeakScenarios.Names())})");
                var seeds = nSeeds != null ? (nSeeds.Value > sc.seeds.Length ? PeakScenarios.Slice(PeakScenarios.SEEDS12, nSeeds.Value) : PeakScenarios.Slice(sc.seeds, nSeeds.Value)) : sc.seeds;
                foreach (var seed in seeds) jobs.Add((name, seed));
            }
            var pass = a.all.Where(x => x.StartsWith("--hours=") || x.StartsWith("--reintroduce=") || x.StartsWith("--player=") || x.StartsWith("--service-hour=") || x.StartsWith("--planner=") || x.StartsWith("--callouts=")).ToList();
            var results = new List<RunResult>();
            var queue = new Queue<(string sc, int seed)>(jobs);
            var t0 = Stopwatch.StartNew();
            var gate = new object();
            Exception failure = null;
            var workers = Enumerable.Range(0, Math.Max(1, par)).Select(_ => new Thread(() =>
            {
                while (true)
                {
                    (string sc, int seed) j;
                    lock (gate)
                    {
                        if (queue.Count == 0 || failure != null) return;
                        j = queue.Dequeue();
                    }
                    try
                    {
                        string output = ChildRun(new[] { "peaks", $"--one={j.sc}:{j.seed}" }.Concat(pass).ToArray());
                        string line = output.Split('\n').FirstOrDefault(l => l.StartsWith("peaks-json: ", StringComparison.Ordinal));
                        if (line == null) throw new InvalidOperationException($"{j.sc} {j.seed}: no result\n{output}");
                        var r = JsJson.Parse(line.Substring(12).TrimEnd('\r')).ToObject<RunResult>(serializer);
                        lock (gate)
                        {
                            results.Add(r);
                            Console.WriteLine($"  {r.scenario} {r.seed}: rep {S(r.final.reputation)} (worst 6 h fall {S(r.rep.worst6h.drop)} to {r.rep.worst6h.at}){(r.rep.collapsed ? " COLLAPSED" : "")}, on time {S(r.final.onTimePct)}%, net ${S(r.final.net)}{(r.reload != null ? $", reload at {r.reload.at} {(r.reload.identical ? "identical" : $"DIFFERS: {r.reload.firstDifference}")}" : "")} ({S(r.secs)}s)");
                        }
                    }
                    catch (Exception e)
                    {
                        lock (gate) failure ??= e;
                        return;
                    }
                }
            })).ToList();
            foreach (var w in workers) w.Start();
            foreach (var w in workers) w.Join();
            if (failure != null) throw failure;
            results = results.Sorted((x, y) => string.CompareOrdinal(x.scenario, y.scenario) != 0 ? string.CompareOrdinal(x.scenario, y.scenario) : x.seed - y.seed);
            var sums = Summarise(results);
            string basePath = a.Flag("baseline");
            List<Summary> bas = basePath != null ? JsJson.Parse(File.ReadAllText(basePath))["summaries"].ToObject<List<Summary>>(serializer) : null;
            Console.WriteLine($"\n{Table(sums, bas)}\n");
            var failures = sums.SelectMany(x => GateFailures(x, bas?.FindFirst(y => y.scenario == x.scenario))).ToList();
            string json = a.Flag("json");
            if (json != null)
                File.WriteAllText(json, JsJson.Stringify(new JObject
                {
                    ["reintroduced"] = TaskSystem.ADMISSION_ownDoorRule ? null : "v1.10-admission",
                    ["gates"] = GatesJson(),
                    ["summaries"] = JsJson.From(sums),
                    ["results"] = JsJson.From(results),
                }, 1));
            // a small file to keep as the baseline: the summaries and each run's headline numbers
            string outPath = a.Flag("baseline-out");
            if (outPath != null)
            {
                var runs = new JArray(results.Select(r => (JToken)new JObject
                {
                    ["scenario"] = r.scenario,
                    ["seed"] = r.seed,
                    ["reputation"] = r.final.reputation,
                    ["onTimePct"] = r.final.onTimePct,
                    ["net"] = r.final.net,
                    ["shipments"] = r.final.shipments,
                    ["worst6h"] = r.rep.worst6h.drop,
                    ["collapsed"] = r.rep.collapsed,
                }));
                File.WriteAllText(outPath, JsJson.Stringify(new JObject { ["made"] = a.Flag("label") ?? "", ["gates"] = GatesJson(), ["summaries"] = JsJson.From(sums), ["runs"] = runs }, 1) + "\n");
            }
            Console.WriteLine(failures.Count > 0 ? $"GATES FAILED:\n{string.Join("\n", failures.Select(f => $"  - {f}"))}" : $"gates passed{(bas != null ? $" against {basePath}" : " (no baseline given: invariants, orphans, economy and reloads only)")}");
            Console.WriteLine($"done in {S(JsMath.Round(t0.Elapsed.TotalSeconds))}s real");
            return failures.Count > 0 ? 1 : 0;
        }

        /// <summary>This program again, as a child process: its standard output (its errors go straight to ours).</summary>
        public static string ChildRun(string[] args)
        {
            string exe = Environment.ProcessPath;
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = false,
                StandardOutputEncoding = new UTF8Encoding(false),
                CreateNoWindow = true,
            };
            // run as `dotnet wareflow-sim.dll`: the child is the same
            if (string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase)) psi.ArgumentList.Add(typeof(Program).Assembly.Location);
            foreach (var x in args) psi.ArgumentList.Add(x);
            using var p = Process.Start(psi);
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return output;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Replay and save

        /// <summary>Play one run and print its worst six game hours every ten game minutes; with `--save`, a save at their start.</summary>
        static int Replay(Args a)
        {
            var sc = PeakScenarios.Find(a.Pos(1));
            double seedN = Args.Number(a.Pos(2));
            if (sc == null || !Js.Finite(seedN)) throw new ArgumentException($"usage: replay <{string.Join("|", PeakScenarios.Names())}> <seed>");
            int seed = (int)seedN;
            double hours = Args.NumberOrMissing(Flag("hours"), sc.hours);
            var rows = new List<(double t, string line)>();
            double lastRep = 0;
            var lastWhy = new Dictionary<ReputationCause, double>();
            var res = RunOne(sc, seed, hours, (run, m) =>
            {
                var s = run.home.state;
                if (JsMath.Round(s.time) % 60 != 0) return;
                var pend = s.tasks.Values.Filter(t => t.status == TaskStatus.pending);
                var held = new JObject();
                foreach (var t in pend) if (!string.IsNullOrEmpty(t.heldBy)) held[t.heldBy] = ((double?)held[t.heldBy] ?? 0) + 1;
                var own = pend.Filter(t => Meter.OwnTruck(s, t) != null);
                double ownOld = own.Count > 0 ? Js.Max(own.Select(t => Meter.Gm(s.time - t.createdAt))) : 0;
                string docks = string.Join(" ", s.docks.Values.Select(d =>
                {
                    var t = s.trucks.Find(x => x.assignedDock == d.id && Helpers.IsDockedStatus(x));
                    return d.status == DockStatus.offline ? $"{d.id}:off" : t != null ? $"{d.id}:{(t.direction == TruckDirection.inbound ? "in" : "out")} {t.status} {S(JsMath.Round(Meter.Gm(s.time - t.dockedAt)))}m" : $"{d.id}:free";
                }));
                var fl = s.forklifts.Values;
                string late = s.metrics.lateByCause != null ? string.Join(", ", s.metrics.lateByCause.Select(kv => $"{kv.Key} {kv.Value}")) : "";
                int gateN = s.trucks.CountWhere(t => t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued);
                // --trucks: each truck waiting in the yard (direction, status, its door or hold reason, the load's short/loaded/total)
                string yard = string.IsNullOrEmpty(Flag("trucks"))
                    ? ""
                    : " | " + string.Join(" ", s.trucks.Values
                        .Filter(t => t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued || t.status == TruckStatus.approaching)
                        .Select(t =>
                        {
                            var sh = s.shipments[t.shipmentId];
                            string where = t.status == TruckStatus.waitingAtGate ? "gate" : t.status == TruckStatus.queued ? (t.stall == null ? "lane" : "stall") : "road";
                            return $"{t.id}:{(t.direction == TruckDirection.inbound ? "in" : "out")}/{where}/{t.assignedDock ?? "-"}{(t.hold ? "/hold" : "")}{(t.waitCause != null ? "/" + t.waitCause : "")}/{(sh != null ? $"{sh.@short}s {sh.loaded}+{sh.picked}/{sh.totalPallets}" : "?")}{(t.priority ? "/prio" : "")}";
                        }));
                // --moves: the forklifts' day so far (moves, metres a move, work and wait in game hours) and where the pallets stand
                string moves = "";
                if (!string.IsNullOrEmpty(Flag("moves")))
                {
                    int mv = fl.ISum(f => f.movesToday);
                    double km = 0;
                    foreach (var f in fl) km += f.distanceToday;
                    var by = new JObject();
                    var L = Site.GetLayout(s);
                    foreach (var p in s.pallets.ValuesInPlace)
                    {
                        string k = p.loc is PalletInSlot ps ? (L.slots[ps.slotId]?.kind.ToString() ?? "slot") : p.loc.kind;
                        by[k] = ((double?)by[k] ?? 0) + 1;
                    }
                    var types = new JObject();
                    foreach (var k in pend) types[k.type.ToString()] = ((double?)types[k.type.ToString()] ?? 0) + 1;
                    moves = $" | moves {mv} ({(mv != 0 ? Js.Fixed(km / mv, 0) : "-")} m/move) work {Js.Fixed((s.metrics.forkliftWorkToday ?? 0) / HOUR, 1)}h wait {Js.Fixed((s.metrics.forkliftWaitToday ?? 0) / HOUR, 1)}h | pallets {JsJson.Stringify(by)} | pending {JsJson.Stringify(types)}";
                }
                // what moved reputation in these ten minutes, by cause (repToday resets at midnight)
                var why = s.metrics.repToday ?? new Dictionary<ReputationCause, double>();
                string moved = string.Join(", ", why
                    .Select(kv => (k: kv.Key, n: kv.Value - lastWhy.Get(kv.Key)))
                    .Where(x => Math.Abs(x.n) >= 0.05)
                    .Select(x => $"{x.k} {(x.n > 0 ? "+" : "")}{Js.Fixed(x.n, 1)}"));
                lastWhy = new Dictionary<ReputationCause, double>(why);
                double dRep = s.reputation - lastRep;
                rows.Add((s.time, $"d{s.day} {Clock(s.time)} rep {Js.Fixed(s.reputation, 1)} ({(dRep >= 0 ? "+" : "")}{Js.Fixed(dRep, 1)}{(moved.Length > 0 ? $": {moved}" : "")}) | late today: {(late.Length > 0 ? late : "none")} | gate {gateN} | {docks} | jobs {pend.Count} held {JsJson.Stringify(held)} own-door {own.Count} (oldest {Js.Fixed(ownOld, 0)}m) | fl busy {fl.Count(f => !string.IsNullOrEmpty(f.taskId))} idle {fl.Count(f => string.IsNullOrEmpty(f.taskId) && f.brokenUntil <= s.time)} broken {fl.Count(f => f.brokenUntil > s.time)} charging {fl.Count(f => !string.IsNullOrEmpty(f.chargerId))}{yard}{moves}"));
                lastRep = s.reputation;
            });
            double from = res.rep.worst6h.from;
            Console.WriteLine($"{sc.name} seed {seed}: worst six game hours end {res.rep.worst6h.at}, a fall of {S(res.rep.worst6h.drop)} points; final reputation {S(res.final.reputation)}, on time {S(res.final.onTimePct)}%{(res.reintroduced != null ? $" (with {res.reintroduced})" : "")}");
            foreach (var r in rows) if (r.t >= from - 30 * MIN && r.t <= from + 6.5 * HOUR) Console.WriteLine(r.line);
            string save = Flag("save");
            // play it again up to the start of that window and save there
            if (save != null) SaveAt(sc, seed, s => s.time >= from, save);
            return 0;
        }

        /// <summary>Play a run from the start until `until` holds and write it as a saved game (the player's own career, not a person's).</summary>
        static void SaveAt(Scenario sc, int seed, Func<GameState, bool> until, string file)
        {
            var run = sc.build(seed);
            var stage = sc.stager?.Invoke();
            var staged = new List<string>();
            for (int i = 0; !until(run.home.state); i++)
            {
                if (i % TICKS_PER_SEC == 0 && stage != null) stage(run, staged);
                run.net.Tick();
                if (i % 60 == 0) run.net.DrainEffects();
                run.player.HandleEvents();
                run.player.CheckAfford();
                run.player.MaybeOpen(i);
                run.player.Decide(i);
            }
            File.WriteAllText(file, JsJson.Stringify(Meter.SaveJson(run.net)));
            Console.WriteLine($"saved {sc.name} seed {seed} at d{run.home.state.day} {Clock(run.home.state.time)} to {file} (played by the career check's player, not by a person)");
        }

        public static int Run(Args a)
        {
            A = a;
            if (Flag("reintroduce") == "v1.10-admission") TaskSystem.ADMISSION_ownDoorRule = false;
            else if (Flag("reintroduce") != null) throw new ArgumentException($"unknown --reintroduce={Flag("reintroduce")} (v1.10-admission)");
            string one = Flag("one");
            if (one != null)
            {
                var parts = one.Split(':');
                var sc = PeakScenarios.Find(parts[0]);
                if (sc == null) throw new ArgumentException($"no scenario {parts[0]}");
                Console.WriteLine($"peaks-json: {JsJson.Stringify(RunOne(sc, (int)Args.Number(parts[1]), !string.IsNullOrEmpty(Flag("hours")) ? Args.Number(Flag("hours")) : sc.hours))}");
                return 0;
            }
            if (a.Pos(0) == "replay") return Replay(a);
            if (a.Pos(0) == "save")
            {
                var sc = PeakScenarios.Find(a.Pos(1));
                double seed = Args.Number(a.Pos(2)), day = Args.Number(a.Pos(3)), hour = Args.Number(a.Pos(4));
                string file = a.Pos(5);
                if (sc == null || file == null || !Js.Finite(seed) || !Js.Finite(day) || !Js.Finite(hour)) throw new ArgumentException("usage: save <scenario> <seed> <day> <hour> <file>");
                double busy = Args.NumberOrMissing(Flag("busy"), 0);
                double from = -1;
                SaveAt(sc, (int)seed, s =>
                {
                    if (!(s.day > day || (s.day == day && Format.HourOf(s.time) >= hour))) return false;
                    if (from < 0) from = s.time;
                    if (busy <= 0 || s.time - from > 3 * HOUR) return true;
                    int working = s.trucks.CountWhere(t => t.status == TruckStatus.loading || t.status == TruckStatus.unloading);
                    return working >= busy && s.forklifts.Some(f => !string.IsNullOrEmpty(f.carried));
                }, file);
                return 0;
            }
            return Suite(a);
        }
    }
}
