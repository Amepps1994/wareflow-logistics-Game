using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Commands
{
    /// <summary>Round 8's player commands (Config/Gameplay8): spot work and the overflow store.</summary>
    public sealed partial class GameCommands
    {
        /// <summary>Take spot work at this site, or stop (Systems/SpotWork).</summary>
        public CommandResult SetSpotWork(bool on)
        {
            string why = SpotWork.Set(S(), on);
            if (why != null) return Fail(why);
            return Ok(on
                ? "Spot work on: one-off jobs will be offered on the Contracts tab every so often."
                : "Spot work off: no more offers. The jobs taken carry on.");
        }

        /// <summary>Take an open spot work offer (Systems/SpotWork).</summary>
        public CommandResult AcceptSpot(string offerId)
        {
            var s = S();
            var o = s.spot?.offers.Find(x => x.id == offerId);
            string title = o != null ? SpotWork.Title(o) : null;
            double pay = o?.pay ?? 0;
            string why = SpotWork.Accept(Ctx(), offerId);
            if (why != null) return Fail(why);
            return Ok($"Taken: {title}, {Format.FmtMoney(pay)}.");
        }

        /// <summary>Turn down an open spot work offer (Systems/SpotWork).</summary>
        public CommandResult DeclineSpot(string offerId)
        {
            string why = SpotWork.Decline(S(), offerId);
            if (why != null) return Fail(why);
            return Ok("Turned down.");
        }

        /// <summary>Send free pallets of a product to the overflow store (Systems/OverflowStore).</summary>
        public CommandResult SendToOverflow(string sku, int pallets)
        {
            string why = OverflowStore.Send(Ctx(), sku, pallets);
            if (why != null) return Fail(why);
            return Ok($"{Format.Plural(pallets, "pallet")} of {Data.Products.Product(sku).name} go to {Config.OVERFLOW.store} ({Format.FmtMoney(OverflowStore.TripFee(pallets))}).");
        }

        /// <summary>Call pallets of a product back from the overflow store (Systems/OverflowStore).</summary>
        public CommandResult RecallFromOverflow(string sku, int pallets)
        {
            string why = OverflowStore.Recall(Ctx(), sku, pallets);
            if (why != null) return Fail(why);
            return Ok($"{Format.Plural(pallets, "pallet")} of {Data.Products.Product(sku).name} come back in about {Format.FmtDuration(Config.OVERFLOW.recallMinutes)} ({Format.FmtMoney(OverflowStore.TripFee(pallets))}).");
        }

        /// <summary>Have products an order is short of come back from the overflow store by themselves, or not (Systems/OverflowStore).</summary>
        public CommandResult SetOverflowAuto(bool on)
        {
            string why = OverflowStore.SetAuto(S(), on);
            if (why != null) return Fail(why);
            return Ok(on
                ? "A product an order is short of now comes back from the overflow store by itself."
                : "Pallets come back from the overflow store only when you call them.");
        }
    }
}
