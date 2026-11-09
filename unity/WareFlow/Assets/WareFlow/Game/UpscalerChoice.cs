using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace WareFlow.Game
{
    /// <summary>
    /// The Upscaling setting: which upscaler draws the world below the display's resolution and scales it up, and how
    /// that is put on the render pipeline (GraphicsQuality.ApplyPipeline, in a player build only).
    ///
    ///  - NVIDIA DLSS (RTX cards): DLSS 4.5 from Unity's NVIDIA module. It picks its own resolution from its quality
    ///    modes (the Render scale setting chooses the nearest: 100 % is DLAA, which only smooths edges; 77 % and 67 %
    ///    Quality; 59 % Balanced; 50 % Performance).
    ///  - AMD FSR 2 (any card): FidelityFX Super Resolution 2 from Unity's AMD module, at the Render scale as set (at
    ///    100 % it only smooths edges).
    ///  - Unity STP (any card with compute shaders): URP's own Spatial-Temporal Post-Processing, at the Render scale.
    ///  - AMD FSR 1 (any card): one frame scaled up and sharpened, the cheapest; below 100 % only, as before.
    /// DLSS, FSR 2 and STP are temporal: they rebuild the picture from several jittered frames, using the depth and the
    /// motion vectors (VertexLit's MotionVectors pass), so they replace MSAA (URP's temporal path needs MSAA off) and
    /// smooth edges as well. Sharpness goes to FSR 1's and FSR 2's own sharpening and to URP's RCAS pass after DLSS.
    ///
    /// DLSS, FSR 2 and the choice of temporal upscalers need Unity's upscaler framework: the scripting define
    /// ENABLE_UPSCALER_FRAMEWORK with the built-in modules com.unity.modules.nvidia and com.unity.modules.amd. Without
    /// them this compiles to the old choice (FSR 1, STP through URP's own filter, or none).
    ///
    /// Auto keeps 2.2's behaviour at 100 % (no upscaler, the preset's MSAA) and below it takes DLSS on an RTX card and
    /// FSR 1 on any other. A choice this card cannot run (DLSS without an RTX card, say) falls back to Auto.
    /// </summary>
    public static class UpscalerChoice
    {
        public const string AUTO = "auto", DLSS = "dlss", FSR2 = "fsr2", STP = "stp", FSR1 = "fsr", OFF = "off";

        /// <summary>The setting's values, in the order Settings shows them.</summary>
        public static readonly string[] IDS = { AUTO, DLSS, FSR2, STP, FSR1, OFF };

        /// <summary>The upscaler that runs for the setting at this render scale (a share of the display's): DLSS, FSR2, STP, FSR1 or OFF.</summary>
        public static string Resolve(string setting, float scale)
        {
            bool below = scale < 0.999f;
            switch (setting)
            {
                case OFF: return OFF;
                case FSR1: return below ? FSR1 : OFF;
                case DLSS: if (DlssAvailable) return DLSS; break;
                case FSR2: if (Fsr2Available) return FSR2; break;
                case STP: if (StpAvailable) return STP; break;
            }
            if (!below) return OFF;
            return DlssAvailable ? DLSS : FSR1;
        }

        /// <summary>The upscaler running now, from the Upscaling, Graphics and Render scale settings.</summary>
        public static string Running => Resolve(GameSettings.Upscaler, GraphicsQuality.RenderScale);

        /// <summary>Whether this upscaler rebuilds the picture from several frames (so the camera jitters, MSAA is off and edges are smoothed too).</summary>
        public static bool IsTemporal(string running) => running == DLSS || running == FSR2 || running == STP;

        /// <summary>Whether the Sharpness setting does anything with this upscaler running.</summary>
        public static bool Sharpens(string running) => running == FSR1 || running == FSR2 || running == DLSS;

        /// <summary>Whether this card can run the setting's own upscaler (Auto and Off always can).</summary>
        public static bool Offered(string setting)
        {
            switch (setting)
            {
                case DLSS: return DlssAvailable;
                case FSR2: return Fsr2Available;
                case STP: return StpAvailable;
                default: return System.Array.IndexOf(IDS, setting) >= 0;
            }
        }

        /// <summary>The setting as Settings shows it: the player's own choice, or Auto for one this card cannot run.</summary>
        public static string Shown(string setting) => Offered(setting) ? setting : AUTO;

        /// <summary>The choices Settings offers on this card, in order, with their labels.</summary>
        public static (string id, string label)[] Choices()
        {
            var list = new List<(string, string)> { (AUTO, "Auto") };
            if (DlssAvailable) list.Add((DLSS, "DLSS"));
            if (Fsr2Available) list.Add((FSR2, "FSR 2"));
            if (StpAvailable) list.Add((STP, "STP"));
            list.Add((FSR1, "FSR 1"));
            list.Add((OFF, "Off"));
            return list.ToArray();
        }

        /// <summary>
        /// The upscaler running and its resolution, for the frame counter: "DLSS Quality", "DLAA", "FSR 2 67%", "FSR 2 AA",
        /// "STP 67%", "STP AA", "FSR 67%"; "" with none.
        /// </summary>
        public static string Label(string running, float scale)
        {
            int pct = Mathf.RoundToInt(scale * 100);
            bool full = scale >= 0.999f;
            switch (running)
            {
                case DLSS: return DlssMode(scale) == 4 ? "DLAA" : $"DLSS {DlssModeName(scale)}";
                case FSR2: return full ? "FSR 2 AA" : $"FSR 2 {pct}%";
                case STP: return full ? "STP AA" : $"STP {pct}%";
                case FSR1: return $"FSR {pct}%";
                default: return "";
            }
        }

        // ------------------------------------------------------------------ DLSS's quality modes

        /// <summary>
        /// DLSS's quality mode for a render scale: the nearest of its own steps (DLAA at full resolution, Quality 2/3,
        /// Balanced 0.58, Performance 1/2, Ultra Performance 1/3), with 77 % and Low's 85 % taking Quality.
        /// </summary>
        public static int DlssMode(float scale)
        {
            if (scale >= 0.9f) return 4;     // DLAA
            if (scale >= 0.62f) return 0;    // Quality
            if (scale >= 0.545f) return 1;   // Balanced
            if (scale >= 0.42f) return 2;    // Performance
            return 3;                        // Ultra Performance
        }

        public static string DlssModeName(float scale)
        {
            switch (DlssMode(scale))
            {
                case 4: return "DLAA";
                case 0: return "Quality";
                case 1: return "Balanced";
                case 2: return "Performance";
                default: return "Ultra Performance";
            }
        }

        // ------------------------------------------------------------------ what this card can run

        static int dlss = -1, fsr2 = -1, stp = -1;

        /// <summary>DLSS can run: Unity's NVIDIA plugin is loaded and the card is an NVIDIA one that supports DLSS (an RTX card on a recent driver).</summary>
        public static bool DlssAvailable
        {
            get
            {
#if ENABLE_UPSCALER_FRAMEWORK && ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
                if (dlss < 0) dlss = CheckDlss() ? 1 : 0;
                return dlss == 1;
#else
                return false;
#endif
            }
        }

        /// <summary>FSR 2 can run: Unity's AMD plugin is loaded and made its device (it runs on any vendor's card).</summary>
        public static bool Fsr2Available
        {
            get
            {
#if ENABLE_UPSCALER_FRAMEWORK && ENABLE_AMD && ENABLE_AMD_MODULE
                if (fsr2 < 0) fsr2 = CheckFsr2() ? 1 : 0;
                return fsr2 == 1;
#else
                return false;
#endif
            }
        }

        /// <summary>STP can run: the card has compute shaders and the graphics API STP needs (URP's own check).</summary>
        public static bool StpAvailable
        {
            get
            {
                if (stp < 0) stp = STP_Supported() ? 1 : 0;
                return stp == 1;
            }
        }

        static bool STP_Supported()
        {
            try { return UnityEngine.Rendering.STP.IsSupported(); }
            catch (System.Exception) { return false; }
        }

#if ENABLE_UPSCALER_FRAMEWORK && ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
        static bool CheckDlss()
        {
            try
            {
                if (!UnityEngine.NVIDIA.NVUnityPlugin.IsLoaded()) return false;
                if (!(SystemInfo.graphicsDeviceVendor ?? "").ToLowerInvariant().Contains("nvidia")) return false;
                // the same device URP's DLSS upscaler made (a second call returns it)
                var device = UnityEngine.NVIDIA.GraphicsDevice.device ?? UnityEngine.NVIDIA.GraphicsDevice.CreateGraphicsDevice();
                return device != null && device.IsFeatureAvailable(UnityEngine.NVIDIA.GraphicsDeviceFeature.DLSS);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"WareFlow: DLSS check failed ({e.Message}); DLSS is not offered.");
                return false;
            }
        }
#endif

#if ENABLE_UPSCALER_FRAMEWORK && ENABLE_AMD && ENABLE_AMD_MODULE
        static bool CheckFsr2()
        {
            try
            {
                if (!UnityEngine.AMD.AMDUnityPlugin.IsLoaded()) return false;
                var device = UnityEngine.AMD.GraphicsDevice.device ?? UnityEngine.AMD.GraphicsDevice.CreateGraphicsDevice();
                return device != null;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"WareFlow: FSR 2 check failed ({e.Message}); FSR 2 is not offered.");
                return false;
            }
        }
#endif

        // ------------------------------------------------------------------ on the render pipeline

#if ENABLE_UPSCALER_FRAMEWORK
        const string URP_AUTO = "Automatic", URP_FSR1 = "FidelityFX Super Resolution 1.0";
#if ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
        static DLSSOptions dlssOptions;
#endif
#if ENABLE_AMD && ENABLE_AMD_MODULE
        static FSR2Options fsr2Options;
#endif
#endif

        /// <summary>
        /// Give the player's copy of the URP asset the game's own options for DLSS and FSR 2, before it becomes the
        /// render pipeline (the pipeline reads them once, when it is made; the game changes them in place after). The
        /// copy's list is its own, so the editor's asset never changes.
        /// </summary>
        public static void AddOptions(UniversalRenderPipelineAsset asset)
        {
#if ENABLE_UPSCALER_FRAMEWORK
            var list = asset.upscalerOptions;
#if ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
            list.RemoveAll(o => o is DLSSOptions);
            dlssOptions = ScriptableObject.CreateInstance<DLSSOptions>();
            dlssOptions.name = "WareFlow DLSS";
            dlssOptions.hideFlags = HideFlags.DontSave;
            dlssOptions.upscalerName = DLSSIUpscaler.upscalerName;
            dlssOptions.resolutionMode = UpscalerResolutionMode.QualityMode;
            list.Add(dlssOptions);
#endif
#if ENABLE_AMD && ENABLE_AMD_MODULE
            list.RemoveAll(o => o is FSR2Options);
            fsr2Options = ScriptableObject.CreateInstance<FSR2Options>();
            fsr2Options.name = "WareFlow FSR 2";
            fsr2Options.hideFlags = HideFlags.DontSave;
            fsr2Options.upscalerName = FSR2IUpscaler.upscalerName;
            // the Render scale setting sets its resolution (FSR 2 takes any between 1/3 and full)
            fsr2Options.resolutionMode = UpscalerResolutionMode.CustomScaling;
            list.Add(fsr2Options);
#endif
#endif
        }

        /// <summary>
        /// Put the upscaler running on the pipeline's asset (its render scale and MSAA are GraphicsQuality's): its name,
        /// DLSS's quality mode, FSR 2's and FSR 1's sharpening.
        /// </summary>
        public static void ApplyPipeline(UniversalRenderPipelineAsset asset, string running, float scale, float sharpness)
        {
            asset.fsrOverrideSharpness = true;
            asset.fsrSharpness = sharpness;
#if ENABLE_UPSCALER_FRAMEWORK
            switch (running)
            {
#if ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
                case DLSS:
                    asset.upscalerName = DLSSIUpscaler.upscalerName;
                    if (dlssOptions != null) dlssOptions.dlssQualityMode = DlssQualityOf(scale);
                    break;
#endif
#if ENABLE_AMD && ENABLE_AMD_MODULE
                case FSR2:
                    asset.upscalerName = FSR2IUpscaler.upscalerName;
                    if (fsr2Options != null)
                    {
                        fsr2Options.enableSharpening = sharpness > 0.001f;
                        fsr2Options.sharpness = sharpness;
                    }
                    break;
#endif
                case STP: asset.upscalerName = STPIUpscaler.upscalerName; break;
                case FSR1: asset.upscalerName = URP_FSR1; break;
                // no upscaler: Automatic is bilinear (or point at whole steps) when Low draws at 85 %, nothing at 100 %
                default: asset.upscalerName = URP_AUTO; break;
            }
#else
#pragma warning disable CS0618
            asset.upscalingFilter = running == FSR1 ? UpscalingFilterSelection.FSR : running == STP ? UpscalingFilterSelection.STP : UpscalingFilterSelection.Auto;
#pragma warning restore CS0618
#endif
        }

#if ENABLE_UPSCALER_FRAMEWORK && ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
        static UnityEngine.NVIDIA.DLSSQuality DlssQualityOf(float scale)
        {
            switch (DlssMode(scale))
            {
                case 4: return UnityEngine.NVIDIA.DLSSQuality.DLAA;
                case 0: return UnityEngine.NVIDIA.DLSSQuality.MaximumQuality;
                case 1: return UnityEngine.NVIDIA.DLSSQuality.Balanced;
                case 2: return UnityEngine.NVIDIA.DLSSQuality.MaximumPerformance;
                default: return UnityEngine.NVIDIA.DLSSQuality.UltraPerformance;
            }
        }
#endif

#if UNITY_EDITOR
        /// <summary>
        /// For a player build (BuildTools): STP's compute shaders go into a player only when a render pipeline asset in
        /// the build selects STP (SRP Core's STPResourceStripper), and the game selects its upscaler at run time on a copy
        /// of the asset, so the build selects STP on the PC quality level's asset while it runs. Call the returned action
        /// after the build: it puts the name back and, if the build saved the asset or URP's global settings (it does save
        /// a pipeline asset it finds changed), writes their files back byte for byte, so the project's own settings never
        /// change. Without the upscaler framework there is nothing to keep.
        /// </summary>
        public static System.Action KeepStpForBuild()
        {
#if ENABLE_UPSCALER_FRAMEWORK
            UniversalRenderPipelineAsset asset = null;
            var names = QualitySettings.names;
            for (int i = 0; i < names.Length && asset == null; i++)
                if (names[i] == "PC") asset = QualitySettings.GetRenderPipelineAssetAt(i) as UniversalRenderPipelineAsset;
            if (asset == null) asset = (QualitySettings.renderPipeline ?? GraphicsSettings.defaultRenderPipeline) as UniversalRenderPipelineAsset;
            if (asset == null) return () => { };
            // the files as they are now, to put back after the build
            var kept = new List<(string path, byte[] bytes)>();
            foreach (var o in new Object[] { asset, GraphicsSettings.GetSettingsForRenderPipeline<UniversalRenderPipeline>() })
            {
                string path = o != null ? UnityEditor.AssetDatabase.GetAssetPath(o) : null;
                if (!string.IsNullOrEmpty(path) && System.IO.File.Exists(path)) kept.Add((path, System.IO.File.ReadAllBytes(path)));
            }
            string was = asset.upscalerName;
            asset.upscalerName = STPIUpscaler.upscalerName;
            return () =>
            {
                asset.upscalerName = was;
                foreach (var (path, bytes) in kept)
                {
                    if (System.IO.File.Exists(path) && System.Linq.Enumerable.SequenceEqual(System.IO.File.ReadAllBytes(path), bytes)) continue;
                    System.IO.File.WriteAllBytes(path, bytes);
                    UnityEditor.AssetDatabase.ImportAsset(path, UnityEditor.ImportAssetOptions.ForceUpdate);
                }
            };
#else
            return () => { };
#endif
        }
#endif

        /// <summary>
        /// The camera's part: URP's RCAS sharpening after DLSS (DLSS has none of its own; URP runs it after a temporal
        /// upscaler that does not sharpen), at half the Sharpness setting, since DLSS 4's picture is sharp already
        /// (the default 50 % gives 25 %). Nothing with any other upscaler.
        /// </summary>
        public static void ApplyCamera(UniversalAdditionalCameraData data, string running, float sharpness)
        {
            data.taaSettings.contrastAdaptiveSharpening = running == DLSS ? Mathf.Clamp01(sharpness * 0.5f) : 0f;
        }
    }
}
