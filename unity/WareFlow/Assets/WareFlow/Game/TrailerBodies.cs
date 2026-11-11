using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Data;
using static WareFlow.Game.P;

namespace WareFlow.Game
{
    /// <summary>
    /// What a truck's load space is built as (real-world pass 7): a box van shut by a roller shutter (the parcel and mail
    /// fleets, and many general ones), a curtain-sider (the commonest body for palletised freight on British roads:
    /// curtains in front of a load that can be reached from the side, rear barn doors), or a reefer (an insulated box with
    /// its fridge unit on the front, barn doors), which carries frozen loads.
    /// </summary>
    public enum TrailerBody { box, curtain, reefer }

    /// <summary>
    /// The body each truck is drawn with, and its rear doors, read from the simulation's own state and nothing else (a pure
    /// mapping, so a pause holds the picture and saves are untouched): a truck carrying frozen goods comes as a reefer; one
    /// carrying dangerous goods (the solvent drums, class 9 lithium batteries) shows the plain orange ADR plates front and
    /// rear; mail and parcels travel in box vans; the rest is a mix of curtain-siders and box vans, fixed by the truck's id.
    ///
    /// Barn doors swing open and back against the body's sides, pinned, before a truck reverses onto a door (a loading bay
    /// rule: swing doors cannot be opened once the trailer is at the dock) and are shut again once it has pulled clear.
    /// Curtain-siders open them in the marshalling area while they wait to be called; a reefer keeps them shut until it
    /// is called, so the load stays cold, and its fridge unit runs while it waits or drives but stops while it stands
    /// open at a door.
    /// </summary>
    public static class TrailerBodies
    {
        /// <summary>What a truck carries, as the bodywork shows it: frozen, dangerous goods, mail or parcels.</summary>
        public struct LoadClass
        {
            public bool frozen, hazard, post;
        }

        static void Mark(ref LoadClass into, string sku)
        {
            if (string.IsNullOrEmpty(sku)) return;
            var p = Products.Product(sku);
            if (p == null) return;
            if (p.storage == StorageType.cold) into.frozen = true;
            // dangerous goods: the hazard store's (the solvent drums) and class 9 lithium batteries
            if (p.storage == StorageType.hazard || p.sku == "BAT-L") into.hazard = true;
            if (p.freight == Freight.mail || p.freight == Freight.parcels) into.post = true;
        }

        /// <summary>What the truck's shipment (or, without one, its cargo) is made of.</summary>
        public static LoadClass LoadOf(GameState s, Truck t)
        {
            var c = new LoadClass();
            if (s == null || t == null) return c;
            if (t.shipmentId != null && s.shipments.TryGetValue(t.shipmentId, out var sh) && sh != null)
                foreach (var line in sh.lines) Mark(ref c, line?.sku);
            foreach (var id in t.cargo)
                if (id != null && s.pallets.TryGetValue(id, out var p) && p != null) Mark(ref c, p.sku);
            return c;
        }

        /// <summary>A small stable hash of a truck's id (the same truck keeps its body across saves and loads).</summary>
        static int Hash(string id)
        {
            unchecked
            {
                int h = (int)2166136261;
                foreach (char ch in id ?? "") h = (h ^ ch) * 16777619;
                return h & 0x7fffffff;
            }
        }

        /// <summary>
        /// The body a truck is drawn with: a reefer for frozen goods (an artic's or a rigid's; a Luton van keeps its box),
        /// a box van for the post and the company's own fleet, and otherwise a curtain-sider for 60 % of artics and 45 % of
        /// rigid trucks (by the truck's id), a box van for the rest.
        /// </summary>
        public static TrailerBody BodyOf(GameState s, Truck t) => BodyOf(t.kind, t.carrierId, t.id, LoadOf(s, t));

        public static TrailerBody BodyOf(TruckKind kind, string carrierId, string id, LoadClass load)
        {
            if (kind == TruckKind.van) return TrailerBody.box;
            if (load.frozen) return TrailerBody.reefer;
            if (load.post || carrierId == "wareflow") return TrailerBody.box;
            int share = kind == TruckKind.semi ? 60 : 45;
            return Hash(id) % 100 < share ? TrailerBody.curtain : TrailerBody.box;
        }

        static float Smooth(double a, double b, double x)
        {
            double t = System.Math.Min(1, System.Math.Max(0, (x - a) / (b - a)));
            return (float)(t * t * (3 - 2 * t));
        }

        /// <summary>Sim seconds a driver takes to swing both doors open (or shut), and how long a curtain-sider stands in its bay before its driver does.</summary>
        const double SWING = 2.0, SETTLE = 6.0;
        /// <summary>Sim seconds after pulling off a door before the driver stops clear of the bay and shuts the doors.</summary>
        const double CLEAR = 5.0;

        /// <summary>
        /// How far a truck's barn doors stand open (0 shut, 1 swung right round and pinned against the sides), from its
        /// status and how long it has been in it: opened in the marshalling bay (a reefer only once it is called), open
        /// while it backs on, stands at the door and loads, shut again a few seconds after it pulls off.
        /// </summary>
        public static float DoorsOpen(Truck t, TrailerBody body, double now)
        {
            if (body == TrailerBody.box || t == null) return 0;
            double since = now - t.statusSince;
            switch (t.status)
            {
                case TruckStatus.queued:
                    return body == TrailerBody.reefer ? 0 : Smooth(SETTLE, SETTLE + SWING, since);
                case TruckStatus.movingToDock:
                    // a curtain-sider that had them open in its bay keeps them open; anyone else opens them as they set off
                    return Smooth(0, SWING, since);
                case TruckStatus.docking:
                case TruckStatus.loading:
                case TruckStatus.unloading:
                case TruckStatus.waiting:
                    return 1;
                case TruckStatus.leaving:
                    return 1 - Smooth(CLEAR, CLEAR + SWING, since);
                default:
                    return 0;
            }
        }

        /// <summary>A reefer's fridge unit is running: while it waits or drives with its doors shut (it stops while they stand open at a door).</summary>
        public static bool FridgeRunning(Truck t, TrailerBody body, double now)
        {
            if (body != TrailerBody.reefer || t == null) return false;
            if (t.status == TruckStatus.inTransit || t.status == TruckStatus.completed || t.status == TruckStatus.scheduled || t.status == TruckStatus.delayed) return false;
            return DoorsOpen(t, body, now) < 0.05f;
        }
    }

    public static partial class VehicleModels
    {
        /// <summary>The rear doors' thickness, and how far a semi-trailer's reefer unit stands in front of its box (the box is shortened by it).</summary>
        public const float DOOR_T = 0.05f, REEFER_DEPTH = 0.36f;
        const string reeferUnit = "#e4e7ea", curtainWhite = "#eef0f2", adrOrange = "#f26a1b";

        /// <summary>The load space's body: the box (CargoBox), the box with barn doors and a fridge unit, or the curtains.</summary>
        static void CargoBody(GeoBuilder b, LampSet lamps, TruckKind kind, TrailerBody body, float x0, float x1, float width, float y0, float y1, string accent, int dirt)
        {
            switch (body)
            {
                case TrailerBody.curtain:
                    CurtainBox(b, lamps, x0, x1, width, y0, y1, accent, dirt);
                    break;
                case TrailerBody.reefer:
                    // a semi-trailer's unit stands in front of a box shortened by it (the tractor's cab is close behind);
                    // a rigid truck's sits on the box's front over the cab roof
                    bool semi = kind == TruckKind.semi;
                    CargoBox(b, lamps, semi ? x0 - REEFER_DEPTH : x0, x1, width, y0, y1, accent, dirt, true);
                    ReeferUnit(b, lamps, semi, x0, width, y0, y1);
                    break;
                default:
                    CargoBox(b, lamps, x0, x1, width, y0, y1, accent, dirt);
                    break;
            }
            // the yellow contour marking along the foot of each side (ECE R48: retroreflective tape on a long vehicle's sides)
            float len = x0 - x1, hw = width / 2;
            int dashes = Mathf.Max(3, Mathf.RoundToInt(len / 0.9f));
            foreach (int s in new[] { -1, 1 })
                for (int k = 0; k < dashes; k++)
                {
                    float dx = x1 + (k + 0.5f) * len / dashes;
                    b.Box(len / dashes * 0.55f, 0.05f, 0.006f, dx, y0 + 0.05f, s * (hw + 0.016f), "#f2c21b", O(gloss: 0.6f));
                }
        }

        /// <summary>
        /// A curtain-sider's body: the floor and the coloured raves (the side rails) under the load, the solid headboard at the
        /// front, the aluminium cant rails and the roof over it, and between them the curtains, hanging in shallow folds with
        /// their straps pulled tight down to buckles on the rave every 60 cm or so; the rear frame takes barn doors.
        /// </summary>
        static void CurtainBox(GeoBuilder b, LampSet lamps, float x0, float x1, float width, float y0, float y1, string accent, int dirt)
        {
            float len = x0 - x1;
            float cx = (x0 + x1) / 2;
            float hw = width / 2;
            float h = y1 - y0;
            float ao = SideAo(dirt);
            const float floorT = 0.12f, rave = 0.2f, cant = 0.12f;
            // the floor, the headboard and the roof
            b.Box(len, floorT, width, cx, y0 - floorT / 2, 0, truckGrey);
            b.Box(0.08f, h - 0.1f, width - 0.02f, x0 - 0.04f, y0 + (h - 0.1f) / 2, 0, curtainWhite, O(ao: ao));
            b.RBox(len, 0.1f, width, 0.04f, cx, y1 - 0.05f, 0, curtainWhite, O(top: 0.97f));
            // inside: the timber floor and a grey lining behind the curtains (seen through the open doors)
            b.Box(len - 0.2f, 0.006f, width - 0.1f, cx, y0 + 0.003f, 0, "#6e655a");
            string raveCol = Shade(accent, HexFactor(SideGrimeOverClean(dirt, 0.1f, h)));
            float curtainFoot = y0 + rave, curtainTop = y1 - 0.1f - cant;
            float ch = curtainTop - curtainFoot;
            int folds = Mathf.Max(12, Mathf.RoundToInt(len / (fine ? 0.24f : 0.4f)));
            float fw = len / folds;
            int straps = Mathf.Max(6, Mathf.RoundToInt(len / 0.62f));
            foreach (int s in new[] { -1, 1 })
            {
                // the rave in the carrier's colour, its lip, and the cant rail with its runner
                Hard(b, len, rave, 0.07f, cx, y0 + rave / 2 - 0.02f, s * (hw - 0.035f), raveCol);
                b.Box(len, 0.03f, 0.02f, cx, y0 + rave - 0.02f, s * (hw + 0.005f), Shade(raveCol, 0.8));
                Hard(b, len, cant, 0.07f, cx, y1 - 0.1f - cant / 2, s * (hw - 0.035f), truckGrey, O(gloss: 0.6f));
                // the curtain: folds of slightly different depth and tone, the cloth greyer towards its foot on a dirty truck
                for (int k = 0; k < folds; k++)
                {
                    float fx = x1 + (k + 0.5f) * fw;
                    float bulge = (k % 2 == 0 ? 0.012f : 0.004f) + 0.004f * Mathf.Sin(k * 1.7f);
                    string tone = Shade(curtainWhite, k % 2 == 0 ? 1.0 : 0.95);
                    var cloth = O(ao: Mathf.Min(0.98f, ao + 0.04f));
                    cloth.vary = -1;
                    b.Box(fw * 1.02f, ch, 0.02f, fx, curtainFoot + ch / 2, s * (hw - 0.03f + bulge), tone, cloth);
                }
                // the inside of the curtain, grey (the lining a camera sees through the open doors)
                b.Box(len - 0.2f, ch, 0.01f, cx, curtainFoot + ch / 2, s * (hw - 0.06f), "#8a8f96");
                // the straps, tight from the cant rail down to their buckles on the rave
                for (int k = 0; k < straps; k++)
                {
                    float sx = x1 + 0.35f + k * (len - 0.7f) / Mathf.Max(1, straps - 1);
                    b.Box(0.045f, ch + 0.06f, 0.006f, sx, curtainFoot + ch / 2 - 0.02f, s * (hw + 0.006f), "#3b4150");
                    b.Box(0.07f, 0.09f, 0.03f, sx, y0 + 0.14f, s * (hw + 0.012f), "#9aa1aa", O(gloss: 0.65f));
                }
                // the amber side markers along the rave
                foreach (float kk in new[] { 0.15f, 0.5f, 0.85f }) lamps.Box(0.1f, 0.05f, 0.02f, x1 + len * kk, y0 + 0.08f, s * (hw + 0.035f), amber, SIDE_MARKER);
            }
            // the roof's bows showing as ribs, and the rear frame (posts and header) that takes the barn doors
            for (int k = 1; k <= 5; k++) b.Box(0.05f, 0.03f, width * 0.84f, x1 + (len * k) / 6, y1 + 0.015f, 0, truckGrey);
            float fxr = x1 + REAR_DEPTH / 2 - 0.012f;
            foreach (int s in new[] { -1, 1 }) Hard(b, REAR_DEPTH, h - 0.1f, REAR_POST, fxr, y0 + (h - 0.1f) / 2, s * (hw - REAR_POST / 2 + 0.012f), truckGrey);
            Hard(b, REAR_DEPTH, REAR_HEADER, width - 2 * REAR_POST + 0.024f, fxr, y1 - 0.1f - REAR_HEADER / 2, 0, truckGrey);
            b.Box(REAR_DEPTH + 0.02f, 0.05f, width - 2 * REAR_POST + 0.024f, fxr - 0.005f, y0 - 0.019f, 0, truckDark);
            RearLampsBarn(b, lamps, x1, width, y0, y1);
            b.Box(0.02f, 0.11f, 0.5f, x1 - 0.022f, y0 - 0.17f, 0, plate);
            Hard(b, 0.12f, 0.12f, width * 0.9f, x1 + 0.1f, y0 - 0.32f, 0, truckDark);
        }

        /// <summary>
        /// A body with barn doors keeps its rear lamps where the doors cannot cover them: tail lamp clusters on a light bar
        /// across the back under the floor (beside the number plate), and the marker lamps high on the header above the doors.
        /// </summary>
        static void RearLampsBarn(GeoBuilder b, LampSet lamps, float x1, float width, float y0, float y1)
        {
            float hw = width / 2;
            b.Box(0.06f, 0.16f, width * 0.94f, x1 + 0.02f, y0 - 0.17f, 0, truckDark);
            foreach (int s in new[] { -1, 1 })
            {
                lamps.Box(0.05f, 0.12f, 0.22f, x1 - 0.035f, y0 - 0.17f, s * (hw - 0.2f), taillight, TAIL);
                lamps.Box(0.05f, 0.12f, 0.06f, x1 - 0.035f, y1 - 0.25f, s * (hw - 0.05f), amber, MARKER);
            }
        }

        /// <summary>
        /// The fridge unit: on a semi-trailer, a housing across the top of the front (above the tractor's fifth wheel) with
        /// its two condenser fans behind round grilles, louvres, the control box and its display (lit while it runs), and the
        /// unit's own diesel tank under the trailer; on a rigid truck, a shallower unit on the box's front over the cab roof.
        /// </summary>
        static void ReeferUnit(GeoBuilder b, LampSet lamps, bool semi, float x0, float width, float y0, float y1)
        {
            float boxFront = semi ? x0 - REEFER_DEPTH : x0;
            float d = semi ? REEFER_DEPTH : 0.48f;
            float uy0 = semi ? y0 + 0.45f : y1 - 0.58f, uy1 = semi ? y1 - 0.08f : y1 - 0.04f;
            float uw = semi ? width * 0.86f : width * 0.7f;
            float ux = boxFront + d / 2;
            float uh = uy1 - uy0, uyc = (uy0 + uy1) / 2;
            b.RBox(d, uh, uw, 0.05f, ux, uyc, 0, reeferUnit, O(ao: 0.9f));
            if (semi)
            {
                // the insulated front under the unit, closing the box down to its floor
                b.Box(d, uy0 - y0 + 0.02f, width - 0.02f, ux, (y0 + uy0) / 2, 0, truckWhite, O(ao: 0.88f));
            }
            float face = boxFront + d + 0.004f;
            // two fans behind round grilles high on the face (a rigid truck's side by side), the louvres below them
            float fr = semi ? 0.36f : 0.17f;
            float fy = semi ? uy1 - 0.55f : uyc + 0.02f;
            foreach (int s in new[] { -1, 1 })
            {
                float fz = s * uw * (semi ? 0.24f : 0.25f);
                b.Cyl(fr, fr, 0.02f, fine ? 20 : 12, face, fy, fz, "#2a2f38", O(rz: PI / 2));
                b.Cyl(fr * 0.86f, fr * 0.86f, 0.012f, fine ? 20 : 12, face + 0.012f, fy, fz, "#4d545f", O(rz: PI / 2));
                for (int r = -1; r <= 1; r++) b.Box(0.008f, 0.02f, fr * 1.7f, face + 0.02f, fy + r * fr * 0.45f, fz, "#2a2f38");
                b.Cyl(fr * 0.18f, fr * 0.18f, 0.02f, 8, face + 0.022f, fy, fz, "#9aa1aa", O(rz: PI / 2));
            }
            if (semi)
            {
                for (int k = 0; k < 6; k++) b.Box(0.012f, 0.03f, uw * 0.78f, face, uy0 + 0.25f + k * 0.11f, 0, "#3a414c");
                // the control box low on the driver's side with its display, lit while the unit runs
                b.Box(0.04f, 0.26f, 0.34f, face + 0.01f, uy0 + 0.2f, uw * 0.33f, "#2a2f38");
                lamps.Box(0.012f, 0.07f, 0.16f, face + 0.034f, uy0 + 0.24f, uw * 0.33f, "#43e08a", 0.6f);
                // the unit's maker's badge: a plain blue plate
                b.Box(0.008f, 0.1f, 0.42f, face + 0.002f, uy1 - 0.12f, 0, "#2f5fb3");
            }
            else
            {
                lamps.Box(0.012f, 0.05f, 0.1f, face + 0.012f, uy0 + 0.1f, uw * 0.38f, "#43e08a", 0.6f);
            }
        }

        /// <summary>A reefer semi-trailer's unit has its own diesel tank, slung under the trailer behind the landing legs.</summary>
        static void ReeferTank(GeoBuilder b, float hw)
        {
            Hard(b, 1.0f, 0.42f, 0.5f, -3.0f, 0.95f, -(hw - 0.42f), "#d7dbe0", O(gloss: 0.55f));
            b.Box(0.08f, 0.5f, 0.06f, -2.55f, 1.0f, -(hw - 0.42f), truckDark);
            b.Box(0.08f, 0.5f, 0.06f, -3.45f, 1.0f, -(hw - 0.42f), truckDark);
        }

        static readonly Dictionary<string, Mesh> doorCache = new Dictionary<string, Mesh>();

        /// <summary>How tall a body's barn doors are (from the floor to the header) and how wide each is.</summary>
        public static (float h, float w) DoorSize(TruckKind kind)
        {
            var ls = LoadSpaceOf(kind);
            var spec = Sim.Config.Vehicles.TRUCK_SPECS[kind];
            return (ls.roof - 0.1f - REAR_HEADER - ls.bed + 0.02f, F(spec.width) / 2 + DOOR_T);
        }

        /// <summary>
        /// One barn door, built in its hinge's frame: the hinge line at the origin, up the y axis from the floor's level
        /// (the door's foot), the door reaching across the back towards the middle (-z here for the door on the +z side,
        /// `side` 1; +z for the other) and lying `DOOR_T` deep behind the hinge (-x). Two locking bars with their cam
        /// handles and keepers, four hinges, the rubber seal along the meeting edge, a red contour strip round its edge and
        /// a yellow-and-red rear marker board on its foot (a long vehicle's rear marking).
        /// </summary>
        public static Mesh BarnDoor(TruckKind kind, int side)
        {
            fine = GraphicsQuality.Detail >= 2;
            string key = $"{kind}:{side}:{FineKey}";
            if (doorCache.TryGetValue(key, out var hit) && hit != null) return hit;
            var (h, w) = DoorSize(kind);
            var b = new GeoBuilder();
            float zc = -side * w / 2;
            float xb = -DOOR_T / 2;
            b.RBox(DOOR_T, h, w, 0.012f, xb, h / 2, zc, truckWhite, O(ao: 0.9f));
            float outer = -DOOR_T - 0.004f;
            // the locking bars, their keepers top and bottom and the cam handles
            foreach (float k in new[] { 0.3f, 0.72f })
            {
                float bz = -side * w * k;
                b.Cyl(0.017f, 0.017f, h - 0.1f, fine ? 8 : 6, outer - 0.012f, h / 2, bz, "#b9c0c8", O(gloss: CHROME));
                foreach (float y in new[] { 0.06f, h - 0.06f }) b.Box(0.03f, 0.06f, 0.07f, outer - 0.012f, y, bz, truckDark);
                b.Box(0.025f, 0.05f, 0.24f, outer - 0.03f, h * 0.48f, bz - side * 0.1f, "#9aa1aa", O(gloss: CHROME));
            }
            // the hinges along its outer edge
            for (int k = 0; k < 4; k++) b.Box(0.04f, 0.06f, 0.09f, outer - 0.01f, 0.25f + k * (h - 0.5f) / 3, -side * 0.04f, truckDark);
            // the seal down the meeting edge
            b.Box(DOOR_T + 0.01f, h - 0.02f, 0.025f, xb, h / 2, -side * (w - 0.012f), "#20242c");
            // the red contour strip round the door's edge (the rear's retroreflective marking)
            b.Box(0.005f, 0.05f, w - 0.1f, outer + 0.002f, h - 0.06f, zc, "#d6332b", O(gloss: 0.6f));
            b.Box(0.005f, h - 0.2f, 0.05f, outer + 0.002f, h / 2, -side * 0.08f, "#d6332b", O(gloss: 0.6f));
            // the rear marker board on its foot: yellow with a red border
            float mw = Mathf.Min(0.56f, w - 0.25f);
            b.Box(0.006f, 0.16f, mw, outer + 0.001f, 0.16f, -side * (w * 0.55f), "#d6332b");
            b.Box(0.006f, 0.12f, mw - 0.05f, outer - 0.001f, 0.16f, -side * (w * 0.55f), "#f5c518", O(gloss: 0.6f));
            return doorCache[key] = b.Build($"barn door {key}");
        }

        static readonly Dictionary<TruckKind, Mesh> adrCache = new Dictionary<TruckKind, Mesh>();
        static readonly Dictionary<TruckKind, Mesh> adrRearCache = new Dictionary<TruckKind, Mesh>();

        static void AdrPlate(GeoBuilder b, float x, float y, float z, int facing)
        {
            // the plain orange plate, 400 by 300 mm, with its black border (ADR 5.3.2.2), on a dark bracket
            b.Box(0.02f, 0.32f, 0.42f, x - facing * 0.006f, y, z, "#14161a");
            b.Box(0.012f, 0.28f, 0.38f, x + facing * 0.004f, y, z, adrOrange, O(gloss: 0.55f));
        }

        /// <summary>The front ADR plate on a cab's grille, in the cab's frame (the truck's own, front axle at the origin).</summary>
        public static Mesh AdrFront(TruckKind kind)
        {
            if (adrCache.TryGetValue(kind, out var hit) && hit != null) return hit;
            var spec = Sim.Config.Vehicles.TRUCK_SPECS[kind];
            float x0 = F(spec.frontOverhang);
            var b = new GeoBuilder();
            switch (kind)
            {
                case TruckKind.van:
                    // a Luton van: on the bumper's top, below its grille (its bonnet runs back from the bumper)
                    AdrPlate(b, x0 + 0.03f, 0.86f, 0, 1);
                    break;
                case TruckKind.box:
                    AdrPlate(b, x0 + 0.08f, 0.82f + 2.13f * 0.24f - 0.06f, 0, 1);
                    break;
                default:
                    AdrPlate(b, x0 + 0.08f, 0.95f + 2.2f * 0.24f - 0.08f, 0, 1);
                    break;
            }
            return adrCache[kind] = b.Build($"adr front {kind}");
        }

        /// <summary>The rear ADR plate low on the back beside the number plate, in the frame of the part carrying the box.</summary>
        public static Mesh AdrRear(TruckKind kind)
        {
            if (adrRearCache.TryGetValue(kind, out var hit) && hit != null) return hit;
            var ls = LoadSpaceOf(kind);
            var b = new GeoBuilder();
            AdrPlate(b, ls.rear - 0.07f, ls.bed - 0.17f - (kind == TruckKind.semi ? 0.02f : 0), 0.58f, -1);
            return adrRearCache[kind] = b.Build($"adr rear {kind}");
        }
    }
}
