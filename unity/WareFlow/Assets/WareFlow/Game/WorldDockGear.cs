using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Layout;
using static WareFlow.Game.DockGearSpec;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// Each dock door's moving machinery (the original's `buildDockGear`, `addCurtains` and `poseDockGear` in
    /// `render/layers/warehouse.ts`): the leveller's deck in its pit, hinged at its back edge, with the lip along its
    /// front edge; the bay lamp's post with its swing arm, lens and the pool of light it throws after dark; and the
    /// shelter's curtains round the opening (on the wall's details, so they go with it when it is cut away). Posed every
    /// frame from the dock and its truck (DockPose).
    /// </summary>
    public sealed partial class WorldView
    {
        sealed class GearView
        {
            public string dockId;
            public float x, wallZ;
            public int dir;
            public Transform deck, lip, arm;
            public MeshRenderer lens;
            public GameObject pool;
            public readonly List<Transform> sides = new List<Transform>();
            public readonly List<Transform> flaps = new List<Transform>();
            public Transform head;
            /// <summary>The deck's lift last frame: its pump is heard as it starts to lift (LifeEvent).</summary>
            public double lastDeck;
        }

        readonly List<GearView> gear = new List<GearView>();
        static Mesh deckMesh, lipMesh, armMesh, lensMesh, flapMesh, headMesh;
        static Mesh[] sideMesh;

        const string LENS_LIT = "#fff3d1", LENS_OFF = "#59606b";

        /// <summary>The shelter's curtains round a door's opening: rest positions and sizes (the trailer presses them aside).</summary>
        static readonly float CURTAIN_OUTER = (float)DOOR_WIDTH / 2 + 0.095f, CURTAIN_INNER = 1.2f, CURTAIN_FOOT = (float)FLOOR_Y + 0.2f,
            CURTAIN_TOP = (float)(FLOOR_Y + DOOR_HEIGHT) - 0.2f, CURTAIN_HEAD = (float)(FLOOR_Y + DOOR_HEIGHT) + 0.25f, CURTAIN_HEAD_DROP = 1.35f, CURTAIN_FLAP = 0.32f;

        static Quaternion North(int dir) => dir < 0 ? Quaternion.Euler(0, 180, 0) : Quaternion.identity;

        static void GearMeshes()
        {
            if (deckMesh != null) return;
            const string steel = "#8b9199";
            string Stripe(int k) => k % 2 == 1 ? "#2b2f3a" : "#f2c230";
            // the deck, from its hinge (z 0) to its front edge (z DECK_D), its top a few millimetres over the floor's;
            // tread bars across it, a hazard band along its front edge, and the toe guards under its sides that show
            // while it lifts
            var dg = new GeoBuilder();
            dg.Box(DECK_W, DECK_T, DECK_D, 0, 0.008f - DECK_T / 2, DECK_D / 2, steel, new GeoBuilder.PartOpts { top = 1.02f });
            for (float z = 0.2f; z < DECK_D - 0.28f; z += 0.25f) dg.Box(DECK_W - 0.1f, 0.006f, 0.04f, 0, 0.011f, z, "#7b8189");
            for (int k = 0; k < 8; k++) dg.Box(DECK_W / 8, 0.004f, 0.12f, -DECK_W / 2 + (k + 0.5f) * (DECK_W / 8), 0.01f, DECK_D - 0.08f, Stripe(k));
            foreach (int s in new[] { -1, 1 }) for (int k = 0; k < 8; k++) dg.Box(0.02f, 0.36f, DECK_D / 8, s * (DECK_W / 2 - 0.03f), -0.2f, (k + 0.5f) * (DECK_D / 8), Stripe(k));
            dg.Cyl(0.035f, 0.035f, DECK_W - 0.06f, 8, 0, -0.035f, 0.04f, "#3a414c", new GeoBuilder.PartOpts { rz = Mathf.PI / 2 });
            deckMesh = dg.Build("leveller deck");
            // the lip, from its hinge along the deck's front edge (z 0) to its tip (z LIP_L), a yellow band by the hinge
            var lg = new GeoBuilder();
            lg.Box(LIP_W, LIP_T, LIP_L, 0, LIP_T / 2, LIP_L / 2, steel, new GeoBuilder.PartOpts { top = 1.02f });
            lg.Box(LIP_W, 0.004f, 0.05f, 0, LIP_T + 0.002f, 0.045f, "#f2c230");
            lg.Cyl(0.03f, 0.03f, LIP_W - 0.1f, 8, 0, 0.012f, 0, "#3a414c", new GeoBuilder.PartOpts { rz = Mathf.PI / 2 });
            lipMesh = lg.Build("leveller lip");
            // the arm, from the post (x 0) out to the lamp's housing at its end
            var ag = new GeoBuilder();
            ag.Box(LAMP_ARM, 0.045f, 0.045f, LAMP_ARM / 2, 0, 0, "#3a414c");
            ag.Box(0.24f, 0.16f, 0.2f, LAMP_ARM + 0.06f, -0.07f, 0, "#2b2f3a");
            armMesh = ag.Build("bay lamp arm");
            lensMesh = new GeoBuilder().Box(0.024f, 0.12f, 0.16f, 0, 0, 0, "#ffffff").Build("bay lamp lens");
            // the curtains: a side curtain from its outer edge (x 0) in towards the opening (x -s w0), its face in the
            // shelter's front plane; the flap folding back along a trailer's side, from the front plane towards the
            // wall; the head curtain hanging from the header
            float w0 = CURTAIN_OUTER - CURTAIN_INNER;
            float h = CURTAIN_TOP - CURTAIN_FOOT;
            // heavy PVC sheet, nearly matte (GeoBuilder's gloss), its seams likewise
            const string pvc = "#30353c";
            var sheet = new GeoBuilder.PartOpts { gloss = 0.1f };
            Mesh Side(int s)
            {
                var b = new GeoBuilder();
                b.Box(w0, h, 0.02f, -s * w0 / 2, h / 2, -0.01f, pvc, sheet);
                foreach (float f in new[] { 0.34f, 0.67f }) b.Box(0.012f, h - 0.06f, 0.004f, -s * w0 * f, h / 2, 0.002f, "#202429", sheet);
                return b.Build("curtain side");
            }
            sideMesh = new[] { Side(-1), Side(1) };
            flapMesh = new GeoBuilder().Box(0.02f, h - 0.1f, CURTAIN_FLAP, 0, h / 2, -CURTAIN_FLAP / 2, pvc, sheet).Build("curtain flap");
            var hb = new GeoBuilder();
            float hw = (float)DOOR_WIDTH + 0.4f;
            hb.Box(hw, CURTAIN_HEAD_DROP, 0.02f, 0, -CURTAIN_HEAD_DROP / 2, -0.01f, pvc, sheet);
            foreach (float f in new[] { -0.5f, -0.17f, 0.17f, 0.5f }) hb.Box(0.012f, CURTAIN_HEAD_DROP - 0.05f, 0.004f, f * hw * 0.5f, -CURTAIN_HEAD_DROP / 2, 0.002f, "#202429", sheet);
            headMesh = hb.Build("curtain head");
        }

        /// <summary>
        /// Each dock door's leveller and bay lamp: the deck in its pit (a pivot at its back edge) with its lip (a pivot
        /// along its front edge), the lamp's post with its swing arm and lens, and the pool of light it throws after dark.
        /// On the floor, not on the wall, so they stay drawn when the wall is cut away.
        /// </summary>
        void BuildDockGear(SiteLayout L)
        {
            gear.Clear();
            if (L.docks.Count == 0) return;
            GearMeshes();
            float fy = (float)FLOOR_Y;
            var posts = new GeoBuilder();
            foreach (var d in L.docks)
            {
                // a door in the north wall: the same machinery, turned to face the north yard
                int dir = d.side == DockSide.north ? -1 : 1;
                float z1 = (float)d.wallZ, x = (float)d.x;
                float px = x + LAMP_DX, pz = z1 + dir * LAMP_DZ;
                posts.Block(0.24f, 0.02f, 0.24f, px, fy, pz, "#3a414f");
                posts.Block(0.08f, LAMP_POST_H, 0.08f, px, fy + 0.02f, pz, "#2f353e");
                posts.Box(0.12f, 0.08f, 0.12f, px, fy + 0.02f + LAMP_POST_H, pz, "#3a414f");
                var g = new GearView { dockId = d.id, x = x, wallZ = z1, dir = dir };
                g.deck = new GameObject($"leveller {d.id}").transform;
                g.deck.SetParent(staticRoot, false);
                g.deck.localPosition = W(x, fy, z1 + dir * (0.005f - DECK_D));
                g.deck.localRotation = North(dir);
                MeshChild(g.deck, "deck", deckMesh, VertexMaterial());
                g.lip = new GameObject("lip").transform;
                g.lip.SetParent(g.deck, false);
                g.lip.localPosition = W(0, 0.008f, DECK_D);
                g.lip.localRotation = ThreeRot(Mathf.PI / 2, 0, 0);
                MeshChild(g.lip, "lip", lipMesh, VertexMaterial());
                g.arm = new GameObject($"bay lamp {d.id}").transform;
                g.arm.SetParent(staticRoot, false);
                g.arm.localPosition = W(px, fy + 0.02f + LAMP_POST_H, pz);
                g.arm.localRotation = ThreeRot(0, dir * LAMP_PARKED, 0);
                MeshChild(g.arm, "arm", armMesh, VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                var lens = MeshChild(g.arm, "lens", lensMesh, Lamp(LENS_OFF));
                lens.localPosition = W(LAMP_ARM + 0.192f, -0.07f, 0);
                g.lens = lens.GetComponent<MeshRenderer>();
                g.lens.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                // the pool it throws over the threshold, inside the door (after dark only, like every pool)
                g.pool = LightPools(staticRoot, new[] { new PoolSpot(x - 0.3f, z1 - dir * 1.05f, 1.2f, fy + 0.035f) }, $"Bay lamplight {d.id}").gameObject;
                g.pool.SetActive(false);
                gear.Add(g);
            }
            if (!posts.Empty) OwnedChild(staticRoot, "bay lamp posts", posts.Build("bay lamp posts"), VertexMaterial());
        }

        /// <summary>
        /// The shelter's curtains round dock `dockId`'s opening, on the wall (they go with it when it is cut away): a side
        /// curtain each side, anchored at the shelter's frame and hanging in towards the opening, the flaps they fold into
        /// along a trailer's sides, and the head curtain hanging from the header. A trailer backing in presses them aside.
        /// </summary>
        void AddCurtains(string dockId, float x, float zW, int dir, Transform into)
        {
            var g = gear.Find(k => k.dockId == dockId);
            if (g == null) return;
            GearMeshes();
            float front = zW + dir * SHELTER_FRONT;
            // (a north door's curtains are the same pieces turned about to face its yard: `dir` mirrors them in x and z)
            for (int i = 0; i < 2; i++)
            {
                int s = i == 0 ? -1 : 1;
                var side = MeshChild(into, $"curtain {dockId}", sideMesh[i], VertexMaterial());
                side.localPosition = W(x + dir * s * CURTAIN_OUTER, CURTAIN_FOOT, front);
                side.localRotation = North(dir);
                g.sides.Add(side);
                var flap = MeshChild(into, $"curtain flap {dockId}", flapMesh, VertexMaterial());
                flap.localPosition = W(x + dir * s * CURTAIN_INNER, CURTAIN_FOOT, front - dir * 0.025f);
                flap.localRotation = North(dir);
                flap.gameObject.SetActive(false);
                g.flaps.Add(flap);
            }
            g.head = MeshChild(into, $"curtain head {dockId}", headMesh, VertexMaterial());
            g.head.localPosition = W(x, CURTAIN_HEAD, front - dir * 0.012f);
            g.head.localRotation = North(dir);
        }

        readonly Dictionary<string, Truck> clearingTrucks = new Dictionary<string, Truck>();
        readonly List<Vec2> gearPts = new List<Vec2>();

        /// <summary>Pose every dock door's machinery from its dock and the truck at it (DockPose).</summary>
        void PoseDockGear(GameState s, float alpha)
        {
            if (gear.Count == 0) return;
            clearingTrucks.Clear();
            foreach (var t in s.trucks.ValuesInPlace) if (!string.IsNullOrEmpty(t.clearingDock) && t.spawned) clearingTrucks[t.clearingDock] = t;
            foreach (var g in gear)
            {
                var dock = s.docks[g.dockId];
                if (dock == null) continue;
                // the dock's own truck, or the one pulling out of it while that one is still on its way
                Truck truck = null;
                double? gap = null;
                clearingTrucks.TryGetValue(dock.id, out var leaving);
                foreach (var t in new[] { !string.IsNullOrEmpty(dock.truckId) ? s.trucks[dock.truckId] : null, leaving })
                {
                    if (t == null || !t.spawned || t.pts.Count < 2) continue;
                    gearPts.Clear();
                    for (int i = 0; i < t.pts.Count; i++)
                    {
                        var b = t.pts[i];
                        var a = i < t.prevPts.Count ? t.prevPts[i] : b;
                        gearPts.Add(new Vec2(a.x + (b.x - a.x) * alpha, a.z + (b.z - a.z) * alpha));
                    }
                    var tg = DockPose.RearGapAt(gearPts, Sim.Config.Vehicles.TRUCK_SPECS[t.kind].rearOverhang, g.x, g.wallZ, g.dir);
                    if (truck == null || (tg.HasValue && (!gap.HasValue || tg.Value < gap.Value)))
                    {
                        truck = t;
                        gap = tg;
                    }
                }
                var pose = truck != null ? DockPose.Of(dock, truck, gap, Sim.Config.Vehicles.TRUCK_SPECS[truck.kind].width) : DockPose.Of(dock, null, null);
                // the leveller's pump as the deck starts to lift (its sound ends with the lip's clank on the trailer's floor)
                if (pose.deck > 0.01 && g.lastDeck <= 0.01) LifeEvent(LifeSound.leveller, g.x, g.wallZ);
                g.lastDeck = pose.deck;
                // the deck lifts by its front edge (it pivots at its back); the lip swings from hanging down to the trailer's floor
                float deckAngle = -Mathf.Asin(Mathf.Clamp((float)pose.deck / DECK_D, -0.9f, 0.9f));
                g.deck.localRotation = ThreeRot(deckAngle, g.dir < 0 ? Mathf.PI : 0, 0);
                float rest = Mathf.Asin(Mathf.Clamp((float)-pose.lipDrop / LIP_L, -0.95f, 0.95f));
                g.lip.localRotation = ThreeRot(Mathf.PI / 2 + (rest - Mathf.PI / 2) * (float)pose.lip - deckAngle, 0, 0);
                g.arm.localRotation = ThreeRot(0, g.dir * (LAMP_PARKED + (LAMP_OUT - LAMP_PARKED) * (float)pose.lamp), 0);
                var lensMat = Lamp(pose.lampLit ? LENS_LIT : LENS_OFF);
                if (g.lens.sharedMaterial != lensMat) g.lens.sharedMaterial = lensMat;
                if (g.pool.activeSelf != pose.lampLit) g.pool.SetActive(pose.lampLit);
                // the curtains: pressed aside to the trailer's sides and up to its roof, as far as its rear is in the shelter
                float w0 = CURTAIN_OUTER - CURTAIN_INNER;
                float press = pose.trailer && pose.trailerHalfWidth + 0.02 > CURTAIN_INNER ? (float)pose.seal : 0;
                float pressed = pose.trailer ? Mathf.Min(w0, CURTAIN_OUTER - (float)(pose.trailerHalfWidth + 0.02)) / w0 : 1;
                for (int i = 0; i < g.sides.Count; i++)
                {
                    g.sides[i].localScale = new Vector3(1 + (pressed - 1) * press, 1, 1);
                    var f = g.flaps[i];
                    bool show = press > 0.02f;
                    if (f.gameObject.activeSelf != show) f.gameObject.SetActive(show);
                    f.localScale = new Vector3(1, 1, Mathf.Max(0.001f, press));
                    if (pose.trailer)
                    {
                        var at = f.localPosition;
                        at.x = g.x + g.dir * (i == 0 ? -1 : 1) * (float)(pose.trailerHalfWidth + 0.025);
                        f.localPosition = at;
                    }
                }
                if (g.head != null)
                {
                    float lowest = CURTAIN_HEAD - CURTAIN_HEAD_DROP;
                    float roof = pose.trailer ? (float)pose.trailerRoof + 0.02f : 0;
                    float lift = roof > lowest ? (CURTAIN_HEAD - roof) / CURTAIN_HEAD_DROP : 1;
                    g.head.localScale = new Vector3(1, 1 + (lift - 1) * (float)pose.seal, 1);
                }
            }
        }
    }
}
