using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.UiModel
{
    /// <summary>One button of the call to a customer: "+30 min · −$84", with what it does in its tooltip.</summary>
    public sealed class PromiseButton
    {
        public int minutes;
        public string label;
        public string hint;
    }

    /// <summary>
    /// The order panel's call to its customer (Systems/Promises): shown while the order is at risk of missing its time, or
    /// once a later time was agreed. Pure: state in, data out.
    /// </summary>
    public sealed class PromiseView
    {
        /// <summary>Anything to show at all.</summary>
        public bool show;
        /// <summary>The section's one line: what the call would do, or what was agreed.</summary>
        public string text;
        /// <summary>The note's tone: warn while it can still be asked, info once agreed or refused.</summary>
        public Tone tone;
        /// <summary>Why the customer would not agree now (the buttons are then off); null when it would.</summary>
        public string refusal;
        public List<PromiseButton> buttons = new List<PromiseButton>();
    }

    /// <summary>A client card's back orders switch (Systems/BackOrders): its line, its tooltip, and whether it is on.</summary>
    public sealed class BackOrderView
    {
        public bool on;
        public string text;
        public string hint;
    }

    /// <summary>An order's link to the back order that follows it, or to the order it follows (Systems/BackOrders).</summary>
    public sealed class BackOrderLink
    {
        /// <summary>"Back order", or "Back order of".</summary>
        public string label;
        /// <summary>The other order's id, and what the line says beside it.</summary>
        public string id;
        public string text;
        /// <summary>Whether the other order is still in the site's list (a link can be followed).</summary>
        public bool listed;
    }

    /// <summary>A dock panel's express door switch (Systems/ExpressDoor).</summary>
    public sealed class ExpressDoorView
    {
        public bool on;
        /// <summary>The line beside the switch, and the hint under it.</summary>
        public string text;
        public string hint;
        /// <summary>An express or rush order's truck due within the look-ahead (others are kept off it now).</summary>
        public bool due;
        /// <summary>Can it be switched on here (enough doors that load orders), or off when it is on.</summary>
        public bool can;
    }

    /// <summary>A forklift panel's work role (Systems/ForkliftRoles): the choice and what it means at the site now.</summary>
    public sealed class ForkliftRoleView
    {
        public ForkliftRole role;
        /// <summary>What the role gives the forklift, and a warning when a side of the work is left with no forklift (null when not).</summary>
        public string text;
        public string warning;
        /// <summary>The site's forklifts on each role: any work, goods in, goods out.</summary>
        public int[] counts = new int[3];
    }

    /// <summary>One product's line in the Stock tab's Reorder levels: its free pallets, its level and what the level is doing.</summary>
    public sealed class ReorderRow
    {
        public string sku;
        public string name;
        public int free;
        public int level;
        /// <summary>What it is doing, in a few words ("2 free · a delivery is coming"), and its tone.</summary>
        public string text;
        public Tone tone;
    }

    /// <summary>The Stock tab's Reorder levels section (Systems/ReorderLevels).</summary>
    public sealed class ReorderLevelsView
    {
        public List<ReorderRow> rows = new List<ReorderRow>();
        /// <summary>The section's aside: what the levels booked today.</summary>
        public string aside;
        public string hint;
    }

    /// <summary>Round 7's views (Config/Gameplay7) for the HUD.</summary>
    public static class Gameplay7Views
    {
        const double MIN = Balance.SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>A later time in words for a button: "30 min", "1 h", "1 h 30 min".</summary>
        public static string Minutes(int m) => m < 60 ? $"{m} min" : m % 60 == 0 ? $"{m / 60} h" : $"{m / 60} h {m % 60} min";

        /// <summary>
        /// Is it time to offer the call (Config.PROMISE): an order still at the site, its time not moved yet, that is late
        /// already, or due to leave within `offerWithin` minutes with its load not finished, or within `heldWithin` with
        /// something holding it up (OrderViews: short of stock, its truck waiting at a door or for one).
        /// </summary>
        public static bool PromiseDue(GameState s, Shipment sh)
        {
            if (!Promises.Applies(s, sh) || sh.agreed != null) return false;
            if (Describe.RunningLate(s, sh)) return true;
            if (sh.totalPallets > 0 && sh.loaded >= sh.totalPallets) return false;
            double left = Helpers.LeaveBy(sh) - s.time;
            if (left <= PROMISE.offerWithin * MIN) return true;
            return left <= PROMISE.heldWithin * MIN && OrderViews.Lines(s, sh).hold != null;
        }

        /// <summary>A dock panel's express door line (Systems/ExpressDoor); null for a door that cannot be one (it does not load orders).</summary>
        public static ExpressDoorView Express(GameState s, Dock d)
        {
            if (!ExpressDoor.Eligible(d)) return null;
            bool on = ExpressDoor.Kept(d);
            bool due = on && ExpressDoor.UrgentDue(s);
            bool enough = ExpressDoor.OrderDoors(s) >= EXPRESS_DOOR.minDoors;
            return new ExpressDoorView
            {
                on = on,
                due = due,
                can = on || enough,
                text = on ? (due ? "Express door: kept clear, an express or rush truck is due" : "Express door: open to any truck until an express or rush one is due") : enough ? "Express door: off" : $"Express door: needs {EXPRESS_DOOR.minDoors} doors that load orders",
                hint = $"An express door goes to express and rush orders and the trucks you prioritise before any other door, and their orders are staged at it. Other trucks use it last, and not at all while one of those is in the yard or due within {Js.S(EXPRESS_DOOR.lookaheadMinutes)} min, unless {EXPRESS_DOOR.openToQueue} or more trucks are waiting for a door. Your own door orders can still use it. A site needs {EXPRESS_DOOR.minDoors} or more doors that load orders to keep one.",
            };
        }

        /// <summary>The Stock tab's Reorder levels: every product a running client here keeps, with its free pallets and level.</summary>
        public static ReorderLevelsView Reorders(GameState s)
        {
            var v = new ReorderLevelsView();
            var inv = Helpers.ComputeInventory(s, Layout.Site.GetLayout(s));
            foreach (var sku in s.activeSkus)
            {
                // goods only: mail and parcels flow through to their vans
                if (!ReorderLevels.Levelled(sku)) continue;
                var e = inv[sku];
                int free = e != null ? System.Math.Max(0, e.pallets - e.reserved) : 0;
                int level = ReorderLevels.LevelOf(s, sku);
                var due = Helpers.InboundFor(s, sku);
                string refusal = level > 0 && free < level && due == null ? ReorderLevels.Refusal(s, sku) : null;
                var row = new ReorderRow { sku = sku, name = Data.Products.Product(sku).name, free = free, level = level };
                string has = $"{Format.Plural(free, "pallet")} free";
                if (level == 0) (row.text, row.tone) = ($"{has} · no level", Tone.neutral);
                else if (due != null) (row.text, row.tone) = ($"{has} · {due.id} is coming", Tone.info);
                else if (refusal != null) (row.text, row.tone) = ($"{has} · {refusal}", Tone.warn);
                else if (free < level && ReorderLevels.YardBacked(s)) (row.text, row.tone) = ($"{has} · held while the yard is backed up", Tone.warn);
                else if (free < level && s.reorders != null && s.reorders.day == s.day && s.reorders.booked >= REORDER_LEVEL.perDay) (row.text, row.tone) = ($"{has} · today's {REORDER_LEVEL.perDay} deliveries are booked", Tone.warn);
                else if (free < level) (row.text, row.tone) = ($"{has} · booking a delivery", Tone.warn);
                else (row.text, row.tone) = ($"{has} · a delivery is booked below {level}", Tone.good);
                v.rows.Add(row);
            }
            var b = s.reorders;
            int booked = b != null && b.day == s.day ? b.booked : 0;
            v.aside = booked > 0 ? $"{Format.Plural(booked, "delivery", "deliveries")} today · {Format.FmtMoney(b.fees)}" : "none booked today";
            v.hint = $"With a level set, the site books a delivery of the product (in about {Js.S(REORDER_LEVEL.etaMinutes)} min, {Format.FmtMoney(REORDER_LEVEL.fee)}) whenever fewer pallets than that are free in storage and none is already coming, bringing it {REORDER_LEVEL.over} over its level. One that would come between {Js.S(REORDER_LEVEL.nightFrom)}:00 and {Js.S(REORDER_LEVEL.nightTo)}:00 comes at {Js.S(REORDER_LEVEL.nightTo)}:00, at most {REORDER_LEVEL.perDay} are booked a day, and none while {REORDER_LEVEL.holdQueue} or more trucks wait for a door or a delivery cannot unload. The expedited Reorder on a short product is quicker and dearer.";
            return v;
        }

        /// <summary>A forklift panel's work role (Systems/ForkliftRoles).</summary>
        public static ForkliftRoleView Role(GameState s, Forklift f)
        {
            var v = new ForkliftRoleView { role = ForkliftRoles.RoleOf(f) };
            foreach (var x in s.forklifts.ValuesInPlace) v.counts[(int)ForkliftRoles.RoleOf(x)]++;
            v.text = v.role == ForkliftRole.goodsIn
                ? "Goods in: unloading deliveries, putting them away, moving stock and counts. It leaves picks and loading to the others."
                : v.role == ForkliftRole.goodsOut
                    ? "Goods out: picking orders and loading the trucks. It leaves deliveries and put-away to the others."
                    : "Any work: dispatch gives it whatever is most urgent, deliveries and orders alike.";
            v.warning = RoleWarning(s);
            return v;
        }

        /// <summary>A side of the work no forklift's role takes while jobs of it wait, in a sentence; null when none is.</summary>
        static string RoleWarning(GameState s)
        {
            int outJobs = ForkliftRoles.Unserved(s, true), inJobs = ForkliftRoles.Unserved(s, false);
            if (outJobs > 0) return $"No forklift here takes goods-out work: {Format.Plural(outJobs, "pick or load", "picks and loads")} wait. Put one on Any work or Goods out.";
            if (inJobs > 0) return $"No forklift here takes goods-in work: {Format.Plural(inJobs, "job")} of unloading and put-away wait. Put one on Any work or Goods in.";
            return null;
        }

        /// <summary>Round 7's lines for Needs attention (Views.Bottlenecks): a side of the work left with no forklift.</summary>
        public static List<Bottleneck> Issues(GameState s)
        {
            var o = new List<Bottleneck>();
            string role = RoleWarning(s);
            if (role != null)
            {
                var f = s.forklifts.Values.Find(x => ForkliftRoles.RoleOf(x) != ForkliftRole.any);
                o.Add(new Bottleneck { id = "roles", tone = Tone.warn, title = "A side of the work has no forklift", detail = role, entity = f != null ? new EntityRef(EntityKind.forklift, f.id) : null });
            }
            return o;
        }

        /// <summary>A client card's back orders line (Systems/BackOrders); null for a client not under contract here.</summary>
        public static BackOrderView BackOrder(GameState s, string contractId)
        {
            var c = s.contracts.active[contractId];
            if (c == null || c.status != ContractStatus.active) return null;
            bool on = BackOrders.On(c);
            return new BackOrderView
            {
                on = on,
                text = on ? "Back orders: the rest of a short order follows" : "Back orders: off, a short order drops the rest",
                hint = $"With back orders on, an order that has to leave short still leaves at its time, and the pallets it went without follow as a new order on a second truck ({Format.FmtMoney(BACK_ORDER.fee)}) once the stock is in. {c.client} pays for them when they arrive, and the short order costs half the reputation.",
            };
        }

        /// <summary>The order panel's line to its back order, or to the order it follows; null for any other order.</summary>
        public static BackOrderLink BackOrderOf(GameState s, Shipment sh)
        {
            if (sh == null) return null;
            if (sh.backOrder != null)
            {
                var b = s.shipments[sh.backOrder];
                return new BackOrderLink { label = "Back order", id = sh.backOrder, listed = b != null, text = b != null ? $"{Format.Plural(b.totalPallets, "pallet")} · {Describe.ShipmentStatusText(b, s)}" : "delivered" };
            }
            if (sh.backOrderOf != null)
            {
                var o = s.shipments[sh.backOrderOf];
                return new BackOrderLink { label = "Back order of", id = sh.backOrderOf, listed = o != null, text = "the rest of that order" };
            }
            return null;
        }

        /// <summary>The order panel's call to its customer for a later time (Promises).</summary>
        public static PromiseView Promise(GameState s, Shipment sh)
        {
            var v = new PromiseView();
            if (sh == null || sh.type != ShipmentType.outbound || sh.collection) return v;
            if (sh.agreed != null)
            {
                v.show = true;
                v.tone = Tone.info;
                v.text = $"{sh.customer} agreed a later time at {Format.ClockString(sh.agreed.at)}: due by {Format.ClockString(sh.deadline)} instead of {Format.ClockString(sh.agreed.was)}, for {Format.FmtMoney(sh.agreed.discount)} off. On time to it, it earns no on-time bonus and half the reputation.";
                return v;
            }
            if (!PromiseDue(s, sh)) return v;
            v.show = true;
            v.refusal = Promises.Refusal(s, sh);
            bool late = Describe.RunningLate(s, sh);
            v.tone = v.refusal == null ? Tone.warn : Tone.neutral;
            v.text = v.refusal ?? (late
                ? $"It will miss its time. Ring {sh.customer} for a later one: a discount now, instead of a late penalty of {Format.FmtMoney(sh.penalty)} and the reputation a late order costs."
                : $"Its leave-by time is close. If it will not make it, ring {sh.customer} for a later time: a discount now, instead of a late penalty of {Format.FmtMoney(sh.penalty)}.");
            foreach (var o in Promises.Options(sh))
            {
                v.buttons.Add(new PromiseButton
                {
                    minutes = o.minutes,
                    label = $"+{Minutes(o.minutes)} · −{Format.FmtMoney(o.discount)}",
                    hint = v.refusal ?? $"Due by {Format.ClockString(o.deadline)} (leave by {Format.ClockString(o.leaveBy)}) for {Js.S(JsMath.Round(o.share * 100))}% off the order. No on-time bonus on it.",
                });
            }
            return v;
        }
    }
}
