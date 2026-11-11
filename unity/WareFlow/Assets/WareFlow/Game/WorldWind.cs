using UnityEngine;
using WareFlow.Sim;

namespace WareFlow.Game
{
    /// <summary>
    /// The wind in the trees (graphics round 7): every tree's crown, hedge and shrub on and round the site moves with the
    /// breeze the flags stream in (WorldSiteKit), from the same way and as hard. The sway itself is worked out per vertex
    /// in VertexLit (WfWind: crowns lean downwind as a gust runs through and sway back about their own period, gusts
    /// running across the site in bands, the leaves stirring; WfSurface turns patches of leaves so the light on a crown
    /// shimmers, with the finer shading); this sets the one global it reads, `_WfWind`: the way the wind blows, how hard
    /// it moves the foliage and its clock.
    ///
    /// A fresh breeze most days moves the treetops a little; rain and snow bring more, and fog comes with still air. The
    /// clock stops while the game is paused (the world stands still, as the rain does); Reduced motion keeps the foliage
    /// still and upright.
    /// </summary>
    public sealed partial class WorldView
    {
        static readonly int WIND_ID = Shader.PropertyToID("_WfWind");

        /// <summary>The wind's clock (real seconds the game has run with the foliage moving).</summary>
        float windClock;

        /// <summary>How hard the wind moves the foliage now (0..1), eased so a change of weather never jolts the trees.</summary>
        float windSway = -1;

        /// <summary>What the foliage takes of the wind (0 still .. 1 a gale), for the debug and the pictures.</summary>
        public float WindSway => Mathf.Max(0, windSway);

        /// <summary>Set the wind for this frame (from Update; `paused` the game's clock stopped).</summary>
        void UpdateWind(GameState s, bool paused)
        {
            bool calm = GameSettings.Calm;
            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            if (!paused && !calm) windClock += dt;
            // the flags' breeze (WorldSiteKit.SyncKit): a fresh breeze most days, more in rain and snow, a lull now and then
            float gust = 0.55f + 0.25f * Mathf.Sin((float)s.time * 0.013f) + 0.15f * Mathf.Sin((float)s.time * 0.051f + 1.3f);
            float strength = Mathf.Clamp01(gust + 0.35f * Mathf.Max(look.rain, look.snow));
            // what that does to the trees: a breeze barely stirs them, a strong wind bends them; fog lies in still air
            float want = strength * strength * 0.8f * (1 - 0.7f * look.fog);
            if (calm) want = 0;
            windSway = windSway < 0 ? want : windSway + (want - windSway) * Mathf.Min(1, dt * 0.5f);
            // the flags' way (WorldSiteKit.UpdateFlags): roughly from the south-west, swinging with the weather's drift
            float dir = Mathf.PI * 0.12f + Mathf.Clamp(wind, -4, 4) * 0.05f;
            Shader.SetGlobalVector(WIND_ID, new Vector4(Mathf.Cos(dir), windSway, Mathf.Sin(dir), windClock));
        }
    }
}
