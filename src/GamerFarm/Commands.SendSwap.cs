using System.Globalization;
using System.Text.Json;
using GamerFarm.Core;

namespace GamerFarm;

/// <summary>
/// 2.0.8 (from PR #10): 'sendswap' - a one for one card swap offered to somebody outside gamer.farm, by SteamID64 and
/// trade token. It's there for add-ons (a Trading Card Matcher add-on swapping duplicates with public bots) so they
/// don't have to reach into gamer.farm's insides to send an offer.
/// </summary>
/// <remarks>
/// What keeps it safe, in the order it's checked:
/// <list type="number">
/// <item>2.1.3 (PR #12): an add-on whose file can send trade offers (Plugins/TradeScan.cs) sends none until the owner said yes
/// to that very file - asked before it's switched on, or on the Plugins page for one installed before.</item>
/// <item>Never on a human-mode account, unless it's an add-on the owner said yes to. Typed by hand: never.</item>
/// <item>Off unless the account's own "Let add-ons send card swaps to other people" is on.</item>
/// <item>Only this account's own tradable normal trading cards go - no foils, nothing else - and only spare copies:
/// never its last copy and never one a badge it's working on still needs, by the same rule 'sell' uses.</item>
/// <item>The offer goes out unconfirmed. It's confirmed with the authenticator only when the offer Steam made - read back
/// with Steam's own descriptions of both sides - is exactly what was asked, every item a normal trading card, one for one
/// in every game, and no set of this account loses progress (the check gamer.mom card swaps make before confirming).
/// Anything short of that is left for the owner to confirm in the Steam app, and the log says why.</item>
/// </list>
/// A scam-watch hold and a market hold stop it like any other offer; gamer.mom and Steam chat can't run it.
/// </remarks>
public static partial class Commands {
	/// <summary>Assets on a side, at most.</summary>
	internal const int SwapMaxPerSide = 25;

	/// <summary>One Steam asset on one side of a requested trade offer: a trading card, so app 753 and context 6.</summary>
	internal readonly record struct SwapAsset(uint App, string Context, ulong AssetId);

	/// <summary>Read a 'sendswap' request. Null means it parsed: normal trading cards only, the same number on both sides, at most 25 a side.</summary>
	internal static string? ParseSwapAssets(string json, out List<SwapAsset> give, out List<SwapAsset> want) {
		give = [];
		want = [];

		try {
			using JsonDocument doc = JsonDocument.Parse(json);

			if (doc.RootElement.ValueKind != JsonValueKind.Object) {
				return "the request must be a JSON object";
			}

			foreach ((string name, List<SwapAsset> into) in new[] { ("give", give), ("want", want) }) {
				if (!doc.RootElement.TryGetProperty(name, out JsonElement list)) {
					continue;
				}

				if (list.ValueKind != JsonValueKind.Array) {
					return $"'{name}' must be a list";
				}

				foreach (JsonElement item in list.EnumerateArray()) {
					string context = item.ValueKind == JsonValueKind.Object ? Words(item, "context") : "";

					if ((item.ValueKind != JsonValueKind.Object) || !Num(item, "app", out ulong app) || (app == 0) || (app > uint.MaxValue)
						|| !Num(item, "id", out ulong asset) || (asset == 0) || (context.Length == 0)) {
						return $"'{name}' has an asset without an app, context and id";
					}

					// Trading cards only, on both sides: Steam's own items (753), community context (6), and never a foil.
					if ((app != 753) || (context != "6")) {
						return $"'{name}' has an asset that isn't a Steam trading card (app 753, context 6)";
					}

					if (item.TryGetProperty("foil", out JsonElement isFoil) && (isFoil.ValueKind == JsonValueKind.True)) {
						return "foil cards aren't swapped - normal trading cards only";
					}

					into.Add(new SwapAsset((uint) app, context, asset));
				}
			}
		} catch (JsonException) {
			return "that isn't valid JSON";
		}

		if (give.Count == 0) {
			return "there are no cards to give";
		}

		if ((give.Count > SwapMaxPerSide) || (want.Count > SwapMaxPerSide)) {
			return $"at most {SwapMaxPerSide} assets on a side";
		}

		if (give.Count != want.Count) {
			return "a swap needs the same number of cards on both sides";
		}

		if ((give.Select(static a => a.AssetId).Distinct().Count() != give.Count) || (want.Select(static a => a.AssetId).Distinct().Count() != want.Count)) {
			return "the same asset can't be on a side twice";
		}

		return null;
	}

	private static string Words(JsonElement node, string name) =>
		node.TryGetProperty(name, out JsonElement v) && (v.ValueKind is JsonValueKind.String or JsonValueKind.Number)
			? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.GetRawText()) : "";

	private static bool Num(JsonElement node, string name, out ulong value) {
		value = 0;

		return node.TryGetProperty(name, out JsonElement v) && (v.ValueKind switch {
			JsonValueKind.Number => v.TryGetUInt64(out value),
			JsonValueKind.String => ulong.TryParse(v.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out value),
			_ => false
		});
	}

	/// <summary>
	/// Why this account may not send swaps for add-ons at all - an add-on that can send trades but wasn't said yes to, human mode
	/// without that yes, or the switch off - or null when it may. All before the request or the account's sign-in is looked at.
	/// </summary>
	/// <param name="addon">The add-on asking (<see cref="Plugins.PluginHost.TrustOf"/>); null when it was typed.</param>
	internal static string? SendSwapRefused(string account, Config.BotConfig cfg, Plugins.PluginHost.Trust? addon = null) =>
		addon is { CanTrade: true, Confirmed: false } unconfirmed
			? $"add-on {unconfirmed.Name} sends no trade offers until you say yes to it - on the dashboard's Plugins page, or 'plugins confirm {unconfirmed.Name}' at this PC"
			: cfg.LegitMode && addon is not { Confirmed: true }
			? $"{account} is in human mode - card swaps go out from a human-mode account only for an add-on you said yes to on the Plugins page"
			: !cfg.AddonSendSwaps
				? $"{account}: add-ons may not send card swaps from this account - turn on \"Let add-ons send card swaps to other people\" in its settings (Trades, Show advanced) first"
				: null;

	/// <summary>
	/// The cards asked to be given that aren't spare, by name - empty when every one is. The rule is 'sell''s
	/// (<see cref="Seller.KeepCopies"/>): no copy of a game whose badge is done is needed, a whole set keeps as many copies of
	/// each card as levels still to craft (as does a set buying cards will finish), a partial set keeps one of each. On top,
	/// as card swaps keep them: never the last copy, "Keep this many of each item", the "never touch" lists and the games it
	/// bought cards of for a badge.
	/// </summary>
	/// <param name="cards">The account's normal trading cards (<see cref="CardExchange.ReadCards"/>), the inventory read whole.</param>
	/// <param name="giving">The asset ids asked for, all among <paramref name="cards"/>.</param>
	/// <param name="leaving">Copies already on an offer or promised to a card swap: not counted as held.</param>
	/// <param name="levels">Each game's badge level.</param>
	/// <param name="wholeSet">Whether the account holds every card of a game's set; null when that isn't known - then the set
	/// counts as whole, which keeps the most.</param>
	/// <param name="buying">Buying cards is on: a set it's missing cards of will be finished, so it keeps as a whole one does.</param>
	internal static List<string> NotSpare(IReadOnlyList<CardExchange.OwnCard> cards, IReadOnlyCollection<ulong> giving, IReadOnlySet<ulong> leaving,
		IReadOnlyDictionary<uint, int> levels, Func<uint, bool?> wholeSet, bool buying, CardExchange.Rules rules) {
		Dictionary<SwapRules.Card, int> held = CardExchange.Held(cards, leaving);
		Dictionary<ulong, CardExchange.OwnCard> byAsset = cards.GroupBy(static c => c.AssetId).ToDictionary(static g => g.Key, static g => g.First());
		List<string> not = [];

		foreach (IGrouping<SwapRules.Card, CardExchange.OwnCard> copies in giving.Select(id => byAsset[id]).GroupBy(static c => new SwapRules.Card(c.Game, c.ClassId))) {
			CardExchange.OwnCard card = copies.First();
			int levelsLeft = Seller.MaxBadgeLevel - levels.GetValueOrDefault(card.Game);
			int keep = Math.Max(Math.Max(1, rules.Keep), Seller.KeepCopies(levelsLeft, wholeSet(card.Game) ?? true, buying));

			if (rules.Keeps(card.Game, card.Name, card.Hash) || (held.GetValueOrDefault(copies.Key) - copies.Count() < keep)) {
				not.Add(card.Name.Length > 0 ? card.Name : card.Hash);
			}
		}

		return [.. not.Distinct()];
	}

	/// <summary>
	/// Whether a sent swap may be confirmed with the authenticator: the offer Steam made is exactly the one asked for, every
	/// item on it a normal trading card Steam described (<see cref="CardExchange.Normal"/>), one for one in every game - each
	/// card given matched by one coming in from the same game (<see cref="SwapRules.OneForOne"/>) - and no set of this
	/// account loses progress (<see cref="SwapRules.NeutralOrBetter"/>). The same checks a gamer.mom card swap passes before
	/// it's confirmed. Anything else is left for the owner.
	/// </summary>
	/// <param name="held">This account's cards before the swap, less what's on its other offers.</param>
	internal static (bool Fair, Said Why) SwapFairToConfirm(TradeOffers.Offer offer, IReadOnlyCollection<ulong> gave, IReadOnlyCollection<ulong> wanted,
		IReadOnlyDictionary<SwapRules.Card, int> held) {
		if (offer.Giving.Concat(offer.Receiving).Any(static i => !i.Described)) {
			return (false, new Said("Steam didn't say what every item is"));
		}

		if (!offer.Giving.Select(static i => i.AssetId).Order().SequenceEqual(gave.Order())
			|| !offer.Receiving.Select(static i => i.AssetId).Order().SequenceEqual(wanted.Order())) {
			return (false, new Said("it isn't the offer that was asked for"));
		}

		if ((offer.Giving.Count == 0) || !offer.Giving.All(CardExchange.Normal) || !offer.Receiving.All(CardExchange.Normal)) {
			return (false, new Said("not every item on it is a normal trading card"));
		}

		List<SwapRules.Card> giving = [.. offer.Giving.Select(static i => new SwapRules.Card(i.Game, i.ClassId))];
		List<SwapRules.Card> receiving = [.. offer.Receiving.Select(static i => new SwapRules.Card(i.Game, i.ClassId))];

		if (!SwapRules.OneForOne(giving, receiving)) {
			return (false, new Said("not one for one within each game"));
		}

		if (!SwapRules.NeutralOrBetter(held, giving, receiving)) {
			return (false, new Said("it would set back a set"));
		}

		return (true, default);
	}

	/// <summary>A trade offer to someone outside gamer.farm, with only this account's own spare normal trading cards on our side.</summary>
	/// <summary>The INFO line for a swap an add-on sent from a human-mode account (account, partner, cards) - null for any other.</summary>
	internal static Said? HumanModeSent(bool legit, Plugins.PluginHost.Trust? addon, string account, string partner, int cards) =>
		legit && (addon is { } a)
			? new Said("add-on {0} sent a trade offer from {1}, which is in human mode · to {2} · {3} card(s) each way", a.Name, account, partner, cards)
			: null;

	/// <summary>When each human-mode account may send its next add-on card swap.</summary>
	private static readonly Dictionary<string, DateTime> NextSwapAt = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// Why a human-mode account doesn't send a card swap now: outside its own day, you on it, or its last one too recent
	/// (5 to 30 minutes apart, random). Null when it may - always on a robot. <paramref name="hold"/>: it's about to send,
	/// so the wait before the next one starts now.
	/// </summary>
	private static string? SwapNotNow(Bot bot, bool hold = false) {
		if (!bot.Cfg.LegitMode) {
			return null;
		}

		if (NotUpNow(bot) is { } notNow) {
			return $"{bot.Name}: not now - {notNow}";
		}

		lock (NextSwapAt) {
			DateTime now = DateTime.UtcNow;

			if (NextSwapAt.TryGetValue(bot.Name, out DateTime next) && (now < next)) {
				return $"{bot.Name}: not now - human mode leaves a while between card swaps; the next can go from about {Fmt.Clock(next)}";
			}

			if (hold) {
				NextSwapAt[bot.Name] = now + Rng.HumanMinutes(5, 30);
			}
		}

		return null;
	}

	/// <param name="addon">The add-on that asked, or null when it was typed (Commands.RunLoggedAsync).</param>
	private static async Task<string> SendSwapAsync(BotManager mgr, string[] args, string line, string? addon = null) {
		const string usage = "sendswap <account> <steamID64> <token> {\"give\":[{\"app\":753,\"context\":\"6\",\"id\":\"123\"}],\"want\":[...]}";

		if (args.Length < 4) {
			return usage;
		}

		if (mgr.Get(args[0]) is not { } bot) {
			return NoSuchAccount(mgr, args[0]);
		}

		// Before anything else, so the answer is the same whatever was asked.
		Plugins.PluginHost.Trust? trust = addon == null ? null : Plugins.PluginHost.TrustOf(addon);

		if (SendSwapRefused(bot.Name, bot.Cfg, trust) is { } refused) {
			return refused;
		}

		if (!ulong.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out ulong partner) || (partner <= uint.MaxValue)) {
			return "the partner must be a full SteamID64, not an account id";
		}

		if (!CardExchange.TokenOk(args[2])) {
			return "that isn't a Steam trade token (6-16 letters, digits, - or _)";
		}

		if (ParseSwapAssets(Tail(line, 4), out List<SwapAsset> give, out List<SwapAsset> want) is { } problem) {
			return problem;
		}

		if (SteamNames.IsOwn(partner) || (partner == bot.SteamId)) {
			return "that's one of your own accounts - use 'send <account> to <account>' instead";
		}

		if (!bot.IsOnline || !bot.Web.Ready) {
			return $"{bot.Name} isn't logged in";
		}

		if (Modules.ScamWatch.HeldBack(bot) is { } held) {
			return $"{bot.Name}: {held}";
		}

		// A human-mode account swaps only in its own day, not while you're on it, and not swap after swap.
		if (SwapNotNow(bot) is { } notNow) {
			return notNow;
		}

		CancellationToken ct = CancellationToken.None;
		DateTime now = DateTime.UtcNow;

		// Read whole, or not at all: with a page missing its copies are miscounted, and a copy a badge needs looks spare.
		if (await Inventory.ReadAsync(bot, 753, "6", ct).ConfigureAwait(false) is not { Complete: true } inventory) {
			return $"{bot.Name}: couldn't read all of its cards - nothing sent";
		}

		if (await TradeOffers.PromisedAsync(bot, ct).ConfigureAwait(false) is not { } promised) {
			return $"{bot.Name}: Steam wouldn't say which items are in a waiting trade - nothing sent";
		}

		HashSet<ulong> leaving = CardExchange.NotForSale(bot, promised, now);
		List<CardExchange.OwnCard> cards = CardExchange.ReadCards(inventory);
		Dictionary<ulong, CardExchange.OwnCard> ours = cards.GroupBy(static c => c.AssetId).ToDictionary(static g => g.Key, static g => g.First());
		HashSet<uint> ignored = [.. bot.Cfg.InventoryIgnoreGames.Select(static a => (uint) a)];

		foreach (SwapAsset asset in give) {
			string id = asset.AssetId.ToString(CultureInfo.InvariantCulture);

			if (!ours.TryGetValue(asset.AssetId, out CardExchange.OwnCard? card) || !card.Tradable || (card.Amount != 1) || ignored.Contains(card.Game)) {
				return $"asset {id} isn't one of {bot.Name}'s tradable normal trading cards";
			}

			if (leaving.Contains(asset.AssetId)) {
				return $"asset {id} is already on another offer or promised to a card swap - try again once that's done";
			}
		}

		// Only spare copies: the badge levels it has, whether it holds each set whole - asked of the market only where it
		// changes the answer, and kept for a day - and the same keep rules as 'sell' and card swaps.
		if (await LevelPlanner.BadgesAsync(bot, ct).ConfigureAwait(false) is not { } badges) {
			return $"{bot.Name}: Steam wouldn't say what its badges are - nothing sent";
		}

		List<ulong> giveIds = [.. give.Select(static a => a.AssetId)];
		bool buying = Modules.CardBuyer.On(bot);
		Dictionary<uint, bool?> whole = [];

		foreach (uint game in giveIds.Select(id => ours[id].Game).Distinct()) {
			int levelsLeft = Seller.MaxBadgeLevel - badges.GameLevels.GetValueOrDefault(game);

			if (Seller.KeepCopies(levelsLeft, true, buying) == Seller.KeepCopies(levelsLeft, false, buying)) {
				continue;
			}

			(LevelPlanner.SetPrice? set, _) = await LevelPlanner.PriceAsync(bot, game, ct).ConfigureAwait(false);
			HashSet<string> hashes = [.. cards.Where(c => (c.Game == game) && !leaving.Contains(c.AssetId)).Select(static c => c.Hash)];
			whole[game] = set is { Size: > 0 } s ? s.Cards.Keys.All(hashes.Contains) : null;
		}

		List<string> notSpare = NotSpare(cards, giveIds, leaving, badges.GameLevels, g => whole.GetValueOrDefault(g), buying, CardExchange.RulesOf(bot, now));

		if (notSpare.Count > 0) {
			return $"{bot.Name}: nothing sent - not spare (its last copy, or still useful for a badge): {string.Join(", ", notSpare)}";
		}

		List<Looting.Item> giving = [.. giveIds.Select(id => new Looting.Item(id, ours[id].ClassId, 0, 1, "Trading Card", ours[id].Name, 753, 6, ours[id].Game))];
		List<Looting.Item> taking = [.. want.Select(static a => new Looting.Item(a.AssetId, 0, 0, 1, "Trading Card", "", 753, 6))];

		// Asked again now the checks are done - and the next one's wait held from here, so two at once can't both go.
		if (SwapNotNow(bot, hold: true) is { } lateNow) {
			return lateNow;
		}

		// Sent unconfirmed (the path gamer.mom card swaps take), then confirmed below only once the offer Steam made checks out.
		Looting.SwapSent sent = await Looting.SendCardSwapAsync(bot, partner, args[2], giving, taking, "", ct).ConfigureAwait(false);
		string to = partner.ToString(CultureInfo.InvariantCulture);

		if (!sent.Ok) {
			return sent.Message == Looting.NoAnswer
				? $"{bot.Name}: Steam didn't answer - the offer to {to} may have gone all the same; 'offers {bot.Name}' shows it if it did"
				: $"{bot.Name}: the offer was refused - {sent.Message}";
		}

		Log.Trade(new Said("card swap for an add-on · offer sent to {0} · {1} card(s) each way", to, giving.Count), bot.Name);

		// 2.1.3: from a human-mode account only because the owner said yes to this add-on - said every time, so it's seen happening.
		if (HumanModeSent(bot.Cfg.LegitMode, trust, bot.Name, to, giving.Count) is { } humanSent) {
			Log.Info(humanSent, bot.Name);
		}
		string offered = $"{bot.Name}: offered {giving.Count.ToString(CultureInfo.InvariantCulture)} card(s) to {to} (offer {sent.OfferId.ToString(CultureInfo.InvariantCulture)})";

		if (sent.ByEmail) {
			Log.Attention(new Said("card swap for an add-on · confirm the offer to {0} from Steam's email", to), bot.Name, Topic.Trades);

			return $"{offered} - waiting for you to confirm it from the email Steam sent";
		}

		if (!sent.WaitsForPhone) {
			return $"{offered} - sent";
		}

		Said why;
		(bool answered, TradeOffers.Offer? made) = await TradeOffers.OneAsync(bot, sent.OfferId, ct).ConfigureAwait(false);

		if (!answered || (made == null)) {
			why = new Said("Steam didn't say what's on the offer");
		} else {
			(bool fair, why) = SwapFairToConfirm(made, giveIds, [.. want.Select(static a => a.AssetId)], CardExchange.Held(cards, leaving));

			// A person confirms on the phone a little while after sending, not in the same second.
			if (fair && bot.Cfg.LegitMode) {
				await Task.Delay(Rng.Seconds(20, 120), ct).ConfigureAwait(false);
			}

			if (fair) {
				if (await bot.ConfirmMobileAsync(sent.OfferId, true, ct).ConfigureAwait(false)) {
					return $"{offered} - a fair one for one swap, confirmed with the authenticator";
				}

				Log.Attention(new Said("card swap for an add-on · confirm the offer to {0} in the Steam app", to), bot.Name, Topic.Trades);

				return $"{offered} - waiting for you to confirm it in the Steam app";
			}
		}

		// Not confirmed by itself: it couldn't be shown to be a fair one for one swap. The owner decides on the phone.
		Log.Attention(new Said("card swap for an add-on · offer to {0} left for you to confirm in the Steam app · {1}", to, why), bot.Name, Topic.Trades);

		return $"{offered} - not confirmed by itself ({why}); confirm it in the Steam app if you want it";
	}
}
