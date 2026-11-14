using Newtonsoft.Json;

namespace WareFlow.Sim
{
    // -----------------------------------------------------------------------------------------------------------------
    // Round 8, the office and the staff: start-of-shift briefings (Config.Briefings). Missing while off, so a site that
    // never turns them on saves as before.
    // -----------------------------------------------------------------------------------------------------------------

    public sealed partial class Staffing
    {
        /// <summary>Every floor shift with a lead holds a briefing before it starts (Config.Briefings); missing while off.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? briefings;
    }
}
