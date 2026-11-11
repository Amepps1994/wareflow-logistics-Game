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

        /// <summary>A vehicle's mesh: `lamps` bit 1 the head and tail lamps on, bit 2 the brake lamps, bit 4 a gritter's beacons lit.</summary>
        public static Mesh Get(Kind k, string paint, int lamps)
        {
            if (k == Kind.gritter) return VehicleModels.Gritter((lamps & 1) != 0, (lamps & 4) != 0);
            int detail = GraphicsQuality.Detail;
            string key = $"{k}:{paint}:{lamps}:{detail}";
            if (cache.TryGetValue(key, out var hit) && hit != null) return hit;
            Mesh m = Lorry(k) ? LorryMesh(k, paint, (lamps & 1) != 0, key) : Car(k, paint, (lamps & 1) != 0, (lamps & 2) != 0, detail, key);
            cache[key] = m;
            return m;
        }

        static GeoBuilder.PartOpts O(float rx = 0, float ry = 0, float rz = 0, float ao = 0, float top = 0, float gloss = 0, float glow = 0, float sx = 0, float sy = 0, float sz = 0, Surface? surface = null) =>
            new GeoBuilder.PartOpts { rx = rx, ry = ry, rz = rz, ao = ao, top = top, gloss = gloss, glow = glow, sx = sx, sy = sy, sz = sz, surface = surface };

        static GeoBuilder.LoftSection S(float y, float cx, float len, float w, float r) => new GeoBuilder.LoftSection(y, cx, len, w, r);

        // -------------------------------------------------------------------------------------------------------------
        // Cars, vans and buses (built centred on x = 0, then moved so the front bumper is at the origin)

        static Mesh Car(Kind k, string paint, bool night, bool brake, int detail, string key)
        {
            var b = new GeoBuilder { surface = Surface.Paint };
            float L = Length(k), W = Width(k);
            int cs = detail >= 2 ? 3 : 2;
            var body = O(ao: 0.82f, top: 1.06f, gloss: 0.62f);
            var glass = O(gloss: 0.9f, surface: Surface.Glass);
            float wheelR = 0.31f, wb = 2.6f, rideY = 0.3f;
            float beltY = 0.92f, roofY = 1.45f;
            switch (k)
            {
                case Kind.hatch:
                    // a hatchback: a short bonnet, the glasshouse back to an upright tail
                    b.Loft(new[] { S(rideY - 0.04f, 0, L - 0.25f, W - 0.12f, 0.3f), S(rideY + 0.12f, 0, L, W, 0.42f), S(0.78f, 0, L - 0.04f, W, 0.42f), S(beltY, -0.04f, L - 0.25f, W - 0.06f, 0.38f) }, cs, 0, 0, 0, paint, body);
                    b.Loft(new[] { S(beltY, -0.28f, 2.75f, W - 0.14f, 0.24f), S(1.36f, -0.52f, 1.95f, W - 0.42f, 0.2f), S(roofY, -0.58f, 1.72f, W - 0.5f, 0.16f) }, cs, 0, 0, 0, GLASS, glass);
                    b.Box(1.68f, 0.06f, W - 0.48f, -0.58f, roofY + 0.01f, 0, paint, O(top: 1.08f, gloss: 0.62f));
                    break;
                case Kind.saloon:
                    // a saloon or estate: a longer bonnet, the glasshouse in the middle, a boot (an estate's roof runs back)
                    wb = 2.8f;
                    bool estate = Hash(paint) % 3 == 0;
                    b.Loft(new[] { S(rideY - 0.04f, 0, L - 0.3f, W - 0.12f, 0.3f), S(rideY + 0.12f, 0, L, W, 0.45f), S(0.76f, 0, L - 0.05f, W, 0.45f), S(0.88f, 0, L - 0.32f, W - 0.06f, 0.4f) }, cs, 0, 0, 0, paint, body);
                    if (estate)
                    {
                        b.Loft(new[] { S(0.88f, -0.45f, 3.3f, W - 0.14f, 0.24f), S(1.36f, -0.7f, 2.75f, W - 0.42f, 0.2f), S(1.44f, -0.75f, 2.55f, W - 0.5f, 0.16f) }, cs, 0, 0, 0, GLASS, glass);
                        b.Box(2.5f, 0.06f, W - 0.48f, -0.75f, 1.45f, 0, paint, O(top: 1.08f, gloss: 0.62f));
                    }
                    else
                    {
                        b.Loft(new[] { S(0.88f, -0.2f, 2.85f, W - 0.14f, 0.24f), S(1.36f, -0.3f, 1.95f, W - 0.42f, 0.2f), S(1.43f, -0.32f, 1.75f, W - 0.5f, 0.16f) }, cs, 0, 0, 0, GLASS, glass);
                        b.Box(1.7f, 0.06f, W - 0.48f, -0.32f, 1.44f, 0, paint, O(top: 1.08f, gloss: 0.62f));
                    }
                    roofY = 1.44f;
                    break;
                case Kind.suv:
                    // an SUV: taller and squarer, roof rails
                    wheelR = 0.36f;
                    wb = 2.7f;
                    rideY = 0.42f;
                    beltY = 1.08f;
                    roofY = 1.68f;
                    b.Loft(new[] { S(rideY - 0.06f, 0, L - 0.3f, W - 0.1f, 0.3f), S(rideY + 0.14f, 0, L, W, 0.4f), S(0.98f, 0, L - 0.04f, W, 0.4f), S(beltY, -0.05f, L - 0.3f, W - 0.06f, 0.36f) }, cs, 0, 0, 0, paint, body);
                    b.Loft(new[] { S(beltY, -0.35f, 3.05f, W - 0.14f, 0.2f), S(1.6f, -0.5f, 2.55f, W - 0.36f, 0.16f), S(roofY, -0.52f, 2.45f, W - 0.42f, 0.12f) }, cs, 0, 0, 0, GLASS, glass);
                    b.Box(2.45f, 0.06f, W - 0.4f, -0.52f, roofY + 0.01f, 0, paint, O(top: 1.08f, gloss: 0.62f));
                    foreach (int s in new[] { -1, 1 }) b.Box(2.1f, 0.05f, 0.05f, -0.5f, roofY + 0.07f, s * (W / 2 - 0.28f), DARK);
                    // the plastic cladding round the arches and sills
                    foreach (int s in new[] { -1, 1 }) b.Box(L - 0.5f, 0.16f, 0.04f, 0, rideY + 0.08f, s * (W / 2 + 0.005f), DARK, O(surface: Surface.Plastic));
                    break;
                case Kind.van:
                    // a panel van: a short bonnet sloping into the windscreen, a tall load box behind
                    wheelR = 0.36f;
                    wb = 3.3f;
                    rideY = 0.4f;
                    b.Loft(new[] { S(rideY - 0.05f, 0, L - 0.25f, W - 0.1f, 0.25f), S(rideY + 0.12f, 0, L, W, 0.32f), S(1.0f, -0.02f, L - 0.04f, W, 0.32f), S(1.12f, -0.2f, L - 0.42f, W, 0.3f),
                        S(2.15f, -0.6f, L - 1.2f, W - 0.04f, 0.24f), S(2.42f, -0.68f, L - 1.4f, W - 0.14f, 0.16f) }, cs, 0, 0, 0, paint, body);
                    // the windscreen and the cab's side windows
                    b.Box(0.05f, 0.82f, W - 0.3f, L / 2 - 0.92f, 1.6f, 0, GLASS, O(rz: 0.62f, gloss: 0.9f, surface: Surface.Glass));
                    foreach (int s in new[] { -1, 1 }) b.Box(0.8f, 0.6f, 0.03f, L / 2 - 1.55f, 1.62f, s * (W / 2 - 0.01f), GLASS, glass);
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
                    b.Box(0.06f, 1.75f, W - 0.12f, L / 2 - 0.02f, 1.85f, 0, GLASS, glass);
                    b.Box(L - 2.4f, 0.06f, W + 0.02f, -0.9f, 2.62f, 0, cream);
                    if (detail >= 1)
                        for (float x = -L / 2 + 1.2f; x < L / 2 - 2.6f; x += 1.55f)
                            foreach (int s in new[] { -1, 1 }) b.Box(0.07f, 1.36f, 0.03f, x, 1.93f, s * (W / 2 + 0.01f), cream);
                    // the doors on the kerb side (+z: the right, in right-hand traffic): front and middle
                    foreach (float dx in new[] { L / 2 - 1.15f, -0.6f }) b.Box(1.1f, 2.35f, 0.03f, dx, 1.5f, W / 2 + 0.012f, GLASS, glass);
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
            var mesh = b.Build($"traffic {key}");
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
            var mesh = new Mesh { name = $"traffic {key}", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.CombineMeshes(parts.ToArray(), true, true);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
