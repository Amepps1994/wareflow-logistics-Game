using System.Collections.Generic;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Tests.Ported;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Tutorial;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The guided first shift and the door choices at a parcel hub (every new career) and in the classic building: the
    /// card's context (UiModel/TutorialContext), its text step by step, the truck panel's note, and the refusals of
    /// GameCommands.AssignDock as GameCommands.DockRefusal gives them to the dock buttons and the orders menu.
    /// </summary>
    public class FirstShiftDoorTests
    {
        /// <summary>The card's text for a step as the HUD shows it (TutorialContext.Body over TutorialCopy.Step), its points after it.</summary>
        static (StepCopy copy, string body) Card(FirstShift v, int step)
        {
            v.step = step;
            var copy = TutorialCopy.Step(step, v.Copy("C", "I"));
            return (copy, TutorialContext.Body(v, copy));
        }

        /// <summary>Everything the card says for a step: its topic, title, text and points, a line each.</summary>
        static string Said(FirstShift v, int step)
        {
            var (copy, body) = Card(v, step);
            var lines = new List<string> { copy.topic, copy.title, copy.body, body };
            if (copy.points != null) lines.AddRange(copy.points);
            return string.Join("\n", lines);
        }

        /// <summary>Until the delivery is at the gate, as the guided shift's tests play it: on to the dock step, then wait for the check-in.</summary>
        static void DeliveryAtTheGate(SimHarness h)
        {
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            Assert.True(h.Run(120, () => h.s.trucks[TUTORIAL_TRUCK]?.checkedIn == true), "the tutorial truck reached the gate");
        }

        [Fact(DisplayName = "at a new career's parcel hub the guided shift names Inbound door 1 for the delivery, tells of the conveyor and the sorters rather than forklifts, and the game takes the delivery at that door")]
        public void AtANewCareersParcelHubTheGuidedShiftNamesTheInboundDoor()
        {
            var h = Create(tutorial: true, start: "unit");
            var v = TutorialContext.Of(h.s);
            Assert.True(v.hub, "a new career opens as a parcel hub");
            Assert.True(v.conveyor, "the delivery's inbound door has a conveyor");
            Assert.Equal("N1", v.inDoorId);
            Assert.Equal("Inbound door 1", v.inDoorName);
            Assert.Equal(Describe.DoorName(h.s, "N1"), v.inDoorName);
            Assert.Equal("TRK-2206", v.dock1Truck); // loading at Dock 1 from the start, so the card's busy text is the one shown
            foreach (int step in new[] { TUTORIAL_STEP.welcome, TUTORIAL_STEP.arrival, TUTORIAL_STEP.dock, TUTORIAL_STEP.unload, TUTORIAL_STEP.staff })
            {
                string said = Said(v, step);
                Assert.True(!said.Contains("Dock 2"), $"step {step} sends nothing to Dock 2, a loading door:\n{said}");
                Assert.True(!said.Contains("forklift lifts each pallet"), $"step {step} has no forklift unloading at the hub:\n{said}");
                Assert.True(!said.Contains("forklift puts it away"), $"step {step}: the sorters push the cages to the holding rows:\n{said}");
            }
            // the welcome and the unload tell what the player watches: the conveyor, the chutes, the sorters, the holding rows
            Assert.Contains("parcel hub", Card(v, TUTORIAL_STEP.welcome).body);
            Assert.Contains("holding rows", Card(v, TUTORIAL_STEP.welcome).body);
            string unload = Said(v, TUTORIAL_STEP.unload);
            Assert.Contains("Inbound door 1 is your inbound door", unload);
            Assert.Contains("chute", unload);
            Assert.Contains("holding rows", unload);
            Assert.Contains("Press C, or the roof button", unload); // the roof line every unload step has
            Assert.Contains("sorters", Said(v, TUTORIAL_STEP.staff).ToLowerInvariant());
            // the stock step: a hub's stock is in its holding rows, put there by the sorters (no storage strategy, no racks)
            string stock = Said(v, TUTORIAL_STEP.stock);
            Assert.Contains("what is in your holding rows", stock);
            Assert.Contains("nearest free place in the holding rows", stock);
            Assert.DoesNotContain("rack", stock);
            // the door step and the truck panel name the door the game takes it at
            var (dockCopy, dockBody) = Card(v, TUTORIAL_STEP.dock);
            Assert.Contains("Press Assign Inbound door 1 in the truck panel, or right-click Inbound door 1 in the yard.", dockBody);
            Assert.Contains("TRK-2206 is at Dock 1 now", dockBody);
            Assert.Contains("Press Assign Inbound door 1", dockCopy.body);
            string note = TutorialContext.TruckNote(v);
            Assert.Equal("Deliveries come in at Inbound door 1 in the north wall. Click “Assign Inbound door 1” below, or right-click Inbound door 1 in the yard.", note);

            // with the delivery at the gate the door is the same, and the game takes it there
            DeliveryAtTheGate(h);
            v = TutorialContext.Of(h.s);
            Assert.Equal(TUTORIAL_STEP.dock, v.step);
            Assert.Equal("N1", v.inDoorId);
            Assert.Contains($"Press Assign {v.inDoorName}", TutorialContext.Body(v, TutorialCopy.Step(v.step, v.Copy("C", "I"))));
            var r = h.cmd.AssignDock(TUTORIAL_TRUCK, v.inDoorId);
            Assert.True(r.ok, r.message);
            v = TutorialContext.Of(h.s);
            Assert.Equal("N1", v.dock);
            Assert.Equal("N1", v.inDoorId);
            Assert.True(h.Run(1800, () => h.s.tutorial.step == TUTORIAL_STEP.stock), "the delivery rode the conveyor and was put away");
        }

        /// <summary>
        /// The classic building's card, step by step, as it read before the hub had text of its own: topic, title, the
        /// copy's text, the text shown (Dock 1 is loading TRK-2206 at the dock step), then the points.
        /// </summary>
        static readonly string[] CLASSIC =
        {
            "Mission: your first shift\nWelcome to WareFlow\nYou run a distribution centre at Southfield. Trucks bring goods in, forklifts put them away, and orders go back out before their deadline.\nYou run a distribution centre at Southfield. Trucks bring goods in, forklifts put them away, and orders go back out before their deadline.\nThis mission walks you through one shift: unloading, stock, loading, staff, upgrades and contracts.\nFinish it for $2,000 and 150 XP.",
            "Deliveries\nA delivery is arriving\nTRK-2481 is pulling up to the gate with pallets for your racks. Click it in the yard (blue marker) to see what it carries, or find it in the Trucks list on the Overview tab.\nTRK-2481 is pulling up to the gate with pallets for your racks. Click it in the yard (blue marker) to see what it carries, or find it in the Trucks list on the Overview tab.",
            "Unloading\nGive it a dock\nA truck can only unload at a dock door. Press the highlighted Assign Dock button in the truck panel, or right-click a free dock in the yard.\nDock 1 is busy loading TRK-2206, so press Assign Dock 2 in the truck panel, or right-click Dock 2 in the yard.\nOnce the tutorial is over, the yard autopilot gives trucks a dock for you. Your own orders always win.",
            "Unloading\nWatch the forklifts unload\nA forklift lifts each pallet off the truck, a dock checker signs for it at the door, and it is carried to a free rack slot.\nA forklift lifts each pallet off the truck, a dock checker signs for it at the door, and it is carried to a free rack slot.\nStock only counts once a pallet lands in the racks.\nMore forklifts, and a checker at every door, make this faster.\nThe roof lifts while you watch. Press C, or the roof button with the camera controls, to open it again any time; I frames the whole warehouse floor (the Operations view).",
            "Stock management\nCheck your stock\nOpen the Stock tab at the top of the screen to see what is in your racks.\nOpen the Stock tab at the top of the screen to see what is in your racks.\nEach product shows units on hand and what is on its way.\nRed means below its reorder point: orders for it may leave short. Book a reorder, or wait for the client’s next delivery.\nStorage strategy decides which rack each pallet goes to.",
            "Loading\nSend an order out\nTRK-2489’s express order is picked and waiting at Dock 3. Assign the truck to Dock 3: a forklift loads each pallet and it leaves for Oakridge.\nTRK-2489’s express order is picked and waiting at Dock 3. Assign the truck to Dock 3: a forklift loads each pallet and it leaves for Oakridge.\nAn order must be out of the gate by its leave-by time. Late ones pay less and cost reputation.",
            "Staff\nMeet your crew\nOpen the Staff tab to see who works each shift.\nOpen the Staff tab to see who works each shift.\nOperators drive the forklifts, one each. A forklift without one stays parked.\nDock checkers sign pallets in and out at the doors; a gate clerk checks trucks in.\nThree shifts cover the day and wages are your biggest cost. Staff get faster with experience, and training speeds that up.",
            "Upgrades\nBuy your first upgrade\nOpen the Upgrades tab to spend some of your cash on the site.\nOpen the Upgrades tab to spend some of your cash on the site.\nUpgrades work straight away: forklifts, faster chargers, more racks, better software.\nBuy one now. A forklift speed kit is a cheap start; Warehouse size at the top is how the site grows.",
            "Contracts\nWhere the work comes from\nOpen the Contracts tab to see your clients.\nOpen the Contracts tab to see your clients.\nEach client books deliveries and orders every day. New offers arrive every few hours.\nCheck the workload bar before signing: clients expect most shipments on time and leave if service stays poor.\nOn-time work earns XP and reputation, and both open the way to bigger things.",
            "Growing\nGrow your business\nMore work needs more room: grow your sites and open new ones.\nMore work needs more room: grow your sites and open new ones.\nLevel 2 and 65 reputation: grow into a warehouse for lorries and medium contracts.\nLevel 3 and 75 reputation: a distribution centre for artics and large contracts.\nNew sites open as you level up and build reputation. The Goals tab shows what to aim for next, with a reward for each.",
        };

        [Fact(DisplayName = "the classic building's guided shift reads word for word as it did, step by step, and so does its truck panel note")]
        public void TheClassicBuildingsGuidedShiftReadsWordForWordAsItDid()
        {
            var h = Create(tutorial: true);
            var v = TutorialContext.Of(h.s);
            Assert.False(v.hub);
            Assert.False(v.conveyor);
            Assert.Equal("D2", v.inDoorId); // Dock 1 is loading TRK-2206
            Assert.Equal("Dock 2", v.inDock);
            Assert.Equal(TUTORIAL_STEP.grow + 1, CLASSIC.Length);
            for (int step = 0; step <= TUTORIAL_STEP.grow; step++) Assert.Equal(CLASSIC[step], Said(v, step));
            Assert.Equal("Dock 1 is busy loading TRK-2206. Click “Assign Dock 2” below, or right-click Dock 2 in the yard.", TutorialContext.TruckNote(v));
            // with Dock 1 free the card and the note point at the highlighted button
            v.dock1Truck = null;
            Assert.Equal("A truck can only unload at a dock door. Press the highlighted Assign Dock button in the truck panel, or right-click a free dock in the yard.", Card(v, TUTORIAL_STEP.dock).body);
            Assert.Equal("Click the highlighted “Assign Dock” button below (that dock is free), or right-click a free dock in the yard.", TutorialContext.TruckNote(v));
            // the order on its way out
            v.outLeaving = true;
            v.outLoaded = v.outTotal;
            Assert.Equal("TRK-2489 is loaded and leaving for Oakridge. The step is done once it is through the gate.", Card(v, TUTORIAL_STEP.load).body);
            // and the delivery goes to that door as before
            DeliveryAtTheGate(h);
            v = TutorialContext.Of(h.s);
            Assert.Equal("D2", v.inDoorId);
            Assert.True(h.cmd.AssignDock(TUTORIAL_TRUCK, v.inDoorId).ok);
        }

        [Fact(DisplayName = "the small unit as the classic building (a conveyor at Dock 2) keeps its conveyor text word for word")]
        public void TheSmallUnitAsTheClassicBuildingKeepsItsConveyorTextWordForWord()
        {
            var h = Create(tutorial: true, start: "unit");
            ClassicUnit(h.s);
            var v = TutorialContext.Of(h.s);
            Assert.False(v.hub);
            Assert.True(v.conveyor);
            Assert.Equal("D2", v.inDoorId);
            Assert.Equal("You run a small van unit at Southfield. Trucks bring mail, parcels and goods in, a conveyor carries them to the sorting area, forklifts put them away, and orders go back out before their deadline.", Card(v, TUTORIAL_STEP.welcome).body);
            Assert.Equal("TRK-2481 is pulling up to the gate with the post: cages of parcels and mail. Click it in the yard (blue marker) to see what it carries, or find it in the Trucks list on the Overview tab.", Card(v, TUTORIAL_STEP.arrival).body);
            Assert.Equal("Dock 2 is your inbound door, with a conveyor to the sorting area (Dock 1 loads orders: TRK-2206 is there now). Press Assign Dock 2 in the truck panel, or right-click Dock 2 in the yard.", Card(v, TUTORIAL_STEP.dock).body);
            Assert.Equal(
                "Receiving\nWatch it ride the conveyor\nDock 2 is your inbound door: the dock checker lifts each cage onto the conveyor, it climbs to the overhead line, runs to the sort hall and drops down a chute into a sort lane. A sorter scans, checks and labels it, then a forklift puts it away.\nDock 2 is your inbound door: the dock checker lifts each cage onto the conveyor, it climbs to the overhead line, runs to the sort hall and drops down a chute into a sort lane. A sorter scans, checks and labels it, then a forklift puts it away.\nStock only counts once a cage or pallet lands in the racks.\nDock 1 is an outbound door: forklifts pick orders to its staging lane and load them there.\nMore sorters keep the lanes clear; if they fill up, the conveyor backs up to the door.\nThe roof lifts while you watch. Press C, or the roof button with the camera controls, to open it again any time; I frames the whole warehouse floor (the Operations view).",
                Said(v, TUTORIAL_STEP.unload));
            Assert.Equal("Dock checkers sign pallets in and out at the doors; a gate clerk checks trucks in.", Card(v, TUTORIAL_STEP.staff).copy.points[1]);
            Assert.Equal("Dock 1 is busy loading TRK-2206. Click “Assign Dock 2” below, or right-click Dock 2 in the yard.", TutorialContext.TruckNote(v));
        }

        /// <summary>
        /// The openings the refusals are checked at, each made afresh for every truck and door: the classic building, the
        /// parcel hub, the small unit as the classic building, each guided shift with its delivery at the gate, and the
        /// classic building with Dock 2 offline and Dock 3 being fitted with a conveyor.
        /// </summary>
        static SimHarness Opening(string name)
        {
            switch (name)
            {
                case "classic":
                    return Create();
                case "hub":
                    return Create(start: "unit");
                case "classic unit":
                {
                    var h = Create(start: "unit");
                    ClassicUnit(h.s);
                    return h;
                }
                case "classic guided, delivery at the gate":
                {
                    var h = Create(tutorial: true);
                    DeliveryAtTheGate(h);
                    return h;
                }
                case "hub guided, delivery at the gate":
                {
                    var h = Create(tutorial: true, start: "unit");
                    DeliveryAtTheGate(h);
                    return h;
                }
                case "classic, Dock 2 offline, Dock 3 being fitted":
                {
                    var h = Create();
                    h.s.docks["D2"].status = DockStatus.offline;
                    h.s.docks["D2"].offlineUntil = h.s.time + 3600;
                    h.s.docks["D3"].conveyor = DockConveyor.fitting;
                    return h;
                }
                default:
                    throw new System.ArgumentException(name);
            }
        }

        [Theory(DisplayName = "{0}: for every truck and door, DockRefusal has nothing to say exactly when AssignDock takes the order, and otherwise says what AssignDock says")]
        [InlineData("classic")]
        [InlineData("hub")]
        [InlineData("classic unit")]
        [InlineData("classic guided, delivery at the gate")]
        [InlineData("hub guided, delivery at the gate")]
        [InlineData("classic, Dock 2 offline, Dock 3 being fitted")]
        public void DockRefusalHasNothingToSayExactlyWhenAssignDockTakesTheOrder(string opening)
        {
            var first = Opening(opening);
            var trucks = first.s.trucks.Keys;
            var docks = first.s.docks.Keys;
            Assert.NotEmpty(trucks);
            int taken = 0, refused = 0;
            foreach (var tid in trucks)
            {
                foreach (var did in docks)
                {
                    var h = Opening(opening);
                    var t = h.s.trucks[tid];
                    var d = h.s.docks[did];
                    string refusal = GameCommands.DockRefusal(h.s, t, d);
                    Assert.True(refusal == GameCommands.DockRefusal(h.s, t, d), "the same answer twice: it changes nothing");
                    var r = h.cmd.AssignDock(tid, did);
                    Assert.True((refusal == null) == r.ok, $"{tid} at {did}: refusal \"{refusal}\", AssignDock {(r.ok ? "took it" : "refused")}: {r.message}");
                    if (refusal != null)
                    {
                        Assert.Equal(refusal, r.message);
                        refused++;
                    }
                    else taken++;
                }
            }
            Assert.True(taken > 0 && refused > 0, $"{taken} taken, {refused} refused");
        }

        [Fact(DisplayName = "at the hub the refusals are the ones AssignDock has always given: a loading door turns a delivery away, a conveyor door an order")]
        public void AtTheHubTheRefusalsAreTheOnesAssignDockHasAlwaysGiven()
        {
            var h = Create(tutorial: true, start: "unit");
            var s = h.s;
            Assert.Equal("Dock 2 loads orders: deliveries come in at the inbound doors in the north wall.", GameCommands.DockRefusal(s, s.trucks[TUTORIAL_TRUCK], s.docks["D2"]));
            Assert.Equal("Dock 1 loads orders: deliveries come in at the inbound doors in the north wall.", GameCommands.DockRefusal(s, s.trucks[TUTORIAL_TRUCK], s.docks["D1"]));
            Assert.Null(GameCommands.DockRefusal(s, s.trucks[TUTORIAL_TRUCK], s.docks["N1"]));
            Assert.Equal("Inbound door 1 has a conveyor: it takes deliveries only.", GameCommands.DockRefusal(s, s.trucks[TUTORIAL_OUTBOUND_TRUCK], s.docks["N1"]));
            Assert.Null(GameCommands.DockRefusal(s, s.trucks[TUTORIAL_OUTBOUND_TRUCK], s.docks["D2"]));
            // a truck already at its door is committed to it; the door it has is never refused
            Assert.Equal("TRK-2206 is already committed to Dock 1.", GameCommands.DockRefusal(s, s.trucks["TRK-2206"], s.docks["D2"]));
            Assert.Null(GameCommands.DockRefusal(s, s.trucks["TRK-2206"], s.docks["D1"]));
        }
    }
}
