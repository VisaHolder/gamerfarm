using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── rep4rep: a hold that runs out doesn't wipe the last 24h's comments (a short hold would double the day) ────
internal static void Block036() {
	var state = new GamerFarm.Addons.Rep4Rep.AccountState { Strikes = 2, BlockedUntil = DateTime.UtcNow.AddHours(1).Ticks };
	state.RecordPost("task-1", DateTime.UtcNow);
	state.ResetForFreshStart();
	Check("rep4rep hold: strikes and blocks go", (state.Strikes == 0) && !state.IsBlocked(DateTime.UtcNow));
	Check("rep4rep hold: the day's comments still count, and a posted task isn't posted again", (state.PostsInLast24h(DateTime.UtcNow) == 1) && state.HasPostedTask("task-1"));
}

// ── settings: on/off in any casing, and a word that's neither is refused rather than read as off ──────────────
internal static void Block037() {
	var cfg = new GamerFarm.Config.BotConfig();
	GamerFarm.Config.SettingDef def = GamerFarm.Config.Settings.FindBot("AcceptFriendRequests")!;
	Check("set: ON is on", (GamerFarm.Config.Settings.Apply(cfg, def, "ON") == null) && cfg.AcceptFriendRequests);
	Check("set: No is off", (GamerFarm.Config.Settings.Apply(cfg, def, "No") == null) && !cfg.AcceptFriendRequests);
	Check("set: true/false still work", (GamerFarm.Config.Settings.Apply(cfg, def, "true") == null) && cfg.AcceptFriendRequests && (GamerFarm.Config.Settings.Apply(cfg, def, "False") == null) && !cfg.AcceptFriendRequests);
	cfg.AcceptFriendRequests = true;
	Check("set: 'enabled' is refused and changes nothing", (GamerFarm.Config.Settings.Apply(cfg, def, "enabled") != null) && cfg.AcceptFriendRequests);
}

// ── updates: 'update skip' after 'update accept' stops the queued install ─────────────────────────────────────
internal static void Block038() {
	string? skippedBefore = GamerFarm.Core.UpdateCheck.Skipped;
	GamerFarm.Core.UpdateCheck.Skipped = "v99.9.9";
	typeof(GamerFarm.Core.UpdateCheck).GetProperty("Queued")!.SetValue(null, "v99.9.9");
	GamerFarm.Core.UpdateCheck.QueuedInstallIfDue(null!);
	// Only Windows updates itself; elsewhere nothing is ever queued, so there's nothing to drop.
	Check("update skip: a skipped version waiting to install is dropped", !OperatingSystem.IsWindows() || (GamerFarm.Core.UpdateCheck.Queued == null));
	GamerFarm.Core.UpdateCheck.Skipped = skippedBefore;
}

// ── settings file: fixed after a bad edit, it saves again ──────────────────────────────────────────────────────
internal static void Block039() {
	string path = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "gamerFarm.json");
	string? before = File.Exists(path) ? File.ReadAllText(path) : null;
	File.WriteAllText(path, "{ \"WebPort\": 7242, ");
	GamerFarm.Config.ConfigStore.LoadGlobal();
	bool brokenSeen = GamerFarm.Config.ConfigStore.GlobalBroken;
	File.WriteAllText(path, "{ \"WebPort\": 7242 }");
	GamerFarm.Config.GlobalConfig fixedCfg = GamerFarm.Config.ConfigStore.LoadGlobal();
	Check("settings file: a broken one is noticed", brokenSeen);
	Check("settings file: once it loads again, saving works again", !GamerFarm.Config.ConfigStore.GlobalBroken && GamerFarm.Config.ConfigStore.SaveGlobal(fixedCfg));

	if (before != null) {
		File.WriteAllText(path, before);
	} else {
		File.Delete(path);
	}

	try { File.Delete(path + ".broken"); } catch { }
}

// ── Discord notifications: a busy batch is split under Discord's 6000 characters a message ─────────────────────
internal static void Block040() {
	Type notifier = typeof(GamerFarm.Core.Notifier);
	Type blockT = notifier.GetNestedType("Block", BindingFlags.NonPublic)!;
	object cards = GamerFarm.Topic.Cards;
	var blocks = (IList) Activator.CreateInstance(typeof(List<>).MakeGenericType(blockT))!;

	for (int i = 0; i < 6; i++) {
		blocks.Add(Activator.CreateInstance(blockT, [cards, $"acct{i}", Enumerable.Range(0, 15).Select(n => new string('x', 80)).ToList()])!);
	}

	var chunks = (IEnumerable) notifier.GetMethod("EmbedChunks", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [blocks])!;
	List<int> sizes = [.. chunks.Cast<IList>().Select(static c => c.Count)];
	Check("discord: six 15-line blocks go as more than one message", sizes.Count > 1 && sizes.Sum() == 6, string.Join("+", sizes));
}

// ── inventory value: an error page isn't read as "holds nothing", and the fullest inventories come first ───────
internal static void Block041() {
	MethodInfo parse = typeof(GamerFarm.Core.InventoryValue).GetMethod("ParseContexts", BindingFlags.NonPublic | BindingFlags.Static)!;
	object? ParseInv(string html) => parse.Invoke(null, [html]);
	Check("inventory: an error page is 'couldn't read', not an empty inventory", ParseInv("<html>Sorry! An error was encountered</html>") == null);
	Check("inventory: an empty inventory is empty", ParseInv("var g_rgAppContextData = [];\n") is IList { Count: 0 });
	string invPage = "var g_rgAppContextData = {\"440\":{\"name\":\"TF2\",\"rgContexts\":{\"2\":{\"asset_count\":3}}},\"730\":{\"name\":\"CS2\",\"rgContexts\":{\"2\":{\"asset_count\":900}}}};\n";
	var list = ((IEnumerable) ParseInv(invPage)!).Cast<object>().Select(static t => t.ToString()!).ToList();
	Check("inventory: the fullest first", list.Count == 2 && list[0].Contains("730", StringComparison.Ordinal), string.Join(" | ", list));
}

// ── dashboard: saving settings doesn't put back the app's own fields from the page's old copy ─────────────────
internal static void Block042() {
	var current = new GamerFarm.Config.GlobalConfig { Theme = "dark", TutorialDone = true, AccountOrder = ["b", "a"] };
	var sent = new GamerFarm.Config.GlobalConfig { Theme = "light", TutorialDone = false, AccountOrder = ["a", "b"], Language = "de" };
	typeof(GamerFarm.Web.WebHost).GetMethod("KeepServerFields", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [sent, current]);
	Check("dashboard save: theme, tutorial and account order stay as the app has them",
		sent.Theme == "dark" && sent.TutorialDone && sent.AccountOrder.SequenceEqual(["b", "a"]));
	Check("dashboard save: a setting is still changed", sent.Language == "de");
}

// ── dashboard sign-in: behind a proxy, the address the proxy saw - not the one the visitor wrote ──────────────
internal static void Block043() {
	var ctx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
	ctx.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
	ctx.Request.Headers["X-Forwarded-For"] = "1.2.3.4, 203.0.113.9";
	var signer = ((string Ip, bool ThisPc)) typeof(GamerFarm.Web.WebHost).GetMethod("WhoIsSigningIn", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [ctx])!;
	Check("sign-in lockout: the proxy's own entry (the last) is who asked", signer.Ip == "203.0.113.9" && !signer.ThisPc, signer.Ip);
}

// ── badge crafting: the list links to each card page, and the card page has the numbers ───────────────────────
internal static void Block044() {
	Type bc = typeof(GamerFarm.Modules.BadgeCraft);
	var links = ((IEnumerable) bc.GetMethod("ReadyLinks", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null,
		["<div class=\"badge_row\"><a class=\"badge_row_overlay\" href=\"https://steamcommunity.com/id/me/gamecards/570/\"></a></div>"
		+ "<div class=\"badge_row\"><div class=\"badge_craft_button\"><a href=\"https://steamcommunity.com/id/me/gamecards/730/?border=1\">Ready</a></div></div>"])!).Cast<object>().Select(static l => l.ToString()!).ToList();
	Check("craft: a Ready button's card page is found, foil included, and a plain row isn't", links.Count == 1 && links[0] == "(730, True)", string.Join(" ", links));
	object? c = bc.GetMethod("ParseCardsPage", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null,
		["<a class=\"badge_craft_button\" href=\"javascript:void(0)\" onclick=\"Profile_CraftGameBadge( 'https://steamcommunity.com/profiles/76561198000000000/', 730, 1, 0, 1 );\">Craft Badge</a>"]);
	Check("craft: the card page's numbers are read after the profile address", c?.ToString() == "Craftable { AppId = 730, Series = 1, Border = 0, Levels = 1 }", c?.ToString() ?? "null");
}

// ── sign-in: only Steam refusing counts toward giving up, not a dropped connection ─────────────────────────────
internal static void Block045() {
	MethodInfo refusal = typeof(GamerFarm.Core.Bot).GetMethod("IsSignInRefusal", BindingFlags.NonPublic | BindingFlags.Static)!;
	bool Refused(Exception e) => (bool) refusal.Invoke(null, [e])!;
	Check("sign-in: a wrong password counts", Refused(new SteamKit2.Authentication.AuthenticationException("no", SteamKit2.EResult.InvalidPassword)));
	Check("sign-in: a timeout or a dropped connection doesn't", !Refused(new TaskCanceledException()) && !Refused(new IOException("reset"))
		&& !Refused(new SteamKit2.Authentication.AuthenticationException("gone", SteamKit2.EResult.ServiceUnavailable)));
}

// ── rep4rep: a daily-limit refusal below the cap is the account's real limit ──────────────────────────────────
internal static void Block046() {
	bool Learns(bool on, int posted, int cap) => GamerFarm.Addons.Rep4Rep.Commenter.LearnsDailyLimit(on, posted, cap);
	Check("rep4rep learn: cut off at 10 with the cap at 15 - 10 is the limit", Learns(true, 10, 15));
	Check("rep4rep learn: not when off, not below 5, not at or over the cap", !Learns(false, 10, 15) && !Learns(true, 3, 15) && !Learns(true, 15, 15));
}

// ── lifecycle: finishing up before logging off starts nothing new, and 'start' then signs back in ──────────────
internal static async Task Block047Async() {
	const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
	Type bt = typeof(GamerFarm.Core.Bot);

	// Held for the whole block, so no account here ever gets as far as connecting to Steam: every start waits at it.
	var latch = (SemaphoreSlim) typeof(GamerFarm.Core.Limiters).GetField("LoginCooldownLatch", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
	bool tookLatch = latch.Wait(0);
	Check("lifecycle: the login latch is held, so nothing below can sign in for real", latch.CurrentCount == 0);

	var cfg = new GamerFarm.Config.BotConfig { LegitMode = true, StartPaused = true };
	var bot = new GamerFarm.Core.Bot("harness-life-" + Guid.NewGuid().ToString("N")[..6], cfg);
	void SetProp(string name, object? value) => bt.GetProperty(name)!.SetValue(bot, value);
	FieldInfo running = bt.GetField("_running", Inst)!;
	var stopGate = (SemaphoreSlim) bt.GetField("_stopGate", Inst)!.GetValue(bot)!;
	var startGate = (SemaphoreSlim) bt.GetField("_startGate", Inst)!.GetValue(bot)!;

	async Task Settle() {
		for (int i = 0; (i < 50) && ((startGate.CurrentCount == 0) || (stopGate.CurrentCount == 0)); i++) {
			await Task.Delay(100);
		}
	}

	// A graceful stop in its finishing-up delay: still running, Stopping, holding the stop gate.
	await stopGate.WaitAsync();
	running.SetValue(bot, true);
	Check("lifecycle: an account that's simply running ignores 'start'", bot.StartAsync().Wait(2000));
	SetProp("Stopping", true);
	Task start = bot.StartAsync();
	await Task.Delay(300);
	Check("lifecycle: 'start' while it's finishing up waits for the sign-out instead of doing nothing", !start.IsCompleted);

	// The finishing-up ends: signed out, with a timed pause left over from before.
	running.SetValue(bot, false);
	SetProp("Stopping", false);
	SetProp("Paused", true);
	SetProp("PausedUntil", DateTime.UtcNow.AddMinutes(30));
	stopGate.Release();
	await Task.Delay(500);
	Check("lifecycle: ...then signs back in", bot.Running && (bot.State == GamerFarm.Core.BotState.Connecting), $"{bot.State}");
	Check("lifecycle: a timed pause from before a restart doesn't lift a 'Start paused' account later", bot.Paused && (bot.PausedUntil == null));
	await bot.StopAsync();
	await Task.WhenAny(start, Task.Delay(5000));
	await Settle();
	Check("lifecycle: and stops cleanly", start.IsCompleted && !bot.Running && (bot.State == GamerFarm.Core.BotState.Stopped), $"{bot.State}");

	// Status: a pause outlives a stop, but a signed-out account isn't "paused".
	SetProp("Paused", true);
	Check("status: a stopped account that was paused doesn't say 'paused'", GamerFarm.Commands.StateWord(bot) != "paused", GamerFarm.Commands.StateWord(bot));

	// 'enable' on an account whose sign-in gave up signs it in.
	SetProp("State", GamerFarm.Core.BotState.Failed);
	GamerFarm.Commands.ApplyBotSideEffects(bot, GamerFarm.Config.Settings.FindBot("Enabled")!);
	await Task.Delay(500);
	Check("enable: a failed account that gave up signs in again", bot.Running && (bot.State == GamerFarm.Core.BotState.Connecting), $"{bot.State}");
	await bot.StopAsync();
	await Settle();

	// An update that failed after signing everyone out signs them back in - enabled ones only.
	MethodInfo signBack = typeof(GamerFarm.Core.SelfUpdate).GetMethod("SignBackIn", BindingFlags.NonPublic | BindingFlags.Static)!;
	signBack.Invoke(null, [new List<GamerFarm.Core.Bot> { bot }]);
	await Task.Delay(500);
	Check("update failed after signing out: the accounts sign back in", bot.Running, $"{bot.State}");
	await bot.StopAsync();
	await Settle();
	cfg.Enabled = false;
	signBack.Invoke(null, [new List<GamerFarm.Core.Bot> { bot }]);
	await Task.Delay(300);
	Check("update failed after signing out: a disabled account stays off", !bot.Running);
	cfg.Enabled = true;

	// Online and finishing up: the gates close, the farmer puts no new game on.
	SetProp("State", GamerFarm.Core.BotState.Online);
	SetProp("OnlineSince", DateTime.UtcNow.AddHours(-2));
	SetProp("Paused", false);
	var gate = GamerFarm.Modules.HumanGate.Quiet(bot);
	FieldInfo openAt = typeof(GamerFarm.Modules.HumanGate).GetField("_openAt", Inst)!;
	_ = gate.Open;
	openAt.SetValue(gate, DateTime.UtcNow.AddSeconds(-1));
	bool openBefore = gate.Open;
	bool readyBefore = GamerFarm.Modules.HumanMode.ReadyFor(bot) && GamerFarm.Modules.HumanMode.UpFor(bot);
	var farmer = new GamerFarm.Modules.CardFarmer(bot);
	MethodInfo mayFarm = typeof(GamerFarm.Modules.CardFarmer).GetMethod("MayFarmNow", Inst)!;
	bool farmBefore = (bool) mayFarm.Invoke(farmer, null)!;
	SetProp("Stopping", true);
	Check("finishing up: a gate that was open shuts", openBefore && !gate.Open);
	Check("finishing up: not ready for trades, gifts or its own day", readyBefore && !GamerFarm.Modules.HumanMode.ReadyFor(bot) && !GamerFarm.Modules.HumanMode.UpFor(bot));
	Check("finishing up: the card farmer starts no new game", farmBefore && !(bool) mayFarm.Invoke(farmer, null)!);
	SetProp("Stopping", false);

	// A grind on a paused account isn't playing, whatever screen asks.
	MethodInfo groupOf = typeof(GamerFarm.Web.WebHost).GetMethod("GroupOf", BindingFlags.NonPublic | BindingFlags.Static)!;
	SetProp("GrindGame", 730u);
	SetProp("GrindUntil", DateTime.UtcNow.AddHours(1));
	string groupGrinding = (string) groupOf.Invoke(null, [bot])!;
	SetProp("Paused", true);
	string groupPaused = (string) groupOf.Invoke(null, [bot])!;
	Check("status: a grind shows as playing, but not while paused", (groupGrinding == "playing") && (groupPaused != "playing"), $"{groupGrinding} / {groupPaused}");
	Check("status: a paused account with a grind says paused, not grinding", GamerFarm.Core.BotStatus.Of(bot).Doing.ToString() == "paused", GamerFarm.Core.BotStatus.Of(bot).Doing.ToString());
	SetProp("GrindGame", 0u);
	SetProp("GrindUntil", null);
	SetProp("State", GamerFarm.Core.BotState.Stopped);

	// A friend request whose wait ran out while the account was signed out: not "accepted" into nothing, and not
	// marked handled - the list Steam sends at the next sign-in brings it back.
	var social = new GamerFarm.Modules.Social(bot);
	var handled = (HashSet<ulong>) typeof(GamerFarm.Modules.Social).GetField("_handledInvites", Inst)!.GetValue(social)!;
	MethodInfo gone = typeof(GamerFarm.Modules.Social).GetMethod("GoneMeanwhile", Inst)!;
	handled.Add(42);
	Check("social: signed out when the wait ran out - nothing sent, and it's looked at again later", (bool) gone.Invoke(social, [42UL])! && !handled.Contains(42));
	SetProp("State", GamerFarm.Core.BotState.Online);
	handled.Add(43);
	Check("social: signed in - it goes ahead", !(bool) gone.Invoke(social, [43UL])! && handled.Contains(43));
	SetProp("State", GamerFarm.Core.BotState.Stopped);

	await bot.DisposeAsync();

	if (tookLatch) {
		latch.Release();
	}
}

// ── sign-in token: a web token minted before a sign-in changed the tokens isn't written over the new ones ─────
internal static async Task Block048Async() {
	string name = "harness-token-" + Guid.NewGuid().ToString("N")[..6];
	var bot = new GamerFarm.Core.Bot(name, new GamerFarm.Config.BotConfig());
	Type bt = typeof(GamerFarm.Core.Bot);
	MethodInfo replace = bt.GetMethod("ReplaceTokens", BindingFlags.NonPublic | BindingFlags.Instance)!;
	MethodInfo adopt = bt.GetMethod("AdoptMinted", BindingFlags.NonPublic | BindingFlags.Instance)!;
	FieldInfo gen = bt.GetField("_tokenGeneration", BindingFlags.NonPublic | BindingFlags.Instance)!;
	FieldInfo refresh = bt.GetField("_refreshToken", BindingFlags.NonPublic | BindingFlags.Instance)!;

	replace.Invoke(bot, ["refresh-1", null]);
	long asked = (long) gen.GetValue(bot)!;              // a mint goes out with refresh-1...
	replace.Invoke(bot, ["refresh-2", null]);             // ...the connection drops, and a fresh sign-in stores refresh-2
	object? late = adopt.Invoke(bot, [asked, "refresh-1-rotated", null]);
	Check("token: a mint answered after a new sign-in is dropped", (late == null) && ((string?) refresh.GetValue(bot) == "refresh-2")
		&& (GamerFarm.Core.TokenStore.Load(name) == "refresh-2"), $"{refresh.GetValue(bot)} / {GamerFarm.Core.TokenStore.Load(name)}");
	adopt.Invoke(bot, [(long) gen.GetValue(bot)!, "refresh-2-rotated", null]);
	Check("token: a mint in step with the sign-in keeps Steam's rotated token", ((string?) refresh.GetValue(bot) == "refresh-2-rotated")
		&& (GamerFarm.Core.TokenStore.Load(name) == "refresh-2-rotated"));
	asked = (long) gen.GetValue(bot)!;
	replace.Invoke(bot, [null, null]);                    // the token was rejected on a reconnect
	adopt.Invoke(bot, [asked, "revoked-rotated", null]);
	Check("token: a rejected token stays gone", (refresh.GetValue(bot) == null) && (GamerFarm.Core.TokenStore.Load(name) == null));
	GamerFarm.Core.TokenStore.Clear(name);
	await bot.DisposeAsync();
}

// ── items: a send and a sale of the same account never move the same card ──────────────────────────────────────
internal static async Task Block049Async() {
	var bot = new GamerFarm.Core.Bot("harness-items", new GamerFarm.Config.BotConfig());
	Type bt = typeof(GamerFarm.Core.Bot);
	HashSet<ulong> Claim(params ulong[] ids) => (HashSet<ulong>) bt.GetMethod("ClaimItems", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(bot, [ids])!;
	void Release(params ulong[] ids) => bt.GetMethod("ReleaseItems", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(bot, [ids]);
	HashSet<ulong> sending = Claim(1, 2, 3);
	HashSet<ulong> selling = Claim(2, 3, 4);
	Check("items: the send gets all it asked for", sending.SetEquals([1, 2, 3]));
	Check("items: the sale meanwhile gets only what the send isn't moving", selling.SetEquals([4]));
	Release(1, 2, 3);
	Check("items: once the send is done they can be claimed again", Claim(2).SetEquals([2]));
	await bot.DisposeAsync();
}

// ── accounts: the same account added twice at once is added once ───────────────────────────────────────────────
internal static async Task Block050Async() {
	GamerFarm.Config.GlobalConfig liveBefore = GamerFarm.Config.Live.Global;
	var mgr = new GamerFarm.Core.BotManager(liveBefore);
	string name = "harness-add-" + Guid.NewGuid().ToString("N")[..6];
	var adds = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => mgr.AddAsync(name, new GamerFarm.Config.BotConfig { Enabled = false }))));
	Check("add: two at once - one account, not two signed in to the same Steam account", adds.Count(static b => b != null) == 1, $"{adds.Count(static b => b != null)} added");
	await mgr.RemoveAsync(name);
	GamerFarm.Config.Live.Global = liveBefore;
}

// ── trades: an offer the loop is answering isn't answered again by 'trade accept|decline' ─────────────────────
internal static async Task Block051Async() {
	var bot = new GamerFarm.Core.Bot("harness-claim", new GamerFarm.Config.BotConfig());
	var trading = new GamerFarm.Modules.Trading(bot);
	Type tt = typeof(GamerFarm.Modules.Trading);
	bool Claim(ulong id) => (bool) tt.GetMethod("TryClaim", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(trading, [id])!;
	void Invoke(string m, ulong id) => tt.GetMethod(m, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(trading, [id]);
	Check("trade: the loop takes offer 7", Claim(7));
	Check("trade: a command meanwhile can't", !Claim(7));
	Invoke("Unclaim", 7);
	Check("trade: free again if the loop didn't answer it", Claim(7));
	Invoke("Finish", 7);
	Invoke("Unclaim", 7);
	Check("trade: once answered, nobody answers it again", !Claim(7));
	await bot.DisposeAsync();
}

// ── updates: an install already under way turns the next one away (the timer's two kinds, a click) ─────────────
internal static async Task Block052Async() {
	FieldInfo busy = typeof(GamerFarm.Core.SelfUpdate).GetField("_busy", BindingFlags.NonPublic | BindingFlags.Static)!;
	busy.SetValue(null, 1);   // one install has claimed it

	if (GamerFarm.Core.SelfUpdate.Supported) {
		string? second = await GamerFarm.Core.SelfUpdate.ApplyAsync(CancellationToken.None);
		Check("update: a second install while one runs is turned away", GamerFarm.Core.SelfUpdate.Busy && (second?.Contains("already downloading", StringComparison.Ordinal) == true), second ?? "null");
	}

	busy.SetValue(null, 0);
	Check("update: free again once it's released", !GamerFarm.Core.SelfUpdate.Busy);
}

// ── human mode: each game's share, the way the day picks ──────────────────────────────────────────────────────
internal static void Block053() {
	List<double> Shares(params (uint, int)[] w) => GamerFarm.Modules.HumanMode.Shares([.. w]);
	Check("shares: the main game's number IS its share, the side game gets the rest", Shares((730, 70), (440, 10)).SequenceEqual([70.0, 30.0]));
	Check("shares: the hunt splits the rest with the side games by weight", Shares((730, 70), (440, 15), (220, 15)).SequenceEqual([70.0, 15.0, 15.0]));
	Check("shares: one game is all of it, and a main game over 95 is held at 95", Shares((730, 70)).SequenceEqual([100.0]) && (Shares((730, 100), (440, 5))[0] == 95));
}

// ── shortest/longest pairs: the side just changed keeps its number, from the dashboard too ────────────────────
internal static void Block054() {
	GamerFarm.Config.BotConfig Pair(int lo, int hi) => new() { BreakMinMinutes = lo, BreakMaxMinutes = hi };
	GamerFarm.Config.BotConfig a = Pair(10, 3);
	GamerFarm.Config.Settings.FixRanges(a, ["BreakMaxMinutes", "Notes"]);
	Check("ranges: a longest lowered on the dashboard stays, the shortest comes down", (a.BreakMinMinutes == 3) && (a.BreakMaxMinutes == 3), $"{a.BreakMinMinutes}-{a.BreakMaxMinutes}");
	GamerFarm.Config.BotConfig b = Pair(10, 3);
	GamerFarm.Config.Settings.FixRanges(b, ["BreakMinMinutes", "BreakMaxMinutes"]);
	Check("ranges: both changed - the longest gives way", (b.BreakMinMinutes == 10) && (b.BreakMaxMinutes == 10), $"{b.BreakMinMinutes}-{b.BreakMaxMinutes}");
	GamerFarm.Config.BotConfig c = Pair(10, 3);
	GamerFarm.Config.Settings.FixRanges(c, "BreakMaxMinutes");
	Check("ranges: the console's one-name form still works", (c.BreakMinMinutes == 3) && (c.BreakMaxMinutes == 3), $"{c.BreakMinMinutes}-{c.BreakMaxMinutes}");
}

// ── commands: name, human, anywhere say what really happens ───────────────────────────────────────────────────
internal static async Task Block055Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-cmds-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;

		// Not started and never signed in - only its config and its human-mode module.
		var robot = new GamerFarm.Core.Bot("robo", new GamerFarm.Config.BotConfig { CustomGameNameEnabled = false });
		var person = new GamerFarm.Core.Bot("person", new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:70, 440:10", PureMainDayChancePct = 0 });
		person.AddModule(new GamerFarm.Modules.HumanMode(person));
		bots["robo"] = robot;
		bots["person"] = person;

		string named = await Commands.RunAsync(mgr, "name robo nocat.lol");
		Check("name: naming it switches the custom name on, so 'now showing' is true", robot.Cfg.CustomGameNameEnabled && (robot.CustomName == "nocat.lol"), named);
		string legit = await Commands.RunAsync(mgr, "name person nocat.lol");
		Check("name: a human-mode account doesn't claim to be showing it", !legit.Contains("now showing", StringComparison.Ordinal), legit);
		string shown = await Commands.RunAsync(mgr, "gamename robo");
		Check("gamename: the listed name does what 'name' did", shown.Contains("\"nocat.lol\"", StringComparison.Ordinal) && shown.Contains("'gamename robo off'", StringComparison.Ordinal), shown);

		typeof(GamerFarm.Core.Bot).GetProperty("StatusText")!.SetValue(robot, "waiting for the login gap");
		string table = await Commands.RunAsync(mgr, "status");
		string robotRow = table.Split('\n').First(static l => l.TrimStart().StartsWith("robo ", StringComparison.Ordinal));
		Check("status: a state too long for its column still leaves a space before the next one, and is given whole below",
			robotRow.Contains("waiting for… ", StringComparison.Ordinal) && table.Contains("state        waiting for the login gap", StringComparison.Ordinal), table);

		string human = await Commands.RunAsync(mgr, "human person");
		Check("human: 730:70, 440:10 reads 70/30, as the day splits it (not 88/12)", human.Contains(" 70%", StringComparison.Ordinal) && human.Contains(" 30%", StringComparison.Ordinal), human.Split('\n').FirstOrDefault(static l => l.Contains("set to play", StringComparison.Ordinal)) ?? human);

		string slashed = await Commands.RunAsync(mgr, "/set robo AcceptFriendRequests");
		Check("commands: a leading slash works like the chats' habit, and a missing value says so", slashed.Contains("value is missing", StringComparison.Ordinal), slashed);

		// The dispatcher takes slashes off now, so the chats' guards have to as well.
		GamerFarm.Core.BotManager? host = Commands.Host;
		Commands.Host = mgr;
		string steamExit = await Commands.RunAsync("/exit", "robo");
		Commands.Host = host;
		Check("guards: '//exit' from Steam chat is refused like 'exit'", !Commands.ExitRequested && steamExit.Contains("PC", StringComparison.Ordinal), steamExit);
		Type notifier = typeof(GamerFarm.Core.Bot).Assembly.GetType("GamerFarm.Core.Notifier")!;
		var guard = ((string? Needs, string Args)) notifier.GetMethod("ConfirmGuard", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, ["/exit", ""])!;
		Check("guards: '//exit' on Telegram or Discord still asks for confirm", guard.Needs == "exit", guard.Needs ?? "null");

		var held = new GamerFarm.Core.Bot("held", new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:70, 440:15, 550:15", BlacklistedGames = [730] });
		var heldMode = new GamerFarm.Modules.HumanMode(held);
		held.AddModule(heldMode);
		List<double> heldShares = GamerFarm.Modules.HumanMode.Shares(heldMode.Rotation);
		Check("human: the main game left out, what's left splits by weight (not 15/85)", heldShares.SequenceEqual([50.0, 50.0]), string.Join("/", heldShares));

		var watch = System.Diagnostics.Stopwatch.StartNew();
		string anywhere = await Commands.RunAsync(mgr, "anywhere on");
		Check("anywhere: with the dashboard off it says so at once, not 'still asking your router' 15s later",
			(watch.Elapsed < TimeSpan.FromSeconds(3)) && !anywhere.Contains("router", StringComparison.Ordinal) && !mgr.Global.WebRemoteAccess, anywhere);
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.5.6: a late 'wake' sitting survives a restart, the hunt's day is human mode's day, the week preview has the hunt ──
internal static async Task Block056Async() {
	const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
	Type ht = typeof(GamerFarm.Modules.HumanMode);
	string name = "harness-stayup-" + Guid.NewGuid().ToString("N")[..6];
	var cfg = new GamerFarm.Config.BotConfig { LegitMode = true };
	var bot = new GamerFarm.Core.Bot(name, cfg);
	var human = new GamerFarm.Modules.HumanMode(bot);
	DateTime now = DateTime.Now;
	ht.GetField("_dayStamp", Inst)!.SetValue(human, now.DayOfYear);
	DateTime until = now.AddMinutes(40);
	ht.GetField("_stayUpUntil", Inst)!.SetValue(human, until);
	ht.GetMethod("Persist", Inst)!.Invoke(human, null);

	var again = new GamerFarm.Modules.HumanMode(bot);
	ht.GetMethod("Restore", Inst)!.Invoke(again, [GamerFarm.Modules.HumanDay.Load(name, now)!]);
	DateTime back = (DateTime) ht.GetField("_stayUpUntil", Inst)!.GetValue(again)!;
	Check("wake late: a restart during the extra sitting keeps it", Math.Abs((back - until).TotalSeconds) < 1, $"{back:HH:mm:ss} vs {until:HH:mm:ss}");

	ht.GetField("_stayUpUntil", Inst)!.SetValue(human, now.AddMinutes(-5));
	ht.GetMethod("Persist", Inst)!.Invoke(human, null);
	ht.GetMethod("Restore", Inst)!.Invoke(again, [GamerFarm.Modules.HumanDay.Load(name, now)!]);
	Check("wake late: a sitting that's already over isn't brought back", (DateTime) ht.GetField("_stayUpUntil", Inst)!.GetValue(again)! == DateTime.MinValue);
	GamerFarm.Modules.HumanDay.Forget(name);

	Check("plan day: today's day of the year is today", GamerFarm.Modules.HumanMode.PlanDate(272, new DateTime(2026, 9, 29, 15, 0, 0)) == new DateTime(2026, 9, 29));
	Check("plan day: New Year's Eve's plan just after midnight is still 31 December", GamerFarm.Modules.HumanMode.PlanDate(365, new DateTime(2027, 1, 1, 0, 30, 0)) == new DateTime(2026, 12, 31));
	ht.GetField("_dayStamp", Inst)!.SetValue(human, now.AddDays(-1).DayOfYear);
	Check("plan day: in the small hours before bed it's still yesterday", human.PlanDay == now.Date.AddDays(-1), $"{human.PlanDay:yyyy-MM-dd}");
	await bot.DisposeAsync();

	var wcfg = new GamerFarm.Config.BotConfig { GameWeights = "730:80", DayOffChancePct = 0, PureMainDayChancePct = 0, WeekdayHours = 6, WeekendHours = 6 };
	List<string> without = GamerFarm.Modules.HumanMode.PreviewWeek(wcfg);
	List<string> with = GamerFarm.Modules.HumanMode.PreviewWeek(wcfg, [(730, 80), (4000, 20)]);
	Check("human week: one game and no hunt is main-game-only days", without.All(static l => l.Contains(" only")), without.FirstOrDefault() ?? "");
	Check("human week: with the hunt in the rotation, days aren't main-game-only", with.All(static l => !l.Contains(" only")), with.FirstOrDefault() ?? "");
}

// ── races: a dashboard save, 'update skip', badge crafting and human mode's banking each take their turn ─────────
internal static async Task Block057Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-races-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		// Dashboard save: Telegram connected between the page loading its copy and the page saving it.
		var web = new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = null, PropertyNameCaseInsensitive = true };
		MethodInfo save = typeof(GamerFarm.Web.WebHost).GetMethod("SaveFromPage", BindingFlags.NonPublic | BindingFlags.Static)!;
		var live = new GamerFarm.Config.GlobalConfig { Language = "en", WebPassword = "pw" };
		System.Text.Json.Nodes.JsonObject Page() {
			var copy = System.Text.Json.JsonSerializer.SerializeToNode(live, web)!.AsObject();
			copy["WebPassword"] = "";   // secrets reach the page blank
			return copy;
		}
		System.Text.Json.Nodes.JsonObject loaded = Page();
		live.TelegramChatId = "12345";   // connected a moment after the page loaded
		var sent = (System.Text.Json.Nodes.JsonObject) loaded.DeepClone();
		sent["Language"] = "de";
		sent["Base"] = loaded.DeepClone();
		object? saved = save.Invoke(null, [live, sent, web]);
		Check("dashboard save: a chat connected while the page was open stays connected", (saved != null) && (live.TelegramChatId == "12345"), live.TelegramChatId);
		Check("dashboard save: what the page changed is saved, onto the live settings, and the password is kept", (live.Language == "de") && (live.WebPassword == "pw"), $"{live.Language} / {live.WebPassword.Length}");
		System.Text.Json.Nodes.JsonObject old = Page();   // an old page: no Base, every field sent
		old["Language"] = "fr";
		Check("dashboard save: a page without a Base still saves", (save.Invoke(null, [live, old, web]) != null) && (live.Language == "fr") && (live.WebPassword == "pw"), live.Language);

		// 'update skip': the install looks again once it has the busy flag, and the swap and a skip take turns.
		PropertyInfo available = typeof(GamerFarm.Core.UpdateCheck).GetProperty("Available")!;
		MethodInfo handOver = typeof(GamerFarm.Core.SelfUpdate).GetMethod("HandOver", BindingFlags.NonPublic | BindingFlags.Static)!;
		FieldInfo handedOver = typeof(GamerFarm.Core.SelfUpdate).GetField("_handedOver", BindingFlags.NonPublic | BindingFlags.Static)!;
		string? availableBefore = GamerFarm.Core.UpdateCheck.Available;
		available.SetValue(null, "v9.9.9");
		GamerFarm.Core.UpdateCheck.Skipped = "9.9.9";

		if (GamerFarm.Core.SelfUpdate.Supported) {
			string? stopped = await GamerFarm.Core.SelfUpdate.ApplyAsync(CancellationToken.None, byItself: true);
			Check("update skip: an install started just before the skip stops at its turn, nothing downloaded",
				(stopped?.Contains("was skipped", StringComparison.Ordinal) == true) && !GamerFarm.Core.SelfUpdate.Busy, stopped ?? "null");
		}

		bool swapStarted = false;
		bool handed = (bool) handOver.Invoke(null, ["v9.9.9", (Action) (() => swapStarted = true)])!;
		Check("update skip: skipped before the handover - the swap never starts", !handed && !swapStarted);
		GamerFarm.Core.UpdateCheck.Skipped = null;
		handed = (bool) handOver.Invoke(null, ["v9.9.9", (Action) (() => swapStarted = true)])!;
		Check("update skip: after the handover it's too late, and says so", handed && swapStarted && !GamerFarm.Core.SelfUpdate.Skip("v9.9.9") && (GamerFarm.Core.UpdateCheck.Skipped == null));
		handedOver.SetValue(null, false);
		available.SetValue(null, availableBefore);

		// Badge crafting: the set's cards are claimed like a send's, all or none.
		var inv = new GamerFarm.Core.InventoryContents { Complete = true };
		void AddCard(ulong id, string cls, string type, string app) {
			inv.Assets.Add(System.Text.Json.JsonDocument.Parse($"{{\"assetid\":\"{id}\",\"classid\":\"{cls}\",\"instanceid\":\"0\"}}").RootElement);
			inv.Descriptions[cls + "_0"] = System.Text.Json.JsonDocument.Parse($"{{\"type\":\"{type}\",\"market_fee_app\":\"{app}\"}}").RootElement;
		}
		AddCard(1, "a", "Dota 2 Trading Card", "570");
		AddCard(2, "a", "Dota 2 Trading Card", "570");   // a second copy of the same card
		AddCard(3, "b", "Dota 2 Trading Card", "570");
		AddCard(4, "f", "Dota 2 Foil Trading Card", "570");
		AddCard(5, "c", "Portal Trading Card", "400");
		Type bc = typeof(GamerFarm.Modules.BadgeCraft);
		var set = (List<ulong>) bc.GetMethod("SetCards", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [inv, 570u, false])!;
		Check("craft: every copy of the set's cards, not the foils or another game's", set.Order().SequenceEqual([1ul, 2ul, 3ul]), string.Join(",", set));
		var owner = new GamerFarm.Core.Bot("harness-craft", new GamerFarm.Config.BotConfig());
		Type ob = typeof(GamerFarm.Core.Bot);
		HashSet<ulong> Claim(params ulong[] ids) => (HashSet<ulong>) ob.GetMethod("ClaimItems", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(owner, [ids])!;
		void Release(params ulong[] ids) => ob.GetMethod("ReleaseItems", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(owner, [ids]);
		MethodInfo claimSet = bc.GetMethod("ClaimSet", BindingFlags.NonPublic | BindingFlags.Static)!;
		Claim(2);   // a send has one copy
		Check("craft: a set with a card a send is moving waits", claimSet.Invoke(null, [owner, set]) == null);
		Check("craft: and holds none of the others meanwhile", Claim(1, 3).Count == 2);
		Release(1, 2, 3);
		var crafting = (HashSet<ulong>?) claimSet.Invoke(null, [owner, set]);
		Check("craft: claimed first, a send or a listing leaves the set's cards out", (crafting?.Count == 3) && Claim(1, 2, 3, 5).SetEquals([5ul]));
		await owner.DisposeAsync();

		// Human mode: a stop banking at the same moment as a tick counts each minute once.
		var player = new GamerFarm.Core.Bot("harness-bank-" + Guid.NewGuid().ToString("N")[..6], new GamerFarm.Config.BotConfig { LegitMode = true });
		var mode = new GamerFarm.Modules.HumanMode(player);
		Type hm = typeof(GamerFarm.Modules.HumanMode);
		FieldInfo HF(string f) => hm.GetField(f, BindingFlags.NonPublic | BindingFlags.Instance)!;
		DateTime logon = DateTime.UtcNow.AddHours(-1);
		ob.GetProperty("OnlineSince")!.SetValue(player, logon);
		HF("_phase").SetValue(mode, GamerFarm.Modules.HumanMode.Phase.Playing);
		HF("_dayStamp").SetValue(mode, -1);   // nothing written to disk
		HF("_bankedForLogon").SetValue(mode, logon);
		HF("_bankedTo").SetValue(mode, DateTime.UtcNow.AddMinutes(-5).AddSeconds(-10));
		HF("_lastBankAt").SetValue(mode, DateTime.UtcNow.AddSeconds(-10));
		MethodInfo bank = hm.GetMethod("BankSession", BindingFlags.NonPublic | BindingFlags.Instance)!;
		using (var together = new Barrier(8)) {
			await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Factory.StartNew(() => { together.SignalAndWait(); bank.Invoke(mode, null); }, TaskCreationOptions.LongRunning)));
		}
		bank.Invoke(mode, null);
		int banked = (int) HF("_playedMinutesToday").GetValue(mode)!;
		Check("human bank: eight banks at once and one after - five minutes played is five banked", banked == 5, $"{banked}");
		await player.DisposeAsync();
	} finally {
		GamerFarm.Core.UpdateCheck.Skipped = null;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── human mode: farming sittings keep to themselves, a dead connection starts nothing, the day's edges, a finished day ──
internal static async Task Block058Async() {
	const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
	const BindingFlags Stat = BindingFlags.NonPublic | BindingFlags.Static;
	Type ht = typeof(GamerFarm.Modules.HumanMode);
	Type bt = typeof(GamerFarm.Core.Bot);
	FieldInfo HF(string f) => ht.GetField(f, Inst) ?? throw new MissingFieldException(f);
	T HGet<T>(object h, string f) => (T) HF(f).GetValue(h)!;
	void Set(object h, string f, object? v) => HF(f).SetValue(h, v);
	object? HCall(object h, string m, params object?[] args) => ht.GetMethod(m, Inst)!.Invoke(h, args);
	object? Static(string m, params object?[] args) => ht.GetMethod(m, Stat)!.Invoke(null, args);
	void BotSet(GamerFarm.Core.Bot b, string p, object? v) => bt.GetProperty(p)!.SetValue(b, v);
	GamerFarm.Modules.HumanMode.Phase PhaseOf(object h) => (GamerFarm.Modules.HumanMode.Phase) HF("_phase").GetValue(h)!;
	const GamerFarm.Modules.HumanMode.Phase Off = GamerFarm.Modules.HumanMode.Phase.Off, Playing = GamerFarm.Modules.HumanMode.Phase.Playing;

	// A plan in force right now, up from midnight until a day and more away - so the time of day the tests run at
	// doesn't come into it.
	void AwakeAllDay(object h) {
		Set(h, "_dayStamp", DateTime.Now.DayOfYear);
		Set(h, "_wakeMinuteOfDay", 0);
		Set(h, "_bedHour", 23);
		Set(h, "_bedMinute", 59);
		Set(h, "_bedIsTomorrow", true);
		Set(h, "_stayUpUntil", DateTime.MinValue);
	}

	// (a) Farming sittings are their own thing - they don't use up the side games' allowance.
	Check("farming sittings: they come off the day the side share is of, not out of the side games' minutes",
		((int) Static("SideBudgetNow", 240, 480, 0)! == 240) && ((int) Static("SideBudgetNow", 240, 480, 240)! == 120));
	Check("farming sittings: a main-game-only day still has no side allowance", (int) Static("SideBudgetNow", 0, 480, 100)! == 0);

	string fname = "harness-farm-" + Guid.NewGuid().ToString("N")[..6];
	var fcfg = new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:70, 440:30", FarmCardsWhen = GamerFarm.Modules.FarmWhen.Mixed };
	var fbot = new GamerFarm.Core.Bot(fname, fcfg);
	var fh = new GamerFarm.Modules.HumanMode(fbot);
	fbot.AddModule(fh);
	DateTime logon = DateTime.UtcNow.AddHours(-3);
	BotSet(fbot, "OnlineSince", logon);
	AwakeAllDay(fh);
	Set(fh, "_targetMinutes", 600);

	void Bank(object h, uint game, bool farming, int minutes, DateTime signedIn) {
		Set(h, "_phase", Playing);
		Set(h, "_game", game);
		Set(h, "_farmSitting", farming);
		Set(h, "_bankedForLogon", signedIn);
		Set(h, "_bankedTo", DateTime.UtcNow.AddMinutes(-minutes));
		Set(h, "_lastBankAt", DateTime.UtcNow.AddSeconds(-10));
		HCall(h, "BankSession");
	}

	Bank(fh, 999, true, 40, logon);   // a farming sitting on a card game that isn't one of its games
	Check("farming sittings: 40 minutes of farming are farming, not side-game time", (HGet<int>(fh, "_farmPlayed") == 40) && (HGet<int>(fh, "_otherPlayed") == 0),
		$"farm {HGet<int>(fh, "_farmPlayed")}, side {HGet<int>(fh, "_otherPlayed")}");
	Bank(fh, 440, false, 25, logon);
	Check("farming sittings: an ordinary side-game sitting is still side-game time", HGet<int>(fh, "_otherPlayed") == 25);
	GamerFarm.Modules.HumanDay? fsaved = GamerFarm.Modules.HumanDay.Load(fname, DateTime.Now);
	Check("farming sittings: their minutes survive a restart", (fsaved?.FarmPlayed == 40) && (fsaved.OtherPlayed == 25));

	// With cards about, the usual games keep their shares: no more two sittings in three to a game with drops.
	var ffarmer = new GamerFarm.Modules.CardFarmer(fbot);
	fbot.AddModule(ffarmer);
	var fqueue = (List<GamerFarm.Modules.FarmTarget>) typeof(GamerFarm.Modules.CardFarmer).GetField("_queue", Inst)!.GetValue(ffarmer)!;
	fqueue.Add(new GamerFarm.Modules.FarmTarget { AppId = 440, CardsRemaining = 5, HoursPlayed = 9 });
	Set(fh, "_mainSharePct", 70);
	Set(fh, "_firstSessionOfDay", false);   // an ordinary sitting, the day's first being short whatever it's on
	Set(fh, "_otherBudget", 1_000_000);     // with side-game time left to give
	Set(fh, "_sideAhead", 0.0);             // and nothing to even out yet - this is about the cards, not the day so far
	double mw = (double) Static("MainWeight", 30, 70, (double) Static("MeanLength", true, 30, 150, 0, -1, 0, int.MaxValue, 0)!,
		(double) Static("MeanLength", false, 30, 150, 0, -1, 0, int.MaxValue, 0)!)!;
	int picked440 = 0;
	const int Picks = 20_000;

	for (int i = 0; i < Picks; i++) {
		picked440 += (uint) HCall(fh, "PickGame")! == 440 ? 1 : 0;
	}

	double share440 = (double) picked440 / Picks, want440 = 30.0 / (mw + 30);
	Check("cards about: a usual game with drops gets its own share of the picks, not two in three", Math.Abs(share440 - want440) < 0.02, $"{share440:P1} vs {want440:P1}");

	// Carrying on is with one of its own games, and after a break nothing is being "closed".
	Set(fh, "_otherBudget", 1_000_000);
	Set(fh, "_otherPlayed", 0);
	Set(fh, "_farmPlayed", 0);
	Set(fh, "_playedMinutesToday", 0);
	Set(fh, "_targetMinutes", 1_000_000);
	int carriedFarmGame = 0, closing = 0;
	GamerFarm.Log.Suppressed = true;

	for (int i = 0; i < 160; i++) {
		Set(fh, "_phase", Off);
		Set(fh, "_switchingTo", 0u);
		Set(fh, "_lastGame", i % 2 == 0 ? 999u : 440u);   // last sitting: a farming one's card game, or a side game
		HCall(fh, "StartSession");
		carriedFarmGame += HGet<uint>(fh, "_game") == 999 ? 1 : 0;
		closing += PhaseOf(fh) == GamerFarm.Modules.HumanMode.Phase.SwitchingGame ? 1 : 0;
	}

	GamerFarm.Log.Suppressed = false;
	Check("carry on: never an ordinary sitting on the last farming sitting's card game", carriedFarmGame == 0, $"{carriedFarmGame} of 80");

	// (c) After a break the next game starts - nothing is running, so there is nothing to be "closing".
	Check("after a break: a different game goes straight on, no 'closing the game' over nothing", closing == 0, $"{closing} of 160");
	Check("closing the game: only when something else is really running", !(bool) Static("NeedsSwitchGap", 440u, new List<uint>())!
		&& (bool) Static("NeedsSwitchGap", 440u, new List<uint> { 730 })! && !(bool) Static("NeedsSwitchGap", 440u, new List<uint> { 440 })!);

	// Audit: the first sitting of the day isn't thirty minutes on the dot every morning.
	Check("first sitting: its cap sits above a 30-minute minimum, with room to vary", ((int) Static("FirstSittingCap", 30, 150)! == 48) && ((int) Static("FirstSittingCap", 5, 10)! == 10));
	HashSet<int> firsts = [];

	for (int i = 0; i < 300; i++) {
		Set(fh, "_firstSessionOfDay", true);
		firsts.Add((int) HCall(fh, "SessionLength", 730u, 730u)!);
	}

	Check("first sitting: a different length from day to day, inside 30-48m", (firsts.Count > 5) && (firsts.Min() >= 30) && (firsts.Max() <= 48), string.Join(",", firsts.Order()));

	// Audit: the day's last sitting stays inside the longest sitting.
	Set(fh, "_firstSessionOfDay", false);
	Set(fh, "_targetMinutes", 1000);
	int lastLongest = 0;

	for (int i = 0; i < 2000; i++) {
		Set(fh, "_playedMinutesToday", 1000 - 149);   // 149 left, and "what's left" gets a few minutes' slack
		lastLongest = Math.Max(lastLongest, (int) HCall(fh, "SessionLength", 730u, 730u)!);
	}

	Check("the day's last sitting: never past 'longest sitting' (150m)", lastLongest <= 150, $"{lastLongest}m");

	// Audit: the day's last sitting ends the day - not on a "short break - back in 12m" nobody comes back from.
	GamerFarm.Log.Suppressed = true;
	AwakeAllDay(fh);
	Set(fh, "_targetMinutes", 60);
	Set(fh, "_playedMinutesToday", 60);
	Bank(fh, 730, false, 0, logon);
	HCall(fh, "EndSession");
	GamerFarm.Modules.HumanMode.Phase lastEnds = PhaseOf(fh);
	Set(fh, "_playedMinutesToday", 10);
	Bank(fh, 730, false, 0, logon);
	HCall(fh, "EndSession");
	GamerFarm.Modules.HumanMode.Phase otherEnds = PhaseOf(fh);
	GamerFarm.Log.Suppressed = false;
	Check("the day's last sitting ends the day, not on a break", lastEnds == Off, $"{lastEnds}");
	Check("...and any other sitting still ends on a break", otherEnds is GamerFarm.Modules.HumanMode.Phase.ShortBreak or GamerFarm.Modules.HumanMode.Phase.MealBreak, $"{otherEnds}");

	// Audit: a meal and an offline break are saved when they happen, so a restart can't hand them out again - and an
	// offline break counts when it really goes offline, not when it was decided (bedtime can cut it short first).
	Set(fh, "_mealCap", 3);
	Set(fh, "_mealsUsed", 0);
	GamerFarm.Log.Suppressed = true;
	HCall(fh, "MealBreak", 35);
	GamerFarm.Log.Suppressed = false;
	Check("a meal is saved as it starts, so a restart can't give the day another", GamerFarm.Modules.HumanDay.Load(fname, DateTime.Now)?.MealsUsed == 1);

	fcfg.SignOutOnBreakChancePct = 100;
	fcfg.BreakAwayAfterMinMinutes = 2;
	fcfg.BreakAwayAfterMaxMinutes = 2;
	Set(fh, "_signOutCap", 5);
	Set(fh, "_signOutsUsed", 0);
	GamerFarm.Log.Suppressed = true;
	HCall(fh, "StepAway", 30, 3, new GamerFarm.Core.Said("short break"), 1.0);
	GamerFarm.Log.Suppressed = false;
	bool decidedDark = HF("_breakPersona").GetValue(fh) is int decided && (decided == GamerFarm.Core.Bot.PersonaDark);
	Check("offline break: not counted when it's decided", decidedDark && (HGet<int>(fh, "_signOutsUsed") == 0));
	BotSet(fbot, "State", GamerFarm.Core.BotState.Online);
	Set(fh, "_phase", GamerFarm.Modules.HumanMode.Phase.ShortBreak);
	Set(fh, "_breakPersonaAt", DateTime.UtcNow.AddSeconds(-1));
	Set(fh, "_phaseEnds", DateTime.UtcNow.AddMinutes(20));
	Set(fh, "_targetMinutes", 300);
	Set(fh, "_lastStepAt", DateTime.UtcNow);
	HCall(fh, "StepAsync");
	Check("offline break: counted - and saved - the moment it really goes offline", (HGet<int>(fh, "_signOutsUsed") == 1) && HGet<bool>(fh, "_offlineBreak")
		&& (GamerFarm.Modules.HumanDay.Load(fname, DateTime.Now)?.SignOutsUsed == 1));
	BotSet(fbot, "State", GamerFarm.Core.BotState.Stopped);
	GamerFarm.Modules.HumanDay.Forget(fname);
	await fbot.DisposeAsync();

	// (b) Back from the PC sleeping: nothing starts until Steam shows the connection is alive.
	DateTime t = new(2026, 9, 29, 20, 0, 0, DateTimeKind.Utc);
	DateTime on1 = t.AddHours(-5);
	bool LiveAgain(DateTime? logonNow, DateTime inbound, DateTime at) => (bool) Static("LiveAgain", t, on1, logonNow, inbound, at)!;
	Check("woke from sleep: same sign-in, nothing from Steam since - wait", !LiveAgain(on1, t.AddHours(-2), t.AddSeconds(20)));
	Check("woke from sleep: Steam has sent something since - go on", LiveAgain(on1, t.AddSeconds(5), t.AddSeconds(20)));
	Check("woke from sleep: signed in again - go on", LiveAgain(t.AddSeconds(30), t.AddHours(-2), t.AddSeconds(40)));
	Check("woke from sleep: still connected three minutes on - taken as fine", LiveAgain(on1, t.AddHours(-2), t.AddMinutes(3)));

	string sname = "harness-slept-" + Guid.NewGuid().ToString("N")[..6];
	var sbot = new GamerFarm.Core.Bot(sname, new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730" });
	var sh = new GamerFarm.Modules.HumanMode(sbot);
	sbot.AddModule(sh);
	BotSet(sbot, "State", GamerFarm.Core.BotState.Online);
	BotSet(sbot, "OnlineSince", DateTime.UtcNow.AddHours(-6));
	AwakeAllDay(sh);
	Set(sh, "_targetMinutes", 300);
	Set(sh, "_phase", GamerFarm.Modules.HumanMode.Phase.ShortBreak);
	Set(sh, "_phaseEnds", DateTime.UtcNow.AddHours(-2));   // the break ran out while the PC slept...
	Set(sh, "_lastStepAt", DateTime.UtcNow.AddHours(-3));  // ...and nothing ran for three hours
	GamerFarm.Log.Suppressed = true;
	HCall(sh, "StepAsync");
	GamerFarm.Log.Suppressed = false;
	Check("woke from sleep: no sitting 'started' on a connection nobody has heard from", (PhaseOf(sh) == GamerFarm.Modules.HumanMode.Phase.ShortBreak) && (HGet<uint>(sh, "_game") == 0),
		$"{PhaseOf(sh)}");
	Thread.Sleep(50);
	bt.GetMethod("NoteIncomingPacket", Inst)!.Invoke(sbot, null);   // Steam says something...
	Set(sh, "_clearReads", 9);
	BotSet(sbot, "PlayingBlocked", true);                            // ...that you're on the account
	GamerFarm.Log.Suppressed = true;
	HCall(sh, "StepAsync");
	GamerFarm.Log.Suppressed = false;
	Check("woke from sleep: once Steam has spoken, the day carries on", (HGet<DateTime>(sh, "_proveSince") == DateTime.MinValue) && (PhaseOf(sh) == GamerFarm.Modules.HumanMode.Phase.StoodDown),
		$"{PhaseOf(sh)}");
	Check("standing down for you: the clear reads start again from none, so one read after you leave isn't enough", HGet<int>(sh, "_clearReads") == 0);
	BotSet(sbot, "State", GamerFarm.Core.BotState.Stopped);
	GamerFarm.Modules.HumanDay.Forget(sname);
	await sbot.DisposeAsync();

	// (d) The day's edges with the day starting at 2 or earlier, and bed after midnight.
	DateTime fri = new(2026, 10, 2);   // a Friday: up at 03:00, bed Saturday 00:40
	Check("day boundary: a plan rolled at midnight doesn't get the account back up at 00:10", !(bool) Static("InPlan", fri.AddMinutes(10), fri, 180, 0, 40, true)!);
	Check("day boundary: up at its own wake time, and on to its own bedtime after midnight", (bool) Static("InPlan", fri.AddHours(3.5), fri, 180, 0, 40, true)!
		&& (bool) Static("InPlan", fri.AddDays(1).AddMinutes(30), fri, 180, 0, 40, true)! && !(bool) Static("InPlan", fri.AddDays(1).AddMinutes(50), fri, 180, 0, 40, true)!);
	Check("day boundary: Friday doesn't start while Thursday's 00:40 bedtime is still to come",
		!(bool) Static("NewDayMayStart", fri.AddMinutes(10), fri, fri.AddMinutes(40))! && (bool) Static("NewDayMayStart", fri.AddMinutes(50), fri, fri.AddMinutes(40))!);
	Check("day boundary: up at 4 with bed at 5 the next morning is a 25-hour window, not one hour",
		((int) Static("WindowMinutes", 240, 5, 0, true)! == 25 * 60) && ((int) Static("WindowMinutes", 600, 22, 0, false)! == 12 * 60));

	MethodInfo rollDay = ht.GetMethod("RollDay", Stat)!;
	(int Wake, int BedHour, int BedMinute, bool BedTomorrow, int Target, int Share, int Budget, int SignOuts, int Meals) Roll(GamerFarm.Config.BotConfig c, DateTime date, DateTime lastBed, Random r) {
		object d = rollDay.Invoke(null, [c, date, 70, true, lastBed, r])!;
		int I(string n) => (int) d.GetType().GetProperty(n)!.GetValue(d)!;
		return (I("WakeMinute"), I("BedHour"), I("BedMinute"), (bool) d.GetType().GetProperty("BedIsTomorrow")!.GetValue(d)!, I("Target"), I("MainSharePct"), I("OtherBudget"), I("SignOutCap"), I("MealCap"));
	}

	DateTime satDate = new(2026, 10, 3), friBed = satDate.AddMinutes(90);   // Friday went to bed at 01:30
	// Getting on at 1 give or take 6 hours leaves room for a night's sleep after a 01:30 bedtime; give or take 2 (00:00-03:00)
	// doesn't, and the window wins - it gets on in the later half of it, never before Friday has gone to bed.
	var upAt1 = new GamerFarm.Config.BotConfig { DayStartHour = 1, BedHour = 23, DayStartVaryMinutes = 360, SleepMinHours = 4, SleepMaxHours = 5 };
	var upAt1Tight = new GamerFarm.Config.BotConfig { DayStartHour = 1, BedHour = 23 };
	Random rr = new(11);
	int tooSoon = 0, tightOut = 0;

	for (int i = 0; i < 2000; i++) {
		tooSoon += satDate.AddMinutes(Roll(upAt1, satDate, friBed, rr).Wake) < friBed.AddHours(4) ? 1 : 0;
		int tight = Roll(upAt1Tight, satDate, friBed, rr).Wake;
		tightOut += (tight < 90) || (tight > 180) ? 1 : 0;
	}

	Check("day boundary: with the day starting at 1, Saturday never gets up before Friday's 01:30 bedtime and a night's sleep", tooSoon == 0, $"{tooSoon} of 2000");
	Check("day boundary: ...and with no room for the sleep in its window (00:00-03:00), it gets on between 01:30 and 03:00 - after Friday's bedtime, inside the window",
		tightOut == 0, $"{tightOut} of 2000");

	string dname = "harness-boundary-" + Guid.NewGuid().ToString("N")[..6];
	var dbot = new GamerFarm.Core.Bot(dname, new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730", DayStartHour = 0, BedHour = 20, DayStartVaryMinutes = 360 });
	var dh = new GamerFarm.Modules.HumanMode(dbot);
	dbot.AddModule(dh);
	GamerFarm.Modules.HumanDay.Forget(dname);
	DateTime today = DateTime.Now.Date;
	Set(dh, "_dayStamp", today.AddDays(-1).DayOfYear);   // last night's plan: bed 23:00 yesterday...
	Set(dh, "_wakeMinuteOfDay", 60);
	Set(dh, "_bedHour", 23);
	Set(dh, "_bedMinute", 0);
	Set(dh, "_bedIsTomorrow", false);
	Set(dh, "_stayUpUntil", DateTime.Now.AddHours(1));   // ...and a 'wake' sitting after it, still going
	GamerFarm.Log.Suppressed = true;
	HCall(dh, "RollNewDayIfNeeded", false);
	GamerFarm.Log.Suppressed = false;
	Check("day boundary: last night's 'wake' sitting still going - the new day waits for it", HGet<int>(dh, "_dayStamp") == today.AddDays(-1).DayOfYear);
	Set(dh, "_stayUpUntil", DateTime.MinValue);
	GamerFarm.Log.Suppressed = true;
	HCall(dh, "RollNewDayIfNeeded", false);
	GamerFarm.Log.Suppressed = false;
	int newWake = HGet<int>(dh, "_wakeMinuteOfDay");
	Check("day boundary: once last night is over the day starts - up no sooner than a night's sleep after it, the 'wake' sitting gone",
		(HGet<int>(dh, "_dayStamp") == today.DayOfYear) && (today.AddMinutes(newWake) >= today.AddHours(-1).AddHours(4)) && (HGet<DateTime>(dh, "_stayUpUntil") == DateTime.MinValue),
		$"up {newWake / 60:00}:{newWake % 60:00}");
	GamerFarm.Modules.HumanDay.Forget(dname);
	await dbot.DisposeAsync();

	// Audit: 'human reroll' on an account that's up keeps it up, whatever wake time the new plan rolled.
	string rname = "harness-reroll-" + Guid.NewGuid().ToString("N")[..6];
	var rbot = new GamerFarm.Core.Bot(rname, new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730", DayOffChancePct = 0 });
	var rh = new GamerFarm.Modules.HumanMode(rbot);
	rbot.AddModule(rh);
	AwakeAllDay(rh);
	GamerFarm.Log.Suppressed = true;
	rh.RerollToday();
	GamerFarm.Log.Suppressed = false;
	Check("human reroll: an account that's up stays up", (bool) HCall(rh, "InWakingHours", DateTime.Now)!);
	GamerFarm.Modules.HumanDay.Forget(rname);
	await rbot.DisposeAsync();

	// (e) Done for today and a day off are what they are - online, not asleep - on every screen.
	string ename = "harness-done-" + Guid.NewGuid().ToString("N")[..6];
	var ebot = new GamerFarm.Core.Bot(ename, new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730" });
	var eh = new GamerFarm.Modules.HumanMode(ebot);
	ebot.AddModule(eh);
	BotSet(ebot, "State", GamerFarm.Core.BotState.Online);
	BotSet(ebot, "OnlineSince", DateTime.UtcNow.AddHours(-2));
	MethodInfo groupOf = typeof(GamerFarm.Web.WebHost).GetMethod("GroupOf", BindingFlags.NonPublic | BindingFlags.Static)!;
	(string Group, string State, string Doing) Shown(GamerFarm.Modules.HumanMode.Phase p) {
		Set(eh, "_phase", p);
		return ((string) groupOf.Invoke(null, [ebot])!, Commands.StateWord(ebot), GamerFarm.Core.BotStatus.Of(ebot).Doing.ToString());
	}

	var done = Shown(GamerFarm.Modules.HumanMode.Phase.DoneForToday);
	var dayOff = Shown(GamerFarm.Modules.HumanMode.Phase.DayOff);
	var asleep = Shown(GamerFarm.Modules.HumanMode.Phase.Asleep);
	var sitting = Shown(Playing);
	Check("done for today: its own group, not 'asleep' - the dashboard, status and the board agree",
		done == ("done", "done today", "done for today"), $"{done}");
	Check("day off: its own group, not 'asleep'", dayOff == ("dayoff", "day off", "not playing today"), $"{dayOff}");
	Check("asleep is still asleep", asleep.Group == "asleep", $"{asleep} / {sitting}");
	BotSet(ebot, "State", GamerFarm.Core.BotState.Stopped);
	await ebot.DisposeAsync();

	// Every group the server can send has a chip on the dashboard - one without took the accounts page down with it.
	string? appJs = null;

	for (DirectoryInfo? dir = new(AppContext.BaseDirectory); (dir != null) && (appJs == null); dir = dir.Parent) {
		string candidate = Path.Combine(dir.FullName, "src", "GamerFarm", "wwwroot", "app.js");
		appJs = File.Exists(candidate) ? File.ReadAllText(candidate) : null;
	}

	int metaAt = appJs?.IndexOf("const STATUS_META", StringComparison.Ordinal) ?? -1;
	string meta = (metaAt < 0) || (appJs == null) ? "" : appJs[metaAt..appJs.IndexOf("};", metaAt, StringComparison.Ordinal)];
	Check("dashboard: 'done' and 'dayoff' have their own chips", meta.Contains("\n  done:", StringComparison.Ordinal) && meta.Contains("\n  dayoff:", StringComparison.Ordinal),
		appJs == null ? "app.js not found" : "");

	// Audit: achievements don't pop at 4am, whatever "Only react while awake" says - unlock times are public.
	var pbot = new GamerFarm.Core.Bot("harness-pacer", new GamerFarm.Config.BotConfig { LegitMode = true, ActOnlyWhileAwake = false });
	var ph = new GamerFarm.Modules.HumanMode(pbot);
	pbot.AddModule(ph);
	Set(ph, "_ticked", true);
	MethodInfo mayUnlock = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("MayUnlockNow", Stat)!;
	Set(ph, "_phase", GamerFarm.Modules.HumanMode.Phase.Asleep);
	bool unlocksAsleep = (bool) mayUnlock.Invoke(null, [pbot])!;
	Set(ph, "_phase", Playing);
	bool unlocksUp = (bool) mayUnlock.Invoke(null, [pbot])!;
	Check("achievements: nothing unlocks while it's asleep, even with 'Only react while awake' off", !unlocksAsleep && unlocksUp);
	await pbot.DisposeAsync();
}

// ── human mode, simulated: a year of days and months of sittings keep every promise the settings make ──────────
internal static async Task Block059Async() {
	const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
	const BindingFlags Stat = BindingFlags.NonPublic | BindingFlags.Static;
	Type ht = typeof(GamerFarm.Modules.HumanMode);
	FieldInfo HF(string f) => ht.GetField(f, Inst) ?? throw new MissingFieldException(f);
	T HGet<T>(object h, string f) => (T) HF(f).GetValue(h)!;
	void Set(object h, string f, object? v) => HF(f).SetValue(h, v);
	object? HCall(object h, string m, params object?[] args) => ht.GetMethod(m, Inst)!.Invoke(h, args);
	MethodInfo rollDay = ht.GetMethod("RollDay", Stat)!;
	(int Wake, int BedHour, int BedMinute, bool BedTomorrow, int Target, int Share, int Budget, int SignOuts, int Meals) Roll(GamerFarm.Config.BotConfig c, DateTime date, DateTime lastBed, Random r) {
		object d = rollDay.Invoke(null, [c, date, 70, true, lastBed, r])!;
		int I(string n) => (int) d.GetType().GetProperty(n)!.GetValue(d)!;
		return (I("WakeMinute"), I("BedHour"), I("BedMinute"), (bool) d.GetType().GetProperty("BedIsTomorrow")!.GetValue(d)!, I("Target"), I("MainSharePct"), I("OtherBudget"), I("SignOutCap"), I("MealCap"));
	}

	// Days: every setting shape, a dozen seeds, a year and a bit each - both clock changes and a New Year included.
	(string Name, GamerFarm.Config.BotConfig Cfg)[] shapes = [
		("the defaults", new()),
		("early bird, very late weekends", new() { DayStartHour = 6, BedHour = 22, LateNightExtraHours = 6 }),
		("night shift", new() { DayStartHour = 1, BedHour = 17 }),
		("up at 2, bed at 11", new() { DayStartHour = 2, BedHour = 23 }),
		("up at midnight, long days", new() { DayStartHour = 0, BedHour = 20, WeekdayHours = 10, WeekendHours = 14 }),
		("owl", new() { DayStartHour = 16, BedHour = 6 }),
	];

	foreach ((string name, GamerFarm.Config.BotConfig cfg) in shapes) {
		int days = 0, offs = 0, backwards = 0, overlaps = 0, shortNights = 0, overWindow = 0, sameWake = 0, overCaps = 0, shareOut = 0;
		double freeBed = 0, schoolBed = 0;
		object wakeWindow = ht.GetMethod("WakeWindow", Stat)!.Invoke(null, [cfg])!;
		int wakeLo = (int) wakeWindow.GetType().GetField("Item1")!.GetValue(wakeWindow)!, wakeHi = (int) wakeWindow.GetType().GetField("Item2")!.GetValue(wakeWindow)!;
		int freeNights = 0, schoolNights = 0;

		for (int seed = 1; seed <= 12; seed++) {
			Random r = new(seed * 7919);
			DateTime lastBed = DateTime.MinValue;
			int lastWake = -1;

			for (DateTime date = new(2026, 1, 1); date < new DateTime(2027, 1, 12); date = date.AddDays(1)) {
				var d = Roll(cfg, date, lastBed, r);
				DateTime up = date.AddMinutes(d.Wake);
				DateTime bed = date.AddDays(d.BedTomorrow ? 1 : 0).AddHours(d.BedHour).AddMinutes(d.BedMinute);
				int window = (int) (bed - up).TotalMinutes;
				days++;
				offs += d.Target == 0 ? 1 : 0;
				backwards += bed <= up ? 1 : 0;
				overlaps += (lastBed != DateTime.MinValue) && (up < lastBed) ? 1 : 0;
				// Short only when the window had room: a night that doesn't fit gets on in the later half of the window instead.
				shortNights += (lastBed != DateTime.MinValue) && (up < lastBed.AddHours(4)) && (d.Wake < wakeLo + ((wakeHi - wakeLo) / 2)) ? 1 : 0;
				overWindow += (d.Target > window) || (d.Target > Math.Max(30, window * 4 / 5)) ? 1 : 0;
				sameWake += d.Wake == lastWake ? 1 : 0;
				overCaps += (d.SignOuts > cfg.MaxSignOutsPerDay) || (d.Meals > cfg.MealBreaksPerDay) ? 1 : 0;
				shareOut += (d.Share < 60) || (d.Share > 80) ? 1 : 0;

				double bedAfter = (bed - date).TotalHours;

				if (date.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday) {
					freeBed += bedAfter;
					freeNights++;
				} else {
					schoolBed += bedAfter;
					schoolNights++;
				}

				lastBed = bed;
				lastWake = d.Wake;
			}
		}

		double offRate = (double) offs / days;
		Check($"simulated year, {name}: bed always comes after getting up", backwards == 0, $"{backwards} of {days}");
		Check($"simulated year, {name}: never up before last night's bedtime, and a night's sleep (4h+) between - or, with no room for one, as late as its window goes", (overlaps == 0) && (shortNights == 0),
			$"{overlaps} overlaps, {shortNights} short nights of {days}");
		Check($"simulated year, {name}: the day's hours always fit its waking window", overWindow == 0, $"{overWindow} of {days}");
		Check($"simulated year, {name}: a day off about one day in twenty (5%)", Math.Abs(offRate - 0.05) < 0.015, $"{offRate:P1}");
		Check($"simulated year, {name}: never up at the same minute two days running more than now and then", sameWake < days / 50, $"{sameWake} of {days}");
		Check($"simulated year, {name}: sign-outs and meals within 'at most', main game's share within 10 of its number",
			(overCaps == 0) && (shareOut == 0), $"{overCaps} over caps, {shareOut} shares out");
		Check($"simulated year, {name}: Friday and Saturday nights go later", freeBed / freeNights > schoolBed / schoolNights,
			$"{freeBed / freeNights:0.0}h vs {schoolBed / schoolNights:0.0}h after the day's midnight");
	}

	// Sittings: years of days through the real session picker and the real banking, cards farmed in some sittings for a
	// month at a time, then a month without - the way cards come, a batch of games with drops lasting weeks. (Every other
	// day it was, until a day's leftover started being carried into the next: then a card day made up for the plain day
	// before it, and the two were each a point or so off in opposite directions while together they were spot on.) The
	// clock is kept out of it (up round the clock) - this is about the mix. Several shapes of settings, because a lean that
	// cancels out on the defaults can still show on a main game set to 50 or 85, or on short sittings where the day's first
	// and last are most of it.
	MethodInfo rollMix = ht.GetMethod("RollDay", Stat)!;
	(double Plain, double Card, double Farm, int CardSittings, int DidntStart, int Longest, int OverDay, double NoSideDays, double MainRun) Simulate(string weights,
		int centre, Action<GamerFarm.Config.BotConfig> tweak, int days, int seed) {
		string simName = "harness-sim-" + Guid.NewGuid().ToString("N")[..6];
		var simCfg = new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = weights, PureMainDayChancePct = 0,
			FarmCardsWhen = GamerFarm.Modules.FarmWhen.Mixed, CardSittingsPct = 40, FarmFromHour = 0, FarmUntilHour = 0 };
		tweak(simCfg);
		var simBot = new GamerFarm.Core.Bot(simName, simCfg);
		var sim = new GamerFarm.Modules.HumanMode(simBot);
		var simFarmer = new GamerFarm.Modules.CardFarmer(simBot);
		simBot.AddModule(sim);
		HF("_rng").SetValue(sim, new Random(seed));   // the same sittings every run
		simBot.AddModule(simFarmer);
		DateTime simLogon = DateTime.UtcNow.AddHours(-1);
		typeof(GamerFarm.Core.Bot).GetProperty("OnlineSince")!.SetValue(simBot, simLogon);
		typeof(GamerFarm.Modules.CardFarmer).GetField("_nextGame", Inst)!.SetValue(simFarmer, 999u);
		Random dayRng = new(seed * 811);
		double[] mainMin = [0, 0], sideMin = [0, 0];   // [no cards, cards]
		int cardDaySittings = 0, farmSittings = 0, longest = 0, didntStart = 0, overDay = 0, plainDays = 0, noSideDays = 0, runs = 0, runSittings = 0;
		GamerFarm.Log.Suppressed = true;

		for (int day = 0; day < days; day++) {
			int cards = day / 30 % 2;
			typeof(GamerFarm.Core.Bot).GetProperty("CardsRemaining")!.SetValue(simBot, cards == 1 ? 50 : 0);
			object plan = rollMix.Invoke(null, [simCfg, new DateTime(2026, 3, 2).AddDays(day), centre, true, DateTime.MinValue, dayRng])!;
			int P(string n) => (int) plan.GetType().GetProperty(n)!.GetValue(plan)!;
			int target = P("Target");

			if (target == 0) {
				continue;
			}

			// No plan in force: nothing is saved (writing the day to disk after every sitting was most of the time years of
			// sittings took), and with no bedtime nothing is cut short by one - which is the point here.
			Set(sim, "_dayStamp", -1);
			Set(sim, "_stayUpUntil", DateTime.MinValue);
			Set(sim, "_targetMinutes", target);
			Set(sim, "_mainSharePct", P("MainSharePct"));
			Set(sim, "_otherBudget", P("OtherBudget"));
			Set(sim, "_playedMinutesToday", 0);
			Set(sim, "_otherPlayed", 0);
			Set(sim, "_farmPlayed", 0);
			Set(sim, "_firstSessionOfDay", true);
			Set(sim, "_lastGame", 0u);
			Set(sim, "_switchingTo", 0u);
			int run = 0;
			double sideToday = 0;

			while (HGet<int>(sim, "_playedMinutesToday") < target) {
				Set(sim, "_phase", GamerFarm.Modules.HumanMode.Phase.Off);
				HCall(sim, "StartSession");

				if ((GamerFarm.Modules.HumanMode.Phase) HF("_phase").GetValue(sim)! != GamerFarm.Modules.HumanMode.Phase.Playing) {
					didntStart++;

					break;
				}

				uint game = HGet<uint>(sim, "_game");
				int m = (int) Math.Round((HGet<DateTime>(sim, "_sessionEnds") - HGet<DateTime>(sim, "_sessionStarted")).TotalMinutes);
				bool farming = HGet<bool>(sim, "_farmSitting");
				cardDaySittings += cards;
				farmSittings += farming ? 1 : 0;
				longest = Math.Max(longest, m);

				// Banked by the real banking, as the day's ticks would.
				Set(sim, "_bankedForLogon", simLogon);
				Set(sim, "_bankedTo", DateTime.UtcNow.AddMinutes(-m));
				Set(sim, "_lastBankAt", DateTime.UtcNow.AddSeconds(-10));
				HCall(sim, "BankSession");

				if (farming) {
					continue;
				}

				// Main-game sittings in a row, counted on the days without cards.
				if (game == 730) {
					mainMin[cards] += m;
					run += 1 - cards;
				} else {
					sideMin[cards] += m;
					sideToday += m;
					runSittings += run;
					runs += run > 0 ? 1 : 0;
					run = 0;
				}
			}

			runSittings += run;
			runs += run > 0 ? 1 : 0;
			overDay += HGet<int>(sim, "_playedMinutesToday") > target + 15 ? 1 : 0;

			if (cards == 0) {
				plainDays++;
				noSideDays += sideToday == 0 ? 1 : 0;
			}
		}

		GamerFarm.Log.Suppressed = false;
		GamerFarm.Modules.HumanDay.Forget(simName);
		simBot.DisposeAsync().AsTask().GetAwaiter().GetResult();

		return (mainMin[0] / (mainMin[0] + sideMin[0]), mainMin[1] / (mainMin[1] + sideMin[1]), (double) farmSittings / Math.Max(1, cardDaySittings), cardDaySittings,
			didntStart, longest, overDay, (double) noSideDays / Math.Max(1, plainDays), (double) runSittings / Math.Max(1, runs));
	}

	// The main game's share, over a long run, within half a point of what it's set to - whatever the settings look like.
	// Forty thousand days each: the days are lumpy (a handful of sittings, each a big piece of the day), so a shorter
	// run wanders by more than the half point being checked.
	(string Name, string Weights, int Centre, Action<GamerFarm.Config.BotConfig> Tweak)[] mixes = [
		("70/20/10, the defaults", "730:70, 440:20, 550:10", 70, static _ => { }),
		("50/30/20", "730:50, 440:30, 550:20", 50, static _ => { }),
		("85/15", "730:85, 440:15", 85, static _ => { }),
		("70/30, short sittings (20-60m)", "730:70, 440:30", 70, static c => { c.SessionMinMinutes = 20; c.SessionMaxMinutes = 60; }),
		("60/25/15, long sittings (45-240m) on short days", "730:60, 440:25, 550:15", 60, static c => { c.SessionMinMinutes = 45; c.SessionMaxMinutes = 240; c.WeekdayHours = 3; c.WeekendHours = 5; }),
	];

	foreach ((string mixName, string mixWeights, int centre, Action<GamerFarm.Config.BotConfig> tweak) in mixes) {
		var s = Simulate(mixWeights, centre, tweak, 40_000, 5);
		double want = centre / 100.0;

		if (mixName.EndsWith("the defaults", StringComparison.Ordinal)) {
			Check("simulated sittings: every one starts, none longer than 'longest sitting' (150m)", (s.DidntStart == 0) && (s.Longest <= 150), $"{s.DidntStart} didn't start, longest {s.Longest}m");
			Check("simulated sittings: a day never runs more than a few minutes past its hours", s.OverDay == 0, $"{s.OverDay} days over");
			Check("simulated sittings: about 40% of the sittings farm cards on a card day (CardSittingsPct)", Math.Abs(s.Farm - 0.40) < 0.03, $"{s.Farm:P1} of {s.CardSittings}");
		}

		Check($"simulated sittings, {mixName}: the main game's share is within half a point of its {centre}%", Math.Abs(s.Plain - want) < 0.005,
			$"{s.Plain:P2}, {s.NoSideDays:P1} of the days with no side game, main-game sittings {s.MainRun:0.00} in a row");
		Check($"simulated sittings, {mixName}: ...on days cards farm in some sittings too", Math.Abs(s.Card - want) < 0.005, $"{s.Card:P2}");
	}

	// The 'new' account's own setup: Counter-Strike 2 at 75 and nothing else written down, the achievement hunt's game
	// joining at "hunt game's weight" 25, sittings of 45-120 minutes. Every pick used to be rolled as if nothing had happened
	// yet that day, so a day could wander a long way from its share: on 5 October it played five side-game sittings in a row
	// (4h44m: Destiny 2 twice, Metro 2033 Redux, Portal twice) and no Counter-Strike 2 at all, on a day planned at 68%. On
	// this harness, before the fix: about one mixed day in two hundred opened with five side-game sittings, one in twenty-five
	// played under 40% main, one in four put half as much again on the side games as planned or more (the allowance was three
	// times their share), and a day was 13.7 points off its plan on average. Ten simulated years through the real picker and
	// banking, the hunt's game as the one side game, and the day's leftover carried into the next as the morning's roll does.
	(double Main, double MeanOff, int ZeroMain, int UnderForty, int FiveSideFirst, int OverCap, int Mixed, double WeekLo, double WeekHi, double DayLo, double DayHi)
		HuntYears(int pureMainPct, int days, int seed) {
		string huntName = "harness-hunt-" + Guid.NewGuid().ToString("N")[..6];
		var huntCfg = new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:75", PureMainDayChancePct = pureMainPct,
			SessionMinMinutes = 45, SessionMaxMinutes = 120, AchievementBoost = 2, BoostWeight = 25, BoostGamesInRotation = 5 };
		var huntBot = new GamerFarm.Core.Bot(huntName, huntCfg);
		var huntMode = new GamerFarm.Modules.HumanMode(huntBot);
		huntBot.AddModule(huntMode);
		var hunter = new GamerFarm.Modules.AchievementBoost(huntBot);
		typeof(GamerFarm.Modules.AchievementBoost).GetProperty("HuntTarget")!.SetValue(hunter, 286690u);   // Metro 2033 Redux
		huntBot.AddModule(hunter);
		HF("_rng").SetValue(huntMode, new Random(seed));
		DateTime huntLogon = DateTime.UtcNow.AddHours(-1);
		typeof(GamerFarm.Core.Bot).GetProperty("OnlineSince")!.SetValue(huntBot, huntLogon);
		Random dayDice = new(seed * 7);
		double allMain = 0, allSide = 0, weekMain = 0, weekSide = 0, off = 0;
		int zeroMain = 0, underForty = 0, fiveSideFirst = 0, overCap = 0, mixed = 0;
		List<double> weeks = [], dayShares = [];
		GamerFarm.Log.Suppressed = true;

		for (int day = 0; day < days; day++) {
			object plan = rollMix.Invoke(null, [huntCfg, new DateTime(2026, 3, 2).AddDays(day), 75, true, DateTime.MinValue, dayDice])!;
			int P(string n) => (int) plan.GetType().GetProperty(n)!.GetValue(plan)!;
			int target = P("Target"), share = P("MainSharePct"), budget = P("OtherBudget");

			if (target > 0) {
				// The morning's roll: yesterday's leftover, an hour of it at most and halved on a main-game-only day (RollFor,
				// CarryIn), and the day's plan.
				double carried = (double) ht.GetMethod("CarryIn", Stat)!.Invoke(null, [HGet<double>(huntMode, "_sideAhead"), true, target, budget])!;
				Set(huntMode, "_sideAhead", carried);
				Set(huntMode, "_dayStamp", -1);
				Set(huntMode, "_stayUpUntil", DateTime.MinValue);
				Set(huntMode, "_targetMinutes", target);
				Set(huntMode, "_mainSharePct", share);
				Set(huntMode, "_otherBudget", budget);
				Set(huntMode, "_playedMinutesToday", 0);
				Set(huntMode, "_otherPlayed", 0);
				Set(huntMode, "_farmPlayed", 0);
				Set(huntMode, "_firstSessionOfDay", true);
				Set(huntMode, "_lastGame", 0u);
				Set(huntMode, "_switchingTo", 0u);
				double main = 0, side = 0;
				int sittings = 0;
				bool sideOnly = true;

				while (HGet<int>(huntMode, "_playedMinutesToday") < target) {
					Set(huntMode, "_phase", GamerFarm.Modules.HumanMode.Phase.Off);
					HCall(huntMode, "StartSession");
					uint game = HGet<uint>(huntMode, "_game");
					int m = (int) Math.Round((HGet<DateTime>(huntMode, "_sessionEnds") - HGet<DateTime>(huntMode, "_sessionStarted")).TotalMinutes);
					Set(huntMode, "_bankedForLogon", huntLogon);
					Set(huntMode, "_bankedTo", DateTime.UtcNow.AddMinutes(-m));
					Set(huntMode, "_lastBankAt", DateTime.UtcNow.AddSeconds(-10));
					HCall(huntMode, "BankSession");
					main += game == 730 ? m : 0;
					side += game == 730 ? 0 : m;
					sideOnly &= game != 730;
					fiveSideFirst += (++sittings == 5) && sideOnly ? 1 : 0;
				}

				allMain += main;
				allSide += side;
				weekMain += main;
				weekSide += side;

				if (budget > 0) {
					double dayShare = main / (main + side);
					mixed++;
					dayShares.Add(dayShare);
					off += Math.Abs((dayShare * 100) - share);
					zeroMain += main == 0 ? 1 : 0;
					underForty += dayShare < 0.40 ? 1 : 0;
					// The allowance holds: half as much again as the side games' share, plus what yesterday left them short
					// of - a quarter-hour over at most, the shortest a side game's last sitting is cut to.
					overCap += side > budget + Math.Max(0, -carried) + 15 ? 1 : 0;
				}
			}

			if (day % 7 == 6) {
				weeks.Add(weekMain / Math.Max(1, weekMain + weekSide));
				weekMain = weekSide = 0;
			}
		}

		GamerFarm.Log.Suppressed = false;
		GamerFarm.Modules.HumanDay.Forget(huntName);
		huntBot.DisposeAsync().AsTask().GetAwaiter().GetResult();
		dayShares.Sort();

		return (allMain / (allMain + allSide), off / Math.Max(1, mixed), zeroMain, underForty, fiveSideFirst, overCap, mixed, weeks.Min(), weeks.Max(),
			dayShares[dayShares.Count / 20], dayShares[dayShares.Count * 19 / 20]);
	}

	var hy = HuntYears(0, 3650, 21);
	string hyDetail = $"{hy.Main:P2} main over {hy.Mixed} mixed days, a day {hy.MeanOff:0.0} points off its plan on average, days {hy.DayLo:P0}-{hy.DayHi:P0} (5th-95th), weeks {hy.WeekLo:P0}-{hy.WeekHi:P0}";
	Check("hunt as the one side game (730:75 + hunt at 25, 45-120m): over ten simulated years Counter-Strike 2 gets its 75%, within 2 points", Math.Abs(hy.Main - 0.75) < 0.02, hyDetail);
	Check("hunt as the one side game: no mixed day without Counter-Strike 2, none under 40% of it", (hy.ZeroMain == 0) && (hy.UnderForty == 0), $"{hy.ZeroMain} with none, {hy.UnderForty} under 40%");
	Check("hunt as the one side game: five side-game sittings to open a day at most one day in a thousand (was one in two hundred)", hy.FiveSideFirst <= hy.Mixed / 1000, $"{hy.FiveSideFirst} of {hy.Mixed}");
	Check("hunt as the one side game: a day lands near its own plan - under 8 points off on average (was 13.7)", hy.MeanOff < 8, hyDetail);
	Check("hunt as the one side game: ...and still varies - a day's share spreads over 10 points and more (5th-95th)", hy.DayHi - hy.DayLo >= 0.10, hyDetail);
	Check("hunt as the one side game: every week within 10 points of 75%", (hy.WeekLo >= 0.65) && (hy.WeekHi <= 0.85), hyDetail);
	Check("hunt as the one side game: the side allowance holds - never more than 1.5x the side games' share (plus yesterday's shortfall) and a quarter-hour",
		hy.OverCap == 0, $"{hy.OverCap} days over");
	var hyPure = HuntYears(25, 3650, 22);
	Check("hunt as the one side game, a day in four main-game-only: 81.25% main (25% x 100 + 75% x 75), within 2 points", Math.Abs(hyPure.Main - 0.8125) < 0.02,
		$"{hyPure.Main:P2}, no mixed day without Counter-Strike 2: {hyPure.ZeroMain == 0}");

	// The steering, on its own: nothing to even out leaves the odds alone; a lead on the side games lowers them, a shortfall
	// raises them, more the less of the day is left; and they stay odds.
	double SideOdds(double side, double ahead, double left) => (double) ht.GetMethod("SideOddsNow", Stat)!.Invoke(null, [side, ahead, 0.32, 77.0, 55.0, left])!;
	Check("steering: nothing ahead or behind - the odds as rolled", Math.Abs(SideOdds(0.40, 0, 300) - 0.40) < 1e-9);
	Check("steering: side games ahead - fewer side-game sittings, more so late in the day",
		(SideOdds(0.40, 36, 334) < 0.40) && (SideOdds(0.40, 80, 269) < SideOdds(0.40, 36, 334)) && (SideOdds(0.40, 36, 60) < SideOdds(0.40, 36, 334)),
		$"{SideOdds(0.40, 36, 334):P0} after one Destiny 2 sitting, {SideOdds(0.40, 80, 269):P0} after two");
	Check("steering: side games behind - more side-game sittings", SideOdds(0.40, -60, 300) > 0.40, $"{SideOdds(0.40, -60, 300):P0}");
	Check("steering: always odds (0 to 1), however far out", (SideOdds(0.40, 5_000, 30) == 0) && (SideOdds(0.40, -5_000, 30) == 1));

	// What's left over at bedtime goes into the next day - an hour of it at most - and survives a restart.
	{
		string carryName = "harness-carry-" + Guid.NewGuid().ToString("N")[..6];
		var carryBot = new GamerFarm.Core.Bot(carryName, new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:75, 440:25", PureMainDayChancePct = 0 });
		var carryMode = new GamerFarm.Modules.HumanMode(carryBot);
		carryBot.AddModule(carryMode);
		DateTime yesterday = DateTime.Today.AddDays(-1);
		GamerFarm.Log.Suppressed = true;
		new GamerFarm.Modules.HumanDay { DayOfYear = yesterday.DayOfYear, Year = yesterday.Year, TargetMinutes = 300, PlayedMinutes = 300, SideAhead = 200 }.Save(carryName);
		HCall(carryMode, "RollFor", DateTime.Today, DateTime.MinValue, null);
		double carriedIn = HGet<double>(carryMode, "_sideAhead");
		new GamerFarm.Modules.HumanDay { DayOfYear = yesterday.DayOfYear, Year = yesterday.Year, TargetMinutes = 300, PlayedMinutes = 300, SideAhead = -25 }.Save(carryName);
		HCall(carryMode, "RollFor", DateTime.Today, DateTime.MinValue, null);
		double behindIn = HGet<double>(carryMode, "_sideAhead");
		double savedNow = GamerFarm.Modules.HumanDay.Load(carryName, DateTime.Today)?.SideAhead ?? double.NaN;
		GamerFarm.Modules.HumanDay.Forget(carryName);
		HCall(carryMode, "RollFor", DateTime.Today, DateTime.MinValue, null);
		double afterGap = HGet<double>(carryMode, "_sideAhead");
		GamerFarm.Log.Suppressed = false;
		GamerFarm.Modules.HumanDay.Forget(carryName);
		carryBot.DisposeAsync().AsTask().GetAwaiter().GetResult();
		Check("carry: yesterday's lead on the side games comes into today, an hour of it at most", carriedIn == 60, $"{carriedIn}");
		Check("carry: a shortfall comes in too, and is saved with today's plan for a restart", (behindIn == -25) && (savedNow == -25), $"{behindIn}, saved {savedNow}");
		Check("carry: after a day it didn't run at all, it starts afresh", afterGap == 0, $"{afterGap}");
	}

	// The carry through a reroll, with no side games, and on main-game-only days.
	{
		DateTime yesterday = DateTime.Today.AddDays(-1);
		DateTime simLogon = DateTime.UtcNow.AddHours(-1);
		double CarryIn(double before, bool hasSides, int target, int budget) => (double) ht.GetMethod("CarryIn", Stat)!.Invoke(null, [before, hasSides, target, budget])!;
		(GamerFarm.Core.Bot Bot, GamerFarm.Modules.HumanMode Mode) Make(string prefix, string weights) {
			var b = new GamerFarm.Core.Bot(prefix + Guid.NewGuid().ToString("N")[..6],
				new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = weights, PureMainDayChancePct = 0, DayOffChancePct = 0 });
			var m = new GamerFarm.Modules.HumanMode(b);
			b.AddModule(m);
			typeof(GamerFarm.Core.Bot).GetProperty("OnlineSince")!.SetValue(b, simLogon);

			return (b, m);
		}
		// A sitting of `minutes` on `game`, banked by the real banking.
		void Sit(GamerFarm.Modules.HumanMode m, uint game, int minutes) {
			Set(m, "_phase", GamerFarm.Modules.HumanMode.Phase.Playing);
			Set(m, "_game", game);
			Set(m, "_farmSitting", false);
			Set(m, "_bankedForLogon", simLogon);
			Set(m, "_bankedTo", DateTime.UtcNow.AddMinutes(-minutes));
			Set(m, "_lastBankAt", DateTime.UtcNow.AddSeconds(-10));
			HCall(m, "BankSession");
			Set(m, "_phase", GamerFarm.Modules.HumanMode.Phase.Off);
			Set(m, "_game", 0u);
		}
		GamerFarm.Log.Suppressed = true;

		// 'human reroll' throws today's saved plan away - the very file the new plan read its carry from.
		var (rrBot, rrMode) = Make("harness-reroll-", "730:75, 440:25");
		new GamerFarm.Modules.HumanDay { DayOfYear = yesterday.DayOfYear, Year = yesterday.Year, TargetMinutes = 300, PlayedMinutes = 300, SideAhead = -40 }.Save(rrBot.Name);
		HCall(rrMode, "RollFor", DateTime.Today, DateTime.MinValue, null);
		double rrMorning = HGet<double>(rrMode, "_sideAhead");
		rrMode.RerollToday();
		double rrAfter = HGet<double>(rrMode, "_sideAhead");
		double rrSaved = GamerFarm.Modules.HumanDay.Load(rrBot.Name, DateTime.Today)?.SideAhead ?? double.NaN;
		Set(rrMode, "_sideAhead", 95.0);   // a side-heavy morning, then a reroll: what it's ahead by comes along, an hour of it
		rrMode.RerollToday();
		double rrAhead = HGet<double>(rrMode, "_sideAhead");
		GamerFarm.Modules.HumanDay.Forget(rrBot.Name);
		rrBot.DisposeAsync().AsTask().GetAwaiter().GetResult();
		Check("carry: 'human reroll' keeps what the side games are behind (it read it from the plan it had just thrown away, and lost it)",
			(rrMorning == -40) && (rrAfter == -40) && (rrSaved == -40), $"{rrMorning} this morning, {rrAfter} after the reroll, saved {rrSaved}");
		Check("carry: ...and what they're ahead by, an hour of it at most", rrAhead == 60, $"{rrAhead}");

		// The main game alone: nothing to make up toward, so nothing comes in - and a friend's game or a new game's sittings
		// don't push it up either. On one game it was pinned at +60 for good.
		var (oneBot, oneMode) = Make("harness-onegame-", "730:100");
		new GamerFarm.Modules.HumanDay { DayOfYear = yesterday.AddDays(-1).DayOfYear, Year = yesterday.AddDays(-1).Year, TargetMinutes = 300, PlayedMinutes = 300, SideAhead = -60 }
			.Save(oneBot.Name);
		HCall(oneMode, "RollFor", yesterday, DateTime.MinValue, null);
		double oneIn = HGet<double>(oneMode, "_sideAhead");
		Sit(oneMode, 620, 90);    // a friend's game
		Sit(oneMode, 400, 75);    // a new game being tried out
		Sit(oneMode, 730, 120);
		double oneDay = HGet<double>(oneMode, "_sideAhead");
		int oneOther = HGet<int>(oneMode, "_otherPlayed");
		HCall(oneMode, "RollFor", DateTime.Today, DateTime.MinValue, null);
		double oneNext = HGet<double>(oneMode, "_sideAhead");
		GamerFarm.Modules.HumanDay.Forget(oneBot.Name);
		oneBot.DisposeAsync().AsTask().GetAwaiter().GetResult();
		Check("carry: the main game alone starts each day at nothing, whatever was left over", oneIn == 0, $"{oneIn}");
		Check("carry: the main game alone - a friend's game and a new game's sittings don't pin it at +60 (still counted as played on others)",
			(oneDay == 0) && (oneNext == 0) && (oneOther == 165), $"{oneDay} after the day, {oneNext} the next morning, {oneOther}m on others");

		// The side games taken out with them an hour behind, then put back a few days later: nothing frozen is paid back.
		var (cutBot, cutMode) = Make("harness-sidesout-", "730:75, 440:25");
		HCall(cutMode, "RollFor", DateTime.Today.AddDays(-3), DateTime.MinValue, null);
		Set(cutMode, "_sideAhead", -200.0);
		Sit(cutMode, 730, 10);
		cutBot.Cfg.GameWeights = "730:100";
		List<double> cutDays = [];

		for (int d = 2; d >= 0; d--) {
			if (d == 0) {
				cutBot.Cfg.GameWeights = "730:75, 440:25";
			}

			HCall(cutMode, "RollFor", DateTime.Today.AddDays(-d), DateTime.MinValue, null);
			cutDays.Add(HGet<double>(cutMode, "_sideAhead"));
			Sit(cutMode, 730, 60);
		}

		GamerFarm.Modules.HumanDay.Forget(cutBot.Name);
		cutBot.DisposeAsync().AsTask().GetAwaiter().GetResult();
		Check("carry: side games taken out an hour behind - it doesn't sit at -60 for weeks and get paid back when they return",
			cutDays.All(static c => c == 0), string.Join(", ", cutDays));

		// A main-game-only day in a mixed setup: half of it each such day, rather than the same lead carried on unchanged.
		Check("carry: a main-game-only day halves it; a mixed day, a day off and the hour cap as before; no side games, nothing",
			(CarryIn(-60, true, 300, 0) == -30) && (CarryIn(-30, true, 300, 0) == -15) && (CarryIn(-60, true, 300, 150) == -60) && (CarryIn(-60, true, 0, 0) == -60)
			&& (CarryIn(200, true, 300, 150) == 60) && (CarryIn(200, false, 300, 0) == 0) && (CarryIn(-200, false, 300, 0) == 0));

		// A plan saved by 1.7.0 or older (no SideAhead), read back after an update in the middle of the day: 4h44m on the side
		// games against about 2h03m planned. It read as nothing ahead with the old allowance of three times their share, and
		// went on picking side games for the rest of the day.
		var (oldBot, oldMode) = Make("harness-oldplan-", "730:70, 440:30");
		DateTime n = DateTime.Now;
		Directory.CreateDirectory(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state"));
		File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", $"human-{oldBot.Name}.json"),
			$"{{\"DayOfYear\":{n.DayOfYear},\"Year\":{n.Year},\"TargetMinutes\":600,\"PlayedMinutes\":400,\"MainSharePct\":70,\"OtherBudget\":540,\"OtherPlayed\":284,"
			+ "\"FarmPlayed\":0,\"WakeMinuteOfDay\":0,\"BedHour\":23,\"BedMinute\":59,\"BedIsTomorrow\":false}");
		GamerFarm.Modules.HumanDay oldDay = GamerFarm.Modules.HumanDay.Load(oldBot.Name, n)!;
		HCall(oldMode, "Restore", oldDay);
		double oldAhead = HGet<double>(oldMode, "_sideAhead");
		int oldBudget = HGet<int>(oldMode, "_otherBudget");
		int SidePicks(GamerFarm.Modules.HumanMode m) {
			Set(m, "_dayStamp", -1);   // nothing saved, and no bedtime to cut a sitting short
			Set(m, "_stayUpUntil", DateTime.MinValue);
			HF("_rng").SetValue(m, new Random(9));
			int side = 0;

			for (int i = 0; i < 200; i++) {
				Set(m, "_phase", GamerFarm.Modules.HumanMode.Phase.Off);
				Set(m, "_lastGame", 0u);
				Set(m, "_firstSessionOfDay", false);
				HCall(m, "StartSession");
				side += HGet<uint>(m, "_game") is not (0 or 730) ? 1 : 0;
			}

			return side;
		}
		int oldSide = SidePicks(oldMode);
		// The same day as 1.7.0 left it, for comparison.
		HCall(oldMode, "Restore", oldDay);
		Set(oldMode, "_sideAhead", 0.0);
		Set(oldMode, "_otherBudget", 540);
		int asBefore = SidePicks(oldMode);
		GamerFarm.Modules.HumanDay.Forget(oldBot.Name);
		oldBot.DisposeAsync().AsTask().GetAwaiter().GetResult();
		GamerFarm.Log.Suppressed = false;
		Check("carry: a 1.7.0 plan read back mid-day works out how far ahead the side games are (284 - 30% of 400 = 164) and cuts the allowance to 1.5x (270)",
			(Math.Abs(oldAhead - 164) < 1e-9) && (oldBudget == 270) && (oldDay.SideAhead == null), $"{oldAhead} ahead, allowance {oldBudget}");
		Check("carry: ...and steers - no more side games that day (read as 1.7.0 left it, they kept coming)", (oldSide == 0) && (asBefore > 20),
			$"{oldSide} of 200 picks on a side game, {asBefore} as before");
	}

	// What the pick's sums are built on: the average sitting worked out from the ranges is what the real roll gives - the
	// day's short first sitting, the last one cut to what's left of the day, and a side game near the end of its allowance.
	string lenName = "harness-len-" + Guid.NewGuid().ToString("N")[..6];
	var lenBot = new GamerFarm.Core.Bot(lenName, new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:70, 440:30" });
	var lenHuman = new GamerFarm.Modules.HumanMode(lenBot);
	lenBot.AddModule(lenHuman);
	HF("_rng").SetValue(lenHuman, new Random(3));
	Set(lenHuman, "_dayStamp", -1);
	Set(lenHuman, "_stayUpUntil", DateTime.MinValue);
	int lenOff = 0;
	string lenWorst = "";

	foreach ((bool first, int remaining, int sideLeft) in new[] { (false, 10_000, 0), (true, 10_000, 0), (false, 70, 0), (false, 20, 0), (false, 10_000, 40), (true, 55, 25) }) {
		Set(lenHuman, "_firstSessionOfDay", first);
		Set(lenHuman, "_targetMinutes", 20_000);
		Set(lenHuman, "_playedMinutesToday", 20_000 - remaining);
		Set(lenHuman, "_otherBudget", sideLeft > 0 ? sideLeft : 1_000_000);
		Set(lenHuman, "_farmPlayed", 0);
		Set(lenHuman, "_otherPlayed", 0);

		foreach (bool main in new[] { true, false }) {
			double rolled = 0;

			for (int i = 0; i < 40_000; i++) {
				rolled += (int) HCall(lenHuman, "SessionLength", main ? 730u : 440u, 730u)!;
			}

			rolled /= 40_000;
			double worked = (double) ht.GetMethod("MeanLength", Stat)!.Invoke(null, [main, 30, 150, sideLeft > 0 ? sideLeft : 0, -1,
				first ? (int) ht.GetMethod("FirstSittingCap", Stat)!.Invoke(null, [30, 150])! : 0, remaining, 0])!;

			if (Math.Abs(rolled - worked) > 0.5) {
				lenOff++;
				lenWorst = $"{(main ? "main" : "side")} first={first} left={remaining} side left={sideLeft}: rolled {rolled:0.0}m, worked out {worked:0.0}m";
			}
		}
	}

	Check("the pick's sums: the average sitting worked out from the ranges is what the roll really gives, every limit included", lenOff == 0, lenWorst);

	// Carrying on never keeps it on the main game: after a main-game sitting the next is the main game exactly as often as
	// after a side game, or with nothing before it - it's which side game that carries on.
	Set(lenHuman, "_firstSessionOfDay", false);
	Set(lenHuman, "_targetMinutes", 1_000_000);
	Set(lenHuman, "_playedMinutesToday", 0);
	Set(lenHuman, "_otherBudget", 1_000_000);
	Set(lenHuman, "_mainSharePct", 70);
	lenBot.Cfg.GameWeights = "730:70, 440:20, 550:10";
	const int CarryPicks = 40_000;
	int[] mainAfter = new int[3];
	int again440 = 0, sides440 = 0, again550 = 0, sides550 = 0;
	uint[] lastOnes = [0, 730, 440];

	for (int which = 0; which < 3; which++) {
		for (int i = 0; i < CarryPicks; i++) {
			Set(lenHuman, "_lastGame", lastOnes[which]);
			uint picked = (uint) HCall(lenHuman, "PickGame")!;
			mainAfter[which] += picked == 730 ? 1 : 0;

			if ((which == 2) && (picked != 730)) {
				sides440++;
				again440 += picked == 440 ? 1 : 0;
			}
		}
	}

	for (int i = 0; i < CarryPicks; i++) {
		Set(lenHuman, "_lastGame", 550u);
		uint picked = (uint) HCall(lenHuman, "PickGame")!;

		if (picked != 730) {
			sides550++;
			again550 += picked == 550 ? 1 : 0;
		}
	}

	double[] mainOdds = [.. mainAfter.Select(static n => (double) n / CarryPicks)];
	Check("carry on: after a main-game sitting the main game comes round no more often than after a side game, or a fresh start",
		(Math.Abs(mainOdds[1] - mainOdds[0]) < 0.012) && (Math.Abs(mainOdds[1] - mainOdds[2]) < 0.012), $"{mainOdds[0]:P1} fresh, {mainOdds[1]:P1} after main, {mainOdds[2]:P1} after a side game");

	// 440 is two thirds of the side games by weight and 550 a third: 40% carry on, the rest by weight.
	double keep440 = (double) again440 / sides440, keep550 = (double) again550 / sides550;
	Check("carry on: a side-game sitting straight after one is the same side game again about 40% more often than a fresh pick",
		(Math.Abs(keep440 - (0.4 + (0.6 * 2 / 3))) < 0.015) && (Math.Abs(keep550 - (0.4 + (0.6 / 3))) < 0.015), $"440 again {keep440:P1}, 550 again {keep550:P1}");
	GamerFarm.Modules.HumanDay.Forget(lenName);
	await lenBot.DisposeAsync();
}
}
