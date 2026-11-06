using System;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Tutorial;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The guided first shift's card (the original LeftStack's TutorialCard), top left over the notices: the step's topic
    /// and number, its title and text (TutorialCopy, word for word), how it works, the unload and load progress, a dot
    /// per step, and its buttons: Start the mission, Open the tab a step looks at, Next (or Not now), Show me for the
    /// steps in the yard, Finish the mission, and Skip. The yard steps move on by themselves as the simulation sees them
    /// done; the tab steps move on from here.
    /// </summary>
    public sealed partial class Hud
    {
        VisualElement leftStack, tutorialCard;
        string tutorialSig = "";
        int tutorialStepSeen = -1;

        static readonly Color TutorialEdge = Palette.Hex("#2554e8");

        /// <summary>A column top left for what needs the player now: the tutorial card, then the notices.</summary>
        void BuildLeftStack(VisualElement root)
        {
            leftStack = new VisualElement { name = "Left stack", pickingMode = PickingMode.Ignore };
            leftStack.style.position = Position.Absolute;
            leftStack.style.left = 12;
            leftStack.style.top = 104;
            leftStack.style.width = 380;
            tutorialCard = new VisualElement();
            tutorialCard.style.backgroundColor = Panel;
            tutorialCard.style.borderLeftWidth = 4;
            tutorialCard.style.borderLeftColor = TutorialEdge;
            Round(tutorialCard, 8);
            Pad(tutorialCard, 12, 14);
            tutorialCard.style.marginBottom = 8;
            tutorialCard.style.display = DisplayStyle.None;
            leftStack.Add(tutorialCard);
            // the notices go on below it
            toasts.RemoveFromHierarchy();
            toasts.style.position = Position.Relative;
            toasts.style.left = StyleKeyword.Auto;
            toasts.style.top = StyleKeyword.Auto;
            leftStack.Add(toasts);
            root.Add(leftStack);
        }

        void UpdateTutorial(GameState s)
        {
            if (tutorialCard == null) return;
            var tut = s.tutorial;
            if (tut == null || !tut.active || runner.InTitle)
            {
                if (tutorialCard.style.display != DisplayStyle.None) tutorialCard.style.display = DisplayStyle.None;
                tutorialSig = "";
                return;
            }
            int step = Math.Min(tut.step, TUTORIAL_STEP.grow);
            var truck = s.trucks[TUTORIAL_TRUCK];
            // the delivery is found (it, its shipment or one of its pallets selected) or already has a dock: on to the dock step
            if (step == TUTORIAL_STEP.arrival && truck != null && (!string.IsNullOrEmpty(truck.assignedDock) || IsTutorialDelivery(s, truck, selected)))
            {
                runner.Commands.TutorialAdvance(TUTORIAL_STEP.dock);
                step = Math.Min(s.tutorial.step, TUTORIAL_STEP.grow);
            }
            // each new step brings the camera (and the trucks list) to what it is about
            if (step != tutorialStepSeen)
            {
                tutorialStepSeen = step;
                if (step == TUTORIAL_STEP.arrival)
                {
                    fleetTab = "trucks";
                    FocusOn(new EntityRef(EntityKind.truck, TUTORIAL_TRUCK));
                }
                else if (step == TUTORIAL_STEP.unload) FocusOn(new EntityRef(EntityKind.dock, truck?.assignedDock ?? "D2"));
                else if (step == TUTORIAL_STEP.load) FocusOn(new EntityRef(EntityKind.truck, TUTORIAL_OUTBOUND_TRUCK));
            }
            var sh = truck != null && !string.IsNullOrEmpty(truck.shipmentId) ? s.shipments[truck.shipmentId] : null;
            var outT = s.trucks[TUTORIAL_OUTBOUND_TRUCK];
            var osh = outT != null && !string.IsNullOrEmpty(outT.shipmentId) ? s.shipments[outT.shipmentId] : null;
            int unloaded = sh?.picked ?? 0, stored = sh?.loaded ?? 0, total = sh?.totalPallets ?? 0;
            int outLoaded = osh?.loaded ?? 0, outTotal = osh?.totalPallets ?? 0;
            string outDockNow = outT?.assignedDock;
            string outDock = (osh?.plannedDock ?? "D1").Substring(1);
            string fittedDock = null;
            foreach (var d in s.docks.ValuesInPlace) if (d.conveyor == DockConveyor.fitted) { fittedDock = d.id; break; }
            string inDock = Describe.DoorName(s, fittedDock ?? "D2");
            bool outLeaving = outT?.status == TruckStatus.leaving && osh?.status != ShipmentStatus.cancelled;
            string outTo = outT?.destination ?? osh?.destination ?? "";
            string dock1Truck = s.docks["D1"]?.truckId;
            string dock = truck?.assignedDock;
            bool vans = s.building != null && s.building.size == 1;
            bool conveyor = s.docks["D2"]?.conveyor == DockConveyor.fitted;
            var copy = TutorialCopy.Step(step, new StepContext { outDock = outDock, inDock = inDock, outTo = outTo, vans = vans, conveyor = conveyor, roofKey = "C", opsKey = "I" });
            // a tab step explains the tab once it is the open view
            bool tabOpen = copy.tab != null && selected == null && tab != null && tab.Value.ToString() == copy.tab.Value.ToString();
            // the card is rebuilt only when what it shows changes
            string sig = $"{step}|{unloaded}|{stored}|{total}|{outLoaded}|{outTotal}|{outDockNow}|{outLeaving}|{dock1Truck}|{dock}|{tabOpen}|{outTo}|{inDock}|{ProfileStore.Profile?.name}";
            if (tutorialCard.style.display != DisplayStyle.Flex) tutorialCard.style.display = DisplayStyle.Flex;
            if (sig == tutorialSig) return;
            tutorialSig = sig;
            tutorialCard.Clear();
            // once the truck has a dock the step moves on within a second: Dock 1 may be its own by then
            string body = step == TUTORIAL_STEP.dock && dock1Truck != null && dock == null
                ? TutorialCopy.Dock1BusyBody(dock1Truck, conveyor)
                : step == TUTORIAL_STEP.load && outLeaving
                    ? TutorialCopy.LeavingBody(outTo, outLoaded >= outTotal)
                    : copy.body;
            bool showPoints = copy.points != null && (copy.tab == null || tabOpen);
            var head = Ui.Row(6);
            head.style.alignItems = Align.Center;
            var eyebrow = Ui.T($"{copy.topic.ToUpperInvariant()} · STEP {step + 1} OF {TUTORIAL_STEPS}", 10, Palette.Hex("#8fb1ff"), true, false);
            Ui.Grow(eyebrow);
            head.Add(eyebrow);
            var close = Ui.Btn("×", Skip, false, true, "Skip tutorial");
            head.Add(close);
            tutorialCard.Add(head);
            // the welcome greets the player by their first name (HudProfile)
            var title = Ui.T(WelcomeTitle(step, copy.title), 16, Ink, true);
            title.style.marginTop = 4;
            tutorialCard.Add(title);
            var text = Ui.T(copy.tab != null && tabOpen ? $"This is the {TutorialCopy.TAB_NAME[copy.tab.Value]} tab." : body, 13, Muted);
            text.style.marginTop = 4;
            tutorialCard.Add(text);
            if (showPoints)
                foreach (var p in copy.points)
                {
                    var line = Ui.T($"•  {p}", 12, Ink);
                    line.style.marginTop = 4;
                    tutorialCard.Add(line);
                }
            if (step == TUTORIAL_STEP.unload) Meter($"Unloaded {unloaded}/{total} · stored {stored}/{total}", stored / (float)Math.Max(1, total));
            if (step == TUTORIAL_STEP.load && (outDockNow != null || outLeaving))
                Meter($"Loaded {outLoaded}/{outTotal} {(outDockNow != null ? $"at Dock {outDockNow.Substring(1)}" : $"· leaving for {outTo}")}", outLoaded / (float)Math.Max(1, outTotal));
            // a dot per step: done, this one, to come
            var dots = Ui.Row(4);
            dots.style.marginTop = 10;
            for (int i = 0; i < TUTORIAL_STEPS; i++)
            {
                var dot = new VisualElement();
                dot.style.width = i == step ? 16 : 6;
                dot.style.height = 6;
                Round(dot, 3);
                dot.style.backgroundColor = i < step ? Palette.Hex("#5d84f6") : i == step ? Palette.Hex("#2f6bff") : new Color(1, 1, 1, 0.18f);
                dots.Add(dot);
            }
            tutorialCard.Add(dots);
            var actions = Ui.Row(6);
            actions.style.marginTop = 10;
            bool yard = step >= TUTORIAL_STEP.arrival && step <= TUTORIAL_STEP.load && step != TUTORIAL_STEP.stock;
            if (step == TUTORIAL_STEP.welcome)
            {
                actions.Add(Ui.Btn("Start the mission", () => Advance(TUTORIAL_STEP.arrival), true));
                actions.Add(Ui.Btn("Skip tutorial", Skip));
            }
            else if (copy.tab != null && !tabOpen)
            {
                var t = copy.tab.Value;
                actions.Add(Ui.Btn($"Open {TutorialCopy.TAB_NAME[t]}", () => OpenTab((HudTab)Enum.Parse(typeof(HudTab), t.ToString())), true));
                actions.Add(Ui.Btn("Skip", Skip));
            }
            else if (copy.tab != null)
            {
                if (step == TUTORIAL_STEP.upgrades) actions.Add(Ui.Btn("Not now", () => Advance(TUTORIAL_STEP.contracts)));
                else actions.Add(Ui.Btn("Next", () => Advance(step + 1), true));
            }
            else if (step == TUTORIAL_STEP.grow) actions.Add(Ui.Btn("Finish the mission", Finish, true));
            else if (yard)
            {
                actions.Add(Ui.Btn("Show me", () => ShowMe(step, dock)));
                actions.Add(Ui.Btn("Skip", Skip));
            }
            tutorialCard.Add(actions);

            void Meter(string label, float share)
            {
                var m = new VisualElement();
                m.style.marginTop = 8;
                m.Add(Ui.T(label, 12, Ink, false, false));
                var bar = Ui.Bar(share, Tone.info);
                bar.style.marginTop = 4;
                m.Add(bar);
                tutorialCard.Add(m);
            }
        }

        /// <summary>The selection is the guided shift's delivery: the truck, its shipment, or one of its pallets.</summary>
        static bool IsTutorialDelivery(GameState s, Truck truck, EntityRef sel)
        {
            if (sel == null) return false;
            if (sel.kind == EntityKind.truck) return sel.id == truck.id;
            if (sel.kind == EntityKind.shipment) return !string.IsNullOrEmpty(truck.shipmentId) && sel.id == truck.shipmentId;
            if (sel.kind == EntityKind.pallet)
            {
                var p = s.pallets[sel.id];
                return p != null && ((p.loc is PalletOnTruck pt && pt.truckId == truck.id) || (!string.IsNullOrEmpty(truck.shipmentId) && p.shipmentId == truck.shipmentId));
            }
            return false;
        }

        void Advance(int to)
        {
            runner.Commands.TutorialAdvance(to);
            tutorialSig = "";
        }

        /// <summary>The mission ends where it last pointed: show the whole site, where the work now comes in.</summary>
        void Finish()
        {
            var r = runner.Commands.TutorialAdvance(TUTORIAL_STEP.done);
            if (r == null || !r.ok) return;
            var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
            if (rig != null)
            {
                rig.target = new Vector3(-20, 0, 18);
                rig.distance = 85;
            }
        }

        /// <summary>The card goes once the tutorial ends, so the command's answer is a notice.</summary>
        void Skip()
        {
            var r = runner.Commands.SkipTutorial();
            if (r != null && !string.IsNullOrEmpty(r.message)) Toast(r.message, "", r.ok ? NotificationSeverity.info : NotificationSeverity.warning);
            tutorialSig = "";
        }

        /// <summary>Show me: the camera to what the step is about (the delivery, the door it unloads at, the order's truck).</summary>
        void ShowMe(int step, string dock)
        {
            var s = runner.Net.Active.state;
            if (step == TUTORIAL_STEP.arrival) FocusOn(new EntityRef(EntityKind.truck, TUTORIAL_TRUCK));
            else if (step == TUTORIAL_STEP.dock) Select(new EntityRef(EntityKind.truck, TUTORIAL_TRUCK));
            else if (step == TUTORIAL_STEP.unload) FocusOn(new EntityRef(EntityKind.dock, dock ?? "D2"));
            else if (step == TUTORIAL_STEP.load) Select(new EntityRef(EntityKind.truck, TUTORIAL_OUTBOUND_TRUCK));
        }

        void FocusOn(EntityRef e)
        {
            var s = runner.Net.Active.state;
            var p = Describe.EntityWorldPos(s, GetLayout(s), e);
            if (p != null) Camera.main?.GetComponent<CameraRig>()?.Focus(p.Value.x, p.Value.z);
        }
    }
}
