using System;
using System.Runtime.InteropServices;

namespace WareFlow.Game
{
    /// <summary>
    /// Windows' own Open and Save As dialogs (comdlg32), for importing and exporting save files and saving a problem
    /// report (.zip): a runtime Unity game has no file dialog of its own. Each call is modal to the game's window and
    /// returns the path chosen, or null when the player cancels (or off Windows).
    /// </summary>
    public static class WinFileDialog
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        sealed class OpenFileName
        {
            public int structSize = Marshal.SizeOf(typeof(OpenFileName));
            public IntPtr owner = IntPtr.Zero;
            public IntPtr instance = IntPtr.Zero;
            public string filter;
            public string customFilter;
            public int maxCustomFilter;
            public int filterIndex;
            public IntPtr file;
            public int maxFile;
            public string fileTitle;
            public int maxFileTitle;
            public string initialDir;
            public string title;
            public int flags;
            public short fileOffset;
            public short fileExtension;
            public string defaultExt;
            public IntPtr customData;
            public IntPtr hook;
            public string templateName;
            public IntPtr reservedPtr;
            public int reservedInt;
            public int flagsEx;
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetOpenFileNameW([In, Out] OpenFileName ofn);

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetSaveFileNameW([In, Out] OpenFileName ofn);

        [DllImport("user32.dll")]
        static extern IntPtr GetActiveWindow();
#endif

        const int OFN_OVERWRITEPROMPT = 0x2, OFN_NOCHANGEDIR = 0x8, OFN_PATHMUSTEXIST = 0x800, OFN_FILEMUSTEXIST = 0x1000, OFN_EXPLORER = 0x80000;
        const int MAX_PATH_CHARS = 1024;
        const string FILTER = "WareFlow save (*.json)\0*.json\0All files (*.*)\0*.*\0\0";
        const string ZIP_FILTER = "Zip archive (*.zip)\0*.zip\0All files (*.*)\0*.*\0\0";

        static string Documents => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        /// <summary>Pick a save file to import.</summary>
        public static string Open(string title) => Show(title, null, false, FILTER, "json");

        /// <summary>Pick where to export a save, starting from a suggested file name in Documents.</summary>
        public static string Save(string title, string suggested) => Show(title, suggested, true, FILTER, "json");

        /// <summary>Pick where to save a problem report (a .zip), starting from a suggested file name in Documents.</summary>
        public static string SaveZip(string title, string suggested) => Show(title, suggested, true, ZIP_FILTER, "zip");

        static string Show(string title, string suggested, bool save, string filter, string defaultExt)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            var buffer = Marshal.AllocHGlobal(MAX_PATH_CHARS * 2);
            try
            {
                // the file name box starts with the suggestion (or empty), as a null-terminated string in the buffer
                var start = (suggested ?? "") + "\0";
                Marshal.Copy(start.ToCharArray(), 0, buffer, Math.Min(start.Length, MAX_PATH_CHARS - 1));
                Marshal.WriteInt16(buffer, Math.Min(start.Length, MAX_PATH_CHARS - 1) * 2, 0);
                var ofn = new OpenFileName
                {
                    owner = GetActiveWindow(),
                    filter = filter,
                    filterIndex = 1,
                    file = buffer,
                    maxFile = MAX_PATH_CHARS,
                    initialDir = Documents,
                    title = title,
                    defaultExt = defaultExt,
                    flags = OFN_EXPLORER | OFN_NOCHANGEDIR | OFN_PATHMUSTEXIST | (save ? OFN_OVERWRITEPROMPT : OFN_FILEMUSTEXIST),
                };
                bool ok = save ? GetSaveFileNameW(ofn) : GetOpenFileNameW(ofn);
                return ok ? Marshal.PtrToStringUni(buffer) : null;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
#else
            return null;
#endif
        }
    }
}
