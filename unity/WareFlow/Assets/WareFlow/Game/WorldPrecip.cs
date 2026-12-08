using UnityEngine;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// Rain, snow and falling leaves worked out on the GPU (graphics round 8: Shaders/Precip.shader). The rain used to be
    /// 1,500 lines a pixel wide, the snow 900 hard white squares, every one moved on the CPU each frame. Now:
    ///  - rain: up to 12,000 streaks (6,000 on integrated graphics), as long as a drop falls while the eye takes it in,
    ///    slanted by the wind, soft-edged and faint, lit by the sky, brightest looking towards the sun and glittering in
    ///    the yard lamps' light after dark;
    ///  - splashes: crowns of droplets springing up where it lands, on the ground and on the roof, seen close in;
    ///  - snow: up to 14,000 soft flakes of different sizes, each swaying on its own path and carried downwind, bigger and
    ///    softer the nearer the camera;
    ///  - leaves: in autumn the trees drop their leaves, which spin and slide down in the trees' own colours, carried by
    ///    the wind (and a few in a summer gale).
    /// Each kind is one mesh of empty quads (the shader places every corner from its number and the clock) in a box round
    /// the look-at point as wide as the view, anchored in the world so nothing slides as the view pans; nothing moves
    /// while the game is paused. None falls inside the building. Balanced draws three quarters as many, Low half.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>The bench's and the pictures' switch (-wareflowBenchOff precip, HudShot precip:off): the old CPU rain and snow, no falling leaves.</summary>
        public static bool BenchNoPrecip;

        const int PRECIP_RAIN = 0, PRECIP_SPLASH = 1, PRECIP_SNOW = 2, PRECIP_LEAVES = 3;
        static readonly int[] PRECIP_MAX = { 12000, 3000, 14000, 2400 };
        const float PRECIP_TOP = 30;

        static readonly int ID_PRECIP_BOX = Shader.PropertyToID("_WfPrecipBox"), ID_PRECIP_MOVE = Shader.PropertyToID("_WfPrecipMove");
        static readonly int ID_PRECIP_ROOF = Shader.PropertyToID("_WfPrecipRoof"), ID_PRECIP_ROOF_Y = Shader.PropertyToID("_WfPrecipRoofY");
        static readonly int ID_PRECIP_PIXEL = Shader.PropertyToID("_WfPrecipPixel");
        static readonly int ID_PRECIP_TREES = Shader.PropertyToID("_WfPrecipTrees"), ID_PRECIP_TREE_COL = Shader.PropertyToID("_WfPrecipTreeCol");
        static readonly int ID_PRECIP_TREE_COUNT = Shader.PropertyToID("_WfPrecipTreeCount");
        static readonly int ID_KIND = Shader.PropertyToID("_Kind"), ID_AMOUNT = Shader.PropertyToID("_Amount"), ID_COUNT = Shader.PropertyToID("_Count");

        sealed class PrecipLayer
        {
            public Mesh mesh;
            public MeshRenderer renderer;
            public Material mat;
            public int max;
            public float shownCount = -1, shownAmount = -1;
        }

        PrecipLayer[] precipLayers;
        Transform precipRoot;
        bool precipFailed;
        float precipClock;

        // the trees the leaves fall from (built with the seasons' crowns), and when their colours were last worked out
        readonly Vector4[] precipTrees = new Vector4[128];
        readonly Vector4[] precipTreeCol = new Vector4[128];
        readonly int[] precipTreeOf = new int[128];
        int precipTreeCount;
        float precipTreesAt = -100;

        /// <summary>Whether the rain and snow are the GPU's (the bench switch off and the material there).</summary>
        bool PrecipOn => !BenchNoPrecip && !precipFailed;

        void EnsurePrecip()
        {
            if (precipLayers != null || precipFailed) return;
            var baseMat = Resources.Load<Material>("WareFlowPrecip");
            if (baseMat == null || baseMat.shader == null || !baseMat.shader.isSupported)
            {
                Debug.LogWarning("WareFlow: no WareFlowPrecip material (or its shader is not supported); the rain and snow are drawn as before.");
                precipFailed = true;
                return;
            }
            precipRoot = new GameObject("Precipitation").transform;
            precipRoot.SetParent(transform, false);
            precipLayers = new PrecipLayer[4];
            string[] names = { "rain", "splashes", "snow", "falling leaves" };
            for (int k = 0; k < 4; k++)
            {
                int n = PRECIP_MAX[k];
                // empty corners: the shader places each from its number (four a particle)
                var mesh = new Mesh { name = "precip " + names[k], indexFormat = n * 4 > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
                mesh.vertices = new Vector3[n * 4];
                var tris = new int[n * 6];
                for (int i = 0; i < n; i++)
                {
                    int v = i * 4, t = i * 6;
                    tris[t] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
                    tris[t + 3] = v; tris[t + 4] = v + 2; tris[t + 5] = v + 3;
                }
                mesh.triangles = tris;
                mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2000);
                var go = new GameObject(names[k]);
                go.transform.SetParent(precipRoot, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                r.allowOcclusionWhenDynamic = false;
                var mat = new Material(baseMat) { name = "WareFlow " + names[k] };
                mat.SetFloat(ID_KIND, k);
                mat.SetFloat(ID_COUNT, 0);
                // rain over splashes over snow, leaves last (their order among themselves barely shows)
                mat.renderQueue = 3000 + 10 + k;
                r.sharedMaterial = mat;
                r.enabled = false;
                precipLayers[k] = new PrecipLayer { mesh = mesh, renderer = r, mat = mat, max = n };
            }
        }

        /// <summary>A kind's share of its most for this GPU and Graphics setting (integrated half, Balanced three quarters, Low half).</summary>
        static float PrecipBudget()
        {
            float b = GraphicsQuality.Integrated ? 0.5f : 1f;
            int detail = GraphicsQuality.Detail;
            return b * (detail >= 2 ? 1f : detail == 1 ? 0.75f : 0.5f);
        }

        void ShowPrecip(int k, float amount, float share)
        {
            var l = precipLayers[k];
            int count = amount > 0.01f ? Mathf.Clamp(Mathf.RoundToInt(l.max * share), 0, l.max) : 0;
            bool on = count > 0;
            if (l.renderer.enabled != on) l.renderer.enabled = on;
            if (!on) return;
            if (count != l.shownCount)
            {
                l.mat.SetFloat(ID_COUNT, count);
                l.shownCount = count;
            }
            if (Mathf.Abs(amount - l.shownAmount) > 0.002f)
            {
                l.mat.SetFloat(ID_AMOUNT, amount);
                l.shownAmount = amount;
            }
        }

        /// <summary>
        /// This frame's rain, snow and falling leaves: the box round the look-at point `at` (as wide as the view from
        /// `camDistance`), the clock (still while `paused`), the wind's push, the building they stop on, each kind's amount.
        /// </summary>
        void UpdatePrecip(Camera cam, Vector3 at, float camDistance, bool paused)
        {
            if (!PrecipOn || cam == null)
            {
                if (precipLayers != null) foreach (var l in precipLayers) if (l.renderer.enabled) l.renderer.enabled = false;
                return;
            }
            EnsurePrecip();
            if (precipLayers == null) return;
            float dt = paused ? 0 : Mathf.Min(0.1f, Time.unscaledDeltaTime);
            precipClock += dt;
            // the box: as wide as the view (some 1.5 × the camera's distance), in steps of half as much again so the
            // particles' places only change now and then while zooming; 30 m deep
            float want = Mathf.Max(48, camDistance * 1.5f);
            float side = 48 * Mathf.Pow(1.5f, Mathf.Ceil(Mathf.Log(want / 48) / Mathf.Log(1.5f) - 1e-4f));
            Shader.SetGlobalVector(ID_PRECIP_BOX, new Vector4(at.x, at.z, side, PRECIP_TOP));
            // the wind's push (the trees' wind, WorldWind: its way over the plan and how hard), up to some 4 m/s in a gale
            var wv = Shader.GetGlobalVector("_WfWind");
            float push = 0.6f + 4.5f * Mathf.Clamp01(wv.y);
            Shader.SetGlobalVector(ID_PRECIP_MOVE, new Vector4(precipClock, wv.x * push, wv.z * push, 0));
            // the building's roof (the plan's z is Unity's -z)
            if (sim != null)
            {
                var b = GetLayout(sim.state).building;
                Shader.SetGlobalVector(ID_PRECIP_ROOF, new Vector4((float)b.x0, (float)-b.z1, (float)b.x1, (float)-b.z0));
                Shader.SetGlobalFloat(ID_PRECIP_ROOF_Y, (float)b.height + 0.15f);
            }
            Shader.SetGlobalFloat(ID_PRECIP_PIXEL, 2 * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, cam.pixelHeight));
            float budget = PrecipBudget();
            float rain = look.rain, snow = look.snow;
            ShowPrecip(PRECIP_RAIN, rain, budget * (0.3f + 0.7f * rain));
            ShowPrecip(PRECIP_SPLASH, camDistance < 80 ? rain : 0, budget * (0.3f + 0.7f * rain));
            ShowPrecip(PRECIP_SNOW, snow, budget * (0.35f + 0.65f * snow));
            UpdateFallingLeaves(budget, wv.y);
        }

        /// <summary>
        /// The leaves coming off the trees: most while the crowns thin in autumn (as many as are falling, worked out from the
        /// calendar), a few in a summer gale; from the broadleaves' crowns (WorldSeasons), in each tree's colour of the moment.
        /// </summary>
        void UpdateFallingLeaves(float budget, float windSway)
        {
            if (seasonTrees.Count == 0 || seasonLobes.Count == 0 || sim == null)
            {
                ShowPrecip(PRECIP_LEAVES, 0, 0);
                return;
            }
            float m = debugMonth ?? Seasons.MonthPos(sim.state);
            // the trees (once a build) and their colours (every second or so)
            if (precipTreeCount == 0 || Mathf.Abs(Time.unscaledTime - precipTreesAt) > 1)
            {
                precipTreesAt = Time.unscaledTime;
                if (precipTreeCount == 0) GatherPrecipTrees();
                var fresh = Palette.Hex(FRESH).linear;
                var blossom = Palette.Hex(BLOSSOM).linear;
                var late = Palette.Hex(LATE_BROWN).linear;
                for (int i = 0; i < precipTreeCount; i++)
                {
                    var t = seasonTrees[precipTreeOf[i]];
                    var ratio = SeasonRatio(t, m, fresh, blossom, late);
                    // (the ones that fall are the turned ones: on towards the tree's autumn colour)
                    var now = new Color(t.col.r * ratio.r, t.col.g * ratio.g, t.col.b * ratio.b);
                    var c = Color.Lerp(now, Color.Lerp(t.autumn, late, 0.3f), 0.45f);
                    precipTreeCol[i] = new Vector4(c.r, c.g, c.b, 1);
                }
                Shader.SetGlobalVectorArray(ID_PRECIP_TREES, precipTrees);
                Shader.SetGlobalVectorArray(ID_PRECIP_TREE_COL, precipTreeCol);
                Shader.SetGlobalFloat(ID_PRECIP_TREE_COUNT, precipTreeCount);
            }
            // how many are falling: most halfway through the autumn's drop, none while the trees are bare or in full leaf,
            // but for a few in a gale
            var l = Seasons.At(m);
            float autumn = m >= 8.5f ? 4 * l.cover * (1 - l.cover) : 0;
            float gale = l.cover > 0.9f ? Mathf.Clamp01((windSway - 0.35f) * 2) * 0.12f : 0;
            float amount = Mathf.Clamp01(Mathf.Max(autumn, gale));
            if (precipTreeCount == 0 || GameSettings.Calm) amount = 0;
            ShowPrecip(PRECIP_LEAVES, amount, budget * amount);
        }

        /// <summary>Up to 128 of the broadleaves (spread over all of them if there are more): each crown's middle and reach.</summary>
        void GatherPrecipTrees()
        {
            int nt = seasonTrees.Count;
            var sum = new Vector3[nt];
            var top = new float[nt];
            var count = new int[nt];
            for (int k = 0; k < seasonLobes.Count; k++)
            {
                var lobe = seasonLobes[k];
                sum[lobe.tree] += lobe.centre;
                top[lobe.tree] = Mathf.Max(top[lobe.tree], lobe.centre.y);
                count[lobe.tree]++;
            }
            int step = Mathf.Max(1, Mathf.CeilToInt(nt / 128f));
            precipTreeCount = 0;
            for (int i = 0; i < nt && precipTreeCount < 128; i += step)
            {
                if (count[i] == 0) continue;
                var c = sum[i] / count[i];
                float reach = 1.2f;
                for (int k = 0; k < seasonLobes.Count; k++)
                    if (seasonLobes[k].tree == i) reach = Mathf.Max(reach, Vector3.Distance(new Vector3(seasonLobes[k].centre.x, 0, seasonLobes[k].centre.z), new Vector3(c.x, 0, c.z)) + 1f);
                precipTrees[precipTreeCount] = new Vector4(c.x, Mathf.Max(c.y, top[i] - 0.5f), c.z, reach);
                precipTreeOf[precipTreeCount] = i;
                precipTreeCount++;
            }
        }

        /// <summary>The leaves' trees are gathered again after the world is built again (WorldGraphics8).</summary>
        void ForgetPrecipTrees() => precipTreeCount = 0;
    }
}
