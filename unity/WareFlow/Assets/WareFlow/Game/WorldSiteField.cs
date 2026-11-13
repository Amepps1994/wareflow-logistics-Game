using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The site's light and shade field: one map over the site, seen from straight above, that VertexLit reads once a
    /// pixel for what lights and shades the ground and whatever stands low on it.
    ///
    /// Before it, the shade under a vehicle, a pallet or at the foot of a wall was a grey see-through decal laid over the
    /// ground: it greyed sunlit ground beside a lorry as much as the ground in its shadow, barely showed under a forklift
    /// on the hall's bright floor, and nothing at all grounded a person. In life the ground under a lorry or a forklift is
    /// dark because it sees little of the sky (or, in the hall, of the lamps overhead), while the sun still lights the
    /// ground beside it fully. Now the field's R channel holds how much of that light from above each point of the ground
    /// loses, and VertexLit takes it from the sky's light, the hall's lamp light, the yard's lamplight and the
    /// reflections, never from the sun where there is a shadow map (the sun's shadow is the map's own), so:
    ///  - every forklift, lorry, trailer, yard tractor, van and car stands in a soft dark pool of its own, darkest under
    ///    it and fading out over half a metre to a metre beyond it, strongest indoors, on an overcast day and at night;
    ///  - every person (staff, drivers, the townsfolk walking past) has a soft shade at their feet;
    ///  - pallets on the floor and the yard sit on theirs;
    ///  - the foot of the hall's walls, the floor round and under the racks, the yard by walls and containers (the
    ///    contact shadows the world is built with) shade the light from above the same way.
    /// It reaches 60 cm up from the ground or the hall's floor (the wheels and the lower body in the shade under a
    /// lorry, a pallet's lower boards), more on what faces up than on sides. On Low, which has no shadow map, the field
    /// takes the sun's light as well, as the decals did.
    ///
    /// Its other channels come from the CPU, worked out when the static world is built:
    ///  - G: the yard's lamps and the dock floodlights after dark, where they are not real lights (High on integrated
    ///    graphics, Balanced and Low): the light each would throw on the ground (the inverse square, the cosine and the
    ///    spot's cone, as the real lights on Ultra and High have it), so the pools light what they fall on (dark wet
    ///    asphalt a little, pale concrete a lot, a lorry or a person under the lamp as well) instead of an added glow;
    ///  - B and A: the hall's lamp light and its daylight through the rooflights (WorldHallLight's light field), now on
    ///    every preset, so integrated graphics draw the hall's pools of light too.
    ///
    /// Whenever something has moved (at most 40 times a second), the static field is copied and the things that move are
    /// drawn over it (one instanced draw, SiteField.shader's Blobs pass): a 768 texel map over the site and its margin,
    /// about 20 cm a texel. It replaces the decals it stands for (none of them is drawn while it is on), so the GPU blends
    /// less over the floor and the yard than before, for a texture read a pixel.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>The field's texels a side, the margin round the site (m) and the most things it shades at once.</summary>
        const int FIELD_TEXELS = 768;
        const float FIELD_MARGIN = 16;
        const int FIELD_MAX_BLOBS = 1024;

        /// <summary>How strong and how soft each kind of thing's shade is: (strength, metres it fades out over beyond the thing).</summary>
        static readonly Vector2 SHADE_LORRY = new Vector2(0.82f, 1.1f), SHADE_FORKLIFT = new Vector2(0.76f, 0.85f), SHADE_TRACTOR = new Vector2(0.78f, 1.0f),
            SHADE_CAR = new Vector2(0.74f, 0.8f), SHADE_PERSON = new Vector2(0.55f, 0.6f), SHADE_PALLET = new Vector2(0.62f, 0.35f);

        static readonly int ID_FIELD_TEX = Shader.PropertyToID("_WfFieldTex"), ID_FIELD_BOX = Shader.PropertyToID("_WfFieldBox");
        static readonly int ID_FIELD = Shader.PropertyToID("_WfField"), ID_FIELD_LAMP = Shader.PropertyToID("_WfFieldLamp");
        static readonly int ID_FIELD_OBJECT = Shader.PropertyToID("_WfFieldObject"), ID_BLOBS = Shader.PropertyToID("_WfBlobs");

        static Material fieldMat;
        static int fieldOn = -1;
        RenderTexture fieldBase, fieldLive;
        Texture2D fieldCpu;
        Color32[] fieldPixels;
        GraphicsBuffer blobBuffer;
        readonly Vector4[] blobData = new Vector4[FIELD_MAX_BLOBS * 2];
        int blobCount;
        CommandBuffer fieldCmd;
        bool fieldDirty = true, fieldFresh;
        Vector4 fieldBox;
        float fieldSize;
        /// <summary>The last frame's things (how many and a checksum of where they stand): the field is drawn again only when they change.</summary>
        int fieldDrawnCount = -1;
        float fieldDrawnSum = float.NaN, fieldDrawnAt = float.NegativeInfinity;
        /// <summary>How many times a second, at most, the things that move are drawn into the field again.</summary>
        const float FIELD_RATE = 40;
        /// <summary>The ground-level contact shadows now drawn into the field (their decals switched off).</summary>
        readonly List<MeshRenderer> fieldContacts = new List<MeshRenderer>();
        /// <summary>The yard's lamps whose light the field carries (each pool and the lamp's height over it).</summary>
        readonly List<(PoolSpot spot, float height)> fieldLamps = new List<(PoolSpot, float)>();

        /// <summary>
        /// Whether the field is in use: a GPU that can draw it (instanced from a buffer) and its material in Resources;
        /// `-wareflowField 0` on the command line switches it off, for pictures and the bench (the decals come back).
        /// </summary>
        public static bool SiteFieldOn
        {
            get
            {
                if (fieldOn < 0)
                {
                    bool can = SystemInfo.supportsComputeShaders && SystemInfo.graphicsShaderLevel >= 45 && BenchRun.Arg("-wareflowField") != "0";
                    if (can && fieldMat == null)
                    {
                        var source = Resources.Load<Material>("WareFlowSiteField");
                        if (source != null) fieldMat = new Material(source) { name = "WareFlow site field", hideFlags = HideFlags.DontSave };
                        else Debug.LogWarning("WareFlow: no WareFlowSiteField material in Resources; the ground's shades stay decals.");
                    }
                    fieldOn = can && fieldMat != null ? 1 : 0;
                    Debug.Log($"WareFlow site field: {(fieldOn == 1 ? "on" : "off")} (compute {SystemInfo.supportsComputeShaders}, shader level {SystemInfo.graphicsShaderLevel}, material {(fieldMat != null ? "found" : "missing")}).");
                }
                return fieldOn == 1;
            }
        }

        /// <summary>The field's box for this layout (Rebuild, before anything is built: the lamps ask whether it covers them).</summary>
        void BeginSiteField(SiteLayout L)
        {
            fieldLamps.Clear();
            fieldContacts.Clear();
            var site = L.site;
            float cx = (float)(site.x0 + site.x1) / 2, cz = -(float)(site.z0 + site.z1) / 2;
            float half = Mathf.Max((float)(site.x1 - site.x0), (float)(site.z1 - site.z0)) / 2 + FIELD_MARGIN;
            fieldSize = 2 * half;
            fieldBox = new Vector4(cx - half, cz - half, 1 / fieldSize, 1 / fieldSize);
            // the building's box in Unity's frame (x0, z0, x1, z1): inside it the ground is the hall's floor
            var b = L.building;
            indoorBox = new Vector4((float)b.x0, (float)-b.z1, (float)b.x1, (float)-b.z0);
            fieldDirty = true;
        }

        Vector4 indoorBox;

        /// <summary>Whether a lamp's pool lies wholly inside the field (plan point and the pool's reach).</summary>
        bool FieldCovers(PoolSpot p)
        {
            float x = p.x, z = -p.z, r = p.r * 1.3f;
            return x - r > fieldBox.x && z - r > fieldBox.y && x + r < fieldBox.x + fieldSize && z + r < fieldBox.y + fieldSize;
        }

        /// <summary>The static field made again on the next frame (the static world was built again).</summary>
        void SiteFieldDirty() => fieldDirty = true;

        /// <summary>
        /// Once a frame (Update): the static field made when the world was built again, then the things that move drawn
        /// over a copy of it whenever they have moved, and the globals VertexLit reads.
        /// </summary>
        void UpdateSiteField(SiteLayout L, float nightNow)
        {
            if (!SiteFieldOn || staticRoot == null)
            {
                Shader.SetGlobalVector(ID_FIELD, Vector4.zero);
                return;
            }
            if (fieldDirty || fieldBase == null || !fieldBase.IsCreated() || fieldLive == null || !fieldLive.IsCreated())
            {
                // (the contact shadows looked for again only when the world was built again: if the GPU lost the field,
                // the ones already switched off are drawn into it again)
                if (fieldDirty) GatherFieldContacts();
                BuildFieldBase(L);
                fieldDirty = false;
                fieldFresh = true;
            }
            // (at most FIELD_RATE times a second: a forklift moves a few centimetres between, well inside its shade's soft edge)
            if (fieldFresh || Time.unscaledTime - fieldDrawnAt >= 1f / FIELD_RATE)
            {
                float sum = GatherFieldBlobs();
                if (fieldFresh || blobCount != fieldDrawnCount || sum != fieldDrawnSum)
                {
                    DrawFieldMovers();
                    fieldDrawnCount = blobCount;
                    fieldDrawnSum = sum;
                    fieldFresh = false;
                    fieldDrawnAt = Time.unscaledTime;
                }
            }
            // x on; y the share of the sun it takes too (Low has no shadow map); z the yard's lamps lit through it; w the hall floor's height
            bool noShadowMap = !GraphicsQuality.Of(GameSettings.Graphics).shadows;
            bool lampsLit = fieldLamps.Count > 0 && nightNow > 0.01f;
            Shader.SetGlobalVector(ID_FIELD, new Vector4(1, noShadowMap ? 1 : 0, lampsLit ? 1 : 0, (float)FLOOR_Y));
            // the lamps' light at a pool's middle (G is the square root of half the share there: 2 g² of this)
            var lamp = LAMP_COLOUR.linear * (LAMP_LIGHT * nightNow * 2);
            Shader.SetGlobalVector(ID_FIELD_LAMP, new Vector4(lamp.r, lamp.g, lamp.b, 0));
        }

        /// <summary>
        /// The static field: the CPU's channels (the yard lamps' light, the hall's lamp light and daylight) uploaded, the
        /// ground-level contact shadows drawn into R from above, and their decals switched off.
        /// </summary>
        void BuildFieldBase(SiteLayout L)
        {
            if (fieldBase == null || !fieldBase.IsCreated()) fieldBase = MakeFieldTarget(fieldBase, "WareFlow site field (static)");
            if (fieldLive == null || !fieldLive.IsCreated()) fieldLive = MakeFieldTarget(fieldLive, "WareFlow site field");
            if (fieldCpu == null)
                fieldCpu = new Texture2D(FIELD_TEXELS, FIELD_TEXELS, TextureFormat.RGBA32, false, true)
                {
                    name = "WareFlow site field (CPU)", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave,
                };
            FillFieldCpu(L);
            fieldCpu.SetPixels32(fieldPixels);
            fieldCpu.Apply(false, false);

            // the ground-level contact shadows: drawn into the field, their decals off
            fieldContacts.RemoveAll(r => r == null);
            var cmd = fieldCmd ??= new CommandBuffer { name = "WareFlow site field" };
            cmd.Clear();
            cmd.CopyTexture(fieldCpu, fieldBase);
            cmd.SetRenderTarget(fieldBase);
            cmd.SetGlobalVector(ID_FIELD_BOX, fieldBox);
            foreach (var r in fieldContacts)
            {
                var mesh = r.GetComponent<MeshFilter>().sharedMesh;
                cmd.SetGlobalMatrix(ID_FIELD_OBJECT, r.localToWorldMatrix);
                for (int sub = 0; sub < mesh.subMeshCount; sub++) cmd.DrawMesh(mesh, Matrix4x4.identity, fieldMat, sub, 0);
            }
            Graphics.ExecuteCommandBuffer(cmd);
            foreach (var r in fieldContacts) r.enabled = false;
            Shader.SetGlobalTexture(ID_FIELD_TEX, fieldLive);
            Shader.SetGlobalVector(ID_FIELD_BOX, fieldBox);
            Debug.Log($"WareFlow site field: built over {fieldSize:0} m ({fieldSize / FIELD_TEXELS * 100:0} cm a texel): {fieldContacts.Count} contact shadow meshes, {fieldLamps.Count} lamps lit through it, the hall's light field {(hallFieldLamp != null ? $"{hallFieldW}x{hallFieldH}" : "missing")}.");
        }

        /// <summary>
        /// The contact shadows the field takes over: those drawn now (active and on) at the ground or the hall's floor, not
        /// the roof's, which lie over the hall and would shade its floor in a map seen from above.
        /// </summary>
        void GatherFieldContacts()
        {
            fieldContacts.Clear();
            var contactMat = ContactShadows.Material();
            float top = (float)FLOOR_Y + 0.5f;
            foreach (var r in GetComponentsInChildren<MeshRenderer>(false))
            {
                if (!r.enabled || r.sharedMaterial != contactMat || r.bounds.max.y > top) continue;
                var f = r.GetComponent<MeshFilter>();
                if (f == null || f.sharedMesh == null) continue;
                fieldContacts.Add(r);
            }
        }

        static RenderTexture MakeFieldTarget(RenderTexture old, string name)
        {
            if (old != null)
            {
                old.Release();
                DestroySky(old);
            }
            var t = new RenderTexture(FIELD_TEXELS, FIELD_TEXELS, GraphicsFormat.R8G8B8A8_UNorm, GraphicsFormat.None)
            {
                name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave,
            };
            t.Create();
            return t;
        }

        /// <summary>
        /// The CPU's channels: G the yard lamps' light on the ground (as a share of a lamp's light at its pool's middle:
        /// the square root of half of it, so the dim edges keep their steps), B and A the hall's lamp light and daylight
        /// (WorldHallLight's light field, a metre a texel, read between its texels), over the hall's mean and halved, as
        /// it had them; 0.5 (the mean) outside the hall. R stays 0: the contact shadows and things go in on the GPU.
        /// </summary>
        void FillFieldCpu(SiteLayout L)
        {
            int n = FIELD_TEXELS;
            if (fieldPixels == null || fieldPixels.Length != n * n) fieldPixels = new Color32[n * n];
            var px = fieldPixels;
            for (int k = 0; k < px.Length; k++) px[k] = new Color32(0, 0, 128, 128);
            float texel = fieldSize / n;
            // the hall's light field, read between its metre texels
            if (hallFieldLamp != null)
            {
                int i0 = Mathf.Max(0, Mathf.FloorToInt((hallFieldX0 - fieldBox.x) / texel)), i1 = Mathf.Min(n - 1, Mathf.CeilToInt((hallFieldX0 + hallFieldW * HALL_FIELD_TEXEL - fieldBox.x) / texel));
                int j0 = Mathf.Max(0, Mathf.FloorToInt((hallFieldZ0 - fieldBox.y) / texel)), j1 = Mathf.Min(n - 1, Mathf.CeilToInt((hallFieldZ0 + hallFieldH * HALL_FIELD_TEXEL - fieldBox.y) / texel));
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                    {
                        float x = fieldBox.x + (i + 0.5f) * texel, z = fieldBox.y + (j + 0.5f) * texel;
                        float lamp = HallFieldAt(hallFieldLamp, x, z), day = HallFieldAt(hallFieldDay, x, z);
                        int k = j * n + i;
                        px[k].b = (byte)Mathf.RoundToInt(Mathf.Clamp01(lamp) * 255);
                        px[k].a = (byte)Mathf.RoundToInt(Mathf.Clamp01(day) * 255);
                    }
            }
            // the yard's lamps, as their real lights would light the ground (URP's spot: the inverse square with its range's
            // smooth end, the cosine, and the cone between its inner and outer angles)
            foreach (var (p, h) in fieldLamps)
            {
                float reach = p.r * 1.25f;
                float outer = Mathf.Clamp(2 * Mathf.Atan(reach / h) * Mathf.Rad2Deg, 20, 150), inner = outer * 0.4f;
                float cosOuter = Mathf.Cos(outer * 0.5f * Mathf.Deg2Rad), cosInner = Mathf.Cos(inner * 0.5f * Mathf.Deg2Rad);
                float range = Mathf.Sqrt(h * h + reach * reach) * 1.12f, range2 = range * range;
                float invAngle = 1 / Mathf.Max(cosInner - cosOuter, 0.001f);
                float cx = p.x, cz = -p.z;
                int i0 = Mathf.Max(0, Mathf.FloorToInt((cx - range - fieldBox.x) / texel)), i1 = Mathf.Min(n - 1, Mathf.CeilToInt((cx + range - fieldBox.x) / texel));
                int j0 = Mathf.Max(0, Mathf.FloorToInt((cz - range - fieldBox.y) / texel)), j1 = Mathf.Min(n - 1, Mathf.CeilToInt((cz + range - fieldBox.y) / texel));
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                    {
                        float dx = fieldBox.x + (i + 0.5f) * texel - cx, dz = fieldBox.y + (j + 0.5f) * texel - cz;
                        float d2 = h * h + dx * dx + dz * dz;
                        if (d2 >= range2) continue;
                        float cos = h / Mathf.Sqrt(d2);
                        float spot = Mathf.Clamp01((cos - cosOuter) * invAngle);
                        float smooth = 1 - (d2 / range2) * (d2 / range2);
                        // at the pool's middle 1 (the light LAMP_LIGHT): h² / d² times the cosine
                        float light = h * h / d2 * cos * smooth * smooth * spot * spot;
                        int k = j * n + i;
                        // (lamps add up: decode the texel, add, encode again)
                        float have = px[k].g / 255f;
                        float sum = 2 * have * have + light;
                        px[k].g = (byte)Mathf.RoundToInt(Mathf.Sqrt(Mathf.Clamp01(sum * 0.5f)) * 255);
                    }
            }
        }

        /// <summary>The hall's light field (a share of its mean, halved) at a point of Unity's plan, read between its metre texels.</summary>
        float HallFieldAt(float[] f, float x, float z)
        {
            float u = (x - hallFieldX0) / HALL_FIELD_TEXEL - 0.5f, v = (z - hallFieldZ0) / HALL_FIELD_TEXEL - 0.5f;
            int i = Mathf.FloorToInt(u), j = Mathf.FloorToInt(v);
            float fu = u - i, fv = v - j;
            float At(int a, int b) => f[Mathf.Clamp(b, 0, hallFieldH - 1) * hallFieldW + Mathf.Clamp(a, 0, hallFieldW - 1)];
            return Mathf.Lerp(Mathf.Lerp(At(i, j), At(i + 1, j), fu), Mathf.Lerp(At(i, j + 1), At(i + 1, j + 1), fu), fv);
        }

        /// <summary>
        /// Everything that moves and stands on the ground, as boxes on the plan (BlobOf): lorries, trailers, the yard
        /// tractor and forklifts (by the shades they carried), pallets on the floor or the yard, people, the staff's cars
        /// and the road's traffic. A pallet on the ground loses its decal shade (the field has it); one on a rack's deck or
        /// in a trailer keeps it. Returns a checksum of where they all stand.
        /// </summary>
        float GatherFieldBlobs()
        {
            blobCount = 0;
            float sum = 0;
            foreach (var v in forkliftViews.Values) sum += ShadeBlob(v.shade, SHADE_FORKLIFT);
            foreach (var v in truckViews.Values)
                foreach (var t in v.shades) sum += ShadeBlob(t, SHADE_LORRY);
            if (tractorView != null)
                foreach (var t in tractorView.shades) sum += ShadeBlob(t, SHADE_TRACTOR);
            float floorY = (float)FLOOR_Y;
            foreach (var v in palletViews.Values)
            {
                if (v.root == null || v.shade == null) continue;
                bool shown = v.shade.gameObject.activeSelf && v.root.gameObject.activeInHierarchy;
                var at = v.root.position;
                bool onGround = shown && v.root.localScale.x == 1 && at.y < (InBuildingBox(at) ? floorY : 0) + 0.2f;
                var mr = v.shade.GetComponent<MeshRenderer>();
                if (mr != null && mr.enabled == onGround) mr.enabled = !onGround;
                if (onGround) sum += Blob(at, v.root.rotation * Vector3.right, 0.6f, 0.5f, SHADE_PALLET);
            }
            foreach (var v in personViews.Values) sum += PersonBlob(v);
            foreach (var d in drivers.Values) sum += PersonBlob(d.person);
            foreach (var w in walkers) sum += PersonBlob(w.pv);
            foreach (var v in visitorViews.Values) sum += PersonBlob(v);
            // (each staff car at its own size: a van is longer and wider than a hatchback)
            foreach (var c in staffCars.Values)
                if (c.centre != null && c.centre.gameObject.activeInHierarchy)
                    sum += Blob(c.centre.position, c.centre.rotation * Vector3.right, c.length / 2, TrafficModels.Width(c.kind) / 2, SHADE_CAR);
            foreach (var t in traffic)
            {
                if (t.root == null || !t.root.gameObject.activeInHierarchy) continue;
                var fwd = t.root.rotation * Vector3.right;
                // (its origin is its front bumper)
                sum += Blob(t.root.position - fwd * (t.len / 2), fwd, t.len / 2, t.width / 2, SHADE_CAR);
            }
            return sum;
        }

        bool InBuildingBox(Vector3 p)
        {
            var b = indoorBox;
            return p.x > b.x && p.x < b.z && p.z > b.y && p.z < b.w;
        }

        /// <summary>A vehicle's shade (GroundShade: 1 by 1 m scaled to its length and width plus 1.2 and 1.1 m) as a box in the field.</summary>
        float ShadeBlob(Transform t, Vector2 kind)
        {
            if (t == null || !t.gameObject.activeInHierarchy) return 0;
            var s = t.localScale;
            return Blob(t.position, t.rotation * Vector3.right, Mathf.Max(0.3f, (s.x - 1.2f) / 2 - 0.1f), Mathf.Max(0.3f, (s.z - 1.1f) / 2 - 0.05f), kind);
        }

        float PersonBlob(PersonView v)
        {
            if (v == null || v.root == null || !v.root.gameObject.activeInHierarchy) return 0;
            return Blob(v.root.position, Vector3.right, 0.16f * v.scale, 0.16f * v.scale, SHADE_PERSON);
        }

        /// <summary>One thing: its middle, the way its length runs (Unity's frame), half its length and width, and its kind's strength and fade.</summary>
        float Blob(Vector3 at, Vector3 along, float halfLength, float halfWidth, Vector2 kind)
        {
            if (blobCount >= FIELD_MAX_BLOBS) return 0;
            // (off the field: nothing to draw)
            float reach = Mathf.Max(halfLength, halfWidth) + kind.y;
            if (at.x + reach < fieldBox.x || at.z + reach < fieldBox.y || at.x - reach > fieldBox.x + fieldSize || at.z - reach > fieldBox.y + fieldSize) return 0;
            var u = new Vector2(along.x, along.z);
            float m = u.magnitude;
            u = m > 1e-4f ? u / m : Vector2.right;
            blobData[blobCount * 2] = new Vector4(at.x, at.z, u.x, u.y);
            blobData[blobCount * 2 + 1] = new Vector4(halfLength, halfWidth, kind.y, kind.x);
            blobCount++;
            return at.x * 0.37f + at.z * 0.61f + u.x * 0.13f + u.y * 0.29f + halfLength * 0.07f;
        }

        /// <summary>The static field copied to the one VertexLit reads, and the things drawn over it.</summary>
        void DrawFieldMovers()
        {
            if (blobBuffer == null || !blobBuffer.IsValid())
                blobBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, FIELD_MAX_BLOBS * 2, 16) { name = "WareFlow site field things" };
            if (blobCount > 0) blobBuffer.SetData(blobData, 0, 0, blobCount * 2);
            var cmd = fieldCmd ??= new CommandBuffer { name = "WareFlow site field" };
            cmd.Clear();
            cmd.CopyTexture(fieldBase, fieldLive);
            if (blobCount > 0)
            {
                cmd.SetRenderTarget(fieldLive);
                cmd.SetGlobalVector(ID_FIELD_BOX, fieldBox);
                cmd.SetGlobalBuffer(ID_BLOBS, blobBuffer);
                cmd.DrawProcedural(Matrix4x4.identity, fieldMat, 1, MeshTopology.Triangles, 6, blobCount);
            }
            Graphics.ExecuteCommandBuffer(cmd);
            Shader.SetGlobalTexture(ID_FIELD_TEX, fieldLive);
            // (`-wareflowFieldDump file.png`: the field as it stands, once, for checking it)
            string dump = BenchRun.Arg("-wareflowFieldDump");
            if (dump != null && !fieldDumped && blobCount > 0)
            {
                fieldDumped = true;
                var prev = RenderTexture.active;
                RenderTexture.active = fieldLive;
                var tex = new Texture2D(FIELD_TEXELS, FIELD_TEXELS, TextureFormat.RGBA32, false, true);
                tex.ReadPixels(new Rect(0, 0, FIELD_TEXELS, FIELD_TEXELS), 0, 0);
                RenderTexture.active = prev;
                var px = tex.GetPixels32();
                // R as the shade (dark), G, B, A as they are, opaque
                for (int k = 0; k < px.Length; k++) px[k] = new Color32((byte)(255 - px[k].r), px[k].g, px[k].b, 255);
                tex.SetPixels32(px);
                System.IO.File.WriteAllBytes(dump, tex.EncodeToPNG());
                DestroySky(tex);
                Debug.Log($"WareFlow site field: {blobCount} things drawn, written to {dump}.");
            }
        }

        static bool fieldDumped;

        void ReleaseSiteField()
        {
            Shader.SetGlobalVector(ID_FIELD, Vector4.zero);
            if (fieldBase != null)
            {
                fieldBase.Release();
                DestroySky(fieldBase);
                fieldBase = null;
            }
            if (fieldLive != null)
            {
                fieldLive.Release();
                DestroySky(fieldLive);
                fieldLive = null;
            }
            if (fieldCpu != null) DestroySky(fieldCpu);
            fieldCpu = null;
            blobBuffer?.Release();
            blobBuffer = null;
            fieldDirty = true;
        }
    }
}
