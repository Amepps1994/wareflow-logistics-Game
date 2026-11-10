using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.KeyAccounts;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Depth3
{
    /// <summary>Key accounts (Config.KeyAccounts, KeyAccountSystem): a client's work first, within the site's slots.</summary>
    public class KeyAccountTests
    {
        [Fact(DisplayName = "a key account's jobs gain the boost in dispatch; other clients' and a site naming none dispatch as before")]
        public void Boost()
        {
            var h = Create();
            bool Ours(Task t) => t.shipmentId != null && h.s.shipments[t.shipmentId]?.contractId != null;
            Assert.True(h.Run(6000, () => h.s.tasks.Values.Any(Ours)), "a client's job to dispatch");
            var task = h.s.tasks.Values.First(Ours);
            Assert.NotNull(task);
            var sh = h.s.shipments[task.shipmentId];
            double before = TaskSystem.EffectivePriority(h.Ctx(), task);
            Assert.Equal(0, KeyAccountSystem.KeyBoost(h.s, sh));
            Assert.True(h.cmd.SetKeyAccount(sh.contractId, true).ok);
            Assert.Equal(before + KEY.boost, TaskSystem.EffectivePriority(h.Ctx(), task), 9);
            var other = h.s.tasks.Values.FirstOrDefault(t => t.shipmentId != null && h.s.shipments[t.shipmentId]?.contractId is string cid && cid != sh.contractId);
            if (other != null) Assert.Equal(0, KeyAccountSystem.KeyBoost(h.s, h.s.shipments[other.shipmentId]));
            Assert.True(h.cmd.SetKeyAccount(sh.contractId, false).ok);
            Assert.Equal(before, TaskSystem.EffectivePriority(h.Ctx(), task), 9);
            Assert.Null(h.s.contracts.active[sh.contractId].key);
        }

        [Fact(DisplayName = "one key account, and one more for each account manager in the office, up to three")]
        public void Slots()
        {
            var h = Create();
            Quiet(h.s);
            var ids = h.s.contracts.active.Values.Select(c => c.id).ToList();
            Assert.True(ids.Count >= 2);
            Assert.Equal(1, KeyAccountSystem.Slots(h.s));
            Assert.True(h.cmd.SetKeyAccount(ids[0], true).ok);
            var r = h.cmd.SetKeyAccount(ids[1], true);
            Assert.False(r.ok);
            Assert.Contains("account manager", r.message);
            Assert.False(PolicyViews.KeyAccount(h.s, ids[1]).can);
            h.s.staffing.office[OfficeRole.sales] = 1;
            Assert.Equal(2, KeyAccountSystem.Slots(h.s));
            Assert.True(h.cmd.SetKeyAccount(ids[1], true).ok);
            h.s.staffing.office[OfficeRole.sales] = 5;
            Assert.Equal(KEY.max, KeyAccountSystem.Slots(h.s));
        }

        [Fact(DisplayName = "a key account is kept in the save")]
        public void Saved()
        {
            var h = Create();
            Quiet(h.s);
            var id = h.s.contracts.active.Values.First().id;
            Assert.True(h.cmd.SetKeyAccount(id, true).ok);
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            Assert.True(back.state.contracts.active[id].key);
        }
    }
}
