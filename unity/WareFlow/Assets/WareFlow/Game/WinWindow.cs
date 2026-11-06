using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace WareFlow.Game
{
    /// <summary>
    /// The few Windows calls the game's window needs (user32 and kernel32), for the single copy (SingleInstance) and the
    /// remembered window (WindowState): finding the player's window, its place, size and state, the displays' work
    /// areas, a named mutex. Unity has no API for a window's position, maximised state or the other copies' windows.
    /// Off Windows every call answers as if there were no window.
    /// </summary>
    static class WinWindow
    {
        /// <summary>The class of a Unity player's main window.</summary>
        public const string UnityWindowClass = "UnityWndClass";

        public const int SW_HIDE = 0, SW_MAXIMIZE = 3, SW_RESTORE = 9;
        public const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
        public const uint MONITOR_DEFAULTTONEAREST = 2;
        public const int GWL_STYLE = -16;
        public const int WS_CAPTION = 0x00C00000;
        public const int ERROR_ALREADY_EXISTS = 183;
        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int left, top, right, bottom;
            public int Width => right - left;
            public int Height => bottom - top;

            public static RECT Of(int x, int y, int width, int height) => new RECT { left = x, top = y, right = x + width, bottom = y + height };
        }

        [StructLayout(LayoutKind.Sequential)]
        struct POINT
        {
            public int x, y;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public int dwFlags;
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindowExW(IntPtr parent, IntPtr childAfter, string className, string windowName);

        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetWindowTextW(IntPtr window, StringBuilder text, int max);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetWindowTextW(IntPtr window, string text);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool IsIconic(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool IsZoomed(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetWindowRect(IntPtr window, out RECT rect);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetClientRect(IntPtr window, out RECT rect);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromRect(ref RECT rect, uint flags);

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromPoint(POINT point, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFO info);

        [DllImport("kernel32.dll")]
        static extern uint GetCurrentProcessId();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateMutexW(IntPtr attributes, [MarshalAs(UnmanagedType.Bool)] bool initialOwner, string name);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll")]
        static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder name, ref uint size);
#endif

        /// <summary>This process's id.</summary>
        public static uint ProcessId
        {
            get
            {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
                return GetCurrentProcessId();
#else
                return 0;
#endif
            }
        }

        /// <summary>The top-level Unity player windows on the desktop, with the process each belongs to.</summary>
        public static List<(IntPtr window, uint process)> UnityWindows()
        {
            var all = new List<(IntPtr, uint)>();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            for (IntPtr w = FindWindowExW(IntPtr.Zero, IntPtr.Zero, UnityWindowClass, null); w != IntPtr.Zero; w = FindWindowExW(IntPtr.Zero, w, UnityWindowClass, null))
            {
                GetWindowThreadProcessId(w, out uint pid);
                all.Add((w, pid));
            }
#endif
            return all;
        }

        /// <summary>This player's own main window, or zero when it has none (yet).</summary>
        public static IntPtr OwnWindow()
        {
            uint me = ProcessId;
            foreach (var (w, pid) in UnityWindows())
                if (pid == me) return w;
            return IntPtr.Zero;
        }

        /// <summary>The full path of a process's executable, or null when it cannot be read.</summary>
        public static string ExePath(uint processId)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                uint size = (uint)sb.Capacity;
                return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString(0, (int)size) : null;
            }
            finally
            {
                CloseHandle(h);
            }
#else
            return null;
#endif
        }

        public static string Title(IntPtr window)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            var sb = new StringBuilder(256);
            int n = GetWindowTextW(window, sb, sb.Capacity);
            return n > 0 ? sb.ToString(0, n) : "";
#else
            return "";
#endif
        }

        public static void SetTitle(IntPtr window, string title)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (window != IntPtr.Zero) SetWindowTextW(window, title);
#endif
        }

        public static bool Visible(IntPtr window)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return window != IntPtr.Zero && IsWindowVisible(window);
#else
            return false;
#endif
        }

        public static bool Minimized(IntPtr window)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return window != IntPtr.Zero && IsIconic(window);
#else
            return false;
#endif
        }

        public static bool Maximized(IntPtr window)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return window != IntPtr.Zero && IsZoomed(window);
#else
            return false;
#endif
        }

        /// <summary>The window has no title bar: Unity's fullscreen window (borderless, over the whole display).</summary>
        public static bool Borderless(IntPtr window)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return window != IntPtr.Zero && (GetWindowLong(window, GWL_STYLE) & WS_CAPTION) != WS_CAPTION;
#else
            return false;
#endif
        }

        public static void Show(IntPtr window, int command)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (window != IntPtr.Zero) ShowWindow(window, command);
#endif
        }

        public static bool Foreground(IntPtr window)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return window != IntPtr.Zero && SetForegroundWindow(window);
#else
            return false;
#endif
        }

        /// <summary>The window's outer rectangle on the desktop (screen pixels).</summary>
        public static bool Bounds(IntPtr window, out RECT rect)
        {
            rect = default;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return window != IntPtr.Zero && GetWindowRect(window, out rect);
#else
            return false;
#endif
        }

        /// <summary>The size of the window's drawing area (what Unity calls the resolution in a window).</summary>
        public static bool ClientSize(IntPtr window, out int width, out int height)
        {
            width = height = 0;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (window == IntPtr.Zero || !GetClientRect(window, out var r)) return false;
            width = r.Width;
            height = r.Height;
            return width > 0 && height > 0;
#else
            return false;
#endif
        }

        /// <summary>Move and size the window (its outer rectangle), keeping its place in the stack and the focus as they are.</summary>
        public static void Place(IntPtr window, RECT rect)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (window != IntPtr.Zero) SetWindowPos(window, IntPtr.Zero, rect.left, rect.top, rect.Width, rect.Height, SWP_NOZORDER | SWP_NOACTIVATE);
#endif
        }

        /// <summary>The work area (the display less the taskbar) of the display a rectangle is most on, or the nearest one.</summary>
        public static bool WorkAreaOf(RECT rect, out RECT work)
        {
            work = default;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            var m = MonitorFromRect(ref rect, MONITOR_DEFAULTTONEAREST);
            return m != IntPtr.Zero && WorkArea(m, out work);
#else
            return false;
#endif
        }

        static bool WorkArea(IntPtr monitor, out RECT work)
        {
            work = default;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfoW(monitor, ref info)) return false;
            work = info.rcWork;
            return true;
#else
            return false;
#endif
        }

        /// <summary>The work area of the display a point is on; false when no display is there.</summary>
        public static bool WorkAreaAt(int x, int y, out RECT work)
        {
            work = default;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            const uint MONITOR_DEFAULTTONULL = 0;
            var m = MonitorFromPoint(new POINT { x = x, y = y }, MONITOR_DEFAULTTONULL);
            return m != IntPtr.Zero && WorkArea(m, out work);
#else
            return false;
#endif
        }

        /// <summary>
        /// Create (or open) a named mutex: its handle, and whether it existed already (another process holds it). A zero
        /// handle means it could not be made either way.
        /// </summary>
        public static IntPtr Mutex(string name, out bool existed)
        {
            existed = false;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            var h = CreateMutexW(IntPtr.Zero, false, name);
            existed = h != IntPtr.Zero && Marshal.GetLastWin32Error() == ERROR_ALREADY_EXISTS;
            return h;
#else
            return IntPtr.Zero;
#endif
        }

        public static void Close(IntPtr handle)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (handle != IntPtr.Zero) CloseHandle(handle);
#endif
        }
    }
}
