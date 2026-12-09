using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Game
{
    /// <summary>
    /// The HUD in UI Toolkit, built in code (no UXML yet): the top bar (site, clock, speed, cash, reputation, level, on
    /// time), the line of counts under the tabs and toasts for the notices the simulation raises. The tabs and the
    /// operations panel, the decision cards, dialogs and day report and the rest are its other parts (HudPanel,
    /// HudOverlays and the files beside them).
    /// </summary>
    [RequireComponent(typeof(GameRunner))]
    public sealed partial class Hud : MonoBehaviour
    {
        GameRunner runner;
        UIDocument doc;
        Label onTime, status;
        readonly Dictionary<int, Button> speedButtons = new Dictionary<int, Button>();
        Button updateButton;
        bool updateShown;
        VisualElement toasts;
        readonly List<(VisualElement el, float until)> live = new List<(VisualElement, float)>();

        // the original HUD's light glass and ink (Theme holds the tokens, high contrast's too)
        static Color Panel => Theme.PaperGlass;
        static Color Ink => Theme.Ink900;
        static Color Muted => Theme.Ink500;
        static Color Blue => Theme.Blue600;

        void Awake()
        {
            runner = GetComponent<GameRunner>();
            // high contrast's colours, before anything is built (the setting is read when the HUD starts)
            Theme.UseHighContrast(GameSettings.HighContrast);
            // the panel settings asset carries the default runtime theme (fonts and controls); SceneTools makes it
            var settings = Resources.Load<PanelSettings>("WareFlowPanel");
            if (settings == null)
            {
                Debug.LogWarning("WareFlow: Resources/WareFlowPanel is missing (WareFlow > Create main scene makes it); the HUD has no theme.");
                settings = ScriptableObject.CreateInstance<PanelSettings>();
                settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                settings.referenceResolution = new Vector2Int(1920, 1080);
                settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                settings.match = 0.5f;
            }
            doc = gameObject.GetComponent<UIDocument>();
            if (doc == null)
            {
                doc = gameObject.AddComponent<UIDocument>();
                doc.enabled = false;
            }
            settings = Instantiate(settings);
            baseReference = settings.referenceResolution;
            doc.panelSettings = settings;
            doc.enabled = true;
            ApplyUiScale();
            uiScaleChanged = key =>
            {
                if (key == "uiScale") ApplyUiScale();
            };
            GameSettings.Changed += uiScaleChanged;
        }

        /// <summary>
        /// The HUD's listeners on the settings (the interface size here, the title screen's and the developer tools'),
        /// taken off again when the HUD goes: with domain reload off, the static event outlives the play session.
        /// </summary>
        System.Action<string> uiScaleChanged, titleSettingsChanged, toolsSettingsChanged;

        void OnDestroy()
        {
            GameSettings.Changed -= uiScaleChanged;
            GameSettings.Changed -= titleSettingsChanged;
            GameSettings.Changed -= toolsSettingsChanged;
        }

        Vector2Int baseReference;
        Label fps;

        /// <summary>
        /// The interface size setting: the HUD drawn at 90 %, 100 %, 115 %, 125 % or 150 % (against the screen it scales
        /// with); the two largest only as far as the window leaves the HUD room (Accessibility.EffectiveUiScale), worked
        /// out again when the window's size changes (UpdateAccess).
        /// </summary>
        void ApplyUiScale()
        {
            var ps = doc != null ? doc.panelSettings : null;
            uiScaleScreen = new Vector2Int(Screen.width, Screen.height);
            if (ps == null || ps.scaleMode != PanelScaleMode.ScaleWithScreenSize || baseReference.x <= 0) return;
            float f = GameSettings.UiScaleFactor;
            if (ps.screenMatchMode == PanelScreenMatchMode.MatchWidthOrHeight)
            {
                var room = Accessibility.LayoutAtStandard(Screen.width, Screen.height, baseReference.x, baseReference.y, ps.match);
                f = Accessibility.EffectiveUiScale(f, room.width, room.height);
            }
            uiScaleApplied = f;
            var want = new Vector2Int(Mathf.RoundToInt(baseReference.x / f), Mathf.RoundToInt(baseReference.y / f));
            if (ps.referenceResolution != want) ps.referenceResolution = want;
        }

        void Start()
        {
            // the running marker, if the data folder was not known before the scene loaded (ProblemReporter: once per run),
            // so the title screen built next knows whether the last run closed
            ProblemReporter.Begin();
            Build();
            // the GitHub copy checks once per launch, unless the player turned it off (and never in batch runs: screenshots
            // and checks); the Steam copy never does, as Steam keeps it up to date (BuildChannel), and its log says so
            if (BuildChannel.Steam) Debug.Log("WareFlow: the Steam copy; Steam keeps it up to date, so it never asks GitHub for a newer release.");
            else if (!Application.isBatchMode && runner.CheckForUpdates) UpdateCheck.Start(Application.version);
        }

        /// <summary>The top bar's update button and a notice, the first time a newer release is found.</summary>
        void ShowUpdate()
        {
            if (updateShown || updateButton == null) return;
            var u = UpdateCheck.Result;
            if (u == null) return;
            updateShown = true;
            updateButton.text = $"WareFlow {u.version} is out · Get it";
            updateButton.tooltip = UpdateCheck.Text(u, Application.version);
            updateButton.style.display = DisplayStyle.Flex;
            Toast($"WareFlow {u.version} is out", UpdateCheck.Text(u, Application.version) + " Get it opens the release page.", NotificationSeverity.info);
        }

        /// <summary>The HUD's document (the screenshot tool renders it to a texture).</summary>
        public UIDocument Document => doc;

        static Label Text(string text, int size = 14, Color? color = null, bool bold = false)
        {
            var l = new Label(text);
            l.style.fontSize = size;
            l.style.color = color ?? Ink;
            if (bold) Theme.Weight(l, 700);
            l.style.marginRight = 14;
            return l;
        }

        static void Pad(VisualElement e, float v, float h)
        {
            e.style.paddingTop = v;
            e.style.paddingBottom = v;
            e.style.paddingLeft = h;
            e.style.paddingRight = h;
        }

        static void Round(VisualElement e, float r)
        {
            e.style.borderTopLeftRadius = r;
            e.style.borderTopRightRadius = r;
            e.style.borderBottomLeftRadius = r;
            e.style.borderBottomRightRadius = r;
        }

        /// <summary>A small button (primitives' .btn-secondary .btn-sm: white, a light line, dark ink, blue under the pointer).</summary>
        Button SmallButton(string text, System.Action onClick)
        {
            var b = new Button(onClick) { text = text };
            StyleOv.Dress(b, StyleOv.Kind.secondary);
            return b;
        }

        void Build()
        {
            var root = doc.rootVisualElement;
            root.Clear();
            root.style.flexGrow = 1;
            root.pickingMode = PickingMode.Ignore;
            // Barlow and dark ink for everything in the HUD (TopBar.module.css, tokens.css)
            Theme.ApplyRoot(root);
            BuildLabels(root);

            // the top bar
            var bar = new VisualElement();
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.alignItems = Align.Center;
            // TopBar.module.css .bar: near-white, a faint line under it
            bar.style.backgroundColor = new Color(1, 1, 1, 0.97f);
            bar.style.borderBottomWidth = 1;
            bar.style.borderBottomColor = new Color(20 / 255f, 32 / 255f, 59 / 255f, 0.07f);
            Pad(bar, 6, 12);
            // the site and its network menu, the clock and the speeds, the weather; the cash and the bell (HudTopBar)
            BuildSiteButton(bar);
            BuildClock(bar);
            BuildWeatherChip(bar);
            var gap = new VisualElement();
            gap.style.flexGrow = 1;
            bar.Add(gap);
            BuildCashChip(bar);
            onTime = Text("");
            bar.Add(onTime);
            BuildBell(bar);
            // (Save now and Main menu are in the account menu under the profile badge, as in the original: HudProfile)
            // a newer release, once the launch check finds one: the release page opens in the browser
            updateButton = SmallButton("", () =>
            {
                var u = UpdateCheck.Result;
                if (u != null) Application.OpenURL(u.url);
            });
            StyleOv.Dress(updateButton, StyleOv.Kind.primary);
            updateButton.style.marginLeft = 8;
            updateButton.style.display = DisplayStyle.None;
            bar.Add(updateButton);
            root.Add(bar);
            BuildTabs(root);

            // a line of counts under the tabs, on a backing so it reads over the world
            status = Text("", 12, Muted);
            status.style.alignSelf = Align.FlexStart;
            status.style.backgroundColor = Theme.PaperGlass;
            Theme.Border(status, Theme.Hairline);
            Round(status, Theme.RadiusSm);
            Pad(status, 3, 8);
            status.style.marginLeft = 10;
            status.style.marginTop = 6;
            root.Add(status);

            // toasts, top left under the tabs (the operations panel has the right)
            toasts = new VisualElement();
            toasts.style.position = Position.Absolute;
            toasts.style.left = 12;
            toasts.style.top = 104;
            // Toasts.module.css .stack: 330 px, 8 px between the notices (ToastCard)
            toasts.style.width = 330;
            toasts.pickingMode = PickingMode.Ignore;
            root.Add(toasts);
            // the tutorial card above them, top left (HudTutorial)
            BuildLeftStack(root);
            BuildPanel(root);
            // the search box in the bar and its list, the camera toolbar and the debug panel (HudDebug, HudSearch, HudControls)
            BuildPlayerTools(root, bar);
            // the network menu and the notifications list, over the panel (HudTopBar)
            BuildTopBarMenus(root);
            // the frame counter (Settings), bottom centre (HudDebug)
            BuildFpsMeter(root);
            // the dialogs (game over, controls), the decision, milestone and day report cards (HudOverlays)
            BuildOverlays(root);
            BuildTitle(root);
            // the orders menu, the command ping and the collapsed panel's strip (HudContextMenu.cs)
            BuildWorldUi(root);
            // high contrast's ring round the control in use, over the dialogs and the title screen (HudAccess)
            BuildFocusRing(root);
            // hover hints on top of everything (UI Toolkit shows tooltips in the editor only)
            BuildTooltip(root);
            // the note that the HUD is hidden for a screenshot and how to bring it back, the one part drawn while the rest is not (HudKeys)
            BuildHudHiddenNote(root);
        }

        /// <summary>A notice (HudOverlays.ToastCard: icon, dismiss, timer, and a button when it has a link or a thing to show).</summary>
        void Toast(string title, string body, NotificationSeverity severity) => ToastCard(title, body, severity);

        void Update()
        {
            if (runner?.Net == null || doc.rootVisualElement == null) return;
            var net = runner.Net;
            var s = net.Active.state;
            long t = BenchSections.Start();
            // site, clock, speeds, weather, cash, bell and the career tracker; decision pauses (HudTopBar)
            UpdateTopBar(net, s);
            BenchSections.Lap(BenchSections.HUD_TOP, ref t);
            // pause while reading, the interface size against the window's, high contrast's focus ring (HudAccess)
            UpdateAccess(net);
            // ('[' and ']' or the network menu may have switched sites)
            s = net.Active.state;
            // the HUD hidden for a screenshot comes back for a decision just come up (the top bar's watch above), the game held
            // for a page, a dialog, the orders menu or the title screen, and its note goes when its time is up (HudKeys)
            WatchHudHidden(net);
            onTime.text = $"On time {Format.FmtPct(MetricsSystem.OnTimeRate(s) * 100, 0)}";
            // broken and in-service forklifts are counted apart as down, not as busy (Sim/UiModel/StatusLine)
            status.text = Sim.UiModel.StatusLine.Text(s, net.GameOver);

            foreach (var e in runner.frameEffects)
                if (e is ToastEffect te) ToastCard(te.title, te.body, te.severity, te.entity, te.link, te.siteId);
            ShowUpdate();
            UpdateTitle();
            UpdateTutorial(s);
            UpdateTooltip();
            // the search box, the camera toolbar, the debug panel, the frame counter and the running-slowly notice (HudDebug)
            UpdatePlayerTools(s);
            BenchSections.Lap(BenchSections.HUD_REST, ref t);
            UpdateLabels(s, runner.frameEffects);
            BenchSections.Lap(BenchSections.HUD_LABELS, ref t);
            for (int i = live.Count - 1; i >= 0; i--)
            {
                if (Time.unscaledTime < live[i].until) continue;
                live[i].el.RemoveFromHierarchy();
                live.RemoveAt(i);
            }

            UpdatePanel();
            BenchSections.Lap(BenchSections.HUD_PANEL, ref t);
            // the decision cards in the left column, the dialogs, milestones and the day report (HudOverlays; pausing for
            // a decision and carrying on once it is settled is HudTopBar's WatchDecisionPauses)
            UpdateOverlays(s);
            BenchSections.Lap(BenchSections.HUD_OVERLAYS, ref t);
            // the tab the guided shift asks for (HudTopBar), over the colours UpdatePanel gives the tabs
            UpdateTabCoach(s);
            BenchSections.Lap(BenchSections.HUD_REST, ref t);
        }
    }
}
