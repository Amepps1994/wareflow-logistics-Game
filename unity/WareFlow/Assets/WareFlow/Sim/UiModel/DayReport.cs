using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Delays;

namespace WareFlow.Sim.UiModel
{
    public sealed class DayReportSite
    {
        public string siteId;
        public string name;
        public double net;
        public int shipments;
        public int late;
    }

    public sealed partial class DayReport
    {
        public int day;
        /// <summary>good, warn or bad.</summary>
        public Tone tone;
        public string headline;
        public double revenue;
        /// <summary>Running costs and wages.</summary>
        public double costs;
        public double penalties;
        public double net;
        public int shipments;
        public int late;
        /// <summary>Share of the day's shipments finished on time (0..1); null when nothing shipped.</summary>
        public double? onTime;
        /// <summary>XP the company's shipments earned that day; null for a day saved before it was kept.</summary>
        public double? xp;
        /// <summary>Net result compared with the day before; null when there is no day before on record.</summary>
        public double? vsPrevious;
        /// <summary>One row per site, only when the company runs more than one.</summary>
        public List<DayReportSite> sites = new List<DayReportSite>();
        /// <summary>The biggest delay the company can fix, naming the site when there are several.</summary>
        public DelayAdvice advice;
        /// <summary>
        /// The floor's routines that day across the company (Config.Operations): rest breaks, forklift pre-use checks and the
        /// worn parts they found, frozen pallets out of the freezer too long. Null for a day before them.
        /// </summary>
        public string floor;
    }

    /// <summary>An upgrade the player bought, with what the capacity forecast expected it to change (kept for the session, not saved).</summary>
    public sealed class DecisionNote
    {
        /// <summary>The game this was in (the game store's session): a note never carries into another career.</summary>
        public int session;
        public string siteId;
        public UpgradeId upgrade;
        public string name;
        public int day;
        /// <summary>The limits the forecast moved, before and after (whole percent; null: the site had no such limit).</summary>
        public List<GoalViews.LimitChange> expects = new List<GoalViews.LimitChange>();
        /// <summary>The door waits it was to shorten, in the upgrade card's words ("Wait for the order door at the rush: about 9 min → a few minutes (estimate)."); null when none.</summary>
        public string waits;
    }

    /// <summary>
    /// The way back to the newest day report once its card is closed (the Performance tab's button, the report key's
    /// note): the day it opens, whether there is one, the button's words and the line that goes with them.
    /// </summary>
    public sealed class DayReportLink
    {
        /// <summary>The day it opens: the newest on record at any site; -1 before the first midnight.</summary>
        public int day;
        /// <summary>Whether there is a report to open.</summary>
        public bool enabled;
        /// <summary>"Day 4 report"; "Day report" while there is none.</summary>
        public string label;
        /// <summary>What it opens, that its card is on screen already, or when the first one comes.</summary>
        public string note;
    }

    /// <summary>
    /// The end-of-day report (the original `ui-model/dayReport.ts`): how the day that just closed went for the company
    /// (money, shipments, lateness), how each site did, and the one delay most worth fixing tomorrow. Built from the day
    /// records the economy system writes at midnight, so it reads the same at any game speed. Also what an upgrade bought
    /// the day before was expected to ease against what the day showed, and the day's own choices (services, off-peak
    /// deliveries, rebookings) beside what the trucks lost waiting for a door.
    /// </summary>
    public static class DayReports
    {
        static double NetOf(DayRecord d) => d.revenue - d.costs - d.penalties;

        /// <summary>Newest day on record at any site (-1 before the first midnight).</summary>
        public static int LastRecordedDay(IList<GameState> states)
        {
            int day = -1;
            foreach (var s in states)
            {
                var last = s.economy.days.Last();
                day = Math.Max(day, last != null ? last.day : -1);
            }
            return day;
        }

        /// <summary>
        /// The newest day report as a way back to it once its card is closed (<see cref="DayReportLink"/>). It is built again
        /// from the day records the economy writes at midnight and the save keeps (the last 14 at each site: see
        /// <see cref="DayReportOf"/>), so it opens after a load as well; there is none before the first midnight. `key` is the
        /// report key as printed ("Y"; null names none), `open` the day whose card is on screen (null while none is).
        /// </summary>
        public static DayReportLink LastReportLink(IList<GameState> states, string key = null, int? open = null)
        {
            int day = LastRecordedDay(states);
            bool named = !string.IsNullOrEmpty(key);
            if (day < 0)
            {
                int today = states.Count > 0 ? states[0].day : 1;
                return new DayReportLink { day = -1, enabled = false, label = "Day report", note = $"The first report comes at midnight, when day {Js.S(today)} closes." };
            }
            string d = Js.S(day);
            string note = open == day
                ? $"The day {d} report is open on the left{(named ? $"; {key} closes it" : "")}."
                : $"How day {d} went: money, shipments and what to fix first{(named ? $" ({key})" : "")}.";
            return new DayReportLink { day = day, enabled = true, label = $"Day {d} report", note = note };
        }

        /// <summary>The report for `day` (default: the newest on record), or null if no site has it.</summary>
        public static DayReport DayReportOf(IList<GameState> states, int? dayArg = null)
        {
            int day = dayArg ?? LastRecordedDay(states);
            var rows = new List<(GameState s, DayRecord d)>();
            foreach (var st in states)
            {
                var r = st.economy.days.FindFirst(x => x.day == day);
                if (r != null) rows.Add((st, r));
            }
            if (rows.Count == 0) return null;

            double revenue = 0;
            double costs = 0;
            double penalties = 0;
            int shipments = 0;
            int late = 0;
            double? xp = null;
            foreach (var (_, d) in rows)
            {
                revenue += d.revenue;
                costs += d.costs;
                penalties += d.penalties;
                shipments += d.shipments;
                late += d.late;
                if (d.xp != null) xp = (xp ?? 0) + d.xp.Value;
            }
            double net = revenue - costs - penalties;

            var before = new List<DayRecord>();
            foreach (var st in states)
            {
                var r = st.economy.days.FindFirst(x => x.day == day - 1);
                if (r != null) before.Add(r);
            }
            double? vsPrevious = null;
            if (before.Count > 0)
            {
                double was = 0;
                foreach (var d in before) was += NetOf(d);
                vsPrevious = net - was;
            }

            // the cause that cost the most truck time across the company, and where most of it happened
            DelayCause? topCause = null;
            double topMinutes = 0;
            string topSite = null;
            foreach (var cause in DELAY_CAUSES)
            {
                if (DELAY[cause].external) continue;
                double minutes = 0;
                string where = rows[0].s.siteId;
                double most = -1;
                foreach (var (s, d) in rows)
                {
                    double m = Format.GameMinutes(d.delays.Get(cause));
                    minutes += m;
                    if (m > most)
                    {
                        most = m;
                        where = s.siteId;
                    }
                }
                if (minutes >= DelayViews.ADVICE_MIN && (topCause == null || minutes > topMinutes))
                {
                    topCause = cause;
                    topMinutes = minutes;
                    topSite = where;
                }
            }
            // the conveyor backing up: the forecast says whether the sorters, the sorting area's lane or the forklifts were the limit
            var site = topCause != null ? states.FindFirst(x => x.siteId == topSite) : null;
            var sortWhy = topCause == DelayCause.sorting && site != null ? DelayViews.SortingAdvice(site) : null;
            // the advice as it stands at that site for this day: no dock to add where the building has no room for one, and
            // the guided shift's own trucks named when the day's wait for a door was mostly theirs (that day's record)
            DayRecord siteDay = null;
            foreach (var (s, d) in rows)
                if (s == site)
                {
                    siteDay = d;
                    break;
                }
            AdviceText bas = topCause == null
                ? null
                : site != null && siteDay != null
                    ? DelayViews.CauseAdvice(site, topCause.Value, day, siteDay.delays.Get(DelayCause.assign))
                    : new AdviceText { detail = DELAY[topCause.Value].advice, upgrade = DELAY[topCause.Value].upgrade };
            DelayAdvice advice = null;
            if (topCause != null)
            {
                var c = topCause.Value;
                advice = new DelayAdvice
                {
                    cause = c,
                    title = $"{DELAY[c].label}: {DelayViews.LostText(topMinutes)} lost{(rows.Count > 1 ? $", mostly at {Sites.SiteDef(topSite).@short}" : "")}",
                    detail = sortWhy?.detail ?? bas.detail,
                    upgrade = sortWhy != null ? sortWhy.upgrade : bas.upgrade,
                    // (the config names only the causes crewing fixes: absent, not false, for the rest)
                    staff = sortWhy != null ? sortWhy.staff : DELAY[c].staff ? true : (bool?)null,
                };
            }

            double? onTime = shipments > 0 ? (double)Math.Max(0, shipments - late) / shipments : (double?)null;
            var tone = Tone.good;
            string headline = "A day in profit";
            if (net < 0)
            {
                tone = Tone.bad;
                headline = "The day closed at a loss";
            }
            else if (onTime != null && onTime.Value < 0.9)
            {
                tone = Tone.warn;
                headline = $"In profit, but {Js.S(late)} shipment{(late == 1 ? "" : "s")} late";
            }
            else if (shipments > 0 && late == 0)
            {
                headline = "In profit, every shipment on time";
            }

            var sites = new List<DayReportSite>();
            if (rows.Count > 1)
                foreach (var (s, d) in rows)
                    sites.Add(new DayReportSite { siteId = s.siteId, name = Sites.SiteDef(s.siteId).@short, net = NetOf(d), shipments = d.shipments, late = d.late });

            return new DayReport
            {
                day = day,
                tone = tone,
                headline = headline,
                revenue = revenue,
                costs = costs,
                penalties = penalties,
                net = net,
                shipments = shipments,
                late = late,
                onTime = onTime,
                xp = xp,
                vsPrevious = vsPrevious,
                sites = sites,
                advice = advice,
                floor = FloorLine(rows.Map(r => r.d.floor)),
                // round 5: goods in, cycle counts, short shipments and the racking (StockControlViews)
                stock = StockControlViews.DayLine(rows.Map(r => r.d.stock)),
            };
        }

        /// <summary>"On the floor: 24 rest breaks, 9 forklift pre-use checks (1 worn part found and replaced)…" for a day's routines, or null for a day before them.</summary>
        public static string FloorLine(List<FloorDay> days)
        {
            int breaks = 0, checks = 0, defects = 0, cold = 0;
            bool any = false;
            foreach (var f in days)
            {
                if (f == null) continue;
                any = true;
                breaks += f.breaks;
                checks += f.checks;
                defects += f.defects;
                cold += f.cold;
            }
            if (!any) return null;
            string found = defects > 0 ? $" ({Format.Plural(defects, "worn part")} found and replaced before {(defects == 1 ? "it" : "they")} could fail)" : "";
            string frozen = cold > 0 ? $" {Format.Plural(cold, "frozen pallet")} sat out of the freezer too long." : "";
            return $"On the floor: {Format.Plural(breaks, "rest break")} taken, {Format.Plural(checks, "forklift pre-use check")}{found}.{frozen}";
        }

        // -------------------------------------------------------------------------------------------------------------
        // After you act: what an upgrade was expected to ease, and what the next full day showed

        /// <summary>The truck-delay causes each limit shows up as.</summary>
        static readonly Dictionary<CapacityId, DelayCause[]> CAUSES = new Dictionary<CapacityId, DelayCause[]>
        {
            [CapacityId.forklifts] = new[] { DelayCause.forklift },
            [CapacityId.docks] = new[] { DelayCause.dock },
            [CapacityId.sorting] = new[] { DelayCause.sorting, DelayCause.lanes },
            [CapacityId.sorters] = new[] { DelayCause.sorting },
            [CapacityId.doorLanes] = new[] { DelayCause.lanes },
            [CapacityId.charging] = new[] { DelayCause.forklift },
            [CapacityId.storage] = new[] { DelayCause.storage },
        };

        // JavaScript's `.` (no line terminators) and `$` (the very end, with no multiline flag)
        static readonly Regex ESTIMATE_END = new Regex(@" \(estimate\)\.\z", RegexOptions.CultureInvariant);
        static readonly Regex WAIT = new Regex(@"^Wait for ([^\n\r  ]+?) at the rush: ([^\n\r  ]+)\z", RegexOptions.CultureInvariant);

        /// <summary>
        /// For the day report of `day`: each upgrade bought the day before, what it was expected to ease, and that delay on
        /// `day` against the last full day before the purchase, with the day's shipments for context. An observation over
        /// two days with other things changing, and it says so; nothing when either day is missing or nothing was expected.
        /// </summary>
        public static List<string> AfterAction(IList<GameState> states, IList<DecisionNote> notes, int session, int day)
        {
            var o = new List<string>();
            foreach (var n in notes)
            {
                if (n.session != session || n.day != day - 1) continue;
                var s = states.FindFirst(x => x.siteId == n.siteId);
                var before = s?.economy.days.FindFirst(d => d.day == n.day - 1);
                var after = s?.economy.days.FindFirst(d => d.day == day);
                var moved = n.expects.Filter(e => e.b != null);
                moved.StableSort((x, y) => (y.a ?? 0) - (y.b ?? 0) - ((x.a ?? 0) - (x.b ?? 0)));
                var main = moved.Count > 0 ? moved[0] : null;
                if (s == null || before == null || after == null || main == null) continue;
                double Lost(DayRecord d)
                {
                    double a = 0;
                    foreach (var c in CAUSES[main.id]) a += Format.GameMinutes(d.delays.Get(c));
                    return a;
                }
                string where = states.Count > 1 ? $" at {Sites.SiteDef(n.siteId).@short}" : "";
                string bS = main.b == null ? "null" : Js.S(main.b.Value);
                string share = main.a == null
                    ? $"{Capacity.LIMIT_LABEL[main.id]} (new, about {bS}% at the rush)"
                    : $"{Capacity.LIMIT_LABEL[main.id].ToLowerInvariant()} ({Js.S(main.a.Value)}% → about {bS}% at the rush)";
                // the door wait as the card put it: "the wait for the order door at the rush (about 9 min → a few minutes)"
                Match wait = null;
                if (!string.IsNullOrEmpty(n.waits))
                {
                    string w = ESTIMATE_END.Replace(n.waits, "", 1);
                    int cut = w.IndexOf("; ", StringComparison.Ordinal);
                    var m = WAIT.Match(cut >= 0 ? w.Substring(0, cut) : w);
                    if (m.Success) wait = m;
                }
                string expected = wait != null ? $"{share} and the wait for {wait.Groups[1].Value} ({wait.Groups[2].Value} at the rush)" : share;
                o.Add(
                    $"{n.name} (day {Js.S(n.day)}{where}) was expected to ease {expected}. Trucks lost {DelayViews.LostText(Lost(after))} to {DELAY[CAUSES[main.id][0]].label.ToLowerInvariant()} on day {Js.S(day)}, against {DelayViews.LostText(Lost(before))} on day {Js.S(n.day - 1)}; {Js.S(after.shipments)} shipped ({Js.S(after.late)} late) against {Js.S(before.shipments)} ({Js.S(before.late)}). Traffic, crews and clients changed too, so this is what happened, not a controlled test."
                );
            }
            return o;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Your choices that day: services, off-peak deliveries, rebookings, and what the day showed

        static string ForkliftAt(MaintenanceEntry e) => $"{e.forkliftId} at {Format.ClockString(e.at)}";

        /// <summary>
        /// For the day report of `day`: the forklift services that day and the faults they caught (what a caught fault would
        /// have cost is not known: it never happened), the clients delivering off-peak and what it took off their pay, and the
        /// arrivals moved in the Dock schedule with their fees, each against what the trucks lost waiting for a door that day and
        /// the day before. Observations with other things changing, and they say so; nothing for a choice not made.
        /// `newest`: `day` is the newest on record (the card midnight shows). An older day's card, opened again from the
        /// Performance tab, leaves out the off-peak line (the contracts' terms are today's, not that day's) and the services
        /// line when the maintenance log, which keeps its last SERVICE.logSize entries, may have dropped some of that day's.
        /// `strict` (the HUD's card): the newest day's services line is left out too once the next day's own entries have
        /// filled the log (the card opened again late the next day); left off, the line reads as the original's did.
        /// </summary>
        public static List<string> YourChoices(IList<GameState> states, int day, bool newest = true, bool strict = false)
        {
            var o = new List<string>();
            bool many = states.Count > 1;
            foreach (var s in states)
            {
                string where = many ? $" at {Sites.SiteDef(s.siteId).@short}" : "";
                var today = s.economy.days.FindFirst(d => d.day == day);
                var before = s.economy.days.FindFirst(d => d.day == day - 1);
                if (today == null) continue;
                double? DoorWait(DayRecord d) => d != null ? Format.GameMinutes(d.delays.Get(DelayCause.dock) + d.delays.Get(DelayCause.assign)) : (double?)null;
                string Vs(double? now, double? was) =>
                    now == null ? "" : $"{DelayViews.LostText(now.Value)} lost waiting for a door{(was == null ? "" : $" ({DelayViews.LostText(was.Value)} the day before)")}";
                // services that day, and faults their cover caught
                var all = s.maintenance?.log ?? new List<MaintenanceEntry>();
                var log = all.Filter(e => Format.DayOf(e.at) == day);
                var served = log.Filter(e => e.kind == MaintenanceKind.serviced);
                var caught = log.Filter(e => e.kind == MaintenanceKind.caught);
                var calledOff = log.Filter(e => e.kind == MaintenanceKind.cancelled);
                // (when the log is full from that day on, some of its entries may have dropped out: for an older day, or for
                // the newest once a later day's entries have come into the log, the next day's own work pushing them out)
                bool later = strict && all.Count > 0 && Format.DayOf(all[all.Count - 1].at) > day;
                bool partial = all.Count >= SERVICE.logSize && Format.DayOf(all[0].at) >= day && (!newest || later);
                if ((served.Count > 0 || caught.Count > 0) && !partial)
                {
                    double fees = 0;
                    foreach (var e in served) fees += e.cost;
                    // when each began and what the day's services cost, as the ledger has them
                    string when = string.Join(", ", served.Map(ForkliftAt));
                    string services = served.Count > 0 ? $"Services{where}: {when} (${Js.S(fees)})." : $"No service{where} that day.";
                    string faults = caught.Count > 0
                        ? $"Faults a service caught: {Js.S(caught.Count)} ({string.Join(", ", caught.Map(ForkliftAt))}); what each would have cost, had it stopped the forklift, is not known."
                        : "No fault was caught that day.";
                    string off = calledOff.Count > 0 ? $" Called off: {string.Join(", ", calledOff.Map(e => e.forkliftId))}." : "";
                    o.Add($"{services} {faults}{off}");
                }
                // off-peak deliveries in force that day (the contracts' terms now: only the newest day's)
                var offPeak = new List<Contract>();
                if (newest)
                    foreach (var c in s.contracts.active.ValuesInPlace)
                        if (c.status == ContractStatus.active && c.terms.offPeak == true && c.terms.inPerDay > 0) offPeak.Add(c);
                if (offPeak.Count > 0)
                {
                    double cost = 0;
                    foreach (var c in offPeak) cost += c.terms.inPerDay * ((c.terms.pallets[0] + c.terms.pallets[1]) / 2.0) * c.terms.rateIn * OFF_PEAK.discount;
                    o.Add(
                        $"Off-peak deliveries{where}: {string.Join(", ", offPeak.Map(c => c.client))}, about ${Js.S(JsMath.Round(cost))} a day off their pay. {Vs(DoorWait(today), DoorWait(before))}. An observation, not a controlled test: the rest of the day changed too."
                    );
                }
                // the Dock schedule's moves that day (the book holds the latest day it was used)
                var b = s.appointments;
                if (b != null && b.day == day && b.free + b.charged > 0)
                {
                    bool paid = b.fees != 0 && !double.IsNaN(b.fees);
                    o.Add(
                        $"Arrivals moved{where}: {Js.S(b.free + b.charged)} ({Js.S(b.later)} later, {Js.S(b.earlier)} sooner{(paid ?$", ${Js.S(b.fees)} in carrier fees" : ", all free")}); every deadline stayed. {Vs(DoorWait(today), DoorWait(before))}. An observation, not a controlled test."
                    );
                }
            }
            return o;
        }
    }
}
