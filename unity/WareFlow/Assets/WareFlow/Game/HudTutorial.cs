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
        /// <summary>The left column's frame: as tall as its cards, at most down to the window's foot, then it scrolls.</summary>
        ScrollView leftScroll;
        VisualElement hudRoot;
        string tutorialSig = "";
        int tutorialStepSeen = -1;
        /// <summary>
        /// The step on the card came from the yard autopilot, not the player (TutorialContext.StepByAutopilot, read as the
        /// step changes): its camera move and the unload's cutaway are left out.
        /// </summary>
        bool tutorialStepByAutopilot;
        /// <summary>
        /// The player has just moved the card on (Advance: Start the mission, Next), so the steps the shift passes at once
        /// from there are theirs too (TutorialContext.StepByAutopilot, which clears it).
        /// </summary>
        bool tutorialMovedByPlayer;
        /// <summary>
        /// Who gave the guided shift's delivery its door, as the card read the game each frame before the unload
        /// (TutorialContext.WatchTheDelivery): the yard autopilot (true), the player (false), or not seen (null: a career
        /// loaded with the delivery at its door already, told by the player's mark as before). Starts over with each career
        /// (ResetForCareer); never saved.
        /// </summary>
        bool? tutorialDockedByAutopilot;

        /// <summary>
        /// Who gives the guided shift's delivery its door, read now (TutorialContext.WatchTheDelivery): every frame, and at
        /// once after an order the HUD runs, so the player's own dock order is read as theirs even when the next tick moves
        /// the shift on to its unload before the next frame.
        /// </summary>
        void WatchTutorialDelivery()
        {
            var s = runner?.Net?.Active?.state;
            if (s != null) TutorialContext.WatchTheDelivery(s, ref tutorialDockedByAutopilot);
        }

        /// <summary>The room the left column leaves under itself at the window's foot.</summary>
        const float LeftStackFoot = 12;

        /// <summary>
        /// A column top left for what needs the player now: the decision cards, a milestone, the guided shift's card, the
        /// first order, the day report, then the notices. At 150 % interface size or in a short window they can be taller
        /// than the room under the chrome: the column then stops at the window's foot and scrolls (the wheel over a card,
        /// or its thin bar), so every card's buttons can still be reached. Where it has no card, clicks go through to the
        /// world as before.
        /// </summary>
        void BuildLeftStack(VisualElement root)
        {
            hudRoot = root;
            // LeftStack.module.css .stack: 330 px wide, 14 px under the chrome, 10 px between the cards
            leftScroll = new ScrollView(ScrollViewMode.Vertical) { name = "Left column", pickingMode = PickingMode.Ignore };
            leftScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            leftScroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
            leftScroll.style.position = Position.Absolute;
            leftScroll.style.left = 12;
            leftScroll.style.top = 104;
            // the cards' 330, and room beside them for the thin bar when it shows
            leftScroll.style.width = 330 + 10;
            StyleOv.ThinScroller(leftScroll);
            // (the frame itself is never hit: only the cards and the bar are)
            leftScroll.contentViewport.pickingMode = PickingMode.Ignore;
            leftScroll.contentContainer.pickingMode = PickingMode.Ignore;
            // (nor the box that holds the viewport and the bar, which fills the frame: the gaps between the cards, under
            // the last and beside them go through to the world)
            var holder = leftScroll.Q(className: ScrollView.contentAndVerticalScrollUssClassName);
            if (holder != null) holder.pickingMode = PickingMode.Ignore;
            leftStack = new VisualElement { name = "Left stack", pickingMode = PickingMode.Ignore };
            leftStack.style.width = 330;
            leftStack.style.flexShrink = 0;
            // .card.tutorial: the white card with a light blue line all round (its faint blue wash is left flat white)
            tutorialCard = StyleOv.Card();
            Theme.Border(tutorialCard, Theme.Blue200);
            tutorialCard.style.display = DisplayStyle.None;
            leftStack.Add(tutorialCard);
            // the notices go on below it
            toasts.RemoveFromHierarchy();
            toasts.style.position = Position.Relative;
            toasts.style.left = StyleKeyword.Auto;
            toasts.style.top = StyleKeyword.Auto;
            toasts.style.width = StyleKeyword.Auto;
            leftStack.Add(toasts);
            leftScroll.Add(leftStack);
            root.Add(leftScroll);
            // under the line of counts below the tabs, not over it, however tall the chrome above it is; and no further
            // down than the window's foot, as the window or the interface size changes
            status?.RegisterCallback<GeometryChangedEvent>(_ => OvPlaceLeftStack());
            root.RegisterCallback<GeometryChangedEvent>(_ => OvPlaceLeftStack());
        }

        /// <summary>The left column starts 10 px under the line of counts (itself under the tabs) and ends at most 12 px above the window's foot.</summary>
        void OvPlaceLeftStack()
        {
            if (leftScroll == null || status == null) return;
            var r = status.layout;
            if (float.IsNaN(r.yMax) || r.yMax <= 0) return;
            float top = Mathf.Round(r.yMax + 10);
            if (Mathf.Abs(leftScroll.resolvedStyle.top - top) > 0.5f) leftScroll.style.top = top;
            float H = hudRoot != null ? hudRoot.layout.height : float.NaN;
            if (float.IsNaN(H) || H <= 0) return;
            float most = Mathf.Max(120, Mathf.Floor(H - top - LeftStackFoot));
            if (Mathf.Abs(leftStackMost - most) < 0.5f) return;
            leftStackMost = most;
            leftScroll.style.maxHeight = most;
        }

        /// <summary>The left column's height limit as last set (-1 before the first).</summary>
        float leftStackMost = -1;

        void UpdateTutorial(GameState s)
        {
            if (tutorialCard == null) return;
            // who gives the delivery its door, read every frame until the shift is on the unload, so the step the yard
            // autopilot brings is told from the player's though the player moved the delivery to staging (Truck.manual set):
            // TutorialContext.WatchTheDelivery, read as the step changes below
            WatchTutorialDelivery();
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
            // what the card shows, read off the game (TutorialContext): the progress, the doors, the kind of site and the
            // door the delivery unloads at (Inbound door 1 at a hub, Dock 2 in the classic building)
            var v = TutorialContext.Of(s);
            // each new step brings the camera (and the trucks list) to what it is about; not one the yard autopilot moved the
            // shift on to after a hand-over (it docked the delivery, as the card saw it get its door: TutorialContext
            // .StepByAutopilot) with no move of the player's on the card: the camera stays where the player has it, and the
            // unload forces no cutaway (UpdatePanel). Show me still goes there.
            if (step != tutorialStepSeen)
            {
                tutorialStepSeen = step;
                tutorialStepByAutopilot = TutorialContext.StepByAutopilot(s, ref tutorialMovedByPlayer, tutorialDockedByAutopilot);
                if (!tutorialStepByAutopilot)
                {
                    if (step == TUTORIAL_STEP.arrival)
                    {
                        fleetTab = "trucks";
                        FocusOn(new EntityRef(EntityKind.truck, TUTORIAL_TRUCK));
                    }
                    else if (step == TUTORIAL_STEP.unload) FocusOn(new EntityRef(EntityKind.dock, v.inDoorId ?? "D2"));
                    else if (step == TUTORIAL_STEP.load) FocusOn(new EntityRef(EntityKind.truck, TUTORIAL_OUTBOUND_TRUCK));
                }
            }
            int unloaded = v.unloaded, stored = v.stored, total = v.total;
            int outLoaded = v.outLoaded, outTotal = v.outTotal;
            string outDockNow = v.outDockNow;
            bool outLeaving = v.outLeaving;
            string outTo = v.outTo;
            string dock = v.dock;
            // the roof's, the Operations view's, Needs attention's and the day report's keys as the player has bound them
            // (Settings → Controls), and the pause and speed keys, which stay where they are (Keybinds.PAUSE_CAP, SPEED_CAPS)
            // (the report's key only when it opens the report, "" for none: another shortcut may have it first)
            string roofKey = Keybinds.Cap("roof"), opsKey = Keybinds.Cap("operations"), nextKey = Keybinds.Cap("nextIssue"), reportKey = Keybinds.CapIfFires("lastReport") ?? "";
            var copy = TutorialCopy.Step(step, v.Copy(roofKey, opsKey, nextKey, reportKey, Keybinds.PAUSE_CAP, Keybinds.SPEED_CAPS));
            // a tab step explains the tab once it is the open view
            bool tabOpen = copy.tab != null && selected == null && tab != null && tab.Value.ToString() == copy.tab.Value.ToString();
            // the card is rebuilt only when what it shows changes
            string sig = $"{step}|{unloaded}|{stored}|{total}|{outLoaded}|{outTotal}|{outDockNow}|{outLeaving}|{v.dock1Truck}|{dock}|{tabOpen}|{outTo}|{v.inDock}|{v.inDoorId}|{ProfileStore.Profile?.name}|{roofKey}{opsKey}{nextKey}{reportKey}";
            if (tutorialCard.style.display != DisplayStyle.Flex) tutorialCard.style.display = DisplayStyle.Flex;
            if (sig == tutorialSig) return;
            tutorialSig = sig;
            tutorialCard.Clear();
            // once the truck has a dock the step moves on within a second: Dock 1 may be its own by then
            string body = TutorialContext.Body(v, copy);
            bool showPoints = copy.points != null && (copy.tab == null || tabOpen);
            // LeftStack.module.css .cardHead: the badge (a graduation cap on blue 100), the eyebrow, the close
            var head = Ui.Row(8);
            head.style.alignItems = Align.Center;
            var eyebrow = StyleOv.Eyebrow($"{copy.topic} · step {step + 1} of {TUTORIAL_STEPS}", Theme.FsXs, Theme.Ink500);
            var close = StyleOv.IconBtn(StyleOv.Glyph.x, Skip, "Skip tutorial");
            Ui.Kids(head, StyleOv.Badge(StyleOv.Glyph.graduationCap, Theme.Blue100, Theme.Blue600, 24, 15, 7), eyebrow, close);
            tutorialCard.Add(head);
            // the welcome greets the player by their first name (HudProfile); .title extra bold at the sub-heading size
            var title = StyleOv.T(WelcomeTitle(step, copy.title), Theme.FsSub, Theme.Ink900, 800);
            title.style.marginTop = 9;
            title.style.marginBottom = 3;
            tutorialCard.Add(title);
            // .body: the meta size in mid ink
            var text = StyleOv.T(copy.tab != null && tabOpen ? $"This is the {TutorialCopy.TAB_NAME[copy.tab.Value]} tab." : body, Theme.FsMeta, Theme.Ink600);
            tutorialCard.Add(text);
            if (showPoints)
            {
                // .points: a list in ink 700, its markers in blue 500
                var list = new VisualElement();
                list.style.marginTop = 2;
                foreach (var p in copy.points)
                {
                    var line = Ui.Row(0, false);
                    line.style.marginTop = 4;
                    var mark = StyleOv.T("•", Theme.FsMeta, Theme.Blue500, 400, false);
                    mark.style.width = 16;
                    mark.style.flexShrink = 0;
                    mark.style.unityTextAlign = TextAnchor.UpperCenter;
                    line.Add(mark);
                    line.Add(Ui.Grow(StyleOv.T(p, Theme.FsMeta, Theme.Ink700)));
                    list.Add(line);
                }
                tutorialCard.Add(list);
            }
            if (step == TUTORIAL_STEP.unload) Meter($"Unloaded {unloaded}/{total} · stored {stored}/{total}", stored / (float)Math.Max(1, total));
            if (step == TUTORIAL_STEP.load && (outDockNow != null || outLeaving))
                Meter($"Loaded {outLoaded}/{outTotal} {(outDockNow != null ? $"at Dock {outDockNow.Substring(1)}" : $"· leaving for {outTo}")}", outLoaded / (float)Math.Max(1, outTotal));
            // a dot per step: done, this one, to come (.dots: 18 by 4, 5 apart; ink 150, blue 300 done, blue 600 now)
            var dots = Ui.Row(5);
            dots.style.marginTop = 11;
            for (int i = 0; i < TUTORIAL_STEPS; i++)
            {
                var dot = new VisualElement();
                dot.style.width = 18;
                dot.style.height = 4;
                Round(dot, 2);
                dot.style.backgroundColor = i < step ? Theme.Blue300 : i == step ? Theme.Blue600 : Theme.Ink150;
                Ui.Kids(dots, dot);
            }
            tutorialCard.Add(dots);
            // .actions: small buttons 6 px apart: the step's own in blue, Skip and Not now as ghosts, Show me as a secondary
            var actions = Ui.Row(6);
            actions.style.marginTop = 11;
            bool yard = step >= TUTORIAL_STEP.arrival && step <= TUTORIAL_STEP.load && step != TUTORIAL_STEP.stock;
            if (step == TUTORIAL_STEP.welcome)
            {
                Ui.Kids(actions, StyleOv.Btn("Start the mission", () => Advance(TUTORIAL_STEP.arrival), StyleOv.Kind.primary));
                Ui.Kids(actions, StyleOv.Btn("Skip tutorial", Skip, StyleOv.Kind.ghost));
            }
            else if (copy.tab != null && !tabOpen)
            {
                var t = copy.tab.Value;
                Ui.Kids(actions, StyleOv.Btn($"Open {TutorialCopy.TAB_NAME[t]}", () => OpenTab((HudTab)Enum.Parse(typeof(HudTab), t.ToString())), StyleOv.Kind.primary));
                Ui.Kids(actions, StyleOv.Btn("Skip", Skip, StyleOv.Kind.ghost));
            }
            else if (copy.tab != null)
            {
                if (step == TUTORIAL_STEP.upgrades) Ui.Kids(actions, StyleOv.Btn("Not now", () => Advance(TUTORIAL_STEP.contracts), StyleOv.Kind.ghost));
                else Ui.Kids(actions, StyleOv.Btn("Next", () => Advance(step + 1), StyleOv.Kind.primary));
            }
            else if (step == TUTORIAL_STEP.grow) Ui.Kids(actions, StyleOv.Btn("Finish the mission", Finish, StyleOv.Kind.primary));
            else if (yard)
            {
                Ui.Kids(actions, StyleOv.Btn("Show me", () => ShowMe(step, v.inDoorId), StyleOv.Kind.secondary));
                Ui.Kids(actions, StyleOv.Btn("Skip", Skip, StyleOv.Kind.ghost));
            }
            tutorialCard.Add(actions);

            // .meter: semibold blue 700 at the caption size over a small progress bar
            void Meter(string label, float share)
            {
                var m = new VisualElement();
                m.style.marginTop = 9;
                m.Add(StyleOv.T(label, Theme.FsCaption, Theme.Blue700, 600, false));
                var bar = Ui.Bar(share, Tone.info, -1, 4);
                bar.style.marginTop = 5;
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
            var tut = runner.Net.Active.state.tutorial;
            int before = tut?.step ?? -1;
            runner.Commands.TutorialAdvance(to);
            // the player's own move: the step it brings, and any the shift passes at once from it, move the camera as before
            tutorialMovedByPlayer = tut != null && tut.step != before;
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

        /// <summary>Show me: the camera to what the step is about (the delivery, the door it unloads at, the order's truck); `dock` is the delivery's door, the one it has or should have.</summary>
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
