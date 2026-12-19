using System.Globalization;
using System.Text;
using GamerFarm.Core;

namespace GamerFarm;

/// <summary>2.1.4: 'market raw' - one of the rebuilt market's own answers saved, masked, for checking by hand. 2.1.8: 'market price'.</summary>
public static partial class Commands {
	/// <summary>What 'market' answers anywhere it isn't allowed - and the dashboard's Market page, for the same reason.</summary>
	internal const string MarketOnlyHere = "'market' only works at this PC - in the gamer.farm window or its console, or the dashboard opened on this PC (or signed in with its password)";

	/// <summary>
	/// 'market raw &lt;account&gt; listings|history|orders|billing': one read-only GET of that query, the answer masked into a
	/// file in the logs folder (<see cref="MarketRaw"/>); the reply is the file and its size, never the answer. Only at this
	/// PC or from the dashboard signed in with its password - not Steam chat, Telegram, Discord, an add-on or farm.gamer.mom.
	/// 2.1.8: 'market price ...' (<see cref="MarketPriceAsync"/>) changes money, so add-ons can't use it either.
	/// </summary>
	private static async Task<string> MarketCommandAsync(BotManager mgr, string[] rest, bool mayRead, bool mayChange) {
		const string Usage = "market raw <account> listings|history|orders|billing|fees|order:<id> | market price <account> [listing] [new price] [confirm|undo]";

		if (!mayRead || ((rest.Length > 0) && rest[0].Equals("price", StringComparison.OrdinalIgnoreCase) && !mayChange)) {
			return MarketOnlyHere;
		}

		if ((rest.Length >= 2) && rest[0].Equals("price", StringComparison.OrdinalIgnoreCase)) {
			return await MarketPriceAsync(mgr, rest[1..], CancellationToken.None).ConfigureAwait(false);
		}

		if ((rest.Length != 3) || !rest[0].Equals("raw", StringComparison.OrdinalIgnoreCase)) {
			return Usage;
		}

		if (mgr.Get(rest[1]) is not { } bot) {
			return $"no account called '{rest[1]}'";
		}

		if (!MarketRaw.Knows(rest[2])) {
			return Usage;
		}

		if (!bot.IsOnline || !bot.Web.Ready) {
			return $"{bot.Name}: not logged in";
		}

		(string? path, long size, string? why) = await MarketRaw.SaveAsync(bot, rest[2], CancellationToken.None).ConfigureAwait(false);

		return path == null ? why ?? Usage : $"{path} ({size} bytes)";
	}

	/// <summary>
	/// 2.1.8, 'market price &lt;account&gt; [listing] [new price] [confirm|undo]': change a listing's price where it stands.
	/// <list type="bullet">
	/// <item>'market price new' - the account's listings, each with its number, price and whether its price can change now.</item>
	/// <item>'market price new Scout' (or its number) - that listing.</item>
	/// <item>'market price new Scout 0.04' - what it would be: what a buyer pays, what you get, and how it's confirmed. Nothing changes.</item>
	/// <item>'market price new Scout 0.04 confirm' - changes it; a lower price confirmed on the authenticator when it's here, else in the Steam app.</item>
	/// <item>'market price new Scout undo' - drops a new price still waiting on a confirmation.</item>
	/// </list>
	/// The price is what a buyer pays, as everywhere else in gamer.farm; what you get is worked out with Steam's fees.
	/// </summary>
	internal static async Task<string> MarketPriceAsync(BotManager mgr, string[] words, CancellationToken ct) {
		if (mgr.Get(words[0]) is not { } bot) {
			return NoSuchAccount(mgr, words[0]);
		}

		// The steps and checks are PriceDesk's - the dashboard's Market page goes through the very same ones.
		(PriceDesk.Opened? opened, string? closed) = await PriceDesk.OpenAsync(bot, ct).ConfigureAwait(false);

		if (opened == null) {
			return closed!;
		}

		int currency = opened.Currency;
		List<Seller.Listing> listings = opened.Listings;

		List<string> rest = [.. words[1..]];
		bool confirm = (rest.Count > 0) && rest[^1].Equals("confirm", StringComparison.OrdinalIgnoreCase);
		bool undo = !confirm && (rest.Count > 0) && rest[^1].Equals("undo", StringComparison.OrdinalIgnoreCase);

		if (confirm || undo) {
			rest.RemoveAt(rest.Count - 1);
		}

		if (rest.Count == 0) {
			return confirm || undo ? "market price <account> <listing> <new price> confirm" : ListingsList(bot, listings, currency);
		}

		// The last word is the new price - unless the whole of it names a listing ("Starry Background 1").
		int? newBuyer = null;
		string named = string.Join(' ', rest);

		if (!undo && (rest.Count > 1) && (PriceCents(rest[^1]) is int typed) && (FindListings(listings, named).Count == 0)) {
			newBuyer = typed;
			named = string.Join(' ', rest[..^1]);
		}

		List<Seller.Listing> found = FindListings(listings, named);

		if (found.Count == 0) {
			return new Said("{0}: no listing of '{1}' - 'market price {0}' lists them", bot.Name, named).ToString();
		}

		if (found.Count > 1) {
			StringBuilder many = new();
			many.AppendLine(new Said("{0}: {1} listings of '{2}' - name one by its number:", bot.Name, found.Count, named).ToString());

			foreach (Seller.Listing l in found) {
				many.AppendLine(ListingLine(l, currency, DateTime.UtcNow));
			}

			return many.ToString().TrimEnd();
		}

		Seller.Listing listing = found[0];

		if (undo) {
			return (await PriceDesk.UndoAsync(bot, listing, currency, ct).ConfigureAwait(false)).Text;
		}

		if (newBuyer is not int wanted) {
			return ListingLine(listing, currency, DateTime.UtcNow) + Environment.NewLine
				+ "  " + new Said("'market price {0} {1} <new price>' shows what a new price would be - the price a buyer pays", bot.Name, listing.Id).ToString();
		}

		(PriceDesk.Plan? plan, string? refused) = PriceDesk.PlanFor(bot, listing, currency, wanted, DateTime.UtcNow);

		if (plan == null) {
			return refused!;
		}

		if (!confirm) {
			StringBuilder sb = new();
			sb.AppendLine(new Said("{0}: {1} ({2}) from {3} to {4} · you get {5} (now {6})", bot.Name, plan.Card, GameNames.Of(listing.Game), Spare.Money(plan.From, currency),
				Spare.Money(plan.Buyer, currency), Spare.Money(plan.Receive, currency), Spare.Money(listing.YouGetCents, currency)).ToString());

			if (plan.Lower) {
				sb.AppendLine("  " + (plan.ConfirmsHere ? new Said("a lower price needs a confirmation - its authenticator here confirms it") : new Said("a lower price needs a confirmation - in the Steam app on your phone")).ToString());
			}

			if (plan.UnderMinSale > 0) {
				sb.AppendLine("  " + new Said("under your \"Only sell if you get at least\" ({0})", Spare.Money(plan.UnderMinSale, currency)).ToString());
			}

			sb.Append("  " + new Said("'market price {0} {1} {2} confirm' changes it", bot.Name, listing.Id, Spare.Money(plan.Buyer)).ToString());

			return sb.ToString();
		}

		return (await PriceDesk.ChangeAsync(bot, plan, currency, ct).ConfigureAwait(false)).Text;
	}

	/// <summary>A price as typed - "0.04", "0,04", ".04" - in cents; null when it isn't one, or isn't above nothing.</summary>
	internal static int? PriceCents(string text) {
		string t = text.Trim().Replace(',', '.');

		return (t.Length > 0) && (t.Any(char.IsDigit)) && decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal money)
			&& (money > 0) && (money < 1_000_000) && (decimal.Round(money * 100) == money * 100) ? (int) (money * 100) : null;
	}

	/// <summary>The listings a name points at: by listing number; else the item's name (or market name) as it is; else names holding it.</summary>
	internal static List<Seller.Listing> FindListings(IReadOnlyList<Seller.Listing> listings, string named) {
		string n = named.Trim();

		if (n.Length == 0) {
			return [];
		}

		if (ulong.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) && (listings.FirstOrDefault(l => l.Id == id) is { } byId)) {
			return [byId];
		}

		List<Seller.Listing> exact = [.. listings.Where(l => Seller.CardName(l.Hash).Equals(n, StringComparison.OrdinalIgnoreCase) || l.Hash.Equals(n, StringComparison.OrdinalIgnoreCase))];

		return exact.Count > 0 ? exact : [.. listings.Where(l => Seller.CardName(l.Hash).Contains(n, StringComparison.OrdinalIgnoreCase))];
	}

	/// <summary>"  8966930136410206764  Scout (Team Fortress 2)  0.09 CAD · you get 0.07 CAD  · price can change again at 14:20".</summary>
	private static string ListingLine(Seller.Listing l, int currency, DateTime now) {
		Said? state = l.AwaitingConfirmation ? new Said("waiting to be confirmed as a new listing")
			: l.OnHold ? new Said("held off the market by Steam for now")
			: Seller.PriceChangeBlocked(l, now) is { } blocked ? Seller.NotChangedWhy(blocked)
			: null;

		return $"  {l.Id}  {Seller.CardName(l.Hash)} ({GameNames.Of(l.Game)})  " + new Said("{0} · you get {1}", Spare.Money(PriceDesk.BuyerOf(l), currency), Spare.Money(l.YouGetCents, currency))
			+ (state is { } s ? $"  · {s}" : "");
	}

	/// <summary>'market price &lt;account&gt;': every listing, by name, with its number.</summary>
	private static string ListingsList(Bot bot, IReadOnlyList<Seller.Listing> listings, int currency) {
		if (listings.Count == 0) {
			return new Said("{0}: nothing listed on the market", bot.Name).ToString();
		}

		DateTime now = DateTime.UtcNow;
		StringBuilder sb = new();
		sb.AppendLine(new Said("{0}: {1} market listing(s) - what a buyer pays, and what you get:", bot.Name, listings.Count).ToString());

		foreach (Seller.Listing l in listings.OrderBy(static l => Seller.CardName(l.Hash), StringComparer.OrdinalIgnoreCase).Take(100)) {
			sb.AppendLine(ListingLine(l, currency, now));
		}

		sb.Append("  " + new Said("'market price {0} <listing> <new price>' shows what a new price would be; add 'confirm' to change it", bot.Name).ToString());

		return sb.ToString();
	}
}
