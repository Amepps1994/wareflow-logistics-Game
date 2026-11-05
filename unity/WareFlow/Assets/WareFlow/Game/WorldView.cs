using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The site in Unity, drawn from the C# simulation: the yard, the building, its racks, lanes, doors and chargers once,
    /// and every tick the trucks, forklifts, pallets and people where the simulation has them (interpolated between ticks).
    ///
    /// The simulation's plan is x east and z south, y up (the original's Three.js scene, right-handed); Unity is
    /// left-handed, so a plan point (x, y, z) stands at (x, y, -z) and a heading h (from +x towards +z) faces
    /// (cos h, 0, -sin h). The view keeps the original's look the right way round.
    /// </summary>
    public sealed class WorldView : MonoBehaviour
    {
        [NonSerialized] public Simulation sim;
        Transform staticRoot;
        Transform dynamicRoot;
        string builtFor;

        readonly Dictionary<string, Transform> trucks = new Dictionary<string, Transform>();
        readonly Dictionary<string, Transform> forklifts = new Dictionary<string, Transform>();
        readonly Dictionary<string, Transform> pallets = new Dictionary<string, Transform>();
        readonly Dictionary<string, Transform> people = new Dictionary<string, Transform>();
        readonly HashSet<string> seen = new HashSet<string>();

        public static Vector3 W(double x, double y, double z) => new Vector3((float)x, (float)y, (float)-z);

        public static Quaternion Yaw(double heading) => Quaternion.LookRotation(new Vector3((float)Math.Cos(heading), 0, (float)-Math.Sin(heading)), Vector3.up);

        static Transform Box(Transform parent, string name, string color, Vector3 center, Vector3 size, Quaternion? rot = null)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null) DestroyImmediate(col);
            go.GetComponent<MeshRenderer>().sharedMaterial = Palette.Mat(color);
            var t = go.transform;
            t.SetParent(parent, false);
            t.localPosition = center;
            t.localRotation = rot ?? Quaternion.identity;
            t.localScale = size;
            return t;
        }

        /// <summary>A box spanning plan x0..x1, z0..z1 from height y0 to y1.</summary>
        static Transform Slab(Transform parent, string name, string color, double x0, double x1, double z0, double z1, double y0, double y1)
        {
            var c = W((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2);
            var size = new Vector3((float)Math.Abs(x1 - x0), (float)Math.Max(0.01, y1 - y0), (float)Math.Abs(z1 - z0));
            return Box(parent, name, color, c, size);
        }

        /// <summary>Start drawing a simulation (a new one, or the network's site on screen).</summary>
        public void Show(Simulation simulation)
        {
            sim = simulation;
            Rebuild();
        }

        void Rebuild()
        {
            if (staticRoot != null) DestroyImmediate(staticRoot.gameObject);
            if (dynamicRoot != null) DestroyImmediate(dynamicRoot.gameObject);
            trucks.Clear();
            forklifts.Clear();
            pallets.Clear();
            people.Clear();
            staticRoot = new GameObject("Static world").transform;
            staticRoot.SetParent(transform, false);
            dynamicRoot = new GameObject("Vehicles and stock").transform;
            dynamicRoot.SetParent(transform, false);
            if (sim == null) return;
            var L = GetLayout(sim.state);
            builtFor = L.signature;
            BuildStatic(L);
        }

        void BuildStatic(SiteLayout L)
        {
            var root = staticRoot;
            var b = L.building;
            var site = L.site;
            // the land, the yard and the public road
            Slab(root, "Ground", Palette.ground, site.x0 - 80, site.x1 + 80, site.z0 - 60, LANES.road.z + 40, -0.2, -0.05);
            Slab(root, "Yard", Palette.sitePaving, site.x0, site.x1, site.z0, site.z1, -0.05, 0);
            Slab(root, "Road", Palette.road, LANES.road.x0, LANES.road.x1, LANES.road.z - LANES.road.half, LANES.road.z + LANES.road.half, -0.05, 0.01);
            // the dock apron in front of the doors
            Slab(root, "Dock apron", Palette.dockApron, b.x0, b.x1, b.z1, APRON.z1, 0, 0.02);
            // the building: its floor at dock height, and walls cut away at head height so the floor can be seen
            Slab(root, "Floor", Palette.floor, b.x0, b.x1, b.z0, b.z1, 0, FLOOR_Y);
            double wallTop = FLOOR_Y + 2.2;
            double t = b.wall;
            Slab(root, "Wall north", Palette.clad, b.x0, b.x1, b.z0 - t, b.z0, 0, wallTop);
            Slab(root, "Wall west", Palette.clad, b.x0 - t, b.x0, b.z0, b.z1, 0, wallTop);
            Slab(root, "Wall east", Palette.clad, b.x1, b.x1 + t, b.z0, b.z1, 0, wallTop);
            Slab(root, "Wall south base", Palette.cladBase, b.x0, b.x1, b.z1, b.z1 + t, 0, FLOOR_Y);
            // dock doors: a dark portal in the wall line and a shelter, both walls at a hub
            foreach (var d in L.docks)
            {
                double z = d.wallZ;
                double dir = d.side == DockSide.north ? -1 : 1;
                Slab(root, $"Door {d.id}", Palette.shelter, d.x - 1.8, d.x + 1.8, Math.Min(z, z + dir * 0.6), Math.Max(z, z + dir * 0.6), FLOOR_Y, FLOOR_Y + 3.4);
                Slab(root, $"Leveller {d.id}", Palette.doorSlat, d.x - 1.2, d.x + 1.2, Math.Min(z, z + dir * 1.2), Math.Max(z, z + dir * 1.2), FLOOR_Y - 0.05, FLOOR_Y);
            }
            // storage: rack decks at their beam heights, uprights at each rack slot's corners; lanes as painted squares
            foreach (var def in L.slots.ValuesInPlace)
            {
                switch (def.kind)
                {
                    case SlotKind.rack:
                    {
                        double y = def.y;
                        Box(root, $"Deck {def.id}", Palette.rackBeam, W(def.x, y - 0.06, def.z), new Vector3(1.3f, 0.1f, 1.15f));
                        if (def.level == 0)
                        {
                            Box(root, $"Upright {def.id} a", Palette.rackUpright, W(def.x - 0.68, FLOOR_Y + 2.6, def.z - 0.55), new Vector3(0.09f, 5.2f, 0.09f));
                            Box(root, $"Upright {def.id} b", Palette.rackUpright, W(def.x - 0.68, FLOOR_Y + 2.6, def.z + 0.55), new Vector3(0.09f, 5.2f, 0.09f));
                        }
                        break;
                    }
                    case SlotKind.stage:
                    case SlotKind.hold:
                        Box(root, $"Lane {def.id}", Palette.stageLane, W(def.x, def.y + 0.005, def.z), new Vector3(1.3f, 0.01f, 1.3f));
                        break;
                    case SlotKind.sort:
                    case SlotKind.repack:
                        Box(root, $"Sort {def.id}", Palette.sortLane, W(def.x, def.y + 0.005, def.z), new Vector3(1.3f, 0.01f, 1.3f));
                        break;
                }
            }
            foreach (var c in L.chargers) Box(root, $"Charger {c.id}", Palette.charger, W(c.x, FLOOR_Y + 0.8, c.z), new Vector3(0.7f, 1.6f, 0.5f));
            // the staging stalls in the yard
            foreach (var x in STALL_XS) Slab(root, $"Stall {x}", Palette.apron, x - 1.6, x + 1.6, STALL_Z.north, STALL_Z.south, 0, 0.015);
        }

        void Update()
        {
            if (sim == null) return;
            Sync((float)sim.alpha);
        }

        /// <summary>Put every moving thing where the simulation has it, `alpha` of the way from the last tick to this one.</summary>
        public void Sync(float alpha)
        {
            var s = sim.state;
            var L = GetLayout(s);
            if (L.signature != builtFor) Rebuild();
            SyncTrucks(s, alpha);
            SyncForklifts(s, alpha);
            SyncPallets(s, L, alpha);
            SyncPeople(s);
        }

        static double Lerp(double a, double b, double t) => a + (b - a) * t;

        static double LerpAngle(double a, double b, double t) => a + MathUtil.WrapAngle(b - a) * t;

        void Prune(Dictionary<string, Transform> map)
        {
            List<string> gone = null;
            foreach (var kv in map) if (!seen.Contains(kv.Key)) (gone ??= new List<string>()).Add(kv.Key);
            if (gone == null) return;
            foreach (var id in gone)
            {
                if (map[id] != null)
                {
                    if (Application.isPlaying) Destroy(map[id].gameObject);
                    else DestroyImmediate(map[id].gameObject);
                }
                map.Remove(id);
            }
        }

        void SyncTrucks(GameState s, float alpha)
        {
            seen.Clear();
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!t.spawned || t.status == TruckStatus.inTransit || t.status == TruckStatus.completed || t.pts.Count == 0) continue;
                seen.Add(t.id);
                var spec = Vehicles.TRUCK_SPECS[t.kind];
                if (!trucks.TryGetValue(t.id, out var root))
                {
                    root = new GameObject(t.id).transform;
                    root.SetParent(dynamicRoot, false);
                    // one box per link of the chain: the cab (or the van) first, then the trailer
                    for (int i = 0; i < Math.Max(1, t.pts.Count - 1); i++)
                    {
                        var seg = Box(root, $"{t.id} body {i}", i == 0 ? Palette.cab : Palette.trailer, Vector3.zero, Vector3.one);
                        seg.gameObject.SetActive(t.pts.Count > 1);
                    }
                    trucks[t.id] = root;
                }
                int n = t.pts.Count;
                for (int i = 0; i < root.childCount; i++)
                {
                    var seg = root.GetChild(i);
                    if (i + 1 >= n)
                    {
                        seg.gameObject.SetActive(false);
                        continue;
                    }
                    seg.gameObject.SetActive(true);
                    Vec2 a = Interp(t, i, alpha);
                    Vec2 b = Interp(t, i + 1, alpha);
                    double dx = a.x - b.x, dz = a.z - b.z;
                    double len = Math.Sqrt(dx * dx + dz * dz);
                    if (len < 1e-4) continue;
                    double ux = dx / len, uz = dz / len;
                    // the front overhang ahead of the first point, the rear one behind the last
                    double front = i == 0 ? spec.frontOverhang : 0.2;
                    double rear = i + 2 == n ? spec.rearOverhang : 0.2;
                    double cx = (a.x + ux * front + b.x - ux * rear) / 2;
                    double cz = (a.z + uz * front + b.z - uz * rear) / 2;
                    double total = len + front + rear;
                    float height = i == 0 && n > 2 ? 3.1f : 3.6f;
                    seg.localPosition = W(cx, height / 2 + 0.35, cz);
                    seg.localRotation = Yaw(Math.Atan2(uz, ux));
                    seg.localScale = new Vector3((float)spec.width, height, (float)total);
                }
            }
            Prune(trucks);
        }

        static Vec2 Interp(Truck t, int i, float alpha)
        {
            var p = t.pts[i];
            if (i >= t.prevPts.Count) return p;
            var q = t.prevPts[i];
            return new Vec2(Lerp(q.x, p.x, alpha), Lerp(q.z, p.z, alpha));
        }

        void SyncForklifts(GameState s, float alpha)
        {
            seen.Clear();
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                seen.Add(f.id);
                if (!forklifts.TryGetValue(f.id, out var root))
                {
                    root = new GameObject(f.id).transform;
                    root.SetParent(dynamicRoot, false);
                    // body over its counterweight, the mast at the front, two forks on the carriage
                    Box(root, "Body", Palette.forklift, new Vector3(0, 0.9f, -0.35f), new Vector3(1.1f, 1.3f, 1.9f));
                    Box(root, "Guard", Palette.forkliftDark, new Vector3(0, 2.0f, -0.45f), new Vector3(1.05f, 0.08f, 1.2f));
                    Box(root, "Mast", Palette.forkliftDark, new Vector3(0, 1.4f, 0.68f), new Vector3(0.9f, 2.6f, 0.12f));
                    var carriage = new GameObject("Carriage").transform;
                    carriage.SetParent(root, false);
                    Box(carriage, "Fork L", Palette.fork, new Vector3(-0.3f, 0, 1.35f), new Vector3(0.12f, 0.06f, 1.2f));
                    Box(carriage, "Fork R", Palette.fork, new Vector3(0.3f, 0, 1.35f), new Vector3(0.12f, 0.06f, 1.2f));
                    forklifts[f.id] = root;
                }
                double x = Lerp(f.prevX, f.x, alpha);
                double z = Lerp(f.prevZ, f.z, alpha);
                double h = LerpAngle(f.prevHeading, f.heading, alpha);
                double fork = Lerp(f.prevFork, f.fork, alpha);
                root.localPosition = W(x, FLOOR_Y, z);
                root.localRotation = Yaw(h);
                root.Find("Carriage").localPosition = new Vector3(0, (float)fork, 0);
            }
            Prune(forklifts);
        }

        void SyncPallets(GameState s, SiteLayout L, float alpha)
        {
            seen.Clear();
            foreach (var p in s.pallets.ValuesInPlace)
            {
                // aboard a truck the trailer hides it
                if (p.loc is PalletOnTruck) continue;
                var wp = Helpers.PalletWorldPos(s, L, p, alpha);
                if (!wp.visible) continue;
                seen.Add(p.id);
                bool cage = Products.Product(p.sku).freight != Freight.goods;
                if (!pallets.TryGetValue(p.id, out var t))
                {
                    t = Box(dynamicRoot, p.id, cage ? Palette.cage : Palette.carton, Vector3.zero, cage ? new Vector3(0.8f, 1.6f, 0.9f) : new Vector3(1.1f, 1.05f, 1.1f));
                    pallets[p.id] = t;
                }
                var mr = t.GetComponent<MeshRenderer>();
                var want = Palette.Mat(p.damaged ? Palette.cartonDamaged : cage ? Palette.cage : Palette.carton);
                if (mr.sharedMaterial != want) mr.sharedMaterial = want;
                t.localPosition = W(wp.x, wp.y + t.localScale.y / 2 + 0.12, wp.z);
                t.localRotation = Yaw(wp.heading);
            }
            Prune(pallets);
        }

        void SyncPeople(GameState s)
        {
            seen.Clear();
            foreach (var m in s.staff.ValuesInPlace)
            {
                // off site, or aboard a forklift (the forklift shows them)
                if (m.status == StaffStatus.offsite || m.post is PostForklift && (m.status == StaffStatus.working || m.status == StaffStatus.handover)) continue;
                seen.Add(m.id);
                if (!people.TryGetValue(m.id, out var t))
                {
                    var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                    go.name = m.id;
                    DestroyImmediate(go.GetComponent<Collider>());
                    go.GetComponent<MeshRenderer>().sharedMaterial = Palette.Mat(Staff.VestColor(m.role));
                    t = go.transform;
                    t.SetParent(dynamicRoot, false);
                    t.localScale = new Vector3(0.5f, 0.85f, 0.5f);
                    people[m.id] = t;
                }
                double y = m.indoor ? FLOOR_Y : 0;
                t.localPosition = W(m.x, y + 0.85, m.z);
                t.localRotation = Yaw(m.heading);
            }
            Prune(people);
        }
    }
}
