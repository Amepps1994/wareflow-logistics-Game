using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace WareFlow.Sim.Tools
{
    /// <summary>
    /// Forklift traffic check (the original scripts/traffic.ts): runs busy sites on autopilot over several seeds and
    /// reports how the fleet's traffic behaves: ghosts (a forklift drove through another to break a jam, and why), stalls,
    /// waits, overlaps, invariants, and on further lines the overlap depth, drive-through seconds, the 99th percentile
    /// wait, shipments per game hour, job waits, one stopped forklift holding up many, stall places and the backlog.
    /// Staged scenarios (`staged`, not in `all`): breakdowns by a lane mouth, a forklift held by the player beside a
    /// mouth, a save and reload mid-run, chargers from 60%, a short crew.
    ///
    ///   traffic [scenario|all|staged|everything] [seeds=6] [simMinutes=60] [verbose] [diag] [--json=&lt;file&gt;]
    /// (a scenario name matches every scenario it starts; `=name` or `a,b,c` picks those exactly)
    /// </summary>
    public static class Traffic
    {
        sealed class TScenario
        {
            public string name;
            public string site;
            public int? level;
            public UpgradeId[] upgrades;
            /// <summary>Sign every contract offer that arrives (busier yard).</summary>
            public bool busy;
            /// <summary>Every ten sim minutes, the forklift driving nearest a lane mouth on the cross aisle breaks down there.</summary>
            public bool breakdowns;
            /// <summary>One forklift is sent by the player to hold position on the cross aisle right beside a lane mouth.</summary>
            public bool hold;
            /// <summary>Halfway through, the game is saved and loaded again, and runs on from the loaded copy.</summary>
            public bool reload;
            /// <summary>Auto-charge below this battery level (Settings): set high, the forklifts queue for the chargers.</summary>
            public double? chargeThreshold;
            /// <summary>Operators a shift, set by hand: fewer than the forklifts.</summary>
            public int? operators;
        }

        static UpgradeId[] Many(UpgradeId id, int n) => Enumerable.Repeat(id, n).ToArray();

        static readonly List<TScenario> SCENARIOS = new List<TScenario>
        {
            new TScenario { name = "southfield", busy = true },
            new TScenario { name = "southfield-4fl", busy = true, upgrades = new[] { UpgradeId.buyForklift, UpgradeId.buyForklift } },
            new TScenario { name = "southfield-cold", busy = true, level = 3, upgrades = new[] { UpgradeId.coldRoom, UpgradeId.buyForklift } },
            new TScenario
            {
                name = "southfield-max",
                busy = true,
                level = 3,
                upgrades = new[] { UpgradeId.extraDock, UpgradeId.extraDock, UpgradeId.expandedStorage, UpgradeId.expandedStorage, UpgradeId.expandedStorage, UpgradeId.fastCharger, UpgradeId.coldRoom }.Concat(Many(UpgradeId.buyForklift, 6)).ToArray(),
            },
            new TScenario { name = "eastport", site = "eastport", busy = true, level = 3 },
            new TScenario { name = "regional", site = "regional", busy = true, level = 4 },
            new TScenario { name = "regional-10fl", site = "regional", busy = true, level = 4, upgrades = Many(UpgradeId.buyForklift, 6) },
            new TScenario { name = "staged-breakdowns", busy = true, upgrades = new[] { UpgradeId.buyForklift, UpgradeId.buyForklift }, breakdowns = true },
            new TScenario { name = "staged-held-by-mouth", busy = true, upgrades = new[] { UpgradeId.buyForklift, UpgradeId.buyForklift }, hold = true },
            new TScenario { name = "staged-reload", busy = true, upgrades = new[] { UpgradeId.buyForklift, UpgradeId.buyForklift }, reload = true },
            new TScenario { name = "staged-chargers", busy = true, upgrades = new[] { UpgradeId.buyForklift, UpgradeId.buyForklift }, chargeThreshold = 60 },
            new TScenario { name = "staged-crew", busy = true, upgrades = new[] { UpgradeId.buyForklift, UpgradeId.buyForklift }, operators = 2 },
        };

        static bool STAGED(TScenario sc) => sc.breakdowns || sc.hold || sc.reload || (sc.chargeThreshold ?? 0) != 0 || sc.operators != null;

        static Simulation Build(TScenario sc, int seed)
        {
            GameState state;
            if (sc.site != null)
            {
                var bas = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = seed });
                var progress = Json.Parse<Progress>(Json.Stringify(bas.progress));
                progress.level = sc.level ?? 4;
                state = InitialState.CreateSiteState(sc.site, new SiteOpening { seed = seed, time = 0, tick = 0, day = 1, cash = 200000, reputation = 80, progress = progress });
            }
            else state = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = seed });
            var sim = new Simulation(state);
            var cmd = new GameCommands(sim);
            if (sc.level != null && sc.level != 0 && sc.level > sim.state.progress.level) sim.state.progress.level = sc.level.Value;
            foreach (var u in sc.upgrades ?? new UpgradeId[0])
            {
                sim.state.economy.cash += 60000;
                var r = cmd.PurchaseUpgrade(u);
                if (!r.ok) Console.WriteLine($"  {sc.name}: {u} not bought: {r.message}");
            }
            if ((sc.chargeThreshold ?? 0) != 0) cmd.SetChargeThreshold(sc.chargeThreshold.Value);
            if (sc.operators != null)
            {
                cmd.SetAutoCrew(false);
                foreach (var sh in new[] { ShiftId.day, ShiftId.evening, ShiftId.night }) cmd.SetStaffCount(sh, FloorRole.@operator, sc.operators.Value);
            }
            return sim;
        }

        sealed class Ghost
        {
            public double t;
            public string why;
            public string where;
            public string f;
            public string o;
            public string note;
        }

        static string F1(double x) => Js.Fixed(x, 1);

        static string ZoneOf(GameState s, Forklift f)
        {
            var L = Site.GetLayout(s);
            return L.nodes[TaskSystem.CurrentNode(L, f)]?.zone ?? "?";
        }

        static string Describe(GameState s, Forklift f)
        {
            var st = f.steps.At(f.stepIndex);
            var bits = new List<string> { $"{f.id} {f.status} in {ZoneOf(s, f)} at ({F1(f.x)}, {F1(f.z)}) h={Js.Fixed(f.heading, 2)}", $"op={st?.op ?? "none"}" };
            if (st is StepDrive drive)
            {
                int i = f.stepProgress == 0.5 ? 0 : (int)Math.Floor(f.stepProgress);
                var next = new List<string>();
                for (int k = i; k < Math.Min(i + 3, drive.path.Count); k++) next.Add($"({F1(drive.path[k].x)},{F1(drive.path[k].z)})");
                bits.Add($"next {string.Join(" ", next)}");
            }
            if (!StaffSystem.Crewed(s, f)) bits.Add("UNCREWED");
            if (f.brokenUntil > s.time) bits.Add("broken");
            if (!string.IsNullOrEmpty(f.parkedAt)) bits.Add($"parkedAt={f.parkedAt}");
            if (!string.IsNullOrEmpty(f.chargerId)) bits.Add($"charger={f.chargerId}");
            if (!string.IsNullOrEmpty(f.waitingFor)) bits.Add($"waitingFor={f.waitingFor}");
            if (f.locks.Count > 0) bits.Add($"locks={string.Join("+", f.locks)}");
            if (!string.IsNullOrEmpty(f.taskId)) bits.Add($"task={f.taskId}");
            if (!string.IsNullOrEmpty(f.blockedBy)) bits.Add($"blockedBy={f.blockedBy}");
            if (f.junctions != null && f.junctions.Count > 0) bits.Add($"boxes={string.Join("+", f.junctions.Select(h => $"{h.box}:{h.cells}/{h.dir}{(h.entered ? "" : "?")}"))}");
            if (f.junctionWait != null) bits.Add($"boxWait={f.junctionWait.box}");
            if (!string.IsNullOrEmpty(f.blockedBy) && !string.IsNullOrEmpty(Junctions.GateNote(f))) bits.Add($"[gate: {Junctions.GateNote(f)}]");
            return string.Join(" ", bits);
        }

        /// <summary>Follow the line of forklifts in front of `f` (starting at `o`) to whatever holds it up.</summary>
        static (Forklift r, bool cycle) RootOf(GameState s, Forklift f, Forklift o)
        {
            var seen = new HashSet<string> { f.id };
            var cur = o;
            for (int k = 0; k < 16; k++)
            {
                if (seen.Contains(cur.id)) return (cur, true);
                seen.Add(cur.id);
                var op = cur.steps.At(cur.stepIndex)?.op;
                if (op == "drive" && cur.speed < 0.05 && !string.IsNullOrEmpty(cur.blockedBy) && s.forklifts[cur.blockedBy] != null)
                {
                    cur = s.forklifts[cur.blockedBy];
                    continue;
                }
                if (op == "acquire" && !string.IsNullOrEmpty(cur.waitingFor) && !string.IsNullOrEmpty(s.locks[cur.waitingFor]) && s.forklifts[s.locks[cur.waitingFor]] != null)
                {
                    var h = s.forklifts[s.locks[cur.waitingFor]];
                    if (seen.Contains(h.id)) return (cur, true);
                }
                return (cur, false);
            }
            return (cur, true);
        }

        static string Place(GameState s, Forklift f)
        {
            var L = Site.GetLayout(s);
            string z = ZoneOf(s, f);
            if (z != "main") return z;
            if (f.parked > 0.01) return "parked off the aisle";
            bool inMouth = L.nodes.Some(n => n.zone != "main" && !string.IsNullOrEmpty(n.entry) && Math.Abs(L.nodes[n.entry].x - f.x) < 1.2 + 1.5);
            return inMouth ? "aisle by a mouth" : "aisle";
        }

        static string RootKind(GameState s, Forklift f, Forklift o)
        {
            var (r, cycle) = RootOf(s, f, o);
            if (cycle) return $"cycle ({Place(s, r)})";
            var op = r.steps.At(r.stepIndex)?.op;
            if (!StaffSystem.Crewed(s, r)) return $"uncrewed {Place(s, r)}";
            if (r.brokenUntil > s.time) return $"broken {Place(s, r)}";
            if (r.steps.Count == 0) return $"idle {Place(s, r)}";
            if (op == "acquire") return $"queued {Place(s, r)}";
            return $"{op} {Place(s, r)}";
        }

        /// <summary>Where a forklift is on the plan: a junction box, the stretch of cross aisle between two boxes, a lane, a bay.</summary>
        static string SpotOf(GameState s, Forklift f)
        {
            if (f.parked > 0.01) return !string.IsNullOrEmpty(f.chargerId) ? "charger bay" : "parking bay";
            if (Math.Abs(f.z - Site.INTERIOR.crossZ) > Junctions.BOX_DEPTH) return ZoneOf(s, f);
            var L = Site.GetLayout(s);
            var b = Junctions.JunctionBoxes(L).FindFirst(x => f.x >= x.x0 && f.x <= x.x1);
            if (b != null) return b.id;
            var st = Junctions.StretchAround(L, f.x);
            return $"{(Js.Finite(st.x0) ? F1(st.x0) : "W")}~{(Js.Finite(st.x1) ? F1(st.x1) : "E")}";
        }

        /// <summary>The kind of place `SpotOf` names.</summary>
        static string PlaceKind(string spot) => spot.StartsWith("J", StringComparison.Ordinal) ? "in a junction" : spot.Contains("~") ? "between junctions" : spot.Contains("bay") ? $"in a {spot}" : "in a lane";

        struct Pose
        {
            public double x, z, h;
        }

        static string MotionOf(Forklift f, Pose? prev)
        {
            if (prev == null) return f.speed > 0.05 ? "driving" : "standing";
            if (Math.Abs(MathUtil.AngleDiff(prev.Value.h, f.heading)) > 0.02) return "turning";
            return JsMath.Hypot(f.x - prev.Value.x, f.z - prev.Value.z) > 0.01 ? "driving" : "standing";
        }

        static string StandingAs(GameState s, Forklift f)
        {
            var op = f.steps.At(f.stepIndex)?.op;
            if (f.brokenUntil > s.time) return "broken down";
            if (!StaffSystem.Crewed(s, f)) return "uncrewed";
            if (op == null) return !string.IsNullOrEmpty(f.chargerId) ? "plugged in" : "idle";
            if (op == "acquire") return "queueing for a lane";
            if (op == "drive") return "held up";
            return $"at work ({op})";
        }

        static string Mechanism(GameState s, Forklift a, Forklift b, Pose? pa, Pose? pb)
        {
            string ma = MotionOf(a, pa);
            string mb = MotionOf(b, pb);
            if (ma == "standing" && mb == "standing") return $"both standing: {string.Join(" / ", new List<string> { StandingAs(s, a), StandingAs(s, b) }.Sorted((x, y) => string.CompareOrdinal(x, y)))}";
            if (ma == "turning" || mb == "turning")
            {
                var t = ma == "turning" ? a : b;
                var o = t == a ? b : a;
                return $"turning {PlaceKind(SpotOf(s, t))}, into one {(MotionOf(o, o == a ? pa : pb) == "standing" ? StandingAs(s, o) : "moving")}";
            }
            if (ma == "driving" && mb == "driving")
            {
                double c = JsMath.Cos(a.heading - b.heading);
                return $"{(c > 0.7 ? "following" : c < -0.7 ? "oncoming" : "crossing")} {PlaceKind(SpotOf(s, a))}";
            }
            var st = ma == "standing" ? a : b;
            return $"driving into one {StandingAs(s, st)} {PlaceKind(SpotOf(s, st))}";
        }

        static string EdgeKind(GameState s, Forklift a, Forklift b)
        {
            if (!string.IsNullOrEmpty(a.waitingFor) && s.locks[a.waitingFor] == b.id) return "lane";
            var st = a.steps.At(a.stepIndex);
            if (st is StepAdvance) return "bay";
            if (a.junctionWait != null) return "junction";
            if (st is StepDrive drive)
            {
                int i = a.stepProgress == 0.5 ? 0 : (int)Math.Floor(a.stepProgress);
                var p = drive.path[Math.Min(i, drive.path.Count - 1)];
                if (JsMath.Hypot(p.x - a.x, p.z - a.z) > 0.04 && Math.Abs(MathUtil.AngleDiff(a.heading, JsMath.Atan2(p.z - a.z, p.x - a.x))) > 0.85) return "turn";
            }
            return "behind";
        }

        sealed class Stall
        {
            public double secs;
            public string what;
            public double since;
        }

        sealed class LongestJob
        {
            public double secs;
            public string what;
            public Dictionary<string, double> causes;
        }

        sealed class Result
        {
            public Dictionary<string, double> mech = new Dictionary<string, double>(), onsets = new Dictionary<string, double>(), rings = new Dictionary<string, double>(), ghostSpots = new Dictionary<string, double>();
            public Dictionary<string, List<string>> ringNotes = new Dictionary<string, List<string>>(), mechNotes = new Dictionary<string, List<string>>();
            public List<Ghost> ghosts = new List<Ghost>();
            public double moves;
            public double hours;
            public List<Stall> stalls = new List<Stall>();
            public List<double> waits = new List<double>();
            public int overlaps;
            public List<string> overlapNotes = new List<string>();
            public Dictionary<string, double> overlapKinds = new Dictionary<string, double>();
            public List<string> violations = new List<string>();
            public double tickMs;
            public int overlapDeep;
            public double overlapMax;
            public Dictionary<string, double> deepKinds = new Dictionary<string, double>();
            public int ghostTail;
            public List<string> deepNotes = new List<string>();
            public double ghostSecs;
            public int shipments;
            public List<double> jobWaits = new List<double>();
            public int unserved;
            public int multiBlock;
            public Dictionary<string, double> stallPlaces = new Dictionary<string, double>();
            public double dockedSecs;
            public double dockWaitSecs;
            public Dictionary<string, double> pendingBy = new Dictionary<string, double>();
            public Dictionary<string, double> heldByLane = new Dictionary<string, double>();
            public List<double> listDone = new List<double>(), listOpen = new List<double>(), heldDone = new List<double>(), heldOpen = new List<double>();
            public Dictionary<string, double> unservedBy = new Dictionary<string, double>(), unservedType = new Dictionary<string, double>();
            public Dictionary<string, double> oldestIn = new Dictionary<string, double>(), oldestOut = new Dictionary<string, double>();
            public List<double> dwell = new List<double>();
            public double done;
            public double late;
            public Dictionary<string, double> fleet = new Dictionary<string, double>();
            public double sortUsed;
            public double sortCap;
            public double claimSamples;
            public double claimFull;
            public int starved;
            public LongestJob longestJob;
        }

        static void Inc(Dictionary<string, double> d, string k, double n = 1) => d[k] = d.Get(k) + n;

        /// <summary>Forklifts working each door's lane (as the dispatcher counts them for ForkliftsPerDoor).</summary>
        static Dictionary<string, int> DoorLoad(GameState s)
        {
            var o = new Dictionary<string, int>();
            foreach (var t in s.tasks.ValuesInPlace)
            {
                if (t.status != TaskStatus.active) continue;
                var d = TaskSystem.LaneOf(s, t);
                if (!string.IsNullOrEmpty(d)) o[d] = o.Get(d) + 1;
            }
            return o;
        }

        static readonly Regex SHUT = new Regex("shut", RegexOptions.CultureInvariant);
        static readonly Regex OFFLINE = new Regex("offline", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        static readonly Regex STAGING = new Regex("staging", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        static readonly Regex STORAGE = new Regex("storage", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        static readonly Regex OCCUPIED = new Regex("occupied", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        /// <summary>Why a job in the list has not started.</summary>
        static string PendingCause(GameState s, Task t, Dictionary<string, int> atDoor)
        {
            if (!string.IsNullOrEmpty(t.heldBy)) return SHUT.IsMatch(t.blockedReason ?? "") ? "lane shut (breakdown)" : t.heldBy == "sort" ? "held: sorting area full" : "held: lane full";
            if (!string.IsNullOrEmpty(t.blockedReason))
            {
                if (OFFLINE.IsMatch(t.blockedReason)) return "dock offline";
                if (STAGING.IsMatch(t.blockedReason)) return "staging lanes full";
                if (STORAGE.IsMatch(t.blockedReason)) return "storage full";
                if (OCCUPIED.IsMatch(t.blockedReason)) return "destination occupied";
                return "blocked: other";
            }
            string lane = TaskSystem.LaneOf(s, t);
            if (!string.IsNullOrEmpty(lane) && atDoor.Get(lane) >= TaskSystem.ForkliftsPerDoor(s)) return "door has its forklifts";
            if ((t.type == TaskType.load || t.type == TaskType.unload) && !(!string.IsNullOrEmpty(t.truckId) && s.trucks[t.truckId] != null && Helpers.IsDockedStatus(s.trucks[t.truckId]))) return "truck not at door";
            return "waiting for a forklift";
        }

        static string FleetState(GameState s, Forklift f)
        {
            if (f.brokenUntil > s.time) return "broken down";
            if (f.manual) return "player order";
            if (!StaffSystem.Crewed(s, f)) return "uncrewed";
            var op = f.steps.At(f.stepIndex)?.op;
            if (!string.IsNullOrEmpty(f.chargerId) || op == "charge") return "charging";
            if (!string.IsNullOrEmpty(f.taskId)) return "working";
            if (f.steps.Count > 0) return "parking";
            return f.parked > 0.01 ? "idle in a bay" : "idle on the floor";
        }

        /// <summary>Once a second: the job list by why each job waits, held times, the oldest job at each door, docked trucks, the fleet.</summary>
        static void SampleBacklog(GameState s, Result res, Dictionary<string, double> heldSecs, Dictionary<string, double> freeSecs, HashSet<string> starved, OrderedMap<Task> seen, Dictionary<string, double> dockedSince, Dictionary<string, Dictionary<string, double>> causesOf)
        {
            var atDoor = DoorLoad(s);
            void Note(Task t, double secs)
            {
                if (res.longestJob != null && res.longestJob.secs >= secs) return;
                var sh = !string.IsNullOrEmpty(t.shipmentId) ? s.shipments[t.shipmentId] : null;
                res.longestJob = new LongestJob
                {
                    secs = secs,
                    what = $"{t.id} {t.type}{(!string.IsNullOrEmpty(t.truckId) ? $" for {t.truckId}" : "")}{(sh != null ? $" ({sh.id}{(sh.collection ? ", collection" : "")})" : "")} lane {TaskSystem.LaneOf(s, t) ?? "-"} priority {Js.S(t.priority)}",
                    causes = causesOf.TryGetValue(t.id, out var c) ? new Dictionary<string, double>(c) : new Dictionary<string, double>(),
                };
            }
            var live = new HashSet<string>();
            foreach (var t in s.tasks.ValuesInPlace)
            {
                if (t.status == TaskStatus.active && seen.ContainsKey(t.id))
                {
                    // started since the last sample: its time in the list and held
                    seen.Remove(t.id);
                    res.listDone.Add(t.startedAt - t.createdAt);
                    Note(t, t.startedAt - t.createdAt);
                    causesOf.Remove(t.id);
                    if (heldSecs.TryGetValue(t.id, out var hs)) res.heldDone.Add(hs);
                    heldSecs.Remove(t.id);
                    freeSecs.Remove(t.id);
                    continue;
                }
                if (t.status != TaskStatus.pending) continue;
                live.Add(t.id);
                seen[t.id] = t;
                string c = PendingCause(s, t, atDoor);
                Inc(res.pendingBy, c);
                if (!causesOf.TryGetValue(t.id, out var cs)) causesOf[t.id] = cs = new Dictionary<string, double>();
                string key = !string.IsNullOrEmpty(t.heldBy) ? $"{c} ({t.heldBy})" : c;
                Inc(cs, key);
                Note(t, s.time - t.createdAt);
                if (!string.IsNullOrEmpty(t.heldBy))
                {
                    heldSecs[t.id] = heldSecs.Get(t.id) + 1;
                    Inc(res.heldByLane, t.heldBy);
                }
                if (c == "waiting for a forklift")
                {
                    double n = freeSecs.Get(t.id) + 1;
                    freeSecs[t.id] = n;
                    if (n >= 180) starved.Add(t.id);
                }
                double age = s.time - t.createdAt;
                string dock = t.type == TaskType.unload ? t.dockId : TaskSystem.LaneOf(s, t);
                if (!string.IsNullOrEmpty(dock))
                {
                    var book = t.type == TaskType.unload ? res.oldestIn : res.oldestOut;
                    book[dock] = Math.Max(book.TryGetValue(dock, out var b) ? b : 0, age);
                }
            }
            // jobs gone from the list without starting (cancelled: the truck left, the pallet went): forget them
            foreach (var id in seen.Keys)
            {
                if (live.Contains(id)) continue;
                if (s.tasks[id] == null)
                {
                    seen.Remove(id);
                    heldSecs.Remove(id);
                    freeSecs.Remove(id);
                }
            }
            foreach (var t in s.trucks.ValuesInPlace)
            {
                bool docked = !string.IsNullOrEmpty(t.assignedDock) && (t.status == TruckStatus.loading || t.status == TruckStatus.unloading || t.status == TruckStatus.waiting);
                if (docked && !dockedSince.ContainsKey(t.id)) dockedSince[t.id] = s.time;
                if (!docked && dockedSince.TryGetValue(t.id, out var since))
                {
                    res.dwell.Add(s.time - since);
                    dockedSince.Remove(t.id);
                }
            }
            foreach (var id in new List<string>(dockedSince.Keys)) if (s.trucks[id] == null) dockedSince.Remove(id);
            foreach (var f in s.forklifts.ValuesInPlace) Inc(res.fleet, FleetState(s, f));
            var L = Site.GetLayout(s);
            res.sortCap += L.sortSlotIds.Count;
            foreach (var id in L.sortSlotIds) if (!string.IsNullOrEmpty(s.slots[id]?.palletId)) res.sortUsed += 1;
            var claims = new Dictionary<string, double>();
            foreach (var kv in s.locks) if (s.forklifts[kv.Value] != null) claims[kv.Key] = 1;
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                var o = new List<string>();
                for (int k = f.stepIndex; k < f.steps.Count; k++)
                    if (f.steps[k] is StepAcquire acq && !f.locks.Contains(acq.zone) && !o.Contains(acq.zone)) o.Add(acq.zone);
                foreach (var z in o) Inc(claims, z);
            }
            foreach (var n in claims.Values)
            {
                res.claimSamples++;
                if (n >= 2) res.claimFull++;
            }
        }

        static Result RunOne(TScenario sc, int seed, double minutes, bool diag)
        {
            var sim = Build(sc, seed);
            var cmd = new GameCommands(sim);
            GameState S() => sim.state;
            var res = new Result();
            var causesOf = new Dictionary<string, Dictionary<string, double>>();
            // per job in the list: seconds held back for a lane, and seconds waiting with nothing in its way
            var heldSecs = new Dictionary<string, double>();
            var freeSecs = new Dictionary<string, double>();
            var starvedIds = new HashSet<string>();
            var seenTasks = new OrderedMap<Task>();
            var dockedSince = new Dictionary<string, double>();
            int lastDone = S().metrics.completedToday;
            int lastLate = S().metrics.lateToday;
            int shipped0 = S().progress.shipmentsCompleted;
            string held = "";
            var started = new HashSet<string>();
            var mouthXs = NavGraph.Mouths(Site.GetLayout(S())).Select(m => m.x).ToList();
            ForkliftSystem.trafficTraceGhost = (f, o, label) =>
            {
                int cut = label.IndexOf(" [", StringComparison.Ordinal);
                string why = cut >= 0 ? label.Substring(0, cut) : label;
                string chain = "";
                if (cut >= 0)
                {
                    string rest = label.Substring(cut + 2);
                    int next = rest.IndexOf(" [", StringComparison.Ordinal);
                    chain = next >= 0 ? rest.Substring(0, next) : rest;
                }
                int close = chain.IndexOf(']');
                var ids = (close >= 0 ? chain.Remove(close, 1) : chain).Split('→').Where(x => x.Length > 0).ToList();
                var seen = new HashSet<string>();
                var members = ids.Where(id => seen.Add(id)).Select(id => S().forklifts[id]).Where(x => x != null).ToList();
                string note = $"[{chain}\n        {string.Join("\n        ", members.Select(m => Describe(S(), m)))}";
                if (diag)
                {
                    // the waits round the ring (or along the line, when it is not one), and where the one driving through stands
                    var edges = new List<string>();
                    for (int k = 0; k + 1 < ids.Count; k++)
                    {
                        var a = S().forklifts[ids[k]];
                        var b = S().forklifts[ids[k + 1]];
                        if (a != null && b != null) edges.Add(EdgeKind(S(), a, b));
                    }
                    string shape = $"{why.Split(' ')[0]} {string.Join("+", edges.Sorted((x, y) => string.CompareOrdinal(x, y)))}";
                    Inc(res.rings, shape);
                    if (!res.ringNotes.TryGetValue(shape, out var ex)) res.ringNotes[shape] = ex = new List<string>();
                    if (ex.Count < 3) ex.Add($"{Format.ClockString(S().time)} at {SpotOf(S(), f)} {note}");
                    Inc(res.ghostSpots, SpotOf(S(), f));
                }
                res.ghosts.Add(new Ghost { t = S().time, why = $"{why}: {RootKind(S(), f, o)}", where = $"{ZoneOf(S(), f)}→{ZoneOf(S(), o)}", f = f.id, o = o.id, note = note });
            };
            var progress = new Dictionary<string, (string key, double since, string what)>();
            var waitStart = new Dictionary<string, double>();
            var lastMoves = new Dictionary<string, int>();
            var longest = new OrderedMap<Stall>();
            // (diag) each forklift's pose at the last overlap sample, and the pairs now deeper than 0.3 m inside one another
            var poses = new Dictionary<string, Pose>();
            var deepPairs = new HashSet<string>();
            var t0 = Stopwatch.StartNew();
            long ticks = (long)(minutes * 60 * 30);
            for (int i = 0; i < ticks; i++)
            {
                if (sc.reload && i == (long)Math.Floor(ticks / 2.0))
                {
                    // save and load mid-run, and carry on from the loaded copy
                    var loaded = SaveSystem.RestoreSave(JsJson.Parse(JsJson.Stringify(JsJson.From(SaveSystem.MakeSaveFile(sim.state, Meter.DefaultSettings())))));
                    if (loaded == null) throw new InvalidOperationException("the save did not load");
                    sim = new Simulation(loaded.state);
                    cmd = new GameCommands(sim);
                }
                if (sc.hold && held.Length == 0 && i >= 30 * 60 && i % 300 == 0)
                {
                    // a forklift free of a pallet is sent to wait on the aisle right by the second lane mouth, in the westbound lane
                    double mx = mouthXs[Math.Min(1, mouthXs.Count - 1)];
                    foreach (var f in S().forklifts.Values)
                    {
                        if (!string.IsNullOrEmpty(f.carried)) continue;
                        var r = cmd.ForkliftMoveTo(f.id, mx + FORKLIFT.mouthHalf + 0.4, Site.INTERIOR.crossZ - FORKLIFT.laneOffset);
                        if (r.ok)
                        {
                            held = f.id;
                            if (seed == 1000) Console.WriteLine($"  {sc.name}: {r.message}");
                            break;
                        }
                    }
                }
                if (sc.breakdowns && i > 0 && i % (30 * 600) == 0)
                {
                    // the forklift driving on the cross aisle nearest a lane mouth breaks down where it is
                    double Near(Forklift f) => Js.Min(mouthXs.Select(x => Math.Abs(x - f.x)));
                    var cand = S().forklifts.Values
                        .Filter(f => f.brokenUntil <= S().time && string.IsNullOrEmpty(f.carried) && f.speed > 0.3 && Math.Abs(f.z - Site.INTERIOR.crossZ) < 1.3)
                        .Sorted((a, b) =>
                        {
                            double d = Near(a) - Near(b);
                            return d != 0 && !double.IsNaN(d) ? d : string.CompareOrdinal(a.id, b.id) < 0 ? -1 : 1;
                        });
                    if (cand.Count > 0) EventSystem.BreakDown(SimContext.Make(S(), sim.effects, Balance.TICK), cand[0], 90);
                }
                sim.Tick();
                if (i % 60 == 0) sim.DrainEffects();
                foreach (var f in S().forklifts.ValuesInPlace) if (S().time < f.ghostUntil) res.ghostSecs += 1.0 / 30;
                if (i % 30 == 0)
                {
                    foreach (var t in S().tasks.ValuesInPlace)
                    {
                        if (t.status == TaskStatus.active && started.Add(t.id)) res.jobWaits.Add(t.startedAt - t.createdAt);
                    }
                    // one stopped forklift that will not move off by itself, holding up two or more
                    var roots = new Dictionary<string, double>();
                    foreach (var f in S().forklifts.ValuesInPlace)
                    {
                        if (f.status != ForkliftStatus.blocked || string.IsNullOrEmpty(f.blockedBy) || S().forklifts[f.blockedBy] == null) continue;
                        var (r, cycle) = RootOf(S(), f, S().forklifts[f.blockedBy]);
                        if (cycle) continue;
                        bool still = r.brokenUntil > S().time || !StaffSystem.Crewed(S(), r) || r.steps.Count == 0 || r.steps.At(r.stepIndex) is StepHold;
                        if (still) Inc(roots, r.id);
                    }
                    foreach (var n in roots.Values) if (n >= 2) res.multiBlock += 1;
                    foreach (var d in S().docks.ValuesInPlace)
                    {
                        var t = !string.IsNullOrEmpty(d.truckId) ? S().trucks[d.truckId] : null;
                        if (t == null || t.assignedDock != d.id || !(t.status == TruckStatus.loading || t.status == TruckStatus.unloading || t.status == TruckStatus.waiting)) continue;
                        res.dockedSecs += 1;
                        if (t.status == TruckStatus.waiting) res.dockWaitSecs += 1;
                    }
                    SampleBacklog(S(), res, heldSecs, freeSecs, starvedIds, seenTasks, dockedSince, causesOf);
                    var m = S().metrics;
                    res.done += m.completedToday >= lastDone ? m.completedToday - lastDone : m.completedToday;
                    res.late += m.lateToday >= lastLate ? m.lateToday - lastLate : m.lateToday;
                    lastDone = m.completedToday;
                    lastLate = m.lateToday;
                }
                var events = S().events;
                for (int k = 0; k < events.Count; k++)
                {
                    var ev = events[k];
                    if (!ev.resolved && S().time - ev.createdAt > 4) cmd.ResolveEvent(ev.id, ev.defaultOption);
                }
                if (sc.busy && i % 900 == 0)
                {
                    foreach (var o in new List<ContractOffer>(S().contracts.offers))
                        if (o.renewalOf == null && string.IsNullOrEmpty(ContractSystem.MissingFor(S(), o.skus))) cmd.AcceptOffer(o.id);
                }
                foreach (var f in S().forklifts.ValuesInPlace)
                {
                    // moves: drops completed (movesToday resets each day)
                    int mm = lastMoves.TryGetValue(f.id, out var lm) ? lm : f.movesToday;
                    res.moves += f.movesToday >= mm ? f.movesToday - mm : f.movesToday;
                    lastMoves[f.id] = f.movesToday;
                    // waits in traffic or a lane queue
                    bool waiting = f.status == ForkliftStatus.queued || f.status == ForkliftStatus.blocked;
                    if (waiting && !waitStart.ContainsKey(f.id)) waitStart[f.id] = S().time;
                    if (!waiting && waitStart.TryGetValue(f.id, out var ws))
                    {
                        res.waits.Add(S().time - ws);
                        waitStart.Remove(f.id);
                    }
                    // progress: position, step, fork, battery while charging
                    var op = f.steps.At(f.stepIndex)?.op;
                    bool excused = f.steps.Count == 0 || op == "charge" || op == "hold" || !StaffSystem.Crewed(S(), f) || f.brokenUntil > S().time;
                    string key = excused ? "excused" : $"{F1(f.x)},{F1(f.z)}|{f.stepIndex}|{f.steps.Count}|{Js.Fixed(f.fork, 2)}|{Js.Fixed(f.heading, 2)}|{(op == "pick" || op == "drop" || op == "scan" || op == "paperwork" ? F1(f.stepProgress) : "")}";
                    bool has = progress.TryGetValue(f.id, out var p);
                    if (has && p.key != key && p.key != "excused" && S().time - p.since >= 10)
                    {
                        string where = p.what.Length > 0 ? p.what : Place(S(), f);
                        Inc(res.stallPlaces, where, S().time - p.since);
                    }
                    if (!has || p.key != key) progress[f.id] = (key, S().time, excused ? "" : Place(S(), f));
                    else if (!excused)
                    {
                        double secs = S().time - p.since;
                        var best = longest[f.id];
                        if (best == null || secs > best.secs)
                        {
                            // the picture 30 s into the stall (at its end the jam is already breaking up)
                            string what;
                            if (best != null && best.since == p.since && best.secs >= 30) what = best.what;
                            else
                            {
                                string others = string.Concat(S().forklifts.Values.Filter(o => o != f).Select(o => $"\n        {Describe(S(), o)}"));
                                what = $"{Format.ClockString(S().time)} {Describe(S(), f)}{others}";
                            }
                            longest[f.id] = new Stall { secs = secs, what = what, since = p.since };
                        }
                    }
                }
                if (i % 3 == 0)
                {
                    var fl = S().forklifts.Values;
                    for (int a = 0; a < fl.Count; a++)
                    {
                        for (int b = a + 1; b < fl.Count; b++)
                        {
                            var fa = fl[a];
                            var fb = fl[b];
                            if (!Invariants.FootprintsOverlap(fa, fb))
                            {
                                if (diag) deepPairs.Remove($"{fa.id}|{fb.id}");
                                continue;
                            }
                            bool ghosting = S().time < fa.ghostUntil || S().time < fb.ghostUntil;
                            if (ghosting) continue;
                            // still coming out of the one it drove through (it carries on until clear): part of that drive-through
                            if (S().time < fa.ghostUntil + 3 || S().time < fb.ghostUntil + 3)
                            {
                                res.ghostTail++;
                                continue;
                            }
                            res.overlaps++;
                            string kind = string.Join(" × ", new[] { fa, fb }.Select(x => $"{x.steps.At(x.stepIndex)?.op ?? (!string.IsNullOrEmpty(x.parkedAt) ? "parked" : !string.IsNullOrEmpty(x.chargerId) ? "charger" : "idle")}@{Place(S(), x)}").ToList().Sorted((x, y) => string.CompareOrdinal(x, y)));
                            double depth = Invariants.FootprintDepth(fa, fb);
                            if (depth > 0.3)
                            {
                                res.overlapDeep++;
                                Inc(res.deepKinds, kind);
                                if (diag)
                                {
                                    string mech = Mechanism(S(), fa, fb, poses.TryGetValue(fa.id, out var pa) ? pa : (Pose?)null, poses.TryGetValue(fb.id, out var pb) ? pb : (Pose?)null);
                                    Inc(res.mech, mech);
                                    if (!res.mechNotes.TryGetValue(mech, out var mx)) res.mechNotes[mech] = mx = new List<string>();
                                    string clock = Format.ClockString(S().time);
                                    if (mx.Count < 2 && !mx.Any(n => n.StartsWith(clock.Substring(0, 3), StringComparison.Ordinal))) mx.Add($"{clock} depth {Js.Fixed(depth, 2)} {Describe(S(), fa)}  ×  {Describe(S(), fb)}");
                                    if (deepPairs.Add($"{fa.id}|{fb.id}")) Inc(res.onsets, mech);
                                }
                                string c = Format.ClockString(S().time);
                                if (res.deepNotes.Count < 6 && !res.deepNotes.Any(n => n.StartsWith(c.Substring(0, 4), StringComparison.Ordinal))) res.deepNotes.Add($"{c} depth {Js.Fixed(depth, 2)} {Describe(S(), fa)}  ×  {Describe(S(), fb)}");
                            }
                            res.overlapMax = Math.Max(res.overlapMax, depth);
                            Inc(res.overlapKinds, kind);
                            if (res.overlapNotes.Count < 4) res.overlapNotes.Add($"{Format.ClockString(S().time)} {Describe(S(), fa)}  ×  {Describe(S(), fb)}");
                        }
                    }
                    if (diag) foreach (var f in fl) poses[f.id] = new Pose { x = f.x, z = f.z, h = f.heading };
                }
                if (i % 30 == 0)
                {
                    foreach (var v in Invariants.CheckInvariants(S())) if (res.violations.Count < 20) res.violations.Add($"{Format.ClockString(S().time)} {v}");
                }
            }
            res.tickMs = t0.Elapsed.TotalMilliseconds / ticks;
            res.shipments = S().progress.shipmentsCompleted - shipped0;
            res.unserved = S().tasks.CountWhere(t => t.status == TaskStatus.pending && S().time - t.createdAt > 60);
            foreach (var t in S().tasks.ValuesInPlace)
            {
                if (t.status != TaskStatus.pending) continue;
                res.listOpen.Add(S().time - t.createdAt);
                if (heldSecs.TryGetValue(t.id, out var hs)) res.heldOpen.Add(hs);
                if (S().time - t.createdAt > 60)
                {
                    string c = PendingCause(S(), t, DoorLoad(S()));
                    Inc(res.unservedBy, c);
                    Inc(res.unservedType, t.type.ToString());
                }
            }
            res.starved = starvedIds.Count;
            res.hours = (minutes * 60) / 360;
            res.stalls = longest.Values.Sorted((a, b) => b.secs - a.secs);
            ForkliftSystem.trafficTraceGhost = null;
            return res;
        }

        /// <summary>Sum a record field over the seeds, largest first.</summary>
        static List<KeyValuePair<string, double>> SumBy(List<Result> all, Func<Result, Dictionary<string, double>> k)
        {
            var o = new Dictionary<string, double>();
            foreach (var r in all) foreach (var kv in k(r)) o[kv.Key] = o.Get(kv.Key) + kv.Value;
            return o.ToList().Sorted((a, b) => b.Value - a.Value);
        }

        static double Pct(List<double> xs, double q)
        {
            if (xs.Count == 0) return 0;
            var a = xs.Sorted((x, y) => x - y);
            return a[Math.Min(a.Count - 1, (int)Math.Floor(q * a.Count))];
        }

        static double Max0(IEnumerable<double> xs)
        {
            double m = 0;
            foreach (var x in xs) if (x > m || double.IsNaN(x)) m = x;
            return m;
        }

        static JObject Obj(IEnumerable<KeyValuePair<string, double>> kvs)
        {
            var o = new JObject();
            foreach (var kv in kvs) o[kv.Key] = kv.Value;
            return o;
        }

        /// <summary>The backlog numbers: game minutes (6 s each) for times, shares in %.</summary>
        static JObject BacklogSummary(List<Result> all, double minutes)
        {
            double Gm(double x) => JsMath.Round((x / 6) * 10) / 10;
            double R1(double x) => JsMath.Round(x * 10) / 10;
            var listAll = all.SelectMany(r => r.listDone.Concat(r.listOpen)).ToList();
            var heldAll = all.SelectMany(r => r.heldDone.Concat(r.heldOpen)).ToList();
            var heldOpen = all.SelectMany(r => r.heldOpen).ToList();
            var dwell = all.SelectMany(r => r.dwell).ToList();
            var pendingBy = SumBy(all, r => r.pendingBy);
            double total = 0;
            foreach (var kv in pendingBy) total += kv.Value;
            double secs = all.Count * minutes * 60;
            var fleet = SumBy(all, r => r.fleet);
            double fleetTotal = 0;
            foreach (var kv in fleet) fleetTotal += kv.Value;
            var heldLanes = SumBy(all, r => r.heldByLane);
            JObject Worst(Func<Result, Dictionary<string, double>> k)
            {
                var o = new Dictionary<string, double>();
                foreach (var r in all) foreach (var kv in k(r)) o[kv.Key] = Math.Max(o.TryGetValue(kv.Key, out var v) ? v : 0, kv.Value);
                return Obj(o.ToList().Sorted((a, b) => string.CompareOrdinal($"{a.Key},{Js.S(a.Value)}", $"{b.Key},{Js.S(b.Value)}")).Select(kv => new KeyValuePair<string, double>(kv.Key, Gm(kv.Value))));
            }
            double done = all.Sum(r => r.done);
            double heldSum = 0;
            foreach (var kv in heldLanes) heldSum += kv.Value;
            return new JObject
            {
                // average jobs in the list at a time, and the share of that by why they wait (%)
                ["listAvg"] = R1(total / secs),
                ["listShareBy"] = Obj(pendingBy.Select(kv => new KeyValuePair<string, double>(kv.Key, R1((kv.Value / Math.Max(1, total)) * 100)))),
                // average jobs held back for a lane at a time, and by lane
                ["heldAvg"] = R1(heldSum / secs),
                ["heldByLane"] = Obj(heldLanes.Take(8).Select(kv => new KeyValuePair<string, double>(kv.Key, JsMath.Round((kv.Value / secs) * 100) / 100))),
                // game minutes in the list, every job (started, or still waiting at the end: censored, counted at its age then)
                ["listP50"] = Gm(Pct(listAll, 0.5)),
                ["listP95"] = Gm(Pct(listAll, 0.95)),
                ["listP99"] = Gm(Pct(listAll, 0.99)),
                ["listMax"] = Gm(Max0(listAll)),
                // game minutes held back for a lane, jobs ever held; and those still held at the end
                ["heldJobs"] = heldAll.Count,
                ["heldP50"] = Gm(Pct(heldAll, 0.5)),
                ["heldP95"] = Gm(Pct(heldAll, 0.95)),
                ["heldP99"] = Gm(Pct(heldAll, 0.99)),
                ["heldMax"] = Gm(Max0(heldAll)),
                ["heldOpenAtEnd"] = heldOpen.Count,
                ["heldOpenMax"] = Gm(Max0(heldOpen)),
                ["unservedBy"] = Obj(SumBy(all, r => r.unservedBy)),
                ["unservedType"] = Obj(SumBy(all, r => r.unservedType)),
                ["starved"] = all.ISum(r => r.starved),
                // the oldest job seen in the list at each door (game minutes)
                ["oldestInbound"] = Worst(r => r.oldestIn),
                ["oldestOutbound"] = Worst(r => r.oldestOut),
                // game minutes a truck stood docked
                ["dwellP50"] = Gm(Pct(dwell, 0.5)),
                ["dwellP95"] = Gm(Pct(dwell, 0.95)),
                ["shipmentsDone"] = done,
                ["onTimePct"] = R1((1 - all.Sum(r => r.late) / Math.Max(1, done)) * 100),
                ["fleetPct"] = Obj(fleet.Select(kv => new KeyValuePair<string, double>(kv.Key, R1((kv.Value / Math.Max(1, fleetTotal)) * 100)))),
                ["sortOccupancyPct"] = R1((all.Sum(r => r.sortUsed) / Math.Max(1, all.Sum(r => r.sortCap))) * 100),
                ["laneClaimsFullPct"] = R1((all.Sum(r => r.claimFull) / Math.Max(1, all.Sum(r => r.claimSamples))) * 100),
            };
        }

        static string Top(JObject o, int n = 5) => string.Join(", ", o.Properties().Take(n).Select(p => $"{p.Name} {Js.S((double)p.Value)}"));

        public static int Run(Args a)
        {
            var argv = a.all;
            string Arg(int i) => i < argv.Length ? argv[i] : null;
            string which = Arg(0) ?? "all";
            int seeds = (int)Args.NumberOr(Arg(1), 6);
            double minutes = Args.NumberOr(Arg(2), 60);
            bool verbose = argv.Contains("verbose");
            // break the deep overlaps and the drive-throughs down by how they happen and where (slower)
            bool diag = argv.Contains("diag");
            string jsonOut = argv.FirstOrDefault(x => x.StartsWith("--json=", StringComparison.Ordinal))?.Substring(7);

            var list = which == "all" ? SCENARIOS.Where(x => !STAGED(x)).ToList()
                : which == "staged" ? SCENARIOS.Where(STAGED).ToList()
                : which == "everything" ? SCENARIOS
                : which.Contains(",") || which.StartsWith("=", StringComparison.Ordinal) ? SCENARIOS.Where(x => which.TrimStart('=').Split(',').Contains(x.name)).ToList()
                : SCENARIOS.Where(x => x.name == which || x.name.StartsWith(which, StringComparison.Ordinal)).ToList();
            if (list.Count == 0)
            {
                Console.Error.WriteLine($"No scenario {which}. Scenarios: {string.Join(", ", SCENARIOS.Select(x => x.name))}");
                return 1;
            }
            Console.WriteLine($"forklift traffic: {seeds} seeds × {Js.S(minutes)} sim minutes ({Js.Fixed((minutes * 60) / 360, 1)} game hours) per scenario");
            Console.WriteLine("scenario          moves/h  ghosts  why                                   stall max   wait p50/p95   overlaps  invariants  ms/tick");
            int bad = 0;
            var summary = new JObject();
            foreach (var sc in list)
            {
                var all = new List<Result>();
                for (int k = 0; k < seeds; k++) all.Add(RunOne(sc, 1000 + k * 7919, minutes, diag));
                var ghosts = all.SelectMany(r => r.ghosts).ToList();
                var whys = new Dictionary<string, double>();
                foreach (var g in ghosts) Inc(whys, g.why);
                var wheres = new Dictionary<string, double>();
                foreach (var g in ghosts) Inc(wheres, g.where);
                double moves = all.Sum(r => r.moves);
                double hours = all.Sum(r => r.hours);
                var stall = all.SelectMany(r => r.stalls).ToList().Sorted((x, y) => y.secs - x.secs).At(0);
                var waits = all.SelectMany(r => r.waits).ToList();
                int overlaps = all.ISum(r => r.overlaps);
                var violations = all.SelectMany(r => r.violations).ToList();
                double ms = all.Sum(r => r.tickMs) / all.Count;
                bad += violations.Count;
                Console.WriteLine(string.Join(" ", new[]
                {
                    sc.name.PadRight(17),
                    Js.Fixed(moves / hours, 1).PadLeft(7),
                    Js.S(ghosts.Count).PadLeft(7),
                    " " + string.Join(", ", whys.Select(kv => $"{kv.Key} {Js.S(kv.Value)}")).PadRight(37),
                    $"{Js.Fixed(stall?.secs ?? 0, 0)}s".PadLeft(9),
                    $"{Js.Fixed(Pct(waits, 0.5), 1)}/{Js.Fixed(Pct(waits, 0.95), 1)}s".PadLeft(14),
                    Js.S(overlaps).PadLeft(10),
                    Js.S(violations.Count).PadLeft(11),
                    Js.Fixed(ms, 3).PadLeft(8),
                }));
                int shipments = all.ISum(r => r.shipments);
                var jobWaits = all.SelectMany(r => r.jobWaits).ToList();
                var places = new Dictionary<string, double>();
                foreach (var r in all) foreach (var kv in r.stallPlaces) places[kv.Key] = places.Get(kv.Key) + kv.Value;
                var stallPlaces = places.ToList().Sorted((x, y) => y.Value - x.Value).Select(kv => new KeyValuePair<string, double>(kv.Key, JsMath.Round(kv.Value))).ToList();
                double ghostSecs = 0;
                foreach (var r in all) ghostSecs = ghostSecs + r.ghostSecs + r.ghostTail / 10.0;
                double overlapSecs = overlaps / 10.0;
                double overlapDeepSecs = all.ISum(r => r.overlapDeep) / 10.0;
                double overlapMax = Max0(all.Select(r => r.overlapMax));
                double waitP99 = Pct(waits, 0.99);
                double shipmentsPerHour = shipments / hours;
                double jobWaitP95 = Pct(jobWaits, 0.95);
                double jobWaitMax = Max0(jobWaits);
                int unserved = all.ISum(r => r.unserved);
                int multiBlockSecs = all.ISum(r => r.multiBlock);
                double dockWaitShare = all.Sum(r => r.dockWaitSecs) / Math.Max(1, all.Sum(r => r.dockedSecs));
                var backlog = BacklogSummary(all, minutes);
                string topPlaces = string.Join(", ", stallPlaces.Take(4).Select(kv => $"{kv.Key} {Js.S(kv.Value)}s"));
                Console.WriteLine(
                    $"{new string(' ', 18)}through others {Js.Fixed(ghostSecs, 0)}s, overlapping {Js.Fixed(overlapSecs, 0)}s ({Js.Fixed(overlapDeepSecs, 0)}s deeper than 0.3 m, deepest {Js.Fixed(overlapMax, 2)} m), wait p99 {Js.Fixed(waitP99, 1)}s, " +
                    $"{Js.Fixed(shipmentsPerHour, 2)} shipments/h, job wait p95/max {Js.Fixed(jobWaitP95, 0)}/{Js.Fixed(jobWaitMax, 0)}s, unserved {unserved}, " +
                    $"one-blocks-many {multiBlockSecs}s, docked trucks waiting {Js.Fixed(dockWaitShare * 100, 0)}%, stalls by place: {(topPlaces.Length > 0 ? topPlaces : "none")}");
                {
                    var b = backlog;
                    double D(string k) => (double)b[k];
                    Console.WriteLine(
                        $"{new string(' ', 18)}list avg {Js.S(D("listAvg"))} ({Top((JObject)b["listShareBy"])} %), in list p50/p95/p99/max {Js.S(D("listP50"))}/{Js.S(D("listP95"))}/{Js.S(D("listP99"))}/{Js.S(D("listMax"))} game min, " +
                        $"held avg {Js.S(D("heldAvg"))}, {Js.S(D("heldJobs"))} jobs held p50/p95/p99/max {Js.S(D("heldP50"))}/{Js.S(D("heldP95"))}/{Js.S(D("heldP99"))}/{Js.S(D("heldMax"))} ({Js.S(D("heldOpenAtEnd"))} still held at the end, longest {Js.S(D("heldOpenMax"))}), " +
                        $"unserved by why: {Top((JObject)b["unservedBy"])}; by type: {Top((JObject)b["unservedType"])}; starved {Js.S(D("starved"))}; dwell p50/p95 {Js.S(D("dwellP50"))}/{Js.S(D("dwellP95"))} game min; on time {Js.S(D("onTimePct"))}% of {Js.S(D("shipmentsDone"))}; " +
                        $"fleet: {Top((JObject)b["fleetPct"], 8)} %; sort lanes {Js.S(D("sortOccupancyPct"))}% full; lanes at their limit {Js.S(D("laneClaimsFullPct"))}% of claims");
                }
                var entry = new JObject
                {
                    ["movesPerHour"] = moves / hours,
                    ["ghosts"] = ghosts.Count,
                    ["whys"] = Obj(whys),
                    ["stallMax"] = stall?.secs ?? 0,
                    ["waitP50"] = Pct(waits, 0.5),
                    ["waitP95"] = Pct(waits, 0.95),
                    ["overlaps"] = overlaps,
                    ["violations"] = violations.Count,
                    ["msPerTick"] = ms,
                    ["ghostSecs"] = ghostSecs,
                    ["overlapSecs"] = overlapSecs,
                    ["overlapDeepSecs"] = overlapDeepSecs,
                    ["overlapMax"] = overlapMax,
                    ["waitP99"] = waitP99,
                    ["shipmentsPerHour"] = shipmentsPerHour,
                    ["jobWaitP95"] = jobWaitP95,
                    ["jobWaitMax"] = jobWaitMax,
                    ["unserved"] = unserved,
                    ["multiBlockSecs"] = multiBlockSecs,
                    ["dockWaitShare"] = dockWaitShare,
                    ["stallPlaces"] = Obj(stallPlaces),
                    ["backlog"] = backlog,
                };
                summary[sc.name] = entry;
                if (verbose)
                {
                    Console.WriteLine($"    ghost places: {string.Join(", ", wheres.ToList().Sorted((x, y) => y.Value - x.Value).Select(kv => $"{kv.Key} {Js.S(kv.Value)}"))}");
                    foreach (var g in ghosts.Take(8)) Console.WriteLine($"    ghost {Format.ClockString(g.t)} [{g.why}] {g.note}");
                    if (stall != null) Console.WriteLine($"    longest stall {Js.Fixed(stall.secs, 0)}s: {stall.what}");
                    var ljAt = all.Select((r, k) => (j: r.longestJob, seed: 1000 + k * 7919)).Where(x => x.j != null).ToList().Sorted((x, y) => y.j.secs - x.j.secs).FirstOrDefault();
                    var lj = ljAt.j;
                    if (lj != null) Console.WriteLine($"    longest in the list {Js.Fixed(lj.secs / 6, 0)} game min (seed {ljAt.seed}): {lj.what}; waiting for: {string.Join(", ", lj.causes.ToList().Sorted((x, y) => y.Value - x.Value).Select(kv => $"{kv.Key} {Js.S(kv.Value)}s"))}");
                    var kinds = new Dictionary<string, double>();
                    foreach (var r in all) foreach (var kv in r.overlapKinds) kinds[kv.Key] = kinds.Get(kv.Key) + kv.Value;
                    Console.WriteLine($"    overlap kinds (0.1 s samples): {string.Join(", ", kinds.ToList().Sorted((x, y) => y.Value - x.Value).Take(12).Select(kv => $"{kv.Key} {Js.S(kv.Value)}"))}");
                    foreach (var r in all) foreach (var n in r.overlapNotes.Take(2)) Console.WriteLine($"    overlap {n}");
                    var deep = new Dictionary<string, double>();
                    foreach (var r in all) foreach (var kv in r.deepKinds) deep[kv.Key] = deep.Get(kv.Key) + kv.Value;
                    Console.WriteLine($"    deep overlap kinds (0.1 s samples): {string.Join(", ", deep.ToList().Sorted((x, y) => y.Value - x.Value).Take(10).Select(kv => $"{kv.Key} {Js.S(kv.Value)}"))}");
                    foreach (var r in all) foreach (var n in r.deepNotes.Take(3)) Console.WriteLine($"    deep {n}");
                    foreach (var v in violations.Take(8)) Console.WriteLine($"    INVARIANT {v}");
                }
                if (diag)
                {
                    List<KeyValuePair<string, double>> Sum(Func<Result, Dictionary<string, double>> k) => SumBy(all, k);
                    var deepSecsBy = Sum(r => r.mech).Select(kv => new KeyValuePair<string, double>(kv.Key, kv.Value / 10)).ToList();
                    var deepEpisodesBy = Sum(r => r.onsets);
                    var ringsBy = Sum(r => r.rings);
                    var ghostsAt = Sum(r => r.ghostSpots);
                    string Show(List<KeyValuePair<string, double>> o, int n = 12) => string.Join("; ", o.Take(n).Select(kv => $"{kv.Key} {Js.S(JsMath.Round(kv.Value))}"));
                    Console.WriteLine($"    deep seconds by how: {Show(deepSecsBy)}");
                    Console.WriteLine($"    deep episodes by how they began: {Show(deepEpisodesBy)}");
                    Console.WriteLine($"    drive-throughs by the waits in the ring: {Show(ringsBy)}");
                    Console.WriteLine($"    drive-throughs by where: {Show(ghostsAt, 16)}");
                    if (verbose)
                    {
                        foreach (var m in deepSecsBy.Take(6).Select(kv => kv.Key))
                            foreach (var n in all.SelectMany(r => r.mechNotes.TryGetValue(m, out var l) ? l : new List<string>()).Take(3)) Console.WriteLine($"    deep {m}: {n}");
                        foreach (var shape in ringsBy.Take(4).Select(kv => kv.Key))
                            foreach (var n in all.SelectMany(r => r.ringNotes.TryGetValue(shape, out var l) ? l : new List<string>()).Take(4)) Console.WriteLine($"    ring {shape}: {n}");
                    }
                    entry["diag"] = new JObject { ["deepSecsBy"] = Obj(deepSecsBy), ["deepEpisodesBy"] = Obj(deepEpisodesBy), ["ringsBy"] = Obj(ringsBy), ["ghostsAt"] = Obj(ghostsAt) };
                }
            }
            if (bad != 0) Console.WriteLine($"{bad} invariant violations");
            if (jsonOut != null) File.WriteAllText(jsonOut, JsJson.Stringify(new JObject { ["seeds"] = seeds, ["minutes"] = minutes, ["scenarios"] = summary }, 2));
            return 0;
        }
    }
}
