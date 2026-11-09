using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.UiModel;
using Xunit;

namespace WareFlow.Sim.Tests.Depth
{
    /// <summary>
    /// A bigger, graded peak season each year (the 2.3 plan, phase 2 item 3): heavier each year after the first, graded A
    /// to E by the share on time, a bonus for a good grade, and the best score to beat kept in optional save fields.
    /// </summary>
    public class PeakGradeTests
    {
        static Network Fresh(int day)
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 });
            var n = new Network(new List<GameState> { st });
            n.Active.state.day = day;
            return n;
        }

        /// <summary>A record of a peak day at the site on screen.</summary>
        static void PeakDay(Network n, int day, int shipments, int late, double revenue) =>
            n.Active.state.economy.days.Add(new DayRecord { day = day, shipments = shipments, late = late, revenue = revenue, costs = 0, penalties = 0 });

        [Fact(DisplayName = "the first year's peak is as it was, and each year after is heavier until the fifth")]
        public void EachYearIsHeavier()
        {
            Assert.Equal(Peak.PEAK.volumeParcels, Peak.VolumeParcels(0));
            Assert.Equal(Peak.PEAK.volumeGoods, Peak.VolumeGoods(0));
            Assert.Equal(Peak.PEAK.pay, Peak.Pay(0));
            Assert.Equal(1.7, Peak.VolumeParcels(1), 9);
            Assert.Equal(2.0, Peak.VolumeParcels(4), 9);
            Assert.Equal(2.0, Peak.VolumeParcels(12), 9);
            Assert.Equal(1.4, Peak.VolumeGoods(4), 9);
            Assert.Equal(1.23, Peak.Pay(7), 9);
            // a parcel client's day in the second year's peak, and a pallet's pay that day
            int day = Peak.YEAR_DAYS + Peak.PEAK.startDoy + 2;
            Assert.Equal(PeakPhase.peak, Peak.PeakInfoOf(day).phase);
            Assert.Equal(1.7, Peak.PeakVolume(day, new[] { "PCL-M" }), 9);
            Assert.Equal(1.25, Peak.PeakVolume(day, new[] { "BX-M" }), 9);
            Assert.Equal(1.17, Peak.PeakPay(day), 9);
            Assert.Equal(1, Peak.PeakPay(day + Peak.PEAK.days));
            Assert.Equal("The post and parcel carriers book 60% more trucks and the other clients 20% more; every pallet pays 15% more.", Peak.VolumeText(0));
        }

        [Fact(DisplayName = "a peak is graded A to E by the share of its shipments on time")]
        public void GradesByShareOnTime()
        {
            Assert.Equal("A", Peak.GradeOf(100, 5));
            Assert.Equal("B", Peak.GradeOf(100, 6));
            Assert.Equal("B", Peak.GradeOf(100, 10));
            Assert.Equal("C", Peak.GradeOf(100, 11));
            Assert.Equal("D", Peak.GradeOf(100, 35));
            Assert.Equal("E", Peak.GradeOf(100, 36));
            Assert.Equal("E", Peak.GradeOf(0, 0));
            Assert.Equal(4000, Peak.GradeBonus("A", 40000));
            Assert.Equal(2000, Peak.GradeBonus("B", 40000));
            Assert.Equal(800, Peak.GradeBonus("C", 40000));
            Assert.Equal(0, Peak.GradeBonus("D", 40000));
        }

        [Fact(DisplayName = "the report grades the peak, pays its bonus to the company and keeps its score as the best to beat")]
        public void TheReportGradesAndKeepsTheBest()
        {
            int after = Peak.PEAK.startDoy + Peak.PEAK.days;
            var n = Fresh(after);
            var s = n.Active.state;
            n.progress.peak = new PeakNotices { announcedYear = 0, startedYear = 0 };
            for (int d = Peak.PEAK.startDoy; d < after; d++) PeakDay(n, d, 40, 1, 5000);
            double cash = s.economy.cash;
            n.CheckPeak();
            var p = n.progress.peak;
            Assert.Equal(0, p.reportedYear);
            Assert.Single(p.history);
            var r = p.history[0];
            Assert.Equal("A", r.grade);
            Assert.Equal(360, r.shipments);
            Assert.Equal(351, r.score);
            Assert.Equal(4500, r.bonus);
            Assert.Equal(351, p.best);
            Assert.Equal(0, p.bestYear);
            Assert.Equal(cash + 4500, s.economy.cash);
            Assert.Equal("Peak season is over: grade A", s.notifications[0].title);
            Assert.Contains("Score 351 on time: the best to beat next year.", s.notifications[0].body);
            Assert.Contains("Grade bonus +$4,500.", s.notifications[0].body);
            Assert.Equal("Peak season bonus (grade A)", s.economy.ledger.Last().label);
            // reported once
            n.CheckPeak();
            Assert.Single(p.history);
        }

        [Fact(DisplayName = "a later peak that beats the best says so; one that falls short names the best to beat")]
        public void LaterPeaksAgainstTheBest()
        {
            int first = Peak.YEAR_DAYS + Peak.PEAK.startDoy;
            int after = first + Peak.PEAK.days;
            var n = Fresh(after);
            n.progress.peak = new PeakNotices { announcedYear = 1, startedYear = 1, reportedYear = 0, best = 300, bestYear = 0, history = new List<PeakRecord> { new PeakRecord { year = 0, shipments = 320, late = 20, grade = "B", score = 300 } } };
            for (int d = first; d < after; d++) PeakDay(n, d, 50, 4, 6000);
            n.CheckPeak();
            var s = n.Active.state;
            Assert.Equal("Peak season is over: grade B", s.notifications[0].title);
            Assert.Contains("Score 414 on time: a new best (it was 300 in year 1).", s.notifications[0].body);
            Assert.Equal(414, n.progress.peak.best);
            Assert.Equal(1, n.progress.peak.bestYear);
            Assert.Equal(2, n.progress.peak.history.Count);

            int first2 = 2 * Peak.YEAR_DAYS + Peak.PEAK.startDoy;
            var m = Fresh(first2 + Peak.PEAK.days);
            m.progress.peak = new PeakNotices { announcedYear = 2, startedYear = 2, reportedYear = 1, best = 414, bestYear = 1 };
            for (int d = first2; d < first2 + Peak.PEAK.days; d++) PeakDay(m, d, 30, 9, 3000);
            m.CheckPeak();
            Assert.Equal("Peak season is over: grade D", m.Active.state.notifications[0].title);
            Assert.Contains("Score 189 on time; your best is 414 (year 2).", m.Active.state.notifications[0].body);
            Assert.DoesNotContain("Grade bonus", m.Active.state.notifications[0].body);
            Assert.Equal(414, m.progress.peak.best);
        }

        [Fact(DisplayName = "peak seasons graded B or better climb a career milestone of their own")]
        public void GoodPeaksAreAMilestone()
        {
            var n = Fresh(30);
            n.progress.goals = Goals.GOALS.Select(g => g.id).ToList();
            n.progress.peak = new PeakNotices { history = new List<PeakRecord> { new PeakRecord { year = 0, grade = "C" }, new PeakRecord { year = 1, grade = "B" } } };
            Assert.Equal(1, Goals.GoalFactsOf(n.States, n.progress).goodPeaks);
            double cash = n.Active.state.economy.cash;
            n.CheckGoals();
            Assert.Contains("milestone:peak:1", n.progress.goals);
            Assert.Equal(cash + 5000, n.Active.state.economy.cash);
            var v = GoalViews.View(n.States, n.progress);
            Assert.Contains(v.milestones, r => r.id == "milestone:peak:2" && r.title == "2 peak seasons graded B or better");
        }

        [Fact(DisplayName = "the Overview's peak card shows the grade so far and the best to beat, and a save keeps them")]
        public void TheCardAndTheSave()
        {
            int first = Peak.YEAR_DAYS + Peak.PEAK.startDoy;
            var n = Fresh(first + 2);
            n.progress.peak = new PeakNotices { announcedYear = 1, startedYear = 1, reportedYear = 0, best = 280, bestYear = 0, history = new List<PeakRecord> { new PeakRecord { year = 0, shipments = 300, late = 20, revenue = 40000, grade = "B", score = 280, bonus = 2000 } } };
            PeakDay(n, first, 40, 1, 5000);
            PeakDay(n, first + 1, 40, 5, 5000);
            var v = SiteViews.PeakOf(n.States, n.Active.state);
            Assert.Equal(1, v.year);
            Assert.Equal("B", v.grade);
            Assert.Equal(280, v.best);
            Assert.Equal(0, v.bestYear);
            Assert.Equal(Peak.VolumeText(1), v.volumeText);
            var text = SaveSystem.Serialize(SaveSystem.MakeSaveFile(n.Active.state, null));
            var back = SaveSystem.RestoreSave(text).state;
            Assert.Equal(280, back.progress.peak.best);
            Assert.Equal("B", back.progress.peak.history[0].grade);
            Assert.Equal(2000, back.progress.peak.history[0].bonus);
            // a career from before grades has none
            var old = InitialState.CreateInitialState(new NewGameOptions { seed = 5 });
            Assert.DoesNotContain("history", SaveSystem.Serialize(SaveSystem.MakeSaveFile(old, null)));
        }
    }
}
