using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using Xunit.Sdk;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The HUD's view models against the TypeScript game's: the same openings run to the same ticks, and every view the
    /// panels read (the numbers, the tables, the words of Needs attention, the capacity forecast, the contracts and the dock
    /// schedule) compared value for value (Fixtures/views-ts.json.gz, made by Dump/views-dump.ts). The guided career left
    /// untouched is compared with the C# game's own recording (views-cs.json.gz): see <see cref="SimTests.CS_CASES"/>.
    /// </summary>
    public class ViewTests
    {
        const string FIXTURE = "views-ts.json";

        /// <summary>
        /// The cases compared with the C# game's own recording (views-cs.json) at the same ticks: those where the game plays
        /// differently from the TypeScript game on purpose (SimTests.CS_CASES says what and why). classic-tutorial's views
        /// are the original's to tick 3000; at tick 10000 the yard has been handed over (the clients' trucks booked and
        /// coming, the autopilot on), the delivery's deadline is waiting with it, and the delays panel's advice for the
        /// trucks left waiting for a door names the two the guided shift keeps for the player (DelayViews.HandedOverAssignAdvice)
        /// where the original pointed at Operations software. From tick 30000, the shift over, the rest of day 1's advice for
        /// that wait still says it was mostly the shift's own trucks', with no upgrade (TutorialState.ownAssignWait), so the
        /// Operations software card no longer says it goes at today's biggest hold-up.
        /// </summary>
        static readonly HashSet<string> CS_CASES = SimTests.CS_CASES;
        const string CS_FIXTURE = "views-cs.json";

        public static IEnumerable<object[]> Scenarios()
        {
            foreach (var p in ((JObject)Fixture.Load(FIXTURE)).Properties()) yield return new object[] { p.Name };
        }

        /// <summary>Everything the HUD reads, in one object, as Dump/views-dump.ts builds it.</summary>
        public static JToken ViewsOf(GameState s)
        {
            var L = GetLayout(s);
            var tl = DoorTimeline.Play(s);
            var o = new JObject
            {
                ["kpis"] = J(Views.KpisOf(s)),
                ["summary"] = J(Views.Summary(s)),
                ["inventory"] = J(Views.InventoryRows(s)),
                ["forklifts"] = J(Views.ForkliftRows(s)),
                ["docks"] = J(Views.DockRows(s)),
                ["trucks"] = J(Views.TruckRows(s)),
                ["perf"] = J(Views.Perf(s)),
                ["bottlenecks"] = J(Views.Bottlenecks(s)),
                ["delays"] = J(DelayViews.View(s)),
                ["forecast"] = J(CapacityForecast.Forecast(s)),
                ["capacity"] = J(Capacity.View(s)),
                ["contracts"] = J(ContractViews.View(s)),
                ["schedule"] = J(Schedule.View(s)),
                ["reputation"] = J(Views.ReputationToday(s)),
                ["shipments"] = J(Views.ShipmentList(s)),
                ["ledger"] = J(Views.LedgerRows(s)),
            };
            var tracking = new JArray();
            foreach (var sh in s.shipments.ValuesInPlace) tracking.Add(new JObject { ["view"] = J(Views.Tracking(s, sh)), ["clock"] = J(Describe.Clock(s, sh)) });
            o["tracking"] = tracking;
            var fl = new JArray();
            foreach (var f in s.forklifts.ValuesInPlace) fl.Add(new JObject { ["id"] = f.id, ["activity"] = Describe.ForkliftActivity(s, f, L), ["wait"] = J(Waiting.ForkliftWait(s, f)) });
            o["forkliftLines"] = fl;
            var dl = new JObject();
            var dla = new JArray();
            foreach (var d in s.docks.ValuesInPlace)
            {
                var a = Describe.DockActivity(s, d.id);
                dla.Add(new JObject { ["id"] = d.id, ["label"] = a.label, ["tone"] = a.tone.ToString(), ["progress"] = a.progress == null ? JValue.CreateNull() : new JValue(a.progress.Value), ["truckId"] = a.truck != null ? new JValue(a.truck.id) : JValue.CreateNull(), ["wait"] = J(Waiting.DockWait(s, d.id)) });
            }
            o["dockLines"] = dla;
            var tla = new JArray();
            foreach (var t in s.trucks.ValuesInPlace) tla.Add(new JObject { ["id"] = t.id, ["activity"] = Describe.TruckActivity(s, t), ["trip"] = J(Views.Trip(s, t.id)) });
            o["truckLines"] = tla;
            o["timeline"] = new JObject { ["entries"] = J(tl.entries), ["waitTotal"] = tl.waitTotal, ["waitMax"] = tl.waitMax };
            o["staff"] = J(StaffViews.View(s));
            var persons = new JArray();
            foreach (var m in s.staff.ValuesInPlace) persons.Add(J(StaffViews.Person(s, m.id)));
            o["persons"] = persons;
            o["officeSummary"] = StaffViews.OfficeSummary(StaffViews.OfficeOf(s));
            o["goals"] = J(GoalViews.View(new List<GameState> { s }, s.progress));
            var ups = new JArray();
            foreach (var u in Config.Upgrades.UPGRADES) ups.Add(new JObject { ["id"] = u.id.ToString(), ["impact"] = J(GoalViews.Impact(s, u.id)) });
            o["upgrades"] = ups;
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
        public void ReadTheStateAsTheTypeScriptGameDoes(string name)
        {
            var shots = Fixture.Shots(FIXTURE, CS_FIXTURE, CS_CASES, name);
            var sim = new Simulation(SimTests.Opening(name));
            int i = 0;
            var problems = new List<string>();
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
                if (d.Count > 0) throw new XunitException($"{name}: the views differ from {Fixture.Whose(FIXTURE, CS_FIXTURE, CS_CASES, name)} at tick {at}:\n  " + string.Join("\n  ", d));
            }
        }

        /// <summary>Records the C# game's own views of the cases in <see cref="CS_CASES"/> (Fixtures/views-cs.json.gz), at the TypeScript fixture's ticks.</summary>
        [Fact(Skip = Fixture.RECORD)]
        public void RecordTheCSharpGamesOwnViewsFixture()
        {
            var o = new JObject();
            foreach (var name in CS_CASES) o[name] = Fixture.Play(FIXTURE, name, SimTests.Opening(name), "views", ViewsOf);
            Fixture.WriteRecording(CS_FIXTURE, o);
        }

        /// <summary>The guided career's own recording is the TypeScript game's at every snapshot before its shift hands the yard over (Fixture.SameBeforeHandover).</summary>
        [Fact]
        public void TheGuidedCasesOwnRecordingIsTheOriginalsUntilTheHandover() =>
            Fixture.GuidedCasesSameBeforeHandover(FIXTURE, CS_FIXTURE, CS_CASES, SimTests.Opening, "views");
    }
}
