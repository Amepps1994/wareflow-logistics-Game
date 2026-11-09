using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace WareFlow.Game
{
    /// <summary>
    /// Procedural low-poly geometry (the original `render/geo.ts` GeoBuilder): primitives with baked vertex colours and a
    /// soft darkening towards the bottom of each part (a cheap ambient occlusion), merged into one mesh so a whole model
    /// draws in one call with one shared material. Parts are placed in the original's space (x east, y up, z south, a
    /// right-handed frame, rotations in radians, Euler order XYZ, as three.js does it), so the model builders translate
    /// line for line; Build turns the result into Unity's left-handed frame (z mirrored, winding reversed).
    /// </summary>
    public sealed class GeoBuilder
    {
        public struct PartOpts
        {
            public float rx, ry, rz;
            /// <summary>Colour at the bottom of the part (fake AO), 1 = none (0 means unset: 1).</summary>
            public float ao;
            /// <summary>Extra brightness for the top face (0 means unset: 1).</summary>
            public float top;
            /// <summary>
            /// How glossy this part is, in place of its material's smoothness (0 means unset: the material's): glass and
            /// chrome high, tyres and shrink wrap low (use 0.02 for "as matte as it gets"). Carried in the vertex colour's
            /// alpha (see <see cref="AlphaOf"/>), so it costs nothing.
            /// </summary>
            public float gloss;
            /// <summary>
            /// How strongly this part glows after dark in its own colour (0 means none, 1 full): lamps, lit windows, sign
            /// faces, reflective bands. The shader adds it after the tone map, scaled by the night (global _WfGlow), so it
            /// can bloom. Takes the vertex alpha too, and wins over <see cref="gloss"/>.
            /// </summary>
            public float glow;
            /// <summary>Brightness variation for this part, ± this share (0 means unset: the builder's <see cref="vary"/>); negative turns it off.</summary>
            public float vary;
            /// <summary>
            /// What this part is made of (see <see cref="Surface"/>), in place of the builder's <see cref="GeoBuilder.surface"/> or
            /// its colour's kind; null means unset. <see cref="Surface.None"/> keeps a part flat whatever its colour.
            /// </summary>
            public Surface? surface;
            /// <summary>
            /// The part scaled along its own axes before it is turned (0 means unset: 1): a sphere into an ellipsoid (a head,
            /// a hard hat's shell, a tree's crown), a lathe's round into an oval.
            /// </summary>
            public float sx, sy, sz;
        }

        /// <summary>
        /// The bone every part added from now on hangs from (a skinned model: WorldPeople), -1 for none. Build gives each
        /// vertex its part's bone at full weight, so the parts move rigidly with their bones and the model draws in one call.
        /// </summary>
        public int bone = -1;
        readonly List<int> boneOf = new List<int>();

        /// <summary>
        /// Brightness variation for every part added after it is set, ± this share (0: none), from a fixed hash of where the
        /// part sits and its colour, so a rebuild gives the same tones: wall sheets, roof panels, rack decks and hedges stop
        /// looking like one copy-pasted colour. Leave it 0 for colours that carry meaning (status, vests, lane paint).
        /// </summary>
        public float vary;

        /// <summary>
        /// What every part added after it is set is made of (see <see cref="Surface"/>), unless the part says otherwise;
        /// null (the default) takes each part's kind from its palette colour (Surfaces.Of). It goes into the mesh's first UV
        /// channel with a fixed seed per part (UV0 = kind, seed), so VertexLit shades each part with its own surface detail.
        /// </summary>
        public Surface? surface;

        readonly List<Vector3> pos = new List<Vector3>();
        readonly List<Vector3> nrm = new List<Vector3>();
        readonly List<Color> col = new List<Color>();
        readonly List<Vector2> uv = new List<Vector2>();

        /// <summary>
        /// The vertex alpha that carries a part's gloss or glow to VertexLit (opaque materials never read the vertex alpha
        /// as opacity): 1 = neither (the material's smoothness, no glow); 0.5 to 0.99 = gloss, smoothness = (a - 0.5) / 0.49;
        /// 0 to 0.45 = glow, strength = 1 - a / 0.45. Never give gloss or glow to a mesh drawn with an Overlay material,
        /// which multiplies the vertex alpha into its opacity.
        /// </summary>
        public static float AlphaOf(float gloss, float glow)
        {
            if (glow > 0) return 0.45f * (1 - Mathf.Clamp01(glow));
            if (gloss > 0) return 0.5f + 0.49f * Mathf.Clamp01(gloss);
            return 1;
        }

        /// <summary>A fixed hash of a point and a colour to [0, 1): the same part gets the same tone on every build.</summary>
        static float Hash01(float x, float y, float z, Color c)
        {
            unchecked
            {
                uint h = 2166136261u;
                void Mix(float f)
                {
                    h ^= (uint)Mathf.RoundToInt(f * 97f);
                    h *= 16777619u;
                    h ^= h >> 13;
                }
                Mix(x); Mix(y); Mix(z); Mix(c.r * 251); Mix(c.g * 241); Mix(c.b * 239);
                h ^= h >> 16;
                h *= 0x7feb352du;
                h ^= h >> 15;
                return (h & 0xffffff) / 16777216f;
            }
        }

        public bool Empty => pos.Count == 0;
        public int Vertices => pos.Count;

        // -------------------------------------------------------------------------------------------------------------
        // Parts: triangles in the original's frame, unindexed (three's toNonIndexed), with their normals

        sealed class Part
        {
            public readonly List<Vector3> p = new List<Vector3>();
            public readonly List<Vector3> n = new List<Vector3>();

            public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc)
            {
                p.Add(a); p.Add(b); p.Add(c);
                n.Add(na); n.Add(nb); n.Add(nc);
            }

            /// <summary>A quad a-b-c-d counter-clockwise seen from its front (three's winding).</summary>
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd)
            {
                Tri(a, b, d, na, nb, nd);
                Tri(b, c, d, nb, nc, nd);
            }

            /// <summary>A flat triangle facing `n`, wound to face it whatever order its corners come in.</summary>
            public void FlatTri(Vector3 a, Vector3 b, Vector3 c, Vector3 n)
            {
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), n) < 0) (b, c) = (c, b);
                Tri(a, b, c, n, n, n);
            }

            /// <summary>A flat quad facing `n` with its corners in order round its edge (either way round).</summary>
            public void FlatQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n)
            {
                FlatTri(a, b, c, n);
                FlatTri(a, c, d, n);
            }

            /// <summary>
            /// A smooth-shaded quad round its edge in either order, wound to face the way its corners' normals point (the
            /// diagonals' cross product, so a quad with two corners at one point, at a lathe's pole, still knows its face).
            /// </summary>
            public void SmoothQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd)
            {
                if (Vector3.Dot(Vector3.Cross(c - a, d - b), na + nb + nc + nd) < 0)
                {
                    (b, d) = (d, b);
                    (nb, nd) = (nd, nb);
                }
                if ((a - b).sqrMagnitude > 1e-12f && (a - d).sqrMagnitude > 1e-12f && (b - d).sqrMagnitude > 1e-12f) Tri(a, b, d, na, nb, nd);
                if ((b - c).sqrMagnitude > 1e-12f && (c - d).sqrMagnitude > 1e-12f && (b - d).sqrMagnitude > 1e-12f) Tri(b, c, d, nb, nc, nd);
            }
        }

        /// <summary>
        /// A palette colour as the vertex colour the shader lights: linear, as three.js keeps its colours (a hex colour is
        /// sRGB and three converts it when it is set). Unity hands vertex colours to the shader untouched, so without this
        /// every surface draws far too pale.
        /// </summary>
        static Color ParseColor(string hex) => Palette.Hex(hex).linear;

        /// <summary>The part's surface kind: its own, else the builder's, else its palette colour's.</summary>
        Surface KindOf(string hex, in PartOpts o) => o.surface ?? surface ?? Surfaces.Of(hex);

        GeoBuilder Add(Part g, string hex, float x, float y, float z, PartOpts o) => Add(g, ParseColor(hex), x, y, z, o, KindOf(hex, o));

        GeoBuilder Add(Part g, Color color, float x, float y, float z, PartOpts o, Surface kind)
        {
            float ao = o.ao == 0 ? 1 : o.ao;
            float top = o.top == 0 ? 1 : o.top;
            if (o.sx != 0 || o.sy != 0 || o.sz != 0)
            {
                // scaled on its own axes first: points by the scale, normals by its inverse (then made unit again)
                var s = new Vector3(o.sx == 0 ? 1 : o.sx, o.sy == 0 ? 1 : o.sy, o.sz == 0 ? 1 : o.sz);
                var inv = new Vector3(1 / s.x, 1 / s.y, 1 / s.z);
                for (int i = 0; i < g.p.Count; i++)
                {
                    g.p[i] = Vector3.Scale(g.p[i], s);
                    g.n[i] = Vector3.Scale(g.n[i], inv).normalized;
                }
            }
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
            foreach (var v in g.p)
            {
                minY = Mathf.Min(minY, v.y);
                maxY = Mathf.Max(maxY, v.y);
            }
            float h = Mathf.Max(1e-6f, maxY - minY);
            // three's Euler XYZ: the matrix is Rx * Ry * Rz
            var rot = Rx(o.rx) * Ry(o.ry) * Rz(o.rz);
            var t = new Vector3(x, y, z);
            float alpha = AlphaOf(o.gloss, o.glow);
            float share = o.vary != 0 ? Mathf.Max(0, o.vary) : vary;
            float hash = Hash01(x, y, z, color);
            float tone = share > 0 ? 1 + share * (hash * 2 - 1) : 1;
            // the kind, and a seed of its own (another draw of the same hash) so two like parts do not show one pattern
            var kindSeed = new Vector2((float)kind, (hash * 7.31f) % 1f);
            for (int i = 0; i < g.p.Count; i++)
            {
                var v = g.p[i];
                float k = (v.y - minY) / h;
                float m = (ao + (1 - ao) * Mathf.Min(1, k * 1.6f)) * tone;
                if (g.n[i].y > 0.9f) m *= top;
                col.Add(new Color(Mathf.Min(1, color.r * m), Mathf.Min(1, color.g * m), Mathf.Min(1, color.b * m), alpha));
                pos.Add(rot.MultiplyPoint3x4(v) + t);
                nrm.Add(rot.MultiplyVector(g.n[i]).normalized);
                uv.Add(kindSeed);
                boneOf.Add(bone);
            }
            return this;
        }

        static Matrix4x4 Rx(float a)
        {
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            var m = Matrix4x4.identity;
            m.m11 = c; m.m12 = -s; m.m21 = s; m.m22 = c;
            return m;
        }

        static Matrix4x4 Ry(float a)
        {
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            var m = Matrix4x4.identity;
            m.m00 = c; m.m02 = s; m.m20 = -s; m.m22 = c;
            return m;
        }

        static Matrix4x4 Rz(float a)
        {
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            var m = Matrix4x4.identity;
            m.m00 = c; m.m01 = -s; m.m10 = s; m.m11 = c;
            return m;
        }

        /// <summary>three's BoxGeometry: six faces, flat normals.</summary>
        static Part BoxPart(float w, float h, float d)
        {
            var g = new Part();
            float x = w / 2, y = h / 2, z = d / 2;
            void Face(Vector3 n, Vector3 a, Vector3 b, Vector3 c, Vector3 e) => g.Quad(a, b, c, e, n, n, n, n);
            Face(Vector3.right, new Vector3(x, -y, z), new Vector3(x, -y, -z), new Vector3(x, y, -z), new Vector3(x, y, z));
            Face(Vector3.left, new Vector3(-x, -y, -z), new Vector3(-x, -y, z), new Vector3(-x, y, z), new Vector3(-x, y, -z));
            Face(Vector3.up, new Vector3(-x, y, z), new Vector3(x, y, z), new Vector3(x, y, -z), new Vector3(-x, y, -z));
            Face(Vector3.down, new Vector3(-x, -y, -z), new Vector3(x, -y, -z), new Vector3(x, -y, z), new Vector3(-x, -y, z));
            Face(new Vector3(0, 0, 1), new Vector3(-x, -y, z), new Vector3(x, -y, z), new Vector3(x, y, z), new Vector3(-x, y, z));
            Face(new Vector3(0, 0, -1), new Vector3(x, -y, -z), new Vector3(-x, -y, -z), new Vector3(-x, y, -z), new Vector3(x, y, -z));
            return g;
        }

        /// <summary>three's RoundedBoxGeometry: a box whose edges and corners are rounded to radius r.</summary>
        static Part RoundedBoxPart(float w, float h, float d, int segments, float r)
        {
            var g = new Part();
            int n = segments * 2 + 1;
            var half = new Vector3(w / 2, h / 2, d / 2);
            var inner = half - new Vector3(r, r, r);
            Vector3 Round(Vector3 p, Vector3 faceN, out Vector3 normal)
            {
                var c = new Vector3(Mathf.Clamp(p.x, -inner.x, inner.x), Mathf.Clamp(p.y, -inner.y, inner.y), Mathf.Clamp(p.z, -inner.z, inner.z));
                var off = p - c;
                if (off.sqrMagnitude < 1e-12f)
                {
                    normal = faceN;
                    return p;
                }
                normal = off.normalized;
                return c + normal * r;
            }
            void Face(Vector3 nrmF, Vector3 u, Vector3 v)
            {
                // a grid over the face (u across, v up, both half-extents), wound counter-clockwise seen from outside
                var centre = Vector3.Scale(nrmF, half);
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < n; j++)
                    {
                        float u0 = -1 + 2f * i / n, u1 = -1 + 2f * (i + 1) / n, v0 = -1 + 2f * j / n, v1 = -1 + 2f * (j + 1) / n;
                        Vector3 P(float a, float b) => centre + u * a + v * b;
                        var pa = Round(P(u0, v0), nrmF, out var na);
                        var pb = Round(P(u1, v0), nrmF, out var nb);
                        var pc = Round(P(u1, v1), nrmF, out var nc);
                        var pd = Round(P(u0, v1), nrmF, out var nd);
                        g.Quad(pa, pb, pc, pd, na, nb, nc, nd);
                    }
            }
            // u x v = outward normal for counter-clockwise quads
            Face(Vector3.right, new Vector3(0, 0, -half.z), new Vector3(0, half.y, 0));
            Face(Vector3.left, new Vector3(0, 0, half.z), new Vector3(0, half.y, 0));
            Face(Vector3.up, new Vector3(half.x, 0, 0), new Vector3(0, 0, -half.z));
            Face(Vector3.down, new Vector3(half.x, 0, 0), new Vector3(0, 0, half.z));
            Face(new Vector3(0, 0, 1), new Vector3(half.x, 0, 0), new Vector3(0, half.y, 0));
            Face(new Vector3(0, 0, -1), new Vector3(-half.x, 0, 0), new Vector3(0, half.y, 0));
            return g;
        }

        /// <summary>three's CylinderGeometry (one height segment, capped): smooth sides, flat caps.</summary>
        static Part CylinderPart(float rTop, float rBottom, float h, int seg)
        {
            var g = new Part();
            float hy = h / 2;
            float slope = (rBottom - rTop) / h;
            for (int i = 0; i < seg; i++)
            {
                float a0 = (float)i / seg * Mathf.PI * 2, a1 = (float)(i + 1) / seg * Mathf.PI * 2;
                // three runs theta from +z towards +x: x = r sin(t), z = r cos(t)
                Vector3 Ring(float a, float r, float y) => new Vector3(r * Mathf.Sin(a), y, r * Mathf.Cos(a));
                Vector3 Nrm(float a) => new Vector3(Mathf.Sin(a), slope, Mathf.Cos(a)).normalized;
                var bt0 = Ring(a0, rBottom, -hy);
                var bt1 = Ring(a1, rBottom, -hy);
                var tp0 = Ring(a0, rTop, hy);
                var tp1 = Ring(a1, rTop, hy);
                g.Quad(bt0, bt1, tp1, tp0, Nrm(a0), Nrm(a1), Nrm(a1), Nrm(a0));
                if (rTop > 0) g.Tri(new Vector3(0, hy, 0), tp0, tp1, Vector3.up, Vector3.up, Vector3.up);
                if (rBottom > 0) g.Tri(new Vector3(0, -hy, 0), bt1, bt0, Vector3.down, Vector3.down, Vector3.down);
            }
            return g;
        }

        /// <summary>three's SphereGeometry: smooth normals.</summary>
        static Part SpherePart(float r, int wSeg, int hSeg)
        {
            var g = new Part();
            Vector3 P(int ix, int iy)
            {
                float u = (float)ix / wSeg, v = (float)iy / hSeg;
                return new Vector3(-Mathf.Cos(u * Mathf.PI * 2) * Mathf.Sin(v * Mathf.PI), Mathf.Cos(v * Mathf.PI), Mathf.Sin(u * Mathf.PI * 2) * Mathf.Sin(v * Mathf.PI));
            }
            for (int iy = 0; iy < hSeg; iy++)
                for (int ix = 0; ix < wSeg; ix++)
                {
                    var a = P(ix + 1, iy);
                    var b = P(ix, iy);
                    var c = P(ix, iy + 1);
                    var d = P(ix + 1, iy + 1);
                    if (iy != 0) g.Tri(a * r, b * r, d * r, a, b, d);
                    if (iy != hSeg - 1) g.Tri(b * r, c * r, d * r, b, c, d);
                }
            return g;
        }

        /// <summary>
        /// A box with every edge cut at 45° to a flat chamfer of width b: six inset faces, twelve edge strips and eight
        /// corner triangles (44 triangles, about a seventh of a rounded box), so edges catch the light.
        /// </summary>
        static Part ChamferBoxPart(float w, float h, float d, float b)
        {
            var g = new Part();
            float x = w / 2, y = h / 2, z = d / 2;
            b = Mathf.Clamp(b, 0.001f, Mathf.Min(x, Mathf.Min(y, z)) * 0.9f);
            float xi = x - b, yi = y - b, zi = z - b;
            // the six faces, inset by b on both of their own axes
            g.FlatQuad(new Vector3(x, -yi, -zi), new Vector3(x, yi, -zi), new Vector3(x, yi, zi), new Vector3(x, -yi, zi), Vector3.right);
            g.FlatQuad(new Vector3(-x, -yi, -zi), new Vector3(-x, yi, -zi), new Vector3(-x, yi, zi), new Vector3(-x, -yi, zi), Vector3.left);
            g.FlatQuad(new Vector3(-xi, y, -zi), new Vector3(xi, y, -zi), new Vector3(xi, y, zi), new Vector3(-xi, y, zi), Vector3.up);
            g.FlatQuad(new Vector3(-xi, -y, -zi), new Vector3(xi, -y, -zi), new Vector3(xi, -y, zi), new Vector3(-xi, -y, zi), Vector3.down);
            g.FlatQuad(new Vector3(-xi, -yi, z), new Vector3(xi, -yi, z), new Vector3(xi, yi, z), new Vector3(-xi, yi, z), new Vector3(0, 0, 1));
            g.FlatQuad(new Vector3(-xi, -yi, -z), new Vector3(xi, -yi, -z), new Vector3(xi, yi, -z), new Vector3(-xi, yi, -z), new Vector3(0, 0, -1));
            for (int s1 = -1; s1 <= 1; s1 += 2)
                for (int s2 = -1; s2 <= 1; s2 += 2)
                {
                    // edges along z (between an x face and a y face)
                    g.FlatQuad(new Vector3(s1 * x, s2 * yi, -zi), new Vector3(s1 * xi, s2 * y, -zi), new Vector3(s1 * xi, s2 * y, zi), new Vector3(s1 * x, s2 * yi, zi), new Vector3(s1, s2, 0).normalized);
                    // edges along y (between an x face and a z face)
                    g.FlatQuad(new Vector3(s1 * x, -yi, s2 * zi), new Vector3(s1 * xi, -yi, s2 * z), new Vector3(s1 * xi, yi, s2 * z), new Vector3(s1 * x, yi, s2 * zi), new Vector3(s1, 0, s2).normalized);
                    // edges along x (between a y face and a z face)
                    g.FlatQuad(new Vector3(-xi, s1 * y, s2 * zi), new Vector3(-xi, s1 * yi, s2 * z), new Vector3(xi, s1 * yi, s2 * z), new Vector3(xi, s1 * y, s2 * zi), new Vector3(0, s1, s2).normalized);
                }
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                        g.FlatTri(new Vector3(sx * x, sy * yi, sz * zi), new Vector3(sx * xi, sy * y, sz * zi), new Vector3(sx * xi, sy * yi, sz * z), new Vector3(sx, sy, sz).normalized);
            return g;
        }

        /// <summary>
        /// A sphere with its surface pushed in and out by up to `amount` of its radius, from a smooth fixed pattern picked by
        /// `seed` (a function of direction, so the seam closes): tree crowns and shrubs that stop being perfect balls.
        /// </summary>
        static Part BlobPart(float r, float amount, int seed, int wSeg, int hSeg)
        {
            var g = new Part();
            float s1 = (seed * 0.6180339f) % 1 * 6.283f, s2 = (seed * 0.4142135f) % 1 * 6.283f, s3 = (seed * 0.7320508f) % 1 * 6.283f;
            float Bump(Vector3 n) => 0.55f * Mathf.Sin(2.3f * n.x + s1) * Mathf.Sin(2.1f * n.y + s2) * Mathf.Sin(2.5f * n.z + s3)
                + 0.45f * Mathf.Sin(4.1f * n.x + 1.7f * n.z + s2) * Mathf.Cos(3.7f * n.y - s1);
            Vector3 Dir(int ix, int iy)
            {
                float u = (float)ix / wSeg, v = (float)iy / hSeg;
                return new Vector3(-Mathf.Cos(u * Mathf.PI * 2) * Mathf.Sin(v * Mathf.PI), Mathf.Cos(v * Mathf.PI), Mathf.Sin(u * Mathf.PI * 2) * Mathf.Sin(v * Mathf.PI));
            }
            Vector3 P(Vector3 n) => n * r * (1 + amount * Bump(n));
            for (int iy = 0; iy < hSeg; iy++)
                for (int ix = 0; ix < wSeg; ix++)
                {
                    var a = Dir(ix + 1, iy);
                    var b = Dir(ix, iy);
                    var c = Dir(ix, iy + 1);
                    var d = Dir(ix + 1, iy + 1);
                    if (iy != 0) g.Tri(P(a), P(b), P(d), a, b, d);
                    if (iy != hSeg - 1) g.Tri(P(b), P(c), P(d), b, c, d);
                }
            return g;
        }

        /// <summary>three's PlaneGeometry turned to face up (rotateX(-π/2)): w across x, d along z.</summary>
        static Part FlatPart(float w, float d)
        {
            var g = new Part();
            float x = w / 2, z = d / 2;
            var up = Vector3.up;
            g.Quad(new Vector3(-x, 0, z), new Vector3(x, 0, z), new Vector3(x, 0, -z), new Vector3(-x, 0, -z), up, up, up, up);
            return g;
        }

        /// <summary>
        /// A profile turned round the y axis: `profile` is (radius, height) from one end to the other, run round
        /// anticlockwise in the (radius, height) plane (out along the bottom, up the outside, in over the top), which is
        /// what makes its faces face out (a radius of 0 closes
        /// it at a pole), `seg` steps round. Smooth round the turn; along the profile smooth where two steps meet at less
        /// than `crease` degrees and hard where they meet more sharply (a tyre's shoulder rounds, a rim's lip is crisp).
        /// </summary>
        static Part LathePart(IList<Vector2> profile, int seg, float crease)
        {
            var g = new Part();
            int n = profile.Count;
            if (n < 2) return g;
            // each step's outward normal in the (radius, height) plane
            var stepN = new Vector2[n - 1];
            for (int j = 0; j < n - 1; j++)
            {
                var d = profile[j + 1] - profile[j];
                var nn = new Vector2(d.y, -d.x);
                stepN[j] = nn.sqrMagnitude > 1e-12f ? nn.normalized : Vector2.right;
            }
            float cosCrease = Mathf.Cos(crease * Mathf.Deg2Rad);
            // the normal at each end of each step: shared with the neighbouring step unless they meet at a crease
            Vector2 EndN(int j, bool upper)
            {
                int k = upper ? j + 1 : j - 1;
                if (k < 0 || k >= n - 1) return stepN[j];
                return Vector2.Dot(stepN[j], stepN[k]) >= cosCrease ? (stepN[j] + stepN[k]).normalized : stepN[j];
            }
            for (int j = 0; j < n - 1; j++)
            {
                var p0 = profile[j];
                var p1 = profile[j + 1];
                var n0 = EndN(j, false);
                var n1 = EndN(j, true);
                for (int i = 0; i < seg; i++)
                {
                    float a0 = (float)i / seg * Mathf.PI * 2, a1 = (float)(i + 1) / seg * Mathf.PI * 2;
                    // as three's CylinderGeometry: x = r sin(t), z = r cos(t)
                    Vector3 P(Vector2 p, float a) => new Vector3(p.x * Mathf.Sin(a), p.y, p.x * Mathf.Cos(a));
                    Vector3 N(Vector2 q, float a) => new Vector3(q.x * Mathf.Sin(a), q.y, q.x * Mathf.Cos(a)).normalized;
                    g.SmoothQuad(P(p0, a0), P(p0, a1), P(p1, a1), P(p1, a0), N(n0, a0), N(n0, a1), N(n1, a1), N(n1, a0));
                }
            }
            return g;
        }

        /// <summary>One slice of a loft: a rounded rectangle at height y, centred on (cx, cz), w along x and d along z, its corners rounded to r.</summary>
        public struct LoftSection
        {
            public float y, cx, cz, w, d, r;

            public LoftSection(float y, float cx, float w, float d, float r, float cz = 0)
            {
                this.y = y;
                this.cx = cx;
                this.cz = cz;
                this.w = w;
                this.d = d;
                this.r = r;
            }
        }

        /// <summary>
        /// A body skinned over rounded-rectangle slices stacked up y (a truck's cab raked back and tapered, a van's bonnet
        /// and windscreen, a forklift's counterweight): smooth all round, its top and bottom capped flat. Put two slices
        /// close together where the body should turn sharply.
        /// </summary>
        static Part LoftPart(IList<LoftSection> sections, int cornerSeg, bool capBottom, bool capTop)
        {
            var g = new Part();
            int ns = sections.Count;
            if (ns < 2) return g;
            int per = 4 * (cornerSeg + 1);
            var ring = new Vector3[ns, per];
            for (int s = 0; s < ns; s++)
            {
                var q = sections[s];
                float hx = q.w / 2, hz = q.d / 2;
                float r = Mathf.Clamp(q.r, 0.001f, Mathf.Min(hx, hz) - 0.0005f);
                int k = 0;
                // the corners in turn, each from its own start angle: (+x,+z), (-x,+z), (-x,-z), (+x,-z)
                var corners = new[] { (1, 1, 0f), (-1, 1, 90f), (-1, -1, 180f), (1, -1, 270f) };
                foreach (var (sx, sz, start) in corners)
                {
                    float ccx = q.cx + sx * (hx - r), ccz = q.cz + sz * (hz - r);
                    for (int c = 0; c <= cornerSeg; c++)
                    {
                        float a = (start + 90f * c / cornerSeg) * Mathf.Deg2Rad;
                        ring[s, k++] = new Vector3(ccx + r * Mathf.Cos(a), q.y, ccz + r * Mathf.Sin(a));
                    }
                }
            }
            // smooth normals from the neighbours round the ring and up the stack, pointing away from the slice's middle
            var nrmG = new Vector3[ns, per];
            for (int s = 0; s < ns; s++)
                for (int k = 0; k < per; k++)
                {
                    var around = ring[s, (k + 1) % per] - ring[s, (k + per - 1) % per];
                    var up = ring[Mathf.Min(ns - 1, s + 1), k] - ring[Mathf.Max(0, s - 1), k];
                    var nn = Vector3.Cross(up, around);
                    var mid = new Vector3(sections[s].cx, sections[s].y, sections[s].cz);
                    if (Vector3.Dot(nn, ring[s, k] - mid) < 0) nn = -nn;
                    nrmG[s, k] = nn.sqrMagnitude > 1e-12f ? nn.normalized : (ring[s, k] - mid).normalized;
                }
            for (int s = 0; s < ns - 1; s++)
                for (int k = 0; k < per; k++)
                {
                    int k1 = (k + 1) % per;
                    g.SmoothQuad(ring[s, k], ring[s, k1], ring[s + 1, k1], ring[s + 1, k], nrmG[s, k], nrmG[s, k1], nrmG[s + 1, k1], nrmG[s + 1, k]);
                }
            void Cap(int s, Vector3 n)
            {
                var c = new Vector3(sections[s].cx, sections[s].y, sections[s].cz);
                for (int k = 0; k < per; k++) g.FlatTri(c, ring[s, k], ring[s, (k + 1) % per], n);
            }
            if (capBottom) Cap(0, Vector3.down);
            if (capTop) Cap(ns - 1, Vector3.up);
            return g;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The original's primitives

        /// <summary>Axis-aligned box centred at (x, y, z).</summary>
        public GeoBuilder Box(float w, float h, float d, float x, float y, float z, string color, PartOpts o = default) => Add(BoxPart(w, h, d), color, x, y, z, o);

        /// <summary>Box resting on y (bottom at y).</summary>
        public GeoBuilder Block(float w, float h, float d, float x, float y, float z, string color, PartOpts o = default) => Box(w, h, d, x, y + h / 2, z, color, o);

        public GeoBuilder RBox(float w, float h, float d, float r, float x, float y, float z, string color, PartOpts o = default)
        {
            float rr = Mathf.Min(Mathf.Min(r, w / 2 - 1e-3f), Mathf.Min(h / 2 - 1e-3f, d / 2 - 1e-3f));
            return Add(RoundedBoxPart(w, h, d, 2, Mathf.Max(0.001f, rr)), color, x, y, z, o);
        }

        public GeoBuilder Cyl(float rTop, float rBottom, float h, int seg, float x, float y, float z, string color, PartOpts o = default) => Add(CylinderPart(rTop, rBottom, h, seg), color, x, y, z, o);

        public GeoBuilder Sphere(float r, float x, float y, float z, string color, int wSeg = 10, int hSeg = 8, PartOpts o = default) => Add(SpherePart(r, wSeg, hSeg), color, x, y, z, o);

        /// <summary>A box centred at (x, y, z) with its edges chamfered to width `bevel` (see ChamferBoxPart).</summary>
        public GeoBuilder CBox(float w, float h, float d, float bevel, float x, float y, float z, string color, PartOpts o = default) => Add(ChamferBoxPart(w, h, d, bevel), color, x, y, z, o);

        /// <summary>A chamfered box resting on y (bottom at y).</summary>
        public GeoBuilder CBlock(float w, float h, float d, float bevel, float x, float y, float z, string color, PartOpts o = default) => CBox(w, h, d, bevel, x, y + h / 2, z, color, o);

        /// <summary>A lumpy sphere (see BlobPart): `amount` is the share of the radius it pushes in and out, `seed` picks the pattern.</summary>
        public GeoBuilder Blob(float r, float x, float y, float z, string color, float amount, int seed, int wSeg = 10, int hSeg = 8, PartOpts o = default) => Add(BlobPart(r, amount, seed, wSeg, hSeg), color, x, y, z, o);

        public GeoBuilder Cone(float r, float h, int seg, float x, float y, float z, string color, PartOpts o = default) => Add(CylinderPart(0, r, h, seg), color, x, y, z, o);

        /// <summary>A profile (radius, height) turned round the part's y axis at (x, y, z): see LathePart. Turn it with rx = π/2 for an axle across z.</summary>
        public GeoBuilder Lathe(IList<Vector2> profile, int seg, float x, float y, float z, string color, PartOpts o = default, float crease = 50) =>
            Add(LathePart(profile, seg, crease), color, x, y, z, o);

        /// <summary>Rounded-rectangle slices skinned into one body (see LoftPart), placed at (x, y, z).</summary>
        public GeoBuilder Loft(IList<LoftSection> sections, int cornerSeg, float x, float y, float z, string color, PartOpts o = default, bool capBottom = true, bool capTop = true) =>
            Add(LoftPart(sections, Mathf.Max(1, cornerSeg), capBottom, capTop), color, x, y, z, o);

        /// <summary>
        /// A capsule standing on y (its lower end at y): round ends of radius rBottom and rTop joined by a tapered side, the
        /// whole `len` long; a limb or a post with a soft end.
        /// </summary>
        public GeoBuilder Capsule(float rBottom, float rTop, float len, int seg, float x, float y, float z, string color, PartOpts o = default)
        {
            var prof = new List<Vector2>();
            int cap = Mathf.Max(2, seg / 4);
            float mid0 = rBottom, mid1 = len - rTop;
            for (int i = 0; i <= cap; i++)
            {
                float a = -Mathf.PI / 2 + Mathf.PI / 2 * i / cap;
                prof.Add(new Vector2(rBottom * Mathf.Cos(a), mid0 + rBottom * Mathf.Sin(a)));
            }
            for (int i = 0; i <= cap; i++)
            {
                float a = Mathf.PI / 2 * i / cap;
                prof.Add(new Vector2(rTop * Mathf.Cos(a), mid1 + rTop * Mathf.Sin(a)));
            }
            return Add(LathePart(prof, seg, 89), color, x, y, z, o);
        }

        /// <summary>Flat quad on the ground plane (facing up) centred at (x, y, z).</summary>
        public GeoBuilder Flat(float w, float d, float x, float y, float z, string color, float ry = 0) => Add(FlatPart(w, d), color, x, y, z, new PartOpts { ry = ry });

        /// <summary>
        /// One flat quad, w along x and d along z before it is turned, facing up unless the options turn it (rz = -π/2 faces
        /// +x with w upright, rx = π/2 faces +z with d upright). One side only, two triangles: for fine detail seen from one
        /// side, such as the holes punched down a rack upright's face or a wire deck's grid seen from above.
        /// </summary>
        public GeoBuilder Face(float w, float d, float x, float y, float z, string color, PartOpts o = default) => Add(FlatPart(w, d), color, x, y, z, o);

        /// <summary>Thin painted line segment on the ground from a to b.</summary>
        public GeoBuilder Line(float ax, float az, float bx, float bz, float width, float y, string color)
        {
            float len = Mathf.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            if (len < 1e-3f) return this;
            return Add(FlatPart(len, width), color, (ax + bx) / 2, y, (az + bz) / 2, new PartOpts { ry = -Mathf.Atan2(bz - az, bx - ax) });
        }

        /// <summary>Dashed ground line.</summary>
        public GeoBuilder Dashed(float ax, float az, float bx, float bz, float width, float y, string color, float dash = 2, float gap = 1.6f)
        {
            float len = Mathf.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            float ux = (bx - ax) / len, uz = (bz - az) / len;
            for (float s = 0; s < len; s += dash + gap)
            {
                float e = Mathf.Min(len, s + dash);
                Line(ax + ux * s, az + uz * s, ax + ux * e, az + uz * e, width, y, color);
            }
            return this;
        }

        /// <summary>Rectangle outline on the ground.</summary>
        public GeoBuilder Outline(float x0, float z0, float x1, float z1, float width, float y, string color)
        {
            Line(x0, z0, x1, z0, width, y, color);
            Line(x1, z0, x1, z1, width, y, color);
            Line(x1, z1, x0, z1, width, y, color);
            Line(x0, z1, x0, z0, width, y, color);
            return this;
        }

        /// <summary>
        /// The merged mesh in Unity's frame: z mirrored (the plan's south is Unity's -z) and the winding reversed to match.
        /// With `weld`, corners that agree in place, normal, colour and bone are shared (an indexed mesh: a third to a sixth
        /// of the vertices for smooth parts, which a skinned model pays for every frame). Parts given a bone carry it as a
        /// full weight; the caller sets the bind poses.
        /// </summary>
        public Mesh Build(string name = "geo", bool weld = false)
        {
            var m = new Mesh { name = name };
            bool skinned = false;
            foreach (int b in boneOf)
                if (b >= 0)
                {
                    skinned = true;
                    break;
                }
            var p = new List<Vector3>(pos.Count);
            var n = new List<Vector3>(pos.Count);
            var c = new List<Color>(pos.Count);
            var t0 = new List<Vector2>(pos.Count);
            var bw = skinned ? new List<BoneWeight>(pos.Count) : null;
            var tris = new int[pos.Count];
            Dictionary<(int, int, int, int, int, int, int, int), int> seen = weld ? new Dictionary<(int, int, int, int, int, int, int, int), int>(pos.Count / 3) : null;
            for (int i = 0; i < pos.Count; i++)
            {
                var v = new Vector3(pos[i].x, pos[i].y, -pos[i].z);
                var nn = new Vector3(nrm[i].x, nrm[i].y, -nrm[i].z);
                int index;
                if (weld)
                {
                    var key = (Mathf.RoundToInt(v.x * 4000), Mathf.RoundToInt(v.y * 4000), Mathf.RoundToInt(v.z * 4000),
                        Mathf.RoundToInt(nn.x * 500) * 4096 + Mathf.RoundToInt(nn.y * 500), Mathf.RoundToInt(nn.z * 500),
                        Mathf.RoundToInt(col[i].r * 1023) * 1024 + Mathf.RoundToInt(col[i].g * 1023), Mathf.RoundToInt(col[i].b * 1023) * 1024 + Mathf.RoundToInt(col[i].a * 1023),
                        boneOf[i] * 65536 + Mathf.RoundToInt(uv[i].x) * 1024 + Mathf.RoundToInt(uv[i].y * 1023));
                    if (!seen.TryGetValue(key, out index))
                    {
                        index = p.Count;
                        seen[key] = index;
                        p.Add(v);
                        n.Add(nn);
                        c.Add(col[i]);
                        t0.Add(uv[i]);
                        bw?.Add(new BoneWeight { boneIndex0 = Mathf.Max(0, boneOf[i]), weight0 = 1 });
                    }
                }
                else
                {
                    index = p.Count;
                    p.Add(v);
                    n.Add(nn);
                    c.Add(col[i]);
                        t0.Add(uv[i]);
                    bw?.Add(new BoneWeight { boneIndex0 = Mathf.Max(0, boneOf[i]), weight0 = 1 });
                }
                tris[i] = index;
            }
            // the winding reversed with the mirror
            for (int i = 0; i < tris.Length; i += 3) (tris[i + 1], tris[i + 2]) = (tris[i + 2], tris[i + 1]);
            if (p.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(p);
            m.SetNormals(n);
            m.SetColors(c);
            m.SetUVs(0, t0);
            m.SetTriangles(tris, 0);
            if (bw != null) m.boneWeights = bw.ToArray();
            m.RecalculateBounds();
            pos.Clear();
            nrm.Clear();
            col.Clear();
            uv.Clear();
            boneOf.Clear();
            return m;
        }

        /// <summary>The triangles added so far (for the level-of-detail budgets).</summary>
        public int Triangles => pos.Count / 3;
    }
}
