using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>1.8.2 sweep: sets sold instead of crafted - never crafted away on half an answer. Fakes only, nothing reaches Steam.</summary>
static class SweepSetChecks {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-sweepset-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		GamerFarm.Modules.BuyLedger.ForgetLoaded();
		List<GamerFarm.Core.Bot> bots = [];
		string[] arcaneCards = ["Heart", "Ribbon", "Shield", "Rose", "Skull"];
		int[] arcaneLowest = [197, 127, 85, 96, 72];
		string A(string card) => $"603750-{card} (Arcane Raise)";
		GamerFarm.Core.MarketQuote Q(string hash, int lowest, int sales = 150) => new(hash, 20, lowest, lowest + 2, sales, DateTime.UtcNow.Ticks);
		GamerFarm.Config.BotConfig PlanCfg() => new() { BuyDailyLimit = 1.5f, BuyFullSets = false };

		// An account levelling Arcane Raise (its set held whole) and another game one card short, buying cards on.
		(GamerFarm.Core.Bot Bot, FakeCardMarket Market, GamerFarm.Modules.CardBuyer Buyer) Account(string name) {
			var b = new GamerFarm.Core.Bot(name + Guid.NewGuid().ToString("N")[..6], new GamerFarm.Config.BotConfig { CraftBadges = true, SellSetsForLevels = true, BuyDailyLimit = 1.5f, BuyFullSets = false });
			bots.Add(b);
			var m = new FakeCardMarket { Wallet = new(5, 20, false, 0) };
			m.Sets[603750] = new(603750, "Arcane Raise", [.. arcaneCards.Select(A).Order(StringComparer.Ordinal)], arcaneCards.ToDictionary(A, static _ => 150));
			m.Held[603750] = arcaneCards.ToDictionary(A, static _ => 1);
			m.Held[100] = new Dictionary<string, int> { ["100-a"] = 1 };
			m.Sets[100] = new(100, "Cheap", ["100-a", "100-b"], new Dictionary<string, int> { ["100-a"] = 10, ["100-b"] = 10 });
			m.Books["100-b"] = FakeCardMarket.B(20);

			for (int i = 0; i < arcaneCards.Length; i++) {
				m.Quotes[A(arcaneCards[i])] = Q(A(arcaneCards[i]), arcaneLowest[i]);
			}

			var buyer = new GamerFarm.Modules.CardBuyer(b, m, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock);
			b.AddModule(buyer);

			return (b, m, buyer);
		}

		try {
			// ── the plan's prices stopping part way: every set weighed is not sure, never "buys no level today" ──
			var (_, fine, fineBuyer) = Account("ss-fine");
			var whole = await fineBuyer.WeighSalesAsync([603750u], CancellationToken.None);
			var (_, cut, cutBuyer) = Account("ss-cut");
			cut.Sets.Remove(100);   // the market stops answering when the second set is read
			var stopped = await cutBuyer.WeighSalesAsync([603750u], CancellationToken.None);
			var cutPlan = await GamerFarm.Modules.BuyPlan.MakeAsync(PlanCfg(), cut, GamerFarm.Modules.SwapCost.None,
				GamerFarm.Modules.BuyLedger.Of("ss-cutplan"), null, DateTime.UtcNow, CancellationToken.None);
			Check("sweep sets: the market answering whole - the set is decided (not 'not sure')",
				whole.Single() is { Unsure: false }, whole.Single().Why);
			Check("sweep sets: the market stopping part way marks the plan short - and the set weighed on it is 'not sure', its dearest card still known",
				cutPlan.Short && stopped.Single() is { Unsure: true, Sell: false, Top: 197 } && stopped[0].Why.Contains("stopped answering", StringComparison.Ordinal),
				$"{cutPlan.Short} / {stopped.Single().Why} / top {stopped.Single().Top}");
			GamerFarm.Modules.GemsChoice.ForgetCosts();
			GamerFarm.Modules.GemsChoice.NoteCosts("ss-short", cutPlan, DateTime.UtcNow);
			Check("sweep sets: the gems maths never takes a short list for what money buys - not known",
				GamerFarm.Modules.GemsChoice.CostsOf("ss-short", 20, DateTime.UtcNow) == null);
			GamerFarm.Modules.GemsChoice.ForgetCosts();

			// A card's price not answered, or answered in another money: short too.
			var (_, silent, _) = Account("ss-silent");
			silent.Books.Remove("100-b");
			var silentPlan = await GamerFarm.Modules.BuyPlan.MakeAsync(PlanCfg(), silent, GamerFarm.Modules.SwapCost.None,
				GamerFarm.Modules.BuyLedger.Of("ss-silentplan"), null, DateTime.UtcNow, CancellationToken.None);
			var (_, euro, _) = Account("ss-euro");
			euro.Books["100-b"] = new(20, 3, 10, [(20L, 10)]);
			var euroPlan = await GamerFarm.Modules.BuyPlan.MakeAsync(PlanCfg(), euro, GamerFarm.Modules.SwapCost.None,
				GamerFarm.Modules.BuyLedger.Of("ss-europlan"), null, DateTime.UtcNow, CancellationToken.None);
			var fullPlan = await GamerFarm.Modules.BuyPlan.MakeAsync(PlanCfg(), fine, GamerFarm.Modules.SwapCost.None,
				GamerFarm.Modules.BuyLedger.Of("ss-fullplan"), null, DateTime.UtcNow, CancellationToken.None);
			Check("sweep sets: a card's price not answered, or answered in another money - short; everything answered - not short",
				silentPlan.Short && euroPlan.Short && !fullPlan.Short && (fullPlan.Ranked.Count == 1), $"{silentPlan.Short} {euroPlan.Short} {fullPlan.Short} {fullPlan.Ranked.Count}");

			// No wallet at all: the money could never be spent - crafted, decided.
			var (_, nowallet, nwBuyer) = Account("ss-nowallet");
			nowallet.Wallet = new(0, 0, false, 0);
			var noWallet = await nwBuyer.WeighSalesAsync([603750u], CancellationToken.None);
			Check("sweep sets: an account with no Steam wallet - crafted as before (decided, not left waiting for ever)",
				noWallet.Single() is { Unsure: false, Sell: false, Hold: false } && noWallet[0].Why.Contains("no Steam wallet", StringComparison.Ordinal), noWallet.Single().Why);

			// ── a card hardly selling, the set worth 2 levels or more: waits; worth 1 level at most: crafted ──
			List<(string, GamerFarm.Core.MarketQuote?)> slow = [.. arcaneCards.Select((c, i) => (A(c), (GamerFarm.Core.MarketQuote?) Q(A(c), arcaneLowest[i], c == "Skull" ? 0 : 150)))];
			var held = GamerFarm.Modules.SetSale.Decide(603750, "Arcane Raise", 20, slow, Enumerable.Repeat(40L, 6), 50);
			var small = GamerFarm.Modules.SetSale.Decide(603750, "Arcane Raise", 20, slow, [300L, 300L], 50);
			Check("sweep sets: a card with no sales in the last day (Steam leaves the volume out) - the set worth 6 levels waits, said plainly",
				held is { Hold: true, Sell: false, Unsure: false, Levels: 6 } && held.Why.Contains("sold only 0 time(s) in the last day - waiting, the set is worth", StringComparison.Ordinal), held.Why);
			Check("sweep sets: ...a set it would sell for 1 level at most is crafted as before",
				small is { Hold: false, Sell: false, Unsure: false } && small.Why.Contains("sold only 0", StringComparison.Ordinal), small.Why);
		} finally {
			foreach (var b in bots) {
				await b.DisposeAsync();
			}

			GamerFarm.Modules.GemsChoice.ForgetCosts();
			GamerFarm.Core.MarketQuotes.Reset();
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}

/// <summary>1.8.2 sweep: what money from a sale buys is counted past the levels the wallet already pays for. Fakes only.</summary>
static class SweepWalletChecks {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-sweepwallet-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		GamerFarm.Modules.BuyLedger.ForgetLoaded();
		List<GamerFarm.Core.Bot> bots = [];
		string[] arcaneCards = ["Heart", "Ribbon", "Shield", "Rose", "Skull"];
		int[] arcaneLowest = [197, 127, 85, 96, 72];
		string A(string card) => $"603750-{card} (Arcane Raise)";
		GamerFarm.Core.MarketQuote Q(string hash, int lowest) => new(hash, 20, lowest, lowest + 2, 150, DateTime.UtcNow.Ticks);
		List<(string, GamerFarm.Core.MarketQuote?)> arcane = [.. arcaneCards.Select((c, i) => (A(c), (GamerFarm.Core.MarketQuote?) Q(A(c), arcaneLowest[i])))];

		try {
			// ── the levels past the wallet: the cheapest it pays for skipped, the one it pays part of left at the rest ──
			Check("sweep wallet: the wallet's balance pays for the cheapest levels first - only what's past it is counted (24 paid, 30 less the 6 left over, then 50)",
				GamerFarm.Modules.BuyPlan.BeyondWallet([30, 24, 50], 30) is [24, 50]);
			Check("sweep wallet: an empty wallet counts every level; one that pays for them all leaves none",
				GamerFarm.Modules.BuyPlan.BeyondWallet([30, 24, 0], 0) is [24, 30] && (GamerFarm.Modules.BuyPlan.BeyondWallet([20, 20], 100).Count == 0));

			// The set's money, counted on what the wallet doesn't cover: 10 levels at 0.40 priced, the wallet pays for 5 of them.
			var noWallet = GamerFarm.Modules.SetSale.Decide(603750, "Arcane Raise", 20, arcane, GamerFarm.Modules.BuyPlan.BeyondWallet(Enumerable.Repeat(40L, 10), 0), 50);
			var someWallet = GamerFarm.Modules.SetSale.Decide(603750, "Arcane Raise", 20, arcane, GamerFarm.Modules.BuyPlan.BeyondWallet(Enumerable.Repeat(40L, 10), 200), 50);
			Check("sweep wallet: a set's money buys only the levels the wallet doesn't already - 10 with an empty wallet, 5 with 2.00 in it",
				(noWallet.Levels == 10) && (someWallet.Levels == 5), $"{noWallet.Levels} / {someWallet.Levels}");

			// The plan's wallet covering every level priced: what more money would buy isn't known - not sure, the set waits.
			var b = new GamerFarm.Core.Bot("sw-rich" + Guid.NewGuid().ToString("N")[..6], new GamerFarm.Config.BotConfig { CraftBadges = true, SellSetsForLevels = true, BuyDailyLimit = 1.5f, BuyFullSets = false });
			bots.Add(b);
			var m = new FakeCardMarket { Wallet = new(5000, 20, false, 0) };
			m.Sets[603750] = new(603750, "Arcane Raise", [.. arcaneCards.Select(A).Order(StringComparer.Ordinal)], arcaneCards.ToDictionary(A, static _ => 150));
			m.Held[603750] = arcaneCards.ToDictionary(A, static _ => 1);
			m.Held[100] = new Dictionary<string, int> { ["100-a"] = 1 };
			m.Sets[100] = new(100, "Cheap", ["100-a", "100-b"], new Dictionary<string, int> { ["100-a"] = 10, ["100-b"] = 10 });
			m.Books["100-b"] = FakeCardMarket.B(20);

			for (int i = 0; i < arcaneCards.Length; i++) {
				m.Quotes[A(arcaneCards[i])] = Q(A(arcaneCards[i]), arcaneLowest[i]);
			}

			var buyer = new GamerFarm.Modules.CardBuyer(b, m, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock);
			b.AddModule(buyer);
			var rich = await buyer.WeighSalesAsync([603750u], CancellationToken.None);
			Check("sweep wallet: the wallet already pays for every level priced today - the set is 'not sure' (never sold or crafted on that), its dearest card known",
				rich.Single() is { Unsure: true, Sell: false, Top: 197 } && rich[0].Why.Contains("wallet already pays", StringComparison.Ordinal), rich.Single().Why);

			// The gems maths counts the same way.
			GamerFarm.Modules.GemsChoice.ForgetCosts();
			var plan = new GamerFarm.Modules.BuyPlan { Currency = 20, Wallet = 40 };
			plan.Ranked.Add(new GamerFarm.Modules.BuyStep(1, "x", true, 0, 5, [new("1-a", 30)]));
			plan.Ranked.Add(new GamerFarm.Modules.BuyStep(2, "y", true, 0, 5, [new("2-a", 24)]));
			GamerFarm.Modules.GemsChoice.NoteCosts("sw-gems", plan, DateTime.UtcNow);
			var costs = GamerFarm.Modules.GemsChoice.CostsOf("sw-gems", 20, DateTime.UtcNow);
			Check("sweep wallet: the gems maths too - 0.40 in the wallet pays the 0.24 level and 0.16 of the 0.30 one, so money from gems buys from 0.14 on",
				costs is [14], costs == null ? "null" : string.Join(",", costs));
			plan.Wallet = 344;
			GamerFarm.Modules.GemsChoice.NoteCosts("sw-gems", plan, DateTime.UtcNow);
			var covered = GamerFarm.Modules.GemsChoice.CostsOf("sw-gems", 20, DateTime.UtcNow);
			var coveredPick = GamerFarm.Modules.GemsChoice.Decide([new(GamerFarm.Modules.GemsChoice.Way.Badge, 603750, "Arcane Raise", 1200, 0, 0, 0.5)], true, covered, 20);
			Check("sweep wallet: the wallet pays for every level priced (3.44 against 0.54) - what money buys isn't known, so the gems stay loose, never opened for half a level",
				(covered == null) && (coveredPick.Way == GamerFarm.Modules.GemsChoice.Way.Keep), $"{(covered == null ? "null" : string.Join(",", covered))} {coveredPick.Way}");
		} finally {
			foreach (var bot in bots) {
				await bot.DisposeAsync();
			}

			GamerFarm.Modules.GemsChoice.ForgetCosts();
			GamerFarm.Core.MarketQuotes.Reset();
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}

/// <summary>1.8.2 sweep: buying cards - the tax on Steam's fee in the plan, and a purchase counted from when it's known bought. Fakes only.</summary>
static class SweepBuyChecks {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-sweepbuy-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		GamerFarm.Modules.BuyLedger.ForgetLoaded();
		List<GamerFarm.Core.Bot> bots = [];

		GamerFarm.Core.Bot NewBot() {
			var b = new GamerFarm.Core.Bot("sb-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig { CraftBadges = true });
			bots.Add(b);
			return b;
		}

		GamerFarm.Modules.CardBuyer Buyer(GamerFarm.Core.Bot b, GamerFarm.Modules.ICardMarket m) {
			GamerFarm.Core.Switches.Set(b, GamerFarm.Core.Switches.Buy, true);
			var buyer = new GamerFarm.Modules.CardBuyer(b, m, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock) { ProofWait = static () => TimeSpan.Zero, SendGap = static () => TimeSpan.Zero };
			buyer.ProofGap = TimeSpan.Zero;
			return buyer;
		}

		try {
			// ── the tax on Steam's fee is part of what a set costs: ranked and fitted on it, never half bought ──
			string[] cards = ["100-a", "100-b", "100-c", "100-d", "100-e"];
			var taxed = new FakeCardMarket { Wallet = new(5000, 20, false, 0, null, 20) };
			taxed.Sets[100] = new(100, "Hundred", cards, cards.ToDictionary(static c => c, static _ => 100));
			taxed.Held[100] = new() { ["100-a"] = 1 };

			foreach (string c in cards.Skip(1)) {
				taxed.Books[c] = FakeCardMarket.B(100);
			}

			var tight = await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { BuyDailyLimit = 4.05f, BuyWeeklyLimit = 50f, BuyFullSets = false }, taxed,
				GamerFarm.Modules.SwapCost.None, GamerFarm.Modules.BuyLedger.Of("sb-tax"), null, DateTime.UtcNow, CancellationToken.None);
			Check("sweep buy: each card's tax on Steam's fee is in what the set costs - 4 cards at 1.00 with 0.02 tax each cost 4.08",
				(tight.Ranked.Count == 1) && (tight.Ranked[0].Cost == 408) && tight.Ranked[0].Cards.All(static c => c is { Price: 100, Tax: 2 }),
				tight.Ranked.Count == 0 ? "-" : tight.Ranked[0].Cost.ToString(System.Globalization.CultureInfo.InvariantCulture));
			Check("sweep buy: ...so a set that only fits a 4.05 day without the tax isn't planned - never started and left half bought",
				(tight.Steps.Count == 0) && tight.Notes.Any(static n => n.Contains("more than a day's limit", StringComparison.Ordinal)), string.Join("; ", tight.Notes));
			var roomy = await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { BuyDailyLimit = 4.08f, BuyWeeklyLimit = 50f, BuyFullSets = false }, taxed,
				GamerFarm.Modules.SwapCost.None, GamerFarm.Modules.BuyLedger.Of("sb-tax2"), null, DateTime.UtcNow, CancellationToken.None);
			Check("sweep buy: ...and with room for the tax too, it is", (roomy.Steps.Count == 1) && (roomy.Cost == 408), string.Join("; ", roomy.Notes));

			// ── a purchase found bought later counts from then: the limits never roll it off early, and it's never counted twice ──
			var m = new FakeCardMarket { Wallet = new(1000, 20, false, 1) };   // email confirmations: nothing new is bought, only the sweep runs
			m.Checks["o1"] = new(GamerFarm.Modules.BuyResult.Bought, 9, "", "o1");
			var b1 = NewBot();
			var buyer = Buyer(b1, m);
			DateTime asked = DateTime.UtcNow.AddHours(-23.5);
			buyer.Ledger.Add(new(asked, 9, 20, 100, "100-b", Pending: true, Order: "o1", Key: "k1"));
			await buyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			var after = buyer.Ledger.All;
			Check("sweep buy: an order asked for 23.5 hours ago and found bought now counts from now - still in tomorrow's day, once",
				after is [{ Key: "k1", Pending: false, Cents: 9 }] && (after[0].At > DateTime.UtcNow.AddMinutes(-5))
				&& (buyer.Ledger.SpentSince(DateTime.UtcNow.AddHours(-1)) == 9) && (buyer.Ledger.SpentSince(DateTime.UtcNow.AddDays(-7)) == 9),
				string.Join(" | ", after));

			// Proven by the inventory: the same.
			var pm = new ProofMarket(new FakeCardMarket { Wallet = new(1000, 20, false, 1) }) { Assets = new() { ["100-b"] = ["11", "12"] } };
			var b2 = NewBot();
			var prover = Buyer(b2, pm);
			prover.Ledger.Add(new(DateTime.UtcNow.AddHours(-3), 9, 20, 100, "100-b", Pending: true, Order: "p1", Key: "k2", Before: ["11"]));
			await prover.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			var proven = prover.Ledger.All;
			Check("sweep buy: a purchase the inventory proves counts from when it was found, too - one entry, moved, never two",
				proven is [{ Key: "k2", Pending: false, Asset: "12" }] && (proven[0].At > DateTime.UtcNow.AddMinutes(-5)) && (prover.Ledger.SpentSince(DateTime.MinValue) == 9),
				string.Join(" | ", proven));

			// Steam never said, hours on, with nothing to prove it by: still asked about (1.8.2) - a week on, counted as bought.
			var m3 = new FakeCardMarket { Wallet = new(1000, 20, false, 1) };
			var b3 = NewBot();
			var never = Buyer(b3, m3);
			never.Ledger.Add(new(DateTime.UtcNow.AddHours(-7), 9, 20, 100, "100-b", Pending: true, Order: "n1", Key: "k3"));
			never.Ledger.Add(new(DateTime.UtcNow.AddDays(-8), 9, 20, 100, "100-b", Pending: true, Order: "n2", Key: "k4"));
			await never.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("sweep buy: an order Steam never said the end of is still asked about, counted meanwhile; a week on, counted as bought (never less spent)",
				m3.Checked.Contains("n1") && !m3.Checked.Contains("n2") && never.Ledger.All.Any(static e => e is { Key: "k3", Pending: true })
				&& never.Ledger.All.Any(static e => e is { Key: "k4", Pending: false, Cents: 9 }), string.Join(" | ", never.Ledger.All));
		} finally {
			foreach (var b in bots) {
				await b.DisposeAsync();
			}

			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}

/// <summary>A pretend card market that also lists the account's open buy orders, around <see cref="FakeCardMarket"/>.</summary>
sealed class LeftoverMarket(FakeCardMarket inner) : GamerFarm.Modules.ICardMarket {
	public FakeCardMarket Inner => inner;

	/// <summary>The open buy orders the market's front page shows (null: it couldn't be read).</summary>
	public List<GamerFarm.Modules.OpenBuyOrder>? Open { get; set; } = [];

	/// <summary>How many times the open buy orders were read.</summary>
	public int OpenReads { get; private set; }

	/// <summary>What a purchase answers instead of the inner market's (null: the inner's), and what's done as it's sent.</summary>
	public GamerFarm.Modules.BuyAnswer? BuyReply { get; set; }
	public Action? OnBuy { get; set; }

	public Task<IReadOnlyList<GamerFarm.Modules.OpenBuyOrder>?> OpenOrdersAsync(CancellationToken ct) {
		OpenReads++;
		return Task.FromResult<IReadOnlyList<GamerFarm.Modules.OpenBuyOrder>?>(Open == null ? null : [.. Open]);
	}

	public async Task<GamerFarm.Modules.BuyAnswer> BuyAsync(GamerFarm.Modules.BuyOrder order, Action<string>? placed, CancellationToken ct) {
		GamerFarm.Modules.BuyAnswer answer = await inner.BuyAsync(order, placed, ct);
		OnBuy?.Invoke();
		return BuyReply ?? answer;
	}

	public Task<GamerFarm.Modules.CardMarket.Wallet?> WalletAsync(CancellationToken ct) => inner.WalletAsync(ct);
	public Task<IReadOnlyDictionary<uint, int>?> BadgeLevelsAsync(CancellationToken ct) => inner.BadgeLevelsAsync(ct);
	public Task<IReadOnlyDictionary<uint, Dictionary<string, int>>?> CardsAsync(CancellationToken ct) => inner.CardsAsync(ct);
	public Task<GamerFarm.Modules.CardSet?> SetAsync(uint app, CancellationToken ct) => inner.SetAsync(app, ct);
	public Task<IReadOnlyList<uint>?> CheapestGamesAsync(CancellationToken ct) => inner.CheapestGamesAsync(ct);
	public Task<GamerFarm.Modules.CardMarket.Book?> BookAsync(string hash, CancellationToken ct) => inner.BookAsync(hash, ct);
	public Task<GamerFarm.Modules.BuyAnswer> CheckOrderAsync(string orderId, long price, string hash, CancellationToken ct) => inner.CheckOrderAsync(orderId, price, hash, ct);
	public Task<GamerFarm.Modules.BuyAnswer> ResumeAsync(GamerFarm.Modules.BuyOrder order, string confirmation, Action<string>? placed, CancellationToken ct) => inner.ResumeAsync(order, confirmation, placed, ct);
	public Task<GamerFarm.Core.MarketQuote?> QuoteAsync(string hash, int currency, CancellationToken ct) => inner.QuoteAsync(hash, currency, ct);
}

/// <summary>A pretend web session that answers the market's front page with some HTML, and notes the page each read came from.</summary>
sealed class HomePageWeb(string? html) : GamerFarm.Core.IMarketWeb {
	public List<string> Reads { get; } = [];
	public Task<string?> GetAsync(Uri url, CancellationToken ct) => Task.FromResult<string?>(null);

	public Task<string?> GetFromAsync(Uri url, Uri referer, CancellationToken ct) {
		Reads.Add($"{url} from {referer}");
		return Task.FromResult(html);
	}

	public Task<(string? Body, bool Sent)> PostAsync(Uri url, Dictionary<string, string> form, Uri? referer, CancellationToken ct) => Task.FromResult<(string?, bool)>((null, false));
	public string SessionId => "fake";
	public bool CanConfirm => false;
	public Task<(bool Ok, IReadOnlyList<GamerFarm.Core.Confirmations.Item> Items)> ConfirmationsAsync(CancellationToken ct) => Task.FromResult<(bool, IReadOnlyList<GamerFarm.Core.Confirmations.Item>)>((false, []));
	public Task<bool> ActAsync(GamerFarm.Core.Confirmations.Item item, bool accept, CancellationToken ct) => Task.FromResult(false);
	public Task DelayAsync(TimeSpan wait, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>1.8.2 sweep: an order that went in without Steam giving its id - found on the market's own list and taken back. Fakes only.</summary>
static class SweepOrderChecks {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-sweeporder-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		GamerFarm.Modules.BuyLedger.ForgetLoaded();
		List<GamerFarm.Core.Bot> bots = [];

		GamerFarm.Core.Bot NewBot() {
			var b = new GamerFarm.Core.Bot("so-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig { CraftBadges = true });
			bots.Add(b);
			return b;
		}

		GamerFarm.Modules.CardBuyer Buyer(GamerFarm.Core.Bot b, GamerFarm.Modules.ICardMarket m) {
			GamerFarm.Core.Switches.Set(b, GamerFarm.Core.Switches.Buy, true);
			return new GamerFarm.Modules.CardBuyer(b, m, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock) { ProofWait = static () => TimeSpan.Zero, SendGap = static () => TimeSpan.Zero };
		}

		// A market for one card short of a set; email confirmations (blocked) unless it should buy.
		LeftoverMarket Market(bool buys) {
			var m = new FakeCardMarket { Wallet = new(1000, 20, false, buys ? 0 : 1) };
			m.Sets[100] = new GamerFarm.Modules.CardSet(100, "Hundred", ["100-Card 1", "100-Card 2"], new Dictionary<string, int> { ["100-Card 1"] = 5, ["100-Card 2"] = 5 });
			m.Held[100] = new() { ["100-Card 1"] = 1 };
			m.Books["100-Card 1"] = FakeCardMarket.B(9);
			m.Books["100-Card 2"] = FakeCardMarket.B(9);
			return new LeftoverMarket(m);
		}

		// What a purchase sent with no clear answer left behind: counted as spent, no order id.
		GamerFarm.Modules.BuyLedger.Entry Unplaced(string key) => new(DateTime.UtcNow.AddHours(-1), 9, 20, 100, "100-Card 2", Pending: true, Key: key);

		const string Page = """
			<div id="tabContentsMyListings">
			<div class="my_listing_section market_content_block market_home_listing_table">
			<h3 class="my_market_header"><span class="my_market_header_active">My buy orders</span> <span class="my_market_header_count">(3)</span></h3>
			<div class="market_listing_row market_recent_listing_row" id="mybuyorder_7001">
				<div class="market_listing_right_cell market_listing_edit_buttons"><a href="javascript:CancelMarketBuyOrder('7001')" class="item_market_action_button">Cancel</a></div>
				<div class="market_listing_right_cell market_listing_my_price"><span class="market_listing_price">
					<span class="market_listing_inline_buyorder_qty">1 @</span>
					0,09&#8364;			</span></div>
				<img id="mybuyorder_7001_image" src="https://community.akamai.steamstatic.com/x.png" alt="">
				<div class="market_listing_item_name_block"><span class="market_listing_item_name"><a class="market_listing_item_name_link" href="https://steamcommunity.com/market/listings/753/100-Card%202">Card 2</a></span><br><span class="market_listing_game_name">Hundred Trading Card</span></div>
			</div>
			<div class="market_listing_row market_recent_listing_row" id="mybuyorder_7002">
				<div class="market_listing_right_cell market_listing_my_price"><span class="market_listing_price"><span class="market_listing_inline_buyorder_qty">1 @</span> $1.23 USD </span></div>
				<a class="market_listing_item_name_link" href="https://steamcommunity.com/market/listings/753/440-Scout">Scout</a>
			</div>
			<div class="market_listing_row market_recent_listing_row" id="mybuyorder_7003">
				<div class="market_listing_right_cell market_listing_my_price"><span class="market_listing_price">a price nobody can read</div>
				<a class="market_listing_item_name_link" href="https://steamcommunity.com/market/listings/753/440-Pyro">Pyro</a>
			</div>
			</div></div>
			""";

		try {
			// ── reading "My buy orders" from the market's front page, defensively ──
			var read = GamerFarm.Core.SteamCardMarket.ReadOpenOrders(Page);
			Check("leftover orders: the market's front page read - each order's id, card and price per card; a row it can't read whole is left out (never taken back)",
				read is [{ Id: "7001", Hash: "100-Card 2", Price: 9, Quantity: 1 }, { Id: "7002", Hash: "440-Scout", Price: 123, Quantity: 1 }],
				read == null ? "null" : string.Join(" | ", read));
			Check("leftover orders: a page that isn't the account's market page (signed out, an error) - not known, never 'no orders'; one with none - none",
				(GamerFarm.Core.SteamCardMarket.ReadOpenOrders("<html><title>Sign In</title></html>") == null) && (GamerFarm.Core.SteamCardMarket.ReadOpenOrders(null) == null)
				&& GamerFarm.Core.SteamCardMarket.ReadOpenOrders("<div id=\"tabContentsMyListings\"></div>") is { Count: 0 });
			Check("leftover orders: prices as the market writes them - $0.05, 0,05€, 1,--€, ¥ 500, 1.234,56 pуб.",
				(GamerFarm.Core.SteamCardMarket.MoneyCents("$0.05") == 5) && (GamerFarm.Core.SteamCardMarket.MoneyCents("0,05€") == 5)
				&& (GamerFarm.Core.SteamCardMarket.MoneyCents("1,--€") == 100) && (GamerFarm.Core.SteamCardMarket.MoneyCents("¥ 500") == 50000)
				&& (GamerFarm.Core.SteamCardMarket.MoneyCents("1.234,56 pуб.") == 123456) && (GamerFarm.Core.SteamCardMarket.MoneyCents("free") == null));
			var home = new HomePageWeb(Page);
			var viaPage = await new GamerFarm.Core.SteamCardMarket(NewBot(), home).OpenOrdersAsync(CancellationToken.None);
			Check("leftover orders: read once, from the market's page itself, as a browser opens it",
				(viaPage?.Count == 2) && home.Reads is ["https://steamcommunity.com/market/ from https://steamcommunity.com/market/"], string.Join(" | ", home.Reads));

			// ── Steam refusing a new order because one is open: proof of a leftover order ──
			var dup = GamerFarm.Core.SteamCardMarket.ReadOrder("{\"success\":29,\"message\":\"You already have an active buy order for this item. You will need to either cancel that order, or wait for it to be fulfilled before you can place a new order.\"}");
			var other = GamerFarm.Core.SteamCardMarket.ReadOrder("{\"success\":8,\"message\":\"Something else\"}");
			Check("leftover orders: 'You already have an active buy order for this item' - refused (nothing bought) and marked as a leftover order; another refusal isn't",
				dup is { Kind: GamerFarm.Core.SteamCardMarket.OrderKind.Refused, Leftover: true } && other is { Kind: GamerFarm.Core.SteamCardMarket.OrderKind.Refused, Leftover: false });

			// ── a sweep: the order found by card and price, asked about and taken back ──
			var goneMarket = Market(buys: false);
			goneMarket.Open = [new("7001", "100-Card 2", 9, 1), new("7003", "100-Card 1", 50, 1)];
			goneMarket.Inner.Checks["7001"] = new(GamerFarm.Modules.BuyResult.Gone, 0, "", "7001");
			var goneBuyer = Buyer(NewBot(), goneMarket);
			goneBuyer.Ledger.Add(Unplaced("g1"));
			await goneBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("leftover orders: an order with no id found on the market (same card, same price) - asked about, taken back with nothing bought, off the list; the owner's other order untouched",
				goneMarket.Inner.Checked is ["7001"] && (goneBuyer.Ledger.All.Count == 0) && (goneMarket.OpenReads == 1),
				$"{string.Join(",", goneMarket.Inner.Checked)} / {string.Join(" | ", goneBuyer.Ledger.All)} / reads {goneMarket.OpenReads}");

			var boughtMarket = Market(buys: false);
			boughtMarket.Open = [new("7001", "100-Card 2", 9, 1)];
			boughtMarket.Inner.Checks["7001"] = new(GamerFarm.Modules.BuyResult.Bought, 9, "", "7001");
			var boughtBuyer = Buyer(NewBot(), boughtMarket);
			boughtBuyer.Ledger.Add(Unplaced("b1"));
			await boughtBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("leftover orders: ...one that filled meanwhile - settled bought, with its order id, once",
				boughtBuyer.Ledger.All is [{ Key: "b1", Pending: false, Order: "7001", Cents: 9 }], string.Join(" | ", boughtBuyer.Ledger.All));

			var ownersMarket = Market(buys: false);
			ownersMarket.Open = [new("7004", "100-Card 2", 50, 1)];
			var ownersBuyer = Buyer(NewBot(), ownersMarket);
			ownersBuyer.Ledger.Add(Unplaced("o1"));
			await ownersBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("leftover orders: an order for the card at another price (one you placed) is never touched - the purchase stays counted as spent",
				(ownersMarket.Inner.Checked.Count == 0) && ownersBuyer.Ledger.All is [{ Key: "o1", Pending: true }], string.Join(" | ", ownersBuyer.Ledger.All));

			var unclearMarket = Market(buys: false);
			unclearMarket.Open = [new("7001", "100-Card 2", 9, 1)];
			var unclearBuyer = Buyer(NewBot(), unclearMarket);
			unclearBuyer.Ledger.Add(Unplaced("u1"));
			await unclearBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			await unclearBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("leftover orders: still unclear - stays counted as spent, and the list isn't read again at the next look within half an hour (gently)",
				unclearBuyer.Ledger.All is [{ Key: "u1", Pending: true }] && (unclearMarket.OpenReads == 1) && (GamerFarm.Modules.CardBuyer.LeftoverGap == TimeSpan.FromMinutes(30)),
				$"reads {unclearMarket.OpenReads} / {string.Join(" | ", unclearBuyer.Ledger.All)}");

			var blindMarket = Market(buys: false);
			blindMarket.Open = null;
			var blindBuyer = Buyer(NewBot(), blindMarket);
			blindBuyer.Ledger.Add(Unplaced("n1"));
			await blindBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("leftover orders: the market's page can't be read - nothing taken back, the purchase stays counted",
				(blindMarket.Inner.Checked.Count == 0) && blindBuyer.Ledger.All is [{ Key: "n1", Pending: true }]);

			// ── Steam refusing the new order because the old one is open: the list read at once, its own order taken back ──
			var dupMarket = Market(buys: true);
			dupMarket.BuyReply = new(GamerFarm.Modules.BuyResult.Refused, 0, "You already have an active buy order for this item.", Leftover: true);
			dupMarket.OnBuy = () => dupMarket.Open = [new("7001", "100-Card 2", 9, 1)];   // the front page lagged at the look's start
			dupMarket.Inner.Checks["7001"] = new(GamerFarm.Modules.BuyResult.Gone, 0, "", "7001");
			var dupBuyer = Buyer(NewBot(), dupMarket);
			dupBuyer.Ledger.Add(Unplaced("d1"));
			var dupResult = await dupBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("leftover orders: a card sent with no clear answer in the last day isn't asked for again (1.8.2) - so Steam never has to say an order for it is already open",
				!dupResult.Problem.Contains("already open on the market", StringComparison.Ordinal) && dupBuyer.Ledger.All is [{ Key: "d1", Pending: true }],
				$"reads {dupMarket.OpenReads} / {dupResult.Problem} / {string.Join(" | ", dupBuyer.Ledger.All)}");
		} finally {
			foreach (var b in bots) {
				await b.DisposeAsync();
			}

			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}

/// <summary>1.8.2 sweep: a game on the keep list is never sold - its set crafted as normal, and the one listing path refuses it. Fakes only.</summary>
static class SweepKeepChecks {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-sweepkeep-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		GamerFarm.Modules.BuyLedger.ForgetLoaded();
		List<GamerFarm.Core.Bot> bots = [];

		try {
			// ── the craft: a keep-list game's set is crafted as normal, never weighed for selling ──
			var b = new GamerFarm.Core.Bot("sk-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig {
				CraftBadges = true, SellSetsForLevels = true, SpareKeepGames = [270310]
			});
			bots.Add(b);
			GamerFarm.Core.Switches.Set(b, GamerFarm.Core.Switches.Buy, true);
			var market = new FakeCardMarket();
			b.AddModule(new GamerFarm.Modules.CardBuyer(b, market, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock));
			const string Empty = "{\"success\":1,\"assets\":[],\"descriptions\":[],\"more_items\":0}";
			var inventory = (await GamerFarm.Core.Inventory.ReadAsync((_, _) => Task.FromResult<string?>(Empty), 1, 753, "6", CancellationToken.None))!;
			var picks = await GamerFarm.Modules.SetSale.ChooseAsync(b, [new(270310, 0, 1)], inventory, CancellationToken.None);
			Check("sweep keep: a set of a game on the keep list (270310) is crafted as normal - never weighed for selling, nothing priced",
				picks.Single() is { Choice: GamerFarm.Modules.SetSale.Choice.Craft, Quiet: true, Verdict: null } && picks[0].Reason.ToEnglish().Contains("keep list", StringComparison.Ordinal)
				&& (market.Reads == 0) && (market.CardsReads == 0),
				picks.Single().Reason.ToEnglish());

			// ── the one listing path: an item of a keep-list game, or one kept by name, is never listed - whatever asked ──
			var s = new GamerFarm.Core.Bot("sk-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig { SpareKeepGames = [270310], SpareKeepItems = "Shiny Thing" });
			bots.Add(s);
			typeof(GamerFarm.Core.Bot).GetProperty("WalletCurrency")!.SetValue(s, SteamKit2.ECurrencyCode.CAD);
			string said = await GamerFarm.Core.Seller.SellAsync(s, [
				new GamerFarm.Core.Seller.Offer(1, "Kept", "Card", 100, 100, 87, "270310-Card"),
				new GamerFarm.Core.Seller.Offer(2, "Other", "Shiny Thing", 100, 100, 87, "440-Shiny Thing")], CancellationToken.None);
			Check("sweep keep: the listing path itself refuses items of a keep-list game and items kept by name - nothing listed, said why",
				said.Contains("nothing listed", StringComparison.Ordinal) && said.Contains("keep list", StringComparison.Ordinal), said);
		} finally {
			foreach (var bot in bots) {
				await bot.DisposeAsync();
			}

			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}

/// <summary>A pretend Steam for spare items whose last check before gems answers what it's told (<see cref="GamerFarm.Core.ISpareSteam.BeforeGemsAsync"/>).</summary>
sealed class BeforeGemsSpareSteam : GamerFarm.Core.ISpareSteam {
	public List<ulong> Ground { get; } = [];
	public Func<GamerFarm.Core.SpareDecision, GamerFarm.Core.Said?> Before { get; set; } = static _ => null;
	public Task<GamerFarm.Core.Said?> BeforeGemsAsync(GamerFarm.Core.SpareDecision d, CancellationToken ct) => Task.FromResult(Before(d));
	public Task<int?> GemValueAsync(GamerFarm.Core.SpareItem item, CancellationToken ct) => Task.FromResult<int?>(40);

	public Task<(bool Ok, int Gems, string? Why)> GrindAsync(GamerFarm.Core.SpareItem item, int expected, CancellationToken ct) {
		Ground.Add(item.AssetId);
		return Task.FromResult((true, expected, (string?) null));
	}

	public Task<(int Listed, string Said)> SellAsync(IReadOnlyList<GamerFarm.Core.SpareDecision> items, CancellationToken ct) => Task.FromResult((0, ""));
	public Task<(bool Ok, string? Why)> PackSacksAsync(GamerFarm.Core.SpareItem gems, int sacks, CancellationToken ct) => Task.FromResult((true, (string?) null));
	public Task<(bool Ok, List<string> Cards, string? Why)> UnpackAsync(GamerFarm.Core.SpareItem pack, CancellationToken ct) => Task.FromResult((true, new List<string>(), (string?) null));
	public Task<string> SendAsync(IReadOnlyList<GamerFarm.Core.SpareItem> items, string toAccount, CancellationToken ct) => Task.FromResult("");
	public HashSet<ulong> Claim(IEnumerable<ulong> ids) => [.. ids];

	public void Release(IEnumerable<ulong> ids) {
	}

	public Task<bool> PauseAsync(CancellationToken ct) => Task.FromResult(true);
}

/// <summary>1.8.2 sweep: a price read right before listing or turning into gems is weighed against the gems and the price limit too. Fakes only.</summary>
static class SweepGemsRuleChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-sweepgems-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		var realGet = GamerFarm.Core.SparePrices.Get;
		List<GamerFarm.Core.Bot> bots = [];
		const int Cad = 20;
		DateTime now = DateTime.UtcNow;
		void KeepQuote(GamerFarm.Core.MarketQuote q) => typeof(GamerFarm.Core.MarketQuotes).GetMethod("Keep", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [q]);

		try {
			// Every price asked for: 0.12 for the card, nothing else.
			GamerFarm.Core.SparePrices.Get = (path, _) => Task.FromResult<(string?, bool)>((path.Contains("SgCard", StringComparison.Ordinal)
				? "{\"success\":true,\"lowest_price\":\"CDN$ 0.12\",\"volume\":\"50\",\"median_price\":\"CDN$ 0.12\"}" : null, true));
			var offer = new GamerFarm.Core.Seller.Offer(9101, "Some Game", "SgCard", 12, 12, 10, "440-SgCard");

			// ── right before listing: today's price against what the gems are worth ──
			var (gemsWin, gemsWhy) = await GamerFarm.Core.Seller.RepriceAsync(offer, Cad, 3, 50, null, null, CancellationToken.None, gemsWorth: 9.5m);
			var (sellWins, _) = await GamerFarm.Core.Seller.RepriceAsync(offer, Cad, 3, 50, null, null, CancellationToken.None, gemsWorth: 7m);
			Check("sweep gems: right before listing - 0.09 for the seller against gems worth 0.095 isn't a cent more: kept; against gems worth 0.07 it's listed",
				(gemsWin == null) && gemsWhy.ToEnglish().Contains("not more than its gems are worth", StringComparison.Ordinal) && sellWins is { YouGetCents: 9 },
				gemsWhy.ToEnglish());

			// Spare items' own rule: best of both weighs the gems, by the look's sack price; with none fresh, kept.
			var item = new GamerFarm.Core.SpareItem(9101, 440, GamerFarm.Core.SpareKind.Card, "440-SgCard", "SgCard", true, true, 1, 2, 0);
			var sell = new GamerFarm.Core.SpareDecision(item, GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("x"), 12, 40, 11, 9);
			var best = new GamerFarm.Core.SpareRules { On = true, Action = 0, SellPrice = 3, MaxPriceCents = 100 };
			var (overGems, overGemsWhy) = await GamerFarm.Core.SpareRun.Repricer([sell], best, Cad, sack: new GamerFarm.Core.MarketPrice(300, now))(offer, CancellationToken.None);
			var (noSack, noSackWhy) = await GamerFarm.Core.SpareRun.Repricer([sell], best, Cad)(offer, CancellationToken.None);
			var (cheapGems, _) = await GamerFarm.Core.SpareRun.Repricer([sell], best, Cad, sack: new GamerFarm.Core.MarketPrice(100, now))(offer, CancellationToken.None);
			var (sellOnly, _) = await GamerFarm.Core.SpareRun.Repricer([sell], best with { Action = 2 }, Cad, sack: new GamerFarm.Core.MarketPrice(300, now))(offer, CancellationToken.None);
			Check("sweep gems: spare items' listing - 40 gems at a 3.00 sack (0.12) beat a 0.09 sale: kept, the next look makes gems; no sack price - kept; at a 1.00 sack it's listed; 'sell only' isn't weighed",
				(overGems == null) && overGemsWhy.ToEnglish().Contains("gems are worth", StringComparison.Ordinal) && (noSack == null) && noSackWhy.ToEnglish().Contains("price of gems", StringComparison.Ordinal)
				&& cheapGems is { YouGetCents: 9 } && sellOnly is { YouGetCents: 9 },
				$"{overGemsWhy.ToEnglish()} / {noSackWhy.ToEnglish()}");

			// ── right before turning into gems an item that had no price at all ──
			var unpriced = new GamerFarm.Core.SpareDecision(item, GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("40 gems - nobody sells it on the market"), 0, 40);
			var rules = new GamerFarm.Core.SpareRules { On = true, Action = 0, MaxPriceCents = 100 };
			var sack = new GamerFarm.Core.MarketPrice(300, now);
			GamerFarm.Core.MarketQuote Quote(int? lowest, int? median) => new("440-SgCard", Cad, lowest, median, 5, now.Ticks);
			Check("sweep gems: before gems - no price now: kept until it has one", GamerFarm.Core.SpareRun.BeforeGems(unpriced, null, sack, rules, Cad, now)?.ToEnglish().Contains("no price right now", StringComparison.Ordinal) == true);
			Check("sweep gems: before gems - still nobody selling it and no sale lately: gems", GamerFarm.Core.SpareRun.BeforeGems(unpriced, Quote(null, null), sack, rules, Cad, now) == null);
			Check("sweep gems: before gems - someone sells it now for 5.00, over the 1.00 price limit: kept, never touched",
				GamerFarm.Core.SpareRun.BeforeGems(unpriced, Quote(500, 500), sack, rules, Cad, now)?.ToEnglish().Contains("over your price limit", StringComparison.Ordinal) == true);
			Check("sweep gems: before gems - selling now (0.30) pays more than its gems (0.12): kept; with no fresh sack price to tell - kept",
				(GamerFarm.Core.SpareRun.BeforeGems(unpriced, Quote(30, 30), sack, rules, Cad, now)?.ToEnglish().Contains("more than its 40 gems", StringComparison.Ordinal) == true)
				&& (GamerFarm.Core.SpareRun.BeforeGems(unpriced, Quote(30, 30), new GamerFarm.Core.MarketPrice(300, now.AddDays(-3)), rules, Cad, now)?.ToEnglish().Contains("price of gems", StringComparison.Ordinal) == true));
			Check("sweep gems: before gems - selling now (0.05) pays less than its gems: gems; 1.8.2: an item priced before is asked about too (no answer now - kept)",
				(GamerFarm.Core.SpareRun.BeforeGems(unpriced, Quote(6, 6), sack, rules, Cad, now) == null)
				&& (GamerFarm.Core.SpareRun.BeforeGems(unpriced with { PriceCents = 5 }, null, sack, rules, Cad, now) != null));

			// ...and the look asks it right before each one, after the other checks.
			var b = new GamerFarm.Core.Bot("sg-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig { CraftBadges = true });
			bots.Add(b);
			GamerFarm.Core.Switches.Set(b, GamerFarm.Core.Switches.Spare, true);
			var steam = new BeforeGemsSpareSteam { Before = static d => d.Item.AssetId == 2 ? new GamerFarm.Core.Said("selling now pays more") : null };
			GamerFarm.Core.SpareItem It(ulong id) => new(id, 440, GamerFarm.Core.SpareKind.Card, $"440-Sg{id}", $"Sg{id}", true, true, 1, 2, 0);
			var plan = new GamerFarm.Core.SparePlan([.. new ulong[] { 1, 2, 3 }.Select(id => new GamerFarm.Core.SpareDecision(It(id), GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("x"), 0, 40))]);
			var ledger = GamerFarm.Core.SpareLedger.Load(b.Name);
			var run = await GamerFarm.Core.SpareRun.ActAsync(plan, new GamerFarm.Core.SpareRules { On = true, PerRun = 10, DailyItems = 10, DailyValueCents = 1000 }, ledger, steam, b.Name,
				static () => DateTime.Now, CancellationToken.None);
			Check("sweep gems: the look checks each unpriced item right before it becomes gems - the one selling would pay more for is kept, and not counted",
				steam.Ground.SequenceEqual([1ul, 3ul]) && (run.GemItems == 2) && (ledger.DoneItems == 2), string.Join(",", steam.Ground));

			// ── 'sell do': the same price limit, minimum and gems rule ──
			KeepQuote(new GamerFarm.Core.MarketQuote(GamerFarm.Core.SparePrices.SackHash, Cad, 300, 300, 50, now.Ticks));
			var s = new GamerFarm.Core.Bot("sg-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig { SpareMaxPrice = 1f });
			bots.Add(s);
			var cheapCap = new GamerFarm.Core.Bot("sg-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig { SpareMaxPrice = 0.10f });
			bots.Add(cheapCap);
			var (noGoo, noGooWhy) = await GamerFarm.Core.Seller.OwnRule(s, Cad, new Dictionary<ulong, int?>())(offer, CancellationToken.None);
			var (gooWins, gooWhy) = await GamerFarm.Core.Seller.OwnRule(s, Cad, new Dictionary<ulong, int?> { [9101] = 40 })(offer, CancellationToken.None);
			var (noGems, _) = await GamerFarm.Core.Seller.OwnRule(s, Cad, new Dictionary<ulong, int?> { [9101] = 0 })(offer, CancellationToken.None);
			var (capped, cappedWhy) = await GamerFarm.Core.Seller.OwnRule(cheapCap, Cad, new Dictionary<ulong, int?> { [9101] = 0 })(offer, CancellationToken.None);
			Check("sweep gems: 'sell do' - its gem value not known: kept; gems worth more than the sale: kept; no gems: listed; over the price limit: kept",
				(noGoo == null) && noGooWhy.ToEnglish().Contains("gem value", StringComparison.Ordinal) && (gooWins == null) && gooWhy.ToEnglish().Contains("gems are worth", StringComparison.Ordinal)
				&& noGems is { YouGetCents: 9 } && (capped == null) && cappedWhy.ToEnglish().Contains("price limit", StringComparison.Ordinal),
				$"{noGooWhy.ToEnglish()} / {gooWhy.ToEnglish()} / {cappedWhy.ToEnglish()}");
			Check("sweep gems: 'sell do' lists by that rule, with the plan's gems",
				Src("src/GamerFarm/Commands.cs").Contains("reprice: Seller.OwnRule(bot, bot.WalletCurrency == SteamKit2.ECurrencyCode.Invalid ? 0 : (int) bot.WalletCurrency, plan.Gems", StringComparison.Ordinal));
		} finally {
			foreach (var bot in bots) {
				await bot.DisposeAsync();
			}

			GamerFarm.Core.SparePrices.Get = realGet;
			GamerFarm.Core.MarketQuotes.Reset();
			GamerFarm.Core.SpareLedger.ForgetLoaded();
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}

/// <summary>1.8.2 sweep: what the gems were turned into, listed - only on a fresh sack price, one sack at a time, cards by the spare items rules. Fakes only.</summary>
static class SweepGemsSellChecks {
	public static Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-sweepgemsell-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);

		try {
			string gems = Src("src/GamerFarm/Modules/Boosters.Gems.cs");
			Check("sweep gems sell: a sack price older than 6 hours is never used - read again, and with none that fresh nothing is listed this look",
				gems.Contains("int sack = (sackQuote != null) && (DateTime.UtcNow - sackQuote.When <= GemsChoice.SackFresh) ? GemsChoice.Receive(sackQuote", StringComparison.Ordinal)
				&& gems.Contains("if (sack <= 0) {\n\t\t\tLog.DebugOnChange(", StringComparison.Ordinal) && (GamerFarm.Modules.GemsChoice.SackFresh == TimeSpan.FromHours(6)));
			Check("sweep gems sell: one sack at a time - a listing without a clear yes is looked for among the listings before another goes up",
				gems.Contains("mem.SackTriedAt = DateTime.UtcNow.Ticks;", StringComparison.Ordinal) && gems.Contains("if (mem.SackTriedAt > 0) {", StringComparison.Ordinal)
				&& gems.Contains("return true;   // not known whether the last one went up: nothing more this look", StringComparison.Ordinal));
			Check("sweep gems sell: cards from packs opened to sell - the keep list and an unknown gem value (asked first) keep them; the price limit doesn't",
				gems.Contains("rules.KeepGames.Contains(app) || rules.KeepNames.Contains(item.Name) || rules.KeepNames.Contains(item.Hash)", StringComparison.Ordinal)
				&& gems.Contains("if (KeepsOpened(card.App, item, rules)) {", StringComparison.Ordinal)
				&& gems.Contains("(o, token) => Priced(mins.GetValueOrDefault(o.AssetId, 1))(o, token),", StringComparison.Ordinal)
				&& gems.Contains("known = await (steam ??= new LiveSpareSteam(Bot)).GemValueAsync(item, ct).ConfigureAwait(false);", StringComparison.Ordinal)
				&& gems.Contains("if (known is not int goo) {", StringComparison.Ordinal));

			var mem = GamerFarm.Modules.GemsChoice.Memory.Of("sgs-mem");
			mem.SackTriedAt = 638_000_000_000_000_000;
			mem.Save("sgs-mem");
			GamerFarm.Modules.GemsChoice.Memory.ForgetLoaded();
			Check("sweep gems sell: a sack put up without a clear yes is remembered across a restart",
				GamerFarm.Modules.GemsChoice.Memory.Of("sgs-mem").SackTriedAt == 638_000_000_000_000_000);

			// 1.8.2 gems fixes: the cards of a pack made to sell are sold even when the account holds other cards of the game or
			// is levelling it - only the keep list keeps them (see GemsFixChecks).
			Check("sweep gems sell: cards of a pack made to sell aren't kept for a set being levelled any more",
				(typeof(GamerFarm.Modules.Boosters).GetMethod("Levelling", BindingFlags.NonPublic | BindingFlags.Static) == null) && !gems.Contains("its set is being levelled", StringComparison.Ordinal));
		} finally {
			GamerFarm.Modules.GemsChoice.Memory.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}

		return Task.CompletedTask;
	}
}

/// <summary>1.8.2 sweep: copying settings never starts spending, trading, sending or commands on the account copied to. Fakes only.</summary>
static class SweepCopyChecks {
	public static Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Json(object? o) => System.Text.Json.JsonSerializer.Serialize(o);

		// ── every setting classified, exactly once ──
		var never = GamerFarm.Core.SettingsCopy.NeverCopied;
		var kept = GamerFarm.Core.SettingsCopy.KeptAsTheyAre;
		var across = GamerFarm.Core.SettingsCopy.CopiedAcross;
		HashSet<string> switches = [.. GamerFarm.Core.Switches.All.Select(static k => k.Setting)];
		List<string> unclassified = [], twice = [];

		foreach (var def in GamerFarm.Config.Settings.Bot) {
			int lists = (never.Contains(def.Name) ? 1 : 0) + (kept.Contains(def.Name) ? 1 : 0) + (across.Contains(def.Name) ? 1 : 0) + (switches.Contains(def.Name) ? 1 : 0);

			if (lists == 0) {
				unclassified.Add(def.Name);
			} else if (lists > 1) {
				twice.Add(def.Name);
			}
		}

		Check("sweep copy: every per-account setting is in exactly one list - copied, never copied, kept as the account has it, or a switch (a new setting fails here until it's put in one)",
			(unclassified.Count == 0) && (twice.Count == 0), $"unclassified: {string.Join(", ", unclassified)} / twice: {string.Join(", ", twice)}");
		HashSet<string> real = [.. GamerFarm.Config.Settings.Bot.Select(static d => d.Name)];
		Check("sweep copy: the lists name only settings that exist", never.Concat(kept).Concat(across).All(real.Contains),
			string.Join(", ", never.Concat(kept).Concat(across).Where(n => !real.Contains(n))));
		Check("sweep copy: a setting in no list is never copied", !GamerFarm.Core.SettingsCopy.Copied(new GamerFarm.Config.SettingDef("NotASetting", "x", "x", GamerFarm.Config.SettingKind.Bool, "x")));
		Check("sweep copy: what spends, trades, sends items, takes commands or switches human mode is kept as the account has it",
			new[] { "BoosterMake", "GemsForLevels", "SellSetsForLevels", "AcceptFairCardSwaps", "SendItemTypes", "SendOnFarmingFinished", "AutoTradeWith", "TradeMasters",
				"CommandMasters", "LegitMode", "BuyDailyLimit", "BuyWeeklyLimit", "CardSwapMaxLoss", "SpareMaxPrice", "SpareDailyValue", "SpareGemsSendTo", "BoosterSendTo" }.All(kept.Contains));

		// ── a copy from an account that does all of it, onto one that does none ──
		var src = new GamerFarm.Config.BotConfig {
			BoosterMake = GamerFarm.Modules.BoosterPick.Auto, GemsForLevels = true, SellSetsForLevels = true, BuyFullSets = true, AcceptFairCardSwaps = true, CardSwapsPerDay = 9,
			CardSwapMaxLoss = 5f, AcceptFromMasters = true, TradeMasters = "76561198000000777", AutoTradeWith = "old", DeclineOtherTrades = true, AcceptDonations = true,
			SendItemTypes = "cards, gems", SendOnFarmingFinished = true, SendEveryHours = 6, SpareGems = 4, SpareGemsSendTo = "old", BoosterUnopened = 2, BoosterSendTo = "old",
			CommandMasters = "76561198000000777", LegitMode = true, BuyDailyLimit = 99f, BuyWeeklyLimit = 999f, SpareMaxPrice = 50f, SpareDailyValue = 500f, SpareMinSale = 2f,
			PointsWeeklyCap = 99999, PointsKeepAtLeast = 0, IdleGames = [440], DiscoveryQueue = 2
		};
		var dst = new GamerFarm.Config.BotConfig { BoosterMake = 0, GemsForLevels = false, SellSetsForLevels = false, SpareGems = 1 };
		var plan = GamerFarm.Core.SettingsCopy.Build(src, dst, "cp-kept", 0);
		List<string> moved = [.. kept.Where(n => Json(GamerFarm.Config.Settings.Read(plan.Result, n)) != Json(GamerFarm.Config.Settings.Read(dst, n)))];
		Check("sweep copy: from an account that spends, trades and sends - none of it comes across; the account keeps every one of its own",
			(plan.Error == null) && (moved.Count == 0) && !plan.Result.LegitMode && (plan.Result.DiscoveryQueue == 2), string.Join(", ", moved));

		// ── the preview hides nothing ──
		var many = new GamerFarm.Config.BotConfig();
		var far = new GamerFarm.Config.BotConfig {
			WeekdayHours = 3, WeekendHours = 5, DayOffChancePct = 7, DayStartVaryMinutes = 11, BedVaryMinutes = 13, LateNightExtraHours = 1, SleepMinHours = 6, SleepMaxHours = 9,
			PureMainDayChancePct = 17, NewGamesFirst = !many.NewGamesFirst, LongerRhythms = !many.LongerRhythms, JoinFriends = !many.JoinFriends, WarmUpMinMinutes = 2, WarmUpMaxMinutes = 4,
			SessionMinMinutes = 30, SessionMaxMinutes = 90, BreakMinMinutes = 5, BreakMaxMinutes = 20, MealBreaksPerDay = 1, MealBreakMinutes = 25, MaxSignOutsPerDay = 1,
			OfflineIdleAtNight = !many.OfflineIdleAtNight, ActOnlyWhileAwake = !many.ActOnlyWhileAwake, QuietThingsWaitForDay = !many.QuietThingsWaitForDay, IdleGames = [440, 730],
			IdleWholeLibrary = !many.IdleWholeLibrary, SkipRefundableGames = !many.SkipRefundableGames, RotateIdleGames = !many.RotateIdleGames, CustomGameNameEnabled = !many.CustomGameNameEnabled,
			CustomGameName = "x", PlayWhileFarming = !many.PlayWhileFarming, FarmCards = !many.FarmCards, PriorityGames = [10], FarmPriorityOnly = !many.FarmPriorityOnly, BlacklistedGames = [20],
			SkipUnplayedGames = !many.SkipUnplayedGames, FarmInSittings = !many.FarmInSittings, FarmOffline = !many.FarmOffline, StopWhenFarmingDone = !many.StopWhenFarmingDone,
			CraftBadges = !many.CraftBadges, CraftFoilBadges = !many.CraftFoilBadges, SpareFoils = !many.SpareFoils, DiscoveryQueue = 2, SaleEvents = !many.SaleEvents, WatchBans = !many.WatchBans,
			ShowInventoryValue = !many.ShowInventoryValue, AcceptGifts = !many.AcceptGifts, AcceptFriendRequests = !many.AcceptFriendRequests, AcceptGroupInvites = !many.AcceptGroupInvites
		};
		var big = GamerFarm.Core.SettingsCopy.Build(far, many, "cp-big", 0);
		string text = GamerFarm.Core.SettingsCopy.PreviewText("far", "cp-big", big);
		Check("sweep copy: the preview lists every change - none cut off - and says what's kept as the account has it",
			(big.Changes.Count > 40) && big.Changes.All(c => text.Contains($"  {c.Label}: ", StringComparison.Ordinal)) && !text.Contains("...and ", StringComparison.Ordinal)
			&& text.Contains("Kept as cp-big has them: whatever spends money, gems or points, trades, sends items away or takes commands", StringComparison.Ordinal),
			$"{big.Changes.Count} changes");

		return Task.CompletedTask;
	}
}

/// <summary>1.8.2 sweep: fair card swaps keep to the keep lists like paired swaps; a paired swap's hold asked with its trade token. Fakes only.</summary>
static class SweepSwapChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-sweepswap-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		GamerFarm.Modules.BuyLedger.ForgetLoaded();
		List<GamerFarm.Core.Bot> bots = [];
		const ulong YouId = 76561198000009902UL;

		try {
			// ── "Keep this many of each card" ──
			Type fs = typeof(GamerFarm.Core.Bot).Assembly.GetType("GamerFarm.Modules.FairSwap")!;
			Type cardT = fs.GetNestedType("Card", BindingFlags.NonPublic)!;
			object Card(uint game, ulong cls) => Activator.CreateInstance(cardT, [game, cls])!;
			object CardList(params object[] cards) { var l = (IList) Activator.CreateInstance(typeof(List<>).MakeGenericType(cardT))!; foreach (var c in cards) l.Add(c); return l; }
			object Holdings(params (uint g, ulong c, int n)[] h) { var d = (IDictionary) Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(cardT, typeof(int)))!; foreach (var (g, c, n) in h) d[Card(g, c)] = n; return d; }
			bool Fair(object give, object get, object ours, int keep) {
				var r = fs.GetMethod("JudgeKeeping", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [give, get, ours, keep])!;
				return (bool) r.GetType().GetField("Item1")!.GetValue(r)!;
			}

			Check("sweep swaps: keeping 2 of each card - 2 of A, none of B: A for B would leave 1, refused; 3 of A: fair",
				!Fair(CardList(Card(1, 10)), CardList(Card(1, 20)), Holdings((1, 10, 2)), 2) && Fair(CardList(Card(1, 10)), CardList(Card(1, 20)), Holdings((1, 10, 3)), 2)
				&& Fair(CardList(Card(1, 10)), CardList(Card(1, 20)), Holdings((1, 10, 2)), 1));

			// ── keep lists: a fair swap never gives a card of a game, or a card, on them - before the inventory is even read ──
			MethodInfo judge = fs.GetMethod("JudgeAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
			Type fairCard = judge.GetParameters()[2].ParameterType.GetGenericArguments()[0];
			GamerFarm.Core.TradeOffers.Item Ci(ulong asset, ulong cls, uint game, string name) =>
				new(753, "6", asset, cls, 0, 1, "Some Game Trading Card", name, game, true, "", $"{game}-{name}");

			async Task<(bool? Fair, string Why)> Judge(GamerFarm.Core.Bot b, GamerFarm.Core.TradeOffers.Offer offer) {
				object task = judge.Invoke(null, [b, offer, Array.CreateInstance(fairCard, 0), CancellationToken.None])!;
				await (Task) task;
				object result = task.GetType().GetProperty("Result")!.GetValue(task)!;
				return ((bool?) result.GetType().GetField("Item1")!.GetValue(result), ((GamerFarm.Core.Said) result.GetType().GetField("Item2")!.GetValue(result)!).ToEnglish());
			}

			var keepBot = new GamerFarm.Core.Bot("sw-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig { SpareKeepGames = [270310], SpareKeepItems = "Precious" });
			bots.Add(keepBot);
			var byGame = await Judge(keepBot, new(1, YouId, GamerFarm.Core.TradeOffers.Active, false, null, [Ci(1, 1, 270310, "Scout")], [Ci(91, 3, 270310, "Pyro")]));
			var byName = await Judge(keepBot, new(2, YouId, GamerFarm.Core.TradeOffers.Active, false, null, [Ci(2, 1, 440, "Precious")], [Ci(92, 3, 440, "Pyro")]));
			Check("sweep swaps: a fair swap asking for a card of a keep-list game (270310), or one kept by name - not fair, said why",
				(byGame.Fair == false) && byGame.Why.Contains("keep list", StringComparison.Ordinal) && (byName.Fair == false) && byName.Why.Contains("keep list", StringComparison.Ordinal),
				$"{byGame.Why} / {byName.Why}");
			string fairSrc = Src("src/GamerFarm/Modules/FairSwap.cs");
			Check("sweep swaps: a fair swap never gives a copy promised to a paired swap, and those don't count as held",
				fairSrc.Contains("HashSet<ulong> reserved = CardExchange.Reserved(bot.Name, bot.SteamId, now);", StringComparison.Ordinal)
				&& fairSrc.Contains("|| reserved.Contains(Num64(Text(asset, \"assetid\")))) {", StringComparison.Ordinal)
				&& fairSrc.Contains("return JudgeKeeping(cards.Giving, cards.Receiving, ours, rules.Keep);", StringComparison.Ordinal));

			// ── a swap's trade hold: asked with the partner's trade token when the paired match came with one ──
			var hBot = new GamerFarm.Core.Bot("sw-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig());
			bots.Add(hBot);
			var trades = new GamerFarm.Modules.Trading(hBot);
			List<string> asked = [];
			typeof(GamerFarm.Modules.Trading).GetProperty("ReadHold", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(trades,
				(Func<ulong, string, CancellationToken, Task<TimeSpan?>>) ((_, token, _) => { asked.Add(token); return Task.FromResult<TimeSpan?>(TimeSpan.Zero); }));
			MethodInfo holdVerdict = typeof(GamerFarm.Modules.Trading).GetMethod("HoldVerdictAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
			var stranger = new GamerFarm.Core.TradeOffers.Offer(4243, YouId, GamerFarm.Core.TradeOffers.Active, false, null, [Ci(1, 10, 440, "Card10")], [Ci(901, 40, 440, "Card40")]);
			bool? clear = await (Task<bool?>) holdVerdict.Invoke(trades, [stranger, false, CancellationToken.None])!;
			Check("sweep swaps: a stranger's fair swap is asked about with no token (none is known); clear of holds - it may go",
				(clear == true) && asked is [""], string.Join(",", asked));
			Check("sweep swaps: a paired swap's hold is asked with the trade token its match came with",
				Src("src/GamerFarm/Modules/Trading.Holds.cs").Contains("&& (match.You == offer.Partner) && CardExchange.TokenOk(match.Token) ? match.Token : \"\";", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Modules/Trading.Holds.cs").Contains("TradeOffers.HoldAsync(Bot, offer.Partner, ct, token)", StringComparison.Ordinal));
		} finally {
			foreach (var b in bots) {
				await b.DisposeAsync();
			}

			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}

/// <summary>1.8.2 sweep: listings - what a buyer is really charged is what's written down; an unreadable answer is never "no listings". Fakes only.</summary>
static class SweepListingChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");
		var realGet = GamerFarm.Core.SparePrices.Get;

		try {
			GamerFarm.Core.SparePrices.Get = (path, _) => Task.FromResult<(string?, bool)>((path.Contains("SlHat", StringComparison.Ordinal)
				? "{\"success\":true,\"lowest_price\":\"$0.23\",\"volume\":\"50\",\"median_price\":\"$0.23\"}" : null, true));
			var offer = new GamerFarm.Core.Seller.Offer(9201, "Team Fortress 2", "SlHat", 23, 23, 19, "440-SlHat");
			var (priced, _) = await GamerFarm.Core.Seller.RepriceAsync(offer, 1, 3, 50, null, null, CancellationToken.None, floorPct: 80);
			Check("sweep listings: aimed at 0.22, the seller gets 0.19 and the buyer is charged 0.21 - 0.21 is what's written down as ours, never the 0.22 aimed at",
				priced is { YouGetCents: 19, BuyerCents: 21 } && (GamerFarm.Core.Seller.FeesFor(19) == 2), $"{priced?.YouGetCents} {priced?.BuyerCents}");
			string seller = Src("src/GamerFarm/Core/Seller.cs");
			Check("sweep listings: an answer about the listings it can't read is 'not known' - never 'no listings'",
				seller.Contains("return new ListingsRead(null, nowhere);", StringComparison.Ordinal) && !seller.Contains("return found ?? [];", StringComparison.Ordinal));
		} finally {
			GamerFarm.Core.SparePrices.Get = realGet;
			GamerFarm.Core.MarketQuotes.Reset();
		}
	}
}

/// <summary>
/// 1.8.2: "dear" games - cards held for a badge that are worth more sold than the levels they'd make (Modules/DearCards.cs).
/// The owner's case: Arcane Raise, 7 cards worth about 5.70 CAD after Steam's fee, its badge at level 1, Rose missing,
/// while whole sets cost about 0.40 a level. Fakes only - nothing reaches Steam.
/// </summary>
static class DearCardsChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-dear-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		GamerFarm.Modules.BuyLedger.ForgetLoaded();
		GamerFarm.Modules.DearCards.ForgetSaid();
		GamerFarm.Core.MarketQuotes.Reset();
		List<GamerFarm.Core.Bot> bots = [];
		const uint Arcane = 603750;
		const int Cad = 20;
		string[] names = ["Heart", "Ribbon", "Rose", "Shield", "Skull"];
		Dictionary<string, int> lowest = new() { ["Heart"] = 152, ["Ribbon"] = 104, ["Rose"] = 59, ["Shield"] = 69, ["Skull"] = 58 };
		Dictionary<string, int> copies = new() { ["Heart"] = 2, ["Ribbon"] = 1, ["Rose"] = 0, ["Shield"] = 2, ["Skull"] = 2 };
		string A(string card) => $"{Arcane}-{card} (Arcane Raise)";
		string CardOf(string hash) => hash[(hash.IndexOf('-') + 1)..hash.IndexOf(' ')];
		string[] set = [.. names.Select(A)];
		GamerFarm.Core.MarketQuote Q(string hash, int price, int sales = 150) => new(hash, Cad, price, price + 2, sales, DateTime.UtcNow.Ticks);
		Dictionary<string, int> Held() => names.Where(n => copies[n] > 0).ToDictionary(A, n => copies[n]);
		Dictionary<string, GamerFarm.Core.MarketQuote?> Quotes() => names.ToDictionary(A, n => (GamerFarm.Core.MarketQuote?) Q(A(n), lowest[n]));

		// The account: a robot, buying cards turned on through 'buy on', selling sets for levels on (its default).
		GamerFarm.Core.Bot NewBot(Action<GamerFarm.Config.BotConfig>? more = null) {
			var cfg = new GamerFarm.Config.BotConfig { CraftBadges = true, BuyFullSets = true, BuyDailyLimit = 5, BuyWeeklyLimit = 10, LegitMode = false };
			more?.Invoke(cfg);
			var b = new GamerFarm.Core.Bot("dear-" + Guid.NewGuid().ToString("N")[..8], cfg);
			bots.Add(b);
			GamerFarm.Core.Switches.Set(b, GamerFarm.Core.Switches.Buy, true);
			return b;
		}

		// The market as the owner saw it: Arcane Raise's cards held, Rose missing (and cheap to buy - so buying would buy it
		// first), three whole cheap sets at 0.40, a wallet with 0.50 in it.
		FakeCardMarket Market() {
			var m = new FakeCardMarket { Wallet = new(50, Cad, false, 0) };
			m.Levels[Arcane] = 1;
			m.Sets[Arcane] = new(Arcane, "Arcane Raise", set, names.ToDictionary(A, n => lowest[n] * 3 / 4));
			m.Held[Arcane] = Held();
			m.Books[A("Rose")] = FakeCardMarket.B(20);

			foreach (string n in names.Where(static n => n != "Rose")) {
				m.Books[A(n)] = FakeCardMarket.B(lowest[n]);
			}

			foreach (string n in names) {
				m.Quotes[A(n)] = Q(A(n), lowest[n]);
			}

			foreach (uint app in new uint[] { 600, 601, 602 }) {
				m.Cheapest.Add(app);
				m.Sets[app] = new(app, $"Cheap {app}", [$"{app}-X", $"{app}-Y", $"{app}-Z"], new Dictionary<string, int> { [$"{app}-X"] = 5, [$"{app}-Y"] = 5, [$"{app}-Z"] = 5 });
				m.Books[$"{app}-X"] = FakeCardMarket.B(13);
				m.Books[$"{app}-Y"] = FakeCardMarket.B(13);
				m.Books[$"{app}-Z"] = FakeCardMarket.B(14);
			}

			return m;
		}

		// The inventory the plan read: the Arcane Raise cards held, and two foil ones beside them.
		async Task<GamerFarm.Core.InventoryContents> Inventory() {
			List<string> assets = [], descriptions = [];
			int n = 0;

			void Card(string hash, bool foil) {
				n++;
				assets.Add($"{{\"assetid\":\"{5000 + n}\",\"classid\":\"{n}\",\"instanceid\":\"0\",\"amount\":\"1\"}}");
				descriptions.Add($"{{\"classid\":\"{n}\",\"instanceid\":\"0\",\"type\":\"Arcane Raise {(foil ? "Foil " : "")}Trading Card\",\"marketable\":1,\"market_fee_app\":\"{Arcane}\",\"market_hash_name\":\"{hash}{(foil ? " (Foil)" : "")}\"}}");
			}

			foreach (string c in names) {
				for (int i = 0; i < copies[c]; i++) {
					Card(A(c), false);
				}
			}

			Card(A("Heart"), true);
			Card(A("Rose"), true);
			string json = $"{{\"success\":1,\"assets\":[{string.Join(",", assets)}],\"descriptions\":[{string.Join(",", descriptions)}],\"more_items\":0}}";
			return (await GamerFarm.Core.Inventory.ReadAsync((_, _) => Task.FromResult<string?>(json), 1, 753, "6", CancellationToken.None))!;
		}

		GamerFarm.Modules.CardBuyer Buyer(GamerFarm.Core.Bot b, FakeCardMarket m, List<GamerFarm.Modules.DearCards.Verdict> listed) {
			var buyer = new GamerFarm.Modules.CardBuyer(b, m, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock) { ProofWait = static () => TimeSpan.Zero, SendGap = static () => TimeSpan.Zero };
			buyer.ProofGap = TimeSpan.Zero;
			buyer.ListDear = (_, v, _, _) => {
				listed.Add(v);
				return Task.FromResult(v.Listing);
			};
			b.AddModule(buyer);
			return buyer;
		}

		List<string> Said(GamerFarm.Core.Bot b, long since) =>
			[.. GamerFarm.Log.Recent(500).Where(e => (e.Seq > since) && (e.Source == b.Name)).Select(static e => $"{e.Level} {e.Said.ToEnglish()}")];
		long Mark() => GamerFarm.Log.Recent(1).LastOrDefault()?.Seq ?? 0;

		try {
			// ── the decision on its own ──
			List<long> cheap = [30, 40];   // past a 0.50 wallet: the levels more money buys, cheapest first
			var arcane = GamerFarm.Modules.DearCards.Decide(Arcane, "Arcane Raise", Cad, 1, set, Held(), Quotes(), cheap, 50);
			Check("dear: Arcane Raise - 7 cards worth about 5.70 after Steam's fee buy about 14 cheap levels; kept they make 2 (and still need 2.22 of missing cards): sold",
				arcane is { Dear: true, Unsure: false, Kept: 2, KeepCost: 222, Listing: 7 } && (arcane.Proceeds is > 540 and < 600) && (arcane.Sold >= 12) && (arcane.SoldSaving > arcane.Sold)
				&& (arcane.Cards.Count == 4) && arcane.Cards.All(static c => c.Sold && (c.Buyer == c.Lowest - 1)) && arcane.Why.Contains("selling buys about", StringComparison.Ordinal),
				$"{arcane.Dear} kept {arcane.Kept} cost {arcane.KeepCost} proceeds {arcane.Proceeds} sold {arcane.Sold}/{arcane.SoldSaving} listing {arcane.Listing} · {arcane.Why}");

			string[] small = ["700-a", "700-b", "700-c", "700-d", "700-e"];
			var cheapGame = GamerFarm.Modules.DearCards.Decide(700, "Cheap Cards", Cad, 0, small, small.Take(3).ToDictionary(static c => c, static _ => 1),
				small.ToDictionary(static c => c, c => (GamerFarm.Core.MarketQuote?) Q(c, 5)), cheap, 50);
			Check("dear: a game whose cards are worth a few cents - keeping wins (1 level kept, the money buys none): not dear, nothing to list",
				cheapGame is { Dear: false, Unsure: false, Kept: 1, Sold: 0 } && cheapGame.Why.StartsWith("keeping makes 1 level(s)", StringComparison.Ordinal), cheapGame.Why);

			var dearer = GamerFarm.Modules.DearCards.Decide(Arcane, "Arcane Raise", Cad, 1, set, Held(), Quotes(), [400, 400, 400], 50);
			Check("dear: levels at 4.00 each - selling buys 1 or 2, keeping makes 2: kept (selling has to win by a whole level and 15%)",
				dearer is { Dear: false, Unsure: false } && GamerFarm.Modules.DearCards.Wins(3, 2) && !GamerFarm.Modules.DearCards.Wins(2, 2)
				&& !GamerFarm.Modules.DearCards.Wins(4, 4) && GamerFarm.Modules.DearCards.Wins(5, 4) && !GamerFarm.Modules.DearCards.Wins(0, 0),
				dearer.Why);

			// 1.8.5: cards Steam has locked for good make levels but are never money; locked for now (a pack made with gems in
			// their 7 days) still count - they're sold once the lock ends, and said once meanwhile, not "selling" every look.
			var lockedForGood = GamerFarm.Modules.DearCards.Decide(Arcane, "Arcane Raise", Cad, 1, set, Held(), Quotes(), cheap, 50, forSale: new Dictionary<string, int>());
			var noShield = Held().Where(c => c.Key != A("Shield")).ToDictionary(static c => c.Key, static c => c.Value);
			var partly = GamerFarm.Modules.DearCards.Decide(Arcane, "Arcane Raise", Cad, 1, set, Held(), Quotes(), cheap, 50, forSale: noShield);
			Check("dear 1.8.5: no card Steam ever lets go on the market - kept for the badge, nothing listed; one such card left out of what's sold",
				lockedForGood is { Dear: false, Unsure: false, Kept: 2, Listing: 0 } && lockedForGood.Why.StartsWith("Steam doesn't let its cards be sold", StringComparison.Ordinal)
				&& partly.Cards.All(c => c.Hash != A("Shield")) && (partly.Listing == arcane.Listing - Held()[A("Shield")]),
				$"{lockedForGood.Why} / {partly.Listing} of {arcane.Listing}");

			DateTime ends = new(2026, 10, 26, 7, 0, 0, DateTimeKind.Utc);
			List<GamerFarm.Core.SpareItem> lockedItems = [
				new(1, Arcane, GamerFarm.Core.SpareKind.Card, A("Heart"), "Heart", false, false, TradableAfter: ends),
				new(2, Arcane, GamerFarm.Core.SpareKind.Card, A("Shield"), "Shield", false, false),
				new(3, Arcane, GamerFarm.Core.SpareKind.Card, A("Skull"), "Skull", true, true),
				new(4, Arcane, GamerFarm.Core.SpareKind.FoilCard, A("Heart") + " (Foil)", "Heart (Foil)", true, true)];
			var forSale = GamerFarm.Modules.DearCards.ForSaleOf(lockedItems, Arcane, false);
			string until = GamerFarm.Modules.DearCards.LockedSaid(arcane with { Cards = [.. arcane.Cards.Where(c => c.Hash == A("Heart"))] }, lockedItems).ToEnglish();
			string noDate = GamerFarm.Modules.DearCards.LockedSaid(arcane with { Cards = [.. arcane.Cards.Where(c => c.Hash == A("Shield"))] }, lockedItems).ToEnglish();
			Check("dear 1.8.5: for sale = marketable or locked for now (not locked for good, not the foil); the lock's end is said (Pony Island said 'selling' every look for days)",
				(forSale.Count == 2) && forSale.ContainsKey(A("Heart")) && forSale.ContainsKey(A("Skull")) && !forSale.ContainsKey(A("Shield"))
				&& until.StartsWith("Arcane Raise: its cards are locked by Steam until " + ends.ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
				&& noDate.Contains("right now - sold once it does", StringComparison.Ordinal), $"{string.Join(",", forSale.Keys)} / {until} / {noDate}");

			var noPrice = Quotes();
			noPrice[A("Shield")] = null;
			var silent = GamerFarm.Modules.DearCards.Decide(Arcane, "Arcane Raise", Cad, 1, set, Held(), noPrice, cheap, 50);
			var noRose = Quotes();
			noRose.Remove(A("Rose"));
			var roseFree = GamerFarm.Modules.DearCards.Decide(Arcane, "Arcane Raise", Cad, 1, set, Held(), noRose, cheap, 50);
			Check("dear: a card held with no price now - not sure, nothing listed; a missing card with no price is counted free (which only favours keeping)",
				silent is { Unsure: true, Dear: false, Listing: 0 } && silent.Why.Contains("no market price for Shield", StringComparison.Ordinal)
				&& roseFree is { Dear: true, KeepCost: 104 }, $"{silent.Why} / {roseFree.KeepCost}");

			var slowHeart = Quotes();
			slowHeart[A("Heart")] = Q(A("Heart"), 152, sales: 3);
			var slowMatters = GamerFarm.Modules.DearCards.Decide(Arcane, "Arcane Raise", Cad, 1, set, Held(), slowHeart, [200, 200, 200], 50);
			var slowNot = GamerFarm.Modules.DearCards.Decide(Arcane, "Arcane Raise", Cad, 1, set, Held(), slowHeart, cheap, 50);
			Check("dear: a card that sold under 10 times in the last day - when the verdict hangs on it, not sure (kept); when it doesn't, the rest are sold and it's kept",
				slowMatters is { Unsure: true, Dear: false } && slowMatters.Why.Contains("sold only 3 time(s)", StringComparison.Ordinal)
				&& slowNot is { Dear: true, Listing: 5 } && slowNot.Cards.Single(c => c.Hash == A("Heart")) is { Sold: false, Sales: 3 },
				$"{slowMatters.Why} / {slowNot.Why} {slowNot.Listing}");
			var slowWaited = GamerFarm.Modules.DearCards.Decide(Arcane, "Arcane Raise", Cad, 1, set, Held(), slowHeart, [200, 200, 200], 50, waited: true);
			Check("dear: a card that hardly sells held the verdict back for 2 days - sold all the same, that card too (a slow sale beats a stuck one)",
				slowMatters.Slow && slowWaited is { Dear: true, Listing: 7 } && slowWaited.Cards.Single(c => c.Hash == A("Heart")).Sold, slowWaited.Why);

			// ── a look that buys: Arcane Raise is found dear, written down, its cards listed - and Rose isn't bought ──
			var inventory = await Inventory();
			var live = NewBot();
			var liveMarket = Market();
			liveMarket.Inventory = inventory;
			List<GamerFarm.Modules.DearCards.Verdict> listed = [];
			var liveBuyer = Buyer(live, liveMarket, listed);
			long at = Mark();
			var first = await liveBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			List<string> lines = Said(live, at);
			Check("dear look: Arcane Raise is sold - 7 cards listed through the listing path, written down as dear",
				(first.Dear.SingleOrDefault() is { App: Arcane, Dear: true, Listing: 7 }) && (listed.SingleOrDefault()?.App == Arcane) && (first.DearListed == 7)
				&& GamerFarm.Modules.BuyLedger.Of(live.Name).DearSince(DateTime.UtcNow.AddMinutes(-5)).Contains(Arcane),
				$"{first.Problem} · {string.Join(" / ", lines)}");
			Check("dear look: one short INFO line for the game - 'Arcane Raise: 7 cards worth more than their levels - selling for about 5.xx CAD ≈ N cheap levels' - each card at Debug, nothing else at Info",
				lines.Any(static l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^INFO Arcane Raise: 7 cards worth more than their levels - selling for about 5\.\d\d CAD ≈ \d+ cheap levels$"))
				&& (lines.Count(static l => l.StartsWith("DEBUG Heart (Arcane Raise) (Arcane Raise) x2 · lowest 1.52 CAD · you get ", StringComparison.Ordinal)) == 1)
				&& (lines.Count(static l => l.StartsWith("INFO ", StringComparison.Ordinal) && l.Contains("Arcane", StringComparison.Ordinal)) == 1),
				string.Join(" / ", lines));
			Check("dear look: buying doesn't buy its missing card (Rose, the cheapest level on the plan) the look it's found dear",
				!liveMarket.Bought.Any(static b => b.Hash.StartsWith("603750-", StringComparison.Ordinal)), string.Join(",", liveMarket.Bought));

			var second = await liveBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("dear look: the next look leaves the game alone - said in the plan's notes, a cheap whole set bought instead",
				(second.Plan?.Notes.Any(static n => (n.StartsWith("Arcane Raise", StringComparison.Ordinal) || n.StartsWith("app 603750", StringComparison.Ordinal)) && n.Contains(": its cards are worth more sold than the levels they'd make", StringComparison.Ordinal)) == true)
				&& !liveMarket.Bought.Any(static b => b.Hash.StartsWith("603750-", StringComparison.Ordinal)) && liveMarket.Bought.Any(static b => b.Hash.StartsWith("60", StringComparison.Ordinal)),
				string.Join("; ", second.Plan?.Notes ?? []) + " / " + string.Join(",", liveMarket.Bought));
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			Check("dear look: the mark is kept in the account's buying list - still there after a restart",
				GamerFarm.Modules.BuyLedger.Of(live.Name).DearSince(DateTime.UtcNow.AddMinutes(-5)).Contains(Arcane)
				&& File.ReadAllText(Path.Combine(root, "config", "state", $"buy-{live.Name}.json")).Contains("\"Dear\":true", StringComparison.Ordinal));

			// ── automatic booster packs: the dear game is never packed for ──
			var page = new GamerFarm.Modules.Boosters.Page(5000, 5000, 0, new Dictionary<uint, GamerFarm.Modules.Boosters.Offer> {
				[Arcane] = new(Arcane, "Arcane Raise", 1, 1200, false, ""),
				[800] = new(800, "Far Off", 1, 1000, false, "")
			});
			var held = new Dictionary<uint, Dictionary<string, int>> { [Arcane] = Held(), [800] = new() { ["800-a"] = 1 } };
			var plain = GamerFarm.Modules.BoosterPick.Rank(page, new Dictionary<uint, int> { [Arcane] = 1 }, held, [], new Dictionary<uint, DateTime>(), DateTime.UtcNow);
			var marked = GamerFarm.Modules.BoosterPick.Rank(page, new Dictionary<uint, int> { [Arcane] = 1 }, held, [], new Dictionary<uint, DateTime>(), DateTime.UtcNow,
				GamerFarm.Modules.DearCards.Marked(live));
			Check("dear packs: automatic would save gems for Arcane Raise (closest badge, 1 missing) - once it's dear, it's left out and the next game goes first",
				(plain.Ranked[0].App == Arcane) && (marked.Ranked[0].App == 800) && marked.Ranked.All(static c => c.App != Arcane) && (marked.Dear == 1)
				&& Src("src/GamerFarm/Modules/Boosters.Auto.cs").Contains("AutoMemory.Made, DateTime.UtcNow, DearCards.Marked(Bot), BuyLedger.Of(Bot.Name).PacksToOpen(DateTime.UtcNow));", StringComparison.Ordinal)
				&& GamerFarm.Modules.BoosterPick.Explain("x", GamerFarm.Modules.BoosterPick.Auto, page, marked, 0, true, true, 0).Contains("1 whose cards are worth more sold than kept", StringComparison.Ordinal),
				string.Join(",", marked.Ranked.Select(static c => c.App)));
			GamerFarm.Core.Switches.Set(live, GamerFarm.Core.Switches.Buy, false);
			Check("dear packs: with buying cards off nothing is left out - the money couldn't be spent",
				GamerFarm.Modules.DearCards.Marked(live).Count == 0);

			// Found worth keeping after all (prices fell): the mark comes off, buying and packs see it again.
			GamerFarm.Modules.DearCards.Note(live.Name, new GamerFarm.Modules.DearCards.Look([dearer]));
			Check("dear: weighed again and worth keeping after all - no longer marked",
				!GamerFarm.Modules.BuyLedger.Of(live.Name).DearSince(DateTime.MinValue).Contains(Arcane));

			// ── not sure: nothing changes - nothing listed, nothing marked, buying goes on as before ──
			async Task<(GamerFarm.Modules.CardBuyer.Result Result, List<GamerFarm.Modules.DearCards.Verdict> Listed, GamerFarm.Core.Bot Bot, FakeCardMarket Market)> Unsure(Action<FakeCardMarket> change) {
				var b = NewBot();
				var m = Market();
				m.Inventory = inventory;
				change(m);
				List<GamerFarm.Modules.DearCards.Verdict> got = [];
				var r = await Buyer(b, m, got).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
				return (r, got, b, m);
			}

			var stopped = await Unsure(m => m.Quotes[A("Ribbon")] = null);
			Check("not sure: the market stops answering part way through its cards - nothing listed or marked; 1.8.2: Rose waits until its cards are weighed (a day at most), the cheap sets are bought",
				(stopped.Result.Dear.Count == 0) && (stopped.Listed.Count == 0) && (GamerFarm.Modules.BuyLedger.Of(stopped.Bot.Name).DearSince(DateTime.MinValue).Count == 0)
				&& !stopped.Market.Bought.Any(static b => b.Hash.Contains("Rose", StringComparison.Ordinal)) && stopped.Market.Bought.Any(static b => b.Hash.StartsWith("60", StringComparison.Ordinal))
				&& (stopped.Result.Plan?.Skipped.Any(static s => s.Contains("waiting until they're weighed", StringComparison.Ordinal)) == true),
				string.Join(",", stopped.Market.Bought));
			var shortPlan = await Unsure(m => m.Books.Remove("601-Y"));
			Check("not sure: the plan's prices stopped part way (what the money buys isn't known) - nothing weighed, nothing listed",
				(shortPlan.Result.Plan?.Short == true) && (shortPlan.Result.Dear.Count == 0) && (shortPlan.Listed.Count == 0) && (shortPlan.Market.QuoteReads == 0),
				$"{shortPlan.Result.Plan?.Short} {shortPlan.Result.Dear.Count} {shortPlan.Market.QuoteReads}");
			var rich = await Unsure(m => m.Wallet = new(100_000, Cad, false, 0));
			Check("not sure: the wallet already pays for every level priced (what more money buys isn't priced) - nothing weighed, nothing listed",
				(rich.Result.Dear.Count == 0) && (rich.Listed.Count == 0) && (rich.Market.QuoteReads == 0), $"{rich.Result.Dear.Count} {rich.Market.QuoteReads}");
			var twice = NewBot();
			var twiceMarket = Market();
			twiceMarket.Quotes[A("Ribbon")] = null;
			var twiceBuyer = Buyer(twice, twiceMarket, []);
			at = Mark();
			await twiceBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			await twiceBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			List<string> notSureLines = Said(twice, at);
			Check("not sure: why is said once, at Debug - not at every look, never at Info",
				(notSureLines.Count(static l => l.StartsWith("DEBUG Arcane Raise: cards kept - not sure they're worth more sold · couldn't price its cards", StringComparison.Ordinal)) == 1)
				&& !notSureLines.Any(static l => l.StartsWith("INFO ", StringComparison.Ordinal) && l.Contains("not sure", StringComparison.Ordinal)),
				string.Join(" / ", notSureLines));

			// ── never: a game on the keep list, a card kept by name, a foil card, a whole set (SetSale's) ──
			async Task<GamerFarm.Modules.DearCards.Look> Weigh(GamerFarm.Config.BotConfig cfg, FakeCardMarket m, GamerFarm.Modules.DearCards.Extra? extra = null) {
				string acct = "dear-w" + Guid.NewGuid().ToString("N")[..6];
				var plan = await GamerFarm.Modules.BuyPlan.MakeAsync(cfg, m, GamerFarm.Modules.SwapCost.None, GamerFarm.Modules.BuyLedger.Of(acct), null, DateTime.UtcNow, CancellationToken.None);
				GamerFarm.Modules.GemsChoice.NoteCosts(acct, plan, DateTime.UtcNow);
				return await GamerFarm.Modules.DearCards.WeighAsync(plan, m, cfg, [], [], GamerFarm.Modules.GemsChoice.CostsOf(acct, plan.Currency, DateTime.UtcNow), CancellationToken.None, extra);
			}

			GamerFarm.Config.BotConfig WeighCfg() => new() { CraftBadges = true, BuyFullSets = true, BuyDailyLimit = 5 };
			string HeartFoil = GamerFarm.Modules.SetSale.FoilHash(A("Heart"));
			GamerFarm.Modules.DearCards.Extra Foils(int level) => new(new Dictionary<uint, Dictionary<string, int>> { [Arcane] = new() { [HeartFoil] = 1 } },
				new Dictionary<uint, int> { [Arcane] = level });

			var keepGame = Market();
			var kept = await Weigh(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyFullSets = true, BuyDailyLimit = 5, SpareKeepGames = [Arcane] }, keepGame, Foils(0));
			var keepName = Market();
			var keptByName = await Weigh(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyFullSets = true, BuyDailyLimit = 5, SpareKeepItems = "Heart (Arcane Raise)" }, keepName);
			var plainLook = await Weigh(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyFullSets = true, BuyDailyLimit = 5 }, Market());
			Check("never: a game on the keep list (\"Never touch items from these games\") - its foil cards neither - or one with a card kept by name: not weighed, not a price asked",
				(kept.Verdicts.Count == 0) && (keepGame.QuoteReads == 0) && (keptByName.Verdicts.Count == 0) && (keepName.QuoteReads == 0)
				&& (plainLook.Verdicts.SingleOrDefault() is { Dear: true, App: Arcane }),
				$"{kept.Verdicts.Count} {keptByName.Verdicts.Count} {plainLook.Verdicts.Count}");
			var offers = GamerFarm.Modules.DearCards.Offers(arcane, GamerFarm.Modules.SetSale.Copies(inventory, Arcane));
			var normal = GamerFarm.Core.LevelPlanner.NormalCards(inventory)[Arcane];
			Check("normal cards: every normal copy of the cards it sells is listed (7 listings, each its own copy) - never a foil copy with them",
				(offers.Count == 7) && (offers.Select(static o => o.AssetId).Distinct().Count() == 7) && offers.All(static o => !o.Hash.Contains("Foil", StringComparison.Ordinal))
				&& (normal.Keys.Count == 4) && !normal.Keys.Any(static k => k.Contains("Foil", StringComparison.Ordinal)),
				string.Join(",", offers.Select(static o => o.Hash)));

			// ── foils: weighed by the same rule - a foil badge is one level, made only by the whole foil set ──
			var foilMarket = Market();
			foreach (string n in names) { foilMarket.Quotes[GamerFarm.Modules.SetSale.FoilHash(A(n))] = Q(GamerFarm.Modules.SetSale.FoilHash(A(n)), n == "Heart" ? 650 : 300); }
			var foilLook = await Weigh(WeighCfg(), foilMarket, Foils(0));
			var foilDear = foilLook.Verdicts.SingleOrDefault(static v => v.Foil);
			var foilOffers = foilDear == null ? [] : GamerFarm.Modules.DearCards.Offers(foilDear, GamerFarm.Modules.SetSale.Copies(inventory, Arcane, foil: true));
			var madeFoil = Market();
			foreach (string n in names) { madeFoil.Quotes[GamerFarm.Modules.SetSale.FoilHash(A(n))] = Q(GamerFarm.Modules.SetSale.FoilHash(A(n)), 300); }
			var madeLook = await Weigh(WeighCfg(), madeFoil, Foils(1));
			Check("foils: a 6.50 foil Heart held for a foil badge not made yet (4 foil cards missing at 3.00) - kept it makes 1 level, sold it buys many: dear, its foil copy listed",
				foilDear is { Dear: true, Kept: 1, Listing: 1 } && (foilDear.KeepCost == 1200) && (foilOffers.Count == 1) && foilOffers[0].Hash.EndsWith(" (Foil)", StringComparison.Ordinal)
				&& madeLook.Verdicts.All(static v => !v.Foil),
				$"{string.Join(" | ", foilLook.Verdicts.Select(static v => $"{v.Foil} {v.Dear} {v.Why}"))} / made: {madeLook.Verdicts.Count}");
			Check("foils: a foil set ready to craft is weighed like any set (one level), its own foil cards listed",
				GamerFarm.Modules.SetSale.FoilSet(new(Arcane, "Arcane Raise", set, new Dictionary<string, int>())).Cards.All(static c => c.EndsWith(" (Foil)", StringComparison.Ordinal))
				&& GamerFarm.Modules.SetSale.Considered(1, 1) && Src("src/GamerFarm/Modules/SetSale.cs").Contains("Copies(inventory, verdict.App, verdict.Foil)", StringComparison.Ordinal));

			// ── whole sets: weighed with the rest of the game's cards - and badge crafting leaves a dear game's sets alone ──
			var whole = Market();
			whole.Held[Arcane][A("Rose")] = 1;
			var wholeLook = await Weigh(WeighCfg(), whole);
			var crafty = NewBot();
			GamerFarm.Modules.BuyLedger.Of(crafty.Name).AddSold(new GamerFarm.Modules.BuyLedger.SoldSet(DateTime.UtcNow, Arcane, Dear: true));
			var craftPicks = await GamerFarm.Modules.SetSale.ChooseAsync(crafty, [new(Arcane, 0, 1)], inventory, CancellationToken.None);
			Check("whole sets: a game holding a whole set is weighed with all its cards (never skipped); a dear game's set isn't crafted meanwhile - quietly",
				(wholeLook.Verdicts.SingleOrDefault() is { Dear: true, Kept: 2, KeepCost: 163 }) && (whole.QuoteReads == 5)
				&& craftPicks.Single() is { Choice: GamerFarm.Modules.SetSale.Choice.Wait, Quiet: true } && craftPicks[0].Reason.ToEnglish().Contains("being sold", StringComparison.Ordinal),
				$"{string.Join(" | ", wholeLook.Verdicts.Select(static v => $"{v.Dear} {v.Kept} {v.KeepCost} {v.Why}"))} / {craftPicks.Single().Reason.ToEnglish()}");

			// ── what's left of a set sold instead of crafted: sold too, never stranded ──
			var left = Market();
			left.Held[Arcane] = new() { [A("Heart")] = 1, [A("Skull")] = 1 };
			var leftLook = await Weigh(WeighCfg(), left, new GamerFarm.Modules.DearCards.Extra(Leftovers: [Arcane]));
			Check("leftovers: the cards left of a set sold instead of crafted are listed too (buying won't finish that badge for a month)",
				leftLook.Verdicts.SingleOrDefault() is { Dear: true, Kept: 0, Listing: 2 } && leftLook.Verdicts[0].Why.Contains("what's left of a set", StringComparison.Ordinal),
				string.Join(" | ", leftLook.Verdicts.Select(static v => v.Why)));

			// ── selling sets for levels (SetSale): several sets together, a set that waited, Steam not letting it buy ──
			List<(string, GamerFarm.Core.MarketQuote?)> setQuotes = [.. set.Select(h => (h, (GamerFarm.Core.MarketQuote?) Q(h, lowest[CardOf(h)])))];
			var one = GamerFarm.Modules.SetSale.Decide(Arcane, "Arcane Raise", Cad, setQuotes, Enumerable.Repeat(40L, 6), 50);
			var twoSets = GamerFarm.Modules.SetSale.Decide(Arcane, "Arcane Raise", Cad, setQuotes, Enumerable.Repeat(40L, 6), 50, sets: 2);
			var twoTight = GamerFarm.Modules.SetSale.Decide(Arcane, "Arcane Raise", Cad, setQuotes, [600L, 600L], 50, sets: 2);
			var twoCopies = names.ToDictionary(A, static _ => new List<ulong> { 1, 2 });
			Check("SetSale: one set as before (sold, 6 levels); two sets ready are weighed together - sold when they buy clearly more than 2 levels, crafted when not; 2 copies of each card listed",
				one is { Sell: true, Levels: 6, Sets: 1 } && twoSets is { Sell: true, Sets: 2 } && (twoSets.Proceeds == one.Proceeds * 2) && twoTight is { Sell: false, Sets: 2 }
				&& (GamerFarm.Modules.SetSale.Offers(twoSets, twoCopies)?.Count == 10) && (GamerFarm.Modules.SetSale.Offers(twoSets, names.ToDictionary(A, static _ => new List<ulong> { 1 })) == null),
				$"{one.Why} / {twoSets.Why} / {twoTight.Why}");
			List<(string, GamerFarm.Core.MarketQuote?)> slowSet = [.. setQuotes.Select(q => q.Item1 == A("Heart") ? (q.Item1, (GamerFarm.Core.MarketQuote?) Q(A("Heart"), 152, sales: 2)) : q)];
			var holds = GamerFarm.Modules.SetSale.Decide(Arcane, "Arcane Raise", Cad, slowSet, Enumerable.Repeat(40L, 6), 50);
			var goes = GamerFarm.Modules.SetSale.Decide(Arcane, "Arcane Raise", Cad, slowSet, Enumerable.Repeat(40L, 6), 50, waited: true);
			Check("SetSale: a set whose card hardly sells waits - after 2 days it's listed all the same, a cent under the cheapest",
				holds is { Hold: true, Slow: true, Sell: false } && goes is { Sell: true, Hold: false } && goes.Why.Contains("waited long enough", StringComparison.Ordinal)
				&& (GamerFarm.Modules.SetSale.WaitAtMost == TimeSpan.FromDays(2)),
				$"{holds.Why} / {goes.Why}");

			var billBot = NewBot();
			var billMarket = Market();
			billMarket.Held[Arcane][A("Rose")] = 1;
			billMarket.Wallet = new(50, Cad, true, 0);   // billing details wanted, none saved: Steam won't let it buy by itself
			var billBuyer = Buyer(billBot, billMarket, []);
			at = Mark();
			var billed = await billBuyer.WeighSalesAsync([new GamerFarm.Modules.SetSale.Ready(Arcane, 0, 1)], CancellationToken.None, null, note: true);
			await billBuyer.WeighSalesAsync([new GamerFarm.Modules.SetSale.Ready(Arcane, 0, 1)], CancellationToken.None, null, note: true);
			List<string> billLines = Said(billBot, at);
			Check("SetSale: Steam won't let it buy cards by itself (no billing details) - a set worth more sold waits uncrafted, and the owner is told once",
				billed.Single() is { Hold: true, Sell: false } && billed[0].Why.Contains("won't let it buy cards by itself", StringComparison.Ordinal)
				&& (billLines.Count(static l => l.StartsWith("WARN sets worth more sold than crafted wait uncrafted", StringComparison.Ordinal)) == 1),
				$"{billed.Single().Why} / {string.Join(" / ", billLines)}");

			var slowBot = NewBot();
			var slowMarket = Market();
			slowMarket.Held[Arcane][A("Rose")] = 1;
			slowMarket.Quotes[A("Heart")] = Q(A("Heart"), 152, sales: 2);
			var slowBuyer = Buyer(slowBot, slowMarket, []);
			var waits = await slowBuyer.WeighSalesAsync([new GamerFarm.Modules.SetSale.Ready(Arcane, 0, 1)], CancellationToken.None, null, note: true);
			DateTime? since = GamerFarm.Modules.BuyLedger.Of(slowBot.Name).WaitingSince(Arcane, false);
			var previewed = await slowBuyer.WeighSalesAsync([new GamerFarm.Modules.SetSale.Ready(Arcane, 0, 1)], CancellationToken.None, null, note: false);
			GamerFarm.Modules.BuyLedger.Of(slowBot.Name).Wait(Arcane, false, false, DateTime.UtcNow);
			GamerFarm.Modules.BuyLedger.Of(slowBot.Name).Wait(Arcane, false, true, DateTime.UtcNow.AddDays(-3));
			var waitedLong = await slowBuyer.WeighSalesAsync([new GamerFarm.Modules.SetSale.Ready(Arcane, 0, 1)], CancellationToken.None, null, note: true);
			Check("SetSale: how long a set waited is written down (never by a preview) - once it has waited 2 days it's sold, and no longer waits",
				waits.Single() is { Hold: true } && (since != null) && previewed.Single() is { Hold: true } && waitedLong.Single() is { Sell: true }
				&& (GamerFarm.Modules.BuyLedger.Of(slowBot.Name).WaitingSince(Arcane, false) == null),
				$"{waits.Single().Why} / {waitedLong.Single().Why}");

			// ── human mode: one game a look, its listings only in its day, minutes apart ──
			var two = new List<GamerFarm.Modules.DearCards.Verdict> { arcane, arcane with { App = 700 } };
			string dearSrc = Src("src/GamerFarm/Modules/DearCards.cs");
			Check("human mode: one dear game a look (the rest at later looks); a robot lists them all; listings wait for its day and come minutes apart",
				(GamerFarm.Modules.DearCards.ThisLook(two, human: true).Count == 1) && (GamerFarm.Modules.DearCards.ThisLook(two, human: false).Count == 2)
				&& dearSrc.Contains("mayAct: gate == null ? null : () => gate.Open", StringComparison.Ordinal)
				&& dearSrc.Contains("Task.Delay(Rng.HumanMinutes(1, 4), t)", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Modules/CardBuyer.cs").Contains("DearCards.ThisLook(result.Dear, Bot.Cfg.LegitMode)", StringComparison.Ordinal));
			Check("listing: the same careful path as a set sold instead of crafted - priced again right before each, kept when it fell over a tenth, claimed and checked against trades and swaps",
				dearSrc.Contains("Seller.RepriceAsync(offer, verdict.Currency, 3, dump, null, null, token", StringComparison.Ordinal)
				&& dearSrc.Contains("!SetSale.StillPays(offer, now)", StringComparison.Ordinal) && dearSrc.Contains("await Seller.SellAsync(bot, offers, ct,", StringComparison.Ordinal));

			// ── the preview: read only ──
			var look = NewBot();
			var lookMarket = Market();
			List<GamerFarm.Modules.DearCards.Verdict> lookListed = [];
			var lookBuyer = Buyer(look, lookMarket, lookListed);
			(var preview, string off) = await lookBuyer.WeighDearAsync(inventory, CancellationToken.None);
			string shown = string.Join("\n", GamerFarm.Modules.DearCards.PreviewLines(look.Name, preview, off));
			Check("preview: each dear game with every card, its price and what it pays, levels kept against levels sold, and the word",
				(off.Length == 0) && shown.Contains("  Arcane Raise: sell - selling buys about", StringComparison.Ordinal)
				&& System.Text.RegularExpressions.Regex.IsMatch(shown, @"Heart \(Arcane Raise\)\s+x2  lowest 1\.52 CAD -> list at 1\.51 CAD, you get 1\.\d\d CAD each")
				&& System.Text.RegularExpressions.Regex.IsMatch(shown, @"kept: 2 level\(s\), after buying 2\.22 CAD of missing cards · sold: 5\.\d\d CAD after Steam's fee ≈ \d+ cheap level\(s\)")
				&& shown.Contains("nothing listed", StringComparison.Ordinal),
				shown);
			Check("preview: changes nothing - nothing listed, bought or written down as dear; the inventory it was handed isn't read again",
				(lookListed.Count == 0) && (lookMarket.Bought.Count == 0) && (GamerFarm.Modules.BuyLedger.Of(look.Name).DearSince(DateTime.MinValue).Count == 0)
				&& (lookMarket.CardsReads == 0));
			var offBot = NewBot(static c => c.SellSetsForLevels = false);
			(var offLook, string offWhy) = await Buyer(offBot, Market(), []).WeighDearAsync(inventory, CancellationToken.None);
			Check("preview: with selling sets for levels off, nothing is weighed - and it says so",
				(offLook.Verdicts.Count == 0) && offWhy.Contains("is off", StringComparison.Ordinal)
				&& string.Join("\n", GamerFarm.Modules.DearCards.PreviewLines(offBot.Name, offLook, offWhy)).Contains("not weighed", StringComparison.Ordinal));
			string commands = Src("src/GamerFarm/Commands.cs");
			Check("preview: 'sell <account> preview' shows it, on the inventory it just read - even when no copy is spare",
				commands.Contains("read: i => inventory = i", StringComparison.Ordinal) && commands.Contains("return string.Join(Environment.NewLine, [none, .. await DearPreviewAsync(bot, inventory).ConfigureAwait(false)]);", StringComparison.Ordinal));
			var def = GamerFarm.Config.Settings.FindBot("SellSetsForLevels");
			Check("setting: no new one - the same 'sell a set instead of crafting it' switch, and its explanation says so",
				def is { Advanced: true } && def.Tooltip.Contains("worth more sold than the levels they'd make", StringComparison.Ordinal));
		} finally {
			foreach (var b in bots) {
				await b.DisposeAsync();
			}

			GamerFarm.Modules.DearCards.ForgetSaid();
			GamerFarm.Modules.GemsChoice.ForgetCosts();
			GamerFarm.Core.MarketQuotes.Reset();
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}

/// <summary>
/// 1.8.2 gems fixes: a pack made to sell is never picked for a game whose pack or cards wouldn't be sold, and its cards are
/// sold; pack prices learned the most promising first, held ones always weighed; gems worth what a sack pays; gem values
/// kept over a restart; sealed packs that came in weighed; items over the price limit said once a day. Fakes only.
/// </summary>
static class GemsFixChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-gemsfix-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		var realGet = GamerFarm.Core.SparePrices.Get;

		try {
			const int Cad = 20;
			DateTime now = new(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);
			GamerFarm.Core.MarketQuote Q(string hash, int lowest, int sales, double hoursOld = 0) => new(hash, Cad, lowest, lowest, sales, now.AddHours(-hoursOld).Ticks);
			string sack = GamerFarm.Core.SparePrices.SackHash;
			IReadOnlyList<long> costs = [24, 24, 24, 24, 30, 30];
			GamerFarm.Modules.Boosters.Page Page() => new(5000, 5000, 0, new Dictionary<uint, GamerFarm.Modules.Boosters.Offer> {
				[500] = new(500, "Crypt", 1, 400, false, ""),
				[600] = new(600, "Arcane Raise", 1, 1200, false, ""),
				[700] = new(700, "Closest", 1, 1000, false, ""),
			});
			var ranking = new GamerFarm.Modules.BoosterPick.Ranking([new GamerFarm.Modules.BoosterPick.Candidate(700, "Closest", 1000, 6, 1, 3, 3, 0)], 0, 0, 0, 0);
			GamerFarm.Modules.GemsChoice.Inputs In(IReadOnlyCollection<uint>? keep = null) => new(Cad, Page(), ranking, costs, 0, [], now, keep);
			var arcane = new GamerFarm.Modules.CardSet(600, "Arcane Raise", ["600-A", "600-B", "600-C", "600-D", "600-E"],
				new Dictionary<string, int> { ["600-A"] = 60, ["600-B"] = 60, ["600-C"] = 60, ["600-D"] = 60, ["600-E"] = 60 });
			FakeGemsMarket Market() {
				var m = new FakeGemsMarket();
				m.Live[sack] = Q(sack, 50, 500);
				m.Live["500-Crypt Booster Pack"] = Q("500-Crypt Booster Pack", 30, 20);
				m.KnownSets[600] = arcane;
				return m;
			}
			bool Weighed(GamerFarm.Modules.GemsChoice.Choice c, uint app) =>
				c.Options.Any(o => (o.App == app) && (o.Way is GamerFarm.Modules.GemsChoice.Way.PackSell or GamerFarm.Modules.GemsChoice.Way.PackOpen));

			// ── 1. the maths and the seller agree ──
			var all = await GamerFarm.Modules.GemsChoice.WeighAsync(In(), Market(), 4, CancellationToken.None);
			var kept = Market();
			var keptChoice = await GamerFarm.Modules.GemsChoice.WeighAsync(In(keep: [500u, 600u]), kept, 4, CancellationToken.None);
			Check("gems fix: a game on the keep list is never a pack to sell nor one to open and sell - nor priced for it",
				Weighed(all, 500) && Weighed(all, 600) && !Weighed(keptChoice, 500) && !Weighed(keptChoice, 600)
				&& !kept.Asked.Contains("500-Crypt Booster Pack") && (keptChoice.Way != GamerFarm.Modules.GemsChoice.Way.PackOpen),
				GamerFarm.Modules.GemsChoice.Line(keptChoice));

			var lim = Market();
			long under = GamerFarm.Modules.GemsChoice.OpenedWorth(arcane, Cad, 1, lim, now, 0, live: false);
			long over = GamerFarm.Modules.GemsChoice.OpenedWorth(arcane, Cad, 1, lim, now, 0, live: false, maxCents: 50);
			lim.Held["600-A"] = Q("600-A", 40, 20);
			long mixed = GamerFarm.Modules.GemsChoice.OpenedWorth(arcane, Cad, 1, lim, now, 0, live: false, maxCents: 50);
			Check("gems fix: for a pack that came in (spare cards), a card over the price limit counts as nothing",
				(under > 0) && (over == 0) && (mixed == 3 * GamerFarm.Modules.GemsChoice.Receive(Q("600-A", 40, 20), 0) / 5), $"{under} {over} {mixed}");
			var dear = Market();
			dear.KnownSets[600] = arcane with { Usd = arcane.Usd.ToDictionary(static k => k.Key, static _ => 150) };   // every card 1.50 - over a 0.75 limit
			var dearChoice = await GamerFarm.Modules.GemsChoice.WeighAsync(In(), dear, 4, CancellationToken.None);
			Check("gems fix: a pack made to open and sell counts its cards at their real value, whatever the price limit - they're sold whatever it says",
				dearChoice.Options.Any(static o => (o.Way == GamerFarm.Modules.GemsChoice.Way.PackOpen) && (o.App == 600) && (o.Proceeds == 3 * GamerFarm.Core.Seller.ReceiveFor(GamerFarm.Core.Seller.UndercutFor(150))))
				&& (dearChoice.Way == GamerFarm.Modules.GemsChoice.Way.PackOpen), GamerFarm.Modules.GemsChoice.Line(dearChoice));

			var rules = new GamerFarm.Core.SpareRules { KeepGames = [800u], KeepNames = ["Kept Card"] };
			GamerFarm.Core.SpareItem C(uint app, string name) => new(1, app, GamerFarm.Core.SpareKind.Card, $"{app}-{name}", name, true, true, 1, 2, 0);
			Check("gems fix: a card from a pack made to sell is sold even when its game's badge is being levelled - only the keep list (game or name) keeps it",
				!GamerFarm.Modules.Boosters.KeepsOpened(600, C(600, "A"), rules) && GamerFarm.Modules.Boosters.KeepsOpened(800, C(800, "A"), rules)
				&& GamerFarm.Modules.Boosters.KeepsOpened(600, C(600, "Kept Card"), rules));
			string boostersGems = Src("src/GamerFarm/Modules/Boosters.Gems.cs");
			Check("gems fix: the seller and the maths read the same rules - the keep list goes into every weighing, the price limit into neither; a pack made to sell whose game went on the keep list is let go of",
				boostersGems.Contains("bot.Cfg.BoosterNeverOpen, DateTime.UtcNow, rules.KeepGames);", StringComparison.Ordinal)
				&& boostersGems.Contains("(o, token) => Priced(mins.GetValueOrDefault(o.AssetId, 1))(o, token),", StringComparison.Ordinal)
				&& boostersGems.Contains("GemsChoice.Inputs x = InputsOf(bot, cur, page, ranking, costs);", StringComparison.Ordinal)
				&& boostersGems.Contains("if (rules.KeepGames.Contains(own.App)) {\n\t\t\t\t\tAutoMemory.Remove(own);", StringComparison.Ordinal)
				&& !boostersGems.Contains("Levelling(", StringComparison.Ordinal));

			// ── 2. pack prices: the most promising first, held ones always weighed ──
			var many = new PromiseGemsMarket();
			many.Inner.Live[sack] = Q(sack, 50, 500);
			var big = new Dictionary<uint, GamerFarm.Modules.Boosters.Offer>();
			for (uint app = 1; app <= 12; app++) {
				big[app] = new(app, "G" + app, 1, 300 + app, false, "");
				many.Inner.Live[$"{app}-G{app} Booster Pack"] = new($"{app}-G{app} Booster Pack", Cad, null, null, 0, now.Ticks);
			}
			many.Promises[9] = 200;   // its cards are known to be dear
			many.Promises[4] = 30;
			many.Promises[11] = 5;
			await GamerFarm.Modules.GemsChoice.WeighAsync(new(Cad, new(5000, 5000, 0, big), ranking, costs, 0, [], now), many, GamerFarm.Modules.GemsChoice.LearnALook, CancellationToken.None);
			Check("gems fix: prices it doesn't hold are learned the most promising packs first (what's known of their cards or pack, for their gems), not the cheapest",
				many.Inner.Asked.SequenceEqual([sack, "9-G9 Booster Pack", "set:9", "4-G4 Booster Pack", "set:4"]), string.Join(",", many.Inner.Asked));

			var held = new FakeGemsMarket();
			held.Live[sack] = Q(sack, 50, 500);
			held.Held["500-Crypt Booster Pack"] = Q("500-Crypt Booster Pack", 30, 20, hoursOld: 30);
			held.KnownSets[600] = arcane;
			var heldChoice = await GamerFarm.Modules.GemsChoice.WeighAsync(In(), held, 0, CancellationToken.None);
			Check("gems fix: a pack or set price held fresh enough is weighed whatever the look's lookups - none left, both still count",
				Weighed(heldChoice, 500) && Weighed(heldChoice, 600) && held.Asked.SequenceEqual([sack]), $"{GamerFarm.Modules.GemsChoice.Line(heldChoice)} | {string.Join(",", held.Asked)}");
			Check("gems fix: the app's market holds sets read for buying cards and the spare-items shortlists, and knows what a pack promises",
				boostersGems.Contains("LevelPlanner.HeldWhole(app) is { } held", StringComparison.Ordinal) && boostersGems.Contains("ShortlistCards(app, GemsChoice.ChooseFresh)", StringComparison.Ordinal)
				&& boostersGems.Contains("public int? Promise(uint app) {", StringComparison.Ordinal));

			// ── 3. gems are worth what a sack pays, not its buyer price ──
			var sackPrice = new GamerFarm.Core.MarketPrice(94, now, 94, 500);
			int pays = GamerFarm.Core.SparePrices.Pays(sackPrice, 50).Cents;
			GamerFarm.Core.SparePrices.Get = (path, _) => Task.FromResult<(string?, bool)>((path.Contains("Sack", StringComparison.Ordinal)
				? "{\"success\":true,\"lowest_price\":\"CDN$ 0.94\",\"volume\":\"4000\",\"median_price\":\"CDN$ 0.94\"}" : null, true));
			await GamerFarm.Core.SparePrices.PriceSackAsync(Cad, CancellationToken.None);
			Check("gems fix: a sack at 0.94 pays 0.81 after the fee - what gems are worth; the buyer's price is no longer used",
				(pays == GamerFarm.Core.Seller.ReceiveFor(93)) && (pays == 81) && (GamerFarm.Core.SparePrices.SackPays(Cad, 50)?.Cents == 81)
				&& (GamerFarm.Core.SparePrices.Sack(Cad)?.Cents == 94) && (GamerFarm.Core.SparePrices.SackPays(3, 50) == null)
				&& (pays == GamerFarm.Modules.GemsChoice.Receive(Q(sack, 94, 500), 50)), $"{pays}");
			var spareRules = new GamerFarm.Core.SpareRules { MaxPriceCents = 500 };
			var card = new GamerFarm.Core.SpareItem(5, 900, GamerFarm.Core.SpareKind.Card, "900-X", "X", true, true, 1, 2, 0);
			var toGems = new GamerFarm.Core.SpareDecision(card, GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("x"), 0, 100);
			var nowQuote = new GamerFarm.Core.MarketQuote("900-X", Cad, 13, 13, 10, DateTime.UtcNow.Ticks);
			var byBuyer = GamerFarm.Core.SpareRun.BeforeGems(toGems, nowQuote, new GamerFarm.Core.MarketPrice(94, DateTime.UtcNow), spareRules, Cad, DateTime.UtcNow);
			var byPays = GamerFarm.Core.SpareRun.BeforeGems(toGems, nowQuote, GamerFarm.Core.SparePrices.Pays(new GamerFarm.Core.MarketPrice(94, DateTime.UtcNow, 94, 500), 50), spareRules, Cad, DateTime.UtcNow);
			Check("gems fix: an item whose sale pays 0.10 and whose 100 gems are worth 0.081 by what a sack pays is sold - by the sack's buyer price (0.094) it became gems",
				(byBuyer == null) && (byPays != null), byPays?.ToEnglish() ?? "-");
			Check("gems fix: every place that weighs gems against selling takes what a sack pays",
				Src("src/GamerFarm/Core/SpareRun.cs").Contains("Sack = SparePrices.SackPays(currency, rules.DumpPct),", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Core/Seller.cs").Contains("gemsWorth = Spare.GemsWorth(goo.Value, SparePrices.SackPays(currency, rules.DumpPct)!.Value.Cents);", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Core/SpareSteam.cs").Contains("SpareRun.BeforeGems(d, now, SparePrices.SackPays(currency, rules.DumpPct)", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Core/SpareSteam.cs").Contains("SparePrices.SackPays(currency, SpareRules.From(bot.Cfg).DumpPct),", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Core/SwitchPreview.cs").Contains("SparePrices.SackPays(look.Currency, look.Rules.DumpPct)", StringComparison.Ordinal));
			GamerFarm.Core.SparePrices.Reset();

			// ── 4. gem values: kept over a restart; one Steam didn't answer waits; the ones the most items wait on first ──
			GamerFarm.Core.SteamGems.ForgetLoaded();
			GamerFarm.Core.SpareItem G(ulong id, uint app, int type) => new(id, app, GamerFarm.Core.SpareKind.Card, $"{app}-C{id}", $"C{id}", true, true, 1, type, 0);
			GamerFarm.Core.SteamGems.Remember(G(1, 4400, 2), 40);
			GamerFarm.Core.SteamGems.ForgetLoaded();   // as after a restart
			bool kept1 = GamerFarm.Core.SteamGems.KnownValue(G(2, 4400, 2)) == 40;
			Check("gems fix: a gem value learned is kept over a restart (config/state/gemvalues.json) - every update forgot them all",
				kept1 && File.Exists(Path.Combine(root, "config", "state", "gemvalues.json")) && (GamerFarm.Core.SteamGems.KnownValue(G(3, 4401, 2)) == null));
			GamerFarm.Core.SteamGems.NoAnswer(G(4, 4402, 2), DateTime.UtcNow);
			Check("gems fix: one Steam didn't answer isn't asked again for a while; one known isn't asked at all",
				!GamerFarm.Core.SteamGems.Ask(G(4, 4402, 2), DateTime.UtcNow.AddHours(1)) && GamerFarm.Core.SteamGems.Ask(G(4, 4402, 2), DateTime.UtcNow.AddHours(7))
				&& !GamerFarm.Core.SteamGems.Ask(G(1, 4400, 2), DateTime.UtcNow) && GamerFarm.Core.SteamGems.Ask(G(3, 4401, 2), DateTime.UtcNow));

			GamerFarm.Core.SteamGems.ForgetLoaded();
			GamerFarm.Core.SparePrices.Get = static (_, _) => Task.FromResult<(string?, bool)>((null, false));
			List<GamerFarm.Core.SpareItem> items = [G(10, 5000, 2)];   // the one Steam won't say
			for (uint g = 1; g <= 90; g++) {
				items.Add(G(10 + g, 5000 + g, 2));
			}
			for (ulong n = 0; n < 5; n++) {
				items.Add(G(100 + n, 5099, 2));   // five copies wait on this one
			}
			var plan = new GamerFarm.Core.SparePlan([.. items.Select(static i => new GamerFarm.Core.SpareDecision(i, GamerFarm.Core.SpareVerdict.Unpriced, new GamerFarm.Core.Said("its gem value isn't known yet - kept")))]);
			var steam = new GemValueSteam { NoAnswerGame = 5000 };
			var gemRules = new GamerFarm.Core.SpareRules { On = true };
			await GamerFarm.Core.SpareRun.PriceAsync(() => plan, items, gemRules, 1, 0, false, false, steam, CancellationToken.None);
			List<uint> first = [.. steam.Asked];
			steam.Asked.Clear();
			await GamerFarm.Core.SpareRun.PriceAsync(() => plan, items, gemRules, 1, 0, false, false, steam, CancellationToken.None);
			List<uint> second = [.. steam.Asked];
			steam.Asked.Clear();
			GamerFarm.Core.SteamGems.ForgetLoaded();   // a restart
			await GamerFarm.Core.SpareRun.PriceAsync(() => plan, items, gemRules, 1, 0, false, false, steam, CancellationToken.None);
			List<uint> third = [.. steam.Asked];
			Check("gems fix: 80 gem values a look (1.8.3, was 20), the one the most items wait on first; the next look asks only the ones still unknown, not the one Steam didn't answer; after a restart only that one again",
				(first.Count == 80) && (first[0] == 5099) && first.Contains(5000u) && (second.Count == 12) && !second.Intersect(first).Any() && third.SequenceEqual([5000u]),
				$"{string.Join(",", first)} | {string.Join(",", second)} | {string.Join(",", third)}");
			GamerFarm.Core.SparePrices.Reset();
			GamerFarm.Core.SteamGems.ForgetLoaded();

			// ── 5. sealed packs that came in, weighed ──
			var pm = new FakeGemsMarket();
			pm.Held["600-Arcane Raise Booster Pack"] = Q("600-Arcane Raise Booster Pack", 100, 20);
			var forBadge = GamerFarm.Modules.GemsChoice.WeighPack(600, "Arcane Raise", "600-Arcane Raise Booster Pack", arcane, true, pm, Cad, now, 0, 0);
			var notLevelling = GamerFarm.Modules.GemsChoice.WeighPack(600, "Arcane Raise", "600-Arcane Raise Booster Pack", arcane, false, pm, Cad, now, 0, 0);
			var noSet = GamerFarm.Modules.GemsChoice.WeighPack(600, "Arcane Raise", "600-Arcane Raise Booster Pack", null, true, pm, Cad, now, 0, 0);
			var nothing = GamerFarm.Modules.GemsChoice.WeighPack(601, "Nothing", "601-Nothing Booster Pack", null, false, pm, Cad, now, 0, 0);
			Check("gems fix: a sealed pack weighed three ways - sold sealed, its 3 cards sold, opened for a badge it's levelling (its cards at what buying them costs)",
				(forBadge.Sealed == GamerFarm.Modules.GemsChoice.Receive(Q("x", 100, 20), 0)) && (forBadge.Cards == 3 * GamerFarm.Core.Seller.ReceiveFor(GamerFarm.Core.Seller.UndercutFor(60)))
				&& (forBadge.Badge == 180) && (forBadge.Best == GamerFarm.Modules.GemsChoice.PackUse.OpenBadge)
				&& (notLevelling.Badge == 0) && (notLevelling.Best == GamerFarm.Modules.GemsChoice.PackUse.OpenSell)
				&& (noSet.Best == GamerFarm.Modules.GemsChoice.PackUse.SellSealed) && (nothing.Best == GamerFarm.Modules.GemsChoice.PackUse.Unknown),
				$"{forBadge} {notLevelling.Best} {noSet.Best}");
			// 1.9.0: the worst pull is 3 x the cheapest card - only with EVERY card priced: one left out could be the cheapest.
			var arcaneGap = new GamerFarm.Modules.CardSet(600, "Arcane Raise", ["600-A", "600-B", "600-C", "600-D", "600-E"],
				new Dictionary<string, int> { ["600-A"] = 60, ["600-B"] = 60, ["600-C"] = 60, ["600-D"] = 60, ["600-E"] = 0 });
			var gapWorth = GamerFarm.Modules.GemsChoice.WeighPack(600, "Arcane Raise", "600-Arcane Raise Booster Pack", arcaneGap, false, pm, Cad, now, 0, 0);
			Check("gems fix: a sealed pack's worst pull is 3 x its cheapest card with every card priced - a card not priced leaves it unknown (0), never the cheapest of the rest",
				(forBadge.Guarantee == 3 * GamerFarm.Core.Seller.ReceiveFor(GamerFarm.Core.Seller.UndercutFor(60))) && (gapWorth.Cards > 0) && (gapWorth.Guarantee == 0),
				$"{forBadge} {gapWorth}");
			var close = new GamerFarm.Modules.GemsChoice.PackWorth(1, "x", 100, 110, 0);
			Check("gems fix: as for gems, a way that relies on the market more has to win clearly - 3 cards at 1.10 don't beat a sealed pack at 1.00",
				close.Best == GamerFarm.Modules.GemsChoice.PackUse.SellSealed);
			var defaults = new GamerFarm.Config.BotConfig();
			string fateDefault = GamerFarm.Modules.GemsChoice.Fate(defaults, forBadge, GamerFarm.Modules.GemsChoice.PackUse.OpenBadge);
			string fateAlways = GamerFarm.Modules.GemsChoice.Fate(new GamerFarm.Config.BotConfig { OpenBoosterPacks = 2 }, forBadge, GamerFarm.Modules.GemsChoice.PackUse.OpenBadge);
			string fateSell = GamerFarm.Modules.GemsChoice.Fate(new GamerFarm.Config.BotConfig { BoosterUnopened = 2, SpareItems = true }, noSet, GamerFarm.Modules.GemsChoice.PackUse.SellSealed);
			Check("gems fix: 'booster plan' says what the settings do with it - by default kept sealed, and which setting would do the best",
				(defaults.OpenBoosterPacks == 0) && (defaults.BoosterUnopened == 0)
				&& (fateDefault == "your settings keep it sealed - \"Open booster packs\": always would open it for its badge") && (fateAlways == "your settings open it")
				&& (fateSell == "your settings sell it sealed"), $"{fateDefault} | {fateAlways} | {fateSell}");
			Check("gems fix: 'booster plan' weighs the sealed packs that came in",
				Src("src/GamerFarm/Commands.Booster.cs").Contains("await Boosters.PacksPreviewAsync(b, inventory, badges.Levels, CancellationToken.None)", StringComparison.Ordinal));

			// ── 6. items over the price limit: one line, once a day ──
			GamerFarm.Core.SpareItem I(ulong id, string name) => new(id, 730, GamerFarm.Core.SpareKind.Other, "730-" + name, name, true, true);
			var overPlan = new GamerFarm.Core.SparePlan([
				new(I(1, "crown"), GamerFarm.Core.SpareVerdict.OverLimit, new GamerFarm.Core.Said("worth {0} - over your price limit, never touched", "2.78"), 278),
				new(I(2, "toilet"), GamerFarm.Core.SpareVerdict.OverLimit, new GamerFarm.Core.Said("worth {0} - over your price limit, never touched", "0.76"), 76),
				new(I(3, "other"), GamerFarm.Core.SpareVerdict.Keep, new GamerFarm.Core.Said("x"), 5)]);
			string overLine = GamerFarm.Core.SpareRun.OverLimitSaid(overPlan, 75, Cad)?.ToEnglish() ?? "";
			Check("gems fix: items over the price limit in one short line with what they're worth together",
				(overLine == "2 item(s) worth 3.54 CAD are over your 0.75 price limit - raise it to sell them")
				&& (GamerFarm.Core.SpareRun.OverLimitSaid(new GamerFarm.Core.SparePlan([]), 75, Cad) == null), overLine);
			var ledger = GamerFarm.Core.SpareLedger.Load("gemsfix-acct");
			DateTime morning = new(2026, 10, 19, 9, 0, 0, DateTimeKind.Local);
			bool d1 = ledger.OverLimitDue(morning), d2 = ledger.OverLimitDue(morning.AddHours(1));
			ledger.Save();
			GamerFarm.Core.SpareLedger.ForgetLoaded();   // a restart
			var back = GamerFarm.Core.SpareLedger.Load("gemsfix-acct");
			bool d3 = back.OverLimitDue(morning.AddHours(5)), d4 = back.OverLimitDue(morning.AddDays(1));
			Check("gems fix: said once a day, not every hour - and not again after a restart the same day", d1 && !d2 && !d3 && d4, $"{d1} {d2} {d3} {d4}");
			string spareRun = Src("src/GamerFarm/Core/SpareRun.cs");
			Check("gems fix: the line goes to the log at Info once a day; the hourly reasons stay in the debug line",
				spareRun.Contains("if ((OverLimitSaid(look.Plan, look.Rules.MaxPriceCents, look.Currency) is { } over) && look.Ledger.OverLimitDue(DateTime.Now)) {", StringComparison.Ordinal)
				&& spareRun.Contains("Log.Info(over, bot.Name);", StringComparison.Ordinal)
				&& spareRun.Contains("Log.Debug($\"spare items left alone: {Columns.ClipChars(left, LeftAloneMax, \"...\")}\", bot.Name);", StringComparison.Ordinal));

			// ── said plainly where users see it ──
			const string madeForMoney = "Cards from packs it makes to sell are sold whatever";
			Check("gems fix: the price limit and 'Use gems for the most levels' say it plainly - cards made to sell are sold whatever the limit, keep-list games never touched",
				GamerFarm.Config.Settings.FindBot("SpareMaxPrice")!.Tooltip.Contains("and cards from packs it makes to sell. Games on your keep list are never touched, whatever they're worth.", StringComparison.Ordinal)
				&& GamerFarm.Config.Settings.FindBot("GemsForLevels")!.Tooltip.Contains(madeForMoney + " the spare-items price limit says - they were made for money. Games on your keep list are never touched.", StringComparison.Ordinal));
			Check("gems fix: 'booster plan' says it in a few words when it would make a pack to sell",
				(GamerFarm.Modules.Boosters.MadeToSellSaid.ToEnglish() == "made to sell: its cards are sold whatever your price limit says; games on your keep list are never touched")
				&& boostersGems.Contains("choice.Pick is { Way: GemsChoice.Way.PackSell or GemsChoice.Way.PackOpen } ? $\" ({MadeToSellSaid.ToEnglish()})\" : \"\";", StringComparison.Ordinal));

			// ── human mode: in its own day, standing back while you play, one thing at a time, spaced like spare items ──
			string boostersAuto = Src("src/GamerFarm/Modules/Boosters.Auto.cs");
			Check("gems fix: human mode - gems and packs wait between steps as spare items do (\"Wait between items, human mode\", 3 to 20 minutes by default)",
				(GamerFarm.Modules.Boosters.HumanGap(new GamerFarm.Config.BotConfig()) == (3, 20))
				&& (GamerFarm.Modules.Boosters.HumanGap(new GamerFarm.Config.BotConfig { SpareHumanGapMinMinutes = 10, SpareHumanGapMaxMinutes = 4 }) == (10, 10)));
			Check("gems fix: human mode - every step goes through the account's own-day gate (shut while you play) and is spaced after: a pack made or opened, a sack packed, each listing",
				boostersAuto.Contains("internal HumanGate DayGate => _dayGate ??= HumanGate.OwnDay(Bot);", StringComparison.Ordinal)
				&& boostersAuto.Contains("if (!_dayGate.Open) {", StringComparison.Ordinal)
				&& !boostersAuto.Contains("Space(5, 30)", StringComparison.Ordinal) && !boostersGems.Contains("Space(5, 30)", StringComparison.Ordinal)
				&& (System.Text.RegularExpressions.Regex.Matches(boostersAuto, @"SpaceOut\(\);").Count == 2) && (System.Text.RegularExpressions.Regex.Matches(boostersGems, @"SpaceOut\(\);").Count == 5)
				&& boostersGems.Contains("(int lo, int hi) = HumanGap(Bot.Cfg);\n\t\t_dayGate!.Space(lo, hi);", StringComparison.Ordinal));
			Check("gems fix: human mode - never several at once: one card listed a look, one pack opened a look, and each listing asks the gate first",
				boostersGems.Contains("rows = [.. rows.Take(Bot.Cfg.LegitMode ? 1 : left)];", StringComparison.Ordinal)
				&& boostersGems.Contains("Seller.SellAsync(Bot, offers, ct, mayAct: () => DayGate.Open", StringComparison.Ordinal)
				&& boostersAuto.Contains("if (Bot.Cfg.LegitMode) {\n\t\t\t\tbreak;\n\t\t\t}", StringComparison.Ordinal));
		} finally {
			GamerFarm.Core.SparePrices.Get = realGet;
			GamerFarm.Core.SparePrices.Reset();
			GamerFarm.Core.SteamGems.ForgetLoaded();
			GamerFarm.Core.SpareLedger.ForgetLoaded();
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}

/// <summary>The gems maths' pretend market with what each game's pack promises (US cents) - everything else the plain fake's.</summary>
sealed class PromiseGemsMarket : GamerFarm.Modules.GemsChoice.IMarket {
	public FakeGemsMarket Inner { get; } = new();
	public Dictionary<uint, int> Promises { get; } = [];

	public GamerFarm.Core.MarketQuote? Known(string hash, int currency) => Inner.Known(hash, currency);
	public Task<GamerFarm.Core.MarketQuote?> QuoteAsync(string hash, int currency, CancellationToken ct) => Inner.QuoteAsync(hash, currency, ct);
	public GamerFarm.Modules.CardSet? KnownSet(uint app) => Inner.KnownSet(app);
	public Task<(GamerFarm.Modules.CardSet? Set, bool Asked)> SetAsync(uint app, CancellationToken ct) => Inner.SetAsync(app, ct);
	public double? Rate(int currency) => Inner.Rate(currency);
	public int? Promise(uint app) => Promises.TryGetValue(app, out int p) ? p : null;
}

/// <summary>A pretend Steam for gem values: notes each game asked about, and answers as the real one is noted (one game it won't say).</summary>
sealed class GemValueSteam : GamerFarm.Core.ISpareSteam {
	public List<uint> Asked { get; } = [];
	public uint NoAnswerGame { get; init; }

	public Task<int?> GemValueAsync(GamerFarm.Core.SpareItem item, CancellationToken ct) {
		Asked.Add(item.Game);

		if (item.Game == NoAnswerGame) {
			GamerFarm.Core.SteamGems.NoAnswer(item, DateTime.UtcNow);

			return Task.FromResult<int?>(null);
		}

		GamerFarm.Core.SteamGems.Remember(item, 40);

		return Task.FromResult<int?>(40);
	}

	public Task<(bool Ok, int Gems, string? Why)> GrindAsync(GamerFarm.Core.SpareItem item, int expected, CancellationToken ct) => Task.FromResult((false, 0, (string?) "no"));
	public Task<(int Listed, string Said)> SellAsync(IReadOnlyList<GamerFarm.Core.SpareDecision> items, CancellationToken ct) => Task.FromResult((0, ""));
	public Task<(bool Ok, string? Why)> PackSacksAsync(GamerFarm.Core.SpareItem gems, int sacks, CancellationToken ct) => Task.FromResult((false, (string?) "no"));
	public Task<(bool Ok, List<string> Cards, string? Why)> UnpackAsync(GamerFarm.Core.SpareItem pack, CancellationToken ct) => Task.FromResult((false, new List<string>(), (string?) "no"));
	public Task<string> SendAsync(IReadOnlyList<GamerFarm.Core.SpareItem> items, string toAccount, CancellationToken ct) => Task.FromResult("");
	public HashSet<ulong> Claim(IEnumerable<ulong> ids) => [.. ids];
	public void Release(IEnumerable<ulong> ids) { }
	public Task<bool> PauseAsync(CancellationToken ct) => Task.FromResult(true);
}

/// <summary>
/// 1.8.2 quick sets: the set finder reading the cheapest lists' games whole and fast, buying's plan taking the cheapest
/// level first across started badges and whole sets, looks coming sooner while money is left, the most to pay for a level,
/// stopping at a Steam level, prices kept, one level price. Fakes only - nothing reaches Steam.
/// </summary>
static class QuickSetsChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-quicksets-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		GamerFarm.Core.WalletRate.Reset();
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		string State(string name) => Path.Combine(root, "config", "state", name + "-" + Guid.NewGuid().ToString("N") + ".json");
		List<GamerFarm.Core.Bot> bots = [];

		try {
			DateTime t0 = new(2026, 10, 19, 0, 30, 0, DateTimeKind.Utc);
			int Fills(FakeSetMarket m) => m.Asked.Count(static a => a.Contains("category_Game=app_", StringComparison.Ordinal));

			// ── the cheapest lists' games read whole, fast: one request a set ──
			var seeded = new FakeSetMarket();
			List<uint> list = [];
			for (int i = 0; i < 400; i++) {
				uint app = (uint) (10_000 + i);
				seeded.AddSet(app, $"S{i}", 5, 3 + (i / 40), 10, walk: false);   // the walk never sees them: only the list names them
				list.Add(app);
			}
			var quick = new GamerFarm.Core.SetFinder(State("quick"), seeded.Get);
			quick.Seed(list, t0);
			var first = await quick.BatchAsync(t0, CancellationToken.None);
			List<uint> read = [.. seeded.Asked.Where(static a => a.Contains("category_Game=app_", StringComparison.Ordinal))
				.Select(static a => uint.Parse(System.Text.RegularExpressions.Regex.Match(a, @"category_Game=app_(\d+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))];
			Check("quick sets: a batch reads the list's cheapest games whole, in the list's order - one request a set, up to the batch's requests",
				(first.Sets == GamerFarm.Core.SetFinder.RequestsABatch - GamerFarm.Core.SetFinder.PagesABatch) && read.SequenceEqual(list.Take(first.Sets))
				&& (first.Requests <= GamerFarm.Core.SetFinder.RequestsABatch) && first.More && (quick.Known(t0).Count == first.Sets),
				$"{first}; read {string.Join(",", read.Take(5))}");

			// Batch after batch at the quick pace: the 100 cheapest in about two hours, the 300 cheapest in about six.
			DateTime at = t0;
			int batches = 1, maxRequests = first.Requests, in4 = first.Requests;
			TimeSpan gaps = TimeSpan.Zero;
			int knownAt2h = 0;
			while (at < t0.AddHours(6)) {
				TimeSpan gap = GamerFarm.Core.SetFinder.CatchUpGap();
				gaps += gap;
				at += gap;
				var b = await quick.BatchAsync(at, CancellationToken.None);
				batches++;
				maxRequests = Math.Max(maxRequests, b.Requests);
				if (batches <= 4) {
					in4 += b.Requests;
				}
				if ((knownAt2h == 0) && (at >= t0.AddHours(2))) {
					knownAt2h = quick.Known(at).Count;
				}
			}
			int knownAt6h = quick.Known(at).Count;
			Check("quick sets: the 100 cheapest checked within about two hours, the 300 cheapest within about six",
				(knownAt2h >= 100) && (knownAt6h >= 300), $"{knownAt2h} after 2h, {knownAt6h} after 6h ({batches} batches)");
			Check("quick sets: never more than the batch's requests, batches 12 to 18 minutes apart - about 160 requests an hour, 200 at most",
				(maxRequests <= GamerFarm.Core.SetFinder.RequestsABatch) && (GamerFarm.Core.SetFinder.RequestsABatch == 40) && (in4 <= 160)
				&& Enumerable.Range(0, 50).Select(static _ => GamerFarm.Core.SetFinder.CatchUpGap()).All(static g => (g >= TimeSpan.FromMinutes(12)) && (g <= TimeSpan.FromMinutes(18))),
				$"most {maxRequests} a batch, {in4} in the first 4 batches");
			var covered = quick.Covered(at);
			string said = GamerFarm.Commands.FinderSaid(covered);
			Check("sets: how many of the cheapest sets were checked on the market lately",
				(covered.Candidates == 400) && (covered.Checked == knownAt6h) && said.Contains($"{knownAt6h:N0} of the 400 cheapest sets checked on the market in the last 24 hours", StringComparison.Ordinal),
				said);

			// The 300 cheapest fresh: small batches now, and only the dearer ones are left to read.
			var rest = new GamerFarm.Core.SetFinder(State("rest"), seeded.Get);
			rest.Seed(list.Take(310).ToList(), t0);
			DateTime r = t0;
			for (int i = 0; i < 40 && rest.CatchingUp(r); i++) {
				r += TimeSpan.FromMinutes(15);
				await rest.BatchAsync(r, CancellationToken.None);
			}
			seeded.Asked.Clear();
			var idle = await rest.BatchAsync(r.AddMinutes(20), CancellationToken.None);
			Check("quick sets: once the cheapest are fresh - small batches at the slow pace",
				!rest.CatchingUp(r) && (idle.Requests <= GamerFarm.Core.SetFinder.RequestsABatchIdle) && !idle.More, $"{idle}");

			// Kept fresh cheapest-first: a day later, the cheapest by the market's own price is read again first.
			var freshMarket = new FakeSetMarket();
			List<uint> twenty = [.. Enumerable.Range(0, 20).Select(static i => (uint) (20_000 + i))];
			foreach (uint app in twenty) {
				freshMarket.AddSet(app, $"F{app}", 5, 3 + (int) (app - 20_000), 10, walk: false);
			}
			var fresh = new GamerFarm.Core.SetFinder(State("fresh"), freshMarket.Get);
			List<uint> backwards = [.. twenty.AsEnumerable().Reverse()];   // the list says dearest first - the market says otherwise
			fresh.Seed(backwards, t0);
			await fresh.BatchAsync(t0, CancellationToken.None);
			await fresh.BatchAsync(t0.AddMinutes(15), CancellationToken.None);
			var again = fresh.ToFill(t0.AddHours(21));
			Check("quick sets: kept fresh cheapest first - by what the market said each costs, not the list's order",
				(again.Count == 20) && again.SequenceEqual(twenty), string.Join(",", again.Take(6)));

			// The day's cap: no more than so many sets a day, then nothing until tomorrow.
			var capped = new FakeSetMarket();
			List<uint> many = [];
			for (int i = 0; i < 2600; i++) {
				uint app = (uint) (40_000 + i);
				capped.AddSet(app, $"C{i}", 5, 3, 10, walk: false);
				many.Add(app);
			}
			var daily = new GamerFarm.Core.SetFinder(State("daily"), capped.Get);
			daily.Seed(many, t0);
			for (int i = 0; i < 150; i++) {
				await daily.BatchAsync(t0.AddMinutes(i * 7), CancellationToken.None);
			}
			int filledToday = Fills(capped);
			capped.Asked.Clear();
			var none = await daily.BatchAsync(t0.AddMinutes(151 * 7), CancellationToken.None);
			Check("quick sets: at most the day's sets a day (2,400 since 1.8.5 - about 3,100 requests, inside the background's half of the market's day), then nothing until tomorrow",
				(filledToday == GamerFarm.Core.SetFinder.FillsADay) && (GamerFarm.Core.SetFinder.FillsADay == 2400) && (Fills(capped) == 0) && !none.More,
				$"{filledToday} read, then {Fills(capped)}");

			// The public list's place is kept after a set is read, and a new list replaces it.
			var kept = new GamerFarm.Core.SetFinder(State("kept"), seeded.Get);
			kept.Seed(list.Take(30).ToList(), t0);
			await kept.BatchAsync(t0, CancellationToken.None);
			kept.Seed(list.Skip(100).Take(30).ToList(), t0.AddDays(1));
			var newList = kept.Covered(t0.AddDays(1));
			Check("quick sets: a new day's list replaces the last - its games are the ones counted", newList.Candidates == 30, $"{newList}");

			// ── buying: the cheapest level first, whole sets and started badges alike ──
			var mk = new FakeSetMarket();
			mk.AddSet(570, "Dota 2", 8, 4, 50, walk: false);              // 0.32 - one card held
			mk.AddSet(552990, "World of Warships", 10, 3, 50, walk: false); // 0.30 - two cards held
			mk.AddSet(1181000, "UBERMOSH", 5, 6, 50, walk: false);          // 0.30
			mk.AddSet(2000, "Legend", 5, 8, 50, walk: false);               // 0.40
			mk.AddSet(2001, "Destiny", 5, 9, 50, walk: false);              // 0.45
			mk.AddSet(2002, "Selection", 8, 6, 50, walk: false);            // 0.48
			mk.AddSet(2003, "Maxed", 5, 2, 50, walk: false);                // 0.10, its badge at level 5
			mk.AddSet(2004, "Packed", 5, 2, 50, walk: false);               // 0.10, a pack waiting to open
			mk.AddSet(2005, "Thin", 5, 2, 1, walk: false);                  // 0.10, one card listed once
			var finder = new GamerFarm.Core.SetFinder(State("buy"), mk.Get);
			finder.Seed([570, 552990, 1181000, 2000, 2001, 2002, 2003, 2004, 2005], DateTime.UtcNow);
			await finder.BatchAsync(DateTime.UtcNow, CancellationToken.None);
			var m = new FakeCardMarket();
			foreach ((string hash, string _, int price, int listings, bool _) in mk.Cards) {
				m.Books[hash] = FakeCardMarket.B(price + 2, listings);   // the wallet's money (CAD): a little dearer than US cents
			}
			m.Held[570] = new() { ["570-Card 3"] = 1 };
			m.Held[552990] = new() { ["552990-Card 1"] = 1, ["552990-Card 2"] = 1 };
			// 20 badges started further, whose sets are dear - the old plan read these 12 first and never got to Dota 2.
			for (int i = 0; i < 20; i++) {
				uint app = (uint) (3000 + i);
				m.Sets[app] = new GamerFarm.Modules.CardSet(app, $"Dear {i}", [.. Enumerable.Range(1, 6).Select(c => $"{app}-Card {c}")], Enumerable.Range(1, 6).ToDictionary(c => $"{app}-Card {c}", static _ => 60));
				m.Held[app] = Enumerable.Range(1, 4).ToDictionary(c => $"{app}-Card {c}", static _ => 1);
				m.Books[$"{app}-Card 5"] = FakeCardMarket.B(80);
				m.Books[$"{app}-Card 6"] = FakeCardMarket.B(80);
			}
			m.Levels[2003] = 5;
			var ledger = new GamerFarm.Modules.BuyLedger(State("buy-ledger"));
			var cfg = new GamerFarm.Config.BotConfig { CraftBadges = true, BuyDailyLimit = 5f, BuyWeeklyLimit = 15f };
			var plan = await GamerFarm.Modules.BuyPlan.MakeAsync(cfg, m, GamerFarm.Modules.SwapCost.None, ledger, null, DateTime.UtcNow, CancellationToken.None,
				boosting: [2004], finder: finder);
			string steps = string.Join(" | ", plan.Steps.Select(static s => $"{s.Game}{(s.FullSet ? " F" : "")}={s.Cost}"));
			Check("buying: a game it holds one card of (Dota 2) and one it holds two of (World of Warships) are priced as their missing cards and bought among the cheapest - never left out of the sets",
				plan.Steps.Any(static s => (s.App == 570) && !s.FullSet && (s.Cards.Count == 7)) && plan.Steps.Any(static s => (s.App == 552990) && !s.FullSet && (s.Cards.Count == 8))
				&& (plan.Steps.Count >= 5) && plan.Steps.Select(static s => s.Cost).SequenceEqual(plan.Steps.Select(static s => s.Cost).Order()),
				steps + " ; " + string.Join("; ", plan.Skipped));
			Check("buying: by default whole sets too (\"Buy the cheapest full sets\" is on once buying is)",
				new GamerFarm.Config.BotConfig().BuyFullSets && plan.Steps.Any(static s => s.FullSet && (s.App == 1181000)), steps);
			Check("buying: every cheaper set passed over says why, for the debug log - level 5, the packs, a card listed once",
				plan.Skipped.Any(static s => s.StartsWith("Maxed: its badge is at level 5", StringComparison.Ordinal))
				&& plan.Skipped.Any(static s => s.StartsWith("Packed: booster packs are working on it", StringComparison.Ordinal))
				&& plan.Skipped.Any(static s => s.StartsWith("Thin: a card of it has fewer than 2", StringComparison.Ordinal))
				&& plan.Steps.All(static s => s.App is not (2003 or 2004 or 2005)),
				string.Join("; ", plan.Skipped));
			Check("buying: the dear started badges come after every cheaper level, a few searched a look - dearer than twice the cheapest level, they wait",
				plan.Steps.All(static s => s.App is not (>= 3000 and < 3020)) && (plan.Ranked.TakeWhile(static s => s.App is not (>= 3000 and < 3020)).Count() == 6)
				&& plan.Skipped.Any(static s => s.StartsWith("Dear ", StringComparison.Ordinal) && s.Contains("more than the most to pay for one", StringComparison.Ordinal))
				&& plan.Skipped.Any(static s => s.Contains("started badge(s) whose sets the set finder doesn't know yet", StringComparison.Ordinal)),
				string.Join(" | ", plan.Ranked.Select(static s => $"{s.App}={s.Cost}")) + " ; " + string.Join(" ; ", plan.Skipped) + " ; steps " + string.Join(",", plan.Steps.Select(static s => s.App)));

			// The look writes the reasons at debug - one line, never at Info.
			var bot = new GamerFarm.Core.Bot("qs-" + Guid.NewGuid().ToString("N")[..6], cfg);
			bots.Add(bot);
			List<GamerFarm.Log.Entry> heard = [];
			void Heard(GamerFarm.Log.Entry e) {
				if ((e.Source == bot.Name) && e.Said.ToEnglish().Contains("passed over", StringComparison.Ordinal)) {
					lock (heard) {
						heard.Add(e);
					}
				}
			}
			GamerFarm.Log.Written += Heard;
			GamerFarm.Modules.CardBuyer.Result look;
			try {
				var buyerMarket = new FakeCardMarket();
				foreach (var kv in m.Books) { buyerMarket.Books[kv.Key] = kv.Value; }
				foreach (var kv in m.Held) { buyerMarket.Held[kv.Key] = kv.Value; }
				foreach (var kv in m.Sets) { buyerMarket.Sets[kv.Key] = kv.Value; }
				buyerMarket.Levels[2003] = 5;
				var sharedFinder = new GamerFarm.Core.SetFinder(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "setfinder.json"), mk.Get);
				sharedFinder.Seed([570, 552990, 1181000, 2000, 2001, 2002, 2003, 2004, 2005], DateTime.UtcNow);
				await sharedFinder.BatchAsync(DateTime.UtcNow, CancellationToken.None);
				GamerFarm.Core.CacheJournal.WriteAll();   // 2.1.1: on disk for the app's own copy, read from the file
				look = await new GamerFarm.Modules.CardBuyer(bot, buyerMarket, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Preview, CancellationToken.None);
			} finally {
				GamerFarm.Log.Written -= Heard;
			}
			Check("buying: why the cheaper ones were passed over goes to the debug log, in one line a look",
				(heard.Count == 1) && (string.Equals(heard[0].Level, "DEBUG", StringComparison.OrdinalIgnoreCase)) && heard[0].Said.ToEnglish().Contains("Maxed: its badge is at level 5", StringComparison.Ordinal),
				string.Join(" / ", heard.Select(static h => $"{h.Level} {h.Said.ToEnglish()}")));

			// ── the prices one look reads: in order, as many as the money can use, never a cheaper level skipped for a dearer one ──
			var wide = new FakeSetMarket();
			for (int i = 0; i < 30; i++) {
				wide.AddSet((uint) (5000 + i), $"W{i}", 5, 3 + i, 50, walk: false);
			}
			var wideFinder = new GamerFarm.Core.SetFinder(State("wide"), wide.Get);
			wideFinder.Seed([.. Enumerable.Range(0, 30).Select(static i => (uint) (5000 + i))], DateTime.UtcNow);
			await wideFinder.BatchAsync(DateTime.UtcNow, CancellationToken.None);
			await wideFinder.BatchAsync(DateTime.UtcNow.AddMinutes(1), CancellationToken.None);
			var wm = new FakeCardMarket { Wallet = new GamerFarm.Modules.CardMarket.Wallet(100_000, 20, false, 0) };
			foreach ((string hash, string _, int price, int listings, bool _) in wide.Cards) {
				wm.Books[hash] = FakeCardMarket.B(price, listings);
			}
			var rich = await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyDailyLimit = 500f, BuyWeeklyLimit = 500f, BuyMaxLevelPrice = 100f },
				wm, GamerFarm.Modules.SwapCost.None, ledger, null, DateTime.UtcNow, CancellationToken.None, finder: wideFinder);
			List<uint> pricedApps = [.. rich.Ranked.Select(static s => s.App).Order()];
			Check("buying: a look reads as many prices as the money can use - up to 60, not 30 - cheapest first, never a dearer set before a cheaper one",
				(wm.Reads == GamerFarm.Modules.BuyPlan.MaxBookReads) && (GamerFarm.Modules.BuyPlan.MaxBookReads == 60) && (rich.Ranked.Count == 12)
				&& pricedApps.SequenceEqual(Enumerable.Range(0, 12).Select(static i => (uint) (5000 + i))) && rich.Capped
				&& rich.Notes.Any(static n => n.Contains("dearer levels wait for the next one", StringComparison.Ordinal)),
				$"{wm.Reads} reads; {string.Join(",", pricedApps)}");
			var poorM = new FakeCardMarket();
			foreach (var kv in wm.Books) { poorM.Books[kv.Key] = kv.Value; }
			var small = await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyDailyLimit = 0.20f },
				poorM, GamerFarm.Modules.SwapCost.None, ledger, null, DateTime.UtcNow, CancellationToken.None, finder: wideFinder);
			Check("buying: little money left - it stops pricing once the money is used and enough levels are known (5), not the whole look's prices",
				(poorM.Reads == 25) && (small.Ranked.Count == GamerFarm.Modules.BuyPlan.MinPriced) && !small.Capped, $"{poorM.Reads} reads, {small.Ranked.Count} priced");

			// Prices kept: the next look within two hours reads none again; older, it reads them.
			var memory = new GamerFarm.Modules.BuyPlan.Prices();
			var km = new FakeCardMarket();
			foreach (var kv in wm.Books) { km.Books[kv.Key] = kv.Value; }
			await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyDailyLimit = 0.20f }, km, GamerFarm.Modules.SwapCost.None, ledger, null,
				DateTime.UtcNow, CancellationToken.None, finder: wideFinder, prices: memory);
			int firstReads = km.Reads;
			var reused = await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyDailyLimit = 0.20f }, km, GamerFarm.Modules.SwapCost.None, ledger, null,
				DateTime.UtcNow, CancellationToken.None, finder: wideFinder, prices: memory);
			Check("buying: a set's prices read by a plan under 2 hours ago are used again - the check right before buying still reads each card",
				(firstReads > 0) && (km.Reads == firstReads) && (reused.Ranked.Count == GamerFarm.Modules.BuyPlan.MinPriced) && (GamerFarm.Modules.BuyPlan.PriceKept == TimeSpan.FromHours(2))
				&& (memory.Recent("5000-Card 1", 20, DateTime.UtcNow.AddHours(3)) == null),
				$"{firstReads} then {km.Reads - firstReads}");

			// ── the most to pay for one level ──
			var capPlan = await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyDailyLimit = 5f, BuyMaxLevelPrice = 0.25f },
				new FakeCardMarket { Wallet = new GamerFarm.Modules.CardMarket.Wallet(1000, 20, false, 0) }.With(wm.Books), GamerFarm.Modules.SwapCost.None, ledger, null, DateTime.UtcNow, CancellationToken.None, finder: wideFinder);
			Check("most to pay for a level: a fixed amount - dearer levels wait, and it says why",
				(capPlan.Steps.Count > 0) && capPlan.Steps.All(static s => s.Cost <= 25) && (capPlan.MaxLevelPrice == 25) && !capPlan.MaxLevelAuto
				&& capPlan.Skipped.Any(static s => s.Contains("more than the most to pay for one (0.25 CAD)", StringComparison.Ordinal))
				&& capPlan.Notes.Any(static n => n.Contains("Most to pay for one badge level", StringComparison.Ordinal)),
				string.Join(" | ", capPlan.Steps.Select(static s => s.Cost)) + " ; " + string.Join("; ", capPlan.Skipped));
			var autoPlan = await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyDailyLimit = 50f, BuyWeeklyLimit = 50f },
				new FakeCardMarket { Wallet = new GamerFarm.Modules.CardMarket.Wallet(100_000, 20, false, 0) }.With(wm.Books), GamerFarm.Modules.SwapCost.None,
				new GamerFarm.Modules.BuyLedger(State("buy-auto")), null, DateTime.UtcNow, CancellationToken.None, finder: wideFinder);
			Check("most to pay for a level: automatic is tight - half over the cheapest level priced while the finder's sets aren't in the wallet's money (0.15 -> 0.22) - nothing dearer is bought",
				autoPlan.MaxLevelAuto && (autoPlan.LevelPrice == 15) && (autoPlan.UsualLevelPrice == 15) && (autoPlan.MaxLevelPrice == 22) && autoPlan.Steps.All(static s => s.Cost <= 22)
				&& (autoPlan.Steps.Count >= 1) && (new GamerFarm.Config.BotConfig().BuyMaxLevelPrice == 0),
				string.Join(" | ", autoPlan.Steps.Select(static s => s.Cost)));
			Check("level price: one number - the cheapest level priced, said plainly",
				(autoPlan.LevelPriceSaid == "0.15 CAD a level (100 XP)") && GamerFarm.Commands.BuySaid(bot, GamerFarm.Modules.CardBuyer.Mode.Preview, new GamerFarm.Modules.CardBuyer.Result { Plan = autoPlan })
					.Any(static l => l.EndsWith(": level price: 0.15 CAD a level (100 XP)", StringComparison.Ordinal))
				&& (GamerFarm.Core.SwitchPreview.Buy(autoPlan, cfg, true, "").LevelPrice == "0.15 CAD")
				&& GamerFarm.Modules.CardBuyer.LevelPriceOf(bot.Name).EndsWith("a level (100 XP)", StringComparison.Ordinal),
				autoPlan.LevelPriceSaid + " / " + GamerFarm.Modules.CardBuyer.LevelPriceOf(bot.Name));

			// ── stop at a Steam level ──
			Check("stop at level: the XP a Steam level takes - 1,000 for level 10, 55,000 for level 100",
				(GamerFarm.Modules.BuyPlan.XpFor(10) == 1000) && (GamerFarm.Modules.BuyPlan.XpFor(11) == 1200) && (GamerFarm.Modules.BuyPlan.XpFor(100) == 55_000));
			var there = new FakeCardMarket { SteamLevel = (20, 3000) }.With(wm.Books);
			var atLevel = await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyDailyLimit = 5f, BuyStopAtLevel = 20 },
				there, GamerFarm.Modules.SwapCost.None, ledger, null, DateTime.UtcNow, CancellationToken.None, finder: wideFinder);
			var nearly = new FakeCardMarket { SteamLevel = (19, 2850) }.With(wm.Books);   // level 20 is 3,000 XP: two badge levels to go
			var near = await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyDailyLimit = 5f, BuyStopAtLevel = 20 },
				nearly, GamerFarm.Modules.SwapCost.None, ledger, null, DateTime.UtcNow, CancellationToken.None, finder: wideFinder);
			Check("stop at level: at it, nothing is bought (said why); on the way, only the levels still needed",
				atLevel.LevelReached && (atLevel.Steps.Count == 0) && (there.Reads == 0) && atLevel.Notes.Any(static n => n.Contains("buying stops at level 20", StringComparison.Ordinal))
				&& (near.Steps.Count == 2) && (near.Levels.Count == 2) && (new GamerFarm.Config.BotConfig().BuyStopAtLevel == 0),
				$"{near.Steps.Count} steps; " + string.Join("; ", near.Notes));

			// ── what more money buys: the levels priced and the finder's cheapest past them ──
			foreach ((string h, int usdCents, int cad) in new[] { ("a", 100, 140), ("b", 200, 280), ("c", 50, 70) }) {
				GamerFarm.Core.WalletRate.Observe(20, h, usdCents, cad, DateTime.UtcNow);
			}
			var walletRich = new FakeCardMarket().With(wm.Books);   // 10.00 in the wallet: more than the levels priced cost
			var levelsPlan = await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyDailyLimit = 2f, BuyMaxLevelPrice = 100f },
				walletRich, GamerFarm.Modules.SwapCost.None, ledger, null, DateTime.UtcNow, CancellationToken.None, finder: wideFinder);
			GamerFarm.Modules.GemsChoice.NoteCosts("qs-levels", levelsPlan, DateTime.UtcNow);
			var costs = GamerFarm.Modules.GemsChoice.CostsOf("qs-levels", 20, DateTime.UtcNow);
			Check("what money buys: past the few levels priced, the set finder's cheapest known - so a full wallet still leaves money a value",
				(levelsPlan.Ranked.Count == 7) && (levelsPlan.Levels.Count == 26) && (costs is { Count: > 0 })
				&& levelsPlan.Levels.Select(static l => l.Cost).SequenceEqual(levelsPlan.Levels.Select(static l => l.Cost).Order()),
				$"{levelsPlan.Ranked.Count} priced, {levelsPlan.Levels.Count} levels, costs {(costs == null ? "null" : costs.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))}");
			GamerFarm.Core.WalletRate.Reset();

			// ── the next look sooner while money is left ──
			GamerFarm.Modules.BuyStep Step(uint app, long cost) => new(app, $"G{app}", true, 0, 5, [new GamerFarm.Modules.BuyCard($"{app}-a", cost)]);
			GamerFarm.Modules.BuyPlan Left(long room) {
				var p = new GamerFarm.Modules.BuyPlan { Room = room, Currency = 20 };
				p.Ranked.AddRange([Step(1, 30), Step(2, 40), Step(3, 50)]);
				return p;
			}
			GamerFarm.Modules.CardBuyer.Result Bought(GamerFarm.Modules.BuyPlan p) {
				var res = new GamerFarm.Modules.CardBuyer.Result { Plan = p };
				res.Bought.Add((p.Ranked[0], p.Ranked[0].Cards[0], 30));
				res.Finished.Add(p.Ranked[0]);
				return res;
			}
			TimeSpan?[] robot = [.. Enumerable.Range(0, 30).Select(_ => GamerFarm.Modules.CardBuyer.FollowUp(Bought(Left(500)), false))];
			TimeSpan?[] human = [.. Enumerable.Range(0, 30).Select(_ => GamerFarm.Modules.CardBuyer.FollowUp(Bought(Left(500)), true))];
			var waiting = Bought(Left(500));
			waiting.Waiting.Add((waiting.Plan!.Ranked[1], waiting.Plan.Ranked[1].Cards[0]));
			var refused = Bought(Left(500));
			refused.Problem = "Steam takes no more purchases until the ones waiting are confirmed in the Steam app";
			refused.Lasting = true;
			Check("looks: a robot that bought sets with money left for more cheap levels - the next look in 3 to 8 minutes, not 12 hours",
				robot.All(static g => g is { } t && (t >= TimeSpan.FromMinutes(3)) && (t <= TimeSpan.FromMinutes(8))),
				string.Join(",", robot.Select(static g => g?.TotalMinutes)));
			Check("looks: human mode - 3 sets a look by default, the next look in 30 to 90 minutes (and only in its day): about 16 looks, 25 to 40 sets in a 16-hour day",
				human.All(static g => g is { } t && (t >= TimeSpan.FromMinutes(30)) && (t <= TimeSpan.FromMinutes(90)))
				&& (GamerFarm.Modules.CardBuyer.SetsALook(new GamerFarm.Config.BotConfig { LegitMode = true }) == 3)
				&& (GamerFarm.Modules.CardBuyer.SetsALook(new GamerFarm.Config.BotConfig { LegitMode = true, BuyHumanSetsPerLook = 50 }) == 10)
				&& (GamerFarm.Modules.CardBuyer.SetsALook(new GamerFarm.Config.BotConfig { LegitMode = false }) == int.MaxValue)
				&& Enumerable.Range(0, 30).Select(static _ => GamerFarm.Modules.CardBuyer.FollowUpGap(true, 60, 120)).All(static g => (g >= TimeSpan.FromMinutes(60)) && (g <= TimeSpan.FromMinutes(120)))
				&& Src("src/GamerFarm/Modules/CardBuyer.cs").Contains("foreach (BuyStep step in plan.Steps.Take(SetsALook(Bot.Cfg))) {", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Modules/CardBuyer.cs").Contains("bool buying = On(Bot) && Gate.Open;", StringComparison.Ordinal),
				string.Join(",", human.Select(static g => g?.TotalMinutes)));
			Check("looks: the usual time when the money is used, nothing was bought, purchases wait on the phone, or Steam said no",
				(GamerFarm.Modules.CardBuyer.FollowUp(Bought(Left(30)), false) == null)
				&& (GamerFarm.Modules.CardBuyer.FollowUp(new GamerFarm.Modules.CardBuyer.Result { Plan = Left(500) }, false) == null)
				&& (GamerFarm.Modules.CardBuyer.FollowUp(waiting, false) == null) && (GamerFarm.Modules.CardBuyer.FollowUp(refused, false) == null));
			string buyerSrc = Src("src/GamerFarm/Modules/CardBuyer.cs");
			Check("looks: the account's own loop uses it, and a set confirmed on the phone brings the next look sooner too",
				buyerSrc.Contains("if (FollowUp(result, Bot.Cfg.LegitMode, Bot.Cfg.BuyHumanGapMinMinutes, Bot.Cfg.BuyHumanGapMaxMinutes) is { } soon) {\n\t\t\t\t\t\t\t\tTimer.LookAt(DateTime.UtcNow + soon);", StringComparison.Ordinal)
				&& buyerSrc.Contains("Timer.LookAt(DateTime.UtcNow + FollowUpGap());", StringComparison.Ordinal));

			// ── the settings ──
			var maxDef = GamerFarm.Config.Settings.FindBot("BuyMaxLevelPrice");
			var stopDef = GamerFarm.Config.Settings.FindBot("BuyStopAtLevel");
			var fullDef = GamerFarm.Config.Settings.FindBot("BuyFullSets");
			Check("settings: \"Most to pay for one badge level\" beside the day's and week's limits, automatic at 0, with an example; \"Stop buying at Steam level\" advanced",
				(maxDef is { Part: "Buying cards", Group: "Limits", Advanced: false, ShowWhen: "BuyCards=true", Zero: "automatic" }) && maxDef.Tooltip.Contains("For example", StringComparison.Ordinal)
				&& (stopDef is { Part: "Buying cards", Advanced: true, ShowWhen: "BuyCards=true", Zero: "never" }) && (fullDef is { Advanced: false, ShowWhen: "BuyCards=true" }),
				$"{maxDef} {stopDef}");
			var perLook = GamerFarm.Config.Settings.FindBot("BuyHumanSetsPerLook");
			var gapMin = GamerFarm.Config.Settings.FindBot("BuyHumanGapMinMinutes");
			Check("settings: \"Sets per look, human mode\" (3, 1 to 10) and \"Time between looks, human mode\" (30 to 90 minutes, one row) - human mode, while buying is on, with an example",
				(perLook is { Part: "Buying cards", Mode: "legit", ShowWhen: "BuyCards=true", Min: 1, Max: 10, Advanced: false }) && perLook.Tooltip.Contains("about 25 to 40 sets a day", StringComparison.Ordinal)
				&& (gapMin is { Mode: "legit", ShowWhen: "BuyCards=true", Range: "Time between looks, human mode" })
				&& GamerFarm.Config.Settings.RowPairs.Contains(("BuyHumanGapMinMinutes", "BuyHumanGapMaxMinutes"))
				&& new GamerFarm.Config.BotConfig() is { BuyHumanSetsPerLook: 3, BuyHumanGapMinMinutes: 30, BuyHumanGapMaxMinutes: 90 },
				$"{perLook} {gapMin}");
			Check("settings: all of them kept as the account copied to has them - they spend money",
				GamerFarm.Core.SettingsCopy.KeptAsTheyAre.Contains("BuyMaxLevelPrice") && GamerFarm.Core.SettingsCopy.KeptAsTheyAre.Contains("BuyStopAtLevel")
				&& GamerFarm.Core.SettingsCopy.KeptAsTheyAre.Contains("BuyHumanSetsPerLook") && GamerFarm.Core.SettingsCopy.KeptAsTheyAre.Contains("BuyHumanGapMinMinutes")
				&& GamerFarm.Core.SettingsCopy.KeptAsTheyAre.Contains("BuyHumanGapMaxMinutes")
				&& !GamerFarm.Core.SettingsCopy.CopiedAcross.Contains("BuyMaxLevelPrice"));
			var oldFile = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>("{\"BuyCards\":false,\"BuyFullSets\":false}")!;
			var olderFile = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>("{\"CraftBadges\":true}")!;
			Check("settings: full sets on by default - a settings file that says off keeps it off, and nothing is bought while buying is off",
				!oldFile.BuyFullSets && olderFile.BuyFullSets && !olderFile.BuyCards);

			// ── "No limit" on the day's and the week's money ──
			var dayDef = GamerFarm.Config.Settings.FindBot("BuyDailyLimit")!;
			var weekDef = GamerFarm.Config.Settings.FindBot("BuyWeeklyLimit")!;
			var unl = new GamerFarm.Config.BotConfig();
			string? e1 = GamerFarm.Config.Settings.Apply(unl, dayDef, "no limit");
			string? e2 = GamerFarm.Config.Settings.Apply(unl, weekDef, "-1");
			var bad = new GamerFarm.Config.BotConfig();
			string? e3 = GamerFarm.Config.Settings.Apply(bad, dayDef, "-5");
			Check("no limit: the day's and the week's money can be set to no limit (kept as -1, a tick box on the page) - 0 still spends nothing, new accounts stay limited",
				(e1 == null) && (e2 == null) && (unl.BuyDailyLimit == -1f) && (unl.BuyWeeklyLimit == -1f) && (GamerFarm.Config.Settings.Show(unl, dayDef) == "no limit")
				&& (e3 != null) && dayDef.NoLimit && weekDef.NoLimit && (dayDef.Zero == "spend nothing") && (new GamerFarm.Config.BotConfig().BuyDailyLimit == 1.50f)
				&& Src("src/GamerFarm/wwwroot/app.js").Contains("if (def.NoLimit) {", StringComparison.Ordinal),
				$"{e1} {e2} {e3} {unl.BuyDailyLimit}");
			var unlMarket = new FakeCardMarket().With(wm.Books);   // 10.00 in the wallet
			var unlPlan = await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyDailyLimit = -1f, BuyWeeklyLimit = -1f },
				unlMarket, GamerFarm.Modules.SwapCost.None, ledger, null, DateTime.UtcNow, CancellationToken.None, finder: wideFinder);
			var unlSaid = GamerFarm.Commands.BuySaid(bot, GamerFarm.Modules.CardBuyer.Mode.Preview, new GamerFarm.Modules.CardBuyer.Result { Plan = unlPlan });
			var unlNums = GamerFarm.Core.SwitchPreview.Buy(unlPlan, new GamerFarm.Config.BotConfig { BuyDailyLimit = -1f, BuyWeeklyLimit = -1f }, true, "");
			Check("no limit: it spends whatever the wallet holds, the cheapest levels first - the most to pay for one level still applies - and says \"no limit\"",
				(unlPlan.Room == 1000) && (unlPlan.Steps.Count > 0) && unlPlan.Steps.All(s => s.Cost <= unlPlan.MaxLevelPrice) && !unlPlan.Notes.Any(static n => n.Contains("limit (", StringComparison.Ordinal))
				&& unlSaid.Any(static l => l.Contains("of no limit spent today", StringComparison.Ordinal) && l.Contains("of no limit this week", StringComparison.Ordinal))
				&& unlNums.DayNoLimit && unlNums.WeekNoLimit && (unlNums.DayLimit == "no limit"),
				string.Join(" / ", unlSaid));

			// ── a game the packs are only saving gems for isn't left to them ──
			Check("packs: a game whose pack is still far off (saving gems) can be finished by buying; one with a pack waiting to open is left to it",
				Src("src/GamerFarm/Modules/BoosterPick.cs").Contains("(boosters?.AutoMemory ?? Memory.Load(bot.Name)).Snapshot(), 0);", StringComparison.Ordinal)
				&& GamerFarm.Modules.BoosterPick.Busy(GamerFarm.Modules.BoosterPick.Auto, [new GamerFarm.Modules.BoosterPick.OwnPack(100, "Started", 0, 0, DateTime.UtcNow)], 0).Contains(100u));
		} finally {
			foreach (GamerFarm.Core.Bot b in bots) {
				await b.DisposeAsync();
			}
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Core.WalletRate.Reset();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}

	/// <summary>A pretend market with these prices.</summary>
	private static FakeCardMarket With(this FakeCardMarket m, Dictionary<string, GamerFarm.Modules.CardMarket.Book> books) {
		foreach (var kv in books) {
			m.Books[kv.Key] = kv.Value;
		}
		return m;
	}
}

/// <summary>A pretend market for buying cards around <see cref="FakeCardMarket"/>: counts wallet reads, can answer a purchase its own way, and can do something (or throw) while a purchase waiting on the phone is sent again.</summary>
sealed class HookCardMarket(FakeCardMarket inner) : GamerFarm.Modules.ICardMarket {
	public FakeCardMarket Inner => inner;
	public int WalletReads { get; private set; }
	public Func<GamerFarm.Modules.BuyOrder, GamerFarm.Modules.BuyAnswer?>? BuyAnswer { get; set; }
	public Action? DuringResume { get; set; }
	public Exception? ResumeThrows { get; set; }

	public Task<GamerFarm.Modules.CardMarket.Wallet?> WalletAsync(CancellationToken ct) {
		WalletReads++;
		return inner.WalletAsync(ct);
	}

	public Task<IReadOnlyDictionary<uint, int>?> BadgeLevelsAsync(CancellationToken ct) => inner.BadgeLevelsAsync(ct);
	public Task<IReadOnlyDictionary<uint, Dictionary<string, int>>?> CardsAsync(CancellationToken ct) => inner.CardsAsync(ct);
	public Task<GamerFarm.Modules.CardSet?> SetAsync(uint app, CancellationToken ct) => inner.SetAsync(app, ct);
	public Task<IReadOnlyList<uint>?> CheapestGamesAsync(CancellationToken ct) => inner.CheapestGamesAsync(ct);
	public Task<GamerFarm.Modules.CardMarket.Book?> BookAsync(string hash, CancellationToken ct) => inner.BookAsync(hash, ct);

	public Task<GamerFarm.Modules.BuyAnswer> BuyAsync(GamerFarm.Modules.BuyOrder order, Action<string>? placed, CancellationToken ct) =>
		BuyAnswer?.Invoke(order) is { } own ? Task.FromResult(own) : inner.BuyAsync(order, placed, ct);

	public Task<GamerFarm.Modules.BuyAnswer> CheckOrderAsync(string orderId, long price, string hash, CancellationToken ct) => inner.CheckOrderAsync(orderId, price, hash, ct);

	public Task<GamerFarm.Modules.BuyAnswer> ResumeAsync(GamerFarm.Modules.BuyOrder order, string confirmation, Action<string>? placed, CancellationToken ct) {
		DuringResume?.Invoke();

		if (ResumeThrows != null) {
			inner.Resumed.Add((order.Hash, confirmation));
			throw ResumeThrows;
		}

		return inner.ResumeAsync(order, confirmation, placed, ct);
	}

	public Task<GamerFarm.Core.MarketQuote?> QuoteAsync(string hash, int currency, CancellationToken ct) => inner.QuoteAsync(hash, currency, ct);
}

/// <summary>A pretend Steam for spare items that refuses every listing, with Steam's reason - or says the market is held.</summary>
sealed class RefusingSpareSteam : GamerFarm.Core.ISpareSteam {
	public int SellCalls { get; private set; }
	public string? Refused { get; private set; }
	public GamerFarm.Core.Said? MarketHeld { get; init; }

	public Task<int?> GemValueAsync(GamerFarm.Core.SpareItem item, CancellationToken ct) => Task.FromResult<int?>(40);
	public Task<(bool Ok, int Gems, string? Why)> GrindAsync(GamerFarm.Core.SpareItem item, int expected, CancellationToken ct) => Task.FromResult((true, expected, (string?) null));

	public Task<(int Listed, string Said)> SellAsync(IReadOnlyList<GamerFarm.Core.SpareDecision> items, CancellationToken ct) {
		SellCalls++;
		Refused = "You have too many listings pending confirmation. Please confirm or cancel some before attempting to list more.";
		return Task.FromResult((0, $"rf: listed 0 of {items.Count} - Steam refused one: {Refused}"));
	}

	public Task<(bool Ok, string? Why)> PackSacksAsync(GamerFarm.Core.SpareItem gems, int sacks, CancellationToken ct) => Task.FromResult((true, (string?) null));
	public Task<(bool Ok, List<string> Cards, string? Why)> UnpackAsync(GamerFarm.Core.SpareItem pack, CancellationToken ct) => Task.FromResult((true, new List<string>(), (string?) null));
	public Task<string> SendAsync(IReadOnlyList<GamerFarm.Core.SpareItem> items, string toAccount, CancellationToken ct) => Task.FromResult("");
	public HashSet<ulong> Claim(IEnumerable<ulong> ids) => [.. ids];
	public void Release(IEnumerable<ulong> ids) { }
	public Task<bool> PauseAsync(CancellationToken ct) => Task.FromResult(true);
}

/// <summary>
/// 1.8.2 review fixes, "safe" half: the market hold, Steam's refusals, the gems and spare items retries, the market's own 429
/// wait and hourly cap, one confirmation read a batch, human mode's spacing, restarts mid-send, spend limits read safely and
/// swaps off gamer.mom for a held account. Fakes only - nothing reaches Steam or gamer.mom.
/// </summary>
static class SafeChecks182 {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");
		const BindingFlags Stat = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public;
		const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-safe182-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		GamerFarm.Core.MarketHold.ForgetLoaded();
		GamerFarm.Modules.BuyLedger.ForgetLoaded();
		GamerFarm.Core.CardExchange.Ledger.Reset();
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		List<GamerFarm.Core.Bot> bots = [];
		PropertyInfo fetchPage = typeof(GamerFarm.Core.MarketHold).GetProperty("FetchPage", Stat)!;

		GamerFarm.Core.Bot NewBot(GamerFarm.Config.BotConfig? cfg = null, ulong steamId = 76561198000000777UL) {
			var b = new GamerFarm.Core.Bot("sf-" + Guid.NewGuid().ToString("N")[..8], cfg ?? new GamerFarm.Config.BotConfig { CraftBadges = true });
			typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(b, steamId);
			typeof(GamerFarm.Core.Bot).GetProperty("WalletCurrency")!.SetValue(b, SteamKit2.ECurrencyCode.USD);
			bots.Add(b);
			return b;
		}

		List<string> SaidSince(long mark) => [.. Log.Since(mark).Select(static e => e.Level + " " + e.Said.ToEnglish())];
		long Mark() => Log.Recent(1).LastOrDefault()?.Seq ?? 0;

		try {
			// ── Steam's refusals, read ──
			Check("refusals: not allowed, too many pending, the wallet full, the market unavailable - each read from Steam's own words; anything else isn't lasting",
				(GamerFarm.Core.MarketHold.Classify("You are not allowed to use the Community Market.") == GamerFarm.Core.MarketHold.Refusal.NotAllowed)
				&& (GamerFarm.Core.MarketHold.Classify("Your account is currently unable to use the Community Market.") == GamerFarm.Core.MarketHold.Refusal.NotAllowed)
				&& (GamerFarm.Core.MarketHold.Classify("You cannot sell items on the Community Market while your account is restricted.") == GamerFarm.Core.MarketHold.Refusal.NotAllowed)
				&& (GamerFarm.Core.MarketHold.Classify("You have too many listings pending confirmation. Please confirm or cancel some before attempting to list more.") == GamerFarm.Core.MarketHold.Refusal.TooManyPending)
				&& (GamerFarm.Core.MarketHold.Classify("The sale of this item would cause your wallet to exceed its maximum balance.") == GamerFarm.Core.MarketHold.Refusal.WalletMax)
				&& (GamerFarm.Core.MarketHold.Classify("The Community Market is temporarily unavailable.") == GamerFarm.Core.MarketHold.Refusal.Unavailable)
				&& (GamerFarm.Core.MarketHold.Classify("You cannot sell any items until your previous action completes.") == GamerFarm.Core.MarketHold.Refusal.Other)
				&& (GamerFarm.Core.MarketHold.Classify("There was a problem listing your item. Refresh the page and try again.") == GamerFarm.Core.MarketHold.Refusal.Other)
				&& (GamerFarm.Core.MarketHold.Classify(null) == GamerFarm.Core.MarketHold.Refusal.None) && (GamerFarm.Core.MarketHold.Classify("") == GamerFarm.Core.MarketHold.Refusal.None)
				&& GamerFarm.Core.MarketHold.Lasting(GamerFarm.Core.MarketHold.Refusal.TooManyPending) && !GamerFarm.Core.MarketHold.Lasting(GamerFarm.Core.MarketHold.Refusal.Other));

			// ── the market hold: from the market page, told once, kept over a restart, checked again past its date ──
			var hBot = NewBot();
			long m0 = Mark();
			DateTime hNow = DateTime.UtcNow;
			GamerFarm.Core.MarketHold.FromMarketPage(hBot, new GamerFarm.Modules.AccountHealth.Market(false, "new device", hNow.AddDays(7)), hNow);
			string heldSaid = GamerFarm.Core.MarketHold.Blocked(hBot)?.ToEnglish() ?? "";
			GamerFarm.Core.MarketHold.FromMarketPage(hBot, new GamerFarm.Modules.AccountHealth.Market(false, "new device", hNow.AddDays(7)), hNow);
			GamerFarm.Core.MarketHold.ForgetLoaded();   // a restart
			GamerFarm.Core.MarketHold.FromMarketPage(hBot, new GamerFarm.Modules.AccountHealth.Market(false, "new device", hNow.AddDays(7)), hNow);
			List<string> told = [.. SaidSince(m0).Where(static l => l.Contains("Steam's market is blocked", StringComparison.Ordinal))];
			Check("hold: the market page says blocked - buying, selling and swaps wait, with the date and the reason in plain words",
				heldSaid.StartsWith("Steam's market is blocked until ", StringComparison.Ordinal) && heldSaid.Contains("(new device) - buying, selling and swaps wait until then", StringComparison.Ordinal)
				&& GamerFarm.Core.MarketHold.On(hBot.Name), heldSaid);
			Check("hold: told once - the same reading again, and again after a restart, says nothing more", (told.Count == 1) && told[0].StartsWith("WARN", StringComparison.Ordinal), string.Join(" | ", told));
			Check("hold: kept on disk (config/state/markethold-<account>.json)", File.Exists(Path.Combine(root, "config", "state", $"markethold-{hBot.Name}.json")));

			// Every market action asks it.
			string listedSaid = await GamerFarm.Core.Seller.SellAsync(hBot, [new GamerFarm.Core.Seller.Offer(1, "G", "C", 5, 6, 5, "440-C")], CancellationToken.None);
			var hBuyerMarket = new FakeCardMarket();
			hBuyerMarket.Sets[100] = new GamerFarm.Modules.CardSet(100, "Hundred", ["100-Card 1", "100-Card 2"], new Dictionary<string, int> { ["100-Card 1"] = 5, ["100-Card 2"] = 5 });
			hBuyerMarket.Held[100] = new() { ["100-Card 1"] = 1 };
			hBuyerMarket.Books["100-Card 1"] = FakeCardMarket.B(9);
			hBuyerMarket.Books["100-Card 2"] = FakeCardMarket.B(9);
			GamerFarm.Core.Switches.Set(hBot, GamerFarm.Core.Switches.Buy, true);
			var hBuyer = new GamerFarm.Modules.CardBuyer(hBot, hBuyerMarket, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock);
			var hResult = await hBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			var (relisted, _) = await GamerFarm.Core.Seller.RelistAsync(hBot, CancellationToken.None);
			int stepped = await GamerFarm.Core.Seller.StepDownAsync(hBot, 7, CancellationToken.None);
			var swapSent = await (Task<GamerFarm.Core.Looting.SwapSent>) typeof(GamerFarm.Core.Looting).GetMethod("SendCardSwapAsync", Stat)!.Invoke(null,
				[hBot, 76561198000000888UL, "Tok12345", new List<GamerFarm.Core.Looting.Item> { new(1, 10, 0, 1, "", "C", 753, 6, 440) }, new List<GamerFarm.Core.Looting.Item> { new(2, 20, 0, 1, "", "D", 753, 6, 440) }, "n", CancellationToken.None])!;
			Check("hold: nothing listed, nothing bought, no listing taken down or stepped down, no swap sent",
				listedSaid.Contains("nothing listed - Steam's market is blocked", StringComparison.Ordinal) && (hBuyerMarket.Bought.Count == 0)
				&& hResult.Problem.StartsWith("Steam's market is blocked", StringComparison.Ordinal) && (relisted == 0) && (stepped == 0)
				&& !swapSent.Ok && swapSent.Message.StartsWith("Steam's market is blocked", StringComparison.Ordinal),
				$"{listedSaid} / {hResult.Problem} / {swapSent.Message}");
			Check("hold: an account held is off gamer.mom's swap list (rm) until it's over", GamerFarm.Core.CardExchange.Barred(hBot)
				&& Src("src/GamerFarm/Core/CardExchange.Sync.cs").Contains("On(b.Cfg, b.Name) && !Barred(b))];", StringComparison.Ordinal));
			string buyerSrc = Src("src/GamerFarm/Modules/CardBuyer.cs");
			Check("hold: purchases the owner already confirmed on the phone still finish (only a new purchase asks the hold)",
				buyerSrc.Contains("if (!finishing && (MarketHold.Blocked(Bot) is { } market)) {", StringComparison.Ordinal)
				&& buyerSrc.Contains("bool unsure = await ResumePhoneAsync(ct, Stopped(finishing: true) == null, result).ConfigureAwait(false);", StringComparison.Ordinal));

			// Past its date: the market page read again (by itself, from the first ask after the date), open - over, said once.
			var dBot = NewBot();
			GamerFarm.Core.MarketHold.FromMarketPage(dBot, new GamerFarm.Modules.AccountHealth.Market(false, "password reset", DateTime.UtcNow.AddMilliseconds(400)), DateTime.UtcNow);
			int pageReads = 0;
			string page = "<html><script>var g_rgWalletInfo = {};</script><div id=\"myListings\"></div></html>";
			fetchPage.SetValue(null, (Func<GamerFarm.Core.Bot, CancellationToken, Task<string?>>) ((_, _) => { pageReads++; return Task.FromResult<string?>(page); }));
			bool heldBefore = GamerFarm.Core.MarketHold.Blocked(dBot) != null;
			int readsBefore = pageReads;
			await Task.Delay(600);
			long m1 = Mark();
			_ = GamerFarm.Core.MarketHold.Blocked(dBot);   // past the date: kicks the read
			for (int i = 0; (i < 40) && GamerFarm.Core.MarketHold.On(dBot.Name); i++) {
				await Task.Delay(50);
			}
			_ = GamerFarm.Core.MarketHold.Blocked(dBot);
			List<string> open = [.. SaidSince(m1).Where(static l => l.Contains("open again", StringComparison.Ordinal))];
			Check("hold: before its date the page isn't read; once past it, it's read again - open, the hold ends and that's said once",
				heldBefore && (readsBefore == 0) && (pageReads == 1) && !GamerFarm.Core.MarketHold.On(dBot.Name) && (GamerFarm.Core.MarketHold.Blocked(dBot) == null)
				&& (open.Count == 1) && open[0].StartsWith("GOOD Steam's market is open again - buying, selling and swaps go on", StringComparison.Ordinal),
				$"reads {pageReads}, {string.Join(" | ", open)}");
			fetchPage.SetValue(null, null);

			// A trade ban holds it; the ban gone ends it. A refusal never replaces it.
			var bBot = NewBot();
			GamerFarm.Core.MarketHold.FromBans(bBot, new GamerFarm.Modules.BanWatch.Bans(0, 0, false, "banned", 0), DateTime.UtcNow);
			bool bannedHeld = GamerFarm.Core.MarketHold.Snapshot(bBot.Name) is { From: "ban" };
			GamerFarm.Core.MarketHold.FromMarketPage(bBot, new GamerFarm.Modules.AccountHealth.Market(true, "", null), DateTime.UtcNow);
			bool pageOpenKeepsBan = GamerFarm.Core.MarketHold.On(bBot.Name);
			GamerFarm.Core.MarketHold.Refused(bBot, GamerFarm.Core.MarketHold.Refusal.NotAllowed, DateTime.UtcNow);
			bool stillBan = GamerFarm.Core.MarketHold.Snapshot(bBot.Name) is { From: "ban" };
			GamerFarm.Core.MarketHold.FromBans(bBot, new GamerFarm.Modules.BanWatch.Bans(0, 0, false, "none", 0), DateTime.UtcNow);
			Check("hold: a trade ban holds the market; only the ban look ends it - not the page, not a refusal",
				bannedHeld && pageOpenKeepsBan && stillBan && !GamerFarm.Core.MarketHold.On(bBot.Name)
				&& Src("src/GamerFarm/Modules/BanWatch.cs").Contains("MarketHold.FromBans(Bot, now, DateTime.UtcNow);", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Modules/AccountHealth.cs").Contains("MarketHold.FromMarketPage(Bot, market, DateTime.UtcNow);", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Modules/AccountHealth.cs").Contains("if (Alerts(Bot.Cfg, item.Key) && !((item.Key == \"market\") && MarketHold.On(Bot.Name))) {", StringComparison.Ordinal));

			// ── Steam's refusals of listings ──
			var rBot = NewBot();
			GamerFarm.Core.MarketHold.Refused(rBot, GamerFarm.Core.MarketHold.Refusal.TooManyPending, DateTime.UtcNow);
			string pending = GamerFarm.Core.MarketHold.SellBlocked(rBot)?.ToEnglish() ?? "";
			bool buyOk = GamerFarm.Core.MarketHold.Blocked(rBot) == null;
			var wBot = NewBot();
			long m2 = Mark();
			GamerFarm.Core.MarketHold.Refused(wBot, GamerFarm.Core.MarketHold.Refusal.WalletMax, DateTime.UtcNow);
			GamerFarm.Core.MarketHold.ForgetLoaded();
			GamerFarm.Core.MarketHold.Refused(wBot, GamerFarm.Core.MarketHold.Refusal.WalletMax, DateTime.UtcNow);
			int walletAlerts = SaidSince(m2).Count(static l => l.Contains("the wallet would go over its most", StringComparison.Ordinal) && l.StartsWith("WARN", StringComparison.Ordinal));
			var nBot = NewBot();
			GamerFarm.Core.MarketHold.Refused(nBot, GamerFarm.Core.MarketHold.Refusal.NotAllowed, DateTime.UtcNow);
			var nState = GamerFarm.Core.MarketHold.Snapshot(nBot.Name);
			Check("refusals: too many pending - listing waits (2 hours), buying doesn't; the wallet full - selling waits a day, told once (a restart too); not allowed - the market hold",
				pending.StartsWith("too many listings wait for a confirmation in the Steam app", StringComparison.Ordinal) && buyOk
				&& (GamerFarm.Core.MarketHold.SellBlocked(wBot)?.ToEnglish() ?? "").StartsWith("the wallet would go over its most", StringComparison.Ordinal) && (walletAlerts == 1)
				&& nState is { From: "refused", Why: "refused", DateKnown: false } && (GamerFarm.Core.MarketHold.Blocked(nBot)?.ToEnglish() ?? "").Contains("isn't allowed to use the market", StringComparison.Ordinal),
				$"{pending} / {walletAlerts}");
			string sellerSrc = Src("src/GamerFarm/Core/Seller.cs");
			Check("refusals: the listing keeps Steam's reason when it comes with an error status (errorVerdict), and every refusal is read",
				sellerSrc.Contains("$\"/profiles/{bot.SteamId}/inventory/\"), token, errorVerdict: true).ConfigureAwait(false);", StringComparison.Ordinal)
				&& sellerSrc.Contains("MarketHold.Refused(bot, MarketHold.Classify(why), DateTime.UtcNow);", StringComparison.Ordinal));

			// The listing loop: a lasting refusal ends it even after one went up; another reason doesn't.
			GamerFarm.Core.Seller.Offer O(ulong id) => new(id, "G", "C", 5, 6, 5, "440-C" + id);
			async Task<int> Posts(string refusal) {
				int posts = 0;
				await GamerFarm.Core.Seller.ListEachAsync([O(1), O(2), O(3)], static () => null, static (o, _) => Task.FromResult<(GamerFarm.Core.Seller.Offer?, GamerFarm.Core.Said)>((o, default)),
					(o, _) => { posts++; return Task.FromResult(posts == 2 ? (false, (string?) refusal) : (true, (string?) null)); }, static _ => Task.CompletedTask, CancellationToken.None);
				return posts;
			}
			int lastingPosts = await Posts("You have too many listings pending confirmation.");
			int otherPosts = await Posts("There was a problem listing your item.");
			Check("refusals: a lasting reason stops the listing run at once, even after one went up; another one doesn't", (lastingPosts == 2) && (otherPosts == 3), $"{lastingPosts} {otherPosts}");

			// ── spare items: a refused listing ends the look, and the next look waits ──
			var sRules = new GamerFarm.Core.SpareRules { On = true, PerRun = 10, DailyItems = 2, DailyValueCents = 10_000 };
			GamerFarm.Core.SpareDecision Sell(ulong id) => new(new GamerFarm.Core.SpareItem(id, 440, GamerFarm.Core.SpareKind.Card, $"440-Card{id}", $"Card{id}", true, true, 1, 2, 0),
				GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("spare"), 10 * (int) id, 0, 9, 7);
			var sLedger = GamerFarm.Core.SpareLedger.Load("sf-spare");
			sLedger.Approved = true;
			var refusing = new RefusingSpareSteam();
			var sDone = await GamerFarm.Core.SpareRun.ActAsync(new GamerFarm.Core.SparePlan([Sell(1), Sell(2), Sell(3), Sell(4), Sell(5)]), sRules, sLedger, refusing, "sf-spare", () => DateTime.Now, CancellationToken.None);
			Check("spare: a refused listing ends the look - one go at the market, not a pass after pass into the same refusal; nothing stays counted",
				(refusing.SellCalls == 1) && sDone.Refused && (sDone.Sold == 0) && (sLedger.DoneItems == 0) && (sDone.Stopped?.ToEnglish() == "Steam refused a listing - nothing more listed this look"),
				$"{refusing.SellCalls} calls, {sLedger.DoneItems} counted, {sDone.Stopped?.ToEnglish()}");
			var heldSteam = new RefusingSpareSteam { MarketHeld = new GamerFarm.Core.Said("held") };
			var sLedger2 = GamerFarm.Core.SpareLedger.Load("sf-spare2");
			sLedger2.Approved = true;
			var sDone2 = await GamerFarm.Core.SpareRun.ActAsync(new GamerFarm.Core.SparePlan([Sell(1), Sell(2)]), sRules, sLedger2, heldSteam, "sf-spare2", () => DateTime.Now, CancellationToken.None);
			Check("spare: the market held - nothing listed, nothing counted against today", (heldSteam.SellCalls == 0) && (sLedger2.DoneItems == 0) && (sDone2.Stopped?.ToEnglish() == "held"));
			var waits = Enumerable.Range(0, 30).Select(static _ => GamerFarm.Modules.SpareItems.RefusedWait()).ToList();
			Check("spare: after a refused listing the next look waits an hour or two, whatever is still being priced",
				waits.All(static w => (w >= TimeSpan.FromMinutes(60)) && (w <= TimeSpan.FromMinutes(120)))
				&& Src("src/GamerFarm/Modules/SpareItems.cs").Contains("if (ran?.Refused == true) {\n\t\t\t\t\tDateTime later = DateTime.UtcNow + RefusedWait();", StringComparison.Ordinal)
				&& (Src("src/GamerFarm/Modules/SpareItems.cs").IndexOf("if (ran?.Refused == true) {", StringComparison.Ordinal) > Src("src/GamerFarm/Modules/SpareItems.cs").IndexOf("if (ran?.StillPricing == true) {", StringComparison.Ordinal)));

			// ── gems: a refusal counts, and the next try waits hours ──
			var mem = new GamerFarm.Modules.GemsChoice.Memory();
			DateTime g0 = DateTime.UtcNow;
			int leftBefore = mem.LeftToday(DateTime.Now);
			mem.Refused(g0);
			DateTime? w1 = mem.RefusedWait(g0);
			mem.Refused(g0);
			DateTime? w2 = mem.RefusedWait(g0);
			mem.Refused(g0); mem.Refused(g0); mem.Refused(g0);
			DateTime? w5 = mem.RefusedWait(g0);
			bool overAfter = mem.RefusedWait(g0.AddHours(25)) == null;
			mem.Listed(1);
			Check("gems: a refused listing counts against today's listings, and the next try waits 3 hours, then 6, ... 24 at most; one that goes up ends that",
				(mem.LeftToday(DateTime.Now) == leftBefore - 6) && (w1 == g0.AddHours(3)) && (w2 == g0.AddHours(6)) && (w5 == g0.AddHours(24)) && overAfter && (mem.RefusedWait(g0) == null),
				$"{w1} {w2} {w5}");
			string gemsSrc = Src("src/GamerFarm/Modules/Boosters.Gems.cs");
			Check("gems: nothing made to sell or listed while the market is held or after a refusal; a remembered pack gone from the inventory is forgotten, and the opened cards still go",
				gemsSrc.Contains("if ((choice.Way is GemsChoice.Way.Sack or GemsChoice.Way.PackSell or GemsChoice.Way.PackOpen) && (SellWaits(mem) is { } waits)) {", StringComparison.Ordinal)
				&& gemsSrc.Contains("if (MarketHold.SellBlocked(Bot) is { } held) {", StringComparison.Ordinal)
				&& gemsSrc.Contains("refused: why => refused = why).ConfigureAwait(false);", StringComparison.Ordinal)
				&& gemsSrc.Contains("if ((own.Asset != 0) && (DateTime.UtcNow - own.At > TimeSpan.FromMinutes(30)) && !items.Exists(i => i.AssetId == own.Asset)) {", StringComparison.Ordinal)
				&& gemsSrc.Contains("// 1.8.2: no sealed pack to list this look - the cards of packs opened to sell still go (this returned here before).\n\t\t}\n\n\t\t// The cards of packs it opened to sell:", StringComparison.Ordinal));

			// ── the market's own 429 wait, and the hourly cap on signed-in market requests ──
			const string Host = "safe182.example";
			var backoffs = (System.Collections.IDictionary) typeof(GamerFarm.Core.Limiters).GetField("WebBackoff", Stat)!.GetValue(null)!;
			void Lapse() {
				object state = backoffs[Host]!;
				state.GetType().GetField("Until", Inst)!.SetValue(state, DateTime.UtcNow.AddSeconds(-1));
			}
			List<int> ladder = [];
			for (int i = 0; i < 5; i++) {
				GamerFarm.Core.Limiters.NoteRateLimited(Host, market: true);
				ladder.Add(GamerFarm.Core.Limiters.MarketBackoffMinutes(Host));
				Lapse();
				GamerFarm.Core.Limiters.NoteWebOk(Host);   // another page answering: the market's wait stays
			}
			GamerFarm.Core.Limiters.NoteWebOk(Host, market: true);
			Check("429: the market's wait grows 5, 10, 20, 40 and stays at 40 - another page answering never resets it, a market answer does",
				ladder.SequenceEqual([5, 10, 20, 40, 40]) && (GamerFarm.Core.Limiters.MarketBackoffMinutes(Host) == 0), string.Join(",", ladder));
			backoffs.Remove(Host);
			DateTime c0 = DateTime.UtcNow;
			int allowed = 0;
			for (int i = 0; i < 260; i++) {
				allowed += GamerFarm.Core.Limiters.MarketTurn("sf-cap", c0) ? 1 : 0;
			}
			bool mustGoes = GamerFarm.Core.Limiters.MarketTurn("sf-cap", c0, must: true);
			bool nextHour = GamerFarm.Core.Limiters.MarketTurn("sf-cap", c0.AddMinutes(61));
			GamerFarm.Core.Limiters.ForgetMarketTurns("sf-cap");
			MethodInfo must = typeof(GamerFarm.Core.WebSession).GetMethod("MarketMust", Stat)!;
			MethodInfo isMarket = typeof(GamerFarm.Core.WebSession).GetMethod("IsMarket", Stat)!;
			bool Must(string path, Dictionary<string, string>? form) => (bool) must.Invoke(null, [new Uri("https://steamcommunity.com" + path), form])!;
			Check("cap: 200 signed-in market requests an hour per account, then nothing more till the hour moves on - finishing an order already sent always goes",
				(allowed == GamerFarm.Core.Limiters.MarketPerHour) && (GamerFarm.Core.Limiters.MarketPerHour == 200) && mustGoes && nextHour
				&& Must("/market/getbuyorderstatus/?sessionid=x&buy_orderid=1", null) && Must("/market/cancelbuyorder/", []) && Must("/market/createbuyorder/", new() { ["confirmation"] = "900" })
				&& !Must("/market/createbuyorder/", new() { ["confirmation"] = "0" }) && !Must("/market/orderbook", null) && !Must("/market/sellitem/", [])
				&& (bool) isMarket.Invoke(null, [new Uri("https://steamcommunity.com/market/userbillinginfo")])! && !(bool) isMarket.Invoke(null, [new Uri("https://steamcommunity.com/profiles/1/inventory/")])!,
				$"{allowed}");

			// ── buying: the wallet read once a set; a refusal for good holds the market; the phone's purchase marked before it's sent ──
			FakeCardMarket ThreeCards() {
				var m = new FakeCardMarket();
				m.Sets[100] = new GamerFarm.Modules.CardSet(100, "Hundred", ["100-Card 1", "100-Card 2", "100-Card 3"], new Dictionary<string, int> { ["100-Card 1"] = 5, ["100-Card 2"] = 5, ["100-Card 3"] = 5 });
				m.Held[100] = new() { ["100-Card 1"] = 1 };
				m.Books["100-Card 1"] = FakeCardMarket.B(9);
				m.Books["100-Card 2"] = FakeCardMarket.B(9);
				m.Books["100-Card 3"] = FakeCardMarket.B(9);
				return m;
			}
			GamerFarm.Modules.CardBuyer Buyer(GamerFarm.Core.Bot b, GamerFarm.Modules.ICardMarket m) {
				GamerFarm.Core.Switches.Set(b, GamerFarm.Core.Switches.Buy, true);
				return new GamerFarm.Modules.CardBuyer(b, m, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock) { ProofWait = static () => TimeSpan.Zero, SendGap = static () => TimeSpan.Zero };
			}
			var wInner = ThreeCards();
			wInner.AfterBuys = (1, () => wInner.Wallet = null);   // read again after the first card, the wallet wouldn't answer
			var wMarket = new HookCardMarket(wInner);
			var wResult = await Buyer(NewBot(), wMarket).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("buying: the wallet is read once for the set, not once a card - each card checked against that, less what the set spent",
				(wInner.Bought.Count == 2) && (wResult.Bought.Count == 2)
				&& buyerSrc.Contains("if ((cost > dayLeft) || (cost > weekLeft) || (cost > wallet.Balance - spentHere - BuyPlan.KeepCents(Bot.Cfg))) {", StringComparison.Ordinal),
				$"{wInner.Bought.Count} bought, {wMarket.WalletReads} wallet reads, {wResult.Problem}");

			var naBot = NewBot();
			var naInner = ThreeCards();
			var naMarket = new HookCardMarket(naInner) { BuyAnswer = static _ => new GamerFarm.Modules.BuyAnswer(GamerFarm.Modules.BuyResult.Refused, 0, "You are not allowed to use the Community Market.") };
			long m3 = Mark();
			var naBuyer = Buyer(naBot, naMarket);
			await naBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			var naAgain = await naBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			List<string> naSaid = SaidSince(m3);
			Check("buying: Steam saying the account may not use the market holds it - told once, and the next look buys nothing",
				GamerFarm.Core.MarketHold.On(naBot.Name) && (naSaid.Count(static l => l.Contains("Steam's market is blocked", StringComparison.Ordinal)) == 1)
				&& !naSaid.Any(static l => l.Contains("turned down", StringComparison.Ordinal)) && naAgain.Problem.StartsWith("Steam's market is blocked", StringComparison.Ordinal),
				string.Join(" | ", naSaid));
			var odBot = NewBot();
			var odMarket = new HookCardMarket(ThreeCards()) { BuyAnswer = static _ => new GamerFarm.Modules.BuyAnswer(GamerFarm.Modules.BuyResult.Refused, 0, "Your purchase could not be completed.") };
			long m4 = Mark();
			var odBuyer = Buyer(odBot, odMarket);
			await odBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			GamerFarm.Core.MarketHold.ForgetLoaded();   // a restart
			await Buyer(odBot, odMarket).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			int odWarns = SaidSince(m4).Count(static l => l.StartsWith("WARN buying", StringComparison.Ordinal) && l.Contains("turned down", StringComparison.Ordinal));
			Check("buying: any other refusal for good is said once (kept on disk) - not again every look, nor after a restart; \"too many waiting\" too",
				(odWarns == 1) && !GamerFarm.Core.MarketHold.On(odBot.Name)
				&& buyerSrc.Contains("if (MarketHold.Once(Bot.Name, TooManyKey)) {", StringComparison.Ordinal) && buyerSrc.Contains("MarketHold.Forget(Bot.Name, TooManyKey);", StringComparison.Ordinal),
				$"{odWarns}");
			bool once1 = GamerFarm.Core.MarketHold.Once("sf-once", "k"), once2 = GamerFarm.Core.MarketHold.Once("sf-once", "k");
			GamerFarm.Core.MarketHold.ForgetLoaded();
			bool once3 = GamerFarm.Core.MarketHold.Once("sf-once", "k");
			GamerFarm.Core.MarketHold.Forget("sf-once", "k");
			Check("said once: once, not again after a restart, again once forgotten", once1 && !once2 && !once3 && GamerFarm.Core.MarketHold.Once("sf-once", "k"));

			// The phone: written down as sent (no confirmation) before it's sent - a crash mid-send never sends it again.
			var pBot = NewBot();
			var pInner = new FakeCardMarket();
			var pMarket = new HookCardMarket(pInner);
			var pBuyer = Buyer(pBot, pMarket);
			var pLedger = GamerFarm.Modules.BuyLedger.Of(pBot.Name);
			var pEntry = new GamerFarm.Modules.BuyLedger.Entry(DateTime.UtcNow.AddMinutes(-5), 9, 20, 100, "100-Card 2", Pending: true, Key: Guid.NewGuid().ToString("N"), Confirm: "c9", Before: []);
			pLedger.Add(pEntry);
			GamerFarm.Modules.BuyLedger.Entry? during = null;
			pMarket.DuringResume = () => during = pLedger.All.FirstOrDefault();
			await pBuyer.PhoneRoundAsync(CancellationToken.None);
			bool markedBefore = during is { Pending: true, Confirm: null, Order: null };
			bool backOnPhone = pLedger.OnPhone is [{ Confirm: "c9" }];
			pMarket.ResumeThrows = new HttpRequestException("connection reset");
			typeof(GamerFarm.Modules.CardBuyer).GetField("_nextPhone", Inst)!.SetValue(pBuyer, DateTime.MinValue);
			await pBuyer.PhoneRoundAsync(CancellationToken.None);
			int resent = pInner.Resumed.Count;
			pMarket.ResumeThrows = null;
			GamerFarm.Modules.BuyLedger.ForgetLoaded();   // a restart
			var pBuyer2 = Buyer(pBot, pMarket);
			await pBuyer2.PhoneRoundAsync(CancellationToken.None);
			Check("phone: written down as sent, without its confirmation, BEFORE it's sent; Steam saying it still waits puts it back on the phone",
				markedBefore && backOnPhone, $"{during}");
			Check("phone: broken off mid-send (or a restart) - counted as spent, proven from the open orders or the inventory, never sent again",
				(resent == 2) && (pInner.Resumed.Count == 2) && (GamerFarm.Modules.BuyLedger.Of(pBot.Name).OnPhone.Count == 0)
				&& GamerFarm.Modules.BuyLedger.Of(pBot.Name).All is [{ Pending: true, Confirm: null, Cents: 9 }],
				$"{pInner.Resumed.Count} sent, {string.Join(" | ", GamerFarm.Modules.BuyLedger.Of(pBot.Name).All)}");

			// ── one confirmation read for a batch of listings ──
			var cBot = NewBot(new GamerFarm.Config.BotConfig { IdentitySecret = "c2VjcmV0c2VjcmV0c2VjcmV0", CraftBadges = true });
			int listReads = 0;
			List<ulong> acted = [];
			GamerFarm.Core.Confirmations.Item Conf(ulong id, int type) => new(id, id + 1, id, type, "", "", [], "", 0);
			typeof(GamerFarm.Core.Bot).GetProperty("ConfirmationList", Inst)!.SetValue(cBot, (Func<CancellationToken, Task<(bool, List<GamerFarm.Core.Confirmations.Item>)>>) (_ => {
				listReads++;
				return Task.FromResult((true, new List<GamerFarm.Core.Confirmations.Item> { Conf(11, GamerFarm.Core.Confirmations.MarketListing), Conf(12, GamerFarm.Core.Confirmations.MarketListing), Conf(99, GamerFarm.Core.Confirmations.MarketListing) }));
			}));
			typeof(GamerFarm.Core.Bot).GetProperty("ConfirmOne", Inst)!.SetValue(cBot, (Func<GamerFarm.Core.Confirmations.Item, CancellationToken, Task<bool>>) ((i, _) => { acted.Add(i.CreatorId); return Task.FromResult(true); }));
			List<ulong> confirmedIds = await cBot.ConfirmManyAsync([11, 12, 13]);
			Check("confirmations: a batch of listings reads the list once - only the listings asked for are confirmed, never another",
				(listReads == 1) && confirmedIds.SequenceEqual([11UL, 12UL]) && acted.SequenceEqual([11UL, 12UL])
				&& sellerSrc.Contains("foreach (ulong listing in await bot.ConfirmManyAsync(MatchPending(now, up, started), ct).ConfigureAwait(false)) {", StringComparison.Ordinal),
				$"{listReads} reads, {string.Join(",", confirmedIds)}");

			// ── human mode: one last visible thing per account, the others wait 2 to 10 minutes after it ──
			var gcfg = new GamerFarm.Config.BotConfig { LegitMode = true, WakeDelayMinMinutes = 30, WakeDelayMaxMinutes = 30 };
			var gBot = new GamerFarm.Core.Bot("harness-apart", gcfg);
			bots.Add(gBot);
			typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(gBot, GamerFarm.Core.BotState.Online);
			typeof(GamerFarm.Core.Bot).GetProperty("SignIns")!.SetValue(gBot, 1);
			typeof(GamerFarm.Core.Bot).GetProperty("OnlineSince")!.SetValue(gBot, DateTime.UtcNow.AddMinutes(-3));
			var buying = GamerFarm.Modules.HumanGate.OwnDay(gBot);
			var gems = GamerFarm.Modules.HumanGate.OwnDay(gBot);
			FieldInfo openAt = typeof(GamerFarm.Modules.HumanGate).GetField("_openAt", Inst)!;
			_ = buying.Open; _ = gems.Open;
			openAt.SetValue(buying, DateTime.UtcNow.AddSeconds(-1));
			openAt.SetValue(gems, DateTime.UtcNow.AddSeconds(-1));
			bool bothOpen = buying.Open && gems.Open;
			buying.Space(0, 0);
			string gemsWhy = gems.Waiting().ToEnglish();
			object table = typeof(GamerFarm.Modules.HumanGate).GetField("Shown", Stat)!.GetValue(null)!;
			object?[] tryArgs = [gBot, null];
			table.GetType().GetMethod("TryGetValue")!.Invoke(table, tryArgs);
			object last = tryArgs[1]!;
			DateTime lastAt = (DateTime) last.GetType().GetField("At")!.GetValue(last)!, lastUntil = (DateTime) last.GetType().GetField("Until")!.GetValue(last)!;
			bool gap = (lastUntil - lastAt >= TimeSpan.FromMinutes(2)) && (lastUntil - lastAt <= TimeSpan.FromMinutes(10));
			bool ownOpen = buying.Open, gemsShut = !gems.Open;
			last.GetType().GetField("Until")!.SetValue(last, DateTime.UtcNow.AddSeconds(-1));
			var robot = NewBot();
			var rGate1 = GamerFarm.Modules.HumanGate.OwnDay(robot);
			GamerFarm.Modules.HumanGate.OwnDay(robot).Space(30, 60);
			Check("human mode: something that shows on the account (bought, gems, a swap, spare items, a craft, points) - every other own-day gate waits 2 to 10 minutes after it, and says so",
				bothOpen && ownOpen && gemsShut && gap && gemsWhy.StartsWith("it did something else at ", StringComparison.Ordinal) && gems.Open && rGate1.Open,
				gemsWhy);
			Check("human mode: crafting, a swap sent and a set listed say they acted too",
				Src("src/GamerFarm/Modules/BadgeCraft.cs").Contains("Gate.Acted();   // 1.8.2: a badge crafted shows on the account", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Modules/CardSwaps.cs").Contains("Gate.Acted();   // 1.8.2: an offer shows on the account", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Modules/SetSale.cs").Contains("gate.Acted();", StringComparison.Ordinal));

			string setSaleSrc = Src("src/GamerFarm/Modules/SetSale.cs");
			Check("human mode: a set sold instead of crafted lists only in its day, minutes apart - one set a sweep",
				setSaleSrc.Contains("await Seller.SellAsync(bot, offers, ct, mayAct: gate == null ? null : () => gate.Open, reprice: Reprice, onListed: _ => listed++,\n\t\t\tpause: gate == null ? null : static t => Task.Delay(Rng.HumanMinutes(1, 4), t)).ConfigureAwait(false);", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Modules/BadgeCraft.Sell.cs").Contains("if (Bot.Cfg.LegitMode && sold) {", StringComparison.Ordinal));
			Check("human mode: a look that bought leaves its dear cards to a later look - never listed seconds after buying",
				buyerSrc.Contains("if (Bot.Cfg.LegitMode && (result.Bought.Count + result.Waiting.Count + result.Placed.Count > 0)) {", StringComparison.Ordinal));
			string swapsSrc = Src("src/GamerFarm/Modules/CardSwaps.cs");
			Check("human mode: a swap asks its day again right before the offer goes (and scam watch, and the hold)",
				(swapsSrc.IndexOf("if (!(DayOpen?.Invoke() ?? Gate.Open)) {", StringComparison.Ordinal) is int dayAt and > 0)
				&& (dayAt < swapsSrc.IndexOf("Looting.SwapSent sent = await (Send?.Invoke(", StringComparison.Ordinal)));

			// ── card swaps: written down before it's sent, the offer found by its note after a restart ──
			var sBot = NewBot();
			GamerFarm.Core.Switches.Set(sBot, GamerFarm.Core.Switches.Swaps, true);
			var swaps = new GamerFarm.Modules.CardSwaps(sBot);
			void Seam(string name, object value) => typeof(GamerFarm.Modules.CardSwaps).GetProperty(name, Inst)!.SetValue(swaps, value);
			DateTime s0 = DateTime.UtcNow;
			var sLedger3 = GamerFarm.Core.CardExchange.Ledger.Load(sBot.Name);
			sLedger3.SetState("aaaaaaaaaaa1", "sending", 76561198000000888UL, s0.AddMinutes(-2));
			sLedger3.SetState("aaaaaaaaaaa2", "sending", 76561198000000888UL, s0.AddMinutes(-20));
			sLedger3.SetState("aaaaaaaaaaa3", "sending", 76561198000000888UL, s0.AddMinutes(-2));
			int sends = 0;
			Seam("ReadOffers", (Func<CancellationToken, Task<List<GamerFarm.Core.TradeOffers.Offer>?>>) (_ => Task.FromResult<List<GamerFarm.Core.TradeOffers.Offer>?>([
				new GamerFarm.Core.TradeOffers.Offer(7001, 76561198000000888UL, GamerFarm.Core.TradeOffers.NeedsConfirmation, true, null, [], [], 0, GamerFarm.Core.CardExchange.Tag + "aaaaaaaaaaa1")])));
			Seam("ReadOffer", (Func<ulong, CancellationToken, Task<(bool, GamerFarm.Core.TradeOffers.Offer?)>>) ((_, _) => Task.FromResult<(bool, GamerFarm.Core.TradeOffers.Offer?)>((false, null))));
			Seam("Send", (Func<ulong, string, List<GamerFarm.Core.Looting.Item>, List<GamerFarm.Core.Looting.Item>, string, CancellationToken, Task<GamerFarm.Core.Looting.SwapSent>>) ((_, _, _, _, _, _) => {
				sends++;
				return Task.FromResult(new GamerFarm.Core.Looting.SwapSent(true, 1, false, "sent"));
			}));
			Seam("NameOf", (Func<ulong, CancellationToken, Task<string>>) ((_, _) => Task.FromResult("Partner")));
			Seam("DayOpen", (Func<bool>) (static () => false));
			await (Task<GamerFarm.Core.Said>) typeof(GamerFarm.Modules.CardSwaps).GetMethod("LookAsync", Inst)!.Invoke(swaps, [s0, CancellationToken.None])!;
			Check("swaps: a swap on its way when it stopped - its offer found by the note and followed from there (counted); none after 10 minutes - let go; never sent again",
				(sLedger3.Of("aaaaaaaaaaa1") is { State: "sent", Offer: 7001 }) && (sLedger3.Of("aaaaaaaaaaa2") is { State: "dropped" }) && (sLedger3.Of("aaaaaaaaaaa3") is { State: "sending" })
				&& (sends == 0) && (sLedger3.DoneToday(s0) == 1)
				&& swapsSrc.Contains("ledger.SetState(match.Id, Sending, match.You, now);\n\n\t\tLooting.SwapSent sent =", StringComparison.Ordinal),
				$"{sLedger3.Of("aaaaaaaaaaa1")?.State} {sLedger3.Of("aaaaaaaaaaa2")?.State} {sLedger3.Of("aaaaaaaaaaa3")?.State}");

			// ── spend limits read safely ──
			var lim1 = new GamerFarm.Config.BotConfig { BuyDailyLimit = -5f, BuyWeeklyLimit = -0.01f };
			var lim2 = new GamerFarm.Config.BotConfig { BuyDailyLimit = -1f, BuyWeeklyLimit = 3f };
			bool fixed1 = GamerFarm.Config.ConfigStore.FixSpendLimits(lim1, "sf-lim"), fixed2 = GamerFarm.Config.ConfigStore.FixSpendLimits(lim2, "sf-lim");
			File.WriteAllText(Path.Combine(root, "config", "sf-limfile.json"), "{\"BuyDailyLimit\": -3, \"BuyWeeklyLimit\": -1}");
			var limRead = GamerFarm.Config.ConfigStore.LoadBot("sf-limfile");
			var limAgain = GamerFarm.Config.ConfigStore.LoadBot("sf-limfile");
			Check("spend limits: below 0 and not exactly -1 is read as 0 (spend nothing), saved fixed; -1 stays no limit",
				fixed1 && (lim1.BuyDailyLimit == 0) && (lim1.BuyWeeklyLimit == 0) && !fixed2 && (lim2.BuyDailyLimit == -1f) && (lim2.BuyWeeklyLimit == 3f)
				&& limRead is { BuyDailyLimit: 0, BuyWeeklyLimit: -1f } && limAgain is { BuyDailyLimit: 0 }
				&& !File.ReadAllText(Path.Combine(root, "config", "sf-limfile.json")).Contains("-3", StringComparison.Ordinal),
				$"{limRead?.BuyDailyLimit} {limRead?.BuyWeeklyLimit}");

			// ── a held account off gamer.mom's swap list ──
			var site = new FakeSwapSite();
			using var siteHttp = new HttpClient(site);
			var yBot = NewBot(steamId: 76561198000000999UL);
			GamerFarm.Core.Switches.Set(yBot, GamerFarm.Core.Switches.Swaps, true);
			PropertyInfo prove = typeof(GamerFarm.Core.CardExchange).GetProperty("ProveSeam", Stat)!;
			prove.SetValue(null, (Func<GamerFarm.Core.Bot, CancellationToken, Task<string?>>) ((_, _) => Task.FromResult<string?>(null)));
			Func<GamerFarm.Core.Bot, CancellationToken, Task<System.Text.Json.Nodes.JsonObject?>> build = (b, _) =>
				Task.FromResult<System.Text.Json.Nodes.JsonObject?>(GamerFarm.Core.CardExchange.AccountJson(b.SteamId, "Tok12345", 1, true, 0, false, [], []));
			await GamerFarm.Core.CardExchange.SyncAsync(siteHttp, [yBot], build, DateTime.UtcNow, CancellationToken.None);
			GamerFarm.Core.MarketHold.FromBans(yBot, new GamerFarm.Modules.BanWatch.Bans(0, 0, false, "banned", 0), DateTime.UtcNow);
			await GamerFarm.Core.CardExchange.SyncAsync(siteHttp, [yBot], build, DateTime.UtcNow, CancellationToken.None);
			prove.SetValue(null, null);
			var firstSync = System.Text.Json.Nodes.JsonNode.Parse(site.Bodies[0])!.AsObject();
			var secondSync = System.Text.Json.Nodes.JsonNode.Parse(site.Bodies[^1])!.AsObject();
			Check("swaps: a trade-banned account is taken off gamer.mom's list at the next sync - no swap is matched to it",
				(site.Bodies.Count == 2) && (firstSync["acc"]?.AsArray().Count == 1) && (secondSync["acc"]?.AsArray().Count == 0),
				string.Join(" || ", site.Bodies));
		} finally {
			fetchPage.SetValue(null, null);
			foreach (GamerFarm.Core.Bot b in bots) {
				await b.DisposeAsync();
			}
			await Task.Delay(200);
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Core.MarketHold.ForgetLoaded();
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Core.CardExchange.Ledger.Reset();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}
