using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// What comes up over the game (the original Overlays, LeftStack's EventCards and DayReportCard, Milestones, Toasts
    /// and Goals): the game over dialog with Main menu and Start over, the controls help (H), a card for every open
    /// decision with its timer, fold, Show link, options, hints and countdown, the new level and grown warehouse cards,
    /// the end-of-day report, the notices with their icon, timer, dismiss and action button, and the Goals tab's full
    /// list with the achievements. The cards join the left column (HudTutorial) in the original's order: decisions,
    /// milestone, the guided shift, the day report, then the notices.
    /// </summary>
    public sealed partial class Hud
    {
        // ------------------------------------------------------------------------------------------------- state

        VisualElement overlayLayer, modalBackdrop, modalBox;
        string modalSig = "";
        bool helpOpen;
        int helpToggledFrame = -1;
        /// <summary>Every slot holds a career: Start over asks before it replaces this one.</summary>
        bool overConfirmReplace;
        Label pingLabel;
        float pingUntil;

        VisualElement decisionsBox, milestoneBox, reportBox;
        string decisionSig;
        /// <summary>Decision cards the player folded to their title and timer (still counting down; not saved).</summary>
        readonly List<string> foldedEvents = new List<string>();
        readonly List<OvDecision> decisionRefs = new List<OvDecision>();
        float decisionTextAt;

        /// <summary>The career the cards below watch: another one (a new game, a load) is a new session, and what it had reached is not news.</summary>
        Network watchedNet;
        int seenLevel, seenDay = -1;
        readonly Dictionary<string, int> seenSizes = new Dictionary<string, int>();
        readonly List<OvMilestone> milestoneQueue = new List<OvMilestone>();
        string milestoneShown = "";
        int? reportDay;
        int reportShown = -1;
        Label reportXpText;
        VisualElement reportXpBar;
        double reportXpAmount;
        string reportXpSig;
        /// <summary>
        /// Every site's penalties by day and kind, as their ledger lines arrive (the ledger keeps only 80 lines and the day
        /// records only the total), so the day report can say what its penalties were for; and that breakdown for the
        /// last day closed, taken when it closed.
        /// </summary>
        readonly PenaltyTally penaltyTally = new PenaltyTally();
        /// <summary>
        /// Every site's purchases and rewards today, as their ledger lines arrive (neither has a day total, and the ledger keeps
        /// only 80 lines), for the Finances section (FinanceViews.Today).
        /// </summary>
        readonly MoneyTally moneyTally = new MoneyTally();
        List<PenaltyPart> reportPenalties;
        int reportPenaltiesDay = -1;

        readonly List<(VisualElement fill, float start, float life)> toastTimers = new List<(VisualElement, float, float)>();

        sealed class OvDecision
        {
            public string id;
            public Label timer;
            public VisualElement fill;
            public readonly List<(EventOption o, Button b, Label hint)> options = new List<(EventOption, Button, Label)>();
        }

        sealed class OvMilestone
        {
            public string key;
            public string badge;
            public string eyebrow;
            public string title;
            public List<string> lines;
            /// <summary>The tab worth opening next.</summary>
            public HudTab open;
            public string openLabel;
        }

        // ------------------------------------------------------------------------------------------------- building

        void BuildOverlays(VisualElement root)
        {
            // the cards join the left column: decisions first, then a milestone, the guided shift's card, the day report, the notices
            var stack = leftStack ?? root;
            decisionsBox = new VisualElement { name = "Decisions", pickingMode = PickingMode.Ignore };
            milestoneBox = new VisualElement { name = "Milestone", pickingMode = PickingMode.Ignore };
            reportBox = new VisualElement { name = "Day report", pickingMode = PickingMode.Ignore };
            stack.Insert(0, decisionsBox);
            stack.Insert(1, milestoneBox);
            int at = toasts != null && toasts.parent == stack ? stack.IndexOf(toasts) : stack.childCount;
            stack.Insert(at, reportBox);
            // the advisor's card, after a milestone (round 5: HudHandbook)
            BuildAdvisor(stack);

            overlayLayer = new VisualElement { name = "Overlays", pickingMode = PickingMode.Ignore };
            OvFill(overlayLayer);
            // Overlays.module.css .backdrop: the world dimmed in ink, 24 px clear of the edges
            modalBackdrop = new VisualElement { name = "Dialog" };
            OvFill(modalBackdrop);
            modalBackdrop.style.backgroundColor = Theme.Scrim;
            modalBackdrop.style.alignItems = Align.Center;
            modalBackdrop.style.justifyContent = Justify.Center;
            Ui.Pad(modalBackdrop, 24, 24);
            modalBackdrop.style.display = DisplayStyle.None;
            // a click beside the help closes it (the game over dialog closes only by its buttons)
            modalBackdrop.RegisterCallback<PointerDownEvent>(e =>
            {
                if (ReferenceEquals(e.target, modalBackdrop) && helpOpen && !(runner.Net?.GameOver ?? false)) helpOpen = false;
            });
            // .dialog: white, the hairline for its shadow, the extra-large radius; it scrolls inside itself when the window is short
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            OvModalScroll = scroll;
            scroll.style.maxHeight = Length.Percent(92);
            scroll.style.maxWidth = Length.Percent(100);
            scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            scroll.style.backgroundColor = Theme.Paper;
            Theme.Border(scroll, Theme.Hairline);
            Ui.Round(scroll, Theme.RadiusXl);
            scroll.style.overflow = Overflow.Hidden;
            StyleOv.ThinScroller(scroll, 12);
            modalBox = new VisualElement();
            modalBox.style.paddingTop = 20;
            modalBox.style.paddingBottom = 22;
            modalBox.style.paddingLeft = 24;
            modalBox.style.paddingRight = 24;
            scroll.Add(modalBox);
            modalBackdrop.Add(scroll);
            overlayLayer.Add(modalBackdrop);
            // a decision's answer over the button pressed (ContextMenu.module.css .ping)
            pingLabel = StyleOv.T("", Theme.FsMeta, Theme.Paper, 600, false);
            pingLabel.pickingMode = PickingMode.Ignore;
            pingLabel.style.position = Position.Absolute;
            pingLabel.style.maxWidth = 320;
            pingLabel.style.whiteSpace = WhiteSpace.Normal;
            Ui.Round(pingLabel, 9);
            Ui.Pad(pingLabel, 6, 10);
            pingLabel.style.translate = new Translate(Length.Percent(-50), Length.Percent(-100));
            pingLabel.style.display = DisplayStyle.None;
            overlayLayer.Add(pingLabel);
            root.Add(overlayLayer);
            // the career not being saved, over the passing notices (HudSaveNotice)
            BuildSaveNotice(root);
        }

        /// <summary>The white dialog that scrolls (Overlays' .dialog), for its width.</summary>
        ScrollView OvModalScroll;

        /// <summary>A dialog's width (.dialog 780 px, the game over 440): on the white box, so a scrollbar takes its room inside it.</summary>
        void OvDialogWidth(float w)
        {
            modalBox.style.width = StyleKeyword.Auto;
            if (OvModalScroll != null) OvModalScroll.style.width = w;
            else modalBox.style.width = w;
        }

        static void OvFill(VisualElement e)
        {
            e.style.position = Position.Absolute;
            e.style.left = 0;
            e.style.top = 0;
            e.style.right = 0;
            e.style.bottom = 0;
        }

        // ------------------------------------------------------------------------------------------------- each frame

        void UpdateOverlays(GameState s)
        {
            if (overlayLayer == null || runner?.Net == null) return;
            var net = runner.Net;
            if (net != watchedNet) Watch(net);
            // each site's new penalty lines, before the day report looks for a day that has closed (no allocation when there are none)
            foreach (var sim in net.sites.Values)
            {
                penaltyTally.Watch(sim.state);
                moneyTally.Watch(sim.state);
            }
            bool playing = !runner.InTitle;
            WatchMilestones(net, playing);
            WatchDayReport(net, playing);
            UpdateModal(s, net, playing);
            UpdateDecisions(s, playing);
            // the guided shift's express order on its way, then its payday (HudFirstOrder)
            UpdateFirstOrder(s, playing);
            // the advisor's next tip (round 5: HudHandbook)
            UpdateAdvisor(s, net, playing);
            UpdateToastTimers();
            UpdateSaveNotice();
            if (pingLabel.style.display == DisplayStyle.Flex && Time.unscaledTime >= pingUntil) pingLabel.style.display = DisplayStyle.None;
        }

        /// <summary>Another career on screen: its old days, levels and sizes are not news, and nothing from the last one carries over.</summary>
        void Watch(Network net)
        {
            watchedNet = net;
            seenLevel = net.progress.level;
            seenSizes.Clear();
            foreach (var sim in net.sites.Values) seenSizes[sim.state.siteId] = sim.state.building?.size ?? 0;
            seenDay = OvLastDay(net);
            milestoneQueue.Clear();
            milestoneShown = "";
            milestoneBox.Clear();
            reportDay = null;
            reportShown = -1;
            reportBox.Clear();
            // (seeded again from each site's ledger at the next look)
            penaltyTally.Clear();
            moneyTally.Clear();
            reportPenalties = null;
            reportPenaltiesDay = -1;
            foldedEvents.Clear();
            decisionSig = null;
            overConfirmReplace = false;
            helpOpen = false;
        }

        /// <summary>Newest day on record at any site (DayReports.LastRecordedDay, without a list each frame).</summary>
        static int OvLastDay(Network net)
        {
            int day = -1;
            foreach (var sim in net.sites.Values)
            {
                var last = sim.state.economy.days.Last();
                day = Math.Max(day, last != null ? last.day : -1);
            }
            return day;
        }

        static bool OvMouseHeld()
        {
            var m = Mouse.current;
            return m != null && (m.leftButton.isPressed || m.rightButton.isPressed);
        }

        // ------------------------------------------------------------------------------------------------- small pieces

        /// <summary>A decision's badge (LeftStack's .badge): the information, warning or critical icon on its tone's tint.</summary>
        static VisualElement OvSevIcon(NotificationSeverity sev) => StyleOv.CardBadge(sev);

        /// <summary>A check in a circle (a goal done, an achievement earned: Goals' .mark, green 600).</summary>
        static VisualElement OvCircleCheck(Color c, float size) => StyleOv.Icon(StyleOv.Glyph.circleCheck, size, c);

        /// <summary>A padlock (a locked goal).</summary>
        static VisualElement OvLock(Color c, float size) => StyleOv.Icon(StyleOv.Glyph.lockIcon, size, c);

        /// <summary>A ring, with a filled centre while there is progress (Goals' .ring: ink 200; .ringActive: blue 600).</summary>
        static VisualElement OvRing(bool active, float size = 14)
        {
            var r = new VisualElement();
            r.style.width = size;
            r.style.height = size;
            r.style.flexShrink = 0;
            Theme.Border(r, active ? Theme.Blue600 : Theme.Ink200, 2);
            Ui.Round(r, size / 2);
            r.style.alignItems = Align.Center;
            r.style.justifyContent = Justify.Center;
            if (active)
            {
                var dot = new VisualElement();
                dot.style.width = 6;
                dot.style.height = 6;
                dot.style.backgroundColor = Theme.Blue600;
                Ui.Round(dot, 3);
                r.Add(dot);
            }
            return r;
        }

        /// <summary>A text button that reads as a link (LeftStack's .link, Toasts' .view: bold blue at the meta size).</summary>
        static Button OvLink(string text, Action onClick, string tooltip = null, Color? color = null, int size = Theme.FsMeta) => StyleOv.Link(text, onClick, tooltip, color, size);

        /// <summary>A button without a fill (primitives' .btn-ghost), small.</summary>
        static Button OvGhost(string text, Action onClick, string tooltip = null) => StyleOv.Btn(text, onClick, StyleOv.Kind.ghost, true, true, tooltip);

        /// <summary>A card in the left column (LeftStack's .card), with an edge in its tone (.event, .report).</summary>
        static VisualElement OvCard(Color edge) => StyleOv.Card(edge);

        /// <summary>A card's head row (LeftStack's .cardHead): a badge, the eyebrow in capitals, and what goes at the right.</summary>
        static VisualElement OvHead(VisualElement badge, string eyebrow, int size, Color eyebrowColor, float gap, params VisualElement[] tail)
        {
            var head = Ui.Row(gap);
            Ui.Kids(head, badge, StyleOv.Eyebrow(eyebrow, size, eyebrowColor));
            Ui.Kids(head, tail);
            return head;
        }

        /// <summary>A milestone's badge (Milestones' .badge): white on blue 600, 30 px, radius 9.</summary>
        static VisualElement OvBadge(string text, float size = 30)
        {
            var b = new VisualElement();
            b.style.width = size;
            b.style.height = size;
            b.style.flexShrink = 0;
            b.style.backgroundColor = Theme.Blue600;
            Ui.Round(b, 9);
            b.style.alignItems = Align.Center;
            b.style.justifyContent = Justify.Center;
            var t = StyleOv.T(text, Theme.FsSub, Theme.Paper, 700, false);
            t.style.unityTextAlign = TextAnchor.MiddleCenter;
            b.Add(t);
            return b;
        }

        /// <summary>The day report's badge (LeftStack's .report .badge): a calendar with a clock on its tone's tint.</summary>
        static VisualElement OvCalendar(Tone tone)
        {
            Color wash = tone == Tone.bad ? Theme.Red100 : tone == Tone.warn ? Theme.Amber100 : Theme.Green100;
            Color ink = tone == Tone.bad ? Theme.Red700 : tone == Tone.warn ? Theme.Amber700 : Theme.Green700;
            return StyleOv.Badge(StyleOv.Glyph.calendarClock, wash, ink, 24, 15, 7);
        }

        // ------------------------------------------------------------------------------------------------- dialogs

        /// <summary>Open or close the controls help (H or ?); twice in one frame counts once.</summary>
        public void ToggleHelp()
        {
            if (helpToggledFrame == Time.frameCount) return;
            helpToggledFrame = Time.frameCount;
            helpOpen = !helpOpen;
        }

        public void OpenHelp() => helpOpen = true;

        public bool HelpOpen => helpOpen;

        /// <summary>A dialog stands over the game (help, or the game over dialog).</summary>
        public bool OverlayOpen => helpOpen || ProfileOverlayOpen || (runner?.Net != null && runner.Net.GameOver && !runner.InTitle);

        /// <summary>Esc: close the controls help; the game over dialog keeps it from doing anything else. False when no dialog is open.</summary>
        public bool CloseOverlay()
        {
            if (runner?.Net != null && runner.Net.GameOver && !runner.InTitle) return true;
            // Settings over the game, the account menu or the profile editor (HudProfile)
            if (CloseProfileOverlay()) return true;
            if (!helpOpen) return false;
            helpOpen = false;
            return true;
        }

        void UpdateModal(GameState s, Network net, bool playing)
        {
            bool over = playing && net.GameOver;
            if (!over) overConfirmReplace = false;
            if (over) helpOpen = false;
            // (H and ? open and close it from HudKeys, as Settings → Controls binds them)
            if (!playing) helpOpen = false;
            bool tutorialActive = s.tutorial != null && s.tutorial.active;
            string want = over ? $"over|{overConfirmReplace}|{runner.Slot}" : helpOpen ? $"help|{tutorialActive}|{HelpSig()}" : "";
            if (want == modalSig) return;
            modalSig = want;
            modalBox.Clear();
            modalBackdrop.style.display = want == "" ? DisplayStyle.None : DisplayStyle.Flex;
            if (over) BuildGameOver(modalBox, s, net);
            else if (helpOpen) BuildHelp(modalBox, tutorialActive);
        }

        // --- game over (the original GameOverOverlay)

        void BuildGameOver(VisualElement c, GameState s, Network net)
        {
            OvDialogWidth(440);
            // .head: the alert in red 500 beside the title (extra bold at the dialog size)
            var head = Ui.Row(8);
            head.style.marginBottom = 12;
            Ui.Kids(head, StyleOv.Icon(StyleOv.Glyph.circleAlert, 20, Theme.Red500), StyleOv.T("Operations suspended", Theme.FsH1, Theme.Ink900, 800, false));
            c.Add(head);
            int day = s.day;
            int shipments = s.progress.shipmentsCompleted;
            // the company's revenue: every site, like the shipment count (cash and progress are shared, revenue is kept per site)
            double revenue = 0;
            foreach (var st in net.States) revenue += st.economy.revenueTotal;
            revenue = JsMath.Round(revenue);
            var p = OvTip($"WareFlow ran past its credit line and the bank has frozen the account. You kept the doors open for {day} day{(day == 1 ? "" : "s")}, completed {shipments} shipments and earned {Format.FmtMoney(revenue)} in revenue.");
            p.style.marginTop = 0;
            c.Add(p);
            if (overConfirmReplace) c.Add(OvTip($"All {SAVE.slots} save slots are in use. Starting over here replaces this career in slot {GameOverSlot()}; to replace another one, go to the main menu."));
            // the buttons at the medium size, 8 px apart, at the right
            var foot = Ui.Row(8);
            foot.style.justifyContent = Justify.FlexEnd;
            foot.style.marginTop = 16;
            Ui.Kids(foot, StyleOv.Btn("Main menu", GameOverMainMenu, StyleOv.Kind.secondary, false));
            // a practice run has no slot of its own (the one kept is the career it came from): it goes back to that career instead
            if (runner.Practice) Ui.Kids(foot, StyleOv.Btn("Back to my career", PracticeBackToCareer, StyleOv.Kind.primary, false));
            else if (overConfirmReplace)
                Ui.Kids(foot, StyleOv.Btn("Keep it", () => overConfirmReplace = false, StyleOv.Kind.ghost, false), StyleOv.Btn("Replace and start over", GameOverReplace, StyleOv.Kind.danger, false));
            else Ui.Kids(foot, StyleOv.Btn("Start over", GameOverStartOver, StyleOv.Kind.primary, false));
            c.Add(foot);
        }

        /// <summary>The slot this career is in (slot 1 when nothing is saved, as the original's active slot).</summary>
        int GameOverSlot() => runner.Slot > 0 ? runner.Slot : 1;

        /// <summary>The bankrupt career keeps its last playable save: a new game takes a free slot, like New game on the title screen.</summary>
        void GameOverStartOver()
        {
            int slot = runner.noSave ? GameOverSlot() : runner.FreeSlot();
            if (slot == 0)
            {
                overConfirmReplace = true;
                return;
            }
            runner.StartNew(false, slot);
        }

        void GameOverReplace()
        {
            overConfirmReplace = false;
            runner.StartNew(false, GameOverSlot());
        }

        void GameOverMainMenu()
        {
            overConfirmReplace = false;
            runner.OpenTitle();
        }

        // --- controls help (the original HelpOverlay, with this game's own controls: the camera's in CameraRig, the
        // clicks' in HudContextMenu and HudPanel, the keys' in HudKeys, HudTopBar and GameRunner, touch's in HudControls)

        static readonly (string k, string v)[] HELP_MOUSE =
        {
            ("Left click", "Select a truck, forklift, person, pallet, dock, slot or the warehouse"),
            ("Right click", "Give the selected unit an order (or open an object’s actions)"),
            ("Left drag", "Pan the camera"),
            ("Middle drag", "Rotate freely (snaps to 90° on release)"),
            ("Wheel", "Zoom towards the pointer"),
            ("Double click", "Focus the camera on an object"),
            ("Window edge", "Pan, with Edge scrolling on (Settings → World)"),
        };

        static readonly (string k, string v)[] HELP_TOUCH =
        {
            ("Tap", "Select"),
            ("One-finger drag", "Pan"),
            ("Pinch", "Zoom around the fingers"),
            ("Two-finger twist", "Rotate (snaps to 90° when you let go)"),
            ("Two-finger drag", "Pan"),
            ("Long press (½ s)", "Orders menu at that point, like a right-click"),
            ("Double tap", "Focus the camera on an object"),
        };

        static readonly (string k, string v)[] HELP_ORDERS =
        {
            ("Truck selected", "Right-click a dock to assign it, a staging bay to park, the gate to depart; its panel also holds or prioritises it. Turning it away or sending it off short asks you to press again"),
            ("Forklift selected", "Right-click a pallet to pick it up, a rack slot to store, a dock to deliver, a truck at its door to unload or load, a charger to charge, the floor to drive there"),
            ("Pallet selected", "Use “Pick up with FL-xx” to send the nearest free forklift"),
            ("Dock selected", "Its panel sets what the door handles, repairs it, assigns a waiting truck or fits a conveyor to the sorting area"),
            ("Yard tractor selected", "Right-click a dock to send it to wait beside that door"),
        };

        /// <summary>A key that goes by where it sits (pan, rotate), named as the player's layout prints it (as the camera toolbar names Q and E).</summary>
        static string HelpKeyAt(Func<Keyboard, UnityEngine.InputSystem.Controls.KeyControl> key, string us)
        {
            var kb = Keyboard.current;
            string name = kb != null ? key(kb)?.displayName : null;
            return string.IsNullOrEmpty(name) ? us : name.Length == 1 ? name.ToUpperInvariant() : name;
        }

        /// <summary>
        /// The keyboard list, as HudKeys, HudTopBar and GameRunner read the keys: the lettered shortcuts as the player has
        /// bound them (Settings → Controls, Keybinds.Cap), the keys that go by position as the layout prints them, a line
        /// for any shortcut this layout puts on one of those keys (it does not fire there), the debug panel's key while
        /// developer tools are on, and the window keys where there is a window to manage (the original's DESKTOP_KEYS;
        /// WindowState takes F11 and Alt+Enter).
        /// </summary>
        List<(string[] keys, string v)> OvHelpKeys()
        {
            string K(string id) => Keybinds.Cap(id);
            // a new shortcut whose key another one had first (moved there before it came) has no working key: a dash, and a
            // line below says which
            string N(string id) => Keybinds.CapIfFires(id) ?? "–";
            // Shift goes back only on a letter with a capital (HudKeys.Shortcut): Shift on a digit or a symbol types another
            // character, and a symbol typed with Shift always goes forward
            string next = Keybinds.BoundKey("nextIssue", Keybinds.Current);
            string back = next != null && next.Length == 1 && char.IsLetter(next[0]) && char.ToUpperInvariant(next[0]) != next[0] ? $" (Shift+{K("nextIssue")} back)" : "";
            var rows = new List<(string[] keys, string v)>
            {
                (new[] { "Space" }, "Pause / resume"),
                (new[] { "1", "2", "3", "4" }, $"Speed: key 1 is 1×, 2 is 2×, 3 is 4×, 4 is 8× (4× and 8× slow to {Network.FAST_FORWARD_DECISION_SPEED}× for decisions); the number pad's 1, 2, 4 and 8 too"),
                (new[] { K("focus") }, "Focus selected (press twice to follow, again to stop)"),
                (new[] { "Esc" }, "Close a menu or this help, take back an order waiting to be confirmed, stop following, deselect, then close the open page; with nothing left to close, open the menu under your profile (Save now, Main menu, Settings)"),
                (new[] { "Tab" }, "Cycle trucks and forklifts (Shift+Tab back)"),
                (new[] { K("nextIssue") }, $"Next thing that needs attention{back}"),
                // by the character typed (HudKeys.Shortcut), wherever the layout puts it
                (new[] { "[", "]" }, "Previous / next site"),
                (new[] { N("tabOverview"), N("tabContracts"), N("tabStock"), N("tabStaff"), N("tabUpgrades"), N("tabPerformance") }, "The Overview, Contracts, Stock, Staff, Upgrades and Performance tabs, in that order (again to close)"),
                (new[] { K("goals") }, "Goals and achievements (again to close)"),
                (new[] { K("schedule") }, "Dock schedule (again to close)"),
                (new[] { N("lastReport") }, "The last day report again, after its card is closed (again to close)"),
                (new[] { K("page") }, "Close the open page, or open the last one again"),
                (new[] { HelpKeyAt(k => k.wKey, "W"), HelpKeyAt(k => k.aKey, "A"), HelpKeyAt(k => k.sKey, "S"), HelpKeyAt(k => k.dKey, "D") }, "Pan (arrow keys too)"),
                (new[] { HelpKeyAt(k => k.qKey, "Q"), HelpKeyAt(k => k.eKey, "E") }, "Rotate 90°"),
                (new[] { "+", "−" }, "Zoom"),
                (new[] { K("reset") }, "Reset camera"),
                (new[] { K("overview") }, "Whole-site view"),
                (new[] { K("operations") }, "Operations view: docks, racks and sorting with the roof lifted (again to go back)"),
                (new[] { K("roof") }, "Roof: auto / open / closed"),
                (new[] { K("labels") }, "Labels: smart / all / off"),
                // appended to the shortcuts last (Keybinds), so it can be left without a key of its own: a dash then, as the tab keys
                (new[] { N("hideHud") }, "Hide the HUD for a screenshot; again or Esc shows it, and so do a decision, a dialog or a key that opens a page (the camera's keys, Space and the speeds work with it hidden)"),
                (new[] { K("search") }, "Search"),
                (new[] { K("help"), "?" }, "This help (the keys can be changed in Settings → Controls)"),
            };
            // a shortcut whose key this layout puts on a pan, rotate or speed key does not fire from it (Dvorak's O on
            // the S key, Colemak's R and F on S and E): said here, so the list above stays true
            var clash = new List<string>();
            foreach (var def in Keybinds.SHORTCUTS)
                if (Keybinds.OnPositionalKey(Keybinds.BoundKey(def.id, Keybinds.Current))) clash.Add(K(def.id));
            if (clash.Count > 0)
                rows.Add((clash.ToArray(), clash.Count == 1
                    ? "On this keyboard this key pans, rotates or sets the speed, so its shortcut does not fire from it: move the shortcut in Settings → Controls"
                    : "On this keyboard these keys pan, rotate or set the speed, so their shortcuts do not fire from them: move the shortcuts in Settings → Controls"));
            // a shortcut that came after a key had been moved onto its default one: that key does the other, so this has none
            foreach (var def in Keybinds.SHORTCUTS)
            {
                if (Keybinds.Fires(def.id)) continue;
                string key = Keybinds.BoundKey(def.id, Keybinds.Current);
                var first = Keybinds.DefOf(Keybinds.UsedBy(key, Keybinds.Current));
                rows.Add((new[] { K(def.id) }, $"Does “{HelpShort(first.label)}”, which comes first, so “{HelpShort(def.label)}” has no key of its own: give it one in Settings → Controls"));
            }
            if (DevToolsOn) rows.Add((new[] { "`" }, "Debug panel (with developer tools on)"));
            rows.Add((new[] { "F5" }, $"Save now (the game also saves by itself every {Js.S(SAVE.autosaveSeconds)} seconds)"));
            if (WindowState.Available) rows.Add((new[] { "F11" }, "Fullscreen (Alt+Enter too)"));
            return rows;
        }

        /// <summary>A shortcut's label without its note in brackets ("Staff tab (again to close)" → "Staff tab").</summary>
        static string HelpShort(string label)
        {
            int cut = label.IndexOf(" (", StringComparison.Ordinal);
            return cut > 0 ? label.Substring(0, cut) : label;
        }

        /// <summary>What the help shows that can change while it is open: the keys as bound and printed, and the list it puts first.</summary>
        string HelpSig()
        {
            var sb = new StringBuilder();
            foreach (var (keys, _) in OvHelpKeys()) sb.Append(string.Join(" ", keys)).Append('|');
            // the Handbook's page and topic (round 5: HudHandbook)
            sb.Append(HandbookSig()).Append('|');
            return sb.Append(Touchscreen.current != null).ToString();
        }

        void BuildHelp(VisualElement c, bool tutorialActive)
        {
            // the help's second page, the Handbook (round 5: HudHandbook)
            if (helpPage == HELP_HANDBOOK)
            {
                BuildHandbook(c);
                return;
            }
            OvDialogWidth(780);
            // .head: the title extra bold at the dialog size, the close at the right on its pale face
            var head = Ui.Row(8);
            head.style.marginBottom = 12;
            var close = StyleOv.IconBtn(StyleOv.Glyph.x, () => helpOpen = false, "Close help", 32, 16, 9, true);
            Ui.Kids(head, Ui.Grow(StyleOv.T("Controls", Theme.FsH1, Theme.Ink900, 800, false)), HelpPages(), close);
            c.Add(head);
            // .cols: two columns, 24 px apart
            var cols = Ui.Row(24, false);
            var left = new VisualElement();
            var right = new VisualElement();
            foreach (var col in new[] { left, right })
            {
                col.style.flexGrow = 1;
                col.style.flexShrink = 1;
                col.style.flexBasis = 0;
                col.style.minWidth = 0;
            }
            Ui.Kids(cols, left, right);
            c.Add(cols);

            void Named(StyleOv.Glyph icon, string heading, (string k, string v)[] rows)
            {
                HelpHeading(left, icon, heading);
                var list = OvHelpList(left);
                foreach (var (k, v) in rows) HelpRow(list, StyleOv.T(k, Theme.FsMeta, Theme.Ink900, 700), v);
            }
            // touch first on a touchscreen, after the mouse otherwise (as the original's hasTouch)
            bool touchFirst = Touchscreen.current != null;
            if (touchFirst) Named(StyleOv.Glyph.hand, "Touch", HELP_TOUCH);
            Named(StyleOv.Glyph.mouse, "Mouse", HELP_MOUSE);
            if (!touchFirst) Named(StyleOv.Glyph.hand, "Touch", HELP_TOUCH);
            Named(StyleOv.Glyph.target, "Orders", HELP_ORDERS);

            HelpHeading(right, StyleOv.Glyph.keyboard, "Keyboard");
            var keyboard = OvHelpList(right);
            foreach (var (keys, v) in OvHelpKeys())
            {
                var caps = Ui.Row(0);
                caps.style.flexWrap = Wrap.Wrap;
                foreach (var key in keys) caps.Add(StyleOv.Kbd(key));
                HelpRow(keyboard, caps, v);
            }
            var tip = OvTip(tutorialActive
                ? "The guided shift is running: its card sits on the left and walks you through each part of the game; Skip ends it."
                : "Replay the guided shift with New game on the main menu.");
            // 14 px under the list, as the original's margins fold together (the list keeps 10 of them)
            tip.style.marginTop = 4;
            right.Add(tip);

            c.Add(OvTip($"Goal: keep shipments on time and the cash flowing. The tabs along the top open each part of the business: {HelpTabNames()}; click the tab again, or press Esc, to close it. The work comes from the clients you sign in the Contracts tab: check the rush-hour workload before you accept, and keep each client’s on-time share above what they agreed or they walk away. Late orders cost penalties and reputation, and a full warehouse stops inbound unloading. You start in a small unit that only takes vans: with the level and reputation for it, grow it (Upgrades → Warehouse size) into a warehouse for lorries, then a distribution centre for artics, and the bigger contracts follow."));
        }

        /// <summary>
        /// The tabs' names as the strip under the top bar shows them, in its order (TABS): "Overview, Contracts, Stock, Staff,
        /// Upgrades, Performance, Goals and Dock schedule", for the help's paragraph.
        /// </summary>
        static string HelpTabNames()
        {
            var names = new List<string>();
            foreach (var (_, label, _) in TABS) names.Add(label);
            return names.Count > 1 ? $"{string.Join(", ", names.GetRange(0, names.Count - 1))} and {names[names.Count - 1]}" : string.Join("", names);
        }

        /// <summary>Overlays' .tip: a pale blue box of dark blue text at the body size.</summary>
        static Label OvTip(string text)
        {
            var t = StyleOv.T(text, Theme.FsBody, Theme.Blue800);
            t.style.backgroundColor = Theme.Blue50;
            Ui.Round(t, 12);
            t.style.paddingTop = 12;
            t.style.paddingBottom = 12;
            t.style.paddingLeft = 14;
            t.style.paddingRight = 14;
            t.style.marginTop = 14;
            return t;
        }

        /// <summary>Overlays' .cols h3: an icon and the heading in spaced blue capitals at the meta size.</summary>
        static void HelpHeading(VisualElement c, StyleOv.Glyph icon, string text)
        {
            var h = Ui.Row(7);
            h.style.marginTop = 8;
            h.style.marginBottom = 6;
            var t = StyleOv.T(text.ToUpperInvariant(), Theme.FsMeta, Theme.Blue600, 700, false);
            t.style.letterSpacing = Theme.FsMeta * 0.08f;
            Ui.Kids(h, StyleOv.Icon(icon, 15, Theme.Blue600), t);
            c.Add(h);
        }

        /// <summary>Overlays' .list: the rows of one heading, 10 px of room under them.</summary>
        static VisualElement OvHelpList(VisualElement c)
        {
            var l = new VisualElement();
            l.style.marginBottom = 10;
            c.Add(l);
            return l;
        }

        /// <summary>A row of .list: the key (112 px, bold ink) and what it does (mid ink), a light line under it; beside a row
        /// of keys the text drops to the keys' baseline.</summary>
        static void HelpRow(VisualElement c, VisualElement key, string text)
        {
            var r = Ui.Row(10, false);
            r.style.paddingTop = 6;
            r.style.paddingBottom = 6;
            r.style.borderBottomWidth = 1;
            r.style.borderBottomColor = Theme.Ink100;
            key.style.width = 112;
            key.style.flexShrink = 0;
            var what = StyleOv.T(text, Theme.FsMeta, Theme.Ink600);
            if (!(key is Label)) what.style.marginTop = 2;
            Ui.Kids(r, key, Ui.Grow(what));
            c.Add(r);
        }

        // ------------------------------------------------------------------------------------------------- decisions

        /// <summary>The answer to a decision, over the button pressed (the card goes once it is decided).</summary>
        void OvPing(Vector2 at, string text, bool ok)
        {
            if (pingLabel == null || string.IsNullOrEmpty(text)) return;
            pingLabel.text = text;
            // .pingOk ink 900, .pingFail red 700
            pingLabel.style.backgroundColor = ok ? Theme.Ink900 : Theme.Red700;
            float w = overlayLayer.resolvedStyle.width;
            pingLabel.style.left = float.IsNaN(w) || w <= 24 ? at.x : Mathf.Clamp(at.x, 12, w - 12);
            pingLabel.style.top = at.y - 12;
            pingLabel.style.display = DisplayStyle.Flex;
            // a longer answer stays up long enough to read
            pingUntil = Time.unscaledTime + Mathf.Max(ok ? 1.7f : 2.6f, text.Length * 0.04f);
        }

        void UpdateDecisions(GameState s, bool playing)
        {
            if (decisionsBox == null || !playing) return;
            double credit = Helpers.CreditLeft(s);
            // rebuilt when a decision comes or goes, is folded, or an option is barred or freed by the credit line
            var sb = new StringBuilder();
            foreach (var e in s.events)
            {
                if (e.resolved) continue;
                sb.Append(e.id).Append(foldedEvents.Contains(e.id) ? '+' : '-').Append(e.entity?.id);
                foreach (var o in e.options) sb.Append(o.id).Append(OvWhy(o, credit) != null ? 'x' : 'o');
                sb.Append('|');
            }
            string sig = sb.ToString();
            if (sig != decisionSig && !OvMouseHeld())
            {
                decisionSig = sig;
                decisionsBox.Clear();
                decisionRefs.Clear();
                foreach (var e in s.events)
                    if (!e.resolved) decisionsBox.Add(DecisionCard(e, credit));
            }
            // the timers count sim seconds; the label shows the real ones at the speed the clock runs while it waits
            foreach (var d in decisionRefs)
            {
                var e = s.events.FindFirst(x => x.id == d.id);
                if (e == null) continue;
                double leftSec = Math.Max(0, Math.Ceiling(e.expiresAt - s.time));
                double share = Math.Max(0, (e.expiresAt - s.time) / Math.Max(1, e.expiresAt - e.createdAt));
                string t = $"{Js.S(Network.RealSecondsLeft(leftSec, runner.speed))}s";
                if (d.timer.text != t) d.timer.text = t;
                d.fill.style.width = Length.Percent((float)Math.Min(1, share) * 100);
            }
            // the reason a paid option is barred follows the cash
            if (Time.unscaledTime < decisionTextAt) return;
            decisionTextAt = Time.unscaledTime + 0.4f;
            foreach (var d in decisionRefs)
                foreach (var (o, b, hint) in d.options)
                {
                    string why = OvWhy(o, credit);
                    b.tooltip = why ?? o.hint;
                    string text = OvHintText(o, why);
                    if (hint.text != text) hint.text = text;
                }
        }

        /// <summary>A paid option past the credit line is shown but cannot be taken (the command refuses it too).</summary>
        static string OvWhy(EventOption o, double credit) => o.cost != null ? Blockers.CreditBlocker(credit, o.cost.Value) : null;

        /// <summary>An option's line under the buttons (.optionHints: its label semibold in ink 700, the rest in mid ink).</summary>
        static string OvHintText(EventOption o, string why) => $"<color={OvInk700}><b>{o.label}:</b></color> {why ?? o.hint}";

        static string OvInk700 => StyleOv.Hex(Theme.Ink700);
        static string OvInk800 => StyleOv.Hex(Theme.Ink800);

        void SetFolded(string id, bool fold)
        {
            foldedEvents.Remove(id);
            if (fold) foldedEvents.Add(id);
            while (foldedEvents.Count > 20) foldedEvents.RemoveAt(0);
            decisionSig = null;
        }

        VisualElement DecisionCard(GameEvent e, double credit)
        {
            var sev = e.severity == EventSeverity.critical ? NotificationSeverity.critical : e.severity == EventSeverity.warning ? NotificationSeverity.warning : NotificationSeverity.info;
            // LeftStack.module.css .event: the edge and the countdown in blue 600, amber 500 for a warning, red 500 when critical
            var edge = sev == NotificationSeverity.critical ? Theme.Red500 : sev == NotificationSeverity.warning ? Theme.Amber500 : Theme.Blue600;
            var refs = new OvDecision { id = e.id };
            string id = e.id;
            bool fold = foldedEvents.Contains(id);
            string defLabel = e.options.FindFirst(o => o.id == e.defaultOption)?.label ?? "";
            var c = OvCard(edge);
            // .timerText: bold at the meta size, quieter; the fold button a minus (or a chevron to open it again)
            var timer = StyleOv.T("", Theme.FsMeta, Theme.Ink500, 700, false);
            timer.tooltip = "Real seconds left to decide";
            var toggle = StyleOv.IconBtn(fold ? StyleOv.Glyph.chevronDown : StyleOv.Glyph.minus, () => SetFolded(id, !fold), fold ? "Show the decision" : "Fold to its title", 24, 15);
            c.Add(OvHead(OvSevIcon(sev), "Decision needed", Theme.FsXs, Theme.Ink500, 8, timer, toggle));
            refs.timer = timer;
            if (fold)
            {
                // folded by the player: still counting down, and its default still applies when time is up
                // (.foldedTitle: the title extra bold at the meta size, what happens if the time runs out under it)
                c.style.paddingBottom = 10;
                var t = new VisualElement();
                t.style.marginTop = 6;
                t.style.marginBottom = 2;
                t.Add(StyleOv.T(e.title, Theme.FsMeta, Theme.Ink900, 800));
                var then = StyleOv.T($"If you don't decide: {defLabel}", Theme.FsCaption, Theme.Ink500, 500);
                then.style.marginTop = 2;
                t.Add(then);
                t.tooltip = $"If you don't decide: {defLabel}";
                t.RegisterCallback<ClickEvent>(_ => SetFolded(id, false));
                c.Add(t);
            }
            else
            {
                // .title extra bold at the sub-heading size; .body the meta size in mid ink
                var title = StyleOv.T(e.title, Theme.FsSub, Theme.Ink900, 800);
                title.style.marginTop = 9;
                title.style.marginBottom = 3;
                c.Add(title);
                var body = StyleOv.T(e.message, Theme.FsMeta, Theme.Ink600);
                c.Add(body);
                if (e.entity != null)
                {
                    var ent = e.entity;
                    var show = OvLink($"Show {ent.id}", () => OvShow(ent));
                    show.style.marginTop = 2;
                    c.Add(show);
                }
                // .options: small buttons 6 px apart, in the option's variant; .optionHints under them
                var opts = new VisualElement();
                opts.style.flexDirection = FlexDirection.Row;
                opts.style.flexWrap = Wrap.Wrap;
                opts.style.marginTop = 10;
                opts.style.marginBottom = -6;
                var hints = new VisualElement();
                hints.style.marginTop = 8;
                foreach (var o in e.options)
                {
                    var op = o;
                    string why = OvWhy(o, credit);
                    Button b = null;
                    var kind = o.tone == OptionTone.primary ? StyleOv.Kind.primary : o.tone == OptionTone.danger ? StyleOv.Kind.danger : StyleOv.Kind.secondary;
                    b = StyleOv.Btn(o.label, () => ResolveDecision(id, op, b), kind, true, why == null, why ?? o.hint);
                    b.style.marginRight = 6;
                    b.style.marginBottom = 6;
                    opts.Add(b);
                    var h = StyleOv.T(OvHintText(o, why), Theme.FsMeta, Theme.Ink500);
                    if (hints.childCount > 0) h.style.marginTop = 2;
                    hints.Add(h);
                    refs.options.Add((o, b, h));
                }
                c.Add(opts);
                c.Add(hints);
            }
            // .countdown: a 3 px track along the card's foot
            var bar = StyleOv.Countdown(edge);
            bar.tooltip = $"If you don't decide: {defLabel}";
            refs.fill = bar[0];
            c.Add(bar);
            decisionRefs.Add(refs);
            return c;
        }

        void ResolveDecision(string eventId, EventOption o, Button b)
        {
            // a keyboard press has no pointer: the answer shows over the button, before the card goes
            var at = b != null ? b.worldBound : new Rect();
            var r = runner.Commands.ResolveEvent(eventId, o.id);
            OvPing(new Vector2(at.center.x, at.yMin), r.ok ? o.label : r.message, r.ok);
            decisionSig = null;
        }

        /// <summary>Show a thing picked from a card or a notice: select it and glide the camera there; a shipment shows in the Overview's tracking.</summary>
        void OvShow(EntityRef e)
        {
            if (e == null) return;
            if (e.kind == EntityKind.shipment)
            {
                trackedShipment = e.id;
                ShowTab(HudTab.overview);
            }
            else Select(e);
        }

        // ------------------------------------------------------------------------------------------------- milestones

        void WatchMilestones(Network net, bool playing)
        {
            List<OvMilestone> news = null;
            int level = net.progress.level;
            // several levels at once (a career saved at the old top coming up to the national stage, round 7) make one card
            if (level > seenLevel + 1) (news ??= new List<OvMilestone>()).Add(LevelsMilestone(seenLevel, level));
            else if (level > seenLevel) (news ??= new List<OvMilestone>()).Add(LevelMilestone(level));
            seenLevel = level;
            // in network order, as the original's states
            foreach (var def in Sites.SITES)
            {
                if (!net.sites.TryGetValue(def.id, out var sim)) continue;
                var st = sim.state;
                int size = st.building?.size ?? 0;
                if (seenSizes.TryGetValue(st.siteId, out var before))
                {
                    // a site opened since is not a growth
                    if (before > 0 && size > before) (news ??= new List<OvMilestone>()).Add(GrowthMilestone(st.siteId, size, st.docks.Count, level));
                    if (before != size) seenSizes[st.siteId] = size;
                }
                else seenSizes[st.siteId] = size;
            }
            // only news while playing
            if (news != null && playing)
                foreach (var m in news)
                    if (!milestoneQueue.Exists(x => x.key == m.key)) milestoneQueue.Add(m);
            RenderMilestone();
        }

        /// <summary>
        /// What a new network level brings, as the Goals tab's road lists it (round 7: Sim/UiModel/CareerViews.Unlocks, every
        /// opening from sites and sizes to the league, the research and the perk point). The card's button opens the Goals
        /// tab while a perk point waits there, the Upgrades tab otherwise.
        /// </summary>
        OvMilestone LevelMilestone(int level)
        {
            var def = Levels.LevelDef(level);
            var lines = CareerViews.Unlocks(level);
            // a long list is cut to its first lines and the perk point, which the button is for
            const int MAX_LINES = 6;
            if (lines.Count > MAX_LINES + 1)
            {
                var perk = lines[lines.Count - 1];
                lines = lines.GetRange(0, MAX_LINES);
                lines.Add(perk);
            }
            bool perks = PerkBadge() > 0;
            return new OvMilestone
            {
                key = $"level:{level}",
                badge = Js.S(level),
                eyebrow = "Network level up",
                title = $"Level {level}: {def.name}",
                lines = lines,
                open = perks ? HudTab.goals : HudTab.upgrades,
                openLabel = perks ? "Pick a perk" : "Open Upgrades",
            };
        }

        /// <summary>What growing a building brought.</summary>
        /// <summary>Several network levels reached at once: the last one's card, saying which came with it.</summary>
        OvMilestone LevelsMilestone(int from, int to)
        {
            var m = LevelMilestone(to);
            m.eyebrow = $"{to - from} network levels up";
            m.lines.Insert(0, $"Levels {from + 1} to {to} came at once: the Goals tab shows what each opens, and their perk points wait there");
            return m;
        }

        static OvMilestone GrowthMilestone(string siteId, int size, int docks, int level)
        {
            var def = Warehouse.SizeDef(size);
            return new OvMilestone
            {
                key = $"grow:{siteId}:{size}",
                badge = "↑",
                eyebrow = "Warehouse grown",
                title = $"{Sites.SiteDef(siteId).@short} is now a {def.name.ToLowerInvariant()}",
                lines = new List<string>
                {
                    $"It takes {Warehouse.SizeNames(def.trucks)} now",
                    $"{docks} docks, with {def.adds.rackFaces} more rack line{(def.adds.rackFaces == 1 ? "" : "s")}",
                    // (a distribution centre takes up to major contracts below network level 5, national and flagship ones after: Contracts.TopTier)
                    $"Contract offers up to {Contracts.TierDef(Math.Min(def.maxTier, Math.Max(4, Contracts.TopTier(level)))).label.ToLowerInvariant()} size",
                    "The new door needs a dock checker on each shift (Staff tab)",
                },
                open = HudTab.staff,
                openLabel = "Open Staff",
            };
        }

        /// <summary>The first milestone waiting, until it is closed (one at a time, with how many more wait).</summary>
        void RenderMilestone()
        {
            string sig = milestoneQueue.Count == 0 ? "" : $"{milestoneQueue[0].key}|{milestoneQueue.Count}";
            if (sig == milestoneShown) return;
            milestoneShown = sig;
            milestoneBox.Clear();
            if (milestoneQueue.Count == 0) return;
            var m = milestoneQueue[0];
            // Milestones.module.css .card: the left column's card with a light blue line (its blue wash is left flat white)
            var c = StyleOv.Card();
            Theme.Border(c, Theme.Blue200);
            // .head: the badge white on blue, the eyebrow in blue 700 capitals at the caption size, the close
            var close = StyleOv.IconBtn(StyleOv.Glyph.x, CloseMilestone, "Close", 26, 14, 7);
            c.Add(OvHead(OvBadge(m.badge), m.eyebrow, Theme.FsCaption, Theme.Blue700, 9, close));
            // .title extra bold at the panel-title size
            var title = StyleOv.T(m.title, Theme.FsH2, Theme.Ink900, 800);
            title.style.marginTop = 8;
            c.Add(title);
            // .lines: a rising line in green 600 before each, medium ink 700 at the meta size, 6 px apart
            for (int i = 0; i < m.lines.Count; i++)
            {
                var r = Ui.Row(7, false);
                r.style.marginTop = i == 0 ? 10 : 6;
                var up = StyleOv.Icon(StyleOv.Glyph.trendingUp, 14, Theme.Green600);
                up.style.marginTop = 2;
                Ui.Kids(r, up, Ui.Grow(StyleOv.T(m.lines[i], Theme.FsMeta, Theme.Ink700, 500)));
                c.Add(r);
            }
            // .actions: the tab to open in blue, Continue as a ghost, how many more wait at the right
            var actions = Ui.Row(8);
            actions.style.marginTop = 13;
            var open = m.open;
            Ui.Kids(actions, StyleOv.Btn(m.openLabel, () =>
            {
                ShowTab(open);
                CloseMilestone();
            }, StyleOv.Kind.primary), OvGhost("Continue", CloseMilestone));
            if (milestoneQueue.Count > 1) Ui.Kids(actions, Ui.Spacer(), StyleOv.T($"+{milestoneQueue.Count - 1} more", Theme.FsCaption, Theme.Ink400, 600, false));
            c.Add(actions);
            milestoneBox.Add(c);
        }

        void CloseMilestone()
        {
            if (milestoneQueue.Count > 0) milestoneQueue.RemoveAt(0);
        }

        // ------------------------------------------------------------------------------------------------- day report

        void WatchDayReport(Network net, bool playing)
        {
            int d = OvLastDay(net);
            if (d > seenDay)
            {
                seenDay = d;
                // what the day's penalties were for, taken now it has closed; then that day and the ones before it go
                reportPenalties = penaltyTally.Day(d, net.States);
                reportPenaltiesDay = d;
                penaltyTally.ForgetThrough(d);
                // shown when a day closes at midnight while playing, if the player wants it (Settings); a card opened again
                // from the Performance tab or the report key moves on to the day that has just closed, whatever the setting
                if (playing && (GameSettings.DayReport || reportDay != null)) reportDay = d;
            }
            if ((reportDay ?? -1) != reportShown)
            {
                reportShown = reportDay ?? -1;
                BuildReport(net);
            }
            else if (reportXpText != null) UpdateReportXp(net);
        }

        void CloseReport() => reportDay = null;

        /// <summary>The day whose report card is on screen (null while none is), for the Performance tab's button.</summary>
        int? ReportOpenDay => reportDay;

        /// <summary>
        /// Open a day's report card again, the newest on record when no day is given: the card midnight shows, built the same
        /// way (BuildReport, from the day records the economy keeps and the save holds: the last 14 days at each site), so it
        /// opens after a load too and whatever Settings' Day report says. Nothing else is done: no sound, no pause, no
        /// notice, nothing counted or marked as seen (the penalty tally and the day watch stay as midnight left them).
        /// False when no site has that day on record (before the first midnight, or a day trimmed away), behind the title
        /// screen or with no career.
        /// </summary>
        bool OpenDayReport(int? day = null)
        {
            var net = runner?.Net;
            if (net == null || runner.InTitle || reportBox == null) return false;
            // a career just put on screen is watched first, as the next frame would, so that does not drop the card
            if (net != watchedNet) Watch(net);
            int d = day ?? OvLastDay(net);
            if (d < 0 || DayReports.DayReportOf(net.States, d) == null) return false;
            reportDay = d;
            // the Performance tab's line says the card is open
            panelDirty = true;
            return true;
        }

        /// <summary>
        /// The report key (Y, Settings → Controls moves it): the newest day's report again, or closed when it is the card on
        /// screen; before the first midnight a note at the top of the world says when the first one comes.
        /// </summary>
        void ToggleLastReport()
        {
            var net = runner?.Net;
            if (net == null) return;
            int last = OvLastDay(net);
            if (last >= 0 && reportDay == last)
            {
                CloseReport();
                panelDirty = true;
                return;
            }
            if (!OpenDayReport(last)) HudPingTop(DayReports.LastReportLink(net.States).note);
        }

        void OpenFromReport(HudTab t)
        {
            ShowTab(t);
            CloseReport();
        }

        void BuildReport(Network net)
        {
            reportBox.Clear();
            reportXpText = null;
            reportXpBar = null;
            reportXpSig = null;
            if (reportDay == null) return;
            int day = reportDay.Value;
            var states = net.States;
            var r = DayReports.DayReportOf(states, day);
            if (r == null) return;
            // an upgrade bought the day before: what it was expected to ease, and what this day showed (the Upgrades tab
            // notes it in the runner's store with the session on screen; another career, a load or another site is a new one)
            var after = DayReports.AfterAction(states, runner.Decisions.All, runner.Session, day);
            // services, off-peak deliveries and rebookings that day, with what the day showed (an older day's card, opened
            // again from Previous days, leaves out what today's state cannot tell of that day)
            var choices = DayReports.YourChoices(states, day, day == OvLastDay(net), true);
            // LeftStack.module.css .report: the edge in green 500, amber 500 or red 500 by the day's tone; pos/neg in green or red 700
            var edge = r.tone == Tone.bad ? Theme.Red500 : r.tone == Tone.warn ? Theme.Amber500 : Theme.Green500;
            var good = Theme.Green700;
            var bad = Theme.Red700;
            var c = OvCard(edge);
            var close = StyleOv.IconBtn(StyleOv.Glyph.x, CloseReport, "Close");
            c.Add(OvHead(OvCalendar(r.tone), $"Day {r.day} report", Theme.FsXs, Theme.Ink500, 8, close));
            var headline = StyleOv.T(r.headline, Theme.FsSub, Theme.Ink900, 800);
            headline.style.marginTop = 9;
            headline.style.marginBottom = 3;
            c.Add(headline);

            // .reportNet: the net extra bold at the dialog size, then "net · ... vs day N" at the meta size in mid ink
            var net0 = Ui.Row(4);
            net0.style.alignItems = Align.FlexEnd;
            var netLabel = StyleOv.T("net", Theme.FsMeta, Theme.Ink500, 400, false);
            netLabel.style.marginBottom = 2;
            Ui.Kids(net0, StyleOv.T(Format.FmtMoney(r.net, true), Theme.FsH1, r.net >= 0 ? good : bad, 800, false), netLabel);
            netLabel.style.marginLeft = 7;
            if (r.vsPrevious != null)
            {
                var dot = StyleOv.T("·", Theme.FsMeta, Theme.Ink500, 400, false);
                var vs = StyleOv.T(Format.FmtMoney(r.vsPrevious.Value, true, true), Theme.FsMeta, r.vsPrevious.Value >= 0 ? good : bad, 400, false);
                var vsDay = StyleOv.T($"vs day {r.day - 1}", Theme.FsMeta, Theme.Ink500, 400, false);
                foreach (var l in new[] { dot, vs, vsDay }) l.style.marginBottom = 2;
                Ui.Kids(net0, dot, vs, vsDay);
            }
            c.Add(net0);

            // .reportFigures: three columns; the label in spaced quiet capitals, the figure bold at the body size
            var grid = new VisualElement();
            grid.style.flexDirection = FlexDirection.Row;
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.marginTop = 9;
            void Fig(string label, string value, bool isBad)
            {
                var cell = new VisualElement();
                cell.style.width = Length.Percent(33.3f);
                cell.style.paddingRight = 10;
                if (grid.childCount >= 3) cell.style.marginTop = 6;
                var dt = StyleOv.T(label.ToUpperInvariant(), Theme.FsXs, Theme.Ink400, 700, false);
                dt.style.letterSpacing = Theme.FsXs * 0.06f;
                cell.Add(dt);
                var dd = StyleOv.T(value, Theme.FsBody, isBad ? bad : Theme.Ink800, 700, false);
                dd.style.marginTop = 1;
                cell.Add(dd);
                grid.Add(cell);
            }
            Fig("Revenue", Format.FmtMoney(r.revenue, false, true), false);
            Fig("Costs", Format.FmtMoney(r.costs, false, true), false);
            Fig("Penalties", Format.FmtMoney(r.penalties, false, true), r.penalties > 0);
            Fig("Shipped", Js.S(r.shipments), false);
            Fig("Late", Js.S(r.late), r.late > 0);
            Fig("On time", r.onTime == null ? "–" : $"{Js.S(JsMath.Round(r.onTime.Value * 100))}%", false);
            c.Add(grid);
            // what the penalties were for (detention bills, late unloading, late deliveries, damage claims), summed over
            // the sites: a day with nothing late can still carry thousands in detention
            string why = r.penalties > 0 && reportPenaltiesDay == day ? PenaltyBreakdown.Line(reportPenalties, r.penalties) : null;
            if (why != null)
            {
                var whyLine = StyleOv.T(why, Theme.FsCaption, Theme.Ink500);
                whyLine.style.marginTop = 7;
                c.Add(whyLine);
            }

            // the day's XP, and how far the company now is from the next network level
            if (r.xp != null)
            {
                // .reportXp: the meta size in mid ink, the XP bold in ink 800, a small blue bar under it
                var xpBox = new VisualElement();
                xpBox.style.marginTop = 9;
                reportXpText = StyleOv.T("", Theme.FsMeta, Theme.Ink500);
                xpBox.Add(reportXpText);
                reportXpBar = Ui.Bar(0, Tone.info, -1, 4);
                reportXpBar.style.marginTop = 5;
                xpBox.Add(reportXpBar);
                reportXpAmount = r.xp.Value;
                c.Add(xpBox);
                UpdateReportXp(net);
            }

            if (r.sites.Count > 0)
            {
                // .reportSites: a hairline over them; the site bold in ink 800, its counts quieter, the net bold at the right
                var list = new VisualElement();
                list.style.marginTop = 10;
                list.style.paddingTop = 8;
                list.style.borderTopWidth = 1;
                list.style.borderTopColor = Theme.Hairline;
                foreach (var x in r.sites)
                {
                    var row = Ui.Row(8);
                    if (list.childCount > 0) row.style.marginTop = 3;
                    var name = StyleOv.T(x.name, Theme.FsMeta, Theme.Ink800, 700, false);
                    name.style.overflow = Overflow.Hidden;
                    name.style.textOverflow = TextOverflow.Ellipsis;
                    var sum = StyleOv.T(Format.FmtMoney(x.net, true, true), Theme.FsMeta, x.net >= 0 ? good : bad, 700, false);
                    sum.style.width = 62;
                    sum.style.unityTextAlign = TextAnchor.MiddleRight;
                    Ui.Kids(row, Ui.Grow(name), StyleOv.T($"{x.shipments} shipped{(x.late > 0 ? $", {x.late} late" : "")}", Theme.FsCaption, Theme.Ink500, 400, false), sum);
                    list.Add(row);
                }
                c.Add(list);
            }

            // .reportAdvice: a pale ink box, its label in spaced quiet capitals, the heading bold in ink 800, the text in mid ink
            void Advice(string label, string bold, string text)
            {
                var box = new VisualElement();
                box.style.marginTop = 10;
                box.style.backgroundColor = Theme.Ink50;
                Ui.Round(box, Theme.RadiusSm);
                Ui.Pad(box, 8, 10);
                var l = StyleOv.T(label.ToUpperInvariant(), Theme.FsXs, Theme.Ink400, 700, false);
                l.style.letterSpacing = Theme.FsXs * 0.06f;
                box.Add(l);
                if (bold != null)
                {
                    var b = StyleOv.T(bold, Theme.FsMeta, Theme.Ink800, 700);
                    b.style.marginTop = 2;
                    box.Add(b);
                }
                var t = StyleOv.T(text, Theme.FsMeta, Theme.Ink600);
                t.style.marginTop = 2;
                box.Add(t);
                c.Add(box);
            }
            foreach (var line in after) Advice("Since your upgrade", null, line);
            foreach (var line in choices) Advice("Your choices", null, line);
            // the floor's routines that day: breaks, pre-use checks, the cold chain (DayReport.floor)
            if (r.floor != null) Advice("On the floor", null, r.floor.StartsWith("On the floor: ") ? r.floor.Substring(14) : r.floor);
            // round 5: goods in, cycle counts, short shipments and the racking (DayReport.stock)
            if (r.stock != null) Advice("Stock and racking", null, r.stock);
            if (r.advice != null) Advice("Fix first", r.advice.title, r.advice.detail);

            // .actions: Performance as a secondary, the rest as ghosts
            var foot = Ui.Row(6);
            foot.style.marginTop = 11;
            Ui.Kids(foot, StyleOv.Btn("Performance", () => OpenFromReport(HudTab.performance), StyleOv.Kind.secondary));
            if (r.advice?.upgrade != null) Ui.Kids(foot, OvGhost("Upgrades", () => OpenFromReport(HudTab.upgrades)));
            else if (r.advice?.staff == true) Ui.Kids(foot, OvGhost("Staff", () => OpenFromReport(HudTab.staff)));
            Ui.Kids(foot, OvGhost("Close", CloseReport));
            c.Add(foot);
            reportBox.Add(c);
        }

        void UpdateReportXp(Network net)
        {
            int level = net.progress.level;
            double xp = Math.Floor(net.progress.xp);
            string sig = $"{level}|{Js.S(xp)}";
            if (sig == reportXpSig) return;
            reportXpSig = sig;
            var next = Levels.LEVELS.FindFirst(l => l.level == level + 1);
            double from = Levels.LevelDef(level).xp;
            reportXpText.text = $"<color={OvInk800}><b>+{Format.FmtInt(reportXpAmount)} XP</b></color> {(next != null ? $"· level {next.level} in {Format.FmtInt(Math.Max(0, next.xp - xp))} XP" : "· top level")}";
            reportXpBar.style.display = next != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (next != null) reportXpBar[0].style.width = Length.Percent(Mathf.Clamp01((float)((xp - from) / (next.xp - from))) * 100);
        }

        // ------------------------------------------------------------------------------------------------- toasts

        /// <summary>What a notice's button opens.</summary>
        static readonly Dictionary<NotificationLink, string> TOAST_LINK_LABEL = new Dictionary<NotificationLink, string>
        {
            [NotificationLink.goals] = "See goals",
            [NotificationLink.contracts] = "Open contracts",
            [NotificationLink.upgrades] = "Open upgrades",
            [NotificationLink.staff] = "Open staff",
            [NotificationLink.performance] = "Open performance",
            [NotificationLink.company] = "Open company",
            [NotificationLink.finance] = "Open the accounts",
        };

        /// <summary>
        /// A notice in the left column, under the cards: its severity icon, title and text, a button for what it is about (another
        /// site's notice goes there, a link opens its tab or the goals, a thing is selected and shown), a dismiss button and
        /// a bar that runs down. Information and success stay 4.6 s, warnings 6.5 s, critical notices 9 s; four at most.
        /// </summary>
        void ToastCard(string title, string body, NotificationSeverity severity, EntityRef entity = null, NotificationLink? link = null, string siteId = null)
        {
            if (toasts == null) return;
            float life = severity == NotificationSeverity.critical ? 9f : severity == NotificationSeverity.warning ? 6.5f : 4.6f;
            // Toasts.module.css .toast: white, the hairline, the large radius, 8 px between the notices
            var t = new VisualElement();
            t.style.backgroundColor = Theme.Paper;
            Theme.Border(t, Theme.Hairline);
            Ui.Round(t, Theme.RadiusLg);
            t.style.marginBottom = 8;
            t.style.overflow = Overflow.Hidden;
            var row = Ui.Row(10, false);
            row.style.paddingTop = 11;
            row.style.paddingBottom = 12;
            row.style.paddingLeft = 12;
            row.style.paddingRight = 10;
            // .text: the title bold at the body size, the text at the meta size in mid ink, the link in bold blue
            var text = new VisualElement();
            text.style.paddingTop = 1;
            text.Add(StyleOv.T(title, Theme.FsBody, Theme.Ink900, 700));
            if (!string.IsNullOrEmpty(body))
            {
                var b = StyleOv.T(body, Theme.FsMeta, Theme.Ink500);
                b.style.marginTop = 2;
                text.Add(b);
            }
            if (entity != null || link != null || siteId != null)
            {
                string label = siteId != null ? $"Go to {Sites.SiteDef(siteId).@short}" : link != null ? TOAST_LINK_LABEL[link.Value] : "Show me";
                var go = OvLink(label, () =>
                {
                    ToastAction(entity, link, siteId);
                    t.RemoveFromHierarchy();
                });
                go.style.marginBottom = -4;
                text.Add(go);
            }
            // .close: a quiet cross in a 24 px square
            var close = StyleOv.IconBtn(StyleOv.Glyph.x, () => t.RemoveFromHierarchy(), "Dismiss");
            close.style.marginTop = -1;
            close.style.marginRight = -1;
            Ui.Kids(row, StyleOv.ToastIcon(severity), Ui.Grow(text), close);
            t.Add(row);
            // .timer: 2 px along the foot in the severity's colour at 35 %
            var tc = severity == NotificationSeverity.critical ? Theme.Red500 : severity == NotificationSeverity.warning ? Theme.Amber500 : severity == NotificationSeverity.success ? Theme.Green500 : Theme.Blue600;
            var timer = new VisualElement { pickingMode = PickingMode.Ignore };
            timer.style.position = Position.Absolute;
            timer.style.left = 0;
            timer.style.bottom = 0;
            timer.style.height = 2;
            timer.style.width = Length.Percent(100);
            timer.style.backgroundColor = new Color(tc.r, tc.g, tc.b, 0.35f);
            t.Add(timer);
            // the newest under the others, four at most (the original's toast stack)
            toasts.Add(t);
            // Update takes it away when its time is up
            live.Add((t, Time.unscaledTime + life));
            toastTimers.Add((timer, Time.unscaledTime, life));
            while (toasts.childCount > 4) toasts.RemoveAt(0);
        }

        void ToastAction(EntityRef entity, NotificationLink? link, string siteId)
        {
            var net = runner.Net;
            bool elsewhere = siteId != null && Sites.IsSiteId(siteId) && siteId != net.activeId && net.sites.ContainsKey(siteId);
            if (elsewhere)
            {
                selected = null;
                trackedShipment = null;
                helpOpen = false;
                panelDirty = true;
                // each site keeps its own view (HudTopBar.RestoreSiteView); a notice about a thing then goes to that thing
                RememberSiteView();
                if (runner.SwitchSite(siteId)) RestoreSiteView(siteId);
            }
            if (link != null) OvOpenLink(link.Value);
            else if (entity != null) OvShow(entity);
        }

        /// <summary>A notice's link: its tab, or the goals (the Goals tab, which lists the achievements too).</summary>
        void OvOpenLink(NotificationLink link)
        {
            switch (link)
            {
                case NotificationLink.goals: ShowTab(HudTab.goals); break;
                case NotificationLink.contracts: ShowTab(HudTab.contracts); break;
                case NotificationLink.upgrades: ShowTab(HudTab.upgrades); break;
                case NotificationLink.staff: ShowTab(HudTab.staff); break;
                case NotificationLink.performance: ShowTab(HudTab.performance); break;
                case NotificationLink.company: ShowTab(HudTab.company); break;
                // the real business's accounts open the Company tab, where they are kept (HudFinance)
                case NotificationLink.finance: ShowTab(HudTab.company); break;
            }
        }

        void UpdateToastTimers()
        {
            float now = Time.unscaledTime;
            // Reduced motion: no bar running down (the original's drains at once); the notice still goes when its time is up
            bool calm = GameSettings.Calm;
            for (int i = toastTimers.Count - 1; i >= 0; i--)
            {
                var (fill, start, life) = toastTimers[i];
                if (fill.panel == null || now - start >= life)
                {
                    toastTimers.RemoveAt(i);
                    continue;
                }
                fill.style.width = Length.Percent(calm ? 0 : (1 - (now - start) / life) * 100);
            }
        }

        // ------------------------------------------------------------------------------------------------- goals

        /// <summary>The state word at the end of a row's title line (nothing for a goal that is simply there to be worked on).</summary>
        static string GoalStateWord(GoalState st) => st == GoalState.done ? "Done" : st == GoalState.active ? "Active" : st == GoalState.locked ? "Locked" : "";

        /// <summary>The Overview page's last section: the next few career goals and how close each is. Hidden during the tutorial and once every goal is done.</summary>
        void GoalsCard(VisualElement c)
        {
            // a challenge career pays no goals (Config/Challenges): its stars are on the Company tab
            if (runner.Net.progress.challenge != null) return;
            var s = runner.Net.Active.state;
            var v = GoalViews.View(runner.Net.States, runner.Net.progress);
            if ((s.tutorial != null && s.tutorial.active) || v.next.Count == 0) return;
            var body = Ui.Section(c, "Goals");
            // Goals.module.css .sectionTitle: a target in violet 500 before the heading; .sectionAside: the count at the
            // caption size in mid ink, darker and underlined under the pointer
            var head = body.parent[0];
            if (head.childCount > 0) head[0].style.marginLeft = 5;
            head.Insert(0, StyleOv.Icon(StyleOv.Glyph.target, 14, Theme.Violet500));
            var aside = StyleOv.Link($"{v.done} of {v.total} · {v.chapter}", () => OpenTab(HudTab.goals), $"See every goal ({Keybinds.Cap("goals")})", Theme.Ink500, Theme.FsCaption, 400, Theme.Ink800);
            // (a 24 px target that does not open up the heading's line)
            aside.style.marginTop = -5;
            aside.style.marginBottom = -5;
            head.Add(aside);
            // .list: 9 px between the goals
            for (int i = 0; i < v.next.Count; i++) GoalItem(body, v.next[i], i == 0);
            // .allGoals: the panel's link at the meta size
            var all = OvLink("All goals", () => OpenTab(HudTab.goals));
            all.style.marginTop = 9;
            body.Add(all);
        }

        /// <summary>One card row: title and reward, the detail on the first row, and for a locked goal the reason in its place (or what the reward waits for).</summary>
        static void GoalItem(VisualElement parent, GoalRow g, bool detail)
        {
            bool locked = g.state == GoalState.locked;
            var item = new VisualElement();
            item.style.marginTop = parent.childCount > 0 ? 9 : 4;
            // .itemHead: the title bold at the meta size (ink 600 while locked), the reward bold in green 700
            var head = Ui.Row(8);
            Ui.Kids(head, Ui.Grow(StyleOv.T(g.title, Theme.FsMeta, locked ? Theme.Ink600 : Theme.Ink900, 700)), StyleOv.T(Format.FmtMoney(g.reward, true), Theme.FsMeta, Theme.Green700, 700, false));
            item.Add(head);
            if (locked)
            {
                // .reason: semibold at the caption size in mid ink, the lock before it
                var r = Ui.Row(5);
                r.style.marginTop = 3;
                var mark = OvLock(Theme.Ink500, 13);
                mark.pickingMode = PickingMode.Position;
                mark.tooltip = "Locked";
                Ui.Kids(r, mark, Ui.Grow(StyleOv.T(g.reason, Theme.FsCaption, Theme.Ink500, 600)));
                item.Add(r);
            }
            else if (g.note != null) item.Add(OvGap(StyleOv.T(g.note, Theme.FsCaption, Theme.Ink500, 600), 3));
            // .detail: the meta size in ink 600
            else if (detail) item.Add(OvGap(StyleOv.T(g.detail, Theme.FsMeta, Theme.Ink600), 3));
            if (!string.IsNullOrEmpty(g.progress)) item.Add(GoalMeter(g));
            parent.Add(item);
        }

        static VisualElement OvGap(VisualElement e, float top)
        {
            e.style.marginTop = top;
            return e;
        }

        /// <summary>Goals' .meter: a small blue bar and the count, semibold at the caption size in mid ink.</summary>
        static VisualElement GoalMeter(GoalRow g)
        {
            var m = Ui.Row(8);
            m.style.marginTop = 3;
            m.style.maxWidth = 300;
            Ui.Kids(m, Ui.Bar(g.share, Tone.info, -1, 4), StyleOv.T(g.progress, Theme.FsCaption, Theme.Ink500, 600, false));
            return m;
        }

        /// <summary>
        /// The career's level, perks and road (round 7: HudCareer), then every goal by chapter, done or not, and the
        /// achievements under them (the original GoalsDialog: the G key, the Overview's goals, a goal's notice).
        /// </summary>
        void GoalsPage(VisualElement c)
        {
            CareerSections(c, runner.Net.Active.state);
            var v = GoalViews.View(runner.Net.States, runner.Net.progress);
            string carried = v.carried > 0
                ? $" {(v.carried == 1 ? "One goal was" : $"{v.carried} goals were")} already met when this career first loaded with goals, so {(v.carried == 1 ? "it counts" : "they count")} as done without a reward."
                : "";
            // .summary: the body size in ink 600
            var sum = StyleOv.T($"{v.done} of {v.total} done{(v.earned != 0 ? $", {Format.FmtMoney(v.earned)} earned" : "")}. Each pays its reward to the company the moment it is met, at any site.{carried}", Theme.FsBody, Theme.Ink600);
            sum.style.marginTop = 8;
            c.Add(sum);
            for (int ch = 0; ch < Goals.GOAL_CHAPTERS.Length; ch++)
            {
                GoalChapter(c, Goals.GOAL_CHAPTERS[ch]);
                // round 8: the national stage's chapter, shut until network level 5 (HudProgression8)
                if (ch == 3 && !v.rows.Exists(r => r.chapter == 3)) NationTeaser(c);
                foreach (var g in v.rows)
                {
                    if (g.chapter != ch) continue;
                    bool locked = g.state == GoalState.locked;
                    // .mark: a check in green 600 when done, a lock in ink 400 when locked, a ring otherwise
                    var mark = new VisualElement();
                    mark.style.width = 22;
                    mark.style.height = 18;
                    mark.style.flexShrink = 0;
                    mark.style.alignItems = Align.Center;
                    mark.style.justifyContent = Justify.Center;
                    mark.tooltip = g.state == GoalState.done ? "Done" : g.state == GoalState.active ? "Active" : locked ? "Locked" : "Available";
                    mark.Add(g.state == GoalState.done ? OvCircleCheck(Theme.Green600, 17) : locked ? OvLock(Theme.Ink400, 15) : OvRing(g.state == GoalState.active));
                    // .rowText: the title bold at the body size (ink 500 when done, 600 when locked), the state word quieter
                    var text = new VisualElement();
                    var titleRow = Ui.Row(8);
                    titleRow.style.alignItems = Align.FlexEnd;
                    string word = GoalStateWord(g.state);
                    var stateWord = word != "" ? StyleOv.T(word, Theme.FsCaption, Theme.Ink400, 600, false) : null;
                    if (stateWord != null) stateWord.style.letterSpacing = Theme.FsCaption * 0.02f;
                    Ui.Kids(titleRow, StyleOv.T(g.title, Theme.FsBody, g.done ? Theme.Ink500 : locked ? Theme.Ink600 : Theme.Ink900, 700), stateWord);
                    text.Add(titleRow);
                    if (g.reason != null || g.note != null)
                    {
                        var why = StyleOv.T(g.reason ?? g.note, Theme.FsCaption, Theme.Ink500, 600);
                        why.style.marginTop = 2;
                        text.Add(why);
                    }
                    var detail = StyleOv.T(CareerViews.GoalDetail(g), Theme.FsMeta, Theme.Ink600);
                    detail.style.marginTop = 2;
                    text.Add(detail);
                    if (!string.IsNullOrEmpty(g.progress)) text.Add(GoalMeter(g));
                    // .reward: bold green 700 at the meta size, ink 400 once done
                    var reward = StyleOv.T(g.carried ? "No reward" : Format.FmtMoney(g.reward, true), Theme.FsMeta, g.done ? Theme.Ink400 : Theme.Green700, 700, false);
                    if (g.carried) reward.tooltip = "Met before this career had goals, so no reward was paid";
                    GoalListRow(c, mark, text, reward);
                }
            }
            MilestonesList(c, v);
            AchievementsList(c);
        }

        /// <summary>
        /// Once every goal is done: the career milestones, each ladder's next rung with its progress and reward, under a
        /// line saying how many have been reached and what they paid.
        /// </summary>
        static void MilestonesList(VisualElement c, GoalsView v)
        {
            if (v.milestones == null) return;
            GoalChapter(c, Goals.MILESTONES_CHAPTER);
            string reached = v.milestonesDone > 0 ? $"{v.milestonesDone} reached so far, {Format.FmtMoney(v.milestonesEarned)} earned. " : "";
            c.Add(OvGap(StyleOv.T($"{reached}Every goal is done, so these keep rising: each pays when it is met, then the next step up comes.", Theme.FsMeta, Theme.Ink600), 2));
            foreach (var g in v.milestones)
            {
                var mark = new VisualElement();
                mark.style.width = 22;
                mark.style.height = 18;
                mark.style.flexShrink = 0;
                mark.style.alignItems = Align.Center;
                mark.style.justifyContent = Justify.Center;
                mark.tooltip = g.state == GoalState.active ? "Active" : "Available";
                mark.Add(OvRing(g.state == GoalState.active));
                var text = new VisualElement();
                text.Add(StyleOv.T(g.title, Theme.FsBody, Theme.Ink900, 700));
                var detail = StyleOv.T(g.detail, Theme.FsMeta, Theme.Ink600);
                detail.style.marginTop = 2;
                text.Add(detail);
                if (!string.IsNullOrEmpty(g.progress)) text.Add(GoalMeter(g));
                GoalListRow(c, mark, text, StyleOv.T(Format.FmtMoney(g.reward, true), Theme.FsMeta, Theme.Green700, 700, false));
            }
        }

        /// <summary>Goals' .chapter h3: spaced violet capitals, bold at the meta size.</summary>
        static void GoalChapter(VisualElement c, string name)
        {
            var h = StyleOv.T(name.ToUpperInvariant(), Theme.FsMeta, Theme.Violet500, 700, false);
            h.style.letterSpacing = Theme.FsMeta * 0.08f;
            h.style.marginTop = 14;
            h.style.marginBottom = 4;
            c.Add(h);
        }

        /// <summary>Goals' .row: the mark, the text and the reward, 10 px apart, a light line under them.</summary>
        static void GoalListRow(VisualElement c, VisualElement mark, VisualElement text, VisualElement end)
        {
            var row = Ui.Row(10, false);
            row.style.paddingTop = 8;
            row.style.paddingBottom = 8;
            row.style.borderBottomWidth = 1;
            row.style.borderBottomColor = Theme.Ink100;
            Ui.Kids(row, mark, Ui.Grow(text), end);
            c.Add(row);
        }

        /// <summary>The achievements under the goals: three groups, each earned one with its day, a hidden one unnamed until it is.</summary>
        void AchievementsList(VisualElement c)
        {
            var v = SiteViews.AchievementsOf(runner.Net.States, runner.Net.progress);
            // .achHead: a line over it; the heading extra bold with the award in front (at the panel title's size here)
            var head = Ui.Row(8);
            head.style.marginTop = 22;
            head.style.paddingTop = 14;
            head.style.borderTopWidth = 1;
            head.style.borderTopColor = Theme.Ink100;
            Ui.Kids(head, StyleOv.Icon(StyleOv.Glyph.award, 18, Theme.Ink900), StyleOv.T("Achievements", Theme.FsH2, Theme.Ink900, 800, false));
            c.Add(head);
            var sum = StyleOv.T($"{v.done} of {v.total} earned. {(v.barred ? "This career has used the developer tools, so it earns no more." : "Each is earned once, for the company, and a Steam copy will unlock the same ones there.")}", Theme.FsBody, Theme.Ink600);
            sum.style.marginTop = 10;
            c.Add(sum);
            foreach (var g in v.groups)
            {
                GoalChapter(c, g.label);
                foreach (var a in g.rows)
                {
                    var mark = new VisualElement();
                    mark.style.width = 22;
                    mark.style.height = 18;
                    mark.style.flexShrink = 0;
                    mark.style.alignItems = Align.Center;
                    mark.style.justifyContent = Justify.Center;
                    mark.tooltip = a.done ? "Earned" : "Not yet";
                    mark.Add(a.done ? OvCircleCheck(Theme.Green600, 17) : OvRing(false));
                    var text = new VisualElement();
                    text.Add(StyleOv.T(a.title, Theme.FsBody, a.done ? Theme.Ink500 : a.hidden ? Theme.Ink600 : Theme.Ink900, 700));
                    var detail = StyleOv.T(a.detail, Theme.FsMeta, Theme.Ink600);
                    detail.style.marginTop = 2;
                    text.Add(detail);
                    GoalListRow(c, mark, text, StyleOv.T(a.day != null ? $"Day {a.day.Value}" : "", Theme.FsMeta, a.done ? Theme.Ink400 : Theme.Green700, 700, false));
                }
            }
        }
    }
}
