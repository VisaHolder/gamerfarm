using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── 'wake' just before bed, and a Mac set to Simplified Chinese outside mainland China ─────────────
internal static void Block150() {
	Check("wake: with bed closer than the shortest sitting it stays up for one (a plain wake started nothing and was done for the day)",
		GamerFarm.Modules.HumanMode.WakeStaysUp(false, true, false, true) && !GamerFarm.Modules.HumanMode.WakeStaysUp(false, true, false, false)
		&& GamerFarm.Modules.HumanMode.WakeStaysUp(true, true, false, false) && GamerFarm.Modules.HumanMode.WakeStaysUp(false, false, false, false)
		&& GamerFarm.Modules.HumanMode.WakeStaysUp(false, true, true, false));
	string wakeSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "HumanMode.cs")).Replace("\r\n", "\n");
	Check("wake: WakeNow asks whether bed is too close, by the same rule a new game is held back by",
		wakeSrc.Contains("bool bedClose = !lastNight && BedTooCloseToStart(false, (PlanBed() - now).TotalMinutes, Bot.Cfg.SessionMinMinutes);", StringComparison.Ordinal)
		&& wakeSrc.Contains("if (WakeStaysUp(lastNight, InPlannedHours(now), _playedMinutesToday >= _targetMinutes, bedClose)) {", StringComparison.Ordinal));
	Check("language: a script said outright beats the region - zh-Hans-HK, zh-Hans-TW and zh-Hans-MO are Simplified",
		GamerFarm.Config.SystemLanguage.FromLocale("zh-Hans-HK") == "zh-CN" && GamerFarm.Config.SystemLanguage.FromLocale("zh-Hans-TW") == "zh-CN"
		&& GamerFarm.Config.SystemLanguage.FromLocale("zh-Hans-MO") == "zh-CN" && GamerFarm.Config.SystemLanguage.FromLocale("zh-Hant-HK") == "en"
		&& GamerFarm.Config.SystemLanguage.FromLocale("zh-HK") == "en"
		&& GamerFarm.Config.SystemLanguage.FromAppleLanguages("(\n    \"zh-Hans-HK\",\n    en\n)\n") == "zh-CN");
}

// ── a night's sleep is "Sleeps at least" (6-9 hours by default): a 05:23 bedtime no longer gets up at 09:31 ─────
internal static void Block151() {
	MethodInfo rollSleep = typeof(GamerFarm.Modules.HumanMode).GetMethod("RollDay", BindingFlags.NonPublic | BindingFlags.Static)!;
	DateTime day = new(2026, 10, 4);
	DateTime lateBed = new(2026, 10, 4, 5, 23, 0);

	int Earliest(GamerFarm.Config.BotConfig cfg) {
		int earliest = int.MaxValue;

		for (int seed = 0; seed < 400; seed++) {
			object roll = rollSleep.Invoke(null, [cfg, day, 75, true, lateBed, new Random(seed)])!;
			earliest = Math.Min(earliest, (int) roll.GetType().GetProperty("WakeMinute")!.GetValue(roll)!);
		}

		return earliest;
	}

	int byDefault = Earliest(new GamerFarm.Config.BotConfig { LegitMode = true });
	int longer = Earliest(new GamerFarm.Config.BotConfig { LegitMode = true, SleepMinHours = 8, SleepMaxHours = 10 });
	Check("sleep: after a 05:23 bedtime the next day starts 6 hours later at the earliest by default (it was 4)", byDefault >= (5 * 60) + 23 + (6 * 60), $"earliest {byDefault / 60:00}:{byDefault % 60:00}");
	Check("sleep: \"Sleeps at least\" 8 holds it to 13:23 at the earliest", longer >= (5 * 60) + 23 + (8 * 60), $"earliest {longer / 60:00}:{longer % 60:00}");
	Check("sleep: a range typed backwards still reads lowest to highest", GamerFarm.Modules.HumanMode.SleepMinutes(new GamerFarm.Config.BotConfig { SleepMinHours = 9, SleepMaxHours = 6 }) == (360, 540));
}

// ── plugin comments (rep4rep): the profile is looked at first - no comment box for this account, no post and no strike ─────────
internal static void Block152() {
	const BindingFlags lookAny = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
	MethodInfo lookRead = typeof(GamerFarm.Plugins.Comments).GetMethod("ReadCommentBox", lookAny)!;
	const ulong lookViewer = 76561190000000001, lookTarget = 76561190000000002;   // below Steam's first real account id
	string LookBox(string? html, ulong onProfile = lookTarget, ulong asAccount = lookViewer) => lookRead.Invoke(null, [html, onProfile, asAccount])!.ToString()!;

	// Built from the shape of real steamcommunity.com profile pages, with made-up ids and names (public repo).
	string lookSamples = Path.Combine(AppContext.BaseDirectory, "samples");
	string LookSample(string kind) => File.ReadAllText(Path.Combine(lookSamples, $"r4r-profile-{kind}.html"));
	string boxOpen = LookSample("open"), boxFriend = LookSample("friend"), boxStranger = LookSample("friendsonly"), boxPrivate = LookSample("private"), boxOdd = LookSample("odd");
	string signedIn = $"g_steamID = \"{lookViewer}\";";

	Check("rep4rep look: comments open - the box is there, it posts", LookBox(boxOpen) == "Open", LookBox(boxOpen));
	Check("rep4rep look: friends-only and this account IS a friend - Steam shows it the box, it posts", LookBox(boxFriend) == "Open", LookBox(boxFriend));
	Check("rep4rep look: friends-only and NOT a friend - no box, skipped", LookBox(boxStranger) == "Closed", LookBox(boxStranger));
	Check("rep4rep look: a private profile - no box, skipped", LookBox(boxPrivate) == "Closed", LookBox(boxPrivate));
	Check("rep4rep look: Steam's error page isn't a profile - unreadable, so it posts as before", LookBox(boxOdd) == "Unreadable", LookBox(boxOdd));
	Check("rep4rep look: nothing came back - unreadable", LookBox(null) == "Unreadable" && LookBox("") == "Unreadable");
	Check("rep4rep look: a signed-out page shows nobody the box - it says nothing, so it posts as before",
		boxOpen.Contains(signedIn, StringComparison.Ordinal)
		&& LookBox(boxOpen.Replace(signedIn, "g_steamID = false;", StringComparison.Ordinal)) == "Unreadable"
		&& LookBox(boxStranger.Replace(signedIn, "g_steamID = false;", StringComparison.Ordinal)) == "Unreadable");
	Check("rep4rep look: a page signed in as another account, or about another profile, says nothing either",
		LookBox(boxStranger, asAccount: 76561190000000009) == "Unreadable" && LookBox(boxStranger, onProfile: 76561190000000009) == "Unreadable");
	Check("rep4rep look: a box Steam renders with only its class still counts as open",
		LookBox(boxStranger.Replace("<div style=\"\" class=\"commentthread_comment_container\"", "<textarea class=\"commentthread_textarea\"></textarea><div style=\"\" class=\"commentthread_comment_container\"", StringComparison.Ordinal)) == "Open");

	bool lookRealIds = Directory.GetFiles(lookSamples, "r4r-profile-*.html").Any(file =>
		System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), @"7656\d{13}").Any(id => ulong.Parse(id.Value) >= 76561197960265728));
	Check("rep4rep look: the saved samples carry no real Steam ids", !lookRealIds);

	string cLook = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Plugins", "Comments.cs")).Replace("\r\n", "\n");
	int cPost = cLook.IndexOf("internal static async Task<PluginCommentResult> PostAsync(", StringComparison.Ordinal);
	string cBody = cPost > 0 ? cLook[cPost..cLook.IndexOf("// ── is the comment box there?", cPost, StringComparison.Ordinal)] : "";
	Check("plugin comments: the post looks first, inside its turn, and a closed profile sends nothing",
		(cBody.IndexOf("a.Posting.WaitAsync(0, ct)", StringComparison.Ordinal) is > 0 and int turn) && (cBody.IndexOf("await ClosedAsync(", StringComparison.Ordinal) is > 0 and int look)
		&& (cBody.IndexOf("await SendAsync(", StringComparison.Ordinal) is > 0 and int send) && (turn < look) && (look < send)
		&& cBody[look..send].Contains("return new PluginCommentResult(PluginCommentOutcome.CommentsClosed);", StringComparison.Ordinal));
}

// ── inventory value moves live: each price that lands is in the total and off the "still pricing" count at once ─────
internal static async Task Block153Async() {
	const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig liveBefore = GamerFarm.Config.Live.Global;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-liveinv-" + Guid.NewGuid().ToString("N"));
	Type invT = typeof(GamerFarm.Core.InventoryValue);
	MethodInfo remember = typeof(GamerFarm.PriceBook).GetMethod("Remember", All)!;
	string tag = Guid.NewGuid().ToString("N")[..8];
	string A = "live-a-" + tag, B = "live-b-" + tag, C = "live-c-" + tag;
	const uint Game = 990001, Skipped = 990002;

	try {
		GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { MarketGapSeconds = 10 };
		var lbot = new GamerFarm.Core.Bot("harness-liveinv", new GamerFarm.Config.BotConfig { InventoryIgnoreGames = [Skipped] });
		GamerFarm.Core.InventoryValue inv = lbot.Inventory;

		// What a read found, as the snapshot a read leaves behind: 3 of A and 2 of B in a game, 1 of C in a skipped one.
		void Holds(int countA) {
			Directory.CreateDirectory(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state"));
			File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "invvalue-harness-liveinv.json"), System.Text.Json.JsonSerializer.Serialize(new {
				ReadAt = DateTime.UtcNow.Ticks,
				Games = new object[] {
					new { App = Game, Game = "Live Game", Items = new Dictionary<string, int[]> { [A] = [countA, 5], [B] = [2, 5] } },
					new { App = Skipped, Game = "Skipped Game", Items = new Dictionary<string, int[]> { [C] = [1, 5] } }
				}
			}));
			invT.GetMethod("LoadSnapshot", All)!.Invoke(inv, [TimeSpan.FromHours(6)]);
			invT.GetMethod("Recount", All)!.Invoke(inv, []);
		}

		void Price(uint app, string hash, decimal usd) => remember.Invoke(null, [app, hash, usd]);

		Holds(3);
		bool startsAtNothing = (inv.Total == 0) && (inv.Pending == 2);

		Price(Game, A, 1.50m);
		bool firstLanded = (inv.Total == 4.50m) && (inv.Pending == 1) && (inv.ByGame.First(g => g.AppId == Game).Value == 4.50m);
		Check("live inventory: a price landing adds quantity x price and takes one off the count at once", startsAtNothing && firstLanded, $"{inv.Total} / {inv.Pending}");

		// A failed lookup: the market is pausing, so the book returns nothing - nothing counts as priced.
		Type pb = typeof(GamerFarm.PriceBook);
		FieldInfo coolUntil = pb.GetField("_coolUntil", All)!;
		pb.GetField("_coolLoaded", All)!.SetValue(null, true);
		object coolBefore = coolUntil.GetValue(null)!;
		coolUntil.SetValue(null, DateTime.UtcNow.AddMinutes(15));
		decimal? failed = await GamerFarm.PriceBook.FetchAsync(Game, B, CancellationToken.None);
		coolUntil.SetValue(null, coolBefore);
		Check("live inventory: a failed lookup changes neither the total nor the count", (failed == null) && (inv.Total == 4.50m) && (inv.Pending == 1), $"{inv.Total} / {inv.Pending}");

		Price(Skipped, C, 100m);
		Price(Game, "not-held-" + tag, 50m);
		Check("live inventory: a price for a skipped game or for something not held moves nothing", (inv.Total == 4.50m) && (inv.Pending == 1), $"{inv.Total} / {inv.Pending}");

		Price(Game, B, 0.25m);
		Price(Game, A, 2.00m);   // asked again later: moves by the difference, not by the whole price again
		Check("live inventory: the last price empties the count; a price asked again moves by the difference", (inv.Total == 6.50m) && (inv.Pending == 0), $"{inv.Total} / {inv.Pending}");

		invT.GetMethod("Recount", All)!.Invoke(inv, []);
		bool sameAfterRecount = (inv.Total == 6.50m) && (inv.Pending == 0);
		Holds(1);   // a full read finds one A now (two traded away)
		Check("live inventory: a full recount replaces the running total - nothing counted twice", sameAfterRecount && (inv.Total == 2.50m) && (inv.Pending == 0), $"{inv.Total} / {inv.Pending}");

		// Many prices landing from several threads while recounts run alongside: every one is counted exactly once.
		string[] many = [.. Enumerable.Range(0, 200).Select(i => $"live-m{i}-{tag}")];
		File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "invvalue-harness-liveinv.json"), System.Text.Json.JsonSerializer.Serialize(new {
			ReadAt = DateTime.UtcNow.Ticks,
			Games = new object[] { new { App = Game, Game = "Live Game", Items = many.ToDictionary(static h => h, static _ => new[] { 2, 5 }) } }
		}));
		invT.GetMethod("LoadSnapshot", All)!.Invoke(inv, [TimeSpan.FromHours(6)]);
		invT.GetMethod("Recount", All)!.Invoke(inv, []);
		int pendingBefore = inv.Pending;
		using (CancellationTokenSource stopRecounts = new()) {
			Task recounts = Task.Run(() => {
				while (!stopRecounts.IsCancellationRequested) {
					invT.GetMethod("Recount", All)!.Invoke(inv, []);
				}
			});
			Parallel.ForEach(many, h => Price(Game, h, 0.10m));
			stopRecounts.Cancel();
			await recounts;
		}
		Check("live inventory: 200 prices from many threads while it recounts - the total and count are exact", (pendingBefore == 200) && (inv.Total == 40.00m) && (inv.Pending == 0), $"{pendingBefore} -> {inv.Total} / {inv.Pending}");

		// The currency changed: a price in the new one starts the total again from the book, as a recount always did.
		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { MarketGapSeconds = 10, MarketCurrency = 3 };
		Price(Game, many[0], 1.00m);
		Check("live inventory: a price in a new currency starts again - nothing in the old one mixed in", (inv.Total == 2.00m) && (inv.Pending == 199), $"{inv.Total} / {inv.Pending}");

		Check("live inventory: the time left reads ~25m, ~2h or ~3h, nothing when done",
			(GamerFarm.Core.InventoryValue.Eta(150, 10) == "~25m") && (GamerFarm.Core.InventoryValue.Eta(720, 10) == "~2h")
			&& (GamerFarm.Core.InventoryValue.Eta(931, 10) == "~3h") && (GamerFarm.Core.InventoryValue.Eta(1, 10) == "~1m")
			&& (GamerFarm.Core.InventoryValue.Eta(0, 10) == "") && (GamerFarm.Core.InventoryValue.Eta(60, 600) == "~1h")
			&& (GamerFarm.Core.InventoryValue.EtaSeconds(931) == 9310),
			$"{GamerFarm.Core.InventoryValue.Eta(150, 10)} {GamerFarm.Core.InventoryValue.Eta(720, 10)} {GamerFarm.Core.InventoryValue.Eta(931, 10)}");

		string appJs = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot", "app.js")).Replace("\r\n", "\n");
		Check("live inventory: the tile says pricing, how many items, about how many requests and how long - or that Steam asked it to wait",
			appJs.Contains("return tf('pricing · {0} · {1} · {2}', things, requests === 1 ? t('about 1 request') : tf('about {0} requests', requests), eta(secs));", StringComparison.Ordinal)
			&& appJs.Contains("if (paused) return tf('pricing · {0} · Steam asked it to wait until {1}', things, clock(paused));", StringComparison.Ordinal)
			&& appJs.Contains("const mins = Math.ceil(secs / 60);\n  return '~' + (mins < 60 ? mins + t('m') : Math.round(mins / 60) + t('h'));", StringComparison.Ordinal)
			&& appJs.Contains("state.InventoryPending > 0 ? pricingLine(state.InventoryPending, state.InventoryRequests, state.InventoryEtaSeconds, state.InventoryPausedUntil, state.InventoryStale) : ''", StringComparison.Ordinal));
	} finally {
		GamerFarm.Config.Live.Global = liveBefore;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		try {
			Directory.Delete(tmpRoot, true);
		} catch (IOException) {
		}
	}
}

// ── prices by the page: a whole game's cards, or every wear of a skin, from one market search ─────────────────────────
internal static async Task Block154Async() {
	const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
	Type pb = typeof(GamerFarm.PriceBook);
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig liveBefore = GamerFarm.Config.Live.Global;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-page-prices-" + Guid.NewGuid().ToString("N"));
	FieldInfo httpF = pb.GetField("Http", All)!, httpBF = pb.GetField("HttpB", All)!;
	object httpBefore = httpF.GetValue(null)!, httpBBefore = httpBF.GetValue(null)!;
	PropertyInfo gapP = pb.GetProperty("GapForTests", All)!;
	FieldInfo askedF = pb.GetField("Asked", All)!;
	FieldInfo coolUntilF = pb.GetField("_coolUntil", All)!, coolMinutesF = pb.GetField("_coolSeconds", All)!, saidF = pb.GetField("_saidRefused", All)!;
	int Asked() => (int) askedF.GetValue(null)!;
	string tag = Guid.NewGuid().ToString("N")[..6];

	// A pretend market: listings per (search app), each with what the search can filter on, most listed first as Steam
	// sorts them. Pages of ten, as Steam sends signed out whatever count is asked for.
	int fakePage = 10;
	List<(uint App, uint Game, int Class, int Border, string Hash, int Cents, int Listings)> market = [];
	string Json(object o) => System.Text.Json.JsonSerializer.Serialize(o);
	HttpResponseMessage Answer(HttpRequestMessage request) {
		string url = Uri.UnescapeDataString(SteamSearch.Query(request).TrimStart('?'));
		Dictionary<string, List<string>> q = [];
		foreach (string part in url.Split('&')) {
			int eq = part.IndexOf('=');
			string k = eq < 0 ? part : part[..eq], v = eq < 0 ? "" : part[(eq + 1)..];
			if (!q.TryGetValue(k, out List<string>? list)) q[k] = list = [];
			list.Add(v);
		}
		string One(string k) => q.TryGetValue(k, out List<string>? v) ? v[0] : "";
		uint app = uint.Parse(One("appid"));

		if (request.RequestUri!.AbsolutePath.StartsWith("/market/priceoverview", StringComparison.Ordinal)) {
			var hit = market.FirstOrDefault(m => (m.App == app) && (m.Hash == One("market_hash_name")));
			return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(hit.Hash == null ? "{\"success\":false}"
				: Json(new { success = true, lowest_price = $"${hit.Cents / 100m:0.00}", median_price = $"${(hit.Cents - 1) / 100m:0.00}" })) };
		}

		IEnumerable<(uint App, uint Game, int Class, int Border, string Hash, int Cents, int Listings)> found = market.Where(m => m.App == app);
		if (q.TryGetValue("category_Game", out List<string>? games)) found = found.Where(m => games.Contains($"app_{m.Game}"));
		if (q.TryGetValue("category_item_class", out List<string>? classes)) found = found.Where(m => classes.Contains($"item_class_{m.Class}"));
		if (q.TryGetValue("category_cardborder", out List<string>? borders)) found = found.Where(m => (m.Class == 2) && borders.Contains($"cardborder_{m.Border}"));
		if (One("q") is { Length: > 0 } words) found = found.Where(m => words.Split(' ').All(w => m.Hash.Contains(w, StringComparison.OrdinalIgnoreCase)));
		var all = found.OrderByDescending(static m => m.Listings).ToList();
		int start = int.Parse(One("start"));
		return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(Json(new {
			success = true, start, pagesize = fakePage, total_count = all.Count,
			results = all.Skip(start).Take(fakePage).Select(m => new { name = m.Hash, hash_name = m.Hash, sell_listings = m.Listings, sell_price = m.Cents, sell_price_text = "", app_name = "Steam" })
		})) };
	}
	bool refuse = false;
	List<DateTime> sent = [];
	FakePing fake = new((request, _) => {
		lock (sent) {
			sent.Add(DateTime.UtcNow);
		}
		return Task.FromResult(refuse ? new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests) : Answer(request));
	});
	MethodInfo setPrice = typeof(GamerFarm.Core.LevelPlanner).GetMethod("PriceAsync", All)!;
	string plannerSrc0() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "LevelPlanner.cs")).Replace("\r\n", "\n");
	async Task<(object? Set, bool Asked)> PlannerPrice(GamerFarm.Core.Bot b, uint app) {
		Task t = (Task) setPrice.Invoke(null, [b, app, CancellationToken.None])!;
		await t;
		object result = t.GetType().GetProperty("Result")!.GetValue(t)!;
		return (result.GetType().GetField("Item1")!.GetValue(result), (bool) result.GetType().GetField("Item2")!.GetValue(result)!);
	}

	try {
		GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { MarketGapSeconds = 8 };
		httpF.SetValue(null, new HttpClient(fake));
		httpBF.SetValue(null, new HttpClient(fake));   // both ways answered here
		gapP.SetValue(null, 0d);
		coolUntilF.SetValue(null, DateTime.MinValue);
		coolMinutesF.SetValue(null, 0);
		pb.GetField("_coolLoaded", All)!.SetValue(null, true);
		pb.GetField("_checkFirst", All)!.SetValue(null, false);   // counted from a market that has answered before
		pb.GetField("_refusedInRow", All)!.SetValue(null, 0);
		pb.GetField("_searchOffUntil", All)!.SetValue(null, DateTime.MinValue);
		var planner = new GamerFarm.Core.Bot("harness-planner", new GamerFarm.Config.BotConfig());

		// The planner's account has a signed-in session that answers here - so a request through it would be counted,
		// never sent. Every price is read signed out: this stays at nothing.
		var plannerWeb = (GamerFarm.Core.WebSession) typeof(GamerFarm.Core.Bot).GetProperty("Web", All)!.GetValue(planner)!;
		FakePing plannerSession = new((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) {
			Content = new StringContent("""{"success":true,"pagesize":100,"total_count":0,"results":[]}""")
		}));
		typeof(GamerFarm.Core.WebSession).GetField("_http", All)!.SetValue(plannerWeb, new HttpClient(plannerSession));
		string plannerExp = DateTimeOffset.UtcNow.AddHours(20).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
		plannerWeb.Init(76561190000000002, "e30." + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("{\"exp\":" + plannerExp + "}")).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".x");

		// 1. Reading a search page (made-up names): what's for sale is priced, what isn't is left for priceoverview.
		var page1 = GamerFarm.PriceBook.ParseSearch("""{"success":true,"start":0,"pagesize":10,"total_count":23,"results":[{"hash_name":"111-Fake Hero (Trading Card)","sell_listings":40,"sell_price":12},{"hash_name":"111-:fakesmile:","sell_listings":0,"sell_price":0},{"hash_name":"111-Fake Hills (Profile Background)","sell_listings":3,"sell_price":45}]}""");
		Check("market search: a page gives the total, the page size and the lowest listing of each item for sale",
			page1 is { Total: 23, PageSize: 10, Count: 3 } p && (p.Prices.Count == 2) && (p.Prices[0] == ("111-Fake Hero (Trading Card)", 12)) && (p.Prices[1] == ("111-Fake Hills (Profile Background)", 45))
			&& (GamerFarm.PriceBook.ParseSearch("""{"success":false}""") == null) && (GamerFarm.PriceBook.ParseSearch("<html>") == null)
			&& (GamerFarm.PriceBook.ParseSearch("""{"success":true,"total_count":0,"results":[]}""") is { Count: 0 }));

		// 2. Which items share a search.
		Check("market search: a game's Steam items share one search; every wear and StatTrak of a skin share one; anything else is alone",
			(GamerFarm.PriceBook.GroupOf(753, "111-Fake Hero (Trading Card)")?.Key == "753:111") && (GamerFarm.PriceBook.GroupOf(753, "111-:fakesmile:")?.Key == "753:111")
			&& (GamerFarm.PriceBook.GroupOf(753, "753-Sack of Gems") == null)
			&& (GamerFarm.PriceBook.GroupOf(730, "StatTrak™ Fake-9 | Testline (Field-Tested)")?.Key == "730:Fake-9 | Testline")
			&& (GamerFarm.PriceBook.GroupOf(730, "★ StatTrak™ Fake Knife | Testfade (Factory New)")?.Key == "730:Fake Knife | Testfade")
			&& (GamerFarm.PriceBook.GroupOf(730, "Fake Case 3") == null));

		List<(uint App, string Hash)> L(params (uint, string)[] items) => [.. items];
		var normalOnly = GamerFarm.PriceBook.NextAsk(L((753, "222-A (Trading Card)"), (753, "222-B (Trading Card)")));
		var mixed = GamerFarm.PriceBook.NextAsk(L((753, "222-A (Trading Card)"), (753, "222-Hills (Profile Background)")));
		var skin = GamerFarm.PriceBook.NextAsk(L((730, "Fake-9 | Testline (Field-Tested)"), (730, "StatTrak™ Fake-9 | Testline (Minimal Wear)")));
		var alone = GamerFarm.PriceBook.NextAsk(L((753, "222-A (Trading Card)"), (753, "333-B (Trading Card)")));
		Check("market search: narrowed to the kinds wanted - normal cards alone also by border; a skin asked alone (2.0.6: the new search groups its wears); one item asked alone",
			(normalOnly.Search == "/market/search?appid=753&category_Game=app_222&category_item_class=item_class_2&category_cardborder=cardborder_0")
			&& (mixed.Search == "/market/search?appid=753&category_Game=app_222&category_item_class=item_class_2&category_item_class=item_class_3")
			&& (skin.Search == null) && (skin.Hash == "Fake-9 | Testline (Field-Tested)")
			&& (alone.Search == null) && (alone.Hash == "222-A (Trading Card)"),
			$"{normalOnly.Search} / {mixed.Search} / {skin.Search} / {alone.Search}");

		// 3. Through the pretend market.
		uint g1 = 5100;
		for (int i = 0; i < 9; i++) market.Add((753, g1, 2, 0, $"{g1}-Card{i}-{tag} (Trading Card)", 5 + i, 100));
		for (int i = 0; i < 9; i++) market.Add((753, g1, 2, 1, $"{g1}-Card{i}-{tag} (Foil Trading Card)", 50 + i, 10));
		for (int i = 0; i < 5; i++) market.Add((753, g1, 3, 0, $"{g1}-Bg{i}-{tag} (Profile Background)", 20 + i, 30));
		market.Add((730, 0, 0, 0, $"Fake-9 | Line{tag} (Field-Tested)", 3488, 900));
		market.Add((730, 0, 0, 0, $"StatTrak™ Fake-9 | Line{tag} (Minimal Wear)", 41609, 9));
		market.Add((730, 0, 0, 0, $"Fake-9 | Line{tag} (Battle-Scarred)", 2629, 80));
		market.Add((730, 0, 0, 0, $"Fake Case {tag}", 77, 5000));

		List<(uint App, string Hash)> wanted = [
			(753, $"{g1}-Card0-{tag} (Trading Card)"), (753, $"{g1}-Card3-{tag} (Trading Card)"), (753, $"{g1}-Card8-{tag} (Trading Card)"),
			(753, $"{g1}-Gone-{tag} (Trading Card)"),   // not on the market at all: the search won't have it
			(730, $"Fake-9 | Line{tag} (Field-Tested)"), (730, $"StatTrak™ Fake-9 | Line{tag} (Minimal Wear)"), (730, $"Fake Case {tag}")];
		int before = Asked();
		bool done = await GamerFarm.PriceBook.PriceAsync(wanted, 100, CancellationToken.None);
		int used = Asked() - before;
		// 2.0.6: the new search shows a skin's wears as one result, so each wear is its own priceoverview.
		Check("market search: 3 cards, 2 wears of a skin, a case and one unlisted card - 5 requests, not 7, every one priced",
			done && (used == 5) && wanted.All(w => !GamerFarm.PriceBook.NeedsRefresh(w.App, w.Hash)) && (fake.Calls == used), $"{used} requests");
		Check("market search: every price a page returns is kept, asked for or not; lowest listing everywhere",
			(GamerFarm.PriceBook.Known(753, $"{g1}-Card5-{tag} (Trading Card)") == 0.10m) && (GamerFarm.PriceBook.Known(753, $"{g1}-Card8-{tag} (Trading Card)") == 0.13m)
			&& (GamerFarm.PriceBook.Known(730, $"Fake-9 | Line{tag} (Battle-Scarred)") == null) && (GamerFarm.PriceBook.Known(730, $"Fake Case {tag}") == 0.77m)
			&& (GamerFarm.PriceBook.Known(753, $"{g1}-Gone-{tag} (Trading Card)") == 0m));

		// The same items for a second account, and items a page already priced for the first: nothing is asked again.
		before = Asked();
		await GamerFarm.PriceBook.PriceAsync([.. wanted, (753, $"{g1}-Card5-{tag} (Trading Card)")], 100, CancellationToken.None);
		Check("market search: the same items again, or ones another search priced - no request at all", Asked() == before, $"{Asked() - before}");

		// Read on only while the pages left are fewer than the items left: two foils that aren't on the first of three
		// pages are asked one each, not by reading two more pages.
		for (int i = 0; i < 25; i++) market.Add((753, 5200, 2, 1, $"5200-Filler{i}-{tag} (Foil Trading Card)", 1, 50));
		market.Add((753, 5200, 2, 1, $"5200-Late1-{tag} (Foil Trading Card)", 300, 2));   // fewest listed: on the last page
		market.Add((753, 5200, 2, 1, $"5200-Late2-{tag} (Foil Trading Card)", 301, 2));
		before = Asked();
		await GamerFarm.PriceBook.PriceAsync([(753, $"5200-Late1-{tag} (Foil Trading Card)"), (753, $"5200-Late2-{tag} (Foil Trading Card)")], 100, CancellationToken.None);
		Check("market search: two items on a 3-page search - one page, then one each rather than two more pages",
			(Asked() - before == 3) && (GamerFarm.PriceBook.Known(753, $"5200-Late2-{tag} (Foil Trading Card)") == 3.01m), $"{Asked() - before}");

		// 4. Told 429 by the way that was answering a moment ago - the market's limit: it stops at once, says until when,
		// and asks nothing more until then.
		refuse = true;
		before = Asked();
		bool stopped = !await GamerFarm.PriceBook.PriceAsync([(730, $"Nothing Yet {tag}")], 100, CancellationToken.None);
		bool paused = GamerFarm.PriceBook.PausedUntil is { } until && (until > DateTime.UtcNow.AddSeconds(85));
		bool quiet = !await GamerFarm.PriceBook.PriceAsync([(730, $"Nothing Yet {tag}")], 100, CancellationToken.None);
		Check("market: a 429 from the way that was answering stops pricing after that one request, pauses every market request and says until when",
			stopped && paused && quiet && (Asked() - before == 1), $"{Asked() - before} requests");
		refuse = false;
		coolUntilF.SetValue(null, DateTime.MinValue);
		coolMinutesF.SetValue(null, 0);
		saidF.SetValue(null, false);
		pb.GetField("_checkFirst", All)!.SetValue(null, false);
		GamerFarm.Core.Limiters.Remember("market", DateTime.MinValue, 0);

		// 5. The gap is between EVERY request, search pages included.
		gapP.SetValue(null, 0.3d);
		market.Add((730, 0, 0, 0, $"Gap One {tag}", 5, 5));
		market.Add((730, 0, 0, 0, $"Gap Two {tag}", 5, 5));
		var watch = System.Diagnostics.Stopwatch.StartNew();
		await GamerFarm.PriceBook.PriceAsync([(730, $"Gap One {tag}"), (730, $"Gap Two {tag}")], 100, CancellationToken.None);
		Check("market: the gap is kept between every request - give or take a quarter", watch.Elapsed >= TimeSpan.FromSeconds(0.22), $"{watch.ElapsedMilliseconds}ms for 2");

		// The level planner's card set prices ask in the SAME queue: one gap between all of them, not two paces side by side.
		uint setGame = 5300;
		for (int i = 0; i < 6; i++) market.Add((753, setGame, 2, 0, $"{setGame}-Set{i}-{tag} (Trading Card)", 7 + i, 200));
		market.Add((730, 0, 0, 0, $"Gap Three {tag}", 5, 5));
		market.Add((730, 0, 0, 0, $"Gap Four {tag}", 5, 5));
		lock (sent) sent.Clear();
		before = Asked();
		Task<(object? Set, bool Asked)> planning = PlannerPrice(planner, setGame);
		Task pricing = GamerFarm.PriceBook.PriceAsync([(730, $"Gap Three {tag}"), (730, $"Gap Four {tag}")], 100, CancellationToken.None);
		await Task.WhenAll(planning, pricing);
		List<DateTime> times;
		lock (sent) times = [.. sent.Order()];
		bool spaced = times.Zip(times.Skip(1)).All(static p => p.Second - p.First >= TimeSpan.FromSeconds(0.22));
		Check("level planner: its market searches and the pricing queue keep one gap between all of them",
			(planning.Result.Set != null) && (times.Count == 3) && (Asked() - before == 3) && spaced,
			string.Join(", ", times.Zip(times.Skip(1)).Select(static p => $"{(p.Second - p.First).TotalMilliseconds:0}ms")));
		Check("level planner: its market reads go signed out - nothing through the account's session",
			(plannerSession.Calls == 0) && (fake.Calls > 0), $"{plannerSession.Calls} through the session");
		Check("level planner: the card prices its search saw are in the price book - pricing won't ask for them again",
			(GamerFarm.PriceBook.Known(753, $"{setGame}-Set3-{tag} (Trading Card)") == 0.10m) && !GamerFarm.PriceBook.NeedsRefresh(753, $"{setGame}-Set5-{tag} (Trading Card)"));
		gapP.SetValue(null, 0d);

		// Told 429 by a price lookup: the planner asks nothing until the pause is over - and says it asked nothing, so no
		// lookup of its budget is spent on it.
		refuse = true;
		before = Asked();
		await GamerFarm.PriceBook.PriceAsync([(730, $"Refused Thing {tag}")], 100, CancellationToken.None);
		(object? noSet, bool noSetAsked) = await PlannerPrice(planner, 5301);
		Check("level planner: while the market's pause stands it asks nothing, and says so", (noSet == null) && !noSetAsked && (Asked() - before == 1) && (GamerFarm.PriceBook.PausedUntil != null), $"{Asked() - before}");

		// 'levelup' asked meanwhile: it says when the market can be asked, and works nothing out - nothing cached either.
		Type plannerT = typeof(GamerFarm.Core.LevelPlanner);
		var plans = (System.Collections.IDictionary) plannerT.GetField("Plans", All)!.GetValue(null)!;
		var working = (HashSet<string>) plannerT.GetField("Working", All)!.GetValue(null)!;
		int callsBefore = fake.Calls;
		string duringPause = GamerFarm.Core.LevelPlanner.Ask(planner, 60);
		string pauseClock = GamerFarm.PriceBook.PausedUntil!.Value.ToLocalTime().ToString("HH:mm");
		bool nothingKept;
		lock (plans) nothingKept = !plans.Contains(planner.Name) && !working.Contains(planner.Name);
		Check("levelup: during the market's pause it says so and when it can be asked - nothing worked out, nothing cached, nothing sent",
			duringPause.Contains("Steam asked the market lookups to wait - try again after " + pauseClock, StringComparison.Ordinal) && nothingKept && (fake.Calls == callsBefore),
			duringPause);
		Check("levelup: a plan that met a market that didn't answer isn't kept - shown once, then worked out again",
			plannerSrc0().Contains("if (set == null) {\n\t\t\t\treturn (Stopped(bot), false);", StringComparison.Ordinal)
			&& plannerSrc0().Contains("if (done.Once) {\n\t\t\t\t\tPlans.Remove(bot.Name);", StringComparison.Ordinal));
		refuse = false;
		coolUntilF.SetValue(null, DateTime.MinValue);
		coolMinutesF.SetValue(null, 0);
		saidF.SetValue(null, false);
		pb.GetField("_checkFirst", All)!.SetValue(null, false);
		GamerFarm.Core.Limiters.Remember("market", DateTime.MinValue, 0);
		string plannerSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "LevelPlanner.cs"));
		Check("level planner: no pace of its own left - every market request goes through the price book",
			!plannerSrc.Contains("Task.Delay", StringComparison.Ordinal) && !plannerSrc.Contains("Web.GetAsync", StringComparison.Ordinal)
			&& plannerSrc.Contains("PriceBook.MarketGetAsync(", StringComparison.Ordinal) && !plannerSrc.Contains("bot.Web, ct", StringComparison.Ordinal));
		Check("level planner: still read signed out after a 429 - nothing through the account's session", plannerSession.Calls == 0, $"{plannerSession.Calls}");

		// Searches never use a session: no way to hand one in, and nothing in the price book picks an account's.
		string bookSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "PriceBook.cs"));
		Check("market: every price search and lookup is signed out - no session can be passed in or picked",
			pb.GetMethods(All).Where(static m => m.Name is "MarketGetAsync" or "AskLockedAsync" or "SearchLockedAsync" or "FetchLockedAsync")
				.All(static m => m.GetParameters().All(static p => p.ParameterType != typeof(GamerFarm.Core.WebSession)))
			&& (pb.GetMethod("SearchSession", All) == null) && (pb.GetProperty("SignedOutForTests", All) == null)
			&& !bookSrc.Contains("BotManager", StringComparison.Ordinal) && !bookSrc.Contains(".Web", StringComparison.Ordinal)
			&& !bookSrc.Contains("GetAsync(new Uri(WebSession", StringComparison.Ordinal));

		// The page size is what Steam's answer says, not what was asked for: count=100 asked, a page of ten told.
		FieldInfo pageSizeF = pb.GetField("_pageSize", All)!;
		pageSizeF.SetValue(null, 100);   // as if a bigger page had been seen once
		for (int i = 0; i < 25; i++) market.Add((753, 5400, 2, 0, $"5400-Size Probe {i} {tag} (Trading Card)", 5, 5));
		await GamerFarm.PriceBook.PriceAsync([(753, $"5400-Size Probe 0 {tag} (Trading Card)"), (753, $"5400-Size Probe 1 {tag} (Trading Card)")], 100, CancellationToken.None);
		int told = (int) pageSizeF.GetValue(null)!;
		bool askedHundred = SteamSearch.PathAndQuery(new Uri(fake.Url)).Contains("count=100", StringComparison.Ordinal);
		fakePage = 20;
		for (int i = 0; i < 25; i++) market.Add((753, 5401, 2, 0, $"5401-Size Probe {i} {tag} (Trading Card)", 5, 5));
		await GamerFarm.PriceBook.PriceAsync([(753, $"5401-Size Probe 0 {tag} (Trading Card)"), (753, $"5401-Size Probe 1 {tag} (Trading Card)")], 100, CancellationToken.None);
		Check("market: the page size is taken from Steam's answer - ten signed out, and whatever it says if that changes",
			(told == 10) && ((int) pageSizeF.GetValue(null)! == 20) && askedHundred, $"{told}, then {pageSizeF.GetValue(null)}");
		fakePage = 10;
		pageSizeF.SetValue(null, 10);

		// 6. Requests left and the time it takes.
		List<(uint App, string Hash)> nine = [.. Enumerable.Range(0, 9).Select(i => ((uint) 753, $"6100-Est{i}-{tag} (Trading Card)"))];
		Check("market: requests left - 9 normal cards of one game about 3, a lone item 1, nothing 0; ~2m at 8 seconds for 14",
			(GamerFarm.PriceBook.RequestsFor(nine) == 3) && (GamerFarm.PriceBook.RequestsFor([(730, $"Lone {tag}")]) == 1) && (GamerFarm.PriceBook.RequestsFor([]) == 0)
			&& (GamerFarm.Core.InventoryValue.Eta(14, 8) == "~2m") && (GamerFarm.Core.InventoryValue.EtaSeconds(14) == 112),
			$"{GamerFarm.PriceBook.RequestsFor(nine)}");

		// 7. Measured: a realistic inventory - Steam items from 110 games (about half of each game's normal cards, now and
		// then a foil, backgrounds, emoticons and a booster; 1 in 20 held with nobody selling one), 12 CS2 skins held in
		// 2-3 wears, 25 CS2 cases and stickers, 20 TF2 items and 16 more from 8 other games. Signed out: 10 a page.
		foreach (int size in (int[]) [10]) {
			fakePage = size;
			market.Clear();
			string run = tag + size;
			Random rng = new(7);
			List<(uint App, string Hash)> real = [];
			for (uint g = 0; g < 110; g++) {
				uint game = 900000 + ((uint) size * 1000) + g;
				int set = rng.Next(5, 16), bgs = rng.Next(3, 9), emotes = rng.Next(3, 9);
				for (int i = 0; i < set; i++) {
					market.Add((753, game, 2, 0, $"{game}-C{i}-{run} (Trading Card)", rng.Next(3, 20), rng.Next(300, 4000)));
					market.Add((753, game, 2, 1, $"{game}-C{i}-{run} (Foil Trading Card)", rng.Next(20, 300), rng.Next(1, 60)));
				}
				for (int i = 0; i < bgs; i++) market.Add((753, game, 3, 0, $"{game}-B{i}-{run} (Profile Background)", rng.Next(3, 40), rng.Next(5, 300)));
				for (int i = 0; i < emotes; i++) market.Add((753, game, 4, 0, $"{game}-:e{i}{run}:", rng.Next(3, 40), rng.Next(5, 300)));
				market.Add((753, game, 5, 0, $"{game}-Pack{run} Booster Pack", rng.Next(20, 120), rng.Next(5, 300)));

				foreach (int i in Enumerable.Range(0, set).OrderBy(_ => rng.Next()).Take((set + 1) / 2)) real.Add((753, $"{game}-C{i}-{run} (Trading Card)"));
				if (rng.Next(5) == 0) real.Add((753, $"{game}-C{rng.Next(set)}-{run} (Foil Trading Card)"));
				foreach (int i in Enumerable.Range(0, bgs).OrderBy(_ => rng.Next()).Take(rng.Next(0, 3))) real.Add((753, $"{game}-B{i}-{run} (Profile Background)"));
				foreach (int i in Enumerable.Range(0, emotes).OrderBy(_ => rng.Next()).Take(rng.Next(0, 3))) real.Add((753, $"{game}-:e{i}{run}:"));
				if (rng.Next(5) == 0) real.Add((753, $"{game}-Pack{run} Booster Pack"));
			}
			foreach (int i in Enumerable.Range(0, real.Count).Where(_ => rng.Next(20) == 0).ToList()) {
				market.RemoveAll(m => m.Hash == real[i].Hash);   // held, but nobody is selling one
			}
			string[] wearsOf = ["Factory New", "Minimal Wear", "Field-Tested", "Well-Worn", "Battle-Scarred"];
			for (int k = 0; k < 12; k++) {
				foreach (string w in wearsOf) {
					market.Add((730, 0, 0, 0, $"Skin{k}{run} | Paint ({w})", rng.Next(100, 90000), 50));
					market.Add((730, 0, 0, 0, $"StatTrak™ Skin{k}{run} | Paint ({w})", rng.Next(100, 90000), 5));
				}
				foreach (string w in wearsOf.OrderBy(_ => rng.Next()).Take(rng.Next(2, 4))) real.Add((730, $"Skin{k}{run} | Paint ({w})"));
			}
			for (int i = 0; i < 25; i++) { market.Add((730, 0, 0, 0, $"Box{i} {run}", rng.Next(3, 500), 900)); real.Add((730, $"Box{i} {run}")); }
			for (int i = 0; i < 20; i++) { market.Add((440, 0, 0, 0, $"Hat{i} {run}", rng.Next(3, 500), 90)); real.Add((440, $"Hat{i} {run}")); }
			for (uint a = 0; a < 8; a++) for (int i = 0; i < 2; i++) { market.Add((800000 + a, 0, 0, 0, $"Thing{i} {run}", rng.Next(3, 500), 9)); real.Add((800000 + a, $"Thing{i} {run}")); }
			real = [.. real.Distinct().OrderBy(_ => rng.Next())];

			pb.GetField("_pageSize", All)!.SetValue(null, size);
			int estimated = GamerFarm.PriceBook.RequestsFor(real);
			before = Asked();
			await GamerFarm.PriceBook.PriceAsync(real, 100000, CancellationToken.None);
			int after = Asked() - before;
			bool allPriced = real.All(w => !GamerFarm.PriceBook.NeedsRefresh(w.App, w.Hash));
			int gameCount = real.Select(static r => r.App == 753 ? "753/" + r.Hash[..r.Hash.IndexOf('-')] : r.App.ToString()).Distinct().Count();
			Console.WriteLine($"         measured, {size} a page: {real.Count} items from {gameCount} games - before {real.Count} requests ({real.Count * 8 / 60}m at 8s), now {after} ({Math.Ceiling(after * 8 / 60.0)}m), estimated beforehand {estimated}");
			Check($"market: a realistic {real.Count}-item inventory, {size} results a page - every item priced in a fraction of the requests",
				allPriced && (after * 2 < real.Count), $"{real.Count} -> {after}");
			Check("market: the estimate beforehand is within a fifth of the requests it took, at ten a page",
				Math.Abs(estimated - after) * 5 <= after, $"estimated {estimated}, took {after}");
		}
		pb.GetField("_pageSize", All)!.SetValue(null, 10);
	} finally {
		httpF.SetValue(null, httpBefore);
		httpBF.SetValue(null, httpBBefore);
		gapP.SetValue(null, null);
		coolUntilF.SetValue(null, DateTime.MinValue);
		coolMinutesF.SetValue(null, 0);
		GamerFarm.Config.Live.Global = liveBefore;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		try {
			Directory.Delete(tmpRoot, true);
		} catch (IOException) {
		}
	}
}

// ── order, checked against real games' full lists (names, descriptions and Steam's global figures - no account data) ──
// Found by feeding 26 games' whole lists through the pacer's own Sort, Eligible and NextPick, with the wobble, and
// checking every order: a lower rung worded a little differently, an ending ahead of its last boss on a tie, the wobble
// stepping onto the next beat of a story, PAYDAY 2's difficulty names, a DLC's ending waiting on a Death March run.
internal static void Block155() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	Type pacer = typeof(GamerFarm.Modules.AchievementPacer);
	// API name | stat | bit | global % | hidden (h or empty) | name | description - as Steam lists them.
	GamerFarm.Core.Achievement R(string row, bool unlocked = false) {
		string[] p = row.Split('|');
		return new() {
			Name = p[0], StatId = uint.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture), Bit = int.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture),
			GlobalPercent = double.Parse(p[3], System.Globalization.CultureInfo.InvariantCulture), Hidden = p[4] == "h", Display = p[5], Description = p[6],
			Unlocked = unlocked, Protected = false
		};
	}
	bool Rule(string rule, GamerFarm.Core.Achievement a, params GamerFarm.Core.Achievement[] others) =>
		(bool) pacer.GetMethod(rule, S)!.Invoke(null, [a, new List<GamerFarm.Core.Achievement>([a, .. others])])!;
	string Pick(bool wobble, params GamerFarm.Core.Achievement[] eligible) =>
		((GamerFarm.Core.Achievement) pacer.GetMethod("NextPick", S)!.Invoke(null, [eligible.ToList(), (Func<GamerFarm.Core.Achievement, bool>) (static _ => false), wobble, null])!).Name;
	bool Ending(GamerFarm.Core.Achievement a) => (bool) pacer.GetMethod("IsEnding", S)!.Invoke(null, [a])!;

	// The pacer's loop: sort, what's eligible (every hour open, 1% floor), the pick - with the wobble on EVERY look.
	List<string> Earn(uint app, params GamerFarm.Core.Achievement[] game) {
		List<GamerFarm.Core.Achievement> all = [.. game];
		GamerFarm.Core.DlcAchievements.View view = new() {
			Map = new GamerFarm.Core.DlcAchievements.Map { App = app, Rule = GamerFarm.Core.DlcAchievements.RuleNow, BuiltAt = DateTime.UtcNow, Names = [.. all.Select(static a => a.Name.ToLowerInvariant())] },
			Trusted = true
		};
		List<string> order = [];
		for (int step = 0; step < all.Count; step++) {
			object sorted = pacer.GetMethod("Sort", S)!.Invoke(null, [new GamerFarm.Core.AchievementSet { AppId = app, All = all, CrcStats = 0 }, view, false, new HashSet<string>(StringComparer.Ordinal)])!;
			var eligible = (List<GamerFarm.Core.Achievement>) pacer.GetMethod("Eligible", S)!.Invoke(null, [sorted, all, all.Count(static a => a.Unlocked), 1, 1_000_000.0, null])!;
			if (eligible.Count == 0) {
				break;
			}
			string pick = Pick(true, [.. eligible]);
			order.Add(pick);
			int at = all.FindIndex(a => a.Name == pick);
			all[at] = all[at] with { Unlocked = true };
		}
		return order;
	}

	// Destiny 2 (1085660): "15" waited for nothing - its "or pieces of armor" made it another ladder - and went first, 12.4% to 12.2%.
	var d2Ten = R("ACH_15|1|14|12.2||Exotique|Collect 10 Forsaken Exotic weapons or armor.");
	var d2Fifteen = R("ACH_19|1|18|12.4|h|An Exotic Journey|Collect 15 Forsaken Exotic weapons or pieces of armor.");
	var d2RedWar = R("ACH_9|1|8|19.1||The Life Exotic|Collect 15 Red War exotic weapons or armor.");
	string d2Order = string.Join(",", Earn(1085660, d2Fifteen, d2Ten, d2RedWar));
	Check("real order: Destiny 2's 'Collect 15 Forsaken Exotic weapons or pieces of armor' waits for 'Collect 10 ... or armor'",
		Rule("TierBlocked", d2Fifteen, d2Ten) && !Rule("TierBlocked", d2Ten, d2Fifteen) && !Rule("TierBlocked", d2RedWar, d2Ten) && (d2Order == "ACH_9,ACH_15,ACH_19"), d2Order);
	Check("real order: a count with more asked isn't the same ladder - Metro's 'Kill 30 human enemies with headshots', Left 4 Dead 2's Versus Survival",
		!Rule("TierBlocked", R("2033_warior|2|12|43.3||Warrior|Kill 100 Human Enemies."), R("2033_sniper_33|2|2|42.0||Sniper|Kill 30 human enemies with headshots."))
		&& !Rule("TierBlocked", R("ACH_SURVIVAL_X_MINUTES|533|3|1.2||SUPREME SURVIVALIST|Survive for 30 minutes on any official survival map."),
			R("ACH_SURVIVAL_VERSUS_X_MINUTES|517|28|0.8||THE BIG TEN|Survive for 10 minutes on any official map in Versus Survival.")));
	var grubsHalf = R("GRUBFRIEND|3|22|38.4||Grubfriend|Rescue half of the imprisoned grubs");
	var grubsAll = R("METAMORPHOSIS|3|23|26.0||Metamorphosis|Rescue all of the imprisoned grubs");
	Check("real order: Hollow Knight's 'Rescue all of the imprisoned grubs' waits for 'Rescue half of' them",
		Rule("TierBlocked", grubsAll, grubsHalf) && !Rule("TierBlocked", grubsHalf, grubsAll));

	var fourMaps = R("PORTAL_BEAT_4ADVANCEDMAPS|0|7|12.0||Fruitcake|Beat four Portal advanced maps.");
	var sixMaps = R("PORTAL_BEAT_6ADVANCEDMAPS|0|8|9.3||Vanilla Crazy Cake|Beat all six Portal advanced maps.");
	Check("real order: Portal's 'Beat all six Portal advanced maps' is rung six, after 'Beat four'",
		Rule("TierBlocked", sixMaps, fourMaps) && !Rule("TierBlocked", fourMaps, sixMaps));

	// Endings by name, and an ending never ahead of the last boss on a tie (Steam gives a tenth of a percent).
	var isshin = R("ACH30|1|30|19.2|h|Isshin Ashina|Defeated \"Isshin Ashina\"");
	var shura = R("ACH12|1|12|19.2|h|Shura|Attained the \"Shura\" ending");
	Check("real order: endings by name are endings - Sekiro's 'Attained the \"Shura\" ending', NieR's 'Achieve ending A.', Elden Ring's - not 'All endings achieved.'",
		Ending(shura) && Ending(R("ACH11|1|11|19.0|h|Dragon's Homecoming|Attained the \"Return\" ending")) && Ending(R("ACH_CLEAR_A|1|9|36.4|h|One Battle Ends|Achieve ending A."))
		&& Ending(R("ACH01|1|1|23.9|h|Elden Lord|Achieved the \"Elden Lord\" ending")) && !Ending(R("ACH_BAD_END|2|25|5.3|h|Transcendent Being|All endings achieved.")) && !Ending(isshin));
	var spider = R("ach_3|1|2|32.2|h|Who's Next?|Defeat the Spider Mastermind");
	var kneeDeep = R("ach_6|1|5|32.3||Knee-Deep in the Dead|Complete the campaign on 'I'm Too Young to Die', 'Hurt Me Plenty', 'Ultra Violence', or 'Nightmare'.");
	Check("real order: the last boss before the ending it leads to, on a tie or a tenth of a percent - Sekiro's Isshin Ashina (19.2%) before Shura (19.2%), DOOM's Spider Mastermind (32.2%) before the campaign (32.3%)",
		(Pick(false, shura, isshin) == "ACH30") && (Pick(false, isshin, shura) == "ACH30") && (Pick(true, shura, isshin) == "ACH30")
		&& (Pick(false, kneeDeep, spider) == "ach_3") && (Pick(true, kneeDeep, spider) == "ach_3"));
	Check("real order: ...while an ending clearly more common still goes first (NieR's ending A, 36.4%, before a 34.8% one)",
		Pick(false, R("ACH_CLEAR_HACKING_9S|1|30|34.8|h|Fighting's Not My Thing|Play your first hacking game."), R("ACH_CLEAR_A|1|9|36.4|h|One Battle Ends|Achieve ending A.")) == "ACH_CLEAR_A");

	// The wobble: never onto the next beat of a story - hidden, or listed after the first.
	var warHero = R("NEW_ACHIEVEMENT_22_0|1|24|11.1||War Hero|Capture Fort Sungard or Fort Greenwall");
	var heroOfSkyrim = R("NEW_ACHIEVEMENT_23_0|1|25|11.0||Hero of Skyrim|Capture Solitude or Windhelm");
	var godfrey = R("ACH29|2|14|50.0|h|Godfrey, First Elden Lord|Defeated Godfrey, First Elden Lord");
	var morgott = R("ACH06|1|6|49.6|h|Shardbearer Morgott|Defeated Shardbearer Morgott");
	var heKillsYou = R("ACH.WHEATLEY_TRIES_TO|0|13|34.4||The Part Where He Kills You|This is that part");
	var lunacy = R("ACH.SHOOT_THE_MOON|0|14|34.1||Lunacy|That just happened");
	Check("real order: the wobble never steps onto the next beat - Skyrim's capital before its fort, Portal 2's last chapter, Elden Ring's (hidden) Morgott before Godfrey",
		(Pick(true, warHero, heroOfSkyrim) == "NEW_ACHIEVEMENT_22_0") && (Pick(true, heKillsYou, lunacy) == "ACH.WHEATLEY_TRIES_TO") && (Pick(true, godfrey, morgott) == "ACH29"));
	Check("real order: ...but still steps to one the game lists first (Portal 2's Tater Tote, 41%, after Vertically Unchallenged, 42.9%)",
		Pick(true, R("ACH.BLUE_GEL|0|8|42.9||Vertically Unchallenged|Master the Repulsion Gel"), R("ACH.ADDICTED_TO_SPUDS|0|7|41.0||Tater Tote|Carry science forward")) == "ACH.ADDICTED_TO_SPUDS");
	Check("real order: a tie goes in the game's own order, whichever way round it comes",
		(Pick(false, heroOfSkyrim with { GlobalPercent = 11.1 }, warHero) == "NEW_ACHIEVEMENT_22_0") && (Pick(false, warHero, heroOfSkyrim with { GlobalPercent = 11.1 }) == "NEW_ACHIEVEMENT_22_0"));

	// PAYDAY 2 (218620): its difficulty names, and the job's name ("Gold") isn't the difficulty.
	string[] goldRows = [
		"death_17|415|1|17.3||Striking Gold|Complete the Bank Heist: Gold job on the Death Wish difficulty or above.",
		"pick_18|1881|9|17.2||Gold Rush|Complete the Bank Heist: Gold job on the Mayhem difficulty or above.",
		"trk_bg_3|2240|29|17.5||Came for the Money, Stayed for the Gold|Complete the Bank Heist: Gold job on the OVERKILL difficulty or above.",
		"trk_bg_2|2240|28|19.4||Goldmember|Complete the Bank Heist: Gold job on the Very Hard difficulty or above.",
		"trk_bg_1|2240|27|22.4||We are Golden|Complete the Bank Heist: Gold job on the Hard difficulty or above.",
		"trk_bg_0|2240|26|26.8||Taking the Bars|Complete the Bank Heist: Gold job on the Normal difficulty or above."];
	GamerFarm.Core.Achievement[] gold = [.. goldRows.Select(r => R(r))];
	string goldOrder = string.Join(",", Earn(218620, gold));
	Check("real order: PAYDAY 2's Death Wish (17.3%) waits for Mayhem (17.2%), Very Hard for Hard - read off the difficulty, not the Gold job",
		Rule("DifficultyBlocked", gold[0], gold[1]) && !Rule("DifficultyBlocked", gold[1], gold[0]) && Rule("DifficultyBlocked", gold[3], gold[4]) && Rule("DifficultyBlocked", gold[4], gold[5])
		&& (goldOrder == "trk_bg_0,trk_bg_1,trk_bg_2,trk_bg_3,pick_18,death_17"), goldOrder);

	// PAYDAY 2's ranks of Infamy: "the eleventh" up to "the twenty-fifth" are rungs too - many of them tied at 6.2%.
	GamerFarm.Core.Achievement[] infamy = [.. new[] {
		"ignominy_10|949|24|7.0||Becoming Mean|Reach the tenth rank of Infamy.",
		"ignominy_11|949|25|6.8||Becoming Dangerous|Reach the eleventh rank of Infamy.",
		"ignominy_20|990|2|6.3||Becoming Sly|Reach the twentieth rank of Infamy.",
		"ignominy_21|990|3|6.2||Becoming Crafty|Reach the twenty-first rank of Infamy.",
		"ignominy_22|990|4|6.2||Becoming Shameless|Reach the twenty-second rank of Infamy.",
		"ignominy_23|990|5|6.2||Becoming Diabolical|Reach the twenty-third rank of Infamy." }.Select(r => R(r))];
	// Listed backwards, so only the rungs can put them right.
	string infamyOrder = string.Join(",", Earn(218620, [.. infamy.Select((a, i) => a with { StatId = 1, Bit = 10 - i })]));
	Check("real order: PAYDAY 2's 'twenty-third rank of Infamy' waits for the twenty-second, the eleventh for the tenth - a tie or not",
		Rule("TierBlocked", infamy[1], infamy[0]) && Rule("TierBlocked", infamy[3], infamy[2]) && Rule("TierBlocked", infamy[5], infamy[4]) && !Rule("TierBlocked", infamy[4], infamy[5])
		&& (infamyOrder == "ignominy_10,ignominy_11,ignominy_20,ignominy_21,ignominy_22,ignominy_23"), infamyOrder);

	// Terraria (105600): the Moon Lord (24.7%) is more common than the four towers before him (23.2%) - the game lists the
	// towers right before him, and both are about the moon. Elden Ring lists Godskin Duo (43.2%) before Fire Giant (45.0%),
	// who comes first: about different things, so the figures decide there. And a blood moon (51.6%), listed right after the
	// Moon Lord, is nowhere near as rare - it isn't held.
	var cultist = R("OBSESSIVE_DEVOTION|4|3|26.6||Obsessive Devotion|Defeat the Ancient Cultist, fanatical leader of the dungeon coven.");
	var towers = R("STAR_DESTROYER|4|4|23.2||Star Destroyer|Defeat the four celestial towers of the moon.");
	var moonLord = R("CHAMPION_OF_TERRARIA|4|5|24.7||Champion of Terraria|Defeat the Moon Lord.");
	var bloodMoon = R("BLOODBATH|4|6|51.6||Bloodbath|Survive a blood moon, a nocturnal event where the rivers run red and monsters swarm aplenty.");
	string terrariaOrder = string.Join(",", Earn(105600, moonLord, bloodMoon, towers, cultist));
	string eldenOrder = string.Join(",", Earn(1245620, R("ACH20|1|21|43.2|h|Godskin Duo|Defeated Godskin Duo"), R("ACH21|2|6|45.0|h|Fire Giant|Defeated Fire Giant")));
	Check("real order: Terraria's Moon Lord after the four celestial towers listed right before him - the game's list decides two about as common and about the same thing",
		terrariaOrder == "BLOODBATH,OBSESSIVE_DEVOTION,STAR_DESTROYER,CHAMPION_OF_TERRARIA", terrariaOrder);
	Check("real order: ...but not two about different things - Elden Ring's Fire Giant (45.0%) still before Godskin Duo (43.2%), listed first",
		eldenOrder == "ACH21,ACH20", eldenOrder);

	// The Witcher 3 (292030): one of the game's endings is enough for an add-on's - not every one of them.
	var passed = R("PASSED_THE_TRIAL|1|8|22.0||Passed the Trial|Finish the game on any difficulty.");
	var gauntlet = R("RAN_THE_GAUNTLET|1|9|6.5||Ran the Gauntlet|Finish the game on the \"Blood and Broken Bones!\" or \"Death March!\" difficulty levels.");
	var pacta = R("EP1_5|2|25|16.4|h|Pacta Sunt Servanda|Finish the \"Hearts of Stone\" expansion.");
	Check("real order: 'Finish the Hearts of Stone expansion' waits for 'Finish the game', not for it on Death March as well",
		Rule("VariantBlocked", pacta, passed, gauntlet) && !Rule("VariantBlocked", pacta, passed with { Unlocked = true }, gauntlet));

	Check("real order: the hidden flag is read from the game's schema",
		File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "Achievements.cs")).Contains("Hidden = bitNode[\"display\"][\"hidden\"].AsInteger() != 0", StringComparison.Ordinal));

	// "Ending" the verb, a collection of endings or the tutorial's isn't an ending: taken as one, an early unlock of it
	// was "one of the game's own endings" and let an add-on's ending go before "Finish the game".
	var turn = R("COMBO|1|3|60.0||Untouchable|Reach wave 10 without ending your turn.", unlocked: true);
	var round = R("SPEEDY|1|4|55.0||Speedy|Earn 100 points before ending the round.", unlocked: true);
	var tutorial = R("TUTORIAL|1|1|80.0||First Steps|See the tutorial ending.", unlocked: true);
	var every = R("ALL_ENDS|1|20|4.0||Completionist|See every ending.");
	Check("real order: 'without ending your turn', 'before ending the round', 'every ending' and the tutorial's ending aren't endings",
		!Ending(turn) && !Ending(round) && !Ending(tutorial) && !Ending(every)
		&& Ending(R("GOOD|1|7|30.0||Good|Get the good ending.")) && Ending(R("TRUE|1|8|9.0||Truth|Unlock the true ending in New Game+.")));
	Check("real order: ...so earning one of them early doesn't let 'Finish the Hearts of Stone expansion' go before 'Finish the game'",
		Rule("VariantBlocked", pacta, passed, turn) && Rule("VariantBlocked", pacta, passed, round) && Rule("VariantBlocked", pacta, passed, tutorial));
}

// ── the market's pause: an answer resets it, a request never sent doesn't lengthen it, a 429 holds everything ──────────
internal static async Task Block156Async() {
	const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
	Type pb = typeof(GamerFarm.PriceBook);
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig liveBefore = GamerFarm.Config.Live.Global;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-mktpause-" + Guid.NewGuid().ToString("N"));
	PropertyInfo gapP = pb.GetProperty("GapForTests", All)!;
	FieldInfo coolUntilF = pb.GetField("_coolUntil", All)!, coolMinutesF = pb.GetField("_coolSeconds", All)!, saidF = pb.GetField("_saidRefused", All)!;
	FieldInfo lastCallF = pb.GetField("_lastCall", All)!;
	FieldInfo httpF = pb.GetField("Http", All)!, httpBF = pb.GetField("HttpB", All)!;
	object httpBefore = httpF.GetValue(null)!, httpBBefore = httpBF.GetValue(null)!;
	string host = GamerFarm.Core.WebSession.Community.Host;
	string Src(string rel) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", rel)).Replace("\r\n", "\n");
	void OpenHost() {
		((System.Collections.IDictionary) typeof(GamerFarm.Core.Limiters).GetField("WebBackoff", All)!.GetValue(null)!).Remove(host);
		GamerFarm.Core.Limiters.Remember(host, DateTime.MinValue, 0);
	}

	try {
		GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { MarketGapSeconds = 8, WebRequestGapMs = 0 };
		gapP.SetValue(null, 0d);
		pb.GetField("_coolLoaded", All)!.SetValue(null, true);
		coolUntilF.SetValue(null, DateTime.MinValue);
		coolMinutesF.SetValue(null, 3600);   // after a run of 429s
		pb.GetField("_refusedInRow", All)!.SetValue(null, 0);
		pb.GetField("_searchOffUntil", All)!.SetValue(null, DateTime.MinValue);
		pb.GetField("_searchDoubt", All)!.SetValue(null, -1);
		saidF.SetValue(null, false);
		OpenHost();

		// The price book's own signed-out client, answered here - nothing reaches Steam.
		FakePing fake = new((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) {
			Content = new StringContent("""{"success":true,"pagesize":10,"total_count":0,"results":[]}""")
		}));
		httpF.SetValue(null, new HttpClient(fake));
		httpBF.SetValue(null, new HttpClient(fake));
		const string Path1 = "/market/search/render/?norender=1&appid=753&start=0&count=100&currency=1";

		(string? answered, bool answeredSent) = await GamerFarm.PriceBook.MarketGetAsync(Path1, CancellationToken.None);
		Check("market: an answer starts the pause ladder again from its shortest",
			(answered != null) && answeredSent && (fake.Calls == 1) && fake.Url.StartsWith("https://steamcommunity.com/market/search/", StringComparison.Ordinal) && ((int) coolMinutesF.GetValue(null)! == 0),
			$"{fake.Calls} call(s), pause {coolMinutesF.GetValue(null)}m");

		// An account's own 429 shuts the host while the market request waits out its gap: it isn't sent, and the market's
		// pause is the host's wait - not one more doubling for a refusal that never happened.
		coolMinutesF.SetValue(null, 900);
		gapP.SetValue(null, 0.5d);
		lastCallF.SetValue(null, DateTime.UtcNow);
		Task<(string? Json, bool Asked)> queued = GamerFarm.PriceBook.MarketGetAsync(Path1, CancellationToken.None);
		await Task.Delay(100);
		GamerFarm.Core.Limiters.NoteRateLimited(host);
		(string? unsent, bool unsentAsked) = await queued;
		Check("market: the host shut by an account's 429 during the gap - nothing sent, the pause waits it out without a step up",
			(unsent == null) && !unsentAsked && (fake.Calls == 1) && ((int) coolMinutesF.GetValue(null)! == 900) && (GamerFarm.PriceBook.PausedUntil != null),
			$"{fake.Calls} call(s), pause {coolMinutesF.GetValue(null)}m");

		// A 429 on a signed-out request: the pause starts, and every other market request waits it out - the planner's too.
		OpenHost();
		gapP.SetValue(null, 0d);
		coolUntilF.SetValue(null, DateTime.MinValue);
		coolMinutesF.SetValue(null, 0);
		FakePing refusing = new((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests)));
		httpF.SetValue(null, new HttpClient(refusing));
		httpBF.SetValue(null, new HttpClient(refusing));
		// The planner's search refused: no second search (the next request is a single lookup, to tell searches refused
		// from the market's limit); that one refused too - the limit: the pause, and every market request waits it out.
		(string? refused, bool refusedSent) = await GamerFarm.PriceBook.MarketGetAsync(Path1, CancellationToken.None);
		(string? held, bool heldSent) = await GamerFarm.PriceBook.MarketGetAsync(Path1, CancellationToken.None);
		bool pricedNothing = !await GamerFarm.PriceBook.PriceAsync([(730, "Pause Probe Case")], 10, CancellationToken.None);
		(string? afterPause, bool afterPauseSent) = await GamerFarm.PriceBook.MarketGetAsync(Path1, CancellationToken.None);
		Check("market: a refused search then a refused single lookup pause every market request - searches, lookups and the planner's alike",
			(refused == null) && refusedSent && (held == null) && !heldSent && pricedNothing && (afterPause == null) && !afterPauseSent && (refusing.Calls == 2)
			&& ((int) coolMinutesF.GetValue(null)! == 90) && (GamerFarm.PriceBook.PausedUntil is { } pausedTo) && (pausedTo > DateTime.UtcNow.AddSeconds(85)),
			$"{refusing.Calls} call(s), pause {coolMinutesF.GetValue(null)}m");

		Check("inventory: the fleet's \"pricing N items\" counts each item once, from the accounts being valued - the same list its requests come from",
			Src(Path.Combine("Web", "WebHost.cs")).Contains("InventoryPending = fleetWaiting.Count,", StringComparison.Ordinal)
			&& Src(Path.Combine("Web", "WebHost.cs")).Contains("bots.Where(static b => b.Cfg.ShowInventoryValue).SelectMany(static b => b.Inventory.Waiting()).Distinct()];", StringComparison.Ordinal)
			&& !Src(Path.Combine("Web", "WebHost.cs")).Contains("bots.Sum(static b => b.Inventory.Pending)", StringComparison.Ordinal)
			&& Src("Commands.cs").Contains("({waiting.Count} still being priced{Left(PriceBook.RequestsFor(waiting))})", StringComparison.Ordinal));

		Check("market: the remembered pause is read under a lock and marked read only once it is",
			Src(Path.Combine("Core", "PriceBook.cs")).Contains("lock (CoolGate) {\n\t\t\tif (!_coolLoaded) {", StringComparison.Ordinal)
			&& Src(Path.Combine("Core", "PriceBook.cs")).Contains("Volatile.Write(ref _coolLoaded, true);", StringComparison.Ordinal));
	} finally {
		OpenHost();
		httpF.SetValue(null, httpBefore);
		httpBF.SetValue(null, httpBBefore);
		gapP.SetValue(null, null);
		coolUntilF.SetValue(null, DateTime.MinValue);
		coolMinutesF.SetValue(null, 0);
		saidF.SetValue(null, false);
		GamerFarm.Core.Limiters.Remember("market", DateTime.MinValue, 0);
		GamerFarm.Config.Live.Global = liveBefore;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		try {
			Directory.Delete(tmpRoot, true);
		} catch (IOException) {
		}
	}
}

// ── a retired search endpoint: its 404 refuses searches, never pauses a listing's priceoverview ────────────────────
internal static async Task Block157Async() {
	const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
	Type pb = typeof(GamerFarm.PriceBook);
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig liveBefore = GamerFarm.Config.Live.Global;
	var getBefore = GamerFarm.Core.SparePrices.Get;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-search404-" + Guid.NewGuid().ToString("N"));
	FieldInfo F(string n) => pb.GetField(n, All)!;
	T Field<T>(string n) => (T) F(n).GetValue(null)!;
	PropertyInfo gapP = pb.GetProperty("GapForTests", All)!;
	object httpBefore = F("Http").GetValue(null)!, httpBBefore = F("HttpB").GetValue(null)!;
	string host = GamerFarm.Core.WebSession.Community.Host;
	string sack = GamerFarm.Core.SparePrices.SackHash;
	const string SearchPath = "/market/search/render/?norender=1&appid=753&start=0&count=100&currency=1";
	const string Quote = """{"success":true,"lowest_price":"$1.23","median_price":"$1.20","volume":"16"}""";
	const string SearchPage = """{"success":true,"pagesize":10,"total_count":0,"results":[]}""";

	void OpenHost() {
		((System.Collections.IDictionary) typeof(GamerFarm.Core.Limiters).GetField("WebBackoff", All)!.GetValue(null)!).Remove(host);
		GamerFarm.Core.Limiters.Remember(host, DateTime.MinValue, 0);
	}

	List<(char Way, string Path)> sent = [];
	Func<HttpRequestMessage, HttpResponseMessage> answer = static _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
	FakePing Client(char way) => new((request, _) => {
		lock (sent) sent.Add((way, request.RequestUri!.AbsolutePath));
		return Task.FromResult(answer(request));
	});
	string Ways() {
		lock (sent) return string.Concat(sent.Select(static s => s.Way));
	}
	HttpResponseMessage Json(string body) => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) };
	HttpResponseMessage Status(System.Net.HttpStatusCode code) => new(code);
	// 2.0.6: a search is asked through the new page's query (/market/actions) - its 404 is a search's all the same.
	bool IsSearch(HttpRequestMessage r) => r.RequestUri!.AbsolutePath.StartsWith("/market/search", StringComparison.Ordinal) || (r.RequestUri.AbsolutePath == "/market/actions");

	void Fresh() {
		OpenHost();
		F("_coolLoaded").SetValue(null, true);
		F("_coolUntil").SetValue(null, DateTime.MinValue);
		F("_coolSeconds").SetValue(null, 0);
		F("_saidRefused").SetValue(null, false);
		F("_way").SetValue(null, 0);
		F("_goodWay").SetValue(null, 0);
		F("_refusedInRow").SetValue(null, 0);
		F("_checkFirst").SetValue(null, false);
		F("_searchOffUntil").SetValue(null, DateTime.MinValue);
		F("_searchOffMinutes").SetValue(null, 0);
		F("_searchDoubt").SetValue(null, -1);
		F("_lastCall").SetValue(null, DateTime.MinValue);
		Array.Fill((DateTime[]) F("AnsweredAt").GetValue(null)!, DateTime.MinValue);
		((System.Collections.IDictionary) F("Suspects").GetValue(null)!).Clear();
		F("_marketDown").SetValue(null, false);
		GamerFarm.PriceBook.ForListing.Value = false;
		GamerFarm.Core.SparePrices.Get = GamerFarm.PriceBook.MarketGetAsync;
		GamerFarm.Core.MarketQuotes.Reset();
		GamerFarm.Core.Limiters.Remember("market", DateTime.MinValue, 0);
		GamerFarm.Core.Limiters.Remember("market-way", DateTime.UtcNow, 0);
		lock (sent) sent.Clear();
		answer = r => IsSearch(r) ? Status(System.Net.HttpStatusCode.NotFound) : Json(Quote);
	}

	async Task<GamerFarm.Core.MarketQuote?> Listing(string hash) {
		GamerFarm.PriceBook.ForListing.Value = true;
		try { return await GamerFarm.Core.MarketQuotes.FetchAsync(hash, 1, CancellationToken.None).ConfigureAwait(false); }
		finally { GamerFarm.PriceBook.ForListing.Value = false; }
	}

	try {
		GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { MarketGapSeconds = 8, WebRequestGapMs = 0 };
		gapP.SetValue(null, 0d);
		F("Http").SetValue(null, new HttpClient(Client('A')));
		F("HttpB").SetValue(null, new HttpClient(Client('B')));

		// 1. The retired search page 404s on the way that hasn't answered: one refused search, no global pause.
		Fresh();
		bool shortlist = await GamerFarm.Core.SparePrices.PriceGameAsync(753, CancellationToken.None);
		bool searchRefused = !shortlist && (GamerFarm.PriceBook.PausedUntil == null) && (Field<DateTime>("_coolUntil") == DateTime.MinValue)
			&& (Field<int>("_coolSeconds") == 0) && (Field<int>("_searchDoubt") >= 0) && (Ways() == "A") && (sent.Count == 1) && (Field<int>("_way") == 0);
		Check("market: a retired search's 404 refuses that search without flipping ways or pausing price lookups",
			searchRefused, $"{Ways()}, pause {GamerFarm.PriceBook.PausedUntil}, doubt {Field<int>("_searchDoubt")}");

		// The sack's final reprice is a priceoverview on the other way: it is answered, and searches alone go off.
		GamerFarm.Core.MarketQuote? listing = await Listing(sack);
		bool repriced = (listing?.Lowest == 123) && (Ways() == "AA") && (sent.Count == 2) && (sent[1].Path == "/market/priceoverview/")
			&& (GamerFarm.PriceBook.PausedUntil == null) && GamerFarm.PriceBook.SearchOff && (Field<int>("_searchOffMinutes") == 30);
		Check("market: a sack's listing reprice still gets its price after a search 404 - only searches go off", repriced, $"{Ways()}, pause {GamerFarm.PriceBook.PausedUntil}");

		// 2. The same 404 from a way that had just answered must not step into the market's ladder either.
		F("_searchOffUntil").SetValue(null, DateTime.MinValue);
		F("_searchOffMinutes").SetValue(null, 0);
		lock (sent) sent.Clear();
		await GamerFarm.Core.SparePrices.PriceGameAsync(753, CancellationToken.None);
		bool answeringWay = (GamerFarm.PriceBook.PausedUntil == null) && (Field<int>("_coolSeconds") == 0) && (Field<int>("_way") == 0)
			&& (Field<int>("_searchDoubt") == 0) && (Ways() == "A") && (sent.Count == 1);
		Check("market: a search 404 on the way that was answering still refuses searches without a pause", answeringWay, $"{Ways()}, pause {GamerFarm.PriceBook.PausedUntil}");

		GamerFarm.Core.MarketQuote? second = await Listing(sack);
		Check("market: a listing priceoverview is still answered after that 404 too",
			(second?.Lowest == 123) && (GamerFarm.PriceBook.PausedUntil == null) && (Ways() == "AA") && (sent.Count == 2), $"{Ways()}, pause {GamerFarm.PriceBook.PausedUntil}");

		// 3. A 404 on priceoverview itself is market-wide trouble: it still pauses every market request.
		Fresh();
		answer = r => IsSearch(r) ? Json(SearchPage) : Status(System.Net.HttpStatusCode.NotFound);
		GamerFarm.Core.MarketQuote? gone = await Listing(sack);
		bool trouble404 = (gone == null) && (GamerFarm.PriceBook.PausedUntil is { } until404) && (until404 > DateTime.UtcNow.AddSeconds(110))
			&& (Field<int>("_coolSeconds") == 0) && (Ways() == "A") && (sent.Count == 1);
		(string? held, bool heldSent) = await GamerFarm.PriceBook.MarketGetAsync(SearchPath, CancellationToken.None);
		GamerFarm.Core.MarketQuote? heldQuote = await Listing(sack);
		Check("market: a priceoverview 404 still pauses every market request, listings and searches alike",
			trouble404 && (held == null) && !heldSent && (heldQuote == null) && (sent.Count == 1), $"{Ways()}, pause {GamerFarm.PriceBook.PausedUntil}");

		// 4. So does a genuine 429, with the refusal ladder still starting at 90 seconds.
		Fresh();
		answer = r => IsSearch(r) ? Json(SearchPage) : Status(System.Net.HttpStatusCode.TooManyRequests);
		GamerFarm.Core.MarketQuote? refused = await Listing(sack);
		bool trouble429 = (refused == null) && (GamerFarm.PriceBook.PausedUntil is { } until429) && (until429 > DateTime.UtcNow.AddSeconds(85))
			&& (Field<int>("_coolSeconds") == 90) && (Ways() == "AB") && (sent.Count == 2);
		Check("market: a priceoverview 429 still pauses everything and starts the ladder at 90 seconds", trouble429,
			$"{Ways()}, step {Field<int>("_coolSeconds")}s, pause {GamerFarm.PriceBook.PausedUntil}");
	} finally {
		GamerFarm.PriceBook.ForListing.Value = false;
		GamerFarm.Core.SparePrices.Get = getBefore;
		GamerFarm.Core.MarketQuotes.Reset();
		OpenHost();
		F("Http").SetValue(null, httpBefore);
		F("HttpB").SetValue(null, httpBBefore);
		gapP.SetValue(null, null);
		F("_coolUntil").SetValue(null, DateTime.MinValue);
		F("_coolSeconds").SetValue(null, 0);
		F("_saidRefused").SetValue(null, false);
		F("_searchOffUntil").SetValue(null, DateTime.MinValue);
		F("_searchDoubt").SetValue(null, -1);
		GamerFarm.Core.Limiters.Remember("market", DateTime.MinValue, 0);
		GamerFarm.Config.Live.Global = liveBefore;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		try { Directory.Delete(tmpRoot, true); } catch (IOException) { }
	}
}

// ── 2.1.2: the rebuilt market (2026-12) keeps an account's listings, buy orders and wallet behind its own queries ─────
internal static async Task Block158Async() {
	const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
	string mlDir = Path.Combine(AppContext.BaseDirectory, "samples", "market-listings");
	string Ml(string file) => File.ReadAllText(Path.Combine(mlDir, file));
	DateTime At(long unix) => DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;

	// ── reading one page of QueryMyListings
	var active = GamerFarm.Core.Seller.ParseListingsPage(Ml("listings-active.json"), false, false);
	Check("listings query: a page read into the same listings the old page gave - id, item, what you get, what a buyer pays, when",
		active is { More: false, Listings: [var a1, var a2] }
		&& a1 is { Id: 6100000000000000001UL, AssetId: 31000000001UL, Hash: "440-Scout", YouGetCents: 26, BuyerCents: 30, AwaitingConfirmation: false, OnHold: false }
		&& (a1.Created == At(1764800000)) && a2 is { AssetId: 31000000002UL, Hash: "753-Sack of Gems", YouGetCents: 103, BuyerCents: 118 },
		active == null ? "null" : string.Join(" | ", active.Value.Listings));
	Check("listings query: held by Steam, and waiting on the phone, said by the list they came from",
		GamerFarm.Core.Seller.ParseListingsPage(Ml("listings-onhold.json"), false, true) is { Listings: [{ OnHold: true, AwaitingConfirmation: false, Hash: "440-Pyro", BuyerCents: 11 }] }
		&& GamerFarm.Core.Seller.ParseListingsPage(Ml("listings-pendingconfirmation.json"), true, false) is { Listings: [{ OnHold: false, AwaitingConfirmation: true, Hash: "440-Medic", AssetId: 31000000004UL }] });
	Check("listings query: none listed is an answer - no listings, never 'not known'",
		GamerFarm.Core.Seller.ParseListingsPage(Ml("listings-empty.json"), false, false) is { Listings.Count: 0, More: false });
	Check("listings query: signed out (eResult 21, Steam's real answer), Steam saying no, a web page, or not JSON - not known, never 'no listings'",
		(GamerFarm.Core.Seller.ParseListingsPage(Ml("signed-out-listings.json"), false, false) == null)
		&& (GamerFarm.Core.Seller.ParseListingsPage("""{"data":{"eResult":2,"bMore":false,"rgListings":[]}}""", false, false) == null)
		&& (GamerFarm.Core.Seller.ParseListingsPage("<html><title>Steam Community :: Error</title></html>", false, false) == null)
		&& (GamerFarm.Core.Seller.ParseListingsPage("""{"data":{"eResult":1}}""", false, false) == null));
	Check("listings query: a listing written the old way inside it (asset id and name on the listing, one fee) is still read",
		GamerFarm.Core.Seller.ParseListingsPage("""{"data":{"eResult":1,"bMore":true,"rgListings":[{"listingid":"9","time_created":"1700000000","price":"10","fee":"2","asset":{"id":"5","market_hash_name":"753-Sack of Gems"}}]}}""", false, false)
			is { More: true, Listings: [{ Id: 9UL, AssetId: 5UL, Hash: "753-Sack of Gems", YouGetCents: 10, BuyerCents: 12 }] });
	string qp = Uri.UnescapeDataString(GamerFarm.Core.Seller.ListingsUri("onhold", 50).Query);
	Check("listings query: asked as the market page asks it - QueryMyListings, start, count, every detail, the list",
		qp == """?q=QueryMyListings&qp=[50,50,{"bGetAllData":true,"category":"onhold"}]""", qp);

	// ── asking Steam: a fake Steam behind the account's own web session
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig liveBefore = GamerFarm.Config.Live.Global;
	TimeSpan gapBefore = GamerFarm.Core.Inventory.ReadGap;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-mylistings-" + Guid.NewGuid().ToString("N"));
	string host = GamerFarm.Core.WebSession.Community.Host;
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { MarketGapSeconds = 0, WebRequestGapMs = 0 };
	GamerFarm.Core.Inventory.ReadGap = TimeSpan.Zero;
	GamerFarm.Core.Limiters.Remember(host, DateTime.MinValue, 0);
	List<string> asked = [];

	GamerFarm.Core.Bot ListingBot(string name, Func<HttpRequestMessage, HttpResponseMessage> answer, GamerFarm.Config.BotConfig? cfg = null) {
		var b = new GamerFarm.Core.Bot(name, cfg ?? new GamerFarm.Config.BotConfig());
		ulong id = 76561190000000017UL;
		typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(b, id);
		typeof(GamerFarm.Core.Bot).GetProperty("WalletCurrency")!.SetValue(b, SteamKit2.ECurrencyCode.USD);
		var web = (GamerFarm.Core.WebSession) typeof(GamerFarm.Core.Bot).GetProperty("Web", All)!.GetValue(b)!;
		string exp = DateTimeOffset.UtcNow.AddHours(20).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
		web.Init(id, "e30." + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("{\"exp\":" + exp + "}")).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".x");
		typeof(GamerFarm.Core.WebSession).GetField("_http", All)!.SetValue(web, new HttpClient(new FakePing((r, _) => {
			string type = r.Headers.TryGetValues("x-valve-request-type", out IEnumerable<string>? v) ? string.Join(",", v) : "-";
			lock (asked) asked.Add($"{Uri.UnescapeDataString(r.RequestUri!.PathAndQuery)} [{type}]");
			return Task.FromResult(answer(r));
		})));
		GamerFarm.Core.Limiters.ForgetMarketTurns(name);
		GamerFarm.Core.Limiters.Remember(host, DateTime.MinValue, 0);
		asked.Clear();

		return b;
	}

	HttpResponseMessage Json(string body, System.Net.HttpStatusCode status = System.Net.HttpStatusCode.OK) => new(status) { Content = new StringContent(body) };
	bool IsQuery(HttpRequestMessage r) => r.RequestUri!.AbsolutePath == "/market/actions";
	bool IsOld(HttpRequestMessage r) => r.RequestUri!.AbsolutePath.StartsWith("/market/mylistings/render/", StringComparison.Ordinal);
	string CategoryOf(HttpRequestMessage r) => Uri.UnescapeDataString(r.RequestUri!.Query) is var q && q.Contains("\"onhold\"", StringComparison.Ordinal) ? "onhold"
		: q.Contains("\"pendingconfirmation\"", StringComparison.Ordinal) ? "pendingconfirmation" : "active";
	HttpResponseMessage Samples(HttpRequestMessage r) => IsQuery(r) ? Json(Ml($"listings-{CategoryOf(r)}.json")) : Json("not here", System.Net.HttpStatusCode.NotFound);

	try {
		// The three lists, read through the market's own query - the page's own header on each, the retired page never asked.
		var all = await GamerFarm.Core.Seller.ReadListingsAsync(ListingBot("ml-all", Samples), CancellationToken.None);
		Check("listings: up, held and waiting on the phone all read through the market's own query - one request a list",
			all is { NowhereToAsk: false, Listings.Count: 4 } && (all.Listings.Count(static l => l.OnHold) == 1) && (all.Listings.Count(static l => l.AwaitingConfirmation) == 1)
			&& (asked.Count == 3) && asked.All(static a => a.StartsWith("/market/actions?q=QueryMyListings&qp=[0,50,", StringComparison.Ordinal) && a.EndsWith("[queryAction]", StringComparison.Ordinal)),
			string.Join(" | ", asked));

		// More than a page: the next asked for, from where the last ended.
		int activePages = 0;
		var paged = await GamerFarm.Core.Seller.ListingsAsync(ListingBot("ml-paged", r => {
			if (!IsQuery(r) || (CategoryOf(r) != "active")) return Samples(r);
			return ++activePages == 1
				? Json("""{"data":{"eResult":1,"bMore":true,"rgListings":[{"listing":{"listingid":"1","time_created":1,"price":"5","steam_fee":"1","publisher_fee":"1"},"asset":{"assetid":"11"},"description":{"market_hash_name":"440-A"}}]}}""")
				: Json("""{"data":{"eResult":1,"bMore":false,"rgListings":[{"listing":{"listingid":"2","time_created":1,"price":"5","steam_fee":"1","publisher_fee":"1"},"asset":{"assetid":"12"},"description":{"market_hash_name":"440-B"}}]}}""");
		}), CancellationToken.None);
		Check("listings: more than a page - every page read, the next from where the last ended",
			(paged?.Count(static l => !l.OnHold && !l.AwaitingConfirmation) == 2) && asked.Any(static a => a.Contains("qp=[50,50,{\"bGetAllData\":true,\"category\":\"active\"}]", StringComparison.Ordinal)),
			string.Join(" | ", asked));

		// One list that couldn't be read: not known at all - never the others alone, which would take its listings for gone.
		var partial = await GamerFarm.Core.Seller.ReadListingsAsync(ListingBot("ml-partial", r => IsQuery(r) && (CategoryOf(r) == "onhold") ? Json("trouble", System.Net.HttpStatusCode.InternalServerError) : Samples(r)), CancellationToken.None);
		Check("listings: one list Steam wouldn't give - not known (null), not the rest alone", partial is { Listings: null, NowhereToAsk: false });

		// Signed out: Steam's real answer - not known, the session renewed next time; the old page isn't asked.
		var signedOut = await GamerFarm.Core.Seller.ReadListingsAsync(ListingBot("ml-signedout", r => IsQuery(r) ? Json(Ml("signed-out-listings.json"), System.Net.HttpStatusCode.Unauthorized) : Samples(r)), CancellationToken.None);
		Check("listings: signed out (401, eResult 21) - not known, and nothing taken for gone", signedOut is { Listings: null, NowhereToAsk: false } && !asked.Any(static a => a.StartsWith("/market/mylistings", StringComparison.Ordinal)),
			string.Join(" | ", asked));

		foreach ((System.Net.HttpStatusCode status, string label) in new[] { (System.Net.HttpStatusCode.InternalServerError, "500"), (System.Net.HttpStatusCode.Forbidden, "403") }) {
			var broken = await GamerFarm.Core.Seller.ReadListingsAsync(ListingBot("ml-" + label, _ => Json("Steam's trouble", status)), CancellationToken.None);
			Check($"listings: a {label} is not known - Steam wouldn't say what's on the market", broken is { Listings: null, NowhereToAsk: false });
		}

		// The query not there (a name Steam no longer takes) but the old page back: read the old way.
		var oldBack = await GamerFarm.Core.Seller.ReadListingsAsync(ListingBot("ml-oldback", r => IsQuery(r) ? Json("", System.Net.HttpStatusCode.BadRequest)
			: IsOld(r) ? Json("""{"success":true,"listings":[{"listingid":"7","time_created":"1","price":"10","fee":"2","asset":{"id":"5","market_hash_name":"753-Sack of Gems"}}]}""") : Json("", System.Net.HttpStatusCode.NotFound)), CancellationToken.None);
		Check("listings: the query turned down, the old page there - read from the old page as before",
			oldBack is { NowhereToAsk: false, Listings: [{ Id: 7UL, AssetId: 5UL, YouGetCents: 10, BuyerCents: 12 }] } && asked.Any(static a => a.StartsWith("/market/mylistings/render/", StringComparison.Ordinal) && a.EndsWith("[-]", StringComparison.Ordinal)),
			string.Join(" | ", asked));

		// Both gone: nowhere left to ask - still null for every caller that reads ListingsAsync.
		Func<HttpRequestMessage, HttpResponseMessage> nowhere = r => IsQuery(r) ? Json("", System.Net.HttpStatusCode.BadRequest) : IsOld(r) ? Json("<html>Steam Community :: Error</html>", System.Net.HttpStatusCode.NotFound)
			: r.RequestUri!.AbsolutePath.StartsWith("/market/myhistory/", StringComparison.Ordinal) ? Json("""{"success":true,"total_count":0,"events":[],"listings":{},"assets":{}}""")
			: Json("", System.Net.HttpStatusCode.NotFound);
		var gone = await GamerFarm.Core.Seller.ReadListingsAsync(ListingBot("ml-gone", nowhere), CancellationToken.None);
		Check("listings: the query turned down and the old page 404 - nowhere to ask, and still not known (null)", gone is { Listings: null, NowhereToAsk: true });
		Check("listings: ...the same for every caller of ListingsAsync - never an empty list there",
			await GamerFarm.Core.Seller.ListingsAsync(ListingBot("ml-gone2", nowhere), CancellationToken.None) == null);
		var oldOther = await GamerFarm.Core.Seller.ReadListingsAsync(ListingBot("ml-old500", r => IsQuery(r) ? Json("", System.Net.HttpStatusCode.NotFound) : Json("x", System.Net.HttpStatusCode.InternalServerError)), CancellationToken.None);
		Check("listings: the query gone but the old page failing some other way (500) - just not known, a passing thing", oldOther is { Listings: null, NowhereToAsk: false });

		// ── each caller with nowhere to ask
		var takeDown = ListingBot("ml-stepdown", nowhere);
		int stepped = await GamerFarm.Core.Seller.StepDownAsync(takeDown, 1, CancellationToken.None);
		(int relisted, int stale) = await GamerFarm.Core.Seller.RelistAsync(ListingBot("ml-relist", nowhere), CancellationToken.None);
		Check("listings, nowhere to ask: stepping down and relisting take nothing down - not a single removelisting",
			(stepped == 0) && (relisted == 0) && (stale == 0) && !asked.Any(static a => a.Contains("removelisting", StringComparison.Ordinal)), string.Join(" | ", asked));

		var pendingBot = ListingBot("ml-pending", nowhere);
		GamerFarm.Core.OurListings.Add(pendingBot.Name, 555, "440-Scout", 20, DateTime.UtcNow.AddDays(-2));
		Check("listings, nowhere to ask: the light look for a listing waiting on the phone says nothing, judges nothing",
			!await GamerFarm.Core.SpareRun.CheckPendingAsync(pendingBot, CancellationToken.None)
			&& GamerFarm.Core.OurListings.Load(pendingBot.Name) is [{ Settled: false, Active: false }]);

		// Spare items' look: goes on as if nothing were listed - and judges none of ours from a list it never read.
		var lookBot = ListingBot("ml-look", r => {
			string path = r.RequestUri!.AbsolutePath;
			if (path.StartsWith("/IPlayerService/GetBadges", StringComparison.Ordinal)) return Json("""{"response":{"player_xp":0,"badges":[]}}""");
			if (path.StartsWith("/IEconService/GetTradeOffers", StringComparison.Ordinal)) return Json("""{"response":{}}""");
			if (path.StartsWith("/IPlayerService/GetProfileItemsEquipped", StringComparison.Ordinal)) return Json("""{"response":{}}""");
			if (path.StartsWith("/inventory/", StringComparison.Ordinal)) return Json("""{"success":true,"assets":[],"descriptions":[]}""");
			if (path.StartsWith("/profiles/", StringComparison.Ordinal)) return Json("""<script>g_rgProfileData = {"steamid":"1"};</script>""");
			return nowhere(r);
		}, new GamerFarm.Config.BotConfig { SpareItems = true });
		GamerFarm.Core.OurListings.Add(lookBot.Name, 556, "440-Pyro", 20, DateTime.UtcNow.AddDays(-2));
		var (look, problem) = await GamerFarm.Core.SpareRun.ReadAsync(lookBot, CancellationToken.None, priceThem: false);
		Check("listings, nowhere to ask: a spare look still finishes (as if nothing were listed), instead of stopping at 'Steam wouldn't say what's on the market'",
			(look != null) && (problem == null), problem ?? "ok");
		Check("listings, nowhere to ask: ...and judges none of ours - one of ours isn't taken for declined or sold from a list it never read",
			GamerFarm.Core.OurListings.Load(lookBot.Name) is [{ Settled: false, Active: false }] && !asked.Any(static a => a.StartsWith("/market/myhistory", StringComparison.Ordinal)),
			string.Join(" | ", GamerFarm.Core.OurListings.Load(lookBot.Name)));

		var lookTrouble = ListingBot("ml-look500", r => r.RequestUri!.AbsolutePath.StartsWith("/market/", StringComparison.Ordinal) ? Json("x", System.Net.HttpStatusCode.InternalServerError)
			: r.RequestUri!.AbsolutePath.StartsWith("/IPlayerService/GetBadges", StringComparison.Ordinal) ? Json("""{"response":{"player_xp":0,"badges":[]}}""")
			: r.RequestUri!.AbsolutePath.StartsWith("/IEconService/GetTradeOffers", StringComparison.Ordinal) ? Json("""{"response":{}}""")
			: r.RequestUri!.AbsolutePath.StartsWith("/inventory/", StringComparison.Ordinal) ? Json("""{"success":true,"assets":[],"descriptions":[]}""")
			: Json("", System.Net.HttpStatusCode.NotFound), new GamerFarm.Config.BotConfig { SpareItems = true });
		var (_, troubleProblem) = await GamerFarm.Core.SpareRun.ReadAsync(lookTrouble, CancellationToken.None, priceThem: false);
		Check("listings: Steam merely failing (500) still stops a spare look, as before", troubleProblem == "Steam wouldn't say what's on the market - try again in a while", troubleProblem ?? "no problem");

		string gemsSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "Boosters.Gems.cs"));
		string sellerSrc212 = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "Seller.cs"));
		Check("listings, nowhere to ask: a sack whose listing wasn't a clear yes waits (not known whether it went up) - never a second sack on a guess",
			gemsSrc.Contains("if (await Seller.ListingsAsync(Bot, ct).ConfigureAwait(false) is not { } up) {", StringComparison.Ordinal));
		Check("listings, nowhere to ask: after listing, nothing is confirmed on a list it couldn't read",
			sellerSrc212.Contains("List<Listing> now = await ListingsAsync(bot, ct).ConfigureAwait(false) ?? [];", StringComparison.Ordinal));
	} finally {
		GamerFarm.Core.Inventory.ReadGap = gapBefore;
		GamerFarm.Config.Live.Global = liveBefore;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Core.Limiters.Remember(host, DateTime.MinValue, 0);
		try { Directory.Delete(tmpRoot, true); } catch (IOException) { }
	}

	// ── buy orders and the wallet, through the market's own queries
	var orders = GamerFarm.Core.SteamCardMarket.ParseOpenOrders(Ml("buyorders.json"));
	Check("buy orders query: each order's id, card and price per card - only Steam's own items, one it can't read whole left out (never taken back)",
		orders is { Rows: 4, More: false, Orders: [{ Id: "7001", Hash: "100-Card 2", Price: 9, Quantity: 1 }, { Id: "7002", Hash: "440-Scout", Price: 123, Quantity: 1 }] },
		orders == null ? "null" : string.Join(" | ", orders.Value.Orders));
	Check("buy orders query: signed out (Steam's real answer) or not an answer - not known, never 'no orders'",
		(GamerFarm.Core.SteamCardMarket.ParseOpenOrders(Ml("signed-out-buyorders.json")) == null) && (GamerFarm.Core.SteamCardMarket.ParseOpenOrders("<html>") == null)
		&& (GamerFarm.Core.SteamCardMarket.ParseOpenOrders(null) == null)
		&& GamerFarm.Core.SteamCardMarket.ParseOpenOrders("""{"data":{"eResult":1,"bMore":false,"rgBuyOrders":[]}}""") is { Orders.Count: 0 });
	var ordersWeb = new UrlMarketWeb(u => u.AbsolutePath == "/market/actions" ? Ml("buyorders.json") : null);
	var viaQuery = await new GamerFarm.Core.SteamCardMarket(new GamerFarm.Core.Bot("ml-orders", new GamerFarm.Config.BotConfig()), ordersWeb).OpenOrdersAsync(CancellationToken.None);
	Check("buy orders: read through the market's own query, the front page not asked",
		(viaQuery?.Count == 2) && ordersWeb.Reads is [var oq] && Uri.UnescapeDataString(oq).EndsWith("/market/actions?q=QueryMyBuyOrders&qp=[0,50,true]", StringComparison.Ordinal),
		string.Join(" | ", ordersWeb.Reads));
	var noOrdersWeb = new UrlMarketWeb(_ => null);
	var noOrders = await new GamerFarm.Core.SteamCardMarket(new GamerFarm.Core.Bot("ml-orders2", new GamerFarm.Config.BotConfig()), noOrdersWeb).OpenOrdersAsync(CancellationToken.None);
	Check("buy orders: the query not answering - the front page asked as before, and still not known when it isn't there",
		(noOrders == null) && (noOrdersWeb.Reads.Count == 2) && noOrdersWeb.Reads[1].EndsWith("/market/ from https://steamcommunity.com/market/", StringComparison.Ordinal), string.Join(" | ", noOrdersWeb.Reads));

	var wallet = GamerFarm.Modules.CardMarket.ParseWallet(Ml("billing.json"));
	Check("wallet query: the market's own QueryUserBillingInfo read as /market/userbillinginfo was - balance, currency, phone confirmations, billing details",
		wallet is { Balance: 1234, Currency: 20, Confirm: 2, NeedsBilling: true, Saved: { Complete: true, Country: "CA" } }, $"{wallet}");
	Check("wallet query: signed out (Steam's real answer) - not an answer", GamerFarm.Modules.CardMarket.ParseWallet(Ml("signed-out-billing.json")) == null);
	var walletWeb = new UrlMarketWeb(u => u.AbsolutePath == "/market/actions" ? Ml("billing.json") : null);
	var walletRead = await new GamerFarm.Core.SteamCardMarket(new GamerFarm.Core.Bot("ml-wallet", new GamerFarm.Config.BotConfig()), walletWeb).WalletAsync(CancellationToken.None);
	Check("wallet: asked through the market's own query - the retired page not asked",
		walletRead is { Balance: 1234 } && walletWeb.Reads is [var wq] && Uri.UnescapeDataString(wq).EndsWith("/market/actions?q=QueryUserBillingInfo&qp=[]", StringComparison.Ordinal), string.Join(" | ", walletWeb.Reads));
	var oldWalletWeb = new UrlMarketWeb(u => u.AbsolutePath == "/market/userbillinginfo" ? """{"wallet_info":{"wallet_currency":20,"wallet_balance":"77"},"confirmation_type":2}""" : null);
	var oldWallet = await new GamerFarm.Core.SteamCardMarket(new GamerFarm.Core.Bot("ml-wallet2", new GamerFarm.Config.BotConfig()), oldWalletWeb).WalletAsync(CancellationToken.None);
	Check("wallet: the query not answering - the old page asked, as before", oldWallet is { Balance: 77 } && (oldWalletWeb.Reads.Count == 2), string.Join(" | ", oldWalletWeb.Reads));
}

// ── 2.1.4: the market history through the rebuilt market's own query (QueryMyHistory), the old page behind it, and 'market raw' ──
internal static async Task Block159Async() {
	const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
	string mhDir = Path.Combine(AppContext.BaseDirectory, "samples", "market-history");
	string Mh(string file) => File.ReadAllText(Path.Combine(mhDir, file));
	DateTime At(long unix) => DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;
	string Ev(string inner) => "{\"data\":{\"eResult\":1,\"bMore\":false,\"rgEvents\":[" + inner + "]}}";
	const string SoldEvent = """{"listing":{"listingid":"1","asset":{"appid":753,"contextid":"6","id":"9001","unowned_id":"9001"}},"description":{"market_hash_name":"753-Sack of Gems"},"purchase":{"received_amount":"20","received_currencyid":"2020"},"event_type":3,"time_event":1700000000000,"time_listing":1690000000000}""";
	// Real answers, masked by 'market raw' on the robot accounts old and kylro (2026-12-07): the "answer" in each file.
	string Real(string account) {
		string file = Directory.GetFiles(Path.Combine(mhDir, "real"), $"market-raw-{account}-*.json").Single();
		using var raw = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
		return raw.RootElement.GetProperty("answer").GetRawText();
	}

	// ── reading one page: two robot accounts' real answers
	var mhPage = GamerFarm.Core.Seller.ParseHistoryPage(Real("old-history"));
	Check("history query (real, old): 50 events read, newest first, more there - its 33 sales each with listing, item ids, card, what the seller got and when; its 17 buys passed over",
		mhPage is { Unsure: null, More: true, Rows: 50, Sales.Count: 33 } && mhPage.Sales[0] is { ListingId: 3516742546555003392UL, AssetId: 18714889678UL, OtherAssetId: 18714948720UL, Hash: "3830-Crispin Whytehead (Foil)", YouGetCents: 22 } s1
		&& (s1.At == At(1636219017)) && (mhPage.Oldest == 1629353187) && (mhPage.Sales.Sum(static x => x.YouGetCents) == 2357),
		mhPage == null ? "null" : $"{mhPage.Unsure} | {mhPage.Sales.Count} | {mhPage.Sales.FirstOrDefault()}");
	var kylroPage = GamerFarm.Core.Seller.ParseHistoryPage(Real("kylro-history"));
	Check("history query (real, kylro): 34 sales of 50 events, times in milliseconds taken as seconds",
		kylroPage is { Unsure: null, More: true, Rows: 50, Sales.Count: 34 } && kylroPage.Sales[0] is { ListingId: 2900746654794157733UL, AssetId: 4257425448UL, OtherAssetId: 6642821363UL, Hash: "348450-:cannedbeef:", YouGetCents: 1 } k1
		&& (k1.At == At(1650106385)) && (kylroPage.Oldest == 1520777083) && (kylroPage.Sales.Sum(static x => x.YouGetCents) == 89),
		kylroPage == null ? "null" : $"{kylroPage.Unsure} | {kylroPage.Sales.Count}");
	Check("listings query (real, old): none up is an answer - no listings", GamerFarm.Core.Seller.ParseListingsPage(Real("old-listings"), false, false) is { Listings.Count: 0, More: false });
	Check("history query: signed out (Steam's real answer, eResult 21), Steam saying no, a web page, not JSON - not known (null), never 'nothing sold'",
		(GamerFarm.Core.Seller.ParseHistoryPage(Mh("signed-out-history.json")) == null) && (GamerFarm.Core.Seller.ParseHistoryPage("""{"data":{"eResult":2,"bMore":false,"rgEvents":[]}}""") == null)
		&& (GamerFarm.Core.Seller.ParseHistoryPage("<html><title>Steam Community :: Error</title></html>") == null) && (GamerFarm.Core.Seller.ParseHistoryPage(null) == null)
		&& (GamerFarm.Core.Seller.ParseHistoryPage("""{"data":{"eResult":1}}""") == null));
	Check("history query: nothing in it is an answer - no sales", GamerFarm.Core.Seller.ParseHistoryPage(Ev("")) is { Unsure: null, Sales.Count: 0, Rows: 0 });

	// ── each event's kind
	GamerFarm.Core.Seller.HistoryEvent Kind(string json) { using var d = System.Text.Json.JsonDocument.Parse(json); return GamerFarm.Core.Seller.EventKind(d.RootElement); }
	Check("history events: 1 listed, 2 taken down, 3 sold, 4 bought - as the old page numbered them (the real answers have only 3 and 4)",
		(Kind("""{"event_type":1}""") == GamerFarm.Core.Seller.HistoryEvent.Listed) && (Kind("""{"event_type":2}""") == GamerFarm.Core.Seller.HistoryEvent.Cancelled)
		&& (Kind("""{"event_type":"3"}""") == GamerFarm.Core.Seller.HistoryEvent.Sold) && (Kind("""{"event_type":4}""") == GamerFarm.Core.Seller.HistoryEvent.Purchased));
	Check("history events: no kind, 0, 5, a word, a fraction, a negative, null - not known",
		new[] { "{}", """{"event_type":0}""", """{"event_type":5}""", """{"event_type":"sold"}""", """{"event_type":3.5}""", """{"event_type":-3}""", """{"event_type":null}""", """{"eEventType":3}""" }
			.All(j => Kind(j) == GamerFarm.Core.Seller.HistoryEvent.Unknown));
	Check("history query: listed (1) and taken down (2), should they ever come, are passed over - never a sale",
		GamerFarm.Core.Seller.ParseHistoryPage(Ev(SoldEvent.Replace("\"event_type\":3", "\"event_type\":1", StringComparison.Ordinal) + "," + SoldEvent.Replace("\"event_type\":3", "\"event_type\":2", StringComparison.Ordinal)))
			is { Unsure: null, Sales.Count: 0, Rows: 2 });
	var unknownPage = GamerFarm.Core.Seller.ParseHistoryPage(Ev(SoldEvent + """,{"listing":{"listingid":"2"},"event_type":7,"time_event":1700000100000}"""));
	Check("history query: one event of a kind not known makes the whole page unsure - nothing on it counts (a sale missed would look declined)",
		unknownPage is { Unsure: not null } && unknownPage.Unsure.Contains("not known", StringComparison.Ordinal), unknownPage?.Unsure ?? "null");
	Check("history query: a sale whose purchase says it was paid for, or a buy that says it was received - unsure",
		(GamerFarm.Core.Seller.ParseHistoryPage(Ev("""{"listing":{"listingid":"1"},"purchase":{"paid_amount":"36","paid_fee":"4"},"event_type":3,"time_event":1700000000000}""")) is { Unsure: not null })
		&& (GamerFarm.Core.Seller.ParseHistoryPage(Ev("""{"listing":{"listingid":"1"},"purchase":{"received_amount":"36"},"event_type":4,"time_event":1700000000000}""")) is { Unsure: not null }));
	Check("history query: a sale without its time, or with no listing id, item id or card - unsure, never a sale matched to nothing",
		(GamerFarm.Core.Seller.ParseHistoryPage(Ev("""{"listing":{"listingid":"1"},"purchase":{"received_amount":"5"},"event_type":3}""")) is { Unsure: not null })
		&& (GamerFarm.Core.Seller.ParseHistoryPage(Ev("""{"listing":{"asset":{}},"purchase":{"received_amount":"5"},"event_type":3,"time_event":1700000000000}""")) is { Unsure: not null }));
	Check("history query: an event that isn't an object - unsure", GamerFarm.Core.Seller.ParseHistoryPage(Ev("\"x\"")) is { Unsure: not null });
	Check("history query: a time in seconds is read too", GamerFarm.Core.Seller.ParseHistoryPage(Ev(SoldEvent.Replace("1700000000000", "1700000000", StringComparison.Ordinal)))
		is { Unsure: null, Sales: [{ ListingId: 1UL, AssetId: 9001UL, OtherAssetId: 0UL, YouGetCents: 20 } secs] } && (secs.At == At(1700000000)));
	string hq = Uri.UnescapeDataString(GamerFarm.Core.Seller.HistoryUri(50).Query);
	Check("history query: asked as Steam takes it - QueryMyHistory, start and count only", hq == "?q=QueryMyHistory&qp=[50,50]", hq);

	// ── asking Steam: a fake Steam behind the account's own web session
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig liveBefore = GamerFarm.Config.Live.Global;
	TimeSpan gapBefore = GamerFarm.Core.Inventory.ReadGap;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-myhistory-" + Guid.NewGuid().ToString("N"));
	string host = GamerFarm.Core.WebSession.Community.Host;
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { MarketGapSeconds = 0, WebRequestGapMs = 0 };
	GamerFarm.Core.Inventory.ReadGap = TimeSpan.Zero;
	List<string> asked = [];

	GamerFarm.Core.Bot HistoryBot(string name, Func<HttpRequestMessage, HttpResponseMessage> answer) {
		var b = new GamerFarm.Core.Bot(name, new GamerFarm.Config.BotConfig());
		ulong id = 76561190000000017UL;
		typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(b, id);
		var web = (GamerFarm.Core.WebSession) typeof(GamerFarm.Core.Bot).GetProperty("Web", All)!.GetValue(b)!;
		string exp = DateTimeOffset.UtcNow.AddHours(20).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
		web.Init(id, "e30." + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("{\"exp\":" + exp + "}")).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".x");
		typeof(GamerFarm.Core.WebSession).GetField("_http", All)!.SetValue(web, new HttpClient(new FakePing((r, _) => {
			string type = r.Headers.TryGetValues("x-valve-request-type", out IEnumerable<string>? v) ? string.Join(",", v) : "-";
			lock (asked) asked.Add($"{Uri.UnescapeDataString(r.RequestUri!.PathAndQuery)} [{type}]");
			return Task.FromResult(answer(r));
		})));
		GamerFarm.Core.Limiters.ForgetMarketTurns(name);
		GamerFarm.Core.Limiters.Remember(host, DateTime.MinValue, 0);
		asked.Clear();

		return b;
	}

	HttpResponseMessage Json(string body, System.Net.HttpStatusCode status = System.Net.HttpStatusCode.OK) => new(status) { Content = new StringContent(body) };
	bool IsQuery(HttpRequestMessage r) => r.RequestUri!.AbsolutePath == "/market/actions";
	bool IsOld(HttpRequestMessage r) => r.RequestUri!.AbsolutePath.StartsWith("/market/myhistory/render/", StringComparison.Ordinal);
	bool OldAsked() => asked.Any(static a => a.StartsWith("/market/myhistory/", StringComparison.Ordinal));
	const string OldAnswer = """{"success":true,"total_count":1,"events":[{"listingid":"5001","event_type":3,"time_event":1700000000}],"listings":{"5001":{"original_price":20,"asset":{"appid":753,"contextid":"6","id":"9001","market_hash_name":"753-Old"}}},"assets":{}}""";

	try {
		var viaQuery = await GamerFarm.Core.Seller.HistoryAsync(HistoryBot("mh-query", r => IsQuery(r) ? Json(Ev(SoldEvent)) : Json(OldAnswer)), CancellationToken.None);
		Check("history: read through the market's own query, with the page's own header - one request, the old page never asked",
			viaQuery is { Covers: var c0, Sales: [{ Hash: "753-Sack of Gems" }] } && (c0 == DateTime.MinValue) && (asked.Count == 1)
			&& (asked[0] == "/market/actions?q=QueryMyHistory&qp=[0,50] [queryAction]") && !OldAsked(), string.Join(" | ", asked));

		int pages = 0;
		var twoPages = await GamerFarm.Core.Seller.HistoryAsync(HistoryBot("mh-pages", r => IsQuery(r)
			? Json(++pages == 1
				? """{"data":{"eResult":1,"bMore":true,"rgEvents":[{"listing":{"listingid":"1"},"purchase":{"paid_amount":"5"},"event_type":4,"time_event":1700000500000}]}}"""
				: """{"data":{"eResult":1,"bMore":true,"rgEvents":[{"listing":{"listingid":"2"},"description":{"market_hash_name":"440-A"},"purchase":{"received_amount":"5"},"event_type":3,"time_event":1700000300000}]}}""")
			: Json(OldAnswer)), CancellationToken.None);
		Check("history: the second page asked from where the first ended; with more still there it says how far back it reaches",
			twoPages is { Sales: [{ Hash: "440-A" }] } && (twoPages.Covers == At(1700000300)) && (asked.Count == 2) && asked[1].StartsWith("/market/actions?q=QueryMyHistory&qp=[50,50]", StringComparison.Ordinal),
			string.Join(" | ", asked));

		var unsure = await GamerFarm.Core.Seller.HistoryAsync(HistoryBot("mh-unsure", r => IsQuery(r) ? Json(Ev(SoldEvent + """,{"listing":{"listingid":"3"},"event_type":9,"time_event":1700000001000}""")) : Json(OldAnswer)), CancellationToken.None);
		Check("history: a kind of event not known - not known at all (null), and the old page isn't asked instead", (unsure == null) && !OldAsked(), string.Join(" | ", asked));

		int secondPage = 0;
		var halfRead = await GamerFarm.Core.Seller.HistoryAsync(HistoryBot("mh-half", r => IsQuery(r)
			? (++secondPage == 1 ? Json("""{"data":{"eResult":1,"bMore":true,"rgEvents":[]}}""".Replace("[]", "[" + SoldEvent + "]", StringComparison.Ordinal)) : Json("trouble", System.Net.HttpStatusCode.InternalServerError))
			: Json(OldAnswer)), CancellationToken.None);
		Check("history: the second page failing - not known (null), never the first alone", (halfRead == null) && !OldAsked());

		var signedOut = await GamerFarm.Core.Seller.HistoryAsync(HistoryBot("mh-signedout", r => IsQuery(r) ? Json(Mh("signed-out-history.json"), System.Net.HttpStatusCode.Unauthorized) : Json(OldAnswer)), CancellationToken.None);
		var failing = await GamerFarm.Core.Seller.HistoryAsync(HistoryBot("mh-500", r => IsQuery(r) ? Json("x", System.Net.HttpStatusCode.InternalServerError) : Json(OldAnswer)), CancellationToken.None);
		Check("history: signed out (401) or Steam failing (500) - not known, the old page not asked", (signedOut == null) && (failing == null) && !OldAsked());

		foreach (System.Net.HttpStatusCode gone in new[] { System.Net.HttpStatusCode.BadRequest, System.Net.HttpStatusCode.NotFound }) {
			var fallback = await GamerFarm.Core.Seller.HistoryAsync(HistoryBot("mh-fallback", r => IsQuery(r) ? Json("", gone) : IsOld(r) ? Json(OldAnswer) : Json("", System.Net.HttpStatusCode.NotFound)), CancellationToken.None);
			Check($"history: the query turned down ({(int) gone}) - the old page asked and read as before",
				fallback is { Sales: [{ Hash: "753-Old", AssetId: 9001UL, YouGetCents: 20 }] } && OldAsked(), string.Join(" | ", asked));
		}

		var nowhere = await GamerFarm.Core.Seller.HistoryAsync(HistoryBot("mh-nowhere", r => Json("<html>Steam Community :: Error</html>", System.Net.HttpStatusCode.NotFound)), CancellationToken.None);
		Check("history: the query and the old page both gone - not known (null)", (nowhere == null) && OldAsked());

		// What the judging makes of it, on kylro's real history: a sale settles the listing; an unsure answer judges nothing.
		var realHistory = new GamerFarm.Core.OurListings.History(kylroPage!.Sales, At(1520777083));
		DateTime now = At(1650106385).AddHours(1);
		DateTime listedAt = At(1650106385).AddDays(-2);
		var byListing = new GamerFarm.Core.OurListings.Entry(1, "753-Other", 99, listedAt, Tracked: true, ListingId: 2900746654794157733UL);
		var (soldEntries, soldDeclined, soldTold) = GamerFarm.Core.OurListings.JudgeAll([byListing], [], true, realHistory, now);
		Check("history (real): a sale settles that listing of ours by its listing id first - sold, not declined, what the seller got as the history says",
			(soldDeclined.Count == 0) && soldTold is [{ YouGetCents: 1 }] && soldEntries.Single() is { Settled: true });
		var byUnowned = new GamerFarm.Core.OurListings.Entry(6642821363UL, "348450-:cannedbeef:", 5, listedAt, Tracked: true);
		var byAsset = new GamerFarm.Core.OurListings.Entry(4257425448UL, "348450-:cannedbeef:", 5, listedAt, Tracked: true);
		Check("history (real): ...or by the item's id, either of the two the history gives (id or unowned_id)",
			GamerFarm.Core.OurListings.JudgeAll([byUnowned], [], true, realHistory, now) is { Declined.Count: 0, Sold.Count: 1 }
			&& GamerFarm.Core.OurListings.JudgeAll([byAsset], [], true, realHistory, now) is { Declined.Count: 0, Sold.Count: 1 });
		var otherOurs = new GamerFarm.Core.OurListings.Entry(777, "348450-:cannedbeef:", 1, listedAt, Tracked: true, ListingId: 555);
		var claimed = new GamerFarm.Core.OurListings.Entry(888, "348450-:cannedbeef:", 1, listedAt, Tracked: true, Active: true, ListingId: 2900746654794157733UL);
		var (_, _, oneSold) = GamerFarm.Core.OurListings.JudgeAll([otherOurs, claimed], [], true, realHistory, now);
		Check("history (real): a sale of another listing of ours (by its id) is never taken for this one by its card",
			oneSold is [{ ListingId: 2900746654794157733UL }], string.Join(" | ", oneSold));
		var neverUp = new GamerFarm.Core.OurListings.Entry(42, "753-Never Sold", 7, listedAt, Tracked: true);
		var wasUp = neverUp with { AssetId = 43, Active = true };
		var (goneEntries, goneDeclined, goneSold) = GamerFarm.Core.OurListings.JudgeAll([neverUp, wasUp], [], true, realHistory, now);
		Check("history (real): gone and not sold - declined if never seen up, taken down (settled, nothing said) if it was; neither called sold - as with the old page",
			(goneSold.Count == 0) && goneDeclined is [{ AssetId: 42UL }] && goneEntries.Single(static e => e.AssetId == 43) is { Settled: true });
		var (keptEntries, keptDeclined, keptSold) = GamerFarm.Core.OurListings.JudgeAll([neverUp], [], true, unsure, now);
		Check("history: ...an answer not read with certainty judges nothing - neither sold nor declined",
			(keptDeclined.Count == 0) && (keptSold.Count == 0) && (keptEntries.Single() == neverUp));

		// ── 'market raw': masked into a file, only the file and its size said
		string billing = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "market-listings", "billing.json"));
		string? maskedBilling = GamerFarm.Core.MarketRaw.Mask(billing);
		string[] personal = ["Canada", "\"CA\"", "1234", "Pat", "Test Street", "Testville", "A1A", "Newfoundland", "\"example\"", "1000000"];
		Check("market raw: billing masked - no country, no wallet amount, no name or address, no account name",
			(maskedBilling != null) && !personal.Any(p => maskedBilling.Contains(p, StringComparison.Ordinal))
			&& maskedBilling.Contains("\"country_code\": \"[masked]\"", StringComparison.Ordinal) && maskedBilling.Contains("\"tradefee_taxrate\": 13", StringComparison.Ordinal),
			maskedBilling ?? "null");
		const string WithIds = """
			{"data":{"eResult":1,"rgEvents":[{"event":{"listingid":"6100000000000000101","event_type":3,"time_event":1764900000,"steamid_actor":"76561198012345678","purchaseid":"7100000000000000102"},
			 "partner":{"steamid":76561198087654321,"persona_name":"Somebody","avatar":"https://avatars/abc.jpg"},"buyer":76561198011111111,
			 "note":"see https://steamcommunity.com/id/myvanity/ or 76561198022222222","access_token":"eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.abcdefghij",
			 "strKey":"a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6","wallet_balance":"999","listing":{"price":"26","currencyid":2020},"description":{"market_hash_name":"440-Scout"}}]}}
			""";
		string? maskedIds = GamerFarm.Core.MarketRaw.Mask(WithIds);
		Check("market raw: no SteamID64 survives (named, as a number, in a text), nor a persona name, avatar, vanity address, token or wallet amount",
			(maskedIds != null) && !System.Text.RegularExpressions.Regex.IsMatch(maskedIds, @"7656119\d{10}")
			&& !new[] { "Somebody", "avatars", "myvanity", "eyJ", "a1b2c3d4e5f6", "999" }.Any(p => maskedIds.Contains(p, StringComparison.Ordinal))
			&& maskedIds.Contains("6100000000000000101", StringComparison.Ordinal) && maskedIds.Contains("440-Scout", StringComparison.Ordinal)
			&& maskedIds.Contains("\"event_type\": 3", StringComparison.Ordinal) && maskedIds.Contains("\"price\": \"26\"", StringComparison.Ordinal),
			maskedIds ?? "null");
		Check("market raw: an answer that isn't JSON isn't kept", GamerFarm.Core.MarketRaw.Mask("<html>Signed in as Somebody 76561198012345678</html>") == null
			&& !GamerFarm.Core.MarketRaw.Render("history", GamerFarm.Core.Seller.HistoryUri(0), 200, "<html>Somebody 76561198012345678</html>").Contains("Somebody", StringComparison.Ordinal));

		string rawDir = Path.Combine(tmpRoot, "rawlogs");
		var (rawPath, rawSize, rawWhy) = await GamerFarm.Core.MarketRaw.SaveAsync(HistoryBot("mh-raw", r => Json(WithIds)), "history", CancellationToken.None, rawDir);
		string rawFile = rawPath == null ? "" : File.ReadAllText(rawPath);
		Check("market raw: one GET of the query asked for, written to a file in the folder - masked, with the query and the status",
			(rawWhy == null) && (rawPath != null) && rawPath.StartsWith(rawDir, StringComparison.Ordinal) && (rawSize == new FileInfo(rawPath).Length) && (asked.Count == 1)
			&& (asked[0] == "/market/actions?q=QueryMyHistory&qp=[0,50] [queryAction]") && rawFile.Contains("\"status\": 200", StringComparison.Ordinal)
			&& !System.Text.RegularExpressions.Regex.IsMatch(rawFile, @"7656119\d{10}") && !rawFile.Contains("Somebody", StringComparison.Ordinal)
			&& (System.Text.Json.JsonDocument.Parse(rawFile) is { } parsedRaw) && parsedRaw.RootElement.GetProperty("answer").GetProperty("data").GetProperty("eResult").GetInt32() == 1,
			$"{rawWhy} {rawPath} | {string.Join(" | ", asked)}");
		foreach ((string what, string rawQ) in new[] { ("listings", "q=QueryMyListings&qp=[0,50,{\"bGetAllData\":true,\"category\":\"active\"}]"), ("orders", "q=QueryMyBuyOrders&qp=[0,50,true]"), ("billing", "q=QueryUserBillingInfo&qp=[]") }) {
			await GamerFarm.Core.MarketRaw.SaveAsync(HistoryBot("mh-raw-" + what, r => Json("{}")), what, CancellationToken.None, rawDir);
			Check($"market raw: '{what}' is one GET of {rawQ.Split('&')[0]}", (asked.Count == 1) && (asked[0] == $"/market/actions?{rawQ} [queryAction]"), string.Join(" | ", asked));
		}
		var (_, _, bogusWhy) = await GamerFarm.Core.MarketRaw.SaveAsync(HistoryBot("mh-raw-bogus", r => Json("{}")), "inventory", CancellationToken.None, rawDir);
		Check("market raw: anything else isn't asked at all", (bogusWhy != null) && (asked.Count == 0));

		// Where it may be typed
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false, FileLogging = false });
		string fromChat = await GamerFarm.Commands.RunAsync(mgr, "market raw robo history");
		string atPc = await GamerFarm.Commands.RunAtThisPcAsync(mgr, "market raw robo history");
		string usage = await GamerFarm.Commands.RunAtThisPcAsync(mgr, "market raw");
		Check("market raw: refused from farm.gamer.mom, Steam chat, Telegram, Discord and add-ons - at this PC only (or the dashboard signed in with its password)",
			!GamerFarm.Web.FarmWeb.CommandAllowed(mgr, "market raw robo history") && !GamerFarm.Web.FarmWeb.CommandAllowed(mgr, "market")
			&& GamerFarm.Commands.SteamChatRefuses("market") && fromChat.Contains("only works at this PC", StringComparison.Ordinal)
			&& atPc.Contains("no account called 'robo'", StringComparison.Ordinal) && usage.StartsWith("market raw <account>", StringComparison.Ordinal),
			$"{fromChat} | {atPc} | {usage}");
		Check("market raw: listed with its usage among the hand tools", GamerFarm.Commands.All.Single(static c => c.Name == "market") is { Group: GamerFarm.Commands.GroupAdvanced } md
			&& md.Args.Contains("listings|history|orders|billing", StringComparison.Ordinal));
	} finally {
		GamerFarm.Core.Inventory.ReadGap = gapBefore;
		GamerFarm.Config.Live.Global = liveBefore;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Core.Limiters.Remember(host, DateTime.MinValue, 0);
		try { Directory.Delete(tmpRoot, true); } catch (IOException) { }
	}
}

// ── 2.0.6: the market's new search (rebuilt 2026-11-23) - saved answers, its JSON query, and a 404 that stops nothing ──
internal static async Task Block160Async() {
	string ms = Path.Combine(AppContext.BaseDirectory, "samples", "market-search");
	string gameJson = File.ReadAllText(Path.Combine(ms, "actions-search-game-220-cards.json"));
	string walkJson = File.ReadAllText(Path.Combine(ms, "actions-search-cheapest-cards.json"));
	string skinJson = File.ReadAllText(Path.Combine(ms, "actions-search-730-skin.json"));
	string ssrPage = File.ReadAllText(Path.Combine(ms, "search-753-page.html"));

	// The page's JSON query for an address, decoded: what it asks Steam.
	System.Text.Json.Nodes.JsonObject? Asked(string? action) {
		if ((action == null) || !action.StartsWith(GamerFarm.Core.MarketSearch.Action, StringComparison.Ordinal)) return null;
		var arr = System.Text.Json.Nodes.JsonNode.Parse(Uri.UnescapeDataString(action[GamerFarm.Core.MarketSearch.Action.Length..]))!.AsArray();
		return arr.Count == 1 ? arr[0]!.AsObject() : null;
	}
	string Filters(System.Text.Json.Nodes.JsonObject? q) => q?["filters"]?.ToJsonString() ?? "";

	var setQ = Asked(GamerFarm.Core.MarketSearch.ToAction(GamerFarm.Core.SetFinder.GamePage(220, 100)));
	var walkQ = Asked(GamerFarm.Core.MarketSearch.ToAction(GamerFarm.Core.SetFinder.WalkPage(300)));
	var wordsQ = Asked(GamerFarm.Core.MarketSearch.ToAction("/market/search?appid=730&q=AK-47%20Redline&start=0&count=100"));
	Check("market search: a game's set page asks the new query - appid 753, Game app_220, normal trading cards, start, a hundred",
		(setQ != null) && ((uint?) setQ["appid"] == 753) && (Filters(setQ) == """{"item_class":["item_class_2"],"cardborder":["cardborder_0"],"Game":["app_220"]}""")
		&& ((int?) setQ["start"] == 100) && ((int?) setQ["count"] == 100) && (setQ["sort"] == null), setQ?.ToJsonString() ?? "null");
	Check("market search: the cheapest-sets walk sorts by price, cheapest first (sort 3, direction 1)",
		(walkQ != null) && ((int?) walkQ["sort"] == 3) && ((int?) walkQ["direction"] == 1) && ((int?) walkQ["start"] == 300) && !Filters(walkQ).Contains("Game"), walkQ?.ToJsonString() ?? "null");
	Check("market search: words go in strQuery; the retired page and anything else aren't turned into a query",
		(wordsQ != null) && ((string?) wordsQ["strQuery"] == "AK-47 Redline") && ((uint?) wordsQ["appid"] == 730)
		&& (GamerFarm.Core.MarketSearch.ToAction("/market/search/render/?norender=1&appid=753") == null)
		&& (GamerFarm.Core.MarketSearch.ToAction("/market/priceoverview/?appid=753&currency=1&market_hash_name=x") == null)
		&& GamerFarm.Core.MarketSearch.IsSearch("/market/search/render/?norender=1") && GamerFarm.Core.MarketSearch.IsSearch(GamerFarm.Core.SetFinder.WalkPage(0))
		&& !GamerFarm.Core.MarketSearch.IsSearch("/market/searchsuggestionsresults?q=x"), wordsQ?.ToJsonString() ?? "null");

	// A saved answer (2026-11-30, signed out): Half-Life 2's eight normal cards, read back into the old search's shape.
	string? game = GamerFarm.Core.MarketSearch.ToLegacy(gameJson);
	var gamePage = game == null ? null : GamerFarm.PriceBook.ParseSearch(game);
	var spare = GamerFarm.Core.SparePrices.ParseSearch(game);
	System.Reflection.MethodInfo setCardM = typeof(GamerFarm.Core.LevelPlanner).GetMethod("SetCard", BindingFlags.NonPublic | BindingFlags.Static)!;
	List<(string Hash, int Price, string Game)> setCards = [];
	if (game != null) {
		using var gd = System.Text.Json.JsonDocument.Parse(game);
		foreach (var r in gd.RootElement.GetProperty("results").EnumerateArray()) {
			if (setCardM.Invoke(null, [r, 220u]) is ValueTuple<string, int, string> c) setCards.Add(c);
		}
	}
	Check("market search: a saved game page prices all eight cards in US cents ($0.15 is 15 - what priceoverview called its lowest)",
		(gamePage is { Total: 8, Count: 8 } gp) && (gp.Prices.Count == 8) && gp.Prices.Contains(("220-City 17 Metrocop", 15)) && gp.Prices.Contains(("220-Alyx Vance", 12)),
		game?[..Math.Min(200, game.Length)] ?? "null");
	Check("market search: the spare items shortlist and the level planner read the same page (cards, kind and set)",
		(spare != null) && (spare.Total == 8) && (spare.Rows["220-City 17 Metrocop"] is { Cents: 15, Kind: GamerFarm.Core.SpareKind.Card })
		&& (setCards.Count == 8) && setCards.All(static c => c.Game == "Half-Life 2") && setCards.Contains(("220-Gordon Freeman", 13, "Half-Life 2")),
		$"{spare?.Rows.Count} rows, {setCards.Count} set cards");

	string? walk = GamerFarm.Core.MarketSearch.ToLegacy(walkJson);
	var walkPage = walk == null ? null : GamerFarm.PriceBook.ParseSearch(walk);
	Check("market search: the cheapest cards come a hundred to a page, 3 cents first, and the page says it holds a hundred",
		(walkPage is { Count: 100, PageSize: 100 } wp) && (wp.Total > 100_000) && (wp.Prices[0].Cents == 3) && wp.Prices.All(static p => p.Cents >= 3),
		walkPage is { } w ? $"{w.Count}/{w.PageSize}/{w.Total}" : "null");

	// The search page itself (server-rendered): its first results sit in the page's own query cache.
	string? fromPage = GamerFarm.Core.MarketSearch.ToLegacy(ssrPage);
	var ssr = fromPage == null ? null : GamerFarm.PriceBook.ParseSearch(fromPage);
	Check("market search: the saved search page's own results are read from its valve-ssr-data (a sack of gems at $0.65)",
		(ssr is { Count: 30 } sp) && (sp.Total == 326882) && sp.Prices.Contains(("753-Sack of Gems", 65)), ssr is { } s0 ? $"{s0.Count}/{s0.Total}" : "null");

	// A skin's search: every wear is ONE result, priced as a group - no single item's price comes from it.
	string? skin = GamerFarm.Core.MarketSearch.ToLegacy(skinJson);
	var skinPage = skin == null ? null : GamerFarm.PriceBook.ParseSearch(skin);
	var skins = GamerFarm.PriceBook.NextAsk([(730u, "AK-47 | Redline (Field-Tested)"), (730u, "StatTrak™ AK-47 | Redline (Minimal Wear)")]);
	Check("market search: a skin's grouped result prices nothing, and skins are asked one at a time (priceoverview)",
		(skinPage is { Count: 1 } kp) && (kp.Prices.Count == 0) && (skins.Search == null) && (skins.Hash == "AK-47 | Redline (Field-Tested)")
		&& (GamerFarm.PriceBook.RequestsFor([(730u, "AK-47 | Redline (Field-Tested)"), (730u, "StatTrak™ AK-47 | Redline (Minimal Wear)")]) == 2),
		$"{skin} / {skins}");

	Check("market search: an answer already in the old shape passes as it is; anything else isn't a search page",
		(GamerFarm.Core.MarketSearch.ToLegacy("""{"success":true,"total_count":0,"results":[]}""") == """{"success":true,"total_count":0,"results":[]}""")
		&& (GamerFarm.Core.MarketSearch.ToLegacy("""{"data":null}""") == null) && (GamerFarm.Core.MarketSearch.ToLegacy("<html><body>Sign in</body></html>") == null)
		&& (GamerFarm.Core.MarketSearch.ToLegacy("""{"success":true,"lowest_price":"$1.23"}""") == null) && (GamerFarm.Core.MarketSearch.ToLegacy("") == null));

	// Through the price book: the query goes to /market/actions with the page's own header, the answer is read, and a
	// search 404 there stops searches only - the item's own priceoverview still answers.
	const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
	Type pb = typeof(GamerFarm.PriceBook);
	FieldInfo F(string n) => pb.GetField(n, All)!;
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig liveBefore = GamerFarm.Config.Live.Global;
	var getBefore = GamerFarm.Core.SparePrices.Get;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-newsearch-" + Guid.NewGuid().ToString("N"));
	PropertyInfo gapP = pb.GetProperty("GapForTests", All)!;
	object httpBefore = F("Http").GetValue(null)!, httpBBefore = F("HttpB").GetValue(null)!;
	string host = GamerFarm.Core.WebSession.Community.Host;
	List<(string Path, string Query, string Header)> seen = [];
	Func<HttpRequestMessage, HttpResponseMessage> answer = _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
	FakePing Client() => new((request, _) => {
		lock (seen) seen.Add((request.RequestUri!.AbsolutePath, request.RequestUri.Query,
			request.Headers.TryGetValues("x-valve-request-type", out var h) ? string.Join(",", h) : ""));
		return Task.FromResult(answer(request));
	});
	HttpResponseMessage Ok(string body) => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) };
	void Reset() {
		((System.Collections.IDictionary) typeof(GamerFarm.Core.Limiters).GetField("WebBackoff", All)!.GetValue(null)!).Remove(host);
		GamerFarm.Core.Limiters.Remember(host, DateTime.MinValue, 0);
		F("_coolLoaded").SetValue(null, true);
		F("_coolUntil").SetValue(null, DateTime.MinValue);
		F("_coolSeconds").SetValue(null, 0);
		F("_way").SetValue(null, 0);
		F("_goodWay").SetValue(null, 0);
		F("_refusedInRow").SetValue(null, 0);
		F("_checkFirst").SetValue(null, false);
		F("_searchOffUntil").SetValue(null, DateTime.MinValue);
		F("_searchOffMinutes").SetValue(null, 0);
		F("_searchDoubt").SetValue(null, -1);
		F("_lastCall").SetValue(null, DateTime.MinValue);
		((System.Collections.IDictionary) F("Suspects").GetValue(null)!).Clear();
		GamerFarm.Core.SparePrices.Get = GamerFarm.PriceBook.MarketGetAsync;
		GamerFarm.Core.MarketQuotes.Reset();
		GamerFarm.Core.Limiters.Remember("market", DateTime.MinValue, 0);
		lock (seen) seen.Clear();
	}

	try {
		GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { MarketGapSeconds = 8, WebRequestGapMs = 0 };
		gapP.SetValue(null, 0d);
		F("Http").SetValue(null, new HttpClient(Client()));
		F("HttpB").SetValue(null, new HttpClient(Client()));

		Reset();
		answer = r => r.RequestUri!.AbsolutePath == "/market/actions" ? Ok(gameJson) : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
		bool shortlisted = await GamerFarm.Core.SparePrices.PriceGameAsync(220, CancellationToken.None);
		var asked = seen.Count == 1 ? Asked(seen[0].Path + seen[0].Query) : null;
		Check("market search: a game's shortlist is one /market/actions query with the page's header, and prices its cards",
			shortlisted && (seen.Count == 1) && (seen[0].Header == "queryAction") && (Filters(asked) == """{"Game":["app_220"]}""")
			&& (GamerFarm.Core.SparePrices.Cached(220) is { } g220) && (g220.Items.Count == 8) && (g220.Items["220-Alyx Vance"].Cents == 12),
			string.Join(" ", seen.Select(static s => s.Path + " " + s.Header)));

		// The new search answering 404: searches refused, nothing paused - the sale's own price is still asked and answered.
		Reset();
		answer = r => r.RequestUri!.AbsolutePath == "/market/priceoverview/"
			? Ok("""{"success":true,"lowest_price":"$0.07","median_price":"$0.06","volume":"9"}""")
			: new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
		bool searched = await GamerFarm.Core.SparePrices.PriceGameAsync(220, CancellationToken.None);
		GamerFarm.PriceBook.ForListing.Value = true;
		GamerFarm.Core.MarketQuote? quote;
		try { quote = await GamerFarm.Core.MarketQuotes.FetchAsync("220-Alyx Vance", 1, CancellationToken.None); }
		finally { GamerFarm.PriceBook.ForListing.Value = false; }
		Check("market search: a 404 from the search doesn't stop priceoverview pricing - the item is still priced, nothing paused",
			!searched && (quote?.Lowest == 7) && (GamerFarm.PriceBook.PausedUntil == null) && (seen.Count == 2)
			&& (seen[0].Path == "/market/actions") && (seen[1].Path == "/market/priceoverview/"),
			$"{quote?.Lowest} / {GamerFarm.PriceBook.PausedUntil} / {string.Join(" ", seen.Select(static s => s.Path))}");
	} finally {
		GamerFarm.PriceBook.ForListing.Value = false;
		GamerFarm.Core.SparePrices.Get = getBefore;
		GamerFarm.Core.MarketQuotes.Reset();
		((System.Collections.IDictionary) typeof(GamerFarm.Core.Limiters).GetField("WebBackoff", All)!.GetValue(null)!).Remove(host);
		F("Http").SetValue(null, httpBefore);
		F("HttpB").SetValue(null, httpBBefore);
		gapP.SetValue(null, null);
		F("_coolUntil").SetValue(null, DateTime.MinValue);
		F("_coolSeconds").SetValue(null, 0);
		F("_searchOffUntil").SetValue(null, DateTime.MinValue);
		F("_searchOffMinutes").SetValue(null, 0);
		F("_searchDoubt").SetValue(null, -1);
		GamerFarm.Core.Limiters.Remember("market", DateTime.MinValue, 0);
		GamerFarm.Config.Live.Global = liveBefore;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		try { Directory.Delete(tmpRoot, true); } catch (IOException) { }
	}
}
}
