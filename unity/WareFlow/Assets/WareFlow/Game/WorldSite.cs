using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using static WareFlow.Game.P;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The static scenery round the warehouse (the original `render/layers/staticWorld.ts`): open ground, the public road
    /// with its pavements and paint, the yard's asphalt and darker lanes, the concrete apron, footpaths, the staging
    /// stalls' lines, the fence, the gatehouse and the barrier posts, the site sign, containers or drop trailers, pallets
    /// outside, kerbs and hedges, light poles, trees and the town's blocks round it; the river, the harbour or the
    /// interstate beyond the north fence (WorldScenery).
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>The original's seeded generator (a linear congruential one, in doubles as JavaScript runs it).</summary>
        static Func<double> Rng(double seed)
        {
            double s = seed;
            return () =>
            {
                s = (s * 1664525 + 1013904223) % 4294967296;
                return s / 4294967296;
            };
        }

        void BuildSite(SiteLayout L, GameState s)
        {
            var scenery = Sites.SiteDef(s.siteId).scenery;
            bool hub = L.hub;
            var SITE = L.site;
            var B = L.building;
            float sx0 = F(SITE.x0), sx1 = F(SITE.x1), sz0 = F(SITE.z0), sz1 = F(SITE.z1);
            var road = LANES.road;
            float gx0 = F(GATE_OPENING.x0), gx1 = F(GATE_OPENING.x1);
            float spineX = F(LANES.spine.x);

            // --- ground and paving (receive shadows only)
            // open ground, lawns, the road and the asphalt of the yard carry a fine grain; the dock apron and the
            // pavements are concrete slabs; paint goes on top untextured
            var land = new GeoBuilder();
            var pave = new GeoBuilder();
            var g = new GeoBuilder();
            land.Flat(900, 900, 0, 0, 0, ground);
            land.Flat(sx1 - sx0, sz1 - sz0, (sx0 + sx1) / 2, 0.01f, (sz0 + sz1) / 2, sitePaving);
            land.Flat(sx1 - sx0, 3, (sx0 + sx1) / 2, 0.015f, sz0 + 1.5f, grass);
            land.Flat(3, sz1 - sz0, sx0 + 1.5f, 0.015f, (sz0 + sz1) / 2, grass);
            land.Flat(gx0 - sx0, 3.2f, (sx0 + gx0) / 2, 0.015f, sz1 - 1.6f, grass);
            foreach (var (la, lb) in new[] { (33.1f, 35.3f), (38.0f, 45.0f) }) land.Flat(lb - la, 1.2f, (la + lb) / 2, 0.018f, 22.5f + 0.6f, grass);
            float rlen = F(road.x1 - road.x0) + 200, rz = F(road.z), rh = F(road.half);
            land.Flat(rlen, rh * 2, 0, 0.02f, rz, P.road);
            pave.Flat(rlen, 2.4f, 0, 0.03f, rz - rh - 1.2f, sidewalk);
            pave.Flat(rlen, 2.4f, 0, 0.03f, rz + rh + 1.2f, sidewalk);
            land.Flat(rlen, 2.6f, 0, 0.02f, rz + rh + 3.7f, grass);
            float reach = F(road.x1) + 100, lane0 = spineX - 4.5f, lane1 = spineX + 4.5f;
            land.Flat(lane0 + reach, 1.0f, (lane0 - reach) / 2, 0.02f, sz1 + 0.7f, grass);
            land.Flat(reach - lane1, 1.0f, (lane1 + reach) / 2, 0.02f, sz1 + 0.7f, grass);
            float rx0 = F(road.x0), rx1 = F(road.x1);
            g.Dashed(rx0 - 100, rz, rx1 + 100, rz, 0.22f, 0.035f, laneWhite, 4, 4);
            g.Line(rx0 - 100, rz - rh + 0.35f, rx1 + 100, rz - rh + 0.35f, 0.16f, 0.035f, laneWhite);
            g.Line(rx0 - 100, rz + rh - 0.35f, rx1 + 100, rz + rh - 0.35f, 0.16f, 0.035f, laneWhite);
            for (int i = 0; i < 8; i++) g.Flat(0.7f, 2.2f, spineX - 4.2f + i * 1.2f, 0.04f, rz - rh - 1.2f, laneWhite);
            void Lane(float ax, float az, float bx, float bz) => land.Flat(bx - ax, bz - az, (ax + bx) / 2, 0.02f, (az + bz) / 2, apron);
            var dk = LANES.dock;
            var ai = LANES.aisle;
            float dz = F(dk.z), dh = F(dk.half), az0 = F(ai.z), ah = F(ai.half), cx = F(LANES.connector.x);
            Lane(F(dk.x0) - 4.5f, dz - dh, F(dk.x1) + 4.5f, dz + dh);
            Lane(F(ai.x0) - 4.5f, az0 - ah, F(ai.x1) + 4.5f, az0 + ah);
            Lane(spineX - 4.5f, dz - dh, spineX + 4.5f, sz1 + 3.5f);
            Lane(cx - 4.5f, dz - dh, cx + 4.5f, az0 + ah);
            pave.Flat(F(B.x1 - B.x0), F(APRON.z1 - APRON.z0) + 0.3f, F(B.x0 + B.x1) / 2, 0.02f, F(APRON.z0 + APRON.z1 + 0.3) / 2, dockApron);
            if (hub)
            {
                var nl = HUB.northLane;
                float nz = F(nl.z), nh = F(nl.half);
                Lane(F(nl.x0) - 4.5f, nz - nh, F(nl.x1) + 4.5f, nz + nh);
                Lane(cx - 4.5f, nz - nh, cx + 4.5f, dz - dh);
                pave.Flat(F(B.x1 - B.x0), F(HUB.northApronZ0 - HUB.northApronZ1) + 0.3f, F(B.x0 + B.x1) / 2, 0.02f, F(HUB.northApronZ0 + HUB.northApronZ1 - 0.3) / 2, dockApron);
                g.Dashed(F(nl.x0), nz, F(nl.x1) - 5, nz, 0.18f, 0.03f, laneWhite, 2.4f, 2.2f);
                g.Dashed(cx, nz + 5, cx, dz - 5, 0.18f, 0.03f, laneWhite, 2.4f, 2.2f);
            }
            g.Dashed(F(dk.x0), dz, F(dk.x1) - 5, dz, 0.18f, 0.03f, laneWhite, 2.4f, 2.2f);
            g.Dashed(F(ai.x0), az0, F(ai.x1) - 5, az0, 0.18f, 0.03f, laneWhite, 2.4f, 2.2f);
            g.Dashed(spineX, dz + 5, spineX, az0 - 5, 0.18f, 0.03f, laneWhite, 2.4f, 2.2f);
            g.Dashed(spineX, az0 + 5, spineX, sz1 + 1, 0.18f, 0.03f, laneWhite, 2.4f, 2.2f);
            g.Dashed(cx, dz + 5, cx, az0 - 5, 0.18f, 0.03f, laneWhite, 2.4f, 2.2f);
            float gateZ = F(LANES.gateZ);
            g.Line(spineX + 0.3f, gateZ + 0.5f, spineX + 4.3f, gateZ + 0.5f, 0.4f, 0.035f, laneWhite);
            g.Line(spineX - 4.3f, gateZ - 0.5f, spineX - 0.3f, gateZ - 0.5f, 0.4f, 0.035f, laneWhite);
            // staff footpaths: car park → personnel door, and to the gate booth
            void Path(float ax, float az, float bx, float bz)
            {
                bool horiz = Mathf.Abs(az - bz) < 1e-3f;
                float len = (horiz ? Mathf.Abs(bx - ax) : Mathf.Abs(bz - az)) + 1.4f;
                pave.Flat(horiz ? len : 1.4f, horiz ? 1.4f : len, (ax + bx) / 2, 0.025f, (az + bz) / 2, footpath);
                foreach (float o in new[] { -0.7f, 0.7f })
                    if (horiz) g.Line(ax, az + o, bx, bz + o, 0.08f, 0.03f, laneWhite);
                    else g.Line(ax + o, az, bx + o, bz, 0.08f, 0.03f, laneWhite);
            }
            float px = F(Walkways.FootpathX(L));
            Path(33.0f, 27.4f, px, 27.4f);
            Path(px, 27.4f, px, -16.6f);
            Path(px, -16.6f, F(B.x1) + 0.6f, -16.6f);
            Path(33.0f, 27.4f, 33.0f, gateZ - 4.4f);
            Path(34.0f, gateZ - 4.4f, px, gateZ - 4.4f);
            Path(px, -3.75f, 33.6f, -3.75f);
            Path(31.0f, gateZ - 3.0f, 31.0f, gateZ + 2.6f);
            foreach (double x in STALL_XS) g.Outline(F(x) - 1.85f, F(STALL_Z.north), F(x) + 1.85f, F(STALL_Z.south), 0.14f, 0.035f, stallLine);
            var groundMesh = OwnedChild(staticRoot, "ground", land.Build("ground"), GroundMaterial());
            groundMesh.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            OwnedChild(staticRoot, "paving", pave.Build("paving"), PavingMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var paintMesh = OwnedChild(staticRoot, "paint", g.Build("paint"), VertexMaterial());
            paintMesh.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // --- fence
            var f = new GeoBuilder();
            var fm = new GeoBuilder();
            const float fenceH = 2.1f;
            void PostsAlong(float ax, float az, float bx, float bz)
            {
                float len = Mathf.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                int n = Mathf.Max(1, Mathf.RoundToInt(len / 3));
                for (int i = 0; i <= n; i++)
                {
                    float t = (float)i / n;
                    f.Block(0.1f, fenceH, 0.1f, ax + (bx - ax) * t, 0, az + (bz - az) * t, fencePost);
                }
                bool horiz = Mathf.Abs(bz - az) < 1e-3f;
                foreach (float y in new[] { 0.25f, fenceH - 0.05f }) f.Box(horiz ? len : 0.06f, 0.06f, horiz ? 0.06f : len, (ax + bx) / 2, y, (az + bz) / 2, fencePost);
                // the mesh between the rails: a pale panel, mostly see-through (the original's plane at 0.32 opacity, seen
                // from both sides: a box of no thickness, whose face towards the camera is the one drawn)
                fm.Box(horiz ? len : 0, fenceH - 0.3f, horiz ? 0 : len, (ax + bx) / 2, fenceH / 2 + 0.05f, (az + bz) / 2, fenceMesh);
            }
            PostsAlong(sx0, sz0, sx1, sz0);
            PostsAlong(sx0, sz0, sx0, sz1);
            PostsAlong(sx1, sz0, sx1, sz1);
            PostsAlong(sx0, sz1, gx0, sz1);
            PostsAlong(gx1, sz1, sx1, sz1);
            OwnedChild(staticRoot, "fence", f.Build("fence"), SteelMaterial());
            // (as the original's, the mesh casts no shadow)
            OwnedChild(staticRoot, "fence mesh", fm.Build("fence mesh"), FenceMeshMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // --- buildings and props
            var b = new GeoBuilder();
            var lit = new GeoBuilder();
            // after dark: pools of lamplight under the yard's lamps and at the gatehouse
            var pools = new List<PoolSpot>();
            // contact shadows round the warehouse, the gatehouse and what stands in the yard
            var contact = new ContactShadows();
            const float CY = 0.045f;
            {
                float T = (float)BUILDING.wall;
                contact.Around((float)BUILDING.x0 - T / 2, (float)BUILDING.z0 - T / 2, (float)BUILDING.x1 + T / 2, (float)BUILDING.z1 + T / 2, 2.6f, 0.3f, CY);
            }
            float hx = spineX + 8, hz = gateZ;
            pools.Add(new PoolSpot(hx - 2.5f, hz + 1.5f, 5.5f));
            b.Block(4, 0.25f, 5, hx, 0, hz, curb);
            b.RBox(3.2f, 2.7f, 4, 0.12f, hx, 1.6f, hz, office, Opt(ao: 0.82f));
            b.Box(3.5f, 0.25f, 4.4f, hx, 3.05f, hz, wallBlue);
            lit.Box(0.06f, 1.0f, 2.6f, hx - 1.62f, 2.0f, hz, window);
            lit.Box(2.2f, 1.0f, 0.06f, hx, 2.0f, hz + 2.02f, window);
            b.Box(0.06f, 0.08f, 1.2f, hx - 1.63f, 1.42f, hz, "#9aa5b7");
            // its sign facing the road, over the window drivers pull up to
            WallSign(staticRoot, "Gatehouse", "All drivers report here", 2.0f, 0.44f, W(hx, 2.69f, hz + 2.07f), Facing(0));
            contact.AroundBox(hx, hz, 4, 5, 1.3f, 0.24f, CY);
            b.Block(0.9f, 0.18f, 9, spineX, 0, hz, curb);
            foreach (float zz in new[] { hz - 4, hz + 4 }) b.Block(0.22f, 0.9f, 0.22f, spineX, 0.18f, zz, laneYellow);
            b.Block(0.5f, 1.1f, 0.5f, spineX + 5.0f, 0, hz + 0.3f, "#e9edf5");
            b.Block(0.5f, 1.1f, 0.5f, spineX - 5.0f, 0, hz - 0.3f, "#e9edf5");
            b.Block(0.2f, 2.4f, 0.2f, gx0 - 3.6f, 0, sz1 + 1.2f, fencePost);
            b.Block(0.2f, 2.4f, 0.2f, gx0 - 0.6f, 0, sz1 + 1.2f, fencePost);
            b.Box(3.6f, 1.2f, 0.18f, gx0 - 2.1f, 2.3f, sz1 + 1.2f, wallBlue);
            // the site sign by the entrance: the company's name and the site's, on the road side and the yard side
            foreach (int side in new[] { 1, -1 })
                WallSign(staticRoot, "WareFlow", Sites.SiteDef(s.siteId).name, 3.36f, 0.84f, W(gx0 - 2.1f, 2.3f, sz1 + 1.2f + side * 0.12f), Facing(side < 0 ? Mathf.PI : 0));
            void Container(float x, float z, float y, string color, float rotY = 0)
            {
                b.Block(6.1f, 2.6f, 2.44f, x, y, z, color, Opt(ao: 0.82f, ry: rotY));
                if (y == 0) contact.AroundBox(x, z, 6.1f, 2.44f, 1.2f, 0.26f, CY, rotY != 0);
                for (int k = -2; k <= 2; k++)
                {
                    float off = k * 1.15f;
                    b.Box(0.08f, 2.4f, 2.48f, x + Mathf.Cos(rotY) * off, y + 1.3f, z - Mathf.Sin(rotY) * off, Shade(color, 0.82), Opt(ry: rotY, ao: 0.9f));
                }
            }
            void DropTrailer(float tx, float tz, bool red)
            {
                b.Block(12.5f, 3.0f, 2.5f, tx, 1.1f, tz, trailerWhite, Opt(ao: 0.86f));
                contact.AroundBox(tx, tz, 12.5f, 2.5f, 1.0f, 0.2f, CY);
                b.Box(12.6f, 0.35f, 2.55f, tx, 3.0f, tz, red ? hullRed : craneBlue);
                foreach (float x in new[] { tx - 4.6f, tx - 3.4f }) b.Cyl(0.5f, 0.5f, 2.6f, 10, x, 0.5f, tz, tyre, Opt(rx: Mathf.PI / 2));
                b.Block(0.15f, 1.1f, 0.15f, tx + 5.4f, 0, tz - 0.9f, "#8e98ab");
                b.Block(0.15f, 1.1f, 0.15f, tx + 5.4f, 0, tz + 0.9f, "#8e98ab");
            }
            if (hub)
            {
                float fz = sz0 + 3.6f;
                if (scenery == Scenery.harbour)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        Container(22 + k * 8, fz, 0, trailerWhite);
                        b.Box(0.9f, 1.4f, 0.5f, 22 + k * 8 + 3.3f, 1.3f, fz, "#5b7fd6");
                    }
                    Container(22, fz, 2.62f, trailerWhite);
                }
                else if (scenery == Scenery.interstate) for (int k = 0; k < 2; k++) DropTrailer(16 + k * 14, fz, k == 1);
                else
                {
                    Container(22, fz, 0, container1);
                    Container(22, fz, 2.62f, container3);
                    Container(30, fz, 0, container2);
                    Container(38, fz, 0, container1);
                }
                foreach (var (x, z) in new[] { (40.5f, -18f), (42f, -18f), (40.5f, -20f) })
                {
                    CargoModels.Pallet(b, x, 0, z);
                    CargoModels.LoadInto(b, LoadStyle.cartons, x, 0, z, carton);
                    contact.AroundBox(x, z, 1.2f, 1.0f, 0.6f, 0.26f, CY);
                }
                for (int k = 0; k < 5; k++) CargoModels.Pallet(b, 42, k * CargoModels.PALLET_TOP, -28);
                contact.AroundBox(42, -28, 1.2f, 1.0f, 0.6f, 0.26f, CY);
            }
            else
            {
                if (scenery == Scenery.harbour)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        Container(22 + (k % 2) * 8, -45 + (k / 2) * 2.7f, 0, trailerWhite);
                        b.Box(0.9f, 1.4f, 0.5f, 22 + (k % 2) * 8 + 3.3f, 1.3f, -45 + (k / 2) * 2.7f, "#5b7fd6");
                    }
                    Container(22, -45, 2.62f, trailerWhite);
                    foreach (float z in new[] { -46f, -42f }) b.Block(0.35f, 1.2f, 0.35f, 36, 0, z, "#9aa5b7");
                }
                else if (scenery == Scenery.interstate) for (int k = 0; k < 3; k++) DropTrailer(30, -46 + k * 3.4f, k == 1);
                else
                {
                    Container(22, -44, 0, container1);
                    Container(22, -41.3f, 0, container2);
                    Container(22, -44, 2.62f, container3);
                    Container(30, -46, 0, container2);
                    Container(30, -43.3f, 0, container1);
                    Container(38, -38, 0, container3, Mathf.PI / 2);
                }
                foreach (var (x, z) in new[] { (18.5f, -18f), (20f, -18f), (18.5f, -20f) })
                {
                    CargoModels.Pallet(b, x, 0, z);
                    CargoModels.LoadInto(b, LoadStyle.cartons, x, 0, z, carton);
                    contact.AroundBox(x, z, 1.2f, 1.0f, 0.6f, 0.26f, CY);
                }
                for (int k = 0; k < 5; k++) CargoModels.Pallet(b, 24, k * CargoModels.PALLET_TOP, -28);
                contact.AroundBox(24, -28, 1.2f, 1.0f, 0.6f, 0.26f, CY);
            }
            // landscaping round the edges: a kerb along each verge, a clipped hedge, the office's lawns
            {
                void Kerb(float ax, float az, float bx, float bz)
                {
                    bool horiz = Mathf.Abs(az - bz) < 1e-3f;
                    float len = horiz ? Mathf.Abs(bx - ax) : Mathf.Abs(bz - az);
                    b.Block(horiz ? len : 0.2f, 0.13f, horiz ? 0.2f : len, (ax + bx) / 2, 0, (az + bz) / 2, curb, Opt(top: 1.04f));
                }
                var rh2 = Rng(13);
                void Hedge(float ax, float az, float bx, float bz)
                {
                    float len = Mathf.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                    int n = Mathf.Max(1, Mathf.RoundToInt(len / 1.05f));
                    for (int i = 0; i <= n; i++)
                    {
                        float t = (float)i / n;
                        float k = (float)rh2();
                        float r = 0.5f + k * 0.14f;
                        b.Sphere(r, ax + (bx - ax) * t, r * 0.82f, az + (bz - az) * t, k < 0.4f ? hedge : k < 0.75f ? Shade(hedge, 1.08) : hedgeLight, 7, 5, Opt(ao: 0.62f));
                    }
                }
                float vx = sx0 + 3, vzN = sz0 + 3, vzS = sz1 - 3.2f, laneEdge = dz - dh, laneEnd = az0 + ah;
                Kerb(vx, vzN, sx1, vzN);
                Kerb(vx, vzN, vx, laneEdge - 0.2f);
                Kerb(vx, laneEnd + 0.2f, vx, vzS);
                Kerb(sx0, vzS, gx0, vzS);
                Hedge(sx0 + 2.2f, sz0 + 1.5f, sx1 - 2.2f, sz0 + 1.5f);
                Hedge(sx0 + 1.5f, sz0 + 3.4f, sx0 + 1.5f, laneEdge - 1.6f);
                Hedge(sx0 + 1.5f, laneEnd + 1.2f, sx0 + 1.5f, sz1 - 2.4f);
                Hedge(sx0 + 3.0f, sz1 - 1.5f, gx0 - 6.5f, sz1 - 1.5f);
                foreach (var (a, c) in new[] { (33.1f, 35.3f), (38.0f, 45.0f) }) Hedge(a + 0.5f, 22.5f + 0.55f, c - 0.5f, 22.5f + 0.55f);
            }
            // light poles, each on a plinth
            void Pole(float x, float z, int dir)
            {
                b.Cyl(0.2f, 0.24f, 0.3f, 8, x, 0.15f, z, "#9ba1a7");
                b.Cyl(0.09f, 0.12f, 7.5f, 8, x, 3.75f, z, "#a9afb5");
                b.Box(1.6f, 0.1f, 0.12f, x + dir * 0.7f, 7.45f, z, "#a9afb5");
                lit.Box(0.7f, 0.16f, 0.36f, x + dir * 1.4f, 7.38f, z, "#eef2f8");
                pools.Add(new PoolSpot(x + dir * 1.4f, z, 7.5f));
            }
            foreach (float x in new[] { -48f, -28f, -8f, 12f }) Pole(x, dz + dh + 0.8f, 1);
            foreach (float x in new[] { -48f, -24f, 0f }) Pole(x, az0 + ah + 0.8f, -1);
            Pole(spineX + 5.2f, 28, 1);
            if (hub) foreach (float x in new[] { -44f, -24f, -4f, 16f }) Pole(x, F(HUB.northLane.z - HUB.northLane.half) - 0.8f, 1);
            // trees: broadleaves with a crown of several lobes, and the odd conifer
            var rand = Rng(7);
            void Tree(float x, float z, float scale = 1)
            {
                double kind = rand();
                float sc = scale * (0.85f + (float)rand() * 0.35f);
                string col = rand() < 0.33 ? treeLight : rand() < 0.5 ? treeDark : tree;
                if (kind < 0.2)
                {
                    b.Cyl(0.1f * sc, 0.14f * sc, 1.0f * sc, 6, x, 0.5f * sc, z, trunk);
                    foreach (var (y, r) in new[] { (1.4f, 1.1f), (2.4f, 0.85f), (3.3f, 0.55f) }) b.Cone(r * sc, 1.3f * sc, 8, x, y * sc, z, treeDark);
                    return;
                }
                b.Cyl(0.12f * sc, 0.16f * sc, 1.7f * sc, 6, x, 0.85f * sc, z, trunk);
                b.Sphere(1.15f * sc, x, 2.55f * sc, z, col, 10, 8);
                b.Sphere(0.8f * sc, x + 0.55f * sc, 2.95f * sc, z - 0.35f * sc, Shade(col, 1.08), 9, 7);
                b.Sphere(0.75f * sc, x - 0.5f * sc, 2.75f * sc, z + 0.45f * sc, Shade(col, 0.94), 9, 7);
                if (kind > 0.7) b.Sphere(0.6f * sc, x + 0.1f * sc, 3.55f * sc, z + 0.1f * sc, col, 8, 6);
            }
            for (float x = rx0; x <= rx1; x += 9)
            {
                if (Mathf.Abs(x - spineX) < 9) continue;
                Tree(x, rz + rh + 3.6f, 1);
                if (x < gx0 - 5 || x > gx1 + 5) Tree(x + 4, sz1 + 1.9f, 0.85f);
            }
            for (float z = sz0 + 4; z < sz1 - 4; z += 8) Tree(sx0 - 3.5f, z, 1.1f);
            for (float x = sx0 + 4; x < sx1; x += 8) Tree(x, sz0 - 3.5f, 1.1f);
            for (float z = sz0 + 4; z < sz1; z += 9) Tree(sx1 + 3.5f, z, 1.05f);
            foreach (var (x, z) in new[] { (-58f, 20f), (-58f, 28f), (-58f, -6f), (-58f, -30f), (-58f, -44f), (42f, 44f), (36f, 44f), (44f, -24f), (44f, -8f), (16f, -50f) })
            {
                if (hub && ((x == -58 && z < 4) || (x == 16 && z == -50))) continue;
                Tree(x, z, 1);
            }
            // the town's blocks round the site
            var rc = Rng(17);
            void CityBlock(float x, float z, float w, float d, float h)
            {
                b.Block(w, h, d, x, 0, z, cityBlock, Opt(ao: 0.86f));
                for (float y = 2.2f; y < h - 1; y += 3)
                {
                    var floorB = rc() < 0.45 ? lit : b;
                    floorB.Box(w + 0.05f, 1.1f, d * 0.86f, x, y, z, cityWindow);
                    floorB.Box(w * 0.86f, 1.1f, d + 0.05f, x, y, z, cityWindow);
                }
                b.Block(w + 0.2f, 0.4f, d + 0.2f, x, h, z, "#dcdedd");
            }
            var r2 = Rng(42);
            for (float x = -150; x <= 150; x += 26)
            {
                float h = 6 + (float)r2() * 14;
                CityBlock(x + (float)r2() * 6, 84 + (float)r2() * 6, 14 + (float)r2() * 6, 12 + (float)r2() * 6, h);
                if (r2() > 0.4) CityBlock(x + 8, 112 + (float)r2() * 10, 12, 12, 5 + (float)r2() * 10);
            }
            for (float z = -140; z <= 30; z += 30)
            {
                bool clear = scenery == Scenery.city || z > sz0 - 12;
                if (clear) CityBlock(-100 - (float)r2() * 10, z, 16, 18, 5 + (float)r2() * 12);
                if (scenery != Scenery.harbour && scenery != Scenery.interstate) CityBlock(90 + (float)r2() * 10, z + 8, 16, 16, 5 + (float)r2() * 12);
            }
            if (scenery == Scenery.city) for (float x = -60; x <= 60; x += 34) CityBlock(x, -100 - (float)r2() * 8, 18, 14, 6 + (float)r2() * 10);
            OwnedChild(staticRoot, "props", b.Build("props"), VertexMaterial());
            if (!contact.Empty) contact.Build(staticRoot, "Yard contact shadows");
            if (!lit.Empty) OwnedChild(staticRoot, "windows", lit.Build("windows"), GlowMaterial());
            YardDecals();
            LightPools(staticRoot, pools, "Yard lamplight");
            // the surroundings that depend on the site: the river, the harbour or the interstate (WorldScenery)
            if (scenery == Scenery.river) BuildRiver(sz0);
            else if (scenery == Scenery.harbour) BuildHarbour(sz0);
            else if (scenery == Scenery.interstate) BuildInterstate(sz0);
        }
    }
}
