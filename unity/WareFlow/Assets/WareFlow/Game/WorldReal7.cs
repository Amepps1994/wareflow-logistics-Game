using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Layout;

namespace WareFlow.Game
{
    /// <summary>
    /// Real-world pass 7's frame: the yard kit (WorldSite7), the trees through the seasons (WorldSeasons) and winter on the
    /// site (WorldWinter). The
    /// trucks' bodies and doors are posed with the trucks (WorldTrailers, from WorldVehicles); the sounds are GameAudioReal7's.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>How much fog the view shows now (0..1), for the sound (a ship's horn on the water: GameAudioReal7).</summary>
        public float FogNow => look.fog;

        void SyncReal7(GameState s, SiteLayout L)
        {
            // the drivers' welfare cabin and the car charging points (WorldSite7), once with the static world
            if (site7Root == null && staticRoot != null) BuildSite7(L);
            UpdateSeasons();
            UpdateWinter(L, Mathf.Min(0.25f, Time.unscaledDeltaTime));
        }
    }
}
