using WareFlow.Game;
using Xunit;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The HUD hidden for a screenshot (Game/HudHide.cs, with no Unity in it): it hides only while nothing needs it, its
    /// note stays up for its three seconds, it shows again when something needs it or the game is held for a page that
    /// opened while it was hidden, and only the shortcuts that open something of the HUD bring it back (the camera's keys
    /// work on with it hidden).
    /// </summary>
    public class HudHideTests
    {
        [Fact(DisplayName = "the HUD hides with its note up for three seconds, and shows again with no note")]
        public void HidesWithANote()
        {
            var h = new HudHide();
            Assert.False(h.Hidden);
            Assert.False(h.NoteShown(0));
            Assert.True(h.Hide(10, false));
            Assert.True(h.Hidden);
            Assert.True(h.NoteShown(10));
            Assert.True(h.NoteShown(10 + HudHide.NOTE_SECONDS - 0.01f));
            Assert.False(h.NoteShown(10 + HudHide.NOTE_SECONDS));
            Assert.True(h.Hidden);
            Assert.True(h.Show());
            Assert.False(h.Hidden);
            Assert.False(h.NoteShown(10));
            Assert.False(h.Show());
        }

        [Fact(DisplayName = "nothing hides while something needs the HUD (the title screen, a dialog, the orders menu, a field)")]
        public void RefusedWhileNeeded()
        {
            var h = new HudHide();
            Assert.False(h.Hide(0, true));
            Assert.False(h.Hidden);
            Assert.False(h.NoteShown(0));
            Assert.False(h.Show());
        }

        [Fact(DisplayName = "hidden without a note for a picture of the world alone, or with the note held longer for a picture of it")]
        public void QuietAndLongNotes()
        {
            var h = new HudHide();
            Assert.True(h.Hide(5, false, 0));
            Assert.True(h.Hidden);
            Assert.False(h.NoteShown(5));
            h.Show();
            Assert.True(h.Hide(5, false, 60));
            Assert.True(h.NoteShown(64));
            Assert.False(h.NoteShown(65));
        }

        [Fact(DisplayName = "hiding again starts the note's time again, and hiding quietly over a note takes it away")]
        public void HidingAgain()
        {
            var h = new HudHide();
            h.Hide(0, false);
            h.Show();
            Assert.True(h.Hide(100, false));
            Assert.True(h.NoteShown(101));
            Assert.True(h.Hide(101, false, 0));
            Assert.True(h.Hidden);
            Assert.False(h.NoteShown(101));
        }

        [Fact(DisplayName = "the hidden HUD comes back for what needs it and for a game held for a page opened since, not for a hold it hid over")]
        public void WhatBringsItBack()
        {
            var h = new HudHide();
            // shown: nothing to bring back
            Assert.False(h.MustShow(true, true));
            // hidden with nothing held: it stays until something needs it (a decision, a dialog, the orders menu)
            h.Hide(0, false);
            Assert.False(h.MustShow(false, false));
            Assert.True(h.MustShow(true, false));
            // Pause while reading holding the game for a page that opened while hidden (the day report at midnight)
            Assert.True(h.MustShow(false, true));
            h.Show();
            // hidden over a hold already on (the Goals page open): it stays hidden while that hold lasts
            h.Hide(0, false, HudHide.NOTE_SECONDS, true);
            Assert.False(h.MustShow(false, true));
            Assert.False(h.MustShow(false, true));
            // let go (Space), then held again for another page: back
            Assert.False(h.MustShow(false, false));
            Assert.True(h.MustShow(false, true));
            // shown again, the hold it knew is forgotten
            h.Show();
            h.Hide(0, false);
            Assert.True(h.MustShow(false, true));
        }

        [Fact(DisplayName = "the keys that open something of the HUD bring it back; the camera's keys and any other key leave it hidden")]
        public void WhichKeysBringItBack()
        {
            foreach (var k in new[] { "n", "g", "b", "m", "j", "k", "t", "u", "p", "y", "v", "l", "/", "h", "?", "`" })
                Assert.True(HudHide.BringsBack(k), k);
            foreach (var k in new[] { "f", "r", "o", "i", "c", "+", "=", "-", "_", "[", "]", "x", "z", "5", "", null })
                Assert.False(HudHide.BringsBack(k), k ?? "null");
        }
    }
}
