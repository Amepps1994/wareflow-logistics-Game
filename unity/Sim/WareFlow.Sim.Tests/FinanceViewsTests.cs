using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The Performance tab's Finances lines (Sim/UiModel/FinanceViews): today's rows and words kept, the margin, the purchases
    /// and rewards the HUD's tally counts as their ledger lines arrive, the cash change they come to (what the cash did, at one
    /// site and over the company), the late penalties at risk as the shipment system charges them, and the ledger's cap.
    /// </summary>
    public class FinanceViewsTests
    {
        static FinanceToday View(GameState s, MoneyTally tally, int sites = 1) =>
            FinanceViews.Today(s, Views.Perf(s), tally.Today(s), FinanceViews.PenaltiesAtRisk(s), sites);

        static double Items(FinanceToday f) => f.lines.Where(l => l.row == FinanceRow.item).Sum(l => l.amount);

        static Shipment Make(GameState s, ShipmentType type, double penalty, double deadline, double transit = 0) =>
            Factories.CreateShipment(s, new ShipmentInit
            {
                type = type, carrierId = "wareflow", customer = "Test", origin = "A", destination = "B",
                lines = new List<ShipmentLine> { new ShipmentLine("BX-M", 4) },
                eta = s.time, deadline = deadline, priority = Priority.standard, revenue = penalty * 2, penalty = penalty, transitTime = transit,
            });

        [Fact(DisplayName = "the ledger keeps its newest LEDGER_CAP lines, as Helpers.AddLedger trims it, and the list says so")]
        public void TheLedgerKeepsItsNewestCapLines()
        {
            var h = Create();
            var ctx = h.Ctx();
            for (int i = 0; i < FinanceViews.LEDGER_CAP + 25; i++) Helpers.AddLedger(ctx, LedgerKind.cost, -1, $"Line {i}");
            Assert.Equal(FinanceViews.LEDGER_CAP, h.s.economy.ledger.Count);
            Assert.Equal($"Line {FinanceViews.LEDGER_CAP + 24}", h.s.economy.ledger[FinanceViews.LEDGER_CAP - 1].label);
            Assert.Equal("Newest first. The ledger keeps only its last 80 lines and drops older ones.", FinanceViews.LedgerNote());
        }

        [Fact(DisplayName = "the rewards the network and the guided shift pay read as rewards; shipment revenue does not")]
        public void TheRewardLabelsReadAsRewards()
        {
            LedgerEntry R(string label, LedgerKind kind = LedgerKind.revenue) => new LedgerEntry { kind = kind, amount = 500, label = label };
            Assert.True(FinanceViews.IsReward(R("Goal: Store by demand")));
            Assert.True(FinanceViews.IsReward(R("Day 1 target")));
            Assert.True(FinanceViews.IsReward(R("Day 128 target")));
            Assert.True(FinanceViews.IsReward(R("Mission: first shift")));
            // the career milestones and the yearly peak's bonus, paid the same way (Network.CheckMilestones, the peak's grade)
            Assert.True(FinanceViews.IsReward(R("Milestone: 1,000 shipments delivered")));
            Assert.True(FinanceViews.IsReward(R("Peak season bonus (grade A)")));
            Assert.False(FinanceViews.IsReward(R("Peak season bonus")));
            Assert.False(FinanceViews.IsReward(R("Delivered SHP-14")));
            Assert.False(FinanceViews.IsReward(R("Received SHP-3")));
            Assert.False(FinanceViews.IsReward(R("Collected SHP-9")));
            Assert.False(FinanceViews.IsReward(R("Day  target")));
            Assert.False(FinanceViews.IsReward(R("Day x target")));
            Assert.False(FinanceViews.IsReward(R("Goal: Store by demand", LedgerKind.cost)));
            Assert.False(FinanceViews.IsReward(null));
        }

        [Fact(DisplayName = "the lines keep today's rows and words, add the margin, and add up to the cash change")]
        public void TheLinesAddUp()
        {
            var s = Create().s;
            var p = new PerfView { revenueToday = 12340, costsToday = 5750, wagesToday = 4100, feesToday = 400, penaltiesToday = 600 };
            var plain = FinanceViews.Today(s, p, new MoneyDay(), new PenaltyRisk(), 1);
            Assert.Equal(new[] { "Revenue", "Staff wages", "Facility, equipment & energy", "Fees, repairs & training", "Penalties, claims & detention", "Net today", "Margin" }, plain.lines.Select(l => l.label).ToArray());
            Assert.Equal(new[] { "+$12,340", "−$4,100", "−$1,250", "−$400", "−$600", "+$5,990", "49%" }, plain.lines.Select(l => l.value).ToArray());
            Assert.Equal(new Tone?[] { Tone.good, Tone.bad, Tone.bad, Tone.bad, Tone.bad, Tone.good, null }, plain.lines.Select(l => l.tone).ToArray());
            Assert.Equal(5990, plain.net);
            Assert.Equal(plain.net, plain.cashChange);
            Assert.Empty(plain.notes);
            var f = FinanceViews.Today(s, p, new MoneyDay { rewards = 2000, purchases = 8000 }, new PenaltyRisk { count = 3, certain = 2, amount = 1240 }, 2);
            Assert.Equal(new[] { "Rewards: goals & daily target", "Purchases: upgrades & growth", "Cash change today", "Penalties at risk" }, f.lines.Skip(7).Select(l => l.label).ToArray());
            Assert.Equal(-10, f.cashChange);
            Assert.Equal(f.cashChange, Items(f));
            Assert.Equal(f.net, f.lines.Take(5).Sum(l => l.amount));
            Assert.Equal("−$10", f.lines.Single(l => l.row == FinanceRow.total).value);
            var risk = f.lines.Last();
            Assert.Equal(FinanceRow.risk, risk.row);
            Assert.Equal("−$1,240", risk.value);
            Assert.Equal(Tone.warn, risk.tone);
            Assert.Contains(f.notes, x => x.StartsWith("3 shipments running late (2 past saving): their late penalties if they finish in full."));
            Assert.Contains(f.notes, x => x.StartsWith("Cash is the company's"));
            // no revenue yet: no margin; a loss-making day: a negative one
            Assert.Equal("—", FinanceViews.Today(s, new PerfView(), new MoneyDay(), new PenaltyRisk(), 1).lines.Single(l => l.row == FinanceRow.ratio).value);
            Assert.Equal("−12%", FinanceViews.Today(s, new PerfView { revenueToday = 1000, costsToday = 1120 }, new MoneyDay(), new PenaltyRisk(), 1).lines.Single(l => l.row == FinanceRow.ratio).value);
        }

        [Fact(DisplayName = "the tally counts today's purchases and rewards as they are booked, nothing else and nothing twice")]
        public void TheTallyCountsTodaysPurchasesAndRewards()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var ctx = h.Ctx();
            var tally = new MoneyTally();
            var none = tally.Today(s);
            Assert.Equal(0, none.purchases);
            Assert.Equal(0, none.rewards);
            Assert.Null(none.since);
            double cash = s.economy.cash;
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            double bought = cash - s.economy.cash;
            Assert.True(bought > 0);
            // a reward as the network pays it: into the cash, with a revenue line outside the day's revenue
            s.economy.cash += 500;
            Helpers.AddLedger(ctx, LedgerKind.revenue, 500, "Goal: Store by demand");
            Helpers.Earn(ctx, 900, "Delivered SHP-2");
            Helpers.Spend(ctx, 400, "Repair FL-01", LedgerKind.fee);
            Helpers.Penalize(ctx, 120, "Detention TRK-1");
            tally.Watch(s);
            tally.Watch(s);
            var t = tally.Today(s);
            Assert.Equal(bought, t.purchases);
            Assert.Equal(500, t.rewards);
            Assert.Null(t.since);
        }

        [Fact(DisplayName = "a new day starts the tally afresh, and it carries on by reference")]
        public void ANewDayStartsTheTallyAfresh()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var ctx = h.Ctx();
            var tally = new MoneyTally();
            tally.Watch(s);
            Helpers.Spend(ctx, 3000, "Expanded storage", LedgerKind.purchase);
            Assert.Equal(3000, tally.Today(s).purchases);
            int day = s.day;
            s.time = WeatherSystem.DayStartTime(day + 1) - 2 * TICK;
            h.Run(10 * TICK);
            Assert.Equal(day + 1, s.day);
            var t = tally.Today(s);
            Assert.Equal(0, t.purchases);
            Assert.Null(t.since);
            Helpers.Spend(ctx, 1200, "Forklift speed kit", LedgerKind.purchase);
            Assert.Equal(1200, tally.Today(s).purchases);
        }

        [Fact(DisplayName = "seeded from a full ledger whose oldest line is today's, it says from when it counted")]
        public void SeededFromAFullLedgerItSaysFromWhen()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var ctx = h.Ctx();
            Helpers.Spend(ctx, 5000, "Cold room", LedgerKind.purchase); // drops out of the ledger below
            for (int i = 0; i < FinanceViews.LEDGER_CAP; i++)
            {
                s.time += TICK;
                Helpers.AddLedger(ctx, LedgerKind.cost, -25, $"Wages {i}");
            }
            s.time += TICK;
            Helpers.Spend(ctx, 800, "Forklift battery upgrade", LedgerKind.purchase);
            var t = new MoneyTally().Today(s);
            Assert.Equal(800, t.purchases);
            Assert.Equal((double?)s.economy.ledger[0].t, t.since);
            var f = FinanceViews.Today(s, Views.Perf(s), t, new PenaltyRisk(), 1);
            Assert.Contains(f.notes, x => x.StartsWith($"Rewards and purchases booked today before {Format.ClockString(t.since.Value)} may be missing"));
            Assert.Contains(f.lines, l => l.row == FinanceRow.total);
            // a ledger never trimmed reaches back to midnight
            var fresh = Create().s;
            Quiet(fresh);
            Helpers.Spend(SimContext.Make(fresh, new List<SimEffect>(), TICK), 800, "Forklift battery upgrade", LedgerKind.purchase);
            Assert.Null(new MoneyTally().Today(fresh).since);
        }

        [Fact(DisplayName = "lines trimmed from the ledger between two looks are said, not guessed")]
        public void LinesTrimmedBetweenTwoLooksAreSaid()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var ctx = h.Ctx();
            var tally = new MoneyTally();
            tally.Watch(s);
            Helpers.Spend(ctx, 5000, "Cold room", LedgerKind.purchase);
            for (int i = 0; i < FinanceViews.LEDGER_CAP + 5; i++)
            {
                s.time += TICK;
                Helpers.AddLedger(ctx, LedgerKind.cost, -25, $"Wages {i}");
            }
            var t = tally.Today(s);
            Assert.Equal(0, t.purchases);
            Assert.Equal((double?)s.economy.ledger[0].t, t.since);
            Helpers.Spend(ctx, 800, "Forklift battery upgrade", LedgerKind.purchase);
            Assert.Equal(800, tally.Today(s).purchases);
        }

        [Fact(DisplayName = "penalties at risk are the late penalties of the shipments running late, less the accountants' share")]
        public void PenaltiesAtRiskAreTheLatePenaltiesOfTheShipmentsRunningLate()
        {
            var s = Create().s;
            Quiet(s);
            foreach (var x in s.shipments.ValuesInPlace) x.deadline = s.time + 1e6;
            Assert.Equal(0, FinanceViews.PenaltiesAtRisk(s, 0).count);
            Make(s, ShipmentType.inbound, 701, s.time - 1); // past its deadline: the whole penalty, certain
            var road = Make(s, ShipmentType.outbound, 900, s.time + 50, 300); // on the road with half its load, arriving late
            road.status = ShipmentStatus.inTransit;
            road.loaded = 2;
            road.deliverAt = s.time + 100;
            Make(s, ShipmentType.outbound, 400, s.time + 300 + EXIT_ALLOWANCE - 1, 300); // at the site past its leave-by, not yet past saving
            var coll = Make(s, ShipmentType.outbound, 0, s.time - 1000, 300);
            coll.collection = true; // never late
            Make(s, ShipmentType.inbound, 650, s.time + 1000); // in time
            var r = FinanceViews.PenaltiesAtRisk(s, 0);
            Assert.Equal(3, r.count);
            Assert.Equal(2, r.certain);
            Assert.Equal(701 + 450 + 400, r.amount);
            Assert.False(r.disputed);
            var d = FinanceViews.PenaltiesAtRisk(s, 0.25);
            double Less(double a) => a - JsMath.Round(a * 0.25);
            Assert.Equal(Less(701) + Less(450) + Less(400), d.amount);
            Assert.True(d.disputed);
        }

        [Fact(DisplayName = "what is at risk is what the shipment system charges when they are delivered late")]
        public void WhatIsAtRiskIsWhatDeliveringThemLateCharges()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            foreach (var x in s.shipments.ValuesInPlace) x.deadline = s.time + 1e6;
            string id = ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { etaMinutes = 1 });
            Assert.NotNull(id);
            var inbound = s.shipments[id];
            inbound.deadline = s.time - 1;
            inbound.picked = inbound.totalPallets;
            var road = Make(s, ShipmentType.outbound, 900, s.time + 50, 300);
            road.status = ShipmentStatus.inTransit;
            road.loaded = 3;
            road.deliverAt = s.time + 100;
            var risk = FinanceViews.PenaltiesAtRisk(s);
            Assert.Equal(2, risk.count);
            double before = s.economy.penaltiesToday;
            s.time = road.deliverAt;
            ShipmentSystem.DeliverInbound(h.Ctx(), inbound, s.trucks[inbound.truckId]);
            ShipmentSystem.DeliverOutbound(h.Ctx(), road);
            Assert.True(inbound.late && road.late);
            Assert.Equal(risk.amount, s.economy.penaltiesToday - before);
            Assert.Equal(0, FinanceViews.PenaltiesAtRisk(s).count);
        }

        [Fact(DisplayName = "at one site the lines add up to what the day did to the cash, a purchase and a goal's reward with them")]
        public void AtOneSiteTheLinesAddUpToTheCashChange()
        {
            var n = new Network(new List<GameState> { InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 }) });
            var s = n.Active.state;
            var cmd = new GameCommands(n.Active);
            var tally = new MoneyTally();
            var f0 = View(s, tally);
            double cash0 = s.economy.cash;
            for (int i = 0; i < 3600; i++)
            {
                n.Tick();
                if (i % 30 == 0) tally.Watch(s);
                if (i == 600) Assert.True(cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
                if (i == 1200)
                {
                    // a goal met, paid by the network's next check straight into the cash
                    n.progress.goals.Remove("by-demand");
                    s.slotting.strategy = SlottingStrategy.demand;
                }
            }
            Assert.Equal(1, s.day);
            var f1 = View(s, tally);
            Assert.True(f1.purchases > f0.purchases, "the forklift is a purchase of the day");
            Assert.True(f1.rewards > f0.rewards, "the goal's reward is a reward of the day");
            Assert.Equal(s.economy.cash - cash0, f1.cashChange - f0.cashChange);
            Assert.Equal(f1.cashChange, Items(f1));
            // Net today is still the day record's net: rewards and purchases stay out of it
            Assert.Equal(JsMath.Round(s.economy.revenueToday) - JsMath.Round(s.economy.costsToday) - JsMath.Round(s.economy.penaltiesToday), f1.net);
        }

        [Fact(DisplayName = "a forklift sold back and the bank's rescue loan get rows of their own, and the lines still add up to what the cash did")]
        public void ASaleAndTheRescueLoanAddUpToTheCashChange()
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 });
            Quiet(st);
            var n = new Network(new List<GameState> { st }) { rescueLoan = true };
            var s = n.Active.state;
            s.economy.cash = 100000;
            n.Spread(s);
            var cmd = new GameCommands(n.Active);
            var tally = new MoneyTally();
            var f0 = View(s, tally);
            double cash0 = s.economy.cash;
            // a forklift bought, then sold back for less: a purchase and a sale of the day
            Assert.True(cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            var f = s.forklifts.Values.OrderByDescending(x => int.Parse(x.id.Substring(3))).First();
            if (!string.IsNullOrEmpty(f.chargerId)) TaskSystem.LeaveCharger(s, f);
            f.status = ForkliftStatus.idle;
            var sold = cmd.SellForklift(f.id);
            Assert.True(sold.ok, sold.message);
            for (int i = 0; i < 60; i++) { n.Tick(); tally.Watch(s); }
            var f1 = View(s, tally);
            Assert.True(f1.sales > 0 && f1.purchases > f1.sales, $"bought {f1.purchases}, sold {f1.sales}");
            Assert.Contains(f1.lines, l => l.label == "Sales: forklifts sold back" && l.amount == f1.sales);
            Assert.Equal(s.economy.cash - cash0, f1.cashChange - f0.cashChange);
            Assert.Equal(f1.cashChange, Items(f1));
            // below the credit line (the cash set by hand, which no line books): the bank's loan comes in on the next tick
            double drawn = CREDIT_LIMIT - 500 - s.economy.cash;
            s.economy.cash += drawn;
            n.Spread(s);
            n.Tick();
            tally.Watch(s);
            Assert.NotNull(n.progress.loan);
            var f2 = View(s, tally);
            Assert.Equal(n.progress.loan.amount, f2.loans);
            Assert.Contains(f2.lines, l => l.label == "Rescue loan from the bank" && l.amount == n.progress.loan.amount && l.tone == Tone.warn);
            Assert.Equal(s.economy.cash - cash0 - drawn, f2.cashChange - f0.cashChange);
            Assert.Equal(f2.cashChange, Items(f2));
            // Net today is still the day record's net: the sale and the loan stay out of it
            Assert.Equal(JsMath.Round(s.economy.revenueToday) - JsMath.Round(s.economy.costsToday) - JsMath.Round(s.economy.penaltiesToday), f2.net);
        }

        [Fact(DisplayName = "the loan's repayment at midnight is a row of the new day, money out")]
        public void TheRepaymentIsMoneyOut()
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 });
            Quiet(st);
            var n = new Network(new List<GameState> { st }) { rescueLoan = true };
            var s = n.Active.state;
            // just past midnight into day 2, with day 1 closed on $8,000 of takings
            s.day = 2;
            s.time = (86400 + 1800 - SHIFT_START_HOUR * 3600) / GAME_SECONDS_PER_SIM_SECOND;
            Assert.Equal(2, Format.DayOf(s.time));
            n.progress.loan = new RescueLoan { day = 1, amount = 10000, total = 11000, owed = 11000, repaidThrough = 0 };
            s.economy.days.Add(new DayRecord { day = 1, revenue = 8000 });
            s.economy.cash = 20000;
            n.Spread(s);
            var tally = new MoneyTally();
            var f0 = View(s, tally);
            n.CheckLoan();
            var f1 = View(s, tally);
            Assert.Equal(-2000, f1.loans - f0.loans);
            Assert.Contains(f1.lines, l => l.label == "Rescue loan repaid" && l.amount == f1.loans && l.tone == Tone.bad);
            Assert.Equal(-2000, f1.cashChange - f0.cashChange);
        }

        [Fact(DisplayName = "over the company's sites the cash changes add up to what the shared cash did, and each site says it is its own")]
        public void OverTheCompanysSitesTheCashChangesAddUp()
        {
            var n = new Network(new List<GameState> { InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 }) });
            n.progress.level = 4;
            n.progress.xp = Levels.LEVELS[3].xp;
            n.Active.state.economy.cash = 400000;
            n.Active.state.reputation = 90;
            n.Spread(n.Active.state);
            Assert.True(n.OpenSite("riverside").ok);
            var tally = new MoneyTally();
            var river = View(n.sites["riverside"].state, tally, n.sites.Count);
            Assert.Equal(Sites.SiteDef("riverside").openCost, river.purchases);
            Assert.Contains(river.notes, x => x.StartsWith("Cash is the company's"));
            double Books()
            {
                double t = 0;
                foreach (var sim in n.sites.Values) t += View(sim.state, tally, n.sites.Count).cashChange;
                return t;
            }
            double cash0 = n.Active.state.economy.cash;
            double books0 = Books();
            for (int i = 0; i < 1800; i++)
            {
                n.Tick();
                if (i % 30 == 0) foreach (var sim in n.sites.Values) tally.Watch(sim.state);
            }
            Assert.Equal(1, n.Active.state.day);
            Assert.Equal(n.Active.state.economy.cash - cash0, Books() - books0);
        }
    }
}
