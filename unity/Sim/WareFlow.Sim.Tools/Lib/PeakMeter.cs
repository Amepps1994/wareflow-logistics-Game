using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;

namespace WareFlow.Sim.Tools
{
    /// <summary>The figures of one run's docks, as the suite reports them.</summary>
    public sealed class DockFigures
    {
        public double occupiedPct, dwellP50, dwellP95, dwellMax;
        public int over3h, gateQueueMax;
        public double yardInP50, yardInP95, yardOutP50, yardOutP95, yardMean;
    }

    /// <summary>
    /// What the multi-day suite measures in a run (the original scripts/lib/peakMeter.ts): reputation by the day and by
    /// cause, late shipments by cause, dock occupancy and dwell, the gate queue, how long waiting jobs and a docked
    /// truck's own work wait, jobs that could start yet wait 30+ game minutes, and the safety nets (invariants, orphaned
    /// jobs, economy figures). Also how two runs are compared after a save and load.
    /// </summary>
    public sealed class Meter
    {
        const double MIN = Balance.SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MIN;

        public struct RepSample
        {
            public double t, v;
        }

        public readonly List<RepSample> rep = new List<RepSample>();
        public readonly Dictionary<string, Dictionary<DelayCause, int>> lateByDay = new Dictionary<string, Dictionary<DelayCause, int>>();
        /// <summary>Reputation moved per day by cause (the game's repToday, as it stood before it reset at midnight).</summary>
        public readonly Dictionary<string, Dictionary<ReputationCause, double>> repByDay = new Dictionary<string, Dictionary<ReputationCause, double>>();
        public readonly Dictionary<string, double> dayMins = new Dictionary<string, double>();
        int docked;
        int doorSamples;
        public readonly List<double> dwell = new List<double>();
        readonly Dictionary<string, double> dockedAt = new Dictionary<string, double>();
        public int over3h;
        public int gateQueueMax;
        public readonly List<double> yardIn = new List<double>();
        public readonly List<double> yardOut = new List<double>();
        readonly HashSet<string> yardSeen = new HashSet<string>();
        public readonly List<double> waiting = new List<double>();
        public readonly List<double> heldToStart = new List<double>();
        public readonly List<double> ownDoorWait = new List<double>();
        readonly Dictionary<string, double> firstHeld = new Dictionary<string, double>();
        readonly Dictionary<string, double> ownSince = new Dictionary<string, double>();
        readonly Dictionary<string, double> feasible = new Dictionary<string, double>();
        readonly HashSet<string> starvedIds = new HashSet<string>();
        public int starved30;
        public int ownDoorStarved30;
        public readonly List<string> starvedExamples = new List<string>();
        public readonly List<string> invariants = new List<string>();
        public int invariantCount;
        public readonly List<string> orphanExamples = new List<string>();
        public int orphanCount;
        readonly Dictionary<string, int> orphanSeen = new Dictionary<string, int>();
        public readonly List<string> economyExamples = new List<string>();
        public int economyCount;
        readonly Dictionary<string, (double rev, double cost, double pen)> lastTotals = new Dictionary<string, (double, double, double)>();
        public double minCash = double.PositiveInfinity;
        /// <summary>The company's cash and each site's books when last seen, for the cash-conservation check.</summary>
        double? lastCash;
        readonly Dictionary<string, (double rev, double cost, double pen, LedgerEntry entry)> books = new Dictionary<string, (double, double, double, LedgerEntry)>();
        /// <summary>Cash that moved with nothing in the books to say why (the largest such move, and how many).</summary>
        public double unbooked;
        public int unbookedCount;


        public static double Pct(List<double> xs, double p)
        {
            if (xs.Count == 0) return 0;
            var a = new List<double>(xs);
            a.StableSort((x, y) => x - y);
            return a[Math.Min(a.Count - 1, (int)Math.Floor((p / 100) * a.Count))];
        }

        public static double R1(double x) => JsMath.Round(x * 10) / 10;

        public static double Gm(double simSeconds) => simSeconds / MIN;

        static string Clock(double t) => Format.ClockString(t);

        /// <summary>The truck standing at its door that a job serves (its load or unload, or a pick going onto it).</summary>
        public static Truck OwnTruck(GameState s, Task t)
        {
            var sh = !string.IsNullOrEmpty(t.shipmentId) ? s.shipments[t.shipmentId] : null;
            string id = t.truckId ?? (t.type == TaskType.pick ? sh?.truckId : null);
            var tr = !string.IsNullOrEmpty(id) ? s.trucks[id] : null;
            return tr != null && Helpers.IsDockedStatus(tr) && !string.IsNullOrEmpty(tr.assignedDock) ? tr : null;
        }

        /// <summary>Once a sim second, with the site whose clock and company figures count (the first) and every open site.</summary>
        public void Second(Simulation homeSim, List<Simulation> sims)
        {
            var home = homeSim.state;
            foreach (var sim in sims) Site(sim);
            Conservation(home.economy.cash, sims);
            // per day: late shipments by cause (the day's record, before it resets at midnight), lowest reputation
            string day = $"d{home.day}";
            var late = new Dictionary<DelayCause, int>();
            foreach (var sim in sims)
                if (sim.state.metrics.lateByCause != null)
                    foreach (var kv in sim.state.metrics.lateByCause) late[kv.Key] = late.Get(kv.Key) + kv.Value;
            lateByDay[day] = late;
            repByDay[day] = home.metrics.repToday != null ? new Dictionary<ReputationCause, double>(home.metrics.repToday) : new Dictionary<ReputationCause, double>();
            dayMins[day] = Math.Min(dayMins.TryGetValue(day, out var dm) ? dm : double.PositiveInfinity, home.reputation);
            if (home.time > HOUR) minCash = Math.Min(minCash, home.economy.cash);
            if (JsMath.Round(home.time) % 60 == 0) rep.Add(new RepSample { t = home.time, v = home.reputation });
            // every ten game minutes: invariants, orphans and the economy
            if (JsMath.Round(home.time) % 60 == 0) foreach (var sim in sims) Checks(sim.state);
        }

        void Site(Simulation sim)
        {
            var s = sim.state;
            double now = s.time;
            // docks
            foreach (var d in s.docks.ValuesInPlace)
            {
                if (d.status == DockStatus.offline) continue;
                doorSamples++;
                bool any = false;
                foreach (var t in s.trucks.ValuesInPlace)
                    if (t.assignedDock == d.id && Helpers.IsDockedStatus(t))
                    {
                        any = true;
                        break;
                    }
                if (any) docked++;
            }
            foreach (var t in s.trucks.ValuesInPlace)
            {
                string key = $"{s.siteId}:{t.id}";
                if (Helpers.IsDockedStatus(t))
                {
                    if (!dockedAt.ContainsKey(key)) dockedAt[key] = t.dockedAt > 0 ? t.dockedAt : now;
                    if (!yardSeen.Contains(key) && t.gateInAt > -1e8)
                    {
                        yardSeen.Add(key);
                        (t.direction == TruckDirection.inbound ? yardIn : yardOut).Add(Gm(Math.Max(0, (t.dockedAt > 0 ? t.dockedAt : now) - t.gateInAt)));
                    }
                }
                else if (dockedAt.TryGetValue(key, out var at))
                {
                    double dw = Gm(now - at);
                    dwell.Add(dw);
                    if (dw > 180) over3h++;
                    dockedAt.Remove(key);
                }
            }
            // a truck that went from its door straight off the books
            string prefix = s.siteId + ":";
            foreach (var key in new List<string>(dockedAt.Keys))
            {
                if (!key.StartsWith(prefix, StringComparison.Ordinal) || s.trucks[key.Substring(prefix.Length)] != null) continue;
                dwell.Add(Gm(now - dockedAt[key]));
                dockedAt.Remove(key);
            }
            int queued = s.trucks.CountWhere(t => t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued);
            gateQueueMax = Math.Max(gateQueueMax, queued);
            // jobs
            var ctx = SimContext.Make(s, new List<SimEffect>(), Balance.TICK);
            var claims = TaskSystem.LaneClaims(s);
            bool free = s.forklifts.Some(f => TaskSystem.ForkliftAvailable(s, f));
            var atDock = new Dictionary<string, int>();
            foreach (var t in s.tasks.ValuesInPlace)
            {
                if (t.status != TaskStatus.active) continue;
                var d = TaskSystem.LaneOf(s, t);
                if (!string.IsNullOrEmpty(d)) atDock[d] = atDock.Get(d) + 1;
            }
            foreach (var t in s.tasks.Values)
            {
                string key = $"{s.siteId}:{t.id}";
                if (t.status == TaskStatus.pending)
                {
                    if (JsMath.Round(now) % 60 == 0) waiting.Add(Gm(now - t.createdAt));
                    if (!string.IsNullOrEmpty(t.heldBy) && !firstHeld.ContainsKey(key)) firstHeld[key] = now;
                    var own = OwnTruck(s, t);
                    if (own != null && !ownSince.ContainsKey(key)) ownSince[key] = now;
                    // could it start now? no lane holds it, nothing blocks it, a forklift is free and its door has room
                    string lane = TaskSystem.LaneOf(s, t);
                    bool ok = !t.manual && free && string.IsNullOrEmpty(t.blockedReason) && TaskSystem.LaneHold(ctx, claims, t) == null && !(!string.IsNullOrEmpty(lane) && atDock.Get(lane) >= TaskSystem.ForkliftsPerDoor(s));
                    if (ok)
                    {
                        double since = feasible.TryGetValue(key, out var fs) ? fs : now;
                        feasible[key] = since;
                        if (now - since >= 30 * MIN && !starvedIds.Contains(key))
                        {
                            starvedIds.Add(key);
                            starved30++;
                            if (own != null) ownDoorStarved30++;
                            if (starvedExamples.Count < 6) starvedExamples.Add($"d{s.day} {Clock(now)} {s.siteId} {t.type} {t.id}{(own != null ? $" for {own.id} at {own.assignedDock}" : "")} startable for 30 game min");
                        }
                    }
                    else feasible.Remove(key);
                }
                else if (t.status == TaskStatus.active)
                {
                    if (firstHeld.TryGetValue(key, out var held)) heldToStart.Add(Gm(t.startedAt - held));
                    if (ownSince.TryGetValue(key, out var ow)) ownDoorWait.Add(Gm(t.startedAt - ow));
                    firstHeld.Remove(key);
                    ownSince.Remove(key);
                    feasible.Remove(key);
                }
            }
            foreach (var m in new[] { firstHeld, ownSince, feasible })
                foreach (var key in new List<string>(m.Keys))
                    if (key.StartsWith(prefix, StringComparison.Ordinal) && s.tasks[key.Substring(prefix.Length)] == null) m.Remove(key);
        }

        /// <summary>
        /// Every dollar the company's cash moves is in some site's books: revenue, running costs, fees and wages, penalties,
        /// or (only in the ledger) a purchase or a forklift sold back, a reward paid straight into the cash (a goal, a
        /// milestone, a day target, the yearly peak's bonus: FinanceViews.IsReward, the HUD's own test) or the rescue loan
        /// paid in or repaid. A move with no entry for it is an economy fault.
        /// </summary>
        void Conservation(double cash, List<Simulation> sims)
        {
            double booked = 0;
            bool checkable = true;
            foreach (var sim in sims)
            {
                var e = sim.state.economy;
                bool has = books.TryGetValue(sim.state.siteId, out var last);
                booked += e.revenueTotal - (has ? last.rev : 0) - (e.costsTotal - (has ? last.cost : 0)) - (e.penaltiesTotal - (has ? last.pen : 0));
                int from = has && last.entry != null ? e.ledger.IndexOf(last.entry) + 1 : 0;
                if (has && last.entry != null && from == 0) checkable = false;
                for (int i = from; i < e.ledger.Count; i++)
                {
                    var l = e.ledger[i];
                    if (l.kind == LedgerKind.purchase || l.kind == LedgerKind.loan || FinanceViews.IsReward(l)) booked += l.amount;
                }
                books[sim.state.siteId] = (e.revenueTotal, e.costsTotal, e.penaltiesTotal, e.ledger.Count > 0 ? e.ledger[e.ledger.Count - 1] : null);
            }
            if (lastCash != null && checkable)
            {
                double gap = Math.Abs(cash - lastCash.Value - booked);
                if (gap > 0.5)
                {
                    unbookedCount++;
                    unbooked = Math.Max(unbooked, gap);
                    economyCount++;
                    if (economyExamples.Count < 6) economyExamples.Add($"cash moved {Js.Fixed(cash - lastCash.Value, 0)}, the books {Js.Fixed(booked, 0)}");
                }
            }
            lastCash = cash;
        }

        static readonly HashSet<TruckStatus> GONE = new HashSet<TruckStatus> { TruckStatus.leaving, TruckStatus.inTransit, TruckStatus.completed };

        void Checks(GameState s)
        {
            var bad = Invariants.CheckInvariants(s);
            invariantCount += bad.Count;
            foreach (var b in bad) if (invariants.Count < 6) invariants.Add($"d{s.day} {Clock(s.time)} {s.siteId}: {b}");
            // a job for a pallet, truck or order that has gone, still there ten game minutes later
            var nowSet = new HashSet<string>();
            foreach (var t in s.tasks.ValuesInPlace)
            {
                if (t.status != TaskStatus.pending && t.status != TaskStatus.active) continue;
                var tr = !string.IsNullOrEmpty(t.truckId) ? s.trucks[t.truckId] : null;
                var sh = !string.IsNullOrEmpty(t.shipmentId) ? s.shipments[t.shipmentId] : null;
                // (an unload under way may outlive its truck: the last pallet is aboard on its way in when the truck leaves)
                string why = !string.IsNullOrEmpty(t.palletId) && s.pallets[t.palletId] == null
                    ? "its pallet has gone"
                    : t.status == TaskStatus.pending && !string.IsNullOrEmpty(t.truckId) && (tr == null || GONE.Contains(tr.status)) && (t.type == TaskType.unload || t.type == TaskType.load)
                        ? $"its truck {t.truckId} is {(tr != null ? tr.status.ToString() : "gone")}"
                        : !string.IsNullOrEmpty(t.shipmentId) && (sh == null || sh.status == ShipmentStatus.cancelled)
                            ? $"its order {t.shipmentId} is {(sh != null ? sh.status.ToString() : "gone")}"
                            : null;
                if (why == null) continue;
                string key = $"{s.siteId}:{t.id}";
                nowSet.Add(key);
                int n = orphanSeen.Get(key) + 1;
                orphanSeen[key] = n;
                if (n == 2)
                {
                    orphanCount++;
                    if (orphanExamples.Count < 6) orphanExamples.Add($"d{s.day} {Clock(s.time)} {s.siteId} {t.status} {t.type} {t.id}: {why}");
                }
            }
            string prefix = s.siteId + ":";
            foreach (var key in new List<string>(orphanSeen.Keys)) if (key.StartsWith(prefix, StringComparison.Ordinal) && !nowSet.Contains(key)) orphanSeen.Remove(key);
            // the economy: finite, and its running totals never fall
            var e = s.economy;
            var faults = new List<string>();
            foreach (var (k, v) in new[] { ("cash", e.cash), ("revenueTotal", e.revenueTotal), ("costsTotal", e.costsTotal), ("penaltiesTotal", e.penaltiesTotal), ("reputation", s.reputation) })
                if (!Js.Finite(v)) faults.Add($"{k} is {Js.S(v)}");
            foreach (var l in e.ledger) if (!Js.Finite(l.amount)) faults.Add($"ledger {l.label} {Js.S(l.amount)}");
            if (lastTotals.TryGetValue(s.siteId, out var last))
            {
                if (e.revenueTotal < last.rev - 0.01) faults.Add($"revenue total fell {Js.S(last.rev)} → {Js.S(e.revenueTotal)}");
                if (e.costsTotal < last.cost - 0.01) faults.Add($"costs total fell {Js.S(last.cost)} → {Js.S(e.costsTotal)}");
                if (e.penaltiesTotal < last.pen - 0.01) faults.Add($"penalties total fell {Js.S(last.pen)} → {Js.S(e.penaltiesTotal)}");
            }
            if (s.reputation < 0 || s.reputation > 100) faults.Add($"reputation {Js.S(s.reputation)}");
            lastTotals[s.siteId] = (e.revenueTotal, e.costsTotal, e.penaltiesTotal);
            economyCount += faults.Count;
            foreach (var f in faults) if (economyExamples.Count < 6) economyExamples.Add($"d{s.day} {Clock(s.time)} {s.siteId}: {f}");
        }

        static double MaxOr0(List<double> xs)
        {
            double m = 0;
            foreach (var x in xs) if (x > m || double.IsNaN(x)) m = x;
            return m;
        }

        public DockFigures Docks()
        {
            double sum = 0;
            foreach (var x in yardIn) sum += x;
            foreach (var x in yardOut) sum += x;
            return new DockFigures
            {
                occupiedPct = doorSamples != 0 ? R1(((double)docked / doorSamples) * 100) : 0,
                dwellP50 = R1(Pct(dwell, 50)),
                dwellP95 = R1(Pct(dwell, 95)),
                dwellMax = R1(MaxOr0(dwell)),
                over3h = over3h,
                gateQueueMax = gateQueueMax,
                yardInP50 = R1(Pct(yardIn, 50)),
                yardInP95 = R1(Pct(yardIn, 95)),
                yardOutP50 = R1(Pct(yardOut, 50)),
                yardOutP95 = R1(Pct(yardOut, 95)),
                yardMean = R1(sum / Math.Max(1, yardIn.Count + yardOut.Count)),
            };
        }

        public static double Max0(List<double> xs) => MaxOr0(xs);

        /// <summary>The largest fall of reputation within `window` sim seconds, and when it ended.</summary>
        public static (double drop, string at, double from) WorstDrop(List<RepSample> rep, double window)
        {
            (double drop, string at, double from) best = (0, "-", 0);
            for (int i = 0; i < rep.Count; i++)
            {
                for (int j = i + 1; j < rep.Count && rep[j].t - rep[i].t <= window; j++)
                {
                    double d = rep[i].v - rep[j].v;
                    if (d > best.drop) best = (R1(d), $"d{DayAt(rep[j].t)} {Clock(rep[j].t)}", rep[i].t);
                }
            }
            return best;
        }

        public static int DayAt(double t) => (int)Math.Floor((8 * 3600 + t * 10) / 86400) + 1;

        /// <summary>The game's default settings, as a save written by the scripts carries them (the desktop's pause-in-background off, as under Node).</summary>
        public static JObject DefaultSettings() => new JObject
        {
            ["labels"] = "smart",
            ["cutaway"] = "auto",
            ["sound"] = true,
            ["volume"] = 0.5,
            ["devTools"] = false,
            ["reducedMotion"] = false,
            ["edgePan"] = false,
            ["ambience"] = true,
            ["dayReport"] = true,
            ["goalsCollapsed"] = false,
            ["pauseForDecisions"] = false,
            ["graphics"] = "high",
            ["upscaler"] = "auto",
            ["renderScale"] = 100,
            ["sharpness"] = 0.5,
            ["lowLatency"] = "auto",
            ["dayNight"] = true,
            ["weather"] = true,
            ["frameCap"] = 0,
            ["showFps"] = false,
            ["pauseInBackground"] = false,
            ["updateCheck"] = true,
            ["autoUpdate"] = true,
            ["uiScale"] = "standard",
            ["vestPalette"] = "standard",
            ["keybinds"] = new JObject(),
        };

        /// <summary>A network's sites as a save holds them (the site on screen and the others), as JSON.</summary>
        public static JToken SaveJson(Network net)
        {
            var home = net.Active.state;
            var others = net.States.Filter(x => x != home);
            return JsJson.From(SaveSystem.MakeSaveFile(home, DefaultSettings(), others));
        }

        /// <summary>
        /// A digest of a network's sites for comparing two runs: everything a save keeps, as loading it reads it back (a load
        /// drops references a running game keeps but never uses again, so the unbroken run is read through the same
        /// normalisation before the two are compared), with every object's keys in order.
        /// </summary>
        public static string Digest(Network net)
        {
            var loaded = SaveSystem.RestoreSave(SaveJson(net));
            if (loaded == null) throw new InvalidOperationException("the save did not load");
            var arr = new JArray { JsJson.From(loaded.state) };
            foreach (var o in loaded.others) arr.Add(JsJson.From(o));
            return JsJson.Sorted(arr);
        }

        /// <summary>The first difference between two serialised states, as a path and the two values.</summary>
        public static string FirstDiff(JToken a, JToken b, string path = "")
        {
            if (Same(a, b)) return null;
            bool ao = a is JObject || a is JArray;
            bool bo = b is JObject || b is JArray;
            if (!ao || !bo || TypeOf(a) != TypeOf(b)) return $"{(path.Length > 0 ? path : "(root)")}: {Cut(a)} vs {Cut(b)}";
            var keys = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var k in Keys(a)) keys.Add(k);
            foreach (var k in Keys(b)) keys.Add(k);
            foreach (var k in keys)
            {
                var d = FirstDiff(Member(a, k), Member(b, k), $"{path}.{k}");
                if (d != null) return d;
            }
            return null;
        }

        static string TypeOf(JToken t) => t == null ? "undefined" : t.Type == JTokenType.Null ? "object" : t is JObject || t is JArray ? "object" : t.Type == JTokenType.String ? "string" : t.Type == JTokenType.Boolean ? "boolean" : "number";

        static bool Same(JToken a, JToken b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (a is JObject || a is JArray || b is JObject || b is JArray) return false;
            return JToken.DeepEquals(a, b) || ((a.Type == JTokenType.Integer || a.Type == JTokenType.Float) && (b.Type == JTokenType.Integer || b.Type == JTokenType.Float) && (double)a == (double)b);
        }

        static IEnumerable<string> Keys(JToken t)
        {
            if (t is JObject o) foreach (var p in o.Properties()) yield return p.Name;
            else if (t is JArray a) for (int i = 0; i < a.Count; i++) yield return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        static JToken Member(JToken t, string k)
        {
            if (t is JObject o) return o[k];
            if (t is JArray a && int.TryParse(k, out int i) && i < a.Count) return a[i];
            return null;
        }

        static string Cut(JToken t)
        {
            if (t == null) return "undefined";
            var s = JsJson.Stringify(t);
            return s.Length > 80 ? s.Substring(0, 80) : s;
        }
    }
}
