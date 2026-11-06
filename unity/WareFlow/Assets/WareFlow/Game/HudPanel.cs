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
    public enum HudTab { overview, contracts, stock, staff, upgrades, performance, goals, schedule }

    /// <summary>
    /// The tabs under the top bar and the operations panel on the right (the original HUD's NavTabs and RightPanel): each
    /// tab opens its page, a second click closes it, and a count shows where something waits for the player. A thing
    /// picked in the world or from a list shows in the panel instead, with a way back to the page. The panel is rebuilt
    /// a few times a second from the view models (Sim/UiModel), never while a mouse button is down, so clicks land.
    /// </summary>
    public sealed partial class Hud
    {
        static readonly (HudTab id, string label, string hint)[] TABS =
        {
            (HudTab.overview, "Overview", "The site's key numbers, what needs attention, docks, forklifts, trucks and shipment tracking"),
            (HudTab.contracts, "Contracts", "Your clients and new contract offers"),
            (HudTab.stock, "Stock", "What is in the racks, what is low, and where pallets are stored"),
            (HudTab.staff, "Staff", "Operators, dock checkers, gate clerks and sorters on each shift, and the site office"),
            (HudTab.upgrades, "Upgrades", "Grow the warehouse, build the sorting area, rent the site office, buy forklifts, docks and racks"),
            (HudTab.performance, "Performance", "Money, on-time record and where time went"),
            (HudTab.goals, "Goals", "Career goals and their rewards"),
            (HudTab.schedule, "Dock schedule", "Booked arrivals you can move to quieter quarter-hours"),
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

        void BuildTabs(VisualElement root)
        {
            var bar = new VisualElement();
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.backgroundColor = new Color(0.06f, 0.075f, 0.095f, 0.92f);
            Ui.Pad(bar, 3, 8);
            foreach (var (id, label, hint) in TABS)
            {
                var t = id;
                // the button and its count side by side (a button's own text is measured only while it has no children)
                var cell = Ui.Row(0);
                cell.style.marginRight = 6;
                var b = Ui.Btn(label, () => OpenTab(t), false, true, hint, 13);
                var badge = Ui.T("", 10, Color.white, true, false);
                badge.style.backgroundColor = Ui.ToneColor(Tone.bad);
                Ui.Round(badge, 7);
                Ui.Pad(badge, 0, 5);
                badge.style.marginLeft = -6;
                badge.style.marginTop = -10;
                badge.style.display = DisplayStyle.None;
                cell.Add(b);
                cell.Add(badge);
                tabButtons[id] = (b, badge);
                bar.Add(cell);
            }
            // level, XP, reputation and building size at the right of the tabs (HudTopBar)
            BuildCareerTracker(bar);
            root.Add(bar);
        }

        void BuildPanel(VisualElement root)
        {
            panel = new VisualElement();
            panel.style.position = Position.Absolute;
            panel.style.right = 10;
            panel.style.top = 84;
            panel.style.bottom = 12;
            panel.style.width = 470;
            panel.style.backgroundColor = Ui.Panel;
            Ui.Round(panel, 8);
            var head = Ui.Row();
            Ui.Pad(head, 8, 12);
            head.style.borderBottomWidth = 1;
            head.style.borderBottomColor = Ui.Line;
            panelBack = Ui.Btn("‹ Back", () =>
            {
                selected = null;
                panelDirty = true;
            });
            panelTitle = Ui.T("", 15, Ui.Ink, true, false);
            Ui.Kids(head, panelBack, Ui.Grow(panelTitle), Ui.Btn("×", ClosePanel, false, true, "Close (Esc)", 14));
            panel.Add(head);
            panelScroll = new ScrollView(ScrollViewMode.Vertical);
            panelScroll.style.flexGrow = 1;
            panelScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            panelBody = new VisualElement();
            Ui.Pad(panelBody, 4, 12);
            panelBody.style.paddingBottom = 16;
            panelScroll.Add(panelBody);
            panel.Add(panelScroll);
            root.Add(panel);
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

        /// <summary>Open a tab's page (a second press on the open tab closes it).</summary>
        public void OpenTab(HudTab t)
        {
            if (tab == t && selected == null) tab = null;
            else tab = t;
            selected = null;
            confirmCancel = null;
            panelDirty = true;
            if (panelScroll != null) panelScroll.scrollOffset = Vector2.zero;
        }

        /// <summary>Open a tab's page whatever is open now (no toggling).</summary>
        public void ShowTab(HudTab t)
        {
            tab = t;
            selected = null;
            panelDirty = true;
        }

        /// <summary>Show a thing in the panel and glide the camera to it.</summary>
        public void Select(EntityRef e, bool focus = true)
        {
            // picking a shipment anywhere makes it the Overview's tracked one (HudPages3)
            if (e != null && e.kind == EntityKind.shipment) TrackShipment(e.id);
            selected = e;
            panelDirty = true;
            if (panelScroll != null) panelScroll.scrollOffset = Vector2.zero;
            if (!focus || e == null) return;
            var s = runner.Net.Active.state;
            var p = Describe.EntityWorldPos(s, GetLayout(s), e);
            if (p != null) Camera.main?.GetComponent<CameraRig>()?.Focus(p.Value.x, p.Value.z);
        }

        /// <summary>Run a command from the panel and say what came of it.</summary>
        void Run(Func<CommandResult> run, string done = null)
        {
            var r = run();
            if (r == null) return;
            if (r.ok) Sound(SoundId.click);
            if (!r.ok) Toast("Not possible", r.message, NotificationSeverity.warning);
            else if (!string.IsNullOrEmpty(done ?? r.message)) Toast(done ?? r.message, "", NotificationSeverity.info);
            panelDirty = true;
        }

        void UpdatePanel()
        {
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.escapeKey.wasPressedThisFrame && !CloseOverlay()) ClosePanel();
                if (kb.gKey.wasPressedThisFrame) OpenTab(HudTab.goals);
                if (kb.bKey.wasPressedThisFrame) OpenTab(HudTab.schedule);
            }
            PickInWorld();
            var s = runner.Net.Active.state;
            // the cutaway opens for something inside that is selected (the original's isInterior)
            var view = runner.GetComponent<WorldView>();
            if (view != null)
            {
                // the cutaway opens for something inside that is selected, and while the guided shift's unload is watched
                view.wantInterior = (selected != null && Describe.IsInterior(s, selected)) || (s.tutorial != null && s.tutorial.active && s.tutorial.step == Tutorial.TUTORIAL_STEP.unload);
                view.selection = selected;
                view.hover = Hovered(s);
            }
            if (Time.unscaledTime >= badgeRefreshAt)
            {
                badgeRefreshAt = Time.unscaledTime + 1f;
                UpdateBadges(s);
            }
            foreach (var kv in tabButtons) kv.Value.button.style.backgroundColor = tab == kv.Key && selected == null ? Ui.Blue : Ui.ButtonBg;
            bool open = tab != null || selected != null;
            panel.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            if (!open) return;
            if (!panelDirty && Time.unscaledTime < panelRefreshAt) return;
            // never between a press and its release: the button pressed would be gone before its click
            var mouse = Mouse.current;
            if (mouse != null && (mouse.leftButton.isPressed || mouse.rightButton.isPressed)) return;
            panelDirty = false;
            panelRefreshAt = Time.unscaledTime + 0.4f;
            var offset = panelScroll.scrollOffset;
            panelBody.Clear();
            panelBack.style.display = selected != null && tab != null ? DisplayStyle.Flex : DisplayStyle.None;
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
                Ui.Add(panelBody, $"This page could not be drawn: {e.Message}", 12, Ui.ToneColor(Tone.bad));
                Debug.LogException(e);
            }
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
                badge.style.backgroundColor = Ui.ToneColor(alarm ? Tone.bad : Tone.info);
            }
            Set(HudTab.contracts, offers + unhappy, unhappy > 0);
            Set(HudTab.stock, low, true);
            Set(HudTab.staff, staff, true);
            Set(HudTab.upgrades, upgrades, false);
            Set(HudTab.goals, 0, false);
            tabButtons[HudTab.goals].button.text = $"Goals {goals.done}/{goals.total}";
        }

        // -------------------------------------------------------------------------------------------------------------
        // Picking in the world

        /// <summary>Is the pointer over a piece of the HUD (so a click there is not a click in the world)?</summary>
        bool OverHud(Vector2 screen)
        {
            var p = doc.rootVisualElement?.panel;
            if (p == null) return false;
            var at = RuntimePanelUtils.ScreenToPanel(p, new Vector2(screen.x, Screen.height - screen.y));
            var hit = p.Pick(at);
            return hit != null && hit != doc.rootVisualElement;
        }

        void PickInWorld()
        {
            var mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame) return;
            var pos = mouse.position.ReadValue();
            if (OverHud(pos)) return;
            var cam = Camera.main;
            if (cam == null) return;
            var s = runner.Net.Active.state;
            var L = GetLayout(s);
            var at = Picking.PlanPoint(cam.ScreenPointToRay(pos), L);
            if (at == null) return;
            var hit = Picking.Pick(s, L, at.Value);
            if (hit == null && selected == null) return;
            if (hit != null) Sound(SoundId.click);
            Select(hit, false);
        }

        EntityRef hovered;
        float hoverAt;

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
            var L = GetLayout(s);
            var at = Picking.PlanPoint(cam.ScreenPointToRay(pos), L);
            hovered = at != null ? Picking.Pick(s, L, at.Value) : null;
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
