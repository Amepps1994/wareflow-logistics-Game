using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace WareFlow.Game.EditorTools
{
    /// <summary>
    /// Packs photo-scanned texture sets (Poly Haven and ambientCG, CC0) into the surface layers the game uses (SurfaceTextures), one PNG
    /// per set in Resources/Surfaces (named after the set; SurfaceTextures says which kind takes which), in the layer's
    /// own encoding:
    ///   R  the shade: the photo's luminance (in linear light, times a little of its ambient occlusion) over its own
    ///      blur (a high-pass: blotches wider than about a sixteenth of the tile go, so a big yard or lawn never shows the
    ///      tile repeating; the game's own tone variation does that scale), halved, so 0.5 leaves the part's colour as it
    ///      is (the part's vertex colour keeps the hue; the photo only shades it);
    ///   G  the gloss: 0.5 plus the photo's smoothness (1 - roughness) less its mean;
    ///   BA the normal map's x and y as they are (the OpenGL convention Unity uses).
    /// Each set's 2K maps are averaged down to 1024 texels (2 by 2 boxes); a set fetched at 1K is taken as it is. The downloads themselves stay outside the
    /// repository; only the packed layers (and their import settings) are kept.
    ///   Unity.exe -batchmode -quit -projectPath unity/WareFlow -executeMethod WareFlow.Game.EditorTools.SurfacePhotos.Pack
    ///     -surfaceSrc <folder with name_diff_2k.jpg, name_rough_2k.jpg, name_nor_gl_2k.jpg, name_ao_2k.jpg (or _1k)>
    /// </summary>
    public static class SurfacePhotos
    {
        /// <summary>The sets packed (SurfaceTextures' KINDS name the set each kind takes, and its size in the world).</summary>
        static readonly string[] SOURCES =
        {
            "concrete_floor_worn_001", "asphalt_04", "box_profile_metal_sheet", "rough_wood", "leafy_grass", "concrete_block_wall", "clean_pebbles",
            // ambientCG (CC0), its maps renamed to the names above use (Color -> diff, Roughness -> rough, NormalGL ->
            // nor_gl; its sets have no ambient-occlusion map, so none darkens them)
            "cardboard_004", "plastic_018b", "metal_028", "metal_038",
        };

        public const string OUT = "Assets/WareFlow/Resources/Surfaces";
        const int SIZE = 1024;
        /// <summary>How much of the ambient occlusion map darkens the shade (photo colour maps carry some already).</summary>
        const float AO_SHARE = 0.5f;

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        public static void Pack()
        {
            try
            {
                string src = Arg("-surfaceSrc");
                if (string.IsNullOrEmpty(src) || !Directory.Exists(src)) throw new ArgumentException("-surfaceSrc <folder> is needed");
                // only some of the sets (-surfaceSets a,b), so a new set is packed without fetching the others again
                string only = Arg("-surfaceSets");
                var sets = string.IsNullOrEmpty(only) ? SOURCES : Array.FindAll(SOURCES, s => Array.IndexOf(only.Split(','), s) >= 0);
                if (sets.Length == 0) throw new ArgumentException($"-surfaceSets names none of {string.Join(", ", SOURCES)}");
                Directory.CreateDirectory(OUT);
                foreach (var set in sets) PackOne(src, set);
                AssetDatabase.Refresh();
                foreach (var set in sets) Configure($"{OUT}/{set}.png");
                AssetDatabase.SaveAssets();
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        static Color32[] Load(string folder, string set, string map, out int w)
        {
            // the 2K maps where they were fetched, else the 1K ones (asphalt_04, kept within the download size agreed)
            string path = Path.Combine(folder, $"{set}_{map}_2k.jpg");
            if (!File.Exists(path)) path = Path.Combine(folder, $"{set}_{map}_1k.jpg");
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            if (!t.LoadImage(File.ReadAllBytes(path), false)) throw new InvalidDataException($"cannot read {path}");
            w = t.width;
            if (t.height != w) throw new InvalidDataException($"{path} is not square");
            var px = t.GetPixels32();
            UnityEngine.Object.DestroyImmediate(t);
            return px;
        }

        static float Linear(byte c)
        {
            float v = c / 255f;
            return v <= 0.04045f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f);
        }

        static void PackOne(string folder, string set)
        {
            var diff = Load(folder, set, "diff", out int w);
            var rough = Load(folder, set, "rough", out int wr);
            var nor = Load(folder, set, "nor_gl", out int wn);
            // a set without an ambient-occlusion map (ambientCG's) is taken as unoccluded
            int wa = w;
            Color32[] ao = null;
            if (File.Exists(Path.Combine(folder, $"{set}_ao_2k.jpg")) || File.Exists(Path.Combine(folder, $"{set}_ao_1k.jpg"))) ao = Load(folder, set, "ao", out wa);
            if (wr != w || wn != w || wa != w) throw new InvalidDataException($"{set}: maps of different sizes");
            int f = w / SIZE;
            if (f < 1 || w % SIZE != 0) throw new InvalidDataException($"{set}: {w} texels does not reduce to {SIZE}");
            int n = SIZE * SIZE;
            var shade = new float[n];
            var smooth = new float[n];
            var nx = new float[n];
            var ny = new float[n];
            double sumShade = 0, sumSmooth = 0;
            float inv = 1f / (f * f);
            for (int y = 0; y < SIZE; y++)
                for (int x = 0; x < SIZE; x++)
                {
                    float l = 0, s = 0, a = 0, u = 0, v = 0;
                    for (int dy = 0; dy < f; dy++)
                        for (int dx = 0; dx < f; dx++)
                        {
                            int i = (y * f + dy) * w + (x * f + dx);
                            var c = diff[i];
                            l += 0.2126f * Linear(c.r) + 0.7152f * Linear(c.g) + 0.0722f * Linear(c.b);
                            s += 1 - rough[i].r / 255f;
                            a += ao != null ? ao[i].r / 255f : 1;
                            u += nor[i].r / 255f * 2 - 1;
                            v += nor[i].g / 255f * 2 - 1;
                        }
                    int o = y * SIZE + x;
                    shade[o] = l * inv * Mathf.Lerp(1, a * inv, AO_SHARE);
                    smooth[o] = s * inv;
                    nx[o] = u * inv;
                    ny[o] = v * inv;
                    sumShade += shade[o];
                    sumSmooth += smooth[o];
                }
            // the high-pass: each texel over the mean round it (two box blurs, wrapping, a sixteenth of the tile wide)
            var blur = BoxBlur(BoxBlur(shade, SIZE / 32), SIZE / 32);
            sumShade = 0;
            for (int i = 0; i < n; i++)
            {
                shade[i] = shade[i] / Mathf.Max(1e-5f, blur[i]);
                sumShade += shade[i];
            }
            float meanShade = (float)(sumShade / n), meanSmooth = (float)(sumSmooth / n);
            var outPx = new Color32[n];
            for (int i = 0; i < n; i++)
            {
                byte B(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
                outPx[i] = new Color32(B(shade[i] / Mathf.Max(1e-4f, meanShade) * 0.5f), B(0.5f + smooth[i] - meanSmooth), B(nx[i] * 0.5f + 0.5f), B(ny[i] * 0.5f + 0.5f));
            }
            var tex = new Texture2D(SIZE, SIZE, TextureFormat.RGBA32, false, true);
            tex.SetPixels32(outPx);
            tex.Apply(false);
            File.WriteAllBytes($"{OUT}/{set}.png", tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            Debug.Log($"WareFlow surface photo: {set} ({w} -> {SIZE} texels; mean shade {meanShade:0.000}, mean smoothness {meanSmooth:0.000}).");
        }

        /// <summary>A box blur of a square image of SIZE texels, r texels either way, wrapping at the edges (rows then columns).</summary>
        static float[] BoxBlur(float[] src, int r)
        {
            int n = SIZE;
            var tmp = new float[n * n];
            var dst = new float[n * n];
            float inv = 1f / (2 * r + 1);
            for (int y = 0; y < n; y++)
            {
                float sum = 0;
                for (int k = -r; k <= r; k++) sum += src[y * n + ((k % n) + n) % n];
                for (int x = 0; x < n; x++)
                {
                    tmp[y * n + x] = sum * inv;
                    sum += src[y * n + (x + r + 1) % n] - src[y * n + ((x - r) % n + n) % n];
                }
            }
            for (int x = 0; x < n; x++)
            {
                float sum = 0;
                for (int k = -r; k <= r; k++) sum += tmp[(((k % n) + n) % n) * n + x];
                for (int y = 0; y < n; y++)
                {
                    dst[y * n + x] = sum * inv;
                    sum += tmp[((y + r + 1) % n) * n + x] - tmp[(((y - r) % n + n) % n) * n + x];
                }
            }
            return dst;
        }

        /// <summary>
        /// A packed layer imported as data: linear, mipmapped, repeating, compressed at high quality (BC7 on PCs, a quarter of
        /// the uncompressed size with its normals intact; uncompressed, the seven layers added 37 MB to the player).
        /// </summary>
        static void Configure(string path)
        {
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null)
            {
                Debug.LogWarning($"WareFlow surface photo: no importer for {path}");
                return;
            }
            imp.textureType = TextureImporterType.Default;
            imp.sRGBTexture = false;
            imp.alphaSource = TextureImporterAlphaSource.FromInput;
            imp.alphaIsTransparency = false;
            imp.mipmapEnabled = true;
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.filterMode = FilterMode.Trilinear;
            imp.anisoLevel = 4;
            imp.maxTextureSize = SIZE;
            imp.textureCompression = TextureImporterCompression.CompressedHQ;
            imp.isReadable = false;
            imp.SaveAndReimport();
        }
    }
}
