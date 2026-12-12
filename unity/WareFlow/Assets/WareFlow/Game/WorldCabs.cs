using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;

namespace WareFlow.Game
{
    /// <summary>
    /// Drivers at the wheel (real-world pass 8, November 2026; drawn only, the simulation is untouched). Every cab's windows
    /// are see-through now (VehicleModels.Cab, CabInteriors), so a lorry coming up the road, backing onto a door or waiting
    /// in the bays has someone in it: the same driver who climbs down at the door (WorldDrivers: the same face, hair and
    /// hi-vis vest), sitting with their hands on the wheel. Backing onto a door they look from one mirror to the other;
    /// on the move their eyes are on the road with a look at a mirror now and then; standing, they look down at the
    /// paperwork or their phone and about. While the driver is out at the door the cab is empty. The yard tractor has
    /// its shunter at the wheel, and on the road every car, lorry, bus and gritter has a driver (TrafficModels); a staff
    /// car parked in its bay is empty.
    ///
    /// The drivers are posed once and baked into plain meshes (no rig to move each frame): the body, and the head on its
    /// own about the neck so it can turn. A cab's inside and its driver draw only when the cab is a few per cent of the
    /// screen high (a LODGroup), so the far trucks cost nothing more than their glass.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>How much of what lies behind the cab glass it hides (the tint and the sky's reflection take the rest).</summary>
        const float CAB_GLASS_OPACITY = 0.55f;
        /// <summary>The screen height (a share of the screen) of a cab under which its inside and driver are not drawn.</summary>
        const float CAB_INSIDE_LOD = 0.035f;

        static Material cabGlassMat;
        static Material[] trafficMats;

        /// <summary>
        /// The vehicles' windows: see-through, glossy, writing no depth (so what is inside shows through), with no rain or
        /// snow of their own on them (the weather's wet and white would read as fog on the glass).
        /// </summary>
        public static Material CabGlassMaterial()
        {
            if (cabGlassMat != null) return cabGlassMat;
            cabGlassMat = SeeThroughMaterial("WareFlow cab glass", 0.92f, 0, CAB_GLASS_OPACITY, false);
            cabGlassMat.SetFloat("_Weather", 0);
            return cabGlassMat;
        }

        /// <summary>The road's vehicles' materials, one for each of TrafficModels' submeshes: the body, the cab's inside and driver, the glass.</summary>
        static Material[] TrafficMaterials()
        {
            if (trafficMats == null || trafficMats[0] == null || trafficMats[1] == null || trafficMats[2] == null)
                trafficMats = new[] { VehicleMaterial(), PeopleMaterial(), CabGlassMaterial() };
            return trafficMats;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The drivers, posed once and baked

        sealed class SeatedMeshes
        {
            /// <summary>Everything but the head; the head about its neck (in the head bone's frame); and the two together (for one-mesh vehicles).</summary>
            public Mesh body, head, whole;
            /// <summary>The neck (the head bone's joint) and its turn, posed, in the person's frame.</summary>
            public Vector3 neck;
            public Quaternion neckRot;
        }

        static readonly Dictionary<string, SeatedMeshes> seatedMeshes = new Dictionary<string, SeatedMeshes>();

        /// <summary>
        /// A person seated at a wheel (WorldPeople's driver pose: hips on the seat, hands at a quarter to three) baked into
        /// still meshes in Unity's frame of the person (facing +x, origin HIP under the hips), with their accessories left
        /// out. Cached by their clothes, looks and detail.
        /// </summary>
        static SeatedMeshes Seated(string vest, string skin, string hair, int style, string trousers, int lod)
        {
            string key = $"{vest}:{skin}:{hair}:{style}:{trousers}:{lod}";
            if (seatedMeshes.TryGetValue(key, out var hit) && hit.body != null) return hit;
            var src = PersonMesh(vest, skin, hair, false, style, lod, false, trousers);
            // the rig, posed as a driver, on bones of its own that are thrown away once read
            var root = new GameObject("seated pose") { hideFlags = HideFlags.HideAndDontSave }.transform;
            var v = new PersonView { root = root };
            for (int i = 0; i < BONES; i++)
            {
                var t = new GameObject(BONE_NAME[i]) { hideFlags = HideFlags.HideAndDontSave }.transform;
                int p = BONE_PARENT[i];
                t.SetParent(p < 0 ? root : v.bones[p], false);
                t.localPosition = U(BONE_AT[i]) - (p < 0 ? Vector3.zero : U(BONE_AT[p]));
                v.bones[i] = t;
            }
            Pose(v, false, true, true, false, false, null, 0, 0);
            var bind = BindPoses();
            var mats = new Matrix4x4[BONES];
            for (int i = 0; i < BONES; i++) mats[i] = root.worldToLocalMatrix * v.bones[i].localToWorldMatrix * bind[i];
            int head = (int)B.head;
            var o = new SeatedMeshes
            {
                neck = root.InverseTransformPoint(v.bones[head].position),
                neckRot = Quaternion.Inverse(root.rotation) * v.bones[head].rotation,
            };
            if (Application.isPlaying) Object.Destroy(root.gameObject);
            else Object.DestroyImmediate(root.gameObject);
            // each triangle onto its bone's posed place (the head's kept in its own frame), the accessories' left out
            var pos = src.vertices;
            var nrm = src.normals;
            var col = src.colors;
            var uv = new List<Vector2>();
            src.GetUVs(0, uv);
            var bw = src.boneWeights;
            var tri = src.triangles;
            var parts = new[] { new BakePart(), new BakePart() };
            for (int k = 0; k < tri.Length; k += 3)
            {
                int bone = bw[tri[k]].boneIndex0;
                if (bone >= (int)B.scanner) continue;
                bool isHead = bone == head;
                var part = parts[isHead ? 1 : 0];
                for (int j = 0; j < 3; j++)
                {
                    int src0 = tri[k + j];
                    if (!part.map.TryGetValue(src0, out int at))
                    {
                        at = part.v.Count;
                        part.map[src0] = at;
                        var m = isHead ? bind[head] : mats[bw[src0].boneIndex0];
                        part.v.Add(m.MultiplyPoint3x4(pos[src0]));
                        part.n.Add(m.MultiplyVector(nrm[src0]).normalized);
                        part.c.Add(col.Length == pos.Length ? col[src0] : Color.white);
                        part.uv.Add(uv.Count == pos.Length ? uv[src0] : Vector2.zero);
                    }
                    part.t.Add(at);
                }
            }
            o.body = parts[0].Build($"seated {key}");
            o.head = parts[1].Build($"seated head {key}");
            o.whole = new Mesh { name = $"seated whole {key}" };
            o.whole.CombineMeshes(new[]
            {
                new CombineInstance { mesh = o.body, transform = Matrix4x4.identity },
                new CombineInstance { mesh = o.head, transform = Matrix4x4.TRS(o.neck, o.neckRot, Vector3.one) },
            }, true, true);
            o.whole.RecalculateBounds();
            seatedMeshes[key] = o;
            return o;
        }

        sealed class BakePart
        {
            public readonly Dictionary<int, int> map = new Dictionary<int, int>();
            public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            public readonly List<Color> c = new List<Color>();
            public readonly List<Vector2> uv = new List<Vector2>();
            public readonly List<int> t = new List<int>();

            public Mesh Build(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(v);
                m.SetNormals(n);
                m.SetColors(c);
                m.SetUVs(0, uv);
                m.SetTriangles(t, 0);
                m.RecalculateBounds();
                return m;
            }
        }

        /// <summary>A bus driver's uniform jacket (people in their own cars wear the townsfolk's jackets and trousers: WorldTownsfolk).</summary>
        const string BUS_JACKET = "#22325a";

        /// <summary>
        /// A driver on the road, baked whole for a one-mesh vehicle (TrafficModels): `look` picks the face, hair and style;
        /// `civ` dresses them in their own clothes (a car, a bus: look 99 is the bus company's uniform), otherwise in a lorry
        /// driver's hi-vis vest. The lighter mesh (the road's vehicles are seen from further off).
        /// </summary>
        internal static Mesh RoadDriver(int look, bool civ)
        {
            int n = look & 0xffff;
            string skin = SKIN_TONES[People.PersonHash(0x51ed27, n) % (uint)SKIN_TONES.Length];
            string hair = HAIR_COLORS[People.PersonHash(0x2c6b1f, n) % (uint)HAIR_COLORS.Length];
            int style = (int)(People.PersonHash(0x6a09e6, n) % 4u);
            if (!civ) return Seated(DRIVER_VEST, skin, hair, style, null, 1).whole;
            string jacket = look == 99 ? BUS_JACKET : JACKETS[People.PersonHash(0x1f83d9, n) % (uint)JACKETS.Length];
            string legs = LEGS[People.PersonHash(0x5be0cd, n) % (uint)LEGS.Length];
            return Seated(jacket, skin, hair, style, legs, 1).whole;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The site's trucks and the yard tractor

        sealed class CabView
        {
            /// <summary>The cab's inside and its driver (under a LODGroup), the driver (hidden while they are out at the door), their head.</summary>
            public Transform inside, driver, head;
            public Quaternion neckRot;
            public float yaw, pitch;
            public int seed;
            /// <summary>Last frame: whether the driver was out at the door, the truck stood on a door, and whether this cab has been seen yet (no sounds on its first frame).</summary>
            public bool wasOut, docked, seen;
        }

        readonly Dictionary<string, CabView> cabViews = new Dictionary<string, CabView>();

        /// <summary>This frame's engines switched off (a lorry stopping on its door) and started (its driver back in to leave), where the cab is: GameAudioReal8 plays them.</summary>
        public readonly List<(Vector3 at, bool start)> engineCalls = new List<(Vector3, bool)>();
        CabView tractorCab;

        static Transform QuietChild(Transform parent, string name, Mesh mesh, Material mat)
        {
            var t = MeshChild(parent, name, mesh, mat);
            t.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return t;
        }

        /// <summary>
        /// A cab's glass, its inside and the driver at the wheel, on the cab's sprung shell (`shell`, so they ride with it):
        /// the glass always, the inside and the driver only when the cab is big enough on screen to see into.
        /// </summary>
        CabView MakeCab(Transform shell, TruckMeshes m, SeatedMeshes look, int seed)
        {
            if (m.glass == null || m.interior == null) return null;
            QuietChild(shell, "cab glass", m.glass, CabGlassMaterial());
            var c = new CabView { seed = seed };
            c.inside = new GameObject("cab inside").transform;
            c.inside.SetParent(shell, false);
            var renderers = new List<Renderer> { QuietChild(c.inside, "inside", m.interior, PeopleMaterial()).GetComponent<MeshRenderer>() };
            if (look != null)
            {
                c.driver = new GameObject("driver").transform;
                c.driver.SetParent(c.inside, false);
                c.driver.localPosition = m.seat - new Vector3(0, VehicleModels.DRIVER_HIP, 0);
                renderers.Add(QuietChild(c.driver, "body", look.body, PeopleMaterial()).GetComponent<MeshRenderer>());
                c.head = QuietChild(c.driver, "head", look.head, PeopleMaterial());
                c.head.localPosition = look.neck;
                c.head.localRotation = c.neckRot = look.neckRot;
                renderers.Add(c.head.GetComponent<MeshRenderer>());
            }
            var lod = c.inside.gameObject.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(CAB_INSIDE_LOD, renderers.ToArray()) });
            lod.localReferencePoint = m.seat + new Vector3(0, 0.4f, 0);
            lod.size = 2.6f;
            return c;
        }

        /// <summary>MakeTruck's cab: glass, inside and the driver who climbs down at the door (WorldDrivers' looks for this truck).</summary>
        void AddCab(Truck t, Transform shell, TruckMeshes m)
        {
            var st = sim?.state;
            int seedBase = st != null ? st.seed : 0;
            int n = NumberOf(t.id) + 7919;
            string skin = SKIN_TONES[People.PersonHash(seedBase ^ 0x51ed27, n) % (uint)SKIN_TONES.Length];
            string hair = HAIR_COLORS[People.PersonHash(seedBase ^ 0x2c6b1f, n) % (uint)HAIR_COLORS.Length];
            int style = (int)(People.PersonHash(seedBase ^ 0x6a09e6, n) % 4u);
            var look = Seated(DRIVER_VEST, skin, hair, style, null, GraphicsQuality.Detail >= 2 ? 0 : 1);
            var c = MakeCab(shell, m, look, n);
            if (c != null) cabViews[t.id] = c;
        }

        /// <summary>A driver for the showroom's line-up (HudShot `showroom:`), in a lorry driver's hi-vis vest.</summary>
        static SeatedMeshes ShowroomDriver(int k) =>
            Seated(DRIVER_VEST, SKIN_TONES[k % SKIN_TONES.Length], HAIR_COLORS[(k * 3) % HAIR_COLORS.Length], k % 4, null, 0);

        /// <summary>The yard tractor's glass, inside and its shunter at the wheel (made with it in SyncTractor).</summary>
        void AddTractorCab(Transform root, TruckMeshes m)
        {
            var look = Seated("#ec6b1d", SKIN_TONES[2], HAIR_COLORS[1], 3, null, GraphicsQuality.Detail >= 2 ? 0 : 1);
            tractorCab = MakeCab(root, m, look, 4242);
        }

        /// <summary>
        /// Each cab's driver this frame: in the cab unless out at the door (WorldDrivers has them on the apron), their head
        /// turned by what the truck is doing (mirrors while reversing, the road ahead, the paperwork while it stands).
        /// </summary>
        void SyncCabs(GameState s, float dt)
        {
            // (the sound takes them each frame; none pile up if it is not there)
            if (engineCalls.Count > 32) engineCalls.Clear();
            List<string> gone = null;
            bool calm = GameSettings.Calm;
            float now = (float)s.time;
            foreach (var kv in cabViews)
            {
                var c = kv.Value;
                if (c.inside == null || !truckViews.ContainsKey(kv.Key)) { (gone ??= new List<string>()).Add(kv.Key); continue; }
                var t = s.trucks[kv.Key];
                if (t == null || c.driver == null) continue;
                bool out_ = drivers.TryGetValue(kv.Key, out var dv) && dv.person != null && dv.person.root != null && dv.person.root.gameObject.activeSelf;
                if (c.driver.gameObject.activeSelf == out_) c.driver.gameObject.SetActive(!out_);
                // the engine off as it stops on the door, on again when the driver is back in the cab to leave
                bool docked = Helpers.IsDockedStatus(t);
                if (c.seen && docked && !c.docked) engineCalls.Add((c.inside.position, false));
                if (c.seen && docked && c.wasOut && !out_) engineCalls.Add((c.inside.position, true));
                c.docked = docked;
                c.wasOut = out_;
                c.seen = true;
                if (out_) continue;
                int mode = t.motion == null ? 0 : Helpers.IsReversing(t) ? 2 : 1;
                LookAbout(c, mode, now, dt, calm);
            }
            if (gone != null) foreach (var id in gone) cabViews.Remove(id);
            if (tractorCab != null)
            {
                if (tractorCab.inside == null) tractorCab = null;
                else
                {
                    var y = s.yard?.tractor;
                    LookAbout(tractorCab, y != null && y.leg != null && y.speed > 0.05 ? 1 : 0, now, dt, calm);
                }
            }
        }

        /// <summary>
        /// A driver's eyes: reversing (2), from one mirror to the other, holding on each; driving (1), on the road with a
        /// glance at a mirror every several seconds; standing (0), down at the paperwork or a phone, looking up and about
        /// now and then. Eased, so the head never snaps; still with reduced motion.
        /// </summary>
        static void LookAbout(CabView c, int mode, float now, float dt, bool calm)
        {
            if (c.head == null) return;
            float yaw = 0, pitch = 0;
            float ph = now + (c.seed % 97) * 0.37f;
            if (!calm)
            {
                if (mode == 2)
                {
                    // the driver's side mirror (left: +z in Unity's frame, a negative turn) and then the other
                    yaw = -68 * Mathf.Clamp(Mathf.Sin(ph * 0.9f) * 3, -1, 1);
                    pitch = 4;
                }
                else if (mode == 1)
                {
                    float glance = Mathf.Clamp01((Mathf.Sin(ph * 0.31f) - 0.92f) * 14);
                    yaw = 8 * Mathf.Sin(ph * 0.45f) - 38 * glance * Mathf.Sign(Mathf.Sin(ph * 0.07f) + 0.3f);
                }
                else
                {
                    float up = Mathf.Clamp01((Mathf.Sin(ph * 0.13f) - 0.4f) * 4);
                    yaw = 22 * Mathf.Sin(ph * 0.11f) * up;
                    pitch = 18 * (1 - up);
                }
            }
            float k = 1 - Mathf.Exp(-6 * dt);
            c.yaw = Mathf.Lerp(c.yaw, yaw, k);
            c.pitch = Mathf.Lerp(c.pitch, pitch, k);
            c.head.localRotation = c.neckRot * Quaternion.Euler(0, c.yaw, 0) * Quaternion.Euler(0, 0, c.pitch);
        }

        /// <summary>Each artic's air lines (by truck id): one bundle stretched from the post on its catwalk to the trailer's front.</summary>
        readonly Dictionary<string, Transform> couplings = new Dictionary<string, Transform>();

        /// <summary>
        /// An artic's air and electrical lines between the tractor and the trailer, every frame: from the top of their post
        /// behind the cab to the couplings on the trailer's front, wherever the trailer swings on its kingpin (the coils
        /// stretch and close up as the gap opens and shuts on a turn). Drawn only when the truck is big enough on screen.
        /// </summary>
        void SyncCouplings(GameState s)
        {
            List<string> gone = null;
            foreach (var kv in couplings) if (kv.Value == null || !truckViews.ContainsKey(kv.Key)) (gone ??= new List<string>()).Add(kv.Key);
            if (gone != null) foreach (var id in gone) couplings.Remove(id);
            foreach (var kv in truckViews)
            {
                var v = kv.Value;
                if (v.trailer == null || !signalViews.TryGetValue(kv.Key, out var sg) || sg.sprung == null || sg.trailerSprung == null) continue;
                if (!couplings.TryGetValue(kv.Key, out var lines)) couplings[kv.Key] = lines = NewAirLines(v.root);
                PoseAirLines(lines, sg.sprung.TransformPoint(VehicleModels.AIRLINE_POST), sg.trailerSprung.TransformPoint(VehicleModels.AIRLINE_SOCKET));
            }
        }

        /// <summary>An artic's air lines under `parent`, drawn only when big enough on screen to see (a LODGroup).</summary>
        static Transform NewAirLines(Transform parent)
        {
            var holder = new GameObject("air lines").transform;
            holder.SetParent(parent, false);
            var lines = QuietChild(holder, "lines", VehicleModels.AirLines(), VehicleMaterial());
            var lod = holder.gameObject.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(0.02f, new Renderer[] { lines.GetComponent<MeshRenderer>() }) });
            lod.size = 1.2f;
            return lines;
        }

        /// <summary>The lines stretched from `a` (the post behind the cab) to `b` (the trailer's couplings), in world space.</summary>
        static void PoseAirLines(Transform lines, Vector3 a, Vector3 b)
        {
            var d = b - a;
            float len = d.magnitude;
            if (len < 0.05f) return;
            lines.parent.position = a;
            lines.position = a;
            lines.rotation = Quaternion.LookRotation(d / len, Vector3.up) * Quaternion.Euler(0, -90, 0);
            lines.localScale = new Vector3(len, 1, 1);
        }

        /// <summary>The first vehicle of a kind on the road (HudShot "real8:road"): its front bumper's plan point and the way it faces (plan radians).</summary>
        public bool TrafficVehicleAt(string kind, out Vector2 front, out float heading)
        {
            foreach (var v in traffic)
                if (v.kind.ToString() == kind && v.root != null && v.root.gameObject.activeInHierarchy && Mathf.Abs(v.x) < 90)
                {
                    var p = v.root.position;
                    front = new Vector2(p.x, -p.z);
                    heading = v.heading;
                    return true;
                }
            front = Vector2.zero;
            heading = 0;
            return false;
        }

        void SyncReal8(GameState s, SiteLayout L)
        {
            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            SyncCabs(s, dt);
            SyncCouplings(s);
        }
    }
}
