using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The HUD for round 8's gameplay feature enhancements (Config/Gameplay8): the Contracts tab's Spot work, the Stock tab's
    /// Overflow store and the line a spot job's or an overflow trip's shipment panel shows. Each is drawn from a Sim/UiModel
    /// view (Gameplay8Views) and called from its page or panel with one line.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>The Contracts tab's Spot work: the switch, the offers open (take or turn down) and the jobs taken.</summary>
        void SpotSection(VisualElement c, GameState s)
        {
            var v = Gameplay8Views.Spot(s);
            if (!v.available && !v.on && v.jobs.Count == 0) return;
            var cmd = runner.Commands;
            var sec = Ui.Section(c, "Spot work", v.aside);
            var row = Ui.Row(8);
            row.style.marginTop = 2;
            var text = StylePa.Text(v.text, Theme.FsCaption, v.on ? Theme.Blue700 : Theme.Ink500, v.on ? 700 : 500, false);
            bool on = v.on;
            var toggle = StylePa.Switch(on, () => Ping(cmd.SetSpotWork(!on)), "Take spot work");
            toggle.SetEnabled(v.available || on);
            Ui.Kids(row, Ui.Grow(text), toggle);
            sec.Add(row);
            foreach (var o in v.offers) SpotOfferView(sec, o);
            if (v.jobs.Count > 0)
            {
                var head = StylePa.Text("JOBS TAKEN", Theme.FsXs, Theme.Ink500, 700);
                head.style.letterSpacing = 0.66f;
                head.style.marginTop = 10;
                sec.Add(head);
                foreach (var j in v.jobs)
                {
                    var r = Ui.Row(9);
                    StylePa.ListRow(r, sec, 40);
                    var name = new VisualElement();
                    name.Add(StylePa.Text(j.title, Theme.FsMeta, Theme.Ink800, 600));
                    name.Add(StylePa.Text(j.text, Theme.FsCaption, Theme.Ink500, 500));
                    var pay = StylePa.Text(j.pay, Theme.FsMeta, j.tone == Tone.warn ? Theme.Amber700 : Theme.Green700, 700, false);
                    var chip = Ui.Chip(j.chip, j.tone);
                    Ui.Kids(r, Ui.Grow(name), pay, chip);
                    string sid = j.shipmentId;
                    if (sid != null && s.shipments[sid] != null)
                    {
                        r.tooltip = $"Open {sid}";
                        r.RegisterCallback<ClickEvent>(_ => FollowYardLink(new EntityRef(EntityKind.shipment, sid)));
                    }
                    sec.Add(r);
                }
            }
            if (!string.IsNullOrEmpty(v.hint)) Hint(sec, v.hint);
        }

        /// <summary>One spot work offer: what it is, what it pays, when it closes, and its buttons.</summary>
        void SpotOfferView(VisualElement parent, SpotOfferCard o)
        {
            var cmd = runner.Commands;
            var box = PaClientBox(parent, o.night ? Theme.Blue500 : Theme.Ink150);
            box.style.marginTop = 8;
            CardTop(box, o.kindName, o.customer, o.night ? "Night work" : "Spot", o.night ? Tone.accent : Tone.info);
            var what = StylePa.Text(o.summary, Theme.FsMeta, Theme.Ink800, 600);
            what.style.marginTop = 6;
            box.Add(what);
            var payRow = Ui.Row(8);
            payRow.style.marginTop = 5;
            Ui.Kids(payRow, Ui.Grow(StylePa.Text(o.split ?? "Paid when the order is delivered", Theme.FsCaption, Theme.Ink500, 500)), StylePa.Text(o.pay, Theme.FsMeta, Theme.Green700, 700, false));
            box.Add(payRow);
            if (o.refusal != null)
            {
                var why = StylePa.Text(o.refusal, Theme.FsCaption, Theme.Amber700, 600);
                why.style.marginTop = 4;
                box.Add(why);
            }
            string id = o.id;
            var foot = Foot(box, o.closes, o.closing);
            Ui.Kids(foot, StylePa.Btn("Turn down", () => Ping(cmd.DeclineSpot(id)), StylePa.Kind.Ghost),
                StylePa.Btn("Take it", () => Ping(cmd.AcceptSpot(id)), StylePa.Kind.Primary, o.refusal == null, o.refusal));
            parent.Add(box);
        }

        /// <summary>The Stock tab's Overflow store: how full the racks are, a line per product with its sends and call-back, and the automatic call-back.</summary>
        void OverflowSection(VisualElement c, GameState s)
        {
            var v = Gameplay8Views.Store(s);
            if (!v.show) return;
            var cmd = runner.Commands;
            var sec = Ui.Section(c, "Overflow store", v.aside);
            var full = Ui.Row(8);
            full.style.marginTop = 2;
            var ft = StylePa.Text(v.fullText, Theme.FsCaption, v.fullTone == Tone.bad ? Theme.Red700 : v.fullTone == Tone.warn ? Theme.Amber700 : Theme.Ink500, 700, false);
            bool auto = v.auto;
            var toggle = StylePa.Switch(auto, () => Ping(cmd.SetOverflowAuto(!auto)), "Call back what an order is short of");
            Ui.Kids(full, Ui.Grow(ft), StylePa.Text("Call back for short orders", Theme.FsCaption, auto ? Theme.Blue700 : Theme.Ink500, auto ? 700 : 500, false), toggle);
            sec.Add(full);
            foreach (var r in v.rows)
            {
                var row = Ui.Row(6);
                StylePa.ListRow(row, sec, 40);
                var name = new VisualElement();
                name.Add(StylePa.Text(r.name, Theme.FsMeta, Theme.Ink800, 600));
                name.Add(StylePa.Text(r.text, Theme.FsCaption, r.tone == Tone.warn ? Theme.Amber700 : r.tone == Tone.info ? Theme.Blue700 : Theme.Ink500, 500));
                row.Add(Ui.Grow(name));
                string sku = r.sku;
                for (int i = 0; i < r.sends.Count; i++)
                {
                    int n = r.sends[i];
                    string why = r.sendRefusals[i];
                    row.Add(StylePa.Btn($"Send {n}", () => Ping(cmd.SendToOverflow(sku, n)), StylePa.Kind.Ghost, why == null, why ?? $"Send {n} free pallets to the store ({Format.FmtMoney(Sim.Systems.OverflowStore.TripFee(n))})"));
                }
                int back = r.recall;
                if (back > 0)
                    row.Add(StylePa.Btn($"Call back {back}", () => Ping(cmd.RecallFromOverflow(sku, back)), StylePa.Kind.Secondary, r.recallRefusal == null, r.recallRefusal ?? $"Bring the {back} back ({Format.FmtMoney(Sim.Systems.OverflowStore.TripFee(back))})"));
                sec.Add(row);
            }
            Hint(sec, v.hint);
        }

        /// <summary>A shipment panel's line for a spot job's or an overflow trip's shipment.</summary>
        void Gameplay8Kv(VisualElement kvs, GameState s, Shipment sh)
        {
            var v = Gameplay8Views.Label(s, sh);
            if (v == null) return;
            TruckUi.Kv(kvs, v.label, v.text);
        }

        /// <summary>The Contracts tab's count of spot work offers open.</summary>
        static int SpotBadge(GameState s) => Gameplay8Views.SpotOffers(s);
    }
}
