using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The HUD for gameplay depth, round 3 (PolicySystem and its views): Staff tab → Pay and bonus. Each section is drawn
    /// from a Sim/UiModel view and called from its page with one line, so the pages themselves barely change.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>Staff tab → Pay and bonus: the site's pay against the market, and the pallet bonus shift by shift.</summary>
        void PaySection(VisualElement c, GameState s)
        {
            var cmd = runner.Commands;
            var v = PolicyViews.PayAndBonus(s);
            var body = Ui.Section(c, "Pay and bonus", v.bonusToday > 0 ? $"bonus today {Format.FmtMoney(v.bonusToday)}" : null);
            var current = v.options.First(o => o.current);
            var seg = Ui.Segmented(current.id, v.options.Select(o => (o.id, o.label)).ToArray(), level => Ping(cmd.SetPay(level)));
            seg.style.alignSelf = Align.Stretch;
            body.Add(seg);
            var blurb = StylePa.Text(current.blurb, Theme.FsCaption, Theme.Ink500);
            blurb.style.marginTop = 6;
            body.Add(blurb);
            // a day's rostered wages at each level, the one in force bold
            var days = Ui.Row(12);
            days.style.marginTop = 6;
            foreach (var o in v.options)
            {
                var l = StylePa.Text($"{o.label}: {Format.FmtMoney(o.perDay)}/day", Theme.FsCaption, o.current ? Theme.Ink900 : Theme.Ink500, o.current ? 700 : 500, false);
                Ui.Kids(days, l);
            }
            body.Add(days);
            Hint(body, $"{v.summary} A cut takes effect at once and your Experts take it badly: each is strained a step for every level it falls.");

            // the pallet bonus: a switch per shift, the shift on duty tinted
            var head = StylePa.Text("Pallet bonus", Theme.FsMeta, Theme.Ink900, 700);
            head.style.marginTop = 12;
            body.Add(head);
            foreach (var b in v.bonus)
            {
                var row = Ui.Row(8);
                row.style.marginTop = 4;
                row.style.minHeight = 28;
                Ui.Pad(row, 2, 6);
                if (b.current)
                {
                    row.style.backgroundColor = Theme.Blue50;
                    Ui.Round(row, 7);
                }
                var label = StylePa.Text($"{b.label} shift{(b.current ? " · on duty" : "")}", Theme.FsMeta, Theme.Ink800, 600, false);
                var state = StylePa.Text(b.on ? "Bonus" : "Wages only", Theme.FsCaption, b.on ? Theme.Green700 : Theme.Ink500, 600, false);
                var shift = b.shift;
                bool on = b.on;
                var toggle = StylePa.Switch(on, () => Quiet(() => cmd.SetBonus(shift, !on)), $"Pallet bonus on the {b.label.ToLowerInvariant()} shift");
                Ui.Kids(row, Ui.Grow(label), state, toggle);
                body.Add(row);
            }
            Hint(body, v.bonusText);
        }
    }
}
