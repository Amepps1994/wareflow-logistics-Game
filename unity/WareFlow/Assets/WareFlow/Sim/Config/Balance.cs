using System;

namespace WareFlow.Sim.Config
{
    /// <summary>
    /// All gameplay tuning lives here (the original `config/balance.ts`). Units: metres, sim seconds, dollars. One sim
    /// second advances the game clock by GAME_SECONDS_PER_SIM_SECOND, so a real minute at 1× is ten minutes on the site
    /// clock. The tables keep their TypeScript names (`TRUCK.roadSpeed`) so the systems translate line for line.
    /// </summary>
    public static class Balance
    {
        public const double TICK = 1.0 / 30;
        public const int MAX_TICKS_PER_FRAME = 48;
        public const double MAX_FRAME_DT = 0.25;
        public const double GAME_SECONDS_PER_SIM_SECOND = 10;
        public const double SIM_SECONDS_PER_GAME_MINUTE = 60 / GAME_SECONDS_PER_SIM_SECOND;
        public const double SHIFT_START_HOUR = 8;
        public const double DAY_SIM_SECONDS = (24 * 3600) / GAME_SECONDS_PER_SIM_SECOND;

        public const double START_CASH = 25000;
        public const double START_REPUTATION = 72;
        public const double CREDIT_LIMIT = -15000;

        /// <summary>
        /// Time an outbound truck allows from pulling out of its dock to checking out at the exit gate: about 4 game
        /// minutes from most doors, nearly 6 from the far end of a busy yard. An order's leave-by time is this much
        /// before its delivery deadline less the road trip.
        /// </summary>
        public const double EXIT_ALLOWANCE = 6 * SIM_SECONDS_PER_GAME_MINUTE;

        public const int ON_TIME_WINDOW = 56;

        /// <summary>What an on-time shipment adds to reputation at this reputation (see REPUTATION.onTimeHeadroom).</summary>
        public static double OnTimeReputation(double reputation)
        {
            double room = Math.Max(0, REPUTATION.max - reputation);
            return REPUTATION.onTime * Math.Min(1, room / REPUTATION.onTimeHeadroom);
        }

        /// <summary>
        /// What a late shipment costs reputation, by how late it was (game minutes past its deadline): `lateMin` for one
        /// only just late, rising in proportion to the full `late` at `lateFullMinutes` and beyond.
        /// </summary>
        public static double LateReputation(double minutesLate) =>
            REPUTATION.lateMin + (REPUTATION.late - REPUTATION.lateMin) * Math.Min(1, Math.Max(0, minutesLate) / REPUTATION.lateFullMinutes);

        /// <summary>
        /// The losses the hourly cap holds back (REPUTATION.hourCap): the service going wrong on its own (late and short
        /// loads, trucks queued on the road), which runs away in a bad evening. A choice of the player's (turning a truck
        /// away, declining a rush order, shipping a damaged pallet), a client walking away and an accident cost what they
        /// cost.
        /// </summary>
        public static bool CappedReputationCause(ReputationCause cause) =>
            cause == ReputationCause.late || cause == ReputationCause.@short || cause == ReputationCause.road;
    }

    public static class TRUCK
    {
        public const double roadSpeed = 11;
        public const double yardSpeed = 5.2;
        public const double reverseSpeed = 1.9;
        public const double accel = 3.2;
        public const double decel = 6;
        public const double turnSlowdownRadius = 8;
        public const double checkInTime = 3;
        public const double exitCheckTime = 1.2;
        /// <summary>Seconds a checked-in truck waits at the gate for a decision before going to staging.</summary>
        public const double gateDecisionWindow = 9;
        /// <summary>Distance kept to the vehicle ahead.</summary>
        public const double followGap = 2.4;
        /// <summary>Seconds blocked before a truck may ghost through (deadlock breaker).</summary>
        public const double ghostAfter = 9;
        /// <summary>Free road needed at the map edge before the next truck may enter.</summary>
        public const double spawnClearance = 16;
        /// <summary>
        /// Seconds a delivery stuck at a door on full storage waits, with every staging bay full and an outbound truck
        /// waiting for that door, before the autopilot sends it away.
        /// </summary>
        public const double jamSendAway = 30;
    }

    public static class FORKLIFT
    {
        public const double speed = 4.4;
        public const double loadedSpeed = 3.9;
        public const double turnRate = 4.4;
        public const double forkSpeed = 2.4;
        public const double advanceSpeed = 1.9;
        public const double transferTime = 0.45;
        public const double travelForkHeight = 0.18;
        public const double reach = 1.45;
        /// <summary>Battery % per second while driving / lifting / idling.</summary>
        public const double drainMove = 0.12;
        public const double drainLift = 0.22;
        public const double drainIdle = 0.008;
        public const double chargeRate = 0.55;
        public const double chargeTarget = 96;
        public const double lowBattery = 20;
        public const double criticalBattery = 8;
        /// <summary>Speed multiplier when the battery is nearly flat.</summary>
        public const double limpFactor = 0.55;
        public const double followGap = 2.1;
        public const double laneOffset = 0.85;
        /// <summary>Seconds held up behind a forklift standing still in its lane before pulling out to pass it (when the way is clear).</summary>
        public const double passAfter = 0.8;
        /// <summary>Seconds held up in a ring of forklifts each waiting for the next before one breaks it by driving through (last resort).</summary>
        public const double ghostAfter = 3.2;
        /// <summary>Seconds a forklift may stand still mid-drive, whatever it waits for, before it drives on regardless (the watchdog).</summary>
        public const double watchdog = 24;
        /// <summary>How far the body reaches ahead of (forks and load) and behind (counterweight) the forklift's position.</summary>
        public const double bodyFront = 2.0;
        public const double bodyRear = 1.3;
        /// <summary>Half the width of a side lane's mouth on the cross aisle, with a margin: nobody waits in it.</summary>
        public const double mouthHalf = 1.2;
        /// <summary>A lane is handed to the next forklift once its last one is this far from the junction.</summary>
        public const double releaseClear = 2.6;
        /// <summary>Seconds a forklift waits for a lane inside another lane before backing out to let others in.</summary>
        public const double giveWayAfter = 15;
    }

    public static class ECONOMY
    {
        public const double inboundPerPallet = 48;
        public const double outboundPerPallet = 72;
        public const double expressMult = 1.35;
        public const double rushMult = 1.9;
        public const double latePenaltyShare = 0.45;
        public const double onTimeBonusShare = 0.12;
        /// <summary>
        /// Operating costs in dollars per game hour (staff wages are separate: config/staff). Audit 2.10 (ECON-RUNAWAY): a
        /// forklift cost $14 an hour everywhere until 2.10, too little for a national network's fleet to weigh on its books.
        /// In a distribution centre it now costs forkliftPerHourDc, $30 (Warehouse.SIZES forkliftPerHour); in a small unit and
        /// a warehouse it stays this $14, as the career's first week is not where cash runs away, and so does a building from
        /// before sizes (a career from 1.x, and the classic building the original game's recordings play), which keeps its
        /// running costs as they were.
        /// Measured (`wareflow-sim career`, 4 seeds, and `chaldbg scan`): $30 everywhere put off growing into a distribution
        /// centre by one to three days and bankrupted an On a shoestring play-out, and $22 in a warehouse saw a decide career
        /// that lost most of its clients on day 6 go bankrupt on day 10; with $14 up to the distribution centre the first
        /// week plays as before (the base game too loses 2 of 8 further decide careers that way). The building's own figure
        /// is its size's (Warehouse.SIZES facilityPerHour); `facilityPerHour` here is for a site saved before sizes,
        /// unchanged.
        /// </summary>
        public const double forkliftPerHour = 14;
        public const double forkliftPerHourDc = 30;
        public const double facilityPerHour = 27;
        public const double energyPerPercent = 0.85;
        /// <summary>Free dwell time for a truck on site (game minutes) before detention fees.</summary>
        public const double detentionFreeMinutes = 50;
        public const double detentionPerMinute = 4;
        /// <summary>
        /// Reputation lost per game minute for each truck queued back to the road. 0.3 (a quarter of what it really cost
        /// from 1.0 to 1.11) is the owner's choice of 19 October 2026 (post-v1.11 report, section C).
        /// </summary>
        public const double roadQueueRepPerMinute = 0.3;
        /// <summary>
        /// What an incident card's recount and repack cost before the scale (audit 2.10: 120 and 350 until 2.9; with the repair
        /// call-outs and the reroute they took 84 % of a small unit's revenue from a player who paid on every card).
        /// </summary>
        public const double recountCost = 60;
        public const double repackCost = 150;
        public const double reorderFee = 450;
    }

    public static class REPUTATION
    {
        public const double onTime = 1.1;
        /// <summary>
        /// An on-time shipment adds the full `onTime` while reputation has this much room below the top, and less in
        /// proportion above that, so reputation settles a little above the on-time share instead of filling up.
        /// </summary>
        public const double onTimeHeadroom = 25;
        /// <summary>
        /// A late shipment costs `lateMin` when it is only just late and the full `late` once it is `lateFullMinutes` late
        /// or more (Balance.LateReputation). Until 2.2.0 every late shipment cost the full `late`, however late.
        /// </summary>
        public const double late = -3;
        public const double lateMin = -1;
        public const double lateFullMinutes = 60;
        /// <summary>
        /// The most one site can lose in a game hour to the service going wrong on its own (Balance.CappedReputationCause):
        /// a bad evening is a setback, not the end of a career. What the cap holds back is counted in the day's metrics
        /// (Metrics.repSparedToday).
        /// </summary>
        public const double hourCap = 4;
        public const double partial = -4;
        public const double declinedRush = -1.5;
        public const double min = 0;
        public const double max = 100;
    }

    public static class STORAGE
    {
        /// <summary>Warehouse utilisation above which handling slows and alerts fire.</summary>
        public const double nearFull = 0.9;
        public const double slowdownAtFull = 0.25;
        /// <summary>The storage alert names the stock left by clients who have gone once it fills this share of the racks.</summary>
        public const double leftoverShare = 0.25;
    }

    /// <summary>
    /// Stock left by a client who has gone (no client left stocks the product) is collected by that client, a truckload
    /// at a time (contractSystem). The client pays a handling fee for each pallet it takes.
    /// </summary>
    public static class COLLECTION
    {
        /// <summary>Game minutes after the contract ends before its stock is collected.</summary>
        public const double afterMinutes = 120;
        public const double feePerPallet = 20;
        /// <summary>Collections open at once, and the game minutes between their trucks.</summary>
        public const int maxOpen = 2;
        public const double stagger = 20;
        /// <summary>Game minutes the truck has to load: a long window, since a collection has no deadline to miss.</summary>
        public const double windowMinutes = 480;
    }

    /// <summary>A dock door fault: what the repair crew costs and how long it takes (the fault itself lasts 120 s). $800 until 2.9 (audit 2.10: see INCIDENT).</summary>
    public static class DOCK_REPAIR
    {
        public const double cost = 300;
        public const double seconds = 18;
    }

    /// <summary>A forklift breakdown: what the call-out costs and how long the repair takes (the breakdown itself lasts 90 s). $600 until 2.9 (audit 2.10: see INCIDENT).</summary>
    public static class FORKLIFT_REPAIR
    {
        public const double cost = 250;
        public const double seconds = 12;
    }

    /// <summary>
    /// Incident cards that scale with the site (the 2.3 plan, phase 2 item 4): a rush order's pallets, a surge's loads and
    /// what a repair, reroute, recount or repack costs grow with the work the site's clients book, so that paying is not
    /// always right late in a career (EventSystem.IncidentScale). A site booking up to `reference` shipments a day (every
    /// site as it opens) plays at 1, as before.
    ///
    /// Audit 2.10: the paid answers cost too much to be a choice. About 41 cards come to a site a game day; a player who
    /// took the highlighted (paid) answer on each paid $27k a day in a small unit against $32k of revenue (84 %), ran at a
    /// loss and reached level 4 on day 8 against day 4 to 5 for one who let every card lapse (wareflow-sim career, decide
    /// against --nodecide, 4 seeds). The repair call-outs, the reroute, the recount and the repack now cost about 40 % of
    /// what they did and their prices grow to 1.5 times at most (2.5 until 2.9; the counts on the cards still grow to 2.5):
    /// paying on every card reaches level 4 on day 5.
    /// </summary>
    public static class INCIDENT
    {
        /// <summary>Shipments a day the site's clients book (Daily.BookedShipments) at which the cards start to grow.</summary>
        public const double reference = 48;
        /// <summary>The most the cards grow (a rush order's pallets, a surge's loads).</summary>
        public const double maxScale = 2.5;
        /// <summary>The most the cards' prices grow (audit 2.10; they grew as far as the counts, 2.5 times, until 2.9).</summary>
        public const double maxPriceScale = 1.5;
        /// <summary>A traffic delay's reroute (before the scale).</summary>
        public const double rerouteCost = 150;
    }

    /// <summary>
    /// The rescue loan (the 2.3 plan, phase 2 item 5, the terms Andrew took): with Settings → Rescue loan on, the first
    /// time in a career that cash falls below CREDIT_LIMIT the bank lends enough to get back above zero instead of ending
    /// it, once per career, repaid from each day's takings. Off (the default), the career ends there as before.
    /// </summary>
    public static class LOAN
    {
        /// <summary>What the loan leaves in the account at least, beyond clearing the overdraft (or the site's next shift's wages, if more).</summary>
        public const double cushion = 5000;
        /// <summary>Loans come in whole thousands.</summary>
        public const double step = 1000;
        /// <summary>The bank's charge, added to what is owed: this share of the loan.</summary>
        public const double fee = 0.1;
        /// <summary>Each day's revenue, across the company, this share goes to the bank until the loan is repaid.</summary>
        public const double repayShare = 0.25;
    }

    /// <summary>
    /// Difficulty at New game (the proposal's deeper-management item 15): Relaxed for a gentler first career, Demanding for
    /// a harder one; Standard is the game as it always was (every multiplier 1, the usual starting cash). What each
    /// changes: the starting cash; the late penalties, damage claims and detention the clients and carriers charge; every
    /// loss of reputation; and the gap between incident cards.
    /// </summary>
    public static class DIFFICULTY
    {
        public sealed class Def
        {
            public Difficulty id;
            public string label;
            /// <summary>One line for the New game screen.</summary>
            public string blurb;
            public double startCash;
            public double penalties;
            public double reputationLoss;
            public double eventGap;
        }

        public static readonly Def RELAXED = new Def { id = Difficulty.relaxed, label = "Relaxed", blurb = "$40,000 to start, a third less in penalties, slower to lose reputation, fewer incidents.", startCash = 40000, penalties = 0.7, reputationLoss = 0.75, eventGap = 1.3 };
        public static readonly Def STANDARD = new Def { id = Difficulty.standard, label = "Standard", blurb = "The game as it is meant to be played: $25,000 to start.", startCash = Balance.START_CASH, penalties = 1, reputationLoss = 1, eventGap = 1 };
        public static readonly Def DEMANDING = new Def { id = Difficulty.demanding, label = "Demanding", blurb = "$20,000 to start, a quarter more in penalties, quicker to lose reputation, more incidents.", startCash = 20000, penalties = 1.25, reputationLoss = 1.25, eventGap = 0.8 };

        public static readonly Def[] ALL = { RELAXED, STANDARD, DEMANDING };

        public static Def Of(Difficulty? d) => d == Difficulty.relaxed ? RELAXED : d == Difficulty.demanding ? DEMANDING : STANDARD;

        /// <summary>The career's difficulty (Standard for one with none).</summary>
        public static Def Of(Progress p) => Of(p?.difficulty);
    }

    public static class SLOTTING
    {
        /// <summary>Demand halves every this many sim seconds (3.5 game hours).</summary>
        public const double halfLife = 3.5 * 60 * 6;
        /// <summary>Demand seeded at the start, spread over the products (≈ picks over one half-life).</summary>
        public const double seedTotal = 24;
        /// <summary>Share of all picks that makes a product class A, and A+B together.</summary>
        public const double aShare = 0.5;
        public const double bShare = 0.8;
        /// <summary>Gap between re-slot moves (sim seconds; 2 game minutes).</summary>
        public const double reslotCooldown = 12;
        /// <summary>A re-slot must change a pallet's handling cost by at least this many metres.</summary>
        public const double reslotMinGain = 8;
        /// <summary>Re-slot jobs wait behind all real work.</summary>
        public const double reslotPriority = 12;
    }

    public static class EVENTS
    {
        /// <summary>Sim seconds between decision events (randomised in this range).</summary>
        public const double minGap = 150;
        public const double maxGap = 260;
        public const double firstAfter = 170;
        public const double decisionTimeout = 45;
    }

    public static class SAVE
    {
        /// <summary>Slot 1; slots 2 and 3 add `.2` / `.3` (a save from before slots is slot 1).</summary>
        public const string key = "wareflow.save";
        public const string backupKey = "wareflow.save.backup";
        /// <summary>Separate careers kept side by side.</summary>
        public const int slots = 3;
        public const string settingsKey = "wareflow.settings";
        /// <summary>The player's profile (save/profile): one per computer, apart from the slots.</summary>
        public const string profileKey = "wareflow.profile";
        public const double autosaveSeconds = 30;
        /// <summary>
        /// 11: the parcel hub (10: the weather and its forecast; 9: inbound conveyors, the office's logistics coordinators
        /// and the shipments' logistics steps; 8: the site office and its roles; 7: staff traits and experience; 6: client
        /// contracts and the delay breakdown; 5: staff and shifts, the yard tractor, storage strategies).
        /// </summary>
        public const int version = 11;
    }
}
