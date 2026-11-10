using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The yard's safety signs on their posts (realism pass, November 2026), as UK distribution centres put them up for
    /// the drivers and walkers who come in: the site's speed limit (a red roundel, 10 mph) inside the gate facing the
    /// trucks coming in; a blue "hi-vis beyond this point" sign by the gatehouse's footpath; and at the end of the dock
    /// apron the drivers' rules (chock your wheels, keys to Goods In, wait in the drivers' zone). Built once with the static
    /// world; each is a post, a panel with a plain back and its words, read from the way traffic comes.
    /// </summary>
    public sealed partial class WorldView
    {
        Transform yardSigns;

        void SyncYardSigns(SiteLayout L)
        {
            if (yardSigns != null || staticRoot == null) return;
            yardSigns = new GameObject("Yard signs").transform;
            yardSigns.SetParent(staticRoot, false);
            float spineX = (float)LANES.spine.x, gateZ = (float)LANES.gateZ;
            // the speed limit, inside the gate on the right of the trucks coming in (they drive north up the spine)
            SpeedSign(yardSigns, "10", new Vector2(spineX + 5.3f, gateZ - 5.2f));
            // hi-vis beyond this point, where the footpath from the gate booth meets the yard
            PanelSign(yardSigns, new Vector2(spineX + 6.0f, gateZ - 3.9f), 0.9f, 0.62f, "#1f5fbf", new[] { ("HI-VIS", 0.13f, true), ("MUST BE WORN", 0.075f, true), ("BEYOND THIS POINT", 0.06f, false) }, 0);
            // the drivers' rules at the west end of the dock apron, facing the trucks backing on
            if (L.docks.Count > 0)
            {
                float x0 = float.MaxValue;
                float wall = 0;
                foreach (var d in L.docks)
                    if (d.side != DockSide.north && d.x < x0)
                    {
                        x0 = (float)d.x;
                        wall = (float)d.wallZ;
                    }
                if (x0 < float.MaxValue)
                    PanelSign(yardSigns, new Vector2(x0 - 5.6f, wall + 0.55f), 0.95f, 0.78f, "#ffffff",
                        new[] { ("DRIVERS", 0.12f, true), ("Chock your wheels", 0.062f, false), ("Keys to Goods In", 0.062f, false), ("Wait in the green zone", 0.062f, false) }, 0, "#1f8a4c");
            }
        }

        /// <summary>A sign's post, its foot at the plan point, `h` metres to the top.</summary>
        static void Post(GeoBuilder b, Vector2 at, float h)
        {
            b.Cyl(0.04f, 0.045f, h, 8, at.x, h / 2, at.y, "#9aa1aa");
            b.Cyl(0.09f, 0.1f, 0.06f, 8, at.x, 0.03f, at.y, "#80868f");
        }

        /// <summary>A round speed-limit sign on its post facing south: a red ring, a white disc and the limit in black, "MPH" under it on a plate.</summary>
        void SpeedSign(Transform parent, string limit, Vector2 at)
        {
            var g = new GeoBuilder();
            Post(g, at + new Vector2(0, -0.06f), 2.35f);
            // the back of the disc and the plate (plain galvanised), a little behind their faces
            g.Cyl(0.3f, 0.3f, 0.02f, 20, at.x, 2.1f, at.y + 0.012f, "#b7bdc5", new GeoBuilder.PartOpts { rx = Mathf.PI / 2 });
            g.Box(0.4f, 0.16f, 0.02f, at.x, 1.68f, at.y + 0.012f, "#b7bdc5");
            OwnedChild(parent, "speed sign post", g.Build("speed sign post"), VertexMaterial());
            var sign = SignRoot(parent, "Speed limit", W(at.x, 2.1, at.y), Facing(0));
            Vector2[] Circle(float r)
            {
                var p = new Vector2[24];
                for (int i = 0; i < p.Length; i++) p[i] = new Vector2(Mathf.Cos(i * Mathf.PI * 2 / p.Length) * r, Mathf.Sin(i * Mathf.PI * 2 / p.Length) * r);
                return p;
            }
            OwnedChild(sign, "ring", FlatMesh("speed ring", new List<(Vector2[], string)> { (Circle(0.3f), "#d32424") }, -0.028f, 0.2f), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            OwnedChild(sign, "disc", FlatMesh("speed disc", new List<(Vector2[], string)> { (Circle(0.235f), "#ffffff") }, -0.032f, 0.2f), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var t = WorldText(sign, limit, 0.2f, "#111111", new Vector3(0, 0, -0.04f), Quaternion.identity, 1, true);
            t.GetComponent<TextMesh>().anchor = TextAnchor.MiddleCenter;
            var plate = SignRoot(parent, "Speed limit plate", W(at.x, 1.68, at.y), Facing(0));
            OwnedChild(plate, "plate", FlatMesh("mph plate", new List<(Vector2[], string)> { (RoundRect(0.4f, 0.16f, 0.02f), "#ffffff") }, -0.028f, 0.2f), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var m = WorldText(plate, "MPH", 0.075f, "#111111", new Vector3(0, 0, -0.035f), Quaternion.identity, 1, true);
            m.GetComponent<TextMesh>().anchor = TextAnchor.MiddleCenter;
        }

        /// <summary>
        /// A rectangular sign on a post facing the way `threeYaw` gives (0 faces south), `w` by `h` metres, its top 2.3 m
        /// up: a panel of `face`, an optional band of `band` across its top behind the first line, and lines of words (text,
        /// capital height, bold) down it, white on a coloured panel and dark on a white one.
        /// </summary>
        void PanelSign(Transform parent, Vector2 at, float w, float h, string face, (string text, float size, bool bold)[] lines, float threeYaw, string band = null)
        {
            const float top = 2.3f;
            var g = new GeoBuilder();
            Post(g, at + new Vector2(0, -0.06f), top);
            g.Box(w, h, 0.02f, at.x, top - h / 2, at.y + 0.012f, "#b7bdc5");
            OwnedChild(parent, "sign post", g.Build("sign post"), VertexMaterial());
            var sign = SignRoot(parent, $"Sign {lines[0].text}", W(at.x, top - h / 2, at.y), Facing(threeYaw));
            var polys = new List<(Vector2[], string)> { (RoundRect(w, h, 0.03f), face) };
            OwnedChild(sign, "panel", FlatMesh("sign panel", polys, -0.028f, 0.2f), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            bool white = face == "#ffffff";
            float y = h / 2 - 0.05f;
            for (int i = 0; i < lines.Length; i++)
            {
                var (text, size, bold) = lines[i];
                float lineH = size * 1.55f;
                if (i == 0 && band != null)
                {
                    var strip = new List<(Vector2[], string)> { (new[] { new Vector2(-w / 2 + 0.03f, y + 0.03f), new Vector2(w / 2 - 0.03f, y + 0.03f), new Vector2(w / 2 - 0.03f, y - lineH), new Vector2(-w / 2 + 0.03f, y - lineH) }, band) };
                    OwnedChild(sign, "band", FlatMesh("sign band", strip, -0.031f, 0.2f), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
                string ink = white && !(i == 0 && band != null) ? "#16244f" : "#ffffff";
                var t = WorldText(sign, text, size, ink, new Vector3(0, y - lineH / 2, -0.036f), Quaternion.identity, 1, bold);
                t.GetComponent<TextMesh>().anchor = TextAnchor.MiddleCenter;
                y -= lineH + 0.02f;
            }
        }
    }
}
