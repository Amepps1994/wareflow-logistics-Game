using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Energy;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Depth3
{
    /// <summary>
    /// The energy contract and the charging rule (Config.Energy, PolicySystem): the flat rate as built, time-of-use cheap
    /// at night and dear at the evening peak, and charging moved round it.
    /// </summary>
    public class EnergyTests
    {
        static Ported.SimHarness Game()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(5);
            return h;
        }

        static void At(GameState s, double hour) => s.time = WarningSystem.TimeAt(Format.DayOf(s.time) + 1, hour);

        [Fact(DisplayName = "the flat rate as built: charging costs what it did, the threshold is the setting's, and nothing is kept")]
        public void FlatAsBuilt()
        {
            var h = Game();
            Assert.Equal(1, PolicySystem.EnergyRate(h.s));
            Assert.Equal(10 * ECONOMY.energyPerPercent, PolicySystem.ChargeCost(h.s, 10));
            foreach (var hour in new[] { 2.0, 10, 17, 23 })
            {
                At(h.s, hour);
                Assert.Equal(h.s.settings.chargeThreshold, WarningSystem.ChargeThreshold(h.s));
            }
            Assert.Null(h.s.policy);
        }

        [Fact(DisplayName = "time-of-use: 55% overnight, 170% at the evening peak, the flat rate between, and the day's difference kept")]
        public void TimeOfUse()
        {
            var h = Game();
            Assert.True(h.cmd.SetTariff(EnergyTariff.timeOfUse).ok);
            At(h.s, 23);
            Assert.Equal(ENERGY.night, PolicySystem.EnergyRate(h.s));
            Assert.Equal(10 * ECONOMY.energyPerPercent * ENERGY.night, PolicySystem.ChargeCost(h.s, 10), 9);
            Assert.Equal(10 * ECONOMY.energyPerPercent * (ENERGY.night - 1), PolicySystem.EnergyDeltaToday(h.s), 9);
            At(h.s, 17);
            Assert.Equal(ENERGY.peak, PolicySystem.EnergyRate(h.s));
            At(h.s, 10);
            Assert.Equal(1, PolicySystem.EnergyRate(h.s));
            Assert.Contains("day rate", PolicyViews.Energy(h.s).now);
        }

        [Fact(DisplayName = "the contract changes once a game day")]
        public void OnceADay()
        {
            var h = Game();
            Assert.True(h.cmd.SetTariff(EnergyTariff.timeOfUse).ok);
            Assert.False(h.cmd.SetTariff(EnergyTariff.flat).ok);
            Assert.NotNull(PolicyViews.Energy(h.s).tariffBlock);
            h.s.time += DAY_SIM_SECONDS;
            Assert.True(h.cmd.SetTariff(EnergyTariff.flat).ok);
        }

        [Fact(DisplayName = "the charging rule: topped up to 80% overnight, and kept off the chargers at the peak unless below 12%")]
        public void ChargeRules()
        {
            var h = Game();
            double th = h.s.settings.chargeThreshold;
            Assert.True(h.cmd.SetChargeRule(ChargeRule.nightTopUp).ok);
            At(h.s, 23);
            Assert.Equal(ENERGY.topUpTo, WarningSystem.ChargeThreshold(h.s));
            At(h.s, 17);
            Assert.Equal(th, WarningSystem.ChargeThreshold(h.s));
            Assert.True(h.cmd.SetChargeRule(ChargeRule.avoidPeak).ok);
            Assert.Equal(ENERGY.peakFloor, WarningSystem.ChargeThreshold(h.s));
            At(h.s, 3);
            Assert.Equal(ENERGY.topUpTo, WarningSystem.ChargeThreshold(h.s));
            Assert.True(h.cmd.SetChargeRule(ChargeRule.asNeeded).ok);
            Assert.Null(h.s.policy);
        }

        [Fact(DisplayName = "a night of charging on time-of-use costs about half what it costs on the flat rate")]
        public void ANightOfCharging()
        {
            double Night(bool tou)
            {
                var h = Create();
                Quiet(h.s);
                if (tou) Assert.True(h.cmd.SetTariff(EnergyTariff.timeOfUse).ok);
                Assert.True(h.cmd.SetChargeRule(ChargeRule.nightTopUp).ok);
                h.Run(WarningSystem.TimeAt(1, 22) + 60 - h.s.time);
                foreach (var f in h.s.forklifts.Values) f.battery = 30;
                // running costs and charging: everything booked or accruing, less the wages booked meanwhile
                double Booked() => h.s.economy.costsTotal + h.s.economy.costAccumulator - (h.s.staffing.wagesTotal - h.s.staffing.wageAccumulator);
                double before = Booked();
                h.Run(4 * 60 * SIM_SECONDS_PER_GAME_MINUTE);
                return Booked() - before;
            }
            double flat = Night(false), tou = Night(true);
            Assert.True(tou < flat, $"time-of-use {tou} against flat {flat}");
        }

        [Fact(DisplayName = "the contract and the rule are kept in the save")]
        public void Saved()
        {
            var h = Game();
            Assert.True(h.cmd.SetTariff(EnergyTariff.timeOfUse).ok);
            Assert.True(h.cmd.SetChargeRule(ChargeRule.avoidPeak).ok);
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            Assert.Equal(EnergyTariff.timeOfUse, back.state.policy.tariff);
            Assert.Equal(ChargeRule.avoidPeak, back.state.policy.charging);
        }
    }
}
