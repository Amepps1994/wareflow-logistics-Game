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

    /// <summary>Round 7's views (Config/Gameplay7) for the HUD.</summary>
    public static class Gameplay7Views
    {
        const double MIN = Balance.SIM_SECONDS_PER_GAME_MINUTE;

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
                    label = $"+{Format.FmtDuration(o.minutes)} · −{Format.FmtMoney(o.discount)}",
                    hint = v.refusal ?? $"Due by {Format.ClockString(o.deadline)} (leave by {Format.ClockString(o.leaveBy)}) for {Js.S(JsMath.Round(o.share * 100))}% off the order. No on-time bonus on it.",
                });
            }
            return v;
        }
    }
}
