using System;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;

namespace WareFlow.Sim.UiModel
{
    /// <summary>
    /// The Stock tab's words for the site on screen. The classic building keeps its racks and its storage strategy as the
    /// page always said them. A parcel hub keeps its stock in the holding rows, where the sorters push every cage to the
    /// nearest free place whatever the strategy (StaffSystem's push); the strategy steers only the forklifts there: where
    /// they put back a cage left in a staging lane (SlottingSystem.ChooseStorageSlot), the cages idle forklifts move
    /// By demand, and Grouped's fewer stock discrepancies.
    /// </summary>
    public sealed class StockWords
    {
        public bool hub;
        /// <summary>The line under the tiles: how stock rises and falls.</summary>
        public string explain;
        /// <summary>The Stock on hand tile's tooltip.</summary>
        public string stockTip;
        /// <summary>What one stored load is called: "pallet", or "cage" at a hub.</summary>
        public string unit;
        /// <summary>Where the stock is kept, after a count: "in racks", "in the holding rows".</summary>
        public string kept;
        /// <summary>The Storage section's aside: the strategy chosen, in a word or two.</summary>
        public string aside;
        /// <summary>At a hub, what the choice leaves to the sorters and what it decides; null at the classic building.</summary>
        public string lead;
        /// <summary>The choices' tooltips: nearest, by demand, grouped.</summary>
        public string[] titles;
        /// <summary>What the chosen strategy does here.</summary>
        public string chosen;
        /// <summary>The legend's tooltip for an empty place.</summary>
        public string emptyTip;
        /// <summary>The map's axis: the front end of each row.</summary>
        public string front;
    }

    /// <summary>The Stock tab's words where a parcel hub differs from the classic building, and its reorder chip's check. Pure: state in, data out.</summary>
    public static class StockViews
    {
        // the classic building's words, as the page has always said them
        const string CLASSIC_EXPLAIN = "Stock rises when a delivery’s pallets land in the racks and falls as orders are picked. Each client keeps about eight hours of its orders here, so its deliveries follow what it sells.";
        static readonly string[] CLASSIC_TITLES = { "The nearest free rack slot", "Fast movers near the docks, slow movers further in", "Next to pallets of the same product" };

        static string ClassicChosen(SlottingStrategy m) => m switch
        {
            SlottingStrategy.demand => "Fast movers are kept near the docks and low in the racks, slow movers further in. Idle forklifts tidy up one pallet at a time.",
            SlottingStrategy.grouped => "Pallets go next to others of the same product, so stock is easy to find and count (fewer stock discrepancies).",
            _ => "Each pallet goes to the nearest free rack slot. Shortest put-away trips.",
        };

        // a hub's: the holding rows, the sorters' pushes, and the forklifts' part
        const string HUB_EXPLAIN = "Stock rises when the sorters push a delivery’s cages into the holding rows and falls as orders are picked. Each client keeps about eight hours of its orders here, so its deliveries follow what it sells.";
        const string HUB_LEAD = "The sorters push every cage to the nearest free place in the holding rows, whichever is chosen here. The choice is for the forklifts: where they put back a cage left in a staging lane, and what they tidy in idle time.";
        static readonly string[] HUB_TITLES = { "No tidying: the rows stay as the sorters filled them", "Fast movers near the doors, slow movers further in", "Next to cages of the same product" };

        static string HubChosen(SlottingStrategy m) => m switch
        {
            SlottingStrategy.demand => "Fast movers are brought forward to the places nearest the doors and slow movers moved further in: idle forklifts tidy up one cage at a time.",
            SlottingStrategy.grouped => "Forklifts put a cage back next to others of the same product, so stock is easy to find and count (fewer stock discrepancies).",
            // (SlottingSystem.ChooseStorageSlot places a cage the sort benches scanned by demand even under Nearest)
            _ => "Forklifts put a scanned cage left in a staging lane back by demand, as By demand does (only stock never scanned goes to the nearest free place), and leave the rows as the sorters filled them.",
        };

        static string Aside(SlottingStrategy m, bool hub) => m == SlottingStrategy.nearest ? (hub ? "no tidying" : "nearest slot") : m == SlottingStrategy.demand ? "by demand" : "grouped";

        /// <summary>The Stock tab's words for the site's building and its storage strategy now.</summary>
        public static StockWords Words(GameState s)
        {
            bool hub = Warehouse.IsHub(s);
            var m = s.slotting?.strategy ?? SlottingStrategy.nearest;
            return hub
                ? new StockWords
                {
                    hub = true,
                    explain = HUB_EXPLAIN,
                    stockTip = "Units in the holding rows, and how full they are.",
                    unit = "cage",
                    kept = "in the holding rows",
                    aside = Aside(m, true),
                    lead = HUB_LEAD,
                    titles = (string[])HUB_TITLES.Clone(),
                    chosen = HubChosen(m),
                    emptyTip = "Empty place",
                    front = "front (near the doors)",
                }
                : new StockWords
                {
                    hub = false,
                    explain = CLASSIC_EXPLAIN,
                    stockTip = "Units in rack storage, and how full the racks are.",
                    unit = "pallet",
                    kept = "in racks",
                    aside = Aside(m, false),
                    lead = null,
                    titles = (string[])CLASSIC_TITLES.Clone(),
                    // with a sorting area the pallets its sorters scanned are stored by demand under Nearest too
                    // (SlottingSystem.ChooseStorageSlot); without one the line is the 1.x page's, word for word
                    chosen = m == SlottingStrategy.nearest && Site.GetLayout(s).sortingArea
                        ? "Each pallet goes to the nearest free rack slot, except those the sorting area has scanned, which are stored by demand. Shortest put-away trips."
                        : ClassicChosen(m),
                    emptyTip = "Empty slot",
                    front = "front (near the docks)",
                };
        }

        /// <summary>
        /// A row of the storage map as the page names it: at a hub a rack face is a holding row ("H2", "Holding row 2");
        /// the cold room, the hazard cage and every row of the classic building keep StorageViews' names.
        /// </summary>
        public static (string label, string title) RowName(bool hub, StorageRow row)
        {
            const string RACK = "Rack ";
            if (!hub || row.title == null || !row.title.StartsWith(RACK, StringComparison.Ordinal)) return (row.label, row.title);
            string n = row.title.Substring(RACK.Length);
            return ($"H{n}", $"Holding row {n}");
        }

        /// <summary>
        /// Why the expedited reorder of `sku` (the ReorderSku command) would be refused now, in words for the Stock tab's
        /// Reorder chip, or null when it would book: the command's own checks in its order (the cold room, a client who
        /// takes it, a delivery already booked, and the credit line, as the order panel's Reorder checks it).
        /// </summary>
        public static string ReorderRefusal(GameState s, string sku)
        {
            var pr = Products.Product(sku);
            if (pr.storage == StorageType.cold && !Sites.EffectiveFixtures(s).coldRoom) return "Build a cold room (Upgrades) to reorder it.";
            if (!s.activeSkus.Contains(sku)) return "No client here takes it any more, so it cannot be reordered.";
            var pending = Helpers.InboundFor(s, sku);
            if (pending != null)
            {
                string when = pending.eta > s.time ? $"arrives in about {Js.S(Math.Max(1, JsMath.Round(Format.GameMinutes(pending.eta - s.time))))} min" : "is at the site now";
                return $"{pending.id} already brings it and {when}.";
            }
            if (Blockers.CreditBlocker(Helpers.CreditLeft(s), ECONOMY.reorderFee) is string broke) return $"Reordering it costs ${Js.S(ECONOMY.reorderFee)}. {broke}";
            return null;
        }
    }
}
