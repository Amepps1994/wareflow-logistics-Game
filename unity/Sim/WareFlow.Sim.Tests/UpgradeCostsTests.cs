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
            Assert.Equal(Warehouse.ForkliftPerHour(s) * 24 + OperatorDay(1), crewed.perDay, 6);
            // in a small unit $14/h is $336 a day (audit 2.10 left the small unit's as it was); a rookie operator on the day, evening and night shifts is 26 × 8 × (1 + 1.1 + 1.3)
            Assert.Equal(14, Warehouse.ForkliftPerHour(s));
            Assert.Equal(336 + 707.2, crewed.perDay, 6);
            Assert.Equal("Running cost: about $1,043 a day: the forklift $336 ($14/h) and an operator on every shift $707 in wages, plus its charging (estimate).", crewed.text);
            // the roster left to the player: the forklift's own cost, and what an operator would be paid
            s.staffing.roster.autoCrew = false;
            var own = UpgradeCosts.Upgrade(s, UpgradeId.buyForklift);
            Assert.Equal(336, own.perDay, 6);
            Assert.Equal("Running cost: $336 a day for the forklift ($14/h), plus its charging; an operator you roster is paid from $26/h.", own.text);
            // a distribution centre's forklift costs $30/h (audit 2.10; $14 until then)
            s.building.size = 3;
            Assert.Equal("Running cost: $720 a day for the forklift ($30/h), plus its charging; an operator you roster is paid from $26/h.", UpgradeCosts.Upgrade(s, UpgradeId.buyForklift).text);
        }

        [Fact(DisplayName = "audit 2.10: a forklift costs more to run in a bigger building, and as a distribution centre in a building from before sizes")]
        public void ForkliftCostBySize()
        {
            Assert.Equal(new double[] { 14, 14, 30 }, System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(Warehouse.SIZES, z => z.forkliftPerHour)));
            Assert.Equal(new double[] { 16, 60, 140 }, System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(Warehouse.SIZES, z => z.facilityPerHour)));
            Assert.Equal(ECONOMY.forkliftPerHour, Warehouse.SIZES[2].forkliftPerHour);
            var classic = Create().s;
            Assert.Null(classic.building);
            Assert.Equal(ECONOMY.forkliftPerHour, Warehouse.ForkliftPerHour(classic));
        }

        [Fact(DisplayName = "on the real books the cards name the lease and the building figures the real costs are scaled from, which audit 2.10 left as they were")]
        public void RealBooksNameTheLease()
        {
            var s = InitialState.CreateInitialState(new NewGameOptions { seed = 20481, unit = true, business = true });
            Assert.Equal(14, Business.FACILITY.leasePerHour);
            Assert.Equal(Business.FACILITY.leasePerHour, Business.ForkliftPerHour(s));
            s.staffing.roster.autoCrew = false;
            Assert.Equal("Running cost: $336 a day for the forklift ($14/h), plus its charging; an operator you roster is paid from $26/h.", UpgradeCosts.Upgrade(s, UpgradeId.buyForklift).text);
            Assert.Equal(new double[] { 16, 27, 38 }, Business.FACILITY.perHour);
            Assert.StartsWith("Running cost: the building's upkeep goes from $16/h to $27/h, +$264 a day", UpgradeCosts.Growth(s).text);
            // the real building's day: the figure for its size, FACILITY.scale times over
            Assert.Equal(16 * 24 * Business.FACILITY.scale, WareFlow.Sim.Systems.BusinessSystem.FacilityDay(s), 6);
        }

        [Fact(DisplayName = "with the training centre's second level the operator is hired Skilled, at a Skilled operator's wage")]
        public void WithTheTrainingCentresSecondLevelTheOperatorIsHiredSkilled()
        {
            var s = Create(start: "unit").s;
            s.staffing.roster.autoCrew = true;
            s.upgrades[UpgradeId.trainingCentre] = 2;
            Assert.Equal(2, SkillLevel(TRAINING_CENTRE.hireXp));
            Assert.Equal(Warehouse.ForkliftPerHour(s) * 24 + OperatorDay(2), UpgradeCosts.Upgrade(s, UpgradeId.buyForklift).perDay, 6);
            Assert.True(OperatorDay(2) > OperatorDay(1));
        }

        [Fact(DisplayName = "growing the building names its upkeep before and after, and at a hub the sorters it adds")]
        public void GrowingTheBuildingNamesItsUpkeep()
        {
            var s = Create(start: "unit").s;
            Assert.Equal(1, s.building.size);
            Assert.True(s.building.hub);
            // a new hub keeps 3 sorters a shift; grown, it keeps 4 (InitialState.HubSorters), a rookie's wage on each shift
            double sorters = 0;
            foreach (var def in SHIFTS) sorters += WageRate(StaffRole.sorter, def.id, 1) * 8;
            var g = UpgradeCosts.Growth(s);
            Assert.Equal((Warehouse.SIZES[1].facilityPerHour - Warehouse.SIZES[0].facilityPerHour) * 24 + sorters, g.perDay, 6);
            // a warehouse costs $60 an hour ($27 until audit 2.10); its forklifts cost what a small unit's do
            Assert.Equal(1056 + 544, g.perDay, 6);
            Assert.Equal("Running cost: the building's upkeep goes from $16/h to $60/h, +$1,056 a day; and 3 more sorters on the roster, about $544 a day in wages.", g.text);
            // with 4 sorters on every shift already, the upkeep alone
            foreach (var sh in SHIFT_IDS) s.staffing.roster.counts[sh][FloorRole.sorter] = 4;
            var upkeep = UpgradeCosts.Growth(s);
            Assert.Equal(1056, upkeep.perDay, 6);
            Assert.Equal("Running cost: the building's upkeep goes from $16/h to $60/h, +$1,056 a day.", upkeep.text);
            // a warehouse grown into a distribution centre: $60 to $140 an hour ($27 to $38 until audit 2.10), and its forklifts $14 to $30 each
            s.building.size = 2;
            foreach (var sh in SHIFT_IDS) s.staffing.roster.counts[sh][FloorRole.sorter] = 9;
            int fleet = s.forklifts.Count;
            Assert.Equal(2, fleet);
            var dc = UpgradeCosts.Growth(s);
            Assert.Equal((Warehouse.SIZES[2].facilityPerHour - Warehouse.SIZES[1].facilityPerHour) * 24 + (Warehouse.SIZES[2].forkliftPerHour - Warehouse.SIZES[1].forkliftPerHour) * fleet * 24, dc.perDay, 6);
            Assert.Equal(1920 + 768, dc.perDay, 6);
            Assert.Equal("Running cost: the building's upkeep goes from $60/h to $140/h, +$1,920 a day; its 2 forklifts $14/h to $30/h each, +$768 a day.", dc.text);
            s.building.size = 3;
            Assert.Null(UpgradeCosts.Growth(s));
            // the building from before sizes never grows
            var classic = Create().s;
            Assert.Null(classic.building);
            Assert.Null(UpgradeCosts.Growth(classic));
        }

        [Fact(DisplayName = "a plain one-off purchase has no line; one that needs staff names their wage")]
        public void APlainOneOffPurchaseHasNoLine()
        {
            var s = Create(start: "unit").s;
            var priced = new[] { UpgradeId.buyForklift, UpgradeId.sortingArea };
            foreach (var u in Upgrades.UPGRADES)
            {
                var n = UpgradeCosts.Upgrade(s, u.id);
                if (n == null) continue;
                Assert.False(string.IsNullOrEmpty(n.text), $"{u.id} has a line");
                if (System.Array.IndexOf(priced, u.id) < 0) Assert.Equal(0, n.perDay);
            }
            Assert.Null(UpgradeCosts.Upgrade(s, UpgradeId.extraDock));
            Assert.Equal("No running cost of its own; the office staff you hire are paid $30–$34/h on the day shift.", UpgradeCosts.Upgrade(s, UpgradeId.siteOffice).text);
            Assert.Equal("No running cost of its own.", UpgradeCosts.Upgrade(s, UpgradeId.trainingCentre).text);
            s.upgrades[UpgradeId.trainingCentre] = 1;
            Assert.Equal("Running cost: new hires start Skilled, paid $2/h more each before shift premiums.", UpgradeCosts.Upgrade(s, UpgradeId.trainingCentre).text);
        }

        [Fact(DisplayName = "the sorting area puts a sorter on every shift without one, at a new hire's wage")]
        public void TheSortingAreaPaysASorterOnEveryShift()
        {
            var s = Create(start: "unit").s;
            double day = 0;
            foreach (var def in SHIFTS) day += WageRate(StaffRole.sorter, def.id, 1) * 8;
            foreach (var sh in SHIFT_IDS) s.staffing.roster.counts[sh][FloorRole.sorter] = 0;
            var n = UpgradeCosts.Upgrade(s, UpgradeId.sortingArea);
            // a rookie sorter on the day, evening and night shifts is 20 × 8 × (1 + 1.1 + 1.3)
            Assert.Equal(544, day, 6);
            Assert.Equal(day, n.perDay, 6);
            Assert.Equal("Running cost: it puts a sorter on every shift without one, about $544 a day in wages.", n.text);
            // a sorter already on every shift: nothing more is hired
            foreach (var sh in SHIFT_IDS) s.staffing.roster.counts[sh][FloorRole.sorter] = 1;
            var none = UpgradeCosts.Upgrade(s, UpgradeId.sortingArea);
            Assert.Equal(0, none.perDay);
            Assert.Equal("No running cost of its own; each sorter you roster is paid from $20/h.", none.text);
        }
    }
}
