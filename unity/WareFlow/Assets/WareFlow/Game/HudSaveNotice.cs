using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;

namespace WareFlow.Game
{
    /// <summary>
    /// The notice that the career is not being saved: when a save to its slot fails (a full disk, a file another program
    /// holds, a folder that cannot be written), a card in the left column over the other notices, in their look with the
    /// critical icon, says so and why, and stays until a save works again; Try again saves at once. The title screen
    /// says the same under its slots (HudTitle).
    /// </summary>
    public sealed partial class Hud
    {
        VisualElement saveNotice;
        Label saveNoticeText;
        /// <summary>The failure the card shows (null while hidden) and the slot it names.</summary>
        string saveNoticeFor;
        int saveNoticeSlot;

        /// <summary>A failed save in words: the slot, why (the system's own words), and that the career is not being saved.</summary>
        string SaveFailedText()
        {
            string why = (runner.SaveError ?? "").Trim();
            if (why.Length > 0 && !why.EndsWith('.')) why += ".";
            return $"Slot {runner.Slot} could not be written: {why} The career is not being saved; the slot keeps its last save.";
        }

        /// <summary>The card, built once with the overlays (one call from BuildOverlays), just above the passing notices.</summary>
        void BuildSaveNotice(VisualElement root)
        {
            var stack = leftStack ?? root;
            // Toasts.module.css .toast: white, the hairline, the large radius, 8 px under it; no timer and no dismiss
            saveNotice = new VisualElement { name = "Saving failed" };
            saveNotice.style.backgroundColor = Theme.Paper;
            Theme.Border(saveNotice, Theme.Hairline);
            Ui.Round(saveNotice, Theme.RadiusLg);
            saveNotice.style.marginBottom = 8;
            saveNotice.style.overflow = Overflow.Hidden;
            var row = Ui.Row(10, false);
            row.style.paddingTop = 11;
            row.style.paddingBottom = 12;
            row.style.paddingLeft = 12;
            row.style.paddingRight = 10;
            var text = new VisualElement();
            text.style.paddingTop = 1;
            text.Add(StyleOv.T("Saving failed", Theme.FsBody, Theme.Ink900, 700));
            saveNoticeText = StyleOv.T("", Theme.FsMeta, Theme.Ink500);
            saveNoticeText.style.marginTop = 2;
            text.Add(saveNoticeText);
            var again = OvLink("Try again", () => runner.Save(), $"Save now (the game also tries every {Js.S(SAVE.autosaveSeconds)} seconds)");
            again.style.marginBottom = -4;
            text.Add(again);
            Ui.Kids(row, StyleOv.ToastIcon(NotificationSeverity.critical), Ui.Grow(text));
            saveNotice.Add(row);
            saveNotice.style.display = DisplayStyle.None;
            int at = toasts != null && toasts.parent == stack ? stack.IndexOf(toasts) : stack.childCount;
            stack.Insert(at, saveNotice);
        }

        /// <summary>
        /// F5: the career saved to its slot now, and a passing note that says so with the slot and the game clock. A practice
        /// run, a career that is over and a game with no slot are not saved, and the note says why. A save that fails is said
        /// by the Saving failed card above, which stays until a save works.
        /// </summary>
        void QuickSave()
        {
            var net = runner.Net;
            if (net == null || runner.InTitle) return;
            if (runner.Practice)
            {
                Toast("Not saved", "A practice run is not saved. Back to my career is in the account menu.", NotificationSeverity.info);
                return;
            }
            if (net.GameOver)
            {
                Toast("Not saved", "This career is over, so it is not saved again.", NotificationSeverity.info);
                return;
            }
            if (!runner.CanSave)
            {
                Toast("Not saved", "This game is not in a save slot.", NotificationSeverity.info);
                return;
            }
            if (!runner.Save()) return;
            var s = net.Active.state;
            Toast("Saved", $"Slot {runner.Slot}, day {s.day} at {Format.ClockString(s.time)}. The game also saves by itself every {Js.S(SAVE.autosaveSeconds)} seconds.", NotificationSeverity.success);
        }

        /// <summary>Every frame (from UpdateOverlays): the card while the career on screen cannot be saved, gone once a save works.</summary>
        void UpdateSaveNotice()
        {
            if (saveNotice == null) return;
            string error = runner.CanSave ? runner.SaveError : null;
            if (error == saveNoticeFor && runner.Slot == saveNoticeSlot) return;
            saveNoticeFor = error;
            saveNoticeSlot = runner.Slot;
            saveNotice.style.display = error != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (error != null) saveNoticeText.text = $"{SaveFailedText()} The game tries again every {Js.S(SAVE.autosaveSeconds)} seconds.";
        }
    }
}
