using System.Collections.Generic;

namespace WareFlow.Sim.Config
{
    /// <summary>One course: the strength it teaches (one of the traits, Config.Staff TRAITS) and who may take it.</summary>
    public sealed class CourseDef
    {
        /// <summary>The trait it teaches; its effects stack on the person's own trait.</summary>
        public StaffTraitId teaches;
        public string label;
        public StaffRole[] roles;
        /// <summary>What it costs before the training centre's discount.</summary>
        public double cost;
    }

    /// <summary>
    /// Courses (gameplay depth, round 3; the person panel → Courses): one person at a time learns a second strength on top of
    /// the trait they came with, as Two Point Hospital's training room teaches its staff new traits. A course costs money,
    /// and away from a training centre it costs a shift: they spend their next one at the college, and their crew runs a
    /// person short. With the training centre it is run on site, a quarter cheaper, with no shift lost. Each person takes
    /// one course in their career, and not one that teaches the trait they already have; being sent on one tells an
    /// Expert the site is investing in them, so it eases their strain a step. Units: dollars.
    /// </summary>
    public static class Courses
    {
        static readonly StaffRole[] OFFICE = { StaffRole.manager, StaffRole.logistics, StaffRole.accountant, StaffRole.it, StaffRole.sales, StaffRole.hr, StaffRole.safety };

        public static readonly List<CourseDef> COURSES = new List<CourseDef>
        {
            new CourseDef { teaches = StaffTraitId.ecoDriver, label = "Eco driving", roles = new[] { StaffRole.@operator }, cost = 900 },
            new CourseDef { teaches = StaffTraitId.steadyHands, label = "Pallet handling", roles = new[] { StaffRole.@operator }, cost = 1100 },
            new CourseDef { teaches = StaffTraitId.quickCounter, label = "Fast counting", roles = new[] { StaffRole.checker }, cost = 700 },
            new CourseDef { teaches = StaffTraitId.fastTypist, label = "Gate systems", roles = new[] { StaffRole.clerk }, cost = 700 },
            new CourseDef { teaches = StaffTraitId.sharpEye, label = "Scanning and labelling", roles = new[] { StaffRole.sorter }, cost = 800 },
            new CourseDef { teaches = StaffTraitId.organiser, label = "Time management", roles = OFFICE, cost = 1200 },
        };

        /// <summary>The training centre takes this share off a course's price, and runs it on site (no shift lost).</summary>
        public const double centreFactor = 0.75;

        /// <summary>A course eases an Expert's strain this many steps (Systems.MoraleSystem).</summary>
        public const int strainEase = 1;
    }
}
