using System.Collections.Generic;
using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// Soft contact shadows baked onto the ground (the original's `render/contactShadows.ts`): a darkening that fades out
    /// within a metre or two of where a wall, a rack or a container meets the floor. The ambient occlusion that grounds
    /// everything, sun or no sun. One merged, transparent mesh per layer, built once; points are on the plan (x east,
    /// z south), turned to Unity's frame as the mesh is made.
    /// </summary>
    public sealed class ContactShadows
    {
        /// <summary>Fraction of the strength left at each ring, from the edge outwards (an approximation of an exponential fade).</summary>
        static readonly (float d, float a)[] RINGS = { (0, 1), (0.35f, 0.32f), (1, 0) };

        static Material material;

        /// <summary>The shadows' material: a dark grey whose strength is each vertex's alpha, over what is under it.</summary>
        public static Material Material()
        {
            if (material != null) return material;
            var baseMat = Resources.Load<Material>("WareFlowOverlay");
            material = baseMat != null ? new Material(baseMat) : new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            material.name = "WareFlow contact shadows";
            material.SetColor("_BaseColor", Palette.Hex("#1c1f24"));
            material.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.LessEqual);
            // drawn after the opaque world, before the markers
            material.renderQueue = 2990;
            return material;
        }

        readonly List<Vector3> pos = new List<Vector3>();
        readonly List<Color> col = new List<Color>();

        void Tri(float ax, float az, float aa, float bx, float bz, float ba, float cx, float cz, float ca, float y)
        {
            pos.Add(new Vector3(ax, y, -az));
            pos.Add(new Vector3(bx, y, -bz));
            pos.Add(new Vector3(cx, y, -cz));
            col.Add(new Color(1, 1, 1, aa));
            col.Add(new Color(1, 1, 1, ba));
            col.Add(new Color(1, 1, 1, ca));
        }

        /// <summary>A shadow strip along the segment a→b that fades out over `r` metres in direction (nx, nz) (a unit vector, normally away from the wall).</summary>
        public ContactShadows Edge(float ax, float az, float bx, float bz, float nx, float nz, float r, float strength, float y)
        {
            for (int i = 0; i < RINGS.Length - 1; i++)
            {
                var (d0, a0) = RINGS[i];
                var (d1, a1) = RINGS[i + 1];
                float o0x = nx * r * d0, o0z = nz * r * d0, o1x = nx * r * d1, o1z = nz * r * d1;
                float s0 = strength * a0, s1 = strength * a1;
                Tri(ax + o0x, az + o0z, s0, bx + o0x, bz + o0z, s0, bx + o1x, bz + o1z, s1, y);
                Tri(ax + o0x, az + o0z, s0, bx + o1x, bz + o1z, s1, ax + o1x, az + o1z, s1, y);
            }
            return this;
        }

        /// <summary>A rounded fade around the outside of a corner at (x, z), between the directions a0 and a1 (radians).</summary>
        void Corner(float x, float z, float a0, float a1, float r, float strength, float y)
        {
            const int steps = 3;
            for (int k = 0; k < steps; k++)
            {
                float t0 = a0 + (a1 - a0) * k / steps, t1 = a0 + (a1 - a0) * (k + 1) / steps;
                float c0 = Mathf.Cos(t0), s0 = Mathf.Sin(t0), c1 = Mathf.Cos(t1), s1 = Mathf.Sin(t1);
                for (int i = 0; i < RINGS.Length - 1; i++)
                {
                    var (d0, al0) = RINGS[i];
                    var (d1, al1) = RINGS[i + 1];
                    float p0 = strength * al0, p1 = strength * al1;
                    // the innermost ring starts at the corner itself: one triangle, not a quad
                    if (d0 > 0) Tri(x + c0 * r * d0, z + s0 * r * d0, p0, x + c1 * r * d0, z + s1 * r * d0, p0, x + c1 * r * d1, z + s1 * r * d1, p1, y);
                    Tri(x + c0 * r * d0, z + s0 * r * d0, p0, x + c1 * r * d1, z + s1 * r * d1, p1, x + c0 * r * d1, z + s0 * r * d1, p1, y);
                }
            }
        }

        /// <summary>
        /// Shadow all round a box standing on the ground from (x0, z0) to (x1, z1), fading out over `r` metres; `fill`
        /// also darkens the ground under it (for open frames such as racks), 0 for solid boxes.
        /// </summary>
        public ContactShadows Around(float x0, float z0, float x1, float z1, float r, float strength, float y, float fill = 0)
        {
            Edge(x0, z0, x1, z0, 0, -1, r, strength, y);
            Edge(x1, z1, x0, z1, 0, 1, r, strength, y);
            Edge(x0, z1, x0, z0, -1, 0, r, strength, y);
            Edge(x1, z0, x1, z1, 1, 0, r, strength, y);
            Corner(x1, z0, -Mathf.PI / 2, 0, r, strength, y);
            Corner(x1, z1, 0, Mathf.PI / 2, r, strength, y);
            Corner(x0, z1, Mathf.PI / 2, Mathf.PI, r, strength, y);
            Corner(x0, z0, Mathf.PI, Mathf.PI * 1.5f, r, strength, y);
            if (fill > 0)
            {
                Tri(x0, z0, fill, x1, z1, fill, x1, z0, fill, y);
                Tri(x0, z0, fill, x0, z1, fill, x1, z1, fill, y);
            }
            return this;
        }

        /// <summary>`Around` for a box centred at (x, z), `w` along x and `d` along z, optionally turned a quarter (rotated containers).</summary>
        public ContactShadows AroundBox(float x, float z, float w, float d, float r, float strength, float y, bool quarterTurn = false)
        {
            float hw = (quarterTurn ? d : w) / 2, hd = (quarterTurn ? w : d) / 2;
            return Around(x - hw, z - hd, x + hw, z + hd, r, strength, y);
        }

        /// <summary>
        /// A round soft shadow centred at (x, z): full strength in the middle, fading out by `r` metres (under a tree's
        /// crown, at the foot of a light pole or a bollard), in `seg` slices round.
        /// </summary>
        public ContactShadows Disc(float x, float z, float r, float strength, float y, int seg = 10)
        {
            for (int k = 0; k < seg; k++)
            {
                float t0 = Mathf.PI * 2 * k / seg, t1 = Mathf.PI * 2 * (k + 1) / seg;
                float c0 = Mathf.Cos(t0), s0 = Mathf.Sin(t0), c1 = Mathf.Cos(t1), s1 = Mathf.Sin(t1);
                for (int i = 0; i < RINGS.Length - 1; i++)
                {
                    var (d0, a0) = RINGS[i];
                    var (d1, a1) = RINGS[i + 1];
                    float p0 = strength * a0, p1 = strength * a1;
                    if (d0 > 0) Tri(x + c0 * r * d0, z + s0 * r * d0, p0, x + c1 * r * d0, z + s1 * r * d0, p0, x + c1 * r * d1, z + s1 * r * d1, p1, y);
                    Tri(x + c0 * r * d0, z + s0 * r * d0, p0, x + c1 * r * d1, z + s1 * r * d1, p1, x + c0 * r * d1, z + s0 * r * d1, p1, y);
                }
            }
            return this;
        }

        public bool Empty => pos.Count == 0;

        /// <summary>How many vertices the shadows have so far (for the budgets in the art notes).</summary>
        public int Vertices => pos.Count;

        /// <summary>The shadows as one mesh under `parent` (never casting or taking a shadow), and the builder emptied.</summary>
        public Transform Build(Transform parent, string name = "Contact shadows")
        {
            var mesh = new Mesh { name = name };
            if (pos.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(pos);
            mesh.SetColors(col);
            var tris = new int[pos.Count];
            for (int i = 0; i < tris.Length; i++) tris[i] = i;
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = Material();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            pos.Clear();
            col.Clear();
            // built for this object alone: destroyed with it
            return OwnedMesh.Own(go.transform, mesh);
        }
    }
}
