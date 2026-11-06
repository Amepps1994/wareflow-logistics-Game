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
    /// truck queue, level up, force a contract offer, the game speed, and the simulation's counters. Its commands mark the
    /// career (DebugCommands). Also the frame counter (the original FpsMeter.tsx: frames a second, bottom centre, with the
    /// upscaler in use) and the notice that the game is running slowly (the original WorldRenderer's FrameMeter check).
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
            GameSettings.Changed += key =>
            {
                if (this == null) return;
                devToolsCache = null;
                // turning the developer tools on shows the panel, off hides it (the original Settings toggle)
                if (key == "devTools") debugOpen = DevToolsOn;
            };
        }

        /// <summary>Every frame (one call from Hud.Update): the search box, the camera toolbar, the debug panel, the frame counter and the slow-running check.</summary>
        void UpdatePlayerTools(GameState s)
        {
            UpdateSearch(s);
            UpdateCameraBar();
            UpdateDebugPanel(s);
            UpdateFrameMeter(s);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The frame counter and the running-slowly notice

        /// <summary>The frame counter (Settings → Frame counter), bottom centre.</summary>
        void BuildFpsMeter(VisualElement root)
        {
            fps = Ui.T("… FPS", 11, Color.white, true, false);
            fps.style.position = Position.Absolute;
            fps.style.left = new Length(50, LengthUnit.Percent);
            fps.style.bottom = 12;
            fps.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
            fps.style.backgroundColor = Ui.Panel;
            Ui.Round(fps, 4);
            Ui.Pad(fps, 2, 7);
            fps.pickingMode = PickingMode.Ignore;
            fps.style.display = DisplayStyle.None;
            fpsBuilt = true;
            root.Add(fps);
        }

        /// <summary>The upscaler in use and its render scale, for the frame counter ('' while drawing plainly, and in the editor, where the render settings are left alone).</summary>
        static string UpscaleLabel()
        {
            if (Application.isEditor || GameSettings.Upscaler == "off") return "";
            float scale = GraphicsQuality.RenderScale;
            return scale < 0.999f ? $"FSR {Mathf.RoundToInt(scale * 100)}%" : "";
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
                    $"About {Js.S(JsMath.Round(frameMeter.fps))} frames a second. A lower Graphics setting{(SoftwareRenderer() ? "" : " or Render scale")} (Menu at the top right, then Settings) should make it smoother.",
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
            debugPanel.style.backgroundColor = Ui.Panel;
            BarUi.Border(debugPanel, 1, new Color(1, 1, 1, 0.12f));
            Ui.Round(debugPanel, 10);
            debugPanel.style.paddingTop = 10;
            debugPanel.style.paddingBottom = 12;
            debugPanel.style.paddingLeft = 12;
            debugPanel.style.paddingRight = 12;

            var head = Ui.Row(7);
            head.style.marginBottom = 9;
            debugFps = Ui.T("0 fps", 11, Ui.Muted, true, false);
            var close = Ui.Btn("", () => debugOpen = false, false, true, "Close debug tools");
            close.style.backgroundColor = Color.clear;
            Ui.Pad(close, 3, 4);
            close.Add(ToolIcon("x", 14, Ui.Muted));
            Ui.Kids(head, ToolIcon("bug", 15, Ui.ToneColor(Tone.warn)), Ui.T("Debug tools", 13, Color.white, true, false), Ui.Spacer(), debugFps, close);
            debugPanel.Add(head);

            var grid = new VisualElement();
            grid.style.flexDirection = FlexDirection.Row;
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.justifyContent = Justify.SpaceBetween;
            DebugCommands Dbg() => runner.Commands.Debug;
            void Tool(string label, Func<CommandResult> fn)
            {
                var b = Ui.Btn(label, () => DebugRun(fn));
                b.style.width = Length.Percent(49);
                b.style.marginTop = 5;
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
            debugPanel.Add(grid);

            var speedRow = Ui.Row(8);
            speedRow.style.marginTop = 9;
            debugSpeed = new VisualElement();
            Ui.Kids(speedRow, Ui.T("Game speed", 12, Ui.Muted, false, false), Ui.Spacer(), debugSpeed);
            debugPanel.Add(speedRow);

            var stats = new VisualElement();
            stats.style.flexDirection = FlexDirection.Row;
            stats.style.flexWrap = Wrap.Wrap;
            stats.style.justifyContent = Justify.SpaceBetween;
            stats.style.marginTop = 10;
            stats.style.paddingTop = 8;
            stats.style.borderTopWidth = 1;
            stats.style.borderTopColor = Ui.Line;
            debugStats = new Label[DEBUG_STATS.Length];
            for (int i = 0; i < DEBUG_STATS.Length; i++)
            {
                var cell = Ui.Row(6);
                cell.style.width = Length.Percent(47);
                cell.style.marginTop = 2;
                debugStats[i] = Ui.T("", 11, Color.white, false, false);
                Ui.Kids(cell, Ui.T(DEBUG_STATS[i], 11, Ui.Faint, false, false), Ui.Spacer(), debugStats[i]);
                stats.Add(cell);
            }
            debugPanel.Add(stats);

            debugLast = Ui.T("", 11, Ui.ToneColor(Tone.good));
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
            debugLast.style.color = Ui.ToneColor(r.ok ? Tone.good : Tone.bad);
            debugLast.style.display = DisplayStyle.Flex;
            var mouse = Mouse.current;
            if (mouse != null) HudPingAt(ScreenToHud(mouse.position.ReadValue()) + new Vector2(0, -34), r.message, r.ok);
            panelDirty = true;
            debugRefreshAt = 0;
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
    }
}
