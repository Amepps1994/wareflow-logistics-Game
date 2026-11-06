using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WareFlow.Sim.Tools
{
    public sealed class SecsN
    {
        public double secs;
        public int n;
    }

    public sealed class ZoneSecs
    {
        public string zone;
        public double secs;
    }

    public sealed class DoorHold
    {
        public string dir;
        public int pallets;
        public bool conveyor;
        public double secs;
        public double waiting;
    }

    /// <summary>One direction's door queue in a game hour (a truck waits for a door from the gate or a staging bay until it is sent to one).</summary>
    public sealed class DoorQueueHour
    {
        /// <summary>Trucks that reached the gate, in each quarter of the hour.</summary>
        public int[] arrivals = new int[4];
        /// <summary>Truck-seconds waiting for a door, and the longest queue.</summary>
        public double waitSecs;
        public int maxQueue;
        /// <summary>Truck-seconds stopped on the public road on the way to the gate.</summary>
        public double roadSecs;
        /// <summary>Doors this direction may use and that are not shut (summed per second).</summary>
        public double doorSecs;
        /// <summary>Each truck that got a door this hour: its wait from the gate (sim seconds).</summary>
        public List<double> waits = new List<double>();
    }

    public sealed class DoorQueues
    {
        public DoorQueueHour inbound = new DoorQueueHour();
        public DoorQueueHour outbound = new DoorQueueHour();

        public DoorQueueHour Of(TruckDirection d) => d == TruckDirection.inbound ? inbound : outbound;
    }

    /// <summary>One game hour at one site (the original HourRow). Times are sim seconds (a game hour is 360).</summary>
    public sealed class HourRow
    {
        public int day;
        public int hour;
        /// <summary>Booking rate this hour relative to normal hours (contracts.rateAt).</summary>
        public double rate;
        public double secs;
        public int forklifts;
        public int docks;
        public Dictionary<string, double> busy = new Dictionary<string, double>();
        public Dictionary<string, ZoneSecs> busiest = new Dictionary<string, ZoneSecs>();
        public Dictionary<string, double> lanes = new Dictionary<string, double>();
        public Dictionary<string, double> queued = new Dictionary<string, double>();
        public Dictionary<string, Dictionary<string, double>> entries = new Dictionary<string, Dictionary<string, double>>();
        public Dictionary<string, Dictionary<string, SecsN>> holds = new Dictionary<string, Dictionary<string, SecsN>>();
        public int palletsIn;
        public int palletsConveyed;
        public int palletsOut;
        public int palletsSorted;
        public Dictionary<string, double> tasksDone = new Dictionary<string, double>();
        public Dictionary<string, double> fleet = new Dictionary<string, double>();
        public double chargerBusy;
        public int chargers;
        public double chargeWait;
        public double dockBusy;
        public double doorHeld;
        public double inDoorsFull;
        public double outDoorsFull;
        public List<DoorHold> doorHolds = new List<DoorHold>();
        public double sortFull;
        public int sortSlots;
        public double sorters;
        public double unsorted;
        public Dictionary<string, double> pending = new Dictionary<string, double>();
        public Dictionary<string, double> delays = new Dictionary<string, double>();
        public double late;
        public DoorQueues doorQueue = new DoorQueues();
        /// <summary>Anything the caller wants beside it (the forecasts at the start of the hour).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public JObject extra;
    }

    /// <summary>
    /// What a site's real limits did, game hour by game hour, for the workload audit (the original
    /// scripts/lib/workloadProbe.ts): how much of each hour every one-forklift lane (the sorting area, each door's lane,
    /// each rack aisle, the cold room, the hazard cage) had a forklift in it, how many went in and how long each stayed,
    /// the pallets on and off trucks, what the fleet was doing, the chargers, the doors, the sort lanes and sorters, why
    /// waiting jobs waited, and the truck time the game itself put down to each delay cause. Read only.
    /// </summary>
    public sealed class WorkloadProbe
    {
        public static string LaneKind(string zone)
        {
            if (zone == "sort") return "sort";
            if (zone.StartsWith("dock:", StringComparison.Ordinal)) return "door";
            if (zone.StartsWith("aisle:", StringComparison.Ordinal)) return "aisle";
            if (zone == "cold") return "cold";
            if (zone == "hazard") return "hazard";
            return null;
        }

        static void Add(Dictionary<string, double> o, string k, double n = 1) => o[k] = o.Get(k) + n;

        /// <summary>Waiting for a door: checked in at the gate, or parked in a staging bay, without a free door to drive to.</summary>
        static bool WaitsForDoor(Truck t)
        {
            if (!t.spawned) return false;
            if (t.status == TruckStatus.queued) return true;
            return t.status == TruckStatus.waitingAtGate && t.checkedIn && string.IsNullOrEmpty(t.assignedDock);
        }

        static HourRow BlankRow(GameState s, double rateHour) => new HourRow
        {
            day = s.day,
            hour = (int)Math.Floor(rateHour),
            rate = Contracts.RateAt(rateHour),
            forklifts = s.forklifts.Count,
            docks = s.docks.Count,
            chargers = s.chargers.Count,
        };

        static string FleetState(GameState s, Forklift f)
        {
            if (f.brokenUntil > s.time) return "broken";
            if (f.manual) return "player";
            if (!StaffSystem.Crewed(s, f)) return "uncrewed";
            if (!string.IsNullOrEmpty(f.chargerId) || f.steps.At(f.stepIndex) is StepCharge) return "charging";
            if (!string.IsNullOrEmpty(f.taskId)) return "working";
            if (f.steps.Count > 0) return "parking";
            return "idle";
        }

        static readonly Regex SHUT = new Regex("shut", RegexOptions.CultureInvariant);
        static readonly Regex OFFLINE = new Regex("offline", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        static readonly Regex STAGING = new Regex("staging", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        static readonly Regex STORAGE = new Regex("storage", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        /// <summary>Why a job in the list has not started.</summary>
        static string PendingCause(GameState s, Task t, Dictionary<string, int> atDoor)
        {
            if (!string.IsNullOrEmpty(t.heldBy)) return SHUT.IsMatch(t.blockedReason ?? "") ? "lane shut" : t.heldBy == "sort" ? "held: sorting area" : t.heldBy.StartsWith("dock:", StringComparison.Ordinal) ? "held: door lane" : "held: aisle";
            if (!string.IsNullOrEmpty(t.blockedReason))
            {
                if (OFFLINE.IsMatch(t.blockedReason)) return "dock offline";
                if (STAGING.IsMatch(t.blockedReason)) return "staging full";
                if (STORAGE.IsMatch(t.blockedReason)) return "storage full";
                return "blocked: other";
            }
            string lane = TaskSystem.LaneOf(s, t);
            if (!string.IsNullOrEmpty(lane) && atDoor.Get(lane) >= TaskSystem.ForkliftsPerDoor(s)) return "door has its forklifts";
            if ((t.type == TaskType.load || t.type == TaskType.unload) && !(!string.IsNullOrEmpty(t.truckId) && s.trucks[t.truckId] != null && Helpers.IsDockedStatus(s.trucks[t.truckId]))) return "truck not at door";
            return "waiting for a forklift";
        }

        sealed class Holder
        {
            public string id;
            public double since;
            public string job;
        }

        sealed class DoorTruck
        {
            public string truck;
            public double since;
            public string dir;
            public int pallets;
            public bool conveyor;
            public double waiting;
        }

        public readonly List<HourRow> rows = new List<HourRow>();
        HourRow row;
        Dictionary<string, double> zoneBusy = new Dictionary<string, double>();
        /// <summary>The forklift in each lane now, when it went in and on what job (insertion-ordered, as a JavaScript Map).</summary>
        readonly OrderedMap<Holder> holders = new OrderedMap<Holder>();
        readonly Dictionary<string, string> palletLoc = new Dictionary<string, string>();
        readonly Dictionary<string, bool> palletSorted = new Dictionary<string, bool>();
        readonly OrderedMap<string> activeTasks = new OrderedMap<string>();
        Dictionary<string, double> lastDelays = new Dictionary<string, double>();
        int lastLate;
        int lastDay = -1;
        readonly Dictionary<string, DoorTruck> doorTruck = new Dictionary<string, DoorTruck>();
        /// <summary>Trucks seen at the gate, and each one's wait for a door so far (until it is sent to one).</summary>
        readonly HashSet<string> arrived = new HashSet<string>();
        readonly Dictionary<string, double> truckWait = new Dictionary<string, double>();

        public readonly Simulation sim;
        /// <summary>Called at the start of each game hour: what to keep beside the hour (the forecasts).</summary>
        public readonly Func<GameState, JObject> atHour;

        public WorkloadProbe(Simulation sim, Func<GameState, JObject> atHour = null)
        {
            this.sim = sim;
            this.atHour = atHour;
        }

        /// <summary>Call once a sim second (before or after the tick, always the same).</summary>
        public void Second()
        {
            var s = sim.state;
            var L = Site.GetLayout(s);
            double h = Format.HourOf(s.time);
            if (row == null || Math.Floor(h) != row.hour || s.day != row.day)
            {
                Close();
                row = BlankRow(s, h);
                var zones = new List<string>();
                foreach (var n in L.nodes.ValuesInPlace) if (!zones.Contains(n.zone)) zones.Add(n.zone);
                foreach (var z in zones)
                {
                    var k = LaneKind(z);
                    if (k != null) Add(row.lanes, k);
                }
                if (atHour != null) row.extra = atHour(s);
            }
            var r = row;
            r.secs++;
            // lanes
            foreach (var kv in s.locks)
            {
                var k = LaneKind(kv.Key);
                if (k == null || s.forklifts[kv.Value] == null) continue;
                Add(r.busy, k);
                zoneBusy[kv.Key] = zoneBusy.Get(kv.Key) + 1;
            }
            foreach (var kv in s.lockQueue)
            {
                var k = LaneKind(kv.Key);
                if (k != null && kv.Value.Any(id => s.forklifts[id]?.waitingFor == kv.Key)) Add(r.queued, k);
            }
            var seen = new HashSet<string>();
            foreach (var kv in s.locks)
            {
                string zone = kv.Key, id = kv.Value;
                var k = LaneKind(zone);
                if (k == null || s.forklifts[id] == null) continue;
                seen.Add(zone);
                var was = holders[zone];
                if (was != null && was.id == id) continue;
                if (was != null) EndHold(zone, was, s.time);
                var f = s.forklifts[id];
                string job = !string.IsNullOrEmpty(f.taskId) && s.tasks[f.taskId] != null ? s.tasks[f.taskId].type.ToString() : "none";
                holders[zone] = new Holder { id = id, since = s.time, job = job };
                if (!r.entries.TryGetValue(k, out var e)) r.entries[k] = e = new Dictionary<string, double>();
                Add(e, job);
            }
            foreach (var zone in holders.Keys) if (!seen.Contains(zone)) EndHold(zone, holders[zone], s.time);
            // pallets on and off trucks
            foreach (var p in s.pallets.ValuesInPlace)
            {
                string now = p.loc.kind;
                palletLoc.TryGetValue(p.id, out var before);
                if (before == "truck" && now == "forklift") r.palletsIn++;
                else if (before == "truck" && now == "conveyor") r.palletsConveyed++;
                else if (before == "forklift" && now == "truck") r.palletsOut++;
                palletLoc[p.id] = now;
                if (p.sorted == true && palletSorted.TryGetValue(p.id, out var was) && was == false) r.palletsSorted++;
                palletSorted[p.id] = p.sorted == true;
            }
            if (s.tick % 3000 == 0)
                foreach (var id in new List<string>(palletLoc.Keys))
                    if (s.pallets[id] == null)
                    {
                        palletLoc.Remove(id);
                        palletSorted.Remove(id);
                    }
            // jobs finished (gone from the list after being under way)
            foreach (var id in activeTasks.Keys)
            {
                if (s.tasks[id] == null)
                {
                    Add(r.tasksDone, activeTasks[id]);
                    activeTasks.Remove(id);
                }
            }
            foreach (var t in s.tasks.ValuesInPlace) if (t.status == TaskStatus.active) activeTasks[t.id] = t.type.ToString();
            // the fleet and the chargers
            bool freeCharger = s.chargers.Some(c => string.IsNullOrEmpty(c.forkliftId));
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                Add(r.fleet, FleetState(s, f));
                if (!freeCharger && string.IsNullOrEmpty(f.chargerId) && f.battery < s.settings.chargeThreshold && f.brokenUntil <= s.time) r.chargeWait++;
            }
            foreach (var c in s.chargers.ValuesInPlace) if (!string.IsNullOrEmpty(c.forkliftId)) r.chargerBusy++;
            // doors
            foreach (var t in s.trucks.ValuesInPlace) if (!string.IsNullOrEmpty(t.assignedDock) && Helpers.IsDockedStatus(t)) r.dockBusy++;
            bool inFree = false, outFree = false;
            foreach (var d in s.docks.ValuesInPlace)
            {
                bool free = d.status == DockStatus.available && string.IsNullOrEmpty(d.truckId) && d.queue.Count == 0 && d.conveyor != DockConveyor.fitting;
                if (free && (d.mode == DockMode.any || d.mode == DockMode.inbound)) inFree = true;
                if (free && (d.mode == DockMode.any || d.mode == DockMode.outbound)) outFree = true;
                if (!string.IsNullOrEmpty(d.truckId)) r.doorHeld++;
                if (doorTruck.TryGetValue(d.id, out var was) && was.truck != d.truckId)
                {
                    r.doorHolds.Add(new DoorHold { dir = was.dir, pallets = was.pallets, conveyor = was.conveyor, secs = s.time - was.since, waiting = was.waiting });
                    doorTruck.Remove(d.id);
                }
                if (!string.IsNullOrEmpty(d.truckId) && !doorTruck.ContainsKey(d.id))
                {
                    var tr = s.trucks[d.truckId];
                    var sh = tr != null ? s.shipments[tr.shipmentId] : null;
                    if (tr != null) doorTruck[d.id] = new DoorTruck { truck = tr.id, since = s.time, dir = tr.direction.ToString(), pallets = sh?.totalPallets ?? tr.cargo.Count, conveyor = d.conveyor == DockConveyor.fitted, waiting = 0 };
                }
                // seconds the truck stood at the door with its work held up (stock, a forklift, rack space, a full lane)
                DoorTruck held = null;
                if (!string.IsNullOrEmpty(d.truckId)) doorTruck.TryGetValue(d.id, out held);
                if (held != null && s.trucks[held.truck]?.status == TruckStatus.waiting) held.waiting++;
            }
            if (!inFree) r.inDoorsFull++;
            if (!outFree) r.outDoorsFull++;
            // the door queues: arrivals at the gate by quarter hour, trucks waiting for a door and how long each waited
            var q = r.doorQueue;
            int bin = (int)Math.Min(3, Math.Floor((h - Math.Floor(h)) * 4));
            int queuedIn = 0, queuedOut = 0;
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!t.spawned) continue;
                var dq = q.Of(t.direction);
                if (!arrived.Contains(t.id) && t.status != TruckStatus.approaching && t.status != TruckStatus.scheduled && t.status != TruckStatus.delayed)
                {
                    arrived.Add(t.id);
                    dq.arrivals[bin]++;
                    truckWait[t.id] = 0;
                }
                if (WaitsForDoor(t))
                {
                    dq.waitSecs++;
                    if (t.direction == TruckDirection.inbound) queuedIn++;
                    else queuedOut++;
                    if (truckWait.ContainsKey(t.id)) truckWait[t.id] = truckWait[t.id] + 1;
                }
                else if (truckWait.ContainsKey(t.id) && (t.status == TruckStatus.movingToDock || t.status == TruckStatus.docking || Helpers.IsDockedStatus(t)))
                {
                    dq.waits.Add(truckWait[t.id]);
                    truckWait.Remove(t.id);
                }
                if (t.status == TruckStatus.approaching && t.speed <= 0.3 && t.blockedFor >= 0.5) dq.roadSecs++;
            }
            q.inbound.maxQueue = Math.Max(q.inbound.maxQueue, queuedIn);
            q.outbound.maxQueue = Math.Max(q.outbound.maxQueue, queuedOut);
            foreach (var d in s.docks.ValuesInPlace)
            {
                if (d.status == DockStatus.offline || d.conveyor == DockConveyor.fitting) continue;
                if (d.mode == DockMode.any || d.mode == DockMode.inbound) q.inbound.doorSecs++;
                if (d.mode == DockMode.any || d.mode == DockMode.outbound) q.outbound.doorSecs++;
            }
            if (s.tick % 3000 == 0)
                foreach (var id in new List<string>(arrived))
                    if (s.trucks[id] == null)
                    {
                        arrived.Remove(id);
                        truckWait.Remove(id);
                    }
            // the sorting area
            if (L.sortSlotIds.Count > 0)
            {
                r.sortSlots = L.sortSlotIds.Count;
                int taken = 0;
                foreach (var sid in L.sortSlotIds)
                {
                    var sl = s.slots[sid];
                    if (sl == null) continue;
                    if (!string.IsNullOrEmpty(sl.palletId) || !string.IsNullOrEmpty(sl.reservedBy)) taken++;
                    var p = !string.IsNullOrEmpty(sl.palletId) ? s.pallets[sl.palletId] : null;
                    if (p != null && p.sorted != true) r.unsorted++;
                }
                if (taken >= L.sortSlotIds.Count) r.sortFull++;
                r.sorters += StaffSystem.SortersOnDuty(s);
            }
            // the job list
            var atDoor = new Dictionary<string, int>();
            foreach (var t in s.tasks.ValuesInPlace)
            {
                if (t.status != TaskStatus.active) continue;
                var d = TaskSystem.LaneOf(s, t);
                if (!string.IsNullOrEmpty(d)) atDoor[d] = atDoor.Get(d) + 1;
            }
            foreach (var t in s.tasks.ValuesInPlace) if (t.status == TaskStatus.pending) Add(r.pending, PendingCause(s, t, atDoor));
            // the game's own delay record (it resets at midnight)
            if (s.day != lastDay)
            {
                lastDelays = new Dictionary<string, double>();
                lastLate = 0;
                lastDay = s.day;
            }
            var today = new Dictionary<string, double>();
            if (s.metrics.delayToday != null) foreach (var kv in s.metrics.delayToday) today[kv.Key.ToString()] = kv.Value;
            foreach (var kv in today)
            {
                double dd = kv.Value - lastDelays.Get(kv.Key);
                if (dd > 0) Add(r.delays, kv.Key, dd);
            }
            lastDelays = today;
            if (s.metrics.lateToday > lastLate) r.late += s.metrics.lateToday - lastLate;
            lastLate = s.metrics.lateToday;
        }

        void EndHold(string zone, Holder was, double now)
        {
            holders.Remove(zone);
            var k = LaneKind(zone);
            if (k == null || row == null) return;
            if (!row.holds.TryGetValue(k, out var byJob)) row.holds[k] = byJob = new Dictionary<string, SecsN>();
            if (!byJob.TryGetValue(was.job, out var h)) byJob[was.job] = h = new SecsN();
            h.secs += now - was.since;
            h.n++;
        }

        /// <summary>Close the hour in hand (call once more at the end of the run).</summary>
        public void Close()
        {
            var r = row;
            if (r == null) return;
            foreach (var kv in zoneBusy)
            {
                var k = LaneKind(kv.Key);
                if (!r.busiest.TryGetValue(k, out var b) || kv.Value > b.secs) r.busiest[k] = new ZoneSecs { zone = kv.Key, secs = kv.Value };
            }
            zoneBusy = new Dictionary<string, double>();
            if (r.secs > 0) rows.Add(r);
            row = null;
        }
    }
}
