using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace WareFlow.Game
{
    /// <summary>
    /// The post-processing look: one global Volume on the camera with a neutral profile apart from a bloom that catches
    /// only what glows at night. The camera keeps post-processing on (GraphicsQuality.ApplyCamera) for FSR, SMAA, FXAA
    /// and dithering; this makes sure that brings in no look of its own:
    ///  - tone mapping None: VertexLit tone-maps in the shader (PbrNeutral), and URP's would tone-map twice and change
    ///    the palette (URP's LDR grading then only clamps at 1 and applies its colour LUT, which is the identity here to
    ///    within its 8-bit steps);
    ///  - no vignette (the HUD's panels sit at the edges) and neutral colour adjustments;
    ///  - bloom with a threshold of 1.1 (URP's gamma units: about 1.23 in linear light, with URP's fixed soft knee of half
    ///    that), so it takes only the night's glow, which the shaders add after their tone map and push above 1 (lamps,
    ///    lit windows, signs: _WfGlow), and leaves everything at or below 1 nearly alone (a pixel at 1.0 adds about 6 % of
    ///    itself). Its strength follows <see cref="Night"/>, from 0 by day (URP then skips bloom altogether) to the look's
    ///    own (0.5) at full night; its clamp (16) keeps one stray bright pixel from flooding the screen.
    /// Each preset's look is a VolumeProfile in Resources (WareFlowPostUltra: half-resolution bloom with high-quality
    /// filtering; WareFlowPost, High: quarter resolution, a cheap glow for the integrated GPUs that run High; WareFlowPostBalanced: quarter resolution, the cheaper dual blur;
    /// Low draws without one). They are assets, not built in code, because the build keeps bloom's shader variants only
    /// for profiles it finds in the project (one with high-quality filtering, one without). The game draws with a copy
    /// made here, so the strength can change every frame without touching the asset (or saving it from the editor).
    /// The URP asset's own volume profile is the neutral DefaultVolumeProfile, so nothing else applies.
    ///
    /// The Ultra and High looks also carry URP's screen-space reflections (its renderer feature is on the Ultra and
    /// High renderers; the scripting define URP_SCREEN_SPACE_REFLECTION turns the feature on in URP 17.6): wet ground,
    /// puddles, the hall's sealed floor and glossy paint reflect what stands on and around them, where the sky
    /// cubemap alone could only give them the sky. Ultra traces at half resolution with a depth pyramid and a Gaussian
    /// blur for rough reflections; High at half resolution with a cheaper linear march and box blur, and only while the
    /// ground is wet (<see cref="Wet"/>), when the reflections matter most, so a dry day costs the integrated GPUs nothing.
    /// </summary>
    public static class PostStack
    {
        /// <summary>A post look's runtime copy, its bloom, and the bloom's strength at full night (the asset's).</summary>
        sealed class Look
        {
            public VolumeProfile profile;
            public Bloom bloom;
            public float nightBloom;
#if URP_SCREEN_SPACE_REFLECTION
            public ScreenSpaceReflectionVolumeSettings ssr;
#endif
        }

        /// <summary>
        /// The copies made so far, by asset name (kept, so switching presets back makes no new one; with the editor's
        /// domain reload off they outlive a play session, so an asset edited in the editor shows after its next reload).
        /// </summary>
        static readonly Dictionary<string, Look> looks = new Dictionary<string, Look>();
        static Look look;
        static Volume volume;
        static float night, wet;
        /// <summary>When the screen-space reflections run (the preset's): 0 never, 1 while the ground is wet, 2 always.</summary>
        static int reflections;

        /// <summary>Below this much night the bloom is off, so dusk and dawn do not pay for a bloom nobody sees.</summary>
        const float NIGHT_FROM = 0.02f;

        /// <summary>
        /// 0 by day, 1 at night (Daylight's night, set every frame from WorldView): the bloom's strength follows it. A
        /// parameter's value is a plain field, so this costs nothing per frame.
        /// </summary>
        public static float Night
        {
            get => night;
            set
            {
                night = value;
                if (look == null || look.bloom == null) return;
                look.bloom.intensity.value = value > NIGHT_FROM ? look.nightBloom * value : 0;
            }
        }

        /// <summary>
        /// Put the post look `post` (a VolumeProfile in Resources) on the camera's global Volume, or switch the Volume off
        /// (null: URP's neutral defaults then apply). Called from GraphicsQuality.ApplyCamera whenever the Graphics
        /// setting changes; the Volume is made the first time, and again after a scene change took the old one.
        /// </summary>
        public static void Apply(Camera cam, string post, int reflect = 0)
        {
            reflections = reflect;
            if (cam == null) return;
            if (volume == null || volume.gameObject != cam.gameObject)
            {
                volume = cam.GetComponent<Volume>();
                if (volume == null)
                {
                    volume = cam.gameObject.AddComponent<Volume>();
                    // in edit mode (SceneTools.Shot's pictures, in a scene of their own) never saved with a scene; in play
                    // mode it goes with the scene like any component added at run time
                    if (!Application.isPlaying) volume.hideFlags = HideFlags.DontSave;
                }
                volume.isGlobal = true;
                volume.priority = 10;
                volume.weight = 1;
            }
            look = post != null ? LookFor(post) : null;
            volume.sharedProfile = look != null ? look.profile : null;
            volume.enabled = look != null;
            Night = night;
            Reflect();
        }

        /// <summary>How wet the ground is (WorldWeather, 0..1): on High the screen-space reflections run only while it is wet.</summary>
        public static float Wet
        {
            get => wet;
            set
            {
                wet = value;
                Reflect();
            }
        }

        /// <summary>The reflections on or off for the preset and the weather (a parameter's value is a plain field: setting it costs nothing).</summary>
        static void Reflect()
        {
#if URP_SCREEN_SPACE_REFLECTION
            if (look == null || look.ssr == null) return;
            bool on = reflections >= 2 || (reflections == 1 && wet > 0.05f);
            var mode = on ? ScreenSpaceReflectionVolumeSettings.ReflectionMode.OpaquesOnly : ScreenSpaceReflectionVolumeSettings.ReflectionMode.Disabled;
            if (look.ssr.mode.value != mode) look.ssr.mode.value = mode;
#endif
        }

        /// <summary>The runtime copy of a post look, made the first time it is asked for (a neutral, empty one if the asset is missing).</summary>
        static Look LookFor(string name)
        {
            if (looks.TryGetValue(name, out var have) && have.profile != null) return have;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = name + " (runtime)";
            profile.hideFlags = HideFlags.DontSave;
            var source = Resources.Load<VolumeProfile>(name);
            if (source == null) Debug.LogWarning($"WareFlow: no post look {name} in Resources; drawing without bloom.");
            else
                foreach (var c in source.components)
                {
                    if (c == null) continue;
                    // a component of its own (its parameters are copied with it), so the asset's is never changed
                    var mine = Object.Instantiate(c);
                    mine.name = c.name;
                    mine.hideFlags = HideFlags.DontSave;
                    profile.components.Add(mine);
                }
            profile.TryGet(out Bloom bloom);
            var made = new Look { profile = profile, bloom = bloom, nightBloom = bloom != null ? bloom.intensity.value : 0 };
#if URP_SCREEN_SPACE_REFLECTION
            profile.TryGet(out made.ssr);
#endif
            looks[name] = made;
            return made;
        }
    }
}
