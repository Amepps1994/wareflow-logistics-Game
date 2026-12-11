using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Save
{
    /// <summary>What a save holds: the site on screen, every other open site, the player's settings.</summary>
    public sealed class SaveFile
    {
        public int version;
        public string savedAt;
        /// <summary>The site on screen.</summary>
        public GameState state;
        /// <summary>Every other open site.</summary>
        public List<GameState> others = new List<GameState>();
        /// <summary>The player's settings (the game's own record; the simulation passes it through).</summary>
        public JToken settings;
        public string selectedSite;
    }

    public sealed class LoadResult
    {
        /// <summary>The site that was on screen.</summary>
        public GameState state;
        /// <summary>The other open sites.</summary>
        public List<GameState> others = new List<GameState>();
        public JToken settings;
        public string selectedSite;
    }

    /// <summary>
    /// The save format (the original `save/saveSystem.ts`, its storage-free part): `{ version, savedAt, state, others,
    /// settings, selectedSite }`, `state` the site on screen and `others` every other open site, field for field as the
    /// TypeScript game writes it, so a career carries over. Loading migrates older versions forward, fills any missing
    /// fields from a fresh state (every field the fresh state has keeps its kind), and drops references to entities an
    /// edited file left out. Where saves are kept (files, Steam Cloud) is the game's business.
    /// </summary>
    public static class SaveSystem
    {
        static readonly JsonSerializer serializer = JsonSerializer.Create(Json.Settings);

        static JObject ToJ(object o) => JObject.FromObject(o, serializer);

        /// <summary>Build a save file object without writing it anywhere.</summary>
        public static SaveFile MakeSaveFile(GameState state, JToken settings, IEnumerable<GameState> others = null) => new SaveFile
        {
            version = SAVE.version,
            savedAt = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture),
            state = state,
            others = others != null ? new List<GameState>(others) : new List<GameState>(),
            settings = settings,
            selectedSite = state.siteId,
        };

        public static string Serialize(SaveFile file) => Json.Stringify(file);

        // -------------------------------------------------------------------------------------------------------------
        // Migrations from older save versions. Each step upgrades one version.
        // -------------------------------------------------------------------------------------------------------------

        static IEnumerable<JObject> Records(JToken map)
        {
            if (!(map is JObject o)) yield break;
            foreach (var p in o.Properties()) if (p.Value is JObject v) yield return v;
        }

        static void Default(JObject o, string key, JToken value)
        {
            var v = o[key];
            if (v == null || v.Type == JTokenType.Null) o[key] = value;
        }

        static readonly Dictionary<int, Func<JObject, JObject>> MIGRATIONS = new Dictionary<int, Func<JObject, JObject>>
        {
            // v1 → v2: forklifts gained parking fields; trucks gained timers.
            [1] = raw =>
            {
                if (raw["state"] is JObject st)
                {
                    foreach (var f in Records(st["forklifts"]))
                    {
                        Default(f, "parkedAt", JValue.CreateNull());
                        Default(f, "parked", 0);
                        Default(f, "idleSince", 0);
                    }
                    foreach (var t in Records(st["trucks"]))
                    {
                        Default(t, "ghostUntil", 0);
                        Default(t, "timer", 0);
                    }
                }
                raw["version"] = 2;
                return raw;
            },
            // v2 → v3: shipments track damaged pallets shipped; alert bookkeeping.
            [2] = raw =>
            {
                if (raw["state"] is JObject st)
                {
                    foreach (var sh in Records(st["shipments"])) Default(sh, "damagedShipped", 0);
                    Default(st, "lowStockAlerted", new JArray());
                    Default(st, "lastQueueAlert", -1000);
                }
                raw["version"] = 3;
                return raw;
            },
            // v3 → v4: several sites per save (`others`); "not yet" timestamps use NOT_SET instead of -1.
            [3] = raw =>
            {
                if (raw["state"] is JObject st)
                {
                    Default(st, "siteId", "southfield");
                    foreach (var t in Records(st["trucks"]))
                        foreach (var k in new[] { "gateInAt", "dockedAt", "waitStartAt" })
                            if (t[k] != null && (t[k].Type == JTokenType.Integer || t[k].Type == JTokenType.Float) && (double)t[k] == -1) t[k] = Format.NOT_SET;
                }
                raw["others"] = new JArray();
                raw["version"] = 4;
                return raw;
            },
            // v4 → v5: staff and shifts, the yard tractor and storage strategies: normalise fills them in.
            [4] = raw => Bump(raw, 5),
            // v5 → v6: client contracts replace the level-driven booking timers; shipments record their contract and the
            // time they lost by cause, trucks why they wait at the door.
            [5] = raw =>
            {
                var states = new List<JToken> { raw["state"] };
                if (raw["others"] is JArray others) states.AddRange(others);
                foreach (var st in states)
                {
                    if (!(st is JObject s)) continue;
                    if (s["scheduler"] is JObject sch)
                    {
                        sch.Remove("nextInboundAt");
                        sch.Remove("nextOutboundAt");
                    }
                    foreach (var sh in Records(s["shipments"]))
                    {
                        Default(sh, "contractId", JValue.CreateNull());
                        Default(sh, "delays", new JObject());
                    }
                    foreach (var t in Records(s["trucks"]))
                    {
                        Default(t, "waitCause", JValue.CreateNull());
                        Default(t, "clearingDock", JValue.CreateNull());
                    }
                }
                raw["version"] = 6;
                return raw;
            },
            // v6 → v7: staff traits and experience: normalise gives everyone the trait their staff number brings.
            [6] = raw => Bump(raw, 7),
            // v7 → v8: the site office: normalise fills it in, with nobody in the office until it is rented.
            [7] = raw => Bump(raw, 8),
            // v8 → v9: inbound conveyors, the office's logistics coordinators and the shipments' logistics steps.
            [8] = raw => Bump(raw, 9),
            // v9 → v10: the weather: normalise gives a save from before an empty plan.
            [9] = raw => Bump(raw, 10),
            // v10 → v11: the parcel hub: a save from before keeps its classic building, and normalise fills in the rest.
            [10] = raw => Bump(raw, 11),
        };

        static JObject Bump(JObject raw, int version)
        {
            raw["version"] = version;
            return raw;
        }

        static JObject Migrate(JObject raw)
        {
            var cur = raw;
            var vt = cur["version"];
            int v = vt != null && (vt.Type == JTokenType.Integer || vt.Type == JTokenType.Float) ? (int)(double)vt : 0;
            if (v > SAVE.version || v < 1) return null;
            while (v < SAVE.version)
            {
                if (!MIGRATIONS.TryGetValue(v, out var step)) return null;
                cur = step(cur);
                v = (int)cur["version"];
            }
            return cur;
        }

        static bool IsNumber(JToken t) => t != null && (t.Type == JTokenType.Integer || t.Type == JTokenType.Float);

        static bool IsFinite(JToken t) => IsNumber(t) && Js.Finite((double)t);

        /// <summary>
        /// A saved object over a fresh one: every field the fresh one has keeps its kind (a number stays a finite number, a
        /// list an array, a record an object, a flag a boolean), so a hand-edited or damaged file cannot leave the game with
        /// a cash figure of "40000" or a null event list. Fields the fresh object lacks pass through.
        /// </summary>
        static JObject Over(JObject fresh, JToken saved)
        {
            var o = (JObject)fresh.DeepClone();
            if (!(saved is JObject so)) return o;
            foreach (var p in so.Properties())
            {
                var d = o[p.Name];
                var v = p.Value;
                if (IsNumber(d))
                {
                    if (IsFinite(v)) o[p.Name] = v.DeepClone();
                }
                else if (d != null && (d.Type == JTokenType.Boolean || d.Type == JTokenType.String))
                {
                    if (v.Type == d.Type) o[p.Name] = v.DeepClone();
                }
                else if (d is JArray)
                {
                    if (v is JArray) o[p.Name] = v.DeepClone();
                }
                else if (d is JObject)
                {
                    if (v is JObject) o[p.Name] = v.DeepClone();
                }
                else o[p.Name] = v.DeepClone();
            }
            return o;
        }

        /// <summary>A record of entities (trucks, pallets, …) without the entries an edited file may have nulled.</summary>
        static JObject Entities(JToken saved)
        {
            var o = new JObject();
            if (saved is JObject so) foreach (var p in so.Properties()) if (p.Value is JObject) o[p.Name] = p.Value.DeepClone();
            return o;
        }

        static readonly HashSet<string> WEATHER = new HashSet<string> { "clear", "overcast", "rain", "fog", "snow", "heat" };

        static bool IsWeatherKind(JToken v) => v != null && v.Type == JTokenType.String && WEATHER.Contains((string)v);

        /// <summary>A trait the game knows by its id (the original's `TRAIT_BY_ID[m.trait]`).</summary>
        static bool IsTraitId(JToken v)
        {
            if (v == null || v.Type != JTokenType.String) return false;
            foreach (var t in Staff.TRAITS) if (t.id.ToString() == (string)v) return true;
            return false;
        }

        /// <summary>A traffic record read back from a save: well-formed buckets only, no more than TrafficMeter.keep.</summary>
        static TrafficRecord ReadTraffic(JToken raw)
        {
            var o = TrafficMeter.EmptyTraffic();
            if (!(raw is JObject r)) return o;
            if (r["buckets"] is JArray buckets)
            {
                foreach (var bt in buckets)
                {
                    if (!(bt is JObject b) || !IsFinite(b["at"]) || !IsFinite(b["secs"]) || !(b["zones"] is JObject zones)) continue;
                    var zs = new OrderedMap<double[]>();
                    foreach (var z in zones.Properties())
                    {
                        if (!(z.Value is JArray a) || a.Count != 4 || !a.All(IsFinite)) continue;
                        zs[z.Name] = new[] { (double)a[0], (double)a[1], (double)a[2], (double)a[3] };
                    }
                    o.buckets.Add(new TrafficBucket { at = (int)(double)b["at"], secs = (double)b["secs"], zones = zs });
                }
                o.buckets.StableSort((a, c) => a.at - c.at);
                if (o.buckets.Count > TrafficMeter.keep) o.buckets.RemoveRange(0, o.buckets.Count - TrafficMeter.keep);
            }
            if (r["holders"] is JObject holders)
                foreach (var h in holders.Properties())
                    if (h.Value.Type == JTokenType.String) o.holders[h.Name] = (string)h.Value;
            return o;
        }

        /// <summary>A maintenance record read back from a save: a finite stream state and well-formed log lines.</summary>
        static MaintenanceRecord ReadMaintenance(JToken raw, int seed)
        {
            var o = Maintenance.EmptyMaintenance(seed);
            if (!(raw is JObject r)) return o;
            if (IsFinite(r["rng"])) o.rng = unchecked((int)(long)Math.Truncate((double)r["rng"]));
            if (r["log"] is JArray log)
            {
                foreach (var et in log)
                {
                    if (!(et is JObject e) || !IsNumber(e["at"]) || e["forkliftId"]?.Type != JTokenType.String) continue;
                    var kind = e["kind"];
                    if (kind?.Type != JTokenType.String || !Enum.TryParse<MaintenanceKind>((string)kind, out var k) || !Enum.IsDefined(typeof(MaintenanceKind), k)) continue;
                    o.log.Add(new MaintenanceEntry { at = (double)e["at"], forkliftId = (string)e["forkliftId"], kind = k, cost = IsFinite(e["cost"]) ? (double)e["cost"] : 0 });
                }
                if (o.log.Count > SERVICE.logSize) o.log.RemoveRange(0, o.log.Count - SERVICE.logSize);
            }
            return o;
        }

        /// <summary>
        /// Clear every reference to a truck, pallet, forklift or task that is not there (an edited file nulled it), the way
        /// the systems clear them when a truck leaves.
        /// </summary>
        static void DropStaleReferences(GameState s)
        {
            var trucks = s.trucks;
            var pallets = s.pallets;
            var forklifts = s.forklifts;
            var tasks = s.tasks;
            var staff = s.staff ?? new OrderedMap<StaffMember>();
            // pallets aboard a vehicle that is gone left with it, like a truck's cargo at the exit gate
            foreach (var p in pallets.Values)
                if ((p.loc is PalletOnTruck pt && trucks[pt.truckId] == null) || (p.loc is PalletOnForklift pf && forklifts[pf.forkliftId] == null)) pallets.Remove(p.id);
            // a cage in the hands of a sorter who is gone, or who is not pushing it, is set down in a free holding row
            // position (or back in a chute lane)
            var L = Site.GetLayout(s);
            var used = new HashSet<string>();
            var pool = new List<string>(L.rackSlotIds);
            pool.AddRange(L.sortSlotIds);
            foreach (var p in pallets.Values)
            {
                if (!(p.loc is PalletWithStaff pw)) continue;
                var m = staff[pw.memberId];
                if (m != null && (m.pushing == p.id || (m.train ?? new List<TrainCage>()).Any(t => t.id == p.id))) continue;
                string slotId = pool.FindFirst(id => !used.Contains(id) && Helpers.SlotFree(s, id) && Helpers.SlotAccepts(L.slots[id], p.sku));
                if (slotId == null)
                {
                    pallets.Remove(p.id);
                    continue;
                }
                used.Add(slotId);
                s.slots[slotId].palletId = p.id;
                p.loc = new PalletInSlot(slotId);
                p.shipmentId = !string.IsNullOrEmpty(p.shipmentId) && s.shipments[p.shipmentId]?.type == ShipmentType.inbound ? null : p.shipmentId;
            }
            foreach (var sh in s.shipments.Values)
            {
                sh.palletIds = sh.palletIds.Filter(id => pallets[id] != null);
                // an outbound load on the road no longer needs its truck here; any other shipment whose truck is gone is
                // over, like one whose truck was turned away: its stock goes back on the shelf
                bool done = sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled || (sh.type == ShipmentType.outbound && sh.status == ShipmentStatus.inTransit);
                if (done || string.IsNullOrEmpty(sh.truckId) || trucks[sh.truckId] != null) continue;
                sh.status = ShipmentStatus.cancelled;
                foreach (var id in sh.palletIds)
                {
                    var p = pallets[id];
                    if (p != null && p.shipmentId == sh.id) p.shipmentId = null;
                }
                foreach (var k in tasks.Values) if (k.shipmentId == sh.id && k.status == TaskStatus.pending) TaskSystem.CancelTask(s, k);
            }
            foreach (var k in tasks.Values)
            {
                // a pallet already lifted off its truck is carried on to its slot after the truck has gone, as in play
                var p = !string.IsNullOrEmpty(k.palletId) ? pallets[k.palletId] : null;
                bool liftedOff = k.type == TaskType.unload && k.status == TaskStatus.active && p?.loc is PalletOnForklift lf && forklifts[lf.forkliftId]?.carried == p.id;
                if (liftedOff && !string.IsNullOrEmpty(k.truckId) && trucks[k.truckId] == null) k.truckId = null;
                if ((!string.IsNullOrEmpty(k.palletId) && pallets[k.palletId] == null) || (!string.IsNullOrEmpty(k.forkliftId) && forklifts[k.forkliftId] == null) || (!string.IsNullOrEmpty(k.truckId) && trucks[k.truckId] == null))
                    TaskSystem.CancelTask(s, k);
            }
            foreach (var p in pallets.ValuesInPlace) if (!string.IsNullOrEmpty(p.taskId) && tasks[p.taskId] == null) p.taskId = null;
            foreach (var kv in s.slots)
            {
                string id = kv.Key;
                var st = kv.Value;
                if (!string.IsNullOrEmpty(st.palletId) && pallets[st.palletId] == null) st.palletId = null;
                // a sort lane held for a cage on the conveyor keeps its claim while the cage is still on its way to it
                var belt = ConveyorSystem.IsBeltClaim(st.reservedBy) ? pallets[st.reservedBy.Substring(5)] : null;
                if (belt != null)
                {
                    if (!(belt.loc is PalletOnConveyor pc) || pc.lane != id) st.reservedBy = null;
                }
                else if (st.reservedBy != null && st.reservedBy.StartsWith("push:", StringComparison.Ordinal))
                {
                    // a holding row position booked for a cage a sorter is pushing keeps its booking while the push is on
                    var m = staff[st.reservedBy.Substring(5)];
                    var trained = m?.train?.FindFirst(t => t.to == id);
                    bool ok = m != null && ((m.pushTo == id && !string.IsNullOrEmpty(m.pushing) && pallets[m.pushing] != null) || (trained != null && pallets[trained.id] != null));
                    if (!ok) st.reservedBy = null;
                }
                else if (!string.IsNullOrEmpty(st.reservedBy) && tasks[st.reservedBy] == null) st.reservedBy = null;
            }
            // and a cage whose lane claim was lost looks for a lane again as it reaches the sorting area
            foreach (var p in pallets.ValuesInPlace)
                if (p.loc is PalletOnConveyor pc && !string.IsNullOrEmpty(pc.lane) && s.slots[pc.lane]?.reservedBy != $"belt:{p.id}") pc.lane = null;
            foreach (var f in forklifts.ValuesInPlace)
            {
                if (!string.IsNullOrEmpty(f.carried) && pallets[f.carried] == null) f.carried = null;
                if (!string.IsNullOrEmpty(f.taskId) && tasks[f.taskId] == null) f.taskId = null;
            }
            foreach (var c in s.chargers.ValuesInPlace) if (!string.IsNullOrEmpty(c.forkliftId) && forklifts[c.forkliftId] == null) c.forkliftId = null;
            foreach (var t in trucks.ValuesInPlace) t.cargo = t.cargo.Filter(id => pallets[id] != null);
            foreach (var d in s.docks.ValuesInPlace)
            {
                if (!string.IsNullOrEmpty(d.truckId) && trucks[d.truckId] == null)
                {
                    d.truckId = null;
                    if (d.status != DockStatus.offline) d.status = DockStatus.available;
                }
                d.queue = d.queue.Filter(id => trucks[id] != null);
            }
            s.stalls = s.stalls.Map(id => !string.IsNullOrEmpty(id) && trucks[id] != null ? id : null);
            if (!string.IsNullOrEmpty(s.gate.entryTruck) && trucks[s.gate.entryTruck] == null) s.gate.entryTruck = null;
        }

        static readonly string[] APPOINTMENT_FIELDS = { "bookedEta", "bookedSpawnAt", "changes", "changedAt", "free", "fees", "day" };

        /// <summary>Fill any fields a (migrated) save lacks from a fresh state so newer code never reads a missing value, and drop what it cannot use.</summary>
        static GameState Normalise(JObject state)
        {
            string siteId = state["siteId"]?.Type == JTokenType.String && Sites.IsSiteId((string)state["siteId"]) ? (string)state["siteId"] : "southfield";
            state["siteId"] = siteId;
            int seed = IsFinite(state["seed"]) ? unchecked((int)(long)Math.Truncate((double)state["seed"])) : 1;
            var freshState = InitialState.EmptyState(seed, siteId);
            var fresh = ToJ(freshState);
            var o = Over(fresh, state);
            foreach (var k in new[] { "docks", "trucks", "forklifts", "pallets", "slots", "tasks", "shipments", "chargers" }) o[k] = Entities(state[k]);
            o["economy"] = Over((JObject)fresh["economy"], state["economy"]);
            o["metrics"] = Over((JObject)fresh["metrics"], state["metrics"]);
            // `goals` is left out on purpose: a save from before goals has none, and the Network reads that as "met before, never paid"
            var freshProgress = new JObject
            {
                ["level"] = freshState.progress.level,
                ["xp"] = freshState.progress.xp,
                ["shipmentsCompleted"] = freshState.progress.shipmentsCompleted,
                ["devToolsUsed"] = freshState.progress.devToolsUsed,
            };
            o["progress"] = Over(freshProgress, state["progress"]);
            // a daily target that does not read right: the original keeps it as it was until the network reads it and drops
            // it (Network: readDaily); the typed record cannot hold it, so it is dropped here, and the network sets a new one
            var progress = (JObject)o["progress"];
            var daily = progress["daily"];
            if (daily != null && daily.Type != JTokenType.Null && Daily.ReadDaily(daily) == null) progress.Remove("daily");
            foreach (var k in new[] { "scheduler", "counters", "settings", "tutorial" }) o[k] = Over((JObject)fresh[k], state[k]);
            // the building's size: kept when it reads right; without one the site is from before sizes and keeps its fixtures
            if (state["building"] is JObject b && IsNumber(b["size"]) && Warehouse.IsWarehouseSize((double)b["size"]))
            {
                var nb = new JObject
                {
                    ["size"] = (int)(double)b["size"],
                    ["expansions"] = IsFinite(b["expansions"]) ? Math.Max(0, JsMath.Round((double)b["expansions"])) : 0,
                };
                if (b["sorting"]?.Type == JTokenType.Boolean && (bool)b["sorting"]) nb["sorting"] = true;
                if (b["hub"]?.Type == JTokenType.Boolean && (bool)b["hub"]) nb["hub"] = true;
                o["building"] = nb;
            }
            else o.Remove("building");
            foreach (var k in new[] { "gate", "slotting", "yard", "staffing" }) o[k] = Over((JObject)fresh[k], state[k]);
            var staffing = (JObject)o["staffing"];
            var freshStaffing = (JObject)fresh["staffing"];
            staffing["roster"] = Over((JObject)freshStaffing["roster"], staffing["roster"]);
            var roster = (JObject)staffing["roster"];
            var freshCounts = (JObject)((JObject)freshStaffing["roster"])["counts"];
            roster["counts"] = Over(freshCounts, roster["counts"]);
            // a role added since the save (a shift's record lacks it): nobody in it, not NaN
            foreach (var shift in freshCounts.Properties()) ((JObject)roster["counts"])[shift.Name] = Over((JObject)shift.Value, ((JObject)roster["counts"])[shift.Name]);
            staffing["office"] = Over((JObject)freshStaffing["office"], staffing["office"]);
            // the site office's figures, the car park's, the weather plan, the safety record and the Dock schedule's rebookings
            foreach (var k in new[] { "office", "carPark", "weather", "safety", "appointments" }) o[k] = Over((JObject)fresh[k], state[k]);
            // each moved booking's first slot: one that does not read right is dropped
            foreach (var t in Records(o["trucks"]))
            {
                var a = t["appointment"];
                if (a == null) continue;
                bool ok = a is JObject ao && APPOINTMENT_FIELDS.All(f => IsFinite(ao[f]));
                if (!ok) t.Remove("appointment");
            }
            var safety = (JObject)o["safety"];
            if (safety["accidentDays"] is JArray days) safety["accidentDays"] = new JArray(days.Filter(IsFinite));
            var weather = (JObject)o["weather"];
            if (!IsWeatherKind(weather["current"])) weather["current"] = "clear";
            if (weather["spells"] is JArray spells)
                weather["spells"] = new JArray(spells.Filter(sp => sp is JObject so && IsWeatherKind(so["kind"]) && IsNumber(so["from"]) && IsNumber(so["to"]) && IsNumber(so["intensity"])));
            // from before booked wages were kept apart: today's wages less those not booked yet, within the day's other costs
            if (!(state["economy"] is JObject se) || !IsNumber(se["wagesPaidToday"]))
            {
                var e = (JObject)o["economy"];
                double wages = JsMath.Round((double)staffing["wagesToday"] - (double)staffing["wageAccumulator"]);
                e["wagesPaidToday"] = Math.Max(0, Math.Min(wages, (double)e["costsToday"] - (double)e["feesToday"]));
            }
            o["staff"] = Entities(state["staff"]);
            // from before people let go stayed on the books: someone let go in that save gets the same day of grace
            foreach (var m in Records(o["staff"]))
                if (m["dismissedAt"] == null || m["dismissedAt"].Type == JTokenType.Null)
                    m["dismissedAt"] = m["dismissed"]?.Type == JTokenType.Boolean && (bool)m["dismissed"] ? o["time"] : -1;
            // from before traits and experience: a record without a trait the game knows, or without a finite number of
            // hours, gets them in EnsureSkills (the original sees them missing on the member; here the record says so)
            var noTrait = new HashSet<string>();
            var noXp = new HashSet<string>();
            foreach (var m in Records(o["staff"]))
            {
                string mid = m["id"]?.Type == JTokenType.String ? (string)m["id"] : null;
                if (!IsTraitId(m["trait"]))
                {
                    m.Remove("trait");
                    if (mid != null) noTrait.Add(mid);
                }
                if (!IsFinite(m["xp"]))
                {
                    m.Remove("xp");
                    if (mid != null) noXp.Add(mid);
                }
            }
            foreach (var f in Records(o["forklifts"]))
            {
                Default(f, "driverId", JValue.CreateNull());
                Default(f, "chargeAfterJob", false);
                Default(f, "holdX", JValue.CreateNull());
                foreach (var k in new[] { "serviceUntil", "servicedAt", "serviceAt" }) if (f[k] != null && !IsFinite(f[k])) f.Remove(k);
            }
            // from before clients collected the stock they left
            foreach (var sh in Records(o["shipments"])) Default(sh, "collection", false);
            bool hadContracts = state["contracts"] is JObject;
            if (hadContracts) o["contracts"] = Over(ToJ(ContractSystem.EmptyContracts((double)o["time"])), state["contracts"]);
            bool hadStaff = state["staff"] is JObject;
            // the heat map's traffic record and the forklift services are read on their own
            var traffic = ReadTraffic(state["traffic"]);
            var maintenance = ReadMaintenance(state["maintenance"], seed);
            o.Remove("traffic");
            o.Remove("maintenance");

            var outState = o.ToObject<GameState>(serializer);
            outState.traffic = traffic;
            outState.maintenance = maintenance;
            // XP earned under an earlier level curve: same level, same place on the bar
            Levels.UpgradeXpCurve(outState.progress);
            DropStaleReferences(outState);
            // a decision saved before its paid option carried a price: read it off the label ("Repair now · $800")
            var price = new Regex(@"·\s*\$([\d,]+)");
            foreach (var ev in outState.events)
                foreach (var op in ev.options)
                {
                    if (op.cost != null) continue;
                    var mm = price.Match(op.label ?? "");
                    if (mm.Success) op.cost = double.Parse(mm.Groups[1].Value.Replace(",", ""), System.Globalization.CultureInfo.InvariantCulture);
                }
            outState.schema = SAVE.version;
            if (hadContracts)
            {
                // from when the bigger clients asked for 82% or 85% of their last 10: a share between whole shipments comes
                // down to the count below it, 8 of 10, as every tier asks now
                var terms = new List<ContractTerms>();
                foreach (var c in outState.contracts.active.ValuesInPlace) if (c?.terms != null) terms.Add(c.terms);
                foreach (var of in outState.contracts.offers) if (of?.terms != null) terms.Add(of.terms);
                foreach (var t in terms) t.sla = Math.Floor(t.sla * Contracts.SLA.window + 1e-9) / Contracts.SLA.window;
                // from before a site's opening clients gave it twelve hours to settle in: what they judged in those hours no
                // longer counts, so a client warned then starts afresh once judging begins
                foreach (var c in outState.contracts.active.ValuesInPlace)
                {
                    if (c != null && c.starter && outState.time < ContractSystem.JudgedFrom(c))
                    {
                        c.record = new List<bool>();
                        c.warnedAt = -1;
                        c.sinceWarning = 0;
                    }
                }
            }
            else
            {
                // a save from before contracts: the site's opening clients take over its traffic
                outState.contracts = ContractSystem.EmptyContracts(outState.time);
                ContractSystem.SignStarters(outState, siteId);
                ContractSystem.AdoptShipments(outState);
            }
            var L = InitialState.SyncLayoutState(outState);
            YardSystem.EnsureTractor(outState); // a save from before the tractor existed, with the upgrade bought
            // a save from before staff existed: a checker for every door, and the shift on the clock is already at work
            if (!hadStaff)
            {
                outState.staffing = StaffSystem.EmptyStaffing(L.docks.Count);
                StaffSystem.CrewAtPosts(outState, L);
            }
            StaffSystem.EnsureSkills(outState, noTrait, noXp); // a save from before traits and experience
            // from before a bay kept its number as the car park grew (1.5.0): a car in row C stays where it was
            foreach (var m in outState.staff.ValuesInPlace) if (m.bay != null && m.bay.Value >= 0) m.bay = CarPark.BayFromBefore(outState.upgrades.Get(UpgradeId.carPark), m.bay.Value);
            StaffSystem.AssignBays(outState); // a save from before the car park: the people on site have their cars in it
            return outState;
        }

        static bool LooksValid(JToken st) =>
            st is JObject s && IsNumber(s["time"]) && s["trucks"] is JObject && s["forklifts"] is JObject && s["pallets"] is JObject && s["docks"] is JObject && s["economy"] is JObject;

        /// <summary>Migrate and validate a parsed save object; null if it can't be used.</summary>
        public static LoadResult RestoreSave(JToken raw)
        {
            LastLoadError = null;
            LastLoadUnknownValue = false;
            if (!(raw is JObject obj))
            {
                LastLoadError = "not a JSON object";
                return null;
            }
            try
            {
                var migrated = Migrate((JObject)obj.DeepClone());
                if (migrated == null || !LooksValid(migrated["state"]))
                {
                    LastLoadError = migrated == null ? "a version this game cannot read" : "no site state in it";
                    return null;
                }
                var state = Normalise((JObject)migrated["state"]);
                var seen = new HashSet<string> { state.siteId };
                var others = new List<GameState>();
                if (migrated["others"] is JArray arr)
                {
                    foreach (var ot in arr)
                    {
                        if (!LooksValid(ot)) continue;
                        var st = Normalise((JObject)ot);
                        if (seen.Contains(st.siteId)) continue;
                        seen.Add(st.siteId);
                        others.Add(st);
                    }
                }
                return new LoadResult { state = state, others = others, settings = migrated["settings"], selectedSite = state.siteId };
            }
            catch (Exception e)
            {
                Failed(e);
                return null;
            }
        }

        /// <summary>Parse a save's text and restore it; null if it can't be used.</summary>
        public static LoadResult RestoreSave(string text)
        {
            LastLoadError = null;
            LastLoadUnknownValue = false;
            try
            {
                using var reader = new JsonTextReader(new System.IO.StringReader(text)) { FloatParseHandling = FloatParseHandling.Double, DateParseHandling = DateParseHandling.None };
                return RestoreSave(JToken.ReadFrom(reader));
            }
            catch (Exception e)
            {
                Failed(e);
                return null;
            }
        }

        /// <summary>
        /// Why the last RestoreSave on this thread gave null (null when it loaded): the exception's words, with the place in
        /// the save where reading stopped (audit 2.10: the reason was thrown away, so a player's log never said why a save
        /// would not open).
        /// </summary>
        [ThreadStatic] public static string LastLoadError;

        /// <summary>
        /// Whether the last RestoreSave on this thread failed on a value this game does not know (an enum member or a tagged
        /// kind: Json.UnknownValueException): written by a newer WareFlow, which adds those without raising SAVE.version.
        /// Such a save is not damaged, and its backup must not be offered over it.
        /// </summary>
        [ThreadStatic] public static bool LastLoadUnknownValue;

        static void Failed(Exception e)
        {
            LastLoadError = $"{e.GetType().Name}: {e.Message}";
            for (var x = e; x != null; x = x.InnerException)
                if (x is UnknownValueException)
                {
                    LastLoadUnknownValue = true;
                    break;
                }
        }
    }
}
