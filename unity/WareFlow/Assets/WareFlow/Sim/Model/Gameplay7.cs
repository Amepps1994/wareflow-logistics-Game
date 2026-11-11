using System.Collections.Generic;
using Newtonsoft.Json;

namespace WareFlow.Sim
{
    // -----------------------------------------------------------------------------------------------------------------
    // Round 7: gameplay feature enhancements (Config/Gameplay7). Every field is missing until the player first uses what it
    // is for, so a save from before loads and plays as it did, and one that never uses them saves as before.
    // -----------------------------------------------------------------------------------------------------------------

    public sealed partial class Shipment
    {
        /// <summary>
        /// Outbound: a later time agreed with the customer (Systems/Promises): the deadline it had, when it was agreed, the
        /// game minutes it added and the dollars it took off the order. Missing on an order that keeps its first time.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public AgreedTime agreed;
    }

    public sealed partial class Shipment
    {
        /// <summary>
        /// Outbound: the back order that carries the pallets this order left without (Systems/BackOrders), and on a back order
        /// the order it follows. Missing on every other order.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string backOrder;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string backOrderOf;
    }

    public sealed partial class Contract
    {
        /// <summary>The client has an order that leaves short followed by a back order for the rest (Config.BACK_ORDER); missing: what is missing is dropped.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? backOrders;
    }

    public sealed partial class Dock
    {
        /// <summary>Kept for express and rush orders (Config.EXPRESS_DOOR, Systems/ExpressDoor); missing on every other door.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? express;
    }

    /// <summary>A forklift's side of the work (Config.FORKLIFT_ROLE): any work (as built), goods in or goods out. New roles go at the end.</summary>
    public enum ForkliftRole { any, goodsIn, goodsOut }

    public sealed partial class Forklift
    {
        /// <summary>Its side of the work (Systems/ForkliftRoles); missing on a forklift on any work.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public ForkliftRole? role;
    }

    public sealed partial class GameState
    {
        /// <summary>The site's reorder levels and what they booked today (Systems/ReorderLevels); missing until a level is first set.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public ReorderBook reorders;
    }

    /// <summary>A site's reorder levels (Config.REORDER_LEVEL): free pallets by product below which a delivery is booked.</summary>
    public sealed class ReorderBook
    {
        /// <summary>Product (sku) to its level in free pallets; a product without one has none.</summary>
        public Dictionary<string, int> levels = new Dictionary<string, int>();
        /// <summary>The game day of the counts below: deliveries the levels booked that day and their fees.</summary>
        public int day;
        public int booked;
        public double fees;
        /// <summary>The products whose level could not book a delivery (the credit line), told once until one is booked again.</summary>
        public List<string> told = new List<string>();
    }

    /// <summary>A later time agreed with a customer for one order (Config.PROMISE).</summary>
    public sealed class AgreedTime
    {
        /// <summary>The deadline (delivery at the customer, sim time) before it was moved.</summary>
        public double was;
        /// <summary>Sim time of the call.</summary>
        public double at;
        /// <summary>Game minutes it added, and the dollars it took off the order's value.</summary>
        public double minutes;
        public double discount;
    }

    public sealed partial class GameState
    {
        /// <summary>The later times customers agreed to today at this site (Systems/Promises); missing until the first.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public PromiseBook promises;
    }

    /// <summary>A site's later times agreed in one game day, by client (the customer's name on the order).</summary>
    public sealed class PromiseBook
    {
        /// <summary>The game day the counts are for: a new day starts them again.</summary>
        public int day;
        public Dictionary<string, int> byClient = new Dictionary<string, int>();
        /// <summary>Later times agreed that day, and the dollars they took off.</summary>
        public int count;
        public double discounts;
    }
}
