using System.Globalization;
using System.Text.Json;
using GamerFarm.Config;
using GamerFarm.Core;
using GamerFarm.Modules;

/// <summary>
/// Expiring seasonal cards in "cards worth more sold than kept": Steam's item_expiration gives the account a real
/// deadline, so partial event sets are weighed ahead of permanent high-value games and an incomplete set near expiry
/// isn't kept for a badge it can't finish.
/// </summary>
static class ExpiryDearChecks {
	private const int Cur = 20;
	private const uint SaleApp = 5612210;
	private static readonly DateTime ParsedExpiry = new(2027, 2, 4, 17, 0, 0, DateTimeKind.Utc);

	private static MarketQuote Q(string hash, int cents, long now) => new(hash, Cur, cents, cents + 1, 300, now);

	private static JsonElement Desc(int id, string hash, uint app, string type, string? expires, string? cacheExpiration = null) => JsonDocument.Parse(
		$"{{\"classid\":\"{id}\",\"instanceid\":\"0\",\"type\":\"{type}\",\"market_fee_app\":\"{app}\",\"market_hash_name\":\"{hash}\""
		+ $"{(expires == null ? "" : $",\"item_expiration\":\"{expires}\"")}"
		+ $"{(cacheExpiration == null ? "" : $",\"cache_expiration\":\"{cacheExpiration}\"")}}}").RootElement.Clone();

	/// <summary>One look's market: two rich permanent games and one cheap expiring sale set.</summary>
	private static FakeCardMarket Market(long now) {
		var m = new FakeCardMarket { Wallet = new(50, Cur, false, 0) };

		void Game(uint app, int cards, int cents, int copies, bool sale) {
			string[] names = [.. Enumerable.Range(0, cards).Select(static i => i.ToString("D2"))];
			m.Sets[app] = new(app, $"Game {app}", names.Select(n => $"{app}-{n}").ToArray(),
				names.ToDictionary(n => $"{app}-{n}", _ => cents));

			Dictionary<string, int> held = [];

			foreach (string n in names) {
				string hash = $"{app}-{n}";
				m.Quotes[hash] = Q(hash, cents, now);
				m.Books[hash] = FakeCardMarket.B(cents);

				if (!sale || n != "09") {   // the sale set is one card short of complete
					held[hash] = copies;
				}
			}

			m.Held[app] = held;
		}

		Game(SaleApp, 10, 14, 2, sale: true);
		Game(700, 5, 100, 2, sale: false);
		Game(701, 5, 90, 2, sale: false);

		foreach (uint app in new uint[] { 600, 601, 602 }) {
			m.Cheapest.Add(app);
			m.Sets[app] = new(app, $"Cheap {app}", [$"{app}-X", $"{app}-Y", $"{app}-Z"],
				new Dictionary<string, int> { [$"{app}-X"] = 5, [$"{app}-Y"] = 5, [$"{app}-Z"] = 5 });
			m.Books[$"{app}-X"] = FakeCardMarket.B(13);
			m.Books[$"{app}-Y"] = FakeCardMarket.B(13);
			m.Books[$"{app}-Z"] = FakeCardMarket.B(14);
		}

		return m;
	}

	private static readonly string[] Sale = [.. Enumerable.Range(0, 10).Select(static i => $"{SaleApp}-C{i:D2}")];

	private static Dictionary<string, int> SaleHeld() => Sale.Where(static h => h != $"{SaleApp}-C09").ToDictionary(static h => h, static _ => 2);

	private static Dictionary<string, MarketQuote?> SaleQuotes(long now) => Sale.ToDictionary(static h => h, h => (MarketQuote?) Q(h, 14, now));

	public static async Task RunAsync(Action<string, bool, string> check) {
		// Steam's item_expiration is the item's deletion date; cache_expiration is only the trade lock.
		JsonElement sale = Desc(1, "5612210-Winter Retreat", SaleApp, "Winter Sale 2026 Trading Card", "2027-02-04T17:00:00Z", "2026-12-31T17:00:00Z");
		JsonElement foil = Desc(2, "5612210-Snow Glow (Foil)", SaleApp, "Winter Sale 2026 Foil Trading Card", "2027-01-20T17:00:00Z");
		JsonElement plain = Desc(3, "700-Card", 700, "Game 700 Trading Card", null, "2026-12-31T17:00:00Z");
		JsonElement bad = Desc(4, "700-Other", 700, "Game 700 Trading Card", "not a date");

		check("item_expiration: read as UTC, cache_expiration ignored, absent or invalid -> null",
			Spare.Expires(sale) == ParsedExpiry && Spare.Expires(plain) == null && Spare.Expires(bad) == null,
			$"{Spare.Expires(sale)} / {Spare.Expires(plain)} / {Spare.Expires(bad)}");

		InventoryContents inv = new();

		void Asset(int id, JsonElement d) {
			inv.Assets.Add(JsonDocument.Parse($"{{\"assetid\":\"{5000 + id}\",\"classid\":\"{id}\",\"instanceid\":\"0\",\"amount\":\"1\"}}").RootElement.Clone());
			inv.Descriptions[InventoryContents.KeyOf(d)] = d;
		}

		Asset(1, sale);
		Asset(2, foil);
		Asset(3, plain);

		// A description with no asset held must not set the expiry of the set (earlier than any held card's).
		inv.Descriptions["5_0"] = Desc(5, "5612210-Snowdrift", SaleApp, "Winter Sale 2026 Trading Card", "2027-01-01T17:00:00Z");

		check("ExpiryOf: soonest expiry of held normal cards, foil apart, unheld descriptions ignored, ordinary games null",
			Spare.ExpiryOf(inv, SaleApp) == ParsedExpiry
			&& Spare.ExpiryOf(inv, SaleApp, foil: true) == new DateTime(2027, 1, 20, 17, 0, 0, DateTimeKind.Utc)
			&& Spare.ExpiryOf(inv, 700) == null,
			$"{Spare.ExpiryOf(inv, SaleApp)} / {Spare.ExpiryOf(inv, SaleApp, foil: true)} / {Spare.ExpiryOf(inv, 700)}");

		DateTime farExpiry = DateTime.UtcNow.AddDays(40);
		string farDate = farExpiry.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);
		long now = DateTime.UtcNow.Ticks;
		Dictionary<string, MarketQuote?> quotes = SaleQuotes(now);
		Dictionary<string, int> held = SaleHeld();
		long[] costs = [30, 35, 40, 45];

		DearCards.Verdict Far = DearCards.Decide(SaleApp, "Winter Sale 2026", Cur, 0, Sale, held, quotes, costs, 50, expiry: farExpiry);
		DearCards.Verdict Soon = DearCards.Decide(SaleApp, "Winter Sale 2026", Cur, 0, Sale, held, quotes, costs, 50,
			expiry: DateTime.UtcNow.AddDays(5));
		DearCards.Verdict Ordinary = DearCards.Decide(SaleApp, "Winter Sale 2026", Cur, 0, Sale, held, quotes, costs, 50);

		check("expiring partial set: still sold when the money buys more levels, with the expiry date said",
			Far.Dear && Far.Kept == 2 && Far.Expires == farExpiry
			&& Far.Why.Contains($"cards expire {farDate}", StringComparison.Ordinal)
			&& Far.Reason.ToEnglish().Contains($"cards expire {farDate}", StringComparison.Ordinal),
			$"{Far.Why} | {Far.Reason.ToEnglish()}");
		check("near expiry: an incomplete set's badge levels are no longer counted as kept",
			Soon.Dear && Soon.Kept == 0 && Soon.KeepCost == 0 && Soon.Expires != null
			&& Ordinary.Kept == 2 && Ordinary.KeepCost > 0 && !Ordinary.Reason.English.Contains("cards expire", StringComparison.Ordinal),
			$"soon kept={Soon.Kept} cost={Soon.KeepCost}; ordinary kept={Ordinary.Kept} cost={Ordinary.KeepCost}");

		// DearCards.Known reads the global quote cache, so seed it with each game's worth for the ordering checks.
		Func<string, CancellationToken, Task<(string?, bool)>> realGet = SparePrices.Get;
		MarketQuotes.Reset();

		try {
			SparePrices.Get = (path, _) => {
				string hash = Uri.UnescapeDataString(path[(path.IndexOf("market_hash_name=", StringComparison.Ordinal) + "market_hash_name=".Length)..]);
				int cents = hash.StartsWith($"{SaleApp}-", StringComparison.Ordinal) ? 14 : hash.StartsWith("700-", StringComparison.Ordinal) ? 100 : 90;

				return Task.FromResult<(string?, bool)>(($"{{\"success\":true,\"lowest_price\":\"CDN$ {(cents / 100.0):0.00}\",\"volume\":\"300\",\"median_price\":\"CDN$ {(cents / 100.0 + 0.01):0.00}\"}}", true));
			};

			FakeCardMarket m = Market(now);

			foreach (Dictionary<string, int> game in m.Held.Values) {
				foreach (string hash in game.Keys) {
					await MarketQuotes.FetchAsync(hash, Cur, CancellationToken.None).ConfigureAwait(false);
				}
			}

			async Task<DearCards.Look> Weigh(bool withExpiry) {
				string acct = "expiry-dear-" + Guid.NewGuid().ToString("N")[..8];
				BotConfig cfg = new() { CraftBadges = true, BuyFullSets = true, BuyDailyLimit = 5 };
				BuyPlan plan = await BuyPlan.MakeAsync(cfg, m, SwapCost.None, BuyLedger.Of(acct), null, DateTime.UtcNow, CancellationToken.None);
				GemsChoice.NoteCosts(acct, plan, DateTime.UtcNow);
				DearCards.Extra extra = new() {
					Expires = withExpiry ? (app, foil) => (app == SaleApp && !foil) ? farExpiry : null : null
				};

				return await DearCards.WeighAsync(plan, m, cfg, [], [], GemsChoice.CostsOf(acct, Cur, DateTime.UtcNow), CancellationToken.None, extra);
			}

			DearCards.Look prioritized = await Weigh(withExpiry: true);
			DearCards.Look unchanged = await Weigh(withExpiry: false);

			check("expiring set weighs first ahead of richer permanent games (MaxGamesALook = 2)",
				prioritized.Verdicts.Count == DearCards.MaxGamesALook && prioritized.Verdicts[0].App == SaleApp
				&& prioritized.Verdicts[0].Dear && prioritized.Verdicts[0].Expires == farExpiry,
				string.Join(" / ", prioritized.Verdicts.Select(static v => $"{v.App} dear={v.Dear}")));
			check("without expiry, ordering stays by known worth",
				unchanged.Verdicts.Count == DearCards.MaxGamesALook && unchanged.Verdicts.All(static v => v.App != SaleApp)
				&& unchanged.Verdicts[0].App == 700 && unchanged.Verdicts.All(static v => v.Expires == null),
				string.Join(" / ", unchanged.Verdicts.Select(static v => $"{v.App} dear={v.Dear}")));
		} finally {
			SparePrices.Get = realGet;
			MarketQuotes.Reset();
		}
	}
}
