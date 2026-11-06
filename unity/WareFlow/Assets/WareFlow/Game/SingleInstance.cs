using System;
using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// One copy at a time, as the original desktop app (Electron's single-instance lock in desktop/main.mjs), so two
    /// windows never overwrite each other's saves: the first copy holds a named mutex for as long as it runs, and a
    /// second launch brings that copy's window forward (restoring it if minimised) and quits before it shows anything.
    /// Like the original's lock, which belonged to the data folder, the mutex is named after the saves folder: a check
    /// with its own -wareflowSaveDir runs beside the player's game. The installer (unity/Installer) looks for the same
    /// mutex to tell whether the game is running. Windows players only; WindowState calls Claim at start.
    /// </summary>
    public static class SingleInstance
    {
        /// <summary>The mutex of a copy using the player's own saves folder (the installer checks this name too).</summary>
        public const string MUTEX = "Local\\WareFlow.Game";

        static IntPtr held;

        /// <summary>This copy is the second one and is on its way out.</summary>
        public static bool Leaving { get; private set; }

        /// <summary>The mutex for this copy's saves folder.</summary>
        static string Name() => GameRunner.SaveDirOverridden ? $"{MUTEX}.{Fnv(GameRunner.SaveDir.ToLowerInvariant()):x8}" : MUTEX;

        static uint Fnv(string s)
        {
            uint h = 2166136261;
            foreach (char c in s)
            {
                h ^= c;
                h *= 16777619;
            }
            return h;
        }

        /// <summary>
        /// Take the lock: true for the first copy (it keeps the lock until it exits), false when another copy has it,
        /// in which case that copy's window comes forward and this one hides its window and quits.
        /// </summary>
        public static bool Claim()
        {
            if (held != IntPtr.Zero) return true;
            if (Leaving) return false;
            var h = WinWindow.Mutex(Name(), out bool existed);
            // no mutex at all (it could not be made): better to run than to refuse to start
            if (h == IntPtr.Zero) return true;
            if (!existed)
            {
                held = h;
                return true;
            }
            // the handle would keep the other copy's mutex alive after it quits, so let it go now
            WinWindow.Close(h);
            Leaving = true;
            BringOtherForward();
            WinWindow.Show(WinWindow.OwnWindow(), WinWindow.SW_HIDE);
            Application.Quit();
            return false;
        }

        /// <summary>The running copy's window: restored if minimised, and given the focus.</summary>
        static void BringOtherForward()
        {
            var other = OtherWindow();
            if (other == IntPtr.Zero) return;
            if (WinWindow.Minimized(other)) WinWindow.Show(other, WinWindow.SW_RESTORE);
            WinWindow.Foreground(other);
        }

        /// <summary>
        /// The other copy's main window: a visible Unity window of another process started from this same exe, else one
        /// with the game's title (a copy started from another folder).
        /// </summary>
        static IntPtr OtherWindow()
        {
            uint me = WinWindow.ProcessId;
            string exe = WinWindow.ExePath(me);
            IntPtr byTitle = IntPtr.Zero;
            foreach (var (w, pid) in WinWindow.UnityWindows())
            {
                if (pid == me || !WinWindow.Visible(w)) continue;
                if (exe != null && string.Equals(WinWindow.ExePath(pid), exe, StringComparison.OrdinalIgnoreCase)) return w;
                if (byTitle == IntPtr.Zero && WinWindow.Title(w) == GameVersion.WindowTitle) byTitle = w;
            }
            return byTitle;
        }
    }
}
