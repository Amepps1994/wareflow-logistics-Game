using System;
using System.Collections.Generic;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Layout.Site;
using static WareFlow.Sim.UiModel.TrafficViews;

namespace WareFlow.Sim.UiModel
{
    /// <summary>The HUD's pages, as on its tabs along the top of the screen (the original `stores/uiStore.ts` RightTab).</summary>
    public enum RightTab { overview, contracts, stock, staff, upgrades, performance, schedule }

    public enum LaneState { collecting, quiet, flowing, blocked }

    public sealed class CauseAction
    {
        public string text;
        /// <summary>The page with that control, if it has one.</summary>
        public RightTab? tab;
    }

    public sealed class ZoneCause
    {
        public string id;
        public string label;
        public LaneState state;
        /// <summary>One line: what is going on there.</summary>
        public string headline;
        /// <summary>The figures behind it, and the trend against the two hours before.</summary>
        public string figures;
        public string trend;
        /// <summary>The jobs waiting on it now, by kind and product (null with none).</summary>
        public string now;
        /// <summary>The choices that act on this kind of lane.</summary>
        public List<CauseAction> actions = new List<CauseAction>();
        /// <summary>What would not help, when a player is likely to reach for it.</summary>
        public string caution;
    }

    /// <summary>
    /// Why a lane on the traffic heat map is hot, and what the player can do about it with the controls the game has (the
    /// original `ui-model/trafficCause.ts`; the figures come from the heat map's reading, TrafficViews). Pure and
    /// read-only: it changes no rule (the heat map stays a meter) and suggests only the existing choices that act on that
    /// kind of lane, with what they cannot do.
    ///
    /// - A lane busy all the time with nobody waiting is flowing, not jammed; one that queues forklifts or holds jobs back
    ///   is blocked. A record only minutes old says it is still collecting, rather than showing an empty lane as all clear.
    /// - The jobs waiting on it now (put-aways, picks, unloads, loads, by product) say what is competing for it.
    /// - A rack aisle, a door's lane, the sorting area and the cold room each take one forklift at a time: another
    ///   forklift joins the queue rather than clearing it, and the advice says so instead of offering one.
    /// - A door lane held by an order waiting for its stock or its picks is a stock problem, not a door one.
    /// - The cross aisle's junctions are crossed by every trip between the docks and the far aisles and to the chargers.
    /// </summary>
    public static class TrafficCause
    {
        /// <summary>Game minutes a record needs before a lane's figures are worth reading.</summary>
        const double COLLECTING = 20;

        static readonly Dictionary<TaskType, string[]> KIND_WORD = new Dictionary<TaskType, string[]>
        {
            [TaskType.unload] = new[] { "unload", "unloads" },
            [TaskType.putaway] = new[] { "put-away", "put-aways" },
            [TaskType.pick] = new[] { "pick", "picks" },
            [TaskType.load] = new[] { "load", "loads" },
            [TaskType.move] = new[] { "move", "moves" },
            [TaskType.recount] = new[] { "count", "counts" },
        };

        /// <summary>The lane each slot is worked from (its nav node's zone).</summary>
        static string LaneOfSlot(SiteLayout L, string slotId)
        {
            if (string.IsNullOrEmpty(slotId)) return null;
            var def = L.slots[slotId];
            if (def == null) return null;
            return L.nodes[def.node]?.zone;
        }

        /// <summary>The jobs waiting on (or working in) lane `id` now: held back by it, or going to or from a slot in it.</summary>
        static List<Task> JobsOn(GameState s, string id)
        {
            var L = GetLayout(s);
            return s.tasks.Values.Filter(t =>
            {
                if (t.status != TaskStatus.pending && t.status != TaskStatus.active) return false;
                if (t.heldBy == id) return true;
                string from = t.from is EndpointSlot fs ? fs.slotId : null;
                string to = t.destSlot ?? (t.to is EndpointSlot ts ? ts.slotId : null);
                if (LaneOfSlot(L, from) == id || LaneOfSlot(L, to) == id) return true;
                if (id.StartsWith("dock:", StringComparison.Ordinal) && !string.IsNullOrEmpty(t.dockId) && id == $"dock:{t.dockId}") return true;
                return false;
            });
        }

        static string NowLine(GameState s, List<Task> tasks)
        {
            if (tasks.Count == 0) return null;
            // counts in first-seen order, as a Map keeps them
            var kindOrder = new List<TaskType>();
            var kinds = new Dictionary<TaskType, int>();
            var skus = new OrderedMap<int>();
            foreach (var t in tasks)
            {
                if (!kinds.ContainsKey(t.type)) kindOrder.Add(t.type);
                kinds[t.type] = kinds.Get(t.type) + 1;
                var p = !string.IsNullOrEmpty(t.palletId) ? s.pallets[t.palletId] : null;
                if (p != null) skus[p.sku] = skus[p.sku] + 1;
            }
            var byKind = kindOrder.Map(type => new KeyValuePair<TaskType, int>(type, kinds[type]));
            byKind.StableSort((a, b) => b.Value - a.Value);
            var k = byKind.Map(e => $"{Js.S(e.Value)} {KIND_WORD[e.Key][e.Value == 1 ? 0 : 1]}");
            var bySku = new List<KeyValuePair<string, int>>(skus);
            bySku.StableSort((a, b) => b.Value - a.Value);
            var top = new List<string>();
            for (int i = 0; i < bySku.Count && i < 2; i++) top.Add(Products.Product(bySku[i].Key).name);
            return $"Now: {string.Join(", ", k)}{(top.Count > 0 ? $" ({string.Join(", ", top)})" : "")}.";
        }

        static string Mins(double m) => m < 1 ? "under a minute" : $"{Js.S(JsMath.Round(m))} min";

        /// <summary>The cause panel for zone `id` of site `s`, or null if the site has no such zone.</summary>
        public static ZoneCause ZoneCause(GameState s, string id)
        {
            var v = View(s);
            ZoneHeat z = v.zones.FindFirst(x => x.id == id);
            if (z == null) return null;
            double held = z.queuedMin + z.jobsMin;
            string figures = $"Last {(z.minutes >= 115 ? "2 h" : Mins(z.minutes))}: held up {Mins(held)} (forklifts queueing {Mins(z.queuedMin)}, jobs waiting {Mins(z.jobsMin)}), in use {Js.S(JsMath.Round(z.heldPct * 100))}% of the time{(z.kind == TrafficZoneKind.cross ? "" : $", {Js.S(z.went)} went in")}.";
            string trend = z.before != null
                ? $"The two hours before: {HEAT_LABEL[z.before.band].ToLowerInvariant()}, held up {Mins(z.before.queuedMin + z.before.jobsMin)}{(held > z.before.queuedMin + z.before.jobsMin + 2 ? " (worse now)" : held + 2 < z.before.queuedMin + z.before.jobsMin ? " (better now)" : " (about the same)")}."
                : "No two hours before to compare yet.";
            var tasks = JobsOn(s, id);
            LaneState state = z.minutes < COLLECTING ? LaneState.collecting
                : z.band >= 3 || (z.band >= 2 && held >= 3 && z.queuedMin + z.jobsMin > z.minutes * 0.05) ? LaneState.blocked
                : z.heldPct >= 0.5 ? LaneState.flowing
                : LaneState.quiet;
            string headline =
                state == LaneState.collecting
                    ? $"{z.label}: still collecting ({Mins(z.minutes)} measured), too soon to call it quiet."
                    : state == LaneState.blocked
                        ? $"{z.label} is {HEAT_LABEL[z.band].ToLowerInvariant()}: {(z.queuedMin >= z.jobsMin ? "forklifts queue for it" : "jobs wait for room in it")}."
                        : state == LaneState.flowing
                            ? $"{z.label} is busy but flowing: in use {Js.S(JsMath.Round(z.heldPct * 100))}% of the time with little waiting."
                            : $"{z.label} is quiet.";
            var actions = new List<CauseAction>();
            string caution = null;
            bool oneAtATime = z.kind != TrafficZoneKind.cross;
            if (z.kind == TrafficZoneKind.aisle)
            {
                var strategy = s.slotting != null ? s.slotting.strategy : SlottingStrategy.nearest;
                if (strategy != SlottingStrategy.demand) actions.Add(new CauseAction { text = "Store by demand (Stock → Storage): the fast movers go near the docks and low in the racks, so fewer trips run deep into one aisle.", tab = RightTab.stock });
                if (strategy != SlottingStrategy.grouped) actions.Add(new CauseAction { text = "Or group stock by product: each product’s pallets together, so picks for one order stay in fewer aisles.", tab = RightTab.stock });
                actions.Add(new CauseAction { text = "More rack aisles (Upgrades: expanded storage) spread the put-aways over more lanes.", tab = RightTab.upgrades });
            }
            else if (z.kind == TrafficZoneKind.dock)
            {
                string dockId = id.Length > 5 ? id.Substring(5) : "";
                var dock = s.docks[dockId];
                var t = !string.IsNullOrEmpty(dock?.truckId) ? s.trucks[dock.truckId] : null;
                var sh = t != null ? s.shipments[t.shipmentId] : null;
                if (t != null && t.direction == TruckDirection.outbound && (t.waitCause == DelayCause.stock || t.waitCause == DelayCause.picking || (sh != null && sh.@short > 0)))
                {
                    actions.Add(new CauseAction { text = $"The door is held by {t.id}, an order waiting for its {(t.waitCause == DelayCause.picking ? "picks" : "stock")}: reorders and picking clear it, not another door.", tab = RightTab.stock });
                }
                else
                {
                    actions.Add(new CauseAction { text = "Spread the arrivals at this door (Dock schedule, B), or ask a client for off-peak deliveries (Contracts) if trucks bunch at the rush.", tab = RightTab.schedule });
                    actions.Add(new CauseAction { text = "Keep the door to one direction, or add a dock (Upgrades), so its lane is shared by fewer trucks.", tab = RightTab.upgrades });
                }
            }
            else if (z.kind == TrafficZoneKind.sort && s.building?.hub == true)
            {
                actions.Add(new CauseAction { text = "The sort hall clears as fast as its sorters scan the cages and push them to the holding rows: more sorters on the shift (Staff) or automated sorting (Upgrades) let it take the next cage sooner.", tab = RightTab.staff });
                caution = "More forklifts would not clear it: the sorters push the cages out, and the forklifts fetch them from the holding rows.";
            }
            else if (z.kind == TrafficZoneKind.sort)
            {
                actions.Add(new CauseAction { text = "The sorting area clears as fast as its sorters scan: more sorters on the shift (Staff) or automated sorting (Upgrades) let it take the next pallet sooner.", tab = RightTab.staff });
                caution = "More forklifts would not clear it: one forklift goes in at a time, and only once a lane is sorted.";
            }
            else if (z.kind == TrafficZoneKind.hold)
            {
                actions.Add(new CauseAction { text = "The holding strip empties as the vans dock: sorted cages wait here for their order’s door. More outbound doors (Upgrades) or spreading the orders (Dock schedule) move them on sooner.", tab = RightTab.upgrades });
            }
            else if (z.kind == TrafficZoneKind.cross)
            {
                actions.Add(new CauseAction { text = "Every trip between the docks and the far aisles crosses here: storing by demand keeps the fast movers near the docks, so fewer trips cross the middle.", tab = RightTab.stock });
                actions.Add(new CauseAction { text = "Trips to the chargers cross it too: a lower charge threshold (Settings) sends forklifts to charge less often in the shift." });
            }
            else if (z.kind == TrafficZoneKind.cold || z.kind == TrafficZoneKind.hazard)
            {
                bool cold = z.kind == TrafficZoneKind.cold;
                actions.Add(new CauseAction { text = $"The {(cold ? "cold room" : "hazard cage")} takes one forklift at a time: its put-aways and picks wait their turn. A client with fewer {(cold ? "cold" : "hazardous")} pallets, or spreading them over the day, eases it.", tab = RightTab.contracts });
            }
            else
            {
                actions.Add(new CauseAction { text = "Forklifts queue to charge: a fast charger (Upgrades) or a lower charge threshold (Settings) frees the chargers sooner.", tab = RightTab.upgrades });
            }
            if (caution == null && oneAtATime && state == LaneState.blocked) caution = "Another forklift would join the queue rather than clear it: the lane takes one at a time.";
            return new ZoneCause { id = id, label = z.label, state = state, headline = headline, figures = figures, trend = trend, now = NowLine(s, tasks), actions = actions, caution = caution };
        }
    }
}
