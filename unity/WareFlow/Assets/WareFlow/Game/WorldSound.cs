namespace WareFlow.Game
{
    /// <summary>What the sound reads from the world (GameAudio): the rain as drawn, and how far the roof is lifted away.</summary>
    public sealed partial class WorldView
    {
        /// <summary>
        /// How hard it is raining on screen (0..1), as the weather draws it: it eases in and out with the site's weather,
        /// carries on through a pause, and is 0 with Settings → Weather off, so the rain's sound follows what is seen.
        /// </summary>
        public float RainOnScreen => look.rain;

        /// <summary>How far the roof is lifted away right now (0 on, 1 off), easing as the cutaway does: the sound goes inside with it.</summary>
        public float RoofLifted => roofCut;
    }
}
