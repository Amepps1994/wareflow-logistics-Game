using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Conveyors;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The parcel hub's chute bank as it works (the original `render/layers/hub.ts`; render only, the simulation is
    /// untouched): an empty roll cage under every chute with nothing in its slot (the sorter wheels a fresh one in as the
    /// full one goes); what drops off the sorter slides down its chute into the cage, piece after piece, the cage drawn
    /// with its load once they are in; a put-to-light display over each chute, its number on a black board and a lamp on
    /// top (amber while a cage waits to be scanned, green once scanned, red for a damaged one going to repack, dark while
    /// empty); the empty cage park by the bank; and the waste corner (baler, bales, recycling cage and bins). Nothing here
    /// stands where a forklift drives or someone walks.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>Sim seconds a consignment's pieces take to slide down a chute, the gap between them, and when it is in.</summary>
        const double SLIDE_PIECES = 0.55, SLIDE_GAP = 0.16, SLIDE_END = 1.0;
        const int PARK_PER_LINE = 6, PARK_LINES = 10;
        const float PARK_PITCH = 0.24f, PARK_LINE_GAP = 1.3f;
        const int HUB_MAX_PIECES = 64;

        sealed class ChuteDrop
        {
            public string slot;
            public double at;
            public Piece[] pieces;
        }

        /// <summary>Consignments the pallets leave out while they slide down into their cage.</summary>
        readonly HashSet<string> hubHidden = new HashSet<string>();
        Transform hubRoot;
        string hubKey = "";
        SiteLayout hubLayout;
        ConveyorNet hubNet;
        readonly Dictionary<string, Transform> chuteCages = new Dictionary<string, Transform>();
        readonly Dictionary<string, MeshRenderer> chuteLamps = new Dictionary<string, MeshRenderer>();
        readonly Dictionary<string, ChuteDrop> drops = new Dictionary<string, ChuteDrop>();
        HashSet<string> onLine = new HashSet<string>(), nextOnLine = new HashSet<string>();
        readonly Dictionary<string, List<Transform>> slidePool = new Dictionary<string, List<Transform>>();

        (Vec3 top, Vec3 foot)? Chute(string id)
        {
            if (hubNet == null || hubLayout == null) return null;
            if (!hubNet.segments.TryGetValue(ROOT, out var root) || !hubNet.chutes.TryGetValue(id, out var at)) return null;
            var p = PointAt(root, at);
            var foot = ChuteFoot(hubLayout, id);
            int side = Math.Sign(foot.z - p.z);
            if (side == 0) side = 1;
            return (new Vec3(p.x, p.y + 0.02, p.z + side * (CONVEYOR.width / 2 + 0.05)), foot);
        }

        // the hub's key as last made, and what from (it is checked every frame)
        string hubKeyMade, hubKeySignature, hubKeyNet;

        void SyncHub(GameState s, SiteLayout L, float alpha)
        {
            var n = net;
            string key = "";
            if (L.hub && n != null && L.sort != null)
            {
                if (hubKeyMade == null || L.signature != hubKeySignature || n.key != hubKeyNet)
                    (hubKeySignature, hubKeyNet, hubKeyMade) = (L.signature, n.key, $"{L.signature}|{n.key}");
                key = hubKeyMade;
            }
            if (key != hubKey)
            {
                hubKey = key;
                if (hubRoot != null) Destroy(hubRoot.gameObject);
                hubRoot = null;
                chuteCages.Clear();
                chuteLamps.Clear();
                drops.Clear();
                hubHidden.Clear();
                onLine.Clear();
                slidePool.Clear();
                hubLayout = key != "" ? L : null;
                hubNet = key != "" ? n : null;
                if (key != "") BuildHub(L);
            }
            // with reduced motion (Settings) nothing slides down the chutes, as when paused
            if (hubRoot != null) UpdateHub(s, alpha, (GetComponent<GameRunner>() is GameRunner r && r.speed == 0) || GameSettings.Calm);
        }

        void BuildHub(SiteLayout L)
        {
            hubRoot = new GameObject("Parcel hub chute bank").transform;
            hubRoot.SetParent(transform, false);
            var g = new GeoBuilder();
            var paint = new GeoBuilder();
            var cageRoot = new GameObject("Cages under the chutes").transform;
            cageRoot.SetParent(hubRoot, false);
            int k = 0;
            foreach (var id in L.sortSlotIds)
            {
                k++;
                var def = L.slots[id];
                if (def != null)
                {
                    // the cage stands across its slot, open towards the sorters
                    var cage = MeshChild(cageRoot, $"cage {id}", CargoModels.EmptyCage(), VertexMaterial());
                    cage.localPosition = W(def.x, def.y, def.z);
                    cage.localRotation = Quaternion.Euler(0, (float)((def.heading + Math.PI / 2) * Mathf.Rad2Deg), 0);
                    chuteCages[id] = cage;
                }
                var c = Chute(id);
                if (c == null) continue;
                var foot = c.Value.foot;
                float bx = F(foot.x), by = F(foot.y) + 0.42f, bz = F(foot.z) + 0.12f;
                // the bracket up from the chute's end, the board, its frame, and the chute's lip over the cage
                g.Box(0.04f, 0.42f, 0.04f, bx - 0.24f, F(foot.y) + 0.2f, F(foot.z), "#7d879a");
                g.Box(0.5f, 0.26f, 0.06f, bx, by, bz - 0.04f, "#1d222c");
                g.Box(0.18f, 0.03f, 0.1f, bx, by + 0.145f, bz - 0.04f, "#2b2f3a");
                g.Box(0.62f, 0.05f, 0.12f, F(foot.x), F(foot.y) - 0.02f, F(foot.z) - 0.02f, "#8e98a8", new GeoBuilder.PartOpts { rx = -0.5f });
                // the chute's number on the board's face towards the sorters
                WorldText(hubRoot, k.ToString(), 0.12f, "#ffffff", W(bx, by - 0.005f, bz + 0.0f), Quaternion.identity);
                // the display's lamp, coloured every frame
                var lg = new GeoBuilder();
                lg.Box(0.14f, 0.07f, 0.09f, 0, 0, 0, "#ffffff");
                var lamp = MeshChild(hubRoot, $"lamp {id}", lampMesh ??= lg.Build("chute lamp"), Lamp("#2a3038"));
                lamp.localPosition = W(bx, by + 0.185f, bz - 0.04f);
                chuteLamps[id] = lamp.GetComponent<MeshRenderer>();
            }
            BuildPark(L, paint);
            BuildWaste(L, g, paint);
            OwnedChild(hubRoot, "chute bank", g.Build("chute bank"), VertexMaterial());
            if (!paint.Empty) OwnedChild(hubRoot, "bay paint", paint.Build("bay paint"), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        static Mesh lampMesh;

        /// <summary>The waste corner by the east wall: a cardboard baler with its bales, a recycling cage and two bins, in a painted bay.</summary>
        void BuildWaste(SiteLayout L, GeoBuilder g, GeoBuilder paint)
        {
            float x = F(L.building.x1) - 4.2f, z = -38.5f;
            foreach (float dx in new[] { -1.9f, 1.9f })
                foreach (float dz in new[] { -1.6f, 1.6f })
                    if (!FloorClear(L, x + dx, z + dz, 0.2)) return;
            float fy = F(FLOOR_Y);
            var ao85 = new GeoBuilder.PartOpts { ao = 0.85f };
            g.Block(1.5f, 2.5f, 1.2f, x - 0.9f, fy, z - 0.6f, "#3a6fd8", ao85);
            g.Box(1.2f, 0.9f, 0.04f, x - 0.9f, fy + 1.05f, z - 0.6f + 0.62f, "#2b2f3a");
            g.Box(0.3f, 0.4f, 0.15f, x - 0.2f, fy + 1.5f, z - 0.6f + 0.62f, "#e9edf5");
            g.Box(0.06f, 0.06f, 0.04f, x - 0.2f, fy + 1.6f, z - 0.6f + 0.7f, "#e14b3f");
            g.Block(0.9f, 0.35f, 0.6f, x - 0.9f, fy + 2.5f, z - 0.8f, "#2b2f3a");
            g.Box(1.56f, 0.08f, 1.26f, x - 0.9f, fy + 0.6f, z - 0.6f, P.hazard);
            for (int k = 0; k < 3; k++)
            {
                g.Block(1.0f, 0.56f, 0.75f, x + 0.75f, fy + 0.14f + k * 0.57f, z - 0.7f, k % 2 == 1 ? "#c99c66" : "#b88a55", new GeoBuilder.PartOpts { ao = 0.9f });
                foreach (float sx in new[] { -0.3f, 0.3f }) g.Block(0.03f, 0.57f, 0.77f, x + 0.75f + sx, fy + 0.14f + k * 0.57f, z - 0.7f, "#5f6a80");
            }
            g.Block(1.2f, 0.14f, 1.0f, x + 0.75f, fy, z - 0.7f, "#a0784a");
            g.Block(0.95f, 0.06f, 0.8f, x - 0.9f, fy, z + 0.95f, "#9aa3b5");
            foreach (float sx in new[] { -0.45f, 0.45f })
                foreach (float sz in new[] { -0.37f, 0.37f }) g.Block(0.04f, 1.3f, 0.04f, x - 0.9f + sx, fy, z + 0.95f + sz, "#b9c1d0");
            g.RBox(0.82f, 0.95f, 0.68f, 0.12f, x - 0.9f, fy + 0.06f + 0.475f, z + 0.95f, "#eef2f8");
            foreach (var (bx, c) in new[] { (x + 0.45f, "#1f9d62"), (x + 1.25f, "#2b2f3a") })
            {
                g.Block(0.6f, 1.05f, 0.7f, bx, fy + 0.05f, z + 0.95f, c, ao85);
                g.Box(0.64f, 0.05f, 0.74f, bx, fy + 1.12f, z + 0.95f, c);
                foreach (float sx in new[] { -0.22f, 0.22f }) g.Cyl(0.05f, 0.05f, 0.04f, 8, bx + sx, fy + 0.05f, z + 1.2f, "#1d222c", new GeoBuilder.PartOpts { rz = Mathf.PI / 2 });
            }
            paint.Outline(x - 1.8f, z - 1.45f, x + 1.8f, z + 1.55f, 0.08f, fy + 0.021f, "#f2c230");
        }

        /// <summary>The empty cage park: lines of nested cages east of the bank where the floor is clear, in a painted bay with its name.</summary>
        void BuildPark(SiteLayout L, GeoBuilder paint)
        {
            var sort = L.sort;
            var lane = sort.lanes[0];
            double repackX = lane.bayXs[lane.bayXs.Length - 1];
            if (L.repackSlotIds.Count > 0)
            {
                repackX = double.MinValue;
                foreach (var id in L.repackSlotIds) repackX = Math.Max(repackX, L.slots[id].x);
            }
            float depth = 0.86f + PARK_PITCH * (PARK_PER_LINE - 1);
            float zBack = F(sort.laneZ) - 0.4f, zFront = zBack + depth;
            var spots = new List<float>();
            for (double x = repackX + 3.2; spots.Count < PARK_LINES && x < L.building.x1 - 3; x += PARK_LINE_GAP)
            {
                bool ok = true;
                foreach (float z in new[] { zBack - 0.1f, (zBack + zFront) / 2, zFront + 0.1f })
                    foreach (double xx in new[] { x - 0.6, x + 0.6 })
                        if (!FloorClear(L, xx, z, 0.2)) ok = false;
                if (ok) spots.Add((float)x);
                else if (spots.Count > 0) break;
            }
            if (spots.Count < 2) return;
            float fy = F(FLOOR_Y);
            var park = new GameObject("Empty cage park").transform;
            park.SetParent(hubRoot, false);
            var bar = new GeoBuilder();
            foreach (float x in spots)
            {
                // each line slid into one another, open fronts towards the plan's +z, a yellow handle bar on the last
                for (int k = 0; k < PARK_PER_LINE; k++)
                {
                    var c = MeshChild(park, "cage", CargoModels.EmptyCage(), VertexMaterial());
                    c.localPosition = W(x, fy, zBack + 0.43f + k * PARK_PITCH);
                }
                bar.Box(CargoModels.CAGE_W - 0.1f, 0.04f, 0.04f, x, fy + CargoModels.CAGE_BASE + CargoModels.CAGE_H * 0.7f, zBack + 0.43f + (PARK_PER_LINE - 1) * PARK_PITCH + CargoModels.CAGE_D / 2 - 0.02f, "#f2c230");
            }
            OwnedChild(park, "handle bars", bar.Build("handle bars"), VertexMaterial());
            float px0 = spots[0] - 0.85f, px1 = spots[spots.Count - 1] + 0.85f;
            paint.Outline(px0, zBack - 0.25f, px1, zFront + 0.25f, 0.08f, fy + 0.021f, "#f2c230");
            WorldText(hubRoot, "EMPTY CAGES", 0.32f, "#c9a01c", W((px0 + px1) / 2, fy + 0.03f, zFront + 0.75f), Quaternion.Euler(90, 0, 0));
        }

        /// <summary>Per frame: the empty cages under free chutes, what is sliding down the chutes, and the display lamps.</summary>
        void UpdateHub(GameState s, float alpha, bool paused)
        {
            var L = hubLayout;
            double now = s.time - Balance.TICK * (1 - alpha);
            // what dropped since the last frame: on the line then, in a chute's slot now
            foreach (var id in L.sortSlotIds)
            {
                var pid = s.slots[id]?.palletId;
                if (!string.IsNullOrEmpty(pid) && onLine.Contains(pid) && !drops.ContainsKey(pid) && !paused)
                {
                    var p = s.pallets[pid];
                    if (p != null) drops[pid] = new ChuteDrop { slot = id, at = now, pieces = PiecesOf(p) };
                }
            }
            nextOnLine.Clear();
            foreach (var p in s.pallets.ValuesInPlace) if (p.loc is PalletOnConveyor) nextOnLine.Add(p.id);
            (onLine, nextOnLine) = (nextOnLine, onLine);
            // a slide ends when its pieces are in (or the consignment has gone)
            hubHidden.Clear();
            List<string> done = null;
            foreach (var kv in drops)
            {
                var p = s.pallets[kv.Key];
                bool still = p?.loc is PalletInSlot ps && ps.slotId == kv.Value.slot;
                if (!still || now - kv.Value.at > SLIDE_END || now < kv.Value.at) (done ??= new List<string>()).Add(kv.Key);
                else hubHidden.Add(kv.Key);
            }
            if (done != null) foreach (var id in done) drops.Remove(id);
            // empty cages under the chutes with nothing in their slot (or something still sliding in), and the lamps
            foreach (var id in L.sortSlotIds)
            {
                var pid = s.slots[id]?.palletId;
                var p = !string.IsNullOrEmpty(pid) ? s.pallets[pid] : null;
                bool empty = p == null || hubHidden.Contains(p.id);
                if (chuteCages.TryGetValue(id, out var cage) && cage.gameObject.activeSelf != empty) cage.gameObject.SetActive(empty);
                if (chuteLamps.TryGetValue(id, out var lamp))
                {
                    string c = empty ? "#2a3038" : p.damaged && p.sorted == true ? "#ff5a4f" : p.sorted == true ? "#3ddc84" : "#ffb02e";
                    var m = Lamp(c);
                    if (lamp.sharedMaterial != m) lamp.sharedMaterial = m;
                }
            }
            PlaceSlides(now);
        }

        /// <summary>Pieces placed this frame by kind (kept, and cleared each frame).</summary>
        readonly Dictionary<string, int> slideCounts = new Dictionary<string, int>();

        /// <summary>The pieces of each sliding consignment: down the chute one after another, then a short drop into the cage.</summary>
        void PlaceSlides(double now)
        {
            var counts = slideCounts;
            counts.Clear();
            counts["sack"] = 0;
            counts["parcel"] = 0;
            counts["carton"] = 0;
            foreach (var d in drops.Values)
            {
                var c = Chute(d.slot);
                var def = hubLayout.slots[d.slot];
                if (c == null || def == null) continue;
                var (top, foot) = c.Value;
                double dz = foot.z - top.z, dy = foot.y - top.y;
                double pitch = Math.Atan2(dy, Math.Abs(dz));
                double yaw = Math.Atan2(dz, 0);
                for (int k = 0; k < d.pieces.Length; k++)
                {
                    var piece = d.pieces[k];
                    double t = (now - d.at - k * SLIDE_GAP) / SLIDE_PIECES;
                    if (t < 0 || t > 1.25) continue;
                    int n = counts[piece.kind];
                    if (n >= HUB_MAX_PIECES) continue;
                    double x = top.x + piece.across * 0.6, y, z, pt = pitch;
                    if (t <= 1)
                    {
                        // down the chute, a little quicker towards the foot
                        double u = t * t * 0.4 + t * 0.6;
                        y = top.y + dy * u;
                        z = top.z + dz * u;
                    }
                    else
                    {
                        // off the lip and down into the cage
                        double f = (t - 1) / 0.25;
                        y = foot.y + (def.y + 0.35 - foot.y) * f * f;
                        z = foot.z + 0.25 * f;
                        pt = pitch * (1 - f);
                    }
                    if (!slidePool.TryGetValue(piece.kind, out var pool)) slidePool[piece.kind] = pool = new List<Transform>();
                    while (pool.Count <= n) pool.Add(MeshChild(hubRoot, piece.kind, PieceMesh(piece.kind), VertexMaterial()));
                    var tr = pool[n];
                    if (!tr.gameObject.activeSelf) tr.gameObject.SetActive(true);
                    tr.localPosition = W(x, y, z);
                    tr.localRotation = ThreeRot(0, -yaw, pt);
                    tr.localScale = new Vector3(piece.w, piece.h, piece.d);
                    var mr = tr.GetComponent<MeshRenderer>();
                    var mat = PieceMaterial(piece.color);
                    if (mr.sharedMaterial != mat) mr.sharedMaterial = mat;
                    counts[piece.kind] = n + 1;
                }
            }
            foreach (var kv in slidePool)
                for (int i = counts.TryGetValue(kv.Key, out var c) ? c : 0; i < kv.Value.Count; i++)
                    if (kv.Value[i].gameObject.activeSelf) kv.Value[i].gameObject.SetActive(false);
        }
    }
}
