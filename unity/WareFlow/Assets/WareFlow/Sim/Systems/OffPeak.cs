using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Contracts;

namespace WareFlow.Sim.Systems
{
    public sealed class OffPeakResult
    {
        public bool ok;
        public string message;
    }

    /// <summary>
    /// Off-peak deliveries (the original `systems/offPeak.ts`): the player agrees with a client that its deliveries avoid
    /// the rush hours, for OFF_PEAK.discount less a pallet. The client then books no delivery that would arrive in the
    /// rush: a booking that falls due in the window before it waits until the window ends, by as much as it was into the
    /// window; and the client books a little faster at the other hours (OFF_PEAK_RATE_MEAN). A change of agreement takes
    /// effect at the next midnight. With no agreement the booking code runs exactly as before.
    /// </summary>
    public static class OffPeak
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>The booking windows (hours of the day) that would bring a delivery in the rush: [rush start − latest arrival, rush end − earliest).</summary>
        public static readonly double[][] CLOSED_BOOKING = Closed();

        static double[][] Closed()
        {
            var o = new double[TRAFFIC.rushHours.Length][];
            for (int i = 0; i < o.Length; i++) o[i] = new[] { TRAFFIC.rushHours[i][0] - OFF_PEAK.arriveWithin / 60, TRAFFIC.rushHours[i][1] - OFF_PEAK.arriveAfter / 60 };
            return o;
        }

        /// <summary>The closed booking window an hour falls in, if any.</summary>
        static double[] ClosedAt(double h)
        {
            foreach (var w in CLOSED_BOOKING) if (h >= w[0] && h < w[1]) return w;
            return null;
        }

        /// <summary>The day's average booking rate for an off-peak client: as RATE_MEAN, with the closed windows at nothing.</summary>
        public static readonly double OFF_PEAK_RATE_MEAN = RateMeanOffPeak();

        static double RateMeanOffPeak()
        {
            double sum = 0;
            for (int i = 0; i < 24 * 4; i++) sum += ClosedAt(i / 4.0) != null ? 0 : RateAt(i / 4.0);
            return sum / (24 * 4);
        }

        /// <summary>Rate at this hour against the day's average, for a client's deliveries (what the Dock schedule's bands read).</summary>
        public static double DeliveryRateFactor(bool offPeak, double hour, double rateMean)
        {
            if (!offPeak) return RateAt(hour) / rateMean;
            // arrivals in the rush come from bookings in the closed windows: none; the rest a little busier
            double booked = ((hour - OFF_PEAK.arriveAfter / 60 - (OFF_PEAK.arriveWithin - OFF_PEAK.arriveAfter) / 120) % 24 + 24) % 24;
            return ClosedAt(booked) != null ? 0 : RateAt(hour) / OFF_PEAK_RATE_MEAN;
        }

        /// <summary>Is the agreement in force for this contract now?</summary>
        public static bool OffPeakOn(Contract c) => c.terms.offPeak == true;

        /// <summary>
        /// A contract's delivery booking falls due at `now`: if its agreement is in force and the booking would bring the
        /// truck in the rush, the sim time the booking waits for instead; otherwise null (book now).
        /// </summary>
        public static double? DeferDelivery(Contract c, double now)
        {
            if (c.terms.offPeak != true) return null;
            double due = Math.Min(now, c.nextInAt);
            var w = ClosedAt(Format.HourOf(due));
            if (w == null) return null;
            // after the window, as far into it as this booking was due (the window's length later), so the clients stay spread
            return due + (w[1] - w[0]) * 60 * MIN;
        }

        /// <summary>Midnight after this sim time.</summary>
        public static double NextMidnight(double time) => time + (24 - Format.HourOf(time)) * 60 * MIN;

        /// <summary>An agreement asked for takes effect when its midnight has come (ScheduleSystem calls this before booking).</summary>
        public static void ApplyOffPeakChange(Contract c, double now)
        {
            var ch = c.offPeakChange;
            if (ch == null || now < ch.at) return;
            if (ch.on) c.terms.offPeak = true;
            else c.terms.offPeak = null;
            c.offPeakChange = null;
        }

        /// <summary>Agree off-peak deliveries with a client, or go back to any time: from the next midnight.</summary>
        public static OffPeakResult SetOffPeak(GameState s, string contractId, bool on)
        {
            var c = s.contracts.active[contractId];
            if (c == null || c.status != ContractStatus.active) return new OffPeakResult { ok = false, message = "That client is not under contract here." };
            if (c.terms.inPerDay <= 0) return new OffPeakResult { ok = false, message = $"{c.client} sends no deliveries." };
            bool now = c.terms.offPeak == true;
            if (now == on && c.offPeakChange == null) return new OffPeakResult { ok = true, message = on ? $"{c.client} already delivers off-peak." : $"{c.client} already delivers at any time." };
            if (now == on)
            {
                // a change asked for and taken back before it began
                c.offPeakChange = null;
                return new OffPeakResult { ok = true, message = $"{c.client} stays {(on ? "off-peak" : "at any time")}." };
            }
            double at = NextMidnight(s.time);
            c.offPeakChange = new OffPeakChange { on = on, at = at };
            double pct = JsMath.Round(OFF_PEAK.discount * 100);
            return new OffPeakResult
            {
                ok = true,
                message = on
                    ? $"From {Format.ClockString(at)} (midnight), {c.client}'s deliveries avoid {RushWords()}, for {Js.S(pct)}% less a pallet."
                    : $"From {Format.ClockString(at)} (midnight), {c.client} delivers at any time again, at the full rate.",
            };
        }

        /// <summary>"09:00–11:30 and 14:00–16:30".</summary>
        public static string RushWords()
        {
            string T(double h) => $"{Js.Pad((int)Math.Floor(h), 2)}:{Js.Pad((int)JsMath.Round((h % 1) * 60), 2)}";
            var parts = new List<string>();
            foreach (var r in TRAFFIC.rushHours) parts.Add($"{T(r[0])}–{T(r[1])}");
            return string.Join(" and ", parts);
        }
    }
}
