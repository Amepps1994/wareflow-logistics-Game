using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using static WareFlow.Game.P;

namespace WareFlow.Game
{
    /// <summary>A wheel of a vehicle: its hub in the vehicle's frame (x along it, z across, the original's frame), radius, width, and whether it steers.</summary>
    public struct WheelSpec
    {
        public float x, z, r, w;
        public bool steer;
    }

    /// <summary>The load space of a kind of truck, in the frame of the part that carries it.</summary>
    public struct LoadSpace
    {
        public float front, rear, bed, roof, inner;
    }

    public sealed class TruckMeshes
    {
        /// <summary>Cab (and box for rigid trucks), in the original's frame turned to Unity's by GeoBuilder.</summary>
        public Mesh body;
        /// <summary>Semi trailer, origin at the kingpin (null for a rigid truck).</summary>
        public Mesh trailer;
        public Mesh shutter;
        public List<WheelSpec> wheels = new List<WheelSpec>();
        public List<WheelSpec> trailerWheels = new List<WheelSpec>();
    }

    public sealed class ForkliftMeshes
    {
        public Mesh body, mast, carriage, lamps;
        public List<WheelSpec> wheels = new List<WheelSpec>();
    }

    /// <summary>
    /// Procedural truck, yard tractor and forklift models (the original `render/models/vehicles.ts`), part for part:
    /// trucks built facing +x with the origin on the front axle at ground level (a semi trailer on its kingpin),
    /// forklifts facing +x about their centre with the mast and the fork carriage as meshes of their own. The wheels
    /// are separate meshes (Wheel), rolled and steered by the world view.
    /// </summary>
    public static class VehicleModels
    {
        const float WHEEL_R = 0.5f;
        /// <summary>Details stand off the surfaces they sit on by at least this much (two faces in one plane fight).</summary>
        const float OFF = 0.012f;
        const float PI = Mathf.PI;

        static GeoBuilder.PartOpts O(float rx = 0, float ry = 0, float rz = 0, float ao = 0, float top = 0) => new GeoBuilder.PartOpts { rx = rx, ry = ry, rz = rz, ao = ao, top = top };

        static readonly Dictionary<string, Mesh> wheelCache = new Dictionary<string, Mesh>();

        /// <summary>A wheel at the origin, its axle along z: the tyre, a steel rim a touch proud of its sidewall, a hub cap, a tread block.</summary>
        public static Mesh Wheel(float r, float w)
        {
            string key = $"{r}:{w}";
            if (wheelCache.TryGetValue(key, out var hit)) return hit;
            var b = new GeoBuilder();
            b.Cyl(r, r, w, 16, 0, 0, 0, tyre, O(rx: PI / 2));
            b.Cyl(r * 0.62f, r * 0.62f, w + OFF, 12, 0, 0, 0, rim, O(rx: PI / 2));
            b.Cyl(r * 0.3f, r * 0.3f, w + OFF * 2, 10, 0, 0, 0, hub, O(rx: PI / 2));
            b.Box(r * 0.5f, 0.03f, w * 0.6f, 0, r - 0.008f, 0, Shade(tyre, 1.35));
            var m = b.Build($"wheel {key}");
            wheelCache[key] = m;
            return m;
        }

        static void Axle(List<WheelSpec> into, float x, float track, float r = WHEEL_R, bool dual = false, bool steer = false)
        {
            float w = dual ? 0.5f : 0.36f;
            foreach (int side in new[] { -1, 1 }) into.Add(new WheelSpec { x = x, z = side * track, r = r, w = w, steer = steer });
        }

        static void Mudflap(GeoBuilder b, float x, float track, float r, float wide)
        {
            foreach (int s in new[] { -1, 1 }) b.Box(0.02f, r * 1.0f, wide, x - r - 0.12f, r * 0.55f, s * track, truckDark);
        }

        /// <summary>The cab shared by all kinds; x0 is the front bumper, the cab spans back to x1.</summary>
        static void Cab(GeoBuilder b, float x0, float x1, float width, float h0, float h1, string color, bool tall, string badge, float wheelR)
        {
            float len = x0 - x1;
            float cx = (x0 + x1) / 2;
            float hw = width / 2;
            float ch = h1 - h0;
            string seam = Shade(color, 0.72);
            b.RBox(len, ch, width, 0.28f, cx, (h0 + h1) / 2, 0, color, O(ao: 0.86f));
            float wsY = h1 - ch * 0.3f;
            float wsH = ch * 0.46f;
            b.Box(0.05f, wsH + 0.08f, width * 0.93f, x0 + 0.006f, wsY, 0, truckDark, O(rz: 0.08f));
            b.Box(0.05f, wsH, width * 0.88f, x0 + 0.022f, wsY, 0, cabGlass, O(rz: 0.08f));
            foreach (int s in new[] { -1, 1 }) b.Box(0.03f, 0.03f, width * 0.34f, x0 + 0.06f, wsY - wsH / 2 + 0.06f, s * width * 0.2f, truckDark, O(rz: 0.08f));
            if (tall || ch >= 2) for (int k = -2; k <= 2; k++) b.Box(0.04f, 0.05f, 0.1f, x0 - 0.1f, h1 - 0.03f, k * 0.38f, amber);
            if (!tall) b.Box(0.26f, 0.05f, width * 0.9f, x0 + 0.07f, h1 - 0.07f, 0, truckDark, O(rz: -0.22f));
            float dx0 = x0 - len * 0.1f;
            float dx1 = x1 + len * 0.1f;
            float wx0 = x0 - len * 0.14f;
            float wx1 = x1 + len * 0.45f;
            float stepX = x1 + (tall ? 0.6f : 0.4f);
            foreach (int s in new[] { -1, 1 })
            {
                b.Box(wx0 - wx1, ch * 0.3f, 0.05f, (wx0 + wx1) / 2, wsY + ch * 0.01f, s * (hw + 0.005f), cabGlass);
                float lz = s * (hw + OFF);
                float dy0 = h0 + 0.24f;
                float dy1 = h1 - 0.3f;
                b.Box(0.02f, dy1 - dy0, 0.02f, dx0, (dy0 + dy1) / 2, lz, seam);
                b.Box(0.02f, dy1 - dy0, 0.02f, dx1, (dy0 + dy1) / 2, lz, seam);
                b.Box(0.16f, 0.035f, 0.03f, dx1 + len * 0.22f, wsY - ch * 0.19f, s * (hw + 0.03f), truckGrey);
                foreach (float y in new[] { h0 - 0.26f, h0 - 0.5f }) b.Box(0.4f, 0.05f, 0.3f, stepX, y, s * (hw - 0.12f), truckDark);
                b.Box(len - 0.3f, 0.2f, 0.02f, cx - 0.05f, h0 + 0.1f, s * (hw + OFF), truckDark);
                float archTop = Mathf.Max(h0 + 0.3f, 2 * wheelR + 0.12f);
                b.Box(2 * wheelR + 0.24f, archTop - h0, 0.02f, 0, (archTop + h0) / 2, s * (hw + 2 * OFF), "#1d222c");
                b.Box(0.34f, 0.04f, 0.04f, x0 - 0.02f, h1 - 0.5f, s * (hw + 0.14f), truckDark, O(ry: -s * 0.55f));
                b.Box(0.1f, 0.56f, 0.17f, x0 + 0.1f, h1 - 0.74f, s * (hw + 0.3f), truckDark);
                b.Box(0.02f, 0.48f, 0.13f, x0 + 0.155f, h1 - 0.74f, s * (hw + 0.3f), mirror);
                b.Box(0.08f, 0.18f, 0.13f, x0 + 0.1f, h1 - 1.16f, s * (hw + 0.29f), truckDark);
            }
            float gy = h0 + ch * 0.24f;
            float gh = ch * 0.3f;
            b.Box(0.08f, gh, width * 0.7f, x0 + 0.01f, gy, 0, truckDark);
            for (int k = -1; k <= 1; k++) b.Box(0.02f, 0.03f, width * 0.64f, x0 + 0.06f, gy + k * gh * 0.28f, 0, Shade(truckDark, 1.6));
            b.Box(0.03f, 0.14f, 0.14f, x0 + 0.065f, gy + gh * 0.5f + 0.1f, 0, badge);
            b.Box(0.26f, 0.4f, width * 1.0f, x0 - 0.04f, h0 - 0.01f, 0, truckDark);
            b.Box(0.015f, 0.11f, 0.52f, x0 + 0.0975f, h0 - 0.06f, 0, plate);
            foreach (int s in new[] { -1, 1 })
            {
                b.Box(0.03f, 0.16f, 0.42f, x0 + 0.105f, h0 + 0.07f, s * width * 0.32f, headlight);
                b.Box(0.03f, 0.16f, 0.12f, x0 + 0.105f, h0 + 0.07f, s * width * 0.45f, amber);
                b.Box(0.02f, 0.07f, 0.14f, x0 + 0.1f, h0 - 0.12f, s * width * 0.3f, headlight);
            }
            if (tall)
            {
                b.RBox(len * 0.62f, 0.55f, width * 0.94f, 0.2f, x1 + len * 0.31f, h1 + 0.24f, 0, color, O(ao: 0.95f));
                b.Box(0.3f, 0.05f, width * 0.9f, x0 + 0.08f, h1 - 0.12f, 0, truckDark, O(rz: -0.25f));
                foreach (int s in new[] { -1, 1 }) b.Box(0.4f, ch * 0.7f, 0.4f, x1 - 0.18f, h0 + ch * 0.55f, s * (hw - 0.21f), color, O(ao: 0.9f));
            }
        }

        static float F(double x) => (float)x;

        public static LoadSpace LoadSpaceOf(TruckKind kind)
        {
            var spec = Sim.Config.Vehicles.TRUCK_SPECS[kind];
            switch (kind)
            {
                case TruckKind.van: return new LoadSpace { front = -1.03f, rear = -F(spec.links[0] + spec.rearOverhang), bed = 0.85f, roof = 3.0f, inner = F(spec.width) - 0.16f };
                case TruckKind.box: return new LoadSpace { front = -1.33f, rear = -F(spec.links[0] + spec.rearOverhang), bed = 1.0f, roof = 3.55f, inner = F(spec.width) - 0.16f };
                default: return new LoadSpace { front = 1.25f, rear = -F(spec.links[1] + spec.rearOverhang), bed = 1.3f, roof = 4.05f, inner = F(spec.width) - 0.16f };
            }
        }

        const float REAR_POST = 0.1f, REAR_HEADER = 0.3f, REAR_DEPTH = 0.12f;

        /// <summary>The cargo box with the carrier's accent band: hollow, lined, its rear frame, lights, plate and underride guard.</summary>
        static void CargoBox(GeoBuilder b, float x0, float x1, float width, float y0, float y1, string accent)
        {
            float len = x0 - x1;
            float cx = (x0 + x1) / 2;
            float hw = width / 2;
            float h = y1 - y0;
            const float wall = 0.05f;
            const float floorT = 0.12f;
            foreach (int s in new[] { -1, 1 }) b.RBox(len, h - 0.1f, wall, 0.02f, cx, y0 + (h - 0.1f) / 2, s * (hw - wall / 2), truckWhite, O(ao: 0.9f));
            b.Box(0.06f, h - 0.1f, width - 2 * wall, x0 - 0.03f, y0 + (h - 0.1f) / 2, 0, truckWhite, O(ao: 0.9f));
            b.Box(len, floorT, width, cx, y0 - floorT / 2, 0, truckGrey);
            b.RBox(len, 0.1f, width, 0.04f, cx, y1 - 0.05f, 0, truckWhite, O(top: 0.97f));
            const string lining = "#a39a8c";
            float ix0 = x1 + REAR_DEPTH + 0.01f;
            float ilen = x0 - 0.065f - ix0;
            foreach (int s in new[] { -1, 1 }) b.Box(ilen, h - 0.16f, 0.012f, ix0 + ilen / 2, y0 + (h - 0.16f) / 2 + 0.01f, s * (hw - wall - 0.007f), lining);
            b.Box(0.012f, h - 0.16f, width - 2 * wall - 0.03f, x0 - 0.067f, y0 + (h - 0.16f) / 2 + 0.01f, 0, Shade(lining, 0.86));
            b.Box(ilen, 0.006f, width - 2 * wall - 0.03f, ix0 + ilen / 2, y0 + 0.003f, 0, "#6e655a");
            b.Box(ilen, 0.012f, width - 2 * wall - 0.03f, ix0 + ilen / 2, y1 - 0.106f, 0, Shade(lining, 0.75));
            foreach (int s in new[] { -1, 1 })
            {
                b.Box(len * 0.995f, 0.34f, 0.02f, cx, y0 + 0.42f, s * (hw + 0.01f), accent);
                b.Box(len * 0.98f, 0.06f, 0.03f, cx, y0 + 0.12f, s * (hw + 0.015f), truckGrey);
                foreach (float k in new[] { 0.15f, 0.5f, 0.85f }) b.Box(0.1f, 0.05f, 0.02f, x1 + len * k, y0 + 0.19f, s * (hw + 0.035f), amber);
                b.Box(len * 0.96f, 0.05f, 0.06f, cx, y1 + 0.025f, s * (hw - 0.04f), truckGrey);
            }
            for (int k = 1; k <= 3; k++) b.Box(0.05f, 0.03f, width * 0.84f, x1 + (len * k) / 4, y1 + 0.015f, 0, truckGrey);
            float fx = x1 + REAR_DEPTH / 2 - 0.012f;
            foreach (int s in new[] { -1, 1 }) b.Box(REAR_DEPTH, h - 0.1f, REAR_POST, fx, y0 + (h - 0.1f) / 2, s * (hw - REAR_POST / 2 + 0.012f), truckGrey);
            b.Box(REAR_DEPTH, REAR_HEADER, width - 2 * REAR_POST + 0.024f, fx, y1 - 0.1f - REAR_HEADER / 2, 0, truckGrey);
            b.Box(REAR_DEPTH + 0.02f, 0.05f, width - 2 * REAR_POST + 0.024f, fx - 0.005f, y0 - 0.019f, 0, truckDark);
            foreach (int s in new[] { -1, 1 })
            {
                b.Box(0.05f, 0.16f, 0.08f, x1 - 0.035f, y0 + 0.25f, s * (hw - 0.05f), taillight);
                b.Box(0.05f, 0.12f, 0.06f, x1 - 0.035f, y1 - 0.25f, s * (hw - 0.05f), amber);
            }
            b.Box(0.02f, 0.11f, 0.5f, x1 - 0.022f, y0 - 0.17f, 0, plate);
            b.Box(0.12f, 0.12f, width * 0.9f, x1 + 0.1f, y0 - 0.32f, 0, truckDark);
        }

        /// <summary>How far the shutter hangs from the top of the opening to the sill when shut (m).</summary>
        public static float ShutterDrop(TruckKind kind)
        {
            var ls = LoadSpaceOf(kind);
            return ls.roof - 0.1f - REAR_HEADER - ls.bed;
        }

        /// <summary>The top of the rear opening, where the shutter rolls up to (m above the ground).</summary>
        public static float ShutterTop(TruckKind kind)
        {
            var ls = LoadSpaceOf(kind);
            return ls.roof - 0.1f - REAR_HEADER;
        }

        /// <summary>A truck's roller shutter, built with its top edge at y = 0 and hanging down, in the frame of the part carrying the box.</summary>
        static Mesh Shutter(TruckKind kind)
        {
            var ls = LoadSpaceOf(kind);
            var spec = Sim.Config.Vehicles.TRUCK_SPECS[kind];
            float w = F(spec.width) - 2 * REAR_POST + 0.02f;
            float h = ShutterDrop(kind);
            float x = ls.rear + 0.02f;
            var b = new GeoBuilder();
            b.Box(0.03f, h, w, x, -h / 2, 0, "#d9dee5");
            int ribs = Mathf.Max(4, Mathf.RoundToInt(h / 0.22f));
            for (int k = 1; k < ribs; k++) b.Box(0.012f, 0.025f, w - 0.04f, x - 0.02f, -(k * h) / ribs, 0, "#b9c1cf");
            b.Box(0.046f, 0.08f, w - 0.004f, x - 0.012f, -h + 0.04f, 0, "#8f98a8");
            b.Box(0.03f, 0.04f, 0.3f, x - 0.045f, -h + 0.12f, 0, truckDark);
            return b.Build($"shutter {kind}");
        }

        static void UnderrunBars(GeoBuilder b, float x0, float x1, float hw, float y)
        {
            float len = x0 - x1;
            if (len < 1) return;
            foreach (int s in new[] { -1, 1 })
            {
                foreach (float dy in new[] { 0f, 0.24f }) b.Box(len, 0.06f, 0.06f, (x0 + x1) / 2, y + dy, s * (hw - 0.08f), truckGrey);
                foreach (float x in new[] { x0 - 0.3f, x1 + 0.3f }) b.Box(0.06f, 0.34f, 0.08f, x, y + 0.12f, s * (hw - 0.16f), truckDark);
            }
        }

        static readonly Dictionary<string, TruckMeshes> truckCache = new Dictionary<string, TruckMeshes>();

        public static TruckMeshes Truck(TruckKind kind, string accent, bool cabAccent)
        {
            string key = $"{kind}:{accent}:{cabAccent}";
            if (truckCache.TryGetValue(key, out var hit)) return hit;
            var spec = Sim.Config.Vehicles.TRUCK_SPECS[kind];
            string cabColor = cabAccent ? accent : truckWhite;
            float width = F(spec.width);
            float track = width / 2 - 0.22f;
            float hw = width / 2;
            var o = new TruckMeshes();
            if (kind == TruckKind.semi)
            {
                var t = new GeoBuilder();
                float fo = F(spec.frontOverhang);
                float wb = F(spec.links[0]);
                Cab(t, fo, -1.75f, width, 0.95f, 3.15f, cabColor, true, accent, WHEEL_R);
                t.Box(wb + 1.6f, 0.32f, 1.1f, -(wb + 1.6f) / 2 + 0.2f, 0.78f, 0, truckDark);
                t.Cyl(0.62f, 0.62f, 0.12f, 16, -wb, 1.02f, 0, "#3a4150");
                foreach (int s in new[] { -1, 1 }) t.Cyl(0.32f, 0.32f, 1.1f, 12, -1.9f, 0.72f, s * 0.95f, truckGrey, O(rz: PI / 2));
                Axle(o.wheels, 0, track, WHEEL_R, false, true);
                Axle(o.wheels, -wb + 0.55f, track, WHEEL_R, true);
                Axle(o.wheels, -wb - 0.55f, track, WHEEL_R, true);
                foreach (int s in new[] { -1, 1 }) t.Box(2.3f, 0.06f, 0.64f, -wb, 1.03f, s * track, truckDark);
                Mudflap(t, -wb - 0.55f, track, WHEEL_R, 0.5f);
                var tr = new GeoBuilder();
                const float front = 1.25f;
                float tl = F(spec.links[1]);
                float rear = -(tl + F(spec.rearOverhang));
                CargoBox(tr, front, rear, width, 1.3f, 4.05f, accent);
                tr.Box(tl + 1.2f, 0.26f, 1.0f, rear / 2 + 0.2f, 1.12f, 0, truckDark);
                foreach (int s in new[] { -1, 1 }) tr.Box(0.14f, 0.95f, 0.14f, -1.6f, 0.6f, s * 0.85f, truckDark);
                tr.Box(0.5f, 0.08f, 0.3f, -1.6f, 0.12f, 0.85f, truckDark);
                tr.Box(0.5f, 0.08f, 0.3f, -1.6f, 0.12f, -0.85f, truckDark);
                UnderrunBars(tr, -2.1f, -tl + 1.3f, hw, 0.6f);
                Axle(o.trailerWheels, -tl + 0.55f, track, WHEEL_R, true);
                Axle(o.trailerWheels, -tl - 0.55f, track, WHEEL_R, true);
                foreach (int s in new[] { -1, 1 }) tr.Box(2.3f, 0.06f, 0.64f, -tl, 1.03f, s * track, truckDark);
                Mudflap(tr, -tl - 0.55f, track, WHEEL_R, 0.5f);
                o.body = t.Build($"cab {key}");
                o.trailer = tr.Build($"trailer {key}");
            }
            else
            {
                var b = new GeoBuilder();
                float fo = F(spec.frontOverhang);
                float wb = F(spec.links[0]);
                float rear = -(wb + F(spec.rearOverhang));
                bool van = kind == TruckKind.van;
                float cabBack = van ? -0.95f : -1.25f;
                float r = van ? 0.42f : WHEEL_R;
                Cab(b, fo, cabBack, width, van ? 0.7f : 0.82f, van ? 2.55f : 2.95f, cabColor, false, accent, r);
                b.Box(wb + F(spec.rearOverhang) + 0.4f, 0.3f, 1.05f, (rear + fo) / 2 - 0.2f, 0.62f, 0, truckDark);
                CargoBox(b, cabBack - 0.08f, rear, width, van ? 0.85f : 1.0f, van ? 3.0f : 3.55f, accent);
                Axle(o.wheels, 0, track, r, false, true);
                Axle(o.wheels, -wb, track, r, !van);
                Mudflap(b, -wb, track, r, van ? 0.4f : 0.5f);
                if (!van)
                {
                    foreach (int s in new[] { -1, 1 }) b.Box(1.3f, 0.06f, 0.64f, -wb, 1.02f, s * track, truckDark);
                    UnderrunBars(b, cabBack - 0.35f, -wb + 1.3f, hw, 0.5f);
                }
                o.body = b.Build($"truck {key}");
            }
            o.shutter = Shutter(kind);
            truckCache[key] = o;
            return o;
        }

        static TruckMeshes tractorCache;

        /// <summary>YT-1, a terminal tractor: built facing +x with the origin on the front axle; wheelbase 2.9 m.</summary>
        public static TruckMeshes Tractor()
        {
            if (tractorCache != null) return tractorCache;
            var b = new GeoBuilder();
            const float wb = 2.9f, fo = 0.9f, ro = 0.8f, W = 2.4f;
            string Or = tractorOrange, OD = tractorOrangeDark;
            b.Box(wb + fo + ro - 0.15f, 0.36f, 1.05f, (fo - wb - ro) / 2, 0.78f, 0, truckDark);
            b.Box(0.26f, 0.34f, W * 0.96f, fo - 0.12f, 0.62f, 0, truckDark);
            b.Box(0.3f, 0.06f, 0.7f, fo - 0.2f, 0.42f, 0.62f, truckGrey);
            b.RBox(1.85f, 0.75f, 1.1f, 0.12f, fo - 1.05f, 1.32f, -0.6f, Or, O(ao: 0.9f));
            b.Box(0.05f, 0.36f, 0.86f, fo - 0.12f, 1.3f, -0.6f, truckDark);
            b.Box(0.05f, 0.12f, 0.26f, fo - 0.11f, 1.52f, -0.98f, headlight);
            const float cx0 = fo - 0.2f, cx1 = -1.0f;
            float ccx = (cx0 + cx1) / 2, cl = cx0 - cx1;
            b.RBox(cl, 0.62f, 1.12f, 0.1f, ccx, 1.31f, 0.6f, Or, O(ao: 0.88f));
            b.RBox(cl, 1.25f, 1.12f, 0.12f, ccx, 2.24f, 0.6f, Or, O(ao: 0.95f));
            b.Box(0.05f, 0.86f, 0.94f, cx0 + 0.005f, 2.28f, 0.6f, glass);
            b.Box(0.05f, 0.86f, 0.94f, cx1 - 0.005f, 2.28f, 0.6f, glass);
            b.Box(cl * 0.8f, 0.8f, 0.05f, ccx, 2.28f, 1.165f, glass);
            b.Box(cl * 0.8f, 0.8f, 0.05f, ccx, 2.28f, 0.035f, glass);
            b.RBox(cl + 0.12f, 0.1f, 1.22f, 0.04f, ccx, 2.9f, 0.6f, truckWhite);
            b.Box(0.08f, 0.06f, 0.62f, cx0 + 0.02f, 2.82f, 0.6f, headlight);
            b.Box(0.05f, 0.7f, 0.05f, cx0 - 0.15f, 1.6f, 1.2f, truckGrey);
            b.Box(0.1f, 0.36f, 0.1f, cx0 + 0.08f, 2.35f, 1.3f, truckDark);
            b.Cyl(0.07f, 0.07f, 1.7f, 8, -0.85f, 2.05f, -0.95f, truckDark);
            const float d0 = -1.05f;
            float d1 = -(wb + ro) + 0.05f;
            float dl = d0 - d1;
            b.Box(dl, 0.12f, 1.9f, (d0 + d1) / 2, 1.28f, 0, OD, O(rz: 0.08f));
            b.Cyl(0.58f, 0.58f, 0.14f, 18, -2.35f, 1.42f, 0, "#3a4150");
            b.Box(0.75f, 0.16f, 0.18f, -2.75f, 1.44f, 0, truckDark);
            foreach (int s in new[] { -1, 1 }) b.Box(0.9f, 0.12f, 0.12f, -1.85f, 1.1f, s * 0.45f, truckGrey, O(rz: -0.35f));
            foreach (int s in new[] { -1, 1 }) b.Box(1.1f, 0.08f, 0.6f, -wb, 1.22f, s * (W / 2 - 0.3f), OD);
            b.Box(0.08f, 0.14f, W * 0.8f, -(wb + ro) + 0.02f, 0.98f, 0, taillight);
            var o = new TruckMeshes();
            Axle(o.wheels, 0, W / 2 - 0.28f, 0.56f, false, true);
            Axle(o.wheels, -wb, W / 2 - 0.3f, 0.56f, true);
            o.body = b.Build("tractor");
            tractorCache = o;
            return o;
        }

        /// <summary>Where the driver sits: the seat cushion's top.</summary>
        public const float FORKLIFT_SEAT_Y = 1.16f;
        /// <summary>The underside of the overhead guard's roof.</summary>
        public const float FORKLIFT_GUARD_Y = 2.27f;
        /// <summary>The mast's pivot in the body's frame (the foot of the uprights).</summary>
        public const float MAST_X = 0.7f, MAST_Y = 0.24f;

        static ForkliftMeshes forkliftCache;

        public static ForkliftMeshes Forklift()
        {
            if (forkliftCache != null) return forkliftCache;
            var b = new GeoBuilder();
            const string steel = "#3a4150";
            b.RBox(1.55f, 0.72f, 1.12f, 0.16f, -0.18f, 0.64f, 0, forkliftBody, O(ao: 0.78f));
            b.RBox(0.62f, 0.86f, 1.16f, 0.14f, -0.92f, 0.72f, 0, forkliftDark, O(ao: 0.85f));
            b.Box(0.5f, 0.1f, 1.0f, -0.15f, 1.04f, 0, forkliftTrim);
            b.Box(0.45f, 0.03f, 0.9f, 0.33f, 1.015f, 0, "#1d222c");
            b.Box(0.12f, 0.3f, 0.56f, 0.52f, 1.17f, 0, forkliftDark);
            b.Box(0.02f, 0.1f, 0.16f, 0.455f, 1.25f, 0, "#5fd38d");
            foreach (int s in new[] { -1, 1 }) b.Box(0.5f, 0.04f, 0.18f, 0.05f, 1.0f, s * 0.64f, forkliftDark);
            b.RBox(0.42f, 0.2f, 0.5f, 0.06f, -0.38f, FORKLIFT_SEAT_Y - 0.1f, 0, forkliftSeat);
            b.RBox(0.12f, 0.5f, 0.42f, 0.04f, -0.6f, FORKLIFT_SEAT_Y + 0.22f, 0, forkliftSeat);
            b.Cyl(0.03f, 0.03f, 0.45f, 6, 0.2f, 1.26f, 0, forkliftDark, O(rz: -0.5f));
            b.Cyl(0.16f, 0.16f, 0.04f, 12, 0.08f, 1.48f, 0, forkliftDark, O(rz: -0.5f));
            float postTop = FORKLIFT_GUARD_Y + 0.025f;
            foreach (var (x, z) in new[] { (0.42f, 0.5f), (0.42f, -0.5f), (-0.78f, 0.5f), (-0.78f, -0.5f) })
                b.Box(0.07f, postTop - 1.045f, 0.07f, x, (postTop + 1.045f) / 2, z, forkliftDark);
            b.Box(1.32f, 0.06f, 1.08f, -0.18f, FORKLIFT_GUARD_Y + 0.03f, 0, forkliftDark);
            for (int k = -2; k <= 2; k++) b.Box(1.2f, 0.07f, 0.04f, -0.18f, FORKLIFT_GUARD_Y + 0.08f, k * 0.2f, forkliftDark);
            b.Box(0.04f, 0.04f, 0.08f, -0.74f, 1.5f, 0.56f, forkliftDark);
            b.Cyl(0.045f, 0.045f, 0.3f, 8, -0.72f, 1.5f, 0.61f, "#c8473d");
            foreach (int s in new[] { -1, 1 })
            {
                b.Box(0.1f, 0.1f, 0.16f, 0.35f, FORKLIFT_GUARD_Y + 0.11f, s * 0.44f, forkliftDark);
                b.Box(0.02f, 0.08f, 0.14f, -1.235f, 0.95f, s * 0.36f, taillight);
            }
            b.Cyl(0.035f, 0.035f, 0.12f, 8, -1.27f, 0.5f, 0, forkliftDark, O(rz: PI / 2));
            var m = new GeoBuilder();
            const float mx = MAST_X, my = MAST_Y;
            foreach (float z in new[] { -0.36f, 0.36f }) m.Box(0.1f, 2.3f, 0.1f, 0.7f - mx, 1.28f - my, z, forkliftDark);
            m.Box(0.1f, 0.1f, 0.82f, 0.7f - mx, 2.4f - my, 0, forkliftDark);
            m.Box(0.1f, 0.1f, 0.82f, 0.7f - mx, 0.24f - my, 0, forkliftDark);
            foreach (float z in new[] { -0.26f, 0.26f }) m.Box(0.06f, 2.0f, 0.06f, 0.71f - mx, 1.3f - my, z, "#8a94a6");
            m.Cyl(0.045f, 0.045f, 1.78f, 8, 0.66f - mx, 1.21f - my, 0, "#9aa5b7");
            foreach (float z in new[] { -0.14f, 0.14f }) m.Box(0.02f, 1.7f, 0.03f, 0.66f - mx, 1.25f - my, z, "#1d222c");
            foreach (int s in new[] { -1, 1 })
            {
                b.Cyl(0.05f, 0.05f, 0.36f, 8, 0.52f, 0.98f, s * 0.47f, "#9aa5b7", O(rz: -1.15f));
                b.Cyl(0.035f, 0.035f, 0.2f, 8, 0.62f, 1.04f, s * 0.47f, forkliftDark, O(rz: -1.15f));
                m.Box(0.025f, 1.9f, 0.025f, 0.735f - mx, 1.32f - my, s * 0.2f, "#1d222c");
                foreach (float y in new[] { 0.78f, 0.88f, 0.98f }) b.Box(0.42f, 0.025f, 0.02f, -0.2f, y, s * (0.56f + OFF + 0.01f), forkliftDark);
            }
            m.Cyl(0.07f, 0.07f, 0.36f, 10, 0.73f - mx, 2.47f - my, 0, forkliftDark, O(rx: PI / 2));
            b.Box(0.04f, 0.32f, 0.04f, -0.84f, 1.42f, 0.5f, "#e8b423");
            foreach (int s in new[] { -1, 1 }) b.Box(0.72f, 0.05f, 0.3f, 0.38f, 0.655f, s * 0.62f, forkliftBody);
            var o = new ForkliftMeshes();
            foreach (int s in new[] { -1, 1 })
            {
                o.wheels.Add(new WheelSpec { x = 0.38f, z = s * 0.5f, r = 0.3f, w = 0.26f, steer = false });
                o.wheels.Add(new WheelSpec { x = -0.82f, z = s * 0.48f, r = 0.25f, w = 0.24f, steer = true });
            }
            b.Box(0.12f, 0.08f, 0.12f, -0.7f, FORKLIFT_GUARD_Y + 0.15f, 0, forkliftDark);
            var c = new GeoBuilder();
            c.Box(0.08f, 0.62f, 0.84f, 0.8f, 0.33f, 0, steel);
            foreach (float z in new[] { -0.3f, 0.3f })
            {
                c.Box(1.12f, 0.05f, 0.12f, 1.38f, 0.03f, z, fork);
                c.Box(0.06f, 0.55f, 0.12f, 0.84f, 0.3f, z, fork);
            }
            foreach (float z in new[] { -0.38f, 0.38f }) c.Box(0.04f, 0.9f, 0.05f, 0.8f, 1.09f, z, steel);
            foreach (float y in new[] { 0.95f, 1.25f, 1.52f }) c.Box(0.04f, 0.04f, 0.8f, 0.8f, y, 0, steel);
            var l = new GeoBuilder();
            foreach (int s in new[] { -1, 1 }) l.Box(0.06f, 0.09f, 0.14f, 0.43f, FORKLIFT_GUARD_Y + 0.105f, s * 0.44f, headlight);
            o.body = b.Build("forklift body");
            o.mast = m.Build("forklift mast");
            o.carriage = c.Build("forklift carriage");
            o.lamps = l.Build("forklift lamps");
            forkliftCache = o;
            return o;
        }
    }
}
