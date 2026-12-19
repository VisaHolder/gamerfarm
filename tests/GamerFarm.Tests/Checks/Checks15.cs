using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── software (ShareX, OBS Studio, Godot, Blender) - found, owned, listed, and the night names every item ─────────
internal static async Task Block226Async() {
	const BindingFlags EI = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
	const BindingFlags ES = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
	Type eLibT = typeof(GamerFarm.Core.Library);
	var eOwn = new GamerFarm.Core.AppOwnership(DateTime.UtcNow.AddYears(-1), false, true, false, true);
	var eLicences = new Dictionary<uint, GamerFarm.Core.AppOwnership> {
		[730] = eOwn, [440] = eOwn, [590830] = eOwn, [400040] = eOwn, [1905180] = eOwn, [404790] = eOwn, [365670] = eOwn,
		[12345] = eOwn,                                   // a DLC
		[480] = eOwn,                                     // Spacewar
		[999001] = eOwn with { Own = false },             // a family member's software
		[999002] = eOwn with { Permanent = false }        // a free weekend's tool
	};
	var eKinds = new Dictionary<uint, (string Type, string Name)> {
		[400040] = ("Application", "ShareX"), [1905180] = ("Application", "OBS Studio"), [404790] = ("Application", "Godot Engine"),
		[365670] = ("Tool", "Blender"), [12345] = ("DLC", "Some DLC"), [480] = ("Game", "Spacewar"), [999001] = ("Application", "Borrowed app"), [999002] = ("Tool", "Trial tool")
	};
	var ePicked = (System.Collections.IEnumerable) eLibT.GetMethod("PickSoftware", ES)!.Invoke(null,
		[eLicences, new uint[] { 730, 440, 590830 }, eKinds, new Dictionary<uint, int> { [400040] = 600 }])!;
	List<string> ePickedNames = [.. ePicked.Cast<GamerFarm.Core.Library.SoftwareEntry>().Select(static s => s.Name).Order()];
	Check("software: the account's own software and tools, for good - not games, DLC, Spacewar, a family member's or a free weekend's",
		ePickedNames.SequenceEqual(["Blender", "Godot Engine", "OBS Studio", "ShareX"]), string.Join(",", ePickedNames));

	string eRealRoot = GamerFarm.Config.ConfigStore.Root;
	string eTmpRoot = Path.Combine(Path.GetTempPath(), "nf-software-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(eTmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(eTmpRoot);

	try {
		var eMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var eBots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(eMgr)!;
		var eCfg = new GamerFarm.Config.BotConfig { LegitMode = true, IncludeFamilyLibrary = true, OfflineIdleAtNight = true,
			OfflineIdleGames = [730, 440, 590830, 1808500, 400040, 1905180, 404790, 365670] };
		var eBot = new GamerFarm.Core.Bot("e-night", eCfg);
		var eMode = new GamerFarm.Modules.HumanMode(eBot);
		eBot.AddModule(eMode);
		eBots["e-night"] = eBot;
		List<GamerFarm.Core.Library.Entry> eGames = [
			new(730, "Counter-Strike 2", 90000, DateTime.MinValue, 0), new(440, "Team Fortress 2", 50000, DateTime.MinValue, 0),
			new(590830, "sbox", 600, DateTime.MinValue, 0), new(1808500, "ARC Raiders", 19104, DateTime.MinValue, 76561190000000101UL)];
		eLibT.GetField("_games", EI)!.SetValue(eBot.Library, eGames);
		eLibT.GetField("_byApp", EI)!.SetValue(eBot.Library, eGames.ToDictionary(static e => e.AppId));
		eLibT.GetProperty("Ready")!.SetValue(eBot.Library, true);
		typeof(GamerFarm.Core.Bot).GetField("_appOwnedSince", EI)!.SetValue(eBot, eLicences);

		// Read along with the library, from fakes of Steam's licences and app info - asked once a run for each app.
		int eAsked = 0;
		eLibT.GetProperty("LicenceFeed", EI)!.SetValue(eBot.Library,
			(Func<Task<IReadOnlyDictionary<uint, GamerFarm.Core.AppOwnership>>>) (() => Task.FromResult<IReadOnlyDictionary<uint, GamerFarm.Core.AppOwnership>>(eLicences)));
		eLibT.GetProperty("AppInfoFeed", EI)!.SetValue(eBot.Library, (Func<List<uint>, CancellationToken, Task<Dictionary<uint, (string Type, string Name)>>>) ((apps, _) => {
			eAsked += apps.Count;
			return Task.FromResult(apps.Where(eKinds.ContainsKey).ToDictionary(static a => a, a => eKinds[a]));
		}));
		MethodInfo eReadSoft = eLibT.GetMethod("ReadSoftwareAsync", EI)!;
		await (Task) eReadSoft.Invoke(eBot.Library, [eGames, CancellationToken.None])!;
		int eFirstAsk = eAsked;
		await (Task) eReadSoft.Invoke(eBot.Library, [eGames, CancellationToken.None])!;
		Check("software: the library holds it, with names, apart from the games", (eBot.Library.Software.Count == 4)
			&& (eBot.Library.FindSoftware(400040)?.Name == "ShareX") && (eBot.Library.Find(400040) == null) && (eBot.Library.Games.Count == 4));
		Check("software: Steam's app info is asked once a run per app, not on every library read", (eFirstAsk > 0) && (eAsked == eFirstAsk), $"{eFirstAsk} then {eAsked}");
		Check("software: what it holds - a game, a family game, software, something else, nothing",
			(eBot.Library.Holds(730) == GamerFarm.Core.Library.Holding.Game) && (eBot.Library.Holds(1808500) == GamerFarm.Core.Library.Holding.Family)
			&& (eBot.Library.Holds(365670) == GamerFarm.Core.Library.Holding.Software) && (eBot.Library.Holds(12345) == GamerFarm.Core.Library.Holding.Other)
			&& (eBot.Library.Holds(777777) == GamerFarm.Core.Library.Holding.No));

		string eOwns = await Commands.RunAsync(eMgr, "owns 400040");
		Check("owns: software is reported, not 'nobody owns it'", eOwns.Contains("ShareX (software)  (400040)", StringComparison.Ordinal)
			&& eOwns.Contains("e-night        never played (software)", StringComparison.Ordinal) && !eOwns.Contains("nobody owns it", StringComparison.Ordinal), eOwns);
		string eByName = await Commands.RunAsync(eMgr, "owns blender");
		Check("owns: found by name too, marked as software", eByName.Contains("Blender (software)  (365670)", StringComparison.Ordinal) && eByName.Contains("never played (software)", StringComparison.Ordinal), eByName);
		string eNobody = await Commands.RunAsync(eMgr, "owns 777777");
		Check("owns: an app nobody holds still says so", eNobody.Contains("nobody owns it", StringComparison.Ordinal), eNobody);

		string eSet = await Commands.RunAsync(eMgr, "set e-night OfflineIdleGames 730, 777777");
		Check("set: an appID the account holds no licence for goes on, with a plain warning",
			(eCfg.OfflineIdleGames.Count == 2) && eSet.Contains("e-night doesn't own app 777777 - add it to its Steam library first, or idling it banks nothing", StringComparison.Ordinal), eSet);
		string eSetOwned = await Commands.RunAsync(eMgr, "set e-night OfflineIdleGames 730, 440, 590830, 1808500, 400040, 1905180, 404790, 365670");
		Check("set: nothing owned is warned about (software and the family game included)", !eSetOwned.Contains("doesn't own", StringComparison.Ordinal), eSetOwned);
		string eSetBlack = await Commands.RunAsync(eMgr, "set e-night BlacklistedGames 777777");
		Check("set: a never-play list isn't warned about", !eSetBlack.Contains("doesn't own", StringComparison.Ordinal), eSetBlack);
		eCfg.BlacklistedGames = [];

		// The night: ARC Raiders' only copy in use - left out and said why; every other item named, software marked.
		eLibT.GetMethod("NoteFamilyRunning", EI)!.Invoke(eBot.Library,
			[new List<(uint, IEnumerable<(ulong, ulong)>)> { (1808500u, new List<(ulong, ulong)> { (76561190000000201UL, 76561190000000101UL) }) }]);
		eLibT.GetProperty("Family", EI)!.SetValue(eBot.Library, new FakeFamily());
		Check("night: the family game in use is left out, and only one game banks", eMode.NightGameCount == 1, $"{eMode.NightGameCount}");
		var eOut = eMode.NightLeftOut();
		Check("night: the reason names the game and why - the family one, and the rest as one at a time", (eOut.Count == 7)
			&& eOut.Any(static o => (o.App == 1808500) && (o.Why.ToEnglish() == "ARC Raiders left out - someone in your Steam Family is playing it (back 20 min after they stop)"))
			&& eOut.Where(static o => o.App != 1808500).All(static o => o.Why.ToEnglish().EndsWith("left out - human mode idles one game at a time", StringComparison.Ordinal)),
			string.Join(" | ", eOut.Select(static o => o.Why.ToEnglish())));
		string eItems = eMode.NightItems();
		Check("night: the one item is named", eItems == "Counter-Strike 2", eItems);
		typeof(GamerFarm.Modules.HumanMode).GetField("_phase", EI)!.SetValue(eMode, GamerFarm.Modules.HumanMode.Phase.NightIdle);
		string eStatus = eMode.Status;
		Check("night status: lists each item and the game left out with why",
			eStatus.StartsWith("asleep, banking hours quietly on Counter-Strike 2 ", StringComparison.Ordinal)
			&& eStatus.Contains(" · ARC Raiders left out - someone in your Steam Family is playing it (back 20 min after they stop)", StringComparison.Ordinal), eStatus);
		string eHuman = await Commands.RunAsync(eMgr, "human e-night");
		Check("human: the night's items and the left-out game with why", eHuman.Contains("overnight   Counter-Strike 2", StringComparison.Ordinal) && !eHuman.Contains("overnight   Counter-Strike 2, ", StringComparison.Ordinal)
			&& eHuman.Contains("ARC Raiders left out - someone in your Steam Family is playing it", StringComparison.Ordinal), eHuman);
		string eConfig = await Commands.RunAsync(eMgr, "config e-night");
		Check("config: says it too", eConfig.Contains("ARC Raiders left out - someone in your Steam Family is playing it", StringComparison.Ordinal), eConfig);

		// The other rules say why as well.
		eCfg.BlacklistedGames = [440];
		eCfg.OfflineIdleGames = [.. eCfg.OfflineIdleGames, 777777];
		List<string> eWhy = [.. eMode.NightLeftOut().Select(static o => o.Why.ToEnglish())];
		Check("night: a never-touch game and an unowned one are named too",
			eWhy.Contains("Team Fortress 2 left out - it's on \"Never play these games\"")
			&& eWhy.Contains("app 777777: this account doesn't own it, so idling it banks nothing - add it to its Steam library first"), string.Join(" | ", eWhy));
		eCfg.BlacklistedGames = [];
		eCfg.IncludeFamilyLibrary = false;
		Check("night: shared games off - the family game is left out and says which setting",
			eMode.NightLeftOut().Any(static o => o.Why.ToEnglish() == "ARC Raiders left out - it's a family game and \"Include family-shared games\" is off"));
		eCfg.IncludeFamilyLibrary = true;

		// Nobody in the family on it any more, 21 minutes ago: it's back.
		eLibT.GetMethod("NoteFamilyRunning", EI)!.Invoke(eBot.Library, [new List<(uint, IEnumerable<(ulong, ulong)>)>()]);
		var eFree = (System.Collections.IDictionary) eLibT.GetField("_freeSince", EI)!.GetValue(eBot.Library)!;
		foreach (object k in eFree.Keys.Cast<object>().ToList()) {
			eFree[k] = DateTime.UtcNow.AddMinutes(-21);
		}
		Check("night: 20 minutes after they stop, the family game is no longer held for the family (one game at a time still holds)",
			eMode.NightLeftOut().Where(static o => o.App == 1808500).All(static o => o.Why.ToEnglish() == "ARC Raiders left out - human mode idles one game at a time"));

		string eHost = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Web", "WebHost.cs"));
		string eJs = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot", "app.js"));
		Check("dashboard: the game lists' library has the software, marked, and the search shows it as '(software)'",
			eHost.Contains("bot.Library.Software.Select(static s => new { s.AppId, s.Name, Minutes = s.MinutesPlayed, Shared = false, Software = true })", StringComparison.Ordinal)
			&& eJs.Contains("soft: !!g.Software", StringComparison.Ordinal) && eJs.Contains("g.soft ? tf('{0} (software)', g.name) : g.name", StringComparison.Ordinal));
		Check("dashboard: an appID typed into an idle list that the account doesn't own warns plainly",
			eHost.Contains("app.MapGet(\"/api/bots/{name}/owns\"", StringComparison.Ordinal)
			&& eJs.Contains("warnIfNotOwned(name, id);", StringComparison.Ordinal)
			&& eJs.Contains("\"{0} doesn't own {1} - add it to its Steam library first, or idling it banks nothing\"", StringComparison.Ordinal));
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(eRealRoot);

		TestTemp.Gone(eTmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── the settings - each with a plain description, in its own group, and 'help' explains them ───────────────────
internal static async Task Block227Async() {
	var eBorrow = GamerFarm.Config.Settings.FindBot("BorrowFamilyCopy");
	var eWait = GamerFarm.Config.Settings.FindBot("FamilyWaitMinutes");
	Check("settings: borrow a family copy - a switch in the Steam Family part, shown once family-shared games are on",
		(eBorrow != null) && (eBorrow.Kind == GamerFarm.Config.SettingKind.Bool) && (eBorrow.Part == "Steam Family") && (eBorrow.ShowWhen == "IncludeFamilyLibrary=true"));
	Check("settings: the wait after a family member stops - minutes, 0 to 240, advanced, with an example",
		(eWait != null) && eWait.Advanced && (eWait.Min == 0) && (eWait.Max == 240) && (GamerFarm.Config.Settings.UnitOf(eWait) == "minutes") && eWait.Tooltip.Contains("e.g. 20", StringComparison.Ordinal));
	string eHelp = await Commands.RunAsync(new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false }), "help FamilyWaitMinutes");
	Check("settings: 'help FamilyWaitMinutes' explains it", eHelp.Contains("left alone after someone in your Steam Family stops playing it", StringComparison.Ordinal), eHelp);
}

// ── software anywhere a game goes - OBS as the main game, in the day's sittings, hour targets; never farmed or hunted ──
internal static void Block228() {
	const BindingFlags EI = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
	Type eLibT = typeof(GamerFarm.Core.Library);
	Type eHumT = typeof(GamerFarm.Modules.HumanMode);
	var eCfg = new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "1905180:70, 730:30", PureMainDayChancePct = 0 };
	var eBot = new GamerFarm.Core.Bot("e-soft-day", eCfg);
	var eMode = new GamerFarm.Modules.HumanMode(eBot);
	eBot.AddModule(eMode);
	List<GamerFarm.Core.Library.Entry> eGames = [new(730, "Counter-Strike 2", 90000, DateTime.MinValue, 0), new(440, "Team Fortress 2", 300, DateTime.MinValue, 0)];
	eLibT.GetField("_games", EI)!.SetValue(eBot.Library, eGames);
	eLibT.GetField("_byApp", EI)!.SetValue(eBot.Library, eGames.ToDictionary(static e => e.AppId));
	eLibT.GetProperty("Ready")!.SetValue(eBot.Library, true);
	eLibT.GetField("_software", EI)!.SetValue(eBot.Library, new Dictionary<uint, GamerFarm.Core.Library.SoftwareEntry> {
		[1905180] = new(1905180, "OBS Studio", 120000), [400040] = new(400040, "ShareX", 600), [365670] = new(365670, "Blender", 0)
	});
	GamerFarm.Core.GameNames.Learn(1905180, "OBS Studio");
	void ESet(string field, object value) => eHumT.GetField(field, EI)!.SetValue(eMode, value);
	ESet("_mainSharePct", 70);
	ESet("_firstSessionOfDay", false);
	ESet("_otherBudget", 1_000_000);
	ESet("_targetMinutes", 1_000_000);
	MethodInfo ePick = eHumT.GetMethod("PickGame", EI)!;
	int eObs = 0, eCs = 0;
	for (int i = 0; i < 4000; i++) {
		uint got = (uint) ePick.Invoke(eMode, [])!;
		eObs += got == 1905180 ? 1 : 0;
		eCs += got == 730 ? 1 : 0;
	}
	Check("software: OBS Studio as human mode's main game - it's the main game, and the day's sittings are mostly on it",
		(eMode.Rotation.Count == 2) && (eMode.Rotation[0].Game == 1905180) && (eMode.MainGameId == 1905180) && (eObs > eCs) && (eCs > 0) && (eObs + eCs == 4000), $"OBS {eObs}, CS2 {eCs}");

	eCfg.GameWeights = "730:70, 400040:30";
	int eShareX = 0;
	for (int i = 0; i < 4000; i++) {
		eShareX += (uint) ePick.Invoke(eMode, [])! == 400040 ? 1 : 0;
	}
	Check("software: ShareX as a side game gets day sittings like any side game", eShareX > 0, $"{eShareX}");

	// Hours on software count like a game's: an hour target on it, from Steam's own minutes.
	eCfg.HourTargets = "1905180:3000";
	Check("software: its hours are read like a game's (Steam's own total)", eBot.Library.MinutesOn(1905180) == 120000);
	List<string> eReport = eMode.TargetReport();
	Check("software: an hour target on it is followed, not 'not in this account's library'",
		(eReport.Count == 1) && !eReport[0].Contains("not in this account's library", StringComparison.Ordinal) && eReport[0].StartsWith("OBS Studio: ", StringComparison.Ordinal), string.Join(" | ", eReport));
	eCfg.HourTargets = "";

	// Banking overnight with nothing chosen: its most-used software counts among the most played - only software really used.
	eCfg.OfflineIdleAtNight = true;
	eCfg.OfflineIdleTopGames = 3;
	Check("software: the night's 'most played' picks take software it really uses, never one it never opened",
		eMode.NightPicked.SequenceEqual<uint>([1905180, 730, 400040]) && eMode.NightPickedNames(eMode.NightPicked).Contains("OBS Studio (software)", StringComparison.Ordinal),
		string.Join(",", eMode.NightPicked));
	Check("software: CanPlay - a game or software, not something it doesn't have",
		eBot.Library.CanPlay(730) && eBot.Library.CanPlay(365670) && !eBot.Library.CanPlay(777777));

	// Achievements: a picked hunting list with software in it drops the software cleanly (it has none) and keeps the game.
	eCfg.UnlockAchievements = true;
	eCfg.AchievementBoost = 1;
	eCfg.AchievementBoostGames = [1905180, 440];
	var eBoost = new GamerFarm.Modules.AchievementBoost(eBot);
	eBot.AddModule(eBoost);
	var eTargets = (List<uint>) typeof(GamerFarm.Modules.AchievementBoost).GetMethod("Targets", EI)!.Invoke(eBoost, [])!;
	Check("software: the achievement hunt skips software without a fuss, the game stays", eTargets.SequenceEqual<uint>([440]), string.Join(",", eTargets));
	Check("software: the hunt's own library is games only - software never joins the 'all single-player' hunt",
		!eBot.Library.Games.Any(static g => g.AppId is 1905180 or 400040 or 365670));

	// Card farming: only games farm. Its "not a game" check goes by the games list, so software (never a game there) is
	// dropped the same way a sale badge is; and software never has a badge with drops anyway.
	string eFarmSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "CardFarmer.cs"));
	Check("software: card farming stays games-only (its non-game check reads the games list, not software)",
		eFarmSrc.Contains("if (facts is { IsGame: false } && (Bot.Library.Find(app) == null)) {", StringComparison.Ordinal)
		&& !eFarmSrc.Contains("CanPlay(", StringComparison.Ordinal));
	var eFarmer = new GamerFarm.Modules.CardFarmer(eBot);
	eBot.AddModule(eFarmer);
	var eQueue = (List<GamerFarm.Modules.FarmTarget>) typeof(GamerFarm.Modules.CardFarmer).GetField("_queue", EI)!.GetValue(eFarmer)!;
	Check("software: nothing about software ever reaches the card queue", eQueue.All(static q => q.AppId is not (1905180 or 400040 or 365670)));

	// The dashboard's pickers: the setup picker's "most played" and every game list mark software.
	string eHost = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Web", "WebHost.cs"));
	string eJs = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot", "app.js"));
	Check("software: the first-run picker's most played has used software, and every game label marks it",
		eHost.Contains("bot.Library.Software.Where(static s => s.MinutesPlayed > 0).Select(static s => new { s.AppId, s.Name, Minutes = s.MinutesPlayed, Software = true })", StringComparison.Ordinal)
		&& eJs.Contains("const gameLabel = (id) => SOFTWARE.has(Number(id))", StringComparison.Ordinal)
		&& eJs.Contains("g.Software ? tf('{0} (software)', g.Name)", StringComparison.Ordinal)
		&& eJs.Contains("const OWN_CHECKED = new Set(['IdleGames', 'OfflineIdleGames', 'GameWeights', 'GameWeightsMain']);", StringComparison.Ordinal));
}

// ── the day's sittings - a family game somebody is on is never taken, even as the only game; a free copy is borrowed ─
internal static async Task Block229Async() {
	const BindingFlags EI = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
	const ulong eAlice = 76561190000000401UL, eBob = 76561190000000402UL, eCarol = 76561190000000403UL;
	Type eLibT = typeof(GamerFarm.Core.Library);
	Type eHumT = typeof(GamerFarm.Modules.HumanMode);
	var eCfg = new GamerFarm.Config.BotConfig { LegitMode = true, IncludeFamilyLibrary = true, GameWeights = "1808500:70, 730:30", PureMainDayChancePct = 0 };
	var eBot = new GamerFarm.Core.Bot("e-day-family", eCfg);
	var eMode = new GamerFarm.Modules.HumanMode(eBot);
	eBot.AddModule(eMode);
	List<GamerFarm.Core.Library.Entry> eGames = [new(730, "Counter-Strike 2", 90000, DateTime.MinValue, 0), new(1808500, "ARC Raiders", 19104, DateTime.MinValue, eAlice)];
	eLibT.GetField("_games", EI)!.SetValue(eBot.Library, eGames);
	eLibT.GetField("_byApp", EI)!.SetValue(eBot.Library, eGames.ToDictionary(static e => e.AppId));
	eLibT.GetProperty("Ready")!.SetValue(eBot.Library, true);
	eLibT.GetField("_copyOwners", EI)!.SetValue(eBot.Library, new Dictionary<uint, ulong[]> { [1808500] = [eAlice] });
	var eFake = new FakeFamily();
	eLibT.GetProperty("Family", EI)!.SetValue(eBot.Library, eFake);
	MethodInfo eNote = eLibT.GetMethod("NoteFamilyRunning", EI)!;
	void EPush(params (uint App, ulong Member, ulong Owner)[] playing) =>
		eNote.Invoke(eBot.Library, [playing.GroupBy(static p => p.App).Select(static g => (g.Key, (IEnumerable<(ulong, ulong)>) g.Select(static p => (p.Member, p.Owner)).ToList())).ToList()]);
	foreach ((string f, object v) in new (string, object)[] { ("_mainSharePct", 70), ("_firstSessionOfDay", false), ("_otherBudget", 1_000_000), ("_targetMinutes", 1_000_000) }) {
		eHumT.GetField(f, EI)!.SetValue(eMode, v);
	}
	MethodInfo ePick = eHumT.GetMethod("PickGame", EI)!;
	int EArcPicks() {
		int n = 0;
		for (int i = 0; i < 2000; i++) {
			n += (uint) ePick.Invoke(eMode, [])! == 1808500 ? 1 : 0;
		}
		return n;
	}

	Check("day: a free family game is the main game as set", (eMode.Rotation[0].Game == 1808500) && (EArcPicks() > 0));
	EPush((1808500, eCarol, eAlice));
	Check("day: someone in the family on its only copy - no sitting on it, CS2 carries the day", (EArcPicks() == 0) && eMode.Rotation.All(static w => w.Game != 1808500));
	Check("day: 'human' says why", eMode.DayFamilyReport().SequenceEqual(["today       ARC Raiders left out - someone in your Steam Family is playing it (back 20 min after they stop)"]),
		string.Join(" | ", eMode.DayFamilyReport()));
	eCfg.GameWeights = "1808500:100";
	Check("day: not even as the only game - it would take their copy", (eMode.Rotation.Count == 0) && ((uint) ePick.Invoke(eMode, [])! == 0));
	eCfg.GameWeights = "1808500:70, 730:30";

	// Bob owns it too, and his copy is free: the next sitting pick switches to it, and it's back in the day.
	eLibT.GetField("_copyOwners", EI)!.SetValue(eBot.Library, new Dictionary<uint, ulong[]> { [1808500] = [eAlice, eBob] });
	ePick.Invoke(eMode, []);
	if (eLibT.GetProperty("LastBorrow", EI)!.GetValue(eBot.Library) is Task eT) {
		await eT.WaitAsync(TimeSpan.FromSeconds(10));
	}
	Check("day: another member's free copy is borrowed for the day's sittings", eFake.Sets.SequenceEqual([(4242UL, 1808500u, eBob)]) && (EArcPicks() > 0) && (eMode.DayFamilyReport().Count == 0),
		string.Join(",", eFake.Sets));
}

// ── Steam Points into levels: saved real Points Shop answers, a fake Steam, nothing ever really bought ──────
internal static async Task Block230Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-points-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		string pts = Path.Combine(AppContext.BaseDirectory, "samples", "points");
		string Sample(string name) => File.ReadAllText(Path.Combine(pts, name));
		DateTime now = new(2026, 10, 11, 20, 0, 0, DateTimeKind.Utc);
		string badgesJson = Sample("query-badges.json"), mixedJson = Sample("query-mixed.json");
		string inv5 = Sample("inventory-level5.json"), invNone = Sample("inventory-none.json"), invNoLevel = Sample("inventory-nolevel.json");

		// ── reading Steam's answers ──
		var badges = GamerFarm.Modules.PointsShop.ParseBadges(badgesJson, now)!;
		Check("points shop: the real answer has two badges with levels for points, the 2026 one is the current seasonal badge",
			(badges.Count == 2) && badges[0].Current && (badges[0].DefId == 3094368) && (badges[0].AppId == 4844660) && !badges[1].Current && (badges[1].DefId == 295126),
			string.Join(", ", badges.Select(b => $"{b.DefId}:{b.Name}:{b.Current}")));
		Check("points shop: 1,000 points a level, 40 levels, named as the shop names it",
			(badges[0].CostPerLevel == 1000) && (badges[0].MaxLevel == 40) && (badges[0].Name == "Summer Collection - 2026") && (badges[0].ItemType == 1));
		var mixed = GamerFarm.Modules.PointsShop.ParseBadges(mixedJson, now)!;
		Check("points shop: emoticons, backgrounds, profile items, bundles, ended/inactive/not-yet badges and a 0-point badge are never offered",
			mixed.Select(b => b.DefId).OrderBy(d => d).SequenceEqual(new uint[] { 295126, 3094368 }) && (mixed.Single(b => b.Current).DefId == 3094368),
			string.Join(", ", mixed.Select(b => b.DefId)));
		Check("points shop: something that isn't an answer reads as unknown, not as an empty shop",
			(GamerFarm.Modules.PointsShop.ParseBadges("<html>busy</html>", now) == null) && (GamerFarm.Modules.PointsShop.ParseBadges("", now) == null)
			&& (GamerFarm.Modules.PointsShop.ParseBadges("{\"response\":{}}", now)!.Count == 0));
		var lv5 = GamerFarm.Modules.PointsShop.ParseLevels(inv5);
		Check("badge level: read from the item's level attribute (2), sent as text", (lv5 != null) && (lv5[(4844660u, 1u)] == 5), lv5 == null ? "null" : string.Join(",", lv5));
		Check("badge level: nothing owned is level 0 (an empty list)", GamerFarm.Modules.PointsShop.ParseLevels(invNone)!.Count == 0);
		Check("badge level: an owned badge with no level is unknown (-1), not 0; no answer at all is unknown too",
			(GamerFarm.Modules.PointsShop.ParseLevels(invNoLevel)?[(4844660u, 1u)] == -1) && (GamerFarm.Modules.PointsShop.ParseLevels(null) == null) && (GamerFarm.Modules.PointsShop.ParseLevels("nope") == null));
		Check("badge level: another item of the same app with no level (a profile item) doesn't make the badge unknown", lv5 != null && lv5[(4844660u, 87u)] == -1);

		// ── the plan ──
		GamerFarm.Config.BotConfig Robot() => new() { LegitMode = false };
		GamerFarm.Modules.PointsPlan Plan(GamerFarm.Config.BotConfig cfg, long balance, string inv, long weekSpent = 0, string? shop = null) =>
			GamerFarm.Modules.PointsPlan.Make(cfg, balance, GamerFarm.Modules.PointsShop.ParseBadges(shop ?? badgesJson, now)!, GamerFarm.Modules.PointsShop.ParseLevels(inv), weekSpent);

		var p1686 = Plan(Robot(), 1686, inv5);
		Check("plan: 1,686 points keeping 1,000 buys nothing (one level is 1,000) and says why",
			(p1686.Steps.Count == 0) && (p1686.Spare == 686) && p1686.Notes.Any(n => n.Contains("1,000 points", StringComparison.Ordinal)), string.Join(" | ", p1686.Notes));
		var p5000 = Plan(Robot(), 5000, inv5);
		Check("plan: 5,000 points, keep 1,000, 3,000 a week: 3 levels of the seasonal badge, 5 to 8, for 3,000 (+300 XP)",
			(p5000.Steps.Count == 1) && (p5000.Steps[0].Badge.DefId == 3094368) && (p5000.Steps[0].From == 5) && (p5000.Steps[0].Levels == 3) && (p5000.Cost == 3000) && (p5000.Xp == 300),
			string.Join(" | ", p5000.Steps.Select(s => $"{s.Badge.DefId} {s.From}+{s.Levels}")));
		Check("plan: the weekly limit counts what was spent in the last 7 days", Plan(Robot(), 50000, inv5, weekSpent: 2000).Steps.Single().Levels == 1);
		Check("plan: a weekly limit of 0 spends nothing", Plan(new GamerFarm.Config.BotConfig { PointsWeeklyCap = 0 }, 50000, inv5).Steps.Count == 0);
		Check("plan: never below \"Always keep at least\"", Plan(new GamerFarm.Config.BotConfig { PointsKeepAtLeast = 4500, PointsWeeklyCap = 100000 }, 6000, inv5).Cost == 1000);
		Check("plan: stops at \"Stop each badge at level\"", Plan(new GamerFarm.Config.BotConfig { PointsBadgeMaxLevel = 6, PointsWeeklyCap = 100000 }, 50000, inv5).Steps.Single().Levels == 1);
		string inv40 = inv5.Replace("\"value\": \"5\"", "\"value\": \"40\"", StringComparison.Ordinal);
		var p40 = Plan(new GamerFarm.Config.BotConfig { PointsWeeklyCap = 100000 }, 50000, inv40);
		Check("plan: a badge at its last level gets nothing more, and older badges stay off by default",
			(p40.Steps.Count == 0) && p40.Notes.Any(n => n.Contains("already at level 40", StringComparison.Ordinal)), string.Join(" | ", p40.Notes));
		var pOld = Plan(new GamerFarm.Config.BotConfig { PointsWeeklyCap = 100000, PointsBuyOlderBadges = true }, 50000, inv40);
		Check("plan: with older badges allowed, the 2024 one comes after the seasonal one is done",
			(pOld.Steps.Count == 1) && (pOld.Steps[0].Badge.DefId == 295126) && (pOld.Steps[0].From == 0) && (pOld.Steps[0].Levels == 40));
		Check("plan: with the seasonal badge switched off nothing is bought",
			Plan(new GamerFarm.Config.BotConfig { PointsBuySeasonalBadge = false, PointsWeeklyCap = 100000 }, 50000, inv5).Steps.Count == 0);
		Check("plan: an unknown level buys nothing - not even an older badge in its place",
			(Plan(new GamerFarm.Config.BotConfig { PointsWeeklyCap = 100000 }, 50000, invNoLevel).Steps.Count == 0)
			&& (Plan(new GamerFarm.Config.BotConfig { PointsWeeklyCap = 100000, PointsBuyOlderBadges = true }, 50000, invNoLevel).Steps.Count == 0));
		Check("plan: with nothing on sale it says so plainly",
			Plan(Robot(), 50000, invNone, shop: "{\"response\":{\"definitions\":[]}}").Notes.Single().Contains("nothing in the Points Shop gives levels", StringComparison.Ordinal));

		// ── the defaults ──
		Check("defaults: no account spends on levels by default, robot or human-mode, and neither may before 'points ok'",
			!new GamerFarm.Config.BotConfig().SpendPoints && !new GamerFarm.Config.BotConfig { LegitMode = true }.SpendPoints
			&& !new GamerFarm.Config.BotConfig().PointsOk && (new GamerFarm.Config.BotConfig().PointsKeepAtLeast == 1000));
		var flip = new GamerFarm.Config.BotConfig { SpendPoints = true };
		flip.LegitMode = true;
		GamerFarm.Config.Settings.ApplyLegitMode(flip, wasLegit: false);
		bool keptWhenHuman = flip.SpendPoints;
		var flipOff = new GamerFarm.Config.BotConfig { LegitMode = true };
		flipOff.LegitMode = false;
		GamerFarm.Config.Settings.ApplyLegitMode(flipOff, wasLegit: true);
		Check("defaults: switching human mode on or off never changes spending - it only goes on or off through its own switch",
			keptWhenHuman && !flipOff.SpendPoints);
		var fileCfg = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>("{\"LegitMode\":true}")!;
		Check("defaults: an account file from before 1.8.0 (human mode, no Steam Points keys) doesn't spend", !fileCfg.SpendPoints && !fileCfg.PointsOk);

		// ── the module, against a fake Steam ──
		async Task<(GamerFarm.Modules.PointsSpender.Result Result, FakePointsSteam Steam, GamerFarm.Core.Bot Bot, GamerFarm.Modules.PointsSpender Spender)> Look(
			GamerFarm.Config.BotConfig cfg, GamerFarm.Modules.PointsSpender.Mode mode, long balance = 5000, string? inv = null, Action<FakePointsSteam>? setup = null, string? name = null) {
			var bot = new GamerFarm.Core.Bot(name ?? "pts-" + Guid.NewGuid().ToString("N")[..6], cfg);
			var steam = new FakePointsSteam { Balance = balance, Badges = badgesJson, Levels = inv ?? inv5 };
			setup?.Invoke(steam);
			var spender = new GamerFarm.Modules.PointsSpender(bot, steam);
			var result = await spender.LookAsync(mode, CancellationToken.None);
			return (result, steam, bot, spender);
		}

		var preview = await Look(new GamerFarm.Config.BotConfig { PointsOk = true }, GamerFarm.Modules.PointsSpender.Mode.Preview);
		Check("preview: shows the plan and never buys, even on an account with 'points ok'",
			(preview.Steam.Bought.Count == 0) && (preview.Result.Plan?.Steps.Count == 1) && GamerFarm.Modules.PointsLedger.Approved(preview.Bot));
		var noOk = await Look(new GamerFarm.Config.BotConfig(), GamerFarm.Modules.PointsSpender.Mode.Auto);
		var noOkNow = await Look(new GamerFarm.Config.BotConfig(), GamerFarm.Modules.PointsSpender.Mode.Now);
		Check("first run: without 'points ok' the account's own look and a 'points spend' buy nothing - preview only",
			(noOk.Steam.Bought.Count == 0) && noOk.Result.WaitingForOk && (noOkNow.Steam.Bought.Count == 0) && noOkNow.Result.WaitingForOk);
		Check("first run: the command reply says how to turn it on",
			Commands.PointsSaid(noOkNow.Bot, GamerFarm.Modules.PointsSpender.Mode.Now, noOkNow.Result).Any(l => l.Contains("nothing is spent while spending is off. 'points on", StringComparison.Ordinal)));

		var buy = await Look(new GamerFarm.Config.BotConfig { PointsOk = true }, GamerFarm.Modules.PointsSpender.Mode.Now, name: "pts-buyer");
		Check("after 'points ok': buys exactly the plan - one call, the seasonal badge, 3 more levels",
			(buy.Steam.Bought.Count == 1) && (buy.Steam.Bought[0] == (3094368u, 3)) && (buy.Result.Bought.Single().To == 8), string.Join(",", buy.Steam.Bought));
		Check("after 'points ok': what it spent is written down, for the weekly limit", (buy.Spender.Ledger.SpentSince(DateTime.UtcNow.AddDays(-7)) == 3000)
			&& File.Exists(Path.Combine(tmpRoot, "config", "state", "points-pts-buyer.json")));
		buy.Steam.Bought.Clear();
		var again = await buy.Spender.LookAsync(GamerFarm.Modules.PointsSpender.Mode.Now, CancellationToken.None);
		Check("weekly limit: a second look the same week buys nothing more", (buy.Steam.Bought.Count == 0) && (again.Plan?.Spare == 0));
		var ledgerAgain = new GamerFarm.Modules.PointsLedger(Path.Combine(tmpRoot, "config", "state", "points-pts-buyer.json"));
		Check("weekly limit: survives a restart (read back from the file)", ledgerAgain.SpentSince(DateTime.UtcNow.AddDays(-7)) == 3000);
		string badLedger = Path.Combine(tmpRoot, "config", "state", "points-broken.json");
		File.WriteAllText(badLedger, "{not json");
		Check("weekly limit: a spending list that can't be read counts as this week already spent",
			new GamerFarm.Modules.PointsLedger(badLedger).SpentSince(DateTime.UtcNow.AddDays(-7)) > 1_000_000);

		var dropped = await Look(new GamerFarm.Config.BotConfig { PointsOk = true }, GamerFarm.Modules.PointsSpender.Mode.Now,
			setup: s => s.AfterReads = (1, () => s.Balance = 1500));
		Check("just before buying: the balance is read again - points gone in between means nothing bought",
			(dropped.Steam.Bought.Count == 0) && (dropped.Result.Problem.Length > 0), dropped.Result.Problem);
		var levelled = await Look(new GamerFarm.Config.BotConfig { PointsOk = true }, GamerFarm.Modules.PointsSpender.Mode.Now,
			setup: s => s.AfterReads = (1, () => s.Levels = s.Levels!.Replace("\"value\": \"5\"", "\"value\": \"7\"", StringComparison.Ordinal)));
		Check("just before buying: a level bought by hand in between means nothing bought on the old figure", levelled.Steam.Bought.Count == 0, levelled.Result.Problem);
		var repriced = await Look(new GamerFarm.Config.BotConfig { PointsOk = true }, GamerFarm.Modules.PointsSpender.Mode.Now,
			setup: s => s.AfterReads = (1, () => s.Badges = s.Badges!.Replace("\"point_cost\":\"1000\"", "\"point_cost\":\"1200\"", StringComparison.Ordinal)));
		Check("just before buying: a new price means nothing bought on the old one", repriced.Steam.Bought.Count == 0, repriced.Result.Problem);
		var refused = await Look(new GamerFarm.Config.BotConfig { PointsOk = true }, GamerFarm.Modules.PointsSpender.Mode.Now, setup: s => s.Answer = SteamKit2.EResult.Fail);
		Check("Steam turning it down: nothing written down as spent, and said", (refused.Spender.Ledger.SpentSince(DateTime.UtcNow.AddDays(-7)) == 0)
			&& refused.Result.Problem.Contains("Fail", StringComparison.Ordinal), refused.Result.Problem);
		var silent = await Look(new GamerFarm.Config.BotConfig { PointsOk = true }, GamerFarm.Modules.PointsSpender.Mode.Now, setup: s => s.Balance = null);
		Check("Steam not saying the balance: nothing bought", (silent.Steam.Bought.Count == 0) && (silent.Result.Plan == null));

		// A human-mode account only in its day: just signed in, its wait hasn't run - nothing bought, even by hand after 'points ok'.
		var person = new GamerFarm.Core.Bot("pts-person", new GamerFarm.Config.BotConfig { LegitMode = true, SpendPoints = true, PointsOk = true, WakeDelayMinMinutes = 30, WakeDelayMaxMinutes = 30 });
		typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(person, GamerFarm.Core.BotState.Online);
		typeof(GamerFarm.Core.Bot).GetProperty("OnlineSince")!.SetValue(person, DateTime.UtcNow);
		var personSteam = new FakePointsSteam { Balance = 50000, Badges = badgesJson, Levels = inv5 };
		var personResult = await new GamerFarm.Modules.PointsSpender(person, personSteam).LookAsync(GamerFarm.Modules.PointsSpender.Mode.Now, CancellationToken.None);
		Check("human mode: outside its day (or before its wait after signing in) nothing is bought",
			(personSteam.Bought.Count == 0) && personResult.Problem.StartsWith("not now", StringComparison.Ordinal), personResult.Problem);
		await person.DisposeAsync();

		// ── the commands ──
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var managed = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		var kylro = new GamerFarm.Core.Bot("kylro", new GamerFarm.Config.BotConfig());
		managed["kylro"] = kylro;
		string allOk = await Commands.RunAsync(mgr, "points ok all");
		Check("points ok: never for every account at once", !GamerFarm.Modules.PointsLedger.Approved(kylro) && allOk.StartsWith("points ", StringComparison.Ordinal), allOk);
		string ok = await Commands.RunAsync(mgr, "points ok kylro");
		Check("points ok (the old word for on): lets that one account spend, says its limits, and saves it", GamerFarm.Modules.PointsLedger.Approved(kylro) && kylro.Cfg.SpendPoints && ok.Contains("keeping 1,000", StringComparison.Ordinal)
			&& new GamerFarm.Modules.PointsLedger(Path.Combine(tmpRoot, "config", "state", "points-kylro.json")).Ok, ok);
		string hold = await Commands.RunAsync(mgr, "points hold kylro");
		Check("points hold: back to preview only, saved", !GamerFarm.Modules.PointsLedger.Approved(kylro)
			&& !new GamerFarm.Modules.PointsLedger(Path.Combine(tmpRoot, "config", "state", "points-kylro.json")).Ok, hold);
		Check("points spend: needs an account by name", (await Commands.RunAsync(mgr, "points spend")).StartsWith("points ", StringComparison.Ordinal));
		string signedOut = await Commands.RunAsync(mgr, "points spend preview kylro");
		Check("points spend preview: a signed-out account says so and buys nothing", signedOut.Contains("not logged in", StringComparison.Ordinal), signedOut);

		Check("Steam chat: 'points ok' and 'points spend' are the owner's word - refused there, even without a name",
			Commands.SteamChatRefusesAnswer(mgr, "points ok") && Commands.SteamChatRefusesAnswer(mgr, "points ok kylro")
			&& Commands.SteamChatRefusesAnswer(mgr, "points spend kylro") && Commands.SteamChatRefusesAnswer(mgr, "points SPEND"));
		Check("Steam chat: looking ('points', 'points spend preview') is fine",
			!Commands.SteamChatRefusesAnswer(mgr, "points") && !Commands.SteamChatRefusesAnswer(mgr, "points spend preview") && !Commands.SteamChatRefusesAnswer(mgr, "points kylro"));

		// The dashboard can't give the ok: only the command can.
		var web = new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = null, PropertyNameCaseInsensitive = true };
		MethodInfo savePage = typeof(GamerFarm.Web.WebHost).GetMethod("SaveBotFromPage", BindingFlags.NonPublic | BindingFlags.Static)!;
		savePage.Invoke(null, [kylro, new System.Text.Json.Nodes.JsonObject { ["PointsOk"] = true, ["PointsKeepAtLeast"] = 2000 }, web]);
		Check("dashboard: a settings save can change the Steam Points settings but never gives the ok", !kylro.Cfg.PointsOk && !GamerFarm.Modules.PointsLedger.Approved(kylro) && (kylro.Cfg.PointsKeepAtLeast == 2000));
		await kylro.DisposeAsync();

		// ── settings, help, notifications ──
		string[] perAccount = ["SpendPoints", "PointsKeepAtLeast", "PointsWeeklyCap", "PointsBuySeasonalBadge", "PointsBuyOlderBadges", "PointsBadgeMaxLevel", "PointsCheckEveryHours"];
		var defs = perAccount.Select(n => GamerFarm.Config.Settings.FindBot(n)).ToList();
		// 1.8.2: the two limits show without Show advanced once the switch is on.
		Check("settings: all of them per account, in their own \"Steam Points\" part, the switch and its limits basic, each explained",
			defs.All(d => (d != null) && (d.Part == "Steam Points") && (d.Tooltip.Length > 40) && (d.Advanced == (d.Name is not ("SpendPoints" or "PointsKeepAtLeast" or "PointsWeeklyCap"))))
			&& defs.Where(static d => d!.Name != "SpendPoints").All(static d => d!.ShowWhen == "SpendPoints=true") && (GamerFarm.Config.Settings.FindBot("PointsOk") == null));
		Check("settings: \"Send Steam Points spending\" is a notification switch, on by default",
			(GamerFarm.Config.Settings.FindGlobal("SendPoints")?.Section == "Notifications") && new GamerFarm.Config.GlobalConfig().SendPoints);
		string help = await Commands.RunAsync(mgr, "help PointsKeepAtLeast");
		Check("help: explains a Steam Points setting with its default", help.Contains("Always keep at least", StringComparison.Ordinal) && help.Contains("Default: 1000", StringComparison.Ordinal), help);
		Check("help: 'help points' explains preview, on and off", (await Commands.RunAsync(mgr, "help points")) is var helpPoints && helpPoints.Contains("'points on <account>'", StringComparison.Ordinal)
			&& helpPoints.Contains("'points off <account>'", StringComparison.Ordinal) && !helpPoints.Contains("points ok", StringComparison.Ordinal));
		GamerFarm.Config.GlobalConfig liveG = GamerFarm.Config.Live.Global;
		try {
			GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { SendPoints = false };
			bool off = !GamerFarm.Core.Notifier.Wanted(Topic.Points);
			GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { SendPoints = true };
			Check("notifications: spending goes to Discord/Telegram by its own switch", off && GamerFarm.Core.Notifier.Wanted(Topic.Points) && (GamerFarm.Core.Notifier.Label(Topic.Points) == "Steam Points"));
		} finally {
			GamerFarm.Config.Live.Global = liveG;
		}
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.0: the daily locked backup (past midnight, a slow run, too big to restore, a shared folder) and the phone app's how-to ──
internal static async Task Block231Async() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	static string K(DateTime d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	string root = Path.Combine(Path.GetTempPath(), "nf-locked-backup-" + Guid.NewGuid().ToString("N"));
	const string Pw = "fb-backup-password-77";
	const string FbSeed = "fb-fixed-pc";   // the PC name behind the few minutes later: fixed, so the days picked are the same on every machine

	// A day whose 23:00 plus its few minutes later lands after midnight.
	var gm = new GamerFarm.Config.GlobalConfig { BackupAuto = true, BackupHour = 23, BackupJitterMinutes = 180, BackupRetryMinutes = 60 };
	DateTime late = new(2026, 10, 1);
	while (GamerFarm.Core.BackupSchedule.Jitter(late, 180, FbSeed) <= 75) { late = late.AddDays(1); }
	DateTime lateDue = GamerFarm.Core.BackupSchedule.DueOn(late, gm, FbSeed);
	var dayBefore = new GamerFarm.Core.BackupSchedule.RunState { LastDay = K(late.AddDays(-1)), LastOk = true };
	Check("backup: a day whose time passes midnight still gets its backup that night, not skipped",
		(lateDue.Date == late.AddDays(1)) && GamerFarm.Core.BackupSchedule.Due(lateDue, gm, dayBefore, FbSeed) && GamerFarm.Core.BackupSchedule.Due(lateDue.AddHours(3), gm, dayBefore, FbSeed)
		&& !GamerFarm.Core.BackupSchedule.Due(lateDue.AddMinutes(-1), gm, dayBefore, FbSeed), lateDue.ToString("u"));
	var lateDone = new GamerFarm.Core.BackupSchedule.RunState { LastDay = K(late), LastOk = true };
	Check("backup: past midnight it runs once - not again until the next day's time",
		!GamerFarm.Core.BackupSchedule.Due(lateDue.AddMinutes(1), gm, lateDone, FbSeed) && !GamerFarm.Core.BackupSchedule.Due(lateDue.AddHours(12), gm, lateDone, FbSeed)
		&& GamerFarm.Core.BackupSchedule.Due(GamerFarm.Core.BackupSchedule.DueOn(late.AddDays(1), gm, FbSeed), gm, lateDone, FbSeed));
	var lateFailed = new GamerFarm.Core.BackupSchedule.RunState { LastDay = K(late.AddDays(-1)), LastOk = false, LastTry = lateDue };
	Check("backup: past midnight a failure still waits 'Try again after'",
		!GamerFarm.Core.BackupSchedule.Due(lateDue.AddMinutes(30), gm, lateFailed, FbSeed) && GamerFarm.Core.BackupSchedule.Due(lateDue.AddMinutes(61), gm, lateFailed, FbSeed));

	try {
		GamerFarm.Config.ConfigStore.UseRoot(root);
		GamerFarm.Core.BackupSchedule.Reset();
		GamerFarm.Config.ConfigStore.SaveGlobal(new GamerFarm.Config.GlobalConfig {
			WebEnabled = false, BackupAuto = true, BackupPassword = Pw, BackupHour = 23, BackupJitterMinutes = 180, BackupRetryMinutes = 60
		});
		GamerFarm.Config.Live.Global = GamerFarm.Config.ConfigStore.LoadGlobal();
		var g = GamerFarm.Config.Live.Global;

		// ── 1: "Next one" is a time that happens, and the run counts for the day it was due ──
		Check("backup: 'Next one' just after midnight is that night's backup, not tomorrow night's",
			GamerFarm.Core.BackupSchedule.Next(lateDue.AddMinutes(-1), g, FbSeed) == lateDue, $"{GamerFarm.Core.BackupSchedule.Next(lateDue.AddMinutes(-1), g, FbSeed):u} vs {lateDue:u}");
		var (okLate, saidLate) = await GamerFarm.Core.BackupSchedule.RunAsync(lateDue, FbSeed);
		Check("backup: the one past midnight counts for the day it was due, and the next is the next day's",
			okLate && GamerFarm.Core.BackupSchedule.State.LastDay == K(late)
			&& GamerFarm.Core.BackupSchedule.Next(lateDue.AddMinutes(1), g, FbSeed) == GamerFarm.Core.BackupSchedule.DueOn(late.AddDays(1), g, FbSeed), saidLate.ToEnglish() + " " + GamerFarm.Core.BackupSchedule.State.LastDay);

		// ── 2: a minute's check while a backup is still being written ──
		var gate = (SemaphoreSlim) typeof(GamerFarm.Core.BackupSchedule).GetField("Gate", S)!.GetValue(null)!;
		var tick = typeof(GamerFarm.Core.BackupSchedule).GetMethod("TickAsync", S)!;
		DateTime nextDay = late.AddDays(3);
		DateTime tickAt = GamerFarm.Core.BackupSchedule.DueOn(nextDay, g, FbSeed).AddMinutes(5);
		bool dueBefore = GamerFarm.Core.BackupSchedule.Due(tickAt, g, GamerFarm.Core.BackupSchedule.State, FbSeed);
		int filesBefore = Directory.GetFiles(GamerFarm.Core.Backup.Folder, "*.nfbackup").Length;
		Task tickTask;
		bool returnedAtOnce;
		gate.Wait();
		try {
			tickTask = (Task) tick.Invoke(null, [tickAt, FbSeed])!;
			returnedAtOnce = tickTask.Wait(3000);
			// The slow run that held it finishes that day's backup.
			GamerFarm.Core.BackupSchedule.State.LastDay = K(nextDay);
		} finally {
			gate.Release();
		}
		tickTask.Wait(120_000);
		Check("backup: a check while a backup is still being written is skipped, not queued - no second file that day",
			dueBefore && returnedAtOnce && (Directory.GetFiles(GamerFarm.Core.Backup.Folder, "*.nfbackup").Length == filesBefore)
			&& GamerFarm.Core.BackupSchedule.State.LastOk, $"due {dueBefore}, returned {returnedAtOnce}");

		// ── 3: a backup that's written can always be restored ──
		string logs = Path.Combine(root, "logs");
		Directory.CreateDirectory(logs);
		byte[] big = new byte[19 * 1024 * 1024];
		for (int i = 1; i <= 6; i++) { File.WriteAllBytes(Path.Combine(logs, $"gamerFarm-2026-09-0{i}.log"), big); }   // 114 MB unpacked
		var settingsAndLogs = new GamerFarm.Core.LockedBackup.Parts(Settings: true, Accounts: false, Authenticators: false, History: false, Logs: true);
		byte[] zipA = GamerFarm.Core.LockedBackup.Pack(settingsAndLogs).Zip;
		var openA = GamerFarm.Core.LockedBackup.Open(GamerFarm.Core.LockedBackup.Lock(zipA, Pw, rounds: 100_000), Pw);
		Check("backup: big logs - it stops adding them before the backup is too big to unpack, and it opens",
			openA.Ok && openA.Logs.Count is >= 1 and < 6 && openA.Logs.Any(l => l.Name == "gamerFarm-2026-09-06.log"), openA.Error ?? $"{openA.Logs.Count} logs");
		var rng = new Random(7);
		for (int i = 7; i <= 9; i++) { rng.NextBytes(big); File.WriteAllBytes(Path.Combine(logs, $"gamerFarm-2026-09-0{i}.log"), big); }   // don't squeeze: 57 MB packed
		byte[] zipB = GamerFarm.Core.LockedBackup.Pack(settingsAndLogs).Zip;
		var openB = GamerFarm.Core.LockedBackup.Open(GamerFarm.Core.LockedBackup.Lock(zipB, Pw, rounds: 100_000), Pw);
		Check("backup: logs that don't squeeze - it stops before the file is too big to restore, newest kept, and it opens",
			(zipB.LongLength <= GamerFarm.Core.Backup.MaxZipBytes) && openB.Ok && openB.Logs.Count is >= 1 and < 9 && openB.Logs.Any(l => l.Name == "gamerFarm-2026-09-09.log"),
			openB.Error ?? $"{zipB.LongLength} bytes, {openB.Logs.Count} logs");
		GamerFarm.Config.Live.Global.BackupIncludeLogs = true;
		var (okBig, saidBig) = await GamerFarm.Core.BackupSchedule.RunAsync(nextDay.AddDays(1).AddHours(12), FbSeed);
		var openWritten = okBig ? GamerFarm.Core.LockedBackup.Open(File.ReadAllBytes(GamerFarm.Core.BackupSchedule.State.LastFile), Pw) : null;
		string status = GamerFarm.Commands.BackupStatus(GamerFarm.Config.Live.Global, nextDay.AddDays(1).AddHours(12));
		Check("backup: the backup it writes with a week of big logs restores", okBig && openWritten is { Ok: true }, saidBig.ToEnglish() + " " + (openWritten?.Error ?? ""));
		Check("backup: 'backup status' says logs were left out to keep it restorable", status.Contains("left out", StringComparison.Ordinal), status);
		GamerFarm.Config.Live.Global.BackupIncludeLogs = false;
		string month = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "history", "2026-01.json");
		Directory.CreateDirectory(Path.GetDirectoryName(month)!);
		File.WriteAllText(month, "{\"x\":\"" + new string('a', 21 * 1024 * 1024) + "\"}");
		bool packRefused = false;
		try { GamerFarm.Core.LockedBackup.Pack(new GamerFarm.Core.LockedBackup.Parts(true, false, false, true, false)); } catch (GamerFarm.Core.LockedBackup.Failed) { packRefused = true; }
		int filesNow = Directory.GetFiles(GamerFarm.Core.Backup.Folder, "*.nfbackup").Length;
		var (okHuge, saidHuge) = await GamerFarm.Core.BackupSchedule.RunAsync(nextDay.AddDays(2).AddHours(12), FbSeed);
		Check("backup: a file too big to restore - no backup is written, and it says why plainly",
			packRefused && !okHuge && saidHuge.ToEnglish().Contains("too big", StringComparison.Ordinal) && saidHuge.ToEnglish().Contains("2026-01.json", StringComparison.Ordinal)
			&& (Directory.GetFiles(GamerFarm.Core.Backup.Folder, "*.nfbackup").Length == filesNow), saidHuge.ToEnglish());
		File.Delete(month);

		// ── 4: the owner's own backup folder isn't locked down ──
		string shared = Path.Combine(root, "Dropbox");
		Directory.CreateDirectory(shared);
		Check("backup: a folder that's already there (Dropbox, a NAS) is left as it is - only one it makes, or its own, is owner-only",
			!GamerFarm.Core.LockedBackup.TightensFolder(shared) && GamerFarm.Core.LockedBackup.TightensFolder(Path.Combine(shared, "gamer.farm"))
			&& GamerFarm.Core.LockedBackup.TightensFolder(GamerFarm.Core.Backup.Folder));
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;
		GamerFarm.Core.BackupSchedule.Reset();
		typeof(GamerFarm.Core.Secrets).GetMethod("ForgetKey", S)!.Invoke(null, null);
		try { Directory.Delete(root, true); } catch { /* a temp folder */ }
	}

	// ── 5: the phone how-to only promises what the phone does ──
	string src = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..");
	string appJs = File.ReadAllText(Path.Combine(src, "src", "GamerFarm", "wwwroot", "app.js"));
	int cardAt = appJs.IndexOf("function phoneAppCard", StringComparison.Ordinal);
	string card = cardAt < 0 ? "" : appJs[cardAt..appJs.IndexOf("// ── other versions", cardAt, StringComparison.Ordinal)];
	string doc = File.ReadAllText(Path.Combine(src, "docs", "phone-and-notifications.md"));
	int docAt = doc.IndexOf("## The phone app", StringComparison.Ordinal);
	string docPart = docAt < 0 ? "" : doc[docAt..doc.IndexOf("\n## ", docAt + 5, StringComparison.Ordinal)];
	Check("phone app: no 'Install app' or full screen promised for Android - it's a home-screen icon that opens in Chrome",
		card.Length > 0 && docPart.Length > 0 && !card.Contains("Install app)", StringComparison.Ordinal) && !card.Contains("full screen", StringComparison.Ordinal)
		&& !docPart.Contains("Install app", StringComparison.Ordinal) && !docPart.Contains("full screen", StringComparison.Ordinal)
		&& card.Contains("opens in Chrome", StringComparison.Ordinal) && docPart.Contains("opens in Chrome", StringComparison.Ordinal));
	Check("phone app: iPhone's Add to Home Screen opens it like an app; the Install button only when the browser offers it",
		card.Contains("Add to Home Screen. It opens like an app.", StringComparison.Ordinal) && card.Contains("${installPrompt ? `<button onclick=\"installApp()\">", StringComparison.Ordinal)
		&& docPart.Contains("opens like an app", StringComparison.Ordinal));
	Check("phone app: nothing about HTTPS or certificates",
		new[] { card, docPart }.All(t => !t.Contains("https", StringComparison.OrdinalIgnoreCase) && !t.Contains("certificate", StringComparison.OrdinalIgnoreCase)));
}

// ── 1.8.0: spare items, booster packs and Steam Points - money safety (human-mode gate, caps, approvals, backups) ──
internal static async Task Block232Async() {
	string fcRealRoot = GamerFarm.Config.ConfigStore.Root;
	string fcRoot = Path.Combine(Path.GetTempPath(), "nf-money-safety-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(fcRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(fcRoot);
	GamerFarm.Core.SpareLedger.ForgetLoaded();

	try {
		DateTime fcNow = new(2026, 10, 12, 15, 0, 0, DateTimeKind.Local);
		string fcRepo = AppContext.BaseDirectory;
		while (!Directory.Exists(Path.Combine(fcRepo, "src", "GamerFarm")) && (Path.GetDirectoryName(fcRepo.TrimEnd(Path.DirectorySeparatorChar)) is { } up)) {
			fcRepo = up;
		}
		GamerFarm.Core.SpareItem FcItem(ulong id) => new(id, 440, GamerFarm.Core.SpareKind.Card, $"440-Card{id}", $"Card{id}", true, true, 1, 2, 0);
		GamerFarm.Core.SpareDecision FcGems(ulong id, int cents = 5) => new(FcItem(id), GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("spare"), cents, 40);
		GamerFarm.Core.SpareDecision FcSell(ulong id) => new(FcItem(id), GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("spare"), 10, 0, 9, 7);
		GamerFarm.Core.SpareLedger FcLedger(string name) {
			var l = GamerFarm.Core.SpareLedger.Load(name);
			l.Approved = true;
			return l;
		}
		var fcRules = new GamerFarm.Core.SpareRules { On = true, PerRun = 10, DailyItems = 50, DailyValueCents = 10_000 };
		string FcRead(string path) => File.Exists(path) ? File.ReadAllText(path) : "";
		bool FcSays(string json, string key, string value) => System.Text.RegularExpressions.Regex.IsMatch(json, "\"" + key + "\"\\s*:\\s*" + value + "\\b");
		void FcSet(GamerFarm.Core.Bot b, string prop, object value) => typeof(GamerFarm.Core.Bot).GetProperty(prop)!.SetValue(b, value);

		// ── finding 1: human mode is asked again before every item, not once at the start of a look ──
		var dayEnds = new FakeSpareSteamDayEnds();
		dayEnds.Allowed = () => dayEnds.Ground.Count == 0;   // the day ends (or you start a match) once the first is done
		var dayDone = await GamerFarm.Core.SpareRun.ActAsync(new GamerFarm.Core.SparePlan([FcGems(1), FcGems(2), FcGems(3)]), fcRules, FcLedger("fc-day"), dayEnds, "fc-day", () => fcNow, CancellationToken.None);
		Check("spare items - the account's day ending mid-look stops it before the next item",
			(dayEnds.Ground.Count == 1) && (dayDone.Stopped?.ToEnglish().Contains("human mode", StringComparison.Ordinal) == true), $"{dayEnds.Ground.Count} {dayDone.Stopped?.ToEnglish()}");
		var playing = new FakeSpareSteamDayEnds { Allowed = () => false };
		var playLedger = FcLedger("fc-play");
		await GamerFarm.Core.SpareRun.ActAsync(new GamerFarm.Core.SparePlan([FcSell(1), FcSell(2)]), fcRules, playLedger, playing, "fc-play", () => fcNow, CancellationToken.None);
		Check("spare items - nothing is listed once you're playing on it, and nothing is counted for it",
			(playing.SellCalls == 0) && (playLedger.DoneItems == 0), $"{playing.SellCalls} {playLedger.DoneItems}");
		var packsStop = new FakeSpareSteamDayEnds();
		packsStop.Allowed = () => packsStop.Unpacked.Count == 0;
		GamerFarm.Core.SpareItem FcPack(ulong id) => new(id, 440, GamerFarm.Core.SpareKind.BoosterPack, "440-Pack", "Pack", true, true);
		await GamerFarm.Core.SpareRun.OpenAsync([new(FcPack(70), true, new GamerFarm.Core.Said("open")), new(FcPack(71), true, new GamerFarm.Core.Said("open")), new(FcPack(72), true, new GamerFarm.Core.Said("open"))],
			packsStop, "fc-packs", 50, CancellationToken.None);
		Check("booster packs - the day ending between packs stops the opening", packsStop.Unpacked.Count == 1, $"{packsStop.Unpacked.Count}");

		string fcPts = Path.Combine(fcRepo, "tests", "GamerFarm.Tests", "samples", "points");
		string fcBadges = File.ReadAllText(Path.Combine(fcPts, "query-badges.json")), fcInv5 = File.ReadAllText(Path.Combine(fcPts, "inventory-level5.json"));
		string fcInv8 = fcInv5.Replace("\"value\": \"5\"", "\"value\": \"8\"", StringComparison.Ordinal);
		var ptsDay = new GamerFarm.Core.Bot("fc-pts-day", new GamerFarm.Config.BotConfig { PointsOk = true });
		var ptsDaySteam = new FakePointsShopSilent { Balance = 5000, Badges = fcBadges, Levels = fcInv5 };
		// Read again just before buying: by then you've started playing on a human-mode account.
		ptsDaySteam.AfterReads = (1, () => { ptsDay.Cfg.LegitMode = true; FcSet(ptsDay, "PlayingBlocked", true); });
		var ptsDayResult = await new GamerFarm.Modules.PointsSpender(ptsDay, ptsDaySteam).LookAsync(GamerFarm.Modules.PointsSpender.Mode.Now, CancellationToken.None);
		Check("Steam Points - asked again right before buying; you playing by then means nothing bought",
			(ptsDaySteam.Bought.Count == 0) && ptsDayResult.Problem.StartsWith("not now", StringComparison.Ordinal), ptsDayResult.Problem);
		await ptsDay.DisposeAsync();

		// ── finding 2: 'spare do' and 'booster open ... do' keep to the human-mode gate, as 'points spend' does ──
		var fcMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var fcBots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fcMgr)!;
		var fcHuman = new GamerFarm.Core.Bot("fc-human", new GamerFarm.Config.BotConfig { LegitMode = true, SpareItems = true, OpenBoosterPacks = 2 });
		fcBots["fc-human"] = fcHuman;
		FcLedger("fc-human").Save();
		string fcDo = await Commands.RunAsync(fcMgr, "spare do fc-human");
		string fcGemsDo = await Commands.RunAsync(fcMgr, "gems do fc-human");
		string fcOpen = await Commands.RunAsync(fcMgr, "booster open fc-human do");
		Check("'spare do' on a human-mode account outside its day waits, with the same reply as points spend",
			fcDo.StartsWith("fc-human: not now - ", StringComparison.Ordinal) && fcGemsDo.StartsWith("fc-human: not now - ", StringComparison.Ordinal), fcDo);
		Check("'booster open <account> do' on a human-mode account outside its day waits too", fcOpen.StartsWith("fc-human: not now - ", StringComparison.Ordinal), fcOpen);

		// ── finding 3: a sale is saved as counted before it goes to the market ──
		var saveFirst = new FakeSpareSteamDayEnds();
		string onDisk = "";
		string saveFile = Path.Combine(fcRoot, "config", "state", "spare-fc-save.json");
		saveFirst.OnSell = () => onDisk = File.Exists(saveFile) ? File.ReadAllText(saveFile) : "(no file yet)";
		await GamerFarm.Core.SpareRun.ActAsync(new GamerFarm.Core.SparePlan([FcSell(1), FcSell(2)]), fcRules, FcLedger("fc-save"), saveFirst, "fc-save", () => fcNow, CancellationToken.None);
		Check("the day's count is on disk before listing starts - a restart mid-sell can't list the cap again",
			FcSays(onDisk, "DoneItems", "2"), onDisk);

		// ── finding 4: two looks at once (the module and 'spare do') can't both fit under the cap ──
		var raceSteam = new FakeSpareSteamDayEnds { GrindDelayMs = 40 };
		var raceLedger = FcLedger("fc-race");
		var raceRules = new GamerFarm.Core.SpareRules { On = true, PerRun = 10, DailyItems = 3, DailyValueCents = 10_000 };
		await Task.WhenAll(
			GamerFarm.Core.SpareRun.ActAsync(new GamerFarm.Core.SparePlan([FcGems(1), FcGems(2), FcGems(3)]), raceRules, raceLedger, raceSteam, "fc-race", () => fcNow, CancellationToken.None),
			GamerFarm.Core.SpareRun.ActAsync(new GamerFarm.Core.SparePlan([FcGems(4), FcGems(5), FcGems(6)]), raceRules, raceLedger, raceSteam, "fc-race", () => fcNow, CancellationToken.None));
		Check("two looks at the same moment stay inside the daily cap together", (raceSteam.Ground.Count == 3) && (raceLedger.DoneItems == 3),
			$"{raceSteam.Ground.Count} ground, {raceLedger.DoneItems} counted");
		var refuseSteam = new FakeSpareSteamDayEnds { Refuse = true };
		var refuseLedger = FcLedger("fc-refuse");
		await GamerFarm.Core.SpareRun.ActAsync(new GamerFarm.Core.SparePlan([FcGems(1, 20)]), fcRules, refuseLedger, refuseSteam, "fc-refuse", () => fcNow, CancellationToken.None);
		Check("what Steam refused is given back to the day's cap", (refuseLedger.DoneItems == 0) && (refuseLedger.DoneCents == 0));

		// ── finding 5: 'points ok' lives with the spending list, not the settings; backups carry the lists, never an ok ──
		var okBot = new GamerFarm.Core.Bot("fc-ok", new GamerFarm.Config.BotConfig());
		fcBots["fc-ok"] = okBot;
		GamerFarm.Config.ConfigStore.SaveBot("fc-ok", okBot.Cfg);
		string okReply = await Commands.RunAsync(fcMgr, "points ok fc-ok");
		string okFile = Path.Combine(fcRoot, "config", "fc-ok.json");
		Check("'points ok' is kept in the Steam Points state, not in the account's settings file",
			okReply.Contains("spending Steam Points is on", StringComparison.Ordinal) && !FcSays(FcRead(okFile), "PointsOk", "true")
			&& FcSays(FcRead(Path.Combine(fcRoot, "config", "state", "points-fc-ok.json")), "Ok", "true"), FcRead(okFile));
		Check("...and the account may spend", GamerFarm.Modules.PointsLedger.Approved(okBot));
		await Commands.RunAsync(fcMgr, "points hold fc-ok");
		var legacy = new GamerFarm.Core.Bot("fc-ok", new GamerFarm.Config.BotConfig { PointsOk = true });   // an old settings file coming back
		Check("once moved, an old settings file saying PointsOk can't give the ok again", !GamerFarm.Modules.PointsLedger.Approved(legacy));
		var migrate = new GamerFarm.Core.Bot("fc-migrate", new GamerFarm.Config.BotConfig { PointsOk = true });
		Check("an existing PointsOk is moved over once", GamerFarm.Modules.PointsLedger.Approved(migrate) && !migrate.Cfg.PointsOk);
		await legacy.DisposeAsync();
		await migrate.DisposeAsync();
		string? FcKind(string rel) => (string?) typeof(GamerFarm.Core.Backup).GetMethod("Kind", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(null, [rel]);
		Check("backups take the Steam Points and spare-items state, in both kinds of backup",
			(FcKind("state/points-fc-ok.json") == "state") && (FcKind("state/spare-fc-ok.json") == "state")
			&& (GamerFarm.Core.LockedBackup.PartOf("state/points-fc-ok.json") == "accounts") && (GamerFarm.Core.LockedBackup.PartOf("state/spare-fc-ok.json") == "accounts"));

		// A backup made on PC A: an approved account (an old settings file still saying PointsOk), 3,000 points spent, spare items ok'd.
		string pcA = Path.Combine(fcRoot, "pcA"), pcB = Path.Combine(fcRoot, "pcB");
		Directory.CreateDirectory(Path.Combine(pcA, "config", "state"));
		Directory.CreateDirectory(Path.Combine(pcB, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(pcA);
		GamerFarm.Core.SpareLedger.ForgetLoaded();
		GamerFarm.Config.ConfigStore.SaveBot("fc-r", new GamerFarm.Config.BotConfig { PointsOk = true });
		string aPoints = Path.Combine(pcA, "config", "state", "points-fc-r.json");
		File.WriteAllText(aPoints, System.Text.Json.JsonSerializer.Serialize(new[] { new { At = DateTime.UtcNow.AddDays(-1), Points = 3000L, DefId = 3094368u, Levels = 3, Badge = "Summer Collection - 2026" } }));
		var aSpare = GamerFarm.Core.SpareLedger.Load("fc-r");
		aSpare.Approved = true;
		aSpare.Count(5, DateTime.Now);
		aSpare.Save();
		byte[] fcZip = GamerFarm.Core.Backup.Create();

		// ...restored on PC B, which already spent 1,000 today and never ok'd anything.
		GamerFarm.Config.ConfigStore.UseRoot(pcB);
		GamerFarm.Core.SpareLedger.ForgetLoaded();
		string bPoints = Path.Combine(pcB, "config", "state", "points-fc-r.json");
		File.WriteAllText(bPoints, System.Text.Json.JsonSerializer.Serialize(new[] { new { At = DateTime.UtcNow, Points = 1000L, DefId = 3094368u, Levels = 1, Badge = "Summer Collection - 2026" } }));
		typeof(GamerFarm.Core.Backup).GetMethod("WriteFiles", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [fcZip]);
		string bAccount = FcRead(Path.Combine(pcB, "config", "fc-r.json"));
		string bPointsText = FcRead(bPoints);
		string bSpare = File.Exists(Path.Combine(pcB, "config", "state", "spare-fc-r.json")) ? File.ReadAllText(Path.Combine(pcB, "config", "state", "spare-fc-r.json")) : "";
		Check("restored on another PC, spending isn't approved there - not by the settings file, not by the state",
			!FcSays(bAccount, "PointsOk", "true") && !FcSays(bPointsText, "Ok", "true"), bAccount + " | " + bPointsText);
		Check("restored, the week's spending is kept - the backup's and what this PC spent since",
			new GamerFarm.Modules.PointsLedger(bPoints).SpentSince(DateTime.UtcNow.AddDays(-7)) == 4000, bPointsText);
		Check("restored, spare items keeps today's count but not the ok", FcSays(bSpare, "Approved", "false")
			&& FcSays(bSpare, "DoneItems", "1"), bSpare);
		GamerFarm.Config.ConfigStore.UseRoot(fcRoot);
		GamerFarm.Core.SpareLedger.ForgetLoaded();

		// ── finding 6: a purchase Steam didn't answer about counts as spent until a later look sees the level ──
		var lost = new GamerFarm.Core.Bot("fc-lost", new GamerFarm.Config.BotConfig { PointsOk = true });
		var lostSteam = new FakePointsShopSilent { Balance = 5000, Badges = fcBadges, Levels = fcInv5, Throw = new TimeoutException() };
		var lostSpender = new GamerFarm.Modules.PointsSpender(lost, lostSteam);
		GamerFarm.Modules.PointsSpender.Result? lostResult = null;
		string lostError = "";
		try {
			lostResult = await lostSpender.LookAsync(GamerFarm.Modules.PointsSpender.Mode.Now, CancellationToken.None);
		} catch (Exception e) {
			lostError = e.GetType().Name;
		}
		Check("no answer from Steam - the attempt is written down as spent (pending), not lost",
			(lostResult != null) && (lostSpender.Ledger.SpentSince(DateTime.UtcNow.AddDays(-7)) == 3000) && lostResult.Problem.Length > 0, lostError);
		lostSteam.Throw = null;
		lostSteam.Levels = fcInv8;
		lostSteam.Bought.Clear();
		await lostSpender.LookAsync(GamerFarm.Modules.PointsSpender.Mode.Now, CancellationToken.None);
		string lostFile = FcRead(Path.Combine(fcRoot, "config", "state", "points-fc-lost.json"));
		Check("a later look that sees the levels came through keeps it as spent, and buys nothing twice",
			(lostSteam.Bought.Count == 0) && (lostSpender.Ledger.SpentSince(DateTime.UtcNow.AddDays(-7)) == 3000) && !FcSays(lostFile, "Pending", "true"), lostFile);
		var notBought = new GamerFarm.Core.Bot("fc-notbought", new GamerFarm.Config.BotConfig { PointsOk = true });
		var nbSteam = new FakePointsShopSilent { Balance = 5000, Badges = fcBadges, Levels = fcInv5, Throw = new TimeoutException() };
		var nbSpender = new GamerFarm.Modules.PointsSpender(notBought, nbSteam);
		try {
			await nbSpender.LookAsync(GamerFarm.Modules.PointsSpender.Mode.Now, CancellationToken.None);
		} catch (Exception) {
			// before the fix
		}
		nbSteam.Throw = null;
		nbSteam.Bought.Clear();
		await nbSpender.LookAsync(GamerFarm.Modules.PointsSpender.Mode.Now, CancellationToken.None);
		Check("a later look that sees the level unchanged takes it off - and only then buys again",
			(nbSteam.Bought.Count == 1) && (nbSpender.Ledger.SpentSince(DateTime.UtcNow.AddDays(-7)) == 3000), $"{nbSteam.Bought.Count} {nbSpender.Ledger.SpentSince(DateTime.UtcNow.AddDays(-7))}");
		await lost.DisposeAsync();
		await notBought.DisposeAsync();

		// ── finding 7: the dashboard only says "buys by itself" when spending on levels is on too ──
		string fcApp = File.ReadAllText(Path.Combine(fcRepo, "src", "GamerFarm", "wwwroot", "app.js"));
		Check("the Steam Points section says it buys by itself only when the switch is on and confirmed",
			fcApp.Contains("const byItself = !!values.PointsOk && val('SpendPoints');", StringComparison.Ordinal)
			&& fcApp.Contains("Off: nothing is spent.", StringComparison.Ordinal));

		// ── finding 8: relisting only touches listings gamer.farm put up itself ──
		var fcListedAt = new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc);
		GamerFarm.Core.OurListings.Add("fc-sell", 900, "440-Card900", 7, fcListedAt);
		GamerFarm.Core.OurListings.Add("fc-sell", 901, "440-Card901", 12, fcListedAt);
		var ourRecord = GamerFarm.Core.OurListings.Load("fc-sell");
		var onMarket = new List<GamerFarm.Core.Seller.Listing> {
			new(1, 900, "440-Card900", 7, fcListedAt.AddSeconds(5), false),                      // ours, same asset id
			new(2, 5555, "440-Card901", 12, fcListedAt.AddSeconds(20), false),                   // ours, Steam gave it a new id
			new(3, 7777, "440-Card901", 12, fcListedAt.AddDays(-20), false),                     // yours: the same card and price, weeks earlier
			new(4, 8888, "440-Hand", 30, fcListedAt, false)                                      // yours, listed by hand
		};
		var ours = GamerFarm.Core.OurListings.Ours(onMarket, ourRecord).Select(static l => l.Id).Order().ToList();
		Check("only listings gamer.farm made are relisted - never one you listed by hand", ours.SequenceEqual([1ul, 2ul]), string.Join(",", ours));

		// ── finding 22: rolling back to 1.7.x keeps "Sell duplicate cards" and "Open booster packs" as they were ──
		GamerFarm.Core.SpareLedger.Load("fc-roll").Approved = true;   // 1.7.x is only told to sell after 'spare ok' (fix FE 1)
		GamerFarm.Config.ConfigStore.SaveBot("fc-roll", new GamerFarm.Config.BotConfig { SpareItems = true, OpenBoosterPacks = 2 });
		GamerFarm.Config.ConfigStore.SaveBot("fc-roll2", new GamerFarm.Config.BotConfig { SpareItems = false, OpenBoosterPacks = 1 });
		var fcOld = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
		var as173 = System.Text.Json.JsonSerializer.Deserialize<Config173Switches>(File.ReadAllText(Path.Combine(fcRoot, "config", "fc-roll.json")), fcOld)!;
		var as173Off = System.Text.Json.JsonSerializer.Deserialize<Config173Switches>(File.ReadAllText(Path.Combine(fcRoot, "config", "fc-roll2.json")), fcOld)!;
		Check("saved now, read the way 1.7.3 reads it - \"Sell duplicate cards\" never on (1.8.6: no 1.7.x left), \"always\" is \"Open booster packs\" on",
			!as173.SellDuplicates && as173.UnpackBoosterPacks && !as173Off.SellDuplicates && !as173Off.UnpackBoosterPacks);   // 1.8.6: selling is never written for 1.7.x
		var rollBack = GamerFarm.Config.ConfigStore.LoadBot("fc-roll")!;
		Check("read back by 1.8.0, the mirrors change nothing and nothing needs writing again",
			rollBack.SpareItems && (rollBack.OpenBoosterPacks == 2) && !GamerFarm.Config.ConfigStore.MigrateSpare(rollBack, "fc-roll"));
		var both = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>("""{"SellDuplicates":true,"UnpackBoosterPacks":true,"SpareItems":false,"OpenBoosterPacks":1}""")!;
		GamerFarm.Config.ConfigStore.MigrateSpare(both, "fc-both");
		Check("with the new names in the file, the old ones are never read as a choice", !both.SpareItems && (both.OpenBoosterPacks == 1));

		// ── findings 9-21: what the settings, commands and replies say ──
		GamerFarm.Config.SettingDef Def(string n) => GamerFarm.Config.Settings.FindBot(n) ?? GamerFarm.Config.Settings.FindGlobal(n)!;
		Check("'Gems afterwards' says automatic never sells and what selling the sacks does",
			Def("SpareGems").Tooltip.Contains("automatic never sells", StringComparison.Ordinal) && Def("SpareGems").Tooltip.Contains("\"Sell the sacks\" lists one sack per look", StringComparison.Ordinal)
			&& !Def("SpareGems").Tooltip.Contains("Selling sacks is never automatic", StringComparison.Ordinal));
		Check("'spare' is the command, 'gems' still works", (Commands.Resolve("spare")?.Name == "spare") && (Commands.Resolve("gems")?.Name == "spare"));
		var offBot = new GamerFarm.Core.Bot("fc-off", new GamerFarm.Config.BotConfig { SpareItems = false, SpendPoints = false });
		fcBots["fc-off"] = offBot;
		string offOk = await Commands.RunAsync(fcMgr, "spare ok fc-off");
		Check("'spare ok' (the old word) turns the switch on and approves it in one step - never on-but-waiting",
			offBot.Cfg.SpareItems && GamerFarm.Core.SpareLedger.Load("fc-off").Approved && offOk.Contains("Spare items is on", StringComparison.Ordinal), offOk);
		string offSpend = await Commands.RunAsync(fcMgr, "points ok fc-off");
		Check("...and for Steam Points", offBot.Cfg.SpendPoints && GamerFarm.Modules.PointsLedger.Approved(offBot) && offSpend.Contains("spending Steam Points is on", StringComparison.Ordinal), offSpend);
		Check("every reply says 'spare ok' / 'spare preview', not 'gems ok'",
			offOk.Contains("spare do fc-off", StringComparison.Ordinal) || !offOk.Contains("gems ", StringComparison.Ordinal));
		Check("price limits fit yen, won and rupiah, and say how",
			(Def("SpareMaxPrice").Max >= 1_000_000) && (Def("SpareDailyValue").Max >= 1_000_000)
			&& Def("SpareMaxPrice").Tooltip.Contains("0.25 suits dollars or euros; for yen use about 40", StringComparison.Ordinal)
			&& Def("SpareDailyValue").Tooltip.Contains("1.00 suits dollars or euros; for yen use about 150", StringComparison.Ordinal)
			&& (GamerFarm.Config.Settings.UnitOf(Def("SpareMaxPrice")) == "wallet currency")
			&& (GamerFarm.Config.Settings.Apply(new GamerFarm.Config.BotConfig(), Def("SpareMaxPrice"), "40") == null)
			&& (GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig { SpareMaxPrice = 40f, SpareDailyValue = 150_000f }).MaxPriceCents == 4000)
			&& (GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig { SpareDailyValue = 150_000f }).DailyValueCents == 15_000_000));
		var turnedHuman = new GamerFarm.Config.BotConfig { OpenBoosterPacks = 1 };
		turnedHuman.LegitMode = true;
		GamerFarm.Config.Settings.ApplyLegitMode(turnedHuman, wasLegit: false);
		var alwaysHuman = new GamerFarm.Config.BotConfig { OpenBoosterPacks = 2 };
		alwaysHuman.LegitMode = true;
		GamerFarm.Config.Settings.ApplyLegitMode(alwaysHuman, wasLegit: false);
		Check("turning human mode on takes booster packs from 'only when worth more' to never - 'always', chosen, stays",
			(turnedHuman.OpenBoosterPacks == 0) && (alwaysHuman.OpenBoosterPacks == 2));
		var worstHuman = new GamerFarm.Config.BotConfig { OpenBoosterPacks = GamerFarm.Core.Spare.WorstPull };
		worstHuman.LegitMode = true;
		GamerFarm.Config.Settings.ApplyLegitMode(worstHuman, wasLegit: false);
		var eitherHuman = new GamerFarm.Config.BotConfig { OpenBoosterPacks = GamerFarm.Core.Spare.EitherPull };
		eitherHuman.LegitMode = true;
		GamerFarm.Config.Settings.ApplyLegitMode(eitherHuman, wasLegit: false);
		Check("turning human mode on also takes the cheapest-three and when-either pack choices to never",
			(worstHuman.OpenBoosterPacks == 0) && (eitherHuman.OpenBoosterPacks == 0));
		Check("buying boosters is off by default, one switch under buying cards, explained with its tenth and an example",
			!new GamerFarm.Config.BotConfig().BuyBooster && GamerFarm.Config.Settings.FindBot("BuyBooster") is { Kind: GamerFarm.Config.SettingKind.Bool, ShowWhen: "BuyCards=true", Part: "Buying cards" } bb
				&& bb.Tooltip.Contains("at least a tenth less", StringComparison.Ordinal) && bb.Tooltip.Contains("3 packs at 0.10", StringComparison.Ordinal)
				&& (GamerFarm.Config.Settings.FindBot("BuyBoosterTaxes") == null));
		Check("the keep list explains full names", Def("SpareKeepItems").Tooltip.StartsWith("Full item names as the inventory shows them, separated by commas, e.g. Sans, Gordon Freeman (Foil). A name keeps that item in every game.", StringComparison.Ordinal));
		Check("only Steam's own items", Def("SpareItems").Tooltip.Contains("Only Steam's own items (cards, backgrounds, emoticons) - never game items or CS2 skins.", StringComparison.Ordinal)
			&& Def("SpareItems").Tooltip.Contains("Turning it on first shows what it would do, and asks you to confirm; off stops it at once.", StringComparison.Ordinal));
		Check("the descriptions use the choices' own words", Def("SpareAction").Tooltip.StartsWith("Best of gems or selling sells", StringComparison.Ordinal)
			&& Def("OpenBoosterPacks").Tooltip.Contains("\"Only when the cards are worth more\" opens", StringComparison.Ordinal));
		Check("unopened packs say sending or selling happens only while spare items is on, and sending needs the phone",
			Def("BoosterUnopened").Tooltip.Contains("Sending or selling them happens only while Spare items is on, and selling keeps to its limits.", StringComparison.Ordinal)
			&& Def("BoosterSendTo").Tooltip.Contains("Sending needs the phone to confirm unless the authenticator is added.", StringComparison.Ordinal));
		string fcDocs = File.ReadAllText(Path.Combine(fcRepo, "docs", "cards-and-idling.md"));
		string fcSettingsDoc = File.ReadAllText(Path.Combine(fcRepo, "docs", "settings.md"));
		Check("the docs say booster packs are never opened unless turned on - on every account",
			fcDocs.Contains("It's **never** by default on every account, robots too", StringComparison.Ordinal)
			&& fcSettingsDoc.Contains("*Open booster packs* (never by default on every account", StringComparison.Ordinal)
			&& !fcDocs.Contains("gems ok", StringComparison.Ordinal));
		Check("the selling price says what each choice is", Def("SpareSellPrice").Tooltip.Contains("\"A cent under the real price\" (the safe default)", StringComparison.Ordinal)
			&& Def("SpareSellPrice").Tooltip.Contains("the same as the cheapest, or the median (never under the cheapest)", StringComparison.Ordinal)
			&& Def("SpareSellPrice").Tooltip.Contains("\"A cent under the cheapest\" makes yours the cheapest", StringComparison.Ordinal));
		Check("Steam Points notifications are only real purchases", Def("SendPoints").Tooltip.EndsWith("Only real purchases are sent.", StringComparison.Ordinal));
		// 1.8.2: the unit is drawn after the box (Settings.UnitOf), so the label reads alone without it.
		Check("the units follow the box, the labels read alone",
			(Def("SpareRunHours").Label == "Look for spare items every") && (Def("PointsCheckEveryHours").Label == "Look at the points every") && (Def("SpareGapSeconds").Label == "Wait between items")
			&& (Def("SparePriceMaxAgeHours").Label == "Trust a price for") && (Def("SpareNewDays").Label == "Leave new items alone for")
			&& (Def("BoosterOpenNewDays").Label == "Leave new packs alone for") && (Def("SpareGemMarginPct").Label == "Gems must beat selling by")
			&& (Def("SpareRelistDays").Label == "Take down unsold listings after") && (Def("BoosterCheckHours").Label == "Look for packs every")
			&& new[] { "SpareRunHours", "SpareGapSeconds", "SpareNewDays", "SpareRelistDays", "BoosterCheckHours", "SpareGemMarginPct" }.All(n => GamerFarm.Config.Settings.UnitOf(Def(n)) != null));
		Check("relisting's description says only its own listings", Def("SpareRelistDays").Tooltip.Contains("Listings you made yourself are never touched.", StringComparison.Ordinal));
		string fcPointsHelp = Commands.Resolve("points")!.Help;
		Check("Steam Points with a capital P", fcPointsHelp.StartsWith("Steam Points each account", StringComparison.Ordinal) && !fcPointsHelp.Contains("Steam points", StringComparison.Ordinal));
		await offBot.DisposeAsync();
		await okBot.DisposeAsync();
		await fcHuman.DisposeAsync();
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(fcRealRoot);
		GamerFarm.Core.SpareLedger.ForgetLoaded();

		TestTemp.Gone(fcRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.0: live-stats batches every 6 hours, Steam Awards answers merged, the queue item on human time, the
// day's main-game share, the software read off the library's path, saves while a reload reads ──
internal static async Task Block233Async() {
	const BindingFlags FdI = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
	string fdRealRoot = GamerFarm.Config.ConfigStore.Root;
	string fdTmpRoot = Path.Combine(Path.GetTempPath(), "nf-live-stats-sends-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(fdTmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(fdTmpRoot);
	bool fdWasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	MethodInfo fdFtReset = typeof(GamerFarm.Core.FarmTotals).GetMethod("Reset", BindingFlags.Static | BindingFlags.NonPublic)!;
	string? fdPingUrl = Environment.GetEnvironmentVariable("GAMERFARM_PING_URL");
	// No history from before here: the one-time catch-up has checks of its own.
	FieldInfo fdPast = typeof(GamerFarm.Core.FarmTotals).GetField("PastTotals", BindingFlags.Static | BindingFlags.NonPublic)!;
	object? fdPastWas = fdPast.GetValue(null);
	fdPast.SetValue(null, new Func<(double, int, int, int)>(static () => (0, 0, 0, 0)));

	try {
		// 2. Live stats: a batch every ~6 hours, not every ping; a batch gamer.mom hasn't taken still goes every time.
		Environment.SetEnvironmentVariable("GAMERFARM_PING_URL", null);
		fdFtReset.Invoke(null, null);
		GamerFarm.Config.GlobalConfig fdShare = new();
		DateTime fd0 = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
		Check("live stats: a new batch is made every 6 hours", GamerFarm.Core.FarmTotals.BatchEvery == TimeSpan.FromHours(6));
		GamerFarm.Core.FarmTotals.ForPing(fdShare, 1, fd0);   // starts the window
		GamerFarm.Core.FarmTotals.NotePlay(fdShare, 60, 1, fd0.AddMinutes(30));
		bool hourly = (GamerFarm.Core.FarmTotals.ForPing(fdShare, 1, fd0.AddHours(1)) == null) && (GamerFarm.Core.FarmTotals.ForPing(fdShare, 1, fd0.AddHours(5.9)) == null);
		Check("live stats: an hour's hours don't make a batch of their own - they wait for the 6-hour one (1 KV write a ping was too many)",
			hourly && (GamerFarm.Core.FarmTotals.Unsent() is { FreshHours: 1.0, Waiting: null }));
		GamerFarm.Core.FarmTotals.NotePlay(fdShare, 60, 1, fd0.AddHours(3));
		GamerFarm.Core.FarmTotals.Batch? fdB1 = GamerFarm.Core.FarmTotals.ForPing(fdShare, 1, fd0.AddHours(6));
		Check("live stats: at 6 hours one batch with everything since", fdB1 is { Hours: 2.0 }, $"{fdB1}");
		Check("live stats: not taken yet - the same batch goes with the very next ping (an hour on), and the one after",
			(GamerFarm.Core.FarmTotals.ForPing(fdShare, 1, fd0.AddHours(7)) == fdB1) && (GamerFarm.Core.FarmTotals.ForPing(fdShare, 1, fd0.AddHours(8)) == fdB1));
		GamerFarm.Core.FarmTotals.Acknowledged(fdB1!.B, fd0.AddHours(8));
		GamerFarm.Core.FarmTotals.NotePlay(fdShare, 60, 1, fd0.AddHours(9));
		Check("live stats: taken at 8h - the next batch waits for 6 hours after the last was made (12h), not the next ping",
			(GamerFarm.Core.FarmTotals.ForPing(fdShare, 1, fd0.AddHours(9)) == null) && (GamerFarm.Core.FarmTotals.ForPing(fdShare, 1, fd0.AddHours(12)) is { Hours: 1.0 }));

		// ...and through the ping: hourly pings carry a batch only every 6 hours.
		fdFtReset.Invoke(null, null);
		File.Delete(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "farm-totals.json"));   // the batch above isn't this one's
		GamerFarm.Core.FarmTotals.ForPing(fdShare, 1, DateTime.UtcNow.AddHours(-7));
		GamerFarm.Core.FarmTotals.NotePlay(fdShare, 60, 2, DateTime.UtcNow.AddHours(-3));
		FakePing fdSite = new(async (req, ct) => {
			string sent = await req.Content!.ReadAsStringAsync(ct);
			using System.Text.Json.JsonDocument d = System.Text.Json.JsonDocument.Parse(sent);
			string got = d.RootElement.TryGetProperty("b", out System.Text.Json.JsonElement b) ? $",\"got\":\"{b.GetString()}\"" : "";
			return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{\"users\":5,\"accounts\":9" + got + "}") };
		});
		List<bool> fdCarried = [];
		using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(fdSite)) {
			for (int i = 0; i < 3; i++) {
				GamerFarm.Core.FarmTotals.NotePlay(fdShare, 30, 1, DateTime.UtcNow);
				await GamerFarm.Core.UserCount.PingAsync(http, fdShare);
				fdCarried.Add(fdSite.Body.Contains("\"b\":", StringComparison.Ordinal));
			}
		}
		Check("live stats: through the ping - the first carries the batch, the next pings (hours left to 6) carry none", fdCarried.SequenceEqual([true, false, false]), string.Join(",", fdCarried));

		// 4. Steam Awards: Steam answering a nomination with only the new one doesn't make the others look undone.
		string fdSaleDir = Path.Combine(AppContext.BaseDirectory, "samples", "sale-events");
		string FdSample(string name) => File.ReadAllText(Path.Combine(fdSaleDir, name));
		FakeSaleWeb fdWeb = new() {
			Pages = { ["/steamawards/nominations"] = FdSample("steamawards-nominations.html"), ["/steamawards"] = FdSample("steamawards-over.html"), ["/sale/nextfest"] = FdSample("nextfest.html") },
			UserNominations = FdSample("GetUserNominations-empty.json"),
			Recommendations = FdSample("GetNominationRecommendations.json"),
			OnlyNewInAnswer = true
		};
		GamerFarm.Modules.SaleEventsEngine fdEngine = new(fdWeb, () => new GamerFarm.Config.BotConfig(), _ => 0, new Random(1));
		await fdEngine.LookAsync(new DateTime(2026, 11, 26, 18, 0, 0, DateTimeKind.Utc), CancellationToken.None);
		int fdCategories = fdEngine.Nominations?.Categories.Count ?? 0;
		await GamerFarm.Modules.SaleEvents.DoStepsAsync(fdEngine, false, (0, 0), (_, _) => Task.CompletedTask, () => true, CancellationToken.None);
		Check("sale events: OnlyNewInAnswer - Steam answering with just the new nomination: each category nominated once (≤ categories), all kept as done",
			(fdCategories == 11) && (fdWeb.Nominates.Count <= fdCategories) && (fdWeb.Nominates.Select(n => n.Category).Distinct().Count() == fdWeb.Nominates.Count)
			&& (fdEngine.Nominated?.Count == 11) && !fdEngine.AnythingLeft && (fdWeb.Asked.Count <= 4 + (2 * fdCategories)),
			$"{fdWeb.Nominates.Count} nominations, {fdWeb.Asked.Count} calls");

		// 5. The sale's queue item on a human-mode account waits a human gap; a robot claims it straight away.
		GamerFarm.Config.BotConfig fdHumanCfg = new() { LegitMode = true }, fdRobotCfg = new();
		DateTime fdNow = DateTime.UtcNow;
		List<DateTime?> fdLater = [.. Enumerable.Range(0, 200).Select(_ => GamerFarm.Modules.EventItems.QueueItemAt(fdHumanCfg, fdNow))];
		Check("queue item: a human-mode account claims it a human gap later (5-30 min by default), never in the same breath as the queue",
			fdLater.All(t => (t is { } at) && (at >= fdNow.AddMinutes(fdHumanCfg.SaleHumanGapMinMinutes)) && (at <= fdNow.AddMinutes(fdHumanCfg.SaleHumanGapMaxMinutes)))
			&& (fdLater.Distinct().Count() > 1));
		Check("queue item: a robot claims it now", GamerFarm.Modules.EventItems.QueueItemAt(fdRobotCfg, fdNow) == null);
		string fdItemsSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "EventItems.cs"));
		Check("queue item: the loop goes by it (the claim straight after the queue is the robot's only)",
			fdItemsSrc.Contains("QueueItemAt(Bot.Cfg, DateTime.UtcNow) is { } later", StringComparison.Ordinal) && fdItemsSrc.Contains("_queueItemDue", StringComparison.Ordinal));

		// 6. The day's main-game share is rolled from the day's games as set - a family game in use for a moment doesn't change it.
		const ulong fdAlice = 76561190000000501UL, fdCarol = 76561190000000503UL;
		Type fdLibT = typeof(GamerFarm.Core.Library), fdHumT = typeof(GamerFarm.Modules.HumanMode);
		var fdCfg = new GamerFarm.Config.BotConfig { LegitMode = true, IncludeFamilyLibrary = true, GameWeights = "1808500:70, 730:15, 440:15", PureMainDayChancePct = 0 };
		var fdBot = new GamerFarm.Core.Bot("fd-day-share", fdCfg);
		var fdMode = new GamerFarm.Modules.HumanMode(fdBot);
		fdBot.AddModule(fdMode);
		List<GamerFarm.Core.Library.Entry> fdGames = [new(730, "Counter-Strike 2", 90000, DateTime.MinValue, 0), new(440, "Team Fortress 2", 5000, DateTime.MinValue, 0),
			new(1808500, "ARC Raiders", 19104, DateTime.MinValue, fdAlice)];
		fdLibT.GetField("_games", FdI)!.SetValue(fdBot.Library, fdGames);
		fdLibT.GetField("_byApp", FdI)!.SetValue(fdBot.Library, fdGames.ToDictionary(static e => e.AppId));
		fdLibT.GetProperty("Ready")!.SetValue(fdBot.Library, true);
		fdLibT.GetField("_copyOwners", FdI)!.SetValue(fdBot.Library, new Dictionary<uint, ulong[]> { [1808500] = [fdAlice] });
		fdLibT.GetProperty("Family", FdI)!.SetValue(fdBot.Library, new FakeFamily());
		fdLibT.GetMethod("NoteFamilyRunning", FdI)!.Invoke(fdBot.Library,
			[new List<(uint, IEnumerable<(ulong, ulong)>)> { (1808500u, new List<(ulong, ulong)> { (fdCarol, fdAlice) }) }]);
		MethodInfo fdRoll = fdHumT.GetMethod("RollFor", FdI)!;
		List<int> fdShares = [];
		List<int> fdBudgets = [];
		for (int i = 0; i < 20; i++) {
			fdRoll.Invoke(fdMode, [new DateTime(2026, 11, 1).AddDays(i), DateTime.MinValue, null]);
			fdShares.Add((int) fdHumT.GetField("_mainSharePct", FdI)!.GetValue(fdMode)!);
			fdBudgets.Add((int) fdHumT.GetField("_otherBudget", FdI)!.GetValue(fdMode)!);
		}
		Check("day: a family main game in use when the day is rolled - the day's share is still the 70% set (60-80), not 50% from the side games",
			fdShares.All(static s => s is >= 60 and <= 80), string.Join(",", fdShares));
		Check("day: ...with the side games still in the day", fdBudgets.Any(static b => b > 0), string.Join(",", fdBudgets));
		Check("day: ...while the game itself still isn't picked while it's in use", fdMode.Rotation.All(static w => w.Game != 1808500)
			&& Enumerable.Range(0, 300).All(_ => (uint) fdHumT.GetMethod("PickGame", FdI)!.Invoke(fdMode, [])! != 1808500));

		// 7. The software read runs beside the library read, not inside it: a slow app-info answer doesn't hold up a refresh.
		var fdLibBot = new GamerFarm.Core.Bot("fd-soft", new GamerFarm.Config.BotConfig());
		typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(fdLibBot, GamerFarm.Core.BotState.Online);
		typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(fdLibBot, 76561190000000599UL);
		var fdWebS = (GamerFarm.Core.WebSession) typeof(GamerFarm.Core.Bot).GetProperty("Web", FdI)!.GetValue(fdLibBot)!;
		fdWebS.Init(76561190000000599UL, "test-token");
		FakePing fdOwned = new((req, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) {
			Content = new StringContent(req.RequestUri!.AbsolutePath.Contains("GetOwnedGames", StringComparison.Ordinal)
				? """{"response":{"game_count":1,"games":[{"appid":730,"name":"Counter-Strike 2","playtime_forever":60}]}}"""
				: """{"response":{}}""")
		}));
		typeof(GamerFarm.Core.WebSession).GetField("_http", FdI)!.SetValue(fdWebS, new HttpClient(fdOwned, disposeHandler: false));
		var fdLicences = new Dictionary<uint, GamerFarm.Core.AppOwnership> {
			[730] = new(DateTime.UtcNow.AddYears(-3), true, true, Permanent: true),
			[911001] = new(DateTime.UtcNow.AddYears(-1), false, true, Permanent: true),   // software
			[911002] = new(DateTime.UtcNow.AddYears(-1), false, true, Permanent: true)    // an app Steam gives no type for
		};
		fdLibT.GetProperty("LicenceFeed", FdI)!.SetValue(fdLibBot.Library,
			(Func<Task<IReadOnlyDictionary<uint, GamerFarm.Core.AppOwnership>>>) (() => Task.FromResult<IReadOnlyDictionary<uint, GamerFarm.Core.AppOwnership>>(fdLicences)));
		var fdSlow = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		int fdAsked = 0;
		List<uint> fdAskedApps = [];
		fdLibT.GetProperty("AppInfoFeed", FdI)!.SetValue(fdLibBot.Library, (Func<List<uint>, CancellationToken, Task<Dictionary<uint, (string Type, string Name)>>>) (async (apps, ct) => {
			Interlocked.Increment(ref fdAsked);
			lock (fdAskedApps) {
				fdAskedApps.AddRange(apps);
			}
			await fdSlow.Task.WaitAsync(ct);
			return apps.Contains(911001u) ? new Dictionary<uint, (string Type, string Name)> { [911001] = ("Application", "FD Tool"), [911002] = ("", "") } : [];   // 911002 answered, with no type
		}));
		Task<bool> fdRefresh = fdLibBot.Library.RefreshIfStaleAsync(TimeSpan.FromHours(6), CancellationToken.None);
		bool fdQuick = await Task.WhenAny(fdRefresh, Task.Delay(TimeSpan.FromSeconds(10))) == fdRefresh;
		SpinWait.SpinUntil(() => Volatile.Read(ref fdAsked) >= 1, TimeSpan.FromSeconds(10));   // the software read got to app info, and is held there
		Check("library: a slow software read (app info for thousands of licences) doesn't hold up the library refresh the hunter and upkeep wait on",
			fdQuick && fdRefresh.Result && fdLibBot.Library.Ready && (fdLibBot.Library.Find(730) != null) && (Volatile.Read(ref fdAsked) >= 1), $"done {fdQuick}, asked {fdAsked}");
		fdSlow.SetResult();
		Task? fdSoftTask = (Task?) fdLibT.GetProperty("SoftwareRead", FdI)?.GetValue(fdLibBot.Library);
		if (fdSoftTask != null) {
			await fdSoftTask.WaitAsync(TimeSpan.FromSeconds(10));
		}
		Check("library: ...and the software still comes in once app info answers", fdLibBot.Library.FindSoftware(911001)?.Name == "FD Tool");
		int fdAskedBefore = fdAskedApps.Count;
		fdLibT.GetProperty("RefreshedAt")!.SetValue(fdLibBot.Library, DateTime.UtcNow.AddHours(-7));
		await fdLibBot.Library.RefreshIfStaleAsync(TimeSpan.FromHours(6), CancellationToken.None);
		fdSoftTask = (Task?) fdLibT.GetProperty("SoftwareRead", FdI)?.GetValue(fdLibBot.Library);
		if (fdSoftTask != null) {
			await fdSoftTask.WaitAsync(TimeSpan.FromSeconds(10));
		}
		Check("library: an app Steam gave no type for isn't asked about again at the next refresh (once a run)",
			(fdAskedBefore == 2) && (fdAskedApps.Count == fdAskedBefore), $"{fdAskedBefore} then {fdAskedApps.Count}: {string.Join(",", fdAskedApps)}");
		await fdLibBot.DisposeAsync();

		// 8. A save while something else is reading the file (a reload reads every account's file outside its lock) lands -
		// it used to fail ("access denied") and the reload then put the older file back in memory.
		string fdFile = Path.Combine(fdTmpRoot, "atomic.json");
		File.WriteAllText(fdFile, "0");
		int fdWriteFails = 0, fdTorn = 0;
		MethodInfo fdReadShared = typeof(GamerFarm.Config.ConfigStore).GetMethod("ReadShared", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)!;
		using (CancellationTokenSource fdStop = new()) {
			Task fdReader = Task.Run(() => {
				while (!fdStop.IsCancellationRequested) {
					try {
						string text = (string) fdReadShared.Invoke(null, [fdFile])!;
						if (!int.TryParse(text, out _)) {
							Interlocked.Increment(ref fdTorn);
						}
						Thread.Sleep(1);   // a reader that does something with what it read, like a reload
					} catch (TargetInvocationException e) when (e.InnerException is IOException or UnauthorizedAccessException) {
						// mid-replace: the reader tries again
					}
				}
			});
			for (int i = 1; i <= 500; i++) {
				try {
					GamerFarm.AtomicFile.Write(fdFile, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
				} catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
					fdWriteFails++;
				}
			}
			fdStop.Cancel();
			await fdReader;
		}
		string fdMgrSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "BotManager.cs"));
		int fdSyncAt = fdMgrSrc.IndexOf("public async Task SyncFromDiskAsync()", StringComparison.Ordinal);
		string fdSync = fdSyncAt < 0 ? "" : fdMgrSrc[fdSyncAt..fdMgrSrc.IndexOf("private void Wire(", fdSyncAt, StringComparison.Ordinal)];
		Check("reload: an account's file is read only under its lock - the reload lists the names, it doesn't read every file first",
			fdSync.Contains("ConfigStore.BotNames()", StringComparison.Ordinal) && !fdSync.Contains("LoadBots()", StringComparison.Ordinal)
			&& GamerFarm.Config.ConfigStore.BotNames().Count == 0);
		Check("saves: 500 saves while the file is read again and again - every one lands, none half-written", (fdWriteFails == 0) && (fdTorn == 0) && (File.ReadAllText(fdFile) == "500"),
			$"{fdWriteFails} failed, {fdTorn} torn");
	} finally {
		Environment.SetEnvironmentVariable("GAMERFARM_PING_URL", fdPingUrl);
		GamerFarm.Config.ConfigStore.UseRoot(fdRealRoot);
		fdFtReset.Invoke(null, null);
		fdPast.SetValue(null, fdPastWas);
		GamerFarm.Log.Suppressed = fdWasSuppressed;

		TestTemp.Gone(fdTmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.0: wording and grouping from the readability review ──
internal static async Task Block234Async() {
	string ftRoot = "";

	for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir != null; dir = dir.Parent) {
		if (File.Exists(Path.Combine(dir.FullName, "src", "GamerFarm", "wwwroot", "app.js"))) {
			ftRoot = dir.FullName;
			break;
		}
	}

	string FtRead(params string[] parts) => File.ReadAllText(Path.Combine([ftRoot, .. parts])).Replace("\r\n", "\n");
	string ftApp = FtRead("src", "GamerFarm", "wwwroot", "app.js");
	GamerFarm.Config.SettingDef FtBot(string n) => GamerFarm.Config.Settings.FindBot(n)!;
	GamerFarm.Config.SettingDef FtGlobal(string n) => GamerFarm.Config.Settings.FindGlobal(n)!;

	// 2. one name for non-human accounts: robot accounts
	// 1.8.2: robot mode only, and hidden - nobody needs to tune it.
	Check("readability: the robot-account wait between steps is robot mode only", FtBot("SaleGapMinSeconds") is { Mode: "rage", Hidden: true, Label: "Shortest wait between steps" }, FtBot("SaleGapMinSeconds").Label);
	Check("readability: human-mode sale events say \"a human-mode account\", not \"your main\"",
		FtBot("SaleEventsHumanToo").Tooltip.Contains("so a human-mode account only does", StringComparison.Ordinal) && FtBot("SaleEventsHumanToo").Tooltip.Contains("Robot accounts always take part", StringComparison.Ordinal));
	string[] ftNew = ["SendPoints", "SendItems", "SendScamWarnings", "NotifyScam", "ScamWatchTrustedDevices", "SendHealthAlerts", "NotifyHealth",
		"ShareFarmTotals", "BackupAuto", "BackupFolder", "BackupPassword", "BackupKeep", "BackupHour", "BackupJitterMinutes", "BackupIncludeSettings", "BackupIncludeAccounts",
		"BackupIncludeAuthenticators", "BackupIncludeHistory", "BackupIncludeLogs", "BackupMessages", "BackupLocalCopy", "BackupRetryMinutes", "PhoneInstallHint",
		"BorrowFamilyCopy", "FamilyWaitMinutes", "SaleEvents", "SaleEventsHumanToo", "SaleAwardsNominate", "SaleAwardsVote", "ClaimEventItems", "SaleQuests", "SaleNextFest",
		"SaleNominatePick", "SaleGapMinSeconds", "SaleGapMaxSeconds", "SaleHumanGapMinMinutes", "SaleHumanGapMaxMinutes", "SaleCheckHours", "WatchForScams", "ScamWatchStopTrades",
		"ScamWatchCancelOffers", "ScamWatchRevokeKey", "ScamWatchApiKey", "ScamWatchDevices", "ScamWatchDetails", "ScamWatchSessions", "ScamWatchMinMinutes", "ScamWatchMaxMinutes",
		"WatchHealth", "HealthAlertBans", "HealthAlertTradeHold", "HealthAlertMarket", "HealthAlertLimited", "HealthAlertGuard", "HealthAlertPhone", "HealthMinHours", "HealthMaxHours"];
	if (!OperatingSystem.IsWindows()) {
		ftNew = [.. ftNew.Where(static n => n is not ("NotifyScam" or "NotifyHealth"))];   // pop-ups are Windows-only settings: not on the list elsewhere
	}
	List<string> ftOddNames = [.. ftNew.Select(static n => GamerFarm.Config.Settings.Find(n)!)
		.Where(static d => (d.Label + " " + d.Tooltip) is var s && (s.Contains("farm account", StringComparison.OrdinalIgnoreCase) || s.Contains("the others", StringComparison.OrdinalIgnoreCase) || s.Contains("your main", StringComparison.OrdinalIgnoreCase)))
		.Select(static d => d.Name)];
	Check("readability: no new 1.8.0 setting calls them \"farm accounts\", \"the others\" or \"your main\"", ftOddNames.Count == 0, string.Join(", ", ftOddNames));

	// 3 + 4. min/max read the right way round, each reading alone, and every new number setting has its unit (after the box since 1.8.2)
	(string Name, string Label)[] ftLabels = [
		("ScamWatchMinMinutes", "Shortest wait between scam looks"), ("ScamWatchMaxMinutes", "Longest wait between scam looks"),
		("HealthMinHours", "Shortest wait between health checks"), ("HealthMaxHours", "Longest wait between health checks"),
		("BackupKeep", "Keep the last"), ("BackupRetryMinutes", "Try again after"), ("BackupJitterMinutes", "Up to this many minutes later"),
		("FamilyWaitMinutes", "Wait after a family member stops"),
		("SaleGapMaxSeconds", "Longest wait between steps"), ("SaleHumanGapMinMinutes", "Shortest wait between steps, human mode"), ("SaleHumanGapMaxMinutes", "Longest wait between steps, human mode"),
		("SaleCheckHours", "Look for events every")];
	List<string> ftWrong = [.. ftLabels.Where(static p => GamerFarm.Config.Settings.Find(p.Name)!.Label != p.Label).Select(static p => p.Name + ": " + GamerFarm.Config.Settings.Find(p.Name)!.Label)];
	Check("readability: wait labels read shortest/up to, and each says its unit", ftWrong.Count == 0, string.Join(" | ", ftWrong));
	List<string> ftNoUnit = [.. ftNew.Select(static n => GamerFarm.Config.Settings.Find(n)!)
		.Where(static d => d.Kind is GamerFarm.Config.SettingKind.Int or GamerFarm.Config.SettingKind.Float)
		.Where(static d => GamerFarm.Config.Settings.UnitOf(d) == null)
		.Select(static d => d.Name)];
	Check("readability: every new 1.8.0 number setting (outside spare items, packs, points) has its unit", ftNoUnit.Count == 0, string.Join(", ", ftNoUnit));
	string ftTrades = FtRead("docs", "trades.md");
	Check("readability: docs/trades.md gives how often each looks as the range it is (an internal setting since 1.8.2)",
		ftTrades.Contains("| How often it looks (`ScamWatchMinMinutes` / `ScamWatchMaxMinutes`, not on the page) | 30 to 60 minutes |", StringComparison.Ordinal)
		&& ftTrades.Contains("| How often it checks (`HealthMinHours` / `HealthMaxHours`, not on the page) | 5 to 7 hours |", StringComparison.Ordinal) && !ftTrades.Contains("Look at least every", StringComparison.Ordinal));

	// 5. every Steam Family setting in the Steam Family group, next to each other
	string[] ftFamily = ["IncludeFamilyLibrary", "YieldToFamily", "BorrowFamilyCopy", "FamilyWaitMinutes"];
	List<int> ftFamilyAt = [.. ftFamily.Select(static n => GamerFarm.Config.Settings.Bot.ToList().FindIndex(d => d.Name == n))];
	Check("readability: the four Steam Family settings are all in the Steam Family part, together",
		ftFamily.All(n => FtBot(n).Part == GamerFarm.Config.Settings.SecFamily) && (ftFamilyAt.Max() - ftFamilyAt.Min() == 3)
		&& GamerFarm.Config.Settings.Bot.Count(static d => d.Part == GamerFarm.Config.Settings.SecFamily) == 4, string.Join(",", ftFamilyAt));
	Check("readability: the family wait's text is the plain one",
		FtBot("FamilyWaitMinutes").Tooltip == "Minutes a family-shared game is left alone after someone in your Steam Family stops playing it, e.g. 20 - people often start again. 0 uses it straight away.");
	string ftHelpFam = await Commands.RunAsync(new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false }), "help IncludeFamilyLibrary");
	Check("readability: 'help IncludeFamilyLibrary' still explains it after the move", ftHelpFam.Contains("Also uses games shared with this account", StringComparison.Ordinal), ftHelpFam);

	// 6. "Share my hours and cards totals" sits right under "Count me as a user", no one-setting group
	List<GamerFarm.Config.SettingDef> ftG = [.. GamerFarm.Config.Settings.Global];
	int ftCount = ftG.FindIndex(static d => d.Name == "CountMeAsUser");
	Check("readability: \"Share my hours and cards totals\" is directly under \"Count me as a user\", in its group",
		(ftCount >= 0) && (ftCount + 1 < ftG.Count) && (ftG[ftCount + 1].Name == "ShareFarmTotals") && (ftG[ftCount + 1].Section == ftG[ftCount].Section));
	Check("readability: no \"Live stats\" group of one any more", !ftG.Any(static d => d.Section == "Live stats")
		&& !typeof(GamerFarm.Config.Settings).GetFields().Any(static f => f.Name == "SecLiveStats"));

	// 7. the two backups told apart
	Check("readability: 'backup' help tells the quick zip and the password-locked backup apart",
		Commands.All.First(static c => c.Name == "backup").Help == "'backup' saves a quick zip into the backups folder next to gamer.farm - its saved logins only open on this PC. For the password-locked backup that opens on any PC: 'backup now' makes one right away, 'backup status' says when the last was made and the next is due. Restore either from the dashboard (Settings, Backup & restore) or the first-run setup.");
	int ftPanel = ftApp.IndexOf("function backupPanel()", StringComparison.Ordinal);
	string ftPanelText = ftPanel < 0 ? "" : ftApp[ftPanel..ftApp.IndexOf("\n}\n", ftPanel, StringComparison.Ordinal)];
	Check("readability: Backup & restore points at Backups for a backup that opens on any PC",
		ftPanelText.Contains("t('For a backup that opens on any PC if this one dies, use Backups above.')", StringComparison.Ordinal));

	// 8-10. the backup password, the nominate pick, the events master switch
	Check("readability: changing the backup password says older backups keep the old one",
		FtGlobal("BackupPassword").Tooltip.EndsWith("Changing it only locks the backups made after the change - older ones still need the old password.", StringComparison.Ordinal));
	Check("readability: \"Which game to nominate\"", FtBot("SaleNominatePick").Label == "Which game to nominate");
	Check("readability: the events switch says it stops free Points Shop items too",
		FtBot("SaleEvents").Tooltip.Contains("the daily sticker, free Points Shop items, the discovery queue, award nominations and votes", StringComparison.Ordinal));

	// 11. the dashboard docs say it plainly; the details live in safety-and-faq
	string ftDash = FtRead("docs", "dashboard.md"), ftFaq = FtRead("docs", "safety-and-faq.md");
	Check("readability: docs/dashboard.md says strong encryption in plain words, safety-and-faq keeps the details",
		ftDash.Contains("(strong encryption - without the password it can't be opened)", StringComparison.Ordinal) && !ftDash.Contains("PBKDF2", StringComparison.Ordinal)
		&& ftFaq.Contains("AES-256-GCM", StringComparison.Ordinal) && ftFaq.Contains("PBKDF2-SHA256", StringComparison.Ordinal) && ftFaq.Contains("600,000", StringComparison.Ordinal));

	// every language: the changed labels carry their unit, and the new backup line is there
	List<string> ftLangBad = [];

	foreach (string file in Directory.GetFiles(Path.Combine(ftRoot, "src", "GamerFarm", "wwwroot", "lang"), "*.json")) {
		using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
		System.Text.Json.JsonElement s = doc.RootElement.GetProperty("settings"), ui = doc.RootElement.GetProperty("ui");

		foreach (string n in (string[])["ScamWatchMinMinutes", "ScamWatchMaxMinutes", "HealthMinHours", "HealthMaxHours", "BackupKeep", "BackupRetryMinutes", "FamilyWaitMinutes",
			"SaleGapMinSeconds", "SaleGapMaxSeconds", "SaleHumanGapMinMinutes", "SaleHumanGapMaxMinutes", "SaleCheckHours"]) {
			string label = s.GetProperty(n).GetProperty("label").GetString() ?? "";

			// The unit is after the box now: the label reads alone, without it and without a leading "...".
			if ((label.Trim().Length == 0) || label.StartsWith("...", StringComparison.Ordinal) || label.Contains("(min", StringComparison.OrdinalIgnoreCase)) {
				ftLangBad.Add($"{Path.GetFileName(file)} {n}: {label}");
			}
		}

		if (ui.TryGetProperty("Live stats", out _) || !ui.TryGetProperty("For a backup that opens on any PC if this one dies, use Backups above.", out _)) {
			ftLangBad.Add($"{Path.GetFileName(file)} ui");
		}
	}

	Check("readability: every language pack has the changed labels, reading alone, and the new backup line", ftLangBad.Count == 0, string.Join(" | ", ftLangBad));

	// upgrade: an old config without "Share my hours and cards totals" takes it from "Count me as a user" - someone who had
	// counting off never starts sending totals by turning counting on later
	string ftRealRoot = GamerFarm.Config.ConfigStore.Root;
	string ftTmp = Path.Combine(Path.GetTempPath(), "nf-ft-share-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(ftTmp, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(ftTmp);

	try {
		File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, """{ "CountMeAsUser": false }""");
		GamerFarm.Config.GlobalConfig ftOff = GamerFarm.Config.ConfigStore.LoadGlobal();
		GamerFarm.Config.GlobalConfig ftOffAgain = GamerFarm.Config.ConfigStore.LoadGlobal();
		File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, """{ "CountMeAsUser": true }""");
		GamerFarm.Config.GlobalConfig ftOn = GamerFarm.Config.ConfigStore.LoadGlobal();
		File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, """{ "CountMeAsUser": false, "ShareFarmTotals": true }""");
		GamerFarm.Config.GlobalConfig ftKept = GamerFarm.Config.ConfigStore.LoadGlobal();
		Check("upgrade: an old config with Count me as a user off loads with Share my totals off (and it sticks)", !ftOff.ShareFarmTotals && !ftOffAgain.ShareFarmTotals);
		Check("upgrade: an old config with Count me as a user on loads with Share my totals on", ftOn.ShareFarmTotals);
		Check("upgrade: a Share my totals already in the file is never changed", ftKept.ShareFarmTotals);
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(ftRealRoot);

		TestTemp.Gone(ftTmp);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.0: the scam watch hold stops every automatic send, health alerts bans, a denied key page is a baseline ──
internal static async Task Block235Async() {
	BindingFlags faAny = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
	void FaSet(object o, string prop, object? v) => o.GetType().GetProperty(prop, faAny)!.SetValue(o, v);
	string faSamples = Path.Combine(AppContext.BaseDirectory, "samples", "scamwatch");
	string FaPage(string name) => File.ReadAllText(Path.Combine(faSamples, name));
	string faRealRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig faRealGlobal = GamerFarm.Config.Live.Global;
	string faTmp = Path.Combine(Path.GetTempPath(), "nf-scam-hold-" + Guid.NewGuid().ToString("N"));
	List<(Topic Topic, string Source, string Text)> faHeard = [];
	Action<Topic, string, string> faListen = (topic, source, text) => {
		lock (faHeard) {
			faHeard.Add((topic, source, text));
		}
	};
	int FaHeard(string source, Topic topic) {
		lock (faHeard) {
			return faHeard.Count(h => (h.Source == source) && (h.Topic == topic));
		}
	}
	Log.Published += faListen;
	GamerFarm.Config.ConfigStore.UseRoot(faTmp);
	GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig();

	try {
		var faMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var faBots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(faMgr)!;
		void FaSteamId(GamerFarm.Core.Bot b, ulong id) => typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(b, id);
		long FaMark() => Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		List<Log.Entry> FaSince(long mark, string source) => [.. Log.Recent(500).Where(e => (e.Seq > mark) && (e.Source == source))];

		// ── finding 1: one gate for every automatic send, swap and listing ──
		var hcfg = new GamerFarm.Config.BotConfig { TradeMasters = "76561198000000077" };
		var held = new GamerFarm.Core.Bot("hold-held", hcfg);
		var hwatch = new GamerFarm.Modules.ScamWatch(held);
		held.AddModule(hwatch);
		faBots[held.Name] = held;
		FaSteamId(held, 76561198000000011UL);
		GamerFarm.Modules.ScamWatch.SavedLoginRefused(held, SteamKit2.EResult.AccessDenied, null);   // a warning: every session signed out
		Check("hold: the account is held after a scam watch warning", GamerFarm.Modules.ScamWatch.HoldsTrades(held));
		Check("hold: the gate says why while held", GamerFarm.Modules.ScamWatch.HeldBack(held) is { } why && why.Contains("scamwatch ok hold-held", StringComparison.Ordinal));

		// The card sweep's send and the timed send's path (Looting.SendToMasterAsync): held, and nothing read for it.
		string sweep = await GamerFarm.Core.Looting.SendToMasterAsync(held);
		Check("hold: 'send when farming finishes' (send to your own account) sends nothing while held", sweep.Contains("scam watch", StringComparison.Ordinal), sweep);
		string toOther = await GamerFarm.Core.Looting.SendItemsAsync(held, 76561198000000077UL, null, "cards");
		Check("hold: a send to another account sends nothing while held", toOther.Contains("scam watch", StringComparison.Ordinal), toOther);
		MethodInfo faThese = typeof(GamerFarm.Core.Looting).GetMethod("SendTheseAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
		GamerFarm.Core.SpareItem faSack = new(72, 753, GamerFarm.Core.SpareKind.GemSack, "753-Sack of Gems", "Sack of Gems", true, true, 2);
		string these = await (Task<string>) faThese.Invoke(null, [held, "hold-nobody", new List<GamerFarm.Core.SpareItem> { faSack }, CancellationToken.None])!;
		Check("hold: sending gem sacks or booster packs (Looting.SendTheseAsync) sends nothing while held", these.Contains("scam watch", StringComparison.Ordinal), these);
		var faPartner = new GamerFarm.Core.Bot("hold-partner", new GamerFarm.Config.BotConfig());
		GamerFarm.Core.Looting.Item faCard = new(1, 1, 0, 1, "Trading Card", "Card", 753, 6, 440);
		(bool swapOk, string swapSaid) = await GamerFarm.Core.Looting.SwapAsync(held, faPartner, [faCard], [faCard with { AssetId = 2 }]);
		Check("hold: a card swap offer isn't sent while held", !swapOk && swapSaid.Contains("scam watch", StringComparison.Ordinal), swapSaid);
		MethodInfo faOffer = typeof(GamerFarm.Core.Looting).GetMethod("SendOfferAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
		(bool offerOk, string offerSaid) = await (Task<(bool, string)>) faOffer.Invoke(null, [held, 76561198000000077UL, new List<GamerFarm.Core.Looting.Item> { faCard }, "", CancellationToken.None, null])!;
		Check("hold: the lowest send of all (every trade offer it makes) refuses while held", !offerOk && offerSaid.Contains("scam watch", StringComparison.Ordinal), offerSaid);
		string listed = await GamerFarm.Core.Seller.SellAsync(held, [new GamerFarm.Core.Seller.Offer(5, "Fake Game", "Card", 10, 9, 7, "440-Card")], CancellationToken.None);
		Check("hold: nothing is listed on the market while held", listed.Contains("scam watch", StringComparison.Ordinal), listed);
		Check("hold: stale listings aren't taken down to relist while held", (await GamerFarm.Core.Seller.RelistAsync(held, CancellationToken.None)) == (0, 0));
		Check("hold: spare items and packs see the hold through the real Steam door", new GamerFarm.Core.LiveSpareSteam(held).Held);
		string farmerSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "CardFarmer.cs"));
		Check("hold: the end-of-farming sweep waits out a hold, then sends", farmerSrc.Contains("while (!gate.Open || ScamWatch.HoldsTrades(Bot))", StringComparison.Ordinal));

		// Spare items and packs, with a pretend Steam: nothing sold, sent or counted against today's caps while held.
		DateTime faNow = DateTime.Now;
		var faHeldSteam = new FakeSpareSteamHeld { Held = true };
		GamerFarm.Core.SpareItem FaSpare(ulong id) => new(id, 440, GamerFarm.Core.SpareKind.Card, "440-Card", "Card", true, true);
		GamerFarm.Core.SpareDecision FaSell(ulong id) => new(FaSpare(id), GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("spare"), 10, 0, 9, 7);
		var faPlan = new GamerFarm.Core.SparePlan([FaSell(1), FaSell(2)]);
		var faLedger = GamerFarm.Core.SpareLedger.Load("hold-spare");
		faLedger.Approved = true;
		var faRules = new GamerFarm.Core.SpareRules { On = true, PerRun = 10 };
		var faDone = await GamerFarm.Core.SpareRun.ActAsync(faPlan, faRules, faLedger, faHeldSteam, "hold-spare", () => faNow, CancellationToken.None);
		Check("hold: spare items list nothing while held, and say why", (faHeldSteam.Sold.Count == 0) && (faDone.Sold == 0)
			&& (faDone.Stopped?.ToEnglish().Contains("scam watch", StringComparison.Ordinal) == true), faDone.ToString());
		Check("hold: ...and nothing held back counts against today's caps", faLedger.DoneItems == 0);
		await GamerFarm.Core.SpareRun.GemsAfterAsync([faSack], 3, 0, "main", faHeldSteam, _ => null, faRules, faLedger, () => faNow, "hold-spare", CancellationToken.None);
		await GamerFarm.Core.SpareRun.GemsAfterAsync([faSack], 4, 0, "", faHeldSteam, _ => FaSell(72) with { Item = faSack }, faRules, faLedger, () => faNow, "hold-spare", CancellationToken.None);
		Check("hold: gem sacks are neither sent nor sold while held", (faHeldSteam.Sent.Count == 0) && (faHeldSteam.Sold.Count == 0));
		GamerFarm.Core.SpareItem faPack = new(80, 440, GamerFarm.Core.SpareKind.BoosterPack, "440-Fake Booster Pack", "Fake Booster Pack", true, true);
		List<GamerFarm.Core.Spare.PackDecision> faPacks = [new(faPack, false, new GamerFarm.Core.Said("worth more sealed"), Disposable: true)];
		GamerFarm.Core.Said? packSend = await GamerFarm.Core.SpareRun.UnopenedAsync(faPacks, 1, "main", faHeldSteam, _ => null, faRules, faLedger, () => faNow, CancellationToken.None, "hold-spare");
		await GamerFarm.Core.SpareRun.UnopenedAsync(faPacks, 2, "", faHeldSteam, p => FaSell(80) with { Item = p }, faRules, faLedger, () => faNow, CancellationToken.None, "hold-spare");
		Check("hold: unopened packs are neither sent nor sold while held, and it says so", (faHeldSteam.Sent.Count == 0) && (faHeldSteam.Sold.Count == 0)
			&& (packSend?.ToEnglish().Contains("scam watch", StringComparison.Ordinal) == true), packSend?.ToEnglish() ?? "null");

		// You typed it: it goes ahead, with a warning line - once. And only for that command: the hold stands for the rest.
		long faMark = FaMark();
		string? asYou = await GamerFarm.Modules.ScamWatch.AsYouAskedAsync(() => Task.FromResult(GamerFarm.Modules.ScamWatch.HeldBack(held) ?? GamerFarm.Modules.ScamWatch.HeldBack(held)));
		List<Log.Entry> warned = [.. FaSince(faMark, held.Name).Where(static e => e.Level == "WARN")];
		Check("hold: a command you typed still works while held, with one warning line", (asYou == null) && (warned.Count == 1)
			&& warned[0].Said.ToEnglish().Contains("because you asked", StringComparison.Ordinal), string.Join(" | ", warned.Select(static e => e.Said.ToEnglish())));
		Check("hold: ...and only that command - the hold still stands after it", GamerFarm.Modules.ScamWatch.HeldBack(held) != null);
		string typedSend = await Commands.RunAsync(faMgr, "send hold-held");
		Check("hold: 'send' typed by you isn't stopped by the hold (here it only finds the account signed out)",
			!typedSend.Contains("scam watch", StringComparison.Ordinal) && typedSend.Contains("not logged in", StringComparison.Ordinal), typedSend);
		string cmdSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Commands.cs"))
			+ File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Commands.Spare.cs"));
		Check("hold: 'send', 'sell', 'gems do', 'booster open do' and 'match do' are yours - warned, not stopped",
			cmdSrc.Contains("ScamWatch.AsYouAskedAsync(() => to != null ? Looting.SendItemsAsync", StringComparison.Ordinal)
			&& cmdSrc.Contains("ScamWatch.AsYouAskedAsync(() => SellNowAsync(", StringComparison.Ordinal)
			&& cmdSrc.Contains("ScamWatch.AsYouAskedAsync(() => SpareRun.RunAsync(b, act: true", StringComparison.Ordinal)
			&& cmdSrc.Contains("ScamWatch.AsYouAskedAsync(() => SpareRun.PacksAsync(", StringComparison.Ordinal)
			&& cmdSrc.Contains("ScamWatch.AsYouAskedAsync(() => MatchNowAsync(", StringComparison.Ordinal));

		// ── finding 4: while held, offers are still looked at and announced - but nothing is answered by itself ──
		hcfg.TradeDelayMinMinutes = 30;
		hcfg.TradeDelayMaxMinutes = 40;
		var trading = new GamerFarm.Modules.Trading(held);
		held.AddModule(trading);
		const ulong FaStranger = 76561198000000099UL;
		var faKnown = (System.Collections.IDictionary) typeof(GamerFarm.Core.Bot).Assembly.GetType("GamerFarm.Core.SteamNames")!
			.GetField("Known", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
		faKnown[FaStranger] = ("Fake Friend", DateTime.UtcNow);
		GamerFarm.Core.TradeOffers.Item faGift = new(753, "6", 1, 1, 0, 1, "Trading Card", "Gift Card", 440, true);
		List<GamerFarm.Core.TradeOffers.Offer> faLive = [new(901, FaStranger, GamerFarm.Core.TradeOffers.Active, false, null, [], [faGift])];
		FaSet(trading, "ReadOffers", (Func<CancellationToken, Task<List<GamerFarm.Core.TradeOffers.Offer>?>>) (_ => Task.FromResult<List<GamerFarm.Core.TradeOffers.Offer>?>(faLive)));
		MethodInfo faCheck = typeof(GamerFarm.Modules.Trading).GetMethod("CheckAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
		int tradesBefore = FaHeard(held.Name, Topic.Trades);
		await (Task) faCheck.Invoke(trading, [true, CancellationToken.None])!;
		List<string> announced;
		lock (faHeard) {
			announced = [.. faHeard.Where(h => (h.Source == held.Name) && (h.Topic == Topic.Trades)).Skip(tradesBefore).Select(static h => h.Text)];
		}
		Check("trades: while held, a new offer is still announced (Discord/Telegram/pop-up), saying it's held", (announced.Count == 1)
			&& announced[0].Contains("Fake Friend", StringComparison.Ordinal) && announced[0].Contains("scam watch", StringComparison.Ordinal), string.Join(" | ", announced));
		Check("trades: ...but it isn't queued to be accepted by itself", trading.WaitingCount == 0);
		hwatch.Clear();
		Task<bool> faWoke = held.WaitForTradeOfferAsync(TimeSpan.FromSeconds(3), CancellationToken.None);
		Check("trades: 'scamwatch ok' wakes the trade loop straight away", await faWoke);
		await (Task) faCheck.Invoke(trading, [true, CancellationToken.None])!;
		Check("trades: after 'scamwatch ok' the donation is queued to be accepted again", trading.WaitingCount == 1);

		// After 'scamwatch ok', every path goes again.
		Check("hold: after 'scamwatch ok' the gate is open", GamerFarm.Modules.ScamWatch.HeldBack(held) == null && !new GamerFarm.Core.LiveSpareSteam(held).Held);
		sweep = await GamerFarm.Core.Looting.SendToMasterAsync(held);
		Check("hold: after 'scamwatch ok' a send goes ahead (here it only finds the account signed out)", sweep.Contains("not logged in", StringComparison.Ordinal), sweep);
		these = await (Task<string>) faThese.Invoke(null, [held, "hold-nobody", new List<GamerFarm.Core.SpareItem> { faSack }, CancellationToken.None])!;
		Check("hold: after 'scamwatch ok' sending sacks or packs goes ahead", !these.Contains("scam watch", StringComparison.Ordinal), these);
		(swapOk, swapSaid) = await GamerFarm.Core.Looting.SwapAsync(held, faPartner, [faCard], [faCard with { AssetId = 2 }]);
		Check("hold: after 'scamwatch ok' a swap goes ahead", !swapSaid.Contains("scam watch", StringComparison.Ordinal), swapSaid);
		var faFree = new FakeSpareSteamHeld();
		var faLedger2 = GamerFarm.Core.SpareLedger.Load("hold-spare-free");
		faLedger2.Approved = true;
		var faDone2 = await GamerFarm.Core.SpareRun.ActAsync(faPlan, faRules, faLedger2, faFree, "hold-spare-free", () => faNow, CancellationToken.None);
		await GamerFarm.Core.SpareRun.GemsAfterAsync([faSack], 3, 0, "main", faFree, _ => null, faRules, faLedger2, () => faNow, "hold-spare-free", CancellationToken.None);
		await GamerFarm.Core.SpareRun.UnopenedAsync(faPacks, 1, "main", faFree, _ => null, faRules, faLedger2, () => faNow, CancellationToken.None, "hold-spare-free");
		Check("hold: not held, spare items list, and sacks and packs are sent", (faDone2.Sold == 2) && (faFree.Sold.Count == 2) && (faFree.Sent.Count == 2));

		// ── finding 3: a key page read as "no access" is a baseline of "no key" ──
		var kcfg = new GamerFarm.Config.BotConfig { ScamWatchDevices = false, ScamWatchDetails = false };
		var kbot = new GamerFarm.Core.Bot("hold-key", kcfg);
		var kwatch = new GamerFarm.Modules.ScamWatch(kbot);
		kbot.AddModule(kwatch);
		faBots[kbot.Name] = kbot;
		string keyPage = FaPage("apikey-denied.html");
		FaSet(kwatch, "Fetch", (Func<Uri, CancellationToken, Task<string?>>) ((_, _) => Task.FromResult<string?>(keyPage)));
		FaSet(kwatch, "CancelSent", (Func<CancellationToken, Task<bool?>>) (_ => Task.FromResult<bool?>(true)));
		List<GamerFarm.Modules.ScamWatch.Hit> khits = await kwatch.CheckAsync();
		Check("key: the first look at a key page with no access is quiet", khits.Count == 0);
		keyPage = FaPage("apikey-key.html");
		khits = await kwatch.CheckAsync();
		Check("key: a key appearing after 'no access' is a warning - not taken as the first look", (khits.Count == 1) && (khits[0].Kind == "apikey"), string.Join(",", khits));
		Check("key: ...and it holds the account's trades", GamerFarm.Modules.ScamWatch.HoldsTrades(kbot));

		// ── 'scamwatch ok' is the owner's word: refused from Steam chat, and takes the account either side of 'ok' ──
		Check("ok: 'scamwatch ok' from Steam chat is refused, in either order (it'd lift the hold for whoever has the account)",
			Commands.SteamChatRefusesAnswer(faMgr, "scamwatch ok") && Commands.SteamChatRefusesAnswer(faMgr, "scamwatch hold-key ok")
			&& Commands.SteamChatRefusesAnswer(faMgr, "scam ok hold-key") && Commands.SteamChatRefusesAnswer(faMgr, "!scamwatch OK"));
		Check("ok: ...while just looking ('scamwatch') from Steam chat still works",
			!Commands.SteamChatRefusesAnswer(faMgr, "scamwatch") && !Commands.SteamChatRefusesAnswer(faMgr, "scamwatch hold-key"));
		var faHost = typeof(Commands).GetProperty("Host", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
		object? faHostWas = faHost?.GetValue(null);
		faHost?.SetValue(null, faMgr);
		string chatOk = await Commands.RunAsync("scamwatch ok", kbot.Name);
		faHost?.SetValue(null, faHostWas);
		Check("ok: from Steam chat it says to do it at the PC, and clears nothing", (faHost != null) && chatOk.Contains("at the PC", StringComparison.Ordinal)
			&& GamerFarm.Modules.ScamWatch.HoldsTrades(kbot), chatOk);
		string okAfter = await Commands.RunAsync(faMgr, "scamwatch hold-key ok");
		Check("ok: 'scamwatch <account> ok' clears it, the same as 'scamwatch ok <account>'", okAfter.Contains("cleared", StringComparison.Ordinal)
			&& !GamerFarm.Modules.ScamWatch.HoldsTrades(kbot), okAfter);

		// ── finding 2 (1.8.2): the ban look always runs, and a new ban alerts exactly once - account health's alert ──
		var bcfg = new GamerFarm.Config.BotConfig();
		var bbot = new GamerFarm.Core.Bot("hold-bans", bcfg);
		var banWatch = new GamerFarm.Modules.BanWatch(bbot);
		var health = new GamerFarm.Modules.AccountHealth(bbot);
		bbot.AddModule(banWatch);
		bbot.AddModule(health);
		faBots[bbot.Name] = bbot;
		GamerFarm.Modules.BanWatch.Bans faBans = new(0, 0, false, "none", 0);
		int banReads = 0;
		FaSet(banWatch, "ReadBans", (Func<CancellationToken, Task<GamerFarm.Modules.BanWatch.Bans?>>) (_ => {
			banReads++;

			return Task.FromResult<GamerFarm.Modules.BanWatch.Bans?>(faBans);
		}));
		FaSet(banWatch, "ReadGames", (Func<CancellationToken, Task<List<uint>?>>) (_ => Task.FromResult<List<uint>?>([])));
		FaSet(health, "Fetch", (Func<Uri, CancellationToken, Task<string?>>) ((_, _) => Task.FromResult<string?>(FaPage("market-open.html"))));
		FaSet(health, "LevelOf", (Func<Task<uint?>>) (() => Task.FromResult<uint?>(10)));
		FaSet(health, "HoldOf", (Func<CancellationToken, Task<TimeSpan?>>) (_ => Task.FromResult<TimeSpan?>(TimeSpan.Zero)));
		int Alerts() => FaHeard(bbot.Name, Topic.Health) + FaHeard(bbot.Name, Topic.Problems);

		await banWatch.CheckAsync();
		await health.CheckAsync();
		Check("bans: the first reading is a baseline - no alert", (banReads == 1) && (health.Last?.Bans is { Any: false }) && (Alerts() == 0));
		int readsBefore = banReads;
		await health.CheckAsync();
		Check("bans: health leaves the reading to the ban look - it always runs now", banReads == readsBefore);
		faBans = new(1, 0, false, "none", 2);
		await banWatch.CheckAsync();   // its own look, or what 'bans <account>' does
		Check("bans: a new ban alerts - exactly once, as account health's", (FaHeard(bbot.Name, Topic.Health) == 1) && (Alerts() == 1), $"{Alerts()} alert(s)");
		await health.CheckAsync();
		Check("bans: ...and health's next look doesn't alert it a second time", Alerts() == 1, $"{Alerts()} alert(s)");
		await banWatch.CheckAsync();
		Check("bans: the same ban at the next look doesn't alert again", Alerts() == 1);
		faBans = new(1, 1, false, "none", 1);
		await banWatch.CheckAsync();
		await health.CheckAsync();
		Check("bans: another ban while already banned still alerts - once", (Alerts() == 2) && (FaHeard(bbot.Name, Topic.Health) == 2), $"{Alerts()} alert(s)");
		bcfg.HealthAlertBans = false;
		faBans = new(2, 1, false, "none", 0);
		await banWatch.CheckAsync();
		Check("bans: with \"Alert on a new ban\" off, a new ban is only in the log", Alerts() == 2, $"{Alerts()} alert(s)");
	} finally {
		Log.Published -= faListen;
		GamerFarm.Config.Live.Global = faRealGlobal;
		GamerFarm.Config.ConfigStore.UseRoot(faRealRoot);

		TestTemp.Gone(faTmp);   // tried again while a late write lets go (slow Macs)
	}
}
}
