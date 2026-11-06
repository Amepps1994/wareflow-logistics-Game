using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;

namespace WareFlow.Game
{
    /// <summary>
    /// The HUD's own states for the batch pictures (Editor/HudShot): the account menu, Settings over the game, the search
    /// box with a query, the debug panel, the controls help, a player profile, a shortcut moved in Settings → Controls and
    /// an upgrade bought as the Upgrades tab buys it. A profile and a moved shortcut are only written when the run was
    /// given its own save folder (-wareflowSaveDir), so a picture never touches the player's.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>One picture step the HUD itself understands ("account:menu", "search:TRK", "rebind:focus:k", "buy:extraDock"); false when it is not one.</summary>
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
                case "rebind":
                    ShotRebind(arg);
                    return true;
                case "buy":
                    ShotBuy(arg);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Settings → Controls with a shortcut's row waiting for its new key, as a click on the row's key leaves it, and the
        /// key then pressed handed to what the key handler hands it to (BindPress): "rebind:focus:k", "rebind:focus" (left
        /// waiting), "rebind:focus:Escape" (given up). Settings opens over the game (or on the title screen), scrolled to
        /// the Controls rows. The bindings are kept in the settings file, so only with -wareflowSaveDir.
        /// </summary>
        void ShotRebind(string arg)
        {
            if (!GameRunner.SaveDirOverridden)
            {
                Debug.LogWarning("WareFlow HUD shot: a key is only rebound with -wareflowSaveDir, to keep the player's own settings.");
                return;
            }
            var p = arg.Split(new[] { ':' }, 2);
            if (Keybinds.DefOf(p[0]) == null)
            {
                Debug.LogWarning($"WareFlow HUD shot: no shortcut called {p[0]} (Keybinds.SHORTCUTS: focus, nextIssue, goals, ...).");
                return;
            }
            if (runner.InTitle) settingsOpen = true;
            else if (!settingsOverGame) OpenSettingsOverGame();
            bindNote = null;
            bindListening = p[0];
            titleDirty = true;
            if (p.Length > 1 && p[1] != "")
            {
                // Escape gives up, as BindKeys has it; any other key is the new one (or refused, with the note saying why)
                if (p[1] == "Escape") bindListening = null;
                else BindPress(p[1]);
            }
            Debug.Log($"WareFlow HUD shot: rebind:{arg} -> {p[0]} on {Keybinds.Cap(p[0])}{(bindListening != null ? ", waiting for a key" : "")}{(bindNote != null ? $" ({bindNote})" : "")}");
            ShotScrollTo("CONTROLS");
        }

        /// <summary>
        /// The Settings dialog scrolled so a group's heading (as GroupHead prints it) is at its top: tried every tenth of a
        /// second for two seconds, as the card is drawn again and laid out after the step.
        /// </summary>
        void ShotScrollTo(string head)
        {
            TsScroll?.schedule.Execute(() =>
            {
                var h = titleCard?.Query<Label>().Where(l => l.text == head).First();
                if (h == null) return;
                float y = h.ChangeCoordinatesTo(TsScroll.contentContainer, Vector2.zero).y;
                if (!float.IsNaN(y)) TsScroll.scrollOffset = new Vector2(0, Mathf.Max(0, y - 8));
            }).Every(100).ForDuration(2000);
        }

        /// <summary>
        /// An upgrade bought as the Upgrades tab's Buy buys it ("buy:extraDock"): its message, and the note of what the
        /// forecast expected it to ease that the day report after the next one reads ("Since your upgrade"). The
        /// upgrade:Id step buys through the command alone, without the note.
        /// </summary>
        void ShotBuy(string arg)
        {
            if (!System.Enum.TryParse<UpgradeId>(arg, out var id) || !Upgrades.UPGRADE_BY_ID.TryGetValue(id, out var def))
            {
                Debug.LogWarning($"WareFlow HUD shot: no upgrade called {arg}.");
                return;
            }
            var s = runner.Net.Active.state;
            int level = s.upgrades.Get(id);
            int notes = runner.Decisions.All.Count;
            BuyUpgrade(s, def);
            Debug.Log($"WareFlow HUD shot: buy:{arg} -> level {level} to {s.upgrades.Get(id)}{(runner.Decisions.All.Count > notes ? $", noted on day {s.day} for the day {s.day + 1} report" : ", no note (nothing in the forecast moves)")}");
        }
    }
}
