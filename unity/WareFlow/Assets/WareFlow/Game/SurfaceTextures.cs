using UnityEngine;
using UnityEngine.Rendering;

namespace WareFlow.Game
{
    /// <summary>
    /// The surface detail VertexLit lays over every part with a kind (Surface.cs): a texture array with a layer per kind,
    /// drawn on the GPU when the game starts (Shaders/SurfaceBake.shader, through the Resources material
    /// WareFlowSurfaceBake), with its mips, and each kind's settings as shader globals:
    ///   _WfSurfTex         the layers (albedo shade, gloss, normal x and y; see SurfaceBake.shader);
    ///   _WfSurfA[kind]     1 / the tile (m), how much of the layer's albedo, normal and gloss to use;
    ///   _WfSurfB[kind]     the kind's own smoothness (for materials that take it, VertexLit's _KindGloss), its
    ///                      metalness, whether each part shifts the pattern by its own seed (small things, so two like
    ///                      cartons differ), and the grime at the foot of its walls;
    ///   _WfSurfC[kind]     the layer's mean albedo and gloss codes (read back from its smallest mip, so the detail never
    ///                      shifts a part's average colour), the large-scale tone variation, and how readily rain pools;
    ///   _WfSurfOn          0 when the Graphics setting draws no detail (Low), 1 otherwise; _WfSurfAmount its strength.
    /// Where the game has a photo-scanned layer for a kind (Resources/Surfaces/&lt;set&gt;.png: CC0 sets from Poly Haven and ambientCG,
    /// packed by the editor's SurfacePhotos in the same encoding), it is copied over the drawn one, and the kind's tile is
    /// the photo's real size. The layers are 1024 texels a side on Ultra, 512 on High, 256 on Balanced and none on Low
    /// (about 95, 24 and 6 MB of video memory with mips). A render texture can be lost (a device reset), so
    /// <see cref="Tick"/> draws it again if so; the photos are let go a few frames after they were copied.
    /// </summary>
    public static class SurfaceTextures
    {
        struct Kind
        {
            public float tile, albedo, normal, gloss, smooth, metal, seed, dirt, macro, puddle;
            /// <summary>The photo layer's size in the world (m), its albedo and normal strength; 0: no photo for this kind.</summary>
            public float photo, photoAlbedo, photoNormal;
            /// <summary>The photo set (Resources/Surfaces/&lt;set&gt;.png), when photo is above 0.</summary>
            public string photoSet;
        }

        static Kind K(float tile, float smooth, float metal = 0, bool seed = false, float dirt = 0, float macro = 0, float puddle = 0,
            float albedo = 1, float normal = 1, float gloss = 1, string photoSet = null, float photo = 0, float photoAlbedo = 1, float photoNormal = 1) => new Kind
        {
            tile = tile, albedo = albedo, normal = normal, gloss = gloss, smooth = smooth, metal = metal, seed = seed ? 1 : 0, dirt = dirt,
            macro = macro, puddle = puddle, photoSet = photoSet, photo = photoSet != null ? photo : 0, photoAlbedo = photoAlbedo, photoNormal = photoNormal,
        };

        /// <summary>Each kind's tile (metres a repeat), own smoothness and metalness, per-part seed, foot grime, tone variation and puddles (Surface's order).</summary>
        static readonly Kind[] KINDS =
        {
            K(1, -1),                                                       // None (never sampled)
            K(4, 0.3f, dirt: 0.5f, macro: 0.9f, puddle: 0.7f, photoSet: "concrete_floor_worn_001", photo: 3), // Concrete
            K(2.5f, 0.2f, dirt: 0.3f, macro: 1, puddle: 1, photoSet: "asphalt_04", photo: 4.04f), // Asphalt
            K(2, 0.45f, dirt: 1, macro: 0.6f, photoSet: "box_profile_metal_sheet", photo: 2), // Cladding
            K(4, 0.32f, macro: 1, photoSet: "box_profile_metal_sheet", photo: 2),  // Roof
            K(1, 0.5f, seed: true, dirt: 0.5f, macro: 0.3f, photoSet: "metal_028", photo: 1), // Paint (powder-coated steel)
            K(0.5f, 0.12f, seed: true),                                     // Rubber
            K(1.2f, 0.2f, seed: true, dirt: 0.3f, photoSet: "rough_wood", photo: 0.5f), // Wood
            K(0.6f, 0.1f, seed: true, photoSet: "cardboard_004", photo: 0.5f), // Cardboard
            K(0.8f, 0.55f, seed: true, photoSet: "plastic_018b", photo: 1), // Plastic
            K(2, 0.92f, seed: true, normal: 0),                             // Glass
            K(1, 0.55f, metal: 0.8f, seed: true, dirt: 0.4f, photoSet: "metal_038", photo: 0.8f), // Metal (galvanised)
            K(1.5f, 0.15f, macro: 1, photoSet: "leafy_grass", photo: 2),           // Grass
            K(0.25f, 0.08f, seed: true),                                    // Fabric
            K(1.8f, 0.18f, dirt: 0.8f, macro: 0.6f, photoSet: "concrete_block_wall", photo: 2), // Masonry
            K(1.5f, 0.12f, macro: 0.6f, puddle: 0.4f, photoSet: "clean_pebbles", photo: 2), // Gravel
            K(3, 0.35f, puddle: 0.5f),                                      // Marking
        };

        static readonly int TEX = Shader.PropertyToID("_WfSurfTex"), ON = Shader.PropertyToID("_WfSurfOn"), AMOUNT = Shader.PropertyToID("_WfSurfAmount");
        static readonly int A = Shader.PropertyToID("_WfSurfA"), B = Shader.PropertyToID("_WfSurfB"), C = Shader.PropertyToID("_WfSurfC");
        static readonly int BAKE_KIND = Shader.PropertyToID("_WfBakeKind"), BAKE_SIZE = Shader.PropertyToID("_WfBakeSize"), BAKE_TILE = Shader.PropertyToID("_WfBakeTile");

        static RenderTexture array;
        static Material bake;
        static int size, level;
        static readonly int BAKE_SOURCE = Shader.PropertyToID("_WfBakeSource"), BAKE_LOD = Shader.PropertyToID("_WfBakeLod");
        /// <summary>The photos copied in the last bake, let go once the GPU has surely drawn them (a few frames on).</summary>
        static readonly System.Collections.Generic.List<Texture2D> photos = new System.Collections.Generic.List<Texture2D>();
        static int photosAt;
        static readonly Vector4[] a = new Vector4[Surfaces.COUNT], b = new Vector4[Surfaces.COUNT], c = new Vector4[Surfaces.COUNT];

        /// <summary>Draw the detail at this many texels a side (GraphicsQuality.Preset.surface; 0 turns it off) and hand it to the shaders; nothing is redrawn if it is already there.</summary>
        public static void Apply(int texels)
        {
            level = texels;
            int want = texels >= 1024 ? 1024 : texels >= 512 ? 512 : texels >= 256 ? 256 : 0;
            if (want == 0 || !SystemInfo.supports2DArrayTextures)
            {
                Shader.SetGlobalFloat(ON, 0);
                // Low gives the video memory back (integrated graphics share it with everything else)
                if (array != null)
                {
                    array.Release();
                    if (Application.isPlaying) Object.Destroy(array);
                    else Object.DestroyImmediate(array);
                    array = null;
                    size = 0;
                }
                return;
            }
            if (array == null || size != want || !array.IsCreated()) Bake(want);
            if (array == null)
            {
                Shader.SetGlobalFloat(ON, 0);
                return;
            }
            Shader.SetGlobalTexture(NOISE, Noise());
            Shader.SetGlobalFloat(ON, 1);
            Shader.SetGlobalFloat(AMOUNT, 1);
        }

        static readonly int NOISE = Shader.PropertyToID("_WfNoiseTex");
        /// <summary>The noise lattice's cells a side (it repeats after this many, some kilometres at the scales the shader uses it).</summary>
        public const int NOISE_CELLS = 256;
        static Texture2D noise;

        /// <summary>
        /// A random value at each corner of a lattice, two of them (R, G), for VertexLit's smooth noise: one bilinear read
        /// between four corners with the smoothstep folded into its coordinate (WfNoise) gives the same value noise its
        /// large tone variation and puddles used to work out from eight hashes a pixel. Made once, on the CPU.
        /// </summary>
        static Texture2D Noise()
        {
            if (noise != null) return noise;
            noise = new Texture2D(NOISE_CELLS, NOISE_CELLS, TextureFormat.RG16, false, true)
            {
                name = "WareFlow noise lattice", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, anisoLevel = 0, hideFlags = HideFlags.DontSave,
            };
            var px = new Color32[NOISE_CELLS * NOISE_CELLS];
            for (int y = 0; y < NOISE_CELLS; y++)
                for (int x = 0; x < NOISE_CELLS; x++)
                    px[y * NOISE_CELLS + x] = new Color32((byte)(Hash(x, y) * 255.99f), (byte)(Hash(x + 57.3f, y + 113.9f) * 255.99f), 0, 255);
            noise.SetPixels32(px);
            noise.Apply(false, true);
            return noise;
        }

        /// <summary>The shader's hash of a lattice point (Dave Hoskins' hash12), to [0, 1).</summary>
        static float Hash(float qx, float qy)
        {
            static float Frac(float v) => v - Mathf.Floor(v);
            float x = Frac(qx * 0.1031f), y = Frac(qy * 0.1031f), z = Frac(qx * 0.1031f);
            float d = x * (y + 33.33f) + y * (z + 33.33f) + z * (x + 33.33f);
            x += d;
            y += d;
            z += d;
            return Frac((x + y) * z);
        }

        /// <summary>The bench's switch (BenchPasses' surfaniso): the layers' anisotropic filtering at this level, to measure its cost.</summary>
        internal static void BenchAniso(int level)
        {
            if (array != null) array.anisoLevel = level;
        }

        /// <summary>Once a frame (WorldView): draws the layers again if the render texture was lost.</summary>
        public static void Tick()
        {
            if (array != null && !array.IsCreated()) Apply(level);
            if (photos.Count > 0 && Time.frameCount > photosAt + 3)
            {
                foreach (var t in photos) if (t != null) Resources.UnloadAsset(t);
                photos.Clear();
            }
        }

        static void Bake(int px)
        {
            if (bake == null)
            {
                var source = Resources.Load<Material>("WareFlowSurfaceBake");
                if (source == null || source.shader == null || !source.shader.isSupported)
                {
                    Debug.LogWarning("WareFlow: no surface bake material in Resources; drawing surfaces without detail.");
                    return;
                }
                bake = new Material(source) { name = "WareFlow surface bake", hideFlags = HideFlags.DontSave };
            }
            if (array != null)
            {
                array.Release();
                if (Application.isPlaying) Object.Destroy(array);
                else Object.DestroyImmediate(array);
            }
            size = px;
            array = new RenderTexture(px, px, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                name = "WareFlow surface detail",
                dimension = TextureDimension.Tex2DArray,
                volumeDepth = Surfaces.COUNT,
                useMipMap = true,
                autoGenerateMips = false,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                // (4: the camera looks down at 50°, so the ground is never seen at the grazing angles 8 or 16 would pay for)
                anisoLevel = 4,
                hideFlags = HideFlags.DontSave,
            };
            array.Create();

            var cb = new CommandBuffer { name = "WareFlow surface bake" };
            // every layer neutral first (None, and any kind the shader does not know)
            cb.SetRenderTarget(array, 0, CubemapFace.Unknown, -1);
            cb.ClearRenderTarget(false, true, new Color(0.5f, 0.5f, 0.5f, 0.5f));
            cb.SetGlobalFloat(BAKE_SIZE, px);
            for (int k = 1; k < Surfaces.COUNT; k++)
            {
                cb.SetRenderTarget(array, 0, CubemapFace.Unknown, k);
                cb.SetGlobalFloat(BAKE_KIND, k);
                cb.SetGlobalFloat(BAKE_TILE, KINDS[k].tile);
                cb.DrawProcedural(Matrix4x4.identity, bake, 0, MeshTopology.Triangles, 3);
            }
            // the photo-scanned layers over the drawn ones, at the mip of the array's size
            var photoKinds = new bool[Surfaces.COUNT];
            for (int k = 1; k < Surfaces.COUNT; k++)
            {
                if (KINDS[k].photo <= 0) continue;
                var tex = Resources.Load<Texture2D>("Surfaces/" + KINDS[k].photoSet);
                if (tex == null) continue;
                photoKinds[k] = true;
                photos.Add(tex);
                cb.SetRenderTarget(array, 0, CubemapFace.Unknown, k);
                cb.SetGlobalTexture(BAKE_SOURCE, tex);
                cb.SetGlobalFloat(BAKE_LOD, Mathf.Max(0, Mathf.Log(tex.width / (float)px, 2)));
                cb.DrawProcedural(Matrix4x4.identity, bake, 1, MeshTopology.Triangles, 3);
            }
            photosAt = Time.frameCount;
            cb.GenerateMips(array);
            Graphics.ExecuteCommandBuffer(cb);
            cb.Release();

            for (int k = 0; k < Surfaces.COUNT; k++)
            {
                var d = KINDS[k];
                a[k] = photoKinds[k] ? new Vector4(1 / d.photo, d.albedo * d.photoAlbedo, d.normal * d.photoNormal, d.gloss) : new Vector4(1 / d.tile, d.albedo, d.normal, d.gloss);
                b[k] = new Vector4(d.smooth, d.metal, d.seed, d.dirt);
                c[k] = new Vector4(0.5f, 0.5f, d.macro, d.puddle);
            }
            Shader.SetGlobalTexture(TEX, array);
            Shader.SetGlobalVectorArray(A, a);
            Shader.SetGlobalVectorArray(B, b);
            Shader.SetGlobalVectorArray(C, c);
            ReadMeans();
        }

        /// <summary>Each layer's mean albedo and gloss codes from its 1×1 mip, so the shader can keep a part's average colour as chosen.</summary>
        static void ReadMeans()
        {
            if (!SystemInfo.supportsAsyncGPUReadback || array == null) return;
            var tex = array;
            int last = tex.mipmapCount - 1;
            AsyncGPUReadback.Request(tex, last, 0, 1, 0, 1, 0, Surfaces.COUNT, TextureFormat.RGBA32, req =>
            {
                if (req.hasError || tex != array) return;
                var log = new System.Text.StringBuilder("WareFlow surface detail: ");
                log.Append($"{size} px, layer means (albedo, gloss)");
                for (int k = 1; k < Surfaces.COUNT && k < req.layerCount; k++)
                {
                    var px = req.GetData<Color32>(k);
                    if (px.Length == 0) continue;
                    float r = px[0].r / 255f, g = px[0].g / 255f;
                    // a layer that came out empty (a failed draw) keeps the neutral 0.5
                    if (r > 0.05f) c[k].x = r;
                    if (g > 0.05f) c[k].y = g;
                    log.Append($" {(Surface)k} {r:0.000}/{g:0.000}");
                }
                Shader.SetGlobalVectorArray(C, c);
                Debug.Log(log.ToString());
            });
        }
    }
}
