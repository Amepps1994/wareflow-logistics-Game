using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// How the world is lit at each hour of the site clock (the original `render/daylight.ts`): sunrise soft and pink,
    /// midday bright with real modelling, a long warm golden hour, and at night a cool moonlight (a blue hour, not
    /// darkness, so everything stays easy to pick out). Keyframes eased into one another; the sun crosses from east to
    /// west by day and the moon back by night, so the light and the shadows only ever turn slowly.
    /// </summary>
    public struct DaylightState
    {
        public Color sun;
        public float sunIntensity;
        /// <summary>From the ground towards the light, in the plan's frame (x east, y up, z south).</summary>
        public Vector3 sunDir;
        public Color sky, ground, horizon;
        public float hemiIntensity;
        /// <summary>0 by day, 1 at night: how strongly lamps, windows and headlights show.</summary>
        public float night;
        /// <summary>
        /// The hour's grade, applied after the tone map to the lit world only (VertexLit; markers and status colours keep
        /// theirs): saturation (1 = as it is), contrast (0 = none; about 0.1 at noon) and warmth (+ warm, − cool, about ±0.4).
        /// </summary>
        public float saturation, contrast, warmth;
        /// <summary>Ground haze: the share of the fog's colour lying low over the ground away from the camera (dawn mist, fog), 0..1.</summary>
        public float haze;
        /// <summary>Where the haze starts from the camera (m) and over how many metres it thickens (WithWeather, from the camera's distance).</summary>
        public float hazeStart, hazeLength;
        /// <summary>The air's own haze (aerial perspective): the share of the view it takes per metre (At: fine weather's; WithWeather: the weather's).</summary>
        public float air;
    }

    public static class Daylight
    {
        struct Key
        {
            public float h;
            public Color sun;
            public float sunI, az, el;
            public Color sky, ground;
            public float hemiI;
            public Color horizon;
            public float night;
            public float sat, con, warm, haze;
        }

        static Key K(float h, string sun, float sunI, float az, float el, string sky, string ground, float hemiI, string horizon, float night,
            float sat, float con, float warm, float haze = 0) => new Key
        {
            h = h, sun = Palette.Hex(sun), sunI = sunI, az = az, el = el, sky = Palette.Hex(sky), ground = Palette.Hex(ground), hemiI = hemiI,
            horizon = Palette.Hex(horizon), night = night, sat = sat, con = con, warm = warm, haze = haze,
        };

        /// <summary>The moon's light: the original's blue hour, kept as it was (the grade only a touch cooler).</summary>
        static Key Night(float h, float az, float el) => K(h, "#a8bbff", 0.6f, az, el, "#7480a3", "#343b52", 1.28f, "#252c40", 1, 1, 0.03f, -0.08f);

        // Where the sun stands, and why (az in radians from the plan's east towards its south, el in degrees). The view a
        // career opens on and the Reset view return to (CameraRig.START_YAW, yaw 15°)
        // sits south-south-west of the building looking north-north-east, so a sun at az ≈ 1.83 (105°) is
        // straight behind the camera: everything lit flat from the front and every shadow falling away out of sight. The
        // original's noon sun (az 2.0) stood almost there. Here the sun still rises in the east (from the view's right, side
        // light) and sets in the west (from its left), but by day it keeps to three-quarter light: from behind the right
        // through the morning (az ≈ 0.95 at 10:30), then it swings past the camera's back quickly at its highest, around
        // 11:30-12:10 when shadows are shortest, to three-quarter light from behind the left for the afternoon (az ≈ 2.53
        // at 13:30, the hour that stays with Day and night off, and ≈ 2.7 at 15:00, the bench's hour), with shadows falling
        // across the view rather than away from it. At the clock's normal speed (an hour in six minutes) the swing is about
        // 0.15° a second. The golden hour is longer (a key at 17:42) and warmer, from the left, with long shadows across the
        // picture. The night keys are the original's.
        //
        // The balance of sun and sky by day is a clear day's: on open ground the sun gives about two to two and a half
        // times the light of the whole sky, so a shadow reads clearly darker and cooler (the sky's blue alone) and a wall
        // turned from the sun is lit by the sky and the ground's bounce. (2.2.0 had the sky's light stronger than the
        // sun's on the ground, which left midday flat and shadows faint.) Cloud gives the light back to the sky
        // (WithWeather), so an overcast day is soft and even, as it is.
        static readonly Key[] KEYS =
        {
            Night(0, 1.65f, 58),
            Night(4.8f, 0.55f, 30),
            // dawn: a low pink sun from the east (the view's right), a little mist lying in the yard
            K(5.9f, "#ffb59a", 1.7f, 0.2f, 9, "#c9c4e6", "#77789c", 1.05f, "#cbc6e2", 0.45f, 1.04f, 0.05f, 0.22f, 0.16f),
            K(7.2f, "#ffe6c8", 3.1f, 0.55f, 26, "#e4ebf5", "#b3b1aa", 0.88f, "#e6e8ea", 0, 1.05f, 0.08f, 0.08f, 0.05f),
            // late morning: three-quarter light from behind the view's right
            K(10.4f, "#fff6ea", 3.4f, 0.95f, 50, "#dde8f5", "#b6b3aa", 0.78f, "#eceeed", 0, 1.07f, 0.1f, 0.02f),
            // early afternoon: past the camera's back, three-quarter light from behind the left
            K(12.9f, "#fffaf3", 3.4f, 2.5f, 57, "#dfe9f5", "#b6b3aa", 0.78f, "#eef0ee", 0, 1.08f, 0.1f, 0),
            K(16.5f, "#fff2df", 3.4f, 2.85f, 38, "#e1e8f3", "#b8b3a8", 0.8f, "#ecece8", 0, 1.07f, 0.09f, 0.05f),
            // golden hour: longer and warmer than the original's, from the left
            K(17.7f, "#ffd7a0", 3.8f, 2.98f, 25, "#dfe1ec", "#b2a99c", 0.78f, "#f0e3d0", 0, 1.08f, 0.08f, 0.2f),
            K(18.8f, "#ffa84e", 4.3f, 3.1f, 13, "#d4d6e8", "#a99c8f", 0.72f, "#f2d8b8", 0.15f, 1.12f, 0.08f, 0.3f),
            // the blue hour
            K(20.1f, "#ff9a7a", 0.7f, 3.25f, 3, "#8f93bd", "#4a4f74", 1.28f, "#5d6491", 0.75f, 1, 0.05f, -0.26f),
            Night(21.2f, 2.75f, 30),
            Night(24, 1.65f, 58),
        };

        static float Ease(float t) => t * t * (3 - 2 * t);

        /// <summary>Fine weather's fog: the far horizon only.</summary>
        public const float CLEAR_FOG_NEAR = 300, CLEAR_FOG_FAR = 560;

        /// <summary>
        /// The air's haze in fine weather, per metre (aerial perspective): an extinction of 3e-4 a metre is a visual range of
        /// about 13 km, a fair day in England; the far edge of the site some 200 m off takes about 6 % of the horizon's
        /// light, the near one 2 %. More under cloud, in rain and snow (the drops and flakes in the air) and in a heatwave's
        /// haze (WithWeather); fog has its own (the far fog and the ground haze).
        /// </summary>
        const float AIR_CLEAR = 3e-4f, AIR_CLOUD = 2e-4f, AIR_RAIN = 9e-4f, AIR_SNOW = 7e-4f, AIR_HEAT = 6e-4f;

        // the weather's colours, parsed once
        static readonly Color CLOUD_SKY = Palette.Hex("#b7bdc9"), CLOUD_HORIZON = Palette.Hex("#c6cad3"), NIGHT_CLOUD = Palette.Hex("#2b3042");
        static readonly Color FOG_HORIZON = Palette.Hex("#d9dce2"), SNOW_HORIZON = Palette.Hex("#e6e8ee");
        static readonly Color HEAT_SUN = Palette.Hex("#ffd39a"), HEAT_HORIZON = Palette.Hex("#ece1cd");

        /// <summary>
        /// The hour's light under the weather, in place (the original's weatherLight): cloud takes the sun down and greys
        /// the sky, fog closes the distance in a pale haze that lies thickest over the ground, snow whitens the horizon, a
        /// heatwave warms the sun and hazes the distance; night keeps its blue hour under cloud, only darker. Overcast,
        /// rain and fog flatten the grade (less contrast and colour, no warmth), snow cools it, heat warms it. Fog closes in
        /// round the look-at point, the camera being `camDistance` from it, so the far side of the picture fades first.
        /// </summary>
        public static void WithWeather(ref DaylightState d, WeatherLook w, float camDistance, out float fogNear, out float fogFar)
        {
            float cloud = Mathf.Clamp01(Mathf.Max(Mathf.Max(w.overcast * 0.7f, w.rain), Mathf.Max(w.snow, w.fog * 0.5f)));
            float day = 1 - d.night;
            if (cloud > 0)
            {
                // the sun's light goes to the sky: under full cloud the whole sky glows evenly and the sun barely shows
                d.sunIntensity *= 1 - 0.72f * cloud;
                d.hemiIntensity *= 1 + 1.5f * cloud * day;
                var grey = Color.Lerp(CLOUD_SKY, NIGHT_CLOUD, d.night);
                d.sky = Color.Lerp(d.sky, grey, cloud * 0.85f);
                var greyH = Color.Lerp(CLOUD_HORIZON, NIGHT_CLOUD, d.night);
                d.horizon = Color.Lerp(d.horizon, greyH, cloud * 0.8f);
                d.ground = Color.Lerp(d.ground, greyH, cloud * 0.3f);
                // under cloud the light is soft and even: a flatter, greyer grade
                d.contrast *= 1 - 0.75f * cloud;
                d.saturation = Mathf.Lerp(d.saturation, 0.95f, cloud * 0.8f);
                d.warmth *= 1 - 0.8f * cloud;
            }
            if (w.fog > 0)
            {
                d.horizon = Color.Lerp(d.horizon, Color.Lerp(FOG_HORIZON, NIGHT_CLOUD, d.night * 0.8f), w.fog * 0.9f);
                d.sunIntensity *= 1 - 0.25f * w.fog;
                d.contrast *= 1 - 0.6f * w.fog;
                d.saturation = Mathf.Lerp(d.saturation, 0.9f, w.fog * 0.7f);
                d.haze = Mathf.Max(d.haze, 0.38f * w.fog);
            }
            if (w.snow > 0)
            {
                d.horizon = Color.Lerp(d.horizon, Color.Lerp(SNOW_HORIZON, NIGHT_CLOUD, d.night * 0.7f), w.snow * 0.6f);
                d.hemiIntensity *= 1 + 0.12f * w.snow * day;
                d.warmth -= 0.1f * w.snow * day;
            }
            if (w.heat > 0)
            {
                d.sun = Color.Lerp(d.sun, HEAT_SUN, w.heat * 0.5f * day);
                d.horizon = Color.Lerp(d.horizon, HEAT_HORIZON, w.heat * 0.45f * day);
                d.warmth += 0.15f * w.heat * day;
            }
            // the air thicker under cloud, in rain and snow (the drops and flakes in it) and in a heatwave's haze
            d.air += AIR_CLOUD * Mathf.Max(w.overcast, w.fog) + AIR_RAIN * w.rain + AIR_SNOW * w.snow + AIR_HEAT * w.heat;
            // heavy rain and snow take the distance too, a little
            float close = Mathf.Clamp01(Mathf.Max(Mathf.Max(w.fog, w.rain * 0.25f), Mathf.Max(w.snow * 0.4f, w.heat * 0.15f)));
            fogNear = CLEAR_FOG_NEAR + (Mathf.Max(5, camDistance - 52) - CLEAR_FOG_NEAR) * close;
            fogFar = CLEAR_FOG_FAR + (camDistance + 66 - CLEAR_FOG_FAR) * close;
            // the ground haze keeps the near half of the picture clear and is full by the far side of the look-at point
            d.hazeStart = Mathf.Max(10, camDistance * 0.55f);
            d.hazeLength = camDistance * 0.5f + 10;
        }

        /// <summary>The light at an hour of the site clock (wraps past midnight).</summary>
        public static DaylightState At(float hour)
        {
            float h = ((hour % 24) + 24) % 24;
            int i = 0;
            while (i < KEYS.Length - 2 && KEYS[i + 1].h <= h) i++;
            var a = KEYS[i];
            var b = KEYS[i + 1];
            float t = Ease(Mathf.Clamp01((h - a.h) / (b.h - a.h)));
            float az = a.az + (b.az - a.az) * t;
            float el = (a.el + (b.el - a.el) * t) * Mathf.Deg2Rad;
            return new DaylightState
            {
                sun = Color.Lerp(a.sun, b.sun, t),
                sky = Color.Lerp(a.sky, b.sky, t),
                ground = Color.Lerp(a.ground, b.ground, t),
                horizon = Color.Lerp(a.horizon, b.horizon, t),
                sunIntensity = a.sunI + (b.sunI - a.sunI) * t,
                hemiIntensity = a.hemiI + (b.hemiI - a.hemiI) * t,
                night = a.night + (b.night - a.night) * t,
                sunDir = new Vector3(Mathf.Cos(az) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Sin(az) * Mathf.Cos(el)).normalized,
                saturation = a.sat + (b.sat - a.sat) * t,
                contrast = a.con + (b.con - a.con) * t,
                warmth = a.warm + (b.warm - a.warm) * t,
                haze = a.haze + (b.haze - a.haze) * t,
                air = AIR_CLEAR,
            };
        }

        /// <summary>How strongly the original's soft room environment lit everything by day and at night, and its light as an even grey.</summary>
        const float ENV_DAY = 0.5f, ENV_NIGHT = 0.12f, ENV_RADIANCE = 0.8f;
        /// <summary>
        /// By day the even grey is trimmed to this share (it lit every face alike, which flattened midday): a little
        /// light from everywhere for the inside corners the sky and the ground both miss; the sun is stronger in the
        /// keys, so a clear day has a clear day's contrast. Night keeps the original's.
        /// </summary>
        const float EVEN_TRIM = 0.3f;
        /// <summary>Shadow strength by day (the original's 0.75, a touch more for modelling) and at night.</summary>
        const float DAY_SHADOW = 1f, NIGHT_SHADOW = 0.45f;
        /// <summary>
        /// The warm light from the sun's side of the sky and the sunlit ground (a lobe K·max(0, ω·d)², K this share of the
        /// sun's light): faces turned towards the sun get a little more than those turned away, which get the cool sky alone.
        /// </summary>
        const float LOBE_DAY = 0.14f, LOBE_NIGHT = 0.1f;
        /// <summary>The lobe points towards the sun flattened towards the horizon (its height times this), so it shapes walls more than roofs.</summary>
        const float LOBE_FLATTEN = 0.4f;
        /// <summary>The share of the sun's light spread in a soft glow round it in the reflections (the direct glint is the light's own).</summary>
        const float GLOW_SHARE = 0.12f;
        /// <summary>The ground haze halves every this many metres up, so roofs rise out of it.</summary>
        const float HAZE_HALF_HEIGHT = 4;

        /// <summary>By day the skylight is a little cool and the sun's side a little warm (each with the brightness of white).</summary>
        static readonly Color SKY_COOL = new Color(0.954f, 1.005f, 1.087f), LOBE_WARM = new Color(1.046f, 0.997f, 0.897f);
        /// <summary>The white balance the grade's warmth leans to (+1 warm, −1 cool), kept at the brightness of white.</summary>
        static readonly Color WARM = new Color(1f, 0.88f, 0.68f), COOL = new Color(0.8f, 0.92f, 1f);

        static readonly int GRADE = Shader.PropertyToID("_WfGrade"), GRADE_TINT = Shader.PropertyToID("_WfGradeTint"), HAZE = Shader.PropertyToID("_WfHaze");
        static readonly int GRADE_SHADE = Shader.PropertyToID("_WfGradeShade"), FOG_SUN = Shader.PropertyToID("_WfFogSun"), TO_SUN = Shader.PropertyToID("_WfToSun");
        static readonly int AMBIENT_ON = Shader.PropertyToID("_WfAmbientOn");
        static readonly int[] SH_IDS =
        {
            Shader.PropertyToID("_WfSHAr"), Shader.PropertyToID("_WfSHAg"), Shader.PropertyToID("_WfSHAb"),
            Shader.PropertyToID("_WfSHBr"), Shader.PropertyToID("_WfSHBg"), Shader.PropertyToID("_WfSHBb"), Shader.PropertyToID("_WfSHC"),
        };

        /// <summary>
        /// Light the scene for an hour: the sun (or the moon) from its direction in its colour; the ambient light as
        /// spherical harmonics made here (the even grey, the cool sky above, the ground's bounce below and a warm lobe from
        /// the sun's side), so walls turned from the sun read cooler and darker than those facing it; the sky the glossy
        /// surfaces reflect (SkyReflection); the hour's grade and ground haze; the horizon as the background and the far fog.
        /// The original's light units are three.js's physical ones, where a light of intensity I lights a white surface facing
        /// it to I/π; Unity's lights and ambient have no π, so both are divided by it.
        /// </summary>
        public static void Apply(DaylightState d, Light sunLight, Camera cam, float fogNear = CLEAR_FOG_NEAR, float fogFar = CLEAR_FOG_FAR)
        {
            const float INV_PI = 1 / Mathf.PI;
            // the plan's (x, y, z south) is Unity's (x, y, -z): towards the sun or the moon
            var toLight = new Vector3(d.sunDir.x, d.sunDir.y, -d.sunDir.z);
            if (sunLight != null)
            {
                // the light shines from there towards the ground
                sunLight.transform.rotation = Quaternion.LookRotation(-toLight, Vector3.up);
                sunLight.color = d.sun;
                sunLight.intensity = d.sunIntensity * INV_PI;
                sunLight.shadows = LightShadows.Soft;
                sunLight.shadowStrength = Mathf.Lerp(DAY_SHADOW, NIGHT_SHADOW, d.night);
            }
            // worked in linear light, as the shaders take it
            float day = 1 - d.night;
            float env = Mathf.Lerp(ENV_DAY, ENV_NIGHT, d.night) * ENV_RADIANCE * Mathf.Lerp(EVEN_TRIM, 1, d.night);
            var even = new Color(env, env, env, 0);
            float hemi = d.hemiIntensity * INV_PI;
            Color sky = d.sky.linear * hemi, ground = d.ground.linear * hemi, horizon = d.horizon.linear * hemi;
            Color sun = d.sun.linear * (d.sunIntensity * INV_PI);
            var lobeDir = new Vector3(toLight.x, toLight.y * LOBE_FLATTEN, toLight.z).normalized;
            SetAmbient(even, sky * Color.Lerp(Color.white, SKY_COOL, day), ground, sun * LOBE_WARM * Mathf.Lerp(LOBE_DAY, LOBE_NIGHT, d.night), lobeDir);
            // Unity's own three-colour ambient (for anything not drawn with VertexLit) from the same light
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = EvalAmbient(Vector3.up).gamma;
            RenderSettings.ambientEquatorColor = ((EvalAmbient(Vector3.right) + EvalAmbient(Vector3.left) + EvalAmbient(Vector3.forward) + EvalAmbient(Vector3.back)) * 0.25f).gamma;
            RenderSettings.ambientGroundColor = EvalAmbient(Vector3.down).gamma;
            // the sky glossy surfaces reflect: this hour's, not Unity's default daytime one
            SkyReflection.Show(new SkyReflection.Sky
            {
                zenith = sky + even,
                horizon = horizon + even,
                ground = ground + even,
                glow = sun * (Mathf.PI * GLOW_SHARE),
                towards = toLight,
            });
            SetGrade(d);
            SetFogSun(d, sun, toLight);
            SetHaze(d);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = d.horizon;
            RenderSettings.fogStartDistance = fogNear;
            RenderSettings.fogEndDistance = fogFar;
            if (cam != null)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = d.horizon;
            }
        }

        // ------------------------------------------------------------------ the ambient light as spherical harmonics

        /// <summary>The nine coefficients of the ambient light's radiance (each a colour: x red, y green, z blue).</summary>
        static readonly Vector3[] shL = new Vector3[9];
        /// <summary>The coefficients in the shader's layout (unity_SHAr..unity_SHC's), and the ones the shaders have now.</summary>
        static readonly Vector4[] shOut = new Vector4[7], shSet = new Vector4[7];
        static bool shSent;

        // the real spherical harmonics' constants, bands 0, 1 and 2
        const float C0 = 0.2820948f, C1 = 0.4886025f, C2 = 1.0925484f, C3 = 0.3153916f, C4 = 0.5462742f;

        static Vector3 V(Color c) => new Vector3(c.r, c.g, c.b);

        /// <summary>
        /// The ambient light made as spherical harmonics, in closed form: an even radiance `even` from everywhere, `sky` over
        /// the upper half and `ground` under the lower, and a lobe `lobe`·max(0, ω·d)² round the direction `d` (each in the
        /// units of Unity's ambient colours: a surface lit by an even radiance c from all round gets c). Each part's
        /// coefficients come from the Funk–Hecke theorem (a function symmetric about an axis projects as λ_l·Y_lm(axis),
        /// λ_l = 2π∫f(t)P_l(t)dt); the irradiance (over π) is that convolved with the cosine, band by band ×1, ×2/3, ×1/4.
        /// It goes to VertexLit as the globals _WfSHAr.._WfSHC in the engine's own packing (SHEvalLinearL0L1 and
        /// SHEvalLinearL2): the engine's unity_SHAr.. are per-draw constants it fills from its own probe, which the game
        /// does not rely on.
        /// </summary>
        static void SetAmbient(Color even, Color sky, Color ground, Color lobe, Vector3 d)
        {
            const float PI = Mathf.PI;
            for (int i = 0; i < 9; i++) shL[i] = Vector3.zero;
            Vector3 e = V(even), s = V(sky), g = V(ground), k = V(lobe);
            // the even light: the constant only
            shL[0] += e * (4 * PI * C0);
            // sky above and ground below, a step about the vertical: λ0 = 2π(S+G), λ1 = π(S−G), λ2 = 0
            shL[0] += (s + g) * (2 * PI * C0);
            shL[2] += (s - g) * (PI * C1);
            // the lobe K·max(0, t)²: λ0 = 2πK/3, λ1 = πK/2, λ2 = 4πK/15, times each basis function at d
            const float L0 = 2 * PI / 3, L1 = PI / 2, L2 = 4 * PI / 15;
            shL[0] += k * (L0 * C0);
            shL[1] += k * (L1 * C1 * d.x);
            shL[2] += k * (L1 * C1 * d.y);
            shL[3] += k * (L1 * C1 * d.z);
            shL[4] += k * (L2 * C2 * d.x * d.y);
            shL[5] += k * (L2 * C2 * d.y * d.z);
            shL[6] += k * (L2 * C2 * d.z * d.x);
            shL[7] += k * (L2 * C3 * (3 * d.z * d.z - 1));
            shL[8] += k * (L2 * C4 * (d.x * d.x - d.y * d.y));
            // convolved with the cosine (over π), and packed: A = (x, y, z, constant), B = (xy, yz, zz, zx), C = xx − yy
            for (int ch = 0; ch < 3; ch++)
            {
                float e0 = shL[0][ch];
                float e1 = shL[1][ch] * (2f / 3), e2 = shL[2][ch] * (2f / 3), e3 = shL[3][ch] * (2f / 3);
                float e4 = shL[4][ch] * 0.25f, e5 = shL[5][ch] * 0.25f, e6 = shL[6][ch] * 0.25f, e7 = shL[7][ch] * 0.25f;
                shOut[ch] = new Vector4(C1 * e1, C1 * e2, C1 * e3, C0 * e0 - C3 * e7);
                shOut[3 + ch] = new Vector4(C2 * e4, C2 * e5, 3 * C3 * e7, C2 * e6);
            }
            shOut[6] = new Vector4(C4 * shL[8].x * 0.25f, C4 * shL[8].y * 0.25f, C4 * shL[8].z * 0.25f, 1);
            // the shaders hear of it only when it changes (a still clock leaves them be)
            bool changed = !shSent;
            for (int i = 0; i < 7 && !changed; i++)
                if ((shOut[i] - shSet[i]).sqrMagnitude > 1e-10f) changed = true;
            if (!changed) return;
            for (int i = 0; i < 7; i++)
            {
                shSet[i] = shOut[i];
                Shader.SetGlobalVector(SH_IDS[i], shOut[i]);
            }
            Shader.SetGlobalFloat(AMBIENT_ON, 1);
            shSent = true;
        }

        /// <summary>The ambient light a surface facing `n` gets (Unity's world frame), as VertexLit works it out.</summary>
        static Color EvalAmbient(Vector3 n)
        {
            var a = new Vector4(n.x, n.y, n.z, 1);
            var b = new Vector4(n.x * n.y, n.y * n.z, n.z * n.z, n.z * n.x);
            float c = n.x * n.x - n.y * n.y;
            return new Color(
                Mathf.Max(0, Vector4.Dot(shOut[0], a) + Vector4.Dot(shOut[3], b) + shOut[6].x * c),
                Mathf.Max(0, Vector4.Dot(shOut[1], a) + Vector4.Dot(shOut[4], b) + shOut[6].y * c),
                Mathf.Max(0, Vector4.Dot(shOut[2], a) + Vector4.Dot(shOut[5], b) + shOut[6].z * c));
        }

        // ------------------------------------------------------------------ the grade and the haze

        /// <summary>
        /// How far the shade's white balance leans cool when the hour is warm, for each unit of warmth: at the golden hour
        /// (warmth 0.3) the shade keeps about a fifth of the cool balance while the sunlit parts take the warm one.
        /// </summary>
        const float SHADE_COOL = 0.65f;

        /// <summary>
        /// The hour's grade to VertexLit: saturation and contrast, and the warmth as a white balance at the brightness of
        /// white, split between what the sun lights and the shade: a warm hour warms the sunlit parts, while the shade, lit
        /// by the blue sky alone, leans cool (a cool hour cools both alike).
        /// </summary>
        static void SetGrade(in DaylightState d)
        {
            float sat = d.saturation > 0 ? d.saturation : 1;
            float w = Mathf.Clamp(d.warmth, -1, 1);
            var t = Color.Lerp(Color.white, w >= 0 ? WARM : COOL, Mathf.Abs(w));
            float luma = 0.2126f * t.r + 0.7152f * t.g + 0.0722f * t.b;
            var shade = w > 0 ? Color.Lerp(Color.white, COOL, w * SHADE_COOL) : t;
            float shadeLuma = 0.2126f * shade.r + 0.7152f * shade.g + 0.0722f * shade.b;
            Shader.SetGlobalVector(GRADE, new Vector4(sat, Mathf.Clamp(d.contrast, -1, 1), 0, 1));
            Shader.SetGlobalVector(GRADE_TINT, new Vector4(t.r / luma, t.g / luma, t.b / luma, 0));
            // (the split only while it shows: below a warmth of 0.03 the shade's balance is the lit parts' to within a per cent)
            Shader.SetGlobalVector(GRADE_SHADE, new Vector4(shade.r / shadeLuma, shade.g / shadeLuma, shade.b / shadeLuma, w > 0.03f ? 1 : 0));
        }

        /// <summary>
        /// The light the air scatters towards the camera round the sun, as a share of the sun's light on the ground at a
        /// low sun (less as it climbs: the path through the air is shorter), and how tightly it gathers (a cosine power).
        /// </summary>
        const float FOG_SUN_SHARE = 0.16f, FOG_SUN_POWER = 6;

        /// <summary>The far fog's sun side to VertexLit (WfFogColour): the sun's or the moon's colour, strongest low in the sky.</summary>
        static void SetFogSun(in DaylightState d, Color sunLinear, Vector3 toLight)
        {
            float low = 1 - Mathf.Clamp01(toLight.y);
            var glow = sunLinear * (FOG_SUN_SHARE * (0.25f + 0.75f * low * low));
            Shader.SetGlobalVector(FOG_SUN, new Vector4(glow.r, glow.g, glow.b, FOG_SUN_POWER));
            Shader.SetGlobalVector(TO_SUN, new Vector4(toLight.x, toLight.y, toLight.z, 0));
        }

        static readonly int AIR = Shader.PropertyToID("_WfAir");

        /// <summary>The ground haze to both shaders: strength, falloff with height, where it starts and how fast it thickens (off when there is none); and the air's haze to VertexLit (as a power of two: 1 / the metres that halve the view).</summary>
        static void SetHaze(in DaylightState d)
        {
            Shader.SetGlobalVector(AIR, new Vector4(Mathf.Max(0, d.air) / Mathf.Log(2), 0, 0, 0));
            float start = d.hazeLength > 0 ? d.hazeStart : 45, length = d.hazeLength > 0 ? d.hazeLength : 52;
            Shader.SetGlobalVector(HAZE, d.haze > 0.005f ? new Vector4(Mathf.Clamp01(d.haze), 1 / HAZE_HALF_HEIGHT, start, 1 / length) : Vector4.zero);
        }
    }
}
