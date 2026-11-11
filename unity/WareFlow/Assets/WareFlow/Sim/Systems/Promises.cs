using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Systems
{
    /// <summary>One later time a customer can be asked for: game minutes, the share of the order's value and the dollars it takes off.</summary>
    public sealed class PromiseOption
    {
        public int minutes;
        public double share;
        public double discount;
        /// <summary>The deadline it would give (delivery at the customer, sim time), and the leave-by time with it.</summary>
        public double deadline;
        public double leaveBy;
    }

    /// <summary>
    /// Asking a customer for a later time (round 7, Config.PROMISE). An outbound order still at the site can have its time
    /// moved once, by a call to its customer: the deadline (and its truck's) moves on by the minutes agreed and the order's
    /// value comes down by the discount there and then. The client agrees unless the order is a rush, the client is already
    /// unhappy with the service (an open service warning), or it has agreed PROMISE.perClientDay later times at the site
    /// today. ShipmentSystem then pays no on-time bonus on it and half the on-time reputation, and counts no perfect order.
    /// Nothing here draws from the game's random stream.
    /// </summary>
    public static class Promises
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>The share of the order's value a later time of PROMISE.minutes[i] takes off (twice as much for an express order).</summary>
        public static double Share(Shipment sh, int i) => PROMISE.discount[i] * (sh.priority == Priority.express ? PROMISE.expressFactor : 1);

        /// <summary>The later times this order's customer could be asked for, with what each takes off.</summary>
        public static List<PromiseOption> Options(Shipment sh)
        {
            var o = new List<PromiseOption>();
            for (int i = 0; i < PROMISE.minutes.Length; i++)
            {
                double share = Share(sh, i);
                double deadline = sh.deadline + PROMISE.minutes[i] * MIN;
                o.Add(new PromiseOption
                {
                    minutes = PROMISE.minutes[i],
                    share = share,
                    discount = JsMath.Round(sh.revenue * share),
                    deadline = deadline,
                    leaveBy = deadline - sh.transitTime - EXIT_ALLOWANCE,
                });
            }
            return o;
        }

        /// <summary>Later times the order's client has agreed to at this site today.</summary>
        public static int AgreedToday(GameState s, string client)
        {
            var b = s.promises;
            if (b == null || b.day != s.day || client == null) return 0;
            return b.byClient.TryGetValue(client, out var n) ? n : 0;
        }

        /// <summary>
        /// Is the order one whose time could be moved at all: an outbound order, not a collection, still at the site? Its
        /// panel and menu show the call only for these.
        /// </summary>
        public static bool Applies(GameState s, Shipment sh) =>
            sh != null && sh.type == ShipmentType.outbound && !sh.collection &&
            sh.status != ShipmentStatus.delivered && sh.status != ShipmentStatus.cancelled && !Describe.OnItsWay(s, sh);

        /// <summary>Why the customer would not agree a later time for this order now, in words; null when it would.</summary>
        public static string Refusal(GameState s, Shipment sh)
        {
            if (sh == null) return "Unknown order.";
            if (sh.type != ShipmentType.outbound) return "Only an order's time can be moved: a delivery's unloading time is the supplier's.";
            if (sh.collection) return "A collection has no deadline to move.";
            if (sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled) return $"{sh.id} is finished.";
            if (Describe.OnItsWay(s, sh)) return $"{sh.id} is on its way: too late to change its time.";
            if (sh.agreed != null) return $"{sh.customer} has already agreed a later time for {sh.id}.";
            if (sh.priority == Priority.rush) return $"A rush order is wanted now: {sh.customer} will not wait for it.";
            var c = !string.IsNullOrEmpty(sh.contractId) ? s.contracts.active[sh.contractId] : null;
            if (c != null && c.warnedAt >= 0) return $"{c.client} is already unhappy with the service and will not agree to a later time.";
            int n = AgreedToday(s, sh.customer);
            if (n >= PROMISE.perClientDay) return $"{sh.customer} has agreed {Format.Plural(n, "later time")} today and will not agree another before tomorrow.";
            return null;
        }

        /// <summary>
        /// Ring the customer and agree a later time of `minutes` (one of PROMISE.minutes) for an order: its deadline and its
        /// truck's move on, the discount comes off its value, and the day's book counts it. Returns why not, or null.
        /// </summary>
        public static string Agree(SimContext ctx, string shipmentId, int minutes)
        {
            var s = ctx.s;
            var sh = s.shipments[shipmentId];
            string why = Refusal(s, sh);
            if (why != null) return why;
            int i = Array.IndexOf(PROMISE.minutes, minutes);
            if (i < 0) return $"Ask for {string.Join(" or ", Array.ConvertAll(PROMISE.minutes, m => Format.FmtDuration(m)))} more.";
            var opt = Options(sh)[i];
            double was = sh.deadline;
            sh.deadline = opt.deadline;
            var t = !string.IsNullOrEmpty(sh.truckId) ? s.trucks[sh.truckId] : null;
            if (t != null)
            {
                t.deadline += opt.deadline - was;
                // a truck under the player's orders that had missed its departure is told again if it misses the new one
                t.missedDepartureNoticed = null;
            }
            sh.revenue = Math.Max(0, sh.revenue - opt.discount);
            sh.agreed = new AgreedTime { was = was, at = s.time, minutes = minutes, discount = opt.discount };
            var b = s.promises;
            if (b == null || b.day != s.day) b = s.promises = new PromiseBook { day = s.day };
            b.byClient[sh.customer] = (b.byClient.TryGetValue(sh.customer, out var n) ? n : 0) + 1;
            b.count++;
            b.discounts += opt.discount;
            Helpers.Record(ctx, NotificationSeverity.info, $"{sh.customer} agreed a later time for {sh.id}",
                $"Due at {sh.destination} by {Format.ClockString(sh.deadline)} instead of {Format.ClockString(was)}, so it leaves by {Format.ClockString(Helpers.LeaveBy(sh))}. {Format.FmtMoney(opt.discount)} off the order.",
                new EntityRef(EntityKind.shipment, sh.id));
            return null;
        }

        /// <summary>The share of an on-time shipment's reputation this order earns on time (PROMISE.reputationShare once its time was moved).</summary>
        public static double OnTimeReputationShare(Shipment sh) => sh.agreed != null ? PROMISE.reputationShare : 1;

        /// <summary>Does the order earn the on-time bonus when it is on time? Not once its time was moved.</summary>
        public static bool EarnsOnTimeBonus(Shipment sh) => sh.agreed == null;
    }
}
