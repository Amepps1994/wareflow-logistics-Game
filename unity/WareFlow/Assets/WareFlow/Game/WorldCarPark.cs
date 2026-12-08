using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The staff's cars (world pass 5, November 2026; drawn only, the simulation is untouched). Before this every car in
    /// the car park was the same boxy hatchback in a bay, there from the moment its owner was on site and gone the moment
    /// they left. Now each person drives a car of their own from the road's traffic (TrafficModels: hatchbacks, saloons
    /// and estates, SUVs, the odd van, in the UK's commonest colours), and the cars come and go as people do:
    ///
    /// - In the minute before a crew is called (StaffSystem calls the next crew twelve minutes before its shift), their
    ///   cars come along the road one after another, turn in at the gate (the barrier lifts for each), and park: rows B
    ///   and C reversed in from the aisle between them, row A reversed in from the aisle in front of the office. Each
    ///   person steps out by their car when the simulation brings them on site. The bays are worked out as the
    ///   simulation will give them (the first free bay, in the crew's order); one it gives otherwise is put right then.
    /// - When someone goes home and reaches their car, it pulls out a few seconds later, drives forward out of its bay,
    ///   out through the gate, and away along the road.
    /// - A car parked on the road outside (the car park was full) pulls in to the kerb along the road and pulls away.
    /// - After dark, or in fog, heavy rain or snow, their lamps are on while they drive, the brake lamps as they slow.
    ///
    /// The north car park's rows (the last car park level) have no aisle a car could turn in: their cars appear and go
    /// as before. Everything moves on the simulation's clock (a pause holds it); a game loaded or a jump of time puts
    /// every car where it should be at once. Each car is one renderer (its wheels in its mesh, as the traffic's are).
    /// </summary>
    public sealed partial class WorldView
    {
        enum CarPhase { parked, arriving, leaving }

        /// <summary>One leg of a car's drive: its points (plan x, z) a quarter metre apart, driven forward or in reverse.</summary>
        sealed class CarLeg
        {
            public List<Vector2> pts = new List<Vector2>();
            public List<float> at = new List<float>();
            public bool reverse;
            public float length, duration;
        }

        sealed class StaffCar
        {
            public string id;
            public Transform root;
            /// <summary>A point at the car's middle, turned with it (the model's origin is its front bumper); the site field lays the car's shade there.</summary>
            public Transform centre;
            public MeshFilter filter;
            public TrafficModels.Kind kind;
            public string paint;
            public float length;
            /// <summary>Its bay (>= 0), its spot on the road (-1 - k), or int.MinValue while it has none.</summary>
            public int bay = int.MinValue;
            public CarPhase phase;
            public List<CarLeg> legs;
            /// <summary>When (sim seconds) its drive starts.</summary>
            public double startAt;
            public int lamps = -1;
            public bool seen;
        }

        const float CAR_SPEED = 4.2f, CAR_REVERSE = 1.4f, CAR_ACCEL = 1.6f, CAR_PAUSE = 0.8f, CAR_LEAVE_DELAY = 5f;
        /// <summary>The car park's aisles: between rows B and C, and in front of the office before row A; the lane cars use beside the trucks' inbound lane.</summary>
        const float AISLE_BC = 39.6f, AISLE_A = 26.8f, CAR_LANE_X = 29.6f;
        /// <summary>The furthest east a car's middle goes along an aisle (its nose short of the east fence).</summary>
        const float CAR_PAST_MAX = 43.7f;

        readonly Dictionary<string, StaffCar> staffCars = new Dictionary<string, StaffCar>();
        Transform carRoot;
        string carSite;
        /// <summary>The career the cars belong to: another one on the same site (a game loaded, a new game) starts the car park afresh.</summary>
        GameState carState;
        /// <summary>How far a staff car at the gate lifts the entry barrier (WorldVehicleDetail's arm takes the larger of this and the simulation's).</summary>
        float carBarrier;
        /// <summary>The entry arm's lift for the staff's cars, eased towards carBarrier (0..1).</summary>
        float carArm;
        double carArmAt;

        static readonly TrafficModels.Kind[] STAFF_KINDS = { TrafficModels.Kind.hatch, TrafficModels.Kind.saloon, TrafficModels.Kind.hatch, TrafficModels.Kind.suv, TrafficModels.Kind.saloon, TrafficModels.Kind.hatch, TrafficModels.Kind.suv, TrafficModels.Kind.van };

        /// <summary>Each frame: every car where it should be (in its bay, on its way in, on its way out), as WorldOffice.SyncCars did for the bays alone.</summary>
        void SyncStaffCars(GameState s)
        {
            if (carRoot == null)
            {
                carRoot = new GameObject("Staff cars").transform;
                carRoot.SetParent(transform, false);
            }
            // another site, or another career on this one (keyed by staff id, the last career's cars would otherwise stay
            // and drive away from under the new one's people as it starts): every car where it should be, at once
            if (carSite != s.siteId || carState != s)
            {
                foreach (var c in staffCars.Values) if (c.root != null) Drop(c.root);
                staffCars.Clear();
                carSite = s.siteId;
                carState = s;
            }
            double level = s.upgrades.Get(UpgradeId.carPark);
            double now = s.time;
            foreach (var c in staffCars.Values) c.seen = false;
            // the people on site: their cars parked (or finishing their drive in)
            foreach (var m in s.staff.ValuesInPlace)
            {
                if (m.status == StaffStatus.offsite || m.bay == null) continue;
                if (!staffCars.TryGetValue(m.id, out var c))
                {
                    c = MakeStaffCar(s, m.id);
                    staffCars[m.id] = c;
                }
                c.seen = true;
                if (c.phase == CarPhase.leaving) c.phase = CarPhase.parked;
                if (c.bay != m.bay.Value || c.phase == CarPhase.arriving && now > c.startAt + Total(c.legs) + 0.5)
                {
                    // here before its drive in was done, or in another bay than foreseen: parked where it is
                    c.bay = m.bay.Value;
                    c.phase = CarPhase.parked;
                }
                if (c.phase == CarPhase.arriving && now < c.startAt) c.phase = CarPhase.parked;
            }
            // the next crew's cars on their way in, in the minute before they are called
            ForeseeArrivals(s, level, now);
            // gone home: the car pulls out and drives away; cars whose owner is neither here nor coming go
            List<string> gone = null;
            foreach (var c in staffCars.Values)
            {
                if (c.seen) continue;
                if (c.phase == CarPhase.parked && c.bay != int.MinValue)
                {
                    var legs = LeaveLegs(level, c);
                    if (legs != null)
                    {
                        c.phase = CarPhase.leaving;
                        c.legs = legs;
                        c.startAt = now + CAR_LEAVE_DELAY;
                    }
                    else (gone ??= new List<string>()).Add(c.id);
                }
                else if (c.phase == CarPhase.leaving && now > c.startAt + Total(c.legs)) (gone ??= new List<string>()).Add(c.id);
                else if (c.phase == CarPhase.arriving && !c.seen && now > c.startAt + Total(c.legs) + 30) (gone ??= new List<string>()).Add(c.id);
                // (an arriving car is "seen" by ForeseeArrivals)
            }
            if (gone != null)
                foreach (var id in gone)
                {
                    if (staffCars[id].root != null) Drop(staffCars[id].root);
                    staffCars.Remove(id);
                }
            // put each where it is now
            carBarrier = 0;
            bool lit = TrafficLampsOn;
            foreach (var c in staffCars.Values) PlaceStaffCar(c, level, now, lit);
            // the barrier eases up for a car and down after it, on the simulation's clock
            float dts = (float)Math.Max(0, Math.Min(0.5, now - carArmAt));
            carArmAt = now;
            carArm = Mathf.MoveTowards(carArm, carBarrier, dts * 0.9f);
        }

        /// <summary>
        /// The crew due next, foreseen as StaffSystem will call them (their shift, off the roster, injured or away), their
        /// bays as ParkCar will give them (the first free one, in the crew's order, with everyone on site still parked), and
        /// their cars set off so that each is parked a little before the crew is called.
        /// </summary>
        void ForeseeArrivals(GameState s, double level, double now)
        {
            var next = Sim.Config.Staff.NextShiftChange(now);
            double call = next.at - Sim.Config.Staff.STAFF.callLeadMinutes * Sim.Config.Balance.SIM_SECONDS_PER_GAME_MINUTE;
            if (now < call - 110 || now >= call) return;
            var bays = CarPark.CarParkBays(level);
            var taken = new HashSet<int>();
            var road = new HashSet<int>();
            foreach (var m in s.staff.ValuesInPlace)
            {
                if (m.status == StaffStatus.offsite || m.bay == null) continue;
                if (m.bay.Value >= 0) taken.Add(m.bay.Value);
                else road.Add(-1 - m.bay.Value);
            }
            int order = 0;
            foreach (var m in StaffSystem.Members(s))
            {
                if (m.status != StaffStatus.offsite || m.shift != next.shift || m.dismissed) continue;
                if ((m.injuredUntil ?? -1) > call || (m.offUntil ?? -1) > call) continue;
                int bay = int.MinValue;
                foreach (var b in bays) if (!taken.Contains(b.id)) { bay = b.id; break; }
                if (bay != int.MinValue) taken.Add(bay);
                else
                {
                    int k = 0;
                    while (road.Contains(k)) k++;
                    road.Add(k);
                    bay = -1 - k;
                }
                int slot = order++;
                if (staffCars.TryGetValue(m.id, out var c))
                {
                    c.seen = true;
                    continue;
                }
                var legs = ArriveLegs(level, bay);
                if (legs == null) continue;
                c = MakeStaffCar(s, m.id);
                c.seen = true;
                c.bay = bay;
                c.legs = legs;
                c.phase = CarPhase.arriving;
                // one after another, six seconds apart, the last parked ten seconds before the call
                c.startAt = call - 10 - Total(legs) - (40 - Math.Min(40, slot * 6));
                if (c.startAt < now - 2) c.startAt = now - Math.Min(2, Total(legs));
                staffCars[m.id] = c;
            }
        }

        StaffCar MakeStaffCar(GameState s, string id)
        {
            int n = NumberOf(id);
            uint h = People.PersonHash(s.seed ^ 0x7c4a3d, n);
            var c = new StaffCar { id = id, kind = STAFF_KINDS[h % (uint)STAFF_KINDS.Length], paint = TrafficModels.CAR_PAINT[(h >> 8) % (uint)TrafficModels.CAR_PAINT.Length] };
            c.length = TrafficModels.Length(c.kind);
            c.root = new GameObject($"Car {id}").transform;
            c.root.SetParent(carRoot, false);
            c.centre = new GameObject("centre").transform;
            c.centre.SetParent(c.root, false);
            c.centre.localPosition = new Vector3(-c.length / 2, 0, 0);
            var body = new GameObject("body");
            body.transform.SetParent(c.root, false);
            c.filter = body.AddComponent<MeshFilter>();
            var r = body.AddComponent<MeshRenderer>();
            // the body, the inside and driver, the glass (TrafficModels' three submeshes; real-world pass 8)
            r.sharedMaterials = TrafficMaterials();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            return c;
        }

        static float Total(List<CarLeg> legs)
        {
            if (legs == null) return 0;
            float t = 0;
            foreach (var l in legs) t += l.duration + CAR_PAUSE;
            return t;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The drives

        /// <summary>Where a car stands in its bay or road spot (plan centre) and which way it faces; false for no such bay.</summary>
        static bool BayPose(double level, int bay, out Vector2 at, out float heading, out BayRow row)
        {
            row = BayRow.A;
            if (bay >= 0)
            {
                var b = CarPark.BayAt(level, bay);
                if (b == null) { at = default; heading = 0; return false; }
                at = new Vector2((float)b.x, (float)b.z);
                heading = (float)b.heading;
                row = b.row;
                return true;
            }
            var sp = CarPark.RoadSpotAt(-1 - bay);
            at = new Vector2((float)sp.x, (float)sp.z);
            heading = (float)sp.heading;
            row = BayRow.N1;
            return true;
        }

        /// <summary>Points along a path through `way`, its corners rounded (a quadratic curve within `r` of each), a quarter metre apart.</summary>
        static CarLeg Leg(bool reverse, float r, params Vector2[] way)
        {
            var leg = new CarLeg { reverse = reverse };
            var raw = new List<Vector2> { way[0] };
            for (int i = 1; i < way.Length - 1; i++)
            {
                var a = way[i - 1];
                var b = way[i];
                var c = way[i + 1];
                float ra = Mathf.Min(r, (b - a).magnitude / 2), rc = Mathf.Min(r, (c - b).magnitude / 2);
                var p = b + (a - b).normalized * ra;
                var q = b + (c - b).normalized * rc;
                for (int k = 0; k <= 8; k++)
                {
                    float t = k / 8f;
                    raw.Add((1 - t) * (1 - t) * p + 2 * (1 - t) * t * b + t * t * q);
                }
            }
            raw.Add(way[way.Length - 1]);
            // resampled every quarter metre
            leg.pts.Add(raw[0]);
            leg.at.Add(0);
            float carry = 0;
            for (int i = 1; i < raw.Count; i++)
            {
                var a = raw[i - 1];
                var b = raw[i];
                float d = (b - a).magnitude;
                if (d < 1e-4f) continue;
                carry += d;
                leg.length += d;
                if (carry >= 0.25f || i == raw.Count - 1)
                {
                    leg.pts.Add(b);
                    leg.at.Add(leg.length);
                    carry = 0;
                }
            }
            float v = reverse ? CAR_REVERSE : CAR_SPEED;
            // a trapezoid: up to speed, along, down to a stop
            leg.duration = leg.length > v * v / CAR_ACCEL ? leg.length / v + v / CAR_ACCEL : 2 * Mathf.Sqrt(leg.length / CAR_ACCEL);
            return leg;
        }

        /// <summary>How far along a leg (m) a car is `t` seconds into it (accelerating, cruising, braking).</summary>
        static float DistanceAt(CarLeg leg, float t, out float speed)
        {
            float v = leg.reverse ? CAR_REVERSE : CAR_SPEED, a = CAR_ACCEL, L = leg.length;
            float ta = v / a;
            if (L <= v * ta)
            {
                // never at full speed: up for half the time, down for the other
                float th = leg.duration / 2;
                if (t <= th) { speed = a * t; return 0.5f * a * t * t; }
                float u = Mathf.Min(t, leg.duration) - th;
                speed = Mathf.Max(0, a * th - a * u);
                return Mathf.Min(L, 0.5f * a * th * th + a * th * u - 0.5f * a * u * u);
            }
            if (t <= ta) { speed = a * t; return 0.5f * a * t * t; }
            float cruise = L / v - ta;
            if (t <= ta + cruise) { speed = v; return 0.5f * a * ta * ta + v * (t - ta); }
            float w = Mathf.Min(t, leg.duration) - ta - cruise;
            speed = Mathf.Max(0, v - a * w);
            return Mathf.Min(L, 0.5f * a * ta * ta + v * cruise + v * w - 0.5f * a * w * w);
        }

        static Vector2 CarPointAt(CarLeg leg, float d, out Vector2 dir)
        {
            int i = 1;
            while (i < leg.at.Count - 1 && leg.at[i] < d) i++;
            float a0 = leg.at[i - 1], a1 = leg.at[i];
            float k = a1 > a0 ? Mathf.Clamp01((d - a0) / (a1 - a0)) : 0;
            dir = (leg.pts[i] - leg.pts[i - 1]).normalized;
            return Vector2.Lerp(leg.pts[i - 1], leg.pts[i], k);
        }

        /// <summary>
        /// The drive in to a bay: along the road's near lane from the east, a right turn in at the gate, up beside the trucks'
        /// lane to the row's aisle, along it past the bay, and back into the bay (rows A to C); along the kerb to a road
        /// spot. Null for the north car park's rows (no aisle to turn in).
        /// </summary>
        static List<CarLeg> ArriveLegs(double level, int bay)
        {
            if (!BayPose(level, bay, out var at, out float h, out var row)) return null;
            float roadZ = (float)LANES.road.west;
            if (bay < 0)
                return new List<CarLeg> { Leg(false, 3, new Vector2(110, roadZ), new Vector2(at.x + 9, roadZ), new Vector2(at.x + 3, at.y), new Vector2(at.x, at.y)) };
            if (row == BayRow.N1 || row == BayRow.N2) return null;
            float aisle = row == BayRow.A ? AISLE_A : AISLE_BC;
            // room to drive past the bay and back in short of the east fence (the east end's bays: none, they appear)
            float past = Mathf.Min(at.x + 4.6f, CAR_PAST_MAX);
            if (past < at.x + 2.6f) return null;
            var turnIn = new Vector2(CAR_LANE_X, roadZ - 0.5f);
            var legs = new List<CarLeg>
            {
                Leg(false, 3.5f, new Vector2(110, roadZ), new Vector2(CAR_LANE_X + 4, roadZ), turnIn, new Vector2(CAR_LANE_X, aisle), new Vector2(past, aisle)),
                // back into the bay: a curve from the aisle round into the bay's line
                Leg(true, 2.2f, new Vector2(past, aisle), new Vector2(at.x, aisle), new Vector2(at.x, at.y)),
            };
            return legs;
        }

        /// <summary>The drive out from a bay: forward out of it to the west along its aisle, down beside the trucks' lane, out at the gate and away west along the road.</summary>
        static List<CarLeg> LeaveLegs(double level, StaffCar c)
        {
            if (!BayPose(level, c.bay, out var at, out float h, out var row)) return null;
            float roadZ = (float)LANES.road.west;
            var dir = new Vector2(Mathf.Cos(h), Mathf.Sin(h));
            if (c.bay < 0)
                return new List<CarLeg> { Leg(false, 3, new Vector2(at.x, at.y), new Vector2(at.x - 4, roadZ), new Vector2(-110, roadZ)) };
            if (row == BayRow.N1 || row == BayRow.N2) return null;
            float aisle = row == BayRow.A ? AISLE_A : AISLE_BC;
            return new List<CarLeg>
            {
                Leg(false, 3.0f, new Vector2(at.x, at.y), new Vector2(at.x, aisle), new Vector2(CAR_LANE_X, aisle), new Vector2(CAR_LANE_X, roadZ - 0.5f), new Vector2(CAR_LANE_X - 6, roadZ), new Vector2(-110, roadZ)),
            };
        }

        /// <summary>A car where it is now: in its bay, or along its drive (its lamps on after dark, braking as it slows).</summary>
        void PlaceStaffCar(StaffCar c, double level, double now, bool lit)
        {
            Vector2 centre;
            float heading;
            int lamps = 0;
            bool show = true;
            if (c.phase == CarPhase.parked || c.legs == null || now < c.startAt)
            {
                if (c.phase == CarPhase.arriving && now < c.startAt) show = false;
                if (!BayPose(level, c.bay, out centre, out heading, out _)) show = false;
                if (c.phase == CarPhase.leaving && now < c.startAt && lit) lamps = 1;
                // parked, nobody sits in it (TrafficModels: no driver); about to leave, its driver is in
                if (c.phase != CarPhase.leaving) lamps |= TrafficModels.EMPTY;
            }
            else
            {
                float t = (float)(now - c.startAt);
                int i = 0;
                while (i < c.legs.Count - 1 && t > c.legs[i].duration + CAR_PAUSE)
                {
                    t -= c.legs[i].duration + CAR_PAUSE;
                    i++;
                }
                var leg = c.legs[i];
                float d = DistanceAt(leg, Mathf.Min(t, leg.duration), out float v);
                centre = CarPointAt(leg, d, out var dir);
                if (leg.reverse) dir = -dir;
                heading = Mathf.Atan2(dir.y, dir.x);
                bool braking = t > leg.duration * 0.6f && t < leg.duration + CAR_PAUSE;
                lamps = (lit ? 1 : 0) | (braking ? 2 : 0);
                if (c.phase == CarPhase.leaving && i == c.legs.Count - 1 && d >= leg.length - 0.5f) show = false;
                // the entry barrier lifts for a car beside it
                if (Mathf.Abs(centre.x - CAR_LANE_X) < 3 && Mathf.Abs(centre.y - (float)LANES.gateZ) < 7) carBarrier = 1;
            }
            if (c.root.gameObject.activeSelf != show) c.root.gameObject.SetActive(show);
            if (!show) return;
            if (lamps != c.lamps)
            {
                c.lamps = lamps;
                c.filter.sharedMesh = TrafficModels.Get(c.kind, c.paint, lamps);
            }
            // the model's origin is its front bumper's middle on the ground, built facing +x
            var front = centre + new Vector2(Mathf.Cos(heading), Mathf.Sin(heading)) * (c.length / 2);
            c.root.localPosition = W(front.x, 0.02, front.y);
            c.root.localRotation = Quaternion.Euler(0, heading * Mathf.Rad2Deg, 0);
        }
    }
}
