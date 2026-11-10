using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.Tests.Ported;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Business;

namespace WareFlow.Sim.Tests.RealBusiness
{
    /// <summary>
    /// The real business (round 4, Config/Business, BusinessSystem, BusinessStaff, BusinessViews): a classic career keeps
    /// nothing of it; a real one invoices its work and is paid on terms, banks against its invoices, pays its rent ahead and
    /// its payroll at midnight, prices contracts as a fixed charge plus per pallet, loses and recruits people, and keeps
    /// accounts that add up to the day's net and the cash to the dollar.
    /// </summary>
    public class BusinessTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MIN;

        static SimHarness Real(int seed = 20481, bool unit = true) =>
            new SimHarness(new Simulation(InitialState.CreateInitialState(new NewGameOptions { seed = seed, unit = unit, business = true })));

        static SimHarness Classic(int seed = 20481) =>
            new SimHarness(new Simulation(InitialState.CreateInitialState(new NewGameOptions { seed = seed, unit = true })));

        /// <summary>Run on to just after the next midnight (the first tick of the next day).</summary>
        static void ToMidnight(SimHarness h)
        {
            int day = h.s.day;
            h.Run(DAY_SIM_SECONDS + 10, () => h.s.day > day);
        }

        // -------------------------------------------------------------------------------------------------------------
        // A classic career
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "a classic career keeps none of the real books: nothing in its state or its save, and the classic credit line")]
        public void ClassicKeepsNothing()
        {
            var h = Classic();
            h.Run(2 * HOUR);
            Assert.False(Business.On(h.s));
            Assert.Null(h.s.progress.business);
            Assert.Null(h.s.economy.biz);
            Assert.Null(h.s.staffing.vacancies);
            Assert.All(h.s.contracts.active.Values, c => Assert.Null(c.terms.fixedPerDay));
            Assert.All(h.s.staff.Values, m => Assert.Null(m.leavesAt));
            string save = SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, new JObject()));
            Assert.DoesNotContain("\"business\"", save);
            Assert.DoesNotContain("\"biz\"", save);
            Assert.DoesNotContain("fixedPerDay", save);
            Assert.Equal(CREDIT_LIMIT, Helpers.CreditLimit(h.s));
            Assert.Equal(1, Business.WageIndex(h.s));
            Assert.Null(BusinessViews.Accounts(new List<GameState> { h.s }, h.s.progress, h.s));
        }

        [Fact(DisplayName = "the same seed plays the same real career, tick for tick")]
        public void Deterministic()
        {
            var a = Real();
            var b = Real();
            a.Run(30 * HOUR);
            b.Run(30 * HOUR);
            Assert.Equal(Harness.Fingerprint(a.s), Harness.Fingerprint(b.s));
        }

        // -------------------------------------------------------------------------------------------------------------
        // Opening the books
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "a new real career: its opening clients priced as a fixed charge plus per pallet at the rates they came with, and October's rent, rates and insurance paid ahead")]
        public void NewCareer()
        {
            var classic = Classic();
            var h = Real();
            var b = h.s.progress.business;
            Assert.NotNull(b);
            Assert.Equal(20481, b.seed);
            Assert.Equal(1, b.since);
            foreach (var c in h.s.contracts.active.Values)
            {
                var was = classic.s.contracts.active.Values.First(x => x.client == c.client).terms;
                Assert.True(c.terms.fixedPerDay > 0);
                Assert.Equal(1, c.terms.index);
                double k = CREDIT.pay[(int)Rating(h.s, c.client)];
                Assert.Equal(JsMath.Round(JsMath.Round(was.rateOut * k) * (1 - PRICING.fixedShare)), c.terms.rateOut);
                // at the forecast volume the fixed charge takes the place of a quarter of the per-pallet pay
                double perPallet = ContractSystem.DailyValue(c.terms) - c.terms.fixedPerDay.Value;
                Assert.InRange(c.terms.fixedPerDay.Value / (perPallet + c.terms.fixedPerDay.Value), 0.2, 0.3);
            }
            var rent = h.s.economy.ledger.Last(x => x.kind == LedgerKind.payment);
            Assert.Equal("Rent, rates & insurance: October", rent.label);
            double month = BusinessSystem.FacilityDay(h.s) * (FACILITY.rent + FACILITY.rates) * League.MONTH_DAYS;
            Assert.Equal(JsMath.Round(month) + JsMath.Round(BusinessSystem.InsuranceMonth(h.s)), -rent.amount);
            Assert.Equal(classic.s.economy.cash + rent.amount, h.s.economy.cash);
            Assert.Equal(0, h.s.economy.biz.paidMonth);
            // the opening crew is on the books, not recruited for
            Assert.Null(h.s.staffing.vacancies);
            Assert.DoesNotContain(h.s.staff.Values, m => m.agency == true);
        }

        [Fact(DisplayName = "a real career saves and loads its books as they were")]
        public void SavesAndLoads()
        {
            var h = Real();
            h.Run(30 * HOUR);
            string a = SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, new JObject()));
            Assert.Contains("\"business\"", a);
            var back = SaveSystem.RestoreSave(a);
            Assert.NotNull(back);
            Assert.Equal(Harness.Fingerprint(h.s.progress.business), Harness.Fingerprint(back.state.progress.business));
            Assert.Equal(Harness.Fingerprint(h.s.economy.biz), Harness.Fingerprint(back.state.economy.biz));
            Assert.Equal(Harness.Fingerprint(h.s.contracts), Harness.Fingerprint(back.state.contracts));
            // a second round trip changes nothing
            var again = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(back.state, new JObject())));
            Assert.Equal(Harness.Fingerprint(back.state), Harness.Fingerprint(again.state));
        }

        // -------------------------------------------------------------------------------------------------------------
        // Invoices, payment terms and the bank
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "work done is invoiced, not paid: the day's revenue goes on the clients' drafts, and the cash does not move for it")]
        public void RevenueIsInvoiced()
        {
            var h = Real();
            double cash = h.s.economy.cash;
            double revenue = h.s.economy.revenueToday;
            Assert.True(h.Run(6 * HOUR, () => h.s.economy.revenueToday > revenue + 500));
            var b = h.s.progress.business;
            double billed = b.invoices.Where(x => x.status == InvoiceStatus.draft).Sum(x => x.amount);
            Assert.Equal(h.s.economy.revenueToday, billed, 6);
            // the cash moved only by what was paid out (nothing has come in yet: the first invoices go at midnight)
            Assert.DoesNotContain(h.s.economy.ledger, x => x.kind == LedgerKind.receipt);
            Assert.True(h.s.economy.cash <= cash);
            Assert.All(b.invoices, x => Assert.Equal("southfield", x.site));
        }

        [Fact(DisplayName = "at midnight the day's invoices go out on each client's terms, the payroll and the bills are paid, and the day goes into the month's accounts")]
        public void Midnight()
        {
            var h = Real();
            ToMidnight(h);
            var b = h.s.progress.business;
            var issued = b.invoices.Where(x => x.day == 1).ToList();
            Assert.NotEmpty(issued);
            foreach (var x in issued)
            {
                Assert.NotEqual(InvoiceStatus.draft, x.status);
                Assert.Equal(WarningSystem.TimeAt(1 + TermsDays(x.client) + 1, 0), x.dueAt.Value);
                if (x.status == InvoiceStatus.open) Assert.True(x.payAt >= WarningSystem.TimeAt(1 + TermsDays(x.client), TERMS.payFrom));
            }
            Assert.Contains(h.s.economy.ledger, x => x.kind == LedgerKind.payment && x.label == "Payroll: day 1");
            Assert.Contains(h.s.economy.ledger, x => x.kind == LedgerKind.payment && x.label.StartsWith("Bills: day 1", StringComparison.Ordinal));
            var book = b.months.Single();
            Assert.Equal(0, book.month);
            Assert.Equal(1, book.days);
            // the day's lines are its record: revenue less every cost and penalty is the day's net
            var rec = h.s.economy.days.Last();
            Assert.Equal(1, rec.day);
            double rev = book.lines.Get(BizLine.handling) + book.lines.Get(BizLine.fixedFees) + book.lines.Get(BizLine.otherRevenue);
            Assert.Equal(rec.revenue, rev, 6);
            double pen = book.lines.Get(BizLine.credits) + book.lines.Get(BizLine.claims) + book.lines.Get(BizLine.detention);
            Assert.Equal(rec.penalties, pen, 6);
            double costs = 0;
            foreach (var k in new[] { BizLine.floorWages, BizLine.agencyWages, BizLine.officeWages, BizLine.recruitment, BizLine.onCosts, BizLine.rent, BizLine.rates, BizLine.insurance, BizLine.utilities, BizLine.upkeep, BizLine.systems, BizLine.leases, BizLine.energy, BizLine.fees, BizLine.otherCosts, BizLine.badDebts, BizLine.interest })
                costs += book.lines.Get(k);
            Assert.Equal(rec.costs, costs, 0);
            // the employer's on-costs ride on the wages
            Assert.InRange(book.lines.Get(BizLine.onCosts) / (book.lines.Get(BizLine.floorWages) + book.lines.Get(BizLine.officeWages)), 0.15, PAYROLL.onCosts + 0.01);
            // a fresh day
            Assert.Equal(2, h.s.economy.biz.day);
            Assert.Equal(0, h.s.economy.biz.timing);
            Assert.Equal(0, h.s.economy.biz.wagesOwed);
        }

        [Fact(DisplayName = "an invoice due is paid on its day, into the cash")]
        public void Receipts()
        {
            var h = Real();
            ToMidnight(h);
            var b = h.s.progress.business;
            var first = b.invoices.Where(x => x.status == InvoiceStatus.open && x.payAt != null).OrderBy(x => x.payAt.Value).First();
            Assert.True(h.Run(4 * DAY_SIM_SECONDS, () => first.status == InvoiceStatus.paid));
            Assert.True(h.s.time >= first.payAt.Value);
            Assert.Contains(h.s.economy.ledger, x => x.kind == LedgerKind.receipt && x.label == $"Paid by {first.client} ({first.id})" && x.amount == JsMath.Round(first.Net));
        }

        [Fact(DisplayName = "the bank lends against the invoices not yet overdue (80% of them), not against overdue ones")]
        public void CreditLimit()
        {
            var h = Real();
            ToMidnight(h);
            var b = h.s.progress.business;
            double backed = b.invoices.Where(x => x.status == InvoiceStatus.open && h.s.time <= x.dueAt.Value).Sum(x => Math.Max(0, x.Net));
            Assert.True(backed > 0);
            Assert.Equal(CREDIT_LIMIT - Math.Floor(backed * BANK.advance), Helpers.CreditLimit(h.s));
            Assert.Equal(h.s.economy.cash - Helpers.CreditLimit(h.s), Helpers.CreditLeft(h.s));
            // overdue invoices no longer count
            foreach (var x in b.invoices) x.dueAt = h.s.time - 1;
            h.Run(TICK);
            Assert.Equal(CREDIT_LIMIT, Helpers.CreditLimit(h.s));
            // and the blocker names the live line
            Assert.Contains($"{Format.FmtMoney(-CREDIT_LIMIT)} credit line", Blockers.CreditBlocker(h.s, 1e9));
        }

        [Fact(DisplayName = "service credits come off the client's invoice, capped at a quarter of its charges when it is issued")]
        public void ServiceCreditsCapped()
        {
            var h = Real();
            Harness.Quiet(h.s);
            var ctx = h.Ctx();
            // a client of its own, so the site's own work does not land on the same invoice
            const string client = "Test Client";
            Helpers.Earn(ctx, 1000, "test", null, "", client);
            Helpers.Penalize(ctx, 400, "Late delivery test", null, client);
            var inv = BusinessSystem.Draft(h.s, client);
            Assert.Equal(1000, inv.amount);
            Assert.Equal(400, inv.credits);
            double penalties = h.s.economy.penaltiesToday;
            h.Run(DAY_SIM_SECONDS, () => inv.status != InvoiceStatus.draft);
            Assert.Equal(1000 * PRICING.creditCap, inv.credits);
            Assert.Equal(400 - 1000 * PRICING.creditCap, inv.waived);
            Assert.Contains(h.s.notifications, n => n.title == $"Service credits capped: {client}");
            // damage claims are not capped
            Helpers.Earn(h.Ctx(), 1000, "test", null, "", client);
            Helpers.Penalize(h.Ctx(), 600, "Damage claim test", null, client, 600);
            var next = BusinessSystem.Draft(h.s, client);
            Assert.Equal(600, next.claims);
            Assert.Equal(0, next.credits);
        }

        [Fact(DisplayName = "a carrier's detention, with no client, is paid out of the cash as before")]
        public void DetentionIsPaid()
        {
            var h = Real();
            double cash = h.s.economy.cash;
            Helpers.Penalize(h.Ctx(), 120, "Detention TRK-1");
            Assert.Equal(cash - 120, h.s.economy.cash);
            Assert.DoesNotContain(h.s.progress.business.invoices, x => x.credits > 0);
        }

        [Fact(DisplayName = "Finances' cash change is what the cash really did since midnight, to the dollar, with the cash timing line")]
        public void CashChangeToTheDollar()
        {
            var h = Real();
            ToMidnight(h);
            var tally = new MoneyTally();
            tally.Watch(h.s);
            double start = h.s.economy.cash;
            // over the day: receipts, invoiced work, credits, accruals
            h.Run(20 * HOUR, () => { tally.Watch(h.s); return false; });
            var f = FinanceViews.Today(h.s, Views.Perf(h.s), tally.Today(h.s), new PenaltyRisk(), 1);
            Assert.NotEqual(0, f.timing);
            Assert.Contains(f.lines, l => l.label == "Cash timing: invoices, payroll & rent");
            Assert.Equal(JsMath.Round(h.s.economy.cash - start), JsMath.Round(f.cashChange));
        }

        // -------------------------------------------------------------------------------------------------------------
        // Clients in trouble
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "credit ratings are fixed for the career (a hash of its seed), about half A, a third B, the rest C")]
        public void Ratings()
        {
            Assert.Equal(Rating(20481, "Northgate Retail"), Rating(20481, "Northgate Retail"));
            int a = 0, bb = 0, c = 0;
            for (int i = 0; i < 2000; i++)
            {
                var r = Rating(i, "Client " + i);
                if (r == CreditRating.A) a++;
                else if (r == CreditRating.B) bb++;
                else c++;
            }
            Assert.InRange(a / 2000.0, 0.45, 0.55);
            Assert.InRange(bb / 2000.0, 0.3, 0.4);
            Assert.InRange(c / 2000.0, 0.1, 0.2);
            Assert.Equal(TERMS.express, TermsDays("Sunvale Grocers"));
            Assert.Equal(TERMS.bulk, TermsDays("Kingsport Packaging"));
            Assert.Equal(TERMS.steady, TermsDays("Northgate Retail"));
            Assert.Equal(TERMS.spot, TermsDays("Some Supplier Ltd"));
        }

        [Fact(DisplayName = "a client that fails: its unpaid invoices are written off less what the lien brings back the next day, and its contracts end")]
        public void ClientFails()
        {
            var h = Real();
            ToMidnight(h);
            var b = h.s.progress.business;
            var c = h.s.contracts.active.Values.First();
            string client = c.client;
            double owed = b.invoices.Where(x => x.client == client && BusinessViews.Owing(x)).Sum(x => Math.Max(0, x.Net));
            Assert.True(owed > 0);
            double rep = h.s.reputation;
            // it ran into trouble two days ago: the next daily close fails it
            b.clients = new Dictionary<string, ClientCredit> { [client] = new ClientCredit { troubleAt = h.s.time - CREDIT.troubleDays * DAY_SIM_SECONDS - 1 } };
            foreach (var x in b.invoices) if (x.client == client) x.payAt = null;
            ToMidnight(h);
            var cc = b.clients[client];
            Assert.NotNull(cc.failedAt);
            h.Run(2);
            Assert.DoesNotContain(h.s.contracts.active.Values, x => x.client == client);
            Assert.Contains(h.s.contracts.past, x => x.client == client && x.status == ContractStatus.terminated);
            Assert.DoesNotContain(b.invoices, x => x.client == client && BusinessViews.Owing(x));
            var rec = b.invoices.Single(x => x.recovery == true);
            Assert.Equal($"Administrators of {client}", rec.client);
            Assert.Contains(h.s.economy.ledger, x => x.label == $"Bad debt: {client}");
            Assert.True(ContractSystem.Away(h.s, client));
            // paid by the administrators at 11:00 the next day
            Assert.True(h.Run(2 * DAY_SIM_SECONDS, () => rec.status == InvoiceStatus.paid));
            // nobody walked out: no reputation lost to the client's failure
            Assert.Equal(0, h.s.metrics.repToday?.Get(ReputationCause.clients) ?? 0);
        }

        [Fact(DisplayName = "stopping work for a client needs something overdue; it ends its contracts at no fee and no reputation, and it stays away a week")]
        public void StopWork()
        {
            var h = Real();
            var net = new Network(new List<GameState> { h.s });
            for (int i = 0; i < DAY_SIM_SECONDS / TICK + 30; i++) net.Tick();
            var s = net.Active.state;
            string client = s.contracts.active.Values.First().client;
            Assert.NotNull(net.StopWorkBlocker(client));
            foreach (var x in s.progress.business.invoices) if (x.client == client && x.status == InvoiceStatus.open) x.dueAt = s.time - 1;
            Assert.Null(net.StopWorkBlocker(client));
            double rep = s.reputation, cash = s.economy.cash;
            Assert.True(net.StopWork(client).ok);
            Assert.DoesNotContain(s.contracts.active.Values, x => x.client == client);
            Assert.Equal(rep, s.reputation);
            Assert.Equal(cash, s.economy.cash);
            Assert.True(ContractSystem.Away(s, client));
            Assert.False(net.StopWork(client).ok);
        }

        // -------------------------------------------------------------------------------------------------------------
        // People
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "the chance of resigning: about two in five a year, more on low pay, poor welfare, nights and for rookies")]
        public void QuitChance()
        {
            var h = Real();
            var m = h.s.staff.Values.First(x => x.role == StaffRole.@operator && x.shift == ShiftId.day);
            double basic = 1 - JsMath.Pow(1 - TURNOVER.perYear, 1 / YEAR_DAYS);
            double welfare = StaffSystem.SiteWelfare(h.s).score;
            double w = welfare < Morale.MORALE.poor ? TURNOVER.welfarePoor : welfare >= Morale.MORALE.good ? TURNOVER.welfareGood : 1;
            double at = BusinessStaff.QuitChance(h.s, m);
            Assert.Equal(basic * w * TURNOVER.skill[Staff.SkillLevel(m.xp) - 1], at, 12);
            Assert.True(h.cmd.SetPay(PayLevel.below).ok);
            Assert.True(BusinessStaff.QuitChance(h.s, m) > at * 1.5);
            m.shift = ShiftId.night;
            Assert.True(BusinessStaff.QuitChance(h.s, m) > at * 1.5 * TURNOVER.night * 0.99);
        }

        [Fact(DisplayName = "someone who resigns works to the end of their next shift, then goes: the post is recruited for, with an agency temp meanwhile")]
        public void ResignAndRecruit()
        {
            var h = Real();
            Harness.Quiet(h.s);
            var m = h.s.staff.Values.First(x => x.role == StaffRole.checker && x.shift == ShiftId.night);
            m.leavesAt = MoraleSystem.LeaveAt(h.s, m);
            StaffSystem.SyncRoster(h.s);
            // the replacement is recruited for at once
            var v = BusinessStaff.Open(h.s, ShiftId.night, StaffRole.checker);
            Assert.Single(v);
            Assert.Equal(h.s.time + RECRUIT.floorHours * HOUR, v[0].readyAt, 6);
            var before = h.s.staff.Values.Select(x => x.id).ToHashSet();
            Assert.True(h.Run(2 * DAY_SIM_SECONDS, () => h.s.staff[m.id] == null));
            // and the hire starts when it is ready, its fee paid then
            Assert.Null(h.s.staffing.vacancies);
            var states = new List<GameState> { h.s };
            Assert.Equal(RECRUIT.floorFee, BusinessViews.MonthLines(states, h.s.progress.business, 0, true, out _).Get(BizLine.recruitment));
            Assert.Contains(h.s.staff.Values, x => x.role == StaffRole.checker && x.shift == ShiftId.night && !x.dismissed && x.agency != true && !before.Contains(x.id));
        }

        [Fact(DisplayName = "a new post: recruited for, an agency temp covering it until the hire starts; with agency cover off it waits empty")]
        public void NewPost()
        {
            var h = Real();
            Harness.Quiet(h.s);
            int want = StaffSystem.Wanted(h.s, ShiftId.evening, StaffRole.checker);
            Assert.True(h.cmd.SetStaffCount(ShiftId.evening, FloorRole.checker, want + 1).ok);
            var temps = h.s.staff.Values.Where(x => x.role == StaffRole.checker && x.shift == ShiftId.evening && x.agency == true && !x.dismissed).ToList();
            Assert.Single(temps);
            Assert.Single(BusinessStaff.Open(h.s, ShiftId.evening, StaffRole.checker));
            h.Run(RECRUIT.floorHours * HOUR + 60);
            Assert.Empty(BusinessStaff.Open(h.s, ShiftId.evening, StaffRole.checker));
            Assert.True(temps[0].dismissed);
            // agency cover off: the next post waits empty
            Assert.True(h.cmd.SetAgencyCover(false).ok);
            Assert.True(h.cmd.SetStaffCount(ShiftId.evening, FloorRole.checker, want + 2).ok);
            Assert.Equal(want + 1, h.s.staff.Values.Count(x => x.role == StaffRole.checker && x.shift == ShiftId.evening && !x.dismissed));
            Assert.Single(BusinessStaff.Open(h.s, ShiftId.evening, StaffRole.checker));
        }

        [Fact(DisplayName = "nobody resigns in a career's first days, and resignations are a hashed roll: the same seed, the same leavers")]
        public void Resignations()
        {
            var a = Real();
            a.Run(DAY_SIM_SECONDS * (TURNOVER.firstDay - 1) - HOUR);
            Assert.DoesNotContain(a.s.staff.Values, x => x.leavesAt != null);
            var b = Real();
            for (int d = 0; d < 12; d++)
            {
                var ctx = b.Ctx();
                BusinessStaff.Resignations(ctx, TURNOVER.firstDay + d);
            }
            var c = Real();
            for (int d = 0; d < 12; d++) BusinessStaff.Resignations(c.Ctx(), TURNOVER.firstDay + d);
            var left = b.s.staff.Values.Where(x => x.leavesAt != null).Select(x => x.id).ToList();
            Assert.Equal(left, c.s.staff.Values.Where(x => x.leavesAt != null).Select(x => x.id).ToList());
            Assert.NotEmpty(left);
        }

        [Fact(DisplayName = "April's pay review: the market's pay and the price list rise, once a year, and wages follow")]
        public void PayReview()
        {
            var h = Real();
            Harness.Quiet(h.s);
            var m = h.s.staff.Values.First();
            double wage = Pay.Wage(h.s, m);
            var ctx = h.Ctx();
            // the first day of April in the career's first year (October is month 0 of the calendar)
            int april = League.FirstDay((REVIEW.month + 12 - Weather.CALENDAR.startMonth) % 12);
            Assert.Equal(REVIEW.month, Weather.MonthOf(april));
            h.s.progress.business.companyDay = april - 1;
            BusinessSystem.CloseDay(ctx, april - 1, april);
            var b = h.s.progress.business;
            Assert.InRange(b.wageIndex, 1 + REVIEW.wageLow - 1e-9, 1 + REVIEW.wageHigh + 1e-9);
            Assert.InRange(b.priceIndex, 1 + REVIEW.inflationLow, b.wageIndex);
            Assert.Equal(wage * b.wageIndex, Pay.Wage(h.s, m), 9);
            Assert.Equal(0, b.reviewYear);
            // once a year
            double idx = b.wageIndex;
            b.companyDay = april;
            BusinessSystem.CloseDay(ctx, april, april + 1);
            Assert.Equal(idx, b.wageIndex);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Contracts
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "new offers and renewals are priced the real way: a fixed charge plus per pallet, indexed to the price list; strict terms and a counter-offer scale the fixed charge too")]
        public void Offers()
        {
            var h = Real();
            Harness.Quiet(h.s);
            var offer = ContractSystem.ForceOffer(h.Ctx());
            Assert.NotNull(offer);
            Assert.True(offer.terms.fixedPerDay > 0);
            Assert.Equal(1, offer.terms.index);
            var strict = ContractSystem.TermsFor(offer, TermsChoice.strict);
            Assert.True(strict.fixedPerDay > offer.terms.fixedPerDay);
            var card = ContractViews.Offer(h.s, offer);
            Assert.StartsWith(Format.FmtMoney(offer.terms.fixedPerDay.Value) + " a day fixed + ", card.pay);
            Assert.NotNull(card.credit);
            // the price list up 4%: a renewal is indexed
            var c = h.s.contracts.active.Values.First();
            double fixedBefore = c.terms.fixedPerDay.Value, outBefore = c.terms.rateOut;
            h.s.progress.business.priceIndex = 1.04;
            var t = c.terms.Copy();
            BusinessSystem.RenewTerms(h.s, t, c.client);
            Assert.Equal(JsMath.Round(outBefore * 1.04), t.rateOut);
            Assert.Equal(JsMath.Round(fixedBefore * 1.04 / 10) * 10, t.fixedPerDay);
            Assert.Equal(1.04, t.index);
            // classic offers keep no fixed charge and name no credit
            var cl = Classic();
            Harness.Quiet(cl.s);
            var co = ContractSystem.ForceOffer(cl.Ctx());
            Assert.Null(co.terms.fixedPerDay);
            Assert.Null(ContractViews.Offer(cl.s, co).credit);
        }

        [Fact(DisplayName = "some renewals are put out to tender: the renewal matches a rival's 2-6% lower price; the bulk shippers most often")]
        public void Retender()
        {
            var h = Real();
            int tendered = 0, bulk = 0, bulkTendered = 0;
            var c = h.s.contracts.active.Values.First();
            for (int i = 0; i < 400; i++)
            {
                c.endsAt = 1000 + i * 7919;
                double? cut = BusinessSystem.Retender(h.s, c);
                if (cut == null) continue;
                tendered++;
                Assert.InRange(cut.Value, RETENDER.cutLow, RETENDER.cutHigh);
            }
            Assert.InRange(tendered, 1, 399);
            foreach (var name in new[] { "Kingsport Packaging", "Lakeview Hardware", "Ironworks Supply", "Chemco Solutions" })
                for (int i = 0; i < 100; i++)
                {
                    c.client = name;
                    c.endsAt = 5000 + i * 104729;
                    bulk++;
                    if (BusinessSystem.Retender(h.s, c) != null) bulkTendered++;
                }
            Assert.InRange(bulkTendered / (double)bulk, RETENDER.bulk - 0.1, RETENDER.bulk + 0.1);
            // a renewal put out to tender is priced at the rival's level and says so
            c.client = "Kingsport Packaging";
            for (int i = 0; ; i++)
            {
                c.endsAt = 9000 + i * 13;
                if (BusinessSystem.Retender(h.s, c) != null) break;
            }
            double outBefore = c.terms.rateOut;
            c.renewalOffered = false;
            Harness.Quiet(h.s);
            h.s.time = c.endsAt - RENEWAL_LEAD_SECONDS + 1;
            h.Run(2);
            var renewal = h.s.contracts.offers.Single(o => o.renewalOf == c.id);
            Assert.NotNull(renewal.rivalCut);
            Assert.Equal(JsMath.Round(outBefore * (1 - renewal.rivalCut.Value)), renewal.terms.rateOut);
            Assert.NotNull(ContractViews.Offer(h.s, renewal).tender);
            Assert.Contains(h.s.notifications, n => n.title == "Kingsport Packaging has put its work out to tender");
        }

        static readonly double RENEWAL_LEAD_SECONDS = Contracts.RENEWAL.lead * SIM_SECONDS_PER_GAME_MINUTE;

        [Fact(DisplayName = "the day's profit target asks for the real books' thinner share")]
        public void ProfitTarget()
        {
            var h = Real();
            var c = Classic();
            var real = Daily.MakeDailyTarget(new List<GameState> { h.s }, 2, 24, 0, 0, DailyKind.profit);
            var classic = Daily.MakeDailyTarget(new List<GameState> { c.s }, 2, 24, 0, 0, DailyKind.profit);
            Assert.True(real.net < classic.net);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Switching a classic career, and the accounts
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "an old career (a 1.11.0 save) loads, switches to the real books once, keeps its running contracts' terms and pays the rest of the month ahead")]
        public void SwitchAnOldCareer()
        {
            var res = SaveSystem.RestoreSave(Fixture.Load("saves/v1.11.0-grow-day4.json"));
            Assert.NotNull(res);
            var states = new List<GameState> { res.state };
            states.AddRange(res.others);
            var net = new Network(states, res.selectedSite);
            for (int i = 0; i < 600; i++) net.Tick();
            var s = net.Active.state;
            Assert.Null(net.progress.business);
            var terms = s.contracts.active.Values.ToDictionary(c => c.id, c => Harness.Fingerprint(c.terms));
            double cash = s.economy.cash;
            Assert.True(net.StartRealBusiness().ok);
            Assert.NotNull(net.progress.business);
            Assert.False(net.StartRealBusiness().ok);
            foreach (var c in s.contracts.active.Values) Assert.Equal(terms[c.id], Harness.Fingerprint(c.terms));
            var rent = s.economy.ledger.Last(x => x.kind == LedgerKind.payment);
            Assert.StartsWith("Rent, rates & insurance: ", rent.label);
            Assert.True(s.economy.cash < cash);
            for (int i = 0; i < DAY_SIM_SECONDS / TICK; i++)
            {
                net.Tick();
                if (i % 60 == 0) net.DrainEffects();
            }
            Assert.False(net.GameOver);
            Assert.NotEmpty(net.progress.business.months);
            var acc = BusinessViews.Accounts(net.States, net.progress, net.Active.state);
            Assert.NotNull(acc);
            Assert.NotEmpty(acc.thisMonth.lines);
        }

        [Fact(DisplayName = "a real career with two sites plays two days with its books whole: invariants hold every hour, no invoice is lost, the company's cash is one")]
        public void TwoSitesPlayOn()
        {
            var h = Real(777);
            var net = new Network(new List<GameState> { h.s });
            net.progress.level = 2;
            net.Active.state.economy.cash = 80000;
            net.Spread(net.Active.state);
            Assert.True(net.OpenSite("riverside").ok);
            var riverside = net.sites["riverside"].state;
            Assert.NotNull(riverside.economy.biz);
            Assert.All(riverside.contracts.active.Values, c => Assert.True(c.terms.fixedPerDay > 0));
            Assert.Null(riverside.staffing.vacancies);
            for (int i = 0; i < 2 * DAY_SIM_SECONDS / TICK; i++)
            {
                net.Tick();
                if (i % 60 == 0) net.DrainEffects();
                if (i % (int)(HOUR / TICK) != 0) continue;
                foreach (var s in net.States) Assert.Empty(Invariants.CheckInvariants(s));
            }
            Assert.False(net.GameOver);
            var b = net.progress.business;
            Assert.Contains(b.invoices, x => x.site == "riverside");
            Assert.Contains(b.invoices, x => x.site == "southfield");
            Assert.Equal(net.States[0].economy.cash, net.States[1].economy.cash);
            Assert.All(b.months, m => Assert.True(m.days >= 1));
            var acc = BusinessViews.Accounts(net.States, net.progress, net.Active.state);
            Assert.True(acc.thisMonth.revenue > 0);
        }

        [Fact(DisplayName = "the month's account adds up: revenue less every line is the operating profit, and with the day so far it matches the day's net")]
        public void AccountAddsUp()
        {
            var h = Real();
            h.Run(DAY_SIM_SECONDS + 12 * HOUR);
            var states = new List<GameState> { h.s };
            var b = h.s.progress.business;
            var v = BusinessViews.Month(states, b, 0, true);
            double items = 0;
            foreach (var l in v.lines) if (l.row == PnlRow.item) items += l.amount;
            Assert.Equal(v.profit, items, 0);
            // before depreciation and interest it is the economy's net: the closed day's record and today so far
            double net = h.s.economy.days.Sum(d => d.revenue - d.costs - d.penalties) + h.s.economy.revenueToday - h.s.economy.costsToday - h.s.economy.penaltiesToday;
            double dep = BusinessViews.Depreciation(states, b, 0, true);
            // (each line is rounded to the dollar)
            Assert.InRange(v.profit + dep - net, -v.lines.Count, v.lines.Count);
            var acc = BusinessViews.Accounts(states, h.s.progress, h.s);
            Assert.Equal(7, acc.forecast.Count);
            Assert.NotEmpty(acc.debtors);
            Assert.NotEmpty(acc.kpis);
        }
    }
}
