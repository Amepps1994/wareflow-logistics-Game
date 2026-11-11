using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Contracts;
using static WareFlow.Sim.Config.Vehicles;
using static WareFlow.Sim.Data.Carriers;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Back orders (round 7, Config.BACK_ORDER). A client that has them on (its card on the Contracts tab) has an order that
    /// leaves short followed by a new order for what it went without: when the short order's truck leaves the site
    /// (TruckSystem.LeaveSite), every pallet of each line not aboard becomes a line of a back order for the same customer and
    /// destination, booked on a second truck of its carrier BACK_ORDER.soonestMinutes after, or once the missing stock is
    /// due in and BACK_ORDER.afterStockMinutes more (at the latest BACK_ORDER.latestMinutes), for BACK_ORDER.fee. It pays the
    /// same per pallet as the order it follows. A back order is never itself followed by one. Nothing here draws from the
    /// game's random stream: the truck's details are hashed from the seed and the order's id.
    /// </summary>
    public static class BackOrders
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>Does this client have its short orders followed by back orders?</summary>
        public static bool On(Contract c) => c?.backOrders == true;

        /// <summary>The contract an order belongs to, active or past.</summary>
        static Contract ContractOf(GameState s, Shipment sh) =>
            string.IsNullOrEmpty(sh.contractId) ? null : s.contracts.active[sh.contractId] ?? s.contracts.past.FindFirst(k => k.id == sh.contractId);

        /// <summary>
        /// The pallets of each line an order left without: its lines less what is aboard the truck that takes it (lines with
        /// none missing left out).
        /// </summary>
        public static List<ShipmentLine> Missing(GameState s, Shipment sh, Truck t)
        {
            var aboard = new Dictionary<string, int>();
            if (t != null)
                foreach (var pid in t.cargo)
                {
                    var p = s.pallets[pid];
                    if (p != null) aboard[p.sku] = (aboard.TryGetValue(p.sku, out var n) ? n : 0) + 1;
                }
            var o = new List<ShipmentLine>();
            foreach (var l in sh.lines)
            {
                int on = aboard.TryGetValue(l.sku, out var n) ? n : 0;
                int used = Math.Min(on, l.pallets);
                if (on > 0) aboard[l.sku] = on - used;
                if (l.pallets - used > 0) o.Add(new ShipmentLine(l.sku, l.pallets - used));
            }
            return o;
        }

        /// <summary>A number in [0, 1) hashed from the seed, the order and a salt: the same each time.</summary>
        static double Roll(GameState s, string id, int salt)
        {
            unchecked
            {
                int h = s.seed ^ (salt * (int)0x9e3779b1u);
                foreach (char ch in id ?? "") h = h * 31 + ch;
                return WarningSystem.Roll(h, 7, salt);
            }
        }

        /// <summary>
        /// The short order `sh` is leaving on `t`: if its client has back orders on, book the rest as a back order (and pay
        /// for the second truck), unless it is itself one, a collection, or the fee would pass the credit line.
        /// </summary>
        public static void OnDeparture(SimContext ctx, Shipment sh, Truck t)
        {
            var s = ctx.s;
            if (sh == null || sh.type != ShipmentType.outbound || sh.collection || sh.backOrderOf != null || sh.backOrder != null) return;
            if (sh.loaded >= sh.totalPallets) return;
            var c = ContractOf(s, sh);
            if (!On(c)) return;
            var lines = Missing(s, sh, t);
            if (lines.Count == 0) return;
            string credit = Blockers.CreditBlocker(s, BACK_ORDER.fee);
            if (credit != null)
            {
                Helpers.Notify(ctx, NotificationSeverity.warning, $"No back order for {sh.id}", $"{c.client} has back orders, but the second truck could not be paid for: {credit}", new EntityRef(EntityKind.shipment, sh.id));
                return;
            }
            var back = Book(ctx, sh, c, lines);
            Helpers.Spend(ctx, BACK_ORDER.fee, $"Back order {back.id}: second truck", LedgerKind.fee);
            ShipmentSystem.ReleaseOutbound(ctx, back);
            int total = back.totalPallets;
            var stock = StockDue(s, lines);
            string when = stock != null ? $"once {stock.id} has brought the stock" : "at the soonest: nothing booked brings the stock yet, so reorder it";
            Helpers.Notify(ctx, NotificationSeverity.info, $"{sh.id} back-ordered",
                $"{Format.Plural(total, "pallet")} follow on {back.id}, booked for {Format.ClockString(back.eta)} {when}, due at {back.destination} by {Format.ClockString(back.deadline)}. Second truck {Format.FmtMoney(BACK_ORDER.fee)}.",
                new EntityRef(EntityKind.shipment, back.id), false);
        }

        /// <summary>Of the deliveries booked to bring the missing products, the one due last (the stock is all in after it), if any is.</summary>
        static Shipment StockDue(GameState s, List<ShipmentLine> lines)
        {
            Shipment best = null;
            foreach (var l in lines)
            {
                var due = Helpers.InboundFor(s, l.sku);
                if (due != null && (best == null || due.eta > best.eta)) best = due;
            }
            return best;
        }

        /// <summary>Book the back order of `sh` for `lines`: the shipment and its truck, with the game's random stream left as it was.</summary>
        static Shipment Book(SimContext ctx, Shipment sh, Contract c, List<ShipmentLine> lines)
        {
            var s = ctx.s;
            int saved = s.rng;
            int total = 0;
            foreach (var l in lines) total += l.pallets;
            // when: once the stock is in (the latest delivery bringing any of it), never sooner than the soonest, at the latest the latest
            double soonest = s.time + BACK_ORDER.soonestMinutes * MIN;
            var stock = StockDue(s, lines);
            double eta = Math.Max(soonest, stock != null ? Math.Max(stock.eta, s.time) + BACK_ORDER.afterStockMinutes * MIN : soonest);
            eta = Math.Min(eta, s.time + BACK_ORDER.latestMinutes * MIN);
            var b = c != null ? ScheduleSystem.ContractBooking(c) : null;
            var kinds = b?.truckKinds != null && b.truckKinds.Count > 0 ? b.truckKinds : new List<TruckKind> { s.trucks[sh.truckId]?.kind ?? TruckKind.box };
            // the smallest of the client's trucks it fits on
            TruckKind kind = kinds[0];
            foreach (var k in kinds) if (TRUCK_SPECS[k].capacity[1] >= total && (TRUCK_SPECS[kind].capacity[1] < total || TRUCK_SPECS[k].capacity[1] < TRUCK_SPECS[kind].capacity[1])) kind = k;
            double window = (b?.loadWindow ?? STANDARD.loadWindow) + ScheduleSystem.LoadAllowance(total);
            double deadline = eta + Format.SimSecondsFromGameMinutes(window) + sh.transitTime + DockLock.BookedIn + DockLock.BookedOut;
            double share = sh.totalPallets > 0 ? (double)total / sh.totalPallets : 1;
            double revenue = JsMath.Round(sh.revenue * share);
            var back = Factories.CreateShipment(s, new ShipmentInit
            {
                type = ShipmentType.outbound,
                carrierId = sh.carrierId,
                customer = sh.customer,
                origin = s.siteName,
                destination = sh.destination,
                lines = lines,
                eta = eta,
                deadline = deadline,
                priority = Priority.standard,
                revenue = revenue,
                penalty = JsMath.Round(revenue * ECONOMY.latePenaltyShare * DIFFICULTY.Of(s.progress).penalties),
                transitTime = sh.transitTime,
            });
            back.contractId = sh.contractId;
            back.backOrderOf = sh.id;
            sh.backOrder = back.id;
            int side = Roll(s, back.id, 1) < 0.5 ? -1 : 1;
            var t = Factories.CreateTruck(s, new TruckInit
            {
                carrierId = sh.carrierId,
                driver = DRIVERS[(int)Math.Floor(Roll(s, back.id, 2) * DRIVERS.Length)],
                plate = Plate(s, back.id),
                kind = kind,
                direction = TruckDirection.outbound,
                shipmentId = back.id,
                origin = s.siteName,
                destination = sh.destination,
                eta = eta,
                spawnAt = Math.Max(s.time, eta - (side < 0 ? ScheduleSystem.ROAD_TRAVEL_west : ScheduleSystem.ROAD_TRAVEL_east)),
                deadline = deadline,
                fromSide = side,
                exitSide = Roll(s, back.id, 3) < 0.5 ? -1 : 1,
                pts = new List<Vec2> { new Vec2(0, 0) },
            });
            t.capacity = Math.Max(TRUCK_SPECS[kind].capacity[1], total);
            t.condition = 70 + Math.Floor(Roll(s, back.id, 4) * 30);
            t.livery = Roll(s, back.id, 5);
            back.truckId = t.id;
            // the ids moved on; the game's own draws are as they were
            s.rng = saved;
            return back;
        }

        static string Plate(GameState s, string id)
        {
            const string L = "ABCDEFGHJKLMNPRSTUVWXYZ";
            char C(int salt) => L[(int)Math.Floor(Roll(s, id, salt) * L.Length)];
            return $"{C(11)}{C(12)}{C(13)}-{1000 + (int)Math.Floor(Roll(s, id, 14) * 9000)}";
        }

        /// <summary>The share of a short order's reputation loss it costs (BACK_ORDER.partialShare once a back order follows it).</summary>
        public static double PartialShare(Shipment sh) => sh.backOrder != null ? BACK_ORDER.partialShare : 1;

        /// <summary>Does the client's service level judge this order on its time alone (a back order follows it)?</summary>
        public static bool JudgedOnTime(Shipment sh) => sh.backOrder != null;

        /// <summary>Turn a client's back orders on or off. Returns why not, or null.</summary>
        public static string Set(GameState s, string contractId, bool on)
        {
            var c = s.contracts.active[contractId];
            if (c == null || c.status != ContractStatus.active) return "No such client under contract here.";
            c.backOrders = on ? true : (bool?)null;
            return null;
        }
    }
}
