using System.Reflection;

/// <summary>
/// 2.1.8: changing a listing's price where it stands (Steam's UpdateSellListingPrice) instead of taking it down and listing it
/// again - Steam's answers read from synthetic answers in the shapes its own market page reads, the listing's new fields, the
/// records of ours, the automatic step down against a fake Steam, and 'market price'. In a file of its own, like the others.
/// </summary>
static class PriceChangeChecks {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
		GamerFarm.Core.WebSession.ActionAnswer Ans(string? body, int status = 200, bool signIn = false, bool sent = true) => new(body, status, signIn, sent);
		GamerFarm.Core.Seller.PriceChange Read(string? body, int status = 200, bool signIn = false, bool sent = true) => GamerFarm.Core.Seller.ReadPriceChange(Ans(body, status, signIn, sent)).Outcome;
		var P = new { Changed = GamerFarm.Core.Seller.PriceChange.Changed, Phone = GamerFarm.Core.Seller.PriceChange.NeedsPhone, Email = GamerFarm.Core.Seller.PriceChange.NeedsEmail,
			Refused = GamerFarm.Core.Seller.PriceChange.Refused, SignIn = GamerFarm.Core.Seller.PriceChange.NotSignedIn, NotThere = GamerFarm.Core.Seller.PriceChange.NotThere,
			NotSent = GamerFarm.Core.Seller.PriceChange.NotSent, Unclear = GamerFarm.Core.Seller.PriceChange.Unclear };

		// ── the request, as the market page sends it
		string body = GamerFarm.Core.Seller.ActionBody(GamerFarm.Core.Seller.ChangePriceAction, 8966930136410206764UL, 4, 2020);
		Check("price change: the body is the page's own - the action, then the listing id as a string, what you get in cents and the listing's currency",
			body == """{"m":"UpdateSellListingPrice","mp":["8966930136410206764",4,2020]}""", body);
		Check("price change: dropping a waiting one is DiscardSellListingPriceChange with the listing id alone",
			GamerFarm.Core.Seller.ActionBody(GamerFarm.Core.Seller.DiscardPriceAction, 7UL) == """{"m":"DiscardSellListingPriceChange","mp":["7"]}""");

		// ── Steam's answers, read - nothing guessed
		Check("price change: eResult 1 and eUpdateResult 1, nothing to confirm - changed",
			Read("""{"data":{"eResult":1,"eUpdateResult":1,"bRequiresConfirmation":false,"eConfirmationMethod":0,"nPrice":4}}""") == P.Changed);
		Check("price change: done, and the Steam app (method 2) has to confirm it - waiting for the phone",
			Read("""{"data":{"eResult":1,"eUpdateResult":1,"bRequiresConfirmation":true,"eConfirmationMethod":2,"nPrice":4}}""") == P.Phone);
		Check("price change: done, confirmed some other way (the page's email) - waiting for that, never taken for the phone",
			Read("""{"data":{"eResult":1,"eUpdateResult":1,"bRequiresConfirmation":true,"eConfirmationMethod":1,"nPrice":4}}""") == P.Email);
		var refused = GamerFarm.Core.Seller.ReadPriceChange(Ans("""{"data":{"eResult":1,"eUpdateResult":7,"bRequiresConfirmation":false}}"""));
		Check("price change: Steam's update result anything but 1 - refused, with its code", refused is { Outcome: GamerFarm.Core.Seller.PriceChange.Refused, Code: 7, Taken: false }, $"{refused}");
		Check("price change: eResult other than 1 - refused with it", GamerFarm.Core.Seller.ReadPriceChange(Ans("""{"data":{"eResult":16}}""")) is { Outcome: GamerFarm.Core.Seller.PriceChange.Refused, Code: 16 });
		Check("price change: not signed in - a redirect, a 401, or eResult 21 - nothing was done",
			(Read(null, 302, signIn: true) == P.SignIn) && (Read(null, 401, signIn: true) == P.SignIn) && (Read("""{"data":{"eResult":21}}""") == P.SignIn));
		Check("price change: 400 or 404 - the action isn't there (then the old take down and list again)", (Read("", 400) == P.NotThere) && (Read("Not Found", 404) == P.NotThere));
		Check("price change: never sent (no session, the hourly cap) - not sent", Read(null, 0, sent: false) == P.NotSent);
		Check("price change: sent with no answer, a 500, a web page, no data, eResult 1 with no update result, or a confirmation flag that isn't true/false - unclear, never 'done'",
			(Read(null, 0) == P.Unclear) && (Read("trouble", 500) == P.Unclear) && (Read("<html><title>Steam</title></html>") == P.Unclear) && (Read("""{"success":1}""") == P.Unclear)
			&& (Read("""{"data":{"eResult":1}}""") == P.Unclear) && (Read("""{"data":{"eResult":1,"eUpdateResult":1,"bRequiresConfirmation":"yes"}}""") == P.Unclear)
			&& (Read("""{"data":5}""") == P.Unclear));
		Check("price change: numbers written as strings still read", Read("""{"data":{"eResult":"1","eUpdateResult":"1","bRequiresConfirmation":true,"eConfirmationMethod":"2"}}""") == P.Phone);
		Check("price change: what Steam took is up or waiting - only those",
			new GamerFarm.Core.Seller.PriceChangeAnswer(P.Changed).Taken && new GamerFarm.Core.Seller.PriceChangeAnswer(P.Phone).Taken && new GamerFarm.Core.Seller.PriceChangeAnswer(P.Email).Taken
			&& !new GamerFarm.Core.Seller.PriceChangeAnswer(P.Unclear).Taken && !new GamerFarm.Core.Seller.PriceChangeAnswer(P.NotThere).Taken);
		Check("discard: data 1 dropped it, anything else Steam said is no, an unreadable answer isn't known",
			(GamerFarm.Core.Seller.ReadDiscard(Ans("""{"data":1}""")) == true) && (GamerFarm.Core.Seller.ReadDiscard(Ans("""{"data":0}""")) == false)
			&& (GamerFarm.Core.Seller.ReadDiscard(Ans("", 404)) == false) && (GamerFarm.Core.Seller.ReadDiscard(Ans("<html>")) == null) && (GamerFarm.Core.Seller.ReadDiscard(Ans(null, 0)) == null));

		// ── the listing's own fields
		const string entry = """{"listing":{"listingid":"8966930136410206764","time_created":1796256211,"asset":{"appid":753,"contextid":"6","id":"40235430618","amount":"1"},"price":"5","fee":"2","currencyid":"2020","steam_fee":"1","publisher_fee":"1","has_pending_price_change":PENDING,"time_can_reprice":CAN},"description":{"market_hash_name":"1300430-Bacon Times Infinity"}}""";
		string Page(string pending, string can) => "{\"data\":{\"eResult\":1,\"rgItems\":[" + entry.Replace("PENDING", pending).Replace("CAN", can) + "],\"cTotal\":1}}";
		var plain = GamerFarm.Core.Seller.ReadListingsPage(Page("false", "0"), false, false, 0)?.Listings.Single();
		var waits = GamerFarm.Core.Seller.ReadListingsPage(Page("true", "1796300000"), false, false, 0)?.Listings.Single();
		Check("listing: no change waiting, no cooldown (0), its currency 2020 - and everything read before stays the same",
			plain is { PendingPriceChange: false, CanChangePriceAt: null, CurrencyId: 2020, YouGetCents: 5, BuyerCents: 7, AssetId: 40235430618UL }, $"{plain}");
		Check("listing: a change waiting and Steam's cooldown read",
			waits is { PendingPriceChange: true, CurrencyId: 2020 } && (waits.CanChangePriceAt == DateTimeOffset.FromUnixTimeSeconds(1796300000).UtcDateTime), $"{waits}");
		Check("listing: an answer with none of them (the old shape) reads as none - never a guess",
			GamerFarm.Core.Seller.ParseListingsPage("""{"data":{"eResult":1,"bMore":false,"rgListings":[{"listingid":"9","price":"10","fee":"2","asset":{"id":"5","market_hash_name":"753-Sack of Gems"}}]}}""", false, false)
				is { Listings: [{ PendingPriceChange: false, CanChangePriceAt: null, CurrencyId: 0 }] });

		DateTime now = DateTime.UtcNow;
		var baseListing = new GamerFarm.Core.Seller.Listing(1, 2, "440-Scout", 26, now.AddDays(-10), false, 30, false, false, null, 2020);
		Check("blocked: a change waiting - never another on top", GamerFarm.Core.Seller.PriceChangeBlocked(baseListing with { PendingPriceChange = true }, now) is { Outcome: GamerFarm.Core.Seller.PriceChange.Pending });
		Check("blocked: Steam's cooldown not over - waits till then; over, or none, it may change",
			GamerFarm.Core.Seller.PriceChangeBlocked(baseListing with { CanChangePriceAt = now.AddHours(3) }, now) is { Outcome: GamerFarm.Core.Seller.PriceChange.Cooldown, Until: not null }
			&& (GamerFarm.Core.Seller.PriceChangeBlocked(baseListing with { CanChangePriceAt = now.AddHours(-1) }, now) == null) && (GamerFarm.Core.Seller.PriceChangeBlocked(baseListing, now) == null));
		Check("currency: only a listing in the wallet's own money (2020 with a CAD wallet, 20) - never another, never none",
			(GamerFarm.Core.Seller.ListingCurrency(baseListing, 20) == 2020) && (GamerFarm.Core.Seller.ListingCurrency(baseListing, 1) == null)
			&& (GamerFarm.Core.Seller.ListingCurrency(baseListing with { CurrencyId = 0 }, 20) == null) && (GamerFarm.Core.Seller.ListingCurrency(baseListing, 0) == null));

		// ── the records of ours
		var rec = new GamerFarm.Core.OurListings.Entry(2, "440-Scout", 26, now.AddDays(-10), Tracked: true, Active: true, BuyerCents: 30, ListingId: 1);
		Check("records: the days count from the last price change in place, else from listing",
			(rec.PricedSince(baseListing) == baseListing.Created) && ((rec with { PriceChangedAt = now.AddHours(-1) }).PricedSince(baseListing) == now.AddHours(-1)));
		var waitingRec = rec with { PendingBuyerCents = 24, PriceChangedAt = now.AddHours(-1) };
		var through = GamerFarm.Core.OurListings.PriceAsSteamSays(waitingRec, baseListing with { YouGetCents = 21, BuyerCents = 24 }, now);
		Check("records: a new price confirmed in the Steam app is taken as Steam has it, and no longer waits", through is { YouGetCents: 21, BuyerCents: 24, PendingBuyerCents: 0 }, $"{through}");
		Check("records: ...and said once, as gone through", GamerFarm.Core.OurListings.PriceWentThrough([waitingRec], [through]) is [{ YouGetCents: 21 }]);
		Check("records: still waiting at Steam - left as it is",
			GamerFarm.Core.OurListings.PriceAsSteamSays(waitingRec, baseListing with { PendingPriceChange = true }, now) == waitingRec);
		Check("records: no longer waiting at the old price - cancelled, but not within minutes of asking",
			(GamerFarm.Core.OurListings.PriceAsSteamSays(waitingRec, baseListing, now) is { PendingBuyerCents: 0, YouGetCents: 26 })
			&& (GamerFarm.Core.OurListings.PriceAsSteamSays(waitingRec with { PriceChangedAt = now.AddMinutes(-2) }, baseListing, now) is { PendingBuyerCents: 24 }));
		Check("records: one not known by its listing id is never changed", GamerFarm.Core.OurListings.PriceAsSteamSays(rec with { ListingId = 0 }, baseListing with { YouGetCents = 3 }, now) is { YouGetCents: 26 });

		// ── what's said
		Check("said: a step down done in place is the same line as ever; waiting on the phone says so",
			(GamerFarm.Core.Seller.LoweredSaid("Scout", 22, 9, 4, 20, P.Changed).ToEnglish() == GamerFarm.Core.SpareListings.StepSaid("Scout", 22, 9, 4, 20).ToEnglish())
			&& GamerFarm.Core.Seller.LoweredSaid("Scout", 22, 9, 4, 0, P.Phone).ToEnglish() == "lowered Scout from 0.09 to 0.04 - unsold 22 days - confirm it in the Steam app",
			GamerFarm.Core.Seller.LoweredSaid("Scout", 22, 9, 4, 0, P.Phone).ToEnglish());
		Check("said: 'market price' says from, to and what you get",
			GamerFarm.Core.Seller.ChangedSaid("Scout", 9, 4, 2, 0, P.Changed).ToEnglish() == "changed the price of Scout from 0.09 to 0.04 · you get 0.02");

		// ── the console command's own reading
		Check("command: a price typed with a point or a comma, in cents; anything else isn't one",
			(GamerFarm.Commands.PriceCents("0.04") == 4) && (GamerFarm.Commands.PriceCents("0,25") == 25) && (GamerFarm.Commands.PriceCents(".5") == 50) && (GamerFarm.Commands.PriceCents("3") == 300)
			&& (GamerFarm.Commands.PriceCents("0.045") == null) && (GamerFarm.Commands.PriceCents("0") == null) && (GamerFarm.Commands.PriceCents("Scout") == null) && (GamerFarm.Commands.PriceCents("-1") == null));
		List<GamerFarm.Core.Seller.Listing> two = [baseListing, baseListing with { Id = 9, Hash = "440-Scout Elite" }, baseListing with { Id = 10, Hash = "753-Starry Background 1" }];
		Check("command: a listing by its number, by its name exactly, else by part of its name",
			(GamerFarm.Commands.FindListings(two, "9") is [{ Id: 9UL }]) && (GamerFarm.Commands.FindListings(two, "scout") is [{ Id: 1UL }])
			&& (GamerFarm.Commands.FindListings(two, "elite") is [{ Id: 9UL }]) && (GamerFarm.Commands.FindListings(two, "Starry Background 1") is [{ Id: 10UL }]) && (GamerFarm.Commands.FindListings(two, "nope").Count == 0));

		// ── stepping down against a fake Steam
		string realRoot = GamerFarm.Config.ConfigStore.Root;
		GamerFarm.Config.GlobalConfig liveBefore = GamerFarm.Config.Live.Global;
		var getBefore = GamerFarm.Core.SparePrices.Get;
		string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-pricechange-" + Guid.NewGuid().ToString("N"));
		string host = GamerFarm.Core.WebSession.Community.Host;
		GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { MarketGapSeconds = 0, WebRequestGapMs = 0 };
		GamerFarm.Core.MarketQuotes.Reset();
		GamerFarm.Core.Seller.ForgetNoInPlace();
		// Lowest 0.25, sold for 0.30: ours at 0.30 steps to 0.24 (80% floor) - you get 0.21.
		GamerFarm.Core.SparePrices.Get = (_, _) => Task.FromResult<(string?, bool)>(("""{"success":true,"lowest_price":"CDN$ 0.25","volume":"16","median_price":"CDN$ 0.30"}""", true));
		List<string> asked = [];
		List<string> actions = [];
		long createdUnix = DateTimeOffset.UtcNow.AddDays(-10).ToUnixTimeSeconds();

		string ListingsAnswer(string id, bool pending = false, long canReprice = 0, int price = 26, int fee = 4) =>
			"{\"data\":{\"eResult\":1,\"rgItems\":[{\"listing\":{\"listingid\":\"" + id + "\",\"time_created\":" + createdUnix + ",\"asset\":{\"appid\":753,\"contextid\":\"6\",\"id\":\"4" + id + "\",\"amount\":\"1\"},\"price\":\"" + price
			+ "\",\"fee\":\"" + fee + "\",\"currencyid\":\"2020\",\"steam_fee\":\"1\",\"publisher_fee\":\"" + (fee - 1) + "\",\"has_pending_price_change\":" + (pending ? "true" : "false") + ",\"time_can_reprice\":" + canReprice
			+ "},\"description\":{\"market_hash_name\":\"440-Scout\"}}],\"cTotal\":1}}";

		GamerFarm.Core.Bot FakeSteam(string name, Func<string> listings, Func<string, HttpResponseMessage> action, GamerFarm.Config.BotConfig? cfg = null) {
			var b = new GamerFarm.Core.Bot(name, cfg ?? new GamerFarm.Config.BotConfig());
			ulong steamId = 76561190000000018UL;
			typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(b, steamId);
			typeof(GamerFarm.Core.Bot).GetProperty("WalletCurrency")!.SetValue(b, SteamKit2.ECurrencyCode.CAD);
			var web = (GamerFarm.Core.WebSession) typeof(GamerFarm.Core.Bot).GetProperty("Web", All)!.GetValue(b)!;
			string exp = DateTimeOffset.UtcNow.AddHours(20).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
			web.Init(steamId, "e30." + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("{\"exp\":" + exp + "}")).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".x");
			typeof(GamerFarm.Core.WebSession).GetField("_http", All)!.SetValue(web, new HttpClient(new FakePing((r, _) => {
				lock (asked) asked.Add($"{r.Method} {r.RequestUri!.AbsolutePath}");
				return Task.FromResult(r.RequestUri!.AbsolutePath == "/market/actions" ? new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(listings()) }
					: new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("""{"success":true}""") });
			})));
			typeof(GamerFarm.Core.WebSession).GetField("_noRedirect", All)!.SetValue(web, new HttpClient(new FakePing(async (r, ct) => {
				string sent = await r.Content!.ReadAsStringAsync(ct);
				string type = r.Headers.TryGetValues("x-valve-request-type", out IEnumerable<string>? v) ? string.Join(",", v) : "-";
				lock (actions) actions.Add($"{r.Method} {r.RequestUri!.AbsolutePath} [{type}] [{r.Content!.Headers.ContentType}] {sent}");
				return action(sent);
			})));
			GamerFarm.Core.Limiters.ForgetMarketTurns(name);
			GamerFarm.Core.Limiters.Remember(host, DateTime.MinValue, 0);
			asked.Clear();
			actions.Clear();

			return b;
		}

		HttpResponseMessage Json(string text, System.Net.HttpStatusCode status = System.Net.HttpStatusCode.OK) => new(status) { Content = new StringContent(text) };
		Task<bool> NoPause(CancellationToken _) => Task.FromResult(true);
		List<string> SaidSince(long mark) => [.. GamerFarm.Log.Since(mark).Select(static e => e.Said.ToEnglish())];
		long Mark() => GamerFarm.Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		const string Done = """{"data":{"eResult":1,"eUpdateResult":1,"bRequiresConfirmation":false,"eConfirmationMethod":0,"nPrice":21}}""";
		const string Phone = """{"data":{"eResult":1,"eUpdateResult":1,"bRequiresConfirmation":true,"eConfirmationMethod":2,"nPrice":21}}""";

		try {
			// Changed where it stands: the page's request, nothing taken down, the record at its new price, the usual line.
			var a = FakeSteam("pc-done", () => ListingsAnswer("111"), _ => Json(Done));
			GamerFarm.Core.OurListings.Add(a.Name, 4111, "440-Scout", 26, DateTime.UtcNow.AddDays(-10), 30);
			long m = Mark();
			int stepped = await GamerFarm.Core.Seller.StepDownAsync(a, 7, CancellationToken.None, pause: NoPause);
			var recA = GamerFarm.Core.OurListings.Load(a.Name).Single();
			List<string> saidA = SaidSince(m);
			Check("step down: the new price set where it stands - the page's own request (mutationAction, JSON) for what you get at the step, in the listing's currency",
				(stepped == 1) && actions is [var only] && only.StartsWith("POST /market/actions [mutationAction] [application/json; charset=utf-8] ", StringComparison.Ordinal)
				&& only.EndsWith("""{"m":"UpdateSellListingPrice","mp":["111",21,2020]}""", StringComparison.Ordinal), string.Join(" | ", actions));
			Check("step down: ...never taken down, never listed again", !asked.Any(static x => x.Contains("removelisting", StringComparison.Ordinal)) && (GamerFarm.Core.SpareListings.Load(a.Name).Steps.Count == 0), string.Join(" | ", asked));
			Check("step down: ...the record at its new price, the days counting from now", recA is { YouGetCents: 21, BuyerCents: 24, PendingBuyerCents: 0, ListingId: 111UL, Settled: false } && (recA.PriceChangedAt > DateTime.UtcNow.AddMinutes(-1)), $"{recA}");
			Check("step down: ...said as ever - lowered from, to, and how long unsold", saidA.Contains("lowered Scout from 0.30 CAD to 0.24 CAD - unsold 10 days"), string.Join(" | ", saidA));
			actions.Clear();
			int again = await GamerFarm.Core.Seller.StepDownAsync(a, 7, CancellationToken.None, pause: NoPause);
			Check("step down: lowered in place today - not again until its days are up (the same pace as a new listing)", (again == 0) && (actions.Count == 0), string.Join(" | ", actions));

			// A lower price waiting for the phone, no authenticator here: said where it can't be missed, the old price kept.
			var b = FakeSteam("pc-phone", () => ListingsAnswer("222"), _ => Json(Phone));
			GamerFarm.Core.OurListings.Add(b.Name, 4222, "440-Scout", 26, DateTime.UtcNow.AddDays(-10), 30);
			m = Mark();
			await GamerFarm.Core.Seller.StepDownAsync(b, 7, CancellationToken.None, pause: NoPause);
			var recB = GamerFarm.Core.OurListings.Load(b.Name).Single();
			List<string> saidB = SaidSince(m);
			Check("phone: the line says to confirm it in the Steam app, and the count is said where it can't be missed",
				saidB.Contains("lowered Scout from 0.30 CAD to 0.24 CAD - unsold 10 days - confirm it in the Steam app") && saidB.Contains("1 new market price(s) to confirm in the Steam app"), string.Join(" | ", saidB));
			Check("phone: the old price kept until it's confirmed, the new one noted as waiting", recB is { YouGetCents: 26, BuyerCents: 30, PendingBuyerCents: 24 }, $"{recB}");

			// With the authenticator here: confirmed the way a new listing is - only its own type 14, by listing id.
			var cfgAuth = new GamerFarm.Config.BotConfig { IdentitySecret = Convert.ToBase64String(new byte[20]) };
			var c = FakeSteam("pc-auth", () => ListingsAnswer("333"), _ => Json(Phone), cfgAuth);
			GamerFarm.Core.OurListings.Add(c.Name, 4333, "440-Scout", 26, DateTime.UtcNow.AddDays(-10), 30);
			List<GamerFarm.Core.Confirmations.Item> confirmed = [];
			c.ConfirmationList = _ => Task.FromResult((true, new List<GamerFarm.Core.Confirmations.Item> {
				new(1, 11, 333, GamerFarm.Core.Confirmations.MarketListing, "Market Listing", "", [], "", 1),
				new(2, 22, 333, GamerFarm.Core.Confirmations.MarketPriceChange, "Market Price Change", "", [], "", 2),
				new(3, 33, 999, GamerFarm.Core.Confirmations.MarketPriceChange, "Market Price Change", "", [], "", 3) }));
			c.ConfirmOne = (i, _) => { confirmed.Add(i); return Task.FromResult(true); };
			m = Mark();
			await GamerFarm.Core.Seller.StepDownAsync(c, 7, CancellationToken.None, pause: NoPause);
			var recC = GamerFarm.Core.OurListings.Load(c.Name).Single();
			List<string> saidC = SaidSince(m);
			Check("authenticator: only the new price of this very listing confirmed (type 14) - never its other confirmation, never another listing's",
				confirmed is [{ Id: 2UL, Type: GamerFarm.Core.Confirmations.MarketPriceChange, CreatorId: 333UL }], string.Join(" | ", confirmed));
			Check("authenticator: up at its new price, said as an ordinary step and its confirmation, nothing left for the phone",
				recC is { YouGetCents: 21, BuyerCents: 24, PendingBuyerCents: 0 } && saidC.Contains("lowered Scout from 0.30 CAD to 0.24 CAD - unsold 10 days")
				&& saidC.Contains("confirmed the new price of market listing 333 with its authenticator") && !saidC.Any(static l => l.Contains("to confirm in the Steam app", StringComparison.Ordinal)),
				string.Join(" | ", saidC));

			// Steam turns the action down by name: the old way - taken down, the step remembered for when it's listed again.
			var d = FakeSteam("pc-gone", () => ListingsAnswer("444"), _ => Json("", System.Net.HttpStatusCode.NotFound));
			GamerFarm.Core.OurListings.Add(d.Name, 4444, "440-Scout", 26, DateTime.UtcNow.AddDays(-10), 30);
			int fellBack = await GamerFarm.Core.Seller.StepDownAsync(d, 7, CancellationToken.None, pause: NoPause);
			Check("not there (404): taken down and listed again a step cheaper, as before",
				(fellBack == 1) && asked.Any(static x => x == "POST /market/removelisting/444") && (GamerFarm.Core.SpareListings.Load(d.Name).Steps is [{ Hash: "440-Scout", ToCents: 24 }]),
				string.Join(" | ", asked));
			Check("not there: remembered for a while - not asked again on every listing", !GamerFarm.Core.Seller.InPlaceAvailable(DateTime.UtcNow)
				&& GamerFarm.Core.Seller.InPlaceAvailable(DateTime.UtcNow + GamerFarm.Core.Seller.NoInPlaceFor + TimeSpan.FromMinutes(1)));
			GamerFarm.Core.Seller.ForgetNoInPlace();

			// A change already waiting, or Steam's cooldown: it waits - nothing asked, nothing taken down, not even a price looked up.
			foreach ((string label, string listing) in new[] { ("a new price waiting", ListingsAnswer("555", pending: true)),
				("Steam's cooldown", ListingsAnswer("555", canReprice: DateTimeOffset.UtcNow.AddHours(5).ToUnixTimeSeconds())) }) {
				var e = FakeSteam("pc-wait-" + label.Length, () => listing, _ => Json(Done));
				GamerFarm.Core.OurListings.Add(e.Name, 4555, "440-Scout", 26, DateTime.UtcNow.AddDays(-10), 30);
				int waited = await GamerFarm.Core.Seller.StepDownAsync(e, 7, CancellationToken.None, pause: NoPause);
				Check($"waits ({label}): nothing asked, nothing taken down", (waited == 0) && (actions.Count == 0) && !asked.Any(static x => x.Contains("removelisting", StringComparison.Ordinal)),
					string.Join(" | ", asked.Concat(actions)));
			}

			// An answer that isn't clear: never taken down, never asked again on a guess.
			var f = FakeSteam("pc-unclear", () => ListingsAnswer("666"), _ => Json("<html><title>Steam Community</title></html>"));
			GamerFarm.Core.OurListings.Add(f.Name, 4666, "440-Scout", 26, DateTime.UtcNow.AddDays(-10), 30);
			m = Mark();
			int unclear = await GamerFarm.Core.Seller.StepDownAsync(f, 7, CancellationToken.None, pause: NoPause);
			List<string> saidF = SaidSince(m);
			actions.Clear();
			int unclearAgain = await GamerFarm.Core.Seller.StepDownAsync(f, 7, CancellationToken.None, pause: NoPause);
			Check("unclear: nothing taken down, said plainly, and not asked again until its days are up",
				(unclear == 0) && (unclearAgain == 0) && (actions.Count == 0) && !asked.Any(static x => x.Contains("removelisting", StringComparison.Ordinal))
				&& saidF.Contains("Scout: Steam's answer wasn't clear - nothing more done; check the listing on Steam"), string.Join(" | ", saidF));

			// Steam saying no: left as it is, never taken down for it.
			var g = FakeSteam("pc-no", () => ListingsAnswer("777"), _ => Json("""{"data":{"eResult":1,"eUpdateResult":9}}"""));
			GamerFarm.Core.OurListings.Add(g.Name, 4777, "440-Scout", 26, DateTime.UtcNow.AddDays(-10), 30);
			int no = await GamerFarm.Core.Seller.StepDownAsync(g, 7, CancellationToken.None, pause: NoPause);
			Check("refused: left as it is - not taken down", (no == 0) && (actions.Count == 1) && !asked.Any(static x => x.Contains("removelisting", StringComparison.Ordinal)));

			// A listing you made by hand is never touched.
			var h = FakeSteam("pc-hand", () => ListingsAnswer("888"), _ => Json(Done));
			int hand = await GamerFarm.Core.Seller.StepDownAsync(h, 7, CancellationToken.None, pause: NoPause);
			Check("by hand: a listing gamer.farm didn't make is never repriced", (hand == 0) && (actions.Count == 0));

			// Its own new price confirmed in the Steam app: the next look takes it, and says it once.
			var k = FakeSteam("pc-live", () => ListingsAnswer("999", price: 21, fee: 3), _ => Json(Done));
			GamerFarm.Core.OurListings.Add(k.Name, 4999, "440-Scout", 26, DateTime.UtcNow.AddDays(-10), 30);
			var listedK = (await GamerFarm.Core.Seller.ListingsAsync(k, CancellationToken.None))!.Single();
			GamerFarm.Core.OurListings.PriceChanged(k.Name, listedK with { YouGetCents = 26 }, 21, 24, DateTime.UtcNow.AddHours(-1), pending: true);
			var (_, _, _, repriced) = GamerFarm.Core.OurListings.ReviewAll(k.Name, [listedK], null, DateTime.UtcNow);
			var (_, _, _, repricedAgain) = GamerFarm.Core.OurListings.ReviewAll(k.Name, [listedK], null, DateTime.UtcNow);
			Check("confirmed in the Steam app: taken at Steam's price and said once", repriced is [{ YouGetCents: 21, BuyerCents: 24, PendingBuyerCents: 0 }] && (repricedAgain.Count == 0),
				string.Join(" | ", repriced));
			Check("confirmed: the line for it", GamerFarm.Core.SpareRun.NewPriceLiveSaid("440-Scout", 24, 20).ToEnglish() == "Scout is on the market at its new price · 0.24 CAD");

			// A new price waiting long on the phone: said once, left for you.
			var r = FakeSteam("pc-remind", () => ListingsAnswer("1234", pending: true), _ => Json(Done));
			GamerFarm.Core.OurListings.Add(r.Name, 41234, "440-Scout", 26, DateTime.UtcNow.AddDays(-10), 30);
			var listedR = (await GamerFarm.Core.Seller.ListingsAsync(r, CancellationToken.None))!.Single();
			GamerFarm.Core.OurListings.PriceChanged(r.Name, listedR, 21, 24, DateTime.UtcNow.AddHours(-5), pending: true);
			m = Mark();
			GamerFarm.Core.OurListings.ReviewAll(r.Name, [listedR], null, DateTime.UtcNow);
			GamerFarm.Core.OurListings.ReviewAll(r.Name, [listedR], null, DateTime.UtcNow);
			List<string> saidR = [.. SaidSince(m).Where(static l => l.Contains("new market price(s) on", StringComparison.Ordinal))];
			Check("waiting long: said once - confirm or cancel it in the Steam app", saidR is [var remind] && remind.StartsWith("1 new market price(s) on pc-remind waiting for your phone since ", StringComparison.Ordinal),
				string.Join(" | ", saidR));

			// 'market price': a preview first, 'confirm' to change it; the preview changes nothing.
			var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
			var cmd = FakeSteam("pc-cmd", () => ListingsAnswer("4321"), _ => Json(Done));
			typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(cmd, GamerFarm.Core.BotState.Online);
			((System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager).GetField("_bots", All)!.GetValue(mgr)!)[cmd.Name] = cmd;
			string list = await GamerFarm.Commands.MarketPriceAsync(mgr, ["pc-cmd"], CancellationToken.None);
			string preview = await GamerFarm.Commands.MarketPriceAsync(mgr, ["pc-cmd", "Scout", "0.20"], CancellationToken.None);
			int afterPreview = actions.Count;
			string changed = await GamerFarm.Commands.MarketPriceAsync(mgr, ["pc-cmd", "4321", "0.20", "confirm"], CancellationToken.None);
			Check("command: the listings, each with its number, what a buyer pays and what you get", list.Contains("4321  Scout (", StringComparison.Ordinal) && list.Contains("0.30 CAD · you get 0.26 CAD", StringComparison.Ordinal), list);
			Check("command: the preview - from, to, what you get now and after, that a lower price needs the phone, and how to confirm - changes nothing",
				(afterPreview == 0) && preview.Contains("from 0.30 CAD to 0.20 CAD · you get 0.18 CAD (now 0.26 CAD)", StringComparison.Ordinal)
				&& preview.Contains("a lower price needs a confirmation - in the Steam app on your phone", StringComparison.Ordinal)
				&& preview.Contains("'market price pc-cmd 4321 0.20 confirm' changes it", StringComparison.Ordinal), preview);
			Check("command: 'confirm' changes it, and says so", changed == "pc-cmd: changed the price of Scout from 0.30 CAD to 0.20 CAD · you get 0.18 CAD"
				&& actions is [var cmdSent] && cmdSent.EndsWith("""{"m":"UpdateSellListingPrice","mp":["4321",18,2020]}""", StringComparison.Ordinal), changed + " / " + string.Join(" | ", actions));
			string tooLow = await GamerFarm.Commands.MarketPriceAsync(mgr, ["pc-cmd", "4321", "0.02", "confirm"], CancellationToken.None);
			Check("command: under Steam's least - refused, nothing sent", tooLow.Contains("too low - the least a buyer can pay is 0.03 CAD", StringComparison.Ordinal) && (actions.Count == 1), tooLow);
			string market = await (Task<string>) typeof(GamerFarm.Commands).GetMethod("MarketCommandAsync", All)!.Invoke(null, [mgr, new[] { "price", "pc-cmd", "4321", "0.20", "confirm" }, true, false])!;
			Check("command: an add-on may read the market (market raw) but never change a price", market.StartsWith("'market' only works at this PC", StringComparison.Ordinal) && (actions.Count == 1), market);
		} finally {
			GamerFarm.Core.SparePrices.Get = getBefore;
			GamerFarm.Core.Seller.ForgetNoInPlace();
			GamerFarm.Core.MarketQuotes.Reset();
			GamerFarm.Config.Live.Global = liveBefore;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			GamerFarm.Core.Limiters.Remember(host, DateTime.MinValue, 0);
			try { Directory.Delete(tmpRoot, true); } catch (IOException) { }
		}
	}
}
