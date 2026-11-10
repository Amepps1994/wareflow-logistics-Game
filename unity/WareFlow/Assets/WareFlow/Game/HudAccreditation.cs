using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The Company tab's accreditations (round 5, new features): a card for each scheme at the site on screen, with what it
    /// needs, what it opens, its certificate or audit, the auditor's findings, and the two ways to book (announced for the
    /// next morning, or unannounced). Every figure and sentence comes from Sim/UiModel/AccreditationViews.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>An audit booking waiting for its second press (it spends the fee and cannot be taken back).</summary>
        readonly ConfirmGate auditConfirm = new ConfirmGate();

        void AccreditationSection(VisualElement c, GameState s)
        {
            var v = AccreditationViews.View(s);
            var body = Ui.Section(c, "Accreditations", v.held > 0 ? $"{v.held} held at {v.site}" : v.site);
            body.Add(StylePa.Text(v.intro, Theme.FsCaption, Theme.Ink500));
            if (v.elsewhere.Count > 0)
            {
                var other = StylePa.Text($"At the other sites: {string.Join(" · ", v.elsewhere)}.", Theme.FsCaption, Theme.Ink600, 600);
                other.style.marginTop = 4;
                body.Add(other);
            }
            foreach (var card in v.cards) SchemeCardView(body, card);
        }

        void SchemeCardView(VisualElement parent, SchemeCard card)
        {
            bool held = card.state == SchemeState.certified || card.state == SchemeState.renewal;
            bool locked = card.state == SchemeState.locked;
            var face = held ? Theme.Green50 : card.state == SchemeState.auditing || card.state == SchemeState.booked ? Theme.Blue50 : Theme.Paper;
            var edge = held ? Theme.Green100 : card.state == SchemeState.auditing || card.state == SchemeState.booked ? Theme.Blue100 : card.state == SchemeState.lapsed ? Theme.Amber100 : Theme.Ink150;
            var box = StylePa.Box(face, edge);
            StylePa.Pad(box, 10, 12, 10, 12);
            box.style.marginTop = 8;
            if (locked) box.style.opacity = 0.75f;
            // the head: the rosette, the scheme's name, and its grade while a certificate runs
            var head = Ui.Row(8);
            var mark = new AwardGlyph(held ? Theme.Green600 : locked ? Theme.Ink400 : Theme.Violet500, 18);
            Ui.Kids(head, mark, Ui.Grow(StylePa.Text(card.title, Theme.FsBody, Theme.Ink900, 700)));
            if (card.grade != null) head.Add(Ui.Chip($"Grade {card.grade}", held ? Tone.good : Tone.info));
            box.Add(head);
            var blurb = StylePa.Text(card.blurb, Theme.FsCaption, Theme.Ink500);
            blurb.style.marginTop = 3;
            box.Add(blurb);
            var opens = StylePa.Text(card.opens, Theme.FsCaption, Theme.Green700, 600);
            opens.style.marginTop = 4;
            box.Add(opens);
            // where it stands
            var status = StylePa.Text(card.status, Theme.FsMeta, card.tone == Tone.warn ? Theme.Amber700 : card.tone == Tone.good ? Theme.Green700 : card.tone == Tone.info ? Theme.Blue700 : Theme.Ink700, 700);
            status.style.marginTop = 6;
            box.Add(status);
            if (card.state == SchemeState.auditing)
            {
                var bar = Ui.Bar(card.share, Tone.info, -1, 5);
                bar.style.marginTop = 5;
                box.Add(bar);
            }
            // what it needs first, ticked off (only while something is still missing)
            bool missing = false;
            foreach (var n in card.needs) missing |= !n.met;
            if (missing && !held)
                foreach (var n in card.needs)
                {
                    var r = Ui.Row(6);
                    r.style.marginTop = 3;
                    Ui.Kids(r, n.met ? OvCircleCheck(Theme.Green600, 13) : OvRing(false, 11), Ui.Grow(StylePa.Text(n.text, Theme.FsCaption, n.met ? Theme.Ink600 : Theme.Ink800, n.met ? 400 : 600)));
                    box.Add(r);
                }
            // the auditor's findings: the audit under way, or the last one
            if (card.findings.Count > 0)
            {
                var fh = StyleOv.T(card.findingsHead.ToUpperInvariant(), Theme.FsCaption, Theme.Ink400, 700, false);
                fh.style.letterSpacing = Theme.FsCaption * 0.06f;
                fh.style.marginTop = 8;
                box.Add(fh);
                int shown = 0;
                foreach (var f in card.findings)
                {
                    if (shown++ >= 6)
                    {
                        box.Add(StylePa.Text($"… and {card.findings.Count - 6} more", Theme.FsCaption, Theme.Ink500));
                        break;
                    }
                    bool major = f.StartsWith("Major");
                    var t = StylePa.Text(f, Theme.FsCaption, major ? Theme.Red700 : Theme.Ink600, major ? 600 : 400);
                    t.style.marginTop = 2;
                    box.Add(t);
                }
            }
            // the foot: what the auditor looks at, the fee and the two ways to book
            bool bookable = card.state == SchemeState.open || card.state == SchemeState.renewal || card.state == SchemeState.lapsed || card.state == SchemeState.locked;
            if (bookable && card.state != SchemeState.locked)
            {
                var focus = StylePa.Text(card.focus, Theme.FsCaption, Theme.Ink500);
                focus.style.marginTop = 6;
                box.Add(focus);
                var foot = Ui.Row(6);
                foot.style.marginTop = 6;
                var fee = StylePa.Text($"{card.fee} an audit", Theme.FsMeta, card.blocker == null ? Theme.Ink900 : Theme.Red700, 800, false);
                Ui.Kids(foot, Ui.Grow(fee));
                foot.Add(BookButton(card, false));
                foot.Add(BookButton(card, true));
                box.Add(foot);
                if (card.blocker != null)
                {
                    var why = StylePa.Text(card.blocker, Theme.FsCaption, Theme.Red700);
                    why.style.marginTop = 3;
                    box.Add(why);
                }
            }
            else if (locked && card.blocker != null && !missing)
            {
                var r = Ui.Row(5);
                r.style.marginTop = 5;
                Ui.Kids(r, LockIcon(Theme.Ink500), Ui.Grow(StylePa.Text(card.blocker, Theme.FsCaption, Theme.Ink500)));
                box.Add(r);
            }
            parent.Add(box);
        }

        Button BookButton(SchemeCard card, bool unannounced)
        {
            string key = $"{card.id}|{(unannounced ? "u" : "a")}";
            bool armed = auditConfirm.Armed(key, Time.unscaledTime);
            string id = card.id;
            string label = armed ? "Confirm" : unannounced ? "Unannounced" : card.state == SchemeState.renewal ? "Book renewal" : "Book audit";
            string tip = card.blocker ?? (armed
                ? $"Press again to pay {card.fee} and book"
                : unannounced
                    ? $"The auditor comes without warning on one of the next {Js.S(Accreditation.UNANNOUNCED_DAYS)} days: a pass earns a \"+\" grade and more reputation"
                    : "The auditor comes at 08:00 tomorrow (this morning if booked before 06:00) for eight hours");
            var b = StylePa.Btn(label, () => BookAudit(id, unannounced), armed ? StylePa.Kind.Danger : unannounced ? StylePa.Kind.Secondary : StylePa.Kind.Primary, card.blocker == null, tip);
            b.style.marginLeft = 6;
            return b;
        }

        /// <summary>Book: the first press arms it (it spends the fee and cannot be undone), the second books it.</summary>
        void BookAudit(string id, bool unannounced)
        {
            panelDirty = true;
            if (!auditConfirm.Press($"{id}|{(unannounced ? "u" : "a")}", Time.unscaledTime)) return;
            Run(() => Warned(runner.Commands.BookAudit(id, unannounced)));
        }

        /// <summary>The offer card's line when an accreditation priced the offer (HudPages2.OfferCardView).</summary>
        void AccreditedRow(List<(string, string)> rows, string offerId)
        {
            var s = runner?.Net?.Active?.state;
            var o = s?.contracts.offers.FindFirst(x => x.id == offerId);
            string line = AccreditationViews.OfferLine(o);
            if (line != null) rows.Add(("Certified", line));
        }
    }

    /// <summary>A rosette (lucide's award), the accreditations' mark, drawn with the painter like the floor glyphs.</summary>
    public sealed class AwardGlyph : VisualElement
    {
        readonly Color color;

        public AwardGlyph(Color color, float size)
        {
            this.color = color;
            style.width = size;
            style.height = size;
            style.flexShrink = 0;
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        void Draw(MeshGenerationContext mgc)
        {
            var r = contentRect;
            float k = Mathf.Min(r.width, r.height) / 24f;
            if (k <= 0) return;
            var p = mgc.painter2D;
            p.strokeColor = color;
            p.lineWidth = Mathf.Max(1f, 2f * k);
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;
            Vector2 V(float x, float y) => new Vector2(r.x + x * k, r.y + y * k);
            p.BeginPath();
            p.Arc(V(12, 8), 6 * k, Angle.Degrees(0), Angle.Degrees(359.9f));
            p.ClosePath();
            p.Stroke();
            p.BeginPath();
            p.MoveTo(V(15.48f, 12.89f));
            p.LineTo(V(17, 22));
            p.LineTo(V(12, 19));
            p.LineTo(V(7, 22));
            p.LineTo(V(8.52f, 12.89f));
            p.Stroke();
        }
    }
}
