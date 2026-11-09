using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim.Layout;
using static WareFlow.Game.P;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// Adjustable pallet racking as it is built: roll-formed uprights (an open-backed channel with its lips turned in, two
    /// columns of slots down the face towards the aisle, a footplate bolted to the floor), each frame braced across its
    /// depth with horizontals at the foot and the top and a zig-zag of diagonals between, box beams for every bay with a
    /// step on the inside for the deck and an end connector against each upright, wire mesh decks on their support
    /// channels, ground beams under the floor level's pallets, yellow guards round the uprights by the aisle, a steel
    /// barrier at the end of each run, and spacers between runs that stand back to back. The racks keep Andrew's teal.
    /// At the lower world details the uprights and beams are plain boxes and the fine parts left out (Balanced: decks of
    /// bare channels and a few wires; Low: solid decks).
    ///
    /// At Ultra and High each run is its own pair of meshes under a LODGroup: all the detail close in, plain steel once the
    /// run is less than RACK_LOD of the screen's height (the opening view, the whole site, the bench's floor view), and the
    /// plain steel alone casts the run's shadow at every distance (the shadow cascades multiply whatever casts). Balanced
    /// and Low build one mesh for all the racks: the steel that casts shadows, and the flat detail that does not.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>Rack steel (m): an upright's face along the run and its depth across it; a beam's width and height; how far down its step is.</summary>
        const float UP_W = 0.09f, UP_D = 0.08f, BEAM_W = 0.05f, BEAM_H = 0.11f, BEAM_STEP = 0.028f;
        const string BEAM_END = "#227569", RACK_SLOT = "#0f2b28", DECK_WIRE = "#aab2bb", RACK_BOLT = "#6b737c";
        /// <summary>The share of the screen's height below which a run of racking (about 16.6 m long) draws its plain steel: about 38 m away.</summary>
        const float RACK_LOD = 0.6f;
        static readonly int[] SIDES = { -1, 1 };

        /// <summary>
        /// A run of racking being built: the steel, the flat detail (the same builder for a run's own meshes), the world
        /// detail, whether it is a run's far mesh (plain: no footplates, labels or bands, fewer braces), which way it runs
        /// (along the plan's x or z) and the floor.
        /// </summary>
        sealed class RackKit
        {
            public GeoBuilder g, flat;
            public int detail;
            public bool far;
            public bool alongX;
            public float fy;
        }

        static GeoBuilder.PartOpts Kind(Surface s, float vary = 0, float gloss = 0) => new GeoBuilder.PartOpts { surface = s, vary = vary, gloss = gloss };

        /// <summary>A box in a run's own frame: du along the run, dv across its depth, centred at (u, y, v).</summary>
        static void RackPart(RackKit k, float du, float dh, float dv, float u, float y, float v, string c, GeoBuilder.PartOpts o = default, bool flat = false)
        {
            var g = flat ? k.flat : k.g;
            if (k.alongX) g.Box(du, dh, dv, u, y, v, c, o);
            else g.Box(dv, dh, du, v, y, u, c, o);
        }

        /// <summary>A flat quad facing out across the run's depth (the way `o`), `wu` wide along the run and `h` tall: a slot in an upright's face.</summary>
        static void RackSlot(RackKit k, float wu, float h, float u, float y, float v, int o)
        {
            var opt = new GeoBuilder.PartOpts { vary = -1, surface = Surface.None };
            if (k.alongX)
            {
                opt.rx = o * Mathf.PI / 2;
                k.flat.Face(wu, h, u, y, v, RACK_SLOT, opt);
            }
            else
            {
                opt.rz = -o * Mathf.PI / 2;
                k.flat.Face(h, wu, v, y, u, RACK_SLOT, opt);
            }
        }

        /// <summary>A flat quad facing up, du along the run and dv across it: a wire of a mesh deck seen from above.</summary>
        static void RackWire(RackKit k, float du, float dv, float u, float y, float v)
        {
            var opt = Kind(Surface.Metal, -1, 0.35f);
            if (k.alongX) k.flat.Face(du, dv, u, y, v, DECK_WIRE, opt);
            else k.flat.Face(dv, du, v, y, u, DECK_WIRE, opt);
        }

        /// <summary>
        /// An upright standing at (u, v) on y0, h tall, its closed face towards `o` across the depth: the channel's face,
        /// sides and lips (one box at the lower details), its footplate and anchor bolts, and with `slots` the two columns
        /// of slots down its face.
        /// </summary>
        static void RackUpright(RackKit k, float u, float v, int o, float y0, float h, bool slots)
        {
            float yc = y0 + h / 2;
            if (k.detail >= 2)
            {
                RackPart(k, UP_W, h, 0.014f, u, yc, v + o * (UP_D / 2 - 0.007f), rackUpright);
                foreach (int s in SIDES)
                {
                    RackPart(k, 0.012f, h, UP_D - 0.014f, u + s * (UP_W / 2 - 0.006f), yc, v - o * 0.007f, rackUpright);
                    RackPart(k, 0.022f, h, 0.012f, u + s * (UP_W / 2 - 0.023f), yc, v - o * (UP_D / 2 - 0.006f), rackUpright);
                }
            }
            else RackPart(k, UP_W, h, UP_D, u, yc, v, rackUpright);
            if (k.far) return;
            RackPart(k, UP_W + 0.07f, 0.008f, UP_D + 0.06f, u, y0 + 0.004f, v, rackUpright);
            if (k.detail < 2) return;
            foreach (int s in SIDES) RackPart(k, 0.018f, 0.02f, 0.018f, u + s * (UP_W / 2 + 0.018f), y0 + 0.018f, v, RACK_BOLT, Kind(Surface.Metal, -1), true);
            if (!slots) return;
            for (float y = y0 + 0.17f; y < y0 + h - 0.08f; y += 0.1f)
                foreach (int s in SIDES) RackSlot(k, 0.012f, 0.032f, u + s * 0.022f, y, v + o * (UP_D / 2 + 0.0015f), o);
        }

        /// <summary>A bracing member in a frame's plane at u, from (va, ya) to (vb, yb) across the depth.</summary>
        static void RackBrace(RackKit k, float u, float va, float ya, float vb, float yb)
        {
            float dv = vb - va, dy = yb - ya;
            float len = Mathf.Sqrt(dv * dv + dy * dy);
            float th = Mathf.Atan2(dy, dv);
            float mv = (va + vb) / 2, my = (ya + yb) / 2;
            if (k.alongX) k.g.Box(0.026f, 0.03f, len, u, my, mv, rackUpright, new GeoBuilder.PartOpts { rx = -th });
            else k.g.Box(len, 0.03f, 0.026f, mv, my, u, rackUpright, new GeoBuilder.PartOpts { rz = th });
        }

        /// <summary>
        /// A beam from the upright at ua to the one at ub, on the line v (its outer face towards `o`), its top at `top`:
        /// the full-height outer part, the inner part a step lower for the deck, and an end connector against each
        /// upright (one box at the lower details).
        /// </summary>
        static void RackBeam(RackKit k, float ua, float ub, float v, int o, float top)
        {
            float len = ub - ua - UP_W, mu = (ua + ub) / 2;
            if (k.detail < 2)
            {
                RackPart(k, len, BEAM_H, BEAM_W, mu, top - BEAM_H / 2, v, rackBeam);
                return;
            }
            RackPart(k, len, BEAM_H, 0.03f, mu, top - BEAM_H / 2, v + o * (BEAM_W / 2 - 0.015f), rackBeam);
            RackPart(k, len, BEAM_H - BEAM_STEP, BEAM_W - 0.03f, mu, top - BEAM_STEP - (BEAM_H - BEAM_STEP) / 2, v - o * (BEAM_W / 2 - 0.01f), rackBeam);
            // the connectors stop short of the floor under a ground beam
            float c0 = top + 0.01f, c1 = Mathf.Max(k.fy + 0.012f, top - 0.18f);
            foreach (int s in SIDES)
            {
                float ue = s < 0 ? ua + UP_W / 2 + 0.004f : ub - UP_W / 2 - 0.004f;
                RackPart(k, 0.008f, c0 - c1, UP_D - 0.01f, ue, (c0 + c1) / 2, v, BEAM_END, Kind(Surface.Paint), true);
            }
        }

        /// <summary>
        /// The deck of one bay between the beams on vLo and vHi, its top level with theirs: wire mesh on three support
        /// channels (at Balanced and far off, the channels and four wires; at Low a plain sheet).
        /// </summary>
        static void RackDeck(RackKit k, float ua, float ub, float vLo, float vHi, float top)
        {
            float len = ub - ua - UP_W - 0.02f, mu = (ua + ub) / 2;
            float span = vHi - vLo - 0.012f, mv = (vLo + vHi) / 2;
            if (k.detail == 0)
            {
                RackPart(k, len, 0.025f, span, mu, top - 0.0125f, mv, rackDeck);
                return;
            }
            foreach (float du in new[] { -0.36f, 0, 0.36f }) RackPart(k, 0.03f, BEAM_STEP, span, mu + du * len, top - BEAM_STEP / 2, mv, rackDeck);
            if (k.detail < 2)
            {
                for (int i = 0; i < 4; i++) RackWire(k, len, 0.01f, mu, top + 0.001f, mv - span / 2 + 0.05f + i * (span - 0.1f) / 3);
                return;
            }
            const int along = 12, across = 15;
            for (int i = 0; i < along; i++) RackWire(k, len, 0.008f, mu, top + 0.001f, mv - span / 2 + 0.03f + i * (span - 0.06f) / (along - 1));
            for (int j = 0; j < across; j++) RackWire(k, 0.007f, span, mu - len / 2 + 0.02f + j * (len - 0.04f) / (across - 1), top + 0.002f, mv);
        }

        /// <summary>A yellow guard round the foot of an upright by the aisle: its face and short returns, black bands at the finest detail.</summary>
        static void RackGuard(RackKit k, float u, float v, int o)
        {
            const float gh = 0.4f, gap = 0.012f, t = 0.008f;
            var exact = new GeoBuilder.PartOpts { vary = -1, surface = Surface.Paint };
            float front = v + o * (UP_D / 2 + gap + t / 2), wide = UP_W + 2 * (gap + t);
            RackPart(k, wide, gh, t, u, k.fy + gh / 2, front, hazard, exact);
            if (k.detail == 0 || k.far) return;
            // the returns run back along the upright's sides as far as the ground beam's face
            float back = BEAM_W / 2 + 0.004f, reach = UP_D / 2 + gap - back;
            foreach (int s in SIDES) RackPart(k, t, gh, reach, u + s * (UP_W / 2 + gap + t / 2), k.fy + gh / 2, v + o * (back + reach / 2), hazard, exact);
            if (k.detail >= 2)
                foreach (float by in new[] { 0.13f, 0.29f }) RackPart(k, wide + 0.004f, 0.045f, t + 0.003f, u, k.fy + by, front, hazardDark, exact, true);
        }

        /// <summary>A steel barrier across the end of a run at u: two posts on base plates with black bands, joined by two rails.</summary>
        static void RackEndBarrier(RackKit k, float u, float vLo, float vHi)
        {
            var exact = new GeoBuilder.PartOpts { vary = -1, surface = Surface.Paint };
            foreach (float v in new[] { vLo, vHi })
            {
                RackPart(k, 0.1f, 0.62f, 0.1f, u, k.fy + 0.31f, v, hazard, exact);
                RackPart(k, 0.17f, 0.012f, 0.17f, u, k.fy + 0.006f, v, RACK_BOLT, Kind(Surface.Metal, -1));
                if (k.detail >= 1 && !k.far)
                    foreach (float by in new[] { 0.16f, 0.42f }) RackPart(k, 0.104f, 0.07f, 0.104f, u, k.fy + by, v, hazardDark, exact);
            }
            foreach (float ry in new[] { 0.26f, 0.54f }) RackPart(k, 0.07f, 0.1f, vHi - vLo - 0.1f, u, k.fy + ry, (vLo + vHi) / 2, hazard, exact);
        }

        /// <summary>
        /// One run of racking: a frame at each u of `frames` across the depth from vFront (by the aisle, facing the way
        /// oFront) to vBack, h tall, beams at each of `beamTops` (above the floor) in every bay and decks at `deckTops`;
        /// guards by the aisle with `guards`, slots on the back uprights too with `bothFaces`.
        /// </summary>
        static void RackRun(RackKit k, float[] frames, float vFront, int oFront, float vBack, float h, IList<float> beamTops, IList<float> deckTops, bool guards, bool bothFaces)
        {
            float vLo = Mathf.Min(vFront, vBack), vHi = Mathf.Max(vFront, vBack);
            float fy = k.fy;
            foreach (float u in frames)
            {
                RackUpright(k, u, vFront, oFront, fy, h, true);
                RackUpright(k, u, vBack, -oFront, fy, h, bothFaces);
                // bolted inside the channels: horizontals by the foot and the top, diagonals zig-zagging between
                float a = vLo + 0.02f, b = vHi - 0.02f;
                float yb = fy + 0.15f, yt = fy + h - 0.2f;
                RackBrace(k, u, a, yb, b, yb);
                if (!k.far) RackBrace(k, u, a, yt, b, yt);
                int panels = Mathf.Max(2, Mathf.RoundToInt((yt - yb) / (k.far ? 1.0f : 0.75f)));
                float rise = (yt - yb) / panels;
                for (int p = 0; p < panels; p++)
                {
                    bool up = p % 2 == 0;
                    RackBrace(k, u, up ? a : b, yb + p * rise, up ? b : a, yb + (p + 1) * rise);
                }
                if (guards) RackGuard(k, u, vFront, oFront);
            }
            for (int i = 0; i + 1 < frames.Length; i++)
            {
                float ua = Mathf.Min(frames[i], frames[i + 1]), ub = Mathf.Max(frames[i], frames[i + 1]);
                foreach (float top in beamTops)
                {
                    RackBeam(k, ua, ub, vFront, oFront, fy + top);
                    RackBeam(k, ua, ub, vBack, -oFront, fy + top);
                }
                foreach (float top in deckTops) RackDeck(k, ua, ub, vLo, vHi, fy + top);
            }
        }

        /// <summary>
        /// The classic building's rack faces and the cold room's racks (the hub's holding rows are cages on the floor: no
        /// frames), with their location labels, load notices and contact shadows.
        /// </summary>
        void BuildRacking(SiteLayout L, ContactShadows contact)
        {
            float fy = F(FLOOR_Y);
            int detail = GraphicsQuality.Detail;
            bool lods = detail >= 2;
            // the frames, beams and decks vary a little in tone, as steel painted in different batches does; labels,
            // notices and the yellow guards keep their colours exactly
            var all = new RackKit { g = new GeoBuilder { vary = 0.035f }, flat = new GeoBuilder { vary = 0.03f }, detail = detail, fy = fy };
            // one run drawn by `draw`: into the one mesh at Balanced and Low; at Ultra and High into a near and a far kit of
            // its own, under a LODGroup (RackLods)
            void Run(string name, bool alongX, System.Action<RackKit> draw)
            {
                if (!lods)
                {
                    all.alongX = alongX;
                    draw(all);
                    return;
                }
                var near = new RackKit { g = new GeoBuilder { vary = 0.035f }, detail = 2, alongX = alongX, fy = fy };
                near.flat = near.g;
                var far = new RackKit { g = new GeoBuilder { vary = 0.035f }, detail = 1, far = true, alongX = alongX, fy = fy };
                far.flat = far.g;
                draw(near);
                draw(far);
                RackLods(name, near.g.Build(name), far.g.Build(name + " far"));
            }
            var exact = Opt(vary: -1);
            var bays = INTERIOR.rackBays;
            float bayLen = F(INTERIOR.bayLength);
            float zFront = F(bays[0]) + bayLen / 2;
            float zBack = F(bays[bays.Length - 1]) - bayLen / 2;
            float top = F(INTERIOR.rackLevels[INTERIOR.rackLevels.Length - 1]) + 1.45f;
            float depth = F(INTERIOR.rackDepth);
            var frames = new float[bays.Length + 1];
            for (int i = 0; i <= bays.Length; i++) frames[i] = zFront - i * bayLen;
            // a ground beam under the floor level's pallets, each level's beams, and the tie across the top
            var beamTops = new List<float>();
            foreach (double l in INTERIOR.rackLevels) beamTops.Add(F(l) - 0.005f);
            beamTops.Add(top);
            var deckTops = new List<float>();
            for (int l = 1; l < INTERIOR.rackLevels.Length; l++) deckTops.Add(F(INTERIOR.rackLevels[l]) - 0.005f);
            var faces = RackFacesOf(false, L.rackFaces);
            int count = L.hub ? 0 : faces.Count;
            float Back(int f) => F(faces[f].x) - (-faces[f].side) * (depth / 2 - 0.05f);
            for (int f = 0; f < count; f++)
            {
                var face = faces[f];
                float fx = F(face.x);
                int o = -face.side;
                float vFront = fx + o * (depth / 2 - 0.05f), vBack = fx - o * (depth / 2 - 0.05f);
                int fi = f;
                Run($"racks {f + 1}", false, k =>
                {
                    RackRun(k, frames, vFront, o, vBack, top + 0.04f, beamTops, deckTops, true, false);
                    RackEndBarrier(k, zFront + 0.5f, Mathf.Min(vFront, vBack), Mathf.Max(vFront, vBack));
                    // spacers to a run standing back to back with this one, bolted between their back uprights
                    for (int b = fi + 1; b < count; b++)
                    {
                        if (Mathf.Abs(Mathf.Abs(F(faces[b].x) - fx) - depth) > 0.05f) continue;
                        float va = Back(fi), vb = Back(b);
                        foreach (float u in frames)
                            foreach (float sy in new[] { 1.05f, 2.65f })
                                RackPart(k, 0.05f, 0.04f, Mathf.Abs(vb - va) + UP_D * 0.5f, u, fy + sy, (va + vb) / 2, rackUpright);
                    }
                    // the rack's load notice on its end frame, and (close in) a location label on each bay's beam by the aisle
                    k.flat.Box(0.38f, 0.3f, 0.004f, fx, fy + 1.15f, zFront + 0.017f, "#f2c230", exact);
                    k.flat.Box(0.3f, 0.05f, 0.004f, fx, fy + 1.2f, zFront + 0.02f, "#2b2f3a", exact);
                    k.flat.Box(0.22f, 0.03f, 0.004f, fx, fy + 1.1f, zFront + 0.02f, "#2b2f3a", exact);
                    if (k.far) return;
                    float ax = vFront + o * BEAM_W / 2;
                    for (int l = 1; l < INTERIOR.rackLevels.Length; l++)
                    {
                        float ly = fy + F(INTERIOR.rackLevels[l]) - 0.005f - BEAM_H / 2;
                        for (int b = 0; b < bays.Length; b++)
                        {
                            float z = zFront - (b + 0.5f) * bayLen;
                            k.flat.Box(0.004f, 0.075f, 0.2f, ax + o * 0.002f, ly, z, "#f4f6fa", exact);
                            k.flat.Box(0.004f, 0.022f, 0.13f, ax + o * 0.005f, ly - 0.005f, z, "#2b2f3a", exact);
                        }
                    }
                });
                contact.Around(fx - depth / 2, zBack, fx + depth / 2, zFront, 0.9f, 0.2f, fy + 0.03f, 0.14f);
            }
            // the cold room's racks: frames across its slot line, beams along it (no aisle guards in the room)
            if (L.cold != null)
            {
                float cz = F(L.cold.slotZ);
                var xs = L.cold.bayXs;
                float xa = F(xs[0]) - 0.8f;
                var coldFrames = new float[xs.Length + 1];
                for (int i = 0; i <= xs.Length; i++) coldFrames[i] = xa + i * 1.6f;
                Run("cold room racks", true, k => RackRun(k, coldFrames, cz + 0.6f, 1, cz - 0.6f, 3.06f, new[] { 1.71f, 3.02f }, new float[0], false, true));
            }
            if (!all.g.Empty) OwnedChild(staticRoot, "racks", all.g.Build("racks"), SteelMaterial());
            if (!all.flat.Empty) OwnedChild(staticRoot, "rack details", all.flat.Build("rack details"), SteelMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>
        /// A run of racking's two meshes under a LODGroup: all the detail close in, the plain steel further out, neither
        /// casting a shadow; the plain steel again as a shadow caster alone, so the shadow is the same at every distance and
        /// costs the plain steel's triangles in each cascade.
        /// </summary>
        void RackLods(string name, Mesh near, Mesh far)
        {
            var root = new GameObject(name).transform;
            root.SetParent(staticRoot, false);
            var n = OwnedChild(root, "near", near, SteelMaterial()).GetComponent<MeshRenderer>();
            var f = OwnedChild(root, "far", far, SteelMaterial()).GetComponent<MeshRenderer>();
            n.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            f.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // the far mesh is owned (destroyed) by its own renderer above; this one only borrows it
            MeshChild(root, "shadow", far, SteelMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
            var lod = root.gameObject.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(RACK_LOD, new Renderer[] { n }), new LOD(0, new Renderer[] { f }) });
            lod.RecalculateBounds();
        }
    }
}
