using System;
using System.Collections.Generic;
using Xunit;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Systems.DockQueue;
using static WareFlow.Sim.Tests.Ported.Group3Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/doorQueue.test.ts: the door queues in the capacity forecast (systems/dockQueue, systems/capacityForecast): how
    /// long a truck is likely to wait for a door at the rush, each direction at the doors it may use.
    /// </summary>
    public class DoorQueueTests
    {
        static DirectionQueue QueueOf(CapacityForecastResult f, QueueDirection dir) => f.dimensions.Find(d => d.id == CapacityId.docks)?.queue?.Find(q => q.direction == dir);

        static ContractTerms Terms(double inPerDay, double outPerDay, int[] pallets = null) => new ContractTerms
        {
            inPerDay = inPerDay,
            outPerDay = outPerDay,
            pallets = pallets ?? new[] { 4, 8 },
            truckKinds = new List<TruckKind> { TruckKind.box },
            expressShare = 0.2,
            unloadWindow = 75,
            loadWindow = 42,
            rateIn = 40,
            rateOut = 60,
            sla = 0.8,
            termDays = 3,
        };

        /// <summary>A contract's terms as the door queue reads them (doorStreams takes the terms themselves in the original).</summary>
        static List<DoorTerms> AsDoorTerms(IEnumerable<ContractTerms> ts) => new List<ContractTerms>(ts).Map(t => new DoorTerms { inPerDay = t.inPerDay, outPerDay = t.outPerDay, pallets = t.pallets });

        static ForecastChange Add(ContractTerms t, List<string> skus) => new ForecastChange { add = new ForecastAdd { terms = t, skus = skus } };

        static List<string> First(List<string> xs, int n) => xs.GetRange(0, Math.Min(n, xs.Count));

        /// <summary>The van unit as careers before the parcel hub had it: one door with a conveyor for deliveries, one door for orders.</summary>
        static GameState Unit()
        {
            var s = ClassicUnit(InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 5, unit = true }));
            Quiet(s);
            return s;
        }

        static double W(List<DirectionQueue> q, QueueDirection d) => q.Find(x => x.direction == d).waitMinutes;

        [Fact(DisplayName = "Erlang C and the wait: textbook values, more load waits more, a door more waits less, finite everywhere")]
        public void ErlangCAndTheWait()
        {
            Ok(Math.Abs(ErlangC(1, 0.5) - 0.5) < 1e-12, "one server at 50%: half the arrivals wait");
            Ok(Math.Abs(ErlangC(2, 1) - 1.0 / 3) < 1e-12, "two servers at 50%: a third wait");
            Assert.Equal(1, ErlangC(2, 2));
            Assert.Equal(0, ErlangC(3, 0));
            double last = -1;
            for (double lambda = 0; lambda <= 30; lambda += 0.5)
            {
                double w = QueueWait(1, lambda, 12, DOOR_QUEUE).wait;
                Ok(Js.Finite(w) && w >= last - 1e-9, $"nondecreasing in the trucks an hour ({Js.S(lambda)}: {Js.S(w)} after {Js.S(last)})");
                Ok(w <= DOOR_QUEUE.horizon, "never past the rush");
                last = w;
            }
            foreach (var lambda in new double[] { 2, 5, 8, 12 })
            {
                var ws = new List<double>();
                foreach (var c in new double[] { 1, 2, 3, 4, 5 }) ws.Add(QueueWait(c, lambda, 15, DOOR_QUEUE).wait);
                for (int i = 1; i < ws.Count; i++) Ok(ws[i] <= ws[i - 1] + 1e-9, $"another door never waits longer ({Js.S(lambda)}/h: {string.Join(", ", ws.Map(w => Js.S(w)))})");
            }
            Assert.True(QueueWait(0, 3, 10, DOOR_QUEUE).wait == DOOR_QUEUE.horizon, "no door at all: the whole rush");
            Assert.True(QueueWait(2, 0, 10, DOOR_QUEUE).wait == 0, "no trucks: no wait");
        }

        [Fact(DisplayName = "one door each way: orders queue in the rush well below the mark (trucks in bunches), and the line says so")]
        public void OneDoorEachWay()
        {
            var s = Unit();
            var f = CapacityForecast.Forecast(s);
            var @out = QueueOf(f, QueueDirection.outbound);
            Assert.Equal(1, @out.doors);
            Ok(@out.utilisation < 0.85, $"under the mark: {Js.S(@out.utilisation)}");
            // the unit's opening clients bring about 22 orders a day: a few minutes' wait a truck at the rush
            Ok(@out.waitMinutes > DOOR_QUEUE.assignMinutes, $"some queue: {Js.S(@out.waitMinutes)}");
            // more orders at the same door: a longer wait, and from the mark up a line in the tab
            var busy = CapacityForecast.Forecast(s, Add(Terms(4, 14), First(s.activeSkus, 2)));
            var b = QueueOf(busy, QueueDirection.outbound);
            Ok(b.waitMinutes > @out.waitMinutes, $"{Js.S(b.waitMinutes)} > {Js.S(@out.waitMinutes)}");
            Assert.NotEqual(QueueRisk.low, b.risk);
            Assert.Equal(b.utilisation >= 0.85 ? QueueCause.doors : QueueCause.bunching, b.cause);
            var v = Capacity.View(s, busy);
            Ok(v.doorQueues.Any(l => l.direction == QueueDirection.outbound && Test("Order door: trucks likely to wait", l.text) && Test("estimate", l.text)), Harness.Stringify(v.doorQueues));
            // the bar's note tells a share of door time from a queue
            Match(v.rows.FindFirst(r => r.id == CapacityId.docks).note, "queue");
        }

        [Fact(DisplayName = "doors open to both are one pool: two shared doors queue less than one for each direction")]
        public void DoorsOpenToBothAreOnePool()
        {
            var ins = new DoorStream { trucksPerHour = 4, minutesPerTruck = 9 };
            var outs = new DoorStream { trucksPerHour = 4, minutesPerTruck = 18 };
            var split = DoorQueues(new DoorSet { inOnly = 1, outOnly = 1, both = 0 }, ins, outs, DOOR_QUEUE);
            var pooled = DoorQueues(new DoorSet { inOnly = 0, outOnly = 0, both = 2 }, ins, outs, DOOR_QUEUE);
            Ok(pooled.All(q => q.shared), "a pool");
            Assert.True(W(pooled, QueueDirection.inbound) == W(pooled, QueueDirection.outbound), "one queue for both");
            Ok(W(pooled, QueueDirection.outbound) < W(split, QueueDirection.outbound), $"orders wait less in the pool ({Js.S(W(pooled, QueueDirection.outbound))} < {Js.S(W(split, QueueDirection.outbound))})");
            // a third door kept to orders: orders wait less, deliveries (which may not use it) no less than with the pool of two
            var mixed = DoorQueues(new DoorSet { inOnly = 0, outOnly = 1, both = 2 }, ins, outs, DOOR_QUEUE);
            Ok(W(mixed, QueueDirection.outbound) <= W(pooled, QueueDirection.outbound) + 1e-9);
            var all = new List<DirectionQueue>();
            all.AddRange(split);
            all.AddRange(pooled);
            all.AddRange(mixed);
            foreach (var q in all)
            {
                Ok(Js.Finite(q.waitMinutes), "waitMinutes finite");
                Ok(Js.Finite(q.utilisation), "utilisation finite");
                Ok(Js.Finite(q.waitChance), "waitChance finite");
            }
        }

        [Fact(DisplayName = "a conveyor door takes deliveries only: a second one does not touch the order queue; a door kept to orders does")]
        public void AConveyorDoorTakesDeliveriesOnly()
        {
            var t = AsDoorTerms(new[] { Terms(10, 12) });
            var one = DoorStreams(t, new DoorCounts { conveyor = 1, inOnly = 0, outOnly = 1, both = 0 });
            var two = DoorStreams(t, new DoorCounts { conveyor = 2, inOnly = 0, outOnly = 1, both = 0 });
            var q1 = DoorQueues(one.doors, one.inbound, one.outbound, DOOR_QUEUE);
            var q2 = DoorQueues(two.doors, two.inbound, two.outbound, DOOR_QUEUE);
            Assert.True(W(q2, QueueDirection.outbound) == W(q1, QueueDirection.outbound), "orders: unchanged");
            Ok(W(q2, QueueDirection.inbound) <= W(q1, QueueDirection.inbound), "deliveries: no longer");
            var more = DoorStreams(t, new DoorCounts { conveyor = 1, inOnly = 0, outOnly = 2, both = 0 });
            Ok(W(DoorQueues(more.doors, more.inbound, more.outbound, DOOR_QUEUE), QueueDirection.outbound) < W(q1, QueueDirection.outbound), "another order door: shorter");
            // a conveyor door unloads quicker than a forklift: a delivery holds it a shorter time
            var fork = DoorStreams(t, new DoorCounts { conveyor = 0, inOnly = 1, outOnly = 1, both = 0 });
            Ok(one.inbound.minutesPerTruck < fork.inbound.minutesPerTruck);
        }

        [Fact(DisplayName = "the forecast’s door streams are the calibration script’s: one reading of the terms")]
        public void TheForecastsDoorStreamsAreTheCalibrationScripts()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            var f = CapacityForecast.Forecast(s);
            var docks = s.docks.Values;
            var x = DoorStreams(
                AsDoorTerms(s.contracts.active.Values.Filter(c => c.status == ContractStatus.active).Map(c => c.terms)),
                new DoorCounts
                {
                    conveyor = docks.Count(d => d.conveyor == DockConveyor.fitted),
                    inOnly = docks.Count(d => d.conveyor == null && d.mode == DockMode.inbound),
                    outOnly = docks.Count(d => d.conveyor == null && d.mode == DockMode.outbound),
                    both = docks.Count(d => d.conveyor == null && d.mode == DockMode.any),
                });
            var q = DoorQueues(x.doors, x.inbound, x.outbound, DOOR_QUEUE);
            foreach (var dir in new[] { QueueDirection.inbound, QueueDirection.outbound })
            {
                var a = QueueOf(f, dir);
                var b = q.Find(k => k.direction == dir);
                Ok(Math.Abs(a.waitMinutes - b.waitMinutes) < 1e-9 && a.doors == b.doors, $"{dir}: {Js.S(a.waitMinutes)} vs {Js.S(b.waitMinutes)}");
            }
        }

        [Fact(DisplayName = "a door kept to one direction: deliveries lose it, orders keep theirs; the forecast follows the door panel at once")]
        public void ADoorKeptToOneDirection()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            var before = CapacityForecast.Forecast(s);
            var cmd = new GameCommands(new Simulation(s));
            var d = s.docks.Values.FindFirst(x => x.conveyor == null && x.mode == DockMode.any);
            Ok(cmd.SetDockMode(d.id, DockMode.outbound).ok);
            var after = CapacityForecast.Forecast(s);
            Ok(QueueOf(after, QueueDirection.inbound).doors < QueueOf(before, QueueDirection.inbound).doors, "one door fewer for deliveries");
            Ok(QueueOf(after, QueueDirection.inbound).waitMinutes >= QueueOf(before, QueueDirection.inbound).waitMinutes - 1e-9, "deliveries wait no less");
            Assert.True(QueueOf(after, QueueDirection.outbound).doors == QueueOf(before, QueueDirection.outbound).doors, "orders keep their doors");
        }

        [Fact(DisplayName = "another dock shortens the queue it is for, and its card says so; at the van unit no dock is offered")]
        public void AnotherDockShortensTheQueueItIsFor()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            s.economy.cash = 500000;
            // load the classic doors until orders queue
            var terms = Terms(18, 26, new[] { 6, 10 });
            var skus = First(s.activeSkus, 2);
            var busy = CapacityForecast.Forecast(s, Add(terms, skus));
            var withDock = CapacityForecast.Forecast(s, new ForecastChange { add = new ForecastAdd { terms = terms, skus = skus }, upgrade = UpgradeId.extraDock });
            Ok(QueueOf(withDock, QueueDirection.outbound).waitMinutes < QueueOf(busy, QueueDirection.outbound).waitMinutes);
            // the van unit: no room for a dock, and a conveyor door never stands in for an order door
            var u = Unit();
            u.economy.cash = 500000;
            var f = CapacityForecast.Forecast(u, Add(Terms(2, 20), First(u.activeSkus, 2)));
            var v = Capacity.View(u, f);
            Ok(!v.actions.Any(a => a.kind == CapacityActionKind.upgrade && a.id == UpgradeId.extraDock), "no dock where the building has no room for one");
            var parts = v.advice.Split(new[] { "conveyor door" }, StringSplitOptions.None);
            Ok(!Test("(?i)conveyor door", v.advice) || !Test("orders", parts.Length > 1 ? parts[1] : ""), v.advice);
        }

        [Fact(DisplayName = "a high door queue with every limit under the mark: stretched, the doors named, a line in Needs attention; an overloaded limit keeps its name")]
        public void AHighDoorQueueWithEveryLimitUnderTheMark()
        {
            // two orders' doors' worth of trucks at one order door, nothing else near the mark
            var q = DoorQueues(new DoorSet { inOnly = 1, outOnly = 1, both = 0 }, new DoorStream { trucksPerHour = 1, minutesPerTruck = 6 }, new DoorStream { trucksPerHour = 3.4, minutesPerTruck = 15 }, DOOR_QUEUE);
            var @out = q.Find(x => x.direction == QueueDirection.outbound);
            Assert.True(@out.risk == QueueRisk.high, $"wait {Js.S(@out.waitMinutes)} at {Js.S(@out.utilisation)}");
            // the van unit with one client sending 9 big orders a day: the order door in use about 57% of the rush, every other
            // limit under the mark, and yet a truck waits about 11 minutes
            var s = Unit();
            var cs = s.contracts.active.Values;
            for (int i = 1; i < cs.Count; i++) cs[i].status = ContractStatus.ended;
            var t0 = cs[0].terms.Copy();
            t0.inPerDay = 1;
            t0.outPerDay = 9;
            t0.pallets = new[] { 12, 16 };
            cs[0].terms = t0;
            var f = CapacityForecast.Forecast(s);
            var o = QueueOf(f, QueueDirection.outbound);
            Assert.True(o.risk == QueueRisk.high, Js.S(o.waitMinutes));
            Ok(f.dimensions.All(d => !d.applicable || (d.utilisation ?? 0) < 0.85), "every limit under the mark");
            Assert.Equal(CapacityStatus.stretched, f.status);
            Assert.Equal(CapacityId.docks, f.bottleneck);
            var v = Capacity.View(s, f);
            Assert.Equal("Stretched", v.label);
            Match(v.headline, "^Doors: trucks likely to queue for the order door at the rush \\(about \\d+ min each\\)\\.$");
            Match(v.why, "come in bunches");
            Match(v.advice, "no room for another dock", "the unit cannot have a dock: the next size is named instead");
            Ok(!v.actions.Any(a => a.kind == CapacityActionKind.upgrade && a.id == UpgradeId.extraDock));
            var orderDoor = s.docks.Values.FindFirst(d => d.conveyor == null && d.mode != DockMode.inbound);
            Ok(v.actions.Any(a => a.kind == CapacityActionKind.look && a.entity.kind == EntityKind.dock && a.entity.id == orderDoor.id), "Show the order door, not the conveyor door");
            var item = Views.Bottlenecks(s).FindFirst(b => b.id == "capacity");
            Ok(item != null, "Needs attention has it");
            Assert.True(item.tone == Tone.info, "a forecast, not an alarm");
            DeepEqual(item.entity, new EntityRef(EntityKind.dock, orderDoor.id));
            Match(item.title, "order door$");
            // a limit over the mark keeps its name and the queue stays a line beside it
            var t1 = cs[0].terms.Copy();
            t1.outPerDay = 12;
            cs[0].terms = t1;
            var g = CapacityForecast.Forecast(s);
            Assert.Equal(CapacityStatus.overloaded, g.status);
            Assert.NotEqual(CapacityId.docks, g.bottleneck);
            Ok(Capacity.View(s, g).doorQueues.Any(l => l.direction == QueueDirection.outbound && l.risk == QueueRisk.high));
        }

        [Fact(DisplayName = "an offer that lengthens the order queue says so on its card; a renewal on the same terms changes nothing")]
        public void AnOfferThatLengthensTheOrderQueueSaysSo()
        {
            var s = Unit();
            var now = CapacityForecast.Forecast(s);
            var o = Capacity.Offer(s, Add(Terms(2, 18), First(s.activeSkus, 2)), now);
            Match(o.summary, "Order door: wait .* → .* at the rush \\(estimate\\)\\.");
            var c = s.contracts.active.Values[0];
            var same = CapacityForecast.Forecast(s, new ForecastChange { replace = new ForecastReplace { contractId = c.id, terms = c.terms } });
            DeepEqual(same.dimensions.Find(d => d.id == CapacityId.docks).queue, now.dimensions.Find(d => d.id == CapacityId.docks).queue, "the renewal replaces the terms, never adds them twice");
        }

        [Fact(DisplayName = "read only and repeatable: the same site gives the same door queues, nothing in the state or the random draws moves")]
        public void ReadOnlyAndRepeatable()
        {
            var s = Unit();
            string snap = Harness.Stringify(s);
            int rng = s.rng;
            var a = CapacityForecast.Forecast(s, Add(Terms(3, 9), First(s.activeSkus, 1)));
            for (int i = 0; i < 50; i++) CapacityForecast.Forecast(s, new ForecastChange { upgrade = UpgradeId.extraDock });
            var b = CapacityForecast.Forecast(s, Add(Terms(3, 9), First(s.activeSkus, 1)));
            DeepEqual(a, b);
            Assert.Equal(snap, Harness.Stringify(s));
            Assert.Equal(rng, s.rng);
            // the game's speed is no input (it is not in the state the forecast reads), and neither is the clock: an hour on
            // with nothing signed or built, the same queues
            s.time += 360;
            DeepEqual(CapacityForecast.Forecast(s, Add(Terms(3, 9), First(s.activeSkus, 1))).dimensions.Find(d => d.id == CapacityId.docks).queue, a.dimensions.Find(d => d.id == CapacityId.docks).queue);
        }

        [Fact(DisplayName = "the upgrade card for a dock where orders queue names the shorter wait")]
        public void TheUpgradeCardForADockWhereOrdersQueueNamesTheShorterWait()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            s.economy.cash = 500000;
            // sign a heavy client so the doors queue, then read the dock's card
            var c = s.contracts.active.Values[0];
            c.terms = Terms(20, 30, new[] { 6, 10 });
            var f = CapacityForecast.Forecast(s);
            var g = CapacityForecast.Forecast(s, new ForecastChange { upgrade = UpgradeId.extraDock });
            bool eased = new[] { QueueDirection.inbound, QueueDirection.outbound }.Any(d => QueueOf(f, d).risk != QueueRisk.low && QueueOf(f, d).waitMinutes - QueueOf(g, d).waitMinutes >= 2);
            var card = GoalViews.Impact(s, UpgradeId.extraDock);
            Ok(QueueOf(g, QueueDirection.outbound).waitMinutes < QueueOf(f, QueueDirection.outbound).waitMinutes, "a shorter wait for orders");
            // the card names the wait when it moves by two minutes or more from a queue worth a line, and not otherwise
            if (eased) Match(card.load, "Wait for (the|an|a) (order |delivery )?door at the rush: .* → .*\\(estimate\\)\\.");
            else NoMatch(card.load, "Wait for");
            // with the doors pushed hard, it does
            c.terms = Terms(40, 60, new[] { 6, 10 });
            Match(GoalViews.Impact(s, UpgradeId.extraDock).load, "Wait for .* door at the rush");
        }

        [Fact(DisplayName = "the day report after another dock: the door wait it was to shorten beside the share, and still no claim of cause")]
        public void TheDayReportAfterAnotherDock()
        {
            var s = Unit();
            DayRecord Rec(int day, double dock, int shipments, int late) => new DayRecord { day = day, revenue = 1000, costs = 500, penalties = 0, shipments = shipments, late = late, delays = new Dictionary<DelayCause, double> { [DelayCause.dock] = dock * 6 }, xp = 0 };
            s.economy.days.AddRange(new[] { Rec(4, 130, 30, 5), Rec(5, 90, 31, 3), Rec(6, 40, 33, 1) });
            var note = new DecisionNote
            {
                session = 1,
                siteId = "southfield",
                upgrade = UpgradeId.extraDock,
                name = "Additional loading dock",
                day = 5,
                expects = new List<GoalViews.LimitChange> { new GoalViews.LimitChange { id = CapacityId.docks, a = 92, b = 74 } },
                waits = "Wait for the order door at the rush: about 9 min → a few minutes (estimate).",
            };
            var line = DayReports.AfterAction(new List<GameState> { s }, new List<DecisionNote> { note }, 1, 6).At(0);
            Match(line, "^Additional loading dock \\(day 5\\) was expected to ease doors \\(92% → about 74% at the rush\\) and the wait for the order door \\(about 9 min → a few minutes at the rush\\)\\. Trucks lost 40 min to waiting for a dock on day 6");
            Match(line, "not a controlled test\\.$");
        }

        static CapacityRow RowCopy(CapacityRow r) => new CapacityRow { id = r.id, label = r.label, pct = r.pct, hasAfter = r.hasAfter, after = r.after, tone = r.tone, note = r.note, estimate = r.estimate, bottleneck = r.bottleneck };

        [Fact(DisplayName = "the Contracts tab folds its limits to the tightest: the bottleneck, any at the mark, three at least; every limit a press away")]
        public void TheContractsTabFoldsItsLimitsToTheTightest()
        {
            var s = Unit();
            var v = Capacity.View(s);
            var rows = v.rows.Filter(r => r.pct != null || r.id == CapacityId.sorting);
            var @short = Capacity.ShortRows(rows);
            Assert.True(@short.Count == 3, "a quiet site: its three tightest");
            Ok(@short.Any(r => r.bottleneck), "the bottleneck stays in sight");
            var order = rows.Map(r => r.id);
            DeepEqual(@short.Map(r => r.id), order.Filter(id => @short.Any(r => r.id == id)), "in the usual order");
            var byPct = rows.Filter(r => r.pct != null);
            byPct.StableSort((a, b) => b.pct.Value - a.pct.Value);
            var top3 = byPct.GetRange(0, Math.Min(3, byPct.Count)).Map(r => r.id.ToString());
            top3.SortOrdinal();
            var shortIds = @short.Map(r => r.id.ToString());
            shortIds.SortOrdinal();
            DeepEqual(shortIds, top3);
            // every limit at or past the mark stays, however many
            var many = rows.Map(r =>
            {
                var c = RowCopy(r);
                c.pct = r.pct == null ? (double?)null : 90;
                return c;
            });
            Assert.Equal(many.Count(r => r.pct != null), Capacity.ShortRows(many).Count);
            // an offer's figure counts: a limit an offer takes past the mark is not folded away
            var offer = rows.Map(r =>
            {
                if (r.id != CapacityId.charging) return r;
                var c = RowCopy(r);
                c.pct = 20;
                c.hasAfter = true;
                c.after = 95;
                return c;
            });
            Ok(Capacity.ShortRows(offer).Any(r => r.id == CapacityId.charging));
        }

        [Fact(DisplayName = "Needs attention says why trucks wait for a door: how many for how many doors of their kind, shut ones, and doors held by a truck that waits itself")]
        public void NeedsAttentionSaysWhyTrucksWaitForADoor()
        {
            var s = Unit();
            var docks = s.docks.Values;
            var @out = docks.FindFirst(d => d.conveyor == null && d.mode != DockMode.inbound);
            var belt = docks.FindFirst(d => d.conveyor == DockConveyor.fitted);
            Truck T(string id, TruckDirection direction, TruckStatus status, string assignedDock = null, DelayCause? waitCause = null) =>
                new Truck { id = id, direction = direction, status = status, assignedDock = assignedDock, waitCause = waitCause };
            s.trucks = new OrderedMap<Truck>
            {
                ["held"] = T("held", TruckDirection.outbound, TruckStatus.waiting, @out.id, DelayCause.stock),
                ["a"] = T("a", TruckDirection.outbound, TruckStatus.waitingAtGate),
                ["b"] = T("b", TruckDirection.outbound, TruckStatus.queued),
            };
            @out.truckId = "held";
            Assert.Equal($"2 orders for 1 order door (Dock {@out.number}'s truck waits for stock). ", Views.YardWhy(s, new List<Truck> { s.trucks["a"], s.trucks["b"] }));
            // a delivery too, with its conveyor door shut for a fault
            belt.status = DockStatus.offline;
            s.trucks["c"] = T("c", TruckDirection.inbound, TruckStatus.waitingAtGate);
            Assert.Equal($"1 order for 1 order door (Dock {@out.number}'s truck waits for stock); 1 delivery for 1 delivery door (1 shut for a fault). ", Views.YardWhy(s, new List<Truck> { s.trucks["a"], s.trucks["c"] }));
        }

        static DirectionQueue HighOrderQueue() => new DirectionQueue { direction = QueueDirection.outbound, doors = 2, trucksPerHour = 6, minutesPerTruck = 20, utilisation = 0.95, waitChance = 0.8, waitMinutes = 25, risk = QueueRisk.high, cause = QueueCause.doors, shared = false };

        [Fact(DisplayName = "orders queueing at a classic site with two conveyor doors: the doors advice says one could load orders; with one, it does not")]
        public void OrdersQueueingAtAClassicSiteWithTwoConveyorDoors()
        {
            // a classic building (a career from before the hub) with two of its three doors on conveyors; a hub's inbound doors are never spare
            var s = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 });
            foreach (var d in s.docks.Values)
            {
                if (d.id == "D1") d.mode = DockMode.outbound;
                else
                {
                    d.conveyor = DockConveyor.fitted;
                    d.mode = DockMode.inbound;
                    d.beltAt = 0;
                }
            }
            var f = CapacityForecast.Forecast(s);
            var docks = f.dimensions.Find(d => d.id == CapacityId.docks);
            docks.utilisation = 0.8;
            docks.queue = new List<DirectionQueue> { HighOrderQueue() };
            f.bottleneck = CapacityId.docks;
            f.status = CapacityStatus.stretched;
            var v = Capacity.View(s, f);
            Match(v.advice, "Dock 3 has a conveyor, so it takes deliveries only");
            NoMatch(v.advice, "Otherwise weigh offers");
            s.docks["D3"].conveyor = null;
            s.docks["D3"].mode = DockMode.any;
            NoMatch(Capacity.View(s, f).advice, "has a conveyor", "the last conveyor door is kept");
            var @base = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 });
            var hub = InitialState.CreateSiteState("riverside", new SiteOpening { seed = 20481, time = 0, tick = 0, day = 1, cash = 50000, reputation = 80, progress = @base.progress });
            var g = CapacityForecast.Forecast(hub);
            var hd = g.dimensions.Find(d => d.id == CapacityId.docks);
            hd.queue = new List<DirectionQueue> { HighOrderQueue() };
            g.bottleneck = CapacityId.docks;
            g.status = CapacityStatus.stretched;
            NoMatch(Capacity.View(hub, g).advice, "has a conveyor", "a hub keeps its inbound doors");
        }
    }
}
