using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using WareFlow.Sim;
using WareFlow.Sim.Layout;
using static WareFlow.Game.P;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The parts of the warehouse's shell the original `render/layers/warehouse.ts` draws for the parcel hub, and the roof
    /// as it lifts: the hub's steel portal frames inside (a column on the inside face of every wall, a yellow guard at its
    /// foot and a fire extinguisher on every other one, the green fire exit sign over the staff door), the solar array
    /// over the east half of the hub's roof, and the roof fading out while the cutaway lifts it (the original's
    /// roofFadeMat: solid while it is on, see-through while it lifts).
    /// </summary>
    public sealed partial class WorldView
    {
        static Material roofFadeMat, fenceMeshMat;
        MeshRenderer roofRenderer;
        /// <summary>The soft shadows on the roof (round its plant, hatch, vents and skylights): hidden while the roof fades.</summary>
        GameObject roofContact;

        /// <summary>
        /// The vertex-coloured material made see-through (the tint's alpha is its opacity): blended over what is behind in
        /// the Transparent queue, writing depth only where the caller says.
        /// </summary>
        static Material SeeThroughMaterial(string name, float smoothness, float metallic, float opacity, bool depthWrite)
        {
            var m = MakeVertexMaterial(name, smoothness, metallic);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", depthWrite ? 1 : 0);
            m.SetColor("_BaseColor", new Color(1, 1, 1, opacity));
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)RenderQueue.Transparent;
            return m;
        }

        /// <summary>The roof while it lifts away and fades: the roof's own surface, see-through (a material of its own, as in the original).</summary>
        static Material RoofFadeMaterial() => roofFadeMat != null ? roofFadeMat : roofFadeMat = SeeThroughMaterial("WareFlow roof fading", 0.38f, 0.18f, 1, true);

        /// <summary>The fence's mesh panels: pale and mostly see-through (the original's 0.32 opacity, writing no depth).</summary>
        static Material FenceMeshMaterial() => fenceMeshMat != null ? fenceMeshMat : fenceMeshMat = SeeThroughMaterial("WareFlow fence mesh", 0.3f, 0, 0.32f, false);

        /// <summary>
        /// The roof as the cutaway lifts it: solid while it is on (it hides the interior), see-through while it lifts, as
        /// clear as it is lifted, and writing depth only for the first half of the way.
        /// </summary>
        void FadeRoof(float cut)
        {
            if (roofRenderer == null) return;
            // (its contact shadows are drawn over it, so they would not fade with it: off as soon as it starts to lift)
            if (roofContact != null && roofContact.activeSelf != cut <= 0.01f) roofContact.SetActive(cut <= 0.01f);
            var want = cut > 0.01f ? RoofFadeMaterial() : RoofMaterial();
            if (roofRenderer.sharedMaterial != want) roofRenderer.sharedMaterial = want;
            if (want != roofFadeMat) return;
            roofFadeMat.SetColor("_BaseColor", new Color(1, 1, 1, 1 - cut));
            roofFadeMat.SetFloat("_ZWrite", cut < 0.5f ? 1 : 0);
        }

        /// <summary>
        /// The parcel hub's solar array: rows of panels on low frames over the east half of the roof, tilted to the south,
        /// in the bands either side of the skylights (clear of the HVAC units, the vents and the roof hatch). Part of the
        /// roof's mesh, so it lifts and fades with it.
        /// </summary>
        /// <summary>The solar array's rows (each at z from xa to xb), for the panels and to keep the roof's walkways off them.</summary>
        static List<(float z, float xa, float xb)> HubSolarRows(SiteLayout L, float hatchX)
        {
            double z0 = L.building.z0, z1 = L.building.z1, x1 = L.building.x1;
            var rows = new List<(float z, float xa, float xb)>();
            for (double z = z0 + 1.6; z < -46.6; z += 1.75) rows.Add(((float)z, 1.5f, hatchX - 1.4f));
            for (double z = -23.2; z < z1 - 3.4; z += 1.75) rows.Add(((float)z, 17.5f, (float)(x1 - 1.0)));
            return rows;
        }

        static void HubSolar(GeoBuilder r, SiteLayout L, float H, float hatchX)
        {
            const string panel = "#1f2d4d", frame = "#a9b4c6";
            const float tilt = 0.2f;
            foreach (var row in HubSolarRows(L, hatchX))
            {
                float len = row.xb - row.xa, mx = (row.xa + row.xb) / 2;
                // (glass: glossy, so the sky shows in it)
                r.Box(len, 0.05f, 1.15f, mx, H + 0.62f, row.z, panel, Opt(rx: tilt, top: 1.1f, gloss: 0.85f));
                for (double x = row.xa + 1.0; x < row.xb - 0.2; x += 1.0) r.Box(0.03f, 0.06f, 1.16f, (float)x, H + 0.625f, row.z, frame, Opt(rx: tilt));
                r.Box(len + 0.03f, 0.06f, 0.04f, mx, H + 0.62f + 0.11f, row.z - 0.56f, frame, Opt(rx: tilt));
                foreach (float fx in new[] { row.xa + 0.3f, mx, row.xb - 0.3f })
                    foreach (float dz in new[] { -0.4f, 0.4f }) r.Block(0.06f, 0.38f - dz * 0.25f, 0.06f, fx, H + 0.25f, row.z + dz, frame);
            }
        }

        /// <summary>
        /// The parcel hub's steel frame inside: the portal frames' columns on the inside face of every wall (an I-section
        /// with its haunch under the eaves), each with a yellow guard at its foot and a fire extinguisher with its sign on
        /// every other one, and the green fire exit sign over the staff door. Into each wall's fittings (`fit`), so they go
        /// with the wall when it is cut away. A column that would stand in a walkway's or a forklift's way moves a metre
        /// along, or is left out. (The classic building's walls get their kick wall and lamps instead: ClassicInnerWalls.)
        /// </summary>
        void BuildHubFrame(SiteLayout L, Func<WallSideId, GeoBuilder> fit, int detail)
        {
            Wall Side(WallSideId id) => walls.Find(w => w.side == id);
            double x0 = L.building.x0, x1 = L.building.x1, z0 = L.building.z0, z1 = L.building.z1;
            double T = BUILDING.wall, H = BUILDING.height, fy = FLOOR_Y;
            var pitXs = new List<double>();
            var pitXsN = new List<double>();
            foreach (var d in L.docks) (d.side == DockSide.north ? pitXsN : pitXs).Add(d.x);
            var chargerZs = new List<double>();
            foreach (var c in L.chargers) chargerZs.Add(c.z);
            var door = Walkways.StaffDoor(L).@in;
            var east = Side(WallSideId.E);
            var runs = new (Wall ws, bool alongX, double at, int inward, double from, double to, Func<double, bool> skip)[]
            {
                (Side(WallSideId.S), true, z1, -1, x0, x1, v => pitXs.Exists(d => Math.Abs(v - d) < 2.6)),
                (Side(WallSideId.N), true, z0, 1, x0, x1, v => pitXsN.Exists(d => Math.Abs(v - d) < 2.6)),
                (Side(WallSideId.W), false, x0, 1, z0, z1, v => chargerZs.Exists(c => Math.Abs(v - c) < 1.0)),
                (east, false, x1, -1, z0, z1, v => Math.Abs(v - door.z) < 1.6),
            };
            double top = H - COPING - 0.05;
            int count = 0;
            foreach (var run in runs)
            {
                if (run.ws == null) continue;
                var g = fit(run.ws.side);
                for (double v = run.from + 5; v < run.to - 2.5; v += 7.5)
                {
                    double? found = null;
                    foreach (double c in new[] { v, v + 1, v - 1 })
                    {
                        if (run.skip(c)) continue;
                        double fx = run.alongX ? c : run.at + run.inward * (T / 2 + 0.5);
                        double fz = run.alongX ? run.at + run.inward * (T / 2 + 0.5) : c;
                        if (FloorClear(L, fx, fz, 0.1))
                        {
                            found = c;
                            break;
                        }
                    }
                    if (found == null) continue;
                    double at = found.Value;
                    double face = run.at + run.inward * (T / 2);
                    double cc = face + run.inward * 0.15;
                    // in the wall's own frame: `u` along it, `n` into the hall
                    (double x, double z) Put(double u, double n) => run.alongX ? (at + u, cc + run.inward * n) : (cc + run.inward * n, at + u);
                    void BlockAt(double lu, double h, double ln, double u, double n, double y, string color, float ao = 0)
                    {
                        var p = Put(u, n);
                        double w = run.alongX ? lu : ln, d = run.alongX ? ln : lu;
                        g.Block((float)w, (float)h, (float)d, (float)p.x, (float)y, (float)p.z, color, Opt(ao: ao));
                    }
                    // an I-section: the flanges along the wall's face and the web between them, the haunch under the eaves
                    foreach (double fn in new[] { -0.13, 0.13 }) BlockAt(0.3, top - fy, 0.035, 0, fn, fy, "#7f8b9c", 0.85f);
                    BlockAt(0.03, top - fy, 0.22, 0, 0, fy, "#6f7a8b");
                    BlockAt(0.3, 0.35, 0.6, 0, 0.15, top - 0.45, "#7f8b9c");
                    // the guard at its foot, yellow with two black bands
                    BlockAt(0.46, 0.9, 0.42, 0, 0, fy, hazard, 0.85f);
                    foreach (double by in new[] { 0.28, 0.62 }) BlockAt(0.47, 0.1, 0.43, 0, 0, fy + by, hazardDark);
                    if (count++ % 2 == 0)
                    {
                        // a fire extinguisher on its bracket on the column's face into the hall, its sign above it
                        var e = Put(0, 0.36);
                        g.Cyl(0.085f, 0.085f, 0.46f, Seg(10, detail), (float)e.x, (float)(fy + 1.25), (float)e.z, "#d0342c");
                        g.Cyl(0.03f, 0.03f, 0.08f, 6, (float)e.x, (float)(fy + 1.52), (float)e.z, "#2b2f3a");
                        BlockAt(0.26, 0.26, 0.02, 0, 0.17, fy + 1.97, "#d0342c");
                    }
                }
                if (run.ws == east)
                {
                    // the fire exit sign over the staff door, inside
                    g.Box(0.04f, 0.22f, 0.6f, (float)(x1 - T / 2 - 0.03), (float)(fy + 2.55), (float)door.z, "#1f9d62");
                    g.Box(0.02f, 0.12f, 0.42f, (float)(x1 - T / 2 - 0.055), (float)(fy + 2.55), (float)door.z, "#e9fff3");
                }
            }
        }

        /// <summary>
        /// The roof's walkways, from the hatch (`start`, just beside it) to each HVAC unit in `units` (nearest first): a
        /// search over a half-metre grid between (x0, z0) and (x1, z1) round what is `blocked` (skylights, plant, vents,
        /// the hatch, the roundel, the solar rows), preferring straight runs and the walkway already laid, so the units
        /// share a trunk; drawn as yellow pads a metre long on the ribs at height y. Built once with the roof.
        /// </summary>
        static void RoofWalkways(GeoBuilder r, float x0, float z0, float x1, float z1, List<(float x0, float z0, float x1, float z1)> blocked,
            (float x, float z) start, List<(float x, float z)> units, float y)
        {
            const float CELL = 0.5f;
            int nx = Mathf.FloorToInt((x1 - x0) / CELL), nz = Mathf.FloorToInt((z1 - z0) / CELL);
            if (nx < 2 || nz < 2 || units.Count == 0) return;
            float Cx(int i) => x0 + (i + 0.5f) * CELL;
            float Cz(int j) => z0 + (j + 0.5f) * CELL;
            var wall = new bool[nx * nz];
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    float x = Cx(i), z = Cz(j);
                    foreach (var b in blocked)
                        if (x >= b.x0 && x <= b.x1 && z >= b.z0 && z <= b.z1)
                        {
                            wall[j * nx + i] = true;
                            break;
                        }
                }
            int si = Mathf.FloorToInt((start.x - x0) / CELL), sj = Mathf.FloorToInt((start.z - z0) / CELL);
            if (si < 0 || sj < 0 || si >= nx || sj >= nz || wall[sj * nx + si]) return;
            // the walkway so far, per cell: 1 runs along x, 2 along z (3 both, at a corner)
            var walk = new byte[nx * nz];
            // the search's states: a cell and the way it was entered (0 along x, 1 along z), so turning can cost more
            var cost = new float[nx * nz * 2];
            var from = new int[nx * nz * 2];
            var heap = new List<(float c, int s)>();
            void Push(int st, float c)
            {
                heap.Add((c, st));
                for (int k = heap.Count - 1; k > 0;)
                {
                    int p = (k - 1) / 2;
                    if (heap[p].c <= heap[k].c) break;
                    (heap[p], heap[k]) = (heap[k], heap[p]);
                    k = p;
                }
            }
            (float c, int s) Pop()
            {
                var top = heap[0];
                heap[0] = heap[heap.Count - 1];
                heap.RemoveAt(heap.Count - 1);
                for (int k = 0; ;)
                {
                    int a = 2 * k + 1, b = a + 1, m = k;
                    if (a < heap.Count && heap[a].c < heap[m].c) m = a;
                    if (b < heap.Count && heap[b].c < heap[m].c) m = b;
                    if (m == k) break;
                    (heap[m], heap[k]) = (heap[k], heap[m]);
                    k = m;
                }
                return top;
            }
            bool laid = false;
            foreach (var u in units)
            {
                for (int k = 0; k < cost.Length; k++)
                {
                    cost[k] = float.MaxValue;
                    from[k] = -1;
                }
                heap.Clear();
                // from every cell walked so far (or the hatch), either way
                for (int c = 0; c < walk.Length; c++)
                {
                    if (laid ? walk[c] == 0 : c != sj * nx + si) continue;
                    for (int dd = 0; dd < 2; dd++)
                    {
                        cost[c * 2 + dd] = 0;
                        Push(c * 2 + dd, 0);
                    }
                }
                int found = -1;
                while (heap.Count > 0)
                {
                    var (c, st) = Pop();
                    if (c > cost[st]) continue;
                    int cell = st / 2, dir = st % 2, ci = cell % nx, cj = cell / nx;
                    // reached: a free cell beside the unit
                    if (Mathf.Abs(Cx(ci) - u.x) <= 2.2f && Mathf.Abs(Cz(cj) - u.z) <= 1.8f)
                    {
                        found = st;
                        break;
                    }
                    for (int m = 0; m < 4; m++)
                    {
                        int di = m == 0 ? 1 : m == 1 ? -1 : 0, dj = m == 2 ? 1 : m == 3 ? -1 : 0;
                        int ni = ci + di, nj = cj + dj;
                        if (ni < 0 || nj < 0 || ni >= nx || nj >= nz) continue;
                        int ncell = nj * nx + ni;
                        if (wall[ncell]) continue;
                        int ndir = di != 0 ? 0 : 1;
                        float nc = c + (walk[ncell] != 0 ? 0.35f : 1) + (ndir != dir ? 2.5f : 0);
                        int ns = ncell * 2 + ndir;
                        if (nc < cost[ns])
                        {
                            cost[ns] = nc;
                            from[ns] = st;
                            Push(ns, nc);
                        }
                    }
                }
                if (found < 0) continue;
                // lay it, back to where it left the walkway (or the hatch)
                for (int st = found; from[st] >= 0; st = from[st])
                {
                    int a = st / 2, b = from[st] / 2;
                    byte flag = (byte)(a % nx != b % nx ? 1 : 2);
                    walk[a] |= flag;
                    walk[b] |= flag;
                    laid = true;
                }
            }
            if (!laid) return;
            // the pads: a metre long with half a metre between, along each straight run (at least two cells long)
            const string pad = "#e2b53a";
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx;)
                {
                    if ((walk[j * nx + i] & 1) == 0) { i++; continue; }
                    int i0 = i;
                    while (i < nx && (walk[j * nx + i] & 1) != 0) i++;
                    if (i - i0 >= 2) r.Dashed(Cx(i0) - CELL / 2, Cz(j), Cx(i - 1) + CELL / 2, Cz(j), CELL, y, pad, 1.0f, 0.5f);
                }
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz;)
                {
                    if ((walk[j * nx + i] & 2) == 0) { j++; continue; }
                    int j0 = j;
                    while (j < nz && (walk[j * nx + i] & 2) != 0) j++;
                    if (j - j0 >= 2) r.Dashed(Cx(i), Cz(j0) - CELL / 2, Cx(i), Cz(j - 1) + CELL / 2, CELL, y, pad, 1.0f, 0.5f);
                }
        }

        /// <summary>
        /// The classic building's walls inside, which the cutaway shows (the walls facing away from the camera stay up): a
        /// concrete kick wall 1.2 m high with a pale liner band over it, a yellow line on the floor at its foot, and a lamp
        /// on a bracket every eight metres or so that glows after dark. Clear of the dock doors, the staff door and the
        /// break area, the chargers and the hazard cage, the cold room and the dispatch office, and of the end the
        /// company has not grown into. Into each wall's fittings (`fit`), so they go with the wall when it is cut away.
        /// </summary>
        void ClassicInnerWalls(SiteLayout L, GameState s, Func<WallSideId, GeoBuilder> fit, float edge, int detail)
        {
            float x0 = F(L.building.x0), x1 = F(L.building.x1), z0 = F(L.building.z0), z1 = F(L.building.z1);
            float T = F(BUILDING.wall), fy = F(FLOOR_Y), DW = F(DOOR_WIDTH);
            bool partial = edge < x1 - 0.01f;
            float ix0 = x0 + T / 2, ix1 = (partial ? edge - 0.5f : x1 - T / 2), iz0 = z0 + T / 2, iz1 = z1 - T / 2;
            var kick = Opt(ao: 0.85f, vary: 0.03f);
            var liner = Opt(vary: 0.015f);
            var lampOpt = Opt(glow: 1);
            // one stretch along a wall's inside face from u0 to u1 (`alongX` for the north and south walls), `face` the
            // face's plan coordinate, `inward` the way into the hall
            void Run(GeoBuilder g, bool alongX, float face, int inward, float u0, float u1)
            {
                float len = u1 - u0;
                if (len < 0.8f) return;
                float mid = (u0 + u1) / 2;
                void Slab(float thick, float h, float y, string colour, GeoBuilder.PartOpts o)
                {
                    float n = face + inward * thick / 2;
                    if (alongX) g.Block(len, h, thick, mid, y, n, colour, o);
                    else g.Block(thick, h, len, n, y, mid, colour, o);
                }
                // (the side walls' kick wall 3 mm lower, so where two meet in a corner their tops, toned apart, never share a plane)
                float kickH = alongX ? 1.2f : 1.197f;
                Slab(0.15f, kickH, fy, "#a9aca8", kick);
                Slab(0.02f, 1.8f, fy + kickH, "#eef0ef", liner);
                float lineN = face + inward * 0.4f;
                if (alongX) g.Line(u0 + 0.2f, lineN, u1 - 0.2f, lineN, 0.1f, fy + 0.019f, floorLine);
                else g.Line(lineN, u0 + 0.2f, lineN, u1 - 0.2f, 0.1f, fy + 0.019f, floorLine);
                if (len < 3) return;
                int n2 = Mathf.Max(1, Mathf.RoundToInt(len / 8));
                float ly = fy + 4.6f, bn = face + inward * 0.15f, hn = face + inward * 0.33f;
                for (int k = 0; k < n2; k++)
                {
                    float u = u0 + len * (k + 0.5f) / n2;
                    if (alongX)
                    {
                        g.Box(0.08f, 0.08f, 0.3f, u, ly + 0.12f, bn, "#7d858e");
                        g.Box(0.5f, 0.12f, 0.26f, u, ly, hn, "#f2efe4", lampOpt);
                    }
                    else
                    {
                        g.Box(0.3f, 0.08f, 0.08f, bn, ly + 0.12f, u, "#7d858e");
                        g.Box(0.26f, 0.12f, 0.5f, hn, ly, u, "#f2efe4", lampOpt);
                    }
                }
            }
            void Runs(WallSideId side, bool alongX, float face, int inward, List<(float a, float b)> stretches)
            {
                var g = fit(side);
                foreach (var (a, b) in stretches) Run(g, alongX, face, inward, a, b);
            }
            // the dock wall between its doors
            var doorXs = new List<float>();
            foreach (var d in L.docks) if (d.side != DockSide.north) doorXs.Add(F(d.x));
            doorXs.Sort();
            Runs(WallSideId.S, true, iz1, -1, GapsBetween(ix0, ix1, doorXs, DW + 1.2f));
            // the north wall east of the hazard cage, short of the cold room
            float hazardX1 = F(INTERIOR.chargerLaneX) - 0.9f, hazardZ1 = -38.0f;
            var north = new List<(float a, float b)> { (hazardX1 + 0.5f, ix1) };
            if (L.cold != null) north = GapsBetween(hazardX1 + 0.5f, ix1, new List<float> { F(L.cold.room.x0 + L.cold.room.x1) / 2 }, F(L.cold.room.x1 - L.cold.room.x0) + 1.2f);
            // (with a doorway for each fire exit: WorldHallKit)
            Runs(WallSideId.N, true, iz0, 1, CutFireExits(L, WallSideId.N, north));
            // the west wall south of the hazard cage, between the chargers
            var chargerZs = new List<float>();
            foreach (var c in L.chargers) chargerZs.Add(F(c.z));
            chargerZs.Sort();
            Runs(WallSideId.W, false, ix0, 1, CutFireExits(L, WallSideId.W, GapsBetween(hazardZ1 + 0.5f, iz1, chargerZs, 1.9f)));
            // the east wall, only once the whole building is the company's: clear of the cold room against it, the
            // dispatch office beside it and the break area by the staff door
            if (!partial)
            {
                var office = DispatchOffice(L);
                var ba = Walkways.BreakAreaOf(L);
                float coldEnd = L.cold != null && F(L.cold.room.x1) > x1 - T / 2 - 1.0f ? F(L.cold.door.z) + 1.0f : iz0;
                var east = new List<(float a, float b)>();
                float oz0 = F(office.z) - 2.0f, oz1 = F(office.z) + 2.0f, bz0 = F(ba.z0) - 0.5f;
                if (oz0 > coldEnd) east.Add((coldEnd, oz0));
                if (bz0 > oz1) east.Add((Mathf.Max(oz1, coldEnd), bz0));
                Runs(WallSideId.E, false, ix1, -1, east);
            }
        }
    }
}
