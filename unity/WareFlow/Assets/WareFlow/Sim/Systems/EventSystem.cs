using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// EventSystem (the original `systems/eventSystem.ts`): occasional operational incidents that ask the player for a
    /// decision. Only one decision is open at a time; each has a default that is applied if the player lets the timer run out.
    /// </summary>
    public static class EventSystem
    {
        static EventOption Opt(string id, string label, OptionTone tone, string hint, double cost = 0)
        {
            var o = new EventOption { id = id, label = label, tone = tone, hint = hint };
            if (cost != 0 && !double.IsNaN(cost)) o.cost = cost;
            return o;
        }

        /// <summary>
        /// How much bigger than a newly opened site's the incident cards here are (INCIDENT): the shipments a day the site's
        /// clients book against INCIDENT.reference, from 1 (every site as it opens) to INCIDENT.maxScale, in hundredths.
        /// </summary>
        public static double IncidentScale(GameState s) =>
            MathUtil.Clamp(JsMath.Round(Daily.BookedShipments(new[] { s }) / INCIDENT.reference * 100) / 100, 1, INCIDENT.maxScale);

        /// <summary>
        /// A price at this site's scale (at most INCIDENT.maxPriceScale), to the nearest $50, or $10 for one under $250 (the
        /// price itself at a scale of 1).
        /// </summary>
        public static double Scaled(GameState s, double cost)
        {
            double k = Math.Min(IncidentScale(s), INCIDENT.maxPriceScale);
            if (k <= 1) return cost;
            double step = cost < 250 ? 10 : 50;
            return JsMath.Round(cost * k / step) * step;
        }

        /// <summary>What a repair, a reroute, a recount and a repack cost at this site now.</summary>
        public static double DockRepairCost(GameState s) => Scaled(s, DOCK_REPAIR.cost);
        public static double ForkliftRepairCost(GameState s) => Scaled(s, FORKLIFT_REPAIR.cost);
        public static double RerouteCost(GameState s) => Scaled(s, INCIDENT.rerouteCost);
        public static double RecountCost(GameState s) => Scaled(s, ECONOMY.recountCost);
        public static double RepackCost(GameState s) => Scaled(s, ECONOMY.repackCost);

        /// <summary>A count on a card at this site's scale (a rush order's pallets, a surge's loads): the count itself at a scale of 1.</summary>
        static int ScaledCount(GameState s, int n)
        {
            double k = IncidentScale(s);
            return k <= 1 ? n : (int)JsMath.Round(n * k);
        }

        /// <summary>What repairing this forklift costs: the price its open breakdown card states, or the site's price now.</summary>
        public static double BreakdownRepairCost(GameState s, string forkliftId) =>
            s.events.FindFirst(e => !e.resolved && e.kind == EventKind.forkliftBreakdown && e.data.forkliftId == forkliftId)?.options.FindFirst(o => o.id == "repair")?.cost ?? ForkliftRepairCost(s);

        /// <summary>What an option of a card costs as the card stated it, or the fallback for a card from before cards kept their price.</summary>
        static double OptionCost(GameEvent ev, string optionId, double fallback) => ev.options.FindFirst(o => o.id == optionId)?.cost ?? fallback;

        /// <summary>Game minutes from a rush order's arrival until its truck must be out of the gate.</summary>
        static readonly double RUSH_MINUTES = JsMath.Round(50 * Contracts.STANDARD.rushWindow);

        /// <summary>The shipment's booked arrival follows its truck's, so tracking and the truck panel agree.</summary>
        static void SyncEta(GameState s, Truck t)
        {
            var sh = s.shipments[t.shipmentId];
            if (sh != null) sh.eta = t.eta;
        }

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            foreach (var ev in new List<GameEvent>(s.events))
            {
                if (ev.resolved) continue;
                if (s.time >= ev.expiresAt) ResolveEvent(ctx, ev.id, ev.defaultOption, true);
                // a decision held while the site was in the background can outlast what it was about: nothing is left to decide
                else if (Overtaken(s, ev)) ResolveEvent(ctx, ev.id, ev.defaultOption);
            }
            // keep recently resolved events briefly so the UI can animate them out
            s.events = s.events.Filter(e => !e.resolved || s.time - e.expiresAt < 20);
            if (s.tutorial.active) return;
            bool open = s.events.Any(e => !e.resolved);
            if (open || s.time < s.scheduler.nextEventAt) return;
            var created = CreateRandomEvent(ctx);
            // a breakdown a service caught takes its turn like a decision (the next comes no sooner than after one)
            // the career's difficulty spaces the cards out or closer together (exactly as it is on Standard)
            s.scheduler.nextEventAt = s.time + (created != null || caught ? Rng.Rand(s, EVENTS.minGap, EVENTS.maxGap) * DIFFICULTY.Of(s.progress).eventGap : 20);
        }

        /// <summary>The event's subject has passed on its own, or so nearly that a repair would not bring it back any sooner.</summary>
        static bool Overtaken(GameState s, GameEvent ev)
        {
            var d = ev.data;
            switch (ev.kind)
            {
                case EventKind.dockFault:
                {
                    var dock = !string.IsNullOrEmpty(d.dockId) ? s.docks[d.dockId] : null;
                    return dock == null || dock.status != DockStatus.offline || Helpers.DockRepairing(s, dock);
                }
                case EventKind.forkliftBreakdown:
                {
                    var f = !string.IsNullOrEmpty(d.forkliftId) ? s.forklifts[d.forkliftId] : null;
                    return f == null || f.brokenUntil - s.time <= FORKLIFT_REPAIR.seconds;
                }
                case EventKind.trafficDelay:
                case EventKind.earlyArrival:
                {
                    var t = !string.IsNullOrEmpty(d.truckId) ? s.trucks[d.truckId] : null;
                    return t == null || t.spawned;
                }
                case EventKind.damagedPallet:
                    return !(!string.IsNullOrEmpty(d.palletId) && s.pallets[d.palletId] != null);
                case EventKind.sickCall:
                case EventKind.dockWorks:
                case EventKind.powerLimit:
                    return WarningSystem.Overtaken(s, ev);
                case EventKind.staffNotice:
                    return MoraleSystem.Overtaken(s, ev);
                case EventKind.rackDamage:
                    return Racking.Overtaken(s, ev);
                default:
                    return false;
            }
        }

        static readonly EventKind[] KINDS =
        {
            EventKind.rushOrder, EventKind.forkliftBreakdown, EventKind.trafficDelay, EventKind.dockFault,
            EventKind.inventoryMismatch, EventKind.earlyArrival, EventKind.peakSurge, EventKind.damagedPallet,
        };

        /// <summary>What the research programme does to a card's weight in the draw (ResearchSystem): 1 for every card until a project changes it.</summary>
        static double ResearchWeight(GameState s, EventKind k) =>
            k == EventKind.damagedPallet ? ResearchSystem.DamagedWeight(s) : k == EventKind.forkliftBreakdown ? ResearchSystem.BreakdownWeight(s) : k == EventKind.rushOrder ? ResearchSystem.RushWeight(s) : 1;

        static double Weight(EventKind k)
        {
            switch (k)
            {
                case EventKind.rushOrder: return 1.3;
                case EventKind.forkliftBreakdown: return 1;
                case EventKind.trafficDelay: return 1;
                case EventKind.dockFault: return 0.8;
                case EventKind.inventoryMismatch: return 0.9;
                case EventKind.earlyArrival: return 0.9;
                case EventKind.peakSurge: return 0.6;
                case EventKind.damagedPallet: return 0.8;
                default: return 0;
            }
        }

        /// <summary>
        /// A breakdown caught by a forklift's service this time round: no decision is raised in its place. One per thread:
        /// the game ticks on one, but the tests run games on several at once, and a catch in one game must not stop
        /// another's card (or make it draw again).
        /// </summary>
        [System.ThreadStatic] static bool caught;

        static GameEvent CreateRandomEvent(SimContext ctx)
        {
            var s = ctx.s;
            caught = false;
            var last = s.scheduler.lastEventKinds;
            var recent = last.GetRange(Math.Max(0, last.Count - 2), Math.Min(2, last.Count));
            var kinds = new List<EventKind>();
            foreach (var k in KINDS) if (!recent.Contains(k)) kinds.Add(k);
            // IT keeps the warehouse system honest, so stock goes missing (or uncounted) less often
            double mismatch = OfficeEffects.Of(s).mismatch;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                // grouped storage keeps each product together, so stock goes missing (or uncounted) less often
                var kind = Rng.WeightedPick(s, kinds, k => Weight(k) * (k == EventKind.inventoryMismatch ? mismatch * (s.slotting?.strategy == SlottingStrategy.grouped ? 0.4 : 1) : 1) * ResearchWeight(s, k));
                var ev = BuildEvent(ctx, kind);
                if (caught) return null;
                if (ev != null)
                {
                    s.events.Add(ev);
                    s.scheduler.lastEventKinds.Add(kind);
                    if (s.scheduler.lastEventKinds.Count > 4) s.scheduler.lastEventKinds.RemoveAt(0);
                    ctx.fx.Add(new SoundEffect { id = ev.severity == EventSeverity.info ? SoundId.chime : SoundId.warning });
                    return ev;
                }
            }
            return null;
        }

        /// <summary>Raise a specific event now (debug tools and tests). Null when its preconditions are not met.</summary>
        public static GameEvent TriggerEvent(SimContext ctx, EventKind kind) => Raise(ctx, BuildEvent(ctx, kind));

        /// <summary>A card's option (for the cards other systems raise: WarningSystem, MoraleSystem).</summary>
        public static EventOption Option(string id, string label, OptionTone tone, string hint, double cost = 0) => Opt(id, label, tone, hint, cost);

        /// <summary>
        /// Put up a decision card made outside the random draw (a warned incident, a staff notice), with its sound. The
        /// caller checks that no other decision is open, as the random draw does.
        /// </summary>
        public static GameEvent RaiseCard(SimContext ctx, EventKind kind, string title, string message, EventSeverity severity, List<EventOption> options, string def, EntityRef entity, EventData data)
        {
            var ev = Base(ctx.s, kind, title, message, severity, options, def);
            ev.entity = entity;
            ev.data = data ?? new EventData();
            return Raise(ctx, ev);
        }

        /// <summary>An event made outside the random draw put up for the player, with its sound (null stays null).</summary>
        static GameEvent Raise(SimContext ctx, GameEvent ev)
        {
            if (ev == null) return null;
            ctx.s.events.Add(ev);
            ctx.fx.Add(new SoundEffect { id = ev.severity == EventSeverity.info ? SoundId.chime : SoundId.warning });
            return ev;
        }

        static GameEvent Base(GameState s, EventKind kind, string title, string message, EventSeverity severity, List<EventOption> options, string def) => new GameEvent
        {
            id = Factories.NextEventId(s),
            kind = kind,
            title = title,
            message = message,
            severity = severity,
            createdAt = s.time,
            expiresAt = s.time + EVENTS.decisionTimeout,
            options = options,
            defaultOption = def,
            resolved = false,
            chosen = null,
            entity = null,
            data = new EventData(),
        };

        static GameEvent BuildEvent(SimContext ctx, EventKind kind)
        {
            var s = ctx.s;
            var L = ctx.L;
            switch (kind)
            {
                case EventKind.rushOrder:
                {
                    var inv = Helpers.ComputeInventory(s, L);
                    var skus = s.activeSkus.Filter(k => (inv[k]?.pallets ?? 0) - (inv[k]?.reserved ?? 0) >= 2);
                    if (skus.Count == 0) return null;
                    string sku = Rng.Pick(s, skus);
                    // more pallets at a busier site (as many as are in stock)
                    int pallets = Math.Min(ScaledCount(s, Rng.RandInt(s, 2, 4)), inv[sku].pallets - inv[sku].reserved);
                    double minutes = RUSH_MINUTES;
                    // the allowance runs to the exit gate; its truck must pull out of the dock the drive out of the yard sooner
                    // (and its booked slot allows for the dock routine too: DockLock)
                    double leaveWithin = minutes - Format.GameMinutes(EXIT_ALLOWANCE) + Format.GameMinutes(DockLock.BookedIn + DockLock.BookedOut);
                    string client = ScheduleSystem.BookingForSku(s, sku).client;
                    var ev = Base(
                        s,
                        kind,
                        "Rush order",
                        $"{(!string.IsNullOrEmpty(client) ? $"{client} asks for a priority shipment" : "Priority shipment requested")}: {pallets} pallets of {Products.Product(sku).name}. The truck arrives in about 8 min and must leave within {Js.S(leaveWithin)} min of arriving, for a {Js.S(JsMath.Round((ECONOMY.rushMult - 1) * 100))}% premium.",
                        EventSeverity.info,
                        new List<EventOption> { Opt("accept", "Accept", OptionTone.primary, "Premium revenue, tight deadline"), Opt("decline", "Decline", OptionTone.neutral, "Small reputation loss") },
                        "decline");
                    ev.data = new EventData { sku = sku, units = pallets, minutes = minutes };
                    return ev;
                }
                case EventKind.forkliftBreakdown:
                {
                    var fl = s.forklifts.Values.Filter(f => CanBreakDown(s, f));
                    if (fl.Count < 2) return null;
                    var f = Rng.Pick(s, fl);
                    // a fault on a forklift serviced lately may be caught before it fails (Maintenance: its own random stream)
                    if (Maintenance.FaultCaught(ctx, f))
                    {
                        caught = true;
                        return null;
                    }
                    return BreakdownEvent(ctx, f);
                }
                case EventKind.trafficDelay:
                {
                    var trucks = s.trucks.Values.Filter(t => (t.status == TruckStatus.scheduled || t.status == TruckStatus.delayed) && t.spawnAt - s.time > 8 && t.delayMinutes == 0);
                    if (trucks.Count == 0) return null;
                    var t = Rng.Pick(s, trucks);
                    int minutes = Rng.RandInt(s, 18, 32);
                    double delay = Format.SimSecondsFromGameMinutes(minutes);
                    t.delayMinutes = minutes;
                    t.spawnAt += delay;
                    t.eta += delay;
                    SyncEta(s, t);
                    t.status = TruckStatus.delayed;
                    double reroute = RerouteCost(s);
                    var ev = Base(
                        s,
                        kind,
                        "Traffic delay",
                        $"{t.id} ({t.direction}) is stuck in traffic. New arrival {Format.ClockString(t.eta)}, {minutes} min late.",
                        EventSeverity.warning,
                        new List<EventOption> { Opt("expedite", $"Reroute · ${Format.FmtInt(reroute)}", OptionTone.primary, "Driver takes the toll road: delay halved", reroute), Opt("accept", "Accept delay", OptionTone.neutral, "Free; deadlines may slip") },
                        "accept");
                    ev.entity = new EntityRef(EntityKind.truck, t.id);
                    ev.data = new EventData { truckId = t.id, minutes = minutes };
                    return ev;
                }
                case EventKind.dockFault:
                {
                    var docks = s.docks.Values.Filter(d => d.status != DockStatus.offline);
                    if (docks.Count < 2) return null;
                    // prefer an empty dock so the fault is felt as lost capacity
                    var empty = docks.Filter(d => string.IsNullOrEmpty(d.truckId));
                    var dk = empty.Count > 0 && Rng.Chance(s, 0.7) ? Rng.Pick(s, empty) : Rng.Pick(s, docks);
                    dk.status = DockStatus.offline;
                    dk.offlineUntil = s.time + 120;
                    var ev = Base(
                        s,
                        kind,
                        "Dock fault",
                        $"{DockName(dk)} door motor tripped. The door is offline for {Format.FmtDuration(20)} unless repaired now.",
                        EventSeverity.warning,
                        new List<EventOption>
                        {
                            Opt("repair", $"Repair now · ${Format.FmtInt(DockRepairCost(s))}", OptionTone.primary, $"Back online in ~{Format.FmtDuration(Format.GameMinutes(DOCK_REPAIR.seconds))}", DockRepairCost(s)),
                            Opt("schedule", "Schedule repair", OptionTone.neutral, "Free, offline for 20 min"),
                        },
                        "schedule");
                    dk.faultEventId = ev.id;
                    ev.entity = new EntityRef(EntityKind.dock, dk.id);
                    ev.data = new EventData { dockId = dk.id };
                    return ev;
                }
                case EventKind.inventoryMismatch:
                {
                    var stored = s.pallets.Values.Filter(p => p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack && string.IsNullOrEmpty(p.taskId) && p.units > 10);
                    if (stored.Count == 0) return null;
                    // a pallet the sorting area scanned and labelled is less likely to be the one that goes astray
                    var p0 = Rng.WeightedPick(s, stored, x => x.sorted == true ? 0.35 : 1);
                    double units = Math.Min(p0.units - 1, Rng.RandInt(s, 5, 12));
                    p0.units -= units; // physical shrinkage; system records still show them
                    // the warehouse system has the variance on record: left as it is, it recounts the pallet (StockSystem.BookCount)
                    p0.flagged = true;
                    var pr = Products.Product(p0.sku);
                    double writeOff = JsMath.Round(units * pr.unitValue);
                    var ev = Base(
                        s,
                        kind,
                        "Inventory mismatch",
                        $"Cycle count flagged {Js.S(units)} units missing from {pr.sku} ({pr.name}) on {p0.id}. Records and shelves disagree.",
                        EventSeverity.warning,
                        new List<EventOption>
                        {
                            Opt("recount", $"Recount · ${Format.FmtInt(RecountCost(s))}", OptionTone.primary, "A forklift checks the slot and fixes records", RecountCost(s)),
                            Opt("writeoff", $"Write off · ${Js.S(writeOff)}", OptionTone.neutral, "Adjust records now", writeOff),
                            Opt("ignore", "Ignore", OptionTone.danger, "The system recounts it when a forklift is free"),
                        },
                        "ignore");
                    ev.entity = new EntityRef(EntityKind.pallet, p0.id);
                    ev.data = new EventData { palletId = p0.id, sku = p0.sku, units = units };
                    return ev;
                }
                case EventKind.earlyArrival:
                {
                    var trucks = s.trucks.Values.Filter(t => t.direction == TruckDirection.inbound && t.status == TruckStatus.scheduled && t.spawnAt - s.time > 40);
                    if (trucks.Count == 0) return null;
                    var t = Rng.Pick(s, trucks);
                    double minutes = JsMath.Round((t.spawnAt - s.time) / 6);
                    var ev = Base(
                        s,
                        kind,
                        "Supplier early arrival",
                        $"{t.id} from {t.origin} is {Js.S(minutes)} min ahead of schedule and can come in now.",
                        EventSeverity.info,
                        new List<EventOption> { Opt("accept", "Let it in now", OptionTone.primary, "Unload early, earn sooner"), Opt("hold", "Keep the booked slot", OptionTone.neutral, "Truck waits off-site") },
                        "hold");
                    ev.entity = new EntityRef(EntityKind.truck, t.id);
                    ev.data = new EventData { truckId = t.id, minutes = minutes };
                    return ev;
                }
                case EventKind.peakSurge:
                {
                    // more loads at a busier site
                    int n = ScaledCount(s, Rng.RandInt(s, 2, 3));
                    var ev = Base(
                        s,
                        kind,
                        "Peak demand",
                        $"A retailer offers {n} extra inbound loads over the next hour at a 20% premium. Make sure you have dock and storage capacity.",
                        EventSeverity.info,
                        new List<EventOption> { Opt("accept", "Take the loads", OptionTone.primary, $"+{n} inbound trucks"), Opt("decline", "Decline", OptionTone.neutral, "No change") },
                        "decline");
                    ev.data = new EventData { units = n };
                    return ev;
                }
                case EventKind.damagedPallet:
                {
                    var stored = s.pallets.Values.Filter(p => p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack && !p.damaged);
                    if (stored.Count == 0) return null;
                    var p0 = Rng.Pick(s, stored);
                    p0.damaged = true;
                    var pr = Products.Product(p0.sku);
                    var ev = Base(
                        s,
                        kind,
                        "Damaged pallet",
                        $"{p0.id} ({pr.name}) was found crushed during a stock check. Shipping it as-is risks a customer claim.",
                        EventSeverity.warning,
                        new List<EventOption> { Opt("repack", $"Repack · ${Format.FmtInt(RepackCost(s))}", OptionTone.primary, "Pallet is good as new", RepackCost(s)), Opt("ship", "Ship as is", OptionTone.danger, "Claim + reputation hit if shipped") },
                        "ship");
                    ev.entity = new EntityRef(EntityKind.pallet, p0.id);
                    ev.data = new EventData { palletId = p0.id };
                    return ev;
                }
                default:
                    return null;
            }
        }

        /// <summary>A forklift the breakdown event may pick: not broken down already, carrying nothing, not on a charger.</summary>
        public static bool CanBreakDown(GameState s, Forklift f) => f.brokenUntil <= s.time && string.IsNullOrEmpty(f.carried) && f.status != ForkliftStatus.charging;

        /// <summary>The breakdown event once it has picked its forklift (and no service caught the fault): it breaks down, and the card says what that ended.</summary>
        /// <summary>
        /// A worn part fails on this forklift (Maintenance.WearCheck): the breakdown card, saying it was wear after so many
        /// busy hours since its service, raised as the random card is.
        /// </summary>
        public static GameEvent WearBreakdown(SimContext ctx, Forklift f, double hours) =>
            Raise(ctx, BreakdownEvent(ctx, f, $"a worn part fail after {Js.S(JsMath.Round(hours))} busy hours {(f.serviceBusy != null ? "since its last service" : "since it was new")}"));

        static GameEvent BreakdownEvent(SimContext ctx, Forklift f, string fault = null)
        {
            var s = ctx.s;
            double seconds = 90;
            // an order of the player's for a pallet still where it was to be picked up, which the breakdown ends (see
            // BreakDown): the card says so
            var job = !string.IsNullOrEmpty(f.taskId) ? s.tasks[f.taskId] : null;
            var mine = job?.manual == true ? s.pallets[job.palletId] : null;
            bool waiting = mine != null && (mine.loc is PalletOnTruck pt ? job.from is EndpointTruck et && et.truckId == pt.truckId : mine.loc is PalletInSlot ps && job.from is EndpointSlot es && es.slotId == ps.slotId);
            bool orderOver = BreakDown(ctx, f, seconds);
            string over = orderOver
                ? " Its drive order is cancelled: once repaired it goes back to automatic work."
                : waiting && s.tasks[job.id] == null ? $" Its order for {mine.id} is cancelled: once repaired it goes back to automatic work." : "";
            var ev = Base(
                s,
                EventKind.forkliftBreakdown,
                "Forklift breakdown",
                fault == null
                    ? $"{f.id} has a hydraulic fault and is unavailable for {Format.FmtDuration(seconds / 6)}. A mobile technician can fix it now.{over}"
                    : $"{f.id} had {fault} and is unavailable for {Format.FmtDuration(seconds / 6)}. A mobile technician can fix it now; a service would have put its wear back to nothing.{over}",
                EventSeverity.warning,
                new List<EventOption>
                {
                    Opt("repair", $"Repair now · ${Format.FmtInt(ForkliftRepairCost(s))}", OptionTone.primary, $"Back in service in about {Format.FmtDuration(Format.GameMinutes(FORKLIFT_REPAIR.seconds))}", ForkliftRepairCost(s)),
                    Opt("wait", "Wait it out", OptionTone.neutral, "Free, but one forklift down"),
                },
                "wait");
            ev.entity = new EntityRef(EntityKind.forklift, f.id);
            ev.data = new EventData { forkliftId = f.id };
            return ev;
        }

        /// <summary>
        /// The breakdown event on this forklift now (the debug tools and the batch pictures): what the event does to the
        /// forklift it picks, its card raised as TriggerEvent raises one, with no random pick and no service to catch the
        /// fault. Null for a forklift the event could never pick (CanBreakDown).
        /// </summary>
        public static GameEvent ForceBreakdown(SimContext ctx, Forklift f) => f != null && CanBreakDown(ctx.s, f) ? Raise(ctx, BreakdownEvent(ctx, f)) : null;

        public static bool ResolveEvent(SimContext ctx, string eventId, string optionId, bool timedOut = false)
        {
            var s = ctx.s;
            var ev = s.events.FindFirst(e => e.id == eventId);
            if (ev == null || ev.resolved) return false;
            ev.resolved = true;
            ev.chosen = optionId;
            ev.expiresAt = s.time;
            var d = ev.data;
            switch (ev.kind)
            {
                case EventKind.rushOrder:
                    if (optionId == "accept" && !string.IsNullOrEmpty(d.sku))
                    {
                        string id = ScheduleSystem.ScheduleOutbound(ctx, new OutboundOpts { priority = Priority.rush, sku = d.sku, pallets = (int)(d.units ?? 2), etaMinutes = 8, allowanceMinutes = d.minutes ?? RUSH_MINUTES });
                        Helpers.Notify(ctx, NotificationSeverity.info, "Rush order accepted", id != null ? $"{id} released for picking. Prioritise its truck when it arrives." : "", id != null ? new EntityRef(EntityKind.shipment, id) : null);
                    }
                    else Helpers.AdjustReputation(s, REPUTATION.declinedRush, ReputationCause.declined);
                    break;
                case EventKind.forkliftBreakdown:
                {
                    var f = !string.IsNullOrEmpty(d.forkliftId) ? s.forklifts[d.forkliftId] : null;
                    // nothing to pay for once a repair would not bring it back any sooner
                    if (f != null && optionId == "repair" && f.brokenUntil - s.time > FORKLIFT_REPAIR.seconds)
                    {
                        Helpers.Spend(ctx, OptionCost(ev, optionId, FORKLIFT_REPAIR.cost), $"Repair {f.id}", LedgerKind.fee);
                        f.brokenUntil = s.time + FORKLIFT_REPAIR.seconds;
                    }
                    break;
                }
                case EventKind.trafficDelay:
                {
                    var t = !string.IsNullOrEmpty(d.truckId) ? s.trucks[d.truckId] : null;
                    if (t != null && optionId == "expedite" && !t.spawned)
                    {
                        Helpers.Spend(ctx, OptionCost(ev, optionId, INCIDENT.rerouteCost), $"Reroute {t.id}", LedgerKind.fee);
                        double back = Format.SimSecondsFromGameMinutes(t.delayMinutes / 2);
                        t.spawnAt = Math.Max(s.time, t.spawnAt - back);
                        t.eta -= back;
                        SyncEta(s, t);
                        t.delayMinutes = JsMath.Round(t.delayMinutes / 2);
                    }
                    break;
                }
                case EventKind.dockFault:
                {
                    var dock = !string.IsNullOrEmpty(d.dockId) ? s.docks[d.dockId] : null;
                    if (dock != null && optionId == "repair" && dock.status == DockStatus.offline && !Helpers.DockRepairing(s, dock))
                    {
                        Helpers.Spend(ctx, OptionCost(ev, optionId, DOCK_REPAIR.cost), $"Repair {DockName(dock)}", LedgerKind.fee);
                        dock.offlineUntil = Math.Min(dock.offlineUntil, s.time + DOCK_REPAIR.seconds);
                    }
                    break;
                }
                case EventKind.inventoryMismatch:
                {
                    var p = !string.IsNullOrEmpty(d.palletId) ? s.pallets[d.palletId] : null;
                    if (p == null) break;
                    if (optionId == "recount") RecountPallet(ctx, p, OptionCost(ev, optionId, ECONOMY.recountCost));
                    else if (optionId == "writeoff")
                    {
                        double units = p.recordedUnits - p.units;
                        Helpers.Spend(ctx, JsMath.Round(units * Products.Product(p.sku).unitValue), $"Write-off {p.sku}", LedgerKind.fee);
                        p.recordedUnits = p.units;
                        s.metrics.shrinkToday += units;
                    }
                    break;
                }
                case EventKind.earlyArrival:
                {
                    var t = !string.IsNullOrEmpty(d.truckId) ? s.trucks[d.truckId] : null;
                    if (t != null && optionId == "accept" && !t.spawned)
                    {
                        double shift = t.spawnAt - s.time;
                        t.spawnAt = s.time;
                        t.eta -= shift;
                        SyncEta(s, t);
                    }
                    break;
                }
                case EventKind.peakSurge:
                    if (optionId == "accept") s.scheduler.surge += (int)(d.units ?? 2);
                    break;
                case EventKind.damagedPallet:
                {
                    var p = !string.IsNullOrEmpty(d.palletId) ? s.pallets[d.palletId] : null;
                    if (p != null && optionId == "repack" && p.damaged) RepackPallet(ctx, p, OptionCost(ev, optionId, ECONOMY.repackCost));
                    break;
                }
                case EventKind.sickCall:
                case EventKind.dockWorks:
                case EventKind.powerLimit:
                    WarningSystem.Resolve(ctx, ev, optionId, OptionCost(ev, optionId, 0));
                    break;
                case EventKind.staffNotice:
                    MoraleSystem.Resolve(ctx, ev, optionId);
                    break;
                case EventKind.rackDamage:
                    Racking.Resolve(ctx, ev, optionId, OptionCost(ev, optionId, 0));
                    break;
            }
            // a pallet left as it was keeps a link in the bell, so its Repack or Recount can be found later
            var left = !string.IsNullOrEmpty(d.palletId) ? s.pallets[d.palletId] : null;
            bool leftAsIs = left != null && !(left.loc is PalletOnTruck) && ((ev.kind == EventKind.damagedPallet && optionId == "ship") || (ev.kind == EventKind.inventoryMismatch && optionId == "ignore"));
            if (timedOut || leftAsIs)
            {
                var chosen = ev.options.FindFirst(o => o.id == optionId);
                string body = timedOut ? "No decision was made in time; the default was applied." : $"Left as it was: open the pallet to {(ev.kind == EventKind.damagedPallet ? "repack" : "recount")} it later.";
                Helpers.Notify(ctx, NotificationSeverity.info, $"{ev.title}: {chosen?.label ?? optionId}", body, ev.entity, false);
            }
            return true;
        }

        /// <summary>The open decision about this pallet, if any (an order from its panel answers the card instead of paying twice).</summary>
        public static GameEvent OpenPalletEvent(GameState s, EventKind kind, string palletId) =>
            s.events.FindFirst(e => !e.resolved && e.kind == kind && e.data.palletId == palletId);

        /// <summary>Repack a damaged pallet: paid, and it is good as new.</summary>
        public static void RepackPallet(SimContext ctx, Pallet p, double? cost = null)
        {
            var s = ctx.s;
            Helpers.Spend(ctx, cost ?? RepackCost(s), $"Repack {p.id}", LedgerKind.fee);
            p.damaged = false;
            // already aboard a truck: the claim booked at loading is withdrawn
            if (p.loc is PalletOnTruck pt)
            {
                var sh = s.shipments[s.trucks[pt.truckId]?.shipmentId ?? ""];
                if (sh != null && sh.damagedShipped > 0) sh.damagedShipped--;
            }
        }

        /// <summary>
        /// Recount a pallet: paid, and a forklift scans it where it stands in the racks (one picked for an order or on the
        /// move has its records corrected at once, so its loading never waits for a count).
        /// </summary>
        public static void RecountPallet(SimContext ctx, Pallet p, double? cost = null)
        {
            var s = ctx.s;
            Helpers.Spend(ctx, cost ?? RecountCost(s), $"Recount {p.id}", LedgerKind.fee);
            if (p.loc is PalletInSlot ps && ctx.L.slots[ps.slotId]?.kind == SlotKind.rack && string.IsNullOrEmpty(p.taskId))
                Factories.CreateTask(s, TaskType.recount, new EndpointSlot(ps.slotId), new EndpointSlot(ps.slotId), new TaskOpts { palletId = p.id, priority = 66 });
            else p.recordedUnits = p.units;
        }

        /// <summary>
        /// A forklift's motor fails where it stands (the breakdown event, and the traffic check's staged breakdowns): out of
        /// service for `seconds`, its job back in the queue (an order of the player's for a pallet it has not lifted yet is
        /// over; an automatic move keeps the slot it was booked for), its lane and any charger let go. Says whether a drive
        /// order of the player's was cut short by it.
        /// </summary>
        public static bool BreakDown(SimContext ctx, Forklift f, double seconds)
        {
            var s = ctx.s;
            f.brokenUntil = s.time + seconds;
            // its motor is heard failing where it stands
            ctx.fx.Add(new SoundEffect { id = SoundId.breakdown, x = f.x, z = f.z });
            // a charger it was heading for is free again (it is sent back once repaired)
            if (!string.IsNullOrEmpty(f.chargerId)) TaskSystem.LeaveCharger(s, f);
            f.chargeAfterJob = false;
            // a parking trip cut short: it parks again once repaired (one already standing in its bay keeps it)
            if (f.steps.Count > 0) f.parkedAt = null;
            // a "drive here" order cut short on the way: it is back on automatic work once repaired
            var step = f.steps.At(f.stepIndex);
            bool orderOver = TaskSystem.HoldingPosition(f) && f.steps.Count > 0 && !(step is StepDrive sd && sd.makeWay == true);
            if (orderOver)
            {
                f.manual = false;
                f.holdX = null;
            }
            // put its current job back in the queue
            if (!string.IsNullOrEmpty(f.taskId))
            {
                var task = s.tasks[f.taskId];
                if (task != null && task.manual && string.IsNullOrEmpty(f.carried))
                {
                    // An order of the player's with its pallet not lifted yet (a pick-up, or a job sent somewhere) is over,
                    // as when they give the forklift another order (ForkliftSystem.CancelTaskBack). Back in the queue no
                    // forklift could take it, and its pallet stayed held by it (one aboard a truck kept that truck at its
                    // door). The pallet is free for the automatic work again, and so, once repaired, is the forklift.
                    TaskSystem.CancelTask(s, task);
                    f.manual = false;
                }
                else if (task != null)
                {
                    task.status = TaskStatus.pending;
                    task.forkliftId = null;
                    // An automatic move with its pallet not lifted yet (a re-slot, a cage for the repack bench) keeps the slot
                    // it was booked for, held for it, as when the job is handed back (ForkliftSystem.CancelTaskBack): with
                    // it dropped the move stood in the list with nowhere to go, and no forklift could take it again.
                    if (!(string.IsNullOrEmpty(f.carried) && ForkliftSystem.KeepsDestination(task)))
                    {
                        if (!string.IsNullOrEmpty(task.destSlot) && s.slots[task.destSlot]?.reservedBy == task.id) s.slots[task.destSlot].reservedBy = null;
                        task.destSlot = null;
                    }
                    if (task.type == TaskType.pick && !string.IsNullOrEmpty(task.shipmentId)) task.to = new EndpointOutbound(task.shipmentId);
                }
                f.taskId = null;
            }
            // a breakdown inside a lane keeps that lane shut until it is repaired and drives out
            TaskSystem.DropLocks(ctx, f);
            f.steps = new List<ForkliftStep>();
            f.stepIndex = 0;
            f.stepProgress = 0;
            f.speed = 0;
            // A fault in a lane mouth on the cross aisle: the operator limps it forward to the next spot clear of the
            // mouths and stops there, out of the way of the lane. Elsewhere it stops where it is, and so does one holding
            // position for the player.
            var spot = TaskSystem.HoldingPosition(f) ? null : PullOverSpot(ctx.L, f.x, f.z, f.heading);
            if (spot != null)
            {
                f.steps = new List<ForkliftStep> { new StepDrive { path = new List<Vec2> { new Vec2(f.x, f.z), spot.Value } } };
                f.pullOver = true;
            }
            return orderOver;
        }

        /// <summary>Furthest a broken-down forklift limps to get out of a lane mouth (m).</summary>
        const double PULL_OVER_REACH = 7;

        /// <summary>
        /// Where a forklift that breaks down on the cross aisle with its body in a lane mouth pulls over to: the next spot
        /// clear of every mouth ahead of it, in its own lane, within reach. Null when it is not in a mouth, not lined up
        /// with the aisle, or there is no such spot near enough.
        /// </summary>
        public static Vec2? PullOverSpot(SiteLayout L, double x, double z, double heading)
        {
            double dz = z - INTERIOR.crossZ;
            if (Math.Abs(Math.Abs(dz) - FORKLIFT.laneOffset) > 0.35) return null;
            double c = JsMath.Cos(heading);
            if (Math.Abs(c) < 0.9) return null;
            double dir = MathUtil.Sign(c);
            double lo = Math.Min(x - dir * FORKLIFT.bodyRear, x + dir * FORKLIFT.bodyFront);
            double hi = Math.Max(x - dir * FORKLIFT.bodyRear, x + dir * FORKLIFT.bodyFront);
            if (NavGraph.Mouths(L).All(m => hi <= m.x - FORKLIFT.mouthHalf || lo >= m.x + FORKLIFT.mouthHalf)) return null;
            // (a margin, since a drive ends within a few centimetres of its last point)
            var spot = TaskSystem.ClearSpot(L, x - dir * (FORKLIFT.releaseClear - 0.3), dir, 0.1);
            if (spot == null || (spot.x - x) * dir < 0.3 || (spot.x - x) * dir > PULL_OVER_REACH) return null;
            return new Vec2(spot.x, INTERIOR.crossZ + MathUtil.Sign(dz) * FORKLIFT.laneOffset);
        }
    }
}
