using System.Collections.Generic;
using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// The lamps' light in the air after dark: in rain, fog or snow each yard lamp and dock floodlight wears a soft halo
    /// round its head, and its cone of light shows as a pale shaft down to its pool, as the drops and the mist scatter it;
    /// in clear air there is only a faint glow round the head. Each lamp is a few triangles facing the camera (the halo a
    /// disc, the shaft a strip turned about the upright towards the camera), rebuilt each frame from the lamps' heads while
    /// they show (after dark only), and added to the picture through Overlay's additive blend, which fades them into the
    /// far fog as the lamps' pools fade; the halo's middle passes 1.0 at night, so the bloom (PostStack) softens it. The
    /// hall's high-bay lamps have none (no weather comes indoors). They cost a few hundred vertices.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>One group of lamps (as LightPools builds them): its mesh, the lamps' heads and how high they stand over their pools.</summary>
        sealed class HaloSet
        {
            public MeshRenderer renderer;
            public Mesh mesh;
            public Vector3[] heads;
            public float height, pool;
            public Vector3[] verts;
            public Color[] cols;
        }

        static readonly List<HaloSet> haloSets = new List<HaloSet>();
        static Material haloMat;

        /// <summary>The halo's rings (share of its radius) and their opacity; the shaft's columns across.</summary>
        static readonly float[] HALO_RINGS = { 0.3f, 1 };
        static readonly float[] HALO_RING_ALPHA = { 0.32f, 0 };
        const int HALO_SEG = 12;
        /// <summary>Vertices a lamp takes: the halo (its middle and two rings) and the shaft (three across, at the top, two thirds down and the foot).</summary>
        const int HALO_VERTS = 1 + 2 * HALO_SEG + 9;
        /// <summary>The lamps' warm white in the air, its opacity at full night, and how much brighter its middle shines then (for the bloom).</summary>
        static readonly Color HALO_COLOUR = Palette.Hex("#ffd9a8");
        const float HALO_ALPHA = 0.75f, HALO_BOOST = 1.7f;

        static Material HaloMaterial()
        {
            if (haloMat != null) return haloMat;
            haloMat = Additive("#ffd9a8", "WareFlow lamp halos");
            haloMat.SetFloat("_HdrBoost", HALO_BOOST);
            return haloMat;
        }

        /// <summary>A group of lamps' halos and shafts (LightPools calls it for the outdoor lamps, whatever draws their pools).</summary>
        void Halos(Transform parent, IEnumerable<PoolSpot> spots, string name, float height)
        {
            var heads = new List<Vector3>();
            float pool = 0;
            foreach (var p in spots)
            {
                heads.Add(W(p.x, p.y + height, p.z));
                pool = Mathf.Max(pool, p.r);
            }
            if (heads.Count == 0) return;
            var mesh = new Mesh { name = name + " halos" };
            mesh.MarkDynamic();
            int n = heads.Count * HALO_VERTS;
            var set = new HaloSet { mesh = mesh, heads = heads.ToArray(), height = height, pool = pool, verts = new Vector3[n], cols = new Color[n] };
            // the triangles never change: each halo a fan and a ring of quads, each shaft two quads
            var tris = new List<int>();
            for (int k = 0; k < heads.Count; k++)
            {
                int o = k * HALO_VERTS;
                for (int i = 0; i < HALO_SEG; i++) tris.AddRange(new[] { o, o + 1 + i, o + 1 + (i + 1) % HALO_SEG });
                for (int i = 0; i < HALO_SEG; i++)
                {
                    int a = o + 1 + i, b = o + 1 + (i + 1) % HALO_SEG, c = a + HALO_SEG, d = b + HALO_SEG;
                    tris.AddRange(new[] { a, c, b, b, c, d });
                }
                int s = o + 1 + 2 * HALO_SEG;
                for (int row = 0; row < 2; row++)
                {
                    int r0 = s + row * 3, r1 = r0 + 3;
                    tris.AddRange(new[] { r0, r1, r0 + 1, r0 + 1, r1, r1 + 1, r0 + 1, r1 + 1, r0 + 2, r0 + 2, r1 + 1, r1 + 2 });
                }
            }
            mesh.SetVertices(set.verts);
            mesh.SetColors(set.cols);
            mesh.SetTriangles(tris, 0);
            // the bounds round every head and its pool, with room for the largest halo
            var b0 = new Bounds(set.heads[0], Vector3.zero);
            foreach (var h in set.heads)
            {
                b0.Encapsulate(h + new Vector3(0, 5, 0));
                b0.Encapsulate(h - new Vector3(0, height + 1, 0));
            }
            b0.Expand(new Vector3(2 * (pool + 5), 0, 2 * (pool + 5)));
            mesh.bounds = b0;
            var t = OwnedMesh.Own(Child(parent, name + " halos", mesh, HaloMaterial()), mesh);
            set.renderer = t.GetComponent<MeshRenderer>();
            set.renderer.enabled = false;
            haloSets.Add(set);
        }

        /// <summary>
        /// The halos for this frame (after SetNight): hidden by day; after dark each lamp's halo faces the camera, as large
        /// and as bright as the air is thick with rain, fog or snow, its shaft showing only in them.
        /// </summary>
        void UpdateHalos(Camera cam)
        {
            haloSets.RemoveAll(h => h.renderer == null);
            bool on = night > 0.01f && cam != null;
            foreach (var h in haloSets) if (h.renderer.enabled != on) h.renderer.enabled = on;
            if (!on || haloSets.Count == 0) return;
            // how thick the air is: fog most, then rain, then snow; a faint glow in clear air
            float mist = Mathf.Clamp01(Mathf.Max(look.fog, Mathf.Max(look.rain * 0.85f, look.snow * 0.7f)));
            HaloMaterial().SetColor(ID_NIGHT_BASE, WithAlpha(HALO_COLOUR, night * HALO_ALPHA));
            var right = cam.transform.right;
            var up = cam.transform.up;
            // the shaft turns about the upright to face the camera
            var side = new Vector3(right.x, 0, right.z);
            side = side.sqrMagnitude > 1e-6f ? side.normalized : Vector3.right;
            float radius = 1.1f + 2.4f * mist;
            float glow = 0.22f + 0.78f * mist;
            float shaft = 0.5f * mist;
            foreach (var h in haloSets) FillHalos(h, right * radius, up * radius, side, glow, shaft);
        }

        static void FillHalos(HaloSet h, Vector3 right, Vector3 up, Vector3 side, float glow, float shaft)
        {
            var v = h.verts;
            var c = h.cols;
            float top = 0.35f, foot = Mathf.Max(0.8f, h.pool * 0.7f);
            for (int k = 0; k < h.heads.Length; k++)
            {
                int o = k * HALO_VERTS;
                var at = h.heads[k];
                v[o] = at;
                c[o] = new Color(1, 1, 1, glow);
                for (int r = 0; r < 2; r++)
                    for (int i = 0; i < HALO_SEG; i++)
                    {
                        float a = i * Mathf.PI * 2 / HALO_SEG;
                        v[o + 1 + r * HALO_SEG + i] = at + (right * Mathf.Cos(a) + up * Mathf.Sin(a)) * HALO_RINGS[r];
                        c[o + 1 + r * HALO_SEG + i] = new Color(1, 1, 1, glow * HALO_RING_ALPHA[r]);
                    }
                // the shaft: from just under the head down to the pool, narrow at the lamp and wide at the ground, bright
                // down its middle and fading to its edges and to nothing at the ground (so it shows no edge there)
                int s = o + 1 + 2 * HALO_SEG;
                var head = at - new Vector3(0, 0.25f, 0);
                var ground = at - new Vector3(0, h.height - 0.05f, 0);
                var clear = new Color(1, 1, 1, 0);
                for (int row = 0; row < 3; row++)
                {
                    float f = row == 0 ? 0 : row == 1 ? 0.65f : 1;
                    var mid = Vector3.Lerp(head, ground, f);
                    float half = Mathf.Lerp(top, foot, f);
                    int q = s + row * 3;
                    v[q] = mid - side * half;
                    v[q + 1] = mid;
                    v[q + 2] = mid + side * half;
                    c[q] = clear;
                    c[q + 1] = new Color(1, 1, 1, shaft * (row == 0 ? 1 : row == 1 ? 0.4f : 0));
                    c[q + 2] = clear;
                }
            }
            h.mesh.SetVertices(v);
            h.mesh.SetColors(c);
        }
    }
}
