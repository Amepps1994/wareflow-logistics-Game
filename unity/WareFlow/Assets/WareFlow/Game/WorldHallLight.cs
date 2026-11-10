using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim.Layout;

namespace WareFlow.Game
{
    /// <summary>
    /// The hall lit as a building is, even with the cutaway open: a warehouse is lit from within by rows of LED high-bay
    /// lamps, day and night, and by daylight through its rooflights, never by the open sky. Before this the cutaway let
    /// the sun and the whole sky in wherever the roof had lifted, so the hall read as a yard with racks in it. Now:
    ///  - the sun reaches the inside only through the rooflights (VertexLit's WfHallSun: the line from a point towards
    ///    the sun is followed up to the roof, and the sun gets in only where it meets a rooflight; one that leaves the
    ///    building's box below the roof has met a wall), so on a sunny day bright patches the shape of the rooflights lie
    ///    slanted across the floor, the racks and the stock and move with the sun, and the rest is in the roof's shade;
    ///  - the sky's light comes in only through the rooflights, as daylight a little stronger under each than between
    ///    (the daylight field below), so a cloud passing over still tells inside;
    ///  - the high-bay lamps light the hall all day and all night in a neutral white (the light field below: brightest
    ///    under the lamps, as the inverse square and the cosine have it, fading between rows), from above, so tops are
    ///    lit most, sides less and undersides by the floor's bounce;
    ///  - glossy surfaces (the sealed floor, paint, wrap) reflect the roof's underside instead of the sky: a dark deck with
    ///    the lamps as bright points and the rooflights as pale strips, blurred as rough as each surface is (the ceiling
    ///    map below, its mips the blur), the way a power-floated floor shows the lamps overhead.
    /// The outside of the building and everything in the yard are lit as before. All of it works on every Graphics
    /// preset (Low too, which has no shadow map: the rooflights are a texture, not shadows), for a texture read or two a
    /// pixel inside the hall.
    ///
    /// Made on the CPU over the building's box whenever the static world is built:
    ///  - the ceiling map (a texture, a texel every 0.25 m, with mips): R the lamps' lenses, G the rooflights' openings;
    ///  - the hall's light field (a metre a texel): the lamps' light on the floor and the daylight through the rooflights,
    ///    each as a share of the hall's mean, halved (so 8 bits hold 0..2), which the site's light and shade field
    ///    (WorldSiteField: its B and A) carries to the shader on every preset since round 5 (before, only the finer
    ///    shading read it, from a texture of its own, and integrated graphics lit the hall evenly).
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>The high-bay lamps over the hall (InteriorLamplight): where each hangs (plan) and its height over the floor.</summary>
        readonly List<PoolSpot> hallLamps = new List<PoolSpot>();
        float hallLampHeight = 5.5f;
        /// <summary>The rooflights (BuildShell's skylights): each one's middle on the plan and its size (x across, z along).</summary>
        readonly List<Vector4> rooflights = new List<Vector4>();

        Texture2D hallCeiling;
        /// <summary>
        /// The hall's light field (a metre a texel over the building's box from x0, z0 in Unity's frame, fw by fh): the
        /// lamps' light and the daylight through the rooflights, each over the hall's mean and halved. The site's light
        /// and shade field (WorldSiteField) carries them to the shader on every preset.
        /// </summary>
        float[] hallFieldLamp, hallFieldDay;
        float hallFieldX0, hallFieldZ0;
        int hallFieldW, hallFieldH;

        /// <summary>The ceiling map's texel (m) and the light field's.</summary>
        const float HALL_CEIL_TEXEL = 0.25f, HALL_FIELD_TEXEL = 1f;
        /// <summary>The radius of a lamp's lens as the reflections see it (m): its reflector and diffuser together.</summary>
        const float HALL_LAMP_R = 0.3f;
        /// <summary>
        /// The lamps' lens radiance in the reflections, as a multiple of the lamps' light on the floor (_WfIndoor): high
        /// enough that a sealed floor shows each lamp as a soft bright blot, as a real one does.
        /// </summary>
        const float HALL_LAMP_RADIANCE = 40;
        /// <summary>
        /// The share of the sky's light that reaches the floor through the rooflights (with the hall's own bounce): rooflights
        /// over about a fifth of the roof, diffusing glass letting through about 60 %, and the eye adapted to the inside.
        /// </summary>
        const float HALL_DAYLIGHT = 0.42f;
        /// <summary>How much of a rooflight panel's light it lets through, seen from below (the sky and the sun on it).</summary>
        const float ROOFLIGHT_TRANSMIT = 0.6f;
        /// <summary>The lamps' light (the light field's lamp share) never drops below this share of the mean: the hall's own bounce.</summary>
        const float HALL_BOUNCE = 0.5f;

        static readonly int ID_HALL = Shader.PropertyToID("_WfHall"), ID_HALL_BOX = Shader.PropertyToID("_WfHallBox");
        static readonly int ID_HALL_CEIL_TEX = Shader.PropertyToID("_WfCeilTex");
        static readonly int ID_HALL_SKY = Shader.PropertyToID("_WfHallSky"), ID_HALL_CEIL = Shader.PropertyToID("_WfHallCeil");
        static readonly int ID_HALL_WALL = Shader.PropertyToID("_WfHallWall"), ID_SITE_BOX = Shader.PropertyToID("_WfSiteBox"), ID_HALL_AVG = Shader.PropertyToID("_WfHallAvg");

        /// <summary>How much of the ceiling the lamps' lenses and the rooflights cover (for the roof's mean in the reflections on Balanced and Low).</summary>
        float hallLampCover, hallRoofCover;

        /// <summary>
        /// The hall's two textures from the lamps and rooflights the static world was just built with (Rebuild, after
        /// the interior and the shell), and the globals that place them.
        /// </summary>
        void BuildHallLight(SiteLayout L)
        {
            var b = L.building;
            // in Unity's frame: the plan's z is -z, so the box runs from -z1 to -z0
            float ux0 = (float)b.x0, uz0 = (float)-b.z1;
            float sx = (float)(b.x1 - b.x0), sz = (float)(b.z1 - b.z0);
            float floorY = (float)Site.FLOOR_Y, H = (float)b.height;
            // the ceiling as the reflections meet it: half a metre under the roof, between the lamps and the rooflights
            float ceilY = H - 0.5f;

            int cw = Mathf.CeilToInt(sx / HALL_CEIL_TEXEL), ch = Mathf.CeilToInt(sz / HALL_CEIL_TEXEL);
            hallCeiling = Remake(hallCeiling, cw, ch, true, "WareFlow hall ceiling");
            var ceil = new Color32[cw * ch];
            // the lamps' lenses: soft discs
            foreach (var p in hallLamps)
            {
                float cx = p.x, cz = -p.z;
                int i0 = Mathf.FloorToInt((cx - HALL_LAMP_R - ux0) / HALL_CEIL_TEXEL) - 1, i1 = Mathf.CeilToInt((cx + HALL_LAMP_R - ux0) / HALL_CEIL_TEXEL) + 1;
                int j0 = Mathf.FloorToInt((cz - HALL_LAMP_R - uz0) / HALL_CEIL_TEXEL) - 1, j1 = Mathf.CeilToInt((cz + HALL_LAMP_R - uz0) / HALL_CEIL_TEXEL) + 1;
                for (int j = Mathf.Max(0, j0); j <= Mathf.Min(ch - 1, j1); j++)
                    for (int i = Mathf.Max(0, i0); i <= Mathf.Min(cw - 1, i1); i++)
                    {
                        float tx = ux0 + (i + 0.5f) * HALL_CEIL_TEXEL - cx, tz = uz0 + (j + 0.5f) * HALL_CEIL_TEXEL - cz;
                        float d = Mathf.Sqrt(tx * tx + tz * tz);
                        float a = Mathf.Clamp01((HALL_LAMP_R + HALL_CEIL_TEXEL * 0.5f - d) / HALL_CEIL_TEXEL);
                        int k = j * cw + i;
                        ceil[k].r = (byte)Mathf.Max(ceil[k].r, Mathf.RoundToInt(a * 255));
                    }
            }
            // the rooflights' openings (their edges anti-aliased over a texel)
            foreach (var r in rooflights)
            {
                float cx = r.x, cz = -r.y, hw = r.z / 2, hd = r.w / 2;
                int i0 = Mathf.FloorToInt((cx - hw - ux0) / HALL_CEIL_TEXEL) - 1, i1 = Mathf.CeilToInt((cx + hw - ux0) / HALL_CEIL_TEXEL) + 1;
                int j0 = Mathf.FloorToInt((cz - hd - uz0) / HALL_CEIL_TEXEL) - 1, j1 = Mathf.CeilToInt((cz + hd - uz0) / HALL_CEIL_TEXEL) + 1;
                for (int j = Mathf.Max(0, j0); j <= Mathf.Min(ch - 1, j1); j++)
                    for (int i = Mathf.Max(0, i0); i <= Mathf.Min(cw - 1, i1); i++)
                    {
                        float tx = Mathf.Abs(ux0 + (i + 0.5f) * HALL_CEIL_TEXEL - cx), tz = Mathf.Abs(uz0 + (j + 0.5f) * HALL_CEIL_TEXEL - cz);
                        float a = Mathf.Clamp01((hw + HALL_CEIL_TEXEL * 0.5f - tx) / HALL_CEIL_TEXEL) * Mathf.Clamp01((hd + HALL_CEIL_TEXEL * 0.5f - tz) / HALL_CEIL_TEXEL);
                        int k = j * cw + i;
                        ceil[k].g = (byte)Mathf.Max(ceil[k].g, Mathf.RoundToInt(a * 255));
                    }
            }
            for (int k = 0; k < ceil.Length; k++) ceil[k].a = 255;
            hallCeiling.SetPixels32(ceil);
            // its mips are the reflections' blur (box filtered: the rougher the surface, the further down it reads)
            hallCeiling.Apply(true, false);
            float roofArea = 0;
            foreach (var r in rooflights) roofArea += r.z * r.w;
            hallLampCover = hallLamps.Count * Mathf.PI * HALL_LAMP_R * HALL_LAMP_R / (sx * sz);
            hallRoofCover = roofArea / (sx * sz);

            // the light field: on the floor, the lamps' light (each a point at its height: h³/r³, the inverse square times
            // the cosine) and the daylight through the rooflights (each a diffusing panel, sampled every metre: the
            // cosines at both ends over the distance squared), each over the hall's mean
            int fw = Mathf.CeilToInt(sx / HALL_FIELD_TEXEL), fh = Mathf.CeilToInt(sz / HALL_FIELD_TEXEL);
            var lampE = new float[fw * fh];
            var dayE = new float[fw * fh];
            float h = Mathf.Max(1, hallLampHeight), h2 = h * h;
            float rh = Mathf.Max(1, H + 0.25f - floorY), rh2 = rh * rh;
            var panels = new List<Vector2>();
            foreach (var r in rooflights)
                for (float u = -r.z / 2 + 0.5f; u < r.z / 2; u += 1)
                    for (float v = -r.w / 2 + 0.5f; v < r.w / 2; v += 1)
                        panels.Add(new Vector2(r.x + u, -r.y + v));
            for (int j = 0; j < fh; j++)
                for (int i = 0; i < fw; i++)
                {
                    float x = ux0 + (i + 0.5f) * HALL_FIELD_TEXEL, z = uz0 + (j + 0.5f) * HALL_FIELD_TEXEL;
                    float e = 0;
                    foreach (var p in hallLamps)
                    {
                        float dx = p.x - x, dz = -p.z - z;
                        float q = h2 / (h2 + dx * dx + dz * dz);
                        e += q * Mathf.Sqrt(q);
                    }
                    lampE[j * fw + i] = e;
                    float dsum = 0;
                    foreach (var pn in panels)
                    {
                        float dx = pn.x - x, dz = pn.y - z;
                        float q = rh2 / (rh2 + dx * dx + dz * dz);
                        dsum += q * q;
                    }
                    dayE[j * fw + i] = dsum;
                }
            float lampMean = Mean(lampE), dayMean = Mean(dayE);
            // each over the hall's mean, halved (the site's light and shade field carries them: WorldSiteField's B and A)
            hallFieldLamp = new float[fw * fh];
            hallFieldDay = new float[fw * fh];
            for (int k = 0; k < lampE.Length; k++)
            {
                hallFieldLamp[k] = (lampMean > 0 ? lampE[k] / lampMean : 1) * 0.5f;
                hallFieldDay[k] = (dayMean > 0 ? dayE[k] / dayMean : 0) * 0.5f;
            }
            hallFieldX0 = ux0;
            hallFieldZ0 = uz0;
            hallFieldW = fw;
            hallFieldH = fh;

            // (and the site's box, whose lawns VertexLit mows in stripes)
            var site = L.site;
            Shader.SetGlobalVector(ID_SITE_BOX, new Vector4((float)site.x0, (float)-site.z1, (float)site.x1, (float)-site.z0));
            Shader.SetGlobalTexture(ID_HALL_CEIL_TEX, hallCeiling);
            Shader.SetGlobalVector(ID_HALL_BOX, new Vector4(ux0, uz0, 1 / sx, 1 / sz));
            // on; the ceiling's height for the reflections; the roof's for the sun through the rooflights; the ceiling map's texel
            Shader.SetGlobalVector(ID_HALL, new Vector4(1, ceilY, H + 0.25f, HALL_CEIL_TEXEL));
        }

        static float Mean(float[] a)
        {
            double s = 0;
            foreach (float v in a) s += v;
            return a.Length > 0 ? (float)(s / a.Length) : 0;
        }

        static Texture2D Remake(Texture2D old, int w, int h, bool mips, string name)
        {
            if (old != null && old.width == w && old.height == h && (old.mipmapCount > 1) == mips) return old;
            if (old != null) DestroySky(old);
            return new Texture2D(w, h, TextureFormat.RGBA32, mips, true)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = mips ? FilterMode.Trilinear : FilterMode.Bilinear,
                anisoLevel = 0,
                hideFlags = HideFlags.HideAndDontSave,
            };
        }

        /// <summary>
        /// The hall's light for the hour (once a frame, after Daylight.Apply): how bright a rooflight panel looks from below
        /// (the sky over it and the sun on it, through its diffusing glass), the daylight share, the ceiling's own dark
        /// underside and the walls and stock a level reflection meets (both lit by the lamps).
        /// </summary>
        void UpdateHallLight(in DaylightState d)
        {
            if (hallCeiling == null) return;
            const float INV_PI = 1 / Mathf.PI;
            // a diffusing panel: the sky's radiance overhead, and the sun on it spread over the hemisphere below
            Color sky = d.sky.linear * (d.hemiIntensity * INV_PI);
            float sunOn = Mathf.Max(0, d.sunDir.y) * d.sunIntensity * INV_PI;
            Color panel = (sky + d.sun.linear * sunOn * 0.5f) * ROOFLIGHT_TRANSMIT;
            // (the daylight share's sign: after dark, negative, and the shader lets no moonlight in through the rooflights)
            Shader.SetGlobalVector(ID_HALL_SKY, new Vector4(panel.r, panel.g, panel.b, d.night > 0.5f ? -HALL_DAYLIGHT : HALL_DAYLIGHT));
            // the lamps' light (WorldNight's _WfIndoor) on the roof's dark deck and on the pale walls and stock
            var led = HallLed;
            Shader.SetGlobalVector(ID_HALL_CEIL, new Vector4(led.r * 0.12f, led.g * 0.12f, led.b * 0.12f, HALL_BOUNCE));
            Shader.SetGlobalVector(ID_HALL_WALL, new Vector4(led.r * 0.32f, led.g * 0.32f, led.b * 0.32f, HALL_LAMP_RADIANCE));
            // the roof's underside as a whole: its deck, the lamps and the rooflights by how much of it each covers
            var avg = led * (0.12f + hallLampCover * HALL_LAMP_RADIANCE) + panel * hallRoofCover;
            Shader.SetGlobalVector(ID_HALL_AVG, new Vector4(avg.r, avg.g, avg.b, 0));
        }

        void ReleaseHallLight()
        {
            Shader.SetGlobalVector(ID_HALL, Vector4.zero);
            if (hallCeiling != null) DestroySky(hallCeiling);
            hallCeiling = null;
            hallFieldLamp = hallFieldDay = null;
        }
    }
}
