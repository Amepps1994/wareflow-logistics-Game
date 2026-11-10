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
    /// The site's own life that the simulation does not keep (realism pass, November 2026; drawn only): truck drivers on
    /// foot at the doors (WorldDrivers), and the birds every industrial estate has. A small flock of feral pigeons sits
    /// along the boundary fence's top rail, drops into the grass outside it to feed, and now and then wheels round over the
    /// yard together and settles again; anything driving or walking within a few metres puts them up early. Two or three
    /// gulls soar in wide, slow circles high over the site. They keep the daylight hours (none after dusk), fly less in
    /// rain and snow, and hold still while the game is paused. Each bird is one small mesh (a few poses of its wings,
    /// swapped as it flaps), casting no shadow.
    /// </summary>
    public sealed partial class WorldView
    {
        void SyncLife(GameState s, SiteLayout L)
        {
            SyncDrivers(s, L);
            SyncBirds(s, L);
            SyncYardSigns(L);
            SyncGuard(s);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The gatehouse's security officer

        PersonView guard;

        /// <summary>
        /// The security officer at the gatehouse, standing by its corner on the lane's side: they turn to each truck that
        /// pulls up at the barrier and check its paperwork on their tablet while it checks in, and watch the lane otherwise.
        /// </summary>
        void SyncGuard(GameState s)
        {
            if (guard == null || guard.root == null)
            {
                guard = BuildPerson(dynamicRoot, "Security officer", "guard", "#2a2f3a", SKIN_TONES[(s.seed & 0x7fffffff) % SKIN_TONES.Length], HAIR_COLORS[3], false, 2, 1.0f, false);
            }
            float hx = (float)LANES.spine.x + 8, hz = (float)LANES.gateZ;
            var at = new Vector2(hx - 2.0f, hz + 1.95f);
            var t = !string.IsNullOrEmpty(s.gate.entryTruck) ? s.trucks[s.gate.entryTruck] : null;
            bool checking = t != null && t.status == TruckStatus.waitingAtGate && !t.checkedIn && t.pts.Count > 0;
            // face the cab at the barrier while checking it in, else the way trucks come in
            float face = Mathf.PI * 0.85f;
            if (checking) face = Mathf.Atan2((float)t.pts[0].z - at.y, (float)t.pts[0].x - at.x);
            guard.root.localPosition = W(at.x, 0.02, at.y);
            guard.root.localRotation = Quaternion.Euler(0, face * Mathf.Rad2Deg, 0);
            Pose(guard, false, false, false, false, false, checking ? WorkPose.check : (WorkPose?)null, 0, 0);
            Hold(guard.bones[(int)B.scanner], ref guard.scanner, false);
            if (!GameSettings.Calm)
            {
                // breathing and the weight from leg to leg; between trucks, hands behind the back or arms folded (WorldPeopleLife)
                if (guard.seed == 0) guard.seed = LifeSeed(s.seed, "gate officer");
                StandLife(guard, s.time, checking ? LifeMode.post : LifeMode.waiting);
                if (!checking) guard.bones[(int)B.head].localRotation = Quaternion.Euler(0, Mathf.Sin((float)s.time * 0.05f) * 25, 0) * guard.bones[(int)B.head].localRotation;
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Birds

        enum BirdKind { pigeon, gull }

        /// <summary>A bird's wing poses: folded, up, mid, down, gliding.</summary>
        const int WING_POSES = 5;
        static Mesh[] pigeonMeshes, gullMeshes;

        sealed class Bird
        {
            public BirdKind kind;
            public Transform t;
            public MeshFilter mf;
            public int pose = -1;
            /// <summary>Its own offsets in the flock: phase round the circle, radius and height, and the flap's phase.</summary>
            public float phase, dr, dy, flap;
            /// <summary>Where it sits on the fence or feeds on the ground.</summary>
            public Vector3 perch, ground;
            public Vector3 last;
            public float peckAt;
            /// <summary>Which way it sits on the rail (degrees off facing the yard).</summary>
            public float sit;
        }

        enum FlockState { perched, feeding, flying }

        sealed class Flock
        {
            public readonly List<Bird> birds = new List<Bird>();
            public FlockState state = FlockState.perched;
            /// <summary>Real seconds in this state, and how long it lasts.</summary>
            public float time, span;
            /// <summary>Where the flight came from and goes to (feeding after perching, and the other way about).</summary>
            public bool toGround;
            public Vector3 centre;
            public System.Random rnd;
        }

        Transform birdRoot;
        Flock pigeons;
        readonly List<Bird> gulls = new List<Bird>();
        string birdsFor;
        int birdsSeed;
        float gullClock;

        /// <summary>The meshes of a kind of bird, one per wing pose (built along +x in the original's frame, its feet at y 0).</summary>
        static Mesh[] BirdMeshes(BirdKind kind)
        {
            var cache = kind == BirdKind.pigeon ? pigeonMeshes : gullMeshes;
            if (cache != null) return cache;
            bool pigeon = kind == BirdKind.pigeon;
            float s = pigeon ? 1 : 1.55f;
            string body = pigeon ? "#8f949e" : "#f1f3f5", head = pigeon ? "#6c7380" : "#f6f7f8", wing = pigeon ? "#9aa0aa" : "#aeb6c0", tip = pigeon ? "#4b505a" : "#22262d";
            float span = pigeon ? 0.32f : 0.62f, chord = pigeon ? 0.13f : 0.17f;
            float[] angles = { 0, 0.95f, 0.15f, -0.55f, 0.06f };
            var o = new Mesh[WING_POSES];
            for (int p = 0; p < WING_POSES; p++)
            {
                var b = new GeoBuilder();
                b.Sphere(1, 0, 0.12f * s, 0, body, 8, 6, new GeoBuilder.PartOpts { sx = 0.16f * s, sy = 0.075f * s, sz = 0.075f * s, ao = 0.85f });
                b.Sphere(1, 0.13f * s, 0.19f * s, 0, head, 7, 5, new GeoBuilder.PartOpts { sx = 0.045f * s, sy = 0.045f * s, sz = 0.042f * s });
                if (pigeon) b.Sphere(1, 0.1f, 0.155f, 0, "#56786d", 6, 4, new GeoBuilder.PartOpts { sx = 0.045f, sy = 0.04f, sz = 0.05f });
                b.Box(0.04f * s, 0.016f * s, 0.018f * s, 0.18f * s, 0.185f * s, 0, pigeon ? "#2a2e35" : "#e8b52e");
                b.Box(0.12f * s, 0.014f * s, 0.075f * s, -0.17f * s, 0.12f * s, 0, pigeon ? tip : "#f1f3f5", new GeoBuilder.PartOpts { rz = 0.12f });
                if (p == 0)
                {
                    // folded along the body's sides
                    foreach (int side in new[] { -1, 1 }) b.Box(0.2f * s, 0.05f * s, 0.02f, -0.02f * s, 0.13f * s, side * 0.07f * s, wing);
                    if (pigeon) foreach (int side in new[] { -1, 1 }) b.Box(0.035f, 0.02f, 0.014f, 0.035f, 0.035f, side * 0.028f, "#a9545e");
                }
                else
                {
                    float a = angles[p];
                    foreach (int side in new[] { -1, 1 })
                    {
                        // an inner and an outer panel, hinged at the shoulder (the outer one darker at the tip)
                        float half = span / 2;
                        float cy = 0.14f * s + Mathf.Sin(a) * half * 0.5f, cz = side * (0.05f * s + Mathf.Cos(a) * half * 0.5f);
                        b.Box(chord, 0.012f, half, 0.01f, cy, cz, wing, new GeoBuilder.PartOpts { rx = -side * a });
                        float cy2 = 0.14f * s + Mathf.Sin(a) * half * 1.45f, cz2 = side * (0.05f * s + Mathf.Cos(a) * half * 1.45f);
                        b.Box(chord * 0.8f, 0.01f, half, -0.015f, cy2, cz2, tip, new GeoBuilder.PartOpts { rx = -side * a });
                    }
                }
                o[p] = b.Build($"{kind} wings {p}");
            }
            if (pigeon) pigeonMeshes = o;
            else gullMeshes = o;
            return o;
        }

        Bird MakeBird(BirdKind kind, int i)
        {
            var go = new GameObject($"{kind} {i}");
            go.transform.SetParent(birdRoot, false);
            var mf = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = PeopleMaterial();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return new Bird { kind = kind, t = go.transform, mf = mf };
        }

        static void SetPose(Bird b, int pose)
        {
            if (b.pose == pose) return;
            b.pose = pose;
            b.mf.sharedMesh = BirdMeshes(b.kind)[pose];
        }

        /// <summary>Put the birds round the site (once per layout): the pigeons' places on the west fence and in the grass beyond it, the gulls' circles.</summary>
        void BuildBirds(GameState s, SiteLayout L)
        {
            if (birdRoot != null) Drop(birdRoot);
            birdRoot = new GameObject("Birds").transform;
            birdRoot.SetParent(transform, false);
            gulls.Clear();
            var site = L.site;
            var rnd = new System.Random(s.seed ^ 0x5eed);
            pigeons = new Flock { rnd = rnd, span = 30 + (float)rnd.NextDouble() * 40 };
            int n = 7;
            float fx = (float)site.x0, z0 = (float)(site.z0 + (site.z1 - site.z0) * 0.3);
            float along = 0;
            for (int i = 0; i < n; i++)
            {
                var b = MakeBird(BirdKind.pigeon, i);
                // on the fence's top rail (2.1 m), unevenly spaced, most facing the yard; feeding in the grass outside it
                along += 0.32f + (float)rnd.NextDouble() * 0.5f + (rnd.NextDouble() < 0.2 ? 0.9f : 0);
                b.perch = new Vector3(fx, 2.13f, -(z0 + along));
                b.sit = (rnd.NextDouble() < 0.3 ? 180 : 0) + ((float)rnd.NextDouble() * 50 - 25);
                b.ground = new Vector3(fx - 3.5f - (float)rnd.NextDouble() * 4f, 0.01f, -(z0 - 1 + (float)rnd.NextDouble() * 5f));
                b.phase = i * Mathf.PI * 2 / n + (float)rnd.NextDouble() * 0.4f;
                b.dr = (float)rnd.NextDouble() * 4 - 2;
                b.dy = (float)rnd.NextDouble() * 2.5f;
                b.flap = (float)rnd.NextDouble() * 10;
                b.peckAt = (float)rnd.NextDouble() * 5;
                b.t.localPosition = b.last = b.perch;
                pigeons.birds.Add(b);
            }
            pigeons.centre = new Vector3((float)((site.x0 + site.x1) / 2) - 10, 14, -(float)((site.z0 + site.z1) / 2));
            for (int i = 0; i < 3; i++)
            {
                var g = MakeBird(BirdKind.gull, i);
                g.phase = i * 2.1f;
                g.dr = 22 + i * 9;
                g.dy = 24 + i * 6;
                g.flap = i * 3.3f;
                gulls.Add(g);
            }
        }

        /// <summary>Whether anything moving is within `r` metres of a point on the plan (trucks, the yard tractor, forklifts, people walking).</summary>
        static bool Disturbed(GameState s, float x, float z, float r)
        {
            float r2 = r * r;
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!t.spawned || t.pts.Count == 0 || t.speed < 0.3) continue;
                float dx = (float)t.pts[0].x - x, dz = (float)t.pts[0].z - z;
                if (dx * dx + dz * dz < r2 * 4) return true;
            }
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                if (f.speed < 0.3) continue;
                float dx = (float)f.x - x, dz = (float)f.z - z;
                if (dx * dx + dz * dz < r2) return true;
            }
            foreach (var m in s.staff.ValuesInPlace)
            {
                if (m.status == StaffStatus.offsite || m.speed < 0.05) continue;
                float dx = (float)m.x - x, dz = (float)m.z - z;
                if (dx * dx + dz * dz < r2) return true;
            }
            return false;
        }

        void SyncBirds(GameState s, SiteLayout L)
        {
            // (the layout's signature and the seed, compared as they are: no string made every frame)
            if (birdRoot == null || birdsFor != L.signature || birdsSeed != s.seed)
            {
                birdsFor = L.signature;
                birdsSeed = s.seed;
                BuildBirds(s, L);
            }
            var runner = GetComponent<GameRunner>();
            bool paused = runner != null && runner.speed == 0;
            float dt = paused ? 0 : Mathf.Min(0.1f, Time.unscaledDeltaTime);
            float hour = GameSettings.DayNight ? (float)Format.HourOf(s.time) : 13.5f;
            bool day = hour > 6.2f && hour < 19.6f;
            float rain = RainOnScreen;
            if (birdRoot.gameObject.activeSelf != day) birdRoot.gameObject.SetActive(day);
            if (!day) return;
            SyncPigeons(s, dt, rain);
            // the gulls: wide circles high up, drifting, gliding with a few beats now and then
            gullClock += dt;
            var c = pigeons.centre;
            for (int i = 0; i < gulls.Count; i++)
            {
                var g = gulls[i];
                // fewer about in heavy rain
                bool show = rain < 0.6f || i == 0;
                if (g.t.gameObject.activeSelf != show) g.t.gameObject.SetActive(show);
                if (!show) continue;
                float w = 0.055f + i * 0.012f;
                float a = g.phase + gullClock * w * (i % 2 == 0 ? 1 : -1);
                var cc = c + new Vector3(Mathf.Sin(gullClock * 0.011f + i) * 30, 0, Mathf.Cos(gullClock * 0.009f + i * 2) * 25);
                var p = cc + new Vector3(Mathf.Cos(a) * g.dr, g.dy - c.y + Mathf.Sin(gullClock * 0.2f + i) * 1.5f, Mathf.Sin(a) * g.dr);
                Face(g, p, 18f);
                // a few beats every so often, otherwise gliding
                float beat = Mathf.Repeat(gullClock + g.flap, 9f);
                SetPose(g, beat < 1.6f ? 1 + Mathf.FloorToInt(beat * 6) % 3 : 4);
            }
        }

        /// <summary>Place a bird at `p` facing the way it moved (and banked into the turn by `bank` degrees at most).</summary>
        static void Face(Bird b, Vector3 p, float bank)
        {
            var d = p - b.last;
            b.t.localPosition = p;
            if (d.sqrMagnitude > 1e-6f)
            {
                var flat = new Vector3(d.x, 0, d.z);
                // (a plan heading h faces Unity's yaw h: Heading)
                float yaw = Mathf.Atan2(-flat.z, flat.x) * Mathf.Rad2Deg;
                float climb = Mathf.Atan2(d.y, Mathf.Max(1e-3f, flat.magnitude)) * Mathf.Rad2Deg;
                float turn = Mathf.DeltaAngle(b.t.localEulerAngles.y, yaw);
                b.t.localRotation = Quaternion.Euler(Mathf.Clamp(turn * 8, -bank, bank), yaw, Mathf.Clamp(climb, -25, 25));
            }
            b.last = p;
        }

        void SyncPigeons(GameState s, float dt, float rain)
        {
            var f = pigeons;
            f.time += dt;
            bool calm = GameSettings.Calm;
            // put up early by anything coming near their spot
            if (f.state != FlockState.flying && f.birds.Count > 0)
            {
                var spot = f.state == FlockState.perched ? f.birds[f.birds.Count / 2].perch : f.birds[f.birds.Count / 2].ground;
                if (Disturbed(s, spot.x, -spot.z, 6f) && f.time > 2) f.span = Mathf.Min(f.span, f.time);
            }
            if (f.time >= f.span)
            {
                f.time = 0;
                if (f.state == FlockState.flying)
                {
                    f.state = f.toGround ? FlockState.feeding : FlockState.perched;
                    f.span = 40 + (float)f.rnd.NextDouble() * 60;
                }
                else
                {
                    // in rain they sit tight longer
                    if (rain > 0.4f && f.rnd.NextDouble() < 0.6)
                    {
                        f.span = 30;
                    }
                    else
                    {
                        // the clatter of their wings as they go up together (GameAudioWorld5)
                        if (f.birds.Count > 0)
                        {
                            var from = f.state == FlockState.perched ? f.birds[f.birds.Count / 2].perch : f.birds[f.birds.Count / 2].ground;
                            LifeEvent(LifeSound.wings, from.x, -from.z);
                        }
                        f.toGround = f.state == FlockState.perched;
                        f.state = FlockState.flying;
                        f.span = 16 + (float)f.rnd.NextDouble() * 12;
                    }
                }
            }
            float k = f.span > 0 ? f.time / f.span : 0;
            foreach (var b in f.birds)
            {
                Vector3 p;
                if (f.state == FlockState.flying)
                {
                    var from = f.toGround ? b.perch : b.ground;
                    var to = f.toGround ? b.ground : b.perch;
                    float a = b.phase + f.time * 0.42f;
                    var circle = f.centre + new Vector3(Mathf.Cos(a) * (13 + b.dr), b.dy + Mathf.Sin(f.time * 0.7f + b.phase) * 0.8f, Mathf.Sin(a) * (13 + b.dr));
                    // up out of the spot over the first three seconds, down into the new one over the last four
                    float up = Mathf.SmoothStep(0, 1, Mathf.Clamp01(f.time / 3f));
                    float down = Mathf.SmoothStep(0, 1, Mathf.Clamp01((f.span - f.time) / 4f));
                    p = Vector3.Lerp(to, Vector3.Lerp(from, circle, up), down);
                    Face(b, p, 30);
                    // flapping hard climbing out and landing, gliding on the round
                    bool glide = f.time > 4 && f.span - f.time > 4 && Mathf.Repeat(f.time + b.flap, 3f) > 1.8f;
                    SetPose(b, glide ? 4 : 1 + Mathf.FloorToInt((f.time + b.flap) * 22) % 3);
                }
                else
                {
                    p = f.state == FlockState.perched ? b.perch : b.ground;
                    b.t.localPosition = p;
                    b.last = p;
                    SetPose(b, 0);
                    // feeding: walk a little and peck; perched: face the yard, now and then turn about
                    float yaw = f.state == FlockState.perched ? b.sit + (calm ? 0 : (Mathf.Sin(b.phase * 3 + f.time * 0.08f) > 0.85f ? 160 : 0)) : b.phase * 57 + (calm ? 0 : Mathf.Sin(f.time * 0.3f + b.phase) * 40);
                    float peck = 0;
                    if (f.state == FlockState.feeding && !calm)
                    {
                        float c = Mathf.Repeat(f.time + b.peckAt, 2.4f);
                        peck = c < 0.25f ? 38 : 0;
                    }
                    b.t.localRotation = Quaternion.Euler(0, yaw, -peck);
                }
            }
        }
    }
}
