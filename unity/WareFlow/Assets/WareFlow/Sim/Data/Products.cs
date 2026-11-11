using System;
using System.Collections.Generic;

namespace WareFlow.Sim.Data
{
    /// <summary>
    /// Product catalogue (the original `data/products.ts`). Quantities are tracked in units; pallets carry
    /// `unitsPerPallet` units when full. `unlockLevel` gates which contracts appear. Most products are goods on
    /// pallets; mail (sacks) and parcels come in roll cages, a cage to a pallet position.
    /// </summary>
    public static class Products
    {
        static Product P(string sku, string name, string category, Freight freight, int unitsPerPallet, double unitWeight, double unitValue, StorageType storage, double reorderThreshold, LoadStyle style, int unlockLevel) =>
            new Product { sku = sku, name = name, category = category, freight = freight, unitsPerPallet = unitsPerPallet, unitWeight = unitWeight, unitValue = unitValue, storage = storage, reorderThreshold = reorderThreshold, style = style, unlockLevel = unlockLevel };

        public static readonly List<Product> PRODUCTS = new List<Product>
        {
            P("BX-M", "Cardboard Box M", "Packaging", Freight.goods, 60, 0.4, 1.4, StorageType.general, 150, LoadStyle.cartons, 1),
            P("WTR-24", "Spring Water 24-pack", "Beverages", Freight.goods, 52, 9.4, 6.5, StorageType.general, 140, LoadStyle.wrapped, 1),
            P("GLV-N", "Nitrile Gloves", "PPE", Freight.goods, 80, 0.6, 9, StorageType.general, 160, LoadStyle.crates, 1),
            P("PLC-40", "Plastic Container", "Packaging", Freight.goods, 40, 1.1, 4.5, StorageType.general, 90, LoadStyle.crates, 1),
            P("TPE-48", "Packing Tape", "Packaging", Freight.goods, 144, 0.3, 1.8, StorageType.general, 200, LoadStyle.cartons, 1),
            P("HLM-Y", "Safety Helmet", "PPE", Freight.goods, 48, 0.45, 14, StorageType.fragile, 96, LoadStyle.helmets, 1),
            P("ELC-T", "Electronics", "Electronics", Freight.goods, 24, 3.2, 180, StorageType.fragile, 40, LoadStyle.fragile, 2),
            P("MCH-P", "Machine Parts", "Industrial", Freight.goods, 12, 22, 240, StorageType.oversize, 20, LoadStyle.machinery, 2),
            P("PEA-F", "Frozen Peas", "Frozen food", Freight.goods, 60, 1, 2.6, StorageType.cold, 120, LoadStyle.frozen, 3),
            P("SLV-H", "Cleaning Solvent", "Chemicals", Freight.goods, 36, 5.5, 15, StorageType.hazard, 54, LoadStyle.drums, 4),
            P("MAIL-B", "Mail sacks", "Mail", Freight.mail, 24, 7, 35, StorageType.general, 48, LoadStyle.mailbags, 1),
            P("PCL-M", "Parcels", "Parcels", Freight.parcels, 40, 3, 45, StorageType.general, 80, LoadStyle.parcels, 1),
            // round 5: the specialist clients' main lines, which only come to a site holding their accreditation
            // (Config/Accreditation; never in a site's opening stock, so nothing before them moves). Lithium batteries are class 9
            // dangerous goods: kept in the general racks (in life, a fire-separated bay of them), not the small hazard cage
            P("AUT-P", "Car parts", "Automotive", Freight.goods, 30, 6, 85, StorageType.general, 60, LoadStyle.crates, 1),
            P("CNF-S", "Confectionery", "Confectionery", Freight.goods, 72, 0.5, 6, StorageType.general, 140, LoadStyle.cartons, 2),
            P("PHN-X", "Smartphones", "Mobile phones", Freight.goods, 40, 0.4, 520, StorageType.fragile, 60, LoadStyle.fragile, 2),
            P("VAC-F", "Frozen vaccines", "Pharmaceuticals", Freight.goods, 48, 0.6, 310, StorageType.cold, 60, LoadStyle.frozen, 3),
            P("BAT-L", "Lithium batteries", "Batteries", Freight.goods, 30, 8, 140, StorageType.general, 45, LoadStyle.crates, 4),
        };

        public static readonly Dictionary<string, Product> PRODUCT_BY_SKU = Index();

        static Dictionary<string, Product> Index()
        {
            var d = new Dictionary<string, Product>();
            foreach (var p in PRODUCTS) d[p.sku] = p;
            return d;
        }

        public static Product Product(string sku)
        {
            if (!PRODUCT_BY_SKU.TryGetValue(sku, out var p)) throw new InvalidOperationException($"Unknown SKU {sku}");
            return p;
        }

        /// <summary>Colour of the boxes/crates on a pallet for each SKU (world rendering + UI icons).</summary>
        public static readonly Dictionary<string, string> SKU_COLORS = new Dictionary<string, string>
        {
            ["MAIL-B"] = "#e9ecf3",
            ["PCL-M"] = "#d8ad73",
            ["BX-M"] = "#d3a467",
            ["WTR-24"] = "#9fc6ef",
            ["GLV-N"] = "#2f5fe4",
            ["PLC-40"] = "#3b6cf0",
            ["TPE-48"] = "#c99a5c",
            ["HLM-Y"] = "#f2b51d",
            ["ELC-T"] = "#bfa07a",
            ["MCH-P"] = "#8e98ab",
            ["PEA-F"] = "#e9f1fb",
            ["SLV-H"] = "#f0c419",
            ["AUT-P"] = "#b8553a",
            ["CNF-S"] = "#7a4b2e",
            ["PHN-X"] = "#2f343c",
            ["VAC-F"] = "#dcecf6",
            ["BAT-L"] = "#3d8f5a",
        };

        public static readonly Dictionary<StorageType, string> STORAGE_LABEL = new Dictionary<StorageType, string>
        {
            [StorageType.general] = "General",
            [StorageType.fragile] = "Fragile",
            [StorageType.cold] = "Cold",
            [StorageType.hazard] = "Hazard",
            [StorageType.oversize] = "Oversize",
        };

        /// <summary>What each kind of freight is called, one and many, and what it travels in (a pallet position holds one).</summary>
        public sealed class FreightWordsDef
        {
            public string label;
            public string one;
            public string many;
            public string unit;
            public string units;
        }

        public static readonly Dictionary<Freight, FreightWordsDef> FREIGHT = new Dictionary<Freight, FreightWordsDef>
        {
            [Freight.mail] = new FreightWordsDef { label = "Mail", one = "cage of mail", many = "cages of mail", unit = "sack", units = "sacks" },
            [Freight.parcels] = new FreightWordsDef { label = "Parcels", one = "cage of parcels", many = "cages of parcels", unit = "parcel", units = "parcels" },
            [Freight.goods] = new FreightWordsDef { label = "Goods", one = "pallet of goods", many = "pallets of goods", unit = "unit", units = "units" },
        };

        /// <summary>The freight a product travels as.</summary>
        public static Freight FreightOf(string sku) => sku != null && PRODUCT_BY_SKU.TryGetValue(sku, out var p) ? p.freight : Freight.goods;

        /// <summary>
        /// What a load is made of, in words: "3 cages of parcels and 2 of mail", "4 pallets of goods", "2 cages of
        /// parcels and 3 pallets of goods". `lines` are a shipment's lines (or any SKU and pallet count).
        /// </summary>
        public static string FreightWords(IEnumerable<ShipmentLine> lines)
        {
            int parcels = 0, mail = 0, goods = 0;
            foreach (var l in lines)
            {
                switch (FreightOf(l.sku))
                {
                    case Freight.parcels: parcels += l.pallets; break;
                    case Freight.mail: mail += l.pallets; break;
                    default: goods += l.pallets; break;
                }
            }
            var parts = new List<string>();
            int i = 0;
            foreach (var (f, n) in new[] { (Freight.parcels, parcels), (Freight.mail, mail) })
            {
                if (n <= 0) continue;
                // "3 cages of parcels and 2 of mail": the second kind of cage drops the word
                parts.Add(i == 0 ? $"{n} {(n == 1 ? FREIGHT[f].one : FREIGHT[f].many)}" : $"{n} of {f}");
                i++;
            }
            if (goods > 0) parts.Add($"{goods} {(goods == 1 ? "pallet" : "pallets")} of goods");
            if (parts.Count > 1) return string.Join(", ", parts.GetRange(0, parts.Count - 1)) + " and " + parts[parts.Count - 1];
            return parts.Count > 0 ? parts[0] : "nothing";
        }
    }
}
