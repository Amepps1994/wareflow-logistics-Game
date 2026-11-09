using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Depth
{
    /// <summary>
    /// Forklift wear (the proposal's deeper-management item 13): older, harder-worked forklifts break down more; a service
    /// puts the wear back to nothing; age only a new forklift mends.
    /// </summary>
    public class ForkliftWearTests
    {
        const double HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

        [Fact(DisplayName = "a forklift short of 80 busy hours since its service and under 20 days old never wears, and nothing is drawn")]
        public void ShortOfTheOnsetsNothingIsDrawn()
        {
            var h = Create();
            Quiet(h.s);
            var f = h.s.forklifts.Values[0];
            f.busyTime = 79 * HOUR;
            f.totalTime = 19 * DAY_SIM_SECONDS;
            Assert.Equal(0, Maintenance.WearHazard(f));
            int rng = h.s.maintenance.rng;
            for (int i = 0; i < 50; i++) Maintenance.WearCheck(h.Ctx());
            Assert.Equal(rng, h.s.maintenance.rng);
            Assert.Empty(h.s.events);
        }

        [Fact(DisplayName = "the chance grows with the busy hours past the onset and with the days past twenty, up to its most")]
        public void TheChanceGrows()
        {
            var f = Create().s.forklifts.Values[0];
            f.busyTime = (WEAR.onsetHours + 20) * HOUR;
            Assert.Equal(2 * WEAR.perTenHours, Maintenance.WearHazard(f), 9);
            f.totalTime = (WEAR.ageOnsetDays + 10) * DAY_SIM_SECONDS;
            Assert.Equal(2 * WEAR.perTenHours + 10 * WEAR.perAgeDay, Maintenance.WearHazard(f), 9);
            f.busyTime = 1000 * HOUR;
            Assert.Equal(WEAR.maxPerHour, Maintenance.WearHazard(f), 9);
        }

        [Fact(DisplayName = "a worn forklift's part fails in time: the breakdown card says it was wear, and the service log notes it")]
        public void AWornPartFails()
        {
            var h = Create();
            Quiet(h.s);
            var f = h.s.forklifts.Values[0];
            f.busyTime = 200 * HOUR;
            GameEvent card = null;
            for (int i = 0; i < 400 && card == null; i++)
            {
                Maintenance.WearCheck(h.Ctx());
                card = h.s.events.FirstOrDefault(e => !e.resolved);
            }
            Assert.NotNull(card);
            Assert.Equal(EventKind.forkliftBreakdown, card.kind);
            Assert.Equal(f.id, card.data.forkliftId);
            Assert.Contains("worn part fail after 200 busy hours since it was new", card.message);
            Assert.True(f.brokenUntil > h.s.time);
            Assert.Contains(h.s.maintenance.log, e => e.kind == MaintenanceKind.worn && e.forkliftId == f.id);
            // nothing more while the card is open
            int rng = h.s.maintenance.rng;
            Maintenance.WearCheck(h.Ctx());
            Assert.Equal(rng, h.s.maintenance.rng);
        }

        [Fact(DisplayName = "a service puts its wear back to nothing, and the panel says so")]
        public void AServiceMendsTheWear()
        {
            var h = Create();
            Quiet(h.s);
            var f = h.s.forklifts.Values.First(x => Maintenance.ServiceBlock(h.s, x) == null);
            f.busyTime = 130 * HOUR;
            Assert.True(Maintenance.Worn(f));
            Assert.Contains("130 busy hours since it was new: a worn part may fail any hour now", Maintenance.WearLine(h.s, f));
            Assert.True(Maintenance.ServiceForklift(h.Ctx(), f.id, false).ok);
            Assert.Equal(f.busyTime, f.serviceBusy);
            Assert.Equal(0, Maintenance.WearHours(f));
            Assert.False(Maintenance.Worn(f));
            Assert.Equal("0 busy hours since its last service: a worn part may fail from 80.", Maintenance.WearLine(h.s, f));
            // kept in the save
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null))).state;
            Assert.Equal(f.serviceBusy, back.forklifts[f.id].serviceBusy);
        }

        [Fact(DisplayName = "age adds to the chance once a forklift is twenty days old, and the panel names it")]
        public void AgeAdds()
        {
            var h = Create();
            var f = h.s.forklifts.Values[0];
            f.totalTime = 25 * DAY_SIM_SECONDS;
            Assert.True(Maintenance.WearHazard(f) > 0);
            Assert.True(Maintenance.Worn(f));
            Assert.Contains("25 days old: age adds to the chance, which only a new forklift mends.", Maintenance.WearLine(h.s, f));
        }
    }
}
