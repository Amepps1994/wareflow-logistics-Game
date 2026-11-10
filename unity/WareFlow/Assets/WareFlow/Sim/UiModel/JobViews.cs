using System;
using WareFlow.Sim.Config;

namespace WareFlow.Sim.UiModel
{
    /// <summary>How much of a forklift's current job is left: the driving still to do and a rough time to finish it.</summary>
    public sealed class JobLeft
    {
        /// <summary>Metres still to drive (the route's legs and the short moves in and out of a slot or a bay).</summary>
        public double metres;
        /// <summary>Game minutes to finish the job at the forklift's standard pace, unhindered: a floor, not a promise.</summary>
        public double minutes;
        /// <summary>The job waits on something open-ended part way (a charge, the player's next order): the time is up to then only.</summary>
        public bool open;
        /// <summary>"64 m to drive · about 2 min", "Lifting and setting down · under a minute".</summary>
        public string text;
    }

    /// <summary>
    /// What is left of a forklift's current job, read from the steps the task system compiled for it (Forklift.steps from
    /// stepIndex on): the route's legs from where it stands, the moves in and out of a slot, the mast going up and down,
    /// picking up, setting down, scans and paperwork, each at the forklift's standard rates (Balance.FORKLIFT). Turns,
    /// traffic, waits for a lane and the operator's pace are not counted, so the time is a rough floor for the panel.
    /// Read only; nothing here changes the simulation.
    /// </summary>
    public static class JobViews
    {
        /// <summary>The rest of the forklift's job, or null while it has none (or nothing left to do in it before its end or its wait).</summary>
        public static JobLeft Left(GameState s, Forklift f)
        {
            if (f == null || string.IsNullOrEmpty(f.taskId) || f.steps == null || f.stepIndex < 0 || f.stepIndex >= f.steps.Count) return null;
            double metres = 0, seconds = 0;
            double x = f.x, z = f.z, fork = f.fork;
            bool carrying = !string.IsNullOrEmpty(f.carried), open = false;
            for (int k = f.stepIndex; k < f.steps.Count && !open; k++)
            {
                bool current = k == f.stepIndex;
                // time already spent inside the step under way (a timer for the timed steps, metres for an advance)
                double done = current ? Math.Max(0, f.stepProgress) : 0;
                switch (f.steps[k])
                {
                    case StepDrive drive:
                    {
                        if (drive.path == null || drive.path.Count == 0) break;
                        // the leg under way starts at the point it is heading for (stepProgress holds that point's index;
                        // 0 and 0.5 both mean the route's first point)
                        int i = current && f.stepProgress >= 1 ? (int)Math.Floor(f.stepProgress) : 0;
                        double run = 0;
                        for (; i < drive.path.Count; i++)
                        {
                            run += JsMath.Hypot(drive.path[i].x - x, drive.path[i].z - z);
                            x = drive.path[i].x;
                            z = drive.path[i].z;
                        }
                        metres += run;
                        seconds += run / (carrying ? FORKLIFT.loadedSpeed : FORKLIFT.speed);
                        break;
                    }
                    case StepAdvance adv:
                    {
                        double left = Math.Max(0, Math.Abs(adv.dist) - done);
                        metres += left;
                        seconds += left / FORKLIFT.advanceSpeed;
                        break;
                    }
                    case StepFork mast:
                        seconds += Math.Abs(mast.height - fork) / FORKLIFT.forkSpeed;
                        fork = mast.height;
                        break;
                    case StepPick _:
                        seconds += Math.Max(0, FORKLIFT.transferTime - done);
                        carrying = true;
                        break;
                    case StepDrop _:
                        seconds += Math.Max(0, FORKLIFT.transferTime - done);
                        carrying = false;
                        break;
                    case StepScan scan:
                        seconds += Math.Max(0, scan.seconds - done);
                        break;
                    case StepPaperwork _:
                        seconds += Math.Max(0, Staff.STAFF.paperworkSeconds - done);
                        break;
                    // a charge runs until the battery is full, and a manual hold until the player gives the next order
                    case StepCharge _:
                    case StepHold _:
                        open = true;
                        break;
                }
            }
            double minutes = Format.GameMinutes(seconds);
            // nothing to drive or lift before the end, or before a wait that has begun (on its charger already): no line
            if (metres < 0.5 && minutes < 0.05) return null;
            return new JobLeft { metres = metres, minutes = minutes, open = open, text = Text(metres, minutes, open) };
        }

        /// <summary>"64 m to drive · about 2 min" (whole metres, whole game minutes; under one is "under a minute").</summary>
        public static string Text(double metres, double minutes, bool open)
        {
            string time = minutes < 1 ? "under a minute" : $"about {Format.FmtDuration(minutes)}";
            string what = metres >= 1 ? $"{Format.FmtInt(metres)} m to drive" : "Lifting and setting down";
            return open ? $"{what} · {time}, then it waits" : $"{what} · {time}";
        }
    }
}
