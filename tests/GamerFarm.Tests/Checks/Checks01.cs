using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── Hour targets ─────────────────────────────────────────────────────────────
internal static void Block001() {
	var ht = GamerFarm.Modules.HourTargets.Parse("730:100@2026-12-01, 440:50; junk, 0:5, 570:x, 730:9, 620:40@nope");
	Check("targets: parse, skip junk + dupes, bad date = no date", ht.Count == 3 && ht[0] == new GamerFarm.Modules.HourTargets.Target(730, 100, new DateTime(2026, 12, 2))
		&& ht[1] == new GamerFarm.Modules.HourTargets.Target(440, 50, null) && ht[2].AppId == 620 && ht[2].By == null, string.Join(" | ", ht));
	var now = new DateTime(2026, 11, 2);
	var p1 = GamerFarm.Modules.HourTargets.Of(ht[0], 70 * 60, now);
	Check("targets: 30h left over 30 days = 60 min a day", p1.MinutesLeft == 1800 && Math.Abs(p1.DailyMinutesNeeded - 60) < 0.01 && !p1.Done && !p1.Late, $"{p1}");
	var p2 = GamerFarm.Modules.HourTargets.Of(ht[0], 101 * 60, now);
	Check("targets: past the hours = done", p2.Done && p2.MinutesLeft == 0);
	var p3 = GamerFarm.Modules.HourTargets.Of(ht[0], 60, new DateTime(2026, 12, 3));
	Check("targets: after the date and short = late", p3.Late && !p3.Done);
	Check("targets: no date = no daily pace", GamerFarm.Modules.HourTargets.Of(ht[1], 0, now).DailyMinutesNeeded == 0);
}

// ── drops on a human-mode account: goes first in the sittings, never a grind ─────────────────────────────
internal static void Block002() {
	var cfg = new GamerFarm.Config.BotConfig { LegitMode = true, FarmCards = false, FarmCardsWhen = GamerFarm.Modules.FarmWhen.Night };
	var bot = new GamerFarm.Core.Bot("droptest", cfg);
	bot.StopDropsFirst();   // a leftover state file from an earlier run
	Check("drops: nothing running by default", !bot.DropsFirstActive && bot.EffectiveFarmWhen == GamerFarm.Modules.FarmWhen.Night && !bot.EffectiveFarmCards);
	Check("drops: starts", bot.StartDropsFirst(460920, 2) && bot.DropsFirstActive && bot.DropsFirstApp == 460920 && bot.DropsFirstWant == 2);
	Check("drops: an account set to night-only (or off) farms in some sittings while it runs",
		bot.EffectiveFarmWhen == GamerFarm.Modules.FarmWhen.Mixed && bot.EffectiveFarmCards);
	Check("drops: it is NOT a grind", !bot.Grinding);
	bot.CountDropsFirst(730, 1);
	Check("drops: a card from another game doesn't count", bot.DropsFirstGot == 0);
	bot.CountDropsFirst(460920, 1);
	Check("drops: a card from the game counts", bot.DropsFirstGot == 1 && bot.DropsFirstActive);
	bot.CountDropsFirst(460920, 5);
	Check("drops: ends once they're all in, and hands back the account's own schedule",
		!bot.DropsFirstActive && bot.DropsFirstApp == 0 && bot.EffectiveFarmWhen == GamerFarm.Modules.FarmWhen.Night && !bot.EffectiveFarmCards);

	cfg.FarmCardsWhen = GamerFarm.Modules.FarmWhen.Day;
	bot.StartDropsFirst(460920, 1);
	Check("drops: an account farming in every sitting keeps doing that", bot.EffectiveFarmWhen == GamerFarm.Modules.FarmWhen.Day);
	bot.StopDropsFirst();
	Check("drops: off stops it", !bot.DropsFirstActive);
}

// ── ban watch: reading Steam's answers ────────────────────────────────────────────────────────────────────
internal static void Block003() {
	// The shapes below are cut from real profiles (old: 1 VAC + 1 game ban; kylro: 1 game ban; new: clean).
	const string oldHtml = """<div class="profile_header"></div><div class="profile_ban_status"> <div class="profile_ban">1 VAC ban on record<span class="profile_ban_info"> | <a href="https://help.steampowered.com/faqs/view/647C-5CC1-7EA9-3C29">Info</a></span></div> <div class="profile_ban">1 game ban on record<span class="profile_ban_info"> | <a href="#">Info</a></span></div> 1759 day(s) since last ban</div>""";
	const string kylroHtml = """<div class="profile_header"></div><div class="profile_ban_status"><div class="profile_ban">1 game ban on record<span class="profile_ban_info"> | <a href="#">Info</a></span></div>3138 day(s) since last ban</div>""";
	const string cleanHtml = """<div class="profile_header"></div><div class="commentthread_comment_text">lol he got community banned</div>""";
	const string multiHtml = """<div class="profile_header"></div><div class="profile_ban_status"><div class="profile_ban">Multiple VAC bans on record</div>Currently trade banned 12 day(s) since last ban</div>""";
	const string noticeHtml = """<div class="error_ctn"><h3>This account has been community banned.</h3></div>""";
	var bw = GamerFarm.Modules.BanWatch.ParseProfile(oldHtml);
	Check("bans: old - 1 VAC, 1 game ban, 1759 days", bw is { Vac: 1, Game: 1, Community: false, Economy: "none", DaysSinceLast: 1759 }, $"{bw}");
	var bk = GamerFarm.Modules.BanWatch.ParseProfile(kylroHtml);
	Check("bans: kylro - 1 game ban, no VAC", bk is { Vac: 0, Game: 1, DaysSinceLast: 3138 }, $"{bk}");
	var bc = GamerFarm.Modules.BanWatch.ParseProfile(cleanHtml);
	Check("bans: clean - and a comment saying 'community banned' is not a ban", bc is { Any: false, Community: false }, $"{bc}");
	var bm = GamerFarm.Modules.BanWatch.ParseProfile(multiHtml);
	Check("bans: 'Multiple' counts as at least 2; a trade ban is seen", bm is { Vac: 2, TradeBanned: true }, $"{bm}");
	Check("bans: Steam's community-ban notice page", GamerFarm.Modules.BanWatch.ParseProfile(noticeHtml) is { Community: true });
	Check("bans: a login page or error says nothing", GamerFarm.Modules.BanWatch.ParseProfile("<html>Sign In</html>") == null);

	Check("bans: summary reads plainly", GamerFarm.Modules.BanWatch.Summary(bw).ToString() == "1 VAC, 1 game ban(s) · last one 1759 day(s) ago", GamerFarm.Modules.BanWatch.Summary(bw).ToString());
}

// ── confirmations: reading Steam's list ─────────────────────────────────────────────────────────────────
internal static void Block004() {
	const string list = """{"success":true,"conf":[{"type":3,"type_name":"Market Listing","id":"13011","creator_id":"4444","nonce":"99001","creation_time":1790000100,"cancel":"Cancel","accept":"List","icon":"https://img/a.png","multi":false,"headline":"Rust card","summary":["$0.12 ($0.10)"]},{"type":2,"type_name":"Trade Offer","id":"13010","creator_id":"7788990011","nonce":"99000","creation_time":1790000000,"cancel":"Cancel","accept":"Send Offer","icon":"https://avatars/x.jpg","multi":false,"headline":"kylro","summary":["You will give up your 3 items","You will receive 1 item"]}]}""";
	var (ok, err, items) = GamerFarm.Core.Confirmations.Parse(list);
	Check("confirmations: both read, oldest first", ok && items.Count == 2 && items[0].Id == 13010 && items[1].Id == 13011, $"{err} {items.Count}");
	Check("confirmations: a trade carries its offer id, type and wording", items[0] is { Type: 2, CreatorId: 7788990011, Nonce: 99000, Headline: "kylro" } && items[0].Summary.Count == 2 && items[0].TypeName == "Trade Offer");
	Check("confirmations: a market listing carries its price line", items[1] is { Type: 3 } && items[1].Summary[0].Contains("0.12"));
	Check("confirmations: an empty list is fine", GamerFarm.Core.Confirmations.Parse("""{"success":true,"conf":[]}""") is (true, _, { Count: 0 }));
	Check("confirmations: needauth is a clear failure", GamerFarm.Core.Confirmations.Parse("""{"success":false,"needauth":true}""") is (false, var e1, _) && e1.Length > 0);
	Check("confirmations: a refusal keeps Steam's message", GamerFarm.Core.Confirmations.Parse("""{"success":false,"message":"Invalid authenticator"}""") is (false, "Invalid authenticator", _));
	Check("confirmations: an HTML page is not a list", GamerFarm.Core.Confirmations.Parse("<html>login</html>") is (false, _, _));
}

// ── authenticator maths, against the published test values of steamguard-cli and ArchiSteamFarm ─────────
internal static void Block005() {
	Check("2fa: confirmation key (steamguard-cli vector)", GamerFarm.Core.MobileAuth.Confirmation("GQP46b73Ws7gr8GmZFR0sDuau5c=", 1617591917, "conf") == "NaL8EIMhfy/7vBounJ0CvpKbrPk=");
	Check("2fa: confirmation key (ASF vector, t=1337)", GamerFarm.Core.MobileAuth.Confirmation("qrg+wW8/u/TDt2i/+FQuPhuVrmY=", 1337, "conf") == "mYbCKs8ZvsVN2odCMxpvidrIu1c=");
	Check("2fa: confirmation key (ASF vector, t=1723332288)", GamerFarm.Core.MobileAuth.Confirmation("qrg+wW8/u/TDt2i/+FQuPhuVrmY=", 1723332288, "conf") == "hpZUxyNgwBvtKPROvedjuvVPQiE=");
	string? c1 = GamerFarm.Core.MobileAuth.GenerateCode("KDHC3rsY8+CmiswnXJcE5e5dRfd=", 1337), c2 = GamerFarm.Core.MobileAuth.GenerateCode("KDHC3rsY8+CmiswnXJcE5e5dRfd=", 1723332288);
	Check("2fa: sign-in code (ASF vectors)", c1 == "47J4D" && c2 == "JQ3HQ", $"{c1} {c2}");
}

// ── which games an account is banned in (Steam's help site, the account's own view) ──────────────────────
internal static void Block006() {
	const string vacPage = """
<div class="help_issue_details"><div class="vac_ban_header">Bans applied by VAC or Valve Anti-Cheat</div>
<div class="refund_info_box"><div><span class="help_highlight_text">Counter-Strike 2</span></div><a href="https://help.steampowered.com/en/wizard/HelpWithGame/?appid=730">Help</a></div></div>
<div class="help_issue_details"><div class="vac_ban_header">Bans applied by the Game Developer</div>
<div class="refund_info_box"><div><span class="help_highlight_text">Counter-Strike 2</span></div><a href="https://help.steampowered.com/en/wizard/HelpWithGame/?appid=730&amp;issueid=131">Help</a></div>
<div class="refund_info_box"><div><span class="help_highlight_text">Some Game</span></div><a href="https://help.steampowered.com/en/wizard/HelpWithGame/?steamAppId=1234">Help</a></div>
<div class="refund_info_box"><div><span class="help_highlight_text">A BattlEye game</span></div><a href="https://www.battleye.com/support/">Visit BattlEye Support</a></div></div>
""";
	var bg = GamerFarm.Modules.BanGames.Parse(vacPage);
	Check("ban games: each banned game once (VAC and game ban on CS2 = one), BattlEye skipped", bg != null && bg.SequenceEqual([730u, 1234u]), string.Join(",", bg ?? []));
	Check("ban games: a clean account", GamerFarm.Modules.BanGames.Parse("""<div class="no_vac_bans_header">You have no bans</div>""") is { Count: 0 });
	Check("ban games: a login page says nothing", GamerFarm.Modules.BanGames.Parse("<html>Sign in</html>") == null);

	// Real pages, saved 2026-10-04 (account details replaced): a robot account's bans page, and the sign-in page the help
	// site sends a spent session to - the "30477 chars" page that was read as "wasn't the bans page" every day.
	string samples = Path.Combine(AppContext.BaseDirectory, "samples");
	string realPage = File.ReadAllText(Path.Combine(samples, "vacbans-page.html"));
	string signIn = File.ReadAllText(Path.Combine(samples, "vacbans-signin.html"));
	var real = GamerFarm.Modules.BanGames.Parse(realPage);
	Check("ban games: the real bans page - a game ban (PUBG) and a VAC ban (CS2)", real != null && real.SequenceEqual([578080u, 730u]), string.Join(",", real ?? []));
	Check("ban games: the real bans page is a signed-in one", !GamerFarm.Modules.BanGames.SignedOut(realPage));
	Check("ban games: the help site's sign-in page is not the bans page", GamerFarm.Modules.BanGames.Parse(signIn) == null);
	string said = GamerFarm.Modules.BanGames.Describe(signIn);
	Check("ban games: the sign-in page is logged by its title and as signed out, not by its length",
		said.Contains("\"Steam Help\"", StringComparison.Ordinal) && said.Contains("signed out", StringComparison.Ordinal) && !said.Contains("chars", StringComparison.Ordinal), said);

	MethodInfo expired = typeof(GamerFarm.Core.WebSession).GetMethod("IsSessionExpired", BindingFlags.NonPublic | BindingFlags.Static)!;
	bool Bounced(string url) => (bool) expired.Invoke(null, [new Uri(url)])!;
	Check("web: the help site's sign-in page (/en/login) is a spent session, like the community's /login",
		Bounced("https://help.steampowered.com/en/login?need_password=1&title=Sign+In&redir=%2Fen%2Fwizard%2FVacBans")
		&& Bounced("https://help.steampowered.com/es-419/login/") && Bounced("https://steamcommunity.com/login/home/?goto=")
		&& Bounced("https://store.steampowered.com/login/?redir=") && Bounced("https://lostauth/"));
	Check("web: ordinary pages aren't taken for a sign-in page",
		!Bounced("https://help.steampowered.com/en/wizard/VacBans") && !Bounced("https://steamcommunity.com/id/login/badges/")
		&& !Bounced("https://help.steampowered.com/en/wizard/Login_Help") && !Bounced("https://steamcommunity.com/profiles/76561190000000000/"));
}

// ── trades: who it trades with by itself, and how offers are described ───────────────────────────────────
internal static void Block007() {
	const ulong Farm1 = 76561201960265729UL, Farm2 = 76561201960265730UL, Stranger = 76561198000000123UL;
	GamerFarm.Modules.Trading Trades(string autoWith, bool fromMasters = false, string masters = "") =>
		new(new GamerFarm.Core.Bot("tradetest", new GamerFarm.Config.BotConfig { AutoTradeWith = autoWith, AcceptFromMasters = fromMasters, TradeMasters = masters }));
	GamerFarm.Core.TradeOffers.Item TCard(string name, uint n = 1) => new(753, "6", 1, 1, 0, n, "Trading Card", name, 440, true);
	GamerFarm.Core.TradeOffers.Offer Offer(ulong partner, List<GamerFarm.Core.TradeOffers.Item> give, List<GamerFarm.Core.TradeOffers.Item> get) => new(1, partner, GamerFarm.Core.TradeOffers.Active, false, null, give, get);
	var autoM = typeof(GamerFarm.Modules.Trading).GetMethod("Auto", BindingFlags.NonPublic | BindingFlags.Static)!;
	bool AutoT(GamerFarm.Modules.Trading t, GamerFarm.Core.TradeOffers.Offer o) => (bool) autoM.Invoke(null, [o, t.Allowed()])!;

	// 1.8.2: "Your other accounts" is the one list - an empty one is nobody, whatever else is set. ("Accept anything from your
	// own accounts" was carried into the list when an old file is read - ConfigStore.MigrateOwnAccounts.)
	var legacy = Trades("", fromMasters: true, masters: $"{Farm1}, {Farm2}");
	Check("trades: an empty list is nobody - \"Send items to\" never lets anyone take, even with the retired switch set",
		legacy.Allowed().Count == 0);
	Check("trades: ...and nobody at all with it off", Trades("", fromMasters: false, masters: $"{Farm1}").Allowed().Count == 0);

	var ways = Trades($"{Farm1}:to, {Farm2}:from");
	Check("trades: ':to' lets them take items", AutoT(ways, Offer(Farm1, [TCard("A")], [])));
	Check("trades: ':from' accepts what they send...", AutoT(ways, Offer(Farm2, [], [TCard("A")])));
	Check("trades: ...but never lets them take anything", !AutoT(ways, Offer(Farm2, [TCard("A")], [TCard("B")])));
	Check("trades: someone not on the list waits for you", !AutoT(ways, Offer(Stranger, [], [TCard("A")])));
	Check("trades: no suffix means both ways", Trades($"{Farm1}").Allowed()[Farm1] == GamerFarm.Modules.Trading.Way.Both);

	Check("trades: items read plainly", GamerFarm.Modules.Trading.Items([TCard("Alpha", 2), TCard("Beta")]).ToString() == "3 item(s): 2× Alpha, Beta", GamerFarm.Modules.Trading.Items([TCard("Alpha", 2), TCard("Beta")]));
	Check("trades: nothing is 'no items'", GamerFarm.Modules.Trading.Items([]).ToString() == "no items");
	// Short numbers: a number is never handed to a second offer, so a stale 'trade accept new 1' finds nothing.
	var numbering = Trades("");
	var keepM = typeof(GamerFarm.Modules.Trading).GetMethod("KeepNumbers", BindingFlags.NonPublic | BindingFlags.Instance)!;
	GamerFarm.Core.TradeOffers.Offer Live(ulong id) => new(id, Stranger, GamerFarm.Core.TradeOffers.Active, false, null, [], [TCard("A")]);
	void KeepLive(params ulong[] ids) => keepM.Invoke(numbering, [ids.Select(Live).ToList()]);
	KeepLive(9001);
	int first = numbering.NumberOf(9001);
	KeepLive();                 // it went - accepted in the Steam client, say
	KeepLive(9002);             // and a new one arrived
	int second = numbering.NumberOf(9002);
	Check("trades: the first offer is number 1", first == 1, $"{first}");
	Check("trades: a number is never reused after the list empties", second == 2, $"{second}");
	KeepLive(9004, 9003);
	Check("trades: live offers are numbered oldest first, carrying on from the last", numbering.NumberOf(9003) == 3 && numbering.NumberOf(9004) == 4,
		$"{numbering.NumberOf(9003)}, {numbering.NumberOf(9004)}");

	Check("trades: a long list is cut short",GamerFarm.Modules.Trading.Items([TCard("A"), TCard("B"), TCard("C"), TCard("D"), TCard("E")]).ToString() == "5 item(s): A, B, C and 2 more", GamerFarm.Modules.Trading.Items([TCard("A"), TCard("B"), TCard("C"), TCard("D"), TCard("E")]));
}

// ── market prices: which separator is the decimal point ───────────────────────────────────────────────────
internal static void Block008() {
	var moneyM = typeof(GamerFarm.PriceBook).GetMethod("Money", BindingFlags.NonPublic | BindingFlags.Static, [typeof(string)])!;
	decimal? Money(string text) => (decimal?) moneyM.Invoke(null, [text]);

	Check("money: $1,234.56", Money("$1,234.56") == 1234.56m, $"{Money("$1,234.56")}");
	Check("money: 1.234,56€", Money("1.234,56€") == 1234.56m, $"{Money("1.234,56€")}");
	Check("money: ¥ 1,234 has no cents - a thousands separator, not 1.234", Money("¥ 1,234") == 1234m, $"{Money("¥ 1,234")}");
	Check("money: 1.234 ₫ likewise", Money("1.234 ₫") == 1234m, $"{Money("1.234 ₫")}");
	Check("money: 0,03€", Money("0,03€") == 0.03m, $"{Money("0,03€")}");
	Check("money: $0.5 (one digit after)", Money("$0.5") == 0.5m, $"{Money("$0.5")}");
	Check("money: 12 345,67 руб.", Money("12 345,67 руб.") == 12345.67m, $"{Money("12 345,67 руб.")}");
	Check("money: 1,234,567 ₩", Money("1,234,567 ₩") == 1234567m, $"{Money("1,234,567 ₩")}");
	Check("money: plain 5", Money("5") == 5m);
	Check("money: nothing is null", Money("") == null && Money("--") == null);
}

// ── reconnects: the wait grows, and stops at five minutes ─────────────────────────────────────────────────
internal static void Block009() {
	var grownM = typeof(GamerFarm.Core.SteamMaintenance).GetMethod("Grown", BindingFlags.NonPublic | BindingFlags.Static)!;
	TimeSpan Grown(int attempt, int firstSecs) => (TimeSpan) grownM.Invoke(null, [attempt, TimeSpan.FromSeconds(firstSecs)])!;

	Check("backoff: the first try waits the ordinary wait", Grown(1, 15) == TimeSpan.FromSeconds(15));
	Check("backoff: doubles each failure", Grown(2, 15) == TimeSpan.FromSeconds(30) && Grown(4, 15) == TimeSpan.FromSeconds(120));
	Check("backoff: never past five minutes", Grown(9, 15) == TimeSpan.FromMinutes(5) && Grown(500, 15) == TimeSpan.FromMinutes(5));
}

// ── self-update: the restarted copy gets the same arguments ───────────────────────────────────────────────
internal static void Block010() {
	var quoteM = typeof(GamerFarm.Core.SelfUpdate).GetMethod("QuoteArg", BindingFlags.NonPublic | BindingFlags.Static)!;
	string Q(string a) => (string) quoteM.Invoke(null, [a])!;

	Check("relaunch: a plain flag stays as it is", Q("--no-gui") == "--no-gui");
	Check("relaunch: a path with spaces is quoted", Q(@"C:\My Files\data") == "\"C:\\My Files\\data\"", Q(@"C:\My Files\data"));
	Check("relaunch: a trailing backslash can't eat the closing quote", Q(@"C:\My Files\") == "\"C:\\My Files\\\\\"", Q(@"C:\My Files\"));
	Check("relaunch: an empty argument survives", Q("") == "\"\"");
}

// ── Discord bot: the / menu, the replies, who may run what ────────────────────────────────────────────────
internal static void Block011() {
	Type notifier = typeof(GamerFarm.Core.Notifier);
	const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
	object? Invoke(string name, params object?[] args) => notifier.GetMethod(name, Any)!.Invoke(null, args);

	foreach (bool global in new[] { true, false }) {
		string where = global ? "global" : "server";
		string json = System.Text.Json.JsonSerializer.Serialize(Invoke("DiscordCommandSet", global));
		using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(json);
		List<System.Text.Json.JsonElement> cmds = [.. doc.RootElement.EnumerateArray()];
		List<string> names = [.. cmds.Select(static c => c.GetProperty("name").GetString()!)];

		Check($"discord {where}: every name is 1-32 lowercase letters, digits, - or _",
			names.All(static n => System.Text.RegularExpressions.Regex.IsMatch(n, "^[a-z0-9_-]{1,32}$")), string.Join(", ", names));
		Check($"discord {where}: no name twice", names.Distinct().Count() == names.Count);
		Check($"discord {where}: Telegram's menu plus run and connect",
			new[] { "status", "dashboard", "cards", "human", "offers", "confirmations", "2fa", "stats", "update", "help", "run", "connect" }.All(names.Contains));
		Check($"discord {where}: descriptions 1-100 characters, options too", cmds.All(static c =>
			c.GetProperty("description").GetString()!.Length is > 0 and <= 100
			&& c.GetProperty("options").EnumerateArray().All(static o => o.GetProperty("description").GetString()!.Length is > 0 and <= 100
				&& System.Text.RegularExpressions.Regex.IsMatch(o.GetProperty("name").GetString()!, "^[a-z0-9_-]{1,32}$"))));
		Check($"discord {where}: run needs a command, connect needs a code", cmds.Any(static c => c.GetProperty("name").GetString() == "run"
				&& c.GetProperty("options")[0].GetProperty("name").GetString() == "command" && c.GetProperty("options")[0].GetProperty("required").GetBoolean())
			&& cmds.Any(static c => c.GetProperty("name").GetString() == "connect" && c.GetProperty("options")[0].GetProperty("required").GetBoolean()));
		Check($"discord {where}: the everyday ones take optional args", cmds.Where(static c => c.GetProperty("name").GetString() is not ("run" or "connect"))
			.All(static c => c.GetProperty("options")[0].GetProperty("name").GetString() == "args" && !c.GetProperty("options")[0].GetProperty("required").GetBoolean()));

		if (global) {
			Check("discord global: contexts for private chats and integration type, on every command", cmds.All(static c =>
				c.TryGetProperty("contexts", out var ctx) && ctx.EnumerateArray().Select(static x => x.GetInt32()).Contains(1)
				&& c.TryGetProperty("integration_types", out var it) && it.EnumerateArray().Select(static x => x.GetInt32()).SequenceEqual([0])));
		} else {
			Check("discord server: no contexts (servers get their own copy, so nothing shows twice)", cmds.All(static c => !c.TryGetProperty("contexts", out _)));
		}
	}

	List<string> Blocks(string text) => (List<string>) Invoke("DiscordBlocks", text)!;
	string big = string.Join("\n", Enumerable.Range(1, 900).Select(static i => $"line {i} " + new string('x', i % 70)));
	List<string> parts = Blocks(big);
	Check("discord replies: long output is split, every message within 2000", parts.Count > 1 && parts.All(static p => p.Length <= 2000), $"{parts.Count} parts, longest {parts.Max(static p => p.Length)}");
	Check("discord replies: each part is a whole code block", parts.All(static p => p.StartsWith("```text\n", StringComparison.Ordinal) && p.EndsWith("\n```", StringComparison.Ordinal)));
	string shown = string.Join("\n", parts.Select(static p => p[8..^4]));
	Check("discord replies: two messages at most, the start of the reply word for word, then how much was left off",
		(parts.Count == 2) && big.StartsWith(shown[..shown.LastIndexOf('\n')], StringComparison.Ordinal) && shown.EndsWith("type it in the dashboard's Console for the whole reply", StringComparison.Ordinal));
	List<string> oneLong = Blocks(new string('y', 5000));
	Check("discord replies: one huge line still fits", oneLong.All(static p => p.Length <= 2000));
	List<string> fence = Blocks("a ``` b");
	Check("discord replies: ``` in the output can't close the block early", fence.Count == 1 && fence[0].IndexOf("```", 8, StringComparison.Ordinal) == fence[0].Length - 3);

	string Gate(string cmd, string user, string owner) => Invoke("DiscordGate", cmd, user, owner)!.ToString()!;
	Check("discord gate: no owner yet - only /connect", Gate("status", "111", "") == "NotConnected" && Gate("connect", "111", "") == "Connect");
	Check("discord gate: the owner runs commands", Gate("status", "111", "111") == "Run" && Gate("run", "111", "111") == "Run");
	Check("discord gate: anyone else is refused", Gate("status", "222", "111") == "NotAllowed" && Gate("run", "", "111") == "NotAllowed");
	Check("discord gate: /connect is open to anyone (the code guards it)", Gate("connect", "222", "111") == "Connect");

	string code = (string) Invoke("NewDiscordCode")!;
	bool Use(string typed) => (bool) Invoke("UseDiscordCode", typed)!;
	Check("discord code: 8 characters, easy to read", code.Length == 8 && code.All(static c => "ABCDEFGHJKMNPQRSTUVWXYZ23456789".Contains(c)), code);
	Check("discord code: a wrong one fails", !Use("WRONG123"));
	Check("discord code: the right one works, typed in lower case", Use(code.ToLowerInvariant()));
	Check("discord code: and only once", !Use(code));
	string code2 = (string) Invoke("NewDiscordCode")!;
	for (int i = 0; i < 5; i++) {
		Use("NOPE" + i);
	}
	Check("discord code: five misses throw it away", !Use(code2));

	(string? Needs, string Args) Guard(string first, string rest) => ((string?, string)) Invoke("ConfirmGuard", first, rest)!;
	Check("confirm: remove without confirm is held", Guard("remove", "farm1") == ("remove", "farm1"));
	Check("confirm: 'delete' is held too (it's remove)", Guard("delete", "farm1").Needs == "remove");
	Check("confirm: exit and quit are held", Guard("exit", "").Needs == "exit" && Guard("quit", "").Needs == "exit");
	Check("confirm: with confirm it runs, confirm taken off", Guard("remove", "farm1 confirm") == (null, "farm1") && Guard("exit", "confirm") == (null, ""));
	Check("confirm: everything else runs as typed", Guard("pause", "kylro 30") == (null, "kylro 30"));
	Check("confirm: 'confirm' has to be a word of its own - '/remove autoconfirm' is held, not run as 'remove auto'", Guard("remove", "autoconfirm") == ("remove", "autoconfirm"));

	TimeSpan Retry(string body, TimeSpan? header) => (TimeSpan) Invoke("DiscordRetryAfter", body, header)!;
	Check("discord 429: waits what Discord says", Retry("{\"retry_after\": 1.5}", null) == TimeSpan.FromSeconds(1.5));
	Check("discord 429: the header when the body has none", Retry("", TimeSpan.FromSeconds(4)) == TimeSpan.FromSeconds(4));
	Check("discord 429: never silly", Retry("{\"retry_after\": 9000}", null) == TimeSpan.FromSeconds(60) && Retry("{\"retry_after\": 0}", null) == TimeSpan.FromSeconds(0.5));
}

// ── updates: skip matching, release highlights, firewall ports ──────────────────────────────────────────────
internal static void Block012() {
	Type uc = typeof(Rng).Assembly.GetType("GamerFarm.Core.UpdateCheck")!;
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	// Set the skipped version in memory only - no file is written.
	void SkipOnly(string? v) { uc.GetField("_skipped", S)!.SetValue(null, v); uc.GetField("_skipRead", S)!.SetValue(null, true); }
	bool Skipped(string tag) => (bool) uc.GetMethod("IsSkipped", S)!.Invoke(null, [tag])!;
	SkipOnly("1.4.5");
	Check("skip: the swap script's 1.4.5 matches GitHub's v1.4.5", Skipped("v1.4.5") && Skipped("1.4.5") && Skipped("V1.4.5"));
	Check("skip: a newer version isn't skipped", !Skipped("v1.4.6"));
	SkipOnly(null);
	Check("skip: nothing skipped, nothing matches", !Skipped("v1.4.5"));

	string Highlights(string body) => (string) uc.GetMethod("Highlights", S)!.Invoke(null, [body])!;
	string h = Highlights("**Discord**\r\n- A **bot** with `/status`\n- Two\n- Three\n- Four\n- Five\nnot a bullet");
	Check("highlights: first four bullets, bold and code marks gone", h == "- A bot with /status\n- Two\n- Three\n- Four", h.Replace("\n", " | "));

	Type fw = typeof(Rng).Assembly.GetType("GamerFarm.Windows.Firewall")!;
	bool Ports(string ports, int port) => (bool) fw.GetMethod("PortMatches", S)!.Invoke(null, [ports, port])!;
	Check("firewall: one port, a list, a range", Ports("7242", 7242) && Ports("80, 7242", 7242) && Ports("7000-8000", 7242));
	Check("firewall: other ports don't count", !Ports("7243", 7242) && !Ports("80,443", 7242) && !Ports("8000-9000", 7242));
}

// ── open from anywhere: UPnP against a stand-in router (the real one is never touched) ─────────────────────────
internal static async Task Block013Async() {
	Type ra = typeof(Rng).Assembly.GetType("GamerFarm.Core.RemoteAccess")!;
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	System.Net.Sockets.TcpListener fake = new(System.Net.IPAddress.Loopback, 0);
	fake.Start();
	int fport = ((System.Net.IPEndPoint) fake.LocalEndpoint).Port;
	List<string> soap = [];
	string external = "203.0.113.7";
	bool refuseLease = false;
	CancellationTokenSource stopFake = new();

	_ = Task.Run(async () => {
		while (!stopFake.IsCancellationRequested) {
			System.Net.Sockets.TcpClient client;

			try {
				client = await fake.AcceptTcpClientAsync(stopFake.Token);
			} catch {
				break;
			}

			using (client) {
				System.Net.Sockets.NetworkStream ns = client.GetStream();
				List<byte> head = [];
				byte[] one = new byte[1];

				while (!((head.Count >= 4) && (head[^4] == 13) && (head[^3] == 10) && (head[^2] == 13) && (head[^1] == 10))) {
					if (await ns.ReadAsync(one) == 0) {
						break;
					}

					head.Add(one[0]);
				}

				string headers = System.Text.Encoding.ASCII.GetString([.. head]);
				System.Text.RegularExpressions.Match lenMatch = System.Text.RegularExpressions.Regex.Match(headers, @"(?im)^Content-Length:\s*(\d+)");
				byte[] body = new byte[lenMatch.Success ? int.Parse(lenMatch.Groups[1].Value) : 0];
				int got = 0;

				while (got < body.Length) {
					int n = await ns.ReadAsync(body.AsMemory(got));

					if (n == 0) {
						break;
					}

					got += n;
				}

				string request = System.Text.Encoding.UTF8.GetString(body);
				string path = headers.Split(' ')[1];
				string status = "200 OK";
				string reply;

				if (path == "/desc.xml") {
					reply = "<?xml version=\"1.0\"?><root xmlns=\"urn:schemas-upnp-org:device-1-0\"><device><deviceList><device><deviceList><device><serviceList>"
						+ "<service><serviceType>urn:schemas-upnp-org:service:WANIPConnection:1</serviceType><controlURL>/ctl</controlURL></service>"
						+ "</serviceList></device></deviceList></device></deviceList></device></root>";
				} else {
					lock (soap) {
						soap.Add(headers + request);
					}

					if (refuseLease && request.Contains("AddPortMapping") && request.Contains("<NewLeaseDuration>3600<")) {
						status = "500 Internal Server Error";
						reply = "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><s:Fault><detail><UPnPError xmlns=\"urn:schemas-upnp-org:control-1-0\">"
							+ "<errorCode>725</errorCode><errorDescription>OnlyPermanentLeasesSupported</errorDescription></UPnPError></detail></s:Fault></s:Body></s:Envelope>";
					} else if (request.Contains("GetExternalIPAddress")) {
						reply = "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><u:GetExternalIPAddressResponse xmlns:u=\"urn:schemas-upnp-org:service:WANIPConnection:1\">"
							+ $"<NewExternalIPAddress>{external}</NewExternalIPAddress></u:GetExternalIPAddressResponse></s:Body></s:Envelope>";
					} else {
						reply = "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body/></s:Envelope>";
					}
				}

				byte[] replyBytes = System.Text.Encoding.UTF8.GetBytes(reply);
				await ns.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/xml\r\nContent-Length: {replyBytes.Length}\r\nConnection: close\r\n\r\n"));
				await ns.WriteAsync(replyBytes);
			}
		}
	});

	ra.GetProperty("GatewayForTests", S)!.SetValue(null, new Uri($"http://127.0.0.1:{fport}/desc.xml"));
	async Task Map(int port) => await (Task) ra.GetMethod("MapAsync", S)!.Invoke(null, [port])!;
	async Task Unmap() => await (Task) ra.GetMethod("RemoveAsync", S)!.Invoke(null, [false])!;
	string? Link() => (string?) ra.GetProperty("Link", S)!.GetValue(null);
	string? Problem() => (string?) ra.GetProperty("Problem", S)!.GetValue(null);
	List<string> Sent() { lock (soap) { return [.. soap]; } }

	await Map(7242);
	Check("upnp: asks the router to forward the port to this PC, for an hour", Sent().Any(r => r.Contains("#AddPortMapping\"") && r.Contains("<NewExternalPort>7242<")
		&& r.Contains("<NewInternalPort>7242<") && r.Contains("<NewInternalClient>127.0.0.1<") && r.Contains("<NewLeaseDuration>3600<") && r.Contains("<NewProtocol>TCP<")));
	Check("upnp: the link is the router's internet address", Link() == "https://203.0.113.7:7242/", Link() ?? "null");
	await Unmap();
	Check("upnp: switched off, the forward is taken away", Sent()[^1].Contains("#DeletePortMapping\"") && Sent()[^1].Contains("<NewExternalPort>7242<") && (Link() == null));

	lock (soap) { soap.Clear(); }
	refuseLease = true;
	await Map(7242);
	Check("upnp: a router that only takes permanent forwards gets one", (Sent().Count(r => r.Contains("#AddPortMapping\"")) == 2) && Sent().Any(r => r.Contains("<NewLeaseDuration>0<")) && (Link() != null));
	await Unmap();
	refuseLease = false;

	lock (soap) { soap.Clear(); }
	external = "100.72.1.9";
	await Map(7242);
	Check("upnp: an address the provider shares is said, and the forward undone", (Link() == null) && (Problem() ?? "").Contains("shared") && Sent()[^1].Contains("#DeletePortMapping\""), Problem() ?? "no problem said");

	lock (soap) { soap.Clear(); }
	external = "192.168.1.20";
	await Map(7242);
	Check("upnp: a router behind another router is said", (Link() == null) && (Problem() ?? "").Contains("behind another router"), Problem() ?? "no problem said");

	stopFake.Cancel();
	fake.Stop();
	ra.GetProperty("GatewayForTests", S)!.SetValue(null, null);
}

// ── secrets at rest: nothing saved in plain text, and plain text left by older versions gets encrypted ──────────
internal static void Block014() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-secrets-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	string cfgDir = GamerFarm.Config.ConfigStore.ConfigDir;
	bool Clear(string file, params string[] plain) { string text = File.ReadAllText(file); return plain.All(x => !text.Contains(x, StringComparison.Ordinal)); }

	try {
		File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, """
			{ "WebPassword": "plain-dash-pass-123", "TelegramBotToken": "123456789:plain-telegram-token", "DiscordBotToken": "plain-discord-bot",
			  "DiscordWebhookUrl": "https://discord.com/api/webhooks/1/plain-hook", "Rep4RepApiToken": "plain-r4r", "WebProxyPassword": "plain-proxy" }
			""");
		GamerFarm.Config.GlobalConfig g = GamerFarm.Config.ConfigStore.LoadGlobal();
		Check("secrets: global values still read right", (g.WebPassword == "plain-dash-pass-123") && (g.TelegramBotToken == "123456789:plain-telegram-token") && (g.WebProxyPassword == "plain-proxy"));
		Check("secrets: plain text in the global file is encrypted on reading", Clear(GamerFarm.Config.ConfigStore.GlobalPath,
			"plain-dash-pass-123", "plain-telegram-token", "plain-discord-bot", "plain-hook", "plain-r4r", "plain-proxy"));

		string botFile = Path.Combine(cfgDir, "alt.json");
		File.WriteAllText(botFile, """
			{ "SteamLogin": "altlogin", "SteamPassword": "plain-steam-pass", "SteamParentalCode": "7391", "SharedSecret": "plainShared=",
			  "IdentitySecret": "plainIdentity=", "AccountProxyPassword": "plain-acct-proxy" }
			""");
		Dictionary<string, GamerFarm.Config.BotConfig> bots = GamerFarm.Config.ConfigStore.LoadBots();
		Check("secrets: account values still read right", bots.TryGetValue("alt", out GamerFarm.Config.BotConfig? alt)
			&& (alt.SteamPassword == "plain-steam-pass") && (alt.SteamParentalCode == "7391") && (alt.SharedSecret == "plainShared="));
		Check("secrets: plain text in an account file is encrypted on reading (Family View PIN too)", Clear(botFile,
			"plain-steam-pass", "\"7391\"", "plainShared=", "plainIdentity=", "plain-acct-proxy"));
		GamerFarm.Config.ConfigStore.SaveBot("alt", bots["alt"]);
		Check("secrets: saving an account keeps them encrypted", Clear(botFile, "plain-steam-pass", "\"7391\"", "plainShared="));

		Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "tokens"));
		string tokenFile = Path.Combine(tmpRoot, "config", "tokens", "alt.token");
		File.WriteAllText(tokenFile, "eyAidHlwIjog-plain-refresh-token");
		Check("secrets: an old plain login token still works", GamerFarm.Core.TokenStore.Load("alt") == "eyAidHlwIjog-plain-refresh-token");
		Check("secrets: ...and is encrypted the moment it's read", Clear(tokenFile, "plain-refresh-token") && (GamerFarm.Core.TokenStore.Load("alt") == "eyAidHlwIjog-plain-refresh-token"));

		Directory.CreateDirectory(GamerFarm.Core.MaFiles.Dir);
		string maFile = GamerFarm.Core.MaFiles.PathFor("alt");
		const string maJson = """{"shared_secret":"c2hhcmVkLXNlY3JldA==","identity_secret":"aWRlbnRpdHk=","device_id":"android:1234"}""";
		File.WriteAllText(maFile, maJson);
		var first = GamerFarm.Core.MobileAuth.ReadMaFile(maFile);
		var again = GamerFarm.Core.MobileAuth.ReadMaFile(maFile);
		Check("secrets: an authenticator file in gamer.farm's folder is encrypted and still reads", (first.Shared == "c2hhcmVkLXNlY3JldA==")
			&& Clear(maFile, "c2hhcmVkLXNlY3JldA==", "aWRlbnRpdHk=") && (again.Shared == "c2hhcmVkLXNlY3JldA==") && (again.DeviceId == "android:1234"));

		string elsewhere = Path.Combine(tmpRoot, "asf", "alt.maFile");
		Directory.CreateDirectory(Path.GetDirectoryName(elsewhere)!);
		File.WriteAllText(elsewhere, maJson);
		GamerFarm.Core.MobileAuth.ReadMaFile(elsewhere);
		Check("secrets: a maFile anywhere else (ASF's folder) is never touched", File.ReadAllText(elsewhere) == maJson);

		string keysFile = Path.Combine(cfgDir, "state", "keys.json");
		Directory.CreateDirectory(Path.GetDirectoryName(keysFile)!);
		File.WriteAllText(keysFile, """[{"Key":"PLAIN-KEY12-ABCDE","AddedAt":1,"Tries":0,"NotBefore":0}]""");
		Check("secrets: queued Steam keys still load, and the file is encrypted", (GamerFarm.Core.KeyQueue.Count == 1) && Clear(keysFile, "PLAIN-KEY12-ABCDE"));
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		try {
			Directory.Delete(tmpRoot, true);
		} catch {
			// the temp folder empties itself eventually
		}
	}
}

// ── achievement order: every game - tiers, written numbers, story order, difficulty ──────────────────────────
internal static void Block015() {
	Type pacer = typeof(Rng).Assembly.GetType("GamerFarm.Modules.AchievementPacer")!;
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	GamerFarm.Core.Achievement A(string name, string display, string desc, bool unlocked = false) =>
		new() { Name = name, Display = display, Description = desc, StatId = 1, Bit = 0, Unlocked = unlocked, Protected = false };
	bool Held(string rule, GamerFarm.Core.Achievement a, List<GamerFarm.Core.Achievement> all) =>
		(bool) pacer.GetMethod(rule, S)!.Invoke(null, [a, all])!;
	bool AnyHeld(GamerFarm.Core.Achievement a, List<GamerFarm.Core.Achievement> all) =>
		Held("TierBlocked", a, all) || Held("DifficultyBlocked", a, all) || Held("StoryEndBlocked", a, all);

	var k5 = A("K5", "Sharpshooter", "Get 5 kills");
	var k10 = A("K10", "Marksman", "Get 10 kills");
	var k1000 = A("K1000", "Legend", "Get 1,000 kills");
	var kills = new List<GamerFarm.Core.Achievement> { k5, k10, k1000 };
	Check("order: 10 kills waits for 5 kills (numbers only in the description)", AnyHeld(k10, kills) && AnyHeld(k1000, kills) && !AnyHeld(k5, kills));
	kills[0] = A("K5", "Sharpshooter", "Get 5 kills", unlocked: true);
	Check("order: ...and goes once 5 kills is earned", !AnyHeld(k10, kills) && AnyHeld(k1000, kills));

	var c1 = A("C1", "Chapter One", "Finish the first chapter");
	var c2 = A("C2", "Chapter Two", "Finish the second chapter");
	Check("order: 'Chapter Two' waits for 'Chapter One' (written numbers)", AnyHeld(c2, [c1, c2]) && !AnyHeld(c1, [c1, c2]));

	var act1 = A("A1", "Act I", "Complete Act I");
	var act2 = A("A2", "Act II", "Complete Act II");
	Check("order: 'Act II' waits for 'Act I' (roman numerals)", AnyHeld(act2, [act1, act2]) && !AnyHeld(act1, [act1, act2]));

	var ch3 = A("CH3", "Into the Dark", "Complete Chapter 3");
	var end = A("END", "Credits", "Finish the game");
	Check("order: 'finish the game' waits for the chapters before it", AnyHeld(end, [ch3, end]));
	Check("order: ...and goes once they're done", !AnyHeld(end, [A("CH3", "Into the Dark", "Complete Chapter 3", unlocked: true), end]));
	var lastMission = A("M9", "The End", "Complete the final mission");
	Check("order: 'the final mission' waits for a locked 'Mission 4'", AnyHeld(lastMission, [A("M4", "Mission 4", "Complete mission 4"), lastMission]));

	var normal = A("N", "Survivor", "Complete the game on Normal");
	var hard = A("H", "Veteran Survivor", "Complete the game on Hard");
	Check("order: 'on Hard' waits for 'on Normal'", Held("DifficultyBlocked", hard, [normal, hard]) && !Held("DifficultyBlocked", normal, [normal, hard]));

	var pistol = A("P", "Gunslinger", "Kill 5 enemies with a pistol");
	var shotgun = A("SG", "Boomstick", "Kill 10 enemies with a shotgun");
	Check("order: different things with different numbers are NOT a ladder", !AnyHeld(shotgun, [pistol, shotgun]));

	var w10 = A("W10", "Quick", "Win 10 matches in under 5 minutes");
	var w20 = A("W20", "Quicker", "Win 20 matches in under 5 minutes");
	Check("order: two numbers in a line still ladder (10 before 20)", AnyHeld(w20, [w10, w20]) && !AnyHeld(w10, [w10, w20]));
	var p5k = A("P5", "Scorer", "Score 5,000 points");
	var p10k = A("P10", "High Scorer", "Score 10k points");
	Check("order: '10k' waits for '5,000'", AnyHeld(p10k, [p5k, p10k]));
}

// ── achievement hunter: rotation between games, real game length ─────────────────────────────────────────
internal static void Block016() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	MethodInfo rotate = typeof(GamerFarm.Modules.AchievementBoost).GetMethod("Rotate", S)!;
	List<uint> list = [10, 20, 30, 40, 50];
	(List<uint> Picks, int Index) Run(int size, int turns, Func<uint, bool> usable) {
		object[] a = [list, size, usable, 0, 0u];
		List<uint> picks = [];
		for (int i = 0; i < turns; i++) {
			picks.Add((uint) rotate.Invoke(null, a)!);
			a[4] = picks[^1];
		}
		return (picks, (int) a[3]);
	}
	var rot3 = Run(3, 9, _ => true).Picks;
	Check("hunter: 3 in rotation takes turns between the first 3 only", rot3.Distinct().OrderBy(x => x).SequenceEqual([10u, 20u, 30u]), string.Join(",", rot3));
	Check("hunter: never the same game twice in a row", rot3.Zip(rot3.Skip(1)).All(p => p.First != p.Second), string.Join(",", rot3));
	var resting = Run(3, 9, app => app != 20).Picks;
	Check("hunter: a resting game makes room for the next on the list", resting.Distinct().OrderBy(x => x).SequenceEqual([10u, 30u, 40u]), string.Join(",", resting));
	var one = Run(1, 4, _ => true).Picks;
	Check("hunter: 1 in rotation stays on one game", one.All(x => x == 10), string.Join(",", one));
	Check("hunter: every game resting picks nothing", Run(3, 2, _ => false).Picks.All(x => x == 0));

	MethodInfo fromMin = typeof(GamerFarm.Core.Playtime).GetMethod("FromMinutes", S)!;
	double H(long med, long avg) => (double) fromMin.Invoke(null, [med, avg])!;
	Check("playtime: the median player's hours", H(600, 600) == 10, $"{H(600, 600)}");
	Check("playtime: 60% of the average when the median undercounts a story game", H(60, 2000) == 20, $"{H(60, 2000)}");
	Check("playtime: no figures is unknown, silly ones are capped", H(0, 0) == 0 && H(1, 1) == 0.5 && H(99999, 0) == 400);

	Type pacer = typeof(Rng).Assembly.GetType("GamerFarm.Modules.AchievementPacer")!;
	MethodInfo story = pacer.GetMethod("StoryTimeAllows", S)!;
	GamerFarm.Core.Achievement A(string name, string display, string desc) =>
		new() { Name = name, Display = display, Description = desc, StatId = 1, Bit = 0, Unlocked = false, Protected = false };
	bool Ok(GamerFarm.Core.Achievement a, List<GamerFarm.Core.Achievement> all, double hours, double? typical) =>
		(bool) story.Invoke(null, [a, all, hours, typical])!;
	var end = A("END", "Credits", "Finish the game");
	Check("real length: 'finish the game' never 3 hours into a 20 hour game", !Ok(end, [end], 3, 20) && Ok(end, [end], 17, 20));
	var chapters = Enumerable.Range(1, 10).Select(i => A("C" + i, "Chapter " + i, "Complete chapter " + i)).ToList();
	Check("real length: chapter 5 of 10 needs about 40% of a 20 hour game", !Ok(chapters[4], chapters, 7, 20) && Ok(chapters[4], chapters, 8.5, 20));
	Check("real length: chapter 1 is fine early", Ok(chapters[0], chapters, 1.7, 20));
	Check("real length: unknown length holds nothing back", Ok(end, [end], 0.5, null));
	var kills = A("K", "Marksman", "Get 100 kills");
	Check("real length: non-story achievements aren't held by it", Ok(kills, [kills], 0.5, 20));
}

// ── importing from other idlers: every reader fed realistic files in a temp folder, and the one writer ──────────
// Nothing real is looked at: every place the importers search is pointed into the temp folder first, Steam's
// loginusers.vdf is a sample, and the Windows credential store is a fake that records what was asked of it.
internal static void Block017() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmp = Path.Combine(Path.GetTempPath(), "nf-import-" + Guid.NewGuid().ToString("N"));
	var places = (GamerFarm.Config.ImportPlaces.LocalAppData, GamerFarm.Config.ImportPlaces.AppData,
		GamerFarm.Config.ImportPlaces.Desktop, GamerFarm.Config.ImportPlaces.Documents, GamerFarm.Config.ImportPlaces.Downloads,
		GamerFarm.Config.ImportPlaces.SteamPath, GamerFarm.Config.ImportPlaces.ReadCredential);
	List<string> credentialAsks = [];
	string credentialJwt = "";

	string Dir(params string[] parts) { string d = Path.Combine([tmp, .. parts]); Directory.CreateDirectory(d); return d; }
	void Put(string path, string text) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, text); }
	static string B64Url(string s) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
	static string Jwt(string sub, long exp) => B64Url("{\"alg\":\"EdDSA\",\"typ\":\"JWT\"}") + "." + B64Url($"{{\"iss\":\"steam\",\"sub\":\"{sub}\",\"aud\":[\"client\",\"web\"],\"exp\":{exp}}}") + ".c2ln";
	long future = DateTimeOffset.UtcNow.AddDays(150).ToUnixTimeSeconds();
	Dictionary<string, string> Hashes(string root) => Directory.GetFiles(root, "*", SearchOption.AllDirectories)
		.ToDictionary(f => f, f => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))));
	bool Clear(string file, params string[] plain) { string text = File.ReadAllText(file); return plain.All(x => !text.Contains(x, StringComparison.Ordinal)); }
	GamerFarm.Config.ImportedAccount Acct(GamerFarm.Config.ImportScan s, string key) => s.Accounts.First(a => a.Key == key);

	try {
		GamerFarm.Config.ConfigStore.UseRoot(Dir("app"));
		GamerFarm.Config.ImportPlaces.LocalAppData = Dir("local");
		GamerFarm.Config.ImportPlaces.AppData = Dir("roaming");
		GamerFarm.Config.ImportPlaces.Desktop = Dir("desktop");
		GamerFarm.Config.ImportPlaces.Documents = Dir("documents");
		GamerFarm.Config.ImportPlaces.Downloads = Dir("downloads");
		GamerFarm.Config.ImportPlaces.SteamPath = () => Path.Combine(tmp, "steam");
		GamerFarm.Config.ImportPlaces.ReadCredential = target => {
			credentialAsks.Add(target);
			return target == "sgiuser.com.zevnda.steam-game-idler.agent"
				? System.Text.Encoding.Unicode.GetBytes(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(credentialJwt)))
				: null;
		};
		GamerFarm.Config.GlobalConfig global = GamerFarm.Config.ConfigStore.LoadGlobal();

		Put(Path.Combine(tmp, "steam", "config", "loginusers.vdf"), """
			"users"
			{
				"76561198000000009"
				{
					"AccountName"		"imelogin"
					"PersonaName"		"ime person"
					"MostRecent"		"1"
				}
				"76561198000000010"
				{
					"AccountName"		"someoneelse"
				}
			}
			""");

		// ── ArchiSteamFarm, pointed at its own folder (the installer and most people do) ──
		string asfRoot = Dir("desktop", "ASF-win-x64");
		string asf = Dir("desktop", "ASF-win-x64", "config");
		string mainToken = Jwt("76561198000000001", future);
		Put(Path.Combine(asf, "ASF.json"), """{ "Blacklist": [440, 570], "WebProxy": "http://127.0.0.1:8080", "WebProxyUsername": "pu", "WebProxyPassword": "pp", "SteamOwnerID": 0 }""");
		Put(Path.Combine(asf, "IPC.config"), "{}");
		Put(Path.Combine(asf, "main.json"), """
			{ "SteamLogin": "mainlogin", "SteamPassword": "plain-asf-pass", "PasswordFormat": 0, "Enabled": true,
			  "GamesPlayedWhileIdle": [730], "CustomGamePlayedWhileIdle": "nocat.lol", "FarmingOrders": [3], "FarmingPreferences": 32,
			  "HumanIdlerRep4RepToken": "r4r-from-asf", "GamingDeviceType": 544, "SteamUserPermissions": { "76561198000000077": 3 } }
			""");
		Put(Path.Combine(asf, "main.db"), $$"""
			{ "BackingRefreshToken": "{{mainToken}}", "FarmingBlacklistAppIDs": [10], "FarmingPriorityQueueAppIDs": [20, 30],
			  "CachedSteamParentalCode": "4321",
			  "_MobileAuthenticator": { "shared_secret": "bWFpbi1zaGFyZWQtc2VjcmV0MTI=", "identity_secret": "bWFpbi1pZGVudGl0eS1zZWNyZXQ=" } }
			""");

		// PasswordFormat 1: ASF's own AES - the IV encrypted with ECB, then CBC, under SHA-256("ArchiSteamFarm").
		string AsfAes(string plain, string key) {
			using System.Security.Cryptography.Aes aes = System.Security.Cryptography.Aes.Create();
			aes.Key = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key));
			byte[] iv = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
			byte[] head = aes.EncryptEcb(iv, System.Security.Cryptography.PaddingMode.None);
			byte[] body = aes.EncryptCbc(System.Text.Encoding.UTF8.GetBytes(plain), iv, System.Security.Cryptography.PaddingMode.PKCS7);
			return Convert.ToBase64String([.. head, .. body]);
		}

		Put(Path.Combine(asf, "aes.json"), $$"""{ "SteamLogin": "aeslogin", "SteamPassword": "{{AsfAes("aes-pass-ü1", "ArchiSteamFarm")}}", "PasswordFormat": 1, "TradingPreferences": 3, "AcceptGifts": true }""");
		Put(Path.Combine(asf, "customkey.json"), $$"""{ "SteamLogin": "customlogin", "SteamPassword": "{{AsfAes("secret-pass", "my own crypt key")}}", "PasswordFormat": 1 }""");
		Environment.SetEnvironmentVariable("NF_IMPORT_TEST_PW", "env-pass");
		Put(Path.Combine(asf, "env.json"), """{ "SteamLogin": "envlogin", "SteamPassword": "NF_IMPORT_TEST_PW", "PasswordFormat": 3 }""");
		Put(Path.Combine(asf, "noenv.json"), """{ "SteamLogin": "noenvlogin", "SteamPassword": "NF_IMPORT_TEST_UNSET", "PasswordFormat": 3 }""");
		Put(Path.Combine(asfRoot, "secrets", "pw.txt"), "file-pass\n");
		Put(Path.Combine(asf, "file.json"), """{ "SteamLogin": "filelogin", "SteamPassword": "secrets/pw.txt", "PasswordFormat": 4 }""");

		if (OperatingSystem.IsWindows()) {
			string dp = Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(System.Text.Encoding.UTF8.GetBytes("dpapi-pass"),
				System.Text.Encoding.UTF8.GetBytes("ArchiSteamFarm"), System.Security.Cryptography.DataProtectionScope.CurrentUser));
			Put(Path.Combine(asf, "dpapi.json"), $$"""{ "SteamLogin": "dpapilogin", "SteamPassword": "{{dp}}", "PasswordFormat": 2 }""");
		}

		// A maFile named by SteamID the way Steam Desktop Authenticator names them, and one half-way through ASF's own setup.
		string sdaToken = Jwt("76561198000000002", future);
		const string sdaMa = """{"shared_secret":"c2RhLXNoYXJlZC1zZWNyZXQxMjM=","identity_secret":"c2RhLWlkZW50aXR5","device_id":"android:sda","account_name":"sdalogin"}""";
		Put(Path.Combine(asf, "sda.json"), """{ "SteamLogin": "sdalogin" }""");
		Put(Path.Combine(asf, "sda.db"), $$"""{ "BackingRefreshToken": "{{sdaToken}}" }""");
		Put(Path.Combine(asf, "76561198000000002.maFile"), sdaMa);
		Put(Path.Combine(asf, "fresh.json"), """{ "SteamLogin": "freshlogin" }""");
		Put(Path.Combine(asf, "fresh.maFile.NEW"), """{"shared_secret":"ZnJlc2gtc2hhcmVkLXNlY3JldDE=","identity_secret":"ZnJlc2g=","account_name":"freshlogin"}""");
		// A login token that ran out three days ago, beside a password that still opens: the token stays behind.
		Put(Path.Combine(asf, "stale.json"), """{ "SteamLogin": "stalelogin", "SteamPassword": "stale-pass", "PasswordFormat": 0, "Enabled": true }""");
		Put(Path.Combine(asf, "stale.db"), $$"""{ "BackingRefreshToken": "{{Jwt("76561198000000005", DateTimeOffset.UtcNow.AddDays(-3).ToUnixTimeSeconds())}}" }""");

		// ── Idle Master Extended: two versions of its user.config; the newer one is the one in use ──
		string imeBase = Dir("local", "IdleMasterExtended", "IdleMasterExtended.exe_Url_4qdzmn3c1yj0mj4iuz0nqzqdm1r1cuxc");
		string UserConfig(string section, string settings) => $"""
			<?xml version="1.0" encoding="utf-8"?>
			<configuration>
			    <userSettings>
			        <{section}>
			{settings}
			        </{section}>
			    </userSettings>
			</configuration>
			""";
		Put(Path.Combine(imeBase, "1.0.0.0", "user.config"), UserConfig("IdleMasterExtended.Properties.Settings", """
			            <setting name="sort" serializeAs="String"><value>mostcards</value></setting>
			"""));
		Put(Path.Combine(imeBase, "1.2.0.0", "user.config"), UserConfig("IdleMasterExtended.Properties.Settings", """
			            <setting name="blacklist" serializeAs="Xml">
			                <value>
			                    <ArrayOfString xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
			                        <string>440</string>
			                        <string />
			                        <string>570</string>
			                    </ArrayOfString>
			                </value>
			            </setting>
			            <setting name="whitelist" serializeAs="Xml">
			                <value><ArrayOfString><string>730</string></ArrayOfString></value>
			            </setting>
			            <setting name="sort" serializeAs="String"><value>leastcards</value></setting>
			            <setting name="IdleOnlyPlayed" serializeAs="String"><value>True</value></setting>
			            <setting name="steamLoginSecure" serializeAs="String"><value>76561198000000009%7C%7CeyJhbGciOiJFZERTQSJ9.e30.sig</value></setting>
			"""));
		string imeExeDir = Dir("desktop", "IdleMasterExtended");
		Put(Path.Combine(imeExeDir, "IdleMasterExtended.exe"), "MZ");

		// ── the original Idle Master, installed by ClickOnce ──
		Put(Path.Combine(tmp, "local", "Apps", "2.0", "Data", "AB12CD34.EF5", "GH67IJ89.KL0", "idle..tion_0000000000000000_0001.0000_abcdef0123456789",
			"Data", "1.0.0.0", "user.config"), UserConfig("IdleMaster.Properties.Settings", """
			            <setting name="sort" serializeAs="String"><value>mostcards</value></setting>
			            <setting name="blacklist" serializeAs="Xml"><value><ArrayOfString><string>220</string></ArrayOfString></value></setting>
			"""));

		// ── HourBoostr, unzipped a folder down on the Desktop ──
		Put(Path.Combine(tmp, "desktop", "tools", "HourBoostr", "Settings.json"), """
			{ "Accounts": [
			    { "Details": { "Username": "boostme", "Password": "hb-pass", "LoginKey": "old-login-key" }, "ShowOnlineStatus": false, "IgnoreAccount": false, "Games": [730, 440] },
			    { "Details": { "Username": "resting", "Password": "", "LoginKey": "" }, "ShowOnlineStatus": true, "IgnoreAccount": true, "Games": [] } ],
			  "CheckForUpdates": true }
			""");
		Put(Path.Combine(tmp, "desktop", "tools", "HourBoostr", "Sentryfiles", "boostme.sentry"), "binary");

		// ── SingleBoostr ──
		Put(Path.Combine(tmp, "documents", "SingleBoostr", "Settings.json"), """
			{ "BlacklistedCardGames": [1000, 2000], "OnlyIdleGamesWithCertainMinutes": true, "NumOnlyIdleGamesWithCertainMinutes": 120, "WebSession": { "SessionID": "x" } }
			""");

		// ── Steam Game Idler 6.x ──
		string sgi = Dir("roaming", "com.zevnda.steam-game-idler", "cache");
		Put(Path.Combine(sgi, "settings.json"), """{ "agentAccounts": { "sgiuser": "SgiUser" }, "agentAccountSteamIds": { "sgiuser": "76561198000000003" }, "theme": "dark" }""");
		string sgiAcct = Dir("roaming", "com.zevnda.steam-game-idler", "cache", "76561198000000003");
		Put(Path.Combine(sgiAcct, "auto_idle.json"), """{ "games": [ { "appId": 730, "name": "CS2", "enabled": true }, { "appId": 440, "name": "TF2", "enabled": false } ] }""");
		Put(Path.Combine(sgiAcct, "card_farming_blacklist.json"), """{ "blacklist": [ { "appId": 570, "name": "Dota 2" } ] }""");
		Put(Path.Combine(sgiAcct, "card_farming_settings.json"), """{ "hoursUntilFarmable": 2, "skipNoPlaytime": true, "skipRefundableGames": true }""");
		Put(Path.Combine(sgiAcct, "max_playtime_settings.json"), """{ "per_game_max_playtime": { "730": 90, "440": 600 } }""");
		Put(Path.Combine(sgiAcct, "presence_settings.json"), """{ "customIdleStatus": "just vibing" }""");
		credentialJwt = Jwt("76561198000000003", future);

		// ── 3urobeat's steam-idler ──
		string idlerDir = Dir("downloads", "steam-idler-main");
		string secret20 = Convert.ToBase64String(Enumerable.Range(1, 20).Select(static i => (byte) i).ToArray());
		Put(Path.Combine(idlerDir, "accounts.txt"), $"// username:password:shared_secret\nidle1:pw-one\nidle2:pass:with:colons:{secret20}\n\n");
		Put(Path.Combine(idlerDir, "config.json"), """{ "playingGames": ["Idling for nocat", 730, 440], "onlinestatus": 7 }""");

		Dictionary<string, string> before = Hashes(tmp).Where(p => !p.Key.StartsWith(Path.Combine(tmp, "app"), StringComparison.OrdinalIgnoreCase))
			.ToDictionary(p => p.Key, p => p.Value);

		// ── ASF ──
		string importSrcDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
		string webSrc = File.ReadAllText(Path.Combine(importSrcDir, "Web", "WebHost.cs")).Replace("\r\n", "\n");
		string importJs = File.ReadAllText(Path.Combine(importSrcDir, "wwwroot", "app.js")).Replace("\r\n", "\n");
		string commandsText = File.ReadAllText(Path.Combine(importSrcDir, "Commands.cs")).Replace("\r\n", "\n");
		int importAt = commandsText.IndexOf("private static async Task<string> ImportAsync(", StringComparison.Ordinal);
		string importCmdSrc = importAt < 0 ? "" : commandsText[importAt..commandsText.IndexOf("private static async Task<string> ReloadAsync(", importAt, StringComparison.Ordinal)];
		var asfScan = GamerFarm.Config.IdlerImport.Scan("asf", asfRoot);
		Check("import asf: the exe folder leads to its config folder", asfScan.Found && (asfScan.Path == asf), asfScan.Path ?? "not found");
		Check("import asf: every bot, not ASF.json or IPC.config", asfScan.Accounts.Count == (OperatingSystem.IsWindows() ? 10 : 9), string.Join(",", asfScan.Accounts.Select(a => a.Key)));
		var main = Acct(asfScan, "main");
		Check("import asf: login token, password and the authenticator ASF kept in its database", (main.Token == mainToken) && (main.Config.SteamPassword == "plain-asf-pass")
			&& (main.Config.SharedSecret == "bWFpbi1zaGFyZWQtc2VjcmV0MTI=") && (main.Config.IdentitySecret == "bWFpbi1pZGVudGl0eS1zZWNyZXQ=") && (main.SteamId == "76561198000000001"));
		Check("import asf: games, farming order, blacklist and priority from the database", main.Config.IdleGames.SequenceEqual([730u]) && (main.Config.FarmingOrder == 2)
			&& main.Config.SkipUnplayedGames && main.Config.BlacklistedGames.SequenceEqual([10u]) && main.Config.PriorityGames.SequenceEqual([20u, 30u]));
		Check("import asf: the Family View PIN ASF worked out itself", main.Config.SteamParentalCode == "4321");
		Check("import asf: custom name kept, and like ASF the real game shows while farming", (main.Config.CustomGameName == "nocat.lol") && !main.Config.PlayWhileFarming);
		Check("import asf: a device it can't map is said, not guessed", main.Notes.Any(n => n.ToString().Contains("Play as if on")) && (main.Config.GameDevice == 0));
		Check("import asf: PasswordFormat 1 (ASF's AES) opens", Acct(asfScan, "aes").Config.SteamPassword == "aes-pass-ü1", Acct(asfScan, "aes").Config.SteamPassword);
		// What ASF did, copied - and a setting its file leaves out is ASF's default (off), not gamer.farm's.
		Check("import asf: donations, card swaps and gifts copied when ASF has them on", Acct(asfScan, "aes").Config is { AcceptDonations: true, AcceptFairCardSwaps: true, AcceptGifts: true, AcceptGiftedGames: true });
		Check("import asf: ...and off when ASF's file leaves them out, like ASF", main.Config is { AcceptDonations: false, AcceptFairCardSwaps: false, AcceptGifts: false, AcceptGiftedGames: false });
		var custom = Acct(asfScan, "customkey");
		Check("import asf: a custom crypt key is refused gracefully, not copied scrambled", (custom.Config.SteamPassword == "") && custom.Notes.Any(n => n.ToString().Contains("key of its own")));
		Check("import asf: PasswordFormat 3 reads the environment variable", Acct(asfScan, "env").Config.SteamPassword == "env-pass");
		Check("import asf: ...and says so when it isn't set", (Acct(asfScan, "noenv").Config.SteamPassword == "") && Acct(asfScan, "noenv").Notes.Any(n => n.ToString().Contains("NF_IMPORT_TEST_UNSET")));
		Check("import asf: PasswordFormat 4 reads the file, relative to ASF's folder", Acct(asfScan, "file").Config.SteamPassword == "file-pass");
		if (OperatingSystem.IsWindows()) {
			Check("import asf: PasswordFormat 2 (Windows protection with ASF's entropy) opens", Acct(asfScan, "dpapi").Config.SteamPassword == "dpapi-pass");
		}
		Check("import asf: a maFile named by SteamID (from the token) is found", Acct(asfScan, "sda").MaFile == sdaMa);
		Check("import asf: a .maFile.NEW is found", Acct(asfScan, "fresh").MaFile?.Contains("ZnJlc2gtc2hhcmVkLXNlY3JldDE=") == true);
		Check("import asf: global blacklist, proxy and the rep4rep token (for the add-on) offered as settings",
			asfScan.Settings.Select(s => s.Name).Order(StringComparer.Ordinal).SequenceEqual(["GlobalBlacklistedGames", "WebProxy", "rep4rep (add-on)"]), string.Join(",", asfScan.Settings.Select(s => s.Name)));
		// The dashboard's "Import from another idler": the preview is the scan as /api/import/scan sends it - whether a token,
		// a password and an authenticator are there, never the things themselves.
		System.Text.Json.JsonElement Preview(GamerFarm.Config.ImportScan s) => System.Text.Json.JsonSerializer.SerializeToElement(
			typeof(GamerFarm.Web.WebHost).GetMethod("ScanJson", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [s])!);
		System.Text.Json.JsonElement PreviewOf(System.Text.Json.JsonElement p, string key) => p.GetProperty("Accounts").EnumerateArray().First(a => a.GetProperty("Key").GetString() == key);
		System.Text.Json.JsonElement asfPreview = Preview(GamerFarm.Config.IdlerImport.Scan("asf", null));
		Check("import asf (dashboard): found by itself in the usual places, ArchiSteamFarm, every bot listed",
			asfPreview.GetProperty("Found").GetBoolean() && (asfPreview.GetProperty("Tool").GetString() == "asf") && (asfPreview.GetProperty("Path").GetString() == asf)
			&& (asfPreview.GetProperty("Accounts").GetArrayLength() == asfScan.Accounts.Count), asfPreview.GetProperty("Path").GetString() ?? "");
		System.Text.Json.JsonElement mainPreview = PreviewOf(asfPreview, "main");
		Check("import asf (dashboard): the preview says the token, password and authenticator are there - and sends none of them",
			mainPreview.GetProperty("HasToken").GetBoolean() && mainPreview.GetProperty("HasPassword").GetBoolean() && mainPreview.GetProperty("HasAuthenticator").GetBoolean()
			&& !asfPreview.GetRawText().Contains(mainToken, StringComparison.Ordinal) && !asfPreview.GetRawText().Contains("plain-asf-pass", StringComparison.Ordinal)
			&& !asfPreview.GetRawText().Contains("bWFpbi1zaGFyZWQtc2VjcmV0MTI=", StringComparison.Ordinal));
		var stale = Acct(asfScan, "stale");
		System.Text.Json.JsonElement stalePreview = PreviewOf(asfPreview, "stale");
		Check("import asf: a login token that has run out isn't brought - the preview says so, and that the password is there",
			(stale.Token == null) && (stale.SteamId == "76561198000000005") && !stalePreview.GetProperty("HasToken").GetBoolean() && stalePreview.GetProperty("HasPassword").GetBoolean()
			&& stalePreview.GetProperty("Notes").EnumerateArray().Any(static n => n.GetString()!.Contains("login token has run out", StringComparison.Ordinal)), stalePreview.GetRawText());
		Check("import asf (dashboard): the scan and the apply are the ones /api/import/scan and /api/import/apply use, and the dashboard calls those",
			webSrc.Contains("Results.Json(ScanJson(IdlerImport.Scan(tool ?? IdlerImport.Auto, path)))", StringComparison.Ordinal)
			&& webSrc.Contains("ImportScan scan = IdlerImport.Scan(body?.Tool ?? \"\", body?.Path);", StringComparison.Ordinal)
			&& webSrc.Contains("IdlerImport.Outcome outcome = IdlerImport.Apply(scan, picks, _mgr.Global, body?.Overwrite ?? false, body?.Settings);", StringComparison.Ordinal)
			&& webSrc.Contains("new IdlerImport.Pick(a.Key ?? \"\", a.Human, a.SignIn, a.SteamLogin)", StringComparison.Ordinal)
			&& importJs.Contains("post('/api/import/apply', { Tool: s.Tool, Path: s.Path, Accounts: accounts, Settings: settings })", StringComparison.Ordinal)
			&& importJs.Contains("api('/api/import/scan?tool='", StringComparison.Ordinal));
		Check("import asf (console): 'import asf [path] [force]' reads the same scan and brings every account, not in human mode",
			importCmdSrc.Contains("ImportScan scan = IdlerImport.Scan(args[0], path);", StringComparison.Ordinal)
			&& importCmdSrc.Contains("IdlerImport.Outcome outcome = IdlerImport.Apply(scan, IdlerImport.All(scan), mgr.Global, force);", StringComparison.Ordinal)
			&& GamerFarm.Config.IdlerImport.All(asfScan).All(static p => !p.Human && !p.SignIn) && (GamerFarm.Config.IdlerImport.All(asfScan).Count == asfScan.Accounts.Count));
		Check("import asf: the old /api/import/asf (unused by the dashboard since 1.4.8) is gone, with what only it used",
			!webSrc.Contains("/api/import/asf", StringComparison.Ordinal) && !importJs.Contains("/api/import/asf", StringComparison.Ordinal)
			&& (typeof(GamerFarm.Config.AsfImport).GetMethod("Preview") == null) && (typeof(GamerFarm.Config.AsfImport).GetMethod("Run") == null)
			&& (typeof(GamerFarm.Config.AsfImport).GetMethod("Detect") != null));

		var asfOut = GamerFarm.Config.IdlerImport.Apply(asfScan, [new("main", Human: true), new("sda"), new("aes")], global, settings: [0, 1, 2]);
		string mainFile = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "main.json");
		Check("import asf: only the ticked accounts are written", (asfOut.Imported == 3) && File.Exists(mainFile) && !File.Exists(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "env.json")));
		Check("import asf: password, authenticator secrets and PIN are encrypted on disk", Clear(mainFile, "plain-asf-pass", "bWFpbi1zaGFyZWQtc2VjcmV0MTI=", "bWFpbi1pZGVudGl0eS1zZWNyZXQ=", "\"4321\""));
		var loaded = GamerFarm.Config.ConfigStore.LoadBots();
		Check("import asf: ...and read back right, in human mode as ticked", (loaded["main"].SteamPassword == "plain-asf-pass") && (loaded["main"].SharedSecret == "bWFpbi1zaGFyZWQtc2VjcmV0MTI=")
			&& loaded["main"].LegitMode && (loaded["main"].GameWeights == "730:70") && (asfOut.Human.SequenceEqual(["main"])));
		Check("import asf: the login token is stored (encrypted)", (GamerFarm.Core.TokenStore.Load("main") == mainToken)
			&& Clear(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "tokens", "main.token"), mainToken));
		Check("import asf: the SteamID-named maFile kept, encrypted", File.Exists(GamerFarm.Core.MaFiles.PathFor("sda"))
			&& Clear(GamerFarm.Core.MaFiles.PathFor("sda"), "c2RhLXNoYXJlZC1zZWNyZXQxMjM=") && (GamerFarm.Core.MobileAuth.ReadMaFile(GamerFarm.Core.MaFiles.PathFor("sda")).DeviceId == "android:sda"));
		Check("import asf: global settings merged in", global.GlobalBlacklistedGames.Contains(440u) && global.GlobalBlacklistedGames.Contains(570u)
			&& (global.WebProxy == "http://127.0.0.1:8080") && (global.WebProxyPassword == "pp")
			&& (GamerFarm.Core.Secrets.Unprotect(System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "plugins", "rep4rep.settings.json")))
				.RootElement.GetProperty("ApiKey").GetString()!) == "r4r-from-asf"));
		var again = GamerFarm.Config.IdlerImport.Apply(asfScan, [new("main")], global);
		Check("import asf: importing twice leaves the account alone", (again.Imported == 0) && (again.Skipped == 1) && GamerFarm.Config.ConfigStore.LoadBots()["main"].LegitMode);
		Check("import asf: only the account ticked for human mode comes in human mode", !loaded["sda"].LegitMode && !loaded["aes"].LegitMode);
		// The console's 'import asf <folder>': the folder ASF is in, everything in it, as ImportAsync does it.
		var consoleScan = GamerFarm.Config.IdlerImport.Scan("asf", asfRoot);
		var consoleOut = GamerFarm.Config.IdlerImport.Apply(consoleScan, GamerFarm.Config.IdlerImport.All(consoleScan), global, false);
		var afterConsole = GamerFarm.Config.ConfigStore.LoadBots();
		Check("import asf (console): the rest come in, the three already here are left alone, none in human mode",
			(consoleOut.Imported == asfScan.Accounts.Count - 3) && (consoleOut.Skipped == 3) && (consoleOut.Human.Count == 0)
			&& afterConsole.ContainsKey("env") && !afterConsole["env"].LegitMode, $"{consoleOut.Imported}/{consoleOut.Skipped}");
		Check("import asf (console): the run-out token isn't stored - it signs in with its password, and the notes say why",
			(GamerFarm.Core.TokenStore.Load("stale") == null) && (afterConsole["stale"].SteamPassword == "stale-pass")
			&& consoleOut.Notes.Any(static n => n.ToString() == "stale: its ASF login token has run out, so it isn't brought over")
			&& consoleOut.Notes.Any(static n => n.ToString().StartsWith("stale: imported with its password", StringComparison.Ordinal))
			&& !consoleOut.Notes.Any(static n => n.ToString().StartsWith("stale: imported with its login token", StringComparison.Ordinal)),
			string.Join(" | ", consoleOut.Notes));
		// 'import asf <folder> force': written over what is here - the login token stored again, as the dashboard stores it.
		GamerFarm.Core.TokenStore.Clear("main");
		var forced = GamerFarm.Config.IdlerImport.Apply(consoleScan, GamerFarm.Config.IdlerImport.All(consoleScan), global, true);
		Check("import asf (console, force): every account written again, the live login token stored, the run-out one still not",
			(forced.Imported == asfScan.Accounts.Count) && (forced.Skipped == 0) && (GamerFarm.Core.TokenStore.Load("main") == mainToken)
			&& (GamerFarm.Core.TokenStore.Load("stale") == null) && forced.Notes.Any(static n => n.ToString() == "main: imported with its login token - no password needed"),
			$"{forced.Imported}/{forced.Skipped}");

		// ── Idle Master Extended ──
		var ime = GamerFarm.Config.IdlerImport.Scan("ime", null);
		Check("import ime: found in its profile folder, the newest version", ime.Found && ime.Path!.Contains("1.2.0.0"), ime.Path ?? string.Join(" | ", ime.Looked));
		var imeAcct = ime.Accounts.Single();
		Check("import ime: account name found through Steam's own list, from the cookie's SteamID only", (imeAcct.SteamLogin == "imelogin") && (imeAcct.SteamId == "76561198000000009")
			&& (imeAcct.Token == null) && !imeAcct.HasPassword);
		Check("import ime: blacklist (empty entries skipped), whitelist, order, played-only", imeAcct.Config.BlacklistedGames.SequenceEqual([440u, 570u])
			&& imeAcct.Config.IdleGames.SequenceEqual([730u]) && (imeAcct.Config.FarmingOrder == 2) && imeAcct.Config.SkipUnplayedGames);
		var fromInstaller = GamerFarm.Config.IdlerImport.FromPending(new GamerFarm.Config.PendingImport.Choice("idlemaster", imeExeDir));
		Check("import ime: the installer's 'Idle Master' with the exe folder opens Idle Master Extended", fromInstaller?.Tool == "ime", fromInstaller?.Tool ?? "null");
		Check("import ime: the exe folder still finds the settings in the profile", GamerFarm.Config.IdlerImport.Scan("ime", imeExeDir).Path == ime.Path);

		// ── the original Idle Master ──
		var im = GamerFarm.Config.IdlerImport.Scan("idlemaster", null);
		Check("import idlemaster: found under ClickOnce's Apps\\2.0", im.Found && im.Path!.Contains("idle..tion"), im.Path ?? string.Join(" | ", im.Looked));
		Check("import idlemaster: blacklist and order, no sign-in", im.Accounts.Single().Config.BlacklistedGames.SequenceEqual([220u])
			&& (im.Accounts.Single().Config.FarmingOrder == 3) && (im.Accounts.Single().SteamLogin == ""));
		var imOut = GamerFarm.Config.IdlerImport.Apply(im, [new(im.Accounts.Single().Key, SteamLogin: "typed_login")], global);
		var typed = GamerFarm.Config.ConfigStore.LoadBots().GetValueOrDefault("typed_login");
		Check("import idlemaster: a typed account name is used, and it asks for the password as usual", (imOut.Imported == 1) && (typed?.SteamLogin == "typed_login") && (typed?.SignInWithQr == false));
		var imQr = GamerFarm.Config.IdlerImport.Apply(GamerFarm.Config.IdlerImport.Scan("idlemaster", null), [new("idlemaster")], global);
		Check("import idlemaster: no name at all signs in with a QR code", (imQr.Imported == 1) && (GamerFarm.Config.ConfigStore.LoadBots().GetValueOrDefault("idlemaster")?.SignInWithQr == true));

		// ── HourBoostr ──
		var hb = GamerFarm.Config.IdlerImport.Scan("hourboostr", null);
		Check("import hourboostr: found a folder down on the Desktop", hb.Found && (hb.Accounts.Count == 2), hb.Path ?? string.Join(" | ", hb.Looked));
		var boostme = Acct(hb, "boostme");
		Check("import hourboostr: login, password, games, hidden status", (boostme.Config.SteamPassword == "hb-pass") && boostme.Config.IdleGames.SequenceEqual([730u, 440u]) && (boostme.Config.OnlineStatus == 7));
		Check("import hourboostr: an ignored account arrives switched off", !Acct(hb, "resting").Config.Enabled);
		Check("import hourboostr: the dead login keys are left behind, and it says so", hb.Notes.Any(n => n.ToString().Contains("login keys")) && (boostme.Token == null));

		// ── SingleBoostr ──
		var sb = GamerFarm.Config.IdlerImport.Scan("singleboostr", null);
		Check("import singleboostr: settings only, no account", sb.Found && (sb.Accounts.Count == 0) && (sb.Settings.Count == 2));
		var sbOut = GamerFarm.Config.IdlerImport.Apply(sb, [], global);
		Check("import singleboostr: blacklist into the global list, 120 minutes onto every account as 2 hours",
			global.GlobalBlacklistedGames.Contains(1000u) && GamerFarm.Config.ConfigStore.LoadBots().Values.All(b => Math.Abs(b.HoursUntilCardDrops - 2) < 0.01));

		// ── Steam Game Idler ──
		credentialAsks.Clear();
		var sg = GamerFarm.Config.IdlerImport.Scan("sgi", null);
		var sgUser = sg.Accounts.Single();
		Check("import sgi: account, games switched on only, blacklist, farming choices, caps, status", (sgUser.SteamLogin == "SgiUser") && sgUser.Config.IdleGames.SequenceEqual([730u])
			&& sgUser.Config.BlacklistedGames.SequenceEqual([570u]) && (Math.Abs(sgUser.Config.HoursUntilCardDrops - 2) < 0.01) && sgUser.Config.SkipUnplayedGames
			&& sgUser.Config.SkipRefundableGames && (sgUser.Config.HourTargets == "730:2, 440:10") && (sgUser.Config.CustomGameName == "just vibing"), sgUser.Config.HourTargets);
		Check("import sgi: looking never touches the credential store", credentialAsks.Count == 0);
		if (OperatingSystem.IsWindows()) {
			var sgPlain = GamerFarm.Config.IdlerImport.Apply(sg, [new("sgiuser")], global);
			Check("import sgi: not ticked - its sign-in is not read", (credentialAsks.Count == 0) && (GamerFarm.Core.TokenStore.Load("SgiUser") == null));
			var sgSigned = GamerFarm.Config.IdlerImport.Apply(sg, [new("sgiuser", SignIn: true)], global, overwrite: true);
			Check("import sgi: ticked - read once, from its own credential, and kept as the login token",
				credentialAsks.SequenceEqual(["sgiuser.com.zevnda.steam-game-idler.agent"]) && (GamerFarm.Core.TokenStore.Load("SgiUser") == credentialJwt));
		}

		// ── steam-idler ──
		var si = GamerFarm.Config.IdlerImport.Scan("steamidler", null);
		Check("import steam-idler: every line but the comment", si.Found && (si.Accounts.Count == 2), si.Path ?? string.Join(" | ", si.Looked));
		var idle2 = Acct(si, "idle2");
		Check("import steam-idler: a password with colons and the shared secret after it", (idle2.Config.SteamPassword == "pass:with:colons") && (idle2.Config.SharedSecret == secret20)
			&& (Acct(si, "idle1").Config.SteamPassword == "pw-one") && (Acct(si, "idle1").Config.SharedSecret == ""));
		Check("import steam-idler: games and the custom status from config.json", idle2.Config.IdleGames.SequenceEqual([730u, 440u]) && (idle2.Config.CustomGameName == "Idling for nocat") && (idle2.Config.OnlineStatus == 7));
		GamerFarm.Config.IdlerImport.Apply(si, GamerFarm.Config.IdlerImport.All(si), global);
		Check("import steam-idler: password and secret encrypted on disk", Clear(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "idle2.json"), "pass:with:colons", secret20));

		// ── a folder, whichever program it is ──
		(string Folder, string Tool)[] folders = [(asfRoot, "asf"), (Path.Combine(tmp, "desktop", "tools", "HourBoostr"), "hourboostr"),
			(Path.Combine(tmp, "documents", "SingleBoostr"), "singleboostr"), (Path.Combine(tmp, "roaming", "com.zevnda.steam-game-idler"), "sgi"),
			(idlerDir, "steamidler"), (Path.Combine(tmp, "local", "IdleMasterExtended"), "ime")];
		string wrong = string.Join(", ", folders.Where(f => GamerFarm.Config.IdlerImport.Scan("auto", f.Folder).Tool != f.Tool).Select(f => f.Tool));
		Check("import auto: each folder is recognised as the right program", wrong.Length == 0, wrong);
		var nothing = GamerFarm.Config.IdlerImport.Scan("auto", Dir("empty"));
		Check("import auto: an unrelated folder finds nothing, and says where it looked", !nothing.Found && nothing.Looked.SequenceEqual([Path.Combine(tmp, "empty")]));
		var notThere = GamerFarm.Config.IdlerImport.Scan("hourboostr", Dir("empty"));
		Check("import: nothing found still lists where it looked", !notThere.Found && (notThere.Looked.Count == 1));

		// ── and not one byte of any of the other programs' files changed ──
		Dictionary<string, string> after = Hashes(tmp).Where(p => before.ContainsKey(p.Key)).ToDictionary(p => p.Key, p => p.Value);
		Check("import: the other idlers' files are exactly as they were", (after.Count == before.Count) && before.All(p => after[p.Key] == p.Value)
			&& Hashes(tmp).Keys.Where(k => !k.StartsWith(Path.Combine(tmp, "app"), StringComparison.OrdinalIgnoreCase)).Count() == before.Count);
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		(GamerFarm.Config.ImportPlaces.LocalAppData, GamerFarm.Config.ImportPlaces.AppData, GamerFarm.Config.ImportPlaces.Desktop,
			GamerFarm.Config.ImportPlaces.Documents, GamerFarm.Config.ImportPlaces.Downloads, GamerFarm.Config.ImportPlaces.SteamPath,
			GamerFarm.Config.ImportPlaces.ReadCredential) = places;
		Environment.SetEnvironmentVariable("NF_IMPORT_TEST_PW", null);

		try {
			Directory.Delete(tmp, true);
		} catch {
			// the temp folder empties itself eventually
		}
	}
}

// ── start with Windows: a copy only ever removes its own entry ───────────────────────────────────────────
internal static void Block018() {
	MethodInfo exeOf = typeof(Rng).Assembly.GetType("GamerFarm.Windows.WindowsIntegration")!.GetMethod("ExeOf", BindingFlags.Static | BindingFlags.NonPublic)!;
	string E(string c) => (string) exeOf.Invoke(null, [c])!;
	Check("startup entry: the program in a quoted command", E("\"C:/Users/me/run farm/gamerFarm.exe\" --minimized") == "C:/Users/me/run farm/gamerFarm.exe");
	Check("startup entry: and in an unquoted one", E("C:/nf/gamerFarm.exe --minimized") == "C:/nf/gamerFarm.exe");
}

// ── chat replies: a long answer is two messages and a note, not a wall ────────────────────────────────────
internal static void Block019() {
	MethodInfo chat = typeof(GamerFarm.Core.Notifier).GetMethod("ChatChunks", BindingFlags.Static | BindingFlags.NonPublic)!;
	string longReply = string.Join(Environment.NewLine, Enumerable.Range(1, 520).Select(static i => $"  [x]  achievement number {i} with a long enough name"));
	var parts = (List<string>) chat.Invoke(null, [longReply, 3500])!;
	Check("chat: 520 lines arrive as 2 messages, not a dozen", parts.Count == 2, $"{parts.Count}");
	Check("chat: ...and say how much was left off", parts[^1].Contains("more line(s)"), parts[^1][^80..]);
	Check("chat: a short reply is untouched", ((List<string>) chat.Invoke(null, ["kylro: level 72", 3500])!).SequenceEqual(["kylro: level 72"]));
}

// ── review fixes: two endings, chat limits in any language ─────────────────────────────────────────────────
internal static void Block020() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	Type pacer = typeof(Rng).Assembly.GetType("GamerFarm.Modules.AchievementPacer")!;
	GamerFarm.Core.Achievement A(string name, string display, string desc) =>
		new() { Name = name, Display = display, Description = desc, StatId = 1, Bit = 0, Unlocked = false, Protected = false };
	bool EndHeld(GamerFarm.Core.Achievement a, List<GamerFarm.Core.Achievement> all) => (bool) pacer.GetMethod("StoryEndBlocked", S)!.Invoke(null, [a, all])!;
	var w1 = A("W1", "Boss One", "Defeat the final boss in World 1");
	var w2 = A("W2", "Boss Two", "Defeat the final boss in World 2");
	Check("order: two endings don't hold each other for ever", !EndHeld(w1, [w1, w2]) && !EndHeld(w2, [w1, w2]));

	MethodInfo chat = typeof(GamerFarm.Core.Notifier).GetMethod("ChatChunks", S)!;
	var rnd = new Random(7);
	string noisy = string.Join(Environment.NewLine, Enumerable.Range(0, 900).Select(i => new string('x', rnd.Next(1, 120))));
	var parts = (List<string>) chat.Invoke(null, [noisy, 1900])!;
	Check("chat: the 'more lines' note still fits under Discord's limit", parts.All(static p => p.Length + 200 <= 2000 + 100), $"longest {parts.Max(static p => p.Length)}");
}

// ── the phone: what's missing, and the links in words - the Phone page, 'dashboard' and /dashboard say the same ───
internal static void Block021() {
	Type dl = typeof(GamerFarm.Core.DashboardLinks);
	string[] Todo(GamerFarm.Core.DashboardLinks.Links l) => [.. GamerFarm.Core.DashboardLinks.Todo(l).Select(static s => s.English)];
	string TextOf(GamerFarm.Core.DashboardLinks.Links l) => (string) dl.GetMethod("Text", BindingFlags.Static | BindingFlags.NonPublic, [typeof(GamerFarm.Core.DashboardLinks.Links)])!.Invoke(null, [l])!;
	const string Home = "http://192.168.1.50:7242/";

	GamerFarm.Core.DashboardLinks.Links fresh = new("http://127.0.0.1:7242/", [Home], false, false, false, null);
	Check("phone: a fresh install needs a password and to open up, in that order",
		Todo(fresh).SequenceEqual(["set a dashboard password", "turn on Open to other devices"]), string.Join(" | ", Todo(fresh)));
	Check("phone: ...and isn't ready at home", !fresh.ReadyAtHome);

	GamerFarm.Core.DashboardLinks.Links saved = new("http://127.0.0.1:7242/", [Home], true, true, true, null, NeedsRestart: true);
	Check("phone: saved but not restarted - the restart is all that's left", Todo(saved).SequenceEqual(["restart the dashboard, so the change takes effect"]));
	Check("phone: ...and it isn't ready until it has", !saved.ReadyAtHome);

	GamerFarm.Core.DashboardLinks.Links walled = new("http://127.0.0.1:7242/", [Home], true, true, true, null, FirewallBlocks: true);
	Check("phone: the firewall is the last thing in the way", Todo(walled).SequenceEqual(["let it through Windows Firewall"]) && !walled.ReadyAtHome);

	GamerFarm.Core.DashboardLinks.Links docker = new("http://127.0.0.1:7242/", [], true, true, true, null, NeedsHomeAddress: true);
	Check("phone: in Docker it asks for GAMERFARM_HOME_ADDRESS, never a wrong address",
		Todo(docker).Count() == 1 && Todo(docker)[0].Contains("GAMERFARM_HOME_ADDRESS") && !docker.ReadyAtHome);

	GamerFarm.Core.DashboardLinks.Links ready = new("http://127.0.0.1:7242/", [Home, "http://10.0.0.5:7242/"], true, true, true, "http://203.0.113.7:7242/", RemoteOn: true);
	Check("phone: all done - nothing left, ready at home", Todo(ready).Length == 0 && ready.ReadyAtHome);

	List<GamerFarm.Core.DashboardLinks.Row> rows = GamerFarm.Core.DashboardLinks.Rows(ready, 12);
	Check("phone: rows are at home, away, this PC - with their links",
		rows.Select(static r => r.Label.English).SequenceEqual(["At home (same Wi-Fi):", "Away from home:", "On the PC itself:"])
		&& rows[0].Link == Home && rows[1].Link == "http://203.0.113.7:7242/" && rows[2].Link == "http://127.0.0.1:7242/");
	Check("phone: a working away link says to test it on mobile data", rows[1].Note.English.Contains("mobile data") && rows[0].Note.IsEmpty);

	string text = TextOf(ready);
	Check("phone: the console lists the second home address under the first", text.Contains("http://10.0.0.5:7242/") && !text.Contains("Still to do"), text.Replace(Environment.NewLine, " | "));

	GamerFarm.Core.DashboardLinks.Row awayOff = GamerFarm.Core.DashboardLinks.Rows(fresh, 12)[1];
	Check("phone: away off says how to turn it on, with the password length",
		awayOff.Link == null && awayOff.Note.ToEnglish().Contains("Open from anywhere") && awayOff.Note.ToEnglish().Contains("12+"), awayOff.Note.ToEnglish());
	Check("phone: a home link that doesn't work yet says so", GamerFarm.Core.DashboardLinks.Rows(saved, 12)[0].Note.English == "not ready yet - see below");

	GamerFarm.Core.DashboardLinks.Row asking = GamerFarm.Core.DashboardLinks.Rows(fresh with { RemoteOn = true }, 12)[1];
	GamerFarm.Core.DashboardLinks.Row refused = GamerFarm.Core.DashboardLinks.Rows(fresh with { RemoteOn = true, RemoteProblem = "your router doesn't do UPnP" }, 12)[1];
	Check("phone: away on - asking the router, then the router's answer",
		asking.Note.English.StartsWith("asking your router", StringComparison.Ordinal) && refused.Note.ToEnglish() == "not working - your router doesn't do UPnP", refused.Note.ToEnglish());

	string todoText = TextOf(fresh);
	Check("phone: the console says what's missing, one line each",
		todoText.Contains("Still to do") && todoText.Contains("- set a dashboard password") && todoText.Contains("- turn on Open to other devices"), todoText.Replace(Environment.NewLine, " | "));

	Check("said: English with the values in, whatever the language", new GamerFarm.Core.Said("{0} of {1} - {{kept}}", 3, "x").ToEnglish() == "3 of x - {kept}");

	// 2.0.9: the nocatfarm Steam group is gone; the gamer.farm group (gamer_farm) takes its place, nothing else changes.
	Check("groups (2.0.9): a new install joins the gamer.farm group", new GamerFarm.Config.GlobalConfig().GroupsToJoin == "steamcommunity.com/groups/gamer_farm");
	Check("groups (2.0.9): a saved old group becomes the new one, in any spelling, and other groups stay",
		GamerFarm.Config.GlobalConfig.WithoutOldGroup("steamcommunity.com/groups/nocatfarm") == "steamcommunity.com/groups/gamer_farm"
		&& GamerFarm.Config.GlobalConfig.WithoutOldGroup("https://steamcommunity.com/groups/nocatfarm/") == "steamcommunity.com/groups/gamer_farm"
		&& GamerFarm.Config.GlobalConfig.WithoutOldGroup("nocatfarm") == "steamcommunity.com/groups/gamer_farm"
		&& GamerFarm.Config.GlobalConfig.WithoutOldGroup("steam-cards-trade, steamcommunity.com/groups/nocatfarm") == "steam-cards-trade, steamcommunity.com/groups/gamer_farm"
		&& GamerFarm.Config.GlobalConfig.WithoutOldGroup("steamcommunity.com/groups/nocatfarm2,idle") == "steamcommunity.com/groups/nocatfarm2,idle"
		&& GamerFarm.Config.GlobalConfig.WithoutOldGroup("") == ""
		&& new GamerFarm.Config.GlobalConfig { GroupsToJoin = "groups/nocatfarm" }.GroupsToJoin == "steamcommunity.com/groups/gamer_farm"
		&& System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.GlobalConfig>("{\"GroupsToJoin\":\"steamcommunity.com/groups/nocatfarm\"}")!.GroupsToJoin == "steamcommunity.com/groups/gamer_farm");

	GamerFarm.Config.GlobalConfig g = new() { WebHost = "127.0.0.1", WebPort = 7242 };
	GamerFarm.Core.DashboardLinks.Links local = GamerFarm.Core.DashboardLinks.For(g);
	Check("phone: listening on this PC only isn't open at home", !local.OpenAtHome && !local.ListensBeyondThisPc && local.Local == "http://127.0.0.1:7242/");
	g.WebHost = "0.0.0.0";
	g.WebPassword = "a-long-test-password";
	g.WebPublicAddress = "myname.duckdns.org";
	GamerFarm.Core.DashboardLinks.Links opened = GamerFarm.Core.DashboardLinks.For(g);
	Check("phone: 0.0.0.0 with a password is open at home, and a typed public address gets the port and https (1.8.6)",
		opened.OpenAtHome && opened.ListensBeyondThisPc && opened.Outside == "https://myname.duckdns.org:7242/", opened.Outside ?? "null");

	// /dashboard on Telegram and Discord: the same three rows and the same list, in their own dress.
	MethodInfo tg = typeof(GamerFarm.Core.Notifier).GetMethod("DashboardHtml", BindingFlags.Static | BindingFlags.NonPublic)!;
	MethodInfo dc = typeof(GamerFarm.Core.Notifier).GetMethod("DashboardMarkdown", BindingFlags.Static | BindingFlags.NonPublic)!;
	string tgText = (string) tg.Invoke(null, null)!, dcText = (string) dc.Invoke(null, null)!;
	Check("phone: Telegram's /dashboard gives home, away, this PC and a link to tap",
		tgText.Contains("At home (same Wi-Fi):") && tgText.Contains("Away from home:") && tgText.Contains("On the PC itself:") && tgText.Contains("<a href=\"http://127.0.0.1:"), tgText.Replace("\n", " | "));
	Check("phone: Discord's /dashboard says the same", dcText.Contains("At home") && dcText.Contains("Away from home:") && dcText.Contains("- set a dashboard password") && dcText.Contains("<http://127.0.0.1:"), dcText.Replace("\n", " | "));
}

// ── tray icon: one id per copy, so a second copy can't take the running one's icon ────────────────────────
internal static void Block022() {
	MethodInfo idFor = typeof(Rng).Assembly.GetType("GamerFarm.Windows.TrayIcon")!.GetMethod("IconIdFor", BindingFlags.Static | BindingFlags.NonPublic)!;
	Guid Id(string exe) => (Guid) idFor.Invoke(null, [exe])!;
	Check("tray: two copies in different folders get different icons", Id("C:/a/gamerFarm.exe") != Id("C:/b/gamerFarm.exe"));
	Check("tray: the same copy always gets the same one (so its own leftover icon is cleaned up)", Id("C:/a/gamerFarm.exe") == Id("c:/A/GAMERFARM.EXE"));
}

// ── order: named missions come before "finish the campaign" (Call of Duty names them, it doesn't number them) ──
internal static void Block023() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	Type pacer = typeof(Rng).Assembly.GetType("GamerFarm.Modules.AchievementPacer")!;
	GamerFarm.Core.Achievement A(string name, string display, string desc, bool unlocked = false) =>
		new() { Name = name, Display = display, Description = desc, StatId = 1, Bit = 0, Unlocked = unlocked, Protected = false };
	bool EndHeld(GamerFarm.Core.Achievement a, List<GamerFarm.Core.Achievement> all) => (bool) pacer.GetMethod("StoryEndBlocked", S)!.Invoke(null, [a, all])!;
	var finish = A("spfinish", "Time for Pints", "Finish the Campaign on any difficulty.");
	var feud = A("contract", "Talent Acquisition", "Complete Blood Feud in Campaign on any difficulty");
	var prestige = A("dynasty", "New Dynasty", "Enter Prestige in Black Ops 7");
	var kills = A("deathrow", "Death Row", "Kill 12 enemies while descending in the panopticon in 'Operation 627'");
	Check("order: 'finish the campaign' waits for a locked named mission", EndHeld(finish, [feud, finish]));
	Check("order: ...and goes once it's done", !EndHeld(finish, [A("contract", "Talent Acquisition", "Complete Blood Feud in Campaign on any difficulty", unlocked: true), finish]));
	Check("order: multiplayer and side challenges don't hold the ending", !EndHeld(finish, [prestige, kills, finish]));
}

// ── order, checked against 77 real games' achievement lists (the wording below is theirs) ─────────────────
internal static void Block024() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	Type pacer = typeof(Rng).Assembly.GetType("GamerFarm.Modules.AchievementPacer")!;
	GamerFarm.Core.Achievement A(string display, string desc, double? pct = null, bool unlocked = false) =>
		new() { Name = display.ToUpperInvariant().Replace(' ', '_'), Display = display, Description = desc, StatId = 1, Bit = 0, Unlocked = unlocked, Protected = false, GlobalPercent = pct };
	bool Held(GamerFarm.Core.Achievement a, params GamerFarm.Core.Achievement[] others) {
		List<GamerFarm.Core.Achievement> all = [a, .. others];
		return new[] { "TierBlocked", "DifficultyBlocked", "StoryEndBlocked", "VariantBlocked" }.Any(r => (bool) pacer.GetMethod(r, S)!.Invoke(null, [a, all])!);
	}

	// A collection's label is a name: Halo 4's never waits for Halo 2's, and the 4 is not a rung.
	var h4 = A("You Had it Coming", "Halo 4: Beat the par score on every Halo 4 level.", 1.9);
	var h2 = A("Arcade Owner", "Halo 2: Beat the par score on every Halo 2 level.", 0.9);
	Check("order: 'Halo 4: ...every Halo 4 level' doesn't wait for Halo 2's (a label is a name, not a rung)", !Held(h4, h2));
	var h2easy = A("Big Green Style", "Halo 2: Complete every level of the game on Easy difficulty.", 19.6);
	var h2normal = A("Warrior", "Halo 2: Complete every level of the game on Normal difficulty.", 17.2);
	var h3easy = A("Training Wheels", "Halo 3: Complete every level of the game on Easy difficulty.", 19.4);
	Check("order: ...but Halo 2 on Normal still waits for Halo 2 on Easy", Held(h2normal, h2easy) && !Held(h3easy, h2easy, h2normal));
	var ch3 = A("Chapter III: The Descent", "Complete Chapter III: The Descent", 40);
	var ch4 = A("Chapter IV: The Bridge", "Complete Chapter IV: The Bridge", 38);
	Check("order: 'Chapter IV: The Bridge' is a step with a title, not a label - it waits for Chapter III, and holds the ending",
		Held(ch4, ch3) && !Held(ch3, ch4) && Held(A("The End", "Finish the story", 30), ch4));
	var me1 = A("Medal of Honor", "ME1: Complete the game on any difficulty", 38.4);
	Check("order: ME2's steps don't hold ME1's ending", !Held(me1, A("The Archangel", "ME2: Successfully recruit Archangel", 35.8), A("Suicide Mission", "ME2: Complete Horizon", 30)));

	// A player's level is not a story level.
	var doom = A("Knee-Deep in the Dead", "Complete the campaign on 'I'm Too Young to Die', 'Hurt Me Plenty', 'Ultra Violence', or 'Nightmare'.", 32.3);
	Check("order: 'Reach Level 5 in Multiplayer' doesn't hold 'Complete the campaign'", !Held(doom, A("Combat tested", "Reach Level 5 in Multiplayer", 8.9)));
	Check("order: 'Upgrade any weapon to level 10' doesn't hold 'Complete the game'", !Held(me1, A("Gunsmith", "ME3: Upgrade any weapon to level 10.", 4.3)));
	var tomb = A("A Survivor Is Born", "Complete the game.", 42.2);
	Check("order: 'Reach level 60 in multiplayer' doesn't hold 'Complete the game'", !Held(tomb, A("True Commitment", "Reach level 60 in multiplayer.", 1.8)));
	Check("order: ...while 'Complete Level 3' still does", Held(tomb, A("Level Three", "Complete Level 3", 50)));

	// A time limit counts down - and two ladders that disagree must not hold each other for ever.
	var sr1 = A("Speedrun 1", "Complete the game in under 10 hours", 6.6);
	var sr2 = A("Speedrun 2", "Complete the game in under 5 hours", 5.4);
	Check("order: 'in under 5 hours' waits for 'in under 10 hours', never the other way (Hollow Knight held both for ever)", Held(sr2, sr1) && !Held(sr1, sr2));
	var fast15 = A("Power Trip", "Capture the final control point within 15 seconds of your team capturing the previous control point.", 4.7);
	var fast5 = A("Five the Fast Way", "Capture the final control point within five seconds of your team capturing the previous control point.", 7.9);
	Check("order: 'within five seconds' waits for 'within 15 seconds'", Held(fast5, fast15) && !Held(fast15, fast5));

	// Named steps of the story hold its ending; side content, co-op and DLC don't.
	var ilos = A("Meritorious Service Medal", "ME1: Complete Ilos", 38.3);
	Check("order: 'ME1: Complete Ilos' holds 'ME1: Complete the game'", Held(me1, ilos) && !Held(me1, ilos with { Unlocked = true }));
	var cuphead = A("Souls Saved", "Complete the game on Normal", 17.6);
	Check("order: 'Complete the Casino' holds 'Complete the game on Normal'", Held(cuphead, A("Casino Night", "Complete the Casino", 18.6)));
	var witcher = A("Passed the Trial", "Finish the game on any difficulty.", 22.0);
	Check("order: a side contract, a trade quest, a co-op mission don't hold the ending",
		!Held(witcher, A("Ashes to Ashes", "Complete the contract on Therazane.", 19.7))
		&& !Held(A("Destiny", "Complete the Game", 37.5), A("Mark of the Trader", "Complete the Trade Sequence Quest", 21.8))
		&& !Held(A("Case Closed", "Complete the Campaign on any difficulty", 1.5), A("A Familiar Face", "Complete Exposure in Co-Op Campaign", 0.7)));
	Check("order: 'Complete all Safehouse Puzzles in Campaign' is a collection, not a step", !Held(A("Never Bury Your Enemies Alive", "Complete the campaign", 1.9), A("The Puzzles, Mason", "Complete all Safehouse Puzzles in Campaign", 1.2)));
	Check("order: 'Complete all Side Missions' is not the ending", !Held(A("Friendly Neighbourhood Spider-Man", "Complete all Side Missions", 27.1), A("Mission", "Complete Mission 5", 40)));
	Check("order: a challenge run isn't held by a named step (as likely a DLC chapter)", !Held(A("Just Get Me Outta Here", "Complete the game within 4 hours.", 7.1), A("Sleepless in Dulvey", "Complete Night Terror.", 2.9)));

	// Something from another mode, much rarer than the ending, or under the lowest rarity floor, is no step of the story:
	// Call of Duty's campaign ending waited for ever on these.
	var pints = A("Time for Pints", "Finish the Campaign on any difficulty.", 5.3);
	var campaign = A("Never Bury Your Enemies Alive", "Complete the campaign", 1.9);
	var mwz = A("The End?", "Complete Act III in MWZ", 0.7);
	var zone = A("Checking Boxes", "Complete 10 Assignments in Zone IV in Co-Op Campaign", 0.2);
	Check("order: a zombies act and a co-op zone never hold the campaign's ending", !Held(pints, mwz, zone) && !Held(campaign, mwz, zone));
	Check("order: ...while the campaign's own missions still do", Held(pints, A("Talent Acquisition", "Complete Blood Feud in Campaign on any difficulty", 2.9)));

	// Ladders: all is the top rung, a numeral at the end of a name is a tier, punctuation doesn't split one.
	var c10 = A("Off the Beaten Path", "Find 10 Collectibles", 30.5);
	var c25 = A("Collector", "Find 25 Collectibles", 4.6);
	var call = A("Every Nook and Cranny", "Find All Collectibles", 2.2);
	Check("order: 'Find All Collectibles' waits for 'Find 25 Collectibles'", Held(call, c25) && Held(call, c10) && !Held(c25, call) && Held(c25, c10));
	Check("order: 'Tome of Curses III' waits for 'Tome of Curses II'", Held(A("Tome of Curses III", "Sell the Tome of Curses III.", 17.6), A("Tome of Curses II", "Sell the Tome of Curses II.", 17.5)));
	Check("order: 'Win 142 rounds' waits for 'Win 139 Rounds.'", Held(A("Competitive Spirit", "Win 142 rounds", 5.4), A("Stand and Deliver", "Win 139 Rounds.", 5.2)));
	Check("order: 'Clear stage 1-10 ...!' waits for 'Clear stage 1-1 ....'",
		Held(A("TBH, This Game Slaps", "Clear stage 1-10 for the first time!", 100), A("Hero Out of the Taskbar", "Clear stage 1-1 for the first time.", 100)));
	Check("order: 'The D20' is a name, not rung 20 after 'The D6'", !Held(A("The D20", "The D20", 19), A("The D6", "The D6", 31.9)));

	// The same thing, harder, waits for the plain one.
	var core = A("Containment", "Contain the Citadel core.", 7.6);
	Check("order: 'Contain the Citadel core without killing any stalkers' waits for 'Contain the Citadel core'", Held(A("Pacifist", "Contain the Citadel core without killing any stalkers.", 2.0), core));
	Check("order: 'Complete the Game in Under 4 Hours' waits for 'Complete the Game'", Held(A("Look at the Time", "Complete the Game in Under 4 Hours", 1.7), A("Destiny", "Complete the Game", 37.5)));
	Check("order: 'Halo 2: Complete Delta Halo without entering a vehicle' waits for 'Halo 2: Complete Delta Halo.'",
		Held(A("Just Like Old Times", "Halo 2: Complete Delta Halo without entering a vehicle on Heroic or Legendary.", 2.4), A("Delta Halo", "Halo 2: Complete Delta Halo.", 24.8)));
	Check("order: ...but a region's 'all named locations' doesn't wait for the whole world's",
		!Held(A("Highlands Explorer", "Discovered all named locations in The Highlands, Thousand Cuts, and Wildlife Exploitation Preserve.", 8.0), A("World Traveler", "Discovered all named locations.", 3.8)));
	Check("order: a DLC's ending waits for the game's", Held(A("WHISTLEBLOWER", "Finish the Whistleblower DLC", 12.1), A("PUNISHED", "Finish the game", 25.2)) && !Held(A("PUNISHED", "Finish the game", 25.2), A("WHISTLEBLOWER", "Finish the Whistleblower DLC", 12.1)));
	Check("order: prestige waits for the level it takes", Held(A("Return of the King", "Enter Prestige 1", 5.7), A("The First Step", "Reach Level 55", 9.6)));

	// Difficulty names and medals from real games.
	Check("order: Titanfall 2's 'on Master' waits for 'on Regular'", Held(A("Legendary Pilot", "Complete the Campaign on Master", 4.0), A("Certified Pilot", "Complete the Campaign on Regular", 42.5)));
	Check("order: a gold medal waits for silver", Held(A("KILLING SPREE", "Earn a gold medal on every official survival map.", 1.5), A("LIKE LAMBS TO THE SLAUGHTER", "Earn a silver medal on every official survival map.", 1.4)));

	// Not endings at all.
	MethodInfo isEnding = pacer.GetMethod("IsEnding", S)!;
	bool Ending(string desc) => (bool) isEnding.Invoke(null, [A("x", desc)])!;
	Check("order: 'Play a complete game on 2Fort...' and 'Complete the game intro' are not endings",
		!Ending("Play a complete game on 2Fort, Dustbowl, Granary, Gravel Pit, Hydro, and Well (CP).") && !Ending("Complete the game intro by liberating Dutch’s island (Solo Campaign only).")
		&& Ending("Complete every level of the game on Easy difficulty.") && Ending("Witnessed the Epilogue"));
}

// ── import: an idler unzipped a folder or two down is found (the Docker /import mount works the same way) ──────
internal static void Block025() {
	string root = Path.Combine(Path.GetTempPath(), "nf-walk-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(root, "asf", "config"));
	File.WriteAllText(Path.Combine(root, "asf", "config", "ASF.json"), "{}");
	Type files = typeof(GamerFarm.Config.AsfImport).Assembly.GetType("GamerFarm.Config.ImportFiles")!;
	MethodInfo folders = files.GetMethod("Folders", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!;
	List<string> hits = [.. (IEnumerable<string>) folders.Invoke(null, [new[] { root }, 2, (Func<string, bool>) (d => File.Exists(Path.Combine(d, "config", "ASF.json")))])!];
	Check("import: an ASF folder one level down is found", hits.Count == 1 && hits[0].EndsWith("asf", StringComparison.Ordinal), string.Join(", ", hits) + " attrs=" + File.GetAttributes(Path.Combine(root, "asf")));
	// Linux: a lower-case "asf" next to the usual "ASF" guess must survive the de-duplication.
	var cmp = (StringComparer) files.GetProperty("PathComparer")!.GetValue(null)!;
	Check("import: paths differing only in case are different folders on Linux (the same on Windows and macOS)",
		OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? cmp.Equals("/a/ASF", "/a/asf") : !cmp.Equals("/a/ASF", "/a/asf"));
	try { Directory.Delete(root, true); } catch { }
}

// ── sending items at a set hour ──────────────────────────────────────────────────────────────────────────────
internal static void Block026() {
	MethodInfo nextDue = typeof(GamerFarm.Modules.Sender).GetMethod("NextDue", BindingFlags.NonPublic | BindingFlags.Static)!;
	DateTime Due(DateTime now, int hours, int at, int minute = 10, bool sent = false) => (DateTime) nextDue.Invoke(null, [now, hours, at, minute, 0.0, sent])!;
	DateTime nine = new(2026, 9, 29, 21, 0, 0);
	Check("send: every 24h around 4 - tonight at 21:00 it's tomorrow 04:10", Due(nine, 24, 4) == new DateTime(2026, 9, 30, 4, 10, 0));
	Check("send: every 24h around 22 - at 21:00 it's in an hour, today", Due(nine, 24, 22) == new DateTime(2026, 9, 29, 22, 10, 0));
	Check("send: every 48h around 4 - skips a day", Due(nine, 48, 4) == new DateTime(2026, 10, 1, 4, 10, 0));
	Check("send: every 6h with no hour set - 6 hours from now", Due(nine, 6, -1) == nine.AddHours(6));
	// Right after a send, the hour coming round again later the same evening is not the next send.
	DateTime sent = new(2026, 9, 29, 22, 15, 5);
	Check("send: every 24h around 22, just sent at 22:15 - tomorrow, not 22:30", Due(sent, 24, 22, 30, true) == new DateTime(2026, 9, 30, 22, 30, 0));
	Check("send: just sent at 22:07, picked 22:12 - tomorrow", Due(new DateTime(2026, 9, 29, 22, 7, 6), 24, 22, 12, true) == new DateTime(2026, 9, 30, 22, 12, 0));
	Check("send: just sent at 22:07, picked 22:02 - tomorrow too", Due(new DateTime(2026, 9, 29, 22, 7, 6), 24, 22, 2, true) == new DateTime(2026, 9, 30, 22, 2, 0));
	Check("send: every 48h, just sent at 22:07, picked 22:12 - two days on, not one", Due(new DateTime(2026, 9, 29, 22, 7, 6), 48, 22, 12, true) == new DateTime(2026, 10, 1, 22, 12, 0));
	Check("send: every 12h around 22, just sent - tomorrow (an hour is once a day)", Due(sent, 12, 22, 30, true) == new DateTime(2026, 9, 30, 22, 30, 0));
	Check("send: every 6h around 22, just sent - tomorrow", Due(sent, 6, 22, 30, true) == new DateTime(2026, 9, 30, 22, 30, 0));
	Check("send: around 22, a send held up until 03:00 by bedtime - still that evening", Due(new DateTime(2026, 9, 30, 3, 0, 0), 24, 22, 30, true) == new DateTime(2026, 9, 30, 22, 30, 0));
	Check("send: every 6h with no hour set, just sent - 6 hours from now", Due(nine, 6, -1, 10, true) == nine.AddHours(6));
}

// ── card farming sittings: one that runs past midnight isn't cut off when the day turns over ──────────────────
internal static void Block027() {
	Type cf = typeof(GamerFarm.Modules.CardFarmer);
	MethodInfo roll = cf.GetMethod("RollSittings", BindingFlags.NonPublic | BindingFlags.Static)!;
	MethodInfo on = cf.GetMethod("SittingsOn", BindingFlags.NonPublic | BindingFlags.Static)!;
	List<(DateTime From, DateTime To)> Roll(DateTime d) => (List<(DateTime From, DateTime To)>) roll.Invoke(null, ["kylro", d, 12])!;
	List<(DateTime From, DateTime To)> On(DateTime d) => (List<(DateTime From, DateTime To)>) on.Invoke(null, ["kylro", d, 12])!;
	DateTime day = new(2026, 9, 1);
	(DateTime From, DateTime To) late = default;

	for (int i = 0; (i < 400) && (late == default); i++) {
		late = Roll(day).FirstOrDefault(w => w.To > day.AddDays(1));

		if (late == default) {
			day = day.AddDays(1);
		}
	}

	Check("sittings: the same account and date roll the same day", Roll(day).SequenceEqual(Roll(day)));
	Check("sittings: some days run past midnight", late != default, $"{late.From:MM-dd HH:mm}-{late.To:MM-dd HH:mm}");
	List<(DateTime From, DateTime To)> next = On(day.AddDays(1));
	Check("sittings: the next day keeps the rest of last night's sitting", next.Contains(late), string.Join(", ", next.Take(3).Select(w => $"{w.From:dd HH:mm}-{w.To:dd HH:mm}")));
	Check("sittings: and nothing else of yesterday's", next.All(w => w.To > day.AddDays(1)) && (next.Count(w => w.From < day.AddDays(1)) == 1));
}

// ── lifetime/history minutes: a machine that slept doesn't wake up with the night credited as played ───────────
internal static void Block028() {
	MethodInfo credit = typeof(GamerFarm.Modules.Heartbeat).GetMethod("Creditable", BindingFlags.NonPublic | BindingFlags.Static)!;
	double Credit(DateTime last, DateTime now) => (double) credit.Invoke(null, [last, now])!;
	DateTime t = new(2026, 9, 29, 12, 0, 0, DateTimeKind.Utc);
	Check("played minutes: a normal 20s tick counts", Math.Abs(Credit(t, t.AddSeconds(20)) - (1 / 3.0)) < 1e-9);
	Check("played minutes: the first tick counts nothing", Credit(DateTime.MinValue, t) == 0);
	Check("played minutes: six hours asleep count nothing", Credit(t, t.AddHours(6)) == 0);
	Check("played minutes: a clock set back counts nothing", Credit(t, t.AddMinutes(-5)) == 0);
}

// ── hours banked: every running game counts, the way Steam credits them - 32 games for an hour is 32 hours ─────
internal static void Block029() {
	string hrsAcct = "harness-hours-" + Guid.NewGuid().ToString("N")[..6];
	uint[] apps = [.. Enumerable.Range(1, 32).Select(static i => (uint) (440 + i))];
	for (int i = 0; i < 12; i++) {
		GamerFarm.Core.Lifetime.Add(hrsAcct, 5, apps.Length);   // an hour, 32 games
		GamerFarm.Core.History.AddPlay(hrsAcct, 5, apps);
	}
	Check("hours banked: the clock total is an hour", GamerFarm.Core.Lifetime.For(hrsAcct) == 60, GamerFarm.Core.Lifetime.For(hrsAcct).ToString());
	Check("hours banked: the game total is 32 hours", GamerFarm.Core.Lifetime.GamesFor(hrsAcct) == 32 * 60, GamerFarm.Core.Lifetime.GamesFor(hrsAcct).ToString());
	Check("hours banked: the day's history banks 32 hours", Math.Abs(GamerFarm.Core.History.MinutesOver(1, [hrsAcct]) - (32 * 60)) < 0.01, GamerFarm.Core.History.MinutesOver(1, [hrsAcct]).ToString());
	(double clock, double banked) = GamerFarm.Core.History.Recent(2, hrsAcct);
	Check("hours banked: history keeps the clock time beside it", (Math.Abs(clock - 60) < 0.01) && (Math.Abs(banked - (32 * 60)) < 0.01), $"{clock} / {banked}");
	GamerFarm.Core.Lifetime.Add(hrsAcct, 5, 0);   // a custom name on its own - no real game
	Check("hours banked: a custom name alone banks no game time", GamerFarm.Core.Lifetime.GamesFor(hrsAcct) == 32 * 60);
	var day = new GamerFarm.Core.History.Day { Minutes = 90 };
	Check("hours banked: a day with no per-game record still counts its clock time", GamerFarm.Core.History.Banked(day) == 90);
}

// ── human mode's day: a machine that slept doesn't bank the night as played ────────────────────────────────────
internal static void Block030() {
	MethodInfo skip = typeof(GamerFarm.Modules.HumanMode).GetMethod("SkipGap", BindingFlags.NonPublic | BindingFlags.Static)!;
	DateTime Skip(DateTime bankedTo, DateTime last, DateTime now) => (DateTime) skip.Invoke(null, [bankedTo, last, now])!;
	DateTime t = new(2026, 9, 29, 20, 0, 0, DateTimeKind.Utc);
	Check("human bank: ticking along, the cursor stays", Skip(t, t.AddSeconds(40), t.AddSeconds(60)) == t);
	Check("human bank: a session just started (cursor newer than the last bank) isn't a gap", Skip(t, t.AddHours(-2), t.AddSeconds(20)) == t);
	Check("human bank: eight hours asleep since the last tick - none of it banked", Skip(t, t.AddSeconds(30), t.AddHours(8)) == t.AddHours(8));
}

// ── sign-in: an account whose authenticator secret is here answers with a code, not a wait for the phone ────────
internal static void Block031() {
	var guard = new GamerFarm.Core.ConsoleGuard("harness", "KDHC3rsY8+CmiswnXJcE5e5dRfd=");
	Check("sign-in: with the secret here it asks for a code rather than waiting on the phone", !guard.AcceptDeviceConfirmationAsync().Result);
}

// ── gates: a reconnect starts a fresh wait, even if nothing asked while it was signed out ──────────────────────
internal static async Task Block032Async() {
	var cfg = new GamerFarm.Config.BotConfig { LegitMode = true, QuietDelayMinMinutes = 30, QuietDelayMaxMinutes = 30 };
	var bot = new GamerFarm.Core.Bot("harness-gate", cfg);
	void SetProp(string name, object? value) => typeof(GamerFarm.Core.Bot).GetProperty(name)!.SetValue(bot, value);
	SetProp("State", GamerFarm.Core.BotState.Online);
	SetProp("OnlineSince", DateTime.UtcNow.AddHours(-2));
	var gate = GamerFarm.Modules.HumanGate.Quiet(bot);
	FieldInfo openAt = typeof(GamerFarm.Modules.HumanGate).GetField("_openAt", BindingFlags.NonPublic | BindingFlags.Instance)!;
	Check("gate: shut for its wait after signing in", !gate.Open);
	openAt.SetValue(gate, DateTime.UtcNow.AddSeconds(-1));
	Check("gate: open once the wait is over", gate.Open);
	SetProp("OnlineSince", DateTime.UtcNow);   // dropped and signed back in, with nobody asking in between
	Check("gate: shut again after a reconnect", !gate.Open);
	await bot.DisposeAsync();
}

// ── human mode's day: "at most" means at most, and 'wake' in the morning starts today's plan ───────────────────
internal static async Task Block033Async() {
	var cfg = new GamerFarm.Config.BotConfig { LegitMode = true, MaxSignOutsPerDay = 1, MealBreaksPerDay = 2, WeekdayHours = 4, WeekendHours = 4, DayOffChancePct = 0 };
	string name = "harness-human-" + Guid.NewGuid().ToString("N")[..6];
	var bot = new GamerFarm.Core.Bot(name, cfg);
	var human = new GamerFarm.Modules.HumanMode(bot);
	Type ht = typeof(GamerFarm.Modules.HumanMode);
	FieldInfo F(string f) => ht.GetField(f, BindingFlags.NonPublic | BindingFlags.Instance)!;
	MethodInfo roll = ht.GetMethod("RollNewDayIfNeeded", BindingFlags.NonPublic | BindingFlags.Instance)!;
	int worstSignOuts = 0, worstMeals = 0;

	for (int i = 0; i < 40; i++) {
		GamerFarm.Modules.HumanDay.Forget(name);
		F("_dayStamp").SetValue(human, -1);
		roll.Invoke(human, [false]);
		worstSignOuts = Math.Max(worstSignOuts, (int) F("_signOutCap").GetValue(human)!);
		worstMeals = Math.Max(worstMeals, (int) F("_mealCap").GetValue(human)!);
	}

	Check("human day: 'Drop offline at most 1' is at most 1", worstSignOuts == 1, $"{worstSignOuts}");
	Check("human day: 'Meals a day 2' is at most 2", worstMeals <= 2, $"{worstMeals}");

	// Last night's plan still in force (yesterday's stamp, wake time late in the day, target already met).
	F("_dayStamp").SetValue(human, DateTime.Now.AddDays(-1).DayOfYear);
	F("_wakeMinuteOfDay").SetValue(human, (23 * 60) + 59);
	F("_playedMinutesToday").SetValue(human, 999);
	F("_targetMinutes").SetValue(human, 60);
	F("_bedHour").SetValue(human, 0);          // last night's bed long gone, so 'wake' at any hour is the morning
	F("_bedMinute").SetValue(human, 0);
	F("_bedIsTomorrow").SetValue(human, false);
	human.WakeNow();
	int nowMin = (int) (DateTime.Now - DateTime.Now.Date).TotalMinutes;
	Check("wake: today's plan is rolled, not last night's", ((int) F("_dayStamp").GetValue(human)! == DateTime.Now.DayOfYear) && ((int) F("_playedMinutesToday").GetValue(human)! == 0));
	Check("wake: and it's up from now", (int) F("_wakeMinuteOfDay").GetValue(human)! <= nowMin);

	// 'wake' in the small hours is one more sitting on last night, not a new day started at 1am.
	MethodInfo lastNight = ht.GetMethod("StillLastNight", BindingFlags.NonPublic | BindingFlags.Static)!;
	bool LastNight(DateTime now, DateTime bed, DateTime earliest) => (bool) lastNight.Invoke(null, [now, bed, earliest])!;
	DateTime d = new(2026, 9, 29);
	Check("wake at 03:00, bed was 01:30: still last night", LastNight(d.AddHours(3), d.AddHours(1.5), d.AddHours(9.5)));
	Check("wake at 00:10, bed was 23:40: still last night", LastNight(d.AddMinutes(10), d.AddMinutes(-20), d.AddHours(9.5)));
	Check("wake at 07:00, bed was 01:30: that's the morning", !LastNight(d.AddHours(7), d.AddHours(1.5), d.AddHours(9.5)));
	Check("wake at 10:00: the morning", !LastNight(d.AddHours(10), d.AddHours(1.5), d.AddHours(9.5)));

	// Up late after a 'wake' with the day's hours played: one sitting to the time it said, not 5-minute ones.
	MethodInfo length = ht.GetMethod("SessionLength", BindingFlags.NonPublic | BindingFlags.Instance)!;
	F("_stayUpUntil").SetValue(human, DateTime.Now.AddMinutes(100));
	F("_playedMinutesToday").SetValue(human, 999);
	F("_targetMinutes").SetValue(human, 60);
	int upLate = (int) length.Invoke(human, [730u, 730u])!;
	Check("wake after the day's played: the sitting runs to the stay-up time", upLate >= 98 && upLate <= 100, $"{upLate}m");
	F("_stayUpUntil").SetValue(human, DateTime.MinValue);

	// The main game's number is its share of the TIME: main sittings are longer, so it's picked less often to match.
	MethodInfo mainWeight = ht.GetMethod("MainWeight", BindingFlags.NonPublic | BindingFlags.Static)!;
	MethodInfo meanLength = ht.GetMethod("MeanLength", BindingFlags.NonPublic | BindingFlags.Static)!;
	double MeanOf(bool main) => (double) meanLength.Invoke(null, [main, 30, 150, 0, -1, 0, int.MaxValue, 0])!;
	double w = (double) mainWeight.Invoke(null, [30, 70, MeanOf(true), MeanOf(false)])!;
	F("_wakeMinuteOfDay").SetValue(human, 0);
	F("_bedHour").SetValue(human, 23);
	F("_bedMinute").SetValue(human, 59);
	F("_bedIsTomorrow").SetValue(human, true);   // bed a day and more away, so it caps nothing
	F("_targetMinutes").SetValue(human, 1_000_000);
	F("_playedMinutesToday").SetValue(human, 0);
	F("_otherBudget").SetValue(human, 1_000_000);
	F("_otherPlayed").SetValue(human, 0);
	F("_firstSessionOfDay").SetValue(human, false);
	Random pick = new(7);
	double mainMin = 0, allMin = 0;

	for (int i = 0; i < 40_000; i++) {
		bool isMain = pick.NextDouble() * (w + 30) < w;
		int m = (int) length.Invoke(human, [isMain ? 730u : 440u, 730u])!;
		allMin += m;
		mainMin += isMain ? m : 0;
	}

	Check("main game 70%: about 70% of the time played, not ~80%", Math.Abs((mainMin / allMin) - 0.70) < 0.015, $"{mainMin / allMin:P1}, weight {w} vs 30");

	// A main-game-only day has no side-game allowance, first sitting included.
	MethodInfo sideOk = ht.GetMethod("SideGameAllowed", BindingFlags.NonPublic | BindingFlags.Static)!;
	Check("main-only day: no side game, not even the first sitting", !(bool) sideOk.Invoke(null, [0, 0])!);
	Check("a mixed day: side games while the allowance lasts", (bool) sideOk.Invoke(null, [10, 60])! && !(bool) sideOk.Invoke(null, [60, 60])!);

	// The hunt game's sitting stops inside "Hunt at most, hours a day".
	cfg.BoostHoursPerDay = 1;
	var hunter = new GamerFarm.Modules.AchievementBoost(bot);
	Type bt = typeof(GamerFarm.Modules.AchievementBoost);
	bt.GetProperty("HuntTarget")!.SetValue(hunter, 550u);
	bt.GetField("_today", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(hunter, DateTime.Today);
	bt.GetField("_todayMinutes", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(hunter, 40.0);
	bot.AddModule(hunter);
	int huntMost = 0;

	for (int i = 0; i < 500; i++) {
		huntMost = Math.Max(huntMost, (int) length.Invoke(human, [550u, 730u])!);
	}

	Check("hunt: 20 minutes left of the hour a day - no sitting on it runs past that", huntMost <= 20, $"longest {huntMost}m");
	GamerFarm.Modules.HumanDay.Forget(name);
	await bot.DisposeAsync();
}

// ── achievement hunt: stopping saves it, so a restart doesn't lose the minutes since the last ten-minute save ────
internal static async Task Block034Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-hunt-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		var cfg = new GamerFarm.Config.BotConfig { LegitMode = true, UnlockAchievements = true, AchievementBoost = 1 };
		var bot = new GamerFarm.Core.Bot("harness-hunt", cfg);
		Type bt = typeof(GamerFarm.Modules.AchievementBoost);
		const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
		string file = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "hunt-harness-hunt.json");

		// Never loaded: nothing it holds is newer than the file, so stopping must not write a blank hunt over it.
		await new GamerFarm.Modules.AchievementBoost(bot).StopAsync();
		Check("hunt stop: a hunt that never loaded writes nothing", !File.Exists(file));

		// Saved a minute ago with 30 minutes played; 7 more since then.
		var hunter = new GamerFarm.Modules.AchievementBoost(bot);
		bt.GetField("_huntLoaded", Inst)!.SetValue(hunter, true);
		bt.GetProperty("HuntTarget")!.SetValue(hunter, 550u);
		bt.GetField("_huntGoal", Inst)!.SetValue(hunter, 120);
		bt.GetField("_huntMinutes", Inst)!.SetValue(hunter, 37.0);
		bt.GetField("_today", Inst)!.SetValue(hunter, DateTime.Today);
		bt.GetField("_todayMinutes", Inst)!.SetValue(hunter, 37.0);
		bt.GetField("_huntSavedAt", Inst)!.SetValue(hunter, DateTime.UtcNow.AddMinutes(-1));
		await hunter.StopAsync();

		var back = new GamerFarm.Modules.AchievementBoost(bot);
		bt.GetMethod("LoadHunt", Inst)!.Invoke(back, null);
		Check("hunt stop: the minutes played since the last save are kept", ((uint) bt.GetProperty("HuntTarget")!.GetValue(back)! == 550u)
			&& ((double) bt.GetField("_huntMinutes", Inst)!.GetValue(back)! == 37.0) && ((double) bt.GetField("_todayMinutes", Inst)!.GetValue(back)! == 37.0),
			File.Exists(file) ? File.ReadAllText(file) : "no file");
		await bot.DisposeAsync();
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		try { Directory.Delete(tmpRoot, true); } catch { }
	}
}

// ── login cooldown: it's everybody's, so stopping the account that hit it doesn't end it ───────────────────────
internal static async Task Block035Async() {
	Type lim = typeof(GamerFarm.Core.Limiters);
	var latch = (SemaphoreSlim) lim.GetField("LoginCooldownLatch", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
	using CancellationTokenSource account = new();
	Task serve = GamerFarm.Core.Limiters.ServeLoginCooldownAsync(account.Token);
	bool returned = await Task.WhenAny(serve, Task.Delay(10_000)) == serve;
	account.Cancel();   // that account is stopped
	await Task.Delay(200);
	Check("login cooldown: the account that hit it goes back to waiting its turn", returned);
	Check("login cooldown: still in force after that account stops", latch.CurrentCount == 0);
}
}
