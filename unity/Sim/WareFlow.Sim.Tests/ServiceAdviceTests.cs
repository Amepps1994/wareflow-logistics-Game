using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.UiModel;
using Xunit;
using Xunit.Sdk;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The forklift service advice against the TypeScript game's: the same openings run to the same ticks as the view
    /// tests, and at each one the advice over the fleet list, each forklift's line in its panel and the cover it has left,
    /// compared value for value and word for word (Fixtures/serviceAdvice-ts.json.gz, made by Dump/serviceAdvice-dump.ts).
    /// A headless game never pays a call-out nor books a service, so each checkpoint is also read with the state nudged as
    /// the dump nudges it (call-outs in the ledger, services under way, booked or done, cash tight), then put back. The
    /// guided career left untouched is compared with the C# game's own recording (serviceAdvice-cs.json.gz): see
    /// <see cref="SimTests.CS_CASES"/>.
    /// </summary>
    public class ServiceAdviceTests
    {
        const double HOUR = 60 * Balance.SIM_SECONDS_PER_GAME_MINUTE;

        const string FIXTURE = "serviceAdvice-ts.json";

        /// <summary>
        /// The cases compared with the C# game's own recording (serviceAdvice-cs.json) at the same ticks, where the game plays
        /// differently on purpose (SimTests.CS_CASES says what and why): classic-tutorial's forklifts work the clients'
        /// trucks from the yard's handover on, so their hours, batteries and cover are their own from then.
        /// </summary>
        static readonly HashSet<string> CS_CASES = SimTests.CS_CASES;
        const string CS_FIXTURE = "serviceAdvice-cs.json";

        public static IEnumerable<object[]> Scenarios()
        {
            foreach (var p in ((JObject)Fixture.Load(FIXTURE)).Properties()) yield return new object[] { p.Name };
        }

        /// <summary>What the HUD reads, as Dump/serviceAdvice-dump.ts builds it.</summary>
        static JToken Read(GameState s)
        {
            var fl = new JArray();
            foreach (var f in s.forklifts.Values)
                fl.Add(new JObject { ["id"] = f.id, ["coverLeft"] = J(ServiceAdviceViews.CoverLeft(s, f)), ["priority"] = J(ServiceAdviceViews.ServicePriority(s, f)) });
            return new JObject { ["advice"] = J(ServiceAdviceViews.ServiceAdvice(s)), ["forklifts"] = fl };
        }

        /// <summary>`n` breakdown call-outs paid, on the fleet's forklifts in turn, for the length of `fn`.</summary>
        static T WithCallOuts<T>(GameState s, int n, Func<T> fn)
        {
            var ids = s.forklifts.Keys;
            var ledger = s.economy.ledger;
            int length = ledger.Count;
            for (int k = 0; k < n && ids.Count > 0; k++) ledger.Add(new LedgerEntry { t = s.time, kind = LedgerKind.fee, amount = -600, label = $"Repair {ids[k % ids.Count]}" });
            try
            {
                return fn();
            }
            finally
            {
                ledger.RemoveRange(length, ledger.Count - length);
            }
        }

        /// <summary>The fleet's services in turn (in service, booked, 18 h left, 43 h left, run out, never), for the length of `fn`.</summary>
        static T WithServices<T>(GameState s, Func<T> fn)
        {
            var fl = s.forklifts.Values;
            var saved = new List<(Forklift f, double? serviceUntil, double? servicedAt, double? serviceAt)>();
            foreach (var f in fl) saved.Add((f, f.serviceUntil, f.servicedAt, f.serviceAt));
            for (int i = 0; i < fl.Count; i++)
            {
                var f = fl[i];
                switch (i % 6)
                {
                    case 0:
                        f.serviceUntil = s.time + 40 * Balance.SIM_SECONDS_PER_GAME_MINUTE;
                        f.servicedAt = f.serviceUntil;
                        break;
                    case 1:
                        f.serviceAt = s.time + 2 * HOUR;
                        break;
                    case 2:
                        f.servicedAt = s.time - 30 * HOUR;
                        break;
                    case 3:
                        f.servicedAt = s.time - 5 * HOUR;
                        break;
                    case 4:
                        f.servicedAt = s.time - 60 * HOUR;
                        break;
                }
            }
            try
            {
                return fn();
            }
            finally
            {
                foreach (var v in saved)
                {
                    v.f.serviceUntil = v.serviceUntil;
                    v.f.servicedAt = v.servicedAt;
                    v.f.serviceAt = v.serviceAt;
                }
            }
        }

        /// <summary>`cash` in hand, for the length of `fn`.</summary>
        static T WithCash<T>(GameState s, double cash, Func<T> fn)
        {
            double was = s.economy.cash;
            s.economy.cash = cash;
            try
            {
                return fn();
            }
            finally
            {
                s.economy.cash = was;
            }
        }

        /// <summary>Every reading at one checkpoint, as Dump/serviceAdvice-dump.ts takes them.</summary>
        public static JToken Readings(GameState s) => new JObject
        {
            ["base"] = Read(s),
            ["paid"] = WithCallOuts(s, 2, () => Read(s)),
            ["serviced"] = WithCallOuts(s, 1, () => WithServices(s, () => Read(s))),
            ["waited"] = WithServices(s, () => Read(s)),
            ["tight"] = WithCallOuts(s, 3, () => WithCash(s, 4100, () => Read(s))),
        };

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
                var d = Fixture.Diff(shot["views"], Readings(sim.state), 30);
                if (d.Count > 0) throw new XunitException($"{name}: the service advice differs from {Fixture.Whose(FIXTURE, CS_FIXTURE, CS_CASES, name)} at tick {at}:\n  " + string.Join("\n  ", d));
            }
        }

        /// <summary>Records the C# game's own readings of the cases in <see cref="CS_CASES"/> (Fixtures/serviceAdvice-cs.json.gz), at the TypeScript fixture's ticks.</summary>
        [Fact(Skip = Fixture.RECORD)]
        public void RecordTheCSharpGamesOwnServiceAdviceFixture()
        {
            var o = new JObject();
            foreach (var name in CS_CASES) o[name] = Fixture.Play(FIXTURE, name, SimTests.Opening(name), "views", Readings);
            Fixture.WriteRecording(CS_FIXTURE, o);
        }

        /// <summary>
        /// The guided career's own recording is the TypeScript game's at every snapshot before its shift hands the yard over
        /// (Fixture.SameBeforeHandover), but for the two readings the card prices of the 2.10 audit move from the first
        /// snapshot: a breakdown call-out costs $250 where the original charged $600 (FORKLIFT_REPAIR.cost), so the advice's
        /// reason quotes the new price and a service saves less (each pick's savedCash). Both are held to the C# game's own
        /// recording instead (<see cref="AdvisesAsTheTypeScriptGameDoes"/>).
        /// </summary>
        [Fact]
        public void TheGuidedCasesOwnRecordingIsTheOriginalsUntilTheHandover() =>
            Fixture.GuidedCasesSameBeforeHandover(FIXTURE, CS_FIXTURE, CS_CASES, SimTests.Opening, "views", WithoutCallOutPrice);

        /// <summary>The service advice's readings without what the call-out price moves (its reason, each pick's savedCash).</summary>
        static void WithoutCallOutPrice(JToken t)
        {
            foreach (var a in t.SelectTokens("$..advice").ToList())
                if (a is JObject o)
                {
                    o.Remove("reason");
                    if (o["picks"] is JArray picks)
                        foreach (var p in picks)
                            if (p is JObject po) po.Remove("savedCash");
                }
        }
    }
}
