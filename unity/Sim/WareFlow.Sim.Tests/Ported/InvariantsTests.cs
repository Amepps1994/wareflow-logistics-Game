using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Xunit;
using Xunit.Sdk;
using static WareFlow.Sim.Tests.Ported.Harness;
using static WareFlow.Sim.Invariants;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// The C# invariants (Sim/Simulation/Invariants.cs, the one copy the tests, the tools and the game share) against
    /// tests/invariants.ts on the TypeScript game
    /// (Fixtures/harness-ts.json.gz, made by Dump/harness-dump.ts): whole games checked every ten game minutes, with the
    /// footprints of the forklifts near each other; two forklifts set at a grid of offsets and headings; and four states
    /// broken one way at a time, where every check must say what the original says, word for word.
    /// </summary>
    public class InvariantsTests
    {
        static JToken Dump => Fixture.Load("harness-ts.json");

        static bool Truthy(string x) => !string.IsNullOrEmpty(x);

        static JArray Strings(IEnumerable<string> xs)
        {
            var a = new JArray();
            foreach (var x in xs) a.Add(x == null ? JValue.CreateNull() : new JValue(x));
            return a;
        }

        static void Same(JToken expected, JToken actual, string what)
        {
            var d = Fixture.Diff(expected, actual, 30);
            if (d.Count > 0) throw new XunitException($"{what} differs from the TypeScript invariants:\n  " + string.Join("\n  ", d));
        }

        // -------------------------------------------------------------------------------------------------------------
        // whole games
        // -------------------------------------------------------------------------------------------------------------

        static SimHarness Natural(string name)
        {
            switch (name)
            {
                case "default": return Create();
                case "unit": return Create(start: "unit");
                case "classic-unit":
                {
                    var h = Create(start: "unit", seed: 5);
                    ClassicUnit(h.s);
                    return h;
                }
                case "tutorial": return Create(tutorial: true, seed: 11);
                default: throw new ArgumentException($"no game called {name}");
            }
        }

        /// <summary>Every pair of forklifts within 5 m of each other on both axes: their ids, depth and overlap.</summary>
        static JArray Pairs(GameState s)
        {
            var fl = s.forklifts.Values;
            var o = new JArray();
            for (int i = 0; i < fl.Count; i++)
            {
                for (int j = 0; j < fl.Count; j++)
                {
                    if (i == j) continue;
                    var a = fl[i];
                    var b = fl[j];
                    if (Math.Abs(a.x - b.x) > 5 || Math.Abs(a.z - b.z) > 5) continue;
                    o.Add(new JArray(a.id, b.id, FootprintDepth(a, b), FootprintsOverlap(a, b)));
                }
            }
            return o;
        }

        public static IEnumerable<object[]> Games()
        {
            foreach (var p in ((JObject)Dump["natural"]).Properties()) yield return new object[] { p.Name };
        }

        /// <summary>
        /// The games compared with the C# game's own recording (invariants-cs.json, its "natural") instead of the TypeScript
        /// invariants', because the C# game plays them differently on purpose (Andrew's decision D-PARITY (b)): the guided
        /// shift left on its welcome card, which hands the yard to the autopilot after half an hour and has the clients'
        /// trucks in from then (SimTests.CS_CASES says what and why), so the forklifts are elsewhere from snapshot 6 on. The
        /// invariants hold throughout, as in the original. The realistic operations pass (round 4: the dock routine, the
        /// pre-use checks, rest breaks, the small hours and the cold chain) moves the other three games and the four bases of
        /// the broken states the same way (CS_BASES): the trucks are held at their doors a little longer and the floor plays
        /// out differently from the first truck to dock.
        /// </summary>
        static readonly HashSet<string> CS_GAMES = new HashSet<string> { "tutorial", "default", "unit", "classic-unit" };
        const string CS_FIXTURE = "invariants-cs.json";

        /// <summary>A game's checks every ten game minutes, as the dump takes them: the tick, what the invariants say, the forklifts near each other.</summary>
        static JArray Checks(string name, int count)
        {
            var h = Natural(name);
            var o = new JArray();
            for (int k = 0; k < count; k++)
            {
                if (k > 0) h.Run(60); // ten game minutes
                o.Add(new JObject { ["tick"] = h.s.tick, ["invariants"] = Strings(CheckInvariants(h.s)), ["pairs"] = Pairs(h.s) });
            }
            return o;
        }

        [Theory]
        [MemberData(nameof(Games))]
        public void ChecksWholeGamesAsTheTypeScriptInvariantsDo(string name)
        {
            var want = (JArray)(CS_GAMES.Contains(name) ? Fixture.Load(CS_FIXTURE)["natural"] : Dump["natural"])[name];
            var got = Checks(name, ((JArray)Dump["natural"][name]).Count);
            Assert.Equal(want.Count, got.Count);
            for (int k = 0; k < want.Count; k++) Same(want[k], got[k], $"{name} at snapshot {k}{(CS_GAMES.Contains(name) ? " (against the C# game's own recording)" : "")}");
            // a game of the C# game's own: its recording is no check of the invariants by itself, so they must hold
            if (CS_GAMES.Contains(name)) foreach (var c in got) Assert.Empty((JArray)c["invariants"]);
        }

        /// <summary>Records the C# game's own checks of the games in <see cref="CS_GAMES"/> (Fixtures/invariants-cs.json.gz), as many as the dump took.</summary>
        [Fact(Skip = Fixture.RECORD)]
        public void RecordTheCSharpGamesOwnInvariantChecks()
        {
            var natural = new JObject();
            foreach (var name in CS_GAMES) natural[name] = Checks(name, ((JArray)Dump["natural"][name]).Count);
            var corruptions = new JObject();
            foreach (var name in CS_BASES) corruptions[name] = Broken(name).got;
            Fixture.WriteRecording(CS_FIXTURE, new JObject { ["natural"] = natural, ["corruptions"] = corruptions });
        }

        /// <summary>The guided game's own recording is the TypeScript invariants' at every check before its shift hands the yard over (Fixture.SameBeforeHandover).</summary>
        [Fact]
        public void TheGuidedGamesOwnRecordingIsTheOriginalsUntilTheHandover() =>
            Fixture.GuidedCasesSameBeforeHandover(CS_GAMES, n => Natural(n).s, n => (JArray)Dump["natural"][n], n => (JArray)Fixture.Load(CS_FIXTURE)["natural"][n], null, CS_FIXTURE);

        // -------------------------------------------------------------------------------------------------------------
        // footprints
        // -------------------------------------------------------------------------------------------------------------

        static Forklift At(JToken x, JToken z, JToken heading, JToken carried) =>
            new Forklift { id = "FL", x = (double)x, z = (double)z, heading = (double)heading, carried = carried.Type == JTokenType.Null ? null : (string)carried };

        [Fact]
        public void MeasuresFootprintsAsTheTypeScriptInvariantsDo()
        {
            var grid = (JArray)Dump["footprints"];
            Assert.True(grid.Count > 5000, $"only {grid.Count} cases");
            int touching = 0;
            var bad = new List<string>();
            foreach (JArray c in grid)
            {
                var a = At(c[0], c[1], c[2], c[3]);
                var b = At(c[4], c[5], c[6], c[7]);
                double depth = FootprintDepth(a, b);
                bool overlap = FootprintsOverlap(a, b);
                if (depth != (double)c[8] || overlap != (bool)c[9]) bad.Add($"{c.ToString(Newtonsoft.Json.Formatting.None)}: got depth {depth:R}, overlap {overlap}");
                if (overlap) touching++;
            }
            Assert.True(bad.Count == 0, $"{bad.Count} footprints differ:\n  " + string.Join("\n  ", bad.GetRange(0, Math.Min(20, bad.Count))));
            Assert.True(touching > 500 && touching < grid.Count - 500, $"{touching} of {grid.Count} overlap: the grid should hold both");
        }

        [Fact]
        public void FootprintsOfForkliftsApartOrInsideEachOther()
        {
            var a = new Forklift { id = "A", x = 10, z = 20, heading = 0 };
            var far = new Forklift { id = "B", x = 15.5, z = 20, heading = 0 };
            Assert.Equal(0, FootprintDepth(a, far));
            Assert.False(FootprintsOverlap(a, far));
            // empty: 1.35 m in front, 1.15 m behind, half a metre each side; side by side 0.6 m apart they are 0.4 m inside
            var beside = new Forklift { id = "C", x = 10, z = 20.6, heading = 0 };
            Assert.True(FootprintsOverlap(a, beside));
            Assert.Equal(0.4, FootprintDepth(a, beside), 12);
            Assert.Equal(FootprintDepth(a, beside), FootprintDepth(beside, a));
            var clear = new Forklift { id = "D", x = 10, z = 21.01, heading = 0 };
            Assert.False(FootprintsOverlap(a, clear));
            Assert.Equal(0, FootprintDepth(a, clear));
            // a load in front reaches half a metre further
            var ahead = new Forklift { id = "E", x = 12.6, z = 20, heading = 0 };
            Assert.False(FootprintsOverlap(a, ahead));
            a.carried = "P";
            Assert.True(FootprintsOverlap(a, ahead));
        }

        // -------------------------------------------------------------------------------------------------------------
        // states broken one way at a time
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>The dump's BASES: two quiet moments and two busy ones.</summary>
        static SimHarness Base(string name)
        {
            switch (name)
            {
                case "classic":
                {
                    var h = Create();
                    h.Run(600);
                    return h;
                }
                case "unit":
                {
                    var h = Create(start: "unit");
                    h.Run(1500);
                    return h;
                }
                case "classic-busy":
                {
                    var h = Create();
                    h.Run(3600, BusyFloor(h));
                    return h;
                }
                case "unit-busy":
                {
                    var h = Create(start: "unit");
                    h.Run(4 * 3600, BusyHub(h));
                    return h;
                }
                default: throw new ArgumentException($"no base called {name}");
            }
        }

        /// <summary>A moment with locks held, jobs under way and waiting, a forklift carrying and a truck with cargo aboard.</summary>
        static Func<bool> BusyFloor(SimHarness h) => () =>
        {
            var s = h.s;
            return s.locks.Count > 0 && s.tasks.Some(t => t.status == TaskStatus.pending) && s.forklifts.Some(f => Truthy(f.carried)) && s.forklifts.Some(f => Truthy(f.taskId)) && s.trucks.Some(t => t.cargo.Count > 0);
        };

        /// <summary>At the hub: besides locks and jobs, a cage pushed by a sorter and one on the belt bound for its lane.</summary>
        static Func<bool> BusyHub(SimHarness h) => () =>
        {
            var s = h.s;
            return s.locks.Count > 0 && s.forklifts.Some(f => Truthy(f.taskId)) && s.staff.Some(m => Truthy(m.pushing)) && s.pallets.Some(p => p.loc is PalletOnConveyor c && Truthy(c.lane)) && s.trucks.Some(t => t.cargo.Count > 0);
        };

        /// <summary>A copy of the state (the dump's structuredClone): through the game's own JSON.</summary>
        static GameState Clone(GameState s) => Json.Parse<GameState>(Json.Stringify(s));

        /// <summary>A free general rack position (no pallet, not reserved), first in the layout's order.</summary>
        static string FreeRack(SimHarness h, GameState s)
        {
            var L = h.L();
            return L.rackSlotIds.FindFirst(id => L.slots[id].zone == SlotZone.general && !Truthy(s.slots[id].palletId) && !Truthy(s.slots[id].reservedBy));
        }

        static Pallet SlotPallet(GameState s) => s.pallets.Find(p => p.loc.kind == "slot");
        static List<Forklift> Forklifts(GameState s) => s.forklifts.Values;
        static StaffMember IdleMember(GameState s) => s.staff.Find(m => !Truthy(m.pushing) && !(m.train != null && m.train.Count > 0));
        static Task FirstPending(GameState s) => s.tasks.Find(x => x.status == TaskStatus.pending);
        static Truck WithCargo(GameState s) => s.trucks.Find(x => x.cargo.Count > 0);
        static Pallet OnBelt(GameState s, bool withLane) => s.pallets.Find(x => x.loc is PalletOnConveyor c && (!withLane || Truthy(c.lane)));

        static PalletOnConveyor Belt(string dockId, double at, string lane) => new PalletOnConveyor { dockId = dockId, seg = "test-seg", s = at, ps = 0, lane = lane, held = 0 };

        /// <summary>The dump's CORRUPTIONS, in its order: each returns false when the state has nothing to break that way.</summary>
        static readonly (string name, Func<GameState, SimHarness, bool> apply)[] CORRUPTIONS =
        {
            ("lock-ghost-holder", (s, h) =>
            {
                s.locks["test:zone"] = "FL-99";
                return true;
            }),
            ("lock-unknown-to-holder", (s, h) =>
            {
                s.locks["test:zone"] = Forklifts(s)[0].id;
                return true;
            }),
            ("lock-unheld", (s, h) =>
            {
                Forklifts(s)[0].locks.Add("test:zone");
                return true;
            }),
            ("lock-shared", (s, h) =>
            {
                var fl = Forklifts(s);
                fl[0].locks.Add("test:zone");
                fl[1].locks.Add("test:zone");
                s.locks["test:zone"] = fl[0].id;
                return true;
            }),
            ("lock-stolen", (s, h) =>
            {
                if (s.locks.Count == 0) return false;
                string zone = s.locks.Keys[0];
                string holder = s.locks[zone];
                var g = Forklifts(s).FindFirst(f => f.id != holder);
                s.locks[zone] = g.id;
                return true;
            }),
            ("lock-null-holder", (s, h) =>
            {
                s.locks["test:zone"] = null;
                return true;
            }),
            ("slot-emptied", (s, h) =>
            {
                var p = SlotPallet(s);
                s.slots[((PalletInSlot)p.loc).slotId].palletId = null;
                return true;
            }),
            ("slot-double", (s, h) =>
            {
                s.slots[FreeRack(h, s)].palletId = SlotPallet(s).id;
                return true;
            }),
            ("slot-ghost-pallet", (s, h) =>
            {
                s.slots[FreeRack(h, s)].palletId = "P-00000";
                return true;
            }),
            ("truck-missing", (s, h) =>
            {
                SlotPallet(s).loc = new PalletOnTruck("TRK-0000");
                return true;
            }),
            ("truck-twice", (s, h) =>
            {
                var t = WithCargo(s);
                if (t == null) return false;
                t.cargo.Add(t.cargo[0]);
                return true;
            }),
            ("truck-foreign", (s, h) =>
            {
                var t = WithCargo(s);
                if (t == null) return false;
                t.cargo.Add(SlotPallet(s).id);
                return true;
            }),
            ("truck-empty-cargo-ghost", (s, h) =>
            {
                var t = s.trucks.Count > 0 ? s.trucks.Values[0] : null;
                if (t == null) return false;
                t.cargo.Add("P-00000");
                return true;
            }),
            ("forklift-empty-handed", (s, h) =>
            {
                var f = Forklifts(s).FindFirst(x => !Truthy(x.carried));
                if (f == null) return false;
                SlotPallet(s).loc = new PalletOnForklift(f.id);
                return true;
            }),
            ("forklift-missing", (s, h) =>
            {
                SlotPallet(s).loc = new PalletOnForklift("FL-99");
                return true;
            }),
            ("forklift-phantom-load", (s, h) =>
            {
                var f = Forklifts(s).FindFirst(x => !Truthy(x.carried));
                if (f == null) return false;
                f.carried = SlotPallet(s).id;
                return true;
            }),
            ("forklift-ghost-load", (s, h) =>
            {
                var f = Forklifts(s).FindFirst(x => !Truthy(x.carried));
                if (f == null) return false;
                f.carried = "P-00000";
                return true;
            }),
            ("staff-not-pushing", (s, h) =>
            {
                SlotPallet(s).loc = new PalletWithStaff(IdleMember(s).id);
                return true;
            }),
            ("staff-missing", (s, h) =>
            {
                SlotPallet(s).loc = new PalletWithStaff("ST-999");
                return true;
            }),
            ("staff-push-unheld", (s, h) =>
            {
                var m = IdleMember(s);
                var p = SlotPallet(s);
                var e = FreeRack(h, s);
                p.loc = new PalletWithStaff(m.id);
                m.pushing = p.id;
                m.pushTo = e;
                return true;
            }),
            ("staff-push-held", (s, h) =>
            {
                var m = IdleMember(s);
                var p = SlotPallet(s);
                var e = FreeRack(h, s);
                p.loc = new PalletWithStaff(m.id);
                m.pushing = p.id;
                m.pushTo = e;
                s.slots[e].reservedBy = $"push:{m.id}";
                return true;
            }),
            ("staff-train-held", (s, h) =>
            {
                var m = IdleMember(s);
                var p = SlotPallet(s);
                var e = FreeRack(h, s);
                p.loc = new PalletWithStaff(m.id);
                m.train = new List<TrainCage> { new TrainCage(p.id, e) };
                s.slots[e].reservedBy = $"push:{m.id}";
                return true;
            }),
            ("staff-train-unheld", (s, h) =>
            {
                var m = IdleMember(s);
                var p = SlotPallet(s);
                var e = FreeRack(h, s);
                p.loc = new PalletWithStaff(m.id);
                m.train = new List<TrainCage> { new TrainCage("P-00000", "nowhere"), new TrainCage(p.id, e) };
                s.slots[e].reservedBy = "T-0000";
                return true;
            }),
            ("push-reservation-orphan", (s, h) =>
            {
                s.slots[FreeRack(h, s)].reservedBy = $"push:{IdleMember(s).id}";
                return true;
            }),
            ("push-reservation-nobody", (s, h) =>
            {
                s.slots[FreeRack(h, s)].reservedBy = "push:ST-999";
                return true;
            }),
            ("belt-reservation-orphan", (s, h) =>
            {
                s.slots[FreeRack(h, s)].reservedBy = $"belt:{SlotPallet(s).id}";
                return true;
            }),
            ("conveyor-bad", (s, h) =>
            {
                var e = FreeRack(h, s);
                SlotPallet(s).loc = Belt("D1", -1, e);
                return true;
            }),
            ("conveyor-nan", (s, h) =>
            {
                var d = s.docks.Find(x => x.conveyor != null) ?? s.docks.Values[0];
                SlotPallet(s).loc = Belt(d.id, double.NaN, null);
                return true;
            }),
            ("conveyor-infinite", (s, h) =>
            {
                var d = s.docks.Find(x => x.conveyor != null) ?? s.docks.Values[0];
                SlotPallet(s).loc = Belt(d.id, double.PositiveInfinity, null);
                return true;
            }),
            ("conveyor-held", (s, h) =>
            {
                var d = s.docks.Find(x => x.conveyor != null);
                if (d == null) return false;
                var p = SlotPallet(s);
                var e = FreeRack(h, s);
                p.loc = Belt(d.id, 0, e);
                s.slots[e].reservedBy = $"belt:{p.id}";
                return true;
            }),
            ("pallet-task-gone", (s, h) =>
            {
                SlotPallet(s).taskId = "T-0000";
                return true;
            }),
            ("slot-task-gone", (s, h) =>
            {
                s.slots[FreeRack(h, s)].reservedBy = "T-0000";
                return true;
            }),
            ("task-active-unowned", (s, h) =>
            {
                var t = FirstPending(s);
                if (t == null) return false;
                t.status = TaskStatus.active;
                t.forkliftId = null;
                return true;
            }),
            ("task-active-other", (s, h) =>
            {
                var t = FirstPending(s);
                var f = Forklifts(s).FindFirst(x => Truthy(x.taskId));
                if (t == null || f == null) return false;
                t.status = TaskStatus.active;
                t.forkliftId = f.id;
                return true;
            }),
            ("task-active-ghost", (s, h) =>
            {
                var t = FirstPending(s);
                if (t == null) return false;
                t.status = TaskStatus.active;
                t.forkliftId = "FL-99";
                return true;
            }),
            ("forklift-task-gone", (s, h) =>
            {
                var f = Forklifts(s).FindFirst(x => !Truthy(x.taskId));
                if (f == null) return false;
                f.taskId = "T-0000";
                return true;
            }),
            ("forklift-task-pending", (s, h) =>
            {
                var f = Forklifts(s).FindFirst(x => Truthy(x.taskId));
                if (f == null) return false;
                s.tasks[f.taskId].status = TaskStatus.pending;
                return true;
            }),
            ("forklift-task-null-owner", (s, h) =>
            {
                var f = Forklifts(s).FindFirst(x => Truthy(x.taskId));
                if (f == null) return false;
                s.tasks[f.taskId].forkliftId = null;
                return true;
            }),
            ("forklift-task-done", (s, h) =>
            {
                var f = Forklifts(s).FindFirst(x => Truthy(x.taskId));
                if (f == null) return false;
                s.tasks[f.taskId].status = TaskStatus.done;
                return true;
            }),
            ("charger-orphan", (s, h) =>
            {
                var c = s.chargers.Count > 0 ? s.chargers.Values[0] : null;
                if (c == null) return false;
                c.forkliftId = Forklifts(s).FindFirst(f => f.chargerId != c.id).id;
                return true;
            }),
            ("charger-ghost", (s, h) =>
            {
                var c = s.chargers.Count > 0 ? s.chargers.Values[0] : null;
                if (c == null) return false;
                c.forkliftId = "FL-99";
                return true;
            }),
            ("forklift-charger-ghost", (s, h) =>
            {
                var f = Forklifts(s).FindFirst(x => !Truthy(x.chargerId));
                if (f == null) return false;
                f.chargerId = "CH-99";
                return true;
            }),
            ("numbers", (s, h) =>
            {
                var fl = Forklifts(s);
                fl[0].x = double.NaN;
                fl[0].battery = double.PositiveInfinity;
                fl[0].stepProgress = double.NegativeInfinity;
                fl[1].heading = double.NaN;
                fl[1].fork = 1e21;
                fl[1].speed = -0.0;
                return true;
            }),
            ("step-negative", (s, h) =>
            {
                Forklifts(s)[0].stepIndex = -1;
                return true;
            }),
            ("step-past", (s, h) =>
            {
                var f = Forklifts(s).FindFirst(x => x.steps.Count > 0);
                if (f == null) return false;
                f.stepIndex = f.steps.Count + 1;
                return true;
            }),
            ("step-at-end", (s, h) =>
            {
                var f = Forklifts(s).FindFirst(x => x.steps.Count > 0);
                if (f == null) return false;
                f.stepIndex = f.steps.Count;
                return true;
            }),
            ("step-none", (s, h) =>
            {
                var f = Forklifts(s).FindFirst(x => x.steps.Count == 0);
                if (f == null) return false;
                f.stepIndex = 4;
                return true;
            }),
            ("many", (s, h) =>
            {
                var fl = Forklifts(s);
                s.locks["test:zone"] = "FL-99";
                fl[1].locks.Add("test:other");
                SlotPallet(s).taskId = "T-0000";
                s.slots[FreeRack(h, s)].reservedBy = "T-0001";
                fl[0].z = double.NaN;
                return true;
            }),
            // what a busy floor has in hand, undone one piece at a time
            ("lock-forgotten", (s, h) =>
            {
                var f = Forklifts(s).FindFirst(x => x.locks.Count > 0);
                if (f == null) return false;
                f.locks = new List<string>();
                return true;
            }),
            ("lock-released", (s, h) =>
            {
                if (s.locks.Count == 0) return false;
                s.locks.Remove(s.locks.Keys[0]);
                return true;
            }),
            ("forklift-drops-load", (s, h) =>
            {
                var f = Forklifts(s).FindFirst(x => Truthy(x.carried));
                if (f == null) return false;
                f.carried = null;
                return true;
            }),
            ("push-unreserve", (s, h) =>
            {
                var m = s.staff.Find(x => Truthy(x.pushing) && Truthy(x.pushTo));
                if (m == null) return false;
                s.slots[m.pushTo].reservedBy = null;
                return true;
            }),
            ("push-dropped", (s, h) =>
            {
                var m = s.staff.Find(x => Truthy(x.pushing));
                if (m == null) return false;
                m.pushing = null;
                return true;
            }),
            ("belt-unreserve", (s, h) =>
            {
                var p = OnBelt(s, true);
                if (p == null) return false;
                s.slots[((PalletOnConveyor)p.loc).lane].reservedBy = null;
                return true;
            }),
            ("belt-lane-moved", (s, h) =>
            {
                var p = OnBelt(s, true);
                if (p == null) return false;
                ((PalletOnConveyor)p.loc).lane = FreeRack(h, s);
                return true;
            }),
            ("dock-conveyor-removed", (s, h) =>
            {
                var p = OnBelt(s, false);
                if (p == null) return false;
                s.docks[((PalletOnConveyor)p.loc).dockId].conveyor = null;
                return true;
            }),
            ("truck-gone", (s, h) =>
            {
                var t = WithCargo(s);
                if (t == null) return false;
                s.trucks.Remove(t.id);
                return true;
            }),
            ("task-deleted", (s, h) =>
            {
                var f = Forklifts(s).FindFirst(x => Truthy(x.taskId));
                if (f == null) return false;
                s.tasks.Remove(f.taskId);
                return true;
            }),
        };

        public static IEnumerable<object[]> Bases()
        {
            foreach (var p in ((JObject)Dump["corruptions"]).Properties()) yield return new object[] { p.Name };
        }

        /// <summary>
        /// The bases compared with the C# game's own recording (invariants-cs.json, its "corruptions"): the realistic operations
        /// pass plays each base to a different moment (CS_GAMES says what), so the ids and the words naming them differ; what
        /// is broken, and how each check words it, is the original's.
        /// </summary>
        static readonly HashSet<string> CS_BASES = new HashSet<string> { "classic", "unit", "classic-busy", "unit-busy" };

        /// <summary>A base's tick, its own checks, and each corruption's applied and checks, as the dump records them; and how many applied.</summary>
        static (JObject got, int applied) Broken(string name)
        {
            var h = Base(name);
            var got = new JObject { ["tick"] = h.s.tick, ["clean"] = Strings(CheckInvariants(h.s)) };
            var basis = Clone(h.s);
            Assert.Equal(Fingerprint(h.s), Fingerprint(basis));
            int applied = 0;
            foreach (var (corruption, apply) in CORRUPTIONS)
            {
                var s = Clone(basis);
                bool did = apply(s, h);
                if (did) applied++;
                got[corruption] = new JObject
                {
                    ["applied"] = did,
                    ["locks"] = Strings(LockViolations(s)),
                    ["pallets"] = Strings(PalletViolations(s)),
                    ["tasks"] = Strings(TaskViolations(s)),
                    ["numbers"] = Strings(NumberViolations(s)),
                    ["all"] = Strings(CheckInvariants(s)),
                };
            }
            return (got, applied);
        }

        [Theory]
        [MemberData(nameof(Bases))]
        public void ReportsBrokenStatesAsTheTypeScriptInvariantsDo(string name)
        {
            var ts = (JObject)Dump["corruptions"][name];
            var want = CS_BASES.Contains(name) ? (JObject)Fixture.Load(CS_FIXTURE)["corruptions"][name] : ts;
            string whose = CS_BASES.Contains(name) ? " (against the C# game's own recording)" : "";
            var names = new List<string>();
            foreach (var p in ts.Properties()) if (p.Name != "tick" && p.Name != "clean") names.Add(p.Name);
            Assert.Equal(names, CORRUPTIONS.Map(c => c.name));
            var (got, applied) = Broken(name);
            Same(want["tick"], got["tick"], $"{name}: the tick the base stopped on{whose}");
            Same(want["clean"], got["clean"], $"{name}: the base itself{whose}");
            foreach (var (corruption, _) in CORRUPTIONS) Same(want[corruption], got[corruption], $"{name}, {corruption}{whose}");
            // a base of the C# game's own: nothing broken in it before the corruptions
            if (CS_BASES.Contains(name)) Assert.Empty((JArray)got["clean"]);
            Assert.True(applied >= 35, $"only {applied} corruptions applied on {name}");
        }

        [Fact]
        public void FreshGamesBreakNothing()
        {
            foreach (var h in new[] { Create(), Create(start: "unit"), Create(tutorial: true), Create(seed: 3), Create(tutorial: true, seed: 11, start: "unit") })
            {
                Assert.Empty(CheckInvariants(h.s));
                h.Run(120);
                Assert.Empty(CheckInvariants(h.s));
            }
        }
    }
}
