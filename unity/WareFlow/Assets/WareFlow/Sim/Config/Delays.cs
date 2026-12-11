using System.Collections.Generic;

namespace WareFlow.Sim.Config
{
    public sealed class DelayCauseDef
    {
        /// <summary>Short label for charts and lists.</summary>
        public string label;
        /// <summary>Completes "lost N min …" in notices.</summary>
        public string doing;
        /// <summary>What helps, in plain words.</summary>
        public string advice;
        /// <summary>Upgrade that addresses it, if any.</summary>
        public UpgradeId? upgrade;
        /// <summary>The advice where the building has no room for that upgrade until it grows (ui-model/delays causeAdvice).</summary>
        public string adviceGrow;
        /// <summary>The advice where the site already has all of that upgrade it can take.</summary>
        public string adviceHave;
        /// <summary>Fixed by crewing (Staff tab).</summary>
        public bool staff;
        /// <summary>Outside the site's control.</summary>
        public bool external;
    }

    /// <summary>The delay causes' words (the original `config/delays.ts`).</summary>
    public static class Delays
    {
        /// <summary>Every cause, in the order the breakdown lists them when equal.</summary>
        public static readonly DelayCause[] DELAY_CAUSES =
        {
            DelayCause.dock, DelayCause.assign, DelayCause.forklift, DelayCause.lanes, DelayCause.picking, DelayCause.stock, DelayCause.storage,
            DelayCause.sorting, DelayCause.gate, DelayCause.traffic, DelayCause.fault, DelayCause.road, DelayCause.weather,
        };

        public static readonly Dictionary<DelayCause, DelayCauseDef> DELAY = new Dictionary<DelayCause, DelayCauseDef>
        {
            [DelayCause.dock] = new DelayCauseDef
            {
                label = "Waiting for a dock",
                doing = "waiting for a free dock",
                advice = "Add a dock, or shorten each truck’s stay with more forklifts and a dock checker at every door.",
                upgrade = UpgradeId.extraDock,
                adviceGrow = "This building has no room for another dock: growing it (Upgrades, Warehouse size) adds doors. Meanwhile, shorten each truck’s stay with more forklifts and a dock checker at every door.",
                adviceHave = "Every dock this building takes is built: shorten each truck’s stay with more forklifts and a dock checker at every door.",
            },
            [DelayCause.assign] = new DelayCauseDef
            {
                label = "Waiting for a dock assignment",
                doing = "waiting to be sent to a free dock",
                advice = "Docks stood free meanwhile: assign them yourself as trucks check in, or let Operations software run a quicker yard autopilot.",
                upgrade = UpgradeId.opsSoftware,
                adviceHave = "Docks stood free meanwhile: assign them yourself as trucks check in.",
            },
            [DelayCause.forklift] = new DelayCauseDef
            {
                label = "Waiting for forklifts",
                doing = "waiting at the door for a forklift",
                advice = "Buy another forklift and keep every forklift crewed; automated sorting and the speed kit make each one faster.",
                upgrade = UpgradeId.buyForklift,
                adviceHave = "The fleet is as large as it goes: keep every forklift crewed; automated sorting and the speed kit make each one faster.",
            },
            [DelayCause.lanes] = new DelayCauseDef
            {
                label = "Waiting for a lane",
                doing = "waiting while the lanes its pallets go through were full",
                advice = "Only one forklift fits in a dock lane, a rack aisle or the sorting area at a time, so jobs waited their turn in the list instead of queueing on the cross aisle, and more forklifts would only wait too. More docks and rack aisles spread the work over more lanes, a conveyor from a dock (its panel) takes deliveries to the sorting area without a forklift, and a breakdown in a lane shuts it until it is repaired.",
            },
            [DelayCause.picking] = new DelayCauseDef
            {
                label = "Waiting for picks",
                doing = "waiting at the door for its picks",
                advice = "Operations software picks each order from the stock nearest its door and dispatches by deadline; or set forklifts to favour outbound work.",
                upgrade = UpgradeId.opsSoftware,
                adviceHave = "Set forklifts to favour outbound work (Settings, Operations).",
            },
            [DelayCause.stock] = new DelayCauseDef
            {
                label = "Waiting for stock",
                doing = "waiting for stock to arrive",
                advice = "Reorder products that run low before orders need them.",
            },
            [DelayCause.storage] = new DelayCauseDef
            {
                label = "Racks full",
                doing = "waiting for rack space",
                advice = "Expand storage, or ship stock out faster than it arrives.",
                upgrade = UpgradeId.expandedStorage,
                adviceGrow = "This building has no room for more racks: growing it (Upgrades, Warehouse size) adds rack lines. Meanwhile, ship stock out faster than it arrives.",
                adviceHave = "Every rack line this building takes is built: ship stock out faster than it arrives.",
            },
            [DelayCause.sorting] = new DelayCauseDef
            {
                label = "Sorting area full",
                doing = "waiting for room on the conveyor",
                advice = "Every sort lane was full, so the conveyor backed up to the door: more sorters on each shift scan the lanes clear sooner, and free forklifts put the sorted pallets away.",
                staff = true,
            },
            [DelayCause.gate] = new DelayCauseDef
            {
                label = "Gate queue",
                doing = "queuing at the gate",
                advice = "Put a gate clerk on every shift (two run a fast lane); the improved yard speeds check-in.",
                staff = true,
            },
            [DelayCause.traffic] = new DelayCauseDef
            {
                label = "Yard traffic",
                doing = "held up by traffic in the yard",
                advice = "The improved yard speeds every manoeuvre and the yard tractor guides trucks onto the docks.",
                upgrade = UpgradeId.improvedYard,
                adviceHave = "The yard tractor guides trucks onto the docks, and the Dock schedule can spread arrivals so fewer meet in the yard.",
            },
            [DelayCause.fault] = new DelayCauseDef
            {
                label = "Dock faults",
                doing = "waiting for a dock repair",
                advice = "Repair dock faults straight away instead of waiting for them to clear.",
            },
            [DelayCause.road] = new DelayCauseDef
            {
                label = "Late on the road",
                doing = "stuck in traffic on the road",
                advice = "Traffic on the public road made trucks late; nothing at the site can fix that.",
                external = true,
            },
            [DelayCause.weather] = new DelayCauseDef
            {
                label = "Weather on the road",
                doing = "held up by the weather on the road",
                advice = "Rain, fog or snow slowed trucks on their way here; the forecast in the top bar says when it passes, so loads due then can be given a little more time.",
                external = true,
            },
        };

        /// <summary>Shorter delays than this (game minutes) are not worth naming in a notice.</summary>
        public const double DELAY_NOTICE_MIN = 3;
    }
}
