using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;

namespace WareFlow.Game
{
    /// <summary>How much of each kind of weather shows (0..1 each), eased towards what the site has.</summary>
    public struct WeatherLook
    {
        public float overcast, rain, fog, snow, heat;

        public float Get(WeatherKind k) => k switch
        {
            WeatherKind.overcast => overcast,
            WeatherKind.rain => rain,
            WeatherKind.fog => fog,
            WeatherKind.snow => snow,
            WeatherKind.heat => heat,
            _ => 0,
        };

        public void Set(WeatherKind k, float v)
        {
            switch (k)
            {
                case WeatherKind.overcast: overcast = v; break;
                case WeatherKind.rain: rain = v; break;
                case WeatherKind.fog: fog = v; break;
                case WeatherKind.snow: snow = v; break;
                case WeatherKind.heat: heat = v; break;
            }
        }
    }

    /// <summary>
    /// Weather in the world (the original `render/layers/weather.ts` and the weather half of `render/daylight.ts`): the
    /// look eases towards the site's weather so a spell never pops in; cloud takes the sun down and greys the sky, fog
    /// closes the distance in a pale haze, snow whitens the horizon and lies on the ground a while, a heatwave warms the
    /// sun; the yard darkens when wet and dries after, and so does everything else outdoors (VertexLit's wet surfaces, with
    /// rings rippling the wet ground and roofs while it rains, on Ultra and High), while snow lies white on whatever faces
    /// the sky; and rain streaks and snowflakes fall in a box that rides with the view, landing on the roof over the
    /// warehouse rather than falling through into the cutaway. Nothing falls while the game is paused; the sky goes on
    /// changing.
    /// </summary>
    public sealed partial class WorldView
    {
        const int RAIN_DROPS = 1500, SNOW_FLAKES = 900;
        /// <summary>Half the width of the box round the look-at point, and its height.</summary>
        const float HALF = 44, TOP = 34;
        const float RAIN_SPEED = 26, SNOW_SPEED = 2.4f, STREAK = 1.1f;

        WeatherLook look;
        /// <summary>Weather to draw instead of the site's, at once and in full (screenshots and checks).</summary>
        [System.NonSerialized] public WeatherKind? debugWeather;
        /// <summary>How wet the ground is drawn instead (0..1, with the debug weather: a yard half dried after a shower, for pictures), or null.</summary>
        [System.NonSerialized] public float? debugWet;
        float wet, lying;
        float weatherTime, wind;
        Vector3[] rainPos, snowPos;
        float[] snowPhase;
        /// <summary>The meshes' buffers, made once at their largest (each frame draws the first so many of them).</summary>
        int[] rainIdx, snowTris;
        Vector3[] snowVerts;
        Mesh rainMesh, snowMesh;
        Transform rainT, snowT;
        Material rainMat, snowMat;
        static Material groundMat, pavingMat, floorMat;

        /// <summary>The ground's own material (the land, the yard, the road), so the weather can darken or whiten it alone.</summary>
        /// <summary>The yard's asphalt, verges and open ground: the fine grain laid over them every 16 m.</summary>
        static Material GroundMaterial() => groundMat != null ? groundMat : groundMat = GroundTextured("WareFlow ground", WearTextures.GroundGrain(), 16, WEATHER_RIPPLES_ONLY);

        /// <summary>The dock aprons and pavements: concrete slabs, two by two every 10 m.</summary>
        static Material PavingMaterial() => pavingMat != null ? pavingMat : pavingMat = GroundTextured("WareFlow paving", WearTextures.Concrete(), 10, WEATHER_RIPPLES_ONLY);

        /// <summary>
        /// The warehouse floor: the same concrete in larger slabs (14 m). Indoors, so it stays dry and clear in the
        /// weather (the original shared the yard's paving material, which darkened it in rain and whitened it in snow).
        /// </summary>
        static Material FloorMaterial()
        {
            if (floorMat != null) return floorMat;
            floorMat = GroundTextured("WareFlow floor", WearTextures.Concrete(), 14, 0);
            // a power-floated, sealed slab: a soft sheen that catches the high-bay lamps and, on Ultra and High, the racks
            floorMat.SetFloat("_Smoothness", 0.56f);
            return floorMat;
        }

        /// <summary>
        /// VertexLit's _Weather for the ground and the paving: the rain's ripples, but not the shader's own wet and snow,
        /// since SetGroundWeather darkens, glosses and whitens these two itself (1 is every surface's default: snow, wet and
        /// ripples; 0 none, for the floor indoors and for people).
        /// </summary>
        const float WEATHER_RIPPLES_ONLY = -1;

        static Material GroundTextured(string name, Texture2D tex, float tile, float weather = 1)
        {
            var m = MakeVertexMaterial(name, 0.3f, 0);
            m.SetTexture("_GroundTex", tex);
            m.SetFloat("_GroundTile", tile);
            m.SetFloat("_Weather", weather);
            // its smoothness follows the rain (ShadeGround), so its surface kinds only vary it
            m.SetFloat("_KindGloss", 0);
            return m;
        }

        float FloorAt(float x, float zPlan, BuildingBox b) => x > b.x0 && x < b.x1 && zPlan > b.z0 && zPlan < b.z1 ? (float)b.height + 0.15f : 0;

        void BuildWeather()
        {
            if (rainMesh != null) return;
            var root = new GameObject("Weather").transform;
            root.SetParent(transform, false);
            rainPos = new Vector3[RAIN_DROPS * 2];
            snowPos = new Vector3[SNOW_FLAKES];
            snowPhase = new float[SNOW_FLAKES];
            // each streak a line from its foot to its top; each flake a square of two triangles
            rainIdx = new int[RAIN_DROPS * 2];
            for (int i = 0; i < rainIdx.Length; i++) rainIdx[i] = i;
            snowVerts = new Vector3[SNOW_FLAKES * 4];
            snowTris = new int[SNOW_FLAKES * 6];
            for (int i = 0; i < SNOW_FLAKES; i++)
            {
                snowTris[i * 6] = i * 4;
                snowTris[i * 6 + 1] = i * 4 + 2;
                snowTris[i * 6 + 2] = i * 4 + 1;
                snowTris[i * 6 + 3] = i * 4;
                snowTris[i * 6 + 4] = i * 4 + 3;
                snowTris[i * 6 + 5] = i * 4 + 2;
            }
            rainMesh = new Mesh { name = "Rain" };
            rainMesh.MarkDynamic();
            snowMesh = new Mesh { name = "Snow" };
            snowMesh.MarkDynamic();
            rainMat = Overlay("#aebdd6", 0.38f, 5);
            snowMat = Overlay("#ffffff", 0.9f, 5);
            rainT = Child(root, "Rain", rainMesh, rainMat);
            snowT = Child(root, "Snow", snowMesh, snowMat);
            rainT.gameObject.SetActive(false);
            snowT.gameObject.SetActive(false);
        }

        static float Rand() => Random.value;

        /// <summary>White for as many vertices as the rain or the snow can have (each mesh takes the first so many).</summary>
        static readonly Color[] whites = Whites(System.Math.Max(RAIN_DROPS * 2, SNOW_FLAKES * 4));

        static Color[] Whites(int n)
        {
            var o = new Color[n];
            for (int i = 0; i < n; i++) o[i] = Color.white;
            return o;
        }

        static readonly WeatherKind[] LOOK_KINDS = { WeatherKind.overcast, WeatherKind.rain, WeatherKind.fog, WeatherKind.snow, WeatherKind.heat };

        void ResetDrop(int i, float y, Vector3 c)
        {
            float x = c.x + (Rand() * 2 - 1) * HALF;
            float z = c.z + (Rand() * 2 - 1) * HALF;
            rainPos[i * 2] = new Vector3(x, y, z);
            rainPos[i * 2 + 1] = new Vector3(x + wind * 0.04f, y + STREAK, z);
        }

        void ResetFlake(int i, float y, Vector3 c) => snowPos[i] = new Vector3(c.x + (Rand() * 2 - 1) * HALF, y, c.z + (Rand() * 2 - 1) * HALF);

        /// <summary>
        /// The weather as drawn eases towards the site's (a spell never pops in), with standing water that dries after the
        /// rain and snow that lies a while after it stops; the drops and flakes fall round the look-at point.
        /// </summary>
        void UpdateWeather(GameState s, BuildingBox building, float dt, bool on, bool paused, Vector3 lookAt, float zoom, float camDistance)
        {
            var now = WeatherSystem.CurrentWeather(s);
            var kind = debugWeather ?? (on ? now.kind : WeatherKind.clear);
            float strength = debugWeather != null ? 1 : on ? (float)now.intensity : 0;
            float ease = debugWeather != null ? 1 : Mathf.Min(1, dt * 0.6f);
            foreach (var k in LOOK_KINDS)
                look.Set(k, look.Get(k) + ((kind == k ? strength : 0) - look.Get(k)) * ease);
            // real seconds, not game time: a shower's puddles dry in about a minute of watching, snow melts in a few
            wet += ((look.rain > 0.05f ? 1 : 0) - wet) * Mathf.Min(1, dt * (look.rain > 0.05f ? 0.12f : 0.025f));
            lying += ((look.snow > 0.05f ? 1 : 0) - lying) * Mathf.Min(1, dt * (look.snow > 0.05f ? 0.05f : 0.008f));
            if (debugWeather != null)
            {
                wet = debugWet ?? (look.rain > 0.05f ? 1 : 0);
                lying = look.snow > 0.05f ? 1 : 0;
            }
            SetGroundWeather(wet * (1 - lying), lying);
            SetRain(look.rain, paused ? 0 : dt);
            // a heatwave yellows the grass as it goes on, and it greens again after (over a minute or so of watching; VertexLit's turf)
            parched += ((look.heat > 0.05f ? look.heat : 0) - parched) * Mathf.Min(1, dt * (look.heat > 0.05f ? 0.02f : 0.04f));
            if (debugWeather != null) parched = look.heat;
            if (Mathf.Abs(parched - grassDry) > 0.004f || (parched < 0.005f && grassDry != 0))
            {
                grassDry = parched < 0.005f ? 0 : parched;
                Shader.SetGlobalFloat(ID_WF_GRASS_DRY, GRASS_DRY * grassDry);
            }
            BuildWeather();
            FallWeather(paused ? 0 : dt, lookAt, look.rain, look.snow, night, zoom, building, camDistance);
        }

        bool rainInit;
        float groundWet = -1, groundSnow = -1;
        /// <summary>How parched the grass is (0..1, the heatwave's, eased over a minute or so) and what the shaders last heard.</summary>
        float parched, grassDry = -1;
        /// <summary>How far a full heatwave yellows the turf (VertexLit's grass: 1 is every patch straw-dry).</summary>
        const float GRASS_DRY = 0.6f;
        static readonly int ID_WF_GRASS_DRY = Shader.PropertyToID("_WfGrassDry");
        /// <summary>The rain as the shaders last heard it, and the ripples' own clock (s; still while paused or with Reduced motion on).</summary>
        float shaderRain = -1, rippleTime;

        static readonly int ID_WF_WET = Shader.PropertyToID("_WfWet"), ID_WF_SNOW = Shader.PropertyToID("_WfSnow");
        static readonly int ID_WF_RAIN = Shader.PropertyToID("_WfRain"), ID_WF_TIME = Shader.PropertyToID("_WfTime");

        /// <summary>
        /// The ground in the weather: darker and glossier when wet, towards white under snow (the ground and the paving's
        /// own materials); and for everything else outdoors, the same wet and snow as shader globals (_WfWet, _WfSnow), which
        /// VertexLit lays on the surfaces whose material takes weather: rain darkens and glosses them, snow lies white on
        /// roofs, container tops, hedges and trees.
        /// </summary>
        void SetGroundWeather(float w, float sn)
        {
            // the last trace of a shower or a snowfall goes to exactly 0 (and is always sent), so the shaders' weather
            // branch switches off again rather than staying on for a share of a per cent
            if (w < 0.005f) w = 0;
            if (sn < 0.005f) sn = 0;
            bool cleared = (w == 0 && groundWet != 0) || (sn == 0 && groundSnow != 0);
            if (!cleared && Mathf.Abs(w - groundWet) < 0.004f && Mathf.Abs(sn - groundSnow) < 0.004f) return;
            groundWet = w;
            groundSnow = sn;
            Shader.SetGlobalFloat(ID_WF_WET, w);
            Shader.SetGlobalFloat(ID_WF_SNOW, sn);
            // High's screen-space reflections run while the ground is wet
            PostStack.Wet = w;
            float dry = 1 - sn;
            float shade = (1 - 0.24f * w) * dry + 1.0f * sn;
            ShadeGround(GroundMaterial(), shade, w, sn, dry);
            ShadeGround(PavingMaterial(), shade, w, sn, dry);
        }

        static void ShadeGround(Material m, float shade, float w, float sn, float dry)
        {
            // the base colour scales the vertex colours (linear, as the shader takes it)
            m.SetColor("_BaseColor", new Color(shade, shade, shade, 1).gamma);
            m.SetFloat("_Smoothness", 1 - ((0.7f - 0.36f * w) * dry + 0.85f * sn));
            // snow's own brightness: an even white light added before the tone map (where the glow went before it moved after)
            m.SetFloat("_Lift", 0.3f * sn);
        }

        /// <summary>
        /// The rain falling now to the shaders (_WfRain), for the ripples on wet ground and roofs (Ultra and High), and
        /// their clock (_WfTime), which stands still while the game is paused or Reduced motion is on.
        /// </summary>
        void SetRain(float rain, float dt)
        {
            float target = rain <= 0.01f ? 0 : rain;
            if (Mathf.Abs(target - shaderRain) > 0.002f || (target == 0 && shaderRain != 0))
            {
                shaderRain = target;
                Shader.SetGlobalFloat(ID_WF_RAIN, shaderRain);
            }
            if (shaderRain <= 0) return;
            if (!GameSettings.Calm) rippleTime = (rippleTime + dt) % 1000f;
            Shader.SetGlobalFloat(ID_WF_TIME, rippleTime);
        }

        void FallWeather(float dt, Vector3 c, float rain, float snow, float nightNow, float zoom, BuildingBox b, float camDistance)
        {
            weatherTime += dt;
            wind = Mathf.Sin(weatherTime * 0.11f) * 3.5f;
            // (graphics round 8: the rain and snow are drawn on the GPU in place of these, WorldPrecip)
            if (PrecipOn)
            {
                if (rainT.gameObject.activeSelf) rainT.gameObject.SetActive(false);
                if (snowT.gameObject.activeSelf) snowT.gameObject.SetActive(false);
                return;
            }
            float step = Mathf.Min(dt, 0.1f);
            bool rainOn = rain > 0.02f;
            if (rainT.gameObject.activeSelf != rainOn) rainT.gameObject.SetActive(rainOn);
            if (rainOn)
            {
                if (!rainInit)
                {
                    for (int i = 0; i < RAIN_DROPS; i++) ResetDrop(i, Rand() * TOP, c);
                    rainInit = true;
                }
                float fall = RAIN_SPEED * step, drift = wind * step;
                for (int i = 0; i < RAIN_DROPS; i++)
                {
                    var p = rainPos[i * 2];
                    float y = p.y - fall;
                    float dx = p.x + drift;
                    if (y < FloorAt(dx, -p.z, b) || Mathf.Abs(dx - c.x) > HALF || Mathf.Abs(p.z - c.z) > HALF)
                    {
                        ResetDrop(i, TOP - Rand() * 4, c);
                        continue;
                    }
                    rainPos[i * 2] = new Vector3(dx, y, p.z);
                    rainPos[i * 2 + 1] = new Vector3(dx + wind * 0.04f, y + STREAK, p.z);
                }
                int n = Mathf.RoundToInt(RAIN_DROPS * Mathf.Min(1, 0.35f + rain * 0.65f));
                rainMesh.Clear();
                rainMesh.vertices = rainPos;
                rainMesh.SetColors(whites, 0, rainPos.Length);
                rainMesh.SetIndices(rainIdx, 0, n * 2, MeshTopology.Lines, 0);
                rainMesh.bounds = new Bounds(c + Vector3.up * TOP / 2, new Vector3(HALF * 2.2f, TOP * 1.2f, HALF * 2.2f));
                var col = Color.Lerp(Palette.Hex("#aebdd6"), Palette.Hex("#5f6d85"), nightNow);
                col.a = 0.22f + 0.22f * rain;
                rainMat.SetColor("_BaseColor", col);
            }
            bool snowOn = snow > 0.02f;
            if (snowT.gameObject.activeSelf != snowOn) snowT.gameObject.SetActive(snowOn);
            if (snowOn)
            {
                if (snowPhase[0] == 0 && snowPos[0] == Vector3.zero)
                    for (int i = 0; i < SNOW_FLAKES; i++)
                    {
                        ResetFlake(i, Rand() * TOP, c);
                        snowPhase[i] = Rand() * Mathf.PI * 2;
                    }
                float fall = SNOW_SPEED * step;
                for (int i = 0; i < SNOW_FLAKES; i++)
                {
                    var p = snowPos[i];
                    float ph = snowPhase[i];
                    float y = p.y - fall * (0.8f + 0.4f * Mathf.Sin(ph));
                    float sx = p.x + (Mathf.Sin(weatherTime * 1.3f + ph) * 0.6f + wind * 0.3f) * step;
                    // the plan's z is -z here: the sway keeps the original's sense
                    float sz = p.z - Mathf.Cos(weatherTime * 0.9f + ph * 1.7f) * 0.5f * step;
                    if (y < FloorAt(sx, -sz, b) || Mathf.Abs(sx - c.x) > HALF || Mathf.Abs(sz - c.z) > HALF)
                    {
                        ResetFlake(i, TOP - Rand() * 3, c);
                        continue;
                    }
                    snowPos[i] = new Vector3(sx, y, sz);
                }
                // each flake a small square facing the camera, a few pixels across at the look-at point
                var cam = Camera.main;
                float px = cam != null ? 2 * camDistance * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / 1080f : 0.05f;
                float size = (2 + 1.6f * Mathf.Min(3, zoom)) * px * 0.5f;
                var right = cam != null ? cam.transform.right * size : Vector3.right * size;
                var up = cam != null ? cam.transform.up * size : Vector3.up * size;
                int n = Mathf.RoundToInt(SNOW_FLAKES * Mathf.Min(1, 0.4f + snow * 0.6f));
                var v = snowVerts;
                for (int i = 0; i < n; i++)
                {
                    var p = snowPos[i];
                    v[i * 4] = p - right - up;
                    v[i * 4 + 1] = p + right - up;
                    v[i * 4 + 2] = p + right + up;
                    v[i * 4 + 3] = p - right + up;
                }
                snowMesh.Clear();
                snowMesh.SetVertices(v, 0, n * 4);
                snowMesh.SetColors(whites, 0, n * 4);
                snowMesh.SetTriangles(snowTris, 0, n * 6, 0);
                snowMesh.bounds = new Bounds(c + Vector3.up * TOP / 2, new Vector3(HALF * 2.2f, TOP * 1.2f, HALF * 2.2f));
                var sc = Color.white;
                sc.a = 0.55f + 0.35f * snow;
                snowMat.SetColor("_BaseColor", sc);
            }
        }
    }
}
