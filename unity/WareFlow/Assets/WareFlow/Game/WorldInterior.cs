using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using static WareFlow.Game.P;
using static WareFlow.Sim.Layout.Site;
using static WareFlow.Sim.Layout.Walkways;

namespace WareFlow.Game
{
    /// <summary>
    /// The warehouse's interior (the racks and interior equipment of the original `render/layers/warehouse.ts`): teal
    /// rack frames with their lacing, beams, decks, end protectors and location labels; the cold room's racks and shell;
    /// the chargers, the hazard cage, the sort benches or the packing benches and stretch wrapper, the automated sorter,
    /// the dispatch office and the break area with what the breakroom upgrades add.
    /// </summary>
    public sealed partial class WorldView
    {
        static Material steelMat;

        /// <summary>Painted structural steel: racking and frames, a satin finish (the original's steelMaterial).</summary>
        static Material SteelMaterial()
        {
            if (steelMat != null) return steelMat;
            steelMat = MakeVertexMaterial("WareFlow steel", 0.45f, 0.35f);
            return steelMat;
        }

        static float F(double x) => (float)x;

        static GeoBuilder.PartOpts Opt(float rx = 0, float ry = 0, float rz = 0, float ao = 0, float top = 0, float gloss = 0, float glow = 0, float vary = 0) =>
            new GeoBuilder.PartOpts { rx = rx, ry = ry, rz = rz, ao = ao, top = top, gloss = gloss, glow = glow, vary = vary };

        /// <summary>
        /// Segments for a small prop's cylinder or sphere at the Graphics setting's world detail: as asked at Balanced and
        /// up, at most six at Low (bollards, pipes, cups and vents stay round enough at a pixel or two across).
        /// </summary>
        static int Seg(int n, int detail) => detail == 0 ? Mathf.Min(n, 6) : n;

        void BuildInterior(SiteLayout L, GameState s)
        {
            float fy = F(FLOOR_Y);
            // contact shadows on the floor: along the foot of each wall inside, and round each rack
            var contact = new ContactShadows();
            {
                float cy = fy + 0.03f, T = F(BUILDING.wall);
                float ix0 = F(L.building.x0) + T / 2, ix1 = F(L.building.x1) - T / 2, iz0 = F(L.building.z0) + T / 2, iz1 = F(L.building.z1) - T / 2;
                contact.Edge(ix0, iz0, ix1, iz0, 0, 1, 1.6f, 0.22f, cy);
                contact.Edge(ix0, iz1, ix1, iz1, 0, -1, 1.6f, 0.22f, cy);
                contact.Edge(ix0, iz0, ix0, iz1, 1, 0, 1.6f, 0.22f, cy);
                contact.Edge(ix1, iz0, ix1, iz1, -1, 0, 1.6f, 0.22f, cy);
            }
            int detail = GraphicsQuality.Detail;
            // the frames, beams and decks vary a little in tone, as steel painted in different batches does; the labels,
            // notices and yellow protectors keep their colours exactly (vary: -1)
            var rack = new GeoBuilder { vary = 0.035f };
            var exact = Opt(vary: -1);
            var bays = INTERIOR.rackBays;
            float bayLen = F(INTERIOR.bayLength);
            float zFront = F(bays[0]) + bayLen / 2;
            float zBack = F(bays[bays.Length - 1]) - bayLen / 2;
            float topY = fy + F(INTERIOR.rackLevels[INTERIOR.rackLevels.Length - 1]) + 1.45f;
            // (the hub's holding rows are cages on the floor: painted positions, no frames)
            var faces = RackFacesOf(false, L.rackFaces);
            for (int f = 0; f < (L.hub ? 0 : L.rackFaces); f++)
            {
                var face = faces[f];
                float fx = F(face.x);
                float depth = F(INTERIOR.rackDepth);
                var xs = new[] { fx - depth / 2 + 0.05f, fx + depth / 2 - 0.05f };
                for (int k = 0; k <= bays.Length; k++)
                {
                    float z = zFront - k * bayLen;
                    // the uprights stand a little proud of the top beams, each on a footplate, braced across the depth
                    foreach (float x in xs)
                    {
                        rack.Block(0.08f, topY - fy + 0.04f, 0.08f, x, fy, z, rackUpright);
                        rack.Block(0.16f, 0.027f, 0.14f, x, fy, z, rackUpright);
                    }
                    rack.Box(0.05f, 0.05f, depth - 0.1f, fx, fy + 0.6f, z, rackUpright, Opt(ry: Mathf.PI / 2));
                    float span = xs[1] - xs[0];
                    float y0 = fy + 0.25f;
                    float rise = (topY - 0.25f - y0) / 3;
                    for (int st = 0; st < 3; st++)
                    {
                        float ya = y0 + st * rise;
                        bool left = st % 2 == 0;
                        float len = Mathf.Sqrt(span * span + rise * rise);
                        rack.Box(len - 0.02f, 0.03f, 0.03f, fx, ya + rise / 2, z, rackUpright, Opt(rz: (left ? 1 : -1) * Mathf.Atan2(rise, span)));
                    }
                }
                for (int l = 1; l < INTERIOR.rackLevels.Length; l++)
                {
                    float ly = F(INTERIOR.rackLevels[l]);
                    foreach (float x in xs) rack.Box(0.07f, 0.14f, zFront - zBack, x, fy + ly - 0.08f, (zFront + zBack) / 2, rackBeam);
                    rack.Box(depth - 0.12f, 0.03f, zFront - zBack - 0.04f, fx, fy + ly - 0.02f, (zFront + zBack) / 2, rackDeck);
                }
                foreach (float x in xs) rack.Box(0.07f, 0.12f, zFront - zBack, x, topY - 0.06f, (zFront + zBack) / 2, rackBeam);
                // yellow rack-end protectors where the aisle meets the cross aisle
                foreach (float x in xs) rack.Cyl(0.07f, 0.07f, 0.7f, Seg(8, detail), x, fy + 0.35f, zFront + 0.5f, "#f2c230", exact);
                rack.Box(depth - 0.1f, 0.06f, 0.06f, fx, fy + 0.62f, zFront + 0.5f, "#f2c230", exact);
                // a location label on the aisle side of each bay's beams, and the rack's load notice on its end frame
                float ax = fx - face.side * (depth / 2 - 0.05f) - face.side * 0.0375f;
                for (int l = 1; l < INTERIOR.rackLevels.Length; l++)
                {
                    float ly = F(INTERIOR.rackLevels[l]);
                    for (int k = 0; k < bays.Length; k++)
                    {
                        float z = zFront - (k + 0.5f) * bayLen;
                        rack.Box(0.004f, 0.075f, 0.2f, ax - face.side * 0.002f, fy + ly - 0.08f, z, "#f4f6fa", exact);
                        rack.Box(0.004f, 0.022f, 0.13f, ax - face.side * 0.005f, fy + ly - 0.085f, z, "#2b2f3a", exact);
                    }
                }
                rack.Box(0.38f, 0.3f, 0.004f, fx, fy + 1.15f, zFront + 0.044f, "#f2c230", exact);
                rack.Box(0.3f, 0.05f, 0.004f, fx, fy + 1.2f, zFront + 0.047f, "#2b2f3a", exact);
                rack.Box(0.22f, 0.03f, 0.004f, fx, fy + 1.1f, zFront + 0.047f, "#2b2f3a", exact);
                contact.Around(fx - depth / 2, zBack, fx + depth / 2, zFront, 0.9f, 0.2f, fy + 0.03f, 0.14f);
            }
            // cold room racks
            if (L.cold != null)
            {
                float cz2 = F(L.cold.slotZ);
                var xsC = L.cold.bayXs;
                float xa = F(xsC[0]) - 0.8f;
                float xb = F(xsC[xsC.Length - 1]) + 0.8f;
                for (int k = 0; k <= xsC.Length; k++)
                {
                    float x = xa + k * 1.6f;
                    foreach (float z in new[] { cz2 - 0.6f, cz2 + 0.6f }) rack.Block(0.08f, 3.0f, 0.08f, x, fy, z, rackUpright);
                }
                foreach (float z in new[] { cz2 - 0.6f, cz2 + 0.6f })
                {
                    rack.Box(xb - xa, 0.14f, 0.07f, (xa + xb) / 2, fy + 1.64f, z, rackBeam);
                    rack.Box(xb - xa, 0.12f, 0.07f, (xa + xb) / 2, fy + 2.96f, z, rackBeam);
                }
            }
            if (!rack.Empty) OwnedChild(staticRoot, "racks", rack.Build("racks"), SteelMaterial());
            if (!contact.Empty) contact.Build(staticRoot, "Floor contact shadows");

            var eq = new GeoBuilder();
            float bx0 = F(BUILDING.x0);
            foreach (var c in L.chargers)
            {
                float cz = F(c.z);
                eq.RBox(0.5f, 1.5f, 0.95f, 0.06f, bx0 + 0.65f, fy + 0.75f, cz, charger, Opt(ao: 0.85f));
                eq.Box(0.04f, 0.32f, 0.5f, bx0 + 0.92f, fy + 1.15f, cz, chargerScreen);
                eq.Box(0.6f, 0.06f, 0.06f, bx0 + 1.1f, fy + 0.6f, cz + 0.3f, "#2b2f3a");
            }
            // hazard cage against the west wall
            {
                float hx0 = bx0 + 0.4f, hx1 = F(INTERIOR.chargerLaneX) - 0.9f, hz0 = F(BUILDING.z0) + 0.4f, hz1 = -38.0f;
                for (float x = hx0; x <= hx1 + 0.01f; x += (hx1 - hx0) / 3) eq.Block(0.1f, 2.2f, 0.1f, x, fy, hz1, hazard);
                for (float z = hz0; z <= hz1 + 0.01f; z += (hz1 - hz0) / 4) eq.Block(0.1f, 2.2f, 0.1f, hx1, fy, z, hazard);
                eq.Box(hx1 - hx0, 0.08f, 0.08f, (hx0 + hx1) / 2, fy + 2.2f, hz1, hazardDark);
                eq.Box(0.08f, 0.08f, hz1 - hz0, hx1, fy + 2.2f, (hz0 + hz1) / 2, hazardDark);
                eq.Box(0.8f, 0.8f, 0.05f, (hx0 + hx1) / 2, fy + 1.5f, hz1 + 0.03f, hazard);
            }
            // cold room shell
            if (L.cold != null)
            {
                float cx0 = F(L.cold.room.x0), cx1 = F(L.cold.room.x1), cz0 = F(L.cold.room.z0), cz1 = F(L.cold.door.z) + 0.5f;
                const float h = 3.6f;
                eq.Block(cx1 - cx0, h, 0.25f, (cx0 + cx1) / 2, fy, cz0, coldWall);
                eq.Block(0.25f, h, cz1 - cz0, cx0, fy, (cz0 + cz1) / 2, coldWall, Opt(ao: 0.9f));
                eq.Block(0.25f, h, cz1 - cz0, cx1, fy, (cz0 + cz1) / 2, coldWall, Opt(ao: 0.9f));
                const float dw = 3.4f;
                float dx = F(L.cold.door.x);
                eq.Block(dx - dw / 2 - cx0, h, 0.25f, (cx0 + dx - dw / 2) / 2, fy, cz1, coldWall, Opt(ao: 0.9f));
                eq.Block(cx1 - (dx + dw / 2), h, 0.25f, (cx1 + dx + dw / 2) / 2, fy, cz1, coldWall, Opt(ao: 0.9f));
                eq.Box(dw + 0.3f, 0.4f, 0.3f, dx, fy + h - 0.18f, cz1, coldDoor);
                eq.Flat(cx1 - cx0 - 0.3f, cz1 - cz0 - 0.3f, (cx0 + cx1) / 2, fy + 0.015f, (cz0 + cz1) / 2, "#dce8ff");
                eq.Block(1.6f, 0.7f, 1.0f, cx0 + 2, fy + h, cz0 + 1.2f, hvac);
            }
            const float hallZ0 = -30.4f, hallZ1 = -33.6f;
            bool sorter = s.upgrades.Get(UpgradeId.automatedSorting) > 0;
            if (L.sortingArea)
            {
                // the sort benches: a scanner post with a screen and a label printer at each stand, and a hand scanner on a hook
                foreach (var st in L.sortStands)
                {
                    float px = F(st.x) + 0.55f, sz = F(st.z);
                    eq.Block(0.12f, 1.35f, 0.12f, px, fy, sz, "#7d879a");
                    eq.Box(0.42f, 0.3f, 0.05f, px, fy + 1.3f, sz + 0.1f, "#2b2f3a");
                    eq.Box(0.3f, 0.2f, 0.02f, px, fy + 1.3f, sz + 0.13f, "#5fd38d");
                    eq.Block(0.3f, 0.22f, 0.26f, px, fy + 0.9f, sz - 0.05f, "#e4e9f2");
                    eq.Block(0.08f, 0.16f, 0.05f, px - 0.1f, fy + 0.55f, sz + 0.08f, "#f2c230");
                }
                if (L.repack != null && L.repackSlotIds.Count > 0)
                {
                    var r0 = L.slots[L.repackSlotIds[0]];
                    var r1 = L.slots[L.repackSlotIds[L.repackSlotIds.Count - 1]];
                    float bx = F((r0.x + r1.x) / 2), bz = F(L.repack.stand.z) - 0.95f;
                    eq.Block(2.6f, 0.06f, 0.9f, bx, fy + 0.86f, bz, "#e8d3b0");
                    foreach (float sx in new[] { -1.2f, 1.2f }) foreach (float sz in new[] { -0.38f, 0.38f }) eq.Block(0.06f, 0.86f, 0.06f, bx + sx, fy, bz + sz, "#7d879a");
                    eq.Block(2.4f, 0.04f, 0.76f, bx, fy + 0.3f, bz, "#c7ced9");
                    CargoModels.Carton(eq, 0.5f, 0.36f, 0.44f, bx - 0.75f, fy + 0.92f, bz + 0.05f, carton, true);
                    CargoModels.Carton(eq, 0.36f, 0.26f, 0.34f, bx + 0.2f, fy + 0.92f, bz - 0.1f, cartonTape);
                    eq.Box(0.06f, 0.2f, 0.06f, bx + 0.9f, fy + 0.98f, bz - 0.25f, "#2b2f3a");
                    eq.Box(0.5f, 0.32f, 0.04f, bx + 0.9f, fy + 1.2f, bz - 0.25f, "#2b2f3a");
                    eq.Block(0.7f, 0.9f, 0.7f, bx + 1.9f, fy, bz, "#3a414f", Opt(ao: 0.9f));
                    for (int k = 0; k < 4; k++) eq.Block(0.9f, 0.05f, 0.6f, bx - 1.9f, fy + k * 0.06f, bz, k % 2 == 1 ? carton : cartonTape);
                }
                if (sorter && L.sort != null)
                {
                    var sortG = L.sort;
                    var lane0 = sortG.lanes[0];
                    float cx = F(lane0.bayXs[lane0.bayXs.Length - 1]) + 1.5f;
                    float span = F(sortG.slotZNorth - sortG.slotZSouth) + 0.6f;
                    float lz = F(sortG.laneZ);
                    eq.Block(0.9f, 0.75f, span, cx, fy, lz, conveyor, Opt(top: 1.08f));
                    foreach (int sgn in new[] { -1, 1 }) eq.Box(0.06f, 0.05f, span, cx + sgn * 0.42f, fy + 0.8f, lz, "#6f7a8f");
                    eq.Block(1.6f, 2.2f, 1.4f, cx, fy, lz, wallBlue, Opt(ao: 0.9f));
                    eq.Box(0.04f, 0.25f, 1.0f, cx + 0.81f, fy + 1.7f, lz, "#1f9d62");
                    for (int k = 0; k < 3; k++) CargoModels.Carton(eq, 0.5f, 0.4f, 0.5f, cx, fy + 0.75f, F(sortG.slotZSouth) + 0.2f + k * 1.1f, carton, k == 1);
                }
            }
            else if (sorter)
            {
                const float sx0 = -14.2f, sx1 = -7.6f;
                foreach (float z in new[] { hallZ1, hallZ0 }) eq.Block(sx1 - sx0, 0.75f, 0.9f, (sx0 + sx1) / 2, fy, z, conveyor, Opt(top: 1.08f));
                foreach (float x in new[] { sx0, sx1 }) eq.Block(0.9f, 0.75f, hallZ0 - hallZ1 + 0.9f, x, fy, (hallZ0 + hallZ1) / 2, conveyor, Opt(top: 1.08f));
                foreach (float z in new[] { hallZ1, hallZ0 }) foreach (int sgn in new[] { -1, 1 }) eq.Box(sx1 - sx0, 0.05f, 0.06f, (sx0 + sx1) / 2, fy + 0.8f, z + sgn * 0.42f, "#6f7a8f");
                eq.Block(1.4f, 2.2f, 1.6f, (sx0 + sx1) / 2, fy, hallZ0, wallBlue, Opt(ao: 0.9f));
                eq.Box(1.0f, 0.25f, 0.04f, (sx0 + sx1) / 2, fy + 1.7f, hallZ0 + 0.81f, "#1f9d62");
                for (int k = 0; k < 3; k++) CargoModels.Carton(eq, 0.5f, 0.4f, 0.5f, sx0 + 1.4f + k * 2.2f, fy + 0.75f, hallZ1, carton, k == 1);
                CargoModels.Carton(eq, 0.45f, 0.35f, 0.45f, sx1, fy + 0.75f, (hallZ0 + hallZ1) / 2, carton);
            }
            else
            {
                // manual packing benches with cartons, a monitor and a tape dispenser
                foreach (float bx in new[] { -12.4f, -9.0f })
                {
                    eq.Block(2.6f, 0.06f, 1.0f, bx, fy + 0.86f, hallZ0, "#e8d3b0");
                    foreach (float sx in new[] { -1.2f, 1.2f }) foreach (float sz in new[] { -0.42f, 0.42f }) eq.Block(0.06f, 0.86f, 0.06f, bx + sx, fy, hallZ0 + sz, "#7d879a");
                    eq.Block(2.4f, 0.04f, 0.84f, bx, fy + 0.3f, hallZ0, "#c7ced9");
                    CargoModels.Carton(eq, 0.6f, 0.42f, 0.5f, bx - 0.7f, fy + 0.92f, hallZ0 + 0.1f, carton, true);
                    CargoModels.Carton(eq, 0.42f, 0.3f, 0.4f, bx + 0.25f, fy + 0.92f, hallZ0 - 0.1f, cartonTape);
                    eq.Box(0.5f, 0.32f, 0.04f, bx + 0.95f, fy + 1.2f, hallZ0 - 0.3f, "#2b2f3a");
                    eq.Box(0.06f, 0.2f, 0.06f, bx + 0.95f, fy + 0.98f, hallZ0 - 0.3f, "#2b2f3a");
                    CargoModels.Carton(eq, 0.5f, 0.42f, 0.5f, bx - 0.2f, fy, hallZ0 + 0.9f, carton, true);
                }
                // stretch wrapper with a finished pallet of water on its turntable, and finished pallets waiting
                eq.Cyl(0.95f, 0.95f, 0.14f, detail == 0 ? 12 : 24, -12.6f, fy + 0.07f, hallZ1, "#8a94a6");
                eq.Block(0.3f, 2.3f, 0.3f, -11.35f, fy, hallZ1, "#2a3550");
                eq.Block(0.5f, 0.5f, 0.3f, -11.35f, fy + 1.1f, hallZ1 + 0.3f, "#3864f0");
                CargoModels.Pallet(eq, -12.6f, fy + 0.14f, hallZ1);
                CargoModels.LoadInto(eq, LoadStyle.wrapped, -12.6f, fy + 0.14f, hallZ1, wrap);
                CargoModels.Pallet(eq, -9.9f, fy, hallZ1);
                CargoModels.LoadInto(eq, LoadStyle.wrapped, -9.9f, fy, hallZ1, wrap);
                CargoModels.Pallet(eq, -8.5f, fy, hallZ1);
                CargoModels.LoadInto(eq, LoadStyle.cartons, -8.5f, fy, hallZ1, carton);
            }
            // dispatch office (at the hub, in the free floor east of the loading doors, overlooking them)
            {
                float ox = L.hub ? 6.5f : 0.1f, oz = L.hub ? -18.4f : -32.2f;
                const float ow = 2.8f, od = 3.0f;
                eq.Block(ow, 1.0f, od, ox, fy, oz, office, Opt(ao: 0.86f));
                eq.Block(ow - 0.04f, 1.05f, od - 0.04f, ox, fy + 1.0f, oz, "#c3d5da");
                eq.Block(ow + 0.2f, 0.16f, od + 0.2f, ox, fy + 2.05f, oz, officeTrim);
                foreach (float dx in new[] { -ow / 2, -ow / 6, ow / 6, ow / 2 }) eq.Block(0.06f, 1.06f, od + 0.02f, ox + dx, fy + 1.0f, oz, "#9aa5b7");
                eq.Box(0.05f, 1.9f, 0.85f, ox - ow / 2 - 0.02f, fy + 0.95f, oz + 0.75f, "#2d3a5c");
                eq.Block(1.2f, 0.5f, 0.5f, ox + 0.5f, fy + 2.21f, oz - 0.6f, hvac);
                for (int k = 0; k < 7; k++) CargoModels.Pallet(eq, ox - 2.4f, fy + k * CargoModels.PALLET_TOP, oz + 2.0f);
            }
            // break area: a long table with benches, lockers, a coffee machine; the breakroom levels build on it
            {
                float bdx = F(BreakDx(L));
                float tx = F(BREAK_TABLE.x) + bdx, tz = F(BREAK_TABLE.z), tw = F(BREAK_TABLE.w), td = F(BREAK_TABLE.d);
                var ba = BreakAreaOf(L);
                int room = s.upgrades.Get(UpgradeId.breakroom);
                eq.Block(tw, 0.05f, td, tx, fy + 0.72f, tz, "#f4f6fa");
                foreach (int sx in new[] { -1, 1 }) eq.Block(0.08f, 0.72f, td - 0.12f, tx + sx * (tw / 2 - 0.15f), fy, tz, "#7d879a");
                foreach (int sz in new[] { -1, 1 }) eq.Block(tw, 0.06f, 0.3f, tx, fy + 0.42f, tz + sz * (td / 2 + 0.38f), "#3864f0");
                foreach (int sz in new[] { -1, 1 }) foreach (int sx in new[] { -1, 1 }) eq.Block(0.06f, 0.42f, 0.06f, tx + sx * (tw / 2 - 0.2f), fy, tz + sz * (td / 2 + 0.38f), "#7d879a");
                eq.Cyl(0.05f, 0.05f, 0.1f, Seg(8, detail), tx - 0.5f, fy + 0.8f, tz + 0.1f, "#e14b3f");
                eq.Cyl(0.05f, 0.05f, 0.1f, Seg(8, detail), tx + 0.6f, fy + 0.8f, tz - 0.12f, "#f4f6fa");
                eq.Block(0.3f, 0.12f, 0.2f, tx + 0.1f, fy + 0.75f, tz + 0.05f, "#11a58c");
                for (int k = 0; k < (room >= 2 ? 8 : 4); k++)
                {
                    float lx = -2.15f + bdx + k * 0.42f;
                    eq.Block(0.4f, 1.9f, 0.42f, lx, fy, -22.0f, k % 2 == 1 ? "#5d84f6" : "#3864f0", Opt(ao: 0.9f));
                    eq.Box(0.04f, 0.16f, 0.02f, lx + 0.12f, fy + 1.1f, -21.78f, "#e9edf5");
                }
                eq.Block(0.55f, 1.65f, 0.5f, 1.25f + bdx, fy, -18.0f, "#2b2f3a", Opt(ao: 0.9f));
                eq.Box(0.04f, 0.4f, 0.34f, 0.97f + bdx, fy + 1.1f, -18.0f, "#c8473d");
                if (room >= 1)
                {
                    const float h = 2.4f;
                    void Glass(float ax0, float az0, float ax1, float az1)
                    {
                        bool horiz = Mathf.Abs(az0 - az1) < 1e-3f;
                        float len = horiz ? Mathf.Abs(ax1 - ax0) : Mathf.Abs(az1 - az0);
                        eq.Block(horiz ? len : 0.08f, 0.9f, horiz ? 0.08f : len, (ax0 + ax1) / 2, fy, (az0 + az1) / 2, "#d9e0ee", Opt(ao: 0.9f));
                        eq.Box(horiz ? len : 0.05f, h - 0.95f, horiz ? 0.05f : len, (ax0 + ax1) / 2, fy + 0.9f + (h - 0.95f) / 2, (az0 + az1) / 2, "#b9d2fb");
                        eq.Box(horiz ? len + 0.1f : 0.1f, 0.08f, horiz ? 0.1f : len + 0.1f, (ax0 + ax1) / 2, fy + h, (az0 + az1) / 2, "#f4f7fd");
                    }
                    float bax0 = F(ba.x0), baz0 = F(ba.z0), baz1 = F(ba.z1);
                    Glass(bax0, baz0, bax0, baz1);
                    Glass(bax0, baz0, 0.2f + bdx, baz0);
                    Glass(bax0, baz1, 0.3f + bdx, baz1);
                    foreach (var (px, pz) in new[] { (bax0, baz0), (bax0, baz1), (0.2f + bdx, baz0), (0.3f + bdx, baz1) }) eq.Block(0.12f, h, 0.12f, px, fy, pz, "#7d879a");
                    eq.Block(0.6f, 0.9f, 2.4f, bax0 + 0.4f, fy, -19.7f, "#e8d3b0", Opt(ao: 0.9f));
                    eq.Box(0.62f, 0.05f, 2.42f, bax0 + 0.4f, fy + 0.92f, -19.7f, "#f4f6fa");
                    eq.Block(0.5f, 0.3f, 0.4f, bax0 + 0.4f, fy + 0.95f, -20.5f, "#2b2f3a");
                    eq.Cyl(0.09f, 0.08f, 0.22f, Seg(10, detail), bax0 + 0.4f, fy + 1.06f, -19.6f, "#e9edf5");
                    eq.Box(0.4f, 0.04f, 0.4f, bax0 + 0.4f, fy + 0.93f, -18.9f, "#9aa5b7");
                    eq.Block(0.6f, 1.8f, 0.65f, bax0 + 0.4f, fy, -18.0f, "#f4f6fa", Opt(ao: 0.9f));
                    eq.Block(0.7f, 1.85f, 0.75f, bax0 + 1.2f, fy, -17.85f, "#c8473d", Opt(ao: 0.9f));
                    eq.Box(0.5f, 1.1f, 0.04f, bax0 + 1.2f, fy + 1.1f, -17.46f, "#9ec1ff");
                }
                if (room >= 2)
                {
                    eq.RBox(1.9f, 0.42f, 0.6f, 0.12f, -0.45f + bdx, fy + 0.21f, -17.78f, "#2d3a5c", Opt(ao: 0.85f));
                    eq.RBox(1.9f, 0.35f, 0.18f, 0.08f, -0.45f + bdx, fy + 0.6f, -17.5f, "#2d3a5c");
                    eq.Box(0.05f, 0.7f, 1.2f, F(ba.x0) + 0.08f, fy + 1.6f, -21.1f, "#1d222c");
                    eq.Box(0.02f, 0.6f, 1.1f, F(ba.x0) + 0.11f, fy + 1.6f, -21.1f, "#5a7ff0");
                    eq.Cyl(0.18f, 0.2f, 1.0f, Seg(10, detail), 1.3f + bdx, fy + 0.5f, -21.6f, "#e9edf5");
                    eq.Cyl(0.14f, 0.14f, 0.5f, Seg(10, detail), 1.3f + bdx, fy + 1.25f, -21.6f, "#b9d2fb");
                }
            }
            if (!eq.Empty) OwnedChild(staticRoot, "equipment", eq.Build("equipment"), VertexMaterial());
            // each charger's live screen over its static one (WorldChargers)
            BuildChargerScreens(L);
            InteriorLamplight(L, s);
            FloorWords(L, s);
        }

        /// <summary>
        /// The words and numbers painted on the warehouse floor: each door's number inside it (and INBOUND by a door with a
        /// conveyor, OUTBOUND by one kept for outbound), SORTATION and HOLDING along their lanes, the hub's holding rows
        /// named across their mouths, REPACK at the bench, and each rack aisle's name in its mouth.
        /// </summary>
        void FloorWords(SiteLayout L, GameState s)
        {
            float y = F(FLOOR_Y) + 0.03f;
            var flat = Quaternion.Euler(90, 0, 0);
            // a word as wide as w (its letters about a tenth of that tall)
            void Word(string text, string colour, double x, double z, float w = 4.0f) => WorldText(staticRoot, text, w * 0.1f, colour, W(x, y, z), flat);
            var conveyors = Conveyors.ConveyorDocks(s.docks);
            foreach (var d in L.docks)
            {
                bool north = d.side == DockSide.north;
                WorldText(staticRoot, d.number.ToString(), 0.73f, floorWhite, W(d.x, y, north ? d.wallZ + 8.2 : -22.2), flat);
                var dock = s.docks[d.id];
                if (conveyors.Contains(d.id)) Word("INBOUND", "#1f9d62", d.x, north ? d.wallZ + 6.5 : -20.5, 2.8f);
                else if (dock != null && dock.mode == DockMode.outbound) Word("OUTBOUND", "#3864f0", d.x, -20.5, 2.8f);
            }
            if (L.sort != null)
                foreach (var lane in L.sort.lanes) Word("SORTATION", "#3864f0", (lane.spurX + lane.bayXs[lane.bayXs.Length - 1]) / 2 + 0.6, L.sort.laneZ + 0.02, 3.6f);
            if (L.hold != null) Word("HOLDING", "#2554e8", (L.hold.spurX + L.hold.bayXs[L.hold.bayXs.Length - 1]) / 2 + 0.6, L.hold.laneZ + 0.02, 3.6f);
            if (L.hub && L.rackFaces > 0)
            {
                double lo = double.MaxValue, hi = double.MinValue;
                foreach (var f in RackFacesOf(true, L.rackFaces))
                {
                    lo = Math.Min(lo, f.x);
                    hi = Math.Max(hi, f.x);
                }
                Word("HOLDING", "#2554e8", (lo + hi) / 2, HUB.rowBays[0] + 2.45, 3.2f);
            }
            if (L.repack != null && L.sort != null) Word("REPACK", "#c9a01c", L.repack.stand.x, L.sort.laneZ - 1.1, 2.2f);
            var aisles = new SortedSet<int>();
            foreach (var f in RackFacesOf(L.hub, L.rackFaces)) aisles.Add(f.aisle);
            double mouthZ = INTERIOR.rackBays[0] + INTERIOR.bayLength / 2 - 0.55;
            foreach (int a in aisles) Word($"AISLE {a + 1}", "#c9a01c", AISLE_XS[a], mouthZ, 2.2f);
        }

        /// <summary>
        /// After dark, pools of light under the high-bay lamps: down the aisles, along the cross aisle, over the staging
        /// lanes and the sort benches, at the chargers and the break area (and down the parcel hub's longer hall).
        /// </summary>
        void InteriorLamplight(SiteLayout L, GameState s)
        {
            var lamps = new List<PoolSpot>();
            float ly = F(FLOOR_Y) + 0.04f;
            var b = L.building;
            var aisles = new SortedSet<int>();
            foreach (var f in RackFacesOf(L.hub, L.rackFaces)) aisles.Add(f.aisle);
            foreach (int a in aisles)
                foreach (float z in new[] { -30.2f, -36.6f, -42.6f }) lamps.Add(new PoolSpot(F(AISLE_XS[a]), z, 3.4f, ly));
            double edge = Math.Min(OwnedEdge(s), b.x1);
            for (double x = b.x0 + 5; x < edge - 3; x += 8) lamps.Add(new PoolSpot(F(x), F(INTERIOR.crossZ), 3.8f, ly));
            foreach (var d in L.docks) lamps.Add(new PoolSpot(F(d.x), d.side == DockSide.north ? F(d.wallZ) + 4.2f : F(INTERIOR.stageRows[1]) - 0.6f, 3.6f, ly));
            if (L.sort != null)
                foreach (var lane in L.sort.lanes)
                    foreach (double bx in new[] { lane.bayXs[0], lane.bayXs[lane.bayXs.Length - 1] }) lamps.Add(new PoolSpot(F(bx), F(L.sort.laneZ) + 0.8f, 2.8f, ly));
            if (L.hold != null && L.hold.bayXs.Length >= 3)
                foreach (double bx in new[] { L.hold.bayXs[1], L.hold.bayXs[L.hold.bayXs.Length - 2] }) lamps.Add(new PoolSpot(F(bx), F(L.hold.laneZ), 2.8f, ly));
            foreach (double zc in INTERIOR.chargerZs) lamps.Add(new PoolSpot(F(INTERIOR.chargerX) + 0.6f, F(zc), 2.2f, ly));
            if (L.hub && L.sort != null)
            {
                var bays = L.sort.lanes[0].bayXs;
                for (int k = 1; k < bays.Length - 1; k += 2) lamps.Add(new PoolSpot(F((bays[k] + bays[k + 1]) / 2), F(L.sort.slotZNorth) + 0.4f, 2.6f, ly));
                foreach (int a in aisles) lamps.Add(new PoolSpot(F(AISLE_XS[a]), -48.6f, 3.4f, ly));
                for (double x = -10; x <= b.x1 - 4; x += 9) lamps.Add(new PoolSpot(F(x), F(b.z0 + WALK.northCorridorDz), 3.2f, ly));
                lamps.Add(new PoolSpot(24, -31, 3.6f, ly));
                // and the dispatch office (BuildInterior's, at x 6.5, z -18.4 at the hub), a metre west of its middle
                lamps.Add(new PoolSpot(6.5f - 1, -18.4f, 3.2f, ly));
            }
            lamps.Add(new PoolSpot(F(BREAK_TABLE.x + BreakDx(L)), F(BREAK_TABLE.z), 2.6f, ly));
            LightPools(staticRoot, lamps, "High-bay lamplight");
            HighBayFixtures(lamps);
        }

        /// <summary>
        /// The high-bay lamps themselves, over their pools of light (the art bible's night fixtures): a pale aluminium
        /// housing hung on a short rod under the roof, its lens glowing after dark (vertex glow, so the bloom catches it)
        /// and the housing a little too. One merged mesh, casting no shadow; coarser at the lower details. Over the
        /// overhead conveyors' loads and the racks; the cutaway shows them once the roof lifts.
        /// </summary>
        void HighBayFixtures(List<PoolSpot> lamps)
        {
            int detail = GraphicsQuality.Detail;
            int seg = detail >= 2 ? 10 : detail == 1 ? 8 : 6;
            float y = F(BUILDING.height) - 0.8f;
            var g = new GeoBuilder();
            var housing = Opt(ao: 0.8f, glow: 0.3f);
            var lens = Opt(glow: 1);
            // a round LED high-bay: its driver box on top, a finned heat sink, a shallow reflector rim round a frosted lens,
            // hung from a hook on a cable (the fins only at the finer details)
            var metal = Opt(ao: 0.8f, glow: 0.3f);
            metal.surface = Surface.Metal;
            var sink = new List<Vector2> { new Vector2(0, -0.1f), new Vector2(0.19f, -0.1f), new Vector2(0.2f, -0.07f), new Vector2(0.15f, -0.04f), new Vector2(0.14f, 0.06f), new Vector2(0.06f, 0.08f), new Vector2(0.06f, 0.14f), new Vector2(0, 0.14f) };
            foreach (var p in lamps)
            {
                g.Lathe(sink, Mathf.Min(seg, 8), p.x, y, p.z, "#c9cdd2", metal, 40);
                g.Cyl(0.17f, 0.17f, 0.012f, seg, p.x, y - 0.106f, p.z, "#fff3dc", lens);
                if (detail >= 2)
                    for (int k = 0; k < 8; k++)
                    {
                        float a = k * Mathf.PI / 4;
                        g.Box(0.05f, 0.09f, 0.006f, p.x + Mathf.Cos(a) * 0.165f, y + 0.01f, p.z + Mathf.Sin(a) * 0.165f, "#b9bec4", Opt(ry: -a, ao: 0.85f));
                    }
                if (detail >= 1)
                {
                    g.Box(0.012f, 0.62f, 0.012f, p.x, y + 0.45f, p.z, "#5d646d");
                    g.Cyl(0.025f, 0.025f, 0.02f, 6, p.x, y + 0.155f, p.z, "#7d858e", Opt(rx: Mathf.PI / 2));
                }
            }
            if (g.Empty) return;
            var t = OwnedChild(staticRoot, "High-bay lamps", g.Build("high-bay lamps"), VertexMaterial());
            t.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }
}
