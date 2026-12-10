using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace WareFlow.Game
{
    /// <summary>
    /// The Graphics setting's presets (the original's `render/graphics.ts`): how sharp the world is drawn, how far and
    /// fine its shadows are, how much ambient occlusion, which anti-aliasing, whether lamps glow at night (bloom) and
    /// whether the ground carries its concrete and grain (with the floor's and yard's wear decals). Low suits integrated
    /// graphics and older laptops. With an upscaler on, the Render scale setting draws the world at a share of the
    /// display's resolution and the Upscaling setting's upscaler scales it up (UpscalerChoice: NVIDIA DLSS, AMD FSR 2,
    /// Unity STP or AMD FSR 1, all URP's own, in its post-processing passes, which is why the camera keeps
    /// post-processing on; the temporal ones, DLSS, FSR 2 and STP, also take the place of MSAA).
    ///
    /// Two kinds of setting, applied two ways:
    ///  - the render pipeline's (resolution, upscaler, MSAA, the shadow map, its distance and cascades) go on a copy of
    ///    the project's URP asset made at start, in a player build only: the editor's own asset and quality settings are
    ///    never changed (a batch run of pictures would otherwise save them). The copy's shadows follow the camera
    ///    (FitShadows, every frame from WorldView);
    ///  - the scene's (the camera's renderer, which carries the preset's ambient occlusion, its post-processing,
    ///    anti-aliasing and dithering, the sun's soft-shadow filter, and the post look's Volume: PostStack) go on the
    ///    camera and the light, in the editor's play mode too, so HudShot's pictures show the High look.
    /// The editor's URP asset is itself set up as High at the opening view (two cascades, the High renderer first).
    /// </summary>
    public static class GraphicsQuality
    {
        public struct Preset
        {
            /// <summary>Resolution as a share of the display's (before any upscaling).</summary>
            public float scale;
            public bool shadows;
            public int shadowMap;
            /// <summary>
            /// The farthest shadows are drawn (m), with the camera zoomed right out: nearer views draw them only as far as
            /// the top of the screen needs (<see cref="FitShadows"/>), so the map's texels go where the view is.
            /// </summary>
            public float shadowDistance;
            /// <summary>How many shadow cascades the view's depth is split into (the nearest drawn sharpest): 3, 2, 1, or 0 without shadows.</summary>
            public int cascades;
            /// <summary>The sun's soft-shadow filter: High 7×7, Medium 5×5, Low 4 taps (the original's shadow radius 5, 3.5 and 2).</summary>
            public SoftShadowQuality softShadows;
            /// <summary>
            /// Multisampling: 4 on Ultra, 2 on High (none on integrated graphics for either: <see cref="ForThisGpu"/>), none on Balanced
            /// and Low. Without it the Ultra, High and Balanced renderers prime the depth (their depth priming is Auto, and
            /// URP primes only without MSAA): the depth-and-normals pass the ambient occlusion draws first stands as the
            /// depth, and the opaque pass shades each pixel once, where it shaded every surface behind it too. The world's
            /// shader is heavy (surface detail, weather, sky), so on the Intel GPU that was about a quarter of High's frame.
            /// </summary>
            public int msaa;
            /// <summary>Anti-aliasing in post-processing, for the presets without MSAA: SMAA on Balanced and on High on integrated graphics, FXAA on Low.</summary>
            public AntialiasingMode antialiasing;
            public AntialiasingQuality antialiasingQuality;
            /// <summary>
            /// The camera's renderer, by name, in the URP asset's list: each carries the preset's ambient occlusion (full
            /// resolution on Ultra, half on High and, with fewer samples, Balanced; none on Low, which also skips the
            /// depth-normals prepass the occlusion needs). The URP asset's own default renderer is High's.
            /// </summary>
            public string renderer;
            /// <summary>The post look in Resources (PostStack: its bloom catches lamps, windows and signs at night); null for none (Low).</summary>
            public string post;
            /// <summary>URP's screen-space reflections (PostStack): 2 always (Ultra), 1 only while the ground is wet (High), 0 never.</summary>
            public int reflections;
            /// <summary>
            /// Real lights for the lamps after dark (WorldNight): 2 every lamp, the hall's high-bay lamps too (Ultra); 1 the
            /// yard's lamps and the dock floodlights (High); 0 none, the lamplight drawn as pools on the ground alone.
            /// Changing it rebuilds the static world (WorldView.StaticKey).
            /// </summary>
            public int lamps;
            /// <summary>The surface detail's texels a side (SurfaceTextures): 1024 Ultra, 512 High, 256 Balanced, 0 none (Low).</summary>
            public int surface;
            /// <summary>8-bit dithering of the final picture, against banding in night skies and fog.</summary>
            public bool dithering;
            /// <summary>Concrete slabs and grain on the ground, and the wear decals over it.</summary>
            public bool groundTexture;
            public int anisotropy;
            /// <summary>
            /// How much fine geometry the world is built with: 2 (Ultra, High) chamfered edges and the finest detail, 1
            /// (Balanced) plainer shapes, 0 (Low) the plainest, for integrated graphics. Changing it rebuilds the static
            /// world once (WorldView.StaticKey); shaders read it as the global _WfDetail.
            /// </summary>
            public int detail;
            /// <summary>The sky's occlusion over the site (WorldSkyOcclusion): aisles, the floor under shelves, the yard by walls take less of the sky's light.</summary>
            public bool skyOcclusion;
        }

        /// <summary>The renderer each preset draws with (Assets/Settings, listed in PC_RPAsset).</summary>
        public const string RENDERER_ULTRA = "PC_Renderer_Ultra", RENDERER_HIGH = "PC_Renderer", RENDERER_BALANCED = "PC_Renderer_Balanced", RENDERER_LOW = "PC_Renderer_Low";

        public static Preset Of(string quality)
        {
            switch (quality)
            {
                case "ultra":
                    return new Preset
                    {
                        scale = 1, shadows = true, shadowMap = 4096, shadowDistance = 340, cascades = 3, softShadows = SoftShadowQuality.High, msaa = 4,
                        antialiasing = AntialiasingMode.None, antialiasingQuality = AntialiasingQuality.High, renderer = RENDERER_ULTRA, post = "WareFlowPostUltra",
                        dithering = true, groundTexture = true, anisotropy = 16, detail = 2, reflections = 2, lamps = 2, surface = 1024, skyOcclusion = true,
                    };
                case "balanced":
                    return new Preset
                    {
                        scale = 1, shadows = true, shadowMap = 1024, shadowDistance = 300, cascades = 1, softShadows = SoftShadowQuality.Low, msaa = 1,
                        antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing, antialiasingQuality = AntialiasingQuality.Medium, renderer = RENDERER_BALANCED,
                        post = "WareFlowPostBalanced", dithering = true, groundTexture = true, anisotropy = 2, detail = 1, surface = 256, skyOcclusion = true,
                    };
                case "low":
                    return new Preset
                    {
                        scale = 0.85f, shadows = false, shadowMap = 1024, shadowDistance = 0, cascades = 0, softShadows = SoftShadowQuality.Low, msaa = 1,
                        antialiasing = AntialiasingMode.FastApproximateAntialiasing, antialiasingQuality = AntialiasingQuality.High, renderer = RENDERER_LOW, post = null,
                        dithering = false, groundTexture = false, anisotropy = 1, detail = 0,
                    };
                default:
                    return new Preset
                    {
                        // (on integrated graphics without MSAA, so the renderer primes the depth: ForThisGpu)
                        scale = 1, shadows = true, shadowMap = 2048, shadowDistance = 300, cascades = 2, softShadows = SoftShadowQuality.Medium, msaa = 2,
                        antialiasing = AntialiasingMode.None, antialiasingQuality = AntialiasingQuality.High, renderer = RENDERER_HIGH, post = "WareFlowPost",
                        dithering = true, groundTexture = true, anisotropy = 8, detail = 2, reflections = 1, lamps = 1, surface = 512, skyOcclusion = true,
                    };
            }
        }

        /// <summary>
        /// The preset as this GPU draws it: as it is, but High and Ultra on integrated graphics smooth their edges in post-processing
        /// instead of multisampling (<see cref="INTEGRATED_HIGH_AA"/>), so the renderer primes the depth (Preset.msaa): on the
        /// Intel GPU that made High about 28 % faster than 2.3.0 at the bench's 15:00 and 40 % at 22:00 in rain (runs
        /// interleaved with 2.3.0's, 10 November 2026). Ultra followed in the 2.10 audit (backlog INTEL-ULTRA): with SMAA for its
        /// 4× MSAA, Ultra on the Intel GPU runs about 10 % faster (46.5 → 50.9 fps at the bench's 15:00, 41.2 → 45.5 at 22:00 in
        /// rain, 39.3 → 43.3 on the busy site: 2.9.0 against the 2.10 RC, interleaved A B B A, 10 December 2026; an earlier
        /// 44 → 83 was measured on a frame that drew almost nothing, see PrimeDepth); everything else Ultra draws stays. A
        /// `-wareflowAntialiasing taa|smaa|fxaa|none|msaa2|msaa4` on the
        /// command line sets the anti-aliasing for any preset, for pictures and the bench.
        /// </summary>
        public static Preset ForThisGpu(Preset p)
        {
            if ((p.renderer == RENDERER_HIGH || p.renderer == RENDERER_ULTRA) && Integrated)
            {
                p.msaa = 1;
                p.antialiasing = INTEGRATED_HIGH_AA;
            }
            string forced = BenchRun.Arg("-wareflowAntialiasing");
            switch (forced)
            {
                case "taa": p.msaa = 1; p.antialiasing = AntialiasingMode.TemporalAntiAliasing; break;
                case "smaa": p.msaa = 1; p.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing; p.antialiasingQuality = AntialiasingQuality.High; break;
                case "fxaa": p.msaa = 1; p.antialiasing = AntialiasingMode.FastApproximateAntialiasing; break;
                case "none": p.msaa = 1; p.antialiasing = AntialiasingMode.None; break;
                case "msaa2": p.msaa = 2; p.antialiasing = AntialiasingMode.None; break;
                case "msaa4": p.msaa = 4; p.antialiasing = AntialiasingMode.None; break;
            }
            return p;
        }

        /// <summary>
        /// High's anti-aliasing on integrated graphics (<see cref="ForThisGpu"/>): SMAA at high quality. On the Intel GPU
        /// (High, 15:00) it cost about 1 ms where URP's temporal anti-aliasing cost about 3.5, as much as the multisampling
        /// it replaces; the temporal one looked smoother on fine lines but would have given the gain back.
        /// </summary>
        public const AntialiasingMode INTEGRATED_HIGH_AA = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        /// <summary>URP's contrast-adaptive sharpening after temporal anti-aliasing (0..1).</summary>
        const float TAA_SHARPENING = 0.3f;

        /// <summary>The Graphics setting now as this GPU draws it (<see cref="ForThisGpu"/>).</summary>
        public static Preset Now => ForThisGpu(Of(GameSettings.Graphics));

        static UniversalRenderPipelineAsset copy;

        /// <summary>The world detail of the Graphics setting now (see <see cref="Preset.detail"/>).</summary>
        public static int Detail => Of(GameSettings.Graphics).detail;

        /// <summary>Whether the Graphics setting now draws the sky's occlusion (see <see cref="Preset.skyOcclusion"/>).</summary>
        public static bool SkyOcclusion => Of(GameSettings.Graphics).skyOcclusion;

        /// <summary>The surface detail's texels a side for the Graphics setting now (see <see cref="Preset.surface"/>).</summary>
        public static int SurfaceSize => Of(GameSettings.Graphics).surface;

        /// <summary>
        /// The lamps' real lights for the Graphics setting now (see <see cref="Preset.lamps"/>). On integrated graphics High
        /// keeps the painted pools instead (Andrew, 2026-11-09: the real lights cost the Intel GPU about a third of its frame
        /// rate at night on High); Ultra still lights every lamp there.
        /// </summary>
        public static int Lamps
        {
            get
            {
                var p = Of(GameSettings.Graphics);
                return p.lamps == 1 && Integrated ? 0 : p.lamps;
            }
        }

        /// <summary>
        /// When the screen-space reflections run for the Graphics setting now (see <see cref="Preset.reflections"/>). On
        /// integrated graphics High runs none: in the rain they cost the Intel GPU about 2 ms a frame (the bench's 22:00 is in rain:
        /// High 67 fps with them, 78 without, 2.2.0 98), most of what High lost there; Ultra still reflects. (Round 5 tried
        /// High reflecting at all times on dedicated cards, for the hall's sealed floor: on the dry floor it showed nothing a
        /// picture could tell apart, so High still reflects only in the wet.)
        /// </summary>
        public static int Reflections
        {
            get
            {
                var p = Of(GameSettings.Graphics);
                return p.reflections == 1 && Integrated ? 0 : p.reflections;
            }
        }

        /// <summary>
        /// Whether the shader draws its finer shading (see Apply): Balanced and up, not on integrated graphics. A
        /// `-wareflowFine 1` or `0` on the command line forces it, for the bench and pictures.
        /// </summary>
        public static bool Fine
        {
            get
            {
                string forced = BenchRun.Arg("-wareflowFine");
                if (forced == "1" || forced == "0") return forced == "1";
                return Detail >= 1 && !Integrated;
            }
        }

        const string FINE = "_WF_FINE";

        static int integrated = -1;

        /// <summary>
        /// Whether the game draws on integrated graphics (sharing the computer's memory): Intel's own graphics but not its Arc
        /// A and B cards, and AMD's graphics built into its processors (named "Radeon(TM) Graphics" or by an M model such as
        /// 780M). Read once; a device it cannot tell counts as dedicated.
        /// </summary>
        public static bool Integrated
        {
            get
            {
                if (integrated < 0) integrated = IsIntegrated(SystemInfo.graphicsDeviceVendor, SystemInfo.graphicsDeviceName) ? 1 : 0;
                return integrated == 1;
            }
        }

        /// <summary>The test behind <see cref="Integrated"/>, by the device's vendor and name.</summary>
        public static bool IsIntegrated(string vendor, string name)
        {
            vendor = (vendor ?? "").ToLowerInvariant();
            name = (name ?? "").ToLowerInvariant();
            if (vendor.Contains("intel") || name.StartsWith("intel", System.StringComparison.Ordinal))
                return !System.Text.RegularExpressions.Regex.IsMatch(name, @"arc(tm) [ab]d|arc [ab]d");
            if (vendor.Contains("amd") || vendor.Contains("ati") || name.Contains("radeon"))
                return name.Contains("radeon(tm) graphics") || name.EndsWith("radeon graphics", System.StringComparison.Ordinal)
                    || System.Text.RegularExpressions.Regex.IsMatch(name, @"radeon((tm))? d{3}m");
            return false;
        }

        /// <summary>What the static world is built for (WorldView.StaticKey): the world detail and the lamps' lights.</summary>
        public static int WorldKey => Detail * 10 + Lamps;

        /// <summary>The world's resolution as a share of the display's, from the Graphics, Upscaling and Render scale settings.</summary>
        public static float RenderScale
        {
            get
            {
                var p = Of(GameSettings.Graphics);
                bool upscale = GameSettings.Upscaler != "off";
                return p.scale * (upscale ? GameSettings.RenderScale / 100f : 1);
            }
        }

        /// <summary>Apply the settings: the render pipeline's in a player build, the camera's and the light's wherever the game plays (see above).</summary>
        public static void Apply()
        {
            // the detail level goes to the shaders everywhere, the editor's pictures included, and with it the surface
            // detail's textures (SurfaceTextures: 1024 texels on Ultra, 512 on High, 256 on Balanced, none on Low)
            Shader.SetGlobalFloat("_WfDetail", Detail);
            // the shader's finer shading (VertexLit's _WF_FINE variant: the turf, the specular anti-aliasing, the multi-bounce
            // occlusion, the air's haze, the hall's roof reflections): Balanced and up, but not on integrated
            // graphics, where it cost the Intel GPU about 3 % of its frame, its code alone taking registers even when unused
            if (Fine) Shader.EnableKeyword(FINE);
            else Shader.DisableKeyword(FINE);
            SurfaceTextures.Apply(SurfaceSize);
            var p = Now;
            fitPreset = p;
            fitStep = NO_FIT;
            if (Application.isPlaying && !Application.isEditor) ApplyPipeline(p);
            if (Application.isPlaying) ApplyCamera(Camera.main);
        }

        /// <summary>The render pipeline's settings, on the player's copy of the URP asset (made the first time).</summary>
        static void ApplyPipeline(Preset p)
        {
            if (copy == null)
            {
                var source = QualitySettings.renderPipeline as UniversalRenderPipelineAsset ?? GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
                if (source == null) return;
                copy = Object.Instantiate(source);
                copy.name = "WareFlow render settings";
                // the upscalers' options go on before the copy becomes the pipeline, which reads them once
                UpscalerChoice.AddOptions(copy);
                QualitySettings.renderPipeline = copy;
            }
            float scale = RenderScale;
            copy.renderScale = scale;
            // a narrow fade at the shadows' far edge, so less of the map is spent fading out (FitShadows reaches past the screen's corners)
            copy.cascadeBorder = SHADOW_BORDER;
            // the upscalers run in URP's post-processing passes: the camera keeps post-processing on (ApplyCamera); a
            // temporal one (DLSS, FSR 2, STP) smooths edges itself and needs MSAA off
            string upscaler = UpscalerChoice.Resolve(GameSettings.Upscaler, scale);
            UpscalerChoice.ApplyPipeline(copy, upscaler, scale, GameSettings.Sharpness);
            copy.msaaSampleCount = UpscalerChoice.IsTemporal(upscaler) ? 1 : p.msaa;
            copy.mainLightShadowmapResolution = p.shadowMap;
            copy.shadowCascadeCount = Mathf.Clamp(p.cascades, 1, 4);
            // the farthest reach until the first frame fits it to the camera (FitShadows)
            copy.shadowDistance = p.shadows ? p.shadowDistance : 0;
            // each texture's own anisotropy (the ground's follows the preset: WorldWear), not a forced minimum
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.Enable;
        }

        /// <summary>
        /// The camera's and the sun's settings for the Graphics setting now: the preset's renderer (its ambient occlusion),
        /// post-processing on (for FSR, the anti-aliasing, dithering and the night's bloom), the anti-aliasing, dithering,
        /// the post look's Volume (PostStack) and the sun's soft-shadow filter. Scene settings only, never an asset, so
        /// it runs in the editor too: Apply calls it in play mode, SceneTools.Shot for its edit-mode pictures.
        /// </summary>
        public static void ApplyCamera(Camera cam)
        {
            var p = Now;
            if (cam != null)
            {
                var data = cam.GetUniversalAdditionalCameraData();
                // -1 (the asset's default renderer, High's) when the preset's is not in the list
                var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                int index = RendererIndex(asset, p.renderer);
                data.SetRenderer(index);
                PrimeDepth(asset, index, Reflections > 0);
                // always on: FSR, the anti-aliasing of Balanced and Low (SMAA, FXAA), dithering and the night's bloom all
                // live in URP's post passes (Low pays for FXAA's)
                data.renderPostProcessing = true;
                // (a temporal upscaler smooths edges itself: SMAA before it would only soften its input)
                data.antialiasing = !Application.isEditor && UpscalerChoice.IsTemporal(UpscalerChoice.Running) ? AntialiasingMode.None : p.antialiasing;
                data.antialiasingQuality = p.antialiasingQuality;
                data.dithering = p.dithering;
                data.stopNaN = false;
                // URP's sharpening after DLSS (UpscalerChoice); the editor's pictures run no upscaler
                UpscalerChoice.ApplyCamera(data, Application.isEditor ? UpscalerChoice.OFF : UpscalerChoice.Running, GameSettings.Sharpness);
                // temporal anti-aliasing (-wareflowAntialiasing taa): its best quality, and a touch of URP's sharpening
                // against the softness of blending frames
                if (data.antialiasing == AntialiasingMode.TemporalAntiAliasing)
                {
                    data.taaSettings.quality = TemporalAAQuality.High;
                    data.taaSettings.contrastAdaptiveSharpening = TAA_SHARPENING;
                }
                PostStack.Apply(cam, p.post, Reflections);
            }
            var sun = Sun();
            if (sun != null) sun.GetUniversalAdditionalLightData().softShadowQuality = p.softShadows;
        }

        /// <summary>The scene's sun: the directional light (the only light the game has).</summary>
        static Light Sun()
        {
            var sun = RenderSettings.sun;
            if (sun != null && sun.type == LightType.Directional) return sun;
            foreach (var l in Object.FindObjectsByType<Light>())
                if (l.type == LightType.Directional) return l;
            return null;
        }

        /// <summary>
        /// Depth priming on the preset's renderer as its asset sets it (Auto: it primes whenever it draws without MSAA),
        /// but never while its screen-space reflections may run. With both, the player drew almost nothing of the world:
        /// a pale ground with a few outlines, where the opaque pass's depth test found the primed depth wrong (audit 2.10,
        /// 10 December 2026: Ultra with DLSS on the 2.9.0 player, the same with the RTX card and the Intel GPU on Ultra
        /// without MSAA; without the reflections, or without the priming, the world was whole). Priming runs only without
        /// MSAA, so a preset that multisamples loses nothing; Ultra with a temporal upscaler, High with one in the wet on a
        /// dedicated card, and Ultra on integrated graphics shade the opaque pass without it. It is set on the renderer
        /// data, which URP makes each renderer from again (a mode set on a renderer was lost when the pipeline made its
        /// renderers anew), and only in a player: in the editor the data are the project's assets, and its pictures drew
        /// the world whole with both. Each data's own mode is kept, to put back when the reflections cannot run.
        /// </summary>
        static void PrimeDepth(UniversalRenderPipelineAsset asset, int index, bool reflections)
        {
            if (Application.isEditor || asset == null || index < 0 || index >= asset.rendererDataList.Length) return;
            if (!(asset.rendererDataList[index] is UniversalRendererData d)) return;
            if (!primingAsSet.TryGetValue(d, out var asSet)) primingAsSet[d] = asSet = d.depthPrimingMode;
            var want = reflections ? DepthPrimingMode.Disabled : asSet;
            // (the setter marks the data changed, and URP makes the renderer again from it before the next frame)
            if (d.depthPrimingMode != want) d.depthPrimingMode = want;
        }

        /// <summary>Each renderer data's depth priming as its asset set it, before PrimeDepth changed it.</summary>
        static readonly Dictionary<UniversalRendererData, DepthPrimingMode> primingAsSet = new Dictionary<UniversalRendererData, DepthPrimingMode>();

        /// <summary>Where the renderer of this name stands in the asset's list, or -1 (the asset's default).</summary>
        public static int RendererIndex(UniversalRenderPipelineAsset asset, string name)
        {
            if (asset == null || string.IsNullOrEmpty(name)) return -1;
            var list = asset.rendererDataList;
            for (int i = 0; i < list.Length; i++)
                if (list[i] != null && list[i].name == name) return i;
            return -1;
        }

        // ------------------------------------------------------------------ shadows that follow the camera

        /// <summary>The camera distance is read in steps of 5 % (as a power of 1.05), so the shadows change only now and then while zooming.</summary>
        const float FIT_STEP = 0.0487902f;
        const int NO_FIT = int.MinValue;
        /// <summary>How far past a step's middle the distance must go before the next is taken (in steps): the half-step between is a hysteresis, so an easing camera never flickers between two.</summary>
        const float FIT_HOLD = 0.75f;
        static int fitStep = NO_FIT;
        static float fitPitch, fitTan, fitAspect;
        static Preset fitPreset;
        /// <summary>The share of the shadows' reach spent fading them out at its far edge (URP's cascade border; its default is about 0.11).</summary>
        const float SHADOW_BORDER = 0.05f;

        /// <summary>
        /// Shadows fitted to the view (a player build; every frame from WorldView with the camera rig's distance d, its
        /// pitch, the camera's vertical field of view and the screen's aspect). URP draws and fades the sun's shadows by
        /// the distance from the camera, not by depth, so the reach is set from the farthest ground on screen: where the
        /// top corners' rays meet the ground. At the game's 50° pitch, 40° field of view and 16:9 that is about 1.79 d
        /// (the top centre 1.53 d), so with the fade at the far edge (SHADOW_BORDER) and the stepping's slack the shadows
        /// reach about 1.96 d, up to the preset's farthest. The first cascade ends at the look-at point (d), so the near
        /// half of the screen gets the sharpest map, and on Ultra the second ends at 1.2 d. The distance is stepped
        /// (FIT_STEP, FIT_HOLD) and nothing is set while the step, the pitch and the aspect stand, so nothing churns frame
        /// to frame.
        /// </summary>
        public static void FitShadows(float cameraDistance, float pitchDegrees, float fovDegrees, float aspect)
        {
            var target = copy != null ? copy : shotAsset;
            if (target == null || !fitPreset.shadows) return;
            float s = Mathf.Log(Mathf.Max(1f, cameraDistance)) / FIT_STEP;
            float t = Mathf.Tan(Mathf.Clamp(fovDegrees, 10, 120) * 0.5f * Mathf.Deg2Rad);
            bool same = fitStep != NO_FIT && Mathf.Abs(s - fitStep) < FIT_HOLD && Mathf.Abs(pitchDegrees - fitPitch) < 0.5f
                && Mathf.Abs(t - fitTan) < 0.002f && Mathf.Abs(aspect - fitAspect) < 0.01f;
            if (same) return;
            fitStep = Mathf.RoundToInt(s);
            fitPitch = pitchDegrees;
            fitTan = t;
            fitAspect = aspect;
            float d = Mathf.Exp(fitStep * FIT_STEP);
            float far = Mathf.Min(fitPreset.shadowDistance, FarthestGround(d, pitchDegrees, t, aspect) / (1 - SHADOW_BORDER) * 1.04f);
            target.shadowDistance = far;
            float first = Mathf.Clamp(d / far, 0.15f, 0.8f);
            // the asset's own count of cascades (the player's copy has the preset's; the editor's keeps its two)
            int cascades = target.shadowCascadeCount;
            if (cascades >= 3) target.cascade3Split = new Vector2(first, Mathf.Clamp(1.2f * d / far, first + 0.05f, 0.9f));
            else if (cascades == 2) target.cascade2Split = first;
        }

        /// <summary>
        /// The editor's own URP asset, fitted as the player's copy is, while HudShot takes its pictures (null otherwise):
        /// without it the editor draws every picture with the asset's fixed reach (178 m, the opening view's), so a close
        /// view's shadows came out several times softer than a player sees them. HudShot keeps the asset's own values and
        /// puts them back before it quits (<see cref="BeginShotShadows"/>, <see cref="EndShotShadows"/>), so the asset on
        /// disk never changes.
        /// </summary>
        static UniversalRenderPipelineAsset shotAsset;
        static float shotDistance, shotBorder, shotSplit2;
        static Vector2 shotSplit3;

        /// <summary>HudShot's pictures get the player's shadows: the editor's URP asset fitted to the camera from now until <see cref="EndShotShadows"/>.</summary>
        public static void BeginShotShadows()
        {
            if (shotAsset != null) return;
            var asset = (QualitySettings.renderPipeline ?? GraphicsSettings.defaultRenderPipeline) as UniversalRenderPipelineAsset;
            if (asset == null) return;
            shotAsset = asset;
            shotDistance = asset.shadowDistance;
            shotBorder = asset.cascadeBorder;
            shotSplit2 = asset.cascade2Split;
            shotSplit3 = asset.cascade3Split;
            asset.cascadeBorder = SHADOW_BORDER;
            fitStep = NO_FIT;
        }

        /// <summary>The editor's URP asset back as it was (HudShot calls it before it quits, however its run ended).</summary>
        public static void EndShotShadows()
        {
            if (shotAsset == null) return;
            shotAsset.shadowDistance = shotDistance;
            shotAsset.cascadeBorder = shotBorder;
            shotAsset.cascade2Split = shotSplit2;
            shotAsset.cascade3Split = shotSplit3;
            shotAsset = null;
            fitStep = NO_FIT;
        }

        /// <summary>
        /// How far from the camera the farthest ground on screen is: where a top corner's ray (up t, sideways aspect × t,
        /// in the camera's frame) meets the ground, the camera standing d from the look-at point at this pitch. A view
        /// that sees the horizon gets a long way (the preset's farthest caps it).
        /// </summary>
        public static float FarthestGround(float d, float pitchDegrees, float t, float aspect)
        {
            float p = Mathf.Clamp(pitchDegrees, 5, 89) * Mathf.Deg2Rad;
            float down = Mathf.Sin(p) - t * Mathf.Cos(p);
            float len = Mathf.Sqrt(1 + t * t * (1 + aspect * aspect));
            return down < 0.05f ? 10000f : d * Mathf.Sin(p) * len / down;
        }

        // ------------------------------------------------------------------ a check of the hand-made assets

        /// <summary>
        /// The render tiers' hand-made assets checked (SceneTools logs it whenever it makes the materials, so HudShot's
        /// batch runs report it): each preset's renderer in the URP asset's list, the ambient occlusion on each but Low's,
        /// each post look in Resources with an active bloom (so the build keeps bloom's shader variants; Ultra's with
        /// high-quality filtering, the others' without), the asset's own volume profile neutral, and the depth and
        /// colour copies off. One line per finding; `problems` counts those that need fixing.
        /// </summary>
        public static string CheckTiers(out int problems)
        {
            problems = 0;
            var sb = new StringBuilder();
            var asset = (QualitySettings.renderPipeline ?? GraphicsSettings.defaultRenderPipeline) as UniversalRenderPipelineAsset;
            if (asset == null)
            {
                problems++;
                return "no URP asset in the quality settings";
            }
            var list = asset.rendererDataList;
            sb.Append($"URP asset {asset.name}: renderers");
            for (int r = 0; r < list.Length; r++) sb.Append($" {r} {(list[r] != null ? list[r].name : "(none)")}");
            foreach (var id in new[] { "ultra", "high", "balanced", "low" })
            {
                var p = Of(id);
                int i = RendererIndex(asset, p.renderer);
                bool ao = false;
                if (i >= 0)
                    foreach (var f in list[i].rendererFeatures)
                        if (f is ScreenSpaceAmbientOcclusion && f.isActive) ao = true;
                bool wantAo = id != "low";
                sb.Append($"\n  {id}: renderer {p.renderer} at {i}, ambient occlusion {(ao ? "on" : "off")}");
                if (i < 0 || ao != wantAo)
                {
                    problems++;
                    sb.Append(i < 0 ? " (MISSING)" : " (WRONG)");
                }
                // the presets with a depth pass and no MSAA prime the depth (Preset.msaa)
                if (i >= 0 && wantAo && list[i] is UniversalRendererData urd)
                {
                    bool priming = urd.depthPrimingMode != DepthPrimingMode.Disabled;
                    sb.Append($", depth priming {urd.depthPrimingMode}");
                    if (!priming)
                    {
                        problems++;
                        sb.Append(" (OFF)");
                    }
                }
                if (p.post == null) continue;
                var profile = Resources.Load<VolumeProfile>(p.post);
                Bloom bloom = null;
                bool bloomOn = profile != null && profile.TryGet(out bloom) && bloom.IsActive();
                bool hq = bloomOn && bloom.highQualityFiltering.value;
                sb.Append($"; post {p.post} {(profile == null ? "MISSING" : bloomOn ? $"bloom {(hq ? "HQ" : "LQ")}" : "NO BLOOM")}");
                if (profile == null || !bloomOn || hq != (id == "ultra")) problems++;
            }
            var own = asset.volumeProfile;
            bool loud = own != null && ((own.TryGet(out Tonemapping t) && t.IsActive()) || (own.TryGet(out Bloom ob) && ob.IsActive()) || (own.TryGet(out Vignette v) && v.IsActive()));
            sb.Append($"\n  asset volume profile {(own != null ? own.name : "none")}{(loud ? " (NOT NEUTRAL)" : "")}; depth texture {(asset.supportsCameraDepthTexture ? "ON" : "off")}, opaque texture {(asset.supportsCameraOpaqueTexture ? "ON" : "off")}");
            if (loud || asset.supportsCameraDepthTexture || asset.supportsCameraOpaqueTexture) problems++;
            return sb.ToString();
        }
    }
}
