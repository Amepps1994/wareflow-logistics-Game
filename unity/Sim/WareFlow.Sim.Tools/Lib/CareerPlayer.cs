using System;
using System.Collections.Generic;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Tools
{
    public enum PlayerPolicy { grow, save, expand, hybrid }

    public sealed class PlayerOptions
    {
        /// <summary>Rush-hour workload limit for new contracts (as the Contracts tab shows it).</summary>
        public double maxLoad;
        /// <summary>Answer each event with its first option when the cash allows (otherwise every event takes its default).</summary>
        public bool decide;
        public PlayerPolicy policy;
        /// <summary>Buy nothing (no forklift, dock, rack space, size or speed): a fixed site, as the suite's Regional runs have.</summary>
        public bool fixedFleet;
    }

    /// <summary>
    /// The career check's simple player (the original scripts/lib/careerPlayer.ts), shared by the career check, the
    /// multi-day suite and the workload audit so all play by the same rules. Every ten game minutes it accepts the most
    /// valuable offer that keeps the estimated rush-hour workload under a limit (and every renewal that does), and buys a
    /// forklift, a dock or rack space when the load calls for it and the cash allows, and grows the warehouse as soon as
    /// it may and can afford it with some cash to spare. Events take their defaults, or with `decide` their first option
    /// when the cash allows.
    ///
    /// Policies: `grow` (the first site only), `save` (from the level that opens the second site, buy nothing more bar
    /// rack space until the cash to open it is there), `expand` (as `save`, then open it and run both sites by the same
    /// rules) and `hybrid` (grow the first warehouse out of the van unit first, then as `expand`).
    /// </summary>
    public sealed class CareerPlayer
    {
        /// <summary>What the forecast-guided player buys for each limit the Contracts tab names.</summary>
        static readonly Dictionary<CapacityId, UpgradeId> REMEDY = new Dictionary<CapacityId, UpgradeId>
        {
            [CapacityId.forklifts] = UpgradeId.buyForklift,
            [CapacityId.docks] = UpgradeId.extraDock,
            [CapacityId.doorLanes] = UpgradeId.extraDock,
            [CapacityId.sorting] = UpgradeId.forkliftSpeed,
            [CapacityId.sorters] = UpgradeId.automatedSorting,
            [CapacityId.charging] = UpgradeId.fastCharger,
            [CapacityId.storage] = UpgradeId.expandedStorage,
        };

        /// <summary>Game ticks between the player's rounds of decisions (ten game minutes).</summary>
        public const int DECIDE_EVERY = 10 * 6 * 30;

        public readonly SiteDef second = Sites.SITES.Find(x => x.openCost > 0);
        /// <summary>When the second site became affordable, and when it opened (sim seconds), or null.</summary>
        public double? affordAt;
        public double? openedAt;
        public int accepted, renewed, declined;
        public readonly List<string> bought = new List<string>();
        /// <summary>Cash spent on upgrades, warehouse sizes and sites.</summary>
        public double capitalSpent;
        /// <summary>When the first contract was signed (sim seconds).</summary>
        public double? firstContract;
        /// <summary>The site being decided for is getting ready for an auditor or has one on the floor (Decide).</summary>
        bool audit;
        /// <summary>Play by the capacity forecast instead of the 1.12 estimate (`--player=forecast`).</summary>
        public bool useForecast;
        /// <summary>What it did since the caller last emptied this, as report lines.</summary>
        public readonly List<string> log = new List<string>();

        public readonly PlayerOptions opts;
        public readonly Simulation home;
        public readonly Network net;
        readonly Dictionary<Simulation, GameCommands> commands = new Dictionary<Simulation, GameCommands>();
        /// <summary>The site it is deciding for (the first, unless a round of decisions is going round the sites).</summary>
        Simulation sim;
        GameCommands cmd;
        readonly bool hybrid;
        readonly bool expand;
        readonly bool saveForSite;

        public CareerPlayer(PlayerOptions opts, Simulation home, Network net)
        {
            this.opts = opts;
            this.home = home;
            this.net = net;
            hybrid = opts.policy == PlayerPolicy.hybrid;
            expand = opts.policy == PlayerPolicy.expand || hybrid;
            saveForSite = opts.policy == PlayerPolicy.save || expand;
            sim = home;
            cmd = CommandsFor(home);
        }

        public GameCommands CommandsFor(Simulation x)
        {
            if (!commands.TryGetValue(x, out var c)) commands[x] = c = new GameCommands(x);
            return c;
        }

        /// <summary>Every open site, in network order.</summary>
        public List<Simulation> Sims()
        {
            if (net == null) return new List<Simulation> { home };
            var o = new List<Simulation>();
            foreach (var id in net.Order()) o.Add(net.sites[id]);
            return o;
        }

        GameState S() => sim.state;

        /// <summary>After a command, the company's cash (and reputation) is shared with every site, as the game's own command runner does.</summary>
        void Share(Simulation x) => net?.Spread(x.state);

        static string Clock(double t) => Format.ClockString(t);

        /// <summary>Answer or let lapse every open event (call each tick).</summary>
        public void HandleEvents()
        {
            foreach (var x in Sims())
            {
                // by index, as JavaScript walks an array it may change underneath
                var events = x.state.events;
                for (int k = 0; k < events.Count; k++)
                {
                    var ev = events[k];
                    if (ev.resolved) continue;
                    var primary = ev.options.FindFirst(o => o.tone == OptionTone.primary);
                    if (opts.decide && primary != null && x.state.economy.cash - (primary.cost ?? 0) > 4000 && CommandsFor(x).ResolveEvent(ev.id, primary.id).ok)
                    {
                        Share(x);
                        continue;
                    }
                    ev.expiresAt = x.state.time;
                }
            }
        }

        /// <summary>Note when the second site comes within reach (call each tick, after HandleEvents).</summary>
        public void CheckAfford()
        {
            var s = home.state;
            if (affordAt == null && s.progress.level >= second.unlockLevel && s.economy.cash >= second.openCost && s.reputation >= second.minReputation)
            {
                affordAt = s.time;
                log.Add($"  {Clock(s.time)} d{s.day} could open {second.name} (${Js.S(second.openCost)}) from here");
            }
        }

        /// <summary>Expanding: open the second site as soon as the cash is there with a cushion for wages (call each tick).</summary>
        public void MaybeOpen(int i)
        {
            var s = home.state;
            if (!expand || net == null || openedAt != null || affordAt == null || s.economy.cash < second.openCost + 4000 || i % 300 != 0) return;
            if (hybrid && (home.state.building?.size ?? 99) < 2) return;
            var r = net.OpenSite(second.id);
            if (r.ok)
            {
                capitalSpent += second.openCost;
                openedAt = s.time;
                bought.Add($"open {second.name}@d{s.day} {Clock(s.time)}");
                log.Add($"  {Clock(s.time)} d{s.day} opened {second.name} (${Js.S(second.openCost)})");
            }
            else if (i % (300 * 60) == 0) log.Add($"  {Clock(s.time)} d{s.day} cannot open {second.name} yet: {r.message}");
        }

        /// <summary>
        /// Every ten game minutes: the same rules at every open site (call each tick). From the evening before an announced
        /// audit until the auditor leaves, a site takes on no new client and buys nothing but rack space, as the game's eve
        /// notice asks (renewals go on); an announced audit is prepared for with pedestrian barriers and safety training. Audit
        /// 2.10 found this player signing and buying all through Audit day, and taking accidents for want of either.
        /// </summary>
        public void Decide(int i)
        {
            if (i % DECIDE_EVERY != 0) return;
            foreach (var x in Sims())
            {
                sim = x;
                cmd = CommandsFor(x);
                audit = AccreditationSystem.Watched(x.state.progress, x.state.siteId, x.state.time) != null;
                DecideOffers();
                DecideUpgrades();
            }
            audit = false;
            sim = home;
            cmd = CommandsFor(home);
        }

        /// <summary>Workload if `terms` replaced the terms of contract `id` (a renewal), or were added.</summary>
        double LoadWith(ContractTerms terms, string replaces, List<string> skus = null)
        {
            if (useForecast)
            {
                var f = CapacityForecast.Forecast(S(), replaces != null
                    ? new ForecastChange { replace = new ForecastReplace { contractId = replaces, terms = terms } }
                    : new ForecastChange { add = new ForecastAdd { terms = terms, skus = skus ?? new List<string>() } });
                return f.overall ?? 0;
            }
            var c = replaces != null ? S().contracts.active[replaces] : null;
            if (c == null) return ContractSystem.WorkloadOf(S(), terms).peak;
            var old = c.terms;
            c.terms = terms;
            try
            {
                return ContractSystem.WorkloadOf(S()).peak;
            }
            finally
            {
                c.terms = old;
            }
        }

        /// <summary>Forklift and dock load with `terms` added and `forklifts`/`docks` more of each.</summary>
        (double fl, double dk) LoadIfBought(ContractTerms terms, int forklifts, int docks)
        {
            var w = ContractSystem.WorkloadOf(S(), terms);
            int n = S().forklifts.Count;
            var fx = Sites.EffectiveFixtures(S());
            int d = fx.docks + fx.inDocks;
            return ((w.peakForklifts * JsMath.Pow(n, Contracts.WORKLOAD.fleetExponent)) / JsMath.Pow(n + forklifts, Contracts.WORKLOAD.fleetExponent), (w.peakDocks * d) / (d + docks));
        }

        /// <summary>The door to buy for a door shortage: at a hub the kind that is the tighter; the classic building's dock is open to both.</summary>
        UpgradeId DoorUpgrade(ContractTerms terms = null)
        {
            var s = S();
            if (s.building?.hub != true) return UpgradeId.extraDock;
            if (useForecast) return CapacityForecast.DoorRemedy(s, CapacityForecast.Forecast(s, terms != null ? new ForecastChange { add = new ForecastAdd { terms = terms } } : null).dimensions.FindFirst(x => x.id == CapacityId.docks));
            var w = ContractSystem.WorkloadOf(s, terms);
            return w.docksIn >= w.docksOut && Sites.CanBuyUpgrade(s, UpgradeId.inboundDock) ? UpgradeId.inboundDock : UpgradeId.extraDock;
        }

        static readonly (int f, int d)[] ROOM = { (1, 0), (0, 1), (1, 1) };

        /// <summary>Upgrades that would make room for an offer (at most one forklift and one dock), if they are affordable.</summary>
        List<UpgradeId> RoomFor(ContractTerms terms, List<string> skus = null)
        {
            if (useForecast) return ForecastRoomFor(terms, skus ?? new List<string>());
            foreach (var (f, d) in ROOM)
            {
                var l = LoadIfBought(terms, f, d);
                if (Math.Max(l.fl, l.dk) > opts.maxLoad) continue;
                var ids = new List<UpgradeId>();
                if (f != 0) ids.Add(UpgradeId.buyForklift);
                if (d != 0) ids.Add(DoorUpgrade(terms));
                // a small unit has no room for another dock: that offer waits until the building grows
                if (ids.Any(id => !Sites.CanBuyUpgrade(S(), id))) continue;
                double cost = 0;
                foreach (var id in ids)
                {
                    var def = Upgrades.UPGRADE_BY_ID[id];
                    int lvl = S().upgrades.Get(id);
                    cost = lvl >= def.maxLevel ? double.PositiveInfinity : cost + Upgrades.UpgradeCost(def, lvl);
                }
                if (S().economy.cash >= cost + 4000) return ids;
            }
            return null;
        }

        /// <summary>With the forecast: the named bottleneck's remedy, if the offer then fits under the limit and the cash allows.</summary>
        List<UpgradeId> ForecastRoomFor(ContractTerms terms, List<string> skus)
        {
            var s = S();
            var f = CapacityForecast.Forecast(s, new ForecastChange { add = new ForecastAdd { terms = terms, skus = skus } });
            UpgradeId? id = f.bottleneck != null ? Remedy(f) : null;
            if (id == null || !Sites.CanBuyUpgrade(s, id.Value)) return null;
            var def = Upgrades.UPGRADE_BY_ID[id.Value];
            int lvl = s.upgrades.Get(id.Value);
            if (lvl >= def.maxLevel || s.progress.level < def.requiresLevel || s.economy.cash < Upgrades.UpgradeCost(def, lvl) + 4000) return null;
            var g = CapacityForecast.Forecast(s, new ForecastChange { add = new ForecastAdd { terms = terms, skus = skus }, upgrade = id.Value });
            return (g.overall ?? 0) <= opts.maxLoad ? new List<UpgradeId> { id.Value } : null;
        }

        /// <summary>The named bottleneck's remedy (the door kind that gives, at a hub).</summary>
        UpgradeId? Remedy(CapacityForecastResult f)
        {
            if (f.bottleneck == null) return null;
            if (f.bottleneck == CapacityId.docks) return CapacityForecast.DoorRemedy(S(), f.dimensions.FindFirst(x => x.id == CapacityId.docks));
            return REMEDY[f.bottleneck.Value];
        }

        void DecideOffers()
        {
            var s = S();
            var offers = s.contracts.offers.Sorted((a, b) => ContractSystem.DailyValue(b.terms) - ContractSystem.DailyValue(a.terms));
            foreach (var o in offers)
            {
                if (audit && o.renewalOf == null) continue;
                if (!string.IsNullOrEmpty(ContractSystem.MissingFor(s, o.skus))) continue;
                double load = LoadWith(o.terms, o.renewalOf, o.skus);
                if (load > opts.maxLoad + (o.renewalOf != null ? 0.05 : 0))
                {
                    // a player makes room for a good client: another forklift or dock
                    var ids = o.renewalOf != null || Saving() || opts.fixedFleet ? null : RoomFor(o.terms, o.skus);
                    if (ids == null) continue;
                    foreach (var id in ids) Buy(id, 0);
                }
                var r = cmd.AcceptOffer(o.id);
                if (!r.ok) continue;
                Share(sim);
                if (o.renewalOf != null) renewed++;
                else accepted++;
                firstContract ??= S().time;
                log.Add($"  {Clock(S().time)} d{S().day} {(o.renewalOf != null ? "renewed" : "signed")} {o.client} (load {Js.S(JsMath.Round(load * 100))}%, ${Js.S(ContractSystem.DailyValue(o.terms))}/day)");
                return; // one decision at a time: the workload has changed
            }
        }

        bool Buy(UpgradeId id, double reserve)
        {
            var s = S();
            var def = Upgrades.UPGRADE_BY_ID[id];
            int lvl = s.upgrades.Get(id);
            if (lvl >= def.maxLevel || s.progress.level < def.requiresLevel) return false;
            double cost = Upgrades.UpgradeCost(def, lvl);
            if (s.economy.cash < cost + reserve) return false;
            var r = cmd.PurchaseUpgrade(id);
            if (r.ok)
            {
                Share(sim);
                capitalSpent += cost;
                bought.Add($"{id}@d{S().day} {Clock(S().time)}");
                log.Add($"  {Clock(S().time)} d{S().day} bought {def.name} (${Js.S(cost)})");
            }
            return r.ok;
        }

        /// <summary>Saving for the second site: it may open, and the cash is not there yet (with `expand`: it is not open yet).</summary>
        public bool Saving()
        {
            // hybrid: the first site grows out of the van unit first
            if (hybrid && sim == home && (home.state.building?.size ?? 99) < 2) return false;
            return saveForSite && (expand ? openedAt == null : affordAt == null) && S().progress.level >= second.unlockLevel;
        }

        void DecideUpgrades()
        {
            var s = S();
            if (opts.fixedFleet) return;
            // an auditor booked here: first what the eve notice and the briefing ask for, people kept clear of the forklifts
            var booked = AccreditationSystem.AuditAt(s.progress, s.siteId);
            if (booked != null && (!booked.unannounced || booked.started))
            {
                if (Buy(UpgradeId.pedestrianBarriers, 4000)) return;
                if (Buy(UpgradeId.safetyTraining, 4000)) return;
            }
            if (audit)
            {
                // the auditor's over-full racks finding: rack space is the one thing worth buying
                var La = Site.GetLayout(s);
                var ca = Helpers.StorageCounts(s, La);
                if (ca.capacity != 0 && (double)ca.used / ca.capacity > 0.85) Buy(UpgradeId.expandedStorage, 3000);
                return;
            }
            if (Saving())
            {
                var L0 = Site.GetLayout(s);
                var c0 = Helpers.StorageCounts(s, L0);
                if (c0.capacity != 0 && (double)c0.used / c0.capacity > 0.95) Buy(UpgradeId.expandedStorage, 3000);
                return;
            }
            // grow the building as soon as it may, with a cushion left for wages
            var next = Warehouse.NextSize(s);
            if (next != null && string.IsNullOrEmpty(Warehouse.GrowBlocker(s, s.progress.level, s.reputation)) && s.economy.cash >= next.cost + 8000)
            {
                var r = cmd.ExpandWarehouse();
                if (r.ok)
                {
                    Share(sim);
                    capitalSpent += next.cost;
                    bought.Add($"grow to {next.name}@d{s.day} {Clock(s.time)}");
                    log.Add($"  {Clock(s.time)} d{s.day} grew into a {next.name.ToLowerInvariant()} (${Js.S(next.cost)})");
                    return;
                }
            }
            var w = ContractSystem.WorkloadOf(s);
            var L = Site.GetLayout(s);
            var c = Helpers.StorageCounts(s, L);
            if (c.capacity != 0 && (double)c.used / c.capacity > 0.85 && Buy(UpgradeId.expandedStorage, 3000)) return;
            if (useForecast)
            {
                // the limit the Contracts tab names, and its own remedy (not a forklift by default)
                var f = CapacityForecast.Forecast(s);
                var id = Remedy(f);
                if (id != null && (f.overall ?? 0) > opts.maxLoad - 0.05 && Buy(id.Value, 4000)) return;
            }
            else if (w.peakForklifts > opts.maxLoad - 0.05 && Buy(UpgradeId.buyForklift, 4000)) return;
            if (!useForecast && w.peakDocks > opts.maxLoad - 0.05 && Buy(DoorUpgrade(), 4000)) return;
            // nothing pressing: chargers and speed when the cash is plentiful
            if (s.economy.cash > 40000)
            {
                if (Buy(UpgradeId.fastCharger, 20000)) return;
                if (Buy(UpgradeId.forkliftSpeed, 25000)) return;
                if (Buy(UpgradeId.yardTractor, 25000)) return;
            }
        }
    }
}
