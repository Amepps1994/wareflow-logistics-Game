using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Config.Contracts;
using static WareFlow.Sim.Config.Peak;
using static WareFlow.Sim.Config.Vehicles;
using static WareFlow.Sim.Config.Warehouse;
using static WareFlow.Sim.Data.Carriers;

namespace WareFlow.Sim.Systems
{
    /// <summary>A client's stock target (pallets) and its order/delivery pallet ratio: deliveries follow its stock.</summary>
    public sealed class Cover
    {
        public double target;
        public double balance;
    }

    /// <summary>How shipments are booked: a contract's terms, or spot terms for one-off loads.</summary>
    public sealed class Booking
    {
        public string contractId;
        /// <summary>Named on outbound orders (spot orders take the destination's customer).</summary>
        public string client;
        public List<string> skus;
        public int[] pallets;
        public List<TruckKind> truckKinds;
        public double unloadWindow;
        public double loadWindow;
        public double rateIn;
        public double rateOut;
        public double expressShare;
        /// <summary>Where orders go (null: anywhere).</summary>
        public List<string> destinations;
        public Cover cover;

        public Booking Copy() => (Booking)MemberwiseClone();
    }

    public sealed class InboundOpts
    {
        public Booking booking;
        /// <summary>A client's routine delivery: skipped when its stock is already well above its target.</summary>
        public bool routine;
        public bool surge;
        public string sku;
        public int? pallets;
        public double? etaMinutes;
        public bool expedite;
    }

    public sealed class OutboundOpts
    {
        public Booking booking;
        public Priority? priority;
        public string sku;
        public int? pallets;
        public double? etaMinutes;
        public double? allowanceMinutes;
        /// <summary>A client who has gone collecting its leftover stock: no late penalty, no on-time record (see Shipment.collection).</summary>
        public bool collection;
    }

    /// <summary>
    /// ScheduleSystem (the original `systems/scheduleSystem.ts`): books the trucks that carry the site's work. Each active
    /// client contract books deliveries and orders at its agreed daily rate (busier in the rush hours, quieter at night),
    /// for its own products, windows and pay. One-off loads go through the same booking code with spot terms.
    /// </summary>
    public static class ScheduleSystem
    {
        /// <summary>Sim seconds from spawning on the road to stopping at the barrier.</summary>
        public const double ROAD_TRAVEL_west = 22;
        public const double ROAD_TRAVEL_east = 16;

        public static Booking ContractBooking(Contract c)
        {
            var t = c.terms;
            double outPerDay = t.outPerDay * OutboundPallets(t.pallets);
            double inPerDay = Math.Max(0.1, t.inPerDay * InboundPallets(t.pallets));
            return new Booking
            {
                contractId = c.id,
                client = c.client,
                skus = c.skus,
                pallets = t.pallets,
                truckKinds = t.truckKinds,
                unloadWindow = t.unloadWindow,
                loadWindow = t.loadWindow,
                // off-peak deliveries agreed: the client pays that much less a pallet (OffPeak)
                rateIn = t.offPeak == true ? t.rateIn * (1 - OFF_PEAK.discount) : t.rateIn,
                rateOut = t.rateOut,
                expressShare = t.expressShare,
                destinations = c.destinations,
                cover = new Cover { target = Math.Max(4, (outPerDay * COVER_HOURS) / 24), balance = outPerDay / inPerDay },
            };
        }

        /// <summary>Game minutes a window grows by for a load of `pallets` (big loads take longer at the door).</summary>
        public static double LoadAllowance(double pallets) => Math.Max(0, pallets - STANDARD.basePallets) * STANDARD.perPallet;

        /// <summary>Pay multiplier from reputation for spot work and new offers.</summary>
        public static double RepMult(GameState s) => PayForReputation(s.reputation);

        /// <summary>Terms for one-off loads: the network level's tier (as big as the building takes), today's reputation, any of the site's products.</summary>
        public static Booking SpotBooking(GameState s)
        {
            var tier = TierDef(SiteTier(s, s.progress.level));
            var fit = FitToSite(tier.truckKinds, tier.pallets, SiteTrucks(s));
            return new Booking
            {
                contractId = null,
                client = null,
                skus = s.activeSkus,
                pallets = fit.pallets,
                truckKinds = fit.truckKinds,
                unloadWindow = STANDARD.unloadWindow * tier.slack,
                loadWindow = STANDARD.loadWindow * tier.slack,
                rateIn = STANDARD.rateIn * tier.value * RepMult(s),
                rateOut = STANDARD.rateOut * tier.value * RepMult(s),
                expressShare = tier.expressShare,
                destinations = null,
                cover = null,
            };
        }

        /// <summary>The contract a product's spot load is billed to, when one stocks it.</summary>
        public static Booking BookingForSku(GameState s, string sku)
        {
            var c = s.contracts.active.Find(k => k.status == ContractStatus.active && k.skus.Contains(sku));
            return c != null ? ContractBooking(c) : SpotBooking(s);
        }

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            // the guided shift is about its own trucks: the clients' flows start when it ends (RestartStarterFlows), or once a
            // step has waited for the player so long that the shift handed the yard over (ProgressionSystem.TUTORIAL_WAIT_YARD)
            if (s.tutorial.active && s.tutorial.handoverAt == null) return;
            // safety valve: a yard this full defers new bookings a little (they are not lost)
            int cap = 9 + Sites.EffectiveFixtures(s).docks * 3;
            int busy = TrafficLoad(s);
            foreach (var c in s.contracts.active.Values)
            {
                if (c.status != ContractStatus.active) continue;
                // an off-peak agreement asked for takes effect at its midnight (OffPeak)
                if (c.offPeakChange != null) OffPeak.ApplyOffPeakChange(c, s.time);
                // the peak season brings more trucks: far more for the post and the parcel carriers
                double volume = PeakVolume(s.day, c.skus);
                if (s.time >= c.nextInAt)
                {
                    // an off-peak client books no delivery that would come in the rush: it waits until after (no random draw)
                    var wait = OffPeak.DeferDelivery(c, s.time);
                    if (wait != null) c.nextInAt = wait.Value;
                    else
                    {
                        if (busy < cap && ScheduleInbound(ctx, new InboundOpts { booking = ContractBooking(c), routine = true }) != null) busy++;
                        double mean = c.terms.offPeak == true ? OffPeak.OFF_PEAK_RATE_MEAN : RATE_MEAN;
                        c.nextInAt = s.time + (busy < cap ? BookingInterval(s, c.terms.inPerDay * volume, mean) : Format.SimSecondsFromGameMinutes(10));
                    }
                }
                if (s.time >= c.nextOutAt)
                {
                    if (busy < cap && ScheduleOutbound(ctx, new OutboundOpts { booking = ContractBooking(c) }) != null) busy++;
                    c.nextOutAt = s.time + (busy < cap ? BookingInterval(s, c.terms.outPerDay * volume) : Format.SimSecondsFromGameMinutes(10));
                }
            }
            var sch = s.scheduler;
            if (sch.surge > 0 && s.tick % 30 == 0 && Rng.Chance(s, 0.04))
            {
                sch.surge--;
                ScheduleInbound(ctx, new InboundOpts { surge = true });
            }
        }

        static int TrafficLoad(GameState s)
        {
            int n = 0;
            foreach (var t in s.trucks.ValuesInPlace) if (t.status != TruckStatus.inTransit && t.status != TruckStatus.completed) n++;
            return n;
        }

        /// <summary>Sim seconds until the next booking for a flow of `perDay` trucks a day (rush hours busier, nights quieter: TRAFFIC).</summary>
        public static double BookingInterval(GameState s, double perDay, double? mean = null)
        {
            double m = mean ?? RATE_MEAN;
            double minutes = ((24 * 60) / Math.Max(0.1, perDay)) * (m / RateAt(Format.HourOf(s.time)));
            return Format.SimSecondsFromGameMinutes(minutes * Rng.Rand(s, 0.75, 1.25));
        }

        static bool Storable(GameState s, string sku)
        {
            var st = Products.Product(sku).storage;
            if (st == StorageType.cold) return Sites.EffectiveFixtures(s).coldRoom;
            return true;
        }

        /// <summary>
        /// The truck for a load: one of the booking's kinds that the site takes and that carries it, else the biggest the
        /// site takes (the load is cut to fit). A small unit only ever sees vans.
        /// </summary>
        static TruckKind PickKind(GameState s, List<TruckKind> kinds, int pallets)
        {
            var allowed = SiteTrucks(s);
            var usable = kinds.Filter(k => Array.IndexOf(allowed, k) >= 0);
            var fitting = usable.Filter(k => TRUCK_SPECS[k].capacity[1] >= pallets);
            if (fitting.Count > 0) return Rng.Pick(s, fitting);
            var sorted = new List<TruckKind>(allowed);
            sorted.StableSort((a, b) => TRUCK_SPECS[b].capacity[1] - TRUCK_SPECS[a].capacity[1]);
            return sorted.Count > 0 ? sorted[0] : TruckKind.van;
        }

        /// <summary>
        /// Pallet positions free for a product in the cold room or the hazard cage: the zone's capacity less what is in it
        /// and what is on its way there. Unbounded for the general racks.
        /// </summary>
        static double ZoneRoom(GameState s, SiteLayout L, OrderedMap<InventoryEntry> inv, string sku)
        {
            var storage = Products.Product(sku).storage;
            if (storage != StorageType.cold && storage != StorageType.hazard) return double.PositiveInfinity;
            var zone = storage == StorageType.cold ? SlotZone.cold : SlotZone.hazard;
            var c = Helpers.StorageCounts(s, L, zone);
            double incoming = 0;
            foreach (var p in Products.PRODUCTS) if (p.storage == storage) incoming += (inv[p.sku]?.incoming ?? 0) / p.unitsPerPallet;
            return c.capacity - c.used - Math.Ceiling(incoming - 1e-9);
        }

        /// <summary>
        /// Pallet positions the cold room or the hazard cage has for one more delivery of a product (what is free there
        /// less what is already on its way there); unbounded for goods kept in the general racks or rows.
        /// </summary>
        public static double ZoneRoom(GameState s, string sku)
        {
            var storage = Products.Product(sku).storage;
            if (storage != StorageType.cold && storage != StorageType.hazard) return double.PositiveInfinity;
            var L = Site.GetLayout(s);
            return ZoneRoom(s, L, Helpers.ComputeInventory(s, L), sku);
        }

        /// <summary>"the hazard cage is full" when a product's room has no position for one more delivery of it; null when it has, or the product is kept in the general racks.</summary>
        public static string ZoneFull(GameState s, string sku)
        {
            if (ZoneRoom(s, sku) >= 1) return null;
            return Products.Product(sku).storage == StorageType.cold ? "the cold room is full" : "the hazard cage is full";
        }

        static int Total(List<ShipmentLine> lines)
        {
            int n = 0;
            foreach (var l in lines) n += l.pallets;
            return n;
        }

        /// <summary>The lines cut down to a truck's capacity, from the last line back.</summary>
        static List<ShipmentLine> TrimLines(List<ShipmentLine> lines, int capacity)
        {
            int over = Total(lines) - capacity;
            var o = lines.Map(l => new ShipmentLine(l.sku, l.pallets));
            for (int k = o.Count - 1; k >= 0 && over > 0; k--)
            {
                int cut = Math.Min(over, o[k].pallets - (k == 0 ? 1 : 0));
                o[k].pallets -= cut;
                over -= cut;
            }
            return o.Filter(l => l.pallets > 0);
        }

        static List<ShipmentLine> SplitLines(GameState s, List<string> skus, int total)
        {
            if (skus.Count == 1 || total < 2) return new List<ShipmentLine> { new ShipmentLine(skus[0], total) };
            int first = Math.Max(1, (int)JsMath.Round(total * Rng.Rand(s, 0.4, 0.7)));
            return new List<ShipmentLine> { new ShipmentLine(skus[0], first), new ShipmentLine(skus[1], total - first) };
        }

        public static string ScheduleInbound(SimContext ctx, InboundOpts opts = null)
        {
            opts ??= new InboundOpts();
            var s = ctx.s;
            var L = ctx.L;
            var b = opts.booking ?? (opts.sku != null ? BookingForSku(s, opts.sku) : SpotBooking(s));
            var inv = Helpers.ComputeInventory(s, L);
            var skus = b.skus.Filter(k => Storable(s, k));
            if (skus.Count == 0 && opts.sku == null) return null;
            // suppliers ship more of what is running low
            double Weight(string sku)
            {
                var e = inv[sku];
                var pr = Products.Product(sku);
                double have = (e?.quantity ?? 0) + (e?.incoming ?? 0);
                return MathUtil.Clamp(1.7 - have / (pr.reorderThreshold * 3.2), 0.12, 1.7) * Sites.DemandWeight(s.siteId, sku);
            }
            string first = opts.sku ?? Rng.WeightedPick(s, skus, Weight);
            var chosen = new List<string> { first };
            if (opts.sku == null && skus.Count > 1 && Rng.Chance(s, 0.35))
            {
                string other = Rng.WeightedPick(s, skus.Filter(k => k != first), Weight);
                if (!string.IsNullOrEmpty(other)) chosen.Add(other);
            }
            int total = opts.pallets ?? Rng.RandInt(s, b.pallets[0], b.pallets[1]);
            if (b.cover != null && opts.pallets == null)
            {
                // the client tops its stock up towards its target: bigger loads when low, smaller when it piles up
                double have = 0;
                foreach (var k in skus) have += (inv[k]?.pallets ?? 0) + (inv[k]?.incoming ?? 0) / Products.Product(k).unitsPerPallet;
                // well stocked (extra loads taken on, orders running slow): no delivery this time
                if (opts.routine && have >= b.cover.target * COVER_SKIP) return null;
                double factor = MathUtil.Clamp(b.cover.balance * (2 - have / b.cover.target), 0.25, 1.5);
                total = Math.Max(1, (int)JsMath.Round(total * factor));
            }
            var lines = SplitLines(s, chosen, total);
            {
                // A product kept in the cold room or the hazard cage: no more of it than the room there, a reorder level's
                // or an expedited reorder's load (a set number of pallets) as much as a client's routine one, and two lines
                // for the same room share it. Before (2.9.0) a set number went in whatever the room held: the parcel hub's
                // chutes filled with cages its hazard cage could not take, and nothing else came off the belt (Audit 10).
                var capped = new List<ShipmentLine>();
                var taken = new Dictionary<StorageType, double>();
                foreach (var l in lines)
                {
                    var store = Products.Product(l.sku).storage;
                    double room = ZoneRoom(s, L, inv, l.sku) - (taken.TryGetValue(store, out var had) ? had : 0);
                    double n = Math.Min(l.pallets, room);
                    if (n <= 0) continue;
                    capped.Add(new ShipmentLine(l.sku, (int)n));
                    taken[store] = (taken.TryGetValue(store, out var was) ? was : 0) + (int)n;
                }
                lines = capped;
                if (lines.Count == 0) return null;
                total = Total(lines);
            }
            var kind = PickKind(s, b.truckKinds, total);
            lines = TrimLines(lines, TRUCK_SPECS[kind].capacity[1]);
            total = Total(lines);
            int side = Rng.Chance(s, 0.55) ? -1 : 1;
            var carrierPool = CARRIERS.Filter(c => c.id != "wareflow");
            var carrier = Rng.Pick(s, carrierPool);
            var supplierList = SUPPLIERS.TryGetValue(Products.Product(first).category, out var sl) ? sl : new[] { "Generic Supply" };
            string supplier = Rng.Pick(s, supplierList);
            double eta = s.time + Format.SimSecondsFromGameMinutes(opts.etaMinutes ?? Rng.RandInt(s, 20, 34));
            // (a booked slot allows for locking the truck onto its door before it is unloaded: DockLock)
            double deadline = eta + Format.SimSecondsFromGameMinutes(b.unloadWindow + LoadAllowance(total)) + DockLock.BookedIn;
            double revenue = total * b.rateIn * PeakPay(s.day);
            if (opts.surge) revenue *= 1.2;
            var sh = Factories.CreateShipment(s, new ShipmentInit
            {
                type = ShipmentType.inbound,
                carrierId = carrier.id,
                customer = supplier,
                origin = supplier,
                destination = s.siteName,
                lines = lines,
                eta = eta,
                deadline = deadline,
                priority = Priority.standard,
                revenue = JsMath.Round(revenue),
                penalty = JsMath.Round(revenue * 0.35 * DIFFICULTY.Of(s.progress).penalties),
                transitTime = 0,
            });
            sh.contractId = b.contractId;
            // supplier-side milestones happened before the truck set off
            sh.steps.confirmed = s.time - Format.SimSecondsFromGameMinutes(Rng.RandInt(s, 50, 90));
            sh.steps.picked = s.time - Format.SimSecondsFromGameMinutes(Rng.RandInt(s, 25, 45));
            sh.steps.loaded = s.time - Format.SimSecondsFromGameMinutes(Rng.RandInt(s, 8, 20));
            // its order, invoice and receipt are on record, and the supplier's shipping notice is in: logistics
            // coordinators book the delivery in from it, so it is expected at the gate
            sh.steps.recorded = sh.steps.confirmed;
            sh.steps.transit = s.time;
            if (OfficeEffects.Of(s).advised)
            {
                sh.advised = true;
                if (s.office != null) s.office.advisedToday = (s.office.advisedToday ?? 0) + 1;
            }
            double spawnAt = Math.Max(s.time, eta - (side < 0 ? ROAD_TRAVEL_west : ROAD_TRAVEL_east));
            var t = Factories.CreateTruck(s, new TruckInit
            {
                carrierId = carrier.id,
                driver = Rng.Pick(s, DRIVERS),
                plate = Factories.RandomPlate(s),
                kind = kind,
                direction = TruckDirection.inbound,
                shipmentId = sh.id,
                origin = supplier,
                destination = s.siteName,
                eta = eta,
                spawnAt = spawnAt,
                deadline = deadline,
                fromSide = side,
                exitSide = Rng.Chance(s, 0.5) ? -1 : 1,
                pts = new List<Vec2> { new Vec2(0, 0) },
            });
            sh.truckId = t.id;
            foreach (var line in lines)
            {
                for (int i = 0; i < line.pallets; i++)
                {
                    var p = Factories.CreatePallet(s, line.sku, new PalletOnTruck(t.id));
                    p.shipmentId = sh.id;
                    t.cargo.Add(p.id);
                    sh.palletIds.Add(p.id);
                }
            }
            t.capacity = Math.Max(t.capacity, t.cargo.Count);
            // what the supplier really loaded against the advice note (round 5: StockSystem)
            StockSystem.Advise(s, t);
            return sh.id;
        }

        public static string ScheduleOutbound(SimContext ctx, OutboundOpts opts = null)
        {
            opts ??= new OutboundOpts();
            var s = ctx.s;
            var L = ctx.L;
            var b = opts.booking ?? (opts.sku != null ? BookingForSku(s, opts.sku) : SpotBooking(s));
            var inv = Helpers.ComputeInventory(s, L);
            var skus = b.skus.Filter(k => Storable(s, k));
            if (skus.Count == 0 && opts.sku == null) return null;
            double Avail(string sku) => (inv[sku]?.pallets ?? 0) - (inv[sku]?.reserved ?? 0);
            double Want(string sku) => Sites.DemandWeight(s.siteId, sku);
            int total = opts.pallets ?? Rng.RandInt(s, Math.Max(2, b.pallets[0] - 1), Math.Max(3, b.pallets[1] - 1));
            // Most orders are for products in stock; some chase products that are running out.
            bool anyStock = skus.Any(k => Avail(k) > 0);
            bool chooseShort = !anyStock || Rng.Chance(s, 0.12);
            string first = opts.sku ?? (chooseShort
                ? Rng.WeightedPick(s, skus, k => (1 / (1 + Math.Max(0, Avail(k)))) * Want(k))
                : Rng.WeightedPick(s, skus, k => (Math.Max(0, Avail(k)) + 0.05) * Want(k)));
            var chosen = new List<string> { first };
            if (opts.sku == null && Rng.Chance(s, 0.4))
            {
                var others = skus.Filter(k => k != first && Avail(k) > 0);
                if (others.Count > 0) chosen.Add(Rng.WeightedPick(s, others, k => Avail(k) * Want(k)));
            }
            if ((opts.pallets == null || opts.pallets == 0) && !chooseShort)
            {
                double possible = 0;
                foreach (var k in chosen) possible += Math.Max(0, Avail(k));
                if (possible > 0) total = Math.Max(1, (int)Math.Min(total, possible));
            }
            var kind = PickKind(s, b.truckKinds, total);
            total = Math.Min(total, TRUCK_SPECS[kind].capacity[1]);
            var lines = SplitLines(s, chosen, total);
            var own = Sites.SiteDef(s.siteId);
            bool NotHere(Destination d) => d.place != own.@short && d.customer != own.name && d.place != own.name;
            var listed = b.destinations != null ? DESTINATIONS.Filter(d => b.destinations.Contains(d.place) && NotHere(d)) : new List<Destination>();
            var dest = Rng.Pick(s, listed.Count > 0 ? listed : DESTINATIONS.Filter(NotHere));
            var priority = opts.priority ?? (Rng.Chance(s, b.expressShare) ? Priority.express : Priority.standard);
            double prioMult = (priority == Priority.rush ? ECONOMY.rushMult : priority == Priority.express ? ECONOMY.expressMult : 1) * ResearchSystem.PriorityPayFactor(s, priority);
            // an explicit allowance (a rush card) is the real window; a booking's own window is scaled by priority and grows with the load
            double allowance = opts.allowanceMinutes ?? b.loadWindow * (priority == Priority.express ? STANDARD.expressWindow : priority == Priority.rush ? STANDARD.rushWindow : 1) + LoadAllowance(total);
            double eta = s.time + Format.SimSecondsFromGameMinutes(opts.etaMinutes ?? Rng.RandInt(s, 24, 38));
            double transit = Format.SimSecondsFromGameMinutes(dest.transit);
            // (a booked slot allows for locking the truck onto its door and letting it go loaded: DockLock)
            double deadline = eta + Format.SimSecondsFromGameMinutes(allowance) + transit + DockLock.BookedIn + DockLock.BookedOut;
            double revenue = JsMath.Round(total * b.rateOut * prioMult * PeakPay(s.day));
            var carrier = Rng.Chance(s, 0.45) ? CARRIERS.FindFirst(c => c.id == "wareflow") : Rng.Pick(s, CARRIERS.Filter(c => c.id != "wareflow"));
            var sh = Factories.CreateShipment(s, new ShipmentInit
            {
                type = ShipmentType.outbound,
                carrierId = carrier.id,
                customer = b.client ?? dest.customer,
                origin = s.siteName,
                destination = dest.place,
                lines = lines,
                eta = eta,
                deadline = deadline,
                priority = priority,
                revenue = revenue,
                penalty = opts.collection ? 0 : JsMath.Round(revenue * ECONOMY.latePenaltyShare * DIFFICULTY.Of(s.progress).penalties),
                transitTime = transit,
            });
            sh.contractId = b.contractId;
            sh.collection = opts.collection;
            int side = Rng.Chance(s, 0.5) ? -1 : 1;
            double spawnAt = Math.Max(s.time, eta - (side < 0 ? ROAD_TRAVEL_west : ROAD_TRAVEL_east));
            var t = Factories.CreateTruck(s, new TruckInit
            {
                carrierId = carrier.id,
                driver = Rng.Pick(s, DRIVERS),
                plate = Factories.RandomPlate(s),
                kind = kind,
                direction = TruckDirection.outbound,
                shipmentId = sh.id,
                origin = s.siteName,
                destination = dest.place,
                eta = eta,
                spawnAt = spawnAt,
                deadline = deadline,
                fromSide = side,
                exitSide = Rng.Chance(s, 0.5) ? -1 : 1,
                pts = new List<Vec2> { new Vec2(0, 0) },
            });
            t.capacity = Math.Max(TRUCK_SPECS[kind].capacity[1], total);
            sh.truckId = t.id;
            ShipmentSystem.ReleaseOutbound(ctx, sh);
            return sh.id;
        }
    }
}
