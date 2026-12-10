using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Config;

namespace WareFlow.Game
{
    /// <summary>
    /// The game's side of problem reports (Game/ProblemReport.cs has the zip and the running marker, with no Unity in
    /// them). In a Windows player playing for real (WindowState.Wanted, and not the second copy SingleInstance turns away)
    /// running.json is written in the saves folder before the scene loads and taken away when the game quits, so one left
    /// behind tells the next start that the last run never quit, and the title screen says so (HudTitle), as a crash when
    /// that run's log (Player-prev.log) ends in Unity's crash report. Save a report (Settings → Advanced, or that notice)
    /// zips this run's and the last run's logs, report.txt (the version, the copy, the build's commit from
    /// build-info.json, Unity, the computer's system and graphics card, the display and the career on screen), the
    /// settings, a list of the saves folder, Unity's crash log from the last two weeks and, only when the player asks, the
    /// career's save, into the file the player picks. Nothing is sent anywhere. Left out on purpose: the computer's name
    /// and Unity's device id (SystemInfo.deviceName, deviceUniqueIdentifier) and the profile (the player's name). The logs
    /// are Unity's own (Application.consoleLogPath, with its -prev log beside it), which stay where Unity puts them
    /// whatever the data folder is (DataFolder).
    /// </summary>
    public static class ProblemReporter
    {
        /// <summary>Each log is cut to its last 8 MB: a log an error filled every frame would make a report too big to send.</summary>
        const long MAX_LOG = 8L * 1024 * 1024;
        const long MAX_CRASH_LOG = 1024L * 1024;
        /// <summary>A save over 32 MB is left out (a busy network's is a few MB).</summary>
        const long MAX_SAVE = 32L * 1024 * 1024;
        /// <summary>How much of the last run's log is read for Unity's crash report (written at its end).</summary>
        const long CRASH_TAIL = 256 * 1024;
        /// <summary>Unity's crash folders this many days old or newer are looked in.</summary>
        const int CRASH_DAYS = 14;

        static bool begun, dismissed;
        static string markerDir;

        /// <summary>The run before this one never quit: what its marker said; null after a clean quit, on a first run, and where nothing is watched.</summary>
        public static RunMarker.Run LastRun { get; private set; }
        /// <summary>The log of the run before this one ends in Unity's crash report.</summary>
        public static bool LastRunCrashed { get; private set; }
        /// <summary>The title screen's notice is up: the last run never quit, and the player has not said Not now or saved a report.</summary>
        public static bool NoticeOpen => LastRun != null && !dismissed;

        public static void DismissNotice() => dismissed = true;

        /// <summary>The title screen's notice.</summary>
        public static string NoticeText() => LastRunCrashed
            ? "WareFlow crashed the last time it ran. Your careers carry on from their last saves. If it happens again, save a problem report and send it with a note of what you were doing; Settings → Advanced can put your saved game in it too."
            : "WareFlow did not close normally the last time it ran: it may have crashed, or been stopped by Windows or Task Manager. Your careers carry on from their last saves. If it happens again, save a problem report and send it with a note of what you were doing.";

        // (UNITY_5_3_OR_NEWER, as in WindowState: a plain .NET compile of these sources has no scripting module for the attribute)
#if UNITY_5_3_OR_NEWER
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
#endif
        static void Reset()
        {
            // (with domain reload off, the editor keeps statics from one play session to the next)
            Application.quitting -= End;
            begun = false;
            dismissed = false;
            markerDir = null;
            LastRun = null;
            LastRunCrashed = false;
        }

#if UNITY_5_3_OR_NEWER
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
#endif
        static void Boot() => Begin();

        /// <summary>
        /// The running marker, once per run, as early as the data folder is known (before the scene loads; Hud.Start asks
        /// again). Never in the editor, batch mode, a check of the build or the second copy, which would take away the
        /// running copy's marker as it quits.
        /// </summary>
        public static void Begin()
        {
            if (begun || !WindowState.Wanted || SingleInstance.Leaving) return;
            string dir = MarkerDir();
            if (dir == null) return;
            begun = true;
            markerDir = dir;
            try
            {
                LastRun = RunMarker.Begin(dir, Application.version, WinWindow.ProcessId, DateTime.UtcNow, out string why);
                if (why != null) Debug.LogWarning($"WareFlow: {RunMarker.FILE} could not be written in {dir} ({why}); if this run does not close, the next start will not say so.");
                if (LastRun != null)
                {
                    LastRunCrashed = ProblemReport.LooksLikeCrash(ProblemReport.ReadTailOrNull(PrevLogPath(), CRASH_TAIL));
                    Debug.Log($"WareFlow: the last run{(LastRun.version != null ? $" (WareFlow {LastRun.version}, started {LastRun.startedAt})" : "")} did not close normally{(LastRunCrashed ? ": its log ends in a crash" : "")}.");
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"WareFlow: the running marker could not be set up ({e.Message}).");
            }
            Application.quitting += End;
        }

        /// <summary>
        /// The saves folder, worked out as WindowState.StatePath does (GameRunner.SaveDir keeps its first answer for the
        /// whole game, so it is asked only when -wareflowSaveDir gives it; otherwise saves/ in the pinned data folder,
        /// GameRunner.DataDir); null while the data folder is not known yet.
        /// </summary>
        static string MarkerDir()
        {
            if (GameRunner.SaveDirOverridden) return GameRunner.SaveDir;
            string data = GameRunner.DataDir;
            return string.IsNullOrEmpty(data) ? null : Path.Combine(data, DataFolder.SAVES);
        }

        static void End()
        {
            if (markerDir != null) RunMarker.End(markerDir);
        }

        /// <summary>The log of the run before this one, beside this run's (Player-prev.log; Editor-prev.log in the editor).</summary>
        static string PrevLogPath()
        {
            string log = Application.consoleLogPath;
            if (string.IsNullOrEmpty(log)) return null;
            return Path.Combine(Path.GetDirectoryName(log) ?? "", Path.GetFileNameWithoutExtension(log) + "-prev" + Path.GetExtension(log));
        }

        /// <summary>Where Unity's crash handler leaves its crash folders (%TEMP%\company\product\Crashes).</summary>
        static string CrashesDir() => Path.Combine(Path.GetTempPath(), Application.companyName, Application.productName, "Crashes");

        /// <summary>
        /// Save a report to `to` (the file the player picked): null when it was written, else why not. With `withSave` and a
        /// career in a slot (not a practice run) the career is saved first, as Export does, and its slot's file goes in as
        /// it is.
        /// </summary>
        public static string Save(GameRunner runner, bool withSave, string to)
        {
            try
            {
                // the user's folder, the temp folder and the user's names (the account's, and the profile folder's own,
                // which a Microsoft account's can differ from) taken out of every text
                string profileDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string folderName = string.IsNullOrEmpty(profileDir) ? null : Path.GetFileName(profileDir.TrimEnd('\\', '/'));
                var r = new ProblemReport(profileDir, Path.GetTempPath(), new[] { Environment.UserName, folderName });
                int slot = withSave && runner != null && runner.Slot > 0 && !runner.Practice ? runner.Slot : 0;
                if (slot > 0 && runner.CanSave && runner.Net != null && !runner.Net.GameOver) runner.Save();
                r.AddFacts("report.txt", Facts(runner, slot), "the version and build, this computer's system and graphics card, and the career on screen");
                string log = Application.consoleLogPath;
                if (!string.IsNullOrEmpty(log))
                {
                    r.AddFile(Path.GetFileName(log), log, MAX_LOG, true, "the game's log for this run");
                    string prev = PrevLogPath();
                    r.AddFile(Path.GetFileName(prev), prev, MAX_LOG, true, "the log of the run before");
                }
                else r.Note("This copy of the game keeps no log file.");
                r.AddText("settings.json", GameSettings.All.ToString(Formatting.Indented), "your settings, the keys you set among them");
                r.AddText("saves-folder.txt", ProblemReport.Listing(GameRunner.SaveDir), "the files in the saves folder with their sizes and times (not what is in them)");
                string crash = ProblemReport.NewestFolder(CrashesDir(), DateTime.UtcNow.AddDays(-CRASH_DAYS));
                if (crash != null)
                {
                    r.AddFile("crash/error.log", Path.Combine(crash, "error.log"), MAX_CRASH_LOG, true, $"Unity's report of the crash in {Path.GetFileName(crash)}");
                    r.Note($"Unity's crash dump for it (crash.dmp) stays in {crash}; send it too if you are asked for it.");
                }
                if (slot > 0) r.AddFile($"save/slot{slot}.json", GameRunner.SlotPath(slot), MAX_SAVE, false, $"the career in slot {slot}, as the game saved it");
                string why = r.Write(to, DateTime.UtcNow);
                if (why == null) Debug.Log($"WareFlow: problem report saved to {to}{(slot > 0 ? $" with slot {slot}'s save" : "")}.");
                else Debug.LogWarning($"WareFlow: the problem report could not be saved to {to} ({why}).");
                return why;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"WareFlow: the problem report could not be made ({e.Message}).");
                return e.Message;
            }
        }

        /// <summary>report.txt: this copy, this computer and the game on screen.</summary>
        static List<(string key, string value)> Facts(GameRunner runner, int slot)
        {
            var inv = CultureInfo.InvariantCulture;
            var f = new List<(string key, string value)>();
            f.Add(("WareFlow", Application.version == GameVersion.Version ? GameVersion.Version : $"{Application.version} (GameVersion {GameVersion.Version})"));
            f.Add(("Copy", BuildChannel.Steam ? "Steam" : "GitHub"));
            f.Add(("Build", Application.isEditor ? "the Unity editor" : ProblemReport.StampText(ProblemReport.ReadStamp(Path.Combine(Application.dataPath, ProblemReport.STAMP_FILE)))));
            f.Add(("Unity", Application.unityVersion));
            var offset = TimeZoneInfo.Local.GetUtcOffset(DateTime.Now);
            string now = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", inv);
            string zone = (offset < TimeSpan.Zero ? "-" : "+") + offset.Duration().ToString(@"hh\:mm", inv);
            f.Add(("Saved", $"{now} UTC (the computer's clock is UTC{zone})"));
            f.Add(("Platform", $"{Application.platform}, {(Environment.Is64BitProcess ? "64" : "32")}-bit"));
            f.Add(("Operating system", SystemInfo.operatingSystem));
            f.Add(("Processor", $"{SystemInfo.processorType}, {SystemInfo.processorCount} threads at {SystemInfo.processorFrequency} MHz"));
            f.Add(("Memory", $"{SystemInfo.systemMemorySize} MB"));
            f.Add(("Graphics card", $"{SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceVendor}), {SystemInfo.graphicsMemorySize} MB"));
            f.Add(("Graphics API", $"{SystemInfo.graphicsDeviceType}: {SystemInfo.graphicsDeviceVersion}, shader level {SystemInfo.graphicsShaderLevel}"));
            var res = Screen.currentResolution;
            f.Add(("Display", $"{res.width} × {res.height} at {res.refreshRateRatio.value.ToString("0.##", inv)} Hz, {Screen.dpi.ToString("0", inv)} dpi"));
            f.Add(("Window", $"{Screen.width} × {Screen.height}, {Screen.fullScreenMode}"));
            int level = QualitySettings.GetQualityLevel();
            f.Add(("Quality", $"{(level >= 0 && level < QualitySettings.names.Length ? QualitySettings.names[level] : "?")}, render scale {GraphicsQuality.RenderScale.ToString("0.##", inv)}"));
            f.Add(("Frame time", $"{(Time.smoothDeltaTime * 1000).ToString("0.0", inv)} ms"));
            f.Add(("Managed memory", $"{(GC.GetTotalMemory(false) / (1024.0 * 1024.0)).ToString("0", inv)} MB"));
            var net = runner != null ? runner.Net : null;
            if (net != null)
            {
                var st = net.Active.state;
                int sites = net.States.Count;
                f.Add(("Career", runner.Practice ? $"a practice run (not saved; the career is in slot {runner.Slot})" : runner.Slot > 0 ? $"slot {runner.Slot}" : "none (the world behind the title screen)"));
                f.Add(("On screen", $"{Sites.SiteDef(st.siteId).@short}, day {st.day}, {Format.ClockString(st.time)}, {sites} site{(sites == 1 ? "" : "s")}, speed {runner.speed}×{(net.GameOver ? ", game over" : "")}{(runner.InTitle ? ", behind the title screen" : "")}"));
                if (runner.SaveError != null) f.Add(("Saving", $"failing: {runner.SaveError}"));
                if (runner.SimFault != null) f.Add(("Simulation", $"stopped on an error, career paused and not saved since: {runner.SimFault}"));
            }
            f.Add(("Saved game in this report", slot > 0 ? $"yes, slot {slot}" : "no"));
            f.Add(("Developer tools", GameSettings.DevToolsOffered ? (GameSettings.DevTools ? "offered, on" : "offered, off") : "not offered"));
            f.Add(("Last run", !begun ? "not watched (the editor, a check or a second copy)"
                : LastRun == null ? "closed normally"
                : $"did not close normally{(LastRunCrashed ? ": its log ends in a crash" : "")}{(LastRun.version != null ? $"; WareFlow {LastRun.version}" : "")}{(LastRun.startedAt != null ? $", started {LastRun.startedAt}" : "")}"));
            f.Add(("Saves folder", GameRunner.SaveDir));
            f.Add(("Log", string.IsNullOrEmpty(Application.consoleLogPath) ? "none" : Application.consoleLogPath));
            f.Add(("Command line", string.Join(" ", Environment.GetCommandLineArgs())));
            f.Add(("Language", $"{CultureInfo.CurrentCulture.Name}, {Application.systemLanguage}"));
            return f;
        }

        /// <summary>The notice for the HUD's pictures (Editor/HudShot's problem:crash, problem:stopped and problem:off), as after such a run.</summary>
        public static void ShotLastRun(string kind)
        {
            dismissed = false;
            LastRunCrashed = kind == "crash";
            LastRun = kind == "crash" || kind == "stopped"
                ? new RunMarker.Run { version = Application.version, startedAt = DateTime.UtcNow.AddHours(-1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) }
                : null;
        }
    }
}
