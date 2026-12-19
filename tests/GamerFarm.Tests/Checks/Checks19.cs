using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── 1.8.2: Sign in through Steam posts the form as Steam does ──
internal static async Task Block268Async() {
	using var mp = GamerFarm.Core.WebSession.Multipart([new("action", "steam_openid_login"), new("openid.mode", "checkid_setup"), new("nonce", "abc")]);
	string mpBody = await mp.ReadAsStringAsync();
	Check("swap proof: the Steam sign-in form goes as multipart/form-data, with every field (url-encoded, Steam only showed the page again)",
		(mp.Headers.ContentType?.MediaType == "multipart/form-data") && mpBody.Contains("name=action", StringComparison.Ordinal) && mpBody.Contains("steam_openid_login", StringComparison.Ordinal)
		&& mpBody.Contains("name=openid.mode", StringComparison.Ordinal) && mpBody.Contains("name=nonce", StringComparison.Ordinal), mpBody.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
}

// ── 1.8.2: 'swaps check' and why a sign-in through Steam didn't work ──
internal static async Task Block269Async() {
	const ulong ScMe = 76561198000000001UL, ScOther = 76561198000000002UL;
	const string ScHash = "0123456789abcdef";
	string scForm = "<html><script>g_steamID = \"" + ScMe + "\";</script><form name=\"loginForm\" id=\"openidForm\" action=\"https://steamcommunity.com/openid/login\" method=\"POST\">"
		+ "<input type=\"hidden\" name=\"action\" value=\"steam_openid_login\"><input type=\"hidden\" name=\"openidparams\" value=\"secretparams\">"
		+ "<input type=\"hidden\" name=\"nonce\" value=\"n0nce\"></form></html>";
	const string ScLogin = "<html><script>g_steamID = false;</script><div class=\"newlogindialog\">Sign in</div></html>";
	string ScBack(ulong who, string host = "https://gamer.mom/") => host + "api/farm/swap/proof?i=" + ScHash + "&t=1&openid.mode=id_res"
		+ "&openid.claimed_id=https%3A%2F%2Fsteamcommunity.com%2Fopenid%2Fid%2F" + who + "&openid.sig=s1gnature";
	List<Uri> scAsked = [];
	Uri? scReferer = null;

	async Task<GamerFarm.Core.CardExchange.Proved> ScProve(string? page, GamerFarm.Core.WebSession.Redirected answer, ulong who = ScMe) {
		scAsked.Clear();
		scReferer = null;
		return await GamerFarm.Core.CardExchange.ProofFromAsync((u, _) => { scAsked.Add(u); return Task.FromResult(page); },
			(u, _, referer, _) => { scAsked.Add(u); scReferer = referer; return Task.FromResult(answer); },
			who, ScHash, new DateTime(2026, 10, 14, 12, 0, 0, DateTimeKind.Utc), CancellationToken.None);
	}

	var scOk = await ScProve(scForm, new(new Uri(ScBack(ScMe)), 302, null));
	Check("swaps check: the sign-in form is posted with Steam's sign-in page as its Referer (the page with its query), as a browser sends it",
		scOk.Ok && (scAsked.Count == 2) && (scReferer != null) && (scReferer == scAsked[0]) && scReferer.Query.Contains("openid.return_to=", StringComparison.Ordinal)
		&& (scAsked[1].AbsoluteUri == "https://steamcommunity.com/openid/login"), $"{scReferer} | {string.Join(" ", scAsked)}");
	Check("swaps check: only Steam is asked - nothing goes to gamer.mom", scAsked.All(static u => u.Host == "steamcommunity.com"), string.Join(" ", scAsked));

	async Task<string> ScWhy(string? page, GamerFarm.Core.WebSession.Redirected answer, ulong who = ScMe) {
		var r = await ScProve(page, answer, who);
		return r.Ok ? "(worked)" : r.Why.ToEnglish();
	}

	GamerFarm.Core.WebSession.Redirected scNever = new(new Uri(ScBack(ScMe)), 302, null);
	(string Case, string Why, string Want)[] scReasons = [
		("page didn't load", await ScWhy(null, scNever), "Steam's sign-in page didn't load"),
		("not signed in on the web", await ScWhy(ScLogin, scNever), "Steam says it isn't signed in on the web"),
		("no form", await ScWhy("<html>changed</html>", scNever), "no sign-in form on Steam's page"),
		("no answer", await ScWhy(scForm, new(null, 0, null)), "Steam didn't answer the sign-in"),
		("the sign-in page again", await ScWhy(scForm, new(null, 200, scForm)), "Steam answered 200 and showed the sign-in page again"),
		("the login page", await ScWhy(scForm, new(null, 200, ScLogin)), "Steam answered 200 and showed its login page"),
		("anything else", await ScWhy(scForm, new(null, 500, "<html>error</html>")), "Steam answered 500 and sent it nowhere"),
		("sent elsewhere", await ScWhy(scForm, new(new Uri(ScBack(ScMe, "https://evil.example/")), 302, null)), "Steam sent it to evil.example, not gamer.mom"),
		("another account", await ScWhy(scForm, new(new Uri(ScBack(ScOther)), 302, null)), "Steam's answer was for another account"),
		("not a sign-in", await ScWhy(scForm, new(new Uri(ScBack(ScMe).Replace("id_res", "cancel", StringComparison.Ordinal)), 302, null)), "Steam's answer wasn't a sign-in"),
	];
	Check("swaps check: each failure says why - the status Steam answered, its sign-in page again, its login page, or no form",
		scReasons.All(static r => r.Why == r.Want), string.Join(" | ", scReasons.Where(static r => r.Why != r.Want).Select(static r => $"{r.Case}: {r.Why}")));
	Check("swaps check: no reason carries the form, the page or Steam's answer",
		scReasons.All(static r => !r.Why.Contains("n0nce", StringComparison.Ordinal) && !r.Why.Contains("secretparams", StringComparison.Ordinal)
			&& !r.Why.Contains("s1gnature", StringComparison.Ordinal) && !r.Why.Contains("<", StringComparison.Ordinal)));

	Check("swaps check: works - one line saying so, never Steam's answer itself",
		GamerFarm.Commands.SwapsCheckLine("old", scOk) == "old: Steam sign-in for card swaps works", GamerFarm.Commands.SwapsCheckLine("old", scOk));
	Check("swaps check: doesn't - one line with the reason",
		GamerFarm.Commands.SwapsCheckLine("old", new(null, new GamerFarm.Core.Said("Steam answered {0} and showed the sign-in page again", 200)))
			== "old: Steam sign-in for card swaps doesn't work yet - Steam answered 200 and showed the sign-in page again");

	// The account as the command meets it: signed out here, so the reason is that - and it lands in the debug log.
	var scBot = new GamerFarm.Core.Bot("harness-swapcheck", new GamerFarm.Config.BotConfig());
	long scMark = GamerFarm.Log.Recent(1).LastOrDefault()?.Seq ?? 0;
	var scOff = await GamerFarm.Core.CardExchange.CheckAsync(scBot, CancellationToken.None);
	Check("swaps check: an account not signed in says so, and swaps stay off",
		!scOff.Ok && (scOff.Why.ToEnglish() == "not signed in to Steam") && !GamerFarm.Core.CardExchange.On(scBot.Cfg, scBot.Name), scOff.Why.ToEnglish());
	Check("swaps check: the debug log says why, short, important word first",
		GamerFarm.Log.Since(scMark).Any(static e => (e.Level == "DEBUG") && (e.Said.ToEnglish() == "swap sign-in failed · not signed in to Steam")),
		string.Join(" | ", GamerFarm.Log.Since(scMark).Select(static e => e.Said.ToEnglish())));
	await scBot.DisposeAsync();
}

// ── 1.8.2: Open in Steam starts Steam like a double-click ──
internal static void Block270() {
	// Steam is started the way a double-click starts it: explorer.exe "<steam.exe>" through the shell, so Steam's parent is
	// Explorer and not gamer.farm - nothing passed to Steam, nothing elevated.
	System.Diagnostics.ProcessStartInfo sdStart = GamerFarm.Core.SteamOpen.StartInfo(@"C:\Program Files (x86)\Steam\steam.exe", @"C:\Windows");
	Check("steam open: Steam is started through Explorer - explorer.exe \"<steam.exe>\" from the Windows folder",
		(sdStart.FileName == Path.Combine(@"C:\Windows", "explorer.exe")) && (sdStart.Arguments == "\"C:\\Program Files (x86)\\Steam\\steam.exe\""), $"{sdStart.FileName} {sdStart.Arguments}");
	Check("steam open: Steam is started through the shell, never elevated, with nothing passed to Steam",
		sdStart.UseShellExecute && (sdStart.Verb.Length == 0) && (sdStart.ArgumentList.Count == 0) && !sdStart.Arguments.Contains(" -", StringComparison.Ordinal));

	System.Diagnostics.ProcessStartInfo sdStop = GamerFarm.Core.SteamOpen.ShutdownInfo(@"C:\Program Files (x86)\Steam\steam.exe");
	Check("steam open: Steam is asked to close with its own -shutdown, through the shell and never elevated",
		(sdStop.FileName == @"C:\Program Files (x86)\Steam\steam.exe") && (sdStop.Arguments == "-shutdown") && sdStop.UseShellExecute && (sdStop.Verb.Length == 0));
}

// ── 1.8.2: Open in Steam - an easier first sign-in, Steam started like a double-click, one switch for every account ──
internal static async Task Block271Async() {
	const string sfLogins = "\"users\"\n{\n\t\"76561190000000002\"\n\t{\n\t\t\"AccountName\"\t\t\"farmer_login\"\n\t\t\"RememberPassword\"\t\t\"1\"\n\t\t\"MostRecent\"\t\t\"0\"\n\t}\n}\n";
	// Steam's settings file as it might really be: CRLF, a comment, odd spacing, an escape - all of it must survive byte for byte.
	const string sfConfig = "\"InstallConfigStore\"\r\n{\r\n\t\"Software\"\r\n\t{\r\n\t\t\"Valve\"\r\n\t\t{\r\n\t\t\t\"Steam\"\r\n\t\t\t{\r\n\t\t\t\t// kept\r\n"
		+ "\t\t\t\t\"AlwaysShowUserChooser\"   \"1\"\r\n\t\t\t\t\"Odd\"\t\"a\\\\b\\q\"\r\n\t\t\t}\r\n\t\t}\r\n\t}\r\n}\r\n";
	string sfConfigOff = sfConfig.Replace("\"AlwaysShowUserChooser\"   \"1\"", "\"AlwaysShowUserChooser\"   \"0\"", StringComparison.Ordinal);

	// "Ask which account to use each time Steam starts": 1 becomes 0, and nothing else in the file changes at all.
	Check("steam open: the account picker is turned off in config.vdf with every other byte kept", GamerFarm.Core.SteamOpen.ChooserOff(sfConfig) == sfConfigOff);
	Check("steam open: an account picker already off leaves config.vdf alone", GamerFarm.Core.SteamOpen.ChooserOff(sfConfigOff) == null);
	Check("steam open: config.vdf without the picker setting is left alone", GamerFarm.Core.SteamOpen.ChooserOff("\"InstallConfigStore\"\n{\n\t\"Other\"\t\t\"1\"\n}\n") == null);
	Check("steam open: an unreadable config.vdf is left alone, not thrown", GamerFarm.Core.SteamOpen.ChooserOff("\"InstallConfigStore\"\n{\n\t\"AlwaysShowUserChooser\" \"1\"\n") == null);
	Check("steam open: a config.vdf with a byte-order mark keeps it", GamerFarm.Core.SteamOpen.ChooserOff("\uFEFF" + sfConfig) == "\uFEFF" + sfConfigOff);

	var sfReady = new GamerFarm.Core.SteamOpen.Inputs(sfLogins, "owner", true, 0, true, sfConfig);
	GamerFarm.Core.SteamOpen.Plan sfOk = GamerFarm.Core.SteamOpen.Decide("farmer_login", 0, sfReady);
	Check("steam open: switching to a remembered account also turns the account picker off", (sfOk.Code == GamerFarm.Core.SteamOpen.Ok) && (sfOk.NewConfig == sfConfigOff));
	Check("steam open: with the picker already off config.vdf isn't written",
		GamerFarm.Core.SteamOpen.Decide("farmer_login", 0, sfReady with { ConfigText = sfConfigOff }).NewConfig == null);
	Check("steam open: an unreadable config.vdf doesn't stop the switch - it's just left alone",
		GamerFarm.Core.SteamOpen.Decide("farmer_login", 0, sfReady with { ConfigText = "{{{" }) is { Code: GamerFarm.Core.SteamOpen.Ok, NewConfig: null });

	// An account Steam doesn't remember yet: only AutoLoginUser points at its login, the saved accounts are left exactly as they are.
	GamerFarm.Core.SteamOpen.Plan sfNew = GamerFarm.Core.SteamOpen.Decide("brand_new", 0, sfReady);
	Check("steam open: an account Steam doesn't remember opens the sign-in - AutoLoginUser is its login, picker off, no saved-accounts block added",
		(sfNew.Code == GamerFarm.Core.SteamOpen.SignIn) && (sfNew.NewAutoLoginUser == "brand_new") && (sfNew.NewVdf == null) && (sfNew.NewConfig == sfConfigOff));
	Check("steam open: with no Steam login name at all there's nothing to fill in - it says to sign in once",
		GamerFarm.Core.SteamOpen.Decide("", 0, sfReady).Code == GamerFarm.Core.SteamOpen.NotRemembered);
	Check("steam open: a plan has no place for a password or a token",
		!typeof(GamerFarm.Core.SteamOpen.Plan).GetProperties().Any(static p => p.Name.Contains("Password", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("Token", StringComparison.OrdinalIgnoreCase)));
	Check("steam open: a game running still refuses the sign-in case too", GamerFarm.Core.SteamOpen.Decide("brand_new", 0, sfReady with { RunningAppId = 730 }).Code == GamerFarm.Core.SteamOpen.GameRunning);

	// What the card, the console and the log say for the sign-in.
	Check("steam open: the sign-in message names the Steam login and says what to type",
		GamerFarm.Core.SteamOpen.Message(GamerFarm.Core.SteamOpen.SignIn, "farm1", "brand_new").ToEnglish()
		== "Steam is on the sign-in for brand_new: type its password (and Steam Guard code if asked), keep Remember me ticked - next time it's one click");
	Check("steam open: the account-picker log line is short", GamerFarm.Core.SteamOpen.ChooserLine.ToEnglish().Length <= 60, GamerFarm.Core.SteamOpen.ChooserLine.ToEnglish());

	// The sign-in goes through the same safe order: close, then back up, write and start.
	{
		var steps = new List<string>();
		var signInOps = new GamerFarm.Core.SteamOpen.Ops(
			Running: () => true,
			CloseAndWait: () => { steps.Add("close"); return Task.FromResult(true); },
			Backup: p => { steps.Add("backup:" + p.Code); return true; },
			Write: p => steps.Add("write:" + p.NewAutoLoginUser),
			Start: () => steps.Add("start"));
		GamerFarm.Core.SteamOpen.Plan sfDone = await GamerFarm.Core.SteamOpen.ApplyAsync(sfNew, signInOps);
		Check("steam open: the sign-in closes Steam, backs up, points AutoLoginUser at the login, then starts Steam",
			(sfDone.Code == GamerFarm.Core.SteamOpen.SignIn) && steps.SequenceEqual(["close", "backup:sign-in", "write:brand_new", "start"]), string.Join(",", steps));
	}

	// Once Steam has closed (and saved its files), the change is worked out again from what it saved.
	{
		var steps = new List<string>();
		var after = new GamerFarm.Core.SteamOpen.Plan(GamerFarm.Core.SteamOpen.Ok, "saved-by-steam", "farmer_login");
		var replanOps = new GamerFarm.Core.SteamOpen.Ops(
			Running: () => true,
			CloseAndWait: () => { steps.Add("close"); return Task.FromResult(true); },
			Backup: p => { steps.Add("backup:" + p.NewVdf); return true; },
			Write: p => steps.Add("write:" + p.NewVdf),
			Start: () => steps.Add("start"),
			Replan: () => { steps.Add("read again"); return after; });
		await GamerFarm.Core.SteamOpen.ApplyAsync(sfOk, replanOps);
		Check("steam open: after Steam closes the files are read again and the new plan is the one backed up and written",
			steps.SequenceEqual(["close", "read again", "backup:saved-by-steam", "write:saved-by-steam", "start"]), string.Join(",", steps));

		steps.Clear();
		var refusedOps = replanOps with { Replan = () => { steps.Add("read again"); return new GamerFarm.Core.SteamOpen.Plan(GamerFarm.Core.SteamOpen.NoSteam, null, null); } };
		GamerFarm.Core.SteamOpen.Plan sfRefused = await GamerFarm.Core.SteamOpen.ApplyAsync(sfOk, refusedOps);
		Check("steam open: if reading again finds nothing safe to do, nothing is backed up, written or started",
			(sfRefused.Code == GamerFarm.Core.SteamOpen.NoSteam) && steps.SequenceEqual(["close", "read again"]), string.Join(",", steps));
	}

	// The card offers the Steam Guard code for ten minutes after the button left Steam on the sign-in; signing straight in ends it.
	DateTime sfAt = new(2026, 10, 14, 12, 0, 0, DateTimeKind.Utc);
	GamerFarm.Core.SteamOpen.Opened("sf-acct", GamerFarm.Core.SteamOpen.SignIn, sfAt);
	bool sfDuring = GamerFarm.Core.SteamOpen.OnSignIn("sf-acct", sfAt.AddMinutes(5));
	bool sfLater = GamerFarm.Core.SteamOpen.OnSignIn("sf-acct", sfAt.AddMinutes(11));
	GamerFarm.Core.SteamOpen.Opened("sf-acct", GamerFarm.Core.SteamOpen.Ok, sfAt);
	Check("steam open: the card shows the code while Steam is on the sign-in, then stops; a straight sign-in ends it",
		sfDuring && !sfLater && !GamerFarm.Core.SteamOpen.OnSignIn("sf-acct", sfAt.AddMinutes(1)), $"{sfDuring} {sfLater}");

	string sfRealRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig sfRealGlobal = GamerFarm.Config.Live.Global;
	string sfTmpRoot = Path.Combine(Path.GetTempPath(), "nf-steamopen2-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(sfTmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(sfTmpRoot);
	GamerFarm.Core.SteamOpenLedger.ForgetLoaded();
	bool sfWasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	GamerFarm.Core.SteamOpen.ReaderForTests = () => new GamerFarm.Core.SteamOpen.Inputs(sfLogins, null, false, 0, true, sfConfig);
	var sfMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
	// A made-up 20-byte authenticator secret: the code is worked out from the clock, nothing is asked of Steam.
	var sfGuarded = new GamerFarm.Core.Bot("sf-guarded", new GamerFarm.Config.BotConfig { SteamLogin = "brand_new", SharedSecret = Convert.ToBase64String(new byte[20]) });
	var sfPlain = new GamerFarm.Core.Bot("sf-plain", new GamerFarm.Config.BotConfig { SteamLogin = "farmer_login" });

	try {
		var sfBots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(sfMgr)!;
		sfBots[sfGuarded.Name] = sfGuarded;
		sfBots[sfPlain.Name] = sfPlain;

		GamerFarm.Config.ConfigStore.SaveBot(sfPlain.Name, sfPlain.Cfg);

		// The Steam Guard code: only the 5 characters, and only from an authenticator gamer.farm has.
		Check("steam open: an account with its authenticator in gamer.farm gives its 5-character Steam Guard code",
			GamerFarm.Core.SteamOpen.GuardCode(sfGuarded) is { Code.Length: 5, SecondsLeft: > 0 and <= 30 });
		Check("steam open: an account without an authenticator gives no code", GamerFarm.Core.SteamOpen.GuardCode(sfPlain) == null);

		// The preview says when the button opens the sign-in, and that it turns Steam's account picker off.
		GamerFarm.Core.SteamOpen.Numbers sfLook = GamerFarm.Core.SteamOpen.Look(sfGuarded);
		Check("steam open: the preview says the button opens Steam's sign-in for an account Steam doesn't remember", sfLook.SignIn && !sfLook.Remembered);
		Check("steam open: the preview says Steam asks which account to use, and that the button turns it off",
			sfLook.AsksWhichAccount && GamerFarm.Core.SwitchPreview.SteamOpenLine(sfLook, "sf-guarded").Contains("turns that off", StringComparison.Ordinal));
		Check("steam open: the preview for an account Steam remembers says it signs in with no password", GamerFarm.Core.SteamOpen.Look(sfPlain).Remembered);

		// One switch for every account: off by default, on only through its preview, and it doesn't touch an account's own switch.
		Check("steam open: 'Open in Steam buttons on every account' is a global setting, off by default",
			(GamerFarm.Config.Settings.FindGlobal("SteamOpenEveryAccount") is { Kind: GamerFarm.Config.SettingKind.Bool }) && !new GamerFarm.Config.GlobalConfig().SteamOpenEveryAccount);
		Check("steam open: with neither switch on, no button shows", !GamerFarm.Core.SteamOpen.On(sfPlain.Cfg, sfPlain.Name));

		sfMgr.Global.SteamOpenEveryAccount = true;
		Check("steam open: every-account on in the settings without its go-ahead does NOT show the buttons", !GamerFarm.Core.SteamOpen.On(sfPlain.Cfg, sfPlain.Name));
		Check("steam open: settling puts every-account back off when it has no go-ahead",
			GamerFarm.Core.Switches.SettleEveryone(sfMgr.Global) && !sfMgr.Global.SteamOpenEveryAccount);

		string sfSet = await Commands.RunAsync(sfMgr, "set SteamOpenEveryAccount on");
		Check("steam open: 'set SteamOpenEveryAccount on' only shows the preview - it stays off until 'steam on all'",
			!GamerFarm.Core.SteamOpen.EveryoneOn(sfMgr.Global) && sfSet.Contains("steam on all", StringComparison.Ordinal) && sfSet.Contains("sf-guarded", StringComparison.Ordinal), sfSet);

		string sfOn = await Commands.RunAsync(sfMgr, "steam on all");
		GamerFarm.Core.SteamOpenLedger.ForgetLoaded();
		bool sfSaved = GamerFarm.Config.ConfigStore.LoadGlobal().SteamOpenEveryAccount;
		Check("steam open: 'steam on all' shows the button on every account (saved, with its go-ahead) - their own switches untouched",
			GamerFarm.Core.SteamOpen.On(sfPlain.Cfg, sfPlain.Name) && GamerFarm.Core.SteamOpen.On(sfGuarded.Cfg, sfGuarded.Name) && sfSaved
			&& !GamerFarm.Core.SteamOpen.AccountOn(sfPlain.Cfg, sfPlain.Name) && !sfPlain.Cfg.SteamOpenButton, sfOn);

		string sfOffOne = await Commands.RunAsync(sfMgr, "steam off sf-plain");
		Check("steam open: 'steam off <account>' while every account has it says the button still shows", sfOffOne.Contains("still shows", StringComparison.Ordinal), sfOffOne);
		Check("steam open: 'steam all' shows every account's look", (await Commands.RunAsync(sfMgr, "steam all")).Contains("sf-plain", StringComparison.Ordinal));

		await Commands.RunAsync(sfMgr, "steam off all");
		GamerFarm.Core.SteamOpenLedger.ForgetLoaded();
		Check("steam open: 'steam off all' hides them again and clears the go-ahead",
			!GamerFarm.Core.SteamOpen.On(sfPlain.Cfg, sfPlain.Name) && !GamerFarm.Core.SteamOpenLedger.Everyone().Approved && !sfMgr.Global.SteamOpenEveryAccount);

		// A settings file copied from another PC that says on: loading it puts it back off.
		GamerFarm.Config.ConfigStore.SaveGlobal(new GamerFarm.Config.GlobalConfig { WebEnabled = false, SteamOpenEveryAccount = true });
		GamerFarm.Core.SteamOpenLedger.ForgetLoaded();
		Check("steam open: a global settings file that says every-account on, without its go-ahead, loads as off",
			!GamerFarm.Config.ConfigStore.LoadGlobal().SteamOpenEveryAccount);

		(string sfAllText, GamerFarm.Core.SwitchPreview.SteamOpenAllNumbers sfAll) = GamerFarm.Core.SwitchPreview.LookEveryone(sfMgr.All);
		Check("steam open: the every-account preview lists each account and says the picker gets turned off",
			(sfAll.Accounts.Count == 2) && sfAll.AsksWhichAccount && sfAll.Accounts.Any(static n => n.SignIn) && sfAllText.Contains("sf-plain", StringComparison.Ordinal));
	} finally {
		GamerFarm.Core.SteamOpen.ReaderForTests = null;
		GamerFarm.Log.Suppressed = sfWasSuppressed;
		await sfGuarded.DisposeAsync();
		await sfPlain.DisposeAsync();
		GamerFarm.Core.SteamOpenLedger.ForgetLoaded();
		GamerFarm.Config.ConfigStore.UseRoot(sfRealRoot);
		GamerFarm.Config.Live.Global = sfRealGlobal;

		TestTemp.Gone(sfTmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.2: selling price - a cent under the cheapest ──
internal static async Task Block272Async() {
	DateTime ucNow = DateTime.UtcNow;
	int? Uc(int lowest, int? median, int sales, int dumpPct = 50, int minReceive = 0, int floorPct = 80, int ours = 0) =>
		GamerFarm.Core.ListingPrice.For(new GamerFarm.Core.MarketPrice(lowest, ucNow, median, sales), 3, dumpPct, minReceive, floorPct, ours).Cents;

	Check("a cent under the cheapest: cheapest 0.12 lists at 0.11, so it's the cheapest and sells first", (Uc(12, 12, 5) == 11) && (Uc(40, 30, 5) == 39), $"{Uc(12, 12, 5)} {Uc(40, 30, 5)}");
	Check("a cent under the cheapest: no sale lately - still a cent under the cheapest; nobody selling - kept",
		(Uc(12, null, 0) == 11) && (Uc(0, 30, 5) == null) && (Uc(0, null, 0) == null));
	Check("a cent under the cheapest: one listing dumped at 0.10 while it sells for 0.30 is ignored - lists at 0.29, a cent under the sale price",
		(Uc(10, 30, 1) == 29) && (Uc(10, 30, 5) == 29), $"{Uc(10, 30, 1)} {Uc(10, 30, 5)}");
	Check("a cent under the cheapest: a listing under the sale price that isn't a dump is undercut", Uc(25, 30, 5) == 24);
	Check("a cent under the cheapest: never under \"Never go lower than\" - cheapest 0.20 while it sold for 0.30 lists at 0.24 (80%)",
		(Uc(20, 30, 5) == 24) && (Uc(20, 30, 5, floorPct: 50) == 19) && (Uc(10, 30, 5, dumpPct: 0) == 24), $"{Uc(20, 30, 5)} {Uc(20, 30, 5, floorPct: 50)} {Uc(10, 30, 5, dumpPct: 0)}");
	Check("a cent under the cheapest: a cent under would pay under your minimum - it lists at the cheapest instead",
		(Uc(7, null, 0, minReceive: 5) == 7) && (GamerFarm.Core.Seller.ReceiveFor(7) == 5) && (Uc(8, null, 0, minReceive: 5) == 7));
	Check("a cent under the cheapest: when even the cheapest pays under your minimum, the minimum decides (gems or kept), never a higher listing",
		Uc(6, null, 0, minReceive: 5) == 5);
	Check("a cent under the cheapest: 1-cent items - never under the market's 0.03, so you always get at least 0.01",
		(Uc(3, 3, 5) == 3) && (Uc(4, null, 0) == 3) && (Uc(4, 4, 5) == 4) && (Uc(1, null, 0) == 3) && (Uc(2, null, 0, floorPct: 1) == 3) && (GamerFarm.Core.Seller.ReceiveFor(3) == 1));
	Check("a cent under the cheapest: your own listing is already the cheapest - it lists at the same price, never under yourself",
		(Uc(11, 12, 5, ours: 11) == 11) && (Uc(11, null, 0, ours: 11) == 11));
	Check("a cent under the cheapest: someone went under your listing - a cent under them; yours not in the market's answer yet - a cent under the cheapest",
		(Uc(10, null, 0, ours: 11) == 9) && (Uc(12, null, 0, ours: 11) == 11));

	// The other choices are as they were.
	Check("a cent under the cheapest: the other three choices don't change",
		(GamerFarm.Core.ListingPrice.For(new GamerFarm.Core.MarketPrice(10, ucNow, 30, 5), 0, 50, 5, 80, 10).Cents == 29)
		&& (GamerFarm.Core.ListingPrice.For(new GamerFarm.Core.MarketPrice(10, ucNow, 30, 5), 1, 50, 5, 80, 10).Cents == 10)
		&& (GamerFarm.Core.ListingPrice.For(new GamerFarm.Core.MarketPrice(10, ucNow, 30, 5), 2, 50, 5, 80, 10).Cents == 30)
		&& (GamerFarm.Core.ListingPrice.For(new GamerFarm.Core.MarketPrice(10, ucNow, 30, 1), 0, 50).Cents == null));

	// Which of our own listings is up, by market name.
	List<GamerFarm.Core.OurListings.Entry> ucOurs = [
		new(1, "440-UcHat", 9, ucNow, Tracked: true, Active: true, BuyerCents: 11),
		new(2, "440-UcHat", 10, ucNow, Tracked: true, BuyerCents: 13),
		new(3, "440-UcHat", 7, ucNow, Tracked: true, Active: true, Settled: true, BuyerCents: 9),
		new(4, "440-UcCoat", 7, ucNow, Tracked: true, Active: true, BuyerCents: 9)];
	Check("a cent under the cheapest: your cheapest listing still up is known per item - one that sold or came down doesn't count",
		(GamerFarm.Core.OurListings.UpFor(ucOurs, "440-UcHat") == 11) && (GamerFarm.Core.OurListings.UpFor(ucOurs, "440-UcCoat") == 9)
		&& (GamerFarm.Core.OurListings.UpFor(ucOurs, "440-UcBoots") == 0));

	// Right before listing: priced again, and our own listing kept level with.
	var ucGet = GamerFarm.Core.SparePrices.Get;
	GamerFarm.Core.SparePrices.Get = (path, _) => Task.FromResult<(string?, bool)>((path.Contains("UcHat", StringComparison.Ordinal)
		? "{\"success\":true,\"lowest_price\":\"$0.12\",\"volume\":\"5\",\"median_price\":\"$0.12\"}" : null, true));
	var ucOffer = new GamerFarm.Core.Seller.Offer(8801, "Team Fortress 2", "Hat", 12, 12, 10, "440-UcHat");
	var (ucListed, _) = await GamerFarm.Core.Seller.RepriceAsync(ucOffer, 1, 3, 50, null, null, CancellationToken.None, floorPct: 80);
	var (ucLevel, _) = await GamerFarm.Core.Seller.RepriceAsync(ucOffer, 1, 3, 50, null, null, CancellationToken.None, floorPct: 80, ours: 12);
	Check("a cent under the cheapest: right before listing - cheapest 0.12 goes up at 0.11; with your own at 0.12 already the cheapest, at 0.12",
		(ucListed is { BuyerCents: 11 }) && (ucLevel is { BuyerCents: 12 }), $"{ucListed?.BuyerCents} {ucLevel?.BuyerCents}");
	var ucItem = new GamerFarm.Core.SpareItem(8801, 440, GamerFarm.Core.SpareKind.Card, "440-UcHat", "Hat", true, true);
	var ucRules = new GamerFarm.Core.SpareRules { On = true, SellPrice = 3, MaxPriceCents = 100, MinSaleCents = 5, FloorPct = 80 };
	var ucDecision = new GamerFarm.Core.SpareDecision(ucItem, GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("x"), 12, 0, 11, 9);
	var (ucOwn, _) = await GamerFarm.Core.SpareRun.Repricer([ucDecision], ucRules, 1, oursOf: static _ => 12)(ucOffer, CancellationToken.None);
	var (ucFresh, _) = await GamerFarm.Core.SpareRun.Repricer([ucDecision], ucRules, 1, oursOf: static _ => 0)(ucOffer, CancellationToken.None);
	Check("a cent under the cheapest: spare items asks for your own listing of the item - level with it, not under it",
		(ucOwn is { BuyerCents: 12 }) && (ucFresh is { BuyerCents: 11 }), $"{ucOwn?.BuyerCents} {ucFresh?.BuyerCents}");
	GamerFarm.Core.SparePrices.Get = ucGet;

	// A listing of ours that is the cheapest isn't taken down to undercut itself; one somebody went under is.
	var ucUp = new GamerFarm.Core.Seller.Listing(1, 8801, "440-UcHat", GamerFarm.Core.Seller.ReceiveFor(11), ucNow.AddDays(-8), false);
	GamerFarm.Core.MarketQuote UcQuote(int lowest, int? median, int sales) => new("440-UcHat", 1, lowest, median, sales, ucNow.Ticks);
	Check("a cent under the cheapest: your listing at the cheapest stays up; somebody under it - taken down to go under them",
		!GamerFarm.Core.Seller.Undercut(ucUp, UcQuote(11, 12, 5), 3, 50, 80) && GamerFarm.Core.Seller.Undercut(ucUp, UcQuote(10, null, 0), 3, 50, 80));

	// Unsold: steps down from the new price, as before.
	var ucPrice = new GamerFarm.Core.MarketPrice(11, ucNow, 12, 5);
	Check("a cent under the cheapest: an unsold listing at 0.11 steps down to 0.10, never under 80% of what it sold for",
		(GamerFarm.Core.SpareListings.StepTo(11, ucPrice, 80, 50) == 10) && (GamerFarm.Core.SpareListings.StepTo(10, ucPrice, 80, 50) == null)
		&& (GamerFarm.Core.SpareListings.Capped(Uc(11, 12, 5)!.Value, ucPrice, new GamerFarm.Core.SpareListings.Step("440-UcHat", 11, 10, ucNow), 80) == 10));

	// The plan agrees: a cent under that would pay under the minimum lists at the cheapest; the cheapest itself under it is kept.
	GamerFarm.Core.SparePlan UcPlan(int lowest) => GamerFarm.Core.Spare.Plan(new GamerFarm.Core.SpareInput {
		Items = [ucItem, ucItem with { AssetId = 8802 }], Badges = new GamerFarm.Core.SpareBadges(new Dictionary<uint, int> { [440] = 5 }, []),
		Rules = ucRules with { NewDays = 0, Action = 2 }, Received = _ => ucNow.AddDays(-30), Price = _ => new GamerFarm.Core.MarketPrice(lowest, ucNow, null, 0),
		GemValue = _ => 40, Now = ucNow });
	var ucAt7 = UcPlan(7);
	var ucAt6 = UcPlan(6);
	Check("a cent under the cheapest: the plan lists at the cheapest when a cent under would pay under your minimum, and keeps it when even that does",
		(ucAt7.Actions.Count > 0) && ucAt7.Actions.All(static a => a.ListCents == 7) && (ucAt6.Actions.Count == 0),
		string.Join(" | ", ucAt7.Decisions.Concat(ucAt6.Decisions).Select(static d => $"{d.Verdict} {d.ListCents} {d.Why.ToEnglish()}")));

	// The choice itself.
	var ucSaved = new GamerFarm.Config.BotConfig { SpareSellPrice = 3 };
	var ucOdd = new GamerFarm.Config.BotConfig { SpareSellPrice = 7 };
	Check("a cent under the cheapest: choice 3 is kept as chosen; anything that isn't a choice is the safe default",
		(GamerFarm.Core.ListingPrice.Choice(3) == 3) && (GamerFarm.Core.ListingPrice.Choice(4) == 0) && (GamerFarm.Core.ListingPrice.Choice(-1) == 0)
		&& !GamerFarm.Config.ConfigStore.MigrateSellPrice(ucSaved, "uc") && (ucSaved.SpareSellPrice == 3)
		&& GamerFarm.Config.ConfigStore.MigrateSellPrice(ucOdd, "uc") && (ucOdd.SpareSellPrice == 0)
		&& (GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig { SpareSellPrice = 3 }).SellPrice == 3)
		&& (GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig()).SellPrice == 0));
	GamerFarm.Config.SettingDef ucDef = GamerFarm.Config.Settings.FindBot("SpareSellPrice")!;
	Check("a cent under the cheapest: offered as the fourth choice, explained with an example",
		(ucDef.Choices == "0 a cent under the real price | 1 the same as the cheapest | 2 the median sale price | 3 a cent under the cheapest")
		&& ucDef.Tooltip.Contains("cheapest 0.12 → lists at 0.11", StringComparison.Ordinal), ucDef.Tooltip);
	Check("a cent under the cheapest: the dump threshold shows for it too", GamerFarm.Config.Settings.FindBot("SpareDumpPct")!.ShowWhen == "SpareSellPrice=0|3");
	string ucJs = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot", "app.js")).Replace("\r\n", "\n");
	Check("settings page: a ShowWhen can name more than one answer (\"SpareSellPrice=0|3\")", ucJs.Contains("const same = want.split('|').includes(value);", StringComparison.Ordinal));
	List<string> ucLang = [];

	foreach (string f in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot", "lang"), "*.json")) {
		using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(f));
		System.Text.Json.JsonElement s = doc.RootElement.GetProperty("settings").GetProperty("SpareSellPrice");
		string choices = s.GetProperty("choices").GetString() ?? "";
		string tip = s.GetProperty("tip").GetString() ?? "";

		if (!choices.Contains("| 3 ", StringComparison.Ordinal) || (choices.Split('|').Length != 4) || !tip.Contains("0.12", StringComparison.Ordinal) || !tip.Contains("0.11", StringComparison.Ordinal)) {
			ucLang.Add(Path.GetFileName(f));
		}
	}

	Check("a cent under the cheapest: every language offers the four choices and the example", ucLang.Count == 0, string.Join(",", ucLang));
}

// ── 1.8.2: the next wake time picked at bedtime, and no break into bed ──
internal static void Block273() {
	const BindingFlags NwInst = BindingFlags.NonPublic | BindingFlags.Instance;
	const BindingFlags NwStat = BindingFlags.NonPublic | BindingFlags.Static;
	Type nwT = typeof(GamerFarm.Modules.HumanMode);
	FieldInfo NwF(string f) => nwT.GetField(f, NwInst) ?? throw new MissingFieldException(f);
	T NwGet<T>(object h, string f) => (T) NwF(f).GetValue(h)!;
	void NwSet(object h, string f, object? v) => NwF(f).SetValue(h, v);
	object? NwCall(object h, string m, params object?[] args) => nwT.GetMethod(m, NwInst)!.Invoke(h, args);
	MethodInfo nwRoll = nwT.GetMethod("RollDayWith", NwStat)!;
	MethodInfo nwRollWaking = nwT.GetMethod("RollDayWaking", NwStat)!;
	int NwI(object d, string n) => (int) d.GetType().GetProperty(n)!.GetValue(d)!;
	string nwRepo = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..");
	string NwSrc(string rel) => File.ReadAllText(Path.Combine(nwRepo, rel)).Replace("\r\n", "\n");
	string Hm(DateTime t) => t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

	string nwRealRoot = GamerFarm.Config.ConfigStore.Root;
	string nwRoot = Path.Combine(Path.GetTempPath(), "nf-wake-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(nwRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(nwRoot);
	bool nwWasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	List<GamerFarm.Core.Bot> nwBots = [];

	try {
		// Gets on at 14:00 give or take 45 minutes: up somewhere in 13:15-14:45.
		GamerFarm.Config.BotConfig NwCfg() => new() { LegitMode = true, GameWeights = "730:100", DayStartTime = 14 * 60, DayStartVaryMinutes = 45, DayOffChancePct = 0 };
		GamerFarm.Modules.HumanMode NwMode(string name, GamerFarm.Config.BotConfig cfg, int seed) {
			var bot = new GamerFarm.Core.Bot(name, cfg);
			var mode = new GamerFarm.Modules.HumanMode(bot);
			bot.AddModule(mode);
			NwSet(mode, "_rng", new Random(seed));
			nwBots.Add(bot);

			return mode;
		}

		// A plan whose bedtime was a few minutes ago, its day played: asleep, the next day not rolled yet.
		DateTime now = DateTime.Now;
		DateTime planDate = now.Date.AddDays(-1);
		DateTime bed = now.AddMinutes(-5);
		void AfterBed(GamerFarm.Modules.HumanMode m) {
			int bedAt = (int) (bed - planDate).TotalMinutes;
			NwSet(m, "_dayStamp", planDate.DayOfYear);
			NwSet(m, "_wakeMinuteOfDay", 10 * 60);
			NwSet(m, "_bedIsTomorrow", bedAt >= 24 * 60);
			NwSet(m, "_bedHour", bedAt / 60 % 24);
			NwSet(m, "_bedMinute", bedAt % 60);
			NwSet(m, "_targetMinutes", 300);
			NwSet(m, "_playedMinutesToday", 300);
			NwSet(m, "_stayUpUntil", DateTime.MinValue);
			NwSet(m, "_phase", GamerFarm.Modules.HumanMode.Phase.Asleep);
		}

		var nwCfg = NwCfg();
		string modeName = "harness-wake-" + Guid.NewGuid().ToString("N")[..6];
		var mode = NwMode(modeName, nwCfg, 1821);
		AfterBed(mode);
		DateTime nextDay = GamerFarm.Modules.HumanMode.NextDayFor(planDate, now, nwCfg);

		// Nothing picked yet (the first start): the window, as before.
		Check("next wake: before one is picked, asleep says the window it gets up in",
			mode.Status.Contains("up 13:15-14:45", StringComparison.Ordinal), mode.Status);

		NwCall(mode, "PickNextWake");
		DateTime picked = NwGet<DateTime>(mode, "_nextWake");
		int pickedMin = (int) (picked - nextDay).TotalMinutes;
		Check("next wake: picked at bedtime, on the next day, inside its window",
			(picked.Date == nextDay) && (pickedMin >= (13 * 60) + 15) && (pickedMin <= (14 * 60) + 45), $"{picked:yyyy-MM-dd HH:mm} for {nextDay:yyyy-MM-dd}");
		Check("next wake: asleep says that time, not the window",
			mode.Status.Contains("up " + Hm(picked), StringComparison.Ordinal) && !mode.Status.Contains("13:15-14:45", StringComparison.Ordinal), mode.Status);
		Check("next wake: the chips, the columns and mini mode get the one time too",
			(mode.UpWindowNow is { } upw) && (upw.From == picked) && (upw.To == picked) && (mode.NextChange == picked.ToUniversalTime())
			&& (GamerFarm.Core.StateTime.When("asleep", mode.NextChange, DateTime.UtcNow, mode.UpWindowNow).ToEnglish() == "up " + Hm(picked)),
			$"{mode.UpWindowNow} {mode.NextChange}");

		NwCall(mode, "PickNextWake");
		Check("next wake: picked once - asking again keeps it", NwGet<DateTime>(mode, "_nextWake") == picked);

		// The same seed, the same pick: it's the day's own dice, nothing else.
		var again = NwMode("harness-wake-" + Guid.NewGuid().ToString("N")[..6], NwCfg(), 1821);
		AfterBed(again);
		NwCall(again, "PickNextWake");
		Check("next wake: a seeded run picks the same time", NwGet<DateTime>(again, "_nextWake") == picked, $"{NwGet<DateTime>(again, "_nextWake"):HH:mm}");

		// A restart: the saved day brings the picked time back.
		GamerFarm.Modules.HumanDay? saved = GamerFarm.Modules.HumanDay.Load(modeName, planDate);
		var restarted = NwMode(modeName, NwCfg(), 99);
		NwCall(restarted, "Restore", saved);
		NwSet(restarted, "_dayStamp", planDate.DayOfYear);
		NwSet(restarted, "_phase", GamerFarm.Modules.HumanMode.Phase.Asleep);
		NwCall(restarted, "PickNextWake");
		Check("next wake: a restart keeps the picked time",
			(saved?.NextWake == picked) && (NwGet<DateTime>(restarted, "_nextWake") == picked) && restarted.Status.Contains("up " + Hm(picked), StringComparison.Ordinal),
			$"{saved?.NextWake:HH:mm} {restarted.Status}");

		// The day starts: it gets up at the very time it said, and the pick is used up.
		NwCall(restarted, "RollFor", nextDay, bed, null);
		Check("next wake: the day starts at the picked time",
			(NwGet<int>(restarted, "_wakeMinuteOfDay") == pickedMin) && (NwGet<DateTime>(restarted, "_nextWake") == DateTime.MinValue),
			$"{NwGet<int>(restarted, "_wakeMinuteOfDay")} vs {pickedMin}");

		// Settings changed since: a time outside the window as set now isn't kept.
		Check("next wake: a pick outside the window as set now is picked again",
			!GamerFarm.Modules.HumanMode.PickHolds(picked, nextDay, new GamerFarm.Config.BotConfig { DayStartTime = 9 * 60, DayStartVaryMinutes = 15 })
			&& GamerFarm.Modules.HumanMode.PickHolds(picked, nextDay, nwCfg) && !GamerFarm.Modules.HumanMode.PickHolds(picked, nextDay.AddDays(1), nwCfg));

		// A 'wake' after bedtime moves bed: the pick goes, and is made again when it gets there.
		var woken = NwMode("harness-wake-" + Guid.NewGuid().ToString("N")[..6], NwCfg(), 5);
		AfterBed(woken);
		NwCall(woken, "PickNextWake");
		woken.WakeNow();
		Check("next wake: a 'wake' after bedtime never keeps a pick made against the old bedtime", NwGet<DateTime>(woken, "_nextWake") == DateTime.MinValue);

		// Done for today in the evening, and a day off: "back" at the picked time too.
		var done = NwMode("harness-wake-" + Guid.NewGuid().ToString("N")[..6], NwCfg(), 6);
		AfterBed(done);
		NwSet(done, "_phase", GamerFarm.Modules.HumanMode.Phase.DoneForToday);
		NwCall(done, "PickNextWake");
		DateTime donePick = NwGet<DateTime>(done, "_nextWake");
		NwSet(done, "_phase", GamerFarm.Modules.HumanMode.Phase.DayOff);
		Check("next wake: done for today and a day off say the picked time",
			(donePick != DateTime.MinValue) && done.Status.Contains("back " + Hm(donePick), StringComparison.Ordinal), done.Status);

		// Over a thousand seeded days: the pick, rolled by the day's own rules, is always the day's wake.
		int moved = 0, outside = 0;

		for (int d = 0; d < 1000; d++) {
			DateTime date = new DateTime(2026, 1, 5).AddDays(d);
			DateTime lastBed = date.AddMinutes(-((24 * 60) - 60 - (d % 240)));   // 01:00-05:00 the night before... or the evening
			Random dice = new(d);
			object pickRoll = nwRoll.Invoke(null, [nwCfg, date, 70, true, lastBed, dice, null])!;
			int w = NwI(pickRoll, "WakeMinute");
			object day = nwRollWaking.Invoke(null, [nwCfg, date, 70, true, lastBed, new Random(d + 7), null, (int?) w])!;
			moved += NwI(day, "WakeMinute") != w ? 1 : 0;
			outside += (w < (13 * 60) + 15) || (w > (14 * 60) + 45) ? 1 : 0;
		}

		Check("next wake: over 1000 seeded days the picked time is the day's wake, always inside the window", (moved == 0) && (outside == 0), $"{moved} moved, {outside} outside");

		// ── no break into bed ──
		Check("no break into bed: a break must be over 12 minutes before bedtime",
			GamerFarm.Modules.HumanMode.BreakFitsBeforeBed(10, 40) && !GamerFarm.Modules.HumanMode.BreakFitsBeforeBed(21, 10)
			&& !GamerFarm.Modules.HumanMode.BreakFitsBeforeBed(1, 12) && !GamerFarm.Modules.HumanMode.BreakFitsBeforeBed(20, 31));

		// Thousands of sittings ending at every distance from bed, through the real end-of-sitting code.
		var cfgB = NwCfg();
		cfgB.SignOutOnBreakChancePct = 0;
		var breaker = NwMode("harness-wake-" + Guid.NewGuid().ToString("N")[..6], cfgB, 1847);
		int crossed = 0, nearBed = 0, breaks = 0, beds = 0, bedWithRoom = 0, notBedInLastMinutes = 0;

		for (int i = 0; i < 3000; i++) {
			DateTime t = DateTime.Now;
			int toBed = i % 240;   // 0 to 4 hours to bedtime
			DateTime bedAt = t.AddMinutes(toBed).AddSeconds(30);
			int bedMin = (int) (bedAt - t.Date).TotalMinutes;
			NwSet(breaker, "_dayStamp", t.DayOfYear);
			NwSet(breaker, "_wakeMinuteOfDay", 0);
			NwSet(breaker, "_bedIsTomorrow", bedMin >= 24 * 60);
			NwSet(breaker, "_bedHour", bedMin / 60 % 24);
			NwSet(breaker, "_bedMinute", bedMin % 60);
			NwSet(breaker, "_targetMinutes", 900);
			NwSet(breaker, "_playedMinutesToday", 0);
			NwSet(breaker, "_mealCap", 2);
			NwSet(breaker, "_mealsUsed", i % 3 == 0 ? 0 : 2);
			NwSet(breaker, "_stayUpUntil", DateTime.MinValue);
			NwSet(breaker, "_nextWake", DateTime.MinValue);
			NwSet(breaker, "_game", 730u);
			NwSet(breaker, "_phase", GamerFarm.Modules.HumanMode.Phase.Playing);
			NwCall(breaker, "EndSession");

			var phase = NwGet<GamerFarm.Modules.HumanMode.Phase>(breaker, "_phase");

			if (phase is GamerFarm.Modules.HumanMode.Phase.ShortBreak or GamerFarm.Modules.HumanMode.Phase.MealBreak) {
				breaks++;
				DateTime ends = NwGet<DateTime>(breaker, "_phaseEnds").ToLocalTime();
				crossed += ends > bedAt ? 1 : 0;
				nearBed += ends > bedAt.AddMinutes(-12) ? 1 : 0;
				notBedInLastMinutes += toBed < 12 ? 1 : 0;
			} else if (breaker.InBed) {
				beds++;
				// Early only for a break that wouldn't have fitted: never with more room than the longest break (meal: 35+40) and 12 minutes.
				bedWithRoom += toBed > 35 + 40 + 12 + 1 ? 1 : 0;
			}
		}

		Check("no break into bed: over 3000 seeded sittings no break ends after bedtime, or within 12 minutes of it",
			(crossed == 0) && (nearBed == 0) && (breaks > 1000), $"{breaks} breaks, {crossed} crossed bedtime, {nearBed} within 12m of it");
		Check("no break into bed: in the last minutes before bedtime it just goes to bed, and never early with room for a break",
			(notBedInLastMinutes == 0) && (bedWithRoom == 0) && (beds > 0), $"{beds} to bed, {notBedInLastMinutes} breaks in the last minutes, {bedWithRoom} early with room");

		// Going to bed early moves bedtime to then, so the night and the next wake count from it - and says when it's up.
		DateTime soonBed = DateTime.Now.AddMinutes(5);
		int soonMin = (int) (soonBed - DateTime.Now.Date).TotalMinutes;
		NwSet(breaker, "_dayStamp", DateTime.Now.DayOfYear);
		NwSet(breaker, "_bedIsTomorrow", soonMin >= 24 * 60);
		NwSet(breaker, "_bedHour", soonMin / 60 % 24);
		NwSet(breaker, "_bedMinute", soonMin % 60);
		NwSet(breaker, "_nextWake", DateTime.MinValue);
		NwSet(breaker, "_game", 730u);
		NwSet(breaker, "_phase", GamerFarm.Modules.HumanMode.Phase.Playing);
		NwCall(breaker, "EndSession");
		Check("no break into bed: five minutes from bed it goes now, bedtime moves to now, and it says when it's up",
			breaker.InBed && (breaker.TodayTimes == null) && (NwGet<DateTime>(breaker, "_nextWake") != DateTime.MinValue) && breaker.Status.Contains("up " + Hm(NwGet<DateTime>(breaker, "_nextWake")), StringComparison.Ordinal),
			breaker.Status);

		// A break that bedtime comes in the middle of anyway (the plan rolled again during it): it isn't back tonight.
		var late = NwMode("harness-wake-" + Guid.NewGuid().ToString("N")[..6], NwCfg(), 8);
		AfterBed(late);
		DateTime lateBed = DateTime.Now.AddMinutes(10);
		// The plan day that bedtime belongs to: yesterday's plan can't have a bed two days on, which "10 minutes from now"
		// was at 23:50 (GitHub's Macs run on UTC, and this failed there just before midnight).
		DateTime latePlan = lateBed.AddHours(-12).Date;
		NwSet(late, "_dayStamp", latePlan.DayOfYear);
		int lateMin = (int) (lateBed - latePlan).TotalMinutes;
		NwSet(late, "_bedIsTomorrow", lateMin >= 24 * 60);
		NwSet(late, "_bedHour", lateMin / 60 % 24);
		NwSet(late, "_bedMinute", lateMin % 60);
		NwSet(late, "_phaseEnds", DateTime.UtcNow.AddMinutes(21));
		NwSet(late, "_phase", GamerFarm.Modules.HumanMode.Phase.ShortBreak);
		string shortLine = late.Status;
		bool shortInto = late.BreakIntoBed;
		DateTime? shortNext = late.NextChange;
		NwSet(late, "_phase", GamerFarm.Modules.HumanMode.Phase.MealBreak);
		string mealLine = late.Status;
		NwSet(late, "_phaseEnds", DateTime.UtcNow.AddMinutes(5));
		string fitsLine = late.Status;
		Check("no break into bed: a break bedtime comes in says \"then off for the night\", not \"back in\"",
			(shortLine == "short break · then off for the night") && (mealLine == "meal break · then off for the night") && fitsLine.StartsWith("meal break · back in", StringComparison.Ordinal),
			$"{shortLine} | {mealLine} | {fitsLine}");
		Check("no break into bed: ...and counts to bedtime, the next change",
			shortInto && (shortNext is { } sn) && (Math.Abs((sn - lateBed.ToUniversalTime()).TotalMinutes) < 1.01), $"{shortNext}");
		Check("no break into bed: the chip and mini mode say it too",
			(GamerFarm.Core.StateTime.When("break", DateTime.UtcNow.AddMinutes(9), DateTime.UtcNow, null, true).ToEnglish() == "then off for the night")
			&& (GamerFarm.Core.StateTime.When("break", DateTime.UtcNow.AddMinutes(9), DateTime.UtcNow).ToEnglish() == "9m to go")
			&& NwSrc("src/GamerFarm/Web/WebHost.cs").Contains("IntoBed = StateTime.IntoBed(b),", StringComparison.Ordinal)
			&& NwSrc("src/GamerFarm/wwwroot/app.js").Contains("if (b.IntoBed) return `${b.Status} · ${t('then off for the night')}`;", StringComparison.Ordinal)
			&& NwSrc("src/GamerFarm/Core/BotStatus.cs").Contains(": human.BreakIntoBed ? new Said(\"then off for the night\")", StringComparison.Ordinal));
		Check("next wake: the wording - the picked time, or the window before there is one",
			(GamerFarm.Modules.HumanMode.NextUpText(new DateTime(2026, 10, 15, 13, 52, 0), new DateTime(2026, 10, 14), new DateTime(2026, 10, 15, 2, 0, 0), nwCfg) == "13:52")
			&& (GamerFarm.Modules.HumanMode.NextUpText(null, new DateTime(2026, 10, 14), new DateTime(2026, 10, 15, 2, 0, 0), nwCfg) == "13:15-14:45"));
	} finally {
		foreach (GamerFarm.Core.Bot b in nwBots) {
			b.DisposeAsync().AsTask().GetAwaiter().GetResult();
		}

		GamerFarm.Log.Suppressed = nwWasSuppressed;
		GamerFarm.Config.ConfigStore.UseRoot(nwRealRoot);
		TestTemp.Gone(nwRoot);
	}
}

// ── 1.8.5 sent trade offers: each one that ends is said once - accepted (green), declined, expired; never one its sender took back,
// never old history, never twice (restarts included) ──
internal static async Task Block274Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-sent-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		GamerFarm.Core.TradeOffers.Item It(ulong asset, string name) => new(753, "6", asset, asset, 0, 1, "Pony Island Trading Card", name, 405640, true);
		GamerFarm.Core.TradeOffers.Offer Sent(ulong id, int state, int gave = 3) =>
			new(id, 76561198000000001, state, true, null, [.. Enumerable.Range(1, gave).Select(i => It((ulong) (id * 10 + (ulong) i), "Louey"))], []);
		var sbot = new GamerFarm.Core.Bot("harness-sent", new GamerFarm.Config.BotConfig());
		List<GamerFarm.Core.TradeOffers.Offer> now = [];
		List<DateTime> asked = [];
		GamerFarm.Modules.Trading Watcher() => new(sbot) {
			ReadSent = (since, _) => { asked.Add(since); return Task.FromResult<List<GamerFarm.Core.TradeOffers.Offer>?>([.. now]); },
			ReadName = static (_, _) => Task.FromResult("pookie")
		};
		List<string> SaidNow(long since) => [.. Log.Recent(500).Where(e => (e.Seq > since) && (e.Source == "harness-sent")).Select(static e => $"{e.Level} {e.Said.ToEnglish()}")];
		long Mark() => Log.Recent(1).LastOrDefault()?.Seq ?? 0;

		var w = Watcher();
		now = [Sent(1, GamerFarm.Core.TradeOffers.Accepted)];
		long m0 = Mark();
		await w.WatchSentAsync(CancellationToken.None);
		Check("sent offers: the first look ever only notes the time - nothing from before is dug up", (asked.Count == 0) && (SaidNow(m0).Count == 0)
			&& GamerFarm.Modules.Trading.LoadSent("harness-sent").Since != default);

		GamerFarm.Modules.Trading.SentGap = TimeSpan.Zero;
		now = [Sent(2, GamerFarm.Core.TradeOffers.Accepted), Sent(3, GamerFarm.Core.TradeOffers.Declined, 1), Sent(4, GamerFarm.Core.TradeOffers.Active),
			Sent(5, 6), Sent(6, GamerFarm.Core.TradeOffers.Expired)];
		long m1 = Mark();
		await w.WatchSentAsync(CancellationToken.None);
		List<string> said = SaidNow(m1);
		Check("sent offers: accepted said green with what went, declined and expired said once each; still out or taken back by its sender - nothing",
			(said.Count == 3) && said.Contains("GOOD pookie accepted your trade offer · you gave 3 item(s): 3× Louey")
			&& said.Contains("INFO pookie declined your trade offer (you'd have given 1 item(s): Louey)") && said.Contains("INFO your trade offer to pookie expired"),
			string.Join(" | ", said));

		long m2 = Mark();
		await Watcher().WatchSentAsync(CancellationToken.None);   // a restart: a new module, the same file
		Check("sent offers: never said twice - a restart reads from the last look (with a little overlap) and remembers what it said",
			(SaidNow(m2).Count == 0) && (asked.Count == 2) && (asked[1] > asked[0].AddMinutes(-6)), string.Join(" | ", SaidNow(m2)));

		Check("sent offers: a countered offer, one Steam cancelled unconfirmed, and one whose items are gone each get a plain line",
			(GamerFarm.Modules.Trading.SentSaid(Sent(7, GamerFarm.Core.TradeOffers.Countered), "pookie")?.ToEnglish() == "pookie answered your trade offer with a counter-offer")
			&& (GamerFarm.Modules.Trading.SentSaid(Sent(8, GamerFarm.Core.TradeOffers.CanceledBySecondFactor), "pookie")?.ToEnglish().Contains("wasn't confirmed in time", StringComparison.Ordinal) == true)
			&& (GamerFarm.Modules.Trading.SentSaid(Sent(9, GamerFarm.Core.TradeOffers.InvalidItems), "pookie")?.ToEnglish().Contains("its items are gone", StringComparison.Ordinal) == true)
			&& (GamerFarm.Modules.Trading.SentSaid(Sent(10, 6), "pookie") == null));
	} finally {
		GamerFarm.Modules.Trading.SentGap = TimeSpan.FromMinutes(15);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		try {
			Directory.Delete(tmpRoot, true);
		} catch {
			// the temp folder empties itself eventually
		}
	}
}

// ── 1.8.5 'sets': a game written down as "app 1085220" shows its real name once it's known ──
internal static void Block275() {
	// 999971 was named by its item's Game tag in the spare items checks above - nothing learned here (learning saves the names file)
	Check("sets: the stand-in \"app N\" gives way to the real name; a real name written down stays; unknown stays the stand-in",
		(GamerFarm.Core.SetFinder.Named(999_971, "app 999971") == "Spacebase Made Up") && (GamerFarm.Core.SetFinder.Named(999_971, "") == "Spacebase Made Up")
		&& (GamerFarm.Core.SetFinder.Named(999_002, "Kept Name") == "Kept Name") && (GamerFarm.Core.SetFinder.Named(999_003, "app 999003") == "app 999003"));
}

// ── 1.8.5 back up: the machine restarting told apart from gamer.farm alone stopping, when the boot time can be trusted ──
internal static void Block276() {
	DateTime rsNow = new(2026, 10, 25, 20, 0, 0, DateTimeKind.Utc);
	var ended = GamerFarm.Core.RunState.Read($"running {rsNow.AddMinutes(-30).Ticks}");
	string restarted = GamerFarm.Core.RunState.Line(ended, rsNow, 3, rsNow.AddMinutes(-4))?.ToEnglish() ?? "";
	string crashed = GamerFarm.Core.RunState.Line(ended, rsNow, 3, rsNow.AddDays(-2))?.ToEnglish() ?? "";
	string unknown = GamerFarm.Core.RunState.Line(ended, rsNow, 3, null)?.ToEnglish() ?? "";
	Check("run state 1.8.5: booted after it was last seen - the machine restarted; booted before - a crash; not known - either (as before)",
		restarted.Contains("the machine restarted (a power cut or a reboot) at about", StringComparison.Ordinal) && restarted.Contains("30m ago", StringComparison.Ordinal)
		&& crashed.Contains("stopped unexpectedly (a crash - the machine kept running)", StringComparison.Ordinal)
		&& unknown.Contains("(a crash, a power cut or the machine restarting)", StringComparison.Ordinal), $"{restarted} | {crashed} | {unknown}");
	long bt = new DateTimeOffset(rsNow.AddHours(-5)).ToUnixTimeSeconds();
	Check("run state 1.8.5: /proc/stat's boot time is trusted only when /proc/uptime agrees - proot on an Android box makes both up",
		(GamerFarm.Core.RunState.Booted($"cpu 1 2 3\nbtime {bt}\nprocesses 9\n", "18000.50 9.0", rsNow) == rsNow.AddHours(-5))
		&& (GamerFarm.Core.RunState.Booted("btime 1680020856\n", "124.08 932.80", rsNow) == null)
		&& (GamerFarm.Core.RunState.Booted("cpu 1\n", "5 5", rsNow) == null) && (GamerFarm.Core.RunState.Booted($"btime {bt}\n", "x", rsNow) == null));
}

// ── 1.8.5 a machine on UTC: human-mode accounts live its clock - said once at start; a real time zone, or no human mode - nothing ──
internal static void Block277() {
	var st = TimeZoneInfo.CreateCustomTimeZone("St Johns test", TimeSpan.FromHours(-3.5), "St Johns test", "St Johns test");
	string utcSaid = GamerFarm.Modules.HumanMode.ClockWarning(TimeZoneInfo.Utc, ["new", "old"])?.ToEnglish() ?? "";
	Check("clock: UTC with human-mode accounts - warned, naming them; a real zone or no human-mode account - nothing",
		utcSaid.Contains("clock is set to UTC, and the day of new, old", StringComparison.Ordinal) && (GamerFarm.Modules.HumanMode.ClockWarning(st, ["new"]) == null)
		&& (GamerFarm.Modules.HumanMode.ClockWarning(TimeZoneInfo.Utc, []) == null), utcSaid);
}

// ── 1.8.5 fixes from the TV box: rep4rep.com down isn't the token, the buying limit said in words, saves survive a power cut,
// the app's own listings travel in backups ──
internal static void Block278() {
	string src = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string Src(params string[] parts) => File.ReadAllText(Path.Combine([src, .. parts])).Replace("\r\n", "\n");
	string Addon(params string[] parts) => File.ReadAllText(Path.Combine([src, "..", "..", "addons", "rep4rep", .. parts])).Replace("\r\n", "\n");
	string r4r = Addon("Rep4RepApi.cs"), r4rMod = Addon("Commenter.cs");
	Check("rep4rep 1.8.5: no answer from rep4rep.com (a 503) isn't 'not registered' - the profile isn't added again, the token isn't blamed",
		r4r.Contains("return (null, HasToken);", StringComparison.Ordinal) && r4r.Contains("if (id != null || !autoAdd || unanswered || KeyRefused) {", StringComparison.Ordinal)
		&& r4rMod.Contains("(string? id, _unanswered, bool linked) = await lookup.WaitAsync(ct).ConfigureAwait(false);", StringComparison.Ordinal)
		&& r4rMod.Contains("if (_unanswered) {", StringComparison.Ordinal) && !r4r.Contains("public bool Unanswered", StringComparison.Ordinal));
	string buyer = Src("Modules", "CardBuyer.cs");
	Check("buying 1.8.5: the week's or the day's limit spent is said once in those words, not 'waits for the set finder'",
		buyer.Contains("buying waits: this week's {0} is spent ({1} in the last 7 days)", StringComparison.Ordinal) && buyer.Contains("LimitSaid.TryAdd(Bot.Name, true)", StringComparison.Ordinal)
		&& buyer.Contains("LimitSaid.TryRemove(Bot.Name, out _);", StringComparison.Ordinal));
	string atomic = Src("AtomicFile.cs");
	string afDir = Path.Combine(Path.GetTempPath(), "nf-atomic-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(afDir);

	try {
		string afFile = Path.Combine(afDir, "cheevo-new.json");
		File.WriteAllText(afFile, "old");
		GamerFarm.AtomicFile.Write(afFile, "{\"ok\":true}");
		Check("saves 1.8.5: written to disk (flushed) before the swap - a power cut left a file of zero bytes; the new text replaces the old whole",
			(atomic.Split("Flush(flushToDisk: true)").Length - 1 == 2) && (File.ReadAllText(afFile) == "{\"ok\":true}") && (Directory.GetFiles(afDir).Length == 1));
	} finally {
		Directory.Delete(afDir, true);
	}

	var pattern = (System.Text.RegularExpressions.Regex) typeof(GamerFarm.Core.Backup).GetMethod("Pattern", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!;
	Check("backups 1.8.5: the listings gamer.farm made go in a backup - an account moved to another machine still takes down and relists its own",
		pattern.IsMatch("state/listed-new.json") && !pattern.IsMatch("state/listed-new.json.bak"));
}

// ── 1.8.5 the internet gone for every account and back: one line when it's over; one account reconnecting, a short blip or the first sign-in - nothing ──
internal static void Block279() {
	DateTime o0 = new(2026, 10, 25, 20, 0, 0, DateTimeKind.Utc);
	var on = GamerFarm.Core.BotState.Online;
	var re = GamerFarm.Core.BotState.Reconnecting;
	var stopped = GamerFarm.Core.BotState.Stopped;
	var w = new GamerFarm.Core.OutageWatch.Watch(null, false);
	(w, var s0) = GamerFarm.Core.OutageWatch.Step(w, [GamerFarm.Core.BotState.LoggingIn, re, re], o0);
	(w, var s1) = GamerFarm.Core.OutageWatch.Step(w, [on, on, on], o0.AddMinutes(9));
	bool firstQuiet = (s0 == null) && (s1 == null) && w.Up;
	(w, var s2) = GamerFarm.Core.OutageWatch.Step(w, [re, on, on], o0.AddMinutes(10));
	(w, var s3) = GamerFarm.Core.OutageWatch.Step(w, [on, on, on], o0.AddMinutes(30));
	bool oneQuiet = (s2 == null) && (s3 == null);
	(w, _) = GamerFarm.Core.OutageWatch.Step(w, [re, re, re], o0.AddMinutes(40));
	(w, var s4) = GamerFarm.Core.OutageWatch.Step(w, [on, on, on], o0.AddMinutes(42));
	bool blipQuiet = s4 == null;
	(w, _) = GamerFarm.Core.OutageWatch.Step(w, [re, re, stopped], o0.AddMinutes(50));
	(w, _) = GamerFarm.Core.OutageWatch.Step(w, [re, re, stopped], o0.AddMinutes(58));
	(w, var s5) = GamerFarm.Core.OutageWatch.Step(w, [on, re, stopped], o0.AddMinutes(63));
	(w, var s6) = GamerFarm.Core.OutageWatch.Step(w, [on, on, stopped], o0.AddMinutes(64));
	(w, var s7) = GamerFarm.Core.OutageWatch.Step(w, [on, on, stopped], o0.AddMinutes(65));
	Check("outage: every account (meant to be on) cut off 5m+ - said once when all are back, with how long; the first sign-in, one account, a 2m blip - nothing",
		firstQuiet && oneQuiet && blipQuiet && (s5 == null) && (s6?.ToEnglish() == "back online after 14m offline · all 2 account(s) signed back in") && (s7 == null),
		s6?.ToEnglish() ?? "nothing said");

	// 1.8.5 edge: a long outage, then every account paused (so none are "meant to be on") - never a false "back online · all 0 accounts"
	var pw = new GamerFarm.Core.OutageWatch.Watch(null, false);
	(pw, _) = GamerFarm.Core.OutageWatch.Step(pw, [on, on], o0);                         // up
	(pw, _) = GamerFarm.Core.OutageWatch.Step(pw, [re, re], o0.AddMinutes(10));           // both lost - outage starts
	(pw, _) = GamerFarm.Core.OutageWatch.Step(pw, [re, re], o0.AddMinutes(16));           // 6m later -> a long outage
	(pw, var p1) = GamerFarm.Core.OutageWatch.Step(pw, new List<GamerFarm.Core.BotState>(), o0.AddMinutes(18));   // all paused mid-outage
	(pw, var p2) = GamerFarm.Core.OutageWatch.Step(pw, [on, on], o0.AddMinutes(25));      // back
	Check("outage edge: all accounts paused during an outage never fire a false 'all 0 accounts' line; the real return still fires once they're back",
		(p1 == null) && (p2?.ToEnglish() == "back online after 15m offline · all 2 account(s) signed back in"), p1?.ToEnglish() ?? $"p2={p2?.ToEnglish()}");
}

// ── 1.8.5 the machine's health: memory, storage, heat - said plainly; a warning once each, again only after it recovered ──
internal static void Block280() {
	DateTime h0 = new(2026, 10, 25, 20, 0, 0, DateTimeKind.Utc);
	string line = GamerFarm.Core.BoxHealth.Line(new(2458, 3174, 54.4))?.ToEnglish() ?? "";
	Check("health: the line says what's known, nothing when nothing is", (line == "2.4 GB memory free · 3.1 GB storage free · 54°C")
		&& (GamerFarm.Core.BoxHealth.Line(new(null, 800, null))?.ToEnglish() == "800 MB storage free") && (GamerFarm.Core.BoxHealth.Line(new(null, null, null)) == null), line);
	var hw = new GamerFarm.Core.BoxHealth.Watch(null, new HashSet<string>());
	(hw, var w0) = GamerFarm.Core.BoxHealth.Step(hw, new(2000, 5000, 85), h0);
	(hw, var w1) = GamerFarm.Core.BoxHealth.Step(hw, new(2000, 5000, 86), h0.AddMinutes(9));
	(hw, var w2) = GamerFarm.Core.BoxHealth.Step(hw, new(2000, 5000, 84), h0.AddMinutes(10));
	(hw, var w3) = GamerFarm.Core.BoxHealth.Step(hw, new(2000, 5000, 84), h0.AddMinutes(11));
	(hw, var w4) = GamerFarm.Core.BoxHealth.Step(hw, new(150, 600, 60), h0.AddMinutes(12));
	(hw, var w5) = GamerFarm.Core.BoxHealth.Step(hw, new(150, 600, 85), h0.AddMinutes(13));
	(hw, var w6) = GamerFarm.Core.BoxHealth.Step(hw, new(2000, 5000, 60), h0.AddMinutes(14));
	(hw, var w7) = GamerFarm.Core.BoxHealth.Step(hw, new(150, 5000, 60), h0.AddMinutes(15));
	Check("health: hot only after 10 minutes over 80°C; each warning once; storage under 1 GB and memory under 200 MB warned; again only after recovering",
		(w0.Count == 0) && (w1.Count == 0) && (w2.Count == 1) && w2[0].ToEnglish().StartsWith("the machine is running hot - 84°C for over 10 minutes", StringComparison.Ordinal)
		&& (w3.Count == 0) && (w4.Count == 2) && (w5.Count == 0) && (w6.Count == 0) && (w7.Count == 1) && w7[0].ToEnglish().Contains("nearly out of memory - 150 MB free", StringComparison.Ordinal),
		string.Join(" | ", w2.Concat(w4).Concat(w7).Select(static x => x.ToEnglish())));
}

// ── 1.8.5 the daily backup to Telegram: on by default, only the password-locked file ever goes, three tries, never held up ──
internal static void Block281() {
	string src = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string schedule = File.ReadAllText(Path.Combine(src, "Core", "BackupSchedule.cs"));
	string notifier = File.ReadAllText(Path.Combine(src, "Core", "Notifier.cs"));
	Check("backup to Telegram: on by default; sent after the backup is saved, off its thread, only with Telegram connected",
		new GamerFarm.Config.GlobalConfig().BackupToTelegram && (GamerFarm.Config.Settings.FindGlobal("BackupToTelegram")?.Kind == GamerFarm.Config.SettingKind.Bool)
		&& schedule.Contains("if (g.BackupToTelegram && Notifier.TelegramConnected) {", StringComparison.Ordinal)
		&& schedule.Contains("_ = Task.Run(() => Notifier.SendBackupAsync(path, CancellationToken.None));", StringComparison.Ordinal));
	Check("backup to Telegram: only a .nfbackup (password-locked) file ever goes, by sendDocument, three tries; nothing without a chat",
		notifier.Contains("!path.EndsWith(\".nfbackup\", StringComparison.OrdinalIgnoreCase)", StringComparison.Ordinal)
		&& notifier.Contains("/sendDocument\"", StringComparison.Ordinal) && notifier.Contains("for (int attempt = 0; attempt < 3; attempt++) {", StringComparison.Ordinal)
		&& !GamerFarm.Core.Notifier.SendBackupAsync(Path.Combine(Path.GetTempPath(), "secret.key"), CancellationToken.None).GetAwaiter().GetResult());
}

// ── 1.8.6 review fixes: real UTC+0 places aren't warned, a failed account never holds an outage open, health warnings
// clear only well past the line, the uptime is the app's own, sent offers on their own clock, Windows shutdown isn't a crash ──
internal static void Block282() {
	var reykjavik = TimeZoneInfo.CreateCustomTimeZone("Atlantic/Reykjavik", TimeSpan.Zero, "Reykjavik", "Reykjavik");
	var etcUtc = TimeZoneInfo.CreateCustomTimeZone("Etc/UTC", TimeSpan.Zero, "UTC", "UTC");
	Check("clock 1.8.6: UTC by its name only - Iceland (UTC+0, no summer time) is a real place, never warned",
		GamerFarm.Modules.HumanMode.IsUtc(TimeZoneInfo.Utc) && GamerFarm.Modules.HumanMode.IsUtc(etcUtc) && !GamerFarm.Modules.HumanMode.IsUtc(reykjavik)
		&& (GamerFarm.Modules.HumanMode.ClockWarning(reykjavik, ["new"]) == null));

	DateTime rf0 = new(2026, 10, 26, 12, 0, 0, DateTimeKind.Utc);
	var on = GamerFarm.Core.BotState.Online;
	var re = GamerFarm.Core.BotState.Reconnecting;
	var failed = GamerFarm.Core.BotState.Failed;
	var w = new GamerFarm.Core.OutageWatch.Watch(null, false);
	(w, _) = GamerFarm.Core.OutageWatch.Step(w, [on, on, failed], rf0);
	bool startsWithFailed = w.Up;
	(w, _) = GamerFarm.Core.OutageWatch.Step(w, [re, re, failed], rf0.AddMinutes(1));
	(w, _) = GamerFarm.Core.OutageWatch.Step(w, [re, re, failed], rf0.AddMinutes(8));
	(w, var back) = GamerFarm.Core.OutageWatch.Step(w, [on, on, failed], rf0.AddMinutes(10));
	Check("outage 1.8.6: an account that can't sign in is left out - the watch starts, and the outage ends when the others are back",
		startsWithFailed && (back?.ToEnglish() == "back online after 9m offline · all 2 account(s) signed back in"), back?.ToEnglish() ?? "nothing said");

	var hw = new GamerFarm.Core.BoxHealth.Watch(null, new HashSet<string>());
	(hw, var m1) = GamerFarm.Core.BoxHealth.Step(hw, new(190, 5000, null), rf0);
	(hw, var m2) = GamerFarm.Core.BoxHealth.Step(hw, new(210, 5000, null), rf0.AddMinutes(1));
	(hw, var m3) = GamerFarm.Core.BoxHealth.Step(hw, new(195, 5000, null), rf0.AddMinutes(2));
	(hw, var m4) = GamerFarm.Core.BoxHealth.Step(hw, new(400, 5000, null), rf0.AddMinutes(3));
	(hw, var m5) = GamerFarm.Core.BoxHealth.Step(hw, new(150, 5000, null), rf0.AddMinutes(4));
	Check("health 1.8.6: memory hovering at 190, 210, 195 MB is one warning; it clears only well past the line (300 MB), then warns again",
		(m1.Count == 1) && (m2.Count == 0) && (m3.Count == 0) && (m4.Count == 0) && (m5.Count == 1));

	string src = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string all = string.Join("\n", Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories).Where(static f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)).Select(File.ReadAllText));
	string program = File.ReadAllText(Path.Combine(src, "Program.cs"));
	string trading = File.ReadAllText(Path.Combine(src, "Modules", "Trading.cs"));
	string window = File.ReadAllText(Path.Combine(src, "Windows", "MainWindow.cs"));
	Check("uptime 1.8.6: from the app's own start, never Process.StartTime (made up under proot on a TV box)",
		!all.Contains("Process.GetCurrentProcess().StartTime", StringComparison.Ordinal) && program.Contains("Build.MarkStarted();", StringComparison.Ordinal)
		&& (DateTime.UtcNow - GamerFarm.Build.StartedUtc < TimeSpan.FromHours(6)));
	Check("trades 1.8.6: sent offers on their own clock - the received-offers loop waits its own gap again",
		trading.Contains("_ = Task.Run(() => SentLoopAsync(ct), CancellationToken.None);", StringComparison.Ordinal)
		&& trading.Contains("await Bot.WaitForTradeOfferAsync(NextGap(), ct).ConfigureAwait(false);", StringComparison.Ordinal));
	Check("run state 1.8.6: Windows shutting down is the system's stop, written at once - never a crash at the next start",
		window.Contains("Core.RunState.Why = \"system\";", StringComparison.Ordinal) && window.Contains("Core.RunState.End();", StringComparison.Ordinal));
}

// ── 1.8.6 money review: a listing the owner made by hand is never taken for ours (paired once by Steam's listing id, never
// guessed when two look alike); cards made from gems never go under the minimum; a sale under the minimum that beats the
// gems goes through as the preview says ──
internal static void Block283() {
	DateTime ln = new(2026, 10, 26, 10, 0, 0, DateTimeKind.Utc);
	var pair = typeof(GamerFarm.Core.OurListings).GetMethod("Pair", BindingFlags.NonPublic | BindingFlags.Static)!;
	Dictionary<int, GamerFarm.Core.Seller.Listing> Paired(List<GamerFarm.Core.Seller.Listing> on, List<GamerFarm.Core.OurListings.Entry> recs) =>
		(Dictionary<int, GamerFarm.Core.Seller.Listing>) pair.Invoke(null, [on, recs])!;
	var ours = new GamerFarm.Core.OurListings.Entry(5, "440-Sans", 13, ln, Tracked: true);

	// Linked once by its listing id: after it sold, the owner's own Sans at the same price 20 minutes later isn't it.
	var linked = ours with { ListingId = 700, Active = true };
	var ownersOwn = Paired([new(701, 0, "440-Sans", 13, ln.AddMinutes(20), false)], [linked]);
	var stillOurs = Paired([new(700, 0, "440-Sans", 13, ln.AddMinutes(1), false)], [linked]);
	// Never linked yet, and two look alike (ours and the owner's): neither is taken.
	var twoAlike = Paired([new(710, 0, "440-Sans", 13, ln.AddMinutes(1), true), new(711, 0, "440-Sans", 13, ln.AddMinutes(2), false)], [ours]);
	var oneAlike = Paired([new(710, 0, "440-Sans", 13, ln.AddMinutes(1), true)], [ours]);
	var (judged, _) = GamerFarm.Core.OurListings.Judge([ours], [new(712, 0, "440-Sans", 13, ln.AddMinutes(1), false)], true, new GamerFarm.Core.OurListings.History([], DateTime.MinValue), ln.AddHours(1));
	Check("listings 1.8.6: linked once, ours is followed by Steam's listing id - the owner's own same card at the same price is never taken for it, nor a guess between two",
		(ownersOwn.Count == 0) && (stillOurs.Count == 1) && (twoAlike.Count == 0) && (oneAlike.Count == 1) && (judged.Single().ListingId == 712),
		$"{ownersOwn.Count} {stillOurs.Count} {twoAlike.Count} {oneAlike.Count} {judged.Single().ListingId}");

	string src = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string gemsSrc = File.ReadAllText(Path.Combine(src, "Modules", "Boosters.Gems.cs"));
	string runSrc = File.ReadAllText(Path.Combine(src, "Core", "SpareRun.cs"));
	Check("gems 1.8.6: packs and cards made from gems are never listed under \"Only sell if you get at least\" (nor under their gems' worth)",
		gemsSrc.Contains("minReceive: Math.Max(minReceive, minSale)", StringComparison.Ordinal) && gemsSrc.Contains("int minSale = SpareRules.From(Bot.Cfg).MinSaleCents;", StringComparison.Ordinal));
	Check("spare 1.8.6: under the minimum but over its gems' worth it's sold, as the preview says - the real run no longer takes the preview's Sell back",
		runSrc.Contains("int minSale = gemsWorth is decimal ? 0 : rules.MinSaleCents;", StringComparison.Ordinal));
}

// ── 1.8.6 HTTPS for "Open from anywhere": the dashboard's own certificates, made once and kept; HTTPS and plain HTTP on the
// one port; plain HTTP refused from the internet; the certificate to the phone through Telegram ──
internal static async Task Block284Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-https-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	var forget = typeof(GamerFarm.Web.DashboardCert).GetMethod("Forget", BindingFlags.NonPublic | BindingFlags.Static)!;
	Microsoft.AspNetCore.Builder.WebApplication? web = null;

	try {
		forget.Invoke(null, null);
		var ca = GamerFarm.Web.DashboardCert.Authority();
		bool madeNow = GamerFarm.Web.DashboardCert.MadeNow;
		var leaf = GamerFarm.Web.DashboardCert.Current();
		string caPrint = ca.Thumbprint, leafPrint = leaf.Thumbprint, caSubject = ca.Subject, leafIssuer = leaf.Issuer;
		bool leafKey = leaf.HasPrivateKey;
		forget.Invoke(null, null);   // lets both go, as a restart would
		var caAgain = GamerFarm.Web.DashboardCert.Authority();
		var leafAgain = GamerFarm.Web.DashboardCert.Current();
		string pfx = Path.Combine(tmpRoot, "config", "state", "dashboard-ca.pfx");
		Check("https: the authority is made once and read back the same after a restart; the certificate it signs too, covering localhost and gamer.farm",
			madeNow && !GamerFarm.Web.DashboardCert.MadeNow && (caPrint == caAgain.Thumbprint) && (leafPrint == leafAgain.Thumbprint)
			&& (leafIssuer == caSubject) && leafKey && File.Exists(GamerFarm.Web.DashboardCert.CrtPath)
			&& File.ReadAllText(GamerFarm.Web.DashboardCert.CrtPath).StartsWith("-----BEGIN CERTIFICATE-----", StringComparison.Ordinal)
			&& !File.ReadAllText(GamerFarm.Web.DashboardCert.CrtPath).Contains("PRIVATE", StringComparison.Ordinal)
			&& (OperatingSystem.IsWindows() || (File.GetUnixFileMode(pfx) == (UnixFileMode.UserRead | UnixFileMode.UserWrite)))
			&& (GamerFarm.Web.DashboardCert.Fingerprint(caAgain).Split(':').Length == 32));
		Check("https: the certificate's file never goes in a backup (only its public part, nowhere)",
			((System.Text.RegularExpressions.Regex) typeof(GamerFarm.Core.Backup).GetMethod("Pattern", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!) is var bp
			&& !bp.IsMatch("state/dashboard-ca.pfx") && !bp.IsMatch("state/dashboard-cert.pfx") && !bp.IsMatch("state/dashboard-ca.crt"));

		// A real server with the dashboard's connection step: HTTPS answered with the certificate, plain HTTP beside it.
		var sniff = (Func<Microsoft.AspNetCore.Connections.ConnectionDelegate, Microsoft.AspNetCore.Connections.ConnectionDelegate>) typeof(GamerFarm.Web.DashboardCert).Assembly
			.GetType("GamerFarm.Web.TlsSniff")!.GetMethod("Middleware")!.Invoke(null, [(Func<System.Security.Cryptography.X509Certificates.X509Certificate2>) GamerFarm.Web.DashboardCert.Current])!;
		var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder();
		builder.Logging.ClearProviders();
		builder.WebHost.ConfigureKestrel(o => o.Listen(System.Net.IPAddress.Loopback, 0, l => l.Use(sniff)));
		web = builder.Build();
		Microsoft.AspNetCore.Builder.EndpointRouteBuilderExtensions.MapGet(web, "/", (Microsoft.AspNetCore.Http.HttpContext c) => c.Request.IsHttps ? "https" : "http");
		await web.StartAsync();
		string url = web.Urls.First().Replace("[::1]", "127.0.0.1", StringComparison.Ordinal);
		int port = new Uri(url).Port;
		using var trusted = new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, cert, _, _) => {
			using var chain = new System.Security.Cryptography.X509Certificates.X509Chain();
			chain.ChainPolicy.TrustMode = System.Security.Cryptography.X509Certificates.X509ChainTrustMode.CustomRootTrust;
			chain.ChainPolicy.CustomTrustStore.Add(caAgain);
			chain.ChainPolicy.RevocationMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck;
			return (cert != null) && chain.Build(cert);
		} };
		using var https = new HttpClient(trusted) { Timeout = TimeSpan.FromSeconds(20) };
		using var plain = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
		string overTls = await https.GetStringAsync($"https://127.0.0.1:{port}/");
		string overHttp = await plain.GetStringAsync($"http://127.0.0.1:{port}/");
		string overTlsAgain = await https.GetStringAsync($"https://localhost:{port}/");
		Check("https: one port answers both - HTTPS with the dashboard's certificate (trusted through its own authority only), plain HTTP beside it",
			(overTls == "https") && (overHttp == "http") && (overTlsAgain == "https"), $"{overTls} / {overHttp} / {overTlsAgain}");

		string src = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
		string host = File.ReadAllText(Path.Combine(src, "Web", "WebHost.cs"));
		string remote = File.ReadAllText(Path.Combine(src, "Core", "RemoteAccess.cs"));
		Check("https: from the internet only over HTTPS (at home and on this PC plain HTTP still opens); the link it hands out is https",
			host.Contains("if (direct && !request.IsHttps) {", StringComparison.Ordinal) && host.Contains("Secure = ctx.Request.IsHttps,", StringComparison.Ordinal)
			&& host.Contains("o.ConfigureEndpointDefaults(static l => l.Use(TlsSniff.Middleware(DashboardCert.Current)));", StringComparison.Ordinal)
			&& remote.Contains("$" + "\"https://{ExternalIp}:{m.Port}/\"", StringComparison.Ordinal)
			&& remote.Contains("await Web.DashboardCert.EnsureSentAsync(CancellationToken.None).ConfigureAwait(false);", StringComparison.Ordinal));
		var constraints = caAgain.Extensions["2.5.29.30"];
		string pfxText = File.ReadAllText(pfx);
		Check("https 1.8.6: the authority can only vouch for the dashboard's own names (Name Constraints, critical), and its key is sealed on disk",
			(constraints != null) && constraints.Critical && !pfxText.StartsWith("MII", StringComparison.Ordinal)
			&& ((string?) typeof(GamerFarm.Core.DashboardLinks).GetMethod("Outside", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, ["myhome.duckdns.org", 7242, "https"]) == "https://myhome.duckdns.org:7242/")
			&& ((string?) typeof(GamerFarm.Core.DashboardLinks).GetMethod("Outside", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, ["https://farm.example.com", 7242, "https"]) == "https://farm.example.com/"),
			pfxText[..Math.Min(12, pfxText.Length)]);
		string install = GamerFarm.Web.DashboardCert.InstallSaid("AB:CD").ToEnglish();
		Check("https: the phone gets the certificate with how to install it (Android and iPhone) and its fingerprint",
			install.Contains("Android:", StringComparison.Ordinal) && install.Contains("iPhone:", StringComparison.Ordinal) && install.EndsWith("AB:CD", StringComparison.Ordinal));
	} finally {
		if (web != null) {
			await web.StopAsync();
			await web.DisposeAsync();
		}

		forget.Invoke(null, null);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		try {
			Directory.Delete(tmpRoot, true);
		} catch {
			// the temp folder empties itself eventually
		}
	}
}

// ── 1.8.6 last bug check: a rest keeps the day's comment record (rest then clear can't post a second full day); a restore that
// fails part way reads the key and the settings from disk again ──
internal static void Block285() {
	string src = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string r4r = File.ReadAllText(Path.Combine(src, "..", "..", "addons", "rep4rep", "Commenter.cs"));
	string backup = File.ReadAllText(Path.Combine(src, "Core", "Backup.cs"));
	Check("rep4rep 1.8.6: 'rep4rep rest' keeps the last 24h of comments counted - 'rep4rep clear' early can't post a second full day",
		!r4r.Contains("ClearWindow()", StringComparison.Ordinal) && !File.ReadAllText(Path.Combine(src, "..", "..", "addons", "rep4rep", "State.cs")).Contains("void ClearWindow", StringComparison.Ordinal));
	int fin = backup.IndexOf("if (wrote && !replaced) {", StringComparison.Ordinal);
	Check("restore 1.8.6: stopped part way, the key and the settings are read from disk again before the accounts start",
		(fin > 0) && backup.IndexOf("Secrets.ForgetKey();", fin, StringComparison.Ordinal) is > 0 and var k && (k - fin < 600)
		&& backup.IndexOf("mgr.ApplyGlobal(onDisk);", fin, StringComparison.Ordinal) > 0);
	Check("backups 1.8.6: any failure making one is a failed backup, said and counted - not a silent retry every minute",
		File.ReadAllText(Path.Combine(src, "Core", "BackupSchedule.cs")).Contains("// 1.8.6: any failure is a failed backup", StringComparison.Ordinal));
}

// ── 1.8.7: 'addmoney' says what an amount buys before it's added; listings waiting on the phone are said once; the weekly
// report's levelling line ──
internal static void Block286() {
	const int Cad = 20;
	// 'addmoney': 3.00 in the wallet, 1.00 always kept, 10.00 added - 12.00 to spend on levels at 0.30, 0.40, 0.50, then 0.60 usual
	var gp = new GamerFarm.Modules.CardBuyer.GoalPreview("", 10, (int) GamerFarm.Modules.BuyPlan.XpFor(10), 5000, 4990, 0, [40, 30, 50], 3, Cad, 1, 0, 60, 300, 100);
	var robotCfg = new GamerFarm.Config.BotConfig { LegitMode = false };
	string money = GamerFarm.Commands.AddMoneySaid("new", gp, 1000, 150, 800, robotCfg);
	string zero = GamerFarm.Commands.AddMoneySaid("new", gp, 1000, 150, 0, robotCfg);
	string noLevel = GamerFarm.Commands.AddMoneySaid("new", gp with { Costs = [5000], Usual = 5000, Wallet = 0, Keep = 0 }, 100, 150, 800, robotCfg);
	Check("addmoney: wallet plus the amount less what's kept, the cheapest levels first, then at the usual price - the level it reaches and the days its limits take",
		money.Contains("12.00 CAD to spend", StringComparison.Ordinal) && money.Contains("about 21 badge level(s) - 2,100 XP - for about 12.00 CAD: level 10 -> about 20", StringComparison.Ordinal)
		&& money.Contains("18 of them at today's usual 0.60 CAD a level", StringComparison.Ordinal) && money.Contains("about 11 day(s) to buy - the week's 8.00 CAD sets the pace", StringComparison.Ordinal)
		&& zero.Contains("spends nothing now", StringComparison.Ordinal) && noLevel.Contains("buys no badge level", StringComparison.Ordinal), money + " | " + zero + " | " + noLevel);
	// Live on old (1.8.9): nothing priced yet said "that buys no badge level" - it can't tell yet.
	string unpriced = GamerFarm.Commands.AddMoneySaid("old", gp with { Costs = [], Usual = 0, Wallet = 0, Keep = 0 }, 1000, 150, 800, robotCfg);
	Check("addmoney: with no badge level priced yet it says it can't tell, not that the money buys nothing",
		unpriced.Contains("can't tell yet what that buys", StringComparison.Ordinal) && !unpriced.Contains("buys no badge level", StringComparison.Ordinal), unpriced);

	// Listings waiting on the phone: once when one has waited 3 hours, not again while the same ones wait, again for a new one.
	DateTime pn = new(2026, 10, 27, 12, 0, 0, DateTimeKind.Utc);
	var remind = typeof(GamerFarm.Core.OurListings).GetMethod("PhoneReminder", BindingFlags.NonPublic | BindingFlags.Static)!;
	GamerFarm.Core.Said? Nudge(List<GamerFarm.Core.OurListings.Entry> e, DateTime at) => (GamerFarm.Core.Said?) remind.Invoke(null, ["harness-phone", e, at]);
	var w1 = new GamerFarm.Core.OurListings.Entry(1, "440-A", 10, pn.AddHours(-4), Tracked: true);
	var w2 = new GamerFarm.Core.OurListings.Entry(2, "440-B", 10, pn.AddHours(-1), Tracked: true);
	var live = new GamerFarm.Core.OurListings.Entry(3, "440-C", 10, pn.AddHours(-5), Tracked: true, Active: true);
	string first = Nudge([w1, w2, live], pn)?.ToEnglish() ?? "";
	bool quietAgain = Nudge([w1, w2, live], pn.AddMinutes(30)) == null;
	string second = Nudge([w1, w2, live], pn.AddHours(3))?.ToEnglish() ?? "";
	bool quietThen = Nudge([w1, w2], pn.AddHours(4)) == null;
	Check("phone: listings waiting 3h+ for the phone are said once (how many, since when); the same ones not again; a new one that starts waiting is",
		first.StartsWith("1 market listing(s) on harness-phone waiting for your phone since", StringComparison.Ordinal) && quietAgain
		&& second.StartsWith("2 market listing(s) on harness-phone", StringComparison.Ordinal) && quietThen, first + " | " + second);

	// The weekly levelling line.
	DateTime from = new(2026, 10, 19, 3, 0, 0, DateTimeKind.Utc), to = from.AddDays(7);
	var book = new GamerFarm.Core.LevelReport.Book([new(from.AddHours(-2), 52, GamerFarm.Modules.BuyPlan.XpFor(52) + 100), new(to.AddHours(-1), 54, GamerFarm.Modules.BuyPlan.XpFor(52) + 1300)],
		[new(from.AddDays(2), 60, Cad), new(from.AddDays(3), 32, Cad), new(from.AddDays(-3), 999, Cad)]);
	string lvl = GamerFarm.Core.LevelReport.Line(book, from, to, 640, Cad, 0)?.ToEnglish() ?? "";
	Check("weekly: XP gained and the level it went to, what sold and what buying spent in the week, and the time to level 100 at this pace",
		lvl.StartsWith("+1,200 XP (level 52 -> 54) · sold 0.92 CAD · spent 6.40 CAD · level 100 in about", StringComparison.Ordinal) && lvl.EndsWith("weeks at this pace", StringComparison.Ordinal)
		&& (GamerFarm.Core.LevelReport.Line(new([], []), from, to, 0, Cad, 0) == null)
		&& (GamerFarm.Core.LevelReport.Goal(54, 0) == 100) && (GamerFarm.Core.LevelReport.Goal(54, 60) == 60) && (GamerFarm.Core.LevelReport.Goal(120, 0) == 200), lvl);
	var card = GamerFarm.Core.WeeklyReport.Card([new("new", 600, 500, 1, 0, 3, null)], true, from, to, [], DateTime.Now,
		[new GamerFarm.Core.ReportCard.Row(new GamerFarm.Core.Said("{0}", "new"), new GamerFarm.Core.Said("{0}", lvl))]);
	var bp = (System.Text.RegularExpressions.Regex) typeof(GamerFarm.Core.Backup).GetMethod("Pattern", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!;
	Check("weekly: the levelling lines are their own section of the report; the figures go in a backup and with the account",
		card.Text().Contains("Levelling", StringComparison.OrdinalIgnoreCase) && card.Text().Contains("+1,200 XP", StringComparison.Ordinal)
		&& bp.IsMatch("state/levels-new.json") && GamerFarm.Config.ConfigStore.AccountFiles.Contains(("state", "levels-", ".json")));
}

// ── 1.8.8: the maths check - the weekly pace over the days its readings cover; a level goal's progress leaves out the sets
// it held; the tax on the market fee splits a price the way Steam does ──
internal static void Block287() {
	DateTime wf = new(2026, 10, 19, 3, 0, 0, DateTimeKind.Utc), wt = wf.AddDays(7);
	long x52 = GamerFarm.Modules.BuyPlan.XpFor(52);
	// First week: readings only from day 5 - +1,000 XP in 2 days is 3,500 a week, not 1,000.
	var firstWeek = new GamerFarm.Core.LevelReport.Book([new(wf.AddDays(5), 52, x52), new(wt.AddHours(-1), 52, x52 + 1000)], []);
	string fw = GamerFarm.Core.LevelReport.Line(firstWeek, wf, wt, 0, 20, 60)?.ToEnglish() ?? "";
	long left = GamerFarm.Modules.BuyPlan.XpFor(60) - (x52 + 1000);
	// 3,800 XP left at about 3,575 a week: 8 days (it was "4 weeks" with the 2 days taken for a week).
	int expectDays = (int) Math.Ceiling(left / (1000 / Math.Max(1, (wt.AddHours(-1) - wf.AddDays(5)).TotalDays) * 7) * 7);
	// After a gap: the last reading 3 weeks old doesn't start the week - the week's own first reading does.
	var gapBook = new GamerFarm.Core.LevelReport.Book([new(wf.AddDays(-21), 50, GamerFarm.Modules.BuyPlan.XpFor(50)), new(wf.AddDays(1), 52, x52), new(wt.AddHours(-1), 52, x52 + 400)], []);
	string gp2 = GamerFarm.Core.LevelReport.Line(gapBook, wf, wt, 0, 20, 0)?.ToEnglish() ?? "";
	Check("weekly pace: a first week's 2 days aren't taken for a whole week; a reading from before a gap doesn't start the week",
		(left == 3800) && (expectDays == 8) && fw.Contains("level 60 in about 8 day(s)", StringComparison.Ordinal) && gp2.StartsWith("+400 XP (level 52)", StringComparison.Ordinal), fw + " | " + gp2);

	var goal = new GamerFarm.Modules.BuyLedger.LevelGoal(60, 6, 300, 20, wf, 10000, 10400, Held: 4);
	var goal2 = goal with { LastXp = 10700 };
	Check("level goal: crafting the 4 sets it held isn't 4 of the 6 levels bought; 3 more are",
		goal.Done == 0 && goal2.Done == 3, $"{goal.Done} {goal2.Done}");

	var w = new GamerFarm.Modules.CardMarket.Wallet(0, 20, false, 0, null, 100);
	Check("fee tax: at 21 the fees are 2, at 22 (no 'receive' lands on it) 3, at 23 3, at 44 5 - as Steam splits them",
		w.FeeTax(21) == 2 && w.FeeTax(22) == 3 && w.FeeTax(23) == 3 && w.FeeTax(44) == 5 && w.FeeTax(46) == 6, $"{w.FeeTax(21)} {w.FeeTax(22)} {w.FeeTax(23)} {w.FeeTax(44)} {w.FeeTax(46)}");
}

// ── 1.8.8 pacer: play needed varies per unlock, milestones follow their group, counts wait for real play, a wait across the account, per-game ceilings, clusters end with the sitting ──
internal static async Task Block288Async() {
	const BindingFlags SP = BindingFlags.Static | BindingFlags.NonPublic;
	const BindingFlags IP = BindingFlags.Instance | BindingFlags.NonPublic;
	Type pacerType = typeof(GamerFarm.Modules.AchievementPacer);
	Type gs = pacerType.GetNestedType("GameState", BindingFlags.NonPublic)!;
	string src = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "AchievementPacer.cs")).Replace("\r\n", "\n");
	object NewState() => Activator.CreateInstance(gs, nonPublic: true)!;
	void Set(object g, string field, object? value) => gs.GetField(field)!.SetValue(g, value);
	T StateOf<T>(object g, string field) => (T) gs.GetField(field)!.GetValue(g)!;
	GamerFarm.Core.Achievement A(string name, string desc, double pct, bool unlocked = false) =>
		new() { Name = name, Display = name, Description = desc, StatId = 1, Bit = 0, Unlocked = unlocked, Protected = false, GlobalPercent = pct };

	// A1: the play needed between two unlocks is 1-1.6 of the game's figure, drawn per unlock - not 25 minutes every time.
	MethodInfo drawFactor = pacerType.GetMethod("DrawPlayedFactor", SP)!;
	MethodInfo playedWait = pacerType.GetMethod("PlayedWait", SP)!;
	Random seeded = new(1808);
	List<double> factors = [.. Enumerable.Range(0, 2000).Select(_ => (double) drawFactor.Invoke(null, [seeded])!)];
	List<int> waits25 = [.. factors.Select(f => (int) playedWait.Invoke(null, [25, f])!)];
	Check("pacer 1.8.8 play needed: each unlock draws 1-1.6 of the figure - 25 min normal is 25-40 (never under the old 25), and it varies (no fixed rhythm)",
		factors.All(static f => f is >= 1.0 and <= 1.6) && (factors.Min() < 1.05) && (factors.Max() > 1.55)
		&& waits25.All(static w => w is >= 25 and <= 40) && (waits25.Distinct().Count() >= 12)
		&& ((int) playedWait.Invoke(null, [25, 0.0])! == 25) && ((int) playedWait.Invoke(null, [25, 9.0])! == 40) && ((int) playedWait.Invoke(null, [12, 1.6])! == 19) && ((int) playedWait.Invoke(null, [1, 1.0])! == 1),
		$"{factors.Min():0.00}-{factors.Max():0.00}, {waits25.Min()}-{waits25.Max()} min, {waits25.Distinct().Count()} values");
	Check("pacer 1.8.8 play needed: drawn after every unlock, for a new game, and used by Due and the status line alike",
		src.Contains("g.PlayedFactor = DrawPlayedFactor(_rng);", StringComparison.Ordinal)
		&& src.Contains("g = new GameState { App = app, PlayedFactor = DrawPlayedFactor(_rng) };", StringComparison.Ordinal)
		&& src.Contains("playedGate = PlayedWait(playedGate, g.PlayedFactor);", StringComparison.Ordinal)
		&& src.Contains("long shortBy = PlayedWait(playedGate, g.PlayedFactor) - (g.PlayedMins - g.MinsAtLastUnlock);", StringComparison.Ordinal));

	// A2: a milestone of a group goes seconds after the unlock that completes the group - never as a pick of its own.
	MethodInfo readyMetas = pacerType.GetMethod("ReadyMetas", SP)!;
	MethodInfo isMilestone = pacerType.GetMethod("IsMilestone", SP)!;
	string Ready(List<GamerFarm.Core.Achievement> candidates, List<GamerFarm.Core.Achievement> all, params string[] just) =>
		string.Join(",", ((List<GamerFarm.Core.Achievement>) readyMetas.Invoke(null, [candidates, all, new HashSet<string>(just, StringComparer.Ordinal)])!).Select(static a => a.Name));
	bool Milestone(GamerFarm.Core.Achievement a, List<GamerFarm.Core.Achievement> all) => (bool) isMilestone.Invoke(null, [a, all])!;
	GamerFarm.Core.Achievement sniperMile = A("TF_SNIPER_ACHIEVE_PROGRESS1", "Achieve 5 of the Sniper achievements", 30);
	GamerFarm.Core.Achievement sniperLast = A("TF_SNIPER_HEADSHOT_5", "Get a headshot", 40);
	List<GamerFarm.Core.Achievement> sniper = [sniperMile, sniperLast, .. Enumerable.Range(1, 4).Select(i => A($"TF_SNIPER_KILL_{i}", "Kill a spy", 60, unlocked: true))];
	GamerFarm.Core.Achievement tenAny = A("ACH_TEN", "Unlock 10 achievements", 20);
	List<GamerFarm.Core.Achievement> tenGame = [tenAny, A("LAST", "Find the key", 50), .. Enumerable.Range(1, 9).Select(i => A($"A{i}", "Open a door", 70, unlocked: true))];
	Check("pacer 1.8.8 milestones: 'Achieve 5 of the Sniper achievements' is ready with the unlock of the 5th Sniper one, not before; 'Unlock 10 achievements' with the 10th",
		(Ready([sniperMile, sniperLast], sniper, "TF_SNIPER_HEADSHOT_5") == "TF_SNIPER_ACHIEVE_PROGRESS1") && (Ready([sniperMile, sniperLast], sniper) == "")
		&& (Ready([tenAny, tenGame[1]], tenGame, "LAST") == "ACH_TEN") && (Ready([tenAny, tenGame[1]], tenGame) == ""),
		Ready([sniperMile, sniperLast], sniper, "TF_SNIPER_HEADSHOT_5"));
	Check("pacer 1.8.8 milestones: a group milestone or an 'N achievements' one is a milestone; one naming a group it can't find, a plain count or 'all achievements' isn't",
		Milestone(sniperMile, sniper) && Milestone(tenAny, tenGame) && !Milestone(sniperLast, sniper)
		&& !Milestone(A("X", "Achieve 5 of the achievements in the Sniper pack", 10), [A("X", "", 10), A("Y", "", 10)])
		&& !Milestone(A("M", "Complete 5 missions to unlock this achievement", 10), [A("Y", "", 10)])
		&& !Milestone(A("ALL", "Obtain all other achievements", 2), [A("Y", "", 10)])
		&& !Milestone(A("LONE_PROGRESS2", "Milestone 2", 10), [A("Y", "", 10)]));
	Check("pacer 1.8.8 milestones: taken out of the ordinary picks, and the follow-up 1-5 seconds after the unlock (within the ceiling, awake only) stands",
		src.Contains("eligible.RemoveAll(a => IsMilestone(a, set.All));", StringComparison.Ordinal)
		&& src.Contains("await Task.Delay(TimeSpan.FromSeconds(_rng.Next(1, 6)), ct).ConfigureAwait(false);", StringComparison.Ordinal)
		&& src.Contains("if ((follow.Count > 0) && (nowUnlocked + follow.Count <= ceilingCount)) {", StringComparison.Ordinal));

	// A3: a count with no counter linked waits while the account's stats in the game were never set; with real play it goes.
	MethodInfo sortGame = pacerType.GetMethod("Sort", SP)!;
	MethodInfo statedCount = pacerType.GetMethod("StatedCount", SP)!;
	int Stated(string desc) => (int) statedCount.Invoke(null, [A("S", desc, 10)])!;
	List<GamerFarm.Core.Achievement> killGame = [A("KILL1000", "Kill 1,000 enemies", 30), A("WIN50", "Win 50 matches", 20), A("WIN5", "Win 5 matches", 60), A("HAT", "Find a hat", 80)];
	GamerFarm.Core.DlcAchievements.View killView = new() {
		Map = new GamerFarm.Core.DlcAchievements.Map { App = 77001, Rule = GamerFarm.Core.DlcAchievements.RuleNow, BuiltAt = DateTime.UtcNow, Names = [.. killGame.Select(static a => a.Name.ToLowerInvariant())] },
		Trusted = true
	};
	(string Candidates, int Counters) SortOf(int stats, int set) {
		object sorted = sortGame.Invoke(null, [new GamerFarm.Core.AchievementSet { AppId = 77001, All = killGame, CrcStats = 0, PlayStats = stats, PlayStatsSet = set }, killView, false, new HashSet<string>(StringComparer.Ordinal)])!;
		return (string.Join(",", ((List<GamerFarm.Core.Achievement>) sorted.GetType().GetProperty("Candidates")!.GetValue(sorted)!).Select(static a => a.Name)),
			(int) sorted.GetType().GetProperty("Counters")!.GetValue(sorted)!);
	}
	Check("pacer 1.8.8 counts: 'Kill 1,000 enemies' 1000, 'Win 50 matches' 50; under 10, a time, a level or a count of achievements isn't one",
		(Stated("Kill 1,000 enemies") == 1000) && (Stated("Win 50 matches") == 50) && (Stated("Win 5 matches") == 0) && (Stated("Finish in under 10 minutes") == 0)
		&& (Stated("Reach level 10") == 0) && (Stated("Unlock 10 achievements") == 0) && (Stated("Score 2500 points in one round") == 2500),
		$"{Stated("Kill 1,000 enemies")} {Stated("Win 50 matches")} {Stated("Finish in under 10 minutes")}");
	Check("pacer 1.8.8 counts: never-set stats hold 'Kill 1,000 enemies' and 'Win 50 matches' like a counter short; real play (or a game without stats) lets them go",
		(SortOf(5, 0) == ("WIN5,HAT", 2)) && (SortOf(5, 2) == ("KILL1000,WIN50,WIN5,HAT", 0)) && (SortOf(0, 0) == ("KILL1000,WIN50,WIN5,HAT", 0))
		&& File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "Achievements.cs")).Replace("\r\n", "\n")
			.Contains("PlayStats = playStats.Count, PlayStatsSet = playStats.Count(id => statValues.GetValueOrDefault(id) != 0)", StringComparison.Ordinal),
		$"{SortOf(5, 0)} | {SortOf(5, 2)}");

	// B2: each game's own ceiling, 60-95, the same every time; never above the setting; a typed grind still 100.
	MethodInfo gameCeiling = pacerType.GetMethod("GameCeiling", SP)!;
	int Ceil(string account, uint app) => (int) gameCeiling.Invoke(null, [account, app])!;
	List<int> ceilings = [.. Enumerable.Range(0, 400).Select(i => Ceil(i % 2 == 0 ? "kylro" : "old", (uint) (10 + (i * 37))))];
	Check("pacer 1.8.8 ceilings: one per account and game, 60-95, the same on every call (a restart), spread over the range, different across accounts",
		ceilings.All(static c => c is >= 60 and <= 95) && (ceilings.Distinct().Count() >= 25) && (Ceil("kylro", 440) == Ceil("kylro", 440)) && (Ceil("KYLRO", 440) == Ceil("kylro", 440))
		&& Enumerable.Range(0, 50).Any(i => Ceil("kylro", (uint) (500 + i)) != Ceil("old", (uint) (500 + i))),
		$"{ceilings.Min()}-{ceilings.Max()}, {ceilings.Distinct().Count()} values");

	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-pacer188-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		// A1: kept over a restart; an older state file without it gets one drawn.
		File.WriteAllText(Path.Combine(tmpRoot, "config", "state", "cheevo-h188.json"), """
			[ { "App": 970, "Last": 1, "Total": 10, "Unlocked": 3 },
			  { "App": 980, "Last": 1, "Total": 10, "Unlocked": 3, "PlayedFactor": 1.3, "AccountGap": 33 } ]
			""");
		var bot = new GamerFarm.Core.Bot("h188", new GamerFarm.Config.BotConfig { UnlockAchievements = true, AchievementMaxCompletionPct = 80 });
		var pacer = new GamerFarm.Modules.AchievementPacer(bot);
		pacerType.GetMethod("EnsureLoaded", IP)!.Invoke(pacer, []);
		var pacerGames = (System.Collections.IDictionary) pacerType.GetField("_games", IP)!.GetValue(pacer)!;
		double oldFactor = StateOf<double>(pacerGames[970u]!, "PlayedFactor");
		Check("pacer 1.8.8 play needed: an older state file gets a share drawn (1-1.6); a saved one is kept over the restart, not drawn again",
			(oldFactor is >= 1.0 and <= 1.6) && (StateOf<double>(pacerGames[980u]!, "PlayedFactor") == 1.3) && (StateOf<int>(pacerGames[980u]!, "AccountGap") == 33),
			$"{oldFactor:0.00}");

		// B2 through the account: never above its 80%, a typed grind 100.
		MethodInfo ceilingFor = pacerType.GetMethod("CeilingFor", IP)!;
		List<int> mine = [.. Enumerable.Range(0, 200).Select(i => (int) ceilingFor.Invoke(pacer, [(uint) (20 + i), false])!)];
		Check("pacer 1.8.8 ceilings: never above 'Never complete more of a game than' (80 here) - some games below it; a typed grind goes to 100",
			mine.All(static c => c is >= 60 and <= 80) && mine.Any(static c => c < 80) && ((int) ceilingFor.Invoke(pacer, [440u, true])! == 100)
			&& src.Contains("int ceiling = CeilingFor(app, grind && !Bot.GrindIsBoost);", StringComparison.Ordinal),
			$"{mine.Min()}-{mine.Max()}");

		// B1: a second game waits 15-40 minutes after another game's unlock; a quick follow-up in the same game doesn't.
		pacerGames.Clear();
		MethodInfo due = pacerType.GetMethod("Due", IP)!;
		object fallback = pacerType.GetMethod("ProfileFor", SP)!.Invoke(null, [12345u])!;
		DateTime now = DateTime.UtcNow;
		object first = NewState(), second = NewState();
		Set(first, "App", 101u);
		Set(first, "WroteOkAt", now.AddMinutes(-14));
		Set(first, "AccountGap", 15);
		Set(second, "App", 102u);
		Set(second, "PlayedMins", 500L);
		Set(second, "NextAllow", now.AddHours(-1));
		pacerGames[101u] = first;
		pacerGames[102u] = second;
		bool heldAt14 = !(bool) due.Invoke(pacer, [second, fallback])!;
		Set(first, "WroteOkAt", now.AddMinutes(-16));
		bool goesAt16 = (bool) due.Invoke(pacer, [second, fallback])!;
		Set(first, "AccountGap", 40);
		bool heldFor40 = !(bool) due.Invoke(pacer, [second, fallback])!;
		Set(first, "WroteOkAt", now.AddMinutes(-2));
		Set(first, "PlayedMins", 500L);
		Set(first, "BurstLeft", 1);
		Set(first, "Quick", true);
		Set(first, "NextAllow", now.AddMinutes(-1));
		bool burstGoes = (bool) due.Invoke(pacer, [first, fallback])! && !(bool) due.Invoke(pacer, [second, fallback])!;
		MethodInfo waitEnds = pacerType.GetMethod("AccountWaitEnds", SP, [typeof(DateTime), typeof(int), typeof(bool)])!;
		DateTime Ends(DateTime last, int gap, bool quick) => (DateTime) waitEnds.Invoke(null, [last, gap, quick])!;
		Check("pacer 1.8.8 across the account: a second game's unlock waits at least 15 minutes after another game's (its drawn 15-40); a quick follow-up in the same game doesn't wait",
			heldAt14 && goesAt16 && heldFor40 && burstGoes && (Ends(now, 0, false) == now.AddMinutes(15)) && (Ends(now, 99, false) == now.AddMinutes(40))
			&& (Ends(now, 20, true) == DateTime.MinValue) && (Ends(DateTime.MinValue, 20, false) == DateTime.MinValue)
			&& Enumerable.Range(0, 500).Select(_ => (int) pacerType.GetMethod("DrawAccountGap", SP)!.Invoke(null, [seeded])!).All(static m => m is >= 15 and <= 40),
			$"{heldAt14} {goesAt16} {heldFor40} {burstGoes}");

		// B4: a cluster ends with its sitting.
		object mid = NewState();
		Set(mid, "BurstLeft", 2);
		Set(mid, "Quick", true);
		pacerType.GetMethod("EndCluster", SP)!.Invoke(null, [mid]);
		int sitting = src.IndexOf("_sittingSince[app] = now + Rng.Minutes(10, 30);", StringComparison.Ordinal);
		Check("pacer 1.8.8 clusters: a new sitting (after a break, the night, a restart) starts with no quick follow-ups left from the old one",
			(StateOf<int>(mid, "BurstLeft") == 0) && !StateOf<bool>(mid, "Quick") && (sitting > 0)
			&& src.Contains("if (newSitting) {\n\t\t\t\t\tEndCluster(g);\n\t\t\t\t}", StringComparison.Ordinal));

		await bot.DisposeAsync();
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── the robot farming clock window keeps at least half of itself, whatever the day's jitter ─────────────────────────
internal static void Block289() {
	// 09-10 with the opening moved 40 minutes later and the close 30 earlier: it used to be shut all day (09:40-09:30).
	MethodInfo inClock = typeof(GamerFarm.Modules.CardFarmer).GetMethod("InClockWindow", BindingFlags.NonPublic | BindingFlags.Static)!;
	bool InClock(int minute, int from, int until, int open, int close) => (bool) inClock.Invoke(null, [minute, from, until, open, close])!;
	bool oneHourOpens = Enumerable.Range(0, 46).All(o => Enumerable.Range(-45, 46).All(c => Enumerable.Range(9 * 60, 60).Count(m => InClock(m, 9, 10, o, c)) >= 30));
	Check("cards: a one-hour farming window still opens for at least half an hour on every day's jitter (it never opened on about one day in four)",
		oneHourOpens && !InClock((9 * 60) + 10, 9, 10, 40, -30) && InClock((9 * 60) + 20, 9, 10, 40, -30) && !InClock((9 * 60) + 50, 9, 10, 40, -30),
		$"{oneHourOpens}");

	// A long window still moves each edge by up to 45 minutes, and one past midnight still wraps.
	Check("cards: a long window keeps its 45-minute jitter, and a window past midnight still wraps",
		!InClock((9 * 60) + 44, 9, 23, 45, -45) && InClock((9 * 60) + 45, 9, 23, 45, -45) && !InClock((22 * 60) + 15, 9, 23, 45, -45) && InClock((22 * 60) + 14, 9, 23, 45, -45)
		&& InClock((23 * 60) + 30, 22, 6, 20, -20) && InClock(2 * 60, 22, 6, 20, -20) && !InClock((5 * 60) + 50, 22, 6, 20, -20) && !InClock(12 * 60, 22, 6, 20, -20)
		&& !InClock((22 * 60) + 10, 22, 6, 20, -20));

	// The window has no taskbar button: minimised (Win+Down) it was a stub at the bottom of the desktop; with "Minimise to the
	// tray" on and a tray icon there, it goes to the tray, and the tray's Show restores it.
	string mainWindow = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Windows", "MainWindow.cs")).Replace("\r\n", "\n");
	int sized = mainWindow.IndexOf("case WmSize: {", StringComparison.Ordinal);
	Check("window: minimised with \"Minimise to the tray\" on, it hides to the tray instead of sitting at the bottom of the desktop",
		(sized > 0) && mainWindow.IndexOf("if ((wParam == new IntPtr(SizeMinimized)) && Live.Global.MinimizeToTray && Commands.TrayPresent) {\n\t\t\t\t\tHide();", sized, StringComparison.Ordinal) is > 0 and var at
		&& (at - sized < 600) && mainWindow.Contains("private const int SizeMinimized = 1;", StringComparison.Ordinal)
		&& mainWindow.Contains("ShowWindow(_hwnd, IsIconic(_hwnd) ? SwRestore : SwShow);", StringComparison.Ordinal));

	// Started with --path somewhere else, the startup entry starts that folder too - it used to start the empty one by the program.
	Type winIntegration = typeof(Rng).Assembly.GetType("GamerFarm.Windows.WindowsIntegration")!;
	MethodInfo startup = winIntegration.GetMethod("StartupCommandFor", BindingFlags.NonPublic | BindingFlags.Static)!;
	string progDir = Path.Combine(Path.GetTempPath(), "nf app");
	string dataDir = Path.Combine(Path.GetTempPath(), "nf data (2)");
	string exePath = Path.Combine(progDir, "gamerFarm.exe");
	string Cmd(string root) => (string) startup.Invoke(null, [exePath, root, progDir + Path.DirectorySeparatorChar])!;
	Check("startup entry: a copy started with --path elsewhere starts that folder at sign-in; one using its own folder stays as it was",
		(Cmd(progDir) == $"\"{exePath}\" --minimized") && (Cmd(dataDir) == $"\"{exePath}\" --minimized --path \"{Path.GetFullPath(dataDir)}\"")
		&& ((string) winIntegration.GetMethod("ExeOf", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [Cmd(dataDir)])! == exePath),
		Cmd(dataDir));
}

// ── rep4rep's v1 API (the old pub-api answered 404 from November 2026, live on old and kylro) ─────────────────────────
internal static async Task Block290Async() {
	List<(string Method, string Url, string Auth, string Body)> asked = [];
	string profiles = """{"data":[{"steamId":"76561198000000001","name":"you","commentsToday":3}]}""";
	string tasks = """{"data":[{"requestId":"01HV8Z","target":{"steamId":"76561198000000002","name":"someone","commentsUrl":"x"},"comment":{"id":4455,"text":"+rep great teammate"},"points":16,"ticket":"tk1"},{"requestId":"bad","target":{},"comment":{"id":1,"text":"x"}}]}""";
	System.Net.HttpStatusCode status = System.Net.HttpStatusCode.OK;
	var fake = new FakePing(async (r, _) => {
		asked.Add((r.Method.Method, r.RequestUri!.ToString(), r.Headers.Authorization?.ToString() ?? "", r.Content == null ? "" : await r.Content.ReadAsStringAsync()));
		string path = r.RequestUri!.AbsolutePath;
		string body = path.EndsWith("/tasks", StringComparison.Ordinal) && (r.Method == HttpMethod.Get) ? tasks
			: path.EndsWith("/steam-profiles", StringComparison.Ordinal) ? profiles
			: path.EndsWith("/user", StringComparison.Ordinal) ? """{"data":{"points":1250,"pendingPoints":44}}"""
			: """{"data":{"id":1}}""";
		return new HttpResponseMessage(status) { Content = new StringContent(body) };
	});
	using var api = new GamerFarm.Addons.Rep4Rep.Rep4RepApi(fake) { Token = "key-123" };

	(int Points, int PendingPoints)? user = await api.GetUserAsync();
	(string? id, bool unanswered) = await api.ResolveAsync(76561198000000001, false, CancellationToken.None);
	List<GamerFarm.Addons.Rep4Rep.Rep4RepTask> list = await api.GetTasksAsync(id ?? "");
	bool done = await api.CompleteTaskAsync(list[0], id!, CancellationToken.None);
	var post = asked[^1];
	Check("rep4rep v1: the account, the profile by its SteamID64, its tasks and a posted comment, at api.rep4rep.com/v1 with the key in the header, never the address",
		(user == (1250, 44)) && (id == "76561198000000001") && !unanswered && (list.Count == 1) && (list[0].TaskId == "01HV8Z") && (list[0].TargetSteamId == 76561198000000002)
		&& (list[0].TargetName == "someone") && (list[0].CommentText == "+rep great teammate") && (list[0].RequiredCommentId == "4455") && (list[0].Ticket == "tk1")
		&& done && (post.Method == "POST") && post.Url.EndsWith("/v1/tasks", StringComparison.Ordinal)
		&& post.Body.Contains("steamId=76561198000000001", StringComparison.Ordinal) && post.Body.Contains("requestId=01HV8Z", StringComparison.Ordinal)
		&& post.Body.Contains("commentId=4455", StringComparison.Ordinal) && post.Body.Contains("ticket=tk1", StringComparison.Ordinal)
		&& asked.All(static a => a.Url.StartsWith("https://api.rep4rep.com/v1/", StringComparison.Ordinal) && (a.Auth == "Bearer key-123") && !a.Url.Contains("key-123", StringComparison.Ordinal))
		&& asked.Any(static a => a.Url.EndsWith("/v1/steam-profiles/76561198000000001/tasks?limit=25", StringComparison.Ordinal)),
		string.Join(" | ", asked.Select(static a => $"{a.Method} {a.Url}")));

	// A profile it doesn't have is added by POST /steam-profiles profile=<id>; a turned-down key is rep4rep answering (the token's
	// fault), not rep4rep being down; a refused comment (409) isn't credited.
	asked.Clear();
	(string? added, _) = await api.ResolveAsync(76561198000000009, true, CancellationToken.None);
	bool addPosted = asked.Any(static a => (a.Method == "POST") && a.Url.EndsWith("/v1/steam-profiles", StringComparison.Ordinal) && (a.Body == "profile=76561198000000009"));
	status = System.Net.HttpStatusCode.Unauthorized;
	(string? noKey, bool down) = await api.ResolveAsync(76561198000000001, false, CancellationToken.None);
	status = System.Net.HttpStatusCode.Conflict;
	bool refused = await api.CompleteTaskAsync(new GamerFarm.Addons.Rep4Rep.Rep4RepTask { TaskId = "01HV8Z", RequiredCommentId = "4455" }, "76561198000000001");
	status = System.Net.HttpStatusCode.ServiceUnavailable;
	(_, bool downNow) = await api.ResolveAsync(76561198000000001, false, CancellationToken.None);
	Check("rep4rep v1: a new profile is added with POST /steam-profiles; a refused key isn't 'not answering'; a 409 isn't credited; a 503 is 'not answering'",
		(added == null) && addPosted && (noKey == null) && !down && !refused && downNow, string.Join(" | ", asked.Select(static a => $"{a.Method} {a.Url} {a.Body}")));
}

// ── 1.9.0: rep4rep is an add-on - the app's rules for a plugin's profile comment, the 1.8.x move, the signed add-on list ──
internal static async Task Block291Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-addons-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	GamerFarm.Config.GlobalConfig wasLive = GamerFarm.Config.Live.Global;

	try {
		GamerFarm.Plugins.Comments.Forget();
		const ulong cTarget = 76561198000000002;
		GamerFarm.Core.Bot CBot(string name, bool online = true, bool human = false) {
			var b = new GamerFarm.Core.Bot(name, new GamerFarm.Config.BotConfig { LegitMode = human });
			if (online) {
				typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(b, GamerFarm.Core.BotState.Online);
			}
			return b;
		}

		// ── the app's rules over a plugin's comment ──
		GamerFarm.Core.Bot cOff = CBot("c-offline", online: false);
		var offline = GamerFarm.Plugins.Comments.Check(cOff);
		Check("plugin comment: an account that isn't signed in - no", !offline.Allowed && offline.Reason.Contains("isn't signed in", StringComparison.Ordinal), offline.Reason);

		GamerFarm.Core.Bot cPaused = CBot("c-paused");
		typeof(GamerFarm.Core.Bot).GetProperty("Paused")!.SetValue(cPaused, true);
		var paused = GamerFarm.Plugins.Comments.Check(cPaused);
		GamerFarm.Core.Bot cDisabled = CBot("c-disabled");
		cDisabled.Cfg.Enabled = false;
		var disabled = GamerFarm.Plugins.Comments.Check(cDisabled);
		Check("plugin comment: a paused or switched-off account - no", !paused.Allowed && !disabled.Allowed && paused.Reason.Contains("paused or switched off", StringComparison.Ordinal), paused.Reason);

		GamerFarm.Core.Bot cFree = CBot("c-free");
		var free = GamerFarm.Plugins.Comments.Check(cFree);
		Check("plugin comment: online, not paused, nothing posted yet, no human mode - yes", free.Allowed && (free.PostedToday == 0) && (free.DailyLimit == 25), free.Reason);

		GamerFarm.Core.Bot cPlain = CBot("c-plaingap");
		GamerFarm.Plugins.Comments.Count("c-plaingap", DateTime.UtcNow.AddSeconds(-50));
		var plainGap = GamerFarm.Plugins.Comments.Check(cPlain);
		Check("plugin comment: without human mode, never two within 2 minutes", !plainGap.Allowed && plainGap.Reason.Contains("every 2 minutes", StringComparison.Ordinal)
			&& (plainGap.RetryAt is { } pr) && (pr > DateTime.UtcNow) && (pr < DateTime.UtcNow.AddMinutes(2)), plainGap.Reason);

		GamerFarm.Core.Bot cHuman = CBot("c-humangap", human: true);
		GamerFarm.Plugins.Comments.Count("c-humangap", DateTime.UtcNow.AddMinutes(-20));
		var humanGap = GamerFarm.Plugins.Comments.Check(cHuman);
		Check("plugin comment: in human mode, a person's gap - 35 minutes - after the last one", !humanGap.Allowed && humanGap.Reason.Contains("human mode spaces comments out", StringComparison.Ordinal), humanGap.Reason);

		GamerFarm.Core.Bot cAsleep = CBot("c-humanday", human: true);
		var humanDay = GamerFarm.Plugins.Comments.Check(cAsleep);
		Check("plugin comment: in human mode, only while the account is up and settled in (no day running here - no)", !humanDay.Allowed && (humanDay.Reason.Length > 0), humanDay.Reason);

		GamerFarm.Core.Bot cCap = CBot("c-cap");
		for (int i = 0; i < 25; i++) {
			GamerFarm.Plugins.Comments.Count("c-cap", DateTime.UtcNow.AddHours(-23).AddMinutes(i * 30));
		}
		var capped = GamerFarm.Plugins.Comments.Check(cCap);
		Check("plugin comment: 25 in the last 24 hours - no more, until the oldest ages out", !capped.Allowed && capped.Reason.Contains("at most 25", StringComparison.Ordinal)
			&& (capped.PostedToday == 25) && (capped.RetryAt is { } cr) && (Math.Abs((cr - DateTime.UtcNow.AddHours(1)).TotalMinutes) < 2), capped.Reason);
		GamerFarm.Plugins.Comments.Forget();
		var cappedAgain = GamerFarm.Plugins.Comments.Check(cCap);
		Check("plugin comment: the count is on disk - a restart (memory forgotten) still says 25", !cappedAgain.Allowed && (cappedAgain.PostedToday == 25));

		File.WriteAllText(GamerFarm.Plugins.Comments.PathFor("c-broken"), "{ not json");
		var broken = GamerFarm.Plugins.Comments.Check(CBot("c-broken"));
		Check("plugin comment: a count that can't be read stops comments rather than guessing none", !broken.Allowed && broken.Reason.Contains("can't read", StringComparison.Ordinal), broken.Reason);

		var unknown = GamerFarm.Plugins.Comments.Check(null);
		Check("plugin comment: no such account - no", !unknown.Allowed);

		var self = await GamerFarm.Plugins.Comments.PostAsync(cFree, "test", 0, "+rep", CancellationToken.None);
		var group = await GamerFarm.Plugins.Comments.PostAsync(cFree, "test", 103582791429521408, "+rep", CancellationToken.None);
		var blank = await GamerFarm.Plugins.Comments.PostAsync(cFree, "test", cTarget, "   ", CancellationToken.None);
		var huge = await GamerFarm.Plugins.Comments.PostAsync(cFree, "test", cTarget, new string('x', 1001), CancellationToken.None);
		var control = await GamerFarm.Plugins.Comments.PostAsync(cFree, "test", cTarget, "+rep\u0007", CancellationToken.None);
		Check("plugin comment: only an individual's profile, and 1 to 1000 characters of text - nothing sent otherwise",
			new[] { self, group, blank, huge, control }.All(static r => r.Outcome == GamerFarm.Plugins.PluginCommentOutcome.NotNow),
			string.Join(" | ", new[] { self, group, blank, huge, control }.Select(static r => $"{r.Outcome} {r.Detail}")));
		Check("plugin comment: its own profile isn't a target", !GamerFarm.Plugins.Comments.IsTarget(76561198000000005, 76561198000000005)
			&& GamerFarm.Plugins.Comments.IsTarget(cTarget, 76561198000000005));

		var postingNow = GamerFarm.Plugins.Comments.Of("c-free").Posting;
		await postingNow.WaitAsync();
		var busy = await GamerFarm.Plugins.Comments.PostAsync(cFree, "test", cTarget, "+rep", CancellationToken.None);
		postingNow.Release();
		Check("plugin comment: one at a time per account - a second while one goes out is told, not queued",
			(busy.Outcome == GamerFarm.Plugins.PluginCommentOutcome.NotNow) && busy.Detail.Contains("going out right now", StringComparison.Ordinal) && (postingNow.CurrentCount == 1), busy.Detail);

		var pausedPost = await GamerFarm.Plugins.Comments.PostAsync(cPaused, "test", cTarget, "+rep", CancellationToken.None);
		var cappedPost = await GamerFarm.Plugins.Comments.PostAsync(cCap, "test", cTarget, "+rep", CancellationToken.None);
		Check("plugin comment: a post asked for anyway goes through the same rules - paused and capped accounts send nothing",
			(pausedPost.Outcome == GamerFarm.Plugins.PluginCommentOutcome.NotNow) && (cappedPost.Outcome == GamerFarm.Plugins.PluginCommentOutcome.NotNow)
			&& (GamerFarm.Plugins.Comments.Window("c-cap").Count == 25));

		// What Steam's answer means.
		(GamerFarm.Plugins.PluginCommentOutcome o, string? e) R(string? body, bool sent = true) => GamerFarm.Plugins.Comments.Read(body, sent);
		Check("plugin comment: Steam's answers - posted, never sent, sent without an answer, an odd answer",
			(R("""{"success":true}""").o == GamerFarm.Plugins.PluginCommentOutcome.Posted) && (R(null, false).o == GamerFarm.Plugins.PluginCommentOutcome.NotSent)
			&& (R(null).o == GamerFarm.Plugins.PluginCommentOutcome.Unknown) && (R("<html>").o == GamerFarm.Plugins.PluginCommentOutcome.Unknown));
		Check("plugin comment: Steam's refusals - the daily limit, too fast, blocked, a closed profile",
			(R("""{"success":false,"error":"You've exceeded the maximum number of comments you can post to non-friends"}""").o == GamerFarm.Plugins.PluginCommentOutcome.DailyLimit)
			&& (R("""{"success":false,"error":"You've been posting too frequently"}""").o == GamerFarm.Plugins.PluginCommentOutcome.RateLimited)
			&& (R("""{"success":false,"error":"Your account is restricted from posting comments"}""").o == GamerFarm.Plugins.PluginCommentOutcome.AccountBlocked)
			&& (R("""{"success":false,"error":"This profile is private."}""") is { o: GamerFarm.Plugins.PluginCommentOutcome.Refused, e: "This profile is private." }));
		Check("plugin comment: after 5 closed profiles in a row the next is tried, so an account Steam won't let comment still finds out",
			!GamerFarm.Plugins.Comments.Doubts(4) && GamerFarm.Plugins.Comments.Doubts(5));

		// Through the plugin API, the same rules.
		var cMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var cBots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(cMgr)!;
		cBots["c-cap"] = cCap;
		cBots["c-paused"] = cPaused;
		var cHost = (GamerFarm.Plugins.IPluginHost) Activator.CreateInstance(typeof(GamerFarm.Plugins.IPluginHost).Assembly.GetType("GamerFarm.Plugins.Host")!, [cMgr, "comment-test"])!;
		var viaApi = await cHost.PostProfileCommentAsync("c-cap", cTarget, "+rep");
		Check("plugin comment: through IPluginHost - the ceiling holds, CanComment says why, a paused account shows as paused",
			(viaApi.Outcome == GamerFarm.Plugins.PluginCommentOutcome.NotNow) && !cHost.CanComment("c-cap").Allowed && !cHost.CanComment("nobody").Allowed
			&& (cHost.Account("c-paused")?.IsPaused == true) && (cHost.Account("c-cap")?.IsPaused == false), viaApi.Detail);

		// Per-account and secret plugin settings.
		cHost.AddSetting(new GamerFarm.Plugins.PluginSetting("Key", "Key", "", GamerFarm.Plugins.PluginSettingKind.Secret));
		cHost.AddSetting(new GamerFarm.Plugins.PluginSetting("On", "On", "", GamerFarm.Plugins.PluginSettingKind.Bool, "false", PerAccount: true));
		bool setKey = cHost.SetSetting("Key", "secret-key-1234567");
		bool setOn = cHost.SetSetting("On", "true", "c-cap");
		bool noAccount = cHost.SetSetting("On", "true", "nobody") || cHost.SetSetting("On", "true") || cHost.SetSetting("Key", "x", "c-cap");
		string settingsFile = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "plugins", "comment-test.settings.json");
		Check("plugin settings: a secret is kept encrypted and read back plain; a per-account one is per account",
			setKey && setOn && !noAccount && (cHost.Setting("Key") == "secret-key-1234567") && (cHost.Setting("On", "c-cap") == "true") && (cHost.Setting("On", "c-paused") == "false")
			&& (!GamerFarm.Core.Secrets.Available || !File.ReadAllText(settingsFile).Contains("secret-key-1234567", StringComparison.Ordinal)));
		await cMgr.DisposeAsync();

		// ── the 1.8.x config moves into the add-on, and an old one never trips anything ──
		File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, $$"""
			{ "Rep4RepEnabled": true, "Rep4RepApiToken": "old-r4r-key-998877", "Rep4RepAutoAddProfiles": false, "Rep4RepPointsRefreshMinutes": 30,
			  "Rep4RepHoldUntil": "{{DateTime.UtcNow.AddHours(5):O}}", "Rep4RepHoldFrom": "{{DateTime.UtcNow.AddHours(-1):O}}", "Rep4RepPauseHours": 6, "SendRep4Rep": true, "Theme": "dark" }
			""");
		string altFile = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "alt.json");
		File.WriteAllText(altFile, """{ "SteamLogin": "altlogin", "Rep4Rep": true, "Rep4RepDailyCap": 7, "Rep4RepStartHour": 9, "Rep4RepGapMinMinutes": "lots", "Rep4RepLearnCap": false }""");
		File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "quiet.json"), """{ "SteamLogin": "quietlogin", "Rep4Rep": false }""");
		long recent = DateTime.UtcNow.AddHours(-2).Ticks, old = DateTime.UtcNow.AddHours(-30).Ticks;
		File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "rep4rep-alt.json"),
			$$"""{ "Posts": [{{recent}}, {{old}}], "PostedTasks": { "t1": {{recent}} }, "Strikes": 1, "Cap": 6, "CapLearned": true }""");
		File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "rep4rep-quiet.json"), "{ broken");
		GamerFarm.Plugins.Comments.Forget();

		GamerFarm.Config.GlobalConfig mg = GamerFarm.Config.ConfigStore.LoadGlobal();
		Dictionary<string, GamerFarm.Config.BotConfig> mBots = GamerFarm.Config.ConfigStore.LoadBots();
		string gText = File.ReadAllText(GamerFarm.Config.ConfigStore.GlobalPath), altText = File.ReadAllText(altFile);
		var settings = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "plugins", "rep4rep.settings.json")))!;
		string pluginState = File.ReadAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "plugins", "rep4rep.json"));
		Check("1.8.x move: an old config loads, its other settings kept, and the rep4rep keys are gone from it",
			(mg.Theme == "dark") && mBots.ContainsKey("alt") && mBots.ContainsKey("quiet") && !gText.Contains("Rep4Rep", StringComparison.Ordinal) && !altText.Contains("Rep4Rep", StringComparison.Ordinal),
			gText.Length + " / " + altText);
		Check("1.8.x move: the API key is the add-on's, still encrypted", (GamerFarm.Core.Secrets.Unprotect(settings["ApiKey"]) == "old-r4r-key-998877")
			&& (!GamerFarm.Core.Secrets.Available || !File.ReadAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "plugins", "rep4rep.settings.json")).Contains("old-r4r-key-998877", StringComparison.Ordinal)));
		Check("1.8.x move: the add-on's global and per-account settings, as they were",
			(settings["AutoAddProfiles"] == "false") && (settings["PointsRefreshMinutes"] == "30") && (settings["alt:On"] == "true") && (settings["alt:DailyCap"] == "7")
			&& (settings["alt:StartHour"] == "9") && (settings["alt:LearnCap"] == "false") && (settings["quiet:On"] == "false") && (settings["alt:GapMinMinutes"] == "lots"),
			string.Join(", ", settings.Where(static kv => kv.Key != "ApiKey").Select(static kv => $"{kv.Key}={kv.Value}")));
		Check("1.8.x move: 'Send rep4rep comments' is 'Send add-on messages'", mg.SendAddons);
		var moved = GamerFarm.Addons.Rep4Rep.AddonState.Read(pluginState);
		Check("1.8.x move: the comment record moves to the add-on's state, the hold with it; an unreadable one rests that account a day",
			(moved != null) && moved.Accounts.TryGetValue("alt", out var altState) && (altState.Cap == 6) && altState.CapLearned && altState.HasPostedTask("t1")
			&& (altState.PostsInLast24h(DateTime.UtcNow) == 1) && (moved.HoldUntil is { } hu && hu > DateTime.UtcNow.AddHours(4))
			&& moved.Accounts.TryGetValue("quiet", out var quietState) && quietState.IsBlocked(DateTime.UtcNow), pluginState);
		Check("1.8.x move: the last 24h count for the app's own ceiling too, and the old file is kept aside",
			(GamerFarm.Plugins.Comments.Window("alt").Count == 1) && File.Exists(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "rep4rep-alt.json.migrated"))
			&& !File.Exists(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "rep4rep-alt.json")));
		GamerFarm.Config.GlobalConfig mg2 = GamerFarm.Config.ConfigStore.LoadGlobal();
		var settings2 = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "plugins", "rep4rep.settings.json")))!;
		Check("1.8.x move: a second start changes nothing", (mg2.Theme == "dark") && (settings2.Count == settings.Count) && (GamerFarm.Plugins.Comments.Window("alt").Count == 1));
		Check("1.8.x move: a value the add-on already has is never overwritten",
			!GamerFarm.Config.ConfigStore.ImportRep4Rep("another-key", ["alt"]) && (GamerFarm.Core.Secrets.Unprotect(settings2["ApiKey"]) == "old-r4r-key-998877"));

		// What 1.8.9 really writes when rep4rep was never used: every key there, the hold as null. That broke 1.9.0's first
		// start (--setup exit 4, "requires an element of type String") until the move learned that a null is no date.
		File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, """
			{ "Theme": "light", "Rep4RepEnabled": false, "Rep4RepApiToken": "", "Rep4RepAutoAddProfiles": true, "Rep4RepPointsRefreshMinutes": 15,
			  "Rep4RepPauseHours": 0, "Rep4RepHoldUntil": null, "Rep4RepHoldFrom": null, "SendRep4Rep": false, "WebPort": 7290 }
			""");
		File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "plain.json"), """
			{ "SteamLogin": "plainlogin", "Rep4Rep": false, "Rep4RepDailyCap": 10, "Rep4RepGapMinMinutes": 10, "Rep4RepGapMaxMinutes": 25,
			  "Rep4RepStartHour": 10, "Rep4RepEndHour": 23, "Rep4RepLearnCap": true, "Rep4RepRetryRefused": false }
			""");
		GamerFarm.Config.GlobalConfig fromOld = GamerFarm.Config.ConfigStore.LoadGlobal();
		GamerFarm.Config.BotConfig? plainBot = GamerFarm.Config.ConfigStore.LoadBot("plain");
		Check("1.8.x move: a 1.8.9 config as it really is - nulls and all - loads, and loses its rep4rep keys",
			(fromOld.Theme == "light") && (fromOld.WebPort == 7290) && (GamerFarm.Config.ConfigStore.GlobalLoadProblem == null) && (plainBot?.SteamLogin == "plainlogin")
			&& !File.ReadAllText(GamerFarm.Config.ConfigStore.GlobalPath).Contains("Rep4Rep", StringComparison.Ordinal),
			GamerFarm.Config.ConfigStore.GlobalLoadProblem ?? "");
		Check("1.8.x move: odd values never stop a config loading - a hold that isn't a date, a key that isn't text, a record that isn't one",
			GamerFarm.Config.ConfigStore.MigrateRep4RepGlobal(new GamerFarm.Config.GlobalConfig(), """{ "Rep4RepHoldUntil": 5, "Rep4RepApiToken": 7, "Rep4RepEnabled": "yes" }""")
			&& GamerFarm.Config.ConfigStore.MigrateRep4RepAccount("odd", """{ "Rep4Rep": "yes", "Rep4RepDailyCap": [1] }"""));

		// ── the signed add-on list ──
		using var sk = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
		string pub = Convert.ToBase64String(sk.ExportSubjectPublicKeyInfo());
		string Sign(byte[] data) => Convert.ToBase64String(sk.SignData(data, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
		byte[] dll = System.Text.Encoding.UTF8.GetBytes("pretend add-on " + Guid.NewGuid());
		string sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(dll));
		string IndexJson(string url, string min = "1.0.0", string hash = "") => $$"""
			{ "addons": [ { "id": "demo", "name": "Demo", "plugin": "Demo", "description": { "en": "A demo.", "de": "Eine Demo." }, "version": "1.2.0",
			  "minAppVersion": "{{min}}", "file": "gamerfarm.demo.dll", "url": "{{url}}", "sha256": "{{(hash.Length > 0 ? hash : sha)}}" } ] }
			""";
		byte[] good = System.Text.Encoding.UTF8.GetBytes(IndexJson("https://github.com/VisaHolder/gamerfarm/releases/download/v1.9.0/gamerfarm.demo.dll"));
		var list = GamerFarm.Plugins.Addons.Parse(good, Sign(good), pub, out GamerFarm.Core.Said why);
		Check("add-on list: signed with the key - read, one entry, its description per language",
			(list?.Count == 1) && (list[0].DescriptionIn("de") == "Eine Demo.") && (list[0].DescriptionIn("ko") == "A demo."), why.ToEnglish());
		// 2.0.0: the repository is VisaHolder/gamerfarm now. The list keeps the old name's addresses (GitHub forwards them) while
		// copies before 2.0.0 take only those - so this takes both, and nothing else.
		Check("add-on list (2.0.0): a release file under the new repository name and the one before the rename are both taken",
			GamerFarm.Plugins.Addons.FromGitHub("https://github.com/VisaHolder/gamerfarm/releases/download/v2.0.0/gamerfarm.rep4rep.dll")
			&& GamerFarm.Plugins.Addons.FromGitHub("https://github.com/VisaHolder/nocatfarm/releases/download/v2.0.0/nocatfarm.rep4rep.dll")
			&& !GamerFarm.Plugins.Addons.FromGitHub("https://github.com/VisaHolder/gamerfarm-evil/releases/download/v2.0.0/x.dll")
			&& !GamerFarm.Plugins.Addons.FromGitHub("https://github.com/someone/gamerfarm/releases/download/v2.0.0/x.dll")
			&& !GamerFarm.Plugins.Addons.FromGitHub("https://github.com/VisaHolder/nocatfarm/releases/download/../x.dll"));
		byte[] tampered = (byte[]) good.Clone();
		tampered[Array.IndexOf(tampered, (byte) 'D')] = (byte) 'E';
		var bad = GamerFarm.Plugins.Addons.Parse(tampered, Sign(good), pub, out GamerFarm.Core.Said badWhy);
		using var otherKey = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
		var wrongKey = GamerFarm.Plugins.Addons.Parse(good, Sign(good), Convert.ToBase64String(otherKey.ExportSubjectPublicKeyInfo()), out _);
		var builtIn = GamerFarm.Plugins.Addons.Parse(good, Sign(good), GamerFarm.Plugins.Addons.PublicKey, out _);
		var noSig = GamerFarm.Plugins.Addons.Parse(good, "", pub, out _);
		Check("add-on list: a bad signature is refused - a changed byte, another key (the built-in one included), none at all",
			(bad == null) && badWhy.ToEnglish().Contains("signature", StringComparison.Ordinal) && (wrongKey == null) && (builtIn == null) && (noSig == null));
		byte[] elsewhere = System.Text.Encoding.UTF8.GetBytes(IndexJson("https://example.com/gamerfarm.demo.dll"));
		Check("add-on list: an entry whose file isn't a gamer.farm GitHub release is left out, even signed",
			GamerFarm.Plugins.Addons.Parse(elsewhere, Sign(elsewhere), pub, out _)?.Count == 0);

		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { WebEnabled = false, PluginsEnabled = false, DisabledPlugins = ["Demo"] };
		string plugDir = GamerFarm.Plugins.PluginHost.Folder;
		int downloads = 0;
		Task<byte[]> Give(byte[] bytes) { downloads++; return Task.FromResult(bytes); }
		var unknownAddon = await GamerFarm.Plugins.Addons.InstallFromAsync(list!, "evil", (_, _) => Give(dll), CancellationToken.None);
		Check("add-on install: a name that isn't on the signed list is refused, nothing downloaded", !unknownAddon.Ok && (downloads == 0)
			&& unknownAddon.Message.ToEnglish().Contains("no official add-on called 'evil'", StringComparison.Ordinal), unknownAddon.Message.ToEnglish());
		byte[] wrongSha = System.Text.Encoding.UTF8.GetBytes(IndexJson("https://github.com/VisaHolder/gamerfarm/releases/download/v1.9.0/gamerfarm.demo.dll", hash: new string('a', 64)));
		var wrongList = GamerFarm.Plugins.Addons.Parse(wrongSha, Sign(wrongSha), pub, out _)!;
		var wrongFile = await GamerFarm.Plugins.Addons.InstallFromAsync(wrongList, "demo", (_, _) => Give(dll), CancellationToken.None);
		Check("add-on install: a good signature but a file whose SHA-256 isn't the list's - refused, nothing put in plugins/",
			!wrongFile.Ok && !File.Exists(Path.Combine(plugDir, "gamerfarm.demo.dll")) && !GamerFarm.Config.Live.Global.PluginsEnabled, wrongFile.Message.ToEnglish());
		byte[] tooNew = System.Text.Encoding.UTF8.GetBytes(IndexJson("https://github.com/VisaHolder/gamerfarm/releases/download/v1.9.0/gamerfarm.demo.dll", min: "99.0.0"));
		var tooNewAddon = await GamerFarm.Plugins.Addons.InstallFromAsync(GamerFarm.Plugins.Addons.Parse(tooNew, Sign(tooNew), pub, out _)!, "demo", (_, _) => Give(dll), CancellationToken.None);
		Check("add-on install: one that needs a newer gamer.farm says so and isn't installed", !tooNewAddon.Ok && tooNewAddon.Message.ToEnglish().Contains("needs gamer.farm 99.0.0", StringComparison.Ordinal));
		var installed = await GamerFarm.Plugins.Addons.InstallFromAsync(list!, "demo", (_, _) => Give(dll), CancellationToken.None);
		Check("add-on install: the signed list's file - in plugins/, Load plugins on, its own switch on, a restart asked for",
			installed.Ok && File.ReadAllBytes(Path.Combine(plugDir, "gamerfarm.demo.dll")).SequenceEqual(dll) && GamerFarm.Config.Live.Global.PluginsEnabled
			&& !GamerFarm.Config.Live.Global.DisabledPlugins.Contains("Demo") && installed.Message.ToEnglish().Contains("Restart", StringComparison.Ordinal), installed.Message.ToEnglish());
		var removed = GamerFarm.Plugins.Addons.Uninstall(list, "demo");
		Check("add-on remove: the file goes (not loaded, so straight away)", !File.Exists(Path.Combine(plugDir, "gamerfarm.demo.dll")), removed.ToEnglish());

		// ── 2.1.3: one that can send trade offers by itself is asked about before it goes in; the yes is kept against its hash ──
		static byte[] TradeProbe(string text) {
			var ab = new System.Reflection.Emit.PersistedAssemblyBuilder(new System.Reflection.AssemblyName("TradeProbe" + Guid.NewGuid().ToString("N")), typeof(object).Assembly);
			var tb = ab.DefineDynamicModule("TradeProbe").DefineType("Probe", System.Reflection.TypeAttributes.Public | System.Reflection.TypeAttributes.Class);
			var il = tb.DefineMethod("Go", System.Reflection.MethodAttributes.Public | System.Reflection.MethodAttributes.Static, typeof(string), Type.EmptyTypes).GetILGenerator();
			il.Emit(System.Reflection.Emit.OpCodes.Ldstr, text);
			il.Emit(System.Reflection.Emit.OpCodes.Ret);
			tb.CreateType();
			using var ms = new MemoryStream();
			ab.Save(ms);
			return ms.ToArray();
		}
		byte[] trader = TradeProbe("sendswap {0} {1} {2} {3}"), trader2 = TradeProbe("SendSwap {0} {1} {2} {3} - 1.1");
		string traderSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(trader));
		string trader2Sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(trader2));
		byte[] tj = System.Text.Encoding.UTF8.GetBytes(IndexJson("https://github.com/VisaHolder/gamerfarm/releases/download/v1.9.0/gamerfarm.demo.dll", hash: traderSha));
		var traderList = GamerFarm.Plugins.Addons.Parse(tj, Sign(tj), pub, out _)!;
		GamerFarm.Config.Live.Global.TradingAddonsConfirmed = [];
		var asked = await GamerFarm.Plugins.Addons.InstallFromAsync(traderList, "demo", (_, _) => Give(trader), CancellationToken.None);
		Check("add-on install (2.1.3): one whose file can send trade offers isn't put in without a yes - its warning comes back, nothing written",
			!asked.Ok && GamerFarm.Plugins.TradeScan.IsWarning(asked.Message) && asked.Message.ToEnglish().StartsWith("Demo can send trade offers from your accounts by itself", StringComparison.Ordinal)
			&& !File.Exists(Path.Combine(plugDir, "gamerfarm.demo.dll")) && !GamerFarm.Plugins.TradeScan.Confirmed(traderSha), asked.Message.ToEnglish());
		var yes = await GamerFarm.Plugins.Addons.InstallFromAsync(traderList, "demo", (_, _) => Give(trader), CancellationToken.None, confirmTrades: true);
		Check("add-on install (2.1.3): with the yes it goes in, and the yes is kept against that file's SHA-256 - and survives a restart",
			yes.Ok && File.ReadAllBytes(Path.Combine(plugDir, "gamerfarm.demo.dll")).SequenceEqual(trader) && GamerFarm.Plugins.TradeScan.Confirmed(traderSha)
			&& GamerFarm.Config.ConfigStore.LoadGlobal().TradingAddonsConfirmed.Contains(traderSha), yes.Message.ToEnglish());
		var again = await GamerFarm.Plugins.Addons.InstallFromAsync(traderList, "demo", (_, _) => Give(trader), CancellationToken.None);
		byte[] tj2 = System.Text.Encoding.UTF8.GetBytes(IndexJson("https://github.com/VisaHolder/gamerfarm/releases/download/v1.9.0/gamerfarm.demo.dll", hash: trader2Sha));
		var trader2List = GamerFarm.Plugins.Addons.Parse(tj2, Sign(tj2), pub, out _)!;
		var update = await GamerFarm.Plugins.Addons.InstallFromAsync(trader2List, "demo", (_, _) => Give(trader2), CancellationToken.None);
		Check("add-on install (2.1.3): the same file again isn't asked about; a new version that is another file and can still trade asks again",
			again.Ok && !update.Ok && GamerFarm.Plugins.TradeScan.IsWarning(update.Message) && !GamerFarm.Plugins.TradeScan.Confirmed(trader2Sha), update.Message.ToEnglish());
		GamerFarm.Plugins.Addons.Uninstall(traderList, "demo");
		GamerFarm.Config.Live.Global.TradingAddonsConfirmed = [];
		var quiet = await GamerFarm.Plugins.Addons.InstallFromAsync(list!, "demo", (_, _) => Give(dll), CancellationToken.None);
		Check("add-on install (2.1.3): one that sends no trade offers goes in as before, with no question", quiet.Ok && !GamerFarm.Plugins.TradeScan.IsWarning(quiet.Message), quiet.Message.ToEnglish());
		GamerFarm.Plugins.Addons.Uninstall(list, "demo");
		File.WriteAllBytes(Path.Combine(plugDir, "held.dll"), [1]);
		File.WriteAllBytes(Path.Combine(plugDir, "held.dll.new"), [2]);
		File.WriteAllBytes(Path.Combine(plugDir, "gone.dll"), [3]);
		File.WriteAllText(Path.Combine(plugDir, "gone.dll.remove"), "");
		GamerFarm.Plugins.PluginHost.SettlePending(plugDir);
		Check("add-ons: what waited for a restart is settled before anything loads - the new file in place, the removed one gone",
			File.ReadAllBytes(Path.Combine(plugDir, "held.dll")).SequenceEqual(new byte[] { 2 }) && !File.Exists(Path.Combine(plugDir, "held.dll.new"))
			&& !File.Exists(Path.Combine(plugDir, "gone.dll")) && !File.Exists(Path.Combine(plugDir, "gone.dll.remove")));
		var cmdMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		string remote = await GamerFarm.Commands.RunAsync(cmdMgr, "addons install rep4rep");
		Check("add-on install: from anywhere but this PC (Steam chat, Telegram, Discord) - refused", remote.Contains("only at this PC", StringComparison.Ordinal), remote);
		await cmdMgr.DisposeAsync();
		string repoRoot = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..");
		byte[] shipped = File.ReadAllBytes(Path.Combine(repoRoot, "addons", "addons.json"));
		Check("add-on list: the one in the repository reads, with LF endings only (it's signed byte for byte)",
			!shipped.Contains((byte) '\r') && System.Text.Json.JsonDocument.Parse(shipped).RootElement.GetProperty("addons").GetArrayLength() >= 1
			&& File.ReadAllText(Path.Combine(repoRoot, ".gitattributes")).Contains("addons/addons.json -text", StringComparison.Ordinal));

		// ── the add-on itself ──
		var words = GamerFarm.Addons.Rep4Rep.BlockList.Parse(GamerFarm.Addons.Rep4Rep.BlockList.Default);
		string? Blocks(string c) => GamerFarm.Addons.Rep4Rep.BlockList.Blocks(c, words, true);
		Check("rep4rep block list: the defaults skip asking and advertising (GitHub issue #1)",
			(Blocks("add me pls +rep") == "add me") && (Blocks("ADD ME") == "add me") && (Blocks("+rep add for trade") == "add") && (Blocks("free skins here") == "free")
			&& (Blocks("trade?") == "trade") && (Blocks("gift me") == "gift") && (Blocks("Check my profile!!") == "check my profile"));
		Check("rep4rep block list: links of every kind are skipped", (Blocks("+rep https://evil.example") == "link") && (Blocks("visit www.site.net") == "link")
			&& (Blocks("go to cheap-skins.gg now") == "link") && (Blocks("steamcommunity.com/id/x") == "link"));
		Check("rep4rep block list: whole words only - ordinary comments go out", (Blocks("+rep nice address, great teammate") == null) && (Blocks("+rep friendly player") == null)
			&& (Blocks("+rep good aim, gifted player") == null) && (Blocks("+rep traders welcome") == null));
		Check("rep4rep block list: the setting's own words, comma or line separated; links can be allowed",
			(GamerFarm.Addons.Rep4Rep.BlockList.Blocks("+rep  Pro   Player", GamerFarm.Addons.Rep4Rep.BlockList.Parse(" pro player,\n noob ;"), false) == "pro player")
			&& (GamerFarm.Addons.Rep4Rep.BlockList.Blocks("+rep www.x.com", [], false) == null));
		Check("rep4rep: 401 is 'the key is invalid', and says where to make a new one",
			GamerFarm.Addons.Rep4Rep.Rep4RepAddon.KeyInvalidText().Contains("make a new key at rep4rep.com Settings → API key", StringComparison.Ordinal));
		Check("rep4rep: saved state that can't be read is held, not taken as none; nothing saved is a first run",
			(GamerFarm.Addons.Rep4Rep.AddonState.Read("{ nope") == null) && (GamerFarm.Addons.Rep4Rep.AddonState.Read(null)?.Accounts.Count == 0));
		var keyFake = new FakePing((r, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized) { Content = new StringContent("""{"error":"Unauthenticated."}""") }));
		using (var keyApi = new GamerFarm.Addons.Rep4Rep.Rep4RepApi(keyFake) { Token = "revoked" }) {
			var noUser = await keyApi.GetUserAsync();
			(string? noId, bool notAnswered) = await keyApi.ResolveAsync(76561198000000001, true, CancellationToken.None);
			Check("rep4rep: a revoked key (401) - known as invalid, not 'rep4rep is down', and no profile is added with it",
				(noUser == null) && keyApi.KeyInvalid && (noId == null) && !notAnswered && (keyFake.Calls == 2) && (keyApi.UserAnswered == false));
			keyApi.Token = "a-new-one";
			Check("rep4rep: a new key forgets the old one's 401", !keyApi.KeyInvalid && (keyApi.UserAnswered == null));
		}

		// A Steam profile already on another rep4rep account: POST /steam-profiles answers 409, and only the website can move it.
		bool linkedListed = false;
		int linkedPosts = 0;
		var linkedFake = new FakePing((r, _) => {
			if (r.Method == HttpMethod.Post) {
				linkedPosts++;
				return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Conflict) { Content = new StringContent("""{"message":"A profile that's linked to another account can only be added on the website, by signing in through Steam."}""") });
			}
			return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) {
				Content = new StringContent(linkedListed ? """{"data":[{"steamId":"76561198000000001"}]}""" : """{"data":[]}""") });
		});
		using (var linkedApi = new GamerFarm.Addons.Rep4Rep.Rep4RepApi(linkedFake) { Token = "key" }) {
			var first = await linkedApi.ResolveDetailedAsync(76561198000000001, true, CancellationToken.None);
			var lookOnly = await linkedApi.ResolveDetailedAsync(76561198000000001, false, CancellationToken.None);
			linkedListed = true;   // moved over on rep4rep.com
			var moved409 = await linkedApi.ResolveDetailedAsync(76561198000000001, false, CancellationToken.None);
			Check("rep4rep 409: a profile on another rep4rep account is said to be one - not 'rep4rep is down', not the key",
				(first.Id == null) && first.LinkedElsewhere && !first.Unanswered && !linkedApi.KeyInvalid && (linkedPosts == 1), $"{first}");
			Check("rep4rep 409: looked for after that, never added again - and picked up once rep4rep lists it",
				(lookOnly.Id == null) && !lookOnly.LinkedElsewhere && (linkedPosts == 1) && (moved409.Id == "76561198000000001"));
		}
		var linkedSays = new GamerFarm.Addons.Rep4Rep.Commenter(new GamerFarm.Addons.Rep4Rep.Rep4RepAddon(), "main").LinkedText();
		Check("rep4rep 409: what it says - whose profile, and how to fix it on rep4rep.com",
			linkedSays.Contains("main's Steam profile is on another rep4rep account", StringComparison.Ordinal) && linkedSays.Contains("sign in through Steam", StringComparison.Ordinal), linkedSays);
		string linkedSrc = File.ReadAllText(Path.Combine(repoRoot, "addons", "rep4rep", "Commenter.cs")).Replace("\r\n", "\n");
		Check("rep4rep 409: said once per account (log and Telegram/Discord), then only looked for - and the tab shows it",
			linkedSrc.Contains("bool autoAdd = addon.Bool(Rep4RepAddon.SetAutoAdd) && !LinkedElsewhere;", StringComparison.Ordinal)
			&& linkedSrc.Contains("if (!_linkedSaid) {\n\t\t\t\t_linkedSaid = true;\n\t\t\t\taddon.Notify(Account, LinkedText());", StringComparison.Ordinal)
			&& File.ReadAllText(Path.Combine(repoRoot, "addons", "rep4rep", "Rep4RepAddon.cs")).Contains("c.On && c.LinkedElsewhere", StringComparison.Ordinal));

		// The add-on, loaded the way the app loads it: its settings, its commands, its tab - and with no key, the set-up page.
		File.Delete(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "plugins", "rep4rep.settings.json"));   // the moved 1.8.x key above - a fresh install here
		File.Delete(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "plugins", "rep4rep.json"));
		var aMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var aHost = (GamerFarm.Plugins.IPluginHost) Activator.CreateInstance(typeof(GamerFarm.Plugins.IPluginHost).Assembly.GetType("GamerFarm.Plugins.Host")!, [aMgr, "rep4rep"])!;
		var addon = new GamerFarm.Addons.Rep4Rep.Rep4RepAddon();
		await addon.OnLoadAsync(aHost, CancellationToken.None);
		var aCommands = (System.Collections.IDictionary) aHost.GetType().GetProperty("Commands", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(aHost)!;
		var aDeclared = (System.Collections.ICollection) aHost.GetType().GetProperty("Declared", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(aHost)!;
		object? aPage = aHost.GetType().GetProperty("Page", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(aHost);
		GamerFarm.Plugins.PluginPage setup = await addon.RenderAsync(null);
		string aStatus = await addon.CommandAsync(["status"]);
		Check("rep4rep add-on: loads against the plugin API - its settings, 'rep4rep' and 'r4r', its tab",
			(addon.Name == "rep4rep") && (addon.Version == typeof(GamerFarm.Addons.Rep4Rep.Rep4RepAddon).Assembly.GetName().Version!.ToString(3)) && aCommands.Contains("rep4rep") && aCommands.Contains("r4r") && (aDeclared.Count == 14) && (aPage != null), $"{aDeclared.Count} settings");
		Check("rep4rep add-on: no key yet - the tab shows how to set it up, 'rep4rep' says the key is missing",
			setup.Blocks.Any(static b => b.Url == "https://rep4rep.com/?r=reap") && aStatus.Contains("MISSING", StringComparison.Ordinal), aStatus);
		Check("rep4rep add-on: the block list's default is the one the setting shows", aHost.Setting("BlockList") == GamerFarm.Addons.Rep4Rep.BlockList.Default);
		await addon.OnUnloadAsync();
		await aMgr.DisposeAsync();

		// Live, once, when a throwaway rep4rep key is handed in (GAMERFARM_R4R_KEY_FILE): read-only calls only - never a
		// profile added, never a task claimed.
		if (Environment.GetEnvironmentVariable("GAMERFARM_R4R_KEY_FILE") is { Length: > 0 } liveKeyFile && File.Exists(liveKeyFile)) {
			using var live = new GamerFarm.Addons.Rep4Rep.Rep4RepApi { Token = File.ReadAllText(liveKeyFile).Trim() };
			var liveUser = await live.GetUserAsync();
			List<string> liveProfiles = await live.GetProfilesAsync();
			(string? liveId, bool liveDown) = await live.ResolveAsync(76561190000000001, false, CancellationToken.None);
			Check("rep4rep LIVE: the v1 API answers the key - a balance, the profile list, a lookup (read-only)",
				(liveUser is { Points: >= 0 }) && (live.UserAnswered == true) && !live.KeyRefused && (liveId == null) && !liveDown, $"{liveUser} / {liveProfiles.Count} profiles");
			using var liveBad = new GamerFarm.Addons.Rep4Rep.Rep4RepApi { Token = "gamerfarm-test-not-a-real-key" };
			var badUser = await liveBad.GetUserAsync();
			Check("rep4rep LIVE: a wrong key is a 401 - 'the key is invalid', not 'rep4rep is down'", (badUser == null) && liveBad.KeyInvalid);
		}
	} finally {
		GamerFarm.Config.Live.Global = wasLive;
		GamerFarm.Plugins.Comments.Forget();
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		TestTemp.Gone(tmpRoot);
	}
}
}
