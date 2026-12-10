using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.UiModel
{
    /// <summary>One spot work offer's card on the Contracts tab.</summary>
    public sealed class SpotOfferCard
    {
        public string id;
        public SpotKind kind;
        /// <summary>"Through load", and who it is for.</summary>
        public string kindName;
        public string customer;
        /// <summary>What it is, in a sentence or two, and what it pays ("$1,240", and "$520 in · $720 out" for an outside load).</summary>
        public string summary;
        public string pay;
        public string split;
        /// <summary>"closes in 45 min", amber when under a quarter of an hour.</summary>
        public string closes;
        public bool closing;
        /// <summary>Some of the work is at night (it pays the more for it).</summary>
        public bool night;
        /// <summary>Why it could not be taken now (the Take button is off); null when it could.</summary>
        public string refusal;
    }

    /// <summary>One spot job taken, running or finished, on the Contracts tab.</summary>
    public sealed class SpotJobRow
    {
        public string id;
        public string title;
        /// <summary>Where it stands ("in at 14:20, out at 16:05") or how it went.</summary>
        public string text;
        /// <summary>"$1,240", or what it earned once done.</summary>
        public string pay;
        /// <summary>"Running", "Done", "Missed", in its tone.</summary>
        public string chip;
        public Tone tone;
        /// <summary>The shipment to open from the row (its going load, else its arriving one).</summary>
        public string shipmentId;
    }

    /// <summary>The Contracts tab's Spot work section (Systems/SpotWork). Pure: state in, data out.</summary>
    public sealed class SpotView
    {
        public bool available;
        public bool on;
        /// <summary>The section heading's aside ("on · 2 offers"), the line beside the switch, and the hint under the section.</summary>
        public string aside;
        public string text;
        public string hint;
        public List<SpotOfferCard> offers = new List<SpotOfferCard>();
        public List<SpotJobRow> jobs = new List<SpotJobRow>();
    }

    /// <summary>One product's line in the Stock tab's Overflow store.</summary>
    public sealed class OverflowRow
    {
        public string sku;
        public string name;
        /// <summary>"12 free in the racks · 8 in the store · 4 on the way".</summary>
        public string text;
        public Tone tone;
        /// <summary>The sends it offers (pallets each), and why each could not go now (null when it could).</summary>
        public List<int> sends = new List<int>();
        public List<string> sendRefusals = new List<string>();
        /// <summary>The call-back it offers (every pallet there), and why it could not come back now (null when it could).</summary>
        public int recall;
        public string recallRefusal;
    }

    /// <summary>The Stock tab's Overflow store (Systems/OverflowStore). Pure: state in, data out.</summary>
    public sealed class OverflowView
    {
        /// <summary>Any product here that could go to the store, or pallets there already.</summary>
        public bool show;
        public string aside;
        public bool auto;
        /// <summary>How full the racks for general goods are (0..1), and the line saying so.</summary>
        public double full;
        public string fullText;
        public Tone fullTone;
        public string hint;
        public List<OverflowRow> rows = new List<OverflowRow>();
    }

    /// <summary>What a spot job's or an overflow trip's shipment panel says it is.</summary>
    public sealed class Gameplay8Label
    {
        public string label;
        public string text;
    }

    /// <summary>Round 8's views (Config/Gameplay8): spot work, the overflow store, and what their shipments are.</summary>
    public static class Gameplay8Views
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        static string KindName(SpotKind k) =>
            k == SpotKind.urgent ? "Urgent order" : k == SpotKind.addOn ? "More on an order" : k == SpotKind.through ? "Through load" : "Storage";

        public static SpotView Spot(GameState s)
        {
            var v = new SpotView { available = SpotWork.Available(s), on = SpotWork.On(s) };
            var b = s.spot;
            var L = Layout.Site.GetLayout(s);
            if (b != null)
                foreach (var o in b.offers)
                {
                    double left = Format.GameMinutes(o.closesAt - s.time);
                    v.offers.Add(new SpotOfferCard
                    {
                        id = o.id,
                        kind = o.kind,
                        kindName = KindName(o.kind),
                        customer = o.customer,
                        summary = SpotWork.Summary(o),
                        pay = Format.FmtMoney(o.pay),
                        split = o.payIn > 0 ? $"{Format.FmtMoney(o.payIn)} in · {Format.FmtMoney(o.payOut)} out{(o.kind == SpotKind.storage ? $" (with {Format.Plural(o.days, "day")}'s rent)" : "")}" : null,
                        closes = $"closes in {Format.FmtDuration(Math.Max(1, JsMath.Round(left)))}",
                        closing = left < 15,
                        night = o.night,
                        refusal = SpotWork.Refusal(s, L, o),
                    });
                }
            if (b != null)
                for (int i = b.jobs.Count - 1; i >= 0; i--)
                {
                    var j = b.jobs[i];
                    var row = new SpotJobRow
                    {
                        id = j.id,
                        title = $"{KindName(j.kind)} · {j.customer}",
                        shipmentId = j.outId ?? j.inId,
                    };
                    string goods = $"{Format.Plural(j.pallets, "pallet")} of {Products.Product(j.sku).name}";
                    if (j.doneAt != null)
                    {
                        row.pay = Format.FmtMoney(j.earned ?? 0);
                        row.chip = j.missed == true ? "Missed" : "Done";
                        row.tone = j.missed == true ? Tone.warn : Tone.good;
                        row.text = j.missed == true ? $"{goods}: late or short, {Format.FmtMoney(j.earned ?? 0)} of {Format.FmtMoney(j.pay)}" : $"{goods}, on time and in full";
                    }
                    else
                    {
                        row.pay = Format.FmtMoney(j.pay);
                        row.chip = "Running";
                        row.tone = Tone.info;
                        row.text = j.kind == SpotKind.urgent ? $"{goods}, truck due {Format.ClockString(j.outAt)}" :
                            j.kind == SpotKind.addOn ? $"{goods} on {j.outId}, leaves by {Format.ClockString(j.outAt)}" :
                            j.kind == SpotKind.through ? $"{goods}: in {Format.ClockString(j.inAt)}, out {Format.ClockString(j.outAt)}" :
                            $"{goods}: kept until day {Format.DayOf(j.outAt)}, {Format.ClockString(j.outAt)}";
                    }
                    v.jobs.Add(row);
                }
            int running = b?.jobs.Count(j => j.doneAt == null) ?? 0;
            v.aside = v.on ? (v.offers.Count > 0 ? $"{Format.Plural(v.offers.Count, "offer")}" : "on") : running > 0 ? $"off · {running} running" : "off";
            v.text = v.on ? "Take spot work: one-off jobs are offered here every so often" : "Take spot work: one-off jobs at short notice, paid over the contract rates";
            if (!v.available) v.hint = "The site has no racks to take spot work into.";
            else if (!v.on) v.hint = $"Clients and outside firms ring round for urgent orders, more pallets on an order, loads to take in and send on, and stock to keep for a day or two. Switched on, a job is offered every hour or two; take the ones your doors and racks have room for. Night work pays {Js.S(JsMath.Round((SPOT.nightPay - 1) * 100))}% more. A job done late or short costs as any late work does.";
            else
            {
                string today = b.takenToday > 0 ? $"Today: {Format.Plural(b.takenToday, "job")} taken{(b.earnedToday != 0 ? $", {Format.FmtMoney(b.earnedToday)} earned" : "")}. " : "";
                string all = b.done > 0 ? $"So far {Format.Plural(b.done, "job")} done ({b.missed} late or short), {Format.FmtMoney(b.earned)}." : "";
                string wait = v.offers.Count == 0 ? "No offers open: the next may come in the next hour or two. " : "";
                v.hint = $"{wait}{today}{all}".Trim();
            }
            return v;
        }

        /// <summary>The spot work offers open at a site (the Contracts tab's count).</summary>
        public static int SpotOffers(GameState s) => s.spot?.on == true ? s.spot.offers.Count : 0;

        /// <summary>The share of the general goods rack positions taken (a pallet in it or one on its way to it).</summary>
        public static double RacksFull(GameState s, SiteLayout L)
        {
            int all = 0, taken = 0;
            foreach (var id in L.rackSlotIds)
            {
                var def = L.slots[id];
                if (def.zone != SlotZone.general) continue;
                all++;
                if (!Helpers.SlotFree(s, id)) taken++;
            }
            return all > 0 ? (double)taken / all : 0;
        }

        public static OverflowView Store(GameState s)
        {
            var v = new OverflowView { auto = s.overflow?.auto == true };
            var L = Layout.Site.GetLayout(s);
            var shortOf = OverflowStore.ShortOf(s);
            var skus = new List<string>();
            foreach (var sku in s.activeSkus) if (OverflowStore.Storable(sku)) skus.Add(sku);
            if (s.overflow != null) foreach (var sku in s.overflow.held.Keys) if (!skus.Contains(sku)) skus.Add(sku);
            int most = OverflowStore.TripMax(s);
            foreach (var sku in skus)
            {
                int free = OverflowStore.FreeInRacks(s, L, sku);
                int held = OverflowStore.Held(s, sku);
                int onWay = OverflowStore.OnTheWay(s, sku);
                int back = OverflowStore.ComingBack(s, sku);
                int need = shortOf.TryGetValue(sku, out var n) ? n : 0;
                int keep = s.activeSkus.Contains(sku) ? OverflowStore.Keep(s, sku) : 0;
                var parts = new List<string> { $"{Js.S(free)} free in the racks" };
                if (keep > 0) parts.Add($"{Js.S(keep)} kept for the orders");
                if (held > 0) parts.Add($"{Js.S(held)} in the store");
                if (onWay > 0) parts.Add($"{Js.S(onWay)} on the way there");
                if (back > 0) parts.Add($"{Js.S(back)} coming back");
                if (need > 0) parts.Add($"orders short of {Js.S(need)}");
                // a call-back is a truckload at most, and what the racks have room for (audit 2.10)
                int load = Math.Min(held, most);
                int fits = Math.Min(load, OverflowStore.RoomFor(s, L, sku));
                int recall = fits > 0 ? fits : load;
                var row = new OverflowRow
                {
                    sku = sku,
                    name = Products.Product(sku).name,
                    text = string.Join(" · ", parts),
                    tone = need > 0 && held > 0 ? Tone.warn : held > 0 || onWay > 0 ? Tone.info : Tone.neutral,
                    recall = recall,
                    recallRefusal = held > 0 ? OverflowStore.RecallRefusal(s, L, sku, recall) : "Nothing in the store.",
                };
                foreach (int size in OVERFLOW.sizes)
                {
                    int k = Math.Min(Math.Min(size, free), most);
                    if (k <= 0 || row.sends.Contains(k)) continue;
                    row.sends.Add(k);
                    row.sendRefusals.Add(OverflowStore.SendRefusal(s, L, sku, k));
                }
                if (row.sends.Count == 0)
                {
                    int k = Math.Min(OVERFLOW.sizes[0], most);
                    row.sends.Add(k);
                    row.sendRefusals.Add(free == 0 ? "None free in the racks." : OverflowStore.SendRefusal(s, L, sku, k));
                }
                v.rows.Add(row);
            }
            v.show = v.rows.Count > 0;
            v.full = RacksFull(s, L);
            int pct = (int)JsMath.Round(v.full * 100);
            v.fullTone = v.full >= 0.9 ? Tone.bad : v.full >= 0.8 ? Tone.warn : Tone.good;
            v.fullText = $"General racks {pct}% full";
            int there = OverflowStore.HeldTotal(s);
            v.aside = there > 0 ? $"{Js.S(there)} of {Js.S(OVERFLOW.capacity)} pallets there" : "empty";
            double today = s.overflow != null && s.overflow.day == s.day ? s.overflow.feesToday : 0;
            v.hint = $"{OVERFLOW.store}, {Js.S(OVERFLOW.transitMinutes)} min up the road, keeps up to {Js.S(OVERFLOW.capacity)} pallets for the site. A trip either way {Format.FmtMoney(OVERFLOW.tripFee)} and {Format.FmtMoney(OVERFLOW.perPallet)} a pallet; rent {Format.FmtMoney(OVERFLOW.perPalletNight)} a pallet a night. A call-back takes about {Format.FmtDuration(OVERFLOW.recallMinutes)} to arrive. Send only what the orders will not want for a while: each product keeps {Js.S(Config.Contracts.COVER_HOURS)} hours of its clients' orders (and its reorder level) in the racks, and a trip either way is a truckload at most ({Format.Plural(most, "pallet")})." +
                (today > 0 ? $" Today: {Format.FmtMoney(today)}." : "") + (s.overflow?.fees > 0 ? $" In all: {Format.FmtMoney(s.overflow.fees)}." : "");
            return v;
        }

        /// <summary>What a spot job's or an overflow trip's shipment is, for its panel; null for any other shipment.</summary>
        public static Gameplay8Label Label(GameState s, Shipment sh)
        {
            if (sh == null) return null;
            if (sh.overflow == OverflowTrip.send) return new Gameplay8Label { label = "Overflow store", text = $"to {OVERFLOW.store}, no deadline" };
            if (sh.overflow == OverflowTrip.recall) return new Gameplay8Label { label = "Overflow store", text = $"back from {OVERFLOW.store}, no pay" };
            if (sh.spot == null) return null;
            var j = s.spot?.jobs.FindFirst(x => x.id == sh.spot);
            string kind = j != null ? KindName(j.kind).ToLowerInvariant() : "spot work";
            return new Gameplay8Label { label = "Spot work", text = j != null ? $"{kind} for {j.customer}, {Format.FmtMoney(j.pay)} in all" : kind };
        }

        /// <summary>A shipment panel's heading for an overflow trip (it is a collection of sorts, but no client's); null for any other.</summary>
        public static string Heading(Shipment sh) =>
            sh?.overflow == OverflowTrip.send ? "To the overflow store" : sh?.overflow == OverflowTrip.recall ? "Back from the overflow store" : null;
    }
}
