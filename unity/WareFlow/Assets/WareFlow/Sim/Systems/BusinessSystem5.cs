using System;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Business;
using static WareFlow.Sim.Config.StockControl;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// The real books' round 5 pieces (Config/StockControl ALLOWANCE, TAX, INSURANCE), on the BusinessSystem they extend:
    /// each client's stock losses over the shrinkage allowance settled on its invoice as a month ends (SettleShrinkage,
    /// from CloseDay), corporation tax set aside as each month's books close and paid each quarter (Taxes, from
    /// CompanyClose), and an accident's injury claim paid by the employer's liability insurer above the excess
    /// (InjuryClaim). On a classic career none of it runs.
    /// </summary>
    public static partial class BusinessSystem
    {
        // -------------------------------------------------------------------------------------------------------------
        // The shrinkage allowance
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// A site's last day of a month closes: each client's goods lost there this month (net of what counts found), past
        /// ALLOWANCE.share of the value received for it, comes off its invoice at the goods' value, and the month starts afresh.
        /// </summary>
        public static void SettleShrinkage(SimContext ctx, int closingDay, int newDay)
        {
            var s = ctx.s;
            var st = s.stock;
            if (st?.lossMonth == null) return;
            if (League.MonthOf(newDay) == st.lossMonth.Value) return;
            if (st.losses != null)
                foreach (var kv in st.losses)
                {
                    var cs = kv.Value;
                    double allowance = cs.received * ALLOWANCE.share;
                    double over = JsMath.Round(cs.lost - allowance);
                    if (over < 1) continue;
                    var biz = Biz(s);
                    Draft(s, kv.Key).claims += over;
                    Add(biz.lines, BizLine.shrinkage, over);
                    biz.timing += over;
                    ClientMonthOf(s, kv.Key).credits += over;
                    s.economy.penaltiesToday += over;
                    s.economy.penaltiesTotal += over;
                    Helpers.AddLedger(ctx, LedgerKind.penalty, -over, $"Stock losses over the allowance: {kv.Key}");
                    Helpers.Notify(
                        ctx,
                        NotificationSeverity.warning,
                        $"Stock losses: {kv.Key}",
                        $"{kv.Key}'s goods found missing at {s.siteName} in {Weather.MONTHS[Weather.MonthOf(closingDay)]} came to {Format.FmtMoney(cs.lost)}, past its allowance of {Format.FmtMoney(allowance)} ({Format.FmtPct(ALLOWANCE.share * 100)} of the {Format.FmtMoney(cs.received)} of goods received for it). The difference, {Format.FmtMoney(over)}, comes off its invoice. Grouped storage, IT in the office and the sorting area's scans all make stock go missing less often.",
                        null,
                        false,
                        NotificationLink.finance);
                }
            st.lossMonth = null;
            st.losses = null;
        }

        /// <summary>A site's own losses this month against its clients' allowances (the Stock tab on the real books): lost, allowed.</summary>
        public static (double lost, double allowance) ShrinkageMonth(GameState s)
        {
            double lost = 0, allowed = 0;
            if (s.stock?.losses == null) return (0, 0);
            foreach (var cs in s.stock.losses.Values)
            {
                lost += cs.lost;
                allowed += cs.received * ALLOWANCE.share;
            }
            return (JsMath.Round(lost), JsMath.Round(allowed));
        }

        // -------------------------------------------------------------------------------------------------------------
        // Corporation tax
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// The taxable profit in a set of the books' lines: the operating result before depreciation, less interest, less the
        /// month's investment (full expensing). Negative is a loss to carry forward.
        /// </summary>
        public static double TaxableProfit(System.Collections.Generic.Dictionary<BizLine, double> lines)
        {
            double t = lines.Get(BizLine.handling) + lines.Get(BizLine.fixedFees) + lines.Get(BizLine.otherRevenue);
            foreach (var k in new[]
            {
                BizLine.credits, BizLine.claims, BizLine.shrinkage, BizLine.detention, BizLine.floorWages, BizLine.agencyWages, BizLine.officeWages,
                BizLine.recruitment, BizLine.onCosts, BizLine.rent, BizLine.rates, BizLine.insurance, BizLine.utilities, BizLine.upkeep,
                BizLine.systems, BizLine.leases, BizLine.energy, BizLine.fees, BizLine.otherCosts, BizLine.badDebts, BizLine.interest, BizLine.capex,
            })
                t -= lines.Get(k);
            return t;
        }

        /// <summary>
        /// The company's daily close (CompanyClose): each career month whose every day has closed at every site is assessed
        /// (its tax set aside, a loss carried forward), and on the first close of a quarter's month (TAX.payMonths) the tax set
        /// aside is paid. Books from before tax start with the month after the one that last closed.
        /// </summary>
        public static void Taxes(SimContext ctx, int closingDay)
        {
            var s = ctx.s;
            var b = s.progress.business;
            int closed = League.MonthOf(closingDay) - 1;
            if (b.taxMonth == null)
            {
                b.taxMonth = closed;
                return;
            }
            if (closed <= b.taxMonth.Value) return;
            for (int m = b.taxMonth.Value + 1; m <= closed; m++) Assess(b, m);
            b.taxMonth = closed;
            if (Array.IndexOf(TAX.payMonths, Weather.MonthOf(closingDay)) >= 0) PayTax(ctx, closingDay);
        }

        /// <summary>A closed month's tax: the main rate on its taxable profit after the losses carried forward, into its book and the tax due.</summary>
        static void Assess(BusinessState b, int month)
        {
            MonthBook book = null;
            foreach (var x in b.months) if (x.month == month) book = x;
            if (book == null) return;
            double taxable = TaxableProfit(book.lines);
            double losses = b.taxLosses ?? 0;
            double tax = 0;
            if (taxable < 0) losses += -taxable;
            else
            {
                double use = Math.Min(losses, taxable);
                losses -= use;
                tax = JsMath.Round((taxable - use) * TAX.rate);
            }
            // (noted even when nothing is due, so the accounts show the month as assessed)
            book.lines[BizLine.tax] = tax;
            if (tax > 0) b.taxDue = (b.taxDue ?? 0) + tax;
            b.taxLosses = losses >= 1 ? JsMath.Round(losses) : (double?)null;
        }

        /// <summary>The quarter's tax goes out (money moved: it was set aside as each month closed).</summary>
        static void PayTax(SimContext ctx, int closingDay)
        {
            var s = ctx.s;
            var b = s.progress.business;
            double due = JsMath.Round(b.taxDue ?? 0);
            b.taxDue = null;
            if (due < 1) return;
            int last = (Weather.MonthOf(closingDay) + 11) % 12;
            int first = (last + 10) % 12;
            string quarter = $"{Weather.MONTHS[first]} to {Weather.MONTHS[last]}";
            Pay(ctx, due, $"Corporation tax: {quarter}");
            b.taxPaid = (b.taxPaid ?? 0) + due;
            string carried = b.taxLosses > 0 ? $" Losses of {Format.FmtMoney(b.taxLosses.Value)} are carried forward against later profits." : "";
            Helpers.Notify(
                ctx,
                NotificationSeverity.info,
                "Corporation tax paid",
                $"{Format.FmtMoney(due)} for {quarter}: {Format.FmtPct(TAX.rate * 100, 0)} of the taxable profit, which counts what you invested in full against it.{carried}",
                null,
                true,
                NotificationLink.finance);
        }

        /// <summary>The tax a month in progress would be set aside on its taxable profit so far, after the losses carried forward.</summary>
        public static double TaxEstimate(BusinessState b, double taxable)
        {
            double use = Math.Min(b.taxLosses ?? 0, Math.Max(0, taxable));
            return taxable > 0 ? JsMath.Round((taxable - use) * TAX.rate) : 0;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Insurance
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>What an injured worker's claim costs the company: the excess on the real books (the insurer pays the rest), the claim itself on a classic career.</summary>
        public static double InjuryClaim(GameState s) => On(s) ? INSURANCE.excess : SAFETY.claim;
    }
}
