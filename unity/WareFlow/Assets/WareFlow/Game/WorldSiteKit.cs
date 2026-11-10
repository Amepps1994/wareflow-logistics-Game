using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The kit a real distribution centre's yard has round its warehouse (world pass, November 2026; drawn only, nothing in
    /// the simulation): the sprinkler system's water tank, a bolted steel cylinder on its concrete base with a caged ladder,
    /// and its pump house; the waste area by the building (a static compactor fed through the wall, an open skip of broken
    /// pallets and offcuts, four 1,100-litre bins and a stack of baled cardboard); stacks of empty pallets waiting for
    /// collection (pooled blue and red ones and plain wood); a smoking shelter well away from the doors, with a member of
    /// staff on a break in it now and then; a cycle shelter by the office; three flagpoles inside the fence by the site
    /// sign, their flags streaming in the wind (still in Reduced motion, hanging in a calm); CCTV cameras on poles at the
    /// fence's corners and a number-plate camera at the gate; the fire assembly point sign and a grit bin; and on the
    /// public road a bus stop each way, a shelter, its flag and the yellow box on the road. The static parts are one mesh
    /// built with the site; the flags are one small mesh moved every frame.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>Where the kit stands on a layout (plan metres): the classic building leaves the north-east yard free; the hub fills it, so its waste area goes behind the north lane.</summary>
        sealed class KitSpots
        {
            public Vector2 tank, pump, compactor, skip, bins, bales, pallets, smoking;
            public float tankR;
            /// <summary>The compactor's feed end against a wall at +x (false: free-standing, its feed end at -x).</summary>
            public bool compactorAtWall;
        }

        static KitSpots KitFor(SiteLayout L)
        {
            if (L.hub)
                return new KitSpots
                {
                    tank = new Vector2(41.8f, -46.4f), tankR = 3.7f, pump = new Vector2(42.6f, -38.0f),
                    compactor = new Vector2(-40.0f, -82.6f), compactorAtWall = false, skip = new Vector2(-31.0f, -82.6f),
                    // (the bins and the pallets between the north lane's lamp posts at x -24 and -4)
                    bins = new Vector2(-22.6f, -82.2f), bales = new Vector2(-13.5f, -82.6f), pallets = new Vector2(-10.0f, -82.3f),
                    smoking = new Vector2(43.0f, -33.6f),
                };
            float wallX = (float)(L.building.x1 + L.building.wall / 2);
            return new KitSpots
            {
                tank = new Vector2(41.4f, -46.6f), tankR = 3.9f, pump = new Vector2(43.4f, -38.6f),
                compactor = new Vector2(wallX + 0.2f + 2.8f, -36.0f), compactorAtWall = true, skip = new Vector2(11.5f, -44.5f),
                bins = new Vector2(4.0f, -27.5f), bales = new Vector2(12.5f, -31.5f), pallets = new Vector2(15.0f, -23.0f),
                smoking = new Vector2(27.2f, -9.0f),
            };
        }

        /// <summary>The bus stops on the public road: x along it, and the side (-1 the site's side, westbound; 1 the far side, eastbound).</summary>
        public static readonly (float x, int side)[] BUS_STOPS = { (72f, -1), (-74.5f, 1) };
        /// <summary>The stop's flag (where a bus's front stops) this far from the shelter towards the way the bus goes.</summary>
        const float BUS_FLAG_AHEAD = 3.5f;

        /// <summary>The flagpoles inside the south fence, by the site sign (plan x, z), their height and the flag's size.</summary>
        static readonly float[] FLAG_XS = { 15.2f, 16.8f, 18.4f };
        const float FLAG_Z = 46.2f, FLAG_POLE = 9.0f, FLAG_W = 2.2f, FLAG_H = 1.1f;
        const int FLAG_NX = 10, FLAG_NY = 5;

        static GeoBuilder.PartOpts K(float rx = 0, float ry = 0, float rz = 0, float ao = 0, float top = 0, float gloss = 0, float glow = 0, float vary = 0, Surface? surface = null, float sx = 0, float sy = 0, float sz = 0) =>
            new GeoBuilder.PartOpts { rx = rx, ry = ry, rz = rz, ao = ao, top = top, gloss = gloss, glow = glow, vary = vary, surface = surface, sx = sx, sy = sy, sz = sz };

        Transform kitRoot;
        Mesh flagMesh;
        Vector3[] flagVerts;
        Color[] flagCols;
        float flagTime;
        PersonView smoker;
        Vector2 smokerAt;
        float smokerFace;

        void BuildSiteKit(SiteLayout L, GameState s)
        {
            int detail = GraphicsQuality.Detail;
            var k = KitFor(L);
            kitRoot = new GameObject("Site kit").transform;
            kitRoot.SetParent(staticRoot, false);
            var b = new GeoBuilder();
            var contact = new ContactShadows();
            const float CY = 0.046f;
            SprinklerTank(b, contact, k, detail, CY);
            PumpHouse(b, contact, k, detail, CY);
            WasteArea(b, contact, k, detail, CY);
            PalletStacks(b, contact, k.pallets, detail, CY);
            SmokingShelter(b, contact, k.smoking, L.hub ? Mathf.PI / 2 : 0, detail, CY);
            CycleShelter(b, contact, detail, CY);
            Flagpoles(b, contact, detail, CY);
            Cameras(b, contact, L, detail, CY);
            GritBin(b, 33.0f, 24.8f);
            BusStops(b, detail);
            var streetPools = StreetLights(b, contact, detail);
            OwnedChild(kitRoot, "kit", b.Build("site kit"), VertexMaterial());
            if (!contact.Empty) contact.Build(kitRoot, "Kit contact shadows");
            // the street lights' pools on the road after dark (their lanterns 8 m up)
            LightPools(kitRoot, streetPools, "Street lamplight", 7.9f);
            // the signs: on the pump house, by the smoking shelter, the assembly point and the bus stops' flags
            PanelSign(kitRoot, new Vector2(45.25f, 25.6f), 0.62f, 0.62f, "#1f8a4c", new[] { ("FIRE", 0.09f, true), ("ASSEMBLY", 0.075f, true), ("POINT", 0.075f, true) }, -Mathf.PI / 2);
            var sm = k.smoking;
            PanelSign(kitRoot, L.hub ? new Vector2(sm.x - 2.2f, sm.y + 1.4f) : new Vector2(sm.x + 2.3f, sm.y + 1.3f), 0.5f, 0.34f, "#ffffff", new[] { ("SMOKING", 0.07f, true), ("AREA", 0.06f, false) }, L.hub ? -Mathf.PI / 2 : 0, "#3d7a3a");
            foreach (var (x, side) in BUS_STOPS) BusStopFlag(kitRoot, x, side);
            Plate(kitRoot, "SPRINKLER PUMPS", "#c8262c", 1.5f, 0.24f, 0.09f, W(k.pump.x, 2.45, k.pump.y + 1.81f), Facing(0));
            BuildFlags();
            smokerAt = sm;
            smokerFace = L.hub ? Mathf.PI : -Mathf.PI / 2;
            smoker = null;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The sprinkler tank and its pump house

        void SprinklerTank(GeoBuilder b, ContactShadows contact, KitSpots k, int detail, float CY)
        {
            float x = k.tank.x, z = k.tank.y, r = k.tankR;
            const float H = 8.4f, BASE = 0.25f;
            int seg = detail >= 2 ? 28 : detail == 1 ? 22 : 16;
            const string steel = "#6f8a78", seam = "#5d7566", concrete = "#b9b6ae", rail = "#e2b23a";
            // the concrete base, then the tank of bolted panels (1.22 m courses), each course's flange a hair proud
            b.Cyl(r + 0.45f, r + 0.5f, BASE, seg, x, BASE / 2, z, concrete, K(ao: 0.85f, surface: Surface.Concrete));
            var shell = K(ao: 0.8f, top: 1.02f, vary: 0.02f, surface: Surface.Metal);
            b.Cyl(r, r, H, seg, x, BASE + H / 2, z, steel, shell);
            int courses = Mathf.RoundToInt(H / 1.22f);
            if (detail >= 1)
                for (int i = 1; i < courses; i++) b.Cyl(r + 0.025f, r + 0.025f, 0.06f, seg, x, BASE + i * H / courses, z, seam, K(surface: Surface.Metal));
            if (detail >= 2)
                // the panels' vertical joints, staggered a little course to course
                for (int i = 0; i < seg; i += 2)
                {
                    float a = i * Mathf.PI * 2 / seg;
                    b.Box(0.05f, H - 0.1f, 0.05f, x + Mathf.Cos(a) * (r + 0.02f), BASE + H / 2, z + Mathf.Sin(a) * (r + 0.02f), seam, K(ry: -a));
                }
            // the roof: a shallow cone of sheet with a vent at its peak, a handrail round its edge
            b.Cone(r + 0.08f, 0.75f, seg, x, BASE + H + 0.375f, z, "#8e9a92", K(ao: 0.9f, top: 1.06f, surface: Surface.Metal));
            b.Cyl(0.22f, 0.25f, 0.4f, 10, x, BASE + H + 0.9f, z, "#7c8781");
            b.Cyl(0.32f, 0.32f, 0.06f, 10, x, BASE + H + 1.12f, z, "#7c8781");
            if (detail >= 1)
                for (int i = 0; i < seg; i += 2)
                {
                    float a = i * Mathf.PI * 2 / seg;
                    b.Box(0.04f, 1.0f, 0.04f, x + Mathf.Cos(a) * (r - 0.1f), BASE + H + 0.5f, z + Mathf.Sin(a) * (r - 0.1f), rail);
                }
            // the top rail: a ring (a lathe of a small square), not a disc over the roof
            var ring = new List<Vector2> { new Vector2(r - 0.13f, 0), new Vector2(r - 0.07f, 0), new Vector2(r - 0.07f, 0.05f), new Vector2(r - 0.13f, 0.05f) };
            b.Lathe(ring, seg, x, BASE + H + 0.98f, z, rail);
            // the caged ladder up the yard side (facing the pump house, so it shows from the usual view), and the outlet pipe
            float la = Mathf.Atan2(k.pump.y - z, k.pump.x - x) + 0.5f;
            float lx = x + Mathf.Cos(la) * (r + 0.3f), lz = z + Mathf.Sin(la) * (r + 0.3f);
            float tx = -Mathf.Sin(la), tz = Mathf.Cos(la);
            foreach (int sd in new[] { -1, 1 }) b.Box(0.05f, H + 1.1f, 0.05f, lx + tx * sd * 0.22f, (H + 1.1f) / 2 + BASE, lz + tz * sd * 0.22f, "#c9cdd0");
            for (float y = 0.4f; y < H + 1; y += 0.3f) b.Box(0.04f, 0.03f, 0.46f, lx, BASE + y, lz, "#c9cdd0", K(ry: -la));
            if (detail >= 1)
                for (float y = 2.4f; y < H + 1.1f; y += 0.8f)
                {
                    // the cage's hoops (an open box round the ladder), from 2.4 m up
                    float hx = lx + Mathf.Cos(la) * 0.4f, hz = lz + Mathf.Sin(la) * 0.4f;
                    b.Box(0.04f, 0.04f, 0.8f, hx + Mathf.Cos(la) * 0.32f, BASE + y, hz + Mathf.Sin(la) * 0.32f, "#c9cdd0", K(ry: -la));
                    foreach (int sd in new[] { -1, 1 }) b.Box(0.7f, 0.04f, 0.04f, hx + tx * sd * 0.4f, BASE + y, hz + tz * sd * 0.4f, "#c9cdd0", K(ry: -la));
                }
            // the suction pipe from the tank's foot to the pump house, on two saddles
            float px = k.pump.x, pz = k.pump.y - 1.8f;
            float sx = x + (px - x) * (r / Mathf.Max(0.1f, Vector2.Distance(k.tank, new Vector2(px, pz)))), sz = z + (pz - z) * (r / Mathf.Max(0.1f, Vector2.Distance(k.tank, new Vector2(px, pz))));
            float plen = Vector2.Distance(new Vector2(sx, sz), new Vector2(px, pz));
            float pa = Mathf.Atan2(pz - sz, px - sx);
            b.Cyl(0.16f, 0.16f, plen, 10, (sx + px) / 2, 0.55f, (sz + pz) / 2, "#c8262c", K(rz: Mathf.PI / 2, ry: -pa, gloss: 0.4f));
            if (detail >= 1) b.Cyl(0.24f, 0.24f, 0.12f, 10, sx + Mathf.Cos(pa) * 0.15f, 0.55f, sz + Mathf.Sin(pa) * 0.15f, "#a61f24", K(rz: Mathf.PI / 2, ry: -pa));
            contact.Disc(x, z, r + 1.1f, 0.3f, CY, 16);
        }

        void PumpHouse(GeoBuilder b, ContactShadows contact, KitSpots k, int detail, float CY)
        {
            float x = k.pump.x, z = k.pump.y;
            const float w = 4.2f, d = 3.6f, h = 2.9f;
            const string clad = "#c9ced3", trim = "#4d5a66";
            var wall = K(ao: 0.82f, vary: 0.02f, surface: Surface.Cladding);
            b.Block(w + 0.2f, 0.15f, d + 0.2f, x, 0, z, "#b9b6ae", K(surface: Surface.Concrete));
            b.Block(w, h, d, x, 0.15f, z, clad, wall);
            if (detail >= 1) for (float dx = -w / 2 + 0.3f; dx < w / 2; dx += 0.3f) b.Box(0.03f, h - 0.1f, d + 0.02f, x + dx, 0.15f + h / 2, z, P.Shade(clad, 0.94), K(surface: Surface.Cladding));
            b.Block(w + 0.3f, 0.18f, d + 0.3f, x, 0.15f + h, z, trim, K(ao: 0.9f, top: 1.04f));
            // its door on the yard side (south), louvres either side, the diesel pump's exhaust up through the roof
            b.Block(1.0f, 2.1f, 0.06f, x - 0.8f, 0.15f, z + d / 2 + 0.02f, "#2f5d48", K(ao: 0.9f));
            b.Box(0.04f, 0.04f, 0.12f, x - 0.42f, 1.15f, z + d / 2 + 0.07f, "#c9cdd0");
            foreach (float lx in new[] { 0.7f, 1.55f })
            {
                b.Box(0.6f, 0.6f, 0.04f, x + lx, 1.9f, z + d / 2 + 0.02f, "#7b858f");
                if (detail >= 1) for (int i = 0; i < 5; i++) b.Box(0.56f, 0.03f, 0.05f, x + lx, 1.66f + i * 0.12f, z + d / 2 + 0.04f, "#5d6670");
            }
            b.Cyl(0.11f, 0.11f, 1.6f, 8, x + 1.4f, 0.15f + h + 0.8f, z - 0.9f, "#5d6670");
            b.Cyl(0.15f, 0.12f, 0.2f, 8, x + 1.4f, 0.15f + h + 1.65f, z - 0.9f, "#3a4047");
            contact.AroundBox(x, z, w, d, 0.9f, 0.26f, CY);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Waste: a compactor, an open skip, the bins and baled cardboard

        void WasteArea(GeoBuilder b, ContactShadows contact, KitSpots k, int detail, float CY)
        {
            // the static compactor: a closed container on its rails with the ram's housing at the feed end (against the
            // wall, where the waste comes through it from inside, or with a hopper on a free-standing one)
            {
                float x = k.compactor.x, z = k.compactor.y;
                const float L = 5.6f, Wd = 2.4f, H = 2.35f;
                const string body = "#2c5aa0", dark = "#1f3f72";
                var o = K(ao: 0.82f, vary: 0.03f, surface: Surface.Metal);
                b.Block(L, 0.18f, Wd - 0.3f, x, 0, z, "#3a3f45");
                b.Block(L, H, Wd, x, 0.18f, z, body, o);
                if (detail >= 1)
                    for (float dx = -L / 2 + 0.45f; dx < L / 2 - 0.2f; dx += 0.7f)
                        foreach (int sd in new[] { -1, 1 }) b.Box(0.1f, H - 0.2f, 0.06f, x + dx, 0.18f + H / 2, z + sd * (Wd / 2 + 0.02f), dark);
                float feed = k.compactorAtWall ? -1 : 1;
                // the rear doors' hinges and locking bars at the far end
                float rx = x - feed * (L / 2 + 0.02f);
                b.Box(0.05f, H - 0.2f, Wd - 0.2f, rx, 0.18f + H / 2, z, dark);
                foreach (float dz in new[] { -0.45f, 0.45f }) b.Box(0.07f, H - 0.3f, 0.06f, rx - feed * 0.04f, 0.18f + H / 2, z + dz, "#c9cdd0");
                // the ram's housing and the chute or hopper at the feed end
                float fx = x + feed * (L / 2 - 0.6f);
                b.Block(1.2f, 0.5f, Wd + 0.1f, fx, 0.18f + H, z, dark, K(ao: 0.9f));
                if (k.compactorAtWall)
                    b.Box(0.9f, 1.1f, 1.5f, x + feed * (L / 2 + 0.3f), 2.0f, z, "#7b858f", K(ao: 0.85f, surface: Surface.Metal));
                else
                    b.Box(1.2f, 0.9f, Wd + 0.3f, fx, 0.18f + H + 0.95f, z, "#7b858f", K(ao: 0.85f, rz: feed * 0.25f, surface: Surface.Metal));
                // the hydraulic power pack beside it, a grey cabinet
                b.Block(0.8f, 1.2f, 0.6f, fx, 0, z + Wd / 2 + 0.55f, "#9aa1aa", K(ao: 0.85f));
                contact.AroundBox(x, z, L, Wd, 0.9f, 0.28f, CY);
            }
            // the open skip of a roll-on, roll-off lorry: tapered sides, ribs, its load of broken pallets and offcuts
            {
                float x = k.skip.x, z = k.skip.y;
                const float L = 6.2f, Wd = 2.45f, H = 1.55f;
                const string skin = "#d9a028", rib = "#b78316";
                var o = K(ao: 0.8f, vary: 0.04f, surface: Surface.Metal);
                b.Block(L, 0.16f, 1.1f, x, 0, z, "#3a3f45");
                b.Block(L - 0.3f, 0.12f, Wd - 0.2f, x, 0.16f, z, rib, o);
                foreach (int sd in new[] { -1, 1 })
                {
                    b.Box(L, H, 0.07f, x, 0.2f + H / 2, z + sd * Wd / 2, skin, o);
                    if (detail >= 1) for (float dx = -L / 2 + 0.4f; dx < L / 2; dx += 0.8f) b.Box(0.1f, H, 0.12f, x + dx, 0.2f + H / 2, z + sd * (Wd / 2 + 0.05f), rib);
                    b.Box(L + 0.1f, 0.12f, 0.14f, x, 0.2f + H, z + sd * (Wd / 2 + 0.03f), rib);
                }
                b.Box(0.07f, H, Wd, x - L / 2, 0.2f + H / 2, z, skin, o);
                b.Box(0.07f, H, Wd, x + L / 2, 0.2f + H / 2, z, skin, o);
                // the hook bar at the front for the lorry's arm
                b.Box(0.5f, 0.6f, 0.12f, x + L / 2 + 0.25f, 1.3f, z, rib);
                // the load: broken pallet boards, a crushed carton bale and timber, lying a little below the rim
                b.Box(L - 0.3f, 0.12f, Wd - 0.2f, x, 1.05f, z, "#8a7354", K(surface: Surface.Wood));
                if (detail >= 1)
                {
                    var rw = new System.Random(11);
                    for (int i = 0; i < (detail >= 2 ? 16 : 8); i++)
                    {
                        float px = x + ((float)rw.NextDouble() - 0.5f) * (L - 1.2f), pz = z + ((float)rw.NextDouble() - 0.5f) * (Wd - 0.6f);
                        string c = i % 3 == 0 ? "#c9a26b" : i % 3 == 1 ? "#a98a5d" : "#b08a5a";
                        b.Box(1.1f, 0.05f + 0.1f * (i % 2), 0.12f + 0.4f * (i % 3 == 2 ? 1 : 0), px, 1.15f + 0.08f * (i % 4), pz, c, K(ry: (float)rw.NextDouble() * Mathf.PI, rz: ((float)rw.NextDouble() - 0.5f) * 0.4f, surface: Surface.Wood));
                    }
                }
                contact.AroundBox(x, z, L, Wd, 0.8f, 0.26f, CY);
            }
            // the bins: 1,100-litre four-wheeled bins with domed lids, general waste and recycling
            {
                string[] tones = { "#3a3f45", "#2c5aa0", "#2f7a3f", "#3a3f45" };
                for (int i = 0; i < 4; i++)
                {
                    float x = k.bins.x + i * 1.55f, z = k.bins.y;
                    string c = tones[i];
                    var o = K(ao: 0.75f, vary: 0.03f, surface: Surface.Plastic);
                    b.Block(1.26f, 1.05f, 0.98f, x, 0.2f, z, c, o);
                    b.Box(1.37f, 0.08f, 1.07f, x, 1.29f, z, P.Shade(c, 1.08), K(ao: 0.95f, surface: Surface.Plastic));
                    // the lid's hinge bar along the back
                    if (detail >= 1) b.Box(1.3f, 0.05f, 0.06f, x, 1.32f, z - 0.52f, P.Shade(c, 0.85f), K(surface: Surface.Plastic));
                    foreach (int sx in new[] { -1, 1 })
                        foreach (int sz in new[] { -1, 1 }) b.Cyl(0.09f, 0.09f, 0.05f, 8, x + sx * 0.5f, 0.09f, z + sz * 0.36f, "#202328", K(rx: Mathf.PI / 2));
                    b.Box(0.04f, 0.04f, 0.8f, x - 0.66f, 1.1f, z, "#5d6670");
                }
                contact.AroundBox(k.bins.x + 2.3f, k.bins.y, 6.0f, 1.0f, 0.6f, 0.24f, CY);
            }
            // baled cardboard: bales strapped with wire, stacked two high
            {
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 2; j++)
                        for (int lv = 0; lv < (i == 2 && j == 1 ? 1 : 2); lv++)
                        {
                            float x = k.bales.x + (i - 1) * 1.14f, z = k.bales.y + (j - 0.5f) * 0.84f, y = lv * 0.76f;
                            string c = (i + j + lv) % 3 == 0 ? "#b08a5a" : (i + j + lv) % 3 == 1 ? "#a7835a" : "#bc976a";
                            b.Block(1.1f, 0.75f, 0.8f, x, y, z, c, K(ao: 0.82f, vary: 0.05f, surface: Surface.Cardboard));
                            if (detail >= 1)
                                foreach (float dx in new[] { -0.3f, 0, 0.3f }) b.Box(0.02f, 0.77f, 0.82f, x + dx, y + 0.375f, z, "#6b6f76", K(surface: Surface.Metal));
                        }
                contact.AroundBox(k.bales.x, k.bales.y, 3.5f, 1.7f, 0.7f, 0.26f, CY);
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Empty pallets

        /// <summary>Stacks of empty pallets: pooled blue and red ones (their rental companies' colours) and plain softwood, each pallet's two decks a board proud of the gap between.</summary>
        void PalletStacks(GeoBuilder b, ContactShadows contact, Vector2 at, int detail, float CY)
        {
            string[] tones = { "#2f63b5", "#2f63b5", "#b23a2f", "#c9a26b", "#2f63b5", "#c9a26b", "#2f63b5", "#b23a2f" };
            int[] heights = { 16, 12, 14, 18, 9, 15, 17, 11 };
            const float PW = 1.2f, PD = 1.0f, PH = 0.144f;
            for (int i = 0; i < 8; i++)
            {
                float x = at.x + (i % 4) * 1.42f, z = at.y - (i / 4) * 1.22f;
                string c = tones[i];
                int n = heights[i];
                float yaw = ((i * 37) % 7 - 3) * 0.012f;
                // the gaps between the decks: a darker core, the blocks' shadows
                b.Block(PW - 0.06f, n * PH, PD - 0.06f, x, 0, z, P.Shade(c, 0.45), K(ry: yaw, surface: Surface.Wood));
                int step = detail >= 2 ? 1 : detail == 1 ? 2 : 4;
                for (int p = 0; p < n; p += step)
                {
                    float y = p * PH;
                    var o = K(ry: yaw, ao: 0.92f, vary: 0.05f, surface: Surface.Wood);
                    b.Box(PW, 0.022f, PD, x, y + 0.011f, z, c, o);
                    b.Box(PW, 0.022f, PD, x, y + PH - 0.011f, z, P.Shade(c, 1.05), o);
                    if (detail >= 2 && p % 3 == 0)
                        foreach (float dz in new[] { -0.42f, 0, 0.42f }) b.Box(PW + 0.005f, 0.07f, 0.1f, x, y + PH / 2, z + dz, P.Shade(c, 0.9), K(ry: yaw, surface: Surface.Wood));
                }
                b.Box(PW, 0.022f, PD, x, n * PH - 0.011f, z, P.Shade(c, 1.08), K(ry: yaw, top: 1.05f, surface: Surface.Wood));
            }
            contact.AroundBox(at.x + 2.13f, at.y - 0.61f, 5.8f, 2.4f, 0.7f, 0.26f, CY);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Shelters

        /// <summary>A smoking shelter: a galvanised frame, a clear roof and back panel, a bench and a cigarette bin on a post outside, open on the yard side (turned by `yaw`).</summary>
        void SmokingShelter(GeoBuilder b, ContactShadows contact, Vector2 at, float yaw, int detail, float CY)
        {
            float c = Mathf.Cos(yaw), s = Mathf.Sin(yaw);
            Vector2 R(float ax, float az) => new Vector2(at.x + ax * c + az * s, at.y - ax * s + az * c);
            const float w = 3.0f, d = 1.6f, h = 2.3f;
            // (frosted polycarbonate: pale, a little glossy, never the dark of window glass)
            const string frame = "#aab1b8", clear = "#dfe8ec";
            b.Block(w + 0.6f, 0.08f, d + 0.6f, at.x, 0, at.y, "#a8a49c", K(ry: yaw, surface: Surface.Concrete));
            foreach (int sx in new[] { -1, 1 })
                foreach (int sz in new[] { -1, 1 })
                {
                    var p = R(sx * (w / 2 - 0.05f), sz * (d / 2 - 0.05f));
                    b.Box(0.07f, h - (sz > 0 ? 0 : 0.15f), 0.07f, p.x, 0.08f + (h - (sz > 0 ? 0 : 0.15f)) / 2, p.y, frame);
                }
            // the roof falls to the back; back and side panels
            var roof = R(0, 0);
            b.Box(w + 0.2f, 0.04f, d + 0.25f, roof.x, 0.08f + h - 0.08f, roof.y, clear, K(ry: yaw, rx: -0.09f, gloss: 0.6f, surface: Surface.Plastic));
            var back = R(0, -d / 2);
            b.Box(w - 0.1f, h - 0.5f, 0.03f, back.x, 0.3f + (h - 0.5f) / 2, back.y, clear, K(ry: yaw, gloss: 0.6f, surface: Surface.Plastic));
            foreach (int sx in new[] { -1, 1 })
            {
                var sp = R(sx * (w / 2 - 0.02f), 0);
                b.Box(0.03f, h - 0.6f, d - 0.15f, sp.x, 0.35f + (h - 0.6f) / 2, sp.y, clear, K(ry: yaw, gloss: 0.6f, surface: Surface.Plastic));
            }
            // the bench along the back
            var bench = R(0, -d / 2 + 0.3f);
            b.Box(w - 0.4f, 0.05f, 0.32f, bench.x, 0.55f, bench.y, "#5d6670", K(ry: yaw, surface: Surface.Metal));
            foreach (int sx in new[] { -1, 1 }) { var lg = R(sx * (w / 2 - 0.4f), -d / 2 + 0.3f); b.Box(0.05f, 0.5f, 0.28f, lg.x, 0.3f, lg.y, "#5d6670", K(ry: yaw)); }
            // the cigarette bin: a black post with a steel top, just outside
            var bin = R(w / 2 + 0.5f, d / 2 - 0.1f);
            b.Cyl(0.1f, 0.12f, 0.95f, 10, bin.x, 0.55f, bin.y, "#1f2328", K(gloss: 0.5f));
            b.Cyl(0.11f, 0.11f, 0.08f, 10, bin.x, 1.06f, bin.y, "#c9cdd0", K(gloss: 0.7f));
            contact.AroundBox(at.x, at.y, w + 0.6f, d + 0.6f, 0.6f, 0.22f, CY, Mathf.Abs(s) > 0.5f);
        }

        /// <summary>A cycle shelter along the office's north wall: a mono-pitch roof on four posts, Sheffield stands and the bikes of the staff who cycle in.</summary>
        void CycleShelter(GeoBuilder b, ContactShadows contact, int detail, float CY)
        {
            float x0 = 39.6f, x1 = 44.6f, z0 = 2.0f, z1 = 3.92f;
            const string frame = "#5d6670";
            foreach (float x in new[] { x0 + 0.1f, x1 - 0.1f })
            {
                b.Block(0.08f, 2.3f, 0.08f, x, 0, z0 + 0.1f, frame);
                b.Block(0.08f, 2.5f, 0.08f, x, 0, z1 - 0.06f, frame);
            }
            b.Box(x1 - x0 + 0.3f, 0.05f, z1 - z0 + 0.3f, (x0 + x1) / 2, 2.42f, (z0 + z1) / 2, "#c7d8e0", K(rx: 0.1f, gloss: 0.8f, surface: Surface.Glass));
            b.Box(x1 - x0 + 0.3f, 0.12f, 0.08f, (x0 + x1) / 2, 2.32f, z0 - 0.05f, frame);
            // Sheffield stands (an upturned U of tube) across the shelter, a bike either side of most
            var rb = new System.Random(5);
            string[] frames = { "#c8262c", "#2554e8", "#1f2328", "#2f7a3f", "#c9cdd0", "#e2b23a" };
            int bike = 0;
            for (float x = x0 + 0.6f; x < x1 - 0.3f; x += 1.0f)
            {
                b.Box(0.05f, 0.8f, 0.05f, x, 0.4f, z0 + 0.6f, "#9aa1aa");
                b.Box(0.05f, 0.8f, 0.05f, x, 0.4f, z1 - 0.4f, "#9aa1aa");
                b.Box(0.05f, 0.05f, z1 - z0 - 1.0f, x, 0.8f, (z0 + z1) / 2 + 0.1f, "#9aa1aa");
                foreach (int sd in new[] { -1, 1 })
                {
                    if (rb.NextDouble() < 0.35) continue;
                    Bike(b, x + sd * 0.17f, (z0 + z1) / 2 + 0.1f, frames[bike++ % frames.Length], detail);
                }
            }
            contact.AroundBox((x0 + x1) / 2, (z0 + z1) / 2, x1 - x0, z1 - z0, 0.5f, 0.2f, CY);
        }

        /// <summary>A bicycle standing along z at (x, z): two wheels, the frame's triangle, seat and bars.</summary>
        static void Bike(GeoBuilder b, float x, float z, string colour, int detail)
        {
            const float R = 0.34f;
            int seg = detail >= 2 ? 14 : 10;
            foreach (float dz in new[] { -0.52f, 0.52f })
            {
                b.Cyl(R, R, 0.04f, seg, x, R, z + dz, "#1f2328", K(rz: Mathf.PI / 2));
                if (detail >= 1) b.Cyl(R - 0.05f, R - 0.05f, 0.045f, seg, x, R, z + dz, "#9aa1aa", K(rz: Mathf.PI / 2, gloss: 0.6f));
            }
            // the frame: the down tube, the top tube, the seat stays and the fork
            b.Box(0.035f, 0.035f, 0.62f, x, 0.6f, z - 0.05f, colour, K(rx: 0.55f));
            b.Box(0.035f, 0.035f, 0.55f, x, 0.78f, z - 0.03f, colour, K(rx: -0.1f));
            b.Box(0.035f, 0.035f, 0.5f, x, 0.55f, z + 0.32f, colour, K(rx: -0.75f));
            b.Box(0.035f, 0.55f, 0.035f, x, 0.62f, z - 0.48f, "#5d6670", K(rx: -0.25f));
            b.Box(0.1f, 0.04f, 0.22f, x, 0.93f, z + 0.25f, "#1f2328");
            b.Box(0.5f, 0.03f, 0.03f, x, 0.95f, z - 0.52f, "#5d6670");
        }

        // -------------------------------------------------------------------------------------------------------------
        // Flags, cameras, the grit bin and the bus stops

        /// <summary>Three flagpoles by the site sign: tapered white poles on a base, a gilt ball on top; the flags are their own mesh (UpdateFlags).</summary>
        void Flagpoles(GeoBuilder b, ContactShadows contact, int detail, float CY)
        {
            foreach (float x in FLAG_XS)
            {
                b.Cyl(0.16f, 0.2f, 0.3f, 10, x, 0.15f, FLAG_Z, "#b9b6ae", K(surface: Surface.Concrete));
                b.Cyl(0.045f, 0.075f, FLAG_POLE, Seg(10, detail), x, 0.3f + FLAG_POLE / 2, FLAG_Z, "#f1f3f5", K(gloss: 0.5f));
                b.Sphere(0.07f, x, 0.3f + FLAG_POLE + 0.05f, FLAG_Z, "#d4b25a", 8, 6, K(gloss: 0.7f));
                contact.Disc(x, FLAG_Z, 0.5f, 0.24f, CY, 8);
            }
        }

        /// <summary>CCTV on 6 m poles at the fence's corners (a camera on an arm, looking along the fence and into the yard) and the number-plate camera on the island at the gate.</summary>
        void Cameras(GeoBuilder b, ContactShadows contact, SiteLayout L, int detail, float CY)
        {
            float sx0 = (float)L.site.x0, sx1 = (float)L.site.x1, sz0 = (float)L.site.z0, sz1 = (float)L.site.z1;
            var corners = new (float x, float z, float look)[]
            {
                (sx0 + 0.6f, sz0 + 0.6f, Mathf.PI * 0.25f),
                (sx1 - 0.6f, sz0 + 0.6f, Mathf.PI * 0.75f),
                (sx0 + 0.6f, sz1 - 0.6f, -Mathf.PI * 0.25f),
                (sx1 - 0.6f, sz1 - 0.6f, -Mathf.PI * 0.75f),
            };
            foreach (var (x, z, look) in corners)
            {
                b.Cyl(0.06f, 0.09f, 6.0f, Seg(8, detail), x, 3.0f, z, "#7b858f");
                float ax = x + Mathf.Cos(look) * 0.45f, az = z + Mathf.Sin(look) * 0.45f;
                b.Box(0.9f, 0.05f, 0.05f, (x + ax) / 2, 5.85f, (z + az) / 2, "#7b858f", K(ry: -look));
                CctvCamera(b, ax, 5.72f, az, look);
                // and a second one on the pole looking the other way along the fence
                CctvCamera(b, x - Mathf.Cos(look) * 0.12f, 5.4f, z - Mathf.Sin(look) * 0.12f, look + Mathf.PI * 0.5f);
                contact.Disc(x, z, 0.5f, 0.24f, CY, 8);
            }
            // the gate's number-plate camera on the island, reading the trucks coming in and going out
            float gx = (float)LANES.spine.x, gz = (float)LANES.gateZ + 3.4f;
            b.Cyl(0.05f, 0.06f, 2.9f, 8, gx, 1.6f, gz, "#7b858f");
            CctvCamera(b, gx, 3.0f, gz + 0.12f, Mathf.PI / 2);
            CctvCamera(b, gx, 3.0f, gz - 0.12f, -Mathf.PI / 2);
            b.Box(0.22f, 0.3f, 0.12f, gx, 2.2f, gz, "#3a3f45");
        }

        /// <summary>A box camera in its weather housing with a sun visor, looking along `look` (plan radians) and a little down.</summary>
        static void CctvCamera(GeoBuilder b, float x, float y, float z, float look)
        {
            b.Box(0.42f, 0.15f, 0.15f, x, y, z, "#eef0f2", K(ry: -look, rz: -0.25f, gloss: 0.5f));
            b.Box(0.48f, 0.02f, 0.19f, x, y + 0.09f, z, "#eef0f2", K(ry: -look, rz: -0.25f));
            b.Box(0.02f, 0.1f, 0.1f, x + Mathf.Cos(look) * 0.22f, y - 0.05f, z + Mathf.Sin(look) * 0.22f, "#1f2328", K(ry: -look, gloss: 0.9f));
        }

        /// <summary>
        /// The public road's street lights, as a British estate road has them: 8 m galvanised columns along the far
        /// side's verge every 36 m (between its trees), each with a slim LED lantern on a short bracket over the
        /// carriageway, glowing after dark; and their pools of light on the road (returned, for LightPools).
        /// </summary>
        List<PoolSpot> StreetLights(GeoBuilder b, ContactShadows contact, int detail)
        {
            var pools = new List<PoolSpot>();
            var road = LANES.road;
            float kerb = (float)(road.z + road.half), z = kerb + 2.4f + 0.45f;
            for (float x = -263.5f; x <= 265; x += 36)
            {
                b.Cyl(0.075f, 0.11f, 8.0f, Seg(8, detail), x, 4.0f, z, "#a9afb5", K(gloss: 0.3f, surface: Surface.Metal));
                b.Cyl(0.14f, 0.16f, 0.5f, Seg(8, detail), x, 0.25f, z, "#9ba1a7", K(surface: Surface.Metal));
                // the bracket reaching out over the road, and the lantern at its end
                b.Box(0.07f, 0.07f, 1.5f, x, 7.95f, z - 0.75f, "#a9afb5", K(rx: -0.12f));
                b.Box(0.32f, 0.12f, 0.7f, x, 7.88f, z - 1.55f, "#5d6670", K(ao: 0.9f));
                b.Box(0.26f, 0.02f, 0.6f, x, 7.81f, z - 1.55f, "#f4eee2", K(glow: 1));
                pools.Add(new PoolSpot(x, z - 3.6f, 8.5f));
                contact.Disc(x, z, 0.5f, 0.22f, 0.046f, 8);
            }
            return pools;
        }

        static void GritBin(GeoBuilder b, float x, float z)
        {
            b.Block(0.9f, 0.62f, 0.62f, x, 0, z, "#e2b23a", K(ao: 0.8f, surface: Surface.Plastic));
            b.Box(0.96f, 0.1f, 0.68f, x, 0.66f, z, "#d29f22", K(rx: 0.06f, surface: Surface.Plastic));
        }

        /// <summary>The bus stops: a shelter on the verge behind the pavement (back and end panels, a bench, a timetable case), and the yellow box marked on the road in front of it.</summary>
        void BusStops(GeoBuilder b, int detail)
        {
            var road = LANES.road;
            foreach (var (x, side) in BUS_STOPS)
            {
                // the kerb and the pavement's outer edge on this side
                float kerb = (float)(road.z + side * road.half);
                float back = kerb + side * 2.4f;
                float sz = back + side * 0.75f;
                const float w = 3.2f, h = 2.4f;
                const string frame = "#3a4552", clear = "#c7d8e0";
                foreach (int sx in new[] { -1, 1 })
                    foreach (int s2 in new[] { -1, 1 }) b.Block(0.07f, h, 0.07f, x + sx * (w / 2 - 0.05f), 0, sz + s2 * 0.6f, frame);
                b.Box(w + 0.2f, 0.06f, 1.5f, x, h + 0.02f, sz, frame, K(ao: 0.9f));
                b.Box(w - 0.1f, h - 0.5f, 0.03f, x, 0.35f + (h - 0.5f) / 2, sz + side * 0.62f, clear, K(gloss: 0.85f, surface: Surface.Glass));
                b.Box(0.03f, h - 0.5f, 1.1f, x - w / 2 + 0.02f, 0.35f + (h - 0.5f) / 2, sz, clear, K(gloss: 0.85f, surface: Surface.Glass));
                b.Box(1.4f, 0.05f, 0.3f, x + 0.4f, 0.6f, sz + side * 0.42f, "#5d6670");
                b.Box(0.7f, 1.0f, 0.06f, x + w / 2 - 0.45f, 1.3f, sz + side * 0.58f, "#f4f6fa", K(glow: 0.4f));
                // the paving under it, joining the pavement
                b.Flat(w + 0.4f, 1.6f, x, 0.032f, sz, "#c7c8c4");
                // the bus stop box on the road: a yellow outline along the kerb with BUS STOP written in it (the words: BusStopFlag)
                float z0 = kerb - side * 0.15f, z1 = kerb - side * 2.9f;
                g_line(b, x - 8, z0, x + 8, z0);
                g_line(b, x - 8, z1, x + 8, z1);
                g_line(b, x - 8, z0, x - 10, z1);
                g_line(b, x + 8, z0, x + 10, z1);
            }
            void g_line(GeoBuilder g, float ax, float az, float bx, float bz) => g.Line(ax, az, bx, bz, 0.2f, 0.038f, "#e2b23a");
        }

        /// <summary>A bus stop's flag on its pole at the kerb (a white plate with the bus roundel, facing along the road both ways) and BUS STOP on the road.</summary>
        void BusStopFlag(Transform parent, float x, int side)
        {
            var road = LANES.road;
            float kerb = (float)(road.z + side * road.half);
            // at the stop's front end, where the bus's front stops (its doors then by the shelter)
            float px = x + BUS_FLAG_AHEAD * side, pz = kerb + side * 0.35f;
            var g = new GeoBuilder();
            g.Cyl(0.04f, 0.045f, 2.9f, 8, px, 1.45f, pz, "#9aa1aa");
            g.Box(0.03f, 0.5f, 0.42f, px, 2.6f, pz, "#b7bdc5");
            OwnedChild(parent, "bus stop pole", g.Build("bus stop pole"), VertexMaterial());
            foreach (float yaw in new[] { Mathf.PI / 2, -Mathf.PI / 2 })
            {
                var sign = SignRoot(parent, "Bus stop flag", W(px + (yaw > 0 ? 0.02f : -0.02f), 2.6, pz), Facing(yaw));
                OwnedChild(sign, "plate", FlatMesh("bus flag", new List<(Vector2[], string)> { (RoundRect(0.42f, 0.5f, 0.03f), "#ffffff") }, -0.005f, 0.25f), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var circle = new Vector2[20];
                for (int i = 0; i < circle.Length; i++) circle[i] = new Vector2(Mathf.Cos(i * Mathf.PI * 2 / circle.Length) * 0.13f, 0.08f + Mathf.Sin(i * Mathf.PI * 2 / circle.Length) * 0.13f);
                OwnedChild(sign, "roundel", FlatMesh("bus roundel", new List<(Vector2[], string)> { (circle, "#d32424") }, -0.008f, 0.25f), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var t = WorldText(sign, "BUS", 0.07f, "#ffffff", new Vector3(0, 0.08f, -0.011f), Quaternion.identity, 1, true);
                t.GetComponent<TextMesh>().anchor = TextAnchor.MiddleCenter;
                var t2 = WorldText(sign, "STOP", 0.07f, "#16244f", new Vector3(0, -0.15f, -0.011f), Quaternion.identity, 1, true);
                t2.GetComponent<TextMesh>().anchor = TextAnchor.MiddleCenter;
            }
            // BUS STOP on the road, read by drivers coming towards it
            float lz = kerb - side * 1.5f;
            var words = WorldText(parent, "BUS STOP", 0.75f, "#e2b23a", W(x + side * 2.5f, 0.04, lz), Quaternion.Euler(90, side < 0 ? -90 : 90, 0), 0.92f);
            words.GetComponent<TextMesh>().anchor = TextAnchor.MiddleCenter;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The flags in the wind

        void BuildFlags()
        {
            int per = (FLAG_NX + 1) * (FLAG_NY + 1);
            int n = FLAG_XS.Length;
            flagVerts = new Vector3[n * per * 2];
            flagCols = new Color[flagVerts.Length];
            var tris = new List<int>();
            var uv = new Vector2[flagVerts.Length];
            // each flag's design in its vertex colours: a navy company flag with a blue band, a white one with a navy band, the
            // site's green; both faces, so the flag reads from either side
            string[][] designs = { new[] { "#16244f", "#2554e8", "#16244f" }, new[] { "#f4f6fa", "#16244f", "#f4f6fa" }, new[] { "#1f8a4c", "#f4f6fa", "#1f8a4c" } };
            for (int f = 0; f < n; f++)
                for (int face = 0; face < 2; face++)
                {
                    int o = (f * 2 + face) * per;
                    for (int j = 0; j <= FLAG_NY; j++)
                        for (int i = 0; i <= FLAG_NX; i++)
                        {
                            float v = (float)j / FLAG_NY;
                            int band = v < 0.36f ? 0 : v < 0.64f ? 1 : 2;
                            var c = Palette.Hex(designs[f][band]).linear;
                            c.a = 1;
                            flagCols[o + j * (FLAG_NX + 1) + i] = c;
                            uv[o + j * (FLAG_NX + 1) + i] = new Vector2((int)Surface.Fabric, 0.5f);
                        }
                    for (int j = 0; j < FLAG_NY; j++)
                        for (int i = 0; i < FLAG_NX; i++)
                        {
                            int a = o + j * (FLAG_NX + 1) + i, bb = a + 1, c = a + FLAG_NX + 1, d = c + 1;
                            if (face == 0) tris.AddRange(new[] { a, c, bb, bb, c, d });
                            else tris.AddRange(new[] { a, bb, c, bb, d, c });
                        }
                }
            flagMesh = new Mesh { name = "flags" };
            flagMesh.MarkDynamic();
            flagMesh.vertices = flagVerts;
            flagMesh.colors = flagCols;
            flagMesh.uv = uv;
            flagMesh.SetTriangles(tris, 0);
            flagTime = 0;
            UpdateFlags(0, 0, true);
            var t = OwnedChild(kitRoot, "flags", flagMesh, VertexMaterial());
            t.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        }

        /// <summary>
        /// The flags' cloth this frame: each streams from its pole downwind, a wave running along it whose height grows to the
        /// fly end, sagging as the wind drops (hanging down the pole in a calm). `wind` is the breeze's strength (0..1), its
        /// direction from the weather's drift.
        /// </summary>
        void UpdateFlags(float dt, float strength, bool force = false)
        {
            if (flagMesh == null) return;
            if (dt <= 0 && !force) return;
            flagTime += dt;
            int per = (FLAG_NX + 1) * (FLAG_NY + 1);
            // the wind blows roughly from the south-west (the British prevailing wind), swinging with the weather's drift
            float dir = Mathf.PI * 0.12f + Mathf.Clamp(wind, -4, 4) * 0.05f;
            float dx = Mathf.Cos(dir), dz = -Mathf.Sin(dir);
            float lift = Mathf.Clamp01(strength);
            for (int f = 0; f < FLAG_XS.Length; f++)
            {
                float px = FLAG_XS[f], top = 0.3f + FLAG_POLE - 0.12f;
                for (int j = 0; j <= FLAG_NY; j++)
                    for (int i = 0; i <= FLAG_NX; i++)
                    {
                        float u = (float)i / FLAG_NX, v = (float)j / FLAG_NY;
                        float along = u * FLAG_W;
                        // streaming out (lift 1) or hanging down the pole (lift 0)
                        float droop = (1 - lift) * along * 0.9f;
                        float wave = Mathf.Sin(flagTime * (4.5f + 3 * lift) - u * 7.5f + f * 1.7f) * (0.05f + 0.16f * u) * (0.3f + lift);
                        float flutter = Mathf.Sin(flagTime * 11f - u * 13f + v * 3 + f) * 0.03f * u * lift;
                        float out_ = along * (0.35f + 0.65f * lift) - Mathf.Abs(wave) * 0.3f;
                        float y = top - v * FLAG_H - droop;
                        // across the wind: the wave, sideways to the way it streams
                        float sx = -dz * (wave + flutter), sz = dx * (wave + flutter);
                        var p = W(px + dx * out_ + sx, y, FLAG_Z + dz * out_ + sz);
                        flagVerts[(f * 2) * per + j * (FLAG_NX + 1) + i] = p;
                        flagVerts[(f * 2 + 1) * per + j * (FLAG_NX + 1) + i] = p;
                    }
            }
            flagMesh.vertices = flagVerts;
            flagMesh.RecalculateNormals();
            flagMesh.RecalculateBounds();
        }

        // -------------------------------------------------------------------------------------------------------------
        // Each frame: the flags, and someone on a break at the smoking shelter

        void SyncKit(GameState s, bool paused)
        {
            if (kitRoot == null) return;
            bool calm = GameSettings.Calm;
            float dt = paused || calm ? 0 : Mathf.Min(0.1f, Time.unscaledDeltaTime);
            // a fresh breeze most days, more in rain and snow, a lull now and then
            float gust = 0.55f + 0.25f * Mathf.Sin((float)s.time * 0.013f) + 0.15f * Mathf.Sin((float)s.time * 0.051f + 1.3f);
            float strength = Mathf.Clamp01(gust + 0.35f * Mathf.Max(look.rain, look.snow));
            if (calm) strength = 0.55f;
            UpdateFlags(dt, strength, calm && flagTime == 0);
            SyncSmoker(s);
        }

        /// <summary>
        /// Someone from the floor on a break at the smoking shelter, in their vest, now and then (a few minutes in every
        /// three-quarters of an hour or so while the warehouse is working), raising their hand to their mouth.
        /// </summary>
        void SyncSmoker(GameState s)
        {
            double hour = Format.HourOf(s.time);
            bool working = false;
            foreach (var m in s.staff.ValuesInPlace)
                if (m.status == StaffStatus.working) { working = true; break; }
            // a break of three minutes in every 17 (sim minutes: about half an hour on the game's clock in every three)
            double minute = s.time / 60.0;
            bool on = working && hour >= 6 && hour < 23.5 && (minute % 17.0) < 3.0;
            if (!on)
            {
                if (smoker != null && smoker.root != null && smoker.root.gameObject.activeSelf) smoker.root.gameObject.SetActive(false);
                return;
            }
            if (smoker == null || smoker.root == null)
                smoker = BuildPerson(kitRoot, "Smoker", "smoker", GameSettings.VestColor(StaffRole.checker), SKIN_TONES[(s.seed >> 3 & 0x7fffffff) % SKIN_TONES.Length], HAIR_COLORS[(s.seed >> 5 & 0x7fffffff) % HAIR_COLORS.Length], false, 0, 1.0f, false);
            if (!smoker.root.gameObject.activeSelf) smoker.root.gameObject.SetActive(true);
            // standing just inside the open front, half turned to the yard
            float c = Mathf.Cos(smokerFace), sn = Mathf.Sin(smokerFace);
            smoker.root.localPosition = W(smokerAt.x + c * 0.35f, 0.1, smokerAt.y + sn * 0.35f);
            float sway = GameSettings.Calm ? 0 : Mathf.Sin((float)s.time * 0.09f) * 0.4f;
            smoker.root.localRotation = Quaternion.Euler(0, (smokerFace + sway) * Mathf.Rad2Deg, 0);
            Pose(smoker, false, false, false, false, false, null, 0, 0);
            Hold(smoker.bones[(int)B.scanner], ref smoker.scanner, false);
            Hold(smoker.bones[(int)B.tablet], ref smoker.tablet, false);
            Hold(smoker.bones[(int)B.label], ref smoker.label, false);
            // a draw every 20 s or so: the hand up to the mouth for a few seconds, then down to the side
            float cycle = (float)(s.time % 20.0);
            float up = GameSettings.Calm ? 0.5f : Mathf.Clamp01(Mathf.Min(cycle, 5 - cycle) * 2);
            smoker.bones[(int)B.upperArmR].localRotation = Swing(0.35f + 0.85f * up) * Quaternion.Euler(-12 * up, 0, 0);
            smoker.bones[(int)B.forearmR].localRotation = Swing(0.9f + 1.35f * up);
            smoker.bones[(int)B.upperArmL].localRotation = Swing(0.25f);
            smoker.bones[(int)B.forearmL].localRotation = Swing(1.2f);
            smoker.bones[(int)B.head].localRotation = Quaternion.Euler(0, sway * 25, 0) * Swing(-0.1f * up);
        }
    }
}
