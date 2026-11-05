using System;
using System.Collections.Generic;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.UiModel
{
    /// <summary>Which end of the re-slot move in progress a slot is.</summary>
    public enum ReslotEnd { from, to }

    public sealed class StorageCell
    {
        public string id;
        /// <summary>Class of the pallet in the slot, or null when empty.</summary>
        public DemandClass? cls;
        /// <summary>The class zone the slot belongs to (demand strategy).</summary>
        public DemandClass zone;
        public string palletId;
        public string sku;
        public string label;
        /// <summary>A forklift is bringing a pallet here.</summary>
        public bool incoming;
        /// <summary>The re-slot move in progress starts or ends here.</summary>
        public ReslotEnd? reslot;
    }

    public sealed class StorageRow
    {
        public string key;
        public string label;
        public string title;
        /// <summary>Columns from the front (nearest the cross aisle) to the back; each column is [level 1, level 2…].</summary>
        public List<List<StorageCell>> cols = new List<List<StorageCell>>();
    }

    /// <summary>A product the section lists: its demand class and picks per game hour.</summary>
    public sealed class StorageProduct
    {
        public string sku;
        public string name;
        public DemandClass cls;
        public double perHour;
    }

    /// <summary>Rack slots holding a pallet of each class, and the empty ones.</summary>
    public sealed class StorageCounts
    {
        public int A;
        public int B;
        public int C;
        public int empty;

        internal void Add(DemandClass? cls)
        {
            switch (cls)
            {
                case DemandClass.A: A++; break;
                case DemandClass.B: B++; break;
                case DemandClass.C: C++; break;
                default: empty++; break;
            }
        }
    }

    /// <summary>The re-slot move in progress, with its slots by their labels.</summary>
    public sealed class StorageMove
    {
        public string palletId;
        public string sku;
        public string from;
        public string to;
        public ReslotKind kind;
    }

    public sealed class StorageView
    {
        public SlottingStrategy strategy;
        public List<StorageProduct> products = new List<StorageProduct>();
        public List<StorageRow> rows = new List<StorageRow>();
        public StorageCounts counts = new StorageCounts();
        public double? travelToday;
        public double? travelYesterday;
        public int movesToday;
        public int reslotsToday;
        public double reslotMetres;
        public StorageMove move;
    }

    /// <summary>
    /// View model for the Storage (slotting) section of the Stock tab (the original `ui-model/storage.ts`): the strategy,
    /// each product's demand class, a map of every rack slot coloured by the class of what is in it, and the travel
    /// figures. Pure: state in, data out.
    /// </summary>
    public static class StorageViews
    {
        public static StorageView View(GameState s)
        {
            var L = GetLayout(s);
            var classes = SlottingSystem.DemandClasses(s);
            var zones = SlottingSystem.ClassZones(s, L, classes);
            var table = SlotCost.SlotCosts(L);
            var move = s.slotting.move;
            var counts = new StorageCounts();

            StorageCell Cell(string id)
            {
                var st = s.slots[id];
                var def = L.slots[id];
                var p = !string.IsNullOrEmpty(st?.palletId) ? s.pallets[st.palletId] : null;
                DemandClass? cls = p != null ? (classes.TryGetValue(p.sku, out var c) ? c : DemandClass.C) : (DemandClass?)null;
                counts.Add(cls);
                return new StorageCell
                {
                    id = id,
                    cls = cls,
                    zone = zones.TryGetValue(id, out var z) ? z : DemandClass.C,
                    palletId = p?.id,
                    sku = p?.sku,
                    label = $"{def.label}: {(p != null ? $"{Products.Product(p.sku).name}, class {cls}" : !string.IsNullOrEmpty(st?.reservedBy) ? "a pallet is on its way" : "empty")}",
                    incoming = p == null && !string.IsNullOrEmpty(st?.reservedBy),
                    reslot = move != null && move.from == id ? ReslotEnd.from : move != null && move.to == id ? ReslotEnd.to : (ReslotEnd?)null,
                };
            }

            // group rack slots: one row per rack face, then the cold room and hazard cage
            var groupKeys = new List<int>();
            var groups = new Dictionary<int, List<string>>();
            foreach (var id in L.rackSlotIds)
            {
                int g = L.slots[id].group;
                if (!groups.ContainsKey(g))
                {
                    groups[g] = new List<string>();
                    groupKeys.Add(g);
                }
                groups[g].Add(id);
            }
            var rows = new List<StorageRow>();
            groupKeys.StableSort((a, b) => a - b);
            foreach (int g in groupKeys)
            {
                var ids = groups[g];
                var first = L.slots[ids[0]];
                var bayKeys = new List<int>();
                var byBay = new Dictionary<int, List<string>>();
                foreach (var id in ids)
                {
                    int b = L.slots[id].bay;
                    if (!byBay.ContainsKey(b))
                    {
                        byBay[b] = new List<string>();
                        bayKeys.Add(b);
                    }
                    byBay[b].Add(id);
                }
                // front first: the bay whose slots are cheapest to reach
                var bays = bayKeys.Map(b => (bay: b, slotIds: byBay[b], min: MinCost(table, byBay[b])));
                bays.StableSort((a, b) => a.min - b.min);
                var cols = new List<List<StorageCell>>();
                foreach (var (_, slotIds, _) in bays)
                {
                    slotIds.StableSort((a, b) => L.slots[a].level - L.slots[b].level);
                    cols.Add(slotIds.Map(Cell));
                }
                var zone = first.zone;
                rows.Add(new StorageRow
                {
                    key = $"g{Js.S(g)}",
                    label = zone == SlotZone.cold ? "Cold" : zone == SlotZone.hazard ? "Haz" : $"R{Js.S(g + 1)}",
                    title = zone == SlotZone.cold ? "Cold room" : zone == SlotZone.hazard ? "Hazard cage" : $"Rack {Js.S(g + 1)}",
                    cols = cols,
                });
            }

            var products = new List<StorageProduct>();
            foreach (var kv in classes)
            {
                string sku = kv.Key;
                double demand = s.slotting.demand.TryGetValue(sku, out var d) ? d : 0;
                if (!(s.activeSkus.Contains(sku) || demand > 0.05)) continue;
                products.Add(new StorageProduct { sku = sku, name = Products.Product(sku).name, cls = kv.Value, perHour = SlottingSystem.DemandPerHour(demand) });
            }
            products.StableSort((a, b) =>
            {
                double c = b.perHour - a.perHour;
                return c != 0 ? c : string.CompareOrdinal(a.name, b.name);
            });

            var tpm = SlottingSystem.TravelPerMove(s);
            var mp = move != null ? s.pallets[move.palletId] : null;
            return new StorageView
            {
                strategy = s.slotting.strategy,
                products = products,
                rows = rows,
                counts = counts,
                travelToday = tpm.today,
                travelYesterday = tpm.yesterday,
                movesToday = s.metrics.travelMovesToday,
                reslotsToday = s.slotting.movesToday,
                reslotMetres = JsMath.Round(s.slotting.reslotTravelToday),
                move = move != null && mp != null ? new StorageMove { palletId = move.palletId, sku = mp.sku, from = L.slots[move.from]?.label ?? move.from, to = L.slots[move.to]?.label ?? move.to, kind = move.kind } : null,
            };
        }

        /// <summary>The handling cost of the cheapest of `ids` (`Math.min(...ids.map((i) => table.cost[i]))`).</summary>
        static double MinCost(SlotCostTable table, List<string> ids)
        {
            double m = double.PositiveInfinity;
            foreach (var id in ids) m = Math.Min(m, table.cost[id]);
            return m;
        }
    }
}
