using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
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
    /// GameCommands.AssignDock as GameCommands.DockRefusal gives them to the dock buttons and the orders menu. Then the
    /// shift's wait for the player: a step left too long hands the yard to the autopilot (ProgressionSystem.TUTORIAL_WAIT_YARD,
    /// TUTORIAL_WAIT_OWN), so a career left on a step no longer loses its first day, and nothing changes for one that is not.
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
        /// copy's text, the text shown (Dock 1 is loading TRK-2206 at the dock step), then the points. The dock step has one
        /// line more since the guided shift stopped holding the yard all day: what the autopilot does if a step waits.
        /// </summary>
        static readonly string[] CLASSIC =
        {
            "Mission: your first shift\nWelcome to WareFlow\nYou run a distribution centre at Southfield. Trucks bring goods in, forklifts put them away, and orders go back out before their deadline.\nYou run a distribution centre at Southfield. Trucks bring goods in, forklifts put them away, and orders go back out before their deadline.\nThis mission walks you through one shift: unloading, stock, loading, staff, upgrades and contracts.\nFinish it for $2,000 and 150 XP.",
            "Deliveries\nA delivery is arriving\nTRK-2481 is pulling up to the gate with pallets for your racks. Click it in the yard (blue marker) to see what it carries, or find it in the Trucks list on the Overview tab.\nTRK-2481 is pulling up to the gate with pallets for your racks. Click it in the yard (blue marker) to see what it carries, or find it in the Trucks list on the Overview tab.",
            "Unloading\nGive it a dock\nA truck can only unload at a dock door. Press the highlighted Assign Dock button in the truck panel, or right-click a free dock in the yard.\nDock 1 is busy loading TRK-2206, so press Assign Dock 2 in the truck panel, or right-click Dock 2 in the yard.\nOnce the tutorial is over, the yard autopilot gives trucks a dock for you. Your own orders always win.\nIf a step waits 30 minutes, the autopilot takes over your clients’ trucks; after 60 it docks this one too.",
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

        // -------------------------------------------------------------------------------------------------------------
        // The guided shift's wait for the player (ProgressionSystem.TUTORIAL_WAIT_YARD and TUTORIAL_WAIT_OWN): a step left
        // half an hour hands the yard to the autopilot and starts the clients' trucks; an hour, and the autopilot docks the
        // shift's own two trucks too. Before that nothing is different.
        // -------------------------------------------------------------------------------------------------------------

        static double Min(double m) => Format.SimSecondsFromGameMinutes(m);

        /// <summary>A whole day's sim seconds, from the 08:00 start to the next 08:00.</summary>
        static readonly double DAY = Min(24 * 60);

        [Theory(DisplayName = "{0}: a guided career left on the dock step all day loses nothing to the shift's hold: no detention on its own trucks, the autopilot docks the clients' trucks from half an hour, and the shift's own from an hour")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void AGuidedCareerLeftOnTheDockStepAllDayLosesNothingToTheHold(string start)
        {
            // the play-through that found it: the cards clicked to "Give it a dock", then nothing (day 1 closed at -$10,567 at
            // the hub, $7,280 of it detention on TRK-2481 and TRK-2489 waiting all day, and no client truck came)
            var h = Create(tutorial: true, start: start);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            double dockAt = h.s.tutorial.stepAt.Value;
            Assert.Equal(h.s.time, dockAt);
            var opening = new HashSet<string>(h.s.trucks.Keys);
            var openingShipments = new HashSet<string>(h.s.shipments.Keys);
            var clientsDocked = new HashSet<string>();
            double ownDetention = 0, deliveryDockedAt = -1, firstBookedAt = -1;
            int stepWhenDocked = -1;
            h.Run(DAY, () =>
            {
                var s = h.s;
                foreach (var t in s.trucks.ValuesInPlace)
                {
                    if (ProgressionSystem.IsShiftTruck(t)) ownDetention = Math.Max(ownDetention, t.detentionCharged);
                    else if (!opening.Contains(t.id) && !string.IsNullOrEmpty(t.assignedDock)) clientsDocked.Add(t.id);
                }
                if (firstBookedAt < 0)
                    foreach (var sh in s.shipments.ValuesInPlace)
                        if (!openingShipments.Contains(sh.id))
                        {
                            firstBookedAt = s.time;
                            break;
                        }
                var d = s.trucks[TUTORIAL_TRUCK];
                if (deliveryDockedAt < 0 && d != null && !string.IsNullOrEmpty(d.assignedDock))
                {
                    deliveryDockedAt = s.time;
                    stepWhenDocked = s.tutorial.step;
                }
                return false;
            });
            var s1 = h.s;
            // half an hour on the step: the yard is handed over (the check runs once a sim second)
            double handover = s1.tutorial.handoverAt ?? -1;
            Assert.True(handover >= dockAt + Min(ProgressionSystem.TUTORIAL_WAIT_YARD) && handover <= dockAt + Min(ProgressionSystem.TUTORIAL_WAIT_YARD) + 1.01, $"handed over {Js.S(Format.GameMinutes(handover - dockAt))} game min into the step");
            Assert.True(s1.settings.autopilot, "the autopilot runs the yard");
            Assert.Contains(s1.notifications, n => n.title == "The yard autopilot has taken over" && n.body.Contains("TRK-2481 and TRK-2489 are still yours to dock"));
            // the clients booked trucks from the handover on, while the shift still kept its own for the player, and the
            // autopilot docked them as they came
            Assert.True(firstBookedAt > handover && firstBookedAt < dockAt + Min(ProgressionSystem.TUTORIAL_WAIT_OWN), $"first client booking {Js.S(Format.GameMinutes(firstBookedAt - dockAt))} game min into the step");
            Assert.True(clientsDocked.Count >= 10, $"{clientsDocked.Count} client trucks docked");
            // an hour on the step: the autopilot docked the delivery, and the step moved on as when the player docks it
            Assert.True(deliveryDockedAt >= dockAt + Min(ProgressionSystem.TUTORIAL_WAIT_OWN), $"docked {Js.S(Format.GameMinutes(deliveryDockedAt - dockAt))} game min into the step");
            Assert.Equal(TUTORIAL_STEP.dock, stepWhenDocked);
            Assert.True(s1.tutorial.step >= TUTORIAL_STEP.stock, $"on to the stock list (step {s1.tutorial.step})");
            Assert.True(s1.tutorial.active, "the card is still there for the player");
            // both the shift's trucks were served, the express order on time, and neither billed detention
            Assert.Null(s1.trucks[TUTORIAL_TRUCK]);
            Assert.Null(s1.trucks[TUTORIAL_OUTBOUND_TRUCK]);
            var order = s1.shipments["SHP-78450"];
            Assert.True(order == null || (order.status == ShipmentStatus.delivered && !order.late), "the express order went out on time");
            Assert.Equal(0, ownDetention);
            // and the first day is a working day, not a loss
            var day1 = s1.economy.days.FindFirst(d => d.day == 1);
            Assert.NotNull(day1);
            Assert.True(day1.revenue - day1.costs - day1.penalties > 0, $"day 1 net ${Js.S(day1.revenue - day1.costs - day1.penalties)} (revenue ${Js.S(day1.revenue)}, penalties ${Js.S(day1.penalties)})");
            Assert.True(day1.penalties < 300, $"penalties ${Js.S(day1.penalties)}: none from the hold");
            Assert.True(day1.shipments >= 20, $"{day1.shipments} shipments");
        }

        [Fact(DisplayName = "a guided career never touched at all (the welcome card left open) is handed over at half an hour too, its own trucks served at an hour, and its day ends in profit")]
        public void AGuidedCareerNeverTouchedIsHandedOverToo()
        {
            var h = Create(tutorial: true, start: "unit");
            Assert.True(h.Run(Min(ProgressionSystem.TUTORIAL_WAIT_YARD) + 2, () => h.s.tutorial.handoverAt != null), "handed over at half an hour");
            // the welcome card's start is noted at the first check (a new game has none until then)
            Assert.True(h.s.tutorial.stepAt != null && h.s.tutorial.stepAt.Value < 1);
            Assert.Equal(TUTORIAL_STEP.welcome, h.s.tutorial.step);
            // two hours in, both the shift's trucks have been docked by the autopilot, and the delivery is unloaded
            h.Run(Min(120) - h.s.time);
            Assert.Null(h.s.trucks[TUTORIAL_TRUCK]);
            Assert.Equal(ShipmentStatus.delivered, h.s.shipments["SHP-78466"].status);
            Assert.Null(h.s.trucks[TUTORIAL_OUTBOUND_TRUCK]);
            var order = h.s.shipments["SHP-78450"];
            Assert.True(order.status == ShipmentStatus.inTransit || (order.status == ShipmentStatus.delivered && !order.late), $"the express order is on its way or delivered on time ({order.status})");
            Assert.Equal(TUTORIAL_STEP.welcome, h.s.tutorial.step);
            // a player who starts the mission later the same shift is told the delivery was taken in, and goes on to the stock list
            var later = new SimHarness(new Simulation(SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, new JObject()))).state));
            later.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            later.Run(2);
            Assert.Equal(TUTORIAL_STEP.stock, later.s.tutorial.step);
            Assert.Contains(later.s.notifications, n => n.title == "Shipment received" && n.body.Contains("The yard autopilot docked TRK-2481 while the shift waited"));
            Assert.DoesNotContain(later.s.notifications, n => n.title == "Delivery turned away");
            // the rest of the day, untouched, ends in profit; by then the delivery has dropped off the list of shipments, and a
            // player who starts the mission now is told only that it came and went (it may have been turned away, for all the list says)
            h.Run(DAY - h.s.time);
            var day1 = h.s.economy.days.FindFirst(d => d.day == 1);
            Assert.True(day1.revenue - day1.costs - day1.penalties > 0, $"day 1 net ${Js.S(day1.revenue - day1.costs - day1.penalties)}");
            Assert.Null(h.s.trucks[TUTORIAL_OUTBOUND_TRUCK]);
            Assert.Null(h.s.shipments["SHP-78466"]);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            h.Run(2);
            Assert.Equal(TUTORIAL_STEP.stock, h.s.tutorial.step);
            Assert.Contains(h.s.notifications, n => n.title == "Delivery gone" && n.body.StartsWith("TRK-2481 came and went while the shift waited for you."));
        }

        /// <summary>
        /// The guided shift's yard part as a prompt player plays it, a tick count at a time, so two games given the same
        /// actions play them at the same ticks: the delivery docked at its inbound door as it checks in, the stock list, the
        /// order docked at its staging door, then the crew, an upgrade passed, contracts and growing.
        /// </summary>
        static void PlayPromptly(SimHarness h, Action eachTick)
        {
            bool Tick(Func<bool> until, double seconds)
            {
                double n = JsMath.Round(seconds / Config.Balance.TICK);
                for (int i = 0; i < n; i++)
                {
                    h.sim.Tick();
                    if (h.s.tick % 60 == 0) h.sim.DrainEffects();
                    eachTick();
                    if (until()) return true;
                }
                return false;
            }
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            Assert.True(Tick(() => h.s.trucks[TUTORIAL_TRUCK]?.checkedIn == true, 120));
            Assert.True(h.cmd.AssignDock(TUTORIAL_TRUCK, h.s.docks["N1"] != null ? "N1" : "D2").ok);
            Assert.True(Tick(() => h.s.tutorial.step == TUTORIAL_STEP.stock, 1800));
            h.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            var o = h.s.trucks[TUTORIAL_OUTBOUND_TRUCK];
            Assert.True(h.cmd.AssignDock(TUTORIAL_OUTBOUND_TRUCK, h.s.shipments[o.shipmentId].plannedDock).ok);
            Assert.True(Tick(() => h.s.tutorial.step == TUTORIAL_STEP.staff, 1800));
            foreach (var step in new[] { TUTORIAL_STEP.upgrades, TUTORIAL_STEP.contracts, TUTORIAL_STEP.grow, TUTORIAL_STEP.done }) h.cmd.TutorialAdvance(step);
            Tick(() => false, Min(8 * 60));
        }

        /// <summary>The state's fingerprint without TutorialState.stepAt, the one value a game with the waits has that one without them lacks.</summary>
        static string PrintWithoutStepAt(GameState s)
        {
            double? at = s.tutorial.stepAt;
            s.tutorial.stepAt = null;
            string p = Fingerprint(s);
            s.tutorial.stepAt = at;
            return p;
        }

        [Theory(DisplayName = "{0}: a player who docks TRK-2481 promptly plays exactly the game they did before the shift learnt to stop waiting")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void APlayerWhoDocksPromptlyPlaysExactlyTheGameTheyDidBefore(string start)
        {
            // the same actions at the same ticks, once as the game is and once with the step's start pushed to every tick (so
            // no step ever waits, and nothing the waits added can act): the two games match at every check, eight hours on
            var a = Create(tutorial: true, start: start);
            var b = Create(tutorial: true, start: start);
            var printsA = new List<string>();
            var printsB = new List<string>();
            bool everHanded = false, everFree = false;
            PlayPromptly(a, () =>
            {
                everHanded |= a.s.tutorial.handoverAt != null;
                everFree |= ProgressionSystem.OwnTrucksFree(a.s);
                if (a.s.tick % 300 == 0) printsA.Add(PrintWithoutStepAt(a.s));
            });
            PlayPromptly(b, () =>
            {
                if (b.s.tutorial.active) b.s.tutorial.stepAt = b.s.time;
                if (b.s.tick % 300 == 0) printsB.Add(PrintWithoutStepAt(b.s));
            });
            Assert.False(everHanded, "the yard was never handed over");
            Assert.False(everFree, "the autopilot never had the shift's own trucks");
            Assert.True(a.s.tutorial.done);
            Assert.Null(a.s.tutorial.handoverAt);
            Assert.Equal(printsB.Count, printsA.Count);
            Assert.True(printsA.Count > 100);
            for (int i = 0; i < printsA.Count; i++) Assert.True(printsA[i] == printsB[i], $"the games part at check {i} (tick {i * 300})");
        }

        [Fact(DisplayName = "a player back within the hour still docks the shift's own trucks: the yard was handed over, but they waited for the player")]
        public void APlayerBackWithinTheHourStillDocksTheShiftsOwnTrucks()
        {
            var h = Create(tutorial: true, start: "unit");
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            h.Run(Min(45));
            Assert.NotNull(h.s.tutorial.handoverAt);
            var d = h.s.trucks[TUTORIAL_TRUCK];
            Assert.Null(d.assignedDock);
            Assert.True(ProgressionSystem.KeptForThePlayer(h.s, d) && ProgressionSystem.KeptForThePlayer(h.s, h.s.trucks[TUTORIAL_OUTBOUND_TRUCK]), "both still the player's");
            // in staging, not at the gate, where the clients' trucks come in behind it; its note says whose it is
            Assert.Equal(TruckStatus.queued, d.status);
            Assert.Equal("Waiting for your dock assignment", d.note);
            Assert.Equal("Waiting for your dock assignment", h.s.trucks[TUTORIAL_OUTBOUND_TRUCK].note);
            Assert.Equal(OrderHoldKind.door, OrderViews.Lines(h.s, h.s.shipments["SHP-78450"]).hold.kind);
            Assert.Contains("for you to give it a door", OrderViews.Lines(h.s, h.s.shipments["SHP-78450"]).hold.text);
            // the player docks the delivery: the lesson goes on as before, and the order's truck waits for the loading step
            Assert.True(h.cmd.AssignDock(TUTORIAL_TRUCK, "N1").ok);
            Assert.True(h.Run(1800, () => h.s.tutorial.step == TUTORIAL_STEP.stock));
            h.Run(Min(20));
            Assert.Null(h.s.trucks[TUTORIAL_OUTBOUND_TRUCK].assignedDock);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            Assert.True(h.cmd.AssignDock(TUTORIAL_OUTBOUND_TRUCK, "D1").ok);
            Assert.True(h.Run(1800, () => h.s.tutorial.step == TUTORIAL_STEP.staff), "the order left");
            var order = h.s.shipments["SHP-78450"];
            Assert.True(h.Run(Min(120), () => order.status == ShipmentStatus.delivered));
            Assert.False(order.late);
            // the clients' flows kept running from the handover; finishing the shift does not restart them
            var next = new List<double>();
            foreach (var c in h.s.contracts.active.ValuesInPlace) next.Add(c.nextInAt);
            foreach (var step in new[] { TUTORIAL_STEP.upgrades, TUTORIAL_STEP.contracts, TUTORIAL_STEP.grow, TUTORIAL_STEP.done }) h.cmd.TutorialAdvance(step);
            Assert.True(h.s.tutorial.done);
            var after = new List<double>();
            foreach (var c in h.s.contracts.active.ValuesInPlace) after.Add(c.nextInAt);
            Assert.Equal(next, after);
        }

        [Fact(DisplayName = "while the guided shift holds the yard, the Fix-first advice for trucks waiting on a dock assignment says so, and names no Operations software")]
        public void WhileTheGuidedShiftHoldsTheYardTheAdviceSaysSo()
        {
            var h = Create(tutorial: true, start: "unit");
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            h.Run(DAY - h.s.time + 2);
            var report = DayReports.DayReportOf(new List<GameState> { h.s }, 1);
            Assert.NotNull(report.advice);
            Assert.Equal(DelayCause.assign, report.advice.cause);
            Assert.Equal(DelayViews.TutorialAssignAdvice(), report.advice.detail);
            Assert.DoesNotContain("Operations software", report.advice.detail);
            Assert.Null(report.advice.upgrade);
            // once the shift is over the advice is the usual one again
            Assert.Equal(Config.Delays.DELAY[DelayCause.assign].advice, DelayViews.CauseAdvice(Create(start: "unit").s, DelayCause.assign).detail);
        }

        [Fact(DisplayName = "a save from before the step's start was kept loads, and counts the step's wait from the load: the yard is handed over half an hour after it, not at once")]
        public void ASaveFromBeforeTheStepsStartWasKeptCountsFromTheLoad()
        {
            var h = Create(tutorial: true, start: "unit");
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            h.Run(Min(25));
            // the save as an older game wrote it: no stepAt, no handoverAt
            var raw = JObject.Parse(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, new JObject())));
            var tut = (JObject)raw["state"]["tutorial"];
            Assert.NotNull(tut["stepAt"]);
            Assert.Null(tut["handoverAt"]);
            tut.Remove("stepAt");
            var res = SaveSystem.RestoreSave(raw);
            Assert.NotNull(res);
            Assert.Null(res.state.tutorial.stepAt);
            Assert.True(res.state.tutorial.active);
            Assert.Equal(TUTORIAL_STEP.dock, res.state.tutorial.step);
            var g = new SimHarness(new Simulation(res.state));
            double loadedAt = g.s.time;
            g.Run(2);
            Assert.True(g.s.tutorial.stepAt != null && g.s.tutorial.stepAt.Value >= loadedAt && g.s.tutorial.stepAt.Value <= loadedAt + 1.01, "the wait counts from the load");
            // counted from the step's real start the yard would go after five more minutes; counted from the load, after thirty
            g.Run(Min(ProgressionSystem.TUTORIAL_WAIT_YARD) - 4);
            Assert.Null(g.s.tutorial.handoverAt);
            Assert.True(g.Run(6, () => g.s.tutorial.handoverAt != null), "handed over half an hour after the load");
            // the old save plays on as any: the delivery is docked an hour after the load, and the shift goes on
            Assert.True(g.Run(Min(40), () => !string.IsNullOrEmpty(g.s.trucks[TUTORIAL_TRUCK]?.assignedDock)));
            Assert.True(g.Run(1800, () => g.s.tutorial.step == TUTORIAL_STEP.stock));
            // and a save made now keeps both times through a load
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(g.s, new JObject())));
            Assert.Equal(g.s.tutorial.stepAt, back.state.tutorial.stepAt);
            Assert.Equal(g.s.tutorial.handoverAt, back.state.tutorial.handoverAt);
        }
    }
}
