using System;
using System.Collections.Generic;
using WareFlow.Sim.Data;

namespace WareFlow.Sim.Config
{
    public enum PeakPhase { none, coming, peak }

    public sealed class PeakInfo
    {
        public PeakPhase phase;
        /// <summary>Year of the career's calendar, from 0.</summary>
        public int year;
        /// <summary>Days until it begins (while coming), else 0.</summary>
        public int daysToStart;
        /// <summary>1-based day of the peak (during it), else 0.</summary>
        public int dayIndex;
        /// <summary>Days left including today (during it), else 0.</summary>
        public int daysLeft;
        /// <summary>The game days it runs this year, first and last.</summary>
        public int firstDay;
        public int lastDay;
    }

    /// <summary>
    /// Peak season (the original `config/peak.ts`): the parcel hub's busiest weeks, from the last days of November to
    /// the week before Christmas, on the calendar in config/weather (a game week to a month, so a year is 84 game days
    /// and the peak comes round every year of a career).
    /// </summary>
    public static class Peak
    {
        /// <summary>Game days in a year of the site's calendar.</summary>
        public const int YEAR_DAYS = 12 * Weather.CALENDAR.daysPerMonth;

        public static class PEAK
        {
            /// <summary>Day of the year it begins (the last days of November) and how many days it runs (into the week before Christmas).</summary>
            public const int startDoy = 12;
            public const int days = 9;
            /// <summary>Days' notice the company gets before it begins.</summary>
            public const int notice = 3;
            /// <summary>Deliveries and orders a day during the peak, relative to the contract: the post and parcel carriers, and everyone else.</summary>
            public const double volumeParcels = 1.6;
            public const double volumeGoods = 1.2;
            /// <summary>Pay per pallet during the peak.</summary>
            public const double pay = 1.15;
            /// <summary>Agency crews: the premium on a rookie's wage, and how many crews a site takes on at most.</summary>
            public const double crewPremium = 1.25;
            public const int maxCrews = 2;
            /// <summary>
            /// Each year of a career the peak is a little heavier than the last (the 2.3 plan, phase 2 item 3): this much more
            /// volume and pay a year, for the first `yearsToGrow` years after the first (whose figures are the ones above).
            /// </summary>
            public const double yearStepParcels = 0.1;
            public const double yearStepGoods = 0.05;
            public const double yearStepPay = 0.02;
            public const int yearsToGrow = 4;
        }

        /// <summary>The peak's grades, best first, and the on-time share of the peak's shipments each needs.</summary>
        public static readonly string[] GRADES = { "A", "B", "C", "D", "E" };
        public static readonly double[] GRADE_ON_TIME = { 0.95, 0.9, 0.8, 0.65, 0 };

        /// <summary>The bonus each grade pays when the peak is over, as a share of the revenue the company made in it (D and E pay none).</summary>
        public static readonly double[] GRADE_BONUS = { 0.1, 0.05, 0.02, 0, 0 };

        /// <summary>A grade from the on-time share of the peak's shipments (E with none).</summary>
        public static string GradeOf(int shipments, int late)
        {
            if (shipments <= 0) return GRADES[GRADES.Length - 1];
            double share = (shipments - late) / (double)shipments;
            for (int i = 0; i < GRADES.Length; i++) if (share >= GRADE_ON_TIME[i] - 1e-9) return GRADES[i];
            return GRADES[GRADES.Length - 1];
        }

        /// <summary>A grade's place, 0 for A.</summary>
        public static int GradeRank(string grade) => Math.Max(0, Array.IndexOf(GRADES, grade));

        /// <summary>The bonus a grade pays on the peak's revenue (rounded to $100).</summary>
        public static double GradeBonus(string grade, double revenue) => JsMath.Round(revenue * GRADE_BONUS[GradeRank(grade)] / 100) * 100;

        /// <summary>The years the peak has grown for by this year (0 in the first).</summary>
        static int Grown(int year) => Math.Max(0, Math.Min(year, PEAK.yearsToGrow));

        /// <summary>This year's peak volume for the post and parcel carriers, for the other clients, and its pay.</summary>
        public static double VolumeParcels(int year) => PEAK.volumeParcels + PEAK.yearStepParcels * Grown(year);
        public static double VolumeGoods(int year) => PEAK.volumeGoods + PEAK.yearStepGoods * Grown(year);
        public static double Pay(int year) => PEAK.pay + PEAK.yearStepPay * Grown(year);

        /// <summary>1-based day of the year for a game day (1-based).</summary>
        public static int DayOfYear(int day) => ((Math.Max(1, day) - 1) % YEAR_DAYS) + 1;

        /// <summary>Year of the career's calendar for a game day, from 0.</summary>
        public static int YearOf(int day) => (Math.Max(1, day) - 1) / YEAR_DAYS;

        /// <summary>Where a game day stands against the peak: before it, in the days' notice before it, or in it.</summary>
        public static PeakInfo PeakInfoOf(int day)
        {
            int year = YearOf(day);
            int firstDay = year * YEAR_DAYS + PEAK.startDoy;
            int lastDay = firstDay + PEAK.days - 1;
            var info = new PeakInfo { year = year, firstDay = firstDay, lastDay = lastDay };
            if (day >= firstDay && day <= lastDay)
            {
                info.phase = PeakPhase.peak;
                info.dayIndex = day - firstDay + 1;
                info.daysLeft = lastDay - day + 1;
            }
            else if (day >= firstDay - PEAK.notice && day < firstDay)
            {
                info.phase = PeakPhase.coming;
                info.daysToStart = firstDay - day;
            }
            else info.phase = PeakPhase.none;
            return info;
        }

        /// <summary>A client of the post or a parcel carrier: its products ride in roll cages.</summary>
        public static bool ParcelClient(IEnumerable<string> skus)
        {
            foreach (var k in skus)
            {
                var f = Products.Product(k).freight;
                if (f == Freight.parcels || f == Freight.mail) return true;
            }
            return false;
        }

        /// <summary>How many times a contract's usual trucks a client books on a game day (1 outside the peak).</summary>
        public static double PeakVolume(int day, IEnumerable<string> skus)
        {
            var info = PeakInfoOf(day);
            if (info.phase != PeakPhase.peak) return 1;
            return ParcelClient(skus) ? VolumeParcels(info.year) : VolumeGoods(info.year);
        }

        /// <summary>What a pallet pays on a game day, relative to the contract (1 outside the peak).</summary>
        public static double PeakPay(int day)
        {
            var info = PeakInfoOf(day);
            return info.phase == PeakPhase.peak ? Pay(info.year) : 1;
        }

        /// <summary>"The post and parcel carriers book 60% more trucks and the other clients 20% more; every pallet pays 15% more." for this year's peak.</summary>
        public static string VolumeText(int year) =>
            $"The post and parcel carriers book {PctMore(VolumeParcels(year))} more trucks and the other clients {PctMore(VolumeGoods(year))} more; every pallet pays {PctMore(Pay(year))} more.";

        /// <summary>"late November to mid-December".</summary>
        public static string PeakSpan() => $"late {Weather.MONTHS[Weather.MonthOf(PEAK.startDoy)]} to mid-{Weather.MONTHS[Weather.MonthOf(PEAK.startDoy + PEAK.days - 1)]}";

        /// <summary>"60%" for 1.6.</summary>
        public static string PctMore(double factor) => $"{MathUtil.Round((factor - 1) * 100)}%";
    }
}
