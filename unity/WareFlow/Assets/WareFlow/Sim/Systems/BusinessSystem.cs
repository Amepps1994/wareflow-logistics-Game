using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Business;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// BusinessSystem (round 4): the real business's books (Config/Business). In a career that keeps them, every tick it
    /// accrues the building's and the equipment's running costs and each contract's fixed daily charge, and once a sim
    /// second it banks the clients' payments that are due, writes off what a failed client owed and ends its contracts.
    /// At each site's midnight (CloseDay, from EconomySystem's day rollover) it issues the day's invoices, pays the payroll
    /// and the day's bills, pays a new month's rent, rates and insurance in advance, rolls each person's chance of
    /// resigning and adds the day to the monthly accounts; the first site to close a day also does the company's part
    /// (the bank's interest, the April pay review, the clients' money troubles). Revenue and penalties are billed to the
    /// client's invoice by Helpers.Earn and Helpers.Penalize. Every roll is a hash (Business.Roll), never the game's random
    /// stream. On a classic career it does nothing at all.
    /// </summary>
    public static partial class BusinessSystem
    {
        const double HOUR = SIM_SECONDS_PER_GAME_MINUTE * 60;
        const double DAY = DAY_SIM_SECONDS;

        /// <summary>The ledger line the fixed charges are booked under (merged while they follow each other).</summary>
        public const string FIXED_LABEL = "Fixed charges";

        // -------------------------------------------------------------------------------------------------------------
        // Opening the books
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>The real business begins for a career (its progress is shared by every site): the books, empty.</summary>
        public static BusinessState Begin(Progress p, int seed, int day)
        {
            if (p.business != null) return p.business;
            p.business = new BusinessState { seed = seed, since = day, companyDay = day };
            return p.business;
        }

        /// <summary>
        /// Open the books at one site: its counters, the rest of this month's rent, rates and insurance paid in advance, and
        /// (`reprice`: a new career or a newly opened site) its opening clients' terms priced the real way, as a fixed charge
        /// plus per pallet, at the rates they signed with the site before (not the market's: they came with it). A site
        /// switched over keeps its running contracts as they are until they renew.
        /// </summary>
        public static void OpenSite(SimContext ctx, bool reprice)
        {
            var s = ctx.s;
            if (!On(s)) return;
            var biz = Biz(s);
            if (reprice)
                foreach (var c in s.contracts.active.ValuesInPlace)
                    if (c.status == ContractStatus.active && c.terms.fixedPerDay == null) PriceTerms(s, c.terms, c.client, false);
            if (biz.paidMonth < League.MonthOf(s.day)) PayMonthAhead(ctx, s.day, true);
        }

        /// <summary>The site's real-business counters for today, made when first needed.</summary>
        public static BizDay Biz(GameState s)
        {
            var e = s.economy;
            return e.biz ??= new BizDay { day = s.day };
        }

        static void Add(Dictionary<BizLine, double> d, BizLine k, double v) => d[k] = d.Get(k) + v;

        // -------------------------------------------------------------------------------------------------------------
        // Pricing (Config/Business PRICING): a fixed daily charge plus a rate per pallet
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Price terms the real way, in place: the price list (Business.PriceIndex) and the client's credit (C-rated work pays
        /// more), then PRICING.fixedShare of the expected daily value moved into a fixed daily charge, the per-pallet rates
        /// losing as much. Noted with the price index it was priced at, for indexation at renewal.
        /// </summary>
        public static void PriceTerms(GameState s, ContractTerms t, string client, bool market = true)
        {
            double k = (market ? PRICING.market : 1) * PriceIndex(s) * CREDIT.pay[(int)Rating(s, client)];
            t.rateIn = JsMath.Round(t.rateIn * k);
            t.rateOut = JsMath.Round(t.rateOut * k);
            t.fixedPerDay = null;
            double value = ContractSystem.DailyValue(t);
            t.fixedPerDay = JsMath.Round(value * PRICING.fixedShare / 10) * 10;
            t.rateIn = JsMath.Round(t.rateIn * (1 - PRICING.fixedShare));
            t.rateOut = JsMath.Round(t.rateOut * (1 - PRICING.fixedShare));
            t.index = PriceIndex(s);
        }

        /// <summary>
        /// A renewal's terms: indexed to the price list since the terms were priced (the running contract's own index, or
        /// where the books began), and a per-pallet contract from before the switch is priced the real way.
        /// </summary>
        public static void RenewTerms(GameState s, ContractTerms t, string client)
        {
            if (t.fixedPerDay == null)
            {
                PriceTerms(s, t, client);
                return;
            }
            double k = PriceIndex(s) / (t.index ?? 1);
            t.rateIn = JsMath.Round(t.rateIn * k);
            t.rateOut = JsMath.Round(t.rateOut * k);
            t.fixedPerDay = JsMath.Round(t.fixedPerDay.Value * k / 10) * 10;
            t.index = PriceIndex(s);
        }

        /// <summary>
        /// Whether a contract coming up for renewal is put out to tender, and the cut a rival quoted (null: renewed as usual).
        /// Only a contract priced the real way (a per-pallet one from before the switch is first priced the real way); a
        /// hashed roll by the client's style (RETENDER).
        /// </summary>
        public static double? Retender(GameState s, Contract c)
        {
            var b = s.progress.business;
            if (b == null || c.terms.fixedPerDay == null) return null;
            var style = Data.Clients.ClientDef(c.client)?.style ?? Data.ClientStyle.steady;
            double chance = style == Data.ClientStyle.bulk ? RETENDER.bulk : style == Data.ClientStyle.express ? RETENDER.express : RETENDER.steady;
            string key = $"{c.id}:{JsMath.Round(c.endsAt)}";
            if (Roll(b.seed, "tender:" + key) >= chance) return null;
            double cut = RETENDER.cutLow + Roll(b.seed, "cut:" + key) * (RETENDER.cutHigh - RETENDER.cutLow);
            return JsMath.Round(cut * 200) / 200;
        }

        /// <summary>Scale a contract's fixed charge with its rates (strict or relaxed terms, a counter-offer met).</summary>
        public static void ScaleFixed(ContractTerms t, double k)
        {
            if (t.fixedPerDay != null) t.fixedPerDay = JsMath.Round(t.fixedPerDay.Value * k / 10) * 10;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Billing: what Helpers.Earn and Helpers.Penalize do in a real career
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Who a shipment's charges are invoiced to: its contract's client, or the customer named on a one-off load.</summary>
        public static string ClientOf(GameState s, Shipment sh)
        {
            if (sh == null) return null;
            if (!string.IsNullOrEmpty(sh.contractId))
            {
                var c = s.contracts.active[sh.contractId] ?? s.contracts.past.FindFirst(k => k.id == sh.contractId);
                if (c != null) return c.client;
            }
            return sh.customer;
        }

        /// <summary>Today's invoice to a client at this site, started when first needed.</summary>
        public static Invoice Draft(GameState s, string client)
        {
            var b = s.progress.business;
            foreach (var x in b.invoices)
                if (x.status == InvoiceStatus.draft && x.site == s.siteId && x.client == client && x.day == s.day) return x;
            var inv = new Invoice { id = $"INV-{++b.invoiceSeq}", site = s.siteId, client = client, day = s.day, status = InvoiceStatus.draft };
            b.invoices.Add(inv);
            return inv;
        }

        /// <summary>Who pays for work with no client named: one-off customers.</summary>
        public const string ONE_OFF = "One-off customers";

        /// <summary>The client's month so far, in this month's book (made when first needed).</summary>
        static ClientMonth ClientMonthOf(GameState s, string client)
        {
            var book = MonthOf(s.progress.business, League.MonthOf(s.day));
            var all = book.clients ??= new Dictionary<string, ClientMonth>();
            if (!all.TryGetValue(client, out var cm)) all[client] = cm = new ClientMonth();
            return cm;
        }

        /// <summary>
        /// Revenue earned for a client goes on its invoice, not into the cash: the cash comes when it pays. `pallets` handled
        /// for it count towards its share of the costs (BusinessViews' client margins).
        /// </summary>
        public static void Bill(GameState s, string client, double amount, BizLine line, int pallets = 0)
        {
            if (amount == 0) return;
            client ??= ONE_OFF;
            var biz = Biz(s);
            Draft(s, client).amount += amount;
            Add(biz.lines, line, amount);
            biz.timing -= amount;
            var cm = ClientMonthOf(s, client);
            cm.billed += amount;
            cm.pallets += pallets;
        }

        /// <summary>
        /// A late penalty or damage claim a client charges comes off its invoice (a service credit, or a claim) instead of
        /// out of the cash. The economy's penalty counters are kept by the caller.
        /// </summary>
        public static void Credit(GameState s, string client, double credit, double claims)
        {
            client ??= ONE_OFF;
            var biz = Biz(s);
            var inv = Draft(s, client);
            inv.credits += credit;
            inv.claims += claims;
            Add(biz.lines, BizLine.credits, credit);
            Add(biz.lines, BizLine.claims, claims);
            biz.timing += credit + claims;
            ClientMonthOf(s, client).credits += credit + claims;
        }

        /// <summary>
        /// A cost paid now, without a context: the recruitment fee from the roster's sync. Into the day's costs, the
        /// line, the cash and the ledger.
        /// </summary>
        public static void Charge(GameState s, double amount, BizLine line, string label)
        {
            if (amount <= 0) return;
            var e = s.economy;
            e.cash -= amount;
            e.costsToday += amount;
            e.costsTotal += amount;
            Add(Biz(s).lines, line, amount);
            e.ledger.Add(new LedgerEntry { t = s.time, kind = LedgerKind.cost, amount = -amount, label = label });
            if (e.ledger.Count > 80) e.ledger.RemoveRange(0, e.ledger.Count - 80);
        }

        /// <summary>An investment (Helpers.Spend's purchases): counted in the month's capital spending, written off over a year.</summary>
        public static void Capex(GameState s, double amount)
        {
            if (!On(s)) return;
            Add(Biz(s).lines, BizLine.capex, amount);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The building and its equipment (Config/Business FACILITY)
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>What running the site's building really costs a day (the classic rate for its size, FACILITY.scale times over): the real lines share it out.</summary>
        public static double FacilityDay(GameState s) => Warehouse.FacilityPerHour(s, ECONOMY.facilityPerHour) * 24 * FACILITY.scale;

        /// <summary>The month's insurance premium at a site: its share of the building, loaded for recent accidents, less the risk controls.</summary>
        public static double InsuranceMonth(GameState s)
        {
            int day = Format.DayOf(s.time);
            int accidents = 0;
            if (s.safety?.accidentDays != null)
                foreach (int d in s.safety.accidentDays) if (day - d < FACILITY.accidentDays) accidents++;
            double load = 1 + Math.Min(FACILITY.accidentMax, FACILITY.accidentLoad * accidents);
            double controls = (s.upgrades.Get(UpgradeId.pedestrianBarriers) > 0 ? FACILITY.controlDiscount : 0) + (s.upgrades.Get(UpgradeId.safetyTraining) > 0 ? FACILITY.controlDiscount : 0);
            return JsMath.Round(FacilityDay(s) * FACILITY.insurance * League.MONTH_DAYS * load * (1 - controls));
        }

        /// <summary>A day's utilities in the calendar month of `day` (heating and lighting cost more in winter).</summary>
        public static double UtilitiesDay(GameState s, int day) => FacilityDay(s) * FACILITY.utilities * FACILITY.utilitiesMonth[Weather.MonthOf(day)];

        /// <summary>Running costs a day by line, as they accrue now (before the accountants' cut on the ones they can negotiate).</summary>
        public static Dictionary<BizLine, double> OverheadsPerDay(GameState s)
        {
            var biz = Biz(s);
            double f = FacilityDay(s);
            return new Dictionary<BizLine, double>
            {
                [BizLine.rent] = f * FACILITY.rent,
                [BizLine.rates] = f * FACILITY.rates,
                [BizLine.insurance] = biz.insuranceMonth / League.MONTH_DAYS,
                [BizLine.utilities] = UtilitiesDay(s, Format.DayOf(s.time)),
                [BizLine.upkeep] = f * FACILITY.upkeep,
                [BizLine.systems] = f * FACILITY.systems,
                [BizLine.leases] = s.forklifts.Count * FACILITY.leasePerHour * 24,
            };
        }

        /// <summary>The lines paid daily by direct debit (the rest are paid a month ahead); the accountants negotiate these down.</summary>
        public static bool PaidDaily(BizLine k) => k == BizLine.utilities || k == BizLine.upkeep || k == BizLine.systems || k == BizLine.leases;

        static readonly BizLine[] OVERHEAD_LINES = { BizLine.rent, BizLine.rates, BizLine.insurance, BizLine.utilities, BizLine.upkeep, BizLine.systems, BizLine.leases };

        /// <summary>Book whole dollars of an accrued running cost: into the day's costs and its line; paid daily or a month ahead already.</summary>
        static void BookAccrual(GameState s, BizDay biz, BizLine k, double min)
        {
            double a = biz.acc.Get(k);
            if (a < min) return;
            double amount = Math.Floor(a);
            biz.acc[k] = a - amount;
            var e = s.economy;
            e.costsToday += amount;
            e.costsTotal += amount;
            Add(biz.lines, k, amount);
            // the cost is in today's profit but no cash has moved for it: a month's rent went out ahead, the bills go at midnight
            biz.timing += amount;
            if (PaidDaily(k)) biz.billsOwed += amount;
            // the employer's on-costs go with the payroll
            else if (k == BizLine.onCosts) biz.wagesOwed += amount;
        }

        /// <summary>
        /// Pay a month's rent, rates and insurance in advance (from `day` to the month's end: the whole month on its first day).
        /// </summary>
        static void PayMonthAhead(SimContext ctx, int day, bool partial)
        {
            var s = ctx.s;
            var biz = Biz(s);
            int month = League.MonthOf(day);
            int daysLeft = partial ? League.LastDay(month) - day + 1 : League.MONTH_DAYS;
            double f = FacilityDay(s);
            double share = (double)daysLeft / League.MONTH_DAYS;
            biz.insuranceMonth = InsuranceMonth(s);
            double rent = JsMath.Round(f * (FACILITY.rent + FACILITY.rates) * daysLeft);
            double insurance = JsMath.Round(biz.insuranceMonth * share);
            biz.paidMonth = month;
            Pay(ctx, rent + insurance, $"Rent, rates & insurance: {Weather.MONTHS[Weather.MonthOf(day)]}{(partial && daysLeft < League.MONTH_DAYS ? " (rest of the month)" : "")}");
        }

        /// <summary>Money out that is no cost of today (it was booked as it accrued, or is paid ahead): cash, ledger, timing.</summary>
        static void Pay(SimContext ctx, double amount, string label)
        {
            if (amount <= 0) return;
            var s = ctx.s;
            s.economy.cash -= amount;
            Biz(s).timing -= amount;
            Helpers.AddLedger(ctx, LedgerKind.payment, -amount, label);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The tick
        // -------------------------------------------------------------------------------------------------------------

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            var b = s.progress.business;
            if (b == null || s.gameOver) return;
            var biz = Biz(s);
            double dt = ctx.dt;
            // running costs accrue; the accountants negotiate the bills (not the rent, rates or insurance) down
            double cut = OfficeEffects.Of(s).costCut;
            foreach (var kv in OverheadsPerDay(s))
            {
                double perSecond = kv.Value / DAY;
                double k = PaidDaily(kv.Key) ? 1 - cut : 1;
                if (k < 1 && s.office != null) s.office.costSavedToday += perSecond * cut * dt;
                biz.acc[kv.Key] = biz.acc.Get(kv.Key) + perSecond * k * dt;
                BookAccrual(s, biz, kv.Key, 25);
            }
            // the employer's on-costs, as the wages accrue them (StaffSystem.PayWages)
            BookAccrual(s, biz, BizLine.onCosts, 25);
            // each contract's fixed daily charge, billed as it accrues
            foreach (var c in s.contracts.active.ValuesInPlace)
            {
                if (c.status != ContractStatus.active || !(c.terms.fixedPerDay > 0)) continue;
                double a = biz.fixedAcc.Get(c.id) + c.terms.fixedPerDay.Value / DAY * dt;
                if (a >= 25) a -= BillFixed(ctx, c, Math.Floor(a));
                biz.fixedAcc[c.id] = a;
            }
            // the bank's interest on an overdrawn balance, once a tick for the company
            if (b.interestTick != s.tick)
            {
                b.interestTick = s.tick;
                if (s.economy.cash < 0) b.interestAcc += -s.economy.cash * BANK.rate / YEAR_DAYS / DAY * dt;
            }
            if (s.tick % 30 != 19) return;
            Receipts(ctx);
            Failures(ctx);
            BusinessStaff.Leavers(ctx);
        }

        /// <summary>Bill a contract's accrued fixed charge (merged into the ledger line before it while they follow each other).</summary>
        static double BillFixed(SimContext ctx, Contract c, double amount)
        {
            var s = ctx.s;
            var e = s.economy;
            e.revenueToday += amount;
            e.revenueTotal += amount;
            Bill(s, c.client, amount, BizLine.fixedFees);
            var last = e.ledger.Last();
            if (last != null && last.kind == LedgerKind.revenue && last.label == FIXED_LABEL && s.time - last.t < 60)
            {
                last.amount += amount;
                last.t = s.time;
            }
            else Helpers.AddLedger(ctx, LedgerKind.revenue, amount, FIXED_LABEL);
            return amount;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Payments in
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>The site's invoices due to be paid now are paid: into the cash.</summary>
        static void Receipts(SimContext ctx)
        {
            var s = ctx.s;
            var b = s.progress.business;
            foreach (var inv in b.invoices)
            {
                if (inv.status != InvoiceStatus.open || inv.site != s.siteId || inv.payAt == null || s.time < inv.payAt.Value) continue;
                Settle(ctx, inv);
            }
        }

        static void Settle(SimContext ctx, Invoice inv)
        {
            var s = ctx.s;
            double net = JsMath.Round(inv.Net);
            inv.status = InvoiceStatus.paid;
            inv.settledAt = s.time;
            s.economy.cash += net;
            Biz(s).timing += net;
            if (net != 0) Helpers.AddLedger(ctx, net > 0 ? LedgerKind.receipt : LedgerKind.payment, net, net > 0 ? $"Paid by {inv.client} ({inv.id})" : $"Credit note to {inv.client} ({inv.id})");
        }

        /// <summary>When an invoice to this client issued now would be due, and when it will really be paid (null: it will not).</summary>
        static void SetTerms(GameState s, Invoice inv)
        {
            var b = s.progress.business;
            int terms = TermsDays(inv.client);
            inv.dueAt = WarningSystem.TimeAt(inv.day + terms + 1, 0);
            if (InTrouble(b, inv.client))
            {
                inv.payAt = null;
                return;
            }
            var rating = inv.recovery == true ? CreditRating.A : Rating(s, inv.client);
            double chase = Math.Max(CREDIT.chaseFloor, 1 - CREDIT.chase * OfficeEffects.Of(s).strength.Get(OfficeRole.accountant));
            int late = Roll(b.seed, "late:" + inv.id) < CREDIT.lateChance[(int)rating] * chase ? 1 + (int)Math.Floor(Roll(b.seed, "lateDays:" + inv.id) * CREDIT.lateDays[(int)rating]) : 0;
            double hour = TERMS.payFrom + Roll(b.seed, "hour:" + inv.id) * (TERMS.payTo - TERMS.payFrom);
            inv.payAt = Math.Max(s.time, WarningSystem.TimeAt(inv.day + terms + late, hour));
        }

        /// <summary>Issue the site's invoices for the day's work (and any older left as drafts): service credits capped, terms set.</summary>
        static void IssueInvoices(SimContext ctx, int closingDay)
        {
            var s = ctx.s;
            var b = s.progress.business;
            var e = s.economy;
            var biz = Biz(s);
            foreach (var inv in b.invoices)
            {
                if (inv.status != InvoiceStatus.draft || inv.site != s.siteId || inv.day > closingDay) continue;
                inv.status = InvoiceStatus.open;
                inv.issuedAt = s.time;
                // a real SLA caps the service credits at a share of the charges: what is over it is waived
                double cap = Math.Max(0, inv.amount * PRICING.creditCap);
                if (inv.credits > cap)
                {
                    double waived = JsMath.Round(inv.credits - cap);
                    if (waived > 0)
                    {
                        inv.waived = waived;
                        inv.credits -= waived;
                        e.penaltiesToday -= waived;
                        e.penaltiesTotal -= waived;
                        Add(biz.lines, BizLine.credits, -waived);
                        biz.timing -= waived;
                        ClientMonthOf(s, inv.client).credits -= waived;
                        Helpers.Record(ctx, NotificationSeverity.info, $"Service credits capped: {inv.client}", $"Day {inv.day}'s credits came to more than {Js.S(JsMath.Round(PRICING.creditCap * 100))}% of {inv.client}'s charges, so {Format.FmtMoney(waived)} of them is waived, as the contract caps them.", null, NotificationLink.finance);
                    }
                }
                SetTerms(s, inv);
                // nothing owed, or a credit note: settled now
                if (inv.Net <= 0) Settle(ctx, inv);
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Clients' money troubles (CREDIT)
        // -------------------------------------------------------------------------------------------------------------

        static ClientCredit CreditOf(BusinessState b, string client) => b.clients != null && b.clients.TryGetValue(client, out var c) ? c : null;

        /// <summary>The client has stopped paying (it fails soon) or has failed.</summary>
        public static bool InTrouble(BusinessState b, string client) => CreditOf(b, client)?.troubleAt != null;

        /// <summary>The client went into administration.</summary>
        public static bool Failed(BusinessState b, string client) => CreditOf(b, client)?.failedAt != null;

        /// <summary>Clients the company works for or is owed by now, by name, in a fixed order.</summary>
        static List<string> Debtors(GameState s)
        {
            var o = new List<string>();
            foreach (var inv in s.progress.business.invoices)
                if ((inv.status == InvoiceStatus.open || inv.status == InvoiceStatus.draft) && inv.recovery != true && !o.Contains(inv.client)) o.Add(inv.client);
            return o;
        }

        /// <summary>
        /// A day closed for the company: each client it is owed by may run into trouble (a hashed roll by its rating), and
        /// stop paying; one in trouble CREDIT.troubleDays fails. Not in a career's first days, nor a site's opening clients
        /// in their first term.
        /// </summary>
        static void Troubles(SimContext ctx, int closingDay)
        {
            var s = ctx.s;
            var b = s.progress.business;
            foreach (string client in Debtors(s))
            {
                var cc = CreditOf(b, client);
                if (cc?.troubleAt != null)
                {
                    if (cc.failedAt == null && s.time >= cc.troubleAt.Value + CREDIT.troubleDays * DAY) Fail(ctx, client, cc);
                    continue;
                }
                // (a supplier or a one-off customer is no client of the company's)
                if (closingDay < TURNOVER.firstDay + 2 || Data.Clients.ClientDef(client) == null || OpeningClient(s, client)) continue;
                var rating = Rating(s, client);
                if (Roll(b.seed, $"trouble:{client}:{closingDay}") >= CREDIT.troublePerDay[(int)rating]) continue;
                (b.clients ??= new Dictionary<string, ClientCredit>())[client] = new ClientCredit { troubleAt = s.time };
                // its invoices go unpaid from now
                foreach (var inv in b.invoices)
                    if (inv.client == client && inv.status == InvoiceStatus.open && inv.recovery != true) inv.payAt = null;
            }
        }

        /// <summary>One of the site's opening clients still in its first term (never in trouble then).</summary>
        static bool OpeningClient(GameState s, string client)
        {
            foreach (var c in s.contracts.active.ValuesInPlace)
                if (c.client == client && ContractSystem.InStarterTerm(s, c)) return true;
            return false;
        }

        /// <summary>The client goes into administration: told once; each site writes off what it is owed there (Failures).</summary>
        static void Fail(SimContext ctx, string client, ClientCredit cc)
        {
            var s = ctx.s;
            var b = s.progress.business;
            double owed = 0;
            foreach (var inv in b.invoices)
                if (inv.client == client && inv.recovery != true && (inv.status == InvoiceStatus.open || inv.status == InvoiceStatus.draft)) owed += Math.Max(0, inv.Net);
            cc.failedAt = s.time;
            cc.owed = JsMath.Round(owed);
            cc.recovered = JsMath.Round(owed * CREDIT.lienRecovery);
            Helpers.Notify(
                ctx,
                NotificationSeverity.critical,
                $"{client} has gone into administration",
                $"It owed {Format.FmtMoney(cc.owed.Value)}. Your warehouse lien on its stock brings back about {Format.FmtMoney(cc.recovered.Value)} tomorrow; the rest is a bad debt. Its contracts have ended, and its stock will be collected.",
                null,
                true,
                NotificationLink.finance);
            // what the clients standing records: it is gone for a while (in administration, then under new owners)
            var all = s.progress.clients ??= new Dictionary<string, ClientStanding>();
            if (!all.TryGetValue(client, out var standing)) all[client] = standing = new ClientStanding();
            standing.awayUntil = s.time + CREDIT.awayDays * DAY;
        }

        /// <summary>
        /// At this site, what a failed client owed is written off (less what the lien brings back, a day later), and its
        /// contracts end. Runs once a sim second at every site, so each site settles its own share.
        /// </summary>
        static void Failures(SimContext ctx)
        {
            var s = ctx.s;
            var b = s.progress.business;
            if (b.clients == null) return;
            Dictionary<string, double> owed = null;
            foreach (var inv in b.invoices)
            {
                if (inv.site != s.siteId || inv.recovery == true || (inv.status != InvoiceStatus.open && inv.status != InvoiceStatus.draft) || !Failed(b, inv.client)) continue;
                owed ??= new Dictionary<string, double>();
                owed[inv.client] = owed.Get(inv.client) + Math.Max(0, inv.Net);
                inv.status = InvoiceStatus.bad;
                inv.settledAt = s.time;
            }
            if (owed != null)
                foreach (var kv in owed)
                {
                    double back = JsMath.Round(kv.Value * CREDIT.lienRecovery);
                    double loss = JsMath.Round(kv.Value) - back;
                    var e = s.economy;
                    var biz = Biz(s);
                    e.costsToday += loss;
                    e.costsTotal += loss;
                    Add(biz.lines, BizLine.badDebts, loss);
                    biz.timing += loss;
                    Helpers.AddLedger(ctx, LedgerKind.cost, -loss, $"Bad debt: {kv.Key}");
                    if (back > 0)
                    {
                        var rec = new Invoice { id = $"INV-{++b.invoiceSeq}", site = s.siteId, client = $"Administrators of {kv.Key}", day = s.day, status = InvoiceStatus.open, amount = back, issuedAt = s.time, recovery = true };
                        rec.dueAt = WarningSystem.TimeAt(s.day + 2, 0);
                        rec.payAt = Math.Max(s.time, WarningSystem.TimeAt(s.day + 1, 11));
                        b.invoices.Add(rec);
                    }
                }
            // its contracts here end (no reputation lost: it failed, nobody walked out)
            foreach (var c in s.contracts.active.Values)
                if (c.status == ContractStatus.active && Failed(b, c.client)) ContractSystem.EndAs(ctx, c, ContractStatus.terminated);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Midnight (EconomySystem's day rollover, before the day's record is written)
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// The site's day closes: accruals booked, invoices issued, the company's daily close (first site only), payroll and
        /// bills paid, a new month paid ahead, resignations rolled, and the day added to the monthly accounts.
        /// </summary>
        public static void CloseDay(SimContext ctx, int closingDay, int newDay)
        {
            var s = ctx.s;
            var b = s.progress.business;
            if (b == null) return;
            var biz = Biz(s);
            // round 5: a month's end settles the clients' stock losses over the allowance (BusinessSystem5)
            SettleShrinkage(ctx, closingDay, newDay);
            foreach (var k in OVERHEAD_LINES) BookAccrual(s, biz, k, 1);
            BookAccrual(s, biz, BizLine.onCosts, 1);
            foreach (var c in s.contracts.active.ValuesInPlace)
            {
                double a = biz.fixedAcc.Get(c.id);
                if (a >= 1) biz.fixedAcc[c.id] = a - BillFixed(ctx, c, Math.Floor(a));
            }
            // contracts gone from the books leave no accrual behind
            var gone = new List<string>();
            foreach (var id in biz.fixedAcc.Keys) if (s.contracts.active[id] == null) gone.Add(id);
            foreach (var id in gone) biz.fixedAcc.Remove(id);
            IssueInvoices(ctx, closingDay);
            if (b.companyDay < newDay)
            {
                b.companyDay = newDay;
                CompanyClose(ctx, closingDay, newDay);
            }
            // the payroll and the day's bills go out
            if (biz.wagesOwed >= 1) Pay(ctx, JsMath.Round(biz.wagesOwed), $"Payroll: day {closingDay}");
            if (biz.billsOwed >= 1) Pay(ctx, JsMath.Round(biz.billsOwed), $"Bills: day {closingDay} (utilities, upkeep, systems, leases)");
            biz.wagesOwed = 0;
            biz.billsOwed = 0;
            // a new month: its rent, rates and insurance in advance
            if (League.MonthOf(newDay) > biz.paidMonth) PayMonthAhead(ctx, newDay, false);
            BusinessStaff.Resignations(ctx, closingDay);
            // the day into the month's accounts
            var lines = DayLines(s);
            var book = MonthOf(b, League.MonthOf(closingDay));
            book.days++;
            foreach (var kv in lines) Add(book.lines, kv.Key, kv.Value);
            // and a fresh day
            biz.day = newDay;
            biz.lines = new Dictionary<BizLine, double>();
            biz.timing = 0;
            biz.agencyWages = 0;
            biz.officeWages = 0;
        }

        /// <summary>The company's part of a day's close, at the first site to close it: interest, the pay review, clients' troubles, tidying.</summary>
        static void CompanyClose(SimContext ctx, int closingDay, int newDay)
        {
            var s = ctx.s;
            var b = s.progress.business;
            // the bank's interest on the overdraft, debited at once
            double interest = JsMath.Round(b.interestAcc);
            if (interest > 0)
            {
                b.interestAcc -= interest;
                var e = s.economy;
                e.cash -= interest;
                e.costsToday += interest;
                e.costsTotal += interest;
                Add(Biz(s).lines, BizLine.interest, interest);
                Helpers.AddLedger(ctx, LedgerKind.cost, -interest, "Bank interest (overdraft)");
            }
            // round 5: corporation tax, set aside as each month closes and paid each quarter (BusinessSystem5)
            Taxes(ctx, closingDay);
            PayReview(ctx, newDay);
            Troubles(ctx, closingDay);
            // settled invoices are kept a few days for the debtors list, then dropped
            b.invoices.RemoveAll(x => (x.status == InvoiceStatus.paid || x.status == InvoiceStatus.bad) && x.settledAt != null && s.time - x.settledAt.Value > 3 * DAY);
            // the accounts keep thirteen months (a year back, to write investment off over)
            while (b.months.Count > 13) b.months.RemoveAt(0);
        }

        /// <summary>The month's book, made when first needed (in order).</summary>
        public static MonthBook MonthOf(BusinessState b, int month)
        {
            foreach (var m in b.months) if (m.month == month) return m;
            var book = new MonthBook { month = month };
            int i = b.months.FindIndexOf(m => m.month > month);
            if (i < 0) b.months.Add(book);
            else b.months.Insert(i, book);
            return book;
        }

        /// <summary>
        /// The April pay review: the market's pay rises (WAGE: hashed between its bounds), and the price list follows the
        /// costs. Told once a year.
        /// </summary>
        static void PayReview(SimContext ctx, int newDay)
        {
            var s = ctx.s;
            var b = s.progress.business;
            int year = Peak.YearOf(newDay);
            if (Weather.MonthOf(newDay) != REVIEW.month || year <= b.reviewYear) return;
            b.reviewYear = year;
            double wage = REVIEW.wageLow + Roll(b.seed, $"wage:{year}") * (REVIEW.wageHigh - REVIEW.wageLow);
            double inflation = REVIEW.inflationLow + Roll(b.seed, $"cpi:{year}") * (REVIEW.inflationHigh - REVIEW.inflationLow);
            double price = REVIEW.wageWeight * wage + (1 - REVIEW.wageWeight) * inflation;
            wage = JsMath.Round(wage * 1000) / 1000;
            price = JsMath.Round(price * 1000) / 1000;
            b.wageIndex = JsMath.Round(b.wageIndex * (1 + wage) * 10000) / 10000;
            b.priceIndex = JsMath.Round(b.priceIndex * (1 + price) * 10000) / 10000;
            Helpers.Notify(
                ctx,
                NotificationSeverity.info,
                "April pay review",
                $"The going rate for warehouse work is up {Format.FmtPct(wage * 100, 1)} from today, and so is everyone's pay. Your price list follows the costs: new contracts and renewals are priced {Format.FmtPct(price * 100, 1)} higher, while running contracts keep their rates until they renew.",
                null,
                true,
                NotificationLink.finance);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The day's lines (Finance tab, the monthly accounts)
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// A site's profit and loss for the day so far, by line: the economy's day counters split by what the real books
        /// noted as they were booked. Revenue less every cost line is the day's net.
        /// </summary>
        public static Dictionary<BizLine, double> DayLines(GameState s)
        {
            var e = s.economy;
            var biz = Biz(s);
            var o = new Dictionary<BizLine, double>();
            foreach (var kv in biz.lines) o[kv.Key] = kv.Value;
            double fixedFees = o.Get(BizLine.fixedFees), other = o.Get(BizLine.otherRevenue);
            o[BizLine.handling] = Math.Max(0, e.revenueToday - fixedFees - other);
            double credits = o.Get(BizLine.credits), claims = o.Get(BizLine.claims);
            o[BizLine.detention] = Math.Max(0, e.penaltiesToday - credits - claims - o.Get(BizLine.shrinkage));
            double agency = biz.agencyWages, office = biz.officeWages;
            o[BizLine.agencyWages] = agency;
            o[BizLine.officeWages] = office;
            o[BizLine.floorWages] = Math.Max(0, e.wagesPaidToday - agency - office);
            o[BizLine.fees] = e.feesToday;
            double named = e.wagesPaidToday + e.feesToday;
            foreach (var k in new[] { BizLine.recruitment, BizLine.onCosts, BizLine.rent, BizLine.rates, BizLine.insurance, BizLine.utilities, BizLine.upkeep, BizLine.systems, BizLine.leases, BizLine.energy, BizLine.badDebts, BizLine.interest })
                named += o.Get(k);
            o[BizLine.otherCosts] = Math.Max(0, e.costsToday - named);
            return o;
        }
    }
}
