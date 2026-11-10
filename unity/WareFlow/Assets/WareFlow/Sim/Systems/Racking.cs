using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Operations;
using static WareFlow.Sim.Config.StockControl;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// The racking (round 5, Config/StockControl RACKING; HSG76 and SEMA's code of practice). A forklift setting down or
    /// lifting a pallet at a rack position now and then knocks the upright (Handled: more with a rookie or a lead foot
    /// aboard, a crew rushing for the pallet bonus or the small hours, less with safety training). Most knocks are green,
    /// within limits and only recorded; an amber one keeps its bay from being refilled until the racking contractor repairs
    /// it at the next visit; a red one has the bay offloaded at once and kept out of use, and the card asks whether to call
    /// the contractor out now. A driver may report a knock at once; otherwise the morning rack walk finds it. A red bay
    /// nobody knows about, still loaded, may come down: the pallets in it are damaged and it is out of use while it is
    /// rebuilt. Every roll is a hash of the seed, the tick and what it is about (SafetySystem.SafetyRoll), never the game's
    /// random stream. None while the guided first shift runs, and none at the parcel hub, whose holding rows are on the
    /// floor (nor in the hazard cage, which has no racking).
    /// </summary>
    public static class Racking
    {
        const double HOUR = SIM_SECONDS_PER_GAME_MINUTE * 60;

        /// <summary>A position with racking to knock: a rack position, not the hub's holding rows nor the hazard cage.</summary>
        public static bool Racked(SiteLayout L, SlotDef def) => def != null && def.kind == SlotKind.rack && !L.hub && def.zone != SlotZone.hazard;

        /// <summary>The bay's name: "Rack 2 · bay 5" (the position's label without its level).</summary>
        public static string BayLabel(SlotDef def)
        {
            string l = def.label ?? def.id;
            int i = l.LastIndexOf(" · level", StringComparison.Ordinal);
            return i > 0 ? l.Substring(0, i) : l;
        }

        /// <summary>Every position of the bay a position is in (every level of it).</summary>
        public static List<string> BaySlots(SiteLayout L, SlotDef def)
        {
            var o = new List<string>();
            foreach (var id in L.rackSlotIds)
            {
                var d = L.slots[id];
                if (d.group == def.group && d.bay == def.bay && d.zone == def.zone) o.Add(id);
            }
            return o;
        }

        /// <summary>The damage on record for the bay a position is in, if any.</summary>
        public static RackDamage DamageAt(GameState s, string slotId)
        {
            var list = s.stock?.racking;
            if (list == null) return null;
            foreach (var d in list) if (d.slots.Contains(slotId)) return d;
            return null;
        }

        /// <summary>A position out of use for damaged racking (Helpers.SlotFree keeps put-aways out of it).</summary>
        public static bool IsOut(GameState s, string slotId) => s.slots[slotId]?.isOut == true;

        /// <summary>What the call-out and the routine repair cost at this site now (at the site's scale, as the incident cards' prices are).</summary>
        public static double CalloutCost(GameState s) => EventSystem.Scaled(s, RACKING.calloutCost);
        public static double RoutineCost(GameState s) => EventSystem.Scaled(s, RACKING.routineCost);

        /// <summary>The chance this forklift knocks the racking at a rack position now.</summary>
        public static double StrikeChance(GameState s, Forklift f)
        {
            double k = RACKING.strikeChance;
            var d = StaffSystem.DriverOf(s, f);
            if (d != null)
            {
                k *= RACKING.skill[Staff.SkillLevel(d.xp) - 1];
                if (d.trait == StaffTraitId.leadFoot) k *= RACKING.leadFoot;
                if (d.trait == StaffTraitId.ecoDriver || d.course == StaffTraitId.ecoDriver) k *= RACKING.ecoDriver;
            }
            if (PolicySystem.BonusNow(s)) k *= RACKING.bonus;
            double h = Format.HourOf(s.time);
            if (h >= SMALL_HOURS.from && h < SMALL_HOURS.to) k *= RACKING.smallHours;
            if (SafetySystem.HasSafetyTraining(s)) k *= RACKING.training;
            return k;
        }

        /// <summary>A forklift sets down or lifts a pallet at a position (ForkliftSystem): now and then it knocks the racking.</summary>
        public static void Handled(SimContext ctx, Forklift f, string slotId)
        {
            var s = ctx.s;
            if (s.tutorial.active || f == null || string.IsNullOrEmpty(slotId)) return;
            var def = ctx.L.slots[slotId];
            if (!Racked(ctx.L, def)) return;
            if (SafetySystem.SafetyRoll(s.seed, s.tick, f.id, 51) >= StrikeChance(s, f)) return;
            Strike(ctx, f, def);
        }

        /// <summary>A knock to the racking at a position, graded by a hash: green is only recorded, amber or red goes on the list.</summary>
        public static RackDamage Strike(SimContext ctx, Forklift f, SlotDef def, RackGrade? grade = null)
        {
            var s = ctx.s;
            var st = StockSystem.Of(s);
            st.today.strikes++;
            string fid = f?.id ?? "a forklift";
            if (grade == null)
            {
                double g = SafetySystem.SafetyRoll(s.seed, s.tick, fid, 52);
                if (g < RACKING.green)
                {
                    Helpers.Record(ctx, NotificationSeverity.info, $"Racking knocked: {BayLabel(def)}", $"{fid} knocked an upright of {BayLabel(def)}. Green: within the limits, recorded and watched at the rack walk.", new EntityRef(EntityKind.slot, def.id));
                    return null;
                }
                grade = g < RACKING.green + RACKING.amber ? RackGrade.amber : RackGrade.red;
            }
            var existing = DamageAt(s, def.id);
            if (existing != null)
            {
                // knocked again: the worse of the two (a bay already down stays down)
                if (existing.grade == RackGrade.collapsed || grade.Value <= existing.grade) return existing;
                existing.grade = grade.Value;
                existing.at = s.time;
                existing.forkliftId = fid;
                if (existing.foundAt != null) Found(ctx, existing, $"{fid} knocked it again");
                return existing;
            }
            var d = new RackDamage
            {
                id = $"RD-{++st.rackSeq}",
                group = def.group,
                bay = def.bay,
                label = BayLabel(def),
                slots = BaySlots(ctx.L, def),
                grade = grade.Value,
                at = s.time,
                forkliftId = fid,
            };
            (st.racking ??= new List<RackDamage>()).Add(d);
            double report = SafetySystem.HasSafetyTraining(s) ? RACKING.reportedTrained : RACKING.reported;
            if (f != null && SafetySystem.SafetyRoll(s.seed, s.tick, fid, 53) < report)
            {
                d.reported = true;
                var driver = StaffSystem.DriverOf(s, f);
                Found(ctx, d, $"{(driver != null ? driver.name : "The driver")} reported knocking it with {fid}");
            }
            return d;
        }

        /// <summary>
        /// Damage found (reported, or at the rack walk): the bay is kept from being refilled and its repair booked at the
        /// contractor's next visit; a red bay is offloaded (Run) and its card asks about a call-out.
        /// </summary>
        public static void Found(SimContext ctx, RackDamage d, string how)
        {
            var s = ctx.s;
            bool first = d.foundAt == null;
            d.foundAt ??= s.time;
            if (first) StockSystem.Of(s).today.damaged++;
            foreach (var id in d.slots) if (s.slots[id] != null) s.slots[id].isOut = true;
            d.repairAt ??= s.time + RACKING.routineHours * HOUR;
            var entity = new EntityRef(EntityKind.slot, d.slots.Count > 0 ? d.slots[0] : null);
            if (d.grade == RackGrade.red)
                Helpers.Record(ctx, NotificationSeverity.warning, $"Racking damaged (red): {d.label}", $"{how}. Red damage: the bay is being unloaded and nothing goes into it until the racking contractor repairs it.", entity);
            if (d.grade == RackGrade.amber)
                Helpers.Notify(
                    ctx,
                    NotificationSeverity.warning,
                    $"Racking damaged (amber): {d.label}",
                    $"{how}. Amber damage: nothing goes into the bay until the racking contractor repairs it at the next visit, about {Format.ClockString(d.repairAt.Value)} ({Format.FmtMoney(RoutineCost(s))}). The pallets in it stay where they are.",
                    entity,
                    false);
            // a red bay's card (RaiseCards) says the rest
        }

        // -------------------------------------------------------------------------------------------------------------
        // The tick (InventorySystem, once a sim second)
        // -------------------------------------------------------------------------------------------------------------

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            if (s.tutorial.active) return;
            Walk(ctx);
            var list = s.stock?.racking;
            if (list == null) return;
            foreach (var d in new List<RackDamage>(list))
            {
                if (d.foundAt == null)
                {
                    if (d.grade == RackGrade.red && Loaded(s, d) && SafetySystem.SafetyRoll(s.seed, s.tick, d.id, 54) < RACKING.collapsePerHour / (HOUR / (30 * TICK))) Collapse(ctx, d);
                    continue;
                }
                if (s.time >= d.repairAt)
                {
                    Repair(ctx, d);
                    continue;
                }
                if (d.grade != RackGrade.amber) Offload(ctx, d);
            }
            RaiseCard(ctx);
            if (list.Count == 0) s.stock.racking = null;
        }

        /// <summary>Pallets stand in the bay's positions.</summary>
        static bool Loaded(GameState s, RackDamage d)
        {
            foreach (var id in d.slots) if (!string.IsNullOrEmpty(s.slots[id]?.palletId)) return true;
            return false;
        }

        /// <summary>The morning rack walk (RACKING.walkHour): every knock nobody reported is found.</summary>
        static void Walk(SimContext ctx)
        {
            var s = ctx.s;
            var st = s.stock;
            if (st == null || st.walkDay >= s.day || Format.HourOf(s.time) < RACKING.walkHour) return;
            st.walkDay = s.day;
            if (st.racking == null) return;
            foreach (var d in st.racking) if (d.foundAt == null) Found(ctx, d, "Found at the morning rack walk");
        }

        /// <summary>Offload a red bay: each pallet standing free in it is moved to another rack position (one picked for an order is picked from it).</summary>
        static void Offload(SimContext ctx, RackDamage d)
        {
            var s = ctx.s;
            var L = ctx.L;
            foreach (var id in d.slots)
            {
                string pid = s.slots[id]?.palletId;
                var p = !string.IsNullOrEmpty(pid) ? s.pallets[pid] : null;
                if (p == null || !string.IsNullOrEmpty(p.taskId) || !string.IsNullOrEmpty(p.shipmentId)) continue;
                var def = L.slots[id];
                string to = SlottingSystem.ChooseStorageSlot(ctx, p.sku, def.x, def.z, p.sorted == true);
                if (to == null) continue;
                var k = Factories.CreateTask(s, TaskType.move, new EndpointSlot(id), new EndpointSlot(to), new TaskOpts { palletId = p.id, destSlot = to, priority = TaskSystem.TaskPriority(s, TaskType.move, null, null) });
                s.slots[to].reservedBy = k.id;
            }
        }

        /// <summary>The contractor has repaired the bay: back in use, and a routine repair paid for.</summary>
        static void Repair(SimContext ctx, RackDamage d)
        {
            var s = ctx.s;
            foreach (var id in d.slots) if (s.slots[id] != null) s.slots[id].isOut = null;
            s.stock.racking.Remove(d);
            if (d.callout != true && d.grade != RackGrade.collapsed) Helpers.Spend(ctx, RoutineCost(s), $"Racking repair: {d.label}", LedgerKind.fee);
            Helpers.Record(ctx, NotificationSeverity.success, $"Racking repaired: {d.label}", d.grade == RackGrade.collapsed ? "The bay is rebuilt and back in use." : "The contractor has repaired the bay: it is back in use.", new EntityRef(EntityKind.slot, d.slots.Count > 0 ? d.slots[0] : null));
        }

        /// <summary>
        /// A red bay nobody knew about comes down: the pallets in it are damaged, the bay is out of use while it is rebuilt,
        /// and it goes on the accident record (a dangerous occurrence; on the real books the insurer pays above the excess).
        /// </summary>
        public static void Collapse(SimContext ctx, RackDamage d)
        {
            var s = ctx.s;
            d.grade = RackGrade.collapsed;
            d.foundAt = s.time;
            d.callout = true;
            d.repairAt = s.time + RACKING.collapseHours * HOUR;
            StockSystem.Of(s).today.damaged++;
            int hit = 0;
            foreach (var id in d.slots)
            {
                var st = s.slots[id];
                if (st == null) continue;
                st.isOut = true;
                var p = !string.IsNullOrEmpty(st.palletId) ? s.pallets[st.palletId] : null;
                if (p != null && !p.damaged)
                {
                    p.damaged = true;
                    hit++;
                }
            }
            double cost = Business.On(s) ? INSURANCE.excess : EventSystem.Scaled(s, RACKING.collapseCost);
            Helpers.Spend(ctx, cost, $"Racking collapse: {d.label}", LedgerKind.fee);
            var safety = s.safety ??= SafetySystem.EmptySafety();
            safety.accidents++;
            safety.accidentDays.Add(s.day);
            if (safety.accidentDays.Count > 8) safety.accidentDays.RemoveAt(0);
            safety.lastAccidentAt = s.time;
            Helpers.AdjustReputation(s, RACKING.collapseReputation, ReputationCause.safety);
            string ago = Format.FmtDuration(Format.GameMinutes(s.time - d.at));
            string pay = Business.On(s)
                ? $"Your insurer pays for the rebuild and the goods above the {Format.FmtMoney(INSURANCE.excess)} excess; next month's premium rises with it."
                : $"The rebuild costs {Format.FmtMoney(cost)}.";
            string fix = SafetySystem.HasSafetyTraining(s) ? "" : " Safety training makes drivers more careful and far likelier to report a knock.";
            Helpers.Notify(
                ctx,
                NotificationSeverity.critical,
                $"Racking collapse: {d.label}",
                $"The bay {d.forkliftId} knocked {ago} ago came down: nobody had reported the damage and the morning rack walk had not come round. {Format.Plural(hit, "pallet")} in it {(hit == 1 ? "is" : "are")} damaged, and the bay is out of use for about {Js.S(RACKING.collapseHours)} hours while it is rebuilt. Nobody was hurt. {pay}{fix}",
                new EntityRef(EntityKind.slot, d.slots.Count > 0 ? d.slots[0] : null),
                true,
                NotificationLink.upgrades);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The card for a red bay
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>A red bay found and not yet carded gets its card once no other decision is open.</summary>
        static void RaiseCard(SimContext ctx)
        {
            var s = ctx.s;
            if (s.events.Any(e => !e.resolved)) return;
            RackDamage d = null;
            foreach (var x in s.stock.racking)
                if (x.grade == RackGrade.red && x.foundAt != null && x.eventId == null && x.callout != true && s.time < x.repairAt) { d = x; break; }
            if (d == null) return;
            double callout = CalloutCost(s);
            double routine = RoutineCost(s);
            string how = d.reported == true ? $"{d.forkliftId}'s driver reported knocking it" : "The morning rack walk found it";
            var ev = EventSystem.RaiseCard(
                ctx,
                EventKind.rackDamage,
                $"Racking damaged: {d.label}",
                $"{how}. Red: the bay is being unloaded and nothing goes into it until it is repaired ({Format.Plural(d.slots.Count, "position")} out of use). The racking contractor's next visit is about {Format.ClockString(d.repairAt.Value)}.",
                EventSeverity.warning,
                new List<EventOption>
                {
                    EventSystem.Option("callout", $"Call out the contractor · ${Format.FmtInt(callout)}", OptionTone.primary, $"Repaired in about {Js.S(RACKING.calloutHours)} hours", callout),
                    EventSystem.Option("routine", "Wait for the routine visit", OptionTone.neutral, $"{Format.FmtMoney(routine)} at the visit; the bay stays out until then"),
                },
                "routine",
                new EntityRef(EntityKind.slot, d.slots.Count > 0 ? d.slots[0] : null),
                new EventData { forkliftId = d.forkliftId });
            if (ev != null) d.eventId = ev.id;
        }

        /// <summary>The damage a card is about (its id on the damage record).</summary>
        static RackDamage OfCard(GameState s, GameEvent ev) => s.stock?.racking?.FindFirst(x => x.eventId == ev.id);

        /// <summary>The card's bay was repaired before an answer came: nothing left to decide.</summary>
        public static bool Overtaken(GameState s, GameEvent ev)
        {
            var d = OfCard(s, ev);
            return d == null || d.callout == true || s.time >= d.repairAt;
        }

        /// <summary>The card answered: a call-out is paid now and the bay repaired within RACKING.calloutHours; else the routine visit.</summary>
        public static void Resolve(SimContext ctx, GameEvent ev, string optionId, double cost)
        {
            var s = ctx.s;
            var d = OfCard(s, ev);
            if (d == null || optionId != "callout" || d.callout == true || s.time >= d.repairAt) return;
            Helpers.Spend(ctx, cost > 0 ? cost : CalloutCost(s), $"Racking call-out: {d.label}", LedgerKind.fee);
            d.callout = true;
            d.repairAt = Math.Min(d.repairAt ?? double.PositiveInfinity, s.time + RACKING.calloutHours * HOUR);
        }
    }
}
