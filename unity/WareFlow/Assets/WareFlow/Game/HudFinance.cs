using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The real business on screen (round 4, Config/Business): the company's accounts at the top of the Company tab (the
    /// month's profit and loss, the cash and the bank with the week's forecast, the debtors with Stop work, each client's
    /// margin and the key figures), the offer to switch a classic career over at the foot of it, and the Staff tab's
    /// recruitment box. Every figure and sentence comes from Sim/UiModel/BusinessViews; each section is called from its page
    /// with one line.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>Switching a career to the real books waits for a second press (it is for good and pays the month's rent now).</summary>
        readonly ConfirmGate businessConfirm = new ConfirmGate();

        /// <summary>Stopping work for a client waits for a second press (its contracts end).</summary>
        readonly ConfirmGate stopConfirm = new ConfirmGate();

        /// <summary>The accounts show last month's in place of this month's.</summary>
        bool accountsLastMonth;

        /// <summary>The Company tab's accounts, first on the page in a career that keeps the real books; nothing on a classic one.</summary>
        void AccountsSections(VisualElement c, GameState s)
        {
            var net = runner.Net;
            var v = BusinessViews.Accounts(net.States, net.progress, s);
            if (v == null) return;
            // the month's profit and loss account, or last month's
            var pnl = accountsLastMonth && v.lastMonth != null ? v.lastMonth : v.thisMonth;
            var body = Ui.Section(c, "Accounts", $"{pnl.title} · {pnl.progress}");
            if (v.lastMonth != null)
            {
                var seg = Ui.Segmented(accountsLastMonth, new[] { (false, "This month"), (true, "Last month") }, last =>
                {
                    accountsLastMonth = last;
                    panelDirty = true;
                });
                seg.style.alignSelf = Align.Stretch;
                seg.style.marginBottom = 6;
                body.Add(seg);
            }
            PnlLines(body, pnl);
            Hint(body, "Every site together. Revenue is counted when the work is done; the cash comes when the client pays (Cash and the bank). Investment is written off over a year as depreciation.");

            CashSection(c, v);
            DebtorsSection(c, v, s);
            MarginsSection(c, v);
            KeyFiguresSection(c, v);
        }

        /// <summary>The account's lines: headings in small capitals, items in their tone, subtotals and the profit bold with their share of revenue.</summary>
        void PnlLines(VisualElement body, PnlView pnl)
        {
            var kvs = new VisualElement();
            foreach (var l in pnl.lines)
            {
                if (l.row == PnlRow.head)
                {
                    var h = StylePa.Text(l.label.ToUpperInvariant(), Theme.FsXs, Theme.Ink500, 700);
                    h.style.letterSpacing = 0.66f;
                    h.style.marginTop = kvs.childCount > 0 ? 8 : 2;
                    kvs.Add(h);
                    continue;
                }
                bool strong = l.row == PnlRow.subtotal || l.row == PnlRow.total;
                string value = l.share != null ? $"{l.value} · {l.share}" : l.value;
                var color = l.tone != null ? Theme.ToneInk(l.tone.Value) : (Color?)null;
                var row = KvRow(kvs, l.label, value, color, strong, strong);
                if (l.row == PnlRow.total)
                {
                    row.style.marginTop = 4;
                    row.style.borderTopWidth = 1;
                    row.style.borderTopColor = Theme.Ink150;
                    row.style.paddingTop = 4;
                }
                if (l.tip != null) row.tooltip = l.tip;
            }
            body.Add(kvs);
        }

        /// <summary>The cash, what clients owe, the bank's limit, and the week's forecast day by day.</summary>
        void CashSection(VisualElement c, AccountsView v)
        {
            var body = Ui.Section(c, "Cash and the bank", v.overdueTotal > 0 ? $"{Format.FmtMoney(v.overdueTotal)} overdue" : null);
            var kvs = new VisualElement();
            KvRow(kvs, "Cash", Format.FmtMoney(v.cash), v.cash < 0 ? Theme.Red700 : (Color?)null, true, true);
            KvRow(kvs, "Owed by clients", Format.FmtMoney(v.debtorsTotal));
            if (v.overdueTotal > 0) KvRow(kvs, "of which overdue", Format.FmtMoney(v.overdueTotal), Theme.Amber700);
            var limit = KvRow(kvs, "The bank freezes the account at", Format.FmtMoney(v.limit));
            limit.tooltip = v.bankNote;
            KvRow(kvs, "Credit left", Format.FmtMoney(v.creditLeft), v.creditLeft < 5000 ? Theme.Red700 : (Color?)null, false, true);
            body.Add(kvs);
            Hint(body, v.bankNote);
            // the week ahead: each day's money in, out and the balance at its end
            var table = StylePa.Box(Theme.Paper, Theme.Ink150);
            StylePa.Pad(table, 6, 10, 6, 10);
            table.style.marginTop = 8;
            table.Add(ForecastLine("Day", "In", "Out", "Balance", Theme.Ink400, 700));
            foreach (var f in v.forecast)
            {
                double outs = f.payroll + f.bills + f.rent + f.tax;
                var ink = f.pastLimit ? Theme.Red700 : f.overdrawn ? Theme.Amber700 : Theme.Ink800;
                var line = ForecastLine(f.label, f.cashIn > 0 ? Format.FmtMoney(f.cashIn) : "–", Format.FmtMoney(-outs), Format.FmtMoney(f.balance), ink, 600);
                line.tooltip = $"In: invoices due to be paid. Out: payroll {Format.FmtMoney(f.payroll)}, bills {Format.FmtMoney(f.bills)}{(f.rent > 0 ? $", next month's rent, rates and insurance {Format.FmtMoney(f.rent)}" : "")}{(f.tax > 0 ? $", the quarter's corporation tax {Format.FmtMoney(f.tax)}" : "")}.";
                table.Add(line);
            }
            body.Add(table);
            if (v.forecastNote != null) Hint(body, v.forecastNote);
        }

        static VisualElement ForecastLine(string day, string cashIn, string cashOut, string balance, Color ink, int weight)
        {
            var row = Ui.Row(6);
            row.style.paddingTop = 3;
            row.style.paddingBottom = 3;
            VisualElement Cell(string text, float width, bool grow = false)
            {
                var t = StylePa.Text(text, Theme.FsMeta, ink, weight, false);
                t.style.unityTextAlign = grow ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
                if (grow) Ui.Grow(t);
                else
                {
                    t.style.width = width;
                    t.style.flexShrink = 0;
                }
                return t;
            }
            Ui.Kids(row, Cell(day, 0, true), Cell(cashIn, 78), Cell(cashOut, 78), Cell(balance, 86));
            return row;
        }

        /// <summary>Who owes what, most overdue first, with Stop work for a client who has not paid.</summary>
        void DebtorsSection(VisualElement c, AccountsView v, GameState s)
        {
            var body = Ui.Section(c, "Debtors", v.debtors.Count > 0 ? $"{v.debtors.Count} owing" : null);
            if (v.debtors.Count == 0)
            {
                Hint(body, "Nobody owes you anything.");
                return;
            }
            foreach (var d in v.debtors)
            {
                var box = StylePa.Box(Theme.Paper, d.overdue > 0 ? Theme.Amber500 : Theme.Ink150);
                StylePa.Pad(box, 7, 10, 7, 10);
                box.style.marginTop = 5;
                var head = Ui.Row(8);
                var name = StylePa.Text(d.client, Theme.FsMeta, Theme.Ink900, 700, false);
                var chip = StylePa.Text(d.rating, Theme.FsCaption, d.rating == "C" ? Theme.Amber700 : d.rating == "A" ? Theme.Green700 : Theme.Ink600, 800, false);
                chip.tooltip = $"Credit rating {d.rating}: {d.ratingWords}. Invoices due {Format.Plural(d.terms, "day")} after the work.";
                var status = StylePa.Text(d.status, Theme.FsCaption, TextTone(d.tone), 600, false);
                Ui.Kids(head, chip, Ui.Grow(name), status);
                box.Add(head);
                var parts = new List<string>();
                if (d.today > 0) parts.Add($"today's work {Format.FmtMoney(d.today)}");
                if (d.notDue > 0) parts.Add($"not yet due {Format.FmtMoney(d.notDue)}");
                if (d.overdue > 0) parts.Add($"overdue {Format.FmtMoney(d.overdue)}");
                var detail = StylePa.Text($"{d.ratingWords} · {string.Join(" · ", parts)}", Theme.FsCaption, Theme.Ink500);
                detail.style.marginTop = 2;
                box.Add(detail);
                if (d.canStop)
                {
                    string client = d.client;
                    bool armed = stopConfirm.Armed(client, Time.unscaledTime);
                    var stop = StylePa.Btn(armed ? "Confirm: stop work" : "Stop work", () => StopWork(client), armed ? StylePa.Kind.Danger : StylePa.Kind.Secondary, true,
                        armed ? $"Press again: {client}'s contracts end now, with no fee and no reputation lost; what it owes is still collected" : $"End {client}'s contracts for not paying (no fee, no reputation lost)");
                    stop.style.alignSelf = Align.FlexStart;
                    stop.style.marginTop = 5;
                    box.Add(stop);
                }
                body.Add(box);
            }
            Hint(body, "A client that stops paying may be in trouble: one rated C can go into administration owing what it has not paid. Stopping work for it limits what you lose.");
        }

        void StopWork(string client)
        {
            panelDirty = true;
            if (!stopConfirm.Press(client, Time.unscaledTime)) return;
            var r = runner.Net.StopWork(client);
            Ping(r.ok ? Sim.Commands.CommandResult.Ok(r.message) : Sim.Commands.CommandResult.Fail(r.message));
        }

        /// <summary>Each client's margin this month, worst first.</summary>
        void MarginsSection(VisualElement c, AccountsView v)
        {
            var body = Ui.Section(c, "Client margins", "this month");
            if (v.margins.Count == 0)
            {
                Hint(body, "No work billed this month yet.");
                return;
            }
            foreach (var m in v.margins)
            {
                var row = Ui.Row(8);
                row.style.marginTop = 4;
                var name = StylePa.Text(m.client, Theme.FsMeta, Theme.Ink800, 600, false);
                var billed = StylePa.Text(Format.FmtMoney(m.billed), Theme.FsCaption, Theme.Ink500, 500, false);
                billed.style.width = 74;
                billed.style.unityTextAlign = TextAnchor.MiddleRight;
                var margin = StylePa.Text(m.share != null ? $"{Format.FmtMoney(m.margin)} · {Js.S(m.share.Value)}%" : Format.FmtMoney(m.margin), Theme.FsMeta, Theme.ToneInk(m.tone), 700, false);
                margin.style.width = 112;
                margin.style.unityTextAlign = TextAnchor.MiddleRight;
                Ui.Kids(row, Ui.Grow(name), billed, margin);
                row.tooltip = $"Billed {Format.FmtMoney(m.billed)}, credits and claims {Format.FmtMoney(m.credits)}, its share of the costs {Format.FmtMoney(m.costs)} ({m.pallets} pallets handled).";
                body.Add(row);
            }
            Hint(body, "Billed less credits and claims, less a share of the costs: the direct ones (staff, agency, recruitment, forklifts) by the pallets handled, the overheads by the billing. A client below zero costs you money; renegotiate at renewal, or let it go.");
        }

        void KeyFiguresSection(VisualElement c, AccountsView v)
        {
            var body = Ui.Section(c, "Key figures", null);
            var kvs = new VisualElement();
            foreach (var k in v.kpis)
            {
                var row = KvRow(kvs, k.label, k.value, k.tone != null ? Theme.ToneInk(k.tone.Value) : (Color?)null, false, true);
                if (k.note != null) row.tooltip = k.note;
            }
            body.Add(kvs);
            Hint(body, v.indices);
        }

        /// <summary>A classic career's offer to keep real books, at the foot of the Company tab.</summary>
        void RealBusinessOfferSection(VisualElement c, GameState s)
        {
            var net = runner.Net;
            if (net.progress.business != null) return;
            var o = BusinessViews.Offer();
            var body = Ui.Section(c, "Real business", "classic books");
            body.Add(StylePa.Text(o.title, Theme.FsBody, Theme.Ink900, 700));
            foreach (var p in o.points)
            {
                var row = Ui.Row(6, false);
                row.style.marginTop = 4;
                Ui.Kids(row, StylePa.Text("•", Theme.FsCaption, Theme.Ink400, 700, false), Ui.Grow(StylePa.Text(p, Theme.FsCaption, Theme.Ink600)));
                body.Add(row);
            }
            string why = net.RealBusinessBlocker();
            bool armed = businessConfirm.Armed("real", Time.unscaledTime);
            var b = StylePa.Btn(armed ? "Confirm: keep real books" : "Keep real books", SwitchToRealBusiness, armed ? StylePa.Kind.Danger : StylePa.Kind.Primary, why == null, why ?? (armed ? $"Press again. {o.warning}" : o.warning));
            b.style.alignSelf = Align.FlexStart;
            b.style.marginTop = 8;
            body.Add(b);
            Hint(body, why ?? o.warning);
        }

        void SwitchToRealBusiness()
        {
            panelDirty = true;
            if (!businessConfirm.Press("real", Time.unscaledTime)) return;
            var r = runner.Net.StartRealBusiness();
            Ping(r.ok ? Sim.Commands.CommandResult.Ok(r.message) : Sim.Commands.CommandResult.Fail(r.message));
        }

        /// <summary>Staff tab: posts being recruited for, people who have resigned, and agency cover (a career that keeps the real books).</summary>
        void RecruitmentSection(VisualElement c, GameState s)
        {
            var b = s.progress.business;
            if (b == null) return;
            var open = BusinessStaff.AllOpen(s);
            var leaving = new List<StaffMember>();
            foreach (var m in StaffSystem.Members(s)) if (m.leavesAt != null && !m.dismissed) leaving.Add(m);
            var body = Ui.Section(c, "Recruitment", open.Count > 0 ? $"{open.Count} post{(open.Count == 1 ? "" : "s")} to fill" : null);
            foreach (var v in open)
            {
                var row = Ui.Row(8);
                row.style.marginTop = 3;
                Ui.Kids(row,
                    Ui.Grow(StylePa.Text($"{Staff.ROLE_LABEL[v.role]}, {Staff.SHIFT_BY_ID[v.shift].label.ToLowerInvariant()} shift", Theme.FsMeta, Theme.Ink800, 600, false)),
                    StylePa.Text($"starts {MoraleSystem.When(s, v.readyAt)}", Theme.FsCaption, Theme.Ink500, 500, false));
                body.Add(row);
            }
            foreach (var m in leaving)
            {
                var row = Ui.Row(8);
                row.style.marginTop = 3;
                Ui.Kids(row,
                    Ui.Grow(StylePa.Text($"{m.name} has resigned ({Staff.ROLE_LABEL[m.role].ToLowerInvariant()}, {Staff.SHIFT_BY_ID[m.shift].label.ToLowerInvariant()} shift)", Theme.FsMeta, Theme.Ink700, 500, false)),
                    StylePa.Text($"leaves {MoraleSystem.When(s, m.leavesAt.Value)}", Theme.FsCaption, Theme.Amber700, 600, false));
                body.Add(row);
            }
            if (open.Count == 0 && leaving.Count == 0) Hint(body, "Every post is filled and nobody is leaving.");
            // agency cover for the floor posts being recruited for
            bool cover = b.noAgencyCover != true;
            var crow = Ui.Row(8);
            crow.style.marginTop = 8;
            var label = new VisualElement();
            label.Add(StylePa.Text("Agency cover for vacancies", Theme.FsMeta, Theme.Ink900, 700, false));
            label.Add(StylePa.Text(cover ? "A temp covers each floor post until its hire starts, at the agency's rate." : "Off: a shift runs one short for each post until its hire starts.", Theme.FsCaption, Theme.Ink500));
            Ui.Kids(crow, Ui.Grow(label), StylePa.Switch(cover, () => Quiet(() => runner.Commands.SetAgencyCover(!cover)), "Agency cover for vacancies"));
            body.Add(crow);
            Hint(body, $"People resign: about two in five a year, more on low pay, poor welfare and nights. A floor post takes about {Js.S(Business.RECRUIT.floorHours)} game hours and {Format.FmtMoney(Business.RECRUIT.floorFee)} to fill, an office desk {Js.S(Business.RECRUIT.officeHours)} hours and {Format.FmtMoney(Business.RECRUIT.officeFee)}; an operations manager speeds it up.");
        }

        /// <summary>The batch pictures' steps for the real business (HudShotHooks "biz:…"): "on" (switch the career over), "last" (last month's account), "this".</summary>
        void ShotBusiness(string arg)
        {
            string said;
            switch (arg)
            {
                case "on":
                {
                    var r = runner.Net.StartRealBusiness();
                    said = $"{(r.ok ? "ok" : "refused")}: {r.message}";
                    break;
                }
                case "last":
                    accountsLastMonth = true;
                    said = "last month";
                    break;
                default:
                    accountsLastMonth = false;
                    said = "this month";
                    break;
            }
            panelDirty = true;
            Debug.Log($"WareFlow HUD shot: biz:{arg} -> {said}");
        }
    }
}
