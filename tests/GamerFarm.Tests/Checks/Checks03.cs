using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── failures in the log: the reason is written down, the secrets never are (the scrubber itself: the secrets table) ──
internal static void Block060() {
	string tg = GamerFarm.Log.Where(new Uri("https://api.telegram.org/bot123456789:AAHdqTcvCH1vGWJxfSeofSAs0K5PALDsaw/getUpdates?offset=5&timeout=50"));
	Check("where: a Telegram URL loses the bot token and the query", tg == "api.telegram.org/bot[hidden]/getUpdates", tg);
	string hook = GamerFarm.Log.Where(new Uri("https://discord.com/api/webhooks/1234567890/abcDEF-ghi_jkl.mno"));
	Check("where: a Discord webhook loses its secret", hook == "discord.com/api/webhooks/1234567890/[hidden]", hook);
	string r4r = GamerFarm.Log.Where(new Uri("https://rep4rep.com/pub-api/tasks?apiToken=secret123&steamProfile=7656"));
	Check("where: host and path, never the query", r4r == "rep4rep.com/pub-api/tasks", r4r);
	Check("where: null says so rather than throwing", GamerFarm.Log.Where(null) == "?");

	// The file itself: a caught failure, a crash with its stack, and a background task nobody awaited.
	string logRoot = Path.Combine(Path.GetTempPath(), "nf-logfail-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(logRoot);
	GamerFarm.Log.Suppressed = true;
	GamerFarm.Log.Configure(fileLogging: true, debug: false, logRoot, retentionDays: 14);
	string logFile = Path.Combine(logRoot, "logs", $"gamerFarm-{DateTime.Now:yyyy-MM-dd}.log");

	GamerFarm.Log.Failed("couldn't save the drop run", new IOException("disk full, token=abc123def"), "acct1");
	int written = 0;
	for (int i = 0; i < 5; i++) {
		written += GamerFarm.Log.DebugOnChange("test:acct1", "PICS asked too often: RateLimitExceeded", "acct1") ? 1 : 0;
	}
	int changed = GamerFarm.Log.DebugOnChange("test:acct1", "PICS asked too often: Timeout", "acct1") ? 1 : 0;
	GamerFarm.Log.Recovered("test:acct1");
	int afterRecover = GamerFarm.Log.DebugOnChange("test:acct1", "PICS asked too often: Timeout", "acct1") ? 1 : 0;

	try {
		throw new InvalidOperationException("boom from the crash test");
	} catch (InvalidOperationException e) {
		GamerFarm.Log.Crash(new GamerFarm.Core.Said("crashed: {0}", GamerFarm.Log.Describe(e)), e);
	}

	TaskScheduler.UnobservedTaskException += GamerFarm.Log.OnUnobservedTask;
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	static void Abandon() {
		Task t = Task.Run(static () => throw new FormatException("nobody awaited this"));
		SpinWait.SpinUntil(() => t.IsCompleted, 5000);   // IsCompleted doesn't observe the exception - it is left for the GC
	}
	Abandon();
	for (int i = 0; i < 3; i++) {
		GC.Collect();
		GC.WaitForPendingFinalizers();
	}
	TaskScheduler.UnobservedTaskException -= GamerFarm.Log.OnUnobservedTask;

	GamerFarm.Log.Configure(fileLogging: false, debug: false, logRoot);
	GamerFarm.Log.Suppressed = false;
	string[] lines = File.Exists(logFile) ? File.ReadAllLines(logFile) : [];

	Check("log file: a caught failure says what, whose, the type and the reason", lines.Any(l => l.Contains("|DEBUG|acct1|couldn't save the drop run: IOException: disk full, token=[hidden]")), string.Join(" / ", lines.Take(3)));
	Check("log file: the same failure in a loop is written once", (written == 1) && (lines.Count(l => l.Contains("RateLimitExceeded")) == 1), $"{written} written");
	Check("log file: a different failure, or the same one after a recovery, is written again", (changed == 1) && (afterRecover == 1) && (lines.Count(l => l.Contains("PICS asked too often: Timeout")) == 2));
	Check("log file: a crash is an ERROR line with the reason", lines.Any(l => l.Contains("|ERROR|gamer.farm|crashed: InvalidOperationException: boom from the crash test")));
	Check("log file: ...followed by its stack trace", lines.Any(l => l.Contains("|DEBUG|gamer.farm|   at ") && l.Contains("Checks.")));
	Check("log file: a background task nobody awaited is written down with its stack", lines.Any(l => l.Contains("|ERROR|gamer.farm|a background task failed: FormatException: nobody awaited this"))
		&& lines.Any(l => l.Contains("|DEBUG|gamer.farm|") && l.Contains("FormatException: nobody awaited this") && !l.Contains("|ERROR|")), $"{lines.Length} lines");

	try {
		Directory.Delete(logRoot, true);
	} catch (IOException) {
		// a temp folder - the OS clears it
	}
}

// ── a new comment: who wrote it and what it says, read off Steam's comment list ──────────────────────────────────
internal static void Block061() {
	string html = "\t<div class=\"commentthread_comment responsive_body_text   \" id=\"comment_1\"><div class=\"commentthread_comment_author\">"
		+ "<a class=\"hoverunderline commentthread_author_link\" href=\"https://steamcommunity.com/profiles/1\"><bdi>AEZAKMI</bdi></a>"
		+ "<div class=\"commentthread_comment_timestamp\" title=\"x\" data-timestamp=\"1790720459\">12 minutes ago&nbsp;</div></div>"
		+ "<div class=\"commentthread_comment_text\" id=\"comment_content_1\">\n\t\t\t\t+rep pretty good player &amp; nice\t\t\t</div></div>"
		+ "<div class=\"commentthread_comment responsive_body_text   \" id=\"comment_2\"><div class=\"commentthread_comment_author\">"
		+ "<a class=\"hoverunderline commentthread_author_link\" href=\"x\"><bdi>-thats cute</bdi></a>"
		+ "<div class=\"commentthread_comment_timestamp\" data-timestamp=\"1790533206\">x</div></div>"
		+ "<div class=\"commentthread_comment_text\" id=\"comment_content_2\">This comment is awaiting analysis by our automated content check system.</div></div>";
	List<GamerFarm.Core.Bot.ProfileComment> c = GamerFarm.Core.Bot.ReadComments(html);
	Check("comments: both read, newest first", c.Count == 2 && c[0].At == 1790720459 && c[1].At == 1790533206, string.Join(" | ", c));
	Check("comments: who wrote it and what it says, as plain text", (c.Count > 0) && (c[0].Author == "AEZAKMI") && (c[0].Text == "+rep pretty good player & nice"), c.Count > 0 ? $"{c[0].Author}: {c[0].Text}" : "");
	Check("comments: nothing there reads as none, not a crash", GamerFarm.Core.Bot.ReadComments("<div>no comments</div>").Count == 0);
}

// ── help: a setting that's both whole-app and per-account explains both ─────────────────────────────────────
internal static void Block062() {
	string Help(params string[] args) => (string) typeof(GamerFarm.Commands).GetMethod("Help", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [args])!;
	string both = Help("StatusEveryMinutes");
	Check("help: StatusEveryMinutes explains the whole-app one and the per-account one", both.Contains("For the whole app") && both.Contains("Per account"), both.Length > 120 ? both[..120] : both);
	string one = Help("LegitMode");
	Check("help: a per-account-only setting is explained once, as before", !one.Contains("For the whole app") && one.StartsWith("LegitMode", StringComparison.Ordinal), one.Length > 80 ? one[..80] : one);
}

// ── lifecycle edges: an old run's disconnect, a start that breaks, a failed account that will retry ──────────
internal static async Task Block063Async() {
	const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
	Type bt = typeof(GamerFarm.Core.Bot);

	// Held for the whole block, so nothing here ever connects to Steam: every start waits at it for its login slot.
	var latch = (SemaphoreSlim) typeof(GamerFarm.Core.Limiters).GetField("LoginCooldownLatch", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
	bool tookLatch = latch.Wait(0);
	Check("edges: the login latch is held, so nothing below can sign in for real", latch.CurrentCount == 0);

	var bot = new GamerFarm.Core.Bot("harness-edge-" + Guid.NewGuid().ToString("N")[..6], new GamerFarm.Config.BotConfig());
	FieldInfo session = bt.GetField("_session", Inst)!, opened = bt.GetField("_connectedSession", Inst)!;
	MethodInfo onDisconnected = bt.GetMethod("OnDisconnected", Inst)!;
	var dropped = (SteamKit2.SteamClient.DisconnectedCallback) System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SteamKit2.SteamClient.DisconnectedCallback));

	// Run 7 had a connection and was stopped; its "disconnected" is still waiting in SteamKit's queue. Run 8 starts and
	// queues for its login slot - and then the new pump reads the old message.
	session.SetValue(bot, 7L);
	opened.SetValue(bot, 7L);
	Task run = bot.StartAsync();
	await Task.Delay(300);
	bool waiting = bot.Running && (bot.State == GamerFarm.Core.BotState.Connecting);
	onDisconnected.Invoke(bot, [dropped]);
	await Task.Delay(300);
	Check("stale disconnect: an earlier run's connection dropping is ignored - no 'reconnecting', no second sign-in queued",
		waiting && (bot.State == GamerFarm.Core.BotState.Connecting) && (bot.StatusText == "waiting for a login slot"), $"{bot.State} / {bot.StatusText}");

	// The same message about this run's own connection is a real drop, and reconnects.
	opened.SetValue(bot, session.GetValue(bot));
	onDisconnected.Invoke(bot, [dropped]);
	await Task.Delay(300);
	Check("stale disconnect: ...while this run's own connection dropping still reconnects", (long) session.GetValue(bot)! == 8L
		&& (bot.State == GamerFarm.Core.BotState.Reconnecting), $"run {session.GetValue(bot)}, {bot.State}");
	await bot.StopAsync();
	await Task.WhenAny(run, Task.Delay(5000));
	Check("stale disconnect: stops cleanly after", run.IsCompleted && !bot.Running && (bot.State == GamerFarm.Core.BotState.Stopped), $"{bot.State}");

	// A start that throws after the account is marked running: here the config is gone, so reading "Start paused" does.
	var broken = new GamerFarm.Core.Bot("harness-edge-" + Guid.NewGuid().ToString("N")[..6], new GamerFarm.Config.BotConfig());
	broken.Reconfigure(null!);
	Task first = broken.StartAsync();
	bool ended = first.Wait(5000);
	Check("broken start: not left marked running, and says it failed", ended && !broken.Running && (broken.State == GamerFarm.Core.BotState.Failed)
		&& (bt.GetField("_cts", Inst)!.GetValue(broken) == null) && (bt.GetField("_pump", Inst)!.GetValue(broken) == null), $"running {broken.Running}, {broken.State}");
	broken.Reconfigure(new GamerFarm.Config.BotConfig());
	Task second = broken.StartAsync();
	await Task.Delay(300);
	Check("broken start: ...so the next 'start' starts instead of doing nothing", broken.Running && (broken.State == GamerFarm.Core.BotState.Connecting), $"{broken.State}");
	await broken.StopAsync();
	await Task.WhenAny(second, Task.Delay(5000));

	// "Close when everything's done": a failed account only counts once it has given up.
	MethodInfo finished = typeof(GamerFarm.Core.BotManager).GetMethod("IsFinished", BindingFlags.NonPublic | BindingFlags.Static)!;
	var acct = new GamerFarm.Core.Bot("harness-edge-" + Guid.NewGuid().ToString("N")[..6], new GamerFarm.Config.BotConfig());
	bool Finished() => (bool) finished.Invoke(null, [acct])!;
	FieldInfo running = bt.GetField("_running", Inst)!;
	bt.GetProperty("State")!.SetValue(acct, GamerFarm.Core.BotState.Failed);
	running.SetValue(acct, true);
	bool retrying = Finished() || acct.GaveUp;
	running.SetValue(acct, false);
	bool gaveUp = Finished();
	Check("close when done: a failed sign-in that's about to retry isn't finished", !retrying);
	Check("close when done: ...one that gave up for good is", gaveUp && acct.GaveUp);
	bt.GetProperty("State")!.SetValue(acct, GamerFarm.Core.BotState.Stopped);
	bool stopped = Finished();
	bt.GetProperty("State")!.SetValue(acct, GamerFarm.Core.BotState.Online);
	running.SetValue(acct, true);
	bool online = Finished();
	acct.Cfg.Enabled = false;
	Check("close when done: stopped or switched off is finished, online isn't", stopped && !online && Finished());

	if (tookLatch) {
		latch.Release();
	}
}

// ── the installer's --setup: a save that fails says so, with an exit code and a reason ─────────────────────────
internal static void Block064() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-setup-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	string cfgFile = GamerFarm.Config.ConfigStore.GlobalPath;
	string LastLogLine() => File.Exists(GamerFarm.Config.SetupChoices.LogPath) ? File.ReadAllLines(GamerFarm.Config.SetupChoices.LogPath).LastOrDefault() ?? "" : "";

	try {
		// A config that doesn't load isn't saved over - and that used to come back as 0, "saved".
		File.WriteAllText(cfgFile, "{ not json");
		int broken = GamerFarm.Config.SetupChoices.Run(["WebPort=7301"]);
		Check("setup: a config it can't save over is exit 4, not 'saved'", broken == GamerFarm.Config.SetupChoices.SaveFailed, $"exit {broken}");
		Check("setup: ...and the reason is in logs\\setup.log for the installer", LastLogLine().Contains("--setup exit 4: ") && LastLogLine().Contains("didn't load"), LastLogLine());
		Check("setup: ...and nothing was written over the file", File.ReadAllText(cfgFile) == "{ not json");

		// A file it can't write. Read-only is enough on Windows; on Linux and Mac the save writes a new file and swaps it
		// in, which a read-only file doesn't stop - there, the folder itself is made read-only.
		File.WriteAllText(cfgFile, "{}");
		string cfgDir = Path.GetDirectoryName(cfgFile)!;
		File.SetAttributes(cfgFile, FileAttributes.ReadOnly);
		if (!OperatingSystem.IsWindows()) {
			File.SetUnixFileMode(cfgDir, UnixFileMode.UserRead | UnixFileMode.UserExecute);
		}
		int locked = GamerFarm.Config.SetupChoices.Run(["WebPort=7301"]);
		if (!OperatingSystem.IsWindows()) {
			File.SetUnixFileMode(cfgDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
		}
		File.SetAttributes(cfgFile, FileAttributes.Normal);
		Check("setup: a config file it can't write is exit 4 with why", (locked == GamerFarm.Config.SetupChoices.SaveFailed) && LastLogLine().Contains("couldn't write"), $"exit {locked}: {LastLogLine()}");

		// The refusal keeps its own code, and a refused value never lands in the file - it could be a password.
		int refused = GamerFarm.Config.SetupChoices.Run(["WebPassword=hunter2-secret"]);
		Check("setup: a setting it doesn't take is still exit 2", refused == 2, $"exit {refused}");
		Check("setup: ...named in the log, its value left out", LastLogLine().Contains("--setup exit 2: 'WebPassword'") && !File.ReadAllText(GamerFarm.Config.SetupChoices.LogPath).Contains("hunter2"), LastLogLine());
	} finally {
		// Loaded once more from a good file, so the "didn't load - don't save" flag is off for everything after.
		try {
			File.SetAttributes(cfgFile, FileAttributes.Normal);
			File.WriteAllText(cfgFile, "{}");
			GamerFarm.Config.ConfigStore.LoadGlobal();
		} catch {
			// best effort
		}

		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		try {
			Directory.Delete(tmpRoot, true);
		} catch {
			// the temp folder empties itself eventually
		}
	}
}

// ── farming and trading sweep: held swaps, market pauses, playtime, badges, boosters, listings, keys ────────────
internal static async Task Block065Async() {
	const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
	const BindingFlags Stat = BindingFlags.NonPublic | BindingFlags.Static;
	GamerFarm.Log.Suppressed = true;

	try {
		// A fair swap that would sit in a trade hold is left for you - and stays left, instead of being queued, waited
		// out and turned down again at every look.
		var tbot = new GamerFarm.Core.Bot("harness-heldswap", new GamerFarm.Config.BotConfig { AcceptFairCardSwaps = true });
		var trades = new GamerFarm.Modules.Trading(tbot);
		Type tt = typeof(GamerFarm.Modules.Trading);
		var verdicts = (IDictionary) tt.GetField("_fair", Inst)!.GetValue(trades)!;
		MethodInfo handle = tt.GetMethod("HandleAsync", Inst)!;
		GamerFarm.Core.TradeOffers.Item SCard(string name) => new(753, "6", 1, 1, 0, 1, "Trading Card", name, 440, true);
		GamerFarm.Core.TradeOffers.Offer Swap(ulong id) => new(id, 76561198000000123UL, GamerFarm.Core.TradeOffers.Active, false, null, [SCard("A")], [SCard("B")]);
		async Task<(bool, bool)> Handle(ulong id) => await (Task<(bool, bool)>) handle.Invoke(trades,
			[Swap(id), new Dictionary<ulong, GamerFarm.Modules.Trading.Way>(), new HashSet<ulong>(), false, CancellationToken.None])!;

		verdicts[2UL] = (true, DateTime.UtcNow);
		(bool queuedActed, _) = await Handle(2);
		Check("held swap: an ordinary fair swap is queued to be answered", queuedActed && (trades.WaitingCount == 1), $"{trades.WaitingCount} waiting");
		tt.GetMethod("LeaveHeldSwap", Inst)!.Invoke(trades, [1UL]);
		verdicts[1UL] = (true, DateTime.UtcNow);   // what the next look's judging finds: the cards still fit
		(bool heldActed, bool heldSwapped) = await Handle(1);
		Check("held swap: one that would be held isn't queued again at the next look", !heldActed && !heldSwapped && (trades.WaitingCount == 1), $"{trades.WaitingCount} waiting");
		await tbot.DisposeAsync();

		// The market said 429: the lookups already queued behind that one wait it out too, instead of each asking anyway.
		Type pb = typeof(GamerFarm.PriceBook);
		FieldInfo PF(string n) => pb.GetField(n, Stat)!;
		var priceGate = (SemaphoreSlim) PF("Gate").GetValue(null)!;
		PF("_coolLoaded").SetValue(null, true);
		PF("_coolUntil").SetValue(null, DateTime.MinValue);
		PF("_lastCall").SetValue(null, DateTime.MinValue);
		await priceGate.WaitAsync();
		Task<decimal?> queuedLookup = GamerFarm.PriceBook.FetchAsync(753, "harness-no-such-item", CancellationToken.None);
		await Task.Delay(200);
		bool waitedItsTurn = !queuedLookup.IsCompleted;
		PF("_coolUntil").SetValue(null, DateTime.UtcNow.AddMinutes(15));   // the one ahead of it was just refused
		priceGate.Release();
		bool answered = await Task.WhenAny(queuedLookup, Task.Delay(5000)) == queuedLookup;
		Check("prices: a lookup queued behind a refused one doesn't ask the market", waitedItsTurn && answered && (queuedLookup.Result == null)
			&& ((DateTime) PF("_lastCall").GetValue(null)! == DateTime.MinValue));
		PF("_coolUntil").SetValue(null, DateTime.MinValue);

		// Building playtime: the hours go onto the queue's own copies, so the next look (reusing the queue) farms the game.
		var fbot = new GamerFarm.Core.Bot("harness-bump", new GamerFarm.Config.BotConfig());
		var bumper = new GamerFarm.Modules.CardFarmer(fbot);
		var bumpQueue = (List<GamerFarm.Modules.FarmTarget>) typeof(GamerFarm.Modules.CardFarmer).GetField("_queue", Inst)!.GetValue(bumper)!;
		bumpQueue.Add(new GamerFarm.Modules.FarmTarget { AppId = 400, HoursPlayed = 2.9f, CardsRemaining = 3 });
		bumpQueue.Add(new GamerFarm.Modules.FarmTarget { AppId = 620, HoursPlayed = 1.0f, CardsRemaining = 4 });
		typeof(GamerFarm.Modules.CardFarmer).GetMethod("NoteBumped", Stat)!.Invoke(null, [bumper.Queue, TimeSpan.FromMinutes(7)]);
		Check("bump: 7 minutes on a game at 2.9h puts it over a 3h line in the queue itself", bumper.Queue[0].HoursPlayed >= 3.0f, $"{bumper.Queue[0].HoursPlayed:0.00}h");
		Check("bump: every game in the batch got the time", Math.Abs(bumper.Queue[1].HoursPlayed - 1.1167f) < 0.01f, $"{bumper.Queue[1].HoursPlayed:0.000}h");
		await fbot.DisposeAsync();

		// Badges: a game's foil set and its plain one are two crafts, not one.
		Type bcT = typeof(GamerFarm.Modules.BadgeCraft);
		Type craftT = bcT.GetNestedType("Craftable", BindingFlags.NonPublic)!;
		var readyList = (IList) Activator.CreateInstance(typeof(List<>).MakeGenericType(craftT))!;
		MethodInfo toRead = bcT.GetMethod("CardPagesToRead", Stat)!;
		List<(uint App, bool Foil)> Pages() => (List<(uint App, bool Foil)>) toRead.Invoke(null, [new List<(uint App, bool Foil)> { (730, false), (730, true), (730, false) }, readyList])!;
		List<(uint App, bool Foil)> both = Pages();
		Check("craft: both the plain and the foil card page of one game are read", both.Count == 2 && both.Contains((730u, false)) && both.Contains((730u, true)), string.Join(" ", both));
		readyList.Add(Activator.CreateInstance(craftT, [730u, 1, 0, 1])!);
		List<(uint App, bool Foil)> foilOnly = Pages();
		Check("craft: with the plain set already read, the foil one still is", foilOnly.Count == 1 && foilOnly[0] == (730u, true), string.Join(" ", foilOnly));
		var craftButtons = (IList) bcT.GetMethod("Parse", Stat)!.Invoke(null, ["onclick=\"CraftBadge( 730, 1, 0, 1 )\" ... onclick=\"CraftBadge( 730, 1, 1, 1 )\" ... onclick=\"CraftBadge( 730, 1, 0, 1 )\""])!;
		Check("craft: craft buttons for a game's plain and foil sets are both kept", craftButtons.Count == 2, $"{craftButtons.Count}");

		// A sweep that finds nothing to craft doesn't inherit "more to craft" from the one before and come back in hours.
		var cbot = new GamerFarm.Core.Bot("harness-craftmore", new GamerFarm.Config.BotConfig { CraftBadges = true });
		var crafter = new GamerFarm.Modules.BadgeCraft(cbot);
		FieldInfo moreToCraft = bcT.GetField("_moreToCraft", Inst)!;
		moreToCraft.SetValue(crafter, true);
		int made = await crafter.SweepAsync(CancellationToken.None);
		Check("craft: a sweep that read nothing isn't 'more to craft' because the last one was", (made == 0) && !(bool) moreToCraft.GetValue(crafter)!);
		await cbot.DisposeAsync();

		// Booster packs in a waiting trade offer (a timed send of boosters, say) aren't opened out of it.
		var packInv = new GamerFarm.Core.InventoryContents { Complete = true };
		void AddItem(ulong id, string cls, string type, string name, string app) {
			packInv.Assets.Add(System.Text.Json.JsonDocument.Parse($"{{\"assetid\":\"{id}\",\"classid\":\"{cls}\",\"instanceid\":\"0\"}}").RootElement);
			packInv.Descriptions[cls + "_0"] = System.Text.Json.JsonDocument.Parse($"{{\"type\":\"{type}\",\"name\":\"{name}\",\"market_fee_app\":\"{app}\"}}").RootElement;
		}
		AddItem(7, "p", "Booster Pack", "Dota 2 Booster Pack", "570");
		AddItem(8, "p", "Booster Pack", "Dota 2 Booster Pack", "570");
		AddItem(9, "c", "Dota 2 Trading Card", "Axe", "570");
		var packs = (List<(string App, ulong Asset)>) bcT.GetMethod("Packs", Stat)!.Invoke(null, [packInv, new HashSet<ulong> { 8 }])!;
		Check("boosters: the packs are found, and one promised in a waiting trade is left shut", packs.Count == 1 && packs[0] == ("570", 7ul), string.Join(" ", packs));

		// A market listing confirmed through the authenticator is called a market listing, not a trade offer.
		MethodInfo confirmedLine = typeof(GamerFarm.Core.Bot).GetMethod("Confirmed", Stat)!;
		string Line(int type, ulong creator) => confirmedLine.Invoke(null, [new GamerFarm.Core.Confirmations.Item(1, 2, creator, type, "", "", [], "", 0)])!.ToString()!;
		Check("confirm: a market listing says so", Line(3, 5123) == "confirmed market listing 5123 with its authenticator", Line(3, 5123));
		Check("confirm: a trade offer still says trade offer", Line(2, 77) == "confirmed trade offer 77 with its authenticator", Line(2, 77));

		// A queued key an account can never use (already owned, another region's) isn't tried on it again - and once every
		// account has said so, the key goes.
		Check("keys: owned already is for good, a rate limit isn't",
			new GamerFarm.Core.RedeemResult(SteamKit2.EPurchaseResultDetail.AlreadyPurchased, "", []).NotForThisAccount
			&& !new GamerFarm.Core.RedeemResult(SteamKit2.EPurchaseResultDetail.RateLimited, "", []).NotForThisAccount
			&& !new GamerFarm.Core.RedeemResult(SteamKit2.EPurchaseResultDetail.BadActivationCode, "", []).NotForThisAccount);
		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string keyRoot = Path.Combine(Path.GetTempPath(), "nf-keys-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(keyRoot, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(keyRoot);

		try {
			Type kq = typeof(GamerFarm.Core.KeyQueue);
			GamerFarm.Core.KeyQueue.Clear();
			const string Key = "HARNS-KEYQU-EUE01";
			GamerFarm.Core.KeyQueue.Add([Key]);
			bool allAfterA = GamerFarm.Core.KeyQueue.RefusedOn(Key, "a", ["a", "b"]);
			var forA = GamerFarm.Core.KeyQueue.Next((account, refused) => (account == null) && !refused.Contains("a", StringComparer.OrdinalIgnoreCase));
			var forB = GamerFarm.Core.KeyQueue.Next((account, refused) => (account == null) && !refused.Contains("b", StringComparer.OrdinalIgnoreCase));
			Check("keys: an account that refused a key for good isn't handed it again; the others still are", !allAfterA && (forA == null) && (forB?.Key == Key));

			// Kept across a restart: read back from the file.
			kq.GetField("_loaded", Stat)!.SetValue(null, false);
			((IList) kq.GetField("Pending", Stat)!.GetValue(null)!).Clear();
			var readBack = GamerFarm.Core.KeyQueue.Next(static (_, _) => true);
			Check("keys: who refused it survives a restart", readBack is { } r && r.RefusedBy.SequenceEqual(new[] { "a" }), string.Join(",", readBack?.RefusedBy ?? Array.Empty<string>()));
			Check("keys: once every account has refused it, nobody is left to try", GamerFarm.Core.KeyQueue.RefusedOn(Key, "B", ["a", "b"]));
			GamerFarm.Core.KeyQueue.Clear();
		} finally {
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);

			try {
				Directory.Delete(keyRoot, true);
			} catch (IOException) {
				// a temp folder - the OS clears it
			}
		}
	} finally {
		GamerFarm.Log.Suppressed = false;
	}
}

// ── only what Steam confirms counts: listings, crafts, packs, declines, comments, busy sends, guest passes ─────────
internal static async Task Block066Async() {
	const BindingFlags Stat = BindingFlags.NonPublic | BindingFlags.Static;
	GamerFarm.Log.Suppressed = true;

	try {
		// Listings to confirm: by asset id, or - re-numbered by Steam - the same card at the same price, listed this run.
		DateTime runStart = DateTime.UtcNow.AddMinutes(-5);
		List<GamerFarm.Core.Seller.Offer> listed = [new(1, "Game", "A", 6, 5, 3, "440-A"), new(2, "Game", "B", 9, 8, 6, "440-B")];
		List<GamerFarm.Core.Seller.Listing> onMarket = [
			new(10, 1, "440-A", 3, DateTime.UtcNow, true),                      // ours, same asset id
			new(11, 99, "440-B", 6, DateTime.UtcNow, true),                     // ours, given a new asset id
			new(12, 98, "440-B", 6, DateTime.UtcNow.AddDays(-2), true),         // the owner's own, from days ago
			new(13, 97, "440-C", 6, DateTime.UtcNow, true),                     // another card
			new(14, 96, "440-B", 6, DateTime.UtcNow, false)];                   // already live - nothing to confirm
		var pending = (List<ulong>) typeof(GamerFarm.Core.Seller).GetMethod("MatchPending", Stat)!.Invoke(null, [onMarket, listed, runStart])!;
		Check("listings: ours are found by asset id or, re-numbered, by card and price - nothing else", pending.Order().SequenceEqual(new ulong[] { 10, 11 }), string.Join(",", pending));
		List<GamerFarm.Core.Seller.Listing> twoLike = [new(20, 90, "440-B", 6, DateTime.UtcNow, true), new(21, 91, "440-B", 6, DateTime.UtcNow, true)];
		var one = (List<ulong>) typeof(GamerFarm.Core.Seller).GetMethod("MatchPending", Stat)!.Invoke(null, [twoLike, listed, runStart])!;
		Check("listings 1.8.6: two that look like the one card listed - which is ours can't be told, so neither is confirmed (left for the phone)",
			one.Count == 0, string.Join(",", one));

		// Crafts and packs: only an explicit yes.
		MethodInfo succeeded = typeof(GamerFarm.Modules.BadgeCraft).GetMethod("Succeeded", Stat)!;
		bool Ok(string? body, string field) => (bool) succeeded.Invoke(null, [body, field])!;
		Check("craft/pack: success 1 or true is a yes", Ok("""{"success":1,"rgDroppedItems":[]}""", "rgDroppedItems") && Ok("""{"success":true}""", "rgItems"));
		Check("craft/pack: no success flag but the result that only comes on success is a yes", Ok("""{"rgItems":[{"name":"x"}]}""", "rgItems"));
		Check("craft/pack: a numeric failure code, false, an HTML page or nothing is a no",
			!Ok("""{"success":2}""", "rgItems") && !Ok("""{"success":16,"rgItems":[]}""", "rgItems") && !Ok("""{"success":false}""", "rgItems")
			&& !Ok("<html>too many requests</html>", "rgItems") && !Ok(null, "rgItems") && !Ok("{}", "rgDroppedItems"));

		// Declines and cancels: only when Steam hands the offer back, or says success.
		MethodInfo answered = typeof(GamerFarm.Modules.Trading).GetMethod("OfferAnswered", Stat)!;
		bool Answered(string? body, ulong id) => (bool) answered.Invoke(null, [body, id])!;
		Check("decline/cancel: Steam handing the offer's id back is done", Answered("""{"tradeofferid":"7123"}""", 7123) && Answered("""{"tradeofferid":7123}""", 7123));
		Check("decline/cancel: another id, an error, an HTML page or nothing isn't",
			!Answered("""{"tradeofferid":"999"}""", 7123) && !Answered("""{"strError":"There was an error (28)"}""", 7123) && !Answered("<html>Sign In</html>", 7123) && !Answered(null, 7123));

		// Rep4rep: a comment that never left this PC isn't counted (Plugins/Comments.cs says NotSent), and the next try backs off.
		Check("rep4rep: a comment that couldn't be sent is NotSent - nothing counted", GamerFarm.Plugins.Comments.Read(null, false).Outcome == GamerFarm.Plugins.PluginCommentOutcome.NotSent);
		int W(int run) => GamerFarm.Addons.Rep4Rep.Commenter.NotSentWaitSeconds(run);
		Check("rep4rep: not sent backs off - 5, 10, 20, 40, then 60 minutes at most", (W(1) / 60 is >= 5 and < 7) && (W(2) / 60 is >= 10 and < 12) && (W(4) / 60 is >= 40 and < 42) && (W(9) / 60 is >= 60 and < 62),
			$"{W(1) / 60} {W(2) / 60} {W(4) / 60} {W(9) / 60}");

		// A timed send that found every item busy says so - and tries again in minutes, not at the next period.
		var sbot = new GamerFarm.Core.Bot("harness-busysend", new GamerFarm.Config.BotConfig());
		MethodInfo sendClaimed = typeof(GamerFarm.Core.Looting).GetMethod("SendClaimedAsync", Stat)!;
		List<GamerFarm.Core.Looting.Item> noItems = [];
		async Task<(string, bool)> SendWith(int busyCount) => await (Task<(string, bool)>) sendClaimed.Invoke(null,
			[sbot, 76561198000000002UL, "", "cards", noItems, noItems, new HashSet<uint>(), 0, noItems, busyCount, CancellationToken.None])!;
		(string busyText, bool isBusy) = await SendWith(3);
		(_, bool notBusy) = await SendWith(0);
		Check("send: everything busy is told apart from nothing to send", isBusy && !notBusy && busyText.Contains("being sent or sold", StringComparison.Ordinal), busyText);
		MethodInfo busyRetry = typeof(GamerFarm.Modules.Sender).GetMethod("BusyRetry", Stat)!;
		TimeSpan? Retry(bool busy, int tries) => (TimeSpan?) busyRetry.Invoke(null, [busy, tries]);
		Check("send: busy tries again in 3-8 minutes, a few times, then waits for its usual time",
			(Retry(true, 1) is { } r1) && (r1 >= TimeSpan.FromMinutes(3)) && (r1 <= TimeSpan.FromMinutes(8)) && (Retry(true, 6) != null) && (Retry(true, 7) == null) && (Retry(false, 0) == null));
		await sbot.DisposeAsync();

		// Guest passes: a no that may pass is tried again later; a lasting one, or the fourth, is given up on.
		MethodInfo passRetry = typeof(GamerFarm.Modules.Gifts).GetMethod("PassRetry", Stat)!;
		TimeSpan? Pass(SteamKit2.EResult result, int tries) => (TimeSpan?) passRetry.Invoke(null, [result, tries]);
		Check("gifts: a busy Steam is asked again in 30m, 2h, 8h", (Pass(SteamKit2.EResult.Busy, 1) == TimeSpan.FromMinutes(30))
			&& (Pass(SteamKit2.EResult.Fail, 2) == TimeSpan.FromHours(2)) && (Pass(SteamKit2.EResult.ServiceUnavailable, 3) == TimeSpan.FromHours(8)));
		Check("gifts: ...then given up; an expired or already-redeemed pass isn't asked again", (Pass(SteamKit2.EResult.Busy, 4) == null)
			&& (Pass(SteamKit2.EResult.Expired, 1) == null) && (Pass(SteamKit2.EResult.AlreadyRedeemed, 1) == null));
	} finally {
		GamerFarm.Log.Suppressed = false;
	}
}

// ── the dashboard's sign-in lockout and the "Public address" link ────────────────────────────────────────────────
internal static async Task Block067Async() {
	const BindingFlags Internal = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
	DateTime now = new(2026, 9, 29, 12, 0, 0, DateTimeKind.Utc);
	int After((int, DateTime)? previous) => (int) typeof(GamerFarm.Web.WebHost).GetMethod("FailuresAfter", Internal)!.Invoke(null, [previous, now])!;
	Check("sign-in: the first wrong guess counts one", After(null) == 1);
	Check("sign-in: a wrong guess inside the window adds to the count", After((3, now.AddMinutes(40))) == 4);
	Check("sign-in: old guesses whose time is up don't count - a typo today after four last week is one, not a lockout", After((4, now.AddDays(-4))) == 1);
	Check("sign-in: one typo after a lockout ran out doesn't start another", After((5, now.AddSeconds(-1))) == 1);

	string? Out(string typed) => (string?) typeof(GamerFarm.Core.DashboardLinks).GetMethod("Outside", Internal)!.Invoke(null, [typed, 7242, "http"]);
	Check("public address: a bare name gets the port", Out("myname.duckdns.org") == "http://myname.duckdns.org:7242/", Out("myname.duckdns.org") ?? "null");
	Check("public address: a port typed is kept", Out("http://1.2.3.4:8080") == "http://1.2.3.4:8080/", Out("http://1.2.3.4:8080") ?? "null");
	Check("public address: https (a proxy in front) is left on its own port", Out("https://farm.example.com") == "https://farm.example.com/", Out("https://farm.example.com") ?? "null");
	Check("public address: the port goes after the name, not after a path", Out("example.com/farm") == "http://example.com:7242/farm/", Out("example.com/farm") ?? "null");
	Check("public address: nothing typed is no link", Out("  ") == null);

	// ── settings: a choice by its label, and a number that isn't one ──
	var cfgC = new GamerFarm.Config.BotConfig { OnlineStatus = 1, HoursUntilCardDrops = 3 };
	var persona = GamerFarm.Config.Settings.FindBot("OnlineStatus")!;
	Check("choice: nothing typed isn't the first choice (it set Appear as to offline)", (GamerFarm.Config.Settings.Apply(cfgC, persona, "") != null) && (cfgC.OnlineStatus == 1));
	Check("choice: the start of two labels ('o' - offline, online) is refused, not the first one listed", (GamerFarm.Config.Settings.Apply(cfgC, persona, "o") != null) && (cfgC.OnlineStatus == 1));
	Check("choice: a whole label, and the start of just one, still work",
		(GamerFarm.Config.Settings.Apply(cfgC, persona, "online") == null) && (cfgC.OnlineStatus == 1) && (GamerFarm.Config.Settings.Apply(cfgC, persona, "invis") == null) && (cfgC.OnlineStatus == 7));
	var hoursDef = GamerFarm.Config.Settings.FindBot("HoursUntilCardDrops")!;
	Check("float: 'nan' is refused - it passed the range check and then no save of that account could be written",
		(GamerFarm.Config.Settings.Apply(cfgC, hoursDef, "nan") != null) && (GamerFarm.Config.Settings.Apply(cfgC, hoursDef, "Infinity") != null) && (cfgC.HoursUntilCardDrops == 3f));

	// ── config files: an explicit null is the default, not a crash later ──
	var nulled = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>("""{ "IdleGames": null, "GameWeights": null, "SteamLogin": "x" }""")!;
	GamerFarm.Config.ConfigStore.FillNulls(nulled);
	Check("config: a list or text written as null comes back as its default", (nulled.IdleGames != null) && (nulled.GameWeights != null) && (nulled.SteamLogin == "x"));

	// ── names: what a new account may be called ──
	Check("names: 'all' can't be an account - every command reads it as every account", !GamerFarm.Config.ConfigStore.IsPlainBotName("all") && !GamerFarm.Config.ConfigStore.IsPlainBotName("ALL"));
	Check("names: letters, numbers, dashes and underscores - nothing else", GamerFarm.Config.ConfigStore.IsPlainBotName("farm-1_b") && !GamerFarm.Config.ConfigStore.IsPlainBotName("o'brien") && !GamerFarm.Config.ConfigStore.IsPlainBotName("two words"));

	// ── Steam chat: a master of one account commands that account, not the app ──
	bool Refuses(string verb) => (bool) typeof(GamerFarm.Commands).GetMethod("SteamChatRefuses", Internal)!.Invoke(null, [verb])!;
	Check("steam chat: the app's settings, the dashboard, updates and files on this PC are refused", Refuses("set") && Refuses("anywhere") && Refuses("dashboard") && Refuses("update") && Refuses("import") && Refuses("redeem"));
	Check("steam chat: the account's own everyday commands still work", !Refuses("pause") && !Refuses("status") && !Refuses("2fa") && !Refuses("offers"));

	GamerFarm.Config.GlobalConfig liveBefore = GamerFarm.Config.Live.Global;
	var chatMgr = new GamerFarm.Core.BotManager(liveBefore);
	string one = "harness-chat-" + Guid.NewGuid().ToString("N")[..6], other = one + "b";
	await chatMgr.AddAsync(one, new GamerFarm.Config.BotConfig { Enabled = false });
	await chatMgr.AddAsync(other, new GamerFarm.Config.BotConfig { Enabled = false });
	bool Past(string line) => (bool) typeof(GamerFarm.Commands).GetMethod("ReachesPast", Internal)!.Invoke(null, [chatMgr, line, one])!;
	Check("steam chat: another account named, or all of them, is refused", Past($"confirm {other} all") && Past("2fa all") && Past($"trade accept {other} 1") && Past($"send {other} to {one}"));
	Check("steam chat: this account itself, and its items sent to another, are fine",
		!Past($"pause {one}") && !Past($"confirm {one} all") && !Past($"trade accept {one} all") && !Past($"send {one} to {other}") && !Past("status"));
	await chatMgr.RemoveAsync(one);
	await chatMgr.RemoveAsync(other);
	GamerFarm.Config.Live.Global = liveBefore;

	// ── Telegram: a big block is cut a whole line at a time, and stays HTML Telegram can read (a summary: see "daily and weekly summaries") ──
	Type notifier = typeof(GamerFarm.Core.Notifier);
	Type blockType = notifier.GetNestedType("Block", BindingFlags.NonPublic | BindingFlags.Public)!;
	string Part(GamerFarm.Topic topic, List<string> lines) => (string) notifier.GetMethod("TelegramPart", Internal)!.Invoke(null, [Activator.CreateInstance(blockType, topic, "report", lines)])!;
	string many = Part(GamerFarm.Topic.Cards, [.. Enumerable.Range(1, 15).Select(static i => $"account{i} & co " + new string('x', 300))]);
	Check("telegram: a long block stays under the limit", many.Length <= 3900, $"{many.Length}");
	Check("telegram: ...cut between lines, never through an &amp;", !many.Contains("&am\n", StringComparison.Ordinal) && many.EndsWith("\n…", StringComparison.Ordinal), many[^20..]);
	string lone = Part(GamerFarm.Topic.Cards, [new string('<', 5000)]);
	Check("telegram: one line too long on its own is cut short, still whole entities", (lone.Length <= 3900) && lone.EndsWith("&lt;…", StringComparison.Ordinal), $"{lone.Length}");

	// ── ASF: what a bot file leaves out means what it means to ASF ──
	string asfDir = Path.Combine(Path.GetTempPath(), "nf-asf-" + Guid.NewGuid().ToString("N")[..8]);
	Directory.CreateDirectory(asfDir);
	static string Url64(string s) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
	string expired = Url64("{\"alg\":\"EdDSA\",\"typ\":\"JWT\"}") + "." + Url64("{\"iss\":\"steam\",\"sub\":\"76561198000000009\",\"exp\":1000}") + ".c2ln";
	File.WriteAllText(Path.Combine(asfDir, "ASF.json"), """{ "SteamOwnerID": 76561198000000042 }""");
	File.WriteAllText(Path.Combine(asfDir, "plain.json"), """{ "SteamPassword": "pw", "SendTradePeriod": 24 }""");
	File.WriteAllText(Path.Combine(asfDir, "plain.db"), $$"""{ "BackingRefreshToken": "{{expired}}" }""");
	File.WriteAllText(Path.Combine(asfDir, "half.json"), """{ "SteamLogin": "halflogin", "Enabled": true, "SteamParentalCode": "0", "SteamUserPermissions": { "76561198000000077": 3.0 }, "FarmingPreferences": 128 }""");
	File.WriteAllText(Path.Combine(asfDir, "half.maFile.PENDING"), """{"shared_secret":"cGVuZGluZy1zaGFyZWQtc2VjcmV0MTI=","account_name":"halflogin"}""");
	var asfRead = GamerFarm.Config.AsfImport.Read(asfDir);
	var plainBot = asfRead.Accounts.First(static a => a.Key == "plain");
	var halfBot = asfRead.Accounts.First(static a => a.Key == "half");
	Check("import asf: a bot whose file leaves Enabled out comes in off, as ASF has it", !plainBot.Config.Enabled && halfBot.Config.Enabled);
	Check("import asf: no SteamLogin is no login - not the bot's own name", plainBot.SteamLogin.Length == 0, plainBot.SteamLogin);
	Check("import asf: a login token that has run out isn't brought (it was tried first, and failed the account)",
		(plainBot.Token == null) && plainBot.Notes.Any(static n => n.ToString().Contains("run out", StringComparison.Ordinal)));
	Check("import asf: an unfinished authenticator (.maFile.PENDING) isn't taken for a real one", halfBot.MaFile == null);
	Check("import asf: no Master on the bot - its items go to ASF's owner, as ASF sends them", plainBot.Config.TradeMasters == "76561198000000042", plainBot.Config.TradeMasters);
	Check("import asf: a permission level written 3.0 still counts, and doesn't stop the read", halfBot.Config.TradeMasters == "76561198000000077", halfBot.Config.TradeMasters);
	Check("import asf: a Family View PIN of 0 isn't a PIN", halfBot.Config.SteamParentalCode.Length == 0);
	Check("import asf: the sale event (AutoSteamSaleEvent) only where ASF had it on, and the badge clearing only if asked",
		halfBot.Config is { ClaimEventItems: true, DiscoveryQueue: 1 } && plainBot.Config is { ClaimEventItems: false, DiscoveryQueue: 0, ClearInventoryNotifications: false });

	try {
		Directory.Delete(asfDir, true);
	} catch (IOException) {
		// a temp folder - the OS clears it
	}

	// ── any import: the same Steam account under another name is that account, not a second copy ──
	string had = "harness-dupe-" + Guid.NewGuid().ToString("N")[..6];
	GamerFarm.Config.ConfigStore.SaveBot(had, new GamerFarm.Config.BotConfig { SteamLogin = "Dupe-Login-X", Enabled = false });
	var dupeScan = new GamerFarm.Config.ImportScan { Tool = "asf", ToolName = "ArchiSteamFarm" };
	dupeScan.Accounts.Add(new GamerFarm.Config.ImportedAccount { Key = "k1", Name = had + "-main", SteamLogin = "dupe-login-x", Config = new GamerFarm.Config.BotConfig { SteamLogin = "dupe-login-x", Enabled = false } });
	dupeScan.Accounts.Add(new GamerFarm.Config.ImportedAccount { Key = "k2", Name = had + "-new", SteamLogin = "dupe-login-y", Config = new GamerFarm.Config.BotConfig { SteamLogin = "dupe-login-y", Enabled = false } });
	dupeScan.Accounts.Add(new GamerFarm.Config.ImportedAccount { Key = "k3", Name = had + "-again", SteamLogin = "DUPE-LOGIN-Y", Config = new GamerFarm.Config.BotConfig { SteamLogin = "DUPE-LOGIN-Y", Enabled = false } });
	var dupeOut = GamerFarm.Config.IdlerImport.Apply(dupeScan, [new("k1"), new("k2"), new("k3")], new GamerFarm.Config.GlobalConfig());
	Check("import: an account already here under another name is left alone, not added again", !File.Exists(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, had + "-main.json"))
		&& dupeOut.Notes.Any(n => n.ToString().Contains($"already here as {had}", StringComparison.Ordinal)));
	Check("import: the same login twice in one import comes in once", (dupeOut.Imported == 1) && File.Exists(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, had + "-new.json"))
		&& !File.Exists(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, had + "-again.json")), $"{dupeOut.Imported} imported");

	foreach (string f in new[] { had, had + "-new" }) {
		File.Delete(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, f + ".json"));
	}

	// ── names Windows keeps for devices ──
	Check("names: con, nul, com1, lpt9 - with or without an extension - are refused",
		new[] { "con", "NUL", "com1", "Lpt9", "aux.txt", "prn.json" }.All(static n => GamerFarm.Config.ConfigStore.IsReservedName(n) && !GamerFarm.Config.ConfigStore.IsValidBotName(n))
		&& GamerFarm.Config.ConfigStore.NameProblem("con") is not null && GamerFarm.Config.ConfigStore.NameProblem("farm1") is null);
	Check("names: ones that only look like them are fine", !GamerFarm.Config.ConfigStore.IsReservedName("console") && !GamerFarm.Config.ConfigStore.IsReservedName("com10") && !GamerFarm.Config.ConfigStore.IsReservedName("nulls"));
	string NameFor(string login) => (string) typeof(GamerFarm.Config.AsfImport).Assembly.GetType("GamerFarm.Config.ImportFiles")!
		.GetMethod("NameFor", Internal)!.Invoke(null, [login, "x", new List<string>()])!;
	Check("names: an import's name from a login like 'con' or 'all' gets a 1 on the end", (NameFor("con") == "con1") && (NameFor("all") == "all1"), $"{NameFor("con")} {NameFor("all")}");

	// ── ASF: the whole FarmingOrders list, in turn ──
	var orderBot = new GamerFarm.Config.BotConfig();
	var orderAcct = new GamerFarm.Config.ImportedAccount { Key = "o", Name = "o", Config = orderBot };
	typeof(GamerFarm.Config.AsfImport).GetMethod("ApplyFarmingOrders", Internal)!.Invoke(null, [new List<int> { 0, 10, 3, 5 }, orderBot, orderAcct]);
	Check("import asf: the first order with a match wins, not just the first one (BadgeLevels first, then CardDrops)", orderBot.FarmingOrder == 2, $"{orderBot.FarmingOrder}");
	Check("import asf: ...and it says which ones it couldn't match, and which came after", orderAcct.Notes.Any(static n => n.ToString().Contains("BadgeLevelsAscending", StringComparison.Ordinal))
		&& orderAcct.Notes.Any(static n => n.ToString().Contains("HoursAscending", StringComparison.Ordinal)), string.Join(" | ", orderAcct.Notes));

	// ── plugins: an async handler that throws after its await is logged, not the end of the app ──
	Type hostType = typeof(GamerFarm.Plugins.IPluginHost).Assembly.GetType("GamerFarm.Plugins.Host")!;
	var plugMgr = new GamerFarm.Core.BotManager(GamerFarm.Config.Live.Global);
	var host = (GamerFarm.Plugins.IPluginHost) Activator.CreateInstance(hostType, [plugMgr, "harness-plugin"])!;
	var plugBot = new GamerFarm.Core.Bot("harness-plug", new GamerFarm.Config.BotConfig());
	bool heard = false;
	host.AccountOnline += static _ => throw new InvalidOperationException("thrown straight away");
	host.AccountOnline += async _ => { await Task.Delay(20); throw new InvalidOperationException("thrown after an await"); };
	host.AccountOnline += _ => heard = true;
	FieldInfo caught = hostType.GetField("Caught", BindingFlags.NonPublic | BindingFlags.Static)!;
	int caughtBefore = (int) caught.GetValue(null)!;
	hostType.GetMethod("RaiseOnline", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(host, [plugBot]);
	SpinWait.SpinUntil(() => (int) caught.GetValue(null)! >= caughtBefore + 2, 3000);
	Check("plugins: a handler that throws - before or after an await - is caught and logged, and the others still hear it",
		heard && ((int) caught.GetValue(null)! == caughtBefore + 2), $"{(int) caught.GetValue(null)! - caughtBefore} caught");
	await plugBot.DisposeAsync();
}

// ── human mode: nothing it sends reaches Steam while you're on the account, and the day's log line says what to expect ──
internal static async Task Block068Async() {
	const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
	const BindingFlags Stat = BindingFlags.NonPublic | BindingFlags.Static;
	Type ht = typeof(GamerFarm.Modules.HumanMode);
	Type bt = typeof(GamerFarm.Core.Bot);
	FieldInfo HF(string f) => ht.GetField(f, Inst) ?? throw new MissingFieldException(f);
	void Set(object h, string f, object? v) => HF(f).SetValue(h, v);
	void BotSet(GamerFarm.Core.Bot b, string p, object? v) => bt.GetProperty(p)!.SetValue(b, v);
	object? BotField(GamerFarm.Core.Bot b, string f) => bt.GetField(f, Inst)!.GetValue(b);

	// On a break it had gone Away, and then you sat down at your own PC and started a game on the account.
	string oname = "harness-owner-" + Guid.NewGuid().ToString("N")[..6];
	var obot = new GamerFarm.Core.Bot(oname, new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:70, 440:30" });
	var oh = new GamerFarm.Modules.HumanMode(obot);
	obot.AddModule(oh);
	BotSet(obot, "State", GamerFarm.Core.BotState.Online);
	BotSet(obot, "OnlineSince", DateTime.UtcNow.AddHours(-2));
	Set(oh, "_dayStamp", DateTime.Now.DayOfYear);   // up from midnight until a day and more away
	Set(oh, "_wakeMinuteOfDay", 0);
	Set(oh, "_bedHour", 23);
	Set(oh, "_bedMinute", 59);
	Set(oh, "_bedIsTomorrow", true);
	Set(oh, "_targetMinutes", 300);
	Set(oh, "_lastStepAt", DateTime.UtcNow);
	Set(oh, "_phase", GamerFarm.Modules.HumanMode.Phase.ShortBreak);
	Set(oh, "_phaseEnds", DateTime.UtcNow.AddMinutes(10));
	Set(oh, "_breakPersonaSet", true);
	obot.SetPersonaOverride(3);   // Away, sent while the account was its own
	int sentBefore = (int) BotField(obot, "_lastLoggedPersona")!;
	BotSet(obot, "PlayingBlocked", true);
	GamerFarm.Log.Suppressed = true;

	for (int i = 0; i < 3; i++) {
		oh.GetType().GetMethod("StepAsync", Inst)!.Invoke(oh, null);
		Set(oh, "_lastStepAt", DateTime.UtcNow);
	}

	oh.WakeNow();   // and 'wake' from the console while you're on it
	oh.GetType().GetMethod("StepAsync", Inst)!.Invoke(oh, null);
	Set(oh, "_lastStepAt", DateTime.UtcNow);
	GamerFarm.Log.Suppressed = false;
	bool stoodDown = oh.Current == GamerFarm.Modules.HumanMode.Phase.StoodDown;
	bool untouched = (BotField(obot, "_personaOverride") is int held) && (held == 3) && ((int) BotField(obot, "_lastLoggedPersona")! == sentBefore);
	Check("you on the account: standing down sends no status change - the break's Away is left as it was, 'wake' included", stoodDown && untouched,
		$"{oh.Current}, override {BotField(obot, "_personaOverride") ?? "none"}");

	// You stop, and the wait after it runs out: the look it should have now goes on - online, in the day.
	BotSet(obot, "PlayingBlocked", false);
	bt.GetField("_resumeAt", Inst)!.SetValue(obot, DateTime.UtcNow.AddSeconds(-1));
	GamerFarm.Log.Suppressed = true;
	oh.GetType().GetMethod("StepAsync", Inst)!.Invoke(oh, null);
	GamerFarm.Log.Suppressed = false;
	Check("you off the account again: the held status goes on then - back online in the day, nothing left held",
		(BotField(obot, "_personaOverride") == null) && ((int) BotField(obot, "_lastLoggedPersona")! == obot.Cfg.OnlineStatus) && !(bool) HF("_personaHeld").GetValue(oh)!,
		$"override {BotField(obot, "_personaOverride") ?? "none"}");
	BotSet(obot, "State", GamerFarm.Core.BotState.Stopped);
	GamerFarm.Modules.HumanDay.Forget(oname);
	await obot.DisposeAsync();

	// The day's mix in the log: what the side games can expect, the same as 'human week' shows - not the allowance.
	Check("side games' expected time: their share of the day, the same sum 'human week' uses", (int) ht.GetMethod("SideExpected", Stat)!.Invoke(null, [300, 70])! == 90);
	string mixRoot = Path.Combine(Path.GetTempPath(), "nf-mixlog-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(mixRoot);
	string mname = "harness-mix-" + Guid.NewGuid().ToString("N")[..6];
	var mbot = new GamerFarm.Core.Bot(mname, new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:70, 440:30", PureMainDayChancePct = 0, DayOffChancePct = 0 });
	var mh = new GamerFarm.Modules.HumanMode(mbot);
	mbot.AddModule(mh);
	GamerFarm.Log.Suppressed = true;
	GamerFarm.Log.Configure(fileLogging: true, debug: true, mixRoot, retentionDays: 14);
	mh.RerollToday();
	GamerFarm.Log.Configure(fileLogging: false, debug: false, mixRoot);
	GamerFarm.Log.Suppressed = false;
	string mixFile = Path.Combine(mixRoot, "logs", $"gamerFarm-{DateTime.Now:yyyy-MM-dd}.log");
	string mixLine = File.Exists(mixFile) ? File.ReadAllLines(mixFile).LastOrDefault(l => l.Contains("today's mix")) ?? "" : "";
	int target = (int) HF("_targetMinutes").GetValue(mh)!, mixShare = (int) HF("_mainSharePct").GetValue(mh)!, allowance = (int) HF("_otherBudget").GetValue(mh)!;
	string expected = GamerFarm.Fmt.Hm((int) ht.GetMethod("SideExpected", Stat)!.Invoke(null, [target, mixShare])!);
	Check("the day's log line: 'around X on the others' is what they can expect, not the allowance",
		mixLine.EndsWith($"around {expected} on the others", StringComparison.Ordinal) && !mixLine.Contains("up to", StringComparison.Ordinal) && (allowance > target * (100 - mixShare) / 100), mixLine);
	GamerFarm.Modules.HumanDay.Forget(mname);
	await mbot.DisposeAsync();

	try {
		Directory.Delete(mixRoot, true);
	} catch (IOException) {
		// a temp folder - the OS clears it
	}
}

// ── chat: Steam's own messages (a trade offer, a game invite) aren't somebody talking ─────────────────────────────
internal static void Block069() {
	var offer = GamerFarm.Modules.Social.SteamEmbed("[tradeoffer sender=4000000002 id=1000000001][/tradeoffer]");
	Check("chat: a trade offer's message is Steam's own, not chat", offer?.Kind == "tradeoffer", $"{offer}");
	var lobby = GamerFarm.Modules.Social.SteamEmbed("[lobbyinvite appid=\"730\" lobbyid=\"109775243346442957\"][/lobbyinvite]");
	Check("chat: a lobby invite is Steam's own, with its game", (lobby?.Kind == "lobbyinvite") && (lobby.AppId == "730"), $"{lobby}");
	Check("chat: a person's message isn't, even with a tag in it", (GamerFarm.Modules.Social.SteamEmbed("hey check this [tradeoffer] lol") == null)
		&& (GamerFarm.Modules.Social.SteamEmbed("gg") == null) && (GamerFarm.Modules.Social.SteamEmbed("/status") == null));
}

// ── from the real logs: the auto-reply, the keepalive, the log file, names ─────────────────────────────────────────
internal static void Block070() {
	const BindingFlags Stat = BindingFlags.NonPublic | BindingFlags.Static;
	const ulong owner = 76561190000000011, farm1 = 76561190000000012, stranger = 76561190000000013;
	HashSet<ulong> masters = [owner];
	Check("chat: the auto-reply never goes to you (on the command list) or to one of your own accounts",
		!GamerFarm.Modules.Social.AutoReplyGoesTo(owner, false, masters) && !GamerFarm.Modules.Social.AutoReplyGoesTo(farm1, true, masters)
		&& GamerFarm.Modules.Social.AutoReplyGoesTo(stranger, false, masters) && !GamerFarm.Modules.Social.AutoReplyGoesTo(0, false, masters));

	MethodInfo quiet = typeof(GamerFarm.Core.Bot).GetMethod("WentQuiet", Stat)!;
	DateTime qnow = DateTime.UtcNow;
	bool Quiet(double inboundSecs, double assertSecs, bool aside) => (bool) quiet.Invoke(null, [qnow, qnow.AddSeconds(-inboundSecs), qnow.AddSeconds(-assertSecs), aside])!;
	Check("keepalive: a session you're playing on isn't taken for dead and signed back in mid-game",
		!Quiet(600, 3 * 3600, true) && Quiet(600, 3 * 3600, false) && !Quiet(5, 3 * 3600, false) && !Quiet(600, 30, false));

	string oneRoot = Path.Combine(Path.GetTempPath(), "nf-oneline-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(oneRoot);
	GamerFarm.Log.Suppressed = true;
	GamerFarm.Log.Configure(fileLogging: true, debug: true, oneRoot, retentionDays: 14);
	GamerFarm.Log.Debug("GET /inventory/ -> 502  <!DOCTYPE html>\n<html lang=\"en\">\r\n<head>oneline-marker", "harness");
	GamerFarm.Log.Configure(fileLogging: false, debug: false, oneRoot);
	GamerFarm.Log.Suppressed = false;
	string oneFile = Path.Combine(oneRoot, "logs", $"gamerFarm-{DateTime.Now:yyyy-MM-dd}.log");
	string[] oneLines = File.Exists(oneFile) ? File.ReadAllLines(oneFile) : [];
	Check("log file: one event is one line, even with an HTML page in it",
		oneLines.Count(l => l.Contains("|harness|", StringComparison.Ordinal)) == 1 && oneLines.Any(l => l.Contains("|harness|", StringComparison.Ordinal) && l.EndsWith("oneline-marker", StringComparison.Ordinal))
		&& !oneLines.Any(l => l.StartsWith("<", StringComparison.Ordinal)), string.Join(" / ", oneLines));

	try {
		Directory.Delete(oneRoot, true);
	} catch (IOException) {
		// a temp folder - the OS clears it
	}

	MethodInfo failure = typeof(GamerFarm.Core.WebSession).GetMethod("FailureText", Stat)!;
	string errPage = (string) failure.Invoke(null, ["<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n    <title id=\"title\">Error</title>\n<style>* { padding: 0; }</style>"])!;
	string reason = (string) failure.Invoke(null, ["{\"strError\":\"There was an error sending your trade offer.\"}"])!;
	Check("web: a failed request's error page is named by its title, Steam's own reason kept as it is",
		(errPage == "(an HTML page: \"Error\")") && (reason == "{\"strError\":\"There was an error sending your trade offer.\"}"), $"{errPage} | {reason}");

	MethodInfo unprefixed = typeof(GamerFarm.Core.Looting).GetMethod("Unprefixed", Stat)!;
	Check("sending items: the log line filed under old doesn't say 'old: ' again",
		((string) unprefixed.Invoke(null, ["old", "old: sent 26 item(s) to new"])! == "sent 26 item(s) to new")
		&& ((string) unprefixed.Invoke(null, ["old", "kylro: sent 1 item(s) to new"])! == "kylro: sent 1 item(s) to new"));

	SteamKit2.KeyValue pass = new("0");
	pass.Children.Add(new SteamKit2.KeyValue("gid", "222521133245705365"));
	pass.Children.Add(new SteamKit2.KeyValue("packageid", "821602"));
	pass.Children.Add(new SteamKit2.KeyValue("AccessToken", "6842360938661594872"));
	string passLine = (string) typeof(GamerFarm.Core.Bot).GetMethod("PassForLog", Stat)!.Invoke(null, [pass])!;
	Check("gifts: a waiting pass goes in the log without its access token",
		passLine.Contains("packageid=821602", StringComparison.Ordinal) && passLine.Contains("AccessToken=…", StringComparison.Ordinal) && !passLine.Contains("6842360938661594872", StringComparison.Ordinal), passLine);

	MethodInfo storeName = typeof(GamerFarm.Modules.FreeGames).GetMethod("StoreName", Stat)!;
	Check("free games: the store's name comes without the space it sometimes ends in",
		((string) storeName.Invoke(null, ["{\"name\":\"Train Sim World® 7 \"}", "sub 1768268"])! == "Train Sim World® 7")
		&& ((string) storeName.Invoke(null, ["{\"name\":\"  \"}", "sub 1768268"])! == "sub 1768268"));
}

// ── you on the account: what shows on it waits, what nobody sees carries on ─────────────────────────────────────
internal static async Task Block071Async() {
	var cfg = new GamerFarm.Config.BotConfig { LegitMode = true, QuietDelayMinMinutes = 0, QuietDelayMaxMinutes = 0 };
	var bot = new GamerFarm.Core.Bot("harness-youonit", cfg);
	void SetProp(string name, object? value) => typeof(GamerFarm.Core.Bot).GetProperty(name)!.SetValue(bot, value);
	SetProp("State", GamerFarm.Core.BotState.Online);
	SetProp("OnlineSince", DateTime.UtcNow.AddHours(-2));
	SetProp("PlayingBlocked", true);
	var quiet = GamerFarm.Modules.HumanGate.Quiet(bot);
	_ = quiet.Open;
	Check("you on the account: a send to your own account still goes (nobody sees it)", quiet.Open);
	var shows = new GamerFarm.Modules.HumanGate(bot);
	Check("you on the account: a comment or a group join waits", !shows.Open);
	await bot.DisposeAsync();
}

// ── updating by itself: never in a reconnect gap, never just after you played, and it says whyNow it was clear ──────
internal static async Task Block072Async() {
	var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig());
	var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>?) typeof(GamerFarm.Core.BotManager).GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(mgr);
	MethodInfo quiet = typeof(GamerFarm.Core.UpdateCheck).GetMethod("Quiet", BindingFlags.NonPublic | BindingFlags.Static)!;
	(bool, string) Quiet() { var r = quiet.Invoke(null, [mgr, null])!; return ((bool) r.GetType().GetField("Item1")!.GetValue(r)!, (string) r.GetType().GetField("Item2")!.GetValue(r)!); }
	var robot = new GamerFarm.Core.Bot("harness-quiet-robot", new GamerFarm.Config.BotConfig());
	void Set(GamerFarm.Core.Bot b, string prop, object? v) => typeof(GamerFarm.Core.Bot).GetProperty(prop)!.SetValue(b, v);
	typeof(GamerFarm.Core.Bot).GetField("_running", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(robot, true);
	Set(robot, "State", GamerFarm.Core.BotState.Online);
	bots?.TryAdd(robot.Name, robot);
	if (bots != null) {
		(bool clearNow, string whyNow) = Quiet();
		Check("update quiet: a robot idling is clear, and it says so", clearNow && whyNow.Contains("harness-quiet-robot idling") && whyNow.Contains("nobody playing"), whyNow);
		Set(robot, "State", GamerFarm.Core.BotState.Reconnecting);
		(clearNow, whyNow) = Quiet();
		Check("update quiet: an account signing back in holds it (it went in during a 20s reconnect)", !clearNow && whyNow.Contains("signing in"), whyNow);
		Set(robot, "State", GamerFarm.Core.BotState.Online);
		Set(robot, "YouPlayedAt", DateTime.UtcNow.AddMinutes(-5));
		(clearNow, whyNow) = Quiet();
		Check("update quiet: an account you were on five minutes ago holds it", !clearNow && whyNow.Contains("a few minutes ago"), whyNow);
		Set(robot, "YouPlayedAt", DateTime.UtcNow.AddMinutes(-30));
		Set(robot, "State", GamerFarm.Core.BotState.Failed);
		(clearNow, whyNow) = Quiet();
		Check("update quiet: an account that gave up signing in doesn't hold it forever", clearNow, whyNow);
		bots.TryRemove(robot.Name, out _);
	} else {
		Check("update quiet: could reach the account list", false, "no _bots field");
	}
	await robot.DisposeAsync();
}

// ── idle rotation: a list longer than Steam plays at once, a batch at a time ───────────────────────────────────
internal static async Task Block073Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-rotation-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		Check("rotation: 32 at once, 31 beside a custom name", (GamerFarm.Modules.IdleRotation.Slots(false) == 32) && (GamerFarm.Modules.IdleRotation.Slots(true) == 31));

		// Order: an hour target still to reach, then the listed games as listed, then least played, appID breaking ties.
		Dictionary<uint, int> mins = new() { [10] = 500, [20] = 0, [30] = 90, [40] = 90, [50] = 9000, [60] = 5 };
		List<uint> order = GamerFarm.Modules.IdleRotation.Order([10, 20, 30, 40, 50, 60, 60, 0], [50, 10], a => mins.GetValueOrDefault(a), a => a == 60);
		Check("rotation order: target first, then the listed games as listed, then least played (ties by appID)",
			order.SequenceEqual<uint>([60, 50, 10, 20, 30, 40]), string.Join(",", order));

		// 100 games, 31 at a time, a batch every 24h.
		List<uint> hundred = [.. Enumerable.Range(1, 100).Select(static i => (uint) i)];
		TimeSpan day = TimeSpan.FromHours(24);
		DateTime r0 = new(2026, 9, 30, 12, 0, 0, DateTimeKind.Utc);
		string path = GamerFarm.Modules.IdleRotation.PathFor("rot-a");
		var rot = new GamerFarm.Modules.IdleRotation(path, "rot-a");
		List<uint> b1 = rot.Current(hundred, 31, day, r0);
		Check("rotation: the first batch is the first 31 in order", b1.SequenceEqual(hundred.Take(31)) && (rot.MovesAt == r0 + day), string.Join(",", b1.Take(5)));
		Check("rotation: before its time is up the batch stays", rot.Current(hundred, 31, day, r0.AddHours(23)).SequenceEqual(b1) && (rot.MovesAt == r0 + day));
		List<uint> b2 = rot.Current(hundred, 31, day, r0 + day);
		Check("rotation: once it's up, the next 31", b2.SequenceEqual(hundred.Skip(31).Take(31)) && (rot.MovesAt == r0 + day + day) && (rot.Batch(31) == 2) && (rot.Batches(31) == 4));
		Check("rotation: the preview is the batch after", rot.Next(hundred, 31).SequenceEqual(hundred.Skip(62).Take(31)));

		// Persistence: a restart carries on with the same batch and the same clock.
		var again = new GamerFarm.Modules.IdleRotation(path, "rot-a");
		Check("rotation: after a restart it's the same batch, moving on at the same time",
			again.Current(hundred, 31, day, r0 + day + TimeSpan.FromHours(1)).SequenceEqual(b2) && (again.MovesAt == r0 + day + day), again.MovesAt.ToString("o"));
		Check("rotation: the state file is written whole (no .tmp left behind)", File.Exists(path)
			&& Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp").Length == 0);

		// Three days switched off: one batch on, not three - the missed batches aren't skipped.
		List<uint> b3 = again.Current(hundred, 31, day, r0 + TimeSpan.FromDays(5));
		Check("rotation: days late moves on ONE batch, not several", b3.SequenceEqual(hundred.Skip(62).Take(31)) && (again.MovesAt == r0 + TimeSpan.FromDays(6)));

		// The end of the lap: the last 7 topped up from the start, then a fresh lap.
		List<uint> b4 = again.Current(hundred, 31, day, r0 + TimeSpan.FromDays(6));
		Check("rotation: the last batch is the last 7 topped up with the first 24", (b4.Count == 31)
			&& b4.SequenceEqual(hundred.Skip(93).Concat(hundred.Take(24))) && (b4.Distinct().Count() == 31), string.Join(",", b4.Take(9)));
		HashSet<uint> lap = [.. b1, .. b2, .. b3, .. b4];
		Check("rotation: one lap gives every one of the 100 games a turn", lap.SetEquals(hundred), $"{lap.Count}");
		List<uint> reordered = [.. hundred.AsEnumerable().Reverse()];   // playtime moved on - a fresh lap takes the new order
		Check("rotation: the next batch preview at the end of a lap is the fresh lap's start", again.Next(reordered, 31).SequenceEqual(reordered.Take(31)));
		List<uint> b5 = again.Current(reordered, 31, day, r0 + TimeSpan.FromDays(7));
		Check("rotation: after the last batch a new lap starts, in the new order", b5.SequenceEqual(reordered.Take(31)) && (again.Batch(31) == 1));

		// List changes mid-lap.
		string pathB = GamerFarm.Modules.IdleRotation.PathFor("rot-b");
		var rb = new GamerFarm.Modules.IdleRotation(pathB, "rot-b");
		List<uint> forty = [.. Enumerable.Range(1, 40).Select(static i => (uint) i)];
		rb.Current(forty, 10, day, r0);
		rb.Current(forty, 10, day, r0 + day);   // batch 2: 11-20
		List<uint> shrunk = [.. forty.Where(static a => a is not (3 or 15))];
		List<uint> afterRemove = rb.Current(shrunk, 10, day, r0 + day + TimeSpan.FromHours(1));
		Check("rotation: a game taken off drops out, and the batch doesn't jump", !afterRemove.Contains(15u) && !afterRemove.Contains(3u)
			&& afterRemove.SequenceEqual<uint>([11, 12, 13, 14, 16, 17, 18, 19, 20, 21]), string.Join(",", afterRemove));
		Check("rotation: still batch 2 after a game before it went (counted rounding up)", rb.Batch(10) == 2, $"{rb.Batch(10)}");
		List<uint> grown = [999, .. shrunk];   // new, never played: a fresh lap would put it first
		rb.Current(grown, 10, day, r0 + day + TimeSpan.FromHours(2));
		List<uint> seen = [];
		for (int i = 2; i < 6; i++) {
			seen.AddRange(rb.Current(grown, 10, day, r0 + TimeSpan.FromDays(i)));
		}

		Check("rotation: a game added mid-lap joins the end of this lap, not the next one", seen.Contains(999u), string.Join(",", seen.TakeLast(10)));
		Check("rotation: nothing plays twice in one batch", seen.Chunk(10).All(static c => c.Distinct().Count() == c.Length));

		// Shortening the period brings the next move in; 'next' moves on now.
		string pathC = GamerFarm.Modules.IdleRotation.PathFor("rot-c");
		var rc = new GamerFarm.Modules.IdleRotation(pathC, "rot-c");
		rc.Current(forty, 10, TimeSpan.FromHours(48), r0);
		rc.Current(forty, 10, TimeSpan.FromHours(6), r0.AddHours(1));
		Check("rotation: 'Rotate every' shortened pulls the next move in", rc.MovesAt == r0.AddHours(7), rc.MovesAt.ToString("o"));
		rc.MoveOn();
		Check("rotation: 'next' moves on straight away", rc.MoveRequested && rc.Current(forty, 10, TimeSpan.FromHours(6), r0.AddHours(2)).SequenceEqual(forty.Skip(10).Take(10))
			&& !rc.MoveRequested && (rc.MovesAt == r0.AddHours(8)));

		// A bad state file: starts fresh instead of throwing, and writes a good one.
		string pathD = GamerFarm.Modules.IdleRotation.PathFor("rot-d");
		File.WriteAllText(pathD, "{ \"Lap\": [1, 2, oops");
		var rd = new GamerFarm.Modules.IdleRotation(pathD, "rot-d");
		Check("rotation: a broken state file starts it fresh", rd.Current(forty, 10, day, r0).SequenceEqual(forty.Take(10)) && File.ReadAllText(pathD).Contains("\"Pos\":0", StringComparison.Ordinal));
		File.WriteAllText(pathD, "{\"Lap\":[5,5,0,6,7],\"Pos\":-4,\"MovesAt\":\"2099-01-01T00:00:00Z\"}");
		var rd2 = new GamerFarm.Modules.IdleRotation(pathD, "rot-d");
		List<uint> odd = rd2.Current(forty, 10, day, r0);
		Check("rotation: a nonsense file (repeats, a 0, a negative spot, a date decades out) is made sense of", (odd.Count == 10) && (odd.Distinct().Count() == 10)
			&& !odd.Contains(0u) && (rd2.MovesAt == r0 + day), string.Join(",", odd));

		// ── the idler: what it actually plays ──
		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { GlobalBlacklistedGames = [777] };
		List<uint> OldWay(GamerFarm.Core.Bot b) => [.. b.Cfg.IdleGames.Where(a => !b.Cfg.BlacklistedGames.Contains(a) && !GamerFarm.Config.Live.Global.GlobalBlacklistedGames.Contains(a) && !b.Refunds.Holds(a))];

		// old/kylro's shape: a custom name and 8 real games. Both settings off: exactly the old list, no state file.
		var robotCfg = new GamerFarm.Config.BotConfig { CustomGameName = "nocat.lol", CustomGameNameEnabled = true, IdleGames = [730, 440, 570, 550, 252490, 578080, 4000, 271590], BlacklistedGames = [4000] };
		var robot = new GamerFarm.Core.Bot("rot-robot", robotCfg);
		var robotIdler = new GamerFarm.Modules.Idler(robot);
		robot.AddModule(robotIdler);
		Check("idler, both off: exactly the old list (blacklist still honoured)", robotIdler.Plan(r0).SequenceEqual(OldWay(robot)) && !robotIdler.Plan(r0).Contains(4000u)
			&& (robotIdler.Rotating == null) && !File.Exists(GamerFarm.Modules.IdleRotation.PathFor("rot-robot")));
		robotCfg.IdleGames = [.. forty, 777];   // hand-edited past 32 (or left long when rotation was switched off)
		// Cut to what Steam plays at once - 31 beside the custom name. Handed on whole, the account counted 40 as playing
		// while Steam played 32, and banked 40 game-minutes a minute.
		Check("idler, both off: a 40-game list is cut to the first 31 beside a custom name", robotIdler.Plan(r0).SequenceEqual(OldWay(robot).Take(31)) && (robotIdler.Plan(r0).Count == 31)
			&& (robotIdler.Rotating == null) && !File.Exists(GamerFarm.Modules.IdleRotation.PathFor("rot-robot")), $"{robotIdler.Plan(r0).Count}");
		robotCfg.CustomGameNameEnabled = false;
		Check("idler, both off: ...and to 32 with no custom name", robotIdler.Plan(r0).SequenceEqual(OldWay(robot).Take(32)), $"{robotIdler.Plan(r0).Count}");
		robotCfg.CustomGameNameEnabled = true;

		// Rotation on, the same 40: a batch of 31 beside the custom name, 32 without.
		robotCfg.BlacklistedGames = [];
		robotCfg.RotateIdleGames = true;
		List<uint> withName = robotIdler.Plan(r0);
		Check("idler, rotating: 31 beside a custom name", (withName.Count == 31) && (robotIdler.Rotating is { Total: 40, Batches: 2 }) && !withName.Contains(777u), $"{withName.Count}");
		Check("idler, rotating: the card shows 'idling 31 of 40 games - next batch at ...'", StatusWith(robot, robotIdler).Contains("31 of 40", StringComparison.Ordinal), StatusWith(robot, robotIdler));
		robotCfg.CustomGameNameEnabled = false;
		Check("idler, rotating: 32 with no custom name", robotIdler.Plan(r0).Count == 32);
		robotCfg.CustomGameNameEnabled = true;
		robotCfg.IdleGames = [730, 440, 570];
		Check("idler, rotating: a list that fits plays whole, no rotation", robotIdler.Plan(r0).SequenceEqual<uint>([730, 440, 570]) && (robotIdler.Rotating == null));

		// Turning a setting on puts the new games on at the next 20-second look - even after 'rotation <account>'
		// has worked out a plan (on his kylro that plan counted as done and the old 8 stayed for up to 7 minutes).
		var asserted = typeof(GamerFarm.Modules.Idler).GetField("_assertedFor", BindingFlags.NonPublic | BindingFlags.Instance)!;
		robotCfg.RotateIdleGames = false;
		asserted.SetValue(robotIdler, (false, false, false));
		Check("idler: nothing changed since the last re-assert -> nothing to do early", !robotIdler.OutOfDate);
		robotCfg.RotateIdleGames = true;
		Check("idler: rotation switched on -> the new games go on early", robotIdler.OutOfDate);
		robotIdler.Plan(r0);
		Check("idler: ...and still after 'rotation <account>' worked out a plan", robotIdler.OutOfDate);
		asserted.SetValue(robotIdler, null);
		Check("idler: before its first re-assert it doesn't jump the logon wait", !robotIdler.OutOfDate);

		// Persistence through the idler: a new idler on the same account picks up the same batch.
		robotCfg.IdleGames = forty;
		var r1 = new GamerFarm.Modules.Idler(robot);
		r1.Plan(r0);
		List<uint> secondBatch = r1.Plan(r0 + day);
		var r2 = new GamerFarm.Modules.Idler(robot);
		Check("idler: after a restart the same batch carries on", r2.Plan(r0 + day + TimeSpan.FromMinutes(5)).SequenceEqual(secondBatch) && (r2.Rotating!.Batch == 2));

		// The whole library: owned games, the listed ones first, never blacklisted, refundable or (by default) shared.
		var libCfg = new GamerFarm.Config.BotConfig { IdleWholeLibrary = true, IdleGames = [9001, 9002], BlacklistedGames = [5], SkipRefundableGames = true, CustomGameNameEnabled = false };
		var libBot = new GamerFarm.Core.Bot("rot-lib", libCfg);
		var libIdler = new GamerFarm.Modules.Idler(libBot);
		libBot.AddModule(libIdler);
		Check("whole library: until the library is read, just the idle list", libIdler.Plan(r0).SequenceEqual<uint>([9001, 9002]));
		typeof(GamerFarm.Modules.Idler).GetField("_assertedFor", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(libIdler, (true, false, false));
		GamerFarm.Core.Library library = libBot.Library;
		Type lt = typeof(GamerFarm.Core.Library);
		List<GamerFarm.Core.Library.Entry> owned = [.. Enumerable.Range(1, 60).Select(static i => new GamerFarm.Core.Library.Entry((uint) i, $"g{i}", 1000 - i, DateTime.MinValue, 0))];
		owned.Add(new GamerFarm.Core.Library.Entry(777, "globally blacklisted", 0, DateTime.MinValue, 0));
		owned.Add(new GamerFarm.Core.Library.Entry(8001, "family game", 0, DateTime.MinValue, 76561198000000001));
		lt.GetField("_games", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(library, owned);
		lt.GetField("_byApp", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(library, owned.ToDictionary(static g => g.AppId));
		lt.GetProperty("Ready")!.SetValue(library, true);
		typeof(GamerFarm.Core.RefundGuard).GetField("_held", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(libBot.Refunds, new HashSet<uint> { 7 });
		Check("whole library: the library arriving puts the whole list on early", libIdler.OutOfDate);
		List<uint> cut = libIdler.Plan(r0);
		Check("whole library, no rotation: the listed games first, then the least played, cut to 32",
			(cut.Count == 32) && cut.Take(2).SequenceEqual<uint>([9001, 9002]) && (cut[2] == 60) && (cut[3] == 59) && (libIdler.Rotating == null), string.Join(",", cut.Take(5)));
		libCfg.RotateIdleGames = true;
		libCfg.HourTargets = "30:100";   // 970 minutes played - a target still to reach goes first
		libIdler.Plan(r0);
		GamerFarm.Modules.Idler.RotationView view = libIdler.Rotating!;
		HashSet<uint> all = [.. view.Now, .. view.Next];
		Check("whole library: every owned game on the list, minus blacklisted, global blacklist, refundable and shared",
			(view.Total == 60) && !all.Contains(5u) && !all.Contains(777u) && !all.Contains(7u) && !all.Contains(8001u) && all.Contains(9001u), $"{view.Total}");
		Check("whole library: an hour target still to reach goes first", view.Now[0] == 30, string.Join(",", view.Now.Take(4)));
		libCfg.IncludeFamilyLibrary = true;
		libIdler.Plan(r0);
		Check("whole library: family-shared games only with 'Include family-shared games'", libIdler.Rotating!.Total == 61);

		// ── who else has the account: card farming and human mode come first ──
		void SetProp(GamerFarm.Core.Bot b, string name, object? value) => typeof(GamerFarm.Core.Bot).GetProperty(name)!.SetValue(b, value);
		var farmCfg = new GamerFarm.Config.BotConfig { RotateIdleGames = true, IdleGames = forty, CustomGameName = "nocat.lol", CustomGameNameEnabled = true };
		var farmBot = new GamerFarm.Core.Bot("rot-farm", farmCfg);
		var farmIdler = new GamerFarm.Modules.Idler(farmBot);
		farmBot.AddModule(farmIdler);
		SetProp(farmBot, "State", GamerFarm.Core.BotState.Online);
		SetProp(farmBot, "IsFarming", true);
		farmIdler.Assert();
		Check("card farming first: the idler stands off and the rotation doesn't start", (farmIdler.Rotating == null) && (farmBot.PlayingApps.Count == 0)
			&& !File.Exists(GamerFarm.Modules.IdleRotation.PathFor("rot-farm")));
		Check("card farming first: its card says standing by", farmIdler.Status == GamerFarm.Core.Loc.T("standing by (farming cards)"), farmIdler.Status);

		var humanCfg = new GamerFarm.Config.BotConfig { LegitMode = true, RotateIdleGames = true, IdleWholeLibrary = true, IdleGames = forty, GameWeights = "730:70, 440:30" };
		var humanBot = new GamerFarm.Core.Bot("rot-human", humanCfg);
		var humanIdler = new GamerFarm.Modules.Idler(humanBot);
		humanBot.AddModule(humanIdler);
		SetProp(humanBot, "State", GamerFarm.Core.BotState.Online);
		humanIdler.Assert();
		Check("human mode: never rotates, never idles a list", (humanIdler.Rotating == null) && (humanBot.PlayingApps.Count == 0)
			&& !File.Exists(GamerFarm.Modules.IdleRotation.PathFor("rot-human")));
		Check("human mode: both settings are hidden there (rage-only)", new[] { "IdleWholeLibrary", "RotateIdleGames", "RotateEveryHours" }
			.All(static n => GamerFarm.Config.Settings.FindBot(n) is { Mode: "rage" }));

		// ── settings: off by default, and a list past 32 only with the rotation on ──
		var fresh = new GamerFarm.Config.BotConfig();
		Check("settings: both off by default, 24h", !fresh.IdleWholeLibrary && !fresh.RotateIdleGames && (fresh.RotateEveryHours == 24)
			&& GamerFarm.Config.Settings.FindBot("RotateEveryHours") is { Advanced: true, Min: 1.0 });
		string fortyText = string.Join(",", Enumerable.Range(1, 40));
		string? refused = GamerFarm.Config.Settings.Apply(fresh, GamerFarm.Config.Settings.FindBot("IdleGames")!, fortyText);
		fresh.RotateIdleGames = true;
		string? taken = GamerFarm.Config.Settings.Apply(fresh, GamerFarm.Config.Settings.FindBot("IdleGames")!, fortyText);
		Check("settings: 40 games to idle refused with the rotation off (saying how), taken with it on",
			(refused != null) && refused.Contains("Rotate the idle list", StringComparison.Ordinal) && (taken == null) && (fresh.IdleGames.Count == 40), refused ?? "");
		Check("settings: the overnight list stays capped at 32", GamerFarm.Config.Settings.Apply(fresh, GamerFarm.Config.Settings.FindBot("OfflineIdleGames")!, fortyText) != null);

		// ── the command ──
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		var cmdCfg = new GamerFarm.Config.BotConfig { RotateIdleGames = true, IdleGames = forty, CustomGameName = "nocat.lol", CustomGameNameEnabled = true, RotateEveryHours = 12 };
		var cmdBot = new GamerFarm.Core.Bot("rotcmd", cmdCfg);
		var cmdIdler = new GamerFarm.Modules.Idler(cmdBot);
		cmdBot.AddModule(cmdIdler);
		bots["rotcmd"] = cmdBot;
		var offBot = new GamerFarm.Core.Bot("rotoff", new GamerFarm.Config.BotConfig { IdleGames = [730] });
		offBot.AddModule(new GamerFarm.Modules.Idler(offBot));
		bots["rotoff"] = offBot;
		bots["rot-human"] = humanBot;

		string shown = await Commands.RunAsync(mgr, "rotation rotcmd");
		Check("command: rotation shows on, list size, batch size, which batch, when, and the next batch",
			shown.Contains("every 12h", StringComparison.Ordinal) && shown.Contains("40 games", StringComparison.Ordinal) && shown.Contains("31 at once", StringComparison.Ordinal)
			&& shown.Contains("batch 1 of 2", StringComparison.Ordinal) && shown.Contains("next batch at", StringComparison.Ordinal) && shown.Contains("next:", StringComparison.Ordinal), shown);
		string moved = await Commands.RunAsync(mgr, "rotation rotcmd next");
		Check("command: 'next' on an account that isn't idling says it moves on once it is", moved.Contains("as soon as it is", StringComparison.Ordinal) && cmdIdler.Rotation.MoveRequested, moved);
		Check("command: ...and it does, on the next idle", cmdIdler.Plan(DateTime.UtcNow).SequenceEqual(forty.Skip(31).Concat(forty.Take(22))) && (cmdIdler.Rotating!.Batch == 2));
		string off = await Commands.RunAsync(mgr, "rotation rotoff");
		Check("command: says when rotation is off, and how to turn it on", off.Contains("rotation is off", StringComparison.Ordinal) && off.Contains("RotateIdleGames true", StringComparison.Ordinal), off);
		string human = await Commands.RunAsync(mgr, "rotation rot-human");
		Check("command: a human-mode account has no rotation", human.Contains("human mode", StringComparison.Ordinal), human);
		Check("command: listed with help", Commands.All.Any(static c => (c.Name == "rotation") && c.Help.Length > 20));
		await farmBot.DisposeAsync();
		await humanBot.DisposeAsync();
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}

	static string StatusWith(GamerFarm.Core.Bot b, GamerFarm.Modules.Idler idler) {
		// Status reads what is playing; outside a real session nothing is, so put the custom name's line there.
		typeof(GamerFarm.Core.Bot).GetProperty("Playing")!.SetValue(b, "nocat.lol (+31)");

		return idler.Status;
	}
}

// ── a life, not just a day: learning from you, new games, quiet spells and late nights, joining a friend ──────────
internal static async Task Block074Async() {
	const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
	const BindingFlags Stat = BindingFlags.NonPublic | BindingFlags.Static;
	const BindingFlags AnyInst = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
	Type ht = typeof(GamerFarm.Modules.HumanMode);
	Type hh = typeof(GamerFarm.Modules.HumanMode).Assembly.GetType("GamerFarm.Modules.HumanHabits")!;
	Type watchT = typeof(GamerFarm.Modules.HumanMode).Assembly.GetType("GamerFarm.Modules.OwnerWatch")!;
	Type rhythmT = typeof(GamerFarm.Modules.HumanMode).Assembly.GetType("GamerFarm.Modules.DayRhythm")!;
	Type extrasT = typeof(GamerFarm.Modules.HumanMode).Assembly.GetType("GamerFarm.Modules.DayExtras")!;
	Type trialT = typeof(GamerFarm.Modules.HumanMode).Assembly.GetType("GamerFarm.Modules.Trial")!;
	FieldInfo HF(string f) => ht.GetField(f, Inst) ?? throw new MissingFieldException(f);
	T HGet<T>(object h, string f) => (T) HF(f).GetValue(h)!;
	void Set(object h, string f, object? v) => HF(f).SetValue(h, v);
	object? HCall(object h, string m, params object?[] args) => ht.GetMethod(m, Inst)!.Invoke(h, args);
	object? HH(string m, params object?[] args) => hh.GetMethod(m, Stat)!.Invoke(null, args);
	void BotProp(GamerFarm.Core.Bot b, string p, object? v) => typeof(GamerFarm.Core.Bot).GetProperty(p, AnyInst)!.SetValue(b, v);
	MethodInfo rollDay = ht.GetMethod("RollDay", Stat)!;
	MethodInfo rollWith = ht.GetMethod("RollDayWith", Stat)!;
	int RI(object d, string n) => (int) d.GetType().GetProperty(n)!.GetValue(d)!;
	bool RB(object d, string n) => (bool) d.GetType().GetProperty(n)!.GetValue(d)!;
	DateTime BedOf(object d, DateTime date) => date.AddDays(RB(d, "BedIsTomorrow") ? 1 : 0).AddHours(RI(d, "BedHour")).AddMinutes(RI(d, "BedMinute"));
	object Rhythm(bool quiet, int pct, bool late, int lateMin) => Activator.CreateInstance(rhythmT, quiet, pct, late, lateMin)!;
	object Extras(object rhythm, GamerFarm.Modules.HabitPicture? habits, double pull) => Activator.CreateInstance(extrasT, rhythm, habits, pull)!;
	GamerFarm.Modules.OwnerHabits.Sitting Sit(DateTime start, int minutes, uint app) => new() { Start = start, Minutes = minutes, App = app };

	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-life-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	GamerFarm.Config.GlobalConfig liveBefore = GamerFarm.Config.Live.Global;

	try {
		// ── the settings: four of them, in Human mode, all off, and an old config loads with them off ──
		string[] extrasNames = ["LearnFromOwner", "NewGamesFirst", "LongerRhythms", "JoinFriends"];
		var defs = extrasNames.Select(GamerFarm.Config.Settings.FindBot).ToList();
		Check("life settings: all four are per-account settings in the Human mode section, human-mode only",
			defs.All(static d => (d != null) && (d.Section == GamerFarm.Config.Settings.SecHuman) && (d.Mode == "legit")));
		var fresh = new GamerFarm.Config.BotConfig();
		Check("life settings: every one is off by default", (fresh.LearnFromOwner == 0) && !fresh.NewGamesFirst && !fresh.LongerRhythms && !fresh.JoinFriends);
		var old = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>("{\"LegitMode\":true,\"GameWeights\":\"730:70, 440:30\",\"WeekdayHours\":5}")!;
		Check("life settings: a config written before them loads unchanged, with all four off",
			old.LegitMode && (old.WeekdayHours == 5) && (old.LearnFromOwner == 0) && !old.NewGamesFirst && !old.LongerRhythms && !old.JoinFriends);
		var learnDef = GamerFarm.Config.Settings.FindBot("LearnFromOwner")!;
		var lc = new GamerFarm.Config.BotConfig();
		Check("life settings: 'Learn from how I play' takes off / a little / a lot, by name or number",
			(GamerFarm.Config.Settings.Apply(lc, learnDef, "a lot") == null) && (lc.LearnFromOwner == 2)
			&& (GamerFarm.Config.Settings.Apply(lc, learnDef, "1") == null) && (lc.LearnFromOwner == 1)
			&& (GamerFarm.Config.Settings.Apply(lc, learnDef, "3") != null) && (GamerFarm.Config.Settings.Apply(lc, learnDef, "off") == null) && (lc.LearnFromOwner == 0));

		// ── with all four off, the day is exactly what it was ──
		var plain = new GamerFarm.Config.BotConfig();
		int differ = 0, differEmpty = 0;
		DateTime lb1 = DateTime.MinValue, lb2 = DateTime.MinValue, lb3 = DateTime.MinValue;
		Random ra = new(42), rb = new(42), rc = new(42);

		for (DateTime date = new(2026, 1, 1); date < new DateTime(2028, 1, 1); date = date.AddDays(1)) {
			object a = rollDay.Invoke(null, [plain, date, 70, true, lb1, ra])!;
			object b = rollWith.Invoke(null, [plain, date, 70, true, lb2, rb, null])!;
			object c = rollWith.Invoke(null, [plain, date, 70, true, lb3, rc, Extras(Rhythm(false, 50, false, 0), null, 0.0)])!;
			differ += a.Equals(b) ? 0 : 1;
			differEmpty += a.Equals(c) ? 0 : 1;
			lb1 = BedOf(a, date);
			lb2 = BedOf(b, date);
			lb3 = BedOf(c, date);
		}

		Check("all off: two years of days roll number for number as before", differ == 0, $"{differ} days differ");
		Check("all off: an ordinary rhythm and no habits change nothing either", differEmpty == 0, $"{differEmpty} days differ");

		var offBot = new GamerFarm.Core.Bot("harness-life-off", new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:70, 440:20, 550:10" });
		var offMode = new GamerFarm.Modules.HumanMode(offBot);
		offBot.AddModule(offMode);
		Check("all off: the day's roll gets no extras at all", HCall(offMode, "Extras", DateTime.Today) == null);
		Set(offMode, "_rng", new Random(77));
		Set(offMode, "_trials", Activator.CreateInstance(typeof(List<>).MakeGenericType(trialT)));
		bool noneExtra = true;

		for (int i = 0; i < 2000; i++) {
			noneExtra &= (uint) HCall(offMode, "PickExtra")! == 0;
		}

		Check("all off: no friend or new-game sitting, and the dice aren't touched", noneExtra && (HGet<Random>(offMode, "_rng").Next() == new Random(77).Next()));
		Check("all off: 'human' shows nothing new", offMode.ExtrasReport().Count == 0);
		List<(uint Game, int Weight)> offRotation = offMode.Rotation;
		Check("all off: the games list is exactly as written", offRotation.SequenceEqual(GamerFarm.Modules.HumanMode.ParseWeights("730:70, 440:20, 550:10")));
		List<string> offWeek = GamerFarm.Modules.HumanMode.PreviewWeek(offBot.Cfg, offRotation, offBot.Name, null);
		Check("all off: 'human week' marks no quiet spells or late nights", offWeek.All(static l => !l.Contains("(a quiet spell)") && !l.Contains("(a late night)")));

		// ── learning from you: watching ──
		object watch = Activator.CreateInstance(watchT, nonPublic: true)!;
		List<GamerFarm.Modules.OwnerHabits.Sitting> Obs(DateTime at, bool on, uint app) =>
			((IEnumerable) watchT.GetMethod("Observe", Inst)!.Invoke(watch, [at, on, app])!).Cast<GamerFarm.Modules.OwnerHabits.Sitting>().ToList();
		// Looked at every five minutes here (the real tick is twenty seconds).
		List<GamerFarm.Modules.OwnerHabits.Sitting> On(DateTime from, int minutes, uint app) {
			List<GamerFarm.Modules.OwnerHabits.Sitting> done = [];

			for (int m = 0; m < minutes; m += 5) {
				done.AddRange(Obs(from.AddMinutes(m), true, app));
			}

			return done;
		}

		DateTime w0 = new(2026, 9, 1, 19, 0, 0);
		On(w0, 95, 730);
		var sat = Obs(w0.AddMinutes(95), false, 0);
		Check("learning: a sitting of yours is kept - when, how long, which game", (sat.Count == 1) && (sat[0].Start == w0) && (sat[0].Minutes == 95) && (sat[0].App == 730),
			sat.Count == 1 ? $"{sat[0].Start:HH:mm} {sat[0].Minutes}m {sat[0].App}" : $"{sat.Count}");
		On(w0.AddHours(3), 5, 730);
		var brief = Obs(w0.AddHours(3).AddMinutes(5), false, 0);
		Check("learning: a few minutes (Steam still describing our own last session after a restart) isn't counted", brief.Count == 0);
		On(w0.AddHours(4), 40, 730);
		var switched = On(w0.AddHours(4).AddMinutes(40), 60, 440);
		var second = Obs(w0.AddHours(5).AddMinutes(40), false, 0);
		Check("learning: changing game makes two sittings, each on its own game",
			(switched.Count == 1) && (switched[0].App == 730) && (switched[0].Minutes == 40) && (second.Count == 1) && (second[0].App == 440) && (second[0].Minutes == 60),
			string.Join(", ", switched.Concat(second).Select(static x => $"{x.App} {x.Minutes}m")));
		On(w0.AddHours(8), 10, 0);
		On(w0.AddHours(8).AddMinutes(10), 15, 570);
		var lostGap = Obs(w0.AddHours(10), true, 570);
		Check("learning: an unnamed game takes the name Steam gives it next; a long silence ends the sitting where it was last seen",
			(lostGap.Count == 1) && (lostGap[0].App == 570) && (lostGap[0].Minutes == 20), string.Join(", ", lostGap.Select(static x => $"{x.App} {x.Minutes}m")));

		// ── learning: a restart in the middle of your sitting ──
		// He played from 21:26, gamer.farm updated at 22:18, and all it kept was "Counter-Strike 2 for 37m" from 22:19.
		object RsWatcher(string bot) => Activator.CreateInstance(watchT, Inst, null, [bot], null)!;
		List<GamerFarm.Modules.OwnerHabits.Sitting> RsSee(object w, DateTime at, bool on, uint app) =>
			((IEnumerable) watchT.GetMethod("Observe", Inst)!.Invoke(w, [at, on, app])!).Cast<GamerFarm.Modules.OwnerHabits.Sitting>().ToList();
		List<GamerFarm.Modules.OwnerHabits.Sitting> RsPlaying(object w, DateTime from, DateTime until, uint app) {
			List<GamerFarm.Modules.OwnerHabits.Sitting> done = [];

			for (DateTime t = from; t < until; t = t.AddMinutes(5)) {
				done.AddRange(RsSee(w, t, true, app));
			}

			return done;
		}
		string RsSaid(List<GamerFarm.Modules.OwnerHabits.Sitting> s) => string.Join(", ", s.Select(static x => $"{x.App} {x.Start:HH:mm} {x.Minutes}m"));

		string rsName = "harness-ownerrestart-" + Guid.NewGuid().ToString("N")[..6];
		DateTime rs0 = new(2026, 10, 5, 21, 26, 0);
		object rsBefore = RsWatcher(rsName);
		var rsCutShort = RsPlaying(rsBefore, rs0, rs0.AddMinutes(52), 730);   // 21:26 to 22:18
		watchT.GetMethod("Flush", Inst)!.Invoke(rsBefore, []);          // the module stops for the update
		object rsAfter = RsWatcher(rsName);
		var rsNotYet = RsSee(rsAfter, rs0.AddMinutes(53), false, 0);          // signed in again; Steam hasn't said he's on yet
		var rsThrough = RsPlaying(rsAfter, rs0.AddMinutes(55), rs0.AddMinutes(91), 730);
		var rsWhole = RsSee(rsAfter, rs0.AddMinutes(91), false, 0);
		Check("learning: a restart in the middle of your sitting carries on with it - from when you really started, all of it",
			(rsCutShort.Count == 0) && (rsNotYet.Count == 0) && (rsThrough.Count == 0) && (rsWhole.Count == 1) && (rsWhole[0].Start == rs0) && (rsWhole[0].Minutes == 91) && (rsWhole[0].App == 730),
			RsSaid(rsWhole));

		// Stopped while gamer.farm was off: a few minutes' grace for Steam to say otherwise, then it ends where he was last seen.
		object rsGone = RsWatcher(rsName);
		RsPlaying(rsGone, rs0, rs0.AddMinutes(40), 730);
		watchT.GetMethod("Flush", Inst)!.Invoke(rsGone, []);
		object rsBack = RsWatcher(rsName);
		var rsGraceOff = RsSee(rsBack, rs0.AddMinutes(37), false, 0);
		var rsLastSeen = RsSee(rsBack, rs0.AddMinutes(41), false, 0);
		Check("learning: you stopped during the restart - it ends where you were last seen, once Steam has had a few minutes to say",
			(rsGraceOff.Count == 0) && (rsLastSeen.Count == 1) && (rsLastSeen[0].Start == rs0) && (rsLastSeen[0].Minutes == 35), $"{RsSaid(rsGraceOff)} | {RsSaid(rsLastSeen)}");

		// Off for longer than 30 minutes: the sitting read back ends where it was last seen, and one going on now is a new one.
		object rsLongBefore = RsWatcher(rsName);
		RsPlaying(rsLongBefore, rs0, rs0.AddMinutes(60), 730);
		watchT.GetMethod("Flush", Inst)!.Invoke(rsLongBefore, []);
		object rsLongAfter = RsWatcher(rsName);
		var rsLost = RsSee(rsLongAfter, rs0.AddMinutes(100), true, 730);
		var rsFresh = RsSee(rsLongAfter, rs0.AddMinutes(130), false, 0);
		Check("learning: off for over 30 minutes, the sitting from before the restart ends where it was last seen; the one now is new",
			(rsLost.Count == 1) && (rsLost[0].Start == rs0) && (rsLost[0].Minutes == 55) && (rsFresh.Count == 1) && (rsFresh[0].Start == rs0.AddMinutes(100)) && (rsFresh[0].Minutes == 30),
			$"{RsSaid(rsLost)} | {RsSaid(rsFresh)}");
		bool rsOpenLeft = File.Exists(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", $"ownersitting-{rsName}.json"));
		object rsForgot = RsWatcher(rsName);
		RsPlaying(rsForgot, rs0, rs0.AddMinutes(20), 730);
		watchT.GetMethod("Reset", Inst)!.Invoke(rsForgot, []);
		bool rsOpenAfterReset = File.Exists(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", $"ownersitting-{rsName}.json"));
		Check("learning: the sitting so far isn't left on disk once it ends, nor after 'habits forget' or the setting off", !rsOpenLeft && !rsOpenAfterReset);

		// ── learning: keeping it ──
		var habits = new GamerFarm.Modules.OwnerHabits();
		DateTime today = DateTime.Now.Date;

		for (int d = 1; d <= 6; d++) {
			habits.Add(Sit(today.AddDays(-d).AddHours(19), 120, 730), DateTime.Now);
		}

		Check("learning: six days seen isn't enough", !habits.Ready && (habits.DaysSeen == 6));
		habits.Add(Sit(today.AddDays(-7).AddHours(18).AddMinutes(30), 90, 440), DateTime.Now);
		habits.Add(Sit(today.AddDays(-7).AddHours(20), 60, 730), DateTime.Now);   // same day, a second sitting
		Check("learning: a week is - and two sittings on one day count as one day", habits.Ready && (habits.DaysSeen == 7));
		habits.Add(Sit(today.AddDays(-8).AddHours(1), 60, 730), DateTime.Now);    // 1am belongs to the evening before
		Check("learning: a game at 1am belongs to the evening before", (habits.DaysSeen == 8) && habits.Picture(DateTime.Now, 14).Days.Any(static d => (d.Start == 25 * 60) && (d.End == 26 * 60)));
		habits.Add(Sit(today.AddDays(-90).AddHours(19), 60, 730), DateTime.Now);
		Check("learning: only the last 60 days are kept", habits.Sittings.All(static s => s.Start > DateTime.Now.AddDays(-61)));
		// With a fade too slow to matter, the plain minutes; the fade itself is checked further down.
		var byGame = habits.Picture(DateTime.Now, 1e9).Games;
		Check("learning: minutes per game", (Math.Abs(byGame[730] - ((6 * 120) + 60 + 60)) < 0.01) && (Math.Abs(byGame[440] - 90) < 0.01));
		double[] hourShare = habits.Picture(DateTime.Now, 14).HourShare;
		string Hours(double[] sh) => (string) typeof(GamerFarm.Modules.OwnerHabits).GetMethod("HoursText", Stat)!.Invoke(null, [sh, 0.4])!;
		Check("learning: its usual hours read as a clock range", Hours(hourShare) == "19:00-21:00", Hours(hourShare));
		double[] late = new double[24];
		late[22] = late[23] = late[0] = 0.9;
		Check("learning: ...across midnight too", Hours(late) == "22:00-01:00", Hours(late));

		string hname = "harness-habits-" + Guid.NewGuid().ToString("N")[..6];
		habits.Save(hname);
		var back = GamerFarm.Modules.OwnerHabits.Load(hname);
		Check("learning: saved and read back whole", (back.DaysSeen == habits.DaysSeen) && (back.Sittings.Count == habits.Sittings.Count) && back.Ready);
		string habitsFile = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", $"owner-{hname}.json");
		File.WriteAllText(habitsFile, "{ this is not json");
		GamerFarm.Log.Suppressed = true;
		var broken = GamerFarm.Modules.OwnerHabits.Load(hname);
		File.WriteAllText(habitsFile, "{\"Sittings\":[null,{\"Start\":\"2026-01-01T19:00:00\",\"Minutes\":-5,\"App\":730}]}");
		var odd = GamerFarm.Modules.OwnerHabits.Load(hname);
		GamerFarm.Log.Suppressed = false;
		Check("learning: a broken file is nothing learned yet, never a crash", (broken.DaysSeen == 0) && (odd.DaysSeen == 0));
		GamerFarm.Modules.OwnerHabits.Forget(hname);
		Check("learning: forgetting deletes it", !File.Exists(habitsFile) && (GamerFarm.Modules.OwnerHabits.Load(hname).DaysSeen == 0));

		// ── learning: the games list leans toward how you split your time between the same games ──
		List<(uint Game, int Weight)> listed = [(730, 70), (440, 20), (550, 10)];
		Dictionary<uint, double> played = new() { [730] = 300, [440] = 700, [999] = 5000 };   // 999: yours, but not in the list
		var little = (List<(uint Game, int Weight)>) HH("Reweight", listed, played, 0.3)!;
		var lot = (List<(uint Game, int Weight)>) HH("Reweight", listed, played, 0.7)!;
		List<double> ls = GamerFarm.Modules.HumanMode.Shares(little), ll = GamerFarm.Modules.HumanMode.Shares(lot);
		Check("learning: a little moves each game's share about 30% of the way to yours (main 70 -> 58)", (little[0].Weight == 58) && (Math.Abs(ls[1] - 35) < 1.5) && (Math.Abs(ls[2] - 7) < 1.5),
			string.Join(" ", ls.Select(static s => s.ToString("0.0"))));
		Check("learning: a lot about 70% of the way (main 70 -> 42)", (lot[0].Weight == 42) && (Math.Abs(ll[1] - 55) < 1.5) && (Math.Abs(ll[2] - 3) < 1.5),
			string.Join(" ", ll.Select(static s => s.ToString("0.0"))));
		Check("learning: a game of yours that isn't in the list is never added", little.Concat(lot).All(static w => w.Game != 999) && (little.Count == 3));
		Check("learning: nothing of yours in the list, or 'off': the list as written",
			((List<(uint Game, int Weight)>) HH("Reweight", listed, new Dictionary<uint, double> { [999] = 100 }, 0.7)!).SequenceEqual(listed)
			&& ((List<(uint Game, int Weight)>) HH("Reweight", listed, played, 0.0)!).SequenceEqual(listed));

		// ── learning: the day leans toward yours - but never breaks a night's sleep, bed after getting up, or the hours ──
		var owner = new GamerFarm.Modules.OwnerHabits();

		for (int d = 1; d <= 14; d++) {
			owner.Add(Sit(today.AddDays(-d).AddHours(18).AddMinutes(d % 3 * 10), 330, 730), DateTime.Now);   // on ~18:00-18:20, off ~23:30-23:50
		}

		(double Wake, double Bed, double Target, int Bad) Year(GamerFarm.Config.BotConfig c, double pull, int seed) {
			Random r = new(seed);
			DateTime last = DateTime.MinValue;
			double wakeSum = 0, bedSum = 0, targetSum = 0;
			int n = 0, bad = 0;

			for (DateTime date = new(2026, 1, 1); date < new DateTime(2027, 1, 1); date = date.AddDays(1)) {
				object? extras = pull > 0 ? Extras(Rhythm(false, 50, false, 0), owner.Picture(DateTime.Now, 14), pull) : null;
				object d = rollWith.Invoke(null, [c, date, 70, true, last, r, extras])!;
				DateTime up = date.AddMinutes(RI(d, "WakeMinute"));
				DateTime bed = BedOf(d, date);
				int window = (int) (bed - up).TotalMinutes;
				bad += (bed <= up) || ((last != DateTime.MinValue) && (up < last.AddHours(4))) || (RI(d, "Target") > Math.Max(30, window * 4 / 5)) ? 1 : 0;
				wakeSum += RI(d, "WakeMinute");
				bedSum += (bed - date).TotalMinutes;
				targetSum += RI(d, "Target");
				n++;
				last = bed;
			}

			return (wakeSum / n, bedSum / n, targetSum / n, bad);
		}

		// Wide windows, so the lean has room: inside a narrow one it stops at the window (see "when it gets on and goes to bed").
		var dayCfg = new GamerFarm.Config.BotConfig { WeekdayHours = 4, WeekendHours = 5, DayOffChancePct = 0, DayStartVaryMinutes = 360, BedVaryMinutes = 240 };
		var baseY = Year(dayCfg, 0, 9);
		var littleY = Year(dayCfg, 0.3, 9);
		var lotY = Year(dayCfg, 0.7, 9);
		double yourUp = 18 * 60 + 10, yourOff = 23 * 60 + 40;
		double upMoved(double y) => (y - baseY.Wake) / (yourUp - baseY.Wake);
		double bedMoved(double y) => (y - baseY.Bed) / (yourOff - baseY.Bed);
		Check("learning: a little gets it up about 30% of the way toward when you get on", Math.Abs(upMoved(littleY.Wake) - 0.3) < 0.08,
			$"{upMoved(littleY.Wake):P0} (up {littleY.Wake / 60:0.0}h vs {baseY.Wake / 60:0.0}h, you {yourUp / 60:0.0}h)");
		Check("learning: a lot about 70% of the way", Math.Abs(upMoved(lotY.Wake) - 0.7) < 0.1, $"{upMoved(lotY.Wake):P0}");
		Check("learning: bedtime leans toward when you stop, as much", (Math.Abs(bedMoved(littleY.Bed) - 0.3) < 0.08) && (Math.Abs(bedMoved(lotY.Bed) - 0.7) < 0.1),
			$"{bedMoved(littleY.Bed):P0}, {bedMoved(lotY.Bed):P0}");
		Check("learning: every day still has bed after getting up, a night's sleep, and hours that fit", (littleY.Bad == 0) && (lotY.Bad == 0), $"{littleY.Bad}, {lotY.Bad}");
		Check("learning: how long it plays is still the hours setting's", Math.Abs(lotY.Target - baseY.Target) < baseY.Target * 0.05, $"{lotY.Target:0} vs {baseY.Target:0} min");

		var noSame = new GamerFarm.Modules.OwnerHabits();

		for (int d = 1; d <= 10; d++) {
			noSame.Add(Sit(today.AddDays(-d).AddHours(20), 120, 730), DateTime.Now);   // exactly 20:00 every day
		}

		Random sr = new(3);
		DateTime slb = DateTime.MinValue;
		int lastWake = -1, sameWake = 0;

		for (DateTime date = new(2026, 1, 1); date < new DateTime(2027, 1, 1); date = date.AddDays(1)) {
			object d = rollWith.Invoke(null, [plain, date, 70, true, slb, sr, Extras(Rhythm(false, 50, false, 0), noSame.Picture(DateTime.Now, 14), 0.7)])!;
			sameWake += RI(d, "WakeMinute") == lastWake ? 1 : 0;
			lastWake = RI(d, "WakeMinute");
			slb = BedOf(d, date);
		}

		Check("learning: even following somebody who always starts at 20:00 sharp, it isn't up at one minute every day", sameWake < 365 / 50, $"{sameWake} repeats");

		// ── learning: in the account ──
		var lbot = new GamerFarm.Core.Bot("harness-life-learn", new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:70, 440:30", LearnFromOwner = 2 });
		var lmode = new GamerFarm.Modules.HumanMode(lbot);
		lbot.AddModule(lmode);
		Set(lmode, "_habits", habits);
		List<double> learnedShares = GamerFarm.Modules.HumanMode.Shares(lmode.Rotation);
		Check("learning: in use, the account's games lean toward yours (you: 730 more than 440)", learnedShares[0] > 70, string.Join(" ", learnedShares.Select(static s => s.ToString("0"))));
		Check("learning: in use, the day's roll gets your habits", HCall(lmode, "Extras", DateTime.Today) != null);
		lbot.Cfg.LearnFromOwner = 0;
		Check("learning: switched off, the games are as written again even with a week learned", GamerFarm.Modules.HumanMode.Shares(lmode.Rotation)[0] == 70);
		lbot.Cfg.LearnFromOwner = 1;
		Set(lmode, "_habits", new GamerFarm.Modules.OwnerHabits());
		Check("learning: under a week seen, nothing changes yet", (GamerFarm.Modules.HumanMode.Shares(lmode.Rotation)[0] == 70) && (HCall(lmode, "Extras", DateTime.Today) == null)
			&& lmode.ExtrasReport().Any(static l => l.Contains("watching - 0 of 7")));

		// Watching you, tick by tick: nothing is sent, nothing changes phase - it only writes down.
		BotProp(lbot, "State", GamerFarm.Core.BotState.Online);
		BotProp(lbot, "OnlineSince", DateTime.UtcNow.AddHours(-3));
		var phaseBefore = lmode.Current;
		DateTime t1 = DateTime.Now.AddHours(-2);
		BotProp(lbot, "PlayingBlocked", true);
		BotProp(lbot, "OtherSessionApp", 730u);
		HCall(lmode, "WatchOwner", t1);
		HCall(lmode, "WatchOwner", t1.AddMinutes(20));
		BotProp(lbot, "PlayingBlocked", false);
		BotProp(lbot, "OtherSessionApp", 0u);
		HCall(lmode, "WatchOwner", t1.AddMinutes(45));
		var kept = GamerFarm.Modules.OwnerHabits.Load(lbot.Name);
		Check("learning: you playing on the account is written down (and saved)", (kept.Sittings.Count == 1) && (kept.Sittings[0].App == 730) && (kept.Sittings[0].Minutes == 45));
		Check("learning: ...without it doing anything else", (lmode.Current == phaseBefore) && lbot.PlayingApps.Count == 0);
		lbot.Cfg.LearnFromOwner = 0;
		BotProp(lbot, "OtherSessionApp", 440u);
		HCall(lmode, "WatchOwner", t1.AddMinutes(50));
		BotProp(lbot, "OtherSessionApp", 0u);
		HCall(lmode, "WatchOwner", t1.AddMinutes(90));
		Check("learning: with the setting off it isn't watching", GamerFarm.Modules.OwnerHabits.Load(lbot.Name).Sittings.Count == 1);
		lmode.ForgetHabits();
		Check("learning: 'habits forget' wipes it", GamerFarm.Modules.OwnerHabits.Load(lbot.Name).DaysSeen == 0);
		await lbot.DisposeAsync();

		// ── quiet spells and late nights ──
		object R(string account, DateTime date) => hh.GetMethod("RhythmFor", Stat)!.Invoke(null, [account, date])!;
		bool RQ(object r) => (bool) rhythmT.GetProperty("Quiet")!.GetValue(r)!;
		bool RL(object r) => (bool) rhythmT.GetProperty("LateNight")!.GetValue(r)!;
		Check("rhythm: the same account and day always get the same rhythm", Enumerable.Range(0, 400).All(i => R("new", new DateTime(2026, 1, 1).AddDays(i)).Equals(R("new", new DateTime(2026, 1, 1).AddDays(i)))));

		int spells = 0, quietDays = 0, lateNights = 0, freeNights = 0, lateWrongDay = 0, both = 0, longRuns = 0, days = 0;
		List<int> runs = [];

		foreach (string acct in (string[]) ["new", "old", "kylro", "someone", "reap."]) {
			int run = 0;
			bool clear = false;   // a spell already running on the first day is only partly seen - start counting after it

			for (DateTime date = new(2026, 1, 1); date < new DateTime(2029, 1, 1); date = date.AddDays(1)) {
				object r = R(acct, date);
				days++;
				bool free = date.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday;
				freeNights += free ? 1 : 0;
				lateNights += RL(r) ? 1 : 0;
				lateWrongDay += RL(r) && !free ? 1 : 0;
				both += RL(r) && RQ(r) ? 1 : 0;

				if (RQ(r)) {
					quietDays++;
					run += clear ? 1 : 0;
				} else if (run == 0) {
					clear = true;
				} else {
					spells++;
					runs.Add(run);
					longRuns += run > 5 ? 1 : 0;
					run = 0;
				}
			}
		}

		double perMonth = spells / (days / 30.4);
		runs.Sort();
		Check("rhythm: quiet spells come once or twice a month", (perMonth > 0.9) && (perMonth < 2.4), $"{perMonth:0.00} a month");
		Check("rhythm: a spell is 2 to 5 days (longer only where two happen to run together)", (runs[0] >= 2) && (runs[runs.Count / 2] is >= 2 and <= 5) && (longRuns < spells / 4),
			$"shortest {runs[0]}, median {runs[runs.Count / 2]}, {longRuns} of {spells} longer");
		// 1.8.2: "Quiet spells now and then" is only the quiet spells - late Friday and Saturday nights are "Stays up later Fri/Sat"'s.
		Check("rhythm: no late nights of its own - those are \"Stays up later Fri/Sat\"'s", (lateNights == 0) && (lateWrongDay == 0) && (both == 0) && (freeNights > 0),
			$"{lateNights} of {freeNights} free nights");
		Check("rhythm: different accounts don't share their quiet spells",
			Enumerable.Range(0, 365).Count(i => RQ(R("new", new DateTime(2026, 1, 1).AddDays(i))) != RQ(R("old", new DateTime(2026, 1, 1).AddDays(i)))) > 20);

		// Through the real day roll: quiet days are shorter, late nights later - and the day off, the caps and the night's sleep still hold.
		double qT = 0, nT = 0, lateBed = 0, freeBed = 0;
		int qN = 0, nN = 0, lateN = 0, freeN = 0, offs = 0, rollDays = 0, broke = 0, qMarked = 0;

		foreach (var shape in new GamerFarm.Config.BotConfig[] { new(), new() { DayStartHour = 6, BedHour = 22, LateNightExtraHours = 6 }, new() { DayStartHour = 16, BedHour = 6 }, new() { DayStartHour = 0, BedHour = 20 } }) {
			shape.LongerRhythms = true;
			Random r = new(11);
			DateTime last = DateTime.MinValue;

			for (DateTime date = new(2026, 1, 1); date < new DateTime(2028, 1, 1); date = date.AddDays(1)) {
				object rh = R("new", date);
				object d = rollWith.Invoke(null, [shape, date, 70, true, last, r, Extras(rh, null, 0.0)])!;
				DateTime up = date.AddMinutes(RI(d, "WakeMinute"));
				DateTime bed = BedOf(d, date);
				int target = RI(d, "Target");
				rollDays++;
				offs += target == 0 ? 1 : 0;
				qMarked += RB(d, "Quiet") == RQ(rh) ? 0 : 1;
				broke += (bed <= up) || ((last != DateTime.MinValue) && (up < last.AddHours(4))) || (target > Math.Max(30, (int) (bed - up).TotalMinutes * 4 / 5))
					|| (RI(d, "SignOutCap") > shape.MaxSignOutsPerDay) || (RI(d, "MealCap") > shape.MealBreaksPerDay) ? 1 : 0;

				if ((target > 0) && (shape.DayStartHour == 13)) {
					if (RQ(rh)) {
						qT += target;
						qN++;
					} else {
						nT += target;
						nN++;
					}
				}

				if ((date.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday) && (shape.DayStartHour == 13)) {
					if (RL(rh)) {
						lateBed += (bed - date).TotalHours;
						lateN++;
					} else if (!RQ(rh)) {
						freeBed += (bed - date).TotalHours;
						freeN++;
					}
				}

				last = bed;
			}
		}

		double ratio = qT / qN / (nT / nN);
		Check("rhythm: a quiet spell's days are noticeably shorter - about half", (ratio > 0.4) && (ratio < 0.7), $"{ratio:P0} of an ordinary day, {qN} quiet days");
		// Later, but inside the bedtime window (02:00 give or take an hour by default): never past 03:00, 27 hours on.
		// 1.8.2: "Quiet spells now and then" has no late nights of its own - Friday and Saturday are "Stays up later Fri/Sat"'s.
		Check("rhythm: no late night of its own - a free night's bed is \"Stays up later Fri/Sat\"'s alone, inside its bedtime window",
			(lateN == 0) && (freeN > 0) && (freeBed / freeN <= 27), $"{lateN} late, {freeBed / Math.Max(1, freeN):0.0}h");
		Check("rhythm: the day off still comes about one day in twenty", Math.Abs(((double) offs / rollDays) - 0.05) < 0.015, $"{(double) offs / rollDays:P1}");
		Check("rhythm: bed after getting up, a night's sleep, hours that fit and the caps - on every shape of day", broke == 0, $"{broke} of {rollDays}");
		Check("rhythm: the roll says which days are quiet", qMarked == 0);

		// 'human week' shows the very spells and late nights the real days will have.
		string? acctWith = null;

		for (int i = 0; (i < 2000) && (acctWith == null); i++) {
			string a = "harness-rhythm-" + i;

			if (Enumerable.Range(0, 7).Any(d => RQ(R(a, DateTime.Now.Date.AddDays(d))))) {
				acctWith = a;
			}
		}

		var weekCfg = new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:70, 440:30", LongerRhythms = true };
		List<string> week = GamerFarm.Modules.HumanMode.PreviewWeek(weekCfg, null, acctWith, null);
		bool weekMatches = acctWith != null;

		for (int d = 0; (d < 7) && weekMatches; d++) {
			object rh = R(acctWith!, DateTime.Now.Date.AddDays(d));
			weekMatches = (week[d].Contains("(a quiet spell)") == RQ(rh)) && (week[d].Contains("(a late night)") == RL(rh));
		}

		Check("rhythm: 'human week' marks the same quiet days the account will have, and no late nights of its own", weekMatches, string.Join(" | ", week));

		// Saved with the day's plan, and read back after a restart.
		string pname = "harness-life-plan-" + Guid.NewGuid().ToString("N")[..6];
		var pbot = new GamerFarm.Core.Bot(pname, new GamerFarm.Config.BotConfig { LegitMode = true });
		var pmode = new GamerFarm.Modules.HumanMode(pbot);
		Set(pmode, "_dayStamp", DateTime.Now.DayOfYear);
		Set(pmode, "_quietDay", true);
		Set(pmode, "_lateNight", false);
		Set(pmode, "_friendJoins", 2);
		Set(pmode, "_newGameSittings", 1);
		Set(pmode, "_joinedToday", "Bob in Portal 2");
		HCall(pmode, "Persist");
		var pagain = new GamerFarm.Modules.HumanMode(pbot);
		HCall(pagain, "Restore", GamerFarm.Modules.HumanDay.Load(pname, DateTime.Now)!);
		Check("rhythm and caps: a restart keeps the quiet day, the friends joined and the new-game sittings used",
			HGet<bool>(pagain, "_quietDay") && (HGet<int>(pagain, "_friendJoins") == 2) && (HGet<int>(pagain, "_newGameSittings") == 1) && (HGet<string>(pagain, "_joinedToday") == "Bob in Portal 2"));
		var oldPlan = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Modules.HumanDay>("{\"DayOfYear\":5,\"Year\":2026,\"TargetMinutes\":300}")!;
		Check("rhythm and caps: a plan saved before these existed reads as an ordinary day with nothing used", !oldPlan.Quiet && !oldPlan.LateNight && (oldPlan.FriendJoins == 0) && (oldPlan.NewGameSittings == 0) && (oldPlan.JoinedToday == ""));
		GamerFarm.Modules.HumanDay.Forget(pname);
		await pbot.DisposeAsync();

		// ── new games ──
		int TD(string a, uint app) => (int) hh.GetMethod("TrialDays", Stat)!.Invoke(null, [a, app])!;
		double TS(DateTime start, DateTime now, int d) => (double) hh.GetMethod("TrialStrength", Stat)!.Invoke(null, [start, now, d])!;
		DateTime TStart(GamerFarm.Core.AppOwnership o, GamerFarm.Config.BotConfig c) => (DateTime) hh.GetMethod("TrialStart", Stat)!.Invoke(null, [o, c])!;
		List<int> lengths = [.. Enumerable.Range(1, 3000).Select(i => TD("new", (uint) i))];
		Check("new games: tried for 3 to 10 days, the same every time for one game, different between games",
			lengths.All(static l => l is >= 3 and <= 10) && (lengths.Distinct().Count() == 8) && Enumerable.Range(1, 50).All(i => TD("new", (uint) i) == lengths[i - 1]));
		DateTime got = new(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc);
		List<double> taper = [.. Enumerable.Range(0, 7).Select(d => TS(got, got.AddDays(d).AddHours(1), 5))];
		Check("new games: keenest on the first day, less every day after, nothing once its days are up",
			(taper[0] == 1.0) && taper.Take(5).Zip(taper.Skip(1).Take(4)).All(static p => p.First > p.Second) && (taper[4] > 0) && (taper[5] == 0) && (taper[6] == 0) && (TS(got, got.AddDays(-1), 5) == 0),
			string.Join(" ", taper.Select(static t => t.ToString("0.00"))));
		var guarded = new GamerFarm.Config.BotConfig { SkipRefundableGames = true };
		Check("new games: a bought game refund protection is holding is tried once the hold ends; a free one straight away",
			(TStart(new GamerFarm.Core.AppOwnership(got, true, true), guarded) == got.AddDays(14)) && (TStart(new GamerFarm.Core.AppOwnership(got, false, true), guarded) == got)
			&& (TStart(new GamerFarm.Core.AppOwnership(got, true, true), new GamerFarm.Config.BotConfig { SkipRefundableGames = false }) == got));

		// A day's sittings with a brand-new game about.
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		var nbot = new GamerFarm.Core.Bot("harness-life-new", new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:70, 440:30", NewGamesFirst = true, PureMainDayChancePct = 0 });
		var other = new GamerFarm.Core.Bot("harness-life-other", new GamerFarm.Config.BotConfig());
		var nmode = new GamerFarm.Modules.HumanMode(nbot);
		nbot.AddModule(nmode);
		bots[nbot.Name] = nbot;
		bots[other.Name] = other;
		BotProp(nbot, "SteamId", 76561190000000001UL);
		BotProp(other, "SteamId", 76561190000000002UL);

		// Its library: the two usual games, a new one (999), a new family-shared one (998), and the friends' games below.
		GamerFarm.Core.Library lib = nbot.Library;
		var entries = new List<GamerFarm.Core.Library.Entry> {
			new(730, "CS2", 50000, DateTime.MinValue, 0), new(440, "TF2", 9000, DateTime.MinValue, 0), new(999, "Brand New", 0, DateTime.MinValue, 0),
			new(998, "Borrowed", 0, DateTime.MinValue, 12345), new(620, "Portal 2", 300, DateTime.MinValue, 0), new(570, "Dota 2", 10, DateTime.MinValue, 0),
			new(550, "L4D2", 100, DateTime.MinValue, 0)
		};
		typeof(GamerFarm.Core.Library).GetField("_games", Inst)!.SetValue(lib, entries);
		typeof(GamerFarm.Core.Library).GetField("_byApp", Inst)!.SetValue(lib, entries.ToDictionary(static e => e.AppId));
		typeof(GamerFarm.Core.Library).GetProperty("Ready")!.SetValue(lib, true);

		object MakeTrials(params (uint App, double Days)[] ts) {
			var list = (IList) Activator.CreateInstance(typeof(List<>).MakeGenericType(trialT))!;

			foreach ((uint app, double ago) in ts) {
				list.Add(Activator.CreateInstance(trialT, app, 1.0, DateTime.UtcNow.AddDays(-ago), 6)!);
			}

			return list;
		}

		(int Sittings, int Days, int MaxDay, double Share) NewDays(object trials, int days, int seed) {
			Set(nmode, "_trials", trials);
			Set(nmode, "_rng", new Random(seed));
			GamerFarm.Log.Suppressed = true;
			int onNew = 0, maxDay = 0, all = 0;
			double newMin = 0, allMin = 0;

			for (int day = 0; day < days; day++) {
				Set(nmode, "_dayStamp", -1);
				Set(nmode, "_stayUpUntil", DateTime.MinValue);
				Set(nmode, "_targetMinutes", 360);
				Set(nmode, "_mainSharePct", 70);
				Set(nmode, "_otherBudget", 330);
				Set(nmode, "_playedMinutesToday", 0);
				Set(nmode, "_otherPlayed", 0);
				Set(nmode, "_farmPlayed", 0);
				Set(nmode, "_newGameSittings", 0);
				Set(nmode, "_friendJoins", 0);
				Set(nmode, "_firstSessionOfDay", true);
				Set(nmode, "_lastGame", 0u);
				Set(nmode, "_switchingTo", 0u);
				int today2 = 0;

				for (int s = 0; (s < 30) && (HGet<int>(nmode, "_playedMinutesToday") < 360); s++) {
					Set(nmode, "_phase", GamerFarm.Modules.HumanMode.Phase.Off);
					HCall(nmode, "StartSession");
					uint game = HGet<uint>(nmode, "_game");
					int m = (int) Math.Round((HGet<DateTime>(nmode, "_sessionEnds") - HGet<DateTime>(nmode, "_sessionStarted")).TotalMinutes);
					Set(nmode, "_playedMinutesToday", HGet<int>(nmode, "_playedMinutesToday") + m);
					all++;
					allMin += m;

					if (game is 999 or 998) {
						today2++;
						newMin += m;
					}
				}

				onNew += today2;
				maxDay = Math.Max(maxDay, today2);
			}

			GamerFarm.Log.Suppressed = false;

			return (onNew, days, maxDay, newMin / Math.Max(1, allMin));
		}

		var fresh1 = NewDays(MakeTrials((999, 0.2)), 400, 1);
		Check("new games: a brand-new game gets real sittings, at most 3 a day", (fresh1.Sittings > 400) && (fresh1.MaxDay <= 3), $"{fresh1.Sittings} sittings over {fresh1.Days} days, most {fresh1.MaxDay} in a day, {fresh1.Share:P0} of the time");
		var later = NewDays(MakeTrials((999, 4.2)), 400, 1);
		Check("new games: fewer as the days go by", later.Sittings < fresh1.Sittings * 0.6, $"day 5: {later.Sittings}, day 1: {fresh1.Sittings}");
		Check("new games: a family-shared game is never 'new here'", NewDays(MakeTrials((998, 0.2)), 200, 2).Sittings == 0);
		nbot.Cfg.BlacklistedGames = [999];
		Check("new games: a blacklisted one is left alone", NewDays(MakeTrials((999, 0.2)), 200, 3).Sittings == 0);
		nbot.Cfg.BlacklistedGames = [];
		nbot.Cfg.SkipRefundableGames = true;
		typeof(GamerFarm.Core.RefundGuard).GetField("_held", Inst)!.SetValue(nbot.Refunds, new HashSet<uint> { 999 });
		Check("new games: one still refundable is left alone", NewDays(MakeTrials((999, 0.2)), 200, 4).Sittings == 0);
		typeof(GamerFarm.Core.RefundGuard).GetField("_held", Inst)!.SetValue(nbot.Refunds, new HashSet<uint>());
		nbot.Cfg.SkipRefundableGames = false;
		BotProp(other, "PlayingApps", (IReadOnlyList<uint>) [999u]);
		Check("new games: not while another of your accounts is playing it", NewDays(MakeTrials((999, 0.2)), 200, 5).Sittings == 0);
		BotProp(other, "PlayingApps", (IReadOnlyList<uint>) []);
		nbot.Cfg.GameWeights = "730:70, 440:20, 999:10";
		var shared6 = NewDays(MakeTrials((999, 0.2)), 200, 6);
		Check("new games: one already in 'Games and how often' just has its share", shared6.Sittings < 200 * 0.8, $"{shared6.Sittings} sittings over {shared6.Days} days, most {shared6.MaxDay} in a day");
		nbot.Cfg.GameWeights = "730:70, 440:30";
		Check("new games: 'human' names the game being tried", nmode.ExtrasReport().Any(static l => l.Contains("trying Brand New (day 1 of 6)")), string.Join(" | ", nmode.ExtrasReport()));
		nbot.Cfg.NewGamesFirst = false;
		Check("new games: switched off, none", NewDays(MakeTrials((999, 0.2)), 200, 7).Sittings == 0);

		// ── joining a friend ──
		var pick = hh.GetMethod("PickFriendGame", Stat)!;
		List<(ulong Id, string Name, uint App)> fl = [(1, "Bob", 620), (2, "Me2", 570), (3, "Idle", 0), (4, "Cara", 777)];
		HashSet<ulong> ours = [2];
		Func<uint, bool> owns = static app => app is 620 or 570;
		var picks = Enumerable.Range(0, 300).Select(i => ((string Name, uint App)) pick.Invoke(null, [fl, ours, owns, new Random(i)])!).ToList();
		Check("friends: only a friend in a game it may play - never your own accounts, never a game it doesn't own",
			picks.All(static p => (p.Name == "Bob") && (p.App == 620)));
		Check("friends: nobody to join is nobody", ((string Name, uint App)) pick.Invoke(null, [fl, new HashSet<ulong> { 1, 2 }, owns, new Random(1)])! == default((string, uint)));

		nbot.Cfg.JoinFriends = true;
		List<(ulong Id, string Name, uint App)> feed = [];
		ht.GetProperty("FriendsFeed", Inst)!.SetValue(nmode, (Func<List<(ulong Id, string Name, uint App)>>) (() => feed));
		(int Joins, int MaxDay, HashSet<uint> Games, HashSet<string> Names) Joined(int days, int seed) {
			Set(nmode, "_trials", MakeTrials());
			Set(nmode, "_rng", new Random(seed));
			int joins = 0, maxDay = 0;
			HashSet<uint> games = [];
			HashSet<string> names = [];
			GamerFarm.Log.Suppressed = true;

			for (int day = 0; day < days; day++) {
				Set(nmode, "_dayStamp", -1);
				Set(nmode, "_friendJoins", 0);
				Set(nmode, "_newGameSittings", 0);
				Set(nmode, "_otherPlayed", 0);
				Set(nmode, "_otherBudget", 330);
				Set(nmode, "_targetMinutes", 360);
				Set(nmode, "_playedMinutesToday", 0);
				Set(nmode, "_mainSharePct", 70);
				int todayJoins = 0;

				for (int s = 0; s < 8; s++) {
					uint g = (uint) HCall(nmode, "PickGame")!;

					if (HGet<int>(nmode, "_friendJoins") > todayJoins) {
						todayJoins++;
						games.Add(g);
						names.Add(HGet<string>(nmode, "_joinedToday"));
					}
				}

				joins += todayJoins;
				maxDay = Math.Max(maxDay, todayJoins);
			}

			GamerFarm.Log.Suppressed = false;

			return (joins, maxDay, games, names);
		}

		feed = [(76561190000000009UL, "Bob", 620)];
		var bob = Joined(300, 1);
		Check("friends: a friend in a game it owns is joined now and then, at most twice a day", (bob.Joins > 100) && (bob.MaxDay <= 2) && bob.Games.SetEquals([620u]),
			$"{bob.Joins} joins over 300 days, most {bob.MaxDay} in a day");
		Check("friends: 'human' says who it joined and in what", nmode.ExtrasReport().Any(static l => l.Contains("joined Bob in")) && bob.Names.All(static n => n.StartsWith("Bob in", StringComparison.Ordinal)));
		feed = [(76561190000000002UL, "Your other account", 620)];
		Check("friends: your own other account is never a friend to join", Joined(200, 2).Joins == 0);
		feed = [(76561190000000009UL, "Bob", 730)];
		Check("friends: a friend on the main game doesn't count as a join (it has its share)", Joined(200, 3).Joins == 0);
		feed = [(76561190000000009UL, "Bob", 12345)];
		Check("friends: not a game this account doesn't own", Joined(200, 4).Joins == 0);
		feed = [(76561190000000009UL, "Bob", 998)];
		Check("friends: a family game only while nobody in the family is on it", Joined(50, 5).Joins > 0);
		typeof(GamerFarm.Core.Library).GetField("_familyBusy", Inst)!.SetValue(lib, new HashSet<uint> { 998 });
		Check("friends: ...and not while somebody is", Joined(200, 6).Joins == 0);
		feed = [(76561190000000009UL, "Bob", 550)];
		BotProp(other, "PlayingApps", (IReadOnlyList<uint>) [550u]);
		Check("friends: not a game one of your accounts is running", Joined(200, 7).Joins == 0);
		BotProp(other, "PlayingApps", (IReadOnlyList<uint>) []);
		nbot.Cfg.BlacklistedGames = [550];
		Check("friends: not a blacklisted game", Joined(200, 8).Joins == 0);
		nbot.Cfg.BlacklistedGames = [];
		nbot.Cfg.SkipRefundableGames = true;
		typeof(GamerFarm.Core.RefundGuard).GetField("_held", Inst)!.SetValue(nbot.Refunds, new HashSet<uint> { 550 });
		Check("friends: not a refundable game", Joined(200, 9).Joins == 0);
		nbot.Cfg.SkipRefundableGames = false;
		nbot.Cfg.JoinFriends = false;
		feed = [(76561190000000009UL, "Bob", 620)];
		Check("friends: switched off, never", Joined(200, 10).Joins == 0);
		ht.GetProperty("FriendsFeed", Inst)!.SetValue(nmode, null);

		// ── the commands ──
		Check("commands: 'habits' is a command", GamerFarm.Commands.Resolve("habits")?.Name == "habits");
		nbot.Cfg.LearnFromOwner = 1;
		nbot.Cfg.LongerRhythms = true;
		nbot.Cfg.JoinFriends = true;
		nbot.Cfg.NewGamesFirst = true;
		Set(nmode, "_habits", habits);
		Set(nmode, "_dayStamp", DateTime.Now.DayOfYear);
		string humanOut = await Commands.RunAsync(mgr, $"human {nbot.Name}");
		Check("human: says what each of the four is doing today when they're on",
			humanOut.Contains("learning from you   in use (a little)") && humanOut.Contains("new games") && humanOut.Contains("rhythm") && humanOut.Contains("friends"), humanOut);
		nbot.Cfg.GameWeights = "730:70, 620:30";
		string habitsOut = await Commands.RunAsync(mgr, $"habits {nbot.Name}");
		var seenNow = habits.Learn(DateTime.Now, 14, true);
		int cs2Pct = (int) Math.Round(seenNow.All.Games[730] * 100 / seenNow.All.Games.Values.Sum());
		Check("habits: days seen (weekdays and weekends apart), usual hours, top games, and games you play that aren't in the list",
			habitsOut.Contains($"so far        {seenNow.Weekdays!.DaysSeen} weekdays and {seenNow.Weekends!.DaysSeen} weekend days seen (the last 60 days are kept)")
			&& habitsOut.Contains("mostly on     19:00-21:00") && habitsOut.Contains($"top games     CS2 {cs2Pct}%") && habitsOut.Contains("in use")
			&& habitsOut.Contains("not in \"Games and how often\"") && habitsOut.Contains("its day): TF2"), habitsOut);
		nbot.Cfg.GameWeights = "730:70, 440:30";
		string forgetOut = await Commands.RunAsync(mgr, $"habits {nbot.Name} forget");
		Check("habits forget: wiped", forgetOut.Contains("forgot everything") && (await Commands.RunAsync(mgr, $"habits {nbot.Name}")).Contains("nothing seen yet"), forgetOut);
		nbot.Cfg.LearnFromOwner = 0;
		nbot.Cfg.LongerRhythms = false;
		nbot.Cfg.JoinFriends = false;
		nbot.Cfg.NewGamesFirst = false;
		string plainOut = await Commands.RunAsync(mgr, $"human {nbot.Name}");
		Check("human: with them off, none of that is printed", !plainOut.Contains("learning from you") && !plainOut.Contains("rhythm ") && !plainOut.Contains("friends   "), plainOut);

		GamerFarm.Modules.HumanDay.Forget(nbot.Name);
		await nbot.DisposeAsync();
		await other.DisposeAsync();
		await offBot.DisposeAsync();
	} finally {
		GamerFarm.Config.Live.Global = liveBefore;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		TestTemp.Gone(tmpRoot);
	}
}
}
