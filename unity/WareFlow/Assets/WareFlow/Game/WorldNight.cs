using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim.Layout;

namespace WareFlow.Game
{
    /// <summary>
    /// What lights up after dark (the original `render/nightLights.ts`), all driven by one number, `night` (0 by day, 1 at
    /// night, from Daylight), so nothing here costs a real light: pools of lamplight on the ground under the yard's lamps,
    /// at the docks and under the high-bay lamps inside, and headlight beams ahead of moving vehicles (additive, skipped
    /// entirely by day); lit windows, screens and lamp heads glowing warm (GlowMaterial); and the warehouse lit from
    /// within, so whatever stands inside the building gets extra light and the cutaway reads at night (VertexLit's
    /// indoor light, a test of the world position against the building's box).
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>A pool of lamplight: centre on the plan, radius (m), height.</summary>
        public struct PoolSpot
        {
            public float x, z, r, y;
            public PoolSpot(float x, float z, float r, float y = 0.06f)
            {
                this.x = x; this.z = z; this.r = r; this.y = y;
            }
        }

        static Material poolMat, beamMat;
        static Mesh beamForklift, beamTractor;
        static readonly List<MeshRenderer> poolRenderers = new List<MeshRenderer>();
        static readonly List<MeshRenderer> beamRenderers = new List<MeshRenderer>();
        float night;

        /// <summary>Additive overlay: light added to what is under it, as strong as the night is.</summary>
        static Material Additive(string hex, string name)
        {
            var m = Overlay(hex, 0, 3);
            m.name = name;
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            m.SetFloat("_Additive", 1);
            return m;
        }

        static Material PoolMaterial() => poolMat != null ? poolMat : poolMat = Additive("#ffc27a", "WareFlow lamplight");

        static Material BeamMaterial() => beamMat != null ? beamMat : beamMat = Additive("#fff0d0", "WareFlow headlights");

        /// <summary>
        /// Pools of lamplight on the ground, merged into one mesh: discs whose light falls off from the middle (the
        /// original's glow texture: full, half at a third of the way out, a sixth at two thirds, none at the rim).
        /// </summary>
        Transform LightPools(Transform parent, IEnumerable<PoolSpot> spots, string name = "Lamplight")
        {
            const int SEG = 24;
            float[] radii = { 0, 0.35f, 0.7f, 1 };
            float[] alphas = { 1, 0.55f, 0.16f, 0 };
            var v = new List<Vector3>();
            var c = new List<Color>();
            var tris = new List<int>();
            foreach (var p in spots)
            {
                int o = v.Count;
                var at = W(p.x, p.y, p.z);
                v.Add(at);
                c.Add(Color.white);
                for (int r = 1; r < radii.Length; r++)
                    for (int i = 0; i < SEG; i++)
                    {
                        float a = i * Mathf.PI * 2 / SEG;
                        v.Add(at + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * (p.r * radii[r]));
                        c.Add(new Color(1, 1, 1, alphas[r]));
                    }
                for (int i = 0; i < SEG; i++) tris.AddRange(new[] { o, o + 1 + (i + 1) % SEG, o + 1 + i });
                for (int r = 1; r + 1 < radii.Length; r++)
                    for (int i = 0; i < SEG; i++)
                    {
                        int a = o + 1 + (r - 1) * SEG + i, b = o + 1 + (r - 1) * SEG + (i + 1) % SEG;
                        int d = o + 1 + r * SEG + i, e = o + 1 + r * SEG + (i + 1) % SEG;
                        tris.AddRange(new[] { a, b, d, b, e, d });
                    }
            }
            if (v.Count == 0) return null;
            var mesh = new Mesh { name = name, indexFormat = v.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            mesh.SetVertices(v);
            mesh.SetColors(c);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            var t = OwnedMesh.Own(Child(parent, name, mesh, PoolMaterial()), mesh);
            var mr = t.GetComponent<MeshRenderer>();
            poolRenderers.Add(mr);
            mr.enabled = night > 0.01f;
            return t;
        }

        /// <summary>
        /// A headlight beam on the ground `len` long and `width` wide from local x = `x0` along +x (the way the vehicles
        /// are modelled): narrow at the lamps and widening, bright near and fading out (the original's beam texture).
        /// </summary>
        static Mesh BeamMesh(float x0, float len, float width, float y)
        {
            float[] us = { 0, 0.45f, 1 };
            float[] alphas = { 0.9f, 0.45f, 0 };
            var v = new List<Vector3>();
            var c = new List<Color>();
            var tris = new List<int>();
            for (int i = 0; i < us.Length; i++)
            {
                float half = width / 2 * Mathf.Lerp(0.28f, 0.94f, us[i]);
                float x = x0 + 0.02f * len + us[i] * 0.95f * len;
                v.Add(new Vector3(x, y, -half));
                v.Add(new Vector3(x, y, half));
                c.Add(new Color(1, 1, 1, alphas[i]));
                c.Add(new Color(1, 1, 1, alphas[i]));
                if (i > 0)
                {
                    int q = i * 2;
                    tris.AddRange(new[] { q - 2, q, q - 1, q - 1, q, q + 1 });
                }
            }
            var m = new Mesh { name = "Headlight beam" };
            m.SetVertices(v);
            m.SetColors(c);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        static Transform Beam(Transform parent, Mesh mesh)
        {
            var t = Child(parent, "Headlights", mesh, BeamMaterial());
            beamRenderers.Add(t.GetComponent<MeshRenderer>());
            t.gameObject.SetActive(false);
            return t;
        }

        static readonly Dictionary<Sim.TruckKind, Mesh> truckBeams = new Dictionary<Sim.TruckKind, Mesh>();

        static Mesh TruckBeam(Sim.TruckKind kind)
        {
            if (!truckBeams.TryGetValue(kind, out var m)) truckBeams[kind] = m = BeamMesh((float)Sim.Config.Vehicles.TRUCK_SPECS[kind].frontOverhang + 0.2f, 10, 3.6f, 0.07f);
            return m;
        }

        static Mesh ForkliftBeam() => beamForklift != null ? beamForklift : beamForklift = BeamMesh(0.75f, 4.0f, 2.2f, 0.04f);

        static Mesh TractorBeam() => beamTractor != null ? beamTractor : beamTractor = BeamMesh((float)Sim.Systems.YardSystem.TRACTOR.frontOverhang + 0.1f, 7, 3, 0.07f);

        /// <summary>Whether the night's beams show at all (skipped entirely by day).</summary>
        bool BeamsOn => night > 0.01f;

        /// <summary>The building whose inside the indoor light fills (the classic one or the hub's longer one).</summary>
        static void SetIndoorBuilding(BuildingBox b)
        {
            // in Unity's frame: plan z is -z, so the box's z runs from -z1 to -z0
            Shader.SetGlobalVector("_WfIndoorBox", new Vector4((float)b.x0 + 0.05f, (float)-b.z1 + 0.05f, (float)b.x1 - 0.05f, (float)-b.z0 - 0.05f));
            Shader.SetGlobalFloat("_WfIndoorTop", (float)b.height - 0.45f);
        }

        /// <summary>Turn the night lighting up or down; once a frame.</summary>
        void SetNight(float value)
        {
            night = Mathf.Clamp01(value);
            if (glowMat != null)
            {
                glowMat.SetColor("_GlowColor", Palette.Hex("#ffd79a"));
                glowMat.SetFloat("_Emission", night * 1.1f);
            }
            if (poolMat != null) poolMat.SetColor("_BaseColor", WithAlpha("#ffc27a", night * 0.6f));
            if (beamMat != null) beamMat.SetColor("_BaseColor", WithAlpha("#fff0d0", night * 0.5f));
            bool on = night > 0.01f;
            poolRenderers.RemoveAll(r => r == null);
            foreach (var r in poolRenderers) if (r.enabled != on) r.enabled = on;
            // the light inside the warehouse: a warm white, as strong as the night is (linear, handed over as it is)
            var indoor = Palette.Hex("#fff4e2").linear * (night * 0.62f);
            Shader.SetGlobalVector("_WfIndoor", new Vector4(indoor.r, indoor.g, indoor.b, 0));
        }

        static Color WithAlpha(string hex, float a)
        {
            var c = Palette.Hex(hex);
            c.a = a;
            return c;
        }
    }
}
