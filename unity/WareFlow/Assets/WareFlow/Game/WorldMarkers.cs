using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The markers over the world (the original `render/worldMarkers.ts` and `render/layers/markers.ts`): pulsing blue
    /// corner brackets on the selection, paler ones on what the pointer is over, green ones on where an order would go,
    /// the selected vehicle's route (a ribbon forwards, dots for reversing and for a forklift's path) and a ring and pin on
    /// where it is heading, steady amber brackets and dots to what holds a selected forklift or dock up, and pins over
    /// anything stuck, broken, offline, damaged or miscounted. Flat colour, never writing depth (Shaders/Overlay.shader).
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>What the HUD has selected, and what the pointer is over (the HUD sets them).</summary>
        [NonSerialized] public EntityRef selection, hover;

        Transform markerRoot;
        Brackets selBrackets, hoverBrackets, previewBrackets, causeBrackets;
        Ribbon routeRibbon;
        Dots routeDots, causeDots;
        Transform targetRing, targetPin;
        readonly List<(Transform t, MeshFilter mf)> pins = new List<(Transform, MeshFilter)>();
        static Material overlayBase;
        static Mesh barMesh, flatMesh, discMesh, ringMesh;
        static readonly Dictionary<string, Mesh> pinMeshes = new Dictionary<string, Mesh>();

        // ------------------------------------------------------------------ drawing pieces

        /// <summary>The overlay material in a colour and opacity, drawn in an order among the markers (and through what stands in front, if asked).</summary>
        static Material Overlay(string hex, float opacity, int order, bool always = false)
        {
            if (overlayBase == null)
            {
                overlayBase = Resources.Load<Material>("WareFlowOverlay");
                if (overlayBase == null)
                {
                    Debug.LogWarning("WareFlow: Resources/WareFlowOverlay is missing (SceneTools makes it); markers draw unlit opaque.");
                    overlayBase = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                }
            }
            var m = new Material(overlayBase) { name = $"Marker {hex}" };
            var c = Palette.Hex(hex);
            c.a = opacity;
            m.SetColor("_BaseColor", c);
            m.SetFloat("_ZTest", always ? (float)UnityEngine.Rendering.CompareFunction.Always : (float)UnityEngine.Rendering.CompareFunction.LessEqual);
            m.renderQueue = 3000 + order;
            return m;
        }

        static Mesh BarMesh() => barMesh != null ? barMesh : barMesh = new GeoBuilder().Box(1, 0.06f, 1, 0, 0, 0, "#ffffff").Build("Marker bar");

        static Mesh FlatMesh() => flatMesh != null ? flatMesh : flatMesh = new GeoBuilder().Flat(1, 1, 0, 0, 0, "#ffffff").Build("Marker fill");

        /// <summary>A disc of radius 0.28 m lying flat (the route's dots).</summary>
        static Mesh DiscMesh()
        {
            if (discMesh != null) return discMesh;
            const int SEG = 12;
            var v = new List<Vector3> { Vector3.zero };
            var tris = new List<int>();
            for (int i = 0; i < SEG; i++)
            {
                float a = i * Mathf.PI * 2 / SEG;
                v.Add(new Vector3(Mathf.Cos(a) * 0.28f, 0, Mathf.Sin(a) * 0.28f));
                tris.AddRange(new[] { 0, 1 + (i + 1) % SEG, 1 + i });
            }
            discMesh = new Mesh { name = "Marker dot" };
            discMesh.SetVertices(v);
            discMesh.SetColors(Enumerable(v.Count, Color.white));
            discMesh.SetTriangles(tris, 0);
            return discMesh;
        }

        /// <summary>
        /// The target's ring, 4.4 m across: the original's radial glow (clear inside 1 m, half at 1.8 m, full at 2 m, clear
        /// again at the edge) as rings of vertices whose opacity the shader blends between.
        /// </summary>
        static Mesh RingMesh()
        {
            if (ringMesh != null) return ringMesh;
            const int SEG = 48;
            float[] radii = { 1.03f, 1.83f, 2.01f, 2.17f };
            float[] alphas = { 0, 0.55f, 1, 0 };
            var v = new List<Vector3>();
            var c = new List<Color>();
            var tris = new List<int>();
            for (int r = 0; r < radii.Length; r++)
                for (int i = 0; i < SEG; i++)
                {
                    float a = i * Mathf.PI * 2 / SEG;
                    v.Add(new Vector3(Mathf.Cos(a) * radii[r], 0, Mathf.Sin(a) * radii[r]));
                    c.Add(new Color(1, 1, 1, alphas[r]));
                }
            for (int r = 0; r + 1 < radii.Length; r++)
                for (int i = 0; i < SEG; i++)
                {
                    int a = r * SEG + i, b = r * SEG + (i + 1) % SEG, d = (r + 1) * SEG + i, e = (r + 1) * SEG + (i + 1) % SEG;
                    tris.AddRange(new[] { a, d, b, b, d, e });
                }
            ringMesh = new Mesh { name = "Marker ring" };
            ringMesh.SetVertices(v);
            ringMesh.SetColors(c);
            ringMesh.SetTriangles(tris, 0);
            return ringMesh;
        }

        /// <summary>
        /// A map pin 1.3 m wide and 1.65 m tall standing on its tip (the original's pin texture as a shape): a round head
        /// in its colour with a white dot, narrowing to the point. Faces the camera.
        /// </summary>
        static Mesh PinMesh(string hex)
        {
            if (pinMeshes.TryGetValue(hex, out var have)) return have;
            const float S = 1.3f / 128;
            Vector3 P(float px, float py, float z = 0) => new Vector3((px - 64) * S, (160 - py) * S, z);
            var col = Palette.Hex(hex).linear;
            var v = new List<Vector3>();
            var c = new List<Color>();
            var tris = new List<int>();
            // the head and the point, as a fan round the head's centre
            v.Add(P(64, 58));
            c.Add(col);
            const int ARC = 28;
            for (int i = 0; i <= ARC; i++)
            {
                float a = Mathf.PI * (0.82f + 1.36f * i / ARC);
                v.Add(P(64 + Mathf.Cos(a) * 46, 58 + Mathf.Sin(a) * 46));
                c.Add(col);
            }
            v.Add(P(64, 152));
            c.Add(col);
            int n = v.Count;
            for (int i = 1; i < n - 1; i++) tris.AddRange(new[] { 0, i, i + 1 });
            tris.AddRange(new[] { 0, n - 1, 1 });
            // the white dot, a little in front
            int d0 = v.Count;
            v.Add(P(64, 58, -0.01f));
            c.Add(Color.white);
            const int DOT = 20;
            for (int i = 0; i < DOT; i++)
            {
                float a = i * Mathf.PI * 2 / DOT;
                v.Add(P(64 + Mathf.Cos(a) * 18, 58 + Mathf.Sin(a) * 18, -0.01f));
                c.Add(Color.white);
            }
            for (int i = 0; i < DOT; i++) tris.AddRange(new[] { d0, d0 + 1 + i, d0 + 1 + (i + 1) % DOT });
            var m = new Mesh { name = $"Pin {hex}" };
            m.SetVertices(v);
            m.SetColors(c);
            m.SetTriangles(tris, 0);
            pinMeshes[hex] = m;
            return m;
        }

        static List<Color> Enumerable(int n, Color c)
        {
            var l = new List<Color>(n);
            for (int i = 0; i < n; i++) l.Add(c);
            return l;
        }

        static Transform Child(Transform parent, string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go.transform;
        }

        /// <summary>Four L-shaped corner brackets and a translucent fill over a footprint.</summary>
        sealed class Brackets
        {
            readonly Transform group;
            readonly Transform[] bars = new Transform[8];
            readonly Transform fill;
            readonly Material barMat;

            public Brackets(Transform parent, string name, string hex, float fillOpacity, float opacity = 1, int order = 0)
            {
                group = new GameObject(name).transform;
                group.SetParent(parent, false);
                barMat = Overlay(hex, opacity, 4 + order);
                for (int i = 0; i < 8; i++) bars[i] = Child(group, "Bar", BarMesh(), barMat);
                fill = Child(group, "Fill", FlatMesh(), Overlay(hex, fillOpacity, 3 + order));
                group.gameObject.SetActive(false);
            }

            /// <summary>Corners drawn over whatever stands in front of them (racks, a forklift's own load), or hidden by it as usual.</summary>
            public bool SeeThrough
            {
                set => barMat.SetFloat("_ZTest", value ? (float)UnityEngine.Rendering.CompareFunction.Always : (float)UnityEngine.Rendering.CompareFunction.LessEqual);
            }

            public void Set(Footprint? fp, float pad, float thickness)
            {
                if (fp == null)
                {
                    if (group.gameObject.activeSelf) group.gameObject.SetActive(false);
                    return;
                }
                var f = fp.Value;
                if (!group.gameObject.activeSelf) group.gameObject.SetActive(true);
                group.localPosition = W(f.x, f.y + 0.06, f.z);
                group.localRotation = Quaternion.Euler(0, (float)(f.heading * Mathf.Rad2Deg), 0);
                float L = (float)f.length + pad * 2;
                float Wd = (float)f.width + pad * 2;
                float arm = Mathf.Min(1.6f, Mathf.Min(L, Wd) * 0.32f);
                int i = 0;
                foreach (int sx in new[] { -1, 1 })
                    foreach (int sz in new[] { -1, 1 })
                    {
                        float cx = sx * L / 2, cz = sz * Wd / 2;
                        var a = bars[i++];
                        a.localScale = new Vector3(arm, 1, thickness);
                        a.localPosition = new Vector3(cx - sx * arm / 2, 0, -(cz - sz * thickness / 2));
                        var b = bars[i++];
                        b.localScale = new Vector3(thickness, 1, arm);
                        b.localPosition = new Vector3(cx - sx * thickness / 2, 0, -(cz - sz * arm / 2));
                    }
                fill.localScale = new Vector3(L, 1, Wd);
            }
        }

        /// <summary>A flat ribbon along a polyline.</summary>
        sealed class Ribbon
        {
            readonly Transform t;
            readonly Mesh mesh = new Mesh { name = "Route" };
            string key = "";

            public Ribbon(Transform parent, string hex, float opacity, int order)
            {
                t = Child(parent, "Route", mesh, Overlay(hex, opacity, order));
                t.gameObject.SetActive(false);
            }

            public void Set(List<Vec2> points, float width, float y, string k)
            {
                if (points == null || points.Count < 2)
                {
                    if (t.gameObject.activeSelf) t.gameObject.SetActive(false);
                    key = "";
                    return;
                }
                if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
                if (k == key) return;
                key = k;
                var v = new List<Vector3>();
                var tris = new List<int>();
                for (int i = 0; i < points.Count; i++)
                {
                    var a = points[Math.Max(0, i - 1)];
                    var b = points[Math.Min(points.Count - 1, i + 1)];
                    double dx = b.x - a.x, dz = b.z - a.z;
                    double l = Math.Sqrt(dx * dx + dz * dz);
                    if (l == 0) l = 1;
                    dx /= l;
                    dz /= l;
                    var p = points[i];
                    v.Add(W(p.x - dz * width * 0.5, y, p.z + dx * width * 0.5));
                    v.Add(W(p.x + dz * width * 0.5, y, p.z - dx * width * 0.5));
                    if (i > 0)
                    {
                        int q = i * 2;
                        tris.AddRange(new[] { q - 2, q - 1, q, q - 1, q + 1, q });
                    }
                }
                mesh.Clear();
                mesh.SetVertices(v);
                mesh.SetColors(Enumerable(v.Count, Color.white));
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateBounds();
            }
        }

        /// <summary>Dots spaced along a polyline, up to a number.</summary>
        sealed class Dots
        {
            readonly Transform t;
            readonly Mesh mesh = new Mesh { name = "Dots" };
            readonly int max;
            string key = "";

            public Dots(Transform parent, string hex, int order, int max = 220)
            {
                this.max = max;
                t = Child(parent, "Dots", mesh, Overlay(hex, 0.95f, order));
                t.gameObject.SetActive(false);
            }

            public void Set(List<Vec2> points, float spacing, float y, string k)
            {
                if (points == null || points.Count < 2)
                {
                    if (t.gameObject.activeSelf) t.gameObject.SetActive(false);
                    key = "";
                    return;
                }
                if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
                if (k == key) return;
                key = k;
                var disc = DiscMesh();
                var dv = disc.vertices;
                var dt = disc.triangles;
                var v = new List<Vector3>();
                var tris = new List<int>();
                int n = 0;
                double carry = 0;
                for (int i = 1; i < points.Count && n < max; i++)
                {
                    var a = points[i - 1];
                    var b = points[i];
                    double l = Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.z - a.z) * (b.z - a.z));
                    double s = carry;
                    while (s < l && n < max)
                    {
                        double u = s / l;
                        var at = W(a.x + (b.x - a.x) * u, y, a.z + (b.z - a.z) * u);
                        int o = v.Count;
                        foreach (var p in dv) v.Add(at + p);
                        foreach (var q in dt) tris.Add(o + q);
                        n++;
                        s += spacing;
                    }
                    carry = s - l;
                }
                mesh.Clear();
                mesh.indexFormat = v.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
                mesh.SetVertices(v);
                mesh.SetColors(Enumerable(v.Count, Color.white));
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateBounds();
            }
        }

        // ------------------------------------------------------------------ what to show

        void BuildMarkers()
        {
            if (markerRoot != null) return;
            markerRoot = new GameObject("Markers").transform;
            markerRoot.SetParent(transform, false);
            selBrackets = new Brackets(markerRoot, "Selection", P.select, 0.13f);
            hoverBrackets = new Brackets(markerRoot, "Hover", P.hover, 0.06f, 0.85f);
            previewBrackets = new Brackets(markerRoot, "Order preview", "#1f9d62", 0.16f);
            routeRibbon = new Ribbon(markerRoot, P.route, 0.8f, 3);
            routeDots = new Dots(markerRoot, P.route, 4);
            // what holds the selection up is drawn over its route where the two run together
            causeBrackets = new Brackets(markerRoot, "Cause", P.pinAmber, 0.1f, 1, 1);
            causeDots = new Dots(markerRoot, P.pinAmber, 5, 60);
            targetRing = Child(markerRoot, "Target", RingMesh(), Overlay(P.select, 1, 4));
            targetRing.gameObject.SetActive(false);
            targetPin = Child(markerRoot, "Target pin", PinMesh(P.pinBlue), Overlay("#ffffff", 1, 6));
            targetPin.localScale = new Vector3(1.5f / 1.3f, 1.9f / 1.65f, 1);
            targetPin.gameObject.SetActive(false);
        }

        sealed class Preview
        {
            public List<Vec2> route, dots;
            public string routeKey = "", dotKey = "";
            public double dotY = 0.08;
            public (double x, double y, double z)? target;
        }

        /// <summary>The route, reverse and destination previews for the selected truck or forklift.</summary>
        static Preview RoutePreview(GameState s, SiteLayout L, EntityRef sel)
        {
            var o = new Preview();
            if (sel?.kind == EntityKind.truck)
            {
                var t = s.trucks[sel.id];
                if (t == null || !t.spawned) return o;
                var m = t.motion;
                if (m != null && m.path.Count > 0)
                {
                    var smp = MathUtil.SampleAt(m.path, m.cum, m.s);
                    var rest = new List<Vec2> { smp.p };
                    for (int i = smp.i + 1; i < m.path.Count; i++) rest.Add(m.path[i]);
                    if (m.reverse)
                    {
                        o.dots = rest;
                        o.dotKey = $"{t.id}:{smp.i}:{Math.Round(m.s)}";
                    }
                    else
                    {
                        o.route = rest;
                        o.routeKey = $"{t.id}:{m.cum.Count}:{smp.i}:{Math.Round(m.s * 2)}";
                    }
                    if (m.onArrive == OnArrive.dockApproach && !string.IsNullOrEmpty(t.assignedDock) && m.path.Count >= 2)
                    {
                        // preview the reverse onto the dock from the end of the approach
                        var spec = Vehicles.TRUCK_SPECS[t.kind];
                        var end = m.path[m.path.Count - 1];
                        var prev = m.path[m.path.Count - 2];
                        double dx = end.x - prev.x, dz = end.z - prev.z;
                        double l = Math.Sqrt(dx * dx + dz * dz);
                        if (l == 0) l = 1;
                        double chain = 0;
                        foreach (var k in spec.links) chain += k;
                        var rear = new Vec2(end.x - dx / l * chain, end.z - dz / l * chain);
                        o.dots = TruckRoutes.ReverseIntoDock(spec, rear, new Vec2(-dx / l, -dz / l), DockX(t.assignedDock), DockDir(t.assignedDock));
                        o.dotKey = $"{t.id}:rev:{t.assignedDock}";
                    }
                }
                if (!string.IsNullOrEmpty(t.assignedDock) && (t.status == TruckStatus.movingToDock || t.status == TruckStatus.docking || t.status == TruckStatus.queued || t.status == TruckStatus.waitingAtGate))
                    o.target = (DockX(t.assignedDock), 0, TruckRoutes.DockLeadZ(Helpers.SpecOf(t), DockDir(t.assignedDock)) + 3 * DockDir(t.assignedDock));
            }
            else if (sel?.kind == EntityKind.forklift)
            {
                var f = s.forklifts[sel.id];
                if (f == null) return o;
                var pts = new List<Vec2> { new Vec2(f.x, f.z) };
                for (int i = f.stepIndex; i < f.steps.Count; i++)
                {
                    if (!(f.steps[i] is StepDrive st)) continue;
                    int start = i == f.stepIndex ? Math.Max(1, (int)Math.Floor(f.stepProgress)) : 0;
                    for (int k = start; k < st.path.Count; k++) pts.Add(st.path[k]);
                }
                if (pts.Count > 1)
                {
                    o.dots = pts;
                    o.dotKey = $"{f.id}:{f.stepIndex}:{f.steps.Count}:{Math.Round(f.x * 2)}:{Math.Round(f.z * 2)}";
                    o.dotY = FLOOR_Y + 0.06;
                }
                var task = !string.IsNullOrEmpty(f.taskId) ? s.tasks[f.taskId] : null;
                if (task != null && !string.IsNullOrEmpty(task.destSlot))
                {
                    var d = L.slots[task.destSlot];
                    if (d != null) o.target = (d.x, d.y, d.z);
                }
                else if (task?.to is EndpointTruck && !string.IsNullOrEmpty(task.dockId))
                    o.target = (DockX(task.dockId), FLOOR_Y, DockWallZ(task.dockId) - DockDir(task.dockId));
            }
            return o;
        }

        struct Pin
        {
            public double x, y, z;
            public string color;
        }

        /// <summary>Pins over trucks waiting too long, offline docks, broken or stuck forklifts and damaged or miscounted pallets.</summary>
        static List<Pin> AlertPins(GameState s, SiteLayout L, bool interior, double alpha)
        {
            var pins = new List<Pin>();
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!t.spawned) continue;
                bool waitLong = (t.status == TruckStatus.waiting && s.time - t.statusSince > 8)
                    || (t.status == TruckStatus.waitingAtGate && t.checkedIn && s.time - t.statusSince > 20)
                    || (t.status == TruckStatus.queued && Format.IsSet(t.waitStartAt) && s.time - t.waitStartAt > 90 && t.motion == null);
                bool tutorialPin = s.tutorial.active && s.tutorial.step == Tutorial.TUTORIAL_STEP.arrival && t.tutorial;
                if (!waitLong && !tutorialPin) continue;
                var fp = Footprints.Of(s, L, new EntityRef(EntityKind.truck, t.id), alpha);
                if (fp != null) pins.Add(new Pin { x = fp.Value.x, y = 4.6, z = fp.Value.z, color = tutorialPin ? P.pinBlue : P.pinAmber });
            }
            foreach (var d in s.docks.ValuesInPlace)
                if (d.status == DockStatus.offline) pins.Add(new Pin { x = DockX(d.id), y = 7.2, z = DockWallZ(d.id) + DockDir(d.id), color = P.pinRed });
            if (s.tutorial.active && s.tutorial.step == Tutorial.TUTORIAL_STEP.dock)
            {
                // the door the guided shift's delivery should go to, the one its card names: the inbound door at a hub, Dock 2 in
                // the classic building while Dock 1 is loading (TutorialContext)
                string id = TutorialContext.InboundDoor(s, s.trucks[Tutorial.TUTORIAL_TRUCK])?.id ?? "D2";
                var d2 = s.docks[id];
                if (d2 != null && string.IsNullOrEmpty(d2.truckId)) pins.Add(new Pin { x = DockX(id), y = 0.4, z = DockWallZ(id) + DockDir(id) * 6, color = P.pinBlue });
            }
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                // a breakdown shows at any zoom: with the roof on, the pin floats above it over the forklift
                if (f.status == ForkliftStatus.broken && !Maintenance.InService(s, f))
                    pins.Add(new Pin { x = f.x, y = interior ? FLOOR_Y + 3 : L.building.height + 1.2, z = f.z, color = P.pinRed });
                else if (interior && Describe.ForkliftHeldUp(f)) pins.Add(new Pin { x = f.x, y = FLOOR_Y + 3, z = f.z, color = P.pinAmber });
            }
            if (interior)
            {
                // a miscounted pallet (records and count disagree until a recount) has no tint of its own: an amber pin finds it
                foreach (var p in s.pallets.ValuesInPlace)
                {
                    bool miscounted = p.recordedUnits != p.units && !(p.loc is PalletOnTruck);
                    if (!p.damaged && !miscounted) continue;
                    var wp = Helpers.PalletWorldPos(s, L, p);
                    if (wp.visible) pins.Add(new Pin { x = wp.x, y = wp.y + 1.5, z = wp.z, color = p.damaged ? P.pinRed : P.pinAmber });
                }
            }
            return pins;
        }

        /// <summary>What holds the selected forklift up, or for a selected dock the forklift its truck's load waits on; null when nothing does.</summary>
        static EntityRef CauseOf(GameState s, EntityRef sel)
        {
            EntityRef cause = null;
            if (sel?.kind == EntityKind.forklift)
            {
                var f = s.forklifts[sel.id];
                cause = f != null ? Waiting.ForkliftWait(s, f)?.cause : null;
            }
            else if (sel?.kind == EntityKind.dock) cause = DockCause(s, sel.id);
            return cause != null && !(cause.kind == sel.kind && cause.id == sel.id) ? cause : null;
        }

        static readonly WeakReference<GameState> dockCauseState = new WeakReference<GameState>(null);
        static long dockCauseTick = -1;
        static float dockCauseAt;
        static string dockCauseId;
        static EntityRef dockCause;

        /// <summary>
        /// A selected dock's cause (Waiting.DockWait), worked out once a tick, not every frame: with no forklift on its
        /// truck's work it replays a dispatch round (Waiting.NotTaken). Paused, again as the panel is drawn (0.4 s), for an
        /// order the player gives meanwhile.
        /// </summary>
        static EntityRef DockCause(GameState s, string dockId)
        {
            if (dockCauseState.TryGetTarget(out var was) && ReferenceEquals(was, s) && dockCauseTick == s.tick && dockCauseId == dockId && Time.unscaledTime < dockCauseAt + 0.4f) return dockCause;
            dockCause = Waiting.DockWait(s, dockId)?.cause;
            dockCauseState.SetTarget(s);
            dockCauseTick = s.tick;
            dockCauseAt = Time.unscaledTime;
            dockCauseId = dockId;
            return dockCause;
        }

        /// <summary>Order preview: a selected truck over a dock, or a selected forklift over somewhere it can take a pallet.</summary>
        static EntityRef PreviewTarget(EntityRef sel, EntityRef hover)
        {
            if (sel == null || hover == null) return null;
            if (sel.kind == EntityKind.truck && hover.kind == EntityKind.dock) return hover;
            if (sel.kind == EntityKind.forklift && (hover.kind == EntityKind.slot || hover.kind == EntityKind.dock || hover.kind == EntityKind.pallet || hover.kind == EntityKind.charger)) return hover;
            return null;
        }

        /// <summary>Show this frame's markers.</summary>
        void SyncMarkers(GameState s, SiteLayout L, float alpha, bool interior)
        {
            BuildMarkers();
            var sel = selection;
            float time = Time.unscaledTime;
            // Reduced motion: the brackets, the target's ring and the pins hold still; high contrast draws the brackets bolder
            bool calm = GameSettings.Calm;
            float bold = Theme.HighContrast ? 1.45f : 1;
            float pulse = calm ? 0 : Mathf.Sin(time * 4.2f) * 0.12f;
            selBrackets.Set(Footprints.Of(s, L, sel, alpha), 0.55f + pulse, 0.22f * bold);
            var hov = hover != null && (sel == null || sel.kind != hover.kind || sel.id != hover.id) ? hover : null;
            var previewRef = PreviewTarget(sel, hover);
            var preview = previewRef != null ? Footprints.Of(s, L, previewRef, alpha) : null;
            previewBrackets.Set(preview, 0.35f, 0.16f * bold);
            hoverBrackets.Set(preview != null ? null : Footprints.Of(s, L, hov, alpha), 0.4f, 0.14f * bold);
            var r = RoutePreview(s, L, sel);
            routeRibbon.Set(r.route, 0.9f, 0.07f, r.routeKey);
            routeDots.Set(r.dots, 0.95f, (float)r.dotY, r.dotKey);
            // what holds it up: steady amber brackets and a dotted line from the selection to it, seen through the racks
            // with the roof lifted
            var cause = CauseOf(s, sel);
            var cfp = cause != null ? Footprints.Of(s, L, cause, alpha) : null;
            var from = cfp != null && sel != null ? Footprints.Of(s, L, sel, alpha) : null;
            causeBrackets.Set(cfp, 0.35f, 0.14f * bold);
            causeBrackets.SeeThrough = interior;
            causeDots.Set(cfp != null && from != null ? new List<Vec2> { new Vec2(from.Value.x, from.Value.z), new Vec2(cfp.Value.x, cfp.Value.z) } : null,
                0.75f, (float)(cfp?.y ?? 0) + 0.1f,
                cfp != null && from != null ? $"{Math.Round(from.Value.x * 4)}:{Math.Round(from.Value.z * 4)}:{Math.Round(cfp.Value.x * 4)}:{Math.Round(cfp.Value.z * 4)}" : "");
            // where it is heading
            var cam = Camera.main;
            var facing = cam != null ? cam.transform.rotation : Quaternion.identity;
            if (r.target == null)
            {
                targetRing.gameObject.SetActive(false);
                targetPin.gameObject.SetActive(false);
            }
            else
            {
                var p = r.target.Value;
                targetRing.gameObject.SetActive(true);
                targetPin.gameObject.SetActive(true);
                float k = calm ? 1 : 1 + Mathf.Sin(time * 4) * 0.06f;
                targetRing.localScale = new Vector3(k, 1, k);
                targetRing.localPosition = W(p.x, p.y + 0.07, p.z);
                targetPin.localPosition = W(p.x, p.y + 3.2 + (calm ? 0 : Mathf.Sin(time * 3) * 0.25f), p.z);
                targetPin.rotation = facing;
            }
            // alert pins, bobbing (still with Reduced motion)
            var list = AlertPins(s, L, interior, alpha);
            while (pins.Count < list.Count)
            {
                var t = Child(markerRoot, "Pin", PinMesh(P.pinBlue), Overlay("#ffffff", 1, 6));
                pins.Add((t, t.GetComponent<MeshFilter>()));
            }
            for (int i = 0; i < pins.Count; i++)
            {
                var (t, mf) = pins[i];
                if (i >= list.Count)
                {
                    if (t.gameObject.activeSelf) t.gameObject.SetActive(false);
                    continue;
                }
                if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
                var p = list[i];
                mf.sharedMesh = PinMesh(p.color);
                t.localPosition = W(p.x, p.y + (calm ? 0 : Mathf.Sin(time * 2.6f + i) * 0.22f), p.z);
                t.rotation = facing;
            }
        }

        /// <summary>The middle of the yard tractor along its length, from its front point (render/layers/vehicles.ts TRACTOR_MID).</summary>
        const float TRACTOR_MID = (float)(YardSystem.TRACTOR.frontOverhang - (YardSystem.TRACTOR.frontOverhang + YardSystem.TRACTOR.wheelbase + YardSystem.TRACTOR.rearOverhang) / 2);

        /// <summary>Where a label above a vehicle goes, where the vehicle is drawn this frame (the original's anchorOf).</summary>
        public Vector3? VehicleAnchor(EntityKind kind, string id)
        {
            switch (kind)
            {
                case EntityKind.tractor:
                    if (tractorView == null) return null;
                    var r = tractorView.root;
                    return r.position + r.rotation * new Vector3(TRACTOR_MID, 0, 0) + Vector3.up * 3.9f;
                case EntityKind.truck:
                    if (!truckViews.TryGetValue(id, out var v)) return null;
                    var p = (v.trailer != null ? v.trailer : v.body).position;
                    return new Vector3(p.x, 4.6f, p.z);
                case EntityKind.forklift:
                    return forkliftViews.TryGetValue(id, out var f) ? f.root.position + Vector3.up * 3.2f : (Vector3?)null;
                default:
                    return null;
            }
        }

        /// <summary>Where a label above someone's head goes.</summary>
        public Vector3? PersonAnchor(string id) => personViews.TryGetValue(id, out var v) && v.root != null ? v.root.position + Vector3.up * 2.3f : (Vector3?)null;

        void ClearMarkers()
        {
            if (markerRoot != null) Destroy(markerRoot.gameObject);
            markerRoot = null;
            pins.Clear();
        }
    }
}
