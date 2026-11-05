using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.UiModel
{
    public sealed class CapacityRow
    {
        public CapacityId id;
        public string label;
        /// <summary>Whole percent now (null: the site has no such limit).</summary>
        public double? pct;
        /// <summary>With the change weighed (an offer, an upgrade), when there is one (absent otherwise).</summary>
        [Newtonsoft.Json.JsonIgnore] public bool hasAfter;
        public double? after;
        public Tone tone;
        /// <summary>A few words beside the bar: "evening crew", "one forklift at a time", "not built", "estimate".</summary>
        public string note;
        public bool estimate;
        public bool bottleneck;
    }

    public enum CapacityActionKind { upgrade, staff, look }

    public sealed class CapacityAction
    {
        public CapacityActionKind kind;
        public UpgradeId? id;
        public EntityRef entity;
        public string label;
    }

    /// <summary>A door queue worth a line: which doors, about how long a truck waits for one at the rush, and why.</summary>
    public sealed class DoorQueueLine
    {
        public QueueDirection direction;
        public QueueRisk risk;
        /// <summary>Whole game minutes (an estimate).</summary>
        public double minutes;
        public string text;
        public Tone tone;
    }

    public sealed class CapacityView
    {
        /// <summary>Whole percent of the tightest limit (null with no clients).</summary>
        public double? overall;
        public Tone tone;
        /// <summary>"Room to grow", "Stretched", "Overloaded", or "No clients yet".</summary>
        public string label;
        public List<CapacityRow> rows = new List<CapacityRow>();
        public CapacityId? bottleneck;
        public string headline;
        public string why;
        public string advice;
        public List<CapacityAction> actions = new List<CapacityAction>();
        public List<DoorQueueLine> doorQueues = new List<DoorQueueLine>();
        public List<string> risks = new List<string>();
        public string basis;
    }

    public sealed class OfferCapacity
    {
        public CapacityView view;
        public string summary;
        public Tone tone;
    }

    /// <summary>
    /// The capacity forecast in words (the original `ui-model/capacity.ts`), for the Contracts tab, the upgrade cards and
    /// Needs attention: each limit's share at the busiest hour, the one likely to give first and why, what would help, and
    /// what the figures leave out. One reading of the forecast for every place that shows it, so they never disagree.
    /// </summary>
    public static class Capacity
    {
        /// <summary>Rush-hour load: comfortable below the mark, stretched up to full capacity, overloaded beyond.</summary>
        public const double LOAD_MARK = 0.85;

        public static Tone LoadTone(double share) => share < LOAD_MARK ? Tone.good : share < 1 ? Tone.warn : Tone.bad;

        public static readonly Dictionary<CapacityId, string> LIMIT_LABEL = new Dictionary<CapacityId, string>
        {
            [CapacityId.forklifts] = "Forklifts", [CapacityId.docks] = "Doors", [CapacityId.sorting] = "Sorting area", [CapacityId.sorters] = "Sorters",
            [CapacityId.doorLanes] = "Door lanes", [CapacityId.charging] = "Chargers", [CapacityId.storage] = "Racks",
        };

        /// <summary>The order the rows are listed in.</summary>
        static readonly CapacityId[] ORDER = { CapacityId.forklifts, CapacityId.docks, CapacityId.sorting, CapacityId.sorters, CapacityId.doorLanes, CapacityId.charging, CapacityId.storage };

        /// <summary>"order door", "delivery doors", "doors" (a pool open to both).</summary>
        static string DoorWord(QueueDirection direction, double doors, bool shared)
        {
            string what = shared ? "" : direction == QueueDirection.inbound ? "delivery " : "order ";
            return $"{what}door{(doors == 1 ? "" : "s")}";
        }

        static string DoorWord(DirectionQueue q) => DoorWord(q.direction, q.doors, q.shared);

        static string Upper(string w) => string.IsNullOrEmpty(w) ? w : char.ToUpperInvariant(w[0]) + w.Substring(1);

        /// <summary>A conveyor door the site could give to orders: the highest-numbered of two or more fitted (one always stays).</summary>
        public static Dock SpareConveyorDock(GameState s)
        {
            // (a hub's inbound doors are in its north wall and keep their conveyors: none there is spare)
            var fitted = s.docks.Values.Filter(d => d.conveyor == DockConveyor.fitted && d.side != DockSide.north);
            fitted.StableSort((a, b) => b.number - a.number);
            return fitted.Count >= 2 ? fitted[0] : null;
        }

        public static string ConveyorDoorTip(Dock d) =>
            $"Dock {d.number} has a conveyor, so it takes deliveries only: with the conveyor taken out (its panel) it loads orders too, and forklifts unload its deliveries.";

        /// <summary>"about 9 min", "a few minutes" under 3 (the figure is an estimate: no decimals).</summary>
        public static string WaitText(double minutes) => minutes < 3 ? "a few minutes" : $"about {Js.S(JsMath.Round(minutes))} min";

        /// <summary>Each direction's door queue with a medium or high risk, in words (none with every queue low).</summary>
        public static List<DoorQueueLine> DoorQueueLines(CapacityForecastResult f)
        {
            var docks = f.Dim(CapacityId.docks);
            var o = new List<DoorQueueLine>();
            bool pool = false;
            if (docks?.queue == null) return o;
            foreach (var q in docks.queue)
            {
                if (q.risk == QueueRisk.low) continue;
                // a pool of doors open to both: one line for the pool
                if (q.shared && pool) continue;
                if (q.shared) pool = true;
                string word = DoorWord(q);
                string why = q.cause == QueueCause.doors ? $"{Js.S(q.doors)} {word} in use about {Js.S(JsMath.Round(q.utilisation * 100))}% of the rush" : $"{Js.S(q.doors)} {word}; trucks come in bunches";
                o.Add(new DoorQueueLine { direction = q.direction, risk = q.risk, minutes = JsMath.Round(q.waitMinutes), text = $"{Upper(word)}: trucks likely to wait {WaitText(q.waitMinutes)} at the rush ({why}) · estimate", tone = q.risk == QueueRisk.high ? Tone.warn : Tone.info });
            }
            return o;
        }

        public const string BASIS =
            "Estimates for normal conditions at the busiest hours (9–11:30, 14–16:30), from your clients’ terms and the crews on the roster; door waits allow for trucks arriving in bunches. Breakdowns, weather and staff off sick are not predicted.";

        static double? PctOf(double? x) => x == null ? (double?)null : JsMath.Round(x.Value * 100);
        static string PctS(double? x) => x == null ? "null" : Js.S(JsMath.Round(x.Value * 100));
        static string Num(double x) => x >= 10 ? Js.S(JsMath.Round(x)) : Js.S(JsMath.Round(x * 10) / 10);
        static string ShiftName(ShiftId? sh) => sh != null ? Config.Staff.SHIFT_BY_ID[sh.Value].label.ToLowerInvariant() : "day";

        /// <summary>Can the site buy (another level of) this upgrade now, cash aside?</summary>
        public static bool UpgradeOpen(GameState s, UpgradeId id) => Sites.CanBuyUpgrade(s, id) && s.progress.level >= Upgrades.UPGRADE_BY_ID[id].requiresLevel;

        static DirectionQueue TopQueue(CapacityDimension d, Func<DirectionQueue, bool> pred)
        {
            if (d.queue == null) return null;
            var qs = d.queue.Filter(pred);
            qs.StableSort((a, b) => b.waitMinutes - a.waitMinutes);
            return qs.Count > 0 ? qs[0] : null;
        }

        static string RowNote(CapacityDimension d, GameState s)
        {
            if (!d.applicable)
                return d.id == CapacityId.sorting && s.building?.hub == true ? "no forklift lane: the sorters push the cages" : d.id == CapacityId.sorting || d.id == CapacityId.sorters ? "no sorting area" : "not applicable";
            if (d.noSupply == true)
                return d.id == CapacityId.storage ? "no room for its goods" : d.id == CapacityId.forklifts ? $"no operators ({ShiftName(d.shift)})" : d.id == CapacityId.sorters ? $"no sorters ({ShiftName(d.shift)})" : "none";
            switch (d.id)
            {
                case CapacityId.forklifts:
                    return s.staffing.roster.autoCrew ? "every forklift crewed" : $"{ShiftName(d.shift)} crew";
                case CapacityId.docks:
                {
                    // the share is truck time at the doors; a queue risk is a different thing and says so
                    var q = TopQueue(d, x => x.risk != QueueRisk.low);
                    return q != null ? $"{DoorWord(q)} queue {WaitText(q.waitMinutes)}" : "share of door time";
                }
                case CapacityId.sorting:
                    return "one forklift at a time";
                case CapacityId.sorters:
                    return $"{ShiftName(d.shift)} shift";
                case CapacityId.doorLanes:
                    return "busiest door · estimate";
                case CapacityId.charging:
                    return "estimate";
                case CapacityId.storage:
                    return "fill";
                default:
                    return "";
            }
        }

        static string RiskText(Risk r)
        {
            switch (r.kind)
            {
                case RiskKind.shiftShort:
                    return $"The {ShiftName(r.shift)} crew has {r.operators} operator{(r.operators == 1 ? "" : "s")} for {r.forklifts} forklifts.";
                case RiskKind.noSorters:
                    return $"Nobody sorts on the {ShiftName(r.shift)} shift: deliveries then go into the racks unscanned.";
                case RiskKind.chargeThreshold:
                    return $"Charging from {Js.S(JsMath.Round(r.threshold ?? 0))}% sends forklifts to the chargers often, and they can queue there.";
                case RiskKind.racksNearFull:
                    return $"The racks are {Js.S(JsMath.Round((r.fill ?? 0) * 100))}% full: every put-away takes longer from 90%.";
                case RiskKind.zoneFull:
                    return $"The {(r.zone == SlotZone.cold ? "cold room" : "hazard cage")} is full: {(r.zone == SlotZone.cold ? "chilled and frozen" : "hazardous")} deliveries wait for room.";
                case RiskKind.oneDoor:
                    return $"One door takes every {(r.direction == QueueDirection.inbound ? "delivery" : "order")}: in the rush trucks queue for it even below the mark.";
                case RiskKind.doorQueue:
                    return $"Trucks are likely to wait {WaitText(r.minutes ?? 0)} for {(r.doors == 1 ? "the" : "an")} {DoorWord(r.direction ?? QueueDirection.inbound, r.doors ?? 0, r.shared == true)} at the rush{(r.cause == QueueCause.bunching ? ": they come in bunches, so a door or two queues below the mark" : "")} (an estimate; slow loading or a full sorting area keeps doors busy longer).";
                default:
                    return "A breakdown in a lane shuts it until the repair.";
            }
        }

        /// <summary>The risk notes as the tab lists them: breakdowns go in the basis line, the door queues have lines of their own.</summary>
        static List<string> RiskLines(List<Risk> risks)
        {
            var doors = risks.Filter(r => r.kind == RiskKind.oneDoor);
            var o = new List<string>();
            foreach (var r in risks)
                if (r.kind != RiskKind.breakdowns && r.kind != RiskKind.oneDoor && r.kind != RiskKind.doorQueue) o.Add(RiskText(r));
            if (doors.Count == 2) o.Add("One door takes every delivery and one every order: in the rush trucks queue for them even below the mark.");
            else if (doors.Count == 1) o.Add(RiskText(doors[0]));
            return o;
        }

        static bool DeliveryDoor(Dock x) => x.conveyor == DockConveyor.fitted || (x.conveyor == null && x.mode != DockMode.outbound);
        static bool OrderDoor(Dock x) => x.conveyor == null && x.mode != DockMode.inbound;

        /// <summary>Why the bottleneck is the bottleneck, and what would help, from the forecast's own numbers.</summary>
        static (string why, string advice, List<CapacityAction> actions) Explain(GameState s, CapacityForecastResult f, CapacityDimension d)
        {
            var actions = new List<CapacityAction>();
            bool Up(UpgradeId id, string label)
            {
                if (UpgradeOpen(s, id)) actions.Add(new CapacityAction { kind = CapacityActionKind.upgrade, id = id, label = label });
                return UpgradeOpen(s, id);
            }
            var L = GetLayout(s);
            var docks = s.docks.Values;
            switch (d.id)
            {
                case CapacityId.forklifts:
                {
                    int n = s.forklifts.Count;
                    int crew = s.staffing.roster.autoCrew ? n : Math.Min(n, StaffSystem.Wanted(s, d.shift ?? ShiftId.day, StaffRole.@operator));
                    if (d.noSupply == true)
                    {
                        actions.Add(new CapacityAction { kind = CapacityActionKind.staff, label = "Staff tab" });
                        return ($"No operator is rostered on the {ShiftName(d.shift)} shift, so no forklift works then.", $"Roster operators for the {ShiftName(d.shift)} shift (Staff tab).", actions);
                    }
                    string why = $"{crew} crewed forklift{(crew == 1 ? "" : "s")} for about {Num(d.demandPerHour ?? 0)} pallet moves an hour at the {ShiftName(d.shift)} rush.";
                    if (crew < n)
                    {
                        actions.Add(new CapacityAction { kind = CapacityActionKind.staff, label = "Staff tab" });
                        return (why, $"Crew the forklifts you have: {crew} of {n} have an operator on the {ShiftName(d.shift)} shift (Staff tab). A forklift bought now would need one too.", actions);
                    }
                    bool more = Up(UpgradeId.buyForklift, "Buy a forklift");
                    bool kit = Up(UpgradeId.forkliftSpeed, "Speed kit");
                    return (why, more || kit ? $"{(more ? "Another forklift" : "The speed kit")} adds capacity{(more && kit ? ", and so does the speed kit" : "")}." : "The fleet is at its largest: the speed kit and fewer moves per pallet (a conveyor) are what is left.", actions);
                }
                case CapacityId.docks:
                {
                    int inbound = docks.Count(DeliveryDoor);
                    int outbound = docks.Count(OrderDoor);
                    // at a hub the two kinds of door are separate: the remedy is the kind that gives
                    bool hub = s.building?.hub == true;
                    var remedy = CapacityForecast.DoorRemedy(s, d);
                    bool more = Up(remedy, remedy == UpgradeId.inboundDock ? "Add an inbound door" : hub ? "Add a loading dock" : "Add a dock");
                    string doorWords = remedy == UpgradeId.inboundDock ? "Another inbound door takes another delivery at a time." : hub ? "Another loading dock takes another order at a time." : "Another dock adds a door open to both directions.";
                    // the queue that gives first, when the doors are named for it rather than for their share of the rush
                    var q = TopQueue(d, x => x.risk == QueueRisk.high);
                    if (q != null)
                    {
                        string word = DoorWord(q);
                        string why = q.cause == QueueCause.bunching
                            ? $"Trucks for the {(q.doors == 1 ? "" : $"{Js.S(q.doors)} ")}{word} are likely to wait {WaitText(q.waitMinutes)} each at the rush, though the doors are in use only about {PctS(d.utilisation)}% of it: clients' trucks come in bunches, and with {(q.doors == 1 ? "one door" : "few doors")} a bunch queues."
                            : $"The {word} {(q.doors == 1 ? "is" : "are")} in use about {PctS(q.utilisation)}% of the rush, so trucks queue: {WaitText(q.waitMinutes)} each.";
                        // a door kept to the other direction (not a conveyor door) can be opened to both
                        var other = q.direction == QueueDirection.inbound ? DockMode.outbound : DockMode.inbound;
                        // (a hub's doors are each kind for good: no door there is opened to both)
                        var swap = !hub && !q.shared ? docks.FindFirst(x => x.conveyor == null && x.mode == other) : null;
                        // orders queue while a second conveyor door takes deliveries only: one taken out loads orders too
                        var belt = q.direction == QueueDirection.outbound && swap == null ? SpareConveyorDock(s) : null;
                        var grow = !more ? Warehouse.NextSize(s) : null;
                        var parts = new List<string>
                        {
                            more ? doorWords : grow != null ? $"This building has no room for another {(remedy == UpgradeId.inboundDock ? "inbound door" : "dock")}: the next size ({grow.name}) has more doors." : "",
                            swap != null ? $"{DockName(swap)} is kept to {(other == DockMode.inbound ? "deliveries" : "orders")}: opened to both (its panel), it takes {(q.direction == QueueDirection.inbound ? "deliveries" : "orders")} too." : "",
                            belt != null ? ConveyorDoorTip(belt) : "",
                            "A dock checker at every door turns trucks round quicker.",
                            more || swap != null || belt != null ? "" : $"Otherwise weigh offers that add {(q.direction == QueueDirection.inbound ? "deliveries" : "orders")} at the rush.",
                        };
                        var at = docks.FindFirst(x => q.direction == QueueDirection.inbound ? DeliveryDoor(x) : OrderDoor(x));
                        if (at != null) actions.Add(new CapacityAction { kind = CapacityActionKind.look, entity = new EntityRef(EntityKind.dock, at.id), label = $"Show {DockName(at)}" });
                        return (why, string.Join(" ", parts.Filter(p => p != "")), actions);
                    }
                    {
                        string why = $"Trucks need the doors about {PctS(d.utilisation)}% of the rush: {docks.Count} door{(docks.Count == 1 ? "" : "s")}, {inbound} taking deliveries and {outbound} taking orders.";
                        bool typed = !hub && docks.Any(x => x.conveyor == null && x.mode != DockMode.any);
                        var parts = new List<string> { more ? doorWords : "", typed ? "A door set to one direction can be opened to both (its panel)." : "", "Quicker turnarounds come from a dock checker at every door." };
                        return (why, string.Join(" ", parts.Filter(p => p != "")), actions);
                    }
                }
                case CapacityId.sorting:
                {
                    double conveyed = f.pallets.conveyedShare;
                    string visits = Num(d.demandPerHour ?? 0);
                    string why = conveyed >= 0.999
                        ? $"The sorting area takes one forklift at a time, and every delivery leaves it by forklift for the racks: about {visits} visits an hour at the rush. Another forklift would queue for it."
                        : $"The sorting area takes one forklift at a time, and a delivery a forklift unloads goes in twice (dropped, then taken to the racks): about {visits} visits an hour at the rush. Another forklift would queue for it.";
                    var belt = docks.FindFirst(x => x.conveyor == null && x.mode != DockMode.outbound);
                    bool kit = Up(UpgradeId.forkliftSpeed, "Speed kit");
                    actions.Add(new CapacityAction { kind = CapacityActionKind.look, entity = new EntityRef(EntityKind.slot, L.sortSlotIds.Count > 0 ? L.sortSlotIds[0] : "SRT-1"), label = "Show the sorting area" });
                    var parts = new List<string>
                    {
                        conveyed < 0.999 && belt != null ? $"A conveyor at Dock {belt.number} (its panel) saves the drop: conveyed deliveries skip one visit." : "",
                        kit ? "The speed kit shortens each visit a little." : "",
                        "Beyond that it is close to what one sorting area can take: weigh offers that add deliveries.",
                    };
                    return (why, string.Join(" ", parts.Filter(p => p != "")), actions);
                }
                case CapacityId.sorters:
                {
                    bool hub = s.building?.hub == true;
                    string why = $"The sorters on the {ShiftName(d.shift)} shift scan {(hub ? "and push " : "")}about {Num(d.capacityPerHour ?? 0)} {(hub ? "cages" : "pallets")} an hour; its rush brings about {Num(d.demandPerHour ?? 0)}.";
                    actions.Add(new CapacityAction { kind = CapacityActionKind.staff, label = "Staff tab" });
                    bool auto = Up(UpgradeId.automatedSorting, "Automated sorting");
                    return (why, $"Put another sorter on the {ShiftName(d.shift)} shift (Staff tab){(auto ? ", or automated sorting doubles their pace" : "")}.", actions);
                }
                case CapacityId.doorLanes:
                {
                    string why = $"One forklift at a time works each door’s lane; the busiest door handles about {Num(d.demandPerHour ?? 0)} pallets an hour at the rush.";
                    bool more = Up(UpgradeId.extraDock, "Add a dock");
                    return (why, $"{(more ? "Another dock spreads the work over more lanes. " : "")}With Forklifts per door set to One (Settings, Operations), spare forklifts take other work instead of waiting at a busy door.", actions);
                }
                case CapacityId.charging:
                {
                    string why = $"The work takes about {Num(d.demandPerHour ?? 0)}% of a battery an hour, against about {Num(d.capacityPerHour ?? 0)}% the {s.chargers.Count} chargers put back.";
                    bool ch = Up(UpgradeId.fastCharger, "Forklift charger");
                    bool bat = Up(UpgradeId.forkliftBattery, "Battery upgrade");
                    return (why, ch || bat ? $"{(ch ? "Another, faster charger" : "")}{(ch && bat ? " or " : "")}{(bat ? "the battery upgrade" : "")} keeps more forklifts working." : "The chargers are at their best: a lower charge threshold (Settings) keeps forklifts off them longer.", actions);
                }
                default:
                {
                    if (d.noSupply == true)
                    {
                        Up(UpgradeId.coldRoom, "Cold room");
                        return ("Its goods need a part of the racks this site does not have.", "A cold room (Upgrades) takes chilled and frozen goods; otherwise this client cannot be served here.", actions);
                    }
                    bool more = Up(UpgradeId.expandedStorage, "Expanded storage");
                    return ($"The racks would be about {PctS(d.utilisation)}% full; from 90% every put-away takes longer.", more ? "Expanded storage adds rack lines; or let stock run down before signing." : "Let stock run down before signing more.", actions);
                }
            }
        }

        /// <summary>Limits the Contracts tab shows before "All limits" is opened.</summary>
        public const int SHORT_ROWS = 3;

        /// <summary>The rows to show with the list folded: the likely bottleneck, every limit at or past the mark, and the tightest others up to SHORT_ROWS.</summary>
        public static List<CapacityRow> ShortRows(List<CapacityRow> rows)
        {
            double At(CapacityRow r) => Math.Max(r.pct ?? -1, r.after ?? -1);
            var keep = new HashSet<CapacityId>();
            foreach (var r in rows) if (r.bottleneck || At(r) >= LOAD_MARK * 100) keep.Add(r.id);
            var byLoad = rows.Filter(x => x.pct != null);
            byLoad.StableSort((a, b) => At(b) - At(a));
            foreach (var r in byLoad)
            {
                if (keep.Count >= SHORT_ROWS) break;
                keep.Add(r.id);
            }
            return rows.Filter(r => keep.Contains(r.id));
        }

        /// <summary>The highest estimated limit above the named one, in whole percent (null when there is none).</summary>
        static CapacityDimension HigherEstimate(CapacityForecastResult f, CapacityDimension top)
        {
            double at = PctOf(top.utilisation) ?? 0;
            var above = f.dimensions.Filter(d => d.id != top.id && d.applicable && d.confidence == Confidence.estimated && (PctOf(d.utilisation) ?? -1) > at);
            above.StableSort((a, b) => b.utilisation.Value - a.utilisation.Value);
            return above.Count > 0 ? above[0] : null;
        }

        /// <summary>The forecast as the Contracts tab shows it.</summary>
        public static CapacityView View(GameState s, CapacityForecastResult f = null, CapacityForecastResult after = null)
        {
            f ??= CapacityForecast.Forecast(s);
            var shown = after ?? f;
            var rows = new List<CapacityRow>();
            foreach (var id in ORDER)
            {
                var d = f.Dim(id);
                var a = after?.Dim(id);
                double? pct = d.applicable ? PctOf(d.utilisation) : null;
                double? pa = a != null ? (a.applicable ? PctOf(a.utilisation) : null) : null;
                bool hasPa = a != null;
                double? which = hasPa && pa != null ? pa : pct;
                var tone = which == null ? Tone.neutral : LoadTone(which.Value / 100);
                var row = new CapacityRow { id = id, label = LIMIT_LABEL[id], pct = pct, tone = tone, note = RowNote(a ?? d, s), estimate = (a ?? d).confidence == Confidence.estimated, bottleneck = shown.bottleneck == id };
                if (after != null)
                {
                    row.hasAfter = true;
                    row.after = pa;
                }
                rows.Add(row);
            }
            double? overall = PctOf(shown.overall);
            var vt = overall == null ? Tone.neutral : LoadTone(overall.Value / 100);
            string label = overall == null ? "No clients yet" : vt == Tone.good ? "Room to grow" : vt == Tone.warn ? "Stretched" : "Overloaded";
            var top = shown.bottleneck != null ? shown.Dim(shown.bottleneck.Value) : null;
            var e = top != null ? Explain(s, shown, top) : ("", "", new List<CapacityAction>());
            // the status can be stretched by a door queue alone, every limit under the mark: the tone and the label follow it
            bool queued = shown.status == CapacityStatus.stretched && vt == Tone.good;
            var qTop = top?.id == CapacityId.docks ? TopQueue(top, q => q.risk == QueueRisk.high) : null;
            // an estimate names the limit only when clearly the tightest: one a little higher is said to be an estimate
            var higher = top != null ? HigherEstimate(shown, top) : null;
            string headline = top == null
                ? ""
                : qTop != null && (queued || vt != Tone.good)
                    ? $"Doors: trucks likely to queue for the {DoorWord(qTop)} at the rush ({WaitText(qTop.waitMinutes)} each)."
                    : $"{LIMIT_LABEL[top.id]} {PctS(top.utilisation)}%: {(vt == Tone.good ? "the tightest limit" : "the likely bottleneck")}{(higher != null ? $" ({LIMIT_LABEL[higher.id]} {PctS(higher.utilisation)}% is only an estimate)" : "")}.";
            var shownTone = queued ? Tone.warn : vt;
            return new CapacityView
            {
                overall = overall,
                tone = shownTone,
                label = queued ? "Stretched" : label,
                rows = rows,
                bottleneck = shown.bottleneck,
                headline = headline,
                why = e.Item1,
                advice = shownTone == Tone.good ? "" : e.Item2,
                actions = shownTone == Tone.good ? new List<CapacityAction>() : e.Item3,
                doorQueues = DoorQueueLines(shown),
                risks = RiskLines(shown.risks),
                basis = BASIS,
            };
        }

        /// <summary>An offer or renewal weighed: the view with it, and a line on what it does to the limits.</summary>
        public static OfferCapacity Offer(GameState s, ForecastChange change, CapacityForecastResult now = null)
        {
            now ??= CapacityForecast.Forecast(s);
            var after = CapacityForecast.Forecast(s, change);
            var view = View(s, now, after);
            var b = view.rows.FindFirst(r => r.bottleneck);
            var moved = view.rows.Filter(r => r.pct != null && r.after != null && r.after.Value - r.pct.Value >= 5);
            moved.StableSort((x, y) => (y.after ?? 0) - (x.after ?? 0));
            var others = moved.Filter(r => !r.bottleneck);
            if (others.Count > 2) others.RemoveRange(2, others.Count - 2);
            var topDim = b != null ? after.Dim(b.id) : null;
            var higher = view.tone == Tone.good && topDim != null ? HigherEstimate(after, topDim) : null;
            // a higher estimate beside it: the bottleneck is the tightest of the firmer figures
            string tightest = higher != null ? ", the tightest firm limit" : ", the tightest";
            string AfterS(CapacityRow r) => r.after == null ? "null" : Js.S(r.after.Value);
            string summary = b != null
                ? $"{b.label} {AfterS(b)}%{(view.tone == Tone.good ? tightest : ", likely the bottleneck")}{(others.Count > 0 ? $" · {string.Join(" · ", others.Map(r => $"{r.label} {AfterS(r)}%"))}" : "")}."
                : "";
            // another forklift does not ease a lane, a door or the sort benches: say so where it matters
            string notForklifts = view.tone != Tone.good && b != null && b.id != CapacityId.forklifts && b.id != CapacityId.charging && b.id != CapacityId.storage ? " Another forklift alone would not ease it." : "";
            return new OfferCapacity { view = view, summary = summary + notForklifts + QueueChange(now, after), tone = view.tone };
        }

        /// <summary>" Order door: wait a few minutes → about 9 min at the rush." where an offer takes a door queue to a medium or high risk, or adds 3+ minutes to one.</summary>
        public static string QueueChange(CapacityForecastResult now, CapacityForecastResult after)
        {
            List<DirectionQueue> Qs(CapacityForecastResult f) => f.Dim(CapacityId.docks)?.queue ?? new List<DirectionQueue>();
            var before = Qs(now);
            var parts = new List<string>();
            foreach (var q in Qs(after))
            {
                if (q.risk == QueueRisk.low) continue;
                var was = before.FindFirst(x => x.direction == q.direction);
                double a = was?.waitMinutes ?? 0;
                if (was != null && was.risk == q.risk && q.waitMinutes - a < 3) continue;
                string word = DoorWord(q);
                string line = $"{Upper(word)}: wait {WaitText(a)} → {WaitText(q.waitMinutes)} at the rush";
                if (!parts.Contains(line)) parts.Add(line);
            }
            return parts.Count > 0 ? $" {string.Join("; ", parts)} (estimate)." : "";
        }
    }
}
