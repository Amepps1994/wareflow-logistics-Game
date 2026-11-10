using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Systems.StaffSystem;
using static WareFlow.Sim.Tests.Ported.Group1Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/skills.test.ts: traits, experience, skill levels, training and what they do to the work and the pay.</summary>
    public class SkillsTests
    {
        const double HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

        static List<StaffMember> DayCrew(GameState s, StaffRole role) => Members(s).Filter(m => m.shift == ShiftId.day && m.role == role && !m.dismissed);

        /// <summary>Give everyone a trait that does not change the pace of their work, and set their experience.</summary>
        static void CrewAs(GameState s, double xp, StaffTraitId trait = StaffTraitId.quickLearner)
        {
            foreach (var m in Members(s))
            {
                m.trait = trait;
                m.xp = xp;
            }
        }

        /// <summary>Sim seconds the first inbound truck at a door takes to unload, once it is on the dock.</summary>
        static double UnloadTime(SimHarness h)
        {
            Quiet(h.s);
            string id = "";
            double start = 0;
            h.Run(900, () =>
            {
                var t = id != "" ? h.s.trucks[id] : h.s.trucks.Find(x => x.direction == TruckDirection.inbound && x.status == TruckStatus.unloading);
                if (t == null) return false;
                if (id == "")
                {
                    id = t.id;
                    start = h.s.time;
                }
                return t.cargo.Count == 0;
            });
            Ok(id != "", "a truck unloaded");
            return h.s.time - start;
        }

        static void SamePace(OperatorPaceInfo actual, double drive, double handling, double drain)
        {
            Num(actual.drive, drive, "drive");
            Num(actual.handling, handling, "handling");
            Num(actual.drain, drain, "drain");
        }

        [Fact(DisplayName = "everyone has a trait for their role and shift, the same one every time")]
        public void EveryoneHasATraitForTheirRoleAndShiftTheSameOneEveryTime()
        {
            var a = Create().s;
            var b = Create().s;
            foreach (var m in Members(a))
            {
                Ok(TRAIT_BY_ID.TryGetValue(m.trait, out var def), $"{m.id} has a trait");
                Ok(Array.IndexOf(def.roles, m.role) >= 0, $"{m.id}: {def.label} suits a {m.role}");
                Ok(def.shift == null || def.shift == m.shift, $"{m.id}: {def.label} is for the {def.shift} shift");
                Eq(b.staff[m.id].trait, m.trait, "the same crew in every game with this seed");
            }
            // every trait turns up somewhere across many hires, and only where it belongs
            var seen = new HashSet<StaffTraitId>();
            for (int n = 1; n <= 600; n++)
            {
                foreach (var shift in SHIFT_IDS)
                {
                    foreach (var role in ROLES)
                    {
                        var id = TraitFor(7, n, role, shift);
                        seen.Add(id);
                        Ok(Array.IndexOf(TRAIT_BY_ID[id].roles, role) >= 0);
                        if (id == StaffTraitId.nightOwl) Eq(shift, ShiftId.night);
                        if (id == StaffTraitId.organiser) Ok(Office.IsOfficeRole(role), "organisers work in the office");
                    }
                }
            }
            Eq(seen.Count, TRAITS.Count);
        }

        [Fact(DisplayName = "experience comes from hours at the post, and a new level raises the pace and the pay")]
        public void ExperienceComesFromHoursAtThePostAndANewLevelRaisesThePaceAndThePay()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            CrewAs(s, 0);
            var op = DriverOf(s, s.forklifts["FL-01"]);
            var offDuty = Members(s).FindFirst(m => m.shift == ShiftId.night);
            op.xp = SKILL.xpFor[1] - 0.5;
            Eq(SkillLevel(op.xp), 1);
            double rookiePay = MemberWage(op);
            h.Run(HOUR);
            Ok(op.xp >= SKILL.xpFor[1] + 0.4, $"an hour aboard counts ({Js.Fixed(op.xp, 2)} h)");
            Num(offDuty.xp, 0, "nobody learns at home");
            Eq(SkillLevel(op.xp), 2);
            Num(MemberWage(op), rookiePay + SKILL.payRise[1]);
            Num(OperatorPace(s, s.forklifts["FL-01"]).drive, SKILL.pace[1]);
            Ok(s.notifications.Any(n => n.title == $"{op.name} is now Skilled"), "the promotion is announced");
        }

        [Fact(DisplayName = "quick learners and the training centre speed up experience")]
        public void QuickLearnersAndTheTrainingCentreSpeedUpExperience()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            CrewAs(s, 0, StaffTraitId.briskWalker);
            var crew = DayCrew(s, StaffRole.@operator);
            var a = crew[0];
            var b = crew[1];
            b.trait = StaffTraitId.quickLearner;
            // (their rest breaks taken already, so both hours are all at work: StaffBreaks, round 4)
            a.restedAt = b.restedAt = s.time;
            h.Run(HOUR);
            Ok(Math.Abs(b.xp - 2 * a.xp) < 0.05, $"quick learner {Js.Fixed(b.xp, 2)} h against {Js.Fixed(a.xp, 2)} h");
            s.upgrades[UpgradeId.trainingCentre] = 1;
            double before = a.xp;
            h.Run(HOUR);
            Ok(Math.Abs(a.xp - before - 1.5) < 0.05, $"with the training centre an hour counts as 1.5 ({Js.Fixed(a.xp - before, 2)})");
        }

        [Fact(DisplayName = "skilled operators unload a truck faster than rookies")]
        public void SkilledOperatorsUnloadATruckFasterThanRookies()
        {
            var rookie = Create();
            CrewAs(rookie.s, 0);
            var expert = Create();
            CrewAs(expert.s, SKILL.xpFor[2]);
            double slow = UnloadTime(rookie);
            double fast = UnloadTime(expert);
            Ok(fast < slow * 0.93, $"experts took {Js.Fixed(fast, 0)} s, rookies {Js.Fixed(slow, 0)} s");
        }

        [Fact(DisplayName = "operator traits change driving, fork work and the battery")]
        public void OperatorTraitsChangeDrivingForkWorkAndTheBattery()
        {
            var h = Create();
            var s = h.s;
            var f = s.forklifts["FL-01"];
            var d = DriverOf(s, f);
            d.xp = 0;
            d.trait = StaffTraitId.leadFoot;
            SamePace(OperatorPace(s, f), 1.1, 1, 1.1);
            d.trait = StaffTraitId.steadyHands;
            SamePace(OperatorPace(s, f), 1, 1.2, 1);
            d.trait = StaffTraitId.ecoDriver;
            Num(OperatorPace(s, f).drain, 0.75);
            // nobody aboard: the forklift as specified
            f.driverId = null;
            SamePace(OperatorPace(s, f), 1, 1, 1);
        }

        [Fact(DisplayName = "a quick or skilled dock checker speeds the pallets at their door")]
        public void AQuickOrSkilledDockCheckerSpeedsThePalletsAtTheirDoor()
        {
            var h = Create();
            var s = h.s;
            CrewAs(s, 0);
            var c = CheckerAt(s, "D1");
            Ok(c != null, "a checker stands at Dock 1");
            Num(DoorPace(s, "D1"), 1);
            Num(DoorPace(s, "D2"), 1, "no checker, no help");
            c.trait = StaffTraitId.quickCounter;
            c.xp = SKILL.xpFor[2];
            Num(DoorPace(s, "D1"), SKILL.pace[2] * 1.2);
        }

        [Fact(DisplayName = "a fast or skilled gate clerk checks trucks in sooner")]
        public void AFastOrSkilledGateClerkChecksTrucksInSooner()
        {
            var h = Create();
            var s = h.s;
            CrewAs(s, 0);
            Num(GateFactor(s), STAFF.gateOneClerk);
            var clerk = DayCrew(s, StaffRole.clerk)[0];
            clerk.trait = StaffTraitId.fastTypist;
            Num(GateFactor(s), STAFF.gateOneClerk / 1.25);
            clerk.trait = StaffTraitId.quickLearner;
            clerk.xp = SKILL.xpFor[2];
            Num(GateFactor(s), STAFF.gateOneClerk / SKILL.pace[2]);
        }

        [Fact(DisplayName = "training costs cash and moves someone up a level, cheaper with the training centre")]
        public void TrainingCostsCashAndMovesSomeoneUpALevelCheaperWithTheTrainingCentre()
        {
            var h = Create();
            var s = h.s;
            CrewAs(s, 0);
            var m = DayCrew(s, StaffRole.checker)[0];
            double cash = s.economy.cash;
            Num(TrainingCost(s, m) ?? double.NaN, SKILL.trainCost[1]);
            var r = h.cmd.TrainStaff(m.id);
            Ok(r.ok, r.message);
            Eq(SkillLevel(m.xp), 2);
            Num(s.economy.cash, cash - SKILL.trainCost[1]);
            Ok(s.economy.ledger.Any(e => e.label == $"Training: {m.name}"));
            s.upgrades[UpgradeId.trainingCentre] = 1;
            Num(TrainingCost(s, m) ?? double.NaN, SKILL.trainCost[2] * 0.75);
            r = h.cmd.TrainStaff(m.id);
            Ok(r.ok, r.message);
            Eq(SkillLevel(m.xp), 3);
            Eq(TrainingCost(s, m), null);
            Eq(h.cmd.TrainStaff(m.id).ok, false, "an expert has nothing left to learn");
            // not without the cash
            var other = DayCrew(s, StaffRole.checker)[1];
            s.economy.cash = 100;
            Eq(h.cmd.TrainStaff(other.id).ok, false);
            Eq(SkillLevel(other.xp), 1);
        }

        [Fact(DisplayName = "a whole shift can be trained at once")]
        public void AWholeShiftCanBeTrainedAtOnce()
        {
            var h = Create();
            var s = h.s;
            CrewAs(s, 0);
            var crew = Members(s).Filter(m => m.shift == ShiftId.night);
            crew[0].xp = SKILL.xpFor[1];
            double total = crew.Sum(m => TrainingCost(s, m).Value);
            Num(total, (crew.Count - 1) * SKILL.trainCost[1] + SKILL.trainCost[2]);
            double cash = s.economy.cash;
            var r = h.cmd.TrainShift(ShiftId.night);
            Ok(r.ok, r.message);
            Num(s.economy.cash, cash - total);
            Eq(SkillLevel(crew[0].xp), 3);
            Ok(crew.GetRange(1, crew.Count - 1).All(m => SkillLevel(m.xp) == 2));
            Ok(Members(s).Filter(m => m.shift == ShiftId.day).All(m => SkillLevel(m.xp) == 1), "other shifts are untouched");
        }

        [Fact(DisplayName = "the second training centre level has new hires start skilled")]
        public void TheSecondTrainingCentreLevelHasNewHiresStartSkilled()
        {
            var h = Create();
            var s = h.s;
            CrewAs(s, 0);
            s.upgrades[UpgradeId.trainingCentre] = 2;
            h.cmd.SetStaffCount(ShiftId.evening, FloorRole.clerk, 2);
            var hired = Members(s).Filter(m => m.shift == ShiftId.evening && m.role == StaffRole.clerk).Sorted((a, b) => string.CompareOrdinal(b.id, a.id))[0];
            Ok(SkillLevel(hired.xp) >= 2, "the new clerk is skilled");
        }

        [Fact(DisplayName = "cutting a shift keeps its most skilled people")]
        public void CuttingAShiftKeepsItsMostSkilledPeople()
        {
            var h = Create();
            var s = h.s;
            CrewAs(s, 0);
            var checkers = Members(s).Filter(m => m.shift == ShiftId.evening && m.role == StaffRole.checker);
            checkers[0].xp = SKILL.xpFor[2];
            checkers[1].xp = SKILL.xpFor[1];
            h.cmd.SetStaffCount(ShiftId.evening, FloorRole.checker, 2);
            // the rookie is let go (and stays on the books at home for a day)
            var left = Members(s).Filter(m => m.shift == ShiftId.evening && m.role == StaffRole.checker && !m.dismissed);
            var got = left.Map(m => m.id);
            got.SortOrdinal();
            var want = new List<string> { checkers[0].id, checkers[1].id };
            want.SortOrdinal();
            Assert.Equal(want, got);
        }

        [Fact(DisplayName = "a save from before traits gives everyone the trait their staff number brings")]
        public void ASaveFromBeforeTraitsGivesEveryoneTheTraitTheirStaffNumberBrings()
        {
            var h = Create();
            h.Run(20);
            var expected = new Dictionary<string, StaffTraitId>();
            foreach (var m in Members(h.s)) expected[m.id] = m.trait;
            var file = SaveJson(h.s);
            file["version"] = 6;
            foreach (var p in ((JObject)file["state"]["staff"]).Properties())
            {
                var m = (JObject)p.Value;
                m.Remove("trait");
                m.Remove("xp");
            }
            var s = Restore(file).state;
            foreach (var m in Members(s))
            {
                Eq(m.trait, expected[m.id], $"{m.id} keeps the trait their number brings");
                Num(m.xp, TRAIT_BY_ID[m.trait].startXp ?? 0);
            }
            // and it plays on
            var sim = new Simulation(s);
            for (int i = 0; i < 30 * 60; i++) sim.Tick();
            Ok(Members(sim.state).All(m => Js.Finite(m.xp)));
        }

        [Fact(DisplayName = "the roster prices each shift at what its people are paid")]
        public void TheRosterPricesEachShiftAtWhatItsPeopleArePaid()
        {
            var h = Create();
            var s = h.s;
            CrewAs(s, 0);
            var night = Members(s).Filter(m => m.shift == ShiftId.night);
            double rookies = night.Sum(m => WageRate(m.role, ShiftId.night));
            night[0].xp = SKILL.xpFor[2];
            double expert = night.Sum(m => MemberWage(m));
            Ok(Math.Abs(expert - rookies - SKILL.payRise[2] * 1.3) < 1e-9);
        }
    }
}
