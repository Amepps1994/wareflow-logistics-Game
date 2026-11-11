using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Config.Warnings;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Incidents that come with a warning (config/Warnings): a sick call before a shift, works at a dock door and a power
    /// limit on the chargers. From WARN.firstDay each site may have one a day. At WARN.planHour it decides from its own
    /// rolls (a hash of the site's seed and the day, never the game's random stream) whether one comes that day, what and
    /// when; its card goes up an hour or so before it starts (once no other decision is open), saying what is coming and
    /// what it costs to avoid; then it starts at its time, as the player chose or as the card's default left it, and the
    /// bell tells when it starts and ends. A day without one leaves nothing in the state, so a game that never meets one
    /// plays exactly as before. Runs after the event system, before the trucks and docks.
    /// </summary>
    public static class WarningSystem
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MIN;

        /// <summary>A fixed roll in 0..1 for a site's day (a hash of its seed, the day and a salt).</summary>
        public static double Roll(int seed, int day, int salt)
        {
            unchecked
            {
                int h = (int)2166136261u ^ seed ^ (day * (int)0x9e3779b1u) ^ (salt * (int)0x85ebca6bu);
                h ^= (int)((uint)h >> 15);
                h *= (int)2246822519u;
                h ^= (int)((uint)h >> 13);
                h *= (int)3266489917u;
                h ^= (int)((uint)h >> 16);
                return (uint)h / 4294967296.0;
            }
        }

        /// <summary>The sim time of an hour of the clock on a game day (day 1 begins at midnight, eight hours before time 0).</summary>
        public static double TimeAt(int day, double hour) => ((day - 1) * 24 + hour - SHIFT_START_HOUR) * HOUR;

        /// <summary>Did this tick reach `at` (the tick whose start is the first at or after it)?</summary>
        static bool Reached(GameState s, double dt, double at) => s.time >= at && s.time - dt < at;

        public static WarnedIncident Find(GameState s, string id) => id == null ? null : s.warnings?.list.FindFirst(w => w.id == id);

        // -------------------------------------------------------------------------------------------------------------
        // What the other systems ask
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Away from work now: off sick (their shift runs without them, or with an agency temp in their place), or on the
        /// shift a rest day or a course takes (from offFrom, its start: they work the rest of the shift they are on).
        /// </summary>
        public static bool Away(GameState s, StaffMember m) => (m.offUntil ?? -1) > s.time && (m.offFrom ?? double.NegativeInfinity) <= s.time;

        /// <summary>Away now, or with a shift off booked (a rest day or a course still to come).</summary>
        public static bool OffBooked(GameState s, StaffMember m) => (m.offUntil ?? -1) > s.time;

        /// <summary>Agency temps standing in on a shift in a role for sick calls now.</summary>
        public static int CoverExtra(GameState s, ShiftId shift, StaffRole role)
        {
            var cover = s.staffing?.cover;
            if (cover == null || !StaffRoles.IsFloor(role)) return 0;
            int n = 0;
            foreach (var c in cover) if (c.shift == shift && StaffRoles.Of(c.role) == role && c.until > s.time) n += c.count;
            return n;
        }

        /// <summary>The chargers' rate under a power limit now (1 without one, or with a generator hired for it).</summary>
        public static double ChargeFactor(GameState s)
        {
            if (s.warnings == null) return 1;
            foreach (var w in s.warnings.list)
                if (w.kind == EventKind.powerLimit && w.phase == WarnPhase.on && w.choice != "generator") return WARN.powerFactor;
            return 1;
        }

        /// <summary>
        /// Below what charge a free forklift goes to a charger: the setting, or higher while the player tops the batteries up
        /// before a power limit ("Top up first", until the limit starts).
        /// </summary>
        public static double ChargeThreshold(GameState s)
        {
            // (the charging rule moves it by the hour: topped up overnight, kept off the chargers at the evening peak)
            double th = PolicySystem.RuleThreshold(s, s.settings.chargeThreshold);
            if (s.warnings == null) return th;
            foreach (var w in s.warnings.list)
                if (w.kind == EventKind.powerLimit && w.phase == WarnPhase.warned && w.choice == "topup" && s.time < w.at) return Math.Max(th, WARN.topUpTo);
            return th;
        }

        /// <summary>
        /// The yard autopilot keeps this door for works: they are due or under way, or start within WARN.worksKeepClearMinutes
        /// (no new truck is sent to it, and a truck queued for it waits).
        /// </summary>
        public static bool KeepClear(GameState s, Dock d)
        {
            if (d.works != null) return true;
            if (s.warnings == null) return false;
            foreach (var w in s.warnings.list)
                if (w.kind == EventKind.dockWorks && w.dockId == d.id && w.phase == WarnPhase.warned && w.choice != "move" && s.time >= w.at - WARN.worksKeepClearMinutes * MIN) return true;
            return false;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The day's plan
        // -------------------------------------------------------------------------------------------------------------

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            if (s.gameOver) return;
            int day = Format.DayOf(s.time);
            if (Reached(s, ctx.dt, TimeAt(day, WARN.planHour))) Plan(ctx, day);
            if (s.warnings != null) Step(ctx, s.warnings);
            if (s.staffing?.cover != null) ExpireCover(s);
        }

        static EventKind? PickKind(GameState s, int day)
        {
            var kinds = new List<(EventKind kind, double weight)>();
            // (more sick calls at a site paying below the market, fewer above it: Config.Pay)
            // (and fewer with an HR advisor in the office: round 7)
            if (StaffSystem.Members(s).Any(m => StaffRoles.IsFloor(m.role) && !m.dismissed)) kinds.Add((EventKind.sickCall, WARN.sickWeight * Pay.Of(s).sick * OfficeEffects.Of(s).sick));
            if (s.docks.Count >= 2) kinds.Add((EventKind.dockWorks, WARN.worksWeight));
            if (s.chargers.Count > 0) kinds.Add((EventKind.powerLimit, WARN.powerWeight));
            double total = 0;
            foreach (var k in kinds) total += k.weight;
            if (total <= 0) return null;
            double r = Roll(s.seed, day, 2) * total;
            foreach (var k in kinds)
            {
                r -= k.weight;
                if (r < 0) return k.kind;
            }
            return kinds[kinds.Count - 1].kind;
        }

        /// <summary>Whole steps of `step` from `from` to `to`, picked by a roll.</summary>
        static double Stepped(double roll, double from, double to, double step) => from + Math.Floor(roll * (Math.Round((to - from) / step) + 1)) * step;

        /// <summary>Plan the day's warned incident at this site, if it has one.</summary>
        public static WarnedIncident Plan(SimContext ctx, int day)
        {
            var s = ctx.s;
            if (day < WARN.firstDay || s.tutorial.active || s.gameOver) return null;
            if (s.warnings != null && s.warnings.list.Any(w => w.day == day)) return null;
            if (Roll(s.seed, day, 1) >= WARN.perDay / DIFFICULTY.Of(s.progress).eventGap) return null;
            var kind = PickKind(s, day);
            if (kind == null) return null;
            var w = new WarnedIncident { id = $"WN-{day}", kind = kind.Value, day = day, phase = WarnPhase.planned };
            switch (w.kind)
            {
                case EventKind.sickCall:
                {
                    var def = SHIFTS[(int)Math.Min(SHIFTS.Count - 1, Math.Floor(Roll(s.seed, day, 3) * SHIFTS.Count))];
                    w.shift = def.id;
                    w.at = TimeAt(day, def.start);
                    w.until = w.at + 8 * HOUR;
                    w.warnAt = w.at - WARN.sickLeadMinutes * MIN;
                    break;
                }
                case EventKind.dockWorks:
                {
                    double hour = Stepped(Roll(s.seed, day, 4), WARN.worksFromHour, WARN.worksToHour, 0.25);
                    double minutes = Stepped(Roll(s.seed, day, 5), WARN.worksMinutes, WARN.worksMinutes + 2 * WARN.worksStepMinutes, WARN.worksStepMinutes);
                    w.at = TimeAt(day, hour);
                    w.until = w.at + minutes * MIN;
                    w.warnAt = w.at - WARN.worksLeadMinutes * MIN;
                    break;
                }
                default:
                {
                    double hour = Stepped(Roll(s.seed, day, 4), WARN.powerFromHour, WARN.powerToHour, 0.5);
                    double minutes = Stepped(Roll(s.seed, day, 5), WARN.powerMinutes, WARN.powerMinutes + 2 * WARN.powerStepMinutes, WARN.powerStepMinutes);
                    w.at = TimeAt(day, hour);
                    w.until = w.at + minutes * MIN;
                    w.warnAt = w.at - WARN.powerLeadMinutes * MIN;
                    break;
                }
            }
            (s.warnings ??= new WarningBook()).list.Add(w);
            return w;
        }

        /// <summary>
        /// A warned incident of this kind told now (the developer tools and the batch pictures): its card goes up at once
        /// when no other decision is open (else as soon as one is not), and it starts its usual warning ahead from now (a
        /// sick call at the next shift change far enough ahead). Null when nothing it could fall on is there.
        /// </summary>
        public static WarnedIncident Now(SimContext ctx, EventKind kind)
        {
            var s = ctx.s;
            int day = Format.DayOf(s.time);
            // (an id of its own: several may be told in one tick, beside the day's planned one, WN-{day})
            var w = new WarnedIncident { id = $"WN-{day}-{s.tick}-{s.warnings?.list.Count ?? 0}", kind = kind, day = day, phase = WarnPhase.planned, warnAt = s.time };
            switch (kind)
            {
                case EventKind.sickCall:
                {
                    var next = NextShiftChange(s.time);
                    double at = next.at;
                    var shift = next.shift;
                    if (at - s.time < (WARN.minLeadMinutes + 5) * MIN)
                    {
                        var after = NextShiftChange(at + MIN);
                        at = after.at;
                        shift = after.shift;
                    }
                    w.shift = shift;
                    w.at = at;
                    w.until = at + 8 * HOUR;
                    break;
                }
                case EventKind.dockWorks:
                    w.at = s.time + WARN.worksLeadMinutes * MIN;
                    w.until = w.at + 60 * MIN;
                    break;
                case EventKind.powerLimit:
                    w.at = s.time + WARN.powerLeadMinutes * MIN;
                    w.until = w.at + 120 * MIN;
                    break;
                default:
                    return null;
            }
            if (!s.events.Any(e => !e.resolved))
            {
                var ev = Warn(ctx, w);
                if (ev == null) return null;
                w.eventId = ev.id;
                w.phase = WarnPhase.warned;
            }
            (s.warnings ??= new WarningBook()).list.Add(w);
            return w;
        }

        static void Step(SimContext ctx, WarningBook book)
        {
            var s = ctx.s;
            foreach (var w in new List<WarnedIncident>(book.list))
            {
                switch (w.phase)
                {
                    case WarnPhase.planned:
                    {
                        if (s.time < w.warnAt) break;
                        // too late to tell the player (another decision held the card back), or the guided shift is on: it does not come
                        if (s.time > w.at - WARN.minLeadMinutes * MIN || s.tutorial.active)
                        {
                            w.phase = WarnPhase.over;
                            break;
                        }
                        // one decision at a time: the card waits for the one open
                        if (s.events.Any(e => !e.resolved)) break;
                        var ev = Warn(ctx, w);
                        if (ev == null) w.phase = WarnPhase.over;
                        else
                        {
                            w.eventId = ev.id;
                            w.phase = WarnPhase.warned;
                        }
                        break;
                    }
                    case WarnPhase.warned:
                        if (s.time >= w.at) Begin(ctx, w);
                        break;
                    case WarnPhase.due:
                        StartWorks(ctx, w);
                        break;
                    case WarnPhase.on:
                        if (s.time >= w.until) End(ctx, w);
                        break;
                }
            }
            book.list.RemoveAll(w => w.phase == WarnPhase.over);
            if (book.list.Count == 0) s.warnings = null;
        }

        static void ExpireCover(GameState s)
        {
            var cover = s.staffing.cover;
            int before = cover.Count;
            cover.RemoveAll(c => c.until <= s.time);
            if (cover.Count == 0) s.staffing.cover = null;
            // the temps go home at the end of their shift: off the roster now
            if (cover.Count != before) StaffSystem.SyncRoster(s);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The cards
        // -------------------------------------------------------------------------------------------------------------

        static string Clock(double t) => Format.ClockString(t);

        static string Names(List<StaffMember> people)
        {
            var parts = people.Map(m => $"{m.name} ({ROLE_LABEL[m.role].ToLowerInvariant()})");
            return parts.Count == 1 ? parts[0] : $"{string.Join(", ", parts.GetRange(0, parts.Count - 1))} and {parts[parts.Count - 1]}";
        }

        /// <summary>Does a door take trucks of this direction?</summary>
        static bool Takes(Dock d, TruckDirection dir) => d.mode == DockMode.any || (dir == TruckDirection.inbound ? d.mode == DockMode.inbound : d.mode == DockMode.outbound);

        /// <summary>The site keeps a door for each direction with this one shut.</summary>
        static bool CanSpare(GameState s, Dock d)
        {
            bool In(Dock o) => o != d && o.status != DockStatus.offline && o.works == null && Takes(o, TruckDirection.inbound);
            bool Out(Dock o) => o != d && o.status != DockStatus.offline && o.works == null && Takes(o, TruckDirection.outbound);
            return s.docks.Some(In) && s.docks.Some(Out);
        }

        /// <summary>Put the incident's card up, picking what it falls on now (null when nothing it could fall on is there).</summary>
        static GameEvent Warn(SimContext ctx, WarnedIncident w)
        {
            var s = ctx.s;
            switch (w.kind)
            {
                case EventKind.sickCall:
                {
                    var crew = StaffSystem.Members(s).Filter(m => m.shift == w.shift && StaffRoles.IsFloor(m.role) && !m.dismissed && m.agency != true && m.status == StaffStatus.offsite
                        && !OffBooked(s, m) && !SafetySystem.Injured(s, m));
                    if (crew.Count == 0) return null;
                    crew.StableSort((a, b) => string.CompareOrdinal(a.id, b.id));
                    int n = crew.Count >= WARN.sickTwoFrom && Roll(s.seed, w.day, 6) < 0.5 ? 2 : 1;
                    var sick = new List<StaffMember>();
                    for (int i = 0; i < n; i++)
                    {
                        int k = (int)Math.Min(crew.Count - 1, Math.Floor(Roll(s.seed, w.day, 7 + i) * crew.Count));
                        sick.Add(crew[k]);
                        crew.RemoveAt(k);
                    }
                    foreach (var m in sick)
                    {
                        m.offUntil = w.until;
                        m.offFrom = null;
                        m.off = StaffOff.sick;
                    }
                    w.staffIds = sick.Map(m => m.id);
                    string label = SHIFT_BY_ID[w.shift.Value].label.ToLowerInvariant();
                    double fee = WARN.coverFee * n;
                    string temps = n == 1 ? "an agency temp" : $"{n} agency temps";
                    return EventSystem.RaiseCard(
                        ctx,
                        EventKind.sickCall,
                        n == 1 ? "Sick call" : "Sick calls",
                        $"{Names(sick)} {(n == 1 ? "has" : "have")} called in sick and can't come in for the {label} shift at {Clock(w.at)}. Call {temps} to stand in, or let the shift run short.",
                        EventSeverity.warning,
                        new List<EventOption>
                        {
                            EventSystem.Option("cover", $"Call agency cover · ${Format.FmtInt(fee)}", OptionTone.primary, $"{Capital(temps)} at the agency rate for the shift", fee),
                            EventSystem.Option("short", "Run short", OptionTone.neutral, $"Free; the {label} shift works {n} short"),
                        },
                        "short",
                        new EntityRef(EntityKind.staff, sick[0].id),
                        new EventData { warningId = w.id, staffId = sick[0].id });
                }
                case EventKind.dockWorks:
                {
                    var docks = s.docks.Values.Filter(d => d.status != DockStatus.offline && d.works == null && d.conveyor != DockConveyor.fitting && CanSpare(s, d));
                    if (docks.Count == 0) return null;
                    docks.StableSort((a, b) => a.number - b.number);
                    var dk = docks[(int)Math.Min(docks.Count - 1, Math.Floor(Roll(s.seed, w.day, 6) * docks.Count))];
                    w.dockId = dk.id;
                    double cost = EventSystem.Scaled(s, WARN.worksMoveCost);
                    double length = Format.GameMinutes(w.until - w.at);
                    return EventSystem.RaiseCard(
                        ctx,
                        EventKind.dockWorks,
                        "Works at a dock door",
                        $"The landlord's contractor needs {DockName(dk)} from {Clock(w.at)} for about {Format.FmtDuration(length)} to replace its door seals. No new truck is sent there from {Clock(w.at - WARN.worksKeepClearMinutes * MIN)}; a truck still at the door holds the works up for up to {Js.S(WARN.worksWaitMinutes)} minutes, then waits under them.",
                        EventSeverity.warning,
                        new List<EventOption>
                        {
                            EventSystem.Option("move", $"Move them to tonight · ${Format.FmtInt(cost)}", OptionTone.primary, "The door stays open all day", cost),
                            EventSystem.Option("allow", "Let them work", OptionTone.neutral, $"Free; {DockName(dk)} shuts for about {Format.FmtDuration(length)}"),
                        },
                        "allow",
                        new EntityRef(EntityKind.dock, dk.id),
                        new EventData { warningId = w.id, dockId = dk.id });
                }
                case EventKind.powerLimit:
                {
                    if (s.chargers.Count == 0) return null;
                    double cost = EventSystem.Scaled(s, WARN.generatorCost);
                    string pct = Js.S(JsMath.Round(WARN.powerFactor * 100));
                    return EventSystem.RaiseCard(
                        ctx,
                        EventKind.powerLimit,
                        "Power limit this evening",
                        $"The grid operator will limit the site's supply from {Clock(w.at)} to {Clock(w.until)}: the chargers run at {pct}% of their rate. Batteries charged before it hold out; a generator keeps the chargers going.",
                        EventSeverity.warning,
                        new List<EventOption>
                        {
                            EventSystem.Option("generator", $"Hire a generator · ${Format.FmtInt(cost)}", OptionTone.primary, "The chargers keep their rate", cost),
                            EventSystem.Option("topup", "Top up first", OptionTone.neutral, $"Free; until {Clock(w.at)} a free forklift below {Js.S(WARN.topUpTo)}% goes to charge"),
                            EventSystem.Option("ride", "Ride it out", OptionTone.neutral, $"Free; slow charging {Clock(w.at)}–{Clock(w.until)}"),
                        },
                        "ride",
                        null,
                        new EventData { warningId = w.id });
                }
                default:
                    return null;
            }
        }

        static string Capital(string x) => x.Length > 0 ? char.ToUpperInvariant(x[0]) + x.Substring(1) : x;

        /// <summary>The card's subject is gone or its time has come: the card's default applies.</summary>
        public static bool Overtaken(GameState s, GameEvent ev)
        {
            var w = Find(s, ev.data.warningId);
            return w == null || w.phase != WarnPhase.warned || s.time >= w.at;
        }

        /// <summary>The player's answer to a warning card (or its default).</summary>
        public static void Resolve(SimContext ctx, GameEvent ev, string optionId, double cost)
        {
            var s = ctx.s;
            var w = Find(s, ev.data.warningId);
            if (w == null) return;
            w.choice = optionId;
            switch (w.kind)
            {
                case EventKind.sickCall:
                {
                    if (optionId != "cover" || w.staffIds == null) break;
                    var sick = w.staffIds.Map(id => s.staff?[id]).Filter(m => m != null);
                    if (sick.Count == 0) break;
                    string label = SHIFT_BY_ID[w.shift.Value].label.ToLowerInvariant();
                    Helpers.Spend(ctx, cost, $"Agency cover: {label} shift", LedgerKind.fee);
                    var cover = s.staffing.cover ??= new List<AgencyCover>();
                    foreach (var m in sick) cover.Add(new AgencyCover { shift = w.shift.Value, role = StaffRoles.AsFloor(m.role), count = 1, until = w.until });
                    StaffSystem.SyncRoster(s);
                    break;
                }
                case EventKind.dockWorks:
                {
                    if (optionId != "move") break;
                    var d = s.docks[w.dockId ?? ""];
                    Helpers.Spend(ctx, cost, $"Works at {(d != null ? DockName(d) : "a dock")} moved to the night", LedgerKind.fee);
                    w.phase = WarnPhase.over;
                    break;
                }
                case EventKind.powerLimit:
                    if (optionId == "generator") Helpers.Spend(ctx, cost, "Generator hire (power limit)", LedgerKind.fee);
                    break;
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Starting and ending
        // -------------------------------------------------------------------------------------------------------------

        static void Begin(SimContext ctx, WarnedIncident w)
        {
            var s = ctx.s;
            // a card still open at its time takes its default first (EventSystem resolves an overtaken card the same tick)
            var open = w.eventId != null ? s.events.FindFirst(e => e.id == w.eventId && !e.resolved) : null;
            if (open != null) EventSystem.ResolveEvent(ctx, open.id, open.defaultOption);
            if (w.phase == WarnPhase.over) return;
            switch (w.kind)
            {
                case EventKind.sickCall:
                {
                    w.phase = WarnPhase.on;
                    var sick = (w.staffIds ?? new List<string>()).Map(id => s.staff?[id]).Filter(m => m != null);
                    if (sick.Count == 0) break;
                    string label = SHIFT_BY_ID[w.shift.Value].label;
                    if (w.choice == "cover") Helpers.Record(ctx, NotificationSeverity.info, $"Agency temps on the {label.ToLowerInvariant()} shift", $"Standing in for {Names(sick)} until {Clock(w.until)}.", new EntityRef(EntityKind.staff, sick[0].id), NotificationLink.staff);
                    else Helpers.Notify(ctx, NotificationSeverity.warning, $"{label} shift {sick.Count} short", $"{Names(sick)} {(sick.Count == 1 ? "is" : "are")} off sick until {Clock(w.until)}.", new EntityRef(EntityKind.staff, sick[0].id), true, NotificationLink.staff);
                    break;
                }
                case EventKind.dockWorks:
                {
                    var d = s.docks[w.dockId ?? ""];
                    if (d == null || d.works != null)
                    {
                        w.phase = WarnPhase.over;
                        break;
                    }
                    d.works = w.id;
                    w.phase = WarnPhase.due;
                    StartWorks(ctx, w);
                    break;
                }
                case EventKind.powerLimit:
                    w.phase = WarnPhase.on;
                    if (w.choice == "generator") Helpers.Record(ctx, NotificationSeverity.info, "Generator running", $"The chargers keep their rate through the power limit until {Clock(w.until)}.");
                    else Helpers.Notify(ctx, NotificationSeverity.warning, "Power limit", $"Until {Clock(w.until)} the chargers run at {Js.S(JsMath.Round(WARN.powerFactor * 100))}% of their rate.");
                    break;
                default:
                    w.phase = WarnPhase.over;
                    break;
            }
        }

        /// <summary>Works due at a door: they start once it is clear (or after WARN.worksWaitMinutes, with the truck there).</summary>
        static void StartWorks(SimContext ctx, WarnedIncident w)
        {
            var s = ctx.s;
            var d = s.docks[w.dockId ?? ""];
            if (d == null || d.works != w.id)
            {
                w.phase = WarnPhase.over;
                return;
            }
            bool waited = s.time >= w.at + WARN.worksWaitMinutes * MIN;
            // a door shut by a fault meanwhile: the contractor comes back another day
            if (d.status == DockStatus.offline)
            {
                if (!waited) return;
                d.works = null;
                w.phase = WarnPhase.over;
                Helpers.Record(ctx, NotificationSeverity.info, $"Works at {DockName(d)} called off", "The door was out of order: the contractor will come back another day.", new EntityRef(EntityKind.dock, d.id));
                return;
            }
            var t = d.truckId != null ? s.trucks[d.truckId] : null;
            if (t != null && !waited) return;
            double length = w.until - w.at;
            d.status = DockStatus.offline;
            d.offlineUntil = s.time + length;
            w.until = d.offlineUntil;
            w.phase = WarnPhase.on;
            string held = t != null ? $" {t.id} waits at the door under them." : "";
            Helpers.Notify(ctx, NotificationSeverity.warning, $"Works at {DockName(d)}", $"The contractor has the door until {Clock(w.until)}.{held}", new EntityRef(EntityKind.dock, d.id));
        }

        static void End(SimContext ctx, WarnedIncident w)
        {
            var s = ctx.s;
            w.phase = WarnPhase.over;
            switch (w.kind)
            {
                case EventKind.sickCall:
                    foreach (var id in w.staffIds ?? new List<string>())
                    {
                        var m = s.staff?[id];
                        if (m == null || Away(s, m)) continue;
                        m.offUntil = null;
                        m.offFrom = null;
                        m.off = null;
                    }
                    break;
                case EventKind.dockWorks:
                {
                    // the dock system opens the door again at its time and says so; one opened sooner keeps no works
                    var d = s.docks[w.dockId ?? ""];
                    if (d != null && d.works == w.id && d.status != DockStatus.offline) d.works = null;
                    break;
                }
                case EventKind.powerLimit:
                    Helpers.Record(ctx, NotificationSeverity.success, "Power limit over", "The chargers are back to their full rate.");
                    break;
            }
        }
    }
}
