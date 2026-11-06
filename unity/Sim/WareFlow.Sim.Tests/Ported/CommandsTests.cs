using System.Collections.Generic;
using Xunit;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Group3Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/commands.test.ts: the player's commands (upgrades, reorders, dock assignment, task policy).</summary>
    public class CommandsTests
    {
        [Fact(DisplayName = "an extra dock is built into the layout and paid for")]
        public void AnExtraDockIsBuiltIntoTheLayoutAndPaidFor()
        {
            var h = Create();
            double cost = Upgrades.UpgradeCost(Upgrades.UPGRADE_BY_ID[UpgradeId.extraDock], 0);
            double cash = h.s.economy.cash;
            var r = h.cmd.PurchaseUpgrade(UpgradeId.extraDock);
            Ok(r.ok, r.message);
            Assert.Equal(cash - cost, h.s.economy.cash);
            Ok(h.s.docks["D4"] != null);
            Assert.Equal(4, Site.GetLayout(h.s).docks.Count);
            foreach (var sid in Site.GetLayout(h.s).docks[3].stageSlots) Ok(h.s.slots[sid] != null, $"{sid} has state");
        }

        [Fact(DisplayName = "more storage adds rack positions")]
        public void MoreStorageAddsRackPositions()
        {
            var h = Create();
            int before = Site.GetLayout(h.s).capacity;
            h.cmd.PurchaseUpgrade(UpgradeId.expandedStorage);
            Ok(Site.GetLayout(h.s).capacity > before);
        }

        [Fact(DisplayName = "a new forklift joins the fleet and the running costs")]
        public void ANewForkliftJoinsTheFleetAndTheRunningCosts()
        {
            var h = Create();
            h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            Assert.Equal(3, h.s.forklifts.Keys.Count);
            Ok(h.s.forklifts["FL-03"] != null);
        }

        [Fact(DisplayName = "a purchase is shown as well as logged, with what this site got and the way to what is left to do")]
        public void APurchaseIsShownAsWellAsLogged()
        {
            var h = Create();
            h.sim.DrainEffects();
            Ok(h.cmd.PurchaseUpgrade(UpgradeId.extraDock).ok);
            var toast = h.sim.DrainEffects().FindFirst(e => e.type == "toast") as ToastEffect;
            Ok(toast != null && toast.type == "toast", "a toast says what was bought");
            Assert.Equal($"Upgrade: {Upgrades.UPGRADE_BY_ID[UpgradeId.extraDock].name}", toast.title);
            Match(toast.body ?? "", "dock checker");
            Assert.True(toast.link == NotificationLink.staff, "it opens the Staff tab, where the checker is added");
        }

        [Fact(DisplayName = "upgrades need cash and the right network level")]
        public void UpgradesNeedCashAndTheRightNetworkLevel()
        {
            var h = Create();
            h.s.economy.cash = 100;
            Assert.False(h.cmd.PurchaseUpgrade(UpgradeId.extraDock).ok);
            h.s.economy.cash = 1e6;
            var r = h.cmd.PurchaseUpgrade(UpgradeId.coldRoom);
            Assert.False(r.ok);
            Match(r.message, "level 3");
            for (int i = 0; i < 2; i++) h.cmd.PurchaseUpgrade(UpgradeId.extraDock);
            Assert.False(h.cmd.PurchaseUpgrade(UpgradeId.extraDock).ok, "maximum reached");
        }

        [Fact(DisplayName = "an expedited reorder books one truck: not while a delivery of the product is already booked, not for a product under no contract, not past the credit line")]
        public void AnExpeditedReorderBooksOneTruck()
        {
            var h = Create();
            Quiet(h.s);
            List<Shipment> Inbound() => h.s.shipments.Values.Filter(sh => sh.type == ShipmentType.inbound && sh.status != ShipmentStatus.delivered && sh.status != ShipmentStatus.cancelled);
            // the opening delivery on the road already carries boxes
            var booked = Inbound().FindFirst(sh => sh.lines.Any(l => l.sku == "BX-M"));
            Ok(booked != null, "a delivery of BX-M is on its way");
            var r = h.cmd.ReorderSku("BX-M");
            Assert.False(r.ok);
            Match(r.message, $"^{Esc(booked.id)} already brings .+ and (arrives in about \\d+ min|is at the site now)\\.$");
            // a product nobody takes (the solvent can be stored here, it just has no client)
            Ok(!h.s.activeSkus.Contains("SLV-H"));
            Match(h.cmd.ReorderSku("SLV-H").message, "^No active client takes .+: it is not under contract right now\\.$");
            // past the credit line
            Ok(h.s.activeSkus.Contains("WTR-24") && !Inbound().Any(sh => sh.lines.Any(l => l.sku == "WTR-24")));
            h.s.economy.cash = CREDIT_LIMIT + ECONOMY.reorderFee - 1;
            var @short = h.cmd.ReorderSku("WTR-24");
            Assert.False(@short.ok);
            Match(@short.message, "credit line; \\$449 of credit is left");
            Assert.True(Inbound().Count == 1, "nothing was booked");
            // with the fee covered it books once; the second click finds that truck already booked
            h.s.economy.cash = 5000;
            Ok(h.cmd.ReorderSku("WTR-24").ok);
            Assert.Equal(5000 - ECONOMY.reorderFee, h.s.economy.cash);
            Assert.Equal(2, Inbound().Count);
            var twice = h.cmd.ReorderSku("WTR-24");
            Assert.False(twice.ok);
            Match(twice.message, "already brings");
            Assert.True(h.s.economy.cash == 5000 - ECONOMY.reorderFee, "the fee was taken once");
        }

        [Fact(DisplayName = "dock assignment validates its inputs")]
        public void DockAssignmentValidatesItsInputs()
        {
            var h = Create(tutorial: true);
            Assert.False(h.cmd.AssignDock("TRK-0000", "D2").ok);
            Assert.False(h.cmd.AssignDock("TRK-2481", "D9").ok);
            Assert.False(h.cmd.AssignDock("TRK-2206", "D2").ok, "already docked elsewhere");
        }

        [Fact(DisplayName = "task policy changes which work comes first")]
        public void TaskPolicyChangesWhichWorkComesFirst()
        {
            var h = Create();
            Ok(h.cmd.SetTaskPolicy(TaskPolicy.inbound).ok);
            Assert.Equal(TaskPolicy.inbound, h.s.settings.taskPolicy);
            Ok(h.cmd.SetChargeThreshold(35).ok);
            Assert.Equal(35, h.s.settings.chargeThreshold);
            Assert.True(h.s.settings.forkliftsPerDoor == 2, "two per door to start with");
            Ok(h.cmd.SetForkliftsPerDoor(1).ok);
            Assert.Equal(1, h.s.settings.forkliftsPerDoor);
            Ok(h.cmd.SetForkliftsPerDoor(3).ok, "anything but one means two");
            Assert.Equal(2, h.s.settings.forkliftsPerDoor);
        }
    }
}
