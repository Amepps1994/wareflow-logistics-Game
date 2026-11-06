using System;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Group6Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/maintenance.test.ts: preventive forklift service (systems/maintenance). Not ported: "a forklift in for its
    /// service reads so everywhere, never as broken down: its line, its wait, the pins, orders", which reads the world's
    /// alert pins (render/worldMarkers alertPins) and the HUD's order check (components/hud/actions forkliftReady), both
    /// in the Unity game assembly (Game/WorldMarkers.cs, Game/HudSelectionFloor.cs) that the tests cannot reference.
    /// </summary>
    public class MaintenanceTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>A forklift with nothing to do: no job, no pallet, not in a lane.</summary>
        static Forklift FreeForklift(SimHarness h)
        {
            Forklift Free() => h.s.forklifts.Find(x => string.IsNullOrEmpty(x.taskId) && string.IsNullOrEmpty(x.carried) && x.locks.Count == 0 && string.IsNullOrEmpty(x.waitingFor) && x.brokenUntil <= h.s.time);
            // the opening's jobs done (quiet() stops new work)
            h.Run(60 * MIN, () => Free() != null);
            var f = Free();
            Assert.True(f != null, "a free forklift");
            return f;
        }

        [Fact(DisplayName = "with no service booked, nothing is drawn from the service stream and the game plays as before")]
        public void WithNoServiceBookedNothingIsDrawnFromTheServiceStreamAndTheGamePlaysAsBefore()
        {
            var a = new Simulation(InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 31, unit = false }));
            var b = new Simulation(InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 31, unit = false }));
            int rng = a.state.maintenance.rng;
            for (int i = 0; i < 6 * 360 * 30; i++)
            {
                a.Tick();
                b.Tick();
                if (i % 30 == 0) b.state.maintenance = Maintenance.EmptyMaintenance(b.state.seed);
                if (i % 60 == 0)
                {
                    a.DrainEffects();
                    b.DrainEffects();
                }
            }
            Assert.True(a.state.maintenance.rng == rng, "the stream never moved");
            Assert.Equal(Fingerprint(a.state), Fingerprint(Spread(b.state, "maintenance", a.state.maintenance)));
        }

        [Fact(DisplayName = "a service now: a free forklift goes off the floor for its time, at its price; then it is back and covered")]
        public void AServiceNowAFreeForkliftGoesOffTheFloorForItsTimeAtItsPrice()
        {
            var h = Create(start: "classic", seed: 3);
            Quiet(h.s);
            h.Run(30);
            var f = FreeForklift(h);
            double cash = h.s.economy.cash;
            var r = h.cmd.ForkliftService(f.id, false);
            Assert.True(r.ok, r.message);
            Assert.Equal(cash - SERVICE.feeNow, h.s.economy.cash);
            Assert.Equal($"Service {f.id}", h.s.economy.ledger.Last()?.label);
            Assert.True(Maintenance.InService(h.s, f));
            h.Run(1);
            Assert.Equal("In service", Describe.ForkliftStatusLabel(h.s, f));
            Assert.False(h.cmd.ForkliftService(f.id, false).ok, "not twice at once");
            h.Run(SERVICE.minutes * MIN + 2);
            Assert.False(Maintenance.InService(h.s, f));
            Assert.NotEqual(ForkliftStatus.broken, f.status);
            Assert.True(Maintenance.ServiceCovers(h.s, f));
            Assert.True(h.s.notifications.Any(n => n.title == $"{f.id} serviced"));
            h.Run(SERVICE.coverHours * 60 * MIN + 10);
            Assert.False(Maintenance.ServiceCovers(h.s, f), "the cover runs out");
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Fact(DisplayName = "a forklift on a job, with a pallet, in a lane or broken down is not taken off now; a night booking waits for it")]
        public void AForkliftOnAJobIsNotTakenOffNowANightBookingWaitsForIt()
        {
            var h = Create(start: "classic", seed: 3);
            h.Run(60);
            var busy = h.s.forklifts.Find(x => !string.IsNullOrEmpty(x.taskId));
            if (busy != null) Assert.False(h.cmd.ForkliftService(busy.id, false).ok, "on a job");
            var f = FreeForklift(h);
            f.brokenUntil = h.s.time + 50;
            Assert.Matches(new Regex("broken down"), h.cmd.ForkliftService(f.id, false).message);
            f.brokenUntil = 0;
            // booked for tonight: nothing until the night, then it starts at the night rate once free
            var r = h.cmd.ForkliftService(f.id, true);
            Assert.True(r.ok, r.message);
            Assert.False(h.cmd.ForkliftService(f.id, true).ok, "booked once");
            double at = f.serviceAt.Value;
            Assert.Equal(Maintenance.NextNight(h.s), at);
            double cash = h.s.economy.cash;
            h.Run(Math.Max(0, at - h.s.time - 5));
            Assert.False(Maintenance.InService(h.s, f), "not before the night");
            h.Run(4 * 60 * MIN, () => Maintenance.InService(h.s, f));
            Assert.True(Maintenance.InService(h.s, f), "it went in once it was night and it was free");
            Assert.True(h.s.economy.ledger.Any(l => l.label == $"Service {f.id} (night)" && l.amount == -SERVICE.feeNight));
            Assert.True(h.s.economy.cash < cash + 1e9);
            // cancel a booking
            var g = h.s.forklifts.Find(x => x.id != f.id);
            Assert.True(h.cmd.ForkliftService(g.id, true).ok);
            Assert.True(h.cmd.ForkliftCancelService(g.id).ok);
            Assert.Null(g.serviceAt);
            Assert.False(h.cmd.ForkliftCancelService(g.id).ok);
            Assert.False(h.cmd.ForkliftService("FL-99", false).ok, "unknown forklift");
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Fact(DisplayName = "a service never passes the credit line (which ends the run): refused now, and a night booking is called off, charging nothing")]
        public void AServiceNeverPassesTheCreditLine()
        {
            var h = Create(start: "classic", seed: 3);
            Quiet(h.s);
            h.Run(30);
            var f = FreeForklift(h);
            // a few dollars short of the fee in credit
            h.s.economy.cash = CREDIT_LIMIT + SERVICE.feeNow - 5;
            double cash = h.s.economy.cash;
            int lines = h.s.economy.ledger.Count;
            var r = h.cmd.ForkliftService(f.id, false);
            Assert.False(r.ok);
            Assert.Matches(new Regex("credit line"), r.message);
            Assert.True(h.s.economy.cash == cash, "nothing charged");
            Assert.Equal(lines, h.s.economy.ledger.Count);
            Assert.False(Maintenance.InService(h.s, f));
            // booked for tonight with too little credit for the night rate: called off when due, with a notice, nothing charged
            h.s.economy.cash = CREDIT_LIMIT + SERVICE.feeNight - 5;
            Assert.True(h.cmd.ForkliftService(f.id, true).ok, "a booking costs nothing yet");
            double at = f.serviceAt.Value;
            h.Run(Math.Max(0, at - h.s.time) + 4 * 60 * MIN, () => f.serviceAt == null || Maintenance.InService(h.s, f));
            Assert.False(Maintenance.InService(h.s, f), "not started");
            Assert.True(f.serviceAt == null, "called off");
            Assert.True(h.s.notifications.Any(n => n.title == $"{f.id}'s service called off" && Regex.IsMatch(n.body, "credit line")));
            Assert.True(!h.s.economy.ledger.GetRange(lines, h.s.economy.ledger.Count - lines).Any(l => l.label.StartsWith($"Service {f.id}", StringComparison.Ordinal)), "no fee in the ledger");
            Assert.Equal(MaintenanceKind.cancelled, h.s.maintenance.log.Last()?.kind);
            // with the credit for it, the same command goes through
            h.s.economy.cash = 20000;
            Assert.True(h.cmd.ForkliftService(f.id, false).ok);
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Fact(DisplayName = "a recent service catches about half the faults that fall on it, the same ones every time, and none after its cover")]
        public void ARecentServiceCatchesAboutHalfTheFaultsThatFallOnIt()
        {
            (double share, int rng, int log) CaughtShare()
            {
                var h = Create(start: "classic", seed: 11);
                Quiet(h.s);
                var f = h.s.forklifts.Values[0];
                f.servicedAt = h.s.time;
                int caught = 0;
                const int trials = 200;
                for (int k = 0; k < trials; k++) if (Maintenance.FaultCaught(h.Ctx(), f)) caught++;
                // past its cover: never
                f.servicedAt = h.s.time - (SERVICE.coverHours * 60 + 1) * MIN;
                for (int k = 0; k < 20; k++) Assert.False(Maintenance.FaultCaught(h.Ctx(), f));
                return (caught / (double)trials, h.s.maintenance.rng, h.s.maintenance.log.Count);
            }
            var a = CaughtShare();
            var b = CaughtShare();
            Assert.True(a.share > 0.38 && a.share < 0.62, $"about half caught ({Js.S(a.share)})");
            Assert.Equal(a, b); // the same seed catches the same faults
            Assert.True(a.log <= SERVICE.logSize);
            // and through the decision itself: a caught fault raises no breakdown card and leaves the forklift working
            var h = Create(start: "classic", seed: 5);
            Quiet(h.s);
            foreach (var f in h.s.forklifts.ValuesInPlace) f.servicedAt = h.s.time;
            int rngBefore = h.s.rng;
            int raised = 0;
            for (int k = 0; k < 20; k++)
            {
                var ev = EventSystem.TriggerEvent(h.Ctx(), EventKind.forkliftBreakdown);
                if (ev != null)
                {
                    raised++;
                    var f = h.s.forklifts[ev.data.forkliftId];
                    f.brokenUntil = 0;
                }
            }
            Assert.True(raised > 0 && raised < 20, $"some faults caught, some not ({raised} of 20 raised)");
            Assert.True(h.s.rng != rngBefore, "the game still drew the forklift it fell on");
        }

        [Fact(DisplayName = "saved and loaded: the service record and the forklift times carry over; a damaged one is cleaned")]
        public void SavedAndLoadedTheServiceRecordAndTheForkliftTimesCarryOver()
        {
            var h = Create(start: "classic", seed: 3);
            Quiet(h.s);
            var f = FreeForklift(h);
            Assert.True(h.cmd.ForkliftService(f.id, false).ok);
            var g = h.s.forklifts.Find(x => x.id != f.id);
            Assert.True(h.cmd.ForkliftService(g.id, true).ok);
            var file = SaveJson(h.s);
            var back = SaveSystem.RestoreSave(file.DeepClone());
            Assert.Equal(Stringify(h.s.maintenance), Stringify(back.state.maintenance));
            Assert.Equal(f.serviceUntil, back.state.forklifts[f.id].serviceUntil);
            Assert.Equal(g.serviceAt, back.state.forklifts[g.id].serviceAt);
            var bad = (JObject)file.DeepClone();
            bad["state"]["maintenance"] = new JObject { ["rng"] = "x", ["log"] = new JArray(new JObject { ["at"] = 1, ["forkliftId"] = "FL-01", ["kind"] = "odd" }, JValue.CreateNull()) };
            bad["state"]["forklifts"][f.id]["serviceUntil"] = "soon";
            var @fixed = SaveSystem.RestoreSave(bad);
            Assert.Empty(@fixed.state.maintenance.log);
            Assert.True(Js.Finite(@fixed.state.maintenance.rng));
            Assert.Null(@fixed.state.forklifts[f.id].serviceUntil);
            var old = (JObject)file.DeepClone();
            ((JObject)old["state"]).Remove("maintenance");
            Assert.Equal(Stringify(Maintenance.EmptyMaintenance(h.s.seed)), Stringify(SaveSystem.RestoreSave(old)?.state.maintenance));
        }

        [Fact(DisplayName = "the night window: from 22:00 to the early morning a night booking is due at once")]
        public void TheNightWindowFrom2200ToTheEarlyMorningANightBookingIsDueAtOnce()
        {
            var h = Create(start: "classic", seed: 3);
            Quiet(h.s);
            // 08:00 → tonight 22:00
            Assert.Equal(h.s.time + 14 * 60 * MIN, Maintenance.NextNight(h.s));
            h.Run(DAY_SIM_SECONDS / 24 * 15 - h.s.time); // 23:00
            Assert.Equal(h.s.time, Maintenance.NextNight(h.s));
        }
    }
}
