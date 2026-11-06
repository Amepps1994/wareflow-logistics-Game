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
    ///   soak [simMinutes=60] [upgrades=a,b] [seed=20481] [storage=nearest|demand|grouped] [level]
    /// </summary>
    public static class Soak
    {
        static string S(double x) => Js.S(x);

        public static int Run(Args a)
        {
            var argv = a.all;
            string Arg(int i) => i < argv.Length ? argv[i] : null;
            double minutes = Args.NumberOrMissing(Arg(0), 60);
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
            return 0;
        }
    }
}
