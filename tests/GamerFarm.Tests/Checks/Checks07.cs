using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── earn anyway: games held whole are let go, 'dlc leave' / 'dlc undo', the old question gone ──────────────────────
internal static async Task Block120Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-dlcleave-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	string repoSrc = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string Src(string rel) => File.ReadAllText(Path.Combine(repoSrc, rel)).Replace("\r\n", "\n");
	List<(GamerFarm.Topic Topic, string Source, string Text)> published = [];
	void Heard(GamerFarm.Topic topic, string source, string text) {
		lock (published) {
			published.Add((topic, source, text));
		}
	}

	try {
		// What the pacer last concluded, as an older version saved it. 440 held whole (9 = DlcUnmapped) - let go now. 500
		// held whole but "carried on" back then - let go too, the old answer means nothing now. 730 held whole and left
		// paused - stays held. 22380 held for a DLC known exactly (7 = DlcOnly) - stays. 950 earning, with add-ons Steam
		// doesn't explain.
		File.WriteAllText(Path.Combine(tmpRoot, "config", "state", "cheevo-asker.json"), """
			[
			  { "App": 440, "Last": 9, "Total": 50, "Unlocked": 10, "Reachable": 12, "DlcHeld": 38, "Unmapped": true, "DlcOwned": [], "DlcKey": "", "DlcAsked": "" },
			  { "App": 500, "Last": 9, "Total": 50, "Unlocked": 10, "Unmapped": true, "DlcOwned": [], "DlcKey": "" },
			  { "App": 730, "Last": 9, "Total": 50, "Unlocked": 10, "Unmapped": true, "DlcOwned": [731], "DlcKey": "731" },
			  { "App": 22380, "Last": 7, "Total": 50, "Unlocked": 10, "DlcHeld": 5, "DlcOwned": [], "DlcKey": "" },
			  { "App": 950, "Last": 1, "Total": 50, "Unlocked": 10, "Unclear": true, "DlcOwned": [951], "DlcKey": "" }
			]
			""");

		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		var asker = new GamerFarm.Core.Bot("asker", new GamerFarm.Config.BotConfig {
			UnlockAchievements = true, AchievementDlcLeft = new() { [730] = "731" }
		});
		var pacer = new GamerFarm.Modules.AchievementPacer(asker);
		asker.AddModule(pacer);
		bots["asker"] = asker;
		GamerFarm.Core.GameNames.Learn(950, "Quiet Fields");

		// Reading the state is what lets them go: on the first start, not after a week.
		GamerFarm.Log.Published += Heard;
		bool unclear440 = pacer.IsUnclear(440);
		GamerFarm.Log.Published -= Heard;
		string State(uint app) => pacer.Snapshot().Single(r => r.App == app).State;
		Check("dlc legacy: games held whole are let go on the first start",
			(State(440) == "Unknown") && (State(500) == "Unknown") && !pacer.NothingLeft(440) && !pacer.NothingLeft(500),
			$"{State(440)} {State(500)}");
		Check("dlc legacy: a game left paused stays held, and one held for a DLC known exactly stays as it was",
			(State(730) == "DlcUnmapped") && pacer.NothingLeft(730) && (State(22380) == "DlcOnly") && (State(950) == "Earning"),
			$"{State(730)} {State(22380)} {State(950)}");
		Check("dlc legacy: what a released game could reach is worked out again, and it's remembered as having unclear add-ons",
			unclear440 && pacer.IsUnclear(950) && !pacer.IsUnclear(22380)
			&& (pacer.Progress(440) == (10, 50)) && (pacer.Snapshot().Single(static r => r.App == 440).DlcHeld == 0),
			$"{pacer.Progress(440)}");
		Check("dlc legacy: nothing is said to Discord or Telegram about it", published.Count == 0, string.Join(" | ", published.Select(static p => p.Text)));

		// The question is gone: no asking, no log line, no dashboard card.
		Check("dlc no question: the asking and its log line are gone",
			(typeof(GamerFarm.Modules.AchievementPacer).GetMethod("AskAboutHeldGames", BindingFlags.NonPublic | BindingFlags.Instance) == null)
			&& (typeof(GamerFarm.Modules.AchievementPacer).GetMethod("HeldWholeGames") == null)
			&& (typeof(GamerFarm.Commands).Assembly.GetType("GamerFarm.Core.DlcQuestions") == null)
			&& !Src("Modules/AchievementPacer.cs").Contains("Answer on the dashboard", StringComparison.Ordinal)
			&& !Src("Modules/AchievementPacer.cs").Contains("is paused for achievements", StringComparison.Ordinal)
			&& !Src("Modules/AchievementPacer.cs").Contains("Log.Publish(", StringComparison.Ordinal)
			&& !Src("Modules/AchievementPacer.cs").Contains("DlcAsked", StringComparison.Ordinal)
			&& !Src("wwwroot/lang/de.json").Contains("is paused for achievements - it has add-ons", StringComparison.Ordinal));

		// Leave one alone, by part of the name, any case: kept with the licences read for it, saved.
		string left = await Commands.RunAsync(mgr, "dlc leave asker team fortress");
		string onDisk = File.ReadAllText(Path.Combine(tmpRoot, "config", "asker.json"));
		Check("dlc leave: by name - kept on the account's list, saved, says how to undo it",
			left.Contains("Team Fortress 2 is left alone for achievements now", StringComparison.Ordinal) && left.Contains("'dlc undo asker Team Fortress 2'", StringComparison.Ordinal)
			&& (asker.Cfg.AchievementDlcLeft.GetValueOrDefault(440u) == "") && onDisk.Contains("\"440\": \"\"", StringComparison.Ordinal), left);
		Check("dlc leave: a left game counts as left alone everywhere - the write's re-check and the list for the dashboard",
			GamerFarm.Core.DlcChoices.LeftPaused(asker).Select(static a => a.App).SequenceEqual([440u, 730u])
			&& !new GamerFarm.Core.DlcAchievements.View { Map = new() { App = 440, Groups = [new() { App = 441 }] }, Trusted = true }.StillSo(asker));
		string notUnclear = await Commands.RunAsync(mgr, "dlc leave asker 22380");
		Check("dlc leave: only a game with add-ons Steam doesn't explain - not one known exactly, not any number",
			notUnclear.Contains("nothing to leave alone", StringComparison.Ordinal) && !asker.Cfg.AchievementDlcLeft.ContainsKey(22380u)
			&& !GamerFarm.Core.DlcChoices.Answerable(asker, 22380) && GamerFarm.Core.DlcChoices.Answerable(asker, 950) && GamerFarm.Core.DlcChoices.Answerable(asker, 730), notUnclear);

		// Undo, by appID: earns again, let go at once.
		string undone = await Commands.RunAsync(mgr, "dlc undo asker 730");
		Check("dlc undo: the game earns again (base game first) and is let go at once",
			undone.Contains("Counter-Strike 2 earns achievements again - the base game's first", StringComparison.Ordinal)
			&& !asker.Cfg.AchievementDlcLeft.ContainsKey(730u) && (State(730) == "Unknown"), undone);
		string nothing = await Commands.RunAsync(mgr, "dlc undo asker 22380");
		Check("dlc undo: nothing to take back says so", nothing.Contains("isn't left alone, so there's nothing to take back", StringComparison.Ordinal), nothing);

		// The old 'carry on' is gone: not a choice any more, so it changes nothing - 'dlc undo' takes back a 'dlc leave'.
		string carried = await Commands.RunAsync(mgr, "dlc carryon asker 440");
		bool stillLeft = asker.Cfg.AchievementDlcLeft.ContainsKey(440u);
		string undoLeft = await Commands.RunAsync(mgr, "dlc undo asker 440");
		Check("dlc carryon: gone - taken as an account name that isn't there, the game stays left alone; undo takes it back",
			carried.Contains("There's no account called 'carryon'", StringComparison.Ordinal) && stillLeft
			&& undoLeft.Contains("Team Fortress 2 earns achievements again", StringComparison.Ordinal) && !asker.Cfg.AchievementDlcLeft.ContainsKey(440u),
			carried + " / " + undoLeft);
		string tooShort = await Commands.RunAsync(mgr, "dlc leave asker e");
		string zero = await Commands.RunAsync(mgr, "dlc leave asker 0");
		Check("dlc find: one letter or a bare 0 doesn't pick a game", tooShort.Contains("Type more of the game's name", StringComparison.Ordinal)
			&& zero.Contains("Type more of the game's name", StringComparison.Ordinal), tooShort + " / " + zero);

		// Steam chat: looking is fine, choosing is for the owner.
		Check("dlc: leave and undo are refused from Steam chat, looking isn't",
			GamerFarm.Commands.SteamChatRefusesAnswer(mgr, "dlc leave asker 440") && GamerFarm.Commands.SteamChatRefusesAnswer(mgr, "dlcach leave asker 440")
			&& GamerFarm.Commands.SteamChatRefusesAnswer(mgr, "dlc UNDO asker 440") && !GamerFarm.Commands.SteamChatRefusesAnswer(mgr, "dlc asker")
			&& !GamerFarm.Commands.SteamChatRefusesAnswer(mgr, "dlc asker Team Fortress 2"));
		GamerFarm.Core.BotManager? realHost = GamerFarm.Commands.Host;
		GamerFarm.Commands.Host = mgr;
		string fromChat = await GamerFarm.Commands.RunAsync("dlc leave asker 950", "asker");
		GamerFarm.Commands.Host = realHost;
		Check("dlc: a Steam chat 'leave' isn't taken", fromChat.Contains("has to be done at the PC", StringComparison.Ordinal)
			&& !asker.Cfg.AchievementDlcLeft.ContainsKey(950u), fromChat);

		// Finding the game, the old name of the command, and its help.
		string unsure = await Commands.RunAsync(mgr, "dlc leave asker te");
		string noGame = await Commands.RunAsync(mgr, "dlc leave asker Half-Life 3");
		Check("dlc find: a name that fits several asks which; one that fits none says so",
			unsure.Contains("More than one game matches \"te\"", StringComparison.Ordinal) && noGame.Contains("has no game called \"Half-Life 3\"", StringComparison.Ordinal),
			unsure + " / " + noGame);
		string old = await Commands.RunAsync(mgr, "dlcach asker");
		string usage = await Commands.RunAsync(mgr, "dlcach");
		Check("dlc: 'dlcach' still works, and the bare command shows leave and undo - not carryon",
			old.Contains("asker isn't logged in", StringComparison.Ordinal) && usage.Contains("dlc leave <account> <game>", StringComparison.Ordinal)
			&& usage.Contains("dlc undo <account> <game>", StringComparison.Ordinal) && !usage.Contains("carryon", StringComparison.Ordinal), old + " / " + usage);
		GamerFarm.CommandDef dlcDef = GamerFarm.Commands.All.Single(static c => c.Name == "dlc");
		Check("dlc help: earns anyway, base game first; leave and undo; no question, no carryon",
			dlcDef.Args.Contains("leave|undo", StringComparison.Ordinal) && !dlcDef.Args.Contains("carryon", StringComparison.Ordinal)
			&& dlcDef.Help.Contains("it earns anyway: the base game's first", StringComparison.Ordinal) && !dlcDef.Help.Contains("carryon", StringComparison.Ordinal)
			&& !dlcDef.Help.Contains("you're asked", StringComparison.Ordinal), dlcDef.Help);
		string noAccount = await Commands.RunAsync(mgr, "dlc leave nobody 440");
		Check("dlc: a choice for an account that isn't there is refused", !noAccount.Contains("left alone for achievements", StringComparison.Ordinal), noAccount);

		// Two games of the same name: the hint gives the appID, which finds just the one. A game called "140" is found by
		// its name before the number is taken as an appID.
		BindingFlags libFlags = BindingFlags.NonPublic | BindingFlags.Instance;
		List<GamerFarm.Core.Library.Entry> twins = [new(90001, "Doom", 600, DateTime.MinValue, 0), new(90002, "DOOM", 60, DateTime.MinValue, 0), new(90003, "140", 60, DateTime.MinValue, 0)];
		typeof(GamerFarm.Core.Library).GetField("_games", libFlags)!.SetValue(asker.Library, twins);
		typeof(GamerFarm.Core.Library).GetField("_byApp", libFlags)!.SetValue(asker.Library, twins.ToDictionary(static e => e.AppId));
		GamerFarm.Core.GameNames.Learn(90001, "Doom");
		GamerFarm.Core.GameNames.Learn(90002, "DOOM");
		Check("dlc: the name to type is the appID when another game has the same name, the name otherwise",
			(GamerFarm.Core.DlcChoices.Typed(asker, 90001) == "90001") && (GamerFarm.Core.DlcChoices.Typed(asker, 440) == "Team Fortress 2")
			&& (GamerFarm.Core.DlcChoices.Find(asker, "90001").App == 90001),
			GamerFarm.Core.DlcChoices.Typed(asker, 90001));
		Check("dlc find: a game called \"140\" by its name, not as appID 140", GamerFarm.Core.DlcChoices.Find(asker, "140").App == 90003);
		Check("dlc: the pacer's state is written in order - the copy and the write under one lock, the dashboard's save and the tick's can't swap",
			Src("Modules/AchievementPacer.cs").Contains("\tprivate void Save() {\n\t\tlock (_saveGate) {\n\t\t\tSaveInOrder();", StringComparison.Ordinal));

		// What 'dlc <account> <game>' says, by the sentences it is made of.
		string cmd = Src("Commands.cs");
		Check("dlc wording: a game that earns anyway says so, base game first, names the add-ons it won't touch, and how to leave it alone",
			cmd.Contains("It earns them anyway - the base game's first, and the {1} it can't place after those, in case some come with that DLC.", StringComparison.Ordinal)
			&& cmd.Contains("\"It never touches the achievements of {0}, which it doesn't own.\"", StringComparison.Ordinal)
			&& cmd.Contains("\"To have {1} left alone instead: 'dlc leave {0} {2}'.\"", StringComparison.Ordinal)
			&& cmd.Contains("earns them anyway, base game first; {0} from DLC it doesn't own left alone", StringComparison.Ordinal));
		Check("dlc wording: no 'add to list' or 'carry on' advice any more; a game left alone says how to undo it",
			!cmd.Contains("VouchHint", StringComparison.Ordinal) && !cmd.Contains("dlc carryon {0}", StringComparison.Ordinal)
			&& !cmd.Contains("Trusted: you said", StringComparison.Ordinal) && !cmd.Contains("you said carry on", StringComparison.Ordinal)
			&& cmd.Contains("lines.Add(\"  \" + LeftHint(bot, app));", StringComparison.Ordinal)
			&& cmd.Contains("(dlc.Trusted ? \"\" : \" \" + LeftHint(bot, appId))", StringComparison.Ordinal));
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}

	// The dashboard: no question card any more - the games left alone, each with its undo, and one endpoint.
	string js = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot", "app.js")).Replace("\r\n", "\n");
	string web = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Web", "WebHost.cs")).Replace("\r\n", "\n");
	string css = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot", "style.css"));
	Check("dlc dashboard: the question card and its buttons are gone",
		!js.Contains("dlcAsks", StringComparison.Ordinal) && !js.Contains("dlccarryon", StringComparison.Ordinal) && !js.Contains("dlcleave", StringComparison.Ordinal)
		&& !js.Contains("I own what matters", StringComparison.Ordinal) && !js.Contains("pacerAsks", StringComparison.Ordinal) && !js.Contains("DlcQuestions", StringComparison.Ordinal)
		&& !css.Contains(".dlcask", StringComparison.Ordinal));
	Check("dlc dashboard: a game left alone is listed with its undo, escaped",
		js.Contains("case 'dlcundo': answerDlc(name, el.dataset.app, 'undo'); break;", StringComparison.Ordinal)
		&& js.Contains("${esc(t('Left alone for achievements:'))} ${pacerLeft.map(link).join(' · ')}", StringComparison.Ordinal)
		&& js.Contains("${pacerFor === settingsTarget ? dlcAnswered(settingsTarget) : ''}", StringComparison.Ordinal));
	Check("dlc dashboard: the endpoint checks the sign-in first; the status has no questions, the achievements the games left alone",
		web.Contains("app.MapPost(\"/api/bots/{name}/achievements/dlc\", async (HttpContext ctx, string name) => {\n\t\t\tif (!Authorised(ctx)) {", StringComparison.Ordinal)
		&& !web.Contains("DlcQuestions", StringComparison.Ordinal) && !web.Contains("DlcCarriedOn", StringComparison.Ordinal)
		&& web.Contains("DlcLeft = bot == null ? [] : DlcChoices.LeftPaused(bot),", StringComparison.Ordinal));
}

// ── a game held on a wrong DLC map comes back by itself: Portal, held whole for Portal with RTX ─────────────────
internal static async Task Block121Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-dlcfree-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	var maps = (Dictionary<uint, GamerFarm.Core.DlcAchievements.Map>) typeof(GamerFarm.Core.DlcAchievements)
		.GetField("Maps", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
	GamerFarm.Core.Bot? bot = null;

	try {
		// Portal as the old rules mapped it: all 15 "from" Portal with RTX, which the account doesn't own. 6 unlocked, the
		// other 9 held - the pacer called it done for DLC, and the hunt dropped it ("done with Portal's achievements").
		List<GamerFarm.Core.DlcAchievements.Entry> portal = [.. Enumerable.Range(0, 15).Select(static i => new GamerFarm.Core.DlcAchievements.Entry($"PORTAL_{i}", $"Achievement {i}", "Do a thing.", false))];
		List<string> keys = [.. portal.Select(static e => e.Name.ToLowerInvariant())];
		GamerFarm.Core.DlcAchievements.Map old = new() {
			App = 400, BuiltAt = DateTime.UtcNow.AddDays(-1), Rule = 6, DlcCount = 2, OnStore = 2, StoreSays = true, SchemaCount = 15, Names = keys, Dlc = [323170, 2012840],
			Groups = [new() { App = 2012840, Ids = [2012840], Name = "Portal with RTX", Total = 15, Located = 15, Exact = true }],
			Owners = keys.ToDictionary(static k => k, static _ => new List<uint> { 2012840 }), Sure = keys.ToDictionary(static k => k, static _ => new List<uint> { 2012840 })
		};
		long oldStamp = GamerFarm.Core.DlcAchievements.Stamp(old);
		long oldKey = GamerFarm.Core.DlcAchievements.HoldKey(old, new HashSet<uint>(), new HashSet<uint>());
		File.WriteAllText(Path.Combine(tmpRoot, "config", "state", "cheevo-freed.json"), $$"""
			[
			  { "App": 400, "Last": 7, "Total": 15, "Unlocked": 6, "Reachable": 6, "DlcHeld": 9, "DlcOwned": [], "DlcKey": "", "Licences": 77, "MapStamp": {{oldStamp}}, "HoldKey": {{oldKey}} },
			  { "App": 620, "Last": 1, "Total": 51, "Unlocked": 3 }
			]
			""");

		bot = new GamerFarm.Core.Bot("freed", new GamerFarm.Config.BotConfig {
			UnlockAchievements = true, AchievementBoost = 1, AchievementBoostGames = [400, 620], BoostSwitchFromPct = 100, BoostSwitchToPct = 100
		});
		var pacer = new GamerFarm.Modules.AchievementPacer(bot);
		var hunt = new GamerFarm.Modules.AchievementBoost(bot);
		bot.AddModule(pacer);
		bot.AddModule(hunt);
		GamerFarm.Core.DlcAchievements.Current(400);   // read the (empty) saved maps first, so they can't land on top
		maps[400] = old;
		_ = pacer.IsUnclear(400);                      // reads the saved state
		MethodInfo targets = typeof(GamerFarm.Modules.AchievementBoost).GetMethod("Targets", BindingFlags.NonPublic | BindingFlags.Instance)!;
		MethodInfo nextTarget = typeof(GamerFarm.Modules.AchievementBoost).GetMethod("NextTarget", BindingFlags.NonPublic | BindingFlags.Instance)!;
		List<uint> Targets() => (List<uint>) targets.Invoke(hunt, [])!;
		Check("dlc freed: held whole on the old map, Portal is 'nothing left' and out of the hunt",
			pacer.NothingLeft(400) && !Targets().Contains(400) && Targets().Contains(620), string.Join(",", Targets()));

		// The new rules build it again: Portal with RTX is a game, not a DLC - nothing in Portal is held.
		GamerFarm.Core.DlcAchievements.Map rebuilt = GamerFarm.Core.DlcAchievements.Assemble(400, "Portal", portal, GamerFarm.Core.DlcAchievements.Merge(400, [
			new(323170, 323170, "Portal Soundtrack", 0, [], Type: "music"),
			new(2012840, 2012840, "Portal with RTX", 15, [.. portal.Take(10).Select(static e => e.Display)], Type: "game")], "Portal"), 2, 2, DateTime.UtcNow);
		rebuilt.Dlc = [323170, 2012840];
		maps[400] = rebuilt;

		// The minute's look at held games - the account's licences read, unchanged.
		Type botType = typeof(GamerFarm.Core.Bot);
		botType.GetField("_licenseStamp", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(bot, 77L);
		botType.GetField("_appOwnedSince", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(bot,
			new Dictionary<uint, GamerFarm.Core.AppOwnership> { [400] = new(DateTime.UtcNow.AddYears(-5), true, true, Permanent: true) });
		await (Task) typeof(GamerFarm.Modules.AchievementPacer).GetMethod("RecheckLicencesAsync", BindingFlags.NonPublic | BindingFlags.Instance)!
			.Invoke(pacer, [CancellationToken.None])!;
		string state = pacer.Snapshot().Single(static r => r.App == 400).State;
		Check("dlc freed: once the map is built again, Portal is looked at again by itself - no longer 'nothing left', and not 6 of 6",
			(state == "Unknown") && !pacer.NothingLeft(400) && (pacer.Progress(400) == (6, 15)), $"{state} {pacer.Progress(400)}");
		List<uint> picks = [(uint) nextTarget.Invoke(hunt, [Targets()])!, (uint) nextTarget.Invoke(hunt, [Targets()])!];
		Check("dlc freed: and it's back in the hunt - in its turn with the other game again",
			Targets().Contains(400) && picks.Contains(400u) && picks.Contains(620u), string.Join(",", picks));
	} finally {
		maps.Remove(400);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		if (bot != null) {
			await bot.DisposeAsync();
		}

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── achievement bursts: only common ones come a few minutes apart (AchievementBurstMinPct) ─────────────────────────
// reap saw three achievements that ~1% of players have pop within eight minutes. A burst now only starts, and only goes
// on, while the next pick is common enough; a rare one ends it and gets the full wait - in normal play and a grind.
internal static void Block122() {
	const BindingFlags SP = BindingFlags.Static | BindingFlags.NonPublic;
	string pacerSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "AchievementPacer.cs")).Replace("\r\n", "\n");
	Type pacerType = typeof(GamerFarm.Modules.AchievementPacer);
	MethodInfo mayBurst = pacerType.GetMethod("MayBurst", SP)!;
	MethodInfo nextMayBurst = pacerType.GetMethod("NextMayBurst", SP)!;
	MethodInfo nextPick = pacerType.GetMethod("NextPick", SP)!;
	GamerFarm.Core.Achievement Ach(string name, double? percent) =>
		new() { Name = name, Display = name, StatId = 1, Bit = 0, Unlocked = false, Protected = false, GlobalPercent = percent };
	bool May(GamerFarm.Core.Achievement a, int atPct) => (bool) mayBurst.Invoke(null, [a, atPct])!;
	Func<GamerFarm.Core.Achievement, bool> noLater = static _ => false;
	bool NextMay(List<GamerFarm.Core.Achievement> eligible, GamerFarm.Core.Achievement pick, int atPct) => (bool) nextMayBurst.Invoke(null, [eligible, pick, noLater, atPct])!;
	GamerFarm.Core.Achievement Pick(List<GamerFarm.Core.Achievement> eligible, bool wobble) => (GamerFarm.Core.Achievement) nextPick.Invoke(null, [eligible, noLater, wobble, null])!;

	GamerFarm.Core.Achievement[] range = [Ach("R08", 0.8), Ach("R99", 9.9), Ach("C10", 10), Ach("C50", 50), Ach("C100", 100), Ach("NONE", null)];
	string Bursting(int atPct) => string.Join(",", range.Where(a => May(a, atPct)).Select(static a => a.Name));
	Check("bursts: default 10% - 10% and up may burst; 9.9%, 0.8% and one with no figure never do", Bursting(10) == "C10,C50,C100", Bursting(10));
	Check("bursts: 0 lets any achievement burst, one with no figure too", Bursting(0) == "R08,R99,C10,C50,C100,NONE", Bursting(0));
	Check("bursts: 50 - only half the players or more", Bursting(50) == "C50,C100", Bursting(50));
	Check("bursts: 100 - no bursts at all, not even an achievement everybody has", Bursting(100).Length == 0, Bursting(100));

	var first = Ach("FIRST", 70);
	Check("bursts: a rare next one (1.2%) never starts or carries on a burst at 10%; a common one (40%) may",
		!NextMay([first, Ach("RARE", 1.2)], first, 10) && NextMay([first, Ach("COMMON", 40)], first, 10)
		&& !NextMay([first, Ach("COMMON", 40), Ach("RARE", 1.2)], first, 50) && NextMay([first, Ach("COMMON", 40), Ach("RARE", 1.2)], first, 10));
	Check("bursts: the wobble counts too - 11% with 9.5% just behind (the next look might take either) doesn't burst at 10%",
		!NextMay([first, Ach("A11", 11), Ach("B95", 9.5)], first, 10) && NextMay([first, Ach("A40", 40), Ach("B38", 38)], first, 10));
	Check("bursts: at 100 nothing bursts; at 0 even a rare next one may; with nothing else open there's nothing to burst with",
		!NextMay([first, Ach("C90", 90)], first, 100) && NextMay([first, Ach("RARE", 0.5)], first, 0) && !NextMay([first], first, 0));

	// A whole game, unlocked in the pacer's order: whenever a quick one would be allowed after an unlock, it is common.
	List<GamerFarm.Core.Achievement> game = [Ach("G1", 81), Ach("G2", 64), Ach("G3", 52), Ach("G4", 33), Ach("G5", 21), Ach("G6", 12), Ach("G7", 10.5),
		Ach("G8", 9.7), Ach("G9", 4.1), Ach("G10", 1.3), Ach("G11", 1.1), Ach("G12", 0.9)];
	foreach (int atPct in new[] { 0, 10, 50, 100 }) {
		List<GamerFarm.Core.Achievement> stillOpen = [.. game];
		List<string> quickAfter = [];
		bool rareQuick = false;

		while (stillOpen.Count > 0) {
			var picked = Pick(stillOpen, false);
			bool burst = NextMay(stillOpen, picked, atPct);
			stillOpen.Remove(picked);

			if (burst) {
				// Either pick the next look could make comes quickly: both must be common enough.
				var next = Pick(stillOpen, false);
				var wobbled = Pick(stillOpen, true);
				quickAfter.Add(next.Name);
				rareQuick |= !May(next, atPct) || !May(wobbled, atPct) || ((atPct > 0) && ((next.GlobalPercent ?? 0) < atPct));
			}
		}

		string expect = atPct switch {
			0 => "G2,G3,G4,G5,G6,G7,G8,G9,G10,G11,G12",
			10 => "G2,G3,G4,G5,G6",
			50 => "G2,G3",
			_ => ""
		};
		Check($"bursts: a 12-achievement game at {atPct}% - a rare one never comes a few minutes after another; only these may", !rareQuick && (string.Join(",", quickAfter) == expect),
			string.Join(",", quickAfter));
	}

	// The pacer goes by it after every unlock - normal play and a grind alike - and stops a burst on a rare pick.
	int unlockAt = pacerSrc.IndexOf("int nowUnlocked = already + 1;", StringComparison.Ordinal);
	string gapSrc = unlockAt < 0 ? "" : pacerSrc[unlockAt..pacerSrc.IndexOf("g.NextAllow = DateTime.UtcNow.AddMinutes(Paced(gap));", unlockAt, StringComparison.Ordinal)];
	Check("bursts: after every unlock, normal or grind, a burst starts or carries on only when the next may burst; else the full wait",
		gapSrc.Contains("bool burstNext = copyOrder != null ? FriendOrder.NextMayBurst(eligible, pick, copyOrder, later, burstMin) : NextMayBurst(eligible, pick, later, burstMin);", StringComparison.Ordinal)
		&& gapSrc.Contains("int burstChance = grind ? 25 : onboarding ? 45 : 12;", StringComparison.Ordinal)
		&& gapSrc.Contains("(quick, g.BurstLeft) = NextBurst(burstNext, copied, g.BurstLeft, burstChance, _rng);", StringComparison.Ordinal)
		// 2.3.1: a friend's cluster only allows a burst - the same count down and the same chance roll, friend or not
		&& pacerSrc.Contains("bool may = burstNext && (copied is not { } step || step.Cluster);", StringComparison.Ordinal)
		&& pacerSrc.Contains("if (may && (burstLeft > 0)) {\n\t\t\treturn (true, burstLeft - 1);", StringComparison.Ordinal)
		&& pacerSrc.Contains("if (may && (rng.Next(100) < burstChance)) {\n\t\t\treturn (true, rng.Next(1, 3));", StringComparison.Ordinal)
		&& !gapSrc.Contains("BurstLeft = quick ? 1 : 0", StringComparison.Ordinal)
		&& gapSrc.Contains("gap = quick ? _rng.Next(1, 5) : copied is { } friendStep ? friendStep.Minutes : FullGap(grind, onboarding, prof);", StringComparison.Ordinal)
		&& (System.Text.RegularExpressions.Regex.Matches(gapSrc, @"_rng\.Next\(1, 5\)").Count == 1) && !gapSrc.Contains("if (grind) {", StringComparison.Ordinal));
	Check("bursts: a rare pick in a burst (it changed since the last look, or a restart) isn't unlocked - the burst ends and it waits the full time",
		pacerSrc.Contains("if (((g.BurstLeft > 0) || g.Quick) && !MayBurst(pick, burstMin)) {", StringComparison.Ordinal)
		&& pacerSrc.Contains("g.NextAllow = g.PacedFrom.AddMinutes(Paced(FullGap(grind, onboarding, prof)));", StringComparison.Ordinal)
		&& pacerSrc.Contains("int burstMin = Bot.Cfg.AchievementBurstMinPct;", StringComparison.Ordinal)
		&& pacerSrc.Contains("Quick = s.Quick,", StringComparison.Ordinal) && pacerSrc.Contains("Quick = kv.Value.Quick,", StringComparison.Ordinal));
	Check("bursts: the metas keep their own rule - straight after the last one they wait on, no burst and no slot of their own",
		pacerSrc.Contains("List<Achievement> follow = ReadyMetas(sorted.Candidates, set.All, new HashSet<string>([pick.Name], StringComparer.Ordinal));", StringComparison.Ordinal)
		&& pacerSrc.Contains("if ((follow.Count > 0) && (nowUnlocked + follow.Count <= ceilingCount)) {", StringComparison.Ordinal)
		&& (pacerSrc[pacerSrc.IndexOf("private async Task<int> UnlockMetasAsync(", StringComparison.Ordinal)..].Split("\n\t}\n")[0] is string metaBody)
		&& !metaBody.Contains("MayBurst", StringComparison.Ordinal) && !metaBody.Contains("Quick", StringComparison.Ordinal) && !metaBody.Contains("BurstLeft", StringComparison.Ordinal));

	// The setting: per account, Achievements, behind Show advanced, 0-100, 10 by default.
	var burstDef = GamerFarm.Config.Settings.FindBot("AchievementBurstMinPct");
	var burstCfg = new GamerFarm.Config.BotConfig();
	Check("bursts: a per-account setting under Achievements, behind Show advanced, 0 to 100, 10 by default",
		burstDef is { Section: GamerFarm.Config.Settings.SecAchievements, Advanced: true, Kind: GamerFarm.Config.SettingKind.Int, Min: 0.0, Max: 100.0, Label: "Quick bursts only for achievements held by at least" }
		&& (GamerFarm.Config.Settings.UnitOf(burstDef) == "%")
		&& (burstCfg.AchievementBurstMinPct == 10) && (GamerFarm.Config.Settings.Apply(burstCfg, burstDef!, "0") == null) && (burstCfg.AchievementBurstMinPct == 0)
		&& (GamerFarm.Config.Settings.Apply(burstCfg, burstDef!, "100") == null) && (burstCfg.AchievementBurstMinPct == 100)
		&& (GamerFarm.Config.Settings.Apply(burstCfg, burstDef!, "101") != null) && (burstCfg.AchievementBurstMinPct == 100));
	Check("bursts: the docs say so", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "settings.md"))
		.Contains("*Quick bursts only for achievements held by at least* (10%", StringComparison.Ordinal));
}

// ── old settings files: 1.6.4's and 1.6.5's, as they wrote them, load with every choice kept ─────────────────────────
// 1.6.4 had the old keys only (Update by itself, the three free-game switches, the booster text, the three refund settings,
// "carry on"); 1.6.5 to 1.6.9 wrote the new keys with a copy of the old ones beside them for the version before. Both load
// here into the same choices, and the next save writes only the new keys.
internal static void Block123() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-oldcfg-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		string cfgDir = GamerFarm.Config.ConfigStore.ConfigDir;
		string OnDisk(string name) => File.ReadAllText(Path.Combine(cfgDir, name + ".json"));
		string[] retired = ["\"AutoUpdate\"", "\"ClaimFreeGames\"", "\"ClaimFreeDlc\"", "\"ClaimFreeDlcBase\"", "\"BoosterGames\"",
			"\"ProtectGiftedGames\"", "\"RefundHoldDays\"", "\"HoldNewFamilyGames\"", "\"AchievementDlcTrusted\"", "\"DiscordShowNames\"",
			"\"FarmOnlyWhileAsleep\"", "\"MainGameSharePct\""];
		bool NoneRetired(string text) => !retired.Any(k => text.Contains(k, StringComparison.Ordinal));

		// ── 1.6.4 ──
		File.WriteAllText(Path.Combine(cfgDir, "old164.json"), """
			{
			  "Enabled": true,
			  "SteamLogin": "old164login",
			  "SkipRefundableGames": true,
			  "ProtectGiftedGames": false,
			  "RefundHoldDays": 30,
			  "HoldNewFamilyGames": false,
			  "FarmCardsWhen": 0,
			  "FarmOnlyWhileAsleep": true,
			  "AchievementNeverGames": [570],
			  "AchievementDlcTrusted": [500],
			  "ClaimFreeGames": true,
			  "ClaimFreeDlc": true,
			  "ClaimFreeDlcBase": false,
			  "CraftBadges": true,
			  "BoosterGames": "730, 440",
			  "BoosterGems": 1,
			  "LegitMode": true,
			  "GameWeights": "730, 440, 550",
			  "MainGameSharePct": 80,
			  "IdleGames": [730, 440, 550],
			  "OfflineIdleAtNight": true,
			  "OfflineIdleGames": [],
			  "AchievementPace": 2
			}
			""");
		File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, """
			{
			  "DiscordShowNames": false,
			  "DiscordSecondLine": 2,
			  "CheckForUpdates": true,
			  "AutoUpdate": 1,
			  "UpdateWhenAsked": 1,
			  "AutoUpdateFromHour": 4,
			  "AutoUpdateUntilHour": 7
			}
			""");
		var b164 = GamerFarm.Config.ConfigStore.LoadBot("old164")!;
		var b164Again = GamerFarm.Config.ConfigStore.LoadBot("old164")!;
		var g164 = GamerFarm.Config.ConfigStore.LoadGlobal();
		var g164Again = GamerFarm.Config.ConfigStore.LoadGlobal();
		bool Same164(GamerFarm.Config.BotConfig b) =>
			(b.ClaimFree == GamerFarm.Modules.FreeClaims.GamesAndDlc) && b.BoosterPackGames.SequenceEqual<uint>([730, 440]) && (b.BoosterGems == 1) && b.CraftBadges
			&& b.SkipRefundableGames && (b.FarmCardsWhen == GamerFarm.Modules.FarmWhen.Night) && !b.FarmOnlyWhileAsleep && b.AchievementNeverGames.SequenceEqual<uint>([570])
			&& (b.AchievementDlcLeft.Count == 0) && b.LegitMode && (b.GameWeights == "730:80, 440:10, 550:10") && b.IdleGames.SequenceEqual<uint>([730, 440, 550])
			&& !b.OfflineIdleAtNight && (b.AchievementPace == 2) && b.Enabled && (b.SteamLogin == "old164login");
		Check("old config 1.6.4: every choice kept - free games and DLC, booster list, refunds on, cards at night, human mode with its shares, pace",
			Same164(b164) && Same164(b164Again), $"ClaimFree {b164.ClaimFree}, boosters {string.Join(",", b164.BoosterPackGames)}, weights {b164.GameWeights}, cards {b164.FarmCardsWhen}");
		Check("old config 1.6.4: updates at night and a click still waits, the hours kept",
			(g164.UpdateMode == GamerFarm.Core.UpdateModes.AtNight) && g164.UpdateClickWaits && (g164.AutoUpdateFromHour == 4) && (g164.AutoUpdateUntilHour == 7)
			&& (g164Again.UpdateMode == g164.UpdateMode) && (g164Again.UpdateClickWaits == g164.UpdateClickWaits),
			$"{g164.UpdateMode} {g164.UpdateClickWaits}");
		Check("old config 1.6.4: saved back with only today's keys - none of the old ones written again",
			NoneRetired(OnDisk("old164")) && NoneRetired(File.ReadAllText(GamerFarm.Config.ConfigStore.GlobalPath)) && OnDisk("old164").Contains("\"ClaimFree\": 2", StringComparison.Ordinal)
			&& File.ReadAllText(GamerFarm.Config.ConfigStore.GlobalPath).Contains("\"UpdateMode\": 2", StringComparison.Ordinal),
			OnDisk("old164"));

		// ── 1.6.5 (and up to 1.6.9): the new keys, each with the copy for the version before beside it ──
		File.WriteAllText(Path.Combine(cfgDir, "old165.json"), """
			{
			  "Enabled": true,
			  "SteamLogin": "old165login",
			  "SkipRefundableGames": false,
			  "ProtectGiftedGames": false,
			  "RefundHoldDays": 21,
			  "FarmCardsWhen": 2,
			  "CardSittingsPct": 55,
			  "FarmOnlyWhileAsleep": false,
			  "AchievementDlcTrusted": [500, 440],
			  "AchievementDlcLeft": { "440": "441" },
			  "ClaimFree": 1,
			  "ClaimFreeGames": true,
			  "BoosterPackGames": [730, 440],
			  "BoosterGames": "730, 440",
			  "LegitMode": true,
			  "GameWeights": "730:70, 440:30",
			  "MainGameSharePct": 0,
			  "OfflineIdleAtNight": true,
			  "OfflineIdleTopGames": 2,
			  "OfflineIdleGames": []
			}
			""");
		File.WriteAllText(Path.Combine(cfgDir, "old165off.json"), """
			{ "SteamLogin": "old165off", "ClaimFree": 0, "ClaimFreeGames": false, "BoosterPackGames": [], "OfflineIdleAtNight": false, "OfflineIdleTopGames": 1 }
			""");
		File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, """
			{
			  "DiscordShowNames": true,
			  "DiscordSecondLine": 1,
			  "AutoUpdate": 0,
			  "UpdateWhenAsked": 1,
			  "UpdateMode": 0
			}
			""");
		var b165 = GamerFarm.Config.ConfigStore.LoadBot("old165")!;
		var b165Again = GamerFarm.Config.ConfigStore.LoadBot("old165")!;
		var b165Off = GamerFarm.Config.ConfigStore.LoadBot("old165off")!;
		var g165 = GamerFarm.Config.ConfigStore.LoadGlobal();
		bool Same165(GamerFarm.Config.BotConfig b) =>
			(b.ClaimFree == GamerFarm.Modules.FreeClaims.Games) && b.BoosterPackGames.SequenceEqual<uint>([730, 440]) && !b.SkipRefundableGames
			&& (b.FarmCardsWhen == 2) && (b.CardSittingsPct == 55) && (b.AchievementDlcLeft.GetValueOrDefault(440u) == "441") && (b.AchievementDlcLeft.Count == 1)
			&& b.LegitMode && (b.GameWeights == "730:70, 440:30") && b.OfflineIdleAtNight && (b.OfflineIdleTopGames == 2);
		Check("old config 1.6.5: every choice kept - the new keys win, the copies beside them read as nothing; overnight banking stays on",
			Same165(b165) && Same165(b165Again), $"ClaimFree {b165.ClaimFree}, boosters {string.Join(",", b165.BoosterPackGames)}, left {b165.AchievementDlcLeft.Count}, night {b165.OfflineIdleAtNight}");
		Check("old config 1.6.5: off stays off - no free games, no boosters, no overnight banking",
			(b165Off.ClaimFree == GamerFarm.Modules.FreeClaims.Off) && (b165Off.BoosterPackGames.Count == 0) && !b165Off.OfflineIdleAtNight);
		Check("old config 1.6.5: once everyone's asleep kept (a click waits), the old AutoUpdate copy ignored",
			(g165.UpdateMode == GamerFarm.Core.UpdateModes.JustTellMe) && g165.UpdateClickWaits,
			$"{g165.UpdateMode} {g165.UpdateClickWaits}");
		GamerFarm.Config.ConfigStore.SaveBot("old165", b165);
		GamerFarm.Config.ConfigStore.SaveGlobal(g165);
		Check("old config 1.6.5: saved back with only today's keys",
			NoneRetired(OnDisk("old165")) && NoneRetired(File.ReadAllText(GamerFarm.Config.ConfigStore.GlobalPath))
			&& Same165(GamerFarm.Config.ConfigStore.LoadBot("old165")!) && (GamerFarm.Config.ConfigStore.LoadGlobal().UpdateMode == GamerFarm.Core.UpdateModes.JustTellMe),
			OnDisk("old165"));
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── simpler settings: one switch for refunds ──────────────────────────────────────────────────────────────
internal static void Block124() {
	var protect = GamerFarm.Config.Settings.FindBot("SkipRefundableGames");
	Check("refunds: one visible switch, \"Protect refunds\", under What it plays, on every kind of account",
		protect is { Label: "Protect refunds", Advanced: false, Mode: "any", Kind: GamerFarm.Config.SettingKind.Bool } && (protect.Section == GamerFarm.Config.Settings.SecPlaying));
	Check("refunds: gifted games, family games and the day count aren't settings any more",
		new[] { "ProtectGiftedGames", "RefundHoldDays", "HoldNewFamilyGames" }.All(static n => GamerFarm.Config.Settings.Find(n) == null));
	Check("refunds: Steam's own 14 days, and gifted games count", (GamerFarm.Core.RefundGuard.HoldDays == 14)
		&& new GamerFarm.Core.AppOwnership(DateTime.UtcNow, false, true, Gift: true).Refundable && !new GamerFarm.Core.AppOwnership(DateTime.UtcNow, false, true).Refundable);
	Check("refunds: on for a new account (1.8.2) - an account from before keeps what it had", new GamerFarm.Config.BotConfig().SkipRefundableGames);
	Check("refunds: the tooltips no longer say refundable games are skipped regardless",
		new[] { "IdleWholeLibrary", "NewGamesFirst", "JoinFriends" }.All(static n => GamerFarm.Config.Settings.FindBot(n)!.Tooltip.Contains("\"Protect refunds\"", StringComparison.Ordinal)));

	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-simple-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		string Write(string name, string json) { File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, name + ".json"), json); return name; }
		string OnDisk(string name) => File.ReadAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, name + ".json"));

		// An account that had it all on, gifted games off and a 30-day hold: protection stays on (that's the choice that
		// matters), and the folded-in keys are gone from the file once it's saved.
		var on = GamerFarm.Config.ConfigStore.LoadBot(Write("refund-on", "{\"SkipRefundableGames\":true,\"ProtectGiftedGames\":false,\"RefundHoldDays\":30,\"HoldNewFamilyGames\":false}"))!;
		GamerFarm.Config.ConfigStore.SaveBot("refund-on", on);
		var off = GamerFarm.Config.ConfigStore.LoadBot(Write("refund-off", "{\"SkipRefundableGames\":false,\"ProtectGiftedGames\":true}"))!;
		Check("refunds migration: an old file keeps its switch as it was, on or off", on.SkipRefundableGames && !off.SkipRefundableGames);
		Check("refunds migration: the folded-in keys are read by nothing, and gone from the file at its next save",
			!OnDisk("refund-on").Contains("ProtectGiftedGames", StringComparison.Ordinal) && !OnDisk("refund-on").Contains("RefundHoldDays", StringComparison.Ordinal)
			&& !OnDisk("refund-on").Contains("HoldNewFamilyGames", StringComparison.Ordinal) && OnDisk("refund-on").Contains("\"SkipRefundableGames\": true", StringComparison.Ordinal)
			&& new[] { "ProtectGiftedGames", "RefundHoldDays", "HoldNewFamilyGames" }.All(static n => typeof(GamerFarm.Config.BotConfig).GetProperty(n) == null));
		GamerFarm.Config.ConfigStore.SaveBot("refund-new", new GamerFarm.Config.BotConfig { SkipRefundableGames = true });
		Check("refunds: a new account's file doesn't get them",
			!OnDisk("refund-new").Contains("ProtectGiftedGames", StringComparison.Ordinal) && !OnDisk("refund-new").Contains("RefundHoldDays", StringComparison.Ordinal)
			&& !OnDisk("refund-new").Contains("HoldNewFamilyGames", StringComparison.Ordinal));
		// Free games: three chained switches became one choice - off, games, games and DLC.
		var claim = GamerFarm.Config.Settings.FindBot("ClaimFree");
		Check("free games: one choice, off / games / games and DLC, off by default",
			claim is { Kind: GamerFarm.Config.SettingKind.Choice, Advanced: false } && (GamerFarm.Config.Settings.ParseChoices(claim).Count == 3)
			&& (new GamerFarm.Config.BotConfig().ClaimFree == GamerFarm.Modules.FreeClaims.Off)
			&& new[] { "ClaimFreeGames", "ClaimFreeDlc", "ClaimFreeDlcBase" }.All(static n => GamerFarm.Config.Settings.Find(n) == null));
		var typed = new GamerFarm.Config.BotConfig();
		Check("free games: typed by name at the console", (GamerFarm.Config.Settings.Apply(typed, claim!, "games and DLC") == null) && (typed.ClaimFree == 2)
			&& (GamerFarm.Config.Settings.Apply(typed, claim!, "games") == null) && (typed.ClaimFree == 1));
		int Claimed(string name, string json) => GamerFarm.Config.ConfigStore.LoadBot(Write(name, json))!.ClaimFree;
		Check("free games migration: games on -> games", Claimed("free-games", "{\"ClaimFreeGames\":true}") == GamerFarm.Modules.FreeClaims.Games);
		Check("free games migration: games and DLC on (its game switch off or on) -> games and DLC",
			(Claimed("free-dlc", "{\"ClaimFreeGames\":true,\"ClaimFreeDlc\":true,\"ClaimFreeDlcBase\":false}") == GamerFarm.Modules.FreeClaims.GamesAndDlc)
			&& (Claimed("free-dlc2", "{\"ClaimFreeGames\":true,\"ClaimFreeDlc\":true}") == GamerFarm.Modules.FreeClaims.GamesAndDlc));
		Check("free games migration: DLC on without games did nothing, so stays off; nothing set stays off",
			(Claimed("free-onlydlc", "{\"ClaimFreeDlc\":true}") == GamerFarm.Modules.FreeClaims.Off) && (Claimed("free-none", "{\"Enabled\":true}") == GamerFarm.Modules.FreeClaims.Off));
		Check("free games migration: written back as the one choice only - the old switches gone from the file",
			OnDisk("free-dlc").Contains("\"ClaimFree\": 2", StringComparison.Ordinal) && !OnDisk("free-dlc").Contains("\"ClaimFreeGames\"", StringComparison.Ordinal)
			&& !OnDisk("free-dlc").Contains("\"ClaimFreeDlc", StringComparison.Ordinal));
		Check("free games: games only is written as ClaimFree 1, off as 0, with none of the old switches",
			OnDisk("free-games").Contains("\"ClaimFree\": 1", StringComparison.Ordinal) && !OnDisk("free-games").Contains("\"ClaimFreeGames\"", StringComparison.Ordinal)
			&& !OnDisk("free-games").Contains("\"ClaimFreeDlc", StringComparison.Ordinal) && !OnDisk("free-onlydlc").Contains("\"ClaimFreeGames\"", StringComparison.Ordinal));
		Check("free games: the new choice wins over the copy beside it (read twice, and edited by hand to disagree)",
			(Claimed("free-dlc", OnDisk("free-dlc")) == GamerFarm.Modules.FreeClaims.GamesAndDlc)
			&& (Claimed("free-hand", "{\"ClaimFree\":1,\"ClaimFreeGames\":true,\"ClaimFreeDlc\":true}") == GamerFarm.Modules.FreeClaims.Games)
			&& (Claimed("free-off", "{\"ClaimFree\":0,\"ClaimFreeGames\":true}") == GamerFarm.Modules.FreeClaims.Off));
		List<string> freeSaid = [];
		void FreeHeard(GamerFarm.Log.Entry e) {
			if (e.Said.ToEnglish().Contains("Claim free games now also claims", StringComparison.Ordinal)) {
				lock (freeSaid) {
					freeSaid.Add(e.Source + "|" + e.Said.ToEnglish());
				}
			}
		}
		GamerFarm.Log.Written += FreeHeard;
		Claimed("free-base-off", "{\"ClaimFreeGames\":true,\"ClaimFreeDlc\":true,\"ClaimFreeDlcBase\":false}");
		Claimed("free-base-off", OnDisk("free-base-off"));
		Claimed("free-base-on", "{\"ClaimFreeGames\":true,\"ClaimFreeDlc\":true,\"ClaimFreeDlcBase\":true}");
		GamerFarm.Log.Written -= FreeHeard;
		Check("free games migration: games and DLC with its game's switch off says once that free DLC's games are claimed now",
			(freeSaid.Count == 1) && freeSaid[0].StartsWith("free-base-off|free-base-off: Claim free games now also claims a free DLC's game", StringComparison.Ordinal),
			string.Join(" / ", freeSaid));
		Check("free games migration: an already-moved file is left as it is", Claimed("free-new", "{\"ClaimFree\":2}") == GamerFarm.Modules.FreeClaims.GamesAndDlc);
		// Updates: "Update by itself" and "When I say update" became one choice - nobody's updates behave any differently.
		var mode = GamerFarm.Config.Settings.FindGlobal("UpdateMode");
		Check("updates: one visible choice - ask me (once asleep / right away) / install by itself at night / don't look",
			mode is { Kind: GamerFarm.Config.SettingKind.Choice, Advanced: false } && (GamerFarm.Config.Settings.ParseChoices(mode).Count == 4)
			&& (GamerFarm.Config.Settings.FindGlobal("AutoUpdate") == null) && (GamerFarm.Config.Settings.FindGlobal("UpdateWhenAsked") == null));
		var freshG = new GamerFarm.Config.GlobalConfig();
		Check("updates: a new install is \"install when I click\" - the same as before (tell me, right away)",
			(freshG.UpdateMode == GamerFarm.Core.UpdateModes.WhenIClick) && !freshG.UpdateClickWaits);
		(int Mode, bool Waits, string File) Global(string json) {
			File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, json);
			GamerFarm.Config.GlobalConfig g = GamerFarm.Config.ConfigStore.LoadGlobal();
			GamerFarm.Config.GlobalConfig again = GamerFarm.Config.ConfigStore.LoadGlobal();   // read twice: the move happens once

			return (again.UpdateMode == g.UpdateMode) && (again.UpdateClickWaits == g.UpdateClickWaits)
				? (g.UpdateMode, g.UpdateClickWaits, File.ReadAllText(GamerFarm.Config.ConfigStore.GlobalPath))
				: (-1, false, "changed on the second read");
		}
		var tellNow = Global("{\"AutoUpdate\":0,\"UpdateWhenAsked\":0}");
		var tellWait = Global("{\"AutoUpdate\":0,\"UpdateWhenAsked\":1}");
		var nightNow = Global("{\"AutoUpdate\":1,\"UpdateWhenAsked\":0}");
		var nightWait = Global("{\"AutoUpdate\":1,\"UpdateWhenAsked\":1}");
		Check("updates migration: tell me + right away -> install when I click (a click installs now)", (tellNow.Mode == 1) && !tellNow.Waits, tellNow.File);
		Check("updates migration: tell me + when asleep -> once everyone's asleep (a click waits)", (tellWait.Mode == 0) && tellWait.Waits, tellWait.File);
		Check("updates migration: install at night + right away -> at night, a click installs now", (nightNow.Mode == 2) && !nightNow.Waits, nightNow.File);
		Check("updates migration: install at night + when asleep -> at night, and a click still waits", (nightWait.Mode == 2) && nightWait.Waits, nightWait.File);
		Check("updates migration: written as the one choice - no AutoUpdate in the file; at night keeps what a click does beside it",
			!nightWait.File.Contains("\"AutoUpdate\"", StringComparison.Ordinal) && nightWait.File.Contains("\"UpdateWhenAsked\": 1", StringComparison.Ordinal)
			&& nightWait.File.Contains("\"UpdateMode\": 2", StringComparison.Ordinal)
			&& !nightNow.File.Contains("\"AutoUpdate\"", StringComparison.Ordinal) && nightNow.File.Contains("\"UpdateWhenAsked\": 0", StringComparison.Ordinal));
		Check("updates: once everyone's asleep needs nothing beside it - UpdateMode alone, no AutoUpdate, no click-waits",
			tellWait.File.Contains("\"UpdateMode\": 0", StringComparison.Ordinal) && tellWait.File.Contains("\"UpdateWhenAsked\": 0", StringComparison.Ordinal)
			&& !tellWait.File.Contains("\"AutoUpdate\"", StringComparison.Ordinal));
		GamerFarm.Config.GlobalConfig switched = GamerFarm.Config.ConfigStore.LoadGlobal();
		GamerFarm.Config.Settings.Apply(switched, mode!, "1");
		GamerFarm.Config.ConfigStore.SaveGlobal(switched);
		GamerFarm.Config.GlobalConfig rereadG = GamerFarm.Config.ConfigStore.LoadGlobal();
		string clickFile = File.ReadAllText(GamerFarm.Config.ConfigStore.GlobalPath);
		Check("updates: choosing another one later sticks (the old click-waits doesn't bring it back)", (rereadG.UpdateMode == 1) && !rereadG.UpdateClickWaits
			&& !clickFile.Contains("\"AutoUpdate\"", StringComparison.Ordinal) && clickFile.Contains("\"UpdateWhenAsked\": 0", StringComparison.Ordinal), clickFile);
		var handEdited = Global("{\"AutoUpdate\":1,\"UpdateWhenAsked\":1,\"UpdateMode\":1}");
		Check("updates: once the new key is in the file it wins over the copy beside it", (handEdited.Mode == 1) && !handEdited.Waits, handEdited.File);
		string tutJs = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot", "app.js")).Replace("\r\n", "\n");
		Check("updates: the first-run setup switching \"Keep it up to date by itself\" off keeps what a click did - it waited, so once everyone's asleep; else install when I click",
			tutJs.Contains("const mode = d.autoUpdate ? 2 : (g.UpdateMode === 2 ? (g.UpdateWhenAsked === 1 ? 0 : 1) : g.UpdateMode);", StringComparison.Ordinal));
		// --setup takes UpdateMode; the old AutoUpdate= alias is gone (the installer never passed it) and is refused like any
		// other unknown choice, leaving the settings as they were.
		File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, "{\"UpdateMode\":1}");
		int oldAlias = GamerFarm.Config.SetupChoices.Run(["AutoUpdate=1"]);
		int afterAlias = GamerFarm.Config.ConfigStore.LoadGlobal().UpdateMode;
		int setup = GamerFarm.Config.SetupChoices.Run(["UpdateMode=2"]);
		Check("updates: a setup takes UpdateMode; the old AutoUpdate= alias is refused and changes nothing",
			(oldAlias == 2) && (afterAlias == 1) && (setup == 0) && (GamerFarm.Config.ConfigStore.LoadGlobal().UpdateMode == 2), $"{oldAlias} {afterAlias} {setup}");
		string installerCode = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tools", "installer", "code.iss"));
		Check("updates: the installer never passes AutoUpdate to --setup", !installerCode.Contains("AutoUpdate", StringComparison.OrdinalIgnoreCase));
		// Booster games: a text box of numbers became a game list like the others.
		var boostDef = GamerFarm.Config.Settings.FindBot("BoosterPackGames");
		Check("boosters: a game list now, and the old name still finds it ('set new BoosterGames 730')",
			boostDef is { Kind: GamerFarm.Config.SettingKind.AppIds } && (GamerFarm.Config.Settings.FindBot("BoosterGames")?.Name == "BoosterPackGames"));
		var bcfg = GamerFarm.Config.ConfigStore.LoadBot(Write("boost-old", "{\"BoosterGames\":\"730, 440 ;x 0 440\"}"))!;
		Check("boosters migration: the typed list becomes the game list, junk and repeats dropped, and the text is gone from the file",
			bcfg.BoosterPackGames.SequenceEqual<uint>([730, 440]) && (bcfg.BoosterGames == null) && !OnDisk("boost-old").Contains("\"BoosterGames\"", StringComparison.Ordinal)
			&& System.Text.RegularExpressions.Regex.IsMatch(OnDisk("boost-old"), @"""BoosterPackGames"":\s*\[\s*730,\s*440\s*\]"),
			string.Join(",", bcfg.BoosterPackGames));
		var bhand = GamerFarm.Config.ConfigStore.LoadBot(Write("boost-hand", "{\"BoosterPackGames\":[730],\"BoosterGames\":\"730, 440\"}"))!;
		Check("boosters: once the list is in the file it wins - a game taken off it doesn't come back from the copy",
			bhand.BoosterPackGames.SequenceEqual<uint>([730]) && (bhand.BoosterGames == null), string.Join(",", bhand.BoosterPackGames));
		var bempty = GamerFarm.Config.ConfigStore.LoadBot(Write("boost-empty", "{\"BoosterGames\":\"\"}"))!;
		Check("boosters migration: an empty one is just empty", (bempty.BoosterPackGames.Count == 0) && !OnDisk("boost-empty").Contains("\"BoosterGames\"", StringComparison.Ordinal));
		Check("boosters: the module reads the list", GamerFarm.Modules.Boosters.Games(new GamerFarm.Core.Bot("harness-boost", bcfg)).SequenceEqual<uint>([730, 440]));
		// Wind-down: 5-12 was the old default once, and a one-time migration turned it into 15-20 on every load - so somebody
		// who picked 5-12 on purpose could never keep it. A load leaves it alone now, and again on the next load.
		var wind = GamerFarm.Config.ConfigStore.LoadBot(Write("wind-5-12", "{\"PostFarmWindDownMinMinutes\":5,\"PostFarmWindDownMaxMinutes\":12}"))!;
		var windAgain = GamerFarm.Config.ConfigStore.LoadBot("wind-5-12")!;
		Check("wind-down: 5-12 chosen on purpose survives a load, and the next one",
			(wind.PostFarmWindDownMinMinutes == 5) && (wind.PostFarmWindDownMaxMinutes == 12) && (windAgain.PostFarmWindDownMinMinutes == 5) && (windAgain.PostFarmWindDownMaxMinutes == 12),
			$"{wind.PostFarmWindDownMinMinutes}-{wind.PostFarmWindDownMaxMinutes}");
		// Overnight: a file from before the top-games number with the switch on and nothing listed banked nothing - it keeps
		// banking nothing. Said once.
		List<string> nightSaid = [];
		void NightHeard(GamerFarm.Log.Entry e) {
			if (e.Said.ToEnglish().Contains("Bank hours overnight was on with no games listed", StringComparison.Ordinal)) {
				lock (nightSaid) {
					nightSaid.Add(e.Said.ToEnglish());
				}
			}
		}
		GamerFarm.Log.Written += NightHeard;
		var nightOld = GamerFarm.Config.ConfigStore.LoadBot(Write("night-old", "{\"LegitMode\":true,\"OfflineIdleAtNight\":true,\"OfflineIdleGames\":[]}"))!;
		var nightAgain = GamerFarm.Config.ConfigStore.LoadBot("night-old")!;
		var nightListed = GamerFarm.Config.ConfigStore.LoadBot(Write("night-listed", "{\"OfflineIdleAtNight\":true,\"OfflineIdleGames\":[730]}"))!;
		var nightOff = GamerFarm.Config.ConfigStore.LoadBot(Write("night-off", "{\"OfflineIdleAtNight\":false}"))!;
		var nightBare = GamerFarm.Config.ConfigStore.LoadBot(Write("night-bare", "{\"LegitMode\":true}"))!;
		var nightNew = GamerFarm.Config.ConfigStore.LoadBot(Write("night-new", "{\"OfflineIdleAtNight\":true,\"OfflineIdleGames\":[],\"OfflineIdleTopGames\":2}"))!;
		GamerFarm.Config.ConfigStore.SaveBot("night-fresh", new GamerFarm.Config.BotConfig());
		var nightFresh = GamerFarm.Config.ConfigStore.LoadBot("night-fresh")!;
		GamerFarm.Log.Written -= NightHeard;
		Check("overnight migration: on with nothing listed, from before the top-games number - switched off, so nothing changes; said once",
			!nightOld.OfflineIdleAtNight && !nightAgain.OfflineIdleAtNight && OnDisk("night-old").Contains("\"OfflineIdleTopGames\": 1", StringComparison.Ordinal)
			&& (nightSaid.Count == 1) && (nightSaid[0] == "night-old: Bank hours overnight was on with no games listed, which banked nothing - switched off so nothing changes. Turn it on to idle its most-played games overnight."),
			string.Join(" / ", nightSaid));
		Check("overnight migration: a list with games, off already, a file without the switch, one written since, and a new account are left alone",
			nightListed.OfflineIdleAtNight && !nightOff.OfflineIdleAtNight && nightBare.OfflineIdleAtNight && nightNew.OfflineIdleAtNight && nightFresh.OfflineIdleAtNight);
		// Back to the version before by hand: it saves the file without the top-games number. The owner had turned the
		// switch on since; updating again must not switch it off a second time.
		var nightRolled = GamerFarm.Config.ConfigStore.LoadBot(Write("night-old", "{\"LegitMode\":true,\"OfflineIdleAtNight\":true,\"OfflineIdleGames\":[]}"))!;
		Check("overnight migration: once seen, a file the version before saved again is left as it is",
			nightRolled.OfflineIdleAtNight && File.Exists(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "overnight-night-old.seen"))
			&& !GamerFarm.Config.ConfigStore.MigrateOvernight(new GamerFarm.Config.BotConfig { OfflineIdleAtNight = true }, "x", seenBefore: true));
		// SIMPLE-MIGRATIONS
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		try { Directory.Delete(tmpRoot, true); } catch (IOException) { }
	}
}

// ── simpler settings: banking overnight with nothing on the list ─────────────────────────────────────────────────
internal static void Block125() {
	string Src(string rel) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", rel)).Replace("\r\n", "\n");
	List<GamerFarm.Config.SettingDef> bot = [.. GamerFarm.Config.Settings.Bot];
	int at = bot.FindIndex(static d => d.Name == "OfflineIdleAtNight");
	Check("overnight: the list and the top-games number sit right under the switch, shown while it's on, human mode only; the number behind Show advanced",
		(at >= 0) && (bot[at + 1].Name == "OfflineIdleGames") && (bot[at + 2].Name == "OfflineIdleTopGames")
		&& bot.Skip(at).Take(3).All(static d => d.Mode == "legit") && !bot[at].Advanced && !bot[at + 1].Advanced && bot[at + 2].Advanced
		&& bot.Skip(at + 1).Take(2).All(static d => d.ShowWhen == "OfflineIdleAtNight=true"));
	Check("overnight: the top-games number is 1 to 10, 1 by default", bot[at + 2] is { Kind: GamerFarm.Config.SettingKind.Int, Min: 1.0, Max: 10.0 }
		&& (new GamerFarm.Config.BotConfig().OfflineIdleTopGames == 1));

	List<GamerFarm.Core.Library.Entry> lib = [
		new(730, "CS2", 90000, DateTime.MinValue, 0), new(440, "TF2", 50000, DateTime.MinValue, 0), new(570, "Dota 2", 40000, DateTime.MinValue, 0),
		new(620, "Portal 2", 3000, DateTime.MinValue, 0), new(550, "L4D2", 2000, DateTime.MinValue, 0), new(4000, "GMod", 1000, DateTime.MinValue, 0),
		new(8001, "Borrowed", 99999, DateTime.MinValue, 76561198000000001), new(999, "Never played", 0, DateTime.MinValue, 0)
	];
	Check("overnight: the most-played first, only games actually played, as many as asked",
		GamerFarm.Modules.HumanMode.TopPlayed(lib, 3, static a => a != 8001).SequenceEqual<uint>([730, 440, 570])
		&& GamerFarm.Modules.HumanMode.TopPlayed(lib, 10, static a => a != 8001).Count == 6
		&& !GamerFarm.Modules.HumanMode.TopPlayed(lib, 10, static _ => true).Contains(999u));

	var cfg = new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:70, 440:30", BlacklistedGames = [730], SkipRefundableGames = true };
	var nb = new GamerFarm.Core.Bot("harness-night-top", cfg);
	var hm = new GamerFarm.Modules.HumanMode(nb);
	nb.AddModule(hm);
	BindingFlags inst = BindingFlags.NonPublic | BindingFlags.Instance;
	typeof(GamerFarm.Core.Library).GetField("_games", inst)!.SetValue(nb.Library, lib);
	typeof(GamerFarm.Core.Library).GetField("_byApp", inst)!.SetValue(nb.Library, lib.ToDictionary(static e => e.AppId));
	typeof(GamerFarm.Core.Library).GetProperty("Ready")!.SetValue(nb.Library, true);
	typeof(GamerFarm.Core.RefundGuard).GetField("_held", inst)!.SetValue(nb.Refunds, new HashSet<uint> { 440 });
	Check("overnight: an empty list idles the top game it may play - not the blacklisted one, not one held for a refund, not a family game",
		hm.NightPicked.SequenceEqual<uint>([570]) && (hm.NightGameCount == 1) && (hm.NightPickedNames(hm.NightPicked) == "Dota 2"), string.Join(",", hm.NightPicked));
	cfg.IncludeFamilyLibrary = true;
	Check("overnight: a family game counts once shared games are allowed", hm.NightPicked.SequenceEqual<uint>([8001]));
	cfg.IncludeFamilyLibrary = false;
	var bw = new GamerFarm.Modules.BanWatch(nb);
	nb.AddModule(bw);
	Type savedT = typeof(GamerFarm.Modules.BanWatch).GetNestedType("Saved", BindingFlags.NonPublic)!;
	typeof(GamerFarm.Modules.BanWatch).GetField("_loaded", inst)!.SetValue(bw, true);
	typeof(GamerFarm.Modules.BanWatch).GetField("_seen", inst)!.SetValue(bw, Activator.CreateInstance(savedT, 0, 1, false, "none", 0, 0L, new List<uint> { 570 }));
	Check("overnight: not a game Steam has it banned in", hm.NightPicked.SequenceEqual<uint>([620]), string.Join(",", hm.NightPicked));
	typeof(GamerFarm.Modules.BanWatch).GetField("_seen", inst)!.SetValue(bw, Activator.CreateInstance(savedT, 0, 0, false, "none", 0, 0L, null));
	cfg.OfflineIdleTopGames = 3;
	// Safety audit 2026-12: a human-mode night idles ONE game - the top one of those picked.
	Check("overnight: the number sets how many are picked from, and one of them plays", hm.NightPicked.SequenceEqual<uint>([570, 620, 550]) && (hm.NightGameCount == 1));
	Check("overnight: selfcheck counts the games it really banks - one", GamerFarm.Core.SelfCheck.NightGames(nb) == 1, $"{GamerFarm.Core.SelfCheck.NightGames(nb)}");
	cfg.OfflineIdleGames = [4000];
	Check("overnight: a list with games wins, and the number is ignored", (hm.NightPicked.Count == 0) && (hm.NightGameCount == 1) && (GamerFarm.Core.SelfCheck.NightGames(nb) == 1));
	cfg.OfflineIdleGames = [440, 730, 8001, 4000, 77777];
	Check("overnight: the list goes by the same rules as the games it picks - not held for a refund, blacklisted or a family game; one the library doesn't show still goes on",
		hm.NightGameCount == 1, $"{hm.NightGameCount}");
	cfg.IncludeFamilyLibrary = true;
	Check("overnight: a family game on the list may go on once shared games are allowed - still one at a time", hm.NightGameCount == 1, $"{hm.NightGameCount}");
	cfg.IncludeFamilyLibrary = false;

	// The self-check's advice goes by what the list puts on, not by the dated hour target that needs the night too: with a
	// list of one it doesn't say to cut the list down to one or two.
	cfg.OfflineIdleGames = [4000];
	cfg.HourTargets = $"620:1000@{DateTime.Now.AddDays(5):yyyy-MM-dd}";
	typeof(GamerFarm.Core.Library).GetField("_twoWeeks", inst)!.SetValue(nb.Library, new Dictionary<uint, int> { [4000] = 14 * 24 * 60 + 600 });
	MethodInfo score = typeof(GamerFarm.Core.SelfCheck).GetMethod("Score", BindingFlags.NonPublic | BindingFlags.Static)!;
	var report = (GamerFarm.Core.SelfCheck.Report) score.Invoke(null, [nb, null])!;
	string fixes = string.Join(" | ", report.Tells.Select(static t => t.Fix));
	Check("self-check: a list of one and an hour target - the advice is about the target, not \"cut it down to one or two\"",
		(hm.NightGameCount == 1) && !fixes.Contains("down to one or two", StringComparison.Ordinal), fixes);
	cfg.HourTargets = "";
	cfg.OfflineIdleGames = [4000, 620, 550];
	report = (GamerFarm.Core.SelfCheck.Report) score.Invoke(null, [nb, null])!;
	fixes = string.Join(" | ", report.Tells.Select(static t => t.Fix));
	Check("self-check: a list of three banks one game, so there is nothing to cut down", !fixes.Contains("games at once every night", StringComparison.Ordinal) && (hm.NightGameCount == 1), fixes);
	typeof(GamerFarm.Core.Library).GetField("_twoWeeks", inst)!.SetValue(nb.Library, new Dictionary<uint, int>());
	cfg.OfflineIdleGames = [4000];

	// A drop run on an account that farms at night or any time: the hidden card-sittings share doesn't raise its share of
	// the day - only the main game's does. With "mixed" (where the share shows) the higher of the two, as before.
	var shareCfg = new GamerFarm.Config.BotConfig { CardSittingsPct = 90, FarmCardsWhen = GamerFarm.Modules.FarmWhen.Night };
	int nightShare = GamerFarm.Modules.HumanMode.CardShare(shareCfg, true, 60);
	shareCfg.FarmCardsWhen = GamerFarm.Modules.FarmWhen.Any;
	int anyShare = GamerFarm.Modules.HumanMode.CardShare(shareCfg, true, 60);
	shareCfg.FarmCardsWhen = GamerFarm.Modules.FarmWhen.Mixed;
	int mixedShare = GamerFarm.Modules.HumanMode.CardShare(shareCfg, true, 60);
	int mixedNoRun = GamerFarm.Modules.HumanMode.CardShare(shareCfg, false, 60);
	Check("drop run: farming at night or any time uses the main game's share, not the hidden card-sittings one; mixed keeps the higher",
		(nightShare == 60) && (anyShare == 60) && (mixedShare == 90) && (mixedNoRun == 90), $"{nightShare} {anyShare} {mixedShare} {mixedNoRun}");
	cfg.OfflineIdleGames = [];
	cfg.OfflineIdleAtNight = false;
	Check("overnight: nothing is picked with banking overnight off", hm.NightPicked.Count == 0);
	cfg.OfflineIdleAtNight = true;
	cfg.LegitMode = false;
	Check("overnight: nor on a robot account", hm.NightPicked.Count == 0);
	cfg.LegitMode = true;
	typeof(GamerFarm.Core.Library).GetField("_games", inst)!.SetValue(nb.Library, new List<GamerFarm.Core.Library.Entry>());
	typeof(GamerFarm.Core.Library).GetField("_byApp", inst)!.SetValue(nb.Library, new Dictionary<uint, GamerFarm.Core.Library.Entry>());
	Check("overnight: nothing it may play - nothing picked, and the status says to add games", (hm.NightPicked.Count == 0) && (hm.NightGameCount == 0)
		&& Src("Modules/HumanMode.cs").Contains("Phase.Asleep when NothingToBank => Loc.T(\"asleep · up {0} · nothing to bank overnight - add games to the overnight list\"", StringComparison.Ordinal));
	Check("overnight: the status names the games it picked itself",
		Src("Modules/HumanMode.cs").Contains("Phase.NightIdle when NightPicked is { Count: > 0 } picked => Loc.T(\"asleep, no games chosen - idling your {0} most-played game(s): {1} · up {2}\"", StringComparison.Ordinal));
	string js = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot", "app.js")).Replace("\r\n", "\n");
	Check("overnight: the Human mode panel names the picked games, or says to add some", js.Contains("card.NightPicked", StringComparison.Ordinal)
		&& js.Contains("t('Nothing to bank overnight yet: add games to \"Games to idle overnight\".')", StringComparison.Ordinal));
}

// ── simpler settings: card farming's when, only where it means something ─────────────────────────────────────────
internal static void Block126() {
	var farmWhen = GamerFarm.Config.Settings.FindBot("FarmCardsWhen")!;
	var cardShare = GamerFarm.Config.Settings.FindBot("CardSittingsPct")!;
	Check("cards: \"When to farm cards\" is human mode only, and its tooltip has no console example",
		(farmWhen.Mode == "legit") && !farmWhen.Tooltip.Contains("drops ", StringComparison.Ordinal) && !farmWhen.Tooltip.Contains("<account>", StringComparison.Ordinal));
	Check("cards: the share of card sittings shows only with \"mixed\"", (cardShare.ShowWhen == $"FarmCardsWhen={GamerFarm.Modules.FarmWhen.Mixed}")
		&& (cardShare.Mode == "legit") && !cardShare.Label.Contains("mixed", StringComparison.Ordinal));
	Check("cards: the clock window is for robot accounts", new[] { "FarmFromHour", "FarmUntilHour" }.All(static n => GamerFarm.Config.Settings.FindBot(n) is { Mode: "rage" }));
	Check("settings: ShowWhen names a real setting, with a value it can have", GamerFarm.Config.Settings.Bot.Concat(GamerFarm.Config.Settings.Global)
		.Where(static d => d.ShowWhen != null).All(static d => d.ShowWhen!.Split('=') is [{ } k, { Length: > 0 }] && (GamerFarm.Config.Settings.Find(k.TrimEnd('!')) != null)));

	// The window, an hour or two from now, so now is outside it whatever the day's jitter: a robot waits, a human-mode
	// account doesn't (its own day and "When to farm cards" decide), and its numbers stay in the file.
	int h = DateTime.Now.Hour;
	var wcfg = new GamerFarm.Config.BotConfig { FarmFromHour = (h + 2) % 24, FarmUntilHour = (h + 3) % 24 };
	var wbot = new GamerFarm.Core.Bot("harness-farm-window", wcfg);
	var farmer = new GamerFarm.Modules.CardFarmer(wbot);
	MethodInfo inWindow = typeof(GamerFarm.Modules.CardFarmer).GetMethod("InFarmWindow", BindingFlags.NonPublic | BindingFlags.Instance)!;
	bool robotIn = (bool) inWindow.Invoke(farmer, [])!;
	wcfg.LegitMode = true;
	bool humanIn = (bool) inWindow.Invoke(farmer, [])!;
	Check("cards: outside the clock window a robot waits; a human-mode account isn't held by it, and keeps the numbers",
		!robotIn && humanIn && (wcfg.FarmFromHour == (h + 2) % 24));

	string js = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot", "app.js")).Replace("\r\n", "\n");
	Check("settings page: a ShowWhen setting is drawn only under that answer, unsaved edits included",
		js.Contains("if (!shownWhen(d, values)) return false;", StringComparison.Ordinal)
		&& js.Contains("const value = String(liveValue(def.ShowWhen.slice(0, not ? at - 1 : at), values));", StringComparison.Ordinal));
}

// ── simpler commands: one listed name each, older names still work, the hand tools last ───────────────────────────
internal static void Block127() {
	string? Canon(string w) => GamerFarm.Commands.Resolve(w)?.Name;
	Check("commands: the old names still reach their command", (Canon("name") == "gamename") && (Canon("unlock") == "dashboard") && (Canon("weekly") == "report")
		&& (Canon("loot") == "send") && (Canon("bots") == "status") && (Canon("cheevo") == "achievements") && (Canon("ach") == "achievements"));
	Check("commands: listed as gamename, achievements and dashboard unlock - no 'name', 'cheevo' or 'unlock' command of their own",
		!GamerFarm.Commands.All.Any(static c => c.Name is "name" or "cheevo" or "unlock") && GamerFarm.Commands.All.Any(static c => (c.Name == "dashboard") && c.Args.Contains("unlock", StringComparison.Ordinal)));
	Check("commands: the hidden names aren't shown", GamerFarm.Commands.All.All(static c => !c.Display.Split('|').Any(a => a is "name" or "unlock" or "weekly" or "loot" or "bots")));
	List<string> order = [.. GamerFarm.Commands.All.Select(static c => c.Group).Distinct()];
	Check("commands: an Advanced group, last, with the hand tools in it", (order[^1] == GamerFarm.Commands.GroupAdvanced)
		&& new[] { "fairswap", "addlicense", "reload", "screen" }.All(static n => GamerFarm.Commands.All.Single(c => c.Name == n).Group == GamerFarm.Commands.GroupAdvanced));
	string Help(params string[] args) => (string) typeof(GamerFarm.Commands).GetMethod("Help", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [args])!;
	string all = Help();
	Check("help: Advanced is the last group, and no hidden name is listed", all.IndexOf("ADVANCED", StringComparison.Ordinal) > all.IndexOf("THE APP", StringComparison.Ordinal)
		&& !all.Contains("|bots", StringComparison.Ordinal) && !all.Contains("|loot", StringComparison.Ordinal) && !all.Contains("|weekly", StringComparison.Ordinal)
		&& !all.Contains("\n  unlock ", StringComparison.Ordinal) && !all.Contains("\n  name ", StringComparison.Ordinal));
	Check("help: 'help unlock' and 'help name' explain the command they reach", Help("unlock").StartsWith("dashboard", StringComparison.Ordinal) && Help("name").StartsWith("gamename", StringComparison.Ordinal));
	Check("help: stats says it's everything and report the short one",
		GamerFarm.Commands.All.Single(static c => c.Name == "stats").Help.StartsWith("Everything", StringComparison.Ordinal)
		&& GamerFarm.Commands.All.Single(static c => c.Name == "report").Help.StartsWith("The short one", StringComparison.Ordinal));
	Check("steam chat: the old 'unlock' is still refused there (it reaches dashboard)", GamerFarm.Commands.SteamChatRefuses(Canon("unlock")!));
	string docs = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "COMMANDS.md"));
	Check("docs: COMMANDS.md is generated from this list (Advanced last, no hidden names)", docs.Contains("## Advanced", StringComparison.Ordinal)
		&& docs.Contains("`gamename <account> [text\\|off]`", StringComparison.Ordinal) && !docs.Contains("`loot`", StringComparison.Ordinal));
}

// ── reaction speed: one choice that scales human mode's waits as they're picked ───────────────────────────────────
internal static void Block128() {
	var rs = GamerFarm.Config.Settings.FindBot("ReactionSpeed");
	Check("reaction speed: a visible human-mode choice, normal by default, with the one-line tooltip",
		rs is { Kind: GamerFarm.Config.SettingKind.Choice, Advanced: false, Mode: "legit" } && (rs.Section == GamerFarm.Config.Settings.SecHuman)
		&& (GamerFarm.Config.Settings.ParseChoices(rs).Select(static c => c.Label).SequenceEqual(["normal", "quick", "relaxed"]))
		&& (new GamerFarm.Config.BotConfig().ReactionSpeed == GamerFarm.Modules.ReactionSpeed.Normal)
		&& (rs.Tooltip == "How quickly it reacts and how long its breaks last. Every wait is still random - Quick halves them, Relaxed doubles them."));

	int Raw(GamerFarm.Config.BotConfig c, string n) => Convert.ToInt32(GamerFarm.Config.Settings.Read(c, n));
	var scaled = GamerFarm.Modules.ReactionSpeed.Scaled;
	Check("reaction speed: every scaled setting is a real per-account setting", scaled.All(static p => (GamerFarm.Config.Settings.FindBot(p.Min) != null) && ((p.Max == null) || (GamerFarm.Config.Settings.FindBot(p.Max) != null))));

	// Normal - and any account not in human mode - is exactly what's configured, for any numbers at all: the same values
	// go to the same random calls as before.
	var rnd = new Random(7);
	bool normalSame = true;
	for (int i = 0; i < 500; i++) {
		var c = new GamerFarm.Config.BotConfig { LegitMode = i % 2 == 0, ReactionSpeed = i % 2 == 0 ? 0 : rnd.Next(0, 3) };
		foreach ((string sMin, string? sMax) in scaled) {
			GamerFarm.Config.Settings.Apply(c, GamerFarm.Config.Settings.FindBot(sMin)!, rnd.Next(0, 200).ToString(System.Globalization.CultureInfo.InvariantCulture));
			if (sMax != null) {
				GamerFarm.Config.Settings.Apply(c, GamerFarm.Config.Settings.FindBot(sMax)!, rnd.Next(0, 200).ToString(System.Globalization.CultureInfo.InvariantCulture));
			}
		}
		foreach ((string sMin, string? sMax) in scaled) {
			normalSame &= sMax == null
				? GamerFarm.Modules.ReactionSpeed.One(c, sMin) == Raw(c, sMin)
				: GamerFarm.Modules.ReactionSpeed.Range(c, sMin, sMax) == (Raw(c, sMin), Raw(c, sMax));
		}
		normalSame &= GamerFarm.Modules.ReactionSpeed.Fixed(c, 10, 60) == (10, 60);
	}
	Check("reaction speed: Normal, and every robot account, use the configured numbers untouched (inverted pairs too)", normalSame);

	var quick = new GamerFarm.Config.BotConfig { LegitMode = true, ReactionSpeed = GamerFarm.Modules.ReactionSpeed.Quick,
		GiftDelayMinMinutes = 2, GiftDelayMaxMinutes = 15, BreakMinMinutes = 1, BreakMaxMinutes = 30, WakeDelayMinMinutes = 0, WakeDelayMaxMinutes = 0, AutoReplyDelaySeconds = 3 };
	var relaxed = new GamerFarm.Config.BotConfig { LegitMode = true, ReactionSpeed = GamerFarm.Modules.ReactionSpeed.Relaxed,
		GiftDelayMinMinutes = 2, GiftDelayMaxMinutes = 1000, MealBreakMinutes = 35 };
	Check("reaction speed: Quick halves both ends, rounding to the nearest minute",
		GamerFarm.Modules.ReactionSpeed.Range(quick, "GiftDelayMinMinutes", "GiftDelayMaxMinutes") == (1, 8)
		&& GamerFarm.Modules.ReactionSpeed.Fixed(quick, 10, 60) == (5, 30) && GamerFarm.Modules.ReactionSpeed.One(quick, "AutoReplyDelaySeconds") == 2);
	Check("reaction speed: a wait above zero never becomes zero, and one switched off stays off",
		GamerFarm.Modules.ReactionSpeed.Range(quick, "BreakMinMinutes", "BreakMaxMinutes") == (1, 15)
		&& GamerFarm.Modules.ReactionSpeed.Range(quick, "WakeDelayMinMinutes", "WakeDelayMaxMinutes") == (0, 0));
	Check("reaction speed: Relaxed doubles both ends, never past what the setting allows",
		GamerFarm.Modules.ReactionSpeed.Range(relaxed, "GiftDelayMinMinutes", "GiftDelayMaxMinutes") == (4, (int) GamerFarm.Config.Settings.FindBot("GiftDelayMaxMinutes")!.Max)
		&& GamerFarm.Modules.ReactionSpeed.One(relaxed, "MealBreakMinutes") == 70);
	bool ordered = true;
	foreach (int speed in new[] { 1, 2 }) {
		for (int i = 0; i < 300; i++) {
			var c = new GamerFarm.Config.BotConfig { LegitMode = true, ReactionSpeed = speed, TradeDelayMinMinutes = rnd.Next(0, 721), TradeDelayMaxMinutes = rnd.Next(0, 1441) };
			(int lo, int hi) = GamerFarm.Modules.ReactionSpeed.Range(c, "TradeDelayMinMinutes", "TradeDelayMaxMinutes");
			ordered &= (lo <= hi) && ((c.TradeDelayMinMinutes == 0) == (lo == 0));
		}
	}
	Check("reaction speed: scaled, the shortest is never above the longest", ordered);

	// Still random: many trade waits on Quick land all over the halved range, not on one value.
	var tbot = new GamerFarm.Core.Bot("harness-reaction", new GamerFarm.Config.BotConfig { LegitMode = true, ReactionSpeed = 1, TradeDelayMinMinutes = 4, TradeDelayMaxMinutes = 40 });
	var trading = new GamerFarm.Modules.Trading(tbot);
	MethodInfo tradeWait = typeof(GamerFarm.Modules.Trading).GetMethod("TradeWait", BindingFlags.NonPublic | BindingFlags.Instance)!;
	List<double> waits = [.. Enumerable.Range(0, 400).Select(_ => ((TimeSpan) tradeWait.Invoke(trading, [])!).TotalMinutes)];
	Check("reaction speed: every wait is still drawn at random, inside the scaled range (2-20 on Quick for 4-40)",
		waits.All(static w => w is >= 2 and <= 20) && (waits.Distinct().Count() > 50) && (waits.Max() > 15), $"{waits.Min():0.0}-{waits.Max():0.0}, {waits.Distinct().Count()} different");

	// The owner's safety: three minutes and clear reads after signing in come before any game, whatever the speed.
	var safeCfg = new GamerFarm.Config.BotConfig { LegitMode = true, ReactionSpeed = GamerFarm.Modules.ReactionSpeed.Quick, WarmUpMinMinutes = 1, WarmUpMaxMinutes = 1, GameWeights = "730" };
	var sbot = new GamerFarm.Core.Bot("harness-reaction-safe", safeCfg);
	var shm = new GamerFarm.Modules.HumanMode(sbot);
	sbot.AddModule(shm);
	DateTime signedIn = DateTime.UtcNow;
	typeof(GamerFarm.Core.Bot).GetProperty("OnlineSince")!.SetValue(sbot, signedIn);
	typeof(GamerFarm.Modules.HumanMode).GetMethod("SettledIn", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(shm, []);
	DateTime ready = (DateTime) typeof(GamerFarm.Modules.HumanMode).GetField("_readyAt", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(shm)!;
	Check("reaction speed: Quick never starts a game inside the three minutes after signing in", ready >= signedIn.AddSeconds(180), $"{(ready - signedIn).TotalSeconds:0}s");
	string[] never = ["ResumeDelayMinutes", "SessionMinMinutes", "SessionMaxMinutes",
		"WeekdayHours", "WeekendHours", "HoursUntilCardDrops", "AchievementGrindGapMinMinutes", "BoostSessionHours", "PostFarmWindDownMinMinutes", "FarmingDelayMinutes"];
	Check("reaction speed: what protects the owner, Steam's limits and how much it plays are never scaled",
		never.All(n => !scaled.Any(p => (p.Min == n) || (p.Max == n))));
}

// ── game lists: picked from the library by name ──────────────────────────────────────────────────────────────────
internal static void Block129() {
	string[] lists = ["IdleGames", "OfflineIdleGames", "BlacklistedGames", "PriorityGames", "AchievementGames", "AchievementNeverGames",
		"AchievementBoostGames", "InventoryIgnoreGames", "BoosterPackGames"];
	Check("game lists: every one is a game list (and the global blacklist too)", lists.All(static n => GamerFarm.Config.Settings.FindBot(n)?.Kind == GamerFarm.Config.SettingKind.AppIds)
		&& (GamerFarm.Config.Settings.FindGlobal("GlobalBlacklistedGames")?.Kind == GamerFarm.Config.SettingKind.AppIds));
	var lcfg = new GamerFarm.Config.BotConfig();
	Check("game lists: a pasted store link still goes in", (GamerFarm.Config.Settings.Apply(lcfg, GamerFarm.Config.Settings.FindBot("BoosterPackGames")!, "https://store.steampowered.com/app/440/Team_Fortress_2/") == null)
		&& lcfg.BoosterPackGames.SequenceEqual<uint>([440]));
	string root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string js = File.ReadAllText(Path.Combine(root, "wwwroot", "app.js")).Replace("\r\n", "\n");
	string web = File.ReadAllText(Path.Combine(root, "Web", "WebHost.cs")).Replace("\r\n", "\n");
	Check("game lists: the whole library comes once per account (every account's for a global list), behind the sign-in",
		web.Contains("app.MapGet(\"/api/bots/{name}/library\", (HttpContext ctx, string name, string? all) => Guard(ctx, () => {", StringComparison.Ordinal)
		&& web.Contains("app.MapGet(\"/api/library\", (HttpContext ctx) => Guard(ctx, () => {", StringComparison.Ordinal)
		&& js.Contains("const url = key === '*' ? '/api/library' : `/api/bots/${encodeURIComponent(key)}/library?all=1`;", StringComparison.Ordinal));
	Check("game lists: searched on the page as it's typed - ten at most, the box keeps its focus (no redraw while typing)",
		js.Contains("oninput=\"appSearch('${def.Name}',this)\"", StringComparison.Ordinal) && js.Contains("return [...starts, ...inside].slice(0, 10);", StringComparison.Ordinal)
		&& !System.Text.RegularExpressions.Regex.Match(js, @"async function appSearch[\s\S]*?\n}\n").Value.Contains("renderSettings", StringComparison.Ordinal));
	Check("game lists: chips show the game's name, the appID only in the tooltip",
		js.Contains("data-tip=\"${esc(tf('appID {0} - open its Steam store page', a))}\">${esc(gameLabel(a))}</a>", StringComparison.Ordinal) && !js.Contains("class=\"tagid\"", StringComparison.Ordinal));
	Check("game lists: a comma ends only an appID or a link - \"Papers, Please\" can be typed",
		js.Contains("} else if (e.key === 'Enter' || (e.key === ',' && parseAppId(input.value))) {", StringComparison.Ordinal));
	Check("game lists: Enter before the matches are in waits for the library and takes the top match, rather than \"no game matches\"",
		js.Contains("else appEnterLater(name, input);", StringComparison.Ordinal) && js.Contains("async function appEnterLater(name, input) {\n  const typed = input.value;\n  if (!typed.trim()) return;\n  await appSearch(name, input);", StringComparison.Ordinal));
	Check("game lists: an appID typed with Enter puts the focus back in the box (not when it went in on leaving the box)",
		js.Contains("if (parseAppId(input.value)) addApp(name, input, true);", StringComparison.Ordinal) && js.Contains("const again = refocus && document.querySelector(", StringComparison.Ordinal)
		&& js.Contains("  if (parseAppId(input.value)) addApp(name, input);\n}", StringComparison.Ordinal));
	Check("settings page: an edit to a setting that gets hidden (ShowWhen) is dropped, so Save never saves what can't be seen",
		js.Contains("pending = {}; }\n  dropHiddenEdits();\n", StringComparison.Ordinal)
		&& js.Contains("if (def.ShowWhen && pending[def.Name] !== undefined && !shownWhen(def, values)) delete pending[def.Name];", StringComparison.Ordinal));
	Check("overnight preview: with nothing listed and the pick not known yet (unsaved edits, library not read), it says it idles its N most-played - \"nothing\" only when that's known",
		js.Contains("const known = !!card && !!card.LibraryReady && !unsaved;", StringComparison.Ordinal)
		&& js.Contains("tf('Overnight it goes invisible and, with no games chosen, idles its {0} most-played game(s).'", StringComparison.Ordinal)
		&& js.Contains("const nightEmpty = val('OfflineIdleAtNight') && !listed && known && !picked;", StringComparison.Ordinal)
		&& web.Contains("LibraryReady = b.Library.Ready,", StringComparison.Ordinal));
	// The Linux/Mac swap script reaches the shell with \n alone. Built on Windows, the source can have \r\n, and 1.6.4's
	// script failed on its first command with every line ending in \r - the app closed for the update and never came back.
	{
		string shScript = (string) typeof(GamerFarm.Core.SelfUpdate).GetProperty("UnixScript", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
		Check("update: the Linux/Mac swap script has no \\r in it, whatever the source's line endings",
			!shScript.Contains('\r') && shScript.StartsWith("#!/bin/sh\n", StringComparison.Ordinal)
			&& File.ReadAllText(Path.Combine(root, "Core", "SelfUpdate.cs")).Contains("WindowsScript(Environment.ProcessId) : UnixScript, ct)", StringComparison.Ordinal));
	}
	// The overnight note: looked for before the file is read, written only once the switch-off is on disk, and forgotten
	// for every account a restore puts back.
	string cfgSrc = File.ReadAllText(Path.Combine(root, "Config", "Configs.cs")).Replace("\r\n", "\n");
	string backupSrc = File.ReadAllText(Path.Combine(root, "Core", "Backup.cs")).Replace("\r\n", "\n");
	Check("overnight note: checked before reading, written after a good save, cleared by a restore",
		(cfgSrc.IndexOf("bool seenBefore = File.Exists(seen);", StringComparison.Ordinal) < cfgSrc.IndexOf("string text = ReadShared(file);", StringComparison.Ordinal))
		&& cfgSrc.Contains("if (!seenBefore && (!night || saved)) {", StringComparison.Ordinal)
		&& backupSrc.Contains("@\"|state/overnight-(?<name>", StringComparison.Ordinal)
		&& backupSrc.Contains("if (restored.Contains($\"state/overnight-{name}.seen\")) {", StringComparison.Ordinal)
		// ...together with the account's own file, in either zip order, case ignored; and names end at \z, not $.
		&& backupSrc.Contains("if (NoteOf(rel) is { } noted && restored.Contains($\"{noted}.json\")) {\n\t\t\t\tcontinue;", StringComparison.Ordinal)
		&& backupSrc.Contains("new(contents.Select(static c => c.Rel), StringComparer.OrdinalIgnoreCase);", StringComparison.Ordinal)
		&& backupSrc.Contains(".seen)\\z\", RegexOptions.CultureInvariant)]", StringComparison.Ordinal));
	// selfcheck counts the overnight games it may really bank; a DLC map from before the whole-DLC list is built again.
	Check("selfcheck: the overnight advice counts only games the night rules allow; maps from before rule 6 are rebuilt",
		File.ReadAllText(Path.Combine(root, "Core", "SelfCheck.cs")).Contains("(human?.ListedNightCount ?? bot.Cfg.OfflineIdleGames.Count)", StringComparison.Ordinal)
		&& File.ReadAllText(Path.Combine(root, "Modules", "HumanMode.cs")).Contains("Bot.Cfg.OfflineIdleGames.Count(a => MayBankAtNight(a, banned))", StringComparison.Ordinal)
		&& (GamerFarm.Core.DlcAchievements.RuleNow >= 6));
	Check("old names: the sign-in page says 'dashboard unlock', the achievements usage says 'achievements'",
		js.Contains("t('Or type dashboard unlock in the gamer.farm window.')", StringComparison.Ordinal) && !js.Contains("'Or type unlock in", StringComparison.Ordinal)
		&& !File.ReadAllText(Path.Combine(root, "Commands.cs")).Contains("\"cheevo <account>", StringComparison.Ordinal)
		&& !File.ReadAllText(Path.Combine(root, "Commands.cs")).Contains("'cheevo {bot.Name}", StringComparison.Ordinal)
		&& !File.ReadAllText(Path.Combine(root, "..", "..", "docs", "phone-and-notifications.md")).Contains("/dashboard anywhere", StringComparison.Ordinal));
}

// ── learning from you: recent days count more, weekdays and weekends learned apart ─────────────────────────────────
internal static async Task Block130Async() {
	const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
	const BindingFlags Stat = BindingFlags.NonPublic | BindingFlags.Static;
	Type hh = typeof(GamerFarm.Modules.HumanMode).Assembly.GetType("GamerFarm.Modules.HumanHabits")!;
	object? HH(string m, params object?[] args) => hh.GetMethod(m, Stat)!.Invoke(null, args);
	int Needed(string name) => (int) typeof(GamerFarm.Modules.OwnerHabits).GetField(name, Stat)!.GetRawConstantValue()!;
	double HalfLife(int follow) => GamerFarm.Modules.OwnerHabits.HalfLife(follow);
	GamerFarm.Modules.OwnerHabits.Sitting Sit(DateTime start, int minutes, uint app) => new() { Start = start, Minutes = minutes, App = app };
	string Clock(int minutes) => (string) typeof(GamerFarm.Modules.OwnerHabits).GetMethod("Clock", Stat)!.Invoke(null, [minutes])!;
	string Seen(GamerFarm.Modules.LearnedHabits l) => ((GamerFarm.Core.Said) HH("Seen", l)!).ToEnglish();
	string Times(GamerFarm.Modules.LearnedHabits l) => string.Join(" · ", ((List<GamerFarm.Core.Said>) HH("Times", l)!).Select(static s => s.ToEnglish()));
	// A Thursday noon, fixed: which of the days are weekends must never depend on the day this runs.
	DateTime now = new(2026, 10, 1, 12, 0, 0);
	double W(double daysOld, int follow) => GamerFarm.Modules.OwnerHabits.Weight(now.AddDays(-daysOld), now, HalfLife(follow));

	// ── the fade ──
	Check("fade: at normal a sitting 14 days old counts half as much as today's, 28 days old a quarter",
		(W(0, 1) == 1) && (Math.Abs(W(14, 1) - 0.5) < 1e-9) && (Math.Abs(W(28, 1) - 0.25) < 1e-9));
	Check("fade: quickly halves every 7 days, slowly every 28, normal every 14",
		(HalfLife(2) == 7) && (HalfLife(0) == 28) && (HalfLife(1) == 14) && (Math.Abs(W(7, 2) - 0.5) < 1e-9) && (Math.Abs(W(28, 0) - 0.5) < 1e-9));
	Check("fade: a sitting dated after now (a clock put back) counts as today's, never more", W(-3, 1) == 1);
	var mixed = new GamerFarm.Modules.OwnerHabits();
	mixed.Add(Sit(now.AddDays(-14), 60, 730), now);
	mixed.Add(Sit(now.AddDays(-1).AddHours(2), 60, 440), now);
	var mixedGames = mixed.Picture(now, 14).Games;
	Check("fade: game shares count each sitting by its age (an hour 14 days ago is half of yesterday's hour)",
		Math.Abs((mixedGames[730] / mixedGames[440]) - (0.5 / Math.Pow(0.5, (now - now.AddDays(-1).AddHours(2)).TotalDays / 14))) < 1e-9,
		$"{mixedGames[730]:0.0} vs {mixedGames[440]:0.0}");

	// ── a change of routine: days of getting on at 15:00, then the most recent ones at 19:00 ──
	GamerFarm.Modules.OwnerHabits Routine(int newDays, int oldDays) {
		var h = new GamerFarm.Modules.OwnerHabits();

		for (int d = newDays + oldDays; d > newDays; d--) {
			h.Add(Sit(now.Date.AddDays(-d).AddHours(15), 180, 730), now);
		}

		for (int d = newDays; d >= 1; d--) {
			h.Add(Sit(now.Date.AddDays(-d).AddHours(19), 180, 730), now);
		}

		return h;
	}

	// The roll leans each day toward one of your days picked at random, recent ones likelier: the new routine's share of
	// that pull is how far toward it the get-on time moves on average.
	double NewShare(GamerFarm.Modules.OwnerHabits h, double halfLife) {
		var days = h.Picture(now, halfLife).Days;

		return days.Where(static d => d.Start == 19 * 60).Sum(static d => d.Weight) / days.Sum(static d => d.Weight);
	}

	int Usual(GamerFarm.Modules.OwnerHabits h, int follow) => h.Picture(now, HalfLife(follow)).UsualStart;
	var week = Routine(7, 20);   // 20 days of 15:00, then the last 7 at 19:00
	double flat = 7.0 / 27, slowShare = NewShare(week, 28), normalShare = NewShare(week, 14), quickShare = NewShare(week, 7);
	Check("routine change: after a week of 19:00, the new days carry more of the pull than equal days would - slowly < normal < quickly",
		(flat < slowShare) && (slowShare < normalShare) && (normalShare < quickShare) && (normalShare > 0.38) && (quickShare > 0.52),
		$"equal {flat:P0}, slowly {slowShare:P0}, normal {normalShare:P0}, quickly {quickShare:P0}");
	Check("routine change: the average day's get-on time moves further at quickly than at normal",
		(15 + (4 * quickShare)) > (15 + (4 * normalShare)) + 0.5, $"normal {Clock((int) ((15 + (4 * normalShare)) * 60))}, quickly {Clock((int) ((15 + (4 * quickShare)) * 60))}");
	Check("routine change: after one week quickly already says 'on around 19:00'; normal and slowly still 15:00",
		(Usual(week, 2) == 19 * 60) && (Usual(week, 1) == 15 * 60) && (Usual(week, 0) == 15 * 60));
	// The old routine as long as the memory goes (59 days back): the hardest case to move away from.
	var twoWeeks = Routine(14, 45);
	var month = Routine(30, 29);
	Check("routine change: after two weeks normal has followed even a routine as old as it remembers (slowly hasn't); after a month slowly has",
		(Usual(twoWeeks, 1) == 19 * 60) && (Usual(twoWeeks, 0) == 15 * 60) && (Usual(month, 0) == 19 * 60) && (NewShare(twoWeeks, 14) > 0.5),
		$"two weeks: normal {Clock(Usual(twoWeeks, 1))}, slowly {Clock(Usual(twoWeeks, 0))}; a month: slowly {Clock(Usual(month, 0))}");
	Check("routine change: with equal weights (no fade) a week of the new routine would hardly count", NewShare(week, 1e9) < 0.27);

	// ── the 7-day minimum is still 7 days, counted plainly ──
	Check("minimum: still 7 days before any of it is used; weekdays need 5 of their own, weekends 4",
		(Needed("DaysNeeded") == 7) && (Needed("WeekdaysNeeded") == 5) && (Needed("WeekendDaysNeeded") == 4));
	var oldWeek = new GamerFarm.Modules.OwnerHabits();

	for (int d = 50; d < 57; d++) {
		oldWeek.Add(Sit(now.Date.AddDays(-d).AddHours(20), 60, 730), now);
	}

	Check("minimum: seven days count as seven however faded - the fade changes what's learned, not whether enough was seen",
		oldWeek.Ready && (oldWeek.DaysSeen == 7) && oldWeek.Learn(now, 7, true).Ready);

	// ── weekdays and weekends: three weeks of weekdays 15:00-23:00 on CS2, weekends 11:00-03:00 on TF2 ──
	var split = new GamerFarm.Modules.OwnerHabits();

	for (int d = 1; d <= 21; d++) {
		DateTime day = now.Date.AddDays(-d);
		bool weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
		split.Add(weekend ? Sit(day.AddHours(11), 16 * 60, 440) : Sit(day.AddHours(15), 8 * 60, 730), now);
	}

	DateTime saturday = new(2026, 10, 3), sunday = new(2026, 10, 4), friday = new(2026, 10, 2), wednesday = new(2026, 9, 30);
	var apart = split.Learn(now, 14, true);
	var together = split.Learn(now, 14, false);
	Check("weekends apart: each half has its own days (15 weekdays, 6 weekend days) and enough of them",
		apart.Ready && apart.WeekdaysOwn && apart.WeekendsOwn && (apart.Weekdays!.DaysSeen == 15) && (apart.Weekends!.DaysSeen == 6));
	Check("weekends apart: a Saturday or Sunday goes by your weekends (on 11:00, off 03:00), a weekday - Friday too - by your weekdays (15:00-23:00)",
		(apart.For(saturday).UsualStart == 11 * 60) && (apart.For(sunday).UsualEnd == 27 * 60)
		&& (apart.For(wednesday).UsualStart == 15 * 60) && (apart.For(friday).UsualEnd == 23 * 60));
	Check("weekends apart: the weekend's games are the weekend's", apart.For(saturday).Games.Keys.SequenceEqual([440u]) && apart.For(wednesday).Games.Keys.SequenceEqual([730u]));
	Check("weekends apart: a game at 1am Saturday is still Friday night - a weekday",
		GamerFarm.Modules.OwnerHabits.IsWeekend(GamerFarm.Modules.OwnerHabits.DayOf(new DateTime(2026, 10, 3, 1, 0, 0))) == false);
	Check("weekends apart, switched off: one picture for every day, as before",
		!together.Apart && ReferenceEquals(together.For(saturday), together.All) && ReferenceEquals(together.For(wednesday), together.All) && (together.For(saturday).UsualStart == 15 * 60));

	// Only one weekend seen so far: the weekends go by the whole week until a second one comes, the weekdays by their own.
	var oneWeekend = new GamerFarm.Modules.OwnerHabits();

	foreach (var s in split.Sittings.Where(s => (now - s.Start).TotalDays < 7 || !GamerFarm.Modules.OwnerHabits.IsWeekend(GamerFarm.Modules.OwnerHabits.DayOf(s.Start)))) {
		oneWeekend.Add(s, now);
	}

	var partly = oneWeekend.Learn(now, 14, true);
	Check("weekends apart: too few weekend days (2 of 4) - weekends fall back to the whole week, weekdays keep their own",
		partly.Ready && partly.WeekdaysOwn && !partly.WeekendsOwn && (partly.Weekends!.DaysSeen == 2)
		&& ReferenceEquals(partly.For(saturday), partly.All) && ReferenceEquals(partly.For(wednesday), partly.Weekdays));
	var notYet = new GamerFarm.Modules.OwnerHabits();

	foreach (var s in split.Sittings.Where(static s => !GamerFarm.Modules.OwnerHabits.IsWeekend(GamerFarm.Modules.OwnerHabits.DayOf(s.Start))).Take(6)) {
		notYet.Add(s, now);
	}

	Check("weekends apart: 6 weekdays are enough for the weekdays' own picture, but nothing is used before 7 days in all",
		!notYet.Learn(now, 14, true).Ready && notYet.Learn(now, 14, true).WeekdaysOwn);

	// ── what it says ──
	Check("says: days seen, weekdays and weekends apart", Seen(apart) == "15 weekdays and 6 weekend days seen", Seen(apart));
	Check("says: days seen, all together", Seen(together) == "21 days seen", Seen(together));
	Check("says: before a week, how far off it is", Seen(notYet.Learn(now, 14, true)) == "6 of 7 days seen (6 weekdays, 0 weekend days), used once it has 7"
		&& (Seen(notYet.Learn(now, 14, false)) == "6 of 7 days seen, used once it has 7"), Seen(notYet.Learn(now, 14, true)));
	Check("says: when you're on, weekdays and weekends", Times(apart) == "weekdays: on around 15:00, off around 23:00 · weekends: on around 11:00, off around 03:00", Times(apart));
	Check("says: a half still going by the whole week says so", Times(partly).EndsWith("weekends: on around 15:00, off around 23:00 - the whole week's, until it has seen 4 weekend days", StringComparison.Ordinal), Times(partly));
	Check("says: all together, one usual time", Times(together) == "on around 15:00, off around 23:00", Times(together));
	Check("says: a game you play clearly more than the list gives it",
		((uint) HH("PlaysMore", apart.All, GamerFarm.Modules.HumanMode.ParseWeights("730:70, 440:30"))! == 440)
		&& ((uint) HH("PlaysMore", apart.All, GamerFarm.Modules.HumanMode.ParseWeights("730:55, 440:45"))! == 0)
		&& ((uint) HH("PlaysMore", apart.All, GamerFarm.Modules.HumanMode.ParseWeights("730:100"))! == 0));

	// ── in the account: the day's roll and the games go by the plan's own day ──
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-habits-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		var abot = new GamerFarm.Core.Bot("harness-habits-apart", new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:50, 440:50", LearnFromOwner = 2 });
		var amode = new GamerFarm.Modules.HumanMode(abot);
		abot.AddModule(amode);
		typeof(GamerFarm.Modules.HumanMode).GetField("_habits", Inst)!.SetValue(amode, split);
		int StartFor(DateTime date) {
			object extras = typeof(GamerFarm.Modules.HumanMode).GetMethod("Extras", Inst)!.Invoke(amode, [date])!;

			return ((GamerFarm.Modules.HabitPicture) extras.GetType().GetProperty("Habits")!.GetValue(extras)!).UsualStart;
		}

		Check("account: a Saturday's roll leans toward your weekends, a Wednesday's toward your weekdays",
			(StartFor(saturday) == 11 * 60) && (StartFor(wednesday) == 15 * 60), $"{Clock(StartFor(saturday))}, {Clock(StartFor(wednesday))}");
		DateTime lastSaturday = DateTime.Now.Date.AddDays(-(((int) DateTime.Now.DayOfWeek + 1) % 7));
		DateTime lastWednesday = DateTime.Now.Date.AddDays(-(((int) DateTime.Now.DayOfWeek + 4) % 7));
		typeof(GamerFarm.Modules.HumanMode).GetField("_dayStamp", Inst)!.SetValue(amode, lastSaturday.DayOfYear);
		double weekendMain = GamerFarm.Modules.HumanMode.Shares(amode.Rotation)[0];
		typeof(GamerFarm.Modules.HumanMode).GetField("_dayStamp", Inst)!.SetValue(amode, lastWednesday.DayOfYear);
		double weekdayMain = GamerFarm.Modules.HumanMode.Shares(amode.Rotation)[0];
		Check("account: on a weekend plan the games lean to what you play at weekends (TF2), on a weekday to CS2",
			(weekendMain < 50) && (weekdayMain > 50), $"CS2 {weekendMain:0}% on Saturday, {weekdayMain:0}% on Wednesday");
		abot.Cfg.LearnWeekends = false;
		Check("account: with \"Weekends separately\" off, a Saturday goes by the whole week", StartFor(saturday) == 15 * 60, Clock(StartFor(saturday)));
		abot.Cfg.LearnWeekends = true;
		abot.Cfg.LearnFollow = 2;
		Check("account: changing \"Keeps up with changes\" is picked up at once (worked out again, not kept from before)",
			Math.Abs(((GamerFarm.Modules.LearnedHabits) typeof(GamerFarm.Modules.HumanMode).GetMethod("Learned", Inst)!.Invoke(amode, [])!).All.Days[^1].Weight
				- GamerFarm.Modules.OwnerHabits.Weight(split.Sittings[0].Start, DateTime.Now, 7)) < 1e-3);
		abot.Cfg.LearnFollow = 1;

		// 'habits' and 'human' say it plainly; the dashboard gets the same, translated.
		string report = string.Join("\n", amode.HabitsReport());
		abot.Cfg.GameWeights = "730:70, 440:30";
		string reportMore = string.Join("\n", amode.HabitsReport());
		Check("habits: in use, how it keeps up, days seen by weekdays and weekends, and when you're on in each",
			report.Contains("  in use (a lot) - its day leans toward yours, keeping up with changes normally (a day counts half as much after 14 days)", StringComparison.Ordinal)
			&& report.Contains("  so far        15 weekdays and 6 weekend days seen (the last 60 days are kept)", StringComparison.Ordinal)
			&& report.Contains("  usually       weekdays: on around 15:00, off around 23:00 · weekends: on around 11:00, off around 03:00", StringComparison.Ordinal), report);
		Check("habits: a game you play more than your list says is named", reportMore.Contains("  you play Team Fortress 2 more than your list says", StringComparison.Ordinal)
			&& !report.Contains("more than your list says", StringComparison.Ordinal), reportMore);
		string extrasLine = amode.ExtrasReport().Single(static l => l.StartsWith("learning from you", StringComparison.Ordinal));
		Check("human: one short line - days seen, weekdays and weekends, and the game",
			extrasLine == "learning from you   in use (a lot) - 15 weekdays and 6 weekend days seen · weekdays: on around 15:00, off around 23:00 · weekends: on around 11:00, off around 03:00 · you play Team Fortress 2 more than your list says",
			extrasLine);
		string panelOn = amode.LearnedLine();
		abot.Cfg.LearnFromOwner = 0;
		Check("dashboard: the Human mode panel gets the same line, and nothing while learning is off",
			panelOn.StartsWith("15 weekdays and 6 weekend days seen · weekdays: on around 15:00", StringComparison.Ordinal) && (amode.LearnedLine().Length == 0), panelOn);
		await abot.DisposeAsync();
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		try {
			Directory.Delete(tmpRoot, true);
		} catch (IOException) {
		}
	}

	// ── the two settings ──
	List<GamerFarm.Config.SettingDef> human = [.. GamerFarm.Config.Settings.Bot.Where(static d => d.Section == GamerFarm.Config.Settings.SecHuman)];
	int learnAt = human.FindIndex(static d => d.Name == "LearnFromOwner");
	var follow = GamerFarm.Config.Settings.FindBot("LearnFollow")!;
	var weekends = GamerFarm.Config.Settings.FindBot("LearnWeekends")!;
	Check("settings: \"Keeps up with changes\" and \"Weekends separately\" sit right under \"Learn from how I play\", in that order",
		(learnAt >= 0) && (human[learnAt + 1] == follow) && (human[learnAt + 2] == weekends));
	Check("settings: both human mode only, behind Show advanced, and shown only while learning isn't off",
		new[] { follow, weekends }.All(static d => (d.Mode == "legit") && d.Advanced && (d.ShowWhen == "LearnFromOwner!=0")));
	Check("settings: the words", (follow.Label == "Keeps up with changes") && (follow.Choices == "0 slowly | 1 normal | 2 quickly")
		&& (follow.Tooltip == "How fast a change in when or what you play shows up. Older days count less and less - quickly follows a new routine in about a week, slowly takes about a month.")
		&& (weekends.Label == "Weekends separately")
		&& (weekends.Tooltip == "Learns your Saturdays and Sundays apart from the rest of the week, since most people play differently then."));
	var fc = new GamerFarm.Config.BotConfig();
	var oldCfg = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>("{\"LegitMode\":true,\"LearnFromOwner\":2}")!;
	Check("settings: normal and weekends apart by default - a config from before them too",
		(fc.LearnFollow == 1) && fc.LearnWeekends && (oldCfg.LearnFollow == 1) && oldCfg.LearnWeekends && (oldCfg.LearnFromOwner == 2));
	Check("settings: \"Keeps up with changes\" takes slowly / normal / quickly",
		(GamerFarm.Config.Settings.Apply(fc, follow, "quickly") == null) && (fc.LearnFollow == 2) && (GamerFarm.Config.Settings.Apply(fc, follow, "slowly") == null)
		&& (fc.LearnFollow == 0) && (GamerFarm.Config.Settings.Apply(fc, follow, "3") != null) && (GamerFarm.Config.Settings.Apply(fc, weekends, "off") == null) && !fc.LearnWeekends);
	string js = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot", "app.js")).Replace("\r\n", "\n");
	Check("settings page: ShowWhen with != shows the setting for every answer but that one",
		js.Contains("const not = def.ShowWhen[at - 1] === '!';", StringComparison.Ordinal) && js.Contains("return not ? !same : same;", StringComparison.Ordinal));
	Check("settings page: the Human mode panel shows what it has learned, from the saved setting only",
		js.Contains("const learned = Number(val('LearnFromOwner') || 0) > 0 && learnedSaved && card ? card.Learned || '' : '';", StringComparison.Ordinal)
		&& js.Contains("const learnedSaved = ['LearnFromOwner', 'LearnFollow', 'LearnWeekends', 'GameWeights'].every((k) => pending[k] === undefined);", StringComparison.Ordinal)
		&& File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Web", "WebHost.cs"))
			.Contains("Learned = BotManager.ModuleOf<HumanMode>(b)?.LearnedLine() ?? \"\",", StringComparison.Ordinal));
}

// ── the pacer's refusals, stops, night minutes and saved rules; the summaries; hours ──────────────────────────
internal static async Task Block131Async() {
	const BindingFlags SP = BindingFlags.Static | BindingFlags.NonPublic;
	const BindingFlags IP = BindingFlags.Instance | BindingFlags.NonPublic;
	const BindingFlags F = BindingFlags.Instance | BindingFlags.Public;
	Type pacerType = typeof(GamerFarm.Modules.AchievementPacer);
	Type gs = pacerType.GetNestedType("GameState", BindingFlags.NonPublic)!;
	string root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string Src(string rel) => File.ReadAllText(Path.Combine(root, rel)).Replace("\r\n", "\n");
	string pacerSrc = Src("Modules/AchievementPacer.cs");
	object NewState() => Activator.CreateInstance(gs, nonPublic: true)!;
	T StateOf<T>(object g, string field) => (T) gs.GetField(field, F)!.GetValue(g)!;
	void Set(object g, string field, object? value) => gs.GetField(field, F)!.SetValue(g, value);
	GamerFarm.Core.Achievement A(string name, string desc, double pct) =>
		new() { Name = name, Display = name, Description = desc, StatId = 1, Bit = 0, Unlocked = false, Protected = false, GlobalPercent = pct };

	// 1. A put-back is parked even in a family game; three refusals over two days park anything; the next look skips once.
	MethodInfo park = pacerType.GetMethod("ParkRefusal", SP)!;
	bool Park(GamerFarm.Core.Achievements.Refusal r, bool shared) => (bool) park.Invoke(null, [r, shared, DateTime.MinValue, DateTime.UtcNow])!;
	Check("refusals: Steam putting the stat back parks it, family game or not; AccessDenied in a family game still doesn't (the owner may be in it)",
		Park(GamerFarm.Core.Achievements.Refusal.PutBack, shared: true) && Park(GamerFarm.Core.Achievements.Refusal.PutBack, shared: false)
		&& !Park(GamerFarm.Core.Achievements.Refusal.NotSettable, shared: true) && Park(GamerFarm.Core.Achievements.Refusal.NotSettable, shared: false)
		&& !Park(GamerFarm.Core.Achievements.Refusal.Transient, shared: false));
	MethodInfo struck = pacerType.GetMethod("StruckOut", SP)!;
	DateTime s0 = new(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc);
	bool Struck(params double[] hoursIn) => (bool) struck.Invoke(null, [hoursIn.Select(h => s0.AddHours(h)).ToList()])!;
	Check("refusals: three over at least two days park it whatever Steam said - not two, not three in a bad afternoon",
		Struck(0, 1, 48) && Struck(0, 30, 60) && !Struck(0, 1, 2) && !Struck(0, 100) && !Struck(0, 20, 47.5));
	MethodInfo pickOf = pacerType.GetMethod("NextPick", SP)!;
	string Pick(List<GamerFarm.Core.Achievement> eligible, HashSet<string> later, string? skip) =>
		((GamerFarm.Core.Achievement) pickOf.Invoke(null, [eligible, (Func<GamerFarm.Core.Achievement, bool>) (a => later.Contains(a.Name)), false, skip])!).Name;
	List<GamerFarm.Core.Achievement> two = [A("TOP", "Win", 80), A("NEXT", "Win twice", 70), A("ADDON", "Win in the expansion", 90)];
	Check("refusals: the next look steps past the one just turned down - only if there's another, and never onto an add-on-looking one ahead of the base game",
		(Pick(two, ["ADDON"], null) == "TOP") && (Pick(two, ["ADDON"], "TOP") == "NEXT") && (Pick([two[0], two[2]], ["ADDON"], "TOP") == "TOP")
		&& (Pick([two[0]], [], "TOP") == "TOP"));
	Check("refusals: every refusal is a strike; parked or skipped once; a strike gone on an unlock; strikes saved for 14 days",
		pacerSrc.Contains("strikes.RemoveAll(t => at - t > StrikesKept);", StringComparison.Ordinal) && pacerSrc.Contains("g.SkipOnce = name;", StringComparison.Ordinal)
		&& pacerSrc.Contains("g.Strikes.Remove(pick.Name);", StringComparison.Ordinal) && pacerSrc.Contains("Strikes = s.Strikes ?? []", StringComparison.Ordinal)
		&& Src("Core/Achievements.cs").Contains("public enum Refusal {", StringComparison.Ordinal));

	// 2. "online" anywhere means other players, bar what's to read or buy - and "or" with an alone side still isn't.
	MethodInfo isMp = pacerType.GetMethod("IsMultiplayer", SP)!;
	GamerFarm.Core.Achievement A2(string name, string desc) => A(name, desc, 10);
	bool MpA(GamerFarm.Core.Achievement a) => (bool) isMp.Invoke(null, [a, false])!;
	string[] online = ["Win 10 matches online", "Defeat 50 players online", "Complete 5 races online", "Reach level 20 online", "Win a round of deathmatch online",
		"Win an online match", "Red Dead Online: Reach Rank 10", "Get onto the online leaderboard"];
	string[] notOnline = ["The ignition of natural gas can cause not only a heated argument on some online forum but also a 20% increase in the flight speed.",
		"Visit the online store", "Read the online manual", "Open the online guide", "Alone in Single Player or together in Multiplayer.",
		"Finish a mission in single player or online", "Complete the level in single player or multiplayer"];
	Check("multiplayer words: every 'online' is other players - matches, players, races, levels, a deathmatch round online",
		online.All(d => MpA(A2("ONL_" + Array.IndexOf(online, d), d))), string.Join(" | ", online.Where(d => !MpA(A2("ONL_" + Array.IndexOf(online, d), d)))));
	Check("multiplayer words: but not an online forum, store, manual or guide - nor alone offered too",
		notOnline.All(d => !MpA(A2("OFF_" + Array.IndexOf(notOnline, d), d))), string.Join(" | ", notOnline.Where(d => MpA(A2("OFF_" + Array.IndexOf(notOnline, d), d)))));

	// 3 and 4 need an account: one in a scratch folder, never the real one.
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-pacer-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		var cfg = new GamerFarm.Config.BotConfig { LegitMode = true, AchievementSkipMultiplayer = true };
		await using var bot = new GamerFarm.Core.Bot("harness-f66", cfg);
		var pacer = new GamerFarm.Modules.AchievementPacer(bot);
		DateTime now = DateTime.UtcNow;

		// 3. A stop that ended by itself is let go there and then - not left behind its 8-25 hour back-off.
		MethodInfo endIfOver = pacerType.GetMethod("EndStopIfOver", IP)!;
		object stopped = NewState();
		Set(stopped, "Last", GamerFarm.Modules.AchievementPacer.Outcome.CountersOnly);
		Set(stopped, "RecheckAt", now.AddMinutes(-1));
		Set(stopped, "StuckLibMins", 100L);
		Set(stopped, "NextAllow", now.AddHours(20));
		bool ended = (bool) endIfOver.Invoke(pacer, [stopped, now])!;
		object earning = NewState();
		Set(earning, "Last", GamerFarm.Modules.AchievementPacer.Outcome.Earning);
		Set(earning, "NextAllow", now.AddHours(1));
		object forGood = NewState();
		Set(forGood, "Last", GamerFarm.Modules.AchievementPacer.Outcome.Capped);
		Set(forGood, "NextAllow", now.AddHours(20));
		Check("pacer stops: one whose time is up is unknown and due now, its stop cleared; an earning one and a stop for good are left as they are",
			ended && (StateOf<GamerFarm.Modules.AchievementPacer.Outcome>(stopped, "Last") == GamerFarm.Modules.AchievementPacer.Outcome.Unknown)
			&& (StateOf<DateTime>(stopped, "NextAllow") == now) && (StateOf<DateTime>(stopped, "RecheckAt") == DateTime.MinValue) && (StateOf<long>(stopped, "StuckLibMins") == -1)
			&& !(bool) endIfOver.Invoke(pacer, [earning, now])! && (StateOf<DateTime>(earning, "NextAllow") == now.AddHours(1))
			&& !(bool) endIfOver.Invoke(pacer, [forGood, now])! && (StateOf<DateTime>(forGood, "NextAllow") == now.AddHours(20))
			&& pacerSrc.Contains("EndStopIfOver(g, now);", StringComparison.Ordinal));

		// 4. A night idle on a human account: Steam counts the minutes, achievements credit none - it isn't the owner playing.
		MethodInfo ownerPlayed = pacerType.GetMethod("OwnerPlayed", SP, [typeof(long), typeof(long), typeof(long), typeof(long)])!;
		bool OwnerAt(long steamNow, long ranNow) => (bool) ownerPlayed.Invoke(null, [steamNow, 1000L, 50L, ranNow])!;
		bool nightIsOwner = OwnerAt(1600, 650);
		bool ownerIsOwner = OwnerAt(1600, 50);
		Check("pacer stops: ten hours idled overnight by the app aren't the owner playing; the same ten hours with the app not running it are",
			!nightIsOwner && ownerIsOwner
			&& pacerSrc.Contains("foreach (uint idled in Bot.PlayingApps.Distinct()) {", StringComparison.Ordinal) && pacerSrc.Contains("g.StuckOwnMins = RanAtLibRead(g);", StringComparison.Ordinal));

		// 5. Saved under the old human-mode bit: read without it, so a game whose holds didn't change stays held.
		File.WriteAllText(Path.Combine(tmpRoot, "config", "state", "cheevo-harness-f66.json"), """
			[
			  { "App": 10, "PlayedMins": 50, "Last": 10, "Rules": 3, "Unlocked": 5, "Total": 20 },
			  { "App": 11, "PlayedMins": 70, "Last": 7, "Rules": 1, "Unlocked": 5, "Total": 20, "Strikes": { "ACH_X": [ "2026-09-30T00:00:00Z" ] } },
			  { "App": 12, "PlayedMins": 30, "RanMins": 400 }
			]
			""");
		pacerType.GetMethod("EnsureLoaded", IP)!.Invoke(pacer, []);
		IDictionary pacerGames = (IDictionary) pacerType.GetField("_games", IP)!.GetValue(pacer)!;
		MethodInfo rulesChanged = pacerType.GetMethod("RulesChanged", IP)!;
		object g10 = pacerGames[10u]!, g11 = pacerGames[11u]!, g12 = pacerGames[12u]!;
		Check("pacer rules: a game held under human mode + the skip (3) reads as 2 and stays held; one held without the skip is let go now the skip is on",
			(StateOf<int>(g10, "Rules") == 2) && !(bool) rulesChanged.Invoke(pacer, [g10])! && (StateOf<int>(g11, "Rules") == 0) && (bool) rulesChanged.Invoke(pacer, [g11])!);
		Check("pacer state: the app's own minutes start from the played ones in an older file, and strikes come back",
			(StateOf<long>(g10, "RanMins") == 50) && (StateOf<long>(g12, "RanMins") == 400)
			&& StateOf<Dictionary<string, List<DateTime>>>(g11, "Strikes").ContainsKey("ACH_X"));
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		try {
			Directory.Delete(tmpRoot, true);
		} catch (IOException) {
			// left for the temp folder's own clean-up
		}
	}

	// 14. How fast during a grind: a slower pace never puts back what the grind pulled forward; every game's wait re-spaced.
	MethodInfo respaced = pacerType.GetMethod("Respaced", SP)!;
	DateTime Re(int was, int nowPace, bool pulled) => (DateTime) respaced.Invoke(null, [s0, s0.AddMinutes(20), was, nowPace, pulled])!;
	Check("how fast: pulled forward by a grind, careful keeps the grind's time and brisk still shortens it; not pulled, it's re-spaced as before",
		(Re(2, 0, pulled: true) == s0.AddMinutes(20)) && (Re(0, 2, pulled: true) == s0.AddMinutes(5)) && (Re(2, 0, pulled: false) == s0.AddMinutes(80))
		&& pacerSrc.Contains("foreach (GameState each in _games.Values) {", StringComparison.Ordinal) && pacerSrc.Contains("g.Pulled = true;", StringComparison.Ordinal));
	string appJs = Src("wwwroot/app.js");
	Check("hour lists: the browser's clock and its formatter are asked once, not twice per option on every redraw",
		appJs.Contains("if (hourClock) return hourClock.twelve;", StringComparison.Ordinal) && appJs.Contains("return hourClock.format.format(new Date(2000, 0, 1, h));", StringComparison.Ordinal)
		&& !System.Text.RegularExpressions.Regex.Match(appJs, @"function hourLabel\(h\) \{[\s\S]*?\n\}\n").Value.Contains("new Intl.DateTimeFormat", StringComparison.Ordinal));

	// 7. Bans: only counted once the watch has looked; the most ever seen is kept, so a ban back after a lift isn't new.
	MethodInfo banStep = typeof(GamerFarm.Core.DailyReport).GetMethod("BanStep", SP)!;
	(int? Keep, bool New) Ban(int? nowCount, int? before) => ((int?, bool)) banStep.Invoke(null, [nowCount, before])!;
	Check("daily summary bans: not looked at yet - nothing kept, nothing new; first look - noted, not new; a rise - new; lifted then back - not new",
		(Ban(null, null) == (null, false)) && (Ban(null, 2) == (2, false)) && (Ban(2, null) == (2, false)) && (Ban(3, 2) == (3, true))
		&& (Ban(1, 2) == (2, false)) && (Ban(2, 2) == (2, false)) && (Ban(3, 2).Keep == 3)
		&& Src("Core/DailyReport.cs").Contains("is { CheckedAt: not null, Last: { } bans }", StringComparison.Ordinal));

	// 8. An update the owner skipped isn't "needs a look".
	Type uc = typeof(GamerFarm.Core.UpdateCheck);
	const BindingFlags US = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	PropertyInfo available = uc.GetProperty("Available", US)!;
	object? wasAvailable = available.GetValue(null);
	object? wasSkipped = uc.GetField("_skipped", US)!.GetValue(null);
	object? wasRead = uc.GetField("_skipRead", US)!.GetValue(null);
	void SkipOnly(string? v) { uc.GetField("_skipped", US)!.SetValue(null, v); uc.GetField("_skipRead", US)!.SetValue(null, true); }

	try {
		available.SetValue(null, "v9.9.9");
		SkipOnly("9.9.9");
		bool quiet = ((List<GamerFarm.Core.ReportCard.Row>) typeof(GamerFarm.Core.ReportCard).GetMethod("Attention", US)!.Invoke(null, [new List<GamerFarm.Core.Bot>(), null, DateTime.UtcNow])!).Count == 0;
		SkipOnly(null);
		bool said = ((List<GamerFarm.Core.ReportCard.Row>) typeof(GamerFarm.Core.ReportCard).GetMethod("Attention", US)!.Invoke(null, [new List<GamerFarm.Core.Bot>(), null, DateTime.UtcNow])!).Count == 1;
		Check("summary attention: a new version the owner skipped isn't flagged; one not skipped is", quiet && said);
	} finally {
		available.SetValue(null, wasAvailable);
		uc.GetField("_skipped", US)!.SetValue(null, wasSkipped);
		uc.GetField("_skipRead", US)!.SetValue(null, wasRead);
	}

	// 9 and 10. Hours: no clock format in the explanations (the picker may be a 12-hour one), and full-width digits are no hour.
	string[] hourNames = ["AutoUpdateFromHour", "AutoUpdateUntilHour", "WeeklyReportHour",
		"FarmFromHour", "FarmUntilHour", "SendAroundHour"];
	string TipOf(string n) => (GamerFarm.Config.Settings.FindBot(n) ?? GamerFarm.Config.Settings.Global.First(d => d.Name == n)).Tooltip;
	List<string> withClock = [.. hourNames.Where(n => TipOf(n).Any(char.IsAsciiDigit) || TipOf(n).Contains("24-hour", StringComparison.Ordinal))];
	foreach (string lang in new[] { "de", "es", "fr", "ja", "ko", "pl", "pt-BR", "ru", "tr", "zh-CN" }) {
		using System.Text.Json.JsonDocument pack = System.Text.Json.JsonDocument.Parse(Src($"wwwroot/lang/{lang}.json"));
		withClock.AddRange(hourNames.Where(n => pack.RootElement.GetProperty("settings").GetProperty(n).GetProperty("tip").GetString()!.Any(char.IsAsciiDigit)).Select(n => $"{lang}:{n}"));
	}
	Check("hour settings: no explanation assumes a clock - no 24-hour, no 23 to 5, no 2 means 2am, in English or any pack", withClock.Count == 0, string.Join(", ", withClock));
	bool wideThrew = false;
	int? wide = null, wideClock = null;
	try {
		wide = GamerFarm.Config.Settings.ParseHour("２１");
		wideClock = GamerFarm.Config.Settings.ParseHour("２１:00");
	} catch (FormatException) {
		wideThrew = true;
	}
	Check("hour settings: full-width digits are not an hour, and don't throw", !wideThrew && (wide == null) && (wideClock == null) && (GamerFarm.Config.Settings.ParseHour("21:00") == 21));
}

// ── owner-played baselines, writes never asked, link quotes, old ban files, hour shares ─────────────────────
internal static async Task Block132Async() {
	const BindingFlags SP = BindingFlags.Static | BindingFlags.NonPublic;
	const BindingFlags IP = BindingFlags.Instance | BindingFlags.NonPublic;
	const BindingFlags F = BindingFlags.Instance | BindingFlags.Public;
	Type pacerType = typeof(GamerFarm.Modules.AchievementPacer);
	Type gs = pacerType.GetNestedType("GameState", BindingFlags.NonPublic)!;
	object NewState() => Activator.CreateInstance(gs, nonPublic: true)!;
	T StateOf<T>(object g, string field) => (T) gs.GetField(field, F)!.GetValue(g)!;
	void Set(object g, string field, object? value) => gs.GetField(field, F)!.SetValue(g, value);
	string root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string Src(string rel) => File.ReadAllText(Path.Combine(root, rel)).Replace("\r\n", "\n");

	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-baselines-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		await using var bot = new GamerFarm.Core.Bot("harness-f67", new GamerFarm.Config.BotConfig());
		var pacer = new GamerFarm.Modules.AchievementPacer(bot);
		DateTime now = DateTime.UtcNow;

		// 1. Steam's minutes and ours from the same library read: minutes idled before a stop aren't the owner's.
		Type libType = typeof(GamerFarm.Core.Library);
		void LibraryRead(int minutes, DateTime at) {
			libType.GetField("_byApp", IP)!.SetValue(bot.Library, new Dictionary<uint, GamerFarm.Core.Library.Entry> {
				[70u] = new(70u, "Game", minutes, DateTime.MinValue, 0)
			});
			libType.GetProperty("Ready")!.SetValue(bot.Library, true);
			libType.GetProperty("RefreshedAt")!.SetValue(bot.Library, at);
		}

		MethodInfo noteRead = pacerType.GetMethod("NoteLibraryRead", IP)!;
		MethodInfo stopUntil = pacerType.GetMethod("StopUntil", IP)!;
		MethodInfo ownerOf = pacerType.GetMethod("OwnerPlayed", IP, [gs])!;
		MethodInfo stopOver = pacerType.GetMethod("StopOver", IP)!;
		object g = NewState();
		Set(g, "App", 70u);
		Set(g, "RanMins", 50L);
		((IDictionary) pacerType.GetField("_games", IP)!.GetValue(pacer)!)[70u] = g;

		LibraryRead(1000, now.AddHours(-6));
		noteRead.Invoke(pacer, []);
		Set(g, "RanMins", 140L);   // the app ran it 90 minutes since that read, then it stopped
		stopUntil.Invoke(pacer, [70u, g, now.AddDays(3)]);
		bool baselines = (StateOf<long>(g, "StuckLibMins") == 1000) && (StateOf<long>(g, "StuckOwnMins") == 50);
		LibraryRead(1090, now.AddHours(-1));   // the next read has those 90 minutes on Steam's side
		bool beforeTick = (bool) ownerOf.Invoke(pacer, [g])!;
		noteRead.Invoke(pacer, []);
		bool afterTick = (bool) ownerOf.Invoke(pacer, [g])! || (bool) stopOver.Invoke(pacer, [g, now])!;
		LibraryRead(1150, now);   // and the owner played it an hour
		noteRead.Invoke(pacer, []);
		bool ownerPlayed = (bool) ownerOf.Invoke(pacer, [g])! && (bool) stopOver.Invoke(pacer, [g, now])!;
		Check("pacer stops: 90 minutes the app idled before the stop, counted by the next library read, aren't the owner playing; an hour of his after that is",
			baselines && !beforeTick && !afterTick && ownerPlayed,
			$"baselines {baselines}, before tick {beforeTick}, after tick {afterTick}, owner {ownerPlayed}");

		libType.GetProperty("Ready")!.SetValue(bot.Library, false);
		object early = NewState();
		Set(early, "RanMins", 10L);
		stopUntil.Invoke(pacer, [70u, early, now.AddDays(3)]);
		Check("pacer stops: stopped before the library was read, only its few days end it - no Steam minutes to start from",
			(StateOf<long>(early, "StuckLibMins") == -1) && !(bool) ownerOf.Invoke(pacer, [early])!);

		// 2. A write Steam was never asked about: no strike, not stepped past. Real answers still are.
		MethodInfo turnedDown = pacerType.GetMethod("TurnedDown", SP)!;
		object w = NewState();
		turnedDown.Invoke(null, [w, "ACH_A", GamerFarm.Core.Achievements.Refusal.NotAsked, false, now]);
		bool untouched = (StateOf<Dictionary<string, List<DateTime>>>(w, "Strikes").Count == 0) && (StateOf<string?>(w, "SkipOnce") == null)
			&& (StateOf<Dictionary<string, DateTime>>(w, "Refused").Count == 0);
		turnedDown.Invoke(null, [w, "ACH_A", GamerFarm.Core.Achievements.Refusal.Transient, false, now]);
		bool struck = (StateOf<Dictionary<string, List<DateTime>>>(w, "Strikes")["ACH_A"].Count == 1) && (StateOf<string?>(w, "SkipOnce") == "ACH_A");
		turnedDown.Invoke(null, [w, "ACH_B", GamerFarm.Core.Achievements.Refusal.PutBack, false, now]);
		bool parked = StateOf<Dictionary<string, DateTime>>(w, "Refused").ContainsKey("ACH_B");
		var notConnected = await GamerFarm.Core.Achievements.SetCheckedAsync(bot, new GamerFarm.Core.AchievementSet { AppId = 70, All = [], CrcStats = 0 }, [], true);
		string achSrc = Src("Core/Achievements.cs");
		Check("achievement writes: not asked (not connected, the read before failed, ownership changed) is no strike and no skip; a real refusal still strikes or parks",
			untouched && struck && parked && (notConnected.Refused == GamerFarm.Core.Achievements.Refusal.NotAsked)
			&& (System.Text.RegularExpressions.Regex.Matches(achSrc, @", 0, Refusal\.NotAsked\);").Count == 5)
			&& !achSrc.Contains(", 0, Refusal.Transient);", StringComparison.Ordinal),
			$"untouched {untouched}, struck {struck}, parked {parked}, not connected {notConnected.Refused}");
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		try {
			Directory.Delete(tmpRoot, true);
		} catch (IOException) {
			// left for the temp folder's own clean-up
		}
	}

	// 3. A " in a link's address doesn't end its href.
	string link = (string) typeof(GamerFarm.Core.Notifier).GetMethod("LinkHtml", SP)!.Invoke(null, ["http://a.b/?x=\"y\"&z=<1>"])!;
	Check("telegram links: a quote in the address is &quot; inside href, and the shown text is escaped too",
		(link == "<a href=\"http://a.b/?x=&quot;y&quot;&amp;z=&lt;1&gt;\">http://a.b/?x=\"y\"&amp;z=&lt;1&gt;</a>") && !Src("Core/TelegramCommands.cs").Contains("href=\\\"{Html(url)}\\\"", StringComparison.Ordinal), link);

	// 4. A report file from before only checked accounts were kept: its 0s aren't known, its other counts are.
	MethodInfo bansBefore = typeof(GamerFarm.Core.DailyReport).GetMethod("BansBefore", SP)!;
	Dictionary<string, int>? Before(Dictionary<string, int>? stored, int? format) => (Dictionary<string, int>?) bansBefore.Invoke(null, [stored, format]);
	Dictionary<string, int> stored = new() { ["never"] = 0, ["banned"] = 2 };
	Dictionary<string, int>? oldFile = Before(stored, null), newFile = Before(stored, 2);
	MethodInfo banStep = typeof(GamerFarm.Core.DailyReport).GetMethod("BanStep", SP)!;
	(int? Keep, bool New) Step(int? n, int? before) => ((int?, bool)) banStep.Invoke(null, [n, before])!;
	bool oldNotNew = !Step(1, oldFile!.TryGetValue("never", out int was) ? was : null).New;
	Check("daily summary bans: an old file's 0 is not known (a ban it always had isn't new the first time); its 2 still counts; a new file's 0 is a real 0",
		oldNotNew && !oldFile.ContainsKey("never") && (oldFile["banned"] == 2) && (newFile!["never"] == 0) && (Before(null, null) == null)
		&& Src("Core/DailyReport.cs").Contains("_state.BansFormat = BansFormatNow;", StringComparison.Ordinal));

	// 5. The share of days he was on in an hour never passes every day: the day's weight, top and bottom.
	var habits = new GamerFarm.Modules.OwnerHabits();
	DateTime today = DateTime.Now.Date;

	for (int d = 1; d <= 8; d++) {
		// one sitting at 19:00 and a later, heavier one an hour on - and every other day one running past 5am into a day he didn't start one on
		habits.Add(new GamerFarm.Modules.OwnerHabits.Sitting { Start = today.AddDays(-2 * d).AddHours(19), Minutes = 60, App = 730 }, DateTime.Now);
		habits.Add(new GamerFarm.Modules.OwnerHabits.Sitting { Start = today.AddDays(-2 * d).AddHours(20).AddMinutes(30), Minutes = 60, App = 730 }, DateTime.Now);
		habits.Add(new GamerFarm.Modules.OwnerHabits.Sitting { Start = today.AddDays(-2 * d).AddDays(1).AddHours(3), Minutes = 180, App = 730 }, DateTime.Now);
	}

	double[] hourShares = habits.Picture(DateTime.Now, 3).HourShare;
	Check("learning: no hour is on more than every day, whatever the sittings' ages and however late they run; hours on every day are all of them",
		hourShares.All(static s => s is >= 0 and <= 1) && (Math.Abs(hourShares[19] - 1) < 1e-9) && (Math.Abs(hourShares[5] - 1) < 1e-9) && (hourShares[12] == 0),
		string.Join(" ", hourShares.Select(static s => s.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))));
}
}
