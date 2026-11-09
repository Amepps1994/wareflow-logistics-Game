using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using RECT = WareFlow.Game.WinWindow.RECT;

namespace WareFlow.Game
{
    /// <summary>
    /// The game's window, kept as the original desktop app kept it (desktop/main.mjs), in a Windows player:
    ///  - one copy at a time (SingleInstance): a second launch brings this window forward and quits;
    ///  - the first launch opens maximised; after that the window comes back as it was left: its size and place (pulled
    ///    onto the display it lands on, and only if its title bar would be on a connected display), maximised or not,
    ///    and fullscreen. That lives in window-state.json beside settings.json, written when the game quits;
    ///  - F11 or Alt+Enter switch fullscreen (a borderless window over the whole display, as Electron's), as does the
    ///    Fullscreen line in Settings → Display (Hud.BuildWindowSettings); leaving it puts the window back where it was;
    ///  - the title bar says "WareFlow: Logistics Command";
    ///  - a minimised window saves the career on screen and stops until it comes back, as the original's page did when
    ///    its window was hidden (whatever Pause in the background says).
    /// Nothing here runs in the editor, in batch mode or in a check of a build (-wareflowSmoke, -wareflowBench,
    /// -wareflowLeakCheck, -wareflowSaveCheck), whose window is left as Unity opens it (Unity's -screen-width and
    /// -screen-height set it).
    /// </summary>
    public sealed class WindowState : MonoBehaviour
    {
        // ------------------------------------------------------------------ for the HUD

        /// <summary>The window is (or is switching to) fullscreen.</summary>
        public static bool Fullscreen => instance != null ? instance.fullscreen : Screen.fullScreenMode != FullScreenMode.Windowed;

        /// <summary>There is a game window to manage (a Windows player, not the editor).</summary>
        public static bool Available => instance != null;

        /// <summary>Raised when the window goes fullscreen or leaves it (F11, Alt+Enter, Settings).</summary>
        public static event Action Changed;

        /// <summary>Fullscreen on or off (the Settings line; F11 and Alt+Enter do the same).</summary>
        public static void SetFullscreen(bool on)
        {
            if (instance != null) instance.Switch(on);
        }

        // ------------------------------------------------------------------ the start

        /// <summary>What window-state.json held at the start (null on the first launch, or when it could not be read).</summary>
        sealed class Saved
        {
            public RECT? bounds;
            public bool maximized;
            public bool fullscreen;
        }

        static WindowState instance;
        static IntPtr window;
        static Saved saved;
        static bool setUp;
        // the size and place it has when neither maximised nor fullscreen, to come back to; and whether it was maximised,
        // as last seen while neither minimised nor fullscreen (as the original's normalBounds and maximized)
        static RECT normal;
        static bool haveNormal;
        static bool maximized = true;
        static int clientWidth, clientHeight;

        const string FILE = "window-state.json";

        /// <summary>
        /// window-state.json beside settings.json, or null while the data folder is not known yet. Worked out as
        /// GameRunner.SaveDir is (the -wareflowSaveDir folder, else saves/ in the pinned data folder, GameRunner.DataDir)
        /// without asking SaveDir: it keeps the first answer for the whole game, and this is asked before the engine is
        /// fully up.
        /// </summary>
        static string StatePath()
        {
            if (GameRunner.SaveDirOverridden) return Path.Combine(GameRunner.SaveDir, FILE);
            string data = GameRunner.DataDir;
            return string.IsNullOrEmpty(data) ? null : Path.Combine(data, DataFolder.SAVES, FILE);
        }

        /// <summary>A Windows player playing for real (not the editor, a batch run or a check of the build); ProblemReporter's running marker asks it too.</summary>
        internal static bool Wanted
        {
            get
            {
                if (Application.platform != RuntimePlatform.WindowsPlayer || Application.isBatchMode) return false;
                var args = Environment.GetCommandLineArgs();
                return Array.IndexOf(args, "-wareflowSmoke") < 0 && Array.IndexOf(args, "-wareflowShot") < 0 && !BenchRun.Requested && !LeakCheck.Requested && !SaveCheck.Requested;
            }
        }

        // before anything is drawn: the single copy, and the window put where it was left before the splash screen shows.
        // (UNITY_5_3_OR_NEWER is defined whenever Unity compiles the game; a plain .NET compile of these sources, such as
        // a compile check, has no scripting module to give the attribute its base class.)
#if UNITY_5_3_OR_NEWER
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
#endif
        static void Early()
        {
            if (!Wanted) return;
            try
            {
                if (!SingleInstance.Claim()) return;
                window = WinWindow.OwnWindow();
                if (window != IntPtr.Zero) SetUp();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"WareFlow: the window could not be set up at the start ({e.Message}).");
            }
        }

#if UNITY_5_3_OR_NEWER
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
#endif
        static void Boot()
        {
            if (!Wanted) return;
            var go = new GameObject("WareFlow window") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            if (SingleInstance.Leaving)
            {
                // the second copy: silent and out of sight until it has quit
                AudioListener.volume = 0;
                AudioListener.pause = true;
                go.AddComponent<SecondCopy>();
            }
            else instance = go.AddComponent<WindowState>();
        }

        /// <summary>The title, the saved state read and the window put back as it was left (once; later if the data folder is not known yet).</summary>
        static void SetUp()
        {
            if (setUp) return;
            var path = StatePath();
            if (path == null) return;
            setUp = true;
            WinWindow.SetTitle(window, GameVersion.WindowTitle);
            saved = Load(path);
            // where Unity opened it (its first size, centred): the place to come back to when none was saved
            if (!WinWindow.Borderless(window) && !WinWindow.Maximized(window) && WinWindow.Bounds(window, out var opened))
            {
                normal = opened;
                haveNormal = true;
            }
            // first launch: maximised; after that, as it was left
            maximized = saved == null || saved.maximized;
            if (saved != null && saved.bounds.HasValue)
            {
                normal = saved.bounds.Value;
                haveNormal = true;
            }
            // a window Unity opened fullscreen (it remembers that itself) keeps the place for when it leaves fullscreen
            if (WinWindow.Borderless(window)) return;
            if (saved != null && saved.bounds.HasValue) WinWindow.Place(window, normal);
            if (maximized) WinWindow.Show(window, WinWindow.SW_MAXIMIZE);
        }

        static Saved Load(string path)
        {
            JObject o;
            try
            {
                if (!File.Exists(path)) return null;
                o = JObject.Parse(File.ReadAllText(path));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"WareFlow: window-state.json could not be read ({e.Message}); the window opens as on the first launch.");
                return null;
            }
            var s = new Saved
            {
                // maximised unless it was saved as not (the original's `saved.maximized !== false`)
                maximized = !(o["maximized"] is JValue m && m.Type == JTokenType.Boolean && !(bool)m),
                fullscreen = o["fullscreen"] is JValue f && f.Type == JTokenType.Boolean && (bool)f,
            };
            if (o["bounds"] is JObject b && Int(b, "x", out int x) && Int(b, "y", out int y) && Int(b, "width", out int w) && Int(b, "height", out int h) && w >= 400 && h >= 300)
            {
                var r = RECT.Of(x, y, w, h);
                if (OnScreen(r)) s.bounds = Fit(r);
            }
            return s;
        }

        static bool Int(JObject o, string key, out int v)
        {
            v = 0;
            var t = o[key];
            if (t == null || (t.Type != JTokenType.Integer && t.Type != JTokenType.Float)) return false;
            double d = (double)t;
            if (double.IsNaN(d) || double.IsInfinity(d) || Math.Abs(d) > 1e6) return false;
            v = (int)Math.Round(d);
            return true;
        }

        /// <summary>
        /// The title bar lands on a connected display, or the window could open where nobody can reach it: the original's
        /// test, that some display's work area takes in more than 120 px of the window's width at each end and the top 40
        /// px of it (8 px of slack above). Any such display holds a point of the line 24 px below the window's top edge
        /// between 120 px in from either end, so the displays under points along that line, 200 px apart and at both
        /// ends, are the ones to test.
        /// </summary>
        static bool OnScreen(RECT b)
        {
            int y = b.top + 24, from = b.left + 121, to = b.right - 121;
            for (int x = from; ; x = Math.Min(x + 200, to))
            {
                if (WinWindow.WorkAreaAt(x, y, out var a) && b.right - 120 > a.left && b.left + 120 < a.right && b.top >= a.top - 8 && b.top + 40 <= a.bottom) return true;
                if (x >= to) return false;
            }
        }

        /// <summary>
        /// The bounds pulled into the work area of the display they are most on: a window left on a larger monitor would
        /// otherwise come back with its right and bottom edges off the smaller screen it opens on.
        /// </summary>
        static RECT Fit(RECT b)
        {
            if (!WinWindow.WorkAreaOf(b, out var a)) return b;
            int w = Math.Min(b.Width, a.Width), h = Math.Min(b.Height, a.Height);
            int x = Math.Min(Math.Max(b.left, a.left), a.left + a.Width - w);
            int y = Math.Min(Math.Max(b.top, a.top), a.top + a.Height - h);
            return RECT.Of(x, y, w, h);
        }

        static void Write(bool fullscreen)
        {
            try
            {
                var o = new JObject();
                if (haveNormal) o["bounds"] = new JObject { ["x"] = normal.left, ["y"] = normal.top, ["width"] = normal.Width, ["height"] = normal.Height };
                o["maximized"] = maximized;
                o["fullscreen"] = fullscreen;
                // written whole or not at all (the window is often closed by a shutdown)
                string why = SafeFile.WriteAtomic(Path.Combine(GameRunner.SaveDir, FILE), o.ToString(Newtonsoft.Json.Formatting.None), null);
                if (why != null) throw new IOException(why);
            }
            catch (Exception e)
            {
                // not worth failing a quit over
                Debug.LogWarning($"WareFlow: window-state.json could not be written ({e.Message}).");
            }
        }

        // ------------------------------------------------------------------ while it runs

        bool fullscreen;
        bool minimized;
        /// <summary>Frames until the window is put back where it was, after leaving fullscreen (Unity switches at the end of a frame).</summary>
        int restoreIn;
        /// <summary>Frames during a switch in which the window is not watched (it passes through sizes that mean nothing).</summary>
        int settle;
        bool verified;
        GameRunner runner;

        void Start()
        {
            if (window == IntPtr.Zero) window = WinWindow.OwnWindow();
            if (window != IntPtr.Zero) SetUp();
            fullscreen = Screen.fullScreenMode != FullScreenMode.Windowed;
            // fullscreen as it was left, or not (Unity starts as it last ran, which may be neither)
            bool want = saved != null && saved.fullscreen;
            if (want != fullscreen) Switch(want);
        }

        void Update()
        {
            if (window == IntPtr.Zero)
            {
                window = WinWindow.OwnWindow();
                if (window == IntPtr.Zero) return;
                SetUp();
            }
            // F11 or Alt+Enter: fullscreen
            var kb = Keyboard.current;
            if (kb != null && (kb.f11Key.wasPressedThisFrame || (kb.altKey.isPressed && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame))))
                Switch(!fullscreen);

            bool iconic = WinWindow.Minimized(window);
            if (iconic != minimized)
            {
                minimized = iconic;
                Minimise(iconic);
            }
            if (restoreIn > 0 && --restoreIn == 0) PutBack();
            if (settle > 0)
            {
                if (--settle == 0) WinWindow.SetTitle(window, GameVersion.WindowTitle);
                return;
            }
            if (!verified)
            {
                verified = true;
                Verify();
            }
            // fullscreen changed some other way: follow it
            bool now = Screen.fullScreenMode != FullScreenMode.Windowed;
            if (now != fullscreen)
            {
                fullscreen = now;
                Changed?.Invoke();
            }
            if (!fullscreen && !iconic) Track();
        }

        /// <summary>The place and state to come back to, as last seen while neither minimised nor fullscreen.</summary>
        void Track()
        {
            maximized = WinWindow.Maximized(window);
            if (maximized) return;
            if (WinWindow.Bounds(window, out var r))
            {
                normal = r;
                haveNormal = true;
            }
            if (WinWindow.ClientSize(window, out int w, out int h))
            {
                clientWidth = w;
                clientHeight = h;
            }
        }

        /// <summary>The first frame: still as it was left (Unity may have moved or shown the window again since the start)?</summary>
        void Verify()
        {
            if (fullscreen || minimized) return;
            if (maximized)
            {
                if (!WinWindow.Maximized(window)) WinWindow.Show(window, WinWindow.SW_MAXIMIZE);
            }
            else if (haveNormal && saved != null && saved.bounds.HasValue && WinWindow.Bounds(window, out var r)
                     && (Math.Abs(r.left - normal.left) > 2 || Math.Abs(r.top - normal.top) > 2 || Math.Abs(r.Width - normal.Width) > 2 || Math.Abs(r.Height - normal.Height) > 2))
                WinWindow.Place(window, normal);
        }

        void Switch(bool on)
        {
            if (window == IntPtr.Zero || (on == fullscreen && restoreIn == 0)) return;
            if (on)
            {
                if (!fullscreen && !minimized && settle == 0) Track();
                // over the whole of the display the window is on, at its own resolution
                var d = Screen.mainWindowDisplayInfo;
                int w = d.width > 0 ? d.width : Screen.currentResolution.width;
                int h = d.height > 0 ? d.height : Screen.currentResolution.height;
                Screen.SetResolution(w, h, FullScreenMode.FullScreenWindow);
                restoreIn = 0;
            }
            else
            {
                Screen.SetResolution(clientWidth > 0 ? clientWidth : 1600, clientHeight > 0 ? clientHeight : 900, FullScreenMode.Windowed);
                restoreIn = 3;
            }
            fullscreen = on;
            settle = 4;
            Changed?.Invoke();
        }

        /// <summary>Out of fullscreen: back to the size and place it had, maximised if it was.</summary>
        void PutBack()
        {
            if (haveNormal) WinWindow.Place(window, normal);
            if (maximized) WinWindow.Show(window, WinWindow.SW_MAXIMIZE);
            settle = 3;
        }

        /// <summary>
        /// Minimised: the career on screen is saved and the game stops until the window comes back (a player that runs in
        /// the background would otherwise play on unseen); restored, it runs in the background again as usual.
        /// </summary>
        void Minimise(bool now)
        {
            if (now)
            {
                if (runner == null) runner = FindAnyObjectByType<GameRunner>();
                if (runner != null && !runner.InTitle && runner.Net != null && !runner.Net.GameOver) runner.Save();
                Write(fullscreen);
                Application.runInBackground = false;
            }
            else Application.runInBackground = true;
        }

        void OnApplicationQuit()
        {
            if (window != IntPtr.Zero && !fullscreen && !minimized && settle == 0) Track();
            Write(fullscreen);
        }

        /// <summary>The second copy of the game: it quits at its first frame, out of sight and without saving (SingleInstance).</summary>
        sealed class SecondCopy : MonoBehaviour
        {
            void Update()
            {
                // the running copy owns the saves: this one must not write the career it may have just read
                var runner = FindAnyObjectByType<GameRunner>();
                if (runner != null) runner.noSave = true;
                WinWindow.Show(WinWindow.OwnWindow(), WinWindow.SW_HIDE);
                Application.Quit();
            }
        }
    }
}
