using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Data;

namespace WareFlow.Game
{
    /// <summary>
    /// The carriers' livery on the sides of their trucks' load boxes (the original `carrierDecal` texture in
    /// `render/textures.ts` on `decalGeometry` in `render/models/vehicles.ts`, made in `createTruck` of
    /// `render/layers/vehicles.ts`): on both sides of a semi's trailer or a rigid truck's box, a panel with the carrier's
    /// accent swoosh along its foot, its two-tone logo mark at the top corner and its name in navy beside the mark. The
    /// shapes are drawn in the vertices (lit as the box under them is) and the name in the world's own font, laid out on
    /// the original's 1024 by 256 canvas stretched over the panel as its texture was, so a van's lettering is as narrow
    /// and an artic's as wide as they were.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>How far the panel stands off the box's side (the original's width / 2 + 0.03), and the name a touch more.</summary>
        const float LIVERY_OFF = 0.03f, LIVERY_TEXT_OFF = 0.035f;
        /// <summary>The name: its colour, where it starts on the canvas, its capitals' height and their middle (canvas pixels).</summary>
        const string LIVERY_INK = "#1b2440";
        const float LIVERY_TEXT_X = 196, LIVERY_CAP = 64, LIVERY_CAP_MID = 94;

        static readonly Dictionary<string, Mesh> liveryMeshes = new Dictionary<string, Mesh>();

        /// <summary>
        /// The panel on a kind of truck (the original `truckGeometries` decal): its length along the box, its middle along
        /// it, the height of its middle above the ground and its height. 82 % of a trailer's length, 84 % of a rigid box's.
        /// </summary>
        static (float len, float cx, float y, float h) LiveryPanel(TruckKind kind)
        {
            var ls = VehicleModels.LoadSpaceOf(kind);
            if (kind == TruckKind.semi) return ((ls.front - ls.rear) * 0.82f, (ls.front + ls.rear) / 2, 2.55f, 2.0f);
            bool van = kind == TruckKind.van;
            return ((ls.front - ls.rear) * 0.84f, (ls.front + ls.rear) / 2, van ? 2.05f : 2.35f, van ? 1.55f : 1.85f);
        }

        /// <summary>
        /// The panel's shapes on both sides, in the frame of the part carrying the box (cached by kind, accent and the truck's
        /// dirt level): the swoosh, a band under the canvas's curve from (0, 196) to (1024, 150) down to the foot; the logo's
        /// top face in the accent and its left face in the accent at 0.65 over the box's white (the canvas's globalAlpha,
        /// blended here). Each point is as grimy as the box's side behind it (VehicleModels.SideGrime), so the swoosh fades
        /// towards its foot with the side instead of standing out clean on a road-worn box.
        /// </summary>
        static Mesh LiveryMesh(TruckKind kind, string accent, int dirt)
        {
            string key = $"{kind}:{accent}:{dirt}";
            if (liveryMeshes.TryGetValue(key, out var have) && have != null) return have;
            var (len, cx, y, h) = LiveryPanel(kind);
            float side = (float)Sim.Config.Vehicles.TRUCK_SPECS[kind].width / 2 + LIVERY_OFF;
            var acc = Palette.Hex(accent).linear;
            var half = Color.Lerp(Palette.Hex(P.truckWhite).linear, acc, 0.65f);
            // the box's side runs from its bed up to 0.1 m under its roof (VehicleModels.CargoBox)
            var ls = VehicleModels.LoadSpaceOf(kind);
            float sideFoot = ls.bed, sideHeight = ls.roof - ls.bed - 0.1f;
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var c = new List<Color>();
            var tris = new List<int>();
            // the canvas's curve, sampled along its length (its x only grows, so the band under it is a strip of quads)
            const int STEPS = 24;
            var curve = new Vector2[STEPS + 1];
            for (int i = 0; i <= STEPS; i++)
            {
                float t = (float)i / STEPS, u = 1 - t;
                float b0 = u * u * u, b1 = 3 * u * u * t, b2 = 3 * u * t * t, b3 = t * t * t;
                curve[i] = new Vector2(b1 * 260 + b2 * 520 + b3 * 1024, b0 * 196 + b1 * 168 + b2 * 214 + b3 * 150);
            }
            // `s` 1: the truck's right-hand side, facing -z here (the original's +z), its canvas running from the rear
            // towards the cab; -1 the left-hand side, whose canvas runs the other way (the original's plane turned half round)
            foreach (int s in new[] { 1, -1 })
            {
                Vector3 At(Vector2 px) => new Vector3(cx + s * (px.x / 1024f - 0.5f) * len, y + (0.5f - px.y / 256f) * h, -s * side);
                var normal = new Vector3(0, 0, -s);
                void Poly(Vector2[] pts, Color col)
                {
                    var q = new Vector3[pts.Length];
                    float area = 0;
                    for (int i = 0; i < pts.Length; i++) q[i] = At(pts[i]);
                    for (int i = 0; i < q.Length; i++)
                    {
                        var a = q[i];
                        var b = q[(i + 1) % q.Length];
                        area += a.x * b.y - b.x * a.y;
                    }
                    // Unity's front faces turn clockwise to their viewer: clockwise in (x, y) facing -z, the other way facing +z
                    bool flip = s > 0 ? area > 0 : area < 0;
                    int o = v.Count;
                    foreach (var p in q)
                    {
                        float g = VehicleModels.SideGrimeOverClean(dirt, p.y - sideFoot, sideHeight);
                        v.Add(p);
                        n.Add(normal);
                        c.Add(new Color(col.r * g, col.g * g, col.b * g, 1));
                    }
                    for (int i = 1; i + 1 < q.Length; i++) tris.AddRange(flip ? new[] { o, o + i + 1, o + i } : new[] { o, o + i, o + i + 1 });
                }
                for (int i = 0; i < STEPS; i++)
                    Poly(new[] { curve[i], curve[i + 1], new Vector2(curve[i + 1].x, 256), new Vector2(curve[i].x, 256) }, acc);
                Poly(new[] { new Vector2(70, 60), new Vector2(118, 34), new Vector2(166, 60), new Vector2(118, 86) }, acc);
                Poly(new[] { new Vector2(70, 72), new Vector2(118, 98), new Vector2(118, 140), new Vector2(70, 114) }, half);
            }
            var m = new Mesh { name = $"Livery {key}" };
            m.SetVertices(v);
            m.SetNormals(n);
            m.SetColors(c);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            liveryMeshes[key] = m;
            return m;
        }

        /// <summary>How wide `text` is in the world's bold font with capitals `height` tall (metres, as WorldText sets it).</summary>
        static float WorldTextWidth(string text, float height)
        {
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            font.RequestCharactersInTexture(text, 96, FontStyle.Bold);
            int advance = 0;
            foreach (char ch in text)
                if (font.GetCharacterInfo(ch, out var info, 96, FontStyle.Bold)) advance += info.advance;
            // (a text mesh's pixel is its character size over ten: WorldText's height / (0.7 × 96) a pixel)
            return advance * height / (0.7f * 96);
        }

        /// <summary>
        /// A truck's livery on `part` (its trailer, or a rigid truck's body): the panel's shapes, and the carrier's name on
        /// each side from the canvas's x 196, stretched as the canvas was over the panel and narrowed if it would run past
        /// the canvas's end (the world's font is wider than the original's Barlow). The shapes weather with the truck (`dirt`).
        /// </summary>
        void AddLivery(Transform part, TruckKind kind, Carrier carrier, int dirt)
        {
            var shapes = MeshChild(part, "livery", LiveryMesh(kind, carrier.accent, dirt), VehicleMaterial()).GetComponent<MeshRenderer>();
            shapes.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (string.IsNullOrEmpty(carrier.name)) return;
            var (len, cx, y, h) = LiveryPanel(kind);
            float side = (float)Sim.Config.Vehicles.TRUCK_SPECS[kind].width / 2 + LIVERY_TEXT_OFF;
            float cap = LIVERY_CAP / 256 * h;
            float mid = y + (0.5f - LIVERY_CAP_MID / 256) * h;
            // the canvas's pixels are len / 1024 m along the box and h / 256 m up it
            float stretch = len / 1024 / (h / 256);
            float room = (1024 - LIVERY_TEXT_X - 20) / 1024 * len;
            float wide = WorldTextWidth(carrier.name, cap) * stretch;
            float sx = wide > room ? stretch * room / wide : stretch;
            foreach (int s in new[] { 1, -1 })
            {
                float x0 = cx + s * (LIVERY_TEXT_X / 1024 - 0.5f) * len;
                var t = WorldText(part, carrier.name, cap, LIVERY_INK, new Vector3(x0, mid, -s * side), s > 0 ? Quaternion.identity : Quaternion.Euler(0, 180, 0));
                var tm = t.GetComponent<TextMesh>();
                tm.anchor = TextAnchor.MiddleLeft;
                tm.alignment = TextAlignment.Left;
                t.localScale = new Vector3(sx, 1, 1);
            }
        }
    }
}
