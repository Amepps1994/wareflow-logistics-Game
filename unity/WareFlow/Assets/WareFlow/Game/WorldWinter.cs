using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;

namespace WareFlow.Game
{
    /// <summary>
    /// Winter on the site (real-world pass 7; drawn only, nothing in the simulation). When snow lies, the yard is cleared
    /// as a site's snow and ice plan has it (loading bays, vehicle routes and walkways first) and the snow is pushed into
    /// heaps where nothing drives: at the ends of the marshalling bays, along the hedge on the yard's south edge, beside the
    /// apron. The heaps grow while it lies and outlast it, greying and settling as they melt. And on a freezing evening or
    /// in the small hours of a cold day, or while it snows, the council's gritter goes along the public road every hour
    /// and a half or so each way, its beacons flashing (WorldTraffic spawns it; TrafficModels draws it).
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>Snow heaps as after a fall this deep (0..1) and the gritter out, for the pictures (HudShot "real7:winter:1"), or null.</summary>
        [System.NonSerialized] public float? debugWinter;

        Transform winterRoot;
        readonly List<Transform> heaps = new List<Transform>();
        readonly List<Vector3> heapScale = new List<Vector3>();
        /// <summary>How much snow is in the heaps (0..1: grows while snow lies, melts away slower than the snow on the ground).</summary>
        float heapDepth;
        float heapShown = -1;
        readonly double[] nextGritter = { double.NaN, double.NaN, double.NaN };

        /// <summary>Where the heaps go: plan x, z, their length and which way they run (true: along x), for this layout.</summary>
        static List<(float x, float z, float len, bool alongX)> HeapSpots(SiteLayout L)
        {
            var spots = new List<(float, float, float, bool)>
            {
                // the east end of the marshalling bays, clear of the spine road
                (4, 19, 5, false), (6.5f, 28.5f, 4, true), (11, 18.5f, 4.5f, false),
                // the west end, between the bays and the connector road
                (-48.5f, 23.5f, 8, false),
                // along the hedge on the yard's south edge (west of the gate and its flags)
                (-46, 43.6f, 7, true), (-29, 43.6f, 6, true), (-11, 43.6f, 7, true),
            };
            // beside the classic building's apron, east of its doors
            if (!L.hub) spots.Add((14, -5, 5, true));
            return spots;
        }

        static readonly Dictionary<int, Mesh> heapMeshes = new Dictionary<int, Mesh>();

        /// <summary>A heap of pushed snow `len` long along x: lumps of it, lower at the ends, grey and gritty at its foot.</summary>
        static Mesh HeapMesh(int seed, float len)
        {
            int key = seed * 100 + Mathf.RoundToInt(len * 4);
            if (heapMeshes.TryGetValue(key, out var hit) && hit != null) return hit;
            var b = new GeoBuilder();
            var r = new System.Random(seed);
            int n = Mathf.Max(3, Mathf.RoundToInt(len / 1.1f));
            for (int k = 0; k < n; k++)
            {
                float t = n == 1 ? 0.5f : (float)k / (n - 1);
                float x = (t - 0.5f) * len;
                float end = 1 - Mathf.Abs(t - 0.5f) * 0.9f;
                float rad = (0.75f + 0.45f * (float)r.NextDouble()) * end + 0.35f;
                var o = new GeoBuilder.PartOpts { ao = 0.86f, top = 1.08f, sy = 0.55f + 0.2f * (float)r.NextDouble(), sx = 1.2f, sz = 1, surface = Surface.None };
                b.Blob(rad, x, rad * 0.25f, (float)(r.NextDouble() - 0.5) * 0.6f, "#f8fafc", 0.22f, seed * 13 + k, 10, 7, o);
            }
            var m = b.Build($"snow heap {seed}", true);
            heapMeshes[key] = m;
            return m;
        }

        /// <summary>The heaps built for the layout now on screen (once per world: they go with the static world's root).</summary>
        void BuildWinter(SiteLayout L)
        {
            heaps.Clear();
            heapScale.Clear();
            winterRoot = new GameObject("Snow heaps").transform;
            winterRoot.SetParent(staticRoot, false);
            int i = 0;
            foreach (var (x, z, len, alongX) in HeapSpots(L))
            {
                var t = MeshChild(winterRoot, $"heap {i}", HeapMesh(31 + i, len), VertexMaterial());
                t.localPosition = W(x, 0, z);
                t.localRotation = Quaternion.Euler(0, alongX ? 0 : 90, 0);
                heaps.Add(t);
                heapScale.Add(Vector3.one);
                t.gameObject.SetActive(false);
                i++;
            }
            heapShown = -1;
        }

        /// <summary>
        /// The heaps for the snow lying now: they build up as the yard is cleared (while snow lies) and melt away about three
        /// times slower than the snow on the ground goes, settling lower and greyer as they do.
        /// </summary>
        void UpdateWinter(SiteLayout L, float dt)
        {
            if (winterRoot == null) BuildWinter(L);
            float want = debugWinter ?? lying;
            if (debugWinter.HasValue) heapDepth = debugWinter.Value;
            else if (want > heapDepth) heapDepth += (want - heapDepth) * Mathf.Min(1, dt * 0.05f);
            else heapDepth += (want - heapDepth) * Mathf.Min(1, dt * 0.0027f);
            // the fallen leaves are under the snow while it lies (WorldSeasons)
            bool leaves = litterWanted && (debugWinter ?? lying) < 0.4f;
            if (litterRenderer != null && litterRenderer.enabled != leaves) litterRenderer.enabled = leaves;
            float d = heapDepth < 0.02f ? 0 : heapDepth;
            if (Mathf.Abs(d - heapShown) < 0.005f) return;
            heapShown = d;
            for (int i = 0; i < heaps.Count; i++)
            {
                var h = heaps[i];
                bool on = d > 0;
                if (h.gameObject.activeSelf != on) h.gameObject.SetActive(on);
                if (!on) continue;
                float grow = Mathf.Sqrt(d);
                h.localScale = new Vector3(0.55f + 0.45f * grow, 0.15f + 0.85f * d, 0.55f + 0.45f * grow);
            }
        }

        /// <summary>Gritting weather now: snow falling or lying, or a cold day's evening and small hours (a frost forecast).</summary>
        bool GrittingWeather(GameState s, double hour)
        {
            if (debugWinter.HasValue) return debugWinter.Value > 0;
            var w = WeatherSystem.CurrentWeather(s);
            if (w.kind == WeatherKind.snow || lying > 0.2f) return true;
            return s.weather != null && s.weather.tempC <= 3 && (hour >= 17 || hour < 7);
        }

        /// <summary>The gritter is due on lane `li` (WorldTraffic asks every step): every hour and a half of game time each way while it grits.</summary>
        bool GritterDue(GameState s, int li, double now, double hour)
        {
            if (li < 0 || li >= nextGritter.Length) return false;
            if (!GrittingWeather(s, hour))
            {
                nextGritter[li] = double.NaN;
                return false;
            }
            // (for the pictures: one on each way whenever none is)
            if (debugWinter.HasValue)
            {
                foreach (var v in traffic)
                    if (v.kind == TrafficModels.Kind.gritter && ReferenceEquals(v.lane, trafficLanes[li])) return false;
                return true;
            }
            // out soon after the gritting starts (the two ways a few minutes apart), then every 90 game minutes
            if (double.IsNaN(nextGritter[li])) nextGritter[li] = now + 20 + li * 45;
            if (now < nextGritter[li]) return false;
            nextGritter[li] = now + 90 * Balance.SIM_SECONDS_PER_GAME_MINUTE + li * 30;
            return true;
        }

        /// <summary>A gritter's beacons this moment: rotating, so they flash about three times in two seconds (steady with Reduced motion).</summary>
        static bool GritterBeacon(int id) => GameSettings.Calm || Mathf.FloorToInt(Time.unscaledTime * 3.2f + id * 0.37f) % 2 == 0;
    }
}
