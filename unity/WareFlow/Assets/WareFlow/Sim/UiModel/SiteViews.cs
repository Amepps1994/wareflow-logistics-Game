using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.UiModel
{
    public sealed class PeakView
    {
        public PeakPhase phase;
        public int daysToStart;
        public int dayIndex;
        public int days;
        public int daysLeft;
        public int firstDay;
        public string span;
        public string volumeText;
        public int shipments;
        public int late;
        public double? onTime;
        public double revenue;
        public int crews;
        public int maxCrews;
        public string crewAdds;
        public double crewCostPerDay;
        /// <summary>The year of the career it is (0 the first), the grade the share on time so far would give, and the best score to beat (null before the first report).</summary>
        [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)] public int year;
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)] public string grade;
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)] public int? best;
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)] public int? bestYear;
    }

    public sealed class ForecastLine
    {
        public WeatherKind kind;
        public string label;
        public string when;
        public bool tomorrow;
    }

    public sealed class WeatherNext
    {
        public WeatherKind kind;
        public string label;
        public string at;
        public bool tomorrow;
    }

    public sealed class WeatherView
    {
        public WeatherKind kind;
        public string label;
        public double intensity;
        public double tempC;
        public string month;
        public string until;
        public WeatherNext next;
        public string effect;
        public List<ForecastLine> lines = new List<ForecastLine>();
    }

    public sealed class AchievementRow
    {
        public string id;
        public AchievementGroup group;
        public string title;
        public string detail;
        public bool done;
        public int? day;
        public bool hidden;
    }

    public sealed class AchievementGroupView
    {
        public AchievementGroup group;
        public string label;
        public List<AchievementRow> rows = new List<AchievementRow>();
    }

    public sealed class AchievementsView
    {
        public int done;
        public int total;
        public List<AchievementGroupView> groups = new List<AchievementGroupView>();
        public bool barred;
    }

    public enum SiteRowStatus { active, open, available, locked }

    public sealed class SiteLive
    {
        public double full;
        public int docked;
        public int docks;
        public int forklifts;
        public int waiting;
        public int alerts;
        public double revenueToday;
    }

    public sealed class SiteRow
    {
        public string id;
        public string code;
        public string name;
        public string @short;
        public SiteRowStatus status;
        public double full;
        public int docked;
        public int docks;
        public int forklifts;
        public int waiting;
        public int alerts;
        public double revenueToday;
        public double openCost;
        public int unlockLevel;
        public double minReputation;
        public int size;
        public string blocker;
        public string pitch;
    }

    /// <summary>
    /// The peak season card, the weather in the top bar, the achievements list and the site menu (the original
    /// `ui-model/peak.ts`, `weather.ts`, `achievements.ts` and `network.ts`). Pure, but for the weather view, which plans
    /// the forecast ahead as the original does.
    /// </summary>
    public static class SiteViews
    {
        static readonly ShiftId[] SHIFT_IDS = { ShiftId.day, ShiftId.evening, ShiftId.night };

        /// <summary>What one more agency crew costs a day at this site: its people on every shift at the premium, for eight hours.</summary>
        public static double AgencyCrewCost(GameState s)
        {
            int crews = s.staffing.agency ?? 0;
            double perHour = 0;
            foreach (var shift in SHIFT_IDS)
            {
                var counts = s.staffing.roster.counts[shift];
                int sorters = counts.TryGetValue(FloorRole.sorter, out var so) ? so : 0;
                int clerks = counts.TryGetValue(FloorRole.clerk, out var cl) ? cl : 0;
                if (Sites.EffectiveFixtures(s).sortingArea && sorters + crews < Config.Staff.STAFF.maxSorters) perHour += Config.Staff.WageRate(StaffRole.sorter, shift) * Peak.PEAK.crewPremium;
                if (crews == 0 && clerks < 2) perHour += Config.Staff.WageRate(StaffRole.clerk, shift) * Peak.PEAK.crewPremium;
            }
            return JsMath.Round(perHour * 8);
        }

        public static PeakView PeakOf(IList<GameState> states, GameState site)
        {
            var info = Peak.PeakInfoOf(site.day);
            if (info.phase == PeakPhase.none) return null;
            int shipments = 0, late = 0;
            double revenue = 0;
            foreach (var st in states)
            {
                foreach (var d in st.economy.days)
                {
                    if (d.day < info.firstDay || d.day > info.lastDay) continue;
                    shipments += d.shipments;
                    late += d.late;
                    revenue += d.revenue;
                }
                if (st.day >= info.firstDay && st.day <= info.lastDay)
                {
                    shipments += st.metrics.completedToday;
                    late += st.metrics.lateToday;
                    revenue += st.economy.revenueToday;
                }
            }
            return new PeakView
            {
                phase = info.phase,
                daysToStart = info.daysToStart,
                dayIndex = info.dayIndex,
                days = Peak.PEAK.days,
                daysLeft = info.daysLeft,
                firstDay = info.firstDay,
                span = Peak.PeakSpan(),
                volumeText = Peak.VolumeText(info.year),
                year = info.year,
                grade = info.phase == PeakPhase.peak && shipments > 0 ? Peak.GradeOf(shipments, late) : null,
                best = site.progress.peak?.best,
                bestYear = site.progress.peak?.bestYear,
                shipments = shipments,
                late = late,
                onTime = shipments != 0 ? (double)(shipments - late) / shipments : (double?)null,
                revenue = JsMath.Round(revenue),
                crews = site.staffing.agency ?? 0,
                maxCrews = Peak.PEAK.maxCrews,
                crewAdds = StaffSystem.AgencyCrewAdds(site),
                crewCostPerDay = AgencyCrewCost(site),
            };
        }

        public static WeatherView WeatherOf(GameState s)
        {
            WeatherSystem.EnsurePlanned(s);
            var now = WeatherSystem.SpellAt(s, s.time);
            var kind = now?.kind ?? WeatherKind.clear;
            double tomorrowFrom = WeatherSystem.DayStartTime(Format.DayOf(s.time) + 1);
            double horizon = s.time + (Weather.WEATHER.forecastHours * 3600) / GAME_SECONDS_PER_SIM_SECOND;
            var ahead = s.weather.spells.Filter(sp => sp.to > s.time && sp.from < horizon);
            var next = ahead.FindFirst(sp => sp != now && !string.IsNullOrEmpty(Weather.WEATHER_KINDS[sp.kind].effect) && sp.kind != kind);
            // a spell that runs to midnight and on is "all day" rather than "until 00:00"
            bool lasts = now == null || now.to - WeatherSystem.DayStartTime(Format.DayOf(s.time)) >= DAY_SIM_SECONDS - 1;
            return new WeatherView
            {
                kind = kind,
                label = Weather.WEATHER_KINDS[kind].label,
                intensity = now?.intensity ?? 1,
                tempC = s.weather.tempC,
                month = Weather.MONTHS[Weather.MonthOf(Format.DayOf(s.time))],
                until = lasts || now == null ? null : Format.ClockString(now.to),
                next = next != null ? new WeatherNext { kind = next.kind, label = Weather.WEATHER_KINDS[next.kind].label, at = Format.ClockString(next.from), tomorrow = next.from >= tomorrowFrom } : null,
                effect = Weather.WEATHER_KINDS[kind].effect,
                lines = ahead.Map(sp => new ForecastLine { kind = sp.kind, label = Weather.WEATHER_KINDS[sp.kind].label, when = $"{Format.ClockString(sp.from)}–{Format.ClockString(sp.to)}", tomorrow = sp.from >= tomorrowFrom }),
            };
        }

        public static AchievementsView AchievementsOf(IList<GameState> states, Progress progress)
        {
            var earned = new Dictionary<string, int>();
            if (progress.achievements != null) foreach (var a in progress.achievements) earned[a.id] = a.day;
            // what is met but not yet announced (the next check will) reads as done too
            var facts = Achievements.AchievementFactsOf(states, progress);
            var rows = new List<AchievementRow>();
            foreach (var a in Achievements.ACHIEVEMENTS)
            {
                bool has = earned.TryGetValue(a.id, out var day);
                bool done = has || (!progress.devToolsUsed && a.done(facts));
                bool hidden = a.hidden && !done;
                rows.Add(new AchievementRow { id = a.id, group = a.group, title = hidden ? "A hidden achievement" : a.title, detail = hidden ? "Keep playing." : a.detail, done = done, day = has ? day : (int?)null, hidden = hidden });
            }
            var groups = new List<AchievementGroupView>();
            foreach (var kv in Achievements.ACHIEVEMENT_GROUPS) groups.Add(new AchievementGroupView { group = kv.Key, label = kv.Value, rows = rows.Filter(r => r.group == kv.Key) });
            return new AchievementsView { done = rows.Count(r => r.done), total = rows.Count, groups = groups, barred = progress.devToolsUsed };
        }

        public static SiteLive LiveOf(GameState s)
        {
            var L = GetLayout(s);
            var c = Helpers.StorageCounts(s, L);
            double full = c.capacity != 0 ? JsMath.Round(((double)c.used / c.capacity) * 100) : 0;
            int waiting = s.trucks.CountWhere(t => Helpers.IsOnSite(t) && (t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued || t.status == TruckStatus.waiting));
            int offline = s.docks.CountWhere(d => d.status == DockStatus.offline);
            int decisions = s.events.Count(e => !e.resolved);
            // offers and renewals expire unanswered, so they count while they wait
            int offers = s.contracts.offers.Count;
            return new SiteLive
            {
                full = full,
                docked = s.docks.CountWhere(d => d.status == DockStatus.occupied),
                docks = s.docks.Count,
                forklifts = s.forklifts.Count,
                waiting = waiting,
                alerts = decisions + offers + offline + (full >= 90 ? 1 : 0),
                revenueToday = JsMath.Round(s.economy.revenueToday),
            };
        }

        public static List<SiteRow> Rows(Network n)
        {
            var o = new List<SiteRow>();
            foreach (var def in Sites.SITES)
            {
                n.sites.TryGetValue(def.id, out var sim);
                var live = sim != null ? LiveOf(sim.state) : null;
                double reputation = n.Active.state.reputation;
                var status = sim != null ? (def.id == n.activeId ? SiteRowStatus.active : SiteRowStatus.open) : n.progress.level >= def.unlockLevel && reputation >= def.minReputation ? SiteRowStatus.available : SiteRowStatus.locked;
                o.Add(new SiteRow
                {
                    id = def.id, code = def.code, name = def.name, @short = def.@short, status = status,
                    full = live?.full ?? 0, docked = live?.docked ?? 0, docks = live?.docks ?? def.start.docks, forklifts = live?.forklifts ?? def.forklifts,
                    waiting = live?.waiting ?? 0, alerts = live?.alerts ?? 0, revenueToday = live?.revenueToday ?? 0,
                    openCost = def.openCost, unlockLevel = def.unlockLevel, minReputation = def.minReputation,
                    size = sim != null ? Warehouse.SiteSize(sim.state) : def.size,
                    blocker = sim != null ? null : n.OpenBlocker(def.id),
                    pitch = def.pitch,
                });
            }
            return o;
        }
    }
}
