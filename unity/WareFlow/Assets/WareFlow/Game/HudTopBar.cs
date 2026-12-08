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

        // the guided shift's tab (NavTabs.module.css .coach): blue ink on the palest blue, a pulsing blue ring
        static Color BarCoachBlue => Theme.Blue600;
        static Color BarCoachInk => Theme.Blue700;

        /// <summary>The brand at the start of the bar, its name (gone in a practice run) and the line under it (gone on a narrow bar).</summary>
        VisualElement TbBrandBox, TbWordmark, TbWordSub;
        /// <summary>The pause segment's icon, the speed shown and the one under the pointer (-1 for none).</summary>
        HudGlyphView TbSpeedPause;
        int TbSpeedShown = int.MinValue, TbSpeedHover = -1;
        /// <summary>The bell's icon and whether the pointer is on it; the site button's and the bell's looks last applied.</summary>
        HudGlyphView TbBellGlyph;
        bool TbBellHover;
        int TbSiteLook = -1, TbBellLook = -1;
        /// <summary>The bar's width the narrow-bar steps were last worked out for, and those steps (TopBar.module.css's media rules).</summary>
        float TbBarWidth = -1;
        bool TbHideUntil, TbTight, TbNarrow, TbDense;

        // -------------------------------------------------------------------------------------------------------------
        // Building the bar

        /// <summary>
        /// The brand (TopBar.tsx: the logo, "WareFlow" and the line under it) at the start of the bar, and the bar's own
        /// height and sides (TopBar.module.css .bar: 58 px, 20 px in on the left and 16 px on the right).
        /// </summary>
        void TbBrand(VisualElement bar)
        {
            bar.style.height = 58;
            bar.style.paddingTop = 0;
            bar.style.paddingBottom = 0;
            bar.style.paddingLeft = 20;
            bar.style.paddingRight = 16;
            TbBrandBox = Ui.Row(10);
            TbBrandBox.name = "Brand";
            TbBrandBox.style.flexShrink = 0;
            TbBrandBox.pickingMode = PickingMode.Ignore;
            TbWordmark = new VisualElement { pickingMode = PickingMode.Ignore };
            var word = Ui.T("WareFlow", Theme.FsH1, Theme.Ink900, false, false);
            Theme.Weight(word, 800);
            word.style.letterSpacing = -0.4f;
            TbWordSub = Ui.T("Logistics Command".ToUpperInvariant(), Theme.FsXs, Theme.Ink400, false, false);
            Theme.Weight(TbWordSub, 600);
            TbWordSub.style.letterSpacing = 1.5f;
            TbWordSub.style.marginTop = 1;
            TbWordmark.Add(word);
            TbWordmark.Add(TbWordSub);
            Ui.Kids(TbBrandBox, new StyleTb.Logo(30), TbWordmark);
            bar.Add(TbBrandBox);
        }

        /// <summary>The site on screen: its code (with a dot when another open site needs attention), name and fill; a click opens the network menu.</summary>
        void BuildSiteButton(VisualElement bar)
        {
            // the brand first, as the original's bar starts; then a practice run's chip, where the original's sits before the site (HudProfile)
            TbBrand(bar);
            BuildPracticeChip(bar);
            // TopBar.module.css .site: a 42 px button with no face of its own; a pale wash under the pointer, blue while its menu is open
            siteButton = Ui.Row(9);
            siteButton.style.height = 42;
            siteButton.style.paddingTop = 0;
            siteButton.style.paddingBottom = 0;
            siteButton.style.paddingLeft = 6;
            siteButton.style.paddingRight = 10;
            Theme.Border(siteButton, StyleTb.Clear);
            Ui.Round(siteButton, 11);
            siteButton.style.marginRight = 10;
            siteButton.style.flexShrink = 0;
            var code = new VisualElement();
            code.style.flexShrink = 0;
            siteCode = Ui.T("", Theme.FsXs, Color.white, true, false);
            TbSiteCode(siteCode, false);
            code.Add(siteCode);
            siteAlertDot = new VisualElement { pickingMode = PickingMode.Ignore };
            siteAlertDot.style.position = Position.Absolute;
            siteAlertDot.style.top = -3;
            siteAlertDot.style.right = -3;
            siteAlertDot.style.width = 9;
            siteAlertDot.style.height = 9;
            Ui.Round(siteAlertDot, 4.5f);
            siteAlertDot.style.backgroundColor = Theme.Amber500;
            Theme.Border(siteAlertDot, Theme.Paper, 2);
            siteAlertDot.style.display = DisplayStyle.None;
            code.Add(siteAlertDot);
            var text = new VisualElement();
            text.style.minWidth = 0;
            siteName = Ui.T("", Theme.FsBody, Theme.Ink900, true, false);
            siteName.style.maxWidth = 220;
            siteName.style.overflow = Overflow.Hidden;
            siteName.style.textOverflow = TextOverflow.Ellipsis;
            siteSub = Ui.T("", Theme.FsCaption, Theme.Ink500, false, false);
            text.Add(siteName);
            text.Add(siteSub);
            Ui.Kids(siteButton, code, text, new HudGlyphView(HudGlyph.chevron, 15, Theme.Ink500));
            siteButton.RegisterCallback<PointerEnterEvent>(_ => siteHover = true);
            siteButton.RegisterCallback<PointerLeaveEvent>(_ => siteHover = false);
            siteButton.RegisterCallback<ClickEvent>(_ => ToggleTopMenu(TopMenu.site));
            bar.Add(siteButton);
        }

        /// <summary>A site's code badge (TopBar.module.css .siteCode): white on the blue's gradient, or grey while the site is locked.</summary>
        static void TbSiteCode(Label code, bool locked)
        {
            Theme.Weight(code, 700);
            code.style.fontSize = Theme.FsXs;
            code.style.letterSpacing = 0.2f;
            code.style.height = 28;
            code.style.paddingTop = 0;
            code.style.paddingBottom = 0;
            code.style.paddingLeft = 7;
            code.style.paddingRight = 7;
            code.style.unityTextAlign = TextAnchor.MiddleCenter;
            code.style.flexShrink = 0;
            Ui.Round(code, Theme.RadiusSm);
            if (locked)
            {
                code.style.backgroundColor = Theme.Ink200;
                code.style.color = Theme.Ink500;
            }
            else
            {
                code.style.backgroundColor = Theme.Blue600;
                code.style.backgroundImage = new StyleBackground(StyleTb.Gradient(Theme.Blue500, Theme.Blue700, 160));
                code.style.color = Color.white;
            }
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
            // TopBar.module.css .live: a pill in the clock's state, green while it runs and amber while paused (UpdateTopBar)
            liveChip = Ui.Row(0);
            Ui.Round(liveChip, 15);
            liveChip.style.height = 30;
            liveChip.style.paddingTop = 0;
            liveChip.style.paddingBottom = 0;
            liveChip.style.paddingLeft = 10;
            liveChip.style.paddingRight = 11;
            liveChip.style.marginRight = 8;
            liveChip.style.flexShrink = 0;
            liveDot = new VisualElement();
            liveDot.style.width = 7;
            liveDot.style.height = 7;
            Ui.Round(liveDot, 3.5f);
            liveDot.style.backgroundColor = Theme.Green500;
            livePause = new HudGlyphView(HudGlyph.pause, 12, Theme.Amber700);
            livePause.style.display = DisplayStyle.None;
            liveText = Ui.T("Live", Theme.FsMeta, Theme.Green700, true, false);
            liveText.style.marginLeft = 6;
            liveClock = Ui.T("", Theme.FsBody, Theme.Ink900, true, false);
            liveClock.style.marginLeft = 6;
            liveDay = Ui.T("", Theme.FsMeta, Theme.Green700, false, false);
            Theme.Weight(liveDay, 600);
            liveDay.style.opacity = 0.85f;
            liveDay.style.marginLeft = 7;
            liveDay.style.paddingLeft = 7;
            liveDay.style.borderLeftWidth = 1;
            liveDay.style.borderLeftColor = StyleTb.Alpha(Theme.Green700, 0.25f);
            liveChip.Add(liveDot);
            liveChip.Add(livePause);
            liveChip.Add(liveText);
            liveChip.Add(liveClock);
            liveChip.Add(liveDay);
            bar.Add(liveChip);

            // primitives' .segmented (md): the speeds on a light track, the one running raised in white (TbPaintSpeeds)
            var speeds = new VisualElement();
            speeds.style.flexDirection = FlexDirection.Row;
            speeds.style.alignItems = Align.Stretch;
            speeds.style.backgroundColor = Theme.Ink100;
            Ui.Pad(speeds, 2, 2);
            Ui.Round(speeds, 9);
            speeds.style.marginRight = 10;
            speeds.style.flexShrink = 0;
            bool first = true;
            foreach (var (sp, title) in BAR_SPEEDS)
            {
                int v = sp;
                // (the player's choice: a click when the speed changes, GameRunner.ChooseSpeed)
                var b = SmallButton(sp == 0 ? "" : $"{sp}×", () => runner.ChooseSpeed(v));
                b.tooltip = title;
                b.style.minHeight = 26;
                b.style.paddingTop = 0;
                b.style.paddingBottom = 0;
                // (a line on every segment, clear but for the one running, so the raised one keeps its size)
                b.style.paddingLeft = 9;
                b.style.paddingRight = 9;
                b.style.fontSize = Theme.FsBody;
                Ui.Round(b, Theme.RadiusSm);
                b.style.marginLeft = first ? 0 : 2;
                b.style.marginRight = 0;
                b.style.marginTop = 0;
                b.style.marginBottom = 0;
                b.style.backgroundColor = StyleTb.Clear;
                Theme.Border(b, StyleTb.Clear);
                b.style.color = Theme.Ink600;
                first = false;
                if (sp == 0)
                {
                    b.style.alignItems = Align.Center;
                    b.style.justifyContent = Justify.Center;
                    TbSpeedPause = new HudGlyphView(HudGlyph.pause, 13, Theme.Ink600);
                    b.Add(TbSpeedPause);
                }
                b.RegisterCallback<PointerEnterEvent>(_ =>
                {
                    TbSpeedHover = v;
                    TbPaintSpeeds();
                });
                b.RegisterCallback<PointerLeaveEvent>(_ =>
                {
                    if (TbSpeedHover == v) TbSpeedHover = -1;
                    TbPaintSpeeds();
                });
                speedButtons[sp] = b;
                speeds.Add(b);
            }
            bar.Add(speeds);
        }

        /// <summary>The speed buttons: the one running raised in white with dark ink, the others in grey ink, darker under the pointer.</summary>
        void TbPaintSpeeds()
        {
            foreach (var kv in speedButtons)
            {
                bool on = runner != null && kv.Key == runner.speed;
                var b = kv.Value;
                b.style.backgroundColor = on ? Theme.Paper : StyleTb.Clear;
                Theme.Border(b, on ? Theme.Ink150 : StyleTb.Clear);
                var ink = on || kv.Key == TbSpeedHover ? Theme.Ink900 : Theme.Ink600;
                b.style.color = ink;
                if (kv.Key == 0 && TbSpeedPause != null) TbSpeedPause.Tint = ink;
            }
        }

        /// <summary>The weather now beside the clock: its icon, what it is doing until when (or what comes next), the temperature.</summary>
        void BuildWeatherChip(VisualElement bar)
        {
            // TopBar.module.css .weather: a grey pill in slate ink, blue while the weather affects the work (BarUpdateWeather)
            weatherChip = Ui.Row(6);
            Ui.Round(weatherChip, 15);
            weatherChip.style.height = 30;
            weatherChip.style.paddingTop = 0;
            weatherChip.style.paddingBottom = 0;
            weatherChip.style.paddingLeft = 9;
            weatherChip.style.paddingRight = 10;
            weatherChip.style.marginRight = 10;
            weatherChip.style.flexShrink = 0;
            weatherChip.style.backgroundColor = Theme.Ink100;
            Theme.Weight(weatherChip, 600);
            weatherIcon = new HudGlyphView(HudGlyph.clear, 15, Theme.Ink700);
            var text = new VisualElement();
            text.style.justifyContent = Justify.Center;
            weatherLabel = Ui.T("", Theme.FsMeta, Theme.Ink700, true, false);
            weatherUntil = Ui.T("", 11, Theme.Ink700, false, false);
            Theme.Weight(weatherUntil, 500);
            weatherUntil.style.opacity = 0.8f;
            weatherUntil.style.marginTop = -1;
            text.Add(weatherLabel);
            text.Add(weatherUntil);
            weatherTemp = Ui.T("", Theme.FsMeta, Theme.Ink700, false, false);
            weatherTemp.style.opacity = 0.75f;
            weatherTemp.style.paddingLeft = 7;
            weatherTemp.style.borderLeftWidth = 1;
            weatherTemp.style.borderLeftColor = Theme.Ink700;
            Ui.Kids(weatherChip, weatherIcon, text, weatherTemp);
            bar.Add(weatherChip);
        }

        /// <summary>The company's cash, and once overdrawn what is left of the credit line; the hint has the day's net over every open site.</summary>
        void BuildCashChip(VisualElement bar)
        {
            // TopBar.module.css .cash: a pale box, the caption in small capitals over the figure, both to the right; red while overdrawn
            cashChip = new VisualElement();
            cashChip.style.flexDirection = FlexDirection.Column;
            cashChip.style.alignItems = Align.FlexEnd;
            cashChip.style.justifyContent = Justify.Center;
            cashChip.style.height = 38;
            cashChip.style.paddingTop = 0;
            cashChip.style.paddingBottom = 0;
            cashChip.style.paddingLeft = 11;
            cashChip.style.paddingRight = 11;
            Ui.Round(cashChip, Theme.RadiusMd);
            cashChip.style.backgroundColor = Theme.Ink50;
            Theme.Border(cashChip, Theme.Ink150);
            cashChip.style.marginRight = 10;
            cashChip.style.flexShrink = 0;
            var caption = Ui.T("Cash".ToUpperInvariant(), Theme.FsXs, Theme.Ink400, false, false);
            Theme.Weight(caption, 600);
            caption.style.letterSpacing = 0.9f;
            var line = Ui.Row(0);
            line.style.marginTop = 1;
            cashValue = Ui.T("", Theme.FsBody, Theme.Ink900, false, false);
            Theme.Weight(cashValue, 800);
            cashSub = Ui.T("", Theme.FsXs, Theme.Red700, false, false);
            Theme.Weight(cashSub, 600);
            cashSub.style.marginLeft = 6;
            cashSub.style.display = DisplayStyle.None;
            line.Add(cashValue);
            line.Add(cashSub);
            cashChip.Add(caption);
            cashChip.Add(line);
            bar.Add(cashChip);
        }

        /// <summary>The bell, with the count of unread notifications; a click opens the list.</summary>
        void BuildBell(VisualElement bar)
        {
            // TopBar.module.css .iconBtn: a bare 36 px icon, a grey wash under the pointer, blue while its list is open (UpdateTopBar)
            bellButton = new Button(() => ToggleTopMenu(TopMenu.notifications)) { text = "", tooltip = "Notifications" };
            bellButton.style.width = 36;
            bellButton.style.height = 36;
            bellButton.style.backgroundColor = StyleTb.Clear;
            Theme.Border(bellButton, StyleTb.Clear, 0);
            Ui.Round(bellButton, Theme.RadiusMd);
            Ui.Pad(bellButton, 0, 0);
            bellButton.style.marginLeft = 0;
            bellButton.style.marginRight = 10;
            bellButton.style.marginTop = 0;
            bellButton.style.marginBottom = 0;
            bellButton.style.flexShrink = 0;
            bellButton.style.alignItems = Align.Center;
            bellButton.style.justifyContent = Justify.Center;
            TbBellGlyph = new HudGlyphView(HudGlyph.bell, 18, Theme.Ink600);
            bellButton.Add(TbBellGlyph);
            bellButton.RegisterCallback<PointerEnterEvent>(_ => TbBellHover = true);
            bellButton.RegisterCallback<PointerLeaveEvent>(_ => TbBellHover = false);
            // .badge: white figures on the dark red, in a ring of the page's white (drawn as a 2 px white line round an 18 px pill)
            bellBadge = Ui.T("", Theme.FsCaption, Color.white, true, false);
            bellBadge.pickingMode = PickingMode.Ignore;
            bellBadge.style.position = Position.Absolute;
            bellBadge.style.top = 1;
            bellBadge.style.right = 0;
            bellBadge.style.minWidth = 22;
            bellBadge.style.height = 22;
            bellBadge.style.unityTextAlign = TextAnchor.MiddleCenter;
            bellBadge.style.backgroundColor = Theme.Red700;
            Theme.Border(bellBadge, Theme.Paper, 2);
            Ui.Round(bellBadge, 11);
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
            // TopBar.module.css .notifPop: 380 px, a little less room under the list
            notifPop = BarUi.Popover(380);
            notifPop.name = "Notifications";
            notifPop.style.paddingBottom = 6;
            root.Add(notifPop);
            // ContextMenu.module.css .ping (.pingOk): white on the darkest ink
            topPing = Ui.T("", Theme.FsMeta, Color.white, false, true);
            Theme.Weight(topPing, 600);
            topPing.pickingMode = PickingMode.Ignore;
            topPing.style.position = Position.Absolute;
            topPing.style.top = 98;
            topPing.style.maxWidth = 320;
            topPing.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
            topPing.style.backgroundColor = Theme.Ink900;
            Theme.Border(topPing, StyleTb.Clear, 0);
            Ui.Round(topPing, 9);
            Ui.Pad(topPing, 6, 10);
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
            // NavTabs.module.css .tracker: a white box with a light line on the tab strip, in slate ink; a blue line under the pointer
            careerTracker = Ui.Row(14);
            careerTracker.style.height = 32;
            careerTracker.style.alignSelf = Align.Center;
            careerTracker.style.flexShrink = 0;
            careerTracker.style.paddingTop = 0;
            careerTracker.style.paddingBottom = 0;
            careerTracker.style.paddingLeft = 12;
            careerTracker.style.paddingRight = 12;
            careerTracker.style.backgroundColor = Theme.Paper;
            Theme.Border(careerTracker, Theme.Ink150);
            Ui.Round(careerTracker, Theme.RadiusMd);
            careerTracker.style.fontSize = Theme.FsMeta;
            careerTracker.style.color = Theme.Ink700;
            Theme.Weight(careerTracker, 600);
            var level = Ui.Row(6);
            level.style.alignItems = Align.FlexEnd;
            careerTrackerLevel = Ui.T("", Theme.FsMeta, Theme.Ink900, false, false);
            Theme.Weight(careerTrackerLevel, 800);
            careerTrackerName = Ui.T("", Theme.FsMeta, Theme.Ink500, false, false);
            Ui.Kids(level, careerTrackerLevel, careerTrackerName);
            var xp = Ui.Row(8);
            var track = new VisualElement();
            track.style.width = 92;
            track.style.height = 7;
            track.style.backgroundColor = Theme.Ink100;
            track.style.overflow = Overflow.Hidden;
            Ui.Round(track, 3.5f);
            careerTrackerXpFill = new VisualElement();
            careerTrackerXpFill.style.height = 7;
            careerTrackerXpFill.style.width = 0;
            careerTrackerXpFill.style.backgroundColor = Theme.Blue600;
            careerTrackerXpFill.style.backgroundImage = new StyleBackground(StyleTb.Gradient(Theme.Blue500, Theme.Blue600, 90));
            Ui.Round(careerTrackerXpFill, 3.5f);
            track.Add(careerTrackerXpFill);
            careerTrackerXp = Ui.T("", Theme.FsMeta, Theme.Ink500, false, false);
            Ui.Kids(xp, track, careerTrackerXp);
            var rep = Ui.Row(4);
            rep.tooltip = "Reputation settles a little above your on-time share: late or short loads, trucks queued on the road and damaged goods cost it (the Performance tab shows what moved it today). Growing the warehouse and opening sites need it.";
            careerTrackerRep = Ui.T("", Theme.FsMeta, Theme.Ink700, false, false);
            Ui.Kids(rep, new HudGlyphView(HudGlyph.star, 14, Theme.Amber500), careerTrackerRep);
            careerTrackerSize = Ui.Row(4);
            careerTrackerSizeText = Ui.T("", Theme.FsMeta, Theme.Ink700, false, false);
            Ui.Kids(careerTrackerSize, new HudGlyphView(HudGlyph.warehouse, 14, Theme.Blue600), careerTrackerSizeText);
            Ui.Kids(careerTracker, level, xp, rep, careerTrackerSize);
            careerTracker.tooltip = "Network level, reputation and building size. Click for your goals.";
            careerTracker.RegisterCallback<PointerEnterEvent>(_ => Theme.Border(careerTracker, Theme.Blue300));
            careerTracker.RegisterCallback<PointerLeaveEvent>(_ => Theme.Border(careerTracker, Theme.Ink150));
            careerTracker.RegisterCallback<ClickEvent>(_ => ShowTab(HudTab.goals));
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
                // TopBar.module.css .live and .livePaused: the state's ink on its pale wash, the day after a faint rule in the same ink
                Color wash = paused ? Theme.Amber100 : Theme.Green100, ink = paused ? Theme.Amber700 : Theme.Green700;
                liveChip.style.backgroundColor = wash;
                BarUi.Show(liveDot, !paused);
                BarUi.Show(livePause, paused);
                livePause.Tint = ink;
                liveText.style.color = ink;
                liveDay.style.color = ink;
                liveDay.style.borderLeftColor = StyleTb.Alpha(ink, 0.25f);
                liveText.text = paused ? "Paused" : easing ? $"{Network.FAST_FORWARD_DECISION_SPEED}×" : "Live";
                liveChip.tooltip = easing ? $"Running at {Network.FAST_FORWARD_DECISION_SPEED}× until the decision is made" : null;
            }
            liveClock.text = Format.ClockString(s.time);
            liveDay.text = $"Day {s.day}";
            if (runner.speed != TbSpeedShown)
            {
                TbSpeedShown = runner.speed;
                TbPaintSpeeds();
            }

            BarUpdateCash(net, s);
            BarUpdateBell(s);
            if (Time.unscaledTime >= topSlowAt)
            {
                topSlowAt = Time.unscaledTime + 0.5f;
                TbResponsive();
                BarUpdateSiteButton(net);
                BarUpdateWeather(s);
                BarUpdateTracker(s);
            }
            // the site button and the bell: a wash under the pointer, blue while their menu is open
            bool siteOpen = topMenu == TopMenu.site;
            int siteLook = siteOpen ? 2 : siteHover ? 1 : 0;
            if (siteLook != TbSiteLook)
            {
                TbSiteLook = siteLook;
                siteButton.style.backgroundColor = siteOpen ? Theme.Blue50 : siteHover ? Theme.Ink50 : StyleTb.Clear;
                Theme.Border(siteButton, siteOpen ? Theme.Blue200 : StyleTb.Clear);
            }
            bool bellOpen = topMenu == TopMenu.notifications;
            int bellLook = bellOpen ? 2 : TbBellHover ? 1 : 0;
            if (bellLook != TbBellLook)
            {
                TbBellLook = bellLook;
                TbBellGlyph.Tint = TbIconLook(bellButton, bellOpen, TbBellHover);
            }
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
            // where the bank freezes the account: lower in a career that keeps the real books (invoice finance)
            double limit = Helpers.CreditLimit(s);
            string k = $"{cash}|{today}|{sites}|{limit}";
            if (k == cashKey) return;
            cashKey = k;
            // overdrawn: what is left of the credit line before the bank freezes the account
            string credit = cash < 0 ? $"{Format.FmtMoney(cash - limit)} of {Format.FmtMoney(-limit)} credit left" : "";
            cashValue.text = Format.FmtMoney(cash);
            // TopBar.module.css .cashNeg: the figure in dark red on the red wash
            cashValue.style.color = cash < 0 ? Theme.Red700 : Theme.Ink900;
            cashSub.text = cash < 0 ? $"{Format.FmtMoney(cash - limit, compact: true)} credit left" : "";
            BarUi.Show(cashSub, cash < 0);
            cashChip.style.backgroundColor = cash < 0 ? Theme.Red100 : Theme.Ink50;
            Theme.Border(cashChip, cash < 0 ? StyleTb.CashNegLine : Theme.Ink150);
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
            // (a tight bar takes the site's short name, as the original's does)
            siteName.text = TbTight && !string.IsNullOrEmpty(here.@short) ? here.@short : here.name;
            siteSub.text = $"{Js.S(here.full)}% full · {here.docked}/{here.docks} docked";
            BarUi.Show(siteAlertDot, others > 0);
        }

        /// <summary>An icon button's look (TopBar.module.css .iconBtn): bare, grey wash and dark ink under the pointer, blue while on; its icon's ink.</summary>
        static Color TbIconLook(VisualElement b, bool on, bool hover)
        {
            b.style.backgroundColor = on ? Theme.Blue100 : hover ? Theme.Ink100 : StyleTb.Clear;
            return on ? Theme.Blue700 : hover ? Theme.Ink900 : Theme.Ink600;
        }

        /// <summary>
        /// The original bar's steps for a narrower window (TopBar.module.css and NavTabs.module.css, in px at the Standard
        /// size, which is the panel's width here): the weather's second line goes at 1680, the profile's name, the day and
        /// the site's long name at 1500, the brand's line and the level's name at 1360. The interface's 125 % and 150 % sizes
        /// reach narrower bars, so two more: at 1360 the On time figure goes (this bar's own; the original's has none, and
        /// the Overview page shows it), and at 1280 the search box narrows as the original's narrow layout has it.
        /// </summary>
        void TbResponsive()
        {
            var root = doc != null ? doc.rootVisualElement : null;
            float w = root != null ? root.resolvedStyle.width : float.NaN;
            if (float.IsNaN(w) || w <= 0 || Mathf.Abs(w - TbBarWidth) < 1) return;
            TbBarWidth = w;
            TbHideUntil = w <= 1680;
            TbTight = w <= 1500;
            TbNarrow = w <= 1360;
            TbDense = w <= 1280;
            BarUi.Show(liveDay, !TbTight);
            if (TbWordSub != null) BarUi.Show(TbWordSub, !TbNarrow);
            if (careerTrackerName != null) BarUi.Show(careerTrackerName, !TbNarrow);
            if (onTime != null) BarUi.Show(onTime, !TbNarrow);
            if (searchBox != null)
            {
                // TopBar.module.css [data-density='narrow'] .search: 140 px at least; and the bar's gap before it 8 px, not 14
                searchBox.style.minWidth = TbDense ? 140 : 180;
                searchBox.style.marginLeft = TbDense ? 26 : 32;
            }
            siteName.style.maxWidth = TbNarrow ? 150 : 220;
            // the profile's name and title follow at the next look (UpdateProfileBar)
            profileBarSig = null;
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
            BarUi.Show(weatherUntil, under != null && !TbHideUntil);
            string temp = Js.S(v.tempC);
            weatherTemp.text = $"{temp}°";
            string now = $"{v.label}{(v.until != null ? $" until {v.until}" : "")} · {temp}°C · {v.month}";
            var lines = new List<string>();
            foreach (var l in v.lines) lines.Add($"{(l.tomorrow ? "tomorrow " : "")}{l.when} {l.label}");
            bool active = !string.IsNullOrEmpty(v.effect);
            weatherChip.tooltip = $"{now}{(active ? $"\n{v.effect}" : "")}\n\nForecast\n{string.Join("\n", lines)}";
            // highlighted while the weather affects the work (TopBar.module.css .weatherActive: blue ink on the pale blue)
            var ink = active ? Theme.Blue700 : Theme.Ink700;
            weatherChip.style.backgroundColor = active ? Theme.Blue100 : Theme.Ink100;
            weatherIcon.Tint = ink;
            weatherLabel.style.color = ink;
            weatherUntil.style.color = ink;
            weatherTemp.style.color = ink;
            weatherTemp.style.borderLeftColor = ink;
        }

        void BarUpdateTracker(GameState s)
        {
            if (careerTracker == null) return;
            int level = s.progress.level;
            var next = Levels.LEVELS.Find(l => l.level == level + 1);
            double from = Levels.LevelDef(level).xp;
            double xp = Math.Floor(s.progress.xp);
            // round 8: past the top level the bar fills towards the next hall of fame star
            int stars = next == null ? Levels.HallStars(level, s.progress.xp) : 0;
            double share = next != null ? Math.Max(0, Math.Min(1, (s.progress.xp - from) / (next.xp - from)))
                : Math.Max(0, Math.Min(1, (s.progress.xp - Levels.StarXp(stars)) / Levels.STAR_XP));
            careerTrackerLevel.text = $"Level {level}";
            careerTrackerName.text = Levels.LevelDef(level).name;
            careerTrackerXpFill.style.width = Length.Percent((float)share * 100);
            careerTrackerXp.text = next != null ? $"{Format.FmtInt(xp)} / {Format.FmtInt(next.xp)} XP" : stars == 0 ? "Top level" : $"Hall of fame · {stars} star{(stars == 1 ? "" : "s")}";
            careerTrackerRep.text = Js.S(Math.Floor(s.reputation));
            // an old distribution centre (a save from before the building sizes) has no size to show
            bool legacy = s.building == null;
            BarUi.Show(careerTrackerSize, !legacy);
            if (!legacy) careerTrackerSizeText.text = Warehouse.SizeDef(Warehouse.SiteSize(s)).name;
        }

        /// <summary>
        /// '[' and ']': the previous or next open site, in network order. Read by the character typed (HudKeys.Shortcut
        /// keeps the press for this), not by where the keys sit: on QWERTZ the key where US has ] types +, which zooms.
        /// </summary>
        void BarSiteKeys(Network net)
        {
            int dir = siteKey;
            siteKey = 0;
            // (not while the player types in a field: the search box, the profile's name; nor with the orders menu open)
            if (dir == 0 || runner.InTitle || TypingInHud() || runner.KeysTaken) return;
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
            // 14 px under the top chrome (the bar and the tab strip under it), wherever it ends
            float chrome = careerTracker != null && careerTracker.parent != null ? careerTracker.parent.worldBound.yMax : float.NaN;
            if (!float.IsNaN(chrome) && chrome > 0) topPing.style.top = chrome + 14;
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
                if (!float.IsNaN(at.xMax)) notifPop.style.left = Mathf.Max(8, at.xMax - 380);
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
            // TopBar.module.css .popHead: the title in dark ink, the level in slate to its right
            var head = TbPopHead();
            Ui.Kids(head, Ui.T("Network", Theme.FsBody, Theme.Ink900, true, false), Ui.Spacer(), Ui.T($"Level {level} · {cur.name}", Theme.FsMeta, Theme.Ink500, false, false));
            c.Add(head);
            if (next != null)
            {
                // .levelBar: the thin bar, then what the next level brings
                var lv = new VisualElement();
                lv.style.marginLeft = 2;
                lv.style.marginRight = 2;
                lv.style.marginBottom = 10;
                lv.tooltip = $"Shipments earn XP: {Js.S(Levels.XP_PER_PALLET.onTime)} per pallet on time, {Js.S(Levels.XP_PER_PALLET.late)} when late.";
                lv.Add(Ui.Bar((xp - cur.xp) / (next.xp - cur.xp), Tone.info, -1, 4));
                // what the next level brings, as the Goals tab's road says it (round 7: CareerViews.Brings)
                var t = Ui.T($"{BarUi.Locale(xp)} / {BarUi.Locale(next.xp)} XP from on-time shipments · level {next.level} brings {CareerViews.Brings(next.level)}", Theme.FsCaption, Theme.Ink500);
                t.style.marginTop = 6;
                lv.Add(t);
                c.Add(lv);
            }
            foreach (var r in rows) c.Add(SiteMenuRow(r, level));
            // .popNote
            var note = Ui.T("Every open site keeps running while you look at another. They share cash, reputation and the network level.", Theme.FsCaption, Theme.Ink500);
            note.style.marginTop = 10;
            note.style.marginLeft = 2;
            note.style.marginRight = 2;
            c.Add(note);
        }

        /// <summary>A popover's heading row (TopBar.module.css .popHead).</summary>
        static VisualElement TbPopHead()
        {
            var head = Ui.Row(12);
            head.style.marginTop = 2;
            head.style.marginLeft = 2;
            head.style.marginRight = 2;
            head.style.marginBottom = 10;
            return head;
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
            // TopBar.module.css .siteRow: the code, the name over its line, and the state at the end; the site on screen on the palest blue
            bool active = r.status == SiteRowStatus.active, locked = r.status == SiteRowStatus.locked;
            var row = Ui.Row(10, false);
            row.style.alignItems = Align.Center;
            Ui.Round(row, Theme.RadiusMd);
            Ui.Pad(row, 8, 8);
            row.style.backgroundColor = active ? Theme.Blue50 : StyleTb.Clear;
            var code = Ui.T(r.code, Theme.FsXs, Color.white, true, false);
            TbSiteCode(code, locked);
            var text = new VisualElement();
            Ui.Grow(text);
            var name = Ui.T(r.name, Theme.FsBody, Theme.Ink900, true, false);
            name.style.maxWidth = 230;
            name.style.overflow = Overflow.Hidden;
            name.style.textOverflow = TextOverflow.Ellipsis;
            text.Add(name);
            text.Add(Ui.T(siteMessage != null && siteMessage.Value.id == r.id ? siteMessage.Value.text : sub, Theme.FsCaption, Theme.Ink500));
            VisualElement end;
            if (live)
            {
                if (active) end = Ui.Chip("Live", Tone.good);
                else if (r.alerts != 0) end = BarUi.IconChip(HudGlyph.warning, r.alerts.ToString(CultureInfo.InvariantCulture), Tone.warn);
                else end = Ui.Chip("Open", Tone.info);
            }
            else if (r.status == SiteRowStatus.available)
            {
                string id = r.id;
                end = StyleTb.Btn($"Open · {Format.FmtMoney(r.openCost, compact: true)}", () => OpenSiteFromMenu(id), StyleTb.Variant.open, r.blocker == null, r.blocker ?? $"Open {r.name}");
            }
            else end = new HudGlyphView(HudGlyph.lockIcon, 15, Theme.Ink500);
            Ui.Kids(row, code, text, end);
            if (live)
            {
                string id = r.id;
                bool here = active;
                // .siteRowButton: a pale wash under the pointer (the palest blue on the site on screen)
                StyleTb.Clickable(row, active ? Theme.Blue50 : StyleTb.Clear, active ? Theme.Blue50 : Theme.Ink50, () =>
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
            // the site left behind keeps its view for when the player comes back to it
            RememberSiteView();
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
            // the camera comes back to where the player left each site (HudTopBar.RestoreSiteView)
            RememberSiteView();
            if (runner.SwitchSite(id)) RestoreSiteView(id);
        }

        static readonly Dictionary<NotificationSeverity, (HudGlyph glyph, Tone tone)> BAR_SEVERITY = new Dictionary<NotificationSeverity, (HudGlyph, Tone)>
        {
            [NotificationSeverity.info] = (HudGlyph.info, Tone.info),
            [NotificationSeverity.success] = (HudGlyph.success, Tone.good),
            [NotificationSeverity.warning] = (HudGlyph.warning, Tone.warn),
            [NotificationSeverity.critical] = (HudGlyph.critical, Tone.bad),
        };

        /// <summary>A notification's icon colour (TopBar.module.css .sev-*).</summary>
        static Color TbSeverityInk(NotificationSeverity s)
        {
            switch (s)
            {
                case NotificationSeverity.success: return Theme.Green600;
                case NotificationSeverity.warning: return Theme.Amber600;
                case NotificationSeverity.critical: return Theme.Red500;
                default: return Theme.Blue600;
            }
        }

        /// <summary>The notifications list: what is new first, then the rest (routine records come in already read), 30 in all.</summary>
        void BuildNotifications(VisualElement c, GameState s)
        {
            if (notifScroll == null)
            {
                // TopBar.module.css .popHead with its .linkBtn, and .notifList (a thin scrollbar)
                var head = TbPopHead();
                head.style.alignItems = Align.Center;
                var mark = StyleTb.LinkBtn("Mark all read", BarMarkAllRead);
                Ui.Kids(head, Ui.T("Notifications", Theme.FsBody, Theme.Ink900, true, false), Ui.Spacer(), mark);
                c.Add(head);
                notifScroll = new ScrollView(ScrollViewMode.Vertical);
                notifScroll.style.maxHeight = 460;
                notifScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                StyleTb.ThinScroller(notifScroll);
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
                // .noResults
                var none = Ui.T("All quiet.", Theme.FsMeta, Theme.Ink500);
                none.style.unityTextAlign = TextAnchor.MiddleCenter;
                Ui.Pad(none, 14, 10);
                notifScroll.Add(none);
            }
            double now = Math.Floor(s.time / 6) * 6;
            for (int i = 0; i < items.Count; i++)
            {
                var n = items[i];
                // a line between what is new and what has been seen (or was routine): .notifDivider
                bool divider = n.read && i > 0 && !items[i - 1].read;
                if (divider)
                {
                    var earlier = Ui.T("EARLIER", Theme.FsCaption, Theme.Ink500, false, false);
                    Theme.Weight(earlier, 600);
                    earlier.style.letterSpacing = 0.7f;
                    earlier.style.paddingTop = 10;
                    earlier.style.paddingBottom = 4;
                    earlier.style.paddingLeft = 8;
                    earlier.style.paddingRight = 8;
                    notifScroll.Add(earlier);
                }
                // .notif: the severity's icon, the title over the body, the time; what is new on the palest blue
                var (glyph, _) = BAR_SEVERITY[n.severity];
                var row = Ui.Row(10, false);
                Ui.Round(row, 9);
                Ui.Pad(row, 9, 8);
                row.style.marginTop = i > 0 && !divider ? 2 : 0;
                var icon = new HudGlyphView(glyph, 16, TbSeverityInk(n.severity));
                icon.style.marginTop = 1;
                var text = new VisualElement();
                Ui.Grow(text);
                text.Add(Ui.T(n.title, Theme.FsMeta, Theme.Ink900, true));
                if (!string.IsNullOrEmpty(n.body))
                {
                    var b = Ui.T(n.body, Theme.FsMeta, Theme.Ink500);
                    b.style.marginTop = 2;
                    text.Add(b);
                }
                var when = Ui.T(Format.FmtRelative(n.t - now), Theme.FsCaption, Theme.Ink400, false, false);
                Ui.Kids(row, icon, text, when);
                string id = n.id;
                StyleTb.Clickable(row, n.read ? StyleTb.Clear : Theme.Blue50, n.read ? Theme.Ink50 : Theme.Blue100, () => BarOpenNotification(id));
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
                case NotificationLink.company: ShowTab(HudTab.company); break;
                case NotificationLink.finance: ShowTab(HudTab.company); break;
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
            if (coached != null && coached != coach && tabButtons.TryGetValue(coached.Value, out var was)) TbUncoach(was.button);
            coached = coach;
            if (coach == null || !tabButtons.TryGetValue(coach.Value, out var b)) return;
            if (TbCoachSaved == null || TbCoachSaved.e != b.button) TbCoachSaved = TbCoachLook.Of(b.button);
            float pulse = 0.5f - 0.5f * Mathf.Cos(Time.unscaledTime * 2 * Mathf.PI / 1.4f);
            // NavTabs.module.css .coach: blue ink on the palest blue, a 2 px blue ring inside the tab that pulses; with reduced
            // motion the ring holds still (the original's prefers-reduced-motion rule). The ring takes its room from the
            // padding, so the tab keeps its size, and the tab's own look comes back once it is opened (TbUncoach).
            Theme.Border(b.button, BarUi.Tint(BarCoachBlue, GameSettings.Calm ? 0.7f : Mathf.Lerp(0.25f, 0.85f, pulse)), 2);
            TbCoachSaved.Inset(2);
            b.button.style.backgroundColor = Theme.Blue50;
            b.button.style.color = BarCoachInk;
        }

        /// <summary>The coached tab's own look (its inline padding, line, face and ink, and the room they take), to put back after the coach.</summary>
        TbCoachLook TbCoachSaved;

        sealed class TbCoachLook
        {
            public VisualElement e;
            StyleLength pt, pb, pl, pr;
            StyleFloat bt, bb, bl, br;
            StyleColor ct, cb, cl, cr, bg, ink;
            float rt, rb, rl, rr;

            public static TbCoachLook Of(VisualElement e)
            {
                var s = e.style;
                var r = e.resolvedStyle;
                float Room(float pad, float border) => float.IsNaN(pad) || float.IsNaN(border) ? float.NaN : pad + border;
                return new TbCoachLook
                {
                    e = e,
                    pt = s.paddingTop, pb = s.paddingBottom, pl = s.paddingLeft, pr = s.paddingRight,
                    bt = s.borderTopWidth, bb = s.borderBottomWidth, bl = s.borderLeftWidth, br = s.borderRightWidth,
                    ct = s.borderTopColor, cb = s.borderBottomColor, cl = s.borderLeftColor, cr = s.borderRightColor,
                    bg = s.backgroundColor, ink = s.color,
                    rt = Room(r.paddingTop, r.borderTopWidth), rb = Room(r.paddingBottom, r.borderBottomWidth),
                    rl = Room(r.paddingLeft, r.borderLeftWidth), rr = Room(r.paddingRight, r.borderRightWidth),
                };
            }

            /// <summary>Padding that keeps the tab's size with a ring `w` wide (unknown before its first layout: left alone).</summary>
            public void Inset(float w)
            {
                if (!float.IsNaN(rt)) e.style.paddingTop = Mathf.Max(0, rt - w);
                if (!float.IsNaN(rb)) e.style.paddingBottom = Mathf.Max(0, rb - w);
                if (!float.IsNaN(rl)) e.style.paddingLeft = Mathf.Max(0, rl - w);
                if (!float.IsNaN(rr)) e.style.paddingRight = Mathf.Max(0, rr - w);
            }

            public void Restore()
            {
                var s = e.style;
                s.paddingTop = pt;
                s.paddingBottom = pb;
                s.paddingLeft = pl;
                s.paddingRight = pr;
                s.borderTopWidth = bt;
                s.borderBottomWidth = bb;
                s.borderLeftWidth = bl;
                s.borderRightWidth = br;
                s.borderTopColor = ct;
                s.borderBottomColor = cb;
                s.borderLeftColor = cl;
                s.borderRightColor = cr;
                s.backgroundColor = bg;
                s.color = ink;
            }
        }

        /// <summary>The tab's own look back, once the guided shift no longer points at it.</summary>
        void TbUncoach(VisualElement tabButton)
        {
            if (TbCoachSaved != null && TbCoachSaved.e == tabButton) TbCoachSaved.Restore();
            TbCoachSaved = null;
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
            tutorialMovedByPlayer = false;
            tutorialDockedByAutopilot = null;
            topSlowAt = 0;
            cashKey = null;
            bellUnread = -1;
            // the views kept for the last career's sites go with it
            siteViews.Clear();
            BarResetCamera();
        }

        /// <summary>Each open site's view (look-at point, zoom and turn) as the player last left it, while this career is on screen.</summary>
        readonly Dictionary<string, (Vector3 at, float zoom, float yaw)> siteViews = new Dictionary<string, (Vector3, float, float)>();

        /// <summary>Keep the view of the site on screen, to come back to it there (where the camera is headed, if it is gliding).</summary>
        void RememberSiteView()
        {
            var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
            if (rig == null || runner?.Net == null) return;
            siteViews[runner.Net.activeId] = (rig.Desired, rig.DesiredZoom, rig.DesiredYaw);
        }

        /// <summary>
        /// The view of a site the player has switched to: where they left it, or (the first visit this session) the view
        /// a site opens on. Each site's layout is its own, so the last site's view would show the wrong place.
        /// </summary>
        void RestoreSiteView(string id)
        {
            var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
            if (rig == null) return;
            if (!siteViews.TryGetValue(id, out var v))
            {
                BarResetCamera();
                return;
            }
            // put there at once, as the opening view is (the whole world under the camera has just changed): the glide's
            // end set, then the camera itself, which the rig adopts as it is (CameraRig.Adopt)
            rig.GoTo(v.at, v.zoom, v.yaw);
            rig.target = new Vector3(v.at.x, 0, v.at.z);
            rig.distance = rig.DistanceFor(v.zoom);
            rig.yaw = v.yaw;
            rig.Apply();
        }

        /// <summary>The camera back to its starting view of the site.</summary>
        void BarResetCamera()
        {
            var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
            if (rig == null) return;
            // a glide in progress ends where the camera is put
            rig.Focus(-20, -18);
            rig.target = new Vector3(-20, 0, 18);
            rig.yaw = CameraRig.START_YAW;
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
        /// While Pause while reading holds the game (HudAccess), a new decision is waited for as one arriving while paused
        /// for the first, and a decision settled meanwhile leaves the carrying on to the page closing.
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
            if (decisionsFresh.Count > 0 && started && GameSettings.PauseForDecisions && (runner.speed != 0 || decisionsHeld.Count > 0 || readingPause.Held))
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
                // settled wherever the player is looking now (with a page still open that pauses, it carries on when that closes)
                decisionsHeld.Clear();
                if (started && runner.speed == 0 && !readingPause.Held) runner.SetSpeed(runner.ResumeSpeed);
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

        /// <summary>A menu hanging under a top bar button, over the panel (TopBar.module.css .popover: white, a light line, the large radius).</summary>
        public static VisualElement Popover(float width)
        {
            var p = new VisualElement();
            p.style.position = Position.Absolute;
            p.style.width = width;
            Theme.PopFrame(p, Theme.RadiusLg);
            Ui.Pad(p, 12, 12);
            p.style.display = DisplayStyle.None;
            return p;
        }

        /// <summary>A chip in a tone with an icon before its text (primitives' .chip: the tone's ink on its soft wash).</summary>
        public static VisualElement IconChip(HudGlyph glyph, string text, Tone tone)
        {
            var ink = Theme.ToneInk(tone);
            var chip = Ui.Row(4);
            chip.style.backgroundColor = Theme.ToneSoft(tone);
            Ui.Round(chip, 10.5f);
            chip.style.height = 21;
            chip.style.paddingTop = 0;
            chip.style.paddingBottom = 0;
            chip.style.paddingLeft = 6;
            chip.style.paddingRight = 8;
            chip.style.flexShrink = 0;
            var label = Ui.T(text, Theme.FsCaption, ink, false, false);
            Theme.Weight(label, 600);
            Ui.Kids(chip, new HudGlyphView(glyph, 12, ink), label);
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
                    // lucide's star: an outline, as every icon of the original's is
                    var pts = new float[20];
                    for (int i = 0; i < 10; i++)
                    {
                        float a = (-90 + i * 36) * Mathf.Deg2Rad;
                        float rad = i % 2 == 0 ? 10f : 4.3f;
                        pts[i * 2] = 12 + Mathf.Cos(a) * rad;
                        pts[i * 2 + 1] = 13 + Mathf.Sin(a) * rad;
                    }
                    Poly(true, false, pts);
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
