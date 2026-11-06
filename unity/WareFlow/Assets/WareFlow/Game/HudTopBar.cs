using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Tutorial;

namespace WareFlow.Game
{
    /// <summary>
    /// The top bar's own pieces (the original `components/ui/TopBar.tsx`, and NavTabs' CareerTracker and coach): the site
    /// button with the network menu (go to an open site, open a new one; '[' and ']' go to the previous or next open
    /// site), the clock with its Live / Paused / 2× chip and the speed buttons, the weather with the day's forecast, the
    /// cash with what is left of the credit line, the notifications bell and its list, the career tracker at the right of
    /// the tabs, and the highlight on the tab the guided shift asks the player to open.
    ///
    /// Also what keeps the HUD in step with the career on screen (the original `startCareer.ts`, `usePauseForDecisions`
    /// and `usePauseInBackground`): a clean HUD when a career starts or loads, with the guided shift's delivery tracked;
    /// pausing for a decision and carrying on at the same speed once it is settled; and stopping while the window is
    /// minimised, as the original does whatever Pause in the background says.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>The shipment the guided shift tracks from the start (the arriving truck's).</summary>
        const string GUIDED_SHIPMENT = "SHP-78466";

        enum TopMenu { none, site, notifications }

        TopMenu topMenu;
        bool topMenuDirty;
        float topMenuRefreshAt, topSlowAt;

        VisualElement siteButton, siteAlertDot, sitePop;
        Label siteCode, siteName, siteSub;
        bool siteHover;
        /// <summary>Why a site could not be opened, shown in its row of the network menu.</summary>
        (string id, string text)? siteMessage;

        VisualElement liveChip, liveDot;
        HudGlyphView livePause;
        Label liveText, liveClock, liveDay;
        string liveKey;

        VisualElement weatherChip;
        HudGlyphView weatherIcon;
        Label weatherLabel, weatherUntil, weatherTemp;

        VisualElement cashChip;
        Label cashValue, cashSub;
        string cashKey;

        Button bellButton;
        Label bellBadge;
        int bellUnread = -1;
        VisualElement notifPop;
        ScrollView notifScroll;

        Label topPing;
        float topPingUntil;

        VisualElement careerTracker, careerTrackerXpFill, careerTrackerSize;
        Label careerTrackerLevel, careerTrackerName, careerTrackerXp, careerTrackerRep, careerTrackerSizeText;

        HudTab? coached;

        static readonly Color BarCoachBlue = Palette.Hex("#2554e8");
        static readonly Color BarCoachInk = Palette.Hex("#8fb1ff");

        // -------------------------------------------------------------------------------------------------------------
        // Building the bar

        /// <summary>The site on screen: its code (with a dot when another open site needs attention), name and fill; a click opens the network menu.</summary>
        void BuildSiteButton(VisualElement bar)
        {
            // a practice run's chip first, where the original's sits before the site (HudProfile)
            BuildPracticeChip(bar);
            siteButton = Ui.Row(8);
            Ui.Round(siteButton, 6);
            Ui.Pad(siteButton, 2, 8);
            siteButton.style.marginRight = 10;
            var code = new VisualElement();
            siteCode = Ui.T("", 11, Color.white, true, false);
            siteCode.style.backgroundColor = Ui.Blue;
            Ui.Round(siteCode, 4);
            Ui.Pad(siteCode, 3, 5);
            code.Add(siteCode);
            siteAlertDot = new VisualElement { pickingMode = PickingMode.Ignore };
            siteAlertDot.style.position = Position.Absolute;
            siteAlertDot.style.top = -3;
            siteAlertDot.style.right = -3;
            siteAlertDot.style.width = 9;
            siteAlertDot.style.height = 9;
            Ui.Round(siteAlertDot, 4.5f);
            siteAlertDot.style.backgroundColor = Ui.ToneColor(Tone.warn);
            BarUi.Border(siteAlertDot, 2, Panel);
            siteAlertDot.style.display = DisplayStyle.None;
            code.Add(siteAlertDot);
            var text = new VisualElement();
            siteName = Ui.T("", 12, Ui.Ink, true, false);
            siteSub = Ui.T("", 10, Ui.Muted, false, false);
            text.Add(siteName);
            text.Add(siteSub);
            Ui.Kids(siteButton, code, text, new HudGlyphView(HudGlyph.chevron, 14, Ui.Muted));
            siteButton.RegisterCallback<PointerEnterEvent>(_ => siteHover = true);
            siteButton.RegisterCallback<PointerLeaveEvent>(_ => siteHover = false);
            siteButton.RegisterCallback<ClickEvent>(_ => ToggleTopMenu(TopMenu.site));
            bar.Add(siteButton);
        }

        static readonly (int speed, string title)[] BAR_SPEEDS =
        {
            (0, "Pause (Space)"),
            (1, "Normal speed, 1× · key 1"),
            (2, "Double speed, 2× · key 2"),
            (4, $"Fast, 4× · key 3: slows to {Network.FAST_FORWARD_DECISION_SPEED}× while a decision is open"),
            (8, $"Fast-forward, 8× · key 4: slows to {Network.FAST_FORWARD_DECISION_SPEED}× while a decision is open"),
        };

        /// <summary>The clock (Live, Paused, or 2× while a decision eases a fast-forward), the day, and the speed buttons.</summary>
        void BuildClock(VisualElement bar)
        {
            liveChip = Ui.Row(0);
            Ui.Round(liveChip, 14);
            Ui.Pad(liveChip, 4, 10);
            liveChip.style.marginRight = 6;
            liveDot = new VisualElement();
            liveDot.style.width = 7;
            liveDot.style.height = 7;
            Ui.Round(liveDot, 3.5f);
            livePause = new HudGlyphView(HudGlyph.pause, 12, Ui.ToneColor(Tone.warn));
            livePause.style.display = DisplayStyle.None;
            liveText = Ui.T("Live", 12, Ui.Ink, true, false);
            liveText.style.marginLeft = 6;
            liveClock = Ui.T("", 15, Ui.Ink, true, false);
            liveClock.style.marginLeft = 8;
            liveDay = Ui.T("", 12, Ui.Muted, false, false);
            liveDay.style.marginLeft = 8;
            liveDay.style.paddingLeft = 8;
            liveDay.style.borderLeftWidth = 1;
            liveDay.style.borderLeftColor = new Color(1, 1, 1, 0.18f);
            liveChip.Add(liveDot);
            liveChip.Add(livePause);
            liveChip.Add(liveText);
            liveChip.Add(liveClock);
            liveChip.Add(liveDay);
            bar.Add(liveChip);

            var speeds = new VisualElement();
            speeds.style.flexDirection = FlexDirection.Row;
            speeds.style.alignItems = Align.Stretch;
            speeds.style.marginRight = 10;
            foreach (var (sp, title) in BAR_SPEEDS)
            {
                int v = sp;
                var b = SmallButton(sp == 0 ? "" : $"{sp}×", () => runner.SetSpeed(v));
                b.tooltip = title;
                if (sp == 0)
                {
                    b.style.alignItems = Align.Center;
                    b.style.justifyContent = Justify.Center;
                    b.style.minWidth = 30;
                    b.Add(new HudGlyphView(HudGlyph.pause, 13, Ink));
                }
                speedButtons[sp] = b;
                speeds.Add(b);
            }
            bar.Add(speeds);
        }

        /// <summary>The weather now beside the clock: its icon, what it is doing until when (or what comes next), the temperature.</summary>
        void BuildWeatherChip(VisualElement bar)
        {
            weatherChip = Ui.Row(7);
            Ui.Round(weatherChip, 14);
            Ui.Pad(weatherChip, 2, 10);
            weatherChip.style.marginRight = 10;
            weatherIcon = new HudGlyphView(HudGlyph.clear, 15, Ui.Ink);
            var text = new VisualElement();
            weatherLabel = Ui.T("", 12, Ui.Ink, true, false);
            weatherUntil = Ui.T("", 10, Ui.Muted, false, false);
            text.Add(weatherLabel);
            text.Add(weatherUntil);
            weatherTemp = Ui.T("", 13, Ui.Ink, true, false);
            Ui.Kids(weatherChip, weatherIcon, text, weatherTemp);
            bar.Add(weatherChip);
        }

        /// <summary>The company's cash, and once overdrawn what is left of the credit line; the hint has the day's net over every open site.</summary>
        void BuildCashChip(VisualElement bar)
        {
            cashChip = Ui.Row(6);
            Ui.Round(cashChip, 6);
            Ui.Pad(cashChip, 4, 10);
            BarUi.Border(cashChip, 1, Ui.Line);
            cashChip.style.marginRight = 12;
            var caption = Ui.T("Cash", 11, Ui.Muted, false, false);
            cashValue = Ui.T("", 15, Ui.Ink, true, false);
            cashSub = Ui.T("", 11, Palette.Hex("#ff7a7a"), true, false);
            cashSub.style.display = DisplayStyle.None;
            Ui.Kids(cashChip, caption, cashValue, cashSub);
            bar.Add(cashChip);
        }

        /// <summary>The bell, with the count of unread notifications; a click opens the list.</summary>
        void BuildBell(VisualElement bar)
        {
            bellButton = new Button(() => ToggleTopMenu(TopMenu.notifications)) { text = "", tooltip = "Notifications" };
            bellButton.style.width = 34;
            bellButton.style.height = 30;
            bellButton.style.backgroundColor = Ui.ButtonBg;
            BarUi.Border(bellButton, 0, Color.clear);
            Ui.Round(bellButton, 6);
            Ui.Pad(bellButton, 0, 0);
            bellButton.style.marginLeft = 2;
            bellButton.style.marginRight = 4;
            bellButton.style.alignItems = Align.Center;
            bellButton.style.justifyContent = Justify.Center;
            bellButton.Add(new HudGlyphView(HudGlyph.bell, 18, Ui.Ink));
            bellBadge = Ui.T("", 10, Color.white, true, false);
            bellBadge.pickingMode = PickingMode.Ignore;
            bellBadge.style.position = Position.Absolute;
            bellBadge.style.top = 1;
            bellBadge.style.right = 1;
            bellBadge.style.minWidth = 15;
            bellBadge.style.unityTextAlign = TextAnchor.MiddleCenter;
            bellBadge.style.backgroundColor = Palette.Hex("#c62f36");
            Ui.Round(bellBadge, 7);
            Ui.Pad(bellBadge, 0, 4);
            bellBadge.style.display = DisplayStyle.None;
            bellButton.Add(bellBadge);
            bar.Add(bellButton);
            // the player's badge with the account menu, and the Settings gear (HudProfile)
            BuildProfileButton(bar);
        }

        /// <summary>The network menu and the notifications list (over the panel), the note at the top of the world, and the hook for a new career.</summary>
        void BuildTopBarMenus(VisualElement root)
        {
            sitePop = BarUi.Popover(400);
            sitePop.name = "Network menu";
            root.Add(sitePop);
            notifPop = BarUi.Popover(400);
            notifPop.name = "Notifications";
            root.Add(notifPop);
            topPing = Ui.T("", 13, Ui.Ink, true, false);
            topPing.pickingMode = PickingMode.Ignore;
            topPing.style.position = Position.Absolute;
            topPing.style.top = 98;
            topPing.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
            topPing.style.backgroundColor = new Color(0.05f, 0.06f, 0.08f, 0.92f);
            BarUi.Border(topPing, 1, new Color(1, 1, 1, 0.12f));
            Ui.Round(topPing, 6);
            Ui.Pad(topPing, 6, 12);
            topPing.style.display = DisplayStyle.None;
            root.Add(topPing);
            runner.CareerSwapped -= ResetForCareer;
            runner.CareerSwapped += ResetForCareer;
            // the account menu and the profile editor (HudProfile)
            BuildProfileMenus(root);
        }

        /// <summary>The career tracker at the right of the tabs: level and its name, XP to the next level, reputation, the building's size. A click opens the goals.</summary>
        void BuildCareerTracker(VisualElement tabBar)
        {
            tabBar.Add(Ui.Spacer());
            careerTracker = Ui.Row(10);
            Ui.Round(careerTracker, 6);
            Ui.Pad(careerTracker, 2, 8);
            var level = Ui.Row(5);
            careerTrackerLevel = Ui.T("", 12, Ui.Ink, true, false);
            careerTrackerName = Ui.T("", 11, Ui.Muted, false, false);
            Ui.Kids(level, careerTrackerLevel, careerTrackerName);
            var xp = Ui.Row(6);
            var track = new VisualElement();
            track.style.width = 80;
            track.style.height = 5;
            track.style.backgroundColor = new Color(1, 1, 1, 0.1f);
            Ui.Round(track, 2.5f);
            careerTrackerXpFill = new VisualElement();
            careerTrackerXpFill.style.height = 5;
            careerTrackerXpFill.style.width = 0;
            careerTrackerXpFill.style.backgroundColor = Ui.ToneColor(Tone.info);
            Ui.Round(careerTrackerXpFill, 2.5f);
            track.Add(careerTrackerXpFill);
            careerTrackerXp = Ui.T("", 11, Ui.Muted, false, false);
            Ui.Kids(xp, track, careerTrackerXp);
            var rep = Ui.Row(4);
            rep.tooltip = "Reputation settles a little above your on-time share: late or short loads, trucks queued on the road and damaged goods cost it (the Performance tab shows what moved it today). Growing the warehouse and opening sites need it.";
            careerTrackerRep = Ui.T("", 12, Ui.Ink, true, false);
            Ui.Kids(rep, new HudGlyphView(HudGlyph.star, 13, Ui.ToneColor(Tone.warn)), careerTrackerRep);
            careerTrackerSize = Ui.Row(4);
            careerTrackerSizeText = Ui.T("", 11, Ui.Muted, false, false);
            Ui.Kids(careerTrackerSize, new HudGlyphView(HudGlyph.warehouse, 13, Ui.Muted), careerTrackerSizeText);
            Ui.Kids(careerTracker, level, xp, rep, careerTrackerSize);
            Ui.Clickable(careerTracker, () => ShowTab(HudTab.goals), "Network level, reputation and building size. Click for your goals.");
            tabBar.Add(careerTracker);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Every frame

        void UpdateTopBar(Network net, GameState s)
        {
            WatchDecisionPauses(net);
            WatchMinimised();

            // the clock: Live, Paused, or 2× while a decision eases a fast-forward (Network.EffectiveSpeed)
            bool paused = runner.speed == 0;
            bool easing = runner.speed > Network.FAST_FORWARD_DECISION_SPEED && net.DecisionOpen;
            string key = paused ? "p" : easing ? "e" : "l";
            if (key != liveKey)
            {
                liveKey = key;
                var tone = Ui.ToneColor(paused ? Tone.warn : Tone.good);
                liveChip.style.backgroundColor = BarUi.Tint(tone, 0.16f);
                liveDot.style.backgroundColor = tone;
                BarUi.Show(liveDot, !paused);
                BarUi.Show(livePause, paused);
                liveText.style.color = tone;
                liveText.text = paused ? "Paused" : easing ? $"{Network.FAST_FORWARD_DECISION_SPEED}×" : "Live";
                liveChip.tooltip = easing ? $"Running at {Network.FAST_FORWARD_DECISION_SPEED}× until the decision is made" : null;
            }
            liveClock.text = Format.ClockString(s.time);
            liveDay.text = $"Day {s.day}";
            foreach (var kv in speedButtons) kv.Value.style.backgroundColor = kv.Key == runner.speed ? Blue : new Color(1, 1, 1, 0.08f);

            BarUpdateCash(net, s);
            BarUpdateBell(s);
            if (Time.unscaledTime >= topSlowAt)
            {
                topSlowAt = Time.unscaledTime + 0.5f;
                BarUpdateSiteButton(net);
                BarUpdateWeather(s);
                BarUpdateTracker(s);
            }
            siteButton.style.backgroundColor = topMenu == TopMenu.site ? BarUi.Tint(Ui.Blue, 0.3f) : siteHover ? Ui.CardHover : new Color(1, 1, 1, 0.05f);
            bellButton.style.backgroundColor = topMenu == TopMenu.notifications ? BarUi.Tint(Ui.Blue, 0.3f) : Ui.ButtonBg;
            BarSiteKeys(net);
            UpdateTopMenus(net, s);
            // the practice chip, the badge, the account menu and Settings over the game (HudProfile)
            UpdateProfileBar(s);
            if (topPing.style.display == DisplayStyle.Flex && Time.unscaledTime >= topPingUntil) topPing.style.display = DisplayStyle.None;
        }

        void BarUpdateCash(Network net, GameState s)
        {
            double cash = JsMath.Round(s.economy.cash);
            // the company's day: every open site, not only the one on screen (cash is shared, the day's figures are kept per site)
            double today = 0;
            foreach (var sim in net.sites.Values) today += sim.state.economy.revenueToday - sim.state.economy.costsToday - sim.state.economy.penaltiesToday;
            today = JsMath.Round(today);
            int sites = net.sites.Count;
            string k = $"{cash}|{today}|{sites}";
            if (k == cashKey) return;
            cashKey = k;
            // overdrawn: what is left of the credit line before the bank freezes the account
            string credit = cash < 0 ? $"{Format.FmtMoney(cash - Balance.CREDIT_LIMIT)} of {Format.FmtMoney(-Balance.CREDIT_LIMIT)} credit left" : "";
            cashValue.text = Format.FmtMoney(cash);
            cashValue.style.color = cash < 0 ? Palette.Hex("#ff7a7a") : Ui.Ink;
            cashSub.text = cash < 0 ? $"{Format.FmtMoney(cash - Balance.CREDIT_LIMIT, compact: true)} credit left" : "";
            BarUi.Show(cashSub, cash < 0);
            cashChip.style.backgroundColor = cash < 0 ? BarUi.Tint(Ui.ToneColor(Tone.bad), 0.16f) : new Color(1, 1, 1, 0.04f);
            cashChip.tooltip = $"Net today{(sites > 1 ? " (all sites)" : "")} {Format.FmtMoney(today, sign: true)}{(credit != "" ? $" · {credit}" : "")}";
        }

        void BarUpdateBell(GameState s)
        {
            int unread = 0;
            foreach (var n in s.notifications) if (!n.read) unread++;
            if (unread == bellUnread) return;
            bellUnread = unread;
            bellBadge.text = unread > 9 ? "9+" : unread.ToString(CultureInfo.InvariantCulture);
            BarUi.Show(bellBadge, unread > 0);
        }

        void BarUpdateSiteButton(Network net)
        {
            var rows = SiteViews.Rows(net);
            var here = rows.Find(r => r.status == SiteRowStatus.active) ?? rows[0];
            int others = 0;
            foreach (var r in rows) if (r.status == SiteRowStatus.open && r.alerts > 0) others++;
            siteCode.text = here.code;
            siteName.text = here.name;
            siteSub.text = $"{Js.S(here.full)}% full · {here.docked}/{here.docks} docked";
            BarUi.Show(siteAlertDot, others > 0);
        }

        static readonly Dictionary<WeatherKind, HudGlyph> BAR_WEATHER_GLYPH = new Dictionary<WeatherKind, HudGlyph>
        {
            [WeatherKind.clear] = HudGlyph.clear,
            [WeatherKind.overcast] = HudGlyph.overcast,
            [WeatherKind.rain] = HudGlyph.rain,
            [WeatherKind.fog] = HudGlyph.fog,
            [WeatherKind.snow] = HudGlyph.snow,
            [WeatherKind.heat] = HudGlyph.heat,
        };

        /// <summary>The weather now and the forecast for the day ahead (SiteViews.WeatherOf), beside the clock.</summary>
        void BarUpdateWeather(GameState s)
        {
            var v = SiteViews.WeatherOf(s);
            weatherIcon.Kind = BAR_WEATHER_GLYPH.TryGetValue(v.kind, out var g) ? g : HudGlyph.clear;
            weatherLabel.text = v.label;
            string under = v.until != null ? $"until {v.until}" : v.next != null ? $"{v.next.label} {(v.next.tomorrow ? "tomorrow" : "at")} {v.next.at}" : null;
            weatherUntil.text = under ?? "";
            BarUi.Show(weatherUntil, under != null);
            string temp = Js.S(v.tempC);
            weatherTemp.text = $"{temp}°";
            string now = $"{v.label}{(v.until != null ? $" until {v.until}" : "")} · {temp}°C · {v.month}";
            var lines = new List<string>();
            foreach (var l in v.lines) lines.Add($"{(l.tomorrow ? "tomorrow " : "")}{l.when} {l.label}");
            bool active = !string.IsNullOrEmpty(v.effect);
            weatherChip.tooltip = $"{now}{(active ? $"\n{v.effect}" : "")}\n\nForecast\n{string.Join("\n", lines)}";
            // highlighted while the weather affects the work
            var ink = active ? Palette.Hex("#9cc3ff") : Ui.Ink;
            weatherChip.style.backgroundColor = active ? BarUi.Tint(Ui.ToneColor(Tone.info), 0.2f) : new Color(1, 1, 1, 0.05f);
            weatherIcon.Tint = ink;
            weatherLabel.style.color = ink;
            weatherTemp.style.color = ink;
        }

        void BarUpdateTracker(GameState s)
        {
            if (careerTracker == null) return;
            int level = s.progress.level;
            var next = Levels.LEVELS.Find(l => l.level == level + 1);
            double from = Levels.LevelDef(level).xp;
            double xp = Math.Floor(s.progress.xp);
            double share = next != null ? Math.Max(0, Math.Min(1, (s.progress.xp - from) / (next.xp - from))) : 1;
            careerTrackerLevel.text = $"Level {level}";
            careerTrackerName.text = Levels.LevelDef(level).name;
            careerTrackerXpFill.style.width = Length.Percent((float)share * 100);
            careerTrackerXp.text = next != null ? $"{Format.FmtInt(xp)} / {Format.FmtInt(next.xp)} XP" : "Top level";
            careerTrackerRep.text = Js.S(Math.Floor(s.reputation));
            // an old distribution centre (a save from before the building sizes) has no size to show
            bool legacy = s.building == null;
            BarUi.Show(careerTrackerSize, !legacy);
            if (!legacy) careerTrackerSizeText.text = Warehouse.SizeDef(Warehouse.SiteSize(s)).name;
        }

        /// <summary>'[' and ']': the previous or next open site, in network order.</summary>
        void BarSiteKeys(Network net)
        {
            var kb = Keyboard.current;
            // (not while the player types in a field: the search box, the profile's name)
            if (kb == null || runner.InTitle || TypingInHud() || runner.KeysTaken) return;
            int dir = kb.rightBracketKey.wasPressedThisFrame ? 1 : kb.leftBracketKey.wasPressedThisFrame ? -1 : 0;
            if (dir == 0) return;
            var order = net.Order();
            if (order.Count < 2)
            {
                BarPing($"Only {Sites.SiteDef(net.activeId).@short} is open. More sites open from the site menu.");
                return;
            }
            int i = order.IndexOf(net.activeId);
            string id = order[(i + dir + order.Count) % order.Count];
            BarGoToSite(id);
            BarPing($"{Sites.SiteDef(id).code} · {Sites.SiteDef(id).name}");
        }

        /// <summary>A short note at the top of the world view (feedback for a keyboard command).</summary>
        void BarPing(string text)
        {
            if (topPing == null) return;
            topPing.text = text;
            float width = doc.rootVisualElement.resolvedStyle.width;
            float right = panel != null && panel.style.display == DisplayStyle.Flex ? 490 : 0;
            topPing.style.left = float.IsNaN(width) ? 600 : (width - right) / 2;
            topPing.style.display = DisplayStyle.Flex;
            topPingUntil = Time.unscaledTime + Mathf.Max(1.7f, text.Length * 0.04f);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The network menu and the notifications list

        void ToggleTopMenu(TopMenu m)
        {
            topMenu = topMenu == m ? TopMenu.none : m;
            topMenuDirty = true;
        }

        /// <summary>Close the network menu or the notifications list; whether one was open (Escape closes them first: HudKeys).</summary>
        public bool CloseTopMenus()
        {
            bool was = topMenu != TopMenu.none;
            topMenu = TopMenu.none;
            topMenuDirty = true;
            if (sitePop != null) BarUi.Show(sitePop, false);
            if (notifPop != null) BarUi.Show(notifPop, false);
            return was;
        }

        /// <summary>The HUD element under a screen point, or null over the world.</summary>
        VisualElement BarPickAt(Vector2 screen)
        {
            var p = doc != null && doc.rootVisualElement != null ? doc.rootVisualElement.panel : null;
            if (p == null) return null;
            return p.Pick(RuntimePanelUtils.ScreenToPanel(p, new Vector2(screen.x, Screen.height - screen.y)));
        }

        void UpdateTopMenus(Network net, GameState s)
        {
            if (runner.InTitle && topMenu != TopMenu.none) CloseTopMenus();
            bool siteOpen = topMenu == TopMenu.site, notifOpen = topMenu == TopMenu.notifications;
            BarUi.Show(sitePop, siteOpen);
            BarUi.Show(notifPop, notifOpen);
            if (topMenu == TopMenu.none) return;
            // a press anywhere else (the HUD or the world) closes it
            var mouse = Mouse.current;
            if (mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame))
            {
                var hit = BarPickAt(mouse.position.ReadValue());
                VisualElement pop = siteOpen ? sitePop : notifPop, toggle = siteOpen ? siteButton : bellButton;
                if (!BarUi.Inside(hit, pop) && !BarUi.Inside(hit, toggle))
                {
                    CloseTopMenus();
                    return;
                }
            }
            if (!topMenuDirty && Time.unscaledTime < topMenuRefreshAt) return;
            // never between a press and its release: the button pressed would be gone before its click
            if (mouse != null && (mouse.leftButton.isPressed || mouse.rightButton.isPressed)) return;
            topMenuDirty = false;
            topMenuRefreshAt = Time.unscaledTime + 0.5f;
            if (siteOpen)
            {
                var at = siteButton.worldBound;
                if (!float.IsNaN(at.xMin)) sitePop.style.left = at.xMin;
                if (!float.IsNaN(at.yMax)) sitePop.style.top = at.yMax + 6;
                BuildSiteMenu(sitePop, net);
            }
            else
            {
                var at = bellButton.worldBound;
                if (!float.IsNaN(at.xMax)) notifPop.style.left = Mathf.Max(8, at.xMax - 400);
                if (!float.IsNaN(at.yMax)) notifPop.style.top = at.yMax + 6;
                BuildNotifications(notifPop, s);
            }
        }

        /// <summary>The network menu: the level and the XP to the next, a row per site (here, open, can be opened, locked), and the footnote.</summary>
        void BuildSiteMenu(VisualElement c, Network net)
        {
            c.Clear();
            var rows = SiteViews.Rows(net);
            int level = net.progress.level;
            double xp = net.progress.xp;
            var cur = Levels.LevelDef(level);
            var next = Levels.LEVELS.Find(l => l.level == level + 1);
            var head = Ui.Row(8);
            Ui.Kids(head, Ui.T("Network", 14, Ui.Ink, true, false), Ui.Spacer(), Ui.T($"Level {level} · {cur.name}", 12, Ui.Muted, false, false));
            c.Add(head);
            if (next != null)
            {
                var lv = new VisualElement();
                lv.style.marginTop = 8;
                lv.tooltip = $"Shipments earn XP: {Js.S(Levels.XP_PER_PALLET.onTime)} per pallet on time, {Js.S(Levels.XP_PER_PALLET.late)} when late.";
                lv.Add(Ui.Bar((xp - cur.xp) / (next.xp - cur.xp), Tone.info, -1, 4));
                string opens = Sites.SITES.Find(x => x.unlockLevel == next.level)?.name ?? next.name;
                var t = Ui.T($"{BarUi.Locale(xp)} / {BarUi.Locale(next.xp)} XP from on-time shipments · level {next.level} opens {opens} and {Contracts.TierDef(next.level).label.ToLowerInvariant()} contracts", 11, Ui.Muted);
                t.style.marginTop = 4;
                lv.Add(t);
                c.Add(lv);
            }
            foreach (var r in rows) c.Add(SiteMenuRow(r, level));
            var note = Ui.T("Every open site keeps running while you look at another. They share cash, reputation and the network level.", 11, Ui.Faint);
            note.style.marginTop = 10;
            c.Add(note);
        }

        VisualElement SiteMenuRow(SiteRow r, int level)
        {
            bool live = r.status == SiteRowStatus.active || r.status == SiteRowStatus.open;
            string sub = r.status == SiteRowStatus.active
                ? $"You are here · {Js.S(r.full)}% full · {r.docked}/{r.docks} docked"
                : r.status == SiteRowStatus.open
                    ? $"{Js.S(r.full)}% full · {r.docked}/{r.docks} docked{(r.waiting != 0 ? $" · {r.waiting} waiting" : "")} · {Format.FmtMoney(r.revenueToday, compact: true)} today"
                    : r.status == SiteRowStatus.available
                        ? r.pitch
                        : $"{Blockers.LevelBlocker(level, r.unlockLevel) ?? ""} {r.pitch}".Trim();
            var row = Ui.Row(10, false);
            row.style.alignItems = Align.Center;
            row.style.marginTop = 6;
            Ui.Round(row, 6);
            Ui.Pad(row, 7, 8);
            row.style.backgroundColor = r.status == SiteRowStatus.active ? BarUi.Tint(Ui.Blue, 0.18f) : new Color(1, 1, 1, 0.03f);
            var code = Ui.T(r.code, 11, r.status == SiteRowStatus.locked ? Ui.Faint : Color.white, true, false);
            code.style.backgroundColor = r.status == SiteRowStatus.locked ? new Color(1, 1, 1, 0.1f) : Ui.Blue;
            Ui.Round(code, 4);
            Ui.Pad(code, 3, 5);
            code.style.flexShrink = 0;
            var text = new VisualElement();
            Ui.Grow(text);
            text.Add(Ui.T(r.name, 13, r.status == SiteRowStatus.locked ? Ui.Muted : Ui.Ink, true, false));
            text.Add(Ui.T(siteMessage != null && siteMessage.Value.id == r.id ? siteMessage.Value.text : sub, 11, Ui.Muted));
            VisualElement end;
            if (live)
            {
                if (r.status == SiteRowStatus.active) end = Ui.Chip("Live", Tone.good);
                else if (r.alerts != 0) end = BarUi.IconChip(HudGlyph.warning, r.alerts.ToString(CultureInfo.InvariantCulture), Tone.warn);
                else end = Ui.Chip("Open", Tone.info);
            }
            else if (r.status == SiteRowStatus.available)
            {
                string id = r.id;
                end = Ui.Btn($"Open · {Format.FmtMoney(r.openCost, compact: true)}", () => OpenSiteFromMenu(id), true, r.blocker == null, r.blocker ?? $"Open {r.name}");
            }
            else end = new HudGlyphView(HudGlyph.lockIcon, 15, Ui.Muted);
            Ui.Kids(row, code, text, end);
            if (live)
            {
                string id = r.id;
                bool here = r.status == SiteRowStatus.active;
                Ui.Clickable(row, () =>
                {
                    if (here) CloseTopMenus();
                    else BarGoToSite(id);
                });
            }
            return row;
        }

        /// <summary>Lease, fit out and staff a site from the network menu; it opens on screen with a clean HUD.</summary>
        void OpenSiteFromMenu(string id)
        {
            var r = runner.Net.OpenSite(id);
            if (!r.ok)
            {
                siteMessage = (id, r.message);
                topMenuDirty = true;
                return;
            }
            runner.SwitchSite(id);
            selected = null;
            trackedShipment = null;
            confirmCancel = null;
            panelDirty = true;
            CloseTopMenus();
            BarResetCamera();
            Toast($"{Sites.SiteDef(id).name} is open", "Its first trucks are already on the way. Every open site keeps running in the background.", NotificationSeverity.success);
        }

        /// <summary>Switch the view (and the HUD) to another open site.</summary>
        void BarGoToSite(string id)
        {
            selected = null;
            trackedShipment = null;
            confirmCancel = null;
            panelDirty = true;
            CloseTopMenus();
            runner.SwitchSite(id);
        }

        static readonly Dictionary<NotificationSeverity, (HudGlyph glyph, Tone tone)> BAR_SEVERITY = new Dictionary<NotificationSeverity, (HudGlyph, Tone)>
        {
            [NotificationSeverity.info] = (HudGlyph.info, Tone.info),
            [NotificationSeverity.success] = (HudGlyph.success, Tone.good),
            [NotificationSeverity.warning] = (HudGlyph.warning, Tone.warn),
            [NotificationSeverity.critical] = (HudGlyph.critical, Tone.bad),
        };

        /// <summary>The notifications list: what is new first, then the rest (routine records come in already read), 30 in all.</summary>
        void BuildNotifications(VisualElement c, GameState s)
        {
            if (notifScroll == null)
            {
                var head = Ui.Row(8);
                var mark = Ui.Btn("Mark all read", BarMarkAllRead);
                mark.style.backgroundColor = Color.clear;
                mark.style.color = Palette.Hex("#8fb1ff");
                Ui.Kids(head, Ui.T("Notifications", 14, Ui.Ink, true, false), Ui.Spacer(), mark);
                c.Add(head);
                notifScroll = new ScrollView(ScrollViewMode.Vertical);
                notifScroll.style.maxHeight = 470;
                notifScroll.style.marginTop = 6;
                notifScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                c.Add(notifScroll);
            }
            var offset = notifScroll.scrollOffset;
            notifScroll.Clear();
            var items = new List<GameNotification>();
            foreach (var n in s.notifications) if (!n.read) items.Add(n);
            foreach (var n in s.notifications) if (n.read) items.Add(n);
            if (items.Count > 30) items.RemoveRange(30, items.Count - 30);
            if (items.Count == 0)
            {
                var none = Ui.T("All quiet.", 12, Ui.Muted);
                none.style.marginTop = 8;
                none.style.marginBottom = 8;
                notifScroll.Add(none);
            }
            double now = Math.Floor(s.time / 6) * 6;
            for (int i = 0; i < items.Count; i++)
            {
                var n = items[i];
                // a line between what is new and what has been seen (or was routine)
                if (n.read && i > 0 && !items[i - 1].read)
                {
                    var earlier = Ui.T("EARLIER", 10, Ui.Faint, true, false);
                    earlier.style.letterSpacing = 0.6f;
                    earlier.style.marginTop = 10;
                    earlier.style.marginBottom = 2;
                    earlier.style.marginLeft = 8;
                    notifScroll.Add(earlier);
                }
                var (glyph, tone) = BAR_SEVERITY[n.severity];
                var row = Ui.Row(9, false);
                Ui.Round(row, 6);
                Ui.Pad(row, 7, 8);
                row.style.marginTop = 2;
                row.style.backgroundColor = n.read ? Color.clear : BarUi.Tint(Ui.Blue, 0.14f);
                var icon = new HudGlyphView(glyph, 16, Ui.ToneColor(tone));
                icon.style.marginTop = 1;
                var text = new VisualElement();
                Ui.Grow(text);
                text.Add(Ui.T(n.title, 12, Ui.Ink, true));
                if (!string.IsNullOrEmpty(n.body))
                {
                    var b = Ui.T(n.body, 11, Ui.Muted);
                    b.style.marginTop = 2;
                    text.Add(b);
                }
                var when = Ui.T(Format.FmtRelative(n.t - now), 10, Ui.Faint, false, false);
                Ui.Kids(row, icon, text, when);
                string id = n.id;
                Ui.Clickable(row, () => BarOpenNotification(id));
                notifScroll.Add(row);
            }
            notifScroll.scrollOffset = offset;
        }

        void BarMarkAllRead()
        {
            foreach (var n in runner.Net.Active.state.notifications) n.read = true;
            topMenuDirty = true;
        }

        /// <summary>A notification picked: read, then its link (a tab or the goals) or what it is about, selected with the camera on it.</summary>
        void BarOpenNotification(string id)
        {
            var s = runner.Net.Active.state;
            var item = s.notifications.Find(x => x.id == id);
            if (item != null)
            {
                item.read = true;
                if (item.link != null)
                {
                    CloseTopMenus();
                    BarOpenLink(item.link.Value);
                }
                else if (item.entity != null)
                {
                    // out of the way of the panel it opens
                    CloseTopMenus();
                    if (item.entity.kind == EntityKind.shipment) trackedShipment = item.entity.id;
                    Select(item.entity);
                }
            }
            topMenuDirty = true;
        }

        /// <summary>Follow a notification's link: its tab, or the goals.</summary>
        void BarOpenLink(NotificationLink link)
        {
            switch (link)
            {
                case NotificationLink.goals: ShowTab(HudTab.goals); break;
                case NotificationLink.contracts: ShowTab(HudTab.contracts); break;
                case NotificationLink.upgrades: ShowTab(HudTab.upgrades); break;
                case NotificationLink.staff: ShowTab(HudTab.staff); break;
                case NotificationLink.performance: ShowTab(HudTab.performance); break;
            }
            confirmCancel = null;
            if (panelScroll != null) panelScroll.scrollOffset = Vector2.zero;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The tab the guided shift asks for

        /// <summary>The tab the guided shift is asking the player to open, by step.</summary>
        static readonly Dictionary<int, HudTab> TAB_COACH = new Dictionary<int, HudTab>
        {
            [TUTORIAL_STEP.stock] = HudTab.stock,
            [TUTORIAL_STEP.staff] = HudTab.staff,
            [TUTORIAL_STEP.upgrades] = HudTab.upgrades,
            [TUTORIAL_STEP.contracts] = HudTab.contracts,
        };

        /// <summary>Highlight that tab (a pulsing outline) until it is open; after UpdatePanel, which colours the open tab.</summary>
        void UpdateTabCoach(GameState s)
        {
            HudTab? coach = null;
            if (s.tutorial != null && s.tutorial.active && !runner.InTitle && TAB_COACH.TryGetValue(s.tutorial.step, out var t) && !(tab == t && selected == null)) coach = t;
            if (coached != null && coached != coach && tabButtons.TryGetValue(coached.Value, out var was))
            {
                BarUi.Border(was.button, 0, Color.clear);
                Ui.Pad(was.button, 3, 9);
                was.button.style.color = Ui.Ink;
            }
            coached = coach;
            if (coach == null || !tabButtons.TryGetValue(coach.Value, out var b)) return;
            float pulse = 0.5f - 0.5f * Mathf.Cos(Time.unscaledTime * 2 * Mathf.PI / 1.4f);
            // with reduced motion the edge holds still (the original's prefers-reduced-motion rule)
            BarUi.Border(b.button, 2, BarUi.Tint(BarCoachBlue, GameSettings.Calm ? 0.7f : Mathf.Lerp(0.25f, 0.85f, pulse)));
            Ui.Pad(b.button, 1, 7);
            b.button.style.backgroundColor = BarUi.Tint(BarCoachBlue, 0.2f);
            b.button.style.color = BarCoachInk;
        }

        // -------------------------------------------------------------------------------------------------------------
        // A new or loaded career

        /// <summary>
        /// A career was put on screen (GameRunner.CareerSwapped): nothing from the last game carries over (open page,
        /// selection, tracked shipment, menus, camera), and the guided shift starts with its delivery tracked on the
        /// Overview page.
        /// </summary>
        void ResetForCareer(bool guided)
        {
            tab = null;
            selected = null;
            confirmCancel = null;
            trackedShipment = guided ? GUIDED_SHIPMENT : null;
            panelDirty = true;
            if (panelScroll != null) panelScroll.scrollOffset = Vector2.zero;
            CloseTopMenus();
            siteMessage = null;
            // the guided shift's card starts over too (each step brings the camera to what it is about)
            tutorialSig = "";
            tutorialStepSeen = -1;
            topSlowAt = 0;
            cashKey = null;
            bellUnread = -1;
            BarResetCamera();
        }

        /// <summary>The camera back to its starting view of the site.</summary>
        void BarResetCamera()
        {
            var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
            if (rig == null) return;
            // a glide in progress ends where the camera is put
            rig.Focus(-20, -18);
            rig.target = new Vector3(-20, 0, 18);
            rig.yaw = 15;
            rig.pitch = 50;
            rig.distance = 85;
            rig.Apply();
        }

        // -------------------------------------------------------------------------------------------------------------
        // Pause for decisions, and a minimised window

        Network decisionNet;
        readonly HashSet<string> decisionsSeen = new HashSet<string>();
        readonly List<string> decisionsHeld = new List<string>();
        readonly List<string> decisionsOpen = new List<string>(), decisionsOnScreen = new List<string>(), decisionsFresh = new List<string>();

        /// <summary>
        /// Pause for decisions (Settings): when an event on the site on screen asks for a decision, the game pauses, and it
        /// carries on at the speed it was running once that decision is settled, even if the player looks at another site
        /// meanwhile. A decision at another site pauses the game when the player first gets there; one already seen does
        /// not pause it again, and one still open in a loaded save does. Unpausing by hand while it waits is respected.
        /// </summary>
        void WatchDecisionPauses(Network n)
        {
            if (n != decisionNet)
            {
                // a new game or a loaded save: a decision open on screen counts as new
                decisionNet = n;
                decisionsSeen.Clear();
                decisionsHeld.Clear();
            }
            decisionsOpen.Clear();
            decisionsOnScreen.Clear();
            foreach (var kv in n.sites)
                foreach (var e in kv.Value.state.events)
                {
                    if (e.resolved) continue;
                    // "site:event", so ids from different sites never clash
                    string key = $"{kv.Key}:{e.id}";
                    decisionsOpen.Add(key);
                    if (kv.Key == n.activeId) decisionsOnScreen.Add(key);
                }
            decisionsFresh.Clear();
            foreach (var k in decisionsOnScreen) if (!decisionsSeen.Contains(k)) decisionsFresh.Add(k);
            // remember what has been on screen, and forget what has been settled
            decisionsSeen.RemoveWhere(k => !decisionsOpen.Contains(k));
            foreach (var k in decisionsOnScreen) decisionsSeen.Add(k);
            bool started = !runner.InTitle;
            if (decisionsHeld.Count > 0 && runner.speed != 0) decisionsHeld.Clear();
            if (decisionsFresh.Count > 0 && started && GameSettings.PauseForDecisions && (runner.speed != 0 || decisionsHeld.Count > 0))
            {
                if (runner.speed != 0)
                {
                    decisionsHeld.Clear();
                    decisionsHeld.AddRange(decisionsFresh);
                    runner.SetSpeed(0);
                }
                // one more arriving while paused for the first is waited for too
                else decisionsHeld.AddRange(decisionsFresh);
            }
            else if (decisionsHeld.Count > 0 && !decisionsHeld.Exists(k => decisionsOpen.Contains(k)))
            {
                // settled wherever the player is looking now
                decisionsHeld.Clear();
                if (started && runner.speed == 0) runner.SetSpeed(runner.ResumeSpeed);
            }
        }

        bool minimisedPaused;
        float minimisedCheckAt;

        /// <summary>
        /// A minimised window always stops, and goes on at the same speed when it comes back (the original's drawing, which
        /// drives its simulation, stops while the window is hidden). Pause in the background, when on, already stops it on
        /// losing focus (GameRunner).
        /// </summary>
        void WatchMinimised()
        {
            if (Application.isEditor || Time.unscaledTime < minimisedCheckAt) return;
            minimisedCheckAt = Time.unscaledTime + 0.25f;
            if (HudWindow.Minimised())
            {
                if (minimisedPaused || runner.InTitle || runner.speed == 0) return;
                runner.SetSpeed(0);
                minimisedPaused = true;
            }
            else if (minimisedPaused)
            {
                minimisedPaused = false;
                if (!runner.InTitle && runner.speed == 0) runner.SetSpeed(runner.ResumeSpeed);
            }
        }
    }

    /// <summary>Small style helpers for the top bar's chips and menus.</summary>
    static class BarUi
    {
        public static Color Tint(Color c, float a) => new Color(c.r, c.g, c.b, a);

        public static void Border(VisualElement e, float w, Color c)
        {
            e.style.borderTopWidth = w;
            e.style.borderBottomWidth = w;
            e.style.borderLeftWidth = w;
            e.style.borderRightWidth = w;
            e.style.borderTopColor = c;
            e.style.borderBottomColor = c;
            e.style.borderLeftColor = c;
            e.style.borderRightColor = c;
        }

        /// <summary>Shown or not, touching the style only when that changes.</summary>
        public static void Show(VisualElement e, bool on)
        {
            var d = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (e.style.display != d) e.style.display = d;
        }

        static readonly CultureInfo EnUs = CultureInfo.GetCultureInfo("en-US");

        /// <summary>A number as JavaScript's toLocaleString('en-US') writes it (grouped, up to three decimals).</summary>
        public static string Locale(double n) => n.ToString("#,##0.###", EnUs);

        /// <summary>A menu hanging under a top bar button, over the panel.</summary>
        public static VisualElement Popover(float width)
        {
            var p = new VisualElement();
            p.style.position = Position.Absolute;
            p.style.width = width;
            p.style.backgroundColor = new Color(0.075f, 0.09f, 0.115f, 0.98f);
            Ui.Round(p, 8);
            Ui.Pad(p, 10, 12);
            Border(p, 1, new Color(1, 1, 1, 0.12f));
            p.style.display = DisplayStyle.None;
            return p;
        }

        /// <summary>A chip in a tone with an icon before its text.</summary>
        public static VisualElement IconChip(HudGlyph glyph, string text, Tone tone)
        {
            var c = Ui.ToneColor(tone);
            var chip = Ui.Row(4);
            chip.style.backgroundColor = Tint(c, 0.16f);
            Ui.Round(chip, 9);
            Ui.Pad(chip, 2, 7);
            chip.style.flexShrink = 0;
            Ui.Kids(chip, new HudGlyphView(glyph, 12, c), Ui.T(text, 11, c, true, false));
            return chip;
        }

        /// <summary>Is `e` the element `box` or inside it?</summary>
        public static bool Inside(VisualElement e, VisualElement box)
        {
            for (; e != null; e = e.parent)
                if (e == box) return true;
            return false;
        }
    }

    /// <summary>Whether the game's own window is minimised (Windows; never in the editor or elsewhere).</summary>
    static class HudWindow
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [DllImport("user32.dll")]
        static extern IntPtr GetActiveWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool IsIconic(IntPtr hWnd);

        static IntPtr window;
#endif

        public static bool Minimised()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (Application.isEditor) return false;
            // the window active on this thread while the game has the focus is the game's own
            if (window == IntPtr.Zero && Application.isFocused) window = GetActiveWindow();
            return window != IntPtr.Zero && IsIconic(window);
#else
            return false;
#endif
        }
    }

    /// <summary>The HUD's line icons (HudGlyphView).</summary>
    public enum HudGlyph { bell, pause, chevron, lockIcon, star, warehouse, clear, overcast, rain, fog, snow, heat, info, success, warning, critical }

    /// <summary>A small line icon in the original's style (lucide, on a 24-unit grid), drawn with the UI painter in one colour.</summary>
    public sealed class HudGlyphView : VisualElement
    {
        HudGlyph kind;
        Color tint;

        public HudGlyphView(HudGlyph kind, float size, Color tint)
        {
            this.kind = kind;
            this.tint = tint;
            style.width = size;
            style.height = size;
            style.flexShrink = 0;
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public HudGlyph Kind
        {
            get => kind;
            set
            {
                if (kind == value) return;
                kind = value;
                MarkDirtyRepaint();
            }
        }

        public Color Tint
        {
            get => tint;
            set
            {
                if (tint == value) return;
                tint = value;
                MarkDirtyRepaint();
            }
        }

        static Angle Deg(float d) => Angle.Degrees(d);

        void Draw(MeshGenerationContext mgc)
        {
            var r = contentRect;
            if (!(r.width > 0) || !(r.height > 0)) return;
            float k = Mathf.Min(r.width, r.height) / 24f;
            float ox = r.x + (r.width - 24 * k) / 2, oy = r.y + (r.height - 24 * k) / 2;
            var p = mgc.painter2D;
            p.strokeColor = tint;
            p.fillColor = tint;
            p.lineWidth = Mathf.Max(1f, 2f * k);
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;

            Vector2 V(float x, float y) => new Vector2(ox + x * k, oy + y * k);
            void Line(float x0, float y0, float x1, float y1)
            {
                p.BeginPath();
                p.MoveTo(V(x0, y0));
                p.LineTo(V(x1, y1));
                p.Stroke();
            }
            void Circle(float cx, float cy, float rad, bool fill)
            {
                p.BeginPath();
                p.Arc(V(cx, cy), rad * k, Deg(0), Deg(360), ArcDirection.Clockwise);
                p.ClosePath();
                if (fill) p.Fill();
                else p.Stroke();
            }
            void Dot(float cx, float cy) => Circle(cx, cy, 1.3f, true);
            void Poly(bool close, bool fill, params float[] xy)
            {
                p.BeginPath();
                p.MoveTo(V(xy[0], xy[1]));
                for (int i = 2; i + 1 < xy.Length; i += 2) p.LineTo(V(xy[i], xy[i + 1]));
                if (close) p.ClosePath();
                if (fill) p.Fill();
                else p.Stroke();
            }
            // lucide's cloud, lifted by dy for the kinds that fall from it
            void Cloud(float dy)
            {
                p.BeginPath();
                p.MoveTo(V(17.5f, 19 + dy));
                p.LineTo(V(9, 19 + dy));
                p.Arc(V(9, 12 + dy), 7 * k, Deg(90), Deg(343.4f), ArcDirection.Clockwise);
                p.LineTo(V(17.5f, 10 + dy));
                p.Arc(V(17.5f, 14.5f + dy), 4.5f * k, Deg(-90), Deg(90), ArcDirection.Clockwise);
                p.ClosePath();
                p.Stroke();
            }

            switch (kind)
            {
                case HudGlyph.bell:
                    p.BeginPath();
                    p.MoveTo(V(6, 8));
                    p.Arc(V(12, 8), 6 * k, Deg(180), Deg(360), ArcDirection.Clockwise);
                    p.LineTo(V(18, 13));
                    p.LineTo(V(20, 17));
                    p.LineTo(V(4, 17));
                    p.LineTo(V(6, 13));
                    p.ClosePath();
                    p.Stroke();
                    p.BeginPath();
                    p.Arc(V(12, 19.5f), 2 * k, Deg(0), Deg(180), ArcDirection.Clockwise);
                    p.Stroke();
                    break;
                case HudGlyph.pause:
                    Poly(true, true, 6, 5, 10, 5, 10, 19, 6, 19);
                    Poly(true, true, 14, 5, 18, 5, 18, 19, 14, 19);
                    break;
                case HudGlyph.chevron:
                    Poly(false, false, 6, 9, 12, 15, 18, 9);
                    break;
                case HudGlyph.lockIcon:
                    Poly(true, false, 5, 11, 19, 11, 19, 21, 5, 21);
                    p.BeginPath();
                    p.MoveTo(V(8, 11));
                    p.LineTo(V(8, 7));
                    p.Arc(V(12, 7), 4 * k, Deg(180), Deg(360), ArcDirection.Clockwise);
                    p.LineTo(V(16, 11));
                    p.Stroke();
                    break;
                case HudGlyph.star:
                {
                    var pts = new float[20];
                    for (int i = 0; i < 10; i++)
                    {
                        float a = (-90 + i * 36) * Mathf.Deg2Rad;
                        float rad = i % 2 == 0 ? 10f : 4.3f;
                        pts[i * 2] = 12 + Mathf.Cos(a) * rad;
                        pts[i * 2 + 1] = 13 + Mathf.Sin(a) * rad;
                    }
                    Poly(true, true, pts);
                    break;
                }
                case HudGlyph.warehouse:
                    Poly(false, false, 2, 9, 12, 4, 22, 9);
                    Line(4, 9, 4, 21);
                    Line(20, 9, 20, 21);
                    Line(2, 21, 22, 21);
                    Poly(false, false, 8, 21, 8, 13, 16, 13, 16, 21);
                    Line(8, 17, 16, 17);
                    break;
                case HudGlyph.clear:
                    Circle(12, 12, 4, false);
                    for (int i = 0; i < 8; i++)
                    {
                        float a = i * 45 * Mathf.Deg2Rad;
                        Line(12 + Mathf.Cos(a) * 7, 12 + Mathf.Sin(a) * 7, 12 + Mathf.Cos(a) * 9.5f, 12 + Mathf.Sin(a) * 9.5f);
                    }
                    break;
                case HudGlyph.overcast:
                    Cloud(0);
                    break;
                case HudGlyph.rain:
                    Cloud(-4);
                    Line(8, 17, 8, 21);
                    Line(12, 18, 12, 22);
                    Line(16, 17, 16, 21);
                    break;
                case HudGlyph.fog:
                    Cloud(-4);
                    Line(7, 18, 17, 18);
                    Line(9, 21.5f, 17, 21.5f);
                    break;
                case HudGlyph.snow:
                    Cloud(-4);
                    Dot(8, 18);
                    Dot(12, 18);
                    Dot(16, 18);
                    Dot(10, 21.5f);
                    Dot(14, 21.5f);
                    break;
                case HudGlyph.heat:
                    p.BeginPath();
                    p.MoveTo(V(14, 14));
                    p.LineTo(V(14, 5));
                    p.Arc(V(16, 5), 2 * k, Deg(180), Deg(360), ArcDirection.Clockwise);
                    p.LineTo(V(18, 14));
                    p.Stroke();
                    Circle(16, 17.5f, 3.5f, false);
                    Line(3, 9, 6, 9);
                    Line(4.5f, 4.5f, 6.5f, 6.5f);
                    Line(4.5f, 13.5f, 6.5f, 11.5f);
                    break;
                case HudGlyph.info:
                    Circle(12, 12, 10, false);
                    Line(12, 16, 12, 11);
                    Dot(12, 7.8f);
                    break;
                case HudGlyph.success:
                    Circle(12, 12, 10, false);
                    Poly(false, false, 8, 12, 11, 15, 16, 9);
                    break;
                case HudGlyph.warning:
                    Poly(true, false, 12, 3, 22, 20, 2, 20);
                    Line(12, 9, 12, 13);
                    Dot(12, 16.5f);
                    break;
                case HudGlyph.critical:
                    Circle(12, 12, 10, false);
                    Line(12, 7.5f, 12, 12.5f);
                    Dot(12, 16.2f);
                    break;
            }
        }
    }
}
