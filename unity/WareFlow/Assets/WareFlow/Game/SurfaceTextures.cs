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
    /// The textures are 512 texels a side on Ultra and High, 256 on Balanced, none on Low (about 22 MB and 5.6 MB of video
    /// memory with mips). A render texture can be lost (a device reset), so <see cref="Tick"/> draws it again if so.
    /// </summary>
    public static class SurfaceTextures
    {
        struct Kind
        {
            public float tile, albedo, normal, gloss, smooth, metal, seed, dirt, macro, puddle;
        }

        static Kind K(float tile, float smooth, float metal = 0, bool seed = false, float dirt = 0, float macro = 0, float puddle = 0,
            float albedo = 1, float normal = 1, float gloss = 1) => new Kind
        {
            tile = tile, albedo = albedo, normal = normal, gloss = gloss, smooth = smooth, metal = metal, seed = seed ? 1 : 0, dirt = dirt,
            macro = macro, puddle = puddle,
        };

        /// <summary>Each kind's tile (metres a repeat), own smoothness and metalness, per-part seed, foot grime, tone variation and puddles (Surface's order).</summary>
        static readonly Kind[] KINDS =
        {
            K(1, -1),                                                       // None (never sampled)
            K(4, 0.3f, dirt: 0.5f, macro: 0.5f, puddle: 0.7f),              // Concrete
            K(2.5f, 0.2f, dirt: 0.3f, macro: 1, puddle: 1),                 // Asphalt
            K(2, 0.45f, dirt: 1, macro: 0.6f),                              // Cladding
            K(4, 0.32f, macro: 1),                                          // Roof
            K(1, 0.5f, seed: true, dirt: 0.5f, macro: 0.3f),                // Paint
            K(0.5f, 0.12f, seed: true),                                     // Rubber
            K(1.2f, 0.2f, seed: true, dirt: 0.3f),                          // Wood
            K(0.6f, 0.1f, seed: true),                                      // Cardboard
            K(0.8f, 0.55f, seed: true),                                     // Plastic
            K(2, 0.92f, seed: true, normal: 0),                             // Glass
            K(1, 0.55f, metal: 0.8f, seed: true, dirt: 0.4f),               // Metal
            K(1.5f, 0.15f, macro: 1),                                       // Grass
            K(0.25f, 0.08f, seed: true),                                    // Fabric
            K(1.8f, 0.18f, dirt: 0.8f, macro: 0.6f),                        // Masonry
            K(1.5f, 0.12f, macro: 0.6f, puddle: 0.4f),                      // Gravel
            K(3, 0.35f, puddle: 0.5f),                                      // Marking
        };

        static readonly int TEX = Shader.PropertyToID("_WfSurfTex"), ON = Shader.PropertyToID("_WfSurfOn"), AMOUNT = Shader.PropertyToID("_WfSurfAmount");
        static readonly int A = Shader.PropertyToID("_WfSurfA"), B = Shader.PropertyToID("_WfSurfB"), C = Shader.PropertyToID("_WfSurfC");
        static readonly int BAKE_KIND = Shader.PropertyToID("_WfBakeKind"), BAKE_SIZE = Shader.PropertyToID("_WfBakeSize"), BAKE_TILE = Shader.PropertyToID("_WfBakeTile");

        static RenderTexture array;
        static Material bake;
        static int size, level;
        static readonly Vector4[] a = new Vector4[Surfaces.COUNT], b = new Vector4[Surfaces.COUNT], c = new Vector4[Surfaces.COUNT];

        /// <summary>The detail's size for the Graphics setting's world detail (GraphicsQuality.Preset.detail): 2 → 512, 1 → 256, 0 → none.</summary>
        public static int SizeFor(int detail) => detail >= 2 ? 512 : detail == 1 ? 256 : 0;

        /// <summary>Draw the detail for a world detail level (0 turns it off) and hand it to the shaders; nothing is redrawn if it is already there.</summary>
        public static void Apply(int detail)
        {
            level = detail;
            int want = SizeFor(detail);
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
            Shader.SetGlobalFloat(ON, 1);
            Shader.SetGlobalFloat(AMOUNT, 1);
        }

        /// <summary>Once a frame (WorldView): draws the layers again if the render texture was lost.</summary>
        public static void Tick()
        {
            if (array != null && !array.IsCreated()) Apply(level);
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
            cb.GenerateMips(array);
            Graphics.ExecuteCommandBuffer(cb);
            cb.Release();

            for (int k = 0; k < Surfaces.COUNT; k++)
            {
                var d = KINDS[k];
                a[k] = new Vector4(1 / d.tile, d.albedo, d.normal, d.gloss);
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
