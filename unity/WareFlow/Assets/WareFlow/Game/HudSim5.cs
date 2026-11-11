using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The HUD for stock control and the racking (round 5, Sim/Config/StockControl): the Stock tab's Stock control and
    /// Racking sections, the pallet panel's notes and the rack position panel's damage note. Every figure and sentence comes
    /// from Sim/UiModel/StockControlViews; each piece is called from its page with one line.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>Stock tab → Stock control (record accuracy, goods in, the cycle counts switch) and Racking (the damaged bays).</summary>
        void StockControlSection(VisualElement c, GameState s)
        {
            var v = StockControlViews.Of(s);
            var cmd = runner.Commands;
            var body = Ui.Section(c, "Stock control", v.countsToday > 0 ? Format.Plural(v.countsToday, "count") + " today" : null);
            if (v.accuracy != null)
            {
                var kvs = new VisualElement();
                var acc = KvRow(kvs, "Record accuracy", v.accuracy, Theme.ToneInk(v.accuracyTone), false, true);
                acc.tooltip = v.accuracyText;
                body.Add(kvs);
            }
            var at = StylePa.Text(v.accuracyText, Theme.FsCaption, Theme.Ink500);
            at.style.marginTop = 2;
            body.Add(at);
            var gi = StylePa.Text(v.goodsIn, Theme.FsCaption, v.goodsInTone == Tone.warn ? Theme.Amber700 : Theme.Ink700, 600);
            gi.style.marginTop = 6;
            body.Add(gi);
            if (v.shortShipped != null)
            {
                var ss = StylePa.Text(v.shortShipped, Theme.FsCaption, Theme.Red700, 600);
                ss.style.marginTop = 4;
                body.Add(ss);
            }
            if (v.countsHere)
            {
                var row = Ui.Row(8);
                row.style.marginTop = 8;
                row.style.minHeight = 28;
                var label = StylePa.Text("Cycle counts", Theme.FsMeta, Theme.Ink800, 600, false);
                var state = StylePa.Text(v.countsOn ? "On" : "Off", Theme.FsCaption, v.countsOn ? Theme.Green700 : Theme.Ink500, 600, false);
                bool on = v.countsOn;
                var toggle = StylePa.Switch(on, () => Quiet(() => cmd.SetCycleCounts(!on)), "Cycle counts");
                Ui.Kids(row, Ui.Grow(label), state, toggle);
                body.Add(row);
            }
            var ct = StylePa.Text(v.countsText, Theme.FsCaption, Theme.Ink500);
            ct.style.marginTop = 4;
            body.Add(ct);
            if (v.allowance != null)
            {
                var al = StylePa.Text(v.allowance, Theme.FsCaption, StylePa.TextInk(v.allowanceTone), 600);
                al.style.marginTop = 6;
                body.Add(al);
            }
            Hint(body, v.hint);
            // a parcel hub's holding rows stand on the floor: no racking section there
            if (!v.racked) return;

            var rack = Ui.Section(c, "Racking", v.racking.Count > 0 ? $"{v.racking.Count} bay{(v.racking.Count == 1 ? "" : "s")} out of use" : null);
            foreach (var r in v.racking)
            {
                var row = Ui.Row(9);
                StylePa.ListRow(row, rack, 40);
                var name = new VisualElement();
                name.Add(StylePa.Text(r.label, Theme.FsMeta, Theme.Ink800, 600));
                name.Add(StylePa.Text(r.text, Theme.FsCaption, Theme.Ink500, 500));
                Ui.Kids(row, Ui.Grow(name), Ui.Chip(r.grade, r.tone));
                if (r.slotId != null) PointsAt(row, new EntityRef(EntityKind.slot, r.slotId));
                rack.Add(row);
            }
            Hint(rack, v.rackingText);
        }

        /// <summary>The pallet panel's stock-control notes under its details: signed for unchecked, last counted, its bay's racking.</summary>
        static void PalletStockNotes(VisualElement det, GameState s, Pallet p)
        {
            foreach (var n in StockControlViews.PalletNotes(s, p)) FloorUi.Hint(det, n);
        }

        /// <summary>A rack position's panel: its bay's racking damaged and out of use, when it is.</summary>
        static void RackingNote(VisualElement c, GameState s, string slotId)
        {
            var d = Racking.DamageAt(s, slotId);
            if (d?.foundAt == null) return;
            var row = StockControlViews.Racking(s).FirstOrDefault(r => r.id == d.id);
            if (row != null) FloorUi.Note(c, $"Racking damaged ({row.grade.ToLowerInvariant()}): {row.text}.", row.tone);
        }

        /// <summary>
        /// The batch pictures' steps for this round (HudShotHooks "sim5:…"): "count" (the game runs on until a cycle count is
        /// under way and its forklift is selected), "amber", "red" and "collapse" (a knock to the racking of that grade at the
        /// first loaded rack position, its position selected), "short" (a rack pallet made short and signed for unchecked,
        /// selected), "countsoff" and "countson", and "scroll" (the open page scrolled to Stock control). What came of each to the log.
        /// </summary>
        void ShotSim5(string arg)
        {
            var cmd = runner.Commands;
            Sim.Commands.CommandResult r = null;
            string picked = null;
            var kind = EntityKind.forklift;
            switch (arg)
            {
                case "count":
                    picked = ShotUntil(st => st.stock?.countTask != null && st.tasks[st.stock.countTask]?.status == TaskStatus.active ? st.tasks[st.stock.countTask].forkliftId : null);
                    break;
                case "amber":
                case "red":
                case "collapse":
                {
                    var grade = arg == "amber" ? RackGrade.amber : arg == "red" ? RackGrade.red : RackGrade.collapsed;
                    r = cmd.DebugRackStrike(grade);
                    var st = runner.Net.Active.state;
                    var d = st.stock?.racking?.LastOrDefault();
                    if (d != null && d.slots.Count > 0)
                    {
                        kind = EntityKind.slot;
                        picked = d.slots.FirstOrDefault(id => !string.IsNullOrEmpty(st.slots[id]?.palletId)) ?? d.slots[0];
                    }
                    break;
                }
                case "short":
                {
                    r = cmd.DebugShortPallet();
                    var st = runner.Net.Active.state;
                    kind = EntityKind.pallet;
                    picked = st.pallets.Values.FirstOrDefault(p => p.uncheckedAt != null && p.units != p.recordedUnits)?.id;
                    break;
                }
                case "countsoff":
                    r = cmd.SetCycleCounts(false);
                    break;
                case "countson":
                    r = cmd.SetCycleCounts(true);
                    break;
                case "scroll":
                    // the open page scrolled to the Stock control section (a step cannot hold the space in its name)
                    ShotScrollTo("Stock control");
                    break;
            }
            if (picked != null) Select(new EntityRef(kind, picked));
            panelDirty = true;
            Debug.Log($"WareFlow HUD shot: sim5:{arg} -> {picked ?? "nothing selected"}{(r != null ? $" ({(r.ok ? "ok" : "refused")}: {r.message})" : "")} at {Format.ClockString(runner.Net.Active.state.time)}");
        }
    }
}
