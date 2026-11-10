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
        /// line more since the guided shift stopped holding the yard all day: what the autopilot does if a step waits. The
        /// welcome, loading and growing steps have one line more each, last: the pause and speed keys, Needs attention and
        /// the day report.
        /// </summary>
        static readonly string[] CLASSIC =
        {
            "Mission: your first shift\nWelcome to WareFlow\nYou run a distribution centre at Southfield. Trucks bring goods in, forklifts put them away, and orders go back out before their deadline.\nYou run a distribution centre at Southfield. Trucks bring goods in, forklifts put them away, and orders go back out before their deadline.\nThis mission walks you through one shift: unloading, stock, loading, staff, upgrades and contracts.\nFinish it for $2,000 and 150 XP.\nPress Space to pause or resume. Keys 1 to 4 set the speed, from normal up to 8×; the buttons by the clock do the same.",
            "Deliveries\nA delivery is arriving\nTRK-2481 is pulling up to the gate with pallets for your racks. Click it in the yard (blue marker) to see what it carries, or find it in the Trucks list on the Overview tab.\nTRK-2481 is pulling up to the gate with pallets for your racks. Click it in the yard (blue marker) to see what it carries, or find it in the Trucks list on the Overview tab.",
            "Unloading\nGive it a dock\nA truck can only unload at a dock door. Press the highlighted Assign Dock button in the truck panel, or right-click a free dock in the yard.\nDock 1 is busy loading TRK-2206, so press Assign Dock 2 in the truck panel, or right-click Dock 2 in the yard.\nOnce the tutorial is over, the yard autopilot gives trucks a dock for you. Your own orders always win.\nIf a step waits 30 minutes, the autopilot takes over your clients’ trucks; after 60 it docks this one too.",
            "Unloading\nWatch the forklifts unload\nA forklift lifts each pallet off the truck, a dock checker signs for it at the door, and it is carried to a free rack slot.\nA forklift lifts each pallet off the truck, a dock checker signs for it at the door, and it is carried to a free rack slot.\nStock only counts once a pallet lands in the racks.\nMore forklifts, and a checker at every door, make this faster.\nThe roof lifts while you watch. Press C, or the roof button with the camera controls, to open it again any time; I frames the whole warehouse floor (the Operations view).",
            "Stock management\nCheck your stock\nOpen the Stock tab at the top of the screen to see what is in your racks.\nOpen the Stock tab at the top of the screen to see what is in your racks.\nEach product shows units on hand and what is on its way.\nRed means below its reorder point: orders for it may leave short. Book a reorder, or wait for the client’s next delivery.\nStorage strategy decides which rack each pallet goes to.",
            "Loading\nSend an order out\nTRK-2489’s express order is picked and waiting at Dock 3. Assign the truck to Dock 3: a forklift loads each pallet and it leaves for Oakridge.\nTRK-2489’s express order is picked and waiting at Dock 3. Assign the truck to Dock 3: a forklift loads each pallet and it leaves for Oakridge.\nAn order must be out of the gate by its leave-by time. Late ones pay less and cost reputation.\nWhen something needs you, the Overview tab lists it under Needs attention, most urgent first: late shipments, trucks waiting for a dock and more. Press N to jump to each one in turn.",
            "Staff\nMeet your crew\nOpen the Staff tab to see who works each shift.\nOpen the Staff tab to see who works each shift.\nOperators drive the forklifts, one each. A forklift without one stays parked.\nDock checkers sign pallets in and out at the doors; a gate clerk checks trucks in.\nThree shifts cover the day and wages are your biggest cost. Staff get faster with experience, and training speeds that up.",
            "Upgrades\nBuy your first upgrade\nOpen the Upgrades tab to spend some of your cash on the site.\nOpen the Upgrades tab to spend some of your cash on the site.\nUpgrades work straight away: forklifts, faster chargers, more racks, better software.\nBuy one now. A forklift speed kit is a cheap start; Warehouse size at the top is how the site grows.",
            "Contracts\nWhere the work comes from\nOpen the Contracts tab to see your clients.\nOpen the Contracts tab to see your clients.\nEach client books deliveries and orders every day. New offers arrive every few hours.\nCheck the workload bar before signing: clients expect most shipments on time and leave if service stays poor.\nOn-time work earns XP and reputation, and both open the way to bigger things.",
            "Growing\nGrow your business\nMore work needs more room: grow your sites and open new ones.\nMore work needs more room: grow your sites and open new ones.\nLevel 2 and 65 reputation: grow into a warehouse for lorries and medium contracts.\nLevel 3 and 75 reputation: a distribution centre for artics and large contracts.\nNew sites open as you level up and build reputation. The Goals tab shows what to aim for next, with a reward for each.\nEach day closes at midnight with a day report: the money, the on-time record, the XP earned and what to fix first. Y or the Performance tab opens it again.",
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

        [Theory(DisplayName = "{0}: the guided shift names the pause and speed keys on the welcome, Needs attention on the key the player has it on at the loading step, and the day report and its key on the last card, each once and after the card's own points")]
        [InlineData("classic")]
        [InlineData("hub")]
        public void TheGuidedShiftNamesThePauseAndSpeedKeysNeedsAttentionAndTheDayReport(string start)
        {
            var h = start == "hub" ? Create(tutorial: true, start: "unit") : Create(tutorial: true);
            var v = TutorialContext.Of(h.s);
            Assert.Equal(start == "hub", v.hub);
            // the default keys, as Card passes them: Space, 1 to 4, N and Y
            var welcome = Card(v, TUTORIAL_STEP.welcome).copy.points;
            Assert.Equal(3, welcome.Count);
            Assert.Equal("This mission walks you through one shift: unloading, stock, loading, staff, upgrades and contracts.", welcome[0]);
            Assert.Equal("Press Space to pause or resume. Keys 1 to 4 set the speed, from normal up to 8×; the buttons by the clock do the same.", welcome[2]);
            var load = Card(v, TUTORIAL_STEP.load).copy.points;
            Assert.Equal(2, load.Count);
            Assert.Equal("An order must be out of the gate by its leave-by time. Late ones pay less and cost reputation.", load[0]);
            Assert.Equal("When something needs you, the Overview tab lists it under Needs attention, most urgent first: late shipments, trucks waiting for a dock and more. Press N to jump to each one in turn.", load[1]);
            var grow = Card(v, TUTORIAL_STEP.grow).copy.points;
            Assert.Equal(4, grow.Count);
            Assert.Equal("Each day closes at midnight with a day report: the money, the on-time record, the XP earned and what to fix first. Y or the Performance tab opens it again.", grow[3]);
            // the keys as the HUD passes them (HudTutorial: Keybinds.Cap of nextIssue and lastReport, PAUSE_CAP, SPEED_CAPS): a moved key is the one named
            Assert.EndsWith("Press J to jump to each one in turn.", TutorialCopy.Step(TUTORIAL_STEP.load, v.Copy("C", "I", "J")).points[1]);
            Assert.EndsWith(" X or the Performance tab opens it again.", TutorialCopy.Step(TUTORIAL_STEP.grow, v.Copy("C", "I", "N", "X")).points[3]);
            // a report key another shortcut has first: none named
            Assert.EndsWith(" what to fix first. The Performance tab opens it again.", TutorialCopy.Step(TUTORIAL_STEP.grow, v.Copy("C", "I", "N", "")).points[3]);
            Assert.StartsWith("Press P to pause or resume. Keys F5 to F8 set the speed", TutorialCopy.Step(TUTORIAL_STEP.welcome, v.Copy("C", "I", "N", "Y", "P", "F5 to F8")).points[2]);
            // each is told once in the whole shift, on its own card
            for (int step = 0; step <= TUTORIAL_STEP.grow; step++)
            {
                string said = Said(v, step);
                Assert.True(said.Contains("to pause or resume") == (step == TUTORIAL_STEP.welcome), $"step {step}: the pause key only on the welcome");
                Assert.True(said.Contains("Needs attention") == (step == TUTORIAL_STEP.load), $"step {step}: Needs attention only at the loading step");
                Assert.True(said.Contains("day report") == (step == TUTORIAL_STEP.grow), $"step {step}: the day report only on the last card");
            }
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

        /// <summary>Midnight at the end of day 1 (16 game hours after the 08:00 start), when day 2 begins.</summary>
        static readonly double MIDNIGHT = Min(16 * 60);

        /// <summary>Until the delivery is unloaded, as a prompt player plays it: docked at its inbound door as it checks in.</summary>
        static void DeliveryUnloaded(SimHarness h)
        {
            DeliveryAtTheGate(h);
            Assert.True(h.cmd.AssignDock(TUTORIAL_TRUCK, h.s.docks["N1"] != null ? "N1" : "D2").ok);
            Assert.True(h.Run(1800, () => h.s.tutorial.step == TUTORIAL_STEP.stock), "the delivery was unloaded");
        }

        /// <summary>Notes when each of the shift's own trucks left the site, as the shift sees it: gone from the map, or out past the gate.</summary>
        static void NoteGone(GameState s, Dictionary<string, double> gone)
        {
            foreach (var id in new[] { TUTORIAL_TRUCK, TUTORIAL_OUTBOUND_TRUCK })
            {
                if (gone.ContainsKey(id)) continue;
                var t = s.trucks[id];
                if (t == null || (t.checkedIn && !Helpers.IsOnSite(t))) gone[id] = s.time;
            }
        }

        /// <summary>What the player is told when a shift that handed the yard over ends by itself: once its trucks have gone, or with the first day.</summary>
        static string ShiftOverBody(bool dayOver) =>
            (dayOver
                ? "The first day is over, so the guided shift is over too, without its reward."
                : "TRK-2481 and TRK-2489 have been and gone, and the shift's card has waited 30 minutes for you, so the guided shift is over, without its reward.") +
            " The yard autopilot stays on, and contract offers, events, the daily target and your career goals are on from now.";

        /// <summary>The opening clients' next bookings, in and out, contract by contract.</summary>
        static List<double> Flows(GameState s)
        {
            var o = new List<double>();
            foreach (var c in s.contracts.active.ValuesInPlace)
            {
                o.Add(c.nextInAt);
                o.Add(c.nextOutAt);
            }
            return o;
        }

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
            double ownDetention = 0, deliveryDockedAt = -1, firstBookedAt = -1, stockAt = -1, endedAt = -1, ownPenalties = 0;
            int stepWhenDocked = -1;
            var gone = new Dictionary<string, double>();
            var ownDelivered = new HashSet<string>();
            bool ownLate = false;
            GameNotification endNotice = null, handNotice = null;
            h.Run(DAY, () =>
            {
                var s = h.s;
                // the shift's own two orders, as they are delivered (they drop off the list of shipments later in the day)
                foreach (var id in new[] { "SHP-78466", "SHP-78450" })
                {
                    var own = s.shipments[id];
                    if (own == null || own.status != ShipmentStatus.delivered || !ownDelivered.Add(id)) continue;
                    ownLate |= own.late;
                    ownPenalties += own.penaltyCharged;
                }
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
                if (stockAt < 0 && s.tutorial.step == TUTORIAL_STEP.stock) stockAt = s.time;
                // (read as it is told: once the shift is over, the day's events and offers fill the list)
                if (handNotice == null && s.tutorial.handoverAt != null) handNotice = s.notifications.FindFirst(n => n.title == "The yard autopilot has taken over");
                NoteGone(s, gone);
                if (endedAt < 0 && !s.tutorial.active)
                {
                    endedAt = s.time;
                    endNotice = s.notifications.FindFirst(n => n.title == "Guided shift over");
                }
                return false;
            });
            var s1 = h.s;
            // half an hour on the step: the yard is handed over (the check runs once a sim second)
            double handover = s1.tutorial.handoverAt ?? -1;
            Assert.True(handover >= dockAt + Min(ProgressionSystem.TUTORIAL_WAIT_YARD) && handover <= dockAt + Min(ProgressionSystem.TUTORIAL_WAIT_YARD) + 1.01, $"handed over {Js.S(Format.GameMinutes(handover - dockAt))} game min into the step");
            Assert.True(s1.settings.autopilot, "the autopilot runs the yard");
            Assert.Contains("TRK-2481 and TRK-2489 are still yours to dock", handNotice?.body ?? "");
            // the clients booked trucks from the handover on, while the shift still kept its own for the player, and the
            // autopilot docked them as they came
            Assert.True(firstBookedAt > handover && firstBookedAt < dockAt + Min(ProgressionSystem.TUTORIAL_WAIT_OWN), $"first client booking {Js.S(Format.GameMinutes(firstBookedAt - dockAt))} game min into the step");
            Assert.True(clientsDocked.Count >= 10, $"{clientsDocked.Count} client trucks docked");
            // an hour on the step: the autopilot docked the delivery, and the step moved on as when the player docks it
            Assert.True(deliveryDockedAt >= dockAt + Min(ProgressionSystem.TUTORIAL_WAIT_OWN), $"docked {Js.S(Format.GameMinutes(deliveryDockedAt - dockAt))} game min into the step");
            Assert.Equal(TUTORIAL_STEP.dock, stepWhenDocked);
            Assert.True(s1.tutorial.step >= TUTORIAL_STEP.stock, $"on to the stock list (step {s1.tutorial.step})");
            // once both its trucks had gone and the stock list had waited half an hour, the shift ended by itself, unpaid
            Assert.True(gone.ContainsKey(TUTORIAL_TRUCK) && gone.ContainsKey(TUTORIAL_OUTBOUND_TRUCK), "both the shift's trucks left the site");
            double lastGone = Math.Max(gone[TUTORIAL_TRUCK], gone[TUTORIAL_OUTBOUND_TRUCK]);
            double due = Math.Max(lastGone, stockAt + Min(ProgressionSystem.TUTORIAL_WAIT_YARD));
            Assert.True(endedAt >= due && endedAt <= due + 1.01, $"the shift ended {Js.S(Format.GameMinutes(endedAt - due))} game min after it had nothing left for the player");
            Assert.True(s1.tutorial.done && !s1.tutorial.active && s1.tutorial.step < TUTORIAL_STEP.done);
            Assert.Equal(ShiftOverBody(false), endNotice?.body);
            // both the shift's trucks were served, the express order on time, and neither billed detention
            Assert.Null(s1.trucks[TUTORIAL_TRUCK]);
            Assert.Null(s1.trucks[TUTORIAL_OUTBOUND_TRUCK]);
            Assert.Equal(2, ownDelivered.Count);
            Assert.False(ownLate, "the delivery and the express order on time");
            Assert.Equal(0, ownPenalties);
            Assert.Equal(0, ownDetention);
            // and the first day is a working day, not a loss
            var day1 = s1.economy.days.FindFirst(d => d.day == 1);
            Assert.NotNull(day1);
            Assert.True(day1.revenue - day1.costs - day1.penalties > 0, $"day 1 net ${Js.S(day1.revenue - day1.costs - day1.penalties)} (revenue ${Js.S(day1.revenue)}, penalties ${Js.S(day1.penalties)})");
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
            // the autopilot docks both the shift's trucks at an hour; the delivery is unloaded while TRK-2489 is still in the
            // yard, so the shift still runs
            var delivery = h.s.shipments["SHP-78466"];
            Assert.True(h.Run(Min(120) - h.s.time, () => delivery.status == ShipmentStatus.delivered), "the delivery was unloaded");
            Assert.False(delivery.late);
            Assert.True(h.s.tutorial.active, "the shift waits on TRK-2489 still");
            Assert.Equal(TUTORIAL_STEP.welcome, h.s.tutorial.step);
            // a player who starts the mission now is told the delivery was taken in once it has gone, and goes on to the stock list
            var later = new SimHarness(new Simulation(SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, new JObject()))).state));
            later.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            Assert.True(later.Run(Min(20), () => later.s.tutorial.step == TUTORIAL_STEP.stock), "on to the stock list");
            Assert.True(later.s.tutorial.active);
            Assert.Contains(later.s.notifications, n => n.title == "Shipment received" && n.body.Contains("The yard autopilot docked TRK-2481 while the shift waited"));
            Assert.DoesNotContain(later.s.notifications, n => n.title == "Delivery turned away");
            // left alone, the shift ends once TRK-2489 has gone too (ShiftEndsOnceBothItsTrucksHaveGone); the express order on time
            Assert.True(h.Run(Min(120) - h.s.time, () => !h.s.tutorial.active), "the shift ended by itself");
            var order = h.s.shipments["SHP-78450"];
            Assert.True(order.status == ShipmentStatus.inTransit || (order.status == ShipmentStatus.delivered && !order.late), $"the express order is on its way or delivered on time ({order.status})");
            Assert.Equal(TUTORIAL_STEP.welcome, h.s.tutorial.step);
            // the rest of the day, untouched, ends in profit
            h.Run(DAY - h.s.time);
            var day1 = h.s.economy.days.FindFirst(d => d.day == 1);
            Assert.True(day1.revenue - day1.costs - day1.penalties > 0, $"day 1 net ${Js.S(day1.revenue - day1.costs - day1.penalties)}");
            Assert.False(order.late);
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

        [Theory(DisplayName = "{0}: a guided career left on the loading step: the yard is handed over at half an hour, the autopilot docks TRK-2489 at an hour, and the express order still goes out on time, with no penalty")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void AGuidedCareerLeftOnTheLoadingStepStillSendsItsOrderOnTime(string start)
        {
            // the order's clock is the player's on this step (the original's), until the shift hands the yard over: from then
            // the shift keeps it waiting for the player as the stock list does, until the autopilot has given its truck a door
            var h = Create(tutorial: true, start: start);
            DeliveryUnloaded(h);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            double loadAt = h.s.tutorial.stepAt.Value;
            var order = h.s.shipments["SHP-78450"];
            double dockedAt = -1, detentionAtHandover = -1, detention = 0;
            Assert.True(h.Run(Min(4 * 60), () =>
            {
                var t = h.s.trucks[TUTORIAL_OUTBOUND_TRUCK];
                if (t != null)
                {
                    detention = Math.Max(detention, t.detentionCharged);
                    if (dockedAt < 0 && !string.IsNullOrEmpty(t.assignedDock)) dockedAt = h.s.time;
                }
                if (detentionAtHandover < 0 && h.s.tutorial.handoverAt != null) detentionAtHandover = detention;
                return order.status == ShipmentStatus.delivered;
            }), "the express order was delivered");
            double handover = h.s.tutorial.handoverAt ?? -1;
            Assert.True(handover >= loadAt + Min(ProgressionSystem.TUTORIAL_WAIT_YARD) && handover <= loadAt + Min(ProgressionSystem.TUTORIAL_WAIT_YARD) + 1.01, $"handed over {Js.S(Format.GameMinutes(handover - loadAt))} game min into the step");
            Assert.True(dockedAt >= loadAt + Min(ProgressionSystem.TUTORIAL_WAIT_OWN), $"docked {Js.S(Format.GameMinutes(dockedAt - loadAt))} game min into the step");
            Assert.False(order.late, $"delivered {Js.S(Format.GameMinutes(order.steps.delivered.Value - order.deadline))} game min after its deadline");
            Assert.Equal(0, order.penaltyCharged);
            Assert.DoesNotContain(h.s.notifications, n => n.title == "SHP-78450 delivered" && n.body.Contains("late"));
            // none billed for the wait from the handover on
            Assert.Equal(detentionAtHandover, detention);
        }

        [Theory(DisplayName = "{0}: a player who reads the welcome and arrival cards {1} game minutes each, then leaves the dock step, still has the delivery unloaded on time")]
        [InlineData("unit", 10)]
        [InlineData("unit", 15)]
        [InlineData("classic", 10)]
        [InlineData("classic", 15)]
        public void APacedPlayerWhoLeavesTheDockStepStillHasTheDeliveryOnTime(string start, double read)
        {
            // the delivery's deadline was fixed 81.5 game minutes after the start: docked by the autopilot an hour into the
            // dock step, it came in late; now its clock waits while the shift keeps it for the player, and until it has a door
            var h = Create(tutorial: true, start: start);
            h.Run(Min(read));
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            h.Run(Min(read));
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            double dockAt = h.s.tutorial.stepAt.Value;
            var delivery = h.s.shipments["SHP-78466"];
            var order = h.s.shipments["SHP-78450"];
            double dockedAt = -1;
            Assert.True(h.Run(Min(5 * 60), () =>
            {
                var t = h.s.trucks[TUTORIAL_TRUCK];
                if (dockedAt < 0 && t != null && !string.IsNullOrEmpty(t.assignedDock)) dockedAt = h.s.time;
                return delivery.status == ShipmentStatus.delivered && order.status == ShipmentStatus.delivered;
            }), "both the shift's orders were delivered");
            Assert.True(dockedAt >= dockAt + Min(ProgressionSystem.TUTORIAL_WAIT_OWN), $"docked {Js.S(Format.GameMinutes(dockedAt - dockAt))} game min into the step");
            Assert.True(delivery.steps.delivered.Value > 9 + Min(80), "unloaded past its first deadline");
            Assert.False(delivery.late, $"unloaded {Js.S(Format.GameMinutes(delivery.steps.delivered.Value - delivery.deadline))} game min after its deadline");
            Assert.Equal(0, delivery.penaltyCharged);
            Assert.False(order.late);
            Assert.Equal(0, order.penaltyCharged);
        }

        [Theory(DisplayName = "classic, seed {0}: a player who leaves the dock step and comes back at the stock list sends the express order out on time, though the card's door is a client's truck's and TRK-2489 queues behind it")]
        [InlineData(2)]
        [InlineData(4)]
        [InlineData(9)]
        [InlineData(12)]
        [InlineData(14)]
        public void APlayerBackAtTheStockListSendsTheExpressOrderOnTimeFromABusyDoor(int seed)
        {
            // the review's games: the autopilot, docking the clients' trucks since the handover, had one at Dock 3, where the
            // order is staged and the loading card sends TRK-2489; it waited behind it 33 to 58 game minutes with its clock
            // running, and the order was delivered up to 26 minutes late ($219). Its clock now waits in that queue too.
            // (played tick for tick as the review's player: each card answered at the first tick it is up)
            var h = Create(tutorial: true, seed: seed);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            h.Run(Config.Balance.TICK);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            Assert.True(h.Run(Min(3 * 60), () => h.s.tutorial.step == TUTORIAL_STEP.stock), "the autopilot docked the delivery, and the shift went on to the stock list");
            Assert.NotNull(h.s.tutorial.handoverAt);
            // back, following the cards at once (the loading card read for a tick, as the review's player did)
            h.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            h.Run(Config.Balance.TICK);
            var order = h.s.shipments["SHP-78450"];
            Assert.Equal("D3", order.plannedDock);
            Assert.True(h.cmd.AssignDock(TUTORIAL_OUTBOUND_TRUCK, order.plannedDock).ok);
            var door = h.s.docks[order.plannedDock];
            Assert.True(door.truckId != null && door.truckId != TUTORIAL_OUTBOUND_TRUCK, $"Dock 3 is {door.truckId ?? "free"}'s");
            Assert.Contains(TUTORIAL_OUTBOUND_TRUCK, door.queue);
            double queuedFrom = h.s.time, queuedTo = -1;
            Assert.True(h.Run(Min(3 * 60), () =>
            {
                var t = h.s.trucks[TUTORIAL_OUTBOUND_TRUCK];
                if (queuedTo < 0 && t != null && door.truckId == t.id) queuedTo = h.s.time;
                return h.s.tutorial.step == TUTORIAL_STEP.staff;
            }), "TRK-2489 was loaded and left");
            Assert.True(queuedTo - queuedFrom >= Min(30), $"queued {Js.S(Format.GameMinutes(queuedTo - queuedFrom))} game min for Dock 3");
            // the player reads the cards on, finishes the shift and is paid for it
            foreach (var step in new[] { TUTORIAL_STEP.upgrades, TUTORIAL_STEP.contracts, TUTORIAL_STEP.grow, TUTORIAL_STEP.done }) h.cmd.TutorialAdvance(step);
            Assert.True(h.s.tutorial.done);
            Assert.Contains(h.s.notifications, n => n.title == "Tutorial complete");
            Assert.True(h.Run(Min(3 * 60), () => order.status == ShipmentStatus.delivered), "the express order was delivered");
            Assert.False(order.late, $"delivered {Js.S(Format.GameMinutes(order.steps.delivered.Value - order.deadline))} game min after its deadline");
            Assert.Equal(0, order.penaltyCharged);
        }

        [Theory(DisplayName = "{0}: a guided career left untouched ends its shift once both its trucks have gone: without its reward, the flows not started again, and contract offers and events on from then")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void ShiftEndsOnceBothItsTrucksHaveGone(string start)
        {
            var h = Create(tutorial: true, start: start);
            var gone = new Dictionary<string, double>();
            List<double> flowsBefore = null;
            Assert.True(h.Run(Min(4 * 60), () =>
            {
                NoteGone(h.s, gone);
                if (!h.s.tutorial.active) return true;
                flowsBefore = Flows(h.s);
                return false;
            }), "the shift ended");
            var s = h.s;
            double endedAt = s.time;
            Assert.NotNull(s.tutorial.handoverAt);
            // at the first check once both have left the site (the welcome card has waited far longer than half an hour)
            Assert.True(gone.ContainsKey(TUTORIAL_TRUCK) && gone.ContainsKey(TUTORIAL_OUTBOUND_TRUCK), "both the shift's trucks have left the site");
            double lastGone = Math.Max(gone[TUTORIAL_TRUCK], gone[TUTORIAL_OUTBOUND_TRUCK]);
            Assert.True(endedAt >= lastGone && endedAt <= lastGone + 1.01, $"ended {Js.S(endedAt - lastGone)} s after the last of them left");
            // as a skip ends it: done, the autopilot on, the step where it was, no reward
            Assert.True(s.tutorial.done);
            Assert.True(s.settings.autopilot);
            Assert.Equal(TUTORIAL_STEP.welcome, s.tutorial.step);
            Assert.DoesNotContain(s.economy.ledger, e => e.label == "Mission: first shift");
            Assert.DoesNotContain(s.notifications, n => n.title == "Tutorial complete");
            var notice = s.notifications.FindFirst(n => n.title == "Guided shift over");
            Assert.NotNull(notice);
            Assert.Equal(ShiftOverBody(false), notice.body);
            Assert.Equal(NotificationLink.goals, notice.link);
            // the clients' flows ran from the handover and are not started over
            Assert.Equal(flowsBefore, Flows(s));
            // the next random decision waits the usual gap; contract offers come again
            double eventAt = s.scheduler.nextEventAt;
            // (the check ran in the tick that ended at endedAt, a tick sooner)
            Assert.True(eventAt >= endedAt - Config.Balance.TICK - 1e-6 + Config.EVENTS.minGap, $"the next decision at {Js.S(eventAt)}, the shift ended at {Js.S(endedAt)}");
            h.Run(2);
            Assert.True(h.s.contracts.nextOfferAt > endedAt, "the offers' clock runs again");
            Assert.True(h.Run(eventAt - h.s.time + 2, () => h.s.scheduler.nextEventAt != eventAt), "the events' clock runs again");
            // and the card stays down
            Assert.False(h.s.tutorial.active);
        }

        [Fact(DisplayName = "a shift that handed the yard over ends with the first day at the latest, even while one of its trucks is still in the yard")]
        public void AHandedOverShiftEndsWithTheFirstDayAtTheLatest()
        {
            // untouched, but for TRK-2489 put on hold at the handover: it never leaves, so the shift has something left in the yard
            var h = Create(tutorial: true, start: "unit");
            Assert.True(h.Run(Min(ProgressionSystem.TUTORIAL_WAIT_YARD) + 2, () => h.s.tutorial.handoverAt != null));
            Assert.True(h.cmd.HoldTruck(TUTORIAL_OUTBOUND_TRUCK, true).ok);
            // the delivery is docked by the autopilot and in time drops off the list of shipments; a player who starts the
            // mission then is told only that it came and went (it may have been turned away, for all the list says)
            Assert.True(h.Run(MIDNIGHT - Min(30) - h.s.time, () => h.s.shipments["SHP-78466"] == null), "the delivery dropped off the list");
            Assert.True(h.s.tutorial.active);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            h.Run(2);
            Assert.Equal(TUTORIAL_STEP.stock, h.s.tutorial.step);
            Assert.Contains(h.s.notifications, n => n.title == "Delivery gone" && n.body.StartsWith("TRK-2481 came and went while the shift waited for you."));
            // midnight: the first day is over, and so is the shift, TRK-2489 still in staging
            Assert.True(h.Run(MIDNIGHT - h.s.time - 1));
            Assert.True(h.s.tutorial.active, "still running a moment before midnight");
            Assert.True(h.Run(3, () => !h.s.tutorial.active), "ended with the day");
            Assert.True(h.s.time >= MIDNIGHT && h.s.time <= MIDNIGHT + 1.01);
            Assert.Equal(2, Format.DayOf(h.s.time));
            Assert.True(h.s.tutorial.done);
            Assert.True(Helpers.IsOnSite(h.s.trucks[TUTORIAL_OUTBOUND_TRUCK]));
            Assert.Equal(ShiftOverBody(true), h.s.notifications.FindFirst(n => n.title == "Guided shift over")?.body);
            Assert.DoesNotContain(h.s.economy.ledger, e => e.label == "Mission: first shift");
            h.Run(2);
            Assert.True(h.s.contracts.nextOfferAt > MIDNIGHT, "the offers' clock runs again");
        }

        /// <summary>What the handover tells a player whose shift has none of its own trucks left to dock.</summary>
        const string HANDED_OVER_NOTHING_LEFT = "The shift waited 30 minutes for you, so your clients' trucks are on their way and the autopilot docks them while you finish the shift.";

        [Theory(DisplayName = "{0}: a player who sends the express order out and then reads card {1} for {2} game minutes: the yard is handed over at half an hour, the shift waits for them, and finishing it pays")]
        [InlineData("unit", TUTORIAL_STEP.upgrades, 31)]
        [InlineData("classic", TUTORIAL_STEP.upgrades, 31)]
        [InlineData("unit", TUTORIAL_STEP.grow, 31)]
        [InlineData("classic", TUTORIAL_STEP.grow, 120)]
        public void APlayerWhoReadsACardAfterTheYardWorkStillFinishesTheShift(string start, int card, double read)
        {
            // the review's games: both the shift's trucks had gone by then, so the shift ended, unpaid, at the first check after
            // the handover, which told the player the autopilot docks the clients' trucks "while you finish the shift"
            var h = Create(tutorial: true, start: start);
            DeliveryUnloaded(h);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            Assert.True(h.cmd.AssignDock(TUTORIAL_OUTBOUND_TRUCK, h.s.shipments["SHP-78450"].plannedDock).ok);
            Assert.True(h.Run(1800, () => h.s.tutorial.step == TUTORIAL_STEP.staff), "the order left");
            for (int step = TUTORIAL_STEP.upgrades; step <= card; step++) h.cmd.TutorialAdvance(step);
            Assert.Equal(card, h.s.tutorial.step);
            double cardAt = h.s.tutorial.stepAt.Value;
            var gone = new Dictionary<string, double>();
            h.Run(Min(read), () =>
            {
                if (h.s.tutorial.handoverAt == null) NoteGone(h.s, gone);
                return false;
            });
            double handover = h.s.tutorial.handoverAt ?? -1;
            Assert.True(handover >= cardAt + Min(ProgressionSystem.TUTORIAL_WAIT_YARD) && handover <= cardAt + Min(ProgressionSystem.TUTORIAL_WAIT_YARD) + 1.01, $"handed over {Js.S(Format.GameMinutes(handover - cardAt))} game min into the card");
            Assert.True(gone.ContainsKey(TUTORIAL_TRUCK) && gone.ContainsKey(TUTORIAL_OUTBOUND_TRUCK), "both the shift's trucks had gone before the handover");
            Assert.Equal(HANDED_OVER_NOTHING_LEFT, h.s.notifications.FindFirst(n => n.title == "The yard autopilot has taken over")?.body);
            // still the player's to finish, the autopilot docking the clients' trucks meanwhile
            Assert.True(h.s.tutorial.active, "the shift waits for the reader");
            Assert.Equal(card, h.s.tutorial.step);
            Assert.True(h.s.settings.autopilot);
            Assert.DoesNotContain(h.s.notifications, n => n.title == "Guided shift over");
            for (int step = card + 1; step <= TUTORIAL_STEP.done; step++) h.cmd.TutorialAdvance(step);
            Assert.True(h.s.tutorial.done && !h.s.tutorial.active);
            Assert.Equal(TUTORIAL_STEP.done, h.s.tutorial.step);
            Assert.Contains(h.s.economy.ledger, e => e.label == "Mission: first shift" && e.amount == TUTORIAL_REWARD.cash);
            Assert.Contains(h.s.notifications, n => n.title == "Tutorial complete");
        }

        [Fact(DisplayName = "a player who sends TRK-2489 out from the stock list and stays on that card: the yard is handed over at half an hour with nothing of the shift's left in it, and the shift ends half an hour after that, not at the handover")]
        public void AShiftWithNothingLeftInTheYardAtTheHandoverEndsHalfAnHourAfterIt()
        {
            var h = Create(tutorial: true, start: "unit");
            DeliveryUnloaded(h);
            double stockAt = h.s.tutorial.stepAt.Value;
            // the order's truck docked from the truck panel, before the card that asks for it
            Assert.True(h.cmd.AssignDock(TUTORIAL_OUTBOUND_TRUCK, h.s.shipments["SHP-78450"].plannedDock).ok);
            var gone = new Dictionary<string, double>();
            double endedAt = -1;
            Assert.True(h.Run(Min(90), () =>
            {
                if (h.s.tutorial.handoverAt == null) NoteGone(h.s, gone);
                if (endedAt < 0 && !h.s.tutorial.active) endedAt = h.s.time;
                return endedAt >= 0;
            }), "the shift ended");
            Assert.Equal(TUTORIAL_STEP.stock, h.s.tutorial.step);
            double handover = h.s.tutorial.handoverAt ?? -1;
            Assert.True(handover >= stockAt + Min(ProgressionSystem.TUTORIAL_WAIT_YARD) && handover <= stockAt + Min(ProgressionSystem.TUTORIAL_WAIT_YARD) + 1.01, $"handed over {Js.S(Format.GameMinutes(handover - stockAt))} game min into the card");
            Assert.True(gone.ContainsKey(TUTORIAL_TRUCK) && gone.ContainsKey(TUTORIAL_OUTBOUND_TRUCK), "both the shift's trucks had gone before the handover");
            Assert.Equal(HANDED_OVER_NOTHING_LEFT, h.s.notifications.FindFirst(n => n.title == "The yard autopilot has taken over")?.body);
            // the player had half an hour from the handover to go on with the cards
            double due = handover + Min(ProgressionSystem.TUTORIAL_WAIT_YARD);
            Assert.True(endedAt >= due && endedAt <= due + 1.01, $"the shift ended {Js.S(Format.GameMinutes(endedAt - handover))} game min after the handover");
            Assert.Equal(ShiftOverBody(false), h.s.notifications.FindFirst(n => n.title == "Guided shift over")?.body);
            Assert.DoesNotContain(h.s.economy.ledger, e => e.label == "Mission: first shift");
        }

        [Fact(DisplayName = "the advice for trucks waiting on a dock assignment: while the guided shift holds the yard it says so and names no Operations software; once it has handed the yard over it names the shift's own trucks while the wait is theirs; a wait mostly the clients' trucks' gets the usual advice")]
        public void WhileTheGuidedShiftHoldsTheYardTheAdviceSaysSo()
        {
            var h = Create(tutorial: true, start: "unit");
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            // the delivery waits for its door, the yard held
            h.Run(Min(ProgressionSystem.TUTORIAL_WAIT_YARD) - 2);
            Assert.Null(h.s.tutorial.handoverAt);
            var held = DelayViews.View(h.s).advice;
            Assert.NotNull(held);
            Assert.Equal(DelayCause.assign, held.cause);
            Assert.Equal(DelayViews.TutorialAssignAdvice(), held.detail);
            Assert.DoesNotContain("Operations software", held.detail);
            Assert.Null(held.upgrade);
            // handed over: the autopilot docks the clients' trucks, and what waits for a door is the shift's own two
            h.Run(Min(15));
            Assert.NotNull(h.s.tutorial.handoverAt);
            var handed = DelayViews.View(h.s).advice;
            Assert.Equal(DelayCause.assign, handed.cause);
            Assert.Equal("The autopilot docks your clients’ trucks; the guided shift keeps TRK-2481 and TRK-2489 for you: give them a door, or skip the tutorial.", handed.detail);
            Assert.Null(handed.upgrade);
            // a wait for doors that is mostly the clients' trucks' is the usual advice's: Operations software (the shift's own
            // wait is kept apart, TutorialState.ownAssignWait, so this reads the same once the shift is over)
            var usual = Config.Delays.DELAY[DelayCause.assign];
            h.s.metrics.delayToday[DelayCause.assign] = h.s.metrics.delayToday.Get(DelayCause.assign) + Min(600);
            var mostlyClients = DelayViews.CauseAdvice(h.s, DelayCause.assign);
            Assert.Equal(usual.advice, mostlyClients.detail);
            Assert.Equal(UpgradeId.opsSoftware, mostlyClients.upgrade);
            Assert.Equal(usual.advice, DelayViews.CauseAdvice(Create(start: "unit").s, DelayCause.assign).detail);
        }

        [Theory(DisplayName = "{0}: once the yard is handed over the assign advice names the shift's trucks still waiting for a door, and not TRK-2489 once it is loaded and pulling out")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void TheHandedOverAssignAdviceNamesNoTruckPullingOut(string start)
        {
            var h = Create(tutorial: true, start: start);
            DeliveryUnloaded(h);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            // the loading step left half an hour: the yard is handed over, and the shift keeps TRK-2489 for the player
            Assert.True(h.Run(Min(ProgressionSystem.TUTORIAL_WAIT_YARD) + 2, () => h.s.tutorial.handoverAt != null), "handed over");
            var t = h.s.trucks[TUTORIAL_OUTBOUND_TRUCK];
            Assert.True(ProgressionSystem.KeptForThePlayer(h.s, t) && ProgressionSystem.WaitsForADoor(t));
            Assert.Equal("The autopilot docks your clients’ trucks; the guided shift keeps TRK-2489 for you: give it a door, or skip the tutorial.", DelayViews.HandedOverAssignAdvice(h.s));
            // given its door, loaded and pulling out: the shift keeps it until its step is done, but it waits for no door
            Assert.True(h.cmd.AssignDock(TUTORIAL_OUTBOUND_TRUCK, h.s.shipments[t.shipmentId].plannedDock).ok);
            Assert.True(h.Run(1800, () => h.s.trucks[TUTORIAL_OUTBOUND_TRUCK]?.status == TruckStatus.leaving), "loaded and pulling out");
            t = h.s.trucks[TUTORIAL_OUTBOUND_TRUCK];
            Assert.Null(t.assignedDock);
            Assert.Equal(TUTORIAL_STEP.load, h.s.tutorial.step);
            Assert.True(ProgressionSystem.KeptForThePlayer(h.s, t));
            Assert.False(ProgressionSystem.WaitsForADoor(t));
            Assert.Equal(SHIFT_WAITED, DelayViews.HandedOverAssignAdvice(h.s));
        }

        [Theory(DisplayName = "{0}: with the yard autopilot switched off after the hand-over, the assign advice does not say it docks the clients' trucks: the player does, while the shift keeps its own for them, and once it is over")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void WithTheAutopilotOffTheShiftsLinesSayThePlayerDocksTheClientsTrucks(string start)
        {
            var h = Create(tutorial: true, start: start);
            DeliveryUnloaded(h);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            Assert.True(h.Run(Min(ProgressionSystem.TUTORIAL_WAIT_YARD) + 2, () => h.s.tutorial.handoverAt != null), "handed over");
            Assert.True(h.cmd.SetAutopilot(false).ok);
            Assert.Equal("The yard autopilot is off, so you give your clients’ trucks their doors; the guided shift keeps TRK-2489 for you: give it a door, or skip the tutorial.", DelayViews.HandedOverAssignAdvice(h.s));
            Assert.True(h.cmd.SetAutopilot(true).ok);
            Assert.Equal("The autopilot docks your clients’ trucks; the guided shift keeps TRK-2489 for you: give it a door, or skip the tutorial.", DelayViews.HandedOverAssignAdvice(h.s));
            // the shift over (skipped), the autopilot switched off again: the past-tense line, the player docking the clients' trucks
            Assert.True(h.cmd.SkipTutorial().ok);
            Assert.True(h.cmd.SetAutopilot(false).ok);
            Assert.Equal(SHIFT_WAITED_OFF, DelayViews.HandedOverAssignAdvice(h.s));
        }

        /// <summary>
        /// The guided shift's line once it keeps none of its trucks waiting (DelayViews.HandedOverAssignAdvice), handed over or
        /// not: the autopilot docks the clients' trucks. It said "this wait was the guided shift’s own trucks, kept for you until
        /// each had a door" until the shift's wait was noted for a shift that never hands the yard over too, and a skip ends.
        /// </summary>
        const string SHIFT_WAITED = "The autopilot docks your clients’ trucks: this wait was mostly the guided shift’s own trucks, kept for you to dock, which no upgrade shortens.";

        /// <summary>The same with the yard autopilot switched off (Settings): the player gives the clients' trucks their doors.</summary>
        const string SHIFT_WAITED_OFF = "The yard autopilot is off, so you give your clients’ trucks their doors: this wait was mostly the guided shift’s own trucks, kept for you to dock, which no upgrade shortens.";

        /// <summary>Noon on day 1 (four game hours after the 08:00 start).</summary>
        static readonly double NOON = Min(4 * 60);

        /// <summary>Day 1's report, read once it is on record.</summary>
        static DayReport Day1Report(GameState s) => DayReports.DayReportOf(new List<GameState> { s }, 1);

        [Theory(DisplayName = "{0}: an untouched guided career played past the shift's own end: its wait for a door, mostly the shift's two trucks held for the player, is put down to them at noon, all afternoon and in day 1's report, with no upgrade")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void AfterAHandedOverShiftTheDaysWaitForADoorIsStillTheShifts(string start)
        {
            // the review's game: the shift ends by itself about 50 minutes after the hand-over, and from then the live advice
            // and day 1's Fix first sent the player to Operations software, with an Upgrades button, for a wait that was
            // mostly the shift's two trucks kept for the player (classic: 59 of the day's 102 minutes), since the advice
            // read the shift's own wait only while it ran, and off its orders, which leave the list of shipments later on
            var h = Create(tutorial: true, start: start);
            Assert.True(h.Run(Min(4 * 60), () => !h.s.tutorial.active), "the shift ended by itself");
            Assert.NotNull(h.s.tutorial.handoverAt);
            Assert.Equal(1, Format.DayOf(h.s.tutorial.handoverAt.Value));
            double own = h.s.tutorial.ownAssignWait ?? 0;
            Assert.True(own >= Min(45), $"the shift's own trucks waited {Js.S(Format.GameMinutes(own))} game min for a door");
            // from the shift's end to midnight the advice for the wait for a door is the shift's, every half hour, as the
            // clients' trucks add to the day's wait; at noon it is the delays panel's advice too, with no upgrade
            bool sawNoon = false;
            double next = h.s.time;
            h.Run(MIDNIGHT - 2 - h.s.time, () =>
            {
                var s = h.s;
                if (s.time < next) return false;
                next = s.time + Min(30);
                Assert.Equal(own, s.tutorial.ownAssignWait);
                var a = DelayViews.CauseAdvice(s, DelayCause.assign);
                Assert.True(a.detail == SHIFT_WAITED && a.upgrade == null, $"at {Js.S(Format.GameMinutes(s.time))} game min: {a.detail} ({a.upgrade})");
                if (!sawNoon && s.time >= NOON)
                {
                    sawNoon = true;
                    var noon = DelayViews.View(s).advice;
                    Assert.NotNull(noon);
                    // (round 4: in the classic building the rest breaks from 09:00 make the wait for a forklift the panel's
                    // first advice by noon; the wait for a door's own advice is the shift's all the same, above)
                    if (!(start == "classic" && noon.cause == DelayCause.forklift))
                    {
                        Assert.Equal(DelayCause.assign, noon.cause);
                        Assert.Equal(SHIFT_WAITED, noon.detail);
                        Assert.Null(noon.upgrade);
                    }
                    Assert.DoesNotContain("Operations software", noon.detail);
                }
                return false;
            });
            Assert.True(sawNoon);
            // day 1's report: Fix first the same, and no Upgrades button (the report offers one for an upgrade)
            h.Run(4);
            var day1 = h.s.economy.days.FindFirst(d => d.day == 1);
            Assert.NotNull(day1);
            Assert.True(own * 2 >= day1.delays.Get(DelayCause.assign), $"the shift's {Js.S(Format.GameMinutes(own))} of the day's {Js.S(Format.GameMinutes(day1.delays.Get(DelayCause.assign)))} game min");
            var report = Day1Report(h.s);
            // (round 4: in the classic building the floor's rest breaks and pre-use checks make the wait for a forklift the
            // day's bigger hold-up by midnight; Fix first is then that, not the wait for a door, so it cannot send the player
            // to Operations software for the shift's trucks either)
            if (report.advice.cause == DelayCause.forklift && start == "classic") Assert.NotEqual(UpgradeId.opsSoftware, report.advice.upgrade);
            else
            {
                Assert.Equal(DelayCause.assign, report.advice.cause);
                Assert.StartsWith("Waiting for a dock assignment:", report.advice.title);
                Assert.Equal(SHIFT_WAITED, report.advice.detail);
                Assert.Null(report.advice.upgrade);
            }
            // the shift's orders have long left the list of shipments; the shift's wait is kept, through a save too
            Assert.Null(h.s.shipments["SHP-78466"]);
            Assert.Null(h.s.shipments["SHP-78450"]);
            Assert.Equal(own, h.s.tutorial.ownAssignWait);
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, new JObject()))).state;
            Assert.Equal(own, back.tutorial.ownAssignWait);
            // (the reloaded report's Fix first is the one above: round 4's classic day may have the wait for a forklift first)
            Assert.Equal(report.advice.detail, Day1Report(back).advice.detail);
            if (report.advice.cause == DelayCause.assign) Assert.Equal(SHIFT_WAITED, Day1Report(back).advice.detail);
            // the next day's wait is the next day's: the usual advice
            Assert.Equal(Config.Delays.DELAY[DelayCause.assign].advice, DelayViews.CauseAdvice(h.s, DelayCause.assign).detail);
        }

        [Theory(DisplayName = "{0}: a guided career whose day's wait for a door was mostly the clients' trucks' (the autopilot switched off once the shift was over) gets the usual advice, Operations software, at noon and in day 1's report")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void WhenTheClientsTrucksWaitedMostTheAdviceIsTheUsual(string start)
        {
            var h = Create(tutorial: true, start: start);
            Assert.True(h.Run(Min(4 * 60), () => !h.s.tutorial.active), "the shift ended by itself");
            double own = h.s.tutorial.ownAssignWait ?? 0;
            Assert.True(own > 0);
            // the player takes the yard: nobody gives the clients' trucks a door
            Assert.True(h.cmd.SetAutopilot(false).ok);
            var usual = Config.Delays.DELAY[DelayCause.assign];
            h.Run(NOON - h.s.time);
            Assert.True(own * 2 < h.s.metrics.delayToday.Get(DelayCause.assign), "the clients' trucks waited longer than the shift's");
            var noon = DelayViews.View(h.s).advice;
            Assert.Equal(DelayCause.assign, noon.cause);
            Assert.Equal(usual.advice, noon.detail);
            Assert.Equal(UpgradeId.opsSoftware, noon.upgrade);
            h.Run(MIDNIGHT + 2 - h.s.time);
            var report = Day1Report(h.s);
            Assert.Equal(DelayCause.assign, report.advice.cause);
            Assert.Equal(usual.advice, report.advice.detail);
            Assert.Equal(UpgradeId.opsSoftware, report.advice.upgrade);
            Assert.Equal(own, h.s.tutorial.ownAssignWait);
        }

        /// <summary>
        /// The guided shift as a paced player plays it, a tick count at a time: each card read <paramref name="read"/> game
        /// minutes (under TUTORIAL_WAIT_YARD, so the yard is never handed over) before it is answered: the delivery docked at its
        /// inbound door, the order at its staging door, then the crew, an upgrade passed, contracts and growing, until the shift
        /// is done. <paramref name="eachTick"/> runs after every tick.
        /// </summary>
        static void PlayPaced(SimHarness h, double read, Action eachTick)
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
            void Read() => Tick(() => false, Min(read));
            Read();
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            Read();
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            Read();
            Assert.True(h.s.trucks[TUTORIAL_TRUCK]?.checkedIn == true, "the delivery waits at the gate");
            Assert.True(h.cmd.AssignDock(TUTORIAL_TRUCK, h.s.docks["N1"] != null ? "N1" : "D2").ok);
            Assert.True(Tick(() => h.s.tutorial.step == TUTORIAL_STEP.stock, 1800), "the delivery was unloaded");
            Read();
            h.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            Read();
            var o = h.s.trucks[TUTORIAL_OUTBOUND_TRUCK];
            Assert.True(h.cmd.AssignDock(TUTORIAL_OUTBOUND_TRUCK, h.s.shipments[o.shipmentId].plannedDock).ok);
            Assert.True(Tick(() => h.s.tutorial.step == TUTORIAL_STEP.staff, 1800), "the order left");
            foreach (var step in new[] { TUTORIAL_STEP.upgrades, TUTORIAL_STEP.contracts, TUTORIAL_STEP.grow, TUTORIAL_STEP.done })
            {
                Read();
                h.cmd.TutorialAdvance(step);
            }
            Assert.True(h.s.tutorial.done && !h.s.tutorial.active, "the shift is done");
        }

        /// <summary>13:00 on day 1 (five game hours after the 08:00 start).</summary>
        static readonly double ONE_PM = Min(5 * 60);

        [Theory(DisplayName = "{0}: a paced player who reads every card {1} game minutes (never half an hour, so the yard is never handed over): the shift's own trucks' wait for a door is their orders' wait at its end, and from then the day's wait for a door is put down to them while it is mostly theirs, with no upgrade, at 12:00 and 13:00, every half hour to midnight and in day 1's report, through a save; day 2's is the usual advice")]
        [InlineData("unit", 25, true)]
        [InlineData("classic", 25, true)]
        [InlineData("unit", 10, true)]
        [InlineData("classic", 10, false)]
        public void APacedPlayersDaysWaitForADoorIsStillTheShifts(string start, double read, bool reportOnAssign)
        {
            // the review's game: 25 game minutes a card, the shift over at about 12:16 with every one of the day's 97.7 minutes
            // of waiting for a door the shift's own two trucks', held for the player; from then to midnight the delays panel and
            // day 1's Fix first sent the player to Operations software, with an Upgrades button (97.7 of 127 minutes at midnight),
            // since only a shift that had handed the yard over noted its own trucks' wait
            var h = Create(tutorial: true, start: start);
            var usual = Config.Delays.DELAY[DelayCause.assign];
            double own = -1;
            bool sawNoon = false, sawOne = false, oneIsTheShifts = false;
            // the delays panel at 12:00 and 13:00: the hold's advice while the shift runs; once it is over, the shift's line
            // with no upgrade while its own trucks' wait is at least half the day's, the usual advice once it is not
            void Panel(GameState st, ref bool seen, double at)
            {
                if (seen || st.time < at) return;
                seen = true;
                var v = DelayViews.View(st).advice;
                if (v?.cause != DelayCause.assign) return;
                string when = $"{(at == NOON ? "12:00" : "13:00")}: {v.detail} ({v.upgrade})";
                if (st.tutorial.active) Assert.True(v.detail == DelayViews.TutorialAssignAdvice() && v.upgrade == null, when);
                else if (own * 2 >= st.metrics.delayToday.Get(DelayCause.assign))
                {
                    Assert.True(v.detail == SHIFT_WAITED && v.upgrade == null, when);
                    if (at == ONE_PM) oneIsTheShifts = true;
                }
                else Assert.True(v.detail == usual.advice && v.upgrade == UpgradeId.opsSoftware, when);
            }
            PlayPaced(h, read, () =>
            {
                var tut = h.s.tutorial;
                Assert.Null(tut.handoverAt);
                // while it runs the shift's own wait is its orders' wait, at every tick
                if (tut.active && tut.ownAssignWait != null) Assert.Equal(OrdersWait(h.s), tut.ownAssignWait);
                Panel(h.s, ref sawNoon, NOON);
            });
            var s = h.s;
            Assert.Equal(TUTORIAL_STEP.done, s.tutorial.step);
            Assert.Null(s.tutorial.handoverAt);
            Assert.Equal(1, s.day);
            // at its end the stored value is the shift's two orders' wait for a door, counted on the orders
            own = s.tutorial.ownAssignWait.Value;
            Assert.Equal(OrdersWait(s), own);
            Assert.True(own >= Min(3 * read), $"the shift's own trucks waited {Js.S(Format.GameMinutes(own))} game min for a door");
            Assert.True(own * 2 >= s.metrics.delayToday.Get(DelayCause.assign), "the day's wait for a door so far is mostly theirs");
            var end = DelayViews.CauseAdvice(s, DelayCause.assign);
            Assert.Equal(SHIFT_WAITED, end.detail);
            Assert.Null(end.upgrade);
            // every half hour to midnight, as the clients' trucks add to the day's wait
            int theShifts = 0;
            double next = s.time;
            h.Run(MIDNIGHT - 2 - h.s.time, () =>
            {
                var st = h.s;
                Assert.Equal(own, st.tutorial.ownAssignWait);
                Panel(st, ref sawNoon, NOON);
                Panel(st, ref sawOne, ONE_PM);
                if (st.time < next) return false;
                next = st.time + Min(30);
                var a = DelayViews.CauseAdvice(st, DelayCause.assign);
                string at = $"at {Js.S(Format.GameMinutes(st.time))} game min, the shift's {Js.S(Format.GameMinutes(own))} of {Js.S(Format.GameMinutes(st.metrics.delayToday.Get(DelayCause.assign)))}: {a.detail} ({a.upgrade})";
                if (own * 2 >= st.metrics.delayToday.Get(DelayCause.assign))
                {
                    Assert.True(a.detail == SHIFT_WAITED && a.upgrade == null, at);
                    theShifts++;
                }
                else Assert.True(a.detail == usual.advice && a.upgrade == UpgradeId.opsSoftware, at);
                return false;
            });
            Assert.True(sawNoon && sawOne);
            Assert.True(theShifts >= 2, $"{theShifts} half hours");
            // a 25-minute reader's shift ends after noon: at 13:00 the delays panel names the shift's trucks, not Operations software
            if (read == 25) Assert.True(oneIsTheShifts, "13:00: the shift's line");
            // day 1's report: Fix first the same when it is the wait for a door (and so no Upgrades button)
            h.Run(4);
            var day1 = h.s.economy.days.FindFirst(d => d.day == 1);
            Assert.NotNull(day1);
            double dayWait = day1.delays.Get(DelayCause.assign);
            var report = Day1Report(h.s);
            if (reportOnAssign)
            {
                Assert.True(own * 2 >= dayWait, $"the shift's {Js.S(Format.GameMinutes(own))} of the day's {Js.S(Format.GameMinutes(dayWait))} game min");
                Assert.Equal(DelayCause.assign, report.advice.cause);
                Assert.StartsWith("Waiting for a dock assignment:", report.advice.title);
                Assert.Equal(SHIFT_WAITED, report.advice.detail);
                Assert.Null(report.advice.upgrade);
            }
            else
            {
                // (the classic building's 10-minute reader: the clients' trucks waited longer by the evening, 21:50, and the
                // day's biggest hold-up was the wait for forklifts)
                // the usual advice, not the shift's line (under the reputation rule of 2.3 the day's biggest hold-up is the
                // wait for a door itself, SimTests.REPUTATION_RULE_CASES; either way it is not put down to the shift). Round 4's
                // floor routines change the evening, so which wait is the bigger is read from the day itself
                if (own * 2 < dayWait) Assert.NotEqual(SHIFT_WAITED, report.advice.detail);
                else if (report.advice.cause == DelayCause.assign) Assert.Equal(SHIFT_WAITED, report.advice.detail);
                else Assert.NotEqual(UpgradeId.opsSoftware, report.advice.upgrade);
            }
            // through a save; a save made after the shift by a build that did not keep its wait has the usual advice
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, new JObject()))).state;
            Assert.Equal(own, back.tutorial.ownAssignWait);
            Assert.Equal(report.advice.detail, Day1Report(back).advice.detail);
            var raw = JObject.Parse(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, new JObject())));
            ((JObject)raw["state"]["tutorial"]).Remove("ownAssignWait");
            var old = SaveSystem.RestoreSave(raw).state;
            Assert.Null(old.tutorial.ownAssignWait);
            if (reportOnAssign)
            {
                Assert.Equal(usual.advice, Day1Report(old).advice.detail);
                Assert.Equal(UpgradeId.opsSoftware, Day1Report(old).advice.upgrade);
            }
            // the next day's wait is the next day's: the usual advice
            Assert.Equal(2, h.s.day);
            var d2 = DelayViews.CauseAdvice(h.s, DelayCause.assign);
            Assert.Equal(usual.advice, d2.detail);
            Assert.Equal(UpgradeId.opsSoftware, d2.upgrade);
        }

        [Theory(DisplayName = "{0}: a paced player who switches the yard autopilot off once the shift is over: the shift's line says the player docks the clients' trucks while the day's wait for a door is still mostly the shift's, then the usual advice, Operations software, live and in day 1's report, once the clients' trucks have waited longer")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void APacedPlayerWhoSwitchesTheAutopilotOffGetsTheUsualAdviceOnceTheClientsTrucksWaitMost(string start)
        {
            var h = Create(tutorial: true, start: start);
            PlayPaced(h, 25, () => { });
            double own = h.s.tutorial.ownAssignWait.Value;
            Assert.True(h.cmd.SetAutopilot(false).ok);
            var off = DelayViews.CauseAdvice(h.s, DelayCause.assign);
            Assert.Equal(SHIFT_WAITED_OFF, off.detail);
            Assert.Null(off.upgrade);
            // nobody gives the clients' trucks a door: once they have waited longer than the shift's, the usual advice
            var usual = Config.Delays.DELAY[DelayCause.assign];
            Assert.True(h.Run(MIDNIGHT - Min(60) - h.s.time, () => own * 2 < h.s.metrics.delayToday.Get(DelayCause.assign)), "the clients' trucks waited longer");
            var a = DelayViews.CauseAdvice(h.s, DelayCause.assign);
            Assert.Equal(usual.advice, a.detail);
            Assert.Equal(UpgradeId.opsSoftware, a.upgrade);
            var panel = DelayViews.View(h.s).advice;
            Assert.Equal(DelayCause.assign, panel.cause);
            Assert.Equal(usual.advice, panel.detail);
            Assert.Equal(UpgradeId.opsSoftware, panel.upgrade);
            h.Run(MIDNIGHT + 2 - h.s.time);
            var report = Day1Report(h.s);
            Assert.Equal(DelayCause.assign, report.advice.cause);
            Assert.Equal(usual.advice, report.advice.detail);
            Assert.Equal(UpgradeId.opsSoftware, report.advice.upgrade);
            Assert.Equal(own, h.s.tutorial.ownAssignWait);
        }

        /// <summary>
        /// The shift's own two orders' wait for a dock assignment as their orders keep it (SHP-78466, the delivery's, and
        /// SHP-78450, the express order's): an independent count of what TutorialState.ownAssignWait notes while the shift holds
        /// the yard.
        /// </summary>
        static double OrdersWait(GameState st)
        {
            double w = 0;
            foreach (var id in new[] { "SHP-78466", "SHP-78450" }) w += st.shipments[id]?.delays?.Get(DelayCause.assign) ?? 0;
            return w;
        }

        [Theory(DisplayName = "{0}: the shift's own wait for a door is noted from its first check, as its orders' wait at every tick until the hand-over, which reads the same off the orders again; a prompt player's game notes its orders' wait too")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void TheShiftsOwnWaitIsNotedFromItsFirstCheck(string start)
        {
            // left on the dock step: until the hand-over the day's whole wait for a door is the shift's (no client's truck yet)
            var h = Create(tutorial: true, start: start);
            Assert.Null(h.s.tutorial.ownAssignWait);
            Assert.True(h.Run(1, () => h.s.tutorial.ownAssignWait != null), "noted at the first check");
            Assert.Equal(12, h.s.tick);
            Assert.Equal(OrdersWait(h.s), h.s.tutorial.ownAssignWait);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            // the value noted at every tick before the hand-over is the orders' wait; at the hand-over's check the express
            // order's wait since the last check is taken back off both (HoldTutorialOutbound), and the hand-over reads the
            // orders again: the running value, so nothing is counted twice
            double before = -1, heldBefore = -1;
            int ticks = 0;
            Assert.True(h.Run(Min(ProgressionSystem.TUTORIAL_WAIT_YARD) + 2, () =>
            {
                if (h.s.tutorial.handoverAt != null) return true;
                Assert.Equal(OrdersWait(h.s), h.s.tutorial.ownAssignWait);
                before = h.s.tutorial.ownAssignWait.Value;
                heldBefore = h.s.shipments["SHP-78450"].delays?.Get(DelayCause.assign) ?? 0;
                ticks++;
                return false;
            }), "handed over");
            Assert.True(ticks > 5000, $"{ticks} ticks");
            Assert.Equal(before - heldBefore, h.s.tutorial.ownAssignWait);
            Assert.True(h.s.tutorial.ownAssignWait > Min(20), $"{Js.S(Format.GameMinutes(h.s.tutorial.ownAssignWait ?? 0))} game min");
            Assert.Equal(OrdersWait(h.s), h.s.tutorial.ownAssignWait);
            // while it keeps both for the player it is their orders' wait, though the clients' trucks wait too
            h.Run(Min(20));
            Assert.True(ProgressionSystem.KeptForThePlayer(h.s, h.s.trucks[TUTORIAL_TRUCK]));
            Assert.Equal(OrdersWait(h.s), h.s.tutorial.ownAssignWait.Value, 6);
            // a save made after a hand-over by a game from before the shift's own wait was kept: the next check notes it from
            // its orders' wait
            var raw = JObject.Parse(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, new JObject())));
            Assert.NotNull(raw["state"]["tutorial"]["ownAssignWait"]);
            ((JObject)raw["state"]["tutorial"]).Remove("ownAssignWait");
            var old = new SimHarness(new Simulation(SaveSystem.RestoreSave(raw).state));
            Assert.Null(old.s.tutorial.ownAssignWait);
            Assert.True(old.Run(2, () => old.s.tutorial.ownAssignWait != null), "noted at the next check");
            Assert.Equal(OrdersWait(old.s), old.s.tutorial.ownAssignWait.Value, 6);
            // a save 2.1.0 made with the shift holding the yard (no hand-over, no wait kept): noted at the next check too
            var g = Create(tutorial: true, start: start);
            g.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            g.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            g.Run(Min(20));
            var held = JObject.Parse(SaveSystem.Serialize(SaveSystem.MakeSaveFile(g.s, new JObject())));
            Assert.Null(held["state"]["tutorial"]["handoverAt"]);
            ((JObject)held["state"]["tutorial"]).Remove("ownAssignWait");
            ((JObject)held["state"]["tutorial"]).Remove("stepAt");
            var was = new SimHarness(new Simulation(SaveSystem.RestoreSave(held).state));
            Assert.Null(was.s.tutorial.ownAssignWait);
            Assert.True(was.Run(2, () => was.s.tutorial.ownAssignWait != null), "noted at the next check");
            Assert.True(was.s.tutorial.ownAssignWait > Min(15), $"{Js.S(Format.GameMinutes(was.s.tutorial.ownAssignWait ?? 0))} game min");
            Assert.Equal(OrdersWait(was.s), was.s.tutorial.ownAssignWait);
            // a prompt player's game notes its orders' wait while the shift runs (TRK-2481 docked as it checks in, TRK-2489
            // at its step), and keeps it once the shift is over
            var p = Create(tutorial: true, start: start);
            double? atEnd = null;
            PlayPromptly(p, () =>
            {
                var tut = p.s.tutorial;
                if (tut.active && p.s.tick > 11) Assert.Equal(OrdersWait(p.s), tut.ownAssignWait);
                if (!tut.active) atEnd ??= tut.ownAssignWait;
            });
            Assert.True(p.s.tutorial.done);
            Assert.Null(p.s.tutorial.handoverAt);
            Assert.NotNull(atEnd);
            Assert.Equal(atEnd, p.s.tutorial.ownAssignWait);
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

        /// <summary>The Settings line for the yard autopilot while the guided shift holds it, switched off as the shift starts it.</summary>
        const string HINT_HELD_OFF = "Turns on when the tutorial ends, or once a step has waited 30 minutes for you.";

        /// <summary>The handed-over shift's line while it keeps both its trucks waiting for a door for the player.</summary>
        const string HINT_KEEPS_BOTH = "Docks your clients’ trucks now. The guided shift keeps TRK-2481 and TRK-2489 for you to give them a door; if a step waits 60 minutes for you, the autopilot docks them too.";

        [Theory(DisplayName = "{0}: the Settings line for the yard autopilot says what it does during the guided shift, as its toggle stands: off until a step has waited half an hour, then the clients' trucks while the shift keeps its own still waiting for a door for the player, until a step has waited an hour; switched on before that, held until the loading step; switched off after it, nobody's until the shift ends; otherwise the usual line")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void TheSettingsLineForTheAutopilotSaysWhatItDoes(string start)
        {
            // (the HUD shows the usual line where this is null)
            Assert.Null(TutorialContext.AutopilotHint(Create(start: start).s));
            var h = Create(tutorial: true, start: start);
            Assert.Equal(HINT_HELD_OFF, TutorialContext.AutopilotHint(h.s));
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            Assert.True(h.Run(Min(ProgressionSystem.TUTORIAL_WAIT_YARD) + 2, () => h.s.tutorial.handoverAt != null), "handed over");
            Assert.Equal(HINT_KEEPS_BOTH, TutorialContext.AutopilotHint(h.s));
            // switched off after the hand-over (Settings does not stop it): the autopilot docks nobody, the shift's trucks nor
            // the clients', until the shift ends and turns it on again; switched on again, the line it had
            var off = new SimHarness(new Simulation(SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, new JObject()))).state));
            Assert.True(off.cmd.SetAutopilot(false).ok);
            Assert.Equal("Off: you give every truck its door, your clients’ trucks too. It turns on again when the tutorial ends.", TutorialContext.AutopilotHint(off.s));
            Assert.False(off.Run(Min(60), () => off.s.trucks.Some(t => !string.IsNullOrEmpty(t.assignedDock))), "nobody docked a truck");
            Assert.True(off.s.tutorial.active);
            Assert.True(off.cmd.SkipTutorial().ok);
            Assert.True(off.s.settings.autopilot, "on again once the shift is over");
            Assert.Null(TutorialContext.AutopilotHint(off.s));
            Assert.True(h.cmd.SetAutopilot(false).ok);
            Assert.True(h.cmd.SetAutopilot(true).ok);
            Assert.Equal(HINT_KEEPS_BOTH, TutorialContext.AutopilotHint(h.s));
            // left an hour: the autopilot has the shift's own trucks too, and works as it always does
            var left = new SimHarness(new Simulation(SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, new JObject()))).state));
            Assert.True(left.Run(Min(40), () => ProgressionSystem.OwnTrucksFree(left.s)), "the autopilot has the shift's own trucks");
            Assert.True(left.s.tutorial.active);
            Assert.Null(TutorialContext.AutopilotHint(left.s));
            // the player docks the delivery: the shift keeps the order's truck alone for them, until it has a door too
            Assert.True(h.cmd.AssignDock(TUTORIAL_TRUCK, h.s.docks["N1"] != null ? "N1" : "D2").ok);
            Assert.Equal("Docks your clients’ trucks now. The guided shift keeps TRK-2489 for you to give it a door; if a step waits 60 minutes for you, the autopilot docks it too.", TutorialContext.AutopilotHint(h.s));
            Assert.True(h.Run(1800, () => h.s.tutorial.step == TUTORIAL_STEP.stock), "the delivery was unloaded");
            h.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            Assert.True(h.cmd.AssignDock(TUTORIAL_OUTBOUND_TRUCK, h.s.shipments["SHP-78450"].plannedDock).ok);
            Assert.True(h.s.tutorial.active);
            Assert.Null(TutorialContext.AutopilotHint(h.s));
            // switched on before a hand-over: held until the loading step, so the player docks the delivery; from that step
            // it runs, and docks the order's truck as it would any truck (no client's truck comes before the shift ends or
            // hands the yard over): the usual line. Switched off again, the line it had at the start
            var p = Create(tutorial: true, start: start);
            Assert.True(p.cmd.SetAutopilot(true).ok);
            Assert.Equal("On, but held by the guided shift so you can dock its trucks yourself: it starts at the loading step, once a step has waited 30 minutes for you, or when the tutorial ends.", TutorialContext.AutopilotHint(p.s));
            DeliveryUnloaded(p);
            Assert.Null(p.s.tutorial.handoverAt);
            Assert.Null(p.s.trucks[TUTORIAL_OUTBOUND_TRUCK]?.assignedDock);
            p.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            Assert.Null(TutorialContext.AutopilotHint(p.s));
            Assert.True(p.Run(Min(60), () => !string.IsNullOrEmpty(p.s.trucks[TUTORIAL_OUTBOUND_TRUCK]?.assignedDock)), "the autopilot docked the order's truck");
            Assert.False(p.s.trucks[TUTORIAL_OUTBOUND_TRUCK].manual);
            Assert.Null(p.s.tutorial.handoverAt);
            Assert.True(p.cmd.SetAutopilot(false).ok);
            Assert.Equal(HINT_HELD_OFF, TutorialContext.AutopilotHint(p.s));
        }

        [Theory(DisplayName = "{0}: the HUD tells an unload step the yard autopilot moved the guided shift on to (it docked the delivery after a hand-over) from one the player's own docking brought: only the first leaves the camera and the cutaway where the player has them")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void AnUnloadTheAutopilotMovedTheShiftOnToIsToldApart(string start)
        {
            // a prompt player docks the delivery: the camera goes to its door, as it always has
            var p = Create(tutorial: true, start: start);
            DeliveryAtTheGate(p);
            Assert.True(p.cmd.AssignDock(TUTORIAL_TRUCK, p.s.docks["N1"] != null ? "N1" : "D2").ok);
            Assert.True(p.Run(2, () => p.s.tutorial.step == TUTORIAL_STEP.unload));
            Assert.Null(p.s.tutorial.handoverAt);
            Assert.True(p.s.trucks[TUTORIAL_TRUCK].manual);
            Assert.False(TutorialContext.MovedOnByTheAutopilot(p.s));
            // the dock step left: handed over at half an hour, the delivery docked by the autopilot at an hour, and the shift
            // on to the unload with no move of the player's
            var h = Create(tutorial: true, start: start);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            Assert.True(h.Run(Min(2 * 60), () => h.s.tutorial.step == TUTORIAL_STEP.unload), "the autopilot docked the delivery");
            Assert.NotNull(h.s.tutorial.handoverAt);
            Assert.False(h.s.trucks[TUTORIAL_TRUCK].manual);
            Assert.True(TutorialContext.MovedOnByTheAutopilot(h.s));
            // no more once the unload is over
            Assert.True(h.Run(1800, () => h.s.tutorial.step == TUTORIAL_STEP.stock));
            Assert.False(TutorialContext.MovedOnByTheAutopilot(h.s));
            // a player back within the hour who docks the delivery after the hand-over: their own move, which the camera follows
            var b = Create(tutorial: true, start: start);
            b.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            b.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            b.Run(Min(45));
            Assert.NotNull(b.s.tutorial.handoverAt);
            Assert.True(b.cmd.AssignDock(TUTORIAL_TRUCK, b.s.docks["N1"] != null ? "N1" : "D2").ok);
            Assert.True(b.Run(2, () => b.s.tutorial.step == TUTORIAL_STEP.unload));
            Assert.False(TutorialContext.MovedOnByTheAutopilot(b.s));
        }

        [Theory(DisplayName = "{0}: an unload the player's own Start the mission brought is theirs though the autopilot docked the delivery while the welcome card waited, so the camera goes to its door as it did; one the autopilot brought once the player had moved on is not")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void AnUnloadThePlayersOwnStartBroughtIsTheirs(string start)
        {
            // the review's game: the welcome card left over an hour, so the yard was handed over at half an hour and the
            // autopilot docked the delivery at an hour, the card still on the welcome
            var w = Create(tutorial: true, start: start);
            Assert.True(w.Run(Min(2 * 60), () => !string.IsNullOrEmpty(w.s.trucks[TUTORIAL_TRUCK]?.assignedDock)), "the autopilot docked the delivery");
            Assert.Equal(TUTORIAL_STEP.welcome, w.s.tutorial.step);
            Assert.NotNull(w.s.tutorial.handoverAt);
            Assert.False(w.s.trucks[TUTORIAL_TRUCK].manual);
            // the player is back and presses Start the mission, which the HUD notes as their move (Hud.Advance); the card,
            // finding the delivery at a door, goes on to the dock step at once (Hud.UpdateTutorial), and the shift to the
            // unload at its next check, which the autopilot's docking would have brought too: the player's still
            bool moved = true;
            w.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            w.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            Assert.False(TutorialContext.StepByAutopilot(w.s, ref moved));
            Assert.True(moved, "the dock step, done already, is passed at once");
            Assert.True(w.Run(2, () => w.s.tutorial.step == TUTORIAL_STEP.unload));
            Assert.True(TutorialContext.MovedOnByTheAutopilot(w.s));
            Assert.False(TutorialContext.StepByAutopilot(w.s, ref moved), "the unload came from the player's click: the camera goes to the door, the roof lifts");
            Assert.False(moved);
            // a player who started the mission promptly and then left the arrival card: their move ends at the arrival, which
            // waits for them; at an hour the autopilot docks the delivery, the card goes on to the dock step, and the shift to
            // the unload with no move of the player's
            var a = Create(tutorial: true, start: start);
            moved = true;
            a.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            Assert.False(TutorialContext.StepByAutopilot(a.s, ref moved));
            Assert.False(moved);
            Assert.True(a.Run(Min(2 * 60), () => !string.IsNullOrEmpty(a.s.trucks[TUTORIAL_TRUCK]?.assignedDock)), "the autopilot docked the delivery");
            Assert.Equal(TUTORIAL_STEP.arrival, a.s.tutorial.step);
            Assert.NotNull(a.s.tutorial.handoverAt);
            a.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            Assert.False(TutorialContext.StepByAutopilot(a.s, ref moved));
            Assert.True(a.Run(2, () => a.s.tutorial.step == TUTORIAL_STEP.unload));
            Assert.True(TutorialContext.StepByAutopilot(a.s, ref moved), "the unload the autopilot brought: the camera stays where the player has it");
            Assert.False(moved);
            // a prompt player's own docking: theirs, as always
            var p = Create(tutorial: true, start: start);
            DeliveryAtTheGate(p);
            moved = false;
            Assert.False(TutorialContext.StepByAutopilot(p.s, ref moved));
            Assert.True(p.cmd.AssignDock(TUTORIAL_TRUCK, p.s.docks["N1"] != null ? "N1" : "D2").ok);
            Assert.True(p.Run(2, () => p.s.tutorial.step == TUTORIAL_STEP.unload));
            Assert.False(TutorialContext.StepByAutopilot(p.s, ref moved));
        }

        [Theory(DisplayName = "{0}: the advice for a wait for a door follows the yard autopilot as the guided shift has it, as its Settings line does: the hold's advice while the shift keeps it off or holds it, not from the loading step once it is switched on and docks the order's truck itself, the hold's again once switched off before a hand-over, and never once the shift has handed the yard over or is over")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void TheAssignAdviceFollowsTheAutopilotAsTheShiftHasIt(string start)
        {
            string hold = DelayViews.TutorialAssignAdvice();
            var usual = Config.Delays.DELAY[DelayCause.assign];
            string AssignAdviceOf(SimHarness g) => DelayViews.CauseAdvice(g.s, DelayCause.assign).detail;
            var p = Create(tutorial: true, start: start);
            // off as the shift starts it: the shift turns it on at a hand-over or its end
            Assert.False(p.s.settings.autopilot);
            Assert.True(TutorialContext.AutopilotHeldByTheShift(p.s));
            Assert.Equal(hold, AssignAdviceOf(p));
            // switched on before a hand-over: held until the loading step, as DockSystem.YardAutopilot holds it
            Assert.True(p.cmd.SetAutopilot(true).ok);
            Assert.True(TutorialContext.ShiftHoldsTheYard(p.s));
            Assert.True(TutorialContext.AutopilotHeldByTheShift(p.s));
            Assert.Equal(hold, AssignAdviceOf(p));
            DeliveryUnloaded(p);
            Assert.True(string.IsNullOrEmpty(p.s.trucks[TUTORIAL_OUTBOUND_TRUCK]?.assignedDock), "held: the order's truck has no door yet");
            Assert.Equal(hold, AssignAdviceOf(p));
            // from the loading step it runs (the Settings line is the usual one) and docks the order's truck: not the hold's advice
            p.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            Assert.Null(p.s.tutorial.handoverAt);
            Assert.False(TutorialContext.ShiftHoldsTheYard(p.s));
            Assert.False(TutorialContext.AutopilotHeldByTheShift(p.s));
            Assert.Null(TutorialContext.AutopilotHint(p.s));
            Assert.NotEqual(hold, AssignAdviceOf(p));
            Assert.Contains(AssignAdviceOf(p), new[] { SHIFT_WAITED, usual.advice, usual.adviceHave });
            Assert.True(p.Run(Min(60), () => !string.IsNullOrEmpty(p.s.trucks[TUTORIAL_OUTBOUND_TRUCK]?.assignedDock)), "the autopilot docked the order's truck, as ShiftHoldsTheYard said it would");
            Assert.Null(p.s.tutorial.handoverAt);
            Assert.NotEqual(hold, AssignAdviceOf(p));
            // switched off again before a hand-over: the shift keeps it off (the line it had at the start), so the hold's advice
            Assert.True(p.cmd.SetAutopilot(false).ok);
            Assert.Equal(HINT_HELD_OFF, TutorialContext.AutopilotHint(p.s));
            Assert.True(TutorialContext.AutopilotHeldByTheShift(p.s));
            Assert.Equal(hold, AssignAdviceOf(p));
            // the shift over: never the hold's
            Assert.True(p.cmd.SkipTutorial().ok);
            Assert.False(TutorialContext.AutopilotHeldByTheShift(p.s));
            Assert.NotEqual(hold, AssignAdviceOf(p));
            // handed over: never the hold's, the toggle on or off (the shift's own trucks' line, HandedOverAssignAdvice)
            var h = Create(tutorial: true, start: start);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            Assert.True(h.Run(Min(ProgressionSystem.TUTORIAL_WAIT_YARD) + 2, () => h.s.tutorial.handoverAt != null), "handed over");
            Assert.False(TutorialContext.AutopilotHeldByTheShift(h.s));
            Assert.NotEqual(hold, AssignAdviceOf(h));
            Assert.True(h.cmd.SetAutopilot(false).ok);
            Assert.False(TutorialContext.AutopilotHeldByTheShift(h.s));
            Assert.NotEqual(hold, AssignAdviceOf(h));
        }

        [Theory(DisplayName = "{0}: the yard autopilot, switched on during the guided shift, docks the express order's truck exactly from the step TutorialContext.ShiftHoldsTheYard stops holding it (the test DockSystem.YardAutopilot makes)")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void ShiftHoldsTheYardIsTheAutopilotsOwnTest(string start)
        {
            var p = Create(tutorial: true, start: start);
            Assert.True(p.cmd.SetAutopilot(true).ok);
            DeliveryUnloaded(p);
            // held: an hour on, still no door for the order's truck, though the autopilot is on
            Assert.True(TutorialContext.ShiftHoldsTheYard(p.s));
            p.Run(Min(20), () => false);
            if (p.s.tutorial.handoverAt == null && p.s.tutorial.step < TUTORIAL_STEP.load)
                Assert.True(string.IsNullOrEmpty(p.s.trucks[TUTORIAL_OUTBOUND_TRUCK]?.assignedDock), "held while ShiftHoldsTheYard");
            // the loading step: not held, and the autopilot docks it
            p.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            Assert.False(TutorialContext.ShiftHoldsTheYard(p.s));
            Assert.True(p.Run(Min(60), () => !string.IsNullOrEmpty(p.s.trucks[TUTORIAL_OUTBOUND_TRUCK]?.assignedDock)), "docked once not held");
        }

        /// <summary>The delivery standing at the gate, checked in, with no door: where Move to staging takes it from.</summary>
        static bool DeliveryAtRestAtTheGate(GameState s)
        {
            var t = s.trucks[TUTORIAL_TRUCK];
            return t != null && TruckSystem.TruckAtRest(t) == TruckSystem.AtGate;
        }

        /// <summary>
        /// On to the dock step, the delivery moved to staging by the player as it waits at the gate: the order marks it as the
        /// player's (Truck.manual) and gives it no door, so the shift still keeps it for them (Truck.tutorial).
        /// </summary>
        static void DeliveryStagedByThePlayer(SimHarness h)
        {
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            h.cmd.TutorialAdvance(TUTORIAL_STEP.dock);
            Assert.True(h.Run(180, () => DeliveryAtRestAtTheGate(h.s)), "the delivery waits at the gate");
            var r = h.cmd.MoveTruckToStaging(TUTORIAL_TRUCK);
            Assert.True(r.ok, r.message);
            var t = h.s.trucks[TUTORIAL_TRUCK];
            Assert.True(t.manual && t.tutorial && string.IsNullOrEmpty(t.assignedDock));
            Assert.True(ProgressionSystem.KeptForThePlayer(h.s, t));
        }

        [Theory(DisplayName = "{0}: a delivery the player moved to staging and left there, docked by the yard autopilot an hour into the step after a hand-over, moved the shift on by itself though the move marked it as theirs (Truck.manual): the HUD tells it by what it saw as the delivery got its door, at a tick a frame and at eight; one the player docks from staging is theirs")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void AStagedDeliveryTheAutopilotDocksMovedTheShiftOnByItself(string start)
        {
            foreach (int frame in new[] { 1, 8 })
            {
                var g = Create(tutorial: true, start: start);
                DeliveryStagedByThePlayer(g);
                // the HUD reads the game once a frame (Hud.UpdateTutorial): a tick a frame at 1x, eight at 8x and 30 frames a second
                bool? seen = null;
                Assert.True(g.Run(Min(2 * 60), () =>
                {
                    if (g.s.tick % frame == 0) TutorialContext.WatchTheDelivery(g.s, ref seen);
                    return g.s.tutorial.step == TUTORIAL_STEP.unload;
                }), "the autopilot docked the delivery");
                Assert.NotNull(g.s.tutorial.handoverAt);
                var t = g.s.trucks[TUTORIAL_TRUCK];
                Assert.True(t.manual, "still marked by the player's move to staging");
                Assert.True(seen == true, $"seen {seen} at {frame} ticks a frame");
                // the mark alone (nothing seen: a career loaded at the unload) reads it as the player's, as 2.2.0 did
                Assert.False(TutorialContext.MovedOnByTheAutopilot(g.s));
                Assert.True(TutorialContext.MovedOnByTheAutopilot(g.s, seen));
                bool moved = false;
                Assert.True(TutorialContext.StepByAutopilot(g.s, ref moved, seen), "the camera and the cutaway stay as the player has them");
                // nothing changes the answer from the unload on
                TutorialContext.WatchTheDelivery(g.s, ref seen);
                Assert.True(seen == true);
            }
            // a player back within the hour who docks the staged delivery after the hand-over: their own order, which the camera follows
            var b = Create(tutorial: true, start: start);
            DeliveryStagedByThePlayer(b);
            bool? mine = null;
            b.Run(Min(45), () =>
            {
                TutorialContext.WatchTheDelivery(b.s, ref mine);
                return false;
            });
            Assert.NotNull(b.s.tutorial.handoverAt);
            Assert.True(mine == false, "kept for the player: the autopilot leaves it");
            Assert.True(b.cmd.AssignDock(TUTORIAL_TRUCK, b.s.docks["N1"] != null ? "N1" : "D2").ok);
            Assert.True(b.Run(2, () =>
            {
                TutorialContext.WatchTheDelivery(b.s, ref mine);
                return b.s.tutorial.step == TUTORIAL_STEP.unload;
            }));
            Assert.True(mine == false);
            Assert.False(TutorialContext.MovedOnByTheAutopilot(b.s, mine));
            Assert.False(TutorialContext.MovedOnByTheAutopilot(b.s));
        }

        [Theory(DisplayName = "{0}: a delivery the player never touched is told by the player's mark (none): no guess while it waits for a door, and the autopilot's docking an hour on is read as the autopilot's")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void AnUnmarkedDeliveryIsToldByTheMark(string start)
        {
            var h = Create(tutorial: true, start: start);
            DeliveryAtTheGate(h);
            bool? seen = null;
            bool guessed = false;
            Assert.True(h.Run(Min(2 * 60), () =>
            {
                var t = h.s.trucks[TUTORIAL_TRUCK];
                TutorialContext.WatchTheDelivery(h.s, ref seen);
                if (t != null && string.IsNullOrEmpty(t.assignedDock) && seen != null) guessed = true;
                return h.s.tutorial.step == TUTORIAL_STEP.unload;
            }), "the autopilot docked the delivery");
            Assert.False(guessed, "no guess for a delivery the player never touched: a dock order of theirs is told by its mark");
            Assert.False(h.s.trucks[TUTORIAL_TRUCK].manual);
            Assert.True(seen == true, "given its door with the shift's mark still on: the autopilot's");
            Assert.True(TutorialContext.MovedOnByTheAutopilot(h.s, seen));
            Assert.True(TutorialContext.MovedOnByTheAutopilot(h.s));
        }

        [Fact(DisplayName = "the guided shift's cards to read are the welcome, the four tab steps and growing, so Pause while reading stops the clock for them; the yard's steps, where the world must run, are not")]
        public void TheGuidedShiftsCardsToRead()
        {
            var reading = new[] { TUTORIAL_STEP.welcome, TUTORIAL_STEP.stock, TUTORIAL_STEP.staff, TUTORIAL_STEP.upgrades, TUTORIAL_STEP.contracts, TUTORIAL_STEP.grow };
            for (int step = TUTORIAL_STEP.welcome; step <= TUTORIAL_STEP.grow; step++)
                Assert.True(TutorialCopy.ReadingStep(step) == (Array.IndexOf(reading, step) >= 0), $"step {step}");
            // every step that sends the player to a tab is one to read: the tab, Next, Not now and buying all work with the clock stopped
            var v = TutorialContext.Of(Create(tutorial: true, start: "unit").s);
            for (int step = TUTORIAL_STEP.welcome; step <= TUTORIAL_STEP.grow; step++)
                if (TutorialCopy.Step(step, v.Copy("C", "I")).tab != null) Assert.True(TutorialCopy.ReadingStep(step), $"tab step {step}");
            // over a shift: the welcome is, the delivery's arrival is not, the crew card is, and nothing once it is skipped
            var h = Create(tutorial: true, start: "unit");
            Assert.True(TutorialContext.ReadingCard(h.s), "the welcome");
            h.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            Assert.False(TutorialContext.ReadingCard(h.s), "the delivery to find in the yard");
            h.cmd.TutorialAdvance(TUTORIAL_STEP.staff);
            Assert.True(TutorialContext.ReadingCard(h.s), "the crew card");
            Assert.True(h.cmd.SkipTutorial().ok);
            Assert.False(TutorialContext.ReadingCard(h.s), "no card once the shift is over");
            Assert.False(TutorialContext.ReadingCard(Create(start: "unit").s), "a quick start has no guided shift");
        }

        [Fact(DisplayName = "the guided shift's wait for the player is game time: a career stopped on a card to read never hands the yard over however long it stands, and once it runs again the half hour goes on from where it was, with no catching up")]
        public void TheShiftsWaitStopsWithTheClock()
        {
            var n = new Network(new[] { InitialState.CreateInitialState(new NewGameOptions { tutorial = true, seed = SEED, unit = true }) });
            GameState S() => n.Active.state;
            Assert.True(TutorialContext.ReadingCard(S()), "the welcome card is one to read");
            // 20 game minutes on the welcome card at 1x, a tenth of a second a frame
            n.speed = 1;
            double start = S().time;
            while (S().time < start + Min(20)) n.Advance(0.1);
            Assert.Null(S().tutorial.handoverAt);
            // stopped (the HUD's speed 0) for twenty real minutes, far past the half hour at 1x
            double stoppedAt = S().time;
            n.speed = 0;
            for (int i = 0; i < 12000; i++) Assert.Equal(0, n.Advance(0.1));
            Assert.Equal(stoppedAt, S().time);
            Assert.Null(S().tutorial.handoverAt);
            // running again: one frame's ticks, not the stop's backlog
            n.speed = 1;
            Assert.True(n.Advance(0.1) <= 3, "no ticks owed for the stop");
            double step = S().tutorial.stepAt ?? -1;
            while (S().tutorial.handoverAt == null && S().time < start + Min(60)) n.Advance(0.1);
            double handover = S().tutorial.handoverAt ?? -1;
            Assert.True(handover >= step + Min(ProgressionSystem.TUTORIAL_WAIT_YARD) && handover <= step + Min(ProgressionSystem.TUTORIAL_WAIT_YARD) + 1.01, $"handed over {Js.S(Format.GameMinutes(handover - step))} game min into the welcome");
        }
    }
}
