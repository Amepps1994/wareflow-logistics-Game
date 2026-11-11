using System.Collections.Generic;
using Newtonsoft.Json;

namespace WareFlow.Sim
{
    // -----------------------------------------------------------------------------------------------------------------
    // Stock control and the racking (round 5, Config/StockControl): goods-in counts against the advice note, cycle counts,
    // shipping short, damage to the racking and the morning rack walk; on the real books the shrinkage allowance and
    // corporation tax. Every field is missing until it is first used, so a save from before loads and plays as it did.
    // -----------------------------------------------------------------------------------------------------------------

    public sealed partial class GameState
    {
        /// <summary>The site's stock control and racking (Systems/StockSystem, Systems/Racking); missing until first used.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public StockState stock;
    }

    public sealed partial class Pallet
    {
        /// <summary>Sim time a count last confirmed its records (a cycle count or a recount); missing until it is counted.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? countedAt;
        /// <summary>
        /// It came off its truck holding more or less than its advice note said and nobody counted it at the door: the dock
        /// it was signed for unchecked at. Missing otherwise, and once a count or a scan has put its records right.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string uncheckedAt;
        /// <summary>A count found its records wrong (the inventory mismatch card): the system recounts it once the card is answered, before it can go to an order. Missing otherwise.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? flagged;
        /// <summary>A customer return, still to be graded at the sort scan (Config/StockControl RETURNS); missing otherwise.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? returns;
    }

    public sealed partial class Shipment
    {
        /// <summary>Outbound: units the customer found short of what the pallets' records said, and the pallets; missing while none.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? unitsShort;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? palletsShort;
        /// <summary>Outbound: what the missing units were worth (dollars); missing while none.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? shortValue;
        /// <summary>Inbound: units short (+) or over (−) of its advice note, counted and noted on its delivery note at the door; missing while none.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? osd;
        /// <summary>Inbound: a load of the client's customers' returns, to be graded at the sort; missing on every other delivery.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? returns;
    }

    public sealed partial class SlotState
    {
        /// <summary>Out of use: its racking is damaged (Racking), so nothing goes into it until it is repaired. Missing otherwise.</summary>
        [JsonProperty("out", NullValueHandling = NullValueHandling.Ignore)] public bool? isOut;
    }

    public sealed partial class DayRecord
    {
        /// <summary>The day's stock control and racking (Config/StockControl); missing on days before them, and on a day with none.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public StockDay stock;
    }

    /// <summary>A day of stock control: goods in, cycle counts and what they found, orders that went short, the racking.</summary>
    public sealed class StockDay
    {
        /// <summary>Goods pallets off their trucks today, and how many of them nobody counted at the door.</summary>
        public int received;
        public int @unchecked;
        /// <summary>Pallets a dock checker found short or over and noted on the delivery note.</summary>
        public int noted;
        /// <summary>Cycle counts made, how many found a pallet's records wrong, and the units they put right (+ missing, − found).</summary>
        public int counts;
        public int found;
        public double units;
        /// <summary>Pallets that went out short of their records (the customers' claims).</summary>
        public int shortShipped;
        /// <summary>Knocks to the racking, and the bays found damaged amber or red.</summary>
        public int strikes;
        public int damaged;
        /// <summary>Returned pallets graded at the sort, and the units found unsellable.</summary>
        public int returns;
        public double scrapped;
    }

    /// <summary>Damage to the racking (Config/StockControl RACKING): amber or red, and a collapse.</summary>
    public enum RackGrade { amber, red, collapsed }

    /// <summary>One damaged bay of racking: where, how bad, when it was found and when it is to be repaired.</summary>
    public sealed class RackDamage
    {
        /// <summary>RD-1…</summary>
        public string id;
        /// <summary>The rack face and the bay (layout SlotDef.group and .bay), its name, and its positions.</summary>
        public int group;
        public int bay;
        public string label;
        public List<string> slots = new List<string>();
        public RackGrade grade;
        /// <summary>Sim time it was struck, and by which forklift.</summary>
        public double at;
        public string forkliftId;
        /// <summary>Sim time it was found (reported by the driver or at the rack walk); missing while nobody knows.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? foundAt;
        /// <summary>The driver reported it at once.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? reported;
        /// <summary>Sim time the contractor repairs it (booked once found), and whether that is a call-out.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? repairAt;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? callout;
        /// <summary>Its decision card (a red bay), once raised.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string eventId;
    }

    /// <summary>One client's stock this month at a site (the real books' shrinkage allowance): the value received for it, and lost (net).</summary>
    public sealed class ClientStock
    {
        public double received;
        public double lost;
    }

    /// <summary>A site's stock control and racking (Systems/StockSystem, Systems/Racking).</summary>
    public sealed class StockState
    {
        /// <summary>Cycle counts switched off at this site (Stock tab); missing while they run, as built.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? countsOff;
        /// <summary>The cycle count in hand (one at a time); missing when none.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string countTask;
        /// <summary>The game hour (Helpers.GameHourOf) the last count was started in, and how many started in it.</summary>
        public int countHour = -1;
        public int countsInHour;
        /// <summary>Today so far.</summary>
        public StockDay today = new StockDay();
        /// <summary>Damaged bays not yet repaired; missing while none.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<RackDamage> racking;
        /// <summary>The last day the morning rack walk was made, and the damage records numbered so far.</summary>
        public int walkDay = -1;
        public int rackSeq;
        /// <summary>The real books: the career month the clients' stock below is for, and each client's; missing on a classic career.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? lossMonth;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Dictionary<string, ClientStock> losses;
    }

    public sealed partial class BusinessState
    {
        /// <summary>
        /// Corporation tax (Config/StockControl TAX): the last career month assessed, tax set aside and not yet paid, losses
        /// carried forward, and the tax paid so far. Missing until the first month is assessed.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? taxMonth;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? taxDue;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? taxLosses;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? taxPaid;
    }
}
