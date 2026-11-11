using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.UiModel
{
    public class StaffRow
    {
        public string id;
        public string name;
        public StaffRole role;
        public ShiftId shift;
        public string status;
        public Tone tone;
        public string activity;
        public string vest;
        /// <summary>1 rookie, 2 skilled, 3 expert.</summary>
        public int level;
        public string levelLabel;
        public string trait;
        public string traitText;
        /// <summary>An agency temp for the peak season.</summary>
        public bool agency;
    }

    /// <summary>Someone in the training list: how far they are towards the next level and what training them costs.</summary>
    public sealed class TrainRow
    {
        public string id;
        public string name;
        public StaffRole role;
        public string vest;
        public int level;
        public string levelLabel;
        public string trait;
        public string traitText;
        public bool agency;
        public string progressText;
        public double progress;
        /// <summary>Null for an expert.</summary>
        public double? cost;
    }

    public sealed class TrainingCrew
    {
        public ShiftId shift;
        public string label;
        public List<TrainRow> rows = new List<TrainRow>();
        public double total;
        public int trainable;
        public int skilled;
        public int experts;
    }

    public sealed class RosterRow
    {
        public ShiftId shift;
        public string label;
        public string hours;
        public double premium;
        public bool current;
        public Dictionary<FloorRole, int> counts = new Dictionary<FloorRole, int>();
        public double wagePerHour;
    }

    public sealed class StaffGroup
    {
        /// <summary>A floor role ("operator"…), or "office" for everyone from the office.</summary>
        public string role;
        public string label;
        public List<StaffRow> rows = new List<StaffRow>();
    }

    public sealed class StaffIssue
    {
        public string key;
        public string text;
        public Tone tone;
    }

    public sealed class ReasonLine
    {
        public string label;
        public double delta;
    }

    public sealed class CarParkView
    {
        public int level;
        public int bays;
        public int used;
        public int onRoad;
        public int overflowToday;
    }

    public sealed class WelfareView
    {
        public double score;
        public double pacePct;
        public List<ReasonLine> reasons = new List<ReasonLine>();
        public int seats;
        public int breakroom;
    }

    public sealed class SafetyView
    {
        public double score;
        public List<ReasonLine> reasons = new List<ReasonLine>();
        public int nearMissesToday;
        public int accidentsRecent;
        public int accidents;
        public bool barriers;
        public bool training;
    }

    public sealed class StaffView
    {
        public ShiftId shift;
        public string shiftLabel;
        public string hours;
        public string nextLabel;
        public string nextIn;
        public int onSite;
        public double rateNow;
        public List<StaffGroup> groups = new List<StaffGroup>();
        public bool autoCrew;
        public int forklifts;
        public List<RosterRow> roster = new List<RosterRow>();
        public List<FloorRole> floorRoles = new List<FloorRole>();
        public bool hub;
        public Dictionary<FloorRole, int> max = new Dictionary<FloorRole, int>();
        public double wagesToday;
        public List<StaffIssue> issues = new List<StaffIssue>();
        public List<TrainingCrew> training = new List<TrainingCrew>();
        public int trainingCentre;
        public double cash;
        public OfficeView office;
        public List<TrainRow> officeTeam = new List<TrainRow>();
        public CarParkView carPark;
        public WelfareView welfare;
        public SafetyView safety;
    }

    public sealed class PostLink
    {
        public EntityKind kind;
        public string id;
        public string label;
    }

    public sealed class PersonView : StaffRow
    {
        public string roleLabel;
        public string shiftLabel;
        public string hours;
        public double wage;
        public string onSiteFor;
        public List<PostLink> post = new List<PostLink>();
        public string officeText;
        public string dismissed;
        public string progressText;
        public double progress;
        public string skillText;
        public string learnText;
        public double? trainCost;
        public string trainTo;
    }

    public sealed class OfficeRoleRow
    {
        public OfficeRole role;
        public string label;
        public string plural;
        public int count;
        public int max;
        public string text;
    }

    public sealed class OfficeNext
    {
        public string name;
        public double cost;
    }

    public sealed class OfficeView
    {
        public int level;
        public string name;
        public int desks;
        public int used;
        public OfficeNext next;
        public List<OfficeRoleRow> rows = new List<OfficeRoleRow>();
        public bool staffed;
        public double disputedToday;
        public double costSavedToday;
        public int recordsFixedToday;
        public double trackingToday;
        public int advisedToday;
    }

    /// <summary>
    /// View models for the Staff tab, the person panel and the site office (the original `ui-model/staff.ts` and
    /// `ui-model/office.ts`). Pure: state in, data out.
    /// </summary>
    public static class StaffViews
    {
        public static readonly Dictionary<StaffStatus, string> STAFF_STATUS_LABEL = new Dictionary<StaffStatus, string>
        {
            [StaffStatus.offsite] = "Off duty", [StaffStatus.arriving] = "Arriving", [StaffStatus.walking] = "Walking", [StaffStatus.waiting] = "Waiting",
            [StaffStatus.boarding] = "Boarding", [StaffStatus.working] = "On duty", [StaffStatus.idle] = "Standing by", [StaffStatus.handover] = "Handing over",
            [StaffStatus.alighting] = "Handing over", [StaffStatus.leaving] = "Going home",
        };

        public static readonly Dictionary<StaffStatus, Tone> STAFF_STATUS_TONE = new Dictionary<StaffStatus, Tone>
        {
            [StaffStatus.offsite] = Tone.neutral, [StaffStatus.arriving] = Tone.info, [StaffStatus.walking] = Tone.info, [StaffStatus.waiting] = Tone.warn,
            [StaffStatus.boarding] = Tone.info, [StaffStatus.working] = Tone.good, [StaffStatus.idle] = Tone.neutral, [StaffStatus.handover] = Tone.accent,
            [StaffStatus.alighting] = Tone.accent, [StaffStatus.leaving] = Tone.neutral,
        };

        static void Fill(StaffRow r, GameState s, StaffMember m)
        {
            int level = SkillLevel(m.xp);
            var trait = StaffSystem.TraitOf(m);
            r.id = m.id;
            r.name = m.name;
            r.role = m.role;
            r.shift = m.shift;
            // (someone on their rest break says so: StaffBreaks)
            bool resting = StaffSystem.OnBreak(s, m) && m.status != StaffStatus.offsite && m.status != StaffStatus.leaving;
            r.status = resting ? "On break" : STAFF_STATUS_LABEL[m.status];
            r.tone = resting ? Tone.neutral : STAFF_STATUS_TONE[m.status];
            r.activity = StaffSystem.StaffActivity(s, m);
            r.vest = VestColor(m.role);
            r.level = level;
            r.levelLabel = SkillLabel(level);
            r.trait = trait.label;
            r.traitText = trait.text;
            r.agency = m.agency == true;
        }

        public static StaffRow Row(GameState s, StaffMember m)
        {
            var r = new StaffRow();
            Fill(r, s, m);
            return r;
        }

        /// <summary>Hours on the job towards the next level.</summary>
        static (string text, double progress) ProgressOf(StaffMember m)
        {
            int level = SkillLevel(m.xp);
            if (level >= 3) return ($"{Js.S(Math.Floor(m.xp))} h on the job", 1);
            double from = SKILL.xpFor[level - 1];
            double to = SKILL.xpFor[level];
            return ($"{Js.S(Math.Floor(m.xp))} of {Js.S(to)} h to {SkillLabel(level + 1)}", JsMath.Round(((m.xp - from) / (to - from)) * 100) / 100);
        }

        static TrainRow TrainRowOf(GameState s, StaffMember m)
        {
            int level = SkillLevel(m.xp);
            var p = ProgressOf(m);
            var trait = StaffSystem.TraitOf(m);
            return new TrainRow
            {
                id = m.id, name = m.name, role = m.role, vest = VestColor(m.role), level = level, levelLabel = SkillLabel(level),
                trait = trait.label, traitText = trait.text, agency = m.agency == true, progressText = p.text, progress = p.progress,
                cost = StaffSystem.TrainingCost(s, m),
            };
        }

        static int RoleOrder(StaffRole r) => (int)r;

        static int StatusOrder(StaffStatus st)
        {
            switch (st)
            {
                case StaffStatus.working: return 0;
                case StaffStatus.handover:
                case StaffStatus.alighting: return 1;
                case StaffStatus.boarding: return 2;
                case StaffStatus.waiting: return 3;
                case StaffStatus.walking: return 4;
                case StaffStatus.idle: return 5;
                case StaffStatus.arriving: return 6;
                case StaffStatus.leaving: return 7;
                default: return 8;
            }
        }

        static int ByRoleThenName(StaffMember a, StaffMember b)
        {
            int r = RoleOrder(a.role) - RoleOrder(b.role);
            return r != 0 ? r : string.CompareOrdinal(a.name, b.name);
        }

        /// <summary>Each shift's crew (everyone still on the roster) with their skills.</summary>
        public static List<TrainingCrew> TrainingCrews(GameState s)
        {
            var o = new List<TrainingCrew>();
            foreach (var d in SHIFTS)
            {
                var crew = StaffSystem.Members(s).Filter(m => m.shift == d.id && !m.dismissed);
                crew.StableSort((a, b) => ByRoleThenName(a, b));
                var rows = crew.Map(m => TrainRowOf(s, m));
                var priced = rows.Filter(r => r.cost != null);
                double total = 0;
                foreach (var r in priced) total += r.cost.Value;
                o.Add(new TrainingCrew { shift = d.id, label = d.label, rows = rows, total = total, trainable = priced.Count, skilled = rows.Count(r => r.level == 2), experts = rows.Count(r => r.level == 3) });
            }
            return o;
        }

        public static StaffView View(GameState s)
        {
            var cur = ShiftAt(s.time);
            var next = NextShiftChange(s.time);
            var here = StaffSystem.Members(s).Filter(m => m.status != StaffStatus.offsite);
            List<StaffRow> Sorted(List<StaffMember> list)
            {
                list.StableSort((a, b) =>
                {
                    int x = StatusOrder(a.status) - StatusOrder(b.status);
                    return x != 0 ? x : ByRoleThenName(a, b);
                });
                return list.Map(m => Row(s, m));
            }
            var groups = new List<StaffGroup>();
            foreach (var role in FLOOR_ROLES)
            {
                var sr = StaffRoles.Of(role);
                groups.Add(new StaffGroup { role = role.ToString(), label = ROLE_PLURAL[sr], rows = Sorted(here.Filter(m => m.role == sr)) });
            }
            var officeHere = here.Filter(m => Config.Office.IsOfficeRole(m.role));
            if (officeHere.Count > 0) groups.Add(new StaffGroup { role = "office", label = "Office staff", rows = Sorted(officeHere) });
            var L = GetLayout(s);
            bool sortingArea = L.sortingArea;
            if (!sortingArea)
            {
                int i = groups.FindIndex(g => g.role == "sorter");
                if (i >= 0 && groups[i].rows.Count == 0) groups.RemoveAt(i);
            }
            var issues = new List<StaffIssue>();
            var uncrewed = StaffSystem.UncrewedForklifts(s);
            uncrewed.StableSort((a, b) => string.CompareOrdinal(a.id, b.id));
            foreach (var f in uncrewed) issues.Add(new StaffIssue { key = $"fl:{f.id}", text = $"{f.id} has no operator: it stays parked.", tone = Tone.bad });
            var docks = s.docks.Values;
            docks.StableSort((a, b) => a.number - b.number);
            foreach (var d in docks)
            {
                if (StaffSystem.DockNeedsChecker(s, d.id) && StaffSystem.CheckerAt(s, d.id) == null && !here.Any(m => m.post is PostDock pd && pd.id == d.id))
                    issues.Add(new StaffIssue
                    {
                        key = $"dk:{d.id}",
                        text = d.conveyor != null ? $"No dock checker at {DockName(d)}: the driver unloads onto the conveyor alone, at about half the pace." : $"No dock checker at {DockName(d)}: each pallet takes about 50 s longer.",
                        tone = Tone.warn,
                    });
            }
            int clerks = StaffSystem.ClerksAtGate(s);
            if (clerks == 0 && !here.Any(m => m.role == StaffRole.clerk && m.status != StaffStatus.leaving)) issues.Add(new StaffIssue { key = "gate", text = "Gate on self-service: check-in takes 2.5 times as long.", tone = Tone.warn });
            if (sortingArea)
            {
                var lanes = Helpers.SortLaneCounts(s, L);
                if (lanes.unsorted > 0 && StaffSystem.SortersOnDuty(s) == 0)
                {
                    int n = lanes.unsorted;
                    // at the hub nobody else clears the chutes: the cages wait there and the line backs up to the inbound doors
                    string text = L.hub
                        ? $"Nobody in the sort hall: {n} cage{(n == 1 ? " waits" : "s wait")} at the chutes unscanned, and nothing reaches the holding rows until a sorter is on."
                        : $"Nobody at the sort benches: {n} pallet{(n == 1 ? "" : "s")} in the sort lanes go into the racks unscanned.";
                    issues.Add(new StaffIssue { key = "sort", text = text, tone = Tone.warn });
                }
            }
            int onRoad = StaffSystem.ParkedOnRoad(s);
            if (onRoad > 0) issues.Add(new StaffIssue { key = "carpark", text = $"Car park full: {onRoad} {(onRoad == 1 ? "person is" : "people are")} parked on the road and walk in through the gate.", tone = Tone.warn });
            var welfare = StaffSystem.SiteWelfare(s);
            if (welfare.reasons.Any(r => r.label.Contains("on break"))) issues.Add(new StaffIssue { key = "seats", text = "More people on break than seats: welfare suffers. A bigger breakroom (Upgrades → Site) has more.", tone = Tone.warn });
            var safety = SafetySystem.SiteSafety(s);
            // an Expert who has handed in their notice (MoraleSystem), with when they go and what keeps them
            foreach (var m in StaffSystem.Members(s))
                if (m.noticeUntil != null)
                    issues.Add(new StaffIssue { key = $"notice:{m.id}", text = $"{m.name}, an Expert {ROLE_LABEL[m.role].ToLowerInvariant()}, has handed in their notice and leaves {MoraleSystem.When(s, m.noticeUntil.Value)}: a rest day or a raise in their panel keeps them.", tone = Tone.bad });
            foreach (var m in StaffSystem.Members(s))
                if ((m.injuredUntil ?? -1) > s.time)
                    issues.Add(new StaffIssue { key = $"hurt:{m.id}", text = $"{m.name} is off work after an accident, back {Format.ClockString(m.injuredUntil.Value)} tomorrow; the {SHIFT_BY_ID[m.shift].label.ToLowerInvariant()} shift runs one short.", tone = Tone.bad });
                else if (WarningSystem.Away(s, m) && m.off == StaffOff.rest)
                    issues.Add(new StaffIssue { key = $"rest:{m.id}", text = $"{m.name} is on a rest day until {MoraleSystem.When(s, m.offUntil.Value)}; the {SHIFT_BY_ID[m.shift].label.ToLowerInvariant()} shift runs one short.", tone = Tone.warn });
                else if (WarningSystem.Away(s, m) && m.off == StaffOff.course)
                    issues.Add(new StaffIssue { key = $"course:{m.id}", text = $"{m.name} is away on a course until {MoraleSystem.When(s, m.offUntil.Value)}; the {SHIFT_BY_ID[m.shift].label.ToLowerInvariant()} shift runs one short.", tone = Tone.info });
                else if (WarningSystem.Away(s, m))
                {
                    // a sick call (WarningSystem): covered by an agency temp, or the shift runs short
                    bool covered = WarningSystem.CoverExtra(s, m.shift, m.role) > 0;
                    string shift = SHIFT_BY_ID[m.shift].label.ToLowerInvariant();
                    issues.Add(new StaffIssue
                    {
                        key = $"sick:{m.id}",
                        text = $"{m.name} is off sick until {Format.ClockString(m.offUntil.Value)}; {(covered ? $"an agency temp stands in on the {shift} shift." : $"the {shift} shift runs one short.")}",
                        tone = covered ? Tone.warn : Tone.bad,
                    });
                }
            if (safety.nearMissesToday >= SAFETY.warnMisses || safety.score < SAFETY.warnBelow)
            {
                string text = $"{safety.nearMissesToday} near miss{(safety.nearMissesToday == 1 ? "" : "es")} between people and forklifts today (safety {Js.S(safety.score)}/100). {(SafetySystem.HasBarriers(s) ? "" : "Pedestrian barriers (Upgrades → Site) keep them apart. ")}{(SafetySystem.HasSafetyTraining(s) ? "" : "Safety training makes an accident less likely.")}";
                issues.Add(new StaffIssue { key = "safety", text = text.Trim(), tone = safety.accidentsRecent > 0 ? Tone.bad : Tone.warn });
            }
            double minutes = Format.GameMinutes(next.at - s.time);
            double rate = 0;
            foreach (var m in here) rate += Pay.Wage(s, m);
            var roster = new List<RosterRow>();
            foreach (var d in SHIFTS)
                roster.Add(new RosterRow
                {
                    shift = d.id, label = d.label, hours = ShiftHours(d.id), premium = d.premium, current = d.id == cur,
                    counts = new Dictionary<FloorRole, int>
                    {
                        [FloorRole.@operator] = StaffSystem.Wanted(s, d.id, StaffRole.@operator), [FloorRole.checker] = StaffSystem.Wanted(s, d.id, StaffRole.checker),
                        [FloorRole.clerk] = StaffSystem.Wanted(s, d.id, StaffRole.clerk), [FloorRole.sorter] = StaffSystem.Wanted(s, d.id, StaffRole.sorter),
                    },
                    wagePerHour = JsMath.Round(StaffSystem.ShiftWagePerHour(s, d.id)),
                });
            var officeTeam = StaffSystem.Members(s).Filter(m => Config.Office.IsOfficeRole(m.role) && !m.dismissed);
            officeTeam.StableSort((a, b) => ByRoleThenName(a, b));
            int carPark = s.upgrades.Get(UpgradeId.carPark);
            int breakroom = s.upgrades.Get(UpgradeId.breakroom);
            return new StaffView
            {
                shift = cur,
                shiftLabel = $"{SHIFT_BY_ID[cur].label} shift",
                hours = ShiftHours(cur),
                nextLabel = SHIFT_BY_ID[next.shift].label.ToLowerInvariant(),
                nextIn = minutes < 1 ? "now" : Format.FmtDuration(minutes),
                onSite = here.Count,
                rateNow = JsMath.Round(rate),
                groups = groups,
                autoCrew = s.staffing.roster.autoCrew,
                forklifts = s.forklifts.Count,
                roster = roster,
                floorRoles = new List<FloorRole>(FLOOR_ROLES).Filter(r => r != FloorRole.sorter || sortingArea),
                hub = L.hub,
                max = new Dictionary<FloorRole, int> { [FloorRole.@operator] = s.forklifts.Count, [FloorRole.checker] = STAFF.maxCheckers, [FloorRole.clerk] = STAFF.maxClerks, [FloorRole.sorter] = STAFF.maxSorters },
                wagesToday = JsMath.Round(s.staffing.wagesToday),
                issues = issues,
                training = TrainingCrews(s),
                trainingCentre = s.upgrades.Get(UpgradeId.trainingCentre),
                cash = JsMath.Round(s.economy.cash),
                office = OfficeOf(s),
                officeTeam = officeTeam.Map(m => TrainRowOf(s, m)),
                carPark = new CarParkView { level = carPark, bays = CarPark.CarParkCapacity(carPark), used = StaffSystem.BaysInUse(s), onRoad = StaffSystem.ParkedOnRoad(s), overflowToday = s.carPark?.overflowToday ?? 0 },
                safety = new SafetyView
                {
                    score = JsMath.Round(safety.score),
                    reasons = safety.reasons.Map(r => new ReasonLine { label = r.label, delta = r.delta }),
                    nearMissesToday = safety.nearMissesToday,
                    accidentsRecent = safety.accidentsRecent,
                    accidents = s.safety?.accidents ?? 0,
                    barriers = SafetySystem.HasBarriers(s),
                    training = SafetySystem.HasSafetyTraining(s),
                },
                welfare = new WelfareView
                {
                    score = JsMath.Round(welfare.score),
                    pacePct = JsMath.Round((welfare.pace - 1) * 100),
                    reasons = welfare.reasons.Map(r => new ReasonLine { label = r.label, delta = r.delta }),
                    seats = Welfare.BreakSeats(breakroom),
                    breakroom = breakroom,
                },
            };
        }

        /// <summary>What someone's pace (level and trait) means for their role.</summary>
        static string PaceText(StaffMember m, bool hub)
        {
            double pct = JsMath.Round((StaffSystem.PaceOf(m) - 1) * 100);
            if (Config.Office.IsOfficeRole(m.role))
            {
                double more = JsMath.Round((OfficeEffects.OfficeWeight(m) - 1) * 100);
                return more > 0 ? $"Their office work goes {Js.S(more)}% further than a rookie's (skill and trait together)." : "Their office work counts as one person; skilled and expert staff count for more.";
            }
            if (pct <= 0) return $"Works at the standard pace; skilled staff work {Js.S(JsMath.Round((SKILL.pace[1] - 1) * 100))}% faster.";
            string p = Js.S(pct);
            switch (m.role)
            {
                case StaffRole.@operator: return $"Drives and handles pallets {p}% faster than the standard pace.";
                case StaffRole.checker: return $"Pallets change hands {p}% faster than the standard pace at the door they check.";
                case StaffRole.clerk: return $"Checks trucks in and out {p}% faster than the standard pace.";
                case StaffRole.sorter: return hub ? $"Scans the cages and pushes them to the holding rows {p}% faster than the standard pace." : $"Scans and labels pallets {p}% faster than the standard pace.";
                default: return $"Works {p}% faster than the standard pace.";
            }
        }

        public static PersonView Person(GameState s, string id)
        {
            var m = s.staff[id];
            if (m == null) return null;
            var v = new PersonView();
            Fill(v, s, m);
            if (m.post is PostForklift pf) v.post.Add(new PostLink { kind = EntityKind.forklift, id = pf.id, label = pf.id });
            if (m.post is PostDock pd)
            {
                v.post.Add(new PostLink { kind = EntityKind.dock, id = pd.id, label = Describe.DoorName(s, pd.id) });
                var d = s.docks[pd.id];
                var t = d != null && !string.IsNullOrEmpty(d.truckId) ? s.trucks[d.truckId] : null;
                if (t != null) v.post.Add(new PostLink { kind = EntityKind.truck, id = t.id, label = t.id });
            }
            double mins = m.status != StaffStatus.offsite ? (s.time - m.onSiteSince) / Balance.SIM_SECONDS_PER_GAME_MINUTE : -1;
            int level = SkillLevel(m.xp);
            var p = ProgressOf(m);
            double learn = StaffSystem.LearnRate(s, m);
            v.roleLabel = ROLE_LABEL[m.role];
            v.shiftLabel = $"{SHIFT_BY_ID[m.shift].label} shift";
            v.hours = ShiftHours(m.shift);
            v.wage = JsMath.Round(Pay.Wage(s, m) * 100) / 100;
            v.onSiteFor = mins < 0 ? "—" : Format.FmtDuration(mins);
            v.dismissed = m.dismissed ? $"Taken off the roster: {(mins < 0 ? "at home" : "goes home at the end of this visit")}. Enlarging the shift again within a day brings them back before anyone new is hired." : null;
            v.officeText = Config.Office.IsOfficeRole(m.role) ? Config.Office.OFFICE_ROLE_DEFS[StaffRoles.AsOffice(m.role)].does : null;
            v.progressText = p.text;
            v.progress = p.progress;
            v.skillText = PaceText(m, s.building?.hub == true);
            v.learnText = learn != 1 ? $"Learning {(learn == TRAINING_CENTRE.learnRate ? "50% faster" : $"{Js.S(double.Parse(Js.Fixed(learn, 1), System.Globalization.CultureInfo.InvariantCulture))}× as fast")}" : "";
            v.trainCost = StaffSystem.TrainingCost(s, m);
            v.trainTo = level < 3 ? SkillLabel(level + 1) : "";
            return v;
        }

        static string Pct(double x) => $"{Js.S(JsMath.Round(x * 100))}%";

        /// <summary>One line on what a role's people are doing for the business right now.</summary>
        public static string OfficeEffectText(OfficeRole role, OfficeFx fx)
        {
            switch (role)
            {
                case OfficeRole.manager:
                    return $"The yard autopilot reacts {Pct(1 - fx.autopilot)} sooner, and the floor learns {Pct(fx.learn - 1)} faster.";
                case OfficeRole.logistics:
                    return $"Deliveries are booked in ahead: they check in {Pct(1 - fx.checkIn)} quicker and go straight to a free door. Orders are planned before picking, the pick face is replenished {Pct(1 - fx.replenish)} sooner, and tracking earns {Pct(fx.tracking)} more on every order.";
                case OfficeRole.accountant:
                    return $"Disputes {Pct(fx.dispute)} of every penalty, claim and detention invoice, and cuts the running costs by {Pct(fx.costCut)}.";
                case OfficeRole.it:
                    return $"Inventory mismatches {Pct(1 - fx.mismatch)} rarer, scanners {Pct(1 / fx.scanPace - 1)} quicker, a stock record reconciled every {Js.S(JsMath.Round(Config.Office.OFFICE.reconcileMinutes / Math.Max(1, fx.staffed.Get(OfficeRole.it))))} min.";
                case OfficeRole.hr:
                    return $"Sick calls {Pct(1 - fx.sick)} rarer and resignations {Pct(1 - fx.quit)} rarer, posts filled {Pct(1 - fx.recruit)} sooner, and a shift with nothing wrong eases its Experts from poor welfare up.";
                case OfficeRole.safety:
                    return $"Near misses {Pct(1 - 1 / fx.nearMissCooldown)} rarer, {Pct(1 - fx.accident)} fewer of them end in an accident, and the safety score is {Js.S(JsMath.Round(fx.safetyScore))} higher.";
                default:
                    return $"Contract offers come {Pct(1 - fx.offerPace)} sooner, and an unhappy client allows {Js.S(fx.grace)} more shipment{(fx.grace == 1 ? "" : "s")} before leaving.";
            }
        }

        public static OfficeView OfficeOf(GameState s)
        {
            int level = s.upgrades.Get(UpgradeId.siteOffice);
            int desks = Config.Office.OfficeDesks(level);
            var office = s.staffing.office ?? StaffSystem.EmptyOffice();
            int used = 0;
            foreach (var r in Config.Office.OFFICE_ROLES) used += office.Get(r);
            var fx = OfficeEffects.Of(s);
            var nextDef = Config.Office.OFFICE_LEVELS.At(level);
            var rows = new List<OfficeRoleRow>();
            foreach (var role in Config.Office.OFFICE_ROLES)
            {
                var def = Config.Office.OFFICE_ROLE_DEFS[role];
                int count = office.Get(role);
                // (the HR and safety advisors come with the people office, both floors: round 7)
                if (count == 0 && level < Config.Office.PEOPLE_OFFICE_LEVEL && Config.Office.InPeopleOffice(role)) continue;
                rows.Add(new OfficeRoleRow { role = role, label = def.label, plural = def.plural, count = count, max = Math.Min(def.max, count + Math.Max(0, desks - used)), text = count > 0 ? OfficeEffectText(role, fx) : def.does });
            }
            return new OfficeView
            {
                level = level,
                name = level != 0 ? Config.Office.OFFICE_LEVELS[level - 1].name : "No office yet",
                desks = desks,
                used = used,
                next = nextDef != null ? new OfficeNext { name = nextDef.name, cost = nextDef.cost } : null,
                rows = rows,
                staffed = OfficeEffects.OfficeStaffed(s),
                disputedToday = JsMath.Round(s.office?.disputedToday ?? 0),
                costSavedToday = JsMath.Round(s.office?.costSavedToday ?? 0),
                recordsFixedToday = s.office?.recordsFixedToday ?? 0,
                trackingToday = JsMath.Round(s.office?.trackingToday ?? 0),
                advisedToday = s.office?.advisedToday ?? 0,
            };
        }

        /// <summary>"$312 disputed, $140 of running costs saved, 2 records fixed" for the day report and notices.</summary>
        public static string OfficeSummary(OfficeView v)
        {
            var parts = new List<string>();
            if (v.disputedToday != 0) parts.Add($"{Format.FmtMoney(v.disputedToday)} of penalties disputed");
            if (v.costSavedToday != 0) parts.Add($"{Format.FmtMoney(v.costSavedToday)} of running costs saved");
            if (v.recordsFixedToday != 0) parts.Add($"{v.recordsFixedToday} stock record{(v.recordsFixedToday == 1 ? "" : "s")} fixed");
            if (v.trackingToday != 0) parts.Add($"{Format.FmtMoney(v.trackingToday)} paid for tracking");
            if (v.advisedToday != 0) parts.Add($"{v.advisedToday} deliver{(v.advisedToday == 1 ? "y" : "ies")} booked in ahead");
            return string.Join(", ", parts);
        }
    }
}
