using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Data;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// Trucks that drive like real ones (realism pass, November 2026): the brake lights come on as a truck slows, while it
    /// stands in traffic or at the barrier with its foot on the brake, and go out once it is parked; the indicators blink
    /// on the side of a turn a few metres before it (read from the truck's own route), and as it pulls away from a stand
    /// towards its first turn; the hazard lights blink while it reverses onto a door. The body sits on its springs: it
    /// dips its nose under braking and squats as it pulls away, leans out of a turn and settles with a small bounce when it
    /// stops (a semi's trailer leans with it, a little later). All of it follows the simulation's own speed and heading in
    /// sim time, so a pause holds it and fast-forward quickens it; Reduced motion keeps the bodies level.
    ///
    /// The lamps are small self-lit pieces over the lenses the models already carry (the amber position lamps beside the
    /// headlamps, the tail lamps on the rear posts), one renderer per side, shown only while they are lit. The moments a
    /// truck makes a sound of its own (its air brakes as it stops, the parking brake as it parks) go to GameAudio's life
    /// layer through <see cref="lifeEvents"/>.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>Sounds the world's life makes (GameAudioLife plays them where they happen).</summary>
        public enum LifeSound { airBrake, parkBrake, cabDoor, horn, leveller, chock, scanBeep, levellerCross, pullAway, wings, barrier }

        /// <summary>This frame's life sounds, where they happened on the plan (GameAudio takes them each frame).</summary>
        public readonly List<(LifeSound id, double x, double z)> lifeEvents = new List<(LifeSound, double, double)>();

        void LifeEvent(LifeSound id, double x, double z)
        {
            // nobody is listening (no audio component): keep the list from growing
            if (lifeEvents.Count > 64) lifeEvents.Clear();
            lifeEvents.Add((id, x, z));
            lifeCounts[(int)id]++;
        }

        sealed class TruckSignals
        {
            /// <summary>The body (cab, or a rigid truck's cab and box) and the trailer on their springs, and their pivots in their parent's frame.</summary>
            public Transform sprung, trailerSprung;
            public Vector3 pivot, trailerPivot;
            public GameObject brake, left, right, trailerBrake, trailerLeft, trailerRight;
            public bool brakeOn, leftOn, rightOn;
            /// <summary>Signed speed (sim m/s, negative reversing), its rate (smoothed) and the body's and trailer's yaw rates (rad per sim second).</summary>
            public float speed, accel, yaw, yawRate, trailerYaw, trailerYawRate;
            public double simAt = -1;
            /// <summary>The springs: the body's pitch and roll and the trailer's (degrees) and their rates.</summary>
            public float pitch, pitchV, roll, rollV, tPitch, tPitchV, tRoll, tRollV;
            /// <summary>Real seconds the brake lights stay on after the last reason (so they do not flicker).</summary>
            public float brakeHold;
            /// <summary>-1 left, 1 right, 2 hazards, 0 none; real seconds it holds after its reason ends.</summary>
            public int signal;
            public float signalHold;
            /// <summary>Sim seconds the truck has stood still, and whether it was rolling.</summary>
            public float still;
            public bool rolling;
            public TruckStatus status;
            public bool statusKnown;
        }

        readonly Dictionary<string, TruckSignals> signalViews = new Dictionary<string, TruckSignals>();
        static readonly Dictionary<string, Mesh> signalMeshes = new Dictionary<string, Mesh>();

        const string BRAKE_RED = "#ff2a1c", INDICATOR_AMBER = "#ffa41a";
        /// <summary>The springs' natural frequency (Hz) and damping ratio: a laden truck's air suspension, a soft bounce.</summary>
        const float SPRING_HZ = 1.3f, SPRING_DAMP = 0.42f;
        /// <summary>Degrees of nose dip per m/s² of braking, of lean per m/s² across, and the most of each.</summary>
        const float PITCH_PER = 0.38f, ROLL_PER = 0.55f, PITCH_MAX = 1.3f, ROLL_MAX = 2.2f;

        /// <summary>The front frame's x of a kind's bumper (the front overhang) and its cab's floor height (VehicleModels.Cab's x0 and h0).</summary>
        static (float x0, float h0, float bonnet) CabOf(TruckKind kind)
        {
            var spec = Sim.Config.Vehicles.TRUCK_SPECS[kind];
            switch (kind)
            {
                case TruckKind.van: return ((float)spec.frontOverhang, 0.7f, 0.55f);
                case TruckKind.box: return ((float)spec.frontOverhang, 0.82f, 0);
                default: return ((float)spec.frontOverhang, 0.95f, 0);
            }
        }

        /// <summary>The rear of the box (in the frame of the part that carries it) and its bed height (VehicleModels.CargoBox's x1 and y0).</summary>
        static (float rear, float bed) BoxRearOf(TruckKind kind)
        {
            var spec = Sim.Config.Vehicles.TRUCK_SPECS[kind];
            switch (kind)
            {
                case TruckKind.van: return (-(float)(spec.links[0] + spec.rearOverhang), 0.85f);
                case TruckKind.box: return (-(float)(spec.links[0] + spec.rearOverhang), 1.0f);
                default: return (-(float)(spec.links[1] + spec.rearOverhang), 1.3f);
            }
        }

        /// <summary>
        /// A signal lamp's lit face (cached by kind, place and side): "front" over the amber position lamp beside a headlamp,
        /// "rear" an amber lamp on the rear post above the tail lamp, "brake" over both tail lamps. Built in the original's
        /// frame like the models (left is -z there), a few millimetres proud of the lens it lights.
        /// </summary>
        static Mesh SignalMesh(TruckKind kind, string what, int side)
        {
            string key = $"{kind}:{what}:{side}";
            if (signalMeshes.TryGetValue(key, out var hit) && hit != null) return hit;
            var spec = Sim.Config.Vehicles.TRUCK_SPECS[kind];
            float width = (float)spec.width, hw = width / 2;
            var b = new GeoBuilder();
            if (what == "front")
            {
                var (x0, h0, bonnet) = CabOf(kind);
                float ch = (kind == TruckKind.van ? 2.55f : kind == TruckKind.box ? 2.95f : 3.15f) - h0;
                float ly = bonnet > 0 ? h0 + ch * 0.42f - 0.13f : h0 + 0.07f;
                float lx = bonnet > 0 ? x0 + 0.005f : x0 + 0.105f;
                b.Box(0.02f, bonnet > 0 ? 0.13f : 0.16f, 0.12f, lx + 0.012f, ly, side * width * 0.45f, "#ffffff");
                // the side repeater low on the cab's flank, behind the front wheel arch
                b.Box(0.16f, 0.05f, 0.012f, x0 - (bonnet > 0 ? 1.05f : 0.75f), h0 + 0.12f, side * (hw + 0.03f), "#ffffff");
            }
            else
            {
                var (rear, bed) = BoxRearOf(kind);
                if (what == "brake low")
                    foreach (int s in new[] { -1, 1 }) b.Box(0.012f, 0.1f, 0.18f, rear - 0.067f, bed - 0.17f, s * (hw - 0.2f), "#ffffff");
                else if (what == "rear low") b.Box(0.04f, 0.1f, 0.07f, rear - 0.045f, bed - 0.17f, side * (hw - 0.055f), "#ffffff");
                else if (what == "brake")
                    foreach (int s in new[] { -1, 1 }) b.Box(0.012f, 0.15f, 0.075f, rear - 0.067f, bed + 0.25f, s * (hw - 0.05f), "#ffffff");
                else b.Box(0.04f, 0.11f, 0.075f, rear - 0.045f, bed + 0.41f, side * (hw - 0.05f), "#ffffff");
            }
            var m = b.Build($"signal {key}");
            signalMeshes[key] = m;
            return m;
        }

        static GameObject SignalLamp(Transform parent, Mesh mesh, string hex)
        {
            var t = MeshChild(parent, "signal", mesh, Lamp(hex));
            t.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            t.gameObject.SetActive(false);
            return t.gameObject;
        }

        /// <summary>
        /// A truck's springs and signal lamps: the body (and trailer) shells hang under a transform of their own that pitches
        /// and rolls about a point between the axles, while the wheels stay on the ground; the lamps hang on the shells.
        /// </summary>
        TruckSignals MakeSignals(Transform body, Transform trailer, TruckKind kind)
        {
            var spec = Sim.Config.Vehicles.TRUCK_SPECS[kind];
            var g = new TruckSignals();
            g.sprung = new GameObject("sprung").transform;
            g.sprung.SetParent(body, false);
            // about the middle of the wheelbase, a metre up: the cab's springs (for a semi, the tractor unit's)
            g.pivot = new Vector3(-(float)spec.links[0] / 2, 1.0f, 0);
            if (trailer != null)
            {
                g.trailerSprung = new GameObject("sprung").transform;
                g.trailerSprung.SetParent(trailer, false);
                g.trailerPivot = new Vector3(-(float)spec.links[1] / 2, 1.4f, 0);
            }
            return g;
        }

        /// <summary>The signal lamps on a truck's sprung parts (after its shells are on them).</summary>
        void AddSignalLamps(TruckSignals g, TruckKind kind, bool barn = false)
        {
            g.left = SignalLamp(g.sprung, SignalMesh(kind, "front", -1), INDICATOR_AMBER);
            g.right = SignalLamp(g.sprung, SignalMesh(kind, "front", 1), INDICATOR_AMBER);
            var back = g.trailerSprung != null ? g.trailerSprung : g.sprung;
            // (a body with barn doors has its rear lamps on the light bar under the floor: TrailerBodies)
            string low = barn ? " low" : "";
            var bl = SignalLamp(back, SignalMesh(kind, "rear" + low, -1), INDICATOR_AMBER);
            var br = SignalLamp(back, SignalMesh(kind, "rear" + low, 1), INDICATOR_AMBER);
            var brake = SignalLamp(back, SignalMesh(kind, "brake" + low, 0), BRAKE_RED);
            if (g.trailerSprung != null)
            {
                g.trailerLeft = bl;
                g.trailerRight = br;
                g.trailerBrake = brake;
            }
            else
            {
                // a rigid truck's rear lamps are on the body: they blink with the front ones
                g.trailerLeft = bl;
                g.trailerRight = br;
                g.brake = brake;
            }
        }

        static void Show(GameObject go, bool on)
        {
            if (go != null && go.activeSelf != on) go.SetActive(on);
        }

        /// <summary>A point `d` metres along a polyline with cumulative lengths (clamped to its ends).</summary>
        static Vector2 PathAt(List<Vec2> path, List<double> cum, double d)
        {
            if (path.Count == 0) return Vector2.zero;
            if (d <= 0 || path.Count == 1 || cum.Count != path.Count) return new Vector2((float)path[0].x, (float)path[0].z);
            for (int i = 1; i < path.Count; i++)
            {
                if (cum[i] < d) continue;
                double seg = cum[i] - cum[i - 1];
                double k = seg > 1e-6 ? (d - cum[i - 1]) / seg : 0;
                return new Vector2((float)(path[i - 1].x + (path[i].x - path[i - 1].x) * k), (float)(path[i - 1].z + (path[i].z - path[i - 1].z) * k));
            }
            var e = path[path.Count - 1];
            return new Vector2((float)e.x, (float)e.z);
        }

        /// <summary>
        /// The turn coming up on a truck's route (radians, positive to its right): from its heading to the way the route runs
        /// between `from` and `to` metres ahead of its lead point; 0 when the route ends sooner.
        /// </summary>
        static float TurnAhead(TruckMotion m, float heading, float from, float to)
        {
            if (m == null || m.path.Count < 2 || m.cum.Count != m.path.Count) return 0;
            double left = m.cum[m.cum.Count - 1] - m.s;
            if (left < from + 3) return 0;
            var a = PathAt(m.path, m.cum, m.s + from);
            var b = PathAt(m.path, m.cum, m.s + Math.Min(to, left));
            var d = b - a;
            if (d.sqrMagnitude < 4) return 0;
            return Mathf.DeltaAngle(heading * Mathf.Rad2Deg, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg) * Mathf.Deg2Rad;
        }

        /// <summary>A spring towards `target` (degrees) over `dt` sim seconds, in small steps.</summary>
        static void Spring(ref float x, ref float v, float target, float dt)
        {
            float w = 2 * Mathf.PI * SPRING_HZ;
            float k = w * w, c = 2 * SPRING_DAMP * w;
            while (dt > 0)
            {
                float h = Mathf.Min(dt, 0.016f);
                v += (k * (target - x) - c * v) * h;
                x += v * h;
                dt -= h;
            }
        }

        static float PlanHeading(Transform t) => Mathf.DeltaAngle(0, t.localEulerAngles.y) * Mathf.Deg2Rad;

        /// <summary>A truck's lamps and springs this frame, from its speed, route and status (its pose is already set).</summary>
        void SyncSignals(TruckView v, Truck t, double simNow)
        {
            if (!signalViews.TryGetValue(t.id, out var g) || g == null) return;
            float realDt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            bool reverse = t.motion != null && t.motion.reverse;
            float vs = (float)Math.Abs(t.speed) * (reverse ? -1 : 1);
            float h = PlanHeading(v.body);
            float th = v.trailer != null ? PlanHeading(v.trailer) : h;
            float x = v.body.localPosition.x, z = -v.body.localPosition.z;
            if (g.simAt < 0 || simNow - g.simAt > 2 || simNow < g.simAt)
            {
                // first sight, or after a jump in time (a load, a long skip): start level, at rest as it is
                g.simAt = simNow;
                g.speed = vs;
                g.accel = 0;
                g.yaw = h;
                g.trailerYaw = th;
                g.yawRate = g.trailerYawRate = 0;
                g.rolling = Mathf.Abs(vs) > 0.8f;
            }
            float sdt = (float)(simNow - g.simAt);
            if (sdt > 1e-4f)
            {
                float a = (vs - g.speed) / sdt;
                float blend = 1 - Mathf.Exp(-sdt / 0.3f);
                g.accel += (a - g.accel) * blend;
                g.yawRate += (Mathf.DeltaAngle(g.yaw * Mathf.Rad2Deg, h * Mathf.Rad2Deg) * Mathf.Deg2Rad / sdt - g.yawRate) * blend;
                g.trailerYawRate += (Mathf.DeltaAngle(g.trailerYaw * Mathf.Rad2Deg, th * Mathf.Rad2Deg) * Mathf.Deg2Rad / sdt - g.trailerYawRate) * blend;
                g.speed = vs;
                g.yaw = h;
                g.trailerYaw = th;
                g.simAt = simNow;
                // the springs, in sim time: nose down under braking (the signed speed falling going forwards, rising in
                // reverse), out of the turn by the speed times the yaw rate
                bool calm = GameSettings.Calm;
                float pitchT = calm ? 0 : Mathf.Clamp(g.accel * PITCH_PER, -PITCH_MAX, PITCH_MAX * 0.5f);
                float rollT = calm ? 0 : Mathf.Clamp(vs * g.yawRate * ROLL_PER, -ROLL_MAX, ROLL_MAX);
                float trollT = calm ? 0 : Mathf.Clamp(vs * g.trailerYawRate * ROLL_PER * 0.85f, -ROLL_MAX, ROLL_MAX);
                Spring(ref g.pitch, ref g.pitchV, pitchT, sdt);
                Spring(ref g.roll, ref g.rollV, rollT, sdt);
                Spring(ref g.tPitch, ref g.tPitchV, pitchT * 0.25f, sdt);
                Spring(ref g.tRoll, ref g.tRollV, trollT, sdt * 0.85f);
                // standing still, and the moments a sound marks: the air brakes as it comes to a stop
                if (Mathf.Abs(vs) < 0.05f) g.still += sdt;
                else g.still = 0;
                if (g.rolling && Mathf.Abs(vs) < 0.05f) LifeEvent(LifeSound.airBrake, x, z);
                if (Mathf.Abs(vs) > 0.8f) g.rolling = true;
                else if (Mathf.Abs(vs) < 0.05f) g.rolling = false;
            }
            // parked: the parking brake's hiss as it settles at its door or in a staging bay
            if (g.statusKnown && g.status != t.status && (Helpers.IsDockedStatus(t) || t.status == TruckStatus.queued) && g.status != TruckStatus.loading && g.status != TruckStatus.unloading && g.status != TruckStatus.waiting)
                LifeEvent(LifeSound.parkBrake, x, z);
            g.status = t.status;
            g.statusKnown = true;
            Pose(g.sprung, g.pivot, g.roll, g.pitch);
            if (g.trailerSprung != null) Pose(g.trailerSprung, g.trailerPivot, g.tRoll, g.tPitch);

            // brake lights: slowing, standing mid-route with work still to do (traffic, a blocked lane), at the barrier
            bool braking = (vs > 0.1f && g.accel < -0.45f) || (vs < -0.1f && g.accel > 0.45f);
            bool held = t.motion != null && Mathf.Abs(vs) < 0.1f;
            if (braking || held || t.status == TruckStatus.waitingAtGate) g.brakeHold = 0.45f;
            else g.brakeHold -= realDt;
            bool brake = g.brakeHold > 0;
            // indicators: hazards while it reverses onto a door; the side of a turn coming up; pulling away from a stand
            int want = 0;
            if (t.motion != null)
            {
                if (reverse || t.status == TruckStatus.docking) want = 2;
                else
                {
                    float turn = TurnAhead(t.motion, h, 3, 20);
                    if (Mathf.Abs(turn) > 0.4f) want = turn > 0 ? 1 : -1;
                    else if (g.still > 2.5f || (Mathf.Abs(vs) < 1.2f && g.signal == 0 && t.motion.s < 6))
                    {
                        // about to pull away (or just away): towards the first turn on its way
                        float first = TurnAhead(t.motion, h, 2, 34);
                        if (Mathf.Abs(first) > 0.35f) want = first > 0 ? 1 : -1;
                    }
                }
            }
            if (want != 0)
            {
                g.signal = want;
                g.signalHold = want == 2 ? 0.8f : 1.6f;
            }
            else if ((g.signalHold -= realDt) <= 0) g.signal = 0;
            bool blinkOn = Mathf.FloorToInt(Time.unscaledTime * 3) % 2 == 0;
            bool left = g.signal != 0 && (g.signal == -1 || g.signal == 2) && blinkOn;
            bool right = g.signal != 0 && (g.signal == 1 || g.signal == 2) && blinkOn;
            if (brake != g.brakeOn)
            {
                g.brakeOn = brake;
                Show(g.brake, brake);
                Show(g.trailerBrake, brake);
            }
            if (left != g.leftOn)
            {
                g.leftOn = left;
                Show(g.left, left);
                Show(g.trailerLeft, left);
            }
            if (right != g.rightOn)
            {
                g.rightOn = right;
                Show(g.right, right);
                Show(g.trailerRight, right);
            }
        }

        /// <summary>A sprung part rolled and pitched (degrees) about its pivot (in its parent's frame).</summary>
        static void Pose(Transform t, Vector3 pivot, float roll, float pitch)
        {
            if (t == null) return;
            var q = Quaternion.Euler(roll, 0, pitch);
            t.localRotation = q;
            t.localPosition = pivot - q * pivot;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Forklift red zone lights

        /// <summary>The red zone lines: how far out from a forklift's centre line, how long, how wide, and the most drawn.</summary>
        const float RED_OUT = 1.05f, RED_LEN = 2.5f, RED_W = 0.07f;
        const int RED_MAX = 64;
        static Mesh redMesh;
        static Material redMat;
        readonly List<Transform> reds = new List<Transform>();
        Transform redRoot;
        int redCount;

        /// <summary>A red zone line on the floor, RED_LEN long along x and RED_W across, fading out at its ends.</summary>
        static Mesh RedMesh()
        {
            if (redMesh != null) return redMesh;
            float hl = RED_LEN / 2, hw = RED_W / 2, end = 0.35f;
            var v = new List<Vector3>
            {
                new Vector3(-hl, 0, -hw), new Vector3(-hl + end, 0, -hw), new Vector3(hl - end, 0, -hw), new Vector3(hl, 0, -hw),
                new Vector3(-hl, 0, hw), new Vector3(-hl + end, 0, hw), new Vector3(hl - end, 0, hw), new Vector3(hl, 0, hw),
            };
            var c = new List<Color> { Clear, Color.white, Color.white, Clear, Clear, Color.white, Color.white, Clear };
            var tris = new List<int>();
            for (int i = 0; i < 3; i++) tris.AddRange(new[] { i, i + 4, i + 1, i + 1, i + 4, i + 5 });
            redMesh = new Mesh { name = "Red zone line" };
            redMesh.SetVertices(v);
            redMesh.SetColors(c);
            redMesh.SetTriangles(tris, 0);
            return redMesh;
        }

        static Material RedMaterial() => redMat != null ? redMat : redMat = Overlay("#ff2a1c", 0.85f, 3);

        void BeginRedZones()
        {
            redCount = 0;
            if (redRoot == null)
            {
                redRoot = new GameObject("Red zone lights").transform;
                redRoot.SetParent(transform, false);
            }
        }

        /// <summary>
        /// A forklift's red zone lights: two red lines on the floor either side of it, a metre out, that show the people
        /// round it the space it needs (fitted to most counterbalance trucks on UK sites now, beside the blue spot).
        /// </summary>
        void RedZone(float x, float zPlan, float heading)
        {
            var across = new Vector2(Mathf.Sin(heading), -Mathf.Cos(heading));
            for (int side = -1; side <= 1; side += 2)
            {
                if (redCount >= RED_MAX) return;
                while (reds.Count <= redCount) reds.Add(Child(redRoot, "red zone", RedMesh(), RedMaterial()));
                var t = reds[redCount++];
                if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
                t.localPosition = W(x + across.x * side * RED_OUT, FLOOR_Y + 0.046, zPlan + across.y * side * RED_OUT);
                t.localRotation = Quaternion.Euler(0, heading * Mathf.Rad2Deg, 0);
            }
        }

        void EndRedZones()
        {
            for (int i = redCount; i < reds.Count; i++)
                if (reds[i].gameObject.activeSelf) reds[i].gameObject.SetActive(false);
        }

        // -------------------------------------------------------------------------------------------------------------
        // People keeping an eye on forklifts

        readonly Dictionary<string, float> headYaw = new Dictionary<string, float>();

        /// <summary>
        /// Someone on the floor turns their head (up to 70°) to a forklift driving within six metres of them, as people
        /// do round moving trucks, and back when it has gone; eased so the head never snaps.
        /// </summary>
        void GlanceAtForklifts(GameState s, string id, PersonView v, float x, float zPlan, float facing, bool indoor, bool idle)
        {
            float want = 0;
            // standing about with nothing in hand: a slow look round now and then (the weight from one leg to the other is
            // the life layer's: WorldPeopleLife.StandLife)
            if (idle)
            {
                float k = (float)s.time * 0.09f + (id.Length > 3 ? id[id.Length - 1] * 0.37f : 0);
                want = Mathf.Sin(k) * Mathf.Sin(k * 0.43f + 1.3f) * 45;
            }
            if (indoor)
            {
                float best = 36;
                foreach (var f in s.forklifts.ValuesInPlace)
                {
                    if (Math.Abs(f.speed) < 0.4) continue;
                    float dx = (float)f.x - x, dz = (float)f.z - zPlan;
                    float d2 = dx * dx + dz * dz;
                    if (d2 >= best || d2 < 0.5f) continue;
                    float rel = Mathf.DeltaAngle(facing * Mathf.Rad2Deg, Mathf.Atan2(dz, dx) * Mathf.Rad2Deg);
                    // one behind them is heard, not watched
                    if (Mathf.Abs(rel) > 110) continue;
                    best = d2;
                    want = Mathf.Clamp(rel, -70, 70);
                }
            }
            headYaw.TryGetValue(id, out var was);
            float now = Mathf.Lerp(was, want, 1 - Mathf.Exp(-Mathf.Min(0.1f, Time.unscaledDeltaTime) * 5));
            headYaw[id] = now;
            if (Mathf.Abs(now) > 0.5f)
            {
                var head = v.bones[(int)B.head];
                head.localRotation = Quaternion.Euler(0, now, 0) * head.localRotation;
            }
        }
    }
}
