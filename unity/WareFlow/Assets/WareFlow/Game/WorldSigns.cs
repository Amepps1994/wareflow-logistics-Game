using System.Collections.Generic;
using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// The signs and plates on the buildings (the original's `wallSign`, `dockPlate` and `dockModePlate` textures in
    /// `render/textures.ts`, drawn here as a panel, the company's cube and words in the world's own font): the company's
    /// sign on the dock wall and the east wall, the site sign by the entrance, the gatehouse's and the staff door's, the
    /// number plate over each dock door, and GOODS IN or GOODS OUT beside it for a door kept to one kind of truck.
    /// Each faces its reader along local -z, as text meshes do (Quaternion.identity: read from the south). After dark
    /// their faces glow softly in their own colours (lit signs), the words in front staying as sharp as by day.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>
        /// How strongly a sign's panel, its company cube and a plate glow after dark (GeoBuilder's glow in the vertex alpha):
        /// a white panel stays just under the bloom's threshold at full night (the east wall's is 9 m long), the cube and the
        /// coloured plates glow in their own colours.
        /// </summary>
        const float SIGN_GLOW = 0.3f, CUBE_GLOW = 0.45f, PLATE_GLOW = 0.4f;

        /// <summary>
        /// A flat panel's mesh in the sign's frame (x right as read, y up, facing -z), its colour in its vertices with the
        /// strength it glows after dark in their alpha (GeoBuilder.AlphaOf; drawn with VertexLit, never an overlay).
        /// </summary>
        static Mesh FlatMesh(string name, IList<(Vector2[] pts, string hex)> polys, float z, float glow = 0)
        {
            var v = new List<Vector3>();
            var c = new List<Color>();
            var n = new List<Vector3>();
            var tris = new List<int>();
            float alpha = GeoBuilder.AlphaOf(0, glow);
            foreach (var (pts, hex) in polys)
            {
                int o = v.Count;
                var col = Palette.Hex(hex).linear;
                col.a = alpha;
                foreach (var p in pts)
                {
                    v.Add(new Vector3(p.x, p.y, z));
                    c.Add(col);
                    n.Add(Vector3.back);
                }
                // a convex outline as a fan, wound to face -z whichever way round its points go
                float area = 0;
                for (int i = 0; i < pts.Length; i++)
                {
                    var p = pts[i];
                    var q = pts[(i + 1) % pts.Length];
                    area += p.x * q.y - q.x * p.y;
                }
                for (int i = 1; i + 1 < pts.Length; i++) tris.AddRange(area > 0 ? new[] { o, o + i + 1, o + i } : new[] { o, o + i, o + i + 1 });
            }
            var m = new Mesh { name = name };
            m.SetVertices(v);
            m.SetColors(c);
            m.SetNormals(n);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>A rounded rectangle's outline, w by h about the middle, corners of radius r.</summary>
        static Vector2[] RoundRect(float w, float h, float r)
        {
            var pts = new List<Vector2>();
            float hw = w / 2, hh = h / 2;
            var corners = new[] { (hw - r, hh - r, 0f), (-hw + r, hh - r, 90f), (-hw + r, -hh + r, 180f), (hw - r, -hh + r, 270f) };
            foreach (var (cx, cy, a0) in corners)
                for (int k = 0; k <= 4; k++)
                {
                    float a = (a0 + k * 22.5f) * Mathf.Deg2Rad;
                    pts.Add(new Vector2(cx + Mathf.Cos(a) * r, cy + Mathf.Sin(a) * r));
                }
            return pts.ToArray();
        }

        static Transform SignRoot(Transform parent, string name, Vector3 at, Quaternion rotation)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = at;
            t.localRotation = rotation;
            return t;
        }

        static void SignWords(Transform sign, string text, float x, float y, float height, string hex, bool bold, TextAnchor anchor)
        {
            var t = WorldText(sign, text, height, hex, new Vector3(x, y, -0.012f), Quaternion.identity, 1, bold);
            var tm = t.GetComponent<TextMesh>();
            tm.anchor = anchor;
            tm.alignment = anchor == TextAnchor.MiddleLeft ? TextAlignment.Left : TextAlignment.Center;
        }

        /// <summary>
        /// The company's sign, `w` by `h` metres (the original's 1024 by 256 canvas): a white panel with the WareFlow cube at
        /// its left, the title in navy and the subtitle in slate beside it.
        /// </summary>
        Transform WallSign(Transform parent, string title, string subtitle, float w, float h, Vector3 at, Quaternion rotation)
        {
            var sign = SignRoot(parent, $"Sign {title}", at, rotation);
            Vector2 P(float px, float py) => new Vector2((px / 1024f - 0.5f) * w, (0.5f - py / 256f) * h);
            const float cx = 120, cy = 128;
            var polys = new List<(Vector2[], string)>
            {
                (RoundRect(1008 / 1024f * w, 240 / 256f * h, 28 / 256f * h), "#ffffff"),
            };
            var face = new List<(Vector2[], string)>
            {
                (new[] { P(cx, cy - 70), P(cx + 62, cy - 34), P(cx, cy + 2), P(cx - 62, cy - 34) }, "#a9c0ff"),
                (new[] { P(cx - 62, cy - 34), P(cx, cy + 2), P(cx, cy + 74), P(cx - 62, cy + 38) }, "#2554e8"),
                (new[] { P(cx + 62, cy - 34), P(cx, cy + 2), P(cx, cy + 74), P(cx + 62, cy + 38) }, "#1a3cb0"),
            };
            OwnedChild(sign, "panel", FlatMesh("sign panel", polys, 0, SIGN_GLOW), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            OwnedChild(sign, "cube", FlatMesh("sign cube", face, -0.006f, CUBE_GLOW), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // the words: the title's capitals about 75 px of the 256 (baseline at 132), the subtitle's 36 (baseline at 200)
            SignWords(sign, title, (220 / 1024f - 0.5f) * w, (0.5f - (132 - 37.5f) / 256f) * h, 75 / 256f * h, "#16244f", true, TextAnchor.MiddleLeft);
            SignWords(sign, subtitle, (224 / 1024f - 0.5f) * w, (0.5f - (200 - 18f) / 256f) * h, 36 / 256f * h, "#5b6785", false, TextAnchor.MiddleLeft);
            return sign;
        }

        /// <summary>A coloured plate with white words in the middle (a dock's number plate, GOODS IN or GOODS OUT), `w` by `h` metres.</summary>
        Transform Plate(Transform parent, string text, string colour, float w, float h, float textHeight, Vector3 at, Quaternion rotation)
        {
            var plate = SignRoot(parent, $"Plate {text}", at, rotation);
            // (the canvas's 4 px margin and 18 px corners on a 128 px high plate)
            var shape = new List<(Vector2[], string)> { (RoundRect(w * (1 - 8f / (128 * w / h)), h * (120 / 128f), h * 18 / 128f), colour) };
            OwnedChild(plate, "plate", FlatMesh("plate", shape, 0, PLATE_GLOW), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // the words a touch below the middle (the canvas's 70 of 128)
            SignWords(plate, text, 0, (0.5f - 70 / 128f) * h, textHeight, "#ffffff", true, TextAnchor.MiddleCenter);
            return plate;
        }

        /// <summary>The way a sign faces, from the original's turn about y (three.js: 0 faces south, π/2 east, π north).</summary>
        static Quaternion Facing(float threeYaw) => Quaternion.Euler(0, -threeYaw * Mathf.Rad2Deg, 0);
    }
}
