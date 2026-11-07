using WareFlow.Sim.Config;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The running cost an Upgrades card names (Sim/UiModel/UpgradeCosts): another forklift's own cost and, with the
    /// roster crewing the fleet, its operator on every shift at a new hire's rates; growing the building's upkeep from one
    /// size to the next; the wage rate of the staff an upgrade needs the player to roster; and none for the rest.
    /// </summary>
    public class UpgradeCostsTests
    {
        /// <summary>An operator on each of the three eight-hour shifts, at the shift premiums, for a hire at this level.</summary>
        static double OperatorDay(int level)
        {
            double sum = 0;
            foreach (var def in SHIFTS) sum += WageRate(StaffRole.@operator, def.id, level) * 8;
            return sum;
        }

        [Fact(DisplayName = "another forklift costs its own running cost and, with the roster crewing it, an operator on every shift")]
        public void AnotherForkliftCostsItsOwnRunningCostAndAnOperator()
        {
            var s = Create(start: "unit").s;
            s.staffing.roster.autoCrew = true;
            var crewed = UpgradeCosts.Upgrade(s, UpgradeId.buyForklift);
            Assert.Equal(ECONOMY.forkliftPerHour * 24 + OperatorDay(1), crewed.perDay, 6);
            // $14/h is $336 a day; a rookie operator on the day, evening and night shifts is 26 × 8 × (1 + 1.1 + 1.3)
            Assert.Equal(336 + 707.2, crewed.perDay, 6);
            Assert.Equal("Running cost: about $1,043 a day: the forklift $336 ($14/h) and an operator on every shift $707 in wages, plus its charging (estimate).", crewed.text);
            // the roster left to the player: the forklift's own cost, and what an operator would be paid
            s.staffing.roster.autoCrew = false;
            var own = UpgradeCosts.Upgrade(s, UpgradeId.buyForklift);
            Assert.Equal(336, own.perDay, 6);
            Assert.Equal("Running cost: $336 a day for the forklift ($14/h), plus its charging; an operator you roster is paid from $26/h.", own.text);
        }

        [Fact(DisplayName = "with the training centre's second level the operator is hired Skilled, at a Skilled operator's wage")]
        public void WithTheTrainingCentresSecondLevelTheOperatorIsHiredSkilled()
        {
            var s = Create(start: "unit").s;
            s.staffing.roster.autoCrew = true;
            s.upgrades[UpgradeId.trainingCentre] = 2;
            Assert.Equal(2, SkillLevel(TRAINING_CENTRE.hireXp));
            Assert.Equal(ECONOMY.forkliftPerHour * 24 + OperatorDay(2), UpgradeCosts.Upgrade(s, UpgradeId.buyForklift).perDay, 6);
            Assert.True(OperatorDay(2) > OperatorDay(1));
        }

        [Fact(DisplayName = "growing the building names its upkeep before and after, and what the difference is a day")]
        public void GrowingTheBuildingNamesItsUpkeep()
        {
            var s = Create(start: "unit").s;
            Assert.Equal(1, s.building.size);
            var g = UpgradeCosts.Growth(s);
            Assert.Equal((Warehouse.SIZES[1].facilityPerHour - Warehouse.SIZES[0].facilityPerHour) * 24, g.perDay, 6);
            Assert.Equal("Running cost: the building's upkeep goes from $16/h to $27/h, +$264 a day.", g.text);
            s.building.size = 3;
            Assert.Null(UpgradeCosts.Growth(s));
            // the building from before sizes never grows
            var classic = Create().s;
            Assert.Null(classic.building);
            Assert.Null(UpgradeCosts.Growth(classic));
        }

        [Fact(DisplayName = "an upgrade with no running cost says so, and one that needs staff names their wage")]
        public void AnUpgradeWithNoRunningCostSaysSo()
        {
            var s = Create(start: "unit").s;
            foreach (var u in Upgrades.UPGRADES)
            {
                var n = UpgradeCosts.Upgrade(s, u.id);
                Assert.False(string.IsNullOrEmpty(n.text), $"{u.id} has a line");
                if (u.id != UpgradeId.buyForklift) Assert.Equal(0, n.perDay);
            }
            Assert.Equal("No running cost: a one-off price.", UpgradeCosts.Upgrade(s, UpgradeId.extraDock).text);
            Assert.Equal("No running cost of its own; each sorter you roster is paid from $20/h.", UpgradeCosts.Upgrade(s, UpgradeId.sortingArea).text);
            Assert.Equal("No running cost of its own; the office staff you hire are paid $30–$34/h on the day shift.", UpgradeCosts.Upgrade(s, UpgradeId.siteOffice).text);
        }
    }
}
