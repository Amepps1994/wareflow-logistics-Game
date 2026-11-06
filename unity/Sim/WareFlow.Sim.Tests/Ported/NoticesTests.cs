using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Tutorial;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/notices.test.ts: notices that lead somewhere (late deliveries and the storage alert link to the tab that deals
    /// with their cause), the low-cash and credit warnings, and the Overview's bottleneck list.
    /// </summary>
    public class NoticesTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        const string CASH_TITLE = "Cash is running low";

        /// <summary>The cash warning is the company's, raised by the network after every site has ticked, so these tests drive a network over the harness state.</summary>
        static (Network n, Action<double> run) NetworkOf(SimHarness h)
        {
            var n = new Network(new List<GameState> { h.s });
            void Run(double seconds)
            {
                for (int i = 0, k = (int)JsMath.Round(seconds / TICK); i < k; i++) n.Tick();
            }
            return (n, new Action<double>(Run));
        }

        static Dictionary<DelayCause, double> DelaysOf(params (DelayCause cause, double seconds)[] xs)
        {
            var d = new Dictionary<DelayCause, double>();
            foreach (var (c, v) in xs) d[c] = v;
            return d;
        }

        static void IsEntity(EntityKind kind, string id, EntityRef e)
        {
            Assert.NotNull(e);
            Assert.Equal(kind, e.kind);
            Assert.Equal(id, e.id);
        }

        static GameNotification Note(GameState s, Func<GameNotification, bool> pred) => s.notifications.FindFirst(x => pred(x));

        [Fact(DisplayName = "a late inbound delivery held up by the docks links to Upgrades")]
        public void ALateInboundDeliveryHeldUpByTheDocksLinksToUpgrades()
        {
            var h = Create();
            Quiet(h.s);
            var t = h.s.trucks["TRK-2481"];
            var sh = h.s.shipments[t.shipmentId];
            sh.picked = sh.totalPallets;
            sh.deadline = h.s.time - 10;
            sh.delays = DelaysOf((DelayCause.dock, 40 * MIN));
            Assert.Equal(NotificationLink.upgrades, ShipmentSystem.LateLink(sh));
            ShipmentSystem.DeliverInbound(h.Ctx(), sh, t);
            var n = Note(h.s, x => x.title == $"{sh.id} delivered");
            Assert.True(n != null, "the delivery was announced");
            Assert.Equal(NotificationSeverity.warning, n.severity);
            Assert.Equal(NotificationLink.upgrades, n.link);
            Assert.Matches(new Regex("lost 40 min waiting for a free dock"), n.body);
            IsEntity(EntityKind.shipment, sh.id, n.entity);
            var toast = h.sim.effects.FindFirst(fx => fx is ToastEffect te && te.title == $"{sh.id} delivered") as ToastEffect;
            Assert.True(toast != null, "it still toasts");
            Assert.Equal(NotificationLink.upgrades, toast.link);
        }

        [Fact(DisplayName = "a late outbound delivery links by its main delay: Staff for the gate, nowhere for the road")]
        public void ALateOutboundDeliveryLinksByItsMainDelay()
        {
            var h = Create();
            Quiet(h.s);
            var gate = h.s.shipments["SHP-78437"];
            gate.deadline = h.s.time - 10;
            gate.delays = DelaysOf((DelayCause.gate, 20 * MIN), (DelayCause.dock, 5 * MIN));
            ShipmentSystem.DeliverOutbound(h.Ctx(), gate);
            var gn = Note(h.s, x => x.title.StartsWith($"{gate.id} delivered", StringComparison.Ordinal));
            Assert.Equal(NotificationLink.staff, gn.link);
            Assert.Matches(new Regex("queuing at the gate"), gn.body);

            var road = h.s.shipments["SHP-78431"];
            road.deadline = h.s.time - 10;
            road.delays = DelaysOf((DelayCause.road, 30 * MIN));
            ShipmentSystem.DeliverOutbound(h.Ctx(), road);
            var rn = Note(h.s, x => x.title.StartsWith($"{road.id} delivered", StringComparison.Ordinal));
            Assert.Null(rn.link); // nothing on the site fixes road traffic
            Assert.Matches(new Regex("stuck in traffic on the road"), rn.body);
        }

        [Fact(DisplayName = "a delay too short to name carries no link, and an on-time delivery never does")]
        public void ADelayTooShortToNameCarriesNoLinkAndAnOnTimeDeliveryNeverDoes()
        {
            var h = Create();
            Quiet(h.s);
            var brief = h.s.shipments["SHP-78437"];
            brief.deadline = h.s.time - 10;
            brief.delays = DelaysOf((DelayCause.dock, (Delays.DELAY_NOTICE_MIN - 1) * MIN));
            Assert.Null(ShipmentSystem.LateLink(brief));
            ShipmentSystem.DeliverOutbound(h.Ctx(), brief);
            var bn = Note(h.s, x => x.title.StartsWith($"{brief.id} delivered", StringComparison.Ordinal));
            Assert.Null(bn.link);
            Assert.DoesNotMatch(new Regex("lost"), bn.body);

            var onTime = h.s.shipments["SHP-78431"];
            onTime.deadline = h.s.time + 1000;
            onTime.delays = DelaysOf((DelayCause.dock, 60 * MIN)); // waited, but still made it
            ShipmentSystem.DeliverOutbound(h.Ctx(), onTime);
            var on = Note(h.s, x => x.title.StartsWith($"{onTime.id} delivered", StringComparison.Ordinal));
            Assert.Equal(NotificationSeverity.success, on.severity);
            Assert.Null(on.link);
            Assert.DoesNotMatch(new Regex("claims"), on.body); // no damaged pallets, no claims
        }

        [Fact(DisplayName = "a delivery on time, or a collection, names the claims for damaged pallets it shipped")]
        public void ADeliveryOnTimeOrACollectionNamesTheClaimsForDamagedPalletsItShipped()
        {
            var h = Create();
            Quiet(h.s);
            var order = h.s.shipments["SHP-78431"];
            order.deadline = h.s.time + 1000;
            order.loaded = order.totalPallets;
            order.damagedShipped = 2;
            ShipmentSystem.DeliverOutbound(h.Ctx(), order);
            Assert.Equal(440, order.penaltyCharged);
            var on = Note(h.s, x => x.title.StartsWith($"{order.id} delivered", StringComparison.Ordinal));
            Assert.Matches(new Regex(@"^\d+/\d+ pallets on time\. \+\$[\d,]+, damage claims −\$440 \(2 damaged pallets\)$"), on.body);

            var collection = h.s.shipments["SHP-78437"];
            collection.collection = true;
            collection.loaded = collection.totalPallets;
            collection.damagedShipped = 1;
            ShipmentSystem.DeliverOutbound(h.Ctx(), collection);
            var n = Note(h.s, x => x.title == $"{collection.id} collected");
            Assert.Matches(new Regex(@"\. Handling fee \+\$[\d,]+, damage claims −\$220 \(1 damaged pallet\)$"), n.body);
        }

        [Fact(DisplayName = "a delivery on time and in full is routine: in the bell already read, with no toast or chime, while its +$ still floats up")]
        public void ADeliveryOnTimeAndInFullIsRoutine()
        {
            var h = Create();
            Quiet(h.s);
            var t = h.s.trucks["TRK-2481"];
            var inbound = h.s.shipments[t.shipmentId];
            inbound.picked = inbound.totalPallets;
            inbound.deadline = h.s.time + 1000;
            int fx = h.sim.effects.Count;
            ShipmentSystem.DeliverInbound(h.Ctx(), inbound, t);
            var order = h.s.shipments["SHP-78431"];
            order.deadline = h.s.time + 1000;
            order.loaded = order.totalPallets;
            ShipmentSystem.DeliverOutbound(h.Ctx(), order);
            foreach (var id in new[] { inbound.id, order.id })
            {
                var n = Note(h.s, x => x.title.StartsWith($"{id} delivered", StringComparison.Ordinal));
                Assert.True(n != null, $"{id} is in the bell");
                Assert.True(n.read, "filed as read, so the bell does not count it");
                Assert.Equal(NotificationSeverity.success, n.severity);
                IsEntity(EntityKind.shipment, id, n.entity); // it still leads to the shipment
            }
            var after = h.sim.effects.GetRange(fx, h.sim.effects.Count - fx);
            Assert.True(!after.Any(e => e is ToastEffect), "no toast");
            Assert.True(!after.Any(e => e is SoundEffect se && se.id == SoundId.chime), "no chime");
            Assert.True(after.Any(e => e is FloatEffect fe && fe.tone == FloatTone.good), "the +$ floats up in the world");
            Assert.True(after.Any(e => e is SoundEffect se && se.id == SoundId.cash), "and the till rings");
        }

        [Fact(DisplayName = "a short, late or damaged delivery is still news: unread, with a toast")]
        public void AShortLateOrDamagedDeliveryIsStillNews()
        {
            var h = Create();
            Quiet(h.s);
            var @short = h.s.shipments["SHP-78431"];
            @short.deadline = h.s.time + 1000;
            @short.loaded = @short.totalPallets - 1;
            ShipmentSystem.DeliverOutbound(h.Ctx(), @short);
            var claims = h.s.shipments["SHP-78437"];
            claims.deadline = h.s.time + 1000;
            claims.loaded = claims.totalPallets;
            claims.damagedShipped = 1;
            ShipmentSystem.DeliverOutbound(h.Ctx(), claims);
            foreach (var id in new[] { @short.id, claims.id })
            {
                var n = Note(h.s, x => x.title.StartsWith($"{id} delivered", StringComparison.Ordinal));
                Assert.True(!n.read, $"{id} counts in the bell");
                Assert.True(h.sim.effects.Any(e => e is ToastEffect te && te.title.StartsWith($"{id} delivered", StringComparison.Ordinal)), $"{id} toasts");
            }
        }

        [Fact(DisplayName = "a full bell lets the oldest read notices go first, so routine records never push out unread news")]
        public void AFullBellLetsTheOldestReadNoticesGoFirst()
        {
            var h = Create();
            Quiet(h.s);
            h.s.notifications = new List<GameNotification>();
            var ctx = h.Ctx();
            Helpers.Notify(ctx, NotificationSeverity.warning, "Low stock: Packing Tape");
            for (int i = 0; i < Helpers.NOTIFICATION_CAP + 20; i++) Helpers.Record(ctx, NotificationSeverity.success, $"Routine {i}");
            Helpers.Notify(ctx, NotificationSeverity.critical, "Storage full");
            Assert.Equal(Helpers.NOTIFICATION_CAP, h.s.notifications.Count);
            Assert.Equal(new[] { "Storage full", "Low stock: Packing Tape" }, h.s.notifications.Filter(n => !n.read).Map(n => n.title)); // both unread notices are kept, newest first
            Assert.Equal("Routine 22", h.s.notifications[h.s.notifications.Count - 2].title); // the oldest routine records went
            // a bell full of unread news drops the oldest of those only when nothing read is left to drop
            h.s.notifications = new List<GameNotification>();
            for (int i = 0; i < Helpers.NOTIFICATION_CAP; i++) Helpers.Notify(ctx, NotificationSeverity.warning, $"News {i}");
            Helpers.Record(ctx, NotificationSeverity.success, "Routine");
            Assert.Equal(Helpers.NOTIFICATION_CAP, h.s.notifications.Count);
            Assert.True(!h.s.notifications.Any(n => n.title == "Routine"), "the routine record gives way");
            Helpers.Notify(ctx, NotificationSeverity.warning, "News later");
            Assert.Equal("News later", h.s.notifications[0].title);
            Assert.True(!h.s.notifications.Any(n => n.title == "News 0"), "the oldest news goes once the bell holds nothing else");
        }

        static bool IsStorage(GameNotification n) => Regex.IsMatch(n.title, "^Storage");

        [Fact(DisplayName = "the storage alert links to Upgrades")]
        public void TheStorageAlertLinksToUpgrades()
        {
            var h = Create();
            Quiet(h.s);
            FillRacks(h);
            Assert.True(h.Run(3, () => h.s.notifications.Any(IsStorage)), "the alert fired");
            var n = Note(h.s, IsStorage);
            Assert.Equal(NotificationLink.upgrades, n.link);
            IsEntity(EntityKind.warehouse, "site", n.entity);
            Assert.Matches(new Regex(@"Expand storage or ship more out\."), n.body);
        }

        [Fact(DisplayName = "when stock left by clients who have gone fills much of the racks, the storage alert says so instead of \"ship more out\"")]
        public void WhenStockLeftByClientsWhoHaveGoneFillsMuchOfTheRacksTheStorageAlertSaysSo()
        {
            var h = Create();
            Quiet(h.s);
            var metro = h.s.contracts.active.Find(c => c.client == "Metro Builders");
            Assert.True(h.cmd.CancelContract(metro.id).ok);
            // helmets were only Metro Builders': nothing can ship them out
            int left = FillRacks(h, "HLM-Y").Count;
            Assert.True(h.Run(3, () => h.s.notifications.Any(IsStorage)), "the alert fired");
            var n = Note(h.s, IsStorage);
            Assert.DoesNotMatch(new Regex("ship more out"), n.body);
            var m = new Regex(@"^Put-aways slow down .*\. (\d+) pallets in the racks were left by clients who have gone: they collect them a truckload at a time, or sign a client who stocks those products\. Expand storage meanwhile\.$").Match(n.body);
            Assert.True(m.Success, n.body);
            int counted = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.True(counted >= left, $"{counted} counts the {left} helmet pallets (and Metro Builders' gloves)");
            Assert.Equal(NotificationLink.upgrades, n.link);
        }

        [Fact(DisplayName = "the cash warning fires once when cash drops under a shift of wages, and again only a day later")]
        public void TheCashWarningFiresOnceWhenCashDropsUnderAShiftOfWages()
        {
            var h = Create();
            Quiet(h.s);
            var (_, run) = NetworkOf(h);
            int Count() => h.s.notifications.Count(n => n.title == CASH_TITLE);
            double need = EconomySystem.NextShiftWages(h.s);
            Assert.True(need > 500 && need < 5000, $"a shift's wages come to ${Js.S(need)}");
            h.s.economy.cash = Math.Ceiling(need) + 500;
            run(2);
            Assert.True(Count() == 0, "enough for the next shift: no warning");
            Assert.Equal(-1, h.s.cashWarnedAt);

            h.s.economy.cash = Math.Floor(need) - 1;
            run(2);
            Assert.Equal(1, Count());
            var n = Note(h.s, x => x.title == CASH_TITLE);
            Assert.Equal(NotificationSeverity.warning, n.severity);
            Assert.Equal(NotificationLink.performance, n.link);
            Assert.Null(n.entity);
            Assert.Matches(new Regex(@"\$[\d,]+ in the account against \$[\d,]+ for the next shift's wages\."), n.body);
            Assert.True(h.s.cashWarnedAt >= 0 && h.s.cashWarnedAt <= h.s.time);
            double warnedAt = h.s.cashWarnedAt;

            // the opening loads on the road pay out within the minute, so keep the balance short by hand
            h.s.economy.cash = Math.Floor(need) - 1;
            run(30);
            Assert.True(h.s.economy.cash < need, "still short");
            Assert.True(Count() == 1, "still short, but warned already today");
            Assert.Equal(warnedAt, h.s.cashWarnedAt);

            h.s.cashWarnedAt = h.s.time - DAY_SIM_SECONDS - 1;
            h.s.economy.cash = Math.Floor(need) - 1;
            run(2);
            Assert.True(Count() == 2, "a day on, it warns again");
        }

        [Fact(DisplayName = "the cash warning stays quiet during the guided shift and once the game is over")]
        public void TheCashWarningStaysQuietDuringTheGuidedShiftAndOnceTheGameIsOver()
        {
            var tut = Create(tutorial: true);
            Quiet(tut.s);
            tut.s.economy.cash = 0;
            NetworkOf(tut).run(5);
            Assert.True(tut.s.tutorial.active);
            Assert.Equal(0, tut.s.notifications.Count(n => n.title == CASH_TITLE));
            Assert.Equal(-1, tut.s.cashWarnedAt);

            var over = Create();
            Quiet(over.s);
            over.s.economy.cash = CREDIT_LIMIT - 1;
            NetworkOf(over).run(3);
            Assert.True(over.s.gameOver);
            Assert.Equal(0, over.s.notifications.Count(n => n.title == CASH_TITLE));
            Assert.Equal(-1, over.s.cashWarnedAt);
        }

        [Fact(DisplayName = "with two sites the warning is one for the company and counts both sites' wages")]
        public void WithTwoSitesTheWarningIsOneForTheCompanyAndCountsBothSitesWages()
        {
            var h = Create();
            Quiet(h.s);
            var (n, run) = NetworkOf(h);
            n.progress.level = 2;
            h.s.economy.cash = 100_000;
            Assert.True(n.OpenSite("riverside").ok);
            var riverside = n.States.FindFirst(st => st.siteId == "riverside");
            Quiet(riverside);
            double own = Math.Floor(EconomySystem.NextShiftWages(h.s));
            double both = Math.Ceiling(n.States.Sum(st => EconomySystem.NextShiftWages(st)));
            Assert.True(both > own + 100, "the second site has its own payroll");
            List<GameNotification> Warnings()
            {
                var o = new List<GameNotification>();
                foreach (var st in n.States) o.AddRange(st.notifications.Filter(x => x.title == CASH_TITLE));
                return o;
            }
            // enough for Southfield's shift alone, not for both sites
            h.s.economy.cash = own + 50;
            run(2);
            Assert.True(Warnings().Count == 1, "one warning for the company, not one per site");
            double quoted = double.Parse(new Regex(@"against \$([\d,]+) for").Match(Warnings()[0].body).Groups[1].Value.Replace(",", ""), CultureInfo.InvariantCulture);
            Assert.True(quoted == both, "it quotes the wages of every site together");
            Assert.True(h.s.cashWarnedAt >= 0);
            foreach (var st in n.States) Assert.True(st.cashWarnedAt == h.s.cashWarnedAt, $"{st.siteId} keeps the time of the warning");
            h.s.economy.cash = own + 50;
            run(30);
            Assert.True(Warnings().Count == 1, "still one that day");
        }

        [Fact(DisplayName = "going below zero and then deep into the credit line each raise one critical notice, once per crossing")]
        public void GoingBelowZeroAndThenDeepIntoTheCreditLineEachRaiseOneCriticalNotice()
        {
            var h = Create();
            Quiet(h.s);
            var (_, run) = NetworkOf(h);
            List<string> Titles() => h.s.notifications.Filter(x => x.severity == NotificationSeverity.critical).Map(x => x.title);
            h.s.economy.cash = 50;
            run(2);
            Assert.Empty(Titles()); // in the black: nothing
            h.s.economy.cash = -1;
            run(2);
            Assert.Equal(new[] { "Cash is below zero" }, Titles());
            var n = Note(h.s, x => x.title == "Cash is below zero");
            Assert.Equal(NotificationLink.performance, n.link);
            Assert.Matches(new Regex(@"allows \$15,000 of credit and freezes the account at −\$15,000"), n.body);
            Assert.Matches(new Regex(@"\$14,999 of credit is left\."), n.body);
            h.s.economy.cash = -9000;
            run(30);
            Assert.Equal(new[] { "Cash is below zero" }, Titles()); // still overdrawn: not told again
            h.s.economy.cash = -10_001;
            run(2);
            Assert.Equal(new[] { "Credit line nearly used up", "Cash is below zero" }, Titles());
            var deep = Note(h.s, x => x.title == "Credit line nearly used up");
            Assert.Matches(new Regex(@"^\$4,999 of the \$15,000 credit line is left; below −\$15,000 the bank freezes the account\."), deep.body);
            // back in the black and overdrawn again: a new crossing
            h.s.economy.cash = 2000;
            run(2);
            h.s.economy.cash = -5;
            run(2);
            Assert.Equal(2, Titles().Count(t => t == "Cash is below zero"));
            // the daily low-cash warning says how much of the line is left once overdrawn (the earlier one came at +$50)
            h.s.cashWarnedAt = h.s.time - DAY_SIM_SECONDS - 1;
            h.s.economy.cash = -5;
            run(2);
            var low = Note(h.s, x => x.title == CASH_TITLE);
            Assert.Matches(new Regex(@"^−\$5 in the account against .+ \$14,995 of the \$15,000 credit line is left\.$"), low.body);
            // a save loaded in debt is not a crossing
            h.s.economy.cash = -12_000;
            var m = new Network(new List<GameState> { h.s });
            for (int i = 0; i < 60; i++) m.Tick();
            Assert.True(Titles().Count == 3, "nothing new on load");
        }

        [Fact(DisplayName = "cash hovering at a credit threshold (a sale, then wages) is told once, not at every crossing")]
        public void CashHoveringAtACreditThresholdIsToldOnce()
        {
            var h = Create();
            Quiet(h.s);
            var (_, run) = NetworkOf(h);
            List<string> Titles() => h.s.notifications.Filter(x => x.severity == NotificationSeverity.critical).Map(x => x.title);
            h.s.economy.cash = -10_001;
            run(2);
            Assert.Equal(new[] { "Credit line nearly used up" }, Titles());
            foreach (var cash in new double[] { -9_990, -10_010, -9_500, -10_200 })
            {
                h.s.economy.cash = cash;
                run(2);
            }
            Assert.Equal(new[] { "Credit line nearly used up" }, Titles()); // told once while it hovers near the limit
            h.s.economy.cash = -8_000;
            run(2);
            h.s.economy.cash = -10_050;
            run(2);
            Assert.Equal(new[] { "Credit line nearly used up", "Credit line nearly used up" }, Titles()); // clear of it and back: a new crossing
            h.s.economy.cash = 300;
            run(2);
            foreach (var cash in new double[] { -40, 600, -20 })
            {
                h.s.economy.cash = cash;
                run(2);
            }
            Assert.True(Titles().Count(t => t == "Cash is below zero") == 0, "a few hundred either side of zero is not news");
        }

        [Fact(DisplayName = "a forklift blocked for more than 20 s is a bottleneck; a brief hold-up, a charging or a broken one is not")]
        public void AForkliftBlockedForMoreThan20sIsABottleneck()
        {
            var h = Create();
            Quiet(h.s);
            var f = h.s.forklifts["FL-01"];
            Bottleneck Item() => Views.Bottlenecks(h.s).FindFirst(b => b.id == "blocked:FL-01");
            f.status = ForkliftStatus.blocked;
            f.blockedFor = 5;
            Assert.Null(Item());
            f.blockedFor = 25;
            var b = Item();
            Assert.True(b != null, "listed");
            Assert.Equal(Tone.warn, b.tone);
            // in the words of its panel (ui-model/waiting.ts): what it waits for, and what to do when there is something
            Assert.Equal("FL-01: held up for 25 s", b.title);
            Assert.Equal("It drives on once the way ahead clears.", b.detail);
            IsEntity(EntityKind.forklift, "FL-01", b.entity);
            // held up behind a forklift that has broken down: it says so, and when it is back
            var o = h.s.forklifts["FL-02"];
            f.blockedBy = o.id;
            o.brokenUntil = h.s.time + 90;
            Assert.Matches(new Regex(@"^FL-02 has broken down in its way and is back in service at \d\d:\d\d"), Item().detail);
            o.brokenUntil = 0;
            f.blockedBy = null;
            f.status = ForkliftStatus.charging;
            Assert.True(Item() == null, "a forklift on a charger is not stuck in traffic");
            f.status = ForkliftStatus.blocked;
            f.brokenUntil = h.s.time + 100;
            Assert.True(Item() == null, "a breakdown is its own item");
            Assert.True(Views.Bottlenecks(h.s).Any(x => x.id == "broken:FL-01"));
        }

        [Fact(DisplayName = "the yard item leaves the guided shift’s outbound truck alone until the tutorial reaches it")]
        public void TheYardItemLeavesTheGuidedShiftsOutboundTruckAloneUntilTheTutorialReachesIt()
        {
            var h = Create(tutorial: true);
            Quiet(h.s);
            var @out = h.s.trucks[TUTORIAL_OUTBOUND_TRUCK];
            Assert.Equal(TruckStatus.queued, @out.status);
            Assert.Null(@out.assignedDock);
            Bottleneck Yard(GameState s) => Views.Bottlenecks(s).FindFirst(b => b.id == "yard");
            Assert.True(h.s.tutorial.active);
            Assert.True(Yard(h.s) == null, "before the loading step the tutorial has other instructions");
            @out.tutorial = true;
            h.s.tutorial.step = TUTORIAL_STEP.stock;
            Assert.True(Yard(h.s) == null, "the flag holds it back too");
            h.s.tutorial.step = TUTORIAL_STEP.load;
            var y = Yard(h.s);
            Assert.True(y != null, "at the loading step the yard item points at it");
            Assert.Equal($"{TUTORIAL_OUTBOUND_TRUCK} is waiting for a dock", y.title);
            IsEntity(EntityKind.truck, TUTORIAL_OUTBOUND_TRUCK, y.entity);

            var quick = Create(tutorial: false);
            Quiet(quick.s);
            var q = Yard(quick.s);
            Assert.True(q != null, "with no tutorial the item shows from the start");
            IsEntity(EntityKind.truck, TUTORIAL_OUTBOUND_TRUCK, q.entity);
            // a door it may use is free: assign it; every one taken: it goes to the next free, nothing to assign
            Assert.Matches(new Regex("Assign a dock"), q.detail);
            foreach (var d in quick.s.docks.ValuesInPlace)
            {
                d.truckId ??= "TRK-TAKEN";
                d.status = DockStatus.occupied;
            }
            var busy = Yard(quick.s);
            Assert.DoesNotMatch(new Regex("Assign a dock"), busy.detail);
            Assert.Matches(new Regex("Every door they may use is taken: they go to the next one free"), busy.detail);
        }

        [Fact(DisplayName = "order trucks queueing while a second conveyor door stands free: the yard item says that door could load orders (a classic site; never a hub)")]
        public void OrderTrucksQueueingWhileASecondConveyorDoorStandsFree()
        {
            // a parcel hub's inbound doors are in its north wall for good: none is spare there
            var @base = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 });
            var hub = InitialState.CreateSiteState("riverside", new SiteOpening { seed = 20481, time = 0, tick = 0, day = 1, cash = 50000, reputation = 80, progress = @base.progress });
            Assert.True(hub.docks.CountWhere(d => d.conveyor == DockConveyor.fitted) >= 2 && hub.building?.hub == true);
            Assert.True(Capacity.SpareConveyorDock(hub) == null, "a hub keeps every conveyor door");
            // a classic building (a career from before the hub) with two of its three doors on conveyors
            var s = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481, unit = false });
            foreach (var d in s.docks.ValuesInPlace)
            {
                if (d.id == "D1") d.mode = DockMode.outbound;
                else
                {
                    d.conveyor = DockConveyor.fitted;
                    d.mode = DockMode.inbound;
                    d.beltAt = 0;
                }
            }
            var belts = s.docks.Values.Filter(d => d.conveyor == DockConveyor.fitted);
            Assert.Equal(2, belts.Count);
            Assert.Equal((int)Js.Max(belts.Map(d => (double)d.number)), Capacity.SpareConveyorDock(s)?.number);
            // both order doors taken, an order truck waiting in staging, the conveyor doors free
            foreach (var d in s.docks.ValuesInPlace)
                if (d.conveyor == null)
                {
                    d.truckId = "TRK-TAKEN";
                    d.status = DockStatus.occupied;
                }
            var t = s.trucks.Find(x => x.direction == TruckDirection.outbound) ?? s.trucks.Values[0];
            t.direction = TruckDirection.outbound;
            t.spawned = true;
            t.status = TruckStatus.queued;
            t.assignedDock = null;
            t.stall = 0;
            var y = Views.Bottlenecks(s).FindFirst(b => b.id == "yard");
            Assert.Matches(new Regex("Every door they may use is taken"), y.detail);
            Assert.True(y.detail.Contains($"Dock {Capacity.SpareConveyorDock(s).number} has a conveyor, so it takes deliveries only: with the conveyor taken out (its panel) it loads orders too"), y.detail);
            // with one conveyor door only, there is none to spare
            Capacity.SpareConveyorDock(s).conveyor = null;
            Assert.Null(Capacity.SpareConveyorDock(s));
            Assert.DoesNotMatch(new Regex("has a conveyor"), Views.Bottlenecks(s).FindFirst(b => b.id == "yard").detail);
        }
    }
}
