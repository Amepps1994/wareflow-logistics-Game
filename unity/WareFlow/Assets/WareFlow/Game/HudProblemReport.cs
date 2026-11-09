using System;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;

namespace WareFlow.Game
{
    /// <summary>
    /// Settings → Advanced's problem report: Save a report (Windows' Save As for a .zip, then ProblemReporter.Save), the
    /// switch that puts the career's save in it (off each time Settings opens, never kept in the settings), and what the
    /// last report said under its line. The title screen's notice after a run that did not close (HudTitle) saves one the
    /// same way, without the save. Also the problem report's states for the HUD's pictures.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>The career's save goes into the report: the player's choice for this visit to Settings only.</summary>
        bool problemWithSave;
        /// <summary>What the last report from Settings said (where it went, or why it was not saved), under its line until Settings opens again.</summary>
        string problemSaid;

        /// <summary>Settings opens: the switch off and nothing said.</summary>
        void ProblemReportReset()
        {
            problemWithSave = false;
            problemSaid = null;
        }

        /// <summary>The slot whose save can go in: the career on screen's (not a practice run) with its file on the disk; else 0.</summary>
        int ReportSlot()
        {
            int slot = runner.Slot;
            return slot > 0 && !runner.Practice && File.Exists(GameRunner.SlotPath(slot)) ? slot : 0;
        }

        /// <summary>The two lines at the end of Settings → Advanced.</summary>
        void BuildProblemReportSettings(Action<string, string, VisualElement> line)
        {
            int slot = ReportSlot();
            line("Problem report", problemSaid ?? "Zips the game's logs, its version and build, this computer's system and graphics card and your settings into a file you choose, to attach to a message about the problem. The game sends nothing itself.",
                StyleTb.Btn("Save a report", () => SaveProblemReport(problemWithSave && ReportSlot() > 0, false), StyleTb.Variant.secondary));
            string hint = slot > 0
                ? $"Puts the career in slot {slot} in the report too, so the problem can be seen in the game. Off unless you turn it on."
                : runner.Practice
                    ? "A practice run is not saved, so there is no saved game to put in."
                    : runner.Slot > 0
                        ? $"Slot {runner.Slot} has no save file yet, so there is no saved game to put in."
                        : "No career is open: Continue or Load one first to put its save in.";
            line("Saved game in the report", hint, StyleTs.Toggle(problemWithSave && slot > 0, v => problemWithSave = v, slot > 0));
        }

        /// <summary>Save a report (Settings, or the title screen's notice): the file picked in Save As, then the zip.</summary>
        void SaveProblemReport(bool withSave, bool fromNotice)
        {
            string to = WinFileDialog.SaveZip("Save a problem report", ProblemReport.SuggestedName(DateTime.Now));
            if (string.IsNullOrEmpty(to)) return;
            ProblemReportDone(to, ProblemReporter.Save(runner, withSave, to), fromNotice);
        }

        /// <summary>What a report said: under its Settings line, or on the title screen. A report saved either way closes the title screen's notice.</summary>
        void ProblemReportDone(string to, string why, bool fromNotice)
        {
            string said = why == null
                ? $"Saved to {to}. Nothing was sent: attach it to your message with a note of what happened."
                : $"The report could not be saved: {why}";
            if (why == null) ProblemReporter.DismissNotice();
            if (fromNotice)
            {
                if (why == null) Refresh(said);
                else Refresh(null, said);
                return;
            }
            problemSaid = said;
            titleDirty = true;
        }

        /// <summary>
        /// The problem report's states for the HUD's pictures (Editor/HudShot): "problem:crash" and "problem:stopped" give
        /// the title screen its notice as after a run that crashed or did not close ("problem:off" takes it away),
        /// "problem:settings" opens Settings scrolled to its Advanced section, "problem:withsave" turns on Saved game in the
        /// report, and "problem:save" saves a report as Save a report does, as problem-report-shot.zip in the run's own saves
        /// folder (only with -wareflowSaveDir), what it said under its line.
        /// </summary>
        void ShotProblem(string arg)
        {
            switch (arg)
            {
                case "crash":
                case "stopped":
                case "off":
                    ProblemReporter.ShotLastRun(arg);
                    break;
                case "settings":
                    if (runner.InTitle) settingsOpen = true;
                    else if (!settingsOverGame) OpenSettingsOverGame();
                    ShotScrollTo("ADVANCED");
                    break;
                case "withsave":
                    problemWithSave = true;
                    break;
                case "save":
                {
                    if (!GameRunner.SaveDirOverridden)
                    {
                        Debug.LogWarning("WareFlow HUD shot: a problem report is only saved with -wareflowSaveDir, beside that run's saves.");
                        break;
                    }
                    string to = Path.Combine(GameRunner.SaveDir, "problem-report-shot.zip");
                    ProblemReportDone(to, ProblemReporter.Save(runner, problemWithSave && ReportSlot() > 0, to), false);
                    break;
                }
                default:
                    Debug.LogWarning($"WareFlow HUD shot: problem:{arg} is not crash, stopped, off, settings, withsave or save.");
                    return;
            }
            titleDirty = true;
            Debug.Log($"WareFlow HUD shot: problem:{arg}{(arg == "save" ? $" -> {problemSaid}" : "")}");
        }
    }
}
