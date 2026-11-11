using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Business;

namespace WareFlow.Sim.UiModel
{
    /// <summary>What a line of the accounts is: a heading, an item, a subtotal (net revenue, gross margin, EBITDA), or the profit.</summary>
    public enum PnlRow { head, item, subtotal, total }

    public sealed class PnlLine
    {
        public PnlRow row;
        public string label;
        /// <summary>Signed whole dollars: + money earned, − a cost.</summary>
        public double amount;
        public string value;
        /// <summary>A subtotal's share of the revenue ("31%"), or null.</summary>
        public string share;
        public Tone? tone;
        public string tip;
    }

    /// <summary>One month's profit and loss account (BusinessViews.Month).</summary>
    public sealed class PnlView
    {
        /// <summary>"November", and how far through it ("day 3 of 7", or "closed").</summary>
        public string title;
        public string progress;
        public double revenue;
        public double ebitda;
        public double profit;
        /// <summary>The operating profit less corporation tax, once the books are taxed (round 5); null before.</summary>
        public double? afterTax;
        public double? margin;
        public int pallets;
        public List<PnlLine> lines = new List<PnlLine>();
    }

    /// <summary>One client in the debtors list: what it owes and how it pays.</summary>
    public sealed class DebtorRow
    {
        public string client;
        public string rating;
        public string ratingWords;
        public int terms;
        /// <summary>Today's work, not invoiced yet; invoices not yet due; invoices overdue (dollars).</summary>
        public double today;
        public double notDue;
        public double overdue;
        public string status;
        public Tone tone;
        /// <summary>Work can be stopped for it now (it owes something overdue and has work running).</summary>
        public bool canStop;
    }

    /// <summary>One day of the cash forecast.</summary>
    public sealed class ForecastDay
    {
        public int day;
        public string label;
        public double cashIn;
        public double payroll;
        public double bills;
        public double rent;
        /// <summary>The quarter's corporation tax, on the first day of a quarter's month (round 5); 0 on other days.</summary>
        public double tax;
        public double balance;
        /// <summary>Below zero (overdrawn) or below the bank's limit.</summary>
        public bool overdrawn;
        public bool pastLimit;
    }

    /// <summary>One client's margin this month: its billing less its credits and its share of the costs.</summary>
    public sealed class ClientMarginRow
    {
        public string client;
        public double billed;
        public double credits;
        public double costs;
        public double margin;
        public double? share;
        public int pallets;
        public Tone tone;
    }

    public sealed class KpiRow
    {
        public string label;
        public string value;
        public string note;
        public Tone? tone;
    }

    /// <summary>The Finance tab of a career that keeps the real books (BusinessViews.Accounts).</summary>
    public sealed class AccountsView
    {
        public PnlView thisMonth;
        public PnlView lastMonth;
        public double cash;
        public double debtorsTotal;
        public double overdueTotal;
        public double limit;
        public double advanced;
        public double creditLeft;
        public List<DebtorRow> debtors = new List<DebtorRow>();
        public List<ForecastDay> forecast = new List<ForecastDay>();
        public string forecastNote;
        public List<ClientMarginRow> margins = new List<ClientMarginRow>();
        public List<KpiRow> kpis = new List<KpiRow>();
        public string indices;
        public string bankNote;
        public List<string> notes = new List<string>();
    }

    /// <summary>What switching a classic career over would bring, for the Finance tab's offer.</summary>
    public sealed class RealBusinessOffer
    {
        public string title;
        public List<string> points = new List<string>();
        public string warning;
    }

    /// <summary>
    /// The real business's view models (Config/Business): the monthly accounts, the bank and the debtors, the week's cash
    /// forecast, each client's margin and the key ratios, built from the books (BusinessState) and each site's day so far
    /// (BusinessSystem.DayLines). Pure: nothing in the game changes by building them.
    /// </summary>
    public static partial class BusinessViews
    {
        const double DAY = DAY_SIM_SECONDS;

        // -------------------------------------------------------------------------------------------------------------
        // Debtors
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>The invoice is still to be paid (sent, or today's work).</summary>
        public static bool Owing(Invoice x) => x.status == InvoiceStatus.open || x.status == InvoiceStatus.draft;

        public static bool IsOverdue(Invoice x, double now) => x.status == InvoiceStatus.open && x.dueAt != null && now > x.dueAt.Value;

        /// <summary>What a client owes that is overdue now (dollars); every client's with none named.</summary>
        public static double Overdue(BusinessState b, double now, string client = null)
        {
            double sum = 0;
            foreach (var x in b.invoices)
                if (IsOverdue(x, now) && (client == null || x.client == client)) sum += Math.Max(0, x.Net);
            return sum;
        }

        /// <summary>Every client the company is owed by, the most overdue first.</summary>
        public static List<DebtorRow> Debtors(List<GameState> states, BusinessState b, double now)
        {
            var rows = new Dictionary<string, DebtorRow>();
            var order = new List<string>();
            var lead = states[0];
            foreach (var x in b.invoices)
            {
                if (!Owing(x)) continue;
                if (!rows.TryGetValue(x.client, out var r))
                {
                    bool known = Data.Clients.ClientDef(x.client) != null;
                    var rating = x.recovery == true ? CreditRating.A : Rating(b.seed, x.client);
                    rows[x.client] = r = new DebtorRow
                    {
                        client = x.client,
                        rating = known ? rating.ToString() : "–",
                        ratingWords = x.recovery == true ? "the administrators pay what the lien recovered" : known ? RatingWords(rating) : "pays on a day's terms",
                        terms = TermsDays(x.client),
                    };
                    order.Add(x.client);
                }
                double net = Math.Max(0, x.Net);
                if (x.status == InvoiceStatus.draft) r.today += net;
                else if (IsOverdue(x, now)) r.overdue += net;
                else r.notDue += net;
            }
            var o = new List<DebtorRow>();
            foreach (var name in order)
            {
                var r = rows[name];
                r.today = JsMath.Round(r.today);
                r.notDue = JsMath.Round(r.notDue);
                r.overdue = JsMath.Round(r.overdue);
                bool running = false;
                foreach (var st in states)
                    foreach (var c in st.contracts.active.ValuesInPlace)
                        if (c.status == ContractStatus.active && c.client == name) running = true;
                r.canStop = r.overdue > 0 && running;
                if (r.overdue > 0)
                {
                    r.status = $"{Format.FmtMoney(r.overdue)} overdue";
                    r.tone = r.rating == "C" ? Tone.bad : Tone.warn;
                }
                else if (r.notDue > 0)
                {
                    r.status = $"{Format.FmtMoney(r.notDue)} due{NextDue(b, name, now)}";
                    r.tone = Tone.neutral;
                }
                else
                {
                    r.status = "Today's work, invoiced at midnight";
                    r.tone = Tone.neutral;
                }
                o.Add(r);
            }
            o.StableSort((a, c) => (c.overdue - a.overdue) != 0 ? c.overdue - a.overdue : (c.notDue + c.today) - (a.notDue + a.today));
            return o;
        }

        static string NextDue(BusinessState b, string client, double now)
        {
            double? next = null;
            foreach (var x in b.invoices)
                if (x.client == client && x.status == InvoiceStatus.open && x.dueAt != null && x.dueAt.Value >= now && (next == null || x.dueAt.Value < next.Value)) next = x.dueAt;
            if (next == null) return "";
            // due by the end of the day before the due midnight
            int day = Format.DayOf(next.Value - 1);
            int today = Format.DayOf(now);
            return day == today ? " today" : day == today + 1 ? " tomorrow" : $" by day {day}";
        }

        // -------------------------------------------------------------------------------------------------------------
        // The accounts
        // -------------------------------------------------------------------------------------------------------------

        static void Add(Dictionary<BizLine, double> d, BizLine k, double v) => d[k] = d.Get(k) + v;

        /// <summary>A career month's lines: the days closed into it, and with `live` each site's day so far when it falls in that month.</summary>
        public static Dictionary<BizLine, double> MonthLines(List<GameState> states, BusinessState b, int month, bool live, out int days)
        {
            var o = new Dictionary<BizLine, double>();
            days = 0;
            foreach (var m in b.months)
            {
                if (m.month != month) continue;
                days = m.days;
                foreach (var kv in m.lines) Add(o, kv.Key, kv.Value);
            }
            if (!live) return o;
            foreach (var s in states)
            {
                if (s.economy.biz == null || League.MonthOf(s.day) != month) continue;
                foreach (var kv in BusinessSystem.DayLines(s)) Add(o, kv.Key, kv.Value);
            }
            return o;
        }

        /// <summary>Investment written off over a year: each month's capital spending a twelfth a month for twelve months.</summary>
        public static double Depreciation(List<GameState> states, BusinessState b, int month, bool live)
        {
            double sum = 0;
            for (int k = month - 11; k <= month; k++)
            {
                if (k < 0) continue;
                var lines = MonthLines(states, b, k, live && k == month, out _);
                sum += lines.Get(BizLine.capex) / 12;
            }
            // a month in progress counts its share of the month so far (today as a whole day)
            if (live)
            {
                MonthLines(states, b, month, false, out int days);
                sum *= Math.Min(1, (days + 1.0) / League.MONTH_DAYS);
            }
            return JsMath.Round(sum);
        }

        static string Pct(double part, double whole) => whole > 0 ? $"{(part < 0 ? "−" : "")}{Js.S(JsMath.Round(Math.Abs(part) / whole * 100))}%" : "—";

        /// <summary>The profit and loss account of a career month (the month in progress with today so far).</summary>
        public static PnlView Month(List<GameState> states, BusinessState b, int month, bool live)
        {
            var d = MonthLines(states, b, month, live, out int days);
            var v = new PnlView
            {
                title = Weather.MONTHS[Weather.MonthOf(League.FirstDay(month))],
                progress = live ? $"day {Math.Min(League.MONTH_DAYS, days + 1)} of {Js.S(League.MONTH_DAYS)}, so far" : days >= League.MONTH_DAYS ? "closed" : $"{Format.Plural(days, "day")} on the books",
            };
            double G(BizLine k) => JsMath.Round(d.Get(k));
            void Line(PnlRow row, string label, double amount, Tone? tone = null, string share = null, string tip = null) =>
                v.lines.Add(new PnlLine { row = row, label = label, amount = amount, value = row == PnlRow.head ? "" : Format.FmtMoney(amount), share = share, tone = tone, tip = tip });
            double handling = G(BizLine.handling), fixedFees = G(BizLine.fixedFees), other = G(BizLine.otherRevenue);
            double revenue = handling + fixedFees + other;
            double credits = G(BizLine.credits) + G(BizLine.claims);
            // round 5: the clients' stock losses past the shrinkage allowance, off their invoices at the month's end
            double shrinkage = G(BizLine.shrinkage);
            double netRevenue = revenue - credits - shrinkage;
            Line(PnlRow.head, "Revenue", 0);
            Line(PnlRow.item, "Handling, per pallet in and out", handling, Tone.good);
            Line(PnlRow.item, "Fixed charges (space, systems, management)", fixedFees, Tone.good);
            if (other != 0) Line(PnlRow.item, "Other (collections, returns grading)", other, Tone.good);
            Line(PnlRow.item, "Service credits and damage claims", -credits, credits != 0 ? Tone.bad : (Tone?)null, null, "Late work and damaged goods come off the client's invoice; credits on one invoice are capped at a quarter of its charges.");
            if (shrinkage != 0) Line(PnlRow.item, "Stock losses over the allowance", -shrinkage, Tone.bad, null, $"Each client's goods found missing at counts, past {Format.FmtPct(StockControl.ALLOWANCE.share * 100)} of the goods received for it in the month, charged off its invoice at their value.");
            Line(PnlRow.subtotal, "Net revenue", netRevenue, null);
            double floor = G(BizLine.floorWages), onCosts = G(BizLine.onCosts), agency = G(BizLine.agencyWages), recruit = G(BizLine.recruitment), leases = G(BizLine.leases), energy = G(BizLine.energy);
            double direct = floor + onCosts + agency + recruit + leases + energy;
            Line(PnlRow.head, "Direct costs", 0);
            Line(PnlRow.item, "Floor staff wages", -floor, Tone.bad);
            Line(PnlRow.item, "Employer's on-costs", -onCosts, Tone.bad, null, "Payroll taxes, pension and holiday pay on your own staff's wages (the floor's and the office's).");
            if (agency != 0) Line(PnlRow.item, "Agency temps", -agency, Tone.bad, null, "Covering vacancies, the peak season's crews and sick calls: paid at the agency's rate, a quarter over your own.");
            if (recruit != 0) Line(PnlRow.item, "Recruitment", -recruit, Tone.bad);
            Line(PnlRow.item, "Forklift leases and charging", -(leases + energy), Tone.bad);
            double gross = netRevenue - direct;
            Line(PnlRow.subtotal, "Gross margin", gross, gross >= 0 ? Tone.good : Tone.bad, Pct(gross, revenue));
            double rent = G(BizLine.rent) + G(BizLine.rates), insurance = G(BizLine.insurance), utilities = G(BizLine.utilities), upkeep = G(BizLine.upkeep) + G(BizLine.systems);
            double office = G(BizLine.officeWages), fees = G(BizLine.fees), detention = G(BizLine.detention), otherCosts = G(BizLine.otherCosts), bad = G(BizLine.badDebts);
            double overheads = rent + insurance + utilities + upkeep + office + fees + detention + otherCosts + bad;
            Line(PnlRow.head, "Overheads", 0);
            Line(PnlRow.item, "Rent and business rates", -rent, Tone.bad);
            Line(PnlRow.item, "Insurance", -insurance, Tone.bad, null, "Priced each month on the accident record, less for guard rails and safety training.");
            Line(PnlRow.item, "Utilities", -utilities, Tone.bad, null, "Heating and lighting: dearer in winter.");
            Line(PnlRow.item, "Upkeep and systems", -upkeep, Tone.bad);
            if (office != 0) Line(PnlRow.item, "Office salaries", -office, Tone.bad);
            if (fees != 0) Line(PnlRow.item, "Repairs, training and fees", -fees, Tone.bad);
            if (detention != 0) Line(PnlRow.item, "Detention (carriers)", -detention, Tone.bad);
            if (otherCosts != 0) Line(PnlRow.item, "Other running costs", -otherCosts, Tone.bad, null, "Forklift hire and the like.");
            if (bad != 0) Line(PnlRow.item, "Bad debts", -bad, Tone.bad, null, "What failed clients owed, less what the warehouse lien on their stock brought back.");
            double ebitda = gross - overheads;
            Line(PnlRow.subtotal, "EBITDA", ebitda, ebitda >= 0 ? Tone.good : Tone.bad, Pct(ebitda, revenue), "Earnings before interest, tax, depreciation and amortisation: what the operation itself makes.");
            double depreciation = Depreciation(states, b, month, live);
            double interest = G(BizLine.interest);
            if (depreciation != 0) Line(PnlRow.item, "Depreciation", -depreciation, Tone.bad, null, "Upgrades, growth, conveyors, research and new sites, written off over a year.");
            if (interest != 0) Line(PnlRow.item, "Interest (overdraft)", -interest, Tone.bad);
            double profit = ebitda - depreciation - interest;
            // round 5: corporation tax below the operating profit (set aside as the month closes; an estimate while it runs)
            bool assessed = d.ContainsKey(BizLine.tax);
            bool taxed = assessed || (b.taxMonth != null && month > b.taxMonth.Value);
            Line(taxed ? PnlRow.subtotal : PnlRow.total, "Operating profit", profit, profit >= 0 ? Tone.good : Tone.bad, Pct(profit, revenue));
            if (taxed)
            {
                double tax = assessed ? G(BizLine.tax) : BusinessSystem.TaxEstimate(b, BusinessSystem.TaxableProfit(d));
                Line(PnlRow.item, assessed ? "Corporation tax" : "Corporation tax (to set aside)", -tax, tax != 0 ? Tone.bad : (Tone?)null, null, TaxTip(b));
                v.afterTax = profit - tax;
                Line(PnlRow.total, "Profit after tax", profit - tax, profit - tax >= 0 ? Tone.good : Tone.bad, Pct(profit - tax, revenue));
            }
            v.revenue = revenue;
            v.ebitda = ebitda;
            v.profit = profit;
            v.margin = revenue > 0 ? JsMath.Round(profit / revenue * 100) : (double?)null;
            foreach (var m in b.months)
                if (m.month == month && m.clients != null)
                    foreach (var cm in m.clients.Values) v.pallets += cm.pallets;
            return v;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Client margins
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Each client's margin this month: what it was billed, less its credits and claims, less its share of the costs (the
        /// direct costs by its share of the pallets handled, the overheads by its share of the billing). Worst first.
        /// </summary>
        public static List<ClientMarginRow> Margins(List<GameState> states, BusinessState b, int month)
        {
            var o = new List<ClientMarginRow>();
            MonthBook book = null;
            foreach (var m in b.months) if (m.month == month) book = m;
            if (book?.clients == null) return o;
            var d = MonthLines(states, b, month, true, out _);
            double direct = d.Get(BizLine.floorWages) + d.Get(BizLine.onCosts) + d.Get(BizLine.agencyWages) + d.Get(BizLine.recruitment) + d.Get(BizLine.leases) + d.Get(BizLine.energy);
            double overheads = 0;
            foreach (var k in new[] { BizLine.rent, BizLine.rates, BizLine.insurance, BizLine.utilities, BizLine.upkeep, BizLine.systems, BizLine.officeWages, BizLine.fees, BizLine.detention, BizLine.otherCosts })
                overheads += d.Get(k);
            double billedAll = 0;
            int palletsAll = 0;
            foreach (var cm in book.clients.Values)
            {
                billedAll += cm.billed;
                palletsAll += cm.pallets;
            }
            foreach (var kv in book.clients)
            {
                var cm = kv.Value;
                if (cm.billed <= 0) continue;
                double costs = (palletsAll > 0 ? direct * cm.pallets / palletsAll : 0) + (billedAll > 0 ? overheads * cm.billed / billedAll : 0);
                double margin = cm.billed - cm.credits - costs;
                o.Add(new ClientMarginRow
                {
                    client = kv.Key,
                    billed = JsMath.Round(cm.billed),
                    credits = JsMath.Round(cm.credits),
                    costs = JsMath.Round(costs),
                    margin = JsMath.Round(margin),
                    share = JsMath.Round(margin / cm.billed * 100),
                    pallets = cm.pallets,
                    tone = margin < 0 ? Tone.bad : margin / cm.billed < 0.05 ? Tone.warn : Tone.good,
                });
            }
            o.StableSort((a, c) => (a.share ?? 0) - (c.share ?? 0));
            return o;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The week's cash forecast
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>A site's wage bill a day as rostered (every shift's crew for eight hours).</summary>
        static double PayrollPerDay(GameState s)
        {
            double sum = 0;
            foreach (var shift in Staff.SHIFT_IDS) sum += StaffSystem.ShiftWagePerHour(s, shift) * 8;
            // with the employer's on-costs (a little over for agency temps, whose rate has them)
            return sum * (1 + PAYROLL.onCosts);
        }

        /// <summary>
        /// The next seven days' cash: in, the invoices raised and today's work as the clients' terms bring them in, and the
        /// running contracts' work still to come (each client's recent day's billing; a happy client renews, a warned one goes at the end of its term), paid on its
        /// terms (a client that has stopped paying is not counted, nor are contracts not signed yet); out, the payroll and the
        /// day's bills each midnight and a new month's rent, rates and insurance ahead. From the cash now.
        /// </summary>
        public static List<ForecastDay> Forecast(List<GameState> states, BusinessState b, double cash, double limit)
        {
            var lead = states[0];
            double now = lead.time;
            int today = Format.DayOf(now);
            double left = 1 - Format.HourOf(now) / 24;
            var o = new List<ForecastDay>();
            double balance = cash;
            // the running contracts' work still to come, by the day it is likely to be paid: each client's recent day's billing
            // (or its terms' daily value, new), for the rest of today and each day of its term, paid on its terms
            var expected = new Dictionary<int, double>();
            foreach (var s in states)
                foreach (var c in s.contracts.active.ValuesInPlace)
                {
                    if (c.status != ContractStatus.active || BusinessSystem.InTrouble(b, c.client)) continue;
                    double perDay = RecentDaily(b, s.siteId, c.client, today) ?? ContractSystem.DailyValue(c.terms);
                    int terms = TermsDays(c.client);
                    // a client in good standing is expected to renew; one that has been warned, to go at the end of its term
                    double until = c.warnedAt < 0 && !ContractSystem.BelowService(c) ? double.MaxValue : c.endsAt;
                    for (int w = today; w < today + 7; w++)
                    {
                        double from = Math.Max(now, WarningSystem.TimeAt(w, 0)), to = Math.Min(until, WarningSystem.TimeAt(w + 1, 0));
                        if (to <= from) continue;
                        expected[w + terms] = expected.Get(w + terms) + perDay * (to - from) / DAY;
                    }
                }
            for (int day = today; day < today + 7; day++)
            {
                var f = new ForecastDay { day = day, label = day == today ? "Today" : day == today + 1 ? "Tomorrow" : $"Day {day}" };
                f.cashIn += expected.Get(day);
                foreach (var x in b.invoices)
                {
                    if (x.status == InvoiceStatus.open && x.payAt != null && Format.DayOf(x.payAt.Value) == day && x.payAt.Value >= now) f.cashIn += Math.Max(0, x.Net);
                    // today's work: invoiced tonight, paid on the client's terms (on time, as far as anyone knows)
                    if (x.status == InvoiceStatus.draft && !BusinessSystem.InTrouble(b, x.client) && x.day + TermsDays(x.client) == day) f.cashIn += Math.Max(0, x.Net);
                }
                foreach (var s in states)
                {
                    var biz = s.economy.biz;
                    if (biz == null) continue;
                    double payroll = PayrollPerDay(s);
                    double bills = 0;
                    double cut = OfficeEffects.Of(s).costCut;
                    foreach (var kv in BusinessSystem.OverheadsPerDay(s)) if (BusinessSystem.PaidDaily(kv.Key)) bills += kv.Value * (1 - cut);
                    if (day == today)
                    {
                        f.payroll += biz.wagesOwed + payroll * left;
                        f.bills += biz.billsOwed + bills * left;
                    }
                    else
                    {
                        f.payroll += payroll;
                        f.bills += bills;
                    }
                    // the next month's rent, rates and insurance go out at the midnight before it
                    if ((day % League.MONTH_DAYS) == 0)
                        f.rent += BusinessSystem.FacilityDay(s) * (FACILITY.rent + FACILITY.rates) * League.MONTH_DAYS + BusinessSystem.InsuranceMonth(s);
                }
                f.cashIn = JsMath.Round(f.cashIn);
                f.payroll = JsMath.Round(f.payroll);
                f.bills = JsMath.Round(f.bills);
                f.rent = JsMath.Round(f.rent);
                f.tax = TaxOn(states, b, day);
                balance += f.cashIn - f.payroll - f.bills - f.rent - f.tax;
                f.balance = JsMath.Round(balance);
                f.overdrawn = f.balance < 0;
                f.pastLimit = f.balance < limit;
                o.Add(f);
            }
            return o;
        }

        /// <summary>A client's average day billed at a site over its last three invoiced days (net of credits), or null with none yet.</summary>
        static double? RecentDaily(BusinessState b, string site, string client, int today)
        {
            var byDay = new Dictionary<int, double>();
            foreach (var x in b.invoices)
                if (x.site == site && x.client == client && x.day < today && x.day >= today - 3 && x.status != InvoiceStatus.draft && x.recovery != true) byDay[x.day] = byDay.Get(x.day) + x.Net;
            if (byDay.Count == 0) return null;
            double sum = 0;
            foreach (var v in byDay.Values) sum += v;
            return Math.Max(0, sum / byDay.Count);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The Finance tab
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>The Finance tab of a career that keeps the real books; null on a classic career.</summary>
        public static AccountsView Accounts(List<GameState> states, Progress p, GameState lead)
        {
            var b = p?.business;
            if (b == null || states.Count == 0) return null;
            var all = new List<GameState> { lead };
            foreach (var s in states) if (s != lead) all.Add(s);
            double now = lead.time;
            int month = League.MonthOf(lead.day);
            var v = new AccountsView
            {
                thisMonth = Month(all, b, month, true),
                lastMonth = month > 0 && b.months.Any(m => m.month == month - 1) ? Month(all, b, month - 1, false) : null,
                cash = JsMath.Round(lead.economy.cash),
                limit = Helpers.CreditLimit(lead),
            };
            v.advanced = Math.Max(0, CREDIT_LIMIT - v.limit);
            v.creditLeft = v.cash - v.limit;
            v.debtors = Debtors(all, b, now);
            foreach (var r in v.debtors)
            {
                v.debtorsTotal += r.today + r.notDue + r.overdue;
                v.overdueTotal += r.overdue;
            }
            v.forecast = Forecast(all, b, v.cash, v.limit);
            double low = double.PositiveInfinity;
            ForecastDay lowDay = null;
            foreach (var f in v.forecast)
                if (f.balance < low)
                {
                    low = f.balance;
                    lowDay = f;
                }
            v.forecastNote = lowDay == null ? null
                : lowDay.pastLimit ? $"{lowDay.label} the cash is forecast to fall to {Format.FmtMoney(lowDay.balance)}, past the bank's limit: chase what is owed, put off purchases, or trim the crews."
                : lowDay.overdrawn ? $"Lowest {Format.FmtMoney(lowDay.balance)} ({lowDay.label.ToLowerInvariant()}): overdrawn, at {Js.S(JsMath.Round(BANK.rate * 100))}% a year, but within the bank's limit."
                : $"Lowest {Format.FmtMoney(lowDay.balance)} ({lowDay.label.ToLowerInvariant()}). In: the invoices raised, and the running contracts' work to come at what each client has been billed lately, paid on its terms (renewed if it is happy); out: payroll, bills and rent.";
            v.margins = Margins(all, b, month);
            v.indices = $"Pay {Format.FmtPct((b.wageIndex - 1) * 100, 1)} and prices {Format.FmtPct((b.priceIndex - 1) * 100, 1)} up since the books began. The next review is in April.";
            v.bankNote = $"The bank allows an overdraft of {Format.FmtMoney(-CREDIT_LIMIT)} and advances {Js.S(JsMath.Round(BANK.advance * 100))}% of the invoices not yet overdue ({Format.FmtMoney(v.advanced)} now), at {Js.S(JsMath.Round(BANK.rate * 100))}% a year on what is overdrawn.";
            Kpis(v, all, b);
            return v;
        }

        static void Kpis(AccountsView v, List<GameState> states, BusinessState b)
        {
            var m = v.thisMonth;
            var d = MonthLines(states, b, League.MonthOf(states[0].day), true, out _);
            double rev = d.Get(BizLine.handling) + d.Get(BizLine.fixedFees) + d.Get(BizLine.otherRevenue);
            // revenue a day: the last closed days' (up to a week), every site together
            var byDay = new Dictionary<int, double>();
            foreach (var s in states)
                foreach (var rec in s.economy.days)
                    if (rec.day >= states[0].day - 7) byDay[rec.day] = byDay.Get(rec.day) + rec.revenue;
            double revenuePerDay = 0;
            foreach (var x in byDay.Values) revenuePerDay += x;
            revenuePerDay = byDay.Count > 0 ? revenuePerDay / byDay.Count : 0;
            if (m.pallets > 0)
            {
                v.kpis.Add(new KpiRow { label = "Revenue a pallet handled", value = Format.FmtMoney(rev / m.pallets) });
                v.kpis.Add(new KpiRow { label = "Cost a pallet handled", value = Format.FmtMoney((rev - m.profit) / m.pallets) });
            }
            if (rev > 0)
            {
                double labour = d.Get(BizLine.floorWages) + d.Get(BizLine.onCosts) + d.Get(BizLine.agencyWages) + d.Get(BizLine.officeWages) + d.Get(BizLine.recruitment);
                v.kpis.Add(new KpiRow { label = "Labour, share of revenue", value = Pct(labour, rev), note = "People are a warehouse's biggest cost." });
                v.kpis.Add(new KpiRow { label = "EBITDA margin", value = Pct(m.ebitda, rev), note = "Big contract logistics firms make about 7%.", tone = m.ebitda < 0 ? Tone.bad : m.ebitda / rev < 0.04 ? Tone.warn : Tone.good });
            }
            if (revenuePerDay > 0)
            {
                double dso = v.debtorsTotal / revenuePerDay;
                v.kpis.Add(new KpiRow { label = "Debtor days", value = $"{Format.ToFixed(dso, 1)} days", note = "What clients owe, in days of revenue: the cash tied up in your invoices." });
            }
            if (v.debtorsTotal > 0) v.kpis.Add(new KpiRow { label = "Overdue", value = Pct(v.overdueTotal, v.debtorsTotal), tone = v.overdueTotal > 0 ? Tone.warn : (Tone?)null });
            // round 5: the stock records and corporation tax
            StockKpis(v, states, b);
        }

        /// <summary>What switching a classic career to the real business brings, for the Finance tab's offer.</summary>
        public static RealBusinessOffer Offer() => new RealBusinessOffer
        {
            title = "Run WareFlow as a real business",
            points = new List<string>
            {
                "Work is invoiced each midnight and paid on the client's terms: 1 to 3 days. Clients are rated A, B or C for credit; a C may pay late or go under owing you money, and you can stop work for a client who does not pay.",
                $"The bank lends against your invoices ({Js.S(JsMath.Round(BANK.advance * 100))}% of those not yet overdue) on top of the overdraft, at {Js.S(JsMath.Round(BANK.rate * 100))}% a year on what is overdrawn.",
                "New contracts are priced as contract logistics firms price them, a fixed daily charge plus a rate per pallet, at the real market's rates (about a fifth below the classic game's); renewals follow the costs, and some clients put their work out to tender. Service credits for late work come off the invoice, capped at a quarter of it.",
                "The building costs rent and rates and insurance, paid a month ahead, and daily bills; utilities are dearer in winter, and insurance is priced on your accidents. Payroll goes out at midnight.",
                "Every April the going rate for warehouse work rises, and your prices with it at the next renewal.",
                "People resign (about two in five a year, more on low pay and poor welfare), and a post takes hours and a fee to fill, with an agency temp covering meanwhile.",
            },
            warning = "Switching is for good: the rest of this month's rent, rates and insurance is paid at once, and running contracts keep their terms until they renew.",
        };
    }
}
