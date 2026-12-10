using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Contracts;
using static WareFlow.Sim.Config.Vehicles;
using static WareFlow.Sim.Data.Carriers;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// The overflow store (round 8, Config.OVERFLOW). The player sends free pallets of a product (the Stock tab) to the
    /// outside store: a trip there is an order of the site's own, picked after every client's work (it is a collection: no
    /// deadline, no on-time record, no detention), paid for when it is booked, and the pallets count as in the store once
    /// its truck gets there (ShipmentSystem.DeliverCollection). Calling them back books a delivery from the store that
    /// pays nothing and goes on no record (ShipmentSystem.DeliverInbound), for the same fees. Every pallet in the store pays
    /// rent at midnight. With the automatic call-back on, a product an order is short of comes back by itself when nothing
    /// else is bringing it. A product no client here keeps any more goes back to its owner from the store. Nothing here
    /// draws from the game's random stream; a site that never sends a pallet has no book and nothing changes.
    /// </summary>
    public static class OverflowStore
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>Can a product go to the store: goods kept in the general racks (not mail or parcels, not cold, not hazardous).</summary>
        public static bool Storable(string sku)
        {
            var pr = Products.Product(sku);
            return pr.freight == Freight.goods && (pr.storage == StorageType.general || pr.storage == StorageType.fragile || pr.storage == StorageType.oversize);
        }

        /// <summary>Pallets of a product in the store.</summary>
        public static int Held(GameState s, string sku) => s.overflow != null && s.overflow.held.TryGetValue(sku, out var n) ? n : 0;

        /// <summary>Pallets in the store, every product.</summary>
        public static int HeldTotal(GameState s)
        {
            int n = 0;
            if (s.overflow != null) foreach (var kv in s.overflow.held) n += kv.Value;
            return n;
        }

        /// <summary>A trip to the store still to get there (booked, being picked, at a door or on the road).</summary>
        public static bool Sending(Shipment sh) => sh.overflow == OverflowTrip.send && sh.status != ShipmentStatus.delivered && sh.status != ShipmentStatus.cancelled;

        /// <summary>A call-back still to be unloaded here.</summary>
        public static bool Recalling(Shipment sh) => sh.overflow == OverflowTrip.recall && sh.status != ShipmentStatus.delivered && sh.status != ShipmentStatus.cancelled;

        /// <summary>Pallets on their way to the store (of one product, or all of them).</summary>
        public static int OnTheWay(GameState s, string sku = null)
        {
            int n = 0;
            foreach (var sh in s.shipments.ValuesInPlace)
                if (Sending(sh) && (sku == null || sh.lines.Any(l => l.sku == sku))) n += sh.totalPallets;
            return n;
        }

        /// <summary>Pallets of a product coming back from the store.</summary>
        public static int ComingBack(GameState s, string sku)
        {
            int n = 0;
            foreach (var sh in s.shipments.ValuesInPlace)
                if (Recalling(sh) && sh.lines.Any(l => l.sku == sku)) n += sh.totalPallets - sh.picked;
            return n;
        }

        /// <summary>Free pallets of a product in the racks: in a rack slot, on no order, not being moved.</summary>
        public static int FreeInRacks(GameState s, SiteLayout L, string sku)
        {
            int n = 0;
            foreach (var p in s.pallets.ValuesInPlace)
                if (p.sku == sku && string.IsNullOrEmpty(p.shipmentId) && string.IsNullOrEmpty(p.taskId) && p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack) n++;
            return n;
        }

        /// <summary>What a trip of `pallets` costs, either way: the haulage and the handling.</summary>
        public static double TripFee(int pallets) => OVERFLOW.tripFee + OVERFLOW.perPallet * pallets;

        /// <summary>Why `pallets` of a product could not go to the store now; null when they could.</summary>
        public static string SendRefusal(SimContext ctx, string sku, int pallets) => SendRefusal(ctx.s, ctx.L, sku, pallets);

        public static string SendRefusal(GameState s, SiteLayout L, string sku, int pallets)
        {
            string name = Products.Product(sku).name;
            if (!Storable(sku)) return $"{name} needs racks the store does not have: it takes goods for the general racks only.";
            if (!s.activeSkus.Contains(sku)) return $"No client here keeps {name}.";
            if (pallets < 1) return "Choose how many pallets to send.";
            int free = FreeInRacks(s, L, sku);
            if (free < pallets) return $"Only {Format.Plural(free, "pallet")} of {name} free in the racks.";
            if (s.shipments.Some(sh => Sending(sh) && sh.lines.Any(l => l.sku == sku))) return $"A trip of {name} to the store is already booked.";
            int room = OVERFLOW.capacity - HeldTotal(s) - OnTheWay(s);
            if (room < pallets) return $"The store keeps {OVERFLOW.capacity} pallets for a site: room for {Format.Plural(Math.Max(0, room), "more")}.";
            return Blockers.CreditBlocker(s, TripFee(pallets));
        }

        /// <summary>Send `pallets` free pallets of a product to the store: book the trip and pay for it. Returns why not, or null.</summary>
        public static string Send(SimContext ctx, string sku, int pallets)
        {
            string why = SendRefusal(ctx, sku, pallets);
            if (why != null) return why;
            var s = ctx.s;
            var b = Book(s);
            int saved = s.rng;
            double eta = s.time + OVERFLOW.sendMinutes * MIN;
            var sh = Factories.CreateShipment(s, new ShipmentInit
            {
                type = ShipmentType.outbound,
                carrierId = CarrierFor(s, sku),
                customer = OVERFLOW.store,
                origin = s.siteName,
                destination = OVERFLOW.place,
                lines = new List<ShipmentLine> { new ShipmentLine(sku, pallets) },
                eta = eta,
                deadline = eta + Format.SimSecondsFromGameMinutes(COLLECTION.windowMinutes),
                priority = Priority.standard,
                revenue = 0,
                penalty = 0,
                transitTime = Format.SimSecondsFromGameMinutes(OVERFLOW.transitMinutes),
            });
            sh.collection = true;
            sh.overflow = OverflowTrip.send;
            MakeTruck(s, sh, TruckDirection.outbound, eta, s.siteName, OVERFLOW.place);
            s.rng = saved;
            ShipmentSystem.ReleaseOutbound(ctx, sh);
            Pay(ctx, b, TripFee(pallets), $"Overflow store: {sh.id} out");
            b.sentToday += pallets;
            Helpers.Record(ctx, NotificationSeverity.info, $"{Products.Product(sku).name} to the overflow store",
                $"{sh.id} takes {Format.Plural(pallets, "pallet")} to {OVERFLOW.store}: truck due {Format.ClockString(eta)}, {Format.FmtMoney(TripFee(pallets))}. Rent {Format.FmtMoney(OVERFLOW.perPalletNight)} a pallet a night once there.",
                new EntityRef(EntityKind.shipment, sh.id));
            return null;
        }

        /// <summary>Why `pallets` of a product could not be called back now; null when they could.</summary>
        public static string RecallRefusal(GameState s, string sku, int pallets)
        {
            int held = Held(s, sku);
            string name = Products.Product(sku).name;
            if (held == 0) return $"No {name} in the store.";
            if (pallets < 1 || pallets > held) return $"The store has {Format.Plural(held, "pallet")} of {name}.";
            return Blockers.CreditBlocker(s, TripFee(pallets));
        }

        /// <summary>Call `pallets` of a product back from the store: book the delivery and pay for it. Returns why not, or null.</summary>
        public static string Recall(SimContext ctx, string sku, int pallets, bool auto = false)
        {
            var s = ctx.s;
            string why = RecallRefusal(s, sku, pallets);
            if (why != null) return why;
            var b = Book(s);
            int saved = s.rng;
            double eta = s.time + OVERFLOW.recallMinutes * MIN;
            double deadline = eta + Format.SimSecondsFromGameMinutes(STANDARD.unloadWindow + ScheduleSystem.LoadAllowance(pallets)) + DockLock.BookedIn;
            var sh = Factories.CreateShipment(s, new ShipmentInit
            {
                type = ShipmentType.inbound,
                carrierId = CarrierFor(s, sku),
                customer = OVERFLOW.store,
                origin = OVERFLOW.store,
                destination = s.siteName,
                lines = new List<ShipmentLine> { new ShipmentLine(sku, pallets) },
                eta = eta,
                deadline = deadline,
                priority = Priority.standard,
                revenue = 0,
                penalty = 0,
                transitTime = 0,
            });
            sh.overflow = OverflowTrip.recall;
            sh.steps.recorded = s.time;
            sh.steps.transit = s.time;
            var t = MakeTruck(s, sh, TruckDirection.inbound, eta, OVERFLOW.store, s.siteName);
            var made = new List<Pallet>();
            for (int i = 0; i < pallets; i++)
            {
                var p = Factories.CreatePallet(s, sku, new PalletOnTruck(t.id));
                p.shipmentId = sh.id;
                t.cargo.Add(p.id);
                sh.palletIds.Add(p.id);
                made.Add(p);
            }
            t.capacity = Math.Max(t.capacity, t.cargo.Count);
            s.rng = saved;
            foreach (var p in made) p.variant = Roll(s, p.id, 6);
            b.held[sku] = Held(s, sku) - pallets;
            if (b.held[sku] <= 0) b.held.Remove(sku);
            Pay(ctx, b, TripFee(pallets), $"Overflow store: {sh.id} back");
            b.recalledToday += pallets;
            Helpers.Record(ctx, NotificationSeverity.info, $"{Products.Product(sku).name} called back{(auto ? " for an order" : "")}",
                $"{sh.id} brings {Format.Plural(pallets, "pallet")} back from {OVERFLOW.store} at about {Format.ClockString(eta)} ({Format.FmtMoney(TripFee(pallets))}).",
                new EntityRef(EntityKind.shipment, sh.id));
            return null;
        }

        /// <summary>Have a product an order is short of come back from the store by itself, or not. Returns why not, or null.</summary>
        public static string SetAuto(GameState s, bool on)
        {
            var b = Book(s);
            b.auto = on ? true : (bool?)null;
            return null;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The system
        // -------------------------------------------------------------------------------------------------------------

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            var b = s.overflow;
            if (b == null || s.tick % OVERFLOW.checkTicks != 23) return;
            if (b.day != s.day)
            {
                // the night's rent for every pallet there
                int n = HeldTotal(s);
                b.day = s.day;
                b.sentToday = 0;
                b.recalledToday = 0;
                b.feesToday = 0;
                if (n > 0) Pay(ctx, b, n * OVERFLOW.perPalletNight, $"Overflow store rent: {Format.Plural(n, "pallet")}");
            }
            // a product no client here keeps any more goes back to its owner from the store (in the products' order, as
            // AutoRecall: HeldInOrder)
            foreach (var sku in HeldInOrder(b))
            {
                if (s.activeSkus.Contains(sku)) continue;
                int n = b.held[sku];
                b.held.Remove(sku);
                Helpers.Record(ctx, NotificationSeverity.info, $"{Products.Product(sku).name} left the overflow store", $"No client here keeps it any more: its owner took the {Format.Plural(n, "pallet")} straight from {OVERFLOW.store}.");
            }
            if (b.auto == true) AutoRecall(ctx, b);
        }

        /// <summary>Pallets of each product the orders here are still short of (released, not yet away).</summary>
        public static Dictionary<string, int> ShortOf(GameState s)
        {
            var o = new Dictionary<string, int>();
            foreach (var sh in s.shipments.ValuesInPlace)
            {
                if (sh.type != ShipmentType.outbound || !sh.released || sh.@short <= 0 || sh.collection) continue;
                if (sh.status != ShipmentStatus.orderConfirmed && sh.status != ShipmentStatus.picked && sh.status != ShipmentStatus.loading) continue;
                foreach (var l in sh.lines)
                {
                    int have = sh.palletIds.Count(id => s.pallets[id]?.sku == l.sku);
                    if (have < l.pallets) o[l.sku] = (o.TryGetValue(l.sku, out var n) ? n : 0) + l.pallets - have;
                }
            }
            return o;
        }

        /// <summary>
        /// The products in the store in ordinal order, never the dictionary's: a product sold out of it leaves a gap the next
        /// one sent fills, which a save and reload closes, so a reloaded career called back in another order (audit 2.10).
        /// </summary>
        static List<string> HeldInOrder(OverflowBook b)
        {
            var keys = new List<string>(b.held.Keys);
            keys.Sort(string.CompareOrdinal);
            return keys;
        }

        static void AutoRecall(SimContext ctx, OverflowBook b)
        {
            var s = ctx.s;
            if (b.held.Count == 0) return;
            var shortOf = ShortOf(s);
            foreach (var sku in HeldInOrder(b))
            {
                if (!shortOf.TryGetValue(sku, out var need) || need <= 0) continue;
                // something already bringing it: a delivery or a call-back
                if (Helpers.InboundFor(s, sku) != null) continue;
                int held = Held(s, sku);
                int n = Math.Min(held, Math.Max(need, OVERFLOW.autoMin));
                if (Recall(ctx, sku, n, true) != null) continue;
            }
        }

        /// <summary>A trip to the store got there: its pallets are in the store (ShipmentSystem.DeliverCollection).</summary>
        public static void Delivered(SimContext ctx, Shipment sh)
        {
            var s = ctx.s;
            var b = Book(s);
            sh.late = false;
            sh.revenueEarned = 0;
            // a trip carries one product
            if (sh.loaded > 0 && sh.lines.Count > 0) b.held[sh.lines[0].sku] = Held(s, sh.lines[0].sku) + sh.loaded;
            string names = string.Join(" and ", sh.lines.Map(l => Products.Product(l.sku).name));
            Helpers.Record(ctx, NotificationSeverity.info, $"{sh.id} at the overflow store", $"{Format.Plural(sh.loaded, "pallet")} of {names} in {OVERFLOW.store}: {Format.Plural(HeldTotal(s), "pallet")} there in all.", new EntityRef(EntityKind.shipment, sh.id));
        }

        /// <summary>A call-back unloaded here: no pay and no record, its pallets are back in stock (ShipmentSystem.DeliverInbound).</summary>
        public static void Unloaded(SimContext ctx, Shipment sh)
        {
            sh.late = false;
            sh.revenueEarned = 0;
            string names = string.Join(" and ", sh.lines.Map(l => Products.Product(l.sku).name));
            Helpers.Record(ctx, NotificationSeverity.success, $"{sh.id} back from the overflow store", $"{Format.Plural(sh.picked, "pallet")} of {names} unloaded.", new EntityRef(EntityKind.shipment, sh.id));
        }

        // -------------------------------------------------------------------------------------------------------------
        // Helpers
        // -------------------------------------------------------------------------------------------------------------

        static OverflowBook Book(GameState s) => s.overflow ??= new OverflowBook { day = s.day };

        static void Pay(SimContext ctx, OverflowBook b, double amount, string label)
        {
            Helpers.Spend(ctx, amount, label, LedgerKind.fee);
            b.feesToday += amount;
            b.fees += amount;
        }

        static double Roll(GameState s, string id, int salt)
        {
            unchecked
            {
                int h = s.seed ^ (salt * (int)0x9e3779b1u) ^ 0x5be0cd19;
                foreach (char ch in id ?? "") h = h * 31 + ch;
                return WarningSystem.Roll(h, 9, salt);
            }
        }

        /// <summary>The store's haulier: one carrier for the site, hashed from its seed.</summary>
        static string CarrierFor(GameState s, string sku)
        {
            var pool = CARRIERS.Filter(c => c.id != "wareflow");
            return pool[Math.Min(pool.Count - 1, (int)Math.Floor(Roll(s, s.siteId, 1) * pool.Count))].id;
        }

        static Truck MakeTruck(GameState s, Shipment sh, TruckDirection dir, double eta, string origin, string destination)
        {
            string key = sh.id;
            int pallets = sh.totalPallets;
            TruckKind? best = null;
            TruckKind biggest = TruckKind.van;
            int most = -1;
            foreach (var k in Warehouse.SiteTrucks(s))
            {
                int cap = TRUCK_SPECS[k].capacity[1];
                if (cap > most)
                {
                    most = cap;
                    biggest = k;
                }
                if (cap >= pallets && (best == null || cap < TRUCK_SPECS[best.Value].capacity[1])) best = k;
            }
            var kind = best ?? biggest;
            int side = Roll(s, key, 1) < 0.5 ? -1 : 1;
            var t = Factories.CreateTruck(s, new TruckInit
            {
                carrierId = sh.carrierId,
                driver = DRIVERS[(int)Math.Floor(Roll(s, key, 2) * DRIVERS.Length)],
                plate = $"OVF-{1000 + (int)Math.Floor(Roll(s, key, 3) * 9000)}",
                kind = kind,
                direction = dir,
                shipmentId = sh.id,
                origin = origin,
                destination = destination,
                eta = eta,
                spawnAt = Math.Max(s.time, eta - (side < 0 ? ScheduleSystem.ROAD_TRAVEL_west : ScheduleSystem.ROAD_TRAVEL_east)),
                deadline = sh.deadline,
                fromSide = side,
                exitSide = Roll(s, key, 4) < 0.5 ? -1 : 1,
                pts = new List<Vec2> { new Vec2(0, 0) },
            });
            t.capacity = Math.Max(TRUCK_SPECS[kind].capacity[1], pallets);
            t.condition = 70 + Math.Floor(Roll(s, key, 5) * 30);
            t.livery = Roll(s, key, 7);
            sh.truckId = t.id;
            return t;
        }
    }
}
