using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim.Layout;

namespace WareFlow.Game
{
    /// <summary>
    /// What lights up after dark (the original `render/nightLights.ts`), all driven by one number, `night` (0 by day, 1 at
    /// night, from Daylight), so nothing here costs a real light: pools of lamplight on the ground under the yard's lamps,
    /// at the docks and under the high-bay lamps inside, and headlight beams ahead of moving vehicles (light added in a
    /// screen blend, skipped entirely by day); lit windows, screens and lamp heads glowing warm (GlowMaterial); every
    /// part built to glow (GeoBuilder's glow: truck lamps, sign faces, reflective bands) shining in its own colour; and
    /// the warehouse lit from within, so whatever stands inside the building gets extra light and the cutaway reads at
    /// night (VertexLit's indoor light, a test of the world position against the building's box).
    ///
    /// On Ultra and High the lamps are real lights as well (GraphicsQuality.Preset.lamps): a spot light under each yard
    /// lamp and dock floodlight (and on Ultra each high-bay lamp in the hall), shadowless, through URP's Forward+ light
    /// loop, so a lorry, a forklift or a person walking under a lamp is lit by it, the light falls off over its pool,
    /// walls take it, and wet ground and puddles shine with it. Those pools are then the lights' own (their decals are
    /// not drawn); Balanced and Low keep the decals alone, which cost next to nothing.
    ///
    /// The glow goes on after VertexLit's tone map, so after dark lit windows and lamps pass 1.0 and the bloom (PostStack,
    /// threshold about 1.1) catches them and nothing else: the shader globals _WfGlow (the parts' glow, 0 by day, 2.5 at
    /// night) and _WfNight (0..1, which also fades in Overlay's _HdrBoost on lamp heads) are set here.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>A pool of lamplight: centre on the plan, radius (m), height.</summary>
        public struct PoolSpot
        {
            public float x, z, r, y;
            public PoolSpot(float x, float z, float r, float y = 0.06f)
            {
                this.x = x; this.z = z; this.r = r; this.y = y;
            }
        }

        static Material poolMat, beamMat;
        static Mesh beamForklift, beamTractor;
        static readonly List<MeshRenderer> poolRenderers = new List<MeshRenderer>();
        /// <summary>The lamps' real lights (Ultra and High), and each one's strength at full night.</summary>
        static readonly List<(Light light, float full)> lampLights = new List<(Light, float)>();
        /// <summary>The ground's light at the middle of a lamp's pool at full night (in the units of the sun's light: about a clear noon's, as under a real yard lamp at the eye's night exposure).</summary>
        const float LAMP_LIGHT = 1.15f;
        static readonly Color LAMP_COLOUR = Palette.Hex("#ffc98e");
        /// <summary>The hall's LED high-bays' neutral white (NIGHT_INDOOR's, as a light's colour).</summary>
        static readonly Color LED_COLOUR = Palette.Hex("#fff4e2");
        float night;

        /// <summary>
        /// Light added to what is under it, as strong as the night is (plain adding, as the original drew it). A screen
        /// blend was tried, to keep bright floors under the bloom's threshold, but it all but erased the warm pools on
        /// the warehouse's pale floor, which carry the night inside; where a pool takes the floor past white, the bloom
        /// gives it a soft glow, which suits a lamp.
        /// </summary>
        static Material Additive(string hex, string name)
        {
            var m = Overlay(hex, 0, 3);
            m.name = name;
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            m.SetFloat("_Additive", 1);
            return m;
        }

        static Material PoolMaterial() => poolMat != null ? poolMat : poolMat = Additive("#ffc27a", "WareFlow lamplight");

        static Material BeamMaterial() => beamMat != null ? beamMat : beamMat = Additive("#fff0d0", "WareFlow headlights");

        /// <summary>
        /// Pools of lamplight on the ground, merged into one mesh: discs whose light falls off from the middle (the
        /// original's glow texture: full, half at a third of the way out, a sixth at two thirds, none at the rim).
        /// </summary>
        Transform LightPools(Transform parent, IEnumerable<PoolSpot> spots, string name = "Lamplight", float lampHeight = 0, bool indoor = false)
        {
            // the outdoor lamps' halos and shafts in rain, fog and snow (WorldHalos), whatever draws their pools
            if (lampHeight > 0 && !indoor) Halos(parent, spots, name, lampHeight);
            // real lights in place of the decals, where the Graphics setting draws them (lamps 2: all; 1: outdoors only)
            int lamps = GraphicsQuality.Lamps;
            if (lampHeight > 0 && (lamps >= 2 || (lamps == 1 && !indoor))) return LampLights(parent, spots, name, lampHeight, indoor);
            // without real lights, the site's light and shade field lights the ground for them (WorldSiteField): the
            // hall's lamps through its lamp field, day and night alike; the yard's lamps through the light each would
            // throw, so their pools light what lies under them instead of adding a glow over it. A pool the field does
            // not wholly cover (a street lamp out on the road) keeps its decal.
            if (lampHeight > 0 && SiteFieldOn)
            {
                if (indoor) return null;
                List<PoolSpot> rest = null;
                foreach (var p in spots)
                {
                    if (FieldCovers(p)) fieldLamps.Add((p, lampHeight));
                    else (rest ??= new List<PoolSpot>()).Add(p);
                }
                if (rest == null) return null;
                spots = rest;
            }
            const int SEG = 24;
            float[] radii = { 0, 0.35f, 0.7f, 1 };
            float[] alphas = { 1, 0.55f, 0.16f, 0 };
            var v = new List<Vector3>();
            var c = new List<Color>();
            var tris = new List<int>();
            foreach (var p in spots)
            {
                int o = v.Count;
                var at = W(p.x, p.y, p.z);
                v.Add(at);
                c.Add(Color.white);
                for (int r = 1; r < radii.Length; r++)
                    for (int i = 0; i < SEG; i++)
                    {
                        float a = i * Mathf.PI * 2 / SEG;
                        v.Add(at + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * (p.r * radii[r]));
                        c.Add(new Color(1, 1, 1, alphas[r]));
                    }
                for (int i = 0; i < SEG; i++) tris.AddRange(new[] { o, o + 1 + (i + 1) % SEG, o + 1 + i });
                for (int r = 1; r + 1 < radii.Length; r++)
                    for (int i = 0; i < SEG; i++)
                    {
                        int a = o + 1 + (r - 1) * SEG + i, b = o + 1 + (r - 1) * SEG + (i + 1) % SEG;
                        int d = o + 1 + r * SEG + i, e = o + 1 + r * SEG + (i + 1) % SEG;
                        tris.AddRange(new[] { a, b, d, b, e, d });
                    }
            }
            if (v.Count == 0) return null;
            var mesh = new Mesh { name = name, indexFormat = v.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            mesh.SetVertices(v);
            mesh.SetColors(c);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            var t = OwnedMesh.Own(Child(parent, name, mesh, PoolMaterial()), mesh);
            var mr = t.GetComponent<MeshRenderer>();
            poolRenderers.Add(mr);
            mr.enabled = night > 0.01f;
            return t;
        }

        /// <summary>
        /// Spot lights so high over each pool, pointing down, their cones reaching a little past the pool's edge and their
        /// strength set so the middle of the pool gets LAMP_LIGHT; off by day, faded in with the night (SetNight). The
        /// yard's lamps in their warm white; the hall's high-bays (`indoor`, Ultra) in the LEDs' neutral white, as the
        /// hall's own lamp light is (WorldHallLight), not the yard lamps' warm one.
        /// </summary>
        Transform LampLights(Transform parent, IEnumerable<PoolSpot> spots, string name, float height, bool indoor = false)
        {
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            foreach (var p in spots)
            {
                var go = new GameObject("Lamp");
                go.transform.SetParent(root, false);
                go.transform.localPosition = W(p.x, p.y + height, p.z);
                go.transform.localRotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
                var l = go.AddComponent<Light>();
                l.type = LightType.Spot;
                float reach = p.r * 1.25f;
                l.spotAngle = Mathf.Clamp(2 * Mathf.Atan(reach / height) * Mathf.Rad2Deg, 20, 150);
                l.innerSpotAngle = l.spotAngle * 0.4f;
                // (the range only as far as the cone reaches, so each light covers as few of Forward+'s clusters as it can)
                l.range = Mathf.Sqrt(height * height + reach * reach) * 1.12f;
                l.color = indoor ? LED_COLOUR : LAMP_COLOUR;
                l.shadows = LightShadows.None;
                l.renderMode = LightRenderMode.ForcePixel;
                // the light at the pool's middle is intensity / height squared (URP's inverse square)
                float full = LAMP_LIGHT * height * height;
                l.intensity = full * night;
                l.enabled = night > 0.01f;
                lampLights.Add((l, full));
            }
            return root;
        }

        /// <summary>
        /// A headlight beam on the ground `len` long and `width` wide from local x = `x0` along +x (the way the vehicles
        /// are modelled): narrow at the lamps and widening, bright near and fading out (the original's beam texture).
        /// </summary>
        static Mesh BeamMesh(float x0, float len, float width, float y)
        {
            float[] us = { 0, 0.45f, 1 };
            float[] alphas = { 0.9f, 0.45f, 0 };
            var v = new List<Vector3>();
            var c = new List<Color>();
            var tris = new List<int>();
            // (four across, the outer two dark: the beam's sides fade softly, graphics round 8, where they were cut hard,
            // which showed most in fog)
            float[] across = { -1, -0.55f, 0.55f, 1 };
            float[] edge = { 0, 1, 1, 0 };
            for (int i = 0; i < us.Length; i++)
            {
                float half = width / 2 * Mathf.Lerp(0.28f, 0.94f, us[i]) * 1.12f;
                float x = x0 + 0.02f * len + us[i] * 0.95f * len;
                for (int j = 0; j < across.Length; j++)
                {
                    v.Add(new Vector3(x, y, across[j] * half));
                    c.Add(new Color(1, 1, 1, alphas[i] * edge[j]));
                }
                if (i > 0)
                {
                    int q = i * 4, p = q - 4;
                    for (int j = 0; j < 3; j++) tris.AddRange(new[] { p + j, q + j, p + j + 1, p + j + 1, q + j, q + j + 1 });
                }
            }
            var m = new Mesh { name = "Headlight beam" };
            m.SetVertices(v);
            m.SetColors(c);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        static Transform Beam(Transform parent, Mesh mesh)
        {
            var t = Child(parent, "Headlights", mesh, BeamMaterial());
            t.gameObject.SetActive(false);
            // and their light in the air in rain, fog and snow (graphics round 8: WorldAirBeams)
            AirBeam(t, mesh);
            return t;
        }

        static readonly Dictionary<Sim.TruckKind, Mesh> truckBeams = new Dictionary<Sim.TruckKind, Mesh>();

        static Mesh TruckBeam(Sim.TruckKind kind)
        {
            if (!truckBeams.TryGetValue(kind, out var m)) truckBeams[kind] = m = BeamMesh((float)Sim.Config.Vehicles.TRUCK_SPECS[kind].frontOverhang + 0.2f, 10, 3.6f, 0.07f);
            return m;
        }

        static Mesh ForkliftBeam() => beamForklift != null ? beamForklift : beamForklift = BeamMesh(0.75f, 4.0f, 2.2f, 0.04f);

        static Mesh TractorBeam() => beamTractor != null ? beamTractor : beamTractor = BeamMesh((float)Sim.Systems.YardSystem.TRACTOR.frontOverhang + 0.1f, 7, 3, 0.07f);

        /// <summary>Whether the night's beams show at all (skipped entirely by day).</summary>
        bool BeamsOn => night > 0.01f;

        /// <summary>The building whose inside the indoor light fills (the classic one or the hub's longer one).</summary>
        static void SetIndoorBuilding(BuildingBox b)
        {
            // in Unity's frame: plan z is -z, so the box's z runs from -z1 to -z0
            Shader.SetGlobalVector("_WfIndoorBox", new Vector4((float)b.x0 + 0.05f, (float)-b.z1 + 0.05f, (float)b.x1 - 0.05f, (float)-b.z0 - 0.05f));
            Shader.SetGlobalFloat("_WfIndoorTop", (float)b.height - 0.45f);
            // the weather stays out up to just over the walls (the inner walls' tops are dry; the roof, above, is not)
            Shader.SetGlobalFloat("_WfWeatherTop", (float)b.height + 0.05f);
            // and out of the office block, whose carpet, desks and screens the cutaway opens to view (its roof, above
            // _WfDryTop, takes the weather)
            var o = (x0: (float)OfficeDesks.OFFICE_BLOCK.x0, z0: (float)OfficeDesks.OFFICE_BLOCK.z0, x1: (float)OfficeDesks.OFFICE_BLOCK.x1, z1: (float)OfficeDesks.OFFICE_BLOCK.z1);
            // (0.2 m in: inside the 0.25 m walls, so their inner faces and the carpet's edge are dry and their outer faces are not)
            Shader.SetGlobalVector("_WfDryBox", new Vector4(o.x0 + 0.2f, -o.z1 + 0.2f, o.x1 - 0.2f, -o.z0 - 0.2f));
            Shader.SetGlobalFloat("_WfDryTop", (float)OfficeDesks.OFFICE_BLOCK.height - 0.3f);
        }

        /// <summary>
        /// The parts' own glow at full night (_WfGlow): a lamp's colour times this (and its glow strength) is added after
        /// the tone map, so a red tail light reaches about 1.9 and blooms.
        /// </summary>
        const float NIGHT_PART_GLOW = 2.5f;
        /// <summary>
        /// GlowMaterial's glow at full night, after the tone map: lit windows and screens at about 1.5 to 2 in their warm
        /// colour (the original's 1.1 went in before the tone map, which held them under 1.0). By day it is 0, as before.
        /// </summary>
        const float NIGHT_WINDOW_GLOW = 1.5f;
        /// <summary>
        /// The pools' and the beams' opacity at full night (the original's).
        /// </summary>
        const float NIGHT_POOL_ALPHA = 0.6f, NIGHT_BEAM_ALPHA = 0.5f;

        static readonly Color NIGHT_WINDOW = Palette.Hex("#ffd79a"), NIGHT_POOL = Palette.Hex("#ffc27a"), NIGHT_BEAM = Palette.Hex("#fff0d0");
        /// <summary>The light inside the warehouse: the high-bay LEDs' neutral white, a touch warm (linear, handed over as it is).</summary>
        static readonly Color NIGHT_INDOOR = Palette.Hex("#fff4e2").linear;
        static readonly int ID_WF_NIGHT = Shader.PropertyToID("_WfNight"), ID_WF_GLOW = Shader.PropertyToID("_WfGlow"), ID_WF_INDOOR = Shader.PropertyToID("_WfIndoor");
        static readonly int ID_NIGHT_BASE = Shader.PropertyToID("_BaseColor"), ID_NIGHT_GLOW_COLOUR = Shader.PropertyToID("_GlowColor"), ID_NIGHT_EMISSION = Shader.PropertyToID("_Emission");

        /// <summary>Turn the night lighting up or down; once a frame.</summary>
        void SetNight(float value)
        {
            night = Mathf.Clamp01(value);
            Shader.SetGlobalFloat(ID_WF_NIGHT, night);
            Shader.SetGlobalFloat(ID_WF_GLOW, night * NIGHT_PART_GLOW);
            if (glowMat != null)
            {
                glowMat.SetColor(ID_NIGHT_GLOW_COLOUR, NIGHT_WINDOW);
                glowMat.SetFloat(ID_NIGHT_EMISSION, night * NIGHT_WINDOW_GLOW);
            }
            if (poolMat != null) poolMat.SetColor(ID_NIGHT_BASE, WithAlpha(NIGHT_POOL, night * NIGHT_POOL_ALPHA));
            if (beamMat != null) beamMat.SetColor(ID_NIGHT_BASE, WithAlpha(NIGHT_BEAM, night * NIGHT_BEAM_ALPHA));
            bool on = night > 0.01f;
            poolRenderers.RemoveAll(r => r == null);
            foreach (var r in poolRenderers) if (r.enabled != on) r.enabled = on;
            lampLights.RemoveAll(l => l.light == null);
            foreach (var (l, full) in lampLights)
            {
                if (l.enabled != on) l.enabled = on;
                if (on) l.intensity = full * night;
            }
            // the high-bay lamps' light inside the warehouse: on day and night, as in a working warehouse (WorldHallLight)
            var indoor = HallLed;
            Shader.SetGlobalVector(ID_WF_INDOOR, new Vector4(indoor.r, indoor.g, indoor.b, 0));
        }

        /// <summary>
        /// The high-bay lamps' light on the hall's floor (linear, in the units of the sun's light), the same day and night:
        /// a warehouse's lamps burn all day (the 2.4.0 hall had them only after dark, and the open sky by day). About the
        /// light of an overcast day outside, as the eye adapted to the inside sees a hall lit to some 300 lux.
        /// </summary>
        static Color HallLed => NIGHT_INDOOR * HALL_LED_LEVEL;

        /// <summary>The lamps' light on the hall's floor, as a share of white light (a little over the 2.4.0 night's 0.62).</summary>
        const float HALL_LED_LEVEL = 0.72f;

        static Color WithAlpha(Color c, float a)
        {
            c.a = a;
            return c;
        }

        static Color WithAlpha(string hex, float a) => WithAlpha(Palette.Hex(hex), a);
    }
}
