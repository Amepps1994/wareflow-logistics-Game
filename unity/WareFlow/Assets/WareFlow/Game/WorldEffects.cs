using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Data;

namespace WareFlow.Game
{
    /// <summary>
    /// The air round the vehicles (graphics round 7): what a yard full of lorries puts into it, drawn as soft, ragged puffs
    /// (Shaders/Puff.shader) that the wind carries off.
    ///  - Exhaust: a lorry's engine running shows as a faint wisp from under its chassis behind the cab, a grey puff as it
    ///    pulls away or puts its foot down, and in cold, damp air (rain, fog, snow, the night and the early morning) a
    ///    white plume of vapour that hangs in the air; the yard tractor's stack puffs upwards as it works. The lorries,
    ///    buses and vans on the road outside do the same as they pull off.
    ///  - Spray: on a wet road a moving vehicle throws a mist up from its rear wheels, more the faster it goes and the
    ///    wetter the road (in the rain most, less as the ground dries): the traffic on the road and the interstate trails
    ///    it, a lorry rolling through the yard a little.
    ///  - Dust: in a heatwave, off the parched yard behind a lorry and off the road behind the traffic.
    ///  - Vapour off the roof: in cold, damp air the plant's fans and vents breathe out white plumes.
    /// Puffs grow, rise a little (warm exhaust most), slow to the wind and fade; they are worked out on the CPU (a few
    /// hundred at a time, at most 1600) and drawn as one mesh of quads facing the camera, so they cost one draw. The
    /// Graphics setting's detail thins them (Balanced three quarters, Low half). Nothing is emitted or moves while the
    /// game is paused, and Reduced motion turns them off.
    /// </summary>
    public sealed partial class WorldView
    {
        struct Puff
        {
            public Vector3 p, v;
            public float age, life, size0, size1, alpha, seed, rise, drag, spin;
            public Color c;
        }

        /// <summary>Every vehicle's emitter state: where it was, how fast it went, how much is owed of each puff kind.</summary>
        sealed class Emitter
        {
            public Vector3 last;
            public bool seen;
            public float speed, accel, pullAway, exhaust, spray;
            public int frame;
        }

        const int PUFF_MAX = 1600;
        /// <summary>How far round the camera's look-at point (m) anything emits: further off a puff would be a pixel or two.</summary>
        const float EFFECTS_RANGE = 170;

        Puff[] puffs;
        int puffCount;
        Mesh puffMesh;
        MeshRenderer puffRenderer;
        Vector3[] puffVerts;
        Color[] puffCols;
        Vector4[] puffUvs;
        int[] puffTris;
        System.Random puffRng;
        readonly Dictionary<string, Emitter> truckEmitters = new Dictionary<string, Emitter>();
        readonly Dictionary<int, Emitter> trafficEmitters = new Dictionary<int, Emitter>();
        readonly Emitter tractorEmitter = new Emitter();
        readonly List<int> emitterGone = new List<int>();
        readonly List<string> emitterGoneIds = new List<string>();
        int effectsFrame;
        /// <summary>The world the puffs in the air belong to (a rebuild clears them).</summary>
        Transform puffsFor;

        /// <summary>The roof's plant: each fan and vent that breathes out (where, how much), from the shell (WorldBuilding), and the world it was built for.</summary>
        readonly List<(Vector3 at, float size)> roofPlant = new List<(Vector3, float)>();
        readonly List<float> roofPlantOwed = new List<float>();
        Transform roofPlantFor;

        /// <summary>A rooftop fan or vent that puffs a plume of vapour in cold, damp air (called as the shell is built).</summary>
        void RoofPlant(Vector3 at, float size)
        {
            if (roofPlantFor != staticRoot)
            {
                roofPlant.Clear();
                roofPlantOwed.Clear();
                roofPlantFor = staticRoot;
            }
            roofPlant.Add((at, size));
            roofPlantOwed.Add(0);
        }

        /// <summary>The bench's "puffs" switch (-wareflowBenchOff puffs): none are made, to measure what they cost.</summary>
        public static bool BenchNoPuffs;

        /// <summary>How many puffs are in the air now (for checks and the pictures' log).</summary>
        public int PuffCount => puffCount;

        /// <summary>Everything round here this frame (WorldView.Update, after the light and the weather).</summary>
        void UpdateGraphics7(Camera cam, DaylightState light, bool paused)
        {
            UpdateWind(sim.state, paused);
            UpdateEffects(cam, light, paused);
        }

        float PuffRand() => (float)puffRng.NextDouble();

        void EnsurePuffs()
        {
            if (puffs != null && puffRenderer != null) return;
            puffs = new Puff[PUFF_MAX];
            puffVerts = new Vector3[PUFF_MAX * 4];
            puffCols = new Color[PUFF_MAX * 4];
            puffUvs = new Vector4[PUFF_MAX * 4];
            puffTris = new int[PUFF_MAX * 6];
            for (int i = 0; i < PUFF_MAX; i++)
            {
                int v = i * 4, t = i * 6;
                puffTris[t] = v; puffTris[t + 1] = v + 1; puffTris[t + 2] = v + 2;
                puffTris[t + 3] = v; puffTris[t + 4] = v + 2; puffTris[t + 5] = v + 3;
            }
            puffRng = new System.Random(4711);
            puffMesh = new Mesh { name = "puffs", indexFormat = UnityEngine.Rendering.IndexFormat.UInt16 };
            puffMesh.MarkDynamic();
            var go = new GameObject("Puffs");
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = puffMesh;
            puffRenderer = go.AddComponent<MeshRenderer>();
            var mat = Resources.Load<Material>("WareFlowPuff");
            if (mat == null) Debug.LogWarning("WareFlow: no WareFlowPuff material in Resources; the exhaust and spray are not drawn.");
            puffRenderer.sharedMaterial = mat;
            puffRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            puffRenderer.receiveShadows = false;
            puffRenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            puffRenderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            puffRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            puffRenderer.enabled = false;
            puffCount = 0;
        }

        void AddPuff(Vector3 p, Vector3 v, float life, float size0, float size1, float alpha, Color c, float rise, float drag)
        {
            if (puffCount >= PUFF_MAX) return;
            puffs[puffCount++] = new Puff
            {
                p = p, v = v, age = 0, life = life * (0.85f + 0.3f * PuffRand()), size0 = size0, size1 = size1 * (0.85f + 0.3f * PuffRand()),
                alpha = alpha, seed = PuffRand(), rise = rise, drag = drag, spin = (PuffRand() - 0.5f) * 0.8f, c = c,
            };
        }

        void UpdateEffects(Camera cam, DaylightState light, bool paused)
        {
            EnsurePuffs();
            if (puffRenderer.sharedMaterial == null) return;
            // a new world (another site, a load): nothing carries over from the old one
            if (puffsFor != staticRoot)
            {
                puffsFor = staticRoot;
                puffCount = 0;
                truckEmitters.Clear();
                trafficEmitters.Clear();
                tractorEmitter.seen = false;
            }
            float dt = paused ? 0 : Mathf.Min(0.1f, Time.unscaledDeltaTime);
            effectsFrame++;
            bool on = !GameSettings.Calm && !BenchNoPuffs;
            if (!on) puffCount = 0;
            int detail = GraphicsQuality.Detail;
            float budget = detail >= 2 ? 1 : detail == 1 ? 0.75f : 0.5f;
            // the weather the puffs depend on: how wet the road is (standing water in the rain, less as it dries), how cold and
            // damp the air (the exhaust's vapour shows), how parched the ground (dust)
            float hour = (float)Format.HourOf(sim.state.time);
            float wetRoad = Mathf.Clamp01(wet * (0.35f + 0.65f * look.rain) * (1 - look.snow));
            float early = hour < 9 ? Mathf.Clamp01((9 - hour) / 3) : 0;
            float cold = Mathf.Clamp01(look.snow * 1.2f + look.fog * 0.7f + look.rain * 0.4f + light.night * 0.4f + early * 0.35f);
            float dusty = Mathf.Clamp01(look.heat * 1.5f) * (1 - Mathf.Clamp01(wet * 3));
            // the wind that carries them (the trees' and the flags': WorldWind)
            float dir = Mathf.PI * 0.12f + Mathf.Clamp(wind, -4, 4) * 0.05f;
            Vector3 windVel = new Vector3(Mathf.Cos(dir), 0, Mathf.Sin(dir)) * (0.8f + 4.5f * Mathf.Sqrt(WindSway));
            var rig = cam != null ? cam.GetComponent<CameraRig>() : null;
            Vector3 centre = rig != null ? rig.target : Vector3.zero;
            if (on && dt > 0)
            {
                EmitTrucks(dt, budget, wetRoad, cold, dusty, centre);
                EmitTractor(dt, budget, cold, centre);
                EmitTraffic(dt, budget, wetRoad, cold, dusty, centre);
                EmitRoofPlant(dt, budget, cold, centre);
            }
            // move them: each slows towards the wind, the warm ones rise, all grow and fade
            for (int i = 0; i < puffCount;)
            {
                ref var q = ref puffs[i];
                q.age += dt;
                if (q.age >= q.life)
                {
                    puffs[i] = puffs[--puffCount];
                    continue;
                }
                float k = 1 - Mathf.Exp(-q.drag * dt);
                q.v += (windVel - q.v) * k;
                q.v.y += q.rise * dt;
                q.p += q.v * dt;
                if (q.p.y < 0.1f)
                {
                    q.p.y = 0.1f;
                    if (q.v.y < 0) q.v.y = 0;
                }
                i++;
            }
            DrawPuffs(cam);
        }

        /// <summary>A vehicle's emitter for this frame: its speed and acceleration from where it was, and whether it just pulled away.</summary>
        static void Track(Emitter e, Vector3 at, float dt, int frame)
        {
            if (!e.seen || frame - e.frame > 2)
            {
                e.last = at;
                e.seen = true;
                e.speed = 0;
                e.accel = 0;
            }
            float jump = (at - e.last).magnitude;
            // a jump (a load, a fast-forward, a vehicle placed afresh) is no speed
            float sp = jump > 6 ? e.speed : jump / Mathf.Max(dt, 1e-3f);
            float was = e.speed;
            e.speed += (sp - e.speed) * Mathf.Min(1, dt * 6);
            e.accel += ((e.speed - was) / Mathf.Max(dt, 1e-3f) - e.accel) * Mathf.Min(1, dt * 4);
            if (was < 0.25f && e.speed >= 0.25f) e.pullAway = 1.4f;
            e.pullAway = Mathf.Max(0, e.pullAway - dt);
            e.last = at;
            e.frame = frame;
        }

        /// <summary>Puffs owed to an emitter's account (`acc`) at `rate` a second: how many to make this frame.</summary>
        static int Owed(ref float acc, float rate, float dt)
        {
            acc += rate * dt;
            int n = (int)acc;
            acc -= n;
            return Mathf.Min(n, 8);
        }

        void EmitTrucks(float dt, float budget, float wetRoad, float cold, float dusty, Vector3 centre)
        {
            var s = sim.state;
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!truckViews.TryGetValue(t.id, out var v) || v.body == null) continue;
                if (!truckEmitters.TryGetValue(t.id, out var e)) truckEmitters[t.id] = e = new Emitter();
                var body = v.body;
                Track(e, body.position, dt, effectsFrame);
                if ((body.position - centre).sqrMagnitude > EFFECTS_RANGE * EFFECTS_RANGE) continue;
                var spec = Sim.Config.Vehicles.TRUCK_SPECS[t.kind];
                float half = (float)spec.width / 2;
                bool van = t.kind == TruckKind.van;
                Vector3 vel = body.right * (e.speed * (t.motion != null && t.motion.reverse ? -1 : 1));
                // exhaust: behind the cab under the chassis, on the nearside, blowing out sideways and down
                if (TruckLampsOn(t))
                {
                    bool working = e.pullAway > 0 || e.accel > 0.35f;
                    float rate = (van ? 0.6f : 1) * budget * (working ? 9 : e.speed > 0.5f ? 2.5f + 4 * cold : 1.2f + 3 * cold);
                    int n = Owed(ref e.exhaust, rate, dt);
                    if (n > 0)
                    {
                        float back = van ? -1.6f : -(float)spec.links[0] * 0.55f;
                        var at = body.TransformPoint(new Vector3(back, 0.45f, half - 0.15f));
                        var jet = body.TransformDirection(new Vector3(-0.5f, -0.2f, 1.1f));
                        for (int i = 0; i < n; i++)
                        {
                            bool soot = working && PuffRand() < 0.6f;
                            float a = soot ? 0.5f + 0.15f * cold : 0.14f + 0.55f * cold;
                            var c = soot ? new Color(0.36f, 0.36f, 0.37f) : new Color(0.86f, 0.87f, 0.89f);
                            AddPuff(at + Random3(0.08f), vel * 0.8f + jet * (0.8f + 0.6f * PuffRand()), 1.6f + 2.4f * cold, van ? 0.25f : 0.35f, (van ? 1.4f : 2.1f) + 1.4f * cold, a, c, 0.35f + 0.25f * cold, 1.6f);
                        }
                    }
                }
                // spray off a wet yard and dust off a parched one, from the rear wheels (a trailer's axles when it has one)
                if (e.speed > 2.5f && (wetRoad > 0.12f || dusty > 0.15f))
                    WheelSpray(e, dt, budget, wetRoad, dusty, v.trailer != null ? v.trailer : body,
                        v.trailer != null ? -(float)spec.links[1] - 0.4f : -(float)spec.links[0], half, vel);
            }
            // forget the trucks that left
            emitterGoneIds.Clear();
            foreach (var kv in truckEmitters) if (!truckViews.ContainsKey(kv.Key)) emitterGoneIds.Add(kv.Key);
            foreach (var id in emitterGoneIds) truckEmitters.Remove(id);
        }

        /// <summary>Spray (or dust) from both sides of a wheel set at `back` metres along the part's x, `half` out each side.</summary>
        void WheelSpray(Emitter e, float dt, float budget, float wetRoad, float dusty, Transform part, float back, float half, Vector3 vel)
        {
            float fast = Mathf.Clamp01((e.speed - 2.5f) / 11);
            bool spray = wetRoad >= dusty;
            float amount = spray ? wetRoad : dusty;
            float rate = budget * amount * (spray ? 110 : 30) * fast * (0.35f + 0.65f * fast);
            int n = Owed(ref e.spray, rate, dt);
            for (int i = 0; i < n; i++)
            {
                float side = PuffRand() < 0.5f ? -1 : 1;
                var at = part.TransformPoint(new Vector3(back - PuffRand() * 0.6f, 0.35f, side * (half - 0.1f)));
                var outward = part.TransformDirection(new Vector3(0, 0, side)) * (0.8f + 0.8f * PuffRand());
                var v = vel * (0.55f + 0.2f * PuffRand()) + outward + Vector3.up * (0.9f + 0.9f * PuffRand());
                if (spray) AddPuff(at, v, 0.9f + 0.7f * fast, 0.3f, 1.2f + 1.4f * fast, 0.3f + 0.45f * amount * fast, new Color(0.86f, 0.88f, 0.9f), 0.1f, 2.4f);
                else AddPuff(at, v, 1.6f + fast, 0.4f, 2.2f + 1.8f * fast, 0.14f + 0.26f * amount * fast, new Color(0.69f, 0.63f, 0.52f), 0.05f, 1.8f);
            }
        }

        void EmitTractor(float dt, float budget, float cold, Vector3 centre)
        {
            var tv = tractorView;
            if (tv == null || tv.root == null)
            {
                tractorEmitter.seen = false;
                return;
            }
            var body = tv.body != null ? tv.body : tv.root;
            Track(tractorEmitter, body.position, dt, effectsFrame);
            if ((body.position - centre).sqrMagnitude > EFFECTS_RANGE * EFFECTS_RANGE) return;
            // the shunter's upright stack behind its cab: a steady wisp, a puff each time it pulls away or picks up speed
            bool working = tractorEmitter.pullAway > 0 || tractorEmitter.accel > 0.35f;
            float rate = budget * (working ? 8 : tractorEmitter.speed > 0.3f ? 2.5f + 3 * cold : 1 + 2 * cold);
            int n = Owed(ref tractorEmitter.exhaust, rate, dt);
            if (n <= 0) return;
            var at = body.TransformPoint(new Vector3(-0.45f, 3.45f, -0.95f));
            var vel = body.right * tractorEmitter.speed;
            for (int i = 0; i < n; i++)
            {
                bool soot = working && PuffRand() < 0.5f;
                float a = soot ? 0.5f + 0.12f * cold : 0.14f + 0.5f * cold;
                var c = soot ? new Color(0.34f, 0.34f, 0.35f) : new Color(0.86f, 0.87f, 0.89f);
                AddPuff(at + Random3(0.05f), vel * 0.7f + Vector3.up * (1.4f + PuffRand()), 1.4f + 2.2f * cold, 0.25f, 1.6f + 1.3f * cold, a, c, 0.5f, 1.4f);
            }
        }

        /// <summary>
        /// The plumes off the roof's plant in cold, damp air (snow, fog, rain, the night and the early morning): the fans
        /// blow warm, wet air up, and it shows as white vapour drifting downwind before it thins out. None while the roof
        /// is lifted away (the cutaway), or from a roof that is not the company's.
        /// </summary>
        void EmitRoofPlant(float dt, float budget, float cold, Vector3 centre)
        {
            if (roofPlantFor != staticRoot || cold < 0.3f || roofCut > 0.02f) return;
            float k = (cold - 0.3f) / 0.7f;
            for (int i = 0; i < roofPlant.Count; i++)
            {
                var (at, size) = roofPlant[i];
                if ((at - centre).sqrMagnitude > EFFECTS_RANGE * EFFECTS_RANGE) continue;
                float owed = roofPlantOwed[i];
                // (as many puffs a second from a small vent as from a fan, each smaller, so its plume runs on unbroken)
                int n = Owed(ref owed, budget * (2.8f + 4.5f * k), dt);
                roofPlantOwed[i] = owed;
                for (int j = 0; j < n; j++)
                    AddPuff(at + Random3(0.15f) * size, Vector3.up * (1.8f + PuffRand()) * size, 3.5f + 3f * k, 0.8f * size, (3.6f + 2.4f * k) * size, 0.28f + 0.4f * k, new Color(0.95f, 0.96f, 0.98f), 0.3f, 0.7f);
            }
        }

        void EmitTraffic(float dt, float budget, float wetRoad, float cold, float dusty, Vector3 centre)
        {
            bool wetOrDry = wetRoad > 0.12f || dusty > 0.15f;
            foreach (var tv in traffic)
            {
                if (tv.root == null || !tv.root.gameObject.activeInHierarchy) continue;
                var front = tv.root.position;
                if ((front - centre).sqrMagnitude > EFFECTS_RANGE * EFFECTS_RANGE) continue;
                if (!trafficEmitters.TryGetValue(tv.id, out var e)) trafficEmitters[tv.id] = e = new Emitter();
                // (the road's own speed: steady, so no tracking is needed for it)
                float was = e.speed;
                e.speed = tv.v;
                e.accel = tv.accel;
                if (was < 0.25f && e.speed >= 0.25f) e.pullAway = 1.2f;
                e.pullAway = Mathf.Max(0, e.pullAway - dt);
                e.frame = effectsFrame;
                float dirX = tv.lane.dir;
                var fwd = new Vector3(dirX, 0, 0);
                var vel = fwd * tv.v;
                bool heavy = TrafficModels.Lorry(tv.kind) || tv.kind == TrafficModels.Kind.bus;
                // a lorry, a bus or a van pulling off: a grey puff; a car's exhaust shows only as vapour in the cold
                if (heavy || tv.kind == TrafficModels.Kind.van || cold > 0.35f)
                {
                    bool working = e.pullAway > 0 || e.accel > 0.6f;
                    float rate = budget * (working && heavy ? 7 : (heavy ? 1.5f : 0.6f) * (0.3f + cold));
                    int n = Owed(ref e.exhaust, rate, dt);
                    var at = front - fwd * (tv.len - 0.3f) + new Vector3(0, 0.35f, -dirX * (tv.width / 2 - 0.3f));
                    for (int i = 0; i < n; i++)
                    {
                        bool soot = working && heavy && PuffRand() < 0.6f;
                        float a = soot ? 0.45f + 0.15f * cold : 0.1f + 0.5f * cold;
                        var c = soot ? new Color(0.36f, 0.36f, 0.37f) : new Color(0.86f, 0.87f, 0.89f);
                        AddPuff(at + Random3(0.06f), vel * 0.75f - fwd * (0.6f + PuffRand()), 1.4f + 1.8f * cold, 0.25f, (heavy ? 2 : 1.2f) + cold, a, c, 0.3f, 1.8f);
                    }
                }
                // spray (or dust) off both sides of its rear wheels (a car's rear axle about 0.9 m in from its back)
                if (wetOrDry && tv.v > 2.5f)
                    TrafficSpray(e, dt, budget, wetRoad, dusty, front - fwd * (tv.len - (heavy ? 1.6f : 0.9f)), fwd, tv.width / 2, vel, heavy);
            }
            // forget the vehicles that left the road
            emitterGone.Clear();
            foreach (var kv in trafficEmitters) if (effectsFrame - kv.Value.frame > 30) emitterGone.Add(kv.Key);
            foreach (var id in emitterGone) trafficEmitters.Remove(id);
        }

        void TrafficSpray(Emitter e, float dt, float budget, float wetRoad, float dusty, Vector3 axle, Vector3 fwd, float half, Vector3 vel, bool heavy)
        {
            float fast = Mathf.Clamp01((e.speed - 2.5f) / 22);
            bool spray = wetRoad >= dusty;
            float amount = spray ? wetRoad : dusty;
            float rate = budget * amount * (spray ? 100 : 24) * (heavy ? 1.6f : 1) * fast * (0.4f + 0.6f * fast);
            int n = Owed(ref e.spray, rate, dt);
            var side = new Vector3(0, 0, 1);
            for (int i = 0; i < n; i++)
            {
                float sgn = PuffRand() < 0.5f ? -1 : 1;
                var at = axle + side * (sgn * (half - 0.15f)) - fwd * (PuffRand() * 0.5f) + Vector3.up * 0.3f;
                var v = vel * (0.6f + 0.2f * PuffRand()) + side * (sgn * (0.6f + 0.8f * PuffRand())) + Vector3.up * (0.8f + PuffRand());
                float big = heavy ? 1.35f : 1;
                if (spray) AddPuff(at, v, 0.8f + 0.8f * fast, 0.3f, (1.1f + 1.5f * fast) * big, 0.3f + 0.45f * amount * fast, new Color(0.86f, 0.88f, 0.9f), 0.1f, 2.6f);
                else AddPuff(at, v, 1.4f + fast, 0.4f, (1.8f + 2f * fast) * big, 0.12f + 0.24f * amount * fast, new Color(0.69f, 0.63f, 0.52f), 0.05f, 2f);
            }
        }

        /// <summary>
        /// A test plume at a plan point (HudShot's "puffs:x:z"): a dozen big puffs in a column, white, grey and dark, so the
        /// pictures can tell the drawing from the emitting.
        /// </summary>
        public void TestPuffs(float x, float z)
        {
            EnsurePuffs();
            var at = W(x, 0, z);
            for (int i = 0; i < 12; i++)
            {
                var c = i % 3 == 0 ? new Color(0.9f, 0.9f, 0.92f) : i % 3 == 1 ? new Color(0.6f, 0.6f, 0.62f) : new Color(0.3f, 0.3f, 0.32f);
                AddPuff(at + new Vector3((i % 4) * 2.5f, 1 + (i / 4) * 2.5f, 0), Vector3.zero, 3, 2.5f, 3, 0.9f, c, 0, 0.1f);
            }
        }

        Vector3 Random3(float r) => new Vector3((PuffRand() - 0.5f) * 2 * r, (PuffRand() - 0.5f) * 2 * r, (PuffRand() - 0.5f) * 2 * r);

        /// <summary>The puffs into their mesh: each a quad facing the camera, turned a little as it drifts.</summary>
        void DrawPuffs(Camera cam)
        {
            if (puffCount == 0 || cam == null)
            {
                if (puffRenderer.enabled) puffRenderer.enabled = false;
                return;
            }
            var right = transform.InverseTransformDirection(cam.transform.right);
            var up = transform.InverseTransformDirection(cam.transform.up);
            for (int i = 0; i < puffCount; i++)
            {
                ref var q = ref puffs[i];
                float t = q.age / q.life;
                float grow = 1 - (1 - t) * (1 - t);
                float size = q.size0 + (q.size1 - q.size0) * grow;
                // in quickly, out slowly
                float a = q.alpha * Mathf.Min(1, t * 8) * Mathf.Pow(1 - t, 1.4f);
                float ang = q.seed * 6.2832f + q.spin * q.age;
                float cs = Mathf.Cos(ang) * size * 0.5f, sn = Mathf.Sin(ang) * size * 0.5f;
                var ax = right * cs + up * sn;
                var ay = -right * sn + up * cs;
                var p = transform.InverseTransformPoint(q.p);
                int v = i * 4;
                puffVerts[v] = p - ax - ay;
                puffVerts[v + 1] = p - ax + ay;
                puffVerts[v + 2] = p + ax + ay;
                puffVerts[v + 3] = p + ax - ay;
                var col = new Color(q.c.r, q.c.g, q.c.b, a);
                puffCols[v] = puffCols[v + 1] = puffCols[v + 2] = puffCols[v + 3] = col;
                puffUvs[v] = new Vector4(0, 0, t, q.seed);
                puffUvs[v + 1] = new Vector4(0, 1, t, q.seed);
                puffUvs[v + 2] = new Vector4(1, 1, t, q.seed);
                puffUvs[v + 3] = new Vector4(1, 0, t, q.seed);
            }
            const UnityEngine.Rendering.MeshUpdateFlags quiet = UnityEngine.Rendering.MeshUpdateFlags.DontValidateIndices | UnityEngine.Rendering.MeshUpdateFlags.DontRecalculateBounds;
            puffMesh.Clear(true);
            puffMesh.SetVertices(puffVerts, 0, puffCount * 4, quiet);
            puffMesh.SetColors(puffCols, 0, puffCount * 4, quiet);
            puffMesh.SetUVs(0, puffUvs, 0, puffCount * 4, quiet);
            puffMesh.SetIndices(puffTris, 0, puffCount * 6, MeshTopology.Triangles, 0, false);
            puffMesh.bounds = new Bounds(Vector3.zero, new Vector3(4000, 400, 4000));
            if (!puffRenderer.enabled) puffRenderer.enabled = true;
        }
    }
}
