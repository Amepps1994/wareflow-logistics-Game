using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The traffic going by outside the fence (world pass, November 2026; drawn only, nothing in the simulation): on the
    /// public road in front of the site, cars, vans, lorries and buses each way, as many as an industrial estate's road
    /// carries at that hour (a British weekday's curve: quiet in the small hours, busiest at the morning and evening rush;
    /// about three cars in four, one vehicle in six a van, a few lorries, a bus each way every twenty minutes by day), and
    /// on the Regional site's interstate three lanes each way at motorway speed. Each vehicle keeps its lane and follows the
    /// one ahead (the intelligent driver model: it closes up, slows and stops smoothly); on the public road it also gives
    /// way to the game's own trucks, following one that is ahead of it in its lane, waiting while one turns across it into
    /// the gate, and holding back from the gate's mouth while one pulls out. Buses pull in to the kerb at their stops for
    /// a quarter of a minute and the traffic passes them. After dark the head and tail lamps are on and the headlamps
    /// light the road; braking, the brake lamps. Everything moves in game time: a pause holds it, a faster game hurries
    /// it. When the game jumps on (a load, a fast-forward) the road is filled afresh.
    /// </summary>
    public sealed partial class WorldView
    {
        sealed class TrafficLane
        {
            /// <summary>The lane's middle (plan z), the way it runs (+1 east, -1 west) and where vehicles come on and go off.</summary>
            public float z;
            public int dir;
            public float enter, exit;
            /// <summary>The traffic's usual speed (m/s) and whether it is the public road (where the game's trucks drive) or the interstate.</summary>
            public float speed;
            public bool road;
            /// <summary>Vehicles an hour at the busiest (the rush hour); the hour's share comes from the day's curve.</summary>
            public float peakFlow;
            /// <summary>The bus stop on this lane's kerb (plan x), NaN for none; the kerb's side of the lane (-1 north, 1 south).</summary>
            public float busStop = float.NaN;
            public int kerbSide;
            public double nextSpawn;
            public double nextBus;
        }

        sealed class TrafficVehicle
        {
            public TrafficModels.Kind kind;
            public string paint;
            public TrafficLane lane;
            /// <summary>Its front bumper along the lane (plan x), its speed (m/s), the speed it likes and its length.</summary>
            public float x, v, v0, len, width;
            public float accel;
            /// <summary>How far it has pulled in to the kerb (0..1, buses at their stop).</summary>
            public float pulled;
            /// <summary>How far it is out in the other lane (0..1) passing a standing truck, whether it is passing one, and the truck's far end (plan x).</summary>
            public float over;
            public bool overtaking;
            public float passBeyond;
            /// <summary>Where it stood last frame (plan x and its sideways shift) and the way it faced, for its heading through a lane change.</summary>
            public float lastX = float.NaN, lastLat, heading;
            /// <summary>Game time a bus at its stop sets off again (NaN: not stopped yet); whether it has served this stop.</summary>
            public double dwellUntil = double.NaN;
            public bool served;
            public Transform root, beam;
            public MeshFilter filter;
            public int lamps = -1;
            /// <summary>Seconds the brake lamps stay on after braking (so they do not flicker).</summary>
            public float brakeHold;
            public int id;
        }

        readonly List<TrafficLane> trafficLanes = new List<TrafficLane>();
        readonly List<TrafficVehicle> traffic = new List<TrafficVehicle>();
        readonly Stack<Transform> trafficPool = new Stack<Transform>();
        Transform trafficRoot;
        double trafficClock = double.NaN;
        System.Random trafficRng;
        int trafficIds;
        static Mesh carBeam, lorryBeam;

        /// <summary>The road's busiest hour's flow each way (vehicles an hour): an industrial estate's distributor road.</summary>
        const float ROAD_PEAK = 760;
        /// <summary>The share of the busiest hour's flow at each hour of a weekday (DfT's typical weekday profile for urban roads, smoothed).</summary>
        static readonly float[] HOUR_SHARE =
        {
            0.08f, 0.05f, 0.04f, 0.04f, 0.07f, 0.18f, 0.45f, 0.88f, 1.0f, 0.74f, 0.62f, 0.64f,
            0.68f, 0.66f, 0.66f, 0.75f, 0.92f, 1.0f, 0.8f, 0.58f, 0.43f, 0.34f, 0.26f, 0.15f,
        };
        /// <summary>
        /// The bus each way: every this many sim seconds (four minutes at normal speed; 40 minutes on the game's clock,
        /// which runs ten times faster) from 06:00 to 23:30, half as often early and late.
        /// </summary>
        const double BUS_EVERY = 240;

        /// <summary>The lanes of this site's roads (the public road, and the interstate on the Regional site).</summary>
        void BuildTraffic(SiteLayout L, GameState s)
        {
            foreach (var v in traffic) if (v.root != null) Destroy(v.root.gameObject);
            traffic.Clear();
            trafficPool.Clear();
            if (trafficRoot != null) Destroy(trafficRoot.gameObject);
            trafficRoot = new GameObject("Road traffic").transform;
            trafficRoot.SetParent(transform, false);
            trafficLanes.Clear();
            var road = LANES.road;
            // the public road: westbound on the site's side (north lane), eastbound on the far side (right-hand traffic)
            trafficLanes.Add(new TrafficLane { z = (float)road.west, dir = -1, enter = 290, exit = -290, speed = 13.4f, road = true, peakFlow = ROAD_PEAK, busStop = BUS_STOPS[0].x, kerbSide = -1 });
            trafficLanes.Add(new TrafficLane { z = (float)road.east, dir = 1, enter = -290, exit = 290, speed = 13.4f, road = true, peakFlow = ROAD_PEAK * 0.9f, busStop = BUS_STOPS[1].x, kerbSide = 1 });
            if (Sites.SiteDef(s.siteId).scenery == Scenery.interstate)
            {
                // the interstate's three lanes each way (WorldScenery's HIGHWAY_LANES): the slow lane on the right of each
                // carriageway (the lorries'), the fast lane by the barrier
                float z0 = (float)L.site.z0 - 30;
                float[] speeds = { 25, 30, 33.5f };
                for (int k = 0; k < 3; k++)
                {
                    trafficLanes.Add(new TrafficLane { z = z0 - HIGHWAY_LANES[k], dir = 1, enter = -470, exit = 470, speed = speeds[k], peakFlow = k == 0 ? 520 : k == 1 ? 700 : 460 });
                    trafficLanes.Add(new TrafficLane { z = z0 - HIGHWAY_LANES[5 - k], dir = -1, enter = 470, exit = -470, speed = speeds[k], peakFlow = k == 0 ? 520 : k == 1 ? 700 : 460 });
                }
            }
            trafficRng = new System.Random(s.seed ^ 0x7a11c);
            trafficClock = double.NaN;
        }

        /// <summary>The road's lamps and beams after dark (and in heavy rain, fog or snow, dipped lamps by day too).</summary>
        bool TrafficLampsOn => night > 0.3f || look.fog > 0.5f || look.rain > 0.7f || look.snow > 0.6f;

        void SyncTraffic(GameState s, bool paused)
        {
            if (trafficRoot == null || trafficLanes.Count == 0) return;
            double now = s.time;
            double dt = double.IsNaN(trafficClock) ? 0 : now - trafficClock;
            // a jump (a load, a fast-forward, a new day's skip): the road filled afresh as it would be at this hour
            if (double.IsNaN(trafficClock) || dt < 0 || dt > 30)
            {
                foreach (var v in traffic) Park(v);
                traffic.Clear();
                foreach (var ln in trafficLanes)
                {
                    ln.nextSpawn = now;
                    ln.nextBus = NextBus(now, ln.dir);
                }
                trafficClock = now;
                Prefill(s);
                PlaceTraffic();
                return;
            }
            trafficClock = now;
            if (dt <= 0)
            {
                PlaceTraffic();
                return;
            }
            // in steps of at most a quarter of a second, so a fast game keeps the gaps
            int steps = Math.Max(1, (int)Math.Ceiling(dt / 0.25));
            float h = (float)(dt / steps);
            GatherTruckBlocks(s);
            for (int i = 0; i < steps; i++) StepTraffic(s, now - dt + (i + 1) * h, h);
            PlaceTraffic();
        }

        /// <summary>The road as it would be after a minute and a half at this hour: vehicles spawned and driven on, unseen.</summary>
        void Prefill(GameState s)
        {
            GatherTruckBlocks(s);
            double t0 = s.time - 90;
            foreach (var ln in trafficLanes)
            {
                ln.nextSpawn = t0;
                ln.nextBus = NextBus(t0, ln.dir);
            }
            for (int i = 0; i < 180; i++) StepTraffic(s, t0 + (i + 1) * 0.5, 0.5f, true);
        }

        static double NextBus(double t, int dir)
        {
            double offset = dir > 0 ? 110 : 0;
            return Math.Floor((t - offset) / BUS_EVERY + 1) * BUS_EVERY + offset;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The game's trucks on the road, as stretches of each lane they block

        /// <summary>A stretch of a lane a truck covers (plan x from a to b), and its speed along the lane (m/s, + the lane's way).</summary>
        struct Block
        {
            public float a, b, v;
        }

        readonly List<Block>[] laneBlocks = { new List<Block>(), new List<Block>() };
        /// <summary>A truck in the gate's mouth (between the fence and the road), pulling out or turning in: the traffic holds back from the mouth.</summary>
        bool mouthBusy;

        void GatherTruckBlocks(GameState s)
        {
            laneBlocks[0].Clear();
            laneBlocks[1].Clear();
            mouthBusy = false;
            float spineX = (float)LANES.spine.x, sz1 = (float)SITE.z1, kerbN = (float)(LANES.road.z - LANES.road.half);
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!t.spawned || t.pts.Count < 2 || t.status == TruckStatus.inTransit || t.status == TruckStatus.completed) continue;
                var spec = Sim.Config.Vehicles.TRUCK_SPECS[t.kind];
                // the truck's outline as a chain: its front bumper, the chain's points, its rear
                var p0 = t.pts[0];
                var p1 = t.pts[1];
                double h0 = Math.Atan2(p0.z - p1.z, p0.x - p1.x);
                var pl = t.pts[t.pts.Count - 1];
                var pk = t.pts[t.pts.Count - 2];
                double hl = Math.Atan2(pk.z - pl.z, pk.x - pl.x);
                var front = new Vector2((float)(p0.x + Math.Cos(h0) * spec.frontOverhang), (float)(p0.z + Math.Sin(h0) * spec.frontOverhang));
                var rear = new Vector2((float)(pl.x - Math.Cos(hl) * spec.rearOverhang), (float)(pl.z - Math.Sin(hl) * spec.rearOverhang));
                if (Mathf.Min(front.y, rear.y) > 70 || Mathf.Max(front.y, rear.y) < 40) continue;
                // in the mouth: anywhere between the fence and the road's kerb by the gate
                bool inMouth = false;
                for (int i = -1; i <= t.pts.Count; i++)
                {
                    Vector2 p = i < 0 ? front : i == t.pts.Count ? rear : new Vector2((float)t.pts[i].x, (float)t.pts[i].z);
                    if (p.y > sz1 - 4 && p.y < kerbN + 0.5f && Mathf.Abs(p.x - spineX) < 12) inMouth = true;
                }
                // (pulling out: a truck coming in waits at the barrier inside the fence and blocks only the lanes it is in)
                if (inMouth && t.status == TruckStatus.leaving) mouthBusy = true;
                double sign = t.motion != null && t.motion.reverse ? -1 : 1;
                for (int li = 0; li < 2; li++)
                {
                    var ln = trafficLanes[li];
                    const float HALF = 2.4f;
                    float lo = float.MaxValue, hi = float.MinValue;
                    void Seg(Vector2 a, Vector2 b)
                    {
                        // the part of segment a-b within the lane's band (|z - lane| < HALF)
                        float za = a.y - ln.z, zb = b.y - ln.z;
                        float t0 = 0, t1 = 1;
                        if (Mathf.Abs(zb - za) < 1e-4f)
                        {
                            if (Mathf.Abs(za) > HALF) return;
                        }
                        else
                        {
                            float u0 = (-HALF - za) / (zb - za), u1 = (HALF - za) / (zb - za);
                            t0 = Mathf.Max(0, Mathf.Min(u0, u1));
                            t1 = Mathf.Min(1, Mathf.Max(u0, u1));
                            if (t0 > t1) return;
                        }
                        float xa = a.x + (b.x - a.x) * t0, xb = a.x + (b.x - a.x) * t1;
                        lo = Mathf.Min(lo, Mathf.Min(xa, xb));
                        hi = Mathf.Max(hi, Mathf.Max(xa, xb));
                    }
                    var prev = front;
                    for (int i = 0; i < t.pts.Count; i++)
                    {
                        var p = new Vector2((float)t.pts[i].x, (float)t.pts[i].z);
                        Seg(prev, p);
                        prev = p;
                    }
                    Seg(prev, rear);
                    if (lo > hi) continue;
                    // its speed along the lane (its heading's share of it), never backwards for the traffic's sake
                    float va = (float)(t.speed * sign * Math.Cos(h0) * ln.dir);
                    laneBlocks[li].Add(new Block { a = lo - 0.6f, b = hi + 0.6f, v = Mathf.Max(0, va) });
                }
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Driving

        const float IDM_A = 1.3f, IDM_B = 2.4f, IDM_S0 = 2.4f, IDM_T = 1.2f;

        static float Idm(float v, float v0, float gap, float dv)
        {
            float star = IDM_S0 + Mathf.Max(0, v * IDM_T + v * dv / (2 * Mathf.Sqrt(IDM_A * IDM_B)));
            float free = 1 - Mathf.Pow(Mathf.Max(0, v) / Mathf.Max(0.1f, v0), 4);
            float g = Mathf.Max(0.05f, gap);
            return IDM_A * (free - (star / g) * (star / g));
        }

        void StepTraffic(GameState s, double now, float h, bool unseen = false)
        {
            double hour = Format.HourOf(now);
            int hi = Mathf.Clamp((int)Math.Floor(hour), 0, 23);
            float share = Mathf.Lerp(HOUR_SHARE[hi], HOUR_SHARE[(hi + 1) % 24], (float)(hour - hi));
            float spineX = (float)LANES.spine.x;
            for (int li = 0; li < trafficLanes.Count; li++)
            {
                var ln = trafficLanes[li];
                // a bus when one is due (by day), else the lane's own traffic at this hour's rate
                bool busHours = hour >= 6 && hour < 23.5;
                if (ln.road && now >= ln.nextBus)
                {
                    if (busHours && EntryClear(ln, 16)) Spawn(ln, TrafficModels.Kind.bus);
                    ln.nextBus = NextBus(now, ln.dir) + ((hour < 7 || hour > 20) ? BUS_EVERY : 0);
                }
                // the council's gritter on a freezing night or in snow (WorldWinter)
                if (ln.road && GritterDue(s, li, now, hour) && EntryClear(ln, 16)) Spawn(ln, TrafficModels.Kind.gritter);
                if (now >= ln.nextSpawn)
                {
                    float rate = ln.peakFlow * share / 3600f;
                    if (EntryClear(ln, 12))
                    {
                        Spawn(ln, PickKind(ln));
                        double u = trafficRng.NextDouble();
                        // headways: exponential, but never under two seconds
                        ln.nextSpawn = now + Math.Max(2.0, -Math.Log(1 - u * 0.999) / Math.Max(1e-4, rate));
                    }
                    else ln.nextSpawn = now + 1;
                }
            }
            // each vehicle: the leader it follows (another vehicle, a truck's block, the gate's mouth, its bus stop) and IDM
            for (int i = traffic.Count - 1; i >= 0; i--)
            {
                var v = traffic[i];
                var ln = v.lane;
                int dir = ln.dir;
                float front = v.x;
                float gap = 1e4f, lv = v.v0;
                void Lead(float rearX, float speed)
                {
                    float g = (rearX - front) * dir;
                    if (g >= -0.5f && g < gap)
                    {
                        gap = g;
                        lv = speed;
                    }
                }
                int bi = ReferenceEquals(ln, trafficLanes[0]) ? 0 : trafficLanes.Count > 1 && ReferenceEquals(ln, trafficLanes[1]) ? 1 : -1;
                var other = bi >= 0 ? trafficLanes[1 - bi] : null;
                // out in the other lane (overtaking a truck that stands across its own): it follows only those overtaking
                // ahead of it, and minds the other lane's trucks and its oncoming traffic
                bool across = v.over > 0.5f;
                foreach (var o in traffic)
                {
                    if (o == v) continue;
                    if (o.lane == ln)
                    {
                        // a bus pulled in at its stop is passed; out in the other lane, the queue it is passing is not followed
                        if (o.pulled > 0.6f) continue;
                        if (across != (o.over > 0.5f)) continue;
                        Lead(o.x - dir * o.len, o.v);
                    }
                    else if (other != null && o.lane == other)
                    {
                        // head-on: an oncoming vehicle in the lane it is out in, or one out in its own lane coming at it
                        if (across && o.over < 0.5f) Lead(o.x, 0);
                        else if (!across && o.over > 0.3f) Lead(o.x, 0);
                    }
                }
                float blockGap = 1e4f, blockV = 0, blockFar = 0;
                if (bi >= 0)
                {
                    foreach (var bk in (across ? laneBlocks[1 - bi] : laneBlocks[bi]))
                    {
                        float near = dir > 0 ? bk.a : bk.b;
                        float g = (near - front) * dir;
                        if (!across && g >= -0.5f && g < blockGap)
                        {
                            blockGap = g;
                            blockV = bk.v;
                            blockFar = dir > 0 ? bk.b : bk.a;
                        }
                        Lead(near, across ? 0 : bk.v);
                    }
                    // the gate's mouth while a truck is in it: hold back from it (a stop line 11 m short of the spine)
                    if (mouthBusy)
                    {
                        float stop = spineX - dir * 11;
                        if ((stop - front) * dir > -0.5f) Lead(stop, 0);
                    }
                    // a truck standing across its lane (one waiting at the barrier with its trailer still in the road), with
                    // this vehicle first in the queue behind it: it pulls out round it when the other lane is clear
                    if (!v.overtaking && !mouthBusy && blockV < 0.5f && blockGap < 25 && Mathf.Abs(gap - blockGap) < 0.01f && v.v < 4 && v.kind != TrafficModels.Kind.bus
                        && OtherLaneClear(v, other, 1 - bi, front, blockFar, dir))
                    {
                        v.overtaking = true;
                        v.passBeyond = blockFar;
                    }
                }
                if (v.overtaking)
                {
                    v.over = Mathf.Min(1, v.over + h * 0.9f);
                    // back in once its tail is well clear of what it passed
                    if ((v.x - dir * v.len - v.passBeyond) * dir > 5) v.overtaking = false;
                }
                else if (v.over > 0) v.over = Mathf.Max(0, v.over - h * 0.7f);
                // a bus pulls in at its stop for a while, then out again
                bool bus = v.kind == TrafficModels.Kind.bus;
                if (bus && !float.IsNaN(ln.busStop))
                {
                    // its front stops by the stop's flag, its doors by the shelter
                    float stopAt = ln.busStop + dir * BUS_FLAG_AHEAD;
                    float toStop = (stopAt - front) * dir;
                    if (!v.served)
                    {
                        if (toStop > -1) Lead(stopAt + dir * IDM_S0, 0);
                        v.pulled = Mathf.Clamp01(1 - (toStop - 2) / 28f);
                        if (toStop < 1.2f && v.v < 0.25f)
                        {
                            if (double.IsNaN(v.dwellUntil))
                            {
                                v.dwellUntil = now + 12 + trafficRng.NextDouble() * 10;
                                // the air brakes as it stops, and the doors' hiss as it sets off again (the life layer's sounds)
                                if (!unseen) LifeEvent(LifeSound.airBrake, v.x - dir * v.len / 2, ln.z);
                            }
                            if (now >= v.dwellUntil)
                            {
                                v.served = true;
                                if (!unseen) LifeEvent(LifeSound.parkBrake, v.x - dir * v.len / 2, ln.z);
                            }
                        }
                    }
                    else v.pulled = Mathf.Clamp01(1 - (-toStop) / 22f);
                }
                // (gingerly round a truck: about 18 mph)
                float acc = Idm(v.v, v.over > 0.05f ? Mathf.Min(v.v0, 8) : v.v0, gap, v.v - lv);
                acc = Mathf.Clamp(acc, -7.5f, IDM_A);
                v.accel = acc;
                v.v = Mathf.Max(0, v.v + acc * h);
                v.x += dir * v.v * h;
                // a truck coming up behind it in the lane (the game's trucks never see the traffic): it moves on ahead of the
                // truck; boxed in between two, it is taken off the road (rare: a truck spawning onto it)
                if (bi >= 0 && v.over < 0.5f)
                    foreach (var bk in laneBlocks[bi])
                    {
                        float rear = v.x - dir * v.len;
                        float lo = Mathf.Min(rear, v.x), hiX = Mathf.Max(rear, v.x);
                        if (bk.b < lo - 0.2f || bk.a > hiX + 0.2f) continue;
                        if (bk.v > 0.5f && gap > 6)
                        {
                            float truckFront = dir > 0 ? bk.b : bk.a;
                            v.x = truckFront + dir * (v.len + 1.5f);
                            v.v = Mathf.Max(v.v, bk.v);
                        }
                        else
                        {
                            v.x = ln.exit + dir * 100;
                        }
                    }
                v.brakeHold = acc < -1.2f || (v.v < 0.3f && gap < 12) ? 0.8f : Mathf.Max(0, v.brakeHold - h);
                if ((v.x - ln.exit) * dir > 0)
                {
                    Park(v);
                    traffic.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// Whether a vehicle can pull out into the other lane to pass a standing truck: no truck in that lane where it would
        /// drive, and no oncoming vehicle near enough to meet it before it is back (the pass at about 8 m/s, theirs at speed).
        /// </summary>
        bool OtherLaneClear(TrafficVehicle v, TrafficLane other, int otherIndex, float front, float far, int dir)
        {
            if (other == null) return false;
            float from = front - dir * v.len, to = far + dir * (v.len + 8);
            float lo = Mathf.Min(from, to), hi = Mathf.Max(from, to);
            foreach (var bk in laneBlocks[otherIndex])
                if (bk.b > lo - 2 && bk.a < hi + 2) return false;
            float seconds = (hi - lo) / 6f + 3;
            foreach (var o in traffic)
            {
                if (o.lane != other && !(o.lane == v.lane && o.over > 0.3f && o != v)) continue;
                if (o.lane == v.lane)
                {
                    // someone already out there ahead, still passing: follow them out only when they are well on
                    if ((o.x - front) * dir < 10) return false;
                    continue;
                }
                // oncoming (it drives the other way: -dir): where it will be by the time this pass is done
                float reach = o.x - (-dir) * 0f;
                float soon = o.x + (-dir) * o.v * seconds;
                float a = Mathf.Min(reach, soon) - o.len, b = Mathf.Max(reach, soon) + o.len;
                if (b > lo - 4 && a < hi + 4) return false;
            }
            return true;
        }

        /// <summary>Whether a lane's entry is clear for a new vehicle (nothing within `room` metres of it).</summary>
        bool EntryClear(TrafficLane ln, float room)
        {
            foreach (var o in traffic)
                if (o.lane == ln && Mathf.Abs(o.x - ln.enter) < room + o.len) return false;
            return true;
        }

        TrafficModels.Kind PickKind(TrafficLane ln)
        {
            double r = trafficRng.NextDouble();
            if (!ln.road)
            {
                // the interstate's slow lanes carry the lorries
                bool slow = Mathf.Abs(ln.speed - 25) < 0.1f;
                if (slow && r < 0.45) return r < 0.3 ? TrafficModels.Kind.artic : TrafficModels.Kind.rigid;
                r = trafficRng.NextDouble();
            }
            return r < 0.38 ? TrafficModels.Kind.hatch : r < 0.6 ? TrafficModels.Kind.saloon : r < 0.75 ? TrafficModels.Kind.suv : r < 0.91 ? TrafficModels.Kind.van
                : r < 0.94 ? TrafficModels.Kind.luton : r < 0.97 ? TrafficModels.Kind.rigid : TrafficModels.Kind.artic;
        }

        void Spawn(TrafficLane ln, TrafficModels.Kind kind)
        {
            bool lorry = TrafficModels.Lorry(kind);
            string paint = kind == TrafficModels.Kind.gritter ? "gritter"
                : lorry ? TrafficModels.LorryPaint(kind, TrafficModels.LORRY_ACCENT[trafficRng.Next(TrafficModels.LORRY_ACCENT.Length)], trafficRng.NextDouble())
                : kind == TrafficModels.Kind.bus ? "bus"
                : kind == TrafficModels.Kind.van ? (trafficRng.NextDouble() < 0.6 ? TrafficModels.CAR_PAINT[0] : TrafficModels.CAR_PAINT[trafficRng.Next(TrafficModels.CAR_PAINT.Length)])
                : TrafficModels.CAR_PAINT[trafficRng.Next(TrafficModels.CAR_PAINT.Length)];
            float like = ln.speed * (lorry || kind == TrafficModels.Kind.bus ? (ln.road ? 0.85f : 1) : 0.92f + 0.16f * (float)trafficRng.NextDouble());
            var v = new TrafficVehicle
            {
                kind = kind, paint = paint, lane = ln, x = ln.enter, len = TrafficModels.Length(kind), width = TrafficModels.Width(kind),
                v0 = like, v = like * 0.9f, id = ++trafficIds,
            };
            traffic.Add(v);
        }

        /// <summary>A vehicle off the road: its object back in the pool.</summary>
        void Park(TrafficVehicle v)
        {
            if (v.root == null) return;
            v.root.gameObject.SetActive(false);
            trafficPool.Push(v.root);
            v.root = null;
            v.filter = null;
            v.beam = null;
        }

        void PlaceTraffic()
        {
            bool lampsOn = TrafficLampsOn;
            foreach (var v in traffic)
            {
                if (v.root == null)
                {
                    v.root = trafficPool.Count > 0 ? trafficPool.Pop() : NewTrafficObject();
                    v.root.gameObject.SetActive(true);
                    v.filter = v.root.GetComponent<MeshFilter>();
                    v.beam = v.root.childCount > 0 ? v.root.GetChild(0) : null;
                    v.lamps = -1;
                }
                var ln = v.lane;
                // pulled in to the kerb (a bus at its stop): towards the kerb by the lane's spare width
                float lateral = 0;
                if (v.pulled > 0 && ln.kerbSide != 0)
                {
                    float kerb = (float)(LANES.road.z + ln.kerbSide * LANES.road.half);
                    float want = kerb - ln.kerbSide * (v.width / 2 + 0.25f);
                    lateral = (want - ln.z) * Mathf.SmoothStep(0, 1, v.pulled);
                }
                // out in the other lane, passing a truck
                if (v.over > 0)
                {
                    var other = ReferenceEquals(ln, trafficLanes[0]) ? trafficLanes[1] : trafficLanes[0];
                    lateral += (other.z - ln.z) * Mathf.SmoothStep(0, 1, v.over);
                }
                // facing the way it moves (turned a little through a lane change or pulling in)
                float dx = float.IsNaN(v.lastX) ? 0 : v.x - v.lastX, dl = lateral - v.lastLat;
                float face = ln.dir > 0 ? 0 : Mathf.PI;
                if (Mathf.Abs(dx) > 0.02f) face = Mathf.Atan2(dl, dx);
                if (float.IsNaN(v.lastX)) v.heading = face;
                else if (Mathf.Abs(dx) > 0.02f) v.heading = Mathf.LerpAngle(v.heading * Mathf.Rad2Deg, face * Mathf.Rad2Deg, 0.35f) * Mathf.Deg2Rad;
                v.lastX = v.x;
                v.lastLat = lateral;
                v.root.localPosition = W(v.x, 0.01, ln.z + lateral);
                v.root.localRotation = Quaternion.Euler(0, v.heading * Mathf.Rad2Deg, 0);
                int lamps = (lampsOn ? 1 : 0) | (v.brakeHold > 0 ? 2 : 0);
                if (TrafficModels.Lorry(v.kind)) lamps &= 1;
                // a gritter runs with its lamps on and its beacons flashing (WorldWinter)
                if (v.kind == TrafficModels.Kind.gritter) lamps = 1 | (GritterBeacon(v.id) ? 4 : 0);
                if (lamps != v.lamps)
                {
                    v.lamps = lamps;
                    string paint = v.kind == TrafficModels.Kind.bus ? "bus" : v.paint;
                    v.filter.sharedMesh = TrafficModels.Get(v.kind, paint, lamps);
                    if (v.beam == null)
                    {
                        v.beam = Beam(v.root, CarBeam());
                        v.beam.localPosition = Vector3.zero;
                    }
                    var bm = TrafficModels.Lorry(v.kind) || v.kind == TrafficModels.Kind.bus ? LorryBeamMesh() : CarBeam();
                    var bf = v.beam.GetComponent<MeshFilter>();
                    if (bf.sharedMesh != bm) bf.sharedMesh = bm;
                }
                bool beamOn = (v.lamps & 1) != 0 && night > 0.3f;
                if (v.beam.gameObject.activeSelf != beamOn) v.beam.gameObject.SetActive(beamOn);
            }
        }

        Transform NewTrafficObject()
        {
            var go = new GameObject("Traffic");
            go.transform.SetParent(trafficRoot, false);
            go.AddComponent<MeshFilter>();
            var r = go.AddComponent<MeshRenderer>();
            // the body, the cab's inside and driver, the glass (TrafficModels' three submeshes; real-world pass 8)
            r.sharedMaterials = TrafficMaterials();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            r.receiveShadows = true;
            return go.transform;
        }

        static Mesh CarBeam() => carBeam != null ? carBeam : carBeam = BeamMesh(0.2f, 9, 3.0f, 0.06f);
        static Mesh LorryBeamMesh() => lorryBeam != null ? lorryBeam : lorryBeam = BeamMesh(0.2f, 11, 3.6f, 0.07f);

        /// <summary>The traffic near a point (for the sound): each vehicle's place, way, speed and kind.</summary>
        public int TrafficNear(Vector2 at, float within, List<(Vector2 p, float vx, TrafficModels.Kind kind, int id)> into)
        {
            into.Clear();
            foreach (var v in traffic)
            {
                float mid = v.x - v.lane.dir * v.len / 2;
                var p = new Vector2(mid, v.lane.z);
                if ((p - at).sqrMagnitude > within * within) continue;
                into.Add((p, v.v * v.lane.dir, v.kind, v.id));
            }
            return into.Count;
        }

        /// <summary>How busy the roads are now (0..1 of the rush hour), for the distant road's hum.</summary>
        public float TrafficShare(double time)
        {
            double hour = Format.HourOf(time);
            int hi = Mathf.Clamp((int)Math.Floor(hour), 0, 23);
            return Mathf.Lerp(HOUR_SHARE[hi], HOUR_SHARE[(hi + 1) % 24], (float)(hour - hi));
        }

        /// <summary>The road's traffic now, lane by lane (for checks): each vehicle's kind, front, speed and state, and the trucks' blocks.</summary>
        public string TrafficDebug()
        {
            var sb = new System.Text.StringBuilder();
            for (int li = 0; li < trafficLanes.Count; li++)
            {
                var ln = trafficLanes[li];
                sb.Append($"lane {li} z {ln.z:0.0} dir {ln.dir}: ");
                foreach (var v in traffic)
                    if (v.lane == ln) sb.Append($"{v.kind}@{v.x:0} v{v.v:0.0}{(v.over > 0 ? $" over{v.over:0.0}" : "")}{(v.pulled > 0 ? $" pulled{v.pulled:0.0}" : "")}; ");
                if (li < 2) foreach (var bk in laneBlocks[li]) sb.Append($"[truck {bk.a:0}..{bk.b:0} v{bk.v:0.0}] ");
                sb.Append('\n');
            }
            sb.Append($"mouth busy {mouthBusy}");
            return sb.ToString();
        }

        /// <summary>Whether this site has the interstate (for the sound's motorway roar).</summary>
        public bool HasInterstate => trafficLanes.Count > 2;

        /// <summary>A traffic lane's middle (plan z): 0 and 1 the public road's, 2 on the interstate's; null without it.</summary>
        public float? TrafficLaneZ(int i) => i >= 0 && i < trafficLanes.Count ? trafficLanes[i].z : (float?)null;
    }
}
