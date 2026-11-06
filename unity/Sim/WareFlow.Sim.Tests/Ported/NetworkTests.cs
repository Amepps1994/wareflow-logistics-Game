using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Xunit;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Group3Helpers;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/network.test.ts: several sites run together on one company account.</summary>
    public class NetworkTests
    {
        static List<ToastEffect> Toasts(List<SimEffect> fx)
        {
            var o = new List<ToastEffect>();
            foreach (var e in fx) if (e is ToastEffect t) o.Add(t);
            return o;
        }

        static Network MakeNetwork(int level = 4, double cash = 400000, double reputation = 90)
        {
            var n = new Network(new List<GameState> { InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 }) });
            n.progress.level = level;
            n.progress.xp = Levels.LEVELS[level - 1].xp;
            n.Active.state.economy.cash = cash;
            n.Active.state.reputation = reputation;
            n.Spread(n.Active.state);
            return n;
        }

        static void RunFor(Network n, double seconds)
        {
            for (int i = 0; i < JsMath.Round(seconds / TICK); i++)
            {
                n.Tick();
                if (i % 60 == 0) n.DrainEffects();
                foreach (var s in n.States) foreach (var ev in s.events) if (!ev.resolved && s.time - ev.createdAt > 3) ev.expiresAt = s.time;
            }
        }

        static SimContext CtxOf(Simulation sim) => SimContext.Make(sim.state, sim.effects, TICK);

        [Fact(DisplayName = "a site opens only at its network level, with the reputation and the cash for it")]
        public void ASiteOpensOnlyAtItsNetworkLevel()
        {
            var n = MakeNetwork(1, 25000, 60);
            Match(n.OpenBlocker("riverside"), "level 2");
            n.progress.level = 2;
            Assert.Equal("Needs 65 reputation (you have 60).", n.OpenBlocker("riverside"));
            n.Active.state.reputation = 80;
            n.Spread(n.Active.state);
            Match(n.OpenBlocker("riverside"), "\\$30,000");
            n.Active.state.economy.cash = 40000;
            var r = n.OpenSite("riverside");
            Ok(r.ok, r.message);
            Assert.Equal(2, n.sites.Count);
            foreach (var s in n.States) Assert.True(s.economy.cash == 10000, $"{s.siteId} sees the company cash");
            Match(n.OpenBlocker("riverside"), "already open");
        }

        [Fact(DisplayName = "each site opens with its own fixtures, fleet and stock, each bigger than the last")]
        public void EachSiteOpensWithItsOwnFixturesFleetAndStock()
        {
            var n = MakeNetwork();
            var ids = new[] { "riverside", "eastport", "regional" };
            foreach (var id in ids) Ok(n.OpenSite(id).ok);
            foreach (var id in ids)
            {
                var def = Sites.SITE_BY_ID[id];
                var s = n.sites[id].state;
                var L = Site.GetLayout(s);
                DeepEqual(s.building, new BuildingState { size = def.size, expansions = 0, sorting = true, hub = true }, $"{id} opens at its size, as a parcel hub with its sort hall built in");
                Ok(L.sortingArea && s.docks.Values.Any(d => d.conveyor == DockConveyor.fitted), $"{id} opens with a conveyor");
                Assert.True(Site.ForkliftDocks(L).Count == def.hubStart.docks, $"{id} loading docks");
                Assert.True(L.docks.Count(d => d.side == DockSide.north) == def.hubStart.inDocks, $"{id} inbound doors");
                Assert.True(L.rackFaces == def.start.rackFaces, $"{id} rack lines");
                Assert.True(L.coldRoom == def.start.coldRoom, $"{id} cold room");
                Assert.True(s.forklifts.Count == def.forklifts, $"{id} forklifts");
                // each forklift's panel names docks the site has (four-dock Riverside's used to say "Docks 3–5")
                foreach (var f in s.forklifts.Values)
                    foreach (Match k in Regex.Matches(f.homeZone, "\\d+")) Ok(int.Parse(k.Value) <= Site.ForkliftDocks(L).Count, $"{id} {f.id}: {f.homeZone}");
                var stored = s.pallets.Values.Filter(p => p.loc.kind == "slot");
                foreach (var p in stored)
                {
                    var slot = L.slots[((PalletInSlot)p.loc).slotId];
                    if (p.sku == "PEA-F") Assert.True(slot.zone == SlotZone.cold, "frozen food is in the cold room");
                    if (p.sku == "SLV-H") Assert.True(slot.zone == SlotZone.hazard, "solvent is in the hazard cage");
                    if (p.sku == "MCH-P") Assert.True(slot.level == 0, "oversize goods stay on the floor level");
                }
                foreach (var kv in def.stock)
                {
                    double have = stored.Filter(p => p.sku == kv.Key).Sum(p => p.units);
                    Assert.True(have == kv.Value, $"{id} {kv.Key}");
                }
                Ok(s.trucks.Values.Any(t => t.direction == TruckDirection.inbound), $"{id} has a delivery booked");
                Ok(int.Parse(s.trucks.Keys[0].Substring(4)) > def.counters.truck, "truck ids from the site range");
            }
            var eastport = n.sites["eastport"].state;
            Ok(eastport.activeSkus.Contains("PEA-F"), "Eastport takes frozen contracts from day one");
            // Riverside is a warehouse (vans and lorries), Eastport and Regional distribution centres (artics too)
            HashSet<TruckKind> Kinds(string id)
            {
                var set = new HashSet<TruckKind>();
                foreach (var c in n.sites[id].state.contracts.active.Values) foreach (var k in c.terms.truckKinds) set.Add(k);
                return set;
            }
            Ok(!Kinds("riverside").Contains(TruckKind.semi), "no artics at Riverside");
            Ok(Kinds("regional").Contains(TruckKind.semi), "artics at Regional");
            int Size(string id) => Sites.SITE_BY_ID[id].start.docks * 10 + Sites.SITE_BY_ID[id].start.rackFaces;
            Ok(Size("riverside") <= Size("eastport") && Size("eastport") <= Size("regional"), "each site at least as big as the one before");
        }

        [Fact(DisplayName = "open sites run in step and share one company account")]
        public void OpenSitesRunInStepAndShareOneCompanyAccount()
        {
            var n = MakeNetwork();
            n.OpenSite("riverside");
            RunFor(n, 120);
            var a = n.States[0];
            var b = n.States[1];
            Assert.Equal(a.time, b.time);
            Assert.Equal(a.economy.cash, b.economy.cash);
            Assert.Equal(a.reputation, b.reputation);
            // money earned at Riverside is money at Southfield too
            double before = a.economy.cash;
            var sim = n.sites["riverside"];
            Helpers.Earn(CtxOf(sim), 5000, "test");
            n.Tick();
            Ok(a.economy.cash > before + 4000, $"{Js.S(before)} → {Js.S(a.economy.cash)}");
            // shared progress
            b.progress.xp += 123;
            Assert.Equal(a.progress.xp, b.progress.xp);
        }

        [Fact(DisplayName = "commands at the site on screen spend the shared cash")]
        public void CommandsAtTheSiteOnScreenSpendTheSharedCash()
        {
            var n = MakeNetwork();
            n.OpenSite("riverside");
            n.SwitchTo("southfield");
            var cmd = new GameCommands(n.Active);
            double cash = n.Active.state.economy.cash;
            Ok(cmd.PurchaseUpgrade(UpgradeId.extraDock).ok);
            n.Spread(n.Active.state);
            Assert.Equal(cash - 12000, n.sites["riverside"].state.economy.cash);
            Assert.True(n.sites["riverside"].state.docks["D5"] == null, "the dock was built at Southfield only");
        }

        [Fact(DisplayName = "a fee paid at one site is that site's cost and fee of the day, and the company's net counts it once")]
        public void AFeePaidAtOneSiteIsThatSitesCostAndFeeOfTheDay()
        {
            var n = MakeNetwork();
            n.OpenSite("riverside");
            n.SwitchTo("southfield");
            var cmd = new GameCommands(n.Active);
            var south = n.sites["southfield"].state;
            var river = n.sites["riverside"].state;
            // the top bar's company net: every site's revenue less its costs and penalties
            double Net()
            {
                double a = 0;
                foreach (var st in n.States) a += st.economy.revenueToday - st.economy.costsToday - st.economy.penaltiesToday;
                return a;
            }
            double before = Net();
            double cash = south.economy.cash;
            Ok(cmd.TrainShift(ShiftId.day).ok);
            n.Spread(n.Active.state);
            double paid = cash - south.economy.cash;
            Ok(paid > 0);
            Assert.True(river.economy.cash == cash - paid, "out of the shared account");
            Assert.Equal(paid, south.economy.feesToday);
            Assert.True(river.economy.feesToday == 0, "the other site paid nothing");
            Assert.Equal(paid, before - Net());
        }

        [Fact(DisplayName = "bankruptcy at any site ends the game everywhere")]
        public void BankruptcyAtAnySiteEndsTheGameEverywhere()
        {
            var n = MakeNetwork();
            n.OpenSite("riverside");
            n.sites["riverside"].state.economy.cash = CREDIT_LIMIT - 500;
            n.Tick();
            Ok(n.States.All(s => s.gameOver));
            double t = n.Active.state.time;
            n.Advance(0.2);
            Assert.True(n.Active.state.time == t, "nothing moves after the game is over");
        }

        [Fact(DisplayName = "background sites forward serious alerts and contract news, naming the site")]
        public void BackgroundSitesForwardSeriousAlertsAndContractNews()
        {
            var n = MakeNetwork();
            n.OpenSite("riverside");
            n.SwitchTo("southfield");
            n.DrainEffects();
            var sim = n.sites["riverside"];
            var ctx = CtxOf(sim);
            Helpers.Notify(ctx, NotificationSeverity.info, "Day 2 begins");
            Helpers.Notify(ctx, NotificationSeverity.critical, "Storage full", "No room for inbound pallets.");
            Helpers.Notify(ctx, NotificationSeverity.warning, "Low stock: Electronics");
            Helpers.Notify(ctx, NotificationSeverity.info, "Oakridge Market would like to renew", "Their contract ends in 4 h.", null, true, NotificationLink.contracts);
            var @out = Toasts(n.DrainEffects());
            DeepEqual(@out.Map(t => t.title), new[] { "Riverside Hub: Storage full", "Riverside Hub: Oakridge Market would like to renew" },
                "plain info is dropped, the warning straight after a critical alert is held back, contract news always comes through");
            Assert.Equal("riverside", @out[0].siteId);
            Assert.Equal("riverside", @out[1].siteId);
            Assert.True(@out[1].link == NotificationLink.contracts, "its button still opens the Contracts tab there");
            Assert.Equal(NotificationSeverity.info, @out[1].severity);
        }

        [Fact(DisplayName = "a decision at a background site is announced once, counts in the site menu and keeps its full timer until the player arrives")]
        public void ADecisionAtABackgroundSiteIsAnnouncedOnce()
        {
            var n = MakeNetwork();
            n.OpenSite("riverside");
            n.SwitchTo("southfield");
            n.DrainEffects();
            var sim = n.sites["riverside"];
            foreach (var e in sim.state.events) e.resolved = true;
            int before = SiteViews.LiveOf(sim.state).alerts;
            var ctx = CtxOf(sim);
            var ev = EventSystem.TriggerEvent(ctx, EventKind.trafficDelay) ?? EventSystem.TriggerEvent(ctx, EventKind.peakSurge);
            Ok(ev != null, "a decision is open at Riverside");
            var @out = Toasts(n.DrainEffects());
            Assert.Single(@out);
            Assert.Equal($"Riverside Hub: Decision needed: {ev.title}", @out[0].title);
            Assert.Equal(NotificationSeverity.warning, @out[0].severity);
            Assert.True(@out[0].siteId == "riverside", "the toast takes the player there");
            var def = ev.options.FindFirst(o => o.id == ev.defaultOption).label;
            Assert.Equal($"Its {Js.S(EVENTS.decisionTimeout)} s timer waits until you are there; {def} if it runs out.", @out[0].body);
            Assert.True(Toasts(n.DrainEffects()).Count == 0, "told once");
            Assert.True(SiteViews.LiveOf(sim.state).alerts == before + 1, "the site menu counts it");
            ContractSystem.ForceOffer(ctx);
            Assert.True(SiteViews.LiveOf(sim.state).alerts == before + 2, "and an offer waiting for an answer");
            // the timer holds while the site is in the background, well past the timeout, and so does the gap to the next event
            double left = ev.expiresAt - sim.state.time;
            double gap = sim.state.scheduler.nextEventAt - sim.state.time;
            for (int i = 0; i < JsMath.Round((EVENTS.decisionTimeout + 15) / TICK); i++) n.Tick();
            Assert.True(ev.resolved == false, "no default applied behind the player's back");
            Ok(Math.Abs(ev.expiresAt - sim.state.time - left) < 1e-6, $"the full {Js.S(left)} s are still there");
            Ok(Math.Abs(ev.expiresAt - ev.createdAt - EVENTS.decisionTimeout) < 1e-6, "the countdown bar is still full");
            Ok(Math.Abs(sim.state.scheduler.nextEventAt - sim.state.time - gap) < 1e-6, "the next event there waits as long");
            // on screen it runs out as usual, and the next card does not land on top of it
            n.SwitchTo("riverside");
            for (int i = 0; i < JsMath.Round((EVENTS.decisionTimeout + 2) / TICK); i++) n.Tick();
            Assert.True(ev.resolved);
            Assert.Equal(ev.defaultOption, ev.chosen);
            Assert.True(sim.state.events.Count(e => !e.resolved) == 0, "no second decision straight after the first");
        }

        [Fact(DisplayName = "a decision the player watched on screen is not announced again when they leave, and the notice says what is left on its timer")]
        public void ADecisionThePlayerWatchedOnScreenIsNotAnnouncedAgain()
        {
            var n = MakeNetwork();
            n.OpenSite("riverside");
            n.SwitchTo("riverside");
            n.DrainEffects();
            var sim = n.sites["riverside"];
            foreach (var e in sim.state.events) e.resolved = true;
            var ctx = CtxOf(sim);
            var ev = EventSystem.TriggerEvent(ctx, EventKind.peakSurge) ?? EventSystem.TriggerEvent(ctx, EventKind.trafficDelay);
            Ok(ev != null, "a decision is open on screen");
            n.DrainEffects();
            for (int i = 0; i < JsMath.Round(30 / TICK); i++) n.Tick();
            n.SwitchTo("southfield");
            Assert.True(Toasts(n.DrainEffects()).Count(t => t.title.Contains("Decision needed")) == 0, "the player saw it already");
            // a card that opened out of sight says how long it really has, in the real seconds the card will count at this speed
            var late = EventSystem.TriggerEvent(ctx, EventKind.peakSurge) ?? EventSystem.TriggerEvent(ctx, EventKind.trafficDelay);
            Ok(late != null);
            late.expiresAt = sim.state.time + 20;
            n.speed = 8;
            var @out = Toasts(n.DrainEffects()).Filter(t => t.title.Contains("Decision needed"));
            Assert.Single(@out);
            string body = @out.At(0)?.body ?? "";
            Ok(body.StartsWith($"Its {Js.S(Network.RealSecondsLeft(20, 8))} s timer waits", StringComparison.Ordinal), body);
            Assert.Equal(10, Network.RealSecondsLeft(20, 8));
        }

        [Fact(DisplayName = "a new network level is announced at the site on screen, whichever site raised it")]
        public void ANewNetworkLevelIsAnnouncedAtTheSiteOnScreen()
        {
            var n = MakeNetwork(2);
            n.OpenSite("riverside");
            n.SwitchTo("riverside");
            n.DrainEffects();
            n.progress.xp = Levels.LEVELS[2].xp;
            for (int i = 0; i < 31; i++) n.Tick();
            Assert.Equal(3, n.progress.level);
            var fx = n.DrainEffects();
            var toast = Toasts(fx).FindFirst(t => t.title.StartsWith("Network level 3", StringComparison.Ordinal));
            Ok(toast != null, "the level-up reaches the player at Riverside");
            Assert.True(toast.siteId == null, "as company news, not an alert from another site");
            Ok(fx.Any(e => e is SoundEffect snd && snd.id == SoundId.success));
            Ok(n.Active.state.notifications.Any(x => x.title.StartsWith("Network level 3", StringComparison.Ordinal)), "and sits in the bell of the site on screen");
            Assert.True(n.sites["southfield"].state.notifications.Count(x => x.title.StartsWith("Network level", StringComparison.Ordinal)) == 0, "told once, not at every site");
        }

        [Fact(DisplayName = "the building limits what each site can still add")]
        public void TheBuildingLimitsWhatEachSiteCanStillAdd()
        {
            SizedSite S(string siteId, int? size = null, Dictionary<UpgradeId, int> upgrades = null) =>
                new SizedSite(siteId, upgrades ?? new Dictionary<UpgradeId, int>(), size != null ? new BuildingState { size = size.Value, expansions = 0 } : null);
            var extraDock = Upgrades.UPGRADE_BY_ID[UpgradeId.extraDock];
            var expandedStorage = Upgrades.UPGRADE_BY_ID[UpgradeId.expandedStorage];
            var coldRoom = Upgrades.UPGRADE_BY_ID[UpgradeId.coldRoom];
            var fastCharger = Upgrades.UPGRADE_BY_ID[UpgradeId.fastCharger];
            // a site from before warehouse sizes keeps the room its building had
            Assert.Equal(2, Sites.UpgradeLimit(extraDock, S("southfield")));
            Assert.Equal(1, Sites.UpgradeLimit(extraDock, S("riverside")));
            // a small unit has no room for another dock until it grows; a warehouse has room for a fourth
            Assert.Equal(0, Sites.UpgradeLimit(extraDock, S("southfield", 1)));
            Assert.True(Sites.NeedsBiggerSize(extraDock, S("southfield", 1)));
            Assert.Equal(1, Sites.UpgradeLimit(extraDock, S("southfield", 2)));
            Assert.Equal(1, Sites.UpgradeLimit(expandedStorage, S("southfield", 1)));
            Assert.Equal(0, Sites.UpgradeLimit(extraDock, S("riverside", 2)));
            Assert.True(Sites.NeedsBiggerSize(extraDock, S("riverside", 2)));
            Assert.Equal(0, Sites.UpgradeLimit(extraDock, S("regional", 3)));
            Assert.False(Sites.NeedsBiggerSize(extraDock, S("regional", 3)), "nothing bigger to grow into");
            Assert.Equal(0, Sites.UpgradeLimit(coldRoom, S("eastport", 3)));
            Assert.Equal(0, Sites.UpgradeLimit(expandedStorage, S("regional", 3)));
            var n = MakeNetwork();
            n.OpenSite("regional");
            var r = new GameCommands(n.sites["regional"]).PurchaseUpgrade(UpgradeId.extraDock);
            Assert.False(r.ok);
            Assert.False(Sites.CanBuyUpgrade(S("regional", 3), UpgradeId.extraDock));
            Assert.True(Sites.CanBuyUpgrade(S("riverside"), UpgradeId.extraDock));
            Assert.False(Sites.CanBuyUpgrade(S("riverside", null, new Dictionary<UpgradeId, int> { [UpgradeId.extraDock] = 1 }), UpgradeId.extraDock));
            // the card names the dock a site would actually build, and a third charger only where there are two
            Assert.Equal("Builds Dock 4", Sites.UpgradeEffectText(extraDock, 1, S("southfield")));
            Assert.Equal("Builds Dock 5", Sites.UpgradeEffectText(extraDock, 1, S("riverside")));
            Assert.Equal("Charging +60% and a third charger", Sites.UpgradeEffectText(fastCharger, 1, S("southfield")));
            Assert.Equal("Charging +60%", Sites.UpgradeEffectText(fastCharger, 1, S("eastport", 3)));
            Assert.Equal("+20% warehouse capacity", Sites.UpgradeEffectText(expandedStorage, 1, S("southfield")));
            Assert.Equal("+33% warehouse capacity", Sites.UpgradeEffectText(expandedStorage, 1, S("southfield", 1)));
            Assert.Equal("+17% warehouse capacity", Sites.UpgradeEffectText(expandedStorage, 1, S("riverside")));
            // the purchase toast repeats the card's line, not the generic effect text
            n.Active.state.economy.cash = 1e6;
            n.Spread(n.Active.state);
            CommandResult Buy(UpgradeId id) => new GameCommands(n.sites["southfield"]).PurchaseUpgrade(id);
            Assert.Equal("Additional loading dock purchased. Builds Dock 4. Add a dock checker for the new door in the Staff tab.", Buy(UpgradeId.extraDock).message);
            Assert.Equal("Forklift charger purchased. Charging +60% and a third charger", Buy(UpgradeId.fastCharger).message);
            Assert.Equal("Expanded storage purchased. +20% warehouse capacity", Buy(UpgradeId.expandedStorage).message);
            Assert.Equal("Additional loading dock purchased. Builds Dock 5. Add a dock checker for the new door in the Staff tab.", Buy(UpgradeId.extraDock).message);
        }

        [Fact(DisplayName = "a whole network round-trips through a save")]
        public void AWholeNetworkRoundTripsThroughASave()
        {
            var n = MakeNetwork();
            n.OpenSite("riverside");
            n.OpenSite("eastport");
            n.SwitchTo("riverside");
            RunFor(n, 60);
            var active = n.Active.state;
            var file = SaveFileJson(active, n.States.Filter(s => s != active));
            var res = SaveSystem.RestoreSave(file);
            Ok(res != null);
            Assert.Equal("riverside", res.selectedSite);
            var others = res.others.Map(s => s.siteId);
            others.SortOrdinal();
            DeepEqual(others, new[] { "eastport", "southfield" });
            var states = new List<GameState> { res.state };
            states.AddRange(res.others);
            var m = new Network(states, res.selectedSite);
            Assert.Equal("riverside", m.activeId);
            Assert.Equal(3, m.States.Count);
            Ok(m.States.All(s => ReferenceEquals(s.progress, m.progress)), "progress is one shared record again");
            Ok(m.States.All(s => s.time == active.time));
            RunFor(m, 10);
        }

        [Fact(DisplayName = "a single-site save from version 3 loads as a one-site network")]
        public void ASingleSiteSaveFromVersion3LoadsAsAOneSiteNetwork()
        {
            var s = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 3 });
            var file = SaveFileJson(s);
            file["version"] = 3;
            file.Remove("others");
            foreach (var t in Records(file["state"]["trucks"])) if ((double)t["waitStartAt"] == -1e9) t["waitStartAt"] = -1;
            var res = SaveSystem.RestoreSave(file);
            Ok(res != null);
            Assert.Empty(res.others);
            var truck = res.state.trucks.Values.FindFirst(x => x.id == "TRK-2481");
            Ok(truck.waitStartAt < -1e6, "old -1 timestamps become NOT_SET");
        }

        [Fact(DisplayName = "the decision countdown reads in real seconds at the speed the clock runs while it waits")]
        public void TheDecisionCountdownReadsInRealSeconds()
        {
            Assert.Equal(45, Network.RealSecondsLeft(45, 1));
            Assert.Equal(23, Network.RealSecondsLeft(45, 2));
            Assert.True(Network.RealSecondsLeft(45, 4) == 23, "4× eases to 2×, so it is never shorter than 8×");
            Assert.Equal(23, Network.RealSecondsLeft(45, 8));
            Assert.True(Network.RealSecondsLeft(45, 0) == 45, "paused: what it will be at 1×");
            Assert.Equal(0, Network.RealSecondsLeft(0, 8));
        }

        [Fact(DisplayName = "fast-forward (4× and 8×) eases to 2× while a decision is open on screen, and only for the site on screen")]
        public void FastForwardEasesTo2xWhileADecisionIsOpenOnScreen()
        {
            var n = MakeNetwork();
            foreach (var e in n.Active.state.events) e.resolved = true;
            n.speed = 8;
            Assert.Equal(8, n.EffectiveSpeed());
            Assert.True(n.Advance(0.1) == 24, "8× runs 0.8 sim seconds in a tenth of a second");
            var ev = EventSystem.TriggerEvent(SimContext.Make(n.Active.state, n.Active.effects, TICK), EventKind.trafficDelay) ?? EventSystem.TriggerEvent(SimContext.Make(n.Active.state, n.Active.effects, TICK), EventKind.forkliftBreakdown);
            Ok(ev != null, "a decision is open");
            Assert.Equal(Network.FAST_FORWARD_DECISION_SPEED, n.EffectiveSpeed());
            Assert.True(n.Advance(0.1) == 6, "eased to 2× while it waits");
            n.speed = 4;
            Assert.True(n.EffectiveSpeed() == Network.FAST_FORWARD_DECISION_SPEED, "4× eases too: it used to give half the reading time of 8×");
            n.speed = 2;
            Assert.True(n.EffectiveSpeed() == 2, "2× and 1× are left alone");
            n.speed = 8;
            ev.resolved = true;
            Assert.True(n.EffectiveSpeed() == 8, "back to full speed once it is settled");
            // a decision at a site in the background takes its default there; it does not slow the clock
            n.OpenSite("riverside");
            n.SwitchTo("riverside");
            foreach (var e in n.Active.state.events) e.resolved = true;
            ev.resolved = false;
            Assert.Equal(8, n.EffectiveSpeed());
        }
    }
}
