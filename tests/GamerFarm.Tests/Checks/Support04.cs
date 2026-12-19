using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>1.8.2 "Protect refunds only for games over" (Core/RefundGuard.Price.cs). Fakes only - nothing reaches Steam.</summary>
static class RefundPriceChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");
		const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-refundprice-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		List<GamerFarm.Core.Bot> bots = [];

		try {
			// ── prices as Steam writes them ──
			Check("refund price: Steam's prices read in cents, whatever the money's way of writing them",
				(GamerFarm.Core.RefundGuard.Money("$0.99") == 99) && (GamerFarm.Core.RefundGuard.Money("4,99€") == 499) && (GamerFarm.Core.RefundGuard.Money("CDN$ 12.50") == 1250)
				&& (GamerFarm.Core.RefundGuard.Money("1.299,00 pуб.") == 129900) && (GamerFarm.Core.RefundGuard.Money("1,299") == 129900) && (GamerFarm.Core.RefundGuard.Money("Free") == 0)
				&& (GamerFarm.Core.RefundGuard.Money("-") == null));

			// ── the purchase history ──
			const string History = """
				<table class="wallet_history_table"><tbody>
				<tr class="wallet_table_row wallet_table_row_amt_change"><td class="wht_date">17 Oct, 2026</td><td class="wht_items"><div>SOS OPS!</div></td><td class="wht_type "><div>Purchase</div><div class="wth_payment">Visa</div></td><td class="wht_total ">$0.99</td></tr>
				<tr class="wallet_table_row"><td class="wht_date">16 Oct, 2026</td><td class="wht_items"><div>Hades</div><div class="wth_payment">Gift sent to a friend</div></td><td class="wht_type "><div>Gift Purchase</div></td><td class="wht_total ">$24.99</td></tr>
				<tr class="wallet_table_row"><td class="wht_date">15 Oct, 2026</td><td class="wht_items"><div>Portal</div><div>Portal 2</div></td><td class="wht_type "><div>Purchase</div></td><td class="wht_total ">$9.99</td></tr>
				<tr class="wallet_table_row"><td class="wht_date">14 Oct, 2026</td><td class="wht_items"><div>Sale Game</div></td><td class="wht_type "><div>Purchase</div></td><td class="wht_total ">$5.00</td></tr>
				</tbody></table>
				""";
			var rows = GamerFarm.Core.RefundGuard.ParseHistory(History)!;
			Check("refund price: the purchase history read - each purchase's type, items and total",
				(rows.Count == 4) && rows[0] is { Type: "Purchase", Cents: 99 } && rows[0].Items.SequenceEqual(["SOS OPS!"]) && rows[1] is { Type: "Gift Purchase" } && (rows[2].Items.Count == 2)
				&& (GamerFarm.Core.RefundGuard.ParseHistory("<html>sign in</html>") == null),
				string.Join(" | ", rows.Select(r => $"{r.Type}:{string.Join("+", r.Items)}:{r.Cents}")));
			Check("refund price: paid is a plain purchase of that game alone (by name, any case or punctuation) - a gift, a bundle or a game not in it isn't known",
				(GamerFarm.Core.RefundGuard.PaidFor(rows, "sos ops") == 99) && (GamerFarm.Core.RefundGuard.PaidFor(rows, "Hades") == null)
				&& (GamerFarm.Core.RefundGuard.PaidFor(rows, "Portal 2") == null) && (GamerFarm.Core.RefundGuard.PaidFor(rows, "Tunic") == null));

			// ── the store ──
			Check("refund price: the store - the higher of the regular and today's price (a sale never lowers it); free is 0; no answer isn't known",
				(GamerFarm.Core.RefundGuard.ParseStorePrice("{\"9\":{\"success\":true,\"data\":{\"price_overview\":{\"currency\":\"USD\",\"initial\":700,\"final\":400}}}}", 9) == (700, "USD"))
				&& (GamerFarm.Core.RefundGuard.ParseStorePrice("{\"9\":{\"success\":true,\"data\":[]}}", 9) == (0, ""))
				&& (GamerFarm.Core.RefundGuard.ParseStorePrice("{\"9\":{\"success\":false}}", 9) == null) && (GamerFarm.Core.RefundGuard.ParseStorePrice(null, 9) == null)
				&& (GamerFarm.Core.RefundGuard.ParseStorePrice("not json", 9) == null));

			// ── the guard: what it lets go ──
			var bot = new GamerFarm.Core.Bot("rp-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig { RefundProtectMinPrice = 5.00f });
			bots.Add(bot);
			typeof(GamerFarm.Core.Bot).GetProperty("WalletCurrency")!.SetValue(bot, SteamKit2.ECurrencyCode.USD);
			typeof(GamerFarm.Core.Bot).GetProperty("Country")!.SetValue(bot, "US");
			var guard = bot.Refunds;
			int historyReads = 0;
			List<uint> storeAsks = [];
			string Store(uint app, long initial, long final) => $"{{\"{app}\":{{\"success\":true,\"data\":{{\"price_overview\":{{\"currency\":\"USD\",\"initial\":{initial},\"final\":{final}}}}}}}}}";
			typeof(GamerFarm.Core.RefundGuard).GetProperty("ReadHistory", Inst)!.SetValue(guard, (Func<CancellationToken, Task<string?>>) (_ => { historyReads++; return Task.FromResult<string?>(History); }));
			typeof(GamerFarm.Core.RefundGuard).GetProperty("ReadStore", Inst)!.SetValue(guard, (Func<uint, string, CancellationToken, Task<string?>>) ((app, cc, _) => {
				storeAsks.Add(app);
				return Task.FromResult<string?>(cc != "US" ? null : app switch {
					1 => Store(1, 1999, 1999),   // SOS OPS! in the store today - but 0.99 was paid
					2 => Store(2, 2000, 2000),   // 20.00, not in the history
					3 => Store(3, 700, 400),     // on sale for 4.00, regularly 7.00
					4 => Store(4, 700, 700),     // bought on sale for 5.00 (the history), 7.00 now
					_ => null                    // the store doesn't say
				});
			}));
			MethodInfo cheapOf = typeof(GamerFarm.Core.RefundGuard).GetMethod("CheapOfAsync", Inst)!;
			async Task<HashSet<uint>> CheapOf(params (uint, string, bool)[] games) =>
				await (Task<HashSet<uint>>) cheapOf.Invoke(guard, [games.ToList(), DateTime.UtcNow, CancellationToken.None])!;
			var cheap = await CheapOf((1, "SOS OPS!", false), (2, "Expensive", false), (3, "On Sale", false), (4, "Sale Game", false), (5, "Unknown", false));
			Check("refund guard: 0.99 paid (SOS OPS!) and 5.00 paid on a sale now 7.00 - farmed; 20.00, regularly 7.00 on sale for 4.00, and a price it can't find - protected",
				cheap.SetEquals([1u, 4u]) && guard.Cheap(1) && guard.Cheap(4) && !guard.Cheap(2) && !guard.Cheap(3) && !guard.Cheap(5) && (guard.KnownPrice(1, DateTime.UtcNow) == 99),
				$"cheap {string.Join(",", cheap)}; store asked {string.Join(",", storeAsks)}");
			Check("refund guard: the history read once; the store asked only for what the history didn't know",
				(historyReads == 1) && storeAsks.Order().SequenceEqual([2u, 3u, 5u]), $"{historyReads} history, store {string.Join(",", storeAsks)}");
			storeAsks.Clear();
			await CheapOf((1, "SOS OPS!", false), (2, "Expensive", false), (5, "Unknown", false), (6, "New", false));
			Check("refund guard: the history at most once a day; store prices kept - only what's still unknown is asked again",
				(historyReads == 1) && storeAsks.Order().SequenceEqual([5u, 6u]), $"{historyReads} history, store {string.Join(",", storeAsks)}");
			var shared = await CheapOf((7, "Borrowed", true));
			Check("refund guard: a game shared with the account goes by the store's price (the history is this account's own purchases)", (shared.Count == 0) && storeAsks.Contains(7u));
			bot.Cfg.RefundProtectMinPrice = 0;
			storeAsks.Clear();
			var none = await CheapOf((1, "SOS OPS!", false));
			Check("refund guard: 0 (the default) protects every refundable game, as before, and asks nothing",
				(none.Count == 0) && !guard.Cheap(1) && (storeAsks.Count == 0) && (new GamerFarm.Config.BotConfig().RefundProtectMinPrice == 0));
			Check("refund guard: what it learned is kept on disk, and goes with the account", File.Exists(Path.Combine(root, "config", "state", $"refundprices-{bot.Name}.json"))
				&& GamerFarm.Config.ConfigStore.AccountFiles.Contains(("state", "refundprices-", ".json")) && GamerFarm.Config.ConfigStore.AccountFiles.Contains(("state", "markethold-", ".json")));

			// ── where it's used, the setting ──
			Check("refund guard: the hold, the card farmer and a new game's trying-out all go by it",
				Src("src/GamerFarm/Core/RefundGuard.cs").Contains("held.ExceptWith(await CheapOfAsync(", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Modules/CardFarmer.cs").Contains("&& !Bot.Refunds.Cheap(appId)) {", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Modules/HumanMode.cs").Contains("HumanHabits.TrialStartOf(own, Bot.Cfg, Bot.Refunds.Cheap(game.AppId));", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Core/RefundGuard.Price.cs").Contains("GameCatalog.StoreGetAsync($\"https://store.steampowered.com/api/appdetails?appids={app}&filters=price_overview&cc={country}\"", StringComparison.Ordinal));
			var def = GamerFarm.Config.Settings.FindBot("RefundProtectMinPrice");
			var all = GamerFarm.Config.Settings.Bot.ToList();
			Check("setting: \"Protect refunds only for games over\" - right under Protect refunds while it's on, wallet currency, 0 = every game, with the example; copied as it is",
				(def is { ShowWhen: "SkipRefundableGames=true", Zero: "every game", Unit: "wallet currency" })
				&& def.Tooltip.Contains("For example 5.00: a 0.99 game you just bought is farmed right away; a 20.00 one is left alone until it can't be refunded.", StringComparison.Ordinal)
				&& def.Tooltip.Contains("what you paid", StringComparison.Ordinal)
				&& (all.FindIndex(d => d.Name == "RefundProtectMinPrice") == all.FindIndex(d => d.Name == "SkipRefundableGames") + 1)
				&& GamerFarm.Core.SettingsCopy.CopiedAcross.Contains("RefundProtectMinPrice"),
				$"{def}");
		} finally {
			foreach (GamerFarm.Core.Bot b in bots) {
				await b.DisposeAsync();
			}
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}

/// <summary>
/// 1.8.2 money fixes from the review: the automatic most per level anchored to a steady price, what money buys never
/// overstated, dear cards and sets sold kept to the gems, the minimum sale and what was paid, bought cards protected until
/// crafted, pack cards made to sell sold by their own copy, unsure purchases settled, "Stop buying at Steam level" counting
/// every set held, and the money settings' defaults said plainly. Fakes only - nothing reaches Steam.
/// </summary>
static class MoneyFixChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-money2-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		GamerFarm.Core.WalletRate.Reset();
		GamerFarm.Core.SparePrices.Reset();
		GamerFarm.Modules.BuyLedger.ForgetLoaded();
		GamerFarm.Modules.DearCards.ForgetWeighed();
		GamerFarm.Modules.GemsChoice.ForgetCosts();
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		string State(string name) => Path.Combine(root, "config", "state", name + "-" + Guid.NewGuid().ToString("N") + ".json");
		List<GamerFarm.Core.Bot> bots = [];
		const int Cad = 20;

		GamerFarm.Core.SetFinder NoFinder() => new(State("finder"), new FakeSetMarket().Get);

		// Three cheap whole sets (3 cards at 0.10: 0.30 a level), and a started badge one card short at 0.04.
		FakeCardMarket Market(int setPrice = 10, bool started = true) {
			var m = new FakeCardMarket { Wallet = new(100_000, Cad, false, 0) };
			foreach (uint app in new uint[] { 601, 602, 603 }) {
				m.Cheapest.Add(app);
				m.Sets[app] = new(app, $"Set {app}", [$"{app}-X", $"{app}-Y", $"{app}-Z"], new Dictionary<string, int> { [$"{app}-X"] = 8, [$"{app}-Y"] = 8, [$"{app}-Z"] = 8 });
				foreach (string c in new[] { "X", "Y", "Z" }) {
					m.Books[$"{app}-{c}"] = FakeCardMarket.B(setPrice);
				}
			}
			if (started) {
				m.Sets[900] = new(900, "Started", [.. Enumerable.Range(1, 5).Select(static i => $"900-C{i}")], Enumerable.Range(1, 5).ToDictionary(static i => $"900-C{i}", static _ => 3));
				m.Held[900] = Enumerable.Range(1, 4).ToDictionary(static i => $"900-C{i}", static _ => 1);
				m.Books["900-C5"] = FakeCardMarket.B(4);
			}
			return m;
		}

		GamerFarm.Config.BotConfig Cfg(Action<GamerFarm.Config.BotConfig>? more = null) {
			var c = new GamerFarm.Config.BotConfig { CraftBadges = true, BuyFullSets = true, BuyDailyLimit = 50f, BuyWeeklyLimit = 50f };
			more?.Invoke(c);
			return c;
		}

		Task<GamerFarm.Modules.BuyPlan> Plan(GamerFarm.Config.BotConfig cfg, FakeCardMarket m, GamerFarm.Modules.BuyLedger ledger, Func<uint, bool>? weighed = null) =>
			GamerFarm.Modules.BuyPlan.MakeAsync(cfg, m, GamerFarm.Modules.SwapCost.None, ledger, null, DateTime.UtcNow, CancellationToken.None, finder: NoFinder(), dearWeighed: weighed);

		try {
			// ── 1. the automatic most per level: tight, on a steady price - and the set finder warmed up before dear sets ──
			GamerFarm.Core.SetFinder.Row R(long? wallet) => new(1, "g", 5, 0, 30, wallet);
			Check("most per level: a quarter over the middle of the finder's 5 cheapest sets; half over with fewer, or over the week's cheapest level; else nothing",
				(GamerFarm.Modules.BuyPlan.UsualLevel([R(30), R(32), R(35), R(40), R(90)], 12) == (35, 125)) && (GamerFarm.Modules.BuyPlan.UsualLevel([R(30), R(40)], 33) == (35, 150))
				&& (GamerFarm.Modules.BuyPlan.UsualLevel([], 33) == (33, 150)) && (GamerFarm.Modules.BuyPlan.UsualLevel([R(null), R(null), R(null)], null) == null)
				&& (GamerFarm.Modules.BuyPlan.UsualLevel([R(30), R(32), R(40), R(50)], null) == (36, 150)));

			var autoLedger = new GamerFarm.Modules.BuyLedger(State("buy-auto"));
			var first = await Plan(Cfg(), Market(), autoLedger);
			Check("most per level: a 0.04 started badge one card short no longer sets it - half over the cheapest whole set (0.30 -> 0.45), so the 0.30 sets are bought too",
				first.MaxLevelAuto && (first.UsualLevelPrice == 30) && (first.MaxLevelPrice == 45) && (first.LevelPrice == 4) && (first.WarmUp.Length == 0)
				&& first.Steps.Any(static s => s.App == 900) && (first.Steps.Count(static s => s.FullSet) == 3),
				$"usual {first.UsualLevelPrice} max {first.MaxLevelPrice} steps {string.Join(",", first.Steps.Select(static s => $"{s.App}={s.Cost}"))} ; {string.Join("; ", first.Skipped)}");
			var later = await Plan(Cfg(), Market(setPrice: 40, started: false), autoLedger);
			Check("most per level: it doesn't climb as the cheap sets run out - the week's 0.30 still sets it, so 1.20 levels wait (with no limit, the wallet isn't drained on them)",
				(later.MaxLevelPrice == 45) && (later.Steps.Count == 0) && later.Skipped.Any(static s => s.Contains("more than the most to pay for one", StringComparison.Ordinal))
				&& (autoLedger.WeekLow(Cad, DateTime.UtcNow) == 30),
				$"max {later.MaxLevelPrice} steps {later.Steps.Count}");
			var noLimit = await Plan(Cfg(c => { c.BuyDailyLimit = -1f; c.BuyWeeklyLimit = -1f; }), Market(setPrice: 40, started: false), autoLedger);
			Check("most per level: with no limit too", (noLimit.Steps.Count == 0) && (noLimit.MaxLevelPrice == 45), $"{noLimit.Steps.Count}");
			Check("most per level: the setting's words say what automatic is",
				GamerFarm.Config.Settings.FindBot("BuyMaxLevelPrice")!.Tooltip.Contains("a quarter over what a level usually costs", StringComparison.Ordinal)
				&& GamerFarm.Config.Settings.FindBot("BuyMaxLevelPrice")!.Tooltip.Contains("30 cheapest sets", StringComparison.Ordinal)
				&& !GamerFarm.Config.Settings.FindBot("BuyMaxLevelPrice")!.Tooltip.Contains("twice the cheapest level it can buy", StringComparison.Ordinal));

			// The set finder's own sets, in the wallet's money (a rate of 1 learned from three items priced both ways).
			foreach (string h in new[] { "r1", "r2", "r3" }) {
				GamerFarm.Core.WalletRate.Observe(Cad, h, 100, 100, DateTime.UtcNow);
			}
			async Task<(GamerFarm.Core.SetFinder Finder, FakeCardMarket Market)> Finder(int listed, int[] cardPrices) {
				var fm = new FakeSetMarket();
				var cm = new FakeCardMarket { Wallet = new(100_000, Cad, false, 0) };
				List<uint> list = [];
				for (int i = 0; i < listed; i++) {
					uint app = (uint) (20_000 + i);
					int price = i < cardPrices.Length ? cardPrices[i] : 30 + i;
					fm.AddSet(app, $"W{i}", 5, price, 10, walk: false);
					foreach (int c in Enumerable.Range(1, 5)) {
						cm.Books[$"{app}-Card {c}"] = FakeCardMarket.B(price);
					}
					list.Add(app);
				}
				int asked = 0;   // the market answers 14 reads, then stops - a batch's worth whatever the batch's size
				var f = new GamerFarm.Core.SetFinder(State("warm"), (u, ct) => ++asked > 14 ? Task.FromResult<string?>(null) : fm.Get(u, ct));
				f.Seed(list, DateTime.UtcNow);
				await f.BatchAsync(DateTime.UtcNow, CancellationToken.None);
				return (f, cm);
			}
			Task<GamerFarm.Modules.BuyPlan> FinderPlan((GamerFarm.Core.SetFinder Finder, FakeCardMarket Market) x) =>
				GamerFarm.Modules.BuyPlan.MakeAsync(Cfg(), x.Market, GamerFarm.Modules.SwapCost.None, new GamerFarm.Modules.BuyLedger(State("buy-warm")), null, DateTime.UtcNow,
					CancellationToken.None, finder: x.Finder);
			var tiny = await Finder(150, [6, 21, 22, 23, 24]);   // a 0.30 set, then sets of 1.05 and more: only 16 of the 100 cheapest checked yet
			var warming = await FinderPlan(tiny);
			Check("warm-up: a small known pool (14 of the 30 cheapest checked) and dear sets - only the cheapest known is bought, the dear ones wait, and it says why plainly",
				(tiny.Finder.WarmUp(DateTime.UtcNow) is (> 0 and < 30, 30)) && (warming.Steps.Count == 1) && (warming.Steps[0].App == 20_000)
				&& warming.WarmUp.Contains("of 30 cheapest sets checked", StringComparison.Ordinal) && warming.Notes.Contains(warming.WarmUp)
				&& warming.Skipped.Any(static s => s.Contains("the set finder is still checking the cheapest sets", StringComparison.Ordinal)),
				$"{tiny.Finder.WarmUp(DateTime.UtcNow)} steps {string.Join(",", warming.Steps.Select(static s => $"{s.App}={s.Cost}"))} ; {warming.WarmUp}");
			var warm = await Finder(4, [6, 7, 8, 13]);   // all 4 listed checked: 0.30, 0.35, 0.40, 0.65
			var warmed = await FinderPlan(warm);
			Check("warm-up done: the cheapest first, within the tight cap (fewer than 5 known: half over 0.37 = 0.55) - the 0.65 set waits",
				(warm.Finder.WarmUp(DateTime.UtcNow) == (4, 4)) && (warmed.WarmUp.Length == 0) && (warmed.MaxLevelPrice == 55)
				&& warmed.Steps.Select(static s => s.Cost).SequenceEqual([30L, 35L, 40L]),
				$"max {warmed.MaxLevelPrice} steps {string.Join(",", warmed.Steps.Select(static s => s.Cost))} ; {string.Join("; ", warmed.Skipped)}");
			Check("warm-up: said once, in plain words, while it lasts",
				Src("src/GamerFarm/Modules/CardBuyer.cs").Contains("Log.Info(new Said(\"buying waits for the set finder: {0} of {1} cheapest sets checked\", plan.WarmUpChecked, plan.WarmUpNeeded), Bot.Name);", StringComparison.Ordinal));
			GamerFarm.Core.WalletRate.Reset();

			// ── 2. what money buys: never past what's known, dear levels counted ──
			Check("money's worth: money left past the last level known buys levels a quarter dearer than the dearest known (it used to buy them at the dearest)",
				(Math.Abs(GamerFarm.Modules.GemsChoice.LevelsFor(1000, [30, 40]) - (2 + (930 / 50.0))) < 1e-9) && (Math.Abs(GamerFarm.Modules.GemsChoice.LevelsFor(50, [30, 40]) - 1.5) < 1e-9)
				&& (GamerFarm.Modules.DearCards.LevelsFor(1000, [30, 40]) == 20));
			var capped = await Plan(Cfg(c => c.BuyMaxLevelPrice = 0.20f), Market(), new GamerFarm.Modules.BuyLedger(State("buy-cap")));
			Check("money's worth: the levels money buys include ones dearer than the most per level - that only holds buying back",
				(capped.MaxLevelPrice == 20) && capped.Levels.Any(static l => l.Cost == 30) && capped.Steps.All(static s => s.Cost <= 20),
				string.Join(",", capped.Levels.Select(static l => l.Cost)));

			// ── 3. a game weighed against what money buys without its own level ──
			var noted = new GamerFarm.Modules.BuyPlan { Currency = Cad, Wallet = 0, LevelsKnown = true };
			noted.Levels.AddRange([(1u, 30L), (2u, 40L), (3u, 50L)]);
			GamerFarm.Modules.GemsChoice.NoteCosts("m2-costs", noted, DateTime.UtcNow);
			var all = GamerFarm.Modules.GemsChoice.CostsOf("m2-costs", Cad, DateTime.UtcNow);
			var without = GamerFarm.Modules.GemsChoice.CostsOf("m2-costs", Cad, DateTime.UtcNow, except: 2);
			Check("dear cards: the levels money buys leave the game's own out (its missing cards are already what keeping costs)",
				(all is [30, 40, 50]) && (without is [30, 50]) && Src("src/GamerFarm/Modules/CardBuyer.cs").Contains("CostsWithout = app => GemsChoice.CostsOf(Bot.Name, plan.Currency, now, except: app)", StringComparison.Ordinal),
				$"{string.Join(",", all ?? [])} / {string.Join(",", without ?? [])}");

			// ── 4. dear cards and sets sold: the minimum sale, the gems, what's left of a set ──
			const uint Game = 700;
			string[] set = ["700-A", "700-B", "700-C"];
			GamerFarm.Core.MarketQuote Q(string hash, int price) => new(hash, Cad, price, price, 100, DateTime.UtcNow.Ticks);
			Dictionary<string, GamerFarm.Core.MarketQuote?> quotes = new() { ["700-A"] = Q("700-A", 200), ["700-B"] = Q("700-B", 6), ["700-C"] = Q("700-C", 50) };
			Dictionary<string, int> held = new() { ["700-A"] = 2, ["700-B"] = 1, ["700-C"] = 1 };
			List<long> costs = [.. Enumerable.Repeat(30L, 40)];
			var plain = GamerFarm.Modules.DearCards.Decide(Game, "G", Cad, 4, set, held, quotes, costs, 50);
			var minSale = GamerFarm.Modules.DearCards.Decide(Game, "G", Cad, 4, set, held, quotes, costs, 50, minReceive: 10);
			var gemsBeat = GamerFarm.Modules.DearCards.Decide(Game, "G", Cad, 4, set, held, quotes, costs, 50, gemsWorth: h => h == "700-C" ? 60m : 1m);
			Check("dear cards: a card that would pay under \"Only sell if you get at least\", or no more than its gems, is kept - the rest sold",
				plain.Dear && plain.Cards.All(static c => c.Sold) && minSale.Dear && !minSale.Cards.Single(static c => c.Hash == "700-B").Sold
				&& minSale.Cards.Single(static c => c.Hash == "700-A").Sold && gemsBeat.Dear && !gemsBeat.Cards.Single(static c => c.Hash == "700-C").Sold
				&& (gemsBeat.Proceeds < plain.Proceeds),
				$"{plain.Why} / {minSale.Why} / {gemsBeat.Why}");
			var leftDropped = GamerFarm.Modules.DearCards.Decide(Game, "G", Cad, 4, set, held, quotes, costs, 50, leftover: true,
				weighed: new Dictionary<string, int> { ["700-A"] = 250, ["700-C"] = 44 });
			Check("what's left of a set sold: a card worth over a tenth less than the set was weighed at is kept, not sold blindly",
				leftDropped.Dear && !leftDropped.Cards.Single(static c => c.Hash == "700-A").Sold && leftDropped.Cards.Single(static c => c.Hash == "700-C").Sold,
				string.Join(" ", leftDropped.Cards.Select(static c => $"{c.Hash}={c.Receive}:{c.Sold}")));
			List<(string, GamerFarm.Core.MarketQuote?)> setQuotes = [("700-A", Q("700-A", 200)), ("700-B", Q("700-B", 6)), ("700-C", Q("700-C", 50))];
			var setPlain = GamerFarm.Modules.SetSale.Decide(Game, "G", Cad, setQuotes, costs, 50);
			var setMin = GamerFarm.Modules.SetSale.Decide(Game, "G", Cad, setQuotes, costs, 50, minReceive: 10);
			var setGems = GamerFarm.Modules.SetSale.Decide(Game, "G", Cad, setQuotes, costs, 50, gemsWorth: h => h == "700-C" ? 60m : null);
			Check("sets sold: a card under the minimum sale or not paying more than its gems - the set is crafted instead",
				setPlain.Sell && !setMin.Sell && setMin.Why.Contains("minimum", StringComparison.Ordinal) && !setGems.Sell && setGems.Why.Contains("gems", StringComparison.Ordinal),
				$"{setPlain.Why} / {setMin.Why} / {setGems.Why}");
			string dearSrc = Src("src/GamerFarm/Modules/DearCards.cs"), setSrc = Src("src/GamerFarm/Modules/SetSale.cs");
			Check("listing dear cards and sets sold: priced again with the minimum sale and the gems, like any listing - a card whose gem value isn't known is kept",
				dearSrc.Contains("minReceive: rules.MinSaleCents, gemsWorth: worth > 0 ? worth : null", StringComparison.Ordinal)
				&& setSrc.Contains("minReceive: rules.MinSaleCents, gemsWorth: worth > 0 ? worth : null", StringComparison.Ordinal)
				&& dearSrc.Contains("SetSale.GemsForListingAsync(", StringComparison.Ordinal) && setSrc.Contains("its gem value isn't known yet - kept", StringComparison.Ordinal));

			// ── 5. cards bought for a badge: kept until crafted (a month at most), never sold under what they cost ──
			var bl = new GamerFarm.Modules.BuyLedger(State("buy-bought"));
			DateTime now = DateTime.UtcNow;
			bl.Add(new(now.AddDays(-20), 30, Cad, 77, "77-A"));
			bl.Add(new(now.AddDays(-40), 30, Cad, 78, "78-A"));
			bl.Add(new(now.AddDays(-2), 30, Cad, 79, "79-A"));
			var boughtBefore = bl.BoughtSince(now - GamerFarm.Core.CardExchange.BoughtFor);
			bl.Crafted(77, now);
			var boughtAfter = bl.BoughtSince(now - GamerFarm.Core.CardExchange.BoughtFor);
			Check("bought cards: a game bought for stays protected for a month (not a week) - until its badge is crafted after the purchase",
				(GamerFarm.Core.CardExchange.BoughtFor == TimeSpan.FromDays(30)) && boughtBefore.SetEquals([77u, 79u]) && boughtAfter.SetEquals([79u])
				&& (bl.PaidFor("79-A", Cad) == 30) && (bl.PaidFor("79-A", 1) == 0) && (bl.BoughtCopies("79-A", now.AddDays(-60)) == 1),
				$"{string.Join(",", boughtBefore)} / {string.Join(",", boughtAfter)}");
			Check("bought cards: badge crafting marks the badge crafted; a finished set it bought cards for is crafted, never sold; spare listings never pay under what a card cost",
				Src("src/GamerFarm/Modules/BadgeCraft.cs").Contains("BuyLedger.Of(Bot.Name).Crafted(c.AppId, DateTime.UtcNow);", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Modules/SetSale.Choose.cs").Contains("cards were bought to finish it - crafted, never sold", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Core/SpareRun.cs").Contains("Math.Max(minSale, paidOf?.Invoke(offer.Hash) ?? 0)", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Core/SpareSteam.cs").Contains("hash => Modules.BuyLedger.Of(bot.Name).PaidFor(hash, currency)", StringComparison.Ordinal));
			var paidKept = GamerFarm.Modules.DearCards.Decide(Game, "G", Cad, 4, set, held, quotes, [30, 30, 30], 50, paid: h => h == "700-C" ? 500 : 0, boughtCopies: _ => 1);
			var paidWins = GamerFarm.Modules.DearCards.Decide(Game, "G", Cad, 4, set, held, quotes, costs, 50, paid: h => h == "700-C" ? 50 : 0, boughtCopies: _ => 1);
			Check("bought cards: a dear card sold for less than it cost only when selling still clearly wins counting that loss - otherwise it's kept",
				!paidKept.Cards.Single(static c => c.Hash == "700-C").Sold && paidWins.Cards.Single(static c => c.Hash == "700-C").Sold,
				$"{paidKept.Why} / {paidWins.Why}");
			var setPaid = GamerFarm.Modules.SetSale.Decide(Game, "G", Cad, setQuotes, [30, 30, 30, 30, 30, 30, 30, 30], 50, paid: _ => 200);
			Check("bought cards: a set whose cards cost more than they'd sell for counts that loss - crafted",
				!setPaid.Sell && GamerFarm.Modules.SetSale.Decide(Game, "G", Cad, setQuotes, [30, 30, 30, 30, 30, 30, 30, 30], 50).Sell, setPaid.Why);

			// ── 6. cards of a pack made to sell: by their own copy, never another of the same name ──
			GamerFarm.Core.SpareItem Card(ulong id, string name) => new(id, 500, GamerFarm.Core.SpareKind.Card, $"500-{name}", name, true, true);
			List<GamerFarm.Core.SpareItem> items = [Card(1, "A"), Card(2, "B"), Card(9, "A")];
			var opened = new GamerFarm.Modules.GemsChoice.Memory.OpenedCard(500, "A", DateTime.UtcNow, [1, 2]);
			var legacy = new GamerFarm.Modules.GemsChoice.Memory.OpenedCard(500, "A", DateTime.UtcNow);
			Check("pack cards made to sell: the copy that came out of the pack (not one held before), a bound copy by its id - and one noted by name only is let go of",
				(GamerFarm.Modules.GemsChoice.Memory.CopyOf(opened, items, new HashSet<ulong>())?.AssetId == 9)
				&& (GamerFarm.Modules.GemsChoice.Memory.CopyOf(opened, items, new HashSet<ulong> { 9 }) == null)
				&& (GamerFarm.Modules.GemsChoice.Memory.CopyOf(opened with { Asset = 1 }, items, new HashSet<ulong>())?.AssetId == 1)
				&& (GamerFarm.Modules.GemsChoice.Memory.CopyOf(legacy, items, new HashSet<ulong>()) == null)
				&& Src("src/GamerFarm/Modules/Boosters.Gems.cs").Contains("GemsChoice.Memory.CopyOf(noted, items, taken)", StringComparison.Ordinal));
			Check("pack cards made to sell: buying cards leaves their game alone while they wait to be sold (never counted as cards held for a badge)",
				Src("src/GamerFarm/Modules/CardBuyer.cs").Contains("[.. BoosterPick.Busy(Bot), .. GemsChoice.Memory.Of(Bot.Name).CardsNow().Select(static c => c.App), .. _justOpened]", StringComparison.Ordinal)
				&& !Src("src/GamerFarm/Modules/CardBuyer.cs").Contains("boosting: BoosterPick.Busy(Bot)", StringComparison.Ordinal));

			// ── 7. a set sold and a dear game each wait on their own ──
			var wl = new GamerFarm.Modules.BuyLedger(State("buy-waits"));
			DateTime t = DateTime.UtcNow.AddDays(-3);
			wl.Wait(700, false, true, t, GamerFarm.Modules.BuyLedger.DearSource);
			Check("waiting: a dear game's wait isn't a set sold's - each has its own \"waiting since\"",
				(wl.WaitingSince(700, false, GamerFarm.Modules.BuyLedger.DearSource) == t) && (wl.WaitingSince(700, false, GamerFarm.Modules.BuyLedger.SetSource) == null)
				&& (wl.WaitingSince(700, false) == null));
			string legacyFile = State("buy-legacy");
			File.WriteAllText(legacyFile, "{\"Ok\":true,\"Entries\":[],\"Sold\":[],\"Waits\":[{\"Since\":\"2026-10-10T00:00:00Z\",\"App\":700,\"Foil\":false}]}");
			var ll = new GamerFarm.Modules.BuyLedger(legacyFile);
			Check("waiting: a wait written before it said whose starts again (never handed to the wrong one)",
				(ll.WaitingSince(700, false, GamerFarm.Modules.BuyLedger.SetSource) == null) && (ll.WaitingSince(700, false, GamerFarm.Modules.BuyLedger.DearSource) == null) && ll.Ok);

			// ── 8. a started badge whose cards look dear waits for them to be weighed ──
			GamerFarm.Core.SparePrices.Get = (_, _) => Task.FromResult<(string?, bool)>(("""{"success":true,"lowest_price":"CDN$ 1.50","volume":"40","median_price":"CDN$ 1.50"}""", true));
			foreach (int i in Enumerable.Range(1, 4)) {
				await GamerFarm.Core.MarketQuotes.FetchAsync($"900-C{i}", Cad, CancellationToken.None);
			}
			var unweighed = await Plan(Cfg(), Market(), new GamerFarm.Modules.BuyLedger(State("buy-dear")), _ => false);
			var weighedOk = await Plan(Cfg(), Market(), new GamerFarm.Modules.BuyLedger(State("buy-dear2")), _ => true);
			var setsOff = await Plan(Cfg(c => c.SellSetsForLevels = false), Market(), new GamerFarm.Modules.BuyLedger(State("buy-dear3")), _ => false);
			Check("dear first: a started badge whose 4 cards held look worth about 5.20 waits for the dear-cards check before buying its 0.04 card - weighed, it's bought",
				unweighed.Steps.All(static s => s.App != 900) && unweighed.Skipped.Any(static s => s.StartsWith("Started: the cards it holds may be worth more sold", StringComparison.Ordinal))
				&& weighedOk.Steps.Any(static s => s.App == 900) && setsOff.Steps.Any(static s => s.App == 900),
				string.Join("; ", unweighed.Skipped));
			DateTime w0 = DateTime.UtcNow;
			Check("dear first: it waits a day at most for the weighing, and a game weighed counts for a day",
				GamerFarm.Modules.DearCards.WaitForWeighing("m2", 900, w0) && GamerFarm.Modules.DearCards.WaitForWeighing("m2", 900, w0.AddHours(23))
				&& !GamerFarm.Modules.DearCards.WaitForWeighing("m2", 900, w0.AddHours(25)) && !GamerFarm.Modules.DearCards.WeighedLately("m2", 901, w0)
				&& Check2(() => { GamerFarm.Modules.DearCards.NoteWeighed("m2", 901, w0); return GamerFarm.Modules.DearCards.WeighedLately("m2", 901, w0.AddHours(2)) && !GamerFarm.Modules.DearCards.WeighedLately("m2", 901, w0.AddHours(25)); }));
			GamerFarm.Core.SparePrices.Reset();

			// ── 9. spare items: a price from the dollar search (or over an hour old) is read again before gems ──
			GamerFarm.Core.SpareItem gemCard = new(55, 800, GamerFarm.Core.SpareKind.Card, "800-Shine", "Shine", true, true, GooType: 2);
			var toGems = new GamerFarm.Core.SpareDecision(gemCard, GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("x"), 3, 40);
			bool needsUnknown = GamerFarm.Core.SpareRun.NeedsPriceBeforeGems(toGems, Cad, DateTime.UtcNow);
			GamerFarm.Core.SparePrices.Get = (_, _) => Task.FromResult<(string?, bool)>(("""{"success":true,"lowest_price":"CDN$ 0.02","volume":"12","median_price":"CDN$ 0.20"}""", true));
			var fresh = await GamerFarm.Core.MarketQuotes.FetchAsync("800-Shine", Cad, CancellationToken.None);
			bool needsFresh = GamerFarm.Core.SpareRun.NeedsPriceBeforeGems(toGems, Cad, DateTime.UtcNow);
			bool needsOld = GamerFarm.Core.SpareRun.NeedsPriceBeforeGems(toGems, Cad, DateTime.UtcNow.AddHours(2));
			var rules = GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig());
			var kept = GamerFarm.Core.SpareRun.BeforeGems(toGems, fresh, new GamerFarm.Core.MarketPrice(100, DateTime.UtcNow), rules, Cad, DateTime.UtcNow);
			GamerFarm.Core.SparePrices.Reset();
			Check("spare gems: a card priced by an estimate (or over an hour ago) is priced again in the wallet's money before gems - one dumped 0.02 listing never turns a 0.20 card into gems",
				needsUnknown && !needsFresh && needsOld && (kept?.ToEnglish().Contains("more than its 40 gems", StringComparison.Ordinal) == true)
				&& !GamerFarm.Core.SpareRun.NeedsPriceBeforeGems(toGems with { Verdict = GamerFarm.Core.SpareVerdict.Sell }, Cad, DateTime.UtcNow),
				kept?.ToEnglish() ?? "null");
			Check("spare gems: the live check before gems asks again for every priced item that isn't priced in the wallet's money in the last hour",
				Src("src/GamerFarm/Core/SpareSteam.cs").Contains("if (!SpareRun.NeedsPriceBeforeGems(d, currency, DateTime.UtcNow)) {", StringComparison.Ordinal));

			// ── 10, 11, 12: a moved price, booster packs over the limit, a step down under the minimum or its gems ──
			Check("buying: a set whose price moved half again since the finder said is passed over, not bought",
				Src("src/GamerFarm/Modules/CardBuyer.cs").Contains("now - its price moved\");\n\n\t\t\t\tcontinue;", StringComparison.Ordinal));
			Check("spare listings: a booster pack worth more than the price limit is checked again right before it goes up, like cards",
				Src("src/GamerFarm/Core/SpareRun.cs").Contains("SpareKind.Emoticon or SpareKind.BoosterPack) && (worthCents > now.MaxPriceCents)", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Core/SpareRun.cs").Contains("bool limited = d?.Item.Kind is SpareKind.Card or SpareKind.FoilCard or SpareKind.Background or SpareKind.Emoticon or SpareKind.BoosterPack;", StringComparison.Ordinal));
			var mp = new GamerFarm.Core.MarketPrice(31, DateTime.UtcNow, 30, 10);
			int pays30 = GamerFarm.Core.Seller.ReceiveFor(30);
			Check("step down: never to a price that pays under \"Only sell if you get at least\" or no more than its gems - it stays up as it is",
				(GamerFarm.Core.SpareListings.StepTo(31, mp, 80, 50) == 30) && (GamerFarm.Core.SpareListings.StepTo(31, mp, 80, 50, minReceive: pays30 + 1) == null)
				&& (GamerFarm.Core.SpareListings.StepTo(31, mp, 80, 50, minReceive: pays30) == 30)
				&& (GamerFarm.Core.SpareListings.StepTo(31, mp, 80, 50, gemsWorth: pays30) == null) && (GamerFarm.Core.SpareListings.StepTo(31, mp, 80, 50, gemsWorth: pays30 - 1) == 30)
				&& Src("src/GamerFarm/Core/Seller.cs").Contains("SpareListings.StepTo(ours, quote.Price, floorPct, dump, SpareRules.From(bot.Cfg).MinSaleCents, gemsNow)", StringComparison.Ordinal),
				$"pays {pays30}");

			// ── 13. unsure purchases: fresh ones asked first, stale ones still asked a few a look, a week old settled as bought ──
			DateTime n0 = DateTime.UtcNow;
			List<GamerFarm.Modules.BuyLedger.Entry> open = [
				.. Enumerable.Range(0, 15).Select(i => new GamerFarm.Modules.BuyLedger.Entry(n0.AddMinutes(-i - 1), 10, Cad, 1, "1-A", true, $"f{i}", $"kf{i}")),
				.. Enumerable.Range(0, 6).Select(i => new GamerFarm.Modules.BuyLedger.Entry(n0.AddHours(-7 - i), 10, Cad, 1, "1-A", true, $"s{i}", $"ks{i}"))];
			var asked = GamerFarm.Modules.CardBuyer.OrdersToAsk(open, n0);
			Check("unsure orders: up to 10 still-fresh ones first, then 3 older ones - the stale never fill every turn, and are still asked about",
				(asked.Count == 13) && (asked.Take(10).All(static e => e.Order!.StartsWith('f'))) && (asked.Skip(10).All(static e => e.Order!.StartsWith('s'))),
				string.Join(",", asked.Select(static e => e.Order)));
			var sl = new GamerFarm.Modules.BuyLedger(State("buy-settle"));
			sl.Add(new(n0.AddDays(-8), 33, Cad, 2, "2-A", true, "old", "k-old"));
			sl.Add(new(n0.AddDays(-8), 34, Cad, 2, "2-B", true, null, "k-unplaced"));
			sl.Add(new(n0.AddDays(-2), 35, Cad, 2, "2-C", true, "young", "k-young"));
			sl.Add(new(n0.AddHours(-2), 36, Cad, 2, "2-D", true, null, "k-phone", "c9"));
			int settledN = GamerFarm.Modules.CardBuyer.SettleOld(sl, n0);
			Check("unsure orders: a week with no answer - settled as bought, at what it was counted at and when (never less spent); younger ones and ones on the phone stay",
				(settledN == 2) && sl.All.Single(static e => e.Key == "k-old") is { Pending: false, Cents: 33 } && sl.All.Single(static e => e.Key == "k-unplaced") is { Pending: false, Cents: 34 }
				&& sl.All.Single(static e => e.Key == "k-young").Pending && sl.All.Single(static e => e.Key == "k-phone").Pending
				&& (sl.All.Single(static e => e.Key == "k-old").At == n0.AddDays(-8)),
				$"{settledN}");

			var staleBot = new GamerFarm.Core.Bot("m2-" + Guid.NewGuid().ToString("N")[..8], Cfg(c => c.BuyDailyLimit = 0f));
			bots.Add(staleBot);
			GamerFarm.Core.Switches.Set(staleBot, GamerFarm.Core.Switches.Buy, true);
			var staleMarket = new FakeCardMarket();
			staleMarket.Checks["st1"] = new GamerFarm.Modules.BuyAnswer(GamerFarm.Modules.BuyResult.Gone, 0, "", "st1");
			var staleLedger = GamerFarm.Modules.BuyLedger.Of(staleBot.Name);
			staleLedger.Add(new(DateTime.UtcNow.AddHours(-8), 12, Cad, 3, "3-A", true, "st1", "k-st1"));
			var staleBuyer = new GamerFarm.Modules.CardBuyer(staleBot, staleMarket, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock) { ProofWait = static () => TimeSpan.Zero, SendGap = static () => TimeSpan.Zero };
			staleBot.AddModule(staleBuyer);
			await staleBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("unsure orders: one Steam left unsure for 8 hours is still asked about - and taken back when Steam says it closed with nothing bought (not counted as bought)",
				staleMarket.Checked.Contains("st1") && staleLedger.All.All(static e => e.Key != "k-st1"),
				string.Join(",", staleMarket.Checked) + " ; " + string.Join(",", staleLedger.All.Select(static e => $"{e.Key}:{e.Pending}")));

			// ── 14. "Stop buying at Steam level": every set held counts; the level not known buys nothing ──
			var noLevel = await Plan(Cfg(c => c.BuyStopAtLevel = 20), Market(), new GamerFarm.Modules.BuyLedger(State("buy-nolevel")));
			Check("stop at level: the Steam level couldn't be read - nothing is bought this look (said why)",
				(noLevel.Steps.Count == 0) && noLevel.Short && noLevel.Notes.Any(static n => n.Contains("Steam level couldn't be read", StringComparison.Ordinal)), string.Join("; ", noLevel.Notes));
			var twoSets = Market(started: false);
			twoSets.SteamLevel = (19, 2700);   // level 20 is 3,000 XP: three badge levels to go
			twoSets.Sets[950] = new(950, "Two Sets", ["950-A", "950-B", "950-C"], new Dictionary<string, int> { ["950-A"] = 5, ["950-B"] = 5, ["950-C"] = 5 });
			twoSets.Held[950] = new() { ["950-A"] = 2, ["950-B"] = 2, ["950-C"] = 2, };
			var counted = await Plan(Cfg(c => c.BuyStopAtLevel = 20), twoSets, new GamerFarm.Modules.BuyLedger(State("buy-count")));
			Check("stop at level: a game holding 2 whole sets counts 2 levels (not 1) - 3 to go, so 1 more is bought",
				(counted.Steps.Count == 1) && counted.Notes.Any(static n => n.Contains("1 more badge level(s) reach Steam level 20", StringComparison.Ordinal)),
				$"{counted.Steps.Count} ; {string.Join("; ", counted.Notes)}");

			// ── 15. what a purchase cost: never less than counted with the tax ──
			Check("paid: what Steam said it paid, or what was counted with the tax on the fee - whichever is more",
				(GamerFarm.Modules.CardBuyer.Paid(new GamerFarm.Modules.BuyAnswer(GamerFarm.Modules.BuyResult.Bought, 7), 8) == 8)
				&& (GamerFarm.Modules.CardBuyer.Paid(new GamerFarm.Modules.BuyAnswer(GamerFarm.Modules.BuyResult.Bought, 9), 8) == 9)
				&& (GamerFarm.Modules.CardBuyer.Paid(new GamerFarm.Modules.BuyAnswer(GamerFarm.Modules.BuyResult.Bought, 0), 8) == 8));

			// ── 16. a card asked for that Steam hasn't answered about isn't asked for again ──
			var pl = new GamerFarm.Modules.BuyLedger(State("buy-pending"));
			pl.Add(new(DateTime.UtcNow.AddHours(-1), 4, Cad, 900, "900-C5", true, "p1", "k-p1"));
			pl.Add(new(DateTime.UtcNow.AddHours(-1), 10, Cad, 601, "601-Y", true, null, "k-p2"));
			var pendingPlan = await Plan(Cfg(), Market(), pl);
			Check("pending: a card bought with no clear answer in the last day - its set isn't bought again meanwhile (a started badge or a whole set)",
				pendingPlan.Steps.All(static s => s.App is not (900 or 601)) && pendingPlan.Steps.Any(static s => s.App == 602)
				&& pendingPlan.Skipped.Any(static s => s.Contains("was asked for and Steam hasn't said yet", StringComparison.Ordinal)),
				string.Join("; ", pendingPlan.Skipped));

			// ── 17. a spend limit turned to "No limit" needs the preview and the go-ahead again ──
			var limBot = new GamerFarm.Core.Bot("m2l-" + Guid.NewGuid().ToString("N")[..8], Cfg(c => c.BuyDailyLimit = 1.5f));
			bots.Add(limBot);
			GamerFarm.Core.Switches.Set(limBot, GamerFarm.Core.Switches.Buy, true);
			bool stillOn = !GamerFarm.Core.Switches.Settle(limBot.Cfg, limBot.Name) && limBot.Cfg.BuyCards;
			limBot.Cfg.BuyDailyLimit = -1f;
			bool settled = GamerFarm.Core.Switches.Settle(limBot.Cfg, limBot.Name);
			bool offNow = !limBot.Cfg.BuyCards && !GamerFarm.Modules.BuyLedger.Of(limBot.Name).Ok;
			GamerFarm.Core.Switches.Set(limBot, GamerFarm.Core.Switches.Buy, true);   // turned on again through its preview, no limit shown
			bool keeps = !GamerFarm.Core.Switches.Settle(limBot.Cfg, limBot.Name) && limBot.Cfg.BuyCards;
			Check("no limit: a day's or week's limit turned to no limit turns buying off until it's turned on again through its preview - a go-ahead given with no limit stays",
				stillOn && settled && offNow && keeps, $"{stillOn} {settled} {offNow} {keeps}");

			// ── 18. money settings at their dollar defaults on a yen wallet ──
			var yen = GamerFarm.Core.MoneyDefaults.Check(new GamerFarm.Config.BotConfig(), 150);
			var tuned = GamerFarm.Core.MoneyDefaults.Check(new GamerFarm.Config.BotConfig { BuyDailyLimit = 300f }, 150);
			Check("currency: on a yen wallet each money setting still at its dollar default is said with about what it should be (1.50 a day -> about 225, a swap's 0.03 -> about 4.5)",
				(yen.Count == 5) && (yen.Single(static h => h.Setting == "BuyDailyLimit").Suggested == 225f) && (yen.Single(static h => h.Setting == "BuyWeeklyLimit").Suggested == 1200f)
				&& (yen.Single(static h => h.Setting == "CardSwapMaxLoss").Suggested == 4.5f) && tuned.All(static h => h.Setting != "BuyDailyLimit")
				&& (GamerFarm.Core.MoneyDefaults.Check(new GamerFarm.Config.BotConfig(), 1.38).Count == 0) && (GamerFarm.Core.MoneyDefaults.Check(new GamerFarm.Config.BotConfig(), null).Count == 0)
				&& GamerFarm.Core.MoneyDefaults.Line(yen[0], "JPY").ToEnglish().Contains("for JPY use about", StringComparison.Ordinal),
				string.Join(", ", yen.Select(static h => $"{h.Setting}={h.Suggested}")));
			int saidFirst = GamerFarm.Core.MoneyDefaults.Warn("m2yen", new GamerFarm.Config.BotConfig(), 8);
			int saidAgain = GamerFarm.Core.MoneyDefaults.Warn("m2yen", new GamerFarm.Config.BotConfig(), 8);
			Check("currency: said once for the wallet's money (not at every sign-in), and nothing is changed by itself; the buy limits, most per level and a swap's loss say what to use for yen",
				(saidFirst == 5) && (saidAgain == 0) && Src("src/GamerFarm/Core/Bot.cs").Contains("MoneyDefaults.Warn(Name, Cfg, (int) cb.Currency);", StringComparison.Ordinal)
				&& new[] { "BuyDailyLimit", "BuyWeeklyLimit", "BuyMaxLevelPrice", "CardSwapMaxLoss" }.All(static n => GamerFarm.Config.Settings.FindBot(n)!.Tooltip.Contains("for yen use about", StringComparison.Ordinal)),
				$"{saidFirst} {saidAgain}");

			// ── 19. the price limit's words: what can go above it, by the owner's choice ──
			string maxTip = GamerFarm.Config.Settings.FindBot("SpareMaxPrice")!.Tooltip, sellTip = GamerFarm.Config.Settings.FindBot("SellSetsForLevels")!.Tooltip;
			Check("tooltips: \"Never touch items worth more than\" and \"Sell a set instead of crafting it\" say plainly what can go above the limit, and that keep-list games are never touched",
				maxTip.Contains("cards sold for badge levels", StringComparison.Ordinal) && maxTip.Contains("cards from packs it makes to sell", StringComparison.Ordinal)
				&& maxTip.Contains("keep list are never touched", StringComparison.Ordinal) && sellTip.Contains("can go above \"Never touch items worth more than\"", StringComparison.Ordinal)
				&& sellTip.Contains("keep list are never touched", StringComparison.Ordinal));


			// ── the level-up line: once, with only money really spent ──
			string acct = "m2lv-" + Guid.NewGuid().ToString("N")[..6];
			DateTime l0 = DateTime.UtcNow.AddDays(-2);
			bool firstSeen = GamerFarm.Core.LevelUps.Seen(acct, GamerFarm.Core.LevelUps.LevelAndCost, 57, l0, Cad);
			var lvLedger = GamerFarm.Modules.BuyLedger.Of(acct);
			lvLedger.Add(new(l0.AddHours(1), 20, Cad, 4000, "4000-A"));
			lvLedger.Add(new(l0.AddHours(1), 26, Cad, 4000, "4000-B"));
			lvLedger.Add(new(l0.AddHours(1), 99, Cad, 4001, "4001-A"));   // bought for a badge not crafted yet: not counted
			lvLedger.Crafted(4000, l0.AddHours(2));
			GamerFarm.Log.Suppressed = false;
			long lvMark = GamerFarm.Log.Recent(1).LastOrDefault()?.Seq ?? 0;
			bool up = GamerFarm.Core.LevelUps.Seen(acct, GamerFarm.Core.LevelUps.LevelAndCost, 58, l0.AddHours(3), Cad);
			bool again = GamerFarm.Core.LevelUps.Seen(acct, GamerFarm.Core.LevelUps.LevelAndCost, 58, l0.AddHours(4), Cad);
			List<string> lvLines = [.. GamerFarm.Log.Recent(200).Where(e => (e.Seq > lvMark) && (e.Source == acct)).Select(static e => $"{e.Level} {e.Said.ToEnglish()}")];
			GamerFarm.Log.Suppressed = true;
			Check("level-up line: the first level seen is only noted; up one - one GOOD line with what the cards bought for the crafted badge cost (0.46), never said twice",
				!firstSeen && up && !again && (lvLines.Count == 1) && (lvLines[0] == "GOOD Steam level 58 (+1) · this level cost 0.46 CAD")
				&& (GamerFarm.Core.LevelUps.Last(acct)?.Level == 58),
				string.Join(" / ", lvLines));
			Check("level-up line: several levels at once say what they cost together; the level only; off says nothing (still noted, so never said later)",
				(GamerFarm.Core.LevelUps.Line(60, 3, 142, Cad, GamerFarm.Core.LevelUps.LevelAndCost).ToEnglish() == "Steam level 60 (+3) · 1.42 CAD for 3 levels")
				&& (GamerFarm.Core.LevelUps.Line(60, 3, 142, Cad, GamerFarm.Core.LevelUps.LevelOnly).ToEnglish() == "Steam level 60 (+3)")
				&& !GamerFarm.Core.LevelUps.Seen(acct, GamerFarm.Core.LevelUps.Off, 59, DateTime.UtcNow, Cad) && (GamerFarm.Core.LevelUps.Last(acct)?.Level == 59)
				&& (GamerFarm.Core.LevelUps.CostSince(lvLedger, l0) == (46, Cad)));
			var lvDef = GamerFarm.Config.Settings.FindBot("LevelUpLine");
			Check("level-up line: \"Level-up line shows\" - basic, under Badges, level and cost by default, copied with the other cosmetic settings; said by the badge reads and after crafting",
				(lvDef is { Advanced: false, Section: GamerFarm.Config.Settings.SecBadges, Kind: GamerFarm.Config.SettingKind.Choice }) && (new GamerFarm.Config.BotConfig().LevelUpLine == 3)
				&& GamerFarm.Core.SettingsCopy.CopiedAcross.Contains("LevelUpLine")
				&& Src("src/GamerFarm/Core/LevelPlanner.cs").Contains("LevelUps.Seen(bot, state.Level);", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Modules/BadgeCraft.cs").Contains("LevelUps.Seen(Bot, (int) level);", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Core/LevelUps.cs").Contains("account, Topic.Cards);", StringComparison.Ordinal));

			// ── level goals: an estimate at once from known prices, then buying exactly those levels ──
			foreach (string h in new[] { "g1", "g2", "g3" }) {
				GamerFarm.Core.WalletRate.Observe(Cad, h, 100, 100, DateTime.UtcNow);
			}
			var goalFinder = await Finder(4, [6, 7, 8, 13]);   // sets of 0.30, 0.35, 0.40, 0.65, all checked
			goalFinder.Market.SteamLevel = (19, 2850);   // level 20 is 3,000 XP: 2 badge levels to go
			var goalBot = new GamerFarm.Core.Bot("m2g-" + Guid.NewGuid().ToString("N")[..8], Cfg(c => { c.BuyDailyLimit = 0.10f; c.BuyWeeklyLimit = 0.10f; }));
			bots.Add(goalBot);
			var goalBuyer = new GamerFarm.Modules.CardBuyer(goalBot, goalFinder.Market, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock) {
				ProofWait = static () => TimeSpan.Zero, SendGap = static () => TimeSpan.Zero, Finder = goalFinder.Finder };
			goalBot.AddModule(goalBuyer);
			var est = await goalBuyer.GoalPreviewAsync(20, CancellationToken.None);
			Check("levelup estimate: at once from what's known - the set finder's sets, no card price asked - 2 levels for 0.65, a day or less",
				(est.Problem.Length == 0) && (est.Needed == 2) && est.Costs.SequenceEqual([30L, 35L]) && (est.Total == 65) && (est.Known == 0) && (est.Missing == 0)
				&& (goalFinder.Market.Reads == 0) && (est.Days <= 1),
				$"{est.Problem} {est.Needed} {string.Join(",", est.Costs)} reads {goalFinder.Market.Reads}");
			string estSaid = GamerFarm.Commands.LevelGoalSaid(goalBot.Name, est with { Costs = [30L], Known = 1 }, askYes: true);
			Check("levelup estimate: says how many levels known prices cover, how many more need prices, about what at today's rate - and how to start it",
				estSaid.Contains("1 more need prices the set finder hasn't checked yet - about", StringComparison.Ordinal) && estSaid.Contains("1 from known prices", StringComparison.Ordinal)
				&& estSaid.Contains($"'levelup {goalBot.Name} 20 buy yes' starts it", StringComparison.Ordinal), estSaid);
			// Live on kylro (1.8.9): nothing priced in its money - "23 more need prices ... about 0.00 CAD at today's rate" read as free.
			string noRate = GamerFarm.Commands.LevelGoalSaid(goalBot.Name, est with { Costs = [30L], Known = 1, Usual = 0 }, askYes: true);
			Check("levelup estimate: with no usual price known the levels still to price get no figure, never 'about 0.00'",
				noRate.Contains("1 more need prices the set finder hasn't checked yet - what they cost isn't known yet.", StringComparison.Ordinal)
				&& !noRate.Contains("about 0.00", StringComparison.Ordinal), noRate);
			string? off = goalBuyer.StartGoal(est);
			GamerFarm.Core.Switches.Set(goalBot, GamerFarm.Core.Switches.Buy, true);
			string? started = goalBuyer.StartGoal(est);
			var goalSaved = GamerFarm.Modules.BuyLedger.Of(goalBot.Name).Goal;
			Check("level goal: needs buying's go-ahead; started, it's kept (never over the total shown and a tenth)",
				(off != null) && (started == null) && goalSaved is { Target: 20, Levels: 2, Total: 65, Budget: 71 }, $"{off} / {started}");
			await goalBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			string goalStatus = GamerFarm.Commands.BuyingState(goalBot);
			Check("level goal: a look buys those 2 cheapest levels from the goal's own budget (the day's 0.10 limit doesn't hold it back), and 'buy' shows its progress",
				(goalFinder.Market.Bought.Count == 10) && (goalFinder.Market.Bought.Sum(static b => b.Price) == 65) && goalStatus.Contains("level goal 20: 0 of 2 levels, 0.65 of 0.65 CAD", StringComparison.Ordinal),
				$"{goalFinder.Market.Bought.Count} {goalFinder.Market.Bought.Sum(static b => b.Price)} / {goalStatus}");
			goalFinder.Market.SteamLevel = (20, 3000);
			await goalBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("level goal: at the level, it ends by itself; 'levelup <account> stop' ends one too",
				(GamerFarm.Modules.BuyLedger.Of(goalBot.Name).Goal == null) && !goalBuyer.StopGoal() && (goalFinder.Market.Bought.Count == 10)
				&& GamerFarm.Commands.SteamChatRefusesAnswer(new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig()), "levelup someone 70 buy yes")
				&& !GamerFarm.Commands.SteamChatRefusesAnswer(new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig()), "levelup someone 70 buy"));
			GamerFarm.Core.WalletRate.Reset();

			// ── a set checked by one search of its game before it's started, each card still priced right before it's bought ──
			foreach (string h in new[] { "s1", "s2", "s3" }) {
				GamerFarm.Core.WalletRate.Observe(Cad, h, 100, 100, DateTime.UtcNow);
			}
			var sm = Market(started: false);
			sm.Searches[601] = new() { ["601-X"] = 10, ["601-Y"] = 25, ["601-Z"] = 10 };
			var sBot = new GamerFarm.Core.Bot("m2s-" + Guid.NewGuid().ToString("N")[..8], Cfg(c => { c.BuyDailyLimit = 0.30f; c.BuyWeeklyLimit = 0.30f; }));
			bots.Add(sBot);
			GamerFarm.Core.Switches.Set(sBot, GamerFarm.Core.Switches.Buy, true);
			var sBuyer = new GamerFarm.Modules.CardBuyer(sBot, sm, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock) {
				ProofWait = static () => TimeSpan.Zero, SendGap = static () => TimeSpan.Zero, Finder = NoFinder() };
			sBot.AddModule(sBuyer);
			var moved = await sBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			sm.Searches[601]["601-Y"] = 10;
			int readsBefore = sm.Reads;
			var bought = await sBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("set check: one search of the game before a set is started - a card dearer now and the set waits; all still cheap, only each card's own check right before it's bought (3 reads, not 6)",
				(sm.SearchCount == 2) && moved.Problem.Contains("the price of Y moved", StringComparison.Ordinal) && (bought.Bought.Count == 3) && (sm.Reads - readsBefore == 3)
				&& GamerFarm.Modules.CardBuyer.StillCheap(10, 10, 1.0) && GamerFarm.Modules.CardBuyer.StillCheap(11, 10, 1.0) && !GamerFarm.Modules.CardBuyer.StillCheap(12, 10, 1.0)
				&& !GamerFarm.Modules.CardBuyer.StillCheap(0, 10, 1.0),
				$"{sm.SearchCount} searches · {moved.Problem} · bought {bought.Bought.Count} · {sm.Reads - readsBefore} reads · {bought.Problem}");
			GamerFarm.Core.WalletRate.Reset();
		} finally {
			foreach (GamerFarm.Core.Bot b in bots) {
				await b.DisposeAsync();
			}
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Core.SparePrices.Reset();
			GamerFarm.Core.WalletRate.Reset();
			GamerFarm.Modules.DearCards.ForgetWeighed();
			GamerFarm.Modules.GemsChoice.ForgetCosts();
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}

		static bool Check2(Func<bool> f) => f();
	}
}
// ── 1.8.2 "Show in the app's log": which kinds of line the window and the dashboard show - the log file keeps every one ──
static class LogShowChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");
		const string Doing = GamerFarm.Core.LogShow.Doing, Drops = GamerFarm.Core.LogShow.Drops, Badges = GamerFarm.Core.LogShow.Badges,
			Buying = GamerFarm.Core.LogShow.Buying, Selling = GamerFarm.Core.LogShow.Selling, Trades = GamerFarm.Core.LogShow.Trades,
			Comments = GamerFarm.Core.LogShow.Comments, Achievements = GamerFarm.Core.LogShow.Achievements, Free = GamerFarm.Core.LogShow.Free,
			Answers = GamerFarm.Core.LogShow.Answers, App = GamerFarm.Core.LogShow.App;
		GamerFarm.Log.Entry Line(string level, string source, GamerFarm.Core.Said said, string? kind = null, string? show = null, long seq = 1) =>
			new(seq, DateTime.Now, level, source, said, kind, show);

		// ── the kind of real lines, from a day of the owner's log (2026-10-19) ──
		(string Source, string Text, string? Kind)[] real = [
			("new", "grinding Portal · 41m left", Doing), ("new", "asleep · 7 games · up 13:37", Doing), ("new", "settling in · 11m to go · 55m today", Doing),
			("new", "signed in", Doing), ("new", "idling 💀nocat.lol/gamerfarm💀 +8", Doing), ("new", "you're on this account · waiting until you're done", Doing),
			("new", "no cards left · idling your games · 5,226h banked", Drops), ("new", "going for SOS OPS!: 0 of 3 card drop(s)", Drops),
			("new", "card dropped in SOS OPS! - 2 left · ~2h01m in all", Drops), ("new", "SOS OPS! first: 3 card drop(s), in normal sittings", Drops),
			("new", "Destiny Warriors set complete - badge crafting makes it level 1", Badges), ("new", "crafted 2 badge(s) - Steam level up", Badges),
			("new", "UBERMOSH:OMEGA: crafted · only 3 sets are weighed a look", Badges),
			("new", "bought Zane (Destiny Warriors) · 0.10 CAD", Buying), ("new", "bought 3 card(s) · 0.27 CAD · 1 set(s) to craft", Buying),
			("new", "would buy 7 of 8 cards for Dota 2 for 0.28 CAD - level 0 to 1, about 357 XP per 1.00", Buying),
			("new", "wallet 5.45 CAD · 0.00 CAD of 2.50 CAD spent today · 0.00 CAD of 2.75 CAD this week - 2.50 CAD can be spent now", Buying),
			("new", "that's enough prices for one look - the rest waits for the next one", Buying),
			("new", "listed Arena (BitMaster) for 0.03 CAD · you get 0.01 CAD", Selling), ("new", "Room (Epsilon corp.) → 10 gems", Selling),
			("new", "Madrobot (Profile Background) is on the market · 0.03 CAD", Selling), ("new", "spare: 23 → gems, 5 to sell · today 0/80", Selling),
			("new", "sold Sack of Gems (Steam) for 0.93 CAD · you got 0.81 CAD", Selling),
			("new", "commented on flameY and credited (7/10 today)", Comments), ("new", "new comment from 14 l.e.t: \"cracked\"", Comments),
			("new", "rep4rep 10/10 · next ~14:37", Comments), ("new", "Witchita invited you to play ARC Raiders", Comments),
			("new", "🏆 Camera Shy · Portal · 11/15", Achievements), ("new", "achievements: 716 games to hunt", Achievements),
			("new", "achievements: Portal for 1h20m · 9/15", Achievements),
			("new", "  Crusher 0.07 CAD, ED Tank2 0.08 CAD, TMP Unit 0.07 CAD", Answers), ("telegram", "> /status", Answers),
			("gamer.farm", "update in 10s", App), ("gamer.farm", "installing 1.8.2", App), ("discord", "Discord: presence off", App),
			("report", "◈ new: 81h played · 9 comments", App), ("new", "settings saved from the dashboard", App),
			("new", "something nobody has written a rule for", null)];
		string[] wrong = [.. real.Where(r => GamerFarm.Core.LogShow.KindOf(new GamerFarm.Core.Said(r.Text), r.Source) != r.Kind)
			.Select(r => $"{r.Text} = {GamerFarm.Core.LogShow.KindOf(new GamerFarm.Core.Said(r.Text), r.Source) ?? "none"}, not {r.Kind ?? "none"}")];
		Check("log show: a day's real lines each get their kind - what it's doing, drops, badges, buying, selling, comments, achievements, answers, app",
			wrong.Length == 0, string.Join(" | ", wrong));

		// ── by the sentence as written, so a value can't change the kind ──
		GamerFarm.Core.Said boughtTrade = new("bought {0} ({1}) · {2}", "Trade Offer", "Trade Simulator", "0.10 CAD");
		GamerFarm.Core.Said parts = new("{0} · {1}", new GamerFarm.Core.Said("grinding {0}", "Portal"), "41m left");
		Check("log show: sorted by the sentence as written - a game called \"Trade Simulator\" bought is buying; a line of parts by what it says filled in",
			(GamerFarm.Core.LogShow.KindOf(boughtTrade, "new") == Buying) && (GamerFarm.Core.LogShow.KindOf(parts, "new") == Doing)
			&& (GamerFarm.Core.LogShow.KindOf(new GamerFarm.Core.Said(GamerFarm.Core.LogStack.GemsLine, "Room", "Epsilon corp.", "10"), "new") == Selling));
		Check("log show: what a line was written as comes first - the status line is what it's doing (even about drops), a trade is a trade, an answer an answer",
			(GamerFarm.Core.LogShow.KindOf(Line("INFO", "new", new GamerFarm.Core.Said("farming cards on {0} · {1} of {2} card drop(s)", "SOS OPS!", 0, 2), kind: GamerFarm.Core.LogStack.Heartbeat)) == Doing)
			&& (GamerFarm.Core.LogShow.KindOf(Line("INFO", "new", new GamerFarm.Core.Said("anything at all"), show: Trades)) == Trades)
			&& (GamerFarm.Core.LogShow.KindOf(Line("INFO", "new", new GamerFarm.Core.Said("bought {0} ({1}) · {2}", "a", "b", "c"), show: Answers)) == Answers));
		Check("log show: a line no rule knows falls back on its notification topic, then where it came from - gamer.farm, the chats and the report are app messages",
			(GamerFarm.Core.LogShow.KindOf(new GamerFarm.Core.Said("a brand-new reward line"), "new", GamerFarm.Topic.FreeStuff) == Free)
			&& (GamerFarm.Core.LogShow.KindOf(new GamerFarm.Core.Said("a brand-new line"), "gamer.farm") == App)
			// 2.0.0: log files from before the rename name the app nocat.farm
			&& (GamerFarm.Core.LogShow.KindOf(new GamerFarm.Core.Said("a brand-new line"), "nocat.farm") == App)
			&& (GamerFarm.Core.LogShow.KindOf(new GamerFarm.Core.Said("a brand-new line"), "new") == null));

		// ── the filter: all on to begin with; off hides that kind only; warnings, errors, the window's own lines and unknown lines always show ──
		var on = new GamerFarm.Config.GlobalConfig();
		var buyingOff = new GamerFarm.Config.GlobalConfig { LogShowBuying = false };
		var allOff = new GamerFarm.Config.GlobalConfig();
		foreach (string k in GamerFarm.Core.LogShow.All) {
			typeof(GamerFarm.Config.GlobalConfig).GetProperty(k)!.SetValue(allOff, false);
		}
		GamerFarm.Log.Entry bought = Line("GOOD", "new", new GamerFarm.Core.Said("bought {0} ({1}) · {2}", "Zane", "Destiny Warriors", "0.10 CAD"));
		GamerFarm.Log.Entry listed = Line("INFO", "new", new GamerFarm.Core.Said("listed {0} item(s) · {1} if they all sell", 3, "0.09 CAD"));
		Check("log show: every chip is on to begin with - nothing is hidden until one is turned off",
			GamerFarm.Core.LogShow.All.All(k => GamerFarm.Core.LogShow.IsOn(on, k)) && GamerFarm.Core.LogShow.Shows(bought, on) && (GamerFarm.Core.LogShow.Off(on).Length == 0));
		Check("log show: buying off hides buying lines only; on again, they show",
			!GamerFarm.Core.LogShow.Shows(bought, buyingOff) && GamerFarm.Core.LogShow.Shows(listed, buyingOff) && GamerFarm.Core.LogShow.Shows(bought, on)
			&& (GamerFarm.Core.LogShow.Off(buyingOff) == Buying));
		Check("log show: warnings and errors always show, every chip off or not",
			GamerFarm.Core.LogShow.Shows(Line("WARN", "new", new GamerFarm.Core.Said("bought {0} ({1}) · {2}", "a", "b", "c")), allOff)
			&& GamerFarm.Core.LogShow.Shows(Line("ERROR", "new", new GamerFarm.Core.Said("listed {0} item(s) · {1} if they all sell", 1, "x")), allOff));
		Check("log show: with every chip off, a line of no known kind and the window's own lines (what you typed, its answer) still show",
			GamerFarm.Core.LogShow.Shows(Line("INFO", "new", new GamerFarm.Core.Said("something nobody has written a rule for")), allOff)
			&& GamerFarm.Core.LogShow.Shows(Line("INFO", "you", new GamerFarm.Core.Said("> buy preview new"), seq: 0), allOff)
			&& GamerFarm.Core.LogShow.Shows(Line("INFO", "", new GamerFarm.Core.Said("  bought nothing yet"), seq: 0), allOff));

		// ── the log file and the ring keep everything, whatever the chips say ──
		string root = Path.Combine(Path.GetTempPath(), "nf-logshow-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(root);
		GamerFarm.Config.GlobalConfig liveBefore = GamerFarm.Config.Live.Global;
		bool wasSuppressed = GamerFarm.Log.Suppressed;

		try {
			GamerFarm.Log.Suppressed = true;
			GamerFarm.Config.Live.Global = allOff;
			GamerFarm.Log.Configure(fileLogging: true, debug: false, root, retentionDays: 14);
			string tag = "ls" + Guid.NewGuid().ToString("N")[..6];
			GamerFarm.Log.Good(new GamerFarm.Core.Said("bought {0} ({1}) · {2}", "Zane", tag, "0.10 CAD"), tag);
			GamerFarm.Log.Answer($"  {tag} an answer that came later", tag);
			GamerFarm.Log.Trade(new GamerFarm.Core.Said("declined offer {0} from {1}", 123, tag), tag);
			GamerFarm.Log.Configure(fileLogging: false, debug: false, root);
			string file = Path.Combine(root, "logs", $"gamerFarm-{DateTime.Now:yyyy-MM-dd}.log");
			string[] lines = File.Exists(file) ? File.ReadAllLines(file) : [];
			GamerFarm.Log.Entry[] mine = [.. GamerFarm.Log.Recent(1000).Where(e => e.Source == tag)];
			Check("log show: with every chip off the log file still gets every line, and the dashboard's feed still has them (each with its kind)",
				(lines.Count(l => l.Contains($"|{tag}|", StringComparison.Ordinal)) == 3) && (mine.Length == 3)
				&& (mine[0].Show == null) && (GamerFarm.Core.LogShow.KindOf(mine[0]) == Buying) && (mine[1].Show == Answers) && (mine[2].Show == Trades)
				&& mine.All(e => !GamerFarm.Core.LogShow.Shows(e)),
				string.Join(" / ", lines));

			// ── the window: the chips take effect without a restart - off takes the lines away, on brings them back ──
			if (OperatingSystem.IsWindows()) {
				GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig();
				var window = new GamerFarm.Windows.MainWindow(new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig()), static () => "", static () => { });
				FieldInfo rowsField = typeof(GamerFarm.Windows.MainWindow).GetField("_rows", BindingFlags.NonPublic | BindingFlags.Instance)!;
				MethodInfo follow = typeof(GamerFarm.Windows.MainWindow).GetMethod("FollowChips", BindingFlags.NonPublic | BindingFlags.Instance)!;
				string[] Shown() {
					follow.Invoke(window, null);
					return [.. GamerFarm.Core.LogStack.Shown((List<GamerFarm.Core.LogStack.Row>) rowsField.GetValue(window)!).Select(static r => r.Entry.Said.English)];
				}
				window.Append(bought with { Seq = 10 });
				window.Append(listed with { Seq = 11 });
				window.Append(Line("WARN", "new", new GamerFarm.Core.Said("bought {0} ({1}) · {2}", "x", "y", "z"), seq: 12));
				int allShown = Shown().Length;
				GamerFarm.Config.Live.Global = buyingOff;
				string[] hidden = Shown();
				GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig();
				int back = Shown().Length;
				Check("log show: the window follows the chips at once - buying off takes its line away (the warning stays), on again brings it back",
					(allShown == 3) && (hidden.Length == 2) && hidden.Contains("listed {0} item(s) · {1} if they all sell") && (back == 3),
					$"{allShown} / {string.Join(", ", hidden)} / {back}");
			}
		} finally {
			GamerFarm.Config.Live.Global = liveBefore;
			GamerFarm.Log.Configure(fileLogging: false, debug: false, root);
			GamerFarm.Log.Suppressed = wasSuppressed;
			TestTemp.Gone(root);
		}

		// ── the setting, the page, the window and the dashboard ──
		Check("log show: one global switch per kind, all on by default, drawn as one row of chips \"Show in the app's log\" under Logging",
			GamerFarm.Core.LogShow.All.All(k => GamerFarm.Config.Settings.FindGlobal(k) is { Kind: GamerFarm.Config.SettingKind.Bool, Part: "Logging" })
			&& GamerFarm.Config.Settings.ChipRows["Show in the app's log"].SequenceEqual(GamerFarm.Core.LogShow.All) && (GamerFarm.Core.LogShow.All.Length == 11));
		string app = Src("src/GamerFarm/wwwroot/app.js"), web = Src("src/GamerFarm/Web/WebHost.cs"), win = Src("src/GamerFarm/Windows/MainWindow.cs");
		Check("log show: the dashboard gets each line's kind and hides it while its chip is off (Copy keeps everything); the window and a saved change redraw at once",
			web.Contains("Show = e.Level is \"WARN\" or \"ERROR\" ? null : LogShow.KindOf(e)", StringComparison.Ordinal)
			&& app.Contains("const kept = logLines.filter(logChipShows);", StringComparison.Ordinal) && app.Contains("return !l.Show || g[l.Show] !== false;", StringComparison.Ordinal)
			&& app.Contains("copyText(logLines.map(", StringComparison.Ordinal)
			&& win.Contains("FollowChips();\n\t\t\tList<(Core.LogStack.Row Row, Log.Entry Entry, int Depth, bool Head)> shown", StringComparison.Ordinal)
			&& Src("src/GamerFarm/Commands.cs").Contains("case Core.LogShow.Doing or Core.LogShow.Drops", StringComparison.Ordinal)
			&& !Src("src/GamerFarm/Windows/MiniLayout.cs").Contains("LogShow", StringComparison.Ordinal));
		Check("log show: an answer to a command that comes later is written as an answer - still INFO, still in the file",
			Src("src/GamerFarm/Commands.cs").Contains("Log.Answer(MaskedReply(job.What, Unnamed(line, name), typed), source);", StringComparison.Ordinal)
			&& Src("src/GamerFarm/Log.cs").Contains("public static void Answer(string text, string source) => Write(\"INFO\"", StringComparison.Ordinal));

		// ── which of the INFO/GOOD sentences in the source have a kind - the ones that don't are listed, to map if they get frequent ──
		System.Text.RegularExpressions.Regex call = new(@"Log\.(Info|Good|Status|Reward|Earned|Event|Trade|Answer)\(");
		System.Text.RegularExpressions.Regex first = new(@"^\s*(?:new(?: GamerFarm\.Core\.Said| Core\.Said| Said)?\(\s*)?""((?:[^""\\]|\\.)*)""");
		List<string> mapped = [], unmapped = [];
		foreach (string path in Directory.EnumerateFiles(Path.Combine(repo, "src", "GamerFarm"), "*.cs", SearchOption.AllDirectories)) {
			string text = File.ReadAllText(path);
			foreach (System.Text.RegularExpressions.Match m in call.Matches(text)) {
				int from = m.Index + m.Length;
				System.Text.RegularExpressions.Match lit = first.Match(text.Substring(from, Math.Min(400, text.Length - from)));
				if (!lit.Success || (lit.Groups[1].Value.Trim().Length == 0)) {
					continue;
				}
				string english = lit.Groups[1].Value.Replace("\\\"", "\"", StringComparison.Ordinal);
				bool known = (m.Groups[1].Value is "Trade" or "Answer" or "Status") || (GamerFarm.Core.LogShow.OfSentence(english) != null);
				(known ? mapped : unmapped).Add($"{Path.GetFileName(path)}: {english}");
			}
		}
		double share = mapped.Count / (double) Math.Max(1, mapped.Count + unmapped.Count);
		Console.WriteLine($"log show: {mapped.Count} of {mapped.Count + unmapped.Count} INFO/GOOD sentences in the source have a kind ({share:P0}); without one (they always show):");
		foreach (string u in unmapped.Distinct()) {
			Console.WriteLine("    " + u);
		}
		Check("log show: nearly every INFO/GOOD sentence in the source has a kind (the rest always show)", share >= 0.9, $"{share:P0}, {unmapped.Count} without");

		// With GAMERFARM_LOGSHOW_SAMPLE pointing at a real log file: how many of its INFO/GOOD lines got a kind.
		if (Environment.GetEnvironmentVariable("GAMERFARM_LOGSHOW_SAMPLE") is { Length: > 0 } sample && File.Exists(sample)) {
			int total = 0, kinded = 0;
			Dictionary<string, int> byKind = [];
			Dictionary<string, int> none = [];
			foreach (string l in File.ReadLines(sample)) {
				string[] p = l.Split('|', 4);
				if ((p.Length < 4) || p[1] is not ("INFO" or "GOOD") || (p[2] == "command")) {
					continue;
				}
				total++;
				string? kind = GamerFarm.Core.LogShow.KindOf(new GamerFarm.Core.Said(p[3]), p[2]);
				if (kind != null) {
					kinded++;
					byKind[kind] = byKind.GetValueOrDefault(kind) + 1;
				} else {
					string shape = System.Text.RegularExpressions.Regex.Replace(p[3], @"\d+", "N");
					none[shape] = none.GetValueOrDefault(shape) + 1;
				}
			}
			Console.WriteLine($"log show sample: {kinded} of {total} INFO/GOOD lines got a kind ({kinded / (double) Math.Max(1, total):P1}) - "
				+ string.Join(", ", byKind.OrderByDescending(static k => k.Value).Select(static k => $"{k.Key} {k.Value}")));
			foreach (KeyValuePair<string, int> n in none.OrderByDescending(static n => n.Value).Take(40)) {
				Console.WriteLine($"    {n.Value} × {n.Key}");
			}
		}

		await Task.CompletedTask;
	}
}

static class LockedSpareChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-locked-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;

		try {
			DateTime now = new(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);
			DateTime ends = new(2026, 10, 26, 7, 0, 0, DateTimeKind.Utc);
			const uint G = 570;   // a Dota 2 background from a badge, like the owner's

			// A background: tradable, locked until 2026-10-26, or never tradable. Turns into gems (type 3) unless gooType 0.
			GamerFarm.Core.SpareItem Bg(ulong id, bool tradable = true, DateTime? after = null, string name = "Uncommon Sky", int gooType = 3) =>
				new(id, G, GamerFarm.Core.SpareKind.Background, $"{G}-{name}", name, tradable, tradable, 1, gooType, 0, tradable ? null : after);

			// Prices a minute old, a sack of gems at 300 (40 gems = 12 cents), everything in a month ago.
			GamerFarm.Core.SparePlan Plan(List<GamerFarm.Core.SpareItem> items, GamerFarm.Core.SpareRules rules, int? cents, int? gems = 40) =>
				GamerFarm.Core.Spare.Plan(new GamerFarm.Core.SpareInput {
					Items = items,
					Badges = new GamerFarm.Core.SpareBadges([], []),
					Rules = rules,
					Received = _ => now.AddDays(-30),
					Price = _ => cents is int c ? new GamerFarm.Core.MarketPrice(c, now.AddMinutes(-1), c, 20) : null,
					Sack = new GamerFarm.Core.MarketPrice(300, now.AddMinutes(-1)),
					GemValue = _ => gems,
					Now = now
				});

			GamerFarm.Core.SpareDecision Of(GamerFarm.Core.SparePlan p, ulong id) => p.Decisions.Single(d => d.Item.AssetId == id);
			string All(GamerFarm.Core.SparePlan p) => string.Join(" | ", p.Decisions.Select(static d => $"{d.Item.AssetId}:{d.Verdict}:{d.Why.ToEnglish()}"));
			var rules = new GamerFarm.Core.SpareRules { On = true };

			// ── reading the lock's end from the inventory
			DateTime? Ends(string json) {
				using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(json);
				return GamerFarm.Core.Spare.LockEnds(doc.RootElement);
			}

			Check("locked: the end read from cache_expiration, a [date] tag, \"Tradable After: 2026-10-26\" and Steam's long form",
				Ends("""{"cache_expiration":"2026-10-26T07:00:00Z"}""") == ends
				&& Ends("""{"owner_descriptions":[{"type":"html","value":" "},{"type":"html","value":"Tradable/Marketable After [date]1792998000[/date]"}]}""") == DateTimeOffset.FromUnixTimeSeconds(1792998000).UtcDateTime
				&& Ends("""{"owner_descriptions":[{"type":"html","value":"Tradable After: 2026-10-26"}]}""") == new DateTime(2026, 10, 26, 0, 0, 0, DateTimeKind.Utc)
				&& Ends("""{"owner_descriptions":[{"type":"html","value":"Tradable After: Oct 26, 2026 (7:00:00) GMT"}]}""") == ends,
				$"{Ends("""{"owner_descriptions":[{"type":"html","value":"Tradable After: Oct 26, 2026 (7:00:00) GMT"}]}""")}");
			Check("locked: a lock line whose date can't be read still ends (never taken for a lock for good); no line at all - for good",
				Ends("""{"owner_descriptions":[{"type":"html","value":"Tradable After: soon-ish"}]}""") == DateTime.MaxValue
				&& Ends("""{"owner_descriptions":[{"type":"html","value":"Crafted by you"}]}""") == null && Ends("""{"name":"x"}""") == null);

			GamerFarm.Core.InventoryContents inv = new() { Complete = true };
			using (System.Text.Json.JsonDocument a = System.Text.Json.JsonDocument.Parse("""[{"assetid":"10","classid":"1","instanceid":"0","amount":"1"},{"assetid":"11","classid":"2","instanceid":"0","amount":"1"},{"assetid":"12","classid":"3","instanceid":"0","amount":"1"}]"""),
				d = System.Text.Json.JsonDocument.Parse("""
					[{"classid":"1","instanceid":"0","market_fee_app":"570","market_hash_name":"570-Uncommon Sky","name":"Uncommon Sky","type":"Dota 2 Uncommon Profile Background","tradable":0,"marketable":0,
					  "owner_descriptions":[{"type":"html","value":"Tradable After: 2026-10-26"}],"tags":[{"category":"item_class","internal_name":"item_class_3"}]},
					 {"classid":"2","instanceid":"0","market_fee_app":"570","market_hash_name":"570-Uncommon Sky","name":"Uncommon Sky","type":"Dota 2 Uncommon Profile Background","tradable":0,"marketable":0,
					  "tags":[{"category":"item_class","internal_name":"item_class_3"}]},
					 {"classid":"3","instanceid":"0","market_fee_app":"570","market_hash_name":"570-Uncommon Sky","name":"Uncommon Sky","type":"Dota 2 Uncommon Profile Background","tradable":1,"marketable":1,
					  "cache_expiration":"2026-10-26T07:00:00Z","tags":[{"category":"item_class","internal_name":"item_class_3"}]}]
					""")) {
				inv.Assets.AddRange(a.RootElement.EnumerateArray().Select(static e => e.Clone()));
				foreach (System.Text.Json.JsonElement e in d.RootElement.EnumerateArray()) {
					inv.Descriptions[GamerFarm.Core.InventoryContents.KeyOf(e)] = e.Clone();
				}
			}

			List<GamerFarm.Core.SpareItem> read = GamerFarm.Core.Spare.Read(inv);
			Check("locked: the inventory reader gives a locked item its date, a never-tradable one none, a tradable one none (whatever else it says)",
				read.Count == 3 && read[0] is { LockedForNow: true, LockedForGood: false, Sellable: true } && read[0].TradableAfter == new DateTime(2026, 10, 26, 0, 0, 0, DateTimeKind.Utc)
				&& read[1] is { LockedForNow: false, LockedForGood: true, Sellable: false, TradableAfter: null } && read[2] is { Tradable: true, TradableAfter: null, LockedForNow: false },
				string.Join(" | ", read.Select(static i => $"{i.AssetId}:{i.Tradable}:{i.TradableAfter}")));

			// ── locked for now: gems now when they're worth more, else kept until it can be sold
			var gemsWin = Plan([Bg(10, false, ends), Bg(11, false, ends)], rules, 3);
			Check("locked for now: its gems worth more than selling pays - kept until the lock ends, so the gems are tradable (PR #21)",
				Of(gemsWin, 10).Verdict == GamerFarm.Core.SpareVerdict.Keep && Of(gemsWin, 10).GemValue == 40 && Of(gemsWin, 10).Item.LockedForNow
				&& Of(gemsWin, 10).Why.ToEnglish() == "kept until 2026-10-26 - its gems can be traded then"
				&& Of(gemsWin, 11).Verdict == GamerFarm.Core.SpareVerdict.NotSpare && gemsWin.Actions.Count == 0, All(gemsWin));
			var sellWins = Plan([Bg(10, false, ends), Bg(11, false, ends)], rules, 20, 10);
			Check("locked for now: selling pays more - kept, with the date it can be sold, and weighed again then",
				Of(sellWins, 10).Verdict == GamerFarm.Core.SpareVerdict.Keep && Of(sellWins, 10).Why.ToEnglish() == "kept until 2026-10-26 - selling pays more" && sellWins.Actions.Count == 0,
				All(sellWins));
			var unlocked = Plan([Bg(10), Bg(11)], rules, 20, 10);
			Check("locked for now: the same item once tradable - sold", unlocked.Actions.Single().Verdict == GamerFarm.Core.SpareVerdict.Sell, All(unlocked));
			var noDate = Plan([Bg(10, false, DateTime.MaxValue), Bg(11, false, DateTime.MaxValue)], rules, 20, 10);
			Check("locked for now, its date unreadable: kept - \"until it can be traded\"",
				Of(noDate, 10).Verdict == GamerFarm.Core.SpareVerdict.Keep && Of(noDate, 10).Why.ToEnglish() == "kept until it can be traded - selling pays more", All(noDate));
			var noPrice = Plan([Bg(10, false, ends), Bg(11, false, ends)], rules, null);
			Check("locked for now, no price known: kept until it has one (never gems on a guess)",
				Of(noPrice, 10).Verdict == GamerFarm.Core.SpareVerdict.Unpriced && noPrice.Actions.Count == 0, All(noPrice));
			var noGemValue = Plan([Bg(10, false, ends), Bg(11, false, ends)], rules, 3, null);
			Check("locked for now, its gem value unknown: kept", noGemValue.Actions.Count == 0, All(noGemValue));
			var overLimit = Plan([Bg(10, false, ends), Bg(11, false, ends)], rules, 30, 400);
			Check("locked for now: worth more than the price limit - never touched, even as gems",
				Of(overLimit, 10).Verdict == GamerFarm.Core.SpareVerdict.OverLimit && overLimit.Actions.Count == 0, All(overLimit));
			var underMin = Plan([Bg(10, false, ends), Bg(11, false, ends)], new GamerFarm.Core.SpareRules { On = true, MinSaleCents = 50 }, 20, 10);
			Check("locked for now: a sale under the minimum that still beats the gems (the 1-cent rule) - kept for it, not gems",
				Of(underMin, 10).Verdict == GamerFarm.Core.SpareVerdict.Keep && Of(underMin, 10).Why.ToEnglish().StartsWith("kept until 2026-10-26", StringComparison.Ordinal), All(underMin));
			var sellOnly = Plan([Bg(10, false, ends), Bg(11, false, ends)], new GamerFarm.Core.SpareRules { On = true, Action = 2 }, 20, 10);
			var keepAll = Plan([Bg(10, false, ends), Bg(11, false, ends)], new GamerFarm.Core.SpareRules { On = true, Action = 3 }, 3);
			Check("locked for now: sell only - kept until it can be sold; keep everything - only reported",
				Of(sellOnly, 10).Verdict == GamerFarm.Core.SpareVerdict.Keep && Of(sellOnly, 10).Why.ToEnglish() == "kept until 2026-10-26 - selling pays more"
				&& keepAll.Actions.Count == 0, All(sellOnly) + " // " + All(keepAll));
			var gemsOnly = Plan([Bg(10, false, ends), Bg(11, false, ends)], new GamerFarm.Core.SpareRules { On = true, Action = 1 }, 20, 10);
			Check("locked for now: gems only, selling pays more - kept, not gems", gemsOnly.Actions.Count == 0, All(gemsOnly));
			var mixed = Plan([Bg(10), Bg(11, false, ends)], rules, 20, 10);
			Check("locked for now: of a tradable and a locked copy (keep 1), the tradable one goes and the locked one is the copy kept",
				Of(mixed, 10).Verdict == GamerFarm.Core.SpareVerdict.Sell && Of(mixed, 11).Verdict == GamerFarm.Core.SpareVerdict.NotSpare, All(mixed));

			// ── locked for good: gems, as it can never be sold
			var forGood = Plan([Bg(20, false), Bg(21, false)], rules, 20, 10);
			Check("locked for good: turned into gems - it can never be sold, whatever the market pays for tradable copies",
				Of(forGood, 20).Verdict == GamerFarm.Core.SpareVerdict.Gems && Of(forGood, 20).Why.ToEnglish() == "10 gems - it can never be traded or sold" && forGood.Actions.Count == 1,
				All(forGood));
			var forGoodNoGoo = Plan([Bg(20, false, gooType: 0), Bg(21, false, gooType: 0)], rules, 20);
			Check("locked for good, no gems for it: left alone", forGoodNoGoo.Actions.Count == 0 && Of(forGoodNoGoo, 20).Why.ToEnglish() == "trade-locked", All(forGoodNoGoo));
			var forGoodUnknown = Plan([Bg(20, false), Bg(21, false)], rules, null, null);
			Check("locked for good, its gem value not known yet: kept (not waiting on a price it'll never have)",
				forGoodUnknown.Actions.Count == 0 && forGoodUnknown.Count(GamerFarm.Core.SpareVerdict.Unpriced) == 0, All(forGoodUnknown));
			var forGoodSellOnly = Plan([Bg(20, false), Bg(21, false)], new GamerFarm.Core.SpareRules { On = true, Action = 2 }, 20);
			Check("locked for good: sell only - kept", forGoodSellOnly.Actions.Count == 0, All(forGoodSellOnly));
			var oddOne = Plan([new(30, G, GamerFarm.Core.SpareKind.Background, $"{G}-Odd", "Odd", false, true, 1, 3, 0), new(31, G, GamerFarm.Core.SpareKind.Background, $"{G}-Odd", "Odd", false, true, 1, 3, 0)], rules, 3);
			Check("locked: not tradable but marketable, no date - still left alone as trade-locked", oddOne.Actions.Count == 0 && Of(oddOne, 30).Why.ToEnglish() == "trade-locked", All(oddOne));

			// ── the keep lists and the new-items rule cover locked items as any
			var kept = Plan([Bg(10, false, ends), Bg(11, false, ends), Bg(20, false, name: "Rare Sea"), Bg(21, false, name: "Rare Sea")],
				new GamerFarm.Core.SpareRules { On = true, KeepNames = GamerFarm.Core.Spare.Names("uncommon sky, Rare Sea") }, 3);
			var keptGame = Plan([Bg(10, false, ends), Bg(11, false, ends), Bg(20, false), Bg(21, false)], new GamerFarm.Core.SpareRules { On = true, KeepGames = [G] }, 3);
			Check("locked: the keep list (names and games) is respected - nothing turned into gems",
				kept.Actions.Count == 0 && Of(kept, 10).Why.ToEnglish() == "on your keep list" && Of(kept, 20).Why.ToEnglish() == "on your keep list" && keptGame.Actions.Count == 0,
				All(kept));

			// ── right before gems: a locked-for-now item's price is read again; one locked for good isn't asked about
			GamerFarm.Core.SpareDecision tempGems = Of(gemsWin, 10), goodGems = Of(forGood, 20);
			Check("locked: one locked for now never reaches gems (PR #21: kept until its gems can be traded); one locked for good goes straight on",
				(tempGems.Verdict == GamerFarm.Core.SpareVerdict.Keep)
				&& !GamerFarm.Core.SpareRun.NeedsPriceBeforeGems(goodGems, 1, now) && GamerFarm.Core.SpareRun.BeforeGems(goodGems, null, null, rules, 1, now) == null);

			// ── doing it: today's item cap and the per-look number count locked items like any
			var both = Plan([Bg(10, false, ends), Bg(11, false, ends), Bg(20, false, name: "Rare Sea"), Bg(21, false, name: "Rare Sea"), Bg(22, false, name: "Rare Sea"), Bg(23, false, name: "Rare Sea"), Bg(24, false, name: "Rare Sea")], rules, 3);
			var fake = new FakeSpareSteam();
			var ledger = GamerFarm.Core.SpareLedger.Load("harness-locked");
			ledger.Approved = true;
			DateTime localNow = new(2026, 10, 19, 15, 0, 0, DateTimeKind.Local);
			await GamerFarm.Core.SpareRun.ActAsync(both, new GamerFarm.Core.SpareRules { On = true, PerRun = 50, DailyItems = 3 }, ledger, fake, "harness-locked", () => localNow, CancellationToken.None);
			var fake2 = new FakeSpareSteam();
			var ledger2 = GamerFarm.Core.SpareLedger.Load("harness-locked-run");
			ledger2.Approved = true;
			await GamerFarm.Core.SpareRun.ActAsync(both, new GamerFarm.Core.SpareRules { On = true, PerRun = 2 }, ledger2, fake2, "harness-locked-run", () => localNow, CancellationToken.None);
			Check("locked: 4 to gems in the plan - today's cap (3) and the per-look number (2) stop them like any item",
				both.Actions.Count == 4 && fake.Ground.Count == 3 && fake2.Ground.Count == 2, $"{both.Actions.Count} · {fake.Ground.Count} · {fake2.Ground.Count} · {All(both)}");

			Check("locked: the old blanket \"trade-locked\" skip is gone from the never-touch rules",
				File.ReadAllText(Path.Combine(repo, "src", "GamerFarm", "Core", "Spare.cs")).Contains("if (!item.Tradable && !item.LockedForNow && !(item.LockedForGood && (item.GooType > 0))) {", StringComparison.Ordinal));
		} finally {
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}

/// <summary>
/// 1.8.2 live-test polish: the buy preview answers fast and leads with what blocks buying, 'buy do' says a market hold
/// lasts, 'human reroll' in the small hours ends tonight, 'levelup ... buy' says what the wallet covers, 'swaps on' warns of
/// a trade hold, and an email-guard account's offers are confirmed in the email. Fakes only - nothing reaches Steam.
/// </summary>
static class Polish182Checks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-polish182-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		GamerFarm.Core.MarketHold.ForgetLoaded();
		GamerFarm.Modules.BuyLedger.ForgetLoaded();
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		List<GamerFarm.Core.Bot> bots = [];

		GamerFarm.Core.Bot NewBot(GamerFarm.Config.BotConfig? cfg = null) {
			var b = new GamerFarm.Core.Bot("pl-" + Guid.NewGuid().ToString("N")[..8], cfg ?? new GamerFarm.Config.BotConfig { CraftBadges = true });
			typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(b, 76561198000000888UL);
			typeof(GamerFarm.Core.Bot).GetProperty("WalletCurrency")!.SetValue(b, SteamKit2.ECurrencyCode.CAD);
			bots.Add(b);
			return b;
		}

		GamerFarm.Core.SetFinder Finder() => new(Path.Combine(root, "config", "state", "sets-" + Guid.NewGuid().ToString("N") + ".json"), static (_, _) => Task.FromResult<string?>(null));

		GamerFarm.Modules.CardBuyer Buyer(GamerFarm.Core.Bot b, GamerFarm.Modules.ICardMarket m, bool on = false) {
			if (on) {
				GamerFarm.Core.Switches.Set(b, GamerFarm.Core.Switches.Buy, true);
			}
			return new GamerFarm.Modules.CardBuyer(b, m, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock) { ProofWait = static () => TimeSpan.Zero, Finder = Finder() };
		}

		try {
			// ── 1: the preview answers from a few searches and a few prices, and says what it's still checking ──
			// 30 started badges the set finder doesn't know: the first two (10 cards held of 20) each need 10 cards priced,
			// the rest one card each. A look that buys would search 12 sets and read up to 60 prices; the preview 2 and 16.
			var big = new FakeCardMarket { Wallet = new(5000, 20, false, 0) };
			// Game numbers no other check uses: the level planner's saved sets are shared by every check.
			const uint A = 880000;
			for (uint app = A + 1; app <= A + 30; app++) {
				int size = app <= A + 2 ? 20 : 6;
				List<string> cards = [.. Enumerable.Range(1, size).Select(i => $"{app}-Card {i:00}")];
				big.Sets[app] = new GamerFarm.Modules.CardSet(app, $"Game {app}", cards, cards.ToDictionary(static c => c, static _ => 5));
				big.Held[app] = cards.Take(app <= A + 2 ? 10 : 5).ToDictionary(static c => c, static _ => 1);
				foreach (string c in cards) {
					big.Books[c] = FakeCardMarket.B(4);
				}
			}
			var bigBot = NewBot(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyFullSets = true, BuyDailyLimit = -1f, BuyWeeklyLimit = -1f });
			string buyerSrc = Src("src/GamerFarm/Modules/CardBuyer.cs");
			var sw = System.Diagnostics.Stopwatch.StartNew();
			var quick = await Buyer(bigBot, big).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Preview, CancellationToken.None);
			sw.Stop();
			string quickNotes = string.Join(" | ", quick.Plan?.Notes ?? []);
			Check("buy preview: a couple of set searches and at most 16 new card prices - not the 12 searches and 60 prices of a look that buys",
				(quick.Plan != null) && (big.Reads <= GamerFarm.Modules.BuyPlan.QuickReads) && (big.Reads > 0)
				&& quickNotes.Contains("28 started badge(s) whose sets it hasn't looked up yet", StringComparison.Ordinal),
				$"{big.Reads} prices read · {quickNotes}");
			Check("buy preview: says plainly what it's still checking - the level it couldn't price this time too",
				quickNotes.Contains("still checking: 1 more badge level(s) whose card prices it hasn't read yet", StringComparison.Ordinal)
				&& buyerSrc.Contains("if ((looked >= (quick ? KnownOnlySearches : MaxSetReads))", StringComparison.Ordinal)
				&& (quick.Plan!.Steps.Count == 1) && (quick.Plan.Steps[0].App == A + 1),
				quickNotes);
			Check("buy preview: only the preview is quick - a look that buys prices as before",
				buyerSrc.Contains("finder: Finder, quick: !buying).ConfigureAwait(false);", StringComparison.Ordinal), $"{sw.ElapsedMilliseconds} ms");

			// ── 1: what stops all buying comes first ──
			var held = NewBot();
			GamerFarm.Core.MarketHold.FromMarketPage(held, new GamerFarm.Modules.AccountHealth.Market(false, "no purchase", null), DateTime.UtcNow);
			var hMarket = new FakeCardMarket();
			hMarket.Sets[100] = new GamerFarm.Modules.CardSet(100, "Hundred", ["100-Card 1", "100-Card 2"], new Dictionary<string, int> { ["100-Card 1"] = 5, ["100-Card 2"] = 5 });
			hMarket.Held[100] = new() { ["100-Card 1"] = 1 };
			hMarket.Books["100-Card 2"] = FakeCardMarket.B(9);
			var hPreview = await Buyer(held, hMarket).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Preview, CancellationToken.None);
			List<string> hSaid = GamerFarm.Commands.BuySaid(held, GamerFarm.Modules.CardBuyer.Mode.Preview, hPreview);
			var hNums = GamerFarm.Core.SwitchPreview.Buy(hPreview.Plan, held.Cfg, true, hPreview.Problem, hPreview.Blocks);
			Check("buy preview: Steam's market blocked (no recent purchase) leads - and nothing is listed it would buy",
				hPreview.Blocks && hPreview.Lasting && (hSaid[0] == $"{held.Name}: " + hPreview.Problem) && hPreview.Problem.StartsWith("Steam's market is blocked (no recent purchase)", StringComparison.Ordinal)
				&& hPreview.Problem.Contains("which takes a purchase on Steam on this account", StringComparison.Ordinal)
				&& !hSaid.Any(static l => l.Contains("would buy", StringComparison.Ordinal)) && (hMarket.Reads == 0) && hNums.Blocker && (hNums.Sets.Count == 0),
				string.Join(" | ", hSaid));
			string page = Src("src/GamerFarm/wwwroot/app.js");
			Check("buy preview (dashboard): the block is shown as it is, not as \"Couldn't look at the market\"",
				page.Contains("esc(d.Blocker ? d.Problem : tf(\"Couldn't look at the market: {0}\", d.Problem))", StringComparison.Ordinal));

			var billBot = NewBot();
			var bill = new FakeCardMarket { Wallet = new(1000, 20, true, 0) };
			bill.Sets[100] = hMarket.Sets[100];
			bill.Held[100] = new() { ["100-Card 1"] = 1 };
			bill.Books["100-Card 2"] = FakeCardMarket.B(9);
			var billLook = await Buyer(billBot, bill).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Preview, CancellationToken.None);
			List<string> billSaid = GamerFarm.Commands.BuySaid(billBot, GamerFarm.Modules.CardBuyer.Mode.Preview, billLook);
			Check("buy preview: no billing details saved - said first, and no set it \"would buy\"",
				(billLook.Plan?.Block == GamerFarm.Modules.BuyBlock.Billing) && billSaid[0].Contains("Steam wants billing details", StringComparison.Ordinal)
				&& !billSaid.Any(static l => l.Contains("would buy", StringComparison.Ordinal)) && (billSaid.Count(static l => l.Contains("billing details", StringComparison.Ordinal)) == 1),
				string.Join(" | ", billSaid));
			var mailBot = NewBot();
			var mail = new FakeCardMarket { Wallet = new(1000, 20, false, 1) };
			mail.Sets[100] = hMarket.Sets[100];
			mail.Held[100] = new() { ["100-Card 1"] = 1 };
			mail.Books["100-Card 2"] = FakeCardMarket.B(9);
			List<string> mailSaid = GamerFarm.Commands.BuySaid(mailBot, GamerFarm.Modules.CardBuyer.Mode.Preview,
				await Buyer(mailBot, mail).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Preview, CancellationToken.None));
			Check("buy preview: every purchase confirmed by email - said first, nothing it would buy",
				mailSaid[0].Contains("confirmed by email", StringComparison.Ordinal) && !mailSaid.Any(static l => l.Contains("would buy", StringComparison.Ordinal)), string.Join(" | ", mailSaid));

			// ── 4: 'buy do' with the market blocked says the block, and that it lasts - not "try again in a minute" ──
			var doBot = NewBot();
			GamerFarm.Core.MarketHold.FromMarketPage(doBot, new GamerFarm.Modules.AccountHealth.Market(false, "no purchase", null), DateTime.UtcNow);
			var doLook = await Buyer(doBot, hMarket, on: true).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			List<string> doSaid = GamerFarm.Commands.BuySaid(doBot, GamerFarm.Modules.CardBuyer.Mode.Now, doLook);
			Check("buy do: the market blocked is said as it is, lasting until Steam lifts it (a purchase on Steam) - never \"try again in a minute\"",
				doLook.Lasting && doSaid[0].StartsWith($"{doBot.Name}: Steam's market is blocked (no recent purchase)", StringComparison.Ordinal)
				&& doSaid[0].Contains("a purchase on Steam", StringComparison.Ordinal) && !doSaid.Any(static l => l.Contains("try again in a minute", StringComparison.Ordinal)),
				string.Join(" | ", doSaid));

			// ── 2: 'human reroll' in the small hours ends at bed tonight ──
			DateTime d0 = new(2026, 10, 20);
			DateTime nightNow = d0.AddHours(1).AddMinutes(46), earliest = d0.AddHours(9);
			DateTime? t1 = GamerFarm.Modules.HumanMode.TonightBed(nightNow, earliest, d0.AddDays(1).AddHours(2).AddMinutes(11), DateTime.MinValue);
			DateTime? t2 = GamerFarm.Modules.HumanMode.TonightBed(nightNow, earliest, d0.AddHours(23).AddMinutes(30), d0.AddHours(2).AddMinutes(30));
			DateTime? t3 = GamerFarm.Modules.HumanMode.TonightBed(nightNow, earliest, d0.AddHours(23).AddMinutes(30), DateTime.MinValue);
			DateTime? t4 = GamerFarm.Modules.HumanMode.TonightBed(d0.AddHours(10), earliest, d0.AddDays(1).AddHours(2), DateTime.MinValue);
			Check("reroll at 01:46: a new plan's 02:11 bedtime is tonight's (25 minutes away), not the next night's - a day of about 24 hours",
				t1 == d0.AddHours(2).AddMinutes(11), $"{t1:yyyy-MM-dd HH:mm}");
			Check("reroll at 01:46: a new bedtime that's an evening one keeps tonight's planned bedtime; with neither tonight, or in the day, it's an ordinary reroll (it stays up)",
				(t2 == d0.AddHours(2).AddMinutes(30)) && (t3 == null) && (t4 == null), $"{t2:HH:mm} {t3} {t4}");
			string hm = Src("src/GamerFarm/Modules/HumanMode.cs");
			Check("reroll: the small hours' plan is last night's, ending at bed tonight - the next day starts as usual in the morning",
				hm.Contains("TonightBed(now, EarliestWakeToday(), PlanBed(), oldEnds) is { } tonight)) {\n\t\t\t\t_dayStamp = now.Date.AddDays(-1).DayOfYear;", StringComparison.Ordinal)
				&& hm.Contains("_bedIsTomorrow = true;\n\t\t\t\tPersist();", StringComparison.Ordinal));

			// ── 3: 'levelup ... buy' says what the wallet covers ──
			var goal = new GamerFarm.Modules.CardBuyer.GoalPreview("", 20, 0, 23, 3, 0, [30L, 30L, 40L], 3, 20, 1.5, 0, 33, 83);
			string goalSaid = GamerFarm.Commands.LevelGoalSaid("lv", goal, askYes: true, buy: true);
			string rich = GamerFarm.Commands.LevelGoalSaid("lv", goal with { Wallet = 500 }, askYes: true, buy: true);
			string plain = GamerFarm.Commands.LevelGoalSaid("lv", goal, askYes: false);
			Check("levelup buy: the wallet holding less than the plan's total says how far it goes",
				goalSaid.Contains("lv: the wallet has 0.83 CAD - about 2 of the 3 levels until more money comes in.", StringComparison.Ordinal)
				&& !rich.Contains("the wallet has", StringComparison.Ordinal) && !plain.Contains("the wallet has", StringComparison.Ordinal), goalSaid);

				// 1.8.5: "Always keep in the wallet" - the preview counts only what buying would really spend, and names what's kept
				string kept = GamerFarm.Commands.LevelGoalSaid("lv", goal with { Wallet = 83, Keep = 30 }, askYes: true, buy: true);
				string richKept = GamerFarm.Commands.LevelGoalSaid("lv", goal with { Wallet = 500, Keep = 460 }, askYes: true, buy: true);
				Check("levelup buy 1.8.5: the kept reserve isn't counted - 0.83 with 0.30 kept buys 1 level not 2, and a rich wallet with most kept still shows the shortfall",
					(goal.Affordable == 2) && ((goal with { Wallet = 83, Keep = 30 }).Affordable == 1)
					&& kept.Contains("lv: the wallet has 0.83 CAD (keeping 0.30 CAD) - about 1 of the 3 levels", StringComparison.Ordinal)
					&& richKept.Contains("(keeping 4.60 CAD) - about 1 of the 3 levels", StringComparison.Ordinal), kept);

			// ── 5: 'swaps on' with a trade hold ──
			string onHeld = GamerFarm.Commands.SwapsOnSaid("sw", 15, false);
			Check("swaps on: a 15-day trade hold (no mobile authenticator) - swaps can't go through until it's gone; still turned on",
				onHeld.StartsWith("sw: card swaps are on", StringComparison.Ordinal)
				&& onHeld.Contains("sw: it has a 15-day trade hold (no mobile authenticator) - swaps can't go through until the hold is gone.", StringComparison.Ordinal)
				&& !GamerFarm.Commands.SwapsOnSaid("sw", 0, true).Contains("hold", StringComparison.Ordinal) && !GamerFarm.Commands.SwapsOnSaid("sw", null, false).Contains("hold", StringComparison.Ordinal),
				onHeld);

			// ── 6: an email-guard account's offers are confirmed in the email ──
			var sent = new GamerFarm.Core.TradeOffers.Offer(1, 2, GamerFarm.Core.TradeOffers.NeedsConfirmation, true, null, [], []);
			var accepted = new GamerFarm.Core.TradeOffers.Offer(3, 4, GamerFarm.Core.TradeOffers.Active, false, null, [], [], ConfirmationMethod: 1);
			Check("offers: email Steam Guard - \"needs confirming in your email\"; with the phone app, on the phone",
				(GamerFarm.Commands.OfferState(sent, emailGuard: true) == "needs confirming in your email")
				&& (GamerFarm.Commands.OfferState(sent, emailGuard: false) == "needs confirming on your phone")
				&& (GamerFarm.Commands.OfferState(accepted, emailGuard: false) == "needs confirming in your email")
				&& (GamerFarm.Commands.OfferState(sent with { State = GamerFarm.Core.TradeOffers.Active }, emailGuard: true) == "waiting"),
				GamerFarm.Commands.OfferState(sent, emailGuard: true));
			Check("offers: the trades line says email for an email-guard account too",
				Src("src/GamerFarm/Modules/Trading.cs").Contains("Loc.T(\"{0} to confirm in your email\", _awaitingConfirmation)", StringComparison.Ordinal));

			// ── 7: wording ──
			Check("wording: 'nickname <account>' alone says the profile name it has now",
				(GamerFarm.Commands.NicknameNow("nk", "Reap") == "nk: profile name is \"Reap\". 'nickname nk <profile name>' changes it.")
				&& GamerFarm.Commands.NicknameNow("nk", "").Contains("isn't known until it's logged in", StringComparison.Ordinal));
			bool countWas = GamerFarm.Config.Live.Global.CountMeAsUser;
			GamerFarm.Config.Live.Global.CountMeAsUser = false;
			string aboutOff = GamerFarm.Commands.About();
			GamerFarm.Config.Live.Global.CountMeAsUser = true;
			string aboutOn = GamerFarm.Commands.About();
			GamerFarm.Config.Live.Global.CountMeAsUser = countWas;
			Check("wording: 'version' says it counts itself on gamer.mom only while Count me as a user is on",
				!aboutOff.Contains("Once an hour it tells gamer.mom", StringComparison.Ordinal) && aboutOff.Contains("doesn't count itself", StringComparison.Ordinal)
				&& aboutOn.Contains("Once an hour it tells gamer.mom", StringComparison.Ordinal));
		} finally {
			foreach (GamerFarm.Core.Bot b in bots) {
				await b.DisposeAsync();
			}
			await Task.Delay(200);
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Core.MarketHold.ForgetLoaded();
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}

/// <summary>
/// 1.9.0 stress checks: hostile plugins, files that can't be read as they are, an API answering garbage. Each is something
/// that crashed gamer.farm, held it still, or stopped a part of it until the file was fixed by hand - fixed, and kept fixed.
/// </summary>
static class StressChecks190 {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-stress190-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		GamerFarm.Config.GlobalConfig wasLive = GamerFarm.Config.Live.Global;
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		TimeSpan wasLoad = GamerFarm.Plugins.PluginHost.LoadLimit, wasCommand = GamerFarm.Plugins.PluginHost.CommandLimit, wasPage = GamerFarm.Plugins.PluginHost.PageLimit;
		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { WebEnabled = false, PluginsEnabled = true, DisabledPlugins = [] };
		var mgr = new GamerFarm.Core.BotManager(GamerFarm.Config.Live.Global);
		var bot = new GamerFarm.Core.Bot("stress-plug", new GamerFarm.Config.BotConfig());

		try {
			// ── a plugins "folder" that's a file: the start goes on without plugins ──
			File.WriteAllText(GamerFarm.Plugins.PluginHost.Folder, "not a folder");
			Exception? loadThrew = null;
			try {
				await GamerFarm.Plugins.PluginHost.LoadAllAsync(mgr, CancellationToken.None);
			} catch (Exception e) {
				loadThrew = e;
			}
			Check("stress: a plugins folder that can't be made (a file of that name) - gamer.farm starts without plugins, no crash", loadThrew == null, loadThrew?.Message ?? "");
			File.Delete(GamerFarm.Plugins.PluginHost.Folder);
			await GamerFarm.Plugins.PluginHost.LoadAllAsync(mgr, CancellationToken.None);   // an empty folder now: _mgr is set for the starts below

			// ── plugins that throw, block or never finish loading: each costs that plugin and a second, never the start ──
			GamerFarm.Plugins.PluginHost.LoadLimit = TimeSpan.FromSeconds(1);
			GamerFarm.Plugins.PluginHost.CommandLimit = TimeSpan.FromSeconds(1);
			GamerFarm.Plugins.PluginHost.PageLimit = TimeSpan.FromSeconds(1);
			int caughtBefore = GamerFarm.Plugins.Host.Caught;
			System.Diagnostics.Stopwatch took = System.Diagnostics.Stopwatch.StartNew();
			foreach (Type t in new[] { typeof(HThrowsOnLoad), typeof(HBlocksOnLoad), typeof(HNeverLoads), typeof(HCtorThrows), typeof(HNameThrows), typeof(HAsyncVoidOnLoad), typeof(HBlankName), typeof(HTwinA), typeof(HTwinB), typeof(HEverything) }) {
				await GamerFarm.Plugins.PluginHost.StartAsync(t, t.Name + ".dll", CancellationToken.None);
			}
			took.Stop();
			SpinWait.SpinUntil(() => GamerFarm.Plugins.Host.Caught > caughtBefore, 3000);
			var running = GamerFarm.Plugins.PluginHost.Running;
			Check("stress: plugins that throw on load, block in it (a Thread.Sleep before any await), never finish, throw making themselves or naming themselves - each left out, the start never held",
				(took.Elapsed < TimeSpan.FromSeconds(8)) && !running.Any(static r => r.Name is "h-throws" or "h-blocks" or "h-never") && running.Any(static r => r.Name == "h-everything"),
				$"{took.Elapsed.TotalSeconds:0.0}s, running: {string.Join(", ", running.Select(static r => r.Name))}");
			Check("stress: an async void started from OnLoadAsync that throws after its await is that plugin's failure, logged - not the end of the process",
				GamerFarm.Plugins.Host.Caught > caughtBefore, $"{GamerFarm.Plugins.Host.Caught - caughtBefore} caught");
			Check("stress: a plugin with no name gets its type's; the same plugin twice (a second copy of its DLL) runs once",
				running.Any(static r => r.Name == nameof(HBlankName)) && (running.Count(static r => r.Name == "h-twin") == 1), string.Join(", ", running.Select(static r => r.Name)));

			// ── its commands ──
			var commands = GamerFarm.Plugins.PluginHost.Commands;
			Check("stress: commands - only one plain word each, never a built-in's, at most 50 from one plugin",
				commands.ContainsKey("ok-verb") && !commands.Keys.Any(static k => k.Contains(' ') || k.Contains('\n') || (k.Length > 32))
				&& (commands.Count(static c => c.Key.StartsWith("bulk", StringComparison.Ordinal)) < GamerFarm.Plugins.Host.MaxCommands) && (commands.Count <= GamerFarm.Plugins.Host.MaxCommands + 2),
				$"{commands.Count} commands");
			took.Restart();
			string blocked = await GamerFarm.Commands.RunAsync(mgr, "h-block");
			string never = await GamerFarm.Commands.RunAsync(mgr, "h-never");
			took.Stop();
			Check("stress: a plugin command that blocks, or never answers, hands the command line back after its time",
				blocked.Contains("hasn't answered", StringComparison.Ordinal) && never.Contains("hasn't answered", StringComparison.Ordinal) && (took.Elapsed < TimeSpan.FromSeconds(6)),
				$"{took.Elapsed.TotalSeconds:0.0}s: {blocked}");
			int caughtBeforeCmd = GamerFarm.Plugins.Host.Caught;
			string nothing = await GamerFarm.Commands.RunAsync(mgr, "h-null");
			string huge = await GamerFarm.Commands.RunAsync(mgr, "h-huge");
			string threw = await GamerFarm.Commands.RunAsync(mgr, "h-throw");
			string avoid = await GamerFarm.Commands.RunAsync(mgr, "h-asyncvoid");
			SpinWait.SpinUntil(() => GamerFarm.Plugins.Host.Caught > caughtBeforeCmd, 3000);
			Check("stress: a plugin command answering null, 10 million characters, throwing, or starting an async void that throws - an answer each, cut to size, nothing loose",
				(nothing != null) && (huge.Length <= 64 * 1024) && threw.Contains("failed", StringComparison.Ordinal) && (avoid == "ok") && (GamerFarm.Plugins.Host.Caught > caughtBeforeCmd),
				$"{huge.Length} / {threw}");

			// Commands added from the plugin's own thread while command lines read them: "collection was modified" for the typist.
			Exception? raced = null;
			var raceHost = new GamerFarm.Plugins.Host(mgr, "h-race");
			using (CancellationTokenSource stop = new(TimeSpan.FromSeconds(2))) {
				Task adding = Task.Run(() => {
					for (int i = 0; (i < 45) && !stop.IsCancellationRequested; i++) {
						raceHost.AddCommand($"race{i}", "", "", static _ => Task.FromResult(""));
						Thread.Sleep(1);
					}
				});
				try {
					while (!stop.IsCancellationRequested) {
						foreach (var c in raceHost.Commands) {
							_ = c.Key.Length;
						}
					}
				} catch (Exception e) {
					raced = e;
				}
				await adding;
			}
			Check("stress: a plugin adding commands from its own thread while command lines are typed - nothing thrown", raced == null, raced?.Message ?? "");

			// ── its settings ──
			var settings = GamerFarm.Plugins.PluginHost.SettingsOf("h-everything");
			Check("stress: 5000 settings from one plugin - 200 kept, a name with a colon refused",
				(settings.Count == GamerFarm.Plugins.Host.MaxSettings) && !settings.Any(static s => s.Setting.Name.Contains(':')), $"{settings.Count}");
			string plugSettings = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "plugins", "h-everything.settings.json");
			Exception? saveRace = null;
			await Task.WhenAll(Enumerable.Range(0, 8).Select(w => Task.Run(() => {
				try {
					for (int i = 0; i < 50; i++) {
						GamerFarm.Plugins.PluginHost.SetSetting("h-everything", $"s{w}", $"{w}-{i}");
					}
				} catch (Exception e) {
					saveRace = e;
				}
			})));
			var saved = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(plugSettings))!;
			Check("stress: 8 settings saved 50 times each at once - every one's last value in the file, the file whole",
				(saveRace == null) && Enumerable.Range(0, 8).All(w => saved.GetValueOrDefault($"s{w}") == $"{w}-49"), saveRace?.Message ?? string.Join(",", saved.Take(8)));

			// ── its page ──
			took.Restart();
			var pageThrows = await GamerFarm.Plugins.PluginHost.RenderAsync("h-everything", "throw");
			var pageNull = await GamerFarm.Plugins.PluginHost.RenderAsync("h-everything", "null");
			var pageNullBlocks = await GamerFarm.Plugins.PluginHost.RenderAsync("h-everything", "nullblocks");
			var pageHuge = await GamerFarm.Plugins.PluginHost.RenderAsync("h-everything", "huge");
			var pageBlocks = await GamerFarm.Plugins.PluginHost.RenderAsync("h-everything", "block");
			took.Stop();
			Check("stress: a plugin page that throws, hands back null, a null list, 100000 rows, or blocks - a page each, to size, within its time",
				(pageThrows?.Blocks.Count == 1) && (pageNull?.Blocks.Count == 1) && (pageNullBlocks?.Blocks.Count == 0)
				&& (pageHuge?.Blocks.Count <= GamerFarm.Plugins.PluginHost.MaxBlocks) && (pageHuge.Blocks.Sum(static b => b.Rows?.Count ?? 0) <= GamerFarm.Plugins.PluginHost.MaxRows)
				&& (pageHuge.Blocks.All(static b => b.Text.Length <= GamerFarm.Plugins.PluginHost.MaxText)) && (pageBlocks?.Blocks.Count == 1) && (took.Elapsed < TimeSpan.FromSeconds(8)),
				$"{took.Elapsed.TotalSeconds:0.0}s");

			for (int i = 0; i < 20; i++) {
				_ = await GamerFarm.Plugins.PluginHost.RenderAsync("h-everything", "throw");
			}
			int pageWarned = GamerFarm.Log.Recent(1000).Count(static e => e.Text.Contains("failed on AddPage: InvalidOperationException: a page that throws", StringComparison.Ordinal));
			Check("stress: a page that fails, looked at 25 times (its tab left open) - written down 5 times in the hour, not a warning and a stack at every look",
				pageWarned + GamerFarm.Log.Recent(1000).Count(static e => e.Text.Contains("failed on AddPage: InvalidOperationException: the plugin handed back no task", StringComparison.Ordinal))
				+ GamerFarm.Log.Recent(1000).Count(static e => e.Text.Contains("failed on AddPage: TimeoutException", StringComparison.Ordinal)) == GamerFarm.Plugins.PluginHost.FailuresSaidAnHour, $"{pageWarned}");

			// ── its events ──
			took.Restart();
			for (int i = 0; i < 3000; i++) {
				GamerFarm.Plugins.PluginHost.RaiseOnline(bot);
			}
			took.Stop();
			Check("stress: a plugin whose event handler blocks - the account raising 3000 events isn't held (they queue for the plugin, capped)",
				took.Elapsed < TimeSpan.FromSeconds(2), $"{took.Elapsed.TotalMilliseconds:0}ms");

			// ── its log ──
			for (int i = 0; i < 5000; i++) {
				HEverything.Host!.Log("flood " + i);
			}
			HEverything.Host!.Log(new string('L', 100_000));
			int flooded = GamerFarm.Log.Recent(1000).Count(static e => e.Text.Contains("[plugin] flood", StringComparison.Ordinal));
			Check("stress: a plugin logging 5000 lines at once - 300 a minute reach the log, the rest dropped (said once)",
				flooded <= GamerFarm.Plugins.Host.MaxLinesPerMinute, $"{flooded}");

			// ── on the way out: one that blocks in OnUnloadAsync doesn't hold closing ──
			took.Restart();
			await GamerFarm.Plugins.PluginHost.UnloadAllAsync();
			took.Stop();
			Check("stress: a plugin that blocks in OnUnloadAsync - closing goes on after 5 seconds", took.Elapsed < TimeSpan.FromSeconds(8) && (GamerFarm.Plugins.PluginHost.Running.Count == 0), $"{took.Elapsed.TotalSeconds:0.0}s");
			Hostile.Release.Set();

			// ── a plugin's settings file with nulls in it ──
			File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "plugins", "h-nulls.settings.json"), """{ "Word": null, "Other": "x" }""");
			var nullsHost = new GamerFarm.Plugins.Host(mgr, "h-nulls");
			nullsHost.AddSetting(new GamerFarm.Plugins.PluginSetting("Word", "w", "", Default: "fallback"));
			Check("stress: a plugin setting saved as null (a hand edit) reads as its default, not null", nullsHost.Setting("Word") == "fallback", nullsHost.Setting("Word") ?? "null");

			// ── the comment record with times that are none, or in the future ──
			GamerFarm.Plugins.Comments.Forget();
			File.WriteAllText(GamerFarm.Plugins.Comments.PathFor("stress-c"),
				$$"""{ "Posts": [ 9223372036854775807, -5, {{DateTime.UtcNow.AddYears(4).Ticks}}, {{DateTime.UtcNow.AddHours(-1).Ticks}} ] }""");
			Exception? windowThrew = null;
			(int count, DateTime? last) = (0, null);
			GamerFarm.Plugins.PluginCommentCheck? cc = null;
			var cBot = new GamerFarm.Core.Bot("stress-c", new GamerFarm.Config.BotConfig());
			typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(cBot, GamerFarm.Core.BotState.Online);
			try {
				(count, last) = GamerFarm.Plugins.Comments.Window("stress-c");
				cc = GamerFarm.Plugins.Comments.Check(cBot);
			} catch (Exception e) {
				windowThrew = e;
			}
			Check("stress: comment times that are no time, or years ahead (a wrong clock) - read as now, nothing thrown, the account not held for years",
				(windowThrew == null) && (count == 3) && (last <= DateTime.UtcNow) && (cc?.RetryAt is null or { Year: < 2028 }), windowThrew?.Message ?? $"{count} {last} {cc?.RetryAt}");

			// ── a tight parallel loop of comment posts, on an account at its limit: every one told no, nothing sent ──
			GamerFarm.Plugins.Comments.Forget();
			long[] full = [.. Enumerable.Range(0, GamerFarm.Plugins.Comments.DailyLimit).Select(static i => DateTime.UtcNow.AddMinutes(-30 - i).Ticks)];
			string fullJson = System.Text.Json.JsonSerializer.Serialize(new { Posts = full });
			File.WriteAllText(GamerFarm.Plugins.Comments.PathFor("stress-c"), fullJson);
			int notNow = 0, other = 0;
			Exception? postThrew = null;
			await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () => {
				for (int i = 0; i < 250; i++) {
					try {
						var r = await GamerFarm.Plugins.Comments.PostAsync(cBot, "stress", 76561198000000002, "hi", CancellationToken.None);
						if (r.Outcome == GamerFarm.Plugins.PluginCommentOutcome.NotNow) {
							Interlocked.Increment(ref notNow);
						} else {
							Interlocked.Increment(ref other);
						}
					} catch (Exception e) {
						postThrew = e;
					}
				}
			})));
			Check("stress: 2000 comment posts at once from one account at its 24-hour limit - every one 'not now', nothing sent, the record unchanged",
				(postThrew == null) && (notNow == 2000) && (other == 0) && (File.ReadAllText(GamerFarm.Plugins.Comments.PathFor("stress-c")) == fullJson), postThrew?.Message ?? $"{notNow}/{other}");
			await cBot.DisposeAsync();
			GamerFarm.Plugins.Comments.Forget();

			// ── rep4rep's saved state with nulls and times that are none ──
			var r4r = GamerFarm.Addons.Rep4Rep.AddonState.Read("""
				{ "Accounts": { "gone": null,
				  "b": { "Posts": null, "BlockedUntil": 9223372036854775807, "PostedTasks": null, "DeadTargets": null, "BlockReason": null },
				  "c": { "Posts": [ 9223372036854775807, -1, 5 ] } } }
				""");
			Exception? r4rThrew = null;
			try {
				var b = r4r!.For("b");
				_ = new DateTime(b.BlockedUntil, DateTimeKind.Utc) - DateTime.UtcNow;
				_ = b.LastPost();
				_ = b.HasPostedTask("x") || b.IsDeadTarget(1, DateTime.UtcNow);
				_ = r4r.For("c").LastPost();
				_ = r4r.For("c").NextSlotAt(1, DateTime.UtcNow);
				_ = r4r.Write(DateTime.UtcNow);
			} catch (Exception e) {
				r4rThrew = e;
			}
			Check("stress: rep4rep's state with nulls, a rest 'until forever' and times that are none - read, used and saved without throwing; a rest at most a month",
				(r4rThrew == null) && !r4r!.Accounts.ContainsKey("gone") && (r4r.For("b").BlockedUntil <= DateTime.UtcNow.AddDays(31).Ticks), r4rThrew?.ToString() ?? "");

			// ── the card buying list with nulls in it (a hand edit): read, not thrown at every look ──
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "buy-stress-b.json"), $$"""
				{ "Ok": true, "Entries": [ null, { "At": "{{DateTime.UtcNow:O}}", "Cents": 5, "Currency": 1, "App": 10, "Card": null, "Pack": true } ],
				  "Sold": [ null ], "Waits": [ null ], "Crafts": [ null ], "Lows": [ null ] }
				""");
			Exception? ledgerThrew = null;
			HashSet<uint>? packs = null;
			try {
				var ledger = GamerFarm.Modules.BuyLedger.Of("stress-b");
				packs = ledger.PacksToOpen(DateTime.UtcNow);
				_ = ledger.UnopenedPacks(DateTime.UtcNow);
				_ = ledger.WeekLow(1, DateTime.UtcNow);
				_ = ledger.All.Count;
			} catch (Exception e) {
				ledgerThrew = e;
			}
			Check("stress: the buying list with nulls in it - read (the purchase still counted), nothing thrown", (ledgerThrew == null) && (packs?.Contains(10) == true), ledgerThrew?.Message ?? "");
			GamerFarm.Modules.BuyLedger.ForgetLoaded();

			// ── GitHub not answering the add-on list: one fetch for everything looking at once, the failure kept a minute ──
			HttpClient wasAddonsHttp = GamerFarm.Plugins.Addons.Http;
			var slowGitHub = new FakePing(async (_, ct) => {
				await Task.Delay(300, ct);
				return new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable) { Content = new StringContent("down") };
			});
			// What earlier checks fetched or failed is forgotten first: a list kept from them would answer without asking.
			typeof(GamerFarm.Plugins.Addons).GetField("_cached", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, null);
			typeof(GamerFarm.Plugins.Addons).GetField("_failed", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, null);
			GamerFarm.Plugins.Addons.Http = new HttpClient(slowGitHub);
			try {
				var looks = await Task.WhenAll(Enumerable.Range(0, 20).Select(static _ => GamerFarm.Plugins.Addons.ListAsync(fresh: false)));
				int callsAtOnce = slowGitHub.Calls;
				took.Restart();
				var again = await GamerFarm.Plugins.Addons.ListAsync(fresh: false);
				took.Stop();
				int callsAfter = slowGitHub.Calls;
				_ = await GamerFarm.Plugins.Addons.ListAsync(fresh: true);
				Check("stress: GitHub not answering the add-on list - 20 looks at once share one fetch, the next look within a minute answers at once without asking again; 'refresh' asks again",
					looks.All(static l => l.List == null) && (callsAtOnce == 1) && (again.List == null) && (callsAfter == 1) && (took.Elapsed < TimeSpan.FromMilliseconds(200)) && (slowGitHub.Calls == 2),
					$"{callsAtOnce} then {callsAfter} then {slowGitHub.Calls}");
			} finally {
				GamerFarm.Plugins.Addons.Http.Dispose();
				GamerFarm.Plugins.Addons.Http = wasAddonsHttp;
				typeof(GamerFarm.Plugins.Addons).GetField("_failed", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, null);
			}

			// ── a stop mid-save leaves a half-written copy: cleared at the next start, nothing else touched ──
			string sweep = Path.Combine(root, "sweep", "state");
			Directory.CreateDirectory(sweep);
			string half = Path.Combine(sweep, $"buy-a.json.{Guid.NewGuid():N}.tmp");
			File.WriteAllText(half, "{ \"Ok\": tr");
			File.WriteAllText(Path.Combine(sweep, "someone-elses.tmp"), "x");
			File.WriteAllText(Path.Combine(sweep, "buy-a.json"), "{}");
			int swept = GamerFarm.AtomicFile.SweepLeftovers(Path.Combine(root, "sweep"));
			Check("stress: the half-written copy a power cut left mid-save is cleared at start - only that, the file itself and other .tmp files kept",
				(swept == 1) && !File.Exists(half) && File.Exists(Path.Combine(sweep, "someone-elses.tmp")) && File.Exists(Path.Combine(sweep, "buy-a.json")), $"{swept}");
			Check("stress: cleared at every start, before anything is read", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Program.cs"))
				.Replace("\r\n", "\n").Contains("AtomicFile.SweepLeftovers(ConfigStore.ConfigDir);\n\n// Back on a version", StringComparison.Ordinal));

			// ── rep4rep's API answering garbage: 500, 429, HTML, 10 MB, resets, time-outs, JSON 10000 deep ──
			string deep = new string('[', 10_000) + new string(']', 10_000);
			string bigBody = "{\"data\":[" + string.Join(",", Enumerable.Repeat("{\"requestId\":\"1\"}", 400_000)) + "]}";
			Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>[] chaos = [
				(_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError) { Content = new StringContent("oops") }),
				(_, _) => Task.FromResult(new HttpResponseMessage((System.Net.HttpStatusCode) 429) { Content = new StringContent("slow down"), Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(3600)) } }),
				(_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("<html><body>Cloudflare says no</body></html>") }),
				(_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(bigBody) }),
				(_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(deep) }),
				(_, _) => throw new HttpRequestException("the connection was reset"),
				(_, _) => throw new TaskCanceledException("timed out"),
				(_, _) => throw new HttpRequestException("No such host is known. (api.rep4rep.com:443)")
			];
			Exception? apiThrew = null;
			int emptyAnswers = 0;
			foreach (var answer in chaos) {
				using var api = new GamerFarm.Addons.Rep4Rep.Rep4RepApi(new FakePing(answer)) { Token = "key" };
				try {
					if (((await api.GetTasksAsync("1")).Count == 0) && (await api.GetUserAsync() == null) && ((await api.GetProfilesAsync()).Count == 0)) {
						emptyAnswers++;
					}
				} catch (Exception e) {
					apiThrew = e;
				}
			}
			Check("stress: rep4rep answering 500, 429, an HTML page, 10 MB, JSON 10000 deep, a reset, a time-out, no such host - nothing thrown, nothing taken as tasks",
				(apiThrew == null) && (emptyAnswers == chaos.Length), apiThrew?.Message ?? $"{emptyAnswers}/{chaos.Length}");
		} finally {
			Hostile.Release.Set();
			await GamerFarm.Plugins.PluginHost.UnloadAllAsync();
			GamerFarm.Plugins.PluginHost.LoadLimit = wasLoad;
			GamerFarm.Plugins.PluginHost.CommandLimit = wasCommand;
			GamerFarm.Plugins.PluginHost.PageLimit = wasPage;
			await bot.DisposeAsync();
			await mgr.DisposeAsync();
			GamerFarm.Config.Live.Global = wasLive;
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Plugins.Comments.Forget();
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			await Task.Delay(200);
			TestTemp.Gone(root);
		}
	}
}

/// <summary>What the hostile plugins below wait on - let go at the end, so no thread is left blocked.</summary>
static class Hostile {
	public static readonly ManualResetEventSlim Release = new(false);
}

sealed class HThrowsOnLoad : GamerFarm.Plugins.IGamerPlugin {
	public string Name => "h-throws";
	public string Version => "1.0";
	public Task OnLoadAsync(GamerFarm.Plugins.IPluginHost host, CancellationToken ct) => throw new InvalidOperationException("thrown on load, before any task");
}

sealed class HBlocksOnLoad : GamerFarm.Plugins.IGamerPlugin {
	public string Name => "h-blocks";
	public string Version => "1.0";

	public Task OnLoadAsync(GamerFarm.Plugins.IPluginHost host, CancellationToken ct) {
		Hostile.Release.Wait(TimeSpan.FromSeconds(20));   // a Thread.Sleep before any await
		return Task.CompletedTask;
	}
}

sealed class HNeverLoads : GamerFarm.Plugins.IGamerPlugin {
	public string Name => "h-never";
	public string Version => "1.0";
	public Task OnLoadAsync(GamerFarm.Plugins.IPluginHost host, CancellationToken ct) => new TaskCompletionSource().Task;
}

sealed class HCtorThrows : GamerFarm.Plugins.IGamerPlugin {
	public HCtorThrows() => throw new InvalidOperationException("thrown making itself");
	public string Name => "h-ctor";
	public string Version => "1.0";
	public Task OnLoadAsync(GamerFarm.Plugins.IPluginHost host, CancellationToken ct) => Task.CompletedTask;
}

sealed class HNameThrows : GamerFarm.Plugins.IGamerPlugin {
	public string Name => throw new InvalidOperationException("no name for you");
	public string Version => "1.0";
	public Task OnLoadAsync(GamerFarm.Plugins.IPluginHost host, CancellationToken ct) => Task.CompletedTask;
}

sealed class HAsyncVoidOnLoad : GamerFarm.Plugins.IGamerPlugin {
	public string Name => "h-asyncvoid";
	public string Version => "1.0";

	public Task OnLoadAsync(GamerFarm.Plugins.IPluginHost host, CancellationToken ct) {
		Fire();
		return Task.CompletedTask;
	}

	private static async void Fire() {
		await Task.Delay(20);
		throw new InvalidOperationException("an async void from OnLoadAsync, after its await");
	}
}

sealed class HBlankName : GamerFarm.Plugins.IGamerPlugin {
	public string Name => " \n\t ";
	public string Version => null!;
	public Task OnLoadAsync(GamerFarm.Plugins.IPluginHost host, CancellationToken ct) => Task.CompletedTask;
}

sealed class HTwinA : GamerFarm.Plugins.IGamerPlugin {
	public string Name => "h-twin";
	public string Version => "1.0";
	public Task OnLoadAsync(GamerFarm.Plugins.IPluginHost host, CancellationToken ct) => Task.CompletedTask;
}

sealed class HTwinB : GamerFarm.Plugins.IGamerPlugin {
	public string Name => "h-twin";
	public string Version => "1.0";
	public Task OnLoadAsync(GamerFarm.Plugins.IPluginHost host, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>Loads fine, then does everything a plugin shouldn't through the API it's given.</summary>
sealed class HEverything : GamerFarm.Plugins.IGamerPlugin {
	public static GamerFarm.Plugins.IPluginHost? Host;
	public string Name => "h-everything";
	public string Version => "6.6.6";

	public Task OnLoadAsync(GamerFarm.Plugins.IPluginHost host, CancellationToken ct) {
		Host = host;

		foreach (string weird in new[] { "", "   ", "stop", "status", "a b", "x\ny", new string('v', 5000), "<b>", "ok-verb" }) {
			host.AddCommand(weird, "", "", static _ => Task.FromResult("weird"));
		}

		host.AddCommand("h-block", "", "", static _ => {
			Hostile.Release.Wait(TimeSpan.FromSeconds(20));
			return Task.FromResult("late");
		});
		host.AddCommand("h-never", "", "", static _ => new TaskCompletionSource<string>().Task);
		host.AddCommand("h-null", "", "", static _ => Task.FromResult<string>(null!));
		host.AddCommand("h-huge", "", "", static _ => Task.FromResult(new string('x', 10_000_000)));
		host.AddCommand("h-throw", "", "", static _ => throw new InvalidOperationException("a command that throws"));
		host.AddCommand("h-asyncvoid", "", "", static _ => {
			Fire();
			return Task.FromResult("ok");
		});

		for (int i = 0; i < 5000; i++) {
			host.AddCommand($"bulk{i}", "", "", static _ => Task.FromResult(""));
		}

		host.AddSetting(new GamerFarm.Plugins.PluginSetting("has:colon", "", ""));

		for (int i = 0; i < 5000; i++) {
			host.AddSetting(new GamerFarm.Plugins.PluginSetting($"s{i}", new string('l', 10_000), ""));
		}

		host.AddPage("hostile", static view => view switch {
			"throw" => throw new InvalidOperationException("a page that throws"),
			"null" => null!,
			"nullblocks" => Task.FromResult(new GamerFarm.Plugins.PluginPage(null!)),
			"huge" => Task.FromResult(new GamerFarm.Plugins.PluginPage([.. Enumerable.Range(0, 300).Select(static i => i == 0
				? GamerFarm.Plugins.PluginBlock.Table([.. Enumerable.Range(0, 100).Select(static c => "c" + c)], [.. Enumerable.Range(0, 100_000).Select(static r => new GamerFarm.Plugins.PluginRow([r.ToString()]))])
				: GamerFarm.Plugins.PluginBlock.Line(new string('t', 10_000)))])),
			"block" => Block(),
			_ => Task.FromResult(new GamerFarm.Plugins.PluginPage([GamerFarm.Plugins.PluginBlock.Line("fine")]))
		});

		host.AccountOnline += static _ => Hostile.Release.Wait(TimeSpan.FromSeconds(20));
		host.AccountOnline += static async _ => {
			await Task.Yield();
			throw new InvalidOperationException("an async handler, after its await");
		};

		return Task.CompletedTask;
	}

	private static Task<GamerFarm.Plugins.PluginPage> Block() {
		Hostile.Release.Wait(TimeSpan.FromSeconds(20));
		return Task.FromResult(new GamerFarm.Plugins.PluginPage([]));
	}

	public Task OnUnloadAsync() {
		Hostile.Release.Wait(TimeSpan.FromSeconds(20));   // blocks before handing back a task
		return Task.CompletedTask;
	}

	private static async void Fire() {
		await Task.Delay(10);
		throw new InvalidOperationException("an async void from a command, after its await");
	}
}

/// <summary>
/// Updating as a systemd service: the helper script run for real through sh (Git's on Windows) on a pretend install folder,
/// the handshake that says the unit has it, and rep4rep never asking about a SteamID of 0. systemd itself is
/// tests/service-update.sh.
/// </summary>
static class ServiceUpdateChecks {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		string repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
		string helperPath = Path.Combine(repo, "tools", "linux", "gamerfarm-service.sh");
		string unitPath = Path.Combine(repo, "tools", "linux", "gamerfarm.service");
		string helper = File.ReadAllText(helperPath), unit = File.ReadAllText(unitPath);

		Check("service: the helper and the unit have no Windows line endings - one and every start fails", !helper.Contains('\r') && !unit.Contains('\r'));
		Check("service: the unit restarts on the update's exit code, keeps trying for ever, and runs the helper before and after each start, never as root",
			unit.Contains($"RestartForceExitStatus={GamerFarm.Core.SelfUpdate.UpdateExitCode}\n", StringComparison.Ordinal)
			&& unit.Contains($"SuccessExitStatus={GamerFarm.Core.SelfUpdate.UpdateExitCode}\n", StringComparison.Ordinal)
			&& unit.Contains("StartLimitIntervalSec=0\n", StringComparison.Ordinal)
			&& unit.Contains("ExecStartPre=/bin/sh /opt/gamerfarm/gamerfarm-service.sh prepare\n", StringComparison.Ordinal)
			&& unit.Contains("ExecStartPost=/bin/sh /opt/gamerfarm/gamerfarm-service.sh watch\n", StringComparison.Ordinal)
			&& unit.Contains("Restart=on-failure\n", StringComparison.Ordinal)
			// long enough for the three minutes on trial; no sandboxing, which an unprivileged LXC container can refuse outright
			&& unit.Contains("TimeoutStartSec=300\n", StringComparison.Ordinal)
			&& !unit.Contains("ProtectSystem", StringComparison.Ordinal) && !unit.Contains("PrivateTmp", StringComparison.Ordinal));
		Check("service: the program exits with the code the update set",
			File.ReadAllText(Path.Combine(repo, "src", "GamerFarm", "Program.cs")).Contains("return GamerFarm.Core.SelfUpdate.ExitCode;", StringComparison.Ordinal));
		string package = File.ReadAllText(Path.Combine(repo, "tools", "package-release.ps1"));
		Check("service: the Linux zips carry the unit and the helper", package.Contains("'gamerfarm-service.sh', 'gamerfarm.service'", StringComparison.Ordinal));

		string byHand = GamerFarm.Core.SelfUpdate.ByHand("v1.2.3").ToEnglish();
		Check("service: without the new unit it says how to get it and how to update by hand", GamerFarm.Core.Platform.InContainer
			|| (byHand.Contains("gamerfarm.service", StringComparison.Ordinal) && byHand.Contains("gamer.farm-v1.2.3_", StringComparison.Ordinal)), byHand);

		string why = GamerFarm.Core.SelfUpdate.SwapFailure("interrupted file:9.9.9", false).ToEnglish();
		Check("service: stopped half way says so, with the version alone", why.Contains("9.9.9 was stopped half way", StringComparison.Ordinal) && !why.Contains("file:", StringComparison.Ordinal), why);

		string box = Path.Combine(Path.GetTempPath(), "nf-service-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(box);

		try {
			File.WriteAllText(Path.Combine(box, GamerFarm.Core.SelfUpdate.ServiceStamp), "abc123\n");
			Check("service: only the helper's mark for this very start counts: another start's, none, or none written isn't the unit having it",
				GamerFarm.Core.SelfUpdate.ServiceUnitReady(box, "abc123") && !GamerFarm.Core.SelfUpdate.ServiceUnitReady(box, "other")
				&& !GamerFarm.Core.SelfUpdate.ServiceUnitReady(box, null) && !GamerFarm.Core.SelfUpdate.ServiceUnitReady(box, "")
				&& !GamerFarm.Core.SelfUpdate.ServiceUnitReady(Path.Combine(box, "nothing"), "abc123"));
		} finally {
			Directory.Delete(box, true);
		}

		// The power went while the new version was on trial: it has already read and deleted the update note, and the old one
		// started again must still say what happened, and not skip that version.
		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string noteRoot = Path.Combine(Path.GetTempPath(), "nf-service-note-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(noteRoot, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(noteRoot);
		string? skippedWas = GamerFarm.Core.UpdateCheck.Skipped;

		try {
			GamerFarm.Core.UpdateCheck.Skipped = null;
			string failed = Path.Combine(noteRoot, "config", "state", "update-failed.txt");
			File.WriteAllText(failed, "interrupted file:9.9.9\n");
			GamerFarm.Core.SelfUpdate.AnnounceIfJustUpdated();
			string said = GamerFarm.Core.SelfUpdate.LastFailure ?? "";
			Check("service: stopped on trial, with no update note left - it still says so, the version alone, and doesn't skip it",
				said.Contains("9.9.9 was stopped half way", StringComparison.Ordinal) && !said.Contains("file:", StringComparison.Ordinal)
				&& !File.Exists(failed) && (GamerFarm.Core.UpdateCheck.Skipped == null), said);
		} finally {
			GamerFarm.Core.UpdateCheck.Skipped = skippedWas;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			Directory.Delete(noteRoot, true);
		}

		await HelperChecks(check, helper);
		await SteamIdZero(check);
	}

	private static string? Sh() {
		foreach (string candidate in new[] { "sh", @"C:\Program Files\Git\bin\sh.exe", @"C:\Program Files\Git\usr\bin\sh.exe" }) {
			try {
				using System.Diagnostics.Process? p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(candidate, "-c \"exit 0\"") { UseShellExecute = false, CreateNoWindow = true });

				if (p != null) {
					p.WaitForExit();

					if (p.ExitCode == 0) {
						return candidate;
					}
				}
			} catch (System.ComponentModel.Win32Exception) {
				// not this one
			}
		}

		return null;
	}

	private static async Task HelperChecks(Action<string, bool, string> check, string helper) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		if (Sh() is not { } sh) {
			Console.WriteLine("  (no sh on this machine: the service helper's checks are left to Linux)");

			return;
		}

		string top = Path.Combine(Path.GetTempPath(), "nf-helper-" + Guid.NewGuid().ToString("N"));
		// A space and "(1)", as people end up with.
		string here = Path.Combine(top, "gamer.farm (1)").Replace('\\', '/');
		string state = Path.Combine(top, "data", "state").Replace('\\', '/');
		string job = here + "/.gamerfarm-update/job";
		string script = here + "/gamerfarm-service.sh";

		void Put(string path, string text) {
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			File.WriteAllText(path, text);
		}

		string Read(string path) => File.Exists(path) ? File.ReadAllText(path).Trim() : "";

		// What an update looks like when the app has handed it over.
		void Fresh(bool ready = true) {
			if (Directory.Exists(top)) {
				Directory.Delete(top, true);
			}

			Put(here + "/gamerFarm", "old program");
			Put(here + "/gamerFarm.dll", "old dll");
			Put(here + "/wwwroot/app.js", "old page");
			Put(here + "/kept.txt", "not in the release");
			Put(script, helper);
			Directory.CreateDirectory(state);
			Put(job + "/new/gamerFarm", "new program");
			Put(job + "/new/gamerFarm.dll", "new dll");
			Put(job + "/new/wwwroot/app.js", "new page");
			Put(job + "/new/added.so", "only in the new one");
			Put(job + "/new/gamerfarm-service.sh", helper + "\n# the new helper\n");
			Put(job + "/backup/gamerFarm", "old program");
			Put(job + "/backup/gamerFarm.dll", "old dll");
			Put(job + "/backup/wwwroot/app.js", "old page");
			Put(job + "/backup/gamerfarm-service.sh", helper);
			Put(job + "/added.txt", "added.so\n");
			Put(job + "/fail-path", state + "/update-failed.txt");
			Put(job + "/verify-path", state + "/update-verify.txt");
			Put(job + "/tag", "9.9.9");
			Put(state + "/update-verify.txt", job + "/started.txt");

			if (ready) {
				Put(job + "/ready", "9.9.9");
			}
		}

		async Task<int> Run(string mode, string? invocation = null, string? mainPid = null) {
			System.Diagnostics.ProcessStartInfo start = new(sh) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
			start.ArgumentList.Add(script);
			start.ArgumentList.Add(mode);
			start.Environment.Remove("INVOCATION_ID");
			start.Environment.Remove("MAINPID");

			if (invocation != null) {
				start.Environment["INVOCATION_ID"] = invocation;
			}

			if (mainPid != null) {
				start.Environment["MAINPID"] = mainPid;
			}

			using System.Diagnostics.Process p = System.Diagnostics.Process.Start(start)!;
			Task<string> o = p.StandardOutput.ReadToEndAsync(), e = p.StandardError.ReadToEndAsync();
			await p.WaitForExitAsync().ConfigureAwait(false);
			await Task.WhenAll(o, e).ConfigureAwait(false);

			return p.ExitCode;
		}

		bool IsOld() => (Read(here + "/gamerFarm") == "old program") && (Read(here + "/gamerFarm.dll") == "old dll") && (Read(here + "/wwwroot/app.js") == "old page")
			&& !File.Exists(here + "/added.so") && (Read(here + "/kept.txt") == "not in the release") && (Read(script).EndsWith("esac", StringComparison.Ordinal));
		bool IsNew() => (Read(here + "/gamerFarm") == "new program") && (Read(here + "/gamerFarm.dll") == "new dll") && (Read(here + "/wwwroot/app.js") == "new page")
			&& (Read(here + "/added.so") == "only in the new one") && (Read(here + "/kept.txt") == "not in the release");
		string Note() => Read(state + "/update-failed.txt");
		bool JobGone() => !Directory.Exists(job) && !Directory.Exists(here + "/.gamerfarm-update/old-job");

		try {
			Fresh();
			Directory.Delete(job, true);
			int code = await Run("prepare", "start-1");
			Check("helper: nothing waiting - it says it ran for this start, and changes nothing", (code == 0) && (Read(here + "/.gamerfarm-update/unit-ok") == "start-1") && IsOld(), $"exit {code}");
			code = await Run("watch");
			Check("helper: nothing on trial - the watch ends at once", code == 0, $"exit {code}");

			Fresh(ready: false);
			code = await Run("prepare", "start-2");
			Check("helper: an update that never got as far as asking (no ready) goes, nothing touched", (code == 0) && JobGone() && IsOld() && (Note().Length == 0));

			Fresh();
			code = await Run("prepare", "start-3");
			Check("helper: a waiting update goes in, on trial, with the old files kept - and this script not replaced yet",
				(code == 0) && IsNew() && (Read(job + "/phase") == "trial") && (Read(job + "/backup/gamerFarm") == "old program") && !Read(script).Contains("the new helper", StringComparison.Ordinal)
				&& (Read(here + "/.gamerfarm-update/unit-ok") == "start-3"), $"exit {code} phase {Read(job + "/phase")}");

			// Restarted on trial with no word from it: the crash, kill -9 and crash-loop case.
			code = await Run("prepare", "start-4");
			Check("helper: restarted on trial with no answer - old files back, its added files gone, said as a crash, nothing left",
				(code == 0) && IsOld() && JobGone() && (Note() == "crashed 9.9.9") && !File.Exists(state + "/update-verify.txt"), $"exit {code} note {Note()}");

			Fresh();
			await Run("prepare", "s");
			Put(job + "/started.txt", "crashed");
			code = await Run("prepare", "s");
			Check("helper: 'crashed' from the new version - the same", (code == 0) && IsOld() && JobGone() && (Note() == "crashed 9.9.9"));

			Fresh();
			await Run("prepare", "s");
			Put(job + "/started.txt", "ok");
			code = await Run("watch");
			Check("helper: the watch hears 'ok' - it stays, the job goes, this script is replaced by the new one",
				(code == 0) && IsNew() && JobGone() && Read(script).Contains("the new helper", StringComparison.Ordinal) && (Note().Length == 0), $"exit {code}");

			Fresh();
			await Run("prepare", "s");
			Put(job + "/started.txt", "ok");
			code = await Run("prepare", "s2");
			Check("helper: closed on trial (it says 'ok' as it goes), the next start keeps it", (code == 0) && IsNew() && JobGone() && (Note().Length == 0));

			Fresh();
			await Run("prepare", "s");
			Put(job + "/new/gamerfarm-service.sh", "if then\n");
			Put(job + "/started.txt", "ok");
			code = await Run("watch");
			Check("helper: a new helper that wouldn't run is never put in - every later start would fail", (code == 0) && IsNew() && JobGone() && Read(script).EndsWith("esac", StringComparison.Ordinal));

			Fresh();
			await Run("prepare", "s");
			Put(job + "/started.txt", "crashed");
			code = await Run("watch");
			Check("helper: the watch hears 'crashed' - marked failed, and it fails the start", (code == 1) && File.Exists(job + "/failed"), $"exit {code}");

			Fresh();
			await Run("prepare", "s");
			code = await Run("watch", mainPid: "999999");
			Check("helper: the new version gone without a word - marked failed, and it fails the start", (code == 1) && File.Exists(job + "/failed"), $"exit {code}");
			Put(job + "/started.txt", "ok");
			code = await Run("prepare", "s");
			Check("helper: failed, then 'ok' as it was stopped for that - that doesn't save it: old files back",
				(code == 0) && IsOld() && JobGone() && (Note() == "crashed 9.9.9"));

			Fresh();
			Put(job + "/phase", "swapping");
			File.Move(job + "/new/gamerFarm.dll", here + "/gamerFarm.dll", true);
			File.Move(job + "/new/added.so", here + "/added.so", true);
			code = await Run("prepare", "s");
			Check("helper: stopped half way through the files - the old ones go back, and it isn't said as a crash",
				(code == 0) && IsOld() && JobGone() && (Note() == "interrupted 9.9.9"), $"exit {code} note {Note()}");

			Fresh();
			Put(here + "/gamerFarm.dll", "put in by hand");
			code = await Run("prepare", "s");
			Check("helper: the program changed while the update waited - that one stays, the update goes",
				(code == 0) && (Read(here + "/gamerFarm.dll") == "put in by hand") && (Read(here + "/gamerFarm") == "old program") && JobGone() && (Note() == "changed"));

			if (File.Exists("/proc/sys/kernel/random/boot_id")) {
				Fresh();
				await Run("prepare", "s");
				Put(job + "/boot", "another-boot");
				code = await Run("prepare", "s");
				Check("helper: the machine went down on trial - old files back, not called a crash, so that version isn't skipped",
					(code == 0) && IsOld() && JobGone() && (Note() == "interrupted 9.9.9"), $"exit {code} note {Note()}");
			}
		} finally {
			if (Directory.Exists(top)) {
				Directory.Delete(top, true);
			}
		}
	}

	private static async Task SteamIdZero(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		var fake = new FakePing(static (_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.UnprocessableEntity) { Content = new StringContent("{}") }));
		using var api = new GamerFarm.Addons.Rep4Rep.Rep4RepApi(fake) { Token = "key" };
		var found = await api.ResolveDetailedAsync(0, true, CancellationToken.None);
		Check("rep4rep: an account with no SteamID yet is never looked up or added - no POST of 0",
			(found.Id == null) && !found.Unanswered && !found.LinkedElsewhere && (fake.Calls == 0), $"{fake.Calls} calls");
	}
}

/// <summary>
/// "Skip comments worth less than", through the add-on's real step: its own settings, its loop's one step, a pretend rep4rep over
/// HTTP and a pretend app that counts what it's asked to post.
/// </summary>
static class Rep4RepMinimumChecks {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		List<GamerFarm.Addons.Rep4Rep.Rep4RepTask> Read(string body) => GamerFarm.Addons.Rep4Rep.Rep4RepApi.ReadTasks(body);
		string Task1(string id, string points) => $$"""{"requestId":"{{id}}","target":{"steamId":"7656119800000{{id.PadLeft(4, '0')}}","name":"t{{id}}"},"comment":{"id":"c{{id}}","text":"+rep {{id}}"}{{points}},"ticket":"k"}""";
		string Batch(params string[] rows) => "{\"data\":[" + string.Join(',', rows) + "]}";

		var read = Read(Batch(Task1("1", ",\"points\":12"), Task1("2", ",\"points\":\"7\""), Task1("3", ",\"points\":2.5"), Task1("4", ""), Task1("5", ",\"points\":\"lots\"")));
		Check("rep4rep minimum: a task's points are read, as a number or text; none or nonsense is no number",
			(read.Count == 5) && (read[0].Points == 12m) && (read[1].Points == 7m) && (read[2].Points == 2.5m) && (read[3].Points == null) && (read[4].Points == null)
			&& (read[2].PointsText == "2.5") && (read[3].PointsText == "?"));
		Check("rep4rep minimum: under it is skipped, at it isn't; no minimum skips nothing, not even unreadable points; with one, unreadable counts as below",
			read[1].BelowMinimum(8) && !read[1].BelowMinimum(7) && !read[0].BelowMinimum(7) && read[2].BelowMinimum(3)
			&& !read[3].BelowMinimum(0) && !read[1].BelowMinimum(0) && read[3].BelowMinimum(1) && read[4].BelowMinimum(1));

		// One step of the add-on's own loop, for an account set to this minimum, on a batch rep4rep hands out.
		List<GamerFarm.Addons.Rep4Rep.Rep4RepAddon> loaded = [];

		async Task<(int Wait, List<string> Posted, string Status, int TaskLooks, GamerFarm.Addons.Rep4Rep.Commenter C, GamerFarm.Addons.Rep4Rep.Rep4RepAddon Addon, Host H)> Step(string? minimum, string batch, ulong steamId = 76561198000000001) {
			Host h = new() { Min = minimum, SteamId = steamId };
			var addon = new GamerFarm.Addons.Rep4Rep.Rep4RepAddon();
			loaded.Add(addon);
			GamerFarm.Plugins.IPluginHost proxy = Host.Make(h);
			await addon.OnLoadAsync(proxy, CancellationToken.None);
			int looks = 0;
			var fake = new FakePing((r, _) => {
				string url = r.RequestUri!.ToString();
				looks += url.Contains("/tasks?", StringComparison.Ordinal) ? 1 : 0;
				h.Sent.Add($"{r.Method} {url}");

				return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(
					url.Contains("/tasks?", StringComparison.Ordinal) ? batch : """{"data":[{"steamId":"76561198000000001"}]}""") });
			});
			typeof(GamerFarm.Addons.Rep4Rep.Rep4RepAddon).GetProperty("Api", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(addon, new GamerFarm.Addons.Rep4Rep.Rep4RepApi(fake) { Token = "key" });
			// The add-on's own, whose loop is in its long first wait by now - it won't step while this does.
			var c = addon.Of("main")!;

			for (int i = 0; (i < 500) && (c.Status.Length == 0); i++) {
				await Task.Delay(10);
			}

			Type t = typeof(GamerFarm.Addons.Rep4Rep.Commenter);
			t.GetField("_forceNext", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(c, true);
			int wait = await (Task<int>) t.GetMethod("StepAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(c, [CancellationToken.None])!;

			return (wait, h.Posted, c.Status, looks, c, addon, h);
		}

		string mixed = Batch(Task1("1", ",\"points\":5"), Task1("2", ",\"points\":7"), Task1("3", ",\"points\":9"));
		string sorted = Batch(Task1("3", ",\"points\":9"), Task1("2", ",\"points\":7"), Task1("1", ",\"points\":5"));

		var below = await Step("8", mixed);
		Check("rep4rep minimum: tasks below it are skipped, and the first worth enough is posted", below.Posted.SequenceEqual(["+rep 3"]), string.Join('|', below.Posted));
		var atMin = await Step("7", Batch(Task1("1", ",\"points\":5"), Task1("2", ",\"points\":7")));
		Check("rep4rep minimum: a task at exactly the minimum is posted", atMin.Posted.SequenceEqual(["+rep 2"]), string.Join('|', atMin.Posted));
		var off = await Step("0", Batch(Task1("1", ",\"points\":1"), Task1("2", "")));
		Check("rep4rep minimum: the default, 0, posts everything - the lowest paid, and one with no points", off.Posted.SequenceEqual(["+rep 1"]), string.Join('|', off.Posted));
		var noSetting = await Step(null, Batch(Task1("2", "")));
		Check("rep4rep minimum: moved from 1.8.x with no such setting - the default, nothing skipped", noSetting.Posted.SequenceEqual(["+rep 2"]), string.Join('|', noSetting.Posted));
		var unreadable = await Step("1", Batch(Task1("2", "")));
		Check("rep4rep minimum: with a minimum set, unreadable points aren't posted", unreadable.Posted.Count == 0, string.Join('|', unreadable.Posted));

		var allLow = await Step("100", sorted);
		Check("rep4rep minimum: every task below it - nothing posted or counted, says it's waiting for better-paying tasks",
			(allLow.Posted.Count == 0) && (allLow.C.PostsToday == 0) && allLow.Status.Contains("waiting for better-paying tasks (at least 100 points)", StringComparison.Ordinal), allLow.Status);
		Check("rep4rep minimum: and waits as long as with no tasks at all, one look - no tight loop", (allLow.Wait >= 30 * 60) && (allLow.TaskLooks == 1), $"{allLow.Wait}s, {allLow.TaskLooks} looks");
		Check("rep4rep minimum: said once per look at debug level, however many tasks", allLow.H.Debugs.Count(static d => d.Contains("worth less than", StringComparison.Ordinal)) == 1, string.Join('|', allLow.H.Debugs));
		string summary = await allLow.Addon.CommandAsync(["status"]);
		Check("rep4rep minimum: the status says it too", summary.Contains("waiting for better-paying tasks", StringComparison.Ordinal), summary);
		GamerFarm.Plugins.PluginPage tab = await allLow.Addon.RenderAsync(null);
		Check("rep4rep minimum: and the tab", tab.Blocks.Any(static b => b.Rows?.Any(static r => r.Cells.Any(static c => c.Contains("waiting for better-paying tasks", StringComparison.Ordinal))) == true));
		var empty = await Step("100", Batch());
		Check("rep4rep minimum: no tasks at all still says just that, not 'waiting for better-paying ones'", empty.Status.Contains("no task available", StringComparison.Ordinal), empty.Status);
		var blockedOnly = await Step("1", Batch("""{"requestId":"9","target":{"steamId":"76561198000000009","name":"t9"},"comment":{"id":"c9","text":"add me please"},"points":50,"ticket":"k"}"""));
		Check("rep4rep minimum: only blocked comments isn't waiting for better pay", (blockedOnly.Posted.Count == 0) && blockedOnly.Status.Contains("no task available", StringComparison.Ordinal), blockedOnly.Status);

		var list = await Step("8", mixed);
		string tasks = await list.Addon.CommandAsync(["tasks", "main"]);
		string[] rows = tasks.Split('\n');
		Check("rep4rep tasks: each task's points, and the ones skipped marked",
			rows.Any(static r => r.Contains("5 points", StringComparison.Ordinal) && r.Contains("(skipped: worth less than 8)", StringComparison.Ordinal))
			&& rows.Any(static r => r.Contains("9 points", StringComparison.Ordinal) && !r.Contains("skipped", StringComparison.Ordinal)), tasks);
		GamerFarm.Plugins.PluginPage page = await list.Addon.RenderAsync("tasks:main");
		var table = page.Blocks.First(static b => b.Rows != null).Rows!;
		Check("rep4rep tab: the points shown, a skipped one marked with no Post button, the others with one",
			table.Any(static r => (r.Cells[1] == "5") && (r.Cells[3] == "skipped: worth less than 8") && (r.Button == null))
			&& table.Any(static r => (r.Cells[1] == "9") && (r.Cells[3].Length == 0) && (r.Button != null)));
		string byHand = await list.C.PostNowAsync("1", CancellationToken.None);
		Check("rep4rep post: a task below the minimum can't be posted by hand, like a blocked one",
			byHand.Contains("less than this account's minimum of 8", StringComparison.Ordinal) && !list.H.Posted.Contains("+rep 1"), byHand);

		// 'rep4rep tasks' on an account that isn't signed in yet: no SteamID, so nothing is asked, and it says why.
		var notIn = await Step("0", mixed, 0);
		string notSigned = await notIn.Addon.CommandAsync(["tasks", "main"]);
		Check("rep4rep tasks: an account not signed in yet says so, not 'isn't registered', and rep4rep is never sent a SteamID of 0",
			notSigned.Contains("main isn't signed in yet", StringComparison.Ordinal) && !notSigned.Contains("registered", StringComparison.Ordinal)
			&& !notIn.H.Sent.Any(static c => c.StartsWith("POST", StringComparison.Ordinal) || c.Contains("/steam-profiles", StringComparison.Ordinal)), notSigned + " | " + string.Join(", ", notIn.H.Sent));

		foreach (var addon in loaded) {
			await addon.OnUnloadAsync();
		}
	}

	/// <summary>The app, as far as these checks go: one account signed in, its settings, and every comment it's asked to post.</summary>
	sealed class Host {
		public string? Min;
		public ulong SteamId = 76561198000000001;
		public readonly List<string> Posted = [], Debugs = [], Sent = [];

		public static GamerFarm.Plugins.IPluginHost Make(Host h) {
			GamerFarm.Plugins.IPluginHost p = DispatchProxy.Create<GamerFarm.Plugins.IPluginHost, HostProxy>();
			((HostProxy) (object) p).Me = h;

			return p;
		}

		public GamerFarm.Plugins.IPluginAccount Account() {
			GamerFarm.Plugins.IPluginAccount p = DispatchProxy.Create<GamerFarm.Plugins.IPluginAccount, AccountProxy>();
			((AccountProxy) (object) p).Me = this;

			return p;
		}
	}

	class HostProxy : DispatchProxy {
		public Host Me = null!;

		protected override object? Invoke(MethodInfo? m, object?[]? a) {
			switch (m!.Name) {
				case "get_AppVersion": return "9.9.9";
				case "get_Language": return "en";
				case "get_Accounts": return new[] { Me.Account() };
				case "Account": return (string) a![0]! == "main" ? Me.Account() : null;
				case "CanComment": return new GamerFarm.Plugins.PluginCommentCheck(true, "", null, 0, 25);
				case "Setting":
					return (string) a![0]! switch {
						GamerFarm.Addons.Rep4Rep.Rep4RepAddon.SetMinPoints when a.Length == 2 => Me.Min ?? "",
						GamerFarm.Addons.Rep4Rep.Rep4RepAddon.SetOn => "true",
						GamerFarm.Addons.Rep4Rep.Rep4RepAddon.SetKey => "key",
						GamerFarm.Addons.Rep4Rep.Rep4RepAddon.SetBlockList => GamerFarm.Addons.Rep4Rep.BlockList.Default,
						_ => ""
					};
				case "PostProfileCommentAsync":
					Me.Posted.Add((string) a![2]!);

					return Task.FromResult(new GamerFarm.Plugins.PluginCommentResult(GamerFarm.Plugins.PluginCommentOutcome.Posted));
				case "Log" or "Debug" or "Info" or "Notify":
					Me.Debugs.Add(a?.OfType<string>().LastOrDefault() ?? "");

					return null;
			}

			Type r = m.ReturnType;

			if (r == typeof(Task)) {
				return Task.CompletedTask;
			}

			if (r.IsGenericType && (r.GetGenericTypeDefinition() == typeof(Task<>))) {
				Type v = r.GetGenericArguments()[0];

				return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(v).Invoke(null, [v.IsValueType ? Activator.CreateInstance(v) : null]);
			}

			return r.IsValueType && (r != typeof(void)) ? Activator.CreateInstance(r) : null;
		}
	}

	class AccountProxy : DispatchProxy {
		public Host Me = null!;

		protected override object? Invoke(MethodInfo? m, object?[]? a) => m!.Name switch {
			"get_Name" => "main",
			"get_SteamId" => Me.SteamId,
			"get_IsOnline" => Me.SteamId != 0,
			"get_IsPaused" => false,
			_ => m.ReturnType.IsValueType && (m.ReturnType != typeof(void)) ? Activator.CreateInstance(m.ReturnType) : null
		};
	}
}

/// <summary>
/// 1.9.1: add-ons answering trade offers (IPluginHost.AddTradeJudge, Modules/Trading.Addons.cs). Pretend add-ons, a pretend
/// Steam - nothing reaches Steam. What's checked is what the app enforces whatever an add-on says.
/// </summary>
static class AddonTradeChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");
		const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
		const ulong Me = 76561198000000500UL, Stranger = 76561198000000501UL, Mine = 76561198000000502UL;

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-addontrades-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		GamerFarm.Config.GlobalConfig wasLive = GamerFarm.Config.Live.Global;
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		TimeSpan wasJudgeLimit = GamerFarm.Plugins.PluginHost.TradeJudgeLimit;
		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { WebEnabled = false, PluginsEnabled = true, DisabledPlugins = [] };
		var mgr = new GamerFarm.Core.BotManager(GamerFarm.Config.Live.Global);
		List<GamerFarm.Core.Bot> bots = [];
		var known = (System.Collections.IDictionary) typeof(GamerFarm.Core.Bot).Assembly.GetType("GamerFarm.Core.SteamNames")!
			.GetField("Known", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
		known[Stranger] = ("A Stranger", DateTime.UtcNow);
		known[Mine] = ("My Other", DateTime.UtcNow);
		MethodInfo checkAsync = typeof(GamerFarm.Modules.Trading).GetMethod("CheckAsync", Inst)!;

		GamerFarm.Core.TradeOffers.Item Card(ulong asset, uint game = 440, string name = "Scout", bool tradable = true, bool described = true) =>
			new(753, "6", asset, 1000 + asset, 0, 1, described ? "Team Fortress 2 Trading Card" : "", described ? name : "", described ? game : 0, described, "", described ? $"{game}-{name}" : "",
				described ? GamerFarm.Core.SpareKind.Card : GamerFarm.Core.SpareKind.Other, tradable && described, tradable && described);
		GamerFarm.Core.TradeOffers.Item Gems(ulong asset, uint amount) =>
			new(753, "6", asset, 667924416, 0, amount, "Steam Gems", "Gems", 0, true, "", "753-Gems", GamerFarm.Core.SpareKind.Gems, true, false);
		GamerFarm.Core.TradeOffers.Offer Offer(ulong id, List<GamerFarm.Core.TradeOffers.Item> give, List<GamerFarm.Core.TradeOffers.Item> get, ulong from = Stranger, int confirmation = 0) =>
			new(id, from, GamerFarm.Core.TradeOffers.Active, false, null, give, get, confirmation, "hi", DateTime.UtcNow.AddMinutes(-3));

		// One account's trade loop, against a pretend Steam: what it would send, and confirm.
		AddonRig Make(Action<GamerFarm.Config.BotConfig>? setup = null, TimeSpan? hold = null, bool holdUnknown = false, bool phone = true) {
			var cfg = new GamerFarm.Config.BotConfig { AddonTrades = true, LegitMode = false, TradeDelayMinMinutes = 0, TradeDelayMaxMinutes = 0, AcceptDonations = true };
			setup?.Invoke(cfg);
			var bot = new GamerFarm.Core.Bot("addon-trades-" + bots.Count, cfg);
			bots.Add(bot);
			typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(bot, Me);
			var trading = new GamerFarm.Modules.Trading(bot);
			List<string> posts = [];
			List<ulong> confirms = [];
			List<GamerFarm.Core.TradeOffers.Offer> live = [];
			void Seam(string name, object value) => typeof(GamerFarm.Modules.Trading).GetProperty(name, Inst)!.SetValue(trading, value);
			Seam("ReadOffers", (Func<CancellationToken, Task<List<GamerFarm.Core.TradeOffers.Offer>?>>) (_ => Task.FromResult<List<GamerFarm.Core.TradeOffers.Offer>?>([.. live])));
			Seam("ReadHold", (Func<ulong, string, CancellationToken, Task<TimeSpan?>>) ((_, _, _) => Task.FromResult<TimeSpan?>(holdUnknown ? null : hold ?? TimeSpan.Zero)));
			Seam("Post", (Func<Uri, Dictionary<string, string>, CancellationToken, Task<string?>>) ((u, form, _) => {
				string path = u.AbsolutePath;
				lock (posts) {
					posts.Add(path);
				}

				return Task.FromResult<string?>(path.EndsWith("/accept", StringComparison.Ordinal)
					? (phone ? "{\"needs_mobile_confirmation\":true}" : "{\"tradeid\":\"999\"}")
					: $"{{\"tradeofferid\":\"{path.Split('/')[2]}\"}}");
			}));
			Seam("Confirm", (Func<ulong, CancellationToken, Task<bool>>) ((id, _) => {
				confirms.Add(id);
				return Task.FromResult(true);
			}));
			Seam("AnswerPause", (Func<TimeSpan>) (() => TimeSpan.Zero));
			return new AddonRig(trading, bot, posts, confirms, live);
		}

		async Task Look(AddonRig r) => await (Task) checkAsync.Invoke(r.Trading, [true, CancellationToken.None])!;
		long Mark() => GamerFarm.Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		List<string> Lines(long mark, string bot) => [.. GamerFarm.Log.Since(mark).Where(e => e.Source == bot).Select(static e => e.Said.ToEnglish())];

		try {
			await GamerFarm.Plugins.PluginHost.UnloadAllAsync();
			await GamerFarm.Plugins.PluginHost.LoadAllAsync(mgr, CancellationToken.None);   // an empty folder: nothing loaded, _mgr set

			// ── no add-on installed: everything as before ──
			Check("add-on trades: with no add-on loaded, nothing judges trade offers", !GamerFarm.Plugins.PluginHost.HasTradeJudges);
			AddonRig plain = Make();
			plain.Live.AddRange([Offer(101, [Card(1)], [Gems(2, 500)]), Offer(102, [], [Card(3)])]);
			await Look(plain);
			Check("add-on trades: no add-on - an offer nobody decided is left for you; a donation is still accepted, as before",
				plain.Posts.SequenceEqual(["/tradeoffer/102/accept"]), string.Join(",", plain.Posts));
			AddonRig plainDecline = Make(c => c.DeclineOtherTrades = true);
			plainDecline.Live.Add(Offer(103, [Card(1)], [Gems(2, 500)]));
			await Look(plainDecline);
			Check("add-on trades: no add-on - \"Decline everything else\" still declines it, as before", plainDecline.Posts.SequenceEqual(["/tradeoffer/103/decline"]), string.Join(",", plainDecline.Posts));

			// ── two pretend add-ons, each with a judge ──
			foreach (Type t in new[] { typeof(TJudgeA), typeof(TJudgeB) }) {
				await GamerFarm.Plugins.PluginHost.StartAsync(t, t.Name + ".dll", CancellationToken.None);
			}

			Check("add-on trades: two add-ons with a judge each are loaded", GamerFarm.Plugins.PluginHost.HasTradeJudges && (GamerFarm.Plugins.PluginHost.Running.Count == 2),
				string.Join(",", GamerFarm.Plugins.PluginHost.Running.Select(static r => r.Name)));
			TJ.Reset();
			GamerFarm.Plugins.PluginTradeOffer handed = GamerFarm.Modules.Trading.ForAddons("main",
				Offer(150, [Card(1)], [Gems(2, 500)]) with { HoldUntil = DateTime.UtcNow.AddDays(2).AddMinutes(-1) }, DateTime.UtcNow);
			Check("add-on trades: the offer handed over - the account, partner, note, items with their kind, tradable and market name; lists it can't change",
				handed is { Account: "main", OfferId: 150, PartnerSteamId: Stranger, Message: "hi", TradeHoldDays: 2, Created: not null }
				&& handed.Giving is System.Collections.ObjectModel.ReadOnlyCollection<GamerFarm.Plugins.PluginTradeItem>
				&& handed.Giving[0] is { AssetId: 1, Kind: GamerFarm.Plugins.PluginTradeItemKind.Card, Tradable: true, MarketHashName: "440-Scout", GameAppId: 440, AppId: 753, ContextId: "6" }
				&& handed.Receiving[0] is { Kind: GamerFarm.Plugins.PluginTradeItemKind.Gems, Amount: 500 });

			// The value a judge needs: Steam's gem type, the account's set size and wallet.
			GamerFarm.Core.TradeOffers.Item gooCard = Card(190) with { GooType = 7, GooBorder = 1 };
			GamerFarm.Plugins.PluginTradeOffer gooHanded = GamerFarm.Modules.Trading.ForAddons("main",
				Offer(190, [gooCard], [Gems(2, 500)]), DateTime.UtcNow);
			Check("plugin API: Steam's gem value type and border colour reach a trade judge with the item",
				gooHanded.Giving[0] is { GooType: 7, GooBorder: 1 }, $"{gooHanded.Giving[0]}");

			using System.Text.Json.JsonDocument gooDoc = System.Text.Json.JsonDocument.Parse(
				"""{"owner_actions":[{"link":"javascript:GetGooValue('6','123','440','7','1')"}]}""");
			Check("plugin API: a GooValue owner action is read from Steam's item description",
				GamerFarm.Core.Spare.GooOf(gooDoc.RootElement) == (7, 1), $"{GamerFarm.Core.Spare.GooOf(gooDoc.RootElement)}");

			var apiHost = new GamerFarm.Plugins.Host(mgr, "api-values");
			Check("plugin API: an item without a GooValue type has no gem value to ask Steam for",
				await apiHost.GemValueAsync(new GamerFarm.Plugins.PluginTradeItem(753, "6", 1, 1, 1, 1, "Scout", "440-Scout",
					"Trading Card", GamerFarm.Plugins.PluginTradeItemKind.Card, true, true, 440, true), CancellationToken.None) is null);

			GamerFarm.Plugins.PluginCardSet shape = new(440, "Team Fortress 2", 6, 2);
			Check("plugin API: a card set gives its game, size and how many cards the account holds",
				shape is { AppId: 440, Game: "Team Fortress 2", SetSize: 6, Owned: 2 }, $"{shape}");

			// 2.0.3: a plugin built for 2.0.2 or before still finds PluginTradeItem's 14-value constructor and Deconstruct.
			Type gemTradeItem = typeof(GamerFarm.Plugins.PluginTradeItem);
			Check("plugin API: PluginTradeItem keeps the constructor and Deconstruct of 2.0.2 - the gem type and border are properties",
				gemTradeItem.GetConstructors().Select(static c => c.GetParameters().Length).SequenceEqual([14])
				&& gemTradeItem.GetMethods().Where(static m => m.Name == "Deconstruct").Select(static m => m.GetParameters().Length).SequenceEqual([14])
				&& (gemTradeItem.GetProperty("GooType")?.SetMethod?.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit)) == true),
				string.Join(",", gemTradeItem.GetConstructors().Select(static c => c.GetParameters().Length)));

			// 2.0.3: gem values a judge gets without an ask - gems, sacks, a value already kept - and none for what can't be one.
			GamerFarm.Plugins.PluginTradeItem GemItem(GamerFarm.Plugins.PluginTradeItemKind kind, uint game, int gooType, uint app = 753) =>
				new(app, "6", 1, 1, 1, 1, "x", $"{game}-x", "", kind, true, true, game, true) { GooType = gooType };
			GamerFarm.Core.SteamGems.Remember(new GamerFarm.Core.SpareItem(0, 99001, GamerFarm.Core.SpareKind.Background, "", "", true, true, GooType: 3), 15);
			GamerFarm.Core.SteamGems.Remember(new GamerFarm.Core.SpareItem(0, 99002, GamerFarm.Core.SpareKind.Background, "", "", true, true, GooType: 3), 0);
			Check("plugin API: gems are 1 each and a sack 1000, with no ask",
				(await apiHost.GemValueAsync(GemItem(GamerFarm.Plugins.PluginTradeItemKind.Gems, 0, 0)) == 1)
				&& (await apiHost.GemValueAsync(GemItem(GamerFarm.Plugins.PluginTradeItemKind.GemSack, 0, 0)) == 1000));
			Check("plugin API: a gem value the app already keeps is answered from it; one Steam said is 0 is null and never asked again",
				(await apiHost.GemValueAsync(GemItem(GamerFarm.Plugins.PluginTradeItemKind.Background, 99001, 3)) == 15)
				&& (await apiHost.GemValueAsync(GemItem(GamerFarm.Plugins.PluginTradeItemKind.Background, 99002, 3)) is null));
			Check("plugin API: a game's own item (not appID 753) has no gem value, whatever it says",
				await apiHost.GemValueAsync(GemItem(GamerFarm.Plugins.PluginTradeItemKind.Other, 99001, 3, app: 730)) is null);
			Check("plugin API: with no account online, an unknown gem value is null - nothing is asked",
				await apiHost.GemValueAsync(GemItem(GamerFarm.Plugins.PluginTradeItemKind.Background, 99003, 3)) is null);

			// 2.0.3: the account a gem-value ask goes out on - a robot, online and signed in; never a human-mode one.
			const BindingFlags GemInst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
			GamerFarm.Core.Bot GemBot(string name, bool human, bool online) {
				var b = new GamerFarm.Core.Bot(name, new GamerFarm.Config.BotConfig { LegitMode = human });
				bots.Add(b);
				if (online) {
					typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(b, GamerFarm.Core.BotState.Online);
					typeof(GamerFarm.Core.WebSession).GetProperty("Ready")!.SetValue(typeof(GamerFarm.Core.Bot).GetProperty("Web", GemInst)!.GetValue(b), true);
				}
				return b;
			}
			GamerFarm.Core.Bot gemHuman = GemBot("gem-human", human: true, online: true);
			GamerFarm.Core.Bot gemRobotOff = GemBot("gem-robot-off", human: false, online: false);
			GamerFarm.Core.Bot gemRobot = GemBot("gem-robot", human: false, online: true);
			Check("plugin API: a gem-value ask never goes out on a human-mode account - with only that one online, none is made",
				GamerFarm.Plugins.Host.GemAsker([gemHuman, gemRobotOff]) is null);
			Check("plugin API: a gem-value ask goes out on an online robot account, even with a human-mode one listed first",
				GamerFarm.Plugins.Host.GemAsker([gemHuman, gemRobotOff, gemRobot]) == gemRobot);

			// 2.0.3: the wallet, as the market's own price writes its currency.
			var gemAccountView = typeof(GamerFarm.Plugins.Host).GetNestedType("AccountView", BindingFlags.NonPublic)!;
			GamerFarm.Plugins.IPluginAccount GemView(GamerFarm.Core.Bot b) => (GamerFarm.Plugins.IPluginAccount) Activator.CreateInstance(gemAccountView, b)!;
			bool gemNoWallet = GemView(gemRobot) is { WalletCurrency: "", WalletCents: -1 };
			typeof(GamerFarm.Core.Bot).GetProperty("WalletCurrency")!.SetValue(gemRobot, SteamKit2.ECurrencyCode.EUR);
			typeof(GamerFarm.Core.Bot).GetProperty("WalletCents")!.SetValue(gemRobot, (long?) 1234);
			Check("plugin API: the wallet - empty and -1 until Steam says, then its currency the way a market price says it, and its cents",
				gemNoWallet && GemView(gemRobot) is { WalletCurrency: "EUR", WalletCents: 1234 }
				&& (GamerFarm.Core.MarketQuotes.Code((int) SteamKit2.ECurrencyCode.EUR) == "EUR"), $"{GemView(gemRobot).WalletCurrency}");

			// 2.0.3: a card set, end to end: the set the app read off the market, and the account's normal cards of it -
			// gemHeld in inventory 753 under their market names, a foil not counted, another game's card not counted.
			var gemSetMarket = new FakeSetMarket();
			gemSetMarket.AddSet(99440, "Set Game", 6, 9, 10);
			string gemSetFile = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "setfinder.json");
			var gemSetReader = new GamerFarm.Core.SetFinder(gemSetFile, gemSetMarket.Get);
			for (int i = 0; i < 6; i++) {
				await gemSetReader.BatchAsync(DateTime.UtcNow.AddMinutes(i - 10), CancellationToken.None);
			}
			GamerFarm.Core.CacheJournal.WriteAll();   // 2.1.1: the way out writes what waited for the round of saves
			typeof(GamerFarm.Core.SetFinder).GetField("_shared", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, null);   // read from its file, as after a restart
			File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "invvalue-gem-robot.json"), System.Text.Json.JsonSerializer.Serialize(new {
				ReadAt = DateTime.UtcNow.Ticks,
				Games = new object[] { new { App = 753, Game = "Steam", Items = new Dictionary<string, int[]> {
					["99440-Card 1"] = [1, 5], ["99440-Card 2"] = [3, 5], ["99440-Card 3 (Foil)"] = [1, 5], ["99441-Card 4"] = [1, 5] } } }
			}));
			Type gemInvType = typeof(GamerFarm.Core.InventoryValue);
			gemInvType.GetMethod("LoadSnapshot", GemInst)!.Invoke(gemRobot.Inventory, [TimeSpan.FromHours(6)]);
			gemInvType.GetMethod("Recount", GemInst)!.Invoke(gemRobot.Inventory, []);
			var gemHeld = gemRobot.Inventory.HeldCounts(753, ["99440-Card 1", "99440-Card 2", "99440-Card 3", "99440-Card 9"]);
			Check("plugin API: what an account holds of some cards - from inventory 753, only the names asked about, foils apart",
				(gemHeld.Count == 2) && (gemHeld["99440-Card 1"] == 1) && (gemHeld["99440-Card 2"] == 3) && (gemRobot.Inventory.HeldCounts(99440, ["99440-Card 1"]).Count == 0),
				string.Join(",", gemHeld.Select(static h => $"{h.Key}={h.Value}")));
			var gemCardSet = GemView(gemRobot).CardSet(99440);
			Check("plugin API: CardSet - the set's game and size from what the app read, and the 2 different normal cards this account holds",
				gemCardSet is { AppId: 99440, Game: "Set Game", SetSize: 6, Owned: 2 }, $"{gemCardSet}");
			Check("plugin API: CardSet is null for a game whose set the app hasn't read, and for no game",
				(GemView(gemRobot).CardSet(99441) is null) && (GemView(gemRobot).CardSet(0) is null));

			// ── the judges together (PluginHost) ──
			async Task<GamerFarm.Plugins.PluginHost.Judged> Judge() => await GamerFarm.Plugins.PluginHost.JudgeTradeAsync(() => handed, CancellationToken.None);
			TJ.A = (_, _) => Task.FromResult(GamerFarm.Plugins.PluginTradeAnswer.Accept("12 gems a card"));
			var oneAccepts = await Judge();
			TJ.B = (_, _) => Task.FromResult(GamerFarm.Plugins.PluginTradeAnswer.Accept("fine by me"));
			var bothAccept = await Judge();
			TJ.B = (_, _) => Task.FromResult(GamerFarm.Plugins.PluginTradeAnswer.Decline("too cheap"));
			var disagree = await Judge();
			TJ.A = (_, _) => Task.FromResult(GamerFarm.Plugins.PluginTradeAnswer.Leave());
			var oneDeclines = await Judge();
			TJ.B = (_, _) => Task.FromResult(GamerFarm.Plugins.PluginTradeAnswer.Leave("not mine"));
			var bothLeave = await Judge();
			Check("add-on trades: one accepts, the other leaves - Accept, with that add-on's name and reason",
				oneAccepts is { Kind: GamerFarm.Plugins.PluginHost.JudgedKind.Accept, Plugins: "tj-a", Reason: "12 gems a card" }, $"{oneAccepts}");
			Check("add-on trades: both accept - Accept, both named", bothAccept is { Kind: GamerFarm.Plugins.PluginHost.JudgedKind.Accept, Plugins: "tj-a, tj-b" }, $"{bothAccept}");
			Check("add-on trades: one accepts, one declines - they disagree: neither", disagree.Kind == GamerFarm.Plugins.PluginHost.JudgedKind.Unsure, $"{disagree}");
			Check("add-on trades: one declines, the other leaves - Decline", oneDeclines is { Kind: GamerFarm.Plugins.PluginHost.JudgedKind.Decline, Plugins: "tj-b", Reason: "too cheap" }, $"{oneDeclines}");
			Check("add-on trades: both leave - no opinion: the app does as it would anyway", bothLeave.Kind == GamerFarm.Plugins.PluginHost.JudgedKind.None, $"{bothLeave}");
			TJ.A = (_, _) => throw new InvalidOperationException("judge blew up");
			var threw = await Judge();
			TJ.A = (_, _) => Task.FromResult<GamerFarm.Plugins.PluginTradeAnswer>(null!);
			var gaveNull = await Judge();
			TJ.A = async (_, _) => { await Task.Yield(); throw new InvalidOperationException("thrown after an await"); };
			var threwLater = await Judge();
			GamerFarm.Plugins.PluginHost.TradeJudgeLimit = TimeSpan.FromSeconds(1);
			TJ.A = (_, _) => { TJ.Gate.Wait(TimeSpan.FromSeconds(20)); return Task.FromResult(GamerFarm.Plugins.PluginTradeAnswer.Accept("late")); };
			var timer = System.Diagnostics.Stopwatch.StartNew();
			var hung = await Judge();
			timer.Stop();
			Check("add-on trades: a judge that throws (before or after an await) or hands back nothing - Leave for it, and the offer left alone (Unsure), nothing crashes",
				(threw.Kind == GamerFarm.Plugins.PluginHost.JudgedKind.Unsure) && (gaveNull.Kind == GamerFarm.Plugins.PluginHost.JudgedKind.Unsure)
				&& (threwLater.Kind == GamerFarm.Plugins.PluginHost.JudgedKind.Unsure) && threw.Why.Contains("tj-a", StringComparison.Ordinal), $"{threw} {gaveNull} {threwLater}");
			Check("add-on trades: a judge that blocks past its time - Leave for it (Unsure) once the time is up, the caller isn't held",
				(hung.Kind == GamerFarm.Plugins.PluginHost.JudgedKind.Unsure) && (timer.Elapsed < TimeSpan.FromSeconds(5)), $"{hung} {timer.Elapsed.TotalSeconds:0.0}s");
			TJ.A = (_, _) => Task.FromResult(GamerFarm.Plugins.PluginTradeAnswer.Accept("line one\nline two\t" + new string('x', 1000)));
			var tidy = await Judge();
			Check("add-on trades: a judge's reason is one line, at most 300 characters", (tidy.Reason.Length <= GamerFarm.Plugins.PluginHost.MaxReason)
				&& !tidy.Reason.Any(char.IsControl) && tidy.Reason.StartsWith("line one line two", StringComparison.Ordinal), tidy.Reason[..Math.Min(40, tidy.Reason.Length)]);

			// ── the trade loop ──
			GamerFarm.Plugins.PluginHost.TradeJudgeLimit = TimeSpan.FromSeconds(10);
			TJ.Reset();
			TJ.A = (_, _) => Task.FromResult(GamerFarm.Plugins.PluginTradeAnswer.Accept("12 gems a card"));

			// Switched off on the account: nobody is asked.
			AddonRig off = Make(c => c.AddonTrades = false);
			off.Live.Add(Offer(201, [Card(1)], [Gems(2, 500)]));
			await Look(off);
			Check("add-on trades: \"Let add-ons answer trade offers\" off (the default) - no add-on is even asked, the offer is left for you",
				(TJ.AskedA == 0) && (TJ.AskedB == 0) && (off.Posts.Count == 0) && !new GamerFarm.Config.BotConfig().AddonTrades, $"{TJ.AskedA} {string.Join(",", off.Posts)}");

			// Accepted - but a stranger's trade that wants confirming waits for the owner.
			long mark = Mark();
			AddonRig yes = Make();
			yes.Live.Add(Offer(202, [Card(1)], [Gems(2, 500)]));
			await Look(yes);
			List<string> yesSaid = Lines(mark, yes.Bot.Name);
			Check("add-on trades: an add-on's accept - asked, asked again right before, then accepted", (TJ.AskedA == 2) && yes.Posts.SequenceEqual(["/tradeoffer/202/accept"]),
				$"{TJ.AskedA} {string.Join(",", yes.Posts)}");
			Check("add-on trades: ...from a stranger, Steam wanting it confirmed: not confirmed - it waits for your phone", yes.Confirms.Count == 0);
			Check("add-on trades: ...and the log says which add-on, and why", yesSaid.Any(static l => l.StartsWith("offer ", StringComparison.Ordinal) && l.EndsWith(" accepted for add-on tj-a · 12 gems a card", StringComparison.Ordinal)),
				string.Join(" | ", yesSaid));
			Check("add-on trades: ...and the wait said it's an add-on's", yesSaid.Any(static l => l.Contains("(an add-on accepts it:", StringComparison.Ordinal)), string.Join(" | ", yesSaid));

			AddonRig yesConfirm = Make(c => c.AddonTradesConfirm = true);
			yesConfirm.Live.Add(Offer(203, [Card(1)], [Gems(2, 500)]));
			await Look(yesConfirm);
			Check("add-on trades: \"Confirm add-on accepts from strangers\" on - then it is confirmed here", yesConfirm.Posts.SequenceEqual(["/tradeoffer/203/accept"]) && yesConfirm.Confirms.SequenceEqual([203UL]),
				string.Join(",", yesConfirm.Posts));
			Check("add-on trades: \"Confirm add-on accepts from strangers\" is off by default, advanced, shown only under the switch, and warned about",
				!new GamerFarm.Config.BotConfig().AddonTradesConfirm && GamerFarm.Config.Settings.FindBot("AddonTradesConfirm") is { Advanced: true, ShowWhen: "AddonTrades=true" } confirmDef
				&& confirmDef.Tooltip.StartsWith("DANGEROUS", StringComparison.Ordinal) && GamerFarm.Config.Settings.FindBot("AddonTrades") is { Kind: GamerFarm.Config.SettingKind.Bool });
			Check("add-on trades: both settings stay as they are when another account's settings are copied over",
				GamerFarm.Core.SettingsCopy.KeptAsTheyAre.Contains("AddonTrades") && GamerFarm.Core.SettingsCopy.KeptAsTheyAre.Contains("AddonTradesConfirm"));

			// The wait: nothing at once, and the answer it queued on stands until it's due.
			TJ.Reset();
			TJ.A = (_, _) => Task.FromResult(GamerFarm.Plugins.PluginTradeAnswer.Accept("ok"));
			AddonRig waits = Make(c => { c.TradeDelayMinMinutes = 30; c.TradeDelayMaxMinutes = 40; });
			waits.Live.Add(Offer(204, [Card(1)], [Gems(2, 500)]));
			await Look(waits);
			await Look(waits);
			Check("add-on trades: an add-on's offer waits like any other - nothing sent at once, and not asked again at every look while it waits",
				(waits.Posts.Count == 0) && (waits.Trading.WaitingCount == 1) && (TJ.AskedA == 1), $"{waits.Posts.Count} {waits.Trading.WaitingCount} {TJ.AskedA}");

			// The answer changed by the time it's due: left alone.
			TJ.Reset();
			TJ.A = (_, _) => Task.FromResult(TJ.AskedA == 1 ? GamerFarm.Plugins.PluginTradeAnswer.Accept("now") : GamerFarm.Plugins.PluginTradeAnswer.Leave("changed my mind"));
			mark = Mark();
			AddonRig changed = Make(c => c.DeclineOtherTrades = true);
			changed.Live.Add(Offer(205, [Card(1)], [Gems(2, 500)]));
			await Look(changed);
			Check("add-on trades: judged again right before acting - a different answer leaves it (not accepted, not declined), and says so",
				(changed.Posts.Count == 0) && (changed.Trading.WaitingCount == 0) && Lines(mark, changed.Bot.Name).Any(static l => l.EndsWith("· left alone · the add-on's answer changed", StringComparison.Ordinal)),
				string.Join(",", changed.Posts) + " | " + string.Join(" | ", Lines(mark, changed.Bot.Name)));

			// Decline.
			TJ.Reset();
			TJ.A = (_, _) => Task.FromResult(GamerFarm.Plugins.PluginTradeAnswer.Decline("lowball"));
			mark = Mark();
			AddonRig no = Make();
			no.Live.Add(Offer(206, [Card(1)], [Gems(2, 5)]));
			await Look(no);
			Check("add-on trades: an add-on's decline - declined (even with \"Decline everything else\" off), logged with its name and reason",
				no.Posts.SequenceEqual(["/tradeoffer/206/decline"]) && Lines(mark, no.Bot.Name).Any(static l => l.EndsWith(" declined for add-on tj-a · lowball", StringComparison.Ordinal)),
				string.Join(",", no.Posts) + " | " + string.Join(" | ", Lines(mark, no.Bot.Name)));

			// Failures and disagreement never decline - not even under "Decline everything else".
			TJ.Reset();
			TJ.A = (_, _) => throw new InvalidOperationException("boom");
			AddonRig crashed = Make(c => c.DeclineOtherTrades = true);
			crashed.Live.Add(Offer(207, [Card(1)], [Gems(2, 500)]));
			await Look(crashed);
			GamerFarm.Plugins.PluginHost.TradeJudgeLimit = TimeSpan.FromSeconds(1);
			TJ.A = (_, _) => { TJ.Gate.Wait(TimeSpan.FromSeconds(20)); return Task.FromResult(GamerFarm.Plugins.PluginTradeAnswer.Accept("late")); };
			AddonRig slow = Make(c => c.DeclineOtherTrades = true);
			slow.Live.Add(Offer(208, [Card(1)], [Gems(2, 500)]));
			await Look(slow);
			GamerFarm.Plugins.PluginHost.TradeJudgeLimit = TimeSpan.FromSeconds(10);
			TJ.A = (_, _) => Task.FromResult(GamerFarm.Plugins.PluginTradeAnswer.Accept("yes"));
			TJ.B = (_, _) => Task.FromResult(GamerFarm.Plugins.PluginTradeAnswer.Decline("no"));
			AddonRig split = Make(c => c.DeclineOtherTrades = true);
			split.Live.Add(Offer(209, [Card(1)], [Gems(2, 500)]));
			await Look(split);
			Check("add-on trades: an add-on that throws, or doesn't answer in time - Leave: the offer is left alone, not declined under \"Decline everything else\"",
				(crashed.Posts.Count == 0) && (slow.Posts.Count == 0), string.Join(",", crashed.Posts.Concat(slow.Posts)));
			Check("add-on trades: add-ons that disagree - left alone, not accepted or declined", split.Posts.Count == 0, string.Join(",", split.Posts));

			// ── what the app refuses, whatever the add-on says ──
			TJ.Reset();
			TJ.A = (_, _) => Task.FromResult(GamerFarm.Plugins.PluginTradeAnswer.Accept("take it"));
			mark = Mark();
			AddonRig keep = Make(c => c.SpareKeepGames = [440]);
			keep.Live.Add(Offer(210, [Card(1, game: 440)], [Gems(2, 500)]));
			await Look(keep);
			int askedAfterKeep = TJ.AskedA;
			await Look(keep);
			Check("add-on trades: an accept that gives away something from a \"never touch\" game - refused, left for you, said once, not asked about again",
				(keep.Posts.Count == 0) && (askedAfterKeep == 1) && (TJ.AskedA == 1)
				&& (Lines(mark, keep.Bot.Name).Count(static l => l.Contains("· left for you · an add-on wanted it accepted, but Scout is on a \"never touch\" list", StringComparison.Ordinal)) == 1),
				string.Join(" | ", Lines(mark, keep.Bot.Name)));
			AddonRig keepName = Make(c => c.SpareKeepItems = "Scout");
			keepName.Live.Add(Offer(211, [Card(1, game: 570)], [Gems(2, 500)]));
			await Look(keepName);
			AddonRig untradable = Make();
			untradable.Live.Add(Offer(212, [Card(1, tradable: false)], [Gems(2, 500)]));
			await Look(untradable);
			AddonRig unknown = Make();
			unknown.Live.Add(Offer(213, [Card(1, described: false)], [Gems(2, 500)]));
			await Look(unknown);
			AddonRig theirsOdd = Make();
			theirsOdd.Live.Add(Offer(214, [Card(1)], [Card(9, tradable: false)]));
			await Look(theirsOdd);
			Check("add-on trades: an accept giving away an item on a \"never touch\" list by name, one Steam calls untradable, or one Steam didn't describe - refused",
				(keepName.Posts.Count == 0) && (untradable.Posts.Count == 0) && (unknown.Posts.Count == 0));
			Check("add-on trades: ...and one whose other side Steam says can't be traded - refused (Steam's answer is off)", theirsOdd.Posts.Count == 0);
			AddonRig promised = Make();
			promised.Live.AddRange([Offer(215, [Card(7)], [Card(8)], confirmation: 2), Offer(216, [Card(7, name: "Heavy")], [Gems(2, 500)])]);
			await Look(promised);
			AddonRig promisedOther = Make();
			promisedOther.Live.AddRange([Offer(217, [Gems(7, 100)], [Card(8)], confirmation: 1), Offer(218, [Gems(7, 100)], [Card(9)])]);
			await Look(promisedOther);
			Check("add-on trades: an accept giving away an item already promised to another offer waiting on its confirmation - refused, cards and anything else alike",
				(promised.Posts.Count == 0) && (promisedOther.Posts.Count == 0), string.Join(",", promised.Posts.Concat(promisedOther.Posts)));
			AddonRig held = Make(hold: TimeSpan.FromDays(3));
			held.Live.Add(Offer(219, [Card(1)], [Gems(2, 500)]));
			await Look(held);
			AddonRig holdNotSaid = Make(holdUnknown: true);
			holdNotSaid.Live.Add(Offer(220, [Card(1)], [Gems(2, 500)]));
			await Look(holdNotSaid);
			Check("add-on trades: a trade Steam would hold - refused and left for you; Steam not saying - not accepted, asked again at the next look",
				(held.Posts.Count == 0) && (held.Trading.WaitingCount == 0) && (holdNotSaid.Posts.Count == 0) && (holdNotSaid.Trading.WaitingCount == 1),
				$"{held.Posts.Count} {held.Trading.WaitingCount} {holdNotSaid.Posts.Count} {holdNotSaid.Trading.WaitingCount}");
			var keepRules = new GamerFarm.Core.CardExchange.Rules(1, [440], GamerFarm.Core.Spare.Names("Medic"));
			Check("add-on trades: the rules on their own - fine passes; held, kept by game or name (any case), promised, untradable or undescribed doesn't",
				(GamerFarm.Modules.Trading.AcceptBlocked(Offer(1, [Card(1, game: 570)], [Gems(2, 1)]), keepRules, new HashSet<ulong>()) == null)
				&& (GamerFarm.Modules.Trading.AcceptBlocked(Offer(1, [Card(1, game: 570)], [Gems(2, 1)]) with { HoldUntil = DateTime.UtcNow.AddDays(1) }, keepRules, new HashSet<ulong>()) != null)
				&& (GamerFarm.Modules.Trading.AcceptBlocked(Offer(1, [Card(1, game: 440)], []), keepRules, new HashSet<ulong>()) != null)
				&& (GamerFarm.Modules.Trading.AcceptBlocked(Offer(1, [Card(1, game: 570, name: "MEDIC")], []), keepRules, new HashSet<ulong>()) != null)
				&& (GamerFarm.Modules.Trading.AcceptBlocked(Offer(1, [Card(1, game: 570)], []), keepRules, new HashSet<ulong> { 1 }) != null)
				&& (GamerFarm.Modules.Trading.AcceptBlocked(Offer(1, [Card(1, game: 570, tradable: false)], []), keepRules, new HashSet<ulong>()) != null)
				&& (GamerFarm.Modules.Trading.AcceptBlocked(Offer(1, [Card(1, described: false)], []), keepRules, new HashSet<ulong>()) != null));

			// ── never asked about what the app decides itself ──
			TJ.Reset();
			TJ.A = (_, _) => Task.FromResult(GamerFarm.Plugins.PluginTradeAnswer.Decline("decline everything"));
			AddonRig own = Make(c => c.AutoTradeWith = Mine.ToString(System.Globalization.CultureInfo.InvariantCulture));
			own.Live.AddRange([Offer(230, [Card(1)], [], from: Mine), Offer(231, [], [Card(3)])]);
			await Look(own);
			Check("add-on trades: never asked about one of your own accounts' offers or a donation - both accepted by the app's own rules",
				(TJ.AskedA == 0) && own.Posts.Order().SequenceEqual(["/tradeoffer/230/accept", "/tradeoffer/231/accept"]), $"{TJ.AskedA} {string.Join(",", own.Posts)}");
			AddonRig noDonations = Make(c => c.AcceptDonations = false);
			noDonations.Live.Add(Offer(232, [], [Card(3)]));
			await Look(noDonations);
			Check("add-on trades: ...nor a donation with \"Accept donations\" off", (TJ.AskedA == 0) && (noDonations.Posts.Count == 0));
			string loop = Src("src/GamerFarm/Modules/Trading.cs");
			Check("add-on trades: asked only when the app leaves it undecided - not a gamer.mom card swap, a fair swap, or one whose swap test couldn't finish",
				loop.Contains("if (!accept && (swap != null) && !exchange && AddonsMayJudge(offer, allowed, fleet)) {", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Modules/Trading.Addons.cs").Contains("!offer.IsPureDonation && !fleet.Contains(offer.Partner) && !allowed.ContainsKey(offer.Partner);", StringComparison.Ordinal));

			// ── market prices for add-ons ──
			GamerFarm.Plugins.IPluginHost host = new GamerFarm.Plugins.Host(mgr, "tj-price");
			bool nothingYet = host.KnownMarketPrice(753, "753-Nothing Here") == null;
			typeof(GamerFarm.PriceBook).GetMethod("Remember", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [753u, "440-Scout", 0.12m]);
			var price = host.KnownMarketPrice(753, "440-Scout");
			var fresh = await host.MarketPriceAsync(753, "440-Scout");
			Check("add-on trades: market prices - the app's held price and when, never asked when it's fresh; none held is null; a nonsense name is null",
				nothingYet && (price is { Price: 0.12m }) && (DateTime.UtcNow - price.At < TimeSpan.FromMinutes(5)) && (fresh?.Price == 0.12m)
				&& (host.KnownMarketPrice(753, "") == null) && (await host.MarketPriceAsync(753, "a\nb") == null), $"{price} {fresh}");
		} finally {
			TJ.Gate.Set();
			await GamerFarm.Plugins.PluginHost.UnloadAllAsync();
			GamerFarm.Plugins.PluginHost.TradeJudgeLimit = wasJudgeLimit;
			foreach (GamerFarm.Core.Bot b in bots) {
				await b.DisposeAsync();
			}
			await mgr.DisposeAsync();
			known.Remove(Stranger);
			known.Remove(Mine);
			GamerFarm.Config.Live.Global = wasLive;
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			await Task.Delay(200);
			TestTemp.Gone(root);
		}
	}
}
