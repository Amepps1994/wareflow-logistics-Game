using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using static WareFlow.Game.P;

namespace WareFlow.Game
{
    /// <summary>
    /// A wheel of a vehicle: its hub in the vehicle's frame (x along it, z across, the original's frame), radius, width,
    /// whether it steers, whether it is a pair of tyres side by side (a drive axle's twins), and its style (WheelStyle).
    /// </summary>
    public struct WheelSpec
    {
        public float x, z, r, w;
        public bool steer, dual;
        public WheelStyle style;
    }

    /// <summary>How a wheel is made: a truck's steel disc (ten nuts, vent holes), a van's (six nuts under a cap), a forklift's lugged tyre on a small rim.</summary>
    public enum WheelStyle { truck, van, forklift }

    /// <summary>The load space of a kind of truck, in the frame of the part that carries it.</summary>
    public struct LoadSpace
    {
        public float front, rear, bed, roof, inner;
    }

    public sealed class TruckMeshes
    {
        /// <summary>
        /// Cab (and box for rigid trucks), in the original's frame turned to Unity's by GeoBuilder, with its lamps (head
        /// lamps and marker lamps, and the tail lamps of a rigid truck or the yard tractor) in the same mesh: dark while it
        /// stands; bodyLit is the same body with each lens tagged to glow after dark, while it runs. The view swaps the two,
        /// so the lamps cost no renderer of their own (WithLamps).
        /// </summary>
        public Mesh body, bodyLit;
        /// <summary>Semi trailer, origin at the kingpin, with its tail and marker lamps dark and lit (null for a rigid truck).</summary>
        public Mesh trailer, trailerLit;
        /// <summary>A box van's roller shutter; null for a body with barn doors.</summary>
        public Mesh shutter;
        /// <summary>The body's barn doors (curtain-siders and reefers), each built about its hinge (VehicleModels.BarnDoor); null on a box van.</summary>
        public Mesh doorLeft, doorRight;
        public TrailerBody bodyStyle;
        /// <summary>
        /// The cab's windows (real-world pass 8), see-through (drawn with the cab glass material), and its inside: the dash,
        /// the wheel, the seats, the floor and the lining (drawn with the people's material, out of the weather), both in
        /// the body's frame; and where the driver's hips go in it (Unity's frame). Null for a vehicle without a cab.
        /// </summary>
        public Mesh glass, interior;
        public Vector3 seat;
        public List<WheelSpec> wheels = new List<WheelSpec>();
        public List<WheelSpec> trailerWheels = new List<WheelSpec>();
    }

    public sealed class ForkliftMeshes
    {
        /// <summary>
        /// The body; the outer mast (its frame at the foot of the uprights); the inner mast, which slides up inside the outer
        /// one (InnerLift); the fork carriage; and the work and tail lamps, lit and dark.
        /// </summary>
        public Mesh body, mast, inner, carriage, lamps, lampsDark;
        public List<WheelSpec> wheels = new List<WheelSpec>();
    }

    /// <summary>
    /// Procedural truck, yard tractor and forklift models (the original `render/models/vehicles.ts`), part for part:
    /// trucks built facing +x with the origin on the front axle at ground level (a semi trailer on its kingpin),
    /// forklifts facing +x about their centre with the mast, its inner channels and the fork carriage as meshes of their
    /// own. The wheels are separate meshes (Wheel), rolled and steered by the world view.
    ///
    /// The surfaces are told apart in the vertex colours' alpha (GeoBuilder's tags): glass, mirrors and bright metal are
    /// glossy and tyres and rubber matte, while painted bodywork keeps the vehicle material's own sheen; every lamp lens
    /// sits in a lamp mesh of its own, built lit (glowing after dark) and dark, which the view swaps as the vehicle starts
    /// and stops. Cargo boxes weather at one of three dirt levels (DirtOf: grime gathering low on the sides, road dirt over
    /// the wheels), and at the finest world detail (the Graphics setting's 2) small hard-edged parts are chamfered.
    /// </summary>
    public static partial class VehicleModels
    {
        const float WHEEL_R = 0.5f;
        /// <summary>Details stand off the surfaces they sit on by at least this much (two faces in one plane fight).</summary>
        const float OFF = 0.012f;
        const float PI = Mathf.PI;

        /// <summary>Gloss (GeoBuilder's smoothness tags): glass, mirrors, bright metal, dark lamp lenses, arch liners and rubber.</summary>
        const float GLASS = 0.85f, MIRROR = 0.9f, CHROME = 0.7f, LENS = 0.8f, LINER = 0.1f, RUBBER = 0.05f;
        /// <summary>How strongly each lamp glows after dark on its lit mesh: head and work lamps, tail lamps, amber marker lamps, the side markers along a box, front position lamps.</summary>
        const float HEAD = 1, TAIL = 0.9f, MARKER = 0.5f, SIDE_MARKER = 0.4f, POSITION = 0.35f;

        static GeoBuilder.PartOpts O(float rx = 0, float ry = 0, float rz = 0, float ao = 0, float top = 0, float gloss = 0, float glow = 0) =>
            new GeoBuilder.PartOpts { rx = rx, ry = ry, rz = rz, ao = ao, top = top, gloss = gloss, glow = glow };

        /// <summary>
        /// Whether the model now being built takes chamfered edges: the Graphics setting's finest world detail (Ultra and
        /// High), read as each build starts and kept in the caches' keys, so a change of setting builds the models again.
        /// </summary>
        static bool fine;

        static string FineKey => fine ? "fine" : "plain";

        /// <summary>A small hard-edged part: its edges chamfered at the finest detail (they catch the light under the tactical camera), a plain box below.</summary>
        static void Hard(GeoBuilder b, float w, float h, float d, float x, float y, float z, string color, GeoBuilder.PartOpts o = default)
        {
            if (fine) b.CBox(w, h, d, Mathf.Clamp(Mathf.Min(w, Mathf.Min(h, d)) * 0.22f, 0.006f, 0.03f), x, y, z, color, o);
            else b.Box(w, h, d, x, y, z, color, o);
        }

        /// <summary>
        /// A vehicle's lamps, built twice from the same lenses: lit, each lens tagged to glow after dark in its own colour (the
        /// shader adds it after its tone map, scaled by the night, so it can bloom), and dark, as glossy glass. The view swaps
        /// one mesh for the other as the vehicle starts and stops, so a parked truck stands dark with no material of its own
        /// (a MaterialPropertyBlock would take it out of the SRP Batcher).
        /// </summary>
        sealed class LampSet
        {
            readonly GeoBuilder lit = new GeoBuilder(), dark = new GeoBuilder();

            public void Box(float w, float h, float d, float x, float y, float z, string color, float glow, GeoBuilder.PartOpts o = default)
            {
                var off = o;
                off.gloss = LENS;
                dark.Box(w, h, d, x, y, z, color, off);
                o.glow = glow;
                lit.Box(w, h, d, x, y, z, color, o);
            }

            public void Build(string name, out Mesh on, out Mesh off)
            {
                on = lit.Build($"{name} lamps");
                off = dark.Build($"{name} lamps dark");
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Dirt

        /// <summary>How many dirt levels the trucks come in (DirtOf): clean, road-worn, grimy.</summary>
        public const int DIRT_LEVELS = 3;

        /// <summary>The fake AO at the foot of a cargo box's sides at each dirt level (GeoBuilder's ao): grime that gathers low and fades up the side.</summary>
        static readonly float[] SIDE_AO = { 0.88f, 0.82f, 0.76f };

        public static float SideAo(int dirt) => SIDE_AO[Mathf.Clamp(dirt, 0, DIRT_LEVELS - 1)];

        /// <summary>The side's grime `up` metres above its foot on a side `height` tall (its fake AO there), for what is laid on it to match: the accent band, the livery, the mud.</summary>
        public static float SideGrime(int dirt, float up, float height)
        {
            float ao = SideAo(dirt);
            return ao + (1 - ao) * Mathf.Min(1, 1.6f * Mathf.Max(0, up) / Mathf.Max(0.01f, height));
        }

        /// <summary>
        /// How much darker a part on the side (the carrier's accent band, its livery) is drawn on a truck of this dirt
        /// level than on a clean one: 1 on a clean truck, so the carrier's own colours (how a player tells carriers apart)
        /// stay as approved there, darker on road-worn and grimy ones.
        /// </summary>
        public static float SideGrimeOverClean(int dirt, float up, float height) => Mathf.Min(1, SideGrime(dirt, up, height) / Mathf.Max(0.01f, SideGrime(0, up, height)));

        /// <summary>A linear brightness factor as the factor on an sRGB hex colour that gives it (P.Shade scales the hex), near enough.</summary>
        static double HexFactor(float linear) => Mathf.Pow(Mathf.Clamp01(linear), 1 / 2.2f);

        /// <summary>How dirty a truck runs, fixed by its id so it keeps its look: about a third clean, nearly half road-worn, a fifth grimy.</summary>
        public static int DirtOf(string id)
        {
            unchecked
            {
                uint h = 2166136261u;
                if (id != null)
                    foreach (char ch in id)
                    {
                        h ^= ch;
                        h *= 16777619u;
                    }
                h ^= h >> 15;
                h *= 0x2c1b3c6du;
                h ^= h >> 12;
                uint k = h % 20;
                return k < 7 ? 0 : k < 16 ? 1 : 2;
            }
        }

        /// <summary>
        /// Road dirt thrown up by a group of wheels onto a cargo box's sides above them (road-worn and grimy trucks only): a
        /// thin skin under the accent band, from a dark foot fading up by its own fake AO to the side's own tone, warmed a touch.
        /// </summary>
        static void Mud(GeoBuilder b, float cx, float len, float hw, float y0, float sideHeight, int dirt)
        {
            if (dirt <= 0) return;
            const float H = 0.24f;
            string tone = CargoModels.Mul(Shade(truckWhite, HexFactor(SideGrime(dirt, H, sideHeight))), "#f6f2ea");
            foreach (int s in new[] { -1, 1 }) b.Box(len, H, 0.012f, cx, y0 + H / 2, s * (hw + 0.006f), tone, O(ao: dirt >= 2 ? 0.32f : 0.5f));
        }

        // -------------------------------------------------------------------------------------------------------------
        // Wheels

        static readonly Dictionary<string, Mesh> wheelCache = new Dictionary<string, Mesh>();

        /// <summary>The levels of detail of a wheel (LOD 0 close up, 2 far out) and the screen height (a share of the screen) at which each gives way to the next.</summary>
        public const int WHEEL_LODS = 3;
        public static readonly float[] WHEEL_LOD_AT = { 0.05f, 0.012f, 0 };

        /// <summary>
        /// A wheel at the origin, its axle along z, the face with the rim's dish towards +z (side > 0) or -z, at a level of
        /// detail: a lathe-turned tyre (bead, sidewall, rounded shoulders, a tread with its grooves, and lugs on a drive
        /// axle's or a forklift's), a dished rim with its lips and hub, the wheel nuts and the vent holes, and for a drive
        /// axle a second tyre inside the first. Cached by everything that makes it.
        /// </summary>
        public static Mesh Wheel(WheelSpec spec, int side, int lod)
        {
            side = side < 0 ? -1 : 1;
            lod = Mathf.Clamp(lod, 0, WHEEL_LODS - 1);
            string key = $"{spec.r}:{spec.w}:{spec.dual}:{spec.style}:{side}:{lod}";
            if (wheelCache.TryGetValue(key, out var hit) && hit != null) return hit;
            var b = new GeoBuilder();
            if (spec.dual)
            {
                float tw = spec.w / 2 - 0.015f;
                TyreAndRim(b, spec.r, tw, side * (tw / 2 + 0.015f), side, lod, spec.style, true, true);
                TyreAndRim(b, spec.r, tw, -side * (tw / 2 + 0.015f), side, lod, spec.style, false, true);
            }
            else TyreAndRim(b, spec.r, spec.w, 0, side, lod, spec.style, true, spec.style == WheelStyle.forklift);
            var m = b.Build($"wheel {key}", true);
            wheelCache[key] = m;
            return m;
        }

        static Vector2 V(float r, float y) => new Vector2(r, y);

        /// <summary>
        /// One tyre on its rim, centred at zc along the axle, `face` the side its outer face looks to (+1 +z, -1 -z): its
        /// profile turned round the axle (GeoBuilder.Lathe, which turns round y: a quarter turn about x lays it along z).
        /// `outer`: the wheel's own face (the dish, nuts and holes); an inner twin shows only its tyre and the rim's back.
        /// </summary>
        static void TyreAndRim(GeoBuilder b, float r, float w, float zc, int face, int lod, WheelStyle style, bool outer, bool lugs)
        {
            float hw = w / 2;
            int seg = lod == 0 ? 28 : lod == 1 ? 16 : 10;
            float rb = style == WheelStyle.truck ? r * 0.58f : style == WheelStyle.van ? r * 0.5f : r * 0.52f;
            var turn = O(rx: face * PI / 2, gloss: RUBBER);
            turn.surface = Surface.Rubber;
            // the tyre, run round as a lathe wants it: out along its back, over the tread, in down its face
            var tp = new List<Vector2> { V(rb * 1.02f, -hw * 0.8f) };
            if (lod < 2)
            {
                tp.Add(V(r * 0.8f, -hw * 0.98f));
                tp.Add(V(r * 0.935f, -hw * 0.93f));
            }
            tp.Add(V(r, -hw * 0.68f));
            if (lod == 0 && style != WheelStyle.forklift)
                foreach (float g in new[] { -0.3f, 0.3f })
                {
                    float depth = Mathf.Min(0.014f, r * 0.03f);
                    tp.Add(V(r, (g - 0.07f) * hw));
                    tp.Add(V(r - depth, (g - 0.05f) * hw));
                    tp.Add(V(r - depth, (g + 0.05f) * hw));
                    tp.Add(V(r, (g + 0.07f) * hw));
                }
            tp.Add(V(r, hw * 0.68f));
            if (lod < 2)
            {
                tp.Add(V(r * 0.935f, hw * 0.93f));
                tp.Add(V(r * 0.8f, hw * 0.98f));
            }
            tp.Add(V(rb * 1.02f, hw * 0.8f));
            b.Lathe(tp, seg, 0, 0, zc, tyre, turn, 40);
            // lugs across the tread of a drive axle's tyres and a forklift's, staggered either side of the middle
            if (lugs && lod == 0)
            {
                int n = style == WheelStyle.forklift ? 16 : 26;
                float lh = style == WheelStyle.forklift ? 0.022f : 0.014f;
                for (int k = 0; k < n; k++)
                {
                    float a = (k + 0.5f) * 2 * PI / n;
                    foreach (int s2 in new[] { -1, 1 })
                    {
                        var lo = O(rz: a + s2 * 0.06f, gloss: RUBBER);
                        lo.surface = Surface.Rubber;
                        b.Box(lh * 2, Mathf.Min(0.07f, r * 0.15f), hw * 0.4f, (r - lh * 0.5f) * Mathf.Cos(a + s2 * 0.06f), (r - lh * 0.5f) * Mathf.Sin(a + s2 * 0.06f), zc + s2 * hw * 0.42f, Shade(tyre, 1.08), lo);
                    }
                }
            }
            var steel = O(rx: face * PI / 2, gloss: CHROME);
            steel.surface = Surface.Metal;
            string rimC = style == WheelStyle.forklift ? "#c7ccd4" : rim;
            if (lod == 2)
            {
                // far out: the rim's face and hub as two discs
                b.Cyl(rb * 1.04f, rb * 1.04f, w * 0.82f, seg, 0, 0, zc, rimC, steel);
                if (outer) b.Cyl(rb * 0.36f, rb * 0.36f, w * 0.86f, 8, 0, 0, zc, hub, steel);
                return;
            }
            // the rim: its back flange, the barrel, the outer lip, then the dish falling in to the hub face and the hub
            var rp = new List<Vector2>
            {
                V(0, -hw * 0.45f), V(rb * 0.95f, -hw * 0.45f), V(rb * 1.07f, -hw * 0.62f), V(rb * 1.07f, -hw * 0.5f), V(rb * 0.97f, -hw * 0.4f),
                V(rb * 0.97f, hw * 0.5f), V(rb * 1.07f, hw * 0.62f), V(rb * 1.07f, hw * 0.72f), V(rb * 0.99f, hw * 0.72f),
            };
            if (!outer) rp.Add(V(0, hw * 0.6f));
            else if (style == WheelStyle.van)
            {
                // a van's plastic trim over the nuts: a shallow dome
                rp.Add(V(rb * 0.92f, hw * 0.6f));
                rp.Add(V(rb * 0.86f, hw * 0.72f));
                rp.Add(V(rb * 0.6f, hw * 0.8f));
                rp.Add(V(0, hw * 0.84f));
            }
            else
            {
                rp.Add(V(rb * 0.9f, hw * 0.52f));
                rp.Add(V(rb * 0.6f, hw * 0.36f));
                rp.Add(V(rb * 0.44f, hw * 0.38f));
                rp.Add(V(rb * 0.41f, hw * 0.52f));
                rp.Add(V(rb * 0.26f, hw * 0.56f));
                rp.Add(V(rb * 0.2f, hw * 0.72f));
                rp.Add(V(0, hw * 0.75f));
            }
            b.Lathe(rp, seg, 0, 0, zc, rimC, steel, 35);
            if (!outer || style == WheelStyle.van || lod > 0) return;
            // the wheel nuts round the hub and the vent holes in the dish
            int nuts = style == WheelStyle.truck ? 10 : 5;
            float nr = rb * 0.33f, nutZ = zc + face * hw * 0.46f;
            for (int k = 0; k < nuts; k++)
            {
                float a = k * 2 * PI / nuts;
                b.Cyl(rb * 0.055f, rb * 0.055f, hw * 0.16f, 6, nr * Mathf.Cos(a), nr * Mathf.Sin(a), nutZ, "#e3e7ee", steel);
            }
            if (style == WheelStyle.truck)
            {
                var dark = O(rx: face * PI / 2);
                dark.surface = Surface.None;
                for (int k = 0; k < 8; k++)
                {
                    float a = (k + 0.5f) * 2 * PI / 8;
                    b.Cyl(rb * 0.085f, rb * 0.085f, 0.006f, 8, rb * 0.74f * Mathf.Cos(a), rb * 0.74f * Mathf.Sin(a), zc + face * hw * 0.445f, "#1a1d24", dark);
                }
            }
        }

        static void Axle(List<WheelSpec> into, float x, float track, float r = WHEEL_R, bool dual = false, bool steer = false, WheelStyle style = WheelStyle.truck, float width = 0)
        {
            float w = width > 0 ? width : dual ? 0.56f : 0.36f;
            foreach (int side in new[] { -1, 1 }) into.Add(new WheelSpec { x = x, z = side * track, r = r, w = w, steer = steer, dual = dual, style = style });
        }

        static void Mudflap(GeoBuilder b, float x, float track, float r, float wide)
        {
            foreach (int s in new[] { -1, 1 }) b.Box(0.02f, r * 1.0f, wide, x - r - 0.12f, r * 0.55f, s * track, truckDark, O(gloss: RUBBER));
        }

        // -------------------------------------------------------------------------------------------------------------
        // Trucks

        /// <summary>
        /// The cab shared by all kinds; x0 is the front bumper, the cab spans back to x1. Its lamps go into `lamps`. The shell
        /// is lofted (GeoBuilder.Loft) from slices: rounded corners seen from above, the windscreen raked back, the roof
        /// crowned and drawn in at its edges; a van's cab (`bonnet` > 0) has a short bonnet ahead of a steeper screen. Every
        /// part on the front (windscreen and its rubber, wipers, sun visor, roof lamps, grille, badge) follows the rake.
        ///
        /// Real-world pass 8: the cab is open between the windows' foot and their head, so the driver can be seen at the
        /// wheel. The shell is lofted in two (below the windows, capped at their foot, and the roof above them), with the
        /// part behind the door windows (the sleeper, or a day cab's back) as a body of its own between them; the corner
        /// pillars stand at the front; the windscreen and the door windows go into `glass` (see-through), and the inside
        /// (dash, wheel, seats, floor, lining, a sleeper's curtain) into `inside` (CabInside). `seat` comes back as where the
        /// driver's hips go, in the original's frame (the driver's side is -z: left-hand drive, as the game's yard has it).
        /// </summary>
        static void Cab(GeoBuilder b, GeoBuilder glass, GeoBuilder inside, LampSet lamps, float x0, float x1, float width, float h0, float h1, string color, bool tall, string badge, float wheelR, out Vector3 seat, float bonnet = 0)
        {
            float len = x0 - x1;
            float hw = width / 2;
            float ch = h1 - h0;
            string seam = Shade(color, 0.72);
            float wsY = h1 - ch * 0.3f;
            float wsH = ch * 0.46f;
            // where the screen starts (its foot), how far it leans back (a van's further), and the bonnet's top
            float bonnetY = h0 + ch * 0.42f;
            float yb = bonnet > 0 ? bonnetY : wsY - wsH / 2;
            float rake = bonnet > 0 ? 0.62f : 0.14f;
            float rk = Mathf.Tan(rake);
            float FrontX(float y) => bonnet > 0 && y >= bonnetY - 0.001f ? x0 - bonnet - Mathf.Max(0, y - yb) * rk : bonnet > 0 ? x0 : x0 - Mathf.Max(0, y - yb) * rk;
            if (bonnet > 0)
            {
                // the screen of a van runs from the bonnet's back up to the roof
                wsY = (yb + h1 - 0.12f) / 2;
                wsH = h1 - 0.12f - yb - 0.06f;
            }
            float slope = bonnet > 0 ? 1 / Mathf.Cos(rake) : 1;
            var secs = new List<GeoBuilder.LoftSection>();
            void Sec(float y, float frontIn, float backIn, float sideIn, float r)
            {
                float fx = FrontX(y) - frontIn, bx = x1 + backIn;
                secs.Add(new GeoBuilder.LoftSection(y, (fx + bx) / 2, fx - bx, width - 2 * sideIn, r));
            }
            // the windows' foot and head (the windscreen's)
            float yS = wsY - wsH / 2, yT = wsY + wsH / 2;
            Sec(h0, 0.03f, 0.02f, 0.012f, 0.1f);
            Sec(h0 + 0.07f, 0, 0, 0, 0.16f);
            if (bonnet > 0)
            {
                // the bonnet: rounded down at its nose, nearly flat on top, meeting the screen in a crease
                Sec(bonnetY - 0.1f, 0, 0, 0.01f, 0.2f);
                Sec(bonnetY - 0.035f, 0.05f, 0, 0.025f, 0.2f);
                Sec(bonnetY, 0, 0, 0.035f, 0.22f);
                Sec(yS, 0, 0, 0.035f, 0.22f);
            }
            else Sec(yS, 0, 0, 0, 0.2f);
            // below the windows, capped at their foot (the cab's floor covers it inside)
            b.Loft(secs, fine ? 4 : 2, 0, 0, 0, color, O(ao: 0.86f));
            secs.Clear();
            // the roof over them, capped beneath (the lining covers it inside)
            Sec(yT, 0, 0, 0.02f, 0.22f);
            Sec(h1 - 0.05f, 0.04f, 0.02f, 0.05f, 0.2f);
            Sec(h1, 0.13f, 0.08f, 0.13f, 0.16f);
            b.Loft(secs, fine ? 4 : 2, 0, 0, 0, color, O(ao: 0.95f));
            // between them, the cab's back behind the door windows: a sleeper, a day cab's back, a van's bulkhead
            float xb = bonnet > 0 ? x1 + 0.1f : x1 + len * 0.45f;
            float rb = bonnet > 0 ? 0.045f : 0.2f;
            b.Loft(new[]
            {
                new GeoBuilder.LoftSection(yS, (x1 + xb) / 2, xb - x1, width, rb),
                new GeoBuilder.LoftSection(yT, (x1 + xb) / 2, xb - x1, width - 0.04f, rb),
            }, fine ? 4 : 2, 0, 0, 0, color, O(ao: 0.95f), false, false);
            // the corner pillars, leaning with the front, and the windscreen between them in its rubber
            float sx = FrontX(wsY);
            foreach (int s in new[] { -1, 1 }) b.Cyl(0.06f, 0.06f, wsH * slope + 0.04f, 8, sx - 0.07f, wsY, s * (hw - 0.075f), color, O(rz: rake));
            b.Box(0.05f, 0.05f, width - 0.2f, FrontX(yS + 0.02f) - 0.012f, yS + 0.02f, 0, truckDark, O(rz: rake));
            b.Box(0.05f, 0.05f, width - 0.24f, FrontX(yT - 0.02f) - 0.012f, yT - 0.02f, 0, truckDark, O(rz: rake));
            glass.Box(0.02f, wsH * slope, width - 0.2f, sx - 0.014f, wsY, 0, cabGlass, O(rz: rake, gloss: GLASS));
            // the door windows, from the pillar back into the cab's back (their front edge leans with the pillar), over the
            // door's black waist seal
            float gb = xb - 0.15f;
            foreach (int s in new[] { -1, 1 })
            {
                float fS = FrontX(yS) - 0.1f, fT = FrontX(yT) - 0.1f;
                glass.Loft(new[]
                {
                    new GeoBuilder.LoftSection(yS, (fS + gb) / 2, fS - gb, 0.02f, 0.004f, s * (hw - 0.016f)),
                    new GeoBuilder.LoftSection(yT, (fT + gb) / 2, fT - gb, 0.02f, 0.004f, s * (hw - 0.036f)),
                }, 1, 0, 0, 0, cabGlass, O(gloss: GLASS));
                b.Box(fS - xb, 0.03f, 0.02f, (fS + xb) / 2, yS + 0.012f, s * (hw - 0.004f), truckDark);
            }
            // the wipers parked along its foot
            float wy = yb + 0.06f;
            foreach (int s in new[] { -1, 1 }) b.Box(0.03f, 0.03f, width * 0.34f, FrontX(wy) + 0.04f + (bonnet > 0 ? 0.03f : 0), wy, s * width * 0.2f, truckDark, O(rz: rake));
            // amber marker lamps along the roof's front edge
            if (tall || ch >= 2) for (int k = -2; k <= 2; k++) lamps.Box(0.04f, 0.05f, 0.1f, FrontX(h1) - 0.17f, h1 + 0.005f, k * 0.38f, amber, MARKER);
            // the sun visor over the screen
            if (!tall && bonnet <= 0) b.Box(0.26f, 0.05f, width * 0.88f, FrontX(h1 - 0.07f) + 0.04f, h1 - 0.06f, 0, truckDark, O(rz: -0.22f));
            float dx0 = FrontX(h0 + ch * 0.5f) - 0.34f;
            float dx1 = x1 + len * (bonnet > 0 ? 0.3f : 0.1f);
            float stepX = x1 + (tall ? 0.6f : 0.4f) + (bonnet > 0 ? 0.3f : 0);
            foreach (int s in new[] { -1, 1 })
            {
                // the door's shut lines (up to the window) and handle, the steps, the side skirt (the window: above)
                float lz = s * (hw + OFF - 0.005f);
                float dy0 = h0 + 0.24f;
                float dy1 = Mathf.Min(h1 - 0.3f, yS - 0.03f);
                b.Box(0.02f, dy1 - dy0, 0.02f, dx0, (dy0 + dy1) / 2, lz, seam);
                b.Box(0.02f, dy1 - dy0, 0.02f, dx1, (dy0 + dy1) / 2, lz, seam);
                b.Box(len - 0.5f, 0.02f, 0.02f, (dx0 + dx1) / 2, dy0, lz, seam);
                Hard(b, 0.16f, 0.035f, 0.03f, dx1 + 0.18f, Mathf.Min(wsY - ch * 0.19f, yS - 0.12f), s * (hw + 0.01f), truckGrey, O(gloss: CHROME));
                // a grab handle beside the door
                b.Cyl(0.014f, 0.014f, ch * 0.42f, 6, dx1 - 0.06f, h0 + ch * 0.42f, s * (hw + 0.025f), truckGrey, O(gloss: CHROME));
                foreach (float y in new[] { h0 - 0.26f, h0 - 0.5f }) b.Box(0.4f, 0.05f, 0.3f, stepX, y, s * (hw - 0.12f), truckDark);
                b.Box(len - 0.3f, 0.2f, 0.02f, (x0 + x1) / 2 - 0.05f, h0 + 0.1f, s * (hw + OFF), truckDark);
                // the wheel arch's liner and its mudguard lip
                float archTop = Mathf.Max(h0 + 0.3f, 2 * wheelR + 0.12f);
                b.Box(2 * wheelR + 0.24f, archTop - h0, 0.02f, 0, (archTop + h0) / 2, s * (hw + 2 * OFF), "#1d222c", O(gloss: LINER));
                b.Box(2 * wheelR + 0.3f, 0.05f, 0.1f, 0, archTop + 0.02f, s * (hw - 0.02f), truckDark, O(gloss: LINER));
                // the mirrors on their arm: the main glass and a wide-angle one below it
                float mx = bonnet > 0 ? x0 - bonnet - 0.15f : x0;
                b.Box(0.34f, 0.04f, 0.04f, mx - 0.02f, h1 - 0.5f - (bonnet > 0 ? 0.25f : 0), s * (hw + 0.14f), truckDark, O(ry: -s * 0.55f));
                Hard(b, 0.1f, 0.56f, 0.17f, mx + 0.1f, h1 - 0.74f - (bonnet > 0 ? 0.25f : 0), s * (hw + 0.3f), truckDark);
                b.Box(0.02f, 0.48f, 0.13f, mx + 0.155f, h1 - 0.74f - (bonnet > 0 ? 0.25f : 0), s * (hw + 0.3f), mirror, O(gloss: MIRROR));
                if (bonnet <= 0)
                {
                    Hard(b, 0.08f, 0.18f, 0.13f, mx + 0.1f, h1 - 1.16f, s * (hw + 0.29f), truckDark);
                    b.Box(0.015f, 0.14f, 0.1f, mx + 0.145f, h1 - 1.16f, s * (hw + 0.29f), mirror, O(gloss: MIRROR));
                }
            }
            // the grille with its bars and badge, the bumper, the plate, the head, position and fog lamps
            float gy = bonnet > 0 ? h0 + (bonnetY - h0) * 0.62f : h0 + ch * 0.24f;
            float gh = bonnet > 0 ? (bonnetY - h0) * 0.42f : ch * 0.3f;
            Hard(b, 0.08f, gh, width * (bonnet > 0 ? 0.56f : 0.7f), x0 + 0.01f, gy, 0, truckDark);
            for (int k = -1; k <= 1; k++) b.Box(0.02f, 0.03f, width * (bonnet > 0 ? 0.5f : 0.64f), x0 + 0.06f, gy + k * gh * 0.28f, 0, Shade(truckDark, 1.6), O(gloss: CHROME));
            b.Box(0.03f, 0.14f, 0.14f, x0 + 0.065f, gy + gh * 0.5f + 0.1f, 0, badge);
            Hard(b, 0.26f, 0.4f, width * 1.0f, x0 - 0.04f, h0 - 0.01f, 0, truckDark, O(gloss: CHROME));
            b.Box(0.015f, 0.11f, 0.52f, x0 + 0.0975f, h0 - 0.06f, 0, plate);
            float ly = bonnet > 0 ? bonnetY - 0.13f : h0 + 0.07f;
            float lx = bonnet > 0 ? x0 + 0.005f : x0 + 0.105f;
            foreach (int s in new[] { -1, 1 })
            {
                lamps.Box(0.03f, bonnet > 0 ? 0.13f : 0.16f, bonnet > 0 ? 0.3f : 0.42f, lx, ly, s * width * (bonnet > 0 ? 0.36f : 0.32f), headlight, HEAD);
                lamps.Box(0.03f, bonnet > 0 ? 0.13f : 0.16f, 0.12f, lx, ly, s * width * 0.45f, amber, POSITION);
                // the fog lamps stay off
                b.Box(0.02f, 0.07f, 0.14f, x0 + 0.1f, h0 - 0.12f, s * width * 0.3f, headlight, O(gloss: LENS));
            }
            if (tall)
            {
                // the high roof's air deflector, its visor and the side deflectors behind the doors
                b.Loft(new[]
                {
                    new GeoBuilder.LoftSection(h1 - 0.02f, x1 + len * 0.36f, len * 0.68f, width * 0.95f, 0.22f),
                    new GeoBuilder.LoftSection(h1 + 0.32f, x1 + len * 0.31f, len * 0.6f, width * 0.94f, 0.22f),
                    new GeoBuilder.LoftSection(h1 + 0.52f, x1 + len * 0.27f, len * 0.5f, width * 0.9f, 0.18f),
                }, fine ? 4 : 2, 0, 0, 0, color, O(ao: 0.95f));
                b.Box(0.3f, 0.05f, width * 0.9f, FrontX(h1 - 0.12f) + 0.06f, h1 - 0.12f, 0, truckDark, O(rz: -0.25f));
                foreach (int s in new[] { -1, 1 }) Hard(b, 0.4f, ch * 0.7f, 0.4f, x1 - 0.18f, h0 + ch * 0.55f, s * (hw - 0.21f), color, O(ao: 0.9f));
            }
            // the driver's seat: the hips a little under the windows' foot, the hands on a wheel that stands well back from
            // the screen (further on a lorry than a van), on the driver's side
            float hipY = yS - 0.12f;
            float wheelX = FrontX(hipY + DRIVER_HANDS.y) - (bonnet > 0 ? 0.3f : 0.42f);
            seat = new Vector3(wheelX - DRIVER_HANDS.x, hipY, -(hw - 0.5f));
            CabInside(inside, lamps, FrontX(yS + 0.15f) - 0.04f, FrontX(yT) - 0.05f, xb, width, yS, yT, seat, tall, bonnet > 0 ? 0.75f : 0.6f);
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

        /// <summary>
        /// The cargo box with the carrier's accent band: hollow, lined, its rear frame, lights, plate and underride guard. Its
        /// sides gather grime towards their foot at the truck's dirt level, the band shaded to match; its lamps go into `lamps`.
        /// </summary>
        static void CargoBox(GeoBuilder b, LampSet lamps, float x0, float x1, float width, float y0, float y1, string accent, int dirt, bool barn = false)
        {
            float len = x0 - x1;
            float cx = (x0 + x1) / 2;
            float hw = width / 2;
            float h = y1 - y0;
            float sideH = h - 0.1f;
            float ao = SideAo(dirt);
            const float wall = 0.05f;
            const float floorT = 0.12f;
            foreach (int s in new[] { -1, 1 }) b.RBox(len, sideH, wall, 0.02f, cx, y0 + sideH / 2, s * (hw - wall / 2), truckWhite, O(ao: ao));
            b.Box(0.06f, sideH, width - 2 * wall, x0 - 0.03f, y0 + sideH / 2, 0, truckWhite, O(ao: ao));
            b.Box(len, floorT, width, cx, y0 - floorT / 2, 0, truckGrey);
            b.RBox(len, 0.1f, width, 0.04f, cx, y1 - 0.05f, 0, truckWhite, O(top: 0.97f));
            const string lining = "#a39a8c";
            float ix0 = x1 + REAR_DEPTH + 0.01f;
            float ilen = x0 - 0.065f - ix0;
            foreach (int s in new[] { -1, 1 }) b.Box(ilen, h - 0.16f, 0.012f, ix0 + ilen / 2, y0 + (h - 0.16f) / 2 + 0.01f, s * (hw - wall - 0.007f), lining);
            b.Box(0.012f, h - 0.16f, width - 2 * wall - 0.03f, x0 - 0.067f, y0 + (h - 0.16f) / 2 + 0.01f, 0, Shade(lining, 0.86));
            b.Box(ilen, 0.006f, width - 2 * wall - 0.03f, ix0 + ilen / 2, y0 + 0.003f, 0, "#6e655a");
            b.Box(ilen, 0.012f, width - 2 * wall - 0.03f, ix0 + ilen / 2, y1 - 0.106f, 0, Shade(lining, 0.75));
            // the accent band darkened with the side behind it at its middle on a dirty truck (as approved on a clean one)
            string band = Shade(accent, HexFactor(SideGrimeOverClean(dirt, 0.42f, sideH)));
            foreach (int s in new[] { -1, 1 })
            {
                b.Box(len * 0.995f, 0.34f, 0.02f, cx, y0 + 0.42f, s * (hw + 0.01f), band);
                b.Box(len * 0.98f, 0.06f, 0.03f, cx, y0 + 0.12f, s * (hw + 0.015f), truckGrey);
                foreach (float k in new[] { 0.15f, 0.5f, 0.85f }) lamps.Box(0.1f, 0.05f, 0.02f, x1 + len * k, y0 + 0.19f, s * (hw + 0.035f), amber, SIDE_MARKER);
                b.Box(len * 0.96f, 0.05f, 0.06f, cx, y1 + 0.025f, s * (hw - 0.04f), truckGrey);
            }
            for (int k = 1; k <= 3; k++) b.Box(0.05f, 0.03f, width * 0.84f, x1 + (len * k) / 4, y1 + 0.015f, 0, truckGrey);
            float fx = x1 + REAR_DEPTH / 2 - 0.012f;
            foreach (int s in new[] { -1, 1 }) Hard(b, REAR_DEPTH, h - 0.1f, REAR_POST, fx, y0 + (h - 0.1f) / 2, s * (hw - REAR_POST / 2 + 0.012f), truckGrey);
            Hard(b, REAR_DEPTH, REAR_HEADER, width - 2 * REAR_POST + 0.024f, fx, y1 - 0.1f - REAR_HEADER / 2, 0, truckGrey);
            b.Box(REAR_DEPTH + 0.02f, 0.05f, width - 2 * REAR_POST + 0.024f, fx - 0.005f, y0 - 0.019f, 0, truckDark);
            // (barn doors would cover lamps on the rear posts: theirs go on a light bar under the floor, TrailerBodies)
            if (barn) RearLampsBarn(b, lamps, x1, width, y0, y1);
            else
                foreach (int s in new[] { -1, 1 })
                {
                    lamps.Box(0.05f, 0.16f, 0.08f, x1 - 0.035f, y0 + 0.25f, s * (hw - 0.05f), taillight, TAIL);
                    lamps.Box(0.05f, 0.12f, 0.06f, x1 - 0.035f, y1 - 0.25f, s * (hw - 0.05f), amber, MARKER);
                }
            b.Box(0.02f, 0.11f, 0.5f, x1 - 0.022f, y0 - 0.17f, 0, plate);
            Hard(b, 0.12f, 0.12f, width * 0.9f, x1 + 0.1f, y0 - 0.32f, 0, truckDark);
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

        static readonly Dictionary<TruckKind, Mesh> shutterCache = new Dictionary<TruckKind, Mesh>();

        /// <summary>A truck's roller shutter, built with its top edge at y = 0 and hanging down, in the frame of the part carrying the box (one per kind).</summary>
        static Mesh Shutter(TruckKind kind)
        {
            if (shutterCache.TryGetValue(kind, out var hit) && hit != null) return hit;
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
            return shutterCache[kind] = b.Build($"shutter {kind}");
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
        static readonly Dictionary<string, TruckMeshes> semiCabCache = new Dictionary<string, TruckMeshes>();

        /// <summary>
        /// A truck of a kind in a carrier's colours at a dirt level (DirtOf), cached by all of them and the world detail; a
        /// semi's tractor unit is cached without the dirt (only its trailer's box weathers) and the shutter by kind alone.
        /// </summary>
        public static TruckMeshes Truck(TruckKind kind, string accent, bool cabAccent, int dirt = 0, TrailerBody body = TrailerBody.box)
        {
            fine = GraphicsQuality.Detail >= 2;
            dirt = Mathf.Clamp(dirt, 0, DIRT_LEVELS - 1);
            // (a Luton van is only ever a box)
            if (kind == TruckKind.van) body = TrailerBody.box;
            string key = $"{kind}:{accent}:{cabAccent}:{dirt}:{FineKey}:{body}";
            if (truckCache.TryGetValue(key, out var hit)) return hit;
            var spec = Sim.Config.Vehicles.TRUCK_SPECS[kind];
            string cabColor = cabAccent ? accent : truckWhite;
            float width = F(spec.width);
            float track = width / 2 - 0.22f;
            float hw = width / 2;
            var o = new TruckMeshes();
            if (kind == TruckKind.semi)
            {
                var cab = SemiCab(spec, accent, cabColor);
                o.body = cab.body;
                o.bodyLit = cab.bodyLit;
                o.wheels = cab.wheels;
                o.glass = cab.glass;
                o.interior = cab.interior;
                o.seat = cab.seat;
                var tr = new GeoBuilder();
                var trLamps = new LampSet();
                const float front = 1.25f, y0 = 1.3f, y1 = 4.05f;
                float tl = F(spec.links[1]);
                float rear = -(tl + F(spec.rearOverhang));
                CargoBody(tr, trLamps, kind, body, front, rear, width, y0, y1, accent, dirt);
                if (body == TrailerBody.reefer) ReeferTank(tr, hw);
                Mud(tr, -tl, 1.1f + 2 * WHEEL_R + 0.6f, hw, y0, y1 - y0 - 0.1f, dirt);
                tr.Box(tl + 1.2f, 0.26f, 1.0f, rear / 2 + 0.2f, 1.12f, 0, truckDark);
                foreach (int s in new[] { -1, 1 }) Hard(tr, 0.14f, 0.95f, 0.14f, -1.6f, 0.6f, s * 0.85f, truckDark);
                tr.Box(0.5f, 0.08f, 0.3f, -1.6f, 0.12f, 0.85f, truckDark);
                tr.Box(0.5f, 0.08f, 0.3f, -1.6f, 0.12f, -0.85f, truckDark);
                UnderrunBars(tr, -2.1f, -tl + 1.3f, hw, 0.6f);
                // a trailer's wide single tyres
                Axle(o.trailerWheels, -tl + 0.55f, track, WHEEL_R, false, false, WheelStyle.truck, 0.42f);
                Axle(o.trailerWheels, -tl - 0.55f, track, WHEEL_R, false, false, WheelStyle.truck, 0.42f);
                foreach (int s in new[] { -1, 1 }) tr.Box(2.3f, 0.06f, 0.64f, -tl, 1.03f, s * track, truckDark);
                Mudflap(tr, -tl - 0.55f, track, WHEEL_R, 0.5f);
                WithLamps(tr.Build($"trailer {key}"), trLamps, $"trailer {key}", out o.trailer, out o.trailerLit);
            }
            else
            {
                var b = new GeoBuilder();
                var lamps = new LampSet();
                float fo = F(spec.frontOverhang);
                float wb = F(spec.links[0]);
                float rear = -(wb + F(spec.rearOverhang));
                bool van = kind == TruckKind.van;
                float cabBack = van ? -0.95f : -1.25f;
                float r = van ? 0.42f : WHEEL_R;
                float y0 = van ? 0.85f : 1.0f, y1 = van ? 3.0f : 3.55f;
                GeoBuilder glass = new GeoBuilder(), inside = new GeoBuilder();
                Cab(b, glass, inside, lamps, fo, cabBack, width, van ? 0.7f : 0.82f, van ? 2.55f : 2.95f, cabColor, false, accent, r, out var seat, van ? 0.55f : 0);
                CabParts(o, $"{kind}:{FineKey}", glass, inside, seat);
                // a Luton van's box reaches forward over its cab roof
                if (van) b.Loft(new[]
                {
                    new GeoBuilder.LoftSection(2.62f, cabBack + 0.36f, 0.86f, width - 0.04f, 0.12f),
                    new GeoBuilder.LoftSection(2.7f, cabBack + 0.4f, 0.96f, width, 0.15f),
                    new GeoBuilder.LoftSection(y1 - 0.05f, cabBack + 0.42f, 1.0f, width, 0.15f),
                    new GeoBuilder.LoftSection(y1, cabBack + 0.4f, 0.94f, width - 0.04f, 0.12f),
                }, fine ? 3 : 2, 0, 0, 0, truckWhite, O(ao: 0.92f));
                b.Box(wb + F(spec.rearOverhang) + 0.4f, 0.3f, 1.05f, (rear + fo) / 2 - 0.2f, 0.62f, 0, truckDark);
                CargoBody(b, lamps, kind, body, cabBack - 0.08f, rear, width, y0, y1, accent, dirt);
                Mud(b, -wb, 2 * r + 0.6f, hw, y0, y1 - y0 - 0.1f, dirt);
                Axle(o.wheels, 0, track, r, false, true, van ? WheelStyle.van : WheelStyle.truck);
                Axle(o.wheels, -wb, track, r, !van, false, van ? WheelStyle.van : WheelStyle.truck);
                Mudflap(b, -wb, track, r, van ? 0.4f : 0.5f);
                if (!van)
                {
                    foreach (int s in new[] { -1, 1 }) b.Box(1.3f, 0.06f, 0.64f, -wb, 1.02f, s * track, truckDark);
                    UnderrunBars(b, cabBack - 0.35f, -wb + 1.3f, hw, 0.5f);
                }
                WithLamps(b.Build($"truck {key}"), lamps, $"truck {key}", out o.body, out o.bodyLit);
            }
            // a box van rolls its shutter up; curtain-siders and reefers have barn doors (TrailerBodies)
            o.bodyStyle = body;
            if (body == TrailerBody.box) o.shutter = Shutter(kind);
            else
            {
                o.doorRight = BarnDoor(kind, 1);
                o.doorLeft = BarnDoor(kind, -1);
            }
            truckCache[key] = o;
            return o;
        }

        /// <summary>A semi's tractor unit in a carrier's colours: its cab, chassis, aluminium tanks, fifth wheel, wheels and lamps.</summary>
        static TruckMeshes SemiCab(Sim.Config.TruckSpec spec, string accent, string cabColor)
        {
            string key = $"{accent}:{cabColor}:{FineKey}";
            if (semiCabCache.TryGetValue(key, out var hit)) return hit;
            var o = new TruckMeshes();
            var t = new GeoBuilder();
            var lamps = new LampSet();
            float width = F(spec.width);
            float track = width / 2 - 0.22f;
            float fo = F(spec.frontOverhang);
            float wb = F(spec.links[0]);
            GeoBuilder glass = new GeoBuilder(), inside = new GeoBuilder();
            Cab(t, glass, inside, lamps, fo, -1.75f, width, 0.95f, 3.15f, cabColor, true, accent, WHEEL_R, out var seat);
            CabParts(o, $"semi:{FineKey}", glass, inside, seat);
            t.Box(wb + 1.6f, 0.32f, 1.1f, -(wb + 1.6f) / 2 + 0.2f, 0.78f, 0, truckDark);
            t.Cyl(0.62f, 0.62f, 0.12f, 16, -wb, 1.02f, 0, "#3a4150");
            foreach (int s in new[] { -1, 1 }) t.Cyl(0.32f, 0.32f, 1.1f, 12, -1.9f, 0.72f, s * 0.95f, truckGrey, O(rz: PI / 2, gloss: CHROME));
            Axle(o.wheels, 0, track, WHEEL_R, false, true);
            Axle(o.wheels, -wb + 0.55f, track, WHEEL_R, true);
            Axle(o.wheels, -wb - 0.55f, track, WHEEL_R, true);
            foreach (int s in new[] { -1, 1 }) t.Box(2.3f, 0.06f, 0.64f, -wb, 1.03f, s * track, truckDark);
            Mudflap(t, -wb - 0.55f, track, WHEEL_R, 0.5f);
            // (real-world pass 8) the catwalk behind the cab: a tread-plate deck on its frame over the chassis, a grab handle
            // on the cab's back, and the post the air lines to the trailer hang from (WorldCabs.SyncCouplings draws the lines)
            t.Box(0.3f, 0.22f, 0.9f, -1.95f, 1.05f, 0, truckDark);
            t.Box(0.36f, 0.04f, 1.0f, -1.95f, 1.18f, 0, truckGrey, O(gloss: CHROME));
            for (int k = -3; k <= 3; k++) t.Box(0.34f, 0.006f, 0.02f, -1.95f, 1.203f, k * 0.13f, Shade(truckGrey, 0.78));
            t.Cyl(0.015f, 0.015f, 0.55f, 6, -1.77f, 1.75f, -0.55f, truckGrey, O(gloss: CHROME));
            t.Cyl(0.025f, 0.025f, 1.05f, 6, AIRLINE_POST.x, 1.72f, -AIRLINE_POST.z, truckDark);
            t.Box(0.12f, 0.03f, 0.3f, AIRLINE_POST.x, AIRLINE_POST.y, -AIRLINE_POST.z, truckDark);
            WithLamps(t.Build($"cab {key}"), lamps, $"cab {key}", out o.body, out o.bodyLit);
            semiCabCache[key] = o;
            return o;
        }

        static readonly TruckMeshes[] tractorCache = new TruckMeshes[2];

        /// <summary>
        /// A body and its lamp set made into two whole meshes, the lamps dark and lit (the parts are destroyed once
        /// combined, so only the two meshes the view draws are kept).
        /// </summary>
        static void WithLamps(Mesh body, LampSet lamps, string name, out Mesh dark, out Mesh lit)
        {
            lamps.Build(name, out var on, out var off);
            if (on == null || on.vertexCount == 0)
            {
                dark = lit = body;
                DropMesh(on);
                DropMesh(off);
                return;
            }
            dark = Combined(body, off, $"{name} lamps dark");
            lit = Combined(body, on, $"{name} lamps lit");
            DropMesh(body);
            DropMesh(on);
            DropMesh(off);
        }

        static Mesh Combined(Mesh a, Mesh b, string name)
        {
            var m = new Mesh { name = name };
            if (a.vertexCount + b.vertexCount > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.CombineMeshes(new[]
            {
                new CombineInstance { mesh = a, transform = Matrix4x4.identity },
                new CombineInstance { mesh = b, transform = Matrix4x4.identity },
            }, true, false);
            return m;
        }

        static void DropMesh(Mesh m)
        {
            if (m == null) return;
            if (Application.isPlaying) Object.Destroy(m);
            else Object.DestroyImmediate(m);
        }

        /// <summary>YT-1, a terminal tractor: built facing +x with the origin on the front axle; wheelbase 2.9 m (one per world detail).</summary>
        public static TruckMeshes Tractor()
        {
            fine = GraphicsQuality.Detail >= 2;
            int slot = fine ? 1 : 0;
            if (tractorCache[slot] != null) return tractorCache[slot];
            var b = new GeoBuilder();
            var lamps = new LampSet();
            const float wb = 2.9f, fo = 0.9f, ro = 0.8f, W = 2.4f;
            string Or = tractorOrange, OD = tractorOrangeDark;
            b.Box(wb + fo + ro - 0.15f, 0.36f, 1.05f, (fo - wb - ro) / 2, 0.78f, 0, truckDark);
            Hard(b, 0.26f, 0.34f, W * 0.96f, fo - 0.12f, 0.62f, 0, truckDark);
            b.Box(0.3f, 0.06f, 0.7f, fo - 0.2f, 0.42f, 0.62f, truckGrey);
            // the engine's hood beside the cab, rounded at its nose and crowned on top
            b.Loft(new[]
            {
                new GeoBuilder.LoftSection(0.95f, fo - 1.05f, 1.85f, 1.1f, 0.12f, -0.6f),
                new GeoBuilder.LoftSection(1.55f, fo - 1.05f, 1.85f, 1.1f, 0.16f, -0.6f),
                new GeoBuilder.LoftSection(1.66f, fo - 1.08f, 1.76f, 1.0f, 0.14f, -0.6f),
                new GeoBuilder.LoftSection(1.7f, fo - 1.1f, 1.66f, 0.88f, 0.1f, -0.6f),
            }, fine ? 3 : 2, 0, 0, 0, Or, O(ao: 0.9f));
            foreach (float k in new[] { -0.3f, -0.15f, 0f, 0.15f }) b.Box(0.5f, 0.012f, 0.03f, fo - 1.3f, 1.7f, -0.6f + k * 1.3f, OD);
            b.Box(0.05f, 0.36f, 0.86f, fo - 0.12f, 1.3f, -0.6f, truckDark);
            lamps.Box(0.05f, 0.12f, 0.26f, fo - 0.11f, 1.52f, -0.98f, headlight, HEAD);
            const float cx0 = fo - 0.2f, cx1 = -1.0f;
            float ccx = (cx0 + cx1) / 2, cl = cx0 - cx1;
            b.RBox(cl, 0.62f, 1.12f, 0.1f, ccx, 1.31f, 0.6f, Or, O(ao: 0.88f));
            // the glasshouse: a waist rail, four corner posts and a glazed panel on every side, under a crowned roof
            b.RBox(cl + 0.02f, 0.12f, 1.14f, 0.05f, ccx, 1.66f, 0.6f, Or, O(ao: 0.95f));
            foreach (float px in new[] { cx0 - 0.04f, cx1 + 0.04f })
                foreach (float pz in new[] { 0.08f, 1.12f }) b.RBox(0.08f, 1.12f, 0.08f, 0.025f, px, 2.28f, pz, Or);
            b.Box(cl - 0.14f, 0.06f, 0.06f, ccx, 2.03f, 1.15f, Or);
            b.Box(cl - 0.14f, 0.06f, 0.06f, ccx, 2.03f, 0.05f, Or);
            // (real-world pass 8: the panes see-through, the driver at the wheel inside: TractorInside)
            var glass = new GeoBuilder();
            var inside = new GeoBuilder();
            glass.Box(0.03f, 1.0f, 0.94f, cx0 - 0.03f, 2.27f, 0.6f, cabGlass, O(gloss: GLASS));
            glass.Box(0.03f, 1.0f, 0.94f, cx1 + 0.03f, 2.27f, 0.6f, cabGlass, O(gloss: GLASS));
            glass.Box(cl - 0.14f, 1.0f, 0.03f, ccx, 2.27f, 1.12f, cabGlass, O(gloss: GLASS));
            glass.Box(cl - 0.14f, 1.0f, 0.03f, ccx, 2.27f, 0.08f, cabGlass, O(gloss: GLASS));
            var tractorSeat = TractorInside(inside, lamps, cx0, cx1);
            // the door's handle and the wiper on the screen
            Hard(b, 0.03f, 0.18f, 0.03f, cx1 + 0.2f, 1.95f, 1.16f, truckGrey, O(gloss: CHROME));
            b.Box(0.02f, 0.5f, 0.025f, cx0 - 0.005f, 2.0f, 0.6f, truckDark, O(rx: 0.6f));
            b.Loft(new[]
            {
                new GeoBuilder.LoftSection(2.8f, ccx, cl + 0.12f, 1.22f, 0.08f, 0.6f),
                new GeoBuilder.LoftSection(2.88f, ccx, cl + 0.14f, 1.24f, 0.1f, 0.6f),
                new GeoBuilder.LoftSection(2.95f, ccx, cl - 0.04f, 1.06f, 0.08f, 0.6f),
            }, fine ? 3 : 2, 0, 0, 0, truckWhite);
            lamps.Box(0.08f, 0.06f, 0.62f, cx0 + 0.02f, 2.82f, 0.6f, headlight, HEAD * 0.8f);
            b.Box(0.05f, 0.7f, 0.05f, cx0 - 0.15f, 1.6f, 1.2f, truckGrey);
            Hard(b, 0.1f, 0.36f, 0.1f, cx0 + 0.08f, 2.35f, 1.3f, truckDark);
            b.Cyl(0.07f, 0.07f, 1.7f, 8, -0.85f, 2.05f, -0.95f, truckDark);
            const float d0 = -1.05f;
            float d1 = -(wb + ro) + 0.05f;
            float dl = d0 - d1;
            b.Box(dl, 0.12f, 1.9f, (d0 + d1) / 2, 1.28f, 0, OD, O(rz: 0.08f));
            b.Cyl(0.58f, 0.58f, 0.14f, 18, -2.35f, 1.42f, 0, "#3a4150");
            Hard(b, 0.75f, 0.16f, 0.18f, -2.75f, 1.44f, 0, truckDark);
            foreach (int s in new[] { -1, 1 }) b.Box(0.9f, 0.12f, 0.12f, -1.85f, 1.1f, s * 0.45f, truckGrey, O(rz: -0.35f, gloss: CHROME));
            foreach (int s in new[] { -1, 1 }) b.Box(1.1f, 0.08f, 0.6f, -wb, 1.22f, s * (W / 2 - 0.3f), OD);
            lamps.Box(0.08f, 0.14f, W * 0.8f, -(wb + ro) + 0.02f, 0.98f, 0, taillight, TAIL);
            var o = new TruckMeshes();
            Axle(o.wheels, 0, W / 2 - 0.28f, 0.56f, false, true);
            Axle(o.wheels, -wb, W / 2 - 0.3f, 0.56f, true);
            CabParts(o, $"tractor:{FineKey}", glass, inside, tractorSeat);
            WithLamps(b.Build("tractor"), lamps, "tractor", out o.body, out o.bodyLit);
            tractorCache[slot] = o;
            return o;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Forklifts

        /// <summary>Where the driver sits: the seat cushion's top.</summary>
        public const float FORKLIFT_SEAT_Y = 1.16f;
        /// <summary>The underside of the overhead guard's roof.</summary>
        public const float FORKLIFT_GUARD_Y = 2.27f;
        /// <summary>The mast's pivot in the body's frame (the foot of the uprights).</summary>
        public const float MAST_X = 0.7f, MAST_Y = 0.24f;
        /// <summary>The most the inner mast rises (m): it keeps more than a metre inside the outer uprights at the top rack level.</summary>
        const float INNER_MAX = 1.55f;

        /// <summary>
        /// How far the inner mast stands raised with the forks `fork` metres up: half as far, as a two-stage mast's chains
        /// carry the carriage twice as fast as its inner channels, so the carriage always rides on rails (the single-stage
        /// mast left it about 0.9 m above its uprights at the top rack level).
        /// </summary>
        public static float InnerLift(float fork) => Mathf.Clamp(fork * 0.5f, 0, INNER_MAX);

        static readonly ForkliftMeshes[] forkliftCache = new ForkliftMeshes[2];

        /// <summary>The counterbalance forklift (one per world detail).</summary>
        public static ForkliftMeshes Forklift()
        {
            fine = GraphicsQuality.Detail >= 2;
            int slot = fine ? 1 : 0;
            if (forkliftCache[slot] != null) return forkliftCache[slot];
            var b = new GeoBuilder();
            const string steel = "#3a4150";
            // the body: square-sided, its top edges rolled; the counterweight behind it rounded in plan and crowned
            b.Loft(new[]
            {
                new GeoBuilder.LoftSection(0.28f, -0.18f, 1.5f, 1.08f, 0.1f),
                new GeoBuilder.LoftSection(0.84f, -0.18f, 1.55f, 1.12f, 0.14f),
                new GeoBuilder.LoftSection(0.96f, -0.18f, 1.5f, 1.08f, 0.16f),
                new GeoBuilder.LoftSection(1.0f, -0.18f, 1.4f, 0.98f, 0.12f),
            }, fine ? 4 : 2, 0, 0, 0, forkliftBody, O(ao: 0.78f));
            b.Loft(new[]
            {
                new GeoBuilder.LoftSection(0.29f, -0.93f, 0.6f, 1.14f, 0.26f),
                new GeoBuilder.LoftSection(0.95f, -0.93f, 0.64f, 1.16f, 0.28f),
                new GeoBuilder.LoftSection(1.1f, -0.92f, 0.6f, 1.12f, 0.26f),
                new GeoBuilder.LoftSection(1.15f, -0.9f, 0.5f, 1.0f, 0.22f),
            }, fine ? 4 : 2, 0, 0, 0, forkliftDark, O(ao: 0.85f));
            // the tow pin's slot in the counterweight and the maker's strip on it
            b.Box(0.02f, 0.08f, 0.18f, -1.235f, 0.62f, 0, "#1a1d24");
            b.Box(0.012f, 0.05f, 0.6f, -1.24f, 0.98f, 0, forkliftBody);
            Hard(b, 0.5f, 0.1f, 1.0f, -0.15f, 1.04f, 0, forkliftTrim);
            b.Box(0.45f, 0.03f, 0.9f, 0.33f, 1.015f, 0, "#1d222c", O(gloss: RUBBER));
            Hard(b, 0.12f, 0.3f, 0.56f, 0.52f, 1.17f, 0, forkliftDark);
            // the dashboard's display: it glows after dark whatever the forklift is doing (it is part of the body's mesh)
            b.Box(0.02f, 0.1f, 0.16f, 0.455f, 1.25f, 0, "#5fd38d", O(glow: 0.5f));
            foreach (int s in new[] { -1, 1 }) b.Box(0.5f, 0.04f, 0.18f, 0.05f, 1.0f, s * 0.64f, forkliftDark);
            b.RBox(0.42f, 0.2f, 0.5f, 0.06f, -0.38f, FORKLIFT_SEAT_Y - 0.1f, 0, forkliftSeat);
            b.RBox(0.12f, 0.5f, 0.42f, 0.04f, -0.6f, FORKLIFT_SEAT_Y + 0.22f, 0, forkliftSeat);
            b.Cyl(0.03f, 0.03f, 0.45f, 6, 0.2f, 1.26f, 0, forkliftDark, O(rz: -0.5f));
            b.Cyl(0.16f, 0.16f, 0.04f, 12, 0.08f, 1.48f, 0, forkliftDark, O(rz: -0.5f));
            float postTop = FORKLIFT_GUARD_Y + 0.025f;
            foreach (var (x, z) in new[] { (0.42f, 0.5f), (0.42f, -0.5f), (-0.78f, 0.5f), (-0.78f, -0.5f) })
                b.Box(0.07f, postTop - 1.045f, 0.07f, x, (postTop + 1.045f) / 2, z, forkliftDark);
            // the overhead guard: a frame of box section round its edge and open slats across it (the driver shows through)
            foreach (int s in new[] { -1, 1 })
            {
                Hard(b, 1.32f, 0.07f, 0.07f, -0.18f, FORKLIFT_GUARD_Y + 0.035f, s * 0.505f, forkliftDark);
                Hard(b, 0.07f, 0.07f, 0.94f, -0.18f + s * 0.625f, FORKLIFT_GUARD_Y + 0.035f, 0, forkliftDark);
            }
            for (int k = -3; k <= 3; k++) b.Box(1.18f, 0.035f, 0.05f, -0.18f, FORKLIFT_GUARD_Y + 0.052f, k * 0.135f, forkliftDark);
            b.Box(0.04f, 0.04f, 0.08f, -0.74f, 1.5f, 0.56f, forkliftDark);
            b.Cyl(0.045f, 0.045f, 0.3f, 8, -0.72f, 1.5f, 0.61f, "#c8473d");
            var l = new LampSet();
            foreach (int s in new[] { -1, 1 })
            {
                b.Box(0.1f, 0.1f, 0.16f, 0.35f, FORKLIFT_GUARD_Y + 0.11f, s * 0.44f, forkliftDark);
                l.Box(0.02f, 0.08f, 0.14f, -1.235f, 0.95f, s * 0.36f, taillight, TAIL);
                l.Box(0.06f, 0.09f, 0.14f, 0.43f, FORKLIFT_GUARD_Y + 0.105f, s * 0.44f, headlight, HEAD);
            }
            b.Cyl(0.035f, 0.035f, 0.12f, 8, -1.27f, 0.5f, 0, forkliftDark, O(rz: PI / 2));
            // the outer mast: the uprights, a tie across their foot and one across their backs at the top (behind the inner
            // mast's path and between the uprights' middles, clear of the work lamps and the guard when the mast tilts
            // back), the lift cylinder and its hoses
            var m = new GeoBuilder();
            const float mx = MAST_X, my = MAST_Y;
            foreach (float z in new[] { -0.36f, 0.36f }) Hard(m, 0.1f, 2.3f, 0.1f, 0.7f - mx, 1.28f - my, z, forkliftDark);
            m.Box(0.07f, 0.1f, 0.72f, 0.615f - mx, 2.4f - my, 0, forkliftDark);
            m.Box(0.1f, 0.1f, 0.82f, 0.7f - mx, 0.24f - my, 0, forkliftDark);
            m.Cyl(0.045f, 0.045f, 1.78f, 8, 0.66f - mx, 1.21f - my, 0, "#9aa5b7");
            foreach (float z in new[] { -0.14f, 0.14f }) m.Box(0.02f, 1.7f, 0.03f, 0.66f - mx, 1.25f - my, z, "#1d222c");
            // the inner mast, in the same frame, nested between the outer uprights and raised by InnerLift: its channels, the
            // crosshead with its chain sheave, the chains to the carriage, and the cylinder's bright rod under the crosshead
            // (hidden in the cylinder until the mast extends)
            var n = new GeoBuilder();
            foreach (float z in new[] { -0.26f, 0.26f }) Hard(n, 0.06f, 2.0f, 0.06f, 0.71f - mx, 1.3f - my, z, "#8a94a6");
            n.Box(0.07f, 0.08f, 0.6f, 0.71f - mx, 2.33f - my, 0, forkliftDark);
            n.Cyl(0.06f, 0.06f, 0.34f, 10, 0.71f - mx, 2.43f - my, 0, forkliftDark, O(rx: PI / 2));
            n.Cyl(0.02f, 0.02f, 1.72f, 8, 0.67f - mx, 2.29f - 0.86f - my, 0, "#c9d0da", O(gloss: CHROME));
            foreach (int s in new[] { -1, 1 })
            {
                b.Cyl(0.05f, 0.05f, 0.36f, 8, 0.52f, 0.98f, s * 0.47f, "#9aa5b7", O(rz: -1.15f));
                b.Cyl(0.035f, 0.035f, 0.2f, 8, 0.62f, 1.04f, s * 0.47f, forkliftDark, O(rz: -1.15f));
                n.Box(0.025f, 1.9f, 0.025f, 0.735f - mx, 1.32f - my, s * 0.2f, "#1d222c");
                foreach (float y in new[] { 0.78f, 0.88f, 0.98f }) b.Box(0.42f, 0.025f, 0.02f, -0.2f, y, s * (0.56f + OFF + 0.01f), forkliftDark);
            }
            b.Box(0.04f, 0.32f, 0.04f, -0.84f, 1.42f, 0.5f, "#e8b423");
            foreach (int s in new[] { -1, 1 }) b.Box(0.72f, 0.05f, 0.3f, 0.38f, 0.655f, s * 0.62f, forkliftBody);
            var o = new ForkliftMeshes();
            foreach (int s in new[] { -1, 1 })
            {
                o.wheels.Add(new WheelSpec { x = 0.38f, z = s * 0.5f, r = 0.3f, w = 0.26f, steer = false, style = WheelStyle.forklift });
                o.wheels.Add(new WheelSpec { x = -0.82f, z = s * 0.48f, r = 0.25f, w = 0.24f, steer = true, style = WheelStyle.forklift });
            }
            b.Box(0.12f, 0.08f, 0.12f, -0.7f, FORKLIFT_GUARD_Y + 0.15f, 0, forkliftDark);
            var c = new GeoBuilder();
            Hard(c, 0.08f, 0.62f, 0.84f, 0.8f, 0.33f, 0, steel);
            foreach (float z in new[] { -0.3f, 0.3f })
            {
                Hard(c, 1.12f, 0.05f, 0.12f, 1.38f, 0.03f, z, fork);
                Hard(c, 0.06f, 0.55f, 0.12f, 0.84f, 0.3f, z, fork);
            }
            foreach (float z in new[] { -0.38f, 0.38f }) c.Box(0.04f, 0.9f, 0.05f, 0.8f, 1.09f, z, steel);
            foreach (float y in new[] { 0.95f, 1.25f, 1.52f }) c.Box(0.04f, 0.04f, 0.8f, 0.8f, y, 0, steel);
            o.body = b.Build("forklift body");
            o.mast = m.Build("forklift mast");
            o.inner = n.Build("forklift inner mast");
            o.carriage = c.Build("forklift carriage");
            l.Build("forklift", out o.lamps, out o.lampsDark);
            forkliftCache[slot] = o;
            return o;
        }
    }
}
