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

        /// <summary>A text colour for a tone (the original's text-good, text-warn… classes).</summary>
        static Color TextTone(Tone t) => Ui.ToneColor(t == Tone.neutral || t == Tone.accent ? Tone.info : t);

        /// <summary>
        /// The site's rush-hour capacity (the original Workload): what gives first and why at the top, the door waits, the
        /// tightest limits, and every limit a press away (folded by default, so the bottleneck's line and the offers stay
        /// in view).
        /// </summary>
        void Workload(VisualElement c, CapacityView load)
        {
            var box = new VisualElement();
            box.style.marginTop = 12;
            Ui.Pad(box, 10, 12);
            Ui.Round(box, 8);
            Border(box, 1, Ui.Line);
            box.style.backgroundColor = new Color(1, 1, 1, 0.03f);
            var head = Ui.Row();
            Ui.Kids(head, Ui.Grow(Ui.T("Rush-hour capacity", 12, Ui.Ink, true)), Ui.Chip($"{load.label}{(load.overall != null ? $" · {Js.S(load.overall.Value)}%" : "")}", load.tone));
            box.Add(head);
            if (!string.IsNullOrEmpty(load.headline))
            {
                var why = Ui.T($"{Bold(Toned(load.headline, load.tone))} {load.why} {load.advice}", 11, Ui.Ink);
                why.style.marginTop = 6;
                box.Add(why);
            }
            CapacityActions(box, load.actions);
            DoorQueues(box, load.doorQueues);
            var rows = load.rows.Filter(Listed);
            var shortRows = Capacity.ShortRows(rows);
            foreach (var r in allLimits ? rows : shortRows) LoadBar(box, r);
            if (rows.Count > shortRows.Count)
            {
                var more = Link(allLimits ? "Show the tightest limits only" : $"All {rows.Count} limits", () =>
                {
                    allLimits = !allLimits;
                    panelDirty = true;
                });
                more.style.marginTop = 4;
                box.Add(more);
            }
            foreach (var r in load.risks)
            {
                var l = Ui.T("• " + r, 11, Ui.Muted);
                l.style.marginTop = 3;
                box.Add(l);
            }
            var hint = Ui.T($"{load.basis} Past the mark ({R(Capacity.LOAD_MARK * 100)}%) trucks start to queue.", 11, Ui.Faint);
            hint.style.marginTop = 6;
            box.Add(hint);
            c.Add(box);
        }

        /// <summary>Buttons for what would help: the upgrade, the Staff tab, or the place in the warehouse.</summary>
        void CapacityActions(VisualElement box, List<CapacityAction> actions)
        {
            if (actions.Count == 0) return;
            var a = Actions(box);
            foreach (var act in actions)
            {
                var x = act;
                ActionButton(a, x.label, () =>
                {
                    if (x.kind == CapacityActionKind.upgrade) OpenTab(HudTab.upgrades);
                    else if (x.kind == CapacityActionKind.staff) OpenTab(HudTab.staff);
                    else if (x.entity != null) Select(x.entity);
                });
            }
        }

        /// <summary>The door waits worth a line (a wait at the rush, not a share of capacity, so not a bar), and the Dock schedule.</summary>
        void DoorQueues(VisualElement box, List<DoorQueueLine> lines)
        {
            if (lines.Count == 0) return;
            foreach (var q in lines)
            {
                var l = Ui.T("• " + q.text, 11, TextTone(q.tone), true);
                l.style.marginTop = 4;
                box.Add(l);
            }
            ActionButton(Actions(box), "Dock schedule", () => OpenTab(HudTab.schedule), false, true, "Booked arrivals you can move to quieter quarter-hours (B)");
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
                    var r = Ui.Row();
                    r.style.marginTop = 3;
                    Ui.Kids(r, Ui.Grow(Ui.T(p.client, 12, Ui.Ink)), Ui.Chip(p.outcome, p.tone));
                    pb.Add(r);
                }
            }
        }

        /// <summary>A card's top: who (the client, its goods), and a chip.</summary>
        static void CardTop(VisualElement box, string client, string sub, string chip, Tone tone)
        {
            var top = Ui.Row(8, false);
            var who = new VisualElement();
            who.Add(Ui.T(client, 13, Ui.Ink, true));
            who.Add(Ui.T(sub, 11, Ui.Muted));
            Ui.Kids(top, Ui.Grow(who), Ui.Chip(chip, tone));
            box.Add(top);
        }

        /// <summary>The flows line and what the client brings in a day.</summary>
        static void Flows(VisualElement box, string flows, string daily)
        {
            var r = Ui.Row(8);
            r.style.marginTop = 6;
            var d = Ui.T($"{daily}/day", 12, Ui.ToneColor(Tone.good), true, false);
            d.tooltip = "Expected revenue on an average day";
            Ui.Kids(r, Ui.Grow(Ui.T(flows, 12, Ui.Ink, true)), d);
            box.Add(r);
        }

        /// <summary>A card's foot: when it ends, and its buttons.</summary>
        static VisualElement Foot(VisualElement box, string when, bool urgent)
        {
            var foot = Ui.Row(6);
            foot.style.marginTop = 8;
            Ui.Kids(foot, Ui.Grow(Ui.T(when, 12, urgent ? Ui.ToneColor(Tone.warn) : Ui.Muted, urgent)));
            box.Add(foot);
            return foot;
        }

        static Button Danger(Button b)
        {
            b.style.backgroundColor = Ui.ToneColor(Tone.bad);
            b.style.color = Color.white;
            return b;
        }

        void OfferCardView(VisualElement parent, OfferCard o)
        {
            var cmd = runner.Commands;
            var box = Ui.CardBox(o.renewal ? Tone.good : (Tone?)null);
            CardTop(box, o.client, $"{o.category} · {string.Join(", ", o.products)}", o.badge, o.renewal ? Tone.good : Tone.info);
            Flows(box, o.flows, o.daily);
            var terms = new VisualElement();
            terms.style.marginTop = 6;
            foreach (var (label, value) in new[] { ("Loads", $"{o.pallets} · {o.trucks}"), ("Windows", o.windows), ("Pay", $"{o.pay} · {o.xp}"), ("Service", $"{o.sla} · {o.term}") })
            {
                var r = Ui.Row(10, false);
                r.style.marginTop = 3;
                var l = Ui.T(label, 12, Ui.Faint, false, false);
                l.style.width = 58;
                l.style.flexShrink = 0;
                Ui.Kids(r, l, Ui.Grow(Ui.T(value, 12, Ui.Ink)));
                terms.Add(r);
            }
            box.Add(terms);

            var impact = new VisualElement();
            impact.style.marginTop = 8;
            Ui.Pad(impact, 8, 10);
            Ui.Round(impact, 8);
            impact.style.backgroundColor = new Color(1, 1, 1, 0.03f);
            var ih = Ui.T((o.renewal ? "Rush-hour capacity on the new terms" : "Rush-hour capacity if you accept").ToUpperInvariant(), 10, Ui.Muted, true);
            ih.style.letterSpacing = 0.6f;
            impact.Add(ih);
            if (o.capacity != null)
                foreach (var r in o.capacity.rows)
                    if (OfferRow(r)) LoadBar(impact, r);
            if (!string.IsNullOrEmpty(o.impact))
            {
                var l = Ui.T(o.impact, 11, TextTone(o.impactTone), true);
                l.style.marginTop = 5;
                impact.Add(l);
            }
            if (o.capacity != null && o.capacity.tone != Tone.good && !string.IsNullOrEmpty(o.capacity.why))
            {
                var l = Ui.T($"{o.capacity.why} {o.capacity.advice}", 11, Ui.Ink);
                l.style.marginTop = 4;
                impact.Add(l);
            }
            box.Add(impact);
            if (!string.IsNullOrEmpty(o.missing)) NoteBox(box, Tone.bad, $"{o.missing} (Upgrades tab).");

            string id = o.id;
            var foot = Foot(box, o.renewal ? $"Term ends in {o.expiresIn}" : $"Expires in {o.expiresIn}", o.expiring);
            Ui.Kids(foot, Ui.Btn(o.renewal ? "Let it end" : "Decline", () => Ping(cmd.DeclineOffer(id))),
                Ui.Btn(o.renewal ? "Renew" : "Accept", () => Ping(cmd.AcceptOffer(id)), true, string.IsNullOrEmpty(o.missing), string.IsNullOrEmpty(o.missing) ? null : o.missing));
            parent.Add(box);
        }

        void ClientCardView(VisualElement parent, ContractCard k, OffPeakCard advice)
        {
            var cmd = runner.Commands;
            string id = k.id;
            var box = Ui.CardBox(k.warned ? Tone.bad : (Tone?)null);
            CardTop(box, k.client, $"{k.category} · {string.Join(", ", k.products)}", k.status, k.tone);
            Flows(box, k.flows, k.daily);
            ServiceLine(box, k);
            if (k.offPeak != null)
            {
                bool asking = askOffFor == id;
                var op = Ui.Row(8);
                op.style.marginTop = 6;
                op.tooltip = k.offPeak.hint;
                var text = Ui.T(k.offPeak.text + (!string.IsNullOrEmpty(k.offPeak.change) ? Bold(Toned($" · {k.offPeak.change}", Tone.info)) : ""), 11, Ui.Muted);
                var buttons = Ui.Row(6);
                if (asking)
                    Ui.Kids(buttons, Ui.Btn("Not now", () =>
                    {
                        askOffFor = null;
                        panelDirty = true;
                    }), Ui.Btn($"Ask · −${R(advice?.costPerDay ?? 0)} a day", () =>
                    {
                        askOffFor = null;
                        Ping(cmd.SetContractOffPeak(id, true));
                    }, true));
                else
                {
                    bool wants = k.offPeak.wants;
                    Ui.Kids(buttons, Ui.Btn(wants ? "Back to any time" : "Ask for off-peak", () =>
                    {
                        // asking costs money every day from midnight: say what first; going back costs nothing
                        if (!wants && advice != null && advice.costPerDay >= 1)
                        {
                            askOffFor = id;
                            panelDirty = true;
                        }
                        else Ping(cmd.SetContractOffPeak(id, !wants));
                    }));
                }
                Ui.Kids(op, Ui.Grow(text), buttons);
                box.Add(op);
                if (advice != null) OffPeakAdviceLines(box, advice, asking);
            }
            if (k.warned)
                NoteBox(box, Tone.bad, (k.staysTerm
                    ? $"Back to {Js.S(k.slaTarget)}% on time, or they will not renew (they stay to the end of this term)."
                    : $"Back to {Js.S(k.slaTarget)}% on time within {k.graceLeft} more shipment{(k.graceLeft == 1 ? "" : "s")}, or they leave (reputation {Js.S(Sim.Config.Contracts.SLA.terminatedRep)}).") + " The Performance tab shows what is making shipments late.");
            var stats = Ui.Row(12);
            stats.style.flexWrap = Wrap.Wrap;
            stats.style.marginTop = 6;
            Ui.Kids(stats, Ui.T($"{Bold(Js.S(k.shipments))} {(k.shipments == 1 ? "shipment" : "shipments")}", 11, Ui.Muted, false, false), Ui.T($"{Bold(k.revenue)} earned", 11, Ui.Muted, false, false),
                k.penalties != "$0" ? Ui.T($"{Bold(Toned(k.penalties, Tone.bad))} penalties", 11, Ui.Muted, false, false) : null);
            box.Add(stats);
            var foot = Foot(box, k.renewalOffered ? "Renewal offered above" : $"Ends in {k.endsIn}", false);
            if (confirmCancel == id)
                Ui.Kids(foot, Ui.Btn("Keep", () =>
                {
                    confirmCancel = null;
                    panelDirty = true;
                }), Danger(Ui.Btn($"Cancel · {k.cancelFee}", () =>
                {
                    confirmCancel = null;
                    Ping(cmd.CancelContract(id));
                }, false, true, $"Cancel for {k.cancelFee} and {Js.S(-Sim.Config.Contracts.SLA.cancelledRep)} reputation")));
            else
                Ui.Kids(foot, Ui.Btn("Cancel…", () =>
                {
                    confirmCancel = id;
                    panelDirty = true;
                }, false, true, $"Ending it early costs {k.cancelFee} and some reputation"));
            parent.Add(box);
        }

        /// <summary>Recent shipments on time, against the agreed share (the original Service).</summary>
        static void ServiceLine(VisualElement box, ContractCard k)
        {
            if (k.recentTotal == 0)
            {
                var l = Ui.T($"{(k.judgedFrom != null ? $"Settling in: service judged from {k.judgedFrom}" : "No shipments judged yet")} · {Js.S(k.slaTarget)}% on time agreed", 11, Ui.Muted);
                l.style.marginTop = 6;
                box.Add(l);
                return;
            }
            var wrap = new VisualElement();
            wrap.style.marginTop = 6;
            var head = Ui.Row(8);
            Ui.Kids(head, Ui.Grow(Ui.T($"On time, last {k.recentTotal}: {Bold(Js.S(k.recentOnTime))}", 11, Ui.Muted, false, false)), Ui.T($"{Bold(Toned($"{Js.S(k.recentShare)}%", k.tone))} / {Js.S(k.slaTarget)}% agreed", 11, Ui.Muted, false, false));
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
            var why = Ui.T(a.why, 11, a.verdict == OffPeakVerdict.helps ? TextTone(Tone.good) : a.verdict == OffPeakVerdict.moves ? TextTone(Tone.warn) : Ui.Ink);
            why.style.marginTop = 4;
            box.Add(why);
            if (a.verdict != OffPeakVerdict.already)
                box.Add(Ui.T($"Estimate if asked: deliveries at the rush {Js.Fixed(a.rushTrucks[0], 1)} → {Js.Fixed(a.rushTrucks[1], 1)} an hour · door wait at the rush {R(a.rushWait[0])} → {R(a.rushWait[1])} min, after it {R(a.afterWait[0])} → {R(a.afterWait[1])} min{(a.forklifts != null ? $" · forklifts at the rush {R(a.forklifts[0] * 100)}% → {R(a.forklifts[1] * 100)}% busy" : "")}{(a.forkliftsAfter != null ? $", after it {R(a.forkliftsAfter[0] * 100)}% → {R(a.forkliftsAfter[1] * 100)}%" : "")}.", 11, Ui.Faint));
            if (asking)
                box.Add(Ui.T($"From midnight its deliveries avoid the rush for the day, and every pallet it delivers pays 5% less (about ${R(a.costPerDay)} a day); the waits are estimates, the cost is not.", 11, Ui.Faint));
        }

        // -------------------------------------------------------------------------------------------------------------
        // Staff

        /// <summary>The crew the training list shows, and the shift on duty when it was chosen (a new shift shows its own crew, as the original's keyed section).</summary>
        ShiftId? trainShift;
        ShiftId trainShiftOn;

        static StaffRole RoleOf(FloorRole r) => (StaffRole)(int)r;

        /// <summary>A vest swatch: the role's colour with the reflective band low down.</summary>
        static VisualElement VestDot(string vest)
        {
            var dot = Swatch(Palette.Hex(vest), 12, 18, 4);
            var band = new VisualElement();
            band.style.position = Position.Absolute;
            band.style.left = 0;
            band.style.right = 0;
            band.style.bottom = 0;
            band.style.height = 5;
            band.style.backgroundColor = new Color(1, 1, 1, 0.55f);
            band.style.borderBottomLeftRadius = band.style.borderBottomRightRadius = 4;
            dot.Add(band);
            return dot;
        }

        /// <summary>Skill level as three pips: one for a rookie, two skilled, three expert (grey, blue, green).</summary>
        static VisualElement SkillPips(int level, string label)
        {
            var fill = level >= 3 ? Ui.ToneColor(Tone.good) : level == 2 ? Ui.ToneColor(Tone.info) : new Color(1, 1, 1, 0.45f);
            return Pips(3, level, fill, 8, 4, label);
        }

        /// <summary>Someone's name, pips, trait and agency badge on one line.</summary>
        static VisualElement NameLine(string name, int level, string levelLabel, string trait, bool agency)
        {
            var line = Ui.Row(5);
            line.style.flexWrap = Wrap.Wrap;
            Ui.Kids(line, Ui.T(name, 12, Ui.Ink, true, false), SkillPips(level, levelLabel), !string.IsNullOrEmpty(trait) ? Badge(trait, Tone.accent) : null);
            if (agency)
            {
                var a = Badge("Agency", Tone.info);
                a.tooltip = "Taken on from an agency for the peak season, at a premium; released when it is over";
                Ui.Kids(line, a);
            }
            return line;
        }

        void PersonRow(VisualElement parent, StaffRow p)
        {
            string id = p.id;
            var r = Ui.Row(8);
            Ui.Pad(r, 4, 6);
            Ui.Round(r, 5);
            r.style.marginTop = 2;
            var name = new VisualElement();
            name.Add(NameLine(p.name, p.level, p.levelLabel, p.trait, p.agency));
            var act = Ui.T(p.activity, 11, Ui.Muted, false, false);
            act.style.overflow = Overflow.Hidden;
            act.style.textOverflow = TextOverflow.Ellipsis;
            name.Add(act);
            Ui.Kids(r, VestDot(p.vest), Ui.Grow(name), Ui.Chip(p.status, p.tone));
            parent.Add(Ui.Clickable(r, () => Select(new EntityRef(EntityKind.staff, id)), $"{p.levelLabel} · {p.trait}: {p.traitText}"));
        }

        /// <summary>A count with − and + buttons; `locked` (a reason) shows the count alone. `current`: the shift on duty now.</summary>
        static VisualElement Stepper(int value, int max, string locked, bool current, System.Action<int> set)
        {
            var cell = Ui.Row(4);
            cell.style.justifyContent = Justify.Center;
            Ui.Pad(cell, 3, 2);
            Ui.Round(cell, 5);
            if (current) cell.style.backgroundColor = new Color(0.18f, 0.37f, 0.82f, 0.18f);
            var n = Ui.T(Js.S(value), 13, locked != null ? Ui.Muted : Ui.Ink, true, false);
            if (locked != null)
            {
                cell.Add(n);
                cell.tooltip = locked;
                return cell;
            }
            Ui.Kids(cell, Ui.Btn("−", () => set(value - 1), false, value > 0, null, 11), n, Ui.Btn("+", () => set(value + 1), false, value < max, null, 11));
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
            if (v.safety.score < 60) lines[3].style.color = Ui.ToneColor(Tone.warn);

            foreach (var i in v.issues) NoteBox(c, i.tone, i.text);

            foreach (var g in v.groups)
            {
                var gb = Ui.Section(c, g.label, $"{g.rows.Count(r => r.status != "Going home")} here");
                if (g.rows.Count == 0) Hint(gb, "Nobody on site.");
                foreach (var p in g.rows) PersonRow(gb, p);
            }

            Roster(c, v);
            OfficeSection(c, v);
            TrainingSection(c, v);
        }

        void Roster(VisualElement c, StaffView v)
        {
            var cmd = runner.Commands;
            var rb = Ui.Section(c, "Roster", $"wages today {Format.FmtMoney(v.wagesToday)}");
            var auto = Ui.Row(8);
            auto.style.marginTop = 4;
            var at = new VisualElement();
            at.Add(Ui.T("Crew every forklift", 12, Ui.Ink, true));
            at.Add(Ui.T(v.autoCrew ? $"One operator per forklift on every shift ({v.forklifts})." : "Set operators per shift. A forklift without one stays parked.", 11, Ui.Muted));
            bool on = v.autoCrew;
            Ui.Kids(auto, Ui.Grow(at), Ui.Btn(on ? "On" : "Off", () => Quiet(() => cmd.SetAutoCrew(!on)), on, true, "Crew every forklift on every shift"));
            rb.Add(auto);

            // roles down the side, shifts across (the original's grid)
            VisualElement Line()
            {
                var r = Ui.Row(4);
                r.style.marginTop = 4;
                return r;
            }
            VisualElement Col(VisualElement e, float grow)
            {
                e.style.flexGrow = grow;
                e.style.flexBasis = 0;
                e.style.minWidth = 0;
                return e;
            }
            var head = Line();
            head.style.marginTop = 8;
            Ui.Kids(head, Col(Ui.T("Role", 11, Ui.Muted, true, false), 1.15f));
            foreach (var row in v.roster)
            {
                var h = new VisualElement();
                h.style.alignItems = Align.Center;
                Ui.Round(h, 5);
                if (row.current)
                {
                    h.style.backgroundColor = new Color(0.18f, 0.37f, 0.82f, 0.18f);
                    h.tooltip = "On duty now";
                }
                h.Add(Ui.T(row.label, 12, row.current ? Ui.Ink : Ui.Muted, true, false));
                h.Add(Ui.T(row.hours.Replace(":00", ""), 10, Ui.Faint, false, false));
                if (row.premium > 1) h.Add(Ui.T($"+{R((row.premium - 1) * 100)}% pay", 10, Ui.ToneColor(Tone.good), false, false));
                Ui.Kids(head, Col(h, 1));
            }
            rb.Add(head);
            foreach (var role in v.floorRoles)
            {
                var line = Line();
                var rc = Ui.Row(6);
                Ui.Kids(rc, Swatch(Palette.Hex(Sim.Config.Staff.VestColor(RoleOf(role))), 8, 12, 2), Ui.T(Sim.Config.Staff.ROLE_SHORT[RoleOf(role)], 12, Ui.Ink, false, false));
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
                rb.Add(line);
            }
            var pay = Line();
            Ui.Kids(pay, Col(Ui.T("Pay/h", 12, Ui.Muted, false, false), 1.15f));
            foreach (var row in v.roster)
            {
                var p = Ui.T(Format.FmtMoney(row.wagePerHour), 12, row.current ? Ui.Ink : Ui.Muted, row.current, false);
                p.style.unityTextAlign = TextAnchor.MiddleCenter;
                Ui.Kids(pay, Col(p, 1));
            }
            rb.Add(pay);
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
                var l = Hint(body, $"The office block by the car park stands empty. Rent it from {Bold(Toned("Upgrades → Site", Tone.info))}: its desks take an operations manager, logistics coordinators, accountants, IT technicians and account managers, each with an effect on the whole business.");
                Ui.Clickable(l, () => OpenTab(HudTab.upgrades), "Upgrades → Site");
                return;
            }
            foreach (var r in off.rows)
            {
                var box = new VisualElement();
                box.style.marginTop = 8;
                var head = Ui.Row(8);
                var role = r.role;
                Ui.Kids(head, Ui.Grow(Ui.T(r.count == 1 ? r.label : r.plural, 12, Ui.Ink, true)), Stepper(r.count, r.max, null, false, n => Quiet(() => cmd.SetOfficeCount(role, n))));
                box.Add(head);
                box.Add(Ui.T(r.text, 11, Ui.Muted));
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
            seg.style.marginTop = 4;
            body.Add(seg);
            foreach (var r in crew.rows) TrainRowView(body, r, v.cash);
            if (crew.trainable > 0)
            {
                var sh = crew.shift;
                var b = Ui.Btn($"Train the {crew.label.ToLowerInvariant()} shift up a level · {Format.FmtMoney(crew.total)}", () => Train(() => cmd.TrainShift(sh)), false, affordable, affordable ? null : $"Need {Format.FmtMoney(crew.total - v.cash)} more");
                b.style.marginTop = 8;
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
            var row = Ui.Row(8);
            Ui.Pad(row, 4, 6);
            row.style.marginTop = 2;
            row.tooltip = $"{r.trait}: {r.traitText}";
            var name = new VisualElement();
            var line = NameLine(r.name, r.level, r.levelLabel, r.trait, r.agency);
            Ui.Round(line, 4);
            name.Add(Ui.Clickable(line, () => Select(new EntityRef(EntityKind.staff, id))));
            var xp = Ui.Row(6);
            xp.style.marginTop = 3;
            Ui.Kids(xp, Ui.Bar(r.progress, r.level == 3 ? Tone.good : Tone.info, -1, 4), Ui.T(r.progressText, 10, Ui.Faint, false, false));
            name.Add(xp);
            VisualElement end = r.cost != null
                ? Ui.Btn(Format.FmtMoney(r.cost.Value), () => Train(() => cmd.TrainStaff(id)), false, affordable, affordable ? $"Train {r.name.Split(' ')[0]} up a level" : $"Need {Format.FmtMoney(r.cost.Value - cash)} more")
                : (VisualElement)Ui.Chip("Expert", Tone.good);
            Ui.Kids(row, VestDot(r.vest), Ui.Grow(name), end);
            parent.Add(row);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Upgrades

        void UpgradesPage(VisualElement c, GameState s)
        {
            double cash = JsMath.Round(s.economy.cash);
            var money = Ui.CardBox();
            money.Add(Ui.T("Available cash", 11, Ui.Muted));
            money.Add(Ui.T(Format.FmtMoney(cash), 20, Ui.Ink, true));
            money.Add(Ui.T("Upgrades take effect immediately and are kept in your save.", 11, Ui.Faint));
            c.Add(money);
            SizeCard(c, s, cash);
            foreach (var (cat, title) in new[] { (UpgradeCategory.warehouse, "Warehouse"), (UpgradeCategory.site, "Site"), (UpgradeCategory.fleet, "Fleet"), (UpgradeCategory.staff, "Staff") })
            {
                var body = Ui.Section(c, title);
                foreach (var def in Upgrades.UPGRADES)
                    if (def.category == cat) UpgradeCard(body, s, def, cash);
            }
        }

        void UpgradeCard(VisualElement parent, GameState s, UpgradeDef def, double cash)
        {
            int level = s.upgrades.Get(def.id);
            // the building caps what it can take: a small unit has room for no more docks, Eastport's cold room is already there
            int limit = Sites.UpgradeLimit(def, s);
            // full at this size, but a bigger building would have room (a staged upgrade names the size its next stage needs)
            bool needsSize = Sites.NeedsBiggerSize(def, s);
            var sizeNeeded = needsSize ? Sites.SizeForNextLevel(def, s) : null;
            bool builtIn = limit == 0 && !needsSize;
            bool maxed = level >= limit;
            bool locked = s.progress.level < def.requiresLevel;
            double cost = Upgrades.UpgradeCost(def, level);
            bool affordable = cash >= cost;
            var box = Ui.CardBox(maxed ? Tone.good : locked ? Tone.neutral : Tone.info);
            var head = Ui.Row();
            Ui.Kids(head, Ui.Grow(Ui.T(def.name, 13, maxed || locked ? Ui.Muted : Ui.Ink, true)), limit > 1 ? Pips(limit, level, Ui.ToneColor(Tone.info), 14, 5, $"Level {level} of {limit}") : null);
            box.Add(head);
            box.Add(Ui.T(def.description, 12, Ui.Muted));
            // what it would change (the Contracts tab's capacity forecast) and whether it goes at today's hold-ups
            if (!(maxed || locked || needsSize || builtIn))
            {
                var impact = GoalViews.Impact(s, def.id);
                if (impact.load != "") box.Add(Ui.T(impact.load, 11, impact.loadTone == Tone.bad || impact.loadTone == Tone.warn ? Ui.ToneColor(impact.loadTone) : Ui.Ink));
                if (impact.fit != "") box.Add(Ui.T(impact.fit, 11, impact.fitTone == Tone.warn || impact.fitTone == Tone.good ? Ui.ToneColor(impact.fitTone) : Ui.Ink));
            }
            var bottom = Ui.Row(6);
            bottom.style.marginTop = 5;
            string note = needsSize
                ? (sizeNeeded != null ? $"{(def.levelNames != null && level < def.levelNames.Length ? def.levelNames[level] : "The next stage")} needs a {sizeNeeded.name.ToLowerInvariant()}: grow the building first" : level > 0 ? "Full for now: grow the warehouse for more room" : "No room yet: grow the warehouse first")
                : builtIn ? "Built into this site"
                : maxed ? (limit > 1 ? "Fully upgraded" : "Installed")
                : locked ? Blockers.LevelBlocker(s.progress.level, def.requiresLevel)
                : Sites.UpgradeEffectText(def, level + 1, s);
            var color = needsSize || locked ? Ui.ToneColor(Tone.warn) : maxed || builtIn ? Ui.ToneColor(Tone.good) : Ui.ToneColor(Tone.info);
            var nl = Ui.T(maxed || builtIn ? $"✓ {note}" : note, 11, color);
            if (needsSize || locked) Ui.Kids(bottom, LockIcon(color));
            Ui.Kids(bottom, Ui.Grow(nl));
            if (!maxed && !locked && !needsSize)
                Ui.Kids(bottom, Ui.T(Format.FmtMoney(cost), 12, affordable ? Ui.Ink : Ui.ToneColor(Tone.bad), true, false), Ui.Btn("Buy", () => BuyUpgrade(runner.Net.Active.state, def), affordable, affordable, Blockers.CashBlocker(cash, cost, def.name) ?? $"Buy for {Format.FmtMoney(cost)}"));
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
            var box = Ui.CardBox(Tone.info);
            box.Add(Ui.T(s.building == null ? "Distribution centre (original building)" : current.name, 13, Ui.Ink, true));
            box.Add(Ui.T($"{fx.docks} {(fx.inDocks > 0 ? "loading docks" : "docks")}{(fx.inDocks > 0 ? $" · {fx.inDocks} inbound door{(fx.inDocks == 1 ? "" : "s")}" : "")} · {fx.rackFaces} rack lines · takes {Warehouse.SizeNames(current.trucks)}", 12, Ui.Muted));
            var steps = Ui.Row(4, false);
            steps.style.marginTop = 6;
            foreach (var z in Warehouse.SIZES)
            {
                var step = Ui.Row(6);
                step.style.flexGrow = 1;
                step.style.flexBasis = 0;
                step.style.minWidth = 0;
                Ui.Pad(step, 5, 7);
                Ui.Round(step, 6);
                step.style.backgroundColor = z.size == size ? new Color(0.36f, 0.61f, 0.94f, 0.2f) : z.size < size ? new Color(0.2f, 0.76f, 0.5f, 0.14f) : Ui.Card;
                var done = z.size <= size;
                VisualElement icon = done ? Ui.T("✓", 12, Ui.ToneColor(Tone.good), true, false) : LockIcon(Ui.Faint);
                var text = new VisualElement();
                text.Add(Ui.T(z.name, 11, done ? Ui.Ink : Ui.Muted, true));
                text.Add(Ui.T(Warehouse.SizeNames(new[] { z.trucks[z.trucks.Length - 1] }), 10, Ui.Faint));
                Ui.Kids(step, icon, Ui.Grow(text));
                Ui.Kids(steps, step);
            }
            box.Add(steps);
            if (next != null)
            {
                string blocker = Warehouse.GrowBlocker(s, s.progress.level, s.reputation);
                var nh = Ui.T($"↑ Grow into a {next.name.ToLowerInvariant()}", 13, Ui.Ink, true);
                nh.style.marginTop = 8;
                box.Add(nh);
                box.Add(Ui.T(next.blurb, 12, Ui.Muted));
                double rep = System.Math.Floor(s.reputation);
                void Req(bool met, string text)
                {
                    var r = Ui.Row(5);
                    r.style.marginTop = 3;
                    var col = met ? Ui.ToneColor(Tone.good) : Ui.ToneColor(Tone.warn);
                    Ui.Kids(r, met ? (VisualElement)Ui.T("✓", 12, col, true, false) : LockIcon(col), Ui.T(text, 12, col, false, false));
                    box.Add(r);
                }
                Req(s.progress.level >= next.requiresLevel, $"Network level {next.requiresLevel}");
                Req(rep >= next.requiresReputation, $"{Js.S(next.requiresReputation)} reputation (you have {Js.S(rep)})");
                bool hub = fx.inDocks > 0;
                string adds = $"+{(hub ? next.hub.addsDocks : next.adds.docks)} dock, {(hub ? $"+{next.hub.addsInDocks} inbound door, " : "")}+{next.adds.rackFaces} rack line{(next.adds.rackFaces == 1 ? "" : "s")}, {Warehouse.SizeNames(new[] { next.trucks[next.trucks.Length - 1] })} too";
                var bottom = Ui.Row();
                bottom.style.marginTop = 5;
                bool ready = blocker == null;
                bool affordable = cash >= next.cost;
                string nextName = next.name;
                Ui.Kids(bottom, Ui.Grow(Ui.T(adds, 11, Ui.ToneColor(Tone.info))), Ui.T(Format.FmtMoney(next.cost), 12, affordable ? Ui.Ink : Ui.ToneColor(Tone.bad), true, false),
                    Ui.Btn("Grow", () => Order(() => Warned(cmd.ExpandWarehouse()), $"Now a {nextName.ToLowerInvariant()}"), ready && affordable, ready && affordable, blocker ?? Blockers.CashBlocker(cash, next.cost, $"Growing into a {nextName.ToLowerInvariant()}") ?? $"Grow for {Format.FmtMoney(next.cost)}"));
                box.Add(bottom);
            }
            else box.Add(Ui.T($"✓ {(s.building == null ? "Built before warehouse sizes: it takes every truck." : "The largest size: artics, large and major contracts.")}", 11, Ui.ToneColor(Tone.good)));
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
            VisualElement BandRow(VisualElement hour, VisualElement inb, VisualElement outb, VisualElement wait)
            {
                var r = Ui.Row(6);
                Ui.Pad(r, 3, 6);
                Ui.Round(r, 4);
                hour.style.width = 96;
                inb.style.width = 44;
                outb.style.width = 44;
                Ui.Kids(r, hour, inb, outb, Ui.Grow(wait));
                lb.Add(r);
                return r;
            }
            var inHead = Ui.T("In", 11, Ui.Muted, true, false);
            inHead.tooltip = "Deliveries an hour";
            var outHead = Ui.T("Out", 11, Ui.Muted, true, false);
            outHead.tooltip = "Orders an hour";
            BandRow(Ui.T("Hour", 11, Ui.Muted, true, false), inHead, outHead, Ui.T("Door wait", 11, Ui.Muted, true, false)).style.marginTop = 6;
            foreach (var b in v.bands)
            {
                var hour = Ui.Row(5);
                Ui.Kids(hour, Ui.T(b.hour, 11, b.rush ? Ui.Ink : Ui.Muted, b.rush, false), b.rush ? Badge("rush", Tone.warn) : null);
                var risk = b.risk == QueueRisk.high ? Tone.bad : b.risk == QueueRisk.medium ? Tone.warn : Tone.good;
                var row = BandRow(hour, Ui.T(Js.Fixed(b.inbound, 1), 11, Ui.Ink, false, false), Ui.T(Js.Fixed(b.outbound, 1), 11, Ui.Ink, false, false), Ui.T(ReplaceOnce(b.wait, "likely waits ", ""), 11, Ui.ToneColor(risk), false, false));
                if (b.rush) row.style.backgroundColor = new Color(0.94f, 0.71f, 0.16f, 0.08f);
            }
            foreach (var r in v.risks)
            {
                var l = Ui.T("• " + r, 10, Ui.Faint);
                l.style.marginTop = 4;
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
            var box = Ui.CardBox(Tone.info);
            c.Add(box);
            void Apply(bool withFees)
            {
                if (SecondClick()) return;
                // the plan as it stands this moment (the game may have moved on since the panel drew it); every move is checked again
                var p = DoorTimeline.PlanSpread(runner.Net.Active.state, withFees);
                Ping(cmd.ApplyArrivalPlan(p.moves, withFees));
            }
            if (spread == null && paid == null)
            {
                box.Add(Ui.T("Nothing to spread: no booked arrival can be moved to save a likely wait without making a truck reach its door later.", 12, Ui.Ink));
                return;
            }
            if (spread != null)
            {
                box.Add(Ui.T($"{Bold("Spread arrivals:")} could save {spread.saves}; uses {spread.free} of your {freeLeft} free change{(freeLeft == 1 ? "" : "s")}. No truck should reach its door later for it. Most waits are short, so a long one the schedule expects comes true only now and then (about one in three in test games): it moves a truck only for a wait well beyond the move.", 12, Ui.Ink));
                PlanMoves(box, spread.moves);
                ActionButton(Actions(box), "Spread arrivals", () => Apply(false), true);
            }
            if (paid != null && paid.charged > 0)
            {
                var l = Ui.T($"{(spread != null ? "With carrier fees as well: " : Bold("No free changes left. With carrier fees: "))}could save {paid.saves}, for ${Js.S(paid.fees)} (not refunded if you undo a move).", 12, Ui.Ink);
                l.style.marginTop = spread != null ? 8 : 0;
                box.Add(l);
                PlanMoves(box, paid.moves);
                ActionButton(Actions(box), $"Spread with fees · ${Js.S(paid.fees)}", () => Apply(true));
            }
        }

        /// <summary>Each move of a plan: its arrival now and after, the deadline it keeps, and the time it leaves (tight ones flagged).</summary>
        static void PlanMoves(VisualElement box, List<SpreadMove> moves)
        {
            foreach (var m in moves)
            {
                var l = Ui.T($"• {Bold(m.id)} {m.from} → {m.to} · deadline {m.due} (unchanged) · {Js.S(m.spare)} min to spare after its door time{(m.tight ? ": tight, a slow door could still make it late" : "")}", 11, m.tight ? Ui.ToneColor(Tone.warn) : Ui.Muted);
                l.style.marginTop = 3;
                box.Add(l);
            }
        }

        void Slot(VisualElement parent, ScheduleSlot sl, DoorCountsView doors)
        {
            var box = Ui.CardBox(sl.now ? Tone.info : (Tone?)null);
            var head = Ui.Row(8);
            Label Count(string arrow, int n, int d, string tip)
            {
                bool full = d > 0 && n >= d;
                var l = Ui.T($"{arrow} {n}/{d}", 11, full ? Ui.ToneColor(Tone.warn) : Ui.Muted, full, false);
                l.tooltip = tip;
                return l;
            }
            Ui.Kids(head, Ui.Grow(Ui.T(sl.now ? $"Now · {sl.at}" : sl.at, 12, Ui.Ink, true, false)),
                Count("↓", sl.inbound, doors.inbound, "Booked deliveries in this quarter-hour against the doors that take them"),
                Count("↑", sl.outbound, doors.outbound, "Booked orders in this quarter-hour against the doors that take them"));
            box.Add(head);
            if (sl.trucks.Count == 0) box.Add(Ui.T("Free", 11, Ui.Faint));
            foreach (var t in sl.trucks) TruckLine(box, t);
            parent.Add(box);
        }

        void TruckLine(VisualElement box, ScheduleTruck t)
        {
            var cmd = runner.Commands;
            string id = t.id;
            var wrap = new VisualElement();
            wrap.style.marginTop = 6;
            wrap.style.paddingTop = 6;
            wrap.style.borderTopWidth = 1;
            wrap.style.borderTopColor = Ui.Line;
            var top = Ui.Row(6);
            var dir = Ui.T(t.direction == TruckDirection.inbound ? "↓" : "↑", 12, Ui.Muted, true, false);
            dir.tooltip = t.direction == TruckDirection.inbound ? "Delivery" : "Order";
            var who = Ui.T($"{t.who} · {Js.S(t.pallets)} pal", 11, Ui.Muted, false, false);
            who.style.overflow = Overflow.Hidden;
            who.style.textOverflow = TextOverflow.Ellipsis;
            who.tooltip = t.who;
            var link = Link(t.id, () => Select(new EntityRef(EntityKind.truck, id)), null, 12);
            link.style.alignSelf = Align.Center;
            Ui.Kids(top, dir, link, Ui.Grow(who), Ui.Chip(t.wait, t.waitTone));
            wrap.Add(top);
            string stage = STAGE_LABEL[t.stage];
            wrap.Add(Ui.T($"{(t.eta == "here" ? stage : $"{stage} for {t.eta}")}{(!string.IsNullOrEmpty(t.moved) ? $" (moved {t.moved} from {t.firstEta})" : "")} · done by {t.due}", 11, Ui.Muted));
            if (t.moves.Count > 0 || t.canUndo)
            {
                var a = Actions(wrap);
                foreach (var m in t.moves)
                {
                    double minutes = m.minutes;
                    ActionButton(a, m.label, () =>
                    {
                        if (SecondClick()) return;
                        Ping(cmd.RebookArrival(id, minutes));
                    }, false, m.ok, m.tip);
                }
                if (t.canUndo)
                    ActionButton(a, "Undo", () =>
                    {
                        if (SecondClick()) return;
                        Ping(cmd.UndoRebooking(id));
                    }, false, true, $"Back to its first slot, {t.firstEta}");
            }
            if (!string.IsNullOrEmpty(t.@fixed)) wrap.Add(Ui.T(t.@fixed, 11, Ui.Faint));
            if (!string.IsNullOrEmpty(t.note)) wrap.Add(Ui.T(t.note, 11, Ui.Faint));
            box.Add(wrap);
        }
    }
}
