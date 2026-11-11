using System.Collections.Generic;
using Newtonsoft.Json;

namespace WareFlow.Sim
{
    // -----------------------------------------------------------------------------------------------------------------
    // Round 7, levels and progression: the perks the company has taken with its network levels' perk points
    // (Config/Perks). Missing until the first is taken, so a career that never takes one saves exactly as before, and a
    // save from before perks loads with all its earned points to spend.
    // -----------------------------------------------------------------------------------------------------------------

    public sealed partial class Progress
    {
        /// <summary>Perks taken (Config/Perks ids), in the order they were taken; missing until the first.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<string> perks;
    }
}
