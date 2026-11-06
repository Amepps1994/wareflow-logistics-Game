using System;
using System.Collections.Generic;
using Xunit;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Group3Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/capacityView.test.ts: the capacity forecast in words (ui-model/capacity) and everywhere it is read: the
    /// Contracts tab and its offers, the upgrade cards, Needs attention, the delay advice and the day report's look at an
    /// upgrade.
    /// </summary>
    public class CapacityViewTests
    {
        static ContractTerms Heavy(double scale = 1) => new ContractTerms
        {
            inPerDay = 18 * scale,
            outPerDay = 22 * scale,
            pallets = new[] { 8, 12 },
            truckKinds = new List<TruckKind> { TruckKind.semi },
            expressShare = 0,
            unloadWindow = 120,
            loadWindow = 150,
            rateIn = 20,
            rateOut = 30,
            sla = 0.9,
            termDays = 5,
        };

        /// <summary><c>{ ...base.progress, level }</c>.</summary>
        static Progress AtLevel(Progress p, int level)
        {
            var o = Copy(p);
            o.level = level;
            return o;
        }

        /// <summary>Regional with ten forklifts and a big client signed: its one sorting area is the limit.</summary>
        static (GameState s, Simulation sim) SortingBound()
        {
            var @base = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 7 });
            var s = InitialState.CreateSiteState("regional", new SiteOpening { seed = 7, time = 0, tick = 0, day = 1, cash = 500000, reputation = 80, progress = AtLevel(@base.progress, 4) });
            Quiet(s);
            var sim = new Simulation(s);
            var cmd = new GameCommands(sim);
            for (int i = 0; i < 6; i++) Ok(cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            // the new forklifts' operators walk in and board (Needs attention lists a forklift with nobody aboard first)
            for (int i = 0; i < 30 * 240; i++) sim.Tick();
            Quiet(s);
            var c = s.contracts.active.Values.FindFirst(x => x.status == ContractStatus.active);
            c.terms = Heavy(1.3);
            return (s, sim);
        }

        /// <summary>
        /// A career from before the hub: the classic three-dock building with its sorting area bought, eight forklifts and a
        /// big client signed. The sorting area's lane, which the forklifts go into one at a time, is its limit.
        /// </summary>
        static (GameState s, Simulation sim) ClassicSortingBound()
        {
            var s = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 7, unit = false });
            s.progress.level = 4;
            s.economy.cash = 500000;
            Quiet(s);
            var sim = new Simulation(s);
            var cmd = new GameCommands(sim);
            Ok(cmd.PurchaseUpgrade(UpgradeId.sortingArea).ok);
            for (int i = 0; i < 6; i++) Ok(cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            for (int i = 0; i < 30 * 240; i++) sim.Tick();
            Quiet(s);
            var c = s.contracts.active.Values.FindFirst(x => x.status == ContractStatus.active);
            c.terms = Heavy(1.3);
            return (s, sim);
        }

        [Fact(DisplayName = "a site held by its sorting area: the tab names it, says why, and offers no forklift as the fix")]
        public void ASiteHeldByItsSortingArea()
        {
            var (s, _) = ClassicSortingBound();
            var v = Capacity.View(s);
            Assert.Equal(CapacityId.sorting, v.bottleneck);
            Assert.Equal("Overloaded", v.label);
            Match(v.headline, "^Sorting area \\d+%: the likely bottleneck( \\(.* is only an estimate\\))?\\.$");
            Match(v.why, "one forklift at a time");
            Match(v.why, "Another forklift would queue for it");
            NoMatch(v.advice, "[Aa]nother forklift adds");
            Ok(!v.actions.Any(a => a.kind == CapacityActionKind.upgrade && a.id == UpgradeId.buyForklift));
            Ok(v.actions.Any(a => a.kind == CapacityActionKind.look && a.entity.kind == EntityKind.slot), "a button that shows the sorting area");
            var row = v.rows.FindFirst(r => r.id == CapacityId.sorting);
            Assert.Equal("one forklift at a time", row.note);
            Ok(row.bottleneck);
            Ok(v.risks.Count >= 0 && v.basis.Contains("not predicted"));
            // an offer that adds deliveries says the same, and that a forklift alone would not ease it
            var o = Capacity.Offer(s, new ForecastChange { add = new ForecastAdd { terms = Heavy(0.3), skus = new List<string> { "BX-M" } } });
            Match(o.summary, "^Sorting area \\d+%, likely the bottleneck.*Another forklift alone would not ease it\\.");
            // the upgrade card for a forklift agrees
            var fl = GoalViews.Impact(s, UpgradeId.buyForklift);
            Assert.Equal(Tone.warn, fl.fitTone);
            Match(fl.fit, "The sorting area is the likely bottleneck, and it takes one forklift at a time");
            Match(fl.load, "It leaves the likely bottleneck as it is: Sorting area about \\d+%\\.");
            // and Needs attention, pointing at the sorting area
            var item = Views.Bottlenecks(s).FindFirst(b => b.id == "capacity");
            Ok(item != null, "listed");
            Match(item.title, "^Rush-hour forecast: Sorting area \\d+%$");
            Assert.Equal(EntityKind.slot, item.entity?.kind);
            Assert.NotEqual(UpgradeId.buyForklift, item.upgrade);
        }

        [Fact(DisplayName = "the conveyor backing up: the advice names the sorting area’s lane or the forklifts, not the sorters, when they kept up")]
        public void TheConveyorBackingUp()
        {
            var (s, _) = ClassicSortingBound();
            Assert.Equal(CapacityId.sorting, CapacityForecast.Forecast(s).bottleneck);
            s.metrics.delayToday = new Dictionary<DelayCause, double> { [DelayCause.sorting] = 90 * SIM_SECONDS_PER_GAME_MINUTE };
            var a = DelayViews.View(s).advice;
            Assert.Equal(DelayCause.sorting, a.cause);
            Match(a.detail, "The sorters kept up: the limit is the sorting area's lane");
            Assert.NotEqual(UpgradeId.buyForklift, a.upgrade);
            Assert.True(a.staff == false);
            // the day report says the same
            s.economy.days.Add(new DayRecord { day = s.day, revenue = 0, costs = 0, penalties = 0, shipments = 10, late = 2, delays = new Dictionary<DelayCause, double> { [DelayCause.sorting] = 90 * SIM_SECONDS_PER_GAME_MINUTE }, xp = 0 });
            var r = DayReports.DayReportOf(new List<GameState> { s }, s.day);
            Match(r.advice.detail, "The sorters kept up");
            // a hub's chutes are cleared by its sorters alone (no forklift lane, no put-away): its advice is about them, and
            // names the chutes and the holding rows rather than sort lanes and racks
            var hub = SortingBound().s;
            hub.metrics.delayToday = new Dictionary<DelayCause, double> { [DelayCause.sorting] = 90 * SIM_SECONDS_PER_GAME_MINUTE };
            var b = DelayViews.View(hub).advice;
            Assert.Equal(DelayCause.sorting, b.cause);
            Match(b.detail, "Every chute in the sort hall was full, .* push them to the holding rows sooner");
            Assert.True(b.staff == true);
            Assert.Null(b.upgrade);
        }

        [Fact(DisplayName = "a short evening crew: the tab points at the Staff tab and the shift, not at buying")]
        public void AShortEveningCrew()
        {
            var (s, sim) = SortingBound();
            var c = s.contracts.active.Values.FindFirst(x => x.status == ContractStatus.active);
            c.terms = Heavy(0.6);
            var cmd = new GameCommands(sim);
            Ok(cmd.SetAutoCrew(false).ok);
            Ok(cmd.SetStaffCount(ShiftId.day, FloorRole.@operator, 10).ok);
            Ok(cmd.SetStaffCount(ShiftId.evening, FloorRole.@operator, 2).ok);
            Ok(cmd.SetStaffCount(ShiftId.night, FloorRole.@operator, 10).ok);
            var v = Capacity.View(s);
            Assert.Equal(CapacityId.forklifts, v.bottleneck);
            Match(v.why, "^2 crewed forklifts for about \\d+(\\.\\d)? pallet moves an hour at the evening rush\\.$");
            Match(v.advice, "2 of 10 have an operator on the evening shift \\(Staff tab\\)");
            Ok(v.actions.Any(a => a.kind == CapacityActionKind.staff));
            Ok(v.risks.Any(r => Test("evening crew has 2 operators for 10 forklifts", r)));
            Assert.Equal("evening crew", v.rows.FindFirst(r => r.id == CapacityId.forklifts).note);
        }

        [Fact(DisplayName = "a site without a sorting area lists it as not built; an upgrade it cannot take is never offered as the fix")]
        public void ASiteWithoutASortingAreaListsItAsNotBuilt()
        {
            var h = Create();
            Quiet(h.s);
            var v = ContractViews.View(h.s).load;
            var row = v.rows.FindFirst(r => r.id == CapacityId.sorting);
            Assert.Null(row.pct);
            Assert.Equal("no sorting area", row.note);
            // fill the doors: another dock is the fix while the building has room, and is not offered once it has none
            var c = h.s.contracts.active.Values.FindFirst(x => x.status == ContractStatus.active);
            var t = Heavy(0.6);
            t.pallets = new[] { 10, 14 };
            c.terms = t;
            var f = CapacityForecast.Forecast(h.s);
            if (f.bottleneck == CapacityId.docks)
            {
                Ok(Capacity.View(h.s).actions.Any(a => a.kind == CapacityActionKind.upgrade && a.id == UpgradeId.extraDock));
                h.s.upgrades[UpgradeId.extraDock] = 9;
                Ok(!Capacity.View(h.s).actions.Any(a => a.kind == CapacityActionKind.upgrade && a.id == UpgradeId.extraDock), "no room: no button");
            }
            // the sorting area itself: the upgrade card says it adds one (new)
            h.s.upgrades[UpgradeId.extraDock] = 0;
            h.s.progress.level = 2;
            Match(GoalViews.Impact(h.s, UpgradeId.sortingArea).load, "Sorting area about \\d+% \\(new\\)");
        }

        [Fact(DisplayName = "an offer card shows the limits it moves, with the bottleneck after it named; a renewal reads as its new terms")]
        public void AnOfferCardShowsTheLimitsItMoves()
        {
            var h = Create();
            Quiet(h.s);
            var offer = ContractSystem.MakeOffer(h.s);
            h.s.contracts.offers.Add(offer);
            var card = ContractViews.View(h.s).offers[0];
            Ok(card.capacity.rows.Any(r => r.hasAfter), "before and after");
            Ok(card.capacity.rows.Count(r => r.bottleneck) <= 1);
            Match(card.impact, "^[A-Z][a-z ]+ \\d+%(, the tightest|, likely the bottleneck)");
            var c = h.s.contracts.active.Values.FindFirst(x => x.status == ContractStatus.active);
            h.s.contracts.offers.Add(new ContractOffer { id = "OF-R", client = offer.client, category = offer.category, skus = offer.skus, destinations = offer.destinations, terms = c.terms, tier = offer.tier, expiresAt = offer.expiresAt, renewalOf = c.id });
            var renewal = ContractViews.View(h.s).offers.FindFirst(o => o.id == "OF-R");
            foreach (var r in renewal.capacity.rows) if (r.pct != null) Assert.True(r.after == r.pct, $"{r.id}: the same terms renewed change nothing");
        }

        [Fact(DisplayName = "two sites: each forecast counts its own doors, forklifts and racks")]
        public void TwoSitesEachForecastCountsItsOwnDoors()
        {
            var @base = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 3 });
            var reg = InitialState.CreateSiteState("regional", new SiteOpening { seed = 3, time = 0, tick = 0, day = 1, cash = 1, reputation = 80, progress = AtLevel(@base.progress, 4) });
            Quiet(@base);
            Quiet(reg);
            var a = CapacityForecast.Forecast(@base);
            var b = CapacityForecast.Forecast(reg);
            Assert.NotEqual(@base.docks.Count, reg.docks.Count);
            // the same client signed at both: the site with more doors and forklifts reads lower on them
            var t = Heavy(0.3);
            var fa = CapacityForecast.Forecast(@base, new ForecastChange { add = new ForecastAdd { terms = t } });
            var fb = CapacityForecast.Forecast(reg, new ForecastChange { add = new ForecastAdd { terms = t } });
            double Docks(CapacityForecastResult f) => f.dimensions.Find(d => d.id == CapacityId.docks).utilisation.Value;
            Ok(Docks(fb) - Docks(b) < Docks(fa) - Docks(a), "Regional’s five doors take it more easily");
        }

        [Fact(DisplayName = "the day report looks at an upgrade bought the day before: what it was to ease, and what the next full day showed")]
        public void TheDayReportLooksAtAnUpgradeBoughtTheDayBefore()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            DayRecord Rec(int day, double dock, int shipments, int late) => new DayRecord { day = day, revenue = 1000, costs = 500, penalties = 0, shipments = shipments, late = late, delays = new Dictionary<DelayCause, double> { [DelayCause.dock] = dock * SIM_SECONDS_PER_GAME_MINUTE }, xp = 0 };
            s.economy.days.AddRange(new[] { Rec(4, 130, 30, 5), Rec(5, 90, 31, 3), Rec(6, 40, 33, 1) });
            DecisionNote Note(int day) => new DecisionNote
            {
                session = 1,
                siteId = "southfield",
                upgrade = UpgradeId.extraDock,
                name = "Additional loading dock",
                day = day,
                expects = new List<GoalViews.LimitChange> { new GoalViews.LimitChange { id = CapacityId.docks, a = 92, b = 74 } },
            };
            var states = new List<GameState> { s };
            var lines = DayReports.AfterAction(states, new List<DecisionNote> { Note(5) }, 1, 6);
            Assert.Single(lines);
            Match(lines[0], "^Additional loading dock \\(day 5\\) was expected to ease doors \\(92% → about 74% at the rush\\)\\. Trucks lost 40 min to waiting for a dock on day 6, against 2\\.2 h on day 4; 33 shipped \\(1 late\\) against 30 \\(5\\)\\.");
            Match(lines[0], "not a controlled test\\.$");
            // another session's note, a day with no record before, or the wrong day: nothing
            Assert.Empty(DayReports.AfterAction(states, new List<DecisionNote> { Note(5) }, 2, 6));
            Assert.Empty(DayReports.AfterAction(states, new List<DecisionNote> { Note(4) }, 1, 5));
            Assert.Empty(DayReports.AfterAction(states, new List<DecisionNote> { Note(5) }, 1, 7));
        }

        [Fact(DisplayName = "the tightest limit is never named above a higher figure in the same box: a higher estimate is said to be one")]
        public void TheTightestLimitIsNeverNamedAboveAHigherFigure()
        {
            var h = Create(start: "classic", seed: 3);
            Quiet(h.s);
            var f = CapacityForecast.Forecast(h.s);
            void Set(CapacityId id, double u)
            {
                var d = f.dimensions.Find(x => x.id == id);
                d.applicable = true;
                d.utilisation = u;
                if (id == CapacityId.docks) d.queue = new List<DirectionQueue>();
            }
            foreach (var d in f.dimensions) if (d.utilisation != null) d.utilisation = Math.Min(d.utilisation.Value, 0.5);
            Set(CapacityId.docks, 0.79);
            Set(CapacityId.doorLanes, 0.84);
            f.bottleneck = CapacityId.docks;
            f.overall = 0.84;
            f.status = CapacityStatus.room;
            var v = Capacity.View(h.s, f);
            Assert.Equal("Doors 79%: the tightest limit (Door lanes 84% is only an estimate).", v.headline);
            // with nothing higher, as before
            Set(CapacityId.doorLanes, 0.6);
            f.overall = 0.79;
            Assert.Equal("Doors 79%: the tightest limit.", Capacity.View(h.s, f).headline);
        }
    }
}
