using System.Collections.Generic;
using Newtonsoft.Json;

namespace WareFlow.Sim
{
    // -----------------------------------------------------------------------------------------------------------------
    // Round 8: gameplay feature enhancements (Config/Gameplay8). Every field is missing until the player first uses what it
    // is for, so a save from before loads and plays as it did, and one that never uses them saves as before.
    // -----------------------------------------------------------------------------------------------------------------

    public sealed partial class GameState
    {
        /// <summary>The site's spot work: on or off, the offers open and the jobs taken (Systems/SpotWork); missing until it is first switched on.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public SpotBook spot;

        /// <summary>The site's pallets in the overflow store and what the store has cost (Systems/OverflowStore); missing until the first send.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public OverflowBook overflow;
    }

    public sealed partial class Shipment
    {
        /// <summary>The spot job a shipment carries (Systems/SpotWork); missing on every other shipment.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string spot;

        /// <summary>A trip to or from the overflow store (Systems/OverflowStore); missing on every other shipment.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public OverflowTrip? overflow;
    }

    /// <summary>What a spot job is (Config.SPOT). New kinds go at the end.</summary>
    public enum SpotKind
    {
        /// <summary>A running client's urgent extra order, express, from the stock here.</summary>
        urgent,
        /// <summary>A few more pallets on one of a client's orders before its truck docks.</summary>
        addOn,
        /// <summary>An outside firm's load: in, and out again the same day.</summary>
        through,
        /// <summary>An outside firm's load kept for a day or two, then collected.</summary>
        storage,
    }

    /// <summary>A trip to or from the overflow store (Config.OVERFLOW). New kinds go at the end.</summary>
    public enum OverflowTrip { send, recall }

    /// <summary>One spot job on offer (Config.SPOT): what it is, what it pays and when its trucks come.</summary>
    public sealed class SpotOffer
    {
        /// <summary>SPOT-dd-n: the day and the slot it came in.</summary>
        public string id;
        public SpotKind kind;
        /// <summary>Who it is for: the client (urgent, add-on) or the outside firm (through, storage), and where its pallets go.</summary>
        public string customer;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string contractId;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string destination;
        /// <summary>Where an outside firm's pallets come from (its supplier).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string origin;
        public string sku;
        public int pallets;
        /// <summary>An add-on's order.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string shipmentId;
        /// <summary>What it pays: for its pallets in (through, storage) and out, and the two together.</summary>
        public double payIn;
        public double payOut;
        public double pay;
        /// <summary>Sim times: when it came in and closes, when its arriving truck is due (through, storage; an urgent order's truck), and its going truck.</summary>
        public double opensAt;
        public double closesAt;
        public double inAt;
        public double outAt;
        /// <summary>Storage: the days it is kept.</summary>
        public int days;
        /// <summary>Some of the work falls in the night (Config.SPOT nightPay).</summary>
        public bool night;
    }

    /// <summary>A spot job taken: the offer's terms, its shipments and how it went.</summary>
    public sealed class SpotJob
    {
        public string id;
        public SpotKind kind;
        public string customer;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string contractId;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string destination;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string origin;
        public string sku;
        public int pallets;
        public double payIn;
        public double payOut;
        public double pay;
        public double inAt;
        public double outAt;
        public double takenAt;
        /// <summary>Its arriving shipment (through, storage) and its going one (every kind: an add-on's is the order it joined).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string inId;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string outId;
        /// <summary>Its arriving shipment settled (unloaded or sent away): what it brought in less what it cost, kept once the shipment has gone from the books.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? inEarned;
        /// <summary>Finished: when, and what it brought in less what it cost (penalties and claims).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? doneAt;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? earned;
        /// <summary>Finished late, short or not at all.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? missed;
    }

    /// <summary>A site's spot work (Config.SPOT).</summary>
    public sealed class SpotBook
    {
        /// <summary>Offers come in while it is on.</summary>
        public bool on;
        /// <summary>The last slot (sim time ÷ SPOT.slotMinutes) an offer could have come in.</summary>
        public int slot;
        public List<SpotOffer> offers = new List<SpotOffer>();
        /// <summary>Jobs taken, running and the last few finished.</summary>
        public List<SpotJob> jobs = new List<SpotJob>();
        /// <summary>The game day of the counts below: jobs taken and finished that day, and what they earned.</summary>
        public int day;
        public int takenToday;
        public double earnedToday;
        /// <summary>At this site since spot work was first switched on: jobs taken, finished, missed, and what they earned.</summary>
        public int taken;
        public int done;
        public int missed;
        public double earned;
    }

    /// <summary>A site's pallets in the overflow store (Config.OVERFLOW).</summary>
    public sealed class OverflowBook
    {
        /// <summary>Pallets in the store by product (sku).</summary>
        public Dictionary<string, int> held = new Dictionary<string, int>();
        /// <summary>A product an order is short of comes back from the store by itself.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? auto;
        /// <summary>The game day of the counts below: pallets sent and called back that day, and what the store cost.</summary>
        public int day;
        public int sentToday;
        public int recalledToday;
        public double feesToday;
        /// <summary>Everything the store has cost the site.</summary>
        public double fees;
    }
}
