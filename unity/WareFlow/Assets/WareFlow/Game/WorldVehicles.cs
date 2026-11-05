using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Data;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The trucks, the yard tractor and the forklifts in the world (the original `render/layers/vehicles.ts`): the
    /// procedural models of VehicleModels, placed every frame where the simulation has them between its last two ticks,
    /// the trailer on its kingpin, the roller shutter rolled up while a truck stands open at a dock, the forklift's
    /// carriage at its fork height, and every wheel rolled by the ground its vehicle covered and steered as it turns.
    /// </summary>
    public sealed partial class WorldView
    {
        sealed class Wheel
        {
            public Transform t;
            public WheelSpec spec;
        }

        sealed class TruckView
        {
            public Transform root, body, trailer, shutter, beam;
            public readonly List<Wheel> wheels = new List<Wheel>();
            public readonly List<Wheel> trailerWheels = new List<Wheel>();
            public float travel, trailerTravel;
            public Vector2 lastFront, lastKing;
            public float steer;
            public float lastHeading;
        }

        sealed class ForkliftView
        {
            public Transform root, mast, carriage, beam;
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

        static void AddWheels(Transform parent, List<WheelSpec> specs, List<Wheel> into)
        {
            foreach (var w in specs)
            {
                // a wheel's hub in the model's frame (the original's x along, z across) in Unity's (z mirrored)
                var pivot = new GameObject("wheel").transform;
                pivot.SetParent(parent, false);
                pivot.localPosition = new Vector3(w.x, w.r, -w.z);
                MeshChild(pivot, "tyre", VehicleModels.Wheel(w.r, w.w), VehicleMaterial());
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
            SyncForkliftModels(s, alpha, dt);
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
                v.body.localPosition = new Vector3(p0.x, 0, -p0.y);
                v.body.localRotation = Heading(h0);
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
                    v.trailer.localPosition = new Vector3(p1.x, 0, -p1.y);
                    v.trailer.localRotation = Heading(h1);
                    float km = (p1 - v.lastKing).magnitude;
                    if (km > 5) km = 0;
                    float kd = Vector2.Dot(p1 - v.lastKing, new Vector2(Mathf.Cos(h1), Mathf.Sin(h1))) >= 0 ? 1 : -1;
                    v.trailerTravel += kd * km;
                    v.lastKing = p1;
                    PoseWheels(v.trailerWheels, v.trailerTravel, 0);
                }
                // the shutter rolls up as the truck's doors open at a dock (a slat's depth stays)
                if (v.shutter != null) v.shutter.localScale = new Vector3(1, 1 - 0.93f * Mathf.Clamp01((float)t.doors), 1);
                // headlights after dark while it drives forwards
                bool beam = BeamsOn && t.motion != null && !t.motion.reverse;
                if (v.beam.gameObject.activeSelf != beam) v.beam.gameObject.SetActive(beam);
            }
            List<string> gone = null;
            foreach (var kv in truckViews) if (!seen.Contains(kv.Key)) (gone ??= new List<string>()).Add(kv.Key);
            if (gone != null)
                foreach (var id in gone)
                {
                    Drop(truckViews[id].root);
                    truckViews.Remove(id);
                }
        }

        TruckView MakeTruck(Truck t)
        {
            var c = Carriers.Carrier(t.carrierId);
            var m = VehicleModels.Truck(t.kind, c.accent, c.cab == CabColour.accent);
            var v = new TruckView();
            v.root = new GameObject(t.id).transform;
            v.root.SetParent(dynamicRoot, false);
            v.body = new GameObject("body").transform;
            v.body.SetParent(v.root, false);
            MeshChild(v.body, "shell", m.body, VehicleMaterial());
            AddWheels(v.body, m.wheels, v.wheels);
            v.beam = Beam(v.body, TruckBeam(t.kind));
            Transform carrier = v.body;
            if (m.trailer != null)
            {
                v.trailer = new GameObject("trailer").transform;
                v.trailer.SetParent(v.root, false);
                MeshChild(v.trailer, "shell", m.trailer, VehicleMaterial());
                AddWheels(v.trailer, m.trailerWheels, v.trailerWheels);
                carrier = v.trailer;
            }
            // the roller shutter, hung from the top of the rear opening (it rolls up by scaling towards there)
            var hang = new GameObject("shutter").transform;
            hang.SetParent(carrier, false);
            hang.localPosition = new Vector3(0, VehicleModels.ShutterTop(t.kind), 0);
            MeshChild(hang, "slats", m.shutter, VehicleMaterial());
            v.shutter = hang;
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
                MeshChild(v.root, "shell", m.body, VehicleMaterial());
                AddWheels(v.root, m.wheels, v.wheels);
                v.beam = Beam(v.root, TractorBeam());
                tractorView = v;
            }
            var f = Pt(y.pts, y.prevPts, 0, alpha);
            var r = Pt(y.pts, y.prevPts, 1, alpha);
            float h = Mathf.Atan2(f.y - r.y, f.x - r.x);
            var tv = tractorView;
            tv.root.localPosition = new Vector3(f.x, 0, -f.y);
            tv.root.localRotation = Heading(h);
            float moved = (f - tv.lastFront).magnitude;
            if (moved > 5) moved = 0;
            float dir = Vector2.Dot(f - tv.lastFront, new Vector2(Mathf.Cos(h), Mathf.Sin(h))) >= 0 ? 1 : -1;
            tv.travel += dir * moved;
            tv.steer = Steer(tv.steer, h, tv.lastHeading, moved, 2.9f, dt);
            bool lit = BeamsOn && y.speed > 0.05;
            if (tv.beam.gameObject.activeSelf != lit) tv.beam.gameObject.SetActive(lit);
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
                    MeshChild(v.root, "lamps", m.lamps, VehicleMaterial());
                    // the mast pivots at the foot of its uprights; the carriage's geometry is in the forklift's frame
                    v.mast = new GameObject("mast").transform;
                    v.mast.SetParent(v.root, false);
                    v.mast.localPosition = new Vector3(VehicleModels.MAST_X, VehicleModels.MAST_Y, 0);
                    MeshChild(v.mast, "uprights", m.mast, VehicleMaterial());
                    v.carriage = MeshChild(v.mast, "carriage", m.carriage, VehicleMaterial());
                    AddWheels(v.root, m.wheels, v.wheels);
                    v.beam = Beam(v.root, ForkliftBeam());
                    forkliftViews[f.id] = v;
                }
                float x = (float)(f.prevX + (f.x - f.prevX) * alpha);
                float z = (float)(f.prevZ + (f.z - f.prevZ) * alpha);
                double hd = f.prevHeading + MathUtil.WrapAngle(f.heading - f.prevHeading) * alpha;
                float fork = (float)(f.prevFork + (f.fork - f.prevFork) * alpha);
                v.root.localPosition = new Vector3(x, (float)FLOOR_Y, -z);
                v.root.localRotation = Heading(hd);
                v.carriage.localPosition = new Vector3(-VehicleModels.MAST_X, fork - VehicleModels.MAST_Y, 0);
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
                bool working = f.status != ForkliftStatus.idle && f.status != ForkliftStatus.charging && f.status != ForkliftStatus.broken;
                bool fb = BeamsOn && working;
                if (v.beam.gameObject.activeSelf != fb) v.beam.gameObject.SetActive(fb);
            }
            List<string> gone = null;
            foreach (var kv in forkliftViews) if (!seen.Contains(kv.Key)) (gone ??= new List<string>()).Add(kv.Key);
            if (gone != null)
                foreach (var id in gone)
                {
                    Drop(forkliftViews[id].root);
                    forkliftViews.Remove(id);
                }
        }
    }
}
