using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    public enum HudTab { overview, contracts, stock, staff, upgrades, performance, goals, schedule, company }

    /// <summary>
    /// The tabs under the top bar and the operations panel on the right (the original HUD's NavTabs and RightPanel): each
    /// tab opens its page, a second click closes it, and a count shows where something waits for the player. A thing
    /// picked in the world or from a list shows in the panel instead, with a way back to the page. The panel is rebuilt
    /// a few times a second from the view models (Sim/UiModel), never while a mouse button is down, so clicks land, and
    /// not at all while it is collapsed to its strip.
    /// </summary>
    public sealed partial class Hud
    {
        static readonly (HudTab id, string label, string hint)[] TABS =
        {
            (HudTab.overview, "Overview", "The site's key numbers, what needs attention, docks, forklifts, trucks, open orders and shipment tracking"),
            (HudTab.contracts, "Contracts", "Your clients and new contract offers"),
            (HudTab.stock, "Stock", "What is in the racks, what is low, and where pallets are stored"),
            (HudTab.staff, "Staff", "Operators, dock checkers, gate clerks and sorters on each shift, and the site office"),
            (HudTab.upgrades, "Upgrades", "Grow the warehouse, build the sorting area, rent the site office, buy forklifts, docks and racks"),
            (HudTab.performance, "Performance", "Money, on-time record and where time went"),
            (HudTab.goals, "Goals", "Career levels, perks, goals and their rewards"),
            (HudTab.schedule, "Dock schedule", "Booked arrivals you can move to quieter quarter-hours"),
            (HudTab.company, "Company", "The company's accounts (a real business), the research programme, the trade league against rival firms, and your trophies"),
        };

        readonly Dictionary<HudTab, (Button button, Label badge)> tabButtons = new Dictionary<HudTab, (Button, Label)>();
        VisualElement panel, panelBody;
        ScrollView panelScroll;
        Label panelTitle;
        Button panelBack;
        HudTab? tab = HudTab.overview;
        EntityRef selected;
        float panelRefreshAt, badgeRefreshAt;
        bool panelDirty = true;
        string fleetTab = "docks";
        string trackedShipment;
        string confirmCancel;

        static readonly Dictionary<EntityKind, string> KIND_LABEL = new Dictionary<EntityKind, string>
        {
            [EntityKind.truck] = "Truck", [EntityKind.forklift] = "Forklift", [EntityKind.pallet] = "Pallet", [EntityKind.dock] = "Loading dock",
            [EntityKind.slot] = "Storage position", [EntityKind.stall] = "Staging bay", [EntityKind.charger] = "Charger", [EntityKind.warehouse] = "Warehouse",
            [EntityKind.gate] = "Gate", [EntityKind.shipment] = "Shipment", [EntityKind.site] = "Site", [EntityKind.tractor] = "Yard tractor", [EntityKind.staff] = "Member of staff",
        };

        /// <summary>Each page's icon, as on its tab (NavTabs.tsx) and in the panel's heading (RightPanel.tsx TAB_ICON).</summary>
        static readonly Dictionary<HudTab, string> RpTabIcon = new Dictionary<HudTab, string>
        {
            [HudTab.overview] = "dashboard", [HudTab.contracts] = "handshake", [HudTab.stock] = "boxes", [HudTab.staff] = "users",
            [HudTab.upgrades] = "sparkles", [HudTab.performance] = "chart", [HudTab.goals] = "target", [HudTab.schedule] = "calendar",
            [HudTab.company] = "trophy",
        };

        /// <summary>The parts of a tab the strip repaints every frame: its cell (the hover face), its icon and its underline.</summary>
        sealed class RpTabParts
        {
            public VisualElement cell, underline;
            public FloorGlyph icon;
            public bool hover;
        }

        readonly Dictionary<HudTab, RpTabParts> rpTabs = new Dictionary<HudTab, RpTabParts>();
        VisualElement rpTabBar;
        FloorGlyph rpHeadIcon;
        int rpTitleMode = -1;

        void BuildTabs(VisualElement root)
        {
            // NavTabs .nav: a near-white strip 42 high under the top bar, a faint line under it, 18 in on the left
            var bar = new VisualElement();
            rpTabBar = bar;
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.alignItems = Align.Center;
            bar.style.height = StyleRp.StripHeight;
            bar.style.flexShrink = 0;
            bar.style.backgroundColor = StyleRp.StripBg;
            bar.style.borderBottomWidth = 1;
            bar.style.borderBottomColor = Theme.Hairline;
            StyleRp.Padding(bar, 0, StyleRp.Gutter, 0, StyleRp.Gutter + 2);
            foreach (var (id, label, hint) in TABS)
            {
                var t = id;
                // NavTabs .tab: the icon, the button and its count side by side (a button's own text is measured only while it
                // has no children), the full height of the strip, 2 apart, the blue underline at its foot when its page is open
                var cell = Ui.Row(0);
                cell.style.alignSelf = Align.Stretch;
                cell.style.marginRight = 2;
                StyleRp.Padding(cell, 0, 5, 0, 14);
                var icon = new FloorGlyph(RpTabIcon[id], Theme.Ink400, 16);
                // (the button keeps 3 by 9 inside and no line, which the guided shift's highlight builds on: HudTopBar)
                var b = new Button(() => OpenTab(t)) { text = label, tooltip = hint };
                b.style.fontSize = Theme.FsBody;
                Theme.Weight(b, 600);
                b.style.color = Theme.Ink600;
                b.style.backgroundColor = StyleRp.None;
                Theme.Border(b, StyleRp.None, 0);
                Ui.Round(b, 0);
                Ui.Pad(b, 3, 9);
                StyleRp.Margins(b, 0, 0, 0, 0);
                b.style.alignSelf = Align.Stretch;
                b.style.unityTextAlign = TextAnchor.MiddleCenter;
                b.style.flexShrink = 0;
                // .badge (white numerals on the darker green, red for something wrong) or, on Goals, .count (Ink600 on Ink100)
                var badge = Ui.T("", Theme.FsCaption, id == HudTab.goals ? Theme.Ink600 : Color.white, true, false);
                badge.style.backgroundColor = id == HudTab.goals ? Theme.Ink100 : Theme.Green700;
                Theme.Pill(badge);
                badge.style.minWidth = 19;
                badge.style.height = 19;
                StyleRp.Padding(badge, 0, id == HudTab.goals ? 6 : 5, 0, id == HudTab.goals ? 6 : 5);
                badge.style.unityTextAlign = TextAnchor.MiddleCenter;
                badge.style.marginLeft = -2;
                badge.style.marginRight = 9;
                badge.style.flexShrink = 0;
                badge.style.display = DisplayStyle.None;
                var underline = new VisualElement { pickingMode = PickingMode.Ignore };
                underline.style.position = Position.Absolute;
                underline.style.left = 10;
                underline.style.right = 10;
                underline.style.bottom = 0;
                underline.style.height = 3;
                StyleRp.RoundTop(underline, 3);
                cell.Add(icon);
                cell.Add(b);
                cell.Add(badge);
                cell.Add(underline);
                var parts = new RpTabParts { cell = cell, underline = underline, icon = icon };
                cell.RegisterCallback<PointerEnterEvent>(_ => parts.hover = true);
                cell.RegisterCallback<PointerLeaveEvent>(_ => parts.hover = false);
                // the whole tab opens its page, its icon and count too (the original's tab is one button)
                cell.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.target is VisualElement v && (v == b || b.Contains(v))) return;
                    OpenTab(t);
                });
                rpTabs[id] = parts;
                tabButtons[id] = (b, badge);
                bar.Add(cell);
            }
            // level, XP, reputation and building size at the right of the tabs (HudTopBar)
            BuildCareerTracker(bar);
            root.Add(bar);
        }

        void BuildPanel(VisualElement root)
        {
            // RightPanel .panel: the glass, the hairline and the extra-large radius, the gutter from the screen's edges and
            // 14 under the tab strip (RpPlace keeps it there)
            panel = new VisualElement();
            panel.style.position = Position.Absolute;
            panel.style.right = StyleRp.Gutter;
            panel.style.top = 58 + StyleRp.StripHeight + StyleRp.BelowStrip;
            panel.style.bottom = StyleRp.Gutter;
            panel.style.width = 470;
            Theme.PanelFrame(panel, Theme.RadiusXl);
            panel.style.overflow = Overflow.Hidden;
            // .bar: the way back, the heading (the page's icon and name) or the selection's kind, the buttons; a line under it
            var head = Ui.Row(8);
            StyleRp.Padding(head, 10, 10, 8, 12);
            head.style.borderBottomWidth = 1;
            head.style.borderBottomColor = Theme.Ink100;
            head.style.flexShrink = 0;
            head.style.minHeight = 47;
            panelBack = StyleRp.Back("‹ Back", () =>
            {
                selected = null;
                panelDirty = true;
            });
            rpHeadIcon = new FloorGlyph("dashboard", Theme.Blue600, 17);
            rpHeadIcon.style.marginRight = 8;
            panelTitle = Ui.T("", Theme.FsH2, Theme.Ink900, true, false);
            panelTitle.style.overflow = Overflow.Hidden;
            panelTitle.style.textOverflow = TextOverflow.Ellipsis;
            var close = StyleRp.IconGhost("×", ClosePanel, "Close (Esc)");
            close.style.marginLeft = 4;
            head.Add(panelBack);
            head.Add(rpHeadIcon);
            head.Add(Ui.Grow(panelTitle));
            head.Add(close);
            // Focus camera, Follow with camera and Collapse panel (HudKeys.cs)
            AddPanelBarButtons(head);
            panel.Add(head);
            panelScroll = new ScrollView(ScrollViewMode.Vertical);
            panelScroll.style.flexGrow = 1;
            panelScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            // .body: the thin scroll bar (an Ink200 thumb on no track), 14 16 16 inside
            StyleRp.ThinScroller(panelScroll);
            panelBody = new VisualElement();
            StyleRp.Padding(panelBody, 14, 16, 16, 16);
            panelScroll.Add(panelBody);
            panel.Add(panelScroll);
            root.Add(panel);
        }

        /// <summary>
        /// The tabs every frame (NavTabs .tab, .tab:hover and .on): Ink600 text and an Ink400 icon; under the pointer Ink900
        /// on a faint blue face; the open page's tab in Ink900 with a blue icon and the blue underline. (The guided
        /// shift's highlight goes over this: HudTopBar.UpdateTabCoach.)
        /// </summary>
        void RpPaintTabs()
        {
            foreach (var kv in tabButtons)
            {
                bool on = tab == kv.Key && selected == null;
                var b = kv.Value.button;
                b.style.backgroundColor = StyleRp.None;
                if (!rpTabs.TryGetValue(kv.Key, out var p)) continue;
                b.style.color = on || p.hover ? Theme.Ink900 : Theme.Ink600;
                p.cell.style.backgroundColor = p.hover ? StyleRp.TabHover : StyleRp.None;
                p.icon.Tint = on ? Theme.Blue600 : Theme.Ink400;
                p.underline.style.backgroundColor = on ? Theme.Blue600 : StyleRp.None;
            }
        }

        /// <summary>The panel and its collapsed strip 14 under the tab strip, wherever the top bar puts it (RightColumn .column).</summary>
        void RpPlace()
        {
            if (rpTabBar == null || panel == null) return;
            var r = rpTabBar.layout;
            if (float.IsNaN(r.yMax) || !(r.height > 0)) return;
            float top = r.yMax + StyleRp.BelowStrip;
            if (Mathf.Abs(panel.resolvedStyle.top - top) > 0.5f) panel.style.top = top;
            if (panelStrip != null && Mathf.Abs(panelStrip.resolvedStyle.top - top) > 0.5f) panelStrip.style.top = top;
        }

        /// <summary>
        /// The bar's words (RightPanel.tsx): a page with nothing selected has its icon and name as the heading (.heading:
        /// 17 px bold Ink900); a selection over a page shows its kind small and quiet at the right, after the way back
        /// (.kind: 12 px semibold Ink400); a selection with no page under it has its kind as the heading (.kindAlone: 13 px
        /// bold Ink700).
        /// </summary>
        void RpBarTitle()
        {
            bool back = selected != null && tab != null;
            bool heading = selected == null && tab != null;
            panelBack.style.display = back ? DisplayStyle.Flex : DisplayStyle.None;
            rpHeadIcon.style.display = heading ? DisplayStyle.Flex : DisplayStyle.None;
            if (heading && RpTabIcon.TryGetValue(tab.Value, out var icon)) rpHeadIcon.Name = icon;
            int mode = heading ? 0 : back ? 1 : 2;
            if (mode == rpTitleMode) return;
            rpTitleMode = mode;
            panelTitle.style.marginLeft = back ? 8 : 0;
            panelTitle.style.paddingLeft = mode == 2 ? 2 : 0;
            panelTitle.style.fontSize = mode == 0 ? Theme.FsH2 : mode == 1 ? Theme.FsCaption : Theme.FsMeta;
            panelTitle.style.color = mode == 0 ? Theme.Ink900 : mode == 1 ? Theme.Ink400 : Theme.Ink700;
            panelTitle.style.unityTextAlign = mode == 1 ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
            Theme.Weight(panelTitle, mode == 1 ? 600 : 700);
        }

        public void ClosePanel()
        {
            if (selected != null && tab != null) selected = null;
            else
            {
                selected = null;
                tab = null;
            }
            panelDirty = true;
        }

        /// <summary>Open a tab's page (a second press on the open tab closes it). The orders menu goes: its rows were for what was selected before.</summary>
        public void OpenTab(HudTab t)
        {
            CloseWorldMenu();
            // the HUD's click as a page opens or closes (its tab, its key, a tile or a Fix button), as a thing picked has
            Sound(SoundId.click);
            if (tab == t && selected == null) tab = null;
            else tab = t;
            selected = null;
            confirmCancel = null;
            panelDirty = true;
            if (panelScroll != null) panelScroll.scrollOffset = Vector2.zero;
        }

        /// <summary>Open a tab's page whatever is open now (no toggling), closing the orders menu.</summary>
        public void ShowTab(HudTab t)
        {
            CloseWorldMenu();
            tab = t;
            selected = null;
            panelDirty = true;
        }

        /// <summary>Show a thing in the panel and glide the camera to it. The orders menu goes: its rows gave orders to the selection before.</summary>
        public void Select(EntityRef e, bool focus = true)
        {
            CloseWorldMenu();
            // picking a shipment anywhere makes it the Overview's tracked one (HudPages3)
            if (e != null && e.kind == EntityKind.shipment) TrackShipment(e.id);
            selected = e;
            panelDirty = true;
            if (panelScroll != null) panelScroll.scrollOffset = Vector2.zero;
            if (!focus || e == null) return;
            // the panel shown again and the camera to it, close in (HudKeys.cs)
            CamSelectFocus(e);
        }

        /// <summary>Run a command from the panel and say what came of it.</summary>
        void Run(Func<CommandResult> run, string done = null)
        {
            var r = run();
            if (r == null) return;
            if (r.ok) Sound(SoundId.click);
            // the guided shift's delivery given its door by this order is read as the player's at once, before a tick can
            // move the shift on (HudTutorial: TutorialContext.WatchTheDelivery)
            WatchTutorialDelivery();
            // beside the pointer, done or refused (HudContextMenu.cs)
            RunResultPing(r, done);
            panelDirty = true;
        }

        void UpdatePanel()
        {
            // the lettered shortcuts (G and B too, as Settings → Controls binds them), the Escape chain, the orders menu's
            // keys and the camera's view of the HUD (HudKeys.cs)
            UpdateKeys();
            PickInWorld();
            // the orders menu closes once the selection or the page is not the one it was opened over (HudContextMenu)
            WatchWorldMenu();
            var s = runner.Net.Active.state;
            // a truck's departure waiting for its second press lapses, or goes with another selection (HudSelectionTrucks)
            WatchDepartConfirm(s);
            // so does a forklift's sell back waiting for its second press (HudSelectionFloor)
            WatchFloorConfirm(s);
            // the cutaway opens for something inside that is selected (the original's isInterior)
            var view = runner.GetComponent<WorldView>();
            if (view != null)
            {
                // the cutaway opens for something inside that is selected, and while the guided shift's unload is watched (not
                // when the yard autopilot docked the delivery after a hand-over: the player is elsewhere, HudTutorial)
                view.wantInterior = (selected != null && Describe.IsInterior(s, selected)) || (s.tutorial != null && s.tutorial.active && s.tutorial.step == Tutorial.TUTORIAL_STEP.unload && !tutorialStepByAutopilot);
                view.selection = selected;
                // (no hover brackets in the world with the HUD hidden for a screenshot: a resting pointer would draw them); the
                // pointer on a row of the panel's lists marks that dock, forklift or truck as the pointer on it would (HudPages)
                view.hover = hudHide.Hidden ? null : shotRowPoint ?? RowPointedAt() ?? Hovered(s);
            }
            if (Time.unscaledTime >= badgeRefreshAt)
            {
                badgeRefreshAt = Time.unscaledTime + 1f;
                long tb = BenchSections.Start();
                UpdateBadges(s);
                BenchSections.Lap(BenchSections.PANEL_BADGES, ref tb);
            }
            RpPaintTabs();
            RpPlace();
            bool open = tab != null || selected != null;
            panel.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            UpdatePanelBar(open);
            if (!open) return;
            // collapsed to its strip, or hidden with the HUD for a screenshot (HudKeys.cs): nothing to draw, and drawn at once
            // when it is shown again
            if (panelCollapsed || hudHide.Hidden)
            {
                panelDirty = true;
                return;
            }
            if (!panelDirty && Time.unscaledTime < panelRefreshAt) return;
            // never between a press and its release: the button pressed would be gone before its click
            var mouse = Mouse.current;
            if (mouse != null && (mouse.leftButton.isPressed || mouse.rightButton.isPressed)) return;
            panelDirty = false;
            panelRefreshAt = Time.unscaledTime + PanelEvery();
            long td = BenchSections.Start();
            DrawPanel(s);
            BenchSections.Lap(BenchSections.PANEL_DRAW, ref td);
        }

        /// <summary>
        /// How often the open page is drawn again unasked. The Goals page costs the most to draw (about 5 ms a draw in the
        /// editor against 1 to 3 ms for the others, HudShot drawcost) and its figures move slowly, so every 1.5 s; the rest
        /// every 0.4 s. Anything the player does draws it at once (panelDirty).
        /// </summary>
        float PanelEvery() => selected == null && tab == HudTab.goals ? 1.5f : 0.4f;

        /// <summary>The panel drawn afresh from the view models: the open page, or what is selected over it (its scroll kept).</summary>
        void DrawPanel(GameState s)
        {
            var offset = panelScroll.scrollOffset;
            // the rows drawn last time go, and with them what they stood for in the world
            rowPoints.Clear();
            panelBody.Clear();
            // the way back, the heading or the kind (RightPanel .back, .heading, .kind)
            RpBarTitle();
            try
            {
                if (selected != null)
                {
                    panelTitle.text = KIND_LABEL.TryGetValue(selected.kind, out var k) ? k : "Selected";
                    Detail(panelBody, s);
                }
                else
                {
                    panelTitle.text = Array.Find(TABS, x => x.id == tab.Value).label;
                    Page(panelBody, s, tab.Value);
                }
            }
            catch (Exception e)
            {
                Ui.Add(panelBody, $"This page could not be drawn: {e.Message}", Theme.FsCaption, Theme.Red700);
                Debug.LogException(e);
            }
            // RightPanel .body > div > section:first-child: what opens the page sits at the body's own 14 from the bar
            if (panelBody.childCount > 0) panelBody[0].style.marginTop = 0;
            panelScroll.scrollOffset = offset;
        }

        void UpdateBadges(GameState s)
        {
            int upgrades = 0;
            foreach (var u in Upgrades.UPGRADES)
                if (s.upgrades.Get(u.id) < Sites.UpgradeLimit(u, s) && s.progress.level >= u.requiresLevel && s.economy.cash >= Upgrades.UpgradeCost(u, s.upgrades.Get(u.id))) upgrades++;
            int staff = StaffSystem.UncrewedForklifts(s).Count;
            int offers = s.contracts.offers.Count;
            int unhappy = s.contracts.active.CountWhere(c => c.warnedAt >= 0);
            int low = Views.InventoryRows(s).Count(r => r.active && (r.tone == Tone.bad || r.tone == Tone.warn));
            var goals = GoalViews.View(runner.Net.States, runner.Net.progress);
            void Set(HudTab t, int n, bool alarm)
            {
                var (_, badge) = tabButtons[t];
                badge.style.display = n > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                badge.text = n.ToString();
                // NavTabs .badge: white numerals on the darker green, or on red when something is wrong (.alarm)
                badge.style.backgroundColor = alarm ? Theme.Red700 : Theme.Green700;
            }
            // each tab's hint names its key as bound now (Settings → Controls moves them), unless another shortcut has it first
            foreach (var (id, _, hint) in TABS)
            {
                // (the Company tab has no shortcut of its own)
                string kid = Keybinds.TabKeyId(id);
                string key = kid != null ? Keybinds.CapIfFires(kid) : null;
                string tip = key != null ? $"{hint} ({key})" : hint;
                var (button, _) = tabButtons[id];
                if (button.tooltip != tip) button.tooltip = tip;
            }
            Set(HudTab.contracts, offers + unhappy + SpotBadge(s), unhappy > 0);
            Set(HudTab.stock, low, true);
            Set(HudTab.staff, staff, true);
            Set(HudTab.upgrades, upgrades, false);
            // a research project the company could start now, with none in hand (the Company tab)
            Set(HudTab.company, CompanyBadge(s), false);
            // Goals carries its count in a grey pill after the label (NavTabs .count), or the perk points waiting there in
            // white on the darker green (round 7: HudCareer)
            var (_, goalsCount) = tabButtons[HudTab.goals];
            goalsCount.style.display = DisplayStyle.Flex;
            int perks = PerkBadge();
            goalsCount.text = perks > 0 ? $"{perks} perk{(perks == 1 ? "" : "s")}" : $"{goals.done}/{goals.total}";
            goalsCount.style.backgroundColor = perks > 0 ? Theme.Green700 : Theme.Ink100;
            goalsCount.style.color = perks > 0 ? Color.white : Theme.Ink600;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Picking in the world

        /// <summary>Is the pointer over a piece of the HUD (so a click there is not a click in the world)?</summary>
        bool OverHud(Vector2 screen)
        {
            // hidden for a screenshot (HudKeys): the whole window is the world's (its note takes no pointer)
            if (hudHide.Hidden) return false;
            var p = doc.rootVisualElement?.panel;
            if (p == null) return false;
            var at = RuntimePanelUtils.ScreenToPanel(p, new Vector2(screen.x, Screen.height - screen.y));
            var hit = p.Pick(at);
            return hit != null && hit != doc.rootVisualElement;
        }

        void PickInWorld()
        {
            // presses on the world, right-clicks (the orders menu) and double-clicks are sorted out in HudContextMenu.cs; a
            // left click that did not drag the view picks what is under it, and a double click focuses the camera on it
            if (!WorldClick(out var pos, out bool twice)) return;
            var hit = PickWorldAt(pos)?.entity;
            if (hit == null && selected == null) return;
            if (hit != null) Sound(SoundId.click);
            Select(hit, false);
            if (twice && hit != null) CamFocusEntity(hit, false, 1.9f);
        }

        EntityRef hovered;
        float hoverAt;

        /// <summary>A list row's thing marked for a batch picture as the pointer on the row would mark it (HudShotHooks rowpoint:N); null in play.</summary>
        EntityRef shotRowPoint;

        /// <summary>What the pointer is over in the world, picked again every 0.15 s (a vehicle driving under a resting pointer changes it).</summary>
        EntityRef Hovered(GameState s)
        {
            if (Time.unscaledTime < hoverAt) return hovered;
            hoverAt = Time.unscaledTime + 0.15f;
            hovered = null;
            var mouse = Mouse.current;
            var cam = Camera.main;
            if (mouse == null || cam == null) return null;
            var pos = mouse.position.ReadValue();
            if (OverHud(pos) || pos.x < 0 || pos.y < 0 || pos.x > Screen.width || pos.y > Screen.height) return null;
            hovered = PickWorldAt(pos)?.entity;
            return hovered;
        }

        /// <summary>A HUD sound in the ear (a click for a command done or a thing picked), as the original's audio service.</summary>
        void Sound(SoundId id)
        {
            var audio = GetComponent<GameAudio>();
            if (audio != null) audio.Play(id);
        }
    }
}
