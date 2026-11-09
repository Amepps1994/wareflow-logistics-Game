using System.Collections.Generic;

namespace WareFlow.Game
{
    /// <summary>
    /// The HUD hidden for a screenshot (the hide key, X unless Settings → Controls moves it), with no Unity in it so the
    /// tests run it: it hides only while nothing needs it, says for a few seconds how to bring it back, and shows again
    /// once something does; and which shortcuts bring it back before they act. What needs the HUD, and the drawing, are
    /// HudKeys'.
    /// </summary>
    public sealed class HudHide
    {
        /// <summary>How long (real seconds) the note naming the key that brings the HUD back stays up once it hides.</summary>
        public const float NOTE_SECONDS = 3f;

        /// <summary>The HUD is hidden now.</summary>
        public bool Hidden { get; private set; }

        /// <summary>When (real seconds) the note goes; none while it is not up.</summary>
        float noteUntil = float.NegativeInfinity;

        /// <summary>Pause while reading held the game as the HUD hid, and has not let it go since: that hold is no reason to come back.</summary>
        bool holdKnown;

        /// <summary>
        /// Hide the HUD at `now` (real seconds), its note up for `noteSeconds` (none at 0 or less); refused, and nothing
        /// changed, while something needs the HUD (`needed`: the title screen, a dialog, the orders menu, a field or a key
        /// binding taking the keys). `held` is whether Pause while reading holds the game now (the Goals page open, say).
        /// Hiding when hidden already starts the note again. False when refused.
        /// </summary>
        public bool Hide(float now, bool needed, float noteSeconds = NOTE_SECONDS, bool held = false)
        {
            if (needed) return false;
            Hidden = true;
            holdKnown = held;
            noteUntil = noteSeconds > 0 ? now + noteSeconds : float.NegativeInfinity;
            return true;
        }

        /// <summary>Show the HUD again, its note gone; true when it was hidden.</summary>
        public bool Show()
        {
            bool was = Hidden;
            Hidden = false;
            holdKnown = false;
            noteUntil = float.NegativeInfinity;
            return was;
        }

        /// <summary>The note is up at `now`: the HUD hidden and the note's time not over.</summary>
        public bool NoteShown(float now) => Hidden && now < noteUntil;

        /// <summary>
        /// Every frame while hidden: whether the HUD must come back now. `needed` is what Hide refuses for, and a decision
        /// just come up on the site on screen; `held` whether Pause while reading holds the game. A hold that begins once
        /// the HUD is hidden (the day report's card at midnight) brings it back, as the game would stop with nothing on
        /// screen to say why; one already on as it hid does not, until it is let go (Space) and another begins. False
        /// while shown.
        /// </summary>
        public bool MustShow(bool needed, bool held)
        {
            if (!Hidden) return false;
            if (needed) return true;
            if (!held)
            {
                holdKnown = false;
                return false;
            }
            return !holdKnown;
        }

        /// <summary>
        /// The shortcuts, by the character HudKeys.Shortcut's switch knows them by (after Keybinds.Resolve), that bring the
        /// HUD back before they act, as each opens or changes something on it: the next issue (N), the pages and the cards
        /// (G, B, M, J, K, T, U, P, Y, V), the labels (L), search (/), the help (H, ?) and the debug panel (`). The camera's
        /// keys (F, R, O, I, C, + and −, [ and ]) work on with the HUD hidden, so a picture can be framed; any other key
        /// leaves it as it is.
        /// </summary>
        static readonly HashSet<string> BRINGS_BACK = new HashSet<string> { "n", "g", "b", "m", "j", "k", "t", "u", "p", "y", "v", "l", "/", "h", "?", "`" };

        /// <summary>Whether the shortcut `key` (its default character) brings the hidden HUD back before it acts.</summary>
        public static bool BringsBack(string key) => key != null && BRINGS_BACK.Contains(key);
    }
}
