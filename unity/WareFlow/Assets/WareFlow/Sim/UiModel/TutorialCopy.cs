using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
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

    /// <summary>What the step's text depends on: the doors, the destination, the size of the site and its conveyor, whether it is a parcel hub, and the keys.</summary>
    public sealed class StepContext
    {
        public string outDock;
        public string inDock;
        public string outTo;
        public bool vans;
        public bool conveyor;
        /// <summary>A parcel hub: deliveries come in at the north wall's inbound doors (inDock names the delivery's), orders go out at the south wall's.</summary>
        public bool hub;
        public string roofKey = "C";
        public string opsKey;
        /// <summary>The key for the next thing that needs attention, as the player has bound it (null: N).</summary>
        public string nextKey;
        /// <summary>The key that opens the last day report again, as the player has bound it (null: Y; "": none, another shortcut has it first).</summary>
        public string reportKey;
        /// <summary>The pause key and the speed keys as the HUD names them (null: Space, and 1 to 4); neither can be moved.</summary>
        public string pauseKey, speedKeys;
    }

    /// <summary>
    /// The guided first shift's card text, step by step (the original `components/hud/tutorialCopy.ts`), word for word:
    /// the welcome, the delivery arriving, giving it a dock, unloading (or the conveyor at a hub), stock, loading,
    /// staff, upgrades, contracts and growing. A parcel hub (every new career since the hub came) has its own welcome,
    /// door, unloading and crew text, which the original never had: its deliveries come in at the north wall, ride the
    /// conveyor to the sort hall's chutes and are pushed to the holding rows by the sorters. Three lines the original
    /// never had come last on their cards: the pause and speed keys on the welcome, Needs attention at the loading step
    /// and the day report at midnight on the last card.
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

        /// <summary>
        /// Step 3 at a parcel hub: the delivery's inbound door by name (the south wall's loading doors refuse it), and the
        /// truck loading at Dock 1, if there is one, so the player knows why that door is not the one.
        /// </summary>
        public static string HubDockBody(string inDoor, string dock1Truck) =>
            $"Deliveries come in at {inDoor} in the north wall, with a conveyor to the sort hall (the docks in the south wall load orders{(dock1Truck != null ? $": {dock1Truck} is at Dock 1 now" : "")}). Press Assign {inDoor} in the truck panel, or right-click {inDoor} in the yard.";

        /// <summary>The truck panel's note on the guided shift's delivery while it waits for a door: at a hub, the inbound door it unloads at.</summary>
        public static string TruckPanelNote(bool hub, string inDoor, string dock1Truck) =>
            hub
                ? $"Deliveries come in at {inDoor} in the north wall. Click “Assign {inDoor}” below, or right-click {inDoor} in the yard."
                : !string.IsNullOrEmpty(dock1Truck)
                    ? $"Dock 1 is busy loading {dock1Truck}. Click “Assign Dock 2” below, or right-click Dock 2 in the yard."
                    : "Click the highlighted “Assign Dock” button below (that dock is free), or right-click a free dock in the yard.";

        /// <summary>The loading step once the truck leaves (loaded, or sent off early by the player).</summary>
        public static string LeavingBody(string to, bool loaded) => $"{TUTORIAL_OUTBOUND_TRUCK} is {(loaded ? "loaded and " : "")}leaving for {to}. The step is done once it is through the gate.";

        /// <summary>
        /// A step whose card is there to be read, with nothing for the player to do in the world: the welcome, the four tab
        /// steps (a tab to open, then Next, Not now or a purchase, all done from the HUD and all working with the clock
        /// stopped) and growing. Not the yard steps (finding the delivery, giving it a door, watching it unload, docking the
        /// order's truck), whose work happens in the world as it runs. Settings → Accessibility's Pause while reading stops
        /// the clock for these (TutorialContext.ReadingCard); the shift's waits for the player are game minutes, so they wait
        /// with it.
        /// </summary>
        public static bool ReadingStep(int step)
        {
            switch (step)
            {
                case TUTORIAL_STEP.welcome:
                case TUTORIAL_STEP.stock:
                case TUTORIAL_STEP.staff:
                case TUTORIAL_STEP.upgrades:
                case TUTORIAL_STEP.contracts:
                case TUTORIAL_STEP.grow:
                    return true;
                default:
                    return false;
            }
        }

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
                        body = v.hub
                            ? $"You run {(v.vans ? "a small parcel hub" : "a parcel hub")} at Southfield. Trucks bring mail, parcels and goods in at the north wall, a conveyor carries them to the sort hall, sorters push them to the holding rows, and orders go back out from the south wall before their deadline."
                            : v.conveyor
                            ? $"You run {(v.vans ? "a small van unit" : "a distribution centre")} at Southfield. Trucks bring mail, parcels and goods in, a conveyor carries them to the sorting area, forklifts put them away, and orders go back out before their deadline."
                            : $"You run {(v.vans ? "a small van unit" : "a distribution centre")} at Southfield. Trucks bring goods in, forklifts put them away, and orders go back out before their deadline.",
                        points = new List<string>
                        {
                            "This mission walks you through one shift: unloading, stock, loading, staff, upgrades and contracts.",
                            $"Finish it for ${Format.FmtInt(TUTORIAL_REWARD.cash)} and {Js.S(TUTORIAL_REWARD.xp)} XP.",
                            // the keys that stay where they are (GameRunner: Space, and the top row's 1 to 4 by where they sit)
                            $"Press {v.pauseKey ?? "Space"} to pause or resume. Keys {v.speedKeys ?? "1 to 4"} set the speed, from normal up to 8×; the buttons by the clock do the same.",
                        },
                    };
                case TUTORIAL_STEP.arrival:
                    return new StepCopy
                    {
                        topic = "Deliveries",
                        title = "A delivery is arriving",
                        body = v.conveyor || v.hub
                            ? $"{TUTORIAL_TRUCK} is pulling up to the gate with the post: cages of parcels and mail. Click it in the yard (blue marker) to see what it carries, or find it in the Trucks list on the Overview tab."
                            : $"{TUTORIAL_TRUCK} is pulling up to the gate with pallets for your racks. Click it in the yard (blue marker) to see what it carries, or find it in the Trucks list on the Overview tab.",
                    };
                case TUTORIAL_STEP.dock:
                    return new StepCopy
                    {
                        topic = "Unloading",
                        title = "Give it a dock",
                        body = v.hub
                            ? HubDockBody(v.inDock ?? "Inbound door 1", null)
                            : "A truck can only unload at a dock door. Press the highlighted Assign Dock button in the truck panel, or right-click a free dock in the yard.",
                        points = new List<string>
                        {
                            "Once the tutorial is over, the yard autopilot gives trucks a dock for you. Your own orders always win.",
                            // the shift never holds the yard all day (ProgressionSystem.TUTORIAL_WAIT_YARD and TUTORIAL_WAIT_OWN)
                            $"If a step waits {Js.S(ProgressionSystem.TUTORIAL_WAIT_YARD)} minutes, the autopilot takes over your clients’ trucks; after {Js.S(ProgressionSystem.TUTORIAL_WAIT_OWN)} it docks this one too.",
                        },
                    };
                case TUTORIAL_STEP.unload:
                    // at a hub no forklift touches a delivery: the loop sorter finds each cage a chute, the sorters push them to the holding rows
                    if (v.hub)
                        return new StepCopy
                        {
                            topic = "Receiving",
                            title = "Watch it ride the conveyor",
                            body = $"{v.inDock ?? "Inbound door 1"} is your inbound door: the dock checker lifts each cage onto the conveyor, it climbs to the overhead line and runs to the sort hall, where the loop sorter carries it round to the first free chute. A sorter scans it at the chute bank and pushes the cages to the holding rows, up to {Js.S(Staff.STAFF.cageTrain)} at a time.",
                            points = new List<string>
                            {
                                "Stock only counts once a cage lands in a holding row, the hub’s storage.",
                                $"Dock {v.outDock} in the south wall loads orders: forklifts pick them from the holding rows to its staging lane and load them there.",
                                "More sorters keep the chutes clear; if every chute is full, the conveyor backs up to the door.",
                                roof,
                            },
                        };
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
                        // a hub keeps its stock in the holding rows, where the sorters push each cage to the nearest free place
                        body = v.hub ? "Open the Stock tab at the top of the screen to see what is in your holding rows." : "Open the Stock tab at the top of the screen to see what is in your racks.",
                        points = new List<string>
                        {
                            "Each product shows units on hand and what is on its way.",
                            "Red means below its reorder point: orders for it may leave short. Book a reorder, or wait for the client’s next delivery.",
                            v.hub ? "The sorters push each cage to the nearest free place in the holding rows." : "Storage strategy decides which rack each pallet goes to.",
                        },
                    };
                case TUTORIAL_STEP.load:
                    return new StepCopy
                    {
                        topic = "Loading",
                        title = "Send an order out",
                        body = $"{TUTORIAL_OUTBOUND_TRUCK}’s express order is picked and waiting at Dock {v.outDock}. Assign the truck to Dock {v.outDock}: a forklift loads each pallet and it leaves for {v.outTo}.",
                        points = new List<string>
                        {
                            "An order must be out of the gate by its leave-by time. Late ones pay less and cost reputation.",
                            // the Overview's list (Views.Bottlenecks), which has the shift's own trucks in it from this step on, on the key the player has it on
                            $"When something needs you, the Overview tab lists it under Needs attention, most urgent first: late shipments, trucks waiting for a dock and more. Press {v.nextKey ?? "N"} to jump to each one in turn.",
                        },
                    };
                case TUTORIAL_STEP.staff:
                    return new StepCopy
                    {
                        topic = "Staff",
                        title = "Meet your crew",
                        tab = CoachTab.staff,
                        body = "Open the Staff tab to see who works each shift.",
                        points = v.hub
                            ? new List<string>
                            {
                                "Operators drive the forklifts, one each. A forklift without one stays parked.",
                                "Dock checkers lift the cages onto the conveyor at the inbound door and sign pallets out at the loading doors; a gate clerk checks trucks in.",
                                "Sorters scan each cage at the chutes and push it to the holding rows. With nobody in the sort hall the cages wait at the chutes.",
                                "Three shifts cover the day and wages are your biggest cost. Staff get faster with experience, and training speeds that up.",
                            }
                            : new List<string>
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
                            // the end-of-day card (HudOverlays.WatchDayReport, on unless Settings → Day report is off) and the way back to it
                            $"Each day closes at midnight with a day report: the money, the on-time record, the XP earned and what to fix first. {(v.reportKey == "" ? "The Performance tab" : $"{v.reportKey ?? "Y"} or the Performance tab")} opens it again.",
                        },
                    };
            }
        }
    }
}
