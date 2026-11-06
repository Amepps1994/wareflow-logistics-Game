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
        int careerSession;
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

        /// <summary>Upgrades bought this session, for the day report's look at what they were expected to ease (the original ui.decisions; not saved).</summary>
        public readonly List<DecisionNote> decisionNotes = new List<DecisionNote>();
        readonly List<(VisualElement fill, float start, float life)> toastTimers = new List<(VisualElement, float, float)>();

        static readonly Color DangerBg = Palette.Hex("#c0392b");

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
            // the cards in the column take over from the single decision card at the bottom (Update still keeps its pause bookkeeping)
            card?.RemoveFromHierarchy();

            overlayLayer = new VisualElement { name = "Overlays", pickingMode = PickingMode.Ignore };
            OvFill(overlayLayer);
            modalBackdrop = new VisualElement { name = "Dialog" };
            OvFill(modalBackdrop);
            modalBackdrop.style.backgroundColor = new Color(0.02f, 0.03f, 0.05f, 0.6f);
            modalBackdrop.style.alignItems = Align.Center;
            modalBackdrop.style.justifyContent = Justify.Center;
            modalBackdrop.style.display = DisplayStyle.None;
            // a click beside the help closes it (the game over dialog closes only by its buttons)
            modalBackdrop.RegisterCallback<PointerDownEvent>(e =>
            {
                if (ReferenceEquals(e.target, modalBackdrop) && helpOpen && !(runner.Net?.GameOver ?? false)) helpOpen = false;
            });
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.maxHeight = Length.Percent(92);
            scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            modalBox = new VisualElement();
            modalBox.style.backgroundColor = new Color(0.075f, 0.09f, 0.115f, 0.98f);
            Ui.Round(modalBox, 12);
            Ui.Pad(modalBox, 18, 22);
            scroll.Add(modalBox);
            modalBackdrop.Add(scroll);
            overlayLayer.Add(modalBackdrop);
            // a decision's answer over the button pressed
            pingLabel = Ui.T("", 12, Color.white, true, false);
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
            bool playing = !runner.InTitle;
            WatchMilestones(net, playing);
            WatchDayReport(net, playing);
            UpdateModal(s, net, playing);
            UpdateDecisions(s, playing);
            UpdateToastTimers();
            if (pingLabel.style.display == DisplayStyle.Flex && Time.unscaledTime >= pingUntil) pingLabel.style.display = DisplayStyle.None;
        }

        /// <summary>Another career on screen: its old days, levels and sizes are not news, and nothing from the last one carries over.</summary>
        void Watch(Network net)
        {
            watchedNet = net;
            careerSession++;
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

        // ------------------------------------------------------------------------------------------------- decision notes

        /// <summary>
        /// Note an upgrade the player bought, with what the capacity forecast expected it to change (the original
        /// ui.noteDecision), so the next day's report can set it against what the day showed. The last 12 are kept.
        /// </summary>
        public void NoteDecision(DecisionNote n)
        {
            if (n == null) return;
            n.session = careerSession;
            decisionNotes.Add(n);
            while (decisionNotes.Count > 12) decisionNotes.RemoveAt(0);
        }

        // ------------------------------------------------------------------------------------------------- small pieces

        static Tone OvTone(NotificationSeverity sev) =>
            sev == NotificationSeverity.critical ? Tone.bad : sev == NotificationSeverity.warning ? Tone.warn : sev == NotificationSeverity.success ? Tone.good : Tone.info;

        /// <summary>A severity icon: an i for information, a check for success, ! in a square for a warning, ! in a circle for a critical notice.</summary>
        static VisualElement OvSevIcon(NotificationSeverity sev, float size)
        {
            var c = Ui.ToneColor(OvTone(sev));
            var box = new VisualElement();
            box.style.width = size;
            box.style.height = size;
            box.style.flexShrink = 0;
            box.style.backgroundColor = new Color(c.r, c.g, c.b, 0.18f);
            Ui.Round(box, sev == NotificationSeverity.critical ? size / 2 : size * 0.28f);
            box.style.alignItems = Align.Center;
            box.style.justifyContent = Justify.Center;
            if (sev == NotificationSeverity.success) box.Add(OvCheck(c, size * 0.55f));
            else
            {
                var g = Ui.T(sev == NotificationSeverity.info ? "i" : "!", Mathf.RoundToInt(size * 0.55f), c, true, false);
                g.style.unityTextAlign = TextAnchor.MiddleCenter;
                box.Add(g);
            }
            return box;
        }

        /// <summary>A check mark drawn with two bars (no font glyph needed).</summary>
        static VisualElement OvCheck(Color c, float size)
        {
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.style.width = size;
            box.style.height = size;
            box.style.flexShrink = 0;
            float k = size / 14f;
            void Arm(float left, float top, float h, float deg)
            {
                var a = new VisualElement { pickingMode = PickingMode.Ignore };
                a.style.position = Position.Absolute;
                a.style.left = left * k;
                a.style.top = top * k;
                a.style.width = 2.2f * k;
                a.style.height = h * k;
                a.style.backgroundColor = c;
                Ui.Round(a, 1.1f * k);
                a.style.rotate = new Rotate(deg);
                box.Add(a);
            }
            Arm(2.8f, 6.8f, 5f, -49);
            Arm(7.65f, 1.85f, 10.3f, 39);
            return box;
        }

        /// <summary>A check in a circle (a goal done, an achievement earned).</summary>
        static VisualElement OvCircleCheck(Color c, float size)
        {
            var r = new VisualElement();
            r.style.width = size;
            r.style.height = size;
            r.style.flexShrink = 0;
            OvBorder(r, 1.8f, c);
            Ui.Round(r, size / 2);
            r.style.alignItems = Align.Center;
            r.style.justifyContent = Justify.Center;
            r.Add(OvCheck(c, size * 0.58f));
            return r;
        }

        /// <summary>A padlock: a shackle over a body.</summary>
        static VisualElement OvLock(Color c, float size)
        {
            var box = new VisualElement();
            box.style.width = size;
            box.style.height = size;
            box.style.flexShrink = 0;
            box.style.alignItems = Align.Center;
            box.style.justifyContent = Justify.FlexEnd;
            var shackle = new VisualElement();
            shackle.style.width = size * 0.48f;
            shackle.style.height = size * 0.42f;
            shackle.style.borderTopWidth = shackle.style.borderLeftWidth = shackle.style.borderRightWidth = 1.6f;
            shackle.style.borderTopColor = shackle.style.borderLeftColor = shackle.style.borderRightColor = c;
            shackle.style.borderTopLeftRadius = shackle.style.borderTopRightRadius = size * 0.24f;
            var body = new VisualElement();
            body.style.width = size * 0.72f;
            body.style.height = size * 0.48f;
            body.style.backgroundColor = c;
            Ui.Round(body, 1.5f);
            box.Add(shackle);
            box.Add(body);
            return box;
        }

        /// <summary>A ring, with a filled centre while there is progress.</summary>
        static VisualElement OvRing(bool active, float size = 14)
        {
            var r = new VisualElement();
            r.style.width = size;
            r.style.height = size;
            r.style.flexShrink = 0;
            OvBorder(r, 2, active ? Ui.ToneColor(Tone.info) : new Color(1, 1, 1, 0.22f));
            Ui.Round(r, size / 2);
            r.style.alignItems = Align.Center;
            r.style.justifyContent = Justify.Center;
            if (active)
            {
                var dot = new VisualElement();
                dot.style.width = 6;
                dot.style.height = 6;
                dot.style.backgroundColor = Ui.ToneColor(Tone.info);
                Ui.Round(dot, 3);
                r.Add(dot);
            }
            return r;
        }

        static void OvBorder(VisualElement e, float w, Color c)
        {
            e.style.borderTopWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = e.style.borderRightWidth = w;
            e.style.borderTopColor = e.style.borderBottomColor = e.style.borderLeftColor = e.style.borderRightColor = c;
        }

        /// <summary>A text button that reads as a link.</summary>
        static Button OvLink(string text, Action onClick, string tooltip = null, Color? color = null, int size = 12)
        {
            var b = Ui.Btn(text, onClick, false, true, tooltip, size);
            b.style.backgroundColor = Color.clear;
            b.style.color = color ?? Ui.ToneColor(Tone.info);
            b.style.unityFontStyleAndWeight = FontStyle.Bold;
            Ui.Pad(b, 1, 0);
            b.style.alignSelf = Align.FlexStart;
            return b;
        }

        /// <summary>A button without a fill (the original's ghost buttons).</summary>
        static Button OvGhost(string text, Action onClick, string tooltip = null, int size = 12)
        {
            var b = Ui.Btn(text, onClick, false, true, tooltip, size);
            b.style.backgroundColor = Color.clear;
            b.style.color = Ui.Muted;
            return b;
        }

        /// <summary>A card in the left column, with an edge in its tone.</summary>
        static VisualElement OvCard(Color edge)
        {
            var c = new VisualElement();
            c.style.backgroundColor = Panel;
            c.style.borderLeftWidth = 4;
            c.style.borderLeftColor = edge;
            Ui.Round(c, 8);
            Ui.Pad(c, 11, 13);
            c.style.marginBottom = 8;
            return c;
        }

        /// <summary>A card's head row: a badge, the eyebrow in capitals, and what goes at the right.</summary>
        static VisualElement OvHead(VisualElement badge, string eyebrow, Color eyebrowColor, params VisualElement[] tail)
        {
            var head = Ui.Row(8);
            var e = Ui.T(eyebrow.ToUpperInvariant(), 10, eyebrowColor, true, false);
            e.style.letterSpacing = 0.8f;
            Ui.Kids(head, badge, Ui.Grow(e));
            Ui.Kids(head, tail);
            return head;
        }

        static VisualElement OvBadge(string text, Color bg, float size = 26)
        {
            var b = new VisualElement();
            b.style.width = size;
            b.style.height = size;
            b.style.flexShrink = 0;
            b.style.backgroundColor = bg;
            Ui.Round(b, size * 0.3f);
            b.style.alignItems = Align.Center;
            b.style.justifyContent = Justify.Center;
            var t = Ui.T(text, 13, Color.white, true, false);
            t.style.unityTextAlign = TextAnchor.MiddleCenter;
            b.Add(t);
            return b;
        }

        /// <summary>A small calendar (the day report's badge): a page with a thicker top.</summary>
        static VisualElement OvCalendar(Color c, float size = 26)
        {
            var b = new VisualElement();
            b.style.width = size;
            b.style.height = size;
            b.style.flexShrink = 0;
            b.style.backgroundColor = new Color(c.r, c.g, c.b, 0.18f);
            Ui.Round(b, size * 0.3f);
            b.style.alignItems = Align.Center;
            b.style.justifyContent = Justify.Center;
            var page = new VisualElement();
            page.style.width = size * 0.5f;
            page.style.height = size * 0.46f;
            OvBorder(page, 1.6f, c);
            page.style.borderTopWidth = 3.5f;
            Ui.Round(page, 2);
            b.Add(page);
            return b;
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
            var kb = Keyboard.current;
            if (kb != null && playing && !over && !runner.KeysTaken && (kb.hKey.wasPressedThisFrame || (kb.slashKey.wasPressedThisFrame && kb.shiftKey.isPressed))) ToggleHelp();
            if (!playing) helpOpen = false;
            bool tutorialActive = s.tutorial != null && s.tutorial.active;
            string want = over ? $"over|{overConfirmReplace}|{runner.Slot}" : helpOpen ? $"help|{tutorialActive}" : "";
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
            modalBox.style.width = 440;
            var head = Ui.Row(8);
            Ui.Kids(head, OvSevIcon(NotificationSeverity.critical, 24), Ui.T("Operations suspended", 20, Ui.Ink, true, false));
            c.Add(head);
            int day = s.day;
            int shipments = s.progress.shipmentsCompleted;
            // the company's revenue: every site, like the shipment count (cash and progress are shared, revenue is kept per site)
            double revenue = 0;
            foreach (var st in net.States) revenue += st.economy.revenueTotal;
            revenue = JsMath.Round(revenue);
            var p = Ui.T($"WareFlow ran past its credit line and the bank has frozen the account. You kept the doors open for {day} day{(day == 1 ? "" : "s")}, completed {shipments} shipments and earned {Format.FmtMoney(revenue)} in revenue.", 13, Ui.Muted);
            p.style.marginTop = 10;
            c.Add(p);
            if (overConfirmReplace)
            {
                var warn = Ui.T($"All {SAVE.slots} save slots are in use. Starting over here replaces this career in slot {GameOverSlot()}; to replace another one, go to the main menu.", 13, Ui.ToneColor(Tone.warn));
                warn.style.marginTop = 10;
                c.Add(warn);
            }
            var foot = Ui.Row(8);
            foot.style.justifyContent = Justify.FlexEnd;
            foot.style.marginTop = 16;
            Ui.Kids(foot, Ui.Btn("Main menu", GameOverMainMenu, false, true, null, 13));
            // a practice run has no slot of its own (the one kept is the career it came from): it goes back to that career instead
            if (runner.Practice) Ui.Kids(foot, Ui.Btn("Back to my career", PracticeBackToCareer, true, true, null, 13));
            else if (overConfirmReplace)
            {
                var replace = Ui.Btn("Replace and start over", GameOverReplace, false, true, null, 13);
                replace.style.backgroundColor = DangerBg;
                Ui.Kids(foot, OvGhost("Keep it", () => overConfirmReplace = false, null, 13), replace);
            }
            else Ui.Kids(foot, Ui.Btn("Start over", GameOverStartOver, true, true, null, 13));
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

        // --- controls help (the original HelpOverlay, with this game's own controls)

        static readonly (string k, string v)[] HELP_MOUSE =
        {
            ("Left click", "Select a truck, forklift, member of staff or dock"),
            ("Right drag", "Rotate and tilt the camera"),
            ("Middle drag", "Pan the camera"),
            ("Wheel", "Zoom"),
        };

        static readonly (string k, string v)[] HELP_ORDERS =
        {
            ("Truck selected", "Its Orders send it to a dock, hold or prioritise it, park it in a staging bay or send it away"),
            ("Forklift selected", "Its Orders send it to charge, back to automatic work, or for a service tonight"),
            ("Dock selected", "Its Orders set what the door handles, repair it, or fit a conveyor to the sorting area"),
        };

        static readonly (string[] keys, string v)[] HELP_KEYS =
        {
            (new[] { "Space" }, "Pause / resume"),
            (new[] { "1", "2", "3", "4" }, "Speed: key 1 is 1×, 2 is 2×, 3 is 4×, 4 is 8× (4× and 8× slow to 2× for decisions); the number pad's 1, 2, 4 and 8 too"),
            (new[] { "Esc" }, "Close this help, deselect, then close the open page"),
            (new[] { "G" }, "Goals and achievements"),
            (new[] { "B" }, "Dock schedule"),
            (new[] { "W", "A", "S", "D" }, "Pan (arrow keys too)"),
            (new[] { "Q", "E" }, "Rotate (hold)"),
            (new[] { "H" }, "This help"),
            (new[] { "Alt", "Enter" }, "Fullscreen"),
        };

        void BuildHelp(VisualElement c, bool tutorialActive)
        {
            modalBox.style.width = 780;
            var head = Ui.Row(8);
            var close = Ui.Btn("×", () => helpOpen = false, false, true, "Close help", 15);
            close.style.backgroundColor = Color.clear;
            Ui.Kids(head, Ui.Grow(Ui.T("Controls", 20, Ui.Ink, true, false)), close);
            c.Add(head);
            var cols = Ui.Row(22, false);
            var left = new VisualElement();
            var right = new VisualElement();
            left.style.width = Length.Percent(48);
            right.style.width = Length.Percent(48);
            Ui.Kids(cols, left, right);
            c.Add(cols);

            HelpHeading(left, "Mouse");
            foreach (var (k, v) in HELP_MOUSE) HelpRow(left, Ui.T(k, 12, Ui.Ink, true, false), v);
            HelpHeading(left, "Orders");
            foreach (var (k, v) in HELP_ORDERS) HelpRow(left, Ui.T(k, 12, Ui.Ink, true), v);

            HelpHeading(right, "Keyboard");
            foreach (var (keys, v) in HELP_KEYS)
            {
                var caps = Ui.Row(0);
                caps.style.flexWrap = Wrap.Wrap;
                foreach (var key in keys) caps.Add(OvKbd(key));
                HelpRow(right, caps, v);
            }
            var tip = Ui.T(tutorialActive
                ? "The guided shift is running: its card sits on the left and walks you through each part of the game; Skip ends it."
                : "Replay the guided shift with New game on the main menu.", 12, Ui.Muted);
            tip.style.marginTop = 12;
            right.Add(tip);

            var goal = Ui.T("Goal: keep shipments on time and the cash flowing. The tabs along the top open each part of the business: Overview, Contracts, Stock, Staff, Upgrades and Performance; click the tab again, or press Esc, to close it. The work comes from the clients you sign in the Contracts tab: check the rush-hour workload before you accept, and keep each client’s on-time share above what they agreed or they walk away. Late orders cost penalties and reputation, and a full warehouse stops inbound unloading. You start in a small unit that only takes vans: with the level and reputation for it, grow it (Upgrades → Warehouse size) into a warehouse for lorries, then a distribution centre for artics, and the bigger contracts follow.", 12, Ui.Muted);
            goal.style.marginTop = 16;
            c.Add(goal);
        }

        static void HelpHeading(VisualElement c, string text)
        {
            var h = Ui.T(text, 14, Ui.Ink, true, false);
            h.style.marginTop = 14;
            h.style.marginBottom = 4;
            c.Add(h);
        }

        static void HelpRow(VisualElement c, VisualElement key, string text)
        {
            var r = Ui.Row(10, false);
            r.style.marginTop = 5;
            key.style.width = 120;
            key.style.flexShrink = 0;
            Ui.Kids(r, key, Ui.Grow(Ui.T(text, 12, Ui.Muted)));
            c.Add(r);
        }

        static Label OvKbd(string key)
        {
            var k = Ui.T(key, 11, Ui.Ink, true, false);
            k.style.backgroundColor = new Color(1, 1, 1, 0.07f);
            OvBorder(k, 1, new Color(1, 1, 1, 0.14f));
            k.style.borderBottomWidth = 2;
            Ui.Round(k, 4);
            Ui.Pad(k, 1, 6);
            k.style.minWidth = 20;
            k.style.unityTextAlign = TextAnchor.MiddleCenter;
            k.style.marginRight = 3;
            k.style.marginBottom = 2;
            return k;
        }

        // ------------------------------------------------------------------------------------------------- decisions

        /// <summary>The answer to a decision, over the button pressed (the card goes once it is decided).</summary>
        void OvPing(Vector2 at, string text, bool ok)
        {
            if (pingLabel == null || string.IsNullOrEmpty(text)) return;
            pingLabel.text = text;
            pingLabel.style.backgroundColor = ok ? new Color(0.13f, 0.15f, 0.2f, 0.97f) : Palette.Hex("#b91c1c");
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

        static string OvHintText(EventOption o, string why) => $"<b>{o.label}:</b> {why ?? o.hint}";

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
            var tone = OvTone(sev);
            var col = Ui.ToneColor(tone);
            var refs = new OvDecision { id = e.id };
            string id = e.id;
            bool fold = foldedEvents.Contains(id);
            string defLabel = e.options.FindFirst(o => o.id == e.defaultOption)?.label ?? "";
            var c = OvCard(col);
            var timer = Ui.T("", 12, Ui.Ink, true, false);
            timer.tooltip = "Real seconds left to decide";
            var toggle = Ui.Btn(fold ? "+" : "–", () => SetFolded(id, !fold), false, true, fold ? "Show the decision" : "Fold to its title", 13);
            toggle.style.backgroundColor = Color.clear;
            c.Add(OvHead(OvSevIcon(sev, 24), "Decision needed", col, timer, toggle));
            refs.timer = timer;
            if (fold)
            {
                // folded by the player: still counting down, and its default still applies when time is up
                var t = new VisualElement();
                t.style.marginTop = 6;
                Ui.Round(t, 5);
                t.Add(Ui.T(e.title, 13, Ui.Ink, true));
                t.Add(Ui.T($"If you don't decide: {defLabel}", 11, Ui.Muted));
                c.Add(Ui.Clickable(t, () => SetFolded(id, false), $"If you don't decide: {defLabel}"));
            }
            else
            {
                var title = Ui.T(e.title, 15, Ui.Ink, true);
                title.style.marginTop = 6;
                c.Add(title);
                var body = Ui.T(e.message, 12, Ui.Muted);
                body.style.marginTop = 3;
                c.Add(body);
                if (e.entity != null)
                {
                    var ent = e.entity;
                    var show = OvLink($"Show {ent.id}", () => OvShow(ent));
                    show.style.marginTop = 4;
                    c.Add(show);
                }
                var opts = new VisualElement();
                opts.style.flexDirection = FlexDirection.Row;
                opts.style.flexWrap = Wrap.Wrap;
                opts.style.marginTop = 8;
                var hints = new VisualElement();
                hints.style.marginTop = 4;
                foreach (var o in e.options)
                {
                    var op = o;
                    string why = OvWhy(o, credit);
                    Button b = null;
                    b = Ui.Btn(o.label, () => ResolveDecision(id, op, b), o.tone == OptionTone.primary, why == null, why ?? o.hint);
                    if (o.tone == OptionTone.danger && why == null) b.style.backgroundColor = DangerBg;
                    b.style.marginRight = 6;
                    b.style.marginBottom = 4;
                    opts.Add(b);
                    var h = Ui.T(OvHintText(o, why), 11, Ui.Muted);
                    h.style.marginTop = 2;
                    hints.Add(h);
                    refs.options.Add((o, b, h));
                }
                c.Add(opts);
                c.Add(hints);
            }
            var bar = Ui.Bar(1, tone, -1, 3);
            bar.style.marginTop = 8;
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
            if (level > seenLevel)
                for (int l = seenLevel + 1; l <= level; l++) (news ??= new List<OvMilestone>()).Add(LevelMilestone(l));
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
                    if (before > 0 && size > before) (news ??= new List<OvMilestone>()).Add(GrowthMilestone(st.siteId, size, st.docks.Count));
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

        /// <summary>What a new network level brings: growing a building, a site to open, new upgrades and new kinds of goods.</summary>
        static OvMilestone LevelMilestone(int level)
        {
            var def = Levels.LevelDef(level);
            var lines = new List<string>();
            foreach (var z in Warehouse.SIZES)
                if (z.requiresLevel == level && z.size > 1)
                    lines.Add($"Grow into a {z.name.ToLowerInvariant()} for {Warehouse.SizeNames(new[] { z.trucks[z.trucks.Length - 1] })} ({Js.S(z.requiresReputation)} reputation, {Format.FmtMoney(z.cost)})");
            foreach (var site in Sites.SITES)
                if (site.unlockLevel == level && site.openCost > 0)
                    lines.Add($"{site.name} can open ({Js.S(site.minReputation)} reputation, {Format.FmtMoney(site.openCost)})");
            var ups = Upgrades.UPGRADES.Filter(u => u.requiresLevel == level).Map(u => u.name.ToLowerInvariant());
            if (ups.Count > 0) lines.Add($"New upgrades: {string.Join(" and ", ups)}");
            var goods = Products.PRODUCTS.Filter(p => p.unlockLevel == level).Map(p => p.name.ToLowerInvariant());
            if (goods.Count > 0) lines.Add($"Clients for {string.Join(", ", goods)}");
            return new OvMilestone
            {
                key = $"level:{level}",
                badge = Js.S(level),
                eyebrow = "Network level up",
                title = $"Level {level}: {def.name}",
                lines = lines,
                open = HudTab.upgrades,
                openLabel = "Open Upgrades",
            };
        }

        /// <summary>What growing a building brought.</summary>
        static OvMilestone GrowthMilestone(string siteId, int size, int docks)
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
                    $"Contract offers up to {Contracts.TierDef(def.maxTier).label.ToLowerInvariant()} size",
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
            var c = OvCard(Blue);
            c.style.backgroundColor = new Color(0.10f, 0.13f, 0.21f, 0.92f);
            var close = Ui.Btn("×", CloseMilestone, false, true, "Close", 14);
            close.style.backgroundColor = Color.clear;
            c.Add(OvHead(OvBadge(m.badge, Blue, 28), m.eyebrow, Palette.Hex("#8fb1ff"), close));
            var title = Ui.T(m.title, 17, Ui.Ink, true);
            title.style.marginTop = 8;
            c.Add(title);
            foreach (var line in m.lines)
            {
                var r = Ui.Row(7, false);
                r.style.marginTop = 6;
                Ui.Kids(r, Ui.T("↑", 12, Ui.ToneColor(Tone.good), true, false), Ui.Grow(Ui.T(line, 12, Ui.Ink)));
                c.Add(r);
            }
            var actions = Ui.Row(8);
            actions.style.marginTop = 12;
            var open = m.open;
            Ui.Kids(actions, Ui.Btn(m.openLabel, () =>
            {
                ShowTab(open);
                CloseMilestone();
            }, true), OvGhost("Continue", CloseMilestone));
            if (milestoneQueue.Count > 1) Ui.Kids(actions, Ui.Spacer(), Ui.T($"+{milestoneQueue.Count - 1} more", 11, Ui.Faint, true, false));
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
                // shown when a day closes at midnight while playing, if the player wants it (Settings)
                if (playing && GameSettings.DayReport) reportDay = d;
            }
            if ((reportDay ?? -1) != reportShown)
            {
                reportShown = reportDay ?? -1;
                BuildReport(net);
            }
            else if (reportXpText != null) UpdateReportXp(net);
        }

        void CloseReport() => reportDay = null;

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
            // an upgrade bought the day before: what it was expected to ease, and what this day showed
            var after = DayReports.AfterAction(states, decisionNotes, careerSession, day);
            // services, off-peak deliveries and rebookings that day, with what the day showed
            var choices = DayReports.YourChoices(states, day);
            var col = Ui.ToneColor(r.tone);
            var good = Ui.ToneColor(Tone.good);
            var bad = Ui.ToneColor(Tone.bad);
            var c = OvCard(col);
            var close = Ui.Btn("×", CloseReport, false, true, "Close", 14);
            close.style.backgroundColor = Color.clear;
            c.Add(OvHead(OvCalendar(col), $"Day {r.day} report", col, close));
            var headline = Ui.T(r.headline, 16, Ui.Ink, true);
            headline.style.marginTop = 6;
            c.Add(headline);

            var net0 = Ui.Row(5);
            net0.style.alignItems = Align.FlexEnd;
            net0.style.marginTop = 6;
            Ui.Kids(net0, Ui.T(Format.FmtMoney(r.net, true), 22, r.net >= 0 ? good : bad, true, false), Ui.T("net", 12, Ui.Muted, false, false));
            if (r.vsPrevious != null)
                Ui.Kids(net0, Ui.T("·", 12, Ui.Muted, false, false), Ui.T(Format.FmtMoney(r.vsPrevious.Value, true, true), 12, r.vsPrevious.Value >= 0 ? good : bad, true, false), Ui.T($"vs day {r.day - 1}", 12, Ui.Muted, false, false));
            c.Add(net0);

            var grid = new VisualElement();
            grid.style.flexDirection = FlexDirection.Row;
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.marginTop = 6;
            void Fig(string label, string value, bool isBad)
            {
                var cell = new VisualElement();
                cell.style.width = Length.Percent(33.3f);
                cell.style.marginTop = 4;
                cell.Add(Ui.T(label, 11, Ui.Muted, false, false));
                cell.Add(Ui.T(value, 13, isBad ? bad : Ui.Ink, true, false));
                grid.Add(cell);
            }
            Fig("Revenue", Format.FmtMoney(r.revenue, false, true), false);
            Fig("Costs", Format.FmtMoney(r.costs, false, true), false);
            Fig("Penalties", Format.FmtMoney(r.penalties, false, true), r.penalties > 0);
            Fig("Shipped", Js.S(r.shipments), false);
            Fig("Late", Js.S(r.late), r.late > 0);
            Fig("On time", r.onTime == null ? "–" : $"{Js.S(JsMath.Round(r.onTime.Value * 100))}%", false);
            c.Add(grid);

            // the day's XP, and how far the company now is from the next network level
            if (r.xp != null)
            {
                var xpBox = new VisualElement();
                xpBox.style.marginTop = 8;
                reportXpText = Ui.T("", 12, Ui.Ink);
                xpBox.Add(reportXpText);
                reportXpBar = Ui.Bar(0, Tone.info, -1, 4);
                reportXpBar.style.marginTop = 4;
                xpBox.Add(reportXpBar);
                reportXpAmount = r.xp.Value;
                c.Add(xpBox);
                UpdateReportXp(net);
            }

            if (r.sites.Count > 0)
            {
                var list = new VisualElement();
                list.style.marginTop = 8;
                foreach (var x in r.sites)
                {
                    var row = Ui.Row(8);
                    row.style.marginTop = 3;
                    Ui.Kids(row, Ui.Grow(Ui.T(x.name, 12, Ui.Ink, false, false)), Ui.T($"{x.shipments} shipped{(x.late > 0 ? $", {x.late} late" : "")}", 12, Ui.Muted, false, false), Ui.T(Format.FmtMoney(x.net, true, true), 12, x.net >= 0 ? good : bad, true, false));
                    list.Add(row);
                }
                c.Add(list);
            }

            void Advice(string label, string bold, string text)
            {
                var box = new VisualElement();
                box.style.marginTop = 8;
                box.style.backgroundColor = new Color(1, 1, 1, 0.04f);
                Ui.Round(box, 6);
                Ui.Pad(box, 6, 8);
                var l = Ui.T(label.ToUpperInvariant(), 10, Ui.Muted, true, false);
                l.style.letterSpacing = 0.6f;
                box.Add(l);
                if (bold != null) box.Add(Ui.T(bold, 12, Ui.Ink, true));
                box.Add(Ui.T(text, 12, Ui.Muted));
                c.Add(box);
            }
            foreach (var line in after) Advice("Since your upgrade", null, line);
            foreach (var line in choices) Advice("Your choices", null, line);
            if (r.advice != null) Advice("Fix first", r.advice.title, r.advice.detail);

            var foot = Ui.Row(6);
            foot.style.marginTop = 10;
            Ui.Kids(foot, Ui.Btn("Performance", () => OpenFromReport(HudTab.performance)));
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
            reportXpText.text = $"<b>+{Format.FmtInt(reportXpAmount)} XP</b> {(next != null ? $"· level {next.level} in {Format.FmtInt(Math.Max(0, next.xp - xp))} XP" : "· top level")}";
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
        };

        /// <summary>
        /// A notice in the left column, under the cards: its severity icon, title and text, a button for what it is about (another
        /// site's notice goes there, a link opens its tab or the goals, a thing is selected and shown), a dismiss button and
        /// a bar that runs down. Information and success stay 4.6 s, warnings 6.5 s, critical notices 9 s; four at most.
        /// </summary>
        void ToastCard(string title, string body, NotificationSeverity severity, EntityRef entity = null, NotificationLink? link = null, string siteId = null)
        {
            if (toasts == null) return;
            var col = Ui.ToneColor(OvTone(severity));
            float life = severity == NotificationSeverity.critical ? 9f : severity == NotificationSeverity.warning ? 6.5f : 4.6f;
            var t = new VisualElement();
            t.style.backgroundColor = Panel;
            t.style.borderLeftWidth = 4;
            t.style.borderLeftColor = col;
            Ui.Round(t, 6);
            t.style.marginBottom = 6;
            t.style.overflow = Overflow.Hidden;
            var row = Ui.Row(10, false);
            row.style.paddingTop = 9;
            row.style.paddingBottom = 10;
            row.style.paddingLeft = 10;
            row.style.paddingRight = 6;
            var text = new VisualElement();
            text.Add(Ui.T(title, 14, Ui.Ink, true));
            if (!string.IsNullOrEmpty(body))
            {
                var b = Ui.T(body, 12, Ui.Muted);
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
                go.style.marginTop = 3;
                text.Add(go);
            }
            var close = Ui.Btn("×", () => t.RemoveFromHierarchy(), false, true, "Dismiss", 14);
            close.style.backgroundColor = Color.clear;
            close.style.color = Ui.Faint;
            Ui.Kids(row, OvSevIcon(severity, 26), Ui.Grow(text), close);
            t.Add(row);
            var timer = new VisualElement { pickingMode = PickingMode.Ignore };
            timer.style.position = Position.Absolute;
            timer.style.left = 0;
            timer.style.bottom = 0;
            timer.style.height = 2;
            timer.style.width = Length.Percent(100);
            timer.style.backgroundColor = new Color(col.r, col.g, col.b, 0.45f);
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
                runner.SwitchSite(siteId);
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
            }
        }

        void UpdateToastTimers()
        {
            float now = Time.unscaledTime;
            for (int i = toastTimers.Count - 1; i >= 0; i--)
            {
                var (fill, start, life) = toastTimers[i];
                if (fill.panel == null || now - start >= life)
                {
                    toastTimers.RemoveAt(i);
                    continue;
                }
                fill.style.width = Length.Percent((1 - (now - start) / life) * 100);
            }
        }

        // ------------------------------------------------------------------------------------------------- goals

        /// <summary>The state word at the end of a row's title line (nothing for a goal that is simply there to be worked on).</summary>
        static string GoalStateWord(GoalState st) => st == GoalState.done ? "Done" : st == GoalState.active ? "Active" : st == GoalState.locked ? "Locked" : "";

        /// <summary>The Overview page's last section: the next few career goals and how close each is. Hidden during the tutorial and once every goal is done.</summary>
        void GoalsCard(VisualElement c)
        {
            var s = runner.Net.Active.state;
            var v = GoalViews.View(runner.Net.States, runner.Net.progress);
            if ((s.tutorial != null && s.tutorial.active) || v.next.Count == 0) return;
            var body = Ui.Section(c, "Goals");
            body.parent[0].Add(OvLink($"{v.done} of {v.total} · {v.chapter}", () => OpenTab(HudTab.goals), "See every goal (G)", Ui.Faint, 11));
            for (int i = 0; i < v.next.Count; i++) GoalItem(body, v.next[i], i == 0);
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
            var head = Ui.Row(8);
            Ui.Kids(head, Ui.Grow(Ui.T(g.title, 12, locked ? Ui.Muted : Ui.Ink, true)), Ui.T(Format.FmtMoney(g.reward, true), 12, Ui.ToneColor(Tone.good), true, false));
            item.Add(head);
            if (locked)
            {
                var r = Ui.Row(5);
                r.style.marginTop = 2;
                var mark = OvLock(Ui.Muted, 12);
                mark.tooltip = "Locked";
                Ui.Kids(r, mark, Ui.Grow(Ui.T(g.reason, 11, Ui.Muted, true)));
                item.Add(r);
            }
            else if (g.note != null) item.Add(Ui.T(g.note, 11, Ui.Muted, true));
            else if (detail) item.Add(Ui.T(g.detail, 12, Ui.Muted));
            if (!string.IsNullOrEmpty(g.progress)) item.Add(GoalMeter(g));
            parent.Add(item);
        }

        static VisualElement GoalMeter(GoalRow g)
        {
            var m = Ui.Row(8);
            m.style.marginTop = 3;
            m.style.maxWidth = 300;
            Ui.Kids(m, Ui.Bar(g.share, Tone.info, -1, 4), Ui.T(g.progress, 11, Ui.Muted, true, false));
            return m;
        }

        /// <summary>Every goal by chapter, done or not, and the achievements under them (the original GoalsDialog: the G key, the Overview's goals, a goal's notice).</summary>
        void GoalsPage(VisualElement c)
        {
            var v = GoalViews.View(runner.Net.States, runner.Net.progress);
            string carried = v.carried > 0
                ? $" {(v.carried == 1 ? "One goal was" : $"{v.carried} goals were")} already met when this career first loaded with goals, so {(v.carried == 1 ? "it counts" : "they count")} as done without a reward."
                : "";
            var sum = Ui.T($"{v.done} of {v.total} done{(v.earned != 0 ? $", {Format.FmtMoney(v.earned)} earned" : "")}. Each pays its reward to the company the moment it is met, at any site.{carried}", 13, Ui.Muted);
            sum.style.marginTop = 8;
            c.Add(sum);
            for (int ch = 0; ch < Goals.GOAL_CHAPTERS.Length; ch++)
            {
                GoalChapter(c, Goals.GOAL_CHAPTERS[ch]);
                foreach (var g in v.rows)
                {
                    if (g.chapter != ch) continue;
                    var mark = new VisualElement();
                    mark.style.width = 22;
                    mark.style.height = 18;
                    mark.style.flexShrink = 0;
                    mark.style.alignItems = Align.Center;
                    mark.style.justifyContent = Justify.Center;
                    mark.tooltip = g.state == GoalState.done ? "Done" : g.state == GoalState.active ? "Active" : g.state == GoalState.locked ? "Locked" : "Available";
                    mark.Add(g.state == GoalState.done ? OvCircleCheck(Ui.ToneColor(Tone.good), 16) : g.state == GoalState.locked ? OvLock(Ui.Faint, 14) : OvRing(g.state == GoalState.active));
                    var text = new VisualElement();
                    var titleRow = Ui.Row(8);
                    string word = GoalStateWord(g.state);
                    Ui.Kids(titleRow, Ui.T(g.title, 13, g.done || g.state == GoalState.locked ? Ui.Muted : Ui.Ink, true), word != "" ? Ui.T(word, 11, Ui.Faint, true, false) : null);
                    text.Add(titleRow);
                    if (g.reason != null || g.note != null)
                    {
                        var why = Ui.T(g.reason ?? g.note, 11, Ui.Muted, true);
                        why.style.marginTop = 2;
                        text.Add(why);
                    }
                    var detail = Ui.T(g.detail, 12, Ui.Muted);
                    detail.style.marginTop = 2;
                    text.Add(detail);
                    if (!string.IsNullOrEmpty(g.progress)) text.Add(GoalMeter(g));
                    var reward = Ui.T(g.carried ? "No reward" : Format.FmtMoney(g.reward, true), 12, g.done ? Ui.Faint : Ui.ToneColor(Tone.good), true, false);
                    if (g.carried) reward.tooltip = "Met before this career had goals, so no reward was paid";
                    GoalListRow(c, mark, text, reward);
                }
            }
            AchievementsList(c);
        }

        static void GoalChapter(VisualElement c, string name)
        {
            var h = Ui.T(name.ToUpperInvariant(), 11, Ui.ToneColor(Tone.accent), true, false);
            h.style.letterSpacing = 0.8f;
            h.style.marginTop = 14;
            h.style.marginBottom = 2;
            c.Add(h);
        }

        static void GoalListRow(VisualElement c, VisualElement mark, VisualElement text, VisualElement end)
        {
            var row = Ui.Row(10, false);
            row.style.paddingTop = 8;
            row.style.paddingBottom = 8;
            row.style.borderBottomWidth = 1;
            row.style.borderBottomColor = Ui.Line;
            Ui.Kids(row, mark, Ui.Grow(text), end);
            c.Add(row);
        }

        /// <summary>The achievements under the goals: three groups, each earned one with its day, a hidden one unnamed until it is.</summary>
        void AchievementsList(VisualElement c)
        {
            var v = SiteViews.AchievementsOf(runner.Net.States, runner.Net.progress);
            var head = Ui.T("Achievements", 17, Ui.Ink, true, false);
            head.style.marginTop = 22;
            head.style.paddingTop = 14;
            head.style.borderTopWidth = 1;
            head.style.borderTopColor = Ui.Line;
            c.Add(head);
            var sum = Ui.T($"{v.done} of {v.total} earned. {(v.barred ? "This career has used the developer tools, so it earns no more." : "Each is earned once, for the company, and a Steam copy will unlock the same ones there.")}", 13, Ui.Muted);
            sum.style.marginTop = 4;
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
                    mark.Add(a.done ? OvCircleCheck(Ui.ToneColor(Tone.good), 16) : OvRing(false));
                    var text = new VisualElement();
                    text.Add(Ui.T(a.title, 13, a.done || a.hidden ? Ui.Muted : Ui.Ink, true));
                    var detail = Ui.T(a.detail, 12, Ui.Muted);
                    detail.style.marginTop = 2;
                    text.Add(detail);
                    GoalListRow(c, mark, text, Ui.T(a.day != null ? $"Day {a.day.Value}" : "", 12, Ui.Faint, true, false));
                }
            }
        }
    }
}
