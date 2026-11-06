using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The traffic heat map on the warehouse floor (the original `render/layers/heatmap.ts`, over Sim/UiModel/TrafficViews):
    /// a translucent patch over each lane and stretch of the cross aisle, coloured by its band from light to jammed, with
    /// diagonal stripes from congested up so the band does not rest on colour alone (the floor labels name it too:
    /// Hud.HeatLabels). Off unless the player turns it on (the HUD's Forklift traffic section); drawn only with the roof
    /// lifted. Not pickable: the patches have no collider and Picking never looks at them, so clicks go to what stands on
    /// them. Flat overlay colour, never writing depth (Shaders/Overlay.shader), like the markers.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>Each band's opacity on the floor (quiet shows nothing).</summary>
        static readonly float[] HEAT_OPACITY = { 0, 0.22f, 0.32f, 0.42f, 0.5f };

        /// <summary>Above the floor paint and the wear decals (FLOOR_Y + 0.01–0.02), under anything standing on the floor.</summary>
        const double HEAT_LIFT = 0.045;

        /// <summary>Re-read the traffic record this often (sim seconds): the buckets move on every ten game minutes.</summary>
        const double HEAT_EVERY = 5;

        /// <summary>Metres of floor one repeat of the stripe texture covers (four stripes), the same on a long aisle and a short lane.</summary>
        const float HEAT_STRIPE_METRES = 3.2f;

        sealed class HeatPatch
        {
            public Transform patch, stripes;
            public MeshRenderer renderer;
            public Mesh mesh;
        }

        Transform heatRoot;
        readonly Dictionary<string, HeatPatch> heatPatches = new Dictionary<string, HeatPatch>();
        Material[] heatMats;
        Material heatStripeMat;
        static Texture2D heatStripes;
        double heatReadAt = double.NegativeInfinity;
        string heatSite;
        bool heatShown;
        List<ZoneHeat> heatZones = new List<ZoneHeat>();

        /// <summary>The zones as last read, busiest first, while the heat map is on the floor (its labels read them), or null.</summary>
        public List<ZoneHeat> HeatZones => heatShown ? heatZones : null;

        /// <summary>The stripes the congested and jammed patches carry: dark diagonal bands where the texture covers.</summary>
        static Texture2D HeatStripes()
        {
            if (heatStripes != null) return heatStripes;
            const int N = 64;
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                    px[y * N + x] = new Color32(255, 255, 255, (byte)((x + y) % 16 < 6 ? 255 : 0));
            heatStripes = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = "Heat stripes", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            heatStripes.SetPixels32(px);
            heatStripes.Apply(false);
            return heatStripes;
        }

        void BuildHeatmap()
        {
            heatRoot = new GameObject("Traffic heat map").transform;
            heatRoot.SetParent(transform, false);
            heatMats = new Material[5];
            for (int b = 0; b < 5; b++) heatMats[b] = Overlay(TrafficViews.HEAT_COLOR[b], HEAT_OPACITY[b], 1);
            // the stripes darken the colour under them, as the original's striped map multiplies it
            heatStripeMat = Overlay("#000000", 0.3f, 2);
            heatStripeMat.SetTexture("_MainTex", HeatStripes());
            heatRoot.gameObject.SetActive(false);
        }

        /// <summary>A flat quad over a zone's floor area, its texture coordinates in metres so the stripes keep their size.</summary>
        static void HeatQuad(Mesh m, ZoneHeat z)
        {
            float y = (float)(FLOOR_Y + HEAT_LIFT);
            var v = new[] { W(z.x0, y, z.z0), W(z.x1, y, z.z0), W(z.x1, y, z.z1), W(z.x0, y, z.z1) };
            float k = 1f / HEAT_STRIPE_METRES;
            var uv = new[]
            {
                new Vector2((float)z.x0 * k, (float)z.z0 * k), new Vector2((float)z.x1 * k, (float)z.z0 * k),
                new Vector2((float)z.x1 * k, (float)z.z1 * k), new Vector2((float)z.x0 * k, (float)z.z1 * k),
            };
            m.Clear();
            m.vertices = v;
            m.uv = uv;
            m.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            m.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            m.RecalculateBounds();
        }

        HeatPatch NewHeatPatch(string id)
        {
            var hp = new HeatPatch { mesh = new Mesh { name = $"heat:{id}" } };
            hp.patch = Child(heatRoot, $"heat:{id}", hp.mesh, heatMats[0]);
            hp.renderer = hp.patch.GetComponent<MeshRenderer>();
            hp.stripes = Child(hp.patch, "Stripes", hp.mesh, heatStripeMat);
            hp.stripes.gameObject.SetActive(false);
            heatPatches[id] = hp;
            return hp;
        }

        /// <summary>Show the heat map (on, and the warehouse open to view), re-reading the record every few sim seconds.</summary>
        void SyncHeatmap(GameState s, bool interior)
        {
            var hud = GetComponent<Hud>();
            bool on = hud != null && hud.HeatmapOn;
            heatShown = on && interior;
            if (heatRoot == null)
            {
                if (!on) return;
                BuildHeatmap();
            }
            if (heatRoot.gameObject.activeSelf != heatShown) heatRoot.gameObject.SetActive(heatShown);
            if (!on) return;
            if (heatSite == s.siteId && s.time - heatReadAt < HEAT_EVERY && s.time >= heatReadAt) return;
            heatSite = s.siteId;
            heatReadAt = s.time;
            heatZones = TrafficViews.View(s).zones;
            var seenZones = new HashSet<string>();
            foreach (var z in heatZones)
            {
                seenZones.Add(z.id);
                if (!heatPatches.TryGetValue(z.id, out var hp)) hp = NewHeatPatch(z.id);
                HeatQuad(hp.mesh, z);
                int band = Mathf.Clamp(z.band, 0, 4);
                if (hp.renderer.sharedMaterial != heatMats[band]) hp.renderer.sharedMaterial = heatMats[band];
                hp.patch.gameObject.SetActive(band >= 1);
                hp.stripes.gameObject.SetActive(band >= 3);
            }
            List<string> gone = null;
            foreach (var kv in heatPatches) if (!seenZones.Contains(kv.Key)) (gone ??= new List<string>()).Add(kv.Key);
            if (gone == null) return;
            foreach (var id in gone)
            {
                var hp = heatPatches[id];
                if (hp.patch != null)
                {
                    if (Application.isPlaying) Destroy(hp.patch.gameObject);
                    else DestroyImmediate(hp.patch.gameObject);
                }
                if (hp.mesh != null)
                {
                    if (Application.isPlaying) Destroy(hp.mesh);
                    else DestroyImmediate(hp.mesh);
                }
                heatPatches.Remove(id);
            }
        }
    }
}
