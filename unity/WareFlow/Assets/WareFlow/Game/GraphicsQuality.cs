using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace WareFlow.Game
{
    /// <summary>
    /// The Graphics setting's presets (the original's `render/graphics.ts`): how sharp the world is drawn, whether it casts
    /// shadows and how far and fine, and whether the ground carries its concrete and grain (with the floor's and yard's
    /// wear decals). Low suits integrated graphics and older laptops. With an upscaler on, the Render scale setting draws
    /// the world at a share of the display's resolution and AMD's FSR 1 scales it up sharply (URP's own; NVIDIA Image
    /// Scaling has no URP filter, so the port offers FSR or none).
    ///
    /// The render settings go on a copy of the project's URP asset made at start, in a player build only: the editor's
    /// own asset and quality settings are never changed (a batch run of pictures would otherwise save them).
    /// </summary>
    public static class GraphicsQuality
    {
        public struct Preset
        {
            /// <summary>Resolution as a share of the display's (before any upscaling).</summary>
            public float scale;
            public bool shadows;
            public int shadowMap;
            /// <summary>How far from the camera shadows are drawn (m): enough to cover the site from the opening view.</summary>
            public float shadowDistance;
            public int msaa;
            /// <summary>Concrete slabs and grain on the ground, and the wear decals over it.</summary>
            public bool groundTexture;
            public int anisotropy;
            /// <summary>
            /// How much fine geometry the world is built with: 2 (Ultra, High) chamfered edges and the finest detail, 1
            /// (Balanced) plainer shapes, 0 (Low) the plainest, for integrated graphics. Changing it rebuilds the static
            /// world once (WorldView.StaticKey); shaders read it as the global _WfDetail.
            /// </summary>
            public int detail;
        }

        public static Preset Of(string quality)
        {
            switch (quality)
            {
                case "ultra": return new Preset { scale = 1, shadows = true, shadowMap = 4096, shadowDistance = 220, msaa = 4, groundTexture = true, anisotropy = 16, detail = 2 };
                case "balanced": return new Preset { scale = 1, shadows = true, shadowMap = 1024, shadowDistance = 140, msaa = 1, groundTexture = true, anisotropy = 2, detail = 1 };
                case "low": return new Preset { scale = 0.85f, shadows = false, shadowMap = 1024, shadowDistance = 0, msaa = 1, groundTexture = false, anisotropy = 1, detail = 0 };
                default: return new Preset { scale = 1, shadows = true, shadowMap = 2048, shadowDistance = 180, msaa = 2, groundTexture = true, anisotropy = 8, detail = 2 };
            }
        }

        static UniversalRenderPipelineAsset copy;

        /// <summary>The world detail of the Graphics setting now (see <see cref="Preset.detail"/>).</summary>
        public static int Detail => Of(GameSettings.Graphics).detail;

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

        /// <summary>Apply the settings to the render pipeline (player builds only; see above).</summary>
        public static void Apply()
        {
            // the detail level goes to the shaders everywhere, the editor's pictures included
            Shader.SetGlobalFloat("_WfDetail", Detail);
            if (!Application.isPlaying || Application.isEditor) return;
            if (copy == null)
            {
                var source = QualitySettings.renderPipeline as UniversalRenderPipelineAsset ?? GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
                if (source == null) return;
                copy = Object.Instantiate(source);
                copy.name = "WareFlow render settings";
                QualitySettings.renderPipeline = copy;
            }
            var p = Of(GameSettings.Graphics);
            float scale = RenderScale;
            copy.renderScale = scale;
            copy.upscalingFilter = GameSettings.Upscaler != "off" && scale < 0.999f ? UpscalingFilterSelection.FSR : UpscalingFilterSelection.Auto;
            copy.fsrOverrideSharpness = true;
            copy.fsrSharpness = GameSettings.Sharpness;
            copy.msaaSampleCount = p.msaa;
            copy.shadowDistance = p.shadows ? p.shadowDistance : 0;
            copy.mainLightShadowmapResolution = p.shadowMap;
        }
    }
}
