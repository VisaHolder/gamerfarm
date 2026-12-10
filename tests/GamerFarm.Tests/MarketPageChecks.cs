using System.Reflection;
using GamerFarm.Core;
using GamerFarm.Web;

/// <summary>
/// 2.1.8: the dashboard's Market page - an account's listings and a price changed where it stands, asked as fields instead
/// of the 'market price' command's lines. Against a fake Steam: the page and the command go through the same steps
/// (PriceDesk), refuse the same things in the same words, and send Steam the same request; a preview asks Steam nothing;
/// and only the dashboard on this PC may ask at all. In a file of its own, like the others.
/// </summary>
static class MarketPageChecks {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;

		// ── how a listing stands, in the command's own order
		DateTime now = DateTime.UtcNow;
		var up = new Seller.Listing(1, 2, "440-Scout", 26, now.AddDays(-10), false, 30, false, false, null, 2020);
		Check("standing: up when nothing is in the way; not confirmed yet, held by Steam, a new price waiting, Steam's cooldown, another currency - each its own",
			(PriceDesk.StandingOf(up, 20, now) == PriceDesk.Standing.Up)
			&& (PriceDesk.StandingOf(up with { AwaitingConfirmation = true }, 20, now) == PriceDesk.Standing.Unconfirmed)
			&& (PriceDesk.StandingOf(up with { OnHold = true }, 20, now) == PriceDesk.Standing.Held)
			&& (PriceDesk.StandingOf(up with { PendingPriceChange = true }, 20, now) == PriceDesk.Standing.Pending)
			&& (PriceDesk.StandingOf(up with { CanChangePriceAt = now.AddHours(2) }, 20, now) == PriceDesk.Standing.Cooldown)
			&& (PriceDesk.StandingOf(up with { CanChangePriceAt = now.AddHours(-2) }, 20, now) == PriceDesk.Standing.Up)
			&& (PriceDesk.StandingOf(up, 1, now) == PriceDesk.Standing.OtherCurrency));
		Check("standing: not up yet comes before a waiting price, and a waiting price before the currency - as 'market price' looks",
			(PriceDesk.StandingOf(up with { AwaitingConfirmation = true, PendingPriceChange = true }, 20, now) == PriceDesk.Standing.Unconfirmed)
			&& (PriceDesk.StandingOf(up with { PendingPriceChange = true }, 1, now) == PriceDesk.Standing.Pending));
		Check("page: a line of the command's loses the account's name in front - and only there",
			(MarketPage.Bare("new: too low", "new") == "too low") && (MarketPage.Bare("renew: too low", "new") == "renew: too low") && (MarketPage.Bare("too low for new: no", "new") == "too low for new: no")
			&& (MarketPage.Bare("new : trop bas", "new") == "trop bas") && (MarketPage.Bare("new\uff1a\u592a\u4f4e\u4e86", "new") == "\u592a\u4f4e\u4e86") && (MarketPage.Bare("newer: no", "new") == "newer: no")
			&& (MarketPage.Bare("new:", "new") == "new:"));

		// ── only at this PC, like the command - and never from farm.gamer.mom
		Microsoft.AspNetCore.Http.DefaultHttpContext From(string ip, bool farm = false) {
			var ctx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
			ctx.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(ip);

			if (farm) {
				ctx.Items[WebHost.FarmKey] = new object();
			}

			return ctx;
		}

		Check("gate: the dashboard opened on this PC may; a phone on the Wi-Fi, the internet and farm.gamer.mom may not",
			WebHost.MayChangePrices(From("127.0.0.1")) && !WebHost.MayChangePrices(From("192.168.2.44")) && !WebHost.MayChangePrices(From("203.0.113.9"))
			&& !WebHost.MayChangePrices(From("127.0.0.1", farm: true)));
		Check("gate: turned away with the command's own words", MarketPage.NotHere is { Ok: false, Error: "thispc", Rows.Count: 0 } && (MarketPage.NotHere.Message == GamerFarm.Commands.MarketOnlyHere)
			&& GamerFarm.Commands.MarketOnlyHere.StartsWith("'market' only works at this PC", StringComparison.Ordinal));
		Check("gate: farm.gamer.mom is refused all three routes by name",
			new[] { "GET /api/market/listings", "POST /api/market/price", "POST /api/market/price/undo" }.All(static r => FarmWeb.Routes.TryGetValue(r, out FarmWeb.Access a) && (a == FarmWeb.Access.Refused)));
		string hostSource = File.ReadAllText(Path.Combine(SourceRoot(), "src", "GamerFarm", "Web", "WebHostMarket.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
		Check("gate: each route asks it before anything else is done - after the sign-in check, before Steam is asked",
			(hostSource.Split("if (!MayChangePrices(ctx)) {").Length - 1 == 3) && (hostSource.Split("if (!Authorised(ctx)) {").Length - 1 == 3)
			&& (hostSource.Split("app.Map").Length - 1 == 3), hostSource.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));

		// ── against a fake Steam
		string realRoot = GamerFarm.Config.ConfigStore.Root;
		GamerFarm.Config.GlobalConfig liveBefore = GamerFarm.Config.Live.Global;
		string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-marketpage-" + Guid.NewGuid().ToString("N"));
		string host = WebSession.Community.Host;
		GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { MarketGapSeconds = 0, WebRequestGapMs = 0 };
		Seller.ForgetNoInPlace();
		MarketPage.Forget();
		List<string> asked = [];
		List<string> actions = [];
		long createdUnix = DateTimeOffset.UtcNow.AddDays(-10).ToUnixTimeSeconds();
		var mgr = new BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });

		string Entry(string id, string name, bool pending = false, long canReprice = 0, int price = 26, int fee = 4, string currency = "2020") =>
			"{\"listing\":{\"listingid\":\"" + id + "\",\"time_created\":" + createdUnix + ",\"asset\":{\"appid\":753,\"contextid\":\"6\",\"id\":\"4" + id + "\",\"amount\":\"1\"},\"price\":\"" + price
			+ "\",\"fee\":\"" + fee + "\",\"currencyid\":\"" + currency + "\",\"steam_fee\":\"1\",\"publisher_fee\":\"" + (fee - 1) + "\",\"has_pending_price_change\":" + (pending ? "true" : "false")
			+ ",\"time_can_reprice\":" + canReprice + "},\"description\":{\"market_hash_name\":\"" + name + "\"}}";
		string Answer(params string[] entries) => "{\"data\":{\"eResult\":1,\"rgItems\":[" + string.Join(",", entries) + "],\"cTotal\":" + entries.Length + "}}";

		Bot FakeSteam(string name, Func<string> listings, Func<string, HttpResponseMessage> action, GamerFarm.Config.BotConfig? cfg = null, bool online = true) {
			var b = new Bot(name, cfg ?? new GamerFarm.Config.BotConfig());
			ulong steamId = 76561190000000018UL;
			typeof(Bot).GetProperty("SteamId")!.SetValue(b, steamId);
			typeof(Bot).GetProperty("WalletCurrency")!.SetValue(b, SteamKit2.ECurrencyCode.CAD);
			var web = (WebSession) typeof(Bot).GetProperty("Web", All)!.GetValue(b)!;
			string exp = DateTimeOffset.UtcNow.AddHours(20).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
			web.Init(steamId, "e30." + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("{\"exp\":" + exp + "}")).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".x");
			typeof(WebSession).GetField("_http", All)!.SetValue(web, new HttpClient(new FakePing((r, _) => {
				lock (asked) asked.Add($"{r.Method} {r.RequestUri!.AbsolutePath}");
				return Task.FromResult(r.RequestUri!.AbsolutePath == "/market/actions" ? new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(listings()) }
					: new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("""{"success":true}""") });
			})));
			typeof(WebSession).GetField("_noRedirect", All)!.SetValue(web, new HttpClient(new FakePing(async (r, ct) => {
				string sent = await r.Content!.ReadAsStringAsync(ct);
				lock (actions) actions.Add(sent);
				return action(sent);
			})));

			if (online) {
				typeof(Bot).GetProperty("State")!.SetValue(b, BotState.Online);
			}

			((System.Collections.Concurrent.ConcurrentDictionary<string, Bot>) typeof(BotManager).GetField("_bots", All)!.GetValue(mgr)!)[b.Name] = b;
			Limiters.ForgetMarketTurns(name);
			Limiters.Remember(host, DateTime.MinValue, 0);
			asked.Clear();
			actions.Clear();

			return b;
		}

		HttpResponseMessage Json(string text, System.Net.HttpStatusCode status = System.Net.HttpStatusCode.OK) => new(status) { Content = new StringContent(text) };
		MarketPage.PriceRequest Ask(string account, string listing, string? price = null, bool confirm = false) => new() { Account = account, Listing = listing, Price = price, Confirm = confirm };
		int Reads() { lock (asked) return asked.Count(static x => x == "GET /market/actions"); }
		const string Done = """{"data":{"eResult":1,"eUpdateResult":1,"bRequiresConfirmation":false,"eConfirmationMethod":0,"nPrice":18}}""";
		const string Phone = """{"data":{"eResult":1,"eUpdateResult":1,"bRequiresConfirmation":true,"eConfirmationMethod":2,"nPrice":18}}""";

		try {
			// The list: every listing with what the page shows of it.
			long cool = DateTimeOffset.UtcNow.AddHours(5).ToUnixTimeSeconds();
			var a = FakeSteam("mp-list", () => Answer(Entry("111", "440-Scout"), Entry("222", "440-Heavy", pending: true), Entry("333", "440-Medic", canReprice: cool),
				Entry("444", "440-Spy", currency: "2001")), _ => Json(Done));
			OurListings.Add(a.Name, 4111, "440-Scout", 26, DateTime.UtcNow.AddDays(-10), 30);
			MarketPage.Listings list = await MarketPage.ListingsAsync(mgr, "mp-list", CancellationToken.None);
			MarketPage.Row? scout = list.Rows.FirstOrDefault(static r => r.Name == "Scout"), heavy = list.Rows.FirstOrDefault(static r => r.Name == "Heavy"),
				medic = list.Rows.FirstOrDefault(static r => r.Name == "Medic"), spy = list.Rows.FirstOrDefault(static r => r.Name == "Spy");
			Check("list: the account, its currency, every listing by name - nothing changed by looking",
				list is { Ok: true, Error: null, Account: "mp-list", Currency: "CAD", ConfirmsHere: false, Hold: null, Total: 4 } && (list.Rows.Count == 4)
				&& list.Rows.Select(static r => r.Name).SequenceEqual(["Heavy", "Medic", "Scout", "Spy"]) && (actions.Count == 0), $"{list} / {string.Join(",", list.Rows.Select(static r => r.Name))}");
			Check("list: a listing that's up - its id as text, what a buyer pays and what you get, its price free to change, and that gamer.farm listed it",
				scout is { Id: "111", Buyer: "0.30 CAD", YouGet: "0.26 CAD", BuyerCents: 30, YouGetCents: 26, State: "up", CanChange: true, CanUndo: false, CanChangeAt: null, CanChangeAtText: null, Ours: true, GameId: 440 },
				$"{scout}");
			Check("list: a new price waiting - can't change, can be dropped; one you listed by hand is marked so",
				heavy is { State: "pending", CanChange: false, CanUndo: true, Ours: false }, $"{heavy}");
			Check("list: Steam's cooldown - can't change, and until when, as the command says it",
				medic is { State: "cooldown", CanChange: false, CanUndo: false } && (medic.CanChangeAt == DateTimeOffset.FromUnixTimeSeconds(cool).UtcDateTime)
				&& (medic.CanChangeAtText == GamerFarm.Fmt.Clock(DateTimeOffset.FromUnixTimeSeconds(cool).UtcDateTime)), $"{medic}");
			Check("list: one in another currency is never repriced here", spy is { State: "currency", CanChange: false, CanUndo: false }, $"{spy}");
			int readsOnce = Reads();
			await MarketPage.ListingsAsync(mgr, "mp-list", CancellationToken.None);
			Check("list: Refresh pressed again within seconds doesn't ask Steam twice", (readsOnce > 0) && (Reads() == readsOnce), $"{readsOnce} / {Reads()}");
			var nobody = await MarketPage.ListingsAsync(mgr, "nope", CancellationToken.None);
			Check("list: an account that isn't there - said, nothing asked", nobody is { Ok: false, Error: "account", Rows.Count: 0 } && (Reads() == readsOnce), $"{nobody}");
			FakeSteam("mp-off", () => Answer(Entry("1", "440-Scout")), _ => Json(Done), online: false);
			var off = await MarketPage.ListingsAsync(mgr, "mp-off", CancellationToken.None);
			string offCommand = await GamerFarm.Commands.MarketPriceAsync(mgr, ["mp-off"], CancellationToken.None);
			Check("list: an account that isn't logged in - the command's own answer, without its name in front, and Steam isn't asked",
				off is { Ok: false, Error: "offline", Message: "not logged in" } && (offCommand == "mp-off: not logged in") && (Reads() == 0), $"{off} / {offCommand}");

			// A preview: the figures, from the list as last read - Steam is asked nothing while a price is typed.
			var b = FakeSteam("mp-price", () => Answer(Entry("4321", "440-Scout")), _ => Json(Done));
			await MarketPage.ListingsAsync(mgr, "mp-price", CancellationToken.None);
			int readsBefore = Reads();
			MarketPage.Price lower = await MarketPage.PriceAsync(mgr, Ask("mp-price", "4321", "0.20"), CancellationToken.None);
			MarketPage.Price higher = await MarketPage.PriceAsync(mgr, Ask("mp-price", "4321", "0,50"), CancellationToken.None);
			Check("preview: a lower price - from, to, what you get now and after, and that the Steam app has to confirm it",
				lower is { Ok: true, Preview: true, Changed: false, Name: "Scout", From: "0.30 CAD", To: "0.20 CAD", YouGet: "0.18 CAD", YouGetNow: "0.26 CAD", Lower: true, Confirmation: "phone",
					UnderMinSale: null, Message: null }, $"{lower}");
			Check("preview: a higher price (typed with a comma) needs no confirmation", higher is { Ok: true, Preview: true, Lower: false, Confirmation: "none", To: "0.50 CAD" }, $"{higher}");
			Check("preview: Steam asked nothing - not for the list again, never for a change", (Reads() == readsBefore) && (actions.Count == 0), $"{readsBefore} / {Reads()} / {actions.Count}");

			// The same refusals as the command, word for word.
			string cmdLow = await GamerFarm.Commands.MarketPriceAsync(mgr, ["mp-price", "4321", "0.02", "confirm"], CancellationToken.None);
			string cmdSame = await GamerFarm.Commands.MarketPriceAsync(mgr, ["mp-price", "4321", "0.29", "confirm"], CancellationToken.None);
			MarketPage.Price low = await MarketPage.PriceAsync(mgr, Ask("mp-price", "4321", "0.02", confirm: true), CancellationToken.None);
			MarketPage.Price same = await MarketPage.PriceAsync(mgr, Ask("mp-price", "4321", "0.29", confirm: true), CancellationToken.None);
			Check("refused: under Steam's least, and the price it has already - the command's own words, nothing sent",
				low is { Ok: false, Changed: false, Error: "refused" } && (low.Message == MarketPage.Bare(cmdLow, "mp-price")) && cmdLow.Contains("too low - the least a buyer can pay is 0.03 CAD", StringComparison.Ordinal)
				&& same is { Ok: false, Error: "refused" } && (same.Message == MarketPage.Bare(cmdSame, "mp-price")) && cmdSame.Contains("is at 0.30 CAD already", StringComparison.Ordinal)
				&& (actions.Count == 0), $"{low} / {same}");
			MarketPage.Price notPrice = await MarketPage.PriceAsync(mgr, Ask("mp-price", "4321", "cheap", confirm: true), CancellationToken.None);
			MarketPage.Price noPrice = await MarketPage.PriceAsync(mgr, Ask("mp-price", "4321", null, confirm: true), CancellationToken.None);
			MarketPage.Price thirds = await MarketPage.PriceAsync(mgr, Ask("mp-price", "4321", "0.045", confirm: true), CancellationToken.None);
			Check("refused: something that isn't a price (a word, nothing, a third of a cent) - read as the command reads it, nothing sent",
				notPrice is { Ok: false, Error: "price" } && noPrice is { Ok: false, Error: "price" } && thirds is { Ok: false, Error: "price" } && (actions.Count == 0), $"{notPrice}");
			MarketPage.Price gone = await MarketPage.PriceAsync(mgr, Ask("mp-price", "999", "0.20", confirm: true), CancellationToken.None);
			MarketPage.Price noId = await MarketPage.PriceAsync(mgr, Ask("mp-price", "Scout", "0.20", confirm: true), CancellationToken.None);
			MarketPage.Price noBody = await MarketPage.PriceAsync(mgr, null, CancellationToken.None);
			Check("refused: a listing that isn't there any more, one not named by its number, and no request at all - nothing sent",
				gone is { Ok: false, Error: "gone" } && noId is { Ok: false, Error: "gone" } && noBody is { Ok: false, Error: "account" } && (actions.Count == 0), $"{gone} / {noId} / {noBody}");

			// The change: the list read again, then the very request 'market price ... confirm' sends.
			int readsBeforeChange = Reads();
			MarketPage.Price changed = await MarketPage.PriceAsync(mgr, Ask("mp-price", "4321", "0.20", confirm: true), CancellationToken.None);
			Check("change: Steam's list is read again first - never changed from an old look", Reads() > readsBeforeChange, $"{readsBeforeChange} / {Reads()}");
			Check("change: the page's own request, as the command sends it - what you get at that price, in the listing's currency",
				actions is ["""{"m":"UpdateSellListingPrice","mp":["4321",18,2020]}"""], string.Join(" | ", actions));
			Check("change: said as the command says it, without the account's name in front",
				changed is { Ok: true, Changed: true, Preview: false, Outcome: "Changed", Error: null, Message: "changed the price of Scout from 0.30 CAD to 0.20 CAD · you get 0.18 CAD", To: "0.20 CAD", YouGet: "0.18 CAD" },
				$"{changed}");
			int readsAfterChange = Reads();
			await MarketPage.ListingsAsync(mgr, "mp-price", CancellationToken.None);
			Check("change: the next look asks Steam again - the list on screen is never the one from before", Reads() > readsAfterChange, $"{readsAfterChange} / {Reads()}");

			// A lower price left for the phone: taken, and said so; with the authenticator here it's confirmed by itself.
			var c = FakeSteam("mp-phone", () => Answer(Entry("555", "440-Scout")), _ => Json(Phone));
			OurListings.Add(c.Name, 4555, "440-Scout", 26, DateTime.UtcNow.AddDays(-10), 30);
			MarketPage.Price phone = await MarketPage.PriceAsync(mgr, Ask("mp-phone", "555", "0.20", confirm: true), CancellationToken.None);
			Check("phone: taken by Steam, waiting for the Steam app - and said so",
				phone is { Ok: true, Changed: true, Outcome: "NeedsPhone", Confirmation: "phone" } && (phone.Message?.EndsWith("- confirm it in the Steam app", StringComparison.Ordinal) == true)
				&& OurListings.Load(c.Name).Single() is { YouGetCents: 26, PendingBuyerCents: 20 }, $"{phone}");
			var cfgAuth = new GamerFarm.Config.BotConfig { IdentitySecret = Convert.ToBase64String(new byte[20]) };
			var d = FakeSteam("mp-auth", () => Answer(Entry("666", "440-Scout")), _ => Json(Phone), cfgAuth);
			List<Confirmations.Item> confirmed = [];
			d.ConfirmationList = _ => Task.FromResult((true, new List<Confirmations.Item> {
				new(1, 11, 666, Confirmations.MarketListing, "Market Listing", "", [], "", 1),
				new(2, 22, 666, Confirmations.MarketPriceChange, "Market Price Change", "", [], "", 2) }));
			d.ConfirmOne = (i, _) => { confirmed.Add(i); return Task.FromResult(true); };
			MarketPage.Price authPreview = await MarketPage.PriceAsync(mgr, Ask("mp-auth", "666", "0.20"), CancellationToken.None);
			MarketPage.Price auth = await MarketPage.PriceAsync(mgr, Ask("mp-auth", "666", "0.20", confirm: true), CancellationToken.None);
			Check("authenticator: the preview says it confirms it here; the change is confirmed on it (its own type 14 only) and is up",
				authPreview is { Ok: true, Confirmation: "here" } && auth is { Ok: true, Changed: true, Outcome: "Changed" } && confirmed is [{ Id: 2UL, Type: Confirmations.MarketPriceChange }]
				&& (await MarketPage.ListingsAsync(mgr, "mp-auth", CancellationToken.None)).ConfirmsHere, $"{authPreview} / {auth}");

			// Steam saying no, or not clearly: not changed, and said - never "done".
			FakeSteam("mp-no", () => Answer(Entry("777", "440-Scout")), _ => Json("""{"data":{"eResult":1,"eUpdateResult":9}}"""));
			MarketPage.Price no = await MarketPage.PriceAsync(mgr, Ask("mp-no", "777", "0.20", confirm: true), CancellationToken.None);
			FakeSteam("mp-unclear", () => Answer(Entry("888", "440-Scout")), _ => Json("<html><title>Steam Community</title></html>"));
			MarketPage.Price unclear = await MarketPage.PriceAsync(mgr, Ask("mp-unclear", "888", "0.20", confirm: true), CancellationToken.None);
			Check("Steam says no, or its answer isn't clear: not changed, with the command's words - asked once, never again on a guess",
				no is { Ok: false, Changed: false, Error: "steam", Outcome: "Refused", Message: "price not changed - Steam said no (code 9)" }
				&& unclear is { Ok: false, Changed: false, Outcome: "Unclear" } && (unclear.Message?.StartsWith("price not changed - Steam's answer wasn't clear", StringComparison.Ordinal) == true)
				&& (actions.Count == 1), $"{no} / {unclear}");

			// What can't change now is refused before anything is sent - a new price waiting, Steam's cooldown.
			var e = FakeSteam("mp-wait", () => Answer(Entry("901", "440-Heavy", pending: true), Entry("902", "440-Medic", canReprice: cool), Entry("903", "440-Scout")), s =>
				Json(s.Contains("DiscardSellListingPriceChange", StringComparison.Ordinal) ? """{"data":1}""" : Done));
			MarketPage.Price onPending = await MarketPage.PriceAsync(mgr, Ask("mp-wait", "901", "0.20", confirm: true), CancellationToken.None);
			MarketPage.Price onCooldown = await MarketPage.PriceAsync(mgr, Ask("mp-wait", "902", "0.20", confirm: true), CancellationToken.None);
			Check("waits: a new price already waiting, or Steam's cooldown - refused with the command's reason, nothing sent",
				onPending is { Ok: false, Error: "refused", Message: "Heavy - a new price for it is already waiting to be confirmed in the Steam app" }
				&& onCooldown is { Ok: false, Error: "refused" } && (onCooldown.Message?.StartsWith("Medic - Steam lets its price change again at ", StringComparison.Ordinal) == true)
				&& (actions.Count == 0), $"{onPending} / {onCooldown}");

			// Undo: only a new price that waits, dropped with Steam's own action.
			MarketPage.Price notWaiting = await MarketPage.UndoAsync(mgr, Ask("mp-wait", "903"), CancellationToken.None);
			Check("undo: nothing waiting on it - said, nothing sent", notWaiting is { Ok: false, Message: "no new price is waiting on Scout" } && (actions.Count == 0), $"{notWaiting}");
			MarketPage.Price dropped = await MarketPage.UndoAsync(mgr, Ask("mp-wait", "901"), CancellationToken.None);
			Check("undo: the new price waiting is dropped - Steam's DiscardSellListingPriceChange for that listing alone - and said as the command says it",
				dropped is { Ok: true, Error: null, Name: "Heavy", Message: "dropped the new price waiting on Heavy - it stays at 0.30 CAD" }
				&& actions is ["""{"m":"DiscardSellListingPriceChange","mp":["901"]}"""], $"{dropped} / {string.Join(" | ", actions)}");
			FakeSteam("mp-wont", () => Answer(Entry("904", "440-Heavy", pending: true)), _ => Json("""{"data":0}"""));
			MarketPage.Price wont = await MarketPage.UndoAsync(mgr, Ask("mp-wont", "904"), CancellationToken.None);
			MarketPage.Price undoGone = await MarketPage.UndoAsync(mgr, Ask("mp-wont", "12345"), CancellationToken.None);
			Check("undo: Steam won't drop it - not done, and said; a listing that isn't there - nothing sent for it",
				wont is { Ok: false, Error: "steam", Message: "Steam wouldn't drop the new price waiting on Heavy - cancel it in the Steam app" } && undoGone is { Ok: false, Error: "gone" }
				&& (actions.Count == 1), $"{wont} / {undoGone}");

			// What the page is sent is what its script reads.
			string json = System.Text.Json.JsonSerializer.Serialize(list);
			string pageJs = File.ReadAllText(Path.Combine(SourceRoot(), "src", "GamerFarm", "wwwroot", "app.js"));
			Check("page: the list is sent under the names the page's script reads - the listing id as text, never a number it can't hold",
				json.Contains("\"Rows\":[{\"Id\":\"222\"", StringComparison.Ordinal) && json.Contains("\"CanChangeAtText\":", StringComparison.Ordinal)
				&& new[] { "d.Rows", "d.Total", "d.Hold", "d.ConfirmsHere", "d.Currency", "r.CanUndo", "r.CanChange", "r.PendingTo", "r.CanChangeAtText", "r.Buyer", "r.YouGet", "r.BuyerCents", "r.State",
					"p.Confirmation", "p.UnderMinSale", "p.YouGetNow", "p.From", "p.To", "'/api/market/listings?account='", "'/api/market/price'", "'/api/market/price/undo'" }
					.All(n => pageJs.Contains(n, StringComparison.Ordinal)), json);
		} finally {
			MarketPage.Forget();
			Seller.ForgetNoInPlace();
			GamerFarm.Config.Live.Global = liveBefore;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			Limiters.Remember(host, DateTime.MinValue, 0);
			try { Directory.Delete(tmpRoot, true); } catch (IOException) { }
		}
	}

	/// <summary>The checkout's root - up from where the checks run to the folder that holds src.</summary>
	private static string SourceRoot() {
		string dir = AppContext.BaseDirectory;

		while (!Directory.Exists(Path.Combine(dir, "src", "GamerFarm"))) {
			dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? throw new DirectoryNotFoundException("no src folder above " + AppContext.BaseDirectory);
		}

		return dir;
	}
}
