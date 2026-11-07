using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.UiModel;
using Xunit;
using Xunit.Sdk;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The off-peak advice (UiModel/OffPeakAdvice.cs) against the TypeScript game's (`ui-model/offPeakAdvice.ts`): the
    /// same openings run to the same ticks as the view tests, and the advice the Contracts tab reads (the summary, each
    /// client's card with its cost, waits, forklift loads, verdict and words, the day's lates at the doors, the best
    /// clients and the caveats) compared value for value, on the site as it is and on the same site with its clients'
    /// agreements, workloads and the day's lates varied so that every status, verdict and summary is read
    /// (Fixtures/offPeakAdvice-ts.json.gz, made by Dump/offPeakAdvice-dump.ts). The guided career left untouched is compared
    /// with the C# game's own recording (offPeakAdvice-cs.json.gz): see <see cref="SimTests.CS_CASES"/>.
    /// </summary>
    public class OffPeakAdviceTests
    {
        const string FIXTURE = "offPeakAdvice-ts.json";

        /// <summary>
        /// The cases compared with the C# game's own recording (offPeakAdvice-cs.json) at the same ticks, where the game plays
        /// differently on purpose (SimTests.CS_CASES says what and why): classic-tutorial's clients book trucks from the
        /// yard's handover on, so their cards' waits, loads and lates are their own from then.
        /// </summary>
        static readonly HashSet<string> CS_CASES = SimTests.CS_CASES;
        const string CS_FIXTURE = "offPeakAdvice-cs.json";

        public static IEnumerable<object[]> Scenarios()
        {
            foreach (var p in ((JObject)Fixture.Load(FIXTURE)).Properties()) yield return new object[] { p.Name };
        }

        sealed class Variant
        {
            public string name;
            public double[] scale;
            public bool agreements;
            public bool pressed;
        }

        /// <summary>
        /// The sites the advice is also read on, as the dump's VARIANTS: each active client's deliveries and orders a day
        /// times `scale` (by its place in the list, round again), its agreement varied with `agreements` (by its place: as
        /// it is, off-peak now, asked for from midnight, off-peak now and asked back to any time from midnight), and the
        /// day's lates at the doors raised by PRESSED_FROM with `pressed`.
        /// </summary>
        static readonly Variant[] VARIANTS =
        {
            new Variant { name = "asked", scale = new[] { 1.0 }, agreements = true, pressed = true },
            new Variant { name = "busier", scale = new[] { 2.0 }, agreements = false, pressed = false },
            new Variant { name = "uneven", scale = new[] { 6, 0.5, 2 }, agreements = false, pressed = true },
            new Variant { name = "unevenAsked", scale = new[] { 6, 0.5, 2 }, agreements = true, pressed = false },
            new Variant { name = "jammed", scale = new[] { 20.0 }, agreements = false, pressed = false },
        };

        /// <summary>The advice on the site varied as `v` says; everything changed is put back.</summary>
        static JToken Varied(GameState s, Variant v)
        {
            var active = s.contracts.active.Values.Filter(c => c.status == ContractStatus.active);
            var inPerDay = active.Map(c => c.terms.inPerDay);
            var outPerDay = active.Map(c => c.terms.outPerDay);
            var off = active.Map(c => c.terms.offPeak);
            var change = active.Map(c => c.offPeakChange);
            var late = s.metrics.lateByCause;
            for (int i = 0; i < active.Count; i++)
            {
                var c = active[i];
                double f = v.scale[i % v.scale.Length];
                c.terms.inPerDay *= f;
                c.terms.outPerDay *= f;
                if (!v.agreements) continue;
                if (i % 4 == 1)
                {
                    c.terms.offPeak = true;
                    c.offPeakChange = null;
                }
                else if (i % 4 == 2)
                {
                    c.offPeakChange = new OffPeakChange { on = true, at = s.time };
                }
                else if (i % 4 == 3)
                {
                    c.terms.offPeak = true;
                    c.offPeakChange = new OffPeakChange { on = false, at = s.time };
                }
            }
            if (v.pressed)
            {
                var raised = late != null ? new Dictionary<DelayCause, int>(late) : new Dictionary<DelayCause, int>();
                raised[DelayCause.assign] = raised.Get(DelayCause.assign) + OffPeakViews.PRESSED_FROM;
                s.metrics.lateByCause = raised;
            }
            try
            {
                return J(OffPeakViews.Advice(s));
            }
            finally
            {
                s.metrics.lateByCause = late;
                for (int i = 0; i < active.Count; i++)
                {
                    active[i].terms.inPerDay = inPerDay[i];
                    active[i].terms.outPerDay = outPerDay[i];
                    active[i].terms.offPeak = off[i];
                    active[i].offPeakChange = change[i];
                }
            }
        }

        /// <summary>What the HUD reads, and the variants, as Dump/offPeakAdvice-dump.ts builds them.</summary>
        public static JToken ViewsOf(GameState s)
        {
            var o = new JObject { ["pressedFrom"] = OffPeakViews.PRESSED_FROM, ["advice"] = J(OffPeakViews.Advice(s)) };
            foreach (var v in VARIANTS) o[v.name] = Varied(s, v);
            return o;
        }

        /// <summary>A value as the TypeScript JSON would have it: Infinity and NaN written as null, as JSON.stringify writes them.</summary>
        static JToken J(object value)
        {
            var t = Fixture.ToJson(value);
            Clean(t);
            return t;
        }

        static void Clean(JToken t)
        {
            switch (t)
            {
                case JObject o:
                    foreach (var p in o.Properties()) Clean(p.Value);
                    break;
                case JArray a:
                    foreach (var x in a) Clean(x);
                    break;
                case JValue v:
                    if (v.Type == JTokenType.Float && (double.IsInfinity((double)v) || double.IsNaN((double)v))) v.Value = null;
                    else if (v.Type == JTokenType.String && ((string)v == "Infinity" || (string)v == "-Infinity" || (string)v == "NaN")) v.Value = null;
                    break;
            }
        }

        [Theory]
        [MemberData(nameof(Scenarios))]
        public void AdvisesAsTheTypeScriptGameDoes(string name)
        {
            var shots = Fixture.Shots(FIXTURE, CS_FIXTURE, CS_CASES, name);
            var sim = new Simulation(SimTests.Opening(name));
            int i = 0;
            foreach (var shot in shots)
            {
                int at = (int)shot["tick"];
                while (i < at)
                {
                    sim.Tick();
                    if (i % 60 == 0) sim.DrainEffects();
                    i++;
                }
                var d = Fixture.Diff(shot["views"], ViewsOf(sim.state), 30);
                if (d.Count > 0) throw new XunitException($"{name}: the off-peak advice differs from {Fixture.Whose(FIXTURE, CS_FIXTURE, CS_CASES, name)} at tick {at}:\n  " + string.Join("\n  ", d));
            }
        }

        /// <summary>Records the C# game's own advice for the cases in <see cref="CS_CASES"/> (Fixtures/offPeakAdvice-cs.json.gz), at the TypeScript fixture's ticks.</summary>
        [Fact(Skip = Fixture.RECORD)]
        public void RecordTheCSharpGamesOwnOffPeakAdviceFixture()
        {
            var o = new JObject();
            foreach (var name in CS_CASES) o[name] = Fixture.Play(FIXTURE, name, SimTests.Opening(name), "views", ViewsOf);
            Fixture.WriteRecording(CS_FIXTURE, o);
        }

        /// <summary>The guided career's own recording is the TypeScript game's at every snapshot before its shift hands the yard over (Fixture.SameBeforeHandover).</summary>
        [Fact]
        public void TheGuidedCasesOwnRecordingIsTheOriginalsUntilTheHandover() =>
            Fixture.GuidedCasesSameBeforeHandover(FIXTURE, CS_FIXTURE, CS_CASES, SimTests.Opening, "views");

        /// <summary>The fixture reads every status, verdict and summary of the model somewhere, so the comparison covers each of its branches.</summary>
        [Fact]
        public void TheFixtureCoversEveryBranch()
        {
            var seen = new HashSet<string>();
            foreach (var p in ((JObject)Fixture.Load(FIXTURE)).Properties())
                foreach (var shot in (JArray)p.Value)
                    foreach (var w in ((JObject)shot["views"]).Properties())
                    {
                        if (w.Value.Type != JTokenType.Object) continue;
                        string summary = (string)w.Value["summary"];
                        seen.Add("summary:" + summary);
                        foreach (var k in (JArray)w.Value["cards"])
                        {
                            string why = (string)k["why"];
                            seen.Add("status:" + (string)k["status"]);
                            seen.Add((string)k["verdict"] + ":" + why);
                            if (why.Contains(" Still, ")) seen.Add("still");
                        }
                    }
            var want = new[]
            {
                "status:off", "status:toOff", "status:toAny", "status:any",
                "already:Off-peak: it takes about ",
                "none:No clear benefit: deliveries seldom wait",
                "none:No clear benefit: it takes little",
                "helps:Possible relief: a delivery's wait",
                "helps:Possible relief: it eases the forklifts",
                "moves:It moves the wait rather than taking it away",
                "moves:It moves the forklifts' busy hour",
                "still",
                "summary:Most rush relief", "summary:Off-peak deliveries would cost", "summary:No client stands out",
            };
            var missing = new List<string>();
            foreach (var x in want) if (!seen.Any(y => y.StartsWith(x, System.StringComparison.Ordinal))) missing.Add(x);
            Assert.True(missing.Count == 0, "the fixture never reads: " + string.Join(", ", missing));
        }
    }
}
