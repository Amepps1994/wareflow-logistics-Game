using System;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Staff;

namespace WareFlow.Sim.UiModel
{
    /// <summary>What an upgrade, or growing the building, adds to the site's running costs, as its card says it.</summary>
    public sealed class RunningCostNote
    {
        /// <summary>Dollars a game day it adds by itself, as near as the configuration says (0: nothing).</summary>
        public double perDay;
        /// <summary>The card's line.</summary>
        public string text;
    }

    /// <summary>
    /// The running cost an upgrade adds (the Upgrades tab's cards showed the price and the forecast, but not what it
    /// costs to keep). Only what the configuration gives an honest number for is put as a number: a forklift's own
    /// running cost (Warehouse.SIZES forkliftPerHour, or the real books' lease: Business.ForkliftPerHour) and, with the roster crewing the fleet itself, the operator hired for it on
    /// every shift (each shift's hours at its rate for a new hire); and the building's upkeep per size
    /// (Warehouse.SIZES facilityPerHour); the sorter the sorting area puts on every shift that has none; and what the
    /// training centre's second level adds to a new hire's wage. Wages for staff the player rosters themself are given
    /// as a rate, and the charging energy a forklift uses grows with its work, so it is named, not priced. A plain
    /// one-off purchase gets no line (null). No payback is given: the capacity forecast says how loaded the busiest hour would be, not what an upgrade
    /// would earn. EconomySystem books the running costs; StaffSystem the wages.
    /// </summary>
    public static class UpgradeCosts
    {
        const double HOURS_A_DAY = 24;

        /// <summary>The level a new hire starts at here (Skilled with the training centre's second level).</summary>
        static int HireLevel(GameState s) => SkillLevel(s.upgrades.Get(UpgradeId.trainingCentre) >= 2 ? TRAINING_CENTRE.hireXp : 0);

        /// <summary>What one more person in a role on every shift is paid in a day (each shift's hours at its rate and premium).</summary>
        public static double RoleOnEveryShift(GameState s, StaffRole role)
        {
            int level = HireLevel(s);
            double sum = 0;
            foreach (var def in SHIFTS) sum += WageRate(role, def.id, level) * ((def.end - def.start + 24) % 24);
            // at the site's pay against the market (Config.Pay)
            return sum * Pay.Of(s).wages;
        }

        /// <summary>The lowest hourly wage for a role (the day shift's, for a new hire here).</summary>
        static double LowestRate(GameState s, StaffRole role) => WageRate(role, ShiftId.day, HireLevel(s)) * Pay.Of(s).wages;

        /// <summary>The running cost line for buying an upgrade's next level (null for a plain one-off purchase).</summary>
        public static RunningCostNote Upgrade(GameState s, UpgradeId id)
        {
            switch (id)
            {
                case UpgradeId.buyForklift:
                {
                    double perHour = Business.ForkliftPerHour(s);
                    double own = perHour * HOURS_A_DAY;
                    bool crewed = s.staffing?.roster != null && s.staffing.roster.autoCrew;
                    if (crewed)
                    {
                        double wages = RoleOnEveryShift(s, StaffRole.@operator);
                        return new RunningCostNote
                        {
                            perDay = own + wages,
                            text = $"Running cost: about {Format.FmtMoney(own + wages)} a day: the forklift {Format.FmtMoney(own)} ({Format.FmtMoney(perHour)}/h) and an operator on every shift {Format.FmtMoney(wages)} in wages, plus its charging (estimate).",
                        };
                    }
                    return new RunningCostNote
                    {
                        perDay = own,
                        text = $"Running cost: {Format.FmtMoney(own)} a day for the forklift ({Format.FmtMoney(perHour)}/h), plus its charging; an operator you roster is paid from {Format.FmtMoney(LowestRate(s, StaffRole.@operator))}/h.",
                    };
                }
                case UpgradeId.sortingArea:
                {
                    // buying it puts a sorter on every shift that has none (OperationsCommands), at a new hire's wage
                    int level = HireLevel(s);
                    double wages = 0;
                    foreach (var def in SHIFTS)
                    {
                        bool none = s.staffing?.roster?.counts == null || !s.staffing.roster.counts.TryGetValue(def.id, out var c) || c.Get(FloorRole.sorter) == 0;
                        if (none) wages += WageRate(StaffRole.sorter, def.id, level) * ((def.end - def.start + 24) % 24) * Pay.Of(s).wages;
                    }
                    if (wages <= 0)
                        return new RunningCostNote { text = $"No running cost of its own; each sorter you roster is paid from {Format.FmtMoney(LowestRate(s, StaffRole.sorter))}/h." };
                    return new RunningCostNote
                    {
                        perDay = wages,
                        text = $"Running cost: it puts a sorter on every shift without one, about {Format.FmtMoney(wages)} a day in wages.",
                    };
                }
                case UpgradeId.trainingCentre:
                {
                    if (s.upgrades.Get(UpgradeId.trainingCentre) < 1) return new RunningCostNote { text = "No running cost of its own." };
                    // the second level: every new hire starts Skilled, at a Skilled wage
                    double rise = SKILL.payRise[SkillLevel(TRAINING_CENTRE.hireXp) - 1] - SKILL.payRise[0];
                    return new RunningCostNote { text = $"Running cost: new hires start Skilled, paid {Format.FmtMoney(rise)}/h more each before shift premiums." };
                }
                case UpgradeId.siteOffice:
                {
                    double lo = double.MaxValue, hi = 0;
                    foreach (var r in Office.OFFICE_ROLES)
                    {
                        double w = LowestRate(s, StaffRoles.Of(r));
                        lo = Math.Min(lo, w);
                        hi = Math.Max(hi, w);
                    }
                    return new RunningCostNote { text = $"No running cost of its own; the office staff you hire are paid {Format.FmtMoney(lo)}–{Format.FmtMoney(hi)}/h on the day shift." };
                }
                case UpgradeId.forkliftBattery:
                    return new RunningCostNote { text = "No running cost; the fleet's charging costs less." };
                default:
                    return null;
            }
        }

        /// <summary>The running cost line for growing the building into its next size; null at the largest (or for a building from before sizes).</summary>
        public static RunningCostNote Growth(GameState s)
        {
            var next = Warehouse.NextSize(s);
            if (next == null || s.building == null) return null;
            double now = Business.BuildingPerHour(s, s.building.size);
            double then = Business.BuildingPerHour(s, next.size);
            double upkeep = (then - now) * HOURS_A_DAY;
            // a hub that grows also keeps more sorters on every shift (OperationsCommands.ExpandWarehouse hires them)
            double wages = 0;
            int hires = 0;
            if (s.building.hub == true)
            {
                int target = InitialState.HubSorters(true, next.size), level = HireLevel(s);
                foreach (var def in SHIFTS)
                {
                    int have = s.staffing?.roster?.counts != null && s.staffing.roster.counts.TryGetValue(def.id, out var c) ? c.Get(FloorRole.sorter) : 0;
                    int more = Math.Max(0, target - have);
                    hires += more;
                    wages += more * WageRate(StaffRole.sorter, def.id, level) * ((def.end - def.start + 24) % 24) * Pay.Of(s).wages;
                }
            }
            string text = $"Running cost: the building's upkeep goes from {Format.FmtMoney(now)}/h to {Format.FmtMoney(then)}/h, {Format.FmtMoney(upkeep, true)} a day";
            // audit 2.10: a bigger building's forklifts cost more to run (Warehouse.SIZES forkliftPerHour; the real books' lease is flat)
            double fleet = 0;
            if (!Business.On(s) && s.forklifts.Count > 0)
            {
                double was = Warehouse.SizeDef(s.building.size).forkliftPerHour, will = next.forkliftPerHour;
                fleet = (will - was) * s.forklifts.Count * HOURS_A_DAY;
                if (fleet > 0) text += $"; its {Format.Plural(s.forklifts.Count, "forklift")} {Format.FmtMoney(was)}/h to {Format.FmtMoney(will)}/h each, {Format.FmtMoney(fleet, true)} a day";
            }
            text += wages > 0 ? $"; and {hires} more sorter{(hires == 1 ? "" : "s")} on the roster, about {Format.FmtMoney(wages)} a day in wages." : ".";
            return new RunningCostNote { perDay = upkeep + fleet + wages, text = text };
        }
    }
}
