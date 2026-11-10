using WareFlow.Sim.Config;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// What is left of a forklift's job (UiModel/JobViews.cs): nothing for a forklift with no job, the route still to
    /// drive for one at work (shrinking as it drives), a time that is at least the driving at full speed, the words the
    /// forklift panel shows, and that reading it leaves the state as it was.
    /// </summary>
    public class JobLeftTests
    {
        static Forklift Working(GameState s)
        {
            foreach (var f in s.forklifts.ValuesInPlace)
                if (!string.IsNullOrEmpty(f.taskId) && f.steps.Count > f.stepIndex && f.steps.FindIndexOf(x => x is StepDrive) >= f.stepIndex) return f;
            return null;
        }

        [Fact(DisplayName = "a forklift with no job has nothing left to do")]
        public void AForkliftWithNoJobHasNothingLeftToDo()
        {
            var h = Create();
            Quiet(h.s);
            foreach (var f in h.s.forklifts.ValuesInPlace)
                if (string.IsNullOrEmpty(f.taskId)) Assert.Null(JobViews.Left(h.s, f));
            Assert.Null(JobViews.Left(h.s, null));
        }

        [Fact(DisplayName = "a forklift at work has its route still to drive, and the distance shrinks as it drives")]
        public void AForkliftAtWorkHasItsRouteStillToDriveAndTheDistanceShrinks()
        {
            var h = Create();
            Forklift f = null;
            Assert.True(h.Run(30 * 60 * SIM_SECONDS_PER_GAME_MINUTE, () => (f = Working(h.s)) != null), "a forklift took a job with a drive in it");
            var first = JobViews.Left(h.s, f);
            Assert.NotNull(first);
            Assert.True(first.metres > 1, $"{first.metres} m left");
            // at least the driving at full speed, in game minutes
            Assert.True(first.minutes >= Format.GameMinutes(first.metres / FORKLIFT.speed) - 1e-9, $"{first.minutes} min for {first.metres} m");
            Assert.Contains("m to drive", first.text);
            string task = f.taskId;
            // a little later, on the same job: less to drive (never more), and less time
            double before = first.metres;
            for (int i = 0; i < 20 && f.taskId == task; i++)
            {
                h.Run(1);
                if (f.taskId != task) break;
                var now = JobViews.Left(h.s, f);
                if (now == null) break;
                Assert.True(now.metres <= before + 0.25, $"{now.metres} m left after {before} m");
                before = now.metres;
            }
            Assert.True(before < first.metres || f.taskId != task, "it drove some of the route");
        }

        [Fact(DisplayName = "a drive to a charger ends the count with the wait; a forklift already on its charger has no line")]
        public void ADriveToAChargerEndsTheCountWithTheWait()
        {
            var h = Create();
            Quiet(h.s);
            var f = h.s.forklifts.Values[0];
            f.taskId = "test-charge";
            f.stepIndex = 0;
            f.stepProgress = 0;
            f.carried = null;
            f.steps = new System.Collections.Generic.List<ForkliftStep>
            {
                new StepDrive { path = new System.Collections.Generic.List<Vec2> { new Vec2 { x = f.x + 30, z = f.z } } },
                new StepCharge { chargerId = "C1" },
                new StepDrive { path = new System.Collections.Generic.List<Vec2> { new Vec2 { x = f.x + 90, z = f.z } } },
            };
            var left = JobViews.Left(h.s, f);
            Assert.NotNull(left);
            Assert.True(left.open);
            // only the drive before the charge counts: 30 m, not the 90 after it
            Assert.InRange(left.metres, 29.9, 30.1);
            Assert.EndsWith("then it waits", left.text);
            // on its charger already: nothing to drive or lift before the wait, so no line
            f.steps.RemoveAt(0);
            Assert.Null(JobViews.Left(h.s, f));
        }

        [Fact(DisplayName = "the job's words: metres to drive and about how long, under a minute for a short one, and the wait at the end")]
        public void TheJobsWords()
        {
            Assert.Equal("64 m to drive · about 3 min", JobViews.Text(64.2, 2.6, false));
            Assert.Equal("12 m to drive · under a minute", JobViews.Text(12, 0.4, false));
            Assert.Equal("Lifting and setting down · under a minute", JobViews.Text(0.2, 0.1, false));
            Assert.Equal("40 m to drive · about 1 h 05 min, then it waits", JobViews.Text(40, 65, true));
        }

        [Fact(DisplayName = "reading what is left of every forklift's job leaves the state exactly as it was")]
        public void ReadingWhatIsLeftLeavesTheStateAsItWas()
        {
            var h = Create();
            for (int i = 0; i < 6; i++)
            {
                string before = Fingerprint(h.s);
                foreach (var f in h.s.forklifts.ValuesInPlace) JobViews.Left(h.s, f);
                Assert.Equal(before, Fingerprint(h.s));
                h.Run(20 * SIM_SECONDS_PER_GAME_MINUTE);
            }
        }
    }
}
