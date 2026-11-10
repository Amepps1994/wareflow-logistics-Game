using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Systems.StaffSystem;
using static WareFlow.Sim.Tests.Ported.Group1Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/staff.test.ts: shifts, crews, dock checkers, gate clerks, wages, the roster and old saves.</summary>
    public class StaffTests
    {
        const double HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>Sim time of a clock time on day 1 (a new game starts at 08:00).</summary>
        static double At(double h, double m = 0) => (h - 8) * HOUR + m * SIM_SECONDS_PER_GAME_MINUTE;

        static List<StaffMember> OnSite(GameState s) => Members(s).Filter(m => m.status != StaffStatus.offsite);

        /// <summary>No two people aboard one forklift, and every driver is the one on the forklift.</summary>
        static string OneDriverEach(GameState s)
        {
            var aboard = new Dictionary<string, string>();
            foreach (var m in Members(s))
            {
                if (!(m.post is PostForklift pf) || (m.status != StaffStatus.working && m.status != StaffStatus.handover)) continue;
                if (aboard.TryGetValue(pf.id, out var other)) return $"{pf.id}: {other} and {m.id}";
                aboard[pf.id] = m.id;
                if (s.forklifts[pf.id]?.driverId != m.id) return $"{m.id} thinks they drive {pf.id}";
            }
            return null;
        }

        [Fact(DisplayName = "shifts run 06–14, 14–22 and 22–06 with evening and night premiums")]
        public void ShiftsRunWithEveningAndNightPremiums()
        {
            Eq(ShiftAt(At(6)), ShiftId.day);
            Eq(ShiftAt(At(13, 59)), ShiftId.day);
            Eq(ShiftAt(At(14)), ShiftId.evening);
            Eq(ShiftAt(At(21, 59)), ShiftId.evening);
            Eq(ShiftAt(At(22)), ShiftId.night);
            Eq(ShiftAt(At(29, 59)), ShiftId.night); // 05:59 next day
            var next = NextShiftChange(At(8));
            Eq(next.shift, ShiftId.evening);
            Num(next.at, At(14));
            Num(WageRate(StaffRole.@operator, ShiftId.evening), WageRate(StaffRole.@operator, ShiftId.day) * 1.1);
            Num(WageRate(StaffRole.clerk, ShiftId.night), WageRate(StaffRole.clerk, ShiftId.day) * 1.3);
        }

        [Fact(DisplayName = "a new game starts with the day crew at work")]
        public void ANewGameStartsWithTheDayCrewAtWork()
        {
            var h = Create();
            var s = h.s;
            Eq(DriverOf(s, s.forklifts["FL-01"])?.name, "Dana Brooks");
            Eq(DriverOf(s, s.forklifts["FL-02"])?.name, "Leo Park");
            Ok(Crewed(s, s.forklifts["FL-01"]) && Crewed(s, s.forklifts["FL-02"]));
            Eq(ClerksAtGate(s), 1);
            Ok(CheckerAt(s, "D1") != null, "a checker stands at Dock 1, where a truck is loading");
            var here = OnSite(s);
            Ok(here.All(m => m.shift == ShiftId.day));
            Eq(here.Count, 2 + 3 + 1, "two operators, a checker for each of the three doors, one clerk");
            Eq(Members(s).Count, 3 * 6, "three crews on the payroll");
        }

        [Fact(DisplayName = "a forklift with nobody aboard takes no work and stays parked")]
        public void AForkliftWithNobodyAboardTakesNoWorkAndStaysParked()
        {
            var h = Create();
            var s = h.s;
            Ok(h.cmd.SetAutoCrew(false).ok);
            Ok(h.cmd.SetStaffCount(ShiftId.day, FloorRole.@operator, 1).ok);
            var f2 = s.forklifts["FL-02"];
            // Leo finishes the job in hand, parks and goes home
            Ok(h.Run(240, () => !Crewed(s, f2)), "FL-02 lost its operator");
            Eq(f2.@operator, "No operator");
            h.Run(3);
            double x = f2.x;
            double z = f2.z;
            int jobs = 0;
            h.Run(300, () =>
            {
                if (!string.IsNullOrEmpty(f2.taskId)) jobs++;
                return false;
            });
            Eq(jobs, 0, "no jobs for an uncrewed forklift");
            Ok(Math.Abs(f2.x - x) < 0.01 && Math.Abs(f2.z - z) < 0.01, "it did not move");
            Ok(!CanWork(s, f2));
            Eq(h.cmd.ForkliftCharge("FL-02").ok, false, "orders need an operator");
            // FL-01 carries on
            Ok(Crewed(s, s.forklifts["FL-01"]));
        }

        [Fact(DisplayName = "a forklift that finishes its charge with nobody aboard is free for the next operator")]
        public void AForkliftThatFinishesItsChargeWithNobodyAboardIsFreeForTheNextOperator()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var f = s.forklifts["FL-01"];
            f.battery = s.settings.chargeThreshold - 5;
            Ok(h.Run(120, () => f.status == ForkliftStatus.charging), $"plugged in ({f.status})");
            // its operator climbs off mid-charge (a shift change, say) and waits in the break area; the charge ends before they are back
            var m = DriverOf(s, f);
            f.driverId = null;
            f.@operator = "No operator";
            var seat = Walkways.BREAK_SLOTS[0];
            m.post = new PostBreak(0);
            m.status = StaffStatus.idle;
            m.path = new List<Vec2>();
            m.speed = 0;
            m.indoor = true;
            m.x = seat.x;
            m.z = seat.z;
            m.prevX = seat.x;
            m.prevZ = seat.z;
            f.battery = FORKLIFT.chargeTarget - 0.1;
            // it used to keep its finished charge steps with nobody to clear them, so the operator beside it waited for good
            Ok(h.Run(240, () => Crewed(s, f)), $"back aboard ({m.status}, steps {f.stepIndex}/{f.steps.Count})");
            Assert.Same(m, DriverOf(s, f));
            Ok(h.Run(10, () => f.steps.Count == 0), "its finished steps cleared");
        }

        /// <summary>Seconds from the first truck reversing onto a dock until it is unloaded.</summary>
        static double UnloadTime(SimHarness h)
        {
            Quiet(h.s);
            string id = "";
            double start = 0;
            h.Run(900, () =>
            {
                var t = id != "" ? h.s.trucks[id] : h.s.trucks.Find(x => x.direction == TruckDirection.inbound && (x.status == TruckStatus.unloading || x.status == TruckStatus.docking));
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

        [Fact(DisplayName = "without a dock checker each pallet at the door takes about 50 game seconds longer")]
        public void WithoutADockCheckerEachPalletAtTheDoorTakesAbout50GameSecondsLonger()
        {
            double withChecker = UnloadTime(Create());
            var h = Create();
            h.cmd.SetStaffCount(ShiftId.day, FloorRole.checker, 0);
            h.Run(1);
            double without = UnloadTime(h);
            int pallets = 6;
            Ok(without - withChecker > pallets * STAFF.paperworkSeconds * 0.6, $"unloading took {Js.Fixed(without, 0)}s without a checker, {Js.Fixed(withChecker, 0)}s with one");
        }

        /// <summary>Make everyone a rookie with a trait that does not change the pace of their work.</summary>
        static void Rookies(GameState s)
        {
            foreach (var m in Members(s))
            {
                m.trait = StaffTraitId.quickLearner;
                m.xp = 0;
            }
        }

        [Fact(DisplayName = "gate clerks set the check-in speed: kiosk, one clerk, fast lane")]
        public void GateClerksSetTheCheckInSpeed()
        {
            var h = Create();
            var s = h.s;
            Rookies(s);
            Num(GateFactor(s), 1);
            h.cmd.SetStaffCount(ShiftId.day, FloorRole.clerk, 0);
            h.Run(1);
            Eq(ClerksAtGate(s), 0);
            Num(GateFactor(s), STAFF.gateNoClerk);
            h.cmd.SetStaffCount(ShiftId.day, FloorRole.clerk, 2);
            Rookies(s);
            Ok(h.Run(240, () => ClerksAtGate(s) == 2), "two clerks walked in to the gate");
            Num(GateFactor(s), STAFF.gateTwoClerks);
        }

        [Fact(DisplayName = "at the shift change the evening crew takes over the forklifts without a gap in the work")]
        public void AtTheShiftChangeTheEveningCrewTakesOverTheForkliftsWithoutAGapInTheWork()
        {
            var h = Create();
            var s = h.s;
            h.Run(At(13, 30));
            var dayDrivers = s.forklifts.Values.Map(f => f.driverId);
            string problem = null;
            bool leftEarly = false;
            h.Run(At(14, 40) - s.time, () =>
            {
                problem ??= OneDriverEach(s);
                foreach (var m in Members(s))
                {
                    // nobody from the day crew walks out of a forklift before its relief is beside it
                    if (m.shift == ShiftId.day && m.role == StaffRole.@operator && m.status == StaffStatus.leaving && s.time < At(14)) leftEarly = true;
                }
                return false;
            });
            Eq(problem, null);
            Ok(!leftEarly, "nobody left before 14:00");
            foreach (var f in s.forklifts.Values)
            {
                var d = DriverOf(s, f);
                Ok(d != null && d.shift == ShiftId.evening, $"{f.id} is driven by the evening crew at {Format.ClockString(s.time)}");
                Ok(!dayDrivers.Contains(d.id));
            }
            Ok(OnSite(s).All(m => m.shift == ShiftId.evening || m.status == StaffStatus.leaving), "the day crew has gone home");
            double moves = s.forklifts.Values.Sum(f => f.movesToday);
            h.Run(HOUR);
            Ok(s.forklifts.Values.Sum(f => f.movesToday) > moves, "work goes on");
        }

        [Fact(DisplayName = "wages are paid by the hour for the people on site")]
        public void WagesArePaidByTheHourForThePeopleOnSite()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            h.Run(HOUR / 2);
            double before = s.staffing.wagesToday;
            h.Run(HOUR);
            double paid = s.staffing.wagesToday - before;
            double expected = OnSite(s).Sum(m => MemberWage(m));
            Ok(Math.Abs(paid - expected) < 1, $"paid ${Js.Fixed(paid, 2)}, expected ${Js.S(expected)}");
            Num(expected, ShiftWagePerHour(s, ShiftId.day), "only the day crew is paid at 09:00");
            Ok(s.economy.ledger.Any(e => e.label == "Wages"));
        }

        [Fact(DisplayName = "buying a forklift brings an operator in to drive it")]
        public void BuyingAForkliftBringsAnOperatorInToDriveIt()
        {
            var h = Create();
            var s = h.s;
            s.economy.cash += 50000;
            s.progress.level = 5;
            var r = h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            Ok(r.ok, r.message);
            var f3 = s.forklifts["FL-03"];
            Ok(!Crewed(s, f3));
            // the new operator walks in from the car park (about ten game minutes) and climbs aboard
            Ok(h.Run(15 * SIM_SECONDS_PER_GAME_MINUTE, () => Crewed(s, f3)), "an operator walked in and climbed aboard within a quarter of an hour");
            Eq(DriverOf(s, f3)?.shift, ShiftId.day);
        }

        [Fact(DisplayName = "a save from before staff existed gets the crew of the shift on duty")]
        public void ASaveFromBeforeStaffExistedGetsTheCrewOfTheShiftOnDuty()
        {
            var h = Create();
            h.Run(20);
            var file = SaveJson(h.s);
            var st = (JObject)file["state"];
            st.Remove("staff");
            st.Remove("staffing");
            foreach (var p in ((JObject)st["forklifts"]).Properties()) ((JObject)p.Value).Remove("driverId");
            var s = Restore(file).state;
            foreach (var f in s.forklifts.Values) Ok(Crewed(s, f), $"{f.id} crewed");
            Eq(ClerksAtGate(s), 1);
            Eq(s.staffing.roster.counts[ShiftId.night][FloorRole.checker], 3);
            // and it plays on
            var sim = new Simulation(s);
            for (int i = 0; i < 30 * 60; i++) sim.Tick();
            Ok(sim.state.forklifts.Values.All(f => Crewed(sim.state, f)));
        }

        [Fact(DisplayName = "a newly opened site starts with its crew at work")]
        public void ANewlyOpenedSiteStartsWithItsCrewAtWork()
        {
            var h = Create();
            var s = h.s;
            s.progress.level = 2;
            s.economy.cash = 100000;
            var net = new Network(new[] { s });
            var r = net.OpenSite("riverside");
            Ok(r.ok, r.message);
            var rs = net.sites["riverside"].state;
            Ok(rs.forklifts.Values.All(f => Crewed(rs, f)));
            Eq(ClerksAtGate(rs), 1);
            Eq(rs.staffing.roster.counts[ShiftId.day][FloorRole.checker], rs.docks.Count, "a checker for each of its doors");
        }

        [Fact(DisplayName = "cutting an off-duty shift keeps the people on the books; enlarging it again brings back the most experienced, not a rookie")]
        public void CuttingAnOffDutyShiftKeepsThePeopleOnTheBooksEnlargingItAgainBringsBackTheMostExperienced()
        {
            var h = Create();
            var s = h.s;
            // (round 5: the cycle counts switched off: with them, a forklift out on a count crossed the walkway as the
            // evening crew came in at 14:00 and struck one of the two this test expects to walk in)
            Ok(h.cmd.SetCycleCounts(false).ok);
            // 08:00: the evening crew is at home, all rookies
            List<StaffMember> Evening() => Members(s).Filter(m => m.shift == ShiftId.evening && m.role == StaffRole.checker).Sorted((a, b) => string.CompareOrdinal(a.id, b.id));
            var ev = Evening();
            var first = ev[0];
            var second = ev[1];
            var third = ev[2];
            Eq(Evening().Count, 3);
            Ok(Evening().All(m => m.status == StaffStatus.offsite));
            foreach (var m in Evening()) m.xp = 0;
            int payroll = Members(s).Count;
            int seq = s.staffing.seq;
            Ok(h.cmd.SetStaffCount(ShiftId.evening, FloorRole.checker, 1).ok);
            // the two newest were let go, but nobody was struck off
            Assert.Equal(new List<string> { second.id, third.id }, Evening().Filter(m => m.dismissed).Map(m => m.id));
            Ok(!first.dismissed);
            Num(second.dismissedAt, s.time);
            Eq(Members(s).Count, payroll);
            h.Run(60);
            Ok(Evening().All(m => m.status == StaffStatus.offsite), "nobody was called in");
            // one more: the expert among those let go comes back, nobody new is hired
            third.xp = SKILL.xpFor[2];
            Ok(h.cmd.SetStaffCount(ShiftId.evening, FloorRole.checker, 2).ok);
            Ok(!third.dismissed && third.dismissedAt < 0, $"{third.name} is back on the roster");
            Ok(second.dismissed);
            Eq(s.staffing.seq, seq, "nobody new was hired");
            Eq(Members(s).Count, payroll);
            // and it is those two who walk in for the evening shift
            h.Run(At(14, 30) - s.time);
            Assert.Equal(new List<string> { first.id, third.id }, Evening().Filter(m => m.status != StaffStatus.offsite).Map(m => m.id));
        }

        [Fact(DisplayName = "someone let go on duty goes home, stays on the books and is called back if the count goes up again")]
        public void SomeoneLetGoOnDutyGoesHomeStaysOnTheBooksAndIsCalledBack()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            Ok(h.cmd.SetStaffCount(ShiftId.day, FloorRole.checker, 2).ok);
            var gone = Members(s).FindFirst(m => m.shift == ShiftId.day && m.role == StaffRole.checker && m.dismissed);
            Ok(gone != null, "one checker was let go");
            Ok(h.Run(20 * SIM_SECONDS_PER_GAME_MINUTE, () => gone.status == StaffStatus.offsite), "they walked home");
            Assert.Same(gone, s.staff[gone.id]); // still on the books
            Ok(gone.dismissed);
            Ok(h.cmd.SetStaffCount(ShiftId.day, FloorRole.checker, 3).ok);
            Ok(!gone.dismissed);
            // the same person walks back in (and waits in the break area until a door needs them)
            Ok(h.Run(20 * SIM_SECONDS_PER_GAME_MINUTE, () => gone.status != StaffStatus.offsite), "the same person came back");
            Ok(gone.onSiteSince >= 0 && Members(s).Count(m => m.shift == ShiftId.day && m.role == StaffRole.checker && !m.dismissed) == 3);
        }

        [Fact(DisplayName = "someone let go is struck off after a day at home")]
        public void SomeoneLetGoIsStruckOffAfterADayAtHome()
        {
            var h = Create();
            var s = h.s;
            Ok(h.cmd.SetStaffCount(ShiftId.night, FloorRole.clerk, 0).ok);
            var m = Members(s).FindFirst(x => x.shift == ShiftId.night && x.role == StaffRole.clerk);
            Ok(m.dismissed && m.status == StaffStatus.offsite);
            h.Run(HOUR);
            Assert.Same(m, s.staff[m.id]); // still on the books an hour later
            m.dismissedAt -= STAFF.rehireHours * HOUR; // let go a day ago
            h.Run(1);
            Ok(s.staff[m.id] == null, "struck off");
            Ok(!Members(s).Contains(m));
            // a save from before people let go stayed on the books loads with nobody let go, and someone let go in it
            // (still walking out) gets the same day of grace from the moment it loads
            var file = SaveJson(s);
            var staff = (JObject)file["state"]["staff"];
            foreach (var p in staff.Properties()) ((JObject)p.Value).Remove("dismissedAt");
            var leaving = (JObject)staff.Properties().FindFirst(_ => true).Value;
            leaving["dismissed"] = true;
            var restored = Restore(file).state;
            double fileTime = (double)file["state"]["time"];
            foreach (var v in restored.staff.Values) Num(v.dismissedAt, v.dismissed ? fileTime : -1, v.name);
            Ok(restored.staff.Values.Any(v => v.dismissed), "the one walking out is still on the books");
        }

        [Fact(DisplayName = "a forklift nobody drives on the next shift is unplugged and parked at the change, so the chargers stay free for the crew")]
        public void AForkliftNobodyDrivesOnTheNextShiftIsUnpluggedAndParkedAtTheChange()
        {
            // with crews set by hand, one evening operator for the two forklifts: one forklift stands without an operator all evening
            var h = Create();
            var s = h.s;
            Quiet(s);
            // (round 5: the cycle counts switched off, so the forklifts stand idle with full batteries at 13:40 as the
            // original's set-up has them; counting in the quiet hours would have them on the chargers already)
            Ok(h.cmd.SetCycleCounts(false).ok);
            Ok(h.cmd.SetAutoCrew(false).ok);
            Ok(h.cmd.SetStaffCount(ShiftId.evening, FloorRole.@operator, 1).ok);
            h.Run(At(13, 40));
            // both day drivers plug in near the end of the shift, one mid-charge at the change
            var fl = s.forklifts.Values;
            var chargers = s.chargers.Keys;
            Ok(fl.Count >= 2 && chargers.Count >= 2, "the set-up: two forklifts and two chargers");
            var a = fl[0];
            var b = fl[1];
            a.battery = 50;
            b.battery = 95;
            Ok(ForkliftSystem.SendToCharger(h.Ctx(), a, chargers[0]), "plugged in");
            Ok(ForkliftSystem.SendToCharger(h.Ctx(), b, chargers[1]), "plugged in");
            h.Run(At(15) - s.time);
            var idle = s.forklifts.Values.Filter(f => !Crewed(s, f));
            Eq(idle.Count, 1, "one forklift without an operator this evening");
            var fk = idle[0];
            // it used to stay plugged in all shift with nobody to drive it off
            Eq(fk.chargerId, null, $"{fk.id} is off the charger");
            Ok(s.chargers.Values.All(c => c.forkliftId != fk.id), "no charger booked for it");
            Ok(!string.IsNullOrEmpty(fk.parkedAt), $"{fk.id} parked in a bay");
            // a charge that was under way at the change was finished first
            Ok(fk.battery >= 90, $"{fk.id} at {Js.S(JsMath.Round(fk.battery))}%");
            // the operator on shift has the chargers to themselves
            foreach (var c in s.chargers.Values) if (!string.IsNullOrEmpty(c.forkliftId)) Ok(Crewed(s, s.forklifts[c.forkliftId]), $"{c.id} held by a crewed forklift");
        }

        [Fact(DisplayName = "a forklift with relief coming is handed over at the charger, as before")]
        public void AForkliftWithReliefComingIsHandedOverAtTheChargerAsBefore()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            // (round 5: the cycle counts switched off, so the forklifts stand idle with full batteries at 13:40 as the
            // original's set-up has them; counting in the quiet hours would have them on the chargers already)
            Ok(h.cmd.SetCycleCounts(false).ok);
            h.Run(At(13, 40));
            var f = s.forklifts.Values[0];
            string c = s.chargers.Keys[0];
            f.battery = 50;
            Ok(ForkliftSystem.SendToCharger(h.Ctx(), f, c));
            h.Run(At(14, 40) - s.time);
            Eq(DriverOf(s, f)?.shift, ShiftId.evening, "the evening operator took it over");
        }
    }
}
