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
    public sealed partial class WorldView : MonoBehaviour
    {
        [NonSerialized] public Simulation sim;
        /// <summary>Something inside is selected (the HUD sets it): the cutaway opens for it.</summary>
        [NonSerialized] public bool wantInterior;
        /// <summary>The Operations view is on (the HUD's I key): the roof lifts for it whatever the Cutaway setting.</summary>
        [NonSerialized] public bool operationsView;
        Transform staticRoot;
        Transform dynamicRoot;
        string builtFor;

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
            ClearVehicles();
            palletViews.Clear();
            personViews.Clear();
            staticRoot = new GameObject("Static world").transform;
            staticRoot.SetParent(transform, false);
            dynamicRoot = new GameObject("Vehicles and stock").transform;
            dynamicRoot.SetParent(transform, false);
            if (sim == null) return;
            var L = GetLayout(sim.state);
            builtFor = StaticKeyNow(sim.state, L);
            SetIndoorBuilding(L.building);
            // the site's light and shade field's box (the lamps built below ask whether it covers them: WorldSiteField)
            BeginSiteField(L);
            BuildStatic(L);
            BuildInterior(L, sim.state);
            BuildSite(L, sim.state);
            // the yard's kit, the bus stops and the road's traffic (world pass: WorldSiteKit, WorldTraffic, WorldTownsfolk)
            BuildWorld4(L, sim.state);
            BuildShell(L, sim.state);
            // the hall lit by its lamps and rooflights, from the ones just built (WorldHallLight)
            BuildHallLight(L);
            BuildFloorWear(L);
            BuildYardWear(sim.state.siteId, L.hub);
            ApplyGraphics();
            // the sky's occlusion measured again from the new world on the next frame (WorldSkyOcclusion), and the site's
            // light and shade field made again (WorldSiteField)
            SkyOcclusionDirty();
            SiteFieldDirty();
        }

        /// <summary>What the static world is built from: the layout, the upgrades that add furniture (the automated sorter, the breakroom) and the Graphics setting's world detail.</summary>
        static string StaticKey(GameState s, SiteLayout L)
        {
            // the doors with a conveyor and those kept for outbound have their word on the floor
            var outbound = new List<string>();
            foreach (var d in s.docks.ValuesInPlace) if (d.mode == DockMode.outbound) outbound.Add(d.id);
            return $"{L.signature}:{s.upgrades.Get(UpgradeId.automatedSorting)}:{s.upgrades.Get(UpgradeId.breakroom)}:{string.Join(",", Conveyors.ConveyorDocks(s.docks))}:{string.Join(",", outbound)}:d{GraphicsQuality.WorldKey}";
        }

        // what the static key was last made from: Sync checks it every frame, and makes the key again only when one changes
        string keyText, keySignature;
        int keySorting, keyBreakroom, keyDetail;
        readonly List<(string id, bool conveyor, bool outbound)> keyDocks = new List<(string, bool, bool)>();

        /// <summary>StaticKey now, made again only when what it is made from has changed (the same key, without its lists and strings every frame).</summary>
        string StaticKeyNow(GameState s, SiteLayout L)
        {
            int sorting = s.upgrades.Get(UpgradeId.automatedSorting), breakroom = s.upgrades.Get(UpgradeId.breakroom);
            int detail = GraphicsQuality.WorldKey;
            bool same = keyText != null && L.signature == keySignature && sorting == keySorting && breakroom == keyBreakroom && detail == keyDetail;
            int i = 0;
            if (same)
                foreach (var d in s.docks.ValuesInPlace)
                {
                    if (i >= keyDocks.Count || keyDocks[i].id != d.id || keyDocks[i].conveyor != (d.conveyor == DockConveyor.fitted) || keyDocks[i].outbound != (d.mode == DockMode.outbound))
                    {
                        same = false;
                        break;
                    }
                    i++;
                }
            if (same && i == keyDocks.Count) return keyText;
            keySignature = L.signature;
            keySorting = sorting;
            keyBreakroom = breakroom;
            keyDetail = detail;
            keyDocks.Clear();
            foreach (var d in s.docks.ValuesInPlace) keyDocks.Add((d.id, d.conveyor == DockConveyor.fitted, d.mode == DockMode.outbound));
            return keyText = StaticKey(s, L);
        }

        void BuildStatic(SiteLayout L)
        {
            var root = staticRoot;
            var b = L.building;
            var site = L.site;
            // the land, the yard and the public road
            // the dock apron in front of the doors
            // storage: rack decks at their beam heights, uprights at each rack slot's corners
            // (the staging, sort, repack and holding positions are painted on the floor as the original paints them:
            // WorldFloorPaint, in place of the filled squares the first port stood in for them)
            // the staging stalls in the yard
        }

        Light sunLight;

        void Update()
        {
            if (sim == null) return;
            Sync((float)sim.alpha);
            // the light of the hour on the site clock (render/daylight.ts)
            if (sunLight == null)
                foreach (var l in FindObjectsByType<Light>())
                    if (l.type == LightType.Directional) { sunLight = l; break; }
            var cam = Camera.main;
            var rig = cam != null ? cam.GetComponent<CameraRig>() : null;
            float camDistance = rig != null ? rig.distance : 85;
            // the weather round the look-at point (nothing falls while the game is paused; the sky goes on)
            var runner = GetComponent<GameRunner>();
            long t = BenchSections.Start();
            UpdateWeather(sim.state, GetLayout(sim.state).building, Time.unscaledDeltaTime, runner == null || runner.WeatherOn, runner != null && runner.speed == 0,
                rig != null ? rig.target : Vector3.zero, 85f / Mathf.Max(1, camDistance), camDistance);
            BenchSections.Lap(BenchSections.WEATHER, ref t);
            // with Day and night off the early afternoon light stays (the original's FIXED_HOUR)
            var light = Daylight.At(GameSettings.DayNight ? (float)Format.HourOf(sim.state.time) : 13.5f);
            Daylight.WithWeather(ref light, look, camDistance, out float fogNear, out float fogFar);
            Daylight.Apply(light, sunLight, cam, fogNear, fogFar);
            BenchSections.Lap(BenchSections.LIGHT, ref t);
            // the hall's rooflights and lamps for the hour (WorldHallLight)
            UpdateHallLight(light);
            BenchSections.Lap(BenchSections.HALL_LIGHT, ref t);
            // the clouds' shadows drifting over the site (still while the game is paused or Reduced motion is on)
            bool still = (runner != null && runner.speed == 0) || GameSettings.Calm;
            CloudShadows.Apply(look, light, still ? 0 : Time.unscaledDeltaTime);
            SetNight(light.night);
            BenchSections.Lap(BenchSections.CLOUDS, ref t);
            // the lamps' halos in rain, fog and snow after dark (WorldHalos)
            UpdateHalos(cam);
            BenchSections.Lap(BenchSections.HALOS, ref t);
            // the night's bloom (PostStack); the shadows are fitted to the camera after it moves (CameraRig.LateUpdate)
            PostStack.Night = light.night;
            // the surface detail's textures drawn again if the GPU lost them
            SurfaceTextures.Tick();
            // how much sky each point sees, measured again every couple of seconds for the stock (WorldSkyOcclusion)
            UpdateSkyOcclusion(GetLayout(sim.state));
            BenchSections.Lap(BenchSections.SKY_OCC, ref t);
            // the shade under everything that moves and the lamps' light on the ground (WorldSiteField)
            UpdateSiteField(GetLayout(sim.state), light.night);
            BenchSections.Lap(BenchSections.SITE_FIELD, ref t);
            // the wind in the trees, and the exhaust, spray and steam (graphics round 7: WorldWind, WorldEffects)
            UpdateGraphics7(cam, light, runner != null && runner.speed == 0);
            BenchSections.Lap(BenchSections.GRAPHICS7, ref t);
            // the leaves' switch, the rain and snow on the GPU (graphics round 8: WorldGraphics8)
            UpdateGraphics8(cam, light, runner != null && runner.speed == 0, camDistance);
            BenchSections.Lap(BenchSections.GRAPHICS8, ref t);
        }

        /// <summary>Put every moving thing where the simulation has it, `alpha` of the way from the last tick to this one.</summary>
        public void Sync(float alpha)
        {
            var s = sim.state;
            var L = GetLayout(s);
            // (each step timed for the bench's -wareflowBenchSections: BenchSections; nothing when not asked for)
            long t = BenchSections.Start();
            if (StaticKeyNow(s, L) != builtFor) Rebuild();
            BenchSections.Lap(BenchSections.REBUILD, ref t);
            SyncVehicles(s, alpha);
            BenchSections.Lap(BenchSections.VEHICLES, ref t);
            SyncPalletModels(s, L, alpha);
            BenchSections.Lap(BenchSections.PALLETS, ref t);
            SyncPeopleModels(s, alpha);
            BenchSections.Lap(BenchSections.PEOPLE, ref t);
            // the world's own life: drivers on foot at the doors (WorldDrivers), birds (WorldBirds)
            SyncLife(s, L);
            BenchSections.Lap(BenchSections.LIFE, ref t);
            // the flags, the smoker, the road's traffic and the people in the street (world pass)
            SyncWorld4(s, L);
            BenchSections.Lap(BenchSections.WORLD4, ref t);
            // the hall's bay lights and clock, the staff's cars coming and going (world pass 5)
            SyncWorld5(s, L, alpha);
            BenchSections.Lap(BenchSections.WORLD5, ref t);
            // the trees through the year, snow heaps in winter (real-world pass 7)
            SyncReal7(s, L);
            BenchSections.Lap(BenchSections.REAL7, ref t);
            // drivers at the wheel, the air lines between tractor and trailer (real-world pass 8)
            SyncReal8(s, L);
            BenchSections.Lap(BenchSections.REAL8, ref t);
            // the briefing board and the office's visitors (office round 8: WorldOffice8)
            SyncOffice8(s, L, alpha);
            BenchSections.Lap(BenchSections.OFFICE8, ref t);
            UpdateShell(s, Time.unscaledDeltaTime, Camera.main != null ? Camera.main.transform.forward : Vector3.forward, wantInterior);
            BenchSections.Lap(BenchSections.SHELL, ref t);
            PoseDockGear(s, alpha);
            BenchSections.Lap(BenchSections.DOCK_GEAR, ref t);
            UpdateWear();
            BenchSections.Lap(BenchSections.WEAR, ref t);
            SyncConveyors(s, L, alpha, Time.unscaledDeltaTime);
            BenchSections.Lap(BenchSections.CONVEYORS, ref t);
            SyncHub(s, L, alpha);
            BenchSections.Lap(BenchSections.HUB, ref t);
            SyncSiteBuildings(s, L);
            BenchSections.Lap(BenchSections.SITE_BUILDINGS, ref t);
            SyncCars(s);
            BenchSections.Lap(BenchSections.CARS, ref t);
            UpdateOffice(s, Time.unscaledDeltaTime, Camera.main != null ? Camera.main.transform.forward : Vector3.forward);
            BenchSections.Lap(BenchSections.OFFICE, ref t);
            SyncMarkers(s, L, alpha, RoofOff);
            BenchSections.Lap(BenchSections.MARKERS, ref t);
            // the traffic heat map on the floor, with the roof lifted (WorldHeatmap)
            SyncHeatmap(s, RoofOff);
            BenchSections.Lap(BenchSections.HEATMAP, ref t);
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
    }
}
