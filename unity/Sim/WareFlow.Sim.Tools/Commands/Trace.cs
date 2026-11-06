using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Newtonsoft.Json.Linq;

namespace WareFlow.Sim.Tools
{
    /// <summary>
    /// A fingerprint of the state every few ticks of a seeded run, the same as the TypeScript dump's
    /// (unity/Sim/Dump/trace-dump.ts), so the first tick where the port and the original part ways is found:
    ///
    ///   wareflow-sim trace &lt;opening&gt; &lt;seed&gt; [--ticks=259200] [--every=30] [--from=0] [--out=&lt;file&gt;]
    ///                     [--against=&lt;ts.json&gt;] [--state-at=T --state-out=&lt;file&gt;]
    ///   wareflow-sim trace diff &lt;ts-state.json&gt; &lt;cs-state.json&gt;
    ///
    /// Openings as the dump's: `classic`, `unit` (a new career's parcel hub), `site:&lt;id&gt;` (a site opened at level 3) and
    /// `peaks:&lt;scenario&gt;` (a multi-day suite scenario with the career check's player). With `--against`, each fingerprint
    /// is compared with the TypeScript side's as it is made; the first that differs is reported with the members of the
    /// state that differ, and the run stops there (with `--state-out`, writing the canonical state at that tick, for
    /// `trace diff` against the dump's `--state-at` of the same tick). Exit 1 when they differ.
    /// </summary>
    public static class Trace
    {
        sealed class Row
        {
            public long tick;
            public string all;
            public Dictionary<string, string> parts;
        }

        /// <summary>The fingerprint of a state: each top-level member's hash, and the whole one's.</summary>
        static Row Fingerprint(long tick, GameState s)
        {
            var json = (JObject)JsJson.From(s);
            var keys = new List<string>();
            foreach (var p in json.Properties())
            {
                var v = p.Value;
                if (v == null || v.Type == JTokenType.Null) continue;
                if (v.Type == JTokenType.Float && !Js.Finite((double)v)) continue;
                keys.Add(p.Name);
            }
            keys.Sort(string.CompareOrdinal);
            var parts = new Dictionary<string, string>();
            var joined = new List<string>();
            foreach (var k in keys)
            {
                parts[k] = JsJson.Hash(JsJson.Canon(json[k]));
                joined.Add($"{k}={parts[k]}");
            }
            return new Row { tick = tick, all = JsJson.Hash(string.Join(";", joined)), parts = parts };
        }

        static GameState NewSite(string id, int seed)
        {
            var progress = InitialState.EmptyState(seed).progress;
            progress.level = 3;
            return InitialState.CreateSiteState(id, new SiteOpening { seed = seed, time = 0, tick = 0, day = 1, cash = 60000, reputation = 72, progress = progress });
        }

        /// <summary>How one tick is played: the bare simulation, or a peaks scenario's network with its player and staged events.</summary>
        static (Func<Simulation> sim, Action<int> step) Build(string opening, int seed)
        {
            if (opening.StartsWith("peaks:", StringComparison.Ordinal))
            {
                var sc = PeakScenarios.Find(opening.Substring(6));
                if (sc == null) throw new ArgumentException($"no peaks scenario {opening.Substring(6)} ({string.Join(", ", PeakScenarios.Names())})");
                var run = sc.build(seed);
                var stage = sc.stager?.Invoke();
                var staged = new List<string>();
                return (() => run.home, i =>
                {
                    // as the suite plays a run (without its meters, which only read)
                    if (i % 30 == 0 && stage != null) stage(run, staged);
                    run.net.Tick();
                    if (i % 60 == 0) run.net.DrainEffects();
                    run.player.HandleEvents();
                    run.player.CheckAfford();
                    run.player.MaybeOpen(i);
                    run.player.Decide(i);
                });
            }
            GameState state = opening == "classic" ? InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = seed })
                : opening == "unit" ? InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = seed, unit = true })
                : opening.StartsWith("site:", StringComparison.Ordinal) ? NewSite(opening.Substring(5), seed)
                : null;
            if (state == null) throw new ArgumentException($"no opening {opening}");
            var sim = new Simulation(state);
            return (() => sim, i =>
            {
                sim.Tick();
                if (i % 60 == 0) sim.DrainEffects();
            });
        }

        public static int Run(Args a)
        {
            if (a.Pos(0) == "diff") return Diff(a.Pos(1), a.Pos(2));
            string opening = a.Pos(0);
            if (opening == null || a.Pos(1) == null)
            {
                Console.Error.WriteLine("usage: trace <classic|unit|site:<id>|peaks:<scenario>> <seed> [--ticks=N] [--every=30] [--from=0] [--out=<file>] [--against=<ts.json>]");
                return 1;
            }
            int seed = (int)Args.Number(a.Pos(1));
            long ticks = (long)Args.NumberOrMissing(a.Flag("ticks"), 259200);
            int every = (int)Args.NumberOrMissing(a.Flag("every"), 30);
            long from = (long)Args.NumberOrMissing(a.Flag("from"), 0);
            long stateAt = a.Flag("state-at") != null ? (long)Args.Number(a.Flag("state-at")) : -1;
            string stateOut = a.Flag("state-out");
            string outPath = a.Flag("out");
            string againstPath = a.Flag("against");
            Dictionary<long, JObject> against = null;
            if (againstPath != null)
            {
                var ts = JsJson.Parse(File.ReadAllText(againstPath));
                if ((string)ts["opening"] != opening || (int)(double)ts["seed"] != seed)
                    Console.WriteLine($"note: {againstPath} is {(string)ts["opening"]} seed {(double)ts["seed"]}, this run {opening} seed {seed}");
                against = new Dictionary<long, JObject>();
                foreach (JObject r in (JArray)ts["rows"]) against[(long)(double)r["tick"]] = r;
            }
            var (sim, step) = Build(opening, seed);
            var rows = new List<Row>();
            var watch = Stopwatch.StartNew();
            int compared = 0;
            long firstDiff = -1;
            for (long i = 0; i <= ticks; i++)
            {
                bool record = i >= from && (i - from) % every == 0;
                if (record)
                {
                    var row = Fingerprint(i, sim().state);
                    rows.Add(row);
                    if (against != null && against.TryGetValue(i, out var tr))
                    {
                        compared++;
                        if ((string)tr["all"] != row.all)
                        {
                            firstDiff = i;
                            var parts = (JObject)tr["parts"];
                            var differ = new List<string>();
                            var names = new SortedSet<string>(StringComparer.Ordinal);
                            foreach (var p in parts.Properties()) names.Add(p.Name);
                            foreach (var k in row.parts.Keys) names.Add(k);
                            foreach (var k in names)
                            {
                                string x = (string)parts[k];
                                row.parts.TryGetValue(k, out var y);
                                if (x != y) differ.Add(x == null ? $"{k} (only in C#)" : y == null ? $"{k} (only in TypeScript)" : k);
                            }
                            var st = sim().state;
                            long before = i - every;
                            Console.WriteLine($"FIRST DIFFERENCE at tick {i} (d{st.day} {Format.ClockString(st.time)}; the fingerprints matched {(before >= from ? $"at tick {before}" : "nowhere before")}): {string.Join(", ", differ)}");
                            Console.WriteLine($"  narrow it down: both sides with --from={Math.Max(from, before)} --every=1 --ticks={i}, then --state-at=<tick> --state-out=<file> on both and `trace diff`");
                            if (stateOut != null && stateAt < 0)
                            {
                                File.WriteAllText(stateOut, JsJson.Canon(JsJson.From(st)));
                                Console.WriteLine($"  wrote the C# state at tick {i} to {stateOut}");
                            }
                            break;
                        }
                    }
                }
                if (i == stateAt && stateOut != null)
                {
                    File.WriteAllText(stateOut, JsJson.Canon(JsJson.From(sim().state)));
                    Console.WriteLine($"wrote the state at tick {i} to {stateOut}");
                }
                if (i < ticks) step((int)i);
            }
            if (outPath != null)
            {
                var o = new JObject
                {
                    ["side"] = "csharp",
                    ["opening"] = opening,
                    ["seed"] = seed,
                    ["ticks"] = ticks,
                    ["every"] = every,
                    ["rows"] = new JArray(rows.ConvertAll(r => (JToken)new JObject { ["tick"] = r.tick, ["all"] = r.all, ["parts"] = JObject.FromObject(r.parts) })),
                };
                File.WriteAllText(outPath, JsJson.Stringify(o));
            }
            var s = sim().state;
            Console.WriteLine($"{opening} seed {seed}: {rows.Count} fingerprints to tick {s.tick} in {Js.Fixed(watch.Elapsed.TotalSeconds, 1)} s ({s.progress.shipmentsCompleted} shipments, cash {Js.S(JsMath.Round(s.economy.cash))}){(outPath != null ? $"; wrote {outPath}" : "")}");
            if (against != null)
            {
                if (firstDiff < 0) Console.WriteLine($"identical to the TypeScript game at all {compared} fingerprints compared{(compared < rows.Count ? $" (of {rows.Count}; the TypeScript trace has fewer)" : "")}");
                return firstDiff < 0 && compared > 0 ? 0 : 1;
            }
            return 0;
        }

        /// <summary>Two canonical states (the dump's and this side's) compared path by path: what differs, at most 40.</summary>
        static int Diff(string tsPath, string csPath)
        {
            if (tsPath == null || csPath == null)
            {
                Console.Error.WriteLine("usage: trace diff <ts-state.json> <cs-state.json>");
                return 1;
            }
            var d = StateDiff.Diff(JsJson.Parse(File.ReadAllText(tsPath)), JsJson.Parse(File.ReadAllText(csPath)), 40);
            if (d.Count == 0)
            {
                Console.WriteLine("the two states are the same");
                return 0;
            }
            Console.WriteLine($"{d.Count}{(d.Count >= 40 ? "+" : "")} difference(s), TypeScript first:");
            foreach (var l in d) Console.WriteLine("  " + l);
            return 1;
        }
    }

    /// <summary>JSON values compared as the port's tests compare them: numbers exactly, objects key by key, a missing member the same as null.</summary>
    public static class StateDiff
    {
        static bool IsNullish(JToken t) => t == null || t.Type == JTokenType.Null || t.Type == JTokenType.Undefined;

        static string Show(JToken t)
        {
            if (t == null) return "(missing)";
            var s = JsJson.Stringify(t);
            return s.Length > 120 ? s.Substring(0, 117) + "..." : s;
        }

        public static List<string> Diff(JToken expected, JToken actual, int max = 20)
        {
            var o = new List<string>();
            Walk(expected, actual, "$", o, max);
            return o;
        }

        static void Walk(JToken e, JToken a, string path, List<string> o, int max)
        {
            if (o.Count >= max) return;
            if (IsNullish(e) && IsNullish(a)) return;
            if (IsNullish(e) || IsNullish(a))
            {
                o.Add($"{path}: {Show(e)} vs {Show(a)}");
                return;
            }
            bool en = e.Type == JTokenType.Integer || e.Type == JTokenType.Float;
            bool an = a.Type == JTokenType.Integer || a.Type == JTokenType.Float;
            if (en && an)
            {
                double x = (double)e;
                double y = (double)a;
                if (!(x == y || (double.IsNaN(x) && double.IsNaN(y)))) o.Add($"{path}: {Js.S(x)} vs {Js.S(y)} (diff {Js.S(y - x)})");
                return;
            }
            if (e.Type != a.Type)
            {
                o.Add($"{path}: {e.Type} {Show(e)} vs {a.Type} {Show(a)}");
                return;
            }
            switch (e)
            {
                case JObject eo:
                {
                    var ao = (JObject)a;
                    foreach (var p in eo.Properties()) Walk(p.Value, ao[p.Name], $"{path}.{p.Name}", o, max);
                    foreach (var p in ao.Properties())
                        if (!eo.ContainsKey(p.Name) && !IsNullish(p.Value) && o.Count < max) o.Add($"{path}.{p.Name}: (missing) vs {Show(p.Value)}");
                    return;
                }
                case JArray ea:
                {
                    var aa = (JArray)a;
                    if (ea.Count != aa.Count && o.Count < max) o.Add($"{path}: {ea.Count} items vs {aa.Count}");
                    for (int i = 0; i < Math.Min(ea.Count, aa.Count); i++) Walk(ea[i], aa[i], $"{path}[{i}]", o, max);
                    return;
                }
                default:
                    if (!JToken.DeepEquals(e, a)) o.Add($"{path}: {Show(e)} vs {Show(a)}");
                    return;
            }
        }
    }
}
