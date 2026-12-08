using System.Collections.Generic;
using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// Headlights in the air (graphics round 8). After dark a lorry's, the yard tractor's or a car's headlights lit only
    /// the ground ahead of it (WorldNight's beams); in rain, fog or snow the drops and the mist light up too, so a vehicle
    /// coming up the yard pushes two cones of light ahead of it as the lamps' shafts already show (WorldHalos). Each beam
    /// on the ground gets a fan of light in the air over it: a sheet sloping from the lamps down to where the beam meets
    /// the ground and a sheet standing up along it, bright at the lamps, soft at their edges and fading out ahead, added to
    /// the picture as the halos are (and fading into the far fog). Only outdoors (a forklift's lamps light no weather in the
    /// hall), and only while the air holds something to light: nothing in clear air, most in fog.
    /// </summary>
    public sealed partial class WorldView
    {
        static readonly List<Transform> airBeams = new List<Transform>();
        static readonly Dictionary<Mesh, Mesh> airMeshes = new Dictionary<Mesh, Mesh>();
        static Material airMat;
        static readonly Color AIR_COLOUR = Palette.Hex("#fff0d6");
        float airShown = -1;
        static bool airOn;

        static Material AirMaterial() => airMat != null ? airMat : airMat = Additive("#fff0d6", "WareFlow headlights in the air");

        /// <summary>The light in the air over a beam on the ground (from WorldNight.Beam; not a forklift's).</summary>
        static void AirBeam(Transform headlights, Mesh ground)
        {
            if (ground == null || ground == beamForklift) return;
            if (!airMeshes.TryGetValue(ground, out var m) || m == null) airMeshes[ground] = m = AirMesh(ground.bounds);
            var t = Child(headlights, "in the air", m, AirMaterial());
            t.gameObject.SetActive(airOn);
            airBeams.Add(t);
        }

        /// <summary>
        /// The fan over a beam on the ground from x = `b.min.x` (at the lamps) `b.size.x` ahead and `b.size.z` wide there:
        /// a sloping sheet and an upright one, each three across (dark at its edges), bright at the lamps and gone ahead.
        /// </summary>
        static Mesh AirMesh(Bounds b)
        {
            float x0 = b.min.x, len = b.size.x, w = b.size.z;
            const float LAMP_Y = 0.95f;
            float[] us = { 0, 0.12f, 0.35f, 0.65f, 1 };
            float[] alphas = { 0.45f, 0.4f, 0.25f, 0.1f, 0 };
            // across each sheet: dark at its edges, soft towards its middle (five across, so no edge shows)
            float[] across = { 0, 0.3f, 1, 0.3f, 0 };
            var v = new List<Vector3>();
            var c = new List<Color>();
            var tris = new List<int>();
            void Sheet(System.Func<float, (Vector3 a, Vector3 mid, Vector3 b)> at, float strength)
            {
                int start = v.Count, n = across.Length;
                for (int i = 0; i < us.Length; i++)
                {
                    var (a, mid, bb) = at(us[i]);
                    for (int j = 0; j < n; j++)
                    {
                        float t = (float)j / (n - 1);
                        v.Add(t < 0.5f ? Vector3.Lerp(a, mid, t * 2) : Vector3.Lerp(mid, bb, t * 2 - 1));
                        c.Add(new Color(1, 1, 1, alphas[i] * across[j] * strength));
                    }
                    if (i == 0) continue;
                    int q = start + i * n, p = q - n;
                    for (int j = 0; j < n - 1; j++) tris.AddRange(new[] { p + j, q + j, p + j + 1, p + j + 1, q + j, q + j + 1 });
                }
            }
            // sloping from the lamps to where the beam meets the ground, widening as it goes
            Sheet(u =>
            {
                float x = x0 + u * len * 0.95f, y = Mathf.Lerp(LAMP_Y, 0.08f, u), half = Mathf.Lerp(0.45f, w / 2, u);
                return (new Vector3(x, y, -half), new Vector3(x, y, 0), new Vector3(x, y, half));
            }, 1);
            // standing up along it, spreading up and down from the lamps' height
            Sheet(u =>
            {
                float x = x0 + u * len * 0.95f;
                return (new Vector3(x, Mathf.Lerp(LAMP_Y, 0.05f, u), 0), new Vector3(x, Mathf.Lerp(LAMP_Y, 0.55f, u), 0), new Vector3(x, Mathf.Lerp(LAMP_Y, 1.7f, u), 0));
            }, 0.55f);
            var m = new Mesh { name = "Headlights in the air" };
            m.SetVertices(v);
            m.SetColors(c);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// How much the air lights up this frame (from WorldGraphics8): after dark, in fog most, rain and snow a little
        /// less, clear air not at all; the beams shown only while there is some.
        /// </summary>
        void UpdateAirBeams()
        {
            float k = night * Mathf.Clamp01(Mathf.Max(look.fog, Mathf.Max(look.rain * 0.75f, look.snow * 0.85f)));
            bool on = k > 0.01f && !BenchNoPrecip;
            if (on != airOn)
            {
                airOn = on;
                airBeams.RemoveAll(t => t == null);
                foreach (var t in airBeams) t.gameObject.SetActive(on);
            }
            if (on && Mathf.Abs(k - airShown) > 0.01f)
            {
                airShown = k;
                var col = AIR_COLOUR;
                col.a = 0.4f * k;
                AirMaterial().SetColor("_BaseColor", col);
            }
        }
    }
}
