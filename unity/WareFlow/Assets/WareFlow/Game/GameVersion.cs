namespace WareFlow.Game
{
    /// <summary>
    /// The game's identity, one place for all of it: the product and company names the original desktop app had
    /// (package.json's productName and author, which electron-builder put on the installer and in Settings → Apps), the
    /// version of the Unity game (it starts at 2.0.0, after the original's 1.x), the window's title and the app id the
    /// original registered with Windows. Editor/BuildTools writes the names and the version into Player Settings before
    /// every build, so Application.version is this version in a player; the update check compares releases with it; and
    /// unity/Installer/build-installer.ps1 reads the version from this file for the installer's name and version.
    /// </summary>
    public static class GameVersion
    {
        /// <summary>This copy's version (semantic: major.minor.patch, an optional -pre-release after it).</summary>
        public const string Version = "2.11.0";

        /// <summary>The product name: the shortcuts and the installer, and Player Settings' product (Unity's Player.log folder). The saves folder does not follow it: Game/DataFolder pins it to WareFlow\WareFlow.</summary>
        public const string ProductName = "WareFlow";

        /// <summary>
        /// The company (the original's package.json author), written into Player Settings by Editor/BuildTools. The saves
        /// folder no longer follows it (Game/DataFolder pins it to LocalLow\WareFlow\WareFlow), so a publisher's name here
        /// later moves no careers; Unity's own Player.log does move with it.
        /// </summary>
        public const string Company = "WareFlow";

        /// <summary>The window's title, as the original's (desktop/main.mjs).</summary>
        public const string WindowTitle = "WareFlow: Logistics Command";

        /// <summary>The original's Windows app id (electron-builder's appId); the installer's registry entries derive from it.</summary>
        public const string AppId = "io.github.amepps1994.wareflow";
    }
}
