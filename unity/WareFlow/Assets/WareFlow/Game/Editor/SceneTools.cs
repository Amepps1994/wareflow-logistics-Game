using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using WareFlow.Sim;

namespace WareFlow.Game.EditorTools
{
    /// <summary>
    /// Editor tools for the WareFlow project: make the main scene, and take screenshots of the simulation from the command
    /// line (batch mode with graphics), for checking the world without opening the editor:
    ///   Unity.exe -batchmode -quit -projectPath unity/WareFlow -executeMethod WareFlow.Game.EditorTools.SceneTools.Shot
    ///     -shotOut shot.png [-shotUnit] [-shotTicks 3000] [-shotWidth 1920] [-shotHeight 1080] [-shotYaw 15] [-shotPitch 50]
    ///     [-shotDistance 85] [-shotTarget x,z]   (target in the simulation's plan: x east, z south)
    /// </summary>
    public static class SceneTools
    {
        public const string MainScene = "Assets/WareFlow/Scenes/WareFlow.unity";

        static void Light()
        {
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 0.9f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(52, -35, 0);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.42f, 0.45f, 0.5f);
            RenderSettings.ambientEquatorColor = new Color(0.36f, 0.37f, 0.37f);
            RenderSettings.ambientGroundColor = new Color(0.24f, 0.24f, 0.23f);
        }

        static Camera MakeCamera()
        {
            var cam = new GameObject("Main Camera").AddComponent<Camera>();
            cam.tag = "MainCamera";
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Palette.Hex("#eef0ee");
            cam.fieldOfView = 40;
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = 1500;
            var rig = cam.gameObject.AddComponent<CameraRig>();
            rig.target = WorldView.W(-20, 0, -18);
            rig.yaw = 15;
            rig.pitch = 50;
            rig.distance = 85;
            rig.Apply();
            return cam;
        }

        public const string ThemePath = "Assets/WareFlow/UI/WareFlowTheme.tss";
        public const string PanelPath = "Assets/WareFlow/Resources/WareFlowPanel.asset";

        /// <summary>The HUD's panel settings, with the default runtime theme, where the game loads them from (Resources).</summary>
        public static void EnsurePanelSettings()
        {
            AssetDatabase.ImportAsset(ThemePath, ImportAssetOptions.ForceSynchronousImport);
            var theme = AssetDatabase.LoadAssetAtPath<UnityEngine.UIElements.ThemeStyleSheet>(ThemePath);
            var ps = AssetDatabase.LoadAssetAtPath<UnityEngine.UIElements.PanelSettings>(PanelPath);
            if (ps == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PanelPath));
                ps = ScriptableObject.CreateInstance<UnityEngine.UIElements.PanelSettings>();
                AssetDatabase.CreateAsset(ps, PanelPath);
            }
            ps.themeStyleSheet = theme;
            ps.scaleMode = UnityEngine.UIElements.PanelScaleMode.ScaleWithScreenSize;
            ps.referenceResolution = new Vector2Int(1920, 1080);
            ps.screenMatchMode = UnityEngine.UIElements.PanelScreenMatchMode.MatchWidthOrHeight;
            ps.match = 0.5f;
            EditorUtility.SetDirty(ps);
            AssetDatabase.SaveAssets();
            Debug.Log($"WareFlow: panel settings at {PanelPath} (theme {(theme != null ? "set" : "MISSING")}).");
            EnsureMaterials();
        }

        public const string ShaderPath = "Assets/WareFlow/Shaders/VertexLit.shader";
        public const string VertexMaterialPath = "Assets/WareFlow/Resources/WareFlowVertexLit.mat";
        public const string OverlayShaderPath = "Assets/WareFlow/Shaders/Overlay.shader";
        public const string OverlayMaterialPath = "Assets/WareFlow/Resources/WareFlowOverlay.mat";
        public const string SurfaceBakeShaderPath = "Assets/WareFlow/Shaders/SurfaceBake.shader";
        public const string SurfaceBakeMaterialPath = "Assets/WareFlow/Resources/WareFlowSurfaceBake.mat";
        public const string SkyOcclusionShaderPath = "Assets/WareFlow/Shaders/SkyOcclusion.shader";
        public const string SkyOcclusionMaterialPath = "Assets/WareFlow/Resources/WareFlowSkyOcclusion.mat";
        public const string SiteFieldShaderPath = "Assets/WareFlow/Shaders/SiteField.shader";
        public const string SiteFieldMaterialPath = "Assets/WareFlow/Resources/WareFlowSiteField.mat";
        public const string PuffShaderPath = "Assets/WareFlow/Shaders/Puff.shader";
        public const string PuffMaterialPath = "Assets/WareFlow/Resources/WareFlowPuff.mat";

        /// <summary>
        /// The game's own materials in Resources, so their shaders go into a player build with them: the models'
        /// vertex-colour material, the markers' overlay and the surface detail's generator. The render tiers' hand-made assets are checked here too.
        /// </summary>
        public static void EnsureMaterials()
        {
            EnsureMaterial(ShaderPath, VertexMaterialPath, "WareFlowVertexLit");
            EnsureMaterial(OverlayShaderPath, OverlayMaterialPath, "WareFlowOverlay");
            // the surface detail's generator (SurfaceTextures), drawn once at start into a texture array
            EnsureMaterial(SurfaceBakeShaderPath, SurfaceBakeMaterialPath, "WareFlowSurfaceBake");
            // the sky's occlusion over the site (WorldSkyOcclusion): the height map and the sky volume worked out from it
            EnsureMaterial(SkyOcclusionShaderPath, SkyOcclusionMaterialPath, "WareFlowSkyOcclusion");
            // the site's light and shade field (WorldSiteField): the contact shadows and the things that move drawn into it
            EnsureMaterial(SiteFieldShaderPath, SiteFieldMaterialPath, "WareFlowSiteField");
            // the exhaust, spray and dust puffs (WorldEffects)
            EnsureMaterial(PuffShaderPath, PuffMaterialPath, "WareFlowPuff");
            AssetDatabase.SaveAssets();
            CheckRenderTiers();
        }

        /// <summary>
        /// The Graphics presets' renderers (each with its ambient occlusion, Low's without) and post looks (each with its
        /// bloom) are YAML written by hand, which only Unity can read: logged here, so the batch runs that make the
        /// materials (HudShot's among them) say whether they loaded (GraphicsQuality.CheckTiers), a warning if not.
        /// </summary>
        public static void CheckRenderTiers()
        {
            string report = GraphicsQuality.CheckTiers(out int problems);
            if (problems > 0) Debug.LogWarning($"WareFlow render tiers: {problems} problem(s). {report}");
            else Debug.Log($"WareFlow render tiers: {report}");
        }

        static void EnsureMaterial(string shaderPath, string materialPath, string name)
        {
            AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceSynchronousImport);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            if (shader == null)
            {
                Debug.LogWarning($"WareFlow: no shader at {shaderPath}.");
                return;
            }
            var mat = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (mat == null)
            {
                mat = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(mat, materialPath);
            }
            else mat.shader = shader;
            EditorUtility.SetDirty(mat);
            var errors = ShaderUtil.GetShaderMessages(shader);
            foreach (var e in errors) Debug.LogWarning($"WareFlow shader {shader.name}: {e.severity} {e.message} (line {e.line})");
            Debug.Log($"WareFlow: material {materialPath} ({shader.name}, {errors.Length} shader message(s)).");
        }

        [MenuItem("WareFlow/Create main scene")]
        public static void CreateMainScene()
        {
            EnsurePanelSettings();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Light();
            MakeCamera();
            var game = new GameObject("WareFlow");
            game.AddComponent<WorldView>();
            game.AddComponent<GameRunner>();
            game.AddComponent<Hud>();
            Directory.CreateDirectory(Path.GetDirectoryName(MainScene));
            EditorSceneManager.SaveScene(scene, MainScene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(MainScene, true) };
            AssetDatabase.SaveAssets();
            Debug.Log($"WareFlow: saved {MainScene} and made it the first scene of the build.");
        }

        /// <summary>Batch mode: make the main scene, then quit.</summary>
        public static void CreateMainSceneAndQuit()
        {
            try
            {
                CreateMainScene();
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        static string Arg(string name, string fallback = null)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
                if (args[i] == name) return i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal) ? args[i + 1] : "";
            return fallback;
        }

        static float ArgF(string name, float fallback) => float.TryParse(Arg(name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;

        /// <summary>Batch mode: run a new game for some ticks and write what the camera sees to a PNG.</summary>
        public static void Shot()
        {
            try
            {
                string outPath = Arg("-shotOut", "wareflow-shot.png");
                bool unit = Arg("-shotUnit") != null;
                int ticks = (int)ArgF("-shotTicks", 3000);
                int width = (int)ArgF("-shotWidth", 1920);
                int height = (int)ArgF("-shotHeight", 1080);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Light();
                var cam = MakeCamera();
                var rig = cam.GetComponent<CameraRig>();
                rig.yaw = ArgF("-shotYaw", rig.yaw);
                rig.pitch = ArgF("-shotPitch", rig.pitch);
                rig.distance = ArgF("-shotDistance", rig.distance);
                string target = Arg("-shotTarget");
                if (!string.IsNullOrEmpty(target))
                {
                    var xz = target.Split(',');
                    rig.target = WorldView.W(double.Parse(xz[0], System.Globalization.CultureInfo.InvariantCulture), 0, double.Parse(xz[1], System.Globalization.CultureInfo.InvariantCulture));
                }
                rig.Apply();
                // the Graphics setting's camera, post look and sun filter (High by default), as the game's play mode has them,
                // and its surface detail
                GraphicsQuality.ApplyCamera(cam);
                Shader.SetGlobalFloat("_WfDetail", GraphicsQuality.Detail);
                SurfaceTextures.Apply(GraphicsQuality.SurfaceSize);
                var sim = new Simulation(InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481, unit = unit }));
                for (int i = 0; i < ticks; i++)
                {
                    sim.Tick();
                    if (i % 60 == 0) sim.DrainEffects();
                }
                var view = new GameObject("WareFlow").AddComponent<WorldView>();
                view.Show(sim);
                view.Sync(1);
                var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                cam.targetTexture = rt;
                // a camera rendered by hand in batch mode: the SRP batcher's per-material buffers are only filled at a frame
                // start, so the first render can draw every material alike; render without it, twice to settle
                bool batching = UnityEngine.Rendering.GraphicsSettings.useScriptableRenderPipelineBatching;
                UnityEngine.Rendering.GraphicsSettings.useScriptableRenderPipelineBatching = false;
                cam.Render();
                cam.Render();
                UnityEngine.Rendering.GraphicsSettings.useScriptableRenderPipelineBatching = batching;
                RenderTexture.active = rt;
                var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                cam.targetTexture = null;
                File.WriteAllBytes(outPath, tex.EncodeToPNG());
                var s = sim.state;
                foreach (var r in view.GetComponentsInChildren<MeshRenderer>())
                {
                    if (r.name != "Body" && !r.name.Contains("body 0") && r.name != "Floor") continue;
                    var m = r.sharedMaterial;
                    Debug.Log($"WareFlow material: {r.transform.parent?.name}/{r.name} shader {m.shader.name} base {(m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor").ToString() : "-")} at {r.transform.position}");
                }
                Debug.Log($"WareFlow shot: {outPath} at tick {s.tick} ({Format.ClockString(s.time)} day {s.day}): {s.trucks.Count} trucks, {s.forklifts.Count} forklifts, {s.pallets.Count} pallets, {s.progress.shipmentsCompleted} shipments done.");
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }
    }
}
