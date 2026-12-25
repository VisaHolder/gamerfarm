using GamerFarm.Core;
using GamerFarm.Modules;

/// <summary>
/// 2.3.0: price history (Steam's signed-in pricehistory) and patient buy orders - every state a buy order can be in, with
/// fake replies only. Nothing reaches Steam.
/// </summary>
static partial class PatientBuyChecks {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-patient-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		BuyLedger.ForgetLoaded();
		PriceHistories.Reset();
		var historyWas = SetSale.History;
		List<Bot> bots = [];
		DateTime now = DateTime.UtcNow;

		try {
			await HistoryAsync(check, now);
			await MarketAsync(check);
			await BuyerAsync(check, bots, now);
		} finally {
			foreach (Bot b in bots) {
				await b.DisposeAsync();
			}

			SetSale.History = historyWas;
			PriceHistories.Reset();
			GamerFarm.Log.Suppressed = wasSuppressed;
			BuyLedger.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}

	/// <summary>A pricehistory answer: points as (days ago, price in whole units, volume as text).</summary>
	internal static string HistoryJson(DateTime now, string prefix, params (double DaysAgo, double Price, string Volume)[] points) {
		static string D(DateTime d) => d.ToString("MMM dd yyyy HH", System.Globalization.CultureInfo.InvariantCulture) + ": +0";
		string rows = string.Join(",", points.Select(p => $"[\"{D(now.AddDays(-p.DaysAgo))}\",{p.Price.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"{p.Volume}\"]"));

		return $"{{\"success\":true,\"price_prefix\":\"{prefix}\",\"price_suffix\":\"\",\"prices\":[{rows}]}}";
	}

	// ── price history: reading it, keeping it, and the two rules ───────────────────────────────────────────────────────
	private static async Task HistoryAsync(Action<string, bool, string> check, DateTime now) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		// 10 sold at 0.10 over the month, 30 at 0.08 this week, 2 at 0.20 today: weighted by sales, the week is 0.08, the month 0.08.
		string json = HistoryJson(now, "CDN$ ", (20, 0.10, "10"), (5, 0.08, "30"), (0.1, 0.20, "2"));
		PriceHistory? h = PriceHistories.Parse(json, "753-Card", 20, now);
		Check("price history: read whole - each point's date, price in cents and sales; the week's and month's medians weighted by sales",
			(h != null) && (h.Points.Count == 3) && (h.Week == 8) && (h.Month == 8) && (h.Volume(7) == 32) && (h.Volume(30) == 42)
			&& (Math.Abs(h.DailyVolume(30) - 42 / 20.0) < 0.2), h == null ? "null" : $"{h.Week} {h.Month} {h.Volume(7)} {h.DailyVolume(30):0.00}");
		PriceHistory? heavy = PriceHistories.Parse(HistoryJson(now, "CDN$ ", (3, 0.05, "1"), (2, 0.50, "100"), (1, 0.06, "1")), "x", 20, now);
		Check("price history: the median is weighted by sales - 100 sold at 0.50 outweigh one each at 0.05 and 0.06", heavy?.Week == 50, $"{heavy?.Week}");

		Check("price history: success false, no prices, an empty list, an error page, no answer (429/500) - no history, never a guess",
			(PriceHistories.Parse("{\"success\":false}", "x", 20, now) == null) && (PriceHistories.Parse("{\"success\":true,\"prices\":[]}", "x", 20, now) == null)
			&& (PriceHistories.Parse("{\"success\":true}", "x", 20, now) == null) && (PriceHistories.Parse("<html>500</html>", "x", 20, now) == null)
			&& (PriceHistories.Parse(null, "x", 20, now) == null) && (PriceHistories.Parse("[]", "x", 20, now) == null) && (PriceHistories.Parse("{\"success\":true,\"prices\":[[1,2]]}", "x", 20, now) == null));

		Check("price history: Steam's date with its hour and offset, a one-digit day, a long month, a minus offset and an ISO date all read; nonsense doesn't",
			(PriceHistories.ParseDate("Dec 01 2026 01: +0") == new DateTime(2026, 12, 1, 1, 0, 0, DateTimeKind.Utc))
			&& (PriceHistories.ParseDate("Dec 1 2026 01: +0") == new DateTime(2026, 12, 1, 1, 0, 0, DateTimeKind.Utc))
			&& (PriceHistories.ParseDate("December 01 2026 13: -5") == new DateTime(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc))
			&& (PriceHistories.ParseDate("Mar 05 2026") == new DateTime(2026, 3, 5, 0, 0, 0, DateTimeKind.Utc))
			&& (PriceHistories.ParseDate("2026-12-01") == new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc))
			&& (PriceHistories.ParseDate("Feb 30 2026 01: +0") == null) && (PriceHistories.ParseDate("Foo 01 2026") == null) && (PriceHistories.ParseDate("") == null)
			&& (PriceHistories.ParseDate("Dec 01 2026 25: +0") == null));
		PriceHistory? odd = PriceHistories.Parse("{\"success\":1,\"price_prefix\":\"\",\"price_suffix\":\"€\",\"prices\":[[\"garbage\",0.1,\"5\"],[\"Dec 01 2026 01: +0\",\"0.12\",\"1,234\"],[\"Dec 02 2026 01: +0\",0.13,7],[\"Dec 03 2026 01: +0\",-1,\"3\"],[\"Dec 04 2026 01: +0\",0.1,\"x\"]]}",
			"x", 3, new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc));
		Check("price history: a point it can't read is left out - the price as text and the sales with separators or as a number still count",
			odd is { Points: [{ Cents: 12, Volume: 1234 }, { Cents: 13, Volume: 7 }] }, odd == null ? "null" : string.Join(";", odd.Points));

		Check("price history: another currency's answer is no history - US dollars for a Canadian wallet, Canadian for a US one, euros for pounds",
			(PriceHistories.Parse(HistoryJson(now, "$", (1, 0.1, "9")), "x", 20, now) == null) && (PriceHistories.Parse(HistoryJson(now, "CDN$ ", (1, 0.1, "9")), "x", 1, now) == null)
			&& (PriceHistories.Parse(HistoryJson(now, "€", (1, 0.1, "9")), "x", 2, now) == null)
			&& (PriceHistories.Parse(HistoryJson(now, "$", (1, 0.1, "9")), "x", 1, now) != null) && (PriceHistories.Parse(HistoryJson(now, "₩", (1, 100, "9")), "x", 16, now) != null)
			&& (PriceHistories.Parse(HistoryJson(now, "", (1, 0.1, "9")), "x", 20, now) != null));

		// Kept a few hours; a failure waits half an hour before it's asked again.
		PriceHistories.Reset();
		int asked = 0;
		string? reply = json;
		Task<string?> Get(Uri url, CancellationToken ct) { asked++; return Task.FromResult(reply); }
		PriceHistory? a1 = await PriceHistories.GetAsync("753-Card", 20, Get, now, CancellationToken.None);
		PriceHistory? a2 = await PriceHistories.GetAsync("753-Card", 20, Get, now.AddHours(3), CancellationToken.None);
		PriceHistory? a3 = await PriceHistories.GetAsync("753-Card", 20, Get, now.AddHours(5), CancellationToken.None);
		Check("price history: kept 4 hours an item and read again after - one request, not one a look", (a1 != null) && ReferenceEquals(a1, a2) && (a3 != null) && (asked == 2), $"{asked}");
		reply = null;
		asked = 0;
		PriceHistory? f1 = await PriceHistories.GetAsync("753-Other", 20, Get, now, CancellationToken.None);
		PriceHistory? f2 = await PriceHistories.GetAsync("753-Other", 20, Get, now.AddMinutes(10), CancellationToken.None);
		reply = json;
		PriceHistory? f3 = await PriceHistories.GetAsync("753-Other", 20, Get, now.AddMinutes(40), CancellationToken.None);
		Check("price history: a 429, a 500 or no answer isn't asked again for 30 minutes - then it is", (f1 == null) && (f2 == null) && (f3 != null) && (asked == 2), $"{asked}");
		Check("price history: the address is Steam's own items' signed-in history, the name escaped",
			PriceHistories.Url("753-A & B").PathAndQuery == "/market/pricehistory/?appid=753&market_hash_name=753-A%20%26%20B", PriceHistories.Url("753-A & B").PathAndQuery);

		// The rules.
		PriceHistory few = new("x", 20, [new(now.AddDays(-1), 10, 2)], now);
		Check("price history, selling: the floor is the given percent of the week's median - none without enough sales, nor at a price 20 times off",
			(PriceHistories.Floor(h, 80, 6) == 7) && (PriceHistories.Floor(few, 80, 6) == 0) && (PriceHistories.Floor(h, 0, 6) == 0) && (PriceHistories.Floor(null, 80, 6) == 0)
			&& (PriceHistories.Floor(h, 80, 500) == 0), $"{PriceHistories.Floor(h, 80, 6)}");
		PriceHistory month = new("x", 20, [new(now.AddDays(-10), 10, 20)], now);
		Check("price history, buying: 0.16 is a spike over a month at 0.10 (more than 50% over), 0.15 isn't; off at 0, and no history never blocks",
			PriceHistories.Spike(month, 16, 50) && !PriceHistories.Spike(month, 15, 50) && !PriceHistories.Spike(month, 16, 0) && !PriceHistories.Spike(null, 16, 50)
			&& !PriceHistories.Spike(few, 100, 50) && PriceHistories.Spike(month, 1000, 50));

		// Selling: listed at the week's floor, never followed down a dip.
		var dip = new Seller.Offer(1, "Game", "Card", 5, 4, 2, "753-Card");
		(Seller.Offer? lifted, _) = SetSale.HistoryFloor(dip, default, h, 80);
		(Seller.Offer? fine, _) = SetSale.HistoryFloor(dip with { LowestCents = 9, BuyerCents = 8 }, default, h, 80);
		(Seller.Offer? apart, GamerFarm.Core.Said why) = SetSale.HistoryFloor(dip with { LowestCents = 2, BuyerCents = 3 }, default, h, 80);
		(Seller.Offer? none, _) = SetSale.HistoryFloor(dip, default, null, 80);
		Check("selling: a card in a dip (cheapest 0.05) is listed at 80% of its week's 0.08 - 0.07 - not followed down; already over it, as priced",
			(lifted is { BuyerCents: >= 6 and <= 7 } l) && (l.YouGetCents == Seller.ReceiveFor(7)) && (fine == dip with { LowestCents = 9, BuyerCents = 8 }), $"{lifted} {fine}");
		Check("selling: a week's price over 3 times today's cheapest contradicts it - kept; with no history, as priced",
			(apart == null) && why.English.Contains("7 days", StringComparison.Ordinal) && (none == dip), $"{apart} {why.English}");
	}

	// ── the market's side: the order book's buy side, the open orders' remaining, placing and asking ─────────────────
	private static async Task MarketAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		var book = CardMarket.ParseBook("{\"data\":{\"success\":true,\"data\":{\"amtMaxBuyOrder\":4,\"amtMinSellOrder\":5,\"eCurrency\":20,\"cSellOrders\":10,\"rgCompactBuyOrders\":[4,3805,3,21143],\"rgCompactSellOrders\":[5,10]}}}");
		var bookOnly = CardMarket.ParseBook("{\"data\":{\"success\":true,\"data\":{\"amtMinSellOrder\":9,\"eCurrency\":20,\"cSellOrders\":3,\"rgCompactBuyOrders\":[6,2,7,1],\"rgCompactSellOrders\":[9,3]}}}");
		var noBids = CardMarket.ParseBook("{\"data\":{\"success\":true,\"data\":{\"amtMinSellOrder\":9,\"eCurrency\":20,\"cSellOrders\":3,\"rgCompactSellOrders\":[9,3]}}}");
		Check("order book: the highest buy order is read - amtMaxBuyOrder, or the dearest of the buy side; 0 when there's none",
			(book is { HighestBid: 4, Lowest: 5 }) && (bookOnly is { HighestBid: 7 }) && (noBids is { HighestBid: 0 }), $"{book?.HighestBid} {bookOnly?.HighestBid}");

		var orders = SteamCardMarket.ParseOpenOrders("{\"data\":{\"eResult\":1,\"bMore\":false,\"rgBuyOrders\":[{\"order\":{\"buy_orderid\":\"77\",\"price\":\"9\",\"quantity\":\"2\",\"quantity_remaining\":\"1\",\"wallet_currency\":\"20\"},\"description\":{\"appid\":753,\"market_hash_name\":\"753-Card\"}},"
			+ "{\"order\":{\"buy_orderid\":\"78\",\"price\":\"5\",\"quantity\":\"1\"},\"description\":{\"appid\":753,\"market_hash_name\":\"753-Other\"}}]}}");
		Check("open buy orders: what's still to buy and the currency are read when said (-1 and 0 when not); what each can still spend",
			orders is { Orders: [{ Id: "77", Remaining: 1, Currency: 20, Holds: 9 }, { Id: "78", Remaining: -1, Currency: 0, Holds: 5 }] }, orders == null ? "null" : string.Join(";", orders.Value.Orders));

		Check("buy status: a filled order's quantity_remaining is read; an old finished one (eResult 8) is told apart",
			(SteamCardMarket.ReadNewStatus("{\"data\":{\"eResult\":1,\"active\":false,\"purchased\":true,\"quantity_remaining\":0,\"cPurchases\":1,\"amtSpent\":9}}") is { Filled: true, Remaining: 0, Active: 0, Paid: 9 })
			&& (SteamCardMarket.ReadNewStatus("{\"data\":{\"eResult\":1,\"active\":true,\"purchased\":false}}") is { Active: 1, Remaining: -1 })
			&& SteamCardMarket.ReadFinished("{\"data\":{\"eResult\":8}}") && !SteamCardMarket.ReadFinished("{\"data\":{\"eResult\":1}}") && !SteamCardMarket.ReadFinished(null));

		var wallet = new CardMarket.Wallet(1000, 20, false, 0);
		var order = new BuyOrder(753, "753-Card", 9, 1, wallet);
		static WebSession.ActionAnswer Ans(string? body, int status = 200, bool signIn = false, bool sent = true) => new(body, status, signIn, sent);
		const string Placed = """{"data":{"eResult":1,"buy_orderid":"5001"}}""";
		const string StillOpen = """{"data":{"eResult":1,"active":true,"purchased":false}}""";
		const string Filled = """{"data":{"eResult":1,"active":false,"purchased":true,"quantity_remaining":0,"cPurchases":1,"amtSpent":10}}""";

		async Task<(BuyAnswer Answer, ActionMarketWeb Web, List<string> Ids)> Place(Action<ActionMarketWeb> setup) {
			var web = new ActionMarketWeb();
			setup(web);
			List<string> ids = [];
			var bot = new Bot("pb-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig());
			BuyAnswer answer = await new SteamCardMarket(bot, web).PlaceBidAsync(order, ids.Add, CancellationToken.None);
			await bot.DisposeAsync();
			return (answer, web, ids);
		}

		var open = await Place(w => { w.Actions.Enqueue(Ans(Placed)); w.NewStatus.Enqueue(StillOpen); });
		Check("patient order: placed and still open - Open with its id, noted at once, and never taken back",
			(open.Answer is { Result: BuyResult.Open, Order: "5001" }) && open.Ids.SequenceEqual(["5001"]) && !open.Web.Bodies.Any(static b => b.Contains("CancelBuyOrder", StringComparison.Ordinal))
			&& !open.Web.Inner.Calls.Any(static c => c.StartsWith("cancel", StringComparison.Ordinal)), $"{open.Answer} {string.Join(",", open.Web.All)}");
		var filled = await Place(w => { w.Actions.Enqueue(Ans(Placed)); w.NewStatus.Enqueue(Filled); });
		Check("patient order: filled at once - bought, at what Steam says it spent", filled.Answer is { Result: BuyResult.Bought, Paid: 10, Order: "5001" }, $"{filled.Answer}");
		var silent = await Place(w => { w.Actions.Enqueue(Ans(Placed)); w.NewStatus.Enqueue("""{"data":{"eResult":1,"purchased":false}}"""); });
		Check("patient order: placed and nobody says open or closed - still taken as open (asked again at the next round), never as nothing",
			silent.Answer is { Result: BuyResult.Open, Order: "5001" }, $"{silent.Answer}");
		var limit = await Place(w => w.Actions.Enqueue(Ans("""{"data":{"eResult":25}}""")));
		var dup = await Place(w => w.Actions.Enqueue(Ans("""{"data":{"eResult":29}}""")));
		Check("patient order: over Steam's open-order limit (25) and one already open (29) are refused, nothing placed",
			(limit.Answer is { Result: BuyResult.Refused, Message: SteamCardMarket.OverOrderLimit }) && (dup.Answer is { Result: BuyResult.Refused, Leftover: true }) && limit.Ids.Count == 0, $"{limit.Answer} {dup.Answer}");
		var unclear = await Place(w => w.Actions.Enqueue(Ans(null, 500)));
		var signIn = await Place(w => w.Actions.Enqueue(Ans(null, 302, signIn: true)));
		var phone = await Place(w => w.Actions.Enqueue(Ans("""{"data":{"eResult":22,"confirmation_id":"900"}}""")));
		Check("patient order: a 500 may have gone in (unsure, counted); sent to sign in is nothing sent; wanting the phone with no authenticator places nothing",
			(unclear.Answer is { Result: BuyResult.Unsure, Paid: 10 }) && (signIn.Answer is { Result: BuyResult.NotSent, Paid: 0 }) && (phone.Answer is { Result: BuyResult.Waiting, Paid: 0 })
			&& (unclear.Web.Bodies.Count == 1) && (unclear.Web.Inner.Calls.Count == 0), $"{unclear.Answer} {signIn.Answer} {phone.Answer}");

		async Task<SteamCardMarket.OrderStatus?> Status(Action<ActionMarketWeb> setup) {
			var web = new ActionMarketWeb();
			setup(web);
			var bot = new Bot("ps-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig());
			var s = await new SteamCardMarket(bot, web).BidStatusAsync("5001", "753-Card", CancellationToken.None);
			await bot.DisposeAsync();
			return s;
		}

		var sOpen = await Status(w => w.NewStatus.Enqueue(StillOpen));
		var sFilled = await Status(w => w.NewStatus.Enqueue(Filled));
		var sOld = await Status(w => w.NewStatus.Enqueue("""{"data":{"eResult":8}}"""));
		var sNone = await Status(w => w.NewStatus.Enqueue(null));
		var sOldAddr = await Status(w => { w.NewStatus.Enqueue("""{"data":{"eResult":8}}"""); w.Inner.Statuses.Enqueue("{\"success\":1,\"active\":0,\"purchased\":0,\"purchases\":[]}"); });
		Check("patient status: open, filled, an old finished one (closed, what it bought not said), no answer (null) - and the old address's plain answer wins over eResult 8",
			(sOpen is { Active: 1 }) && (sFilled is { Filled: true, Paid: 10 }) && (sOld is { Active: 0, Bought: -1, Gone: false, Filled: false }) && (sNone == null) && (sOldAddr is { Gone: true }),
			$"{sOpen} {sFilled} {sOld} {sNone} {sOldAddr}");

		// The history through the account's session, paced like a card's price.
		PriceHistories.Reset();
		var hweb = new HistoryWeb(HistoryJson(DateTime.UtcNow, "CDN$ ", (1, 0.1, "9")));
		var hbot = new Bot("ph-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig());
		var hm = new SteamCardMarket(hbot, hweb);
		PriceHistory? r1 = await hm.HistoryAsync("753-Card", 20, CancellationToken.None);
		PriceHistory? r2 = await hm.HistoryAsync("753-Card", 20, CancellationToken.None);
		await hbot.DisposeAsync();
		Check("price history: read through the account's own session from /market/pricehistory/, once for a few hours",
			(r1 != null) && ReferenceEquals(r1, r2) && (hweb.Urls.Count == 1) && hweb.Urls[0].Contains("/market/pricehistory/?appid=753&market_hash_name=753-Card", StringComparison.Ordinal),
			string.Join(",", hweb.Urls));
		PriceHistories.Reset();

		// The bid's own maths.
		Check("patient bid: the higher of 10% under the cheapest and a cent over the highest buy order - never over the cheapest, never under 0.03",
			(CardBuyer.BidPrice(20, 0, 10) == 18) && (CardBuyer.BidPrice(20, 18, 10) == 19) && (CardBuyer.BidPrice(20, 25, 10) == 20) && (CardBuyer.BidPrice(20, 19, 10) == 20)
			&& (CardBuyer.BidPrice(3, 0, 50) == 3) && (CardBuyer.BidPrice(0, 5, 10) == 0) && (CardBuyer.BidPrice(100, 0, 99) == 50));
		Check("patient bid: a day's step is a cent, or 2% on dearer cards; moved up it never passes the cap",
			(CardBuyer.RaiseStep(10) == 1) && (CardBuyer.RaiseStep(200) == 4) && (CardBuyer.RaisedPrice(18, 20, 0, 10, 20) == 19) && (CardBuyer.RaisedPrice(19, 20, 0, 10, 19) == 19)
			&& (CardBuyer.RaisedPrice(10, 30, 0, 10, 30) == 27) && (CardBuyer.RaisedPrice(18, 20, 22, 10, 20) == 20));
		var ours = new BuyLedger.Bid("k", 1, "753-A", 9, 1, 20, DateTime.UtcNow, Order: "5");
		var notListed = new BuyLedger.Bid("k2", 1, "753-B", 4, 1, 20, DateTime.UtcNow);
		Check("patient bid: Steam's limit counts every open order (the owner's too) and ours not on its list yet, under 9.5 times the wallet",
			CardBuyer.SteamOrderRoom(100, [new OpenBuyOrder("5", "753-A", 10, 1), new OpenBuyOrder("6", "753-Z", 300, 2, 1)], [ours, notListed]) == 950 - 10 - 300 - 5,
			CardBuyer.SteamOrderRoom(100, [new OpenBuyOrder("5", "753-A", 10, 1), new OpenBuyOrder("6", "753-Z", 300, 2, 1)], [ours, notListed]).ToString(System.Globalization.CultureInfo.InvariantCulture));
	}

	// ── buying cards with patient orders: every state, against a fake market ──────────────────────────────────────────
	private static async Task BuyerAsync(Action<string, bool, string> check, List<Bot> bots, DateTime now) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		Bot NewBot(GamerFarm.Config.BotConfig? cfg = null) {
			var b = new Bot("pt-" + Guid.NewGuid().ToString("N")[..8], cfg ?? Cfg());
			bots.Add(b);
			return b;
		}

		static GamerFarm.Config.BotConfig Cfg(int mode = 1) => new() {
			CraftBadges = true, BuyFullSets = false, BuyDailyLimit = 5f, BuyWeeklyLimit = 20f, BuyMaxLevelPrice = 5f, BuyOrderMode = mode, BuyPatientUnderPct = 10,
			BuyPatientDays = 3, BuyPatientMaxOrders = 10, BuyPatientRaise = true, BuySpikePct = 50
		};

		CardBuyer Buyer(Bot b, ICardMarket m) {
			Switches.Set(b, Switches.Buy, true);
			return new CardBuyer(b, m, SwapCost.None, FakeCardMarket.Clock) { ProofWait = static () => TimeSpan.Zero, SendGap = static () => TimeSpan.Zero, ProofGap = TimeSpan.Zero };
		}

		// Game 6100: 2 of 5 cards held - 3 missing, each 0.20 with a buy order at 0.15 on the book.
		BidMarket Market() {
			var m = new BidMarket(new FakeCardMarket { Wallet = new(1000, 20, false, 0) });
			string[] cards = ["6100-a", "6100-b", "6100-c", "6100-d", "6100-e"];
			m.Inner.Sets[6100] = new(6100, "Patience", cards, cards.ToDictionary(static c => c, static _ => 20));
			m.Inner.Held[6100] = new() { ["6100-a"] = 1, ["6100-b"] = 1 };

			foreach (string c in cards.Skip(2)) {
				m.Inner.Books[c] = new CardMarket.Book(20, 20, 10, [(20, 10)], 15);
			}

			return m;
		}

		// ── instant stays as it was: nothing patient happens for an account that didn't choose it
		var im = Market();
		var ib = NewBot(Cfg(mode: 0));
		var ir = await Buyer(ib, im).LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		Check("instant (the default): the cards are bought at once, at the cheapest price - no patient order placed, none on the list",
			(new GamerFarm.Config.BotConfig().BuyOrderMode == 0) && (im.Inner.Bought.Count == 3) && (im.Placed.Count == 0) && (BuyLedger.Of(ib.Name).Bids.Count == 0)
			&& im.Inner.Bought.All(static x => x.Price == 20), $"{ir.Problem} · {im.Inner.Bought.Count} bought, {im.Placed.Count} bids");

		// ── patient: a bid for each missing card, 10% under the cheapest (18) - over the highest buy order (15) + 1
		var pm = Market();
		var pb = NewBot();
		var pbuyer = Buyer(pb, pm);
		var pr = await pbuyer.LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		var bids = pbuyer.Ledger.Bids;
		Check("patient: one buy order a missing card at 0.18 (10% under 0.20, over the 0.15 buy order) - nothing bought at once, every order written down with its id",
			(pm.Placed.Count == 3) && pm.Placed.All(static o => o.Price == 18) && (pm.Inner.Bought.Count == 0) && (bids.Count == 3) && bids.All(static b => b.Order != null && b.Price == 18 && b.Instant == 20)
			&& (pr.Placed.Count == 3), $"{pr.Problem} · {string.Join(";", bids)}");
		pm.Open = [.. bids.Select(static b => new OpenBuyOrder(b.Order!, b.Card, b.Price, 1, 1, 20))];
		Check("patient: the open orders' money counts against today's and this week's limits while they're open",
			(pbuyer.Ledger.HeldInBids == 54) && (pbuyer.Ledger.SpentSince(DateTime.UtcNow.AddDays(-1)) == 54) && (pbuyer.Ledger.SpentSince(DateTime.UtcNow.AddDays(-7)) == 54));
		string state = GamerFarm.Commands.BuyingState(pb);
		Check("patient: 'buy' lists the open orders - how many, what they hold, each card, its bid and when it's taken back",
			state.Contains("3 patient buy order(s) open, holding 0.54", StringComparison.Ordinal) && state.Contains("6100-c".Split('-')[1] + " (", StringComparison.Ordinal)
			&& state.Contains("bid 0.18", StringComparison.Ordinal) && state.Contains("taken back in 3.0 day(s)", StringComparison.Ordinal), state);
		var again = await pbuyer.LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		Check("patient: the next look places nothing more for those cards - the set waits for its orders",
			(pm.Placed.Count == 3) && (pbuyer.Ledger.Bids.Count == 3), $"{again.Problem} · {string.Join("; ", again.Plan?.Notes ?? [])}");

		// ── after a restart: read back from the file, found on Steam's list - nothing lost, nothing doubled
		BuyLedger.ForgetLoaded();
		var restarted = Buyer(pb, pm);
		await restarted.BidRoundAsync(CancellationToken.None);
		Check("patient, restart: the orders come back from the saved list, Steam's list shows them open - nothing asked, nothing placed again",
			(restarted.Ledger.Bids.Count == 3) && (pm.Placed.Count == 3) && (pm.StatusAsks.Count == 0) && (pm.Inner.Checked.Count == 0), string.Join(";", restarted.Ledger.Bids));

		// ── the price history guard: a spike over the month's price isn't bought
		var sm = Market();
		var month = new PriceHistory("x", 20, [new(DateTime.UtcNow.AddDays(-10), 10, 40)], DateTime.UtcNow);
		foreach (string c in new[] { "6100-c", "6100-d", "6100-e" }) {
			sm.Histories[c] = month;
		}
		var sb = NewBot(Cfg(mode: 0));
		var sr = await Buyer(sb, sm).LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		Check("spike: cards at 0.20 that sold for 0.10 over the month aren't bought - the set waits, said in plain words",
			(sm.Inner.Bought.Count == 0) && (sm.Placed.Count == 0) && sr.Problem.Contains("30-day price", StringComparison.Ordinal), sr.Problem);
		var sb2 = NewBot(Cfg(mode: 0));
		sb2.Cfg.BuySpikePct = 0;
		var sm2 = Market();
		foreach (string c in new[] { "6100-c", "6100-d", "6100-e" }) {
			sm2.Histories[c] = month;
		}
		await Buyer(sb2, sm2).LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		var sm3 = Market();
		var sr3 = await Buyer(NewBot(Cfg(mode: 0)), sm3).LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		Check("spike: off at 0 it buys; with no history to tell by it buys as before (the price limits still hold)",
			(sm2.Inner.Bought.Count == 3) && (sm3.Inner.Bought.Count == 3), $"{sm2.Inner.Bought.Count} {sm3.Inner.Bought.Count} {sr3.Problem}");

		// ── room: the day's limit, the wallet, Steam's open-order limit, the most open at once, a card already on order
		var dm = Market();
		var db = NewBot(Cfg());
		db.Cfg.BuyDailyLimit = 0.50f;
		var dr = await Buyer(db, dm).LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		Check("patient, limits: 3 bids at 0.18 (0.54) don't fit a 0.50 day - none placed, the set never half bid",
			(dm.Placed.Count == 0) && (BuyLedger.Of(db.Name).Bids.Count == 0), dr.Problem);
		// 1.00 in the wallet, 0.50 already held by an open order for another game: 3 more bids at 0.18 would come to more.
		var wm = Market();
		wm.Inner.Wallet = new(100, 20, false, 0);
		var wb = NewBot();
		var wbuyer = Buyer(wb, wm);
		wbuyer.Ledger.AddBid(new BuyLedger.Bid("held", 9999, "9999-x", 50, 0, 20, DateTime.UtcNow, "x1", Raised: DateTime.UtcNow));
		wm.Open = [new OpenBuyOrder("x1", "9999-x", 50, 1, 1, 20)];
		var wr = await wbuyer.LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		var tm = Market();
		tm.Open = [new OpenBuyOrder("900", "753-Owner", 9_500, 1)];
		var tr = await Buyer(NewBot(), tm).LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		Check("patient, money: not more in open orders than the wallet holds; nor over Steam's limit (about 10 times the wallet) with the owner's own orders counted",
			(wm.Placed.Count == 0) && wr.Problem.Contains("more than the wallet holds", StringComparison.Ordinal) && (tm.Placed.Count == 0)
			&& tr.Problem.Contains("Steam's limit", StringComparison.Ordinal), $"{wr.Problem} · {tr.Problem}");
		var mm = Market();
		var mb = NewBot();
		mb.Cfg.BuyPatientMaxOrders = 2;
		var mr = await Buyer(mb, mm).LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		var om = Market();
		om.Open = [new OpenBuyOrder("901", "6100-d", 12, 1)];
		var orr = await Buyer(NewBot(), om).LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		var um = Market();
		um.Open = null;
		var ur = await Buyer(NewBot(), um).LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		Check("patient, open orders: never over the most open at once; a card with a buy order already open (yours) waits; Steam's list unreadable places nothing",
			(mm.Placed.Count == 0) && mr.Problem.Contains("most open at once", StringComparison.Ordinal) && (om.Placed.Count == 0) && orr.Problem.Contains("already open", StringComparison.Ordinal)
			&& (um.Placed.Count == 0) && ur.Problem.Contains("couldn't be read", StringComparison.Ordinal), $"{mr.Problem} · {orr.Problem} · {ur.Problem}");

		// ── placing: needs the phone, unsure, refused, the sign-in lost
		var qm = Market();
		qm.PlaceAnswers.Enqueue(new BuyAnswer(BuyResult.Waiting, 0, "", null, "900"));
		var qb = NewBot();
		var qr = await Buyer(qb, qm).LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		Check("patient, phone: Steam wants each order confirmed and there's no authenticator here - nothing placed or counted, said plainly",
			(BuyLedger.Of(qb.Name).Bids.Count == 0) && (BuyLedger.Of(qb.Name).SpentSince(DateTime.MinValue) == 0) && qr.Lasting && qr.Problem.Contains("authenticator", StringComparison.Ordinal), qr.Problem);
		var xm = Market();
		xm.PlaceAnswers.Enqueue(new BuyAnswer(BuyResult.Unsure, 19, "timed out"));
		var xb = NewBot();
		var xr = await Buyer(xb, xm).LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		var xBids = BuyLedger.Of(xb.Name).Bids;
		Check("patient, unsure: an order that may have gone in stays on the list with no id, counted - nothing more placed this look",
			xBids is [{ Order: null, Price: 18 }] && (xm.Placed.Count == 1) && (BuyLedger.Of(xb.Name).SpentSince(DateTime.MinValue) == 18), $"{xr.Problem} · {string.Join(";", xBids)}");
		var nm = Market();
		nm.PlaceAnswers.Enqueue(new BuyAnswer(BuyResult.NotSent, 0, "signed out"));
		var nb = NewBot();
		await Buyer(nb, nm).LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		var rm = Market();
		rm.PlaceAnswers.Enqueue(new BuyAnswer(BuyResult.Refused, 0, SteamCardMarket.OverOrderLimit));
		var rb = NewBot();
		var rr = await Buyer(rb, rm).LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		Check("patient: the sign-in lost (not sent) or Steam's limit (refused) - off the list, nothing counted, no more placed",
			(BuyLedger.Of(nb.Name).Bids.Count == 0) && (nm.Placed.Count == 1) && (BuyLedger.Of(nb.Name).SpentSince(DateTime.MinValue) == 0)
			&& (BuyLedger.Of(rb.Name).Bids.Count == 0) && (rm.Placed.Count == 1) && rr.Problem.Contains("limit", StringComparison.Ordinal), rr.Problem);
		var fm = Market();
		fm.PlaceAnswers.Enqueue(new BuyAnswer(BuyResult.Bought, 19, "", "777"));
		var fb = NewBot();
		var fr = await Buyer(fb, fm).LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		Check("patient: an order filled at once is a purchase like any - on the list at what it paid, not an open order",
			(fr.Bought.Count == 1) && BuyLedger.Of(fb.Name).All.Any(static e => e is { Pending: false, Order: "777", Cents: 19 }) && (BuyLedger.Of(fb.Name).Bids.Count == 2), string.Join(";", BuyLedger.Of(fb.Name).All));

		// ── the rounds: every state an open order can be in
		BidMarket Round(out Bot bot, out CardBuyer buyer, params BuyLedger.Bid[] seed) {
			var m = Market();
			bot = NewBot();
			buyer = Buyer(bot, m);
			foreach (BuyLedger.Bid b in seed) {
				buyer.Ledger.AddBid(b);
			}
			m.Open = [];
			return m;
		}

		BuyLedger.Bid Seed(string key, string card, string? order, double daysAgo = 0.5, int quantity = 1, double sentAgo = -1) =>
			new(key, 6100, card, 18, 0, 20, DateTime.UtcNow.AddDays(-daysAgo), order, quantity, Instant: 20, Before: ["1"],
				Sent: DateTime.UtcNow.AddDays(-(sentAgo >= 0 ? sentAgo : daysAgo)), Raised: DateTime.UtcNow.AddDays(-Math.Min(daysAgo, 0.5)));

		// Filled while offline.
		var r1 = Round(out _, out var b1, Seed("f", "6100-c", "11"));
		r1.Statuses["11"] = new SteamCardMarket.OrderStatus(0, 1, 18, 0);
		await b1.BidRoundAsync(CancellationToken.None);
		Check("round: filled while gamer.farm was off - gone from Steam's list, asked, and on the list as bought at what it paid; the order is off",
			(b1.Ledger.Bids.Count == 0) && b1.Ledger.All is [{ Pending: false, Order: "11", Cents: 18, Card: "6100-c" }], string.Join(";", b1.Ledger.All));

		// Cancelled on Steam's side.
		var r2 = Round(out _, out var b2, Seed("g", "6100-c", "12"));
		r2.Statuses["12"] = new SteamCardMarket.OrderStatus(0, 0, 0);
		await b2.BidRoundAsync(CancellationToken.None);
		Check("round: cancelled on Steam (closed, nothing bought) - off the list, nothing spent",
			(b2.Ledger.Bids.Count == 0) && (b2.Ledger.All.Count == 0) && (b2.Ledger.SpentSince(DateTime.MinValue) == 0));

		// Partly filled: an order of 2, one bought.
		var r3 = Round(out _, out var b3, Seed("p", "6100-c", "13", quantity: 2));
		r3.Open = [new OpenBuyOrder("13", "6100-c", 18, 2, 1, 20)];
		r3.Statuses["13"] = new SteamCardMarket.OrderStatus(1, 1, 18, 1);
		await b3.BidRoundAsync(CancellationToken.None);
		var b3Bids = b3.Ledger.Bids;
		Check("round: partly filled - the card bought is on the list, the order stays open for the rest, its money counted once",
			b3Bids is [{ Filled: 1, Left: 1 }] && b3.Ledger.All is [{ Pending: false, Cents: 18 }] && (b3.Ledger.SpentSince(DateTime.MinValue) == 36), $"{string.Join(";", b3Bids)} {string.Join(";", b3.Ledger.All)}");

		// An old finished one: eResult 8.
		var r4 = Round(out _, out var b4, Seed("o", "6100-c", "14"));
		r4.Statuses["14"] = new SteamCardMarket.OrderStatus(0, -1, 0);
		await b4.BidRoundAsync(CancellationToken.None);
		Check("round: an old order Steam says finished without saying what it bought - counted as a purchase not known yet (with what was held, for the inventory to prove)",
			(b4.Ledger.Bids.Count == 0) && b4.Ledger.All is [{ Pending: true, Order: "14", Cents: 18, Before: ["1"] }], string.Join(";", b4.Ledger.All));

		// No answer: gone from a list read whole - counted; the list unreadable - kept.
		var r5 = Round(out _, out var b5, Seed("n", "6100-c", "15"));
		await b5.BidRoundAsync(CancellationToken.None);
		var r6 = Round(out _, out var b6, Seed("m", "6100-c", "16"));
		r6.Open = null;
		await b6.BidRoundAsync(CancellationToken.None);
		Check("round: no answer and gone from Steam's list - counted, never dropped; no answer and the list unreadable (signed out) - kept as it is",
			(b5.Ledger.Bids.Count == 0) && b5.Ledger.All is [{ Pending: true, Order: "15" }] && b6.Ledger.Bids is [{ Order: "16" }] && (b6.Ledger.All.Count == 0),
			$"{string.Join(";", b5.Ledger.All)} / {string.Join(";", b6.Ledger.Bids)}");

		// No id back: found on Steam's list by card and price (never doubled); not there a while on - counted.
		var r7 = Round(out _, out var b7, Seed("i", "6100-c", null, sentAgo: 0.001));
		r7.Open = [new OpenBuyOrder("17", "6100-c", 18, 1, 1, 20)];
		await b7.BidRoundAsync(CancellationToken.None);
		var r8 = Round(out _, out var b8, Seed("j", "6100-c", null, sentAgo: 0.1));
		await b8.BidRoundAsync(CancellationToken.None);
		var r9 = Round(out _, out var b9, Seed("q", "6100-c", null, sentAgo: 0.001));
		await b9.BidRoundAsync(CancellationToken.None);
		Check("round: an order whose id never came back is found on Steam's list by its card and price; not there after 15 minutes it's counted; just sent, it waits",
			b7.Ledger.Bids is [{ Order: "17" }] && (b8.Ledger.Bids.Count == 0) && b8.Ledger.All is [{ Pending: true, Order: null, Before: ["1"] }] && b9.Ledger.Bids is [{ Order: null }]
			&& (r7.Placed.Count + r8.Placed.Count + r9.Placed.Count == 0), $"{string.Join(";", b7.Ledger.Bids)} / {string.Join(";", b8.Ledger.All)}");

		// Its days are up: taken back.
		var r10 = Round(out _, out var b10, Seed("d", "6100-c", "20", daysAgo: 3.2), Seed("e", "6100-d", "21", daysAgo: 3.5));
		r10.Open = [new OpenBuyOrder("20", "6100-c", 18, 1, 1, 20), new OpenBuyOrder("21", "6100-d", 18, 1, 1, 20)];
		r10.Inner.Checks["20"] = new BuyAnswer(BuyResult.Gone, 0, "", "20");
		r10.Inner.Checks["21"] = new BuyAnswer(BuyResult.Bought, 18, "", "21");
		await b10.BidRoundAsync(CancellationToken.None);
		Check("round: 3 days on, taken back - nothing bought is off the list; filled just before is bought",
			r10.Inner.Checked.Order().SequenceEqual(["20", "21"]) && (b10.Ledger.Bids.Count == 0) && b10.Ledger.All is [{ Pending: false, Order: "21", Cents: 18 }], string.Join(";", b10.Ledger.All));
		var r11 = Round(out _, out var b11, Seed("u", "6100-c", "22", daysAgo: 4));
		r11.Open = [new OpenBuyOrder("22", "6100-c", 18, 1, 1, 20)];
		await b11.BidRoundAsync(CancellationToken.None);
		Check("round: taken back but Steam didn't say - counted, and the usual sweep keeps asking", b11.Ledger.All is [{ Pending: true, Order: "22" }] && (b11.Ledger.Bids.Count == 0),
			string.Join(";", b11.Ledger.All));

		// A day on: moved up a step.
		var r12 = Round(out _, out var b12, Seed("r", "6100-c", "30", daysAgo: 1.2) with { Raised = null });
		r12.Open = [new OpenBuyOrder("30", "6100-c", 18, 1, 1, 20)];
		r12.Inner.Checks["30"] = new BuyAnswer(BuyResult.Gone, 0, "", "30");
		DateTime placedAt = b12.Ledger.Bids[0].Placed;
		await b12.BidRoundAsync(CancellationToken.None);
		var raised = b12.Ledger.Bids;
		Check("round: a day on, the old order is taken back first and a new one placed a step up (0.19) - keeping when the first went in",
			r12.Inner.Checked.SequenceEqual(["30"]) && r12.Placed is [{ Price: 19 }] && raised is [{ Price: 19, Steps: 1 }] && (raised[0].Placed == placedAt) && (raised[0].Order != "30"),
			string.Join(";", raised));
		var r13 = Round(out _, out var b13, Seed("s", "6100-c", "31", daysAgo: 1.2) with { Raised = null, Price = 20 });
		r13.Open = [new OpenBuyOrder("31", "6100-c", 20, 1, 1, 20)];
		await b13.BidRoundAsync(CancellationToken.None);
		var r14 = Round(out _, out var b14, Seed("t", "6100-c", "32", daysAgo: 1.2) with { Raised = null });
		r14.Open = [new OpenBuyOrder("32", "6100-c", 18, 1, 1, 20)];
		r14.Inner.Books.Remove("6100-c");
		await b14.BidRoundAsync(CancellationToken.None);
		var b15Bot = NewBot();
		b15Bot.Cfg.BuyPatientRaise = false;
		var r15 = Market();
		var b15 = Buyer(b15Bot, r15);
		b15.Ledger.AddBid(Seed("v", "6100-c", "33", daysAgo: 1.2) with { Raised = null });
		r15.Open = [new OpenBuyOrder("33", "6100-c", 18, 1, 1, 20)];
		await b15.BidRoundAsync(CancellationToken.None);
		Check("round: never moved past the cheapest listing / what it cost when placed; the card gone from the market leaves it as it is; moving up off - stays",
			(r13.Inner.Checked.Count == 0) && (r13.Placed.Count == 0) && b13.Ledger.Bids is [{ Price: 20, Order: "31" }]
			&& (r14.Inner.Checked.Count == 0) && b14.Ledger.Bids is [{ Price: 18, Order: "32" }]
			&& (r15.Inner.Checked.Count == 0) && b15.Ledger.Bids is [{ Price: 18, Order: "33" }], $"{string.Join(";", b13.Ledger.Bids)} / {string.Join(";", b14.Ledger.Bids)}");
		var r16 = Round(out _, out var b16, Seed("w", "6100-c", "34", daysAgo: 1.2) with { Raised = null });
		r16.Open = [new OpenBuyOrder("34", "6100-c", 18, 1, 1, 20)];
		r16.Inner.Checks["34"] = new BuyAnswer(BuyResult.Bought, 18, "", "34");
		await b16.BidRoundAsync(CancellationToken.None);
		Check("round: filled just as it was being moved up - bought, nothing new placed", (r16.Placed.Count == 0) && (b16.Ledger.Bids.Count == 0) && b16.Ledger.All is [{ Pending: false, Order: "34" }],
			string.Join(";", b16.Ledger.All));

		// Currency changed, buying turned off, "How to buy" back to instant: taken back.
		var r17 = Round(out _, out var b17, Seed("x", "6100-c", "40"));
		r17.Open = [new OpenBuyOrder("40", "6100-c", 18, 1, 1, 20)];
		r17.Inner.Wallet = new(1000, 3, false, 0);
		r17.Inner.Checks["40"] = new BuyAnswer(BuyResult.Gone, 0, "", "40");
		await b17.BidRoundAsync(CancellationToken.None);
		var r18 = Round(out var bot18, out var b18, Seed("y", "6100-c", "41"));
		r18.Open = [new OpenBuyOrder("41", "6100-c", 18, 1, 1, 20)];
		r18.Inner.Checks["41"] = new BuyAnswer(BuyResult.Gone, 0, "", "41");
		Switches.Set(bot18, Switches.Buy, false);
		await b18.BidRoundAsync(CancellationToken.None);
		var r19 = Round(out var bot19, out var b19, Seed("z", "6100-c", "42"));
		r19.Open = [new OpenBuyOrder("42", "6100-c", 18, 1, 1, 20)];
		r19.Inner.Checks["42"] = new BuyAnswer(BuyResult.Gone, 0, "", "42");
		bot19.Cfg.BuyOrderMode = 0;
		await b19.BidRoundAsync(CancellationToken.None);
		Check("round: the wallet's currency changed, buying turned off, or back to instant - open orders are taken back",
			r17.Inner.Checked.SequenceEqual(["40"]) && (b17.Ledger.Bids.Count == 0) && r18.Inner.Checked.SequenceEqual(["41"]) && (b18.Ledger.Bids.Count == 0)
			&& r19.Inner.Checked.SequenceEqual(["42"]) && (b19.Ledger.Bids.Count == 0), $"{string.Join(",", r17.Inner.Checked)} {string.Join(",", r18.Inner.Checked)} {string.Join(",", r19.Inner.Checked)}");

		await ReviewAsync(check, bots, Market, Buyer, NewBot, Seed);

		// The plan leaves a card with an open order alone, and the source says where the round runs.
		string src = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "CardBuyer.cs"));
		Check("patient: rounds run between looks, at every look's sweep, and when buying is off; a leftover order is never one of ours",
			src.Contains("BidsDue(DateTime.UtcNow)", StringComparison.Ordinal) && src.Contains("await BidsLockedAsync(ct, result)", StringComparison.Ordinal)
			&& src.Contains("Concat(Ledger.Bids.Select(static b => b.Order))", StringComparison.Ordinal));
	}
}

/// <summary>2.3.0 review fixes: all or nothing, Steam's list not read, no-id matching, the history cache and signs, history reads and the hourly cap.</summary>
static partial class PatientBuyChecks {
	private static async Task ReviewAsync(Action<string, bool, string> check, List<Bot> bots, Func<BidMarket> market, Func<Bot, ICardMarket, CardBuyer> buyer,
		Func<GamerFarm.Config.BotConfig?, Bot> newBot, Func<string, string, string?, double, int, double, BuyLedger.Bid> seed) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		DateTime now = DateTime.UtcNow;

		// ── 1: all or nothing - a 5-card set, a buy order at a cent under the cheapest on each card, a tight day
		BidMarket Five() {
			var m = new BidMarket(new FakeCardMarket { Wallet = new(1000, 20, false, 0) });
			// A 6-card set with one held: 5 missing.
			string[] cards = ["6200-a", "6200-b", "6200-c", "6200-d", "6200-e", "6200-f"];
			m.Inner.Sets[6200] = new(6200, "Five", cards, cards.ToDictionary(static c => c, static _ => 20));
			m.Inner.Held[6200] = new() { ["6200-f"] = 1 };
			foreach (string c in cards.Take(5)) {
				m.Inner.Books[c] = new CardMarket.Book(20, 20, 10, [(20, 10)], 19);
			}
			return m;
		}

		GamerFarm.Config.BotConfig Tight() => new() {
			CraftBadges = true, BuyFullSets = false, BuyDailyLimit = 1.00f, BuyWeeklyLimit = 20f, BuyMaxLevelPrice = 5f, BuyOrderMode = 1, BuyPatientUnderPct = 10,
			BuyPatientDays = 3, BuyPatientMaxOrders = 10, BuySpikePct = 0
		};

		var all = Five();
		var allBot = newBot(Tight());
		var allBuyer = buyer(allBot, all);
		var allR = await allBuyer.LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		var some = Five();
		var someBot = newBot(Tight());
		var someBuyer = buyer(someBot, some);
		// After the 3rd order, 0.30 is spent elsewhere today: the 4th no longer fits the 1.00 day.
		some.AfterPlace = n => {
			if (n == 3) {
				someBuyer.Ledger.Add(new BuyLedger.Entry(DateTime.UtcNow, 30, 20, 1, "1-other", Key: "elsewhere"));
			}
		};
		some.Inner.Checks["1002"] = new BuyAnswer(BuyResult.Bought, 20, "", "1002");
		some.Inner.Checks["1001"] = new BuyAnswer(BuyResult.Gone, 0, "", "1001");
		some.Inner.Checks["1003"] = new BuyAnswer(BuyResult.Gone, 0, "", "1003");
		var someR = await someBuyer.LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		Check("patient, all or nothing: bids at 0.20 (a cent over the 0.19 buy order) - the whole set checked at the cheapest listings, all 5 placed when they fit",
			(all.Placed.Count == 5) && all.Placed.All(static o => o.Price == 20) && (allBuyer.Ledger.Bids.Count == 5), $"{allR.Problem} · {all.Placed.Count}");
		Check("patient, all or nothing: stopped at the 4th card, the 3 placed are taken back at once - the one that filled meanwhile counted as bought, none left open",
			(some.Placed.Count == 3) && some.Inner.Checked.Order().SequenceEqual(["1001", "1002", "1003"]) && (someBuyer.Ledger.Bids.Count == 0)
			&& someBuyer.Ledger.All.Any(static e => e is { Order: "1002", Pending: false, Cents: 20 }) && someR.Problem.Contains("taken back", StringComparison.Ordinal) && (someR.Placed.Count == 0),
			$"{someR.Problem} · {string.Join(",", some.Inner.Checked)} · {string.Join(";", someBuyer.Ledger.Bids)}");

		// ── 2: the market's own query didn't answer (the page behind it shows none) - nothing gone, taken back or placed
		var q = market();
		var qb = newBot(null);
		var qbuyer = buyer(qb, q);
		qbuyer.Ledger.AddBid(seed("qa", "6100-c", "50", 4, 1, -1));   // its days are up
		qbuyer.Ledger.AddBid(seed("qb", "6100-d", "51", 0.5, 1, -1));  // no answer about it
		qbuyer.Ledger.AddBid(seed("qc", "6100-e", "52", 0.5, 1, -1));  // filled
		q.Open = [];
		q.QueryFails = true;
		q.Statuses["52"] = new SteamCardMarket.OrderStatus(0, 1, 18, 0);
		await qbuyer.BidRoundAsync(CancellationToken.None);
		var qBids = qbuyer.Ledger.Bids;
		Check("patient, list not read: with the query unanswered nothing is taken for gone or taken back - only a fill Steam said is written down",
			(q.Inner.Checked.Count == 0) && qBids.Select(static b => b.Order).Order().SequenceEqual(["50", "51"]) && qbuyer.Ledger.All is [{ Order: "52", Pending: false }],
			$"{string.Join(",", q.Inner.Checked)} · {string.Join(";", qBids)} · {string.Join(";", qbuyer.Ledger.All)}");
		var q2 = market();
		q2.QueryFails = true;
		var q2r = await buyer(newBot(null), q2).LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		Check("patient, list not read: no order placed either", (q2.Placed.Count == 0) && q2r.Problem.Contains("couldn't be read", StringComparison.Ordinal), q2r.Problem);

		string emptyPage = "<html><div id=\"tabContentsMyListings\"></div></html>";
		var pBot = newBot(null);
		var failed = new SteamCardMarket(pBot, new OrdersWeb(null, emptyPage));
		var moreButNone = new SteamCardMarket(pBot, new OrdersWeb("{\"data\":{\"eResult\":1,\"bMore\":true,\"rgBuyOrders\":[]}}", emptyPage));
		var none = new SteamCardMarket(pBot, new OrdersWeb("{\"data\":{\"eResult\":1,\"bMore\":false,\"rgBuyOrders\":[]}}", emptyPage));
		var fromPage = await failed.OpenOrdersAsync(CancellationToken.None);
		Check("patient, list not read: the page behind a failed query reads as empty - patient orders take that as not read; an empty page that says more follow too; a plain empty list is no orders",
			(fromPage is { Count: 0 }) && (await failed.PatientOrdersAsync(CancellationToken.None) == null) && (await moreButNone.PatientOrdersAsync(CancellationToken.None) == null)
			&& (await none.PatientOrdersAsync(CancellationToken.None) is { Count: 0 }));

		// ── 3: no id back - never the owner's own order
		var o1 = market();
		var o1b = buyer(newBot(null), o1);
		o1b.Ledger.AddBid(seed("oa", "6100-c", null, 0.5, 1, 0.001));
		o1.Open = [new OpenBuyOrder("60", "6100-c", 18, 2, 2, 20)];
		await o1b.BidRoundAsync(CancellationToken.None);
		var o2 = market();
		var o2b = buyer(newBot(null), o2);
		o2b.Ledger.AddBid(seed("ob", "6100-c", null, 0.5, 1, 0.1));
		o2.Open = [new OpenBuyOrder("61", "6100-c", 18, 1, 1, 20)];
		await o2b.BidRoundAsync(CancellationToken.None);
		Check("patient, no id back: an order for 2 at the same price is the owner's - not taken; past 15 minutes a one-card order isn't matched either (counted instead), and neither is touched",
			o1b.Ledger.Bids is [{ Order: null }] && (o2b.Ledger.Bids.Count == 0) && o2b.Ledger.All is [{ Pending: true, Order: null }] && (o1.Inner.Checked.Count + o2.Inner.Checked.Count == 0),
			$"{string.Join(";", o1b.Ledger.Bids)} / {string.Join(";", o2b.Ledger.All)}");

		// ── 4: the history cache - a month of points, at most 500 items, nothing past its time
		string old = PatientBuyChecks.HistoryJson(now, "CDN$ ", (400, 0.5, "99"), (40, 0.4, "9"), (10, 0.1, "9"), (1, 0.1, "9"));
		PriceHistory? month = PriceHistories.Parse(old, "x", 20, now);
		PriceHistories.Reset();
		for (int i = 0; i < 600; i++) {
			PriceHistories.Keep($"20|753-{i}", month, now.AddSeconds(i));
		}
		int capped = PriceHistories.KeptCount;
		PriceHistories.Keep("20|later", null, now.AddHours(5));
		int expired = PriceHistories.KeptCount;
		PriceHistories.Reset();
		Check("price history: only the last 31 days are kept from an answer; the cache holds at most 500 items, and drops what's past its time as it's written",
			month is { Points.Count: 2 } && (capped == PriceHistories.MaxKept) && (expired == 1), $"{month?.Points.Count} {capped} {expired}");

		// ── 5, 6: the signs
		Check("price history: tenge is ₸ (37), never kr; roubles read as pуб., руб. or ₽; lira as ₺ or TL",
			PriceHistories.SignFits("", " ₸", 37) && !PriceHistories.SignFits("", " kr", 37) && PriceHistories.SignFits("", " pуб.", 5) && PriceHistories.SignFits("", " руб.", 5)
			&& PriceHistories.SignFits("₽ ", "", 5) && !PriceHistories.SignFits("$", "", 5) && PriceHistories.SignFits("₺", "", 17) && PriceHistories.SignFits("", " TL", 17)
			&& PriceHistories.SignFits("kr ", "", 9));

		// ── 7: history reads before the first listing, and never with the hour nearly used up
		var offers = new List<Seller.Offer> { new(1, "G", "A", 5, 4, 2, "753-A"), new(2, "G", "B", 5, 4, 2, "753-B"), new(3, "G", "A", 5, 4, 2, "753-A") };
		var hBot = newBot(null);
		int asked = 0;
		SetSale.History = (b, h, c, t) => { asked++; return Task.FromResult<PriceHistory?>(null); };
		var roomy = await SetSale.HistoriesForListingAsync(hBot, offers, 20, CancellationToken.None);
		int roomyAsked = asked;
		asked = 0;
		for (int i = 0; i < GamerFarm.Core.Limiters.MarketPerHour - 25; i++) {
			GamerFarm.Core.Limiters.MarketTurn(hBot.Name, DateTime.UtcNow);
		}
		var busy = await SetSale.HistoriesForListingAsync(hBot, offers, 20, CancellationToken.None);
		GamerFarm.Core.Limiters.ForgetMarketTurns(hBot.Name);
		Check("selling: every card's history is read once, all before the first listing; with under 20 market requests to spare past the listings, none is read (listed as before)",
			(roomyAsked == 2) && (roomy.Count == 2) && (asked == 0) && (busy.Count == 0), $"{roomyAsked} {asked}");
		string setSale = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "SetSale.cs"));
		string dear = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "DearCards.cs"));
		Check("selling: the histories are read before Seller.SellAsync, never inside the price check between two listings",
			setSale.Contains("HistoryFloor(now, why, histories.GetValueOrDefault(offer.Hash), floor)", StringComparison.Ordinal)
			&& dear.Contains("HistoryFloor(now, why, histories.GetValueOrDefault(offer.Hash), floor)", StringComparison.Ordinal)
			&& setSale.IndexOf("HistoriesForListingAsync(bot, offers", StringComparison.Ordinal) < setSale.IndexOf("await Seller.SellAsync(", StringComparison.Ordinal)
			&& dear.IndexOf("HistoriesForListingAsync(bot, offers", StringComparison.Ordinal) < dear.IndexOf("await Seller.SellAsync(", StringComparison.Ordinal));

		var sm = market();
		var spikeMonth = new PriceHistory("x", 20, [new(DateTime.UtcNow.AddDays(-10), 10, 40)], DateTime.UtcNow);
		foreach (string c in new[] { "6100-c", "6100-d", "6100-e" }) {
			sm.Histories[c] = spikeMonth;
		}
		var cfg = new GamerFarm.Config.BotConfig { CraftBadges = true, BuyFullSets = false, BuyDailyLimit = 5f, BuyWeeklyLimit = 20f, BuyMaxLevelPrice = 5f, BuySpikePct = 50 };
		var sBot = newBot(cfg);
		for (int i = 0; i < GamerFarm.Core.Limiters.MarketPerHour - 10; i++) {
			GamerFarm.Core.Limiters.MarketTurn(sBot.Name, DateTime.UtcNow);
		}
		await buyer(sBot, sm).LookAsync(CardBuyer.Mode.Now, CancellationToken.None);
		GamerFarm.Core.Limiters.ForgetMarketTurns(sBot.Name);
		Check("buying: with the hour's market requests nearly used up, the spike check gives way - the set buys as before", sm.Inner.Bought.Count == 3, $"{sm.Inner.Bought.Count}");
	}
}

/// <summary>A pretend web session: the market's buy-order query answers one body, the front page another.</summary>
sealed class OrdersWeb(string? query, string? html) : IMarketWeb {
	public Task<string?> GetAsync(Uri url, CancellationToken ct) => Task.FromResult(url.Query.Contains("QueryMyBuyOrders", StringComparison.Ordinal) ? query : null);
	public Task<string?> GetFromAsync(Uri url, Uri referer, CancellationToken ct) => url.AbsolutePath == "/market/" ? Task.FromResult(html) : GetAsync(url, ct);
	public Task<(string? Body, bool Sent)> PostAsync(Uri url, Dictionary<string, string> form, Uri? referer, CancellationToken ct) => Task.FromResult<(string?, bool)>((null, false));
	public string SessionId => "fake";
	public bool CanConfirm => false;
	public Task<(bool Ok, IReadOnlyList<Confirmations.Item> Items)> ConfirmationsAsync(CancellationToken ct) => Task.FromResult<(bool, IReadOnlyList<Confirmations.Item>)>((false, []));
	public Task<bool> ActAsync(Confirmations.Item item, bool accept, CancellationToken ct) => Task.FromResult(false);
	public Task DelayAsync(TimeSpan wait, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>A pretend market with patient buy orders around <see cref="FakeCardMarket"/>: Steam's list of open orders, placing, asking, history. Nothing reaches Steam.</summary>
sealed class BidMarket(FakeCardMarket inner) : ICardMarket {
	public FakeCardMarket Inner => inner;

	/// <summary>Steam's list of open buy orders (null: it couldn't be read).</summary>
	public List<OpenBuyOrder>? Open { get; set; } = [];

	/// <summary>Placing answers in turn; run out: open, with a new id.</summary>
	public Queue<BuyAnswer> PlaceAnswers { get; } = new();

	/// <summary>Every patient order as it was sent.</summary>
	public List<BuyOrder> Placed { get; } = [];

	/// <summary>What asking about an order says, by id (missing: no answer).</summary>
	public Dictionary<string, SteamCardMarket.OrderStatus?> Statuses { get; } = [];
	public List<string> StatusAsks { get; } = [];

	/// <summary>Each card's history (missing: none).</summary>
	public Dictionary<string, PriceHistory?> Histories { get; } = new(StringComparer.Ordinal);

	private int _ids = 1000;

	public Task<IReadOnlyList<OpenBuyOrder>?> OpenOrdersAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<OpenBuyOrder>?>(Open == null ? null : [.. Open]);

	/// <summary>The market's own query didn't answer: patient orders see nothing read, the page behind it an empty list.</summary>
	public bool QueryFails { get; set; }

	public Task<IReadOnlyList<OpenBuyOrder>?> PatientOrdersAsync(CancellationToken ct) => QueryFails ? Task.FromResult<IReadOnlyList<OpenBuyOrder>?>(null) : OpenOrdersAsync(ct);

	/// <summary>Done after each patient order is sent, with how many have been.</summary>
	public Action<int>? AfterPlace { get; set; }

	public Task<BuyAnswer> PlaceBidAsync(BuyOrder order, Action<string>? placed, CancellationToken ct) {
		Placed.Add(order);
		AfterPlace?.Invoke(Placed.Count);
		BuyAnswer answer = PlaceAnswers.Count > 0 ? PlaceAnswers.Dequeue() : new BuyAnswer(BuyResult.Open, order.Price + order.Tax, "", (++_ids).ToString(System.Globalization.CultureInfo.InvariantCulture));

		if (answer.Order != null) {
			placed?.Invoke(answer.Order);
		}

		return Task.FromResult(answer);
	}

	public Task<SteamCardMarket.OrderStatus?> BidStatusAsync(string orderId, string hash, CancellationToken ct) {
		StatusAsks.Add(orderId);
		return Task.FromResult(Statuses.GetValueOrDefault(orderId));
	}

	public Task<PriceHistory?> HistoryAsync(string hash, int currency, CancellationToken ct) => Task.FromResult(Histories.GetValueOrDefault(hash));

	public Task<CardMarket.Wallet?> WalletAsync(CancellationToken ct) => inner.WalletAsync(ct);
	public Task<IReadOnlyDictionary<uint, int>?> BadgeLevelsAsync(CancellationToken ct) => inner.BadgeLevelsAsync(ct);
	public Task<IReadOnlyDictionary<uint, Dictionary<string, int>>?> CardsAsync(CancellationToken ct) => inner.CardsAsync(ct);
	public Task<CardSet?> SetAsync(uint app, CancellationToken ct) => inner.SetAsync(app, ct);
	public Task<IReadOnlyList<uint>?> CheapestGamesAsync(CancellationToken ct) => inner.CheapestGamesAsync(ct);
	public Task<CardMarket.Book?> BookAsync(string hash, CancellationToken ct) => inner.BookAsync(hash, ct);
	public Task<BuyAnswer> BuyAsync(BuyOrder order, Action<string>? placed, CancellationToken ct) => inner.BuyAsync(order, placed, ct);
	public Task<BuyAnswer> CheckOrderAsync(string orderId, long price, string hash, CancellationToken ct) => inner.CheckOrderAsync(orderId, price, hash, ct);
	public Task<BuyAnswer> ResumeAsync(BuyOrder order, string confirmation, Action<string>? placed, CancellationToken ct) => inner.ResumeAsync(order, confirmation, placed, ct);
	public Task<MarketQuote?> QuoteAsync(string hash, int currency, CancellationToken ct) => inner.QuoteAsync(hash, currency, ct);
}

/// <summary>A pretend web session that answers every read with one body and notes the addresses read.</summary>
sealed class HistoryWeb(string? body) : IMarketWeb {
	public List<string> Urls { get; } = [];

	public Task<string?> GetAsync(Uri url, CancellationToken ct) {
		Urls.Add(url.PathAndQuery);
		return Task.FromResult(body);
	}

	public Task<(string? Body, bool Sent)> PostAsync(Uri url, Dictionary<string, string> form, Uri? referer, CancellationToken ct) => Task.FromResult<(string?, bool)>((null, false));
	public string SessionId => "fake";
	public bool CanConfirm => false;
	public Task<(bool Ok, IReadOnlyList<Confirmations.Item> Items)> ConfirmationsAsync(CancellationToken ct) => Task.FromResult<(bool, IReadOnlyList<Confirmations.Item>)>((false, []));
	public Task<bool> ActAsync(Confirmations.Item item, bool accept, CancellationToken ct) => Task.FromResult(false);
	public Task DelayAsync(TimeSpan wait, CancellationToken ct) => Task.CompletedTask;
}
