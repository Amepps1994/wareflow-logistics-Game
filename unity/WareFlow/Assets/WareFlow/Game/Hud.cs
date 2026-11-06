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
    /// time), toasts for the notices the simulation raises, and the decision card for an open event with its options.
    /// The panels of the original HUD (docks, trucks, stock, staff, contracts, upgrades, goals) come next.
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
        VisualElement toasts, card;
        Label cardTitle, cardBody, cardTimer;
        VisualElement cardOptions;
        string cardFor;
        readonly List<(VisualElement el, float until)> live = new List<(VisualElement, float)>();

        // the original HUD's light glass and ink (Theme holds the tokens)
        static readonly Color Panel = Theme.PaperGlass;
        static readonly Color Ink = Theme.Ink900;
        static readonly Color Muted = Theme.Ink500;
        static readonly Color Blue = Theme.Blue600;

        void Awake()
        {
            runner = GetComponent<GameRunner>();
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
            GameSettings.Changed += key =>
            {
                if (key == "uiScale") ApplyUiScale();
            };
        }

        Vector2Int baseReference;
        Label fps;

        /// <summary>The interface size setting: the HUD drawn at 90 %, 100 % or 115 % (against the screen it scales with).</summary>
        void ApplyUiScale()
        {
            var ps = doc != null ? doc.panelSettings : null;
            if (ps == null || ps.scaleMode != PanelScaleMode.ScaleWithScreenSize || baseReference.x <= 0) return;
            float f = GameSettings.UiScaleFactor;
            ps.referenceResolution = new Vector2Int(Mathf.RoundToInt(baseReference.x / f), Mathf.RoundToInt(baseReference.y / f));
        }

        void Start()
        {
            Build();
            // once per launch, unless the player turned it off (and never in batch runs: screenshots and checks)
            if (!Application.isBatchMode && runner.CheckForUpdates) UpdateCheck.Start(Application.version);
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

        bool OvSpeedStyled;

        /// <summary>
        /// The speed buttons as the original's segmented control (TopBar's Segmented, md): a light track, the chosen speed
        /// raised in white, the others in mid ink. Run after the top bar's own update, which marks the chosen one.
        /// </summary>
        void OvSpeedLook()
        {
            if (runner == null || speedButtons.Count == 0) return;
            if (!OvSpeedStyled)
            {
                OvSpeedStyled = true;
                // primitives' .segmented: an ink-100 track, 2 px round and between the segments, radius 9
                bool first = true;
                foreach (var kv in speedButtons)
                {
                    var b = kv.Value;
                    b.style.marginLeft = first ? 0 : 2;
                    b.style.marginRight = 0;
                    first = false;
                    var track = b.parent;
                    if (track == null) continue;
                    track.style.backgroundColor = Theme.Ink100;
                    Round(track, 9);
                    Pad(track, 2, 2);
                }
            }
            foreach (var kv in speedButtons) StyleOv.Dress(kv.Value, kv.Key == runner.speed ? StyleOv.Kind.segmentOn : StyleOv.Kind.segment);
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

            // the decision card, bottom centre
            card = new VisualElement();
            card.style.position = Position.Absolute;
            card.style.bottom = 24;
            card.style.left = new Length(50, LengthUnit.Percent);
            card.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
            card.style.width = 520;
            // LeftStack.module.css .card.event: white, the hairline, the large radius, a blue edge on the left
            card.style.backgroundColor = Theme.Paper;
            Theme.Border(card, Theme.Hairline);
            card.style.borderLeftWidth = 4;
            card.style.borderLeftColor = Theme.Blue600;
            Round(card, Theme.RadiusLg);
            card.style.paddingTop = 12;
            card.style.paddingBottom = 13;
            card.style.paddingLeft = 14;
            card.style.paddingRight = 14;
            // .title (the sub-heading size, extra bold), .body (the meta size in mid ink), .timerText (bold, quieter)
            cardTitle = Text("", Theme.FsSub, Ink);
            Theme.Weight(cardTitle, 800);
            cardBody = Text("", Theme.FsMeta, Theme.Ink600);
            cardBody.style.whiteSpace = WhiteSpace.Normal;
            cardBody.style.marginTop = 3;
            cardTimer = Text("", Theme.FsMeta, Muted);
            Theme.Weight(cardTimer, 700);
            cardTimer.style.marginTop = 8;
            cardOptions = new VisualElement();
            cardOptions.style.flexDirection = FlexDirection.Row;
            cardOptions.style.flexWrap = Wrap.Wrap;
            cardOptions.style.marginTop = 10;
            card.Add(cardTitle);
            card.Add(cardBody);
            card.Add(cardOptions);
            card.Add(cardTimer);
            card.style.display = DisplayStyle.None;
            root.Add(card);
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
            // hover hints on top of everything (UI Toolkit shows tooltips in the editor only)
            BuildTooltip(root);
        }

        /// <summary>A notice (HudOverlays.ToastCard: icon, dismiss, timer, and a button when it has a link or a thing to show).</summary>
        void Toast(string title, string body, NotificationSeverity severity) => ToastCard(title, body, severity);

        void Update()
        {
            if (runner?.Net == null || doc.rootVisualElement == null) return;
            var net = runner.Net;
            var s = net.Active.state;
            // site, clock, speeds, weather, cash, bell and the career tracker; decision pauses (HudTopBar)
            UpdateTopBar(net, s);
            // the speed buttons in the original's segmented look, over what the top bar's update gave them
            OvSpeedLook();
            // ('[' and ']' or the network menu may have switched sites)
            s = net.Active.state;
            onTime.text = $"On time {Format.FmtPct(MetricsSystem.OnTimeRate(s) * 100, 0)}";
            int onSite = s.trucks.CountWhere(Helpers.IsOnSite);
            int busy = s.forklifts.CountWhere(f => f.status != ForkliftStatus.idle && f.status != ForkliftStatus.charging);
            status.text = $"{onSite} trucks on site · {busy}/{s.forklifts.Count} forklifts busy · {s.progress.shipmentsCompleted} shipments done{(net.GameOver ? " · GAME OVER: the credit line is used up" : "")}";

            foreach (var e in runner.frameEffects)
                if (e is ToastEffect te) ToastCard(te.title, te.body, te.severity, te.entity, te.link, te.siteId);
            ShowUpdate();
            UpdateTitle();
            UpdateTutorial(s);
            UpdateTooltip();
            // the search box, the camera toolbar, the debug panel, the frame counter and the running-slowly notice (HudDebug)
            UpdatePlayerTools(s);
            UpdateLabels(s, runner.frameEffects);
            for (int i = live.Count - 1; i >= 0; i--)
            {
                if (Time.unscaledTime < live[i].until) continue;
                live[i].el.RemoveFromHierarchy();
                live.RemoveAt(i);
            }

            UpdatePanel();
            UpdateOverlays(s);
            // the tab the guided shift asks for (HudTopBar), over the colours UpdatePanel gives the tabs
            UpdateTabCoach(s);

            // the open decision at the site on screen
            GameEvent open = null;
            foreach (var ev in s.events) if (!ev.resolved) { open = ev; break; }
            if (open == null)
            {
                card.style.display = DisplayStyle.None;
                cardFor = null;
                return;
            }
            card.style.display = DisplayStyle.Flex;
            if (cardFor != open.id)
            {
                cardFor = open.id;
                // (pausing for it, and carrying on once it is settled, is HudTopBar's WatchDecisionPauses)
                cardTitle.text = open.title;
                cardBody.text = open.message;
                cardOptions.Clear();
                foreach (var op in open.options)
                {
                    string id = op.id, evId = open.id;
                    var b = SmallButton(op.label, () =>
                    {
                        var r = runner.Commands.ResolveEvent(evId, id);
                        if (!r.ok) Toast("Not possible", r.message, NotificationSeverity.warning);
                    });
                    // the option's variant (primitives' .btn-primary, .btn-danger, else .btn-secondary), 6 px apart
                    if (op.tone == OptionTone.primary) StyleOv.Dress(b, StyleOv.Kind.primary);
                    else if (op.tone == OptionTone.danger) StyleOv.Dress(b, StyleOv.Kind.danger);
                    b.style.marginRight = 6;
                    b.style.marginBottom = 6;
                    b.tooltip = op.hint;
                    cardOptions.Add(b);
                }
            }
            double left = Network.RealSecondsLeft(JsMath.Round(open.expiresAt - s.time), runner.speed);
            var def = open.options.FindFirst(o => o.id == open.defaultOption);
            cardTimer.text = $"{Js.S(left)} s to decide; then {def?.label ?? open.defaultOption}.";
        }
    }
}
