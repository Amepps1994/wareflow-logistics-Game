using UnityEngine.UIElements;

namespace WareFlow.Game
{
    /// <summary>
    /// Settings → Display's window line, the original desktop app's (SettingsMenu.tsx, shown in the desktop app only):
    /// Fullscreen, which F11 and Alt+Enter also switch (WindowState). Laid out as the other lines of the Settings card.
    /// </summary>
    public sealed partial class Hud
    {
        void BuildWindowSettings(VisualElement c)
        {
            var row = Ui.Row(10);
            row.style.alignItems = Align.Center;
            row.style.marginTop = 6;
            var text = new VisualElement();
            Ui.Grow(text);
            text.Add(Ui.T("Fullscreen", 13, Ink, false, false));
            text.Add(Ui.T("F11 or Alt+Enter also switch it.", 11, Muted));
            row.Add(text);
            bool shown = WindowState.Fullscreen;
            row.Add(Ui.Segmented(shown, new[] { (true, "On"), (false, "Off") }, on =>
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
