using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WareFlow.Sim.Tools
{
    /// <summary>
    /// Workload audit (the original scripts/workload-audit.ts): does the Contracts tab's capacity forecast name the limit
    /// a site actually runs into? Plays the multi-day suite's sites and a few more, records game hour by game hour what
    /// the site's real limits did (WorkloadProbe) beside the forecasts made at the start of that hour (the 1.12 estimate,
    /// `WorkloadOf`, and the capacity forecast), and summarises per scenario: occupancy of each limit in the rush hours
    /// against the forecast's figure, the lane calibration, and how often the named bottleneck matches what held the
    /// trucks up. Read only: the forecasts change nothing.
    ///
    ///   workload [scenario,...|all] [--seeds=N] [--hours=H] [--par=8] [--json=&lt;file&gt;] [--player=forecast]
    /// </summary>
    public static class WorkloadAudit
    {
        const double MIN = Balance.SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MIN;
        static readonly int TICKS_PER_SEC = (int)JsMath.Round(1 / Balance.TICK);

        sealed class AuditScenario
        {
            public string name;
            public double hours;
            public int[] seeds;
            /// <summary>What it stands for, for the report.</summary>
            public string what;
            public Func<int, Run> build;
            public Func<Action<Run, List<string>>> stager;
        }

        /// <summary>An opened site at a network level with `forklifts` forklifts (bought with cash that is taken back).</summary>
        static Run SiteRun(string site, int level, int forklifts, int seed, PlayerOptions opts, double cash = 60000)
        {
            var bas = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = seed });
            var progress = Json.Parse<Progress>(Json.Stringify(bas.progress));
            progress.level = level;
            var st = InitialState.CreateSiteState(site, new SiteOpening { seed = seed, time = 0, tick = 0, day = 1, cash = cash, reputation = 80, progress = progress });
            var net = new Network(new List<GameState> { st });
            var home = net.Active;
            var run = new Run { net = net, home = home, player = new CareerPlayer(opts, home, net) };
            int have = home.state.forklifts.Count;
            PeakScenarios.Equip(run, PeakScenarios.Repeat(UpgradeId.buyForklift, Math.Max(0, forklifts - have)));
            return run;
        }

        static Scenario Peak(string name) => PeakScenarios.Find(name);

        static readonly int[] SEEDS6 = PeakScenarios.Slice(PeakScenarios.SEEDS12, 6);

        static readonly List<AuditScenario> SCENARIOS = new List<AuditScenario>
        {
            new AuditScenario { name = "grow", hours = 120, seeds = SEEDS6, what = "Southfield grown from the van unit by the player at 85% (the suite's grow)", build = seed => Peak("grow").build(seed) },
            new AuditScenario { name = "grown", hours = 96, seeds = SEEDS6, what = "classic Southfield, 4 forklifts, player at 95% (the suite's grown)", build = seed => Peak("grown").build(seed) },
            new AuditScenario { name = "regional4", hours = 72, seeds = SEEDS6, what = "Regional, its 4 forklifts, player at 85%, buying nothing (the suite's regional4)", build = seed => Peak("regional4").build(seed) },
            new AuditScenario { name = "regional10", hours = 72, seeds = SEEDS6, what = "STAGED STRESS: Regional, 10 forklifts at 90%, charging from 60%, 7 night operators, daily breakdowns in lanes (the suite's regional10)", build = seed => Peak("regional10").build(seed), stager = PeakScenarios.RegionalStage },
            new AuditScenario { name = "regional10-plain", hours = 72, seeds = SEEDS6, what = "Regional, 10 forklifts, player at 90%, crews and charging as the game sets them, no staged events", build = seed => SiteRun("regional", 4, 10, seed, new PlayerOptions { maxLoad = 0.9, decide = false, policy = PlayerPolicy.grow, fixedFleet = true }) },
            new AuditScenario { name = "regional4-over", hours = 72, seeds = SEEDS6, what = "Regional, 4 forklifts, player signing up to 120% (over-signed on purpose)", build = seed => SiteRun("regional", 4, 4, seed, new PlayerOptions { maxLoad = 1.2, decide = false, policy = PlayerPolicy.grow, fixedFleet = true }) },
            new AuditScenario
            {
                name = "grown-over",
                hours = 72,
                seeds = SEEDS6,
                what = "classic Southfield, 4 forklifts, player signing up to 120% (over-signed on purpose)",
                build = seed =>
                {
                    var run = PeakScenarios.CareerRun(seed, false, new PlayerOptions { maxLoad = 1.2, decide = false, policy = PlayerPolicy.grow, fixedFleet = true });
                    run.home.state.progress.level = 3;
                    PeakScenarios.Equip(run, new[] { UpgradeId.buyForklift, UpgradeId.buyForklift });
                    return run;
                },
            },
            new AuditScenario { name = "eastport", hours = 72, seeds = SEEDS6, what = "Eastport (cold store), its own fleet, player at 90%, buying nothing", build = seed => SiteRun("eastport", 3, 0, seed, new PlayerOptions { maxLoad = 0.9, decide = false, policy = PlayerPolicy.grow, fixedFleet = true }) },
            new AuditScenario
            {
                name = "regional-evening-short",
                hours = 72,
                seeds = SEEDS6,
                what = "Regional, 8 forklifts, 8 operators by day but 4 in the evening and 4 at night, player at 85% (with 50,000: on 0,000 two of six went bankrupt within a day)",
                build = seed =>
                {
                    var run = SiteRun("regional", 4, 8, seed, new PlayerOptions { maxLoad = 0.85, decide = false, policy = PlayerPolicy.grow, fixedFleet = true }, 150000);
                    var cmd = run.player.CommandsFor(run.home);
                    cmd.SetAutoCrew(false);
                    cmd.SetStaffCount(ShiftId.day, FloorRole.@operator, 8);
                    cmd.SetStaffCount(ShiftId.evening, FloorRole.@operator, 4);
                    cmd.SetStaffCount(ShiftId.night, FloorRole.@operator, 4);
                    return run;
                },
            },
            new AuditScenario { name = "hybrid", hours = 120, seeds = SEEDS6, what = "two-site career (hybrid: grow the unit, then open Riverside), player at 85%", build = seed => PeakScenarios.CareerRun(seed, true, new PlayerOptions { maxLoad = 0.85, decide = false, policy = PlayerPolicy.hybrid }) },
            // the van unit kept as it is (one conveyor door for deliveries, one door for orders): the door queues at their simplest
            new AuditScenario { name = "unit", hours = 72, seeds = SEEDS6, what = "the van unit kept as it is (one delivery door with its conveyor, one order door), player at 85%, buying nothing", build = seed => PeakScenarios.CareerRun(seed, true, new PlayerOptions { maxLoad = 0.85, decide = false, policy = PlayerPolicy.grow, fixedFleet = true }) },
            new AuditScenario { name = "unit-over", hours = 72, seeds = SEEDS6, what = "the van unit kept as it is, player signing up to 105% (over-signed on purpose)", build = seed => PeakScenarios.CareerRun(seed, true, new PlayerOptions { maxLoad = 1.05, decide = false, policy = PlayerPolicy.grow, fixedFleet = true }) },
        };

        // -------------------------------------------------------------------------------------------------------------
        // One run

        sealed class SiteRows
        {
            public string site;
            public List<HourRow> rows;
        }

        sealed class AuditResult
        {
            public string scenario;
            public int seed;
            public List<SiteRows> sites;
            public double secs;
        }

        static JToken NumOrNull(double? x) => x == null ? JValue.CreateNull() : (JToken)x.Value;

        /// <summary>The forecasts at the start of an hour (kept beside the hour's measures).</summary>
        static JObject Forecasts(GameState s)
        {
            var w = ContractSystem.WorkloadOf(s);
            var f = CapacityForecast.Forecast(s);
            var docks = s.docks.Values;
            var active = s.contracts.active.Values.Filter(c => c.status == ContractStatus.active);
            var dims = new JObject();
            foreach (var d in f.dimensions) dims[d.id.ToString()] = NumOrNull(d.utilisation);
            return new JObject
            {
                ["contracts"] = active.Count,
                ["legacy"] = new JObject { ["forklifts"] = w.peakForklifts, ["docks"] = w.peakDocks, ["peak"] = w.peak, ["moves"] = w.movesPerHour },
                ["forecast"] = new JObject { ["status"] = f.status.ToString(), ["overall"] = NumOrNull(f.overall), ["bottleneck"] = f.bottleneck != null ? (JToken)f.bottleneck.Value.ToString() : JValue.CreateNull(), ["dims"] = dims },
                // what a door model needs (door-queue): the doors by what they take, and the contracts' terms
                ["doors"] = new JObject
                {
                    ["conveyor"] = docks.Count(d => d.conveyor == DockConveyor.fitted),
                    ["inOnly"] = docks.Count(d => d.conveyor == null && d.mode == DockMode.inbound),
                    ["outOnly"] = docks.Count(d => d.conveyor == null && d.mode == DockMode.outbound),
                    ["both"] = docks.Count(d => d.conveyor == null && d.mode == DockMode.any),
                    ["offline"] = docks.Count(d => d.status == DockStatus.offline),
                },
                ["terms"] = new JArray(active.Select(c => (JToken)new JArray(c.terms.inPerDay, c.terms.outPerDay, c.terms.pallets[0], c.terms.pallets[1], c.terms.expressShare))),
            };
        }

        static AuditResult RunAudit(AuditScenario sc, int seed, double hours, bool forecastPlayer)
        {
            var t0 = Stopwatch.StartNew();
            var run = sc.build(seed);
            if (forecastPlayer) run.player.useForecast = true;
            var probes = new List<(Simulation sim, string site, WorkloadProbe probe)>();
            var stage = sc.stager?.Invoke();
            var staged = new List<string>();
            long ticks = (long)JsMath.Round(hours * HOUR * TICKS_PER_SEC);
            for (int i = 0; i < ticks; i++)
            {
                if (i % TICKS_PER_SEC == 0 && stage != null) stage(run, staged);
                run.net.Tick();
                if (i % 60 == 0) run.net.DrainEffects();
                run.player.HandleEvents();
                run.player.CheckAfford();
                run.player.MaybeOpen(i);
                run.player.Decide(i);
                if (i % TICKS_PER_SEC == 0)
                {
                    foreach (var sim in run.player.Sims())
                    {
                        int k = probes.FindIndex(p => p.sim == sim);
                        if (k < 0)
                        {
                            probes.Add((sim, sim.state.siteId, new WorkloadProbe(sim, Forecasts)));
                            k = probes.Count - 1;
                        }
                        probes[k].probe.Second();
                    }
                }
                if (run.net.GameOver) break;
            }
            var sites = probes.Select(p =>
            {
                p.probe.Close();
                return new SiteRows { site = p.site, rows = p.probe.rows };
            }).ToList();
            return new AuditResult { scenario = sc.name, seed = seed, sites = sites, secs = JsMath.Round(t0.Elapsed.TotalMilliseconds / 1000) };
        }

        // -------------------------------------------------------------------------------------------------------------
        // The summary

        /// <summary>The sorting area's lane counts as busy in an hour with a forklift in it this share of the time or more.</summary>
        const double SORT_BUSY = 0.55;

        static double R1(double x) => JsMath.Round(x * 10) / 10;

        static double Pc(double x) => R1(x * 100);

        static double Sum(IEnumerable<double> xs)
        {
            double a = 0;
            foreach (var x in xs) a += x;
            return a;
        }

        static double Mean(List<double> xs) => xs.Count > 0 ? Sum(xs) / xs.Count : 0;

        static double G(Dictionary<string, double> d, string k) => d != null && d.TryGetValue(k, out var v) ? v : 0;

        /// <summary>The limit that held trucks up in an hour, from the game's own delay record (sim seconds by cause).</summary>
        static string ObservedLimit(HourRow r)
        {
            var d = r.delays;
            double lanePend = G(r.pending, "held: door lane") + G(r.pending, "held: aisle");
            double sortPend = G(r.pending, "held: sorting area");
            // the conveyor backing up is the sorting area's lane when it was busy (or held jobs back); with its lane mostly
            // free it is the put-away from the sort lanes waiting for a forklift (or the sorters, with pallets left unscanned)
            bool sortLaneBusy = G(r.busy, "sort") / Math.Max(1, r.secs) >= SORT_BUSY || sortPend > lanePend;
            bool sortersShort = r.unsorted / Math.Max(1, r.secs) >= 2;
            var by = new List<(string k, double v)>
            {
                ("docks", G(d, "dock") + G(d, "assign")),
                ("forklifts", G(d, "forklift") + (sortLaneBusy || sortersShort ? 0 : G(d, "sorting"))),
                ("sorting", (sortLaneBusy ? G(d, "sorting") : 0) + (G(d, "lanes") * sortPend) / Math.Max(1, sortPend + lanePend)),
                ("sorters", sortersShort && !sortLaneBusy ? G(d, "sorting") : 0),
                ("lanes", (G(d, "lanes") * lanePend) / Math.Max(1, sortPend + lanePend)),
                ("picking", G(d, "picking")),
                ("storage", G(d, "storage")),
            };
            var top = by.Sorted((a, b) => b.v - a.v)[0];
            // under five game minutes of truck time in the hour: nothing held them up
            return top.v >= 30 ? top.k : null;
        }

        /// <summary>Game minutes a truck holds its door, against its pallets (least squares, per kind of booking): base + per pallet.</summary>
        static JObject DoorFit(List<HourRow> rows)
        {
            var groups = new Dictionary<string, List<(double x, double y)>>();
            foreach (var r in rows)
                foreach (var h in r.doorHolds ?? new List<DoorHold>())
                {
                    string k = h.dir == "inbound" ? (h.conveyor ? "in-conveyor" : "in-forklift") : "out";
                    if (!groups.TryGetValue(k, out var g)) groups[k] = g = new List<(double, double)>();
                    g.Add((h.pallets, h.secs / Balance.SIM_SECONDS_PER_GAME_MINUTE));
                }
            var o = new JObject();
            foreach (var kv in groups)
            {
                var xs = kv.Value;
                int n = xs.Count;
                double mx = Sum(xs.Select(p => p.x)) / n;
                double my = Sum(xs.Select(p => p.y)) / n;
                double sxx = Sum(xs.Select(p => JsMath.Pow(p.x - mx, 2)));
                double slope = sxx > 0 ? Sum(xs.Select(p => (p.x - mx) * (p.y - my))) / sxx : 0;
                o[kv.Key] = new JObject { ["n"] = n, ["base"] = R1(my - slope * mx), ["perPallet"] = JsMath.Round(slope * 100) / 100, ["meanMin"] = R1(my), ["meanPallets"] = R1(mx) };
            }
            return o;
        }

        static JObject Ex(HourRow r) => r.extra;

        static double Num(JToken t) => t == null || t.Type == JTokenType.Null ? 0 : (double)t;

        static List<JObject> Summarise(List<AuditResult> results)
        {
            var o = new List<JObject>();
            var names = new List<string>();
            foreach (var r in results) if (!names.Contains(r.scenario)) names.Add(r.scenario);
            foreach (var name in names)
            {
                var runs = results.Where(r => r.scenario == name).ToList();
                // every site's hours from day 2 on with contracts signed
                var rows = runs.SelectMany(r => r.sites.SelectMany(s => s.rows)).Where(r => r.day >= 2 && Num(r.extra?["contracts"]) > 0).ToList();
                var rush = rows.Where(r => r.rate > 1.01).ToList();
                double secs = Sum(rush.Select(r => r.secs));
                double Occ(string k) => Sum(rush.Select(r => G(r.busy, k))) / Math.Max(1, secs);
                double Busiest(string k) => Sum(rush.Select(r => r.busiest.TryGetValue(k, out var b) ? b.secs : 0)) / Math.Max(1, secs);
                double Fleet(string k) => Sum(rush.Select(r => G(r.fleet, k)));
                double crewedSecs = Fleet("working") + Fleet("idle") + Fleet("parking") + Fleet("charging");
                var holds = new JObject();
                foreach (var k in new[] { "sort", "door", "aisle", "cold" })
                {
                    var per = new Dictionary<string, SecsN>();
                    foreach (var r in rows)
                    {
                        if (!r.holds.TryGetValue(k, out var byJob)) continue;
                        foreach (var kv in byJob)
                        {
                            if (!per.TryGetValue(kv.Key, out var p)) per[kv.Key] = p = new SecsN();
                            p.secs += kv.Value.secs;
                            p.n += kv.Value.n;
                        }
                    }
                    double allSecs = 0;
                    int allN = 0;
                    foreach (var h in per.Values)
                    {
                        allSecs += h.secs;
                        allN += h.n;
                    }
                    holds[k] = allN != 0 ? $"{Js.S(R1(allSecs / allN))} s ({string.Join(", ", per.Where(kv => kv.Value.n >= 20).Select(kv => $"{kv.Key} {Js.S(R1(kv.Value.secs / kv.Value.n))}"))})" : "-";
                }
                double inP = rows.ISum(r => r.palletsIn);
                double convP = rows.ISum(r => r.palletsConveyed);
                double outP = rows.ISum(r => r.palletsOut);
                double Ent(string k) => Sum(rows.Select(r => r.entries.TryGetValue(k, out var e) ? Sum(e.Values) : 0));
                // the bottleneck named at the start of each rush hour against what held trucks up in it
                int named = 0, matched = 0, roomButHeld = 0;
                var confusion = new JObject();
                foreach (var r in rush)
                {
                    string seen = ObservedLimit(r);
                    var f = Ex(r)["forecast"];
                    if (seen == null) continue;
                    named++;
                    string bn = f["bottleneck"]?.Type == JTokenType.String ? (string)f["bottleneck"] : null;
                    string fb = bn == "doorLanes" ? "lanes" : bn == "charging" ? "forklifts" : bn;
                    if (fb == seen) matched++;
                    string key = $"{bn ?? "none"}→{seen}";
                    confusion[key] = Num(confusion[key]) + 1;
                    if ((string)f["status"] == "room" && Sum(r.delays.Values) >= 360) roomButHeld++;
                }
                double lateRush = Sum(rush.Select(r => r.late));
                double DelayMin(string c) => R1(Sum(rush.Select(r => G(r.delays, c))) / Balance.SIM_SECONDS_PER_GAME_MINUTE / Math.Max(1, rush.Count));
                var dims = new List<string>();
                foreach (var r in rush) foreach (var p in ((JObject)Ex(r)["forecast"]["dims"]).Properties()) if (!dims.Contains(p.Name)) dims.Add(p.Name);
                var pendingShare = new JObject();
                {
                    var tot = new Dictionary<string, double>();
                    foreach (var r in rush) foreach (var kv in r.pending) tot[kv.Key] = G(tot, kv.Key) + kv.Value;
                    double all = Sum(tot.Values);
                    foreach (var kv in tot.ToList().Sorted((a, b) => b.Value - a.Value)) pendingShare[kv.Key] = Pc(kv.Value / Math.Max(1, all));
                }
                var dimsPct = new JObject();
                foreach (var d in dims) dimsPct[d] = Pc(Mean(rush.Select(r => Num(Ex(r)["forecast"]["dims"][d])).ToList()));
                var statusShare = new JObject();
                {
                    var c = new Dictionary<string, double>();
                    foreach (var r in rush) c[(string)Ex(r)["forecast"]["status"]] = G(c, (string)Ex(r)["forecast"]["status"]) + 1;
                    foreach (var kv in c) statusShare[kv.Key] = Pc(kv.Value / Math.Max(1, rush.Count));
                }
                var bottleneckShare = new JObject();
                {
                    var c = new Dictionary<string, double>();
                    foreach (var r in rush)
                    {
                        var b = Ex(r)["forecast"]["bottleneck"];
                        string k = b != null && b.Type == JTokenType.String ? (string)b : "none";
                        c[k] = G(c, k) + 1;
                    }
                    foreach (var kv in c.ToList().Sorted((a, b) => b.Value - a.Value)) bottleneckShare[kv.Key] = Pc(kv.Value / Math.Max(1, rush.Count));
                }
                double sorterPerHour;
                {
                    var busy = rows.Where(r => r.sortSlots > 0 && r.unsorted / Math.Max(1, r.secs) >= 1 && r.sorters > 0).ToList();
                    sorterPerHour = R1(busy.ISum(r => r.palletsSorted) / Math.Max(1, Sum(busy.Select(r => r.sorters / r.secs))));
                }
                o.Add(new JObject
                {
                    ["scenario"] = name,
                    ["what"] = SCENARIOS.FindFirst(x => x.name == name)?.what,
                    ["runs"] = runs.Count,
                    ["rushHours"] = rush.Count,
                    ["observedRush"] = new JObject
                    {
                        ["sortOccPct"] = Pc(Occ("sort")),
                        ["doorBusiestPct"] = Pc(Busiest("door")),
                        ["doorMeanPct"] = Pc(Occ("door") / Math.Max(1, Mean(rush.Select(r => G(r.lanes, "door")).ToList()))),
                        ["aisleBusiestPct"] = Pc(Busiest("aisle")),
                        ["coldPct"] = Pc(Occ("cold")),
                        ["fleetWorkingPct"] = Pc(Fleet("working") / Math.Max(1, crewedSecs)),
                        ["fleetChargingPct"] = Pc(Fleet("charging") / Math.Max(1, crewedSecs)),
                        ["uncrewedPct"] = Pc(Fleet("uncrewed") / Math.Max(1, Sum(rush.Select(r => r.secs * r.forklifts)))),
                        ["chargerBusyPct"] = Pc(Sum(rush.Select(r => r.chargerBusy)) / Math.Max(1, Sum(rush.Select(r => r.secs * r.chargers)))),
                        ["chargeWaitPerHour"] = R1(Sum(rush.Select(r => r.chargeWait)) / Math.Max(1, rush.Count)),
                        ["dockBusyPct"] = Pc(Sum(rush.Select(r => r.dockBusy)) / Math.Max(1, Sum(rush.Select(r => r.secs * r.docks)))),
                        ["doorHeldPct"] = Pc(Sum(rush.Select(r => r.doorHeld)) / Math.Max(1, Sum(rush.Select(r => r.secs * r.docks)))),
                        ["inDoorsFullPct"] = Pc(Sum(rush.Select(r => r.inDoorsFull)) / Math.Max(1, secs)),
                        ["outDoorsFullPct"] = Pc(Sum(rush.Select(r => r.outDoorsFull)) / Math.Max(1, secs)),
                        ["sortFullPct"] = Pc(Sum(rush.Select(r => r.sortFull)) / Math.Max(1, secs)),
                        ["unsortedAvg"] = R1(Sum(rush.Select(r => r.unsorted)) / Math.Max(1, secs)),
                        ["sortersAvg"] = R1(Sum(rush.Select(r => r.sorters)) / Math.Max(1, secs)),
                        ["palletsInPerHour"] = R1(Sum(rush.Select(r => (double)(r.palletsIn + r.palletsConveyed))) / Math.Max(1, rush.Count)),
                        ["palletsOutPerHour"] = R1(Sum(rush.Select(r => (double)r.palletsOut)) / Math.Max(1, rush.Count)),
                        ["lateShipments"] = lateRush,
                        ["delayMinPerHour"] = new JObject { ["dock"] = DelayMin("dock"), ["forklift"] = DelayMin("forklift"), ["lanes"] = DelayMin("lanes"), ["sorting"] = DelayMin("sorting"), ["picking"] = DelayMin("picking"), ["storage"] = DelayMin("storage") },
                        ["pendingShare"] = pendingShare,
                    },
                    ["forecastRush"] = new JObject
                    {
                        ["legacyForkliftsPct"] = Pc(Mean(rush.Select(r => Num(Ex(r)["legacy"]["forklifts"])).ToList())),
                        ["legacyDocksPct"] = Pc(Mean(rush.Select(r => Num(Ex(r)["legacy"]["docks"])).ToList())),
                        ["legacyPeakPct"] = Pc(Mean(rush.Select(r => Num(Ex(r)["legacy"]["peak"])).ToList())),
                        ["dimsPct"] = dimsPct,
                        ["overallPct"] = Pc(Mean(rush.Select(r => Num(Ex(r)["forecast"]["overall"])).ToList())),
                        ["statusShare"] = statusShare,
                        ["bottleneckShare"] = bottleneckShare,
                    },
                    ["agreement"] = new JObject { ["rushHoursWithAHoldUp"] = named, ["bottleneckMatched"] = matched, ["matchedPct"] = Pc((double)matched / Math.Max(1, named)), ["roomButHeldHours"] = roomButHeld, ["confusion"] = confusion },
                    ["calibration"] = new JObject
                    {
                        ["holdMean"] = holds,
                        ["sortEntriesPerInboundPallet"] = R1((Ent("sort") / Math.Max(1, inP + convP)) * 100) / 100,
                        ["doorEntriesPerPallet"] = R1((Ent("door") / Math.Max(1, inP + outP)) * 100) / 100,
                        ["aisleEntriesPerPallet"] = R1((Ent("aisle") / Math.Max(1, inP + convP + outP)) * 100) / 100,
                        ["conveyedShare"] = Pc(convP / Math.Max(1, inP + convP)),
                        ["doors"] = DoorFit(rows),
                        // a sorter's pace when there is work waiting for it (hours with unsorted pallets in the lanes most of the time)
                        ["sorterPerHour"] = sorterPerHour,
                        // work seconds per finished job, and battery % used per work second (what the chargers put back, over the work)
                        ["secondsPerMove"] = R1(Sum(rows.Select(r => G(r.fleet, "working"))) / Math.Max(1, Sum(rows.Select(r => Sum(r.tasksDone.Values))))),
                        ["drainPerWorkSecond"] = JsMath.Round((Sum(rows.Select(r => r.chargerBusy * 0.55)) / Math.Max(1, Sum(rows.Select(r => G(r.fleet, "working"))))) * 1000) / 1000,
                    },
                });
            }
            return o;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The runner: one child process per run, as the multi-day suite does

        static readonly JsonSerializer serializer = JsonSerializer.Create(Json.Settings);

        public static int Run(Args a)
        {
            bool forecastPlayer = a.Flag("player") == "forecast";
            string one = a.Flag("one");
            if (one != null)
            {
                var parts = one.Split(':');
                var sc = SCENARIOS.FindFirst(x => x.name == parts[0]);
                if (sc == null) throw new ArgumentException($"no scenario {parts[0]}");
                Console.WriteLine($"audit-json: {JsJson.Stringify(RunAudit(sc, (int)Args.Number(parts[1]), !string.IsNullOrEmpty(a.Flag("hours")) ? Args.Number(a.Flag("hours")) : sc.hours, forecastPlayer))}");
                return 0;
            }
            var want = a.Pos(0) != null && a.Pos(0) != "all" ? a.Pos(0).Split(',').ToList() : SCENARIOS.ConvertAll(x => x.name);
            int? nSeeds = a.Flag("seeds") != null ? (int)Args.Number(a.Flag("seeds")) : (int?)null;
            int par = (int)Args.NumberOrMissing(a.Flag("par"), 8);
            var jobs = new List<(string sc, int seed)>();
            foreach (var name in want)
            {
                var sc = SCENARIOS.FindFirst(x => x.name == name);
                if (sc == null) throw new ArgumentException($"no scenario {name} ({string.Join(", ", SCENARIOS.Select(x => x.name))})");
                foreach (var seed in nSeeds != null ? PeakScenarios.Slice(PeakScenarios.SEEDS12, nSeeds.Value) : sc.seeds) jobs.Add((name, seed));
            }
            var pass = a.all.Where(x => x.StartsWith("--hours=", StringComparison.Ordinal) || x.StartsWith("--player=", StringComparison.Ordinal)).ToList();
            var results = new List<AuditResult>();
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
                        string output = Peaks.ChildRun(new[] { "workload", $"--one={j.sc}:{j.seed}" }.Concat(pass).ToArray());
                        string line = output.Split('\n').FirstOrDefault(l => l.StartsWith("audit-json: ", StringComparison.Ordinal));
                        if (line == null) throw new InvalidOperationException($"{j.sc} {j.seed}: no result\n{(output.Length > 2000 ? output.Substring(output.Length - 2000) : output)}");
                        var r = JsJson.Parse(line.Substring(12).TrimEnd('\r')).ToObject<AuditResult>(serializer);
                        lock (gate)
                        {
                            results.Add(r);
                            Console.WriteLine($"  {r.scenario} {r.seed}: {string.Join(", ", r.sites.Select(s => $"{s.site} {s.rows.Count} h"))} ({Js.S(r.secs)}s)");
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
            Console.WriteLine(JsJson.Stringify(new JArray(sums), 1));
            string json = a.Flag("json");
            if (json != null) File.WriteAllText(json, JsJson.Stringify(new JObject { ["player"] = forecastPlayer ? "forecast" : "1.12 estimate", ["summaries"] = new JArray(sums), ["results"] = JsJson.From(results) }));
            Console.WriteLine($"done in {Js.S(JsMath.Round(t0.Elapsed.TotalSeconds))}s real");
            return 0;
        }
    }
}
