using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Office;
using static WareFlow.Sim.Tests.Ported.Group2Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/office.test.ts: the site office, its desks, and what each office role does for the business.</summary>
    public class OfficeTests
    {
        const double HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>Sim time of a clock time on day 1 (a new game starts at 08:00).</summary>
        static double At(double h, double m = 0) => (h - 8) * HOUR + m * SIM_SECONDS_PER_GAME_MINUTE;

        static SimHarness Unit(int seed = 20481) => Create(tutorial: false, seed: seed, start: "unit");

        static List<StaffMember> InRole(GameState s, OfficeRole role) =>
            StaffSystem.Members(s).Where(m => m.role == StaffRoles.Of(role) && !m.dismissed).ToList();

        static void Same(JToken expected, object actual, string what)
        {
            var d = Fixture.Diff(expected, Fixture.ToJson(actual));
            Assert.True(d.Count == 0, what + ":\n  " + string.Join("\n  ", d));
        }

        [Fact(DisplayName = "the office block is rented a floor at a time, as the building grows")]
        public void TheOfficeBlockIsRentedAFloorAtATimeAsTheBuildingGrows()
        {
            var h = Unit();
            var s = h.s;
            Quiet(s);
            s.economy.cash = 200000;
            var def = Upgrades.UPGRADE_BY_ID[UpgradeId.siteOffice];
            Assert.True(Sites.UpgradeLimit(def, s) == 1, "a small unit rents a corner of the ground floor");
            Assert.Equal(0, OfficeDesks(0));
            Assert.False(Sites.NeedsBiggerSize(def, s));
            var r = h.cmd.PurchaseUpgrade(UpgradeId.siteOffice);
            Assert.True(r.ok, r.message);
            Assert.Equal(1, s.upgrades.Get(UpgradeId.siteOffice));
            Assert.Equal(2, OfficeDesks(1));
            Assert.Equal(200000 - OFFICE_LEVELS[0].cost, s.economy.cash);
            // the next stage needs a warehouse
            Assert.False(h.cmd.PurchaseUpgrade(UpgradeId.siteOffice).ok);
            Assert.True(Sites.NeedsBiggerSize(def, s), "the next stage waits for a bigger building");
            Assert.Equal("Warehouse", Sites.SizeForNextLevel(def, s)?.name);
            s.building = new BuildingState { size = 2, expansions = 1 };
            Assert.Equal(2, Sites.UpgradeLimit(def, s));
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.siteOffice).ok);
            Assert.Equal(4, OfficeDesks(2));
            s.building = new BuildingState { size = 3, expansions = 2 };
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.siteOffice).ok);
            // (seven in the original; round 7's people office adds the HR and safety advisors' two)
            Assert.Equal(9, OfficeDesks(3));
            Assert.Equal("Already at maximum.", h.cmd.PurchaseUpgrade(UpgradeId.siteOffice).message);
            // a site from before warehouse sizes can rent the whole block
            var legacy = Create();
            Assert.Equal(3, Sites.UpgradeLimit(def, legacy.s));
        }

        [Fact(DisplayName = "desks are filled from the Staff tab: within the office and each role, by people who walk to the office on the day shift")]
        public void DesksAreFilledFromTheStaffTab()
        {
            var h = Unit();
            var s = h.s;
            Quiet(s);
            Assert.True(!h.cmd.SetOfficeCount(OfficeRole.accountant, 1).ok, "no office yet");
            s.upgrades[UpgradeId.siteOffice] = 1; // two desks
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.accountant, 1).ok);
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.manager, 1).ok);
            Assert.Single(InRole(s, OfficeRole.accountant));
            Assert.Single(InRole(s, OfficeRole.manager));
            var full = h.cmd.SetOfficeCount(OfficeRole.it, 1);
            Assert.True(!full.ok, full.message);
            Assert.Matches("Every desk is taken", full.message);
            Assert.True(!h.cmd.SetOfficeCount(OfficeRole.manager, 2).ok, "the office takes one manager");
            foreach (var m in InRole(s, OfficeRole.accountant).Concat(InRole(s, OfficeRole.manager))) Assert.Equal(ShiftId.day, m.shift);
            // 08:00: the day shift is on, so they come in now and walk from the car park to the office door
            Assert.True(h.Run(10 * SIM_SECONDS_PER_GAME_MINUTE, () => InRole(s, OfficeRole.accountant)[0].status == StaffStatus.working), "the accountant reached the office");
            var acc = InRole(s, OfficeRole.accountant)[0];
            Assert.Equal("office", acc.post?.kind);
            Assert.True(!acc.indoor, "the office is outside the warehouse");
            var v = StaffViews.View(s);
            Assert.True(v.groups.Any(g => g.role == "office" && g.rows.Any(row => row.id == acc.id)), "listed under Office staff");
            Assert.Equal(2, v.office.used);
            Assert.Equal(2, v.office.desks);
            // wages: paid while on site, like everyone else
            double before = s.staffing.wagesToday;
            h.Run(HOUR);
            Assert.True(s.staffing.wagesToday > before);
            // and home at the end of the day shift
            h.Run(At(14, 30) - s.time);
            Assert.True(h.Run(20 * SIM_SECONDS_PER_GAME_MINUTE, () => acc.status == StaffStatus.offsite), "home after 14:00");
            // let go: stays on the books for a day, no effect meanwhile
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.accountant, 0).ok);
            Assert.True(acc.dismissed);
            Assert.Equal(0, OfficeEffects.Of(s).dispute);
        }

        [Fact(DisplayName = "accountants dispute a share of every penalty and cut the running costs, more so the more skilled they are")]
        public void AccountantsDisputeAShareOfEveryPenaltyAndCutTheRunningCosts()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            s.upgrades[UpgradeId.siteOffice] = 3;
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.accountant, 1).ok);
            var acc = InRole(s, OfficeRole.accountant)[0];
            acc.trait = StaffTraitId.quickLearner;
            acc.xp = 0;
            Assert.Equal(1, OfficeEffects.OfficeStrength(s, OfficeRole.accountant));
            var fx = OfficeEffects.Of(s);
            Assert.Equal(OFFICE.disputeShare, fx.dispute);
            Assert.Equal(OFFICE.costShare, fx.costCut);
            double cash = s.economy.cash;
            Helpers.Penalize(h.Ctx(), 1000, "Late delivery");
            Assert.True(s.economy.cash == cash - 780, "a rookie accountant disputes 22%");
            Assert.Equal(220, s.office.disputedToday);
            Assert.Equal(780, s.economy.penaltiesToday);
            // an expert organiser counts for more, and two accountants are capped
            acc.xp = Staff.SKILL.xpFor[2];
            acc.trait = StaffTraitId.organiser;
            h.Run(1);
            Assert.True(Math.Abs(OfficeEffects.OfficeStrength(s, OfficeRole.accountant) - OFFICE.skill[2] * 1.2) < 1e-9, "an expert organiser counts for 1.6 × 1.2");
            Assert.True(OfficeEffects.Of(s).dispute > OFFICE.disputeShare);
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.accountant, 2).ok);
            foreach (var m in InRole(s, OfficeRole.accountant))
            {
                m.xp = Staff.SKILL.xpFor[2];
                m.trait = StaffTraitId.organiser;
            }
            h.Run(1);
            Assert.Equal(OFFICE.disputeCap, OfficeEffects.Of(s).dispute);
            Assert.Equal(OFFICE.costCap, OfficeEffects.Of(s).costCut);
            // running costs: an hour costs less than without the office
            double Costed() => s.economy.costsTotal + s.economy.costAccumulator - s.staffing.wagesTotal;
            double a = Costed();
            h.Run(HOUR);
            double withOffice = Costed() - a;
            var plain = Create();
            Quiet(plain.s);
            plain.Run(1);
            double b = plain.s.economy.costsTotal + plain.s.economy.costAccumulator - plain.s.staffing.wagesTotal;
            plain.Run(HOUR);
            double without = plain.s.economy.costsTotal + plain.s.economy.costAccumulator - plain.s.staffing.wagesTotal - b;
            Assert.True(withOffice < without * 0.9, $"running costs ${Js.Fixed(withOffice, 0)} with accountants, ${Js.Fixed(without, 0)} without");
            Assert.True(s.office.costSavedToday > 0);
        }

        [Fact(DisplayName = "an operations manager has the yard autopilot react sooner and the floor learn faster")]
        public void AnOperationsManagerHasTheYardAutopilotReactSoonerAndTheFloorLearnFaster()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            double plain = SimContext.ComputeModifiers(s, h.L()).autopilotDelay;
            s.upgrades[UpgradeId.siteOffice] = 3;
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.manager, 1).ok);
            h.Run(1);
            Assert.Equal(plain * OFFICE.autopilotFactor, SimContext.ComputeModifiers(s, h.L()).autopilotDelay);
            var op = StaffSystem.Members(s).Find(m => m.role == StaffRole.@operator);
            op.trait = StaffTraitId.quickLearner;
            var mgr = InRole(s, OfficeRole.manager)[0];
            mgr.trait = StaffTraitId.quickLearner;
            mgr.xp = 0;
            Assert.Equal(2 * (1 + OFFICE.learnBonus), StaffSystem.LearnRate(s, op));
            Assert.True(StaffSystem.LearnRate(s, mgr) == 2, "the office does not coach itself");
        }

        [Fact(DisplayName = "IT makes mismatches rarer, scanners quicker, and fixes stock records from the system without a recount")]
        public void ITMakesMismatchesRarerScannersQuickerAndFixesStockRecords()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            s.upgrades[UpgradeId.siteOffice] = 3;
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.it, 1).ok);
            var tech = InRole(s, OfficeRole.it)[0];
            tech.trait = StaffTraitId.quickLearner;
            tech.xp = 0;
            var fx = OfficeEffects.Of(s);
            Assert.Equal(1 - OFFICE.mismatchCut, fx.mismatch);
            Assert.True(Math.Abs(fx.scanPace - 1 / 1.25) < 1e-9);
            Assert.True(Math.Abs(SimContext.ComputeModifiers(s, h.L()).scanPace - 1 / 1.25) < 1e-9);
            // a pallet in the racks whose records are out
            var p = s.pallets.Values.Find(x => x.loc is PalletInSlot l && h.L().slots[l.slotId]?.kind == SlotKind.rack && string.IsNullOrEmpty(x.taskId));
            p.units -= 7;
            Assert.True(h.Run(OFFICE.reconcileMinutes * SIM_SECONDS_PER_GAME_MINUTE + 5, () => p.recordedUnits == p.units), "reconciled within ten game minutes");
            Assert.Equal(1, s.office.recordsFixedToday);
            Assert.Contains(s.notifications, n => n.title == $"Records fixed: {p.id}");
        }

        [Fact(DisplayName = "account managers bring contract offers sooner and clients more patience")]
        public void AccountManagersBringContractOffersSoonerAndClientsMorePatience()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            double pace = ContractSystem.OfferPace(s);
            Assert.Equal(Contracts.SLA.grace, ContractSystem.GraceFor(s));
            s.upgrades[UpgradeId.siteOffice] = 3;
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.sales, 1).ok);
            var am = InRole(s, OfficeRole.sales)[0];
            am.trait = StaffTraitId.quickLearner;
            am.xp = 0;
            Assert.True(Math.Abs(ContractSystem.OfferPace(s) - pace * (1 - OFFICE.offerCut)) < 1e-9);
            Assert.Equal(Contracts.SLA.grace + OFFICE.gracePer, ContractSystem.GraceFor(s));
            var v = StaffViews.OfficeOf(s);
            Assert.True(v.staffed);
            Assert.Matches("25% sooner", v.rows.Find(row => row.role == OfficeRole.sales).text);
        }

        [Fact(DisplayName = "a 1.4.0 save (version 7) loads with an empty office and plays on")]
        public void A140SaveVersion7LoadsWithAnEmptyOfficeAndPlaysOn()
        {
            var h = Create();
            h.Run(20);
            var file = SaveFile(h.s);
            file["version"] = 7;
            ((JObject)file["state"]).Remove("office");
            ((JObject)file["state"]["staffing"]).Remove("office");
            var res = SaveSystem.RestoreSave(file);
            Assert.True(res != null, "a version 7 save is accepted");
            var s = res.state;
            Assert.Equal(SAVE.version, s.schema);
            Same(new JObject { ["manager"] = 0, ["logistics"] = 0, ["accountant"] = 0, ["it"] = 0, ["sales"] = 0 }, s.staffing.office, "the office roster");
            Same(new JObject { ["disputedToday"] = 0, ["costSavedToday"] = 0, ["recordsFixedToday"] = 0, ["nextReconcileAt"] = 0, ["trackingToday"] = 0, ["advisedToday"] = 0 }, s.office, "the office ledger");
            Assert.Equal(0, OfficeEffects.Of(s).dispute);
            Assert.True(s.staffing.roster.counts[ShiftId.night][FloorRole.checker] == 3, "the floor roster is as it was");
            var sim = new Simulation(s);
            for (int i = 0; i < 30 * 60; i++) sim.Tick();
            Assert.True(Js.Finite(sim.state.economy.cash));
            // and a save with the office in it keeps it
            s.upgrades[UpgradeId.siteOffice] = 1;
            s.staffing.office[OfficeRole.accountant] = 1;
            var back = SaveAndLoad(s).state;
            Assert.Equal(1, back.staffing.office[OfficeRole.accountant]);
            Assert.Equal(1, back.upgrades[UpgradeId.siteOffice]);
        }
    }
}
