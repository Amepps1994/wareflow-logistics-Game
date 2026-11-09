using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Warnings;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Gameplay2
{
    /// <summary>
    /// Incidents you can see coming (the proposal's gameplay item 11): a sick call before a shift, works at a dock door and
    /// a power limit, each told on a card ahead of time with a paid way round it and a free default.
    /// </summary>
    public class WarningsTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MIN;

        /// <summary>A quiet classic game with a warned incident of `kind` starting `lead` game minutes after the card goes up.</summary>
        static (Ported.SimHarness h, WarnedIncident w) With(EventKind kind, double startHour, double minutes, double leadMinutes)
        {
            var h = Create();
            Quiet(h.s);
            double at = WarningSystem.TimeAt(1, startHour);
            var w = new WarnedIncident { id = "WN-T", kind = kind, day = 1, phase = WarnPhase.planned, at = at, until = at + minutes * MIN, warnAt = at - leadMinutes * MIN };
            if (kind == EventKind.sickCall) w.shift = Staff.ShiftAt(at + 1);
            h.s.warnings = new WarningBook { list = new List<WarnedIncident> { w } };
            return (h, w);
        }

        static GameEvent OpenCard(Ported.SimHarness h) => h.s.events.FirstOrDefault(e => !e.resolved);

        [Fact(DisplayName = "nothing is planned before day 4; a day's plan is the same from the same seed and day, and a day without one leaves nothing in the state")]
        public void PlanningIsFixedBySeedAndDay()
        {
            var a = Create();
            var b = Create();
            for (int day = 1; day < WARN.firstDay; day++) Assert.Null(WarningSystem.Plan(a.Ctx(), day));
            Assert.Null(a.s.warnings);
            int planned = 0;
            var kinds = new HashSet<EventKind>();
            for (int day = WARN.firstDay; day < WARN.firstDay + 60; day++)
            {
                var x = WarningSystem.Plan(a.Ctx(), day);
                var y = WarningSystem.Plan(b.Ctx(), day);
                Assert.Equal(x == null, y == null);
                if (x == null) continue;
                planned++;
                kinds.Add(x.kind);
                Assert.Equal(x.kind, y.kind);
                Assert.Equal(x.at, y.at);
                Assert.Equal(x.until, y.until);
                Assert.True(x.warnAt < x.at && x.at < x.until);
                // planned again the same day: nothing more
                Assert.Null(WarningSystem.Plan(a.Ctx(), day));
            }
            // about one day in two, of every kind
            Assert.InRange(planned, 18, 42);
            Assert.Equal(3, kinds.Count);
            // and the game's own random stream is untouched
            Assert.Equal(Create().s.rng, a.s.rng);
        }

        [Fact(DisplayName = "the difficulty's card spacing makes them rarer on Relaxed and more common on Demanding")]
        public void DifficultySpacesThem()
        {
            int Count(Difficulty? d)
            {
                var h = Create();
                h.s.progress.difficulty = d;
                int n = 0;
                for (int day = WARN.firstDay; day < WARN.firstDay + 200; day++) if (WarningSystem.Plan(h.Ctx(), day) != null) n++;
                return n;
            }
            Assert.True(Count(Difficulty.relaxed) < Count(null));
            Assert.True(Count(null) < Count(Difficulty.demanding));
        }

        [Fact(DisplayName = "a sick call: the card goes up ahead of the shift, the sick stay at home and the shift runs short, then they are back")]
        public void ASickCallRunsTheShiftShort()
        {
            var (h, w) = With(EventKind.sickCall, 14, 8 * 60, WARN.sickLeadMinutes);
            int operators = StaffSystem.Wanted(h.s, ShiftId.evening, StaffRole.@operator);
            Assert.True(h.Run(6 * HOUR, () => OpenCard(h) != null));
            var card = OpenCard(h);
            Assert.Equal(EventKind.sickCall, card.kind);
            Assert.Equal("short", card.defaultOption);
            Assert.True(Math.Abs(h.s.time - w.warnAt) < 1);
            var sick = w.staffIds.Select(id => h.s.staff[id]).ToList();
            Assert.NotEmpty(sick);
            Assert.All(sick, m => Assert.Equal(ShiftId.evening, m.shift));
            Assert.Contains(sick[0].name, card.message);
            Assert.True(h.cmd.ResolveEvent(card.id, "short").ok);
            // the evening crew comes in without them, and the roster hires nobody in their place
            h.Run(w.at - h.s.time + 30 * MIN);
            Assert.All(sick, m => Assert.Equal(StaffStatus.offsite, m.status));
            Assert.All(sick, m => Assert.StartsWith("Off sick", StaffSystem.StaffActivity(h.s, m)));
            Assert.Equal(operators, StaffSystem.Wanted(h.s, ShiftId.evening, StaffRole.@operator));
            Assert.Contains(StaffViews.View(h.s).issues, i => i.key == $"sick:{sick[0].id}" && i.text.Contains("runs one short"));
            Assert.Contains(h.s.notifications, n => n.title.StartsWith("Evening shift") && n.title.EndsWith("short"));
            // the shift over, the sick call is too: nothing is left of it
            h.Run(w.until - h.s.time + 60);
            Assert.Null(h.s.warnings);
            Assert.All(sick, m => Assert.Null(m.offUntil));
        }

        [Fact(DisplayName = "agency cover for a sick call: the call-out fee is paid, temps stand in for the shift and go when it ends")]
        public void AgencyCoverStandsIn()
        {
            var (h, w) = With(EventKind.sickCall, 14, 8 * 60, WARN.sickLeadMinutes);
            Assert.True(h.Run(6 * HOUR, () => OpenCard(h) != null));
            var card = OpenCard(h);
            int n = w.staffIds.Count;
            double cash = h.s.economy.cash;
            Assert.True(h.cmd.ResolveEvent(card.id, "cover").ok);
            Assert.Equal(cash - WARN.coverFee * n, h.s.economy.cash, 6);
            Assert.Contains(h.s.economy.ledger, e => e.label == "Agency cover: evening shift" && e.kind == LedgerKind.fee);
            var temps = h.s.staff.Values.Where(m => m.agency == true && m.shift == ShiftId.evening).ToList();
            Assert.Equal(n, temps.Count);
            h.Run(w.at - h.s.time + 30 * MIN);
            Assert.All(temps, m => Assert.NotEqual(StaffStatus.offsite, m.status));
            Assert.Contains(StaffViews.View(h.s).issues, i => i.key.StartsWith("sick:") && i.text.Contains("agency temp stands in"));
            // the cover ends with the shift: the temps are off the roster and go home
            h.Run(w.until - h.s.time + 60);
            Assert.Null(h.s.staffing.cover);
            Assert.All(temps, m => Assert.True(m.dismissed || h.s.staff[m.id] == null));
        }

        [Fact(DisplayName = "works at a dock door: no new truck from 20 minutes before, the door shuts for its length, no repair crew, then it opens")]
        public void DockWorksShutTheDoor()
        {
            var (h, w) = With(EventKind.dockWorks, 11, 60, WARN.worksLeadMinutes);
            Assert.True(h.Run(6 * HOUR, () => OpenCard(h) != null));
            var card = OpenCard(h);
            Assert.Equal(EventKind.dockWorks, card.kind);
            var d = h.s.docks[w.dockId];
            Assert.NotNull(d);
            Assert.Equal(EntityKind.dock, card.entity.kind);
            Assert.True(h.cmd.ResolveEvent(card.id, "allow").ok);
            Assert.False(WarningSystem.KeepClear(h.s, d));
            h.Run(w.at - WARN.worksKeepClearMinutes * MIN - h.s.time + 1);
            Assert.True(WarningSystem.KeepClear(h.s, d));
            // its time: the door shuts (nothing is at it in a quiet game)
            h.Run(w.at - h.s.time + 1);
            Assert.Equal(DockStatus.offline, d.status);
            Assert.Equal(w.id, d.works);
            Assert.Equal(w.at + 60 * MIN, d.offlineUntil, 0);
            Assert.False(h.cmd.RepairDock(d.id).ok);
            Assert.Contains(h.s.notifications, x => x.title == $"Works at {Layout.Site.DockName(d)}");
            Assert.Contains(Views.Bottlenecks(h.s), b => b.id == $"off:{d.id}" && b.detail.StartsWith("Works at the door"));
            h.Run(61 * MIN);
            Assert.NotEqual(DockStatus.offline, d.status);
            Assert.Null(d.works);
            Assert.Null(h.s.warnings);
            Assert.Contains(h.s.notifications, x => x.body == "The contractor has finished the works at the door.");
        }

        [Fact(DisplayName = "works moved to the night: the fee is paid and the door stays open")]
        public void DockWorksMoved()
        {
            var (h, w) = With(EventKind.dockWorks, 11, 60, WARN.worksLeadMinutes);
            Assert.True(h.Run(6 * HOUR, () => OpenCard(h) != null));
            var card = OpenCard(h);
            double cash = h.s.economy.cash;
            double cost = card.options.First(o => o.id == "move").cost.Value;
            Assert.Equal(WARN.worksMoveCost, cost);
            Assert.True(h.cmd.ResolveEvent(card.id, "move").ok);
            Assert.Equal(cash - cost, h.s.economy.cash, 6);
            h.Run(w.at - h.s.time + 10 * MIN);
            Assert.All(h.s.docks.Values, d => Assert.Null(d.works));
            Assert.All(h.s.docks.Values, d => Assert.NotEqual(DockStatus.offline, d.status));
            Assert.Null(h.s.warnings);
        }

        [Fact(DisplayName = "works due at a door with a truck at it wait for it to leave, at most half an hour")]
        public void DockWorksWaitForTheTruck()
        {
            var (h, w) = With(EventKind.dockWorks, 11, 60, WARN.worksLeadMinutes);
            Assert.True(h.Run(6 * HOUR, () => OpenCard(h) != null));
            var card = OpenCard(h);
            Assert.True(h.cmd.ResolveEvent(card.id, "allow").ok);
            var d = h.s.docks[w.dockId];
            h.Run(w.at - h.s.time - 1);
            // a truck at the door as the works come due (placed there for the test)
            string sid = ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { etaMinutes = 600 });
            var t = h.s.trucks.Values.First(x => x.shipmentId == sid);
            d.truckId = t.id;
            h.Run(2);
            Assert.Equal(WarnPhase.due, w.phase);
            Assert.NotEqual(DockStatus.offline, d.status);
            h.Run(WARN.worksWaitMinutes * MIN);
            Assert.Equal(DockStatus.offline, d.status);
            Assert.Contains(h.s.notifications, x => x.body.Contains($"{t.id} waits at the door under them"));
        }

        [Fact(DisplayName = "a power limit: the chargers run at a third under it, a generator keeps their rate, and topping up raises the threshold until it starts")]
        public void PowerLimitSlowsTheChargers()
        {
            var (h, w) = With(EventKind.powerLimit, 12, 90, WARN.powerLeadMinutes);
            double rate = h.Ctx().mods.chargeRate;
            Assert.True(h.Run(6 * HOUR, () => OpenCard(h) != null));
            var card = OpenCard(h);
            Assert.Equal(new[] { "generator", "topup", "ride" }, card.options.Select(o => o.id));
            Assert.True(h.cmd.ResolveEvent(card.id, "topup").ok);
            Assert.Equal(WARN.topUpTo, WarningSystem.ChargeThreshold(h.s));
            h.Run(w.at - h.s.time + 1);
            Assert.Equal(h.s.settings.chargeThreshold, WarningSystem.ChargeThreshold(h.s));
            Assert.Equal(rate * WARN.powerFactor, h.Ctx().mods.chargeRate, 9);
            h.Run(w.until - h.s.time + 1);
            Assert.Equal(rate, h.Ctx().mods.chargeRate, 9);
            Assert.Null(h.s.warnings);

            var (g, v) = With(EventKind.powerLimit, 12, 90, WARN.powerLeadMinutes);
            Assert.True(g.Run(6 * HOUR, () => OpenCard(g) != null));
            double cash = g.s.economy.cash;
            Assert.True(g.cmd.ResolveEvent(OpenCard(g).id, "generator").ok);
            Assert.Equal(cash - WARN.generatorCost, g.s.economy.cash, 6);
            g.Run(v.at - g.s.time + 1);
            Assert.Equal(rate, g.Ctx().mods.chargeRate, 9);
        }

        [Fact(DisplayName = "Needs attention names what is coming once its card is answered, and a limit under way")]
        public void NeedsAttentionNamesIt()
        {
            var (h, w) = With(EventKind.powerLimit, 12, 90, WARN.powerLeadMinutes);
            Assert.DoesNotContain(Views.Bottlenecks(h.s), b => b.id == "warn:WN-T");
            Assert.True(h.Run(6 * HOUR, () => OpenCard(h) != null));
            Assert.True(h.cmd.ResolveEvent(OpenCard(h).id, "ride").ok);
            var coming = Views.Bottlenecks(h.s).First(b => b.id == "warn:WN-T");
            Assert.Equal("Power limit 12:00–13:30", coming.title);
            h.Run(w.at - h.s.time + 1);
            var on = Views.Bottlenecks(h.s).First(b => b.id == "warn:WN-T");
            Assert.Equal("Power limit", on.title);
            Assert.Equal("Chargers at 33% of their rate until 13:30.", on.detail);

            var (g, v) = With(EventKind.sickCall, 14, 8 * 60, WARN.sickLeadMinutes);
            Assert.True(g.Run(6 * HOUR, () => OpenCard(g) != null));
            Assert.True(g.cmd.ResolveEvent(OpenCard(g).id, "short").ok);
            var sick = Views.Bottlenecks(g.s).First(b => b.id == "warn:WN-T");
            Assert.StartsWith($"Evening shift: {v.staffIds.Count} off sick from 14:00", sick.title);
            Assert.True(sick.staff);
        }

        [Fact(DisplayName = "the developer tools tell each kind now: its card goes up at once, and the career is marked")]
        public void DeveloperToolsTellThemNow()
        {
            foreach (var kind in new[] { EventKind.sickCall, EventKind.dockWorks, EventKind.powerLimit })
            {
                var h = Create();
                Quiet(h.s);
                var r = h.cmd.Debug.WarnNow(kind);
                Assert.True(r.ok, r.message);
                Assert.Equal(kind, OpenCard(h).kind);
                Assert.True(h.s.progress.devToolsUsed);
                var w = h.s.warnings.list.Single();
                Assert.Equal(WarnPhase.warned, w.phase);
                Assert.True(w.at - h.s.time >= WARN.minLeadMinutes * MIN);
            }
        }

        [Fact(DisplayName = "two told in the same tick keep their own ids, and each card's answer goes to its own incident")]
        public void TwoInOneTick()
        {
            var h = Create();
            Quiet(h.s);
            Assert.True(h.cmd.Debug.WarnNow(EventKind.dockWorks).ok);
            Assert.True(h.cmd.ResolveEvent(OpenCard(h).id, "allow").ok);
            Assert.True(h.cmd.Debug.WarnNow(EventKind.powerLimit).ok);
            Assert.True(h.cmd.ResolveEvent(OpenCard(h).id, "topup").ok);
            var list = h.s.warnings.list;
            Assert.Equal(2, list.Select(w => w.id).Distinct().Count());
            Assert.Equal("allow", list.Single(w => w.kind == EventKind.dockWorks).choice);
            Assert.Equal("topup", list.Single(w => w.kind == EventKind.powerLimit).choice);
        }

        [Fact(DisplayName = "a card left alone takes its free default when its time comes")]
        public void TheDefaultApplies()
        {
            var (h, w) = With(EventKind.powerLimit, 12, 90, WARN.powerLeadMinutes);
            Assert.True(h.Run(6 * HOUR, () => OpenCard(h) != null));
            var card = OpenCard(h);
            // held open past its timer, as at a site in the background
            card.expiresAt = 1e12;
            h.Run(w.at - h.s.time + 1);
            Assert.True(card.resolved);
            Assert.Equal("ride", card.chosen);
            Assert.Equal(WarnPhase.on, w.phase);
        }

        [Fact(DisplayName = "a card held back by another decision waits, and the incident is dropped when it can no longer be told 20 minutes ahead")]
        public void HeldBackThenDropped()
        {
            var (h, w) = With(EventKind.sickCall, 14, 8 * 60, WARN.sickLeadMinutes);
            h.Run(w.warnAt - h.s.time - 10);
            var other = EventSystem.TriggerEvent(h.Ctx(), EventKind.peakSurge);
            Assert.NotNull(other);
            other.expiresAt = 1e12;
            h.Run(w.at - h.s.time - 10 * MIN);
            Assert.Null(h.s.warnings);
            Assert.DoesNotContain(h.s.events, e => e.kind == EventKind.sickCall);
            Assert.All(h.s.staff.Values, m => Assert.Null(m.offUntil));
        }

        [Fact(DisplayName = "a warning coming and a sick call under way are kept in the save; a game without any writes neither")]
        public void KeptInTheSave()
        {
            var (h, w) = With(EventKind.sickCall, 14, 8 * 60, WARN.sickLeadMinutes);
            string none = SaveSystem.Serialize(SaveSystem.MakeSaveFile(Create().s, null));
            Assert.DoesNotContain("\"warnings\"", none);
            Assert.DoesNotContain("\"offUntil\"", none);
            Assert.DoesNotContain("\"cover\"", none);
            Assert.True(h.Run(6 * HOUR, () => OpenCard(h) != null));
            Assert.True(h.cmd.ResolveEvent(OpenCard(h).id, "cover").ok);
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null))).state;
            Assert.Equal(WarnPhase.warned, back.warnings.list[0].phase);
            Assert.Equal("cover", back.warnings.list[0].choice);
            Assert.Equal(w.staffIds, back.warnings.list[0].staffIds);
            Assert.Equal(StaffOff.sick, back.staff[w.staffIds[0]].off);
            Assert.Equal(w.until, back.staffing.cover[0].until);
        }

        [Fact(DisplayName = "a whole game over its first days plans nothing, so it plays as before")]
        public void TheFirstDaysAreUntouched()
        {
            var h = Create();
            h.Run(DAY_SIM_SECONDS * 2.5, () => h.s.warnings != null);
            Assert.Null(h.s.warnings);
        }
    }
}
