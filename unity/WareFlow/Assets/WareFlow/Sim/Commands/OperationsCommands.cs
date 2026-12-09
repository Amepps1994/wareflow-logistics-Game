using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Commands
{
    /// <summary>
    /// Site operations (the original `commands/operations.ts`): docks, the yard tractor, staff, storage strategy, settings,
    /// reorders, damaged and miscounted pallets, upgrades, events, tutorial.
    /// </summary>
    public sealed partial class GameCommands
    {
        /// <summary>
        /// Where a newly bought forklift starts: a free parking bay, else plugged in at a free charger, else on the cross
        /// aisle clear of every lane mouth. Never on top of another forklift.
        /// </summary>
        static Forklift PlaceNewForklift(GameState s, SiteLayout L, int n)
        {
            bool Near(double x, double z) => s.forklifts.Some(o => MathUtil.Hypot(o.x - x, o.z - z) < 2.4);
            var taken = new HashSet<string>();
            foreach (var f0 in s.forklifts.ValuesInPlace) taken.Add(f0.parkedAt);
            var spot = L.parkSpots.FindFirst(p => !taken.Contains("P:" + Js.S(p.x)) && !Near(p.x, p.z));
            if (spot != null)
            {
                var f = Factories.CreateForklift(s, n, spot.x, spot.z, HEADINGS.north);
                f.parked = Math.Abs(L.nodes[spot.node].z - spot.z);
                f.parkedAt = "P:" + Js.S(spot.x);
                return f;
            }
            foreach (var c in L.chargers)
            {
                var st = s.chargers[c.id];
                var node = L.nodes[c.node];
                if (st == null || !string.IsNullOrEmpty(st.forkliftId) || node == null) continue;
                double x = node.x + JsMath.Cos(c.heading) * c.advance;
                double z = node.z + JsMath.Sin(c.heading) * c.advance;
                if (Near(x, z)) continue;
                var f = Factories.CreateForklift(s, n, x, z, c.heading);
                f.parked = c.advance;
                f.chargerId = c.id;
                st.forkliftId = f.id;
                return f;
            }
            var xs = new List<double>();
            foreach (var k in L.nodes.ValuesInPlace) if (k.zone == "main") xs.Add(k.x);
            double zz = INTERIOR.crossZ - FORKLIFT.laneOffset;
            double lo = Js.Min(xs), hi = Js.Max(xs);
            for (double from = lo; from < hi; from += 0.5)
            {
                var c = TaskSystem.ClearSpot(L, from, 1);
                if (c != null && !Near(c.x, zz)) return Factories.CreateForklift(s, n, c.x, zz, HEADINGS.east);
            }
            return Factories.CreateForklift(s, n, L.parkSpots[0].x, INTERIOR.crossZ, HEADINGS.east);
        }

        public CommandResult SetDockMode(string dockId, DockMode mode)
        {
            var d = S().docks[dockId];
            if (d == null) return Fail("Unknown dock.");
            if (d.side != null) return Fail($"{DockName(d)} is built for {(d.side == DockSide.north ? "deliveries" : "orders")} only: a parcel hub's doors keep to their wall.");
            if (d.conveyor != null && mode != DockMode.inbound) return Fail($"Dock {d.number} has a conveyor: it takes deliveries only. Take the conveyor out first.");
            d.mode = mode;
            return Ok($"Dock {d.number}: {(mode == DockMode.any ? "inbound & outbound" : $"{mode} only")}");
        }

        /// <summary>
        /// Fit an inbound conveyor to a dock: its deliveries ride to the sorting area and no forklift works the door. The
        /// fitters start once the door is clear (ConveyorSystem); meanwhile no new truck or order goes there.
        /// </summary>
        public CommandResult FitConveyor(string dockId) => FitConveyor(dockId, false);

        CommandResult FitConveyor(string dockId, bool free)
        {
            var s = S();
            var c = Ctx();
            var d = s.docks[dockId];
            if (d == null) return Fail("Unknown dock.");
            if (Warehouse.IsHub(s)) return Fail(d.conveyor != null ? $"{DockName(d)} has its conveyor." : $"{DockName(d)} loads orders: the hub's deliveries come in on the conveyors at the inbound doors (Upgrades → Additional inbound door for more).");
            if (!Sites.EffectiveFixtures(s).sortingArea) return Fail("Build the sorting area first (Upgrades → Warehouse): the conveyors run to it.");
            if (d.conveyor != null) return Fail(d.conveyor == DockConveyor.fitting ? $"Dock {d.number}'s conveyor is being fitted." : $"Dock {d.number} already has a conveyor.");
            if (!s.docks.Some(o => o != d && o.conveyor == null)) return Fail("Keep at least one dock for the forklifts to load orders at.");
            if (!free)
            {
                if (s.economy.cash < Conveyors.CONVEYOR.fitCost) return Fail($"Not enough cash: ${Format.FmtInt(Conveyors.CONVEYOR.fitCost)} needed.");
                Helpers.Spend(c, Conveyors.CONVEYOR.fitCost, $"Conveyor at Dock {d.number}", LedgerKind.purchase);
            }
            ConveyorSystem.StartFitting(c, d, id => ShipmentSystem.ChoosePlannedDock(c, s.shipments[id]));
            c.fx.Add(new SoundEffect { id = SoundId.success });
            // a clear door is fitted at once; a busy one as soon as it is clear (ConveyorSystem)
            if (ConveyorSystem.DockClear(c, d))
            {
                ConveyorSystem.ConveyorIn(c, d);
                return Ok($"Conveyor working at Dock {d.number}.");
            }
            return Ok($"Dock {d.number} gets a conveyor as soon as its door is clear: no new trucks or orders go there meanwhile.");
        }

        /// <summary>Take a dock's conveyor out (nothing on its part of the line, no truck at the door): forklifts can work it again.</summary>
        public CommandResult RemoveConveyor(string dockId)
        {
            var s = S();
            var d = s.docks[dockId];
            if (d == null) return Fail("Unknown dock.");
            if (d.side == DockSide.north) return Fail($"{DockName(d)} is a conveyor door: the hub's deliveries come in on it.");
            if (d.conveyor == null) return Fail($"Dock {d.number} has no conveyor.");
            if (d.conveyor == DockConveyor.fitted)
            {
                if (!string.IsNullOrEmpty(d.truckId)) return Fail($"A truck is at Dock {d.number}: take the conveyor out once it has gone.");
                string f1 = $"F:{d.id}", t1 = $"T:{d.id}";
                if (ConveyorSystem.OnConveyors(s).Any(p => p.loc is PalletOnConveyor pc && (pc.dockId == d.id || pc.seg == f1 || pc.seg == t1)))
                    return Fail($"Wait for Dock {d.number}'s conveyor to run empty.");
            }
            d.conveyor = null;
            d.beltAt = null;
            d.mode = DockMode.any;
            return Ok($"Dock {d.number}: conveyor out. Forklifts load and unload there again.");
        }

        static string StrategyText(SlottingStrategy st)
        {
            switch (st)
            {
                case SlottingStrategy.nearest: return "Storage: nearest free slot";
                case SlottingStrategy.demand: return "Storage: by demand (fast movers near the docks)";
                case SlottingStrategy.grouped: return "Storage: grouped by product";
                default: return null;
            }
        }

        public CommandResult SendTractor(string dockId)
        {
            var s = S();
            if (s.yard?.tractor == null) return Fail("This site has no yard tractor.");
            var d = s.docks[dockId];
            if (d == null) return Fail("Unknown dock.");
            YardSystem.SendTractorTo(s, dockId);
            return Ok($"YT-1 heading for {DockName(d)}");
        }

        public CommandResult ReturnTractorToBay()
        {
            var s = S();
            if (s.yard?.tractor == null) return Fail("This site has no yard tractor.");
            if (s.yard.tractor.at == "bay") return Ok("YT-1 is already in its bay.");
            YardSystem.ReturnTractor(s);
            return Ok("YT-1 returning to its bay");
        }

        // -------------------------------------------------------------------------------------------------------------
        // Staff and shifts
        // -------------------------------------------------------------------------------------------------------------

        public CommandResult SetAutoCrew(bool on)
        {
            var s = S();
            var r = s.staffing.roster;
            if (r.autoCrew == on) return Ok(on ? "Every forklift is already crewed." : "Operator counts are already set by hand.");
            if (!on)
            {
                // start from what is crewed now
                int n = s.forklifts.Count;
                foreach (var sh in SHIFT_IDS) r.counts[sh][FloorRole.@operator] = n;
            }
            r.autoCrew = on;
            StaffSystem.SyncRoster(s);
            return Ok(on ? "Every forklift crewed on every shift" : "Set the operators per shift by hand");
        }

        static string Crew(int n, FloorRole role)
        {
            var r = StaffRoles.Of(role);
            return $"{n} {(n == 1 ? ROLE_LABEL[r].ToLowerInvariant() : ROLE_PLURAL[r].ToLowerInvariant())}";
        }

        public CommandResult SetStaffCount(ShiftId shift, FloorRole role, double count)
        {
            var s = S();
            var r = s.staffing.roster;
            if (role == FloorRole.@operator && r.autoCrew) return Fail("Turn off \"Crew every forklift\" to set operators by hand.");
            if (role == FloorRole.sorter && count > 0 && !Sites.EffectiveFixtures(s).sortingArea) return Fail("Build the sorting area first (Upgrades → Warehouse).");
            int max = role == FloorRole.@operator ? s.forklifts.Count : role == FloorRole.checker ? STAFF.maxCheckers : role == FloorRole.sorter ? STAFF.maxSorters : STAFF.maxClerks;
            int n = Math.Max(0, Math.Min(max, (int)JsMath.Round(count)));
            string label = $"{SHIFT_BY_ID[shift].label} shift: {Crew(n, role)}";
            if (n == r.counts[shift].Get(role)) return Ok(label);
            r.counts[shift][role] = n;
            StaffSystem.SyncRoster(s);
            return Ok(label);
        }

        /// <summary>
        /// Fill (or empty) desks in the site office: so many people in an office role, within what the role takes and the
        /// desks the office has. They work the day shift; someone let go stays on the books for a day like anyone else.
        /// </summary>
        public CommandResult SetOfficeCount(OfficeRole role, double count)
        {
            var s = S();
            int desks = Office.OfficeDesks(s.upgrades.Get(UpgradeId.siteOffice));
            if (desks == 0) return Fail("Rent the site office first (Upgrades → Site).");
            var def = Office.OFFICE_ROLE_DEFS[role];
            if (Office.InPeopleOffice(role) && count >= 1 && s.upgrades.Get(UpgradeId.siteOffice) < Office.PEOPLE_OFFICE_LEVEL)
                return Fail($"{def.plural} work from the people office, which comes with {Office.OFFICE_LEVELS[Office.PEOPLE_OFFICE_LEVEL - 1].name.ToLowerInvariant()} of the office block (Upgrades → Site).");
            var office = s.staffing.office ??= StaffSystem.EmptyOffice();
            int others = 0;
            foreach (var kv in office) others += kv.Key == role ? 0 : kv.Value;
            int asked = (int)JsMath.Round(count);
            int n = Math.Max(0, Math.Min(Math.Min(def.max, desks - others), asked));
            string Words(int k) => Office.RoleWords(k == 1 ? def.label : def.plural);
            if (n == office.Get(role))
            {
                if (asked > n) return Fail(n >= def.max ? $"The office takes at most {def.max} {Words(def.max)}." : $"Every desk is taken ({desks}). Rent more of the office block in Upgrades.");
                return Ok($"{n} {Words(n)} in the office");
            }
            // (a round 7 role set to none leaves no key behind, so a save that tried one can still go back to 2.6.1)
            if (n == 0 && (role == OfficeRole.hr || role == OfficeRole.safety)) office.Remove(role);
            else office[role] = n;
            StaffSystem.SyncRoster(s);
            // an operations manager on the roster lifts the staff welfare, cached for the tick: the Staff tab follows at once
            StaffSystem.WelfareChanged(s);
            return Ok($"{n} {Words(n)} in the office");
        }

        /// <summary>
        /// Agency crews for the peak season: each adds a sorter to every shift where the site sorts, and the first a second
        /// gate clerk, rookies at a premium. Taken on only in the run-up to the peak and during it.
        /// </summary>
        public CommandResult SetAgencyCrews(double count)
        {
            var s = S();
            int have = s.staffing.agency ?? 0;
            int n = Math.Max(0, Math.Min(Peak.PEAK.maxCrews, (int)JsMath.Round(count)));
            if (n > have && Peak.PeakInfoOf(s.day).phase == PeakPhase.none) return Fail($"Agency crews are taken on for the peak season only ({Peak.PeakSpan()}).");
            string Crews(int k) => $"{k} agency crew{(k == 1 ? "" : "s")}";
            if (n == have) return Ok(n != 0 ? Crews(n) : "No agency crews");
            s.staffing.agency = n;
            StaffSystem.SyncRoster(s);
            if (n < have) return Ok(n != 0 ? $"{Crews(n)}: the rest go home at the end of their shift" : "Agency crews released: they go home at the end of their shift");
            return Ok($"{Crews(n)}: {StaffSystem.AgencyCrewAdds(s)}");
        }

        /// <summary>Pay for someone to be trained up one level (rookie to skilled, skilled to expert).</summary>
        public CommandResult TrainStaff(string id)
        {
            var s = S();
            var m = s.staff?[id];
            if (m == null) return Fail("Nobody by that name works here.");
            if (m.dismissed) return Fail($"{m.name} has been taken off the roster.");
            var cost = StaffSystem.TrainingCost(s, m);
            if (cost == null) return Fail($"{m.name} is already an expert.");
            if (s.economy.cash < cost.Value) return Fail($"Not enough cash: ${Format.FmtInt(cost.Value)} needed.");
            var c = Ctx();
            Helpers.Spend(c, cost.Value, $"Training: {m.name}", LedgerKind.fee);
            int level = StaffSystem.TrainUp(m);
            StaffSystem.LevelledUp(c, m, level, false);
            c.fx.Add(new SoundEffect { id = SoundId.success });
            return Ok($"{m.name} trained: now {SkillLabel(level)}.");
        }

        /// <summary>
        /// Keep an Expert who has handed in their notice (MoraleSystem): a rest day (a shift off, MoraleSystem.RestStart) or a raise. A
        /// notice card still open about them is answered with it.
        /// </summary>
        public CommandResult KeepStaff(string id, bool raise)
        {
            var s = S();
            var m = s.staff?[id];
            if (m == null) return Fail("Nobody by that name works here.");
            if (m.noticeUntil == null) return Fail($"{m.name} has not handed in their notice.");
            var c = Ctx();
            var card = s.events.FindFirst(e => !e.resolved && e.kind == EventKind.staffNotice && e.data.staffId == id);
            if (card != null) EventSystem.ResolveEvent(c, card.id, raise ? "raise" : "rest");
            else MoraleSystem.Keep(c, m, raise);
            c.fx.Add(new SoundEffect { id = SoundId.success });
            return Ok(raise ? $"{m.name} stays: a raise of ${Js.S(Morale.MORALE.raise)} an hour." : $"{m.name} stays: a rest day, the shift from {MoraleSystem.When(s, (m.offUntil ?? s.time) - 8 * 60 * SIM_SECONDS_PER_GAME_MINUTE)} off.");
        }

        /// <summary>Train everyone on a shift's crew up one level, if the cash covers all of it.</summary>
        public CommandResult TrainShift(ShiftId shift)
        {
            var s = S();
            var crew = StaffSystem.Members(s).Filter(m => m.shift == shift && !m.dismissed && StaffSystem.TrainingCost(s, m) != null);
            string label = SHIFT_BY_ID[shift].label;
            if (crew.Count == 0) return Fail($"Everyone on the {label.ToLowerInvariant()} shift is an expert already.");
            double total = 0;
            foreach (var m in crew) total += StaffSystem.TrainingCost(s, m).Value;
            if (s.economy.cash < total) return Fail($"Not enough cash: ${Format.FmtInt(total)} needed.");
            var c = Ctx();
            Helpers.Spend(c, total, $"Training: {label.ToLowerInvariant()} shift", LedgerKind.fee);
            foreach (var m in crew) StaffSystem.TrainUp(m);
            c.fx.Add(new SoundEffect { id = SoundId.success });
            string people = $"{crew.Count} {(crew.Count == 1 ? "person" : "people")}";
            Helpers.Record(c, NotificationSeverity.success, $"{label} shift trained", $"{people} up a level.");
            return Ok($"{label} shift trained: {people} up a level for ${Format.FmtInt(total)}.");
        }

        public CommandResult SetSlotting(SlottingStrategy strategy)
        {
            string text = StrategyText(strategy);
            if (text == null) return Fail("Unknown storage strategy.");
            S().slotting.strategy = strategy;
            return Ok(text);
        }

        public CommandResult RepairDock(string dockId)
        {
            var s = S();
            var d = s.docks[dockId];
            if (d == null || d.status != DockStatus.offline) return Fail("Dock is not offline.");
            // works at the door are not a fault a crew can fix (WarningSystem)
            if (d.works != null) return Fail($"The contractor has {DockName(d)} for its works until {Format.ClockString(d.offlineUntil)}.");
            var ev = !string.IsNullOrEmpty(d.faultEventId) ? s.events.FindFirst(e => e.id == d.faultEventId && !e.resolved) : null;
            if (ev != null)
            {
                string why0 = Blockers.CreditBlocker(s, ev.options.FindFirst(o => o.id == "repair")?.cost ?? 0);
                if (why0 != null) return Fail(why0);
                EventSystem.ResolveEvent(Ctx(), ev.id, "repair");
                return Ok($"Repair crew dispatched to {DockName(d)}.");
            }
            // a crew already on its way cannot be hurried: a second click is not a second bill
            if (Helpers.DockRepairing(s, d)) return Ok($"{DockName(d)} is already due back in {Js.S(Math.Max(1, Math.Ceiling(d.offlineUntil - s.time)))} s.");
            double cost = EventSystem.DockRepairCost(s);
            string why = Blockers.CreditBlocker(s, cost);
            if (why != null) return Fail(why);
            Helpers.Spend(Ctx(), cost, $"Repair {DockName(d)}", LedgerKind.fee);
            d.offlineUntil = Math.Min(d.offlineUntil, s.time + DOCK_REPAIR.seconds);
            return Ok($"Repair crew dispatched to {DockName(d)}.");
        }

        public CommandResult SetAutopilot(bool on)
        {
            S().settings.autopilot = on;
            return Ok(on ? "Yard autopilot on: waiting trucks are assigned free docks." : "Yard autopilot off: you assign every dock.");
        }

        public CommandResult SetTaskPolicy(TaskPolicy policy)
        {
            S().settings.taskPolicy = policy;
            return Ok(policy == TaskPolicy.balanced ? "Forklifts balance inbound and outbound work." : $"Forklifts favour {policy} work.");
        }

        public CommandResult SetChargeThreshold(double pct)
        {
            S().settings.chargeThreshold = Math.Max(10, Math.Min(60, JsMath.Round(pct)));
            return Ok($"Forklifts charge below {Js.S(S().settings.chargeThreshold)}%.");
        }

        /// <summary>How many forklifts a dock door takes on its work at once: 2 (a relay) or 1 (a calmer aisle).</summary>
        public CommandResult SetForkliftsPerDoor(double n)
        {
            int per = JsMath.Round(n) == 1 ? 1 : TaskSystem.DOCK_LANE_comfortable;
            S().settings.forkliftsPerDoor = per;
            return Ok(per == 1 ? "One forklift per door: each unloads and puts away alone, so the aisle stays calmer." : "Two forklifts per door: one at the door while the other puts away and comes back.");
        }

        public CommandResult ReorderSku(string sku)
        {
            var s = S();
            var c = Ctx();
            var pr = Products.Product(sku);
            if (pr.storage == StorageType.cold && !Sites.EffectiveFixtures(s).coldRoom) return Fail("Build a cold room first.");
            if (!s.activeSkus.Contains(sku)) return Fail($"No active client takes {pr.name}: it is not under contract right now.");
            // a delivery already booked brings the stock; a second truck is a fee for nothing
            var pending = Helpers.InboundFor(s, sku);
            if (pending != null)
            {
                string when = pending.eta > s.time ? $"arrives in about {Js.S(Math.Max(1, JsMath.Round(Format.GameMinutes(pending.eta - s.time))))} min" : "is at the site now";
                return Fail($"{pending.id} already brings {pr.name} and {when}.");
            }
            string why = Blockers.CreditBlocker(s, ECONOMY.reorderFee);
            if (why != null) return Fail(why);
            // the cold room or the hazard cage has no position for more: nothing is booked (or paid for); with some, no more than that comes
            string full = ScheduleSystem.ZoneFull(s, sku);
            if (full != null) return Fail($"{char.ToUpperInvariant(full[0])}{full.Substring(1)}: more {pr.name} can come in once orders have taken some out.");
            Helpers.Spend(c, ECONOMY.reorderFee, $"Expedited reorder {sku}", LedgerKind.fee);
            var booking = ScheduleSystem.BookingForSku(s, sku);
            string id = ScheduleSystem.ScheduleInbound(c, new InboundOpts { booking = booking, sku = sku, pallets = (int)Math.Min(Math.Min(booking.pallets[1], 6), ScheduleSystem.ZoneRoom(s, sku)), etaMinutes = 12, expedite = true });
            Helpers.Record(c, NotificationSeverity.info, $"Reorder placed: {pr.name}", id != null ? $"{id} arrives in about 12 min." : "", id != null ? new EntityRef(EntityKind.shipment, id) : null);
            return Ok($"Expedited delivery of {pr.name} booked (${Js.S(ECONOMY.reorderFee)}).");
        }

        // -------------------------------------------------------------------------------------------------------------
        // Damaged and miscounted pallets (also once their decision card has gone)
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Repack a damaged pallet where it stands: in the racks, picked for an order and waiting in a staging lane, on a
        /// forklift's forks, or aboard a truck still at its dock (the claim booked at loading is withdrawn).
        /// </summary>
        public CommandResult RepackPallet(string palletId)
        {
            var s = S();
            var p = s.pallets[palletId];
            if (p == null) return Fail("That pallet has left the site.");
            if (!p.damaged) return Fail($"{p.id} is not damaged.");
            if (p.loc is PalletOnTruck pt)
            {
                var t = s.trucks[pt.truckId];
                if (t == null || !Helpers.IsDockedStatus(t)) return Fail($"{p.id} is aboard {pt.truckId}, which has left its dock.");
            }
            string why = Blockers.CreditBlocker(s, EventSystem.RepackCost(s));
            if (why != null) return Fail(why);
            // a card still open about it is answered, so the repack is paid once
            var ev = EventSystem.OpenPalletEvent(s, EventKind.damagedPallet, p.id);
            if (ev != null) EventSystem.ResolveEvent(Ctx(), ev.id, "repack");
            else EventSystem.RepackPallet(Ctx(), p);
            return Ok($"{p.id} repacked: good as new.");
        }

        /// <summary>
        /// Recount a pallet whose records disagree with what is on it, as its card does: standing in the racks a forklift is
        /// sent to count it; picked for an order or on the move, its records are fixed at once.
        /// </summary>
        public CommandResult RecountPallet(string palletId)
        {
            var s = S();
            var c = Ctx();
            var p = s.pallets[palletId];
            if (p == null) return Fail("That pallet has left the site.");
            if (p.recordedUnits == p.units) return Fail($"{p.id} matches its records.");
            var task = !string.IsNullOrEmpty(p.taskId) ? s.tasks[p.taskId] : null;
            if (task?.type == TaskType.recount) return Fail($"A recount of {p.id} is already booked.");
            if (p.loc is PalletOnTruck pt) return Fail($"{p.id} is already aboard {pt.truckId}.");
            string why = Blockers.CreditBlocker(s, EventSystem.RecountCost(s));
            if (why != null) return Fail(why);
            var ev = EventSystem.OpenPalletEvent(s, EventKind.inventoryMismatch, p.id);
            if (ev != null) EventSystem.ResolveEvent(c, ev.id, "recount");
            else EventSystem.RecountPallet(c, p);
            return Ok(p.recordedUnits == p.units ? $"{p.id} recounted: its records are fixed." : $"Recount booked: a forklift will count {p.id}.");
        }

        // -------------------------------------------------------------------------------------------------------------
        // Upgrades
        // -------------------------------------------------------------------------------------------------------------

        public CommandResult PurchaseUpgrade(UpgradeId id)
        {
            var s = S();
            var c = Ctx();
            if (!Upgrades.UPGRADE_BY_ID.TryGetValue(id, out var def)) return Fail("Unknown upgrade.");
            int level = s.upgrades.Get(id);
            int limit = Sites.UpgradeLimit(def, s);
            if (limit == 0) return Fail("This site already has it.");
            if (level >= limit) return Fail("Already at maximum.");
            if (s.progress.level < def.requiresLevel) return Fail($"Unlocks at network level {def.requiresLevel} ({Levels.LEVELS.At(def.requiresLevel - 1)?.name}).");
            double cost = Upgrades.UpgradeCost(def, level);
            if (s.economy.cash < cost) return Fail($"Not enough cash: ${Format.FmtInt(cost)} needed.");
            Helpers.Spend(c, cost, def.name, LedgerKind.purchase);
            s.upgrades[id] = level + 1;
            // the toast says what the card said: the dock, rack face or charger this site actually gets
            string detail = Sites.UpgradeEffectText(def, level + 1, s);
            switch (id)
            {
                case UpgradeId.expandedStorage:
                case UpgradeId.coldRoom:
                case UpgradeId.fastCharger:
                    InitialState.SyncLayoutState(s);
                    break;
                case UpgradeId.buyForklift:
                {
                    int n = NextForkliftNumber(s);
                    var L = InitialState.SyncLayoutState(s);
                    var f = PlaceNewForklift(s, L, n);
                    f.homeZone = ForkliftHomeZone(ForkliftDocks(L).Count, n);
                    f.@operator = "No operator";
                    StaffSystem.SyncRoster(s);
                    detail = s.staffing.roster.autoCrew
                        ? $"{f.id} joins the fleet. An operator is on the way in to drive it."
                        : $"{f.id} joins the fleet. Add an operator in the Staff tab to drive it.";
                    break;
                }
                case UpgradeId.extraDock:
                    InitialState.SyncLayoutState(s);
                    detail = $"{Sites.UpgradeEffectText(def, level + 1, s)}. Add a dock checker for the new door in the Staff tab.";
                    break;
                case UpgradeId.inboundDock:
                    InitialState.SyncLayoutState(s);
                    detail = $"{Sites.UpgradeEffectText(def, level + 1, s)}: deliveries unload onto it and ride the line to the sort hall. Add a dock checker for the new door in the Staff tab.";
                    break;
                case UpgradeId.yardTractor:
                    YardSystem.EnsureTractor(s);
                    detail = "YT-1 is in its bay east of the docks. It drives to the door a truck is heading for and guides it in.";
                    break;
                case UpgradeId.siteOffice:
                {
                    var lvl = Office.OFFICE_LEVELS[level];
                    detail = $"{lvl.name}: {lvl.desks} desks. Fill them in the Staff tab: an operations manager, logistics coordinators, accountants, IT technicians and account managers each do something for the business.";
                    break;
                }
                case UpgradeId.carPark:
                {
                    var lvl = CarPark.CAR_PARK_LEVELS[level];
                    detail = $"{lvl.name}: {CarPark.CarParkCapacity(level + 1)} bays now, {lvl.blurb}. Nobody has to park on the road while they last.";
                    break;
                }
                case UpgradeId.breakroom:
                {
                    var lvl = Welfare.BREAKROOM_LEVELS[level];
                    detail = $"{lvl.name}: {lvl.seats} seats, {lvl.blurb}. Staff welfare is up (Staff tab), and with it the pace of everyone's work.";
                    break;
                }
                case UpgradeId.sortingArea:
                {
                    InitialState.SyncLayoutState(s);
                    // a sorter joins every shift, so the lanes are cleared from the start
                    foreach (var sh in SHIFT_IDS) if (s.staffing.roster.counts[sh].Get(FloorRole.sorter) == 0) s.staffing.roster.counts[sh][FloorRole.sorter] = 1;
                    StaffSystem.SyncRoster(s);
                    // its first conveyor comes with it, at the dock nearest the sorting area that is not the site's only one
                    var dock = ConveyorSystem.ConveyorDockFor(s);
                    if (dock != null) FitConveyor(dock.id, true);
                    detail = $"Eight sort lanes in the east hall, a sorter on every shift{(dock != null ? $" and a conveyor from Dock {dock.number}" : "")}. Deliveries ride the conveyor to the lanes and are scanned, checked and labelled before a forklift puts them away by demand. More sorters in the Staff tab.";
                    break;
                }
                case UpgradeId.pedestrianBarriers:
                    detail = "Guard rails and marked walkways keep people on foot apart from the forklifts: most close passes are behind a rail now. The safety score is in the Staff tab.";
                    break;
                case UpgradeId.safetyTraining:
                    detail = "Every crew is trained and every new hire briefed: a near miss is less than half as likely to end in an accident. The safety score is in the Staff tab.";
                    break;
            }
            ProgressionSystem.RefreshActiveSkus(s);
            // the staff welfare (the breakroom above all) is cached for the tick: the Staff tab follows at once
            StaffSystem.WelfareChanged(s);
            c.fx.Add(new SoundEffect { id = SoundId.success });
            // shown as well as logged: it says what this site got, and what is left to do (an operator, a dock checker)
            Helpers.Notify(c, NotificationSeverity.success, $"Upgrade: {def.name}", detail, null, true, detail.Contains("Staff tab") ? NotificationLink.staff : (NotificationLink?)null);
            // the guided shift's upgrade step is done once something is bought
            if (s.tutorial.active && s.tutorial.step == Tutorial.TUTORIAL_STEP.upgrades) ProgressionSystem.SetTutorialStep(s, Tutorial.TUTORIAL_STEP.contracts);
            return Ok($"{def.name} purchased. {detail}");
        }

        /// <summary>
        /// Grow the building to its next size: another dock and more rack lines are built, and bigger trucks can come in
        /// (lorries at Warehouse size, artics at Distribution centre size). Bigger contract offers follow.
        /// </summary>
        public CommandResult ExpandWarehouse()
        {
            var s = S();
            var c = Ctx();
            string why = Warehouse.GrowBlocker(s, s.progress.level, s.reputation);
            if (why != null) return Fail(why);
            var next = Warehouse.NextSize(s);
            if (s.economy.cash < next.cost) return Fail($"Not enough cash: ${Format.FmtInt(next.cost)} needed.");
            var before = new HashSet<string>(s.docks.Keys);
            Helpers.Spend(c, next.cost, $"Grew into a {next.name.ToLowerInvariant()}", LedgerKind.purchase);
            var b = s.building;
            s.building = new BuildingState { size = next.size, expansions = (b?.expansions ?? 0) + 1, sorting = b?.sorting, hub = b?.hub };
            var L = InitialState.SyncLayoutState(s);
            // a hub's bigger hall takes a bigger sorting crew: a sorter more on every shift
            if (s.building.hub == true)
            {
                int n = InitialState.HubSorters(s);
                foreach (var sh in SHIFT_IDS) s.staffing.roster.counts[sh][FloorRole.sorter] = Math.Max(s.staffing.roster.counts[sh].Get(FloorRole.sorter), n);
                StaffSystem.SyncRoster(s);
            }
            // at a hub the new doors are loading docks in the south wall and inbound doors in the north wall, named apart
            var added = L.docks.Filter(d => !before.Contains(d.id));
            int newDocks = added.Count;
            string Words(List<DockDef> ds, string one, string many) => ds.Count == 1 ? $"{one} {ds[0].number}" : ds.Count > 1 ? $"{ds.Count} {many}" : "";
            var parts = new List<string>
            {
                Words(added.Filter(d => d.side != DockSide.north), "Dock", "docks"),
                Words(added.Filter(d => d.side == DockSide.north), "Inbound door", "inbound doors"),
                $"{next.adds.rackFaces} more rack line{(next.adds.rackFaces == 1 ? "" : "s")}",
            }.Filter(x => x.Length > 0);
            string built = Regex.Replace(string.Join(", ", parts), ", ([^,]*)$", " and $1");
            string detail = $"{built} built, and {Warehouse.SizeNames(Warehouse.SiteTrucks(s))} can come in now. Bigger contract offers will follow.{(newDocks > 0 ? $" Add a dock checker for the new door{(newDocks == 1 ? "" : "s")} in the Staff tab." : "")}";
            c.fx.Add(new SoundEffect { id = SoundId.success });
            Helpers.Notify(c, NotificationSeverity.success, $"{s.siteName} is now a {next.name.ToLowerInvariant()}", detail, null, true, newDocks > 0 ? NotificationLink.staff : NotificationLink.contracts);
            return Ok($"Grew into a {next.name.ToLowerInvariant()}. {detail}");
        }

        // -------------------------------------------------------------------------------------------------------------
        // Events & tutorial
        // -------------------------------------------------------------------------------------------------------------

        public CommandResult ResolveEvent(string eventId, string optionId)
        {
            var s = S();
            // a paid option past the credit line is refused and the card stays open; the defaults are all free
            var ev = s.events.FindFirst(e => e.id == eventId && !e.resolved);
            string why = ev != null ? Blockers.CreditBlocker(s, ev.options.FindFirst(o => o.id == optionId)?.cost ?? 0) : null;
            if (why != null) return Fail(why);
            return EventSystem.ResolveEvent(Ctx(), eventId, optionId) ? Ok("Decision applied.") : Fail("That decision has already been made.");
        }

        public CommandResult TutorialAdvance(int toStep)
        {
            var s = S();
            if (!s.tutorial.active) return Fail("Tutorial is not running.");
            // the step's wait for the player counts from now (ProgressionSystem.TUTORIAL_WAIT_YARD)
            if (toStep > s.tutorial.step) ProgressionSystem.SetTutorialStep(s, Math.Min(Tutorial.TUTORIAL_STEP.done, toStep));
            // the last step ends the shift now, not at the next progression check
            if (s.tutorial.step >= Tutorial.TUTORIAL_STEP.done) ProgressionSystem.TutorialSystem(Ctx());
            return Ok("");
        }

        /// <summary>End the guided shift early. Harmless when it is not running: the state is already as a skip leaves it.</summary>
        public CommandResult SkipTutorial()
        {
            // as a shift that handed the yard over ends by itself once nothing is left for the player
            ProgressionSystem.EndTutorialEarly(Ctx());
            return Ok("Tutorial skipped. Yard autopilot is on.");
        }
    }
}
