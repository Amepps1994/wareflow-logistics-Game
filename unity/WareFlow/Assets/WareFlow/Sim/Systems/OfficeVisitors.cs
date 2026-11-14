using System;
using System.Collections.Generic;
using System.Text;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Layout.OfficeDesks;

namespace WareFlow.Sim.Systems
{
    /// <summary>Who comes to the site office (OfficeVisitors): a courier with the post, a candidate for a post being recruited, the auditor.</summary>
    public enum VisitorKind { courier, candidate, auditor }

    /// <summary>Where a visitor is at a moment and what they are doing (OfficeVisitors.At).</summary>
    public struct VisitorMoment
    {
        public string id;
        public VisitorKind kind;
        public double x, z, heading;
        public bool walking, seated;
        /// <summary>Seated at a table or a desk (forearms on it), not on a reception chair.</summary>
        public bool atTable;
        /// <summary>Indoors, on the office block's floor (outside, on the ground).</summary>
        public bool inside;
        /// <summary>Metres walked on this visit (the gait's phase).</summary>
        public double stride;
        /// <summary>What they are doing, in a few words ("Signing in at reception").</summary>
        public string doing;
    }

    /// <summary>
    /// Visitors to the site office (round 8): a courier brings the day's post and parcels to the reception counter each
    /// morning the office is rented; while the real books recruit for a post, a candidate comes for an interview with the
    /// HR advisor across their desk (or, without one, the operations manager in their office) once both floors are rented;
    /// and on an audit's day the auditor signs in, sits in on the morning meeting and works through the site's records in
    /// the meeting room. They come on foot from the visitors' parking on the road outside the gate.
    ///
    /// Pure and drawn only, as the office's day is (OfficeDay): each visit is planned from a hash of the site, the day and
    /// what it is for, and where the visitor is at a moment is read from the sim clock. Nothing here is saved or touches
    /// the simulation. An interview is planned only inside its vacancy's life and while the interviewer is at their desk
    /// all through it, so neither vanishes in the middle. Units: metres, sim seconds.
    /// </summary>
    public static class OfficeVisitors
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MIN;
        const double E = 0, S = Math.PI / 2, W = Math.PI, N = -Math.PI / 2;

        /// <summary>A visit's legs: walking a route, or staying at its end for a while (facing, seated, at a table).</summary>
        sealed class Leg
        {
            public List<Vec2> route;
            public double length;
            public double stay;
            public double face;
            public bool seated, atTable;
            public string doing;
        }

        sealed class Visit
        {
            public string id;
            public VisitorKind kind;
            public double start;
            public readonly List<Leg> legs = new List<Leg>();
            public double End
            {
                get
                {
                    double t = start;
                    foreach (var l in legs) t += l.route != null ? l.length / OfficeDay.WALK : l.stay;
                    return t;
                }
            }
        }

        // ------------------------------------------------------------------------------------------- the places

        /// <summary>In front of the reception counter (the counter faces the door, its visitors' side to the south).</summary>
        public static readonly Vec2 counterSpot = new Vec2(36.6, 20.35);
        /// <summary>The two visitors' chairs by the reception's west wall, facing east, and the way to them.</summary>
        public static readonly Vec2[] receptionChairs = { new Vec2(33.75, 20.1), new Vec2(33.75, 21.0) };
        static readonly Vec2 receptionAisle = new Vec2(34.45, 20.55);
        /// <summary>The HR advisor's visitor chair, across their desk (round 7's people office), and the manager's.</summary>
        public static Vec2 HrChair => new Vec2(OFFICE_DESKS[7].x, OFFICE_DESKS[7].z - 1.55);
        public static Vec2 ManagerChair => new Vec2(OFFICE_DESKS[4].x, OFFICE_DESKS[4].z + 1.5);

        static Vec2 Corridor(double z) => new Vec2(OFFICE_CORRIDOR.x, z);

        /// <summary>From the visitors' parking on the road outside the gate, along the footpaths to just inside the office door.</summary>
        static List<Vec2> FromTheRoad(SiteLayout L)
        {
            var g = Walkways.WalkGraphOf(L);
            var from = g.nodes["roadPark"];
            var o = Walkways.WalkRoute(g, from, false, "officeDoor");
            o.Insert(0, from);
            o.Add(OFFICE_DOOR_IN);
            return Clean(o);
        }

        static List<Vec2> Clean(List<Vec2> r)
        {
            var o = new List<Vec2>();
            foreach (var p in r)
                if (o.Count == 0 || MathUtil.Hypot(o[o.Count - 1].x - p.x, o[o.Count - 1].z - p.z) > 1e-6) o.Add(p);
            return o;
        }

        static List<Vec2> Back(List<Vec2> r)
        {
            var o = new List<Vec2>(r);
            o.Reverse();
            return o;
        }

        static double Length(List<Vec2> r)
        {
            double d = 0;
            for (int i = 1; i < r.Count; i++) d += MathUtil.Hypot(r[i].x - r[i - 1].x, r[i].z - r[i - 1].z);
            return d;
        }

        static void Walk(Visit v, params Vec2[] way)
        {
            var r = Clean(new List<Vec2>(way));
            if (r.Count < 2) return;
            v.legs.Add(new Leg { route = r, length = Length(r), doing = null });
        }

        static void Walk(Visit v, List<Vec2> way) => Walk(v, way.ToArray());

        static void Stay(Visit v, double minutes, double face, string doing, bool seated = false, bool atTable = false) =>
            v.legs.Add(new Leg { stay = minutes * MIN, face = face, seated = seated, atTable = atTable, doing = doing });

        /// <summary>The way from reception's middle to a place up the corridor (into the people office, the manager's office or the meeting room).</summary>
        static Vec2[] UpTheCorridor(Vec2 from, params Vec2[] then)
        {
            var o = new List<Vec2> { from, Corridor(20.4) };
            o.AddRange(then);
            return o.ToArray();
        }

        static Vec2[] ToHrChair() => new[] { Corridor(PEOPLE_AISLE_Z), new Vec2(37.45, PEOPLE_AISLE_Z), new Vec2(37.45, HrChair.z), HrChair };
        static Vec2[] ToManagerChair() => new[] { Corridor(OFFICE_DESKS[4].z), new Vec2(OFFICE_ROOMS.manager.x1 - 0.5, OFFICE_DESKS[4].z), new Vec2(OFFICE_ROOMS.manager.x1 - 0.5, ManagerChair.z), ManagerChair };

        static Vec2[] ToMeeting(Vec2 spot)
        {
            var d = OfficeDay.PLACES.meetingDoor;
            return new[] { Corridor(d.z), d, new Vec2(d.x, OfficeDay.PLACES.meetingRoundZ), new Vec2(spot.x, OfficeDay.PLACES.meetingRoundZ), spot };
        }

        // ------------------------------------------------------------------------------------------- the plan

        static double Hash(string site, int day, string what, int k = 0)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char ch in site ?? "") h = (h ^ ch) * 16777619;
                h = (h ^ (uint)day) * 16777619;
                foreach (char ch in what) h = (h ^ ch) * 16777619;
                h = (h ^ (uint)k) * 16777619;
                h ^= h >> 15;
                h *= 2246822519;
                h ^= h >> 13;
                return (h & 0xffffff) / (double)0x1000000;
            }
        }

        static double Clock(int day, double hour) => WarningSystem.TimeAt(day, hour);

        /// <summary>Who interviews a candidate: the HR advisor in, or the operations manager; null with neither (or the office short of both floors).</summary>
        public static StaffMember Interviewer(GameState s)
        {
            if (s.upgrades.Get(UpgradeId.siteOffice) < Office.PEOPLE_OFFICE_LEVEL) return null;
            StaffMember hr = null, manager = null;
            foreach (var m in OfficeDay.InToday(s))
            {
                if (!(m.post is PostOffice po)) continue;
                var desk = OfficeDeskAt(po.slot);
                if (m.role == StaffRole.hr && desk.room == DeskRoom.people && hr == null) hr = m;
                if (m.role == StaffRole.manager && desk.room == DeskRoom.manager && manager == null) manager = m;
            }
            return hr ?? manager;
        }

        /// <summary>Is the interviewer at their own desk all through [from, to) (sampled each game minute)?</summary>
        static bool AtDesk(GameState s, StaffMember who, double from, double to)
        {
            for (double t = from; t < to; t += MIN)
            {
                var o = OfficeDay.At(s, who, t);
                if (!o.atDesk || o.doing != OfficeDoing.desk) return false;
            }
            return true;
        }

        static Visit Courier(GameState s, SiteLayout L, int day)
        {
            var v = new Visit { id = $"courier:{day}", kind = VisitorKind.courier, start = Clock(day, 9.4) + Hash(s.siteId, day, "courier") * 2.5 * HOUR };
            var road = FromTheRoad(L);
            Walk(v, road);
            Walk(v, OFFICE_DOOR_IN, counterSpot);
            Stay(v, 3, N, "Handing the post and the parcels in at reception");
            Walk(v, counterSpot, OFFICE_DOOR_IN);
            Walk(v, Back(road));
            return v;
        }

        /// <summary>A candidate for a vacancy, interviewed on `day` if the vacancy's life and the interviewer's day leave room; else null.</summary>
        static Visit Candidate(GameState s, SiteLayout L, int day, Vacancy vac, int k, StaffMember interviewer)
        {
            bool office = Office.IsOfficeRole(vac.role);
            // the latest the post can have been opened: the shortest lead time (an operations manager's cut)
            double opened = vac.readyAt - (office ? Business.RECRUIT.officeHours : Business.RECRUIT.floorHours) * (1 - Business.RECRUIT.managerCut) * HOUR;
            double from = Math.Max(opened + 0.5 * HOUR, Clock(day, 8.9)), to = Math.Min(vac.readyAt - HOUR, Clock(day, 13.2));
            var road = FromTheRoad(L);
            double walkIn = (Length(road) + MathUtil.Hypot(receptionChairs[0].x - OFFICE_DOOR_IN.x, receptionChairs[0].z - OFFICE_DOOR_IN.z) + 1) / OfficeDay.WALK;
            const double wait = 6, talk = 25;
            bool hr = interviewer.role == StaffRole.hr;
            var into = hr ? ToHrChair() : ToManagerChair();
            double toChair = (Length(Clean(new List<Vec2>(UpTheCorridor(receptionAisle, into)))) + 1) / OfficeDay.WALK;
            // the interview over by `to`: ten starts spread over the window, from a hashed one round, the first that
            // finds the interviewer at their desk all through it
            double lead = walkIn + wait * MIN + toChair;
            double span = to - from - lead - talk * MIN;
            if (span < 0) return null;
            int first = (int)(Hash(s.siteId, day, $"candidate:{vac.shift}:{vac.role}") * 10);
            for (int tries = 0; tries < 10; tries++)
            {
                int slot = (first + tries) % 10;
                double start = from + span * (slot + 0.5 * Hash(s.siteId, day, $"candidateAt:{vac.shift}:{vac.role}", slot)) / 10;
                double talkFrom = start + lead;
                if (!AtDesk(s, interviewer, talkFrom - 2 * MIN, talkFrom + talk * MIN + MIN)) continue;
                var v = new Visit { id = $"candidate:{day}:{k}", kind = VisitorKind.candidate, start = start };
                string post = $"{Office.RoleWords(Staff.ROLE_LABEL[vac.role])}{(office ? "" : $" on the {Staff.SHIFT_BY_ID[vac.shift].label.ToLowerInvariant()} shift")}";
                Walk(v, road);
                Walk(v, OFFICE_DOOR_IN, receptionAisle, receptionChairs[k % 2]);
                Stay(v, wait, E, $"Waiting at reception for an interview: {post}", true);
                var up = new List<Vec2> { receptionChairs[k % 2] };
                up.AddRange(UpTheCorridor(receptionAisle, into));
                Walk(v, up);
                Stay(v, talk, hr ? S : N, $"At an interview with {interviewer.name.Split(' ')[0]}: {post}", true, true);
                var back = new List<Vec2>(UpTheCorridor(receptionAisle, into));
                back.Reverse();
                back.Add(OFFICE_DOOR_IN);
                Walk(v, back);
                Walk(v, Back(road));
                return v;
            }
            return null;
        }

        static Visit Auditor(GameState s, SiteLayout L, int day, Audit a, int level)
        {
            if (Format.DayOf(a.at) != day) return null;
            var v = new Visit { id = $"auditor:{a.id}", kind = VisitorKind.auditor };
            var road = FromTheRoad(L);
            double walkIn = (Length(road) + 3) / OfficeDay.WALK;
            v.start = a.at - walkIn - 4 * MIN;
            Walk(v, road);
            Walk(v, OFFICE_DOOR_IN, counterSpot);
            Stay(v, 3, N, "Signing in at reception for the audit");
            double hours = (a.until - a.at) / HOUR;
            if (level < 2)
            {
                // a corner of the ground floor: the records on a reception chair
                Walk(v, counterSpot, receptionAisle, receptionChairs[0]);
                Stay(v, hours * 60 - 10, E, "Auditing: reading through the site's records", true);
                Walk(v, receptionChairs[0], receptionAisle, OFFICE_DOOR_IN);
            }
            else
            {
                var chair = OfficeDay.PLACES.chairs[5];
                var stand = OfficeDay.PLACES.standing[2];
                // the morning meeting (08:28 to about 08:45): the auditor sits in on it, standing by the wall
                double meetFrom = Clock(day, 8.5) - 3 * MIN, meetTo = Clock(day, 8.5) + 17 * MIN;
                double here = v.start + walkIn + 7 * MIN;
                Walk(v, UpTheCorridor(counterSpot, ToMeeting(chair)));
                double walkUp = Length(v.legs[v.legs.Count - 1].route) / OfficeDay.WALK;
                here += walkUp;
                double leave = a.until - 6 * MIN;
                if (here < meetTo && leave > meetFrom)
                {
                    if (meetFrom > here) Stay(v, (meetFrom - here) / MIN, W, "Auditing: reading through the site's records", true, true);
                    Walk(v, chair, new Vec2(chair.x, OfficeDay.PLACES.meetingRoundZ), stand);
                    double step = MathUtil.Hypot(stand.x - chair.x, stand.z - chair.z) / OfficeDay.WALK + 0.8;
                    Stay(v, Math.Max(1, (meetTo - Math.Max(here, meetFrom)) / MIN - 2 * step / MIN), N, "Sitting in on the morning meeting");
                    Walk(v, stand, new Vec2(chair.x, OfficeDay.PLACES.meetingRoundZ), chair);
                    here = Math.Max(here, meetTo);
                }
                Stay(v, Math.Max(5, (leave - here) / MIN), W, "Auditing: reading through the site's records and training files", true, true);
                var down = new List<Vec2>(UpTheCorridor(OFFICE_DOOR_IN, ToMeeting(chair)));
                down.Reverse();
                Walk(v, down);
            }
            Walk(v, Back(road));
            return v;
        }

        sealed class PlanCache
        {
            public string key;
            public List<Visit> visits = new List<Visit>();
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameState, PlanCache> cache = new System.Runtime.CompilerServices.ConditionalWeakTable<GameState, PlanCache>();

        /// <summary>What the day's visits depend on, as one string: the day, the office, its team, the vacancies and the audit.</summary>
        static string Key(GameState s, int day)
        {
            var b = new StringBuilder();
            b.Append(s.siteId).Append(':').Append(day).Append(':').Append(s.upgrades.Get(UpgradeId.siteOffice));
            foreach (var m in OfficeDay.InToday(s)) b.Append(',').Append(m.id).Append(m.post is PostOffice po ? po.slot : -1);
            var vac = s.staffing?.vacancies;
            if (vac != null) foreach (var v in vac) b.Append(';').Append(v.role).Append(v.shift).Append(Js.S(JsMath.Round(v.readyAt)));
            var a = AccreditationSystem.AuditAt(s.progress, s.siteId);
            if (a != null) b.Append('|').Append(a.id).Append(Js.S(JsMath.Round(a.at)));
            return b.ToString();
        }

        static List<Visit> Plan(GameState s, int day)
        {
            var c = cache.GetOrCreateValue(s);
            lock (c)
            {
                string key = Key(s, day);
                if (c.key == key) return c.visits;
                c.key = key;
                c.visits = Make(s, day);
                return c.visits;
            }
        }

        static List<Visit> Make(GameState s, int day)
        {
            var o = new List<Visit>();
            int level = s.upgrades.Get(UpgradeId.siteOffice);
            if (level <= 0 || s.tutorial.active) return o;
            var L = Site.GetLayout(s);
            o.Add(Courier(s, L, day));
            var who = Business.On(s) ? Interviewer(s) : null;
            var vac = s.staffing?.vacancies;
            if (who != null && vac != null)
            {
                var sorted = new List<Vacancy>(vac);
                sorted.Sort((x, y) => x.readyAt.CompareTo(y.readyAt));
                double busyUntil = double.NegativeInfinity;
                int k = 0;
                foreach (var v in sorted)
                {
                    if (k >= 2) break;
                    var visit = Candidate(s, L, day, v, k, who);
                    if (visit == null || visit.start < busyUntil) continue;
                    o.Add(visit);
                    busyUntil = visit.End;
                    k++;
                }
            }
            var a = AccreditationSystem.AuditAt(s.progress, s.siteId);
            if (a != null)
            {
                var visit = Auditor(s, L, day, a, level);
                if (visit != null) o.Add(visit);
            }
            return o;
        }

        // ------------------------------------------------------------------------------------------- the moment

        /// <summary>The visitors on site at `now`, each where they are and what they are doing.</summary>
        public static List<VisitorMoment> At(GameState s, double now)
        {
            var o = new List<VisitorMoment>();
            if (s?.upgrades == null || s.upgrades.Get(UpgradeId.siteOffice) <= 0) return o;
            foreach (var v in Plan(s, Format.DayOf(now)))
            {
                if (now < v.start || now >= v.End) continue;
                double t = v.start, walked = 0;
                Vec2 last = v.legs.Count > 0 && v.legs[0].route != null ? v.legs[0].route[0] : new Vec2(0, 0);
                double face = 0;
                foreach (var l in v.legs)
                {
                    if (l.route != null)
                    {
                        double dur = l.length / OfficeDay.WALK;
                        if (now < t + dur)
                        {
                            var m = Along(l.route, (now - t) * OfficeDay.WALK);
                            m.id = v.id;
                            m.kind = v.kind;
                            m.stride = walked + (now - t) * OfficeDay.WALK;
                            m.walking = true;
                            m.inside = InOfficeBlock(new Vec2(m.x, m.z));
                            m.doing = v.kind == VisitorKind.courier ? "A courier with the post" : v.kind == VisitorKind.candidate ? "A candidate for an interview" : "The auditor";
                            o.Add(m);
                            break;
                        }
                        t += dur;
                        walked += l.length;
                        last = l.route[l.route.Count - 1];
                        var p = l.route[l.route.Count - 2];
                        face = Math.Atan2(last.z - p.z, last.x - p.x);
                    }
                    else
                    {
                        if (now < t + l.stay)
                        {
                            o.Add(new VisitorMoment
                            {
                                id = v.id, kind = v.kind, x = last.x, z = last.z, heading = l.face, seated = l.seated, atTable = l.atTable,
                                inside = InOfficeBlock(last), stride = walked, doing = l.doing,
                            });
                            break;
                        }
                        t += l.stay;
                        face = l.face;
                    }
                }
            }
            return o;
        }

        static VisitorMoment Along(List<Vec2> r, double d)
        {
            double run = 0;
            for (int i = 1; i < r.Count; i++)
            {
                double seg = MathUtil.Hypot(r[i].x - r[i - 1].x, r[i].z - r[i - 1].z);
                if (seg <= 1e-9) continue;
                if (d <= run + seg || i == r.Count - 1)
                {
                    double k = Math.Max(0, Math.Min(1, (d - run) / seg));
                    return new VisitorMoment
                    {
                        x = r[i - 1].x + (r[i].x - r[i - 1].x) * k,
                        z = r[i - 1].z + (r[i].z - r[i - 1].z) * k,
                        heading = Math.Atan2(r[i].z - r[i - 1].z, r[i].x - r[i - 1].x),
                    };
                }
                run += seg;
            }
            var end = r[r.Count - 1];
            return new VisitorMoment { x = end.x, z = end.z };
        }
    }
}
