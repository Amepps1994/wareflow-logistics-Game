using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Layout.OfficeDesks;

namespace WareFlow.Sim.Systems
{
    /// <summary>What someone in the office is up to (OfficeDay): at their own desk, or away from it for a while.</summary>
    public enum OfficeDoing { desk, meeting, coffee, printer, lunch, servers, filing, client, visit, notices, firePoint }

    /// <summary>Where someone in the office is at a moment of their day, and what they are doing there (OfficeDay.At).</summary>
    public struct OfficeMoment
    {
        public OfficeDoing doing;
        public double x, z, heading;
        /// <summary>On the way to the place, or back to their desk (`back`).</summary>
        public bool walking, back;
        /// <summary>Sitting: at their own desk (atDesk), on a meeting room chair or a kitchen stool.</summary>
        public bool seated, atDesk;
        /// <summary>Metres walked on this trip (the gait's phase).</summary>
        public double stride;
        /// <summary>A visit: the colleague they went to see.</summary>
        public string with;
    }

    /// <summary>
    /// The office's day (round 7): the people at the desks of the site office get up from them through the day, as an
    /// office does. The operations manager runs a morning meeting at 08:30 in the meeting room (once the office has one,
    /// from the ground floor up, and with two or more in); everyone goes for a coffee twice in the shift and takes a
    /// half-hour lunch, staggered, in the kitchenette (at their desk while the office is a corner of the ground floor);
    /// the logistics coordinators print delivery notes and the accountants file; the manager walks round to people's desks;
    /// the IT technicians check the servers (once the IT room is fitted); the account managers take a client call in the
    /// meeting room; the HR advisor pins up the rota and the health and safety advisor checks the fire point by the door.
    ///
    /// Pure and drawn only: a person's day is planned from a hash of who they are and the day, laid out so no two of their
    /// errands overlap, and where they are at a moment is read from the sim clock, so it holds when the game is paused,
    /// a save reloads it exactly, and the simulation (where the person is, in its own state, is their desk) never sees
    /// it. The world draws them from it (WorldPeople), a click finds them there (Picking) and their panel says what they
    /// are doing (StaffSystem.StaffActivity). Units: metres, sim seconds.
    /// </summary>
    public static class OfficeDay
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MIN;
        const double E = 0, S = Math.PI / 2, W = Math.PI, N = -Math.PI / 2;

        /// <summary>Walking pace indoors (m per sim second): a little easier than across the yard.</summary>
        public const double WALK = 1.25;

        /// <summary>The places the office goes to, shared with the furniture (WorldOffice) so both agree.</summary>
        public static class PLACES
        {
            /// <summary>The printer by the corridor, north of the meeting room's door (x, z of its middle), and where someone stands at it.</summary>
            public static readonly Vec2 printer = new Vec2(39.6, 9.95);
            public static readonly Vec2 printerSpot = new Vec2(38.95, 9.95);
            /// <summary>Two filing cabinets against the people office's south wall, facing the aisle, and where someone stands at them.</summary>
            public static readonly Vec2 filing = new Vec2(36.55, 13.47);
            public static readonly Vec2 filingSpot = new Vec2(36.55, 14.2);
            /// <summary>The noticeboard on the kitchenette's corridor wall (its middle), and where someone stands to read or pin to it.</summary>
            public static readonly Vec2 notices = new Vec2(40.36, 19.08);
            public static readonly Vec2 noticesSpot = new Vec2(39.75, 19.08);
            /// <summary>The fire point (extinguishers and its sign) on the kitchenette's corridor wall by the entrance, and where someone stands to check it.</summary>
            public static readonly Vec2 firePoint = new Vec2(40.3, 21.3);
            public static readonly Vec2 firePointSpot = new Vec2(39.7, 21.3);
            /// <summary>
            /// The kitchenette: its door off the corridor, two places at the counter (by the kettle and the coffee machine)
            /// and one at the water cooler, the round table's two stools, and the ways past the cooler and the fridge.
            /// </summary>
            public static readonly Vec2 kitchenDoor = new Vec2(40.9, 20.175);
            public static readonly Vec2[] counter = { new Vec2(43.75, 19.3), new Vec2(43.75, 21.1), new Vec2(41.35, 19.2) };
            public static readonly Vec2[] stools = { new Vec2(41.6, 20.2), new Vec2(42.8, 20.2) };
            public static readonly Vec2 pastCooler = new Vec2(41.4, 19.3);
            public static readonly Vec2 pastFridge = new Vec2(41.55, 21.05);
            /// <summary>The aisle north of the desk pods (z), and the one down the west wall beside the pods' west chairs (x).</summary>
            public const double podAisleZ = 14.05;
            public const double podWestX = 33.8;
            /// <summary>The IT room's aisle behind its desk (z), clear of the desk on the way to the chair.</summary>
            public const double itAisleZ = 7.95;
            /// <summary>The meeting room: its door off the corridor, the way round the table's south end, the six chairs (west side first), the place at the whiteboard, and three places to stand along the south wall.</summary>
            public static readonly Vec2 meetingDoor = new Vec2(40.9, 11.3);
            public const double meetingRoundZ = 12.95;
            public static readonly Vec2[] chairs =
            {
                new Vec2(41.775, 10.45), new Vec2(41.775, 11.3), new Vec2(41.775, 12.15),
                new Vec2(43.775, 10.45), new Vec2(43.775, 11.3), new Vec2(43.775, 12.15),
            };
            public static readonly Vec2 whiteboard = new Vec2(44.2, 11.3);
            public static readonly Vec2[] standing = { new Vec2(41.7, 13.0), new Vec2(42.7, 13.0), new Vec2(43.7, 13.0) };
            /// <summary>In front of the IT room's server racks.</summary>
            public static readonly Vec2 servers = new Vec2(41.4, 5.8);
        }

        /// <summary>One errand of the day: when they set off, the way there, how long they stay, and how they stand or sit there.</summary>
        sealed class Errand
        {
            public OfficeDoing doing;
            public double start;
            public double stay;
            public List<Vec2> route;
            public double length;
            public double face;
            public bool seated;
            public string with;
            public double Walk => length / WALK;
            public double End => start + 2 * Walk + stay;
        }

        // ------------------------------------------------------------------------------------------------- the moment

        /// <summary>Where someone in the office is at `now` and what they are doing; at their own desk when they are not at work there, or not away from it.</summary>
        public static OfficeMoment At(GameState s, StaffMember m, double now)
        {
            if (!(m?.post is PostOffice po)) return new OfficeMoment { doing = OfficeDoing.desk, x = m?.x ?? 0, z = m?.z ?? 0, heading = m?.heading ?? 0 };
            var desk = OfficeDeskAt(po.slot);
            var home = new OfficeMoment { doing = OfficeDoing.desk, x = desk.x, z = desk.z, heading = desk.heading, seated = true, atDesk = true };
            if (m.status != StaffStatus.working) return home;
            foreach (var e in Plan(s, m, Format.DayOf(now)))
            {
                double t1 = e.start + e.Walk, t2 = t1 + e.stay, t3 = t2 + e.Walk;
                if (now < e.start || now >= t3) continue;
                if (e.route.Count < 2 && e.doing == OfficeDoing.lunch)
                    return new OfficeMoment { doing = OfficeDoing.lunch, x = desk.x, z = desk.z, heading = desk.heading, seated = true, atDesk = true };
                if (now < t1) return Along(e, (now - e.start) * WALK, false);
                if (now < t2)
                {
                    var spot = e.route[e.route.Count - 1];
                    return new OfficeMoment { doing = e.doing, x = spot.x, z = spot.z, heading = e.face, seated = e.seated, with = e.with };
                }
                return Along(e, (now - t2) * WALK, true);
            }
            return home;
        }

        /// <summary>What they are doing, for their panel; null at their own desk at work (the caller says what the role does there).</summary>
        public static string Doing(GameState s, StaffMember m, double now)
        {
            var o = At(s, m, now);
            if (o.walking && o.back) return "Walking back to their desk";
            string where;
            switch (o.doing)
            {
                case OfficeDoing.meeting: where = "the morning meeting in the meeting room"; break;
                case OfficeDoing.coffee: where = "the kitchenette for a coffee"; break;
                case OfficeDoing.printer: where = "the printer"; break;
                case OfficeDoing.lunch: where = o.atDesk ? null : "the kitchenette for their lunch"; break;
                case OfficeDoing.servers: where = "the server racks in the IT room"; break;
                case OfficeDoing.filing: where = "the filing cabinets"; break;
                case OfficeDoing.client: where = "the meeting room for a client call"; break;
                case OfficeDoing.visit: where = $"{NameOf(s, o.with)}'s desk"; break;
                case OfficeDoing.notices: where = "the noticeboard"; break;
                case OfficeDoing.firePoint: where = "the fire point by the entrance"; break;
                default: where = null; break;
            }
            if (o.doing == OfficeDoing.lunch && o.atDesk) return "Having their lunch at their desk";
            if (where == null) return null;
            if (o.walking) return $"Walking to {where}";
            switch (o.doing)
            {
                case OfficeDoing.meeting: return m.role == StaffRole.manager ? "Running the morning meeting: yesterday's numbers and today's plan" : "In the morning meeting: yesterday's numbers and today's plan";
                case OfficeDoing.coffee: return "Making a coffee in the kitchenette";
                case OfficeDoing.printer: return m.role == StaffRole.logistics ? "At the printer: delivery notes and loading lists" : m.role == StaffRole.accountant ? "At the printer: invoices and credit notes" : "At the printer";
                case OfficeDoing.lunch: return "On their lunch break in the kitchenette";
                case OfficeDoing.servers: return "Checking the servers and the backups in the IT room";
                case OfficeDoing.filing: return "Filing invoices and delivery notes";
                case OfficeDoing.client: return "On a call with a client in the meeting room";
                case OfficeDoing.visit: return m.role == StaffRole.it ? $"Sorting out {NameOf(s, o.with)}'s computer" : $"Talking to {NameOf(s, o.with)} at their desk";
                case OfficeDoing.notices: return "Pinning next week's rota to the noticeboard";
                case OfficeDoing.firePoint: return "Checking the fire extinguishers and the fire exit sign";
            }
            return null;
        }

        static string NameOf(GameState s, string id)
        {
            var o = id != null ? s.staff?[id] : null;
            return o != null ? o.name.Split(' ')[0] : "a colleague";
        }

        static OfficeMoment Along(Errand e, double d, bool back)
        {
            var r = e.route;
            double left = Math.Max(0, Math.Min(e.length, d));
            double pos = back ? e.length - left : left;
            double run = 0;
            for (int i = 1; i < r.Count; i++)
            {
                double seg = MathUtil.Hypot(r[i].x - r[i - 1].x, r[i].z - r[i - 1].z);
                if (seg <= 1e-9) continue;
                if (pos <= run + seg || i == r.Count - 1)
                {
                    double k = Math.Max(0, Math.Min(1, (pos - run) / seg));
                    double x = r[i - 1].x + (r[i].x - r[i - 1].x) * k, z = r[i - 1].z + (r[i].z - r[i - 1].z) * k;
                    double h = back ? Math.Atan2(r[i - 1].z - r[i].z, r[i - 1].x - r[i].x) : Math.Atan2(r[i].z - r[i - 1].z, r[i].x - r[i - 1].x);
                    return new OfficeMoment { doing = e.doing, x = x, z = z, heading = h, walking = true, back = back, stride = left, with = e.with };
                }
                run += seg;
            }
            var end = back ? r[0] : r[r.Count - 1];
            return new OfficeMoment { doing = e.doing, x = end.x, z = end.z, heading = e.face, walking = true, back = back, stride = left, with = e.with };
        }

        // ------------------------------------------------------------------------------------------------- the plan

        /// <summary>The office staff in today (on the roster, not away), in a fixed order (by staff number).</summary>
        public static List<StaffMember> InToday(GameState s)
        {
            var o = new List<StaffMember>();
            foreach (var m in OfficeEffects.OfficeStaff(s))
                if (!WarningSystem.Away(s, m) && !SafetySystem.Injured(s, m)) o.Add(m);
            o.Sort((a, b) => string.CompareOrdinal(a.id, b.id));
            return o;
        }

        /// <summary>A number in [0, 1) from who they are, the day and what it is for: the plan's only "random", so it is the same every time.</summary>
        static double Hash(string id, int day, string what, int k = 0)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char ch in id) h = (h ^ ch) * 16777619;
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

        /// <summary>
        /// The way in from the corridor to a desk's chair, or (`side`) to a place beside it turned to the person in the
        /// chair, round the furniture: the west chairs of the pod by the aisle down the west wall, the IT desk from behind,
        /// the people office along behind its chairs, the manager's office through its glass door.
        /// </summary>
        public static List<Vec2> Leg(OfficeDesk d, bool side, out double face)
        {
            double cx = OFFICE_CORRIDOR.x;
            var chair = new Vec2(d.x, d.z);
            var o = new List<Vec2>();
            Vec2 end;
            switch (d.room)
            {
                case DeskRoom.manager:
                    o.Add(new Vec2(cx, d.z));
                    o.Add(new Vec2(OFFICE_ROOMS.manager.x1 - 0.5, d.z));
                    end = side ? new Vec2(d.x + 0.75, d.z) : chair;
                    break;
                case DeskRoom.it:
                    o.Add(new Vec2(cx, d.z));
                    o.Add(new Vec2(OFFICE_ROOMS.it.x0 + 0.5, d.z));
                    o.Add(new Vec2(OFFICE_ROOMS.it.x0 + 0.5, PLACES.itAisleZ));
                    o.Add(new Vec2(d.x, PLACES.itAisleZ));
                    end = side ? new Vec2(d.x, d.z + 0.75) : chair;
                    break;
                case DeskRoom.people:
                    end = side ? new Vec2(d.x + 0.75, d.z) : chair;
                    o.Add(new Vec2(cx, PEOPLE_AISLE_Z));
                    o.Add(new Vec2(end.x, PEOPLE_AISLE_Z));
                    break;
                default:
                    if (d.x < cx && Math.Cos(d.heading) > 0.5)
                    {
                        // the pod's west chairs: round its north end and down the aisle by the west wall
                        end = side ? new Vec2(d.x, d.z + 0.75) : chair;
                        o.Add(new Vec2(cx, PLACES.podAisleZ));
                        o.Add(new Vec2(PLACES.podWestX, PLACES.podAisleZ));
                        o.Add(new Vec2(PLACES.podWestX, end.z));
                    }
                    else
                    {
                        end = side ? new Vec2(d.x - Math.Sin(d.heading) * 0.75, d.z + Math.Cos(d.heading) * 0.75) : chair;
                        o.Add(new Vec2(cx, end.z));
                    }
                    break;
            }
            o.Add(end);
            face = side ? Face(end, chair) : d.heading;
            return o;
        }

        /// <summary>The way from a desk's chair out to the corridor (Leg, backwards).</summary>
        static List<Vec2> OutOf(OfficeDesk desk)
        {
            var o = Leg(desk, false, out _);
            o.Reverse();
            return o;
        }

        static List<Vec2> Join(List<Vec2> a, params Vec2[] b)
        {
            var o = new List<Vec2>(a);
            foreach (var p in b)
                if (o.Count == 0 || MathUtil.Hypot(o[o.Count - 1].x - p.x, o[o.Count - 1].z - p.z) > 1e-6) o.Add(p);
            return o;
        }

        static double Length(List<Vec2> r)
        {
            double d = 0;
            for (int i = 1; i < r.Count; i++) d += MathUtil.Hypot(r[i].x - r[i - 1].x, r[i].z - r[i - 1].z);
            return d;
        }

        static double Face(Vec2 from, Vec2 to) => Math.Atan2(to.z - from.z, to.x - from.x);

        /// <summary>The meeting room from the corridor: in at its door, round the table's south end to a chair on the far side.</summary>
        static Vec2[] ToMeeting(Vec2 spot)
        {
            var d = PLACES.meetingDoor;
            var corridor = new Vec2(OFFICE_CORRIDOR.x, d.z);
            if (spot.x < 42.5) return new[] { corridor, d, new Vec2(d.x, spot.z), spot };
            return new[] { corridor, d, new Vec2(d.x, PLACES.meetingRoundZ), new Vec2(spot.x, PLACES.meetingRoundZ), spot };
        }

        /// <summary>The kitchenette from the corridor: in at its door, past the water cooler or the fridge to the counter, or to a stool.</summary>
        static Vec2[] ToKitchen(Vec2 spot)
        {
            var d = PLACES.kitchenDoor;
            var corridor = new Vec2(OFFICE_CORRIDOR.x, d.z);
            if (spot == PLACES.stools[0] || spot == PLACES.counter[2]) return new[] { corridor, d, spot };
            if (spot == PLACES.stools[1]) return new[] { corridor, d, PLACES.pastFridge, new Vec2(spot.x, PLACES.pastFridge.z), spot };
            return new[] { corridor, d, spot.z < d.z ? PLACES.pastCooler : PLACES.pastFridge, spot };
        }

        static Vec2[] Via(Vec2 spot) => new[] { new Vec2(OFFICE_CORRIDOR.x, spot.z), spot };

        /// <summary>Beside a colleague's chair, turned to them (Leg's side place).</summary>
        static Vec2[] ToDesk(OfficeDesk d, out double face) => Leg(d, true, out face).ToArray();

        /// <summary>
        /// Someone's errands on a day, none overlapping, each from their desk and back: the meeting and lunch first, then
        /// their role's errands, then coffee and the printer, each moved a little later if it would run into one already
        /// planned and left out if that does not help. Office levels: 1 a corner (no meeting room, lunch at the desk), 2
        /// the ground floor, 3 both floors (the IT room's racks).
        /// </summary>
        /// <summary>
        /// The plans made for a site's office today, kept until the day, the office's level or the payroll changes (the world,
        /// the labels and the panel ask for every person every frame). A plan is the same whenever it is made again.
        /// </summary>
        sealed class PlanCache
        {
            public object members;
            public int day = -1, level = -1;
            public List<StaffMember> team;
            public readonly Dictionary<string, (int slot, List<Errand> plan)> plans = new Dictionary<string, (int, List<Errand>)>();
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameState, PlanCache> plans = new System.Runtime.CompilerServices.ConditionalWeakTable<GameState, PlanCache>();

        static List<Errand> Plan(GameState s, StaffMember m, int day)
        {
            int level = s.upgrades.Get(UpgradeId.siteOffice);
            if (level <= 0 || !(m.post is PostOffice po)) return new List<Errand>();
            var c = plans.GetOrCreateValue(s);
            lock (c)
            {
                var members = StaffSystem.Members(s);
                if (!ReferenceEquals(c.members, members) || c.day != day || c.level != level)
                {
                    (c.members, c.day, c.level, c.team) = (members, day, level, InToday(s));
                    c.plans.Clear();
                }
                if (c.plans.TryGetValue(m.id, out var hit) && hit.slot == po.slot) return hit.plan;
                var made = Make(s, m, day, level, po, c.team);
                c.plans[m.id] = (po.slot, made);
                return made;
            }
        }

        static List<Errand> Make(GameState s, StaffMember m, int day, int level, PostOffice po, List<StaffMember> team)
        {
            var plan = new List<Errand>();
            var desk = OfficeDeskAt(po.slot);
            var outOf = OutOf(desk);
            int rank = team.FindIndex(o => o.id == m.id);
            if (rank < 0) return plan;
            double first = Clock(day, 6.75), last = Clock(day, 13.8);

            void Add(OfficeDoing doing, double start, double stayMin, Vec2[] way, double face, bool seated = false, string with = null, bool fromDesk = false)
            {
                // (a place in the person's own room is walked to straight from the chair, not by the corridor)
                var route = fromDesk ? Join(new List<Vec2> { new Vec2(desk.x, desk.z) }, way) : Join(outOf, way);
                var e = new Errand { doing = doing, start = start, stay = stayMin * MIN, route = route, length = Length(route), face = face, seated = seated, with = with };
                const double pad = 2 * MIN;
                for (int tries = 0; tries < 2; tries++)
                {
                    Errand clash = null;
                    foreach (var p in plan)
                        if (e.start < p.End + pad && p.start < e.End + pad)
                        {
                            clash = p;
                            break;
                        }
                    if (clash == null) break;
                    if (tries == 1) return;
                    e.start = clash.End + pad;
                }
                if (e.start < first || e.End > last) return;
                plan.Add(e);
            }

            // the morning meeting: from the ground floor up, with two or more in; the manager at the whiteboard, the others round the table
            if (level >= 2 && team.Count >= 2)
            {
                double at = Clock(day, 8.5);
                if (m.role == StaffRole.manager) Add(OfficeDoing.meeting, at - 2 * MIN, 17, ToMeeting(PLACES.whiteboard), W);
                else
                {
                    int seat = 0;
                    foreach (var o in team)
                    {
                        if (o == m) break;
                        if (o.role != StaffRole.manager) seat++;
                    }
                    if (seat < PLACES.chairs.Length)
                    {
                        var c = PLACES.chairs[seat];
                        Add(OfficeDoing.meeting, at - 2 * MIN, 15, ToMeeting(c), c.x < 42.5 ? E : W, true);
                    }
                    else
                    {
                        var p = PLACES.standing[(seat - PLACES.chairs.Length) % PLACES.standing.Length];
                        Add(OfficeDoing.meeting, at - 2 * MIN, 15, ToMeeting(p), N);
                    }
                }
            }
            // lunch: half an hour from 11:00, staggered in fours; the kitchenette's two stools, then the counter
            {
                double at = Clock(day, 11 + (rank % 4) * 25 / 60.0) + Hash(m.id, day, "lunch") * 8 * MIN;
                if (level >= 2)
                {
                    int place = rank / 4;
                    if (place < PLACES.stools.Length)
                    {
                        var st = PLACES.stools[place];
                        Add(OfficeDoing.lunch, at, 30, ToKitchen(st), place == 0 ? E : W, true);
                    }
                    else
                    {
                        var c = PLACES.counter[(rank + place) % PLACES.counter.Length];
                        Add(OfficeDoing.lunch, at, 25, ToKitchen(c), E);
                    }
                }
                else Add(OfficeDoing.lunch, at, 30, new Vec2[0], desk.heading, true, null, true);
            }
            // the role's own errands
            switch (m.role)
            {
                case StaffRole.manager:
                {
                    // round to people's desks twice a shift
                    var others = team.FindAll(o => o != m);
                    for (int k = 0; k < 2 && others.Count > 0; k++)
                    {
                        var who = others[(int)(Hash(m.id, day, "visit", k) * others.Count) % others.Count];
                        if (!(who.post is PostOffice wp)) continue;
                        var way = ToDesk(OfficeDeskAt(wp.slot), out double face);
                        Add(OfficeDoing.visit, Clock(day, k == 0 ? 7.4 : 10.9) + Hash(m.id, day, "visitAt", k) * 35 * MIN, 4, way, face, false, who.id);
                    }
                    break;
                }
                case StaffRole.it:
                    if (level >= 3)
                    {
                        // the racks: from the IT room's own desk straight along behind it, from a pod by the corridor
                        var sv = PLACES.servers;
                        bool own = desk.room == DeskRoom.it;
                        var way = own
                            ? new[] { new Vec2(desk.x, PLACES.itAisleZ), new Vec2(sv.x, PLACES.itAisleZ), sv }
                            : new[] { new Vec2(OFFICE_CORRIDOR.x, OFFICE_DESKS[5].z), new Vec2(OFFICE_ROOMS.it.x0 + 0.5, OFFICE_DESKS[5].z), new Vec2(sv.x, sv.z + 0.5), sv };
                        for (int k = 0; k < 2; k++)
                            Add(OfficeDoing.servers, Clock(day, k == 0 ? 9.2 : 12.2) + Hash(m.id, day, "servers", k) * 30 * MIN, 6, way, N, false, null, own);
                    }
                    {
                        // someone's computer to sort out
                        var others = team.FindAll(o => o != m && o.role != StaffRole.it);
                        if (others.Count > 0)
                        {
                            var who = others[(int)(Hash(m.id, day, "fix") * others.Count) % others.Count];
                            if (who.post is PostOffice wp)
                            {
                                var way = ToDesk(OfficeDeskAt(wp.slot), out double face);
                                Add(OfficeDoing.visit, Clock(day, 10.2) + Hash(m.id, day, "fixAt") * 40 * MIN, 5, way, face, false, who.id);
                            }
                        }
                    }
                    break;
                case StaffRole.accountant:
                    for (int k = 0; k < 2; k++)
                        Add(OfficeDoing.filing, Clock(day, k == 0 ? 7.7 : 12.4) + Hash(m.id, day, "filing", k) * 40 * MIN, 3, Via(PLACES.filingSpot), N);
                    break;
                case StaffRole.sales:
                    if (level >= 2)
                    {
                        var c = PLACES.chairs[4];
                        Add(OfficeDoing.client, Clock(day, 9.6) + Hash(m.id, day, "client") * 3 * HOUR, 15, ToMeeting(c), W, true);
                    }
                    break;
                case StaffRole.hr:
                    Add(OfficeDoing.notices, Clock(day, 7.2) + Hash(m.id, day, "notices") * 60 * MIN, 3, Via(PLACES.noticesSpot), E);
                    {
                        var others = team.FindAll(o => o != m);
                        if (others.Count > 0)
                        {
                            var who = others[(int)(Hash(m.id, day, "hrVisit") * others.Count) % others.Count];
                            if (who.post is PostOffice wp)
                            {
                                var way = ToDesk(OfficeDeskAt(wp.slot), out double face);
                                Add(OfficeDoing.visit, Clock(day, 12.3) + Hash(m.id, day, "hrVisitAt") * 50 * MIN, 4, way, face, false, who.id);
                            }
                        }
                    }
                    break;
                case StaffRole.safety:
                    Add(OfficeDoing.firePoint, Clock(day, 7.0) + Hash(m.id, day, "fire") * 50 * MIN, 3, Via(PLACES.firePointSpot), E);
                    Add(OfficeDoing.notices, Clock(day, 12.5) + Hash(m.id, day, "safetyNotices") * 50 * MIN, 3, Via(PLACES.noticesSpot), E);
                    break;
            }
            // a coffee twice a shift
            for (int k = 0; k < 2; k++)
            {
                var c = PLACES.counter[(rank + k) % PLACES.counter.Length];
                Add(OfficeDoing.coffee, Clock(day, k == 0 ? 7.1 : 9.8) + Hash(m.id, day, "coffee", k) * 50 * MIN, 4, ToKitchen(c), E);
            }
            // the printer: delivery notes for the coordinators, invoices for the accountants
            int prints = m.role == StaffRole.logistics ? 3 : m.role == StaffRole.accountant ? 2 : m.role == StaffRole.manager || m.role == StaffRole.it ? 0 : 1;
            for (int k = 0; k < prints; k++)
                Add(OfficeDoing.printer, Clock(day, 7 + (k + 0.15 + 0.7 * Hash(m.id, day, "print", k)) * 6.5 / prints), 2, Via(PLACES.printerSpot), E);
            plan.Sort((a, b) => a.start.CompareTo(b.start));
            return plan;
        }
    }
}
