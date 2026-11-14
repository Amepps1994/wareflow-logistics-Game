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
    /// The Contracts, Staff, Upgrades and Dock schedule pages (the original ContractsPanel, StaffPanel, UpgradesPanel and
    /// SchedulePanel), drawn from Sim/UiModel with their orders.
    /// </summary>
    public sealed partial class Hud
    {
        bool allLimits;
        /// <summary>The client whose "Ask for off-peak" waits for its cost to be confirmed (the original Client's askOff).</summary>
        string askOffFor;

        // -------------------------------------------------------------------------------------------------------------
        // Contracts

        /// <summary>
        /// The rows the tab lists: every limit the site has, and the sorting area as not built where it is missing (a hub
        /// has its sort hall, but no forklift lane in it: its sorters row carries the limit, and the lane's row is left out).
        /// </summary>
        static bool Listed(CapacityRow r) => r.pct != null || (r.id == CapacityId.sorting && r.note == "no sorting area");

        /// <summary>An offer's rows: forklifts and doors, the bottleneck, and any other limit it takes past the mark.</summary>
        static bool OfferRow(CapacityRow r) => r.pct != null && (r.id == CapacityId.forklifts || r.id == CapacityId.docks || r.bottleneck || (r.after ?? 0) >= Capacity.LOAD_MARK * 100);

        static string R(double x) => Js.S(JsMath.Round(x));

        /// <summary>A text colour for a tone (the original's text-good, text-warn… classes: green, amber, red, else blue, in their 700 shades).</summary>
        static Color TextTone(Tone t) => StylePa.TextInk(t);

        /// <summary>
        /// The site's rush-hour capacity (the original Workload): what gives first and why at the top, the door waits, the
        /// tightest limits, and every limit a press away (folded by default, so the bottleneck's line and the offers stay
        /// in view).
        /// </summary>
        void Workload(VisualElement c, CapacityView load)
        {
            // ContractsPanel.module.css .load: a pale card with a light line
            var box = StylePa.Box(Theme.Ink50, Theme.Ink100);
            box.style.marginTop = 12;
            StylePa.Pad(box, 10, 12, 11, 12);
            var head = Ui.Row(8);
            Ui.Kids(head, Ui.Grow(StylePa.Text("Rush-hour capacity", Theme.FsMeta, Theme.Ink800, 700)), Ui.Chip($"{load.label}{(load.overall != null ? $" · {Js.S(load.overall.Value)}%" : "")}", load.tone));
            box.Add(head);
            if (!string.IsNullOrEmpty(load.headline))
            {
                // .loadWhy: the headline bold in its tone, the rest in mid ink
                var why = StylePa.Text($"{Bold(StylePa.Toned(load.headline, load.tone))} {load.why} {load.advice}", Theme.FsCaption, Theme.Ink700);
                why.style.marginTop = 9;
                box.Add(why);
            }
            CapacityActions(box, load.actions);
            DoorQueues(box, load.doorQueues);
            var rows = load.rows.Filter(Listed);
            var shortRows = Capacity.ShortRows(rows);
            foreach (var r in allLimits ? rows : shortRows) LoadBar(box, r);
            if (rows.Count > shortRows.Count)
            {
                // .moreLimits: semibold blue, always underlined
                var more = StylePa.Link(allLimits ? "Show the tightest limits only" : $"All {rows.Count} limits", () =>
                {
                    allLimits = !allLimits;
                    panelDirty = true;
                }, null, Theme.FsCaption, 600, Theme.Blue700, true);
                more.style.minHeight = 24;
                more.style.marginTop = 3;
                box.Add(more);
            }
            foreach (var r in load.risks)
            {
                // .risks: a list in mid ink
                var l = StylePa.Text("• " + r, Theme.FsCaption, Theme.Ink600);
                l.style.marginTop = 3;
                box.Add(l);
            }
            // .loadHint: what the figures rest on, in quiet ink
            var hint = StylePa.Text($"{load.basis} Past the mark ({R(Capacity.LOAD_MARK * 100)}%) trucks start to queue.", Theme.FsCaption, Theme.Ink500);
            hint.style.marginTop = 8;
            box.Add(hint);
            c.Add(box);
        }

        /// <summary>Buttons for what would help: the upgrade, the Staff tab, or the place in the warehouse (ghost buttons, as the original's).</summary>
        void CapacityActions(VisualElement box, List<CapacityAction> actions)
        {
            if (actions.Count == 0) return;
            var a = StylePa.Buttons(box, 7);
            foreach (var act in actions)
            {
                var x = act;
                StylePa.AddTo(a, StylePa.Btn(x.label, () =>
                {
                    if (x.kind == CapacityActionKind.upgrade) OpenTab(HudTab.upgrades);
                    else if (x.kind == CapacityActionKind.staff) OpenTab(HudTab.staff);
                    else if (x.entity != null) Select(x.entity);
                }, StylePa.Kind.Ghost));
            }
        }

        /// <summary>The door waits worth a line (a wait at the rush, not a share of capacity, so not a bar), and the Dock schedule.</summary>
        void DoorQueues(VisualElement box, List<DoorQueueLine> lines)
        {
            if (lines.Count == 0) return;
            foreach (var q in lines)
            {
                // .queues: semibold, in the wait's tone
                var l = StylePa.Text("• " + q.text, Theme.FsCaption, TextTone(q.tone), 600);
                l.style.marginTop = 5;
                box.Add(l);
            }
            StylePa.AddTo(StylePa.Buttons(box, 7), StylePa.Btn("Dock schedule", () => OpenTab(HudTab.schedule), StylePa.Kind.Ghost, true, $"Booked arrivals you can move to quieter quarter-hours ({Keybinds.Cap("schedule")})"));
        }

        /// <summary>Contracts tab: the site's workload, offers to accept or decline, running clients and their service level.</summary>
        void ContractsPage(VisualElement c, GameState s)
        {
            var v = ContractViews.View(s);
            var offPeak = OffPeakViews.Advice(s);
            var site = Sites.SiteDef(s.siteId);
            int renewals = v.offers.Count(o => o.renewal);
            PageHead(c, $"Clients · {site.code}", "Contracts", $"{v.active.Count} client{(v.active.Count == 1 ? "" : "s")} · about {v.dailyTotal} a day");
            Workload(c, v.load);

            var ob = Ui.Section(c, "Offers", v.offers.Count > 0 ? $"{v.offers.Count} open" : v.reach);
            if (v.offers.Count == 0) Hint(ob, $"No offers right now.{(!string.IsNullOrEmpty(v.nextOffer) ? $" The next client should get in touch in {v.nextOffer}." : "")} {v.payNote}.");
            foreach (var o in v.offers) OfferCardView(ob, o);
            if (v.offers.Count > 0) Hint(ob, $"{(renewals > 0 ? "A renewal keeps a client on for another term, on its new terms. " : "")}{v.payNote}. {v.reach}.");

            // round 8 (HudGameplay8): one-off jobs to take or leave
            SpotSection(c, s);

            var ab = Ui.Section(c, "Clients", v.active.Count > 0 ? $"{v.dailyTotal} a day" : null);
            if (v.active.Count > 0)
                Hint(ab, $"{Bold("Off-peak deliveries:")} {offPeak.summary}").tooltip = "Off-peak deliveries: a client delivers outside the rush for 5% less a pallet, from the next midnight";
            else Hint(ab, "No clients: no trucks will come. Accept an offer to get work in.");
            foreach (var k in v.active) ClientCardView(ab, k, offPeak.cards.FindFirst(x => x.contractId == k.id));
            if (askOffFor != null && !v.active.Any(k => k.id == askOffFor)) askOffFor = null;

            if (v.past.Count > 0)
            {
                var pb = Ui.Section(c, "Past clients");
                foreach (var p in v.past)
                {
                    // Panel.module.css .row with .rowName: the client semibold, its outcome's chip
                    var r = Ui.Row(9);
                    StylePa.ListRow(r, pb, 34);
                    Ui.Kids(r, Ui.Grow(StylePa.Text(p.client, Theme.FsMeta, Theme.Ink800, 600)), Ui.Chip(p.outcome, p.tone));
                    pb.Add(r);
                }
            }
        }

        /// <summary>
        /// An offer or client card (ContractsPanel.module.css .card): white, a light line (green for a renewal, red for an
        /// unhappy client), the medium radius, 8 px below the card or hint before it.
        /// </summary>
        static VisualElement PaClientBox(VisualElement parent, Color edge)
        {
            var box = StylePa.Box(Theme.Paper, edge);
            StylePa.Pad(box, 11, 12, 11, 12);
            box.style.marginTop = parent.childCount > 0 ? 8 : 0;
            return box;
        }

        /// <summary>A card's top: who (the client, its goods), and a chip.</summary>
        static void CardTop(VisualElement box, string client, string sub, string chip, Tone tone)
        {
            // .cardTop: .who b bold in the darkest ink, its goods quieter under it; the chip at the top right
            var top = Ui.Row(8, false);
            var who = new VisualElement();
            who.Add(StylePa.Text(client, Theme.FsBody, Theme.Ink900, 700));
            var goods = StylePa.Text(sub, Theme.FsCaption, Theme.Ink500);
            goods.style.marginTop = 1;
            who.Add(goods);
            // the chip keeps its own height at the top (the row lines its items up at the start, not stretched)
            var c = Ui.Chip(chip, tone);
            c.style.alignSelf = Align.FlexStart;
            Ui.Kids(top, Ui.Grow(who), c);
            box.Add(top);
        }

        /// <summary>The flows line and what the client brings in a day.</summary>
        static void Flows(VisualElement box, string flows, string daily)
        {
            // .flows bold in dark ink; .daily bold green
            var r = Ui.Row(8);
            r.style.marginTop = 8;
            var d = StylePa.Text($"{daily}/day", Theme.FsMeta, Theme.Green700, 700, false);
            d.tooltip = "Expected revenue on an average day";
            Ui.Kids(r, Ui.Grow(StylePa.Text(flows, Theme.FsMeta, Theme.Ink800, 700)), d);
            box.Add(r);
        }

        /// <summary>A card's foot: when it ends, and its buttons.</summary>
        static VisualElement Foot(VisualElement box, string when, bool urgent)
        {
            // .cardFoot: at least 30 px; .when quiet, .urgent bold amber
            var foot = Ui.Row(6);
            foot.style.marginTop = 8;
            foot.style.minHeight = 30;
            Ui.Kids(foot, Ui.Grow(StylePa.Text(when, Theme.FsMeta, urgent ? Theme.Amber700 : Theme.Ink500, urgent ? 700 : 400)));
            box.Add(foot);
            return foot;
        }

        /// <summary>The terms the player has picked on each open offer's card (as offered until they pick), kept across the panel's rebuilds.</summary>
        readonly Dictionary<string, TermsChoice> offerTerms = new Dictionary<string, TermsChoice>();

        void OfferCardView(VisualElement parent, OfferCard o)
        {
            var cmd = runner.Commands;
            var box = PaClientBox(parent, o.renewal ? Theme.Green500 : Theme.Ink150);
            CardTop(box, o.client, $"{o.category} · {string.Join(", ", o.products)}", o.badge, o.renewal ? Tone.good : Tone.info);
            Flows(box, o.flows, o.daily);
            // .terms: the names in the faint ink, the terms in mid ink
            var terms = new VisualElement();
            terms.style.marginTop = 5;
            var termRows = new List<(string, string)> { ("Loads", $"{o.pallets} · {o.trucks}"), ("Windows", o.windows), ("Pay", $"{o.pay} · {o.xp}"), ("Service", $"{o.sla} · {o.term}") };
            // a career that keeps the real books: the client's credit and payment terms (Config/Business)
            if (o.credit != null) termRows.Add(("Credit", o.credit));
            // an accreditation priced it: a certified site's premium, or a specialist client (HudAccreditation)
            AccreditedRow(termRows, o.id);
            foreach (var (label, value) in termRows)
            {
                var r = Ui.Row(10, false);
                r.style.marginTop = 3;
                var l = StylePa.Text(label, Theme.FsMeta, Theme.Ink400, 400, false);
                l.style.width = 58;
                l.style.flexShrink = 0;
                Ui.Kids(r, l, Ui.Grow(StylePa.Text(value, Theme.FsMeta, Theme.Ink700)));
                terms.Add(r);
            }
            box.Add(terms);
            // the terms to sign on: as offered, strict or relaxed (a new offer only), with what the pick asks and pays
            var choice = offerTerms.TryGetValue(o.id, out var picked) ? picked : TermsChoice.standard;
            var offerNow = runner.Net.Active.state.contracts.offers.Find(x => x.id == o.id);
            var tv = offerNow != null ? ContractViews.OfferTerms(runner.Net.Active.state, offerNow) : new OfferTermsView();
            if (tv.choices != null)
            {
                string oid = o.id;
                var opts = new (TermsChoice id, string label)[tv.choices.Count];
                for (int i = 0; i < tv.choices.Count; i++) opts[i] = (tv.choices[i].choice, tv.choices[i].label);
                var pick = Ui.Row(8);
                pick.style.marginTop = 7;
                var pickLabel = StylePa.Text("Sign on", Theme.FsMeta, Theme.Ink400, 400, false);
                pickLabel.style.width = 58;
                pickLabel.style.flexShrink = 0;
                Ui.Kids(pick, pickLabel, Ui.Segmented(choice, opts, v => offerTerms[oid] = v));
                box.Add(pick);
                var chosen = tv.choices.Find(x => x.choice == choice) ?? tv.choices[0];
                var what = StylePa.Text($"{chosen.sla} · {chosen.pay} per pallet · about {chosen.daily} a day", Theme.FsCaption, Theme.Ink600, 500);
                what.style.marginTop = 3;
                what.style.marginLeft = 66;
                box.Add(what);
            }
            if (!string.IsNullOrEmpty(tv.counter))
            {
                var said = StylePa.Text($"You asked for more. {tv.counter}.", Theme.FsCaption, tv.counter.StartsWith("Said no") ? Theme.Amber700 : Theme.Green700, 600);
                said.style.marginTop = 4;
                box.Add(said);
            }
            // a renewal put out to tender (the real business): what the rival quoted
            if (!string.IsNullOrEmpty(o.tender))
            {
                var tl = StylePa.Text(o.tender, Theme.FsCaption, Theme.Amber700, 600);
                tl.style.marginTop = 5;
                box.Add(tl);
            }
            // what the client remembers of the company: green to its credit, amber against it
            if (!string.IsNullOrEmpty(o.standing))
            {
                var st = StylePa.Text(o.standing, Theme.FsCaption, o.standingGood ? Theme.Green700 : Theme.Amber700, 600);
                st.style.marginTop = 5;
                box.Add(st);
            }

            // .impact: a pale block with a small capital heading
            var impact = StylePa.Box(Theme.Ink50, Theme.Ink50, 8);
            impact.style.marginTop = 8;
            StylePa.Pad(impact, 8, 10, 9, 10);
            var ih = StylePa.Text((o.renewal ? "Rush-hour capacity on the new terms" : "Rush-hour capacity if you accept").ToUpperInvariant(), Theme.FsXs, Theme.Ink500, 700);
            ih.style.letterSpacing = 0.66f;
            impact.Add(ih);
            if (o.capacity != null)
                foreach (var r in o.capacity.rows)
                    if (OfferRow(r)) LoadBar(impact, r);
            if (!string.IsNullOrEmpty(o.impact))
            {
                // .impactLine: bold, in its tone
                var l = StylePa.Text(o.impact, Theme.FsCaption, TextTone(o.impactTone), 700);
                l.style.marginTop = 6;
                impact.Add(l);
            }
            if (o.capacity != null && o.capacity.tone != Tone.good && !string.IsNullOrEmpty(o.capacity.why))
            {
                var l = StylePa.Text($"{o.capacity.why} {o.capacity.advice}", Theme.FsCaption, Theme.Ink700);
                l.style.marginTop = 5;
                impact.Add(l);
            }
            box.Add(impact);
            if (!string.IsNullOrEmpty(o.missing)) NoteBox(box, Tone.bad, $"{o.missing} (Upgrades tab).");

            string id = o.id;
            var foot = Foot(box, o.renewal ? $"Term ends in {o.expiresIn}" : $"Expires in {o.expiresIn}", o.expiring);
            var signOn = tv.choices != null ? choice : TermsChoice.standard;
            Ui.Kids(foot, StylePa.Btn(o.renewal ? "Let it end" : "Decline", () => Ping(cmd.DeclineOffer(id)), StylePa.Kind.Ghost),
                tv.canCounter ? StylePa.Btn("Ask for more", () => Ping(cmd.CounterOffer(id)), StylePa.Kind.Ghost, true, $"Once an offer: ask for {Js.S(JsMath.Round((Contracts.COUNTER.ask - 1) * 100))}% more a pallet. About {Js.S(JsMath.Round(tv.counterChance * 10))} in 10 clients like this say yes now; some meet you half way, and a no wants an answer within the hour.") : null,
                StylePa.Btn(o.renewal ? "Renew" : "Accept", () => { offerTerms.Remove(id); Ping(cmd.AcceptOffer(id, signOn)); }, StylePa.Kind.Primary, string.IsNullOrEmpty(o.missing), string.IsNullOrEmpty(o.missing) ? null : o.missing));
            parent.Add(box);
        }

        void ClientCardView(VisualElement parent, ContractCard k, OffPeakCard advice)
        {
            var cmd = runner.Commands;
            string id = k.id;
            var box = PaClientBox(parent, k.warned ? Theme.Red500 : Theme.Ink150);
            CardTop(box, k.client, $"{k.category} · {string.Join(", ", k.products)}", k.status, k.tone);
            Flows(box, k.flows, k.daily);
            ServiceLine(box, k);
            // gameplay depth, round 3 (HudDepth3): a key account, and the client asking to send more this term
            KeyAccountLine(box, id);
            // round 7: back orders for its short orders (HudGameplay7)
            BackOrderLine(box, id);
            VolumeAskBox(box, id);
            if (k.offPeak != null)
            {
                bool asking = askOffFor == id;
                // .offPeak: the agreement in mid ink, a change since asked in bold blue, its buttons on the right
                var op = Ui.Row(8);
                op.style.marginTop = 8;
                op.tooltip = k.offPeak.hint;
                var text = StylePa.Text(k.offPeak.text + (!string.IsNullOrEmpty(k.offPeak.change) ? Bold(StylePa.Toned($" · {k.offPeak.change}", Tone.info)) : ""), Theme.FsCaption, Theme.Ink600);
                var buttons = Ui.Row(6);
                if (asking)
                    Ui.Kids(buttons, StylePa.Btn("Not now", () =>
                    {
                        askOffFor = null;
                        panelDirty = true;
                    }, StylePa.Kind.Ghost), StylePa.Btn($"Ask · −${R(advice?.costPerDay ?? 0)} a day", () =>
                    {
                        askOffFor = null;
                        Ping(cmd.SetContractOffPeak(id, true));
                    }, StylePa.Kind.Primary));
                else
                {
                    bool wants = k.offPeak.wants;
                    Ui.Kids(buttons, StylePa.Btn(wants ? "Back to any time" : "Ask for off-peak", () =>
                    {
                        // asking costs money every day from midnight: say what first; going back costs nothing
                        if (!wants && advice != null && advice.costPerDay >= 1)
                        {
                            askOffFor = id;
                            panelDirty = true;
                        }
                        else Ping(cmd.SetContractOffPeak(id, !wants));
                    }, StylePa.Kind.Ghost));
                }
                Ui.Kids(op, Ui.Grow(text), buttons);
                box.Add(op);
                if (advice != null) OffPeakAdviceLines(box, advice, asking);
            }
            if (k.warned)
                NoteBox(box, Tone.bad, (k.staysTerm
                    ? $"Back to {Js.S(k.slaTarget)}% on time, or they will not renew (they stay to the end of this term)."
                    : $"Back to {Js.S(k.slaTarget)}% on time within {k.graceLeft} more shipment{(k.graceLeft == 1 ? "" : "s")}, or they leave (reputation {Js.S(Sim.Config.Contracts.SLA.terminatedRep)}).") + " The Performance tab shows what is making shipments late.");
            // .stats: quiet ink, the figures bold and dark, penalties in red
            var stats = Ui.Row(12);
            stats.style.flexWrap = Wrap.Wrap;
            stats.style.marginTop = 8;
            Ui.Kids(stats, StylePa.Text($"{StylePa.Strong(Js.S(k.shipments), Theme.Ink800)} {(k.shipments == 1 ? "shipment" : "shipments")}", Theme.FsCaption, Theme.Ink500, 400, false), StylePa.Text($"{StylePa.Strong(k.revenue, Theme.Ink800)} earned", Theme.FsCaption, Theme.Ink500, 400, false),
                k.penalties != "$0" ? StylePa.Text($"{StylePa.Strong(k.penalties, Theme.Red700)} penalties", Theme.FsCaption, Theme.Ink500, 400, false) : null);
            box.Add(stats);
            var foot = Foot(box, k.renewalOffered ? "Renewal offered above" : $"Ends in {k.endsIn}", false);
            if (confirmCancel == id)
                Ui.Kids(foot, StylePa.Btn("Keep", () =>
                {
                    confirmCancel = null;
                    panelDirty = true;
                }, StylePa.Kind.Ghost), StylePa.Btn($"Cancel · {k.cancelFee}", () =>
                {
                    confirmCancel = null;
                    Ping(cmd.CancelContract(id));
                }, StylePa.Kind.Danger, true, $"Cancel for {k.cancelFee} and {Js.S(-Sim.Config.Contracts.SLA.cancelledRep)} reputation"));
            else
                Ui.Kids(foot, StylePa.Btn("Cancel…", () =>
                {
                    confirmCancel = id;
                    panelDirty = true;
                }, StylePa.Kind.Ghost, true, $"Ending it early costs {k.cancelFee} and some reputation"));
            parent.Add(box);
        }

        /// <summary>Recent shipments on time, against the agreed share (the original Service).</summary>
        static void ServiceLine(VisualElement box, ContractCard k)
        {
            if (k.recentTotal == 0)
            {
                // .serviceNone
                var l = StylePa.Text($"{(k.judgedFrom != null ? $"Settling in: service judged from {k.judgedFrom}" : "No shipments judged yet")} · {Js.S(k.slaTarget)}% on time agreed", Theme.FsCaption, Theme.Ink500);
                l.style.marginTop = 8;
                box.Add(l);
                return;
            }
            // .serviceHead: quiet ink, the figures bold in the darkest ink, the share in its tone
            var wrap = new VisualElement();
            wrap.style.marginTop = 8;
            var head = Ui.Row(8);
            Ui.Kids(head, Ui.Grow(StylePa.Text($"On time, last {k.recentTotal}: {StylePa.Strong(Js.S(k.recentOnTime), Theme.Ink900)}", Theme.FsCaption, Theme.Ink500, 400, false)), StylePa.Text($"{Bold(StylePa.Toned($"{Js.S(k.recentShare)}%", k.tone))} / {Js.S(k.slaTarget)}% agreed", Theme.FsCaption, Theme.Ink500, 400, false));
            wrap.Add(head);
            var track = Track(k.recentShare, k.tone, null, Tone.neutral, null, k.slaTarget);
            track.style.marginTop = 5;
            track.tooltip = $"{Js.S(k.recentShare)}% on time, {Js.S(k.slaTarget)}% agreed";
            wrap.Add(track);
            box.Add(wrap);
        }

        /// <summary>What off-peak deliveries would do for this client (OffPeakViews): the cost a day, exact; the waits, estimated.</summary>
        static void OffPeakAdviceLines(VisualElement box, OffPeakCard a, bool asking)
        {
            // .offPeakWhy in mid ink or its verdict's tone; .offPeakFig quieter
            var why = StylePa.Text(a.why, Theme.FsCaption, a.verdict == OffPeakVerdict.helps ? TextTone(Tone.good) : a.verdict == OffPeakVerdict.moves ? TextTone(Tone.warn) : Theme.Ink700);
            why.style.marginTop = 4;
            box.Add(why);
            if (a.verdict != OffPeakVerdict.already)
            {
                var fig = StylePa.Text($"Estimate if asked: deliveries at the rush {Js.Fixed(a.rushTrucks[0], 1)} → {Js.Fixed(a.rushTrucks[1], 1)} an hour · door wait at the rush {R(a.rushWait[0])} → {R(a.rushWait[1])} min, after it {R(a.afterWait[0])} → {R(a.afterWait[1])} min{(a.forklifts != null ? $" · forklifts at the rush {R(a.forklifts[0] * 100)}% → {R(a.forklifts[1] * 100)}% busy" : "")}{(a.forkliftsAfter != null ? $", after it {R(a.forkliftsAfter[0] * 100)}% → {R(a.forkliftsAfter[1] * 100)}%" : "")}.", Theme.FsCaption, Theme.Ink500);
                fig.style.marginTop = 2;
                box.Add(fig);
            }
            if (asking)
            {
                var cost = StylePa.Text($"From midnight its deliveries avoid the rush for the day, and every pallet it delivers pays 5% less (about ${R(a.costPerDay)} a day); the waits are estimates, the cost is not.", Theme.FsCaption, Theme.Ink500);
                cost.style.marginTop = 2;
                box.Add(cost);
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Staff

        /// <summary>The crew the training list shows, and the shift on duty when it was chosen (a new shift shows its own crew, as the original's keyed section).</summary>
        ShiftId? trainShift;
        ShiftId trainShiftOn;

        static StaffRole RoleOf(FloorRole r) => (StaffRole)(int)r;

        /// <summary>A vest swatch: the role's colour with the reflective band low down, outlined faintly (StaffPanel.module.css .vestDot).</summary>
        static VisualElement VestDot(string vest)
        {
            // the vest's own colour (a world colour: the role's hi-vis)
            var dot = Swatch(Palette.Hex(vest), 12, 18, 4);
            dot.style.borderBottomLeftRadius = dot.style.borderBottomRightRadius = 5;
            Theme.Border(dot, StylePa.VestRing);
            var band = new VisualElement();
            band.style.position = Position.Absolute;
            band.style.left = 0;
            band.style.right = 0;
            band.style.bottom = 0;
            band.style.height = 5;
            band.style.backgroundColor = StylePa.VestBand;
            band.style.borderBottomLeftRadius = band.style.borderBottomRightRadius = 4;
            dot.Add(band);
            return dot;
        }

        /// <summary>Skill level as three pips: one for a rookie, two skilled, three expert (grey-blue, blue, green; StaffPanel's .pip1 to .pip3).</summary>
        static VisualElement SkillPips(int level, string label)
        {
            var fill = level >= 3 ? Theme.Green600 : level == 2 ? Theme.Blue600 : Theme.Ink400;
            return StylePa.Pips(3, level, fill, 8, 4, 2, label);
        }

        /// <summary>Someone's name, pips, trait and agency badge on one line.</summary>
        static VisualElement NameLine(string name, int level, string levelLabel, string trait, bool agency, bool lead = false)
        {
            // .nameLine: the name semibold in the row's ink; the trait a violet tag, an agency temp a blue one
            var line = Ui.Row(6);
            line.style.flexWrap = Wrap.Wrap;
            Ui.Kids(line, StylePa.Text(name, Theme.FsMeta, Theme.Ink800, 600, false), SkillPips(level, levelLabel), !string.IsNullOrEmpty(trait) ? StylePa.Tag(trait, Theme.Violet100, Theme.Violet700) : null);
            if (agency)
            {
                var a = StylePa.Tag("Agency", Theme.Blue100, Theme.Blue700);
                a.tooltip = "Taken on from an agency for the peak season, at a premium; released when it is over";
                Ui.Kids(line, a);
            }
            if (lead)
            {
                // a shift lead (round 7): a navy tag, as their hard hat
                var l = StylePa.Tag("Lead", Theme.Blue100, Theme.Ink900);
                l.tooltip = "Leads the shift: their crew works a little faster and safer while they are at work";
                Ui.Kids(line, l);
            }
            return line;
        }

        void PersonRow(VisualElement parent, StaffRow p)
        {
            string id = p.id;
            // Panel.module.css button.row: a hairline between rows, the pale ink face under the pointer
            var r = Ui.Row(9);
            StylePa.ListRow(r, parent, 34);
            var name = new VisualElement();
            name.Add(NameLine(p.name, p.level, p.levelLabel, p.trait, p.agency, IsLead(p.id)));
            var act = StylePa.Ellipsis(StylePa.Text(p.activity, Theme.FsCaption, Theme.Ink500, 500, false));
            name.Add(act);
            Ui.Kids(r, VestDot(p.vest), Ui.Grow(name), Ui.Chip(p.status, p.tone));
            parent.Add(StylePa.Click(r, () => Select(new EntityRef(EntityKind.staff, id)), $"{p.levelLabel} · {p.trait}: {p.traitText}", Theme.Ink50));
        }

        /// <summary>A count with − and + buttons; `locked` (a reason) shows the count alone. `current`: the shift on duty now.</summary>
        static VisualElement Stepper(int value, int max, string locked, bool current, System.Action<int> set)
        {
            // StaffPanel.module.css .stepper: the count extra-bold between two small white buttons; the shift on duty tinted
            var cell = Ui.Row(3);
            cell.style.justifyContent = Justify.Center;
            if (current) cell.style.backgroundColor = Theme.Blue50;
            var n = StylePa.Text(Js.S(value), Theme.FsBody, locked != null ? Theme.Ink500 : Theme.Ink900, 800, false);
            n.style.minWidth = 16;
            n.style.unityTextAlign = TextAnchor.MiddleCenter;
            if (locked != null)
            {
                cell.Add(n);
                cell.tooltip = locked;
                return cell;
            }
            Ui.Kids(cell, StylePa.StepBtn("−", () => set(value - 1), value > 0), n, StylePa.StepBtn("+", () => set(value + 1), value < max));
            return cell;
        }

        /// <summary>Train someone, once per gesture, and say what came of it.</summary>
        void Train(System.Func<Sim.Commands.CommandResult> run)
        {
            if (SecondClick()) return;
            Ping(run());
        }

        /// <summary>Staff tab: who is on duty and what they are doing, the shift roster and wages, the office, and training.</summary>
        void StaffPage(VisualElement c, GameState s)
        {
            var v = StaffViews.View(s);
            string Reasons(List<ReasonLine> rs) => string.Join(", ", rs.Map(r => $"{r.label} {(r.delta > 0 ? "+" : "")}{Js.S(r.delta)}"));
            var lines = PageHead(c, $"On duty now · {v.hours}", v.shiftLabel,
                $"{v.onSite} on site · {Format.FmtMoney(v.rateNow)}/h · {v.nextLabel} crew takes over in {v.nextIn}",
                $"Car park {v.carPark.used}/{v.carPark.bays} bays{(v.carPark.onRoad > 0 ? $" · {v.carPark.onRoad} on the road" : v.carPark.overflowToday > 0 ? $" · {v.carPark.overflowToday} parked on the road today" : "")}",
                $"Welfare {Js.S(v.welfare.score)}/100 · pace {(v.welfare.pacePct > 0 ? "+" : "")}{Js.S(v.welfare.pacePct)}% · {v.welfare.seats} seats in the break area",
                $"Safety {Js.S(v.safety.score)}/100 · {v.safety.nearMissesToday} near miss{(v.safety.nearMissesToday == 1 ? "" : "es")} today{(v.safety.accidents > 0 ? $" · {v.safety.accidents} accident{(v.safety.accidents == 1 ? "" : "s")} so far" : "")}{(v.safety.barriers ? " · barriers" : "")}{(v.safety.training ? " · trained" : "")}");
            lines[1].tooltip = "Everyone drives in: a bay each while they are on site, and two crews' cars at a shift change. More bays in Upgrades → Site.";
            lines[2].tooltip = $"Staff welfare sets the pace of everyone's own work: {Reasons(v.welfare.reasons)}. Neutral at 60; the breakroom (Upgrades → Site) and the car park move it.";
            lines[3].tooltip = $"Site safety: {Reasons(v.safety.reasons)}. A near miss is a forklift passing fast and close by someone on foot; a few end in an accident, with a claim, lost reputation and someone off work for a day. Pedestrian barriers and safety training (Upgrades → Site) make the site safer.";
            // StaffPanel.module.css .safetyLow
            if (v.safety.score < 60) lines[3].style.color = Theme.Amber700;

            foreach (var i in v.issues) NoteBox(c, i.tone, i.text);

            foreach (var g in v.groups)
            {
                var gb = Ui.Section(c, g.label, $"{g.rows.Count(r => r.status != "Going home")} here");
                if (g.rows.Count == 0) Hint(gb, "Nobody on site.");
                foreach (var p in g.rows) PersonRow(gb, p);
            }

            Roster(c, v);
            // round 7: each shift's lead (HudOffice7)
            LeadsSection(c, s);
            // round 8: who is away, booked off or leaving, and the Experts wearing down (HudOffice8)
            AbsenceSection(c, s);
            // a career that keeps the real books: posts being recruited for, resignations, agency cover (HudFinance)
            RecruitmentSection(c, s);
            PaySection(c, s);
            OfficeSection(c, v);
            TrainingSection(c, v);
        }

        void Roster(VisualElement c, StaffView v)
        {
            var cmd = runner.Commands;
            var rb = Ui.Section(c, "Roster", $"wages today {Format.FmtMoney(v.wagesToday)}");
            // StaffPanel.module.css .autoRow: the setting bold, what it means quieter under it, the toggle on the right
            var auto = Ui.Row(10);
            auto.style.marginTop = 2;
            auto.style.marginBottom = 10;
            var at = new VisualElement();
            at.Add(StylePa.Text("Crew every forklift", Theme.FsMeta, Theme.Ink900, 700));
            at.Add(StylePa.Text(v.autoCrew ? $"One operator per forklift on every shift ({v.forklifts})." : "Set operators per shift. A forklift without one stays parked.", Theme.FsCaption, Theme.Ink500));
            bool on = v.autoCrew;
            var state = StylePa.Text(on ? "On" : "Off", Theme.FsCaption, on ? Theme.Blue700 : Theme.Ink500, 600, false);
            var toggle = StylePa.Switch(on, () => Quiet(() => cmd.SetAutoCrew(!on)), "Crew every forklift on every shift");
            var control = Ui.Row(6);
            Ui.Kids(control, state, toggle);
            Ui.Kids(auto, Ui.Grow(at), control);
            rb.Add(auto);

            // roles down the side, shifts across (the original's grid: a light line round it, 2 px between rows, the shift
            // on duty's column tinted from its head down to its pay)
            var grid = StylePa.Box(Color.clear, Theme.Ink100);
            Ui.Pad(grid, 4, 4);
            rb.Add(grid);
            VisualElement Line(float minHeight = 36)
            {
                var r = Ui.Row(4);
                r.style.alignItems = Align.Stretch;
                r.style.minHeight = minHeight;
                r.style.paddingLeft = 2;
                r.style.paddingRight = 2;
                if (grid.childCount > 0) r.style.marginTop = 2;
                return r;
            }
            VisualElement Col(VisualElement e, float grow)
            {
                e.style.flexGrow = grow;
                e.style.flexBasis = 0;
                e.style.minWidth = 0;
                return e;
            }
            // .gridHead: small bold labels; "Role" sits at the bottom
            var head = Line(24);
            var roleHead = StylePa.Text("Role", Theme.FsXs, Theme.Ink500, 700, false);
            roleHead.style.letterSpacing = 0.22f;
            roleHead.style.alignSelf = Align.FlexEnd;
            StylePa.Pad(roleHead, 0, 4, 6, 4);
            Ui.Kids(head, Col(roleHead, 1.15f));
            foreach (var row in v.roster)
            {
                // .shiftHead: the shift bold, its hours and any premium small under it
                var h = new VisualElement();
                h.style.alignItems = Align.Center;
                h.style.justifyContent = Justify.FlexEnd;
                Ui.Pad(h, 4, 2);
                h.style.borderTopLeftRadius = h.style.borderTopRightRadius = 7;
                if (row.current)
                {
                    h.style.backgroundColor = Theme.Blue50;
                    h.tooltip = "On duty now";
                }
                h.Add(StylePa.Text(row.label, Theme.FsMeta, Theme.Ink900, 700, false));
                var hours = StylePa.Ellipsis(StylePa.Text(row.hours.Replace(":00", ""), Theme.FsXs, Theme.Ink500, 600, false));
                hours.style.marginTop = 1;
                h.Add(hours);
                if (row.premium > 1) h.Add(StylePa.Text($"+{R((row.premium - 1) * 100)}% pay", Theme.FsXs, Theme.Green700, 600, false));
                Ui.Kids(head, Col(h, 1));
            }
            grid.Add(head);
            foreach (var role in v.floorRoles)
            {
                // .roleCell: the vest's colour as a dot, the role bold
                var line = Line();
                var rc = Ui.Row(6);
                rc.style.paddingLeft = 4;
                rc.style.paddingRight = 4;
                rc.style.overflow = Overflow.Hidden;
                Ui.Kids(rc, StylePa.Dot(Palette.Hex(Sim.Config.Staff.VestColor(RoleOf(role))), 8), StylePa.Text(Sim.Config.Staff.ROLE_SHORT[RoleOf(role)], Theme.FsMeta, Theme.Ink800, 700, false));
                Ui.Kids(line, Col(rc, 1.15f));
                foreach (var row in v.roster)
                {
                    int n = row.counts.TryGetValue(role, out var cnt) ? cnt : 0;
                    int max = v.max.TryGetValue(role, out var m) ? m : 9;
                    var shift = row.shift;
                    var rl = role;
                    string locked = role == FloorRole.@operator && v.autoCrew ? "One per forklift (Crew every forklift is on)" : null;
                    Ui.Kids(line, Col(Stepper(n, max, locked, row.current, k => Quiet(() => cmd.SetStaffCount(shift, rl, k))), 1));
                }
                grid.Add(line);
            }
            // .payRow: a line above it, the label quieter, the pay bold
            var pay = Line();
            pay.style.borderTopWidth = 1;
            pay.style.borderTopColor = Theme.Ink100;
            var payLabel = StylePa.Text("Pay/h", Theme.FsMeta, Theme.Ink500, 700, false);
            payLabel.style.alignSelf = Align.Center;
            payLabel.style.paddingLeft = 4;
            Ui.Kids(pay, Col(payLabel, 1.15f));
            foreach (var row in v.roster)
            {
                var p = StylePa.Text(Format.FmtMoney(row.wagePerHour), Theme.FsMeta, Theme.Ink800, 700, false);
                p.style.unityTextAlign = TextAnchor.MiddleCenter;
                if (row.current)
                {
                    p.style.backgroundColor = Theme.Blue50;
                    p.style.borderBottomLeftRadius = p.style.borderBottomRightRadius = 7;
                }
                Ui.Kids(pay, Col(p, 1));
            }
            grid.Add(pay);
            var wage = Sim.Config.Staff.STAFF.wagePerHour;
            var rise = Sim.Config.Staff.SKILL.payRise;
            bool sorters = v.floorRoles.Contains(FloorRole.sorter);
            Hint(rb, $"Hourly pay for a rookie: operator ${Js.S(wage[StaffRole.@operator])}, dock checker ${Js.S(wage[StaffRole.checker])}, gate clerk ${Js.S(wage[StaffRole.clerk])}{(sorters ? $", sorter ${Js.S(wage[StaffRole.sorter])}" : "")} (skilled staff ${Js.S(rise[1])} more, experts ${Js.S(rise[2])}). No clerk: a slow self-service kiosk; two: a fast lane."
                + (sorters
                    ? v.hub
                        ? " Sorters scan the cages in the sort hall and push them to the holding rows; with none on a shift, the cages wait at the chutes and the line backs up to the inbound doors."
                        : " Sorters scan and label deliveries in the sort lanes; with none on a shift, pallets go into the racks unscanned."
                    : ""));
        }

        /// <summary>
        /// The site office: who fills its desks and what each role does for the business right now, with each one's
        /// training. Nobody until the office is rented (Upgrades → Site); the desks cap the roles together, each role has
        /// its own ceiling.
        /// </summary>
        void OfficeSection(VisualElement c, StaffView v)
        {
            var off = v.office;
            var cmd = runner.Commands;
            var body = Ui.Section(c, "Site office", off.level > 0 ? $"{off.used} of {off.desks} desks" : "not rented");
            if (off.level == 0)
            {
                // the place to rent it reads as a link (Panel.module.css .link: bold blue, underlined under the pointer)
                string Says(bool under) => $"The office block by the car park stands empty. Rent it from {StylePa.Strong(under ? "<u>Upgrades → Site</u>" : "Upgrades → Site", Theme.Blue600)}: its desks take an operations manager, logistics coordinators, accountants, IT technicians and account managers, each with an effect on the whole business.";
                var l = Hint(body, Says(false));
                l.tooltip = "Upgrades → Site";
                l.RegisterCallback<PointerEnterEvent>(_ => l.text = Says(true));
                l.RegisterCallback<PointerLeaveEvent>(_ => l.text = Says(false));
                l.RegisterCallback<ClickEvent>(_ => OpenTab(HudTab.upgrades));
                return;
            }
            foreach (var r in off.rows)
            {
                // StaffPanel.module.css .officeRow: a light line round each role, 6 px apart
                var box = StylePa.Box(Color.clear, Theme.Ink100, 9);
                StylePa.Pad(box, 6, 8, 6, 8);
                box.style.marginTop = body.childCount > 0 ? 6 : 0;
                var head = Ui.Row(8);
                var role = r.role;
                Ui.Kids(head, Ui.Grow(StylePa.Text(r.count == 1 ? r.label : r.plural, Theme.FsMeta, Theme.Ink900, 700)), Stepper(r.count, r.max, null, false, n => Quiet(() => cmd.SetOfficeCount(role, n))));
                box.Add(head);
                var what = StylePa.Text(r.text, Theme.FsCaption, Theme.Ink500);
                what.style.marginTop = 2;
                box.Add(what);
                string name = r.role.ToString();
                foreach (var m in v.officeTeam)
                    if (m.role.ToString() == name) TrainRowView(box, m, v.cash);
                body.Add(box);
            }
            var wage = Sim.Config.Staff.STAFF.wagePerHour;
            var skill = Sim.Config.Office.OFFICE.skill;
            Hint(body, $"Office staff work the day shift at their desks in the office block by the car park and are paid by the hour on site (${Js.S(wage[StaffRole.accountant])} to ${Js.S(wage[StaffRole.manager])} for a rookie); their effect holds all day while they are on the roster. Training one up a level makes their work go further: a skilled office worker counts for {Js.S(skill[1])}, an expert for {Js.S(skill[2])}.{(off.used >= off.desks && off.next != null ? $" Every desk is taken: {off.next.name} ({Format.FmtMoney(off.next.cost)}, Upgrades) adds more." : "")}");
        }

        /// <summary>Each shift's crew with their level, trait and experience, and training to the next level.</summary>
        void TrainingSection(VisualElement c, StaffView v)
        {
            if (v.training.Count == 0) return;
            var cmd = runner.Commands;
            if (trainShift == null || trainShiftOn != v.shift)
            {
                trainShift = v.shift;
                trainShiftOn = v.shift;
            }
            var crew = v.training.FindFirst(x => x.shift == trainShift) ?? v.training[0];
            bool affordable = v.cash >= crew.total;
            string discount = v.trainingCentre >= 1 ? " (a quarter off with the training centre)" : "";
            var body = Ui.Section(c, "Skills and training", $"{crew.skilled} skilled · {crew.experts} expert");
            var seg = Ui.Segmented(crew.shift, v.training.Map(x => (x.shift, x.label)).ToArray(), sh =>
            {
                trainShift = sh;
                panelDirty = true;
            });
            // the picker as wide as its options, at the start (an inline Segmented in the original)
            seg.style.alignSelf = Align.FlexStart;
            for (int i = 0; i < seg.childCount; i++) seg[i].style.flexGrow = 0;
            body.Add(seg);
            foreach (var r in crew.rows) TrainRowView(body, r, v.cash);
            if (crew.trainable > 0)
            {
                // StaffPanel's .trainAll: a full-width small button, secondary when it can be paid for, else ghost and off
                var sh = crew.shift;
                var b = StylePa.Btn($"Train the {crew.label.ToLowerInvariant()} shift up a level · {Format.FmtMoney(crew.total)}", () => Train(() => cmd.TrainShift(sh)), affordable ? StylePa.Kind.Secondary : StylePa.Kind.Ghost, affordable, affordable ? null : $"Need {Format.FmtMoney(crew.total - v.cash)} more");
                b.style.marginTop = 10;
                b.style.alignSelf = Align.Stretch;
                body.Add(b);
            }
            var xpFor = Sim.Config.Staff.SKILL.xpFor;
            var pace = Sim.Config.Staff.SKILL.pace;
            var payRise = Sim.Config.Staff.SKILL.payRise;
            var trainCost = Sim.Config.Staff.SKILL.trainCost;
            Hint(body, $"Everyone has a trait of their own and learns on the job: Skilled after {Js.S(xpFor[1])} hours at their post, Expert after {Js.S(xpFor[2])}. Each level works {R((pace[1] - 1) * 100)}% faster than a rookie and is paid ${Js.S(payRise[1])}/h more. Training moves someone up a level at once: {Format.FmtMoney(trainCost[1])} to Skilled, {Format.FmtMoney(trainCost[2])} to Expert{discount}.{(v.trainingCentre < 1 ? " The training centre (Upgrades) speeds up learning." : "")} Cutting a shift keeps its most skilled people.");
        }

        void TrainRowView(VisualElement parent, TrainRow r, double cash)
        {
            var cmd = runner.Commands;
            string id = r.id;
            bool affordable = r.cost != null && cash >= r.cost.Value;
            // Panel's .row with StaffPanel's .trainRow: 42 px, a hairline between rows, 8 px under what comes before the list
            var row = Ui.Row(9);
            if (StylePa.FirstRow(parent)) row.style.marginTop = 8;
            StylePa.ListRow(row, parent, 42);
            row.tooltip = $"{r.trait}: {r.traitText}";
            var name = new VisualElement();
            var line = NameLine(r.name, r.level, r.levelLabel, r.trait, r.agency, IsLead(r.id));
            // .nameButton: the name turns blue and underlined under the pointer, and selects the person
            if (line.childCount > 0 && line[0] is Label nameLabel)
            {
                string plain = nameLabel.text;
                line.RegisterCallback<PointerEnterEvent>(_ =>
                {
                    nameLabel.text = $"<u>{plain}</u>";
                    nameLabel.style.color = Theme.Blue700;
                });
                line.RegisterCallback<PointerLeaveEvent>(_ =>
                {
                    nameLabel.text = plain;
                    nameLabel.style.color = Theme.Ink800;
                });
            }
            line.RegisterCallback<ClickEvent>(_ => Select(new EntityRef(EntityKind.staff, id)));
            name.Add(line);
            // .xpLine: a 54 px bar, then the progress in medium quiet ink
            var xp = Ui.Row(7);
            xp.style.marginTop = 3;
            Ui.Kids(xp, Ui.Bar(r.progress, r.level == 3 ? Tone.good : Tone.info, 54, 4), Ui.Grow(StylePa.Ellipsis(StylePa.Text(r.progressText, Theme.FsCaption, Theme.Ink500, 500, false))));
            name.Add(xp);
            VisualElement end = r.cost != null
                ? StylePa.Btn(Format.FmtMoney(r.cost.Value), () => Train(() => cmd.TrainStaff(id)), affordable ? StylePa.Kind.Secondary : StylePa.Kind.Ghost, affordable, affordable ? $"Train {r.name.Split(' ')[0]} up a level" : $"Need {Format.FmtMoney(r.cost.Value - cash)} more")
                : (VisualElement)Ui.Chip("Expert", Tone.good);
            Ui.Kids(row, VestDot(r.vest), Ui.Grow(name), end);
            parent.Add(row);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Upgrades

        void UpgradesPage(VisualElement c, GameState s)
        {
            double cash = JsMath.Round(s.economy.cash);
            // Panel.module.css .money: a pale blue card with a blue line, the cash large and extra-bold
            var money = StylePa.Box(StylePa.MoneyWash, Theme.Blue100);
            StylePa.Pad(money, 11, 12, 11, 12);
            money.style.marginTop = 2;
            money.Add(StylePa.Text("Available cash", Theme.FsCaption, Theme.Ink500));
            var amount = StylePa.Text(Format.FmtMoney(cash), Theme.FsDisplay, Theme.Ink900, 800);
            amount.style.letterSpacing = -0.24f;
            amount.style.marginTop = 2;
            money.Add(amount);
            var kept = StylePa.Text("Upgrades take effect immediately and are kept in your save.", Theme.FsCaption, Theme.Ink400);
            kept.style.marginTop = 2;
            money.Add(kept);
            c.Add(money);
            SizeCard(c, s, cash);
            foreach (var (cat, title) in new[] { (UpgradeCategory.warehouse, "Warehouse"), (UpgradeCategory.site, "Site"), (UpgradeCategory.fleet, "Fleet"), (UpgradeCategory.staff, "Staff") })
            {
                var body = Ui.Section(c, title);
                foreach (var def in Upgrades.UPGRADES)
                    if (def.category == cat) UpgradeCard(body, s, def, cash);
                // gameplay depth, round 3 (HudDepth3): forklifts on hire beside buying one
                if (cat == UpgradeCategory.fleet) HireCard(body, s, cash);
                if (cat == UpgradeCategory.warehouse) EnergyCard(body, s);
            }
        }

        /// <summary>An effect text's own running-cost aside, e.g. " (+$42/h running cost)".</summary>
        static readonly System.Text.RegularExpressions.Regex RUNNING_COST_NOTE = new System.Text.RegularExpressions.Regex(@"\s*\(\+\$[\d,.]+/h running cost\)");

        void UpgradeCard(VisualElement parent, GameState s, UpgradeDef def, double cash)
        {
            int level = s.upgrades.Get(def.id);
            // a parcel hub's extra inbound door has no place at a distribution centre or a warehouse: no card there (it
            // read "Built into this site" before, which it is not)
            if (def.id == UpgradeId.inboundDock && !Sites.BaseFixtures(s).hub && level == 0) return;
            // the building caps what it can take: a small unit has room for no more docks, Eastport's cold room is already there
            int limit = Sites.UpgradeLimit(def, s);
            // full at this size, but a bigger building would have room (a staged upgrade names the size its next stage needs)
            bool needsSize = Sites.NeedsBiggerSize(def, s);
            var sizeNeeded = needsSize ? Sites.SizeForNextLevel(def, s) : null;
            // only what the site was built with is built in (Eastport's cold room, a hub's sorting area); a building with no
            // room left for more docks or rack faces, even at its biggest, is full rather than built in
            bool fixture = def.id == UpgradeId.coldRoom || def.id == UpgradeId.sortingArea;
            bool builtIn = limit == 0 && !needsSize && fixture;
            bool noRoom = limit == 0 && !needsSize && !fixture;
            bool maxed = level >= limit;
            bool runningShown = false;
            bool locked = s.progress.level < def.requiresLevel;
            double cost = Upgrades.UpgradeCost(def, level);
            bool affordable = cash >= cost;
            // Panel.module.css .upgrade: a white card with a light line, 8 px apart; installed ones on the pale ink, locked ones faded
            var box = StylePa.Box(maxed ? Theme.Ink50 : Theme.Paper, Theme.Ink150);
            StylePa.Pad(box, 11, 12, 11, 12);
            box.style.marginTop = parent.childCount > 0 ? 8 : 0;
            if (locked) box.style.opacity = 0.7f;
            var head = Ui.Row(10, false);
            // .upgradeName bold in the darkest ink, .upgradeDesc quieter under it; the level pips at the top right
            var titles = new VisualElement();
            titles.Add(StylePa.Text(def.name, Theme.FsBody, Theme.Ink900, 700));
            var desc = StylePa.Text(def.description, Theme.FsCaption, Theme.Ink500);
            desc.style.marginTop = 2;
            titles.Add(desc);
            var pips = limit > 1 ? StylePa.Pips(limit, level, Theme.Blue600, 14, 5, 3, $"Level {level} of {limit}") : null;
            if (pips != null)
            {
                pips.style.alignSelf = Align.FlexStart;
                pips.style.marginTop = 6;
            }
            Ui.Kids(head, Ui.Grow(titles), pips);
            box.Add(head);
            // what it would change (the Contracts tab's capacity forecast) and whether it goes at today's hold-ups
            if (!(maxed || locked || needsSize || builtIn))
            {
                // .upgradeImpact: mid ink; a load that goes too far in bold red or amber, a fit in amber or green
                var impact = GoalViews.Impact(s, def.id);
                if (impact.load != "")
                {
                    var l = StylePa.Text(impact.load, Theme.FsCaption, impact.loadTone == Tone.bad ? Theme.Red700 : impact.loadTone == Tone.warn ? Theme.Amber700 : Theme.Ink600, impact.loadTone == Tone.bad ? 700 : 400);
                    l.style.marginTop = 6;
                    box.Add(l);
                }
                if (impact.fit != "")
                {
                    var l = StylePa.Text(impact.fit, Theme.FsCaption, impact.fitTone == Tone.warn ? Theme.Amber700 : impact.fitTone == Tone.good ? Theme.Green700 : Theme.Ink600);
                    l.style.marginTop = impact.load != "" ? 2 : 6;
                    box.Add(l);
                }
                // what it adds to the running costs a day, where the configuration gives the number (UpgradeCosts)
                var running = UpgradeCosts.Upgrade(s, def.id);
                runningShown = running?.text != null;
                if (running?.text != null)
                {
                    var l = StylePa.Text(running.text, Theme.FsCaption, running.perDay > 0 ? Theme.Ink600 : Theme.Ink400);
                    l.style.marginTop = impact.load != "" || impact.fit != "" ? 2 : 6;
                    box.Add(l);
                }
            }
            var bottom = Ui.Row(5);
            bottom.style.marginTop = 6;
            string effect = Sites.UpgradeEffectText(def, level + 1, s);
            // the running-cost line above has the cost (the effect's own "(+$42/h running cost)" counted the forklift
            // alone, at another rate): the effect says only what it does
            if (runningShown) effect = RUNNING_COST_NOTE.Replace(effect, "");
            string note = needsSize
                ? (sizeNeeded != null ? $"{(def.levelNames != null && level < def.levelNames.Length ? def.levelNames[level] : "The next stage")} needs a {sizeNeeded.name.ToLowerInvariant()}: grow the building first" : level > 0 ? "Full for now: grow the warehouse for more room" : "No room yet: grow the warehouse first")
                : builtIn ? "Built into this site"
                : noRoom ? (level > 0 ? "Full: this building has no room for more" : "No room for one in this building")
                : maxed ? (limit > 1 ? "Fully upgraded" : "Installed")
                : locked ? Blockers.LevelBlocker(s.progress.level, def.requiresLevel)
                : effect;
            // .lockNote in quiet ink with its padlock; .upgradeEffect semibold green
            bool lockNote = needsSize || locked || noRoom;
            var color = lockNote ? Theme.Ink500 : Theme.Green700;
            var nl = lockNote ? StylePa.Text(note, Theme.FsCaption, color) : StylePa.Text(maxed || builtIn ? $"✓ {note}" : note, Theme.FsMeta, color, 600);
            if (lockNote) Ui.Kids(bottom, LockIcon(color));
            Ui.Kids(bottom, Ui.Grow(nl));
            if (!maxed && !locked && !needsSize)
            {
                // .price extra-bold (red when it cannot be paid), then Buy: primary when it can, else secondary and off
                var price = StylePa.Text(Format.FmtMoney(cost), Theme.FsBody, affordable ? Theme.Ink900 : Theme.Red700, 800, false);
                price.style.marginLeft = 8;
                var buy = StylePa.Btn("Buy", () => BuyUpgrade(runner.Net.Active.state, def), affordable ? StylePa.Kind.Primary : StylePa.Kind.Secondary, affordable, Blockers.CashBlocker(cash, cost, def.name) ?? $"Buy for {Format.FmtMoney(cost)}");
                buy.style.marginLeft = 8;
                bottom.Add(price);
                bottom.Add(buy);
            }
            box.Add(bottom);
            parent.Add(box);
        }

        /// <summary>
        /// The building's size: what it is now and which trucks it takes, the three sizes in a row, and what growing to the
        /// next one builds, needs (network level, reputation) and costs. A site from before sizes already takes every truck.
        /// </summary>
        void SizeCard(VisualElement c, GameState s, double cash)
        {
            var cmd = runner.Commands;
            var body = Ui.Section(c, "Warehouse size");
            var next = Warehouse.NextSize(s);
            var fx = Sites.EffectiveFixtures(s);
            int size = Warehouse.SiteSize(s);
            var current = Warehouse.SIZES[size - 1];
            // Panel.module.css .upgrade.sizeCard: a blue line, the pale blue of its gradient's top
            var box = StylePa.Box(Theme.Blue50, Theme.Blue200);
            StylePa.Pad(box, 11, 12, 11, 12);
            box.Add(StylePa.Text(s.building == null ? "Distribution centre (original building)" : current.name, Theme.FsBody, Theme.Ink900, 700));
            var takes = StylePa.Text($"{fx.docks} {(fx.inDocks > 0 ? "loading docks" : "docks")}{(fx.inDocks > 0 ? $" · {fx.inDocks} inbound door{(fx.inDocks == 1 ? "" : "s")}" : "")} · {fx.rackFaces} rack lines · takes {Warehouse.SizeNames(current.trucks)}", Theme.FsCaption, Theme.Ink500);
            takes.style.marginTop = 2;
            box.Add(takes);
            // .sizeSteps: three white steps; the ones done in green, the current one ringed in blue, the rest padlocked
            var steps = Ui.Row(6, false);
            steps.style.marginTop = 10;
            foreach (var z in Warehouse.SIZES)
            {
                bool now = z.size == size;
                var step = Ui.Row(5, false);
                step.style.flexGrow = 1;
                step.style.flexBasis = 0;
                step.style.minWidth = 0;
                step.style.backgroundColor = Theme.Paper;
                Ui.Round(step, Theme.RadiusSm);
                // the current step's line and ring as one 2 px blue line, its padding a pixel less to keep the size
                Theme.Border(step, now ? Theme.Blue600 : Theme.Ink150, now ? 2 : 1);
                Ui.Pad(step, now ? 5 : 6, now ? 6 : 7);
                var done = z.size <= size;
                var ink = now ? Theme.Blue600 : done ? Theme.Green700 : Theme.Ink400;
                VisualElement icon = done ? StylePa.Text("✓", Theme.FsCaption, ink, 700, false) : LockIcon(ink);
                icon.style.marginTop = 1;
                var text = new VisualElement();
                text.style.minWidth = 0;
                text.Add(StylePa.Text(z.name, Theme.FsCaption, now ? Theme.Ink900 : Theme.Ink600, 700));
                text.Add(StylePa.Text(StylePa.Capitalize(Warehouse.SizeNames(new[] { z.trucks[z.trucks.Length - 1] })), Theme.FsXs, ink, 500));
                Ui.Kids(step, icon, Ui.Grow(text));
                Ui.Kids(steps, step);
            }
            box.Add(steps);
            if (next != null)
            {
                // .sizeNext: a line above it (dashed in the original), the heading bold, the blurb quieter
                string blocker = Warehouse.GrowBlocker(s, s.progress.level, s.reputation);
                var nextBox = new VisualElement();
                nextBox.style.marginTop = 10;
                nextBox.style.paddingTop = 8;
                nextBox.style.borderTopWidth = 1;
                nextBox.style.borderTopColor = Theme.Ink150;
                box.Add(nextBox);
                nextBox.Add(StylePa.Text($"↑ Grow into a {next.name.ToLowerInvariant()}", Theme.FsMeta, Theme.Ink900, 700));
                var blurb = StylePa.Text(next.blurb, Theme.FsCaption, Theme.Ink500);
                blurb.style.marginTop = 6;
                nextBox.Add(blurb);
                double rep = System.Math.Floor(s.reputation);
                // .sizeReqs: on one line while they fit, semibold; met in green, missing in quiet ink with a padlock
                var reqs = new VisualElement();
                reqs.style.flexDirection = FlexDirection.Row;
                reqs.style.flexWrap = Wrap.Wrap;
                reqs.style.marginTop = 2;
                nextBox.Add(reqs);
                void Req(bool met, string text)
                {
                    var r = Ui.Row(4);
                    r.style.marginTop = 4;
                    r.style.marginRight = 12;
                    var col = met ? Theme.Green700 : Theme.Ink500;
                    Ui.Kids(r, met ? (VisualElement)StylePa.Text("✓", Theme.FsCaption, col, 700, false) : LockIcon(col), StylePa.Text(text, Theme.FsCaption, col, 600, false));
                    reqs.Add(r);
                }
                Req(s.progress.level >= next.requiresLevel, $"Network level {next.requiresLevel}");
                Req(rep >= next.requiresReputation, $"{Js.S(next.requiresReputation)} reputation (you have {Js.S(rep)})");
                // what the bigger building costs to run a day (Warehouse.SIZES facilityPerHour)
                var running = UpgradeCosts.Growth(s);
                if (running != null)
                {
                    var rl = StylePa.Text(running.text, Theme.FsCaption, Theme.Ink600);
                    rl.style.marginTop = 6;
                    nextBox.Add(rl);
                }
                bool hub = fx.inDocks > 0;
                string adds = $"+{(hub ? next.hub.addsDocks : next.adds.docks)} dock, {(hub ? $"+{next.hub.addsInDocks} inbound door, " : "")}+{next.adds.rackFaces} rack line{(next.adds.rackFaces == 1 ? "" : "s")}, {Warehouse.SizeNames(new[] { next.trucks[next.trucks.Length - 1] })} too";
                // .upgradeBottom: what it adds in semibold green, the price extra-bold, Grow primary when it can be done
                var bottom = Ui.Row(8);
                bottom.style.marginTop = 6;
                bool ready = blocker == null;
                bool affordable = cash >= next.cost;
                string nextName = next.name;
                Ui.Kids(bottom, Ui.Grow(StylePa.Text(adds, Theme.FsMeta, Theme.Green700, 600)), StylePa.Text(Format.FmtMoney(next.cost), Theme.FsBody, affordable ? Theme.Ink900 : Theme.Red700, 800, false),
                    StylePa.Btn("Grow", () => Order(() => Warned(cmd.ExpandWarehouse()), $"Now a {nextName.ToLowerInvariant()}"), ready && affordable ? StylePa.Kind.Primary : StylePa.Kind.Secondary, ready && affordable, blocker ?? Blockers.CashBlocker(cash, next.cost, $"Growing into a {nextName.ToLowerInvariant()}") ?? $"Grow for {Format.FmtMoney(next.cost)}"));
                nextBox.Add(bottom);
            }
            else
            {
                var built = StylePa.Text($"✓ {(s.building == null ? "Built before warehouse sizes: it takes every truck." : "The largest size: artics, large and major contracts.")}", Theme.FsMeta, Theme.Green700, 600);
                built.style.marginTop = 10;
                box.Add(built);
            }
            body.Add(box);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Dock schedule

        static readonly Dictionary<ScheduleStage, string> STAGE_LABEL = new Dictionary<ScheduleStage, string>
        {
            [ScheduleStage.booked] = "booked", [ScheduleStage.road] = "on the road", [ScheduleStage.yard] = "in the yard", [ScheduleStage.door] = "to a door",
        };

        /// <summary>
        /// The Dock schedule: the next hour's trucks by quarter-hour slot, what each booked one can move by and why not,
        /// "Spread arrivals", and the rest of the day by the hour from the contracts. Opened from the Contracts page's door
        /// waits, the trucks list or the B key.
        /// </summary>
        void SchedulePage(VisualElement c, GameState s)
        {
            var v = Schedule.View(s);
            int booked = 0;
            foreach (var sl in v.slots) booked += sl.trucks.Count(t => t.stage == ScheduleStage.booked);
            PageHead(c, $"Arrivals · {v.siteCode}", "Dock schedule", $"{v.freeLeft} of {v.allowance} free changes left today · then ${Js.S(v.fee)} a change{(v.feesToday > 0 ? $" · ${Js.S(v.feesToday)} in fees today" : "")}");
            NoteBox(c, v.yardTone == Tone.bad ? Tone.bad : v.yardTone == Tone.warn ? Tone.warn : (Tone?)null, $"{Bold("Next hour (estimate):")} {v.yard}. {DoorLine(v.doors)}");

            Spread(c, s, v.spread, v.spreadPaid, v.freeLeft);

            var bb = Ui.Section(c, "Booked arrivals", booked > 0 ? $"{booked} booked" : "none booked");
            Hint(bb, $"Clients book each truck 20 to 40 minutes ahead. Until the driver sets off you can ask for another slot, {Js.S(APPOINTMENTS.step)} minutes at a time: up to {Js.S(APPOINTMENTS.maxLater)} later or {Js.S(APPOINTMENTS.maxEarlier)} sooner. The deadline stays, so a truck moved later has less time once it is here.");
            foreach (var sl in v.slots) Slot(bb, sl, v.doors);

            var lb = Ui.Section(c, "Later today", "forecast");
            Hint(lb, "Trucks an hour your contracts are expected to bring, and the door wait the capacity forecast gives that hour. Rush hours are marked.");
            // SchedulePanel.module.css .bands: a small table, a hairline under every row, the figures right-aligned
            VisualElement BandRow(VisualElement hour, VisualElement inb, VisualElement outb, VisualElement wait)
            {
                var r = Ui.Row(0);
                r.style.borderBottomWidth = 1;
                r.style.borderBottomColor = Theme.Ink100;
                foreach (var cell in new[] { hour, inb, outb, wait }) Ui.Pad(cell, 3, 4);
                hour.style.width = 96;
                inb.style.width = 44;
                outb.style.width = 44;
                Ui.Kids(r, hour, inb, outb, Ui.Grow(wait));
                lb.Add(r);
                return r;
            }
            Label Figure(string text, Color ink, int weight = 400)
            {
                var l = StylePa.Text(text, Theme.FsCaption, ink, weight, false);
                l.style.unityTextAlign = TextAnchor.MiddleRight;
                return l;
            }
            // thead th: bold, quiet ink
            var inHead = Figure("In", Theme.Ink500, 700);
            inHead.tooltip = "Deliveries an hour";
            var outHead = Figure("Out", Theme.Ink500, 700);
            outHead.tooltip = "Orders an hour";
            BandRow(StylePa.Text("Hour", Theme.FsCaption, Theme.Ink500, 700, false), inHead, outHead, StylePa.Text("Door wait", Theme.FsCaption, Theme.Ink500, 700, false)).style.marginTop = 6;
            foreach (var b in v.bands)
            {
                // tbody th: the hour bold; a rush hour on the amber wash with its tag
                var hour = Ui.Row(5);
                Ui.Kids(hour, StylePa.Text(b.hour, Theme.FsCaption, Theme.Ink800, 700, false), b.rush ? StylePa.Tag("rush", Theme.Amber100, Theme.Amber700, Theme.FsCaption, 4) : null);
                // .risk-low mid ink, .risk-medium bold amber, .risk-high extra-bold red
                var wait = StylePa.Text(ReplaceOnce(b.wait, "likely waits ", ""), Theme.FsCaption, b.risk == QueueRisk.high ? Theme.Red700 : b.risk == QueueRisk.medium ? Theme.Amber700 : Theme.Ink600, b.risk == QueueRisk.high ? 800 : b.risk == QueueRisk.medium ? 700 : 400, false);
                var row = BandRow(hour, Figure(Js.Fixed(b.inbound, 1), Theme.Ink900), Figure(Js.Fixed(b.outbound, 1), Theme.Ink900), wait);
                if (b.rush) row.style.backgroundColor = Theme.Amber50;
            }
            foreach (var r in v.risks)
            {
                // .risks: what the estimates leave out, in quiet ink, 12 px under the table
                var l = StylePa.Text("• " + r, Theme.FsCaption, Theme.Ink500);
                l.style.marginTop = c.childCount > 0 && c[c.childCount - 1] is Label ? 2 : 12;
                c.Add(l);
            }
        }

        static string DoorLine(DoorCountsView d)
        {
            string conv = d.conveyor > 0 ? $" ({d.conveyor} with a conveyor)" : "";
            return $"{d.inbound} door{(d.inbound == 1 ? " takes" : "s take")} deliveries{conv}, {d.outbound} {(d.outbound == 1 ? "takes" : "take")} orders.";
        }

        /// <summary>"Spread arrivals": the free plan, the plan with carrier fees, or why there is nothing to spread.</summary>
        void Spread(VisualElement c, GameState s, SpreadView spread, SpreadView paid, int freeLeft)
        {
            var cmd = runner.Commands;
            // SchedulePanel.module.css .spread: a pale blue card with a blue line
            var box = StylePa.Box(Theme.Blue50, Theme.Blue100);
            box.style.marginTop = 12;
            StylePa.Pad(box, 10, 11, 10, 11);
            c.Add(box);
            void Apply(bool withFees)
            {
                if (SecondClick()) return;
                // the plan as it stands this moment (the game may have moved on since the panel drew it); every move is checked again
                var p = DoorTimeline.PlanSpread(runner.Net.Active.state, withFees);
                Ping(cmd.ApplyArrivalPlan(p.moves, withFees));
            }
            // .spreadText: medium weight, mid ink
            Label Say(string text) => StylePa.Text(text, Theme.FsMeta, Theme.Ink700, 500);
            Button Go(Button b)
            {
                b.style.alignSelf = Align.FlexStart;
                b.style.marginTop = 8;
                box.Add(b);
                return b;
            }
            if (spread == null && paid == null)
            {
                box.Add(Say("Nothing to spread: no booked arrival can be moved to save a likely wait without making a truck reach its door later."));
                return;
            }
            if (spread != null)
            {
                box.Add(Say($"{Bold("Spread arrivals:")} could save {spread.saves}; uses {spread.free} of your {freeLeft} free change{(freeLeft == 1 ? "" : "s")}. No truck should reach its door later for it. Most waits are short, so a long one the schedule expects comes true only now and then (about one in three in test games): it moves a truck only for a wait well beyond the move."));
                PlanMoves(box, spread.moves);
                Go(StylePa.Btn("Spread arrivals", () => Apply(false), StylePa.Kind.Primary));
            }
            if (paid != null && paid.charged > 0)
            {
                var l = Say($"{(spread != null ? "With carrier fees as well: " : Bold("No free changes left. With carrier fees: "))}could save {paid.saves}, for ${Js.S(paid.fees)} (not refunded if you undo a move).");
                l.style.marginTop = spread != null ? 8 : 0;
                box.Add(l);
                PlanMoves(box, paid.moves);
                Go(StylePa.Btn($"Spread with fees · ${Js.S(paid.fees)}", () => Apply(true), StylePa.Kind.Secondary));
            }
        }

        /// <summary>Each move of a plan: its arrival now and after, the deadline it keeps, and the time it leaves (tight ones flagged).</summary>
        static void PlanMoves(VisualElement box, List<SpreadMove> moves)
        {
            for (int i = 0; i < moves.Count; i++)
            {
                // .planMoves: mid ink, a tight one in amber
                var m = moves[i];
                var l = StylePa.Text($"• {Bold(m.id)} {m.from} → {m.to} · deadline {m.due} (unchanged) · {Js.S(m.spare)} min to spare after its door time{(m.tight ? ": tight, a slow door could still make it late" : "")}", Theme.FsCaption, m.tight ? Theme.Amber700 : Theme.Ink700);
                l.style.marginTop = i == 0 ? 4 : 2;
                box.Add(l);
            }
        }

        void Slot(VisualElement parent, ScheduleSlot sl, DoorCountsView doors)
        {
            // SchedulePanel.module.css .slot: a pale card with a light line, 6 px apart; the current quarter white with a blue line
            var box = StylePa.Box(sl.now ? Theme.Paper : Theme.Ink50, sl.now ? Theme.Blue200 : Theme.Ink100);
            StylePa.Pad(box, 7, 9, 8, 9);
            box.style.marginTop = 6;
            var head = Ui.Row(10);
            Label Count(string arrow, int n, int d, string tip)
            {
                // .slotCount semibold and quiet; a full quarter extra-bold amber (.full)
                bool full = d > 0 && n >= d;
                var l = StylePa.Text($"{arrow} {n}/{d}", Theme.FsCaption, full ? Theme.Amber700 : Theme.Ink500, full ? 800 : 600, false);
                l.tooltip = tip;
                return l;
            }
            Ui.Kids(head, Ui.Grow(StylePa.Text(sl.now ? $"Now · {sl.at}" : sl.at, Theme.FsMeta, Theme.Ink900, 800, false)),
                Count("↓", sl.inbound, doors.inbound, "Booked deliveries in this quarter-hour against the doors that take them"),
                Count("↑", sl.outbound, doors.outbound, "Booked orders in this quarter-hour against the doors that take them"));
            box.Add(head);
            if (sl.trucks.Count == 0)
            {
                var free = StylePa.Text("Free", Theme.FsCaption, Theme.Ink400);
                free.style.marginTop = 4;
                box.Add(free);
            }
            foreach (var t in sl.trucks) TruckLine(box, t);
            parent.Add(box);
        }

        void TruckLine(VisualElement box, ScheduleTruck t)
        {
            var cmd = runner.Commands;
            string id = t.id;
            // .truck: a hairline above each truck
            var wrap = new VisualElement();
            wrap.style.marginTop = 4;
            wrap.style.paddingTop = 5;
            wrap.style.borderTopWidth = 1;
            wrap.style.borderTopColor = Theme.Ink100;
            var top = Ui.Row(6);
            var dir = StylePa.Text(t.direction == TruckDirection.inbound ? "↓" : "↑", Theme.FsMeta, Theme.Ink900, 700, false);
            dir.tooltip = t.direction == TruckDirection.inbound ? "Delivery" : "Order";
            // .who: mid ink, cut with an ellipsis
            var who = StylePa.Ellipsis(StylePa.Text($"{t.who} · {Js.S(t.pallets)} pal", Theme.FsMeta, Theme.Ink600, 400, false));
            who.tooltip = t.who;
            // EntityLink: bold blue
            var link = StylePa.Link(t.id, () => Select(new EntityRef(EntityKind.truck, id)));
            link.style.alignSelf = Align.Center;
            var chip = StylePa.Ellipsis(Ui.Chip(t.wait, t.waitTone));
            chip.style.maxWidth = 132;
            Ui.Kids(top, dir, link, Ui.Grow(who), chip);
            wrap.Add(top);
            string stage = STAGE_LABEL[t.stage];
            // .truckMeta: quiet ink
            var meta = StylePa.Text($"{(t.eta == "here" ? stage : $"{stage} for {t.eta}")}{(!string.IsNullOrEmpty(t.moved) ? $" (moved {t.moved} from {t.firstEta})" : "")} · done by {t.due}", Theme.FsCaption, Theme.Ink500);
            meta.style.marginTop = 3;
            wrap.Add(meta);
            if (t.moves.Count > 0 || t.canUndo)
            {
                // .moves: the rebooking buttons, 4 px apart
                var a = StylePa.Buttons(wrap, 3);
                foreach (var m in t.moves)
                {
                    double minutes = m.minutes;
                    var b = StylePa.AddTo(a, StylePa.MoveBtn(m.label, () =>
                    {
                        if (SecondClick()) return;
                        Ping(cmd.RebookArrival(id, minutes));
                    }, m.ok, m.tip), 4);
                    b.style.marginTop = 2;
                }
                if (t.canUndo)
                {
                    var u = StylePa.AddTo(a, StylePa.MoveBtn("Undo", () =>
                    {
                        if (SecondClick()) return;
                        Ping(cmd.UndoRebooking(id));
                    }, true, $"Back to its first slot, {t.firstEta}", true), 4);
                    u.style.marginTop = 2;
                }
            }
            // .fixed: why it cannot move, in the faint ink
            if (!string.IsNullOrEmpty(t.@fixed))
            {
                var f = StylePa.Text(t.@fixed, Theme.FsCaption, Theme.Ink400);
                f.style.marginTop = 3;
                wrap.Add(f);
            }
            if (!string.IsNullOrEmpty(t.note))
            {
                var n = StylePa.Text(t.note, Theme.FsCaption, Theme.Ink400);
                n.style.marginTop = 3;
                wrap.Add(n);
            }
            box.Add(wrap);
        }
    }
}
