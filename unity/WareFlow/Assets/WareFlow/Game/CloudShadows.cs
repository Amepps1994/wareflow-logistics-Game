using System;
using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// The shadows of clouds passing over the site: soft-edged patches where a cloud takes the sun, drifting across the
    /// ground, the roofs and the vehicles with the wind. A fine day has a few small fair-weather clouds; cloud and rain
    /// cover more of the sky (but the sun is weak under them already, so their shadows show less); a heatwave's sky is
    /// clear, fog has none. Seen from above, as the game is, they are much of what makes a real site look out of doors.
    ///
    /// How: a tileable cloud noise (fractal gradient noise, 256 texels a side, made here once) laid over the ground at a
    /// cloud base some 900 m up, along the sun's direction, so the patches lie where the sun really would be blocked and
    /// slide as it moves; VertexLit samples it twice (the large shapes, and finer detail drifting a little faster, so the
    /// clouds change shape as they go) and takes that share of the sun's light (the main light's shadow attenuation: the sky's
    /// light is untouched, as under a real cloud). How much of the sky is cloud is read off the noise's own distribution
    /// (<see cref="Threshold"/>), so a cover of 0.15 shades 15 % of the ground. The drift is in real seconds, still while the
    /// game is paused or Reduced motion is on. Off on Low, which draws no shadows at all.
    /// </summary>
    public static class CloudShadows
    {
        /// <summary>Texels a side of the noise, and the ground one tile of it covers (m): its largest clouds some 150-250 m across.</summary>
        const int SIZE = 256;
        const float TILE = 1400;
        /// <summary>The cloud base (m): the shadows are cast from this height along the sun's direction.</summary>
        const float HEIGHT = 900;
        /// <summary>The wind at the clouds (m a real second), and the way it blows (Unity's x east, z north: from the south-west).</summary>
        const float WIND = 5;
        static readonly Vector2 WIND_DIR = new Vector2(0.8f, 0.6f);
        /// <summary>How much faster the fine detail drifts than the large shapes, and how much of the noise it is (VertexLit's mix).</summary>
        const float DETAIL_SPEED = 1.7f;
        /// <summary>How soft a cloud's edge is, in the noise's own units (its spread is about 0.12).</summary>
        const float SOFT = 0.035f;

        static readonly int TEX = Shader.PropertyToID("_WfCloudTex"), CLOUD = Shader.PropertyToID("_WfCloud"), MOVE = Shader.PropertyToID("_WfCloudMove"),
            SUN = Shader.PropertyToID("_WfCloudSun");

        static Texture2D tex;
        /// <summary>The mixed noise's value at each 1/256 of the ground it covers, lowest first (coverage to threshold).</summary>
        static float[] cdf;
        static Vector2 drift;
        static float cover = -1, strength = -1;
        static bool sentOff;

        /// <summary>
        /// The clouds for this frame, from the weather as drawn, the hour's light and the time gone by (real seconds; 0
        /// while paused or with Reduced motion on). Called every frame from WorldView after the light is set.
        /// </summary>
        public static void Apply(in WeatherLook w, in DaylightState d, float dt)
        {
            if (!GraphicsQuality.Of(GameSettings.Graphics).shadows)
            {
                if (!sentOff)
                {
                    Shader.SetGlobalVector(CLOUD, Vector4.zero);
                    sentOff = true;
                }
                return;
            }
            sentOff = false;
            Make();
            // how much of the sky is cloud: a fine day's few small ones, more under cloud and rain, none in a heatwave's
            // clear sky or in fog (which lies low; its own haze does the work)
            float c = 0.14f;
            c = Mathf.Lerp(c, 0.6f, w.overcast);
            c = Mathf.Lerp(c, 0.85f, Mathf.Max(w.rain, w.snow));
            c = Mathf.Lerp(c, 0.03f, w.heat);
            // how much of the sun a cloud takes: most of it (a cumulus is thick), less of the moon's weak light at night,
            // and nothing in fog
            float s = 0.78f * Mathf.Lerp(1, 0.6f, d.night) * (1 - w.fog);
            cover = c;
            strength = s;
            if (dt > 0) drift += WIND_DIR * (WIND * dt / TILE);
            // keep the drift small (the noise tiles every 1, the detail every 1/2.7, so a whole number of 10 keeps both)
            if (drift.x > 10) drift.x -= 10;
            if (drift.y > 10) drift.y -= 10;
            // towards the sun or the moon in Unity's frame (the plan's z is south), and how far sideways a metre up goes
            var to = new Vector3(d.sunDir.x, d.sunDir.y, -d.sunDir.z);
            float up = Mathf.Max(0.18f, to.y);
            Shader.SetGlobalVector(CLOUD, new Vector4(Threshold(c), SOFT, s, 1 / TILE));
            Shader.SetGlobalVector(MOVE, new Vector4(drift.x, drift.y, DETAIL_SPEED, 0));
            Shader.SetGlobalVector(SUN, new Vector4(to.x / up, to.z / up, HEIGHT, 0));
        }

        /// <summary>The noise value above which a share `c` of the ground lies under cloud.</summary>
        public static float Threshold(float c)
        {
            Make();
            float at = Mathf.Clamp01(1 - c) * (cdf.Length - 1);
            int i = Mathf.Min((int)at, cdf.Length - 2);
            return Mathf.Lerp(cdf[i], cdf[i + 1], at - i);
        }

        /// <summary>The cover and strength sent last (HudShot's log).</summary>
        public static string Describe() => cover < 0 ? "clouds off" : $"clouds cover {cover:0.00}, strength {strength:0.00}";

        // ------------------------------------------------------------------ the noise

        static void Make()
        {
            if (tex != null) return;
            var v = new float[SIZE * SIZE];
            // fractal gradient noise that tiles: four cells across at the largest, halving four times, each half as strong
            float min = float.MaxValue, max = float.MinValue;
            for (int y = 0; y < SIZE; y++)
                for (int x = 0; x < SIZE; x++)
                {
                    float u = (x + 0.5f) / SIZE, t = (y + 0.5f) / SIZE;
                    float n = 0, amp = 1;
                    int period = 4;
                    for (int o = 0; o < 5; o++)
                    {
                        n += amp * Perlin(u * period, t * period, period, o);
                        amp *= 0.5f;
                        period *= 2;
                    }
                    v[y * SIZE + x] = n;
                    if (n < min) min = n;
                    if (n > max) max = n;
                }
            var bytes = new byte[SIZE * SIZE];
            for (int i = 0; i < v.Length; i++)
            {
                v[i] = (v[i] - min) / (max - min);
                bytes[i] = (byte)Mathf.RoundToInt(v[i] * 255);
            }
            tex = new Texture2D(SIZE, SIZE, TextureFormat.R8, true, true)
            {
                name = "WareFlow clouds",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 1,
                hideFlags = HideFlags.DontSave,
            };
            tex.SetPixelData(bytes, 0);
            tex.Apply(true, true);
            Shader.SetGlobalTexture(TEX, tex);
            // the mix VertexLit makes (large shapes 0.72, detail at 2.7 times the frequency 0.28), sampled over the tile,
            // sorted: its distribution, so a cover maps to the threshold that shades that share of the ground
            const int N = 128;
            var mix = new float[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float u = (x + 0.5f) / N, t = (y + 0.5f) / N;
                    mix[y * N + x] = 0.72f * Sample(v, u, t) + 0.28f * Sample(v, u * 2.7f + 0.37f, t * 2.7f + 0.37f);
                }
            Array.Sort(mix);
            cdf = new float[257];
            for (int i = 0; i <= 256; i++) cdf[i] = mix[Mathf.Min(mix.Length - 1, i * (mix.Length - 1) / 256)];
        }

        /// <summary>The noise at (u, t) in tile units, wrapped and bilinear, as the GPU samples it.</summary>
        static float Sample(float[] v, float u, float t)
        {
            float fx = u * SIZE - 0.5f, fy = t * SIZE - 0.5f;
            int x0 = (int)Mathf.Floor(fx), y0 = (int)Mathf.Floor(fy);
            float ax = fx - x0, ay = fy - y0;
            float At(int x, int y) => v[((y % SIZE + SIZE) % SIZE) * SIZE + (x % SIZE + SIZE) % SIZE];
            return Mathf.Lerp(Mathf.Lerp(At(x0, y0), At(x0 + 1, y0), ax), Mathf.Lerp(At(x0, y0 + 1), At(x0 + 1, y0 + 1), ax), ay);
        }

        /// <summary>Gradient noise at (x, y) repeating every `period` cells (each octave its own gradients), about -0.7..0.7.</summary>
        static float Perlin(float x, float y, int period, int octave)
        {
            int ix = (int)Mathf.Floor(x), iy = (int)Mathf.Floor(y);
            float fx = x - ix, fy = y - iy;
            float ux = fx * fx * fx * (fx * (fx * 6 - 15) + 10), uy = fy * fy * fy * (fy * (fy * 6 - 15) + 10);
            float Corner(int cx, int cy, float dx, float dy)
            {
                uint h = Hash((uint)((cx % period + period) % period), (uint)((cy % period + period) % period), (uint)octave);
                float a = (h & 0xffff) / 65536f * Mathf.PI * 2;
                return Mathf.Cos(a) * dx + Mathf.Sin(a) * dy;
            }
            float a00 = Corner(ix, iy, fx, fy), a10 = Corner(ix + 1, iy, fx - 1, fy);
            float a01 = Corner(ix, iy + 1, fx, fy - 1), a11 = Corner(ix + 1, iy + 1, fx - 1, fy - 1);
            return Mathf.Lerp(Mathf.Lerp(a00, a10, ux), Mathf.Lerp(a01, a11, ux), uy);
        }

        static uint Hash(uint x, uint y, uint z)
        {
            uint h = x * 0x8da6b343u ^ y * 0xd8163841u ^ z * 0xcb1ab31fu;
            h ^= h >> 13;
            h *= 0x5bd1e995u;
            h ^= h >> 15;
            return h;
        }
    }
}
