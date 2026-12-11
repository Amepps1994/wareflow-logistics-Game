using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;
using Xunit.Sdk;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// The C# harness (Ported/Harness.cs) against tests/harness.ts on the TypeScript game: the same openings run the same
    /// steps and land on the same tick, with the same effects left undrained, what run() returned, the context's
    /// modifiers, the pallets fillRacks() made, the decisions autoResolve() took, and after every step the state's
    /// fingerprint, its SHA-256 and length compared with JSON.stringify's (Fixtures/harness-ts.json.gz, made by
    /// Dump/harness-dump.ts). There is no tests/invariants.test.ts or harness test in the original; these and
    /// InvariantsTests are the check that the helpers the ported tests stand on work as the originals do.
    /// </summary>
    public class HarnessTests
    {
        static JToken Dump => Fixture.Load("harness-ts.json");

        /// <summary>The dump's OPENINGS, as harness() is asked for them.</summary>
        static SimHarness Opening(string name)
        {
            switch (name)
            {
                case "default": return Create();
                case "unit": return Create(start: "unit");
                case "tutorial": return Create(tutorial: true);
                case "classic-3": return Create(start: "classic", seed: 3);
                case "tutorial-unit-11": return Create(tutorial: true, seed: 11, start: "unit");
                default: throw new ArgumentException($"no opening called {name}");
            }
        }

        /// <summary>
        /// The fingerprint as the dump records it: read back, written in the canonical form (<see cref="Canonical"/>), and
        /// the SHA-256 of that form's UTF-8 with its length in UTF-16 units.
        /// </summary>
        internal static JObject Print(object s)
        {
            JToken parsed;
            using (var reader = new JsonTextReader(new StringReader(Fingerprint(s))) { FloatParseHandling = FloatParseHandling.Double, DateParseHandling = DateParseHandling.None })
                parsed = JToken.ReadFrom(reader);
            string t = Canonical(parsed);
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(t));
            var hex = new StringBuilder();
            foreach (var b in hash) hex.Append(b.ToString("x2"));
            return new JObject { ["sha"] = hex.ToString(), ["length"] = t.Length };
        }

        /// <summary>
        /// The dump's canon(): a JSON value with every object's keys sorted by UTF-16 code units and its null members left
        /// out, numbers and strings as JSON.stringify writes them. The C# state writes its members in declaration order and
        /// leaves an optional member out when it is null, where the TypeScript game keeps the order its objects were built in
        /// and writes `holdX: null`; in this form the same values read the same.
        /// </summary>
        internal static string Canonical(JToken t)
        {
            var sb = new StringBuilder();
            Canon(t, sb);
            return sb.ToString();
        }

        static void Canon(JToken t, StringBuilder sb)
        {
            switch (t)
            {
                case JObject o:
                {
                    var keys = new List<string>();
                    foreach (var p in o.Properties())
                        if (p.Value.Type != JTokenType.Null && p.Value.Type != JTokenType.Undefined) keys.Add(p.Name);
                    keys.Sort(string.CompareOrdinal);
                    sb.Append('{');
                    for (int i = 0; i < keys.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        sb.Append(Stringify(keys[i])).Append(':');
                        Canon(o[keys[i]], sb);
                    }
                    sb.Append('}');
                    return;
                }
                case JArray a:
                {
                    sb.Append('[');
                    for (int i = 0; i < a.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        Canon(a[i], sb);
                    }
                    sb.Append(']');
                    return;
                }
                default:
                    sb.Append(Stringify(t));
                    return;
            }
        }

        static JArray Strings(IEnumerable<string> xs)
        {
            var a = new JArray();
            foreach (var x in xs) a.Add(x == null ? JValue.CreateNull() : new JValue(x));
            return a;
        }

        static void Same(JToken expected, JToken actual, string what)
        {
            var d = Fixture.Diff(expected, actual, 30);
            if (d.Count > 0) throw new XunitException($"{what} differs from the TypeScript harness:\n  " + string.Join("\n  ", d));
        }

        public static IEnumerable<object[]> Openings()
        {
            foreach (var p in ((JObject)Dump["runs"]).Properties()) yield return new object[] { p.Name };
        }

        /// <summary>
        /// The runs compared with the C# game's own recording (harness-cs.json, its "runs") instead of the TypeScript
        /// harness's, because the C# game plays them differently on purpose (Andrew's decision D-PARITY (b)): the guided
        /// shift's openings, left on the welcome card. Their fingerprints are the original's but for TutorialState.stepAt and
        /// the shift's own wait for a door, TutorialState.ownAssignWait (both noted at the first tutorial check, tick 11),
        /// until the step has waited half an hour (tick 5441), when the shift hands the yard to the autopilot
        /// (SimTests.CS_CASES says what and why), in the quiet-run step; every run's other
        /// readings (ticks, effects, what run() returned, the modifiers, the racks filled) are the original's. The realistic
        /// operations pass (round 4: the dock routine, the pre-use checks, rest breaks, the small hours and the cold chain)
        /// moves the other three runs, the decisions' openings and the spread state too: the trucks are held at their doors
        /// a little longer and the floor plays out differently from the first truck to dock, so their prints are the C#
        /// game's (CS_DECISIONS; the spread and the classic unit are recorded beside the runs).
        /// </summary>
        static readonly HashSet<string> CS_RUNS = new HashSet<string> { "tutorial", "tutorial-unit-11", "default", "unit", "classic-3" };

        /// <summary>The guided runs: their recordings are the original's until the hand-over (TheGuidedRunsAreTheOriginalsUntilTheHandover).</summary>
        static readonly HashSet<string> GUIDED_RUNS = new HashSet<string> { "tutorial", "tutorial-unit-11" };

        /// <summary>The decisions' openings compared with the C# game's own recording (harness-cs.json, its "decisions").</summary>
        static readonly HashSet<string> CS_DECISIONS = new HashSet<string> { "default", "unit", "classic-3" };
        const string CS_FIXTURE = "harness-cs.json";

        /// <summary>A run's steps: the TypeScript harness's, or for one of <see cref="CS_RUNS"/> the C# game's own recording.</summary>
        static JArray WantedRun(string name) => (JArray)(CS_RUNS.Contains(name) ? Fixture.Load(CS_FIXTURE)["runs"] : Dump["runs"])[name];

        [Theory]
        [MemberData(nameof(Openings))]
        public void RunsAsTheTypeScriptHarnessDoes(string name)
        {
            var (steps, filled, again) = Run(name);
            var want = WantedRun(name);
            Assert.Equal(want.Count, steps.Count);
            for (int i = 0; i < want.Count; i++) Same(want[i], steps[i], $"{name}, step {want[i]["name"]}{(CS_RUNS.Contains(name) ? " (against the C# game's own recording)" : "")}");
            Assert.NotEmpty(filled);
            Assert.Empty(again);
        }

        /// <summary>Records the C# game's own steps of the runs in <see cref="CS_RUNS"/> (Fixtures/harness-cs.json.gz).</summary>
        [Fact(Skip = Fixture.RECORD)]
        public void RecordTheCSharpGamesOwnHarnessRuns()
        {
            var runs = new JObject();
            foreach (var name in CS_RUNS) runs[name] = Run(name).steps;
            var decisions = new JObject();
            foreach (var name in CS_DECISIONS) decisions[name] = Decisions(name).steps;
            Fixture.WriteRecording(CS_FIXTURE, new JObject { ["runs"] = runs, ["classicUnit"] = ClassicUnitSteps(), ["decisions"] = decisions, ["spread"] = SpreadPrints().got });
        }

        /// <summary>
        /// The guided runs' own recordings are the TypeScript harness's at every step before the shift hands the yard over:
        /// every reading but the print as recorded, and the print as the run gives it without the times the C# game keeps for
        /// the shift's wait (TutorialState.stepAt, handoverAt and ownAssignWait, which the original has not, and which the
        /// recorded print, a hash, cannot leave out).
        /// </summary>
        [Fact]
        public void TheGuidedRunsAreTheOriginalsUntilTheHandover()
        {
            foreach (var name in GUIDED_RUNS)
            {
                int handover = Fixture.HandoverTick(Opening(name).s);
                var ts = (JArray)Dump["runs"][name];
                var cs = WantedRun(name);
                var (steps, _, _) = Run(name, true);
                int n = 0;
                for (int i = 0; i < ts.Count && (int)ts[i]["tick"] < handover; i++)
                {
                    string what = $"{name}, step {ts[i]["name"]}, before the hand-over at tick {handover}";
                    var recorded = (JObject)cs[i].DeepClone();
                    var want = (JObject)ts[i].DeepClone();
                    recorded.Remove("print");
                    want.Remove("print");
                    Same(want, recorded, $"{what} (the C# game's own recording)");
                    Same(ts[i]["print"], steps[i]["print"], $"{what} (its print without the shift's wait times)");
                    n++;
                }
                Assert.True(n >= 8, $"{name}: {n} steps before the hand-over");
            }
        }

        /// <summary>
        /// The state's print without the times the C# game keeps for the guided shift's wait (TutorialState.stepAt and
        /// handoverAt) and its own trucks' wait for a door (ownAssignWait, noted from the shift's first check), and with the
        /// XP curve's version the original writes (Fixture.TS_XP_CURVE; the C# game's is 3 since audit 2.10).
        /// </summary>
        static JObject PrintWithoutShiftWait(GameState s)
        {
            double? stepAt = s.tutorial.stepAt, handoverAt = s.tutorial.handoverAt, own = s.tutorial.ownAssignWait;
            int? curve = s.progress.xpCurve;
            s.tutorial.stepAt = null;
            s.tutorial.handoverAt = null;
            s.tutorial.ownAssignWait = null;
            s.progress.xpCurve = Fixture.TS_XP_CURVE;
            var p = Print(s);
            s.tutorial.stepAt = stepAt;
            s.tutorial.handoverAt = handoverAt;
            s.tutorial.ownAssignWait = own;
            s.progress.xpCurve = curve;
            return p;
        }

        /// <summary>
        /// The dump's run of an opening: each harness helper in turn, the state's print and the helper's answer after each
        /// (with <paramref name="withoutShiftWait"/>, the print without the guided shift's wait times: PrintWithoutShiftWait).
        /// </summary>
        static (JArray steps, List<Pallet> filled, List<Pallet> again) Run(string name, bool withoutShiftWait = false)
        {
            var h = Opening(name);
            var steps = new JArray();
            void At(string step, JObject extra = null)
            {
                var o = new JObject { ["name"] = step, ["tick"] = h.s.tick, ["effects"] = h.sim.effects.Count, ["print"] = withoutShiftWait ? PrintWithoutShiftWait(h.s) : Print(h.s) };
                if (extra != null) foreach (var p in extra.Properties()) o[p.Name] = p.Value;
                steps.Add(o);
            }
            At("open", new JObject { ["racks"] = h.L().rackSlotIds.Count, ["mods"] = Fixture.ToJson(h.Ctx().mods), ["dt"] = h.Ctx().dt });
            // 0.15 s is 4.5 ticks: Math.round makes it 5 (a banker's rounding 4); 1.75 s is 52.5, made 53
            At("half-tick", new JObject { ["ret"] = h.Run(0.15) });
            At("half-tick-2", new JObject { ["ret"] = h.Run(1.75) });
            At("until-tick", new JObject { ["ret"] = h.Run(60, () => h.s.tick >= 437) });
            At("until-never", new JObject { ["ret"] = h.Run(20, () => false) });
            At("until-at-once", new JObject { ["ret"] = h.Run(20, () => true) });
            At("zero", new JObject { ["ret"] = h.Run(0) });
            At("zero-until", new JObject { ["ret"] = h.Run(0, () => h.s.tick % 2 == 0) });
            At("minute", new JObject { ["ret"] = h.Run(60) });
            Quiet(h.s);
            var contracts = new JArray();
            foreach (var c in h.s.contracts.active.Values) contracts.Add(new JArray(c.id, c.nextInAt, c.nextOutAt));
            At("quiet", new JObject { ["nextEventAt"] = h.s.scheduler.nextEventAt, ["nextOfferAt"] = h.s.contracts.nextOfferAt, ["contracts"] = contracts });
            At("quiet-run", new JObject { ["ret"] = h.Run(900) });
            var filled = FillRacks(h);
            var pallets = new JArray();
            foreach (var p in filled) pallets.Add(new JArray(p.id, p.sku, p.units, p.lot, p.variant, ((PalletInSlot)p.loc).slotId));
            At("fill", new JObject { ["pallets"] = pallets, ["invariants"] = Strings(Invariants.CheckInvariants(h.s)) });
            var again = FillRacks(h, "WTR-24");
            At("fill-again", new JObject { ["pallets"] = Strings(again.Map(p => p.id)) });
            bool ret = h.Run(300);
            At("fill-run", new JObject { ["ret"] = ret, ["invariants"] = Strings(Invariants.CheckInvariants(h.s)), ["mods"] = Fixture.ToJson(h.Ctx().mods) });
            return (steps, filled, again);
        }

        public static IEnumerable<object[]> DecisionOpenings()
        {
            foreach (var p in ((JObject)Dump["decisions"]).Properties()) yield return new object[] { p.Name };
        }

        [Theory]
        [MemberData(nameof(DecisionOpenings))]
        public void ResolvesTheOpenDecisionsAsTheTypeScriptHarnessDoes(string name)
        {
            var (steps, found) = Decisions(name);
            var want = (JArray)(CS_DECISIONS.Contains(name) ? Fixture.Load(CS_FIXTURE)["decisions"] : Dump["decisions"])[name];
            Assert.Equal(want.Count, steps.Count);
            for (int i = 0; i < want.Count; i++) Same(want[i], steps[i], $"{name}, step {want[i]["name"]}{(CS_DECISIONS.Contains(name) ? " (against the C# game's own recording)" : "")}");
            Assert.True(found, "the set-up: a decision came up");
        }

        /// <summary>The dump's decisions run of an opening: until a decision is open, resolved, run on, resolved again.</summary>
        static (JArray steps, bool found) Decisions(string name)
        {
            var h = Opening(name);
            JArray Open()
            {
                var a = new JArray();
                foreach (var e in h.s.events) if (!e.resolved) a.Add(new JArray(e.id, e.defaultOption));
                return a;
            }
            var steps = new JArray();
            bool found = h.Run(6 * 3600, () => h.s.events.Any(e => !e.resolved));
            steps.Add(new JObject { ["name"] = "found", ["ret"] = found, ["tick"] = h.s.tick, ["open"] = Open(), ["print"] = Print(h.s) });
            AutoResolve(h);
            var events = new JArray();
            foreach (var e in h.s.events) events.Add(new JArray(e.id, e.resolved));
            steps.Add(new JObject { ["name"] = "resolved", ["tick"] = h.s.tick, ["open"] = Open(), ["events"] = events, ["print"] = Print(h.s) });
            bool ret = h.Run(120);
            steps.Add(new JObject { ["name"] = "after", ["ret"] = ret, ["tick"] = h.s.tick, ["print"] = Print(h.s), ["invariants"] = Strings(Invariants.CheckInvariants(h.s)) });
            // a second pass with nothing open does nothing
            AutoResolve(h);
            steps.Add(new JObject { ["name"] = "again", ["tick"] = h.s.tick, ["print"] = Print(h.s) });
            return (steps, found);
        }

        /// <summary>The classic unit's steps: converted, then run for 900 sim seconds.</summary>
        static JArray ClassicUnitSteps()
        {
            var h = Create(start: "unit");
            var back = ClassicUnit(h.s);
            var steps = new JArray { new JObject { ["name"] = "converted", ["same"] = ReferenceEquals(back, h.s), ["print"] = Print(h.s) } };
            bool ret = h.Run(900);
            steps.Add(new JObject { ["name"] = "run", ["ret"] = ret, ["tick"] = h.s.tick, ["print"] = Print(h.s), ["invariants"] = Strings(Invariants.CheckInvariants(h.s)) });
            return steps;
        }

        /// <summary>
        /// The classic unit as the TypeScript harness makes it, converted and then run, against the C# game's own recording
        /// (harness-cs.json, its "classicUnit"): its run has a late shipment, which the reputation rule of 2.3 grades
        /// (SimTests.REPUTATION_RULE_CASES), so its print after the run is the C# game's; the converted step, and every reading
        /// but that print, are the original's (checked against the TypeScript harness below).
        /// </summary>
        [Fact]
        public void MakesTheClassicUnitAsTheTypeScriptHarnessDoes()
        {
            var steps = ClassicUnitSteps();
            Same(Fixture.Load(CS_FIXTURE)["classicUnit"], steps, "the classic unit (against the C# game's own recording)");
            var ts = (JArray)Dump["classicUnit"];
            // (the converted print is the C# game's from round 4: the unit's opening books its first trucks with slots that
            // allow for the dock routine; the conversion's other readings are the original's)
            foreach (var key in new[] { "name", "same" }) Same(ts[0][key], steps[0][key], $"the classic unit, converted, {key}");
            foreach (var key in new[] { "name", "ret", "tick", "invariants" }) Same(ts[1][key], steps[1][key], $"the classic unit's run, {key}");
        }

        /// <summary>The dump's spread prints: a game half a minute in, whole and with a member replaced or added.</summary>
        static (JObject got, GameState s) SpreadPrints()
        {
            var h = Create();
            h.Run(30);
            var got = new JObject
            {
                ["whole"] = Print(h.s),
                ["traffic"] = Print(Spread(h.s, "traffic", new JObject { ["buckets"] = new JArray() })),
                ["maintenance"] = Print(Spread(h.s, "maintenance", Create(seed: 9).s.maintenance)),
                ["added"] = Print(Spread(h.s, "extra", 1.5)),
            };
            return (got, h.s);
        }

        /// <summary>
        /// The spread fingerprints against the C# game's own recording (harness-cs.json, its "spread"): half a minute into the
        /// default opening the realistic operations pass (round 4) has already moved the state, so its prints are the C#
        /// game's; the spreading itself is the original's (a member replaced, one added, the state left as it was).
        /// </summary>
        [Fact]
        public void FingerprintsASpreadStateAsTheTypeScriptHarnessDoes()
        {
            var (got, s) = SpreadPrints();
            var before = Fingerprint(s);
            Same(Fixture.Load(CS_FIXTURE)["spread"], got, "the spread fingerprints (against the C# game's own recording)");
            Assert.Equal(before, Fingerprint(s));
            Assert.NotEqual(before, Fingerprint(Spread(s, "extra", 1.5)));
        }

        /// <summary>
        /// Numbers as String(x) and JSON.stringify(x) print them in the TypeScript game, from 5e-324 to 1.8e308, through every
        /// switch between plain decimals and the exponent form: Js.S (the simulation's `${x}`) and the fingerprint's numbers.
        /// </summary>
        [Fact]
        public void PrintsNumbersAsJavaScriptDoes()
        {
            var bad = new List<string>();
            var nums = (JArray)Dump["numbers"];
            Assert.True(nums.Count > 2500);
            foreach (JArray n in nums)
            {
                double x = double.Parse((string)n[0], System.Globalization.CultureInfo.InvariantCulture);
                if (Js.S(x) != (string)n[1]) bad.Add($"Js.S({x:R}) is {Js.S(x)}, String(x) {n[1]}");
                if (Stringify(x) != (string)n[2]) bad.Add($"Stringify({x:R}) is {Stringify(x)}, JSON.stringify(x) {n[2]}");
            }
            Assert.True(bad.Count == 0, $"{bad.Count} numbers print otherwise:\n  " + string.Join("\n  ", bad.GetRange(0, Math.Min(20, bad.Count))));
            Assert.Equal("0", Js.S(-0.0));
            Assert.Equal("-Infinity", Js.S(double.NegativeInfinity));
            Assert.Equal("NaN", Js.S(double.NaN));
            Assert.Equal("null", Stringify(double.NaN));
        }

        /// <summary>JSON.stringify's own output for the same values (written down from Node 26).</summary>
        [Fact]
        public void StringifiesAsJavaScriptDoes()
        {
            // JSON.stringify({ b: 1, 2: 2, a: [1.5, NaN, Infinity, -0, 1e21, 1e-7, 0.1 + 0.2, 123456789012, -1e-300], 10: null, s: '...', '01': true, t: false })
            var o = new JObject
            {
                ["b"] = 1,
                ["2"] = 2,
                ["a"] = new JArray(1.5, double.NaN, double.PositiveInfinity, -0.0, 1e21, 1e-7, 0.1 + 0.2, 123456789012L, -1e-300),
                ["10"] = null,
                ["s"] = "q\"\\\b\f\n\r\t\u0001\u001f\u007f\u2028 \ud800 \ud83d\ude00 \u00e9",
                ["01"] = true,
                ["t"] = false,
            };
            Assert.Equal("{\"2\":2,\"10\":null,\"b\":1,\"a\":[1.5,null,null,0,1e+21,1e-7,0.30000000000000004,123456789012,-1e-300],\"s\":\"q\\\"\\\\\\b\\f\\n\\r\\t\\u0001\\u001f\u007f\u2028 \\ud800 \ud83d\ude00 \u00e9\",\"01\":true,\"t\":false}", Stringify(o));
            Assert.Equal("null", Stringify(null));
            Assert.Equal("[]", Stringify(new List<int>()));
            Assert.Equal("\"x\"", Stringify("x"));
        }

        [Fact]
        public void OpensTheGameItIsAskedFor()
        {
            Assert.Equal(Fingerprint(InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 })), Fingerprint(Create().s));
            Assert.Equal(Fingerprint(InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481, unit = true })), Fingerprint(Create(start: "unit").s));
            Assert.Equal(Fingerprint(Create(tutorial: true, seed: 11, start: "unit").s), Fingerprint(Create(new NewGameOptions { tutorial = true, seed = 11, unit = true }).s));
            Assert.Equal(Fingerprint(Create().s), Fingerprint(Create(new NewGameOptions()).s));
            Assert.Equal(Fingerprint(Create(start: "classic").s), Fingerprint(Create().s));
            Assert.NotEqual(Fingerprint(Create(seed: 77).s), Fingerprint(Create(seed: 78).s));
            Assert.True(Create(tutorial: true).s.tutorial.active);
            Assert.False(Create().s.tutorial.active);
            Assert.Throws<ArgumentException>(() => Create(start: "hub"));
            // the commands and the context act on the harness's own simulation
            var h = Create();
            Assert.Same(h.s, h.sim.state);
            Assert.Same(h.s, h.Ctx().s);
            Assert.Same(h.sim.effects, h.Ctx().fx);
            Assert.Same(h.L(), h.Ctx().L);
            var next = Create(seed: 5).s;
            h.sim.state = next;
            Assert.Same(next, h.s);
            Assert.Same(next, h.Ctx().s);
        }
    }
}
