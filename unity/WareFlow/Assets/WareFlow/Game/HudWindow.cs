using UnityEngine.UIElements;

namespace WareFlow.Game
{
    /// <summary>
    /// Settings → Display's window line, the original desktop app's (SettingsMenu.tsx, shown in the desktop app only):
    /// Fullscreen, which F11 and Alt+Enter also switch (WindowState). Laid out as the other lines of the Settings card,
    /// with the original's on/off switch.
    /// </summary>
    public sealed partial class Hud
    {
        void BuildWindowSettings(VisualElement c)
        {
            bool shown = WindowState.Fullscreen;
            var row = StyleTs.Field("Fullscreen", "F11 or Alt+Enter also switch it.", StyleTs.Toggle(shown, on =>
            {
                WindowState.SetFullscreen(on);
                titleDirty = true;
            }));
            // switched with F11 or Alt+Enter while Settings is open: the line follows
            row.schedule.Execute(() =>
            {
                if (WindowState.Fullscreen != shown) titleDirty = true;
            }).Every(250);
            c.Add(row);
        }
    }
}
