using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The wear on the floor and in the yard, the same on every visit to a site (seeded by place, never by the game):
    /// inside, slow changes of tone over the slab, grime with tyre scrub where forklifts turn (each lane mouth on the
    /// cross aisle, each charger) and the worn lane inside each dock door (the original's `floorDetail` in
    /// `render/layers/warehouse.ts`); outside, the wheel paths down each lane, patches of newer asphalt and standing water
    /// in the low spots after rain (`render/yardWear.ts`). Decals flat on the ground under the paint, never writing depth.
    /// </summary>
    public sealed partial class WorldView
    {
        struct Quad
        {
            public float x, z, w, d, rot;
            public Quad(float x, float z, float w, float d, float rot)
            {
                this.x = x; this.z = z; this.w = w; this.d = d; this.rot = rot;
            }
        }

        /// <summary>The heights the yard's decals lie at: over the paving and the yard lanes, under the paint.</summary>
        const float WEAR_PATH = 0.024f, WEAR_PATCH = 0.025f, WEAR_WATER = 0.027f;

        static readonly Dictionary<Texture2D, Material> decalMats = new Dictionary<Texture2D, Material>();
        static Material puddleMat;
        const float PUDDLE_OPACITY = 0.72f;

        /// <summary>A decal's material: the texture's colour and coverage over what is under it, unlit, after the opaque world.</summary>
        static Material DecalMaterial(Texture2D tex, string hex = "#ffffff", int order = 0)
        {
            var m = new Material(Overlay(hex, 1, 0)) { name = $"WareFlow decal {tex.name}" };
            m.SetTexture("_MainTex", tex);
            m.SetFloat("_TexColor", 1);
            m.renderQueue = 2980 + order;
            return m;
        }

        static Material Decal(Texture2D tex)
        {
            if (decalMats.TryGetValue(tex, out var m) && m != null) return m;
            return decalMats[tex] = DecalMaterial(tex);
        }

        /// <summary>
        /// Quads lying flat at height `y` (each `w` across x and `d` along z on the plan, turned by `rot` about y), with uvs
        /// over each whole quad: one mesh, so all of a kind draw at once.
        /// </summary>
        static Mesh DecalQuads(List<Quad> spots, float y, string name)
        {
            var pos = new List<Vector3>(spots.Count * 4);
            var uv = new List<Vector2>(spots.Count * 4);
            var tris = new List<int>(spots.Count * 6);
            // the corners (along x, along z, u, v), as the original lays them
            var corners = new[] { (-0.5f, -0.5f, 0f, 1f), (0.5f, -0.5f, 1f, 1f), (0.5f, 0.5f, 1f, 0f), (-0.5f, 0.5f, 0f, 0f) };
            foreach (var q in spots)
            {
                float c = Mathf.Cos(q.rot), s = Mathf.Sin(q.rot);
                int o = pos.Count;
                foreach (var (a, b, u, v) in corners)
                {
                    float lx = a * q.w, lz = -b * q.d;
                    pos.Add(new Vector3(q.x + c * lx + s * lz, y, -(q.z - s * lx + c * lz)));
                    uv.Add(new Vector2(u, v));
                }
                tris.AddRange(new[] { o, o + 1, o + 2, o, o + 2, o + 3 });
            }
            var mesh = new Mesh { name = name };
            if (pos.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(pos);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>The wear decals drawn only with the ground texture (the Graphics setting's Low leaves them off, as the original).</summary>
        readonly List<Renderer> detailDecals = new List<Renderer>();

        Transform DecalChild(Transform parent, string name, List<Quad> spots, float y, Material mat, bool detail = true)
        {
            var t = OwnedChild(parent, name, DecalQuads(spots, y, name), mat);
            var mr = t.GetComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            if (detail)
            {
                detailDecals.Add(mr);
                mr.enabled = GraphicsQuality.Of(GameSettings.Graphics).groundTexture;
            }
            return t;
        }

        bool graphicsHooked;
        /// <summary>The Graphics settings' listener, taken off again when the view goes (with domain reload off, the static event outlives the play session).</summary>
        System.Action<string> graphicsChanged;

        /// <summary>The Graphics settings: the render pipeline's (a player build), and the ground's texture and wear here.</summary>
        void ApplyGraphics()
        {
            if (!graphicsHooked)
            {
                graphicsHooked = true;
                graphicsChanged = key =>
                {
                    if (this == null) return;
                    if (key != "graphics" && key != "upscaler" && key != "renderScale" && key != "sharpness") return;
                    GraphicsQuality.Apply();
                    ApplyGroundDetail();
                };
                GameSettings.Changed += graphicsChanged;
                GraphicsQuality.Apply();
            }
            ApplyGroundDetail();
        }

        void OnDestroy()
        {
            GameSettings.Changed -= graphicsChanged;
            // the sky's occlusion textures (WorldSkyOcclusion), the hall's light (WorldHallLight) and the site's light and
            // shade field (WorldSiteField)
            ReleaseSkyOcclusion();
            ReleaseHallLight();
            ReleaseSiteField();
        }

        void ApplyGroundDetail()
        {
            var p = GraphicsQuality.Of(GameSettings.Graphics);
            GroundMaterial().SetFloat("_GroundTile", p.groundTexture ? 16 : 0);
            PavingMaterial().SetFloat("_GroundTile", p.groundTexture ? 10 : 0);
            FloorMaterial().SetFloat("_GroundTile", p.groundTexture ? 14 : 0);
            WearTextures.Concrete().anisoLevel = p.anisotropy;
            WearTextures.GroundGrain().anisoLevel = p.anisotropy;
            detailDecals.RemoveAll(r => r == null);
            foreach (var r in detailDecals) r.enabled = p.groundTexture;
        }

        /// <summary>The floor's tone, its wear where forklifts turn, and the worn lanes inside the dock doors.</summary>
        void BuildFloorWear(SiteLayout L)
        {
            float x0 = (float)L.building.x0, x1 = (float)L.building.x1, z0 = (float)L.building.z0, z1 = (float)L.building.z1;
            float fy = (float)FLOOR_Y;
            DecalChild(staticRoot, "Floor tone", new List<Quad> { new Quad((x0 + x1) / 2, (z0 + z1) / 2, x1 - x0 - 0.8f, z1 - z0 - 0.8f, 0) }, fy + 0.009f, Decal(WearTextures.FloorTone()));
            // a turn of the decal and a touch of size from where it lies, so neighbouring spots do not match
            var spots = new List<Quad>();
            void Add(float x, float z, float size)
            {
                float h = Mathf.Abs((float)(System.Math.Sin(x * 12.9898 + z * 78.233) * 43758.5453)) % 1;
                float k = 0.85f + h * 0.3f;
                spots.Add(new Quad(x, z, size * k, size * k, h * Mathf.PI * 2));
            }
            float cz = (float)INTERIOR.crossZ;
            foreach (var m in NavGraph.Mouths(L)) Add((float)m.x, cz, 3.4f);
            foreach (var c in L.chargers) Add((float)c.x, (float)c.z, 1.8f);
            if (spots.Count > 0) DecalChild(staticRoot, "Floor wear", spots, fy + 0.012f, Decal(WearTextures.FloorWear()));
            // inside each door, where forklifts drive straight into the trailers and back (behind the leveller's pit:
            // the deck moves under them), the door at the top of the texture
            if (L.docks.Count == 0) return;
            const float PIT_L = 2.035f;
            var tracks = new List<Quad>();
            foreach (var d in L.docks)
            {
                bool north = d.side == DockSide.north;
                tracks.Add(new Quad((float)d.x, (float)d.wallZ - (north ? -1 : 1) * (PIT_L + 1.65f), 1.9f, 3.2f, north ? Mathf.PI : 0));
            }
            DecalChild(staticRoot, "Floor door tracks", tracks, fy + 0.012f, Decal(WearTextures.DoorTracks()));
        }

        /// <summary>A small seeded generator (the site's own wear, the same on every visit): the original's, 32-bit.</summary>
        static System.Func<float> SeededWear(uint seed)
        {
            uint s = seed == 0 ? 1 : seed;
            return () =>
            {
                s = unchecked(s * 1664525u + 1013904223u);
                return (float)(s / 4294967296.0);
            };
        }

        static uint HashWear(string text)
        {
            uint h = 2166136261;
            foreach (char ch in text) h = unchecked((h ^ ch) * 16777619u);
            return h;
        }

        /// <summary>Strips `w` wide along a straight run from a to b, cut into pieces of about `piece` metres (the texture fades at their ends).</summary>
        static void Strip(List<Quad> into, float ax, float az, float bx, float bz, float w, float piece, System.Func<float> r)
        {
            float len = Mathf.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            int n = Mathf.Max(1, Mathf.RoundToInt(len / piece));
            float rot = -Mathf.Atan2(bz - az, bx - ax) + Mathf.PI / 2;
            for (int i = 0; i < n; i++)
            {
                float t = (i + 0.5f) / n;
                // pieces overlap a little, so their faded ends join up into one track
                into.Add(new Quad(ax + (bx - ax) * t, az + (bz - az) * t, w * (0.9f + r() * 0.2f), len / n * 1.25f, rot));
            }
        }

        /// <summary>The wear and water of a site's yard; `hub` adds the parcel hub's north yard.</summary>
        void BuildYardWear(string siteId, bool hub)
        {
            var r = SeededWear(HashWear($"yard:{siteId}"));
            // wheel paths: each lane's two tracks, a lorry's track apart, either side of its middle
            var paths = new List<Quad>();
            const float track = 0.95f;
            void Along(double lane, double x0, double x1)
            {
                foreach (int s in new[] { -1, 1 }) Strip(paths, (float)x0, (float)lane + s * track, (float)x1, (float)lane + s * track, 0.5f, 9, r);
            }
            void Down(double lane, double z0, double z1)
            {
                foreach (int s in new[] { -1, 1 }) Strip(paths, (float)lane + s * track, (float)z0, (float)lane + s * track, (float)z1, 0.5f, 9, r);
            }
            Along(LANES.dock.west, LANES.dock.x0, LANES.dock.x1);
            Along(LANES.dock.east, LANES.dock.x0, LANES.dock.x1);
            Along(LANES.aisle.west, LANES.aisle.x0, LANES.aisle.x1);
            Along(LANES.aisle.east, LANES.aisle.x0, LANES.aisle.x1);
            Down(LANES.spine.north, LANES.dock.z, SITE.z1 + 2);
            Down(LANES.spine.south, LANES.dock.z, SITE.z1 + 2);
            Down(LANES.connector.north, LANES.dock.z, LANES.aisle.z);
            Down(LANES.connector.south, LANES.dock.z, LANES.aisle.z);
            if (hub)
            {
                var nl = HUB.northLane;
                Along(nl.east, nl.x0, nl.x1);
                Along(nl.west, nl.x0, nl.x1);
                Down(LANES.connector.north, nl.z, LANES.dock.z);
                Down(LANES.connector.south, nl.z, LANES.dock.z);
            }
            Along(LANES.road.west, LANES.road.x0, LANES.road.x1);
            Along(LANES.road.east, LANES.road.x0, LANES.road.x1);
            DecalChild(staticRoot, "Wheel paths", paths, WEAR_PATH, Decal(WearTextures.WheelPath()));
            // newer asphalt let into the lanes here and there
            var patches = new List<Quad>();
            for (int k = 0; k < 7; k++)
            {
                var lane = k % 2 == 0 ? LANES.dock : LANES.aisle;
                float x = (float)lane.x0 + 6 + r() * (float)(lane.x1 - lane.x0 - 12);
                float z = (float)lane.z + (r() - 0.5f) * (float)lane.half * 1.2f;
                bool big = r() < 0.4f;
                float w = big ? 3.4f + r() * 1.6f : 1.4f + r() * 1.2f;
                float d = big ? 1.8f + r() * 1.2f : 1.2f + r() * 0.8f;
                patches.Add(new Quad(x, z, w, d, r() < 0.5f ? 0 : Mathf.PI / 2));
            }
            DecalChild(staticRoot, "Asphalt patches", patches, WEAR_PATCH, Decal(WearTextures.Patch()));
            // standing water in the low spots: in front of the dock doors (where the apron falls to its drain), along
            // the lanes' kerbs, and in front of the truck stalls
            var water = new List<Quad>();
            void Pool(float x, float z, float size)
            {
                float w = size * (0.8f + r() * 0.5f), d = size * (0.8f + r() * 0.5f);
                water.Add(new Quad(x, z, w, d, r() * Mathf.PI * 2));
            }
            foreach (double dx in DOCK_XS)
            {
                float side = r() < 0.5f ? -1 : 1;
                float px = (float)dx + side * (2.6f + r() * 0.6f);
                float pz = (float)APRON.z0 + 2.5f + r() * 3;
                Pool(px, pz, 2.6f + r() * 1.8f);
                if (r() < 0.7f)
                {
                    float qx = (float)dx + (r() - 0.5f) * 2;
                    float qz = (float)APRON.z1 - 3 - r() * 4;
                    Pool(qx, qz, 2.2f + r() * 1.6f);
                }
            }
            if (hub)
            {
                foreach (double dx in NORTH_DOCK_XS)
                {
                    float side = r() < 0.5f ? -1 : 1;
                    float px = (float)dx + side * (2.6f + r() * 0.6f);
                    float pz = (float)HUB.northApronZ0 - 2.5f - r() * 3;
                    Pool(px, pz, 2.6f + r() * 1.8f);
                    if (r() < 0.7f)
                    {
                        float qx = (float)dx + (r() - 0.5f) * 2;
                        float qz = (float)HUB.northApronZ1 + 3 + r() * 4;
                        Pool(qx, qz, 2.2f + r() * 1.6f);
                    }
                }
            }
            for (int k = 0; k < 8; k++)
            {
                var lane = k % 2 == 1 ? LANES.aisle : LANES.dock;
                float px = (float)lane.x0 + 4 + r() * (float)(lane.x1 - lane.x0 - 8);
                float pz = (float)lane.z + (r() < 0.5f ? -1 : 1) * ((float)lane.half - 1.1f);
                Pool(px, pz, 3 + r() * 2.5f);
            }
            foreach (double x in STALL_XS)
                if (r() < 0.6f)
                {
                    float px = (float)x + (r() - 0.5f) * 2.5f;
                    Pool(px, (float)STALL_Z.north - 1.6f, 2.4f + r() * 1.6f);
                }
            if (puddleMat == null)
            {
                puddleMat = DecalMaterial(WearTextures.Puddle(), "#9eaab6", 1);
                // standing water takes the hour's sky (Overlay)
                puddleMat.SetFloat("_SkyTint", 1);
            }
            puddleWater = DecalChild(staticRoot, "Standing water", water, WEAR_WATER, puddleMat, false).gameObject;
            puddleWater.SetActive(false);
        }

        GameObject puddleWater;

        /// <summary>Standing water shows as strongly as the yard is wet, none while it is dry or under snow; darker after dark.</summary>
        void UpdateWear()
        {
            if (puddleWater == null || puddleMat == null) return;
            float show = Mathf.Max(0, groundWet) * (1 - Mathf.Max(0, groundSnow));
            bool on = show > 0.02f;
            if (puddleWater.activeSelf != on) puddleWater.SetActive(on);
            if (!on) return;
            var c = Palette.Hex("#9eaab6") * (1 - 0.7f * night);
            // thinner while rain falls on Ultra and High, so the ground's ripples show through where water stands
            float rippling = GraphicsQuality.Detail >= 2 ? 0.4f * Mathf.Clamp01(shaderRain) : 0;
            c.a = PUDDLE_OPACITY * show * (1 - rippling);
            puddleMat.SetColor("_BaseColor", c);
        }
    }
}
