using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/offPeak.test.ts: off-peak deliveries (systems/offPeak), agreed from the next midnight.</summary>
    public class OffPeakTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        static bool InRush(double h) => Contracts.TRAFFIC.rushHours.Any(r => h >= r[0] && h < r[1]);

        static Contract WithDeliveries(SimHarness h) => h.s.contracts.active.Find(x => x.status == ContractStatus.active && x.terms.inPerDay > 0);

        [Fact(DisplayName = "the closed booking windows are the rush less the 20–34 minutes a delivery takes to come")]
        public void TheClosedBookingWindowsAreTheRushLessTheMinutesADeliveryTakesToCome()
        {
            var closed = OffPeak.CLOSED_BOOKING.Map(w => new[] { JsMath.Round(w[0] * 60), JsMath.Round(w[1] * 60) });
            var rush = Contracts.TRAFFIC.rushHours.Map(w => new[] { JsMath.Round(w[0] * 60 - OFF_PEAK.arriveWithin), JsMath.Round(w[1] * 60 - OFF_PEAK.arriveAfter) });
            Assert.Equal(rush, closed);
            Assert.True(OffPeak.OFF_PEAK_RATE_MEAN > 0 && OffPeak.OFF_PEAK_RATE_MEAN < 1.25);
        }

        [Fact(DisplayName = "an agreement starts at midnight; then the client delivers outside the rush, about as often, for the discount")]
        public void AnAgreementStartsAtMidnightThenTheClientDeliversOutsideTheRush()
        {
            var h = Create(start: "classic", seed: 20481);
            var c = WithDeliveries(h);
            Assert.NotNull(c); // a client with deliveries
            double rateIn = ScheduleSystem.ContractBooking(c).rateIn;
            var r = h.cmd.SetContractOffPeak(c.id, true);
            Assert.True(r.ok, r.message);
            Assert.Null(c.terms.offPeak); // nothing changes before midnight
            Assert.Equal(OffPeak.NextMidnight(h.s.time), c.offPeakChange?.at);
            // to midnight and past it
            h.Run(OffPeak.NextMidnight(h.s.time) - h.s.time + 2);
            Assert.Equal(true, c.terms.offPeak); // in force from midnight
            Assert.Null(c.offPeakChange);
            Assert.True(Math.Abs(ScheduleSystem.ContractBooking(c).rateIn - rateIn * (1 - OFF_PEAK.discount)) < 1e-9, "the discount");
            // two days: count the client's deliveries and where they arrive
            var seen = new HashSet<string>();
            int rushArrivals = 0;
            double from = h.s.time;
            h.Run(2 * DAY_SIM_SECONDS, () =>
            {
                foreach (var sh in h.s.shipments.ValuesInPlace)
                {
                    if (sh.type != ShipmentType.inbound || sh.contractId != c.id || seen.Contains(sh.id) || sh.steps.transit == null || sh.steps.transit < from) continue;
                    seen.Add(sh.id);
                    var t = h.s.trucks[sh.truckId ?? ""];
                    if (InRush(Format.HourOf(sh.eta)) && !(t != null && t.delayMinutes != 0 && !double.IsNaN(t.delayMinutes))) rushArrivals++;
                }
                return false;
            });
            Assert.True(rushArrivals == 0, "no delivery booked to arrive in the rush");
            Assert.True(seen.Count > 0, "it still delivers");
        }

        [Fact(DisplayName = "going back, and a change taken back before midnight: only what stands at midnight takes effect")]
        public void GoingBackAndAChangeTakenBackBeforeMidnight()
        {
            var h = Create(start: "classic", seed: 7);
            var c = WithDeliveries(h);
            Assert.True(h.cmd.SetContractOffPeak(c.id, true).ok);
            Assert.True(h.cmd.SetContractOffPeak(c.id, false).ok, "taken back");
            Assert.Null(c.offPeakChange);
            h.Run(OffPeak.NextMidnight(h.s.time) - h.s.time + 2);
            Assert.Null(c.terms.offPeak); // still any time
            Assert.True(h.cmd.SetContractOffPeak(c.id, true).ok);
            h.Run(OffPeak.NextMidnight(h.s.time) - h.s.time + 2);
            Assert.Equal(true, c.terms.offPeak);
            Assert.True(h.cmd.SetContractOffPeak(c.id, false).ok);
            Assert.Equal(true, c.terms.offPeak); // off-peak holds until midnight
            h.Run(OffPeak.NextMidnight(h.s.time) - h.s.time + 2);
            Assert.Null(c.terms.offPeak); // any time again
            Assert.False(h.cmd.SetContractOffPeak("CT-0", true).ok, "unknown client");
        }

        [Fact(DisplayName = "a booking that falls due in a closed window waits the window out, by as far as it was into it")]
        public void ABookingThatFallsDueInAClosedWindowWaitsTheWindowOut()
        {
            var h = Create(start: "classic", seed: 7);
            var c = h.s.contracts.active.Values[0];
            // 09:00 is in the first closed window (08:26 to 11:10)
            double nine = h.s.time + (9 - Format.HourOf(h.s.time)) * 60 * MIN;
            c.nextInAt = nine;
            Assert.Null(OffPeak.DeferDelivery(c, nine)); // not agreed: book now
            c.terms.offPeak = true;
            double a = OffPeak.CLOSED_BOOKING[0][0], b = OffPeak.CLOSED_BOOKING[0][1];
            Assert.True(Math.Abs(OffPeak.DeferDelivery(c, nine).Value - (nine + (b - a) * 60 * MIN)) < 1e-6);
            // 12:00 is open
            double noon = nine + 3 * 60 * MIN;
            c.nextInAt = noon;
            Assert.Null(OffPeak.DeferDelivery(c, noon));
        }

        [Fact(DisplayName = "the rush-hour forecast counts no deliveries from off-peak clients; the agreement survives a save")]
        public void TheRushHourForecastCountsNoDeliveriesFromOffPeakClientsTheAgreementSurvivesASave()
        {
            var h = Create(start: "classic", seed: 7);
            var before = CapacityForecast.Forecast(h.s);
            double InQ(CapacityForecastResult f) => f.dimensions.Find(d => d.id == CapacityId.docks)?.queue?.Find(q => q.direction == QueueDirection.inbound)?.trucksPerHour ?? 0;
            foreach (var x in h.s.contracts.active.ValuesInPlace) x.terms.offPeak = true;
            var after = CapacityForecast.Forecast(h.s);
            Assert.True(InQ(before) > 0);
            Assert.True(InQ(after) == 0, "no deliveries at the rush");
            var c = h.s.contracts.active.Values[0];
            c.terms.offPeak = null;
            Assert.True(h.cmd.SetContractOffPeak(c.id, true).ok);
            var back = SaveSystem.RestoreSave(JObject.Parse(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, new JObject(), new List<GameState>()))));
            var c2 = back.state.contracts.active[c.id];
            Assert.Equal(Stringify(c.offPeakChange), Stringify(c2.offPeakChange));
            string other = h.s.contracts.active.Keys.FindFirst(k => k != c.id);
            Assert.Equal(true, back.state.contracts.active[other]?.terms.offPeak);
        }
    }
}
