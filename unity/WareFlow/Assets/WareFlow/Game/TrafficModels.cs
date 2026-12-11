using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;

namespace WareFlow.Game
{
    /// <summary>
    /// The public road's traffic (world pass, November 2026): hatchbacks, saloons and estates, SUVs, panel vans, single-deck
    /// buses and the lorries the game's carriers drive (a rigid box, a Luton van and an artic). Each is one mesh in one
    /// colour with its wheels and lamps in it, built facing +x with its origin at the middle of its front bumper on the
    /// ground, in four lamp states: dark (by day), lit (head and tail lamps after dark), braking (the brake lamps) and
    /// both; a bus's saloon is lit after dark too. Cached by kind, colour and state, so each vehicle on the road is one
    /// renderer whose mesh is swapped as its lamps change. The lorries reuse the game's own truck models (VehicleModels).
    /// </summary>
    public static class TrafficModels
    {
        /// <summary>The kinds on the road; the gritter (real-world pass 7) comes out on freezing nights and in snow (WorldWinter).</summary>
        public enum Kind { hatch, saloon, suv, van, bus, rigid, luton, artic, gritter }

        /// <summary>Paint a car or van comes in (the UK's commonest: white, grey and black first, then blue, red, silver).</summary>
        public static readonly string[] CAR_PAINT = { "#f2f3f5", "#8e959e", "#1d2026", "#2d4f8a", "#a2242b", "#c4c8cd", "#3b4652", "#e9e5dc", "#1f5a46", "#d58a2a" };
        /// <summary>The carriers' colours on the lorries passing.</summary>
        public static readonly string[] LORRY_ACCENT = { "#c8262c", "#2554e8", "#11a58c", "#f0a020", "#3a414f", "#6d2b8f" };

        const string GLASS = "#26303b", TYRE = "#1b1d21", HUB = "#a9afb5", DARK = "#2a2e35", HEAD = "#eef1f4", TAIL = "#8f1a1d", TAIL_LIT = "#ff2a22",
            PLATE_FRONT = "#f4f6fa", PLATE_REAR = "#f2c230", BUS_GLASS_LIT = "#e2d9b8";

        /// <summary>Length, from the front bumper to the rear (m).</summary>
        public static float Length(Kind k)
        {
            switch (k)
            {
                case Kind.hatch: return 4.1f;
                case Kind.saloon: return 4.75f;
                case Kind.suv: return 4.6f;
                case Kind.van: return 5.5f;
                case Kind.bus: return 11.9f;
                default:
                    var spec = Sim.Config.Vehicles.TRUCK_SPECS[TruckKindOf(k)];
                    return (float)spec.length;
            }
        }

        public static float Width(Kind k) => k == Kind.bus ? 2.55f : k == Kind.van ? 2.05f : k <= Kind.suv ? 1.82f : (float)Sim.Config.Vehicles.TRUCK_SPECS[TruckKindOf(k)].width;

        public static bool Lorry(Kind k) => k >= Kind.rigid;

        /// <summary>A fixed hash of a string (string.GetHashCode differs from run to run).</summary>
        static int Hash(string s)
        {
            int h = 7;
            foreach (char c in s) h = unchecked(h * 31 + c);
            return h & 0x7fffffff;
        }

        static TruckKind TruckKindOf(Kind k) => k == Kind.artic ? TruckKind.semi : k == Kind.luton ? TruckKind.van : TruckKind.box;

        static readonly Dictionary<string, Mesh> cache = new Dictionary<string, Mesh>();

        /// <summary>The `lamps` bit for a car standing parked with nobody in it (a staff car in its bay: WorldCarPark).</summary>
        public const int EMPTY = 8;

        /// <summary>
        /// A vehicle's mesh: `lamps` bit 1 the head and tail lamps on, bit 2 the brake lamps, bit 4 a gritter's beacons lit,
        /// bit 8 (EMPTY) nobody at the wheel. Three submeshes (real-world pass 8): the body (the vehicle material), the cab's
        /// inside and its driver (the people's material) and the glass (see-through): WorldView.TrafficMaterials.
        /// </summary>
        public static Mesh Get(Kind k, string paint, int lamps)
        {
            if (k == Kind.gritter) return VehicleModels.Gritter((lamps & 1) != 0, (lamps & 4) != 0);
            int detail = GraphicsQuality.Detail;
            // (audit 2.10) a lorry's mesh shows only its head and tail lamps, so its key leaves the other bits out: braking
            // had built and kept every lorry look twice, a second 29k-vertex mesh the same as the first
            if (Lorry(k)) lamps &= 1;
            string key = $"{k}:{paint}:{lamps}:{detail}";
            if (cache.TryGetValue(key, out var hit) && hit != null) return hit;
            Mesh m = Lorry(k) ? LorryMesh(k, paint, (lamps & 1) != 0, key) : Car(k, paint, (lamps & 1) != 0, (lamps & 2) != 0, detail, key, (lamps & EMPTY) == 0);
            // nothing reads a traffic mesh back (each is only drawn, by WorldTraffic and WorldCarPark), so its copy in
            // the CPU's memory goes once it is on the GPU (about 1.4 MB for an artic)
            m.UploadMeshData(true);
            cache[key] = m;
            return m;
        }

        /// <summary>A straight pillar from a to b (original frame), `t` square, in the body's paint and sheen.</summary>
        static void Strut(GeoBuilder b, Vector3 a, Vector3 c, string colour, float t = 0.075f)
        {
            var d = c - a;
            float len = d.magnitude;
            d /= len;
            var mid = (a + c) / 2;
            b.Box(len + 0.02f, t, t, mid.x, mid.y, mid.z, colour, O(ry: Mathf.Atan2(-d.z, d.x), rz: Mathf.Asin(Mathf.Clamp(d.y, -1, 1)), gloss: 0.62f));
        }

        /// <summary>
        /// A car's inside under its glasshouse (from `rear` to `front` at the belt): the floor at the belt line, the dash
        /// under the screen, the wheel, the two front seats' backs and the rear bench's; `hip` is the driver's (original
        /// frame, the driver's side -z: left-hand drive).
        /// </summary>
        static void CarInside(GeoBuilder g, float front, float rear, float beltY, float W, Vector3 hip)
        {
            g.Box(front - rear - 0.1f, 0.008f, W - 0.24f, (front + rear) / 2, beltY + 0.004f, 0, "#2c3036", O(surface: Surface.Rubber));
            g.Box(0.4f, 0.09f, W - 0.26f, front - 0.25f, beltY + 0.04f, 0, "#24282f", O(surface: Surface.Plastic));
            VehicleModels.SteeringWheel(g, hip.x + VehicleModels.DRIVER_HANDS.x, hip.y + VehicleModels.DRIVER_HANDS.y, hip.z, 0.19f, 1.05f);
            VehicleModels.SeatBack(g, hip.x, hip.y, hip.z, 0.48f);
            VehicleModels.SeatBack(g, hip.x, hip.y, -hip.z, 0.48f);
            if (hip.x - 1.05f > rear + 0.2f) g.Box(0.12f, 0.62f, W - 0.34f, hip.x - 1.05f, hip.y + 0.3f, 0, "#363b45", O(rz: 0.15f, surface: Surface.Fabric));
        }

        static GeoBuilder.PartOpts O(float rx = 0, float ry = 0, float rz = 0, float ao = 0, float top = 0, float gloss = 0, float glow = 0, float sx = 0, float sy = 0, float sz = 0, Surface? surface = null) =>
            new GeoBuilder.PartOpts { rx = rx, ry = ry, rz = rz, ao = ao, top = top, gloss = gloss, glow = glow, sx = sx, sy = sy, sz = sz, surface = surface };

        static GeoBuilder.LoftSection S(float y, float cx, float len, float w, float r) => new GeoBuilder.LoftSection(y, cx, len, w, r);

        // -------------------------------------------------------------------------------------------------------------
        // Cars, vans and buses (built centred on x = 0, then moved so the front bumper is at the origin)

        static Mesh Car(Kind k, string paint, bool night, bool brake, int detail, string key, bool driver = true)
        {
            var b = new GeoBuilder { surface = Surface.Paint };
            // (real-world pass 8: the glasshouse see-through, with the inside and the driver under it)
            var gl = new GeoBuilder { surface = Surface.Glass };
            var ins = new GeoBuilder();
            float L = Length(k), W = Width(k);
            int cs = detail >= 2 ? 3 : 2;
            var body = O(ao: 0.82f, top: 1.06f, gloss: 0.62f);
            var glass = O(gloss: 0.9f, surface: Surface.Glass);
            float wheelR = 0.31f, wb = 2.6f, rideY = 0.3f;
            float beltY = 0.92f, roofY = 1.45f;
            // the glasshouse's foot (its middle and length at the belt), for the inside; and the driver's hips (none: no driver)
            float houseX = 0, houseL = 0, houseY = beltY;
            // and the glasshouse's top (its middle, length and width at the roof) for the corner pillars
            float roofCx = 0, roofLen = 0, roofW = W - 0.5f, roofTop = roofY;
            Vector3? hip = null;
            int look = Hash(paint) & 0xff;
            switch (k)
            {
                case Kind.hatch:
                    // a hatchback: a short bonnet, the glasshouse back to an upright tail
                    b.Loft(new[] { S(rideY - 0.04f, 0, L - 0.25f, W - 0.12f, 0.3f), S(rideY + 0.12f, 0, L, W, 0.42f), S(0.78f, 0, L - 0.04f, W, 0.42f), S(beltY, -0.04f, L - 0.25f, W - 0.06f, 0.38f) }, cs, 0, 0, 0, paint, body);
                    gl.Loft(new[] { S(beltY, -0.28f, 2.75f, W - 0.14f, 0.24f), S(1.36f, -0.52f, 1.95f, W - 0.42f, 0.2f), S(roofY, -0.58f, 1.72f, W - 0.5f, 0.16f) }, cs, 0, 0, 0, GLASS, glass);
                    b.Box(1.68f, 0.06f, W - 0.48f, -0.58f, roofY + 0.01f, 0, paint, O(top: 1.08f, gloss: 0.62f));
                    houseX = -0.28f; houseL = 2.75f; roofCx = -0.58f; roofLen = 1.72f;
                    break;
                case Kind.saloon:
                    // a saloon or estate: a longer bonnet, the glasshouse in the middle, a boot (an estate's roof runs back)
                    wb = 2.8f;
                    bool estate = Hash(paint) % 3 == 0;
                    b.Loft(new[] { S(rideY - 0.04f, 0, L - 0.3f, W - 0.12f, 0.3f), S(rideY + 0.12f, 0, L, W, 0.45f), S(0.76f, 0, L - 0.05f, W, 0.45f), S(0.88f, 0, L - 0.32f, W - 0.06f, 0.4f) }, cs, 0, 0, 0, paint, body);
                    if (estate)
                    {
                        gl.Loft(new[] { S(0.88f, -0.45f, 3.3f, W - 0.14f, 0.24f), S(1.36f, -0.7f, 2.75f, W - 0.42f, 0.2f), S(1.44f, -0.75f, 2.55f, W - 0.5f, 0.16f) }, cs, 0, 0, 0, GLASS, glass);
                        b.Box(2.5f, 0.06f, W - 0.48f, -0.75f, 1.45f, 0, paint, O(top: 1.08f, gloss: 0.62f));
                        houseX = -0.45f; houseL = 3.3f; roofCx = -0.75f; roofLen = 2.55f; roofTop = 1.44f;
                    }
                    else
                    {
                        gl.Loft(new[] { S(0.88f, -0.2f, 2.85f, W - 0.14f, 0.24f), S(1.36f, -0.3f, 1.95f, W - 0.42f, 0.2f), S(1.43f, -0.32f, 1.75f, W - 0.5f, 0.16f) }, cs, 0, 0, 0, GLASS, glass);
                        b.Box(1.7f, 0.06f, W - 0.48f, -0.32f, 1.44f, 0, paint, O(top: 1.08f, gloss: 0.62f));
                        houseX = -0.2f; houseL = 2.85f; roofCx = -0.32f; roofLen = 1.75f; roofTop = 1.43f;
                    }
                    roofY = 1.44f;
                    houseY = 0.88f;
                    break;
                case Kind.suv:
                    // an SUV: taller and squarer, roof rails
                    wheelR = 0.36f;
                    wb = 2.7f;
                    rideY = 0.42f;
                    beltY = 1.08f;
                    roofY = 1.68f;
                    b.Loft(new[] { S(rideY - 0.06f, 0, L - 0.3f, W - 0.1f, 0.3f), S(rideY + 0.14f, 0, L, W, 0.4f), S(0.98f, 0, L - 0.04f, W, 0.4f), S(beltY, -0.05f, L - 0.3f, W - 0.06f, 0.36f) }, cs, 0, 0, 0, paint, body);
                    gl.Loft(new[] { S(beltY, -0.35f, 3.05f, W - 0.14f, 0.2f), S(1.6f, -0.5f, 2.55f, W - 0.36f, 0.16f), S(roofY, -0.52f, 2.45f, W - 0.42f, 0.12f) }, cs, 0, 0, 0, GLASS, glass);
                    b.Box(2.45f, 0.06f, W - 0.4f, -0.52f, roofY + 0.01f, 0, paint, O(top: 1.08f, gloss: 0.62f));
                    houseX = -0.35f; houseL = 3.05f; houseY = beltY; roofCx = -0.52f; roofLen = 2.45f; roofW = W - 0.42f; roofTop = roofY;
                    foreach (int s in new[] { -1, 1 }) b.Box(2.1f, 0.05f, 0.05f, -0.5f, roofY + 0.07f, s * (W / 2 - 0.28f), DARK);
                    // the plastic cladding round the arches and sills
                    foreach (int s in new[] { -1, 1 }) b.Box(L - 0.5f, 0.16f, 0.04f, 0, rideY + 0.08f, s * (W / 2 + 0.005f), DARK, O(surface: Surface.Plastic));
                    break;
                case Kind.van:
                    // a panel van: a short bonnet sloping into the windscreen, a tall load box behind
                    wheelR = 0.36f;
                    wb = 3.3f;
                    rideY = 0.4f;
                    // (real-world pass 8: open between the cab's waist and its roof, the load box closed behind, so the
                    // driver shows through the windscreen and the door windows)
                    b.Loft(new[] { S(rideY - 0.05f, 0, L - 0.25f, W - 0.1f, 0.25f), S(rideY + 0.12f, 0, L, W, 0.32f), S(1.0f, -0.02f, L - 0.04f, W, 0.32f), S(1.12f, -0.2f, L - 0.42f, W, 0.3f) }, cs, 0, 0, 0, paint, body);
                    b.Loft(new[] { S(2.15f, -0.6f, L - 1.2f, W - 0.04f, 0.24f), S(2.42f, -0.68f, L - 1.4f, W - 0.14f, 0.16f) }, cs, 0, 0, 0, paint, body);
                    const float vanB = 0.75f;
                    b.Loft(new[] { S(1.12f, (vanB - L / 2 + 0.01f) / 2, vanB + L / 2 - 0.01f, W, 0.3f), S(2.15f, (vanB - L / 2 + 0.02f) / 2, vanB + L / 2 - 0.02f, W - 0.04f, 0.24f) }, cs, 0, 0, 0, paint, body, false, false);
                    // the screen's corner pillars, leaning back with it, and the windscreen
                    foreach (int s in new[] { -1, 1 }) b.Cyl(0.05f, 0.05f, 1.27f, 8, 1.92f, 1.635f, s * (W / 2 - 0.065f), paint, O(rz: 0.65f, gloss: 0.62f));
                    gl.Box(0.04f, 1.27f, W - 0.22f, 1.93f, 1.635f, 0, GLASS, O(rz: 0.65f, gloss: 0.9f, surface: Surface.Glass));
                    // the door windows, their front edge leaning with the pillar
                    foreach (int s in new[] { -1, 1 })
                        gl.Loft(new[] { new GeoBuilder.LoftSection(1.12f, (2.22f + vanB - 0.15f) / 2, 2.22f - vanB + 0.15f, 0.02f, 0.004f, s * (W / 2 - 0.016f)),
                            new GeoBuilder.LoftSection(2.15f, (1.43f + vanB - 0.15f) / 2, 1.43f - vanB + 0.15f, 0.02f, 0.004f, s * (W / 2 - 0.036f)) }, 1, 0, 0, 0, GLASS, glass);
                    // inside: the floor at the waist, the dash, the wheel, the seats, the bulkhead behind them
                    ins.Box(2.2f - vanB, 0.008f, W - 0.14f, (2.2f + vanB) / 2, 1.124f, 0, "#4f545b", O(surface: Surface.Rubber));
                    ins.Box(0.38f, 0.13f, W - 0.24f, 2.04f, 1.185f, 0, "#3a3f47", O(surface: Surface.Plastic));
                    ins.Box(0.02f, 1.0f, W - 0.14f, vanB + 0.012f, 1.635f, 0, "#666c75", O(surface: Surface.Plastic));
                    var vanHip = new Vector3(1.39f, 1.0f, -(W / 2 - 0.5f));
                    VehicleModels.SteeringWheel(ins, vanHip.x + VehicleModels.DRIVER_HANDS.x, vanHip.y + VehicleModels.DRIVER_HANDS.y, vanHip.z, 0.2f, 0.85f);
                    VehicleModels.SeatBack(ins, vanHip.x, vanHip.y, vanHip.z, 0.48f);
                    VehicleModels.SeatBack(ins, vanHip.x, vanHip.y, -vanHip.z, 0.48f);
                    hip = vanHip;
                    // the sliding door's runner and the rear doors' seam
                    foreach (int s in new[] { -1, 1 }) b.Box(1.6f, 0.04f, 0.03f, -0.4f, 1.85f, s * (W / 2 + 0.005f), DARK);
                    b.Box(0.03f, 1.75f, 0.03f, -L / 2 - 0.005f, 1.35f, 0, DARK);
                    roofY = 2.42f;
                    beltY = 1.1f;
                    break;
                case Kind.bus:
                    // a single-deck bus: a tall box with a window band all round, the operator's colours below it
                    wheelR = 0.5f;
                    wb = 6.0f;
                    rideY = 0.32f;
                    roofY = 3.05f;
                    const string skirt = "#1f7a4d", cream = "#efe9d8", band = "#e2b23a";
                    b.Loft(new[] { S(rideY, 0, L - 0.1f, W - 0.06f, 0.18f), S(rideY + 0.1f, 0, L, W, 0.22f), S(1.15f, 0, L, W, 0.22f) }, cs, 0, 0, 0, skirt, body);
                    b.Box(L + 0.01f, 0.1f, W + 0.01f, 0, 1.2f, 0, band, O(gloss: 0.6f));
                    b.Loft(new[] { S(2.62f, 0, L, W, 0.22f), S(2.95f, 0, L - 0.04f, W - 0.04f, 0.2f), S(roofY, 0, L - 0.2f, W - 0.18f, 0.16f) }, cs, 0, 0, 0, cream, body);
                    // the windows: the saloon's band, lit warm after dark, and the tall windscreen
                    var saloon = night ? O(glow: 0.35f, surface: Surface.Glass) : glass;
                    b.Box(L - 2.4f, 1.36f, W + 0.01f, -0.9f, 1.93f, 0, night ? BUS_GLASS_LIT : GLASS, saloon);
                    gl.Box(0.06f, 1.75f, W - 0.12f, L / 2 - 0.02f, 1.85f, 0, GLASS, glass);
                    b.Box(L - 2.4f, 0.06f, W + 0.02f, -0.9f, 2.62f, 0, cream);
                    if (detail >= 1)
                        for (float x = -L / 2 + 1.2f; x < L / 2 - 2.6f; x += 1.55f)
                            foreach (int s in new[] { -1, 1 }) b.Box(0.07f, 1.36f, 0.03f, x, 1.93f, s * (W / 2 + 0.01f), cream);
                    // the doors on the kerb side (+z: the right, in right-hand traffic): front and middle
                    foreach (float dx in new[] { L / 2 - 1.15f, -0.6f }) gl.Box(1.1f, 2.35f, 0.03f, dx, 1.5f, W / 2 + 0.012f, GLASS, glass);
                    // (real-world pass 8) the driver's end, ahead of the saloon: the driver's big side window, the window by
                    // the front door and the panel behind it, and inside the floor, the dash, a wheel lying nearly flat, the
                    // ticket machine, the driver's seat and the driver
                    float bf = L / 2, sb = -0.9f + (L - 2.4f) / 2;
                    gl.Box(bf - 0.06f - sb, 1.37f, 0.03f, (bf - 0.06f + sb) / 2, 1.935f, -(W / 2 + 0.005f), GLASS, glass);
                    gl.Box(0.55f, 1.37f, 0.03f, bf - 0.33f, 1.935f, W / 2 + 0.005f, GLASS, glass);
                    b.Box(L / 2 - 1.7f - sb, 1.37f, 0.03f, (L / 2 - 1.7f + sb) / 2, 1.935f, W / 2 + 0.005f, cream);
                    ins.Box(bf - 0.08f - sb, 0.01f, W - 0.1f, (bf - 0.08f + sb) / 2, 1.256f, 0, "#3a3f47", O(surface: Surface.Rubber));
                    ins.Box(0.45f, 0.32f, W - 0.2f, bf - 0.3f, 1.41f, 0, "#24282f", O(surface: Surface.Plastic));
                    var busHip = new Vector3(bf - 1.05f, 1.45f, -(W / 2 - 0.6f));
                    VehicleModels.SteeringWheel(ins, busHip.x + VehicleModels.DRIVER_HANDS.x, busHip.y + VehicleModels.DRIVER_HANDS.y, busHip.z, 0.24f, 0.35f);
                    VehicleModels.SeatBack(ins, busHip.x, busHip.y, busHip.z);
                    ins.Box(0.22f, 0.3f, 0.2f, bf - 0.75f, 1.72f, -0.12f, "#3a414f", O(surface: Surface.Plastic));
                    hip = busHip;
                    look = 99;
                    // the destination display over the windscreen, glowing amber
                    b.Box(0.05f, 0.3f, W - 0.4f, L / 2 + 0.01f, 2.82f, 0, "#f0a020", O(glow: night ? 0.9f : 0.45f));
                    b.Box(0.8f, 0.3f, 0.05f, L / 2 - 0.9f, 2.82f, W / 2 + 0.02f, "#f0a020", O(glow: night ? 0.9f : 0.45f));
                    // the roof's air-conditioning pod
                    b.Box(2.2f, 0.22f, 1.6f, -1.5f, roofY + 0.1f, 0, "#d9d6cc", O(ao: 0.9f));
                    beltY = 1.2f;
                    break;
            }
            // wheels (a tyre with its hub), two axles
            int seg = detail >= 2 ? 14 : detail == 1 ? 10 : 8;
            float frontAxle = k == Kind.bus ? L / 2 - 2.6f : wb / 2 + (k == Kind.van ? 0.25f : 0.05f), rearAxle = frontAxle - wb;
            float track = W / 2 - (k == Kind.bus ? 0.32f : 0.16f);
            foreach (float ax in new[] { frontAxle, rearAxle })
                foreach (int s in new[] { -1, 1 })
                {
                    b.Cyl(wheelR, wheelR, k == Kind.bus ? 0.3f : 0.22f, seg, ax, wheelR, s * track, TYRE, O(rx: Mathf.PI / 2, gloss: 0.05f, surface: Surface.Rubber));
                    b.Cyl(wheelR * 0.58f, wheelR * 0.58f, k == Kind.bus ? 0.31f : 0.23f, seg, ax, wheelR, s * track, HUB, O(rx: Mathf.PI / 2, gloss: 0.7f, surface: Surface.Metal));
                }
            // bumpers, plates (white at the front, yellow at the back: British plates), mirrors, the grille
            float frontY = k == Kind.bus ? 0.5f : rideY + 0.12f;
            b.Box(0.14f, 0.22f, W - 0.1f, L / 2 - 0.04f, frontY, 0, DARK, O(gloss: 0.3f, surface: Surface.Plastic));
            b.Box(0.14f, 0.22f, W - 0.1f, -L / 2 + 0.04f, frontY, 0, DARK, O(gloss: 0.3f, surface: Surface.Plastic));
            b.Box(0.02f, 0.11f, 0.52f, L / 2 + 0.04f, frontY + 0.02f, 0, PLATE_FRONT, O(glow: night ? 0.12f : 0));
            b.Box(0.02f, 0.11f, 0.52f, -L / 2 - 0.04f, frontY + (k == Kind.van || k == Kind.bus ? 0.02f : 0.3f), 0, PLATE_REAR, O(glow: night ? 0.2f : 0));
            if (k != Kind.bus) b.Box(0.04f, 0.18f, W * 0.48f, L / 2 - 0.005f, frontY + 0.24f, 0, "#1a1c20", O(gloss: 0.5f));
            float mirrorX = k == Kind.van ? L / 2 - 1.2f : k == Kind.bus ? L / 2 - 0.2f : L / 2 - 1.55f;
            float mirrorY = k == Kind.bus ? 2.5f : beltY + 0.12f;
            foreach (int s in new[] { -1, 1 }) b.Box(0.12f, k == Kind.bus ? 0.32f : 0.1f, 0.18f, mirrorX, mirrorY, s * (W / 2 + 0.07f), DARK, O(gloss: 0.4f));
            // the lamps: head lamps (on after dark), tail lamps (on after dark, brighter braking) and a high brake lamp
            float headY = k == Kind.bus ? 0.75f : frontY + 0.24f, tailY = k == Kind.bus ? 0.9f : k == Kind.van ? 1.0f : beltY - 0.12f;
            foreach (int s in new[] { -1, 1 })
            {
                b.Box(0.05f, 0.13f, 0.36f, L / 2 + 0.005f, headY, s * (W / 2 - 0.3f), HEAD, night ? O(glow: 1) : O(gloss: 0.85f));
                string tc = brake ? TAIL_LIT : night ? "#d02420" : TAIL;
                var to = brake ? O(glow: 1) : night ? O(glow: 0.55f) : O(gloss: 0.8f);
                b.Box(0.05f, k == Kind.van || k == Kind.bus ? 0.36f : 0.15f, k == Kind.van || k == Kind.bus ? 0.14f : 0.34f, -L / 2 - 0.005f, tailY, s * (W / 2 - (k == Kind.van || k == Kind.bus ? 0.1f : 0.25f)), tc, to);
                // the indicators' amber, never lit (the traffic keeps to its lane)
                b.Box(0.05f, 0.06f, 0.1f, L / 2 + 0.006f, headY - 0.1f, s * (W / 2 - 0.12f), "#d58a2a", O(gloss: 0.8f));
            }
            if (k != Kind.bus) b.Box(0.04f, 0.04f, 0.3f, -L / 2 + (k == Kind.van ? 0.02f : 0.35f), roofY - 0.04f, 0, brake ? TAIL_LIT : TAIL, brake ? O(glow: 1) : O(gloss: 0.8f));
            // the inside under a car's glasshouse, the driver's hips a little under the belt and back from the screen's foot
            if (houseL > 0)
            {
                float front = houseX + houseL / 2;
                hip = new Vector3(front - 0.95f, houseY - 0.42f, -(W / 2 - 0.45f));
                CarInside(ins, front, houseX - houseL / 2, houseY, W, hip.Value);
                // the glasshouse's pillars in the body's paint: at the screen's corners, behind the front doors and at the back
                float rf = roofCx + roofLen / 2, rr = roofCx - roofLen / 2, br = houseX - houseL / 2, bw = (W - 0.14f) / 2, rw = roofW / 2;
                foreach (int s in new[] { -1, 1 })
                {
                    Strut(b, new Vector3(front - 0.06f, houseY, s * (bw - 0.03f)), new Vector3(rf - 0.04f, roofTop, s * (rw - 0.02f)), paint);
                    Strut(b, new Vector3(br + 0.08f, houseY, s * (bw - 0.03f)), new Vector3(rr + 0.06f, roofTop, s * (rw - 0.02f)), paint);
                    Strut(b, new Vector3(front - 1.3f, houseY, s * (bw - 0.02f)), new Vector3(front - 1.24f, roofTop, s * (rw - 0.01f)), paint);
                }
            }
            var opaque = b.Build($"traffic {key}");
            var inside = ins.Build($"traffic inside {key}", true);
            var glassMesh = gl.Build($"traffic glass {key}");
            var withDriver = driver && hip != null ? VehicleModels.Merged(new List<CombineInstance>
            {
                new CombineInstance { mesh = inside, transform = Matrix4x4.identity },
                VehicleModels.DriverAt(Matrix4x4.identity, new Vector3(hip.Value.x, hip.Value.y, -hip.Value.z), look, true),
            }, $"traffic inside and driver {key}") : null;
            var mesh = VehicleModels.Submeshes($"traffic {key}", opaque, withDriver ?? inside, glassMesh);
            foreach (var part in new[] { opaque, inside, glassMesh, withDriver }) if (part != null) VehicleModels.Drop(part);
            // moved so the front bumper sits on the origin
            var v = mesh.vertices;
            for (int i = 0; i < v.Length; i++) v[i].x -= L / 2;
            mesh.vertices = v;
            mesh.RecalculateBounds();
            return mesh;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Lorries: the game's truck models, wheels and all, made into one mesh

        /// <summary>
        /// A passing lorry's paint: its carrier's colour, and for a rigid lorry or an artic the body it carries after a slash
        /// ("#c8262c/curtain": a curtain-sider; "/reefer"; none a box van), as the game's own trucks have them (TrailerBodies).
        /// </summary>
        public static string LorryPaint(Kind k, string accent, double r)
        {
            if (k != Kind.rigid && k != Kind.artic) return accent;
            double curtain = k == Kind.artic ? 0.55 : 0.4;
            return r < curtain ? accent + "/curtain" : r < curtain + 0.12 ? accent + "/reefer" : accent;
        }

        static Mesh LorryMesh(Kind k, string paint, bool night, string key)
        {
            var tk = TruckKindOf(k);
            var spec = Sim.Config.Vehicles.TRUCK_SPECS[tk];
            int slash = paint.IndexOf('/');
            string accent = slash < 0 ? paint : paint.Substring(0, slash);
            var body = slash < 0 ? TrailerBody.box : paint.EndsWith("/curtain") ? TrailerBody.curtain : TrailerBody.reefer;
            var m = VehicleModels.Truck(tk, accent, k == Kind.artic && Hash(accent) % 2 == 0, 1, body);
            var parts = new List<CombineInstance>();
            // the model's origin is its front axle; the front bumper is frontOverhang ahead of it
            var toFront = Matrix4x4.Translate(new Vector3(-(float)spec.frontOverhang, 0, 0));
            int lod = 1;
            parts.Add(new CombineInstance { mesh = night ? m.bodyLit : m.body, transform = toFront });
            foreach (var w in m.wheels)
                parts.Add(new CombineInstance { mesh = VehicleModels.Wheel(w, w.z >= 0 ? 1 : -1, lod), transform = toFront * Matrix4x4.Translate(new Vector3(w.x, w.r, -w.z)) });
            var carrier = toFront;
            if (m.trailer != null)
            {
                var king = toFront * Matrix4x4.Translate(new Vector3(-(float)spec.links[0], 0, 0));
                parts.Add(new CombineInstance { mesh = night ? m.trailerLit : m.trailer, transform = king });
                foreach (var w in m.trailerWheels)
                    parts.Add(new CombineInstance { mesh = VehicleModels.Wheel(w, w.z >= 0 ? 1 : -1, lod), transform = king * Matrix4x4.Translate(new Vector3(w.x, w.r, -w.z)) });
                carrier = king;
            }
            if (m.shutter != null) parts.Add(new CombineInstance { mesh = m.shutter, transform = carrier * Matrix4x4.Translate(new Vector3(0, VehicleModels.ShutterTop(tk), 0)) });
            // a curtain-sider's or a reefer's barn doors, shut
            VehicleModels.ClosedDoors(tk, m, carrier, parts);
            // (real-world pass 8) the cab's inside with a driver at the wheel, and its glass, as submeshes of their own
            var opaque = VehicleModels.Merged(parts, $"traffic body {key}");
            Mesh inside = null, glass = null;
            if (m.interior != null)
                inside = VehicleModels.Merged(new List<CombineInstance>
                {
                    new CombineInstance { mesh = m.interior, transform = toFront },
                    VehicleModels.DriverAt(toFront, m.seat, Hash(paint) & 0xff, false),
                }, $"traffic inside {key}");
            if (m.glass != null) glass = VehicleModels.Merged(new List<CombineInstance> { new CombineInstance { mesh = m.glass, transform = toFront } }, $"traffic glass {key}");
            var mesh = VehicleModels.Submeshes($"traffic {key}", opaque, inside, glass);
            foreach (var part in new[] { opaque, inside, glass }) if (part != null) VehicleModels.Drop(part);
            return mesh;
        }
    }
}
