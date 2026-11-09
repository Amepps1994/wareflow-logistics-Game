using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace WareFlow.Sim.Tools
{
    /// <summary>
    /// Long-run stability test (the original scripts/soak.ts): autopilot only, events auto-resolved, a report every two
    /// sim minutes with anything that has not moved for five sim minutes flagged as possibly stuck.
    ///
    ///   soak [simMinutes=60] [upgrades=a,b] [seed=20481] [storage=nearest|demand|grouped] [level] [--gate] [--max-growth-mb=N]
    ///
    /// `--gate` is this port's own (the original always exits 0): the run also watches the yard as the career check does
    /// (ProgressWatch), checks the invariants once a sim second and reads the managed memory, then after the original's
    /// output prints a `memory:` line and its verdict (SoakGate), and exits 1 on a STUCK? report, a stuck yard, an
    /// invariant violation, game over or, with `--max-growth-mb=N`, the live managed heap growing more than N MB. The gate
    /// only reads the state, so the lines before its own are the original's, the same with it as without it.
    /// </summary>
    public static class Soak
    {
        static string S(double x) => Js.S(x);

        /// <summary>The career check's stuck window in sim seconds: two game hours with nothing finished while a truck waited.</summary>
        const double STUCK_AFTER = 2 * 60 * Balance.SIM_SECONDS_PER_GAME_MINUTE;

        public static int Run(Args a)
        {
            // the original's arguments are positional; the flags are this port's, and any other is refused so that a
            // misspelt --gate cannot pass a run unchecked: two dashes, one, or a dash pasted from a document (no
            // positional starts with one, bar a negative number)
            foreach (var arg in a.all)
            {
                bool flag = arg.StartsWith("--", StringComparison.Ordinal);
                bool dash = arg.StartsWith("-", StringComparison.Ordinal) || arg.StartsWith("–", StringComparison.Ordinal) || arg.StartsWith("—", StringComparison.Ordinal);
                if (flag ? arg != "--gate" && !arg.StartsWith("--max-growth-mb=", StringComparison.Ordinal) : dash && !Js.Finite(Args.Number(arg)))
                    throw new ArgumentException($"unknown soak flag {arg} (--gate, --max-growth-mb=<MB>)");
            }
            if (a.positional.Count > 5) throw new ArgumentException($"soak takes at most 5 arguments before its flags (sim minutes, upgrades, seed, storage, level); unexpected {a.positional[5]}");
            bool gated = a.Has("--gate");
            var gate = new SoakGate();
            string growth = a.Flag("max-growth-mb");
            if (growth != null)
            {
                if (!gated) throw new ArgumentException("--max-growth-mb needs --gate");
                double mb = Args.Number(growth);
                if (growth.Trim().Length == 0 || !Js.Finite(mb) || mb < 0) throw new ArgumentException($"--max-growth-mb={growth}: give a number of MB, 0 or more");
                gate.maxGrowthMb = mb;
            }
            string Arg(int i) => a.Pos(i);
            double minutes = Args.NumberOrMissing(Arg(0), 60);
            // a gated run must simulate something: "30min", "" or 0 would run no tick and pass
            if (gated && (!Js.Finite(minutes) || minutes <= 0))
                throw new ArgumentException($"soak --gate needs a number of sim minutes above 0, not '{Arg(0)}'");
            var upgrades = (Arg(1) ?? "").Split(',').Where(x => x.Length > 0).ToList();
            int seed = (int)Args.NumberOr(Arg(2), 20481);
            string storage = string.IsNullOrEmpty(Arg(3)) ? "nearest" : Arg(3);
            int level = (int)Args.NumberOr(Arg(4), 0);

            var sim = new Simulation(InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = seed }));
            var cmd = new GameCommands(sim);
            GameState St() => sim.state;
            if (level > St().progress.level)
            {
                St().progress.level = level;
                Console.WriteLine($"network level {level}");
            }
            if (storage != "nearest") Console.WriteLine($"storage {storage} {cmd.SetSlotting(Enum.Parse<SlottingStrategy>(storage)).message}");
            foreach (var u in upgrades)
            {
                St().economy.cash += 60000;
                Console.WriteLine($"upgrade {u} {cmd.PurchaseUpgrade(Enum.Parse<UpgradeId>(u)).message}");
            }
            // --gate: the live managed heap after a full collection, and what has been allocated and collected so far
            // (before the clock starts, so the real seconds below are the run's)
            var mem = new MemoryReading();
            long allocated0 = 0;
            int gen0 = 0, gen1 = 0, gen2 = 0;
            if (gated)
            {
                mem.liveStart = GC.GetTotalMemory(true);
                mem.peakInUse = mem.liveStart;
                allocated0 = GC.GetTotalAllocatedBytes(true);
                gen0 = GC.CollectionCount(0);
                gen1 = GC.CollectionCount(1);
                gen2 = GC.CollectionCount(2);
            }
            var watch = gated ? new ProgressWatch(St(), STUCK_AFTER) : null;
            var t0 = Stopwatch.StartNew();
            double lastReport = 0;
            var lastChange = new Dictionary<string, (string key, double since)>();
            int stuckReports = 0;

            for (int i = 0; i < minutes * 60 * 30; i++)
            {
                sim.Tick();
                sim.DrainEffects();
                var events = St().events;
                for (int k = 0; k < events.Count; k++)
                {
                    var ev = events[k];
                    if (!ev.resolved && St().time - ev.createdAt > 6) cmd.ResolveEvent(ev.id, ev.options[(ev.id.Length + i) % ev.options.Count].id);
                }
                if (i % 30 == 0)
                {
                    foreach (var t in St().trucks.ValuesInPlace)
                    {
                        if (!t.spawned) continue;
                        string key = $"{t.status}|{Js.Fixed(t.pts[0].x, 0)},{Js.Fixed(t.pts[0].z, 0)}|{t.cargo.Count}";
                        if (!lastChange.TryGetValue(t.id, out var prev) || prev.key != key) lastChange[t.id] = (key, St().time);
                    }
                    foreach (var f in St().forklifts.ValuesInPlace)
                    {
                        string key = $"{f.status}|{Js.Fixed(f.x, 0)},{Js.Fixed(f.z, 0)}|{f.taskId ?? "null"}|{f.stepIndex}";
                        if (!lastChange.TryGetValue(f.id, out var prev) || prev.key != key) lastChange[f.id] = (key, St().time);
                    }
                    // --gate: the invariants once a sim second (as the traffic check), and the managed heap in use
                    if (gated)
                    {
                        var bad = Invariants.CheckInvariants(St());
                        if (bad.Count > 0) gate.Violations($"d{St().day} {Format.ClockString(St().time)}", bad);
                        mem.peakInUse = Math.Max(mem.peakInUse, GC.GetTotalMemory(false));
                    }
                }
                // --gate: the yard as the career check watches it, every ten sim seconds (one finding a spell)
                if (gated && i % 300 == 0)
                {
                    var seen = watch.Observe(St());
                    if (seen?.kind == WatchKind.stuck) gate.YardStuck($"d{St().day} {Format.ClockString(St().time)}: nothing finished since {Format.ClockString(seen.since)}; waiting: {string.Join(", ", seen.trucks.Select(w => $"{w.id} {w.status}"))}");
                }
                if (St().time - lastReport >= 120)
                {
                    lastReport = St().time;
                    var s = St();
                    var L = Site.GetLayout(s);
                    var by = new JObject();
                    foreach (var t in s.trucks.ValuesInPlace) if (t.spawned) by[t.status.ToString()] = ((double?)by[t.status.ToString()] ?? 0) + 1;
                    string fl = string.Join(" ", s.forklifts.Values.Select(f => $"{f.id}:{f.status}:{Js.Fixed(f.battery, 0)}%"));
                    var reasons = new JObject();
                    foreach (var p in s.tasks.ValuesInPlace)
                    {
                        if (p.status != TaskStatus.pending) continue;
                        string k = $"{p.type}:{(string.IsNullOrEmpty(p.blockedReason) ? "ok" : p.blockedReason)}";
                        reasons[k] = ((double?)reasons[k] ?? 0) + 1;
                    }
                    var c = Helpers.StorageCounts(s, L);
                    Console.WriteLine(
                        $"[{Format.ClockString(s.time)} d{s.day}] cash=${S(JsMath.Round(s.economy.cash))} rev={S(JsMath.Round(s.economy.revenueTotal))} cost={S(JsMath.Round(s.economy.costsTotal))} pen={S(JsMath.Round(s.economy.penaltiesTotal))} rep={Js.Fixed(s.reputation, 1)} lvl={s.progress.level} xp={S(s.progress.xp)} onTime={Js.Fixed(MetricsSystem.OnTimeRate(s) * 100, 1)}% stock={S(Helpers.StockOnHand(s, L))} util={c.used}/{c.capacity} thr={MetricsSystem.ThroughputPerHour(s)}/h turn={Js.Fixed(MetricsSystem.Average(s.metrics.turnaroundSamples), 0)}min dock={Js.Fixed(MetricsSystem.DockUtilization(s) * 100, 0)}% fl={Js.Fixed(MetricsSystem.ForkliftUtilization(s) * 100, 0)}%");
                    Console.WriteLine($"     trucks {JsJson.Stringify(by)} | {fl}");
                    Console.WriteLine($"     pending {JsJson.Stringify(reasons)} | pallets={s.pallets.Count} tasks={s.tasks.Count} ships={s.shipments.Count} events={s.events.Count}");
                    foreach (var kv in lastChange)
                    {
                        string id = kv.Key;
                        var st = kv.Value;
                        bool idle = st.key.StartsWith("idle", StringComparison.Ordinal) || st.key.StartsWith("charging", StringComparison.Ordinal) || st.key.Contains("queued") || st.key.StartsWith("waitingAtGate", StringComparison.Ordinal);
                        if (s.time - st.since > 300 && !idle && (s.trucks[id] != null || s.forklifts[id] != null))
                        {
                            Console.WriteLine($"     STUCK? {id} {st.key} for {Js.Fixed(s.time - st.since, 0)}s {s.trucks[id]?.note ?? ""}");
                            stuckReports++;
                            gate.Stuck(id);
                        }
                    }
                }
                if (St().gameOver)
                {
                    Console.WriteLine("GAME OVER");
                    break;
                }
            }
            var tpm = SlottingSystem.TravelPerMove(St());
            Console.WriteLine($"travel per pallet move: today {(tpm.today != null ? Js.Fixed(tpm.today.Value, 1) : "—")} m over {St().metrics.travelMovesToday} moves (yesterday {(tpm.yesterday != null ? Js.Fixed(tpm.yesterday.Value, 1) : "—")} m); re-slots today {St().slotting.movesToday}");
            Console.WriteLine($"done: {S(minutes)} sim minutes in {Js.Fixed(t0.Elapsed.TotalSeconds, 1)}s real; stuck reports={stuckReports}");
            Console.WriteLine(string.Join("\n", St().notifications.Take(14).Select(n => $"  {n.severity}: {n.title} — {n.body}")));
            if (!gated) return 0;

            // --gate: game over, the memory reading (the counts before the closing collection, then the live heap after it)
            // and the verdict
            if (St().gameOver) gate.gameOverAt = $"d{St().day} {Format.ClockString(St().time)} (cash ${S(JsMath.Round(St().economy.cash))})";
            mem.allocated = GC.GetTotalAllocatedBytes(true) - allocated0;
            mem.gen0 = GC.CollectionCount(0) - gen0;
            mem.gen1 = GC.CollectionCount(1) - gen1;
            mem.gen2 = GC.CollectionCount(2) - gen2;
            mem.peakInUse = Math.Max(mem.peakInUse, GC.GetTotalMemory(false));
            mem.liveEnd = GC.GetTotalMemory(true);
            // the run's state must still count as live when the heap is read: a release build may drop it after its last use
            GC.KeepAlive(sim);
            using (var self = Process.GetCurrentProcess()) mem.peakWorkingSet = self.PeakWorkingSet64;
            Console.WriteLine(mem.Line());
            var failures = gate.Failures(mem);
            Console.WriteLine(gate.Verdict(failures));
            return failures.Count > 0 ? 1 : 0;
        }
    }
}
