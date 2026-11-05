using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// How the world is lit at each hour of the site clock (the original `render/daylight.ts`): sunrise soft and pink,
    /// midday bright and neutral, early evening golden, and at night a cool moonlight (a blue hour, not darkness, so
    /// everything stays easy to pick out). Keyframes eased into one another; the sun crosses from east to west by day and
    /// the moon back by night, so the light and the shadows only ever turn slowly.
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
    }

    public static class Daylight
    {
        struct Key
        {
            public float h;
            public string sun;
            public float sunI, az, el;
            public string sky, ground;
            public float hemiI;
            public string horizon;
            public float night;
        }

        static Key Night(float h, float az, float el) => new Key { h = h, sun = "#a8bbff", sunI = 0.6f, az = az, el = el, sky = "#7480a3", ground = "#343b52", hemiI = 1.28f, horizon = "#252c40", night = 1 };

        static readonly Key[] KEYS =
        {
            Night(0, 1.65f, 58),
            Night(4.8f, 0.55f, 30),
            new Key { h = 5.9f, sun = "#ffb59a", sunI = 1.15f, az = 0.2f, el = 9, sky = "#c9c4e6", ground = "#77789c", hemiI = 1.32f, horizon = "#cbc6e2", night = 0.45f },
            new Key { h = 7.2f, sun = "#ffe6c8", sunI = 2.05f, az = 0.55f, el = 26, sky = "#edf0f5", ground = "#b3b1aa", hemiI = 1.55f, horizon = "#e6e8ea", night = 0 },
            new Key { h = 12.5f, sun = "#fffaf3", sunI = 2.25f, az = 2.0f, el = 56, sky = "#f2f5f8", ground = "#b6b3aa", hemiI = 1.5f, horizon = "#eef0ee", night = 0 },
            new Key { h = 16.5f, sun = "#fff2df", sunI = 2.25f, az = 2.5f, el = 40, sky = "#f1f3f6", ground = "#b8b3a8", hemiI = 1.5f, horizon = "#ecece8", night = 0 },
            new Key { h = 18.8f, sun = "#ffb45a", sunI = 2.9f, az = 2.95f, el = 15, sky = "#dcdfec", ground = "#a9a197", hemiI = 1.15f, horizon = "#f0e0cc", night = 0.15f },
            new Key { h = 20.1f, sun = "#ff9a7a", sunI = 0.7f, az = 3.1f, el = 3, sky = "#8f93bd", ground = "#4a4f74", hemiI = 1.28f, horizon = "#5d6491", night = 0.75f },
            Night(21.2f, 2.75f, 30),
            Night(24, 1.65f, 58),
        };

        static float Ease(float t) => t * t * (3 - 2 * t);

        /// <summary>Fine weather's fog: the far horizon only.</summary>
        public const float CLEAR_FOG_NEAR = 300, CLEAR_FOG_FAR = 560;

        static Color Lerp(Color a, string hex, float t) => Color.Lerp(a, Palette.Hex(hex), t);

        /// <summary>
        /// The hour's light under the weather, in place (the original's weatherLight): cloud takes the sun down and greys
        /// the sky, fog closes the distance in a pale haze, snow whitens the horizon, a heatwave warms the sun and hazes
        /// the distance; night keeps its blue hour under cloud, only darker. Fog closes in round the look-at point, the
        /// camera being `camDistance` from it, so the far side of the picture fades first.
        /// </summary>
        public static void WithWeather(ref DaylightState d, WeatherLook w, float camDistance, out float fogNear, out float fogFar)
        {
            float cloud = Mathf.Clamp01(Mathf.Max(Mathf.Max(w.overcast * 0.7f, w.rain), Mathf.Max(w.snow, w.fog * 0.5f)));
            float day = 1 - d.night;
            if (cloud > 0)
            {
                d.sunIntensity *= 1 - 0.6f * cloud;
                d.hemiIntensity *= 1 + 0.1f * cloud * day;
                var grey = Color.Lerp(Palette.Hex("#b7bdc9"), Palette.Hex("#2b3042"), d.night);
                d.sky = Color.Lerp(d.sky, grey, cloud * 0.85f);
                var greyH = Color.Lerp(Palette.Hex("#c6cad3"), Palette.Hex("#2b3042"), d.night);
                d.horizon = Color.Lerp(d.horizon, greyH, cloud * 0.8f);
                d.ground = Color.Lerp(d.ground, greyH, cloud * 0.3f);
            }
            if (w.fog > 0)
            {
                d.horizon = Color.Lerp(d.horizon, Color.Lerp(Palette.Hex("#d9dce2"), Palette.Hex("#2b3042"), d.night * 0.8f), w.fog * 0.9f);
                d.sunIntensity *= 1 - 0.25f * w.fog;
            }
            if (w.snow > 0)
            {
                d.horizon = Color.Lerp(d.horizon, Color.Lerp(Palette.Hex("#e6e8ee"), Palette.Hex("#2b3042"), d.night * 0.7f), w.snow * 0.6f);
                d.hemiIntensity *= 1 + 0.12f * w.snow * day;
            }
            if (w.heat > 0)
            {
                d.sun = Lerp(d.sun, "#ffd39a", w.heat * 0.5f * day);
                d.horizon = Lerp(d.horizon, "#ece1cd", w.heat * 0.45f * day);
            }
            // heavy rain and snow take the distance too, a little
            float close = Mathf.Clamp01(Mathf.Max(Mathf.Max(w.fog, w.rain * 0.25f), Mathf.Max(w.snow * 0.4f, w.heat * 0.15f)));
            fogNear = CLEAR_FOG_NEAR + (Mathf.Max(5, camDistance - 52) - CLEAR_FOG_NEAR) * close;
            fogFar = CLEAR_FOG_FAR + (camDistance + 66 - CLEAR_FOG_FAR) * close;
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
            Color Mix(string x, string y) => Color.Lerp(Palette.Hex(x), Palette.Hex(y), t);
            float az = a.az + (b.az - a.az) * t;
            float el = (a.el + (b.el - a.el) * t) * Mathf.Deg2Rad;
            return new DaylightState
            {
                sun = Mix(a.sun, b.sun),
                sky = Mix(a.sky, b.sky),
                ground = Mix(a.ground, b.ground),
                horizon = Mix(a.horizon, b.horizon),
                sunIntensity = a.sunI + (b.sunI - a.sunI) * t,
                hemiIntensity = a.hemiI + (b.hemiI - a.hemiI) * t,
                night = a.night + (b.night - a.night) * t,
                sunDir = new Vector3(Mathf.Cos(az) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Sin(az) * Mathf.Cos(el)).normalized,
            };
        }

        /// <summary>How strongly the original's soft room environment lit everything by day and at night, and its light as an even grey.</summary>
        const float ENV_DAY = 0.5f, ENV_NIGHT = 0.12f, ENV_RADIANCE = 0.8f;

        /// <summary>
        /// Light the scene for an hour: the sun (or the moon) from its direction in its colour, the sky and the ground's
        /// light as Unity's three-colour ambient, the horizon as the background and the far fog. The original's light
        /// units are three.js's physical ones, where a light of intensity I lights a white surface facing it to I/π;
        /// Unity's lights and ambient have no π, so both are divided by it. The original's room environment (its
        /// reflections and a little even light) is added to the ambient as a neutral grey.
        /// </summary>
        public static void Apply(DaylightState d, Light sunLight, Camera cam, float fogNear = CLEAR_FOG_NEAR, float fogFar = CLEAR_FOG_FAR)
        {
            const float INV_PI = 1 / Mathf.PI;
            if (sunLight != null)
            {
                // the plan's (x, y, z south) is Unity's (x, y, -z); the light shines from sunDir towards the ground
                var dir = new Vector3(d.sunDir.x, d.sunDir.y, -d.sunDir.z);
                sunLight.transform.rotation = Quaternion.LookRotation(-dir, Vector3.up);
                sunLight.color = d.sun;
                sunLight.intensity = d.sunIntensity * INV_PI;
                sunLight.shadows = LightShadows.Soft;
                sunLight.shadowStrength = Mathf.Lerp(0.75f, 0.45f, d.night);
            }
            // worked in linear light, handed to Unity as the sRGB colours its ambient settings take
            float env = Mathf.Lerp(ENV_DAY, ENV_NIGHT, d.night) * ENV_RADIANCE;
            var even = new Color(env, env, env);
            Color sky = d.sky.linear * (d.hemiIntensity * INV_PI), ground = d.ground.linear * (d.hemiIntensity * INV_PI);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = (sky + even).gamma;
            RenderSettings.ambientEquatorColor = (Color.Lerp(sky, ground, 0.5f) + even).gamma;
            RenderSettings.ambientGroundColor = (ground + even).gamma;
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
    }
}
