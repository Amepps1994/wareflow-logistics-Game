using System;
using UnityEngine;
using static WareFlow.Game.P;

namespace WareFlow.Game
{
    /// <summary>
    /// The surroundings that depend on the site (the original `render/layers/staticWorld.ts` buildRiver, buildHarbour and
    /// buildInterstate): a river quay with a barge, a far bank and a road bridge (Riverside); a container harbour with a
    /// ship alongside, two gantry cranes, the terminal's stacks and a breakwater with its lighthouse (Eastport); a six-lane
    /// interstate with its traffic and sign gantry and a trailer park (Regional). Southfield's city blocks are drawn with
    /// the rest of the yard (WorldSite). Water, quays and road surfaces receive shadows only; what stands on them casts.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>The water's edge: this far north of the site's north fence.</summary>
        const float BANK_OFFSET = 9;

        /// <summary>The surfaces (receiving shadows only) and what stands on them (casting too), under one parent; the open water (if any) in a material of its own (WaterMaterial).</summary>
        void SceneryMeshes(string name, GeoBuilder g, GeoBuilder b, GeoBuilder water = null)
        {
            var root = new GameObject(name).transform;
            root.SetParent(staticRoot, false);
            if (!g.Empty) OwnedChild(root, "surface", g.Build($"{name} surface"), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (water != null && !water.Empty) OwnedChild(root, "water", water.Build($"{name} water"), WaterMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (!b.Empty) OwnedChild(root, "structures", b.Build($"{name} structures"), VertexMaterial());
        }

        static Material waterMat;

        /// <summary>
        /// Open water (graphics round 7): VertexLit's water (_Water): waves running downwind with the site's wind, the sky and
        /// the sun's glitter on them, darker and clearer than the old flat blue, rain ringing on it in a shower; never wet
        /// or snowy itself (_Weather -1: the rain's rings only).
        /// </summary>
        static Material WaterMaterial()
        {
            if (waterMat != null) return waterMat;
            waterMat = MakeVertexMaterial("WareFlow water", 0.9f, 0);
            waterMat.SetFloat("_Water", 1);
            waterMat.SetFloat("_Weather", -1);
            waterMat.SetFloat("_KindGloss", 0);
            return waterMat;
        }

        /// <summary>Water to the north of the site with a paved quay along its edge (`bankZ`: the quay's edge).</summary>
        static void Waterfront(GeoBuilder g, GeoBuilder b, GeoBuilder w, float bankZ, float farZ)
        {
            w.Flat(900, bankZ - farZ, 0, 0.015f, (bankZ + farZ) / 2, water);
            w.Flat(900, (bankZ - farZ) * 0.45f, 0, 0.018f, farZ + (bankZ - farZ) * 0.22f, waterDeep);
            g.Flat(900, 4.2f, 0, 0.03f, bankZ + 2.1f, quay);
            b.Block(900, 0.5f, 0.6f, 0, -0.2f, bankZ, quayEdge);
            for (float x = -150; x <= 150; x += 12) b.Cyl(0.22f, 0.28f, 0.6f, 8, x, 0.3f, bankZ + 0.7f, "#3a414f");
        }

        static readonly string[] STACK_COLOURS = { container1, container2, container3, hullRed, "#f0a020", trailerWhite };

        /// <summary>Rows by columns of containers, each pile up to `tiers` high, coloured at random from `seed`.</summary>
        static void ContainerStack(GeoBuilder b, float x, float z, int rows, int cols, int tiers, double seed, float rotY = 0)
        {
            var r = Rng(seed);
            bool turned = rotY != 0;
            for (int i = 0; i < rows; i++)
                for (int j = 0; j < cols; j++)
                {
                    int h = 1 + (int)Math.Floor(r() * tiers);
                    for (int t = 0; t < h; t++)
                    {
                        float cx = x + (turned ? i * 2.6f : j * 6.4f);
                        float cz = z + (turned ? j * 6.4f : i * 2.6f);
                        // (each box a little lighter or darker than the next of its colour: paint of different ages)
                        b.Block(turned ? 2.44f : 6.1f, 2.55f, turned ? 6.1f : 2.44f, cx, t * 2.6f, cz, STACK_COLOURS[(int)Math.Floor(r() * STACK_COLOURS.Length)], Opt(ao: 0.85f, vary: 0.06f));
                    }
                }
        }

        static void Ship(GeoBuilder b, float x, float z, float len)
        {
            // the hull ends inside the red band round the gunwale, which runs a little past it (the band's and the hull's
            // tops and ends in one plane would flicker)
            b.Block(len, 4.0f, 13, x, -1.8f, z, hull, Opt(ao: 0.8f));
            b.Block(len + 0.04f, 0.6f, 13.2f, x, 1.8f, z, hullRed);
            b.Block(len * 0.92f, 0.2f, 12, x, 2.4f, z, "#9aa5b7");
            // the bridge at the stern
            b.Block(7, 9, 11, x + len / 2 - 6, 2.4f, z, craneWhite, Opt(ao: 0.84f));
            b.Box(7.1f, 1.1f, 11.1f, x + len / 2 - 6, 9.6f, z, windowDark);
            b.Block(1.4f, 4, 1.4f, x + len / 2 - 8, 11.4f, z, hullRed);
            ContainerStack(b, x - len / 2 + 6, z - 4.8f, 4, (int)Math.Floor((len - 22) / 6.4), 3, 11);
        }

        static void GantryCrane(GeoBuilder b, float x, float z)
        {
            const float legH = 24;
            foreach (float dx in new[] { -5f, 5f })
                foreach (float dz in new[] { -8f, 8f }) b.Block(0.9f, legH, 0.9f, x + dx, 0, z + dz, craneBlue);
            foreach (float dz in new[] { -8f, 8f }) b.Box(11, 1.2f, 1.2f, x, legH - 4, z + dz, craneBlue);
            b.Box(1.4f, 1.6f, 54, x, legH + 0.8f, z - 12, craneBlue);
            b.Box(1.1f, 0.8f, 52, x, legH + 2.2f, z - 12, craneWhite);
            b.Block(2.6f, 2.4f, 3, x, legH - 3, z - 18, craneWhite, Opt(ao: 0.9f));
            b.Box(0.1f, 9, 0.1f, x - 0.6f, legH - 7, z - 24, "#3a414f");
            b.Box(0.1f, 9, 0.1f, x + 0.6f, legH - 7, z - 24, "#3a414f");
            b.Block(6.1f, 2.55f, 2.44f, x, legH - 14, z - 24, container2);
        }

        /// <summary>Riverside: the river north of the site, a barge with containers at the quay, the far bank's park and houses, a road bridge to the west.</summary>
        void BuildRiver(float siteZ0)
        {
            float bankZ = siteZ0 - BANK_OFFSET;
            var g = new GeoBuilder();
            var b = new GeoBuilder();
            var w = new GeoBuilder();
            Waterfront(g, b, w, bankZ, -150);
            g.Flat(900, 3, 0, 0.02f, -150, grass);
            // the far bank: park and low buildings; the trees coarse (they are a long way off), each crown over its own
            // trunk, darker underneath; the buildings in the town's pale tones
            var r = Rng(91);
            int detail = GraphicsQuality.Detail;
            int seed = 900;
            for (float x = -160; x <= 160; x += 11)
            {
                float tx = x + (float)r() * 4, tz = -156 - (float)r() * 6;
                string col = r() < 0.5 ? tree : treeDark;
                b.Cyl(0.12f, 0.16f, 1.7f, detail == 0 ? 5 : 6, tx, 0.85f, tz, trunk);
                b.Blob(1.3f, tx, 2.6f, tz, col, 0.09f, ++seed, detail == 0 ? 6 : 7, detail == 0 ? 4 : 5, Opt(ao: 0.72f, top: 1.06f));
            }
            string[] tones = { cityBlock, "#e6e3dc", "#dfe4e7", "#e9e7e1", "#d8dcd9" };
            for (float x = -150; x <= 150; x += 30) b.Block(16, 4 + (float)r() * 8, 12, x + (float)r() * 6, 0, -172 - (float)r() * 8, tones[Mathf.Min(tones.Length - 1, (int)(r() * tones.Length))], Opt(ao: 0.86f));
            // a river barge with containers tied up at the quay
            b.Block(46, 2.2f, 10, -6, -1.2f, bankZ - 9, hull, Opt(ao: 0.8f));
            b.Block(46.2f, 0.4f, 10.2f, -6, 0.9f, bankZ - 9, hullRed);
            b.Block(6, 4, 8, 13, 1.0f, bankZ - 9, craneWhite, Opt(ao: 0.86f));
            b.Box(6.1f, 1, 8.1f, 13, 4.2f, bankZ - 9, windowDark);
            ContainerStack(b, -26, bankZ - 12.8f, 3, 5, 2, 23);
            // a road bridge to the west
            b.Block(14, 1.2f, 120, -120, 6, -100, "#dfe5f0", Opt(ao: 0.9f));
            foreach (float z in new[] { -70f, -100f, -130f }) b.Block(3, 6, 3, -120, 0, z, quayEdge);
            b.Box(0.3f, 1, 120, -126.8f, 7.7f, -100, barrier);
            b.Box(0.3f, 1, 120, -113.2f, 7.7f, -100, barrier);
            SceneryMeshes("River", g, b, w);
        }

        /// <summary>Eastport: the harbour north of the site, a ship alongside worked by two gantry cranes, the container terminal to the east, a breakwater with its lighthouse far out.</summary>
        void BuildHarbour(float siteZ0)
        {
            float bankZ = siteZ0 - BANK_OFFSET;
            var g = new GeoBuilder();
            var b = new GeoBuilder();
            var w = new GeoBuilder();
            Waterfront(g, b, w, bankZ, -260);
            // the container terminal east of the site
            g.Flat(110, 120, 112, 0.012f, -6, quay);
            ContainerStack(b, 62, -40, 6, 4, 4, 51);
            ContainerStack(b, 96, -40, 6, 4, 3, 52);
            ContainerStack(b, 62, 0, 5, 4, 4, 53);
            ContainerStack(b, 96, 0, 5, 4, 2, 54);
            // a ship alongside with two cranes working it
            Ship(b, 20, bankZ - 14, 120);
            GantryCrane(b, -8, bankZ + 2);
            GantryCrane(b, 40, bankZ + 2);
            // the breakwater and the lighthouse far out
            b.Block(240, 1.6f, 6, -40, -0.5f, -235, quayEdge);
            b.Cyl(1.4f, 1.8f, 12, 12, 78, 6, -235, craneWhite);
            b.Cyl(1.0f, 1.2f, 2.2f, 12, 78, 13.1f, -235, hullRed);
            SceneryMeshes("Harbour", g, b, w);
        }

        static readonly int[] HIGHWAY_LANES = { 3, 9, 15, 21, 27, 33 };
        static readonly string[] CAB_COLOURS = { craneBlue, hullRed, "#11a58c" };
        static readonly string[] CAR_COLOURS = { "#e14b3f", "#f4f6fb", "#2554e8", "#3a414f" };
        static readonly string[] TRAILER_BANDS = { craneBlue, hullRed, "#11a58c", "#f0a020" };

        /// <summary>Regional: a six-lane interstate north of the site with its traffic and an overhead sign gantry, and a trailer park east of the site.</summary>
        void BuildInterstate(float siteZ0)
        {
            var g = new GeoBuilder();
            var b = new GeoBuilder();
            float z0 = siteZ0 - 30;
            // six lanes with a barrier down the middle
            g.Flat(900, 36, 0, 0.02f, z0 - 18, highway);
            foreach (int k in new[] { 1, 2, 4, 5 }) g.Dashed(-450, z0 - k * 6, 450, z0 - k * 6, 0.18f, 0.035f, laneWhite, 4, 6);
            g.Line(-450, z0 - 0.6f, 450, z0 - 0.6f, 0.2f, 0.035f, laneWhite);
            g.Line(-450, z0 - 35.4f, 450, z0 - 35.4f, 0.2f, 0.035f, laneWhite);
            b.Block(900, 0.9f, 0.6f, 0, 0, z0 - 18, barrier);
            // (its traffic drives: WorldTraffic)
            var r = Rng(77);
            // the overhead sign gantry
            foreach (float z in new[] { z0 + 1, z0 - 37 }) b.Block(0.6f, 7.5f, 0.6f, -70, 0, z, "#aeb8ca");
            b.Box(0.8f, 0.8f, 39, -70, 7.4f, z0 - 18, "#aeb8ca");
            b.Box(0.3f, 2.6f, 10, -70, 5.8f, z0 - 9, "#1f7a4d");
            b.Box(0.3f, 2.6f, 10, -70, 5.8f, z0 - 27, "#1f7a4d");
            // the trailer park east of the site
            g.Flat(70, 90, 90, 0.015f, -4, apron);
            for (int row = 0; row < 3; row++)
                for (int k = 0; k < 9; k++)
                {
                    if (r() < 0.2) continue;
                    float x = 62 + row * 18;
                    float z = -42 + k * 3.6f;
                    b.Block(13, 3.0f, 2.5f, x, 1.1f, z, trailerWhite, Opt(ao: 0.86f));
                    b.Box(13.1f, 0.3f, 2.55f, x, 3.0f, z, TRAILER_BANDS[(int)Math.Floor(r() * 4)]);
                    b.Block(0.15f, 1.1f, 0.15f, x - 5.5f, 0, z, "#8e98ab");
                }
            for (int k = 0; k <= 9; k++) g.Line(55, -44 + k * 3.6f, 105, -44 + k * 3.6f, 0.1f, 0.03f, laneWhite);
            SceneryMeshes("Interstate", g, b);
        }
    }
}
