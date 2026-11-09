using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The right-click orders menu (the original ContextMenu.tsx and actions.ts buildContextMenu), the short note beside
    /// the pointer that says what came of a command (CommandPing), and the pointer's presses on the world: a left click
    /// that did not drag the view picks, a double click focuses the camera close in, a right click opens the menu for what
    /// is under the pointer. The menu lists first the selected unit's orders aimed at the target (a forklift sent to pick
    /// up, store, drive, deliver, unload, load or charge; a truck sent to a dock, a staging bay or away; the yard tractor
    /// sent to a door), then the target's own actions, then Show details and Focus camera, or on open ground Center camera
    /// here and Clear selection. The arrow keys move through it, Enter or Space runs a row, Escape closes it. An order that
    /// cannot be taken back (turning a truck away, dispatching it part-loaded, sending a delivery away unfinished) asks
    /// first: its row turns into Confirm … and the menu stays open for a second click or Enter within four seconds.
    /// </summary>
    public sealed partial class Hud
    {
        sealed class WorldMenuItem
        {
            public string id, label, hint;
            public bool danger, disabled;
            public Action run;
            /// <summary>A two-step order (WorldOrders.Act.confirmKey): what its first press arms, its words while it waits, and its key as the live state has it now.</summary>
            public string confirmKey, confirmLabel, confirmHint;
            public Func<string> confirmNow;
            public bool Sep => id == "sep";
        }

        sealed class WorldMenuModel
        {
            public string title, subtitle;
            public List<WorldMenuItem> items = new List<WorldMenuItem>();
        }

        VisualElement worldMenu;
        ScrollView worldMenuScroll;
        readonly List<VisualElement> worldMenuRows = new List<VisualElement>();
        readonly List<Label> worldMenuLabels = new List<Label>();
        /// <summary>Each row's hint (null for a separator or a row with none): a two-step order's says what its second press does.</summary>
        readonly List<Label> worldMenuHints = new List<Label>();
        /// <summary>The menu's two-step order waiting for its second press (a click or Enter); cleared whenever the menu opens or closes.</summary>
        readonly ConfirmGate menuConfirm = new ConfirmGate();
        List<WorldMenuItem> worldMenuItems;
        int worldMenuActive;
        Vector2 worldMenuAt;
        /// <summary>Where the menu was opened (panel coordinates): its orders' results are shown there.</summary>
        Vector2 worldMenuPoint;
        /// <summary>
        /// The selection and the page the menu was opened over. Its rows give orders to that selection, so once either
        /// changes, by whatever route (Tab, a key, a panel link, the guided shift), the menu closes (WatchWorldMenu).
        /// </summary>
        EntityRef worldMenuSel;
        HudTab? worldMenuTab;
        Label hudPingLabel;
        float hudPingUntil;
        Vector2? worldLeftAt, worldRightAt;
        float worldClickAt = -10;
        Vector2 worldClickPos;

        // ContextMenu.module.css: the row under the keys or the pointer on blue 50 with its label in blue 700; danger in red 700
        static Color MenuActiveBg => Theme.Blue50;
        static Color MenuActiveInk => Theme.Blue700;
        static Color MenuDanger => Theme.Red700;
        static readonly Color OvMenuRowIdle = new Color(0, 0, 0, 0);
        /// <summary>
        /// The most characters of a refused order's reason the menu shows: about three lines of caption text at the menu's
        /// widest (320 px). Cut in code rather than clipped by height, so no line is ever shown half cut.
        /// </summary>
        const int MenuReasonChars = 120;

        /// <summary>A refused order's reason as the menu shows it: whole when it fits in about three lines, else cut at a word with an ellipsis.</summary>
        static string MenuReason(string hint)
        {
            if (string.IsNullOrEmpty(hint) || hint.Length <= MenuReasonChars) return hint;
            int cut = hint.LastIndexOf(' ', MenuReasonChars - 1);
            if (cut < MenuReasonChars / 2) cut = MenuReasonChars - 1;
            return hint.Substring(0, cut).TrimEnd(' ', ',', ';', ':', '·') + "…";
        }

        bool WorldMenuOpen => worldMenuItems != null;

        /// <summary>The menu, the ping and the collapsed panel's strip, over the rest of the HUD (under the hover hints).</summary>
        void BuildWorldUi(VisualElement root)
        {
            worldMenu = new VisualElement { name = "Orders menu" };
            worldMenu.style.position = Position.Absolute;
            worldMenu.style.minWidth = 228;
            worldMenu.style.maxWidth = 320;
            // .menu: white, the hairline, the large radius, 5 px round the rows
            worldMenu.style.backgroundColor = Theme.Paper;
            Theme.Border(worldMenu, Theme.Hairline);
            Ui.Round(worldMenu, Theme.RadiusLg);
            Ui.Pad(worldMenu, 5, 5);
            worldMenu.style.display = DisplayStyle.None;
            worldMenu.RegisterCallback<GeometryChangedEvent>(_ => PlaceWorldMenu());
            root.Add(worldMenu);

            // .ping: white text, semibold at the meta size, on ink (done) or red (refused)
            hudPingLabel = StyleOv.T("", Theme.FsMeta, Theme.Paper, 600);
            hudPingLabel.pickingMode = PickingMode.Ignore;
            hudPingLabel.style.position = Position.Absolute;
            hudPingLabel.style.maxWidth = 320;
            Ui.Pad(hudPingLabel, 6, 10);
            Ui.Round(hudPingLabel, 9);
            hudPingLabel.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-100, LengthUnit.Percent));
            hudPingLabel.style.marginTop = -12;
            hudPingLabel.style.display = DisplayStyle.None;
            root.Add(hudPingLabel);

            BuildPanelStrip(root);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The pointer on the world

        /// <summary>A screen point (pixels from the bottom left) in the HUD's panel coordinates.</summary>
        Vector2 ScreenToHud(Vector2 screen)
        {
            var p = doc.rootVisualElement?.panel;
            return p != null ? RuntimePanelUtils.ScreenToPanel(p, new Vector2(screen.x, Screen.height - screen.y)) : screen;
        }

        /// <summary>What a screen point is over in the world (the whole pick: the thing, or the floor or yard and the point).</summary>
        PickResult PickWorldAt(Vector2 screen)
        {
            var cam = Camera.main;
            if (cam == null || runner?.Net == null) return null;
            if (screen.x < 0 || screen.y < 0 || screen.x > Screen.width || screen.y > Screen.height) return null;
            var sim = runner.Net.Active;
            var view = runner.GetComponent<WorldView>();
            return Picking.PickAt(sim.state, GetLayout(sim.state), cam.ScreenPointToRay(screen), view != null && view.RoofOff, sim.alpha);
        }

        /// <summary>
        /// The pointer's presses this frame: a press anywhere but on the menu closes it, a right click on the world opens
        /// it, and a left click on the world that did not drag the view is reported (true), with whether it was the
        /// second of a double click.
        /// </summary>
        bool WorldClick(out Vector2 pos, out bool twice)
        {
            pos = default;
            twice = false;
            var mouse = Mouse.current;
            if (mouse == null) return false;
            pos = mouse.position.ReadValue();
            bool press = mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame || mouse.middleButton.wasPressedThisFrame;
            if (press && WorldMenuOpen && !worldMenu.worldBound.Contains(ScreenToHud(pos))) CloseWorldMenu();
            if (runner.InTitle)
            {
                worldLeftAt = worldRightAt = null;
                return false;
            }
            bool overHud = press && OverHud(pos);
            // a press on the world takes the keyboard back from the HUD's buttons (Tab cycles the units, Space pauses)
            if (press) hudHasKeys = overHud;
            if (press && !overHud) doc.rootVisualElement?.panel?.focusController?.focusedElement?.Blur();
            if (mouse.leftButton.wasPressedThisFrame) worldLeftAt = overHud ? (Vector2?)null : pos;
            if (mouse.rightButton.wasPressedThisFrame) worldRightAt = overHud ? (Vector2?)null : pos;
            if (mouse.rightButton.wasReleasedThisFrame && worldRightAt != null)
            {
                worldRightAt = null;
                OpenWorldMenu(pos);
            }
            if (!mouse.leftButton.wasReleasedThisFrame || worldLeftAt == null) return false;
            var from = worldLeftAt.Value;
            worldLeftAt = null;
            var rig = CamRig;
            if ((rig != null && rig.LeftDragging) || (pos - from).magnitude > CameraRig.DRAG_START) return false;
            float now = Time.unscaledTime;
            twice = now - worldClickAt < 0.5f && (pos - worldClickPos).magnitude <= 6;
            worldClickAt = twice ? -10 : now;
            worldClickPos = pos;
            return true;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The menu

        void OpenWorldMenu(Vector2 screen)
        {
            if (runner.InTitle) return;
            var pick = PickWorldAt(screen);
            if (pick == null) return;
            var at = ScreenToHud(screen);
            var m = BuildWorldMenu(pick, at);
            if (m == null)
            {
                CloseWorldMenu();
                return;
            }
            ShowWorldMenu(m, at);
        }

        void CloseWorldMenu()
        {
            worldMenuItems = null;
            worldMenuSel = null;
            // (an order waiting for its second press goes with the menu)
            menuConfirm.Clear();
            if (worldMenu != null) worldMenu.style.display = DisplayStyle.None;
        }

        /// <summary>
        /// Every frame while the menu is open: a selection or a page other than the one it was opened over closes it, so
        /// "Orders for TRK-2481" never stays up (and never gives TRK-2481's orders) once FL-01 is selected. A press
        /// outside it closes it in WorldClick; this catches the routes that are not a press: Tab and the other keys, a
        /// link or button pressed from the keyboard, a notice, the guided shift. A two-step order not pressed again in time
        /// goes back to its own words.
        /// </summary>
        void WatchWorldMenu()
        {
            if (!WorldMenuOpen) return;
            bool sameSel = worldMenuSel == null ? selected == null : WorldSame(worldMenuSel, selected);
            if (!sameSel || tab != worldMenuTab)
            {
                CloseWorldMenu();
                return;
            }
            // a two-step order not pressed again in time goes back to its own words, and the menu stays open
            if (menuConfirm.Lapsed(Time.unscaledTime))
            {
                menuConfirm.Clear();
                SetWorldMenuActive(worldMenuActive, false);
            }
        }

        void ShowWorldMenu(WorldMenuModel m, Vector2 at)
        {
            worldMenu.Clear();
            worldMenuRows.Clear();
            worldMenuLabels.Clear();
            worldMenuHints.Clear();
            // a menu opens with nothing waiting for its second press
            menuConfirm.Clear();
            // .head: the title bold at the body size, the subtitle at the caption size in mid ink, a line under them
            var head = new VisualElement();
            head.style.paddingTop = 6;
            head.style.paddingBottom = 7;
            head.style.paddingLeft = 9;
            head.style.paddingRight = 9;
            head.style.marginBottom = 3;
            head.style.borderBottomWidth = 1;
            head.style.borderBottomColor = Theme.Ink100;
            head.Add(StyleOv.T(m.title, Theme.FsBody, Theme.Ink900, 700));
            if (!string.IsNullOrEmpty(m.subtitle))
            {
                var sub = StyleOv.T(m.subtitle, Theme.FsCaption, Theme.Ink500);
                sub.style.marginTop = 1;
                head.Add(sub);
            }
            worldMenu.Add(head);
            worldMenuScroll = new ScrollView(ScrollViewMode.Vertical);
            worldMenuScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            worldMenuScroll.style.flexGrow = 0;
            worldMenuScroll.style.flexShrink = 1;
            StyleOv.ThinScroller(worldMenuScroll);
            for (int i = 0; i < m.items.Count; i++)
            {
                var it = m.items[i];
                if (it.Sep)
                {
                    var line = new VisualElement { pickingMode = PickingMode.Ignore };
                    line.style.height = 1;
                    line.style.marginTop = line.style.marginBottom = 4;
                    line.style.marginLeft = line.style.marginRight = 6;
                    line.style.backgroundColor = Theme.Ink100;
                    worldMenuScroll.Add(line);
                    worldMenuRows.Add(line);
                    worldMenuLabels.Add(null);
                    worldMenuHints.Add(null);
                    continue;
                }
                // .item: 7 px by 9, radius 8; .label semibold at the body size; .hint one line at the caption size
                var row = new VisualElement();
                Ui.Pad(row, 7, 9);
                Ui.Round(row, 8);
                var label = StyleOv.T(it.label, Theme.FsBody, it.danger ? MenuDanger : Theme.Ink900, 600);
                label.pickingMode = PickingMode.Ignore;
                row.Add(label);
                Label hintLabel = null;
                if (!string.IsNullOrEmpty(it.hint))
                {
                    // an order that is off says why in its hint ("Dock 1 loads orders: deliveries come in at the inbound
                    // doors"): that reason wraps, up to about three lines, so it can be read (a longer one is cut at a
                    // word, whole under the pointer); a row that can be run keeps its hint to one line
                    string shown = it.disabled ? MenuReason(it.hint) : it.hint;
                    var hint = StyleOv.T(shown, Theme.FsCaption, Theme.Ink500, 400, it.disabled);
                    hint.pickingMode = PickingMode.Ignore;
                    hint.style.overflow = Overflow.Hidden;
                    hint.style.textOverflow = TextOverflow.Ellipsis;
                    hint.style.marginTop = 1;
                    if (shown != it.hint) row.tooltip = it.hint;
                    row.Add(hint);
                    hintLabel = hint;
                }
                if (it.disabled) row.style.opacity = 0.45f;
                int k = i;
                row.RegisterCallback<PointerEnterEvent>(_ => SetWorldMenuActive(k, false));
                // (the second click of a double-click is dropped: the row is repainted, not rebuilt, so the count holds)
                row.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.clickCount > 1) return;
                    RunWorldMenuItem(k);
                });
                worldMenuScroll.Add(row);
                worldMenuRows.Add(row);
                worldMenuLabels.Add(label);
                worldMenuHints.Add(hintLabel);
            }
            worldMenu.Add(worldMenuScroll);
            worldMenuItems = m.items;
            worldMenuAt = at;
            // what it was opened over: another selection or page closes it (WatchWorldMenu)
            worldMenuSel = selected;
            worldMenuTab = tab;
            var root = doc.rootVisualElement;
            float H = root != null ? root.layout.height : float.NaN;
            if (H > 32) worldMenu.style.maxHeight = H - 16;
            worldMenu.style.left = at.x;
            worldMenu.style.top = at.y;
            // placed once its size is known (PlaceWorldMenu): hidden until then
            worldMenu.style.opacity = 0;
            worldMenu.style.display = DisplayStyle.Flex;
            int first = m.items.FindIndex(x => !x.disabled && !x.Sep);
            SetWorldMenuActive(Math.Max(0, first), false);
        }

        /// <summary>Keep the menu inside the window, once its size is known.</summary>
        void PlaceWorldMenu()
        {
            if (!WorldMenuOpen) return;
            var root = doc.rootVisualElement;
            float W = root.layout.width, H = root.layout.height;
            float w = worldMenu.layout.width, h = worldMenu.layout.height;
            if (float.IsNaN(w) || float.IsNaN(h) || float.IsNaN(W) || float.IsNaN(H)) return;
            float x = Mathf.Max(8, Mathf.Min(worldMenuAt.x, W - w - 8));
            float y = Mathf.Max(8, Mathf.Min(worldMenuAt.y, H - h - 8));
            if (Mathf.Abs(worldMenu.resolvedStyle.left - x) > 0.5f) worldMenu.style.left = x;
            if (Mathf.Abs(worldMenu.resolvedStyle.top - y) > 0.5f) worldMenu.style.top = y;
            worldMenu.style.opacity = 1;
        }

        void SetWorldMenuActive(int i, bool reveal)
        {
            if (worldMenuItems == null) return;
            worldMenuActive = i;
            for (int j = 0; j < worldMenuRows.Count; j++) PaintWorldMenuRow(j);
            // a menu taller than the window scrolls: keep the row the arrow keys land on in view
            if (reveal && i >= 0 && i < worldMenuRows.Count) worldMenuScroll?.ScrollTo(worldMenuRows[i]);
        }

        /// <summary>
        /// One row's face and words: the row under the keys or the pointer on blue 50 with its label in blue 700, danger in
        /// red 700; a two-step order waiting for its second press on red 50 (red 100 in hand) with its Confirm label in red
        /// and its hint saying what the second press does.
        /// </summary>
        void PaintWorldMenuRow(int j)
        {
            var it = worldMenuItems[j];
            if (it.Sep) return;
            bool on = j == worldMenuActive && !it.disabled;
            bool armed = it.confirmKey != null && menuConfirm.Armed(it.confirmKey, Time.unscaledTime);
            worldMenuRows[j].style.backgroundColor = armed ? (on ? Theme.Red100 : Theme.Red50) : on ? MenuActiveBg : OvMenuRowIdle;
            var l = worldMenuLabels[j];
            if (l != null)
            {
                string text = armed ? it.confirmLabel : it.label;
                if (l.text != text) l.text = text;
                // (.active .label outranks .danger .label in the original's CSS: the row in hand reads blue, unless it asks to be confirmed)
                l.style.color = armed ? MenuDanger : on ? MenuActiveInk : it.danger ? MenuDanger : Theme.Ink900;
            }
            var h = worldMenuHints[j];
            if (h != null && !it.disabled)
            {
                string hint = armed ? it.confirmHint : it.hint;
                if (h.text != hint) h.text = hint;
            }
        }

        void MoveWorldMenu(int d)
        {
            var items = worldMenuItems;
            if (items == null || items.Count == 0) return;
            int i = worldMenuActive;
            for (int k = 0; k < items.Count; k++)
            {
                i = (i + d + items.Count) % items.Count;
                if (!items[i].disabled && !items[i].Sep) break;
            }
            SetWorldMenuActive(i, true);
        }

        /// <summary>
        /// Run a row (a click on it, or Enter or Space on the row in hand). A two-step order (turning a truck away, sending
        /// it off short or unfinished: DepartOrders) runs on its second press only: the first turns the row into its
        /// Confirm words and leaves the menu open; a press within ConfirmGate.MIN_SECONDS of that (a double-click's second
        /// click) does nothing, and it lapses after ConfirmGate.LAPSE_SECONDS (WatchWorldMenu).
        /// </summary>
        void RunWorldMenuItem(int i)
        {
            var items = worldMenuItems;
            if (items == null || i < 0 || i >= items.Count) return;
            var it = items[i];
            if (it.disabled || it.Sep) return;
            if (it.confirmKey != null)
            {
                // the rows were built when the menu opened: what the order would do now (a pallet may have come off since)
                string now = it.confirmNow != null ? it.confirmNow() : it.confirmKey;
                if (now != null && now != it.confirmKey)
                {
                    CloseWorldMenu();
                    HudPingAt(worldMenuPoint, "The truck's load changed since the menu opened: right-click it again", false);
                    return;
                }
                // (now == null: nothing left to confirm; the truck simply leaves, or the command says why it cannot)
                if (now != null && !menuConfirm.Press(it.confirmKey, Time.unscaledTime))
                {
                    SetWorldMenuActive(i, true);
                    return;
                }
            }
            CloseWorldMenu();
            it.run?.Invoke();
        }

        /// <summary>The menu's keys while it is open: the arrows move, Enter or Space runs (Escape is the first step of the Escape chain).</summary>
        void WorldMenuKeys(Keyboard kb)
        {
            if (kb.downArrowKey.wasPressedThisFrame) MoveWorldMenu(1);
            else if (kb.upArrowKey.wasPressedThisFrame) MoveWorldMenu(-1);
            else if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame) RunWorldMenuItem(worldMenuActive);
        }

        // -------------------------------------------------------------------------------------------------------------
        // What came of a command

        /// <summary>Run an action and show its result where it was asked for (or as a notice).</summary>
        void PerformOrder(WorldOrders.Act a, Vector2? at)
        {
            if (a.disabled) return;
            var r = a.run();
            if (r == null) return;
            if (r.ok) Sound(SoundId.click);
            // (the guided shift's delivery given its door by this order: the player's, read at once)
            WatchTutorialDelivery();
            if (at != null && !string.IsNullOrEmpty(r.message)) HudPingAt(at.Value, r.message, r.ok);
            else if (!r.ok) Toast(r.message, "", NotificationSeverity.warning);
            panelDirty = true;
        }

        /// <summary>A panel button's command result beside the pointer: the success (or `done`) or the refusal; a notice when there is no pointer.</summary>
        void RunResultPing(CommandResult r, string done)
        {
            string text = r.ok ? done ?? r.message : r.message;
            var mouse = Mouse.current;
            if (mouse != null && !string.IsNullOrEmpty(text)) HudPingAt(ScreenToHud(mouse.position.ReadValue()), text, r.ok);
            else if (!r.ok) Toast(r.message, "", NotificationSeverity.warning);
        }

        /// <summary>A short note just above a point (panel coordinates): dark for done, red for refused.</summary>
        void HudPingAt(Vector2 at, string text, bool ok)
        {
            if (hudPingLabel == null || string.IsNullOrEmpty(text)) return;
            var root = doc.rootVisualElement;
            float W = root != null ? root.layout.width : float.NaN;
            float x = float.IsNaN(W) ? at.x : Mathf.Min(Mathf.Max(12, at.x), W - 12);
            hudPingLabel.text = text;
            hudPingLabel.style.backgroundColor = ok ? Theme.Ink900 : Theme.Red700;
            hudPingLabel.style.left = x;
            hudPingLabel.style.top = at.y;
            hudPingLabel.style.display = DisplayStyle.Flex;
            hudPingLabel.BringToFront();
            // a longer answer (a drive order's terms) stays up long enough to read
            hudPingUntil = Time.unscaledTime + Mathf.Max(ok ? 1.7f : 2.6f, text.Length * 0.04f);
        }

        void UpdateHudPing()
        {
            if (hudPingLabel != null && hudPingLabel.style.display == DisplayStyle.Flex && (Time.unscaledTime >= hudPingUntil || runner.InTitle)) hudPingLabel.style.display = DisplayStyle.None;
        }

        // -------------------------------------------------------------------------------------------------------------
        // What the menu holds (actions.ts buildContextMenu)

        WorldMenuItem ToItem(WorldOrders.Act a) => new WorldMenuItem
        {
            id = a.id, label = a.label, hint = a.hint, danger = a.danger, disabled = a.disabled, run = () => PerformOrder(a, worldMenuPoint),
            confirmKey = a.confirmKey, confirmLabel = a.confirmLabel, confirmHint = a.confirmHint, confirmNow = a.confirmNow,
        };

        WorldMenuModel BuildWorldMenu(PickResult target, Vector2 at)
        {
            var s = runner.Net.Active.state;
            var L = GetLayout(s);
            var cmd = runner.Commands;
            worldMenuPoint = at;
            var sel = selected;
            var rf = target.entity;
            var m = new WorldMenuModel();
            var items = m.items;
            m.title = rf != null ? (rf.kind == EntityKind.slot ? L.slots[rf.id]?.label ?? rf.id : Describe.EntityLabel(s, rf)) : target.surface == "floor" ? "Warehouse floor" : "Yard";
            bool selIsTarget = WorldSame(sel, rf);
            // 1. orders for the selected unit aimed at the target
            if (sel != null && !selIsTarget)
            {
                var cmds = new List<WorldOrders.Act>();
                if (sel.kind == EntityKind.forklift && s.forklifts[sel.id] != null) cmds = WorldOrders.ForkliftOrders(s, L, cmd, s.forklifts[sel.id], target);
                else if (sel.kind == EntityKind.truck && s.trucks[sel.id] != null) cmds = WorldOrders.TruckOrders(s, cmd, s.trucks[sel.id], target);
                else if (sel.kind == EntityKind.tractor && rf?.kind == EntityKind.dock)
                {
                    var a = WorldOrders.SendTractorAction(s, cmd, rf.id, true);
                    if (a != null) cmds.Add(a);
                }
                if (cmds.Count > 0)
                {
                    m.subtitle = $"Orders for {sel.id}";
                    foreach (var a in cmds) items.Add(ToItem(a));
                }
            }
            // 2. the target's own actions
            if (rf != null)
            {
                // minus any that duplicate an order for the selected unit
                bool Dup(WorldOrders.Act a) => sel != null && items.Count > 0 && (a.id == $"pick:{sel.id}" || a.id == $"assign:{sel.id}");
                var own = WorldOrders.OwnActions(s, L, cmd, rf, id => Select(new EntityRef(EntityKind.forklift, id), false)).Filter(a => !Dup(a));
                if (own.Count > 0 && items.Count > 0) items.Add(new WorldMenuItem { id = "sep", label = "", disabled = true });
                foreach (var a in own) items.Add(ToItem(a));
                var show = rf;
                if (!selIsTarget) items.Add(new WorldMenuItem { id = "select", label = "Show details", run = () => Select(show, false) });
                items.Add(new WorldMenuItem { id = "focus", label = "Focus camera", hint = Keybinds.Cap("focus"), run = () => CamRequestFocus(show, false) });
                // with the roof closed a click inside lands on the building: the floor a forklift is sent to is under it
                bool roofOn = rf.kind == EntityKind.warehouse && sel?.kind == EntityKind.forklift && GameSettings.Cutaway == "off";
                if (m.subtitle == null && sel != null && !selIsTarget)
                    m.subtitle = roofOn ? $"Open the roof ({Keybinds.Cap("roof")}) to give {sel.id} orders inside" : $"No orders for {sel.id} here";
            }
            else if (items.Count == 0)
            {
                if (sel?.kind == EntityKind.forklift && target.surface == "ground") m.subtitle = "Forklifts work inside the warehouse";
                else if (sel != null) m.subtitle = $"No orders for {sel.id} here";
                if (target.hasPoint)
                {
                    double x = target.x, z = target.z;
                    items.Add(new WorldMenuItem { id = "center", label = "Center camera here", run = () => CenterCameraAt(x, z) });
                }
                if (sel != null) items.Add(new WorldMenuItem { id = "deselect", label = "Clear selection", hint = "Esc", run = () => Select(null, false) });
            }
            if (items.Count == 0) return null;
            if (rf == null && string.IsNullOrEmpty(m.title)) m.title = "Site";
            return m;
        }
    }

    /// <summary>
    /// The orders and actions offered for things in the world (the original components/hud/actions.ts): each with its
    /// label, hint, enabled rule and command, so the orders menu offers (and the commands validate) them as the original
    /// did. Commands go through the runner's GameCommands, which check them against the live state.
    /// </summary>
    public static class WorldOrders
    {
        public sealed class Act
        {
            public string id, label, hint;
            public bool primary, danger, disabled;
            /// <summary>The command; null for an action that only moves the view or the selection.</summary>
            public Func<CommandResult> run;
            /// <summary>
            /// An order that cannot be taken back (DepartOrders: turning a truck away, sending it off short or unfinished):
            /// what its first press arms, and the row's words while it waits for the second; null for any other.
            /// </summary>
            public string confirmKey, confirmLabel, confirmHint;
            /// <summary>What confirmKey would be now, from the live state (the menu's rows are built once, when it opens); null when nothing needs confirming any more.</summary>
            public Func<string> confirmNow;

            public Act AsPrimary()
            {
                var c = (Act)MemberwiseClone();
                c.primary = true;
                return c;
            }
        }

        public sealed class DockOption
        {
            public string dockId;
            public int number;
            /// <summary>free, busy, offline, assigned, or refused (the command turns this truck down there).</summary>
            public string state;
            public string detail;
            public bool recommended;
            public Act action;
        }

        static string ProductName(string sku)
        {
            try
            {
                return Products.Product(sku).name;
            }
            catch
            {
                return sku;
            }
        }

        /// <summary>JavaScript truthiness of the forklift's charge-after-job (false, true or a charger id).</summary>
        static bool Truthy(object o) => o is bool b ? b : o is string str ? str.Length > 0 : o != null;

        static bool HasStep(Forklift f, string op)
        {
            foreach (var x in f.steps) if (x.op == op) return true;
            return false;
        }

        static bool Fits(Dock d, TruckDirection dir) => d.mode == DockMode.any || (dir == TruckDirection.inbound ? d.mode == DockMode.inbound : d.mode == DockMode.outbound);

        static List<Dock> DocksByNumber(GameState s)
        {
            var docks = s.docks.Values;
            docks.StableSort((a, b) => a.number - b.number);
            return docks;
        }

        // ---------------------------------------------------------------- trucks

        public static bool CanTakeDock(Truck t) => t.spawned && (t.status == TruckStatus.approaching || t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued);

        /// <summary>
        /// One "Assign Dock N" option per dock, with availability and a recommendation. A door the command would refuse
        /// this truck (GameCommands.DockRefusal) is off, its hint the refusal's own words, and never recommended.
        /// </summary>
        public static List<DockOption> DockOptionsForTruck(GameState s, GameCommands cmd, Truck t)
        {
            var sh = s.shipments[t.shipmentId];
            var docks = DocksByNumber(s);
            var free = docks.Filter(d => d.status != DockStatus.offline && string.IsNullOrEmpty(d.truckId) && GameCommands.DockRefusal(s, t, d) == null);
            string staged = t.direction == TruckDirection.outbound ? sh?.plannedDock : null;
            var best = (staged != null ? free.FindFirst(d => d.id == staged) : null) ?? free.FindFirst(d => Fits(d, t.direction)) ?? (free.Count > 0 ? free[0] : null);
            var o = new List<DockOption>();
            foreach (var d in docks)
            {
                string st = "free";
                string detail = d.mode == DockMode.any ? "Free" : $"Free · {d.mode} only";
                if (t.assignedDock == d.id)
                {
                    st = "assigned";
                    detail = Helpers.IsDockedStatus(t) ? "Docked here" : "Assigned";
                }
                else if (d.status == DockStatus.offline)
                {
                    st = "offline";
                    detail = "Offline";
                }
                else if (!string.IsNullOrEmpty(d.truckId))
                {
                    st = "busy";
                    var other = s.trucks[d.truckId];
                    detail = other != null ? $"{other.id} {Describe.TRUCK_STATUS_LABEL[other.status].ToLowerInvariant()}" : "Busy";
                    if (d.queue.Count > 0) detail += $" · {d.queue.Count} queued";
                }
                if (staged == d.id && st != "assigned") detail += " · order staged here";
                // a door the command turns this truck down at says why, in the command's words
                string refusal = st == "free" || st == "busy" ? GameCommands.DockRefusal(s, t, d) : null;
                if (refusal != null)
                {
                    st = "refused";
                    detail = refusal;
                }
                bool queue = st == "busy";
                string truckId = t.id, dockId = d.id;
                var action = new Act
                {
                    id = $"assign:{d.id}",
                    label = queue ? $"Queue for {DockName(d)}" : $"Assign {DockName(d)}",
                    hint = detail,
                    primary = best?.id == d.id,
                    disabled = st == "offline" || st == "assigned" || st == "refused" || !CanTakeDock(t),
                    run = () => cmd.AssignDock(truckId, dockId),
                };
                o.Add(new DockOption { dockId = d.id, number = d.number, state = st, detail = detail, recommended = best?.id == d.id, action = action });
            }
            return o;
        }

        /// <summary>Hold, priority, staging and departure for a truck (the shipment link is the truck panel's).</summary>
        public static List<Act> TruckActions(GameState s, GameCommands cmd, Truck t)
        {
            var o = new List<Act>();
            string rest = TruckSystem.TruckAtRest(t);
            bool docked = Helpers.IsDockedStatus(t);
            bool committed = t.status == TruckStatus.movingToDock || t.status == TruckStatus.docking || docked || rest == TruckSystem.AtApproach;
            bool leaving = t.status == TruckStatus.leaving || t.status == TruckStatus.inTransit || t.status == TruckStatus.completed;
            string id = t.id;
            if (!committed && !leaving && t.spawned)
            {
                bool hold = t.hold;
                o.Add(new Act
                {
                    id = "hold",
                    label = hold ? "Release hold" : "Hold in yard",
                    hint = hold ? "Let the autopilot dock it again" : "Keep it out of the autopilot",
                    run = () => cmd.HoldTruck(id, !hold),
                });
            }
            if (!leaving)
                o.Add(new Act
                {
                    id = "priority",
                    label = t.priority ? "Remove priority" : "Prioritize",
                    hint = t.priority ? "Back to normal order" : "First in line for docks and forklifts",
                    run = () => cmd.PrioritizeTruck(id),
                });
            if (rest == TruckSystem.AtGate || rest == TruckSystem.AtDock)
                o.Add(new Act { id = "staging", label = "Move to staging", hint = "Park in a staging bay", run = () => cmd.MoveTruckToStaging(id) });
            // send it off: what that costs is in the label, and one that cannot be taken back asks first (DepartOrders)
            var depart = DepartOrders.For(s, t);
            if (depart != null)
                o.Add(new Act
                {
                    id = "depart",
                    label = depart.label,
                    hint = depart.hint,
                    danger = depart.danger,
                    confirmKey = depart.confirmKey,
                    confirmLabel = depart.confirmLabel,
                    confirmHint = depart.confirmHint,
                    // the menu's rows are built when it opens: at the second press, the departure as it would be now
                    confirmNow = depart.confirmKey == null ? (Func<string>)null : () =>
                    {
                        var now = s.trucks[id];
                        return now != null ? DepartOrders.For(s, now)?.confirmKey : null;
                    },
                    run = () => cmd.DepartTruck(id),
                });
            return o;
        }

        // ---------------------------------------------------------------- forklifts

        /// <summary>Why a forklift cannot take an order now (in service, broken down, battery flat), or null.</summary>
        public static string ForkliftReady(GameState s, Forklift f)
        {
            if (f.brokenUntil > s.time) return Maintenance.InService(s, f) ? "in service" : "broken down";
            if (f.battery <= FORKLIFT.criticalBattery) return "battery flat";
            return null;
        }

        public static List<Act> ForkliftActions(GameState s, GameCommands cmd, Forklift f)
        {
            var o = new List<Act>();
            string id = f.id;
            bool charging = !string.IsNullOrEmpty(f.chargerId) && HasStep(f, "charge");
            if (!charging)
            {
                bool manned = StaffSystem.Crewed(s, f);
                o.Add(new Act
                {
                    id = "charge",
                    label = "Charge now",
                    hint = !manned ? "No operator aboard" : !string.IsNullOrEmpty(f.carried) ? "Will charge after it sets down this pallet" : $"{Js.S(JsMath.Round(f.battery))}% battery",
                    disabled = f.brokenUntil > s.time || !manned,
                    run = () => cmd.ForkliftCharge(id),
                });
            }
            if (f.manual || charging || Truthy(f.chargeAfterJob) || HasStep(f, "hold"))
                o.Add(new Act
                {
                    id = "resume",
                    label = "Resume automatic work",
                    hint = "Let dispatch assign jobs again",
                    disabled = !string.IsNullOrEmpty(f.carried),
                    run = () => cmd.ForkliftResume(id),
                });
            // preventive service (systems/maintenance): now if it is free, or booked for tonight at the lower rate
            if (!Maintenance.InService(s, f))
            {
                if (f.serviceAt != null)
                    o.Add(new Act { id = "service-cancel", label = "Call off its service", hint = $"Booked from {Format.ClockString(f.serviceAt.Value)}", run = () => cmd.ForkliftCancelService(id) });
                else
                {
                    string block = Maintenance.ServiceBlock(s, f);
                    o.Add(new Act { id = "service-now", label = $"Service now · ${Js.S(SERVICE.feeNow)}", hint = block ?? $"Off the floor for {Js.S(SERVICE.minutes)} min", disabled = block != null, run = () => cmd.ForkliftService(id, false) });
                    o.Add(new Act { id = "service-night", label = $"Service tonight · ${Js.S(SERVICE.feeNight)}", hint = $"From {Format.ClockString(Maintenance.NextNight(s))}, once it is free", run = () => cmd.ForkliftService(id, true) });
                }
            }
            return o;
        }

        /// <summary>Forklifts that could take a manual pick-up of this pallet: idle ones first, nearest first, one with nobody aboard last.</summary>
        public static List<(Forklift f, double dist, string note)> ForkliftsForPallet(GameState s, SiteLayout L, Pallet p)
        {
            var wp = Helpers.PalletWorldPos(s, L, p);
            var list = new List<(Forklift f, double dist, string note)>();
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                if (ForkliftReady(s, f) != null || !string.IsNullOrEmpty(f.carried)) continue;
                double dist = MathUtil.Hypot(f.x - wp.x, f.z - wp.z);
                // a parked forklift with no operator has no task either, so it would otherwise read "idle" and lead the list
                string note = !StaffSystem.Crewed(s, f) ? "no operator" : !string.IsNullOrEmpty(f.taskId) ? "busy" : !string.IsNullOrEmpty(f.chargerId) ? "charging" : "idle";
                list.Add((f, dist, note));
            }
            int Rank(string note) => note == "idle" ? 0 : note == "no operator" ? 2 : 1;
            list.StableSort((a, b) => Rank(a.note) - Rank(b.note) != 0 ? Rank(a.note) - Rank(b.note) : a.dist - b.dist);
            return list;
        }

        public static List<Act> PalletPickActions(GameState s, SiteLayout L, GameCommands cmd, Pallet p, Action<string> selectForklift)
        {
            var o = new List<Act>();
            if (p.loc is PalletOnForklift || p.loc is PalletWithStaff || p.loc is PalletOnConveyor) return o;
            // a recount already paid for is not lost: the pick-up puts the records right (once a forklift is counting it, it is left to finish)
            var task = !string.IsNullOrEmpty(p.taskId) ? s.tasks[p.taskId] : null;
            bool recount = task?.type == TaskType.recount && task.status != TaskStatus.active;
            var fit = ForkliftsForPallet(s, L, p);
            for (int i = 0; i < fit.Count && i < 3; i++)
            {
                var (f, dist, note) = fit[i];
                string fid = f.id, pid = p.id;
                o.Add(new Act
                {
                    id = $"pick:{f.id}",
                    label = $"Pick up with {f.id}",
                    hint = note == "no operator" ? "No operator aboard" : $"{note} · {Js.S(JsMath.Round(dist))} m away{(recount ? " · does the booked recount" : "")}",
                    disabled = note == "no operator",
                    run = () =>
                    {
                        var r = cmd.ForkliftPickUp(fid, pid);
                        if (r.ok) selectForklift?.Invoke(fid);
                        return r;
                    },
                });
            }
            return o;
        }

        /// <summary>Repack a damaged pallet, recount one whose records disagree (past the credit line, or once a recount is booked, the row says why).</summary>
        public static List<Act> PalletFixActions(GameState s, SiteLayout L, GameCommands cmd, Pallet p)
        {
            var o = new List<Act>();
            string pid = p.id;
            // on the forks too, and aboard a truck still at its dock (the claim booked at loading is withdrawn)
            var truck = p.loc is PalletOnTruck pt ? s.trucks[pt.truckId] : null;
            if (p.damaged && (!(p.loc is PalletOnTruck) || (truck != null && Helpers.IsDockedStatus(truck))))
            {
                string broke = Blockers.CreditBlocker(Helpers.CreditLeft(s), EventSystem.RepackCost(s));
                o.Add(new Act
                {
                    id = "repack",
                    label = $"Repack · {Format.FmtMoney(EventSystem.RepackCost(s))}",
                    hint = broke ?? "Good as new: no claim when it ships",
                    primary = true,
                    disabled = broke != null,
                    run = () => cmd.RepackPallet(pid),
                });
            }
            if (p.recordedUnits != p.units && !(p.loc is PalletOnTruck))
            {
                var task = !string.IsNullOrEmpty(p.taskId) ? s.tasks[p.taskId] : null;
                bool booked = task?.type == TaskType.recount;
                string broke = booked ? null : Blockers.CreditBlocker(Helpers.CreditLeft(s), EventSystem.RecountCost(s));
                // standing in the racks a forklift counts it; picked for an order or on the move, the records are fixed at once
                bool scan = task == null && p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack;
                o.Add(new Act
                {
                    id = "recount",
                    label = $"Recount · {Format.FmtMoney(EventSystem.RecountCost(s))}",
                    hint = booked ? "Booked: a forklift will count it" : broke ?? (scan ? "A forklift checks the slot and fixes the records" : "The records are fixed at once"),
                    primary = true,
                    disabled = booked || broke != null,
                    run = () => cmd.RecountPallet(pid),
                });
            }
            return o;
        }

        // ---------------------------------------------------------------- docks

        /// <summary>Trucks that could be sent to a dock, the longest waiting first.</summary>
        public static List<Truck> WaitingTrucksFor(GameState s)
        {
            var list = s.trucks.Values.Filter(t => CanTakeDock(t) && string.IsNullOrEmpty(t.assignedDock));
            double Since(Truck t) => Format.IsSet(t.waitStartAt) ? t.waitStartAt : t.statusSince;
            list.StableSort((a, b) => Since(a) - Since(b));
            return list;
        }

        public static List<Act> DockActions(GameState s, GameCommands cmd, Dock d)
        {
            var o = new List<Act>();
            string did = d.id;
            if (d.status == DockStatus.offline)
            {
                bool repairing = Helpers.DockRepairing(s, d);
                // past the credit line the command refuses it: the row says why instead of offering it
                string broke = repairing ? null : Blockers.CreditBlocker(Helpers.CreditLeft(s), EventSystem.DockRepairCost(s));
                o.Add(new Act
                {
                    id = "repair",
                    label = $"Repair now · {Format.FmtMoney(EventSystem.DockRepairCost(s))}",
                    hint = repairing ? $"Back {Format.ClockString(d.offlineUntil)}: a repair would not be any sooner" : broke ?? $"Back online in about {Format.FmtDuration(Format.GameMinutes(DOCK_REPAIR.seconds))}",
                    primary = true,
                    disabled = repairing || broke != null,
                    run = () => cmd.RepairDock(did),
                });
            }
            if (string.IsNullOrEmpty(d.truckId) && d.status != DockStatus.offline)
            {
                // only the trucks the command takes here: a conveyor door takes deliveries only, a hub's loading door orders
                // only, and a door being fitted with a conveyor only the truck of the order already staged there
                int n = 0;
                foreach (var t in WaitingTrucksFor(s))
                {
                    if (GameCommands.DockRefusal(s, t, d) != null) continue;
                    if (n++ >= 4) break;
                    string tid = t.id;
                    o.Add(new Act
                    {
                        id = $"assign:{t.id}",
                        label = $"Assign {t.id}",
                        hint = $"{t.direction} · {Describe.TRUCK_STATUS_LABEL[t.status].ToLowerInvariant()}",
                        run = () => cmd.AssignDock(tid, did),
                    });
                }
            }
            o.AddRange(ConveyorActions(s, cmd, d));
            return o;
        }

        /// <summary>Fit a conveyor to the dock (or take it out): the sorting area's conveyors carry its deliveries to the sort lanes.</summary>
        public static List<Act> ConveyorActions(GameState s, GameCommands cmd, Dock d)
        {
            var o = new List<Act>();
            if (!Sites.EffectiveFixtures(s).sortingArea) return o;
            // a parcel hub's doors keep to their wall: the inbound doors have their conveyors, the loading doors never get one
            if (d.side != null) return o;
            string did = d.id;
            if (d.conveyor != null)
            {
                bool fitting = d.conveyor == DockConveyor.fitting;
                o.Add(new Act
                {
                    id = "conveyor:out",
                    label = fitting ? "Stop fitting the conveyor" : "Take the conveyor out",
                    // nothing is refunded either way (the command takes it out as it stands): said before the press, not after
                    hint = fitting ? "Forklifts work this door again; the fitting fee is not refunded" : "Forklifts load and unload at this door again",
                    run = () => cmd.RemoveConveyor(did),
                });
                return o;
            }
            int others = s.docks.CountWhere(x => x != d && x.conveyor == null);
            string broke = Blockers.CreditBlocker(Helpers.CreditLeft(s), Conveyors.CONVEYOR.fitCost);
            o.Add(new Act
            {
                id = "conveyor:fit",
                label = $"Fit a conveyor · {Format.FmtMoney(Conveyors.CONVEYOR.fitCost)}",
                hint = others > 0 ? broke ?? "Deliveries here ride a conveyor to the sorting area; no forklift works the door" : "Keep one dock for the forklifts to load orders at",
                disabled = others == 0 || broke != null,
                run = () => cmd.FitConveyor(did),
            });
            return o;
        }

        // ---------------------------------------------------------------- yard tractor

        /// <summary>"Send YT-1 to Dock N" for one dock (`shortLabel`: "To Dock N", for a panel's buttons).</summary>
        public static Act SendTractorAction(GameState s, GameCommands cmd, string dockId, bool primary = false, bool shortLabel = false)
        {
            var y = s.yard?.tractor;
            var d = s.docks[dockId];
            if (y == null || d == null) return null;
            bool there = !string.IsNullOrEmpty(y.at) && y.at != "bay" && y.dockId == dockId && y.leg == null;
            return new Act
            {
                id = $"tractor:{dockId}",
                label = shortLabel ? $"To {DockName(d)}" : $"Send {y.id} to {DockName(d)}",
                hint = there ? "Already there" : "Wait beside this door",
                primary = primary,
                disabled = there,
                run = () => cmd.SendTractor(dockId),
            };
        }

        /// <summary>Orders for YT-1: back to the bay, or to a dock.</summary>
        public static List<Act> TractorActions(GameState s, GameCommands cmd, bool shortLabel = true)
        {
            var o = new List<Act>();
            var y = s.yard?.tractor;
            if (y == null) return o;
            bool home = y.at == "bay" && y.leg == null;
            o.Add(new Act
            {
                id = "tractorBay",
                label = "Return to bay",
                hint = home ? "Already in its bay" : y.dest == "bay" ? "On its way" : "Park until the next truck",
                disabled = home || y.dest == "bay",
                run = () => cmd.ReturnTractorToBay(),
            });
            foreach (var d in DocksByNumber(s))
            {
                var a = SendTractorAction(s, cmd, d.id, false, shortLabel);
                if (a != null) o.Add(a);
            }
            return o;
        }

        // ---------------------------------------------------------------- orders aimed at a right-clicked target

        /// <summary>Commands for a selected forklift aimed at the right-clicked target.</summary>
        public static List<Act> ForkliftOrders(GameState s, SiteLayout L, GameCommands cmd, Forklift f, PickResult target)
        {
            var o = new List<Act>();
            var rf = target.entity;
            string fid = f.id;
            var carrying = !string.IsNullOrEmpty(f.carried) ? s.pallets[f.carried] : null;
            var task = !string.IsNullOrEmpty(f.taskId) ? s.tasks[f.taskId] : null;
            bool hasJobPallet = carrying != null || (task != null && !string.IsNullOrEmpty(task.palletId) && task.manual);
            bool carried = !string.IsNullOrEmpty(f.carried);
            Act PickUp(Pallet p)
            {
                string pid = p.id;
                return new Act { id = "pickup", label = $"Pick up {p.id}", hint = ProductName(p.sku), primary = true, disabled = carried, run = () => cmd.ForkliftPickUp(fid, pid) };
            }
            if (rf?.kind == EntityKind.pallet)
            {
                var p = s.pallets[rf.id];
                if (p != null && !(p.loc is PalletOnForklift) && !(p.loc is PalletOnConveyor)) o.Add(PickUp(p));
            }
            else if (rf?.kind == EntityKind.slot)
            {
                var st = s.slots[rf.id];
                var def = L.slots[rf.id];
                string sid = rf.id;
                // a slot can name a pallet that is gone (a damaged save): nothing to pick up there
                var p = !string.IsNullOrEmpty(st?.palletId) ? s.pallets[st.palletId] : null;
                if (p != null) o.Add(PickUp(p));
                else if (hasJobPallet) o.Add(new Act { id = "store", label = "Store here", hint = def?.label, primary = true, run = () => cmd.ForkliftStoreAt(fid, sid) });
                else if (def != null)
                {
                    double x = def.x, z = def.z;
                    o.Add(new Act { id = "move", label = "Drive here", hint = def.label, run = () => cmd.ForkliftMoveTo(fid, x, z) });
                }
            }
            else if (rf?.kind == EntityKind.dock)
            {
                var d = s.docks[rf.id];
                // (no forklift works a hub's inbound doors: their deliveries ride the conveyors)
                if (d != null && d.side != DockSide.north)
                {
                    string did = d.id;
                    if (carrying != null) o.Add(new Act { id = "deliver", label = $"Deliver to {DockName(d)}", hint = ProductName(carrying.sku), primary = true, run = () => cmd.ForkliftDeliverToDock(fid, did) });
                    else o.Add(new Act { id = "move", label = $"Drive to {DockName(d)}", run = () => cmd.ForkliftMoveTo(fid, DockX(did), DockWallZ(did) - 2.5) });
                }
            }
            else if (rf?.kind == EntityKind.truck)
            {
                var t = s.trucks[rf.id];
                if (t != null && Helpers.IsDockedStatus(t) && !string.IsNullOrEmpty(t.assignedDock))
                {
                    string last = t.cargo.Count > 0 ? t.cargo[t.cargo.Count - 1] : null;
                    var top = last != null ? s.pallets[last] : null;
                    if (t.direction == TruckDirection.inbound && top != null && !carried)
                    {
                        string pid = top.id;
                        o.Add(new Act { id = "unload", label = $"Unload a pallet from {t.id}", hint = ProductName(top.sku), primary = true, run = () => cmd.ForkliftPickUp(fid, pid) });
                    }
                    if (t.direction == TruckDirection.outbound && carrying != null)
                    {
                        string did = t.assignedDock;
                        o.Add(new Act { id = "load", label = $"Load onto {t.id}", primary = true, run = () => cmd.ForkliftDeliverToDock(fid, did) });
                    }
                }
            }
            else if (rf?.kind == EntityKind.charger)
            {
                string occupant = s.chargers[rf.id]?.forkliftId;
                bool busy = !string.IsNullOrEmpty(occupant) && occupant != f.id;
                string cid = rf.id;
                o.Add(new Act { id = "charge", label = $"Charge at {rf.id}", hint = busy ? $"In use by {occupant}" : null, primary = true, disabled = busy, run = () => cmd.ForkliftCharge(fid, cid) });
            }
            else if (target.surface == "floor" && target.hasPoint)
            {
                double x = target.x, z = target.z;
                o.Add(new Act { id = "move", label = "Drive here", primary = true, run = () => cmd.ForkliftMoveTo(fid, x, z) });
            }
            return o;
        }

        /// <summary>Commands for a selected truck aimed at the right-clicked target.</summary>
        public static List<Act> TruckOrders(GameState s, GameCommands cmd, Truck t, PickResult target)
        {
            var rf = target.entity;
            if (rf?.kind == EntityKind.dock)
            {
                var opt = DockOptionsForTruck(s, cmd, t).FindFirst(x => x.dockId == rf.id);
                return opt != null ? new List<Act> { opt.action.AsPrimary() } : new List<Act>();
            }
            var all = TruckActions(s, cmd, t);
            if (rf?.kind == EntityKind.stall) return all.Filter(a => a.id == "staging").Map(a => a.AsPrimary());
            if (rf?.kind == EntityKind.gate) return all.Filter(a => a.id == "depart").Map(a => a.AsPrimary());
            if (target.surface == "ground" && rf == null) return all.Filter(a => a.id == "staging" || a.id == "depart");
            return new List<Act>();
        }

        /// <summary>Everything that can be done to a thing itself (no selection involved). `selectForklift` is called when a pick-up order goes to a forklift.</summary>
        public static List<Act> OwnActions(GameState s, SiteLayout L, GameCommands cmd, EntityRef rf, Action<string> selectForklift)
        {
            switch (rf.kind)
            {
                case EntityKind.truck:
                {
                    var t = s.trucks[rf.id];
                    var o = new List<Act>();
                    if (t == null) return o;
                    if (CanTakeDock(t))
                        foreach (var opt in DockOptionsForTruck(s, cmd, t))
                            if (!opt.action.disabled) o.Add(opt.action);
                    o.AddRange(TruckActions(s, cmd, t));
                    return o;
                }
                case EntityKind.forklift:
                {
                    var f = s.forklifts[rf.id];
                    return f != null ? ForkliftActions(s, cmd, f) : new List<Act>();
                }
                case EntityKind.dock:
                {
                    var d = s.docks[rf.id];
                    return d != null ? DockActions(s, cmd, d) : new List<Act>();
                }
                case EntityKind.pallet:
                {
                    var p = s.pallets[rf.id];
                    var o = new List<Act>();
                    if (p == null) return o;
                    o.AddRange(PalletFixActions(s, L, cmd, p));
                    o.AddRange(PalletPickActions(s, L, cmd, p, selectForklift));
                    return o;
                }
                case EntityKind.tractor:
                    return TractorActions(s, cmd, false).Filter(a => !a.disabled);
                case EntityKind.charger:
                {
                    var c = s.chargers[rf.id];
                    var o = new List<Act>();
                    if (c == null || !string.IsNullOrEmpty(c.forkliftId)) return o;
                    Forklift low = null;
                    foreach (var f in s.forklifts.ValuesInPlace)
                    {
                        if (!string.IsNullOrEmpty(f.chargerId) || ForkliftReady(s, f) != null || !string.IsNullOrEmpty(f.carried) || !StaffSystem.Crewed(s, f)) continue;
                        if (low == null || f.battery < low.battery) low = f;
                    }
                    if (low != null)
                    {
                        string lid = low.id, cid = rf.id;
                        o.Add(new Act { id = "charge", label = $"Send {low.id} to charge", hint = $"{Js.S(JsMath.Round(low.battery))}% battery", run = () => cmd.ForkliftCharge(lid, cid) });
                    }
                    return o;
                }
                default:
                    return new List<Act>();
            }
        }
    }
}
