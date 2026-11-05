using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using Xunit.Sdk;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The end-of-day report card against the TypeScript game's: the same openings run to the same ticks (and three sites
    /// side by side as one company), and at each checkpoint the newest day on record, the report for every day on record
    /// (as recorded, and with the trucks held up at the sorting area or the gate), what the upgrades noted so far were
    /// expected to ease against what that day showed, and the day's choices (as they are, and with services, off-peak
    /// deliveries and rebookings made), compared word for word (Fixtures/dayReport-ts.json.gz, made by Dump/dayReport-dump.ts).
    /// </summary>
    public class DayReportTests
    {
        /// <summary>The game store's session the notes are kept for (another session's notes are never read).</summary>
        const int SESSION = 1;

        public static IEnumerable<object[]> Scenarios()
        {
            foreach (var p in ((JObject)Fixture.Load("dayReport-ts.json")).Properties()) yield return new object[] { p.Name };
        }

        /// <summary>Each scenario's sites, as Dump/dayReport-dump.ts opens them: 'network' runs three side by side.</summary>
        static List<GameState> Openings(string name) =>
            name == "network"
                ? new List<GameState> { SimTests.Opening("classic"), SimTests.Opening("riverside"), SimTests.Opening("regional") }
                : new List<GameState> { SimTests.Opening(name) };

        static List<GoalViews.LimitChange> Limits(params (CapacityId id, double? a, double? b)[] xs)
        {
            var o = new List<GoalViews.LimitChange>();
            foreach (var x in xs) o.Add(new GoalViews.LimitChange { id = x.id, a = x.a, b = x.b });
            return o;
        }

        /// <summary>The notes the Upgrades tab would make, and the few it never makes, as the dump's noteDecisions.</summary>
        static void NoteDecisions(List<GameState> states, List<DecisionNote> notes)
        {
            foreach (var s in states)
            {
                var now = CapacityForecast.Forecast(s);
                DecisionNote first = null;
                foreach (var u in Config.Upgrades.UPGRADES)
                {
                    if (!CapacityForecast.UpgradeModelled(u.id) || !Sites.CanBuyUpgrade(s, u.id)) continue;
                    var then = CapacityForecast.Forecast(s, new ForecastChange { upgrade = u.id });
                    var expects = GoalViews.UpgradeChanges(now, then);
                    string waits = GoalViews.QueueEase(now, then);
                    if (expects.Count == 0) continue;
                    var n = new DecisionNote { session = SESSION, siteId = s.siteId, upgrade = u.id, name = u.name, day = s.day, expects = expects, waits = waits != "" ? waits : null };
                    notes.Add(n);
                    first ??= n;
                }
                if (first != null) notes.Add(new DecisionNote { session = SESSION + 1, siteId = first.siteId, upgrade = first.upgrade, name = first.name, day = first.day, expects = first.expects, waits = first.waits });
                notes.Add(new DecisionNote
                {
                    session = SESSION,
                    siteId = s.siteId,
                    upgrade = UpgradeId.sortingArea,
                    name = "Sorting area",
                    day = s.day,
                    expects = Limits((CapacityId.sorting, null, null), (CapacityId.sorters, null, 40 + s.day % 7)),
                    waits = "Wait for a door at the rush: about 12 min → about 5 min; Wait for the order door at the rush: about 9 min → a few minutes (estimate).",
                });
                notes.Add(new DecisionNote
                {
                    session = SESSION,
                    siteId = s.siteId,
                    upgrade = UpgradeId.extraDock,
                    name = "Additional loading dock",
                    day = s.day,
                    expects = Limits((CapacityId.doorLanes, 60, 61), (CapacityId.docks, 92, 74), (CapacityId.forklifts, 70, 52)),
                    waits = "Doors free sooner (estimate).",
                });
                notes.Add(new DecisionNote { session = SESSION, siteId = s.siteId, upgrade = UpgradeId.fastCharger, name = "Fast charger", day = s.day, expects = Limits((CapacityId.charging, 50, null)) });
                notes.Add(new DecisionNote { session = SESSION, siteId = "eastport", upgrade = UpgradeId.buyForklift, name = "Forklift", day = s.day, expects = Limits((CapacityId.forklifts, 90, 70)) });
            }
        }

        /// <summary>
        /// The site with the choices the day report reads made, as the dump's choicesMade, on a stand-in that carries only
        /// what yourChoices reads (the simulation's own state is never touched).
        /// </summary>
        static GameState ChoicesMade(GameState s, int day)
        {
            var ids = s.forklifts.Keys;
            var kinds = new[] { MaintenanceKind.serviced, MaintenanceKind.caught, MaintenanceKind.serviced, MaintenanceKind.cancelled, MaintenanceKind.booked, MaintenanceKind.caught, MaintenanceKind.caught };
            var log = new List<MaintenanceEntry>(s.maintenance?.log ?? new List<MaintenanceEntry>());
            for (int k = 11; k >= 0; k--)
            {
                var kind = kinds[k % kinds.Length];
                log.Add(new MaintenanceEntry { at = s.time - k * 7 * 360 - 37, forkliftId = ids.Count > 0 ? ids[k % ids.Count] : "FL-01", kind = kind, cost = kind == MaintenanceKind.serviced ? (k % 2 != 0 ? 400 : 250) : 0 });
            }
            var active = new OrderedMap<Contract>();
            int i = 0;
            foreach (var kv in s.contracts.active)
            {
                var c = kv.Value;
                if (i % 2 == 0)
                {
                    var t = c.terms.Copy();
                    t.offPeak = true;
                    c = new Contract { id = c.id, client = c.client, category = c.category, status = c.status, terms = t };
                }
                active[kv.Key] = c;
                i++;
            }
            int n = s.trucks.Count;
            int moved = n % 4 + n % 3;
            return new GameState
            {
                siteId = s.siteId,
                day = s.day,
                time = s.time,
                economy = s.economy,
                maintenance = new MaintenanceRecord { rng = s.maintenance?.rng ?? 0, log = log },
                contracts = new ContractBook { active = active },
                appointments = new AppointmentBook { day = day, free = n % 4, charged = n % 3, fees = n % 3 * 60, later = moved - moved / 3, earlier = moved / 3 },
            };
        }

        /// <summary>A site's day records with the trucks held up longer at the sorting area (even days) or the gate (odd), turn about between sites.</summary>
        static List<DayRecord> HeldDays(GameState s, int j) =>
            s.economy.days.Map(r =>
            {
                var delays = r.delays != null ? new Dictionary<DelayCause, double>(r.delays) : new Dictionary<DelayCause, double>();
                if ((r.day + j) % 2 == 0) delays[DelayCause.sorting] = delays.Get(DelayCause.sorting) + 3000;
                else delays[DelayCause.gate] = delays.Get(DelayCause.gate) + 2400;
                return new DayRecord { day = r.day, revenue = r.revenue, costs = r.costs, penalties = r.penalties, shipments = r.shipments, late = r.late, delays = delays, xp = r.xp };
            });

        /// <summary>`f` read with every site's day records held up (HeldDays), the records put back after.</summary>
        static T WithHeldUp<T>(List<GameState> states, Func<T> f)
        {
            var was = states.Map(s => s.economy.days);
            for (int j = 0; j < states.Count; j++) states[j].economy.days = HeldDays(states[j], j);
            try
            {
                return f();
            }
            finally
            {
                for (int j = 0; j < states.Count; j++) states[j].economy.days = was[j];
            }
        }

        /// <summary>Everything the day report card reads, in one object, as Dump/dayReport-dump.ts builds it.</summary>
        public static JToken ReportOf(List<GameState> states, List<DecisionNote> notes)
        {
            int last = DayReports.LastRecordedDay(states);
            var recorded = new List<int>();
            foreach (var s in states)
                foreach (var d in s.economy.days)
                    if (!recorded.Contains(d.day)) recorded.Add(d.day);
            recorded.Sort();
            recorded.Add(last + 1);
            var made = states.Map(s => ChoicesMade(s, last));
            var held = WithHeldUp(states, () => recorded.Map(day => J(DayReports.DayReportOf(states, day))));
            var days = new JArray();
            for (int k = 0; k < recorded.Count; k++)
            {
                int day = recorded[k];
                days.Add(new JObject
                {
                    ["day"] = day,
                    ["report"] = J(DayReports.DayReportOf(states, day)),
                    ["held"] = held[k],
                    ["after"] = J(DayReports.AfterAction(states, notes, SESSION, day)),
                    ["choices"] = J(DayReports.YourChoices(states, day)),
                    ["made"] = J(DayReports.YourChoices(made, day)),
                });
            }
            return new JObject { ["last"] = last, ["report"] = J(DayReports.DayReportOf(states)), ["days"] = days };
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
                    break;
            }
        }

        [Theory]
        [MemberData(nameof(Scenarios))]
        public void ReportsTheDayAsTheTypeScriptGameDoes(string name)
        {
            var shots = (JArray)Fixture.Load("dayReport-ts.json")[name];
            var sims = Openings(name).Map(s => new Simulation(s));
            var notes = new List<DecisionNote>();
            int i = 0;
            foreach (var shot in shots)
            {
                int at = (int)shot["tick"];
                while (i < at)
                {
                    foreach (var sim in sims)
                    {
                        sim.Tick();
                        if (i % 60 == 0) sim.DrainEffects();
                    }
                    i++;
                }
                var states = sims.Map(sim => sim.state);
                NoteDecisions(states, notes);
                var d = Fixture.Diff(shot["report"], ReportOf(states, notes), 30);
                if (d.Count > 0) throw new XunitException($"{name}: the day report differs from the TypeScript game's at tick {at}:\n  " + string.Join("\n  ", d));
            }
        }

        /// <summary>The comparison is not an empty one: the fixture holds every kind of line the card can show.</summary>
        [Fact]
        public void TheFixtureHoldsEveryKindOfLine()
        {
            var all = Fixture.Load("dayReport-ts.json").ToString(Newtonsoft.Json.Formatting.None);
            foreach (var words in new[]
            {
                "\"headline\":\"A day in profit\"", "In profit, every shipment on time", "In profit, but ", "\"vsPrevious\":-", "\"siteId\":\"riverside\"", ", mostly at ",
                "was expected to ease doors (92% → about 74% at the rush). Trucks lost", "Sorters (new, about ", "and the wait for a door (about 12 min → about 5 min at the rush)",
                "Services: ", "Services at ", "No service that day.", "Faults a service caught: ", "No fault was caught that day.", " Called off: ",
                "Off-peak deliveries: ", "Off-peak deliveries at ", "the day before)", "Arrivals moved: ", "in carrier fees", "all free); every deadline stayed.",
                "The day closed at a loss", "\"title\":\"Sorting area full: ", "\"title\":\"Gate queue: ", "\"staff\":true", "\"staff\":false",
            })
                Assert.True(all.Contains(words, StringComparison.Ordinal), $"no line in the fixture has \"{words}\"");
        }
    }
}
