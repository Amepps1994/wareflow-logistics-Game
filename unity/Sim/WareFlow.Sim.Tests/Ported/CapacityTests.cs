using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/capacity.test.ts: the capacity forecast (systems/capacityForecast): the sorting area, door lanes, crews per
    /// shift, chargers and racks on top of the 1.12 estimate's forklifts and doors. It must name the real limit, change
    /// only the limits an upgrade or a crew change touches, read "not applicable" where a site has no such limit, stay
    /// finite at the extremes, and never touch the game (no state change, no random draw).
    /// </summary>
    public class CapacityTests
    {
        static CapacityDimension Dim(CapacityForecastResult f, CapacityId id) => f.dimensions.Find(d => d.id == id);
        static double? U(CapacityForecastResult f, CapacityId id) => Dim(f, id).utilisation;

        static CapacityForecastResult Forecast(GameState s, ForecastChange change = null) => CapacityForecast.Forecast(s, change);

        static ForecastChange Add(ContractTerms terms, params string[] skus) => new ForecastChange { add = new ForecastAdd { terms = terms, skus = skus.Length > 0 ? skus.ToList() : null } };

        static ForecastChange Add(ContractTerms terms, UpgradeId upgrade, params string[] skus)
        {
            var c = Add(terms, skus);
            c.upgrade = upgrade;
            return c;
        }

        /// <summary><c>assert.deepEqual(a, b)</c> on two forecasts: the same values throughout.</summary>
        static void SameForecast(CapacityForecastResult a, CapacityForecastResult b, string what = null)
        {
            var d = Fixture.Diff(Fixture.ToJson(a), Fixture.ToJson(b));
            Assert.True(d.Count == 0, (what ?? "the forecasts differ") + ":\n  " + string.Join("\n  ", d));
        }

        /// <summary>A big client: many deliveries and orders of full artics.</summary>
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

        /// <summary>Regional as the network opens it at level 4: five doors (deliveries ride the conveyors), eight rack lines, a sorting area.</summary>
        static (GameState s, Simulation sim) Regional()
        {
            var bas = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 7 });
            var progress = bas.progress;
            progress.level = 4;
            var s = InitialState.CreateSiteState("regional", new SiteOpening { seed = 7, time = 0, tick = 0, day = 1, cash = 500000, reputation = 80, progress = progress });
            Quiet(s);
            return (s, new Simulation(s));
        }

        /// <summary>
        /// A career from before the hub: the classic three-dock building at level 4 with its sorting area bought, whose lane
        /// the forklifts go into one at a time.
        /// </summary>
        static (GameState s, Simulation sim) ClassicRegional()
        {
            var s = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 7, unit = false });
            s.progress.level = 4;
            s.economy.cash = 500000;
            Quiet(s);
            var sim = new Simulation(s);
            Assert.True(new GameCommands(sim).PurchaseUpgrade(UpgradeId.sortingArea).ok);
            return (s, sim);
        }

        [Fact(DisplayName = "no contracts and nothing weighed: no figure, status unknown (not 0% and not \"room to grow\")")]
        public void NoContractsAndNothingWeighedNoFigureStatusUnknown()
        {
            var h = Create();
            Quiet(h.s);
            foreach (var c in h.s.contracts.active.Values) c.status = ContractStatus.ended;
            var f = Forecast(h.s);
            Assert.Null(f.overall);
            Assert.Equal(CapacityStatus.unknown, f.status);
            Assert.Null(f.bottleneck);
        }

        [Fact(DisplayName = "the forklift and door figures are the 1.12 estimate’s while every forklift is crewed")]
        public void TheForkliftAndDoorFiguresAreThe112EstimatesWhileEveryForkliftIsCrewed()
        {
            var h = Create();
            Quiet(h.s);
            var w = ContractSystem.WorkloadOf(h.s);
            var f = Forecast(h.s);
            Assert.True(Math.Abs(U(f, CapacityId.forklifts).Value - w.peakForklifts) < 1e-9, $"{U(f, CapacityId.forklifts)} vs {w.peakForklifts}");
            Assert.True(Math.Abs(U(f, CapacityId.docks).Value - w.peakDocks) < 1e-9);
            var offer = ContractSystem.MakeOffer(h.s);
            var wo = ContractSystem.WorkloadOf(h.s, offer.terms);
            var fo = Forecast(h.s, new ForecastChange { add = new ForecastAdd { terms = offer.terms, skus = offer.skus } });
            Assert.True(Math.Abs(U(fo, CapacityId.forklifts).Value - wo.peakForklifts) < 1e-9);
            Assert.True(Math.Abs(U(fo, CapacityId.docks).Value - wo.peakDocks) < 1e-9);
            Assert.True(f.overall.Value >= w.peak - 1e-9, "never more comfortable than the 1.12 estimate");
        }

        [Fact(DisplayName = "a site without a sorting area reads \"not applicable\" for the sorting area and the sorters, not 0%")]
        public void ASiteWithoutASortingAreaReadsNotApplicableForTheSortingAreaAndTheSorters()
        {
            var h = Create();
            Quiet(h.s);
            Assert.True(h.L().sortingArea == false, "the set-up: the classic warehouse");
            var f = Forecast(h.s);
            foreach (var id in new[] { CapacityId.sorting, CapacityId.sorters })
            {
                Assert.False(Dim(f, id).applicable);
                Assert.Null(Dim(f, id).utilisation);
            }
            // with the sorting area bought it applies, and every delivery a forklift unloads goes through its lane twice
            h.s.economy.cash += 100000;
            h.s.progress.level = 2;
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.sortingArea).ok);
            var g = Forecast(h.s);
            Assert.True(Dim(g, CapacityId.sorting).applicable);
            Assert.True(U(g, CapacityId.sorting).Value > 0);
            Assert.True(U(g, CapacityId.forklifts).Value > U(f, CapacityId.forklifts).Value, "the second trip a delivery takes");
        }

        [Fact(DisplayName = "more demand never makes any limit easier: each offer added raises or keeps every figure")]
        public void MoreDemandNeverMakesAnyLimitEasier()
        {
            var (s, _) = Regional();
            var prev = Forecast(s);
            for (int k = 1; k <= 6; k++)
            {
                var next = Forecast(s, Add(Heavy(k * 0.5), "BX-M"));
                foreach (var d in next.dimensions)
                {
                    var a = Dim(prev, d.id).utilisation;
                    if (a == null || d.utilisation == null) continue;
                    Assert.True(d.utilisation.Value >= a.Value - 1e-9, $"{d.id} {Js.S(a.Value)} → {Js.S(d.utilisation.Value)} at ×{Js.S(k * 0.5)}");
                }
                if (prev.overall != null) Assert.True(next.overall.Value >= prev.overall.Value - 1e-9);
                prev = next;
            }
        }

        [Fact(DisplayName = "a saturated sorting area is named the bottleneck, and another forklift leaves it as it is")]
        public void ASaturatedSortingAreaIsNamedTheBottleneckAndAnotherForkliftLeavesItAsItIs()
        {
            // the classic building with eight forklifts: plenty of forklifts for its one sorting area
            var (s, sim) = ClassicRegional();
            var cmd = new GameCommands(sim);
            for (int i = 0; i < 6; i++) Assert.True(cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            var terms = Heavy(1.3);
            var f = Forecast(s, Add(terms, "BX-M"));
            Assert.True(f.bottleneck == CapacityId.sorting, string.Join(", ", f.dimensions.Select(d => $"[{d.id}, {d.utilisation}]")));
            Assert.Equal(CapacityStatus.overloaded, f.status);
            // the old estimate's aggregate called this site comfortable or stretched
            Assert.True(ContractSystem.WorkloadOf(s, terms).peak < U(f, CapacityId.sorting).Value);
            var more = Forecast(s, Add(terms, UpgradeId.buyForklift, "BX-M"));
            Assert.True(U(more, CapacityId.sorting) == U(f, CapacityId.sorting), "one forklift at a time in the sorting area, however many there are");
            Assert.True(U(more, CapacityId.forklifts).Value < U(f, CapacityId.forklifts).Value);
            Assert.Equal(CapacityId.sorting, more.bottleneck);
            // the speed kit shortens each visit a little: the one upgrade here that eases the lane itself
            var kit = Forecast(s, Add(terms, UpgradeId.forkliftSpeed, "BX-M"));
            Assert.True(U(kit, CapacityId.sorting).Value < U(f, CapacityId.sorting).Value);
            // at the hub no forklift goes into the sort hall (the sorters push the cages to the holding rows): the lane is not
            // a limit there, and a shift with no sorter has no supply
            var hub = Regional();
            var fh = Forecast(hub.s, Add(terms, "BX-M"));
            Assert.False(Dim(fh, CapacityId.sorting).applicable);
            Assert.NotEqual(CapacityId.sorting, fh.bottleneck);
            Assert.True(U(fh, CapacityId.sorters).Value > 0);
            hub.s.staffing.roster.counts[ShiftId.night][FloorRole.sorter] = 0;
            var none = Forecast(hub.s, Add(terms, "BX-M"));
            Assert.Equal(true, Dim(none, CapacityId.sorters).noSupply);
            Assert.Equal(ShiftId.night, Dim(none, CapacityId.sorters).shift);
        }

        [Fact(DisplayName = "a conveyor takes the drop into the sort lane off the forklifts and out of the sorting area’s lane, counted once")]
        public void AConveyorTakesTheDropIntoTheSortLaneOffTheForklifts()
        {
            var h = Create();
            Quiet(h.s);
            h.s.economy.cash += 200000;
            h.s.progress.level = 2;
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.sortingArea).ok);
            // the purchase fits a conveyor at a door: take it off to see the site without one
            var belt = h.s.docks.Values.Find(d => d.conveyor != null);
            if (belt != null) belt.conveyor = null;
            var without = Forecast(h.s);
            Assert.Equal(0, without.pallets.conveyedShare);
            var dock = h.s.docks.Values.Find(x => x.mode != DockMode.outbound);
            // a conveyor fitted there (the dock panel's command fits it over a few game minutes; the forecast reads the result)
            dock.conveyor = DockConveyor.fitted;
            var withBelt = Forecast(h.s);
            Assert.True(withBelt.pallets.conveyedShare > 0);
            Assert.True(U(withBelt, CapacityId.sorting).Value < U(without, CapacityId.sorting).Value, "fewer forklift visits to the sorting area");
            Assert.True(U(withBelt, CapacityId.forklifts).Value < U(without, CapacityId.forklifts).Value, "fewer forklift moves");
            // the sorters scan every delivery either way
            Assert.Equal(U(without, CapacityId.sorters), U(withBelt, CapacityId.sorters));
        }

        [Fact(DisplayName = "a short evening crew shows at the evening rush, named, with a risk note; an operator added there eases it")]
        public void AShortEveningCrewShowsAtTheEveningRushNamedWithARiskNote()
        {
            var (s, sim) = Regional();
            var cmd = new GameCommands(sim);
            var terms = Heavy(0.8);
            var auto = Forecast(s, Add(terms));
            Assert.True(cmd.SetAutoCrew(false).ok);
            int n = s.forklifts.Count;
            Assert.True(cmd.SetStaffCount(ShiftId.day, FloorRole.@operator, n).ok);
            Assert.True(cmd.SetStaffCount(ShiftId.evening, FloorRole.@operator, 1).ok);
            Assert.True(cmd.SetStaffCount(ShiftId.night, FloorRole.@operator, n).ok);
            var shortCrew = Forecast(s, Add(terms));
            Assert.Equal(ShiftId.evening, Dim(shortCrew, CapacityId.forklifts).shift);
            Assert.True(U(shortCrew, CapacityId.forklifts).Value > U(auto, CapacityId.forklifts).Value);
            Assert.True(shortCrew.risks.Any(r => r.kind == RiskKind.shiftShort && r.shift == ShiftId.evening));
            var plusChange = Add(terms);
            plusChange.crew = new List<CrewChange> { new CrewChange { shift = ShiftId.evening, role = FloorRole.@operator, delta = 2 } };
            var plus = Forecast(s, plusChange);
            Assert.True(U(plus, CapacityId.forklifts).Value < U(shortCrew, CapacityId.forklifts).Value);
            // a forklift bought with crews set by hand gets nobody aboard: the forklift figure stays where it is
            var bought = Forecast(s, Add(terms, UpgradeId.buyForklift));
            Assert.Equal(U(shortCrew, CapacityId.forklifts), U(bought, CapacityId.forklifts));
        }

        [Fact(DisplayName = "nobody to do the work: a finite, overloaded figure flagged as no supply (no NaN, no Infinity)")]
        public void NobodyToDoTheWorkAFiniteOverloadedFigureFlaggedAsNoSupply()
        {
            var (s, sim) = Regional();
            var cmd = new GameCommands(sim);
            Assert.True(cmd.SetAutoCrew(false).ok);
            foreach (var sh in new[] { ShiftId.day, ShiftId.evening, ShiftId.night }) Assert.True(cmd.SetStaffCount(sh, FloorRole.@operator, 0).ok);
            var f = Forecast(s, Add(Heavy()));
            var fl = Dim(f, CapacityId.forklifts);
            Assert.Equal(true, fl.noSupply);
            Assert.True(Js.Finite(fl.utilisation.Value) && fl.utilisation.Value > 1);
            Assert.Equal(CapacityStatus.overloaded, f.status);
            foreach (var d in f.dimensions) if (d.utilisation != null) Assert.True(Js.Finite(d.utilisation.Value), d.id.ToString());
            // extreme terms stay finite too
            var wildTerms = Heavy();
            wildTerms.inPerDay = 1e6;
            wildTerms.outPerDay = 1e-9;
            wildTerms.pallets = new[] { 0, 10000 };
            var wild = Forecast(s, Add(wildTerms));
            foreach (var d in wild.dimensions) if (d.utilisation != null) Assert.True(Js.Finite(d.utilisation.Value) && d.utilisation.Value >= 0, $"{d.id} {Js.S(d.utilisation.Value)}");
            Assert.True(Js.Finite(wild.overall.Value));
        }

        [Fact(DisplayName = "a renewal’s forecast puts its new terms in place of the old (not on top), without touching the contract")]
        public void ARenewalsForecastPutsItsNewTermsInPlaceOfTheOld()
        {
            var h = Create();
            Quiet(h.s);
            var c = h.s.contracts.active.Values.Find(x => x.status == ContractStatus.active);
            string before = Stringify(c.terms);
            var same = Forecast(h.s, new ForecastChange { replace = new ForecastReplace { contractId = c.id, terms = c.terms } });
            SameForecast(same, Forecast(h.s), "the same terms: the same forecast");
            var bigger = c.terms.Copy();
            bigger.inPerDay = c.terms.inPerDay * 1.5;
            bigger.outPerDay = c.terms.outPerDay * 1.5;
            var renewed = Forecast(h.s, new ForecastChange { replace = new ForecastReplace { contractId = c.id, terms = bigger } });
            var added = Forecast(h.s, Add(bigger));
            Assert.True(U(renewed, CapacityId.forklifts).Value > U(same, CapacityId.forklifts).Value);
            Assert.True(U(renewed, CapacityId.forklifts).Value < U(added, CapacityId.forklifts).Value, "a renewal replaces, an offer adds");
            Assert.Equal(before, Stringify(c.terms));
        }

        static ForecastChange PureChange() => new ForecastChange
        {
            add = new ForecastAdd { terms = Heavy(), skus = new List<string> { "PEA-F", "BX-M" } },
            upgrade = UpgradeId.buyForklift,
            crew = new List<CrewChange> { new CrewChange { shift = ShiftId.night, role = FloorRole.sorter, delta = 1 } },
        };

        [Fact(DisplayName = "the forecast is pure: no state change, no random draw, the same answer twice")]
        public void TheForecastIsPureNoStateChangeNoRandomDrawTheSameAnswerTwice()
        {
            var (s, _) = Regional();
            string snapshot = Fingerprint(s);
            int rng = s.rng;
            var a = Forecast(s, PureChange());
            var b = Forecast(s, PureChange());
            SameForecast(a, b);
            foreach (var id in new[] { UpgradeId.extraDock, UpgradeId.forkliftSpeed, UpgradeId.automatedSorting, UpgradeId.fastCharger, UpgradeId.forkliftBattery, UpgradeId.sortingArea, UpgradeId.expandedStorage, UpgradeId.coldRoom, UpgradeId.opsSoftware })
                Forecast(s, new ForecastChange { upgrade = id });
            Assert.Equal(rng, s.rng);
            Assert.Equal(snapshot, Fingerprint(s));
        }

        [Fact(DisplayName = "upgrades move the limits they touch: a dock the doors, a charger the chargers, automated sorting the sorters, racks the racks")]
        public void UpgradesMoveTheLimitsTheyTouch()
        {
            var (s, _) = Regional();
            var add = new ForecastAdd { terms = Heavy(0.9), skus = new List<string> { "BX-M" } };
            var f = Forecast(s, new ForecastChange { add = add });
            var pairs = new (ForecastChange change, CapacityId id)[]
            {
                (new ForecastChange { add = add, upgrade = UpgradeId.extraDock }, CapacityId.docks),
                (new ForecastChange { add = add, upgrade = UpgradeId.fastCharger }, CapacityId.charging),
                (new ForecastChange { add = add, upgrade = UpgradeId.forkliftBattery }, CapacityId.charging),
                (new ForecastChange { add = add, upgrade = UpgradeId.automatedSorting }, CapacityId.sorters),
                (new ForecastChange { add = add, crew = new List<CrewChange> { new CrewChange { shift = ShiftId.day, role = FloorRole.sorter, delta = 1 }, new CrewChange { shift = ShiftId.evening, role = FloorRole.sorter, delta = 1 }, new CrewChange { shift = ShiftId.night, role = FloorRole.sorter, delta = 1 } } }, CapacityId.sorters),
            };
            foreach (var (change, id) in pairs)
            {
                var g = Forecast(s, change);
                if (U(f, id) == 0) continue;
                Assert.True(U(g, id).Value < U(f, id).Value, $"{(change.upgrade?.ToString() ?? "crew")} should ease {id}: {U(f, id)} → {U(g, id)}");
            }
            // an upgrade the forecast does not model changes nothing in it
            SameForecast(Forecast(s, new ForecastChange { add = add, upgrade = UpgradeId.opsSoftware }), f);
        }

        [Fact(DisplayName = "a client’s stock needs rack room in the zone its products need: frozen goods at a site without a cold room have none")]
        public void AClientsStockNeedsRackRoomInTheZoneItsProductsNeed()
        {
            var h = Create();
            Quiet(h.s);
            Assert.False(h.L().coldRoom);
            var terms = Heavy(0.3);
            var general = Forecast(h.s, Add(terms, "BX-M"));
            var frozen = Forecast(h.s, Add(terms, "PEA-F"));
            Assert.True(U(general, CapacityId.storage).Value > U(Forecast(h.s), CapacityId.storage).Value, $"the stock a client keeps ({Js.Fixed(CapacityForecast.CoverStock(terms), 0)} pallets)");
            Assert.Equal(true, Dim(frozen, CapacityId.storage).noSupply);
            Assert.Equal(CapacityStatus.overloaded, frozen.status);
        }

        [Fact(DisplayName = "a full hazard cage is a risk note, not the site’s status; it counts against an offer whose goods need it")]
        public void AFullHazardCageIsARiskNoteNotTheSitesStatus()
        {
            var h = Create();
            Quiet(h.s);
            var L = h.L();
            var cage = L.rackSlotIds.Where(id => L.slots[id].zone == SlotZone.hazard).ToList();
            Assert.True(cage.Count > 0, "the set-up: a hazard cage");
            // fill it (slots taken by pallets of a hazardous product)
            foreach (var id in cage) h.s.slots[id].reservedBy = "TEST";
            var f = Forecast(h.s);
            Assert.True(U(f, CapacityId.storage).Value < 0.85, $"the general racks decide the figure ({U(f, CapacityId.storage)})");
            Assert.NotEqual(CapacityId.storage, f.bottleneck);
            Assert.True(f.risks.Any(r => r.kind == RiskKind.zoneFull && r.zone == SlotZone.hazard));
            // an offer bringing hazardous goods has nowhere to put them
            var g = Forecast(h.s, Add(Heavy(0.2), "SLV-H"));
            Assert.True(U(g, CapacityId.storage).Value >= 1, $"hazardous stock into a full cage: {U(g, CapacityId.storage)}");
        }

        [Fact(DisplayName = "at a hub the door that gives is named by its side: an inbound door for the deliveries’ doors, a loading dock for the orders’")]
        public void AtAHubTheDoorThatGivesIsNamedByItsSide()
        {
            // Southfield grown to a distribution centre: four loading docks of five, three inbound doors of four
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            s.economy.cash = 500000;
            s.progress.level = 4;
            s.reputation = 90;
            foreach (var want in new[] { "Dock 3, Inbound door 2 and 2 more rack lines built", "Dock 4, Inbound door 3 and 1 more rack line built" })
            {
                var r = h.cmd.ExpandWarehouse();
                Assert.True(r.ok, r.message);
                Assert.Matches(new Regex(want), r.message);
            }
            Assert.Equal(3, s.docks.Values.Count(d => d.side == DockSide.north));
            var skus = new[] { "PCL-M" };
            var deliveries = Heavy(0.6);
            deliveries.inPerDay = 40;
            deliveries.outPerDay = 3;
            var orders = Heavy(0.6);
            orders.inPerDay = 3;
            orders.outPerDay = 40;
            var fIn = Forecast(s, Add(deliveries, skus));
            Assert.Equal(QueueDirection.inbound, Dim(fIn, CapacityId.docks).side);
            Assert.Equal(UpgradeId.inboundDock, CapacityForecast.DoorRemedy(s, Dim(fIn, CapacityId.docks)));
            var fOut = Forecast(s, Add(orders, skus));
            Assert.Equal(QueueDirection.outbound, Dim(fOut, CapacityId.docks).side);
            Assert.Equal(UpgradeId.extraDock, CapacityForecast.DoorRemedy(s, Dim(fOut, CapacityId.docks)));
            // each remedy eases the doors it is for, and only an inbound door eases the deliveries' doors
            Assert.True(U(Forecast(s, Add(deliveries, UpgradeId.inboundDock, skus)), CapacityId.docks).Value < U(fIn, CapacityId.docks).Value, "an inbound door eases the deliveries’ doors");
            Assert.True(U(Forecast(s, Add(deliveries, UpgradeId.extraDock, skus)), CapacityId.docks) == U(fIn, CapacityId.docks), "a loading dock does not");
            Assert.True(U(Forecast(s, Add(orders, UpgradeId.extraDock, skus)), CapacityId.docks).Value < U(fOut, CapacityId.docks).Value, "a loading dock eases the orders’ doors");
            // the classic building's dock is open to both: always that
            var classic = Regional();
            classic.s.building = new BuildingState { size = classic.s.building.size, expansions = 0, sorting = true };
            Assert.Equal(UpgradeId.extraDock, CapacityForecast.DoorRemedy(classic.s, Dim(Forecast(classic.s, Add(deliveries, skus)), CapacityId.docks)));
        }
    }
}
