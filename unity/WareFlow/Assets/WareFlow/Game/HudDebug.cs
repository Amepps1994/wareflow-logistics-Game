using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Commands;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// Frames per second over a sliding window, and whether the game has run slowly long enough to suggest a lower
    /// setting (the original `render/graphics.ts` FrameMeter: once per session, only while playing).
    /// </summary>
    public sealed class FrameMeter
    {
        /// <summary>Below this many frames per second, sustained, the game suggests a lower setting.</summary>
        public const double SLOW_FPS = 24;

        public double fps;
        int frames;
        double windowStart = -1;
        int slowWindows;
        bool suggested;

        /// <summary>Count a drawn frame (`now` in ms); true when the game has been slow for `slowAfter` windows in a row.</summary>
        public bool Frame(double now, bool playing, int slowAfter = 4)
        {
            if (windowStart < 0) windowStart = now;
            frames++;
            double elapsed = now - windowStart;
            if (elapsed < 2000) return false;
            fps = frames * 1000 / elapsed;
            frames = 0;
            windowStart = now;
            slowWindows = playing && fps < SLOW_FPS ? slowWindows + 1 : 0;
            if (suggested || slowWindows < slowAfter) return false;
            suggested = true;
            return true;
        }

        /// <summary>A pause in drawing (the window hidden) is not a slow frame.</summary>
        public void Reset()
        {
            windowStart = -1;
            frames = 0;
        }
    }

    /// <summary>
    /// The developer tools' debug panel (the original DebugPanel.tsx), shown only with Developer tools on in the settings
    /// and toggled with the backtick key: spawn trucks and work, add cash, finish a task, refill the batteries, clear the
    /// truck queue, level up, force a contract offer, the game speed, the simulation's counters and the bookkeeping checks
    /// (Sim/UiModel/InvariantWatch: locks, pallets, jobs, chargers and numbers on every open site every few seconds of real
    /// time while developer tools are on, panel open or not; read-only, and they do not mark the career). Its commands mark
    /// the career (DebugCommands). Also the frame counter (the original FpsMeter.tsx: frames a second, bottom centre,
    /// with the upscaler in use) and the notice that the game is running slowly (the original WorldRenderer's FrameMeter
    /// check).
    /// </summary>
    public sealed partial class Hud
    {
        bool debugOpen;
        bool? devToolsCache;
        VisualElement debugPanel, debugSpeed;
        Label debugFps, debugLast;
        Label[] debugStats;
        int debugSpeedShown = -1;
        float debugRefreshAt;
        int debugFrames;
        float debugFpsSince = -1;
        int debugFpsShown;

        readonly FrameMeter frameMeter = new FrameMeter();
        float fpsShownAt;
        bool fpsBuilt;

        // the bookkeeping checks (Sim/UiModel/InvariantWatch over Sim/Simulation/Invariants): with developer tools on, every
        // few seconds of real time on every open site, whether the panel is open or not; the panel shows what they found
        readonly InvariantWatch invariantWatch = new InvariantWatch();
        Network invariantNet;
        double invariantMs;
        Label debugBooks, debugBooksLines;

        static readonly string[] DEBUG_STATS = { "tick", "sim s", "trucks", "forklifts", "pallets", "tasks", "shipments", "zone locks", "xp / rep", "next event" };

        /// <summary>Developer tools are on in the settings (read as the setting is saved; a typed getter can replace this).</summary>
        bool DevToolsOn
        {
            get
            {
                if (devToolsCache != null) return devToolsCache.Value;
                bool on;
                try
                {
                    on = GameSettings.All.Value<bool?>("devTools") == true;
                }
                catch (Exception)
                {
                    on = false;
                }
                devToolsCache = on;
                return on;
            }
        }

        /// <summary>
        /// The player's tools, built once with the HUD (one call from Hud.Build, before the top bar's menus): the search box
        /// at the start of the bar and its list, the camera toolbar and the debug panel.
        /// </summary>
        void BuildPlayerTools(VisualElement root, VisualElement bar)
        {
            BuildSearchBox(bar);
            BuildCameraBar(root);
            BuildDebugPanel(root);
            BuildSearchDrop(root);
            toolsSettingsChanged = key =>
            {
                if (this == null) return;
                devToolsCache = null;
                // turning the developer tools on shows the panel, off hides it (the original Settings toggle)
                if (key == "devTools") debugOpen = DevToolsOn;
            };
            GameSettings.Changed += toolsSettingsChanged;
        }

        /// <summary>Every frame (one call from Hud.Update): the search box, the camera toolbar, the bookkeeping checks, the debug panel, the frame counter and the slow-running check.</summary>
        void UpdatePlayerTools(GameState s)
        {
            UpdateSearch(s);
            UpdateCameraBar();
            UpdateBookkeeping();
            UpdateDebugPanel(s);
            UpdateFrameMeter(s);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The frame counter and the running-slowly notice

        /// <summary>The frame counter (Settings → Frame counter), bottom centre.</summary>
        void BuildFpsMeter(VisualElement root)
        {
            // FpsMeter.module.css: white semi-condensed figures on ink at 62 %, 4 px above the gutter
            fps = Ui.T("… FPS", Theme.FsCaption, Theme.Paper, false, false);
            Theme.Weight(fps, 600, true);
            fps.style.position = Position.Absolute;
            fps.style.left = new Length(50, LengthUnit.Percent);
            fps.style.bottom = 20;
            fps.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
            fps.style.backgroundColor = StyleTs.Alpha(Theme.Ink900, 0.62f);
            Ui.Round(fps, Theme.RadiusXs);
            Ui.Pad(fps, 2, 7);
            fps.pickingMode = PickingMode.Ignore;
            fps.style.display = DisplayStyle.None;
            fpsBuilt = true;
            root.Add(fps);
        }

        /// <summary>The upscaler in use and its render scale, for the frame counter ('' while drawing plainly, and in the editor, where the render settings are left alone).</summary>
        static string UpscaleLabel()
        {
            if (Application.isEditor) return "";
            float scale = GraphicsQuality.RenderScale;
            return UpscalerChoice.Label(UpscalerChoice.Resolve(GameSettings.Upscaler, scale), scale);
        }

        /// <summary>A software rasteriser draws the world (no GPU): only a lower Graphics setting helps then.</summary>
        static bool SoftwareRenderer()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return true;
            string n = (SystemInfo.graphicsDeviceName ?? "").ToLowerInvariant();
            return n.Contains("basic render") || n.Contains("warp") || n.Contains("swiftshader") || n.Contains("llvmpipe") || n.Contains("software");
        }

        void UpdateFrameMeter(GameState s)
        {
            float t = Time.unscaledTime;
            // a gap in drawing (the window hidden, a load) is a pause, not a slow frame
            if (Time.unscaledDeltaTime > 1f) frameMeter.Reset();
            bool paused = runner.InTitle || runner.speed == 0 || runner.Net.GameOver;
            // never in batch runs (pictures, checks), whose frames are no measure of a player's
            if (frameMeter.Frame(Time.unscaledTimeAsDouble * 1000, !paused) && GameSettings.Graphics != "low" && !Application.isBatchMode)
                Toast("The game is running slowly",
                    $"About {Js.S(JsMath.Round(frameMeter.fps))} frames a second. A lower Graphics setting{(SoftwareRenderer() ? "" : " or Render scale")} (Settings, top right) should make it smoother.",
                    NotificationSeverity.info);
            if (!fpsBuilt || fps == null) return;
            bool on = GameSettings.ShowFps;
            BarUi.Show(fps, on);
            if (!on || t - fpsShownAt < 0.5f) return;
            fpsShownAt = t;
            int n = (int)JsMath.Round(frameMeter.fps);
            string up = UpscaleLabel();
            // (the original adds "· idle" while it holds drawing to 30 frames a second; the port draws every frame)
            fps.text = n != 0 ? $"{n} FPS{(up != "" ? $" · {up}" : "")}" : "… FPS";
        }

        // -------------------------------------------------------------------------------------------------------------
        // The debug panel

        void BuildDebugPanel(VisualElement root)
        {
            debugPanel = new VisualElement { name = "Debug tools" };
            debugPanel.style.position = Position.Absolute;
            debugPanel.style.left = 404;
            debugPanel.style.top = 104;
            debugPanel.style.width = 290;
            // DebugPanel.module.css .panel: the original's one dark surface (ink at 94 %, its own line and text colours)
            debugPanel.style.backgroundColor = StyleTs.DebugBg;
            Theme.Border(debugPanel, StyleTs.DebugLine);
            Ui.Round(debugPanel, Theme.RadiusLg);
            debugPanel.style.color = StyleTs.DebugText;
            debugPanel.style.fontSize = Theme.FsMeta;
            debugPanel.style.paddingTop = 10;
            debugPanel.style.paddingBottom = 12;
            debugPanel.style.paddingLeft = 12;
            debugPanel.style.paddingRight = 12;

            // .head: the bug in amber, the title in white, the frame rate quiet, and the close button
            var head = Ui.Row(7);
            head.style.marginBottom = 9;
            debugFps = Ui.T("0 fps", Theme.FsCaption, StyleTs.DebugQuiet, false, false);
            Theme.Weight(debugFps, 600);
            var close = new Button(() => debugOpen = false) { tooltip = "Close debug tools" };
            close.style.width = 22;
            close.style.height = 22;
            close.style.paddingTop = 0;
            close.style.paddingBottom = 0;
            close.style.paddingLeft = 0;
            close.style.paddingRight = 0;
            close.style.marginLeft = 0;
            close.style.marginRight = 0;
            close.style.marginTop = 0;
            close.style.marginBottom = 0;
            close.style.alignItems = Align.Center;
            close.style.justifyContent = Justify.Center;
            close.style.flexShrink = 0;
            Theme.Border(close, Color.clear, 0);
            Ui.Round(close, 6);
            void CloseLook(bool hover)
            {
                close.style.backgroundColor = hover ? StyleTs.DebugCloseHover : Color.clear;
                close.Clear();
                close.Add(ToolIcon("x", 14, hover ? Theme.Paper : StyleTs.DebugQuiet));
            }
            CloseLook(false);
            close.RegisterCallback<PointerEnterEvent>(_ => CloseLook(true));
            close.RegisterCallback<PointerLeaveEvent>(_ => CloseLook(false));
            var title = Ui.T("Debug tools", Theme.FsBody, Theme.Paper, false, false);
            Theme.Weight(title, 700);
            Ui.Kids(head, ToolIcon("bug", 15, StyleTs.DebugHead), title, Ui.Spacer(), debugFps, close);
            debugPanel.Add(head);

            // .grid: two columns of small buttons in the panel's dark style, their labels to the left
            var grid = new VisualElement();
            grid.style.flexDirection = FlexDirection.Row;
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.justifyContent = Justify.SpaceBetween;
            DebugCommands Dbg() => runner.Commands.Debug;
            void Tool(string label, Func<CommandResult> fn)
            {
                var b = StyleTs.Btn(label, () => DebugRun(fn), StyleTs.Kind.Dark);
                b.style.width = Length.Percent(49);
                if (grid.childCount >= 2) b.style.marginTop = 5;
                b.style.justifyContent = Justify.FlexStart;
                b.style.unityTextAlign = TextAnchor.MiddleLeft;
                b.style.overflow = Overflow.Hidden;
                grid.Add(b);
            }
            Tool("Spawn inbound", () => Dbg().SpawnTruck(TruckDirection.inbound));
            Tool("Spawn outbound", () => Dbg().SpawnTruck(TruckDirection.outbound));
            Tool("Spawn shipment", () => Dbg().SpawnShipment());
            Tool("Add $10,000", () => Dbg().AddCash(10000));
            Tool("Complete task", () => Dbg().CompleteCurrentTask(selected != null && selected.kind == EntityKind.forklift ? selected.id : null));
            Tool("Refill batteries", () => Dbg().RefillBatteries());
            Tool("Clear truck queue", () => Dbg().ClearTruckQueue());
            Tool("Level up", () => Dbg().LevelUp());
            Tool("Contract offer", () => Dbg().ContractOffer());
            // the incidents told ahead of time (WarningSystem), and an Expert's notice (MoraleSystem, the selected person if any)
            Tool("Warn: sick call", () => Dbg().WarnNow(EventKind.sickCall));
            Tool("Warn: dock works", () => Dbg().WarnNow(EventKind.dockWorks));
            Tool("Warn: power limit", () => Dbg().WarnNow(EventKind.powerLimit));
            Tool("Expert's notice", () => Dbg().StrainExpert(selected != null && selected.kind == EntityKind.staff ? selected.id : null));
            debugPanel.Add(grid);

            // .row: "Game speed" in the panel's light blue-grey, the speeds at the right
            var speedRow = Ui.Row(8);
            speedRow.style.marginTop = 9;
            debugSpeed = new VisualElement();
            Ui.Kids(speedRow, Ui.T("Game speed", Theme.FsMeta, StyleTs.DebugRow, false, false), Ui.Spacer(), debugSpeed);
            debugPanel.Add(speedRow);

            // .stats: two columns over a rule, the terms quiet and the figures white (a long figure wraps, right-aligned)
            var stats = new VisualElement();
            stats.style.flexDirection = FlexDirection.Row;
            stats.style.flexWrap = Wrap.Wrap;
            stats.style.justifyContent = Justify.SpaceBetween;
            stats.style.marginTop = 10;
            stats.style.paddingTop = 8;
            stats.style.borderTopWidth = 1;
            stats.style.borderTopColor = StyleTs.DebugLine;
            debugStats = new Label[DEBUG_STATS.Length];
            for (int i = 0; i < DEBUG_STATS.Length; i++)
            {
                var cell = Ui.Row(6, false);
                cell.style.width = Length.Percent(47.5f);
                if (i >= 2) cell.style.marginTop = 2;
                debugStats[i] = Ui.T("", Theme.FsMeta, Theme.Paper);
                Ui.Grow(debugStats[i]);
                debugStats[i].style.unityTextAlign = TextAnchor.UpperRight;
                var term = Ui.T(DEBUG_STATS[i], Theme.FsMeta, StyleTs.DebugTerm, false, false);
                term.style.flexShrink = 0;
                Ui.Kids(cell, term, debugStats[i]);
                stats.Add(cell);
            }
            debugPanel.Add(stats);
            BuildMeshCount(debugPanel);
            BuildBookkeeping(debugPanel);

            // .ok / .fail: the last tool's answer
            debugLast = Ui.T("", Theme.FsCaption, StyleTs.DebugOk);
            debugLast.style.marginTop = 8;
            debugLast.style.display = DisplayStyle.None;
            debugPanel.Add(debugLast);
            debugPanel.style.display = DisplayStyle.None;
            root.Add(debugPanel);
        }

        /// <summary>Run a debug tool: its answer by the pointer and under the counters, and the HUD brought up to date.</summary>
        void DebugRun(Func<CommandResult> fn)
        {
            if (runner?.Net == null) return;
            var r = fn();
            if (r == null) return;
            debugLast.text = r.message;
            debugLast.style.color = r.ok ? StyleTs.DebugOk : StyleTs.DebugFail;
            debugLast.style.display = DisplayStyle.Flex;
            var mouse = Mouse.current;
            if (mouse != null) HudPingAt(ScreenToHud(mouse.position.ReadValue()) + new Vector2(0, -34), r.message, r.ok);
            panelDirty = true;
            debugRefreshAt = 0;
            // what the tool did to the books, at the next look rather than up to InvariantWatch.INTERVAL later
            invariantWatch.CheckAt(double.NegativeInfinity);
        }

        /// <summary>The backtick key: the debug panel, with developer tools on.</summary>
        void ToggleDebug()
        {
            if (!DevToolsOn) return;
            debugOpen = !debugOpen;
            debugRefreshAt = 0;
        }

        void UpdateDebugPanel(GameState s)
        {
            if (debugPanel == null) return;
            bool show = debugOpen && DevToolsOn && !runner.InTitle;
            BarUi.Show(debugPanel, show);
            if (!show)
            {
                debugFpsSince = -1;
                return;
            }
            // frames a second, counted over a second at a time while the panel is open
            float t = Time.unscaledTime;
            if (debugFpsSince < 0)
            {
                debugFpsSince = t;
                debugFrames = 0;
            }
            debugFrames++;
            if (t - debugFpsSince >= 1)
            {
                debugFpsShown = (int)JsMath.Round(debugFrames / (t - debugFpsSince));
                debugFrames = 0;
                debugFpsSince = t;
                debugFps.text = $"{debugFpsShown} fps";
            }
            if (debugSpeedShown != runner.speed)
            {
                debugSpeedShown = runner.speed;
                debugSpeed.Clear();
                debugSpeed.Add(Ui.Segmented(runner.speed, new[] { (0, "0×"), (1, "1×"), (2, "2×"), (4, "4×"), (8, "8×") }, v => runner.SetSpeed(v)));
            }
            if (t < debugRefreshAt) return;
            debugRefreshAt = t + 0.25f;
            UpdateMeshCount();
            ShowBookkeeping();
            int pending = 0, active = 0;
            foreach (var k in s.tasks.ValuesInPlace)
            {
                if (k.status == TaskStatus.pending) pending++;
                else if (k.status == TaskStatus.active) active++;
            }
            int spawned = s.trucks.CountWhere(x => x.spawned);
            string[] v =
            {
                Js.S(s.tick),
                Js.S(JsMath.Round(s.time)),
                $"{spawned} + {s.trucks.Count - spawned} booked",
                Js.S(s.forklifts.Count),
                Js.S(s.pallets.Count),
                $"{active} active · {pending} pending",
                Js.S(s.shipments.Count),
                Js.S(s.locks.Count),
                $"{Js.S(s.progress.xp)} / {Js.S(JsMath.Round(s.reputation))}",
                $"{Js.S(Math.Max(0, JsMath.Round(s.scheduler.nextEventAt - s.time)))}s",
            };
            for (int i = 0; i < v.Length; i++)
                if (debugStats[i].text != v[i]) debugStats[i].text = v[i];
        }

        // -------------------------------------------------------------------------------------------------------------
        // The meshes in memory (a check that rebuilding the world frees the meshes it built: OwnedMesh)

        Label debugMeshes;

        /// <summary>A line under the counters: the meshes built for the world that are alive now, and every mesh loaded.</summary>
        void BuildMeshCount(VisualElement panel)
        {
            var row = Ui.Row(6, false);
            row.style.marginTop = 2;
            debugMeshes = Ui.T("", Theme.FsMeta, Theme.Paper);
            Ui.Grow(debugMeshes);
            debugMeshes.style.unityTextAlign = TextAnchor.UpperRight;
            var term = Ui.T("meshes", Theme.FsMeta, StyleTs.DebugTerm, false, false);
            term.style.flexShrink = 0;
            Ui.Kids(row, term, debugMeshes);
            panel.Add(row);
        }

        /// <summary>With the counters (four times a second, only while the panel is open).</summary>
        void UpdateMeshCount()
        {
            if (debugMeshes == null) return;
            string v = $"{OwnedMesh.Live} world · {Resources.FindObjectsOfTypeAll<Mesh>().Length} in all";
            if (debugMeshes.text != v) debugMeshes.text = v;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The bookkeeping checks (Sim/Simulation/Invariants through Sim/UiModel/InvariantWatch)

        /// <summary>
        /// A line under the meshes: all in order, or how many problems (and what the latest check cost); under it the
        /// problems themselves and the first one seen, in the panel's red.
        /// </summary>
        void BuildBookkeeping(VisualElement panel)
        {
            var row = Ui.Row(6, false);
            row.style.marginTop = 2;
            debugBooks = Ui.T("", Theme.FsMeta, Theme.Paper);
            Ui.Grow(debugBooks);
            debugBooks.style.unityTextAlign = TextAnchor.UpperRight;
            var term = Ui.T("bookkeeping", Theme.FsMeta, StyleTs.DebugTerm, false, false);
            term.style.flexShrink = 0;
            Ui.Kids(row, term, debugBooks);
            panel.Add(row);
            debugBooksLines = Ui.T("", Theme.FsCaption, StyleTs.DebugFail);
            debugBooksLines.style.marginTop = 4;
            debugBooksLines.style.display = DisplayStyle.None;
            panel.Add(debugBooksLines);
        }

        /// <summary>
        /// Every frame (UpdatePlayerTools), with developer tools on and a game on screen (not the title screen's world): the
        /// checks on every open site when they are due (InvariantWatch.INTERVAL seconds of real time apart, so paused too),
        /// between ticks and read-only. Another career or network starts afresh; the first problem goes to the log once.
        /// </summary>
        void UpdateBookkeeping()
        {
            var net = runner.Net;
            if (net == null || runner.InTitle || !DevToolsOn) return;
            if (!ReferenceEquals(net, invariantNet))
            {
                invariantNet = net;
                invariantWatch.Reset();
            }
            double now = Time.unscaledTimeAsDouble;
            if (!invariantWatch.Due(now)) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string news = invariantWatch.Check(net.States, now);
            invariantMs = sw.Elapsed.TotalMilliseconds;
            // a warning, not an error: the smoke and bench runs count logged errors, and this is a finding for a developer
            if (news != null) UnityEngine.Debug.LogWarning($"WareFlow bookkeeping check: {news}");
        }

        /// <summary>With the counters (four times a second, only while the panel is open): what the latest check found.</summary>
        void ShowBookkeeping()
        {
            if (debugBooks == null) return;
            var w = invariantWatch;
            string v = w.Checks > 0 ? $"{w.Summary} · {Js.Fixed(invariantMs, 1)} ms" : w.Summary;
            if (debugBooks.text != v) debugBooks.text = v;
            debugBooks.style.color = w.Count > 0 || w.Error != null ? StyleTs.DebugFail : w.Faulty > 0 ? StyleTs.DebugHead : w.Checks > 0 ? StyleTs.DebugOk : Theme.Paper;
            string d = w.Detail;
            if (debugBooksLines.text != d) debugBooksLines.text = d;
            BarUi.Show(debugBooksLines, d != "");
        }
    }
}
