using System;
using WareFlow.Sim.Config;
using WareFlow.Sim.UiModel;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Reorder levels (round 7, Config.REORDER_LEVEL). Every REORDER_LEVEL.checkTicks the site looks at the products it has a
    /// level for: one a running client here keeps, whose free pallets in storage (ComputeInventory's pallets less those
    /// reserved for orders) are below its level, with no delivery of it booked, gets a standard delivery booked from its
    /// client's supplier in REORDER_LEVEL.etaMinutes for REORDER_LEVEL.fee, bringing it REORDER_LEVEL.over pallets over its
    /// level (within the client's usual load), at most REORDER_LEVEL.perDay a day, arriving in the day (REORDER_LEVEL.nightFrom
    /// to nightTo is moved to nightTo). It books nothing during the guided shift, while the yard is backed up
    /// (REORDER_LEVEL.holdQueue trucks waiting for a door), for a product that needs a cold room the site lacks, for one
    /// whose cold room or hazard cage has no position for more (and no more than it has: ScheduleSystem.ScheduleInbound),
    /// or when the fee would pass the credit line (the player is told once). A product with stock in the overflow store
    /// calls that back instead (OverflowStore.RecallForLevel), and one with some on its way there books nothing until it
    /// gets there. The game's random stream is left as it was by the booking. A site with no levels does nothing here.
    /// </summary>
    public static class ReorderLevels
    {
        /// <summary>Can a product have a level: goods kept in storage, not mail or parcels, which flow through to their vans.</summary>
        public static bool Levelled(string sku) => Data.Products.FreightOf(sku) == Freight.goods;

        /// <summary>A product's level in free pallets (0: none).</summary>
        public static int LevelOf(GameState s, string sku) => s.reorders != null && s.reorders.levels.TryGetValue(sku, out var n) ? n : 0;

        /// <summary>
        /// Is the yard backed up: REORDER_LEVEL.holdQueue trucks or more waiting for a door? That is a truck queued in staging
        /// or on a hub's dock lane (with a door given that another truck still has, or none yet), or one at the gate with no
        /// door. The levels book nothing then.
        /// </summary>
        public static bool YardBacked(GameState s)
        {
            int n = 0;
            foreach (var t in s.trucks.ValuesInPlace)
            {
                // a delivery at a door that cannot unload for the sorting area or the racks: no room for more coming in
                if (t.direction == TruckDirection.inbound && t.status == TruckStatus.waiting && (t.waitCause == DelayCause.sorting || t.waitCause == DelayCause.storage)) return true;
                if ((t.status == TruckStatus.queued || (t.status == TruckStatus.waitingAtGate && string.IsNullOrEmpty(t.assignedDock))) && ++n >= REORDER_LEVEL.holdQueue) return true;
            }
            return false;
        }

        /// <summary>
        /// Game minutes from now to a level delivery's arrival: REORDER_LEVEL.etaMinutes, or to the next REORDER_LEVEL.nightTo
        /// o'clock when that would fall in the night.
        /// </summary>
        public static double EtaMinutes(GameState s)
        {
            double at = s.time + REORDER_LEVEL.etaMinutes * Balance.SIM_SECONDS_PER_GAME_MINUTE;
            double h = Format.HourOf(at);
            if (h < REORDER_LEVEL.nightFrom && h >= REORDER_LEVEL.nightTo) return REORDER_LEVEL.etaMinutes;
            int day = Format.DayOf(at) + (h >= REORDER_LEVEL.nightFrom ? 1 : 0);
            return Math.Max(REORDER_LEVEL.etaMinutes, Format.GameMinutes(WarningSystem.TimeAt(day, REORDER_LEVEL.nightTo) - s.time));
        }

        /// <summary>Why a level could not book the product now (its storage, or the credit line); null when it could.</summary>
        public static string Refusal(GameState s, string sku)
        {
            var pr = Data.Products.Product(sku);
            if (pr.storage == StorageType.cold && !Sites.EffectiveFixtures(s).coldRoom) return "needs a cold room";
            if (!s.activeSkus.Contains(sku)) return "no client here keeps it";
            if (Blockers.CreditBlocker(s, REORDER_LEVEL.fee) != null) return "past the credit line";
            // its room has no position for more (what is on its way there counted): a delivery would only stand in the chutes
            return ScheduleSystem.ZoneFull(s, sku);
        }

        /// <summary>Set a product's level (one of REORDER_LEVEL.levels; 0 takes it off). Returns why not, or null.</summary>
        public static string Set(GameState s, string sku, int pallets)
        {
            if (Array.IndexOf(REORDER_LEVEL.levels, pallets) < 0) return $"Choose a level of {string.Join(", ", REORDER_LEVEL.levels)} pallets.";
            if (pallets > 0 && !s.activeSkus.Contains(sku)) return $"No client here keeps {Data.Products.Product(sku).name}.";
            if (pallets > 0 && !Levelled(sku)) return $"{Data.Products.Product(sku).name} flow through the site to their vans: there is no stock of them to reorder.";
            var b = s.reorders ??= new ReorderBook { day = s.day };
            if (pallets == 0) b.levels.Remove(sku);
            else b.levels[sku] = pallets;
            b.told.Remove(sku);
            return null;
        }

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            var b = s.reorders;
            if (b == null || b.levels.Count == 0 || s.tick % REORDER_LEVEL.checkTicks != 7) return;
            if (s.tutorial.active) return;
            if (b.day != s.day)
            {
                b.day = s.day;
                b.booked = 0;
                b.fees = 0;
            }
            // a backed-up yard takes no more trucks for now
            if (YardBacked(s)) return;
            OrderedMap<InventoryEntry> inv = null;
            // in the products' order (ordinal), never the dictionary's: a level taken off leaves a gap the next one set fills,
            // which a save and reload closes, so a reloaded career booked in another order (audit 2.10, DictOrderProbe)
            var levelled = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, int>>(b.levels);
            levelled.Sort((x, y) => string.CompareOrdinal(x.Key, y.Key));
            foreach (var kv in levelled)
            {
                string sku = kv.Key;
                int level = kv.Value;
                if (level <= 0 || !Levelled(sku) || !s.activeSkus.Contains(sku) || Helpers.InboundFor(s, sku) != null) continue;
                // the day's share booked already
                if (b.booked >= REORDER_LEVEL.perDay) return;
                inv ??= Helpers.ComputeInventory(s, ctx.L);
                var e = inv[sku];
                int free = e != null ? Math.Max(0, e.pallets - e.reserved) : 0;
                if (free >= level) continue;
                // stock of it in the overflow store, or on its way there, is the site's own: it comes back from there rather
                // than being bought again (audit 2.10: before, a send that took a product below its level booked and paid for
                // a supplier delivery at once, the pallets sent sitting in the store at a nightly rent)
                if (OverflowStore.Held(s, sku) > 0 || OverflowStore.OnTheWay(s, sku) > 0)
                {
                    string back = OverflowStore.RecallForLevel(ctx, sku, level + REORDER_LEVEL.over - free);
                    if (back == null) b.told.Remove(sku);
                    else if (!b.told.Contains(sku) && OverflowStore.Held(s, sku) > 0)
                    {
                        b.told.Add(sku);
                        Helpers.Notify(ctx, NotificationSeverity.warning, $"{Data.Products.Product(sku).name}: reorder level not met", $"Only {Format.Plural(free, "pallet")} free, below its level of {level}, and none could come back from the overflow store: {char.ToLowerInvariant(back[0])}{back.Substring(1).TrimEnd('.')}.", null, false);
                    }
                    continue;
                }
                string why = Refusal(s, sku);
                if (why != null)
                {
                    if (!b.told.Contains(sku))
                    {
                        b.told.Add(sku);
                        Helpers.Notify(ctx, NotificationSeverity.warning, $"{Data.Products.Product(sku).name}: reorder level not met", $"Only {Format.Plural(free, "pallet")} free, below its level of {level}, but no delivery could be booked: {why}.", null, false);
                    }
                    continue;
                }
                Book(ctx, sku, level, free);
            }
        }

        /// <summary>Book a standard delivery of `sku` to bring it over its level, with the game's random stream left as it was.</summary>
        static void Book(SimContext ctx, string sku, int level, int free)
        {
            var s = ctx.s;
            var booking = ScheduleSystem.BookingForSku(s, sku);
            int pallets = Math.Max(booking.pallets[0], Math.Min(booking.pallets[1], level + REORDER_LEVEL.over - free));
            // goods kept in the cold room or the hazard cage: no more than it has room for (Refusal books none when it has
            // none). Before (2.9.0) a level brought a whole load whatever the room held, and at the parcel hub the drums
            // the four-position hazard cage could not take stood in the chutes until nothing else came off the belt (Audit 10)
            pallets = (int)Math.Min(pallets, Math.Max(1, Math.Floor(ScheduleSystem.ZoneRoom(s, sku))));
            int saved = s.rng;
            string id = ScheduleSystem.ScheduleInbound(ctx, new InboundOpts { booking = booking, sku = sku, pallets = pallets, etaMinutes = EtaMinutes(s) });
            s.rng = saved;
            if (id == null) return;
            Helpers.Spend(ctx, REORDER_LEVEL.fee, $"Reorder level {sku}", LedgerKind.fee);
            var b = s.reorders;
            b.booked++;
            b.fees += REORDER_LEVEL.fee;
            b.told.Remove(sku);
            var sh = s.shipments[id];
            Helpers.Record(ctx, NotificationSeverity.info, $"{Data.Products.Product(sku).name}: delivery booked",
                $"{Format.Plural(free, "pallet")} free, below its level of {level}: {id} brings {Format.Plural(sh?.totalPallets ?? pallets, "pallet")} at about {Format.ClockString(sh?.eta ?? s.time)} ({Format.FmtMoney(REORDER_LEVEL.fee)}).",
                new EntityRef(EntityKind.shipment, id));
        }
    }
}
