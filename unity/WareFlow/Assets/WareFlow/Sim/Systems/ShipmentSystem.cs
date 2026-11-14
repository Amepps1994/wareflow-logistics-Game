using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Levels;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// ShipmentSystem (the original `systems/shipmentSystem.ts`): outbound order release (allocation + pick tasks),
    /// status progression driven by what trucks and forklifts physically did, delivery, revenue, penalties and the
    /// on-time record.
    /// </summary>
    public static class ShipmentSystem
    {
        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            bool slow = s.tick % 30 == 0;
            foreach (var sh in s.shipments.Values)
            {
                if (sh.type != ShipmentType.outbound) continue;
                if (!sh.released && sh.status == ShipmentStatus.orderConfirmed) ReleaseOutbound(ctx, sh);
                if (slow && sh.released && sh.@short > 0 && (sh.status == ShipmentStatus.orderConfirmed || sh.status == ShipmentStatus.picked || sh.status == ShipmentStatus.loading))
                    Allocate(ctx, sh);
                if ((sh.status == ShipmentStatus.orderConfirmed || sh.status == ShipmentStatus.loading) && sh.@short == 0 && sh.picked >= sh.totalPallets && sh.steps.picked == null)
                {
                    sh.steps.picked = s.time;
                    if (sh.status == ShipmentStatus.orderConfirmed) sh.status = ShipmentStatus.picked;
                }
                if (sh.status == ShipmentStatus.inTransit)
                {
                    if (slow) ReleaseLeftovers(ctx, sh);
                    if (s.time >= sh.deliverAt) DeliverOutbound(ctx, sh);
                }
            }
            if (slow) Prune(ctx);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Outbound release & allocation
        // -------------------------------------------------------------------------------------------------------------

        public static string ChoosePlannedDock(SimContext ctx, Shipment sh)
        {
            var s = ctx.s;
            // never a conveyor dock (its lane is the conveyor's) or one being fitted with one
            var docks = s.docks.Values.Filter(d => d.mode != DockMode.inbound && d.conveyor == null);
            var pool = docks.Count > 0 ? docks : s.docks.Values.Filter(d => d.conveyor == null);
            var best = pool[0];
            double bestScore = double.PositiveInfinity;
            foreach (var d in pool)
            {
                int planned = s.shipments.CountWhere(o => o.plannedDock == d.id && o.type == ShipmentType.outbound && (o.status == ShipmentStatus.orderConfirmed || o.status == ShipmentStatus.picked));
                double busy = !string.IsNullOrEmpty(d.truckId) ? 0.6 : 0;
                double offline = d.status == DockStatus.offline ? 5 : 0;
                // (round 7: an express door stages the hot loads: ExpressDoor)
                double score = planned + busy + offline + d.number * 0.01 + ExpressDoor.PlanScore(d, sh);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = d;
                }
            }
            return best.id;
        }

        /// <summary>Order processing: the order is checked, given its door and its stock allocated (the picks follow).</summary>
        public static void ReleaseOutbound(SimContext ctx, Shipment sh)
        {
            sh.released = true;
            sh.steps.processed ??= ctx.s.time;
            if (string.IsNullOrEmpty(sh.plannedDock)) sh.plannedDock = ChoosePlannedDock(ctx, sh);
            Allocate(ctx, sh);
        }

        /// <summary>Reserve stored pallets for the order and create pick tasks; count shortages.</summary>
        public static void Allocate(SimContext ctx, Shipment sh)
        {
            var s = ctx.s;
            var L = ctx.L;
            int @short = 0;
            var truck = !string.IsNullOrEmpty(sh.truckId) ? s.trucks[sh.truckId] : null;
            double planned = !string.IsNullOrEmpty(sh.plannedDock) ? DockX(sh.plannedDock) : 0;
            foreach (var line in sh.lines)
            {
                int have = sh.palletIds.Count(id => s.pallets[id]?.sku == line.sku);
                int need = line.pallets - have;
                if (need <= 0) continue;
                var candidates = s.pallets.Values.Filter(p =>
                    p.sku == line.sku && string.IsNullOrEmpty(p.shipmentId) && string.IsNullOrEmpty(p.taskId) && p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack);
                // planned (operations software, or logistics coordinators): the stock nearest the order's door, low levels first
                if (ctx.mods.planned)
                {
                    double Cost(Pallet p) => p.loc is PalletInSlot ps ? Math.Abs(L.slots[ps.slotId].x - planned) + L.slots[ps.slotId].level * 4 : 0;
                    candidates.StableSort((a, b) => Cost(a) - Cost(b));
                }
                else candidates.StableSort((a, b) => a.receivedAt - b.receivedAt);
                foreach (var p in candidates)
                {
                    if (need <= 0) break;
                    if (!(p.loc is PalletInSlot ps)) continue;
                    p.shipmentId = sh.id;
                    sh.palletIds.Add(p.id);
                    Factories.CreateTask(s, TaskType.pick, new EndpointSlot(ps.slotId), new EndpointOutbound(sh.id), new TaskOpts
                    {
                        palletId = p.id,
                        shipmentId = sh.id,
                        truckId = sh.truckId,
                        priority = TaskSystem.TaskPriority(s, TaskType.pick, truck, sh),
                    });
                    need--;
                }
                @short += Math.Max(0, need);
            }
            int wasShort = sh.@short;
            sh.@short = @short;
            // replenishment: every pallet of the order found in stock (at once, or once deliveries have brought it in)
            if (@short == 0) sh.steps.replenished ??= s.time;
            if (@short > 0 && wasShort == 0)
            {
                var parts = new List<string>();
                foreach (var l in sh.lines)
                {
                    int have = sh.palletIds.Count(id => s.pallets[id]?.sku == l.sku);
                    if (have < l.pallets) parts.Add($"{l.pallets - have} × {Products.Product(l.sku).name}");
                }
                string missing = string.Join(", ", parts);
                Helpers.Notify(ctx, NotificationSeverity.warning, $"{sh.id} is short of stock", $"Missing {missing}. Reorder or wait for inbound deliveries.", new EntityRef(EntityKind.shipment, sh.id));
            }
            else if (@short == 0 && wasShort > 0)
            {
                Helpers.Record(ctx, NotificationSeverity.success, $"{sh.id} fully allocated", "Stock arrived; picking can finish.", new EntityRef(EntityKind.shipment, sh.id));
            }
        }

        /// <summary>After a part-loaded departure, return any allocated pallets left behind to stock.</summary>
        static void ReleaseLeftovers(SimContext ctx, Shipment sh)
        {
            var s = ctx.s;
            foreach (var pid in sh.palletIds)
            {
                var p = s.pallets[pid];
                if (p == null || p.loc is PalletOnTruck) continue;
                if (p.shipmentId == sh.id)
                {
                    p.shipmentId = null;
                    if (!string.IsNullOrEmpty(p.taskId))
                    {
                        var task = s.tasks[p.taskId];
                        if (task != null && task.status == TaskStatus.pending) TaskSystem.CancelTask(s, task);
                    }
                }
            }
            foreach (var task in s.tasks.Values)
            {
                if (task.shipmentId == sh.id && task.status == TaskStatus.pending) TaskSystem.CancelTask(s, task);
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Completion
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>The XP a finished shipment earns: per pallet delivered, a quarter as much when late, half again for a rush order.</summary>
        public static double ShipmentXp(Shipment sh, bool onTime, double fraction) =>
            JsMath.Round(sh.totalPallets * fraction * (onTime ? XP_PER_PALLET.onTime : XP_PER_PALLET.late) * (sh.priority == Priority.rush ? XP_PER_PALLET.rushMult : 1));

        /// <summary>What follows the +$ that floats up from a finished shipment: the XP it earned.</summary>
        static string XpNote(double xp) => xp > 0 ? $" · +{Format.FmtInt(xp)} XP" : "";

        /// <summary>
        /// Book a finished shipment. The on-time record and the client's service level count it only when it was on time
        /// AND in full; reputation and XP follow the time, with the partial penalty for whatever was missing.
        /// </summary>
        static void RecordOutcome(SimContext ctx, Shipment sh, bool onTime, double fraction)
        {
            var s = ctx.s;
            var m = s.metrics;
            bool inFull = fraction >= 0.999;
            m.onTimeWindow.Add(onTime && inFull);
            if (m.onTimeWindow.Count > ON_TIME_WINDOW) m.onTimeWindow.RemoveAt(0);
            m.completedToday++;
            // a perfect order: on time, in full and undamaged
            // (an order whose time was moved with its customer, Promises, met the new time, not the first: no perfect order)
            if (onTime && inFull && sh.damagedShipped == 0 && !StockSystem.ShippedShort(sh) && sh.agreed == null) m.perfectToday = (m.perfectToday ?? 0) + 1;
            if (!onTime)
            {
                m.lateToday++;
                var cause = DelaySystem.MainDelay(sh);
                if (cause != null)
                {
                    var by = m.lateByCause ??= new Dictionary<DelayCause, int>();
                    by[cause.Value] = by.Get(cause.Value) + 1;
                }
            }
            // the achievements' tally: shipments on time by night and in the weather
            if (onTime)
            {
                var tally = s.progress.tally ??= Achievements.EmptyTally();
                double h = Format.HourOf(s.time);
                if (h >= 22 || h < 6) tally.night++;
                Achievements.TallyWeather(tally, WeatherSystem.CurrentWeather(s).kind);
            }
            // gains shrink towards the top, so reputation tracks the service instead of filling up; a loss grows with how late
            // it was (a few minutes late costs a third of an hour late)
            Helpers.AdjustReputation(s, onTime ? OnTimeReputation(s.reputation) * ResearchSystem.OnTimeReputationFactor(s) * Promises.OnTimeReputationShare(sh) : LateReputation(Format.GameMinutes(s.time - sh.deadline)) * ResearchSystem.LateReputationFactor(s), onTime ? ReputationCause.onTime : ReputationCause.late);
            // (half as much when the rest follows as a back order: BackOrders)
            if (!inFull) Helpers.AdjustReputation(s, REPUTATION.partial * (1 - fraction) * BackOrders.PartialShare(sh), ReputationCause.@short);
            double xp = ShipmentXp(sh, onTime, fraction);
            s.progress.xp += xp;
            m.xpToday = (m.xpToday ?? 0) + xp;
            s.progress.shipmentsCompleted++;
            // (an order a back order follows is judged on its time alone: the rest is on its way)
            ContractSystem.RecordContractOutcome(ctx, sh, onTime && (inFull || BackOrders.JudgedOnTime(sh)));
        }

        /// <summary>The delay that cost a late shipment the most time, when it is worth naming in a notice; null otherwise.</summary>
        static DelayCause? NamedDelay(Shipment sh)
        {
            var cause = DelaySystem.MainDelay(sh);
            if (cause == null) return null;
            return JsMath.Round(Format.GameMinutes(sh.delays.Get(cause.Value))) >= Delays.DELAY_NOTICE_MIN ? cause : null;
        }

        /// <summary>", lost 31 min waiting for a free dock" for a late notice, or "" when no delay stands out.</summary>
        public static string LateReason(Shipment sh)
        {
            var cause = NamedDelay(sh);
            if (cause == null) return "";
            return $", lost {Js.S(JsMath.Round(Format.GameMinutes(sh.delays.Get(cause.Value))))} min {Delays.DELAY[cause.Value].doing}";
        }

        /// <summary>The tab that deals with the delay a late notice names: Upgrades when an upgrade addresses it, Staff when crewing does.</summary>
        public static NotificationLink? LateLink(Shipment sh)
        {
            var cause = NamedDelay(sh);
            if (cause == null) return null;
            var def = Delays.DELAY[cause.Value];
            return def.upgrade != null ? NotificationLink.upgrades : def.staff ? NotificationLink.staff : (NotificationLink?)null;
        }

        /// <summary>Inbound shipments are delivered when the last pallet is off the truck.</summary>
        public static void DeliverInbound(SimContext ctx, Shipment sh, Truck t)
        {
            var s = ctx.s;
            if (sh.status == ShipmentStatus.delivered) return;
            sh.status = ShipmentStatus.delivered;
            sh.steps.delivered = s.time;
            // round 8: pallets back from the overflow store: no pay, no record (OverflowStore)
            if (sh.overflow != null)
            {
                OverflowStore.Unloaded(ctx, sh);
                return;
            }
            double fraction = sh.totalPallets != 0 ? (double)sh.picked / sh.totalPallets : 1;
            bool onTime = s.time <= sh.deadline;
            sh.late = !onTime;
            var c = Helpers.TruckCenter(t);
            double revenue = sh.revenue * fraction;
            if (onTime) revenue *= 1 + ECONOMY.onTimeBonusShare * ResearchSystem.OnTimeBonusFactor(s);
            sh.revenueEarned = JsMath.Round(revenue);
            string client = BusinessSystem.ClientOf(s, sh);
            Helpers.Earn(ctx, sh.revenueEarned, $"Received {sh.id}", c, XpNote(ShipmentXp(sh, onTime, fraction)), client, BizLine.handling, sh.picked);
            if (!onTime)
            {
                sh.penaltyCharged = JsMath.Round(sh.penalty * fraction);
                Helpers.Penalize(ctx, sh.penaltyCharged, $"Late unloading {sh.id}", null, client);
            }
            RecordOutcome(ctx, sh, onTime, fraction);
            double lateBy = JsMath.Round(Format.GameMinutes(s.time - sh.deadline));
            string title = $"{sh.id} delivered";
            var @ref = new EntityRef(EntityKind.shipment, sh.id);
            // what came off: the whole order in its own words (cages of parcels, pallets of goods), or the pallets of a part load
            string what = fraction >= 0.999 ? Products.FreightWords(sh.lines) : Format.Plural(sh.picked, "pallet");
            // on time and in full is routine: in the bell, already read, while the +$ floats up over the truck
            if (onTime && fraction >= 0.999)
            {
                Helpers.Record(ctx, NotificationSeverity.success, title, $"{t.id} unloaded {what} from {sh.origin}. +${Format.FmtInt(sh.revenueEarned)}", @ref);
                return;
            }
            Helpers.Notify(
                ctx,
                onTime ? NotificationSeverity.success : NotificationSeverity.warning,
                title,
                onTime
                    ? $"{t.id} unloaded {what} from {sh.origin}. +${Format.FmtInt(sh.revenueEarned)}"
                    : $"Unloaded {Js.S(lateBy)} min late{LateReason(sh)}. Penalty ${Format.FmtInt(sh.penaltyCharged)}.",
                @ref,
                true,
                onTime ? null : LateLink(sh));
        }

        public static void DeliverOutbound(SimContext ctx, Shipment sh)
        {
            var s = ctx.s;
            if (sh.status == ShipmentStatus.delivered) return;
            sh.status = ShipmentStatus.delivered;
            sh.steps.delivered = s.time;
            if (sh.collection)
            {
                DeliverCollection(ctx, sh);
                return;
            }
            double fraction = sh.totalPallets != 0 ? (double)sh.loaded / sh.totalPallets : 1;
            bool onTime = s.time <= sh.deadline;
            sh.late = !onTime;
            double revenue = sh.revenue * fraction;
            // (no bonus on an order whose time was moved with its customer: Promises)
            if (onTime && Promises.EarnsOnTimeBonus(sh)) revenue *= 1 + ECONOMY.onTimeBonusShare * ResearchSystem.OnTimeBonusFactor(s);
            // the shipping documents and tracking the logistics coordinators sent with it: the customer pays a little more
            double tracking = sh.tracking == true ? OfficeEffects.Of(s).tracking : 0;
            if (tracking > 0 && s.office != null) s.office.trackingToday = (s.office.trackingToday ?? 0) + revenue * tracking;
            revenue *= 1 + tracking;
            sh.revenueEarned = JsMath.Round(revenue);
            var at = new Vec2(LANES.spine.south, LANES.road.z);
            string client = BusinessSystem.ClientOf(s, sh);
            Helpers.Earn(ctx, sh.revenueEarned, $"Delivered {sh.id}", at, XpNote(ShipmentXp(sh, onTime, fraction)), client, BizLine.handling, sh.loaded);
            double penalty = 0;
            if (!onTime) penalty += sh.penalty * fraction;
            double claims = DamageClaims(ctx, sh);
            penalty += claims;
            if (penalty > 0)
            {
                sh.penaltyCharged = JsMath.Round(penalty);
                Helpers.Penalize(ctx, sh.penaltyCharged, onTime ? $"Damage claim {sh.id}" : $"Late delivery {sh.id}", null, client, claims);
            }
            RecordOutcome(ctx, sh, onTime, fraction);
            double lateBy = JsMath.Round(Format.GameMinutes(s.time - sh.deadline));
            bool @short = fraction < 0.999;
            string title = $"{sh.id} delivered to {sh.destination}";
            var @ref = new EntityRef(EntityKind.shipment, sh.id);
            // on time, in full and with no claims is routine (see DeliverInbound)
            if (onTime && !@short && sh.penaltyCharged == 0)
            {
                Helpers.Record(ctx, NotificationSeverity.success, title, $"{sh.loaded}/{sh.totalPallets} pallets on time. +${Format.FmtInt(sh.revenueEarned)}", @ref);
                return;
            }
            Helpers.Notify(
                ctx,
                onTime && !@short ? NotificationSeverity.success : NotificationSeverity.warning,
                title,
                onTime
                    ? $"{sh.loaded}/{sh.totalPallets} pallets on time{(@short ? ", short of the order" : "")}. +${Format.FmtInt(sh.revenueEarned)}{ClaimsNote(sh)}"
                    : $"{Js.S(lateBy)} min late{LateReason(sh)}. Penalty ${Format.FmtInt(sh.penaltyCharged)}.",
                @ref,
                true,
                onTime ? null : LateLink(sh));
        }

        /// <summary>
        /// A client who has gone took its leftover stock: it pays the handling fee for what went (no on-time bonus, and no
        /// deadline to miss), plus claims for damaged pallets like any order. It is no shipment of the site's.
        /// </summary>
        static void DeliverCollection(SimContext ctx, Shipment sh)
        {
            // round 8: a trip to the overflow store: its pallets are there now (OverflowStore)
            if (sh.overflow != null)
            {
                OverflowStore.Delivered(ctx, sh);
                return;
            }
            sh.late = false;
            sh.revenueEarned = JsMath.Round(sh.revenue * (sh.totalPallets != 0 ? (double)sh.loaded / sh.totalPallets : 1));
            string client = BusinessSystem.ClientOf(ctx.s, sh);
            Helpers.Earn(ctx, sh.revenueEarned, $"Collected {sh.id}", new Vec2(LANES.spine.south, LANES.road.z), "", client, BizLine.otherRevenue, sh.loaded);
            sh.penaltyCharged = DamageClaims(ctx, sh);
            Helpers.Penalize(ctx, sh.penaltyCharged, $"Damage claim {sh.id}", null, client, sh.penaltyCharged);
            string names = string.Join(" and ", sh.lines.Map(l => Products.Product(l.sku).name));
            string body = $"{sh.customer} took {Format.Plural(sh.loaded, "pallet")} of {names}. Handling fee +${Format.FmtInt(sh.revenueEarned)}{ClaimsNote(sh)}";
            // routine unless damaged pallets brought claims
            if (sh.penaltyCharged > 0) Helpers.Notify(ctx, NotificationSeverity.info, $"{sh.id} collected", body, new EntityRef(EntityKind.shipment, sh.id), false);
            else Helpers.Record(ctx, NotificationSeverity.info, $"{sh.id} collected", body, new EntityRef(EntityKind.shipment, sh.id));
        }

        /// <summary>What a delivery's notice adds for the damaged pallets it took: the claims they brought.</summary>
        static string ClaimsNote(Shipment sh) =>
            sh.penaltyCharged > 0 ? (sh.damagedShipped > 0 ? $", damage claims −${Format.FmtInt(sh.penaltyCharged)} ({Format.Plural(sh.damagedShipped, "damaged pallet")}{StockSystem.ShortNote(sh)})" : $", claims −${Format.FmtInt(sh.penaltyCharged)}{StockSystem.ShortNote(sh)}") : "";

        /// <summary>Damaged pallets shipped "as is" come back as claims, and cost reputation: what the claims come to.</summary>
        static double DamageClaims(SimContext ctx, Shipment sh)
        {
            if (sh.damagedShipped > 0) Helpers.AdjustReputation(ctx.s, -2 * sh.damagedShipped, ReputationCause.damaged);
            // and pallets short of their records the customer found so (round 5: StockSystem)
            return sh.damagedShipped * 220 * DIFFICULTY.Of(ctx.s.progress).penalties + StockSystem.ShortClaims(ctx, sh);
        }

        static void Prune(SimContext ctx)
        {
            var s = ctx.s;
            var done = s.shipments.Values.Filter(sh => (sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled) && !(!string.IsNullOrEmpty(sh.truckId) && s.trucks[sh.truckId] != null));
            done.StableSort((a, b) => (b.steps.delivered ?? 0) - (a.steps.delivered ?? 0));
            for (int i = 24; i < done.Count; i++) s.shipments.Remove(done[i].id);
        }
    }
}
