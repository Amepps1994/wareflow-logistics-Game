using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.StockControl;

namespace WareFlow.Sim.UiModel
{
    /// <summary>The accounts' round 5 pieces (Config/StockControl TAX): corporation tax in the cash forecast and the key figures, and the stock records.</summary>
    public static partial class BusinessViews
    {
        /// <summary>The tax line's note: the rate, full expensing, and the losses carried forward.</summary>
        static string TaxTip(BusinessState b) =>
            $"{Format.FmtPct(TAX.rate * 100, 0)} of the taxable profit: the operating result before depreciation, less interest and less what was invested (deducted in full the month it is bought). A loss is carried forward against later profits{(b.taxLosses > 0 ? $" ({Format.FmtMoney(b.taxLosses.Value)} now)" : "")}. Set aside as each month closes, paid each quarter.";

        /// <summary>
        /// The corporation tax that goes out on a forecast day: on the first day of January, April, July and October, what is set
        /// aside, and the month in progress's estimate when the payment falls after it closes.
        /// </summary>
        static double TaxOn(List<GameState> states, BusinessState b, int day)
        {
            if (b.taxMonth == null || League.FirstDay(League.MonthOf(day)) != day || Array.IndexOf(TAX.payMonths, Weather.MonthOf(day)) < 0) return 0;
            double due = b.taxDue ?? 0;
            int now = League.MonthOf(states[0].day);
            for (int m = b.taxMonth.Value + 1; m < League.MonthOf(day); m++)
                due += BusinessSystem.TaxEstimate(b, BusinessSystem.TaxableProfit(MonthLines(states, b, m, m == now, out _)));
            return JsMath.Round(due);
        }

        /// <summary>The key figures' round 5 rows: the stock records against the benchmarks, and the tax set aside and carried forward.</summary>
        static void StockKpis(AccountsView v, List<GameState> states, BusinessState b)
        {
            int n = 0, wrong = 0;
            foreach (var s in states)
            {
                var (_, pallets, w) = StockSystem.Accuracy(s, Layout.Site.GetLayout(s));
                n += pallets;
                wrong += w;
            }
            if (n > 0)
            {
                double share = (double)(n - wrong) / n;
                v.kpis.Add(new KpiRow
                {
                    label = "Stock record accuracy",
                    value = $"{Format.ToFixed(share * 100, 1)}%",
                    note = $"Rack pallets whose records match what is on them. Best in class is {Format.ToFixed(ACCURACY.bestInClass * 100, 1)}% or better, the median {Format.ToFixed(ACCURACY.median * 100, 1)}%.",
                    tone = share >= ACCURACY.bestInClass ? Tone.good : share >= ACCURACY.median ? (Tone?)null : Tone.warn,
                });
            }
            if (b.taxDue > 0) v.kpis.Add(new KpiRow { label = "Corporation tax set aside", value = Format.FmtMoney(b.taxDue.Value), note = "Paid at the start of January, April, July and October." });
            if (b.taxLosses > 0) v.kpis.Add(new KpiRow { label = "Tax losses carried forward", value = Format.FmtMoney(b.taxLosses.Value), note = "Set against later profits before any tax is due." });
            if (b.taxPaid > 0) v.kpis.Add(new KpiRow { label = "Corporation tax paid", value = Format.FmtMoney(b.taxPaid.Value) });
        }
    }
}
