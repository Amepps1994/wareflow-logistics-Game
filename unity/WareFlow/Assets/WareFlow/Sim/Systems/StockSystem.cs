using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.StockControl;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Stock control (round 5, Config/StockControl GOODS_IN, COUNT, SHORT_SHIP): what a warehouse system and its people do
    /// to keep the records true to the shelves.
    ///
    /// - Goods in: a delivery's goods pallets now and then hold a few units short of (or over) their advice note
    ///   (Advise, a hash per pallet, as the delivery is booked). As a pallet comes off its truck (Received), a dock checker
    ///   at the door counts it and notes any difference on the delivery note: the records are put right and it is the
    ///   supplier's to make good. With nobody at the door it is signed for unchecked and the records keep the note's count.
    /// - Cycle counts: in a quiet moment (no job waiting, a forklift free) the system books a count of the rack pallet
    ///   longest uncounted for its demand class (BookCount); the forklift scans it (ForkliftSystem.DoScan) and its records
    ///   are put right (Counted). At most COUNT.perHour an hour, one at a time.
    /// - Returns: now and then a client's delivery is a load of its customers' returns (Advise): at the sort scan the
    ///   sorter grades each pallet (ScanFactor, Sorted), a share of its units goes to the client's disposal and the client pays
    ///   for the grading. A short or over the door did not count is noted at the sort scan too (Sorted).
    /// - Shipping short: a pallet loaded onto an order's truck with fewer units than its records (Loaded) is a short
    ///   delivery: the customer claims the missing units and a fee (ShortClaims, at delivery).
    ///
    /// Runs from InventorySystem's tick (BookCount), the forklifts' and the conveyors' transfers, and the day's close
    /// (DayClosed). Nothing here runs while the guided first shift does, and no roll touches the game's random stream.
    /// </summary>
    public static class StockSystem
    {
        const double HOUR = SIM_SECONDS_PER_GAME_MINUTE * 60;

        /// <summary>The site's stock control state, made when first needed (a morning rack walk already due today counts as made).</summary>
        public static StockState Of(GameState s) => s.stock ??= new StockState { walkDay = Format.HourOf(s.time) >= RACKING.walkHour ? s.day : s.day - 1 };

        /// <summary>Cycle counts run at this site (the Stock tab's switch; on as built).</summary>
        public static bool CountsOn(GameState s) => s.stock?.countsOff != true;

        static bool Goods(Pallet p) => p != null && Products.PRODUCT_BY_SKU.TryGetValue(p.sku, out var pr) && pr.freight == Freight.goods;

        /// <summary>The client whose goods these are: the running contract that stocks the product, or one-off customers.</summary>
        public static string ClientOfSku(GameState s, string sku)
        {
            var c = s.contracts.active.Find(k => k.status == ContractStatus.active && k.skus.Contains(sku));
            return c?.client ?? BusinessSystem.ONE_OFF;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Goods in
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// A delivery just booked (ScheduleSystem.ScheduleInbound): its goods pallets as the supplier really loaded them. The
        /// records keep the advice note's count; now and then a pallet holds a few units fewer, or one or two more.
        /// </summary>
        public static void Advise(GameState s, Truck t)
        {
            if (s.tutorial.active || t == null) return;
            // now and then a client's delivery is a load of its customers' returns, graded at the sort (RETURNS)
            var sh = s.shipments[t.shipmentId];
            bool returns = false;
            if (sh != null && Layout.Site.GetLayout(s).sortingArea)
            {
                var c = !string.IsNullOrEmpty(sh.contractId) ? s.contracts.active[sh.contractId] : null;
                double share = c != null ? RETURNS.Share(Clients.ClientDef(c.client)?.category) : 0;
                if (share > 0 && Business.Roll(s.seed, "ret:" + sh.id) < share)
                {
                    returns = true;
                    sh.returns = true;
                    sh.origin = sh.customer = $"{c.client}'s customers (returns)";
                    t.origin = sh.origin;
                }
            }
            foreach (var pid in t.cargo)
            {
                var p = s.pallets[pid];
                if (!Goods(p)) continue;
                if (returns)
                {
                    p.returns = true;
                    continue;
                }
                double r = Business.Roll(s.seed, "gi:" + p.id);
                if (r < GOODS_IN.shortChance)
                {
                    double k = GOODS_IN.shortMin + Business.Roll(s.seed, "gis:" + p.id) * (GOODS_IN.shortMax - GOODS_IN.shortMin);
                    p.units = Math.Max(1, p.units - Math.Max(1, JsMath.Round(p.units * k)));
                }
                else if (r < GOODS_IN.shortChance + GOODS_IN.overChance)
                    p.units += 1 + Math.Floor(Business.Roll(s.seed, "gio:" + p.id) * GOODS_IN.overMax);
            }
        }

        /// <summary>
        /// A pallet comes off its truck at a door (a forklift's unload, or onto a conveyor): counted by the dock checker at
        /// the door, who notes any difference from the advice note on the delivery note, or signed for unchecked.
        /// </summary>
        public static void Received(SimContext ctx, Pallet p, string dockId)
        {
            var s = ctx.s;
            if (s.tutorial.active || !Goods(p)) return;
            var st = Of(s);
            st.today.received++;
            var sh = !string.IsNullOrEmpty(p.shipmentId) ? s.shipments[p.shipmentId] : null;
            if (sh?.type != ShipmentType.inbound) sh = null;
            var pr = Products.Product(p.sku);
            // the real books: the goods received for the client this month, at their value (the shrinkage allowance's base)
            if (Business.On(s)) ClientStockOf(s, ClientOfSku(s, p.sku)).received += p.units * pr.unitValue;
            var checker = !string.IsNullOrEmpty(dockId) ? StaffSystem.CheckerAt(s, dockId) : null;
            // a site with a sorting area counts at the sort scan (Sorted): a pallet off a door with nobody at it is not unchecked there
            bool sorts = ctx.L.sortingArea && !ColdChain.SkipsSorting(ctx.L, p);
            if (checker == null && !sorts) st.today.@unchecked++;
            double diff = p.recordedUnits - p.units;
            if (diff == 0) return;
            if (checker == null)
            {
                if (sorts) return;
                p.uncheckedAt = dockId ?? "";
                return;
            }
            p.recordedUnits = p.units;
            st.today.noted++;
            if (sh != null) sh.osd = (sh.osd ?? 0) + (int)JsMath.Round(diff);
            var dock = s.docks[dockId];
            string door = dock != null ? Layout.Site.DockName(dock) : "the door";
            string what = diff > 0 ? $"{Js.S(diff)} unit{(diff == 1 ? "" : "s")} short of" : $"{Js.S(-diff)} unit{(diff == -1 ? "" : "s")} over";
            Helpers.Record(
                ctx,
                NotificationSeverity.info,
                $"Goods in: {p.id} {(diff > 0 ? "short" : "over")}",
                $"{checker.name} counted {pr.name} on {p.id} at {door}: {what} the advice note{(sh != null ? $" from {sh.origin}" : "")}. Noted on the delivery note, so the records are right and the supplier makes it good.",
                new EntityRef(EntityKind.pallet, p.id));
        }

        // -------------------------------------------------------------------------------------------------------------
        // The sort scan: returns graded, and shorts the door did not count noted
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// A difference the sort scan finds on this pallet is its delivery's short or over against the advice note: goods
        /// still on their inbound delivery, not a customer return, not a pallet an inventory mismatch flagged. Sorted notes
        /// it on the delivery note for the supplier to make good, as Received does at the door, so it is no stock lost at
        /// the site (StaffSystem.FinishSort keeps it out of the day's shrinkage, which the auditors read).
        /// </summary>
        public static bool SupplierVariance(GameState s, Pallet p)
        {
            if (s.tutorial.active || !Goods(p) || p.returns == true || p.flagged == true) return false;
            var sh = !string.IsNullOrEmpty(p.shipmentId) ? s.shipments[p.shipmentId] : null;
            return sh?.type == ShipmentType.inbound;
        }

        /// <summary>How long the sort scan of this pallet takes against a plain scan: a customer return is graded item by item.</summary>
        public static double ScanFactor(Pallet p) => p?.returns == true ? RETURNS.gradeFactor : 1;

        /// <summary>
        /// A sorter has scanned a pallet in the sorting area (StaffSystem.FinishSort, after its records were put right by
        /// `diff` units): a delivery's short or over is noted against its supplier, and a customer return is graded (the
        /// unsellable units go to the client's disposal, the rest back into stock) and its grading billed to the client.
        /// </summary>
        public static void Sorted(SimContext ctx, Pallet p, double diff)
        {
            var s = ctx.s;
            if (s.tutorial.active || !Goods(p)) return;
            var sh = !string.IsNullOrEmpty(p.shipmentId) ? s.shipments[p.shipmentId] : null;
            if (sh?.type != ShipmentType.inbound) sh = null;
            p.uncheckedAt = null;
            var st = Of(s);
            if (diff != 0 && p.returns != true)
            {
                st.today.noted++;
                if (sh != null) sh.osd = (sh.osd ?? 0) + (int)JsMath.Round(diff);
            }
            if (p.returns != true) return;
            p.returns = null;
            double share = RETURNS.scrapMin + Business.Roll(s.seed, "scrap:" + p.id) * (RETURNS.scrapMax - RETURNS.scrapMin);
            double scrap = Math.Min(p.units - 1, Math.Max(0, JsMath.Round(p.units * share)));
            p.units -= scrap;
            p.recordedUnits = p.units;
            st.today.returns++;
            st.today.scrapped += scrap;
            string client = sh != null ? BusinessSystem.ClientOf(s, sh) : ClientOfSku(s, p.sku);
            var def = p.loc is PalletInSlot ps ? ctx.L.slots[ps.slotId] : null;
            Helpers.Earn(ctx, RETURNS.fee, $"Returns graded {p.id}", def != null ? new Vec2(def.x, def.z) : (Vec2?)null, "", client, BizLine.otherRevenue, 1);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Cycle counts
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>When a rack pallet's records were last confirmed: its last count, or when it was put away.</summary>
        public static double ConfirmedAt(Pallet p) => Math.Max(p.receivedAt, p.countedAt ?? double.NegativeInfinity);

        /// <summary>A pallet of goods the system may count now: standing still in a rack (or a hub's holding row), not picked for an order.</summary>
        static bool Countable(GameState s, Layout.SiteLayout L, Pallet p) =>
            p.loc is PalletInSlot ps && string.IsNullOrEmpty(p.taskId) && string.IsNullOrEmpty(p.shipmentId) && L.slots[ps.slotId]?.kind == SlotKind.rack && Goods(p);

        /// <summary>
        /// Book the next cycle count when the floor is quiet: no job waiting and a forklift free, at most COUNT.perHour an
        /// hour and one at a time; the pallet most overdue for its class (A, B, C: COUNT.dueHours), in a
        /// hub's holding rows or a rack building's racks alike, goods only (cages of mail and parcels are scanned at the
        /// sort). None while the guided shift runs.
        /// </summary>
        public static void BookCount(SimContext ctx)
        {
            var s = ctx.s;
            var L = ctx.L;
            if (s.tutorial.active) return;
            // a variance on record is recounted at once, counts switched on or off (Recount)
            Recounts(ctx);
            if (!CountsOn(s)) return;
            var st = s.stock;
            if (st?.countTask != null)
            {
                if (s.tasks[st.countTask] != null) return;
                st.countTask = null;
            }
            int hour = Helpers.GameHourOf(s.time);
            if (st != null && st.countHour == hour && st.countsInHour >= COUNT.perHour) return;
            // quiet: a forklift stands free that no job waiting for one would take (as a rest break's quiet moment is judged)
            int pending = 0, free = 0;
            foreach (var t in s.tasks.ValuesInPlace) if (t.status == TaskStatus.pending && !t.manual && string.IsNullOrEmpty(t.forkliftId)) pending++;
            foreach (var f in s.forklifts.ValuesInPlace) if (TaskSystem.ForkliftAvailable(s, f)) free++;
            if (free <= pending) return;
            Dictionary<string, DemandClass> classes = null;
            Pallet best = null;
            double bestLate = 1;
            foreach (var p in s.pallets.ValuesInPlace)
            {
                if (!Countable(s, L, p)) continue;
                double age = s.time - ConfirmedAt(p);
                if (age < COUNT.dueHours[0] * HOUR) continue;
                classes ??= SlottingSystem.DemandClasses(s);
                int c = classes.TryGetValue(p.sku, out var dc) ? (int)dc : (int)DemandClass.C;
                double late = age / (COUNT.dueHours[c] * HOUR);
                if (late >= bestLate && (best == null || late > bestLate))
                {
                    bestLate = late;
                    best = p;
                }
            }
            if (best == null) return;
            st = Of(s);
            string slot = ((PalletInSlot)best.loc).slotId;
            var task = Factories.CreateTask(s, TaskType.recount, new EndpointSlot(slot), new EndpointSlot(slot), new TaskOpts { palletId = best.id, priority = COUNT.priority });
            st.countTask = task.id;
            if (st.countHour != hour)
            {
                st.countHour = hour;
                st.countsInHour = 0;
            }
            st.countsInHour++;
        }

        /// <summary>
        /// The pallets with a variance on record (the inventory mismatch card, answered or lapsed) get a recount at once
        /// (COUNT.flaggedPriority), which also keeps them from being allocated to an order meanwhile. One the player had
        /// written off (its records right again) needs none; one on the move or picked for an order is left (it goes as it is).
        /// </summary>
        static void Recounts(SimContext ctx)
        {
            var s = ctx.s;
            var L = ctx.L;
            foreach (var p in s.pallets.ValuesInPlace)
            {
                if (p.flagged != true || !string.IsNullOrEmpty(p.taskId)) continue;
                if (p.recordedUnits == p.units)
                {
                    p.flagged = null;
                    continue;
                }
                if (!(p.loc is PalletInSlot ps) || L.slots[ps.slotId]?.kind != SlotKind.rack || !string.IsNullOrEmpty(p.shipmentId)) continue;
                // not while its card is still up for an answer
                if (s.events.Any(e => !e.resolved && e.data.palletId == p.id)) continue;
                Factories.CreateTask(s, TaskType.recount, new EndpointSlot(ps.slotId), new EndpointSlot(ps.slotId), new TaskOpts { palletId = p.id, priority = COUNT.flaggedPriority });
            }
        }

        /// <summary>Is this job the system's cycle count (not a recount the player paid for)?</summary>
        public static bool IsCycleCount(GameState s, Task task) => task != null && s.stock?.countTask == task.id;

        /// <summary>
        /// A count is done (ForkliftSystem.DoScan, after the records were put right by `diff` units: + were missing, − were
        /// found). True for a cycle count, whose result goes quietly into the bell; a paid recount says its own.
        /// </summary>
        public static bool Counted(SimContext ctx, Task task, Pallet p, double diff)
        {
            var s = ctx.s;
            p.countedAt = s.time;
            // the system's own recount of a variance on record is told as a cycle count is
            bool flagged = p.flagged == true && task?.priority == COUNT.flaggedPriority;
            p.flagged = null;
            string uncheckedAt = p.uncheckedAt;
            p.uncheckedAt = null;
            if (diff != 0) Lost(s, p, diff);
            if (!IsCycleCount(s, task) && !flagged) return false;
            var st = Of(s);
            // (the job stays the count in hand until its forklift has backed out: BookCount books the next after it)
            st.today.counts++;
            if (diff == 0) return true;
            st.today.found++;
            st.today.units += diff;
            var pr = Products.Product(p.sku);
            var dock = !string.IsNullOrEmpty(uncheckedAt) ? s.docks[uncheckedAt] : null;
            string where = p.loc is PalletInSlot ps ? ctx.L.slots[ps.slotId]?.label : null;
            string cause = dock != null ? $" It was signed for unchecked at {Layout.Site.DockName(dock)}, with nobody counting at the door." : "";
            Helpers.Record(
                ctx,
                diff > 0 ? NotificationSeverity.warning : NotificationSeverity.info,
                $"Cycle count: {p.id} {(diff > 0 ? $"{Js.S(diff)} short" : $"{Js.S(-diff)} over")}",
                $"{pr.name}{(where != null ? $" at {where}" : "")}: the records said {Js.S(p.units + diff)} units, the count found {Js.S(p.units)}. Records corrected before an order could go out short.{cause}",
                new EntityRef(EntityKind.pallet, p.id));
            return true;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Shipping short
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>A pallet goes onto an order's truck (ForkliftSystem.DoDrop): short of its records, the customer will find it so.</summary>
        public static void Loaded(GameState s, Shipment sh, Pallet p)
        {
            if (sh == null || p == null || s.tutorial.active) return;
            double diff = p.recordedUnits - p.units;
            if (diff <= 0) return;
            sh.unitsShort = (sh.unitsShort ?? 0) + (int)JsMath.Round(diff);
            sh.palletsShort = (sh.palletsShort ?? 0) + 1;
            sh.shortValue = (sh.shortValue ?? 0) + diff * Products.Product(p.sku).unitValue;
        }

        /// <summary>The order went out short of its records: it is no perfect order.</summary>
        public static bool ShippedShort(Shipment sh) => sh.unitsShort > 0;

        /// <summary>
        /// What a delivery short of its records brings (ShipmentSystem, as damage claims do): the customer's claim for the
        /// missing units at their value plus a fee a pallet, and a little reputation. 0 for one in full.
        /// </summary>
        public static double ShortClaims(SimContext ctx, Shipment sh)
        {
            if (!ShippedShort(sh)) return 0;
            var s = ctx.s;
            int pallets = sh.palletsShort ?? 1;
            Helpers.AdjustReputation(s, SHORT_SHIP.reputation * pallets, ReputationCause.@short);
            if (!s.tutorial.active) Of(s).today.shortShipped += pallets;
            return JsMath.Round(((sh.shortValue ?? 0) + SHORT_SHIP.feePerPallet * pallets) * DIFFICULTY.Of(s.progress).penalties);
        }

        /// <summary>What a delivery's notice adds for the units it was short: ", 6 units short of the records".</summary>
        public static string ShortNote(Shipment sh) => ShippedShort(sh) ? $", {Js.S(sh.unitsShort.Value)} unit{(sh.unitsShort == 1 ? "" : "s")} short of the records" : "";

        // -------------------------------------------------------------------------------------------------------------
        // Accuracy
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Stock record accuracy by location (WERC's count accuracy by location): the share of the rack pallets whose records
        /// match what is on them, and how many there are (null with none). Goods only: cages of mail and parcels are scanned.
        /// </summary>
        public static (double? share, int pallets, int wrong) Accuracy(GameState s, Layout.SiteLayout L)
        {
            int n = 0, wrong = 0;
            foreach (var p in s.pallets.ValuesInPlace)
            {
                if (!(p.loc is PalletInSlot ps) || L.slots[ps.slotId]?.kind != SlotKind.rack || !Goods(p)) continue;
                n++;
                if (p.recordedUnits != p.units) wrong++;
            }
            return (n > 0 ? (double)(n - wrong) / n : (double?)null, n, wrong);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The day and the books
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>The site's day closes (EconomySystem): today's stock control into the day's record, and a fresh day.</summary>
        public static void DayClosed(GameState s, DayRecord rec)
        {
            var st = s.stock;
            if (st == null) return;
            var t = st.today;
            if (t.received + t.counts + t.shortShipped + t.strikes + t.damaged + t.returns > 0) rec.stock = t;
            st.today = new StockDay();
        }

        /// <summary>The real books: this month's stock for a client at this site (a new month starts afresh once settled).</summary>
        public static ClientStock ClientStockOf(GameState s, string client)
        {
            var st = Of(s);
            int month = League.MonthOf(s.day);
            if (st.lossMonth == null) st.lossMonth = month;
            var all = st.losses ??= new Dictionary<string, ClientStock>();
            if (!all.TryGetValue(client, out var cs)) all[client] = cs = new ClientStock();
            return cs;
        }

        /// <summary>Units put right at a count (+ missing, − found), at their value, against the client's allowance (the real books).</summary>
        static void Lost(GameState s, Pallet p, double diff)
        {
            if (!Business.On(s) || s.tutorial.active) return;
            ClientStockOf(s, ClientOfSku(s, p.sku)).lost += diff * Products.Product(p.sku).unitValue;
        }
    }
}
