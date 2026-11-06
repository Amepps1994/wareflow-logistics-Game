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
        Label site, clock, cash, reputation, level, onTime, status;
        readonly Dictionary<int, Button> speedButtons = new Dictionary<int, Button>();
        Button updateButton;
        bool updateShown;
        VisualElement toasts, card;
        Label cardTitle, cardBody, cardTimer;
        VisualElement cardOptions;
        string cardFor;
        readonly List<(VisualElement el, float until)> live = new List<(VisualElement, float)>();

        static readonly Color Panel = new Color(0.09f, 0.11f, 0.14f, 0.88f);
        static readonly Color Ink = new Color(0.93f, 0.95f, 0.97f);
        static readonly Color Muted = new Color(0.68f, 0.72f, 0.78f);
        static readonly Color Blue = Palette.Hex("#2f5fd0");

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
        float fpsSmoothed;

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
            if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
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

        Button SmallButton(string text, System.Action onClick)
        {
            var b = new Button(onClick) { text = text };
            b.style.backgroundColor = new Color(1, 1, 1, 0.08f);
            b.style.color = Ink;
            b.style.fontSize = 13;
            b.style.borderTopWidth = 0;
            b.style.borderBottomWidth = 0;
            b.style.borderLeftWidth = 0;
            b.style.borderRightWidth = 0;
            Round(b, 4);
            Pad(b, 3, 8);
            b.style.marginLeft = 2;
            b.style.marginRight = 2;
            return b;
        }

        void Build()
        {
            var root = doc.rootVisualElement;
            root.Clear();
            root.style.flexGrow = 1;
            root.pickingMode = PickingMode.Ignore;
            BuildLabels(root);

            // the top bar
            var bar = new VisualElement();
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.alignItems = Align.Center;
            bar.style.backgroundColor = Panel;
            Pad(bar, 6, 12);
            site = Text("", 15, Ink, true);
            clock = Text("", 15);
            bar.Add(site);
            bar.Add(clock);
            foreach (var s in new[] { 0, 1, 2, 4, 8 })
            {
                int sp = s;
                var b = SmallButton(s == 0 ? "Pause" : $"{s}×", () => runner.SetSpeed(sp));
                speedButtons[s] = b;
                bar.Add(b);
            }
            var gap = new VisualElement();
            gap.style.flexGrow = 1;
            bar.Add(gap);
            cash = Text("", 15, Ink, true);
            reputation = Text("");
            level = Text("");
            onTime = Text("");
            bar.Add(cash);
            bar.Add(reputation);
            bar.Add(level);
            bar.Add(onTime);
            bar.Add(SmallButton("Save", () => Toast(runner.Save() ? "Saved" : "Could not save", runner.Slot > 0 ? $"Slot {runner.Slot}" : "This game is not in a save slot", NotificationSeverity.info)));
            // back to the title screen (the career is saved first)
            bar.Add(SmallButton("Menu", () => runner.OpenTitle()));
            // a newer release, once the launch check finds one: the release page opens in the browser
            updateButton = SmallButton("", () =>
            {
                var u = UpdateCheck.Result;
                if (u != null) Application.OpenURL(u.url);
            });
            updateButton.style.backgroundColor = Blue;
            updateButton.style.display = DisplayStyle.None;
            bar.Add(updateButton);
            root.Add(bar);
            BuildTabs(root);

            // a line of counts under the tabs, on a backing so it reads over the world
            status = Text("", 12, Muted);
            status.style.alignSelf = Align.FlexStart;
            status.style.backgroundColor = new Color(0.06f, 0.075f, 0.095f, 0.75f);
            Round(status, 4);
            Pad(status, 3, 8);
            status.style.marginLeft = 10;
            status.style.marginTop = 6;
            root.Add(status);

            // toasts, top left under the tabs (the operations panel has the right)
            toasts = new VisualElement();
            toasts.style.position = Position.Absolute;
            toasts.style.left = 12;
            toasts.style.top = 104;
            toasts.style.width = 380;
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
            card.style.backgroundColor = Panel;
            Round(card, 8);
            Pad(card, 12, 16);
            cardTitle = Text("", 16, Ink, true);
            cardBody = Text("", 13, Muted);
            cardBody.style.whiteSpace = WhiteSpace.Normal;
            cardBody.style.marginTop = 4;
            cardTimer = Text("", 12, Muted);
            cardTimer.style.marginTop = 6;
            cardOptions = new VisualElement();
            cardOptions.style.flexDirection = FlexDirection.Row;
            cardOptions.style.flexWrap = Wrap.Wrap;
            cardOptions.style.marginTop = 8;
            card.Add(cardTitle);
            card.Add(cardBody);
            card.Add(cardOptions);
            card.Add(cardTimer);
            card.style.display = DisplayStyle.None;
            root.Add(card);
            BuildPanel(root);
            // the frame counter (Settings), bottom left
            fps = Text("", 11, Muted);
            fps.style.position = Position.Absolute;
            fps.style.left = 10;
            fps.style.bottom = 8;
            fps.pickingMode = PickingMode.Ignore;
            root.Add(fps);
            BuildTitle(root);
            // the orders menu, the command ping and the collapsed panel's strip (HudContextMenu.cs)
            BuildWorldUi(root);
            // hover hints on top of everything (UI Toolkit shows tooltips in the editor only)
            BuildTooltip(root);
        }

        void Toast(string title, string body, NotificationSeverity severity)
        {
            var t = new VisualElement();
            t.style.backgroundColor = Panel;
            t.style.borderLeftWidth = 4;
            t.style.borderLeftColor = severity == NotificationSeverity.critical ? Palette.Hex("#d64545") : severity == NotificationSeverity.warning ? Palette.Hex("#f2c230") : severity == NotificationSeverity.success ? Palette.Hex("#1f9d62") : Blue;
            Round(t, 6);
            Pad(t, 8, 10);
            t.style.marginBottom = 6;
            var head = Text(title, 14, Ink, true);
            head.style.whiteSpace = WhiteSpace.Normal;
            t.Add(head);
            if (!string.IsNullOrEmpty(body))
            {
                var b = Text(body, 12, Muted);
                b.style.whiteSpace = WhiteSpace.Normal;
                b.style.marginTop = 2;
                t.Add(b);
            }
            toasts.Insert(0, t);
            live.Add((t, Time.unscaledTime + 7));
            while (toasts.childCount > 5) toasts.RemoveAt(toasts.childCount - 1);
        }

        void Update()
        {
            if (runner?.Net == null || doc.rootVisualElement == null) return;
            var net = runner.Net;
            var s = net.Active.state;
            site.text = s.siteName;
            clock.text = $"Day {s.day} · {Format.ClockString(s.time)}";
            foreach (var kv in speedButtons) kv.Value.style.backgroundColor = kv.Key == runner.speed ? Blue : new Color(1, 1, 1, 0.08f);
            cash.text = Format.FmtMoney(s.economy.cash);
            cash.style.color = s.economy.cash < 0 ? Palette.Hex("#ff7a7a") : Ink;
            reputation.text = $"Reputation {Js.S(JsMath.Round(s.reputation))}";
            level.text = $"Level {net.progress.level} · {Format.FmtInt(net.progress.xp)} XP";
            onTime.text = $"On time {Format.FmtPct(MetricsSystem.OnTimeRate(s) * 100, 0)}";
            int onSite = s.trucks.CountWhere(Helpers.IsOnSite);
            int busy = s.forklifts.CountWhere(f => f.status != ForkliftStatus.idle && f.status != ForkliftStatus.charging);
            status.text = $"{onSite} trucks on site · {busy}/{s.forklifts.Count} forklifts busy · {s.progress.shipmentsCompleted} shipments done{(net.GameOver ? " · GAME OVER: the credit line is used up" : "")}";

            foreach (var e in runner.frameEffects)
                if (e is ToastEffect te) Toast(te.title, te.body, te.severity);
            ShowUpdate();
            UpdateTitle();
            UpdateTutorial(s);
            UpdateTooltip();
            fpsSmoothed = Mathf.Lerp(fpsSmoothed, 1f / Mathf.Max(1e-4f, Time.unscaledDeltaTime), 0.05f);
            fps.style.display = GameSettings.ShowFps ? DisplayStyle.Flex : DisplayStyle.None;
            if (GameSettings.ShowFps) fps.text = $"{Mathf.RoundToInt(fpsSmoothed)} fps";
            UpdateLabels(s, runner.frameEffects);
            for (int i = live.Count - 1; i >= 0; i--)
            {
                if (Time.unscaledTime < live[i].until) continue;
                live[i].el.RemoveFromHierarchy();
                live.RemoveAt(i);
            }

            UpdatePanel();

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
                // the game waits while a decision is open, if the player asked for that (Settings)
                if (GameSettings.PauseForDecisions && !runner.InTitle) runner.SetSpeed(0);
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
                    if (op.tone == OptionTone.primary) b.style.backgroundColor = Blue;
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
