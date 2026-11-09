using System;

namespace WareFlow.Game
{
    /// <summary>
    /// The game's data folder, pinned to the one WareFlow 2.0.0 to 2.2.0 used. Unity's Application.persistentDataPath is
    /// its data root with the company and product names of Player Settings after it (on Windows
    /// %USERPROFILE%\AppData\LocalLow\&lt;company&gt;\&lt;product&gt;), and Editor/BuildTools writes GameVersion's names there
    /// before every build. Everything of the player's lives in that folder's saves\: the save slots with their .bak, .tmp,
    /// .deleted and .unreadable copies, settings.json, profile.json, profile.skipped and window-state.json. A new company
    /// name (a publisher's, for Steam) or product name would move persistentDataPath and every career would seem gone, so
    /// the game keeps Unity's data root and puts WareFlow\WareFlow after it, whatever the names are. While they are
    /// WareFlow and WareFlow, as in 2.2.0, the folder is persistentDataPath to the character. Unity's own Player.log and
    /// Player-prev.log are not the game's to place: they stay in persistentDataPath, which Application.consoleLogPath
    /// names. -wareflowSaveDir still overrides the saves folder (GameRunner.SaveDir). The GitHub and Steam copies
    /// (BuildChannel) share the folder, so a career carries over from one to the other. Plain string work, with no Path
    /// calls (Unity's separators are forward slashes even on Windows), so it is the same on every system; no Unity in
    /// here, so the tests run it.
    /// </summary>
    public static class DataFolder
    {
        /// <summary>The company folder 2.0.0 to 2.2.0 used (GameVersion.Company then). Changing it strands every career.</summary>
        public const string COMPANY = "WareFlow";

        /// <summary>The product folder 2.0.0 to 2.2.0 used (GameVersion.ProductName then). Changing it strands every career.</summary>
        public const string PRODUCT = "WareFlow";

        /// <summary>The folder in it that holds the slots, settings, profile and window state.</summary>
        public const string SAVES = "saves";

        static readonly char[] SEPARATORS = { '/', '\\' };

        /// <summary>
        /// The data folder for Unity's persistentDataPath and the company and product names Unity made it from
        /// (Application.companyName and productName): the same root with WareFlow and WareFlow after it, in the path's own
        /// separator (Unity's are forward slashes, even on Windows). persistentDataPath itself, the very string, when its
        /// last two folders already are WareFlow and WareFlow, when it is null or empty (the engine does not know it yet)
        /// and when it has no root above those two folders.
        /// </summary>
        public static string Pinned(string persistentDataPath, string company, string product)
        {
            if (string.IsNullOrEmpty(persistentDataPath)) return persistentDataPath;
            string path = persistentDataPath.TrimEnd(SEPARATORS);
            // where the root ends: before "<company>/<product>" by the names when the path ends with them (a name may hold
            // a separator), otherwise before its last two folders (Unity may have changed a character of a name)
            int cut = EndOfRoot(path, company, product);
            if (cut < 0) cut = EndOfRootByFolders(path);
            if (cut <= 0) return persistentDataPath;
            if (Normal(path.Substring(cut + 1)) == COMPANY + "/" + PRODUCT) return persistentDataPath;
            char sep = path[cut];
            return path.Substring(0, cut) + sep + COMPANY + sep + PRODUCT;
        }

        /// <summary>The index of the separator before "&lt;company&gt;/&lt;product&gt;" when the path ends with them (either separator, any case), else -1.</summary>
        static int EndOfRoot(string path, string company, string product)
        {
            if (string.IsNullOrEmpty(company) || string.IsNullOrEmpty(product)) return -1;
            string names = "/" + Normal(company).Trim('/') + "/" + Normal(product).Trim('/');
            return Normal(path).EndsWith(names, StringComparison.OrdinalIgnoreCase) ? path.Length - names.Length : -1;
        }

        /// <summary>The index of the separator before the path's last two folders, else -1.</summary>
        static int EndOfRootByFolders(string path)
        {
            int last = path.LastIndexOfAny(SEPARATORS);
            return last > 0 ? path.LastIndexOfAny(SEPARATORS, last - 1) : -1;
        }

        static string Normal(string s) => s.Replace('\\', '/');
    }
}
