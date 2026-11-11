using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The small things that make the vehicles read as working machines (the original `render/layers/vehicles.ts` and
    /// `render/forkliftPose.ts`): a soft shade on the ground under every vehicle, so they sit on it at any shadow
    /// setting; amber beacons on the forklifts' guards and the yard tractor's cab that blink while they work (faster for
    /// a breakdown, off for a booked service); forklift work lamps that glow after dark while they work; the blue
    /// warning spot a forklift throws on the floor ahead of it (behind when it reverses); trucks' reverse lights
    /// blinking while they back up; the mast tilting back while a forklift carries a load, in sim time; and a few
    /// millimetres of ride on the move. Also the yard's barrier arms rising for trucks at the gate.
    /// </summary>
    public sealed partial class WorldView
    {
        const float TRUCK_BOB = 0.006f, FORKLIFT_BOB = 0.006f;
        const float SPOT_AHEAD = 3.4f, SPOT_BEHIND = -2.8f, SPOT_SIZE = 1.5f, SPOT_MIN_SPEED = 0.25f;
        /// <summary>The mast's pivot (the foot of its uprights, forward and up in the forklift's frame) and its tilt back with a load.</summary>
        const float MAST_PIVOT_X = 0.7f, MAST_PIVOT_Y = 0.24f, MAST_BACK = 0.07f, MAST_RATE = 0.18f;

        static Mesh blobMesh, spotMesh, beaconMesh, reverseMesh;
        static Material blobMat, spotMat, beaconOffMat;
        readonly Dictionary<string, (float a, double t)> mastTilt = new Dictionary<string, (float, double)>();
        readonly List<Transform> spots = new List<Transform>();
        Transform spotRoot, entryArm, exitArm;

        /// <summary>A soft rounded shade, 1 by 1 m before scaling: dark in the middle, fading out to its edges.</summary>
        static Mesh BlobMesh()
        {
            if (blobMesh != null) return blobMesh;
            // an inner rectangle at full shade and an outer one at none; the edges blend between
            float ix = 0.34f, iz = 0.24f, ox = 0.5f, oz = 0.5f;
            var v = new List<Vector3>
            {
                new Vector3(-ix, 0, -iz), new Vector3(ix, 0, -iz), new Vector3(ix, 0, iz), new Vector3(-ix, 0, iz),
                new Vector3(-ox, 0, -oz), new Vector3(ox, 0, -oz), new Vector3(ox, 0, oz), new Vector3(-ox, 0, oz),
            };
            var c = new List<Color> { Color.white, Color.white, Color.white, Color.white, Clear, Clear, Clear, Clear };
            var tris = new List<int> { 0, 2, 1, 0, 3, 2 };
            for (int k = 0; k < 4; k++)
            {
                int a = k, b = (k + 1) % 4;
                tris.AddRange(new[] { a, b, 4 + a, b, 4 + b, 4 + a });
            }
            blobMesh = new Mesh { name = "Vehicle shade" };
            blobMesh.SetVertices(v);
            blobMesh.SetColors(c);
            blobMesh.SetTriangles(tris, 0);
            return blobMesh;
        }

        static readonly Color Clear = new Color(1, 1, 1, 0);

        static Material BlobMaterial() => blobMat != null ? blobMat : blobMat = Overlay("#16181c", 0.42f, 2);

        /// <summary>A shade under a vehicle part `len` long and `width` wide (the original adds 1.2 and 1.1 m round it).</summary>
        Transform GroundShade(float len, float width)
        {
            var t = Child(dynamicRoot, "Shade", BlobMesh(), BlobMaterial());
            t.localScale = new Vector3(len + 1.2f, 1, width + 1.1f);
            // with the site's light and shade field the shade is the field's (WorldSiteField reads this one's place and
            // size), lighting rather than a grey decal: the decal itself is not drawn
            if (SiteFieldOn) t.GetComponent<MeshRenderer>().enabled = false;
            return t;
        }

        static void PlaceShade(Transform t, float x, float zPlan, float heading, float y = 0.045f)
        {
            t.localPosition = W(x, y, zPlan);
            t.localRotation = Quaternion.Euler(0, heading * Mathf.Rad2Deg, 0);
        }

        static Mesh BeaconMesh()
        {
            if (beaconMesh != null) return beaconMesh;
            // a rotating beacon's lens (scaled by its radius): a short drum with a domed cap, on the base the vehicle carries
            var b = new GeoBuilder();
            var lens = new List<Vector2> { new Vector2(0, -0.95f), new Vector2(0.64f, -0.95f), new Vector2(0.64f, 0.2f), new Vector2(0.58f, 0.46f), new Vector2(0.42f, 0.64f), new Vector2(0.2f, 0.73f), new Vector2(0, 0.75f) };
            // (no gloss: lit, it draws with the Overlay material, which takes the vertex alpha as its opacity)
            b.Lathe(lens, 12, 0, 0, 0, "#ffffff", default, 40);
            return beaconMesh = b.Build("Beacon");
        }

        /// <summary>A beacon's lens when it is off: its own amber, lit as everything else.</summary>
        static Material BeaconOff()
        {
            if (beaconOffMat != null) return beaconOffMat;
            beaconOffMat = MakeVertexMaterial("WareFlow beacon", 0.5f, 0);
            beaconOffMat.SetColor("_BaseColor", Palette.Hex("#c2731a"));
            return beaconOffMat;
        }

        MeshRenderer Beacon(Transform parent, float radius, Vector3 at)
        {
            var t = MeshChild(parent, "beacon", BeaconMesh(), BeaconOff());
            t.localScale = Vector3.one * radius;
            t.localPosition = at;
            var r = t.GetComponent<MeshRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return r;
        }

        static void SetBeacon(MeshRenderer r, bool on)
        {
            var m = on ? Lamp("#ffb020") : BeaconOff();
            if (r.sharedMaterial != m) r.sharedMaterial = m;
        }

        /// <summary>The white light bar across the back of a trailer or box, `width` across.</summary>
        Transform ReverseLight(Transform parent, float rearX, float y, float width)
        {
            if (reverseMesh == null)
            {
                var b = new GeoBuilder();
                b.Box(1, 1, 1, 0, 0, 0, "#ffffff");
                reverseMesh = b.Build("Reverse light");
            }
            var t = MeshChild(parent, "reverse light", reverseMesh, Lamp("#ffffff"));
            t.localScale = new Vector3(0.06f, 0.16f, width * 0.55f);
            t.localPosition = new Vector3(rearX, y, 0);
            t.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            t.gameObject.SetActive(false);
            return t;
        }

        /// <summary>The blue spot's glow on the floor, 1.5 by 1.2 m, brightest in the middle.</summary>
        static Mesh SpotMesh()
        {
            if (spotMesh != null) return spotMesh;
            const int SEG = 20;
            float[] radii = { 0, 0.35f, 0.7f, 1 };
            float[] alphas = { 1, 0.55f, 0.16f, 0 };
            var v = new List<Vector3> { Vector3.zero };
            var c = new List<Color> { Color.white };
            var tris = new List<int>();
            for (int r = 1; r < radii.Length; r++)
                for (int i = 0; i < SEG; i++)
                {
                    float a = i * Mathf.PI * 2 / SEG;
                    v.Add(new Vector3(Mathf.Cos(a) * SPOT_SIZE / 2 * radii[r], 0, Mathf.Sin(a) * SPOT_SIZE * 0.4f * radii[r]));
                    c.Add(new Color(1, 1, 1, alphas[r]));
                }
            for (int i = 0; i < SEG; i++) tris.AddRange(new[] { 0, 1 + (i + 1) % SEG, 1 + i });
            for (int r = 1; r + 1 < radii.Length; r++)
                for (int i = 0; i < SEG; i++)
                {
                    int a = 1 + (r - 1) * SEG + i, b = 1 + (r - 1) * SEG + (i + 1) % SEG, d = 1 + r * SEG + i, e = 1 + r * SEG + (i + 1) % SEG;
                    tris.AddRange(new[] { a, b, d, b, e, d });
                }
            spotMesh = new Mesh { name = "Blue spot" };
            spotMesh.SetVertices(v);
            spotMesh.SetColors(c);
            spotMesh.SetTriangles(tris, 0);
            return spotMesh;
        }

        static Material SpotMaterial() => spotMat != null ? spotMat : spotMat = Overlay("#1f5cff", 0.9f, 3);

        /// <summary>Start a frame's blue spots (placed by each forklift that drives).</summary>
        int spotCount;

        void BeginSpots()
        {
            spotCount = 0;
            if (spotRoot == null)
            {
                spotRoot = new GameObject("Blue spots").transform;
                spotRoot.SetParent(transform, false);
            }
        }

        void Spot(float x, float zPlan, float heading)
        {
            if (spotCount >= 48) return;
            while (spots.Count <= spotCount) spots.Add(Child(spotRoot, "spot", SpotMesh(), SpotMaterial()));
            var t = spots[spotCount++];
            if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
            t.localPosition = W(x, FLOOR_Y + 0.045, zPlan);
            t.localRotation = Quaternion.Euler(0, heading * Mathf.Rad2Deg, 0);
        }

        void EndSpots()
        {
            for (int i = spotCount; i < spots.Count; i++)
                if (spots[i].gameObject.activeSelf) spots[i].gameObject.SetActive(false);
        }

        /// <summary>
        /// The mast's tilt, eased towards its target at a set rate in sim time (a pause holds it): back while carrying,
        /// level to pick up, set down, when broken down or empty.
        /// </summary>
        float MastTilt(Forklift f, double simTime)
        {
            float target = string.IsNullOrEmpty(f.carried) || f.status == ForkliftStatus.pickingUp || f.status == ForkliftStatus.droppingOff || f.status == ForkliftStatus.broken ? 0 : MAST_BACK;
            if (!mastTilt.TryGetValue(f.id, out var cur))
            {
                mastTilt[f.id] = (target, simTime);
                return target;
            }
            float step = MAST_RATE * (float)Math.Max(0, simTime - cur.t);
            float a = Mathf.Abs(target - cur.a) <= step ? target : cur.a + Mathf.Sign(target - cur.a) * step;
            mastTilt[f.id] = (a, simTime);
            return a;
        }

        /// <summary>Where a point on the forks ends up with the mast tilted: `along` ahead of the forklift's middle and `up` off the floor.</summary>
        static (float along, float up) TiltedForkPoint(float along, float up, float tilt)
        {
            float dx = along - MAST_PIVOT_X, dy = up - MAST_PIVOT_Y;
            float c = Mathf.Cos(tilt), s = Mathf.Sin(tilt);
            return (MAST_PIVOT_X + dx * c - dy * s, MAST_PIVOT_Y + dx * s + dy * c);
        }

        static readonly float TRACTOR_LEN = (float)(YardSystem.TRACTOR.frontOverhang + YardSystem.TRACTOR.wheelbase + YardSystem.TRACTOR.rearOverhang);

        /// <summary>
        /// The yard tractor's painted bay east of the building, nose to the north: a yellow outline 3.3 by 5.8 m, a hatched
        /// stop band at the nose and "YT-1" (the original's tractorBayTexture).
        /// </summary>
        Transform TractorBay()
        {
            var root = new GameObject("Yard tractor bay").transform;
            root.SetParent(dynamicRoot, false);
            float bx = (float)YardSystem.SpotX("bay"), bz = -6 + (float)YardSystem.TRACTOR.wheelbase / 2 + 0.05f;
            float x0 = bx - 1.65f, x1 = bx + 1.65f, z0 = bz - 2.9f, z1 = bz + 2.9f;
            const string yellow = "#f2c230";
            var g = new GeoBuilder();
            g.Outline(x0 + 0.09f, z0 + 0.09f, x1 - 0.09f, z1 - 0.09f, 0.16f, 0.035f, yellow);
            // the stop band at the nose: diagonal stripes across its first 0.8 m
            float band = 0.79f;
            for (float sx = x0 - band; sx < x1; sx += 0.44f)
            {
                float ax = Mathf.Max(sx, x0 + 0.1f), az = z0 + 0.1f + (ax - sx);
                float bxe = Mathf.Min(sx + band, x1 - 0.1f), bze = z0 + 0.1f + (bxe - sx);
                if (bxe <= ax || az > z0 + band || bze > z0 + band + 0.01f) continue;
                g.Line(ax, az, bxe, bze, 0.14f, 0.036f, yellow);
            }
            OwnedChild(root, "paint", g.Build("tractor bay"), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            WorldText(root, "YT-1", 0.6f, yellow, W(bx, 0.04, z0 + 5.8f * 300 / 512), Quaternion.Euler(90, 0, 0));
            return root;
        }

        /// <summary>
        /// The yard's painted numbers and arrows (the original staticWorld decals): "S1", "S2"… in front of the staging
        /// stalls, and white arrows on the dock lane, the aisle lane (each way) and the spine for right-hand traffic.
        /// </summary>
        void YardDecals()
        {
            var flat = Quaternion.Euler(90, 0, 0);
            for (int i = 0; i < STALL_XS.Length; i++)
                WorldText(staticRoot, $"S{i + 1}", 1.25f, "#e7b73a", W(STALL_XS[i], 0.05, STALL_Z.north + 2.2), flat, 0.85f);
            // the arrow as the original's texture draws it (a head and a shaft, 1.2 by 2.4 m), pointing along `dir`
            var v = new List<Vector3>();
            var c = new List<Color>();
            var n = new List<Vector3>();
            var tris = new List<int>();
            var white = Palette.Hex("#ebeceb").linear;
            void Arrow(double x, double zPlan, double dir)
            {
                // the texture's outline in its 128 by 256 pixels, tip at the top
                (float px, float py)[] pts = { (64, 10), (118, 90), (82, 90), (82, 246), (46, 246), (46, 90), (10, 90) };
                float cd = (float)Math.Cos(dir), sd = (float)Math.Sin(dir);
                int o = v.Count;
                foreach (var (px, py) in pts)
                {
                    float across = (px - 64) / 128f * 1.2f, along = (128 - py) / 256f * 2.4f;
                    // along the direction of travel, across to its right
                    float ax = (float)x + cd * along - sd * across, az = (float)zPlan + sd * along + cd * across;
                    v.Add(W(ax, 0.05, az));
                    c.Add(white);
                    n.Add(Vector3.up);
                }
                // the head, then the shaft (both sides, as the shader culls back faces)
                int[] t = { 0, 1, 6, 2, 3, 4, 2, 4, 5 };
                foreach (int k in t) tris.Add(o + k);
                for (int k = t.Length - 1; k >= 0; k--) tris.Add(o + t[k]);
            }
            // westbound is heading pi, eastbound 0, northbound -pi/2 and southbound pi/2 on the plan
            foreach (double x in new[] { -40.0, -10, 14 })
            {
                Arrow(x, LANES.dock.west, Math.PI);
                Arrow(x - 6, LANES.dock.east, 0);
            }
            foreach (double x in new[] { -44.0, -12, 12 })
            {
                Arrow(x, LANES.aisle.west, Math.PI);
                Arrow(x - 6, LANES.aisle.east, 0);
            }
            Arrow(LANES.spine.north, 22, -Math.PI / 2);
            Arrow(LANES.spine.south, 16, Math.PI / 2);
            var mesh = new Mesh { name = "Lane arrows" };
            mesh.SetVertices(v);
            mesh.SetColors(c);
            mesh.SetNormals(n);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            var r = OwnedChild(staticRoot, "Lane arrows", mesh, VertexMaterial()).GetComponent<MeshRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>
        /// The yard's barrier arms: red and white, 4.6 m, rising as the gate opens for a truck; their reflective faces glow
        /// faintly after dark (GeoBuilder's glow, as the vests' tape), so the gate reads at night.
        /// </summary>
        void SyncGateArms(GameState s)
        {
            if (entryArm == null || entryArm.parent == null)
            {
                Transform Arm(string name, float x, float zPlan, bool west)
                {
                    var root = new GameObject(name).transform;
                    root.SetParent(staticRoot, false);
                    root.localPosition = W(x, 1.0, zPlan);
                    var g = new GeoBuilder();
                    const float len = 4.6f, seg = len / 6;
                    var reflective = new GeoBuilder.PartOpts { glow = 0.2f };
                    for (int i = 0; i < 6; i++) g.Box(seg, 0.14f, 0.12f, (west ? -1 : 1) * seg * (i + 0.5f), 0, 0, i % 2 == 1 ? "#ffffff" : "#e0483e", reflective);
                    OwnedChild(root, "arm", g.Build(name), VertexMaterial());
                    return root;
                }
                entryArm = Arm("Entry barrier arm", (float)LANES.spine.x + 5.0f, (float)LANES.gateZ + 0.3f, true);
                exitArm = Arm("Exit barrier arm", (float)LANES.spine.x - 5.0f, (float)LANES.gateZ - 0.3f, false);
            }
            // (lifted for a member of staff's car coming in or going out too: WorldCarPark)
            entryArm.localRotation = Quaternion.Euler(0, 0, (float)(-Math.Max(s.gate.entryOpen, carArm) * 0.46 * 180));
            exitArm.localRotation = Quaternion.Euler(0, 0, (float)(s.gate.exitOpen * 0.46 * 180));
        }
    }
}
