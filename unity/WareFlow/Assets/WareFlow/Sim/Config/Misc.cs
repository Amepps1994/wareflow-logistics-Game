namespace WareFlow.Sim.Config
{
    /// <summary>
    /// The Dock schedule's rules (the original `config/appointments.ts`, systems/appointments): how far ahead and how
    /// far a booked arrival can move, how many changes the site office makes in a day for nothing, and what a carrier
    /// charges for the rest. Units: game minutes and dollars.
    /// </summary>
    public static class APPOINTMENTS
    {
        /// <summary>No change once the truck is this close to setting off on the public road: the driver is on the way.</summary>
        public const double noticeMinutes = 5;
        /// <summary>The steps a booking moves by: a quarter of an hour, the gate's slot.</summary>
        public const double step = 15;
        /// <summary>Furthest from its first booked arrival, later and earlier (a carrier can rarely come much sooner than booked).</summary>
        public const double maxLater = 45;
        public const double maxEarlier = 15;
        /// <summary>Game minutes a moved booking must leave between its new arrival and the latest it can be done by, on top of its own door time.</summary>
        public const double keepMargin = 15;
        /// <summary>Changes a day the site office makes for nothing, and more per logistics coordinator.</summary>
        public const int freePerDay = 2;
        public const int perCoordinator = 2;
        /// <summary>What a carrier charges to rebook beyond those.</summary>
        public const double fee = 60;
        /// <summary>The Dock schedule's view ahead.</summary>
        public const double bandHours = 12;
    }

    /// <summary>Off-peak deliveries (systems/offPeak): what a client takes off its pay a pallet for keeping its deliveries out of the rush hours, and when a delivery arrives after its booking.</summary>
    public static class OFF_PEAK
    {
        public const double discount = 0.05;
        public const double arriveAfter = 20;
        public const double arriveWithin = 34;
    }

    /// <summary>
    /// Preventive forklift service (the original `config/maintenance.ts`, systems/maintenance): what it costs, how long
    /// the forklift is off the floor, and what it buys. Units: game minutes, game hours and dollars.
    /// </summary>
    public static class SERVICE
    {
        /// <summary>Game minutes off the floor.</summary>
        public const double minutes = 40;
        /// <summary>Now, whatever the hour; booked for tonight's quieter hours, cheaper (the technician's night rate, no rush).</summary>
        public const double feeNow = 400;
        public const double feeNight = 250;
        /// <summary>Hour a night booking starts from (it waits for the forklift to be free).</summary>
        public const double nightHour = 22;
        /// <summary>Game hours a service covers, and the share of breakdowns it catches in that time.</summary>
        public const double coverHours = 48;
        public const double catchShare = 0.5;
        /// <summary>Lines kept in the service log.</summary>
        public const int logSize = 12;
    }

    /// <summary>
    /// Forklift wear (the proposal's deeper-management item 13): a forklift worked long since its last service, or getting
    /// old, may have a worn part fail, on top of the random breakdown cards. A service puts its wear back to nothing; its
    /// age only a new forklift mends. Checked once a game hour (Maintenance.WearCheck), drawn from the service's own random
    /// stream, so a forklift short of the onsets draws nothing and a career plays as before.
    /// </summary>
    public static class WEAR
    {
        /// <summary>Busy game hours since its last service (or since new) before a worn part may fail.</summary>
        public const double onsetHours = 80;
        /// <summary>The chance a game hour of a worn part failing, for every 10 busy hours past the onset.</summary>
        public const double perTenHours = 0.01;
        /// <summary>Game days old before age adds to it, and what each day past that adds an hour.</summary>
        public const double ageOnsetDays = 20;
        public const double perAgeDay = 0.0005;
        /// <summary>The most it comes to in an hour.</summary>
        public const double maxPerHour = 0.08;
        /// <summary>Busy hours past the onset at which the forklift panel calls it worn.</summary>
        public const double wornHours = 20;
        /// <summary>
        /// Selling a bought forklift back (Maintenance.SellForklift, the proposal's deeper-management item 14): this share of
        /// what it cost when new, less this much for each game day of its age and each busy game hour it has worked, never
        /// below the floor; to the nearest $50.
        /// </summary>
        public const double resaleNew = 0.6;
        public const double resalePerDay = 0.01;
        public const double resalePerBusyHour = 0.001;
        public const double resaleFloor = 0.25;
    }

    /// <summary>The guided first shift's trucks, steps and reward (the original `config/tutorial.ts`; the steps themselves run in systems/progressionSystem).</summary>
    public static class Tutorial
    {
        public const string TUTORIAL_TRUCK = "TRK-2481";
        public const string TUTORIAL_OUTBOUND_TRUCK = "TRK-2489";

        /// <summary>
        /// The guided first shift, a mission in steps that walks through the whole game. The steps that happen in the
        /// yard advance from the simulation; the ones that look at a tab advance from the HUD, the upgrade step when
        /// something is bought.
        /// </summary>
        public static class TUTORIAL_STEP
        {
            public const int welcome = 0;
            public const int arrival = 1;
            public const int dock = 2;
            public const int unload = 3;
            public const int stock = 4;
            public const int load = 5;
            public const int staff = 6;
            public const int upgrades = 7;
            public const int contracts = 8;
            public const int grow = 9;
            public const int done = 10;
        }

        /// <summary>Steps shown in the card (the welcome counts as the first).</summary>
        public const int TUTORIAL_STEPS = TUTORIAL_STEP.done;

        /// <summary>Paid when the guided shift is finished (not when it is skipped): a start on the first upgrade or two.</summary>
        public static class TUTORIAL_REWARD
        {
            public const double cash = 2000;
            public const double xp = 150;
        }
    }
}
