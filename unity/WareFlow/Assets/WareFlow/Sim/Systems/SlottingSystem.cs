using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// SlottingSystem (the original `systems/slottingSystem.ts`): where put-aways go, and keeping fast movers handy.
    /// Strategies: nearest (the nearest free rack slot), demand (classes A/B/C by decaying demand, put-aways bent towards
    /// their class zone, idle re-slotting), grouped (next to pallets of the same product). Also measures travel per
    /// pallet move.
    /// </summary>
    public static class SlottingSystem
    {
        /// <summary>Forklift jobs counted in the travel-per-move metric.</summary>
        static bool Measured(TaskType t) => t == TaskType.unload || t == TaskType.putaway || t == TaskType.pick || t == TaskType.move;

        /// <summary>Jobs that mean the floor is busy (no re-slotting then).</summary>
        static bool RealWork(TaskType t) => t == TaskType.unload || t == TaskType.putaway || t == TaskType.pick || t == TaskType.load;

        public static SlottingState EmptySlotting(int day = 1) => new SlottingState
        {
            strategy = SlottingStrategy.nearest,
            demand = new OrderedMap<double>(),
            lastDecayAt = 0,
            seeded = false,
            move = null,
            lastMoveAt = -1e9,
            movesToday = 0,
            reslotTravelToday = 0,
            day = day,
            trips = new OrderedMap<SlottingTrip>(),
        };

        // -------------------------------------------------------------------------------------------------------------
        // Demand
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>One completed outbound pick of `sku`.</summary>
        public static void RecordDemand(GameState s, string sku) => s.slotting.demand[sku] = (s.slotting.demand.TryGetValue(sku, out var v) ? v : 0) + 1;

        const double LN2 = 0.6931471805599453;

        /// <summary>Picks per game hour that a demand value corresponds to (steady state of the decaying sum).</summary>
        public static double DemandPerHour(double demand) => (demand * LN2 * 360) / SLOTTING.halfLife;

        /// <summary>
        /// Seed demand from the site's customer mix and the stock on the shelves, the way outbound orders choose products,
        /// so the classes mean something before the first picks come in.
        /// </summary>
        public static void SeedDemand(GameState s, SiteLayout L)
        {
            var pallets = new Dictionary<string, int>();
            foreach (var p in s.pallets.ValuesInPlace)
                if (p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack) pallets[p.sku] = (pallets.TryGetValue(p.sku, out var n) ? n : 0) + 1;
            var weights = s.activeSkus.Map(sku => (sku, w: Sites.DemandWeight(s.siteId, sku) * ((pallets.TryGetValue(sku, out var n) ? n : 0) + 1)));
            double total = 0;
            foreach (var x in weights) total += x.w;
            foreach (var (sku, w) in weights)
                if (total > 0 && !s.slotting.demand.ContainsKey(sku)) s.slotting.demand[sku] = MathUtil.Round((w / total) * SLOTTING.seedTotal * 100) / 100;
            s.slotting.seeded = true;
        }

        /// <summary>
        /// Demand classes for every active product (and any product with demand): sorted by demand, A while the running
        /// share before the product is under 50%, B while under 80%, then C. Products nobody orders are C.
        /// </summary>
        public static Dictionary<string, DemandClass> DemandClasses(GameState s)
        {
            var o = new Dictionary<string, DemandClass>();
            var skus = new List<string>();
            foreach (var k in s.activeSkus) if (!skus.Contains(k)) skus.Add(k);
            foreach (var k in s.slotting.demand.Keys) if (!skus.Contains(k)) skus.Add(k);
            var ranked = skus.Map(sku => (sku, d: s.slotting.demand.TryGetValue(sku, out var v) ? v : 0));
            ranked.StableSort((a, b) =>
            {
                double c = b.d - a.d;
                return c != 0 ? c : string.CompareOrdinal(a.sku, b.sku);
            });
            double total = 0;
            foreach (var x in ranked) total += x.d;
            double before = 0;
            foreach (var (sku, d) in ranked)
            {
                if (d <= 0 || total <= 0) o[sku] = DemandClass.C;
                else
                {
                    double share = before / total;
                    o[sku] = share < SLOTTING.aShare ? DemandClass.A : share < SLOTTING.bShare ? DemandClass.B : DemandClass.C;
                }
                before += d;
            }
            return o;
        }

        static void Decay(GameState s)
        {
            var sl = s.slotting;
            double elapsed = s.time - sl.lastDecayAt;
            if (elapsed < 6) return; // once per game minute is plenty
            double k = JsMath.Pow(0.5, elapsed / SLOTTING.halfLife);
            foreach (var sku in sl.demand.Keys)
            {
                double v = sl.demand[sku] * k;
                if (v < 0.01) sl.demand.Remove(sku);
                else sl.demand[sku] = v;
            }
            sl.lastDecayAt = s.time;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Choosing a storage slot
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>No class zone is smaller than this share of a storage zone.</summary>
        const double MIN_ZONE_SHARE = 0.12;

        /// <summary>Metres of extra travel a put-away accepts to keep to its class zone (per zone of mismatch).</summary>
        public const double ZONE_PULL = 4;

        /// <summary>How much a class minds lifting (metres per rack level): fast movers stay low.</summary>
        static double LevelCost(DemandClass c) => c == DemandClass.A ? 7 : c == DemandClass.B ? 5 : 3;

        static int Rank(DemandClass c) => (int)c;

        static DemandClass ClassOf(Dictionary<string, DemandClass> classes, string sku) => classes.TryGetValue(sku, out var c) ? c : DemandClass.C;

        static readonly SlotZone[] ZONES = { SlotZone.general, SlotZone.cold, SlotZone.hazard };

        /// <summary>
        /// Class zones: each storage zone's rack slots, cheapest first, are divided between A, B and C in proportion to how
        /// many pallets of each class are in stock (A at the front, C at the back).
        /// </summary>
        public static Dictionary<string, DemandClass> ClassZones(GameState s, SiteLayout L, Dictionary<string, DemandClass> classes = null)
        {
            classes ??= DemandClasses(s);
            var table = SlotCost.SlotCosts(L);
            var o = new Dictionary<string, DemandClass>();
            foreach (var zone in ZONES)
            {
                var order = table.order[zone];
                if (order.Count == 0) continue;
                double cA = 1, cB = 1, cC = 1;
                foreach (var id in order)
                {
                    var pid = s.slots[id]?.palletId;
                    var p = pid != null ? s.pallets[pid] : null;
                    if (p == null) continue;
                    var c = ClassOf(classes, p.sku);
                    if (c == DemandClass.A) cA++;
                    else if (c == DemandClass.B) cB++;
                    else cC++;
                }
                double total = cA + cB + cC;
                double sA = Math.Max(MIN_ZONE_SHARE, cA / total);
                double sB = Math.Max(MIN_ZONE_SHARE, cB / total);
                double sC = Math.Max(MIN_ZONE_SHARE, cC / total);
                double norm = sA + sB + sC;
                double aEnd = MathUtil.Round((order.Count * sA) / norm);
                double bEnd = aEnd + MathUtil.Round((order.Count * sB) / norm);
                for (int i = 0; i < order.Count; i++) o[order[i]] = i < aEnd ? DemandClass.A : i < bEnd ? DemandClass.B : DemandClass.C;
            }
            return o;
        }

        /// <summary>Detour (m) a pallet of class `cls` accepts to avoid a slot in `zone`.</summary>
        public static double ZoneMismatch(DemandClass cls, DemandClass zone)
        {
            int d = Rank(zone) - Rank(cls);
            // fast movers pushed back, or slow movers taking the front: both cost; slow movers forward is worse
            return d > 0 ? d * ZONE_PULL : -d * ZONE_PULL * 1.5;
        }

        /// <summary>Free rack slots that can take `sku`.</summary>
        static List<string> FreeEligible(SimContext ctx, string sku) => ctx.L.rackSlotIds.Filter(id => Helpers.SlotFree(ctx.s, id) && Helpers.SlotAccepts(ctx.L.slots[id], sku));

        /// <summary>
        /// Storage slot for a pallet of `sku` under the site's strategy. `near` is where the forklift will pick the pallet
        /// up. A pallet the sorting area has scanned and labelled (`sorted`) goes by demand even where the strategy is the
        /// plain nearest slot.
        /// </summary>
        public static string ChooseStorageSlot(SimContext ctx, string sku, double nearX, double nearZ, bool sorted = false)
        {
            var s = ctx.s;
            var L = ctx.L;
            var strategy = s.slotting?.strategy ?? SlottingStrategy.nearest;
            if (strategy == SlottingStrategy.nearest && !sorted) return Helpers.FindStorageSlot(ctx, sku, nearX, nearZ);
            if (strategy == SlottingStrategy.grouped)
            {
                string g = GroupedSlot(ctx, sku, FreeEligible(ctx, sku), nearX, nearZ);
                return g ?? Helpers.FindStorageSlot(ctx, sku, nearX, nearZ);
            }
            // demand: the nearest free slot, bent towards the product's class zone and level
            var classes = DemandClasses(s);
            var zones = ClassZones(s, L, classes);
            var cls = ClassOf(classes, sku);
            string best = null;
            double bestScore = double.PositiveInfinity;
            foreach (var id in L.rackSlotIds)
            {
                if (!Helpers.SlotFree(s, id)) continue;
                var def = L.slots[id];
                if (!Helpers.SlotAccepts(def, sku)) continue;
                double score = Math.Abs(def.x - nearX) + Math.Abs(def.z - nearZ) + def.level * LevelCost(cls) + ZoneMismatch(cls, zones.TryGetValue(id, out var z) ? z : DemandClass.C);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = id;
                }
            }
            return best;
        }

        /// <summary>Rack slots next to `id`: the same face (or cold/hazard group), same or neighbouring bay.</summary>
        public static List<string> Neighbours(SiteLayout L, string id)
        {
            var def = L.slots[id];
            var o = new List<string>();
            if (def == null || def.kind != SlotKind.rack) return o;
            foreach (var other in L.rackSlotIds)
            {
                if (other == id) continue;
                var x = L.slots[other];
                if (x.zone == def.zone && x.group == def.group && Math.Abs(x.bay - def.bay) <= 1) o.Add(other);
            }
            return o;
        }

        static string GroupedSlot(SimContext ctx, string sku, List<string> free, double nearX, double nearZ)
        {
            var s = ctx.s;
            var L = ctx.L;
            string best = null;
            double bestScore = double.NegativeInfinity;
            foreach (var id in free)
            {
                int same = 0;
                foreach (var n in Neighbours(L, id))
                {
                    var pid = s.slots[n]?.palletId;
                    if (pid != null && s.pallets[pid]?.sku == sku) same++;
                }
                if (same == 0) continue;
                var def = L.slots[id];
                double d = Math.Abs(def.x - nearX) + Math.Abs(def.z - nearZ);
                double score = same * 100 - d - def.level * 5;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = id;
                }
            }
            return best;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Re-slotting (demand strategy only)
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Is the floor quiet: no real work queued or running, and a forklift free?</summary>
        public static bool FloorQuiet(GameState s)
        {
            foreach (var t in s.tasks.ValuesInPlace) if (RealWork(t.type) && (t.status == TaskStatus.pending || t.status == TaskStatus.active)) return false;
            return s.forklifts.Some(f => TaskSystem.ForkliftAvailable(s, f));
        }

        public sealed class Candidate
        {
            public string palletId;
            public string from;
            public string to;
            public ReslotKind kind;
            public double gain;
        }

        /// <summary>
        /// The most useful single re-slot right now, if any: an A pallet outside the A zone while an A slot is free (brought
        /// forward), or a C pallet inside the A zone while a slot further back is free (moved back). Forward moves come
        /// first; the biggest handling-cost change wins.
        /// </summary>
        public static Candidate FindReslot(SimContext ctx)
        {
            var s = ctx.s;
            var L = ctx.L;
            var table = SlotCost.SlotCosts(L);
            var classes = DemandClasses(s);
            var zones = ClassZones(s, L, classes);
            DemandClass? Zone(string id) => zones.TryGetValue(id, out var z) ? z : (DemandClass?)null;
            Candidate best = null;
            foreach (var zone in ZONES)
            {
                var order = table.order[zone];
                foreach (var from in order)
                {
                    var pid = s.slots[from]?.palletId;
                    if (pid == null || s.slots[from].reservedBy != null) continue;
                    var p = s.pallets[pid];
                    if (p == null || p.taskId != null || p.shipmentId != null || p.damaged) continue; // never touch order, moving or damaged pallets
                    var cls = ClassOf(classes, p.sku);
                    if (cls == DemandClass.A && Zone(from) != DemandClass.A)
                    {
                        // the cheapest free A slot
                        string to = order.FindFirst(id => Zone(id) == DemandClass.A && Helpers.SlotFree(s, id) && Helpers.SlotAccepts(L.slots[id], p.sku));
                        if (to == null) continue;
                        double gain = table.cost[from] - table.cost[to];
                        if (gain >= SLOTTING.reslotMinGain && (best == null || best.kind == ReslotKind.back || gain > best.gain))
                            best = new Candidate { palletId = pid, from = from, to = to, kind = ReslotKind.forward, gain = gain };
                    }
                    else if (cls == DemandClass.C && Zone(from) == DemandClass.A && (best == null || best.kind == ReslotKind.back))
                    {
                        // the cheapest free C slot (or B, if the back is full)
                        string to = order.FindFirst(id => Zone(id) == DemandClass.C && Helpers.SlotFree(s, id) && Helpers.SlotAccepts(L.slots[id], p.sku))
                            ?? order.FindFirst(id => Zone(id) == DemandClass.B && Helpers.SlotFree(s, id) && Helpers.SlotAccepts(L.slots[id], p.sku));
                        if (to == null) continue;
                        double gain = table.cost[to] - table.cost[from];
                        if (gain >= SLOTTING.reslotMinGain && (best == null || gain > best.gain))
                            best = new Candidate { palletId = pid, from = from, to = to, kind = ReslotKind.back, gain = gain };
                    }
                }
            }
            return best;
        }

        static void Reslot(SimContext ctx)
        {
            var s = ctx.s;
            var sl = s.slotting;
            // follow the move in progress
            if (sl.move != null)
            {
                var task = s.tasks[sl.move.taskId];
                var p = s.pallets[sl.move.palletId];
                if (task == null)
                {
                    if (p != null && p.loc is PalletInSlot ps && ps.slotId == sl.move.to) sl.movesToday++;
                    sl.move = null;
                    sl.lastMoveAt = s.time;
                    return;
                }
                // real work turned up before a forklift took the job, or the destination was taken: drop it
                var st = s.slots[sl.move.to];
                if (task.status == TaskStatus.pending && (!FloorQuiet(s) || st == null || st.palletId != null || (st.reservedBy != null && st.reservedBy != task.id) || sl.strategy != SlottingStrategy.demand))
                {
                    TaskSystem.CancelTask(s, task);
                    sl.move = null;
                    sl.lastMoveAt = s.time;
                }
                return;
            }
            if (sl.strategy != SlottingStrategy.demand) return;
            // logistics coordinators keep the pick face replenished: fast movers brought forward sooner
            if (s.time - sl.lastMoveAt < SLOTTING.reslotCooldown * OfficeEffects.Of(s).replenish) return;
            if (!FloorQuiet(s)) return;
            var c = FindReslot(ctx);
            if (c == null) return;
            var t = Factories.CreateTask(s, TaskType.move, new EndpointSlot(c.from), new EndpointSlot(c.to), new TaskOpts { palletId = c.palletId, destSlot = c.to, priority = SLOTTING.reslotPriority });
            s.slots[c.to].reservedBy = t.id; // hold the space so a put-away can't take it first
            sl.move = new ReslotMove { taskId = t.id, palletId = c.palletId, from = c.from, to = c.to, kind = c.kind };
        }

        /// <summary>Is this task the re-slot move? (for panels and labels)</summary>
        public static bool IsReslotTask(GameState s, string taskId) => taskId != null && s.slotting?.move?.taskId == taskId;

        // -------------------------------------------------------------------------------------------------------------
        // Travel per pallet move
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Start measuring a forklift job (called when a forklift takes it).</summary>
        public static void NoteTripStart(GameState s, Forklift f, string taskId, TaskType type)
        {
            if (!Measured(type)) return;
            s.slotting.trips[taskId] = new SlottingTrip { forkliftId = f.id, type = type, odo = f.distanceToday, moves = f.movesToday, day = s.day };
        }

        static void TrackTrips(GameState s)
        {
            var sl = s.slotting;
            // jobs started by player orders (dispatched jobs are noted when they start)
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                var task = f.taskId != null ? s.tasks[f.taskId] : null;
                if (task != null && task.status == TaskStatus.active && task.forkliftId == f.id && !sl.trips.ContainsKey(task.id) && Measured(task.type)) NoteTripStart(s, f, task.id, task.type);
            }
            foreach (var id in sl.trips.Keys)
            {
                var trip = sl.trips[id];
                var task = s.tasks[id];
                if (task != null && task.status == TaskStatus.active && task.forkliftId == trip.forkliftId) continue;
                sl.trips.Remove(id);
                if (task != null) continue; // put back in the queue: measured afresh when someone takes it
                var f = s.forklifts[trip.forkliftId];
                if (f == null || trip.day != s.day || f.movesToday <= trip.moves) continue; // cancelled, or across midnight
                double metres = Math.Max(0, f.distanceToday - trip.odo);
                if (sl.move?.taskId == id)
                {
                    // re-slots use idle time; they are reported on their own, not in the per-move figure
                    sl.reslotTravelToday += metres;
                    continue;
                }
                s.metrics.travelToday += metres;
                s.metrics.travelMovesToday++;
            }
        }

        /// <summary>Metres per completed pallet move today (null before the first move).</summary>
        public static (double? today, double? yesterday) TravelPerMove(GameState s)
        {
            var m = s.metrics;
            return (m.travelMovesToday != 0 ? m.travelToday / m.travelMovesToday : (double?)null, m.travelMovesYesterday != 0 ? m.travelYesterday / m.travelMovesYesterday : (double?)null);
        }

        // -------------------------------------------------------------------------------------------------------------

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            s.slotting ??= EmptySlotting(s.day);
            if (!s.slotting.seeded) SeedDemand(s, ctx.L);
            Decay(s);
            TrackTrips(s);
            if (s.tick % 15 == 0) Reslot(ctx);
        }
    }
}
