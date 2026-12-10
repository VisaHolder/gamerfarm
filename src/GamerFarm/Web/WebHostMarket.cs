using System.Collections.Concurrent;
using System.Globalization;
using GamerFarm.Core;

namespace GamerFarm.Web;

/// <summary>
/// 2.1.8: the dashboard's Market page - an account's own market listings, and a listing's price changed where it stands.
/// Everything it does is <see cref="PriceDesk"/>'s, the same steps and checks as the 'market price' command: the page only
/// gets them as fields instead of lines. Like the command, only at this PC.
/// </summary>
public sealed partial class WebHost {
	/// <summary>
	/// Whether this request may read an account's listings and change their prices: the dashboard opened on this PC itself,
	/// as 'market price' is only typed at this PC - never a phone, the internet or farm.gamer.mom.
	/// </summary>
	internal static bool MayChangePrices(HttpContext ctx) => AtThisPc(ctx) && !IsFarm(ctx);

	private void MapMarket(WebApplication app) {
		// The account's listings: what a buyer pays, what you get, and whether each one's price can change now.
		app.MapGet("/api/market/listings", async (HttpContext ctx, string? account) => {
			if (!Authorised(ctx)) {
				return Unauthorised();
			}

			if (!MayChangePrices(ctx)) {
				return Results.Json(MarketPage.NotHere);
			}

			MarketPage.Listings answer = await MarketPage.ListingsAsync(_mgr, account, ctx.RequestAborted).ConfigureAwait(false);
			ResolveNamesLater([.. answer.Rows.Select(static r => r.GameId).Distinct().Where(static id => !GameNames.IsKnown(id))]);

			return Results.Json(answer);
		});

		// A new price: what it would be (Confirm false - nothing changes), or the change itself.
		app.MapPost("/api/market/price", async (HttpContext ctx) => {
			if (!Authorised(ctx)) {
				return Unauthorised();
			}

			MarketPage.PriceRequest? body = await ReadJsonAsync<MarketPage.PriceRequest>(ctx).ConfigureAwait(false);

			if (!MayChangePrices(ctx)) {
				return Results.Json(new MarketPage.Price(false, Commands.MarketOnlyHere) { Error = "thispc" });
			}

			// Not tied to the page's request once it's a change: a tab closed mid-way mustn't leave it half done.
			return Results.Json(await MarketPage.PriceAsync(_mgr, body, body?.Confirm == true ? CancellationToken.None : ctx.RequestAborted).ConfigureAwait(false));
		});

		// Drop a new price still waiting on its confirmation.
		app.MapPost("/api/market/price/undo", async (HttpContext ctx) => {
			if (!Authorised(ctx)) {
				return Unauthorised();
			}

			MarketPage.PriceRequest? body = await ReadJsonAsync<MarketPage.PriceRequest>(ctx).ConfigureAwait(false);

			if (!MayChangePrices(ctx)) {
				return Results.Json(new MarketPage.Price(false, Commands.MarketOnlyHere) { Error = "thispc" });
			}

			return Results.Json(await MarketPage.UndoAsync(_mgr, body, CancellationToken.None).ConfigureAwait(false));
		});
	}
}

/// <summary>
/// 2.1.8: what the Market page asks and is told, apart from the web server so the checks can ask it straight. Every answer
/// comes from <see cref="PriceDesk"/>; the words in <c>Message</c> are the command's own, without the account's name in front.
/// </summary>
internal static class MarketPage {
	/// <summary>The most listings sent to the page at once - by name, the first of them.</summary>
	internal const int MostRows = 500;

	/// <summary>How long a read of an account's listings serves the page again: its previews while a price is typed, and a
	/// Refresh pressed over and over - each read is a real request to Steam, counted against the hourly market cap.</summary>
	internal static readonly TimeSpan PreviewFor = TimeSpan.FromMinutes(3), SameReadFor = TimeSpan.FromSeconds(20);

	/// <param name="State">up, unconfirmed, held, pending, cooldown or currency - see <see cref="PriceDesk.Standing"/>.</param>
	/// <param name="CanChangeAt">The end of Steam's cooldown (UTC, ISO), and <paramref name="CanChangeAtText"/> as the command says it ("19:23").</param>
	/// <param name="Ours">gamer.farm listed it itself.</param>
	/// <param name="PendingTo">The new price waiting on a confirmation, when gamer.farm asked for it and knows it.</param>
	internal sealed record Row(string Id, string Name, string Game, uint GameId, string Buyer, string YouGet, int BuyerCents, int YouGetCents, string State,
		bool CanChange, bool CanUndo, DateTime? CanChangeAt, string? CanChangeAtText, bool Ours, string? PendingTo);

	/// <param name="Error">thispc, account, offline (anything Steam or the account isn't ready for) - null when <paramref name="Ok"/>.</param>
	/// <param name="ConfirmsHere">The account's authenticator is in gamer.farm: a lower price is confirmed by itself.</param>
	/// <param name="Hold">Why no price can change on this account now (Steam's market hold), or null.</param>
	/// <param name="Total">How many listings the account has; <paramref name="Rows"/> holds at most <see cref="MostRows"/> of them.</param>
	internal sealed record Listings(bool Ok, string? Error, string? Message, string Account, string Currency, bool ConfirmsHere, string? Hold, int Total, IReadOnlyList<Row> Rows);

	/// <summary>
	/// The answer to a new price, a preview or the change, and to an undo. A preview: <see cref="Preview"/> true and the
	/// figures. A change: <see cref="Changed"/> and how it stands in <see cref="Outcome"/> (Changed, NeedsPhone, NeedsEmail).
	/// </summary>
	internal sealed record Price(bool Ok, string? Message) {
		public string? Error { get; init; }
		public bool Preview { get; init; }
		public bool Changed { get; init; }
		public string? Outcome { get; init; }
		public string? Name { get; init; }
		public string? From { get; init; }
		public string? To { get; init; }
		public string? YouGet { get; init; }
		public string? YouGetNow { get; init; }
		public bool Lower { get; init; }

		/// <summary>none (a higher price), here (the authenticator in gamer.farm confirms it) or phone (the Steam app).</summary>
		public string? Confirmation { get; init; }

		/// <summary>The account's "Only sell if you get at least", when the new price is under it.</summary>
		public string? UnderMinSale { get; init; }
	}

	internal sealed class PriceRequest {
		public string? Account { get; set; }

		/// <summary>Steam's id for the listing - as text: it's past what a script's number holds.</summary>
		public string? Listing { get; set; }

		/// <summary>The new price as typed - what a buyer pays ("0.04", "0,04").</summary>
		public string? Price { get; set; }

		/// <summary>False: only what it would be. True: change it.</summary>
		public bool Confirm { get; set; }
	}

	internal static readonly Listings NotHere = new(false, "thispc", Commands.MarketOnlyHere, "", "", false, null, 0, []);

	private static readonly ConcurrentDictionary<string, (DateTime At, PriceDesk.Opened Opened)> Read = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>For the checks, and after every change: the next look asks Steam again.</summary>
	internal static void Forget(string? account = null) {
		if (account == null) {
			Read.Clear();
		} else {
			Read.TryRemove(account, out _);
		}
	}

	/// <summary>The account's listings - read from Steam, or the read of a moment ago when it's younger than <paramref name="maxAge"/>.</summary>
	private static async Task<(PriceDesk.Opened? Opened, string? Refusal)> OpenAsync(Bot bot, TimeSpan maxAge, CancellationToken ct) {
		if ((maxAge > TimeSpan.Zero) && Read.TryGetValue(bot.Name, out (DateTime At, PriceDesk.Opened Opened) kept) && (DateTime.UtcNow - kept.At < maxAge) && bot.IsOnline && bot.Web.Ready) {
			return (kept.Opened, null);
		}

		(PriceDesk.Opened? opened, string? refusal) = await PriceDesk.OpenAsync(bot, ct).ConfigureAwait(false);

		if (opened != null) {
			Read[bot.Name] = (DateTime.UtcNow, opened);
		} else {
			Read.TryRemove(bot.Name, out _);
		}

		return (opened, refusal);
	}

	/// <summary>
	/// A line of the command's without the account's name in front - the page already shows whose it is. However the
	/// language writes it: "new: ", French's "new : ", Chinese's "new：".
	/// </summary>
	internal static string Bare(string text, string account) {
		if ((account.Length == 0) || !text.StartsWith(account, StringComparison.Ordinal)) {
			return text;
		}

		string after = text[account.Length..].TrimStart(' ', '\u00a0', '\u202f');

		return (after.Length > 1) && (after[0] is ':' or '\uff1a') ? after[1..].TrimStart() : text;
	}

	private static string StateWord(PriceDesk.Standing s) => s switch {
		PriceDesk.Standing.Unconfirmed => "unconfirmed",
		PriceDesk.Standing.Held => "held",
		PriceDesk.Standing.Pending => "pending",
		PriceDesk.Standing.Cooldown => "cooldown",
		PriceDesk.Standing.OtherCurrency => "currency",
		_ => "up"
	};

	/// <summary>The account's listings for the page, as Steam has them now - asked again and again (Refresh), still not twice within seconds.</summary>
	internal static async Task<Listings> ListingsAsync(BotManager mgr, string? account, CancellationToken ct) {
		if (mgr.Get(account ?? "") is not { } bot) {
			return new Listings(false, "account", Loc.T("No such account."), account ?? "", "", false, null, 0, []);
		}

		(PriceDesk.Opened? opened, string? refusal) = await OpenAsync(bot, SameReadFor, ct).ConfigureAwait(false);

		if (opened == null) {
			return new Listings(false, "offline", Bare(refusal!, bot.Name), bot.Name, "", bot.CanConfirmTrades, null, 0, []);
		}

		DateTime now = DateTime.UtcNow;
		int currency = opened.Currency;
		string? hold = MarketHold.Blocked(bot) is { } held ? held.ToString() : null;
		List<OurListings.Entry> records = OurListings.Load(bot.Name);
		Dictionary<ulong, OurListings.Entry> ours = [];

		foreach ((Seller.Listing listing, OurListings.Entry entry) in OurListings.OursWithRecords(opened.Listings, records)) {
			ours[listing.Id] = entry;
		}

		List<Row> rows = [.. opened.Listings
			.OrderBy(static l => Seller.CardName(l.Hash), StringComparer.OrdinalIgnoreCase).ThenBy(static l => PriceDesk.BuyerOf(l)).ThenBy(static l => l.Id)
			.Take(MostRows)
			.Select(l => {
				PriceDesk.Standing standing = PriceDesk.StandingOf(l, currency, now);
				DateTime? until = standing == PriceDesk.Standing.Cooldown ? l.CanChangePriceAt : null;
				ours.TryGetValue(l.Id, out OurListings.Entry? mine);

				return new Row(l.Id.ToString(CultureInfo.InvariantCulture), Seller.CardName(l.Hash), GameNames.Of(l.Game), l.Game,
					Spare.Money(PriceDesk.BuyerOf(l), currency), Spare.Money(l.YouGetCents, currency), PriceDesk.BuyerOf(l), l.YouGetCents, StateWord(standing),
					CanChange: (standing == PriceDesk.Standing.Up) && (hold == null), CanUndo: l.PendingPriceChange,
					until, until is DateTime at ? Fmt.Clock(at) : null, mine != null,
					l.PendingPriceChange && mine is { PendingBuyerCents: > 0 } ? Spare.Money(mine.PendingBuyerCents, currency) : null);
			})];

		return new Listings(true, null, null, bot.Name, MarketQuotes.Code(currency) ?? "", bot.CanConfirmTrades, hold, opened.Listings.Count, rows);
	}

	/// <summary>The account and the listing a request names - or the answer that says what's wrong with it.</summary>
	private static async Task<(Bot? Bot, PriceDesk.Opened? Opened, Seller.Listing? Listing, Price? No)> FindAsync(BotManager mgr, PriceRequest? body, TimeSpan maxAge, CancellationToken ct) {
		if (mgr.Get(body?.Account ?? "") is not { } bot) {
			return (null, null, null, new Price(false, Loc.T("No such account.")) { Error = "account" });
		}

		(PriceDesk.Opened? opened, string? refusal) = await OpenAsync(bot, maxAge, ct).ConfigureAwait(false);

		if (opened == null) {
			return (bot, null, null, new Price(false, Bare(refusal!, bot.Name)) { Error = "offline" });
		}

		if (!ulong.TryParse(body?.Listing, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) || (opened.Listings.FirstOrDefault(l => l.Id == id) is not { } listing)) {
			Forget(bot.Name);

			return (bot, opened, null, new Price(false, new Said("that listing isn't on the market any more - refresh the list").ToString()) { Error = "gone" });
		}

		return (bot, opened, listing, null);
	}

	/// <summary>
	/// A new price for one listing. Without <see cref="PriceRequest.Confirm"/>: what it would be, from the listings as last
	/// read - nothing asked of Steam while a price is typed. With it: the listings read again, every check made again, then the
	/// change - exactly 'market price &lt;account&gt; &lt;listing&gt; &lt;price&gt; confirm'.
	/// </summary>
	internal static async Task<Price> PriceAsync(BotManager mgr, PriceRequest? body, CancellationToken ct) {
		bool confirm = body?.Confirm == true;
		(Bot? bot, PriceDesk.Opened? opened, Seller.Listing? listing, Price? no) = await FindAsync(mgr, body, confirm ? TimeSpan.Zero : PreviewFor, ct).ConfigureAwait(false);

		if (no != null) {
			return no;
		}

		if (Commands.PriceCents(body!.Price ?? "") is not int wanted) {
			return new Price(false, new Said("that isn't a price - type it like {0}", "0.25").ToString()) { Error = "price" };
		}

		int currency = opened!.Currency;
		(PriceDesk.Plan? plan, string? refused) = PriceDesk.PlanFor(bot!, listing!, currency, wanted, DateTime.UtcNow);

		if (plan == null) {
			return new Price(false, Bare(refused!, bot!.Name)) { Error = "refused" };
		}

		Price figures = new(true, null) {
			Preview = !confirm,
			Name = plan.Card,
			From = Spare.Money(plan.From, currency),
			To = Spare.Money(plan.Buyer, currency),
			YouGet = Spare.Money(plan.Receive, currency),
			YouGetNow = Spare.Money(listing!.YouGetCents, currency),
			Lower = plan.Lower,
			Confirmation = !plan.Lower ? "none" : plan.ConfirmsHere ? "here" : "phone",
			UnderMinSale = plan.UnderMinSale > 0 ? Spare.Money(plan.UnderMinSale, currency) : null
		};

		if (!confirm) {
			return figures;
		}

		PriceDesk.Done done = await PriceDesk.ChangeAsync(bot!, plan, currency, ct).ConfigureAwait(false);
		Forget(bot!.Name);
		Commands.LogExchange("dashboard Market page", $"market price {bot.Name} {listing.Id} {Spare.Money(plan.Buyer)} confirm", done.Text);

		return figures with { Ok = done.Taken, Message = Bare(done.Text, bot.Name), Changed = done.Taken, Outcome = done.Outcome.ToString(), Error = done.Taken ? null : "steam" };
	}

	/// <summary>Drop the new price waiting on a listing - exactly 'market price &lt;account&gt; &lt;listing&gt; undo'.</summary>
	internal static async Task<Price> UndoAsync(BotManager mgr, PriceRequest? body, CancellationToken ct) {
		(Bot? bot, PriceDesk.Opened? opened, Seller.Listing? listing, Price? no) = await FindAsync(mgr, body, TimeSpan.Zero, ct).ConfigureAwait(false);

		if (no != null) {
			return no;
		}

		(bool? dropped, string text) = await PriceDesk.UndoAsync(bot!, listing!, opened!.Currency, ct).ConfigureAwait(false);
		Forget(bot!.Name);
		Commands.LogExchange("dashboard Market page", $"market price {bot.Name} {listing!.Id} undo", text);

		return new Price(dropped == true, Bare(text, bot.Name)) { Name = Seller.CardName(listing.Hash), Error = dropped == true ? null : "steam" };
	}
}
