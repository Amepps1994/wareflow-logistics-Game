using System.Collections.Generic;

namespace WareFlow.Sim.Config
{
    public sealed class ResearchDef
    {
        public string id;
        /// <summary>1-4: the network level that opens it.</summary>
        public int tier;
        public string title;
        /// <summary>What the company does, in a sentence.</summary>
        public string blurb;
        /// <summary>What it changes, in a sentence with its figure (shown on the card and in the notice when it is done).</summary>
        public string effect;
        public double cost;
        /// <summary>Game hours it takes once started.</summary>
        public double hours;
        /// <summary>One of the company focuses (tier 3): the company can research only one of them.</summary>
        public bool focus;
        /// <summary>A project that must be finished first (a focus's follow-on), or null.</summary>
        public string needs;
    }

    /// <summary>
    /// The research programme (round 3, new game elements): projects the company pays for and waits on, one at a time, whose
    /// effects are permanent at every site. Four tiers open with the network levels; the third is the company's focus,
    /// one of three, and each focus has a follow-on at the top tier, so the choice shapes the late game (the tech trees
    /// of management games, where an exclusive branch makes the first pick matter). Every effect is a single figure on
    /// something the simulation already does (Systems/ResearchSystem applies them), and nothing changes until a project
    /// is finished, so a career that never researches plays exactly as before.
    /// </summary>
    public static class Research
    {
        /// <summary>Each tier's heading (tier 1 first).</summary>
        public static readonly string[] TIERS = { "Basics", "Systems", "Company focus", "Mastery" };

        // the figures each project changes (Systems/ResearchSystem)
        public const double WRAP_DAMAGED = 0.5;
        public const double MAINTENANCE_BREAKDOWN = 0.6;
        public const double GATE_CHECK_IN = 0.75;
        public const double SCANNERS_PACE = 0.8;
        public const double DOCK_LIGHTS_DOCKING = 1.15;
        public const double PORTAL_DETENTION = 0.7;
        public const double ETA_LATE_REPUTATION = 0.75;
        public const double NEAR_MISS_ACCIDENTS = 0.7;
        public const double EXPRESS_PAY = 1.15;
        public const double QUALITY_ON_TIME_BONUS = 1.5;
        public const double LEAN_HANDLING = 0.94;
        public const double SAME_DAY_RUSH = 1.5;
        public const double GUARANTEE_ON_TIME_REPUTATION = 1.25;
        public const double YARD_PLANNING_CHECK_IN = 0.75;
        public const double YARD_PLANNING_DOCKING = 1.15;
        /// <summary>The all-weather yard keeps this share of the weather's slow-down.</summary>
        public const double ALL_WEATHER_KEEPS = 0.5;

        /// <summary>
        /// Round 7, the national stage (Config/Levels): from this network level the company can research a second company
        /// focus, and so its follow-on too. Never a third.
        /// </summary>
        public const int SECOND_FOCUS_LEVEL = 7;

        static ResearchDef P(string id, int tier, string title, string blurb, string effect, double cost, double hours, bool focus = false, string needs = null) =>
            new ResearchDef { id = id, tier = tier, title = title, blurb = blurb, effect = effect, cost = cost, hours = hours, focus = focus, needs = needs };

        public static readonly List<ResearchDef> PROJECTS = new List<ResearchDef>
        {
            // tier 1: network level 1
            P("wrap", 1, "Stretch-wrap standards", "A wrapping spec and a check at the door for every pallet that comes in.", "Damaged pallets turn up half as often.", 4000, 5),
            P("maintenance", 1, "Planned maintenance", "Service sheets and a parts stock for the fleet, so faults are found before they stop a forklift.", "Forklift breakdowns come 40% less often.", 5000, 6),
            P("gate-cameras", 1, "Gate number-plate cameras", "Cameras read each truck's plate and match it to its booking before it reaches the barrier.", "Trucks check in at the gate 25% quicker.", 5000, 6),
            // tier 2: network level 2
            P("scanners", 2, "Handheld scanners", "Rugged scanners on every forklift and at every door, linked to the stock system.", "Scans and paperwork are 20% quicker.", 9000, 8),
            P("dock-lights", 2, "Dock guidance lights", "Red and green lights and wheel guides at every door, so drivers back on in one go.", "Trucks reverse onto the docks 15% quicker.", 10000, 8),
            P("booking-portal", 2, "Carrier booking portal", "Carriers see your doors' free times and book their slots online.", "Detention charges are 30% lower.", 11000, 10),
            P("eta-alerts", 2, "Customer ETA alerts", "Clients get a message the moment a load is running late, with its new time.", "A late shipment costs 25% less reputation.", 12000, 10),
            P("near-miss", 2, "Near-miss reporting", "Every close call is logged and walked through at the next shift briefing.", "Accidents are 30% rarer.", 12000, 10),
            // tier 3: network level 3, one focus only
            P("focus-express", 3, "Express desk", "A desk that sells and plans time-critical loads: the company becomes the one to call when it has to be there today.", "Express and rush orders pay 15% more.", 20000, 12, true),
            P("focus-quality", 3, "Quality assurance", "Audited processes and a quality team that signs off every load: the company sells on getting it right.", "The on-time bonus is half as big again (18% instead of 12%).", 20000, 12, true),
            P("focus-lean", 3, "Lean handling", "Standard work, shorter paths and the right tool at every step: the company sells on cost and speed.", "Picks, drops and fork moves are 6% quicker.", 20000, 12, true),
            // tier 4: network level 4; a follow-on for each focus, and one for everyone
            P("same-day", 4, "Same-day network", "Express vans on standby and a promise to every client: call by noon, there by evening.", "Rush order requests come 50% more often.", 32000, 16, false, "focus-express"),
            P("guarantee", 4, "Service guarantee", "On time or the client's money back, written into every contract.", "On-time shipments build reputation 25% faster.", 32000, 16, false, "focus-quality"),
            P("yard-planning", 4, "Yard planning system", "Every truck has a door and a time before it leaves the depot.", "Check-in 25% quicker and trucks reverse onto the docks 15% quicker.", 32000, 16, false, "focus-lean"),
            P("all-weather", 4, "All-weather yard", "Canopies over the doors, heated ramps and gritters on call.", "Rain, fog and snow slow the yard, the docks and people outdoors half as much.", 38000, 16),
        };

        static readonly Dictionary<string, ResearchDef> BY_ID = Index();

        static Dictionary<string, ResearchDef> Index()
        {
            var o = new Dictionary<string, ResearchDef>();
            foreach (var p in PROJECTS) o[p.id] = p;
            return o;
        }

        /// <summary>The project with this id, or null.</summary>
        public static ResearchDef ById(string id) => id != null && BY_ID.TryGetValue(id, out var d) ? d : null;
    }
}
