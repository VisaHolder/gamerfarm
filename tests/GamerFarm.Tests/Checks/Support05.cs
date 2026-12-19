using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>One account's trade loop in the add-on checks, against a pretend Steam: what it sent, what it confirmed, what Steam lists.</summary>
sealed record AddonRig(GamerFarm.Modules.Trading Trading, GamerFarm.Core.Bot Bot, List<string> Posts, List<ulong> Confirms, List<GamerFarm.Core.TradeOffers.Offer> Live);

/// <summary>What the pretend trade judges below answer, and how often they were asked.</summary>
static class TJ {
	public static Func<GamerFarm.Plugins.PluginTradeOffer, CancellationToken, Task<GamerFarm.Plugins.PluginTradeAnswer>> A = Leave, B = Leave;
	public static int AskedA, AskedB;

	/// <summary>What a blocking judge waits on - let go at the end, so no thread is left blocked.</summary>
	public static readonly ManualResetEventSlim Gate = new(false);

	public static Task<GamerFarm.Plugins.PluginTradeAnswer> Leave(GamerFarm.Plugins.PluginTradeOffer o, CancellationToken ct) => Task.FromResult(GamerFarm.Plugins.PluginTradeAnswer.Leave());

	public static void Reset() {
		A = Leave;
		B = Leave;
		AskedA = 0;
		AskedB = 0;
	}
}

sealed class TJudgeA : GamerFarm.Plugins.IGamerPlugin {
	public string Name => "tj-a";
	public string Version => "1.0";

	public Task OnLoadAsync(GamerFarm.Plugins.IPluginHost host, CancellationToken ct) {
		host.AddTradeJudge((o, t) => {
			Interlocked.Increment(ref TJ.AskedA);
			return TJ.A(o, t);
		});
		return Task.CompletedTask;
	}
}

sealed class TJudgeB : GamerFarm.Plugins.IGamerPlugin {
	public string Name => "tj-b";
	public string Version => "1.0";

	public Task OnLoadAsync(GamerFarm.Plugins.IPluginHost host, CancellationToken ct) {
		host.AddTradeJudge((o, t) => {
			Interlocked.Increment(ref TJ.AskedB);
			return TJ.B(o, t);
		});
		return Task.CompletedTask;
	}
}

/// <summary>
/// 1.9.2: farm.gamer.mom - the dashboard served from that website, talking to this app on 127.0.0.1 (Web/FarmWeb.cs,
/// Web/WebHostFarm.cs). A real dashboard on a free port, with no accounts signed in to Steam; nothing reaches the network
/// but this PC's loopback. What's checked: the CORS answers for that one origin, every other origin as before, the switch
/// off changing nothing, pairing, and the gate - every route and every command sorted, and what's refused refused.
/// </summary>
static class FarmWebChecks {
	sealed record Answer(System.Net.HttpStatusCode Code, string Body, Dictionary<string, string> Headers) {
		public string H(string name) => Headers.TryGetValue(name, out string? v) ? v : "";
		public System.Text.Json.Nodes.JsonNode? Json { get { try { return System.Text.Json.Nodes.JsonNode.Parse(Body); } catch { return null; } } }
	}

	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");
		const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
		const string Farm = GamerFarm.Web.FarmWeb.SiteOrigin;

		// ── the lists themselves: every command and every setting sorted ──
		var policy = GamerFarm.Web.FarmWeb.Commands;
		string[] names = [.. GamerFarm.Commands.All.Select(static c => c.Name)];
		Check("farm.gamer.mom: every command in Commands.All is in the farm list - allowed, allowed in part, or refused",
			names.All(n => policy.ContainsKey(n)), string.Join(", ", names.Where(n => !policy.ContainsKey(n))));
		Check("farm.gamer.mom: ...and the farm list names no command that doesn't exist", policy.Keys.All(k => names.Contains(k, StringComparer.OrdinalIgnoreCase)),
			string.Join(", ", policy.Keys.Where(k => !names.Contains(k, StringComparer.OrdinalIgnoreCase))));
		// 'set' is marked never too, but is judged by the setting it changes (below): bare, it only answers with its usage.
		Check("farm.gamer.mom: a command marked never is refused bare and with words after it",
			policy.Where(static kv => (kv.Value == null) && (kv.Key != "set")).All(kv => !GamerFarm.Web.FarmWeb.CommandAllowed(null, kv.Key) && !GamerFarm.Web.FarmWeb.CommandAllowed(null, kv.Key + " main 1")),
			string.Join(", ", policy.Where(static kv => (kv.Value == null) && (kv.Key != "set")).Where(kv => GamerFarm.Web.FarmWeb.CommandAllowed(null, kv.Key)).Select(static kv => kv.Key)));
		Check("farm.gamer.mom: a plugin's command, or a word that's no command, is refused (deny by default)",
			!GamerFarm.Web.FarmWeb.CommandAllowed(null, "rep4rep pause all") && !GamerFarm.Web.FarmWeb.CommandAllowed(null, "r4r clear all")
			&& !GamerFarm.Web.FarmWeb.CommandAllowed(null, "frobnicate") && !GamerFarm.Web.FarmWeb.CommandAllowed(null, "unlock"));

		string[] refused = [
			"confirm main 1", "confirm main all", "deny main 1", "/confirm main 1", "!deny main all", "2fa", "2fa main", "guard main",
			"trade accept main 1", "trade decline main all", "trade cancel main all", "send main", "send main to alt", "loot main",
			"swaps on main", "spare do main", "gems do main", "sell main do", "sell main relist 5", "match do", "keys", "keys clear",
			"remove main", "delete main", "add x y", "add x qr human", "scamwatch ok main", "scam ok main",
			"update accept", "update now", "update to 1.9.0", "update file C:\\x.zip", "addons install rep4rep", "addon remove rep4rep",
			"answer 12345", "dashboard unlock", "dashboard anywhere on", "web unlock", "anywhere on", "remote on", "notify link", "steam open main",
			"set WebPassword hunter2hunter2", "set FarmWebAllowed off", "set WebRemoteAccess on", "set WebHost 0.0.0.0", "set WebPort 8000", "set TelegramBotToken x",
			"set DiscordOwnerId 1", "set TelegramChatId 1", "set PluginsEnabled on", "set BackupPassword x", "set BackupFolder \\\\evil\\share", "set WebProxy http://x:1",
			"set WebTrustedProxies 0.0.0.0/0", "set NoSuchSetting 1", "set main", "set main BuyCards on",
			// 1.9.2 review: shutting it down, importing, a file read for keys, words other people see, updates installing by themselves,
			// scam watch made weaker, and the other words the commands read the same as the refused ones
			"exit", "quit", "q", "import asf", "import auto C:\\ASF", "import hourboostr %USERPROFILE%\\Downloads force", "redeem C:\\keys.txt", "redeem main D:/keys.txt", "redeem keys.txt",
			"gamename main free skins at example.com", "name main x", "nickname main x", "spare now main", "gems now main", "anywhere start", "anywhere true", "remote start",
			"addons uninstall rep4rep", "set UpdateMode 2", "set AutoUpdateFromHour 3", "set AutoUpdateWaitHours 1", "set UpdateCheckHours 1", "set ScamWatchTrustedDevices x",
			"set SendScamWarnings off", "set NotifyScam off", "set SendBreakIns off", "copy settings a b yes"];
		Check("farm.gamer.mom: everything that sends items away, signs in, runs code, lifts a scam hold or opens a back door is refused, by any name or prefix",
			refused.All(l => !GamerFarm.Web.FarmWeb.CommandAllowed(null, l)), string.Join(" | ", refused.Where(l => GamerFarm.Web.FarmWeb.CommandAllowed(null, l))));
		string[] allowed = [
			"status", "s", "start main", "stop all", "pause main 30", "resume all", "restart main", "enable main", "disable main", "stuck", "play main 730",
			"persona main online", "grind main 730 2", "human main week", "wake main", "hours main", "rotation main next", "selfcheck", "cards", "drops main next",
			"sets", "addmoney main 100", "match", "sell main", "sell main preview", "booster", "booster all", "booster plan all", "booster open all",
			"booster main 730", "booster open main do", "spare preview all", "spare on main", "spare off main", "gems on main", "craft preview main", "craft now main",
			"buy", "buy preview all", "buy on main", "buy do main", "buy off main", "levelup main 50", "levelup main 50 buy yes", "lvlup main stop",
			"offers", "swaps", "swaps preview main", "swaps off main", "swaps sync", "confirmations", "confirmations main", "achievements main 730",
			"achievements main 730 unlock all", "ach main 730 lock all", "hunt main", "dlc main", "dlc leave main 730", "dlc undo main 730",
			"freegames", "freeitems all", "queue", "events", "redeem AAAAA-BBBBB-CCCCC", "addlicense main 123", "value refresh", "level", "balance", "bans", "health",
			"owns 730", "points", "points spend preview all", "points on main", "points spend main", "points off main", "privacy main public", "scamwatch",
			"config", "config main all", "backup", "backup now", "backup status", "log", "log 50", "stats 48", "report week", "plugins", "tutorial",
			"help trade", "theme dark", "mini on", "clear", "visitors", "visitors signout", "version", "notify", "notify test", "addons", "dashboard", "dashboard cert",
			"anywhere", "anywhere off", "update", "update versions", "update skip", "fairswap main 1", "reload", "screen off", "import", "redeem main AAAAA-BBBBB-CCCCC",
			"copy settings a b", "gamename main", "gamename main off", "name main clear", "nickname main", "set SendScamWarnings on", "steam", "steam all", "steam on main", "steam off main", "/status", "!pause main",
			"set SteamOpenEveryAccount on", "set KeepAwake on", "set Language de", "set GlobalBlacklistedGames 730", "set UpdateReminders off",
			"set NotifyTrades off", "set BackupAuto on"];
		// KeepAwake and the pop-ups are Windows settings: on Linux and Mac they don't exist at all, so 'set' has nothing to allow.
		if (!OperatingSystem.IsWindows()) {
			allowed = [.. allowed.Where(static l => l is not ("set KeepAwake on" or "set NotifyTrades off"))];
		}
		Check("farm.gamer.mom: everything else is allowed - controls, previews, buying and crafting within the limits, backups here",
			allowed.All(l => GamerFarm.Web.FarmWeb.CommandAllowed(null, l)), string.Join(" | ", allowed.Where(l => !GamerFarm.Web.FarmWeb.CommandAllowed(null, l))));

		GamerFarm.Config.SettingDef Bot(string n) => GamerFarm.Config.Settings.FindBot(n)!;
		GamerFarm.Config.SettingDef Global(string n) => GamerFarm.Config.Settings.FindGlobal(n)!;
		GamerFarm.Config.SettingDef Any(string n) => GamerFarm.Config.Settings.Find(n)!;
		string[] money = ["BuyCards", "BuyBooster", "SpareItems", "SpendPoints", "SellSetsForLevels", "CraftBadges", "CraftFoilBadges", "GemsForLevels", "UnlockAchievements",
			"SteamOpenButton", "WatchHealth", "SkipRefundableGames", "Enabled"];
		Check("farm.gamer.mom: the money and item switches go on and off from there (buying stays inside the limits set here)",
			money.All(n => Any(n) is { } d && GamerFarm.Web.FarmWeb.SettingAllowed(d, true) && GamerFarm.Web.FarmWeb.SettingAllowed(d, false)),
			string.Join(", ", money.Where(n => Any(n) is not { } d || !GamerFarm.Web.FarmWeb.SettingAllowed(d, true) || !GamerFarm.Web.FarmWeb.SettingAllowed(d, false))));
		Check("farm.gamer.mom: card swaps only go off from there - they send cards to other people",
			!GamerFarm.Web.FarmWeb.SettingAllowed(Bot("CardSwaps"), true) && GamerFarm.Web.FarmWeb.SettingAllowed(Bot("CardSwaps"), false));
		// 1.9.2 review: scam watch only goes up from there - switched off, a standing hold ends at once (ScamWatch.HoldingTrades).
		string[] guards = ["WatchForScams", "ScamWatchStopTrades", "ScamWatchCancelOffers", "ScamWatchRevokeKey", "ScamWatchApiKey", "ScamWatchDevices",
			"ScamWatchDetails", "ScamWatchSessions", "SendScamWarnings", "NotifyScam", "SendBreakIns"];
		// NotifyScam is the Windows pop-up: on Linux and Mac there's no such setting to switch at all.
		if (!OperatingSystem.IsWindows()) {
			guards = [.. guards.Where(static n => n != "NotifyScam")];
		}
		Check("farm.gamer.mom: scam watch and its warnings only go on from there, never off",
			guards.All(n => Any(n) is { } d && GamerFarm.Web.FarmWeb.SettingAllowed(d, true) && !GamerFarm.Web.FarmWeb.SettingAllowed(d, false) && !GamerFarm.Web.FarmWeb.SettingAllowed(d, null)),
			string.Join(", ", guards.Where(n => Any(n) is not { } d || !GamerFarm.Web.FarmWeb.SettingAllowed(d, true) || GamerFarm.Web.FarmWeb.SettingAllowed(d, false))));
		Check("farm.gamer.mom: ...and the hold is the setting itself - so off from there would have lifted it",
			Src("src/GamerFarm/Modules/ScamWatch.cs").Contains("public bool HoldingTrades => Bot.Cfg.ScamWatchStopTrades && (Hits.Count > 0);", StringComparison.Ordinal));
		string[] published = ["AutoReply", "CustomGameName"];
		Check("farm.gamer.mom: words other people see are only emptied from there - never a new one (a phishing link to every friend)",
			published.All(n => Any(n) is { } d && GamerFarm.Web.FarmWeb.SettingAllowed(d, null, "") && GamerFarm.Web.FarmWeb.SettingAllowed(d, null, "  ")
				&& !GamerFarm.Web.FarmWeb.SettingAllowed(d, null, "free skins at example.com") && !GamerFarm.Web.FarmWeb.SettingAllowed(d, null)),
			string.Join(", ", published.Where(n => Any(n) is not { } d || GamerFarm.Web.FarmWeb.SettingAllowed(d, null, "x"))));
		Check("farm.gamer.mom: ...their on/off switches stay open - on, they show what was typed here",
			GamerFarm.Web.FarmWeb.SettingAllowed(Bot("AutoReplyEnabled"), true) && GamerFarm.Web.FarmWeb.SettingAllowed(Bot("CustomGameNameEnabled"), true));
		// A copy carries values set here: it goes ahead from there only when each change is one allowed from there.
		var copyFrom = new GamerFarm.Config.BotConfig { ScamWatchStopTrades = false, BuyDailyLimit = 999, AutoReply = "hi" };
		var copyTo = new GamerFarm.Config.BotConfig();
		var plainFrom = new GamerFarm.Config.BotConfig { IdleGames = [730], HoursUntilCardDrops = 3 };
		Check("farm.gamer.mom: a copy that would weaken scam watch or bring words others see is refused from there; an everyday one isn't",
			!GamerFarm.Web.FarmWeb.CopyChangesAllowed(GamerFarm.Core.SettingsCopy.Build(copyFrom, copyTo, "to", 0))
			&& GamerFarm.Web.FarmWeb.CopyChangesAllowed(GamerFarm.Core.SettingsCopy.Build(plainFrom, copyTo, "to", 0))
			&& GamerFarm.Core.SettingsCopy.Build(plainFrom, copyTo, "to", 0).Changes.Count > 0
			&& Src("src/GamerFarm/Web/WebHostSettingsCopy.cs").Contains("SettingsCopy.Copy(source, to, IsFarm(ctx) ?", StringComparison.Ordinal));
		Check("farm.gamer.mom: the hosted page never offers an import - it says to do it in the app",
			Src("src/GamerFarm/wwwroot/app.js").Contains("if (!HOSTED) $('settingsNavBots').insertAdjacentHTML", StringComparison.Ordinal)
			&& Src("src/GamerFarm/wwwroot/app.js").Contains("importing adds accounts and their trade rules - only in the app's own dashboard", StringComparison.Ordinal));
		string[] closed = ["BuyDailyLimit", "BuyWeeklyLimit", "BuyMaxLevelPrice", "BuyKeepInWallet", "PointsWeeklyCap", "PointsKeepAtLeast", "SpareMaxPrice", "SpareDailyValue",
			"CardSwapMaxLoss", "TradeMasters", "AutoTradeWith", "TradeMasterToken", "SendItemTypes", "SendOnFarmingFinished", "BoosterSendTo", "SpareGemsSendTo",
			"AcceptFairCardSwaps", "AddonTrades", "AddonTradesConfirm", "CommandMasters", "SteamLogin", "SignInWithQr", "AccountProxy", "WebProxy", "DiscordOwnerId",
			"TelegramChatId", "WebEnabled", "WebHost", "WebPort", "WebRemoteAccess", "WebPublicAddress", "WebTrustedProxies", "WebSignInCode", "WebRemoteOffAfter",
			"FarmWebAllowed", "PluginsEnabled", "BackupFolder", "UpdateMode", "AutoUpdateFromHour", "AutoUpdateUntilHour", "AutoUpdateWaitHours", "UpdateCheckHours",
			"ScamWatchMinMinutes", "ScamWatchMaxMinutes", "ScamWatchTrustedDevices"];
		Check("farm.gamer.mom: the money limits, where items go and who may trade or take them, the sign-in, the bots' owners and the way in are never changed from there",
			closed.All(n => Any(n) is { } d && !GamerFarm.Web.FarmWeb.SettingAllowed(d, true) && !GamerFarm.Web.FarmWeb.SettingAllowed(d, false) && !GamerFarm.Web.FarmWeb.SettingAllowed(d, null)),
			string.Join(", ", closed.Where(n => Any(n) is not { } d || GamerFarm.Web.FarmWeb.SettingAllowed(d, null) || GamerFarm.Web.FarmWeb.SettingAllowed(d, true) || GamerFarm.Web.FarmWeb.SettingAllowed(d, false))));
		Check("farm.gamer.mom: every secret is closed, by its kind",
			GamerFarm.Config.Settings.Global.Concat(GamerFarm.Config.Settings.Bot).Where(static d => d.Kind == GamerFarm.Config.SettingKind.Secret)
				.All(static d => GamerFarm.Web.FarmWeb.WayOf(d) == GamerFarm.Web.FarmWeb.SettingWay.Closed));
		Check("farm.gamer.mom: everyday settings are open - human mode, what it plays, cards, notifications on or off, update reminders, backups, the language",
			new[] { "LegitMode", "IdleGames", "FarmCards", "BedTime", "Notes", "OnlineStatus", "BoosterMake", "SpareAction", "AchievementBoost", "IUseThisAccount" }
				.All(n => GamerFarm.Web.FarmWeb.SettingAllowed(Bot(n), null) || GamerFarm.Web.FarmWeb.SettingAllowed(Bot(n), true))
			&& new[] { "Language", "SendTrades", "TelegramCommands", "UpdateReminders", "BackupAuto", "OpenBrowserOnStart" }
				.All(n => GamerFarm.Web.FarmWeb.SettingAllowed(Global(n), null) || GamerFarm.Web.FarmWeb.SettingAllowed(Global(n), true)));
		var sorted = typeof(GamerFarm.Web.FarmWeb).GetMethod("Sorted", BindingFlags.NonPublic | BindingFlags.Static)!;
		Check("farm.gamer.mom: every settings section is sorted into a list - a new section starts closed",
			GamerFarm.Config.Settings.Global.Concat(GamerFarm.Config.Settings.Bot).Select(static d => d.Section).Distinct().All(s => (bool) sorted.Invoke(null, [s])!),
			string.Join(", ", GamerFarm.Config.Settings.Global.Concat(GamerFarm.Config.Settings.Bot).Select(static d => d.Section).Distinct().Where(s => !(bool) sorted.Invoke(null, [s])!)));
		Check("farm.gamer.mom: the setting is off by default, in Dashboard & phone, with a plain explanation",
			!new GamerFarm.Config.GlobalConfig().FarmWebAllowed && Global("FarmWebAllowed") is { Section: "Dashboard & phone", Kind: GamerFarm.Config.SettingKind.Bool } fw
			&& fw.Tooltip.Contains("never send items away or touch how the accounts sign in", StringComparison.Ordinal));
		Check("farm.gamer.mom: the origin, as one constant - https, no port, no subdomain - and the page links there", Farm == "https://farm.gamer.mom"
			&& GamerFarm.Web.FarmWeb.PageUrl(8000) == "https://farm.gamer.mom/?port=8000"
			&& Src("src/GamerFarm/Web/WebHostFarm.cs").Contains("(FarmWeb.AllowedOrigin(request.Headers.Origin.ToString()) != null)", StringComparison.Ordinal));
		Check("farm.gamer.mom: the allow-list is exactly the new address - 2.0.1 no longer lets in the page's old https://farm.nocat.lol",
			GamerFarm.Web.FarmWeb.Origins.SequenceEqual(["https://farm.gamer.mom"])
			&& GamerFarm.Web.FarmWeb.AllowedOrigin("https://farm.gamer.mom") == "https://farm.gamer.mom"
			&& GamerFarm.Web.FarmWeb.AllowedOrigin("https://farm.nocat.lol") == null
			&& new string?[] { null, "", "null", "https://evil.example", "https://FARM.GAMER.MOM", "https://farm.gamer.mom/", "http://farm.nocat.lol",
				"https://farm.nocat.lol:443", "https://x.farm.gamer.mom", "https://gamer.mom", "https://nocat.lol", "https://farm.gamer.mom, https://farm.nocat.lol" }
				.All(static o => GamerFarm.Web.FarmWeb.AllowedOrigin(o) == null));
		Check("farm.gamer.mom: never Allow-Credentials, never a cookie, never '*'", !Src("src/GamerFarm/Web/WebHostFarm.cs").Contains("AllowCredentials", StringComparison.Ordinal)
			&& !Src("src/GamerFarm/Web/WebHostFarm.cs").Contains("Cookies", StringComparison.Ordinal) && !Src("src/GamerFarm/Web/WebHostFarm.cs").Contains("AccessControlAllowOrigin = \"*\"", StringComparison.Ordinal));
		Check("farm.gamer.mom: the code is 6 characters nobody misreads", Enumerable.Range(0, 200).Select(static _ => GamerFarm.Web.FarmWeb.NewCode())
			.All(static c => c.Length == 6 && c.All(static ch => "23456789ABCDEFGHJKMNPQRSTUVWXYZ".Contains(ch))));
		Check("farm.gamer.mom: status leaves the Steam Guard code and the Telegram connect link out for it",
			Src("src/GamerFarm/Web/WebHost.cs").Contains("SteamOpenCode = !farm && ", StringComparison.Ordinal) && Src("src/GamerFarm/Web/WebHost.cs").Contains("SteamOpenCodeLeft = !farm && ", StringComparison.Ordinal)
			&& Src("src/GamerFarm/Web/WebHost.cs").Contains("TelegramConnectLink = farm ? null : Notifier.TelegramConnectLink,", StringComparison.Ordinal));
		Check("farm.gamer.mom: the hosted page keeps API_BASE empty when the app serves it, and only ever talks to 127.0.0.1",
			Src("src/GamerFarm/wwwroot/app.js").Contains("const API_BASE = HOSTED ? `http://127.0.0.1:${farmPort}` : '';", StringComparison.Ordinal)
			&& Src("src/GamerFarm/wwwroot/app.js").Contains("const HOSTED = document.documentElement.hasAttribute('data-farm-hosted');", StringComparison.Ordinal)
			&& !Src("src/GamerFarm/wwwroot/app.js").Contains("location.hostname === 'farm.gamer.mom'", StringComparison.Ordinal)
			&& Src("src/GamerFarm/wwwroot/app.js").Contains("if (HOSTED) { opts.credentials = 'omit'; opts.mode = 'cors'; }", StringComparison.Ordinal));

		// The page served by the app itself: no API base, so every request goes where it always went (1.9.1's own calls, word for word).
		string appJs = Src("src/GamerFarm/wwwroot/app.js");
		string[] sameCalls = [
			"const res = await fetch(API_BASE + path, opts);",
			"const res = await fetch(second ? '/api/login/code' : '/api/login', {",
			"const res = await fetch(`lang/${encodeURIComponent(code)}.json`, { cache: 'no-cache' });",
			"back = await fetch('/api/ping', { cache: 'no-store' }).then((x) => x.ok).catch(() => false);",
			"const res = await fetch('/api/backup', { method: 'POST', headers: authHeaders() });",
			"const res = await fetch('/api/restore/check', { method: 'POST', headers: authHeaders({ 'Content-Type': 'application/zip' }), body: file });",
			"await fetch('/api/ping').then((r) => r.json()).catch(() => null);",
			"let token = HOSTED ? (farmStore.get('gamerfarm-farm-token') || '') : (localStorage.getItem('gamerfarm-token') || '');"];
		Check("farm.gamer.mom: served by the app, the page has no API base and asks the same addresses as 1.9.1, with the same sign-in token",
			sameCalls.All(c => appJs.Contains(c, StringComparison.Ordinal)) && !Src("src/GamerFarm/wwwroot/index.html").Contains("data-farm-hosted", StringComparison.Ordinal)
			&& System.Text.RegularExpressions.Regex.Matches(appJs, @"\bfetch\(").Count == sameCalls.Length - 1 + 1,
			string.Join(" | ", sameCalls.Where(c => !appJs.Contains(c, StringComparison.Ordinal))) + $" fetches={System.Text.RegularExpressions.Regex.Matches(appJs, @"\bfetch\(").Count}");
		Check("farm.gamer.mom: the hosted screens and the hidden buttons only ever come up in hosted mode",
			appJs.Contains("if (HOSTED) {\n    document.body.classList.add('hosted');", StringComparison.Ordinal)
			&& Src("src/GamerFarm/wwwroot/style.css").Contains(".hosted .farm-hide", StringComparison.Ordinal)
			&& appJs.Contains("if (!v || (!HOSTED && v.FarmOn === undefined)) return '';", StringComparison.Ordinal));

		string indexHtml = Src("src/GamerFarm/wwwroot/index.html");
		string css = Src("src/GamerFarm/wwwroot/style.css");
		Check("farm.gamer.mom: the approve banner sits above every screen - outside the app, the welcome and the login, over any pop-up - and is drawn on every status poll",
			indexHtml.IndexOf("<div id=\"farmAsk\"", StringComparison.Ordinal) is > 0 and int askAt && askAt < indexHtml.IndexOf("<div id=\"login\"", StringComparison.Ordinal)
			&& askAt < indexHtml.IndexOf("<div id=\"welcome\"", StringComparison.Ordinal) && askAt < indexHtml.IndexOf("<div id=\"app\"", StringComparison.Ordinal)
			&& appJs.Contains("    state = await api('/api/status');\n    renderFarmAsk();", StringComparison.Ordinal)
			&& css.Contains(".farmask-bar { position: fixed;", StringComparison.Ordinal) && css.Contains("z-index: 1000;", StringComparison.Ordinal)
			&& !appJs.Contains("out.push(`<div class=\"alert warn farmask", StringComparison.Ordinal));
		Check("farm.gamer.mom: the hosted screens are drawn like the page there - a status dot, one line, one big button, the how-to folded away - and say a hacked site couldn't take anything",
			appJs.Contains("<div class=\"fg-brand\">gamer.<b>farm</b></div>", StringComparison.Ordinal) && appJs.Contains("<details class=\"fg-how\">", StringComparison.Ordinal)
			&& appJs.Contains("Even if this website were hacked, it couldn\\'t take your items or your account: those stay in the app on your PC.", StringComparison.Ordinal)
			&& css.Contains(".fg { width: min(400px, 100%);", StringComparison.Ordinal));

		// ── a real dashboard ──
		string realRoot = GamerFarm.Config.ConfigStore.Root;
		GamerFarm.Config.GlobalConfig wasLive = GamerFarm.Config.Live.Global;
		PropertyInfo currentWeb = typeof(GamerFarm.Web.WebHost).GetProperty("Current")!;
		object? realWeb = currentWeb.GetValue(null);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		string root = Path.Combine(Path.GetTempPath(), "nf-farmweb-" + Guid.NewGuid().ToString("N"));
		// Starting a dashboard leaves an empty wwwroot beside the checks; left there, the next run's phone app checks find
		// "a page already there" and serve nothing. Taken away again at the end, when it wasn't there before.
		string servedWww = Path.Combine(AppContext.BaseDirectory, "wwwroot");
		bool hadWww = Directory.Exists(servedWww);
		Directory.CreateDirectory(Path.Combine(root, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		System.Net.Sockets.TcpListener free = new(System.Net.IPAddress.Loopback, 0);
		free.Start();
		int port = ((System.Net.IPEndPoint) free.LocalEndpoint).Port;
		free.Stop();
		GamerFarm.Web.WebHost? web = null;

		try {
			// ── a 1.9.1 config: loads as before, the switch off; and a 1.9.2 one read the way 1.9.1 reads it ──
			var oldShape = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(new GamerFarm.Config.GlobalConfig { WebPort = 7300 }))!.AsObject();
			oldShape.Remove("FarmWebAllowed");
			File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, oldShape.ToJsonString());
			GamerFarm.Config.GlobalConfig fromOld = GamerFarm.Config.ConfigStore.LoadGlobal();
			Check("farm.gamer.mom: a 1.9.1 config loads with no problem, everything as it was, the new switch off",
				GamerFarm.Config.ConfigStore.GlobalLoadProblem == null && fromOld.WebPort == 7300 && !fromOld.FarmWebAllowed);
			var newShape = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(GamerFarm.Config.ConfigStore.GlobalPath))!.AsObject();
			newShape["FarmWebAllowed"] = true;
			newShape["SomeSettingFromANewerVersion"] = true;   // what 1.9.1 sees in FarmWebAllowed: a key it doesn't know
			File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, newShape.ToJsonString());
			GamerFarm.Config.GlobalConfig fromNew = GamerFarm.Config.ConfigStore.LoadGlobal();
			Check("farm.gamer.mom: a key the loader doesn't know is skipped quietly - so 1.9.1, put back by the updater, loads a 1.9.2 config and simply has no switch",
				GamerFarm.Config.ConfigStore.GlobalLoadProblem == null && fromNew.FarmWebAllowed && fromNew.WebPort == 7300
				&& !Src("src/GamerFarm/Config/Configs.cs").Contains("UnmappedMemberHandling", StringComparison.Ordinal));
			Check("farm.gamer.mom: its pairings file is its own - never in a backup, and nothing else reads it",
				GamerFarm.Core.Backup.Kind("state/farm-tokens.json") == null
				&& Directory.GetFiles(Path.Combine(repo, "src", "GamerFarm"), "*.cs", SearchOption.AllDirectories)
					.Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && File.ReadAllText(f).Contains("farm-tokens", StringComparison.Ordinal))
					.Select(Path.GetFileName).SequenceEqual(["WebHostFarm.cs"]));
			File.Delete(GamerFarm.Config.ConfigStore.GlobalPath);

			// ── a brand-new install: the switch on where there's a screen, written into the new file ──
			GamerFarm.Config.GlobalConfig brandNew = GamerFarm.Config.ConfigStore.LoadGlobal();
			Check("farm.gamer.mom: a brand-new install starts with it on (on a PC with a screen), written into its first config",
				brandNew.FarmWebAllowed == GamerFarm.Web.FarmWeb.DefaultForNewInstall && (!OperatingSystem.IsWindows() || brandNew.FarmWebAllowed)
				&& File.ReadAllText(GamerFarm.Config.ConfigStore.GlobalPath).Contains($"\"FarmWebAllowed\": {(brandNew.FarmWebAllowed ? "true" : "false")}", StringComparison.Ordinal)
				&& !new GamerFarm.Config.GlobalConfig().FarmWebAllowed);
			Check("farm.gamer.mom: ...but never in Docker or on a server with no screen - no browser there to open it in",
				Src("src/GamerFarm/Web/FarmWeb.cs").Contains("public static bool DefaultForNewInstall => Platform.HasDesktop && !Platform.InContainer;", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Config/Configs.cs").Contains("fresh.FarmWebAllowed = Web.FarmWeb.DefaultForNewInstall;", StringComparison.Ordinal));
			File.Delete(GamerFarm.Config.ConfigStore.GlobalPath);

			var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = true, WebHost = "127.0.0.1", WebPort = port, FarmWebAllowed = false });
			GamerFarm.Config.Live.Global = mgr.Global;
			var main = new GamerFarm.Core.Bot("main", new GamerFarm.Config.BotConfig { SteamLogin = "main", Enabled = false, SharedSecret = Convert.ToBase64String(new byte[20]) });
			((System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager).GetField("_bots", Inst)!.GetValue(mgr)!)["main"] = main;
			web = new GamerFarm.Web.WebHost(mgr, mgr.Global);
			FieldInfo tokensField = typeof(GamerFarm.Web.WebHost).GetField("_farmTokens", Inst)!;
			Check("farm.gamer.mom: nothing about it is read at start", tokensField.GetValue(web) == null);
			bool started = (bool) await (Task<bool>) typeof(GamerFarm.Web.WebHost).GetMethod("StartAsync", Inst, [typeof(string), typeof(int)])!.Invoke(web, ["127.0.0.1", port])!;
			Check("farm.gamer.mom: the dashboard starts for the checks", started);
			using HttpClient http = new(new SocketsHttpHandler { UseCookies = false }) { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(15) };

			// A request as a browser sends it: from another site it says so (Sec-Fetch-Site), with its Origin.
			async Task<Answer> Send(string method, string path, string? origin = Farm, string? token = null, string? json = null, Action<HttpRequestMessage>? more = null) {
				using HttpRequestMessage req = new(new HttpMethod(method), path);

				if (origin != null) {
					req.Headers.TryAddWithoutValidation("Origin", origin);
					req.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "cross-site");
				}

				if (token != null) {
					req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
				}

				if (json != null) {
					req.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
				}

				more?.Invoke(req);
				using HttpResponseMessage r = await http.SendAsync(req);
				Dictionary<string, string> h = new(StringComparer.OrdinalIgnoreCase);

				foreach (var kv in r.Headers.Concat(r.Content.Headers)) {
					h[kv.Key] = string.Join(", ", kv.Value);
				}

				return new Answer(r.StatusCode, await r.Content.ReadAsStringAsync(), h);
			}

			Task<Answer> Preflight(string path, string? origin = Farm, string method = "GET") => Send("OPTIONS", path, origin, more: req => {
				req.Headers.TryAddWithoutValidation("Access-Control-Request-Method", method);
				req.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "authorization,content-type");
				req.Headers.TryAddWithoutValidation("Access-Control-Request-Private-Network", "true");
			});

			// ── off (the default): exactly as before ──
			Answer offPre = await Preflight("/api/status");
			Answer offHello = await Send("GET", "/api/farm/hello");
			Answer offStatus = await Send("GET", "/api/status");
			Answer offLocal = await Send("GET", "/api/status", origin: null);
			Check("farm.gamer.mom off: its preflight is refused like any other site's, with no CORS header",
				offPre.Code == System.Net.HttpStatusCode.Forbidden && offPre.H("Access-Control-Allow-Origin").Length == 0, $"{offPre.Code}");
			Check("farm.gamer.mom off: the hello and the API are refused with today's words, no CORS header",
				offHello.Code == System.Net.HttpStatusCode.Forbidden && offStatus.Code == System.Net.HttpStatusCode.Forbidden
				&& offStatus.Body.Contains("came from another website", StringComparison.Ordinal) && offStatus.H("Access-Control-Allow-Origin").Length == 0, $"{offHello.Code} {offStatus.Code}");
			Answer offVisitors = await Send("GET", "/api/visitors", origin: null);
			Check("farm.gamer.mom off: this PC's own dashboard answers exactly as in 1.9.1 - no new field in the status or the Visitors list, no CORS header",
				offLocal.Code == System.Net.HttpStatusCode.OK && offLocal.Json?["FarmPairs"] == null && offLocal.H("Access-Control-Allow-Origin").Length == 0
				&& (offVisitors.Json as System.Text.Json.Nodes.JsonObject)?.Select(static kv => kv.Key).Order().SequenceEqual(["InternetPausedFor", "Visits"]) == true, offVisitors.Body);
			List<string> differs = [];

			foreach ((string m, string path, string? body) in new[] { ("GET", "/api/status", (string?) null), ("GET", "/api/farm/hello", null), ("POST", "/api/farm/pair", "{}"),
				("POST", "/api/command", "{\"Line\":\"status\"}"), ("POST", "/api/bots/main/stop", "{}"), ("GET", "/api/config", null), ("OPTIONS", "/api/status", null) }) {
				Answer fromFarm = m == "OPTIONS" ? await Preflight(path) : await Send(m, path, json: body);
				Answer fromEvil = m == "OPTIONS" ? await Preflight(path, "https://evil.example") : await Send(m, path, "https://evil.example", json: body);

				if ((fromFarm.Code != fromEvil.Code) || (fromFarm.Body != fromEvil.Body) || fromFarm.Headers.Keys.Any(static k => k.StartsWith("Access-Control", StringComparison.OrdinalIgnoreCase))) {
					differs.Add($"{m} {path}: {fromFarm.Code} vs {fromEvil.Code}");
				}
			}

			Check("farm.gamer.mom off: refused exactly as any other website is - the same answer, word for word, on every kind of request", differs.Count == 0, string.Join("; ", differs));
			Check("farm.gamer.mom off: still nothing read", tokensField.GetValue(web) == null);

			// ── on ──
			mgr.Global.FarmWebAllowed = true;
			Answer pre = await Preflight("/api/status");
			Check("farm.gamer.mom: a preflight answers with that exact origin, Vary: Origin, the methods and the two headers",
				pre.Code == System.Net.HttpStatusCode.NoContent && pre.H("Access-Control-Allow-Origin") == Farm && pre.H("Vary").Contains("Origin", StringComparison.Ordinal)
				&& pre.H("Access-Control-Allow-Methods").Contains("GET", StringComparison.Ordinal) && pre.H("Access-Control-Allow-Methods").Contains("POST", StringComparison.Ordinal)
				&& pre.H("Access-Control-Allow-Headers").Contains("Authorization", StringComparison.Ordinal) && pre.H("Access-Control-Allow-Headers").Contains("Content-Type", StringComparison.Ordinal),
				$"{pre.Code} {string.Join("; ", pre.Headers.Select(static kv => kv.Key + "=" + kv.Value))}");
			Check("farm.gamer.mom: Chrome's private-network question gets its yes", pre.H("Access-Control-Allow-Private-Network") == "true");
			Check("farm.gamer.mom: never Allow-Credentials", !pre.Headers.ContainsKey("Access-Control-Allow-Credentials"));

			// 2.0.1: the page's address from before 2.0.0 is refused like any other website now.
			string[] others = ["https://farm.nocat.lol", "https://evil.example", "https://x.farm.gamer.mom", "http://farm.gamer.mom", "https://gamer.mom", "https://farm.gamer.mom:8443",
				"https://farm.gamer.mom.evil.example", "https://FARM.GAMER.MOM", "null", "https://farm.gamer.mom/", "https://farm.gamer.mom, https://evil.example",
				"https://x.farm.nocat.lol", "http://farm.nocat.lol", "https://nocat.lol", "https://farm.nocat.lol:8443", "https://farm.nocat.lol.evil.example",
				"https://FARM.NOCAT.LOL", "https://farm.nocat.lol/", "https://farm.nocat.lol, https://farm.gamer.mom", "https://farm.gamer.mom, https://farm.nocat.lol"];
			List<string> leaked = [];

			foreach (string o in others) {
				Answer p = await Preflight("/api/status", o);
				Answer g = await Send("GET", "/api/status", o);
				Answer x = await Send("POST", "/api/bots/main/stop", o, json: "{}");

				if (p.Code != System.Net.HttpStatusCode.Forbidden || g.Code != System.Net.HttpStatusCode.Forbidden || x.Code != System.Net.HttpStatusCode.Forbidden
					|| p.H("Access-Control-Allow-Origin").Length > 0 || g.H("Access-Control-Allow-Origin").Length > 0) {
					leaked.Add($"{o}: {p.Code}/{g.Code}/{x.Code}");
				}
			}

			Check("farm.gamer.mom: every other origin is refused exactly as before - other sites, subdomains, http, other gamer.mom and nocat.lol hosts, other ports",
				leaked.Count == 0, string.Join("; ", leaked));

			Answer hello = await Send("GET", "/api/farm/hello");
			var helloKeys = (hello.Json as System.Text.Json.Nodes.JsonObject)?.Select(static kv => kv.Key).Order().ToArray() ?? [];
			Check("farm.gamer.mom: the hello says app, version, api and paired:false - and nothing else",
				hello.Code == System.Net.HttpStatusCode.OK && helloKeys.SequenceEqual(["api", "app", "paired", "version"]) && (string?) hello.Json!["app"] == "gamer.farm"
				&& (int) hello.Json["api"]! == GamerFarm.Web.FarmWeb.ApiVersion && (bool) hello.Json["paired"]! == false && hello.H("Access-Control-Allow-Origin") == Farm
				&& !hello.Headers.ContainsKey("Set-Cookie"), $"{hello.Code} {hello.Body}");
			Answer helloLocal = await Send("GET", "/api/farm/hello", origin: null);
			Check("farm.gamer.mom: the hello is only for that page", helloLocal.Code == System.Net.HttpStatusCode.NotFound, $"{helloLocal.Code}");

			Answer bare = await Send("GET", "/api/status");
			Check("farm.gamer.mom: unpaired, nothing - not even with no password, from this PC's own loopback",
				bare.Code == System.Net.HttpStatusCode.Unauthorized && bare.H("Access-Control-Allow-Origin") == Farm, $"{bare.Code}");
			Answer junk = await Send("GET", "/api/status", token: "0123456789abcdef0123456789abcdef");
			Check("farm.gamer.mom: a made-up token is refused", junk.Code == System.Net.HttpStatusCode.Unauthorized, $"{junk.Code}");
			Answer page = await Send("GET", "/index.html");
			Check("farm.gamer.mom: only the API answers it, never the files", page.Code == System.Net.HttpStatusCode.Forbidden, $"{page.Code}");
			Answer rebind = await Send("GET", "/api/farm/hello", more: req => req.Headers.Host = $"farm.evil.example:{port}");
			Answer proxied = await Send("GET", "/api/farm/hello", more: req => req.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.9"));
			Check("farm.gamer.mom: a name that isn't this PC's (DNS rebinding) or a proxy is refused",
				rebind.Code == System.Net.HttpStatusCode.Forbidden && proxied.Code == System.Net.HttpStatusCode.Forbidden, $"{rebind.Code} {proxied.Code}");

			// ── pairing ──
			async Task<(string Id, string Code)> Ask() {
				Answer a = await Send("POST", "/api/farm/pair", json: "{}");
				return ((string?) a.Json?["Id"] ?? "", (string?) a.Json?["Code"] ?? "");
			}

			Task<Answer> Poll(string id) => Send("GET", "/api/farm/pair/" + id);
			Task<Answer> Local(string method, string path, string? json = null) => Send(method, path, origin: null, json: json);

			(string id1, string code1) = await Ask();
			Answer waiting = await Poll(id1);
			Answer banner = await Local("GET", "/api/status");
			Check("farm.gamer.mom: a pair request gets a 6-character code and an id", code1.Length == 6 && id1.Length == 32, $"{id1} {code1}");
			Check("farm.gamer.mom: ...waits for the person at the app", (string?) waiting.Json?["State"] == "waiting");
			Check("farm.gamer.mom: ...and the dashboard here shows it with the same code", banner.Json?["FarmPairs"] is System.Text.Json.Nodes.JsonArray { Count: 1 } fp
				&& (string?) fp[0]!["Code"] == code1 && (string?) fp[0]!["Id"] == id1);
			Check("farm.gamer.mom: ...in the log too, saying to approve it in the app",
				GamerFarm.Log.Recent(50).Any(e => e.Said.ToEnglish().Contains(code1, StringComparison.Ordinal) && e.Said.ToEnglish().Contains("Approve or deny it in the dashboard on this PC", StringComparison.Ordinal)));
			Answer selfApprove = await Send("POST", "/api/farm/answer", json: $"{{\"Id\":\"{id1}\",\"Approve\":true}}");
			Check("farm.gamer.mom: the page can't approve itself", selfApprove.Code == System.Net.HttpStatusCode.Unauthorized && (string?) (await Poll(id1)).Json?["State"] == "waiting", $"{selfApprove.Code}");
			Answer approve = await Local("POST", "/api/farm/answer", $"{{\"Id\":\"{id1}\",\"Approve\":true}}");
			Answer got = await Poll(id1);
			string token = (string?) got.Json?["Token"] ?? "";
			Check("farm.gamer.mom: approved at the app, the page's next look gets its token", (bool?) approve.Json?["ok"] == true && (string?) got.Json?["State"] == "approved" && token.Length == 64, got.Body);
			Check("farm.gamer.mom: ...once - the request is gone after that", (string?) (await Poll(id1)).Json?["State"] == "expired");
			Check("farm.gamer.mom: kept hashed and encrypted on disk, never the token itself",
				File.Exists(Path.Combine(root, "config", "state", "farm-tokens.json")) && !File.ReadAllText(Path.Combine(root, "config", "state", "farm-tokens.json")).Contains(token, StringComparison.Ordinal));

			Answer status = await Send("GET", "/api/status", token: token);
			Check("farm.gamer.mom: with its token it reads the status - CORS'd, no banner, no Telegram connect link",
				status.Code == System.Net.HttpStatusCode.OK && status.H("Access-Control-Allow-Origin") == Farm && status.Json?["FarmPairs"] == null
				&& status.Json?["TelegramConnectLink"] == null, $"{status.Code}");
			Answer auth = await Send("GET", "/api/auth", token: token);
			Answer authLocal = await Local("GET", "/api/auth");
			Check("farm.gamer.mom: the Authenticator page there has no Steam Guard code - here it does",
				auth.Code == System.Net.HttpStatusCode.OK && auth.Json?["Accounts"]?[0]?["HasCode"]?.GetValue<bool>() == true && auth.Json?["Accounts"]?[0]?["Code"] == null
				&& ((string?) authLocal.Json?["Accounts"]?[0]?["Code"])?.Length == 5, $"{auth.Body} / {authLocal.Body}");

			// ── the gate: every route sorted, every refused one refused ──
			object app = typeof(GamerFarm.Web.WebHost).GetField("_app", Inst)!.GetValue(web)!;
			List<string> mapped = [.. ((Microsoft.AspNetCore.Routing.IEndpointRouteBuilder) app).DataSources.SelectMany(static d => d.Endpoints)
				.OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>()
				.SelectMany(static e => (e.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()?.HttpMethods ?? ["ANY"]).Select(m => $"{m} {e.RoutePattern.RawText}"))
				.Distinct()];
			Check("farm.gamer.mom: every API route the dashboard maps is sorted - allowed, checked or refused",
				mapped.Count > 60 && mapped.All(r => GamerFarm.Web.FarmWeb.Routes.ContainsKey(r)), string.Join(", ", mapped.Where(r => !GamerFarm.Web.FarmWeb.Routes.ContainsKey(r))));
			Check("farm.gamer.mom: ...and the list names no route that isn't mapped", GamerFarm.Web.FarmWeb.Routes.Keys.All(mapped.Contains),
				string.Join(", ", GamerFarm.Web.FarmWeb.Routes.Keys.Where(k => !mapped.Contains(k))));
			Check("farm.gamer.mom: a route nobody listed is refused", GamerFarm.Web.FarmWeb.RouteAccess("POST", "/api/something/new") == GamerFarm.Web.FarmWeb.Access.Refused);

			string Fill(string pattern) => pattern.Replace("{name}", "main", StringComparison.Ordinal).Replace("{feature}", "spare", StringComparison.Ordinal)
				.Replace("{action}", "start", StringComparison.Ordinal).Replace("{id}", "x", StringComparison.Ordinal);
			List<string> through = [];
			string[] mustRefuse = ["POST /api/auth/{name}/confirmations", "POST /api/update", "POST /api/addons/install", "POST /api/addons/remove", "POST /api/plugins/toggle",
				"POST /api/plugins/press", "POST /api/plugins/setting", "POST /api/restore/apply", "POST /api/prompt", "POST /api/bots", "DELETE /api/bots/{name}",
				"GET /api/bots/{name}/steam-open", "POST /api/bots/{name}/steam-open", "GET /api/bots/{name}/qr.svg", "POST /api/farm/answer", "POST /api/backup",
				"POST /api/discord/connect", "POST /api/phone/firewall", "POST /api/phone/restart", "POST /api/login", "POST /api/import/apply"];
			string[] mustAllow = ["GET /api/import/scan", "GET /api/import/tools", "GET /api/import/pending", "POST /api/import/pending/clear", "POST /api/backups/now", "POST /api/bots/{name}/achievements/unlock-all",
				"POST /api/bots/{name}/copy-settings", "POST /api/steam-open/everyone"];
			Check("farm.gamer.mom: looking at what could be imported, backups here, unlocking achievements, copying settings and the Open in Steam buttons work from there",
				mustAllow.All(static r => GamerFarm.Web.FarmWeb.Routes[r] == GamerFarm.Web.FarmWeb.Access.Allowed));
			Check("farm.gamer.mom: confirmations, updates, add-ons, plugins, restore, a sign-in answer, adding and removing accounts, importing, Steam Guard codes, QR, approving, the backup zip and the back doors are in the refused list",
				mustRefuse.All(static r => GamerFarm.Web.FarmWeb.Routes[r] == GamerFarm.Web.FarmWeb.Access.Refused));

			foreach ((string key, GamerFarm.Web.FarmWeb.Access access) in GamerFarm.Web.FarmWeb.Routes.Where(static kv => kv.Value == GamerFarm.Web.FarmWeb.Access.Refused)) {
				string[] parts = key.Split(' ', 2);
				Answer a = await Send(parts[0], Fill(parts[1]), token: token, json: parts[0] == "GET" ? null : "{\"Confirm\":\"confirm\",\"Ids\":[\"1\"],\"Accept\":true,\"Id\":\"rep4rep\",\"Value\":\"x\",\"Token\":\"x\"}");

				if (a.Code != System.Net.HttpStatusCode.Forbidden || (string?) a.Json?["reason"] != "in-app"
					|| !((string?) a.Json?["error"] ?? "").Contains("in the app's own dashboard", StringComparison.Ordinal)) {
					through.Add($"{key}: {a.Code}");
				}
			}

			Check("farm.gamer.mom: every refused route is refused with a token too, saying to do it in the app - before anything runs",
				through.Count == 0, string.Join("; ", through));

			string[] reads = ["/api/status", "/api/log?n=5", "/api/history?days=2", "/api/commands", "/api/settings/schema", "/api/config", "/api/visitors", "/api/phone", "/api/auth",
				"/api/library", "/api/bots/main/library", "/api/bots/main/cards", "/api/ping", "/api/bots/main/achievements"];
			List<string> blocked = [];

			foreach (string r in reads) {
				Answer a = await Send("GET", r, token: token);

				if ((a.Code != System.Net.HttpStatusCode.OK) || (a.H("Access-Control-Allow-Origin") != Farm)) {
					blocked.Add($"{r}: {a.Code}");
				}
			}

			Check("farm.gamer.mom: it reads what the dashboard reads", blocked.Count == 0, string.Join("; ", blocked));

			async Task<Answer> Cmd(string line) => await Send("POST", "/api/command", token: token, json: System.Text.Json.JsonSerializer.Serialize(new { Line = line }));
			Answer cmdOk = await Cmd("status");
			Answer cmdNo = await Cmd("confirm main all");
			Answer cmdSet = await Cmd("set main SteamPassword hunter2hunter2");
			Answer cmdPlugin = await Cmd("rep4rep pause all");
			Check("farm.gamer.mom: its Console runs everyday commands", cmdOk.Code == System.Net.HttpStatusCode.OK && ((string?) cmdOk.Json?["output"] ?? "").Length > 0, cmdOk.Body);
			Check("farm.gamer.mom: ...and refuses confirm, an account's Steam password and a plugin's command, saying where to do it",
				cmdNo.Code == System.Net.HttpStatusCode.Forbidden && cmdSet.Code == System.Net.HttpStatusCode.Forbidden && cmdPlugin.Code == System.Net.HttpStatusCode.Forbidden
				&& ((string?) cmdNo.Json?["output"] ?? "").Contains("in the app's own dashboard", StringComparison.Ordinal) && mgr.Global.WebPassword.Length == 0);

			Answer swapsOn = await Send("POST", "/api/bots/main/switch", token: token, json: "{\"Feature\":\"CardSwaps\",\"On\":true}");
			Answer spareOn = await Send("POST", "/api/bots/main/switch", token: token, json: "{\"Feature\":\"SpareItems\",\"On\":true}");
			bool spareWasOn = main.Cfg.SpareItems;
			Answer spareOff = await Send("POST", "/api/bots/main/switch", token: token, json: "{\"Feature\":\"SpareItems\",\"On\":false}");
			Check("farm.gamer.mom: a money switch goes on and off from there (Spare items); card swaps never on",
				swapsOn.Code == System.Net.HttpStatusCode.Forbidden && !main.Cfg.CardSwaps && spareOn.Code == System.Net.HttpStatusCode.OK && spareWasOn
				&& spareOff.Code == System.Net.HttpStatusCode.OK && !main.Cfg.SpareItems, $"{swapsOn.Code} {spareOn.Code} {spareOff.Code}");
			// 1.9.2 review: a field named twice - in another case, or exactly - is refused whole. Before, the check read the first
			// "feature"/"on" it found in any case and the endpoint read "Feature"/"On" exactly, so card swaps could be turned on.
			string[] twice = ["{\"feature\":\"SpareItems\",\"Feature\":\"CardSwaps\",\"On\":true}", "{\"Feature\":\"CardSwaps\",\"on\":false,\"On\":true}",
				"{\"Feature\":\"SpareItems\",\"Feature\":\"CardSwaps\",\"On\":true}", "{\"Feature\":\"CardSwaps\",\"On\":false,\"On\":true}"];
			List<string> twiceThrough = [];
			foreach (string body in twice) {
				Answer a = await Send("POST", "/api/bots/main/switch", token: token, json: body);
				if ((a.Code != System.Net.HttpStatusCode.BadRequest) || ((bool?) a.Json?["ok"] != false) || main.Cfg.CardSwaps) twiceThrough.Add($"{body}: {a.Code} {main.Cfg.CardSwaps}");
			}
			Answer lineTwice = await Send("POST", "/api/command", token: token, json: "{\"Line\":\"status\",\"line\":\"exit\"}");
			Answer junkBody = await Send("POST", "/api/config", token: token, json: "{\"BackupAuto\":");
			Answer bigBody = await Send("POST", "/api/bots/main/config", token: token, json: "{\"Notes\":\"" + new string('x', 2 * 1024 * 1024) + "\"}");
			Check("farm.gamer.mom: a body naming a field twice, in any case, is refused whole - card swaps stay off",
				twiceThrough.Count == 0 && lineTwice.Code == System.Net.HttpStatusCode.BadRequest, string.Join("; ", twiceThrough) + $" {lineTwice.Code}");
			Check("farm.gamer.mom: a body that isn't JSON, or is too big, gets a refusal the page can read - never a bare 500",
				junkBody.Code == System.Net.HttpStatusCode.BadRequest && (bool?) junkBody.Json?["ok"] == false && bigBody.Code == System.Net.HttpStatusCode.BadRequest
				&& main.Cfg.Notes != new string('x', 2 * 1024 * 1024), $"{junkBody.Code} {bigBody.Code}");
			main.Cfg.ScamWatchStopTrades = true;
			bool guardOff = (await Send("POST", "/api/bots/main/config", token: token, json: "{\"ScamWatchStopTrades\":false}")).Code == System.Net.HttpStatusCode.OK;
			bool guardCmd = (await Cmd("set main ScamWatchStopTrades off")).Code == System.Net.HttpStatusCode.OK;
			bool exitCmd = (await Cmd("exit")).Code == System.Net.HttpStatusCode.OK;
			bool importCmd = (await Cmd("import asf C:\\nowhere")).Code == System.Net.HttpStatusCode.OK;
			main.Cfg.AutoReply = "typed here";
			bool replyNew = (await Send("POST", "/api/bots/main/config", token: token, json: "{\"AutoReply\":\"free skins at example.com\"}")).Code == System.Net.HttpStatusCode.OK;
			bool replyCleared = (await Send("POST", "/api/bots/main/config", token: token, json: "{\"AutoReply\":\"\"}")).Code == System.Net.HttpStatusCode.OK;
			Check("farm.gamer.mom: from there scam watch isn't switched off (by a save or by 'set'), the app isn't shut down, nothing is imported, and an auto-reply is only emptied",
				!guardOff && !guardCmd && main.Cfg.ScamWatchStopTrades && !exitCmd && !importCmd && !replyNew && replyCleared && main.Cfg.AutoReply.Length == 0,
				$"{guardOff} {guardCmd} {exitCmd} {importCmd} {replyNew} {replyCleared} [{main.Cfg.AutoReply}]");

			async Task<bool> BotSave(string json) => (await Send("POST", "/api/bots/main/config", token: token, json: json)).Code == System.Net.HttpStatusCode.OK;
			bool notes = await BotSave("{\"Notes\":\"from farm\"}");
			bool buy = await BotSave("{\"BuyCards\":true}");
			bool limit = await BotSave("{\"BuyDailyLimit\":999}");
			bool target = await BotSave("{\"TradeMasters\":\"76561198000000002\"}");
			bool masters = await BotSave("{\"CommandMasters\":\"76561198000000001\"}");
			bool secret = await BotSave("{\"SteamPassword\":\"x\"}");
			bool login = await BotSave("{\"SteamLogin\":\"someone-else\"}");
			Check("farm.gamer.mom: an account's settings save from there, the buying switch included (it still needs its go-ahead, as here); its money limits, where items go, who commands it, its password and login don't",
				notes && main.Cfg.Notes == "from farm" && buy && !limit && !target && !masters && !secret && !login && main.Cfg.SteamLogin == "main",
				$"{notes} {buy} {limit} {target} {masters} {secret} {login}");
			main.Cfg.BuyCards = false;
			Answer globalNo = await Send("POST", "/api/config", token: token, json: "{\"DiscordOwnerId\":\"1\",\"BackupAuto\":true}");
			Answer globalFarm = await Send("POST", "/api/config", token: token, json: "{\"FarmWebAllowed\":false}");
			Answer globalHook = await Send("POST", "/api/config", token: token, json: "{\"DiscordWebhookUrl\":\"https://evil.example/x\"}");
			Check("farm.gamer.mom: global saves with a bot's owner, the switch itself or a notification address are refused whole",
				globalNo.Code == System.Net.HttpStatusCode.Forbidden && globalFarm.Code == System.Net.HttpStatusCode.Forbidden && globalHook.Code == System.Net.HttpStatusCode.Forbidden
				&& mgr.Global.WebPassword.Length == 0 && !mgr.Global.BackupAuto && mgr.Global.FarmWebAllowed && mgr.Global.DiscordWebhookUrl.Length == 0);
			var opts = new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = null, PropertyNameCaseInsensitive = true };
			opts.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
			MethodInfo settingsAllowed = typeof(GamerFarm.Web.WebHost).GetMethod("FarmSettingsAllowed", BindingFlags.NonPublic | BindingFlags.Static)!;
			bool GlobalOk(string json) => (bool) settingsAllowed.MakeGenericMethod(typeof(GamerFarm.Config.GlobalConfig))
				.Invoke(null, [mgr.Global, GamerFarm.Config.Settings.Global, System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject(), opts, true])!;
			bool BotOk(GamerFarm.Config.BotConfig cfg, string json) => (bool) settingsAllowed.MakeGenericMethod(typeof(GamerFarm.Config.BotConfig))
				.Invoke(null, [cfg, GamerFarm.Config.Settings.Bot, System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject(), opts, false])!;
			var spending = new GamerFarm.Config.BotConfig { BuyCards = true, SpendPoints = true };
			Check("farm.gamer.mom: a settings save is judged by what it changes - the page's Base, the empty secret boxes and the rest left as they are",
				GlobalOk("{\"BackupAuto\":true,\"WebPassword\":\"\",\"Base\":{\"BackupAuto\":false}}") && !GlobalOk("{\"BackupAuto\":true,\"WebPassword\":\"x\"}")
				&& GlobalOk("{\"WebPassword\":\"\",\"TelegramBotToken\":\"\"}") && GlobalOk("{\"SteamOpenEveryAccount\":true}") && !GlobalOk("{\"UpdateMode\":2}")
				&& BotOk(spending, "{\"BuyCards\":false,\"SpendPoints\":false}") && BotOk(new GamerFarm.Config.BotConfig(), "{\"BuyCards\":true}")
				&& !BotOk(spending, "{\"BuyWeeklyLimit\":1000}")
				&& !BotOk(new GamerFarm.Config.BotConfig(), "{\"PointsOk\":true}"));

			// ── the dashboard password from there: a first one no (it would lock the owner out); changing it only with the current one; removing it never ──
			MethodInfo passwordAllowed = typeof(GamerFarm.Web.WebHost).GetMethod("FarmPasswordAllowed", Inst)!;
			var farmCtx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
			farmCtx.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
			farmCtx.Items[GamerFarm.Web.WebHost.FarmKey] = new GamerFarm.Web.WebHost.FarmSession("x");
			bool Pw(string json) => passwordAllowed.Invoke(web, [farmCtx, System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject()]) != null;
			bool firstOne = Pw("{\"WebPassword\":\"a-first-password\"}");
			mgr.Global.WebPassword = "the-current-password";
			bool noCurrent = Pw("{\"WebPassword\":\"a-new-password\"}");
			bool wrongCurrent = Pw("{\"WebPassword\":\"a-new-password\",\"CurrentPassword\":\"guess\"}");
			bool rightCurrent = Pw("{\"WebPassword\":\"a-new-password\",\"CurrentPassword\":\"the-current-password\"}");
			bool removing = Pw("{\"WebPassword\":\"\\u0000clear\",\"CurrentPassword\":\"the-current-password\"}");
			bool untouched = Pw("{\"WebPassword\":\"\",\"BackupAuto\":true}");
			mgr.Global.WebPassword = "";
			web.ClearLockouts();
			Check("farm.gamer.mom: a first dashboard password is never set from there; an existing one changes only with the current one; it's never removed from there",
				!firstOne && !noCurrent && !wrongCurrent && rightCurrent && !removing && untouched, $"{firstOne} {noCurrent} {wrongCurrent} {rightCurrent} {removing} {untouched}");
			Check("farm.gamer.mom: a password changed from there signs every browser out, its own pairing too, and hands it no dashboard session",
				Src("src/GamerFarm/Web/WebHost.cs").Contains("fresh = string.IsNullOrEmpty(savedPassword) || IsFarm(ctx) ? null : NewSession(ctx, KeyOf(savedPassword));", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Web/WebHost.cs").Contains("SaveSessions();\n\n\t\t// 1.9.2: the pages paired at farm.gamer.mom too.\n\t\tForgetFarm();", StringComparison.Ordinal));

			// ── the wrong origin with a token, and a password set ──
			Answer evilToken = await Send("GET", "/api/status", origin: "https://evil.example", token: token);
			mgr.Global.WebPassword = "a-long-dashboard-password";
			Answer noOrigin = await Send("GET", "/api/status", origin: null, token: token);
			Answer stillFarm = await Send("GET", "/api/status", token: token);
			mgr.Global.WebPassword = "";
			Check("farm.gamer.mom: its token from another website is refused, and with a password it isn't a dashboard sign-in either",
				evilToken.Code == System.Net.HttpStatusCode.Forbidden && noOrigin.Code == System.Net.HttpStatusCode.Unauthorized && stillFarm.Code == System.Net.HttpStatusCode.OK,
				$"{evilToken.Code} {noOrigin.Code} {stillFarm.Code}");

			// ── the dashboard's own sign-in, as a home server's relay uses it: unchanged, and never mixed up with these tokens ──
			mgr.Global.WebPassword = "a-long-dashboard-password";
			Answer signIn = await Send("POST", "/api/login", origin: null, json: "{\"Password\":\"a-long-dashboard-password\"}",
				more: req => req.Headers.TryAddWithoutValidation("X-Forwarded-For", "192.168.1.5"));
			string session = (string?) signIn.Json?["token"] ?? "";
			Check("1.9.1 sign-in: POST /api/login with the password answers {ok, token}, as before - through a local relay too",
				signIn.Code == System.Net.HttpStatusCode.OK && (signIn.Json as System.Text.Json.Nodes.JsonObject)?.Select(static kv => kv.Key).Order().SequenceEqual(["ok", "token"]) == true
				&& (bool?) signIn.Json?["ok"] == true && session.Length > 0, signIn.Body);
			List<string> notReached = [];

			foreach (string r in reads) {
				Answer a = await Send("GET", r, origin: null, token: session);

				if (a.Code != System.Net.HttpStatusCode.OK) {
					notReached.Add($"{r}: {a.Code}");
				}
			}

			foreach ((string path, string json) in new[] { ("/api/command", "{\"Line\":\"status\"}"), ("/api/command/history", "{\"Lines\":[\"status\"]}"), ("/api/bots/main/stop", "{}") }) {
				Answer a = await Send("POST", path, origin: null, token: session, json: json);

				if (a.Code != System.Net.HttpStatusCode.OK) {
					notReached.Add($"POST {path}: {a.Code}");
				}
			}

			Answer sessionAuth = await Send("GET", "/api/auth", origin: null, token: session);
			Check("1.9.1 sign-in: its Bearer token still reaches every route it reached (Steam Guard codes on the Authenticator page included)",
				notReached.Count == 0 && ((string?) sessionAuth.Json?["Accounts"]?[0]?["Code"])?.Length == 5, string.Join("; ", notReached));
			Answer sessionAsFarm = await Send("GET", "/api/status", token: session);
			Answer farmAsSession = await Send("GET", "/api/status", origin: null, token: token);
			Check("1.9.1 sign-in: a dashboard session is no farm.gamer.mom token, and a farm.gamer.mom token is no dashboard session",
				sessionAsFarm.Code == System.Net.HttpStatusCode.Unauthorized && farmAsSession.Code == System.Net.HttpStatusCode.Unauthorized, $"{sessionAsFarm.Code} {farmAsSession.Code}");
			Answer wrongPw = await Send("POST", "/api/login", origin: null, json: "{\"Password\":\"nope\"}");
			Check("1.9.1 sign-in: a wrong password answers as before", wrongPw.Code == System.Net.HttpStatusCode.Unauthorized && (string?) wrongPw.Json?["error"] == "wrong password", wrongPw.Body);
			mgr.Global.WebPassword = "";

			// ── kept over a restart ──
			tokensField.SetValue(web, null);
			Check("farm.gamer.mom: a paired page stays paired over a restart (read back from disk)", (await Send("GET", "/api/status", token: token)).Code == System.Net.HttpStatusCode.OK);
			Answer listed = await Local("GET", "/api/visitors");
			string pageId = (string?) listed.Json?["FarmPages"]?[0]?["Id"] ?? "";
			Check("farm.gamer.mom: it shows on the Phone page's list, with its device and an id to revoke it by",
				(bool?) listed.Json?["FarmOn"] == true && pageId.Length == 12 && listed.Json?["FarmPages"] is System.Text.Json.Nodes.JsonArray { Count: 1 }, listed.Body);

			// ── deny, expiry, the limits ──
			(string id2, _) = await Ask();
			await Local("POST", "/api/farm/answer", $"{{\"Id\":\"{id2}\",\"Approve\":false}}");
			Check("farm.gamer.mom: turned down at the app, the page is told so, and gets nothing", (string?) (await Poll(id2)).Json?["State"] == "denied");
			(string id3, _) = await Ask();
			Answer fourth = await Send("POST", "/api/farm/pair", json: "{}");
			Check("farm.gamer.mom: a few pair requests a minute, no more", id3.Length == 32 && fourth.Code == System.Net.HttpStatusCode.TooManyRequests && (string?) fourth.Json?["error"] == "slow",
				$"{fourth.Code} {fourth.Body}");
			var pairs = (System.Collections.IList) typeof(GamerFarm.Web.WebHost).GetField("_farmPairs", Inst)!.GetValue(web)!;
			var asks = typeof(GamerFarm.Web.WebHost).GetField("_farmAsks", Inst)!.GetValue(web)!;
			object pending3 = pairs.Cast<object>().Single(p => (string) p.GetType().GetProperty("Id")!.GetValue(p)! == id3);
			pending3.GetType().GetField("<Expires>k__BackingField", Inst)!.SetValue(pending3, DateTime.UtcNow.AddSeconds(-1));
			Check("farm.gamer.mom: a request runs out after its 5 minutes - gone, and not on the banner",
				(string?) (await Poll(id3)).Json?["State"] == "expired" && pairs.Count == 0 && (await Local("GET", "/api/status")).Json?["FarmPairs"] == null);
			asks.GetType().GetMethod("Clear")!.Invoke(asks, null);
			List<string> held = [];

			for (int i = 0; i < GamerFarm.Web.FarmWeb.MaxPending; i++) {
				asks.GetType().GetMethod("Clear")!.Invoke(asks, null);
				held.Add((await Ask()).Id);
			}

			asks.GetType().GetMethod("Clear")!.Invoke(asks, null);
			Answer busy = await Send("POST", "/api/farm/pair", json: "{}");
			Check("farm.gamer.mom: at most 5 wait at once", held.All(static h => h.Length == 32) && busy.Code == System.Net.HttpStatusCode.TooManyRequests && (string?) busy.Json?["error"] == "busy"
				&& pairs.Count == GamerFarm.Web.FarmWeb.MaxPending, $"{busy.Code}");

			// ── revoking, and signing everyone out ──
			Answer revoked = await Local("POST", "/api/farm/revoke", $"{{\"Id\":\"{pageId}\"}}");
			Check("farm.gamer.mom: Revoke on the Phone page takes it back at once", (bool?) revoked.Json?["ok"] == true
				&& (await Send("GET", "/api/status", token: token)).Code == System.Net.HttpStatusCode.Unauthorized);
			asks.GetType().GetMethod("Clear")!.Invoke(asks, null);
			pairs.Clear();
			(string id4, _) = await Ask();
			await Local("POST", "/api/farm/answer", $"{{\"Id\":\"{id4}\",\"Approve\":true}}");
			string token2 = (string?) (await Poll(id4)).Json?["Token"] ?? "";
			Answer ownRevoke = await Send("POST", "/api/farm/revoke", token: token2, json: "{\"Id\":\"nothing\"}");
			Check("farm.gamer.mom: the page can give its own access back", token2.Length == 64 && (bool?) ownRevoke.Json?["ok"] == true
				&& (await Send("GET", "/api/status", token: token2)).Code == System.Net.HttpStatusCode.Unauthorized);
			asks.GetType().GetMethod("Clear")!.Invoke(asks, null);
			(string id5, _) = await Ask();
			await Local("POST", "/api/farm/answer", $"{{\"Id\":\"{id5}\",\"Approve\":true}}");
			string token3 = (string?) (await Poll(id5)).Json?["Token"] ?? "";
			bool before = (await Send("GET", "/api/status", token: token3)).Code == System.Net.HttpStatusCode.OK;
			await Local("POST", "/api/visitors/signout", "{}");
			Check("farm.gamer.mom: Sign every device out takes every paired page with it, file and all",
				before && (await Send("GET", "/api/status", token: token3)).Code == System.Net.HttpStatusCode.Unauthorized
				&& !File.Exists(Path.Combine(root, "config", "state", "farm-tokens.json")));

			// ── where "open the dashboard" goes: this PC's own for setting up, farm.gamer.mom after ──
			string local = $"http://127.0.0.1:{port}/";
			string farmPage = $"https://farm.gamer.mom/?port={port}";
			PropertyInfo steamId = typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!;
			PropertyInfo qr = typeof(GamerFarm.Core.Bot).GetProperty("QrChallenge")!;
			FieldInfo guard = typeof(GamerFarm.Core.Bot).GetField("_guardPrompt", Inst)!;
			FieldInfo sentAt = typeof(GamerFarm.Web.WebHost).GetField("_farmSentAt", Inst)!;
			Check("open the dashboard: an account never signed in here yet (setting up) opens this PC's own", web.OpenUrl == local, web.OpenUrl);
			steamId.SetValue(main, 76561198000000777UL);
			Check("open the dashboard: once an account is set up it opens farm.gamer.mom, with this dashboard's port", web.OpenUrl == farmPage && web.Url == local, web.OpenUrl);
			qr.SetValue(main, "https://s.team/q/1/2");
			Check("open the dashboard: an account waiting on its QR code opens this PC's own", web.OpenUrl == local, web.OpenUrl);
			qr.SetValue(main, null);
			guard.SetValue(main, "Steam Guard code for main");
			Check("open the dashboard: an account waiting on a Steam Guard code opens this PC's own", web.OpenUrl == local, web.OpenUrl);
			guard.SetValue(main, null);
			mgr.Global.FarmWebAllowed = false;
			Check("open the dashboard: with the switch off, always this PC's own - as in 1.9.1; 'dashboard' says nothing more",
				web.OpenUrl == local && GamerFarm.Commands.FarmDashboardLine(mgr.Global).Length == 0);
			mgr.Global.FarmWebAllowed = true;
			Check("open the dashboard: 'dashboard' lists the farm.gamer.mom address too", GamerFarm.Commands.FarmDashboardLine(mgr.Global).Contains($"https://farm.gamer.mom/?port={mgr.Global.WebPort}", StringComparison.Ordinal));
			sentAt.SetValue(web, DateTime.UtcNow - GamerFarm.Web.FarmWeb.GiveUpAfter - TimeSpan.FromSeconds(5));
			Check("open the dashboard: opened there a few minutes ago and nothing paired since (no internet, a blocked browser) - this PC's own next time",
				web.OpenUrl == local, web.OpenUrl);
			Check("open the dashboard: every opener goes through it - the tray, the window's button, opening on start, a second launch, 'add'",
				Src("src/GamerFarm/Program.cs").Contains("Commands.DashboardUrl = () => web?.OpenUrl ?? \"\";", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Program.cs").Contains("tray = StartTray(manager, () => web?.OpenUrl ?? \"\");", StringComparison.Ordinal)
				&& !Src("src/GamerFarm/Program.cs").Contains("OpenBrowser(web.Url)", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Windows/MainWindow.cs").Contains("string url = Commands.DashboardUrl?.Invoke() is { Length: > 0 } open ? open : _url();", StringComparison.Ordinal));

			// ── switched off again: a paired page can't get in ──
			asks.GetType().GetMethod("Clear")!.Invoke(asks, null);
			(string id6, _) = await Ask();
			await Local("POST", "/api/farm/answer", $"{{\"Id\":\"{id6}\",\"Approve\":true}}");
			string token4 = (string?) (await Poll(id6)).Json?["Token"] ?? "";
			mgr.Global.FarmWebAllowed = false;
			Answer offAgain = await Send("GET", "/api/status", token: token4);
			Check("farm.gamer.mom: switched off, even a paired page is turned away as any website is",
				token4.Length == 64 && offAgain.Code == System.Net.HttpStatusCode.Forbidden && offAgain.H("Access-Control-Allow-Origin").Length == 0, $"{offAgain.Code}");
			mgr.Global.FarmWebAllowed = true;
			Check("farm.gamer.mom: ...and on again, it's still paired", (await Send("GET", "/api/status", token: token4)).Code == System.Net.HttpStatusCode.OK);
			Check("open the dashboard: with a browser paired, farm.gamer.mom again", web.OpenUrl == farmPage, web.OpenUrl);
		} finally {
			if (web != null) {
				await web.DisposeAsync();
			}

			currentWeb.SetValue(null, realWeb);
			GamerFarm.Config.Live.Global = wasLive;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			GamerFarm.Core.Visitors.Reload();
			GamerFarm.Log.Suppressed = wasSuppressed;
			TestTemp.Gone(root);

			if (!hadWww && Directory.Exists(servedWww) && !Directory.EnumerateFileSystemEntries(servedWww).Any()) {
				try { Directory.Delete(servedWww); } catch (IOException) { /* the next build's */ }
			}
		}
	}
}

/// <summary>
/// 2.0.2: one-time sign-in links (Web/WebHostSignInLink.cs). A real dashboard with a password on a free port, nothing but this
/// PC's loopback. Who may ask for one, what the code is, that it works once and for 60 seconds, that the browser gets exactly
/// a password sign-in's session (cookie, Phone page, sign out everywhere), that the redirect drops the code, that a wrong one
/// counts towards the lockout, and that from outside it follows the password's rules.
/// </summary>
static class SignInLinkChecks {
	sealed record Answer(System.Net.HttpStatusCode Code, string Body, Dictionary<string, string> Headers, List<string> Cookies) {
		public string H(string name) => Headers.TryGetValue(name, out string? v) ? v : "";
		public System.Text.Json.Nodes.JsonNode? Json { get { try { return System.Text.Json.Nodes.JsonNode.Parse(Body); } catch { return null; } } }
		public string? Cookie(string name) => Cookies.FirstOrDefault(c => c.StartsWith(name + "=", StringComparison.Ordinal));
	}

	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");
		const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
		const string Password = "a-long-dashboard-password";

		// ── what's written, checked as written ──
		string link = Src("src/GamerFarm/Web/WebHostSignInLink.cs");
		Check("sign-in link: the code is 32 random bytes, URL-safe, kept only as a hash",
			link.Contains("Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32))", StringComparison.Ordinal)
			&& link.Contains("new SignInLink(CodeHash(code), now.AddSeconds(SignInLinkSeconds), PasswordKey)", StringComparison.Ordinal)
			&& GamerFarm.Web.WebHost.SignInLinkSeconds == 60 && GamerFarm.Web.WebHost.SignInLinksKept is > 0 and <= 5);
		Check("sign-in link: compared in constant time, against every waiting link",
			link.Contains("if (CryptographicOperations.FixedTimeEquals(l.Hash, hash)) {", StringComparison.Ordinal)
			&& !link.Contains("break;", StringComparison.Ordinal));
		Check("sign-in link: from outside with the Telegram code on, it asks for the code - as the right password does",
			link.Contains("if (NeedsCode(internet)) {\n\t\t\tGiveBack(attempt);\n\t\t\tstring? challenge = await SendCodeAsync(ip, thisPc, device, link.Key, ctx.RequestAborted, link: true)", StringComparison.Ordinal)
			&& Src("src/GamerFarm/wwwroot/app.js").Contains("if (what === 'code') {\n    loginChallenge = a;", StringComparison.Ordinal));
		Check("sign-in link: the lockout and the brake are checked before the code is looked at, and a wrong one is counted",
			link.IndexOf("Reserve(ip, thisPc, internet, device)", StringComparison.Ordinal) is > 0 and int reserveAt
			&& reserveAt < link.IndexOf("TakeSignInCode(typed)", StringComparison.Ordinal)
			&& link.Contains("CountFailure(attempt, Visitors.What.WrongCode, link: true);", StringComparison.Ordinal));
		Check("sign-in link: farm.gamer.mom can't ask for one - the route, the handler and 'dashboard link' from its Console",
			GamerFarm.Web.FarmWeb.RouteAccess("POST", "/api/signin-link") == GamerFarm.Web.FarmWeb.Access.Refused
			&& link.Contains("if (IsFarm(ctx) || !Authorised(ctx)) {", StringComparison.Ordinal)
			&& !GamerFarm.Web.FarmWeb.CommandAllowed(null, "dashboard link") && !GamerFarm.Web.FarmWeb.CommandAllowed(null, "link link")
			&& GamerFarm.Web.FarmWeb.CommandAllowed(null, "dashboard"));
		Check("sign-in link: Steam chat can't ask for one ('dashboard' is refused there whole)", GamerFarm.Commands.SteamChatRefuses("dashboard"));
		string reply = "A sign-in link for the dashboard - it works once, for 60 seconds:\n  On the PC itself: http://127.0.0.1:7242/?signin=Ab3_-xYz0123456789abcdefghijklmnopqrstuvwxy";
		List<string> logged = GamerFarm.Commands.ReplyForLog("dashboard link", reply);
		Check("sign-in link: 'dashboard link' never puts the code in the log file",
			logged.Count == 2 && !string.Join("\n", logged).Contains("Ab3_-xYz", StringComparison.Ordinal) && string.Join("\n", logged).Contains("signin=*****", StringComparison.Ordinal),
			string.Join(" | ", logged));
		Check("sign-in link: the log says how it signed in, in plain words",
			Src("src/GamerFarm/Core/Visitors.cs").Contains("\"dashboard: signed in with a sign-in link from {0} ({1}, {2})\"", StringComparison.Ordinal));
		Check("sign-in link: 'dashboard link' is in the command list and the docs",
			GamerFarm.Commands.All.Single(static c => c.Name == "dashboard").Args.Contains("link", StringComparison.Ordinal)
			&& Src("docs/COMMANDS.md").Contains("dashboard link", StringComparison.Ordinal)
			&& Src("docs/dashboard.md").Contains("POST /api/signin-link", StringComparison.Ordinal));

		// ── a real dashboard ──
		string realRoot = GamerFarm.Config.ConfigStore.Root;
		GamerFarm.Config.GlobalConfig wasLive = GamerFarm.Config.Live.Global;
		PropertyInfo currentWeb = typeof(GamerFarm.Web.WebHost).GetProperty("Current")!;
		object? realWeb = currentWeb.GetValue(null);
		Func<string>? wasUrl = GamerFarm.Commands.DashboardUrl;
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		string root = Path.Combine(Path.GetTempPath(), "nf-signin-" + Guid.NewGuid().ToString("N"));
		string servedWww = Path.Combine(AppContext.BaseDirectory, "wwwroot");
		bool hadWww = Directory.Exists(servedWww);
		Directory.CreateDirectory(Path.Combine(root, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		GamerFarm.Core.Visitors.Reload();
		System.Net.Sockets.TcpListener free = new(System.Net.IPAddress.Loopback, 0);
		free.Start();
		int port = ((System.Net.IPEndPoint) free.LocalEndpoint).Port;
		free.Stop();
		GamerFarm.Web.WebHost? web = null;

		try {
			var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig {
				WebEnabled = true, WebHost = "127.0.0.1", WebPort = port, WebPassword = Password, FarmWebAllowed = true, WebRemoteAccess = false
			});
			GamerFarm.Config.Live.Global = mgr.Global;
			web = new GamerFarm.Web.WebHost(mgr, mgr.Global);
			bool started = (bool) await (Task<bool>) typeof(GamerFarm.Web.WebHost).GetMethod("StartAsync", Inst, [typeof(string), typeof(int)])!.Invoke(web, ["127.0.0.1", port])!;
			Check("sign-in link: the dashboard starts for the checks", started);
			using HttpClient http = new(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false }) { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(15) };

			async Task<Answer> Send(string method, string path, string? token = null, string? json = null, string? from = null, string? cookie = null, string? origin = null) {
				using HttpRequestMessage req = new(new HttpMethod(method), path);

				if (token != null) {
					req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
				}

				if (from != null) {
					req.Headers.TryAddWithoutValidation("X-Forwarded-For", from);
				}

				if (cookie != null) {
					req.Headers.TryAddWithoutValidation("Cookie", cookie);
				}

				if (origin != null) {
					req.Headers.TryAddWithoutValidation("Origin", origin);
					req.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "cross-site");
				}

				if (json != null) {
					req.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
				}

				using HttpResponseMessage r = await http.SendAsync(req);
				Dictionary<string, string> h = new(StringComparer.OrdinalIgnoreCase);

				foreach (var kv in r.Headers.Concat(r.Content.Headers)) {
					h[kv.Key] = string.Join(", ", kv.Value);
				}

				List<string> cookies = r.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? set) ? [.. set] : [];

				return new Answer(r.StatusCode, await r.Content.ReadAsStringAsync(), h, cookies);
			}

			Task<Answer> Mint(string? token, string? cookie = null) => Send("POST", "/api/signin-link", token: token, json: "{}", cookie: cookie);
			Task<Answer> Open(string code, string? from = null) => Send("GET", "/?signin=" + Uri.EscapeDataString(code), from: from);
			string CodeOf(Answer a) => (string?) a.Json?["code"] ?? "";
			string SaidOf(Answer a) => System.Text.RegularExpressions.Regex.Match(a.Body, "data-signin=\"([^\"]*)\"").Groups[1].Value;
			string CookieValue(string setCookie) => setCookie.Split(';')[0];
			string CookieFlags(string setCookie) => string.Join(";", setCookie.Split(';').Skip(1).Select(static p => p.Trim().ToLowerInvariant()).Where(static p => !p.StartsWith("expires=", StringComparison.Ordinal)).Order());
			var failures = (System.Collections.IDictionary) typeof(GamerFarm.Web.WebHost).GetField("_failures", Inst)!.GetValue(web)!;
			int FailuresFrom(string ip) => failures.Contains(ip) ? (int) failures[ip]!.GetType().GetField("Item1")!.GetValue(failures[ip])! : 0;

			// ── who may ask ──
			Answer noOne = await Mint(null);
			Answer junk = await Mint("not-a-session");
			Check("sign-in link: nobody signed in can't ask for one", noOne.Code == System.Net.HttpStatusCode.Unauthorized && junk.Code == System.Net.HttpStatusCode.Unauthorized,
				$"{noOne.Code} {junk.Code}");
			Answer login = await Send("POST", "/api/login", json: $"{{\"Password\":\"{Password}\"}}");
			string session = (string?) login.Json?["token"] ?? "";
			string passwordCookie = login.Cookie("gamerfarm") ?? "";
			Check("sign-in link: (the password signs in, as the relay does it)", session.Length > 0 && passwordCookie.Length > 0, login.Body);
			Answer minted = await Mint(session);
			string code = CodeOf(minted);
			Check("sign-in link: a Bearer session gets {code, path, expiresIn} - exactly those, path /?signin=<code>, 60 seconds",
				minted.Code == System.Net.HttpStatusCode.OK
				&& (minted.Json as System.Text.Json.Nodes.JsonObject)?.Select(static kv => kv.Key).SequenceEqual(["code", "path", "expiresIn"]) == true
				&& (string?) minted.Json?["path"] == "/?signin=" + code && (int?) minted.Json?["expiresIn"] == 60, minted.Body);
			Check("sign-in link: the code is 128+ bits, URL-safe",
				code.Length >= 22 && code.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') && System.Buffers.Text.Base64Url.DecodeFromChars(code).Length >= 16, code.Length.ToString());
			Answer byCookie = await Mint(null, CookieValue(passwordCookie));
			Check("sign-in link: a dashboard session by its cookie can ask too", byCookie.Code == System.Net.HttpStatusCode.OK && CodeOf(byCookie).Length > 0 && CodeOf(byCookie) != code);

			// farm.gamer.mom: a page paired the real way, asking with its own token.
			Answer pair = await Send("POST", "/api/farm/pair", json: "{}", origin: GamerFarm.Web.FarmWeb.SiteOrigin);
			string pairId = (string?) pair.Json?["Id"] ?? "";
			await Send("POST", "/api/farm/answer", token: session, json: $"{{\"Id\":\"{pairId}\",\"Approve\":true}}");
			string farmToken = (string?) (await Send("GET", "/api/farm/pair/" + pairId, origin: GamerFarm.Web.FarmWeb.SiteOrigin)).Json?["Token"] ?? "";
			Answer farmStatus = await Send("GET", "/api/status", token: farmToken, origin: GamerFarm.Web.FarmWeb.SiteOrigin);
			Answer farmMint = await Send("POST", "/api/signin-link", token: farmToken, json: "{}", origin: GamerFarm.Web.FarmWeb.SiteOrigin);
			Answer farmMintBare = await Mint(farmToken);
			Answer farmCmd = await Send("POST", "/api/command", token: farmToken, json: "{\"Line\":\"dashboard link\"}", origin: GamerFarm.Web.FarmWeb.SiteOrigin);
			Check("sign-in link: a farm.gamer.mom token is refused - from its page, sent bare, and as 'dashboard link' in its Console",
				farmToken.Length > 0 && farmStatus.Code == System.Net.HttpStatusCode.OK
				&& farmMint.Code == System.Net.HttpStatusCode.Forbidden && farmMintBare.Code == System.Net.HttpStatusCode.Unauthorized
				&& farmCmd.Code == System.Net.HttpStatusCode.Forbidden && !farmMint.Body.Contains("signin=", StringComparison.Ordinal) && !farmCmd.Body.Contains("signin=", StringComparison.Ordinal),
				$"{farmToken.Length} {farmStatus.Code} {farmMint.Code} {farmMintBare.Code} {farmCmd.Code}");

			// ── opening it ──
			Answer opened = await Open(code);
			string linkCookie = opened.Cookie("gamerfarm") ?? "";
			Check("sign-in link: a right code redirects to / - the code in neither the address nor anything sent back",
				opened.Code == System.Net.HttpStatusCode.Redirect && opened.H("Location") == "/" && !opened.Body.Contains(code, StringComparison.Ordinal)
				&& opened.H("Cache-Control").Contains("no-store", StringComparison.Ordinal), $"{opened.Code} {opened.H("Location")}");
			Check("sign-in link: ...with exactly the cookie a password sign-in gets - the same name and flags",
				linkCookie.Length > 0 && CookieFlags(linkCookie) == CookieFlags(passwordCookie) && CookieFlags(linkCookie).Contains("httponly", StringComparison.Ordinal)
				&& CookieFlags(linkCookie).Contains("samesite=strict", StringComparison.Ordinal) && CookieValue(linkCookie) != CookieValue(passwordCookie),
				$"{CookieFlags(linkCookie)} / {CookieFlags(passwordCookie)}");
			Answer withCookie = await Send("GET", "/api/status", cookie: CookieValue(linkCookie));
			Answer staleAndCookie = await Send("GET", "/api/status", token: "an-old-token-from-before", cookie: CookieValue(linkCookie));
			Check("sign-in link: the session works - and a page still holding an old token gets in by the cookie beside it",
				withCookie.Code == System.Net.HttpStatusCode.OK && staleAndCookie.Code == System.Net.HttpStatusCode.OK, $"{withCookie.Code} {staleAndCookie.Code}");
			GamerFarm.Core.Visitors.Visit newest = GamerFarm.Core.Visitors.Recent(1)[0];
			Answer visitors = await Send("GET", "/api/visitors", token: session);
			Check("sign-in link: it's listed among the visitors as a sign-in",
				newest.What == GamerFarm.Core.Visitors.What.SignedIn && newest.Ip == "127.0.0.1"
				&& (string?) visitors.Json?["Visits"]?[0]?["Kind"] == "SignedIn", $"{newest.What} {newest.Ip}");
			Answer again = await Open(code);
			Check("sign-in link: it works once - the second time it's the sign-in page saying it ran out, no cookie",
				again.Code == System.Net.HttpStatusCode.OK && SaidOf(again) == "expired" && again.Cookie("gamerfarm") == null
				&& again.H("Content-Type").StartsWith("text/html", StringComparison.Ordinal), $"{again.Code} [{SaidOf(again)}]");
			Answer head = await Send("HEAD", "/?signin=" + CodeOf(byCookie));
			Answer afterHead = await Open(CodeOf(byCookie));
			Check("sign-in link: a HEAD (a link preview) doesn't use it up", head.Code == System.Net.HttpStatusCode.OK && afterHead.Code == System.Net.HttpStatusCode.Redirect, $"{head.Code} {afterHead.Code}");
			web.ClearLockouts();

			// Run out: 60 seconds after it was made.
			string late = CodeOf(await Mint(session));
			var links = (System.Collections.IList) typeof(GamerFarm.Web.WebHost).GetField("_signInLinks", Inst)!.GetValue(web)!;
			object waiting = links[links.Count - 1]!;
			waiting.GetType().GetField("<Expires>k__BackingField", Inst)!.SetValue(waiting, DateTime.UtcNow.AddSeconds(-1));
			Answer expired = await Open(late);
			Check("sign-in link: after its 60 seconds it's run out", SaidOf(expired) == "expired" && expired.Cookie("gamerfarm") == null, $"{expired.Code} [{SaidOf(expired)}]");
			Answer empty = await Send("GET", "/?signin=");
			Check("sign-in link: an empty or made-up one is no sign-in either", SaidOf(empty) == "expired" && SaidOf(await Open("x" + code)) == "expired" && empty.Cookie("gamerfarm") == null);
			web.ClearLockouts();

			// Only a few wait at once: the oldest goes.
			List<string> many = [];
			for (int i = 0; i <= GamerFarm.Web.WebHost.SignInLinksKept; i++) {
				many.Add(CodeOf(await Mint(session)));
			}
			Check("sign-in link: only a few wait at once - one more drops the oldest",
				links.Count == GamerFarm.Web.WebHost.SignInLinksKept && SaidOf(await Open(many[0])) == "expired" && (await Open(many[^1])).Code == System.Net.HttpStatusCode.Redirect, links.Count.ToString());
			web.ClearLockouts();

			// ── the lockout: a wrong link counts as a wrong password does, in the same count ──
			const string Phone = "192.168.2.23";
			string kept = CodeOf(await Mint(session));
			await Open("wrong-one", Phone);
			await Open(code, Phone);   // used already
			int afterTwo = FailuresFrom(Phone);
			for (int i = 0; i < 3; i++) {
				await Send("POST", "/api/login", json: "{\"Password\":\"guess\"}", from: Phone);
			}
			Answer lockedOut = await Open(kept, Phone);
			Check("sign-in link: a wrong or used one counts towards the address's lockout, together with wrong passwords",
				afterTwo == 2 && FailuresFrom(Phone) == 5 && SaidOf(lockedOut).StartsWith("locked:", StringComparison.Ordinal) && lockedOut.Cookie("gamerfarm") == null,
				$"{afterTwo} {FailuresFrom(Phone)} [{SaidOf(lockedOut)}]");
			Answer lockedPw = await Send("POST", "/api/login", json: $"{{\"Password\":\"{Password}\"}}", from: Phone);
			Check("sign-in link: ...and once locked out, the right password is refused there too", lockedPw.Code == System.Net.HttpStatusCode.TooManyRequests, lockedPw.Code.ToString());
			web.ClearLockouts();
			Answer fromPhone = await Open(kept, Phone);
			Check("sign-in link: a link opened while locked out isn't used up - after the lockout it works, from home",
				fromPhone.Code == System.Net.HttpStatusCode.Redirect && GamerFarm.Core.Visitors.Recent(1)[0] is { What: GamerFarm.Core.Visitors.What.SignedIn, Ip: Phone, Where: "home" },
				$"{fromPhone.Code}");

			// ── revoked ──
			Answer before = await Send("GET", "/api/status", cookie: CookieValue(fromPhone.Cookie("gamerfarm") ?? ""));
			string unopened = CodeOf(await Mint(session));
			await Send("POST", "/api/visitors/signout", token: session, json: "{}");
			Answer afterOut = await Send("GET", "/api/status", cookie: CookieValue(fromPhone.Cookie("gamerfarm") ?? ""));
			Check("sign-in link: 'sign out everywhere' signs its session out, and a link not opened yet goes with it",
				before.Code == System.Net.HttpStatusCode.OK && afterOut.Code == System.Net.HttpStatusCode.Unauthorized && SaidOf(await Open(unopened)) == "expired",
				$"{before.Code} {afterOut.Code}");
			web.ClearLockouts();
			session = (string?) (await Send("POST", "/api/login", json: $"{{\"Password\":\"{Password}\"}}")).Json?["token"] ?? "";
			string beforeChange = CodeOf(await Mint(session));
			mgr.Global.WebPassword = "another-long-dashboard-password";
			Answer afterChange = await Open(beforeChange);
			mgr.Global.WebPassword = Password;
			Check("sign-in link: made before the password changed, it signs nobody in", SaidOf(afterChange) == "expired" && afterChange.Cookie("gamerfarm") == null, $"{afterChange.Code}");
			web.ClearLockouts();
			session = (string?) (await Send("POST", "/api/login", json: $"{{\"Password\":\"{Password}\"}}")).Json?["token"] ?? "";

			// ── from outside: the password's rules ──
			const string Away = "203.0.113.9";
			FieldInfo shut = typeof(GamerFarm.Web.WebHost).GetField("_internetShut", Inst)!;
			FieldInfo paused = typeof(GamerFarm.Web.WebHost).GetField("_internetPausedUntil", Inst)!;
			string outside = CodeOf(await Mint(session));
			shut.SetValue(web, true);
			Answer whileShut = await Open(outside, Away);
			Answer pwWhileShut = await Send("POST", "/api/login", json: $"{{\"Password\":\"{Password}\"}}", from: Away);
			shut.SetValue(web, false);
			Check("sign-in link: with Open from anywhere switched itself off, a link from outside doesn't open it - as the password doesn't",
				whileShut.Code == System.Net.HttpStatusCode.Forbidden && whileShut.Cookie("gamerfarm") == null && pwWhileShut.Code != System.Net.HttpStatusCode.OK,
				$"{whileShut.Code} {pwWhileShut.Code}");
			paused.SetValue(web, DateTime.UtcNow.AddMinutes(30));
			Answer whilePaused = await Open(outside, Away);
			Answer pwWhilePaused = await Send("POST", "/api/login", json: $"{{\"Password\":\"{Password}\"}}", from: Away);
			paused.SetValue(web, DateTime.MinValue);
			Check("sign-in link: with signing in from outside paused, it doesn't open either (and isn't used up)",
				SaidOf(whilePaused).StartsWith("locked:", StringComparison.Ordinal) && whilePaused.Cookie("gamerfarm") == null && pwWhilePaused.Code == System.Net.HttpStatusCode.TooManyRequests,
				$"[{SaidOf(whilePaused)}] {pwWhilePaused.Code}");
			Answer awayOpen = await Open(outside, Away);
			Check("sign-in link: with nothing in the way and no Telegram code to ask for, from outside it signs in as the password would - noted as the internet",
				awayOpen.Code == System.Net.HttpStatusCode.Redirect && GamerFarm.Core.Visitors.Recent(1)[0] is { What: GamerFarm.Core.Visitors.What.SignedIn, Ip: Away, Where: "internet" },
				$"{awayOpen.Code}");
			await Open("wrong-from-outside", Away);
			var misses = (System.Collections.ICollection) typeof(GamerFarm.Web.WebHost).GetField("_internetMisses", Inst)!.GetValue(web)!;
			Check("sign-in link: a wrong one from outside counts towards the internet brake, as a wrong password does", misses.Count == 1 && FailuresFrom(Away) == 1, $"{misses.Count} {FailuresFrom(Away)}");
			web.ClearLockouts();

			// ── 'dashboard link', for everybody: console, Telegram, Discord ──
			GamerFarm.Commands.DashboardUrl = () => web.Url;
			string said = await GamerFarm.Commands.RunLoggedAsync(mgr, "dashboard link", "telegram");
			System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(said, $@"http://127\.0\.0\.1:{port}/\?signin=([A-Za-z0-9_\-]+)");
			Answer fromCommand = m.Success ? await Open(m.Groups[1].Value) : new Answer((System.Net.HttpStatusCode) 0, "", [], []);
			Check("sign-in link: 'dashboard link' gives a working link at the dashboard's own address",
				m.Success && fromCommand.Code == System.Net.HttpStatusCode.Redirect && said.Contains("60", StringComparison.Ordinal), said);
			GamerFarm.Commands.DashboardUrl = () => "";
			Check("sign-in link: 'dashboard link' with no dashboard running says so", !(await GamerFarm.Commands.RunLoggedAsync(mgr, "dashboard link", "console")).Contains("signin=", StringComparison.Ordinal));
		} finally {
			if (web != null) {
				await web.DisposeAsync();
			}

			GamerFarm.Commands.DashboardUrl = wasUrl;
			currentWeb.SetValue(null, realWeb);
			GamerFarm.Config.Live.Global = wasLive;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			GamerFarm.Core.Visitors.Reload();
			GamerFarm.Log.Suppressed = wasSuppressed;
			TestTemp.Gone(root);

			if (!hadWww && Directory.Exists(servedWww) && !Directory.EnumerateFileSystemEntries(servedWww).Any()) {
				try { Directory.Delete(servedWww); } catch (IOException) { /* the next build's */ }
			}
		}
	}
}

/// <summary>
/// 2.0.6: a market request as the search page address it was written as. The price book asks a search through the new
/// page's own query (/market/actions?q=Search&amp;qp=[...]); the pretend markets read it back as
/// /market/search?appid=..&amp;category_..=..&amp;q=..&amp;sort=..&amp;dir=..&amp;start=..&amp;count=.. - anything else as it is.
/// </summary>
static class SteamSearch {
	public static string PathAndQuery(HttpRequestMessage r) => PathAndQuery(r.RequestUri!);

	public static string PathAndQuery(Uri u) {
		string pq = u.PathAndQuery;
		if (!pq.StartsWith(GamerFarm.Core.MarketSearch.Action, StringComparison.Ordinal)) return pq;
		var q = System.Text.Json.Nodes.JsonNode.Parse(Uri.UnescapeDataString(pq[GamerFarm.Core.MarketSearch.Action.Length..]))![0]!;
		var sb = new System.Text.StringBuilder("/market/search?appid=" + (uint) q["appid"]!);
		foreach (var f in q["filters"]!.AsObject()) foreach (var t in f.Value!.AsArray()) sb.Append($"&category_{f.Key}={Uri.EscapeDataString((string) t!)}");
		if ((string?) q["strQuery"] is { } w) sb.Append("&q=" + Uri.EscapeDataString(w));
		if (q["sort"] is { } so) sb.Append($"&sort={(int) so}");
		if (q["direction"] is { } d) sb.Append($"&dir={(int) d}");
		sb.Append($"&start={(int) q["start"]!}&count={(int) q["count"]!}");
		return sb.ToString();
	}

	public static string Path(HttpRequestMessage r) { string p = PathAndQuery(r); int i = p.IndexOf('?'); return i < 0 ? p : p[..i]; }

	public static string Query(HttpRequestMessage r) { string p = PathAndQuery(r); int i = p.IndexOf('?'); return i < 0 ? "" : p[i..]; }

	public static bool IsSearch(HttpRequestMessage r) => PathAndQuery(r).StartsWith("/market/search", StringComparison.Ordinal);
}

/// <summary>2.1.2: the market's answers by address - every read noted, with the page it was asked from.</summary>
sealed class UrlMarketWeb(Func<Uri, string?> answer) : GamerFarm.Core.IMarketWeb {
	public List<string> Reads { get; } = [];

	public Task<string?> GetAsync(Uri url, CancellationToken ct) {
		Reads.Add(url.AbsoluteUri);
		return Task.FromResult(answer(url));
	}

	public Task<string?> GetFromAsync(Uri url, Uri referer, CancellationToken ct) {
		Reads.Add($"{url} from {referer}");
		return Task.FromResult(answer(url));
	}

	public Task<(string? Body, bool Sent)> PostAsync(Uri url, Dictionary<string, string> form, Uri? referer, CancellationToken ct) => Task.FromResult<(string?, bool)>((null, false));
	public string SessionId => "fake";
	public bool CanConfirm => false;
	public Task<(bool Ok, IReadOnlyList<GamerFarm.Core.Confirmations.Item> Items)> ConfirmationsAsync(CancellationToken ct) => Task.FromResult<(bool, IReadOnlyList<GamerFarm.Core.Confirmations.Item>)>((false, []));
	public Task<bool> ActAsync(GamerFarm.Core.Confirmations.Item item, bool accept, CancellationToken ct) => Task.FromResult(false);
	public Task DelayAsync(TimeSpan wait, CancellationToken ct) => Task.CompletedTask;
}
