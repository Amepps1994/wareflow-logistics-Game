using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using static WareFlow.Game.P;

namespace WareFlow.Game
{
    public static partial class VehicleModels
    {
        static readonly Dictionary<string, Mesh> gritterCache = new Dictionary<string, Mesh>();

        /// <summary>
        /// The council's gritter (real-world pass 7), one whole mesh with its wheels, its front bumper at the origin as the
        /// road's traffic wants it: a rigid lorry's cab in highway yellow, a V-shaped hopper of brown rock salt behind it
        /// with its conveyor chute down to the spinner that throws the salt out behind, red-and-yellow chevrons on the back,
        /// a snow plough's blade on the front and two amber beacons on the cab roof (`beacon`: lit this flash, or dark).
        /// </summary>
        public static Mesh Gritter(bool night, bool beacon)
        {
            fine = GraphicsQuality.Detail >= 2;
            string key = $"{night}:{beacon}:{FineKey}";
            if (gritterCache.TryGetValue(key, out var hit) && hit != null) return hit;
            var spec = Sim.Config.Vehicles.TRUCK_SPECS[TruckKind.box];
            float width = F(spec.width), hw = width / 2, track = hw - 0.22f;
            float fo = F(spec.frontOverhang), wb = F(spec.links[0]), rear = -(wb + F(spec.rearOverhang));
            const string yellow = "#f2b705", salt = "#9a8a76", steel = "#8d939b";
            var b = new GeoBuilder();
            var lamps = new LampSet();
            var wheels = new List<WheelSpec>();
            GeoBuilder glass = new GeoBuilder(), inside = new GeoBuilder();
            Cab(b, glass, inside, lamps, fo, -1.25f, width, 0.82f, 2.95f, yellow, false, truckDark, WHEEL_R, out var seat);
            // the chassis, the hopper on its subframe, the salt heaped in it under a mesh cover's bars
            b.Box(wb + F(spec.rearOverhang) + 0.4f, 0.3f, 1.05f, (rear + fo) / 2 - 0.2f, 0.62f, 0, truckDark);
            float hx0 = -1.45f, hx1 = rear + 0.25f, hl = hx0 - hx1, hc = (hx0 + hx1) / 2;
            b.Loft(new[]
            {
                new GeoBuilder.LoftSection(1.05f, hc, hl - 0.3f, 0.7f, 0.08f),
                new GeoBuilder.LoftSection(1.9f, hc, hl - 0.1f, width - 0.25f, 0.1f),
                new GeoBuilder.LoftSection(2.75f, hc, hl, width - 0.08f, 0.08f),
            }, fine ? 3 : 2, 0, 0, 0, yellow, O(ao: 0.85f), true, false);
            b.Box(hl - 0.1f, 0.05f, width - 0.2f, hc, 2.62f, 0, salt);
            for (int k = 0; k < 4; k++) b.Box(hl * 0.95f, 0.03f, 0.03f, hc, 2.76f, -0.75f + k * 0.5f, steel);
            b.Box(hl, 0.08f, 0.08f, hc, 2.77f, hw - 0.04f, steel);
            b.Box(hl, 0.08f, 0.08f, hc, 2.77f, -(hw - 0.04f), steel);
            // the chute from the hopper's foot to the spinner behind the rear axle, and the spinner's disc and vanes
            b.Box(0.5f, 0.12f, 0.5f, hx1 - 0.1f, 0.95f, 0, steel, O(rz: 0.5f));
            b.Cyl(0.32f, 0.32f, 0.04f, fine ? 16 : 10, rear - 0.35f, 0.62f, 0, steel);
            for (int k = 0; k < 4; k++) b.Box(0.5f, 0.06f, 0.02f, rear - 0.35f, 0.66f, 0, truckDark, O(ry: k * PI / 4));
            // the rear: a panel of red-and-yellow chevrons (as stripes here) over the lamps and the yellow plate
            float rx = hx1 - 0.03f;
            for (int k = 0; k < 8; k++)
                b.Box(0.02f, 1.0f, width / 8 * 0.98f, rx, 1.75f, -hw + (k + 0.5f) * width / 8, k % 2 == 0 ? "#d6332b" : "#f5c518", O(rx: k % 2 == 0 ? 0.25f : -0.25f));
            foreach (int s in new[] { -1, 1 })
            {
                lamps.Box(0.05f, 0.14f, 0.18f, rear - 0.02f, 0.95f, s * (hw - 0.2f), taillight, TAIL);
                lamps.Box(0.05f, 0.08f, 0.08f, rear - 0.02f, 1.15f, s * (hw - 0.2f), amber, MARKER);
            }
            b.Box(0.02f, 0.11f, 0.5f, rear - 0.02f, 0.72f, 0, "#f2c230");
            Hard(b, 0.12f, 0.12f, width * 0.9f, rear + 0.1f, 0.5f, 0, truckDark);
            // the plough: a curved blade (two leaning plates) on its frame ahead of the bumper, in orange with black stripes
            float px = fo + 0.75f;
            b.Box(0.06f, 0.42f, 2.7f, px, 0.36f, 0, "#ec6b1d", O(rz: -0.35f));
            b.Box(0.06f, 0.42f, 2.7f, px - 0.1f, 0.74f, 0, "#ec6b1d", O(rz: 0.25f));
            for (int k = -2; k <= 2; k++) b.Box(0.07f, 0.7f, 0.12f, px - 0.02f, 0.55f, k * 0.55f, truckDark, O(rx: 0.6f));
            foreach (int s in new[] { -1, 1 }) b.Box(0.75f, 0.1f, 0.1f, fo + 0.35f, 0.45f, s * 0.6f, truckDark);
            // two beacons on the cab roof, flashing amber
            foreach (int s in new[] { -1, 1 })
            {
                b.Cyl(0.1f, 0.12f, 0.06f, 10, -0.6f, 2.98f, s * 0.75f, truckDark);
                if (beacon) b.Cyl(0.08f, 0.1f, 0.16f, 10, -0.6f, 3.09f, s * 0.75f, amber, O(glow: 1));
                else b.Cyl(0.08f, 0.1f, 0.16f, 10, -0.6f, 3.09f, s * 0.75f, "#8a5a12", O(gloss: LENS));
            }
            Axle(wheels, 0, track, WHEEL_R, false, true);
            Axle(wheels, -wb, track, WHEEL_R, true, false);
            Mudflap(b, -wb, track, WHEEL_R, 0.5f);
            lamps.Build("gritter", out var on, out var off);
            var body = b.Build("gritter body");
            var parts = new List<CombineInstance>();
            var toFront = Matrix4x4.Translate(new Vector3(-fo, 0, 0));
            parts.Add(new CombineInstance { mesh = body, transform = toFront });
            parts.Add(new CombineInstance { mesh = night ? on : off, transform = toFront });
            foreach (var w in wheels)
                parts.Add(new CombineInstance { mesh = Wheel(w, w.z >= 0 ? 1 : -1, 1), transform = toFront * Matrix4x4.Translate(new Vector3(w.x, w.r, -w.z)) });
            // (real-world pass 8: its cab's inside with the council's driver at the wheel, and its glass, as submeshes of their own)
            var opaque = Merged(parts, "gritter opaque");
            var insideMesh = inside.Build("gritter inside", true);
            var glassMesh = glass.Build("gritter glass");
            var ins = Merged(new List<CombineInstance>
            {
                new CombineInstance { mesh = insideMesh, transform = toFront },
                DriverAt(toFront, new Vector3(seat.x, seat.y, -seat.z), 5, false),
            }, "gritter inside and driver");
            var gl = Merged(new List<CombineInstance> { new CombineInstance { mesh = glassMesh, transform = toFront } }, "gritter glass placed");
            var mesh = Submeshes($"gritter {key}", opaque, ins, gl);
            foreach (var m in new[] { body, on, off, opaque, insideMesh, glassMesh, ins, gl }) DropMesh(m);
            return gritterCache[key] = mesh;
        }

        /// <summary>
        /// A passing lorry's barn doors, shut (its body a curtain-sider or a reefer), as parts for the road traffic's one-mesh
        /// lorries (TrafficModels), in the frame of the part carrying the box.
        /// </summary>
        public static void ClosedDoors(TruckKind kind, TruckMeshes m, Matrix4x4 carrier, List<CombineInstance> into)
        {
            if (m.doorLeft == null) return;
            var ls = LoadSpaceOf(kind);
            float hw = F(Sim.Config.Vehicles.TRUCK_SPECS[kind].width) / 2 + DOOR_T;
            float hx = ls.rear - 0.012f, y = ls.bed - 0.01f;
            into.Add(new CombineInstance { mesh = m.doorRight, transform = carrier * Matrix4x4.Translate(new Vector3(hx, y, -hw)) });
            into.Add(new CombineInstance { mesh = m.doorLeft, transform = carrier * Matrix4x4.Translate(new Vector3(hx, y, hw)) });
        }
    }
}
