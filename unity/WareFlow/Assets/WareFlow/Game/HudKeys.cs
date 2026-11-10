using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The keyboard and the camera's HUD side (the original hooks/useKeyboardShortcuts.ts, config/keys.ts and the camera
    /// requests of actions.ts and WorldRenderer.ts). The lettered shortcuts go by the character typed, so a letter works
    /// wherever the layout puts it, and each can be moved to another key in Settings → Controls (Keybinds, HudControls):
    /// F focuses the selected thing (twice within 0.9 s follows a truck or forklift, again stops), N and Shift+N go to
    /// the next or previous thing that needs attention, M, J, K, T, U and P the Overview, Contracts, Stock, Staff,
    /// Upgrades and Performance tabs, G the goals, B the dock schedule, Y the last day report (each again to close), V closes the
    /// open page or brings it back, R resets the camera, O shows the whole site, I the Operations view (again to go
    /// back), C turns the roof auto → open → closed, L the labels smart → all → off, / the search box, H (and ?) the
    /// controls help, X hides the whole HUD for a screenshot (again to show it); + and − zoom, [ and ] the previous or
    /// next site (by the character too, as the original read them: on QWERTZ the key where US has ] types +, and only
    /// zooms), and ` the debug panel with developer tools on. What a key that goes by where it sits types (pan, rotate,
    /// the speed digits) fires no shortcut (Keybinds.OnPositionalKey). Tab and Shift+Tab cycle through the trucks on
    /// site and the forklifts. With the HUD hidden Escape only shows it again; otherwise it closes the top bar's menus,
    /// then the orders menu, then takes back a truck's departure waiting to be confirmed, then stops following, then
    /// clears the selection, then closes the page. Nothing here runs behind the
    /// title screen or while the player types in a field; touch on the world is read here too (HudControls).
    ///
    /// The panel's bar gets the Focus camera (F) and Follow with camera buttons, Collapse panel (a strip that brings it
    /// back), and a back button that names the page. The camera hears where the HUD's panels are, so what it frames sits
    /// in the middle of the part of the screen they leave free.
    /// </summary>
    public sealed partial class Hud
    {
        EntityRef camFollow;
        float keyLastF = -10;
        string keyLastIssue = "";
        HudTab? pageLastTab;
        HudTab? pageTabSeen;
        bool panelCollapsed;
        bool camInsetsSynced;
        /// <summary>The last press was on the HUD (one of its controls has the keyboard), not on the world.</summary>
        bool hudHasKeys;
        Keyboard textKb;
        readonly List<char> typedChars = new List<char>();
        /// <summary>'[' (-1) or ']' (1) typed, for the top bar's site keys (HudTopBar.BarSiteKeys); 0 when neither.</summary>
        int siteKey;
        CamOps camOps;
        Button panelFocusBtn, panelFollowBtn, panelCollapseBtn, panelStripBtn;
        VisualElement panelStrip;

        /// <summary>Where the Operations view came from, for the second press, and what it found (the roof setting, the site).</summary>
        sealed class CamOps
        {
            public Vector3 at;
            public float zoom, yaw;
            public string roof, key;
        }

        CameraRig CamRig
        {
            get
            {
                var c = Camera.main;
                return c != null ? c.GetComponent<CameraRig>() : null;
            }
        }

        static readonly Dictionary<string, string> ROOF_NEXT = new Dictionary<string, string> { ["auto"] = "on", ["on"] = "off", ["off"] = "auto" };
        static readonly Dictionary<string, string> LABEL_NEXT = new Dictionary<string, string> { ["smart"] = "all", ["all"] = "off", ["off"] = "smart" };

        static bool WorldSame(EntityRef a, EntityRef b) => a != null && b != null && a.kind == b.kind && a.id == b.id;

        static string TabLabelOf(HudTab t) => Array.Find(TABS, x => x.id == t).label;

        /// <summary>Every frame, before the panel: the camera's view of the HUD, follow mode, the Operations view, the keys.</summary>
        void UpdateKeys()
        {
            if (runner?.Net == null) return;
            var s = runner.Net.Active.state;
            var rig = CamRig;
            bool title = runner.InTitle;
            bool typing = TypingInHud();
            // Settings → Controls waiting for a key takes every key, and Settings over the game holds Space and the speed keys
            bool binding = bindListening != null;
            runner.KeysTaken = typing || WorldMenuOpen || binding || settingsOverGame;
            if (title && WorldMenuOpen) CloseWorldMenu();
            UpdateHudPing();
            if (rig != null)
            {
                if (rig.overHud == null) rig.overHud = OverHud;
                rig.inputBlocked = title;
                rig.keysBlocked = typing || binding;
                rig.arrowsBlocked = WorldMenuOpen;
                // a panel coming or going must not slide the world; the first framing and the title screen centre in the free
                // area instead; with the HUD hidden for a screenshot the whole window is free (the world does not slide then either)
                rig.SetInsets(title || hudHide.Hidden ? Vector4.zero : HudInsets(), !title && camInsetsSynced);
                camInsetsSynced = true;
            }
            // follow mode lasts while the rig follows and the selection is what it follows (a drag, a reset or the vehicle leaving end it)
            if (camFollow != null && (rig == null || rig.follow == null || !WorldSame(selected, camFollow))) CamStopFollowing();
            UpdateOperations(s, rig);
            // the page V brings back; a page opening shows the panel again
            if (tab != null) pageLastTab = tab;
            if (tab != pageTabSeen)
            {
                pageTabSeen = tab;
                if (tab != null) panelCollapsed = false;
            }
            // fingers on the world: tap, pan, pinch, twist, long press (HudControls)
            UpdateTouch(rig, title);
            var kb = Keyboard.current;
            HookTyping(kb);
            // the key pressed for a shortcut being moved (Settings → Controls) is that key, and nothing else
            if (BindKeys(kb))
            {
                typedChars.Clear();
                return;
            }
            if (kb == null || title || typing)
            {
                typedChars.Clear();
                return;
            }
            // the HUD hidden for a screenshot: Escape brings it back and does nothing else (the chain below waits for the next
            // press, so a selection or a page is not lost to a press meant for the HUD)
            if (hudHide.Hidden && kb.escapeKey.wasPressedThisFrame)
            {
                ShowHud();
                typedChars.Clear();
                return;
            }
            // F5 saves the career now, and a note says so (the account menu's Save now; the game also saves every 30 s)
            if (kb.f5Key.wasPressedThisFrame) QuickSave();
            // a dialog over the game (the controls help, the game over dialog) takes Escape and keeps the other keys; the
            // help's own key closes it again
            if (OverlayOpen)
            {
                if (kb.escapeKey.wasPressedThisFrame) CloseOverlay();
                else if (HelpOpen)
                    foreach (var ch in typedChars)
                    {
                        if (Keybinds.OnPositionalKey(ch.ToString(), true)) continue;
                        string own = Keybinds.Resolve(char.ToLowerInvariant(ch).ToString(), Keybinds.Current);
                        if (own == "h" || own == "?")
                        {
                            ToggleHelp();
                            break;
                        }
                    }
                typedChars.Clear();
                return;
            }
            // (an Escape the search box took for itself, this frame or the last, is not the chain's)
            if (kb.escapeKey.wasPressedThisFrame)
            {
                if (Time.frameCount - searchEscFrame > 1) EscapeChain();
            }
            else if (WorldMenuOpen) WorldMenuKeys(kb);
            else if (kb.tabKey.wasPressedThisFrame && !hudHasKeys)
            {
                CycleUnits(kb.shiftKey.isPressed ? -1 : 1);
                // the press was the world's: the HUD's own Tab navigation must not keep a button focused from it
                doc.rootVisualElement?.panel?.focusController?.focusedElement?.Blur();
            }
            // Ctrl or Alt combinations are the system's (AltGr, which types characters, reads as both)
            bool ctrl = kb.ctrlKey.isPressed, alt = kb.altKey.isPressed;
            if (ctrl == alt)
                foreach (var ch in typedChars)
                {
                    // a key that goes by where it sits does only that: what it types on this layout (O on Dvorak's S key,
                    // pressed or repeating while held) is not a shortcut as well
                    if (Keybinds.OnPositionalKey(ch.ToString(), true)) continue;
                    Shortcut(ch, kb.shiftKey.isPressed);
                }
            typedChars.Clear();
        }

        void HookTyping(Keyboard kb)
        {
            if (kb == textKb) return;
            if (textKb != null) textKb.onTextInput -= OnTypedChar;
            textKb = kb;
            if (kb != null) kb.onTextInput += OnTypedChar;
        }

        void OnTypedChar(char c)
        {
            if (this == null) return;
            if (c >= ' ' && typedChars.Count < 16) typedChars.Add(c);
        }

        /// <summary>A text field of the HUD has the keyboard.</summary>
        bool TypingInHud()
        {
            var fe = doc != null ? doc.rootVisualElement?.panel?.focusController?.focusedElement as VisualElement : null;
            for (var e = fe; e != null; e = e.parent)
                if (e is TextField) return true;
            return false;
        }


        /// <summary>A lettered shortcut, by the character typed; `shift` is the keyboard's Shift keys held (not the case typed, so Caps Lock does not turn N round).</summary>
        void Shortcut(char ch, bool shift)
        {
            // the character typed, as the switch below knows it: a shortcut moved to another key (Settings → Controls)
            // arrives as its default character, and its default key is then inert (Keybinds.Resolve)
            string lower = Keybinds.Resolve(char.ToLowerInvariant(ch).ToString(), Keybinds.Current);
            // with the HUD hidden for a screenshot, a key that opens or changes something on it (a page, a card, the labels,
            // search, the help, the debug panel with developer tools on) brings it back first and then does what it does; the
            // camera's keys work on with it hidden, so the picture can be framed (HudHide.BringsBack)
            if (hudHide.Hidden && HudHide.BringsBack(lower) && (lower != "`" || DevToolsOn)) ShowHud();
            var rig = CamRig;
            switch (lower)
            {
                case "f":
                    KeyFocus();
                    return;
                case "n":
                    // back with Shift only on a letter: Shift on a symbol's key is part of typing that symbol
                    JumpToIssue(shift && char.ToUpperInvariant(ch) != char.ToLowerInvariant(ch) ? -1 : 1);
                    return;
                case "g":
                    PageKey(HudTab.goals);
                    return;
                case "b":
                    // the Dock schedule, or closed again when it is the page on screen
                    PageKey(HudTab.schedule);
                    return;
                // the other tabs, each on its own key (Keybinds.TAB_KEYS), again to close as G and B
                case "m":
                    PageKey(HudTab.overview);
                    return;
                case "j":
                    PageKey(HudTab.contracts);
                    return;
                case "k":
                    PageKey(HudTab.stock);
                    return;
                case "t":
                    PageKey(HudTab.staff);
                    return;
                case "u":
                    PageKey(HudTab.upgrades);
                    return;
                case "p":
                    PageKey(HudTab.performance);
                    return;
                case "y":
                    // the newest day report again, or closed when it is the card on screen (HudOverlays)
                    ToggleLastReport();
                    return;
                case "v":
                    TogglePageKey();
                    return;
                case "r":
                    CamStopFollowing();
                    CamEndOps();
                    rig?.ResetView();
                    return;
                case "o":
                    CamStopFollowing();
                    CamEndOps();
                    rig?.Overview();
                    return;
                case "i":
                    CamStopFollowing();
                    ToggleOperations();
                    return;
                case "+":
                case "=":
                    rig?.ZoomBy(1.3f);
                    return;
                case "-":
                case "_":
                    rig?.ZoomBy(1 / 1.3f);
                    return;
                case "[":
                case "]":
                    // the previous or next open site, by the character typed (on most European layouts AltGr types them);
                    // the top bar goes there at its usual point in the frame (HudTopBar.BarSiteKeys)
                    siteKey = lower == "]" ? 1 : -1;
                    return;
                case "c":
                    GameSettings.Set("cutaway", ROOF_NEXT.TryGetValue(GameSettings.Cutaway, out var roof) ? roof : "auto");
                    return;
                case "l":
                    GameSettings.Set("labels", LABEL_NEXT.TryGetValue(GameSettings.Labels, out var labels) ? labels : "smart");
                    return;
                case "/":
                    // (the key that has just brought the HUD back: the box takes the cursor next frame, once it is drawn again,
                    // as a field out of sight cannot take the keys: WatchHudHidden)
                    if (hudShownFrame == Time.frameCount) searchAfterShow = true;
                    else FocusSearch();
                    return;
                case "h":
                case "?":
                    ToggleHelp();
                    return;
                case "x":
                    // the whole HUD hidden for a screenshot, or shown again (Escape shows it too)
                    ToggleHudHidden();
                    return;
                case "`":
                    // the debug panel, with developer tools on (HudDebug)
                    ToggleDebug();
                    return;
            }
        }

        /// <summary>A tab's key (G, B, M, J, K, T, U, P): open the page, or close it when it is the one on screen (a collapsed panel opens again).</summary>
        void PageKey(HudTab t)
        {
            if (panelCollapsed && tab == t && selected == null) panelCollapsed = false;
            else OpenTab(t);
        }

        /// <summary>F: focus the selected thing; a second F within 0.9 s follows a truck or forklift; F while following stops.</summary>
        void KeyFocus()
        {
            var sel = selected;
            if (sel == null) return;
            float now = Time.unscaledTime;
            bool canFollow = sel.kind == EntityKind.truck || sel.kind == EntityKind.forklift;
            if (camFollow != null) CamStopFollowing();
            else if (canFollow && now - keyLastF < 0.9f) CamRequestFocus(sel, true);
            else CamRequestFocus(sel, false);
            keyLastF = now;
        }

        /// <summary>
        /// N: the next thing that needs attention (the Overview's list, most severe first), or the previous one with Shift:
        /// selected and focused, or its tab opened. "2/5: …" at the top of the world says how many there are.
        /// </summary>
        void JumpToIssue(int dir)
        {
            var s = runner.Net.Active.state;
            var items = Views.Bottlenecks(s);
            if (items.Count == 0)
            {
                keyLastIssue = "";
                HudPingTop("Nothing needs attention");
                return;
            }
            int i = items.FindIndex(b => b.id == keyLastIssue);
            int next = i < 0 ? (dir > 0 ? 0 : items.Count - 1) : (i + dir + items.Count) % items.Count;
            var it = items[next];
            keyLastIssue = it.id;
            var t = Views.BottleneckTab(it);
            if (it.entity != null) Select(it.entity);
            else if (t != null)
                ShowTab(t == Views.IssueTab.staff ? HudTab.staff : t == Views.IssueTab.contracts ? HudTab.contracts : t == Views.IssueTab.schedule ? HudTab.schedule : HudTab.upgrades);
            else ShowTab(HudTab.overview);
            HudPingTop($"{next + 1}/{items.Count}: {it.title}");
        }

        /// <summary>V: close the open page (a selection keeps its details), or open the last one again.</summary>
        void TogglePageKey()
        {
            if (tab != null)
            {
                string label = TabLabelOf(tab.Value);
                tab = null;
                panelDirty = true;
                HudPingTop($"{label} closed · {Keybinds.Cap("page")} opens it again");
            }
            else OpenTab(pageLastTab ?? HudTab.overview);
        }

        /// <summary>Tab: the trucks on site and the forklifts, in a stable order, selected and focused in turn.</summary>
        void CycleUnits(int dir)
        {
            var s = runner.Net.Active.state;
            var list = new List<EntityRef>();
            var trucks = s.trucks.Values.Filter(t => t.spawned && t.status != TruckStatus.inTransit && t.status != TruckStatus.completed);
            trucks.StableSort((a, b) => string.CompareOrdinal(a.id, b.id));
            foreach (var t in trucks) list.Add(new EntityRef(EntityKind.truck, t.id));
            var forklifts = s.forklifts.Keys;
            forklifts.SortOrdinal();
            foreach (var id in forklifts) list.Add(new EntityRef(EntityKind.forklift, id));
            if (list.Count == 0) return;
            var sel = selected;
            int idx = sel != null ? list.FindIndex(r => r.kind == sel.kind && r.id == sel.id) : -1;
            var next = list[(idx + dir + list.Count) % list.Count];
            Select(next, false);
            CamRequestFocus(next, false);
        }

        /// <summary>Escape: the top bar's menus, then the orders menu, then a truck's departure waiting for its second press, then follow mode, then the selection, then the open page (a dialog first: UpdateKeys).</summary>
        void EscapeChain()
        {
            if (CloseTopMenus()) return;
            if (WorldMenuOpen) CloseWorldMenu();
            else if (departConfirm.Key != null)
            {
                // "Confirm turn away" taken back: the truck stays, and so does its panel
                departConfirm.Clear();
                panelDirty = true;
            }
            else if (camFollow != null) CamStopFollowing();
            else if (selected != null || tab != null) ClosePanel();
            // nothing left to close: the menu under the profile badge (Save now, Main menu, Settings, help), as Escape opens
            // a game's menu; Escape again closes it (an overlay over the game: UpdateKeys)
            else OpenAccount(AccountView.menu);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Camera requests

        static bool Followable(EntityKind k) => k == EntityKind.truck || k == EntityKind.forklift || k == EntityKind.staff || k == EntityKind.tractor;

        /// <summary>Glide to a thing, at least so close; with `follow` the camera stays on it as it moves.</summary>
        void CamFocusEntity(EntityRef r, bool follow, float? zoom = null)
        {
            var rig = CamRig;
            if (rig == null || r == null || runner?.Net == null) return;
            var s = runner.Net.Active.state;
            var p = Describe.EntityWorldPos(s, GetLayout(s), r);
            if (p == null) return;
            rig.FocusPlan(p.Value.x, p.Value.z, Mathf.Max(rig.DesiredZoom, zoom ?? 1.6f));
            if (follow && Followable(r.kind))
            {
                var at = new EntityRef(r.kind, r.id);
                camFollow = at;
                rig.follow = () =>
                {
                    if (runner?.Net == null) return null;
                    var st = runner.Net.Active.state;
                    var q = Describe.EntityWorldPos(st, GetLayout(st), at);
                    return q != null ? new Vector2((float)q.Value.x, (float)q.Value.z) : (Vector2?)null;
                };
            }
            else
            {
                rig.follow = null;
                camFollow = null;
            }
        }

        /// <summary>A focus asked for by the player (F, a button, the menu, a list): it ends the Operations view.</summary>
        void CamRequestFocus(EntityRef r, bool follow)
        {
            CamEndOps();
            CamFocusEntity(r, follow, 1.7f);
        }

        void CamStopFollowing()
        {
            camFollow = null;
            var rig = CamRig;
            if (rig != null) rig.follow = null;
        }

        /// <summary>Picked from a list, a card or a link: its details are what the player asked for, and the camera goes to it.</summary>
        void CamSelectFocus(EntityRef e)
        {
            panelCollapsed = false;
            if (e == null || e.kind == EntityKind.shipment) return;
            CamRequestFocus(e, false);
        }

        /// <summary>The orders menu's Center camera here (a plan point).</summary>
        void CenterCameraAt(double x, double z)
        {
            CamEndOps();
            CamStopFollowing();
            CamRig?.FocusPlan(x, z);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The Operations view (render/operationsView.ts OperationsMode)

        string OpsKey(GameState s) => $"{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(runner.Net)}:{s.siteId}";

        void CamEndOps() => camOps = null;

        /// <summary>I: frame the working warehouse with the roof lifted, or go back to the view the player came from.</summary>
        void ToggleOperations()
        {
            var rig = CamRig;
            if (rig == null) return;
            var s = runner.Net.Active.state;
            string key = OpsKey(s);
            if (camOps != null)
            {
                var back = camOps.key == key ? camOps : null;
                camOps = null;
                if (back != null) rig.GoTo(back.at, back.zoom, back.yaw);
                return;
            }
            var cam = Camera.main;
            var f = OperationsView.Frame(GetLayout(s), rig.DesiredYaw, rig.pitch, rig.Insets, cam != null ? cam.aspect : 16f / 9f);
            camOps = new CamOps { at = rig.Desired, zoom = rig.DesiredZoom, yaw = rig.DesiredYaw, roof = GameSettings.Cutaway, key = key };
            rig.follow = null;
            rig.FocusPlan(f.x, f.z, f.zoom);
        }

        /// <summary>On until the player zooms out of it, changes the roof setting or the site changes; the roof lifts for it.</summary>
        void UpdateOperations(GameState s, CameraRig rig)
        {
            if (camOps != null && (rig == null || rig.DesiredZoom < OperationsView.OPS_LEAVE_ZOOM || GameSettings.Cutaway != camOps.roof || OpsKey(s) != camOps.key)) camOps = null;
            var view = runner.GetComponent<WorldView>();
            if (view != null) view.operationsView = camOps != null;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The part of the screen the HUD covers, and notes at the top of the world

        /// <summary>The shares of the screen the HUD's panels take on each side (x left, y right, z top, w bottom).</summary>
        Vector4 HudInsets()
        {
            var root = doc != null ? doc.rootVisualElement : null;
            if (root == null) return Vector4.zero;
            float W = root.layout.width, H = root.layout.height;
            if (!(W > 1) || !(H > 1)) return Vector4.zero;
            bool Shown(VisualElement e) => e != null && e.style.display != DisplayStyle.None && e.worldBound.width > 0 && e.worldBound.height > 0;
            float right = 0, top = 0, left = 0;
            if (Shown(panel)) right = W - panel.worldBound.xMin + 4;
            else if (Shown(panelStrip)) right = W - panelStrip.worldBound.xMin + 4;
            // a sheet across most of the screen floats over the world instead of framing it
            if (right > W * 0.6f) right = 0;
            foreach (var kv in tabButtons)
            {
                var bar = kv.Value.button.parent?.parent;
                if (Shown(bar)) top = bar.worldBound.yMax + 24;
                break;
            }
            if (Shown(tutorialCard)) left = tutorialCard.worldBound.xMax + 4;
            return new Vector4(Mathf.Clamp01(left / W), Mathf.Clamp01(right / W), Mathf.Clamp01(top / H), 0);
        }

        /// <summary>Feedback for a keyboard command: a short note at the top of the world view.</summary>
        void HudPingTop(string text)
        {
            var root = doc != null ? doc.rootVisualElement : null;
            if (root == null) return;
            float W = root.layout.width, H = root.layout.height;
            if (!(W > 1) || !(H > 1)) return;
            var ins = HudInsets();
            HudPingAt(new Vector2((W - ins.y * W) / 2, ins.z * H + 56), text, true);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The panel's bar (RightPanel.tsx): focus, follow, collapse, and the back button's page

        /// <summary>
        /// The bar's camera and collapse buttons, before its close button: the original's small icon buttons
        /// (primitives .iconBtn: no face, Ink600, an Ink100 face under the pointer), Follow held in blue while it follows.
        /// </summary>
        void AddPanelBarButtons(VisualElement head)
        {
            int at = Math.Max(0, head.childCount - 1);
            panelFocusBtn = StyleRp.Ghost("Focus", () =>
            {
                if (selected != null) CamRequestFocus(selected, false);
            }, $"Focus camera ({Keybinds.Cap("focus")})");
            panelFollowBtn = StyleRp.Ghost("Follow", () =>
            {
                var sel = selected;
                if (sel == null) return;
                if (camFollow != null && WorldSame(camFollow, sel)) CamStopFollowing();
                else CamRequestFocus(sel, true);
            }, "Follow with camera", Theme.FsMeta, () => camFollow != null && WorldSame(camFollow, selected));
            panelCollapseBtn = StyleRp.IconGhost("›", () => panelCollapsed = true, "Collapse panel");
            foreach (var b in new[] { panelFocusBtn, panelFollowBtn, panelCollapseBtn })
            {
                b.style.marginLeft = 4;
                b.style.display = DisplayStyle.None;
                head.Insert(at++, b);
            }
        }

        /// <summary>
        /// The collapsed panel (RightPanel .collapsed): the panel's frame round one icon button at the right edge that brings
        /// it back, held in blue while a selection waits in it (.iconActive).
        /// </summary>
        void BuildPanelStrip(VisualElement root)
        {
            panelStrip = new VisualElement { name = "Panel strip" };
            panelStrip.style.position = Position.Absolute;
            panelStrip.style.right = StyleRp.Gutter;
            panelStrip.style.top = 58 + StyleRp.StripHeight + StyleRp.BelowStrip;
            Theme.PanelFrame(panelStrip, Theme.RadiusXl);
            Ui.Pad(panelStrip, 6, 6);
            panelStripBtn = StyleRp.IconGhost("‹", () => panelCollapsed = false, "Show details", 32, () => selected != null);
            panelStrip.Add(panelStripBtn);
            panelStrip.style.display = DisplayStyle.None;
            root.Add(panelStrip);
        }

        static void SetShown(VisualElement e, bool on)
        {
            var want = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (e != null && e.style.display != want) e.style.display = want;
        }

        /// <summary>Every frame, once the panel knows whether it is open: the bar's buttons, the back button's page, the collapsed strip.</summary>
        void UpdatePanelBar(bool open)
        {
            if (panelFocusBtn == null) return;
            var k = selected?.kind;
            bool focusable = k == EntityKind.truck || k == EntityKind.forklift || k == EntityKind.dock || k == EntityKind.staff || k == EntityKind.tractor || k == EntityKind.pallet;
            SetShown(panelFocusBtn, focusable);
            string focusTip = $"Focus camera ({Keybinds.Cap("focus")})";
            if (panelFocusBtn.tooltip != focusTip) panelFocusBtn.tooltip = focusTip;
            SetShown(panelFollowBtn, k != null && Followable(k.Value));
            SetShown(panelCollapseBtn, selected != null);
            string follow = camFollow != null && WorldSame(camFollow, selected) ? "Stop following" : "Follow";
            if (panelFollowBtn.text != follow)
            {
                panelFollowBtn.text = follow;
                StyleRp.Repaint(panelFollowBtn);
            }
            if (tab != null)
            {
                string label = TabLabelOf(tab.Value);
                string back = $"‹ {label}";
                if (panelBack.text != back)
                {
                    panelBack.text = back;
                    panelBack.tooltip = $"Back to {label} (Esc)";
                }
            }
            bool collapsed = open && panelCollapsed;
            if (collapsed) panel.style.display = DisplayStyle.None;
            SetShown(panelStrip, collapsed);
            if (collapsed)
            {
                string tip = selected != null ? "Show details" : tab != null ? $"Show {TabLabelOf(tab.Value)}" : "Show details";
                if (panelStripBtn.tooltip != tip) panelStripBtn.tooltip = tip;
                // blue while a selection waits in the collapsed panel
                StyleRp.Repaint(panelStripBtn);
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // The HUD hidden for a screenshot (the hide key, X unless Settings → Controls moves it; the rules are HudHide's)

        readonly HudHide hudHide = new HudHide();
        /// <summary>The note at the top of the window that says how to bring the HUD back, drawn over the hidden rest.</summary>
        Label hudHiddenNote;
        /// <summary>The career on screen when the HUD was hidden: another one shows it again.</summary>
        Network hudHiddenNet;
        /// <summary>The frame the HUD was last shown again.</summary>
        int hudShownFrame = -10;
        /// <summary>The search key brought the HUD back: the box takes the cursor once the HUD is drawn again (next frame).</summary>
        bool searchAfterShow;

        /// <summary>The HUD is hidden for a screenshot (the world goes on drawing).</summary>
        public bool HudHidden => hudHide.Hidden;

        /// <summary>The note, over everything (it takes no pointer), out of sight until the HUD hides.</summary>
        void BuildHudHiddenNote(VisualElement root)
        {
            // the command ping's look (ContextMenu.module.css .ping): white semibold at the meta size on ink, top middle
            hudHiddenNote = StyleOv.T("", Theme.FsMeta, Theme.Paper, 600, false);
            hudHiddenNote.name = "HUD hidden";
            hudHiddenNote.pickingMode = PickingMode.Ignore;
            hudHiddenNote.style.position = Position.Absolute;
            hudHiddenNote.style.top = 16;
            hudHiddenNote.style.left = new Length(50, LengthUnit.Percent);
            hudHiddenNote.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(0, LengthUnit.Pixel));
            hudHiddenNote.style.backgroundColor = StyleTs.Alpha(Theme.Ink900, 0.88f);
            Ui.Round(hudHiddenNote, 9);
            Ui.Pad(hudHiddenNote, 6, 12);
            hudHiddenNote.style.display = DisplayStyle.None;
            root.Add(hudHiddenNote);
        }

        /// <summary>
        /// Something that needs the HUD on screen, so it never stays hidden over it: the title screen, a dialog over the game
        /// (the help, the game over, Settings or the account menu), the orders menu, a key binding waiting, a field taking the
        /// keys, or (`freshDecision`) a decision just come up on the site on screen, whose card has a timer.
        /// </summary>
        bool HudNeeded(bool freshDecision) => runner.InTitle || OverlayOpen || WorldMenuOpen || bindListening != null || TypingInHud() || freshDecision;

        /// <summary>The hide key: show the hidden HUD again, or hide it.</summary>
        void ToggleHudHidden()
        {
            if (!ShowHud()) HideHud();
        }

        /// <summary>
        /// Hide the whole HUD for a screenshot: nothing of it drawn and nothing of it under the pointer (a click, the wheel and
        /// a drag are the world's), its layout kept so nothing moves when it comes back; the world, the camera's keys, Tab,
        /// Space and the speed keys go on. The note naming the key that brings it back stays up `noteSeconds` (none at 0).
        /// Refused while something needs the HUD (HudNeeded). False when it did not hide.
        /// </summary>
        bool HideHud(float noteSeconds = HudHide.NOTE_SECONDS)
        {
            var root = doc != null ? doc.rootVisualElement : null;
            if (root == null || hudHiddenNote == null || runner?.Net == null) return false;
            if (!hudHide.Hide(Time.unscaledTime, HudNeeded(false), noteSeconds, readingPause.Held)) return false;
            hudHiddenNet = runner.Net;
            searchAfterShow = false;
            // the bar's menus go (they would come back open), so does the hover hint, and no control keeps the keys: Space
            // or Enter must not press a button out of sight
            CloseTopMenus();
            HideTooltip();
            hudHasKeys = false;
            root.panel?.focusController?.focusedElement?.Blur();
            // inherited by everything in it but the note, which is drawn on its own (the title screen's pass over the HUD's
            // parts may have set the note's visibility since: set again each time)
            root.style.visibility = Visibility.Hidden;
            // the labels set their own visibility: their layer goes now, not a frame late (UpdateLabels keeps it gone)
            if (labelLayer != null) labelLayer.style.display = DisplayStyle.None;
            string key = Keybinds.CapIfFires("hideHud");
            hudHiddenNote.text = key != null ? $"HUD hidden · {key} or Esc shows it" : "HUD hidden · Esc shows it";
            hudHiddenNote.style.visibility = Visibility.Visible;
            hudHiddenNote.style.display = hudHide.NoteShown(Time.unscaledTime) ? DisplayStyle.Flex : DisplayStyle.None;
            hudHiddenNote.BringToFront();
            return true;
        }

        /// <summary>The HUD drawn again just as it was (true when it was hidden). The only way back: hudHide.Show alone would leave the root hidden.</summary>
        bool ShowHud()
        {
            if (!hudHide.Show()) return false;
            hudShownFrame = Time.frameCount;
            var root = doc != null ? doc.rootVisualElement : null;
            if (root != null) root.style.visibility = StyleKeyword.Null;
            if (hudHiddenNote != null) hudHiddenNote.style.display = DisplayStyle.None;
            // the panel was not drawn while hidden (UpdatePanel): drawn at once
            panelDirty = true;
            return true;
        }

        /// <summary>
        /// Every frame, after the top bar's decision watch and Pause while reading (HudAccess): the hidden HUD comes back for
        /// whatever needs it (HudNeeded, a decision just come up on the site on screen among them), for the game held for a
        /// page that opened while it was hidden (the day report at midnight: HudHide.MustShow) and for another career on
        /// screen; the note goes when its time is up; the search key that brought the HUD back puts the cursor in the box
        /// now it is drawn.
        /// </summary>
        void WatchHudHidden(Network net)
        {
            if (hudHide.Hidden)
            {
                if (net != hudHiddenNet || hudHide.MustShow(HudNeeded(decisionsFresh.Count > 0), readingPause.Held)) ShowHud();
                else if (hudHiddenNote != null && hudHiddenNote.style.display == DisplayStyle.Flex && !hudHide.NoteShown(Time.unscaledTime)) hudHiddenNote.style.display = DisplayStyle.None;
            }
            if (searchAfterShow && Time.frameCount > hudShownFrame)
            {
                searchAfterShow = false;
                if (!hudHide.Hidden && !runner.InTitle && !OverlayOpen) FocusSearch();
            }
        }
    }
}
