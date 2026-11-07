using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace WareFlow.Game
{
    /// <summary>
    /// The sky that glossy surfaces reflect, made in code for the hour (Daylight): the sky colour overhead fading to the
    /// horizon's, the ground's bounce below, and a soft glow round the sun or the moon, in a small cubemap with each mip
    /// blurred to match the roughness URP reads it at, so rough paint sees a soft average and wet asphalt and windscreens a
    /// sharper sky. Without it every reflection was Unity's default daytime sky at every hour (a blue noon over night-time
    /// puddles). Nothing in the world is reflected, only the sky: the camera never shows the sky itself (fixed 50° pitch),
    /// so it only exists here.
    ///
    /// How it reaches the shaders: VertexLit samples this cubemap itself (the global _WfSkyCube, with _WfSkyOn 1 once it
    /// is filled). URP 17.6 under Forward+ gives a shader the scene's default reflection either through the per-draw
    /// unity_SpecCube0 (only when the renderer is not blending reflection probes, which the PC asset does) or through the
    /// per-camera _GlossyEnvironmentCubeMap = ReflectionProbe.defaultTexture (only on the probe-blending path, which
    /// VertexLit does not compile), so rather than depend on which one the engine binds, the shader reads its own. The
    /// cubemap is also the scene's custom default reflection (RenderSettings), for anything else that reflects.
    ///
    /// Made on the CPU as half floats, 64 pixels a side (32 on Low) with every mip. It is filled again only when the eased
    /// light has changed past a threshold (about 1 % in colour or 2° in the sun's direction), one face a frame over six
    /// frames and then uploaded once, so a refresh costs a fraction of a millisecond a frame; a jump (a game loaded, the
    /// weather forced) fills it at once. Nothing is allocated after the first fill.
    /// </summary>
    public static class SkyReflection
    {
        /// <summary>The sky to show, in linear light as the shaders take it (the units of Unity's ambient colours).</summary>
        public struct Sky
        {
            public Color zenith, horizon, ground;
            /// <summary>The soft glow round the sun or the moon: its whole light, spread round it (sharper on the smooth mips).</summary>
            public Color glow;
            /// <summary>Towards the sun or the moon, in Unity's world frame, unit length.</summary>
            public Vector3 towards;
        }

        /// <summary>How tight the glow round the sun is on a mirror (a cosine power: about 20° across).</summary>
        const float GLOW_POWER = 48;
        /// <summary>A change in any colour (linear) or of the sun's direction past these refreshes it over six frames; past the big ones at once.</summary>
        const float SMALL = 0.012f, BIG = 0.2f;
        static readonly float COS_SMALL = Mathf.Cos(2 * Mathf.Deg2Rad), COS_BIG = Mathf.Cos(25 * Mathf.Deg2Rad);
        /// <summary>
        /// The rows of a face as the GPU reads them: row 0 of each face's data is the face's t = 0 edge (the top of a side
        /// face, +y), per the cube-map convention every API shares. Set true only if a picture shows the reflections of
        /// vertical glossy surfaces upside down (ground above, sky below).
        /// </summary>
        static readonly bool FLIP_ROWS = false;
        const ushort HALF_ONE = 0x3c00;

        static readonly int CUBE = Shader.PropertyToID("_WfSkyCube"), ON = Shader.PropertyToID("_WfSkyOn"), DETAIL = Shader.PropertyToID("_WfDetail");

        static Cubemap cube;
        static int size, mips;
        /// <summary>Every face's every mip as RGBA half floats, face after face; where each mip starts within its face; a face's length.</summary>
        static ushort[] data;
        static int[] mipStart;
        static int faceLength;
        static Sky shown, filling;
        /// <summary>The next face of a refresh under way, or −1.</summary>
        static int nextFace = -1;

        /// <summary>A mip's blur: how soft the horizon is, how much of the sky's gradient averages out, and the glow's power and its scale.</summary>
        struct Level
        {
            public float soft, average, power, norm, cutoff;
        }

        static Level[] levels;

        /// <summary>Show this sky in the reflections (once a frame, from Daylight.Apply): refilled only when it has changed enough.</summary>
        public static void Show(Sky sky)
        {
            // 64 pixels a side on Ultra, High and Balanced, 32 on Low (the Graphics setting's world detail, _WfDetail)
            int want = Shader.GetGlobalFloat(DETAIL) >= 0.5f ? 64 : 32;
            if (cube == null || size != want)
            {
                Make(want);
                FillAll(sky);
                return;
            }
            if (nextFace < 0)
            {
                float change = Change(sky, shown, out float cos);
                if (change < SMALL && cos > COS_SMALL) return;
                if (change > BIG || cos < COS_BIG)
                {
                    FillAll(sky);
                    return;
                }
                filling = sky;
                nextFace = 0;
            }
            else if (Change(sky, filling, out float cosNow) > BIG || cosNow < COS_BIG)
            {
                FillAll(sky);
                return;
            }
            FillFace(nextFace, filling);
            if (++nextFace < 6) return;
            Upload();
            shown = filling;
            nextFace = -1;
        }

        static void Make(int px)
        {
            // after the editor reloads its scripts the static is empty but the last cubemap is still bound: destroy that
            // one too, so a reload never leaves one behind
            if (cube == null && Shader.GetGlobalTexture(CUBE) is Cubemap old && old != null && old.name == "WareFlow sky")
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(old);
                else UnityEngine.Object.DestroyImmediate(old);
            }
            if (cube != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(cube);
                else UnityEngine.Object.DestroyImmediate(cube);
            }
            size = px;
            cube = new Cubemap(px, TextureFormat.RGBAHalf, true)
            {
                name = "WareFlow sky",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 0,
                hideFlags = HideFlags.HideAndDontSave,
            };
            mips = cube.mipmapCount;
            mipStart = new int[mips];
            levels = new Level[mips];
            faceLength = 0;
            for (int m = 0; m < mips; m++)
            {
                mipStart[m] = faceLength;
                int s = Math.Max(1, px >> m);
                faceLength += s * s * 4;
                levels[m] = LevelFor(m >= mips - 1 ? 1 : RoughnessOfMip(m));
            }
            data = new ushort[faceLength * 6];
            nextFace = -1;
            Shader.SetGlobalTexture(CUBE, cube);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = cube;
        }

        /// <summary>
        /// The perceptual roughness URP samples a mip at (PerceptualRoughnessToMipmapLevel: mip = r(1.7 − 0.7r)·6, solved
        /// for r). The last mip stands for the roughest whatever the size, since URP clamps to it.
        /// </summary>
        static float RoughnessOfMip(int m) => (1.7f - Mathf.Sqrt(Mathf.Max(0, 2.89f - 2.8f * m / 6f))) / 1.4f;

        static Level LevelFor(float pr)
        {
            float a = Mathf.Max(0.02f, pr * pr);
            // the glow on a mirror convolved with the surface's own lobe (a cosine power standing in for GGX: n ≈ 2/α² − 2)
            float lobe = Mathf.Max(0.5f, 2 / (a * a) - 2);
            float n = 1 / (1 / GLOW_POWER + 1 / lobe);
            return new Level
            {
                soft = 0.03f + 0.6f * pr * pr,
                average = pr * pr,
                power = n,
                norm = (n + 1) / (2 * Mathf.PI),
                // below this cosine the glow is under 1e-4 of its peak and skipped
                cutoff = Mathf.Exp(-9.2f / n),
            };
        }

        static void FillAll(Sky sky)
        {
            for (int f = 0; f < 6; f++) FillFace(f, sky);
            Upload();
            shown = sky;
            nextFace = -1;
        }

        static void Upload()
        {
            for (int f = 0; f < 6; f++)
                for (int m = 0; m < mips; m++)
                    cube.SetPixelData(data, m, (CubemapFace)f, f * faceLength + mipStart[m]);
            cube.Apply(false, false);
            Shader.SetGlobalFloat(ON, 1);
        }

        /// <summary>How far one sky is from another: the largest change in a colour (the glow counts a fifth), and the cosine between their suns.</summary>
        static float Change(in Sky a, in Sky b, out float cos)
        {
            cos = Vector3.Dot(a.towards, b.towards);
            float d = 0;
            d = Mathf.Max(d, Diff(a.zenith, b.zenith));
            d = Mathf.Max(d, Diff(a.horizon, b.horizon));
            d = Mathf.Max(d, Diff(a.ground, b.ground));
            d = Mathf.Max(d, 0.2f * Diff(a.glow, b.glow));
            return d;
        }

        static float Diff(Color a, Color b) => Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Max(Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b)));

        /// <summary>One face, every mip: each texel's direction (the cube-map convention), and the sky that way blurred for its mip.</summary>
        static void FillFace(int face, in Sky sky)
        {
            for (int m = 0; m < mips; m++)
            {
                int s = Math.Max(1, size >> m);
                var lv = levels[m];
                int o = face * faceLength + mipStart[m];
                float step = 2f / s;
                for (int row = 0; row < s; row++)
                {
                    float v = (row + 0.5f) * step - 1;
                    if (FLIP_ROWS) v = -v;
                    for (int col = 0; col < s; col++)
                    {
                        float u = (col + 0.5f) * step - 1;
                        var dir = FaceDir(face, u, v) * (1 / Mathf.Sqrt(1 + u * u + v * v));
                        Radiance(dir, sky, lv, out float r, out float g, out float b);
                        data[o++] = Half(r);
                        data[o++] = Half(g);
                        data[o++] = Half(b);
                        data[o++] = HALF_ONE;
                    }
                }
            }
        }

        /// <summary>
        /// The direction through a face at (u, v), each −1..1 across the face's columns and rows (the GPU's cube-map table:
        /// +x looks along (1, −v, −u), −x (−1, −v, u), +y (u, 1, v), −y (u, −1, −v), +z (u, −v, 1), −z (−u, −v, −1)).
        /// </summary>
        static Vector3 FaceDir(int face, float u, float v)
        {
            switch (face)
            {
                case 0: return new Vector3(1, -v, -u);
                case 1: return new Vector3(-1, -v, u);
                case 2: return new Vector3(u, 1, v);
                case 3: return new Vector3(u, -1, -v);
                case 4: return new Vector3(u, -v, 1);
                default: return new Vector3(-u, -v, -1);
            }
        }

        /// <summary>
        /// The sky seen along `d`: the horizon's colour rising to the zenith's (the rougher, the more it averages out), the
        /// ground's below lightening towards the horizon, the line between them softer the rougher, and the glow round the
        /// sun or the moon, normalised so it carries the same light at every blur.
        /// </summary>
        static void Radiance(Vector3 d, in Sky sky, in Level lv, out float r, out float g, out float b)
        {
            float y = d.y;
            float t = Mathf.Sqrt(Mathf.Max(0, y));
            t += (0.55f - t) * lv.average;
            float sr = sky.horizon.r + (sky.zenith.r - sky.horizon.r) * t;
            float sg = sky.horizon.g + (sky.zenith.g - sky.horizon.g) * t;
            float sb = sky.horizon.b + (sky.zenith.b - sky.horizon.b) * t;
            // the ground near the horizon takes a little of the horizon's light
            float near = 0.3f * (1 - Mathf.Clamp01(-y * 3));
            float gr = sky.ground.r + (sky.horizon.r - sky.ground.r) * near;
            float gg = sky.ground.g + (sky.horizon.g - sky.ground.g) * near;
            float gb = sky.ground.b + (sky.horizon.b - sky.ground.b) * near;
            float above = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-lv.soft, lv.soft, y));
            r = gr + (sr - gr) * above;
            g = gg + (sg - gg) * above;
            b = gb + (sb - gb) * above;
            float c = d.x * sky.towards.x + d.y * sky.towards.y + d.z * sky.towards.z;
            if (c > lv.cutoff)
            {
                float k = lv.norm * Mathf.Pow(c, lv.power);
                r += sky.glow.r * k;
                g += sky.glow.g * k;
                b += sky.glow.b * k;
            }
        }

        /// <summary>
        /// A colour channel as a half float (the cubemap's format), for the sky's values only: finite and not negative
        /// (anything under half's smallest normal goes to 0, anything past 60000 is held there), rounded to nearest.
        /// </summary>
        static ushort Half(float f)
        {
            if (!(f > 6.2e-5f)) return 0;
            if (f > 60000f) f = 60000f;
            uint bits = (uint)BitConverter.SingleToInt32Bits(f);
            uint exp = ((bits >> 23) & 0xff) - 127 + 15;
            uint mant = bits & 0x7fffff;
            uint h = (exp << 10) | (mant >> 13);
            if ((mant & 0x1000) != 0) h++;
            return (ushort)h;
        }
    }
}
