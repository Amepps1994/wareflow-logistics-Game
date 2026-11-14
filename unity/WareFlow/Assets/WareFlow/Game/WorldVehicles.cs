using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The trucks, the yard tractor and the forklifts in the world (the original `render/layers/vehicles.ts`): the
    /// procedural models of VehicleModels, placed every frame where the simulation has them between its last two ticks,
    /// the trailer on its kingpin, the roller shutter rolled up while a truck stands open at a dock, the forklift's
    /// carriage at its fork height on an inner mast rising at half its speed, and every wheel rolled by the ground its
    /// vehicle covered and steered as it turns. Lamps are lit (they glow after dark) while a vehicle runs and dark while it
    /// stands: a truck parked in staging or at its door, a forklift idle, charging or broken down.
    /// </summary>
    public sealed partial class WorldView
    {
        sealed class Wheel
        {
            public Transform t;
            public WheelSpec spec;
        }

        /// <summary>A vehicle part's lamps: the filter showing them and its lit and dark meshes (VehicleModels.LampSet), swapped as it starts and stops.</summary>
        sealed class LampView
        {
            public MeshFilter filter;
            public Mesh on, off;
            /// <summary>Whether the lit mesh shows (LampChild starts it dark): only a change touches the filter.</summary>
            bool lit;

            public void Set(bool value)
            {
                if (value == lit || filter == null) return;
                lit = value;
                filter.sharedMesh = value ? on : off;
            }
        }

        sealed class TruckView
        {
            public Transform root, body, trailer, shutter, beam, reverse, bay;
            /// <summary>The barn doors' hinges (curtain-siders and reefers; null on a box van) and the body they hang on (TrailerBodies).</summary>
            public Transform doorLeft, doorRight;
            public TrailerBody bodyStyle;
            public float doorsShown = -1;
            /// <summary>The shades on the ground: under the tractor unit (or the whole rigid truck) and under the trailer.</summary>
            public readonly List<Transform> shades = new List<Transform>();
            public MeshRenderer beacon;
            /// <summary>The lamps on the body, and on the trailer (null without one).</summary>
            public LampView lamps, trailerLamps;
            public readonly List<Wheel> wheels = new List<Wheel>();
            public readonly List<Wheel> trailerWheels = new List<Wheel>();
            public float travel, trailerTravel;
            public Vector2 lastFront, lastKing;
            public float steer;
            public float lastHeading;

            public void SetLamps(bool lit)
            {
                lamps?.Set(lit);
                trailerLamps?.Set(lit);
            }
        }

        sealed class ForkliftView
        {
            /// <summary>The mast (it tilts), the inner mast in it (it rises with the forks) and the carriage on that.</summary>
            public Transform root, mast, inner, carriage, beam, shade;
            public MeshRenderer beacon;
            public LampView lamps;
            public readonly List<Wheel> wheels = new List<Wheel>();
            public float travel;
            public Vector2 last;
            public float steer;
            public float lastHeading;
        }

        readonly Dictionary<string, TruckView> truckViews = new Dictionary<string, TruckView>();
        readonly Dictionary<string, ForkliftView> forkliftViews = new Dictionary<string, ForkliftView>();
        TruckView tractorView;

        static Material vehicleMat, vertexMat;

        /// <summary>Vehicle bodywork: the vertex-coloured material with a clear coat's sheen (the original's vehicleMaterial).</summary>
        public static Material VehicleMaterial()
        {
            if (vehicleMat != null) return vehicleMat;
            vehicleMat = MakeVertexMaterial("WareFlow vehicles", 0.58f, 0.12f);
            // the rain's rings on a roof ride with the vehicle (VertexLit)
            vehicleMat.SetFloat("_RippleFollow", 1);
            return vehicleMat;
        }

        /// <summary>Everything else built from vertex colours (the original's vertexColorMaterial).</summary>
        public static Material VertexMaterial()
        {
            if (vertexMat != null) return vertexMat;
            vertexMat = MakeVertexMaterial("WareFlow vertex colours", 0.3f, 0);
            return vertexMat;
        }

        static Material MakeVertexMaterial(string name, float smoothness, float metallic)
        {
            var baseMat = Resources.Load<Material>("WareFlowVertexLit");
            var shader = baseMat != null ? baseMat.shader : Shader.Find("WareFlow/VertexLit");
            if (shader == null)
            {
                Debug.LogWarning("WareFlow: the VertexLit shader is missing; vehicles draw in plain grey.");
                shader = Shader.Find("Universal Render Pipeline/Lit");
            }
            var m = new Material(shader) { name = name };
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", metallic);
            return m;
        }

        static Transform MeshChild(Transform parent, string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            r.receiveShadows = true;
            return go.transform;
        }

        /// <summary>MeshChild for a mesh built for this one object (never a shared, cached one): destroyed with it (OwnedMesh).</summary>
        static Transform OwnedChild(Transform parent, string name, Mesh mesh, Material mat) => OwnedMesh.Own(MeshChild(parent, name, mesh, mat), mesh);

        /// <summary>
        /// A vehicle part's shell with its lamps in its own mesh (VehicleModels.WithLamps: the body with the lamps dark,
        /// and lit), shown dark at first and swapped as it starts and stops, so the lamps cost no renderer of their own.
        /// </summary>
        static LampView ShellWithLamps(Transform parent, Mesh dark, Mesh lit)
        {
            var t = MeshChild(parent, "shell", dark, VehicleMaterial());
            return new LampView { filter = t.GetComponent<MeshFilter>(), on = lit, off = dark };
        }

        /// <summary>A vehicle part's lamps (cached meshes, shown dark at first), casting no shadow: the lenses are a few centimetres deep.</summary>
        static LampView LampChild(Transform parent, Mesh on, Mesh off)
        {
            var t = MeshChild(parent, "lamps", off, VehicleMaterial());
            t.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return new LampView { filter = t.GetComponent<MeshFilter>(), on = on, off = off };
        }

        /// <summary>
        /// Whether a truck's lamps are on: while it moves, comes up the road, waits at the gate or makes for and backs onto
        /// its dock, and as it leaves; off parked in staging or a queue and standing at its door.
        /// </summary>
        static bool TruckLampsOn(Truck t) => t.motion != null || t.status == TruckStatus.approaching || t.status == TruckStatus.waitingAtGate
            || t.status == TruckStatus.movingToDock || t.status == TruckStatus.docking || t.status == TruckStatus.leaving;

        static void AddWheels(Transform parent, List<WheelSpec> specs, List<Wheel> into)
        {
            foreach (var w in specs)
            {
                // a wheel's hub in the model's frame (the original's x along, z across) in Unity's (z mirrored)
                var pivot = new GameObject("wheel").transform;
                pivot.SetParent(parent, false);
                pivot.localPosition = new Vector3(w.x, w.r, -w.z);
                // three levels of detail, the wheel's face (its dish and nuts) to the outside
                var lods = new LOD[VehicleModels.WHEEL_LODS];
                for (int k = 0; k < lods.Length; k++)
                {
                    var r = MeshChild(pivot, k == 0 ? "tyre" : $"tyre lod{k}", VehicleModels.Wheel(w, w.z >= 0 ? 1 : -1, k), VehicleMaterial()).GetComponent<MeshRenderer>();
                    lods[k] = new LOD(VehicleModels.WHEEL_LOD_AT[k], new Renderer[] { r });
                }
                var group = pivot.gameObject.AddComponent<LODGroup>();
                group.SetLODs(lods);
                group.localReferencePoint = Vector3.zero;
                group.size = w.r * 2;
                into.Add(new Wheel { t = pivot, spec = w });
            }
        }

        /// <summary>Roll (and steer) a set of wheels: spin by the distance covered, steered ones turned by `steer` (degrees).</summary>
        static void PoseWheels(List<Wheel> wheels, float travel, float steer)
        {
            foreach (var w in wheels)
            {
                float spin = -travel / w.spec.r * Mathf.Rad2Deg;
                w.t.localRotation = Quaternion.Euler(0, w.spec.steer ? steer : 0, 0) * Quaternion.Euler(0, 0, spin);
            }
        }

        /// <summary>Unity's rotation for a plan heading (radians from +x towards the south) of a model built facing +x.</summary>
        static Quaternion Heading(double h) => Quaternion.Euler(0, (float)(h * Mathf.Rad2Deg), 0);

        void ClearVehicles()
        {
            truckViews.Clear();
            signalViews.Clear();
            drivers.Clear();
            forkliftViews.Clear();
            tractorView = null;
        }

        void Drop(Transform t)
        {
            if (t == null) return;
            if (Application.isPlaying) Destroy(t.gameObject);
            else DestroyImmediate(t.gameObject);
        }

        void SyncVehicles(GameState s, float alpha)
        {
            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            SyncTruckModels(s, alpha, dt);
            SyncTractor(s, alpha, dt);
            BeginSpots();
            BeginRedZones();
            SyncForkliftModels(s, alpha, dt);
            EndSpots();
            EndRedZones();
            SyncGateArms(s);
        }

        static Vector2 Lerp2(Vec2 a, Vec2 b, float t) => new Vector2((float)(a.x + (b.x - a.x) * t), (float)(a.z + (b.z - a.z) * t));

        static Vector2 Pt(List<Vec2> pts, List<Vec2> prev, int i, float alpha) => Lerp2(i < prev.Count ? prev[i] : pts[i], pts[i], alpha);

        /// <summary>The steer a turning vehicle shows (degrees): its heading's rate over the distance it covered, eased.</summary>
        static float Steer(float was, float heading, float lastHeading, float moved, float wheelbase, float dt)
        {
            float dh = Mathf.DeltaAngle(lastHeading * Mathf.Rad2Deg, heading * Mathf.Rad2Deg) * Mathf.Deg2Rad;
            float want = moved > 1e-3f ? Mathf.Clamp(Mathf.Atan(dh * wheelbase / moved) * Mathf.Rad2Deg, -35, 35) : was;
            return Mathf.Lerp(was, want, 1 - Mathf.Exp(-8 * dt));
        }

        void SyncTruckModels(GameState s, float alpha, float dt)
        {
            seen.Clear();
            BeginTrailerSounds();
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!t.spawned || t.pts.Count < 2 || t.status == TruckStatus.inTransit || t.status == TruckStatus.completed) continue;
                seen.Add(t.id);
                if (!truckViews.TryGetValue(t.id, out var v))
                {
                    v = MakeTruck(t);
                    truckViews[t.id] = v;
                }
                var p0 = Pt(t.pts, t.prevPts, 0, alpha);
                var p1 = Pt(t.pts, t.prevPts, 1, alpha);
                float h0 = Mathf.Atan2(p0.y - p1.y, p0.x - p1.x);
                bool rolling = t.motion != null && t.speed > 0.1;
                float bob = rolling ? Mathf.Sin(Time.unscaledTime * 18 + p0.x) * TRUCK_BOB : 0;
                v.body.localPosition = new Vector3(p0.x, bob, -p0.y);
                v.body.localRotation = Heading(h0);
                var tspec = Sim.Config.Vehicles.TRUCK_SPECS[t.kind];
                if (v.trailer == null)
                {
                    float mid = (float)(tspec.frontOverhang - tspec.length / 2);
                    PlaceShade(v.shades[0], p0.x + Mathf.Cos(h0) * mid, p0.y + Mathf.Sin(h0) * mid, h0);
                }
                // reverse lights blink while it backs up (300 ms on, 300 off)
                bool rev = t.motion != null && t.motion.reverse && Mathf.FloorToInt(Time.unscaledTime / 0.3f) % 2 == 0;
                if (v.reverse.gameObject.activeSelf != rev) v.reverse.gameObject.SetActive(rev);
                float moved = (p0 - v.lastFront).magnitude;
                if (moved > 5) moved = 0;
                float dir = Vector2.Dot(p0 - v.lastFront, new Vector2(Mathf.Cos(h0), Mathf.Sin(h0))) >= 0 ? 1 : -1;
                v.travel += dir * moved;
                var spec = Sim.Config.Vehicles.TRUCK_SPECS[t.kind];
                v.steer = Steer(v.steer, h0, v.lastHeading, moved, (float)spec.links[0], dt);
                v.lastFront = p0;
                v.lastHeading = h0;
                PoseWheels(v.wheels, v.travel, v.steer);
                if (v.trailer != null && t.pts.Count >= 3)
                {
                    var p2 = Pt(t.pts, t.prevPts, 2, alpha);
                    float h1 = Mathf.Atan2(p1.y - p2.y, p1.x - p2.x);
                    float tbob = rolling ? Mathf.Sin(Time.unscaledTime * 18 + p1.x + 1.7f) * TRUCK_BOB : 0;
                    v.trailer.localPosition = new Vector3(p1.x, tbob, -p1.y);
                    v.trailer.localRotation = Heading(h1);
                    float tractorMid = (float)(tspec.frontOverhang - tspec.links[0]) / 2;
                    PlaceShade(v.shades[0], p0.x + Mathf.Cos(h0) * tractorMid, p0.y + Mathf.Sin(h0) * tractorMid, h0);
                    float tl = (float)(tspec.links[1] + tspec.rearOverhang + 1.25);
                    float trailerMid = 1.25f - tl / 2;
                    PlaceShade(v.shades[1], p1.x + Mathf.Cos(h1) * trailerMid, p1.y + Mathf.Sin(h1) * trailerMid, h1);
                    float km = (p1 - v.lastKing).magnitude;
                    if (km > 5) km = 0;
                    float kd = Vector2.Dot(p1 - v.lastKing, new Vector2(Mathf.Cos(h1), Mathf.Sin(h1))) >= 0 ? 1 : -1;
                    v.trailerTravel += kd * km;
                    v.lastKing = p1;
                    PoseWheels(v.trailerWheels, v.trailerTravel, 0);
                }
                // the shutter rolls up as the truck's doors open at a dock (a slat's depth stays)
                if (v.shutter != null) v.shutter.localScale = new Vector3(1, 1 - 0.93f * Mathf.Clamp01((float)t.doors), 1);
                // barn doors swung back against the sides before it backs onto a door, shut once it is clear (TrailerBodies)
                if (v.doorLeft != null) PoseBarnDoors(v, TrailerBodies.DoorsOpen(t, v.bodyStyle, s.time));
                NoteFridge(v, t, s.time);
                // headlights after dark while it drives forwards
                bool beam = BeamsOn && t.motion != null && !t.motion.reverse;
                if (v.beam.gameObject.activeSelf != beam) v.beam.gameObject.SetActive(beam);
                v.SetLamps(TruckLampsOn(t));
                // brake lights, indicators and the body on its springs (WorldVehicleSignals)
                SyncSignals(v, t, s.time);
            }
            List<string> gone = null;
            foreach (var kv in truckViews) if (!seen.Contains(kv.Key)) (gone ??= new List<string>()).Add(kv.Key);
            if (gone != null)
                foreach (var id in gone)
                {
                    Drop(truckViews[id].root);
                    foreach (var sh in truckViews[id].shades) Drop(sh);
                    truckViews.Remove(id);
                    signalViews.Remove(id);
                }
        }

        TruckView MakeTruck(Truck t)
        {
            var c = Carriers.Carrier(t.carrierId);
            // each truck keeps its own dirt level (from its id), its livery weathered to match
            int dirt = VehicleModels.DirtOf(t.id);
            // its body from what it carries: a reefer for frozen goods, curtain-siders and box vans (TrailerBodies)
            var load = TrailerBodies.LoadOf(sim?.state, t);
            var bodyStyle = TrailerBodies.BodyOf(t.kind, t.carrierId, t.id, load);
            var m = VehicleModels.Truck(t.kind, c.accent, c.cab == CabColour.accent, dirt, bodyStyle);
            var v = new TruckView { bodyStyle = m.bodyStyle };
            v.root = new GameObject(t.id).transform;
            v.root.SetParent(dynamicRoot, false);
            v.body = new GameObject("body").transform;
            v.body.SetParent(v.root, false);
            if (m.trailer != null)
            {
                v.trailer = new GameObject("trailer").transform;
                v.trailer.SetParent(v.root, false);
            }
            // the shells ride on their springs (WorldVehicleSignals); the wheels stay on the ground
            var sg = MakeSignals(v.body, v.trailer, t.kind);
            signalViews[t.id] = sg;
            v.lamps = ShellWithLamps(sg.sprung, m.body, m.bodyLit);
            // the cab's glass, its inside and the driver at the wheel (real-world pass 8: WorldCabs)
            AddCab(t, sg.sprung, m);
            AddWheels(v.body, m.wheels, v.wheels);
            v.beam = Beam(sg.sprung, TruckBeam(t.kind));
            var spec = Sim.Config.Vehicles.TRUCK_SPECS[t.kind];
            float rearX;
            if (m.trailer != null)
            {
                v.shades.Add(GroundShade((float)(spec.links[0] + spec.frontOverhang + 1), (float)spec.width));
                v.shades.Add(GroundShade((float)(spec.links[1] + spec.rearOverhang + 1.25), (float)spec.width));
                rearX = (float)-(spec.links[1] + spec.rearOverhang) - 0.05f;
            }
            else
            {
                v.shades.Add(GroundShade((float)spec.length, (float)spec.width));
                rearX = (float)-(spec.links[0] + spec.rearOverhang) - 0.05f;
            }
            Transform carrier = sg.sprung;
            if (m.trailer != null)
            {
                v.trailerLamps = ShellWithLamps(sg.trailerSprung, m.trailer, m.trailerLit);
                AddWheels(v.trailer, m.trailerWheels, v.trailerWheels);
                carrier = sg.trailerSprung;
            }
            bool barn = m.shutter == null;
            if (!barn)
            {
                // the roller shutter, hung from the top of the rear opening (it rolls up by scaling towards there)
                var hang = new GameObject("shutter").transform;
                hang.SetParent(carrier, false);
                hang.localPosition = new Vector3(0, VehicleModels.ShutterTop(t.kind), 0);
                MeshChild(hang, "slats", m.shutter, VehicleMaterial());
                v.shutter = hang;
            }
            else AddBarnDoors(v, carrier, t.kind, m);
            // the plain orange plates of a load of dangerous goods, front and rear (TrailerBodies)
            if (load.hazard) AddAdrPlates(sg.sprung, carrier, t.kind);
            // the reverse light bar at the very back (with barn doors, on the light bar under the floor)
            var (_, bed) = BoxRearOf(t.kind);
            v.reverse = barn ? ReverseLight(carrier, rearX - 0.02f, bed - 0.17f, (float)spec.width * 0.36f)
                : ReverseLight(carrier, rearX, m.trailer != null ? 1.55f : 1.3f, (float)spec.width);
            // the carrier's livery on the box's sides (WorldLivery)
            AddLivery(carrier, t.kind, c, dirt);
            // brake lights and indicators on the shells (WorldVehicleSignals; under the floor behind barn doors)
            AddSignalLamps(sg, t.kind, barn);
            return v;
        }

        void SyncTractor(GameState s, float alpha, float dt)
        {
            var y = s.yard?.tractor;
            if (y == null || y.pts.Count < 2)
            {
                if (tractorView != null)
                {
                    Drop(tractorView.root);
                    foreach (var sh in tractorView.shades) Drop(sh);
                    Drop(tractorView.bay);
                    tractorView = null;
                }
                return;
            }
            if (tractorView == null)
            {
                var m = VehicleModels.Tractor();
                var v = new TruckView();
                v.root = new GameObject(y.id).transform;
                v.root.SetParent(dynamicRoot, false);
                v.body = v.root;
                v.lamps = ShellWithLamps(v.root, m.body, m.bodyLit);
                AddTractorCab(v.root, m);
                AddWheels(v.root, m.wheels, v.wheels);
                v.beam = Beam(v.root, TractorBeam());
                v.shades.Add(GroundShade(TRACTOR_LEN, (float)YardSystem.TRACTOR.width));
                v.beacon = Beacon(v.root, 0.13f, new Vector3(-0.15f, 3.03f, -0.6f));
                v.bay = TractorBay();
                tractorView = v;
            }
            var f = Pt(y.pts, y.prevPts, 0, alpha);
            var r = Pt(y.pts, y.prevPts, 1, alpha);
            float h = Mathf.Atan2(f.y - r.y, f.x - r.x);
            var tv = tractorView;
            // on a leg and rolling: a few millimetres of ride, its beacon and its headlights
            bool tMoving = y.leg != null && y.speed > 0.05;
            float tBob = tMoving ? Mathf.Sin(Time.unscaledTime * 30 + f.x) * 0.008f : 0;
            tv.root.localPosition = new Vector3(f.x, tBob, -f.y);
            tv.root.localRotation = Heading(h);
            float moved = (f - tv.lastFront).magnitude;
            if (moved > 5) moved = 0;
            float dir = Vector2.Dot(f - tv.lastFront, new Vector2(Mathf.Cos(h), Mathf.Sin(h))) >= 0 ? 1 : -1;
            tv.travel += dir * moved;
            tv.steer = Steer(tv.steer, h, tv.lastHeading, moved, 2.9f, dt);
            PlaceShade(tv.shades[0], f.x + Mathf.Cos(h) * TRACTOR_MID, f.y + Mathf.Sin(h) * TRACTOR_MID, h);
            bool working = tMoving || y.status == TractorStatus.assisting;
            SetBeacon(tv.beacon, working && Mathf.FloorToInt(Time.unscaledTime * 2.5f) % 2 == 0);
            bool lit = BeamsOn && tMoving;
            if (tv.beam.gameObject.activeSelf != lit) tv.beam.gameObject.SetActive(lit);
            tv.SetLamps(working);
            tv.lastFront = f;
            tv.lastHeading = h;
            PoseWheels(tv.wheels, tv.travel, tv.steer);
        }

        void SyncForkliftModels(GameState s, float alpha, float dt)
        {
            seen.Clear();
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                seen.Add(f.id);
                if (!forkliftViews.TryGetValue(f.id, out var v))
                {
                    var m = VehicleModels.Forklift();
                    v = new ForkliftView();
                    v.root = new GameObject(f.id).transform;
                    v.root.SetParent(dynamicRoot, false);
                    MeshChild(v.root, "body", m.body, VehicleMaterial());
                    v.lamps = LampChild(v.root, m.lamps, m.lampsDark);
                    v.beacon = Beacon(v.root, 0.11f, new Vector3(-0.7f, VehicleModels.FORKLIFT_GUARD_Y + 0.27f, 0));
                    v.shade = GroundShade(2.6f, 1.2f);
                    // the mast pivots at the foot of its uprights, the inner mast slides up inside them (both built in the
                    // mast's frame); the carriage's geometry is in the forklift's frame
                    v.mast = new GameObject("mast").transform;
                    v.mast.SetParent(v.root, false);
                    v.mast.localPosition = new Vector3(VehicleModels.MAST_X, VehicleModels.MAST_Y, 0);
                    MeshChild(v.mast, "uprights", m.mast, VehicleMaterial());
                    v.inner = MeshChild(v.mast, "inner mast", m.inner, VehicleMaterial());
                    // its thin channels' shadow is worth a draw in every cascade only at the finest world detail
                    if (GraphicsQuality.Detail < 2) v.inner.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    v.carriage = MeshChild(v.mast, "carriage", m.carriage, VehicleMaterial());
                    AddWheels(v.root, m.wheels, v.wheels);
                    v.beam = Beam(v.root, ForkliftBeam());
                    forkliftViews[f.id] = v;
                }
                float x = (float)(f.prevX + (f.x - f.prevX) * alpha);
                float z = (float)(f.prevZ + (f.z - f.prevZ) * alpha);
                double hd = f.prevHeading + MathUtil.WrapAngle(f.heading - f.prevHeading) * alpha;
                float fork = (float)(f.prevFork + (f.fork - f.prevFork) * alpha);
                // a little vibration when moving
                float ride = f.speed > 0.2 ? Mathf.Sin(Time.unscaledTime * 40 + x) * FORKLIFT_BOB : 0;
                v.root.localPosition = new Vector3(x, (float)FLOOR_Y + ride, -z);
                v.root.localRotation = Heading(hd);
                // tilted back while it carries a load, level to pick up and set down (in sim time: a pause holds it)
                v.mast.localRotation = Quaternion.Euler(0, 0, MastTilt(f, s.time) * Mathf.Rad2Deg);
                float fh = (float)hd;
                PlaceShade(v.shade, x - Mathf.Cos(fh) * 0.05f, z - Mathf.Sin(fh) * 0.05f, fh, (float)FLOOR_Y + 0.03f);
                bool atWork = f.status != ForkliftStatus.idle && f.status != ForkliftStatus.charging && f.status != ForkliftStatus.broken;
                // the fault flash is for a breakdown: one standing for its booked service is off, like one parked
                bool fault = f.status == ForkliftStatus.broken && !Maintenance.InService(s, f);
                SetBeacon(v.beacon, fault ? Mathf.FloorToInt(Time.unscaledTime * 3) % 2 == 0 : atWork && Mathf.FloorToInt(Time.unscaledTime * 2.5f) % 2 == 0);
                // the work and tail lamps glow after dark while it works (the lit mesh's glow tags; the night scales them)
                v.lamps.Set(atWork);
                // the blue spot ahead while it drives forwards, behind while it reverses
                double mxs = f.x - f.prevX, mzs = f.z - f.prevZ;
                if (f.speed > SPOT_MIN_SPEED && mxs * mxs + mzs * mzs > 1e-8 && f.status != ForkliftStatus.broken)
                {
                    float along = mxs * Math.Cos(hd) + mzs * Math.Sin(hd) >= 0 ? SPOT_AHEAD : SPOT_BEHIND;
                    Spot(x + Mathf.Cos(fh) * along, z + Mathf.Sin(fh) * along, fh);
                }
                // the red zone lights either side while it is in use (WorldVehicleSignals)
                if (atWork && f.status != ForkliftStatus.broken) RedZone(x, z, fh);
                v.carriage.localPosition = new Vector3(-VehicleModels.MAST_X, fork - VehicleModels.MAST_Y, 0);
                // the inner mast at half the carriage's lift, so the carriage always rides on its rails
                v.inner.localPosition = new Vector3(0, VehicleModels.InnerLift(fork), 0);
                var p = new Vector2(x, z);
                float moved = (p - v.last).magnitude;
                if (moved > 5) moved = 0;
                float dir = Vector2.Dot(p - v.last, new Vector2(Mathf.Cos((float)hd), Mathf.Sin((float)hd))) >= 0 ? 1 : -1;
                v.travel += dir * moved;
                // a counterbalance truck steers with its rear axle: the opposite way to the turn
                v.steer = Steer(v.steer, (float)hd, v.lastHeading, moved, 1.2f, dt);
                v.last = p;
                v.lastHeading = (float)hd;
                PoseWheels(v.wheels, v.travel, -v.steer);
                // the lamps on the guard light the floor ahead while it works, after dark
                bool fb = BeamsOn && atWork;
                if (v.beam.gameObject.activeSelf != fb) v.beam.gameObject.SetActive(fb);
            }
            List<string> gone = null;
            foreach (var kv in forkliftViews) if (!seen.Contains(kv.Key)) (gone ??= new List<string>()).Add(kv.Key);
            if (gone != null)
                foreach (var id in gone)
                {
                    Drop(forkliftViews[id].shade);
                    mastTilt.Remove(id);
                    Drop(forkliftViews[id].root);
                    forkliftViews.Remove(id);
                }
        }
    }
}
