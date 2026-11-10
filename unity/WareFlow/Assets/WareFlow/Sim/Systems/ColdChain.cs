using System;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Operations;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// The cold chain for frozen goods (Config.Operations COLD_CHAIN; the realistic operations pass). A frozen pallet's
    /// clock (Pallet.warmSince) runs from when it comes off a reefer trailer (by forklift or onto a conveyor) or out of a
    /// freezer rack, and stops when it is set down in a freezer rack or loaded onto its outbound truck. The warehouse system
    /// moves frozen goods first, the more urgently the longer they are out (TaskSystem.EffectivePriority), and picks a
    /// frozen order only once its truck is on its way in (TaskSystem.Assignable). Out longer than COLD_CHAIN.minutes, the
    /// product is probed and part written off: the client's claim and a little reputation, once a pallet (Pallet.thawed).
    /// </summary>
    public static class ColdChain
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>Frozen goods: kept in the freezer racks and carried in reefers.</summary>
        public static bool Frozen(Pallet p) => p != null && Products.Product(p.sku).storage == StorageType.cold;

        /// <summary>Frozen goods are checked at the dock door and taken straight into the freezer, never left in an ambient sort lane.</summary>
        public static bool SkipsSorting(Layout.SiteLayout L, Pallet p) => Frozen(p) && Applies(L);

        /// <summary>
        /// The cold chain is kept at a site with a freezer (rack positions in a cold zone). A site without one stores what
        /// frozen goods it takes in its ordinary racks or rows, as before: no clock runs there.
        /// </summary>
        public static bool Applies(Layout.SiteLayout L) => L != null && withFreezer.GetValue(L, HasFreezer).has;

        sealed class FreezerFlag
        {
            public bool has;
        }

        /// <summary>Whether a layout has a freezer, worked out once per layout.</summary>
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Layout.SiteLayout, FreezerFlag> withFreezer = new System.Runtime.CompilerServices.ConditionalWeakTable<Layout.SiteLayout, FreezerFlag>();

        static FreezerFlag HasFreezer(Layout.SiteLayout L)
        {
            foreach (var id in L.rackSlotIds)
                if (L.slots[id]?.zone == SlotZone.cold) return new FreezerFlag { has = true };
            return new FreezerFlag { has = false };
        }

        /// <summary>It has left its reefer or freezer rack: the clock starts (an already running one runs on).</summary>
        public static void Out(SimContext ctx, Pallet p)
        {
            if (Frozen(p) && p.warmSince == null && Applies(ctx.L)) p.warmSince = ctx.s.time;
        }

        /// <summary>Back in a freezer rack, or on its outbound truck: the clock stops.</summary>
        public static void In(Pallet p) => p.warmSince = null;

        /// <summary>Game minutes a frozen pallet has been out of the cold chain (0 while it is in it).</summary>
        public static double MinutesOut(GameState s, Pallet p) => p?.warmSince != null ? Format.GameMinutes(s.time - p.warmSince.Value) : 0;

        /// <summary>What frozen work adds to a job's dispatch priority: an unload off a reefer, and more the longer a pallet has been out.</summary>
        public static double Urgency(GameState s, Task k)
        {
            var p = k.palletId != null ? s.pallets[k.palletId] : null;
            if (!Frozen(p)) return 0;
            if (p.warmSince != null) return Math.Min(COLD_CHAIN.maxBoost, COLD_CHAIN.outBoost + MinutesOut(s, p) * COLD_CHAIN.perMinute);
            return k.type == TaskType.unload && Applies(Layout.Site.GetLayout(s)) ? COLD_CHAIN.unloadBoost : 0;
        }

        /// <summary>A frozen order's pick waits until its truck is on its way in (on the road to the gate or on site).</summary>
        public static bool HoldPick(GameState s, Task k, Pallet p)
        {
            if (k.type != TaskType.pick || !Frozen(p) || k.manual || !Applies(Layout.Site.GetLayout(s))) return false;
            var sh = k.shipmentId != null ? s.shipments[k.shipmentId] : null;
            if (sh == null || sh.type != ShipmentType.outbound) return false;
            var t = sh.truckId != null ? s.trucks[sh.truckId] : null;
            return t == null || !(t.status == TruckStatus.approaching || Helpers.IsOnSite(t));
        }

        /// <summary>Once a sim second: frozen pallets out too long are probed and written off in part, once each.</summary>
        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            foreach (var p in s.pallets.ValuesInPlace)
            {
                if (p.warmSince == null || p.thawed == true) continue;
                if (p.loc is PalletOnTruck) continue;
                if (s.time - p.warmSince.Value < COLD_CHAIN.minutes * MIN) continue;
                p.thawed = true;
                s.metrics.coldBreachesToday = (s.metrics.coldBreachesToday ?? 0) + 1;
                double claim = COLD_CHAIN.claim * DIFFICULTY.Of(s.progress).penalties;
                // a damage claim like any other: in a career that keeps the real books it comes off the order's client's
                // invoice (stock with no order yet is paid out of the cash, as in a classic career)
                var sh = !string.IsNullOrEmpty(p.shipmentId) ? s.shipments[p.shipmentId] : null;
                Helpers.Penalize(ctx, claim, $"Cold chain breach {p.id}", null, BusinessSystem.ClientOf(s, sh), claim);
                Helpers.AdjustReputation(s, COLD_CHAIN.reputation, ReputationCause.damaged);
                Helpers.Notify(ctx, NotificationSeverity.warning, $"{p.id} out of the freezer too long",
                    $"{Products.Product(p.sku).name} sat out of the cold chain for {Js.S(COLD_CHAIN.minutes)} minutes: probed and part written off, the client's claim ${Format.FmtInt(claim)}. Frozen goods go first; keep their trucks' doors free.",
                    new EntityRef(EntityKind.pallet, p.id));
            }
        }
    }
}
