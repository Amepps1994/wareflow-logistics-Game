using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WareFlow.Sim;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// Reads the fixtures the TypeScript game dumped (Fixtures/*.json.gz, made by the scripts in unity/Sim/Dump) and
    /// compares the C# port's own values with them: numbers exactly (the port computes the same doubles), objects key by
    /// key whatever their order, a missing member the same as null. The few cases the C# game plays differently on purpose
    /// are compared with its own recordings instead (Fixtures/*-cs.json.gz: <see cref="Shots"/>, <see cref="WriteRecording"/>).
    /// </summary>
    public static class Fixture
    {
        static readonly Dictionary<string, JToken> cache = new Dictionary<string, JToken>();

        /// <summary>A fixture by its name without the .gz ("layout-ts.json").</summary>
        public static JToken Load(string name)
        {
            lock (cache)
            {
                if (cache.TryGetValue(name, out var t)) return t;
                string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".gz");
                using var file = File.OpenRead(path);
                using var gz = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Decompress);
                using var reader = new JsonTextReader(new StreamReader(gz)) { FloatParseHandling = FloatParseHandling.Double, DateParseHandling = DateParseHandling.None };
                t = JToken.ReadFrom(reader);
                cache[name] = t;
                return t;
            }
        }

        static readonly JsonSerializer serializer = JsonSerializer.Create(Json.Settings);

        /// <summary>A C# value as the JSON the TypeScript side would have written for it.</summary>
        public static JToken ToJson(object value) => value == null ? JValue.CreateNull() : JToken.FromObject(value, serializer);

        /// <summary>Differences between what TypeScript produced (`expected`) and the port (`actual`), at most `max` of them.</summary>
        public static List<string> Diff(JToken expected, JToken actual, int max = 20)
        {
            var o = new List<string>();
            Walk(expected, actual, "$", o, max);
            return o;
        }

        public static void Same(JToken expected, JToken actual, string what)
        {
            var d = Diff(expected, actual);
            if (d.Count == 0) return;
            var sb = new StringBuilder();
            sb.AppendLine($"{what}: {d.Count}{(d.Count >= 20 ? "+" : "")} difference(s) from the TypeScript game:");
            foreach (var line in d) sb.AppendLine("  " + line);
            throw new Xunit.Sdk.XunitException(sb.ToString());
        }

        public static void Same(JToken expected, object actual, string what) => Same(expected, ToJson(actual), what);

        static bool IsNullish(JToken t) => t == null || t.Type == JTokenType.Null || t.Type == JTokenType.Undefined;

        static string Show(JToken t)
        {
            if (t == null) return "(missing)";
            var s = t.ToString(Formatting.None);
            return s.Length > 120 ? s.Substring(0, 117) + "..." : s;
        }

        /// <summary>
        /// The XP curve's version as the TypeScript game wrote it into every career (Progress.xpCurve). Audit 2.10 (ECON-XP)
        /// raised the national levels' XP, so the C# game writes Levels.XP_CURVE.version (3) and carries a career's XP over
        /// from 2: a recording made before then shows 2 where the state has 3, and nothing else moves with it until a career
        /// reaches level 5.</summary>
        public const int TS_XP_CURVE = 2;

        static bool XpCurveAsRecorded(string path, JToken e, JToken a) =>
            path.EndsWith(".progress.xpCurve", StringComparison.Ordinal) && e?.Type == JTokenType.Integer && (int)e == TS_XP_CURVE
            && a?.Type == JTokenType.Integer && (int)a == WareFlow.Sim.Config.Levels.XP_CURVE.version;

        static void Walk(JToken e, JToken a, string path, List<string> o, int max)
        {
            if (o.Count >= max) return;
            if (XpCurveAsRecorded(path, e, a)) return;
            if (IsNullish(e) && IsNullish(a)) return;
            if (IsNullish(e) || IsNullish(a))
            {
                o.Add($"{path}: expected {Show(e)}, got {Show(a)}");
                return;
            }
            bool en = e.Type == JTokenType.Integer || e.Type == JTokenType.Float;
            bool an = a.Type == JTokenType.Integer || a.Type == JTokenType.Float;
            if (en && an)
            {
                double x = (double)e;
                double y = (double)a;
                if (!(x == y || (double.IsNaN(x) && double.IsNaN(y)))) o.Add($"{path}: expected {x:R}, got {y:R} (diff {y - x:R})");
                return;
            }
            if (e.Type != a.Type)
            {
                o.Add($"{path}: expected {e.Type} {Show(e)}, got {a.Type} {Show(a)}");
                return;
            }
            switch (e)
            {
                case JObject eo:
                {
                    var ao = (JObject)a;
                    foreach (var p in eo.Properties()) Walk(p.Value, ao[p.Name], $"{path}.{p.Name}", o, max);
                    foreach (var p in ao.Properties())
                        if (!eo.ContainsKey(p.Name) && !IsNullish(p.Value)) o.Add($"{path}.{p.Name}: not in the TypeScript output, got {Show(p.Value)}");
                    return;
                }
                case JArray ea:
                {
                    var aa = (JArray)a;
                    if (ea.Count != aa.Count) o.Add($"{path}: expected {ea.Count} items, got {aa.Count}");
                    for (int i = 0; i < Math.Min(ea.Count, aa.Count); i++) Walk(ea[i], aa[i], $"{path}[{i}]", o, max);
                    return;
                }
                default:
                    if (!JToken.DeepEquals(e, a)) o.Add($"{path}: expected {Show(e)}, got {Show(a)}");
                    return;
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // The C# game's own recordings (Andrew's decision D-PARITY (b): the Unity game may differ from the TypeScript
        // game one reviewed change at a time). A test lists the cases that differ on purpose, with why, and compares
        // those with the C# game's own recording of them (Fixtures/<name>-cs.json.gz) at the TypeScript fixture's ticks;
        // every other case stays on the TypeScript fixture. StorageViewsTests was the first.
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>A case's snapshots: the TypeScript game's, or for one of <paramref name="csCases"/> the C# game's own.</summary>
        public static JArray Shots(string tsFixture, string csFixture, ICollection<string> csCases, string name) =>
            (JArray)Load(csCases.Contains(name) ? csFixture : tsFixture)[name];

        /// <summary>Whose recording a case is compared with, for a failure message.</summary>
        public static string Whose(string tsFixture, string csFixture, ICollection<string> csCases, string name) =>
            csCases.Contains(name) ? $"the C# game's own recording ({csFixture})" : $"the TypeScript game's ({tsFixture})";

        /// <summary>
        /// One case played as the comparisons play a single opening (effects drained every 60 ticks) and read at the
        /// TypeScript fixture's ticks for it: a list of { tick, <paramref name="key"/>: what <paramref name="valueOf"/> reads }.
        /// </summary>
        public static JArray Play(string tsFixture, string name, GameState opening, string key, Func<GameState, JToken> valueOf) =>
            Play((JArray)Load(tsFixture)[name], opening, key, valueOf);

        /// <summary>The same, at the ticks of the TypeScript snapshots given (for a fixture that keeps its cases under a member of its own).</summary>
        public static JArray Play(JArray tsShots, GameState opening, string key, Func<GameState, JToken> valueOf)
        {
            var sim = new Simulation(opening);
            var shots = new JArray();
            int i = 0;
            foreach (var shot in tsShots)
            {
                int at = (int)shot["tick"];
                while (i < at)
                {
                    sim.Tick();
                    if (i % 60 == 0) sim.DrainEffects();
                    i++;
                }
                shots.Add(new JObject { ["tick"] = at, [key] = valueOf(sim.state) });
            }
            return shots;
        }

        /// <summary>
        /// The tick after which a guided opening's shift has handed the yard to the autopilot (ProgressionSystem.TUTORIAL_WAIT_YARD),
        /// played as <see cref="Play(JArray, GameState, string, Func{GameState, JToken})"/> plays it: a snapshot taken at an
        /// earlier tick is from before the hand-over. int.MaxValue if it does not hand over within <paramref name="ticks"/>.
        /// </summary>
        public static int HandoverTick(GameState opening, int ticks = 20000)
        {
            var sim = new Simulation(opening);
            for (int i = 0; i < ticks; i++)
            {
                sim.Tick();
                if (i % 60 == 0) sim.DrainEffects();
                if (sim.state.tutorial.handoverAt != null) return (int)sim.state.tick;
            }
            return int.MaxValue;
        }

        /// <summary>
        /// The C# game's own recording of a guided case is the TypeScript game's at every snapshot before its shift hands the
        /// yard over, ignoring the times the C# game keeps for the shift's wait (TutorialState.stepAt, handoverAt and
        /// ownAssignWait, which the original has not): the hand-over is the change the case was moved to the C# recording for, so nothing before it
        /// may move. Each snapshot is { tick, <paramref name="key"/>: ... } in both (the whole snapshot is compared when
        /// <paramref name="key"/> is null). <paramref name="drop"/>, if given, takes out of both copies the readings a deliberate
        /// change since the port moves before the hand-over too (each such change named where it is passed). Returns how many
        /// were compared (at least one, or it fails).
        /// </summary>
        public static int SameBeforeHandover(JArray tsShots, JArray csShots, string key, int handoverTick, string what, Action<JToken> drop = null)
        {
            int n = 0;
            for (int k = 0; k < tsShots.Count; k++)
            {
                int at = (int)tsShots[k]["tick"];
                if (at >= handoverTick) break;
                if (k >= csShots.Count || (int)csShots[k]["tick"] != at) throw new Xunit.Sdk.XunitException($"{what}: the C# recording has no snapshot {k} at tick {at}");
                var d = Diff(WithoutShiftWait(key == null ? tsShots[k] : tsShots[k][key], drop), WithoutShiftWait(key == null ? csShots[k] : csShots[k][key], drop), 20);
                if (d.Count > 0) throw new Xunit.Sdk.XunitException($"{what}: the C# recording differs from the TypeScript game's at tick {at}, before the hand-over at tick {handoverTick}:\n  " + string.Join("\n  ", d));
                n++;
            }
            if (n == 0) throw new Xunit.Sdk.XunitException($"{what}: no snapshot before the hand-over at tick {handoverTick} to compare");
            return n;
        }

        /// <summary>
        /// <see cref="SameBeforeHandover"/> for each guided case among <paramref name="csCases"/> (one whose opening has the
        /// guided shift running), its snapshots read by <paramref name="tsShots"/> and <paramref name="csShots"/>; there must
        /// be one.
        /// </summary>
        public static void GuidedCasesSameBeforeHandover(IEnumerable<string> csCases, Func<string, GameState> opening, Func<string, JArray> tsShots, Func<string, JArray> csShots, string key, string what, Action<JToken> drop = null)
        {
            int guided = 0;
            foreach (var name in csCases)
            {
                if (!opening(name).tutorial.active) continue;
                guided++;
                SameBeforeHandover(tsShots(name), csShots(name), key, HandoverTick(opening(name)), $"{name} ({what})", drop);
            }
            if (guided == 0) throw new Xunit.Sdk.XunitException($"{what}: no guided case among the C# game's own");
        }

        /// <summary><see cref="GuidedCasesSameBeforeHandover(IEnumerable{string}, Func{string, GameState}, Func{string, JArray}, Func{string, JArray}, string, string)"/> for fixtures that keep each case's snapshots under its name.</summary>
        public static void GuidedCasesSameBeforeHandover(string tsFixture, string csFixture, IEnumerable<string> csCases, Func<string, GameState> opening, string key, Action<JToken> drop = null) =>
            GuidedCasesSameBeforeHandover(csCases, opening, n => (JArray)Load(tsFixture)[n], n => (JArray)Load(csFixture)[n], key, csFixture, drop);

        /// <summary>
        /// A copy of a snapshot without the guided shift's wait times (TutorialState.stepAt and handoverAt) and its own trucks'
        /// wait for a door (ownAssignWait, noted from the shift's first check) wherever a tutorial state is in it.
        /// </summary>
        static JToken WithoutShiftWait(JToken t, Action<JToken> drop = null)
        {
            if (t == null) return null;
            var c = t.DeepClone();
            drop?.Invoke(c);
            var tutorials = new List<JObject>();
            foreach (var x in c.SelectTokens("$..tutorial")) if (x is JObject o) tutorials.Add(o);
            foreach (var o in tutorials)
            {
                o.Remove("stepAt");
                o.Remove("handoverAt");
                o.Remove("ownAssignWait");
            }
            return c;
        }

        /// <summary>Why a recorder is skipped, and how to run it.</summary>
        public const string RECORD =
            "Records a C# game's own fixture: take this Skip off, run it once (dotnet test --filter \"FullyQualifiedName~Record\"), " +
            "put the Skip back and commit the file with what changed and why.";

        /// <summary>Writes a C# game's own recording (gzipped JSON, as the dumps write theirs) into the source tree's Fixtures folder.</summary>
        public static void WriteRecording(string csFixture, JObject cases)
        {
            string path = Path.Combine(SourceFolder(), "Fixtures", csFixture + ".gz");
            using (var file = File.Create(path))
            using (var gz = new GZipStream(file, CompressionLevel.Optimal))
            using (var w = new StreamWriter(gz, new UTF8Encoding(false)))
                w.Write(cases.ToString(Formatting.None));
        }

        /// <summary>This file's folder in the source tree (where the fixtures are kept; the tests read the copies beside the build).</summary>
        static string SourceFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path);

        /// <summary>The keys of a JSON object, in the order it lists them.</summary>
        public static List<string> Keys(JToken obj)
        {
            var o = new List<string>();
            foreach (var p in ((JObject)obj).Properties()) o.Add(p.Name);
            return o;
        }

        public static Vec2 V2(JToken t) => new Vec2((double)t["x"], (double)t["z"]);

        public static List<Vec2> Path2(JToken t)
        {
            var o = new List<Vec2>();
            foreach (var p in (JArray)t) o.Add(V2(p));
            return o;
        }
    }
}
