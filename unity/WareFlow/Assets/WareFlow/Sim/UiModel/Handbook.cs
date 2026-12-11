using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Contracts;

namespace WareFlow.Sim.UiModel
{
    /// <summary>One page of the Handbook: its title, a line for the list, and its paragraphs.</summary>
    public sealed class HandbookTopic
    {
        public string id;
        public string title;
        /// <summary>One line under the title in the list.</summary>
        public string blurb;
        /// <summary>The page's paragraphs; one that starts with "## " is a small heading.</summary>
        public List<string> body = new List<string>();
    }

    /// <summary>
    /// The Handbook (round 5, new features): how each part of the business works, in plain words, from the first shift to
    /// the systems that came later (contracts and clients, the yard, stock, people, the fleet, money, growth, research,
    /// the trade league, accreditations, challenges, incidents and seasons). It opens beside the controls in the help
    /// (Hud.BuildHelp) and from the advisor's cards. Figures are read from the game's own configuration, so the pages say
    /// what the game does.
    /// </summary>
    public static class Handbook
    {
        static string Pct(double share) => $"{Js.S(JsMath.Round(share * 100))}%";

        /// <summary>A share to a tenth of a per cent (98.4%, 1.5%).</summary>
        static string Pct1(double share) => $"{Js.S(JsMath.Round(share * 1000) / 10)}%";

        static string Money(double v) => Format.FmtMoney(v);

        /// <summary>"4, 8 or 16": the overflow store's sends (Config.OVERFLOW.sizes).</summary>
        static string OverflowSizes()
        {
            var z = OVERFLOW.sizes;
            var parts = new List<string>();
            for (int i = 0; i < z.Length - 1; i++) parts.Add(Js.S(z[i]));
            return parts.Count > 0 ? $"{string.Join(", ", parts)} or {Js.S(z[z.Length - 1])}" : Js.S(z[0]);
        }

        static HandbookTopic T(string id, string title, string blurb, params string[] body) =>
            new HandbookTopic { id = id, title = title, blurb = blurb, body = new List<string>(body) };

        static List<HandbookTopic> topics;

        /// <summary>Every page, in the list's order.</summary>
        public static List<HandbookTopic> Topics => topics ??= Make();

        /// <summary>The page with this id, or the first.</summary>
        public static HandbookTopic ById(string id)
        {
            foreach (var t in Topics)
                if (t.id == id) return t;
            return Topics[0];
        }

        static List<HandbookTopic> Make() => new List<HandbookTopic>
        {
            T("start", "Getting started", "What the job is, and where everything is.",
                "You run a third-party warehouse: clients store their goods with you, their suppliers' trucks deliver, and their orders go out on other trucks. You are paid for every pallet in and out, and more for work done on time.",
                "The tabs along the top open each part of the business: Overview, Contracts, Stock, Staff, Upgrades, Performance, Goals, Dock schedule and Company. Click a truck, a forklift, a pallet or a person in the world for its panel. Space pauses; 1, 2, 3 and 4 set the speed.",
                "The yard runs itself on autopilot, but it runs better when you decide: which clients to sign, where to grow, who to hire and what to buy. The day closes at midnight with a report of what went well and what cost money.",
                $"The company starts with {Money(START_CASH)} and a reputation of {Js.S(START_REPUTATION)}. The bank lets the account run to {Money(-CREDIT_LIMIT)} overdrawn; past that the career ends, unless the rescue loan is switched on in Settings."),

            T("clients", "Clients and contracts", "Offers, terms, service levels and what clients remember.",
                $"Work comes from contracts. Offers arrive on the Contracts tab (up to {OFFERS.maxOpen} at a time), each with its deliveries and orders a day, its trucks, its time windows, its pay and the on-time share it expects. Check the busiest hour on its card before you sign: a contract the doors cannot handle makes everything late.",
                $"Sign as offered, strict (a {Pct(OFFER_TERMS.strictSla)} on-time share for more pay) or relaxed (a {Pct(OFFER_TERMS.relaxedSla)} share for {Pct(1 - OFFER_TERMS.relaxedPay)} less). You can ask for more pay once: the client may agree to {Pct(COUNTER.ask - 1)}, meet you half way, or say no and want an answer within the hour.",
                $"Each client judges its last {SLA.window} shipments. Below its share it warns you; still below after {SLA.grace} more, it walks out, costs {Js.S(-SLA.terminatedRep)} reputation and stays away for {Js.S(STANDING.awayDaysWalked)} days. Clients remember: every term seen out on target makes their next offers pay {Pct(STANDING.loyalPay)} more, and every time you lost them, {Pct(STANDING.lostPay)} less.",
                $"A happy client offers to renew {Js.S(RENEWAL.lead / 60)} hours before its term ends. From day {Volume.VOLUME.firstDay} a well-served client may ask to send more work: take it, ask {Pct(Volume.VOLUME.betterRate - 1)} more a pallet, or let it pass. Make your most important clients key accounts and their work goes first (one, plus one per account manager in the office, up to {KeyAccounts.KEY.max})."),

            T("yard", "Docks and the yard", "Booked slots, the dock routine, detention and the schedule.",
                "Trucks are booked in slots. At the gate the clerk checks each one in; the yard then sends it to a free door, or to a staging bay to wait. A truck kept waiting past its slot bills detention, and an order that leaves late costs a penalty and reputation.",
                $"At the door the wheel is chocked and the dock leveller lowered before work starts ({Js.S(Operations.DOCK_LOCK.inChecker)} minutes with a dock checker, {Js.S(Operations.DOCK_LOCK.inAlone)} without), and once the last pallet is on or off the truck is let go. The bookings allow for it.",
                "The Dock schedule tab shows each door's day: move a booked arrival a little earlier or later to spread the evening rush, ask clients for off-peak deliveries for a small discount, and see where the queue will form before it does.",
                "Upgrades add doors, a better yard surface and a yard tractor; the operations software plans the yard and the dispatch better than the basic autopilot."),

            T("stock", "Stock and storage", "Racks, the cold room, the hazard cage, counts, racking damage, slow stock.",
                "Deliveries are unloaded, scanned and put away in the racks; orders are picked from them to the outbound staging lanes and loaded. A warehouse over about 90% full slows every put-away, and a full one stops unloading.",
                $"Frozen goods need a cold room. Out of the freezer they have {Js.S(Operations.COLD_CHAIN.minutes)} minutes before the product is probed and part written off ({Money(Operations.COLD_CHAIN.claim)} and reputation), so frozen work goes first and a frozen order is picked only when its truck is on its way. Hazardous goods live in the hazard cage.",
                $"Stock a client stops ordering takes up racks. A product with {SlowStock.SLOW.minPallets} or more pallets sitting a day unordered can be sent back to its client (Stock tab, Slow stock), keeping {SlowStock.SLOW.keep}; stock left by a client who has gone goes back by itself.",
                $"Each delivery comes with an advice note saying what every pallet holds, and now and then a pallet is a few units short or over. A dock checker at the door (or the sorter at the sort scan) counts it, so the records stay right and the supplier makes it good; with nobody counting it is signed for unchecked. In quiet moments the system books cycle counts (up to {StockControl.COUNT.perHour} an hour), and a pallet flagged by an inventory mismatch is recounted at once and held back from orders. Stock tab → Stock control shows the share of pallets whose records match: real warehouses manage about {Pct1(StockControl.ACCURACY.median)}, the best {Pct1(StockControl.ACCURACY.bestInClass)}.",
                $"A pallet whose records say more than it holds goes out short, and the customer claims the missing units and {Money(StockControl.SHORT_SHIP.feePerPallet)} a pallet. At a site that sorts, a retail client's delivery is now and then its customers' returns: the sorter grades each pallet, taking {(StockControl.RETURNS.gradeFactor == 2 ? "twice" : Js.S(StockControl.RETURNS.gradeFactor) + " times")} a scan's time, and the client pays {Money(StockControl.RETURNS.fee)} a pallet.",
                "In a building with racks a forklift may knock an upright now and then. Green damage is recorded; an amber bay is not refilled until the racking contractor's routine visit; a red bay is unloaded at once, and a card asks whether to call the contractor out or wait for the visit. The morning rack walk finds the knocks nobody reported, and a red bay left loaded may come down. Safety training makes knocks rarer and drivers likelier to report them.",
                "Storage strategy decides where put-aways go: fast movers near the doors cut the forklifts' driving."),

            T("people", "People and shifts", "Crews, breaks, pay, courses and safety.",
                $"Each shift has its operators, dock checkers, gate clerks and sorters (Staff tab). Everyone working more than six hours gets a {Js.S(Operations.BREAKS.minutes)}-minute break, taken in turns so the floor never stops; the small hours ({Js.S(Operations.SMALL_HOURS.from)}:00 to {Js.S(Operations.SMALL_HOURS.to)}:00) are a little slower.",
                $"Pay can be set below the market (a tenth off, more sick calls, weaker welfare), at it, or above it (a tenth more, fewer sick calls, new hires with some experience). A pallet bonus of {Money(Pay.BONUS.perPallet)} a pallet makes a crew {Pct(Pay.BONUS.pace - 1)} quicker, and a little less careful.",
                $"Courses teach a person a second strength; Experts are worth keeping, and strain shows on their panel before they think of leaving: a rest day or a raise keeps them. Make a Skilled or Expert person the lead of their shift for {Money(Leads.LEADS.pay)} an hour more: their crew works {Pct(Leads.LEADS.pace - 1)} faster and keeps to the walkways while they are at work, and a lead is not worn down. With start-of-shift briefings on, each lead briefs their crew at the board in the break area before the shift: the crew comes in {Js.S(Briefings.BRIEFING.minutes)} minutes early, then works another {Pct(Briefings.BRIEFING.pace - 1)} faster and keeps to the walkways. The Staff tab's Absence and wellbeing board shows who is away, booked off or leaving and which Experts are wearing down; a rest day given early eases them before they think of leaving.",
                "The site office (Upgrades → Site) takes the operations manager, logistics coordinators, accountants, IT technicians and account managers, and with both floors a people office for an HR advisor (fewer sick calls and resignations, posts filled sooner, Experts eased on a shift with nothing wrong) and a health and safety advisor (fewer near misses and fewer of them ending in an accident). The office keeps a day of its own: a morning meeting, coffee, lunch in the kitchenette, a courier with the post, candidates for the posts being recruited, and the auditor on an audit's day.",
                $"Forklifts and people on foot share the floor. Near misses come before accidents; pedestrian barriers and safety training (Upgrades → Site) keep them apart. An accident costs a claim of {Money(SAFETY.claim)}, reputation and the person's shift."),

            T("fleet", "Forklifts and energy", "Charging, the energy contract, checks, services and hire.",
                "Forklifts run on batteries and go to a charger when they run low. Faster chargers, bigger batteries and quicker forklifts are upgrades.",
                $"On a time-of-use energy contract power costs {Pct(Energy.ENERGY.night)} of the flat rate overnight and {Pct(Energy.ENERGY.peak)} from {Js.S(Energy.ENERGY.peakFrom)}:00 to {Js.S(Energy.ENERGY.peakTo)}:00. It pays only if the charging moves to the night: set the charging rule to top up overnight and keep off the chargers at the peak.",
                $"The first operator aboard each shift walks round the forklift ({Js.S(Operations.PRE_USE.minutes)} minutes); a worn part found then is fixed there and then, not in the middle of the evening rush. A service at night catches faults before they stop a forklift.",
                $"Short of forklifts for a busy spell? Hire one for {Money(Hire.HIRE.perDay)} a day (up to {Hire.HIRE.max}), serviced by the hire company."),

            // round 7: the gameplay feature enhancements (Config/Gameplay7)
            T("tight", "When work runs tight", "Later times, back orders, an express door, reorder levels and forklift roles.",
                "Late and short orders cost the most: a late penalty, reputation, and a client judging its service. These tools deal with them before they happen.",
                "## Asking for more time",
                $"When an order will miss its time, its panel offers to ring the customer for a later one: {Js.S(PROMISE.minutes[0])} minutes for {Pct(PROMISE.discount[0])} off the order, or an hour for {Pct(PROMISE.discount[1])} ({(PROMISE.expressFactor == 2 ? "twice" : Js.S(PROMISE.expressFactor) + " times")} as much on an express order). Made, the order counts as on time for its client, without the on-time bonus and with half the reputation; missed, it is late anyway and the discount stands. A rush order cannot wait, a client already unhappy with the service will not agree, and none agrees more than {Js.S(PROMISE.perClientDay)} a day.",
                "## Back orders",
                $"A client card's Back orders switch decides what happens to an order that has to leave short. Off, what is missing is dropped. On, the order still leaves at its time, and the pallets it went without follow as a new order on a second truck ({Money(BACK_ORDER.fee)}) once the stock is in, paid for when they arrive. The short order then costs half the reputation, and the client judges it on its time alone.",
                "## An express door",
                $"A door that loads orders can be kept for express and rush orders and the trucks you prioritise (its panel). They get it before any other door and their orders are staged at it; other trucks use it last, and not at all while one of those is in the yard or due within {Js.S(EXPRESS_DOOR.lookaheadMinutes)} minutes, unless {EXPRESS_DOOR.openToQueue} or more trucks are queueing for a door. It takes a site with {EXPRESS_DOOR.minDoors} or more doors that load orders, and pays where express work is plentiful.",
                "## Reorder levels",
                $"On the Stock tab every product of goods kept here can have a reorder level (mail and parcels flow through to their vans). Whenever fewer pallets than that are free in storage and no delivery of it is coming, the site books one from the client's supplier, in about {Js.S(REORDER_LEVEL.etaMinutes)} minutes for {Money(REORDER_LEVEL.fee)}; suppliers deliver in the day, so one due between {Js.S(REORDER_LEVEL.nightFrom)}:00 and {Js.S(REORDER_LEVEL.nightTo)}:00 comes at {Js.S(REORDER_LEVEL.nightTo)}:00; at most {REORDER_LEVEL.perDay} are booked a day, and none while trucks queue for a door. The expedited reorder is quicker and dearer.",
                "## Forklift roles",
                "A forklift on goods in only unloads, puts away, moves stock and counts; one on goods out only picks and loads, so an evening's loading never waits behind a delivery's put-away. Leave at least one forklift on each side, or on any work: the panel and Needs attention say when a side has none."),

            // round 8: the gameplay feature enhancements (Config/Gameplay8)
            T("spot", "Spot work and the overflow store", "One-off jobs to take or leave, and somewhere to put stock when the racks are full.",
                "Contracts fill most of a day, but rarely all of it. Spot work sells the spare doors and racks; the overflow store buys racks back when they run out.",
                "## Spot work",
                $"Switch it on in the Contracts tab and a one-off job is offered every hour or two, open for a while: take the ones you have room for. An urgent order is a client's extra express order from the stock here; more on an order adds a few pallets to one of a client's orders before its loading starts; a through load is an outside firm's pallets in and out again the same day; storage keeps an outside firm's pallets for {Js.S(SPOT.storageDays[0])} or {Js.S(SPOT.storageDays[1])} days, at {Money(SPOT.storagePerPalletDay)} a pallet a day as well as the handling. They pay over the contract rates, and work in the night (from {((int)SPOT.nightFrom).ToString("00")}:00 to {((int)SPOT.nightTo).ToString("00")}:00) pays {Pct(SPOT.nightPay - 1)} more.",
                "Taken, a job books its trucks at their times and pays as its work is done. Late or short, it costs as any late work does: penalties, reputation, and the job counts as missed. An outside firm's goods are a product no client here keeps, so no other order takes them; they need rack room, and a job is only offered while there is some.",
                "An urgent order or more on an order cannot be taken while orders here are running late already, while the Dock schedule's forecast has no door free in time for its truck, or while the forklifts have more work due before it than they can do: its card says why, and it may be taken once the work is through.",
                "## The overflow store",
                $"When the racks fill, deliveries cannot unload and the yard backs up. The Stock tab can send free pallets of a product to {OVERFLOW.store}, {Js.S(OVERFLOW.transitMinutes)} minutes up the road ({OverflowSizes()} at a time; up to {Js.S(OVERFLOW.capacity)} pallets a site). A trip either way costs {Money(OVERFLOW.tripFee)} and {Money(OVERFLOW.perPallet)} a pallet, each pallet there pays {Money(OVERFLOW.perPalletNight)} a night, and a call-back takes about {Js.S(OVERFLOW.recallMinutes)} minutes to arrive. Its trucks are picked after every client's work and wait at no deadline.",
                "With the automatic call-back on, a product an order is short of comes back from the store by itself when nothing else is bringing it. Send the slow movers, not what the evening's orders will want. A product no client here keeps any more goes back to its owner from the store.",
                $"The store pays for stock the orders leave alone for days. A pallet sent and wanted again costs two trips, two visits to a door and four forklift moves, and the order it comes back for waits for it. So each product keeps {Js.S(COVER_HOURS)} hours of its clients' orders, and its reorder level, free in the racks, and none goes while an order is short of it. A trip either way is a load of the biggest truck the site takes, and a call-back brings no more than the racks have room for. A reorder level calls its product back from the store before it buys more."),

            T("money", "Money", "The books, the bank, and what costs what.",
                "Every pallet in and out is paid at the contract's rates, with a bonus for work on time; late work costs penalties, waiting trucks cost detention, and damaged goods cost claims. Wages, running costs and energy come off every hour. Performance → Finances adds it all up.",
                $"A classic career is paid as each truck is done. A career that keeps the real books invoices its clients each midnight and is paid on their terms (some pay late, and a client can fail); the bank advances {Pct(Business.BANK.advance)} of the invoices not yet due and charges {Pct(Business.BANK.rate)} a year on an overdrawn balance; rent, rates and insurance are paid a month ahead and payroll at midnight. The Company tab keeps the month's accounts.",
                $"On the real books a client's contract allows {Pct1(StockControl.ALLOWANCE.share)} of its goods received to go missing; losses past that come off its invoice at the month's end. Corporation tax is {Pct(StockControl.TAX.rate)} of each month's taxable profit, with investment deducted in full and losses carried forward, set aside and paid in January, April, July and October. An injured worker's claim or a racking collapse costs the company the {Money(StockControl.INSURANCE.excess)} excess: the insurer pays the rest, and next month's premium rises with it.",
                "Upgrades, research and new sites are investments: paid once, kept for good."),

            T("growth", "Growing the company", "Levels, perks, warehouse sizes, new sites and upgrades.",
                "Shipments earn experience, most of all on time. Each network level brings bigger contracts and new kinds of goods: electronics and machine parts at level 2, frozen food at level 3, hazardous goods at level 4.",
                "A small unit takes only vans. With the level and reputation for it, grow it into a warehouse for lorries, then a distribution centre for artics (Upgrades → Warehouse size). New sites open with the network level: Riverside Hub, Eastport Cold Chain and the Regional Distribution Center, each with its own trade.",
                $"Six levels follow the Regional Distribution Center, to the hall of fame at level {Levels.LEVELS.Count}: national contracts at level {Contracts.NATIONAL_LEVEL}, the Premier Logistics League at level {League.DIVISIONS[League.DIVISIONS.Length - 1].fromLevel}, a second company focus at level {Research.SECOND_FOCUS_LEVEL}, four offers open at a time at level {Contracts.FOUR_OFFERS_LEVEL} and flagship contracts at level {Contracts.FLAGSHIP_LEVEL} (distribution centres only). The Goals tab shows every level and what it opens.",
                $"Every level from 2 brings a perk point. Spend it on the Goals tab's perk board: {Perks.ALL.Count} perks in three rows, the second opening at level {Perks.ROW_LEVELS[1]} and the top one at level {Perks.ROW_LEVELS[2]}. A perk is for good and works at every site, and with one point a level the company takes {Perks.Points(Levels.LEVELS.Count)} of them, so choose what it should be known for.",
                $"Past level {Levels.LEVELS.Count} every {Format.FmtInt(Levels.STAR_XP)} XP is a hall of fame star: {Pct1(Levels.STAR_PRIZE_SHARE)} of the last month's revenue to the company (at least {Money(Levels.STAR_PRIZE_MIN)}), and for the first {Perks.STAR_POINTS} a perk point, enough to take every perk on the board.",
                "## The board",
                $"From the career's second month (day {League.FirstDay(Board.FIRST_MONTH)}) the company's board meets as each month of the site calendar begins and sets three targets: one for the volume of work (shipments, profit or XP, in turn), one for its service (on time, reputation, clean books or safety) and one for growth (new clients, daily targets, research or investment). Each asks about {Js.S(JsMath.Round((Board.GROW - 1) * 100))}% more than the month before managed and pays {Pct1(Board.REWARD_SHARE)} of that month's revenue and {Pct(Board.XP_REWARD_SHARE)} of its XP the moment it is met; on time, clean books and safety are judged when the month is over. All three in one month bring the board's bonus of as much again. The Goals tab keeps the month's targets and the board's verdict on every month.",
                $"Goals on the Goals tab pay for reaching each step, and the achievements keep the record. At network level {Goals.NATION_LEVEL} a fourth chapter of goals opens, {Goals.NATION_CHAPTER}: {Goals.NATION.Count} goals for the national stage, from the first national contract to the hall of fame."),

            T("research", "Research programme", "Long-term projects, one at a time, for every site.",
                "The Company tab's research programme has fifteen projects in four tiers that open with the network level. One runs at a time for the whole company: it is paid when it starts and finished after its game hours, and its effect works at every site for good.",
                $"Tier 3 is the company's focus: only one of the three can be researched (express work, quality, or lean handling), and each has its own follow-on at tier 4. The choice shapes the late game; from network level {Research.SECOND_FOCUS_LEVEL} the company can take a second focus, never a third.",
                "TAPA facility security needs the gate cameras project first."),

            T("league", "Trade league and awards", "Rival firms, monthly tables, prizes and trophies.",
                $"Every month of the site calendar (seven game days) the company is ranked against four rival firms in its division: {Js.S(50)} points for the share of shipments on time, 25 for reputation, 10 for safety and 15 for volume. The top three are paid; a win is a trophy.",
                $"After every third month the trade's awards go to the best of the quarter: operator of the quarter, on time, safety and most improved. The division follows the network level, so growing means stronger rivals and bigger prizes. The company needs {League.MIN_SHIPMENTS} shipments in a month to be ranked."),

            T("accreditation", "Accreditations and audits", "Certificates that win specialist clients and better pay.",
                "Real warehouses hold certificates to win work in particular trades. Each is earned site by site in an audit (Company tab): book it and pay the certification body's fee, and the auditor spends a working day on the floor the next morning. Book it unannounced and they come on one of the next three days without warning; a pass earns a \"+\" grade and more reputation.",
                $"The auditor writes down what they see. An accident is always a major finding; a frozen pallet out too long is major for the food and medicines standards, and stock losses for TAPA. Near misses, over-full racks, and late, short or damaged loads are minor. With too few shipments in the day they read the day before's records too. Grades run from AA (a clean day) to D; {Accreditation.FAIL_MAJORS} major findings, or too many minor ones, fail the audit.",
                $"A certificate runs {Js.S(Accreditation.VALID_DAYS)} days ({Js.S(Accreditation.VALID_DAYS_D)} after a D). Book the renewal in its last {Js.S(Accreditation.RENEW_FROM_DAYS)} days and the new term runs on from the old one's end; let it lapse and its specialist client will not renew there. A failed audit withdraws the certificate.",
                "## The five schemes",
                $"ISO 9001 (level 1): quality management, the base the food and medicines standards build on. Opens Castlegate Motors (car parts). BRCGS Storage & Distribution (level 2, needs ISO 9001): the food trade's standard. Opens Crestwood Confectionery. TAPA FSR (level 2, needs the gate cameras research): security for high-value goods. Opens Apex Mobile (smartphones). GDP (level 3, needs ISO 9001 and a cold room): Good Distribution Practice for medicines. Opens Meridian Pharma (frozen vaccines). ADR (level 4, needs a hazard cage and safety training): dangerous goods. Opens Voltcell Energy (lithium batteries).",
                $"A specialist client pays {Pct(Accreditation.SPECIALIST_PAY - 1)} over the usual rates and works only with certified sites. Each scheme also makes its trades' offers pay more at the certified site."),

            T("challenges", "Challenges", "Short careers with three stars to earn.",
                "Challenges (title screen) start in a set situation with a clock: win back a depot's name, make a hub pay, survive a peak, run a site through its audit, take on the national and flagship contracts. Each has three stars on one measure; stars earned open the harder ones, and the best result is kept on this computer.",
                "A challenge plays in a save of its own, never in a career slot, and earns no goals, daily targets, achievements, league places or perks."),

            T("events", "Incidents, weather and seasons", "What can go wrong, and what comes every year.",
                "Incidents come as cards with a choice: a breakdown, a rush order, a damaged pallet, a traffic hold-up. Some can be seen coming: a sick call before a shift, works at a dock door, a limit on the power supply; the card comes in time to plan round it.",
                "The weather is planned a day ahead: rain, fog and snow slow the yard and the docks, and a heatwave drains batteries. Some achievements count work done in each.",
                $"Peak season comes every year, {Peak.PEAK.days} days of it: carriers book more trucks and every pallet pays more. Agency crews can be hired for it, and its report grades the company A to E."),
        };
    }
}
