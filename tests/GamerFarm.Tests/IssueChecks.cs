/// <summary>
/// Issues #15-#18 (2026-12): Steam fields that arrive as a JSON number instead of a string, a wallet conversion past the int
/// range, and Unix times past year 9999 - each used to throw and turn a good answer into a failure.
/// </summary>
static class IssueChecks {
	public static void Run(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string SrcS(string rel) => File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", rel)).Replace("\r\n", "\n");

		// 2.2.0: QueryMyHistory and QueryMyBuyOrders answer in the rebuilt market's shape too (rgItems + cTotal, no bMore) -
		// seen on old's real answers 2026-12-15. Each entry is as before.
		string Sold(string id) => $$$"""{"listing":{"listingid":"{{{id}}}","asset":{"appid":753,"contextid":"6","id":"{{{id}}}9","unowned_id":"{{{id}}}8"}},"description":{"market_hash_name":"440-Card"},"purchase":{"received_amount":"22","received_currencyid":"2020"},"event_type":3,"time_event":1765800000000}""";
		var hist = GamerFarm.Core.Seller.ParseHistoryPage($$$"""{"data":{"eResult":1,"rgItems":[{{{Sold("11")}}},{{{Sold("12")}}}],"cTotal":436}}""", 0);
		Check("history: the new shape (rgItems, cTotal) is read - sales and more pages", hist is { Unsure: null, Rows: 2, More: true, Sales.Count: 2 }, $"{hist?.Rows} {hist?.More} {hist?.Unsure}");
		var histLast = GamerFarm.Core.Seller.ParseHistoryPage($$$"""{"data":{"eResult":1,"rgItems":[{{{Sold("13")}}}],"cTotal":436}}""", 435);
		Check("history: ...the last page by the total is the last", histLast is { More: false, Rows: 1 });
		Check("history: the old shape (rgEvents, bMore) still read", GamerFarm.Core.Seller.ParseHistoryPage($$$"""{"data":{"eResult":1,"bMore":true,"rgEvents":[{{{Sold("14")}}}]}}""") is { More: true, Sales.Count: 1 });
		Check("history: an empty new-shape answer is no sales, not unreadable", GamerFarm.Core.Seller.ParseHistoryPage("""{"data":{"eResult":1,"rgItems":[],"cTotal":0}}""") is { Rows: 0, More: false, Unsure: null });
		string Order(string id) => $$$"""{"order":{"buy_orderid":"{{{id}}}","price":"5","quantity":"1","quantity_remaining":"1"},"description":{"appid":753,"market_hash_name":"440-Card"}}""";
		var orders = GamerFarm.Core.SteamCardMarket.ParseOpenOrders($$$"""{"data":{"eResult":1,"rgItems":[{{{Order("7")}}},{{{Order("8")}}}],"cTotal":3}}""", 0);
		Check("buy orders: the new shape (rgItems, cTotal) is read - and paged by the total", orders is { Rows: 2, More: true } && orders.Value.Orders.Count == 2);
		Check("buy orders: none is an empty list, not unreadable (old's real answer)", GamerFarm.Core.SteamCardMarket.ParseOpenOrders("""{"data":{"eResult":1,"rgItems":[],"cTotal":0}}""") is { Rows: 0, More: false });

		// #20: a booster pack that can never be sold has no pack price - it's opened for its cards, unless opening is off.
		DateTime now20 = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
		GamerFarm.Core.SpareItem unsellable = new(20, 2_000_000, GamerFarm.Core.SpareKind.BoosterPack, "x-Pack", "Pack", true, false);
		GamerFarm.Core.SpareItem locked = new(21, 2_000_000, GamerFarm.Core.SpareKind.BoosterPack, "x-Pack", "Pack", false, false, TradableAfter: now20.AddDays(3));
		GamerFarm.Core.SpareItem sellable = new(22, 2_000_000, GamerFarm.Core.SpareKind.BoosterPack, "x-Pack", "Pack", true, true);
		List<GamerFarm.Core.Spare.PackDecision> Plan20(int choice, uint[]? never = null) => GamerFarm.Core.Spare.PlanPacks([unsellable, locked, sellable], choice, 0,
			never ?? [], _ => now20.AddDays(-30), new HashSet<ulong>(), _ => null, 24, now20);
		foreach (int choice in new[] { 1, GamerFarm.Core.Spare.WorstPull, GamerFarm.Core.Spare.EitherPull }) {
			var d = Plan20(GamerFarm.Core.Spare.PackChoice(choice));
			Check($"#20: a pack that can never be sold is opened with no prices at all (choice {choice})", d.Single(static x => x.Pack.AssetId == 20).Open);
			Check($"#20: ...one only locked for now, or one that can be sold, still waits for prices (choice {choice})", !d.Single(static x => x.Pack.AssetId == 21).Open && !d.Single(static x => x.Pack.AssetId == 22).Open);
		}
		Check("#20: 'opening booster packs is off' still keeps it shut", !Plan20(0).Single(static x => x.Pack.AssetId == 20).Open);
		Check("#20: the never-open list still keeps it shut", !Plan20(1, [2_000_000]).Single(static x => x.Pack.AssetId == 20).Open);

		// Steam's server list has had websocket servers only since about 2026-12-08: "tcp only" must still connect.
		Check("connect using: tcp only connects automatically (Steam lists no tcp servers)", GamerFarm.Core.Bot.Transport(2) == SteamKit2.ProtocolTypes.All, GamerFarm.Core.Bot.Transport(2).ToString());
		Check("connect using: websocket only stays websocket, automatic stays all", (GamerFarm.Core.Bot.Transport(1) == SteamKit2.ProtocolTypes.WebSocket) && (GamerFarm.Core.Bot.Transport(0) == SteamKit2.ProtocolTypes.All));
		Check("self-test: tcp is skipped, not failed, when Steam lists no tcp server", SrcS("Core/SteamSelfTest.cs").Contains("(dirOk && (tcpServers == 0)) ? Task.CompletedTask", StringComparison.Ordinal));

		// #15: a sent offer whose id is a number is still sent, and a phone confirm with no readable id says so.
		string looting = SrcS("Core/Looting.cs");
		Check("#15: the offer id is read as a string or a number", looting.Contains("id.ValueKind == JsonValueKind.String ? id.GetString() : id.ToString()", StringComparison.Ordinal)
			&& !looting.Contains("id.GetString() ?? id.ToString()", StringComparison.Ordinal));
		Check("#15: a phone confirm with no readable id is 'confirm it in the Steam app', never 'sent'", looting.Contains("if (!haveId || !await bot.ConfirmMobileAsync(offerId", StringComparison.Ordinal));

		// #16: a numeric amount is read, not thrown on.
		using (System.Text.Json.JsonDocument d = System.Text.Json.JsonDocument.Parse("""{"amount":3}""")) {
			Check("#16: a numeric inventory amount reads as its number", GamerFarm.Core.InventoryContents.Text(d.RootElement, "amount") == "3");
		}

		Check("#16: inventory value reads the amount either way", !SrcS("Core/InventoryValue.cs").Contains("q.GetString()", StringComparison.Ordinal));

		// #17: past the int range it caps instead of overflowing, and everyday values are unchanged.
		int big = GamerFarm.Core.WalletRate.ToWallet(82596, 26000);
		Check("#17: $825.96 in VND caps at the int limit", big == int.MaxValue, $"{big}");
		Check("#17: an everyday conversion is unchanged", GamerFarm.Core.WalletRate.ToWallet(150, 1.38) == 207, $"{GamerFarm.Core.WalletRate.ToWallet(150, 1.38)}");

		// #18: an absurd Unix time is clamped, none stays none.
		bool threw = false;
		DateTime? far = null;
		try {
			far = GamerFarm.Core.TradeOffers.When(long.MaxValue);
		} catch (ArgumentOutOfRangeException) {
			threw = true;
		}

		Check("#18: an absurd time doesn't throw - it's the last second of year 9999", !threw && far is { Year: 9999 });
		Check("#18: no time stays no time, a real one reads right", (GamerFarm.Core.TradeOffers.When(0) == null) && (GamerFarm.Core.TradeOffers.When(1765000000) is { Year: 2025 }));

		// #19: since 2026-12-08 QueryMyListings answers rgItems / cTotal with no bMore (entry shape from a real answer, masked).
		const string newShape = """{"data":{"eResult":1,"rgItems":[{"listing":{"listingid":"8966930136410206764","time_created":1796256211,"asset":{"currency":false,"appid":753,"contextid":"6","id":"40235430618","classid":"5383391414","instanceid":"0","amount":"1","status":2,"unowned_id":"40366573726"},"price":"5","original_price":"5","fee":"2","currencyid":"2020","status":1,"active":true,"steam_fee":"1","publisher_fee":"1","original_price_per_unit":"5","fee_per_unit":"2","steam_fee_per_unit":"1","publisher_fee_per_unit":"1","has_pending_price_change":false,"time_can_reprice":0},"description":{"appid":753,"classid":"5383391414","instanceid":"0","market_hash_name":"1300430-Bacon Times Infinity"}}],"cTotal":120}}""";
		var first = GamerFarm.Core.Seller.ReadListingsPage(newShape, false, false, 0);
		Check("#19: the new rgItems answer is read - id, item, card, what you get and what a buyer pays",
			first is { Listings: [{ Id: 8966930136410206764UL, AssetId: 40235430618UL, Hash: "1300430-Bacon Times Infinity", YouGetCents: 5, BuyerCents: 7 }], Total: 120 }, $"{first?.Listings.FirstOrDefault()}");
		Check("#19: no bMore - more while the page's start plus a page is short of cTotal",
			(first is { More: true }) && (GamerFarm.Core.Seller.ReadListingsPage(newShape, false, false, 100) is { More: false }));
		Check("#19: none up in the new shape is an answer, not unreadable",
			GamerFarm.Core.Seller.ParseListingsPage("""{"data":{"eResult":1,"rgItems":[],"cTotal":0}}""", false, false) is { Listings.Count: 0, More: false });
		Check("#19: the old shape still reads, and its bMore still decides",
			GamerFarm.Core.Seller.ReadListingsPage("""{"data":{"eResult":1,"bMore":false,"rgListings":[],"cTotalListings":0}}""", false, false, 0) is { More: false, Total: 0 });
		Check("#19: neither list in the answer is still unreadable",
			GamerFarm.Core.Seller.ParseListingsPage("""{"data":{"eResult":1,"cTotal":3}}""", false, false) == null);
		string seller = SrcS("Core/Seller.cs");
		Check("#19: pages are kept apart by listing id, and a total that moves mid-read is no whole read",
			seller.Contains("read.Listings.Where(l => seen.Add(l.Id))", StringComparison.Ordinal) && seller.Contains("(read.Total != total)", StringComparison.Ordinal));
	}
}
