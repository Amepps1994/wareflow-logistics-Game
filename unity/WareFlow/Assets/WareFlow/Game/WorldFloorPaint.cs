using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Layout;
using static WareFlow.Game.P;
using static WareFlow.Sim.Layout.Site;
using static WareFlow.Sim.Layout.Walkways;

namespace WareFlow.Game
{
    /// <summary>
    /// The paint on the warehouse floor (the original `render/layers/warehouse.ts` interior floor paint): the cross aisle's
    /// yellow edges and white centre line; at each dock door its staging lanes in white either side of the dock path, or
    /// at a door with a conveyor the line's lane fenced off in yellow; the charging bay and its bays, the forklifts'
    /// parking spots, the rack zone (and at the hub a white box for each cage position in the holding rows with a dashed
    /// line down each aisle), the hazard hatch, the sorting area's lanes and positions with the sorters' stands and the
    /// repack bench, or the packing zone; the holding strip, the dispatch office's outline, the way to the cold room, the
    /// green walkways with white edges and their zebra crossings, and the break area. Where lines of different colours
    /// cross, one lies over the other rather than in the same plane: the yellow lowest, coloured ones over them, white on
    /// top. (The words and numbers on the floor are WorldInterior's FloorWords; the wear under the paint is WorldWear's.)
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>Where the dispatch office stands: by the sort lanes in the classic east hall; at the hub east of the loading doors.</summary>
        static Vec2 DispatchOffice(SiteLayout L) => L.hub ? new Vec2(6.5, -18.4) : new Vec2(0.1, -32.2);

        void BuildFloorPaint(SiteLayout L, GameState s)
        {
            var paint = new GeoBuilder();
            float x0 = F(L.building.x0), x1 = F(L.building.x1), z0 = F(L.building.z0);
            float y = F(FLOOR_Y) + 0.02f;
            const string white = "#ffffff";
            float YOf(string color) => y + (color == floorLine ? 0 : color == white ? 0.003f : 0.0015f);
            float cz = F(INTERIOR.crossZ);
            var conveyors = Conveyors.ConveyorDocks(s.docks);
            paint.Line(x0 + 0.6f, cz + 2.1f, x1 - 0.6f, cz + 2.1f, 0.12f, YOf(floorLine), floorLine);
            paint.Line(x0 + 0.6f, cz - 2.1f, x1 - 0.6f, cz - 2.1f, 0.12f, YOf(floorLine), floorLine);
            paint.Dashed(x0 + 1, cz, x1 - 1, cz, 0.08f, YOf(white), white, 1.2f, 1.2f);
            // the pit each dock door's leveller works in (WorldBuilding's PIT_L)
            const float pitL = 2.035f;
            foreach (var d in L.docks)
            {
                // (the paint stops short of the leveller's pit: the deck moves, the paint does not)
                bool north = d.side == DockSide.north;
                int dir = north ? -1 : 1;
                float dx = F(d.x), wallZ = F(d.wallZ);
                float pitEdge = wallZ - dir * (pitL + 0.08f);
                if (conveyors.Contains(d.id))
                {
                    // a conveyor dock: the line runs up the lane, fenced off in yellow (no forklift goes in), the crew's
                    // walkway beside it; at an inbound door in the north wall only as far as the line climbs away
                    float laneEnd = north ? wallZ + 8.6f : cz + 2.4f;
                    paint.Outline(dx - 0.75f, Mathf.Min(laneEnd, pitEdge), dx + 0.75f, Mathf.Max(laneEnd, pitEdge), 0.1f, YOf(floorLine), floorLine);
                    for (int k = 0; k < 9; k++)
                    {
                        float zz = pitEdge - dir * (0.25f + k * 0.8f);
                        if (dir > 0 ? zz - 0.5f < laneEnd + 0.2f : zz + 0.5f > laneEnd - 0.2f) break;
                        paint.Line(dx - 0.65f, zz, dx + 0.65f, zz - dir * 0.5f, 0.1f, YOf(floorLine), floorLine);
                    }
                    continue;
                }
                // staging lanes either side of the dock path
                foreach (int sd in new[] { -1, 1 })
                {
                    float sx = dx + sd * F(INTERIOR.stageDx);
                    paint.Outline(sx - 0.75f, F(INTERIOR.stageRows[3]) - 0.75f, sx + 0.75f, F(INTERIOR.stageRows[0]) + 0.75f, 0.07f, YOf(floorWhite), floorWhite);
                }
                paint.Line(dx, pitEdge, dx, cz + 2.1f, 0.06f, YOf("#aeb3b8"), "#aeb3b8");
            }
            // the charging bay
            float cbx0 = F(BUILDING.x0) + 0.4f, cbx1 = F(INTERIOR.chargerLaneX) - 0.7f;
            paint.Flat(cbx1 - cbx0, 8.4f, (cbx0 + cbx1) / 2, y - 0.004f, -30.2f, walkway);
            foreach (double zc in INTERIOR.chargerZs) paint.Outline(cbx0 + 0.3f, F(zc) - 1.0f, cbx1, F(zc) + 1.0f, 0.07f, YOf("#1f9d62"), "#1f9d62");
            // idle parking
            foreach (var p in L.parkSpots) paint.Outline(F(p.x) - 0.75f, F(p.z) - 1.4f, F(p.x) + 0.75f, F(p.z) + 1.4f, 0.06f, YOf(white), white);
            // the rack zone's outline (the hub's holding rows run deeper)
            var faces = RackFacesOf(L.hub, L.rackFaces);
            var rackBays = L.hub ? HUB.rowBays : INTERIOR.rackBays;
            if (faces.Count > 0)
            {
                double lo = double.MaxValue, hi = double.MinValue;
                foreach (var f in faces)
                {
                    lo = Math.Min(lo, f.x);
                    hi = Math.Max(hi, f.x);
                }
                float rackEndX = F(hi) + 0.8f;
                float rackStartX = L.hub ? F(lo) - 0.8f : x0 + 0.5f;
                paint.Outline(rackStartX, F(rackBays[rackBays.Length - 1]) - 1.2f, rackEndX, F(rackBays[0]) + 1.1f, 0.1f, YOf(floorLine), floorLine);
            }
            // the hub's holding rows: a white box on the floor for each cage position, a dashed centre line down each aisle
            if (L.hub)
            {
                foreach (var id in L.rackSlotIds)
                {
                    var sl = L.slots[id];
                    paint.Outline(F(sl.x) - 0.62f, F(sl.z) - 0.72f, F(sl.x) + 0.62f, F(sl.z) + 0.72f, 0.06f, YOf(floorWhite), floorWhite);
                }
                var seenAisles = new HashSet<int>();
                foreach (var f in faces)
                {
                    if (!seenAisles.Add(f.aisle)) continue;
                    float ax = F(AISLE_XS[f.aisle]);
                    paint.Dashed(ax, cz + 2.4f, ax, F(rackBays[rackBays.Length - 1]), 0.07f, YOf(white), white, 0.9f, 0.9f);
                }
            }
            // the hazard hatch
            float hzx0 = F(BUILDING.x0) + 0.4f, hzx1 = F(INTERIOR.chargerLaneX) - 0.9f;
            paint.Flat(hzx1 - hzx0, 7.4f, (hzx0 + hzx1) / 2, y - 0.004f, -41.8f, "#efe2b0");
            // the east hall's work zones: the sorting area once built (its lanes, spur and sort positions), else the packing zone
            if (L.sort != null)
            {
                var sort = L.sort;
                float laneZ = F(sort.laneZ), north = F(sort.slotZNorth), south = F(sort.slotZSouth);
                foreach (var lane in sort.lanes)
                {
                    float spurX = F(lane.spurX);
                    float sx0 = spurX - 0.9f, sx1 = F(lane.bayXs[lane.bayXs.Length - 1]) + 0.9f;
                    // (at the hub a little lower than the repack bench's floor, which it meets: in one plane the two would flicker)
                    paint.Flat(sx1 - sx0, north - south + 1.4f, (sx0 + sx1) / 2, y - (L.hub ? 0.0038f : 0.003f), laneZ, "#d3d9df");
                    paint.Outline(sx0, south - 0.7f, sx1, north + 0.7f, 0.08f, YOf(wallBlue), wallBlue);
                    // (the hub's chute bank is the sorters' ground: no forklift lane into it)
                    if (!L.hub)
                    {
                        paint.Dashed(spurX, cz + 2.4f, spurX, laneZ, 0.07f, YOf(white), white, 0.9f, 0.9f);
                        paint.Dashed(spurX, laneZ, sx1 - 0.6f, laneZ, 0.07f, YOf(white), white, 0.9f, 0.9f);
                    }
                }
                foreach (var id in L.sortSlotIds)
                {
                    var sl = L.slots[id];
                    paint.Outline(F(sl.x) - 0.75f, F(sl.z) - 0.65f, F(sl.x) + 0.75f, F(sl.z) + 0.65f, 0.07f, YOf(floorLine), floorLine);
                }
                // where the sorters stand, along the north edge
                foreach (var st in L.sortStands) paint.Flat(0.9f, 0.7f, F(st.x), y - 0.002f, F(st.z), walkway);
                // the repack bench: its two positions on from the second lane, painted amber, and the sorter's stand
                if (L.repack != null && L.repackSlotIds.Count > 0)
                {
                    var rs = new List<SlotDef>();
                    foreach (var id in L.repackSlotIds) rs.Add(L.slots[id]);
                    double rlo = double.MaxValue, rhi = double.MinValue;
                    foreach (var r in rs)
                    {
                        rlo = Math.Min(rlo, r.x);
                        rhi = Math.Max(rhi, r.x);
                    }
                    float rx0 = F(rlo) - 0.95f, rx1 = F(rhi) + 0.95f, rz = F(rs[0].z);
                    paint.Flat(rx1 - rx0, 2.9f, (rx0 + rx1) / 2, y - 0.003f, rz - 0.1f, "#e8dcc0");
                    // (between the coloured lines and the white ones: it crosses the sort lane's blue outline)
                    paint.Outline(rx0, rz - 1.5f, rx1, rz + 1.3f, 0.08f, y + 0.0022f, "#c9a01c");
                    foreach (var r in rs) paint.Outline(F(r.x) - 0.75f, F(r.z) - 0.65f, F(r.x) + 0.75f, F(r.z) + 0.65f, 0.07f, YOf(floorLine), floorLine);
                    if (!L.hub) paint.Dashed(F(rs[0].x) - 1.6f, laneZ, F(rs[rs.Count - 1].x) + 0.3f, laneZ, 0.07f, YOf(white), white, 0.9f, 0.9f);
                    paint.Flat(0.9f, 0.7f, F(L.repack.stand.x), y - 0.002f, F(L.repack.stand.z), walkway);
                }
            }
            else paint.Outline(-14.9f, -34.3f, -6.9f, -29.6f, 0.08f, YOf(floorLine), floorLine);
            // the holding strip: a spur off the cross aisle and a lane east with the positions either side, in blue
            if (L.hold != null)
            {
                var hd = L.hold;
                float spurX = F(hd.spurX), laneZ = F(hd.laneZ), north = F(hd.slotZNorth), south = F(hd.slotZSouth);
                float hx0 = spurX - 0.9f, hx1 = F(hd.bayXs[hd.bayXs.Length - 1]) + 0.9f;
                paint.Flat(hx1 - hx0, south - north + 1.4f, (hx0 + hx1) / 2, y - 0.003f, laneZ, "#d6dde6");
                paint.Outline(hx0, north - 0.7f, hx1, south + 0.7f, 0.08f, YOf("#2554e8"), "#2554e8");
                paint.Dashed(spurX, cz - 2.4f, spurX, laneZ, 0.07f, YOf(white), white, 0.9f, 0.9f);
                paint.Dashed(spurX, laneZ, hx1 - 0.6f, laneZ, 0.07f, YOf(white), white, 0.9f, 0.9f);
                foreach (var id in L.holdSlotIds)
                {
                    var sl = L.slots[id];
                    paint.Outline(F(sl.x) - 0.75f, F(sl.z) - 0.65f, F(sl.x) + 0.75f, F(sl.z) + 0.65f, 0.07f, YOf(floorWhite), floorWhite);
                }
            }
            // the dispatch office's outline (by the sort lanes in the classic east hall; east of the repack bench at the hub)
            {
                var o = DispatchOffice(L);
                paint.Outline(F(o.x) - 3.5f, F(o.z) - 2.1f, F(o.x) + 1.5f, F(o.z) + 2.6f, 0.08f, YOf(floorLine), floorLine);
            }
            if (L.cold != null) paint.Dashed(F(L.cold.door.x), cz - 2.4f, F(L.cold.door.x), F(L.cold.door.z) + 0.6f, 0.07f, YOf(white), white, 0.9f, 0.9f);
            // the hazard hatch's stripes (the original drew this loop twice over, the same lines in the same place)
            for (int k = 0; k < 7; k++) paint.Line(hzx0 + 0.2f, -45.3f + k * 1.1f, hzx1 - 0.2f, -44.5f + k * 1.1f, 0.12f, YOf("#f2c230"), "#f2c230");
            // pedestrian walkways (green, white edges) and the break area by the staff door
            {
                float wz = F(WALK.corridorZ);
                var door = StaffDoor(L).@in;
                float doorX = F(door.x), doorZ = F(door.z);
                double wxLo = double.MaxValue;
                foreach (var kv in WalkGraphOf(L).nodes)
                    if (kv.Key.StartsWith("c:", StringComparison.Ordinal)) wxLo = Math.Min(wxLo, kv.Value.x);
                float wx0 = F(wxLo), wx1 = doorX + 0.4f;
                void Walkway(float ax, float az, float bx, float bz, float w = 0.8f)
                {
                    bool horiz = Mathf.Abs(az - bz) < 1e-3f;
                    float len = horiz ? Mathf.Abs(bx - ax) : Mathf.Abs(bz - az);
                    paint.Flat(horiz ? len : w, horiz ? w : len, (ax + bx) / 2, y - 0.002f, (az + bz) / 2, walkway);
                    float o = w / 2;
                    if (horiz)
                    {
                        paint.Line(ax, az - o, bx, bz - o, 0.06f, YOf(white), white);
                        paint.Line(ax, az + o, bx, bz + o, 0.06f, YOf(white), white);
                    }
                    else
                    {
                        paint.Line(ax - o, az, bx - o, bz, 0.06f, YOf(white), white);
                        paint.Line(ax + o, az, bx + o, bz, 0.06f, YOf(white), white);
                    }
                }
                if (wxLo < double.MaxValue) Walkway(wx0, wz, wx1, wz);
                Walkway(doorX, doorZ, doorX, wz);
                var northDocks = new List<DockDef>();
                foreach (var d in L.docks)
                {
                    if (d.side == DockSide.north) northDocks.Add(d);
                    else Walkway(F(d.x) + 4, wz, F(d.x) + 4, F(WALK.checkerZ) - 0.2f, 0.7f);
                }
                // the hub: up the east wall to the corridor behind the inbound doors, and along it to each door's checker spot
                if (northDocks.Count > 0)
                {
                    float ex = x1 - F(WALK.eastWalkDx), nz = z0 + F(WALK.northCorridorDz);
                    double westmost = double.MaxValue;
                    foreach (var d in northDocks) westmost = Math.Min(westmost, d.x + 4);
                    Walkway(ex, wz, ex, nz);
                    Walkway(F(westmost), nz, ex + 0.4f, nz);
                    foreach (var d in northDocks) Walkway(F(d.x) + 4, nz, F(d.x) + 4, F(d.wallZ) + 1.1f, 0.7f);
                }
                // zebra crossings over the main aisle to the forklift parking row
                foreach (var p in L.parkSpots)
                {
                    float x = Mathf.Min(F(p.x) + 1.25f, doorX);
                    for (int k = 0; k < 4; k++) paint.Flat(0.9f, 0.32f, x, y - 0.001f, cz + 0.95f - k * 0.65f, white);
                }
                // the break area's floor
                var ba = BreakAreaOf(L);
                float bx0 = F(ba.x0), bx1 = F(ba.x1), bz0 = F(ba.z0), bz1 = F(ba.z1);
                paint.Flat(bx1 - bx0, bz1 - bz0, (bx0 + bx1) / 2, y - 0.003f, (bz0 + bz1) / 2, "#d4d9de");
                paint.Outline(bx0, bz0, bx1, bz1, 0.07f, YOf(wallBlue), wallBlue);
            }
            if (paint.Empty) return;
            OwnedChild(staticRoot, "floor paint", paint.Build("floor paint"), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }
}
