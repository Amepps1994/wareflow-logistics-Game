using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// The HUD's own states for the batch pictures (Editor/HudShot): the account menu, Settings over the game, the search
    /// box with a query, the debug panel, the controls help and a player profile. A profile is only written when the run
    /// was given its own save folder (-wareflowSaveDir), so a picture never touches the player's.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>One picture step the HUD itself understands ("account:menu", "search:TRK"); false when it is not one.</summary>
        public bool ShotStep(string what, string arg)
        {
            switch (what)
            {
                case "account":
                    if (arg == "off") CloseAccount();
                    else OpenAccount(arg == "editor" ? AccountView.editor : AccountView.menu);
                    return true;
                case "settings":
                    if (arg == "off") CloseSettingsOverGame();
                    else OpenSettingsOverGame();
                    return true;
                case "search":
                    if (arg == "off")
                    {
                        SearchClear();
                        return true;
                    }
                    FocusSearch();
                    searchField?.SetValueWithoutNotify(arg);
                    searchQ = arg;
                    searchActive = 0;
                    SearchRefresh(true);
                    return true;
                case "debug":
                    // (turning the developer tools on opens the panel by itself)
                    if (!DevToolsOn && arg == "on") GameSettings.Set("devTools", true);
                    if ((arg == "on") != debugOpen) ToggleDebug();
                    return true;
                case "help":
                    if ((arg == "on") != HelpOpen) ToggleHelp();
                    return true;
                case "profile":
                    if (!GameRunner.SaveDirOverridden)
                    {
                        Debug.LogWarning("WareFlow HUD shot: a profile is only made with -wareflowSaveDir, to keep the player's own.");
                        return true;
                    }
                    if (arg == "skip") ProfileStore.Skip();
                    else
                    {
                        var p = arg.Split('|');
                        ProfileStore.Save(p[0], p.Length > 1 ? p[1] : null, p.Length > 2 ? p[2] : null);
                    }
                    return true;
                default:
                    return false;
            }
        }
    }
}
