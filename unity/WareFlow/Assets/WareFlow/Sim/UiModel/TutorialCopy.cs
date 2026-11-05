using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Tutorial;

namespace WareFlow.Sim.UiModel
{
    /// <summary>The tabs a tutorial step can ask the player to open.</summary>
    public enum CoachTab { stock, staff, upgrades, contracts }

    /// <summary>One step of the guided first shift as its card shows it.</summary>
    public sealed class StepCopy
    {
        /// <summary>What this part of the game is, for the eyebrow ("Unloading", "Stock"…).</summary>
        public string topic;
        public string title;
        public string body;
        /// <summary>A tab to open: until it is open the card asks for it (body), then explains what is on it (points).</summary>
        public CoachTab? tab;
        /// <summary>How it works, a line each (shown with the body, or once the step's tab is open).</summary>
        public List<string> points;
    }

    /// <summary>What the step's text depends on: the doors, the destination, the size of the site and its conveyor, and the keys.</summary>
    public sealed class StepContext
    {
        public string outDock;
        public string inDock;
        public string outTo;
        public bool vans;
        public bool conveyor;
        public string roofKey = "C";
        public string opsKey;
    }

    /// <summary>
    /// The guided first shift's card text, step by step (the original `components/hud/tutorialCopy.ts`), word for word:
    /// the welcome, the delivery arriving, giving it a dock, unloading (or the conveyor at a hub), stock, loading,
    /// staff, upgrades, contracts and growing.
    /// </summary>
    public static class TutorialCopy
    {
        public static readonly Dictionary<CoachTab, string> TAB_NAME = new Dictionary<CoachTab, string>
        {
            [CoachTab.stock] = "Stock",
            [CoachTab.staff] = "Staff",
            [CoachTab.upgrades] = "Upgrades",
            [CoachTab.contracts] = "Contracts",
        };

        /// <summary>Step 3 while Dock 1 is still loading a truck.</summary>
        public static string Dock1BusyBody(string truckId, bool conveyor) =>
            conveyor
                ? $"Dock 2 is your inbound door, with a conveyor to the sorting area (Dock 1 loads orders: {truckId} is there now). Press Assign Dock 2 in the truck panel, or right-click Dock 2 in the yard."
                : $"Dock 1 is busy loading {truckId}, so press Assign Dock 2 in the truck panel, or right-click Dock 2 in the yard.";

        /// <summary>The loading step once the truck leaves (loaded, or sent off early by the player).</summary>
        public static string LeavingBody(string to, bool loaded) => $"{TUTORIAL_OUTBOUND_TRUCK} is {(loaded ? "loaded and " : "")}leaving for {to}. The step is done once it is through the gate.";

        public static StepCopy Step(int step, StepContext v)
        {
            string roof = $"The roof lifts while you watch. Press {v.roofKey}, or the roof button with the camera controls, to open it again any time; {v.opsKey ?? "I"} frames the whole warehouse floor (the Operations view).";
            switch (step)
            {
                case TUTORIAL_STEP.welcome:
                    return new StepCopy
                    {
                        topic = "Mission: your first shift",
                        title = "Welcome to WareFlow",
                        body = v.conveyor
                            ? $"You run {(v.vans ? "a small van unit" : "a distribution centre")} at Southfield. Trucks bring mail, parcels and goods in, a conveyor carries them to the sorting area, forklifts put them away, and orders go back out before their deadline."
                            : $"You run {(v.vans ? "a small van unit" : "a distribution centre")} at Southfield. Trucks bring goods in, forklifts put them away, and orders go back out before their deadline.",
                        points = new List<string>
                        {
                            "This mission walks you through one shift: unloading, stock, loading, staff, upgrades and contracts.",
                            $"Finish it for ${Format.FmtInt(TUTORIAL_REWARD.cash)} and {Js.S(TUTORIAL_REWARD.xp)} XP.",
                        },
                    };
                case TUTORIAL_STEP.arrival:
                    return new StepCopy
                    {
                        topic = "Deliveries",
                        title = "A delivery is arriving",
                        body = v.conveyor
                            ? $"{TUTORIAL_TRUCK} is pulling up to the gate with the post: cages of parcels and mail. Click it in the yard (blue marker) to see what it carries, or find it in the Trucks list on the Overview tab."
                            : $"{TUTORIAL_TRUCK} is pulling up to the gate with pallets for your racks. Click it in the yard (blue marker) to see what it carries, or find it in the Trucks list on the Overview tab.",
                    };
                case TUTORIAL_STEP.dock:
                    return new StepCopy
                    {
                        topic = "Unloading",
                        title = "Give it a dock",
                        body = "A truck can only unload at a dock door. Press the highlighted Assign Dock button in the truck panel, or right-click a free dock in the yard.",
                        points = new List<string> { "Once the tutorial is over, the yard autopilot gives trucks a dock for you. Your own orders always win." },
                    };
                case TUTORIAL_STEP.unload:
                    return v.conveyor
                        ? new StepCopy
                        {
                            topic = "Receiving",
                            title = "Watch it ride the conveyor",
                            body = $"{v.inDock ?? "Dock 2"} is your inbound door: the dock checker lifts each cage onto the conveyor, it climbs to the overhead line, runs to the sort hall and drops down a chute into a sort lane. A sorter scans, checks and labels it, then a forklift puts it away.",
                            points = new List<string>
                            {
                                "Stock only counts once a cage or pallet lands in the racks.",
                                $"Dock {v.outDock} is an outbound door: forklifts pick orders to its staging lane and load them there.",
                                "More sorters keep the lanes clear; if they fill up, the conveyor backs up to the door.",
                                roof,
                            },
                        }
                        : new StepCopy
                        {
                            topic = "Unloading",
                            title = "Watch the forklifts unload",
                            body = "A forklift lifts each pallet off the truck, a dock checker signs for it at the door, and it is carried to a free rack slot.",
                            points = new List<string> { "Stock only counts once a pallet lands in the racks.", "More forklifts, and a checker at every door, make this faster.", roof },
                        };
                case TUTORIAL_STEP.stock:
                    return new StepCopy
                    {
                        topic = "Stock management",
                        title = "Check your stock",
                        tab = CoachTab.stock,
                        body = "Open the Stock tab at the top of the screen to see what is in your racks.",
                        points = new List<string>
                        {
                            "Each product shows units on hand and what is on its way.",
                            "Red means below its reorder point: orders for it may leave short. Book a reorder, or wait for the client’s next delivery.",
                            "Storage strategy decides which rack each pallet goes to.",
                        },
                    };
                case TUTORIAL_STEP.load:
                    return new StepCopy
                    {
                        topic = "Loading",
                        title = "Send an order out",
                        body = $"{TUTORIAL_OUTBOUND_TRUCK}’s express order is picked and waiting at Dock {v.outDock}. Assign the truck to Dock {v.outDock}: a forklift loads each pallet and it leaves for {v.outTo}.",
                        points = new List<string> { "An order must be out of the gate by its leave-by time. Late ones pay less and cost reputation." },
                    };
                case TUTORIAL_STEP.staff:
                    return new StepCopy
                    {
                        topic = "Staff",
                        title = "Meet your crew",
                        tab = CoachTab.staff,
                        body = "Open the Staff tab to see who works each shift.",
                        points = new List<string>
                        {
                            "Operators drive the forklifts, one each. A forklift without one stays parked.",
                            "Dock checkers sign pallets in and out at the doors; a gate clerk checks trucks in.",
                            "Three shifts cover the day and wages are your biggest cost. Staff get faster with experience, and training speeds that up.",
                        },
                    };
                case TUTORIAL_STEP.upgrades:
                    return new StepCopy
                    {
                        topic = "Upgrades",
                        title = "Buy your first upgrade",
                        tab = CoachTab.upgrades,
                        body = "Open the Upgrades tab to spend some of your cash on the site.",
                        points = new List<string>
                        {
                            "Upgrades work straight away: forklifts, faster chargers, more racks, better software.",
                            "Buy one now. A forklift speed kit is a cheap start; Warehouse size at the top is how the site grows.",
                        },
                    };
                case TUTORIAL_STEP.contracts:
                    return new StepCopy
                    {
                        topic = "Contracts",
                        title = "Where the work comes from",
                        tab = CoachTab.contracts,
                        body = "Open the Contracts tab to see your clients.",
                        points = new List<string>
                        {
                            "Each client books deliveries and orders every day. New offers arrive every few hours.",
                            "Check the workload bar before signing: clients expect most shipments on time and leave if service stays poor.",
                            "On-time work earns XP and reputation, and both open the way to bigger things.",
                        },
                    };
                default:
                    return new StepCopy
                    {
                        topic = "Growing",
                        title = "Grow your business",
                        body = v.vans
                            ? "Your unit only takes vans. Grow it, and bigger trucks bring bigger contracts."
                            : "More work needs more room: grow your sites and open new ones.",
                        points = new List<string>
                        {
                            "Level 2 and 65 reputation: grow into a warehouse for lorries and medium contracts.",
                            "Level 3 and 75 reputation: a distribution centre for artics and large contracts.",
                            "New sites open as you level up and build reputation. The Goals tab shows what to aim for next, with a reward for each.",
                        },
                    };
            }
        }
    }
}
