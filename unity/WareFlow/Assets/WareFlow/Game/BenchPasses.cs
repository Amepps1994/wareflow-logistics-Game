using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace WareFlow.Game
{
    /// <summary>
    /// Two ways for the bench (BenchRun) to say where a frame's GPU time goes, for the graphics work:
    ///  - `-wareflowBenchPasses`: the GPU time of every profiler sampler (each URP render pass has one) over each preset's
    ///    capture, into `&lt;bench&gt;-passes.csv` (preset, sampler, GPU ms a frame, CPU ms a frame), the costliest first.
    ///    Only a development player has the samplers (BuildTools' -buildDevelopment); a release player writes a note.
    ///    Samplers nest, so a pass's time includes the passes inside it.
    ///  - `-wareflowBenchOff a,b`: effects switched off for the whole run, to measure what each costs by the difference
    ///    with a run that keeps them: surf (the surface detail), clouds (their shadows), fogsun (the far fog's sun side),
    ///    gradeshade (the golden hour's cool shade), haze (the ground haze), ao (the ambient occlusion), ssr (the
    ///    screen-space reflections), msaa (multisampling), shadows (the sun's), surfaniso (the surface detail's anisotropic
    ///    filtering), macro (its large-scale tone), skyocc (the sky's occlusion, WorldSkyOcclusion); and depthprime, which
    ///    turns depth priming on instead (it runs only with msaa off); hall and air (WorldHallLight, Daylight's aerial
    ///    haze); wind (the foliage held still, WorldWind) and puffs (no exhaust, spray, dust or vapour, WorldEffects),
    ///    from graphics round 7; leaves (the trees' leaf cards, WorldLeaves) and precip (the rain and snow drawn on the
    ///    GPU, WorldPrecip: the old ones drawn instead) and tracks (WorldTracks), from graphics round 8. The shader globals are set again just before each
    ///    frame is drawn, after the systems that set them every frame.
    /// Neither is part of a normal game: both act only when the bench runs with them.
    /// </summary>
    static class BenchPasses
    {
        // ------------------------------------------------------------------ the samplers' GPU time

        sealed class Pass
        {
            public string name;
            public Recorder rec;
            public double gpuNs, cpuNs;
            public int frames;
        }

        static readonly List<Pass> passes = new List<Pass>();
        static readonly StringBuilder csv = new StringBuilder();
        static bool started;

        public static bool Requested => BenchRun.Has("-wareflowBenchPasses");

        /// <summary>Start (or restart) a recorder on every sampler the player has.</summary>
        public static void Begin()
        {
            if (!Requested) return;
            if (!started)
            {
                started = true;
                csv.AppendLine("preset,sampler,gpu_ms,cpu_ms,frames");
                if (!Debug.isDebugBuild) csv.AppendLine("note,a release player has no samplers: build with -buildDevelopment,,,");
                else if (!SystemInfo.supportsGpuRecorder) csv.AppendLine("note,this GPU and API give no GPU recorder,,,");
            }
            var names = new List<string>();
            Sampler.GetNames(names);
            var have = new HashSet<string>();
            foreach (var p in passes) have.Add(p.name);
            foreach (var n in names)
            {
                if (string.IsNullOrEmpty(n) || have.Contains(n)) continue;
                var r = Recorder.Get(n);
                if (r == null || !r.isValid) continue;
                passes.Add(new Pass { name = n, rec = r });
            }
            foreach (var p in passes)
            {
                p.rec.enabled = true;
                p.gpuNs = p.cpuNs = 0;
                p.frames = 0;
            }
        }

        /// <summary>One frame's readings (each recorder holds the last finished frame's).</summary>
        public static void Record()
        {
            if (!Requested) return;
            for (int i = 0; i < passes.Count; i++)
            {
                var p = passes[i];
                long g = p.rec.gpuElapsedNanoseconds, c = p.rec.elapsedNanoseconds;
                if (g <= 0 && c <= 0) continue;
                if (g > 0) p.gpuNs += g;
                if (c > 0) p.cpuNs += c;
                p.frames++;
            }
        }

        /// <summary>The capture's rows (GPU ms a frame over all the capture's frames), into the passes file.</summary>
        public static void End(string preset, int frames, string basePath)
        {
            if (!Requested || frames <= 0) return;
            var list = new List<Pass>(passes);
            list.Sort((a, b) => b.gpuNs.CompareTo(a.gpuNs));
            foreach (var p in list)
            {
                double gpu = p.gpuNs / 1e6 / frames, cpu = p.cpuNs / 1e6 / frames;
                if (gpu < 0.005 && cpu < 0.02) continue;
                csv.AppendLine(string.Join(",", preset, CheckReport.Field(p.name), gpu.ToString("0.000", CultureInfo.InvariantCulture), cpu.ToString("0.000", CultureInfo.InvariantCulture), p.frames.ToString(CultureInfo.InvariantCulture)));
            }
            foreach (var p in passes) p.rec.enabled = false;
            File.WriteAllText(basePath + "-passes.csv", csv.ToString());
        }

        // ------------------------------------------------------------------ effects switched off

        static readonly string[] SWITCHES = { "surf", "clouds", "fogsun", "gradeshade", "haze", "ao", "ssr", "msaa", "shadows", "surfaniso", "macro", "skyocc", "depthprime", "hall", "air", "wind", "puffs", "leaves", "precip", "tracks" };
        static HashSet<string> off;
        static bool hooked;

        /// <summary>The switches asked for, checked; false (and an error logged) for one it does not know.</summary>
        public static bool ReadSwitches()
        {
            off = new HashSet<string>();
            string s = BenchRun.Arg("-wareflowBenchOff");
            if (s == null) return true;
            foreach (var part in s.Split(','))
            {
                string id = part.Trim();
                if (id.Length == 0) continue;
                if (Array.IndexOf(SWITCHES, id) < 0)
                {
                    Debug.LogError($"WareFlow bench: -wareflowBenchOff knows {string.Join(", ", SWITCHES)}, not \"{id}\".");
                    return false;
                }
                off.Add(id);
            }
            if (off.Count > 0 && !hooked)
            {
                hooked = true;
                RenderPipelineManager.beginContextRendering += (ctx, cams) => Frame();
            }
            // the exhaust, spray, dust and vapour (WorldEffects) never made
            WorldView.BenchNoPuffs = off.Contains("puffs");
            // the trees' leaf cards and the rain and snow drawn on the GPU (graphics round 8: WorldLeaves, WorldPrecip): the
            // crowns as before, and the old rain and snow
            WorldView.NoLeafCards = off.Contains("leaves");
            WorldView.BenchNoPrecip = off.Contains("precip");
            WorldView.NoTracks = off.Contains("tracks");
            if (off.Count > 0) Debug.Log($"WareFlow bench: switched off for this run: {string.Join(", ", off)}.");
            return true;
        }

        /// <summary>What this run changed (the bench's "off" column): the switches, and the renderer it asked for.</summary>
        public static string Off
        {
            get
            {
                string s = off == null || off.Count == 0 ? "" : string.Join("+", off);
                string rn = BenchRun.Arg("-wareflowBenchRenderer");
                return rn == null ? s : (s.Length > 0 ? s + "+" : "") + "renderer=" + rn;
            }
        }

        /// <summary>After each preset is applied: the render pipeline's switches (renderer features, MSAA), and the renderer `-wareflowBenchRenderer name` asks for in place of the preset's.</summary>
        public static void AfterPreset()
        {
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null) return;
            string rn = BenchRun.Arg("-wareflowBenchRenderer");
            if (rn != null && Camera.main != null)
            {
                int i = GraphicsQuality.RendererIndex(asset, rn);
                if (i < 0) Debug.LogError($"WareFlow bench: no renderer \"{rn}\" in the URP asset.");
                else Camera.main.GetUniversalAdditionalCameraData().SetRenderer(i);
            }
            if (off == null || off.Count == 0) return;
            if (off.Contains("msaa")) asset.msaaSampleCount = 1;
            if (off.Contains("surfaniso")) SurfaceTextures.BenchAniso(1);
            foreach (var data in asset.rendererDataList)
            {
                if (data == null) continue;
                // "depthprime": depth priming forced on (it runs only without MSAA): the opaque pass then shades each pixel once
                if (off.Contains("depthprime") && data is UniversalRendererData urd) urd.depthPrimingMode = DepthPrimingMode.Forced;
                foreach (var f in data.rendererFeatures)
                {
                    if (f == null) continue;
                    string type = f.GetType().Name;
                    if (off.Contains("ao") && type == "ScreenSpaceAmbientOcclusion") f.SetActive(false);
                    if (off.Contains("ssr") && type == "ScreenSpaceReflectionRendererFeature") f.SetActive(false);
                }
            }
        }

        /// <summary>Just before a frame is drawn: the shader globals the systems set every frame, switched off again.</summary>
        static void Frame()
        {
            if (off == null || off.Count == 0) return;
            if (off.Contains("surf")) Shader.SetGlobalFloat("_WfSurfOn", 0);
            if (off.Contains("clouds")) Zero("_WfCloud", 2);
            if (off.Contains("fogsun")) Zero("_WfFogSun", 3);
            if (off.Contains("gradeshade")) Zero("_WfGradeShade", 3);
            if (off.Contains("haze")) Zero("_WfHaze", 0);
            if (off.Contains("skyocc")) Shader.SetGlobalVector("_WfSkyOcc", Vector4.zero);
            // the hall lit as a building, the air's haze (WorldHallLight, Daylight)
            if (off.Contains("hall")) Shader.SetGlobalVector("_WfHall", Vector4.zero);
            if (off.Contains("air")) Shader.SetGlobalVector("_WfAir", Vector4.zero);
            // the wind in the foliage (WorldWind): still, so the vertex shader skips its sway
            if (off.Contains("wind"))
            {
                var w = Shader.GetGlobalVector("_WfWind");
                w.y = 0;
                Shader.SetGlobalVector("_WfWind", w);
            }
            if (off.Contains("macro"))
            {
                var c = Shader.GetGlobalVectorArray("_WfSurfC");
                if (c != null)
                {
                    for (int i = 0; i < c.Length; i++) c[i].z = 0;
                    Shader.SetGlobalVectorArray("_WfSurfC", c);
                }
            }
            if (off.Contains("shadows") && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset a) a.shadowDistance = 0;
        }

        static void Zero(string global, int component)
        {
            var v = Shader.GetGlobalVector(global);
            v[component] = 0;
            Shader.SetGlobalVector(global, v);
        }
    }
}
