namespace WareFlow.Sim.Config
{
    /// <summary>
    /// How a real site runs its floor and its doors (the realistic operations pass, round 4, November 2026). Each table
    /// is a routine UK and European distribution centres follow, with the source of its numbers. Units: game minutes and
    /// game hours unless a name says otherwise (Balance: one sim second is ten game seconds).
    /// </summary>
    public static class Operations
    {
        /// <summary>
        /// Locking a truck onto a door and letting it go (HSE's loading-bay guidance: a vehicle must not be able to move
        /// while it is loaded or unloaded, so the driver's keys are taken or the trailer is chocked or restrained, and the
        /// dock leveller is lowered only then; drive-aways and trailer creep are the dangers it prevents). Before any
        /// forklift goes in, the wheel is chocked and the leveller lowered; once the work is done, an outbound load is
        /// strapped or barred and its delivery note signed, the leveller raised and the chock taken out. As at most UK
        /// sites, the driver pulls a few metres off the bay to shut and seal the trailer doors, which the gatehouse checks
        /// on the way out (inside EXIT_ALLOWANCE), so the door is free again sooner. A dock checker at the door does the
        /// leveller and the paperwork while the driver chocks, so it goes quicker with one there.
        /// </summary>
        public static class DOCK_LOCK
        {
            /// <summary>Chocking the wheel and lowering the leveller, with a dock checker at the door and without one.</summary>
            public const double inChecker = 1.5;
            public const double inAlone = 2.5;
            /// <summary>An outbound load: straps or load bars and the delivery note signed, the leveller up and the chock out (with and without a checker).</summary>
            public const double outLoadedChecker = 1.5;
            public const double outLoadedAlone = 2;
            /// <summary>An emptied delivery: the leveller raised, the chock out and the proof of delivery signed.</summary>
            public const double outEmpty = 1;
        }

        /// <summary>
        /// The forklift pre-use check (HSE L117 and PUWER: a lift truck is checked by its operator before use, every shift;
        /// OSHA 1910.178(q)(7): examined before being placed in service, daily or after each shift). The first operator to
        /// take a forklift in a shift walks round it (forks, chains, tyres, hydraulics, brakes, horn, lights, battery) before
        /// driving it. A worn forklift may show its worn part at the check: it is replaced there and then, a short repair
        /// at the shift's start instead of a breakdown in the middle of a job.
        /// </summary>
        public static class PRE_USE
        {
            /// <summary>Game minutes the walk-round takes.</summary>
            public const double minutes = 5;
            /// <summary>
            /// The share of a worn forklift's risk of failing over the shift ahead (Maintenance.WearHazard an hour, for
            /// `shiftHours`) that the check spots, and the most it comes to.
            /// </summary>
            public const double catchShare = 0.5;
            public const double shiftHours = 8;
            public const double maxChance = 0.6;
            /// <summary>Off the floor while the defect is fixed (game minutes), and what the part and the fitter cost.</summary>
            public const double repairMinutes = 15;
            public const double repairCost = 180;
        }

        /// <summary>
        /// Rest breaks (the Working Time Regulations 1998: anyone working more than six hours has an uninterrupted break of
        /// at least 20 minutes, taken during the day, not at its start or end; that statutory 20 minutes is what many
        /// 8-hour warehouse shifts give). Supervisors stagger them so the floor never stops: no more than a quarter of a
        /// role's crew (at least one) is away at once, and a break starts in a quiet moment once the shift is `windowStart`
        /// hours old, or as soon as the person is free from `firmFrom`, and none starts later than `lastStart`. An operator
        /// parks their forklift (or leaves it on its charger) first; a spare operator may take it over meanwhile.
        /// </summary>
        public static class BREAKS
        {
            /// <summary>Game minutes a break lasts.</summary>
            public const double minutes = 20;
            /// <summary>
            /// Hours into the shift from which a break may start in a quiet moment (mid-shift: 09:00 on the day shift), from
            /// which it starts as soon as the person is free, and after which none starts. None while the guided first
            /// shift runs.
            /// </summary>
            public const double windowStart = 3;
            public const double firmFrom = 5;
            public const double lastStart = 6.5;
            /// <summary>The share of a role's crew on duty that may be on a break at once (at least one).</summary>
            public const double staggerShare = 0.25;
        }

        /// <summary>
        /// The cold chain for frozen goods (stored at -18 °C; industry dock guidance keeps frozen product out of the freezer
        /// no more than 15 to 30 minutes, AFGC's 20 for chilled, with thermal covers on the pallet). A frozen pallet's clock
        /// runs from when it leaves a reefer trailer or a freezer rack until it is back in one or on its outbound truck. The
        /// warehouse system moves frozen goods first, more urgently the longer they are out, and picks a frozen order only
        /// once its truck is on its way in (picked to the door, as a site without a freezer marshalling area does). Past
        /// `minutes` the product is probed and part written off: the client's claim and a little reputation.
        /// </summary>
        public static class COLD_CHAIN
        {
            public const double minutes = 30;
            /// <summary>What frozen work gains in dispatch priority: an unload off a reefer, and one out of the freezer plus this much a game minute, up to the most.</summary>
            public const double unloadBoost = 6;
            public const double outBoost = 10;
            public const double perMinute = 1;
            public const double maxBoost = 25;
            /// <summary>A breach: the client's claim for the written-off product (before the career's difficulty), and the reputation it costs.</summary>
            public const double claim = 300;
            public const double reputation = -1;
        }

        /// <summary>
        /// The small hours (shift-work research: alertness and work rates fall to their lowest between about 2 and 5 in the
        /// morning, the circadian trough). Floor staff work a little slower then; a night owl does not.
        /// </summary>
        public static class SMALL_HOURS
        {
            public const double from = 2;
            public const double to = 5;
            public const double pace = 0.94;
        }
    }
}
