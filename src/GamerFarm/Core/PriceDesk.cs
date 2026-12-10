namespace GamerFarm.Core;

/// <summary>
/// 2.1.8: changing a market listing's price by hand - the one set of steps and checks behind both 'market price' (the
/// console command, Commands.Market.cs) and the dashboard's Market page (Web/WebHostMarket.cs): the account's listings read,
/// what a new price would be, the change itself, and dropping one that waits. Nothing is decided twice - the command and
/// the page say the same things, refuse the same things and send Steam the same request.
/// </summary>
public static class PriceDesk {
	/// <summary>How a listing stands for a change of price, looked at in this order.</summary>
	public enum Standing {
		/// <summary>Up on the market: its price may change.</summary>
		Up,

		/// <summary>Not up yet - the listing itself still waits on its confirmation.</summary>
		Unconfirmed,

		/// <summary>Not up yet - Steam holds it off the market for a while.</summary>
		Held,

		/// <summary>A new price for it already waits on a confirmation - it can be dropped, never topped with another.</summary>
		Pending,

		/// <summary>Steam's cooldown: its price can't change again before <see cref="Seller.Listing.CanChangePriceAt"/>.</summary>
		Cooldown,

		/// <summary>Listed in money that isn't the account's wallet currency - never repriced here.</summary>
		OtherCurrency
	}

	/// <summary>An account's listings, read for a change of price. <paramref name="Currency"/>: the wallet's.</summary>
	public sealed record Opened(int Currency, List<Seller.Listing> Listings);

	/// <summary>
	/// What a new price would be, worked out and allowed - nothing changed yet. <paramref name="From"/> and
	/// <paramref name="Buyer"/>: what a buyer pays now and after; <paramref name="Receive"/>: what the seller gets after.
	/// <paramref name="ConfirmsHere"/>: the account's authenticator is in gamer.farm, so a lower price is confirmed by itself.
	/// <paramref name="UnderMinSale"/>: the account's "Only sell if you get at least" when the new price is under it, else 0.
	/// </summary>
	public sealed record Plan(Seller.Listing Listing, string Card, int From, int Buyer, int Receive, bool Lower, bool ConfirmsHere, int UnderMinSale);

	/// <summary>What a change came to: whether Steam took it, how it stands, and the line that says so (the account's name first).</summary>
	public sealed record Done(bool Taken, Seller.PriceChange Outcome, string Text);

	/// <summary>
	/// The account's wallet currency and its listings, as Steam has them now - or why not, in words (the account's name
	/// first): not logged in, its wallet currency not known yet, or Steam not saying what's listed.
	/// </summary>
	public static async Task<(Opened? Opened, string? Refusal)> OpenAsync(Bot bot, CancellationToken ct) {
		if (!bot.IsOnline || !bot.Web.Ready) {
			return (null, $"{bot.Name}: not logged in");
		}

		if (bot.WalletCurrency == SteamKit2.ECurrencyCode.Invalid) {
			return (null, new Said("{0}: Steam hasn't said this account's wallet currency yet - try again in a minute", bot.Name).ToString());
		}

		if (await Seller.ListingsAsync(bot, ct).ConfigureAwait(false) is not { } listings) {
			return (null, new Said("{0}: Steam wouldn't say what's listed - try again in a while", bot.Name).ToString());
		}

		return (new Opened((int) bot.WalletCurrency, listings), null);
	}

	/// <summary>What a buyer pays for a listing: as Steam says it, else worked out from what the seller gets.</summary>
	public static int BuyerOf(Seller.Listing l) => l.BuyerCents > 0 ? l.BuyerCents : l.YouGetCents + Seller.FeesFor(l.YouGetCents);

	/// <summary>How the listing stands for a change of price now. <paramref name="currency"/>: the account's wallet currency.</summary>
	public static Standing StandingOf(Seller.Listing listing, int currency, DateTime now) =>
		listing.AwaitingConfirmation ? Standing.Unconfirmed
		: listing.OnHold ? Standing.Held
		: Seller.PriceChangeBlocked(listing, now) is { } blocked ? (blocked.Outcome == Seller.PriceChange.Pending ? Standing.Pending : Standing.Cooldown)
		: Seller.ListingCurrency(listing, currency) == null ? Standing.OtherCurrency
		: Standing.Up;

	/// <summary>
	/// A new price for one listing, checked the whole way and nothing sent: the account's market hold, the listing up on the
	/// market, no new price waiting and Steam's cooldown over, its money the wallet's, the price not under Steam's least and
	/// not the one it has. <paramref name="wantedBuyerCents"/> is what a buyer pays, as everywhere in gamer.farm. The plan,
	/// or why not in words (the account's name first).
	/// </summary>
	public static (Plan? Plan, string? Refusal) PlanFor(Bot bot, Seller.Listing listing, int currency, int wantedBuyerCents, DateTime now) {
		string card = Seller.CardName(listing.Hash);

		if (MarketHold.Blocked(bot) is { } held) {
			return (null, $"{bot.Name}: {held}");
		}

		switch (StandingOf(listing, currency, now)) {
			case Standing.Unconfirmed or Standing.Held:
				return (null, new Said("{0}: {1} isn't up on the market yet - only a listing that's up can change its price", bot.Name, card).ToString());
			case Standing.Pending or Standing.Cooldown:
				return (null, new Said("{0}: {1} - {2}", bot.Name, card, Seller.NotChangedWhy(Seller.PriceChangeBlocked(listing, now)!)).ToString());
			case Standing.OtherCurrency:
				return (null, new Said("{0}: {1} isn't listed in this account's wallet currency - change it on Steam's market page", bot.Name, card).ToString());
		}

		int receive = Seller.ReceiveFor(wantedBuyerCents);

		if (receive < 1) {
			return (null, new Said("{0}: too low - the least a buyer can pay is {1}", bot.Name, Spare.Money(3, currency)).ToString());
		}

		int buyer = receive + Seller.FeesFor(receive), from = BuyerOf(listing);

		if (receive == listing.YouGetCents) {
			return (null, new Said("{0}: {1} is at {2} already · you get {3}", bot.Name, card, Spare.Money(from, currency), Spare.Money(receive, currency)).ToString());
		}

		int minSale = SpareRules.From(bot.Cfg).MinSaleCents;

		return (new Plan(listing, card, from, buyer, receive, receive < listing.YouGetCents, bot.CanConfirmTrades, receive < minSale ? minSale : 0), null);
	}

	/// <summary>
	/// The change itself, for a plan just made: Steam asked for the new price, a lower one confirmed on the account's own
	/// authenticator when it's here, the record of ours kept, and the result said in the log - where it can't be missed when
	/// it waits for the Steam app.
	/// </summary>
	public static async Task<Done> ChangeAsync(Bot bot, Plan plan, int currency, CancellationToken ct) {
		Seller.PriceChangeAnswer answer = await Seller.ChangePriceAsync(bot, plan.Listing, plan.Receive, ct).ConfigureAwait(false);

		if (!answer.Taken) {
			return new Done(false, answer.Outcome, answer.Outcome == Seller.PriceChange.NotThere
				? new Said("{0}: price not changed - Steam's market doesn't take price changes right now; take it down and list it again on Steam's market page", bot.Name).ToString()
				: new Said("{0}: price not changed - {1}", bot.Name, Seller.NotChangedWhy(answer)).ToString());
		}

		Seller.PriceChange how = answer.Outcome;

		if ((how == Seller.PriceChange.NeedsPhone) && bot.CanConfirmTrades && ((await Seller.ConfirmPriceChangesAsync(bot, [plan.Listing.Id], ct).ConfigureAwait(false)).Count > 0)) {
			how = Seller.PriceChange.Changed;
		}

		OurListings.PriceChanged(bot.Name, plan.Listing, plan.Receive, plan.Buyer, DateTime.UtcNow, how != Seller.PriceChange.Changed);
		Said done = Seller.ChangedSaid(plan.Card, plan.From, plan.Buyer, plan.Receive, currency, how);
		Log.Info(done, bot.Name);

		if (how == Seller.PriceChange.NeedsPhone) {
			Log.Attention(new Said("{0} new market price(s) to confirm in the Steam app", 1), bot.Name);
		}

		return new Done(true, how, $"{bot.Name}: {done}");
	}

	/// <summary>
	/// Drop the new price waiting on a listing: true when Steam dropped it (said in the log), false when none waits or Steam
	/// said no, null when its answer wasn't clear - each with its line (the account's name first).
	/// </summary>
	public static async Task<(bool? Dropped, string Text)> UndoAsync(Bot bot, Seller.Listing listing, int currency, CancellationToken ct) {
		string card = Seller.CardName(listing.Hash);

		if (!listing.PendingPriceChange) {
			return (false, new Said("{0}: no new price is waiting on {1}", bot.Name, card).ToString());
		}

		bool? dropped = await Seller.DiscardPriceChangeAsync(bot, listing, ct).ConfigureAwait(false);
		Said said = dropped switch {
			true => new Said("dropped the new price waiting on {0} - it stays at {1}", card, Spare.Money(BuyerOf(listing), currency)),
			false => new Said("Steam wouldn't drop the new price waiting on {0} - cancel it in the Steam app", card),
			null => new Said("Steam's answer wasn't clear - nothing more done; check the listing on Steam")
		};

		if (dropped == true) {
			Log.Info(said, bot.Name);
		}

		return (dropped, $"{bot.Name}: {said}");
	}
}
