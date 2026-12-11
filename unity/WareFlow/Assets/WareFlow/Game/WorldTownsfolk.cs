using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// People outside the fence (world pass, November 2026; drawn only): townsfolk walking along the road's pavements in
    /// their own clothes, more at the rush hours and few at night, and people waiting at the bus stops who get on when a bus
    /// pulls in (and one or two who get off and walk away). On the site's side of the road they wait at the gate's mouth
    /// while one of the game's trucks crosses the pavement. Each is the game's own person (WorldPeople) in a jacket and
    /// trousers of their own, no hard hat or vest. Like the traffic they move in game time.
    /// </summary>
    public sealed partial class WorldView
    {
        sealed class Walker
        {
            public PersonView pv;
            /// <summary>Where they are on the plan, which way they walk along the road (+1 east, -1 west) and their pace (m/s).</summary>
            public float x, z;
            public int dir;
            public float pace;
            public float walked;
            /// <summary>Waiting at a bus stop (its index), or -1; walking to a bus's door to get on.</summary>
            public int stop = -1;
            public bool boarding;
            public Vector2 door;
            /// <summary>Game time they stop waiting for nothing and walk on (a waiter who gives up), or NaN.</summary>
            public double giveUp = double.NaN;
            public bool gone;
            /// <summary>Their umbrella (made the first time it rains on them) and its colour.</summary>
            public Transform umbrella;
            public int brolly;
        }

        static readonly string[] UMBRELLAS = { "#1d2026", "#1d2026", "#2d4f8a", "#a2242b", "#1f5a46", "#5a2a4a" };
        static readonly Dictionary<int, Mesh> umbrellaMeshes = new Dictionary<int, Mesh>();

        /// <summary>An open umbrella held in the right hand (the person's frame: x forward, z to the right), its canopy over their head.</summary>
        static Mesh UmbrellaMesh(int colour)
        {
            if (umbrellaMeshes.TryGetValue(colour, out var m) && m != null) return m;
            var b = new GeoBuilder { surface = Surface.Fabric };
            string c = UMBRELLAS[colour % UMBRELLAS.Length];
            // the canopy: a shallow eight-panelled cone, its ribs' tips a little lower, and the ferrule on top
            b.Cone(0.52f, 0.24f, 8, 0.16f, 2.08f, 0.14f, c, new GeoBuilder.PartOpts { ao = 0.7f, top = 1.05f, gloss = 0.4f });
            b.Cyl(0.52f, 0.5f, 0.04f, 8, 0.16f, 1.95f, 0.14f, P.Shade(c, 0.8));
            b.Cyl(0.012f, 0.012f, 0.12f, 6, 0.16f, 2.26f, 0.14f, "#9aa1aa");
            // the shaft down to the hand, and its hooked handle
            b.Cyl(0.011f, 0.011f, 0.95f, 6, 0.2f, 1.5f, 0.18f, "#2a2e35");
            b.Box(0.08f, 0.03f, 0.03f, 0.23f, 1.02f, 0.18f, "#3a2a20");
            m = b.Build($"umbrella {colour}");
            umbrellaMeshes[colour] = m;
            return m;
        }

        readonly List<Walker> walkers = new List<Walker>();
        Transform townRoot;
        double townClock = double.NaN, nextWalker, nextWaiter;
        System.Random townRng;
        /// <summary>The bus that has been seen dwelling at each stop (its id), so its passengers get on and off once.</summary>
        readonly int[] busAtStop = { 0, 0 };
        readonly List<(Vector2 p, float vx, TrafficModels.Kind kind, int id)> nearBuses = new List<(Vector2, float, TrafficModels.Kind, int)>();

        const int MAX_WALKERS = 9;
        /// <summary>The pavements' walking lines (plan z): each pavement has one each way.</summary>
        static float PavementZ(int side, int dir) => (float)(LANES.road.z + side * (LANES.road.half + 1.2)) + dir * 0.35f * -side;

        static readonly string[] JACKETS = { "#2b2f36", "#3a4a6b", "#6b3a3a", "#4a5a3a", "#8a8f96", "#1f3a5a", "#a07040", "#5a2a4a", "#c8c2b5", "#2f6d6a" };
        static readonly string[] LEGS = { "#2a3550", "#1d2026", "#4a4a4a", "#3a3a30", "#2a3550", "#5a4a3a" };

        // -------------------------------------------------------------------------------------------------------------
        // The world pass's hooks in WorldView

        void BuildWorld4(SiteLayout L, GameState s)
        {
            BuildSiteKit(L, s);
            BuildTraffic(L, s);
            foreach (var w in walkers) if (w.pv != null && w.pv.root != null) Destroy(w.pv.root.gameObject);
            walkers.Clear();
            if (townRoot != null) Destroy(townRoot.gameObject);
            townRoot = new GameObject("Townsfolk").transform;
            townRoot.SetParent(transform, false);
            townRng = new System.Random(s.seed ^ 0x51ab7);
            townClock = double.NaN;
        }

        void SyncWorld4(GameState s, SiteLayout L)
        {
            var runner = GetComponent<GameRunner>();
            bool paused = runner != null && runner.speed == 0;
            long t = BenchSections.Start();
            SyncKit(s, paused);
            BenchSections.Lap(BenchSections.WORLD4_KIT, ref t);
            SyncTraffic(s, paused);
            BenchSections.Lap(BenchSections.WORLD4_TRAFFIC, ref t);
            SyncTownsfolk(s);
            BenchSections.Lap(BenchSections.WORLD4_TOWN, ref t);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The townsfolk

        void SyncTownsfolk(GameState s)
        {
            if (townRoot == null) return;
            double now = s.time;
            double dt = double.IsNaN(townClock) ? 0 : now - townClock;
            if (double.IsNaN(townClock) || dt < 0 || dt > 30)
            {
                // a jump: the street afresh (a few people already about, as many as the hour has)
                foreach (var w in walkers) DropWalker(w);
                walkers.Clear();
                townClock = now;
                float share0 = TrafficShare(now);
                int n = Mathf.RoundToInt(share0 * 5);
                for (int i = 0; i < n; i++) NewWalker(s, (float)(townRng.NextDouble() * 280 - 140));
                for (int st = 0; st < BUS_STOPS.Length; st++)
                    if (share0 > 0.3f && townRng.NextDouble() < 0.6) NewWaiter(s, st);
                nextWalker = now + 5;
                nextWaiter = now + 30;
                PlaceWalkers(s, 0);
                return;
            }
            townClock = now;
            if (dt <= 0)
            {
                PlaceWalkers(s, 0);
                return;
            }
            float share = TrafficShare(now);
            // new walkers coming along the pavements (a person about every half minute at the rush, few at night)
            if (now >= nextWalker)
            {
                if (walkers.Count < MAX_WALKERS && share > 0.06f) NewWalker(s, float.NaN);
                nextWalker = now + 12 + townRng.NextDouble() * 50 / Mathf.Max(0.1f, share);
            }
            // and someone arriving at a bus stop to wait now and then (by day)
            if (now >= nextWaiter)
            {
                double hour = Format.HourOf(now);
                int st = townRng.Next(BUS_STOPS.Length);
                int waiting = 0;
                foreach (var w in walkers) if (w.stop == st && !w.gone) waiting++;
                if (hour >= 6 && hour < 23 && waiting < 3 && walkers.Count < MAX_WALKERS) NewWaiter(s, st);
                nextWaiter = now + 60 + townRng.NextDouble() * 240;
            }
            BusPassengers(s);
            PlaceWalkers(s, (float)dt);
        }

        Walker NewWalker(GameState s, float atX)
        {
            int side = townRng.NextDouble() < 0.5 ? -1 : 1;
            int dir = townRng.NextDouble() < 0.5 ? -1 : 1;
            float x = float.IsNaN(atX) ? -dir * 140 : atX;
            var w = new Walker { x = x, z = PavementZ(side, dir), dir = dir, pace = 1.15f + (float)townRng.NextDouble() * 0.45f };
            w.pv = TownPerson(s);
            walkers.Add(w);
            return w;
        }

        void NewWaiter(GameState s, int stop)
        {
            var (sx, side) = BUS_STOPS[stop];
            float kerb = (float)(LANES.road.z + side * LANES.road.half);
            var w = new Walker { x = sx + ((float)townRng.NextDouble() - 0.5f) * 2.4f, z = kerb + side * (1.4f + (float)townRng.NextDouble() * 0.6f), dir = 0, pace = 1.3f, stop = stop };
            // someone waits about half an hour at most before they walk off
            w.giveUp = s.time + 1500 + townRng.NextDouble() * 900;
            w.pv = TownPerson(s);
            walkers.Add(w);
        }

        /// <summary>
        /// The townsfolk's looks (audit 2.10): a fixed set of outfits, each skin tone in as many. Each passer-by used to draw
        /// jacket, trousers, skin, hair and build afresh, one of 9,600 looks, so nearly every one built two new person meshes
        /// as they stepped out (a 7 to 10 ms frame in the busy-site bench's world4 step) and kept them for the session. With
        /// a set the meshes are built once and shared; nine walkers at most are about at a time, and their height still varies.
        /// </summary>
        const int TOWN_LOOKS = 36;
        static (string jacket, string legs, string skin, string hair, int style)[] townLooks;

        static (string jacket, string legs, string skin, string hair, int style) TownLook(int i)
        {
            if (townLooks == null)
            {
                var r = new System.Random(0x70e5f0);
                townLooks = new (string, string, string, string, int)[TOWN_LOOKS];
                for (int k = 0; k < TOWN_LOOKS; k++)
                    townLooks[k] = (JACKETS[r.Next(JACKETS.Length)], LEGS[r.Next(LEGS.Length)], SKIN_TONES[k % SKIN_TONES.Length], HAIR_COLORS[r.Next(HAIR_COLORS.Length)], r.Next(4));
            }
            return townLooks[i % TOWN_LOOKS];
        }

        PersonView TownPerson(GameState s)
        {
            var (jacket, legs, skin, hair, style) = TownLook(townRng.Next(TOWN_LOOKS));
            float scale = 0.92f + 0.14f * (float)townRng.NextDouble();
            var pv = BuildPerson(townRoot, "Passer-by", "town", jacket, skin, hair, false, style, scale, false, legs);
            Hold(pv.bones[(int)B.scanner], ref pv.scanner, false);
            Hold(pv.bones[(int)B.tablet], ref pv.tablet, false);
            Hold(pv.bones[(int)B.label], ref pv.label, false);
            return pv;
        }

        void DropWalker(Walker w)
        {
            if (w.pv != null && w.pv.root != null) Destroy(w.pv.root.gameObject);
            w.pv = null;
        }

        /// <summary>A bus dwelling at a stop: those waiting walk to its front door and get on; one or two get off and walk away.</summary>
        void BusPassengers(GameState s)
        {
            for (int st = 0; st < BUS_STOPS.Length; st++)
            {
                int dwelling = 0;
                float frontX = 0;
                int laneDir = st == 0 ? -1 : 1;
                foreach (var v in traffic)
                    if (v.kind == TrafficModels.Kind.bus && trafficLanes.Count > st && v.lane == trafficLanes[st] && !v.served && !double.IsNaN(v.dwellUntil) && v.v < 0.3f)
                    {
                        dwelling = v.id;
                        frontX = v.x;
                    }
                if (dwelling == 0) continue;
                var (sx, side) = BUS_STOPS[st];
                float kerb = (float)(LANES.road.z + side * LANES.road.half);
                var door = new Vector2(frontX - laneDir * 1.2f, kerb + side * 0.25f);
                if (busAtStop[st] == dwelling)
                {
                    foreach (var w in walkers) if (w.stop == st && !w.boarding) { w.boarding = true; w.door = door; }
                    continue;
                }
                busAtStop[st] = dwelling;
                foreach (var w in walkers) if (w.stop == st) { w.boarding = true; w.door = door; }
                // getting off: none to two, walking away along the pavement
                int off = townRng.Next(3);
                for (int i = 0; i < off && walkers.Count < MAX_WALKERS + 2; i++)
                {
                    var w = new Walker { x = door.x, z = door.y, dir = townRng.NextDouble() < 0.5 ? -1 : 1, pace = 1.2f + (float)townRng.NextDouble() * 0.3f };
                    w.z = PavementZ(side, w.dir);
                    w.x += w.dir * (0.6f + i * 0.9f);
                    w.pv = TownPerson(s);
                    walkers.Add(w);
                }
            }
        }

        /// <summary>Whether one of the game's trucks is across the site's pavement at the gate (walkers wait for it).</summary>
        bool PavementBlocked(GameState s)
        {
            float spineX = (float)LANES.spine.x, zA = (float)SITE.z1 - 0.5f, zB = (float)(LANES.road.z - LANES.road.half) + 0.3f;
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!t.spawned || t.pts.Count < 2 || t.status == TruckStatus.inTransit || t.status == TruckStatus.completed) continue;
                foreach (var p in t.pts)
                    if (p.z > zA - 9 && p.z < zB + 9 && Math.Abs(p.x - spineX) < 11) return true;
            }
            return false;
        }

        void PlaceWalkers(GameState s, float dt)
        {
            bool calm = GameSettings.Calm;
            bool rainy = look.rain > 0.25f || look.snow > 0.35f;
            bool blocked = dt > 0 && PavementBlocked(s);
            float spineX = (float)LANES.spine.x;
            float siteSideZ = (float)(LANES.road.z - LANES.road.half - 1.2);
            for (int i = walkers.Count - 1; i >= 0; i--)
            {
                var w = walkers[i];
                if (w.pv == null || w.pv.root == null) { walkers.RemoveAt(i); continue; }
                bool walking = false;
                float face;
                if (w.boarding)
                {
                    var to = w.door - new Vector2(w.x, w.z);
                    float d = to.magnitude;
                    if (d < 0.35f)
                    {
                        DropWalker(w);
                        walkers.RemoveAt(i);
                        continue;
                    }
                    float step = Mathf.Min(d, w.pace * dt);
                    w.x += to.x / d * step;
                    w.z += to.y / d * step;
                    w.walked += step;
                    walking = dt > 0;
                    face = Mathf.Atan2(to.y, to.x);
                }
                else if (w.stop >= 0)
                {
                    // waiting: facing the road, looking along it for the bus now and then
                    var (sx, side) = BUS_STOPS[w.stop];
                    face = side < 0 ? Mathf.PI / 2 : -Mathf.PI / 2;
                    if (!double.IsNaN(w.giveUp) && s.time > w.giveUp)
                    {
                        w.stop = -1;
                        w.dir = townRng.NextDouble() < 0.5 ? -1 : 1;
                        w.z = PavementZ(side, w.dir);
                    }
                }
                else
                {
                    // walking along: wait at the gate's mouth while a truck crosses the pavement
                    bool atMouth = Mathf.Abs(w.z - siteSideZ) < 1.5f && (spineX - w.x) * w.dir > 9 && (spineX - w.x) * w.dir < 11.5f;
                    if (!(blocked && atMouth))
                    {
                        float step = w.pace * dt;
                        w.x += w.dir * step;
                        w.walked += step;
                        walking = dt > 0;
                    }
                    face = w.dir > 0 ? 0 : Mathf.PI;
                    if (Mathf.Abs(w.x) > 150)
                    {
                        DropWalker(w);
                        walkers.RemoveAt(i);
                        continue;
                    }
                }
                w.pv.root.localPosition = W(w.x, 0.04, w.z);
                w.pv.root.localRotation = Quaternion.Euler(0, face * Mathf.Rad2Deg, 0);
                Pose(w.pv, walking, false, false, false, false, null, w.walked * 4.2f / Mathf.Max(0.9f, w.pv.scale), 0);
                // standing (at a stop, or for a truck at the gate): breathing, the weight from leg to leg, hands in pockets,
                // the phone; at a stop a look along the road for the bus now and then (WorldPeopleLife). Under an umbrella
                // the hand holding it stays put.
                if (!walking && !calm)
                {
                    if (w.pv.seed == 0) w.pv.seed = townRng.Next(1, int.MaxValue);
                    StandLife(w.pv, s.time, rainy ? LifeMode.post : w.stop >= 0 ? LifeMode.townWaiting : LifeMode.town);
                    if (w.stop >= 0 && !w.boarding)
                    {
                        // the bus comes along the lane by the stop: from the east to the site's side (westbound), from the west to the far side's
                        float busFrom = BUS_STOPS[w.stop].side < 0 ? 0 : Mathf.PI;
                        float look = Mathf.Clamp01(Mathf.Sin((float)s.time * 0.11f + w.pv.seed % 23) * 1.8f - 0.6f);
                        float toward = Mathf.Clamp(Mathf.DeltaAngle(face * Mathf.Rad2Deg, busFrom * Mathf.Rad2Deg) * Mathf.Deg2Rad, -1.2f, 1.2f);
                        w.pv.bones[(int)B.head].localRotation = Turn(toward * look) * w.pv.bones[(int)B.head].localRotation;
                        w.pv.bones[(int)B.chest].localRotation = Turn(toward * look * 0.3f) * w.pv.bones[(int)B.chest].localRotation;
                    }
                }
                // in the rain (or snow) up go their umbrellas, held in the right hand
                if (rainy || w.umbrella != null)
                {
                    if (w.umbrella == null)
                    {
                        w.brolly = townRng.Next(UMBRELLAS.Length);
                        w.umbrella = MeshChild(w.pv.root, "umbrella", UmbrellaMesh(w.brolly), PeopleMaterial());
                    }
                    if (w.umbrella.gameObject.activeSelf != rainy) w.umbrella.gameObject.SetActive(rainy);
                    if (rainy)
                    {
                        w.pv.bones[(int)B.upperArmR].localRotation = Swing(0.42f);
                        w.pv.bones[(int)B.forearmR].localRotation = Swing(1.45f);
                    }
                }
                if (!walking && !calm)
                {
                    float look = Mathf.Sin((float)s.time * 0.12f + i * 1.9f);
                    w.pv.bones[(int)B.head].localRotation = Quaternion.Euler(0, look * 35, 0);
                    w.pv.bones[(int)B.pelvis].localRotation = Quaternion.Euler(Mathf.Sin((float)s.time * 0.05f + i) * 2.5f, 0, 0);
                }
            }
        }
    }
}
