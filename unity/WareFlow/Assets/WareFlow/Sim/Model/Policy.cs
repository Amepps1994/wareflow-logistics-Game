using System.Collections.Generic;
using Newtonsoft.Json;

namespace WareFlow.Sim
{
    // -----------------------------------------------------------------------------------------------------------------
    // How the player runs a site (gameplay depth, round 3): pay, the crews' pallet bonus, the energy contract and the
    // charging rule. Every field is missing while it is as the site was built, so a site nobody has changed saves as before.
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>The site's pay against the local market (Config.Pay): below it, at it (as built), or above it.</summary>
    public enum PayLevel { below, market, above }

    /// <summary>How the site buys its electricity (Config.Energy): one flat rate (as built), or time-of-use rates.</summary>
    public enum EnergyTariff { flat, timeOfUse }

    /// <summary>
    /// When forklifts go to charge (Config.Energy): as needed (as built), topped up overnight as well, or topped up overnight
    /// and kept off the chargers through the evening peak unless nearly flat.
    /// </summary>
    public enum ChargeRule { asNeeded, nightTopUp, avoidPeak }

    public sealed class SitePolicy
    {
        /// <summary>The site's pay (Config.Pay); missing at the market rate.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public PayLevel? pay;
        /// <summary>The shifts whose crews earn the pallet bonus (Config.Pay BONUS); missing while none does.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<ShiftId> bonus;
        /// <summary>The pallet bonus paid today, and the day it is for; missing until the first is paid.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? bonusToday;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? bonusDay;
        /// <summary>The energy contract (Config.Energy); missing on the flat rate.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public EnergyTariff? tariff;
        /// <summary>The charging rule (Config.Energy); missing as needed.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public ChargeRule? charging;
        /// <summary>What the chargers' electricity cost today against the flat rate (+ dearer, − cheaper), and the day; missing on the flat rate.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? energyDeltaToday;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? energyDay;
        /// <summary>The game day the energy contract was last changed (it can change once a day); missing until it is.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? tariffDay;
    }
}
