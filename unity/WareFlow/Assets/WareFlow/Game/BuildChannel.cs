using System;

namespace WareFlow.Game
{
    /// <summary>
    /// Which copy of the game this is. The GitHub copy (Editor/BuildTools.Windows, packed by unity/Installer) checks the
    /// wareflow-releases repo for a newer release once per launch and has Settings → Game → Check for updates; the Steam
    /// copy (BuildTools.Steam, into unity/Build/WareFlow-Steam) is kept up to date by Steam, so it never asks GitHub and
    /// Settings has no such line (UpdateCheck.Offered). The Steam copy is told apart at compile time: BuildTools.Steam
    /// hands the scripting define <see cref="STEAM_DEFINE"/> to that one build (BuildPlayerOptions.extraScriptingDefines)
    /// and writes nothing into Player Settings, so the editor, the tests and the GitHub build compile without it, as
    /// before. In the editor, <c>-wareflowAsSteam</c> on Unity's command line plays the Steam copy (HudShot's pictures of
    /// it); a player never reads that switch. No Unity in here, so the tests run it.
    /// </summary>
    public static class BuildChannel
    {
        /// <summary>The Steam build's scripting define (BuildTools.Steam); keep it equal to the #if below.</summary>
        public const string STEAM_DEFINE = "WAREFLOW_STEAM";

        /// <summary>The editor's switch to play the Steam copy (HudShot); a player never reads it.</summary>
        public const string EDITOR_AS_STEAM_ARG = "-wareflowAsSteam";

        /// <summary>This copy is the Steam build (or, in the editor, plays it with -wareflowAsSteam).</summary>
        public static bool Steam
        {
            get
            {
                // a property, not a constant, so the callers' branches compile without unreachable-code warnings
#if WAREFLOW_STEAM
                return true;
#elif UNITY_EDITOR
                if (editorAsSteam == null) editorAsSteam = Array.IndexOf(Environment.GetCommandLineArgs(), EDITOR_AS_STEAM_ARG) >= 0;
                return editorAsSteam.Value;
#else
                return false;
#endif
            }
        }

#if !WAREFLOW_STEAM && UNITY_EDITOR
        static bool? editorAsSteam;
#endif

        /// <summary>The copy's name in logs and reports: "steam" or "github".</summary>
        public static string Name => Steam ? "steam" : "github";

        /// <summary>Whether the GitHub update check runs at launch: never in the Steam copy, otherwise as the player's Check for updates setting says.</summary>
        public static bool UpdateCheckRuns(bool steam, bool setting) => !steam && setting;
    }
}
