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
        static void HubSolar(GeoBuilder r, SiteLayout L, float H, float hatchX)
        {
            const string panel = "#1f2d4d", frame = "#a9b4c6";
            const float tilt = 0.2f;
            double z0 = L.building.z0, z1 = L.building.z1, x1 = L.building.x1;
            var rows = new List<(float z, float xa, float xb)>();
            for (double z = z0 + 1.6; z < -46.6; z += 1.75) rows.Add(((float)z, 1.5f, hatchX - 1.4f));
            for (double z = -23.2; z < z1 - 3.4; z += 1.75) rows.Add(((float)z, 17.5f, (float)(x1 - 1.0)));
            foreach (var row in rows)
            {
                float len = row.xb - row.xa, mx = (row.xa + row.xb) / 2;
                r.Box(len, 0.05f, 1.15f, mx, H + 0.62f, row.z, panel, Opt(rx: tilt, top: 1.1f));
                for (double x = row.xa + 1.0; x < row.xb - 0.2; x += 1.0) r.Box(0.03f, 0.06f, 1.16f, (float)x, H + 0.625f, row.z, frame, Opt(rx: tilt));
                r.Box(len + 0.03f, 0.06f, 0.04f, mx, H + 0.62f + 0.11f, row.z - 0.56f, frame, Opt(rx: tilt));
                foreach (float fx in new[] { row.xa + 0.3f, mx, row.xb - 0.3f })
                    foreach (float dz in new[] { -0.4f, 0.4f }) r.Block(0.06f, 0.38f - dz * 0.25f, 0.06f, fx, H + 0.25f, row.z + dz, frame);
            }
        }

        /// <summary>
        /// The parcel hub's steel frame inside: the portal frames' columns on the inside face of every wall (an I-section
        /// with its haunch under the eaves), each with a yellow guard at its foot and a fire extinguisher with its sign on
        /// every other one, and the green fire exit sign over the staff door. On each wall's details, so they go with the
        /// wall when it is cut away. A column that would stand in a walkway's or a forklift's way moves a metre along, or is
        /// left out. (The classic building's walls have its east hall, cold room and office against them, and keep their
        /// plain inside.)
        /// </summary>
        void BuildHubFrame(SiteLayout L)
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
                var g = new GeoBuilder();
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
                        g.Cyl(0.085f, 0.085f, 0.46f, 10, (float)e.x, (float)(fy + 1.25), (float)e.z, "#d0342c");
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
                if (!g.Empty) OwnedChild(run.ws.details, "steel frame", g.Build($"steel frame {run.ws.side}"), VertexMaterial());
            }
        }
    }
}
