using System.Collections.Generic;
using UnityEngine;
using static WareFlow.Game.P;

namespace WareFlow.Game
{
    /// <summary>
    /// The insides of the cabs (real-world pass 8, November 2026): with the windows see-through, a lorry, a van, the yard
    /// tractor, a car or a bus shows what a real one does through its glass: the dash with the instruments lit while the
    /// engine runs, the steering wheel on its column, the seats with their head restraints, the lining under the roof, a
    /// sleeper cab's curtain drawn behind the seats, and the driver at the wheel (WorldCabs). The insides are built in a
    /// mesh of their own, drawn with the people's material (out of the weather: no rain or snow on a dashboard), and the
    /// glass in another, drawn see-through.
    /// </summary>
    public static partial class VehicleModels
    {
        /// <summary>Where a seated driver's hands are from their hips (m: forward, up), as WorldPeople's driver pose holds them: the wheel's rim goes there.</summary>
        public static readonly Vector2 DRIVER_HANDS = new Vector2(0.5f, 0.29f);
        /// <summary>The steering wheel's radius: the hands hold it at a quarter to three, the shoulders' width apart.</summary>
        public const float WHEEL_RIM = 0.2f;

        const string CAB_FLOOR = "#4f545b", CAB_LINING = "#b4b9bf", CAB_DASH = "#3a3f47", CAB_SEAT = "#4a505b", CAB_BACK = "#666c75",
            CURTAIN = "#4a5a80", RIM = "#1b1d22", PAPER = "#eef0f2", DIALS = "#9fd6ff";
        /// <summary>The instruments' glow while the engine runs (on the lamps' lit mesh).</summary>
        const float DIAL_GLOW = 0.35f;

        static GeoBuilder.PartOpts IO(Surface surface, float rz = 0, float gloss = 0) => new GeoBuilder.PartOpts { rz = rz, gloss = gloss, surface = surface };

        static readonly Dictionary<string, (Mesh glass, Mesh inside)> cabPartsCache = new Dictionary<string, (Mesh, Mesh)>();

        /// <summary>A cab's glass and inside made into meshes (shared by every truck of its kind at this detail) and its seat in Unity's frame.</summary>
        static void CabParts(TruckMeshes o, string key, GeoBuilder glass, GeoBuilder inside, Vector3 seat)
        {
            if (!cabPartsCache.TryGetValue(key, out var hit) || hit.glass == null || hit.inside == null)
                cabPartsCache[key] = hit = (glass.Build($"cab glass {key}"), inside.Build($"cab inside {key}", true));
            o.glass = hit.glass;
            o.interior = hit.inside;
            o.seat = new Vector3(seat.x, seat.y, -seat.z);
        }

        /// <summary>
        /// A steering wheel centred at (x, y, z) (the original's frame), its rim `r` round, leaning back towards the driver by
        /// `tilt` from flat (a lorry's lies flatter than a car's): the rim, the hub with its three spokes, and the column down
        /// and forward into the dash.
        /// </summary>
        internal static void SteeringWheel(GeoBuilder g, float x, float y, float z, float r, float tilt)
        {
            var ring = new List<Vector2>();
            const float tube = 0.017f;
            for (int i = 0; i <= 8; i++)
            {
                float a = i * Mathf.PI * 2 / 8;
                ring.Add(new Vector2(r + tube * Mathf.Cos(a), tube * Mathf.Sin(a)));
            }
            g.Lathe(ring, fine ? 18 : 12, x, y, z, RIM, IO(Surface.Rubber, tilt, 0.25f));
            g.Cyl(0.05f, 0.055f, 0.045f, 10, x, y, z, CAB_DASH, IO(Surface.Plastic, tilt));
            float c = Mathf.Cos(tilt), s = Mathf.Sin(tilt);
            // the spokes: across to quarter to three, and down to the rim's foot (nearest the driver)
            g.Box(0.035f, 0.014f, 2 * r - 0.02f, x, y, z, CAB_DASH, IO(Surface.Plastic, tilt));
            g.Box(r - 0.02f, 0.014f, 0.035f, x - (r / 2) * c, y - (r / 2) * s, z, CAB_DASH, IO(Surface.Plastic, tilt));
            // the column, along the wheel's axis away from the driver
            g.Cyl(0.032f, 0.038f, 0.4f, 8, x + 0.21f * s, y - 0.21f * c, z, CAB_DASH, IO(Surface.Plastic, tilt));
        }

        /// <summary>A seat's back and head restraint behind hips at (x, y, z), leaning back a touch (the cushion is under the cab's floor, out of sight).</summary>
        internal static void SeatBack(GeoBuilder g, float x, float y, float z, float width = 0.5f)
        {
            g.Box(0.11f, 0.74f, width, x - 0.2f, y + 0.33f, z, CAB_SEAT, IO(Surface.Fabric, 0.1f));
            g.Box(0.1f, 0.2f, width * 0.56f, x - 0.26f, y + 0.8f, z, CAB_SEAT, IO(Surface.Fabric, 0.1f));
        }

        /// <summary>
        /// A lorry's or a van's cab inside (Cab): the floor at the windows' foot from the dash back to the cab's back
        /// (`back`), the lining under the roof (to `roofFront`), the dash across under the screen (its front at
        /// `dashFront`) with the instruments' hood before the driver and the paperwork on the passenger's side, the wheel,
        /// both seats, and across the back a sleeper's curtain (`sleeper`) or a day cab's panel. `hip` is the driver's.
        /// </summary>
        static void CabInside(GeoBuilder g, LampSet lamps, float dashFront, float roofFront, float back, float width, float yS, float yT, Vector3 hip, bool sleeper, float tilt)
        {
            float hw = width / 2;
            g.Box(dashFront - back, 0.008f, width - 0.14f, (dashFront + back) / 2, yS + 0.004f, 0, CAB_FLOOR, IO(Surface.Rubber));
            g.Box(roofFront - back, 0.01f, width - 0.18f, (roofFront + back) / 2, yT - 0.007f, 0, CAB_LINING, IO(Surface.Fabric));
            const float dashH = 0.16f, dashD = 0.42f;
            float dashBack = dashFront - dashD;
            g.Box(dashD, dashH, width - 0.2f, dashFront - dashD / 2, yS + dashH / 2, 0, CAB_DASH, IO(Surface.Plastic));
            g.Box(0.16f, 0.09f, 0.44f, dashBack + 0.06f, yS + dashH + 0.04f, hip.z, CAB_DASH, IO(Surface.Plastic));
            lamps.Box(0.006f, 0.05f, 0.32f, dashBack - 0.023f, yS + dashH + 0.035f, hip.z, DIALS, DIAL_GLOW);
            g.Box(0.24f, 0.012f, 0.32f, dashFront - 0.17f, yS + dashH + 0.006f, -hip.z, PAPER, IO(Surface.Cardboard));
            SteeringWheel(g, hip.x + DRIVER_HANDS.x, hip.y + DRIVER_HANDS.y, hip.z, WHEEL_RIM, tilt);
            SeatBack(g, hip.x, hip.y, hip.z);
            SeatBack(g, hip.x, hip.y, -hip.z);
            float bh = yT - yS - 0.02f, by = (yS + yT) / 2;
            if (sleeper)
            {
                // the bunk's curtain drawn across behind the seats, hanging in folds
                const int folds = 8;
                float fw = (width - 0.24f) / folds;
                for (int k = 0; k < folds; k++)
                    g.Box(0.03f, bh, fw + 0.012f, back + 0.022f + (k % 2) * 0.022f, by, -hw + 0.12f + (k + 0.5f) * fw, k % 2 == 0 ? CURTAIN : Shade(CURTAIN, 0.82), IO(Surface.Fabric));
            }
            else g.Box(0.02f, bh, width - 0.14f, back + 0.012f, by, 0, CAB_BACK, IO(Surface.Plastic));
        }

        /// <summary>
        /// The yard tractor's cab inside (its glasshouse over the waist rail, between cx0 and cx1, centred 0.6 m to the
        /// right): the floor on the rail, the lining under the roof, a short dash under the front pane with its dials, the
        /// wheel lying nearly flat as a terminal tractor's does, and the seat. Returns the driver's hips (original frame).
        /// </summary>
        static Vector3 TractorInside(GeoBuilder g, LampSet lamps, float cx0, float cx1)
        {
            float ccx = (cx0 + cx1) / 2, cl = cx0 - cx1;
            const float z = 0.6f;
            g.Box(cl - 0.1f, 0.008f, 0.98f, ccx, 1.726f, z, CAB_FLOOR, IO(Surface.Rubber));
            g.Box(cl - 0.1f, 0.01f, 0.98f, ccx, 2.792f, z, CAB_LINING, IO(Surface.Fabric));
            g.Box(0.3f, 0.14f, 0.9f, cx0 - 0.2f, 1.79f, z, CAB_DASH, IO(Surface.Plastic));
            lamps.Box(0.006f, 0.05f, 0.26f, cx0 - 0.353f, 1.83f, z, DIALS, DIAL_GLOW);
            var hip = new Vector3(cx0 - 0.03f - 0.38f - DRIVER_HANDS.x, 1.55f, z);
            SteeringWheel(g, hip.x + DRIVER_HANDS.x, hip.y + DRIVER_HANDS.y, z, WHEEL_RIM, 0.5f);
            SeatBack(g, hip.x, hip.y, z);
            return hip;
        }

        /// <summary>
        /// A one-mesh vehicle (the road's traffic, the gritter) in three submeshes: its body (the vehicle material), its
        /// cab's inside and driver (the people's material, out of the weather) and its glass (see-through). Any of them may
        /// be empty. The parts are copied as they are (positions, normals, colours and the surface kinds in UV0).
        /// </summary>
        public static Mesh Submeshes(string name, Mesh body, Mesh inside, Mesh glass)
        {
            var parts = new[] { body, inside, glass };
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var c = new List<Color>();
            var uv = new List<Vector2>();
            var tris = new List<int>[3];
            var tv = new List<Vector3>();
            var tn = new List<Vector3>();
            var tc = new List<Color>();
            var tu = new List<Vector2>();
            for (int p = 0; p < 3; p++)
            {
                tris[p] = new List<int>();
                var m = parts[p];
                if (m == null || m.vertexCount == 0) continue;
                int off = v.Count;
                m.GetVertices(tv);
                m.GetNormals(tn);
                m.GetColors(tc);
                m.GetUVs(0, tu);
                v.AddRange(tv);
                n.AddRange(tn.Count == tv.Count ? tn : new List<Vector3>(new Vector3[tv.Count]));
                c.AddRange(tc.Count == tv.Count ? tc : new List<Color>(System.Linq.Enumerable.Repeat(Color.white, tv.Count)));
                uv.AddRange(tu.Count == tv.Count ? tu : new List<Vector2>(new Vector2[tv.Count]));
                for (int s = 0; s < m.subMeshCount; s++)
                    foreach (int i in m.GetTriangles(s)) tris[p].Add(i + off);
            }
            var mesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(v);
            mesh.SetNormals(n);
            mesh.SetColors(c);
            mesh.SetUVs(0, uv);
            mesh.subMeshCount = 3;
            for (int p = 0; p < 3; p++) mesh.SetTriangles(tris[p], p, false);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Parts (each a mesh placed by its matrix) made into one mesh, or null for none.</summary>
        public static Mesh Merged(List<CombineInstance> parts, string name)
        {
            if (parts.Count == 0) return null;
            var m = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.CombineMeshes(parts.ToArray(), true, true);
            return m;
        }

        /// <summary>Let go of a mesh built only to be copied (Submeshes).</summary>
        public static void Drop(Mesh m) => DropMesh(m);

        /// <summary>
        /// Where an artic's air and electrical lines leave the tractor (the top of their post on the catwalk) and where they
        /// plug into the trailer's front (Unity's frames of the tractor's shell and of the trailer, the trailer's from its kingpin).
        /// </summary>
        public static readonly Vector3 AIRLINE_POST = new Vector3(-1.84f, 2.22f, 0.1f), AIRLINE_SOCKET = new Vector3(1.265f, 1.62f, 0.28f);

        static Mesh airLines;

        /// <summary>
        /// An artic's air lines (real-world pass 8), built along +x from 0 to 1 to be stretched between the tractor and the
        /// trailer: the red emergency line, the yellow service line and the black electrical lead, each coiled ("suzies"),
        /// side by side, with their couplings at the trailer's end.
        /// </summary>
        public static Mesh AirLines()
        {
            if (airLines != null) return airLines;
            var b = new GeoBuilder { surface = Surface.Rubber };
            string[] cols = { "#c8262c", "#e8c020", "#202227" };
            const int turns = 9, per = 6;
            for (int k = 0; k < 3; k++)
            {
                float z0 = (k - 1) * 0.085f;
                var prev = Vector3.zero;
                for (int i = 0; i <= turns * per; i++)
                {
                    float u = (float)i / (turns * per);
                    float a = i * Mathf.PI * 2 / per + k;
                    var p = new Vector3(u, 0.04f * Mathf.Sin(a), z0 + 0.04f * Mathf.Cos(a));
                    if (i > 0)
                    {
                        var d = p - prev;
                        float len = d.magnitude;
                        d /= len;
                        var mid = (p + prev) / 2;
                        b.Box(len + 0.004f, 0.012f, 0.012f, mid.x, mid.y, mid.z, cols[k], new GeoBuilder.PartOpts { ry = Mathf.Atan2(-d.z, d.x), rz = Mathf.Asin(Mathf.Clamp(d.y, -1, 1)), gloss = 0.3f });
                    }
                    prev = p;
                }
                b.Box(0.06f, 0.05f, 0.05f, 0.97f, 0, z0, k == 2 ? "#202227" : "#8c939e", new GeoBuilder.PartOpts { surface = Surface.Metal });
            }
            return airLines = b.Build("air lines");
        }

        /// <summary>How far under their hips a person's model has its origin (WorldPeople's HIP).</summary>
        public const float DRIVER_HIP = 0.86f;

        /// <summary>
        /// A driver at the wheel as a part of a one-mesh vehicle: `look` picks their face, hair and clothes
        /// (WorldView.RoadDriver; `civ` in their own clothes, otherwise a lorry driver's hi-vis vest), `seat` is where their
        /// hips go in Unity's frame of the part that `frame` places.
        /// </summary>
        public static CombineInstance DriverAt(Matrix4x4 frame, Vector3 seat, int look, bool civ) =>
            new CombineInstance { mesh = WorldView.RoadDriver(look, civ), transform = frame * Matrix4x4.Translate(seat - new Vector3(0, DRIVER_HIP, 0)) };
    }
}
