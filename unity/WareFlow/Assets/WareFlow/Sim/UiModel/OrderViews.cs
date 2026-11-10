using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.UiModel
{
    /// <summary>One line of an order as its panel shows it: the product, what the line asks for and where its pallets are.</summary>
    public sealed class OrderLine
    {
        public string sku;
        public string name;
        /// <summary>Pallets the line asks for (an inbound line: the pallets expected).</summary>
        public int needed;
        /// <summary>Outbound: pallets of the product reserved for the order (its palletIds of this product, as allocation counts them).</summary>
        public int allocated;
        /// <summary>Outbound: of those, standing by a dock door or in the holding strip.</summary>
        public int staged;
        /// <summary>Outbound: of those, on its truck.</summary>
        public int loaded;
        /// <summary>Outbound: pallets the stock could not cover (none until the order has been processed).</summary>
        public int @short;
        /// <summary>Inbound: pallets off the truck so far; null once that is no longer known (the truck went with part of the load).</summary>
        public int? received;
    }

    /// <summary>What holds an order up: stock it is short of, its truck at the door, or its truck waiting for a door.</summary>
    public enum OrderHoldKind { stock, truck, door }

    public sealed class OrderHold
    {
        public OrderHoldKind kind;
        public Tone tone;
        /// <summary>What holds the order up, in a sentence: "2 pallets short of Safety helmets: SHP-78466 brings it at 08:01."</summary>
        public string text;
        /// <summary>What the player can do about it, or what clears it ('' when there is nothing to add).</summary>
        public string hint;
        /// <summary>The booked delivery that brings the missing stock, to link to (null otherwise).</summary>
        public string inboundId;
        /// <summary>The product an expedited reorder (the ReorderSku command) would bring in: short, nothing booked, and one it takes.</summary>
        public string reorderSku;
        /// <summary>The truck or forklift at the root of it, to link to (null when there is none).</summary>
        public EntityRef cause;
    }

    public sealed class OrderLinesView
    {
        public string shipmentId;
        public bool inbound;
        /// <summary>Delivered, cancelled, or (outbound) its truck has pulled out: the lines' pallets went with it, so only `needed` counts.</summary>
        public bool gone;
        public List<OrderLine> lines = new List<OrderLine>();
        public int needed;
        public int allocated;
        public int staged;
        public int loaded;
        public int @short;
        /// <summary>Inbound: pallets off the truck, or null when a line's count is no longer known.</summary>
        public int? received;
        /// <summary>What holds it up now, or null when nothing does.</summary>
        public OrderHold hold;
    }

    /// <summary>One open order on the Overview's Orders list: who it is for, how far along it is, its clock and what holds it.</summary>
    public sealed class OrderBoardRow
    {
        public string id;
        public bool inbound;
        public Priority priority;
        /// <summary>The client's supplier it comes from, or the customer it goes to.</summary>
        public string party;
        /// <summary>"4/9": pallets off the truck (inbound) or aboard (outbound), of the order's total.</summary>
        public string pallets;
        /// <summary>Pallets moved over the order's total (0..1).</summary>
        public double progress;
        /// <summary>Its door ("Dock 2"), or '' while it has none.</summary>
        public string door;
        /// <summary>The status chip, short enough for a list row: "Unloading", "Delayed", "In transit", "Picking", "Confirmed".</summary>
        public string status;
        public Tone tone;
        /// <summary>"1 h 17 min left", "12 min late", "no deadline"; for a load still at the site, the time left to leave by.</summary>
        public string clock;
        public bool late;
        /// <summary>An outbound load whose truck has pulled out (Describe.OnItsWay): nothing at the site can change it now.</summary>
        public bool onWay;
        /// <summary>Game minutes left on its clock (negative once late; +infinity for a collection).</summary>
        public double left;
        /// <summary>What holds it up now, in a sentence (OrderViews.Lines), or null when nothing does.</summary>
        public string hold;
        public Tone holdTone;
        /// <summary>Its truck, while it has one on site or on the road.</summary>
        public string truckId;
    }

    /// <summary>The Orders list: every open order, the most urgent first, and the counts its heading shows.</summary>
    public sealed class OrderBoard
    {
        public List<OrderBoardRow> rows = new List<OrderBoardRow>();
        public int late;
        /// <summary>Not late yet, but something holds it up (short of stock, its truck stuck or waiting for a door).</summary>
        public int held;
    }

    /// <summary>The guided shift's express order after it has left the site: when it is due, then what it paid.</summary>
    public sealed class FirstOrderNews
    {
        public string shipmentId;
        /// <summary>Delivered and paid; false while it is on its way.</summary>
        public bool paid;
        /// <summary>On its way: it will reach the customer by its deadline. Paid: it did.</summary>
        public bool onTime;
        /// <summary>"SHP-78450 is on its way, arriving about 10:12", or "+$486 for SHP-78450, on time" / "..., 7 min late".</summary>
        public string title;
        /// <summary>What the customer pays for and the XP it earned, in a sentence or two.</summary>
        public string detail;
        /// <summary>On its way: when it reaches the customer. Paid: when it was delivered (sim seconds).</summary>
        public double at;
        public double earned;
        /// <summary>The XP the delivery booked (ShipmentSystem.ShipmentXp of how it went).</summary>
        public double xp;
        /// <summary>Late penalty and damage claims charged on delivery.</summary>
        public double charged;
        /// <summary>Game minutes past its deadline (0 on time).</summary>
        public double lateMinutes;
    }

    /// <summary>
    /// What an order's panel says about its lines (what each line asks for, has, has standing by the door and has
    /// aboard) and the one thing holding it up, with what can be done about it; and the guided shift's express order
    /// once it has left, while it is on its way and once it has paid. Read from the simulation's own state; nothing here
    /// changes it.
    /// </summary>
    public static class OrderViews
    {
        /// <summary>The guided shift's express order, as createInitialState books it for TRK-2489 (Tutorial.TUTORIAL_OUTBOUND_TRUCK).</summary>
        public const string FIRST_ORDER = "SHP-78450";

        /// <summary>An order's lines and what holds it up, for its panel.</summary>
        public static OrderLinesView Lines(GameState s, Shipment sh)
        {
            var L = GetLayout(s);
            bool inbound = sh.type == ShipmentType.inbound;
            bool finished = sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled;
            var v = new OrderLinesView { shipmentId = sh.id, inbound = inbound, gone = finished || (!inbound && Describe.OnItsWay(s, sh)) };
            var truck = !string.IsNullOrEmpty(sh.truckId) ? s.trucks[sh.truckId] : null;
            int received = 0;
            bool receivedKnown = true;
            foreach (var line in sh.lines)
            {
                var row = new OrderLine { sku = line.sku, name = Products.Product(line.sku).name, needed = line.pallets };
                if (inbound)
                {
                    // off the truck: what it brought less what is still aboard; once it has gone, only a full delivery is known line by line
                    if (truck != null) row.received = Math.Max(0, line.pallets - truck.cargo.Count(id => s.pallets[id]?.sku == line.sku));
                    else if (sh.status == ShipmentStatus.delivered && sh.picked >= sh.totalPallets) row.received = line.pallets;
                    if (row.received == null) receivedKnown = false;
                    else received += row.received.Value;
                }
                else if (!v.gone)
                {
                    // the pallets reserved for the line, counted as allocation counts them (shipmentSystem.allocate)
                    foreach (var id in sh.palletIds)
                    {
                        var p = s.pallets[id];
                        if (p == null || p.sku != line.sku) continue;
                        row.allocated++;
                        if (p.loc is PalletOnTruck) row.loaded++;
                        else if (p.loc is PalletInSlot ps)
                        {
                            var kind = L.slots[ps.slotId]?.kind;
                            if (kind == SlotKind.stage || kind == SlotKind.hold) row.staged++;
                        }
                    }
                    if (sh.released) row.@short = Math.Max(0, row.needed - row.allocated);
                }
                v.lines.Add(row);
                v.needed += row.needed;
                v.allocated += row.allocated;
                v.staged += row.staged;
                v.loaded += row.loaded;
                v.@short += row.@short;
            }
            if (inbound && receivedKnown) v.received = received;
            v.hold = Hold(s, sh, v, truck);
            return v;
        }

        /// <summary>
        /// Every open order (not delivered, not cancelled) for the Overview's Orders list, the most urgent first: the late
        /// ones still at the site (or on their way in), the latest first; then the ones something holds up; then the rest by
        /// the time left on their clocks (an outbound load still at the site counts down to its leave-by time, as its panel
        /// does); then the loads already on the road, which nothing at the site can change now; collections, which have no
        /// deadline, last of their group. Each row has what holds it up from the order's own panel (Lines), so the list and
        /// the panel never disagree.
        /// </summary>
        public static OrderBoard Board(GameState s)
        {
            var board = new OrderBoard();
            var keyed = new List<(OrderBoardRow row, int group)>();
            foreach (var sh in s.shipments.ValuesInPlace)
            {
                if (sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled) continue;
                bool inbound = sh.type == ShipmentType.inbound;
                var clock = Describe.Clock(s, sh);
                var hold = Lines(s, sh).hold;
                var truck = !string.IsNullOrEmpty(sh.truckId) ? s.trucks[sh.truckId] : null;
                int moved = inbound ? sh.picked : sh.loaded;
                bool onWay = Describe.OnItsWay(s, sh);
                string doorId = truck != null && !string.IsNullOrEmpty(truck.assignedDock) ? truck.assignedDock : sh.dockId ?? sh.plannedDock;
                var row = new OrderBoardRow
                {
                    id = sh.id,
                    inbound = inbound,
                    priority = sh.priority,
                    party = inbound ? sh.origin ?? "" : !string.IsNullOrEmpty(sh.customer) ? sh.customer : sh.destination ?? "",
                    pallets = $"{moved}/{sh.totalPallets}",
                    progress = sh.totalPallets > 0 ? Math.Min(1, (double)moved / sh.totalPallets) : 0,
                    door = onWay ? "" : Describe.DoorName(s, doorId),
                    status = ChipStatus(s, sh),
                    tone = Describe.ShipmentTone(sh, s),
                    clock = sh.collection ? "no deadline" : clock.countdown,
                    late = clock.late,
                    onWay = onWay,
                    left = sh.collection ? double.PositiveInfinity : clock.left,
                    hold = hold?.text,
                    holdTone = hold?.tone ?? Tone.neutral,
                    truckId = truck != null && truck.spawned ? truck.id : null,
                };
                if (row.late) board.late++;
                else if (hold != null) board.held++;
                keyed.Add((row, Group(row)));
            }
            keyed.StableSort((a, b) => a.group != b.group ? a.group - b.group : Compare(a.row.left, b.row.left));
            foreach (var k in keyed) board.rows.Add(k.row);
            return board;
        }

        /// <summary>
        /// Where a row stands in the list: 0 late and still to be dealt with here, 1 held up, 2 on track here, 3 on the road
        /// (late or not: nothing at the site can change it now).
        /// </summary>
        public static int Group(OrderBoardRow r) => r.onWay ? 3 : r.late ? 0 : r.hold != null ? 1 : 2;

        /// <summary>
        /// The status as a list row's chip has room for it: an order still "Order confirmed" is "Picking" once its picking
        /// has been released, "Confirmed" before; otherwise the order's own status (Describe.ShipmentStatusText, "Delayed" once late).
        /// </summary>
        public static string ChipStatus(GameState s, Shipment sh) =>
            sh.status == ShipmentStatus.orderConfirmed && !Describe.RunningLate(s, sh) ? (sh.released ? "Picking" : "Confirmed") : Describe.ShipmentStatusText(sh, s);

        /// <summary>Time left, least first (an infinite one, a collection's, last).</summary>
        static double Compare(double a, double b) => a == b ? 0 : double.IsPositiveInfinity(a) ? 1 : double.IsPositiveInfinity(b) ? -1 : a - b;

        /// <summary>The one thing holding an order up: stock it is short of first, then its truck at the door, then its truck waiting for one.</summary>
        static OrderHold Hold(GameState s, Shipment sh, OrderLinesView v, Truck t)
        {
            if (v.gone) return null;
            if (v.@short > 0) return StockHold(s, v);
            if (t == null || !t.spawned) return null;
            var truckRef = new EntityRef(EntityKind.truck, t.id);
            string door = Describe.DoorName(s, t.assignedDock);
            if (Helpers.IsDockedStatus(t))
            {
                // only once its load has stalled (dockSystem: no progress for a while), not for the relay of a door at work
                if (t.status != TruckStatus.waiting || string.IsNullOrEmpty(t.assignedDock)) return null;
                // its door out of action: back when the fault runs out, or sooner for a repair (Repair now in the dock's panel)
                var at = s.docks[t.assignedDock];
                if (at?.status == DockStatus.offline)
                    return new OrderHold
                    {
                        kind = OrderHoldKind.truck, tone = Tone.bad, text = $"{t.id} is waiting at {door}, which is offline.",
                        hint = at.works != null ? $"The works at the door end at {Format.ClockString(at.offlineUntil)}."
                            : Helpers.DockRepairing(s, at) ? $"It is back at {Format.ClockString(at.offlineUntil)}." : $"It is back at {Format.ClockString(at.offlineUntil)}, or sooner with Repair now ({Format.FmtMoney(EventSystem.DockRepairCost(s))}) in the dock's panel.",
                        cause = new EntityRef(EntityKind.dock, at.id),
                    };
                // the dock's own wait (a forklift on its load held up, its jobs held back), else the truck's note
                var w = Waiting.DockWait(s, t.assignedDock);
                if (w != null) return new OrderHold { kind = OrderHoldKind.truck, tone = w.tone, text = $"{t.id} at {door}: {Lead(w.title)}.", hint = Join(w.detail, w.action), cause = w.cause ?? truckRef };
                // "Waiting" alone says nothing more than the sentence does
                bool says = !string.IsNullOrEmpty(t.note) && t.note != "Waiting";
                return new OrderHold { kind = OrderHoldKind.truck, tone = Tone.warn, text = says ? $"{t.id} is waiting at {door}: {Lead(t.note)}." : $"{t.id} is waiting at {door}.", hint = "", cause = truckRef };
            }
            bool atGate = t.status == TruckStatus.waitingAtGate && t.checkedIn;
            if (t.status != TruckStatus.queued && !atGate) return null;
            var tone = Describe.RunningLate(s, sh) ? Tone.warn : Tone.info;
            string where = atGate ? "at the gate" : "in staging";
            if (t.hold) return new OrderHold { kind = OrderHoldKind.door, tone = tone, text = $"{t.id} is on hold {where}.", hint = "Release the hold in its panel to let it take a door.", cause = truckRef };
            if (!string.IsNullOrEmpty(t.assignedDock))
            {
                var d = s.docks[t.assignedDock];
                var other = d != null && !string.IsNullOrEmpty(d.truckId) && d.truckId != t.id ? s.trucks[d.truckId] : null;
                if (d?.status == DockStatus.offline)
                    return new OrderHold { kind = OrderHoldKind.door, tone = Tone.warn, text = $"{t.id} is booked for {door}, which is offline.", hint = "Give it another dock in its panel.", cause = truckRef };
                return new OrderHold { kind = OrderHoldKind.door, tone = tone, text = other != null ? $"{t.id} is queued for {door} behind {other.id}." : $"{t.id} is queued for {door}.", hint = "", cause = truckRef };
            }
            // with the autopilot off, or a truck the guided shift keeps for the player, only the player can dock it
            if (!s.settings.autopilot || ProgressionSystem.KeptForThePlayer(s, t))
            {
                // the door its order is staged at saves the forklifts a trip (the truck panel's note says the same)
                var planned = !v.inbound && !string.IsNullOrEmpty(sh.plannedDock) && s.docks[sh.plannedDock] != null ? sh.plannedDock : null;
                return new OrderHold
                {
                    kind = OrderHoldKind.door, tone = tone, text = $"{t.id} is waiting {where} for you to give it a door.",
                    hint = planned != null ? $"Its order is staged at {Describe.DoorName(s, planned)}: assign it there in its panel." : "Assign it a free dock in its panel.",
                    cause = truckRef,
                };
            }
            // the autopilot has it: held back while the racks are too full to unload, or simply waiting for a door to come free
            string text = t.waitCause == DelayCause.storage && !string.IsNullOrEmpty(t.note) ? $"{t.id} is waiting {where}: {Lead(t.note)}." : $"{t.id} is waiting {where} for a free door.";
            return new OrderHold { kind = OrderHoldKind.door, tone = tone, text = text, hint = "The yard autopilot docks it as soon as one is free.", cause = truckRef };
        }

        /// <summary>
        /// The order is short: of the lines short, one with nothing booked to bring it first (that is the one the player can
        /// act on), else the first. A booked delivery is named with when it comes; stock already off a truck is on its way
        /// into the racks; otherwise an expedited reorder, with its fee, where the reorder would be taken.
        /// </summary>
        static OrderHold StockHold(GameState s, OrderLinesView v)
        {
            OrderLine pick = null;
            Shipment booked = null;
            foreach (var row in v.lines)
            {
                if (row.@short <= 0) continue;
                var bringing = Helpers.InboundFor(s, row.sku);
                if (pick == null || (booked != null && bringing == null))
                {
                    pick = row;
                    booked = bringing;
                }
            }
            string what = $"{Format.Plural(pick.@short, "pallet")} short of {pick.name}";
            if (booked != null)
            {
                var bt = !string.IsNullOrEmpty(booked.truckId) ? s.trucks[booked.truckId] : null;
                double eta = bt != null ? bt.eta : booked.eta;
                string when = bt != null && Helpers.IsOnSite(bt) ? "brings it and is at the site now" : eta > s.time ? $"brings it at {Format.ClockString(eta)}" : "brings it and is due now";
                return new OrderHold
                {
                    kind = OrderHoldKind.stock, tone = Tone.warn, text = $"{what}: {booked.id} {when}.",
                    // short orders share stock as it comes in (rack stock by booking order, a hub's sorted cages to the order that must leave soonest)
                    hint = "Short orders share its pallets as they come in, so this one may wait for a later delivery.",
                    inboundId = booked.id,
                    cause = bt != null && bt.spawned ? new EntityRef(EntityKind.truck, bt.id) : null,
                };
            }
            // off a truck already (in the sort lanes, on the conveyor or the forks): no delivery to book
            if (ComingIn(s, pick.sku))
                return new OrderHold { kind = OrderHoldKind.stock, tone = Tone.warn, text = $"{what}: more of it is on its way into the racks.", hint = "Short orders share it as it comes in, so this one may wait for a later delivery." };
            // the rules the reorder command checks before it takes the fee
            var pr = Products.Product(pick.sku);
            string hint;
            string reorder = null;
            if (!s.activeSkus.Contains(pick.sku)) hint = "No client here takes it any more, so it cannot be reordered: its truck can leave part-loaded.";
            else if (pr.storage == StorageType.cold && !Sites.EffectiveFixtures(s).coldRoom) hint = "Build a cold room (Upgrades) to reorder it.";
            // and the credit line, as the command does: no button the command would refuse
            else if (Blockers.CreditBlocker(Helpers.CreditLeft(s), ECONOMY.reorderFee) is string broke) hint = $"Reordering it costs ${Js.S(ECONOMY.reorderFee)}. {broke}";
            else
            {
                hint = $"Reorder it for ${Js.S(ECONOMY.reorderFee)}: an expedited delivery brings it.";
                reorder = pick.sku;
            }
            return new OrderHold { kind = OrderHoldKind.stock, tone = Tone.warn, text = $"{what}, and no delivery of it is booked.", hint = hint, reorderSku = reorder };
        }

        /// <summary>
        /// The guided shift's express order once it has left the site: on its way, with when it should reach the customer;
        /// delivered, with what it paid, on time or how late, and the XP it earned. Null in a career that did not play the
        /// guided shift as far as sending the order (a quick start, or one skipped before), while the order is still at the
        /// site, and once it has been cancelled or dropped from the shipment list.
        /// </summary>
        public static FirstOrderNews FirstOrder(GameState s)
        {
            var tut = s.tutorial;
            if (tut == null || !(tut.active || tut.done) || tut.step < Tutorial.TUTORIAL_STEP.load) return null;
            var sh = s.shipments[FIRST_ORDER];
            if (sh == null || sh.type != ShipmentType.outbound || sh.status == ShipmentStatus.cancelled) return null;
            if (sh.status == ShipmentStatus.delivered)
            {
                double fraction = sh.totalPallets != 0 ? (double)sh.loaded / sh.totalPallets : 1;
                bool onTime = !sh.late;
                double at = sh.steps.delivered ?? s.time;
                double lateBy = onTime ? 0 : Math.Max(1, JsMath.Round(Format.GameMinutes(at - sh.deadline)));
                double xp = ShipmentSystem.ShipmentXp(sh, onTime, fraction);
                string paid = fraction < 0.999
                    ? $"{sh.loaded} of its {Format.Plural(sh.totalPallets, "pallet")} went, so {sh.customer} paid for those."
                    : onTime ? $"{sh.customer} paid on delivery, with the bonus for arriving on time." : $"{sh.customer} paid on delivery, without the on-time bonus.";
                string charged = sh.penaltyCharged > 0 ? $" Penalties and claims: −${Format.FmtInt(sh.penaltyCharged)}." : "";
                string earnedXp = xp > 0 ? $" +{Format.FmtInt(xp)} XP." : "";
                return new FirstOrderNews
                {
                    shipmentId = sh.id, paid = true, onTime = onTime,
                    title = $"+${Format.FmtInt(sh.revenueEarned)} for {sh.id}, {(onTime ? "on time" : $"{Js.S(lateBy)} min late")}",
                    detail = $"{paid}{charged}{earnedXp}",
                    at = at, earned = sh.revenueEarned, xp = xp, charged = sh.penaltyCharged, lateMinutes = lateBy,
                };
            }
            if (!Describe.OnItsWay(s, sh)) return null;
            var clock = Describe.Clock(s, sh);
            double due = clock.eta ?? sh.deliverAt;
            bool late = clock.late;
            return new FirstOrderNews
            {
                shipmentId = sh.id, paid = false, onTime = !late,
                title = $"{sh.id} is on its way, arriving about {Format.ClockString(due)}",
                detail = late
                    ? $"It reaches {sh.customer} after its {Format.ClockString(sh.deadline)} deadline, so a late penalty comes off what it pays."
                    : $"{sh.customer} pays when it arrives, with a bonus for being there by {Format.ClockString(sh.deadline)}.",
                at = due,
            };
        }

        /// <summary>
        /// A pallet of the product off its truck and not yet in the racks (on a conveyor, in a sort lane, at a door, at the
        /// repack bench, on the forks or with a sorter) and not an order's: put away, it can be allocated. A pallet still
        /// on a truck is left out (a booked delivery is named by Helpers.InboundFor; a truck turned away takes its load).
        /// </summary>
        static bool ComingIn(GameState s, string sku)
        {
            var L = GetLayout(s);
            foreach (var p in s.pallets.ValuesInPlace)
            {
                if (p.sku != sku || p.loc is PalletOnTruck) continue;
                if (!string.IsNullOrEmpty(p.shipmentId) && s.shipments[p.shipmentId]?.type == ShipmentType.outbound) continue;
                if (p.loc is PalletOnConveyor || p.loc is PalletWithStaff) return true;
                if (p.loc is PalletInSlot ps)
                {
                    var def = L.slots[ps.slotId];
                    if (def != null && def.kind != SlotKind.rack) return true;
                }
                else if (p.loc is PalletOnForklift && !Helpers.InRackMove(s, L, p)) return true;
            }
            return false;
        }

        /// <summary>A reason as the second half of a sentence: its first word in lower case, unless it is a name ("FL-02", "Dock 3").</summary>
        static string Lead(string t)
        {
            if (string.IsNullOrEmpty(t) || t.Length < 2 || !char.IsUpper(t[0]) || !char.IsLower(t[1])) return t;
            if (t.StartsWith("Dock ", StringComparison.Ordinal) || t.StartsWith("Inbound door", StringComparison.Ordinal)) return t;
            return char.ToLowerInvariant(t[0]) + t.Substring(1);
        }

        static string Join(string a, string b) => string.IsNullOrEmpty(b) ? a ?? "" : string.IsNullOrEmpty(a) ? b : $"{a} {b}";
    }
}
