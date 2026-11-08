using System;
using System.Collections.Generic;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Tutorial;

namespace WareFlow.Sim.UiModel
{
    /// <summary>
    /// What the guided first shift's card reads off the game as it stands (the original LeftStack's tutorial values): the
    /// step, the delivery's and the order's progress and doors, the kind of site, and the door the delivery unloads at.
    /// Made by <see cref="TutorialContext.Of"/>.
    /// </summary>
    public sealed class FirstShift
    {
        public int step;
        /// <summary>The delivery's cages or pallets off the truck, stored, and its whole load.</summary>
        public int unloaded, stored, total;
        /// <summary>The express order's pallets aboard, and its whole load.</summary>
        public int outLoaded, outTotal;
        /// <summary>The door the order's truck has now (null until it has one).</summary>
        public string outDockNow;
        /// <summary>The number of the door the order is staged at ("3").</summary>
        public string outDock;
        /// <summary>The inbound door by name: at a hub the delivery's (<see cref="inDoorName"/>), elsewhere the site's first conveyor door, or Dock 2.</summary>
        public string inDock;
        public bool outLeaving;
        public string outTo;
        /// <summary>The truck at Dock 1, if there is one.</summary>
        public string dock1Truck;
        /// <summary>The door the delivery has (null until it has one).</summary>
        public string dock;
        /// <summary>The small unit, which takes vans only.</summary>
        public bool vans;
        /// <summary>A parcel hub (every new career since the hub came), not the classic building.</summary>
        public bool hub;
        /// <summary>The delivery's inbound door has a conveyor.</summary>
        public bool conveyor;
        /// <summary>
        /// The door the delivery unloads at: the one it has, or else the one AssignDock takes it at first (Inbound door 1 at
        /// a new career's hub, Dock 2 in the classic building while Dock 1 is loading).
        /// </summary>
        public string inDoorId;
        /// <summary>That door's name as the game shows it ("Inbound door 1", "Dock 2").</summary>
        public string inDoorName;

        /// <summary>The copy's context for this shift, with the player's keys for the roof and the Operations view.</summary>
        public StepContext Copy(string roofKey, string opsKey) =>
            new StepContext { outDock = outDock, inDock = inDock, outTo = outTo, vans = vans, conveyor = conveyor, hub = hub, roofKey = roofKey, opsKey = opsKey };
    }

    /// <summary>
    /// The guided first shift's card and truck note as the game stands: what the card shows (<see cref="Of"/>), the text
    /// it shows for a step (<see cref="Body"/>) and the truck panel's note (<see cref="TruckNote"/>), each naming the
    /// door the game takes the delivery at. Reads the state only.
    /// </summary>
    public static class TutorialContext
    {
        public static FirstShift Of(GameState s)
        {
            int step = Math.Min(s.tutorial?.step ?? 0, TUTORIAL_STEP.grow);
            var truck = s.trucks[TUTORIAL_TRUCK];
            var sh = truck != null && !string.IsNullOrEmpty(truck.shipmentId) ? s.shipments[truck.shipmentId] : null;
            var outT = s.trucks[TUTORIAL_OUTBOUND_TRUCK];
            var osh = outT != null && !string.IsNullOrEmpty(outT.shipmentId) ? s.shipments[outT.shipmentId] : null;
            string fittedDock = null;
            foreach (var d in s.docks.ValuesInPlace)
                if (d.conveyor == DockConveyor.fitted)
                {
                    fittedDock = d.id;
                    break;
                }
            bool hub = Warehouse.IsHub(s);
            var door = InboundDoor(s, truck);
            string doorName = door != null ? Describe.DoorName(s, door.id) : null;
            return new FirstShift
            {
                step = step,
                unloaded = sh?.picked ?? 0,
                stored = sh?.loaded ?? 0,
                total = sh?.totalPallets ?? 0,
                outLoaded = osh?.loaded ?? 0,
                outTotal = osh?.totalPallets ?? 0,
                outDockNow = outT?.assignedDock,
                outDock = (osh?.plannedDock ?? "D1").Substring(1),
                inDock = hub && doorName != null ? doorName : Describe.DoorName(s, fittedDock ?? "D2"),
                outLeaving = outT?.status == TruckStatus.leaving && osh?.status != ShipmentStatus.cancelled,
                outTo = outT?.destination ?? osh?.destination ?? "",
                dock1Truck = s.docks["D1"]?.truckId,
                dock = truck?.assignedDock,
                vans = s.building != null && s.building.size == 1,
                hub = hub,
                conveyor = door?.conveyor == DockConveyor.fitted,
                inDoorId = door?.id,
                inDoorName = doorName,
            };
        }

        /// <summary>
        /// The door the delivery unloads at: the one it has, or else the first AssignDock would take it at, a conveyor door
        /// before a forklift door, one for deliveries (or any truck) before an outbound one, a free one before a busy one,
        /// then by number. With none that takes it now (its door offline, the truck gone or on its way), the door it would
        /// use: a hub's first inbound door, the first conveyor door, or Dock 2.
        /// </summary>
        public static Dock InboundDoor(GameState s, Truck t)
        {
            if (t != null && !string.IsNullOrEmpty(t.assignedDock) && s.docks[t.assignedDock] != null) return s.docks[t.assignedDock];
            var docks = s.docks.Values;
            docks.StableSort((a, b) => a.number - b.number);
            Dock best = null;
            int bestRank = int.MaxValue;
            foreach (var d in docks)
            {
                if (t == null || GameCommands.DockRefusal(s, t, d) != null) continue;
                int rank = (d.conveyor == DockConveyor.fitted ? 0 : 4) + (d.mode != DockMode.outbound ? 0 : 2) + (string.IsNullOrEmpty(d.truckId) && d.queue.Count == 0 ? 0 : 1);
                if (rank < bestRank)
                {
                    best = d;
                    bestRank = rank;
                }
            }
            return best ?? docks.FindFirst(d => d.side == DockSide.north) ?? docks.FindFirst(d => d.conveyor == DockConveyor.fitted) ?? s.docks["D2"] ?? docks.At(0);
        }

        /// <summary>
        /// The step's text as the card shows it: the copy's, but while the delivery has no door the door to give it (at a
        /// hub its inbound door; in the classic building Dock 2 while Dock 1 is loading), and once the order is leaving, where to.
        /// </summary>
        public static string Body(FirstShift v, StepCopy copy)
        {
            if (v.step == TUTORIAL_STEP.dock && v.dock == null)
            {
                if (v.hub) return TutorialCopy.HubDockBody(v.inDoorName ?? v.inDock, v.dock1Truck);
                if (v.dock1Truck != null) return TutorialCopy.Dock1BusyBody(v.dock1Truck, v.conveyor);
            }
            if (v.step == TUTORIAL_STEP.load && v.outLeaving) return TutorialCopy.LeavingBody(v.outTo, v.outLoaded >= v.outTotal);
            return copy.body;
        }

        /// <summary>The truck panel's note on the delivery while it waits for a door, naming the same door as the card.</summary>
        public static string TruckNote(FirstShift v) => TutorialCopy.TruckPanelNote(v.hub, v.inDoorName ?? v.inDock, v.dock1Truck);

        /// <summary>
        /// The shift's own trucks it keeps for the player (ProgressionSystem.KeptForThePlayer) that still wait for a door
        /// (ProgressionSystem.WaitsForADoor: not one loaded and pulling out), delivery first.
        /// </summary>
        public static List<string> KeptWaitingForADoor(GameState s)
        {
            var kept = new List<string>();
            foreach (var id in new[] { TUTORIAL_TRUCK, TUTORIAL_OUTBOUND_TRUCK })
            {
                var t = s.trucks[id];
                if (t != null && ProgressionSystem.WaitsForADoor(t) && ProgressionSystem.KeptForThePlayer(s, t)) kept.Add(id);
            }
            return kept;
        }

        /// <summary>
        /// The Settings line for the yard autopilot while the guided shift runs, beside its toggle, or null when it works as
        /// it always does (no shift running; or on, and not held, with none of the shift's own trucks kept for the player and
        /// waiting for a door). The shift keeps the autopilot off until it ends or a step has waited TUTORIAL_WAIT_YARD for
        /// the player (ProgressionSystem.HandOverTheYard), and turns it on then whatever the toggle says. The player may
        /// switch it either way meanwhile: switched on before a hand-over it is held until the loading step
        /// (DockSystem.YardAutopilot); switched off after one, it docks nobody until the shift ends and turns it on again
        /// (ProgressionSystem.EndTutorialEarly, FinishTutorial). On after a hand-over it docks the clients' trucks, while the
        /// shift keeps its own two for the player, each until it has a door, and only until a step has waited
        /// TUTORIAL_WAIT_OWN (ProgressionSystem.OwnTrucksFree), when the autopilot docks them too. Both waits are game
        /// minutes, as the clock shows them.
        /// </summary>
        public static string AutopilotHint(GameState s)
        {
            var tut = s.tutorial;
            if (tut == null || !tut.active) return null;
            string yardWait = Js.S(ProgressionSystem.TUTORIAL_WAIT_YARD);
            if (!s.settings.autopilot)
                return tut.handoverAt == null
                    ? $"Turns on when the tutorial ends, or once a step has waited {yardWait} minutes for you."
                    : "Off: you give every truck its door, your clients’ trucks too. It turns on again when the tutorial ends.";
            if (tut.handoverAt == null)
                return tut.step < TUTORIAL_STEP.load
                    ? $"On, but held by the guided shift so you can dock its trucks yourself: it starts at the loading step, once a step has waited {yardWait} minutes for you, or when the tutorial ends."
                    : null;
            var kept = KeptWaitingForADoor(s);
            if (kept.Count == 0) return null;
            string them = kept.Count == 1 ? "it" : "them";
            return $"Docks your clients’ trucks now. The guided shift keeps {string.Join(" and ", kept)} for you to give {them} a door; if a step waits {Js.S(ProgressionSystem.TUTORIAL_WAIT_OWN)} minutes for you, the autopilot docks {them} too.";
        }

        /// <summary>
        /// The guided shift is on its unload step because the yard autopilot docked the delivery, not the player: once the
        /// shift has handed the yard over, the autopilot docks the shift's own trucks after a step has waited
        /// TUTORIAL_WAIT_OWN (ProgressionSystem.OwnTrucksFree), and the shift moves on as when the player docks it. Only the
        /// player's orders mark a truck as theirs (Truck.manual: AssignDock sets it, the autopilot never does), so a delivery
        /// at its door without the mark was docked by the autopilot. The HUD then leaves the camera, and the cutaway, as the
        /// player has them (the unload is the one step the shift moves on to by itself that brings the camera).
        /// </summary>
        public static bool MovedOnByTheAutopilot(GameState s)
        {
            var tut = s.tutorial;
            if (tut == null || !tut.active || tut.handoverAt == null || tut.step != TUTORIAL_STEP.unload) return false;
            var t = s.trucks[TUTORIAL_TRUCK];
            return t != null && !string.IsNullOrEmpty(t.assignedDock) && !t.manual;
        }

        /// <summary>
        /// As the card's step changes (Hud.UpdateTutorial): the yard autopilot moved the shift on to it
        /// (MovedOnByTheAutopilot), so the HUD leaves the camera and the cutaway as the player has them. Not when the change
        /// follows the player's own move of the card, `playerMoved` (Start the mission or Next, Hud.Advance): with the
        /// delivery docked by the autopilot while the welcome card waited, Start the mission takes the card on through the
        /// dock step, done already, to the unload at the next check, with the player there to watch it. `playerMoved` comes
        /// back still set only while the card is on such a step the shift passes at once (the dock step, the delivery at a
        /// door), so a step the autopilot brings later is told as before.
        /// </summary>
        public static bool StepByAutopilot(GameState s, ref bool playerMoved)
        {
            bool byAutopilot = !playerMoved && MovedOnByTheAutopilot(s);
            var t = s.trucks[TUTORIAL_TRUCK];
            playerMoved = playerMoved && s.tutorial?.step == TUTORIAL_STEP.dock && t != null && !string.IsNullOrEmpty(t.assignedDock);
            return byAutopilot;
        }
    }
}
