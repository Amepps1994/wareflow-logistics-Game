using UnityEngine;
using WareFlow.Sim.Layout;
using static WareFlow.Game.P;

namespace WareFlow.Game
{
    /// <summary>
    /// Real-world pass 7's yard kit (drawn only): a welfare cabin for visiting drivers beside the marshalling bays (the
    /// Workplace Regulations and the DfT's and HSE's guidance: a site lets the drivers it receives use a toilet and wash
    /// their hands), with its sign, a bench and a bin; and two electric car charging points at the end of the gatehouse's
    /// row of the staff car park, their bays painted green. Built once with the static world.
    /// </summary>
    public sealed partial class WorldView
    {
        Transform site7Root;

        /// <summary>The drivers' welfare cabin: its plan centre, and its length along z (it faces west, to the bays).</summary>
        const float CABIN_X = 16.5f, CABIN_Z = 26.5f, CABIN_LEN = 6.0f, CABIN_W = 2.6f, CABIN_H = 2.6f;

        void BuildSite7(SiteLayout L)
        {
            site7Root = new GameObject("Real 7 yard kit").transform;
            site7Root.SetParent(staticRoot, false);
            int detail = GraphicsQuality.Detail;
            var b = new GeoBuilder();
            var contact = new ContactShadows();
            const float CY = 0.045f;

            // the cabin: a steel welfare unit on low blocks, its cladding ribbed, a door with its steps and rail on the
            // west side, two frosted windows with grilles, the roof's edge and a lamp over the door
            {
                float x0 = CABIN_X - CABIN_W / 2, x1 = CABIN_X + CABIN_W / 2, z0 = CABIN_Z - CABIN_LEN / 2, z1 = CABIN_Z + CABIN_LEN / 2;
                const string clad = "#5f7f6a", trim = "#e9ecef";
                foreach (float z in new[] { z0 + 0.4f, CABIN_Z, z1 - 0.4f })
                    foreach (float x in new[] { x0 + 0.3f, x1 - 0.3f }) b.Block(0.4f, 0.22f, 0.4f, x, 0, z, "#9a9a94");
                b.Block(CABIN_W, CABIN_H, CABIN_LEN, CABIN_X, 0.22f, CABIN_Z, clad, Opt(ao: 0.82f));
                // the ribs of the cladding down its long sides
                int ribs = detail >= 2 ? 20 : 12;
                foreach (int s in new[] { -1, 1 })
                    for (int k = 0; k < ribs; k++)
                        b.Box(0.04f, CABIN_H - 0.2f, 0.06f, CABIN_X + s * (CABIN_W / 2 + 0.02f), 0.22f + CABIN_H / 2, z0 + 0.2f + k * (CABIN_LEN - 0.4f) / (ribs - 1), Shade(clad, 0.9));
                b.Box(CABIN_W + 0.12f, 0.12f, CABIN_LEN + 0.12f, CABIN_X, 0.22f + CABIN_H + 0.04f, CABIN_Z, trim);
                // the door (west side), its frame, handle and the WC and washroom plates on it
                float dz = CABIN_Z - 1.2f, wx = x0 - 0.03f;
                b.Box(0.04f, 2.05f, 0.95f, wx, 0.22f + 1.03f, dz, "#2f3d34");
                b.Box(0.05f, 0.04f, 0.15f, wx - 0.03f, 0.22f + 1.0f, dz + 0.32f, "#b9c0c8", Opt(gloss: 0.7f));
                b.Box(0.02f, 0.18f, 0.18f, wx - 0.02f, 0.22f + 1.55f, dz, "#1f6fb8");
                b.Box(0.02f, 0.18f, 0.18f, wx - 0.02f, 0.22f + 1.55f, dz - 0.24f, "#1f8a4c");
                // the steps and handrail up to it
                for (int k = 0; k < 2; k++) b.Box(0.32f, 0.06f, 1.0f, x0 - 0.2f - k * 0.3f, 0.2f - k * 0.1f, dz, "#9aa1aa");
                b.Cyl(0.02f, 0.02f, 0.9f, 6, x0 - 0.5f, 0.6f, dz - 0.55f, "#d8b120");
                b.Box(0.6f, 0.04f, 0.04f, x0 - 0.35f, 1.05f, dz - 0.55f, "#d8b120", Opt(rz: 0.35f));
                // two frosted windows with grilles (south of the door) and a lamp over the door
                foreach (float wz in new[] { CABIN_Z + 0.6f, CABIN_Z + 2.0f })
                {
                    b.Box(0.04f, 0.6f, 0.9f, wx, 0.22f + 1.75f, wz, "#c9d3d8", Opt(gloss: 0.8f));
                    for (int k = 0; k < 4; k++) b.Box(0.05f, 0.62f, 0.025f, wx - 0.02f, 0.22f + 1.75f, wz - 0.36f + k * 0.24f, "#3a414c");
                }
                b.Box(0.18f, 0.08f, 0.3f, x0 - 0.1f, 0.22f + 2.05f, dz + 0.75f, "#3a414c");
                b.Box(0.12f, 0.03f, 0.24f, x0 - 0.12f, 0.22f + 2.0f, dz + 0.75f, "#fff4d6", Opt(glow: 1));
                // the water heater's flue and a vent on the roof
                b.Cyl(0.06f, 0.06f, 0.5f, 8, CABIN_X + 0.6f, 0.22f + CABIN_H + 0.3f, z1 - 0.6f, "#9aa1aa");
                b.Box(0.4f, 0.15f, 0.4f, CABIN_X - 0.3f, 0.22f + CABIN_H + 0.15f, z0 + 0.8f, "#8d939b");
                contact.Around(x0, z0, x1, z1, 1.2f, 0.25f, CY);
                // a bench and a bin by the door
                b.Block(0.4f, 0.45f, 1.5f, x0 - 0.9f, 0, CABIN_Z + 1.8f, "#6b4a2e", Opt(ao: 0.8f));
                b.Block(0.08f, 0.45f, 1.5f, x0 - 0.72f, 0.45f, CABIN_Z + 1.8f, "#6b4a2e");
                b.Cyl(0.24f, 0.22f, 0.8f, 10, x0 - 0.9f, 0.4f, z1 + 0.4f, "#2b5d3b", Opt(ao: 0.8f));
                // the concrete pad it stands on, with the path's slabs out towards the bays
                b.Block(CABIN_W + 2.4f, 0.06f, CABIN_LEN + 1.2f, CABIN_X - 0.6f, 0, CABIN_Z, "#b4b2ac", Opt(ao: 0.95f));
                for (int k = 0; k < 4; k++) b.Block(0.9f, 0.05f, 0.9f, x0 - 2.4f - k * 1.1f, 0, dz, "#b4b2ac");
            }
            // its sign on the wall over the door, facing the bays: green, as a safe condition sign is
            {
                var sign = SignRoot(site7Root, "Sign drivers' welfare", W(CABIN_X - CABIN_W / 2 - 0.05f, 0.22f + 2.3f, CABIN_Z - 1.2f), Facing(-Mathf.PI / 2));
                var polys = new System.Collections.Generic.List<(Vector2[], string)> { (RoundRect(1.5f, 0.48f, 0.03f), "#1f8a4c") };
                OwnedChild(sign, "panel", FlatMesh("sign panel", polys, -0.028f, 0.2f), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                float y = 0.24f - 0.03f;
                foreach (var (text, size, bold) in new[] { ("DRIVERS' WELFARE", 0.11f, true), ("Toilets  ·  Washroom", 0.075f, false), ("Drinking water", 0.075f, false) })
                {
                    float lineH = size * 1.55f;
                    var t = WorldText(sign, text, size, "#ffffff", new Vector3(0, y - lineH / 2, -0.036f), Quaternion.identity, 1, bold);
                    t.GetComponent<TextMesh>().anchor = TextAnchor.MiddleCenter;
                    y -= lineH + 0.01f;
                }
            }

            // electric car charging at the east end of the gatehouse's row: the bays painted green with their symbol, and a
            // charging post behind each (a white pedestal, its green band, a socket each side and its screen lit)
            var paint = new GeoBuilder();
            foreach (var bay in CarPark.CarParkBays(0))
            {
                if (bay.row != BayRow.C || bay.x < 41) continue;
                float bx = (float)bay.x, bz = (float)bay.z;
                float hl = (float)CarPark.CAR.length / 2 + 0.25f;
                paint.Box(1.85f, 0.004f, hl * 2, bx, 0.03f, bz, "#2e9d5b");
                // a white lightning flash, as a chevron of two strokes
                paint.Box(0.14f, 0.004f, 0.8f, bx - 0.08f, 0.036f, bz - 0.25f, "#ffffff", Opt(ry: 0.45f));
                paint.Box(0.14f, 0.004f, 0.8f, bx + 0.08f, 0.036f, bz + 0.25f, "#ffffff", Opt(ry: 0.45f));
                float pz = bz + hl + 0.35f;
                b.Block(0.36f, 0.08f, 0.3f, bx, 0, pz, "#9a9a94");
                b.Block(0.3f, 1.3f, 0.22f, bx, 0.08f, pz, "#f2f3f5", Opt(ao: 0.85f));
                b.Box(0.31f, 0.12f, 0.23f, bx, 1.15f, pz, "#2e9d5b");
                b.Box(0.16f, 0.1f, 0.012f, bx, 1.0f, pz - 0.115f, "#5be38f", Opt(glow: 0.6f));
                foreach (int s in new[] { -1, 1 }) b.Box(0.012f, 0.12f, 0.1f, bx + s * 0.155f, 0.85f, pz, "#2a2f38");
                // the cable hung on its holster
                b.Cyl(0.02f, 0.02f, 0.5f, 6, bx + 0.17f, 0.55f, pz, "#1b1d21");
                contact.Disc(bx, pz, 0.35f, 0.25f, CY, 8);
            }
            OwnedChild(site7Root, "real 7 kit", b.Build("real 7 kit"), VertexMaterial());
            if (!paint.Empty) OwnedChild(site7Root, "EV bays", paint.Build("EV bays"), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (!contact.Empty) contact.Build(site7Root, "Real 7 contact shadows");
        }
    }
}
