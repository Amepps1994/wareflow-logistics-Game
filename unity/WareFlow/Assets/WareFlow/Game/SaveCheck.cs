using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using WareFlow.Sim;

namespace WareFlow.Game
{
    /// <summary>
    /// A save-and-reload check of a built player (the Steam-ready build, item 6): with `-wareflowSaveCheck
    /// -wareflowSaveDir <new folder>` on its command line the game opens a new career's parcel hub from a fixed seed in
    /// slot 1 of that folder, without the title screen and paused, and takes it to each point SaveCompare.POINTS names
    /// (09:00 with one site, Riverside opened, the afternoon rush, Riverside on screen, just past the first midnight). At
    /// each it saves the career through its slot as the game does (GameRunner.Save), reads it back and puts what was read
    /// on screen as Continue does after a restart (GameRunner.ReloadSlot), saves and reads that again, and after a few
    /// paused frames with the HUD and the world on the loaded career saves it once more. SaveCompare holds the texts to
    /// each other: the first reload may only drop references to things no longer on the site (what loading tidies), and
    /// every later save must be the same text but for its savedAt. It quits with 0 when every point matched and nothing
    /// logged an error or an exception, 1 otherwise; a difference is logged with the first paths that differ and both
    /// saves are kept beside the slot (save-check-N-*.json). It refuses, writing nothing, without a folder of its own,
    /// with a folder that already holds save slots, and beside -wareflowSmoke or -wareflowShot; and it always quits (a
    /// give-up timer). GameRunner adds it first thing in its Awake, as it adds BenchRun and LeakCheck.
    /// </summary>
    public sealed class SaveCheck : MonoBehaviour
    {
        public static bool Requested => BenchRun.Has("-wareflowSaveCheck");

        /// <summary>After each step, the frames and real seconds before the next: the game's own Update drains the effects, and the HUD and the world draw what is on screen.</summary>
        const int SETTLE_FRAMES = 3;
        const double SETTLE_SECONDS = 0.25;
        /// <summary>However the run goes, it quits this long after it started (the last point runs nine hours of two sites on in one frame).</summary>
        const double GIVE_UP_AFTER = 900;

        GameRunner runner;
        /// <summary>Why the check will not run (decided in Awake, told in Start), or null.</summary>
        string refused;
        int framesSeen;
        /// <summary>The point under way (SaveCompare.POINTS) and its stage: 0 reach it, 1 the round trip, 2 the save after paused frames.</summary>
        int point, stage;
        int waitFrame;
        double waitUntil, giveUpAt;
        bool quitting;
        /// <summary>The round trip's last save, held to the one after the paused frames.</summary>
        string lastText;
        int pointsChecked, differences;

        void Awake()
        {
            runner = GetComponent<GameRunner>();
            if (runner == null) return;
            // nothing is written until the folder is known to be the check's own
            runner.noSave = true;
            // a new career's parcel hub from the fixed seed, straight in and paused, in slot 1 of the check's folder
            runner.loadSaved = false;
            runner.showTitle = false;
            runner.unit = true;
            runner.seed = SaveCompare.SEED;
            runner.speed = 0;
            refused = Refusal();
            runner.noSave = refused != null;
        }

        /// <summary>Why the check cannot run here, or null: it wants a saves folder of its own with no save slots in it, and the smoke check never saves.</summary>
        static string Refusal()
        {
            if (!GameRunner.SaveDirOverridden)
                return "WareFlow save check: give it a new saves folder of its own (-wareflowSaveCheck -wareflowSaveDir <folder>): it saves and loads slot 1 there.";
            if (BenchRun.Has("-wareflowSmoke") || SmokeShot.ShotArg() != null)
                return "WareFlow save check: run it on its own, without -wareflowSmoke or -wareflowShot (the smoke check never saves).";
            try
            {
                string dir = GameRunner.SaveDir;
                if (Directory.Exists(dir) && Directory.GetFiles(dir, "slot*").Length > 0)
                    return $"WareFlow save check: {dir} already holds save slots; give it a new folder (it never writes over a career).";
            }
            catch (Exception e)
            {
                return $"WareFlow save check: the saves folder could not be looked at ({e.Message}).";
            }
            return null;
        }

        void Start()
        {
            giveUpAt = Time.realtimeSinceStartupAsDouble + GIVE_UP_AFTER;
            if (runner == null)
            {
                Debug.LogError("WareFlow save check: there is no game runner to check.");
                Finish(false);
                return;
            }
            if (refused != null)
            {
                Debug.LogError(refused);
                Finish(false);
                return;
            }
            if (!runner.CanSave || runner.Slot != 1)
            {
                Debug.LogError($"WareFlow save check: the game is not saving to slot 1 of {GameRunner.SaveDir} (slot {runner.Slot}), so nothing can be checked.");
                Finish(false);
                return;
            }
            Debug.Log($"WareFlow save check: a new career's parcel hub, seed {SaveCompare.SEED}, saved and read back through {GameRunner.SlotPath(1)} at {SaveCompare.POINTS.Length} points.");
        }

        void Update()
        {
            if (quitting) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now > giveUpAt)
            {
                Debug.LogError($"WareFlow save check: not finished after {GIVE_UP_AFTER} s; quitting.");
                Finish(false);
                return;
            }
            try
            {
                // paused throughout: nothing moves between two saves but what the check does
                runner.SetSpeed(0);
                // the game's first frames are drawn first
                if (framesSeen < 3)
                {
                    framesSeen++;
                    return;
                }
                if (Time.frameCount < waitFrame || now < waitUntil) return;
                if (point >= SaveCompare.POINTS.Length)
                {
                    Finish(true);
                    return;
                }
                var p = SaveCompare.POINTS[point];
                if (stage == 0) Reach(p);
                else if (stage == 1) RoundTrip(p);
                else Settled(p);
                if (++stage > 2)
                {
                    stage = 0;
                    point++;
                }
                // from the end of the step, which may have run hours of the clock on
                waitFrame = Time.frameCount + SETTLE_FRAMES;
                waitUntil = Time.realtimeSinceStartupAsDouble + SETTLE_SECONDS;
            }
            catch (Exception e)
            {
                Debug.LogError($"WareFlow save check: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                Finish(false);
            }
        }

        void Reach(SaveCheckPoint p)
        {
            string why = SaveCompare.Reach(p, runner.Net, runner.Commands, runner.FastForward, runner.SwitchSite);
            if (why != null) throw new InvalidOperationException($"{p.name}: {why}");
        }

        void RoundTrip(SaveCheckPoint p)
        {
            var net = runner.Net;
            var s = net.Active.state;
            int sites = net.States.Count;
            string where = $"{p.name} ({s.siteId} on screen, day {s.day} {Format.ClockString(s.time)}, {sites} site{(sites == 1 ? "" : "s")})";
            var r = SaveCompare.RoundTrip(SaveText, Reload);
            pointsChecked++;
            Judge(where, "the first reload", r.reload, r.first, r.reloaded, "saved", "reloaded");
            Judge(where, "the second reload", r.secondReload, r.reloaded, r.again, "reloaded", "reloaded-again");
            lastText = r.again;
            if (r.Ok)
                Debug.Log($"WareFlow save check: {where}: saved, read back and saved twice, the same career ({r.again.Length / 1024.0:0} KB){(r.dropped > 0 ? $"; the first reload dropped {r.dropped} reference{(r.dropped == 1 ? "" : "s")} to things no longer on site, as loading does" : "")}.");
        }

        /// <summary>A few paused frames later, with the HUD and the world on the loaded career: saved again, it must be the same.</summary>
        void Settled(SaveCheckPoint p)
        {
            string d = SaveText();
            Judge(p.name, $"{SETTLE_FRAMES} paused frames on the loaded career", SaveCompare.Differences(lastText, d), lastText, d, "reloaded-again", "after-frames");
        }

        /// <summary>The career on screen saved to its slot as the game saves it, and the file's text.</summary>
        string SaveText()
        {
            if (!runner.Save()) throw new InvalidOperationException($"slot {runner.Slot} could not be saved ({runner.SaveError})");
            return File.ReadAllText(GameRunner.SlotPath(runner.Slot));
        }

        /// <summary>The slot read back and put on screen as Continue does after a restart, still paused.</summary>
        void Reload()
        {
            if (!runner.ReloadSlot()) throw new InvalidOperationException($"slot {runner.Slot} could not be read back ({GameRunner.SlotPath(runner.Slot)})");
            runner.SetSpeed(0);
        }

        void Judge(string where, string what, List<string> diffs, string before, string after, string beforeName, string afterName)
        {
            if (diffs.Count == 0) return;
            differences++;
            string more = diffs.Count >= SaveCompare.MAX_DIFFERENCES ? " or more" : "";
            Debug.LogError($"WareFlow save check: {where}: {what} changed the career in {diffs.Count}{more} place{(diffs.Count == 1 ? "" : "s")}:\n  {string.Join("\n  ", diffs)}\nThe two saves are kept as {Keep(before, beforeName)} and {Keep(after, afterName)}.");
        }

        /// <summary>A save's text kept beside the slot for a look at what differed; where, or why not.</summary>
        string Keep(string text, string name)
        {
            string path = Path.Combine(GameRunner.SaveDir, $"save-check-{point + 1}-{name}.json");
            try
            {
                File.WriteAllText(path, text ?? "");
                return path;
            }
            catch (Exception e)
            {
                return $"(not kept: {e.Message})";
            }
        }

        void Finish(bool completed)
        {
            if (quitting) return;
            quitting = true;
            int logged = BenchRun.ErrorsLogged;
            int code = completed && differences == 0 && logged == 0 ? 0 : 1;
            string verdict = !completed ? "not finished" : differences == 0 ? "every save loaded back as it was saved" : $"{differences} comparison{(differences == 1 ? "" : "s")} found the career changed";
            Debug.Log($"WareFlow save check: {pointsChecked} of {SaveCompare.POINTS.Length} points checked, {verdict}; {logged} error{(logged == 1 ? "" : "s")} logged; exit code {code} ({GameRunner.SaveDir}).");
            Application.Quit(code);
        }
    }
}
