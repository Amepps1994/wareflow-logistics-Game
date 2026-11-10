using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Staff;

namespace WareFlow.Sim.UiModel
{
    /// <summary>One pay level as the Staff tab offers it: what a day's rostered crews would cost at it.</summary>
    public sealed class PayOption
    {
        public PayLevel id;
        public string label;
        public string blurb;
        public double perDay;
        public bool current;
    }

    /// <summary>One shift's pallet bonus switch.</summary>
    public sealed class BonusShiftRow
    {
        public ShiftId shift;
        public string label;
        public bool on;
        /// <summary>The shift on duty now.</summary>
        public bool current;
    }

    /// <summary>Staff tab → Pay and bonus (PolicySystem, Config.Pay).</summary>
    public sealed class PayView
    {
        public List<PayOption> options = new List<PayOption>();
        /// <summary>What the pay does now, in a line.</summary>
        public string summary;
        public List<BonusShiftRow> bonus = new List<BonusShiftRow>();
        /// <summary>The pallet bonus paid today.</summary>
        public double bonusToday;
        /// <summary>What a shift's bonus costs at the site's pace now, roughly (the pallets moved in the last hour, over a shift).</summary>
        public double bonusPerShift;
        /// <summary>The bonus explained, with that estimate.</summary>
        public string bonusText;
    }

    /// <summary>The views of how the player runs a site (gameplay depth, round 3). Read-only.</summary>
    public static class PolicyViews
    {
        static string Pct(double x) => $"{Js.S(JsMath.Round(x * 100))}%";

        public static PayView PayAndBonus(GameState s)
        {
            var v = new PayView();
            var now = Pay.Of(s);
            foreach (var def in Pay.LEVELS)
                v.options.Add(new PayOption { id = def.id, label = def.label, blurb = def.blurb, perDay = PolicySystem.DailyWagesAt(s, def.id), current = def.id == now.id });
            v.summary = now.id == PayLevel.market
                ? "At the market rate: welfare, sick calls and new hires as usual."
                : now.id == PayLevel.below
                    ? $"Below the market: {Pct(1 - now.wages)} off your own staff's wages, welfare {Js.S(now.welfare)}, more sick calls. A raise back costs nothing more than the wages."
                    : $"Above the market: {Pct(now.wages - 1)} more on your own staff's wages, welfare +{Js.S(now.welfare)}, fewer sick calls, new hires with {Js.S(now.hireXp)} hours' experience.";
            var cur = ShiftAt(s.time);
            foreach (var def in SHIFTS) v.bonus.Add(new BonusShiftRow { shift = def.id, label = def.label, on = PolicySystem.BonusOn(s, def.id), current = def.id == cur });
            v.bonusToday = JsMath.Round(PolicySystem.BonusToday(s));
            double perHour = MetricsSystem.ThroughputPerHour(s);
            v.bonusPerShift = JsMath.Round(perHour * 8 * Pay.BONUS.perPallet);
            string estimate = perHour > 0 ? $" At the last hour's pace a shift's bonus comes to about {Format.FmtMoney(v.bonusPerShift)}." : "";
            v.bonusText = $"${Js.Fixed(Pay.BONUS.perPallet, 2)} to the crew for every pallet a forklift sets down on a bonus shift: everyone on it works {Pct(Pay.BONUS.pace - 1)} faster, but people in a hurry get into near misses more often.{estimate} Worth it when the shift is the bottleneck; money thrown away on a quiet one.";
            return v;
        }
    }
}
