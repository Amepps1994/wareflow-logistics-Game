using System;
using System.Collections.Generic;

namespace WareFlow.Sim.Layout
{
    public sealed class SlotCostTable
    {
        /// <summary>Handling cost (m) per rack slot id.</summary>
        public Dictionary<string, double> cost = new Dictionary<string, double>();
        /// <summary>Rack slot ids of each storage zone, cheapest first.</summary>
        public Dictionary<SlotZone, List<string>> order = new Dictionary<SlotZone, List<string>>();
        /// <summary>Position of each rack slot in its zone's order (0 = the cheapest).</summary>
        public Dictionary<string, int> pos = new Dictionary<string, int>();
    }

    /// <summary>
    /// Handling cost of every rack slot, in metres (the original `layout/slotCost.ts`): how far a forklift drives from
    /// the nearest dock door to the slot's aisle position along the lane graph, plus a penalty for each rack level it
    /// has to lift to. The table is derived from the layout alone, so it is computed once per layout and kept beside it.
    /// </summary>
    public static class SlotCost
    {
        /// <summary>Metres of travel one rack level is worth (lifting up and back down at fork speed).</summary>
        public const double LIFT_PENALTY = 5;

        public static SlotCostTable SlotCosts(SiteLayout L)
        {
            if (L.slotCostCache == null) L.slotCostCache = Build(L);
            return L.slotCostCache;
        }

        /// <summary>Handling cost of one slot (Infinity for anything that is not a rack slot).</summary>
        public static double Cost(SiteLayout L, string slotId) => SlotCosts(L).cost.TryGetValue(slotId, out var c) ? c : double.PositiveInfinity;

        /// <summary>Shortest lane-graph distance from `start` to every node (Dijkstra; the graph has ~150 nodes).</summary>
        static Dictionary<string, double> DistancesFrom(SiteLayout L, string start)
        {
            var dist = new Dictionary<string, double> { [start] = 0 };
            var done = new HashSet<string>();
            var open = new List<string> { start };
            while (open.Count > 0)
            {
                int bi = 0;
                for (int i = 1; i < open.Count; i++) if (dist[open[i]] < dist[open[bi]]) bi = i;
                string cur = open[bi];
                open.RemoveAt(bi);
                if (done.Contains(cur)) continue;
                done.Add(cur);
                if (!L.adj.TryGetValue(cur, out var edges)) continue;
                foreach (var e in edges)
                {
                    double nd = dist[cur] + e.cost;
                    if (nd < (dist.TryGetValue(e.to, out var old) ? old : double.PositiveInfinity))
                    {
                        dist[e.to] = nd;
                        open.Add(e.to);
                    }
                }
            }
            return dist;
        }

        static SlotCostTable Build(SiteLayout L)
        {
            var fromDocks = new List<Dictionary<string, double>>();
            foreach (var d in L.docks) fromDocks.Add(DistancesFrom(L, d.doorNode));
            var t = new SlotCostTable();
            t.order[SlotZone.general] = new List<string>();
            t.order[SlotZone.cold] = new List<string>();
            t.order[SlotZone.hazard] = new List<string>();
            foreach (var id in L.rackSlotIds)
            {
                var def = L.slots[id];
                double travel = double.PositiveInfinity;
                foreach (var dist in fromDocks)
                    if (dist.TryGetValue(def.node, out var d) && d < travel) travel = d;
                if (double.IsInfinity(travel) || double.IsNaN(travel)) travel = 1000;
                t.cost[id] = MathUtil.Round((travel + Math.Max(0, def.advance) + def.level * LIFT_PENALTY) * 10) / 10;
                t.order[def.zone].Add(id);
            }
            foreach (var zone in new[] { SlotZone.general, SlotZone.cold, SlotZone.hazard })
            {
                // stable sort: equal costs keep the layout order (rack by rack, bay by bay)
                var list = t.order[zone];
                var indexed = new List<(string id, int i)>(list.Count);
                for (int i = 0; i < list.Count; i++) indexed.Add((list[i], i));
                indexed.Sort((a, b) =>
                {
                    int c = t.cost[a.id].CompareTo(t.cost[b.id]);
                    return c != 0 ? c : a.i.CompareTo(b.i);
                });
                for (int i = 0; i < indexed.Count; i++)
                {
                    list[i] = indexed[i].id;
                    t.pos[list[i]] = i;
                }
            }
            return t;
        }
    }
}
