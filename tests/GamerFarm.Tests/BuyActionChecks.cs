/// <summary>
/// 2.2.2: buying through the rebuilt market's own actions (CreateBuyOrder, QueryBuyOrderStatus, CancelBuyOrder), the old
/// addresses behind them - above all that an order which may have gone in is never sent a second time. Fakes only.
/// </summary>
static class BuyActionChecks {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-buyact-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;

		static GamerFarm.Core.WebSession.ActionAnswer Ans(string? body, int status = 200, bool signIn = false, bool sent = true) => new(body, status, signIn, sent);
		var billing = new GamerFarm.Modules.CardMarket.Billing { FirstName = "Pat", LastName = "Example", Address = "1 Test Street", City = "Testville", State = "NL", PostalCode = "A1A 1A1", Country = "CA" };
		var order = new GamerFarm.Modules.BuyOrder(730, "730-Card", 9, 1, new GamerFarm.Modules.CardMarket.Wallet(1000, 20, false, 2, billing));
		const string Placed = """{"data":{"eResult":1,"buy_orderid":"5001"}}""";
		const string Confirm = """{"data":{"eResult":22,"confirmation_id":"900"}}""";
		const string Bought = """{"data":{"eResult":1,"purchased":true,"cPurchases":1,"amtSpent":7,"eCurrency":20,"rgPurchasedItems":[]}}""";
		const string NotYet = """{"data":{"eResult":1,"purchased":false}}""";
		const string OldPlaced = "{\"success\":1,\"buy_orderid\":\"6001\"}";
		const string OldFilled = "{\"success\":1,\"active\":0,\"purchased\":1,\"purchases\":[{\"price_total\":8}]}";
		const string OldClosed = "{\"success\":1,\"active\":0,\"purchased\":0,\"purchases\":[]}";
		const string OldOpen = "{\"success\":1,\"active\":1,\"purchased\":0,\"purchases\":[]}";

		async Task<(GamerFarm.Modules.BuyAnswer Answer, ActionMarketWeb Web)> Buy(Action<ActionMarketWeb> setup) {
			var web = new ActionMarketWeb();
			setup(web);
			var bot = new GamerFarm.Core.Bot("ba-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig());
			return (await new GamerFarm.Core.SteamCardMarket(bot, web).BuyAsync(order, null, CancellationToken.None), web);
		}

		try {
			// ── the request, as the page sends it
			string body = GamerFarm.Core.SteamCardMarket.CreateBody(order, "0");
			Check("buy action: the body is the page's own - one card, the price, tax, currency and the saved billing details; no confirmation yet",
				body == """{"m":"CreateBuyOrder","mp":[{"appid":753,"market_hash_name":"730-Card","eCurrency":20,"price_total":9,"quantity":1,"tradefee_tax":1,"billing_address":{"first_name":"Pat","last_name":"Example","address1":"1 Test Street","address2":"","city":"Testville","us_state":"NL","country_code":"CA","postcode":"A1A 1A1"},"bSaveAddress":true}]}""", body);
			string again = GamerFarm.Core.SteamCardMarket.CreateBody(order with { Wallet = new(1000, 20, false, 2) }, "900");
			Check("buy action: sent again it names the confirmation; with nothing saved there's no billing address at all",
				again.Contains("\"confirmation_id\":\"900\"", StringComparison.Ordinal) && !again.Contains("billing_address", StringComparison.Ordinal), again);

			// ── the new route alone
			var ok = await Buy(w => { w.Actions.Enqueue(Ans(Placed)); w.NewStatus.Enqueue(Bought); });
			Check("buy action: placed and bought through the new actions alone, at what Steam says it spent - the old addresses never asked",
				(ok.Answer is { Result: GamerFarm.Modules.BuyResult.Bought, Paid: 7, Order: "5001" }) && (ok.Web.Inner.Calls.Count == 0), $"{ok.Answer} {string.Join(",", ok.Web.All)}");

			var confirmed = await Buy(w => {
				w.Inner.CanConfirm = true;
				w.Inner.Waiting.Add(FakeMarketWeb.Conf(901, 12, creator: 900));
				w.Actions.Enqueue(Ans(Confirm));
				w.Actions.Enqueue(Ans(Placed));
				w.NewStatus.Enqueue(Bought);
			});
			Check("buy action: Steam wants it confirmed (eResult 22) - exactly that purchase is, then it goes again with its confirmation",
				(confirmed.Answer.Result == GamerFarm.Modules.BuyResult.Bought) && confirmed.Web.Inner.Calls.SequenceEqual(["allow:901"])
				&& (confirmed.Web.Bodies.Count == 2) && confirmed.Web.Bodies[1].Contains("\"confirmation_id\":\"900\"", StringComparison.Ordinal) && confirmed.Web.Musts.SequenceEqual([false, true]),
				$"{confirmed.Answer} {string.Join(",", confirmed.Web.All)}");

			// ── the old address: only when the new one plainly did nothing
			foreach ((string what, GamerFarm.Core.WebSession.ActionAnswer a) in new[] { ("404", Ans(null, 404)), ("400", Ans("[]", 400)), ("eResult 8", Ans("""{"data":{"eResult":8}}""")) }) {
				var old = await Buy(w => { w.Actions.Enqueue(a); w.Inner.Orders.Enqueue((OldPlaced, true)); w.Inner.Statuses.Enqueue(OldFilled); });
				Check($"buy action: {what} did nothing - the same order goes to the old address, once",
					(old.Answer is { Result: GamerFarm.Modules.BuyResult.Bought, Paid: 8, Order: "6001" }) && (old.Web.Inner.Calls.Count(static c => c == "order:0") == 1), $"{old.Answer} {string.Join(",", old.Web.All)}");
			}

			foreach ((string what, GamerFarm.Core.WebSession.ActionAnswer a) in new[] {
				("no answer", Ans(null, 0)), ("a 500", Ans("oops", 500)), ("a 502 page", Ans("<html></html>", 502)), ("a rate limit", Ans(null, 429)), ("success with no order", Ans("""{"data":{"eResult":1}}""")),
				("timed out (16)", Ans("""{"data":{"eResult":16}}""")), ("an odd shape", Ans("""{"data":[1]}""")) }) {
				var unsure = await Buy(w => { w.Actions.Enqueue(a); w.Inner.Orders.Enqueue((OldPlaced, true)); });
				Check($"buy action: {what} may have bought - unsure, counted at its price with the tax, and never sent a second time",
					(unsure.Answer is { Result: GamerFarm.Modules.BuyResult.Unsure, Paid: 10 }) && (unsure.Web.Bodies.Count == 1) && (unsure.Web.Inner.Calls.Count == 0), $"{unsure.Answer} {string.Join(",", unsure.Web.All)}");
			}

			var signIn = await Buy(w => { w.Actions.Enqueue(Ans(null, 302, signIn: true)); w.Inner.Orders.Enqueue((OldPlaced, true)); });
			var held = await Buy(w => { w.Actions.Enqueue(Ans(null, 0, sent: false)); w.Inner.Orders.Enqueue((OldPlaced, true)); });
			Check("buy action: sent to sign in, or never sent - nothing bought, nothing sent elsewhere",
				(signIn.Answer is { Result: GamerFarm.Modules.BuyResult.NotSent, Paid: 0 }) && (held.Answer is { Result: GamerFarm.Modules.BuyResult.NotSent, Paid: 0 })
				&& (signIn.Web.Inner.Calls.Count == 0) && (held.Web.Inner.Calls.Count == 0), $"{signIn.Answer} {held.Answer}");
			var no = await Buy(w => { w.Actions.Enqueue(Ans("""{"data":{"eResult":25}}""")); w.Inner.Orders.Enqueue((OldPlaced, true)); });
			var already = await Buy(w => w.Actions.Enqueue(Ans("""{"data":{"eResult":29}}""")));
			Check("buy action: Steam's readable no is a no - not tried again at the old address; one already open says so",
				(no.Answer is { Result: GamerFarm.Modules.BuyResult.Refused, Paid: 0, Leftover: false }) && (no.Web.Inner.Calls.Count == 0) && (already.Answer is { Result: GamerFarm.Modules.BuyResult.Refused, Leftover: true }),
				$"{no.Answer} {already.Answer}");

			// ── what it did: only a plain "closed, nothing bought" is nothing spent
			var silent = await Buy(w => { w.Actions.Enqueue(Ans(Placed)); w.NewStatus.Enqueue(NotYet); w.Actions.Enqueue(Ans("""{"data":1}""")); });
			Check("buy status: not bought, and nobody says whether it's open - taken back, and still unsure, never \"nothing spent\"",
				(silent.Answer is { Result: GamerFarm.Modules.BuyResult.Unsure, Paid: 10, Order: "5001" }) && silent.Web.Bodies[^1] == """{"m":"CancelBuyOrder","mp":["5001"]}""" && silent.Web.Musts[^1]
				&& !silent.Web.Inner.Calls.Any(static c => c.StartsWith("cancel", StringComparison.Ordinal)), $"{silent.Answer} {string.Join(",", silent.Web.All)}");
			var closed = await Buy(w => { w.Actions.Enqueue(Ans(Placed)); w.NewStatus.Enqueue(NotYet); w.Inner.Statuses.Enqueue(OldClosed); });
			Check("buy status: the new one doesn't say open or closed - the old address does, and closed with nothing bought is gone",
				closed.Answer.Result == GamerFarm.Modules.BuyResult.Gone, $"{closed.Answer} {string.Join(",", closed.Web.All)}");
			var oldCancel = await Buy(w => { w.Actions.Enqueue(Ans(Placed)); w.Actions.Enqueue(Ans("""{"data":2}""")); w.Inner.Statuses.Enqueue(OldOpen); w.Inner.AfterCancel = OldClosed; });
			Check("buy cancel: the new one didn't take it back - the old address does", (oldCancel.Answer.Result == GamerFarm.Modules.BuyResult.Gone) && oldCancel.Web.Inner.Calls.Contains("cancel:5001"),
				$"{oldCancel.Answer} {string.Join(",", oldCancel.Web.All)}");
			Check("buy status: asked as the page asks it, and it goes whatever the hourly cap says",
				Uri.UnescapeDataString(GamerFarm.Core.SteamCardMarket.StatusQuery("5001").PathAndQuery) == "/market/actions?q=QueryBuyOrderStatus&qp=[\"5001\"]"
				&& GamerFarm.Core.WebSession.MarketMust(GamerFarm.Core.SteamCardMarket.StatusQuery("5001"), null) && !GamerFarm.Core.WebSession.MarketMust(GamerFarm.Core.SteamCardMarket.BuyOrdersQuery(0), null));
			Check("market raw: 'fees' and one order by its number can be asked, nothing else with a colon",
				GamerFarm.Core.MarketRaw.Knows("fees") && GamerFarm.Core.MarketRaw.Knows("order:5001") && !GamerFarm.Core.MarketRaw.Knows("order:") && !GamerFarm.Core.MarketRaw.Knows("order:5x") && !GamerFarm.Core.MarketRaw.Knows("inventory"));
		} finally {
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}

/// <summary>A pretend market with the new actions too, the old addresses answered by <see cref="FakeMarketWeb"/>. Nothing reaches Steam.</summary>
sealed class ActionMarketWeb : GamerFarm.Core.IMarketWeb {
	public FakeMarketWeb Inner { get; } = new();

	/// <summary>The actions' answers in turn. Run out: not there (404).</summary>
	public Queue<GamerFarm.Core.WebSession.ActionAnswer> Actions { get; } = new();

	/// <summary>QueryBuyOrderStatus's answers in turn. Run out: the last one again.</summary>
	public Queue<string?> NewStatus { get; } = new();

	public List<string> Bodies { get; } = [];
	public List<bool> Musts { get; } = [];
	public IEnumerable<string> All => Bodies.Concat(Inner.Calls);
	private string? _last;

	public Task<GamerFarm.Core.WebSession.ActionAnswer> ActionAsync(string json, bool must, CancellationToken ct) {
		Bodies.Add(json);
		Musts.Add(must);

		return Task.FromResult(Actions.Count > 0 ? Actions.Dequeue() : new GamerFarm.Core.WebSession.ActionAnswer(null, 404, false, true));
	}

	public Task<string?> GetAsync(Uri url, CancellationToken ct) {
		if (!url.Query.Contains("QueryBuyOrderStatus", StringComparison.Ordinal)) {
			return Inner.GetAsync(url, ct);
		}

		if (NewStatus.Count > 0) {
			_last = NewStatus.Dequeue();
		}

		return Task.FromResult(_last);
	}

	public Task<(string? Body, bool Sent)> PostAsync(Uri url, Dictionary<string, string> form, Uri? referer, CancellationToken ct) => Inner.PostAsync(url, form, referer, ct);
	public string SessionId => Inner.SessionId;
	public bool CanConfirm => Inner.CanConfirm;
	public Task<(bool Ok, IReadOnlyList<GamerFarm.Core.Confirmations.Item> Items)> ConfirmationsAsync(CancellationToken ct) => Inner.ConfirmationsAsync(ct);
	public Task<bool> ActAsync(GamerFarm.Core.Confirmations.Item item, bool accept, CancellationToken ct) => Inner.ActAsync(item, accept, ct);
	public Task DelayAsync(TimeSpan wait, CancellationToken ct) => Inner.DelayAsync(wait, ct);
}
