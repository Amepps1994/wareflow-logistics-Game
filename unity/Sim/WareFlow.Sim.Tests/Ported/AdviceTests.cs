using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;
using static WareFlow.Sim.UiModel.ServiceAdviceViews;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/advice.test.ts: the decision aids added after 1.15 (ui-model/serviceAdvice, offPeakAdvice, trafficCause, the
    /// Dock schedule's plan details, the day report's choices): pure (the state, its random stream included, is the same
    /// after reading them as before), honest about doing nothing, and never acting on their own. Two of them set the
    /// service advice's ADVICE tunables, which the other tests' views read, so these run apart from them.
    /// </summary>
    [Collection(Group2StaticHooks.Name)]
    public class AdviceTests
    {
        const double HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>Reading must change nothing: the whole state, the random stream with it.</summary>
        static T Pure<T>(GameState s, Func<GameState, T> read)
        {
            string before = Fingerprint(s);
            var a = read(s);
            var b = read(s);
            Assert.True(Fingerprint(s) == before, "reading it changed the game");
            SameJson(a, b, "the same state, the same answer");
            return a;
        }

        /// <summary><c>assert.deepEqual(a, b)</c>: the same values throughout.</summary>
        static void SameJson(object a, object b, string what)
        {
            var d = Fixture.Diff(Fixture.ToJson(a), Fixture.ToJson(b));
            Assert.True(d.Count == 0, what + ":\n  " + string.Join("\n  ", d));
        }

        /// <summary>A grown site with work: the classic start, run for a game hour so the floor is busy.</summary>
        static SimHarness BusySite()
        {
            var h = Create(start: "classic");
            h.Run(HOUR);
            return h;
        }

        [Fact(DisplayName = "service advice is pure, and says no service with one forklift, no work, tight cash or everyone covered")]
        public void ServiceAdviceIsPureAndSaysNoServiceWithOneForkliftNoWorkTightCashOrEveryoneCovered()
        {
            var h = BusySite();
            var s = h.s;
            var a = Pure(s, ServiceAdviceViews.ServiceAdvice);
            Assert.Contains(a.verdict, new[] { ServiceVerdict.advise, ServiceVerdict.weigh, ServiceVerdict.none });
            Assert.True(a.caveats.Count >= 2, "it says what it leaves out");
            // tight cash: nothing advised
            double cash = s.economy.cash;
            s.economy.cash = ADVICE.cashFloor + SERVICE.feeNight - 1;
            var tight = ServiceAdviceViews.ServiceAdvice(s);
            if (a.verdict != ServiceVerdict.none) Assert.Equal(ServiceVerdict.none, tight.verdict);
            s.economy.cash = cash;
            // every forklift serviced an hour ago: covered, nothing to book
            foreach (var f in s.forklifts.Values) f.servicedAt = s.time - HOUR;
            var covered = ServiceAdviceViews.ServiceAdvice(s);
            Assert.Equal(ServiceVerdict.none, covered.verdict);
            Assert.Empty(covered.picks);
            foreach (var f in s.forklifts.Values)
            {
                Assert.True(CoverLeft(s, f) > SERVICE.coverHours - 2);
                f.servicedAt = null;
            }
            // no contracts: no work in the forecast, nothing to protect
            var active = s.contracts.active;
            s.contracts.active = new OrderedMap<Contract>();
            Assert.Equal(ServiceVerdict.none, ServiceAdviceViews.ServiceAdvice(s).verdict);
            s.contracts.active = active;
        }

        /// <summary>A ledger line for a breakdown call-out paid on forklift `id` (what resolveEvent books for 'repair').</summary>
        static void PaidCallOut(GameState s, string id) =>
            s.economy.ledger.Add(new LedgerEntry { t = s.time, kind = LedgerKind.fee, amount = -FORKLIFT_REPAIR.cost, label = $"Repair {id}" });

        [Fact(DisplayName = "service advice: a player who waits breakdowns out is told a service costs more than it saves, with what it would save paid")]
        public void ServiceAdviceAPlayerWhoWaitsBreakdownsOutIsToldAServiceCostsMoreThanItSaves()
        {
            var h = BusySite();
            var s = h.s;
            int fleet = s.forklifts.Count;
            var a = Pure(s, ServiceAdviceViews.ServiceAdvice);
            Assert.Equal(0, a.callOuts);
            Assert.Matches("wait breakdowns out", a.reason);
            foreach (var p in a.picks) Assert.True(p.savedCash == 0, "no call-outs paid: nothing to save but forklift minutes");
            // on a fleet of three or more a service takes more minutes than it saves: never worth it to a player who waits
            if (fleet >= 3 || a.picks.All(p => p.savedMinutes <= SERVICE.minutes))
            {
                Assert.Equal(ServiceVerdict.none, a.verdict);
                Assert.Matches(new Regex(@"call-outs, it would save about \$"), a.reason);
            }
            else Assert.True(a.verdict != ServiceVerdict.advise, "only ever worth weighing on minutes alone");
            // the same site paying its call-outs: money to save, judged against the fee and the night
            PaidCallOut(s, s.forklifts.Keys[0]);
            var paid = ServiceAdviceViews.ServiceAdvice(s);
            Assert.Equal(1, paid.callOuts);
            Assert.True(paid.picks.All(p => Math.Abs(p.savedCash - p.caught * FORKLIFT_REPAIR.cost) < 1e-9));
            if (paid.verdict != ServiceVerdict.none) Assert.True(paid.night.load < ADVICE.busyFrom, "never advised on a night that needs every forklift");
            // a busy night: not tonight, whatever the call-outs
            double was = ADVICE.busyFrom;
            ADVICE.busyFrom = -1;
            try
            {
                var busy = ServiceAdviceViews.ServiceAdvice(s);
                Assert.Equal(ServiceVerdict.none, busy.verdict);
                if (paid.verdict != ServiceVerdict.none) Assert.Matches("Not tonight", busy.headline);
            }
            finally
            {
                ADVICE.busyFrom = was;
            }
        }

        [Fact(DisplayName = "service advice books one forklift a night, never one already booked, and gives each forklift its line")]
        public void ServiceAdviceBooksOneForkliftANightNeverOneAlreadyBookedAndGivesEachForkliftItsLine()
        {
            var h = BusySite();
            var s = h.s;
            // a player who pays call-outs, every saving worth weighing and every night with room
            PaidCallOut(s, s.forklifts.Keys[0]);
            double wasWeigh = ADVICE.weighFrom, wasBusy = ADVICE.busyFrom;
            ADVICE.weighFrom = 0;
            ADVICE.busyFrom = double.PositiveInfinity;
            try
            {
                var a = ServiceAdviceViews.ServiceAdvice(s);
                if (a.verdict == ServiceVerdict.none) return; // a site with one forklift crewed at its rush: nothing to show here
                var tonight = a.picks.Where(p => p.night == a.picks[0].night).ToList();
                Assert.True(tonight.Count >= 1 && tonight.Count <= (s.forklifts.Count >= ADVICE.twoANightFrom ? 2 : 1), "one a night");
                foreach (var p in a.picks) Assert.True(p.caught >= 0 && p.caught <= p.faults, "catches no more than half the faults it might see");
                // book tonight's: the advice moves on to the next one, tomorrow night, and never re-offers the booked one
                string id = tonight[0].id;
                s.forklifts[id].serviceAt = s.time + HOUR;
                var next = ServiceAdviceViews.ServiceAdvice(s);
                Assert.True(!next.picks.Any(p => p.id == id), "the booked one is not offered again");
                if (s.forklifts.Count < ADVICE.twoANightFrom) Assert.True(next.picks.All(p => p.night > tonight[0].night), "the next one waits for tomorrow night");
                Assert.Matches("Booked", ServicePriority(s, s.forklifts[id]).text);
                // done tonight already (back on the floor): its turn is used, the next one still waits for tomorrow night
                if (s.forklifts.Count < ADVICE.twoANightFrom)
                {
                    var f = s.forklifts[id];
                    double night = tonight[0].night;
                    f.serviceAt = null;
                    s.time = night + HOUR;
                    f.servicedAt = night + SERVICE.minutes * SIM_SECONDS_PER_GAME_MINUTE;
                    var after = ServiceAdviceViews.ServiceAdvice(s);
                    Assert.True(after.verdict == ServiceVerdict.none || after.picks.All(p => p.night > s.time + 12 * HOUR), "one a night: not another the same night");
                }
            }
            finally
            {
                ADVICE.weighFrom = wasWeigh;
                ADVICE.busyFrom = wasBusy;
            }
        }

        static ContractTerms WithOffPeak(ContractTerms t, bool on)
        {
            var o = t.Copy();
            o.offPeak = on;
            return o;
        }

        [Fact(DisplayName = "off-peak advice: the cost is exactly the 5 % on delivered pallets, a pending change counts, and no benefit is an answer")]
        public void OffPeakAdviceTheCostIsExactlyThe5PercentOnDeliveredPallets()
        {
            var h = BusySite();
            var s = h.s;
            var a = Pure(s, OffPeakViews.Advice);
            var clients = s.contracts.active.Values.Where(c => c.status == ContractStatus.active && c.terms.inPerDay > 0).ToList();
            Assert.True(a.cards.Count == clients.Count, "a card for each client with deliveries");
            foreach (var k in a.cards)
            {
                var c = s.contracts.active[k.contractId];
                Assert.True(k.costPerDay == ContractSystem.DailyValue(WithOffPeak(c.terms, false)) - ContractSystem.DailyValue(WithOffPeak(c.terms, true)), "the exact daily cost");
                Assert.True(k.costPerDay > 0 && k.costPerDay < c.terms.rateIn * c.terms.inPerDay * c.terms.pallets[1] * OFF_PEAK.discount + 1);
                Assert.True(k.rushTrucks[1] <= k.rushTrucks[0] + 1e-9, "fewer deliveries at the rush, never more");
                Assert.Contains(k.verdict, new[] { OffPeakVerdict.helps, OffPeakVerdict.moves, OffPeakVerdict.none, OffPeakVerdict.already });
                Assert.True(k.why.Length > 20);
            }
            Assert.True(a.best.Count <= 3);
            Assert.True(a.summary.Length > 10);
            // asked for, waiting for midnight: counted as made
            var first = clients[0];
            first.offPeakChange = new OffPeakChange { on = true, at = s.time + HOUR };
            var pending = OffPeakViews.Advice(s).cards.Find(k => k.contractId == first.id);
            Assert.Equal(OffPeakStatus.toOff, pending.status);
            Assert.Equal(OffPeakVerdict.already, pending.verdict);
            // the orders keep the rush: an all off-peak site still has its orders' trucks at the doors
            foreach (var c in clients) c.terms.offPeak = true;
            first.offPeakChange = null;
            var all = OffPeakViews.Advice(s);
            foreach (var k in all.cards) Assert.True(k.rushTrucks[1] == 0, "no deliveries left at the rush");
            foreach (var c in clients) c.terms.offPeak = null;
        }

        [Fact(DisplayName = "off-peak advice: a site late at its doors says so on the cards, without turning it into advice; lates for stock do not count")]
        public void OffPeakAdviceASiteLateAtItsDoorsSaysSoOnTheCardsWithoutTurningItIntoAdvice()
        {
            var h = BusySite();
            var s = h.s;
            s.metrics.lateByCause = new Dictionary<DelayCause, int>();
            var calm = OffPeakViews.Advice(s);
            Assert.Equal(0, calm.lateAtDoors);
            // late for stock and picking: off-peak deliveries free no door for those
            s.metrics.lateByCause = new Dictionary<DelayCause, int> { [DelayCause.stock] = 4, [DelayCause.picking] = 3 };
            var stock = OffPeakViews.Advice(s);
            Assert.Equal(0, stock.lateAtDoors);
            SameJson(stock.cards, calm.cards, "lates a door would not have saved change nothing");
            // late waiting for a door and a forklift: the same verdicts, and a card that sends its share of the rush says what the day showed
            s.metrics.lateByCause = new Dictionary<DelayCause, int> { [DelayCause.assign] = OffPeakViews.PRESSED_FROM - 1, [DelayCause.forklift] = 1 };
            var pressed = Pure(s, OffPeakViews.Advice);
            Assert.Equal(OffPeakViews.PRESSED_FROM, pressed.lateAtDoors);
            SameJson(pressed.best, calm.best, "the day’s lates never make a client advised");
            foreach (var k in pressed.cards)
            {
                var was = calm.cards.Find(x => x.contractId == k.contractId);
                Assert.Equal(was.verdict, k.verdict);
                if (k.why != was.why)
                {
                    Assert.Equal(OffPeakVerdict.none, k.verdict);
                    Assert.Matches("late today for want of a door or a forklift", k.why);
                    Assert.Matches("Your call", k.why);
                }
            }
            s.metrics.lateByCause = new Dictionary<DelayCause, int>();
        }

        [Fact(DisplayName = "the heat map’s cause: a fresh record is still collecting, a busy lane with nobody waiting flows, a blocked one says why")]
        public void TheHeatMapsCauseAFreshRecordIsStillCollectingABusyLaneWithNobodyWaitingFlows()
        {
            var h = BusySite();
            var s = h.s;
            var zones = TrafficMeter.TrafficZones(Site.GetLayout(s));
            var aisle = zones.Find(z => z.kind == TrafficZoneKind.aisle);
            int minute = (int)Math.Floor(s.time / 60);
            // a record a few minutes old: collecting, never "quiet" or "all clear"
            s.traffic = new TrafficRecord { buckets = new List<TrafficBucket> { new TrafficBucket { at = minute, secs = 30, zones = new OrderedMap<double[]>() } }, holders = new OrderedMap<string>() };
            var fresh = Pure(s, x => TrafficCause.ZoneCause(x, aisle.id));
            Assert.Equal(LaneState.collecting, fresh.state);
            // two hours in use most of the time, nobody waiting: flowing
            List<TrafficBucket> Buckets(string id, double[] zone) => Enumerable.Range(0, 12).Select(k =>
            {
                var z = new OrderedMap<double[]>();
                z[id] = zone;
                return new TrafficBucket { at = minute - 11 + k, secs = 60, zones = z };
            }).ToList();
            s.traffic = new TrafficRecord { buckets = Buckets(aisle.id, new double[] { 50, 0, 0, 2 }), holders = new OrderedMap<string>() };
            var flowing = TrafficCause.ZoneCause(s, aisle.id);
            Assert.Equal(LaneState.flowing, flowing.state);
            // the same with forklifts queueing and jobs held back: blocked, and another forklift would only join the queue
            s.traffic = new TrafficRecord { buckets = Buckets(aisle.id, new double[] { 58, 40, 30, 2 }), holders = new OrderedMap<string>() };
            var blocked = TrafficCause.ZoneCause(s, aisle.id);
            Assert.Equal(LaneState.blocked, blocked.state);
            Assert.Matches("join the queue", blocked.caution ?? "");
            Assert.True(blocked.actions.Count >= 1 && blocked.actions.All(x => x.text.Length > 20), "choices the game has");
            // the storage strategy lives on the Stock tab: its choices open that tab and say so
            var storage = blocked.actions.Where(x => Regex.IsMatch(x.text, "by demand|by product")).ToList();
            Assert.True(storage.Count >= 1);
            foreach (var x in storage) Assert.True(x.tab == RightTab.stock, x.text);
            Assert.True(!blocked.actions.Any(x => Regex.IsMatch(x.text, "Overview → Storage")));
            // the sorting area points at the sorters, not more forklifts
            var sort = zones.Find(z => z.kind == TrafficZoneKind.sort);
            if (sort != null)
            {
                s.traffic = new TrafficRecord { buckets = Buckets(sort.id, new double[] { 58, 40, 30, 2 }), holders = new OrderedMap<string>() };
                var c = TrafficCause.ZoneCause(s, sort.id);
                Assert.Matches("sorters", c.actions[0].text);
            }
        }

        [Fact(DisplayName = "the Dock schedule’s plan keeps each deadline and says what a move leaves; reading it moves nothing")]
        public void TheDockSchedulesPlanKeepsEachDeadlineAndSaysWhatAMoveLeaves()
        {
            var h = BusySite();
            var s = h.s;
            var v = Pure(s, Schedule.View);
            foreach (var plan in new[] { v.spread, v.spreadPaid })
            {
                if (plan == null) continue;
                foreach (var m in plan.moves)
                {
                    Assert.True(!string.IsNullOrEmpty(m.from) && !string.IsNullOrEmpty(m.to) && !string.IsNullOrEmpty(m.due), "arrival now, after, and the deadline");
                    Assert.True(m.spare >= 0);
                    Assert.True(m.tight == (m.spare < 15 && m.label.Contains('+')), "a later move with little to spare is flagged");
                }
            }
            // an order short of stock: rebooking would not help, and the row says so
            var t = s.trucks.Values.Find(x => x.direction == TruckDirection.outbound && x.status == TruckStatus.scheduled);
            if (t != null)
            {
                var sh = s.shipments[t.shipmentId];
                int was = sh.@short;
                sh.@short = 2;
                var row = Schedule.View(s).slots.SelectMany(x => x.trucks).FirstOrDefault(x => x.id == t.id);
                Assert.Matches("stock", row?.note ?? "");
                sh.@short = was;
            }
        }

        [Fact(DisplayName = "the day report names the services, the faults caught and the moves of the day, and nothing on a quiet day")]
        public void TheDayReportNamesTheServicesTheFaultsCaughtAndTheMovesOfTheDay()
        {
            var h = BusySite();
            var s = h.s;
            int day = s.day;
            s.economy.days.Add(new DayRecord { day = day, revenue = 1000, costs = 500, penalties = 0, shipments = 4, late = 0, delays = new Dictionary<DelayCause, double>() });
            Assert.True(DayReports.YourChoices(new List<GameState> { s }, day).Count == 0, "no choice made: no line");
            s.maintenance.log.Add(new MaintenanceEntry { at = s.time, forkliftId = "FL-01", kind = MaintenanceKind.serviced, cost = SERVICE.feeNight });
            s.maintenance.log.Add(new MaintenanceEntry { at = s.time, forkliftId = "FL-01", kind = MaintenanceKind.caught, cost = 0 });
            Assert.Equal(day, Format.DayOf(s.time));
            var lines = DayReports.YourChoices(new List<GameState> { s }, day);
            Assert.Single(lines);
            Assert.Matches(new Regex(@"FL-01 at \d\d:\d\d \(\$250\)"), lines[0]);
            Assert.Matches("not known", lines[0]);
        }
    }
}
