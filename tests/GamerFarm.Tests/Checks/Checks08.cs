using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── mini mode: 5 rows closed, 10 open and scrolling, problems on top, never taller than the screen, one figure up top ─
internal static void Block133() {
	string? langBefore = GamerFarm.Config.Live.Global.Language;
	GamerFarm.Config.Live.Global.Language = "en";

	try {
		const int Screen = 1040;
		List<int> Rows(int n, int h = GamerFarm.Windows.MiniLayout.RowH) => [.. Enumerable.Repeat(h, n)];
		GamerFarm.Windows.MiniLayout.Plan Fit(int n, bool open, int scroll = 0, int screen = Screen) => GamerFarm.Windows.MiniLayout.Fit(Rows(n), open, scroll, screen);
		string Shape(GamerFarm.Windows.MiniLayout.Plan p) => $"{p.First}+{p.Count}{(p.Footer ? " bar" : "")} h{p.Height} max{p.MaxScroll}";

		bool rowsRight = true;
		List<string> rowsSeen = [];

		foreach ((int n, int closed, int opened) in new[] { (3, 3, 3), (5, 5, 5), (6, 5, 6), (12, 5, 10), (30, 5, 10) }) {
			GamerFarm.Windows.MiniLayout.Plan c = Fit(n, open: false), o = Fit(n, open: true);
			rowsSeen.Add($"{n}: {Shape(c)} / {Shape(o)}");
			rowsRight &= (c.Count == closed) && (o.Count == opened) && (c.First == 0) && (o.First == 0) && (c.Footer == (n > 5)) && (o.Footer == (n > 5))
				&& (c.MaxScroll == 0) && (o.MaxScroll == Math.Max(0, n - 10)) && (c.Hidden == n - closed);
		}

		Check("mini rows: closed shows 5 at most, open 10, the bar only past 5 - for 3, 5, 6, 12 and 30 accounts", rowsRight, string.Join("; ", rowsSeen));
		Check("mini rows: 5 or fewer look exactly as before - title and rows, no bar, open or closed alike",
			(Fit(3, false).Height == 30 + (3 * 30)) && (Fit(5, false).Height == 30 + (5 * 30)) && (Fit(5, true) == Fit(5, false)) && (Fit(0, false).Height == 60));
		Check("mini rows: the bar adds its own height", (Fit(6, false).Height == 30 + (5 * 30) + 24) && (Fit(12, true).Height == 30 + (10 * 30) + 24));

		GamerFarm.Windows.MiniLayout.Plan past = Fit(12, true, scroll: 99), before = Fit(12, true, scroll: -5), closedScroll = Fit(30, false, scroll: 7), few = Fit(8, true, scroll: 3);
		Check("mini scroll: open, past the end stops at the last 10; before the start stops at the top", (past.Scroll == 2) && (past.First == 2) && (past.Count == 10) && (before.Scroll == 0),
			$"{Shape(past)} / {Shape(before)}");
		Check("mini scroll: closed never scrolls (the top 5 is where the problems are), and 10 or fewer open don't either",
			(closedScroll.Scroll == 0) && (closedScroll.First == 0) && (few.Scroll == 0) && (few.MaxScroll == 0));

		GamerFarm.Windows.MiniLayout.Plan farming = GamerFarm.Windows.MiniLayout.Fit(Rows(30, GamerFarm.Windows.MiniLayout.FocusH), true, 0, 400);
		GamerFarm.Windows.MiniLayout.Plan farmingEnd = GamerFarm.Windows.MiniLayout.Fit(Rows(30, GamerFarm.Windows.MiniLayout.FocusH), true, 99, 400);
		GamerFarm.Windows.MiniLayout.Plan tiny = GamerFarm.Windows.MiniLayout.Fit(Rows(12), false, 0, 100);
		Check("mini height: never taller than the screen's work area - fewer rows fit and the rest scroll",
			(farming.Height <= 400) && (farming.Count == 5) && (farming.MaxScroll == 25) && (farmingEnd.First == 25) && (farmingEnd.Count == 5) && (tiny.Height <= 100) && (tiny.Count >= 1),
			$"{Shape(farming)} / {Shape(farmingEnd)} / {Shape(tiny)}");
		Check("mini height: a mix of farming and plain rows adds up", GamerFarm.Windows.MiniLayout.Fit([58, 30, 30], false, 0, Screen).Height == 30 + 58 + 30 + 30);

		List<string> order = GamerFarm.Windows.MiniLayout.ProblemsFirst(["a", "b", "guard", "c", "failed", "d"], static x => x is "guard" or "failed");
		Check("mini order: accounts that need you first, then the rest in the dashboard's order", order.SequenceEqual(["guard", "failed", "a", "b", "c", "d"]), string.Join(",", order));

		string[] groups = ["needsyou", "farming", "idling", "idling", "playing", "idling", "idling", "idling", "asleep", "idling", "idling", "idling"];
		var closedBar = GamerFarm.Windows.MiniLayout.Footer(Fit(12, false), false, groups);
		string closedText = GamerFarm.Windows.MiniLayout.Text(closedBar);
		string openText = GamerFarm.Windows.MiniLayout.Text(GamerFarm.Windows.MiniLayout.Footer(Fit(12, true), true, groups));
		string tieText = GamerFarm.Windows.MiniLayout.Text(GamerFarm.Windows.MiniLayout.Footer(Fit(9, false), false, ["idling", "idling", "idling", "idling", "idling", "asleep", "asleep", "farming", "farming"]));
		Check("mini bar: closed counts the hidden accounts by what they're doing, biggest first", closedText == "+7 more · 6 idling · 1 asleep", closedText);
		Check("mini bar: open says how many there are", openText == "12 accounts", openText);
		Check("mini bar: a tie goes in the dashboard's chip order", tieText == "+4 more · 2 farming · 2 asleep", tieText);
		Check("mini bar: only the numbers are drawn strong", closedBar.Where(static p => p.Strong).Select(static p => p.Text).SequenceEqual(["7", "6", "1"]));

		// The figure in the title bar: a single choice, game-hours today unless changed.
		// From the whole list rather than this OS's: on Linux, Mac and Docker there is no mini window, so it isn't offered there.
		var everyGlobal = (List<GamerFarm.Config.SettingDef>) typeof(GamerFarm.Config.Settings).GetMethod("BuildGlobal", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!;
		GamerFarm.Config.SettingDef? stats = everyGlobal.FirstOrDefault(static d => d.Name == "MiniStats");
		Check("mini figure: offered only where there's a mini window", (GamerFarm.Config.Settings.FindGlobal("MiniStats") != null) == OperatingSystem.IsWindows());
		var probe = new GamerFarm.Config.GlobalConfig();
		string? hoursErr = stats == null ? "missing" : GamerFarm.Config.Settings.Apply(probe, stats, "hours today");
		int afterHours = probe.MiniStats;
		string? cardsErr = stats == null ? "missing" : GamerFarm.Config.Settings.Apply(probe, stats, "cards today");
		int afterCards = probe.MiniStats;
		string? numberErr = stats == null ? "missing" : GamerFarm.Config.Settings.Apply(probe, stats, "8");
		int afterNumber = probe.MiniStats;
		string? badErr = stats == null ? null : GamerFarm.Config.Settings.Apply(probe, stats, "lots");
		Check("mini figure: one choice, set by its words or its number from the console; anything else is refused",
			(stats is { Kind: GamerFarm.Config.SettingKind.Choice }) && (hoursErr == null) && (afterHours == 1) && (cardsErr == null) && (afterCards == 4)
			&& (numberErr == null) && (afterNumber == 8) && (badErr != null) && (probe.MiniStats == 8));
		Check("mini figure: game-hours today by default, and a config from before the setting gets the same",
			(GamerFarm.Config.Settings.GlobalDefaults.MiniStats == GamerFarm.Windows.MiniLayout.StatHoursToday)
			&& (System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.GlobalConfig>("{}")!.MiniStats == 1)
			&& GamerFarm.Config.Settings.ChoiceLabel(stats!, 1) == "hours today" && GamerFarm.Config.Settings.ChoiceLabel(stats!, 0) == "nothing");

		// Game-hours exactly as the daily summary counts them: every running game, so 8 games for 24 hours is 192 hours.
		string one = "harness-mini-" + Guid.NewGuid().ToString("N")[..6], two = "harness-mini-" + Guid.NewGuid().ToString("N")[..6];
		uint[] eight = [.. Enumerable.Range(1, 8).Select(static i => (uint) (570 + i))];

		for (int i = 0; i < 24 * 12; i++) {
			GamerFarm.Core.History.AddPlay(one, 5, eight);   // 24 hours in five-minute ticks
			GamerFarm.Core.History.AddPlay(two, 5, eight);
		}

		var b1 = new GamerFarm.Core.Bot(one, new GamerFarm.Config.BotConfig());
		var b2 = new GamerFarm.Core.Bot(two, new GamerFarm.Config.BotConfig());
		string Stat(int pick, params GamerFarm.Core.Bot[] bots) => GamerFarm.Windows.MiniLayout.Stat(pick, bots);
		Check("mini figure: one account running 8 games for 24 hours is 192h today", Stat(1, b1) == "192h today", Stat(1, b1));
		Check("mini figure: two accounts are added up", Stat(1, b1, b2) == "384h today", Stat(1, b1, b2));
		Check("mini figure: the week and the month read the same day-by-day history", (Stat(2, b1) == "192h past week") && (Stat(3, b1, b2) == "384h past month"), $"{Stat(2, b1)} / {Stat(3, b1, b2)}");
		Check("mini figure: the hours are the same banked game-minutes the history and summaries use",
			Math.Abs(GamerFarm.Core.History.MinutesOver(1, [one]) - (192 * 60)) < 0.01 && (GamerFarm.Core.ReportCard.Hours(192 * 60) == "192h"));
		Check("mini figure: nothing is nothing; no hours yet is 0h; online and inventory value",
			(Stat(0, b1) == "") && (Stat(1, new GamerFarm.Core.Bot("harness-mini-none-" + Guid.NewGuid().ToString("N")[..6], new GamerFarm.Config.BotConfig())) == "0h today")
			&& (Stat(7, b1, b2) == "0/2 online") && (Stat(8, b1, b2) == GamerFarm.PriceBook.Symbol + "0.00 inventory")
			&& System.Text.RegularExpressions.Regex.IsMatch(Stat(4, b1), @"^(1 card|\d+ cards) today$") && System.Text.RegularExpressions.Regex.IsMatch(Stat(5, b1), @"^(1 achievement|\d+ achievements) today$"),
			$"{Stat(7, b1, b2)} / {Stat(8, b1, b2)} / {Stat(4, b1)} / {Stat(5, b1)}");
	} finally {
		GamerFarm.Config.Live.Global.Language = langBefore;
	}

	string root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string mw = File.ReadAllText(Path.Combine(root, "Windows", "MainWindow.cs")).Replace("\r\n", "\n");
	string settingsSrc = File.ReadAllText(Path.Combine(root, "Config", "Settings.cs"));
	Check("mini window: the old untranslated '+N more' line is gone, the bar replaces it, and the width never changes",
		!mw.Contains("'full window' for all of them", StringComparison.Ordinal) && mw.Contains("PaintMiniFooter(dc, y, plan,", StringComparison.Ordinal)
		&& mw.Contains("private const int MiniW = 300;", StringComparison.Ordinal) && (System.Text.RegularExpressions.Regex.Matches(mw, @"\bMiniW\s*=[^=]").Count == 1));
	Check("mini window: a figure too long for the title bar ends in an ellipsis instead of widening anything",
		mw.Contains("Clipped(dc, figure, titleEnd + 10, 8, room, _fontSmall, TextDim);", StringComparison.Ordinal));
	Check("mini window: problems are said in yellow, open/closed is remembered, the wheel scrolls only while open",
		mw.Contains("Clipped(dc, doing, textX, y + 8, buttonX - textX - 6, _fontSmall, trouble != null ? Amber", StringComparison.Ordinal)
		&& mw.Contains("Live.Global.MiniExpanded = !Live.Global.MiniExpanded;", StringComparison.Ordinal)
		&& mw.Contains("if (Live.Global.MiniExpanded && (notches != 0)) {", StringComparison.Ordinal));
	Check("mini window: the figure is a Windows-only setting, hidden on Linux, Mac and Docker",
		settingsSrc.Contains("\"MiniOnTop\", \"MiniStats\",", StringComparison.Ordinal));
	Check("summaries and mini mode share one 'needs you' answer",
		File.ReadAllText(Path.Combine(root, "Core", "ReportCard.cs")).Contains("List<Said?> wrong = [Trouble(b, nowUtc)];", StringComparison.Ordinal)
		&& mw.Contains("ReportCard.Trouble(b, now)", StringComparison.Ordinal));
	Check("achievements today: every way of unlocking one counts it",
		File.ReadAllText(Path.Combine(root, "Modules", "AchievementPacer.cs")).Contains("Stats.Record(Stats.KindAchievement, Bot.Name);", StringComparison.Ordinal)
		&& File.ReadAllText(Path.Combine(root, "Commands.cs")).Contains("Stats.Record(Stats.KindAchievement, bot.Name, changed);", StringComparison.Ordinal)
		&& File.ReadAllText(Path.Combine(root, "Core", "UnlockEverything.cs")).Contains("Stats.Record(Stats.KindAchievement, bot.Name, changed);", StringComparison.Ordinal));
}

// ── Linux, Mac and Docker: what differs off Windows ─────────────────────────
internal static void Block134() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	Type su = typeof(GamerFarm.Core.SelfUpdate);
	string root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");

	// The line that starts the swap script reaches sh with \n alone. Built on Windows (where the Linux zips are made) the
	// source has \r\n, and sh ran each \r as a command - "not found" errors on the console at every update.
	string detached = (string) su.GetProperty("DetachedStart", S)!.GetValue(null)!;
	Check("update: the line that starts the swap script has no \\r in it, whatever the source's line endings",
		!detached.Contains('\r') && detached.StartsWith("if command -v setsid", StringComparison.Ordinal) && detached.EndsWith("fi", StringComparison.Ordinal)
		&& File.ReadAllText(Path.Combine(root, "Core", "SelfUpdate.cs")).Contains("swap.ArgumentList.Add(DetachedStart);", StringComparison.Ordinal));

	// A copy that failed: robocopy's 8-15 is "files in use" on Windows; the sh script's 8 off Windows is any copy that
	// failed - a folder it can't write to or a full disk - and never a file in use or antivirus.
	string Why(string code, bool windows) => su.GetMethod("SwapFailure", S)!.Invoke(null, [code, windows])!.ToString()!;
	string langWas = GamerFarm.Config.Live.Global.Language;

	try {
		GamerFarm.Config.Live.Global.Language = "en";
		GamerFarm.Core.Loc.Refresh();
		Check("update failed (Windows): robocopy's 8 to 15 is files in use",
			Why("8", true).Contains("files in use", StringComparison.Ordinal) && Why("11", true).Contains("files in use", StringComparison.Ordinal), Why("8", true));
		Check("update failed (Linux, Mac): the script's 8 is read-only or a full disk, not antivirus",
			Why("8", false).Contains("read-only? disk full?", StringComparison.Ordinal) && !Why("8", false).Contains("antivirus", StringComparison.Ordinal), Why("8", false));
		Check("update failed: robocopy's 16 and the backup copy say what they always did",
			Why("16", true).Contains("copy error 16", StringComparison.Ordinal) && Why("backup 112", false).Contains("backup copy error 112", StringComparison.Ordinal));
	} finally {
		GamerFarm.Config.Live.Global.Language = langWas;
		GamerFarm.Core.Loc.Refresh();
	}

	// Copies from this folder are known by the program file. Started as "dotnet gamerFarm.dll" that's the .NET host, and
	// the script took every .NET program on the machine for another gamer.farm here.
	string ProgramOf(string? running, string here) => (string) su.GetMethod("ProgramPath", S)!.Invoke(null, [running, here, "gamerFarm"])!;
	Check("update: the swap script knows this copy by its own program, not the .NET host it was started with",
		(ProgramOf("/usr/lib/dotnet/dotnet", "/opt/nf") == Path.Combine("/opt/nf", "gamerFarm"))
		&& (ProgramOf("/usr/local/share/dotnet/dotnet", "/Users/me/nf") == Path.Combine("/Users/me/nf", "gamerFarm"))
		&& (ProgramOf(null, "/opt/nf") == Path.Combine("/opt/nf", "gamerFarm"))
		&& (ProgramOf("/home/me/gamer.farm (1)/gamerFarm", "/home/me/gamer.farm (1)") == "/home/me/gamer.farm (1)/gamerFarm")
		&& File.ReadAllText(Path.Combine(root, "Core", "SelfUpdate.cs")).Contains("swap.Environment[\"NF_EXE\"] = ProgramPath(Environment.ProcessPath, here, ExeName);", StringComparison.Ordinal));

	// Example folders in the shape of a path on the machine it runs on: the dashboard's import box went by "can it update
	// itself", which a Linux desktop and a Mac can - so they were shown C:\...\folder.
	string jsSrc = File.ReadAllText(Path.Combine(root, "wwwroot", "app.js"));
	string webSrc = File.ReadAllText(Path.Combine(root, "Web", "WebHost.cs"));
	Check("import: the dashboard's folder example follows the system, not whether it can update itself",
		jsSrc.Contains("function folderHint() { return state && state.Windows === false ? '/path/to/folder' : 'C:\\\\...\\\\folder'; }", StringComparison.Ordinal)
		&& webSrc.Contains("CanSelfUpdate = SelfUpdate.Supported,", StringComparison.Ordinal) && webSrc.Contains("\t\t\tWindows = OperatingSystem.IsWindows(),", StringComparison.Ordinal));
	Check("import: the console's 'point at it' example is a path for this system",
		File.ReadAllText(Path.Combine(root, "Commands.cs")).Contains("import {args[0]} {(OperatingSystem.IsWindows() ? @\"C:\\path\\to\\it\" : \"/path/to/it\")}", StringComparison.Ordinal));
}

// ── a sitting ends with its game, metas don't wait on each other, 'dlc leave' is kept on disk, hours typed ─────
internal static async Task Block135Async() {
	const BindingFlags SP = BindingFlags.Static | BindingFlags.NonPublic;
	string repoSrc = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string pacerSrc = File.ReadAllText(Path.Combine(repoSrc, "Modules", "AchievementPacer.cs")).Replace("\r\n", "\n");

	// A sitting: a game stopped for a break, the night or a sign-out starts a new one when it runs again.
	MethodInfo keepSittings = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("KeepSittings", SP)!;
	Dictionary<uint, DateTime> sittings = new() { [730] = DateTime.UtcNow.AddHours(-9), [440] = DateTime.UtcNow.AddMinutes(-40) };
	keepSittings.Invoke(null, [sittings, new List<uint> { 440 }]);
	bool keptRunning = sittings.Keys.SequenceEqual([440u]);
	keepSittings.Invoke(null, [sittings, new List<uint>()]);
	int step = pacerSrc.IndexOf("private async Task StepAsync(", StringComparison.Ordinal);
	string stepSrc = step < 0 ? "" : pacerSrc[step..pacerSrc.IndexOf("private List<uint> CurrentGames()", step, StringComparison.Ordinal)];
	int kept = stepSrc.IndexOf("KeepSittings(_sittingSince, running);", StringComparison.Ordinal);
	int nothing = stepSrc.IndexOf("if (running.Count == 0) {", StringComparison.Ordinal);
	Check("pacer sittings: a game that stopped ends its sitting - also while nothing runs (a break, the night), so it can't unlock in its first minute back",
		keptRunning && (sittings.Count == 0) && (kept > 0) && (nothing > kept)
		&& stepSrc.Contains("_status = new Said(\"waiting\");\n\n\t\t\t// Nothing of ours is running now, so whatever runs next is a new sitting.\n\t\t\tKeepSittings(_sittingSince, []);", StringComparison.Ordinal)
		&& stepSrc.Contains("if (elapsed > 3) {\n\t\t\t// A gap (the PC asleep, a stall): no telling what ran in it - start every sitting again.\n\t\t\tKeepSittings(_sittingSince, []);", StringComparison.Ordinal)
		&& (System.Text.RegularExpressions.Regex.Matches(stepSrc, @"_sittingSince\.Remove").Count == 0));

	// "For having the others": two of them never wait on each other for good.
	MethodInfo inOrder = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("InOrder", SP)!;
	GamerFarm.Core.Achievement A(string name, string desc, double pct, bool unlocked = false) =>
		new() { Name = name, Display = name, Description = desc, StatId = 1, Bit = 0, Unlocked = unlocked, Protected = false, GlobalPercent = pct };
	bool Ordered(GamerFarm.Core.Achievement a, List<GamerFarm.Core.Achievement> all) =>
		(bool) inOrder.Invoke(null, [a, all, all, all.Count(static x => x.Unlocked), 500.0, null])!;
	GamerFarm.Core.Achievement everyOther = A("ALL", "Obtain all other achievements", 2), baseOnes = A("BASE", "Obtain all base game achievements", 3);
	List<GamerFarm.Core.Achievement> both = [everyOther, baseOnes, A("ONE", "Find a hat", 80, unlocked: true), A("TWO", "Pet the dog", 60, unlocked: true)];
	List<GamerFarm.Core.Achievement> baseDone = [everyOther, baseOnes with { Unlocked = true }, A("ONE", "Find a hat", 80, unlocked: true)];
	List<GamerFarm.Core.Achievement> twoAll = [everyOther, A("PLAT", "Unlock every achievement", 1), A("ONE", "Find a hat", 80, unlocked: true)];
	List<GamerFarm.Core.Achievement> oneLeft = [everyOther, baseOnes, A("ONE", "Find a hat", 80)];
	Check("pacer metas: 'all base game achievements' goes while 'all other achievements' waits for it, then that one goes - neither held for good",
		Ordered(baseOnes, both) && !Ordered(everyOther, both) && Ordered(everyOther, baseDone));
	Check("pacer metas: two 'every achievement' ones don't hold each other for good; any ordinary one still locked holds both",
		Ordered(everyOther, twoAll) && Ordered(twoAll[1], twoAll) && !Ordered(everyOther, oneLeft) && !Ordered(baseOnes, oneLeft));

	// Typed hours: only the dots of a.m. and p.m. are taken out.
	int? Hr(string raw) => GamerFarm.Config.Settings.ParseHour(raw);
	Check("hour settings: '1.5' or '0.9' isn't 15 or 9; '9 p.m.', '9pm.' and '9 a.m.' still are",
		(Hr("1.5") == null) && (Hr("0.9") == null) && (Hr("9.00") == null) && (Hr("9 p.m.") == 21) && (Hr("9pm.") == 21) && (Hr("9 a.m.") == 9) && (Hr("12 p.m") == 12),
		$"{Hr("1.5")} {Hr("0.9")} {Hr("9.00")} {Hr("9 p.m.")} {Hr("9pm.")} {Hr("9 a.m.")}");

	// 'dlc leave' on an account whose file still has the old "carry on" list (1.6.4-1.6.9): left alone, kept on disk with
	// the add-ons it owned then - and the old list, read by nothing, gone from the file.
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-sitting-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		File.WriteAllText(Path.Combine(tmpRoot, "config", "state", "cheevo-rollme.json"), """
			[ { "App": 950, "Last": 1, "Total": 50, "Unlocked": 10, "Unclear": true, "DlcOwned": [951], "DlcKey": "951" },
			  { "App": 960, "Last": 1, "Total": 50, "Unlocked": 10, "Unclear": true, "DlcOwned": [], "DlcKey": "" } ]
			""");
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		File.WriteAllText(Path.Combine(tmpRoot, "config", "rollme.json"), """{ "UnlockAchievements": true, "AchievementDlcTrusted": [950, 960] }""");
		var rollme = new GamerFarm.Core.Bot("rollme", GamerFarm.Config.ConfigStore.LoadBot("rollme")!);
		rollme.AddModule(new GamerFarm.Modules.AchievementPacer(rollme));
		bots["rollme"] = rollme;

		string left = await Commands.RunAsync(mgr, "dlc leave rollme 950");
		string onDisk = File.ReadAllText(Path.Combine(tmpRoot, "config", "rollme.json"));
		string undone = await Commands.RunAsync(mgr, "dlc undo rollme 950");
		string undoneDisk = File.ReadAllText(Path.Combine(tmpRoot, "config", "rollme.json"));
		Check("dlc leave: kept on disk with the add-ons it owned then, the old 'carry on' list gone from the file; undo takes it off again",
			left.Contains("is left alone for achievements now", StringComparison.Ordinal)
			&& System.Text.RegularExpressions.Regex.IsMatch(onDisk, @"""AchievementDlcLeft"":\s*\{\s*""950"":\s*""951""")
			&& !onDisk.Contains("AchievementDlcTrusted", StringComparison.Ordinal) && rollme.Cfg.UnlockAchievements
			&& undone.Contains("earns achievements again", StringComparison.Ordinal) && !undoneDisk.Contains("\"950\"", StringComparison.Ordinal),
			left + " / " + onDisk);
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── rep4rep's window: an end at or before the start is no window at all - it comments around the clock ─────────
internal static void Block136() {
	DateTime at = new(2026, 9, 30, 3, 0, 0);
	Check("rep4rep window: 22 to 6, or 9 to 9, is no window - open now",
		(GamerFarm.Addons.Rep4Rep.Commenter.WindowWait(at, 22, 6, 30, 10) == 0) && (GamerFarm.Addons.Rep4Rep.Commenter.WindowWait(at, 9, 9, 30, 10) == 0));
	Check("rep4rep window: 10 to 23 at 3 am opens at 10 and the stagger", GamerFarm.Addons.Rep4Rep.Commenter.WindowWait(at, 10, 23, 30, 10) == ((7 * 3600) + (30 * 60)));
	Check("rep4rep window: a one-hour window always opens - neither end eats more than its share",
		GamerFarm.Addons.Rep4Rep.Commenter.WindowWait(new DateTime(2026, 9, 30, 10, 31, 0), 10, 11, 55, 40) == 0);
}

// ── 'cheevo unlock' on one of two "for having the others" ones goes by the pacer's rule ──────────────────────
internal static void Block137() {
	// Asked as a batch of one, "all other achievements" and "unlock every achievement" each waited on the other: both
	// refused for good, with everything else unlocked - while the pacer itself unlocks them.
	MethodInfo whyNotOne = typeof(GamerFarm.Commands).GetMethod("WhyNotOne", BindingFlags.NonPublic | BindingFlags.Static)!;
	GamerFarm.Core.Achievement A(string name, string desc, double pct, bool unlocked = false) =>
		new() { Name = name, Display = name, Description = desc, StatId = 1, Bit = 0, Unlocked = unlocked, Protected = false, GlobalPercent = pct };
	string WhyNot(List<GamerFarm.Core.Achievement> all, GamerFarm.Core.Achievement one) =>
		whyNotOne.Invoke(null, [new GamerFarm.Core.Bot("h4why", new GamerFarm.Config.BotConfig()),
			new GamerFarm.Core.AchievementSet { AppId = 5, All = all, CrcStats = 0 }, one])!.ToString()!;
	GamerFarm.Core.Achievement allOther = A("ALL", "Obtain all other achievements", 2), every = A("PLAT", "Unlock every achievement", 1);
	GamerFarm.Core.Achievement baseAll = A("BASE", "Obtain all base game achievements", 3), plain = A("ONE", "Find a hat", 80);
	Check("cheevo unlock: two 'every achievement' ones don't refuse each other for good; an ordinary one locked still holds them",
		(WhyNot([allOther, every, plain with { Unlocked = true }], allOther).Length == 0)
		&& (WhyNot([allOther, every, plain with { Unlocked = true }], every).Length == 0)
		&& WhyNot([allOther, every, plain], allOther).Contains("is for having the others", StringComparison.Ordinal)
		&& WhyNot([allOther, baseAll, plain with { Unlocked = true }], allOther).Contains("is for having the others", StringComparison.Ordinal)
		&& (WhyNot([allOther, baseAll, plain with { Unlocked = true }], baseAll).Length == 0)
		&& File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Commands.cs"))
			.Contains("if (AchievementPacer.MetaBlocked(one, set.All)) {", StringComparison.Ordinal),
		WhyNot([allOther, every, plain with { Unlocked = true }], allOther));
}

// ── "for having the others" achievements go the moment they're earned, as a game awards them ──────────────────
internal static async Task Block138Async() {
	const BindingFlags SP = BindingFlags.Static | BindingFlags.NonPublic;
	Type pacerType = typeof(GamerFarm.Modules.AchievementPacer);
	MethodInfo readyMetas = pacerType.GetMethod("ReadyMetas", SP)!;
	MethodInfo withoutMetas = pacerType.GetMethod("WithoutWaitingMetas", SP)!;
	GamerFarm.Core.Achievement A(string name, string desc, double pct, bool unlocked = false) =>
		new() { Name = name, Display = name, Description = desc, StatId = 1, Bit = 0, Unlocked = unlocked, Protected = false, GlobalPercent = pct };
	string Ready(List<GamerFarm.Core.Achievement> candidates, List<GamerFarm.Core.Achievement> all, params string[] just) =>
		string.Join(",", ((List<GamerFarm.Core.Achievement>) readyMetas.Invoke(null, [candidates, all, new HashSet<string>(just, StringComparer.Ordinal)])!).Select(static a => a.Name));
	int Waiting(List<GamerFarm.Core.Achievement> all, List<GamerFarm.Core.Achievement> going) {
		object r = withoutMetas.Invoke(null, [all, going])!;
		return (int) r.GetType().GetField("Item2")!.GetValue(r)!;
	}

	GamerFarm.Core.Achievement allOther = A("ALL", "Obtain all other achievements", 2), every = A("PLAT", "Unlock every achievement", 1);
	GamerFarm.Core.Achievement baseAll = A("BASE", "Obtain all base game achievements", 3);
	GamerFarm.Core.Achievement one = A("ONE", "Find a hat", 80, unlocked: true), last = A("TWO", "Pet the dog", 0.5), other = A("THREE", "Ride the boat", 40);

	// The last ordinary one makes both metas ready - "all base game" and then "all other", which only waited on it - and
	// they go together; with anything ordinary still locked, nothing is ready; nothing goes before what it waits on.
	List<GamerFarm.Core.Achievement> game = [allOther, baseAll, one, last];
	Check("pacer metas: the unlock that completes them makes both ready together ('all base game', then 'all other' that waited on it); before it, none",
		(Ready([allOther, baseAll, last], game, "TWO") == "BASE,ALL") && (Ready([allOther, baseAll, last], game) == "")
		&& (Ready([allOther, baseAll, last, other], [.. game, other], "TWO") == ""),
		Ready([allOther, baseAll, last], game, "TWO"));

	// Already everything else (unlocked before this version): ready with nothing just unlocked - the next tick's look.
	Check("pacer metas: everything else already unlocked - ready on the look, with no unlock first; two 'every achievement' ones together",
		(Ready([allOther], [allOther, one]) == "ALL") && (Ready([allOther, every], [allOther, every, one]) == "ALL,PLAT"));

	// Only candidates go: one held for DLC, refused or Steam's own isn't unlocked - and "all base game" held keeps "all other"
	// locked (it is one of the others); another "every achievement" one held doesn't.
	Check("pacer metas: a held 'all base game' one keeps 'all other' locked; a held 'every achievement' one doesn't; a counter short or Steam's own never goes",
		(Ready([allOther], [allOther, baseAll, one]) == "") && (Ready([allOther], [allOther, every, one]) == "ALL")
		&& (Ready([allOther with { ProgressMax = 10, ProgressNow = 1 }], [allOther with { ProgressMax = 10, ProgressNow = 1 }, one]) == ""));

	// Bulk unlocks the same: a meta isn't kept locked by another one that can never be unlocked, but "all base game"
	// staying locked still holds "all other".
	Check("unlock everything metas: another 'every achievement' one staying locked doesn't hold one; 'all base game' staying locked holds 'all other'",
		(Waiting([allOther, every, one], [allOther]) == 0) && (Waiting([allOther, baseAll, one], [allOther]) == 1)
		&& (Waiting([allOther, baseAll, one], [allOther, baseAll]) == 0) && (Waiting([baseAll, A("B2", "Earn all main game achievements", 4), one], [baseAll]) == 0));

	// Wiring: the look outside the spacing, metas first and never an ordinary pick, the follow-up within the ceiling and
	// without a slot of its own, 'cheevo unlock' asking for a look.
	string src = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "AchievementPacer.cs")).Replace("\r\n", "\n");
	string cmds = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Commands.cs")).Replace("\r\n", "\n");
	int look = src.IndexOf("if (metaLook && await MetaLookAsync(app, g, prof, ct).ConfigureAwait(false)) {", StringComparison.Ordinal);
	int due = src.IndexOf("if ((now < _sittingSince[app]) || !Due(g, prof)) {", StringComparison.Ordinal);
	int mayNot = src.IndexOf("\t\t\tif (!mayUnlock) {\n\t\t\t\tcontinue;\n\t\t\t}", StringComparison.Ordinal);
	Check("pacer metas: looked for on the tick before the spacing and the sitting, after the stand-down and awake checks; within the ceiling; no slot used",
		(mayNot > 0) && (look > mayNot) && (due > look)
		&& src.Contains("if ((ready.Count > 0) && (already + ready.Count <= ceilingCount)) {", StringComparison.Ordinal)
		&& src.Contains("if ((follow.Count > 0) && (nowUnlocked + follow.Count <= ceilingCount)) {", StringComparison.Ordinal)
		&& src.Contains("&& (already + ready.Count <= CeilingCount(sorted.Reachable, ceiling, prof.OnboardCount))", StringComparison.Ordinal)
		&& src.Contains("List<Achievement> eligible = [.. Eligible(sorted, set.All, already, floor, hours, typical).Where(static a => TraitsOf(a).Meta == Meta.None)];", StringComparison.Ordinal)
		&& src.Contains("Sorted sorted = Sort(set, dlc, Bot.Cfg.AchievementSkipMultiplayer, refused);", StringComparison.Ordinal)
		&& (src[src.IndexOf("private async Task<int> UnlockMetasAsync(", StringComparison.Ordinal)..].Split("\n\t}\n")[0] is string body)
		&& !body.Contains("NextAllow", StringComparison.Ordinal) && !body.Contains("MinsAtLastUnlock", StringComparison.Ordinal) && !body.Contains("BurstLeft", StringComparison.Ordinal)
		&& cmds.Contains("BotManager.ModuleOf<AchievementPacer>(bot)?.LookForMetas(appId);", StringComparison.Ordinal));

	// Kept over a restart: an older state file (no MetasLooked) gets one look per game; a look done is saved as done.
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-metas-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		string statePath = Path.Combine(tmpRoot, "config", "state", "cheevo-h4metas.json");
		File.WriteAllText(statePath, """
			[ { "App": 970, "Last": 1, "Total": 10, "Unlocked": 9 },
			  { "App": 980, "Last": 1, "Total": 10, "Unlocked": 9, "MetasLooked": true } ]
			""");
		var bot = new GamerFarm.Core.Bot("h4metas", new GamerFarm.Config.BotConfig { UnlockAchievements = true });
		var pacer = new GamerFarm.Modules.AchievementPacer(bot);
		pacerType.GetMethod("EnsureLoaded", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(pacer, []);
		var h4Known = (System.Collections.IDictionary) pacerType.GetField("_games", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(pacer)!;
		FieldInfo lookField = h4Known[970u]!.GetType().GetField("MetaLook")!;
		bool oldFileLooks = (bool) lookField.GetValue(h4Known[970u])! && !(bool) lookField.GetValue(h4Known[980u])!;
		lookField.SetValue(h4Known[970u], false);   // looked
		pacer.LookForMetas(980);                  // 'cheevo unlock' in it
		var saved = System.Text.Json.JsonDocument.Parse(File.ReadAllText(statePath)).RootElement.EnumerateArray()
			.ToDictionary(static e => e.GetProperty("App").GetUInt32(), static e => e.GetProperty("MetasLooked").GetBoolean());
		Check("pacer metas: an older state file gets one look per game; a look done is kept as done over a restart, 'cheevo unlock' asks again",
			oldFileLooks && saved[970] && !saved[980], string.Join(" ", saved.Select(static kv => $"{kv.Key}={kv.Value}")));
		await bot.DisposeAsync();
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── Steam chat, bans, drops, hours, trades and gifts while you play, free games, dashboard, Windows update ──────
internal static async Task Block139Async() {
	const BindingFlags AnyInst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
	const BindingFlags AnyStatic = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
	string Src5(string rel) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", rel)).Replace("\r\n", "\n");
	void Prop5(GamerFarm.Core.Bot b, string p, object? v) => typeof(GamerFarm.Core.Bot).GetProperty(p, AnyInst)!.SetValue(b, v);

	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	PropertyInfo currentWeb = typeof(GamerFarm.Web.WebHost).GetProperty("Current")!;
	object? realWeb = currentWeb.GetValue(null);
	GamerFarm.Core.BotManager? realHost = GamerFarm.Commands.Host;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-while-playing-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	GamerFarm.Core.Visitors.Reload();
	List<GamerFarm.Core.Bot> made = [];

	GamerFarm.Core.Bot NewBot(string name, GamerFarm.Config.BotConfig cfg, GamerFarm.Core.BotState state = GamerFarm.Core.BotState.Online) {
		var b = new GamerFarm.Core.Bot(name, cfg);
		Prop5(b, "State", state);
		made.Add(b);
		return b;
	}

	try {
		// 1. Steam chat: 'log' and 'stats' are for the PC (the log has other accounts' 2fa answers and the Telegram connect
		// link; 'stats' opens with the report), and a command that means every account without a name means this one.
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		bots["kylro"] = NewBot("kylro", new GamerFarm.Config.BotConfig());
		bots["other"] = NewBot("other", new GamerFarm.Config.BotConfig());
		GamerFarm.Commands.Host = mgr;
		string chatLog = await GamerFarm.Commands.RunAsync("log 1000", "kylro");
		string chatLogs = await GamerFarm.Commands.RunAsync("logs", "kylro");
		string chatStats = await GamerFarm.Commands.RunAsync("stats", "kylro");
		Check("steam chat: 'log' (and 'logs') and 'stats' are refused - the PC, Telegram or Discord only",
			chatLog.Contains("has to be done at the PC", StringComparison.Ordinal) && chatLogs.Contains("has to be done at the PC", StringComparison.Ordinal)
			&& chatStats.Contains("has to be done at the PC", StringComparison.Ordinal), chatLog + " / " + chatStats);
		string Fill(string line) => GamerFarm.Commands.ThisBotFilledIn(mgr, line, "kylro");
		Check("steam chat: a bare 'freeitems', 'queue', 'offers', 'confirmations', 'balance', 'bans', 'booster' mean this account",
			Fill("freeitems") == "freeitems kylro" && Fill("queue") == "queue kylro" && Fill("offers") == "offers kylro" && Fill("confirmations") == "confirmations kylro"
			&& Fill("balance") == "balance kylro" && Fill("bans") == "bans kylro" && Fill("booster") == "booster kylro" && Fill("wallet") == "wallet kylro",
			Fill("freeitems") + " / " + Fill("wallet"));
		Check("steam chat: words after the command with no account named get this account first ('value refresh', 'pause 30')",
			Fill("value refresh") == "value kylro refresh" && Fill("inv refresh") == "inv kylro refresh" && Fill("pause 30") == "pause kylro 30", Fill("value refresh"));
		Check("steam chat: an account already named, or a command that takes none, is left as it is",
			Fill("offers kylro") == "offers kylro" && Fill("help") == "help" && Fill("version") == "version" && Fill("status") == "status kylro", Fill("offers kylro"));

		// 2. Ban watch: a ban stepping down to probation isn't new; "Multiple" + the days going down is; a notice page keeps the counts.
		static GamerFarm.Modules.BanWatch.Bans Ban(int vac, int game, bool community, string economy, int days) => new(vac, game, community, economy, days);
		static string NewsOf(GamerFarm.Modules.BanWatch.Bans before, GamerFarm.Modules.BanWatch.Bans now) =>
			string.Join(" | ", GamerFarm.Modules.BanWatch.News(before, now).Select(static s => s.ToEnglish()));
		Check("bans: a trade ban that steps down to probation isn't reported as a NEW problem", NewsOf(Ban(0, 0, false, "banned", 0), Ban(0, 0, false, "probation", 0)).Length == 0);
		Check("bans: probation after none still is", NewsOf(Ban(0, 0, false, "none", 0), Ban(0, 0, false, "probation", 0)).Contains("NEW trade probation", StringComparison.Ordinal));
		string multi = NewsOf(Ban(2, 0, false, "none", 400), Ban(2, 0, false, "none", 2));
		Check("bans: 'Multiple' VAC bans and another lands - the days since the last one went down, so it's said", multi.Contains("NEW ban", StringComparison.Ordinal) && multi.Contains("2", StringComparison.Ordinal), multi);
		string countUp = NewsOf(Ban(1, 0, false, "none", 400), Ban(2, 0, false, "none", 0));
		Check("bans: the days only going up says nothing; a count going up is said once, not twice",
			(NewsOf(Ban(2, 0, false, "none", 400), Ban(2, 0, false, "none", 401)).Length == 0) && !countUp.Contains('|') && countUp.Contains("NEW VAC ban", StringComparison.Ordinal), countUp);
		var notice = GamerFarm.Modules.BanWatch.ParseProfile("<html><body>This account has been community banned</body></html>")!;
		var kept = GamerFarm.Modules.BanWatch.OnNoticePage(notice, Ban(1, 1, false, "banned", 900));
		Check("bans: the community-ban notice page keeps the VAC, game and trade ban already known - no false NEW later",
			(kept.Vac == 1) && (kept.Game == 1) && (kept.Economy == "banned") && (kept.DaysSinceLast == 900) && kept.Community
			&& (NewsOf(Ban(1, 1, false, "banned", 900), kept) == "NEW community ban - Steam has community banned this account"), kept.ToString());

		// 3. A sign-in's own item count isn't a drop; the playtime batch reads the card pages before calling one.
		DateTime nowUtc = DateTime.UtcNow;
		Check("drops: the item count a sign-in asked for (within a minute) isn't a drop; a later push or none asked is",
			GamerFarm.Core.Bot.IsStandingCount(nowUtc.AddSeconds(-5).Ticks, nowUtc) && !GamerFarm.Core.Bot.IsStandingCount(0, nowUtc)
			&& !GamerFarm.Core.Bot.IsStandingCount(nowUtc.AddMinutes(-2).Ticks, nowUtc));
		string bot5 = Src5(Path.Combine("Core", "Bot.cs"));
		Check("drops: the sign-in's ask is marked just before it goes, and the answer to it doesn't set the latch",
			bot5.Contains("Interlocked.Exchange(ref _itemCountAskedTicks, DateTime.UtcNow.Ticks);\n\t\t\tNotifications?.RequestItemAnnouncements();", StringComparison.Ordinal)
			&& bot5.Contains("if (!standing) {\n\t\t\tSignalItemDrop();", StringComparison.Ordinal));
		string farm5 = Src5(Path.Combine("Modules", "CardFarmer.cs"));
		int bumpAt = farm5.IndexOf("private async Task BumpLoopAsync(", StringComparison.Ordinal);
		int pushAt = farm5.IndexOf("if (await Bot.WaitForItemDropAsync(slice, wake.Token).ConfigureAwait(false)) {", bumpAt, StringComparison.Ordinal);
		int lookAt = farm5.IndexOf("bool? dropped = await DroppedInAsync(batch, ct)", pushAt, StringComparison.Ordinal);
		int rewardAt = farm5.IndexOf("Log.Reward(\"card dropped early - switching to farming\"", pushAt, StringComparison.Ordinal);
		Check("drops: a new item during the playtime batch is looked up on the card pages before 'card dropped early'; nothing new and it carries on",
			(bumpAt > 0) && (pushAt > bumpAt) && (lookAt > pushAt) && (rewardAt > lookAt) && farm5.Contains("if (dropped == false) {\n\t\t\t\t\tcontinue;", StringComparison.Ordinal)
			&& farm5.Contains("if (dropped == true) {\n\t\t\t\t\tLog.Reward(", StringComparison.Ordinal));

		// 4. Hours and the stuck alarm while you play with "stand down when I play" off.
		var hb = NewBot("h5-hours", new GamerFarm.Config.BotConfig { PauseWhenYouPlay = false });
		Prop5(hb, "PlayingApps", (IReadOnlyList<uint>) [440u, 570u]);
		bool banksAlone = GamerFarm.Modules.Heartbeat.Banks(hb);
		Prop5(hb, "OtherSessionApp", 730u);
		Check("hours: our games banked - not while you're playing on the account yourself (Steam ignores ours then)", banksAlone && !GamerFarm.Modules.Heartbeat.Banks(hb));
		Type sw = typeof(GamerFarm.Core.StuckWatch);
		Type watchT = sw.GetNestedType("Watch", BindingFlags.NonPublic | BindingFlags.Public)!;
		MethodInfo excuse = sw.GetMethod("Excuse", AnyStatic)!;
		string ExcuseOf(GamerFarm.Core.Bot b) => ((GamerFarm.Core.Said) excuse.Invoke(null, [b, Activator.CreateInstance(watchT, true)!, new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc)])!).ToEnglish();
		Check("stuck alarm: you playing with 'stand down when I play' off is still you playing", ExcuseOf(hb) == "you're playing on it", ExcuseOf(hb));
		var gone = NewBot("h5-gone", new GamerFarm.Config.BotConfig(), GamerFarm.Core.BotState.Reconnecting);
		Prop5(gone, "PlayingBlocked", true);
		string goneWhy = ExcuseOf(gone);
		Prop5(gone, "State", GamerFarm.Core.BotState.Online);
		Check("stuck alarm: bumped off by you and never back on isn't excused as 'you're playing on it'; signed in, it is",
			(goneWhy != "you're playing on it") && (ExcuseOf(gone) == "you're playing on it"), goneWhy);
		Check("stuck alarm: our game list isn't 'played' while somebody else's session is playing",
			Src5(Path.Combine("Core", "StuckWatch.cs")).Contains("(bot.IsOnline && (bot.OtherSessionApp == 0) && bot.PlayingApps.Any(static a => a != 0))", StringComparison.Ordinal));

		// 5. Trades, gifts, keys and answers on a human-mode account wait while you play on it, or while it finishes up.
		var human = NewBot("h5-human", new GamerFarm.Config.BotConfig { LegitMode = true });
		var robot = NewBot("h5-robot", new GamerFarm.Config.BotConfig());
		bool freeNow = !GamerFarm.Modules.HumanGate.StandsBack(human);
		Prop5(human, "PlayingBlocked", true);
		Prop5(robot, "PlayingBlocked", true);
		Check("you on it: a human-mode account stands back; a robot (which stands down by itself) doesn't",
			freeNow && GamerFarm.Modules.HumanGate.StandsBack(human) && !GamerFarm.Modules.HumanGate.StandsBack(robot));
		Check("you on it: an answer to a friend request or message waits; the auto-reply doesn't go at all",
			GamerFarm.Modules.Social.Holds(human) && !GamerFarm.Modules.Social.ReplyStillGoes(human));
		Prop5(human, "PlayingBlocked", false);
		Check("you on it: ...and once you're off, both go", !GamerFarm.Modules.Social.Holds(human) && GamerFarm.Modules.Social.ReplyStillGoes(human));
		Prop5(robot, "PlayingBlocked", false);
		Prop5(robot, "Stopping", true);
		Check("finishing up: trades and gifts wait on any account", GamerFarm.Modules.HumanGate.StandsBack(robot));
		Prop5(robot, "Stopping", false);
		string trading5 = Src5(Path.Combine("Modules", "Trading.cs"));
		Check("trades: wait while you play or it finishes up, wait while paused, and night arrivals get the after-waking wait",
			trading5.Contains("bool you = HumanGate.StandsBack(Bot);\n\t\t\tbool awake = !you && (!Bot.Cfg.ActOnlyWhileAwake || HumanMode.ReadyFor(Bot));", StringComparison.Ordinal)
			&& trading5.Contains("bool nightDonations = !you && ", StringComparison.Ordinal)
			&& trading5.Contains("Bot.IsOnline && Bot.Web.Ready && !Bot.Paused && (awake || nightDonations)", StringComparison.Ordinal)
			&& trading5.Contains("DateTime.UtcNow + TradeWait() + (Bot.Cfg.LegitMode && _wasHeld ? AfterWaking() : TimeSpan.Zero)", StringComparison.Ordinal)
			&& trading5.Contains("_waiting.Hold();\n\t\t\t\t_wasHeld = true;", StringComparison.Ordinal));
		Check("gifts and queued keys: wait while you play on a human-mode account, or it finishes up",
			Src5(Path.Combine("Modules", "Gifts.cs")).Contains("if (!HumanMode.ReadyFor(Bot) || HumanGate.StandsBack(Bot)) {", StringComparison.Ordinal)
			&& Src5(Path.Combine("Core", "Redeeming.cs")).Contains("GamerFarm.Modules.HumanMode.ReadyFor(b) && !GamerFarm.Modules.HumanGate.StandsBack(b)", StringComparison.Ordinal));

		// 6. Free games: a giveaway's package already on the account isn't asked for again; the library is waited for.
		var owner = NewBot("h5-free", new GamerFarm.Config.BotConfig());
		Type licT = typeof(GamerFarm.Core.Bot).GetNestedType("Licence", BindingFlags.NonPublic)!;
		var lic = (IDictionary) typeof(GamerFarm.Core.Bot).GetField("_licenses", AnyInst)!.GetValue(owner)!;
		lic[1234u] = Activator.CreateInstance(licT, [DateTime.UtcNow, 0UL, false, true, false, true])!;
		MethodInfo has = typeof(GamerFarm.Modules.FreeGames).GetMethod("AlreadyHas", AnyStatic)!;
		Check("free games: a free package the account already has is known; none (0) or another isn't",
			(bool) has.Invoke(null, [owner, 1234u])! && !(bool) has.Invoke(null, [owner, 0u])! && !(bool) has.Invoke(null, [owner, 99u])!);
		string free5 = Src5(Path.Combine("Modules", "FreeGames.cs"));
		int subAt = free5.IndexOf("uint freeSub = giveaway ? await FreeSubAsync(id, ct)", StringComparison.Ordinal);
		Check("free games: the owned check comes before the activation is counted, and app giveaways wait for the library",
			(subAt > 0) && (free5.IndexOf("if (AlreadyHas(Bot, freeSub)) {", subAt, StringComparison.Ordinal) is > 0 and int ownedAt)
			&& (ownedAt < free5.IndexOf("_claims.Add(DateTime.UtcNow);", subAt, StringComparison.Ordinal))
			&& free5.Contains("if ((app || pics) && !Bot.Library.Ready) {\n\t\t\t\t\tcontinue;", StringComparison.Ordinal)
			&& free5.Contains("if (AlreadyHas(Bot, baseSub)) {", StringComparison.Ordinal));

		// 7. Dashboard: a cross-site GET to the API is refused, a network share is never looked at, the switched-off check
		// sees through a proxy, the brake survives a restart, and the turned-away list can't be flooded.
		Microsoft.AspNetCore.Http.DefaultHttpContext Req(string path, string? site) {
			var ctx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
			ctx.Request.Path = path;
			ctx.Request.Method = "GET";
			ctx.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost", 7242);
			ctx.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
			if (site != null) {
				ctx.Request.Headers["Sec-Fetch-Site"] = site;
			}
			return ctx;
		}
		Check("dashboard: an /api GET another website made is refused; this page's own, a typed address and the page itself aren't",
			GamerFarm.Web.WebHost.CrossSiteApi(Req("/api/import/scan", "cross-site").Request) && !GamerFarm.Web.WebHost.CrossSiteApi(Req("/api/import/scan", "same-origin").Request)
			&& !GamerFarm.Web.WebHost.CrossSiteApi(Req("/api/status", null).Request) && !GamerFarm.Web.WebHost.CrossSiteApi(Req("/", "cross-site").Request));
		Check("import scan: a network share is never looked at (Windows would sign in to it); a local folder is",
			(GamerFarm.Config.IdlerImport.Clean(@"\\attacker.example\share\x") == null) && (GamerFarm.Config.IdlerImport.Clean("//attacker.example/share/x") == null)
			&& (GamerFarm.Config.IdlerImport.Clean(tmpRoot) == Path.GetFullPath(tmpRoot)));

		const string Right = "h5-brake-right-password-1234";
		var wmgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false, WebPassword = Right, WebRemoteOffAfter = 0, WebSignInCode = false });
		var web = new GamerFarm.Web.WebHost(wmgr, wmgr.Global);
		MethodInfo refusal = typeof(GamerFarm.Web.WebHost).GetMethod("Refusal", AnyInst)!;
		FieldInfo shut = typeof(GamerFarm.Web.WebHost).GetField("_internetShut", AnyInst)!;
		var proxied = Req("/api/config", null);
		proxied.Request.Headers["X-Forwarded-For"] = "203.0.113.9";
		string? openWhy = (string?) refusal.Invoke(web, [proxied]);
		shut.SetValue(web, true);
		string? shutWhy = (string?) refusal.Invoke(web, [proxied]);
		string? homeWhy = (string?) refusal.Invoke(web, [Req("/api/config", null)]);
		shut.SetValue(web, false);
		Check("switched itself off: a visitor from the internet through a proxy on this PC is turned away too; this PC isn't",
			(openWhy == null) && (shutWhy?.Contains("Open from anywhere is off", StringComparison.Ordinal) == true) && (homeWhy == null), $"{openWhy} / {shutWhy} / {homeWhy}");

		MethodInfo tryLogin = typeof(GamerFarm.Web.WebHost).GetMethod("TryLogin", AnyInst)!;
		bool Guess(GamerFarm.Web.WebHost w, string from, string password) {
			var ctx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
			ctx.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(from);
			return (bool) tryLogin.Invoke(w, [ctx, password, null, null, null])!;
		}
		for (int i = 0; i < 5; i++) {
			Guess(web, "192.168.7.7", "wrong");
		}
		for (int i = 0; i < 3; i++) {
			Guess(web, $"198.51.100.{i + 1}", "wrong");
		}
		var again = new GamerFarm.Web.WebHost(wmgr, wmgr.Global);   // the restart
		var failures = (System.Collections.Concurrent.ConcurrentDictionary<string, (int Count, DateTime Until)>) typeof(GamerFarm.Web.WebHost).GetField("_failures", AnyInst)!.GetValue(again)!;
		var today = (Queue<DateTime>) typeof(GamerFarm.Web.WebHost).GetField("_internetMissesToday", AnyInst)!.GetValue(again)!;
		bool lockedKept = failures.TryGetValue("192.168.7.7", out var locked) && (locked.Count == 5);
		int dayKept = today.Count;
		Check("sign-in brake: a restart keeps an address locked out and the day's wrong guesses from the internet",
			lockedKept && (dayKept == 3) && !Guess(again, "192.168.7.7", Right), $"{locked.Count} / {dayKept}");
		again.ClearLockouts();
		var third = new GamerFarm.Web.WebHost(wmgr, wmgr.Global);
		Check("sign-in brake: ...and an unlock is kept too", Guess(third, "192.168.7.7", Right));

		object written = typeof(GamerFarm.Core.Visitors).GetField("TurnedAwayWritten", AnyStatic)!.GetValue(null)!;
		written.GetType().GetMethod("Clear")!.Invoke(written, []);
		((IDictionary) typeof(GamerFarm.Core.Visitors).GetField("TurnedAwaySaid", AnyStatic)!.GetValue(null)!).Clear();
		GamerFarm.Core.Visitors.Note(GamerFarm.Core.Visitors.What.SignedIn, "203.0.113.50", false, "Mozilla/5.0 (iPhone)");
		for (int i = 0; i < 300; i++) {
			GamerFarm.Core.Visitors.Note(GamerFarm.Core.Visitors.What.TurnedAway, $"2001:db8:{i:x}::1", false, null);
		}
		List<GamerFarm.Core.Visitors.Visit> visits = GamerFarm.Core.Visitors.Recent(500);
		int away = visits.Count(static v => (v.What == GamerFarm.Core.Visitors.What.TurnedAway) && v.Ip.StartsWith("2001:db8:", StringComparison.Ordinal));
		Check("visitors: 300 addresses turned away in a burst write 20, and the sign-in from outside is still in the list",
			(away == GamerFarm.Core.Visitors.TurnedAwayPerQuiet) && visits.Exists(static v => v.What == GamerFarm.Core.Visitors.What.SignedIn), $"{away}");

		// 8. Windows update: the script starts whatever the temp folder is called, has \r\n lines, and only "gone" rolls back.
		Check("update: cmd gets the script's path inside the quotes /s takes off, and no start-up hooks",
			GamerFarm.Core.SelfUpdate.SwapArguments(@"C:\Users\Paul (Home)\AppData\Local\Temp\gamerfarm-update-1\swap.cmd")
				== "/d /s /c \"\"C:\\Users\\Paul (Home)\\AppData\\Local\\Temp\\gamerfarm-update-1\\swap.cmd\"\"");
		string winScript = GamerFarm.Core.SelfUpdate.WindowsScript(4242);
		Check("update: the Windows script has \\r\\n on every line, whatever the source's line endings",
			(winScript.Replace("\r\n", "", StringComparison.Ordinal).IndexOf('\n') < 0) && winScript.Contains("\r\n:verify\r\n", StringComparison.Ordinal));
		Check("update: PowerShell missing or blocked isn't 'the new version is gone' - only an answer of 1 is",
			!winScript.Contains("|| goto gone", StringComparison.Ordinal) && winScript.Contains("if errorlevel 2 goto verify\r\nif errorlevel 1 goto gone\r\n", StringComparison.Ordinal));

		if (OperatingSystem.IsWindows()) {
			// For real: a script in a folder named like "Paul (Home) & co" runs through cmd with these arguments.
			string odd = Path.Combine(tmpRoot, "Paul (Home) & co ^1");
			Directory.CreateDirectory(odd);
			string script = Path.Combine(odd, "swap.cmd");
			string marker = Path.Combine(tmpRoot, "ran.txt");
			File.WriteAllText(script, "@echo off\r\n>\"%NF_MARK%\" echo ran\r\n");
			var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", GamerFarm.Core.SelfUpdate.SwapArguments(script)) { UseShellExecute = false, CreateNoWindow = true };
			psi.Environment["NF_MARK"] = marker;
			using (var p = System.Diagnostics.Process.Start(psi)!) {
				p.WaitForExit(15000);
			}
			Check("update: cmd really runs a swap script from a folder with ( ) & ^ in its name", File.Exists(marker));

			// And the errorlevel lines as cmd reads them: 9009 (no PowerShell) carries on waiting, 1 is gone, 0 is still there.
			string probe = Path.Combine(tmpRoot, "probe.cmd");
			File.WriteAllText(probe, "@echo off\r\ncmd /c exit %1\r\nif errorlevel 2 goto verify\r\nif errorlevel 1 goto gone\r\ngoto verify\r\n:gone\r\nexit /b 11\r\n:verify\r\nexit /b 22\r\n");
			int Probe(int code) {
				using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/d /s /c \"\"{probe}\" {code}\"") { UseShellExecute = false, CreateNoWindow = true })!;
				p.WaitForExit(15000);
				return p.ExitCode;
			}
			(int g, int z, int n) = (Probe(1), Probe(0), Probe(9009));
			Check("update: cmd reads 1 as gone, 0 and 9009 as keep waiting", (g == 11) && (z == 22) && (n == 22), $"{g} {z} {n}");
		}
	} finally {
		GamerFarm.Commands.Host = realHost;
		currentWeb.SetValue(null, realWeb);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;
		GamerFarm.Core.Visitors.Reload();

		foreach (GamerFarm.Core.Bot b in made) {
			await b.DisposeAsync();
		}

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── the after-waking wait ends, the sign-in brake on disk after a right password and a clock put back, answers re-checked ──
internal static void Block140() {
	const BindingFlags AnyInst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
	string Src6(string rel) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", rel)).Replace("\r\n", "\n");

	// 1. Trades: a hold with nothing arriving is over once the account is up - not carried to an offer hours later.
	Check("trades: up again, nothing queued and Steam says none waiting - the hold is over",
		!GamerFarm.Modules.Trading.StillHeld(true, true, 0, 0));
	Check("trades: ...but not while still held, with offers queued, or with Steam saying some (or not saying yet)",
		GamerFarm.Modules.Trading.StillHeld(true, false, 0, 0) && GamerFarm.Modules.Trading.StillHeld(true, true, 1, 0)
		&& GamerFarm.Modules.Trading.StillHeld(true, true, 0, 2) && GamerFarm.Modules.Trading.StillHeld(true, true, 0, -1)
		&& !GamerFarm.Modules.Trading.StillHeld(false, false, 3, 3));
	Check("trades: the loop asks it every time round, after the hold",
		Src6(Path.Combine("Modules", "Trading.cs")).Contains("_wasHeld = true;\n\t\t\t}\n\n\t\t\t_wasHeld = StillHeld(_wasHeld, awake, _waiting.Count, Bot.TradeOffersWaiting);", StringComparison.Ordinal));

	// 2. Friend requests and replies: looked at again after the wait after waking, not only before it.
	string social6 = Src6(Path.Combine("Modules", "Social.cs"));
	int waitAt = social6.IndexOf("private async Task WaitUntilAwakeAsync(", StringComparison.Ordinal);
	int loopAt = social6.IndexOf("while (true) {", waitAt, StringComparison.Ordinal);
	int afterAt = social6.IndexOf("await Task.Delay(afterWaking(), ct).ConfigureAwait(false);\n\t\t}\n\t}", waitAt, StringComparison.Ordinal);
	Check("you on it: the wait after waking goes round again, so you coming on during it holds the answer too",
		(waitAt > 0) && (loopAt > waitAt) && (afterAt > loopAt) && social6.Contains("if (!held || ct.IsCancellationRequested) {\n\t\t\t\treturn;", StringComparison.Ordinal));

	// 3. The sign-in brake on disk.
	string realRoot6 = GamerFarm.Config.ConfigStore.Root;
	PropertyInfo currentWeb6 = typeof(GamerFarm.Web.WebHost).GetProperty("Current")!;
	object? realWeb6 = currentWeb6.GetValue(null);
	string tmp6 = Path.Combine(Path.GetTempPath(), "nf-after-waking-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmp6, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmp6);

	try {
		const string Right6 = "h6-brake-right-password-1234";
		var wmgr6 = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false, WebPassword = Right6, WebRemoteOffAfter = 0, WebSignInCode = false });
		MethodInfo tryLogin6 = typeof(GamerFarm.Web.WebHost).GetMethod("TryLogin", AnyInst)!;
		bool Guess6(GamerFarm.Web.WebHost w, string from, string password) {
			var ctx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
			ctx.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(from);
			return (bool) tryLogin6.Invoke(w, [ctx, password, null, null, null])!;
		}
		System.Collections.Concurrent.ConcurrentDictionary<string, (int Count, DateTime Until)> Failures6(GamerFarm.Web.WebHost w) =>
			(System.Collections.Concurrent.ConcurrentDictionary<string, (int Count, DateTime Until)>) typeof(GamerFarm.Web.WebHost).GetField("_failures", AnyInst)!.GetValue(w)!;

		var web6 = new GamerFarm.Web.WebHost(wmgr6, wmgr6.Global);
		for (int i = 0; i < 4; i++) {
			Guess6(web6, "192.168.8.8", "wrong");
		}
		bool rightIn = Guess6(web6, "192.168.8.8", Right6);
		var restarted6 = new GamerFarm.Web.WebHost(wmgr6, wmgr6.Global);
		Check("sign-in brake: the right password clears the wrong ones on disk too - a restart doesn't bring them back",
			rightIn && !Failures6(restarted6).ContainsKey("192.168.8.8"), Failures6(restarted6).TryGetValue("192.168.8.8", out var left6) ? $"{left6.Count}" : "");

		// Written by a clock two days ahead of the one reading it back.
		DateTime ahead = DateTime.UtcNow.AddDays(2);
		File.WriteAllText(Path.Combine(tmp6, "config", "state", "signin-brake.json"), System.Text.Json.JsonSerializer.Serialize(new {
			Hour = new[] { ahead.Ticks }, Day = new[] { ahead.Ticks, ahead.Ticks }, PausedUntil = ahead.AddMinutes(30).Ticks,
			Failures = new Dictionary<string, long[]> { ["203.0.113.7"] = [5, ahead.AddMinutes(60).Ticks] }
		}));
		var back = new GamerFarm.Web.WebHost(wmgr6, wmgr6.Global);
		DateTime readAt = DateTime.UtcNow;
		var paused = (DateTime) typeof(GamerFarm.Web.WebHost).GetField("_internetPausedUntil", AnyInst)!.GetValue(back)!;
		var day = (Queue<DateTime>) typeof(GamerFarm.Web.WebHost).GetField("_internetMissesToday", AnyInst)!.GetValue(back)!;
		bool lockedStill = Failures6(back).TryGetValue("203.0.113.7", out var lockout6);
		Check("sign-in brake: with the clock put back since, a lockout and the hour's pause last no longer than they could have",
			lockedStill && (lockout6.Until <= readAt.AddMinutes(61)) && (paused > readAt) && (paused <= readAt.AddMinutes(61)), $"{lockout6.Until:O} / {paused:O}");
		Check("sign-in brake: ...and the day's wrong guesses count from now, not from two days ahead",
			(day.Count == 2) && day.All(t => t <= DateTime.UtcNow), string.Join(",", day.Select(static t => t.ToString("O"))));
	} finally {
		currentWeb6.SetValue(null, realWeb6);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot6);

		TestTemp.Gone(tmp6);   // tried again while a late write lets go (slow Macs)
	}
}

// ── human mode: a restart carries on with the sitting in progress, not a fresh game ──
internal static async Task Block141Async() {
	const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
	Type ht = typeof(GamerFarm.Modules.HumanMode);
	Type bt = typeof(GamerFarm.Core.Bot);
	FieldInfo HF(string f) => ht.GetField(f, Inst) ?? throw new MissingFieldException(f);
	T HGet<T>(object h, string f) => (T) HF(f).GetValue(h)!;
	void Set(object h, string f, object? v) => HF(f).SetValue(h, v);
	object? HCall(object h, string m, params object?[] args) => ht.GetMethod(m, Inst)!.Invoke(h, args);
	void BotSet(GamerFarm.Core.Bot b, string p, object? v) => bt.GetProperty(p)!.SetValue(b, v);
	GamerFarm.Modules.HumanMode.Phase PhaseOf(object h) => (GamerFarm.Modules.HumanMode.Phase) HF("_phase").GetValue(h)!;
	const GamerFarm.Modules.HumanMode.Phase Playing = GamerFarm.Modules.HumanMode.Phase.Playing;

	string rname = "harness-resume-" + Guid.NewGuid().ToString("N")[..6];
	var rcfg = new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:75, 1085660:25" };
	var rbot = new GamerFarm.Core.Bot(rname, rcfg);
	BotSet(rbot, "State", GamerFarm.Core.BotState.Online);
	BotSet(rbot, "OnlineSince", DateTime.UtcNow.AddMinutes(-20));

	// A sitting in progress, saved as it plays: 36 minutes into 1h09m of Counter-Strike 2, 2h already banked today.
	GamerFarm.Modules.HumanMode Playing36(uint game, DateTime ends) {
		var h = new GamerFarm.Modules.HumanMode(rbot);
		Set(h, "_dayStamp", DateTime.Now.DayOfYear);
		Set(h, "_wakeMinuteOfDay", 0);
		Set(h, "_bedHour", 23);
		Set(h, "_bedMinute", 59);
		Set(h, "_bedIsTomorrow", true);
		Set(h, "_targetMinutes", 480);
		Set(h, "_playedMinutesToday", 120);
		Set(h, "_phase", Playing);
		Set(h, "_game", game);
		Set(h, "_sessionStarted", DateTime.UtcNow.AddMinutes(-36));
		Set(h, "_sessionEnds", ends);
		HCall(h, "Persist");
		return h;
	}

	// ...and the app restarts: a new module reads the saved day back.
	GamerFarm.Modules.HumanMode Restarted() {
		var h = new GamerFarm.Modules.HumanMode(rbot);
		Set(h, "_dayStamp", DateTime.Now.DayOfYear);
		HCall(h, "Restore", GamerFarm.Modules.HumanDay.Load(rname, DateTime.Now)!);
		return h;
	}

	GamerFarm.Log.Suppressed = true;
	DateTime ends = DateTime.UtcNow.AddMinutes(33);
	Playing36(730, ends);
	GamerFarm.Modules.HumanDay? saved = GamerFarm.Modules.HumanDay.Load(rname, DateTime.Now);
	Check("restart mid-sitting: the sitting is in the saved day", (saved?.SittingGame == 730) && (Math.Abs((saved.SittingEnds - ends).TotalSeconds) < 1));
	var back = Restarted();
	Check("restart mid-sitting: nothing plays before the warm-up", (PhaseOf(back) != Playing) && (HGet<uint>(back, "_game") == 0));
	HCall(back, "Persist");   // a second restart during the warm-up still finds the sitting
	Check("restart mid-sitting: still saved through the warm-up", GamerFarm.Modules.HumanDay.Load(rname, DateTime.Now)?.SittingGame == 730);
	bool resumed = (bool) HCall(back, "TryResume")!;
	Check("restart mid-sitting: carries on with the same game and the same end", resumed && (PhaseOf(back) == Playing) && (HGet<uint>(back, "_game") == 730)
		&& (Math.Abs((HGet<DateTime>(back, "_sessionEnds") - ends).TotalSeconds) < 1), $"{PhaseOf(back)} {HGet<uint>(back, "_game")}");
	Check("restart mid-sitting: the minutes already banked aren't counted again", (HGet<int>(back, "_playedMinutesToday") == 120)
		&& (Math.Abs((HGet<DateTime>(back, "_bankedTo") - DateTime.UtcNow).TotalSeconds) < 5));
	Check("restart mid-sitting: carried on with once, not again", !(bool) HCall(back, "TryResume")!);

	// Its end came and went during the restart and the warm-up: a fresh pick, as before.
	Playing36(730, DateTime.UtcNow.AddMinutes(-1));
	var late = Restarted();
	Check("restart mid-sitting: one that's already over rolls fresh", !(bool) HCall(late, "TryResume")! && (PhaseOf(late) != Playing) && (HGet<uint>(late, "_game") == 0));

	// A game it no longer plays: out of "Games and how often", or blacklisted since.
	Playing36(440, DateTime.UtcNow.AddMinutes(33));
	Check("restart mid-sitting: a game no longer in its games rolls fresh", !(bool) HCall(Restarted(), "TryResume")!);
	Playing36(730, DateTime.UtcNow.AddMinutes(33));
	rcfg.BlacklistedGames.Add(730);
	Check("restart mid-sitting: a game blacklisted since rolls fresh", !(bool) HCall(Restarted(), "TryResume")!);
	rcfg.BlacklistedGames.Clear();

	// You're on the account: it doesn't carry on underneath you.
	Playing36(730, DateTime.UtcNow.AddMinutes(33));
	var owner = Restarted();
	BotSet(rbot, "PlayingBlocked", true);
	Check("restart mid-sitting: not while you're playing", !(bool) HCall(owner, "TryResume")! && (PhaseOf(owner) != Playing));
	BotSet(rbot, "PlayingBlocked", false);

	// A meal break carries on to its end - no extra meal, no early game.
	var meal = Playing36(730, DateTime.UtcNow.AddMinutes(33));
	Set(meal, "_mealsUsed", 1);
	Set(meal, "_phase", GamerFarm.Modules.HumanMode.Phase.MealBreak);
	Set(meal, "_game", 0u);
	DateTime mealEnds = DateTime.UtcNow.AddMinutes(40);
	Set(meal, "_phaseEnds", mealEnds);
	HCall(meal, "Persist");
	var fed = Restarted();
	Check("restart mid-meal: the meal carries on to its end", (bool) HCall(fed, "TryResume")! && (PhaseOf(fed) == GamerFarm.Modules.HumanMode.Phase.MealBreak)
		&& (Math.Abs((HGet<DateTime>(fed, "_phaseEnds") - mealEnds).TotalSeconds) < 1) && (HGet<int>(fed, "_mealsUsed") == 1) && (HGet<uint>(fed, "_game") == 0));

	// A file from before this, with none of it, loads as before - and one with it is read fine by an older version.
	string path = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", $"human-{rname}.json");
	var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
	foreach (string k in new[] { "SittingGame", "SittingStarted", "SittingEnds", "SittingFarm", "Break", "BreakEnds" }) {
		node.Remove(k);
	}
	File.WriteAllText(path, node.ToJsonString());
	var old = Restarted();
	Check("restart: an older saved day without the sitting loads, and rolls fresh", (HGet<int>(old, "_playedMinutesToday") == 120) && !(bool) HCall(old, "TryResume")!);
	GamerFarm.Log.Suppressed = false;

	BotSet(rbot, "State", GamerFarm.Core.BotState.Stopped);
	GamerFarm.Modules.HumanDay.Forget(rname);
	await rbot.DisposeAsync();
}

// ── human mode: a sitting a restart cut off doesn't come back after the day moved on (you, a grind, bedtime, the farmer) ──
internal static async Task Block142Async() {
	const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
	Type ht = typeof(GamerFarm.Modules.HumanMode);
	FieldInfo HF(string f) => ht.GetField(f, Inst) ?? throw new MissingFieldException(f);
	void Set(object h, string f, object? v) => HF(f).SetValue(h, v);
	object? HCall(object h, string m, params object?[] args) => ht.GetMethod(m, Inst)!.Invoke(h, args);
	void BotSet(GamerFarm.Core.Bot b, string p, object? v) => typeof(GamerFarm.Core.Bot).GetProperty(p)!.SetValue(b, v);

	string cname = "harness-cutoff-" + Guid.NewGuid().ToString("N")[..6];
	var ccfg = new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:75, 1085660:25" };
	var cbot = new GamerFarm.Core.Bot(cname, ccfg);
	BotSet(cbot, "State", GamerFarm.Core.BotState.Online);
	BotSet(cbot, "OnlineSince", DateTime.UtcNow.AddMinutes(-20));

	// Saved mid-sitting, 33 minutes of Counter-Strike 2 still to go, then the app restarts.
	GamerFarm.Modules.HumanMode Restarted() {
		var p = new GamerFarm.Modules.HumanMode(cbot);
		Set(p, "_dayStamp", DateTime.Now.DayOfYear);
		Set(p, "_wakeMinuteOfDay", 0);
		Set(p, "_bedHour", 23);
		Set(p, "_bedMinute", 59);
		Set(p, "_bedIsTomorrow", true);
		Set(p, "_targetMinutes", 480);
		Set(p, "_playedMinutesToday", 120);
		Set(p, "_phase", GamerFarm.Modules.HumanMode.Phase.Playing);
		Set(p, "_game", 730u);
		Set(p, "_sessionStarted", DateTime.UtcNow.AddMinutes(-36));
		Set(p, "_sessionEnds", DateTime.UtcNow.AddMinutes(33));
		HCall(p, "Persist");

		var h = new GamerFarm.Modules.HumanMode(cbot);
		Set(h, "_dayStamp", DateTime.Now.DayOfYear);
		HCall(h, "Restore", GamerFarm.Modules.HumanDay.Load(cname, DateTime.Now)!);
		return h;
	}

	GamerFarm.Log.Suppressed = true;

	// Still warming up: kept.
	var warming = Restarted();
	Set(warming, "_phase", GamerFarm.Modules.HumanMode.Phase.WarmingUp);
	HCall(warming, "DropCutOffResume");
	Check("restart, still warming up: the cut-off sitting is still waiting", (bool) HCall(warming, "TryResume")!);

	// You sat down at the account during the warm-up (or a grind, bedtime, the day's hours, the farmer): gone, and gone
	// from the saved day too - your own session ended it, as it would have without the restart.
	foreach (GamerFarm.Modules.HumanMode.Phase cut in new[] { GamerFarm.Modules.HumanMode.Phase.StoodDown, GamerFarm.Modules.HumanMode.Phase.Playing,
		GamerFarm.Modules.HumanMode.Phase.Asleep, GamerFarm.Modules.HumanMode.Phase.DoneForToday, GamerFarm.Modules.HumanMode.Phase.ShortBreak }) {
		var h = Restarted();
		Set(h, "_phase", cut);
		BotSet(cbot, "PlayingBlocked", cut == GamerFarm.Modules.HumanMode.Phase.StoodDown);   // you, 20 minutes after the sign-in
		HCall(h, "DropCutOffResume");
		BotSet(cbot, "PlayingBlocked", false);
		Set(h, "_phase", GamerFarm.Modules.HumanMode.Phase.Off);
		HCall(h, "Persist");
		Check($"restart, then {cut} before the warm-up was over: the old sitting doesn't come back", !(bool) HCall(h, "TryResume")!
			&& (GamerFarm.Modules.HumanDay.Load(cname, DateTime.Now)?.SittingGame == 0));
	}

	var farmed = Restarted();
	Set(farmed, "_wasFarming", true);
	HCall(farmed, "DropCutOffResume");
	Check("restart, then the card farmer took the account: the old sitting doesn't come back after it", !(bool) HCall(farmed, "TryResume")!);

	// Steam's first report after signing in is the session that just ended - on a restart mid-sitting, our own, "blocked"
	// on that sitting's game - so it stands down for a few seconds. That isn't you: the sitting still carries on after.
	var echo = Restarted();
	BotSet(cbot, "OnlineSince", DateTime.UtcNow.AddSeconds(-5));
	BotSet(cbot, "PlayingBlocked", true);
	Set(echo, "_phase", GamerFarm.Modules.HumanMode.Phase.StoodDown);
	HCall(echo, "DropCutOffResume");
	BotSet(cbot, "PlayingBlocked", false);
	BotSet(cbot, "OnlineSince", DateTime.UtcNow.AddMinutes(-20));
	HCall(echo, "DropCutOffResume");   // a later tick, still stood down for the courtesy wait after it
	Set(echo, "_phase", GamerFarm.Modules.HumanMode.Phase.WarmingUp);
	Check("restart mid-sitting, Steam's report of our own ended session right after sign-in: the sitting still carries on", (bool) HCall(echo, "TryResume")!);
	GamerFarm.Log.Suppressed = false;

	BotSet(cbot, "State", GamerFarm.Core.BotState.Stopped);
	GamerFarm.Modules.HumanDay.Forget(cname);
	await cbot.DisposeAsync();
}

// ── bedtime: no new game with less than a sitting left ─────────────────────────────────────
internal static void Block143() {
	Check("bedtime: 20 seconds before bed starts no game (it read as no bedtime once the minutes rounded to 0)",
		GamerFarm.Modules.HumanMode.BedTooCloseToStart(false, 0.33, 20) && GamerFarm.Modules.HumanMode.BedTooCloseToStart(false, 19.5, 20)
		&& !GamerFarm.Modules.HumanMode.BedTooCloseToStart(false, 25, 20) && !GamerFarm.Modules.HumanMode.BedTooCloseToStart(true, 0.33, 20)
		&& GamerFarm.Modules.HumanMode.BedTooCloseToStart(false, 4, 0) && !GamerFarm.Modules.HumanMode.BedTooCloseToStart(false, 6, 0)
		&& !GamerFarm.Modules.HumanMode.BedTooCloseToStart(false, 0, 20) && !GamerFarm.Modules.HumanMode.BedTooCloseToStart(false, -30, 20));
}

// ── first start: the language comes from the computer ─────────────────────────────────────
internal static void Block144() {
	string? L(string? s) => GamerFarm.Config.SystemLanguage.FromLocale(s);
	string? Env(params (string Name, string Value)[] vars) =>
		GamerFarm.Config.SystemLanguage.FromEnvironment(n => vars.FirstOrDefault(v => v.Name == n).Value);

	Check("language: LANG values read as their pack", L("de_DE.UTF-8") == "de" && L("pt_BR") == "pt-BR" && L("fr_FR.UTF-8@euro") == "fr"
		&& L("ja_JP.eucJP") == "ja" && L("ko_KR.UTF-8") == "ko" && L("tr_TR") == "tr" && L("pl_PL.UTF-8") == "pl" && L("ru_RU.KOI8-R") == "ru"
		&& L("es_MX.UTF-8") == "es" && L("en_GB.UTF-8") == "en" && L("de") == "de" && L("de-AT") == "de");
	Check("language: C, POSIX and C.UTF-8 are English; a language with no pack is English; nothing is nothing",
		L("C") == "en" && L("POSIX") == "en" && L("C.UTF-8") == "en" && L("fi_FI.UTF-8") == "en" && L("nl-NL") == "en"
		&& L(null) == null && L("") == null && L("  ") == null);
	Check("language: close variants - any Portuguese is pt-BR, Simplified Chinese is zh-CN, Traditional is English",
		L("pt_PT.UTF-8") == "pt-BR" && L("pt-BR") == "pt-BR" && L("pt") == "pt-BR"
		&& L("zh-Hans") == "zh-CN" && L("zh_CN.UTF-8") == "zh-CN" && L("zh-SG") == "zh-CN" && L("zh-Hans-CN") == "zh-CN" && L("zh") == "zh-CN"
		&& L("zh-Hant") == "en" && L("zh_TW.UTF-8") == "en" && L("zh-HK") == "en" && L("zh-Hant-TW") == "en");
	Check("language: LC_ALL beats LC_MESSAGES beats LANG, and an empty one is skipped",
		Env(("LC_ALL", "ru_RU.UTF-8"), ("LC_MESSAGES", "fr_FR"), ("LANG", "de_DE.UTF-8")) == "ru"
		&& Env(("LC_MESSAGES", "fr_FR"), ("LANG", "de_DE.UTF-8")) == "fr"
		&& Env(("LC_ALL", ""), ("LANG", "de_DE.UTF-8")) == "de"
		&& Env(("LC_ALL", "fi_FI.UTF-8"), ("LANG", "de_DE.UTF-8")) == "en"
		&& Env(("LANG", "C")) == "en" && Env() == null);
	Check("language: a Mac's AppleLanguages list - the first one counts",
		GamerFarm.Config.SystemLanguage.FromAppleLanguages("(\n    \"de-DE\",\n    en\n)\n") == "de"
		&& GamerFarm.Config.SystemLanguage.FromAppleLanguages("(\n    \"zh-Hans-CN\"\n)") == "zh-CN"
		&& GamerFarm.Config.SystemLanguage.FromAppleLanguages("(\n)") == null && GamerFarm.Config.SystemLanguage.FromAppleLanguages("") == null);
	Check("language: every pack is one the Language setting offers",
		GamerFarm.Config.SystemLanguage.Packs.All(p => GamerFarm.Config.SystemLanguage.NameOf(p) != p) && GamerFarm.Config.SystemLanguage.NameOf("de") == "Deutsch");
	string? here = GamerFarm.Config.SystemLanguage.Detect();
	Check("language: asking this computer never throws - and Windows always says (its display language)",
		(here == null || GamerFarm.Config.SystemLanguage.Packs.Contains(here)) && (!OperatingSystem.IsWindows() || here != null), here ?? "(nothing)");

	string realRoot = GamerFarm.Config.ConfigStore.Root;
	Func<string?> realProbe = GamerFarm.Config.SystemLanguage.Probe;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-lang-" + Guid.NewGuid().ToString("N"));
	GamerFarm.Config.SystemLanguage.Probe = static () => "de";
	Action<bool> realStartup = GamerFarm.Config.SetupChoices.StartWithWindows;
	GamerFarm.Config.SetupChoices.StartWithWindows = static _ => { };   // never the real startup entry

	try {
		// A brand-new install: the computer's language, written into the file like any other default.
		GamerFarm.Config.ConfigStore.UseRoot(Path.Combine(tmpRoot, "fresh"));
		GamerFarm.Config.GlobalConfig fresh = GamerFarm.Config.ConfigStore.LoadGlobal();
		Check("language: a brand-new config takes the computer's language, saved in the file", fresh.Language == "de"
			&& GamerFarm.Config.ConfigStore.LanguageFromComputer == "de" && GamerFarm.Config.ConfigStore.LoadGlobal().Language == "de"
			&& GamerFarm.Config.ConfigStore.LanguageFromComputer == null);

		// An existing config keeps what it says - English left at the default included.
		GamerFarm.Config.ConfigStore.UseRoot(Path.Combine(tmpRoot, "existing"));
		Directory.CreateDirectory(GamerFarm.Config.ConfigStore.ConfigDir);
		File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, "{ \"Language\": \"en\" }");
		string before = File.ReadAllText(GamerFarm.Config.ConfigStore.GlobalPath);
		GamerFarm.Config.GlobalConfig kept = GamerFarm.Config.ConfigStore.LoadGlobal();
		File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, "{ }");
		GamerFarm.Config.GlobalConfig keptDefault = GamerFarm.Config.ConfigStore.LoadGlobal();
		Check("language: an existing config isn't changed", kept.Language == "en" && keptDefault.Language == "en" && before.Contains("\"en\"")
			&& GamerFarm.Config.ConfigStore.LanguageFromComputer == null);

		// The installer's pick wins over the computer's - and a setup that doesn't name one keeps the computer's.
		GamerFarm.Config.ConfigStore.UseRoot(Path.Combine(tmpRoot, "installer"));
		// "Start with Windows" is a choice only Windows has - anywhere else the setup rightly refuses it.
		string[] startup = OperatingSystem.IsWindows() ? ["StartWithWindows=false"] : [];
		int code = GamerFarm.Config.SetupChoices.Run(["Language=ja", .. startup]);
		Check("language: the installer's Language= wins over the computer's", (code == 0) && GamerFarm.Config.ConfigStore.LoadGlobal().Language == "ja", $"exit {code}");
		GamerFarm.Config.ConfigStore.UseRoot(Path.Combine(tmpRoot, "installer-keeping"));
		int keeping = GamerFarm.Config.SetupChoices.Run(startup);
		Check("language: a setup that names no language leaves the computer's", (keeping == 0) && GamerFarm.Config.ConfigStore.LoadGlobal().Language == "de", $"exit {keeping}");

		// Nothing to go on: English, as before.
		GamerFarm.Config.SystemLanguage.Probe = static () => null;
		GamerFarm.Config.ConfigStore.UseRoot(Path.Combine(tmpRoot, "silent"));
		Check("language: a computer that doesn't say starts in English", GamerFarm.Config.ConfigStore.LoadGlobal().Language == "en"
			&& GamerFarm.Config.ConfigStore.LanguageFromComputer == null);
	} finally {
		GamerFarm.Config.SystemLanguage.Probe = realProbe;
		GamerFarm.Config.SetupChoices.StartWithWindows = realStartup;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		try {
			Directory.Delete(tmpRoot, true);
		} catch {
			// best effort
		}
	}
}

// ── DLC rule 8: a real DLC can be nearly all of a small game - only another game's page is "the whole game" ───────
internal static void Block145() {
	const GamerFarm.Core.DlcAchievements.Hold None = GamerFarm.Core.DlcAchievements.Hold.None;
	const GamerFarm.Core.DlcAchievements.Hold NotOwned = GamerFarm.Core.DlcAchievements.Hold.NotOwned;
	GamerFarm.Core.DlcAchievements.Hold HoldOf(GamerFarm.Core.DlcAchievements.Map m, string name, params uint[] owned) =>
		GamerFarm.Core.DlcAchievements.HoldOf(m, name, new HashSet<uint>(owned));

	// 20 achievements: 2 the game's own, 18 a story DLC's (positions 2-19). Rule 7 took any 18 of 20 as another game's
	// copy, held nothing, and an account without the DLC had its 18 unlocked.
	List<GamerFarm.Core.DlcAchievements.Entry> small = [.. Enumerable.Range(0, 20).Select(static i => new GamerFarm.Core.DlcAchievements.Entry($"S_{i}", $"Story {i}", "Do a thing.", false))];
	GamerFarm.Core.DlcAchievements.Map Small(int total, string type, uint storeApp = 81) => GamerFarm.Core.DlcAchievements.Assemble(80, "Small Game", small,
		GamerFarm.Core.DlcAchievements.Merge(80, [new(81, storeApp, "Small Game - The Long Story", total,
			[.. Enumerable.Range(20 - total, Math.Min(10, total)).Select(static i => $"Story {i}")], Type: type)], "Small Game"), 1, 1, DateTime.UtcNow);

	GamerFarm.Core.DlcAchievements.Map story = Small(18, "dlc");
	Check("dlc rule 8: an 18-achievement DLC page in a 20-achievement game is a DLC - its 18 held without it, the game's own 2 not",
		(story.Owners.Count == 18) && story.StoreSays && (HoldOf(story, "S_2") == NotOwned) && (HoldOf(story, "S_19") == NotOwned)
		&& (HoldOf(story, "S_0") == None) && (HoldOf(story, "S_1") == None) && (HoldOf(story, "S_10", 81) == None),
		$"{story.Owners.Count} held");
	GamerFarm.Core.DlcAchievements.Map allDlc = Small(20, "DLC");
	Check("dlc rule 8: a DLC page with every achievement (a game with none of its own) holds them all without it",
		(allDlc.Owners.Count == 20) && (HoldOf(allDlc, "S_0") == NotOwned), $"{allDlc.Owners.Count} held");

	// A DLC the store sends to a game's page, as Call of Duty's Modern Warfare II: nearly all of a launcher-like game is
	// still a DLC; only all of it is another game's.
	GamerFarm.Core.DlcAchievements.Map sent = Small(18, "game", 3595230);
	GamerFarm.Core.DlcAchievements.Map sentWhole = Small(20, "game", 3595230);
	Check("dlc rule 8: a DLC sent to a game's page - 18 of 20 held; all 20 is another game's and holds nothing",
		(sent.Owners.Count == 18) && (HoldOf(sent, "S_5") == NotOwned) && (GamerFarm.Core.DlcAchievements.HoldOf(sent, "S_5", GamerFarm.Core.DlcAchievements.OwnedGroups(sent, static id => id == 3595230)) == None)
		&& (sentWhole.Owners.Count == 0) && (sentWhole.Groups.Count == 0), $"{sent.Owners.Count}, {sentWhole.Owners.Count}");

	Check("dlc rule 8: the line by the page's type - never for a DLC page, all of it for another type, all but a tenth unknown",
		!GamerFarm.Core.DlcAchievements.WholeGame(18, 20, "dlc") && !GamerFarm.Core.DlcAchievements.WholeGame(20, 20, "DLC")
		&& !GamerFarm.Core.DlcAchievements.WholeGame(500, 20, "dlc")
		&& !GamerFarm.Core.DlcAchievements.WholeGame(19, 20, "game") && GamerFarm.Core.DlcAchievements.WholeGame(20, 20, "game")
		&& GamerFarm.Core.DlcAchievements.WholeGame(15, 15, "game") && GamerFarm.Core.DlcAchievements.WholeGame(18, 20, "")
		&& !GamerFarm.Core.DlcAchievements.WholeGame(17, 20, "") && !GamerFarm.Core.DlcAchievements.WholeGame(0, 0, "game"));

	// Two ids for one DLC: one of them a DLC page is enough to make it one.
	List<GamerFarm.Core.DlcAchievements.Dlc> joined = GamerFarm.Core.DlcAchievements.Merge(80, [
		new(82, 90, "Small Game - Pack", 18, ["Story 2"], Type: "game"), new(90, 90, "Small Game - Pack", 18, ["Story 2"], Type: "dlc")], "Small Game");
	Check("dlc rule 8: the type goes with the DLC through the merge, a DLC page's winning",
		(joined.Count == 1) && (joined[0].Type == "dlc") && joined[0].Ids.SequenceEqual([82u, 90u])
		&& (GamerFarm.Core.DlcAchievements.Join(new(1, [1], "", 0, [], Type: ""), new(2, [2], "", 0, [], Type: "game")).Type == "game"),
		string.Join(",", joined.Select(static d => d.Type)));

	GamerFarm.Core.DlcAchievements.Map rule7 = new() { App = 80, BuiltAt = DateTime.UtcNow, Rule = 7, Names = ["s_0"] };
	Check("dlc rule 8: the rules moved on - a map built under rule 7 is built again",
		(GamerFarm.Core.DlcAchievements.RuleNow == 8) && GamerFarm.Core.DlcAchievements.Stale(rule7) && !GamerFarm.Core.DlcAchievements.Stale(story));
}

// ── accounts: removing one deletes its own files, in any case, and nobody else's ───────────────────────────────
internal static async Task Block146Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-rmfiles-" + Guid.NewGuid().ToString("N"));
	string cfg = Path.Combine(tmpRoot, "config");
	Directory.CreateDirectory(Path.Combine(cfg, "state", "history"));
	Directory.CreateDirectory(Path.Combine(cfg, "tokens"));
	Directory.CreateDirectory(Path.Combine(cfg, "authenticators"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		void Put(string rel) => File.WriteAllText(Path.Combine(cfg, rel), "{}");
		bool Has(string rel) => File.Exists(Path.Combine(cfg, rel));

		// main's own, written under several spellings of its name.
		string[] mains = ["state/human-Main.json", "state/cheevo-main.json", "state/overnight-MAIN.seen", "state/trades-announced-mAin.json",
			"state/queue-main.txt", "state/comments-Main.json", "tokens/main.token", "tokens/MAIN.access"];
		// Other accounts' whose names start (or end) the same, the app's own files, and main's authenticator.
		string[] others = ["state/human-main2.json", "state/human-main-alt.json", "state/hunt-mainx.json", "state/cheevo-xmain.json",
			"state/owner-ma.json", "tokens/main2.token", "tokens/main-alt.access", "state/lifetime.json", "state/lifetime-games.json",
			"state/dlc-achievements.json", "state/history/2026-10.json", "authenticators/main.maFile", "main2.json", "state/human-main.json.bak"];

		foreach (string rel in mains.Concat(others)) {
			Put(rel);
		}

		int gone = GamerFarm.Config.ConfigStore.DeleteAccountFiles("main");
		Check("remove files: all of main's own state and tokens go, whatever their case",
			(gone == mains.Length) && mains.All(r => !Has(r)), $"{gone} deleted, left: {string.Join(", ", mains.Where(Has))}");
		Check("remove files: an account whose name starts the same keeps its files, and so do the app's own and main's authenticator",
			others.All(Has), $"missing: {string.Join(", ", others.Where(r => !Has(r)))}");
		Check("remove files: a name that isn't one deletes nothing",
			(GamerFarm.Config.ConfigStore.DeleteAccountFiles("..") == 0) && (GamerFarm.Config.ConfigStore.DeleteAccountFiles("") == 0) && others.All(Has));
		Check("remove files: only exactly the name between start and end",
			GamerFarm.Config.ConfigStore.IsAccountFile("human-MAIN.json", "main", "human-", ".json")
			&& !GamerFarm.Config.ConfigStore.IsAccountFile("human-main2.json", "main", "human-", ".json")
			&& !GamerFarm.Config.ConfigStore.IsAccountFile("xhuman-main.json", "main", "human-", ".json")
			&& !GamerFarm.Config.ConfigStore.IsAccountFile("human-main.json.tmp", "main", "human-", ".json")
			&& !GamerFarm.Config.ConfigStore.IsAccountFile("human-main.seen", "main", "human-", ".json"));

		// Every per-account file the app writes is on the list, and no two starts can claim the same file.
		string src = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
		HashSet<string> written = [.. Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
			.SelectMany(static f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f),
				@"\$""([a-z0-9][a-z0-9-]*-)\{(?:Bot\.Name|bot\.Name|Name|bot|name|botName)\}(\.[a-zA-Z]+)""").Select(static m => m.Groups[1].Value + "|" + m.Groups[2].Value))
			.Where(static k => k != "netlog-|.txt")];   // the network log, beside the app - a log, not state
		HashSet<string> listed = [.. GamerFarm.Config.ConfigStore.AccountFiles.Where(static f => f.Dir == "state").Select(static f => f.Start + "|" + f.End)];
		var starts = GamerFarm.Config.ConfigStore.AccountFiles.Where(static f => f.Start.Length > 0).ToList();
		Check("remove files: every per-account state file the app writes is deleted with the account",
			(written.Count >= 18) && written.IsSubsetOf(listed), $"{written.Count} found, not listed: {string.Join(", ", written.Except(listed))}");
		Check("remove files: no start is the start of another (one file, one kind)",
			!starts.Any(a => starts.Any(b => (a != b) && (a.Dir == b.Dir) && b.Start.StartsWith(a.Start, StringComparison.OrdinalIgnoreCase))));

		// The real thing: removed, added back as "MIXED", and the backup has each file once.
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		await mgr.AddAsync("mixed", new GamerFarm.Config.BotConfig { Enabled = false });
		Put("state/human-mixed.json");
		Put("state/hunt-Mixed.json");
		Put("state/human-mixed2.json");
		bool removed = await mgr.RemoveAsync("MIXED");
		Check("remove: the account's state goes with it, another account's stays",
			removed && !Has("mixed.json") && !Has("state/human-mixed.json") && !Has("state/hunt-Mixed.json") && Has("state/human-mixed2.json"));
		await mgr.AddAsync("MIXED", new GamerFarm.Config.BotConfig { Enabled = false });
		Put("state/human-MIXED.json");
		GamerFarm.Core.Backup.Inspection back = GamerFarm.Core.Backup.Inspect(GamerFarm.Core.Backup.Create());
		Check("remove: added back in another case, the backup still restores", back.Ok && back.Accounts.Contains("MIXED"), back.Error ?? "");
		await mgr.RemoveAsync("MIXED");
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;

		try {
			Directory.Delete(tmpRoot, true);
		} catch (IOException) {
		}
	}
}

// ── user count: the hourly ping to gamer.mom, never the real network here ────────────────────────────────
internal static async Task Block147Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	string? realPingUrl = Environment.GetEnvironmentVariable("GAMERFARM_PING_URL");
	string ucRoot = Path.Combine(Path.GetTempPath(), "nf-usercount-" + Guid.NewGuid().ToString("N"));
	string ucOther = Path.Combine(Path.GetTempPath(), "nf-usercount-b-" + Guid.NewGuid().ToString("N"));
	Type uc = typeof(GamerFarm.Core.UserCount);
	bool wasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;

	try {
		Environment.SetEnvironmentVariable("GAMERFARM_PING_URL", null);
		GamerFarm.Config.ConfigStore.UseRoot(ucRoot);
		GamerFarm.Config.ConfigStore.SaveGlobal(new GamerFarm.Config.GlobalConfig());

		// The install id: made once, 32 lowercase hex, kept in state/ and nowhere else.
		Check("user count: no id until one is needed", !File.Exists(GamerFarm.Core.UserCount.IdPath));
		string id = GamerFarm.Core.UserCount.InstallId();
		Check("user count: the install id is 32 lowercase hex", (id.Length == 32) && id.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f'), id.Length.ToString());
		Check("user count: asked again it's the same id, kept on disk", (GamerFarm.Core.UserCount.InstallId() == id) && (File.ReadAllText(GamerFarm.Core.UserCount.IdPath).Trim() == id));
		Check("user count: the id isn't in the settings file", !File.ReadAllText(GamerFarm.Config.ConfigStore.GlobalPath).Contains(id, StringComparison.Ordinal));

		string? Kind(string rel) => (string?) typeof(GamerFarm.Core.Backup).GetMethod("Kind", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(null, [rel]);
		byte[] zip = GamerFarm.Core.Backup.Create();
		GamerFarm.Core.Backup.Inspection look = GamerFarm.Core.Backup.Inspect(zip);
		bool idInZip = false;
		using (var za = new System.IO.Compression.ZipArchive(new MemoryStream(zip))) {
			foreach (var entry in za.Entries) {
				using var sr = new StreamReader(entry.Open());
				idInZip |= sr.ReadToEnd().Contains(id, StringComparison.Ordinal);
			}
		}
		Check("user count: the id isn't in a backup (another PC restoring it gets its own)", look.Ok && (Kind("state/install-id.txt") == null)
			&& !look.Files.Any(f => f.Contains("install-id", StringComparison.Ordinal)) && !idInZip, string.Join(",", look.Files));

		GamerFarm.Config.ConfigStore.UseRoot(ucOther);
		Check("user count: another install makes its own id", GamerFarm.Core.UserCount.InstallId() is { } other && (other != id) && GamerFarm.Core.UserCount.IsId(other));
		File.WriteAllText(GamerFarm.Core.UserCount.IdPath, "not an id\n");
		Check("user count: a spoilt id file gets a fresh id", GamerFarm.Core.UserCount.IsId(GamerFarm.Core.UserCount.InstallId())
			&& GamerFarm.Core.UserCount.IsId(File.ReadAllText(GamerFarm.Core.UserCount.IdPath).Trim()));
		GamerFarm.Config.ConfigStore.UseRoot(ucRoot);

		// What's sent: the id, the version, the platform and how many accounts are signed in - nothing else.
		using (System.Text.Json.JsonDocument body = System.Text.Json.JsonDocument.Parse(GamerFarm.Core.UserCount.Body())) {
			string[] keys = [.. body.RootElement.EnumerateObject().Select(p => p.Name)];
			Check("user count: the body is the id, the version, the platform and the accounts signed in, nothing else", keys.SequenceEqual(["id", "v", "os", "a"])
				&& (body.RootElement.GetProperty("id").GetString() == id) && (body.RootElement.GetProperty("v").GetString() == GamerFarm.Build.Version)
				&& new[] { "windows", "linux", "mac", "docker" }.Contains(body.RootElement.GetProperty("os").GetString())
				&& (body.RootElement.GetProperty("a").ValueKind == System.Text.Json.JsonValueKind.Number)
				&& (body.RootElement.GetProperty("a").GetInt32() == GamerFarm.Core.UserCount.SignedIn()), string.Join(",", keys));
		}
		int SentA(int n) {
			using System.Text.Json.JsonDocument b = System.Text.Json.JsonDocument.Parse(GamerFarm.Core.UserCount.Body(n));
			return b.RootElement.GetProperty("a").GetInt32();
		}
		Check("user count: the accounts signed in go as a plain number", SentA(3) == 3 && SentA(0) == 0 && SentA(1000) == 1000
			&& GamerFarm.Core.UserCount.Body(3).Contains("\"a\":3", StringComparison.Ordinal), GamerFarm.Core.UserCount.Body(3));
		Check("user count: the accounts signed in are kept to 0..1000", SentA(-5) == 0 && SentA(1001) == 1000 && SentA(int.MaxValue) == 1000 && SentA(int.MinValue) == 0);
		Check("user count: nothing about an account but the number (no names, no ids)", !GamerFarm.Core.UserCount.Body(2).Contains("765611", StringComparison.Ordinal)
			&& (System.Text.Json.JsonDocument.Parse(GamerFarm.Core.UserCount.Body(2)).RootElement.EnumerateObject().Count() == 4));
		Check("user count: Windows says windows", !OperatingSystem.IsWindows() || (GamerFarm.Core.UserCount.Os == "windows"));
		Check("user count: HTTPS to gamer.mom", GamerFarm.Core.UserCount.Endpoint == "https://gamer.mom/api/farm/ping" && GamerFarm.Core.UserCount.Target == GamerFarm.Core.UserCount.Endpoint);
		Check("farm API: every call goes to https://gamer.mom/api/farm/ - the ping, the sets, the swaps and the swap proof",
			GamerFarm.Core.SetShare.Endpoint == "https://gamer.mom/api/farm/sets" && GamerFarm.Core.CardExchange.Endpoint == "https://gamer.mom/api/farm/swap"
			&& GamerFarm.Core.CardExchange.ProofUrl == "https://gamer.mom/api/farm/swap/proof"
			&& new[] { GamerFarm.Core.UserCount.Endpoint, GamerFarm.Core.SetShare.Endpoint, GamerFarm.Core.CardExchange.Endpoint, GamerFarm.Core.CardExchange.ProofUrl }
				.All(static u => new Uri(u).Host == "gamer.mom"));
		Environment.SetEnvironmentVariable("GAMERFARM_PING_URL", "https://example.com/steal");
		Check("user count: a test address that isn't this PC is ignored", GamerFarm.Core.UserCount.Target == GamerFarm.Core.UserCount.Endpoint);
		Environment.SetEnvironmentVariable("GAMERFARM_PING_URL", "http://127.0.0.1:9/api/farm/ping");
		Check("user count: a test address on this PC is used (the browser test's stub)", GamerFarm.Core.UserCount.Target == "http://127.0.0.1:9/api/farm/ping");
		Environment.SetEnvironmentVariable("GAMERFARM_PING_URL", null);

		// The answer.
		GamerFarm.Core.UserCount.Counts? Reply(string json) => GamerFarm.Core.UserCount.ParseReply(System.Net.HttpStatusCode.OK, json);
		Check("user count: reads the copies and the Steam accounts", Reply("""{"users":212,"accounts":1240}""") is { Users: 212, Accounts: 1240 });
		Check("user count: an older gamer.mom (no accounts) - the copies, the accounts unknown", Reply("""{"users":212}""") is { Users: 212, Accounts: null });
		Check("user count: accounts without copies are still read", Reply("""{"accounts":1240}""") is { Users: null, Accounts: 1240 });
		Check("user count: accounts that aren't a whole number above 0 are unknown", Reply("""{"users":212,"accounts":0}""") is { Users: 212, Accounts: null }
			&& Reply("""{"users":212,"accounts":"1240"}""") is { Accounts: null } && Reply("""{"users":212,"accounts":2.5}""") is { Accounts: null }
			&& Reply("""{"users":212,"accounts":-4}""") is { Accounts: null } && Reply("""{"users":212,"accounts":null}""") is { Accounts: null });
		Check("user count: bad JSON is unknown", Reply("<html>oops") == null);
		Check("user count: a number that isn't one is unknown", Reply("""{"users":"212"}""") == null
			&& Reply("""{"users":2.5}""") == null && Reply("""{"users":0}""") == null && Reply("""{"users":0,"accounts":0}""") == null
			&& Reply("""[212]""") == null && Reply("""{"count":212}""") == null);
		Check("user count: anything but a 200 is unknown", GamerFarm.Core.UserCount.ParseReply(System.Net.HttpStatusCode.ServiceUnavailable, """{"users":212,"accounts":1240}""") == null
			&& GamerFarm.Core.UserCount.ParseReply(System.Net.HttpStatusCode.NoContent, "") == null);

		// The ping itself, through a fake handler.
		FakePing Answer(System.Net.HttpStatusCode code, string text) =>
			new((_, _) => Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(text) }));
		GamerFarm.Config.GlobalConfig on = new(), off = new() { CountMeAsUser = false };
		Check("user count: Count me as a user is on by default", on.CountMeAsUser);

		GamerFarm.Core.UserCount.Forget();
		FakePing silent = Answer(System.Net.HttpStatusCode.OK, """{"users":212,"accounts":1240}""");
		using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(silent)) {
			bool sent = await GamerFarm.Core.UserCount.PingAsync(http, off);
			Check("user count: off sends nothing at all", !sent && (silent.Calls == 0));
		}

		FakePing good = Answer(System.Net.HttpStatusCode.OK, """{"users":212,"accounts":1240}""");
		using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(good)) {
			bool ok = await GamerFarm.Core.UserCount.PingAsync(http, on);
			Check("user count: a good answer is kept", ok && (good.Calls == 1) && (GamerFarm.Core.UserCount.Accounts(on, DateTime.UtcNow) == 1240)
				&& (GamerFarm.Core.UserCount.Current(on, DateTime.UtcNow) is { Users: 212, Accounts: 1240 }));
			Check("user count: one POST of JSON to gamer.mom, as gamer.farm/<version>", (good.Method == "POST") && (good.Url == GamerFarm.Core.UserCount.Endpoint)
				&& (good.ContentType == "application/json") && (good.UserAgent == "gamer.farm/" + GamerFarm.Build.Version) && good.Body.Contains(id, StringComparison.Ordinal)
				&& good.Body.Contains("\"a\":", StringComparison.Ordinal),
				$"{good.Method} {good.Url} {good.ContentType} {good.UserAgent} {good.Body.Length}");
		}
		Check("user count: off hides the count it has", GamerFarm.Core.UserCount.Current(off, DateTime.UtcNow) == null && GamerFarm.Core.UserCount.Accounts(off, DateTime.UtcNow) == null);

		GamerFarm.Core.UserCount.Forget();
		FakePing older = Answer(System.Net.HttpStatusCode.OK, """{"users":212}""");
		using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(older)) {
			bool ok = await GamerFarm.Core.UserCount.PingAsync(http, on);
			Check("user count: an older gamer.mom's answer is kept, with the accounts unknown (nothing shown)", ok
				&& (GamerFarm.Core.UserCount.Current(on, DateTime.UtcNow) is { Users: 212, Accounts: null }) && (GamerFarm.Core.UserCount.Accounts(on, DateTime.UtcNow) == null));
		}

		foreach ((string what, FakePing bad) in new[] {
			("bad JSON", Answer(System.Net.HttpStatusCode.OK, "not json {")),
			("a 503", Answer(System.Net.HttpStatusCode.ServiceUnavailable, """{"users":999}""")),
			("a 404", Answer(System.Net.HttpStatusCode.NotFound, "")),
			("no connection", new FakePing((_, _) => throw new HttpRequestException("no route"))) }) {
			GamerFarm.Core.UserCount.Forget();
			using HttpClient http = GamerFarm.Core.UserCount.MakeClient(bad);
			bool ok = await GamerFarm.Core.UserCount.PingAsync(http, on);
			Check($"user count: {what} is skipped quietly, once, and the count stays unknown", !ok && (bad.Calls == 1) && (GamerFarm.Core.UserCount.Current(on, DateTime.UtcNow) == null));
		}

		FakePing slow = new(async (_, ct) => { await Task.Delay(TimeSpan.FromSeconds(30), ct); return new HttpResponseMessage(System.Net.HttpStatusCode.OK); });
		using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(slow)) {
			Check("user count: the client gives up after 10 seconds", http.Timeout == TimeSpan.FromSeconds(10));
			http.Timeout = TimeSpan.FromMilliseconds(200);
			bool timeoutThrew = false, ok = true;
			try {
				ok = await GamerFarm.Core.UserCount.PingAsync(http, on);
			} catch (Exception) {
				timeoutThrew = true;
			}
			Check("user count: a timeout (a cancellation nobody asked for) doesn't escape", !timeoutThrew && !ok);
		}
		using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(Answer(System.Net.HttpStatusCode.OK, """{"users":5,"accounts":9}"""))) {
			using CancellationTokenSource closing = new();
			closing.Cancel();
			bool closeThrew = false;
			try {
				await GamerFarm.Core.UserCount.PingAsync(http, on, closing.Token);
			} catch (Exception) {
				closeThrew = true;
			}
			Check("user count: closing mid-ping doesn't throw either", !closeThrew);
		}

		// Stale counts are hidden.
		DateTime nowUtc = DateTime.UtcNow;
		GamerFarm.Core.UserCount.Remember(new(212, 1240), nowUtc.AddHours(-2));
		Check("user count: two hours old is still shown", GamerFarm.Core.UserCount.Accounts(on, nowUtc) == 1240);
		GamerFarm.Core.UserCount.Remember(new(212, 1240), nowUtc.AddHours(-3.5));
		Check("user count: older than three hours is hidden", GamerFarm.Core.UserCount.Current(on, nowUtc) == null && GamerFarm.Core.UserCount.Accounts(on, nowUtc) == null);
		TimeSpan[] pingGaps = [.. Enumerable.Range(0, 500).Select(_ => GamerFarm.Core.UserCount.NextGap())];
		Check("user count: an hour apart, give or take a few minutes", pingGaps.All(g => (g >= TimeSpan.FromMinutes(55)) && (g <= TimeSpan.FromMinutes(65))) && (pingGaps.Distinct().Count() > 10));

		string? langWas = GamerFarm.Config.Live.Global.Language;
		GamerFarm.Config.Live.Global.Language = "en";
		Check("user count: the Overview's line is the same sentence", GamerFarm.Core.UserCount.AccountsLine(1240) == "1,240 Steam accounts on gamer.farm"
			&& GamerFarm.Core.UserCount.AccountsLine(1) == "1 Steam account on gamer.farm");
		GamerFarm.Core.UserCount.Forget();
		Check("settings: Count me as a user says the accounts signed in go too, as a number only",
			GamerFarm.Config.Settings.FindGlobal("CountMeAsUser") is { } countMe && countMe.Tooltip.Contains("how many of your Steam accounts are signed in (just the number)", StringComparison.Ordinal));

		// Grouped the way each language writes a number - the same as the dashboard's toLocaleString.
		Check("numbers: English, Chinese, Japanese and Korean group with a comma", GamerFarm.Fmt.Grouped(1240, "en") == "1,240" && GamerFarm.Fmt.Grouped(1240, "zh-CN") == "1,240"
			&& GamerFarm.Fmt.Grouped(1240, "ja") == "1,240" && GamerFarm.Fmt.Grouped(1240, "ko") == "1,240" && GamerFarm.Fmt.Grouped(1234567, "en") == "1,234,567");
		Check("numbers: German, Portuguese and Turkish with a dot", GamerFarm.Fmt.Grouped(1240, "de") == "1.240" && GamerFarm.Fmt.Grouped(1240, "pt-BR") == "1.240"
			&& GamerFarm.Fmt.Grouped(1234567, "tr") == "1.234.567");
		Check("numbers: French with a narrow space, Russian with a space", GamerFarm.Fmt.Grouped(1240, "fr") == "1\u202F240" && GamerFarm.Fmt.Grouped(1234567, "ru") == "1\u00A0234\u00A0567");
		Check("numbers: Spanish and Polish leave four digits whole, group five", GamerFarm.Fmt.Grouped(1240, "es") == "1240" && GamerFarm.Fmt.Grouped(12400, "es") == "12.400"
			&& GamerFarm.Fmt.Grouped(1240, "pl") == "1240" && GamerFarm.Fmt.Grouped(12400, "pl") == "12\u00A0400");
		Check("numbers: small ones and an unknown language", GamerFarm.Fmt.Grouped(0, "de") == "0" && GamerFarm.Fmt.Grouped(999, "en") == "999"
			&& GamerFarm.Fmt.Grouped(1240, "xx") == "1,240" && GamerFarm.Fmt.Grouped(-1240, "en") == "-1,240");
		GamerFarm.Config.Live.Global.Language = "de";
		Check("numbers: the language picked is the one used", GamerFarm.Fmt.Grouped(1240) == "1.240" && GamerFarm.Core.UserCount.AccountsLine(1240).StartsWith("1.240 ", StringComparison.Ordinal),
			GamerFarm.Core.UserCount.AccountsLine(1240));
		GamerFarm.Config.Live.Global.Language = langWas;
		GamerFarm.Core.Loc.T("Steam accounts on gamer.farm");
		Check("settings: Count me as a user is there; the Discord profile card is gone (2.0.1)",
			(GamerFarm.Config.Settings.FindGlobal("CountMeAsUser") is { Kind: GamerFarm.Config.SettingKind.Bool, Advanced: false })
			&& new[] { "DiscordPresence", "DiscordPresenceAccounts", "DiscordFeatured", "DiscordSecondLine", "DiscordShowCounter", "DiscordShowAvatar", "DiscordShowTimer",
				"DiscordButton1", "DiscordButton2", "DiscordShowNames" }.All(static n => (GamerFarm.Config.Settings.FindGlobal(n) == null)
				&& (typeof(GamerFarm.Config.GlobalConfig).GetProperty(n) == null))
			&& (Type.GetType("GamerFarm.Core.DiscordPresence, gamerFarm") == null));

		// A config from before 2.0.1 with the Discord card's settings still loads, everything else as it was, and is written back
		// without them.
		GamerFarm.Config.GlobalConfig LoadOld(string json) {
			File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, json);
			return GamerFarm.Config.ConfigStore.LoadGlobal();
		}
		GamerFarm.Config.GlobalConfig withCard = LoadOld("""{ "StatusEveryMinutes": 7, "DiscordPresence": true, "DiscordShowNames": true, "DiscordSecondLine": 1, "DiscordButton1": "github", "DiscordFeatured": "main", "CountMeAsUser": false }""");
		Check("old config: the Discord card's settings from before 2.0.1 still load - the rest as it was", !GamerFarm.Config.ConfigStore.GlobalBroken
			&& (withCard.StatusEveryMinutes == 7) && !withCard.CountMeAsUser);
		GamerFarm.Config.ConfigStore.SaveGlobal(withCard);
		Check("old config: ...and are written back without them", !File.ReadAllText(GamerFarm.Config.ConfigStore.GlobalPath).Contains("DiscordPresence", StringComparison.Ordinal)
			&& !File.ReadAllText(GamerFarm.Config.ConfigStore.GlobalPath).Contains("DiscordSecondLine", StringComparison.Ordinal)
			&& (GamerFarm.Config.ConfigStore.LoadGlobal().StatusEveryMinutes == 7));
	} finally {
		GamerFarm.Core.UserCount.Forget();
		Environment.SetEnvironmentVariable("GAMERFARM_PING_URL", realPingUrl);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;
		GamerFarm.Log.Suppressed = wasSuppressed;

		foreach (string dir in new[] { ucRoot, ucOther }) {
			try {
				Directory.Delete(dir, true);
			} catch (IOException) {
				// a temp folder
			}
		}
	}
}

// ── web token: a failed mint waits 10 minutes (per account) before the next; renewing and re-minting still work ─────
internal static async Task Block148Async() {
	DateTime now = DateTime.UtcNow;
	GamerFarm.Core.Bot.TokenStep Step(bool rejected, string? access, DateTime? until, DateTime? failedAt) =>
		GamerFarm.Core.Bot.NextTokenStep(rejected, access, until, failedAt, now);
	const GamerFarm.Core.Bot.TokenStep Reuse = GamerFarm.Core.Bot.TokenStep.Reuse, Mint = GamerFarm.Core.Bot.TokenStep.Mint, Wait = GamerFarm.Core.Bot.TokenStep.Wait;

	Check("web token: the wait after a failed mint is 10 minutes", GamerFarm.Core.Bot.MintRetryAfter == TimeSpan.FromMinutes(10));
	Check("web token: one with hours left is reused, no mint", Step(false, "tok", now.AddHours(20), null) == Reuse);
	Check("web token: ...even just after a failed mint", Step(false, "tok", now.AddHours(20), now.AddMinutes(-1)) == Reuse);
	Check("web token: 5 minutes before it runs out it's renewed", Step(false, "tok", now.AddMinutes(4), null) == Mint && Step(false, "tok", now.AddMinutes(6), null) == Reuse);
	Check("web token: none held, or run out - a mint", Step(false, null, null, null) == Mint && Step(false, "tok", now.AddMinutes(-1), null) == Mint);
	Check("web token: one Steam turned away (the login bounce, help site included) is re-minted at once", Step(true, "tok", now.AddHours(20), null) == Mint);
	Check("web token: a mint that failed 3 minutes ago - no new try, renewing or re-minting",
		Step(false, "tok", now.AddMinutes(4), now.AddMinutes(-3)) == Wait && Step(true, "tok", now.AddHours(20), now.AddMinutes(-3)) == Wait
		&& Step(false, null, null, now.AddMinutes(-3)) == Wait);
	Check("web token: 10 minutes after the failure it tries again", Step(false, "tok", now.AddMinutes(4), now.AddMinutes(-10)) == Mint
		&& Step(true, "tok", now.AddHours(20), now.AddMinutes(-11)) == Mint && Step(false, null, null, now.AddMinutes(-9.9)) == Wait);
	Check("web token: while waiting, a token with minutes left keeps being used", GamerFarm.Core.Bot.HeldWhileWaiting(false, "tok", now.AddMinutes(4), now) == "tok");
	Check("web token: ...but not one that ran out, one Steam turned away, or none",
		GamerFarm.Core.Bot.HeldWhileWaiting(false, "tok", now.AddMinutes(-1), now) == null && GamerFarm.Core.Bot.HeldWhileWaiting(true, "tok", now.AddHours(20), now) == null
		&& GamerFarm.Core.Bot.HeldWhileWaiting(false, null, null, now) == null);

	// On an account: per account, and a sign-in since lifts it.
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tokRoot = Path.Combine(Path.GetTempPath(), "nf-minttest-" + Guid.NewGuid().ToString("N"));
	bool wasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;

	try {
		GamerFarm.Config.ConfigStore.UseRoot(tokRoot);
		const BindingFlags I = BindingFlags.Instance | BindingFlags.NonPublic;
		var failing = new GamerFarm.Core.Bot("minttest-a", new GamerFarm.Config.BotConfig());
		var other = new GamerFarm.Core.Bot("minttest-b", new GamerFarm.Config.BotConfig());
		Check("web token: nothing held back before anything failed", failing.MintRetryAt == null && other.MintRetryAt == null);
		long gen = (long) typeof(GamerFarm.Core.Bot).GetField("_tokenGeneration", I)!.GetValue(failing)!;
		typeof(GamerFarm.Core.Bot).GetMethod("NoteMintFailed", I)!.Invoke(failing, [gen, now]);
		Check("web token: a failed mint holds that account back 10 minutes", failing.MintRetryAt == now + TimeSpan.FromMinutes(10), failing.MintRetryAt?.ToString("O") ?? "none");
		Check("web token: ...only that account", other.MintRetryAt == null);
		typeof(GamerFarm.Core.Bot).GetMethod("ReplaceTokens", I)!.Invoke(failing, ["a-new-refresh-token", null]);
		Check("web token: a sign-in since (new tokens) lifts the wait", failing.MintRetryAt == null);
		typeof(GamerFarm.Core.Bot).GetMethod("NoteMintFailed", I)!.Invoke(failing, [(long) typeof(GamerFarm.Core.Bot).GetField("_tokenGeneration", I)!.GetValue(failing)!, now]);
		typeof(GamerFarm.Core.Bot).GetMethod("ClearMintFailed", I)!.Invoke(failing, null);
		Check("web token: a mint that works lifts it too", failing.MintRetryAt == null);

		// The real path, on an account that looks signed in but isn't connected - nothing can reach Steam. The first ask tries
		// a mint, which fails; the next asks, straight after, don't try again.
		var offline = new GamerFarm.Core.Bot("minttest-c", new GamerFarm.Config.BotConfig());
		typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(offline, GamerFarm.Core.BotState.Online);
		typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(offline, 76561197960265729UL);
		typeof(GamerFarm.Core.Bot).GetField("_refreshToken", I)!.SetValue(offline, "not-a-real-token");
		MethodInfo get = typeof(GamerFarm.Core.Bot).GetMethod("GetAccessTokenAsync", I)!;
		Task<string?> first = (Task<string?>) get.Invoke(offline, [false])!;
		bool firstDone = await Task.WhenAny(first, Task.Delay(TimeSpan.FromSeconds(90))) == first;
		DateTime? retryAt = offline.MintRetryAt;
		Check("web token: a mint that fails gives no token, and holds the next back", firstDone && (first.Result == null) && (retryAt != null)
			&& (retryAt > DateTime.UtcNow.AddMinutes(9)), $"done {firstDone}, retry at {retryAt:O}");
		System.Diagnostics.Stopwatch quick = System.Diagnostics.Stopwatch.StartNew();
		bool noneTried = true;
		for (int i = 0; i < 20; i++) {
			noneTried &= (await (Task<string?>) get.Invoke(offline, [i % 2 == 0])!) == null;
		}
		Check("web token: 20 more asks straight after (renewing and re-minting) don't try again", noneTried && (offline.MintRetryAt == retryAt)
			&& (quick.Elapsed < TimeSpan.FromSeconds(2)), $"{quick.Elapsed.TotalMilliseconds:0}ms, retry at {offline.MintRetryAt:O}");
		typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(offline, GamerFarm.Core.BotState.Stopped);
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Log.Suppressed = wasSuppressed;

		try {
			Directory.Delete(tokRoot, true);
		} catch (IOException) {
			// a temp folder
		}
	}
}

// ── user count: only switching it on brings the ping forward; no test copy ever pings gamer.mom ─────────────────────
internal static void Block149() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	Type uc = typeof(GamerFarm.Core.UserCount);
	FieldInfo stopField = uc.GetField("_stop", S)!, nextField = uc.GetField("_next", S)!, wasOnField = uc.GetField("_wasOn", S)!;
	object? stopBefore = stopField.GetValue(null), nextBefore = nextField.GetValue(null), wasOnBefore = wasOnField.GetValue(null);
	string? pingUrlBefore = Environment.GetEnvironmentVariable("GAMERFARM_PING_URL");

	try {
		// Running (a stop handle there, as Start leaves it - nothing is started here), the next ping an hour away.
		Environment.SetEnvironmentVariable("GAMERFARM_PING_URL", null);
		using CancellationTokenSource running = new();
		stopField.SetValue(null, running);
		GamerFarm.Core.UserCount.Forget();
		DateTime now = DateTime.UtcNow;
		void HourAway() => nextField.SetValue(null, now.AddHours(1));

		HourAway();
		GamerFarm.Core.UserCount.Nudge(false, now);
		bool switchedOn = GamerFarm.Core.UserCount.Nudge(true, now);
		Check("user count: switching Count me as a user on brings the ping forward (1-3 minutes)", switchedOn
			&& (DateTime) nextField.GetValue(null)! <= DateTime.UtcNow.AddMinutes(3));

		// The dashboard runs it on every save, for every setting: it was on already, so nothing moves - with gamer.mom not
		// answering, every save used to send another ping.
		int moved = 0;
		for (int i = 0; i < 5; i++) {
			HourAway();
			moved += GamerFarm.Core.UserCount.Nudge(true, now) ? 1 : 0;
		}
		Check("user count: saving other settings with it on doesn't send another ping", (moved == 0) && ((DateTime) nextField.GetValue(null)! == now.AddHours(1)), $"{moved} moved");

		HourAway();
		GamerFarm.Core.UserCount.Nudge(false, now);
		Check("user count: switched off, nothing is brought forward", (DateTime) nextField.GetValue(null)! == now.AddHours(1));
		GamerFarm.Core.UserCount.Remember(new(212, 1240), now);
		Check("user count: switched back on with a count still showing, nothing is brought forward", !GamerFarm.Core.UserCount.Nudge(true, now)
			&& ((DateTime) nextField.GetValue(null)! == now.AddHours(1)));
		GamerFarm.Core.UserCount.Forget();
		GamerFarm.Core.UserCount.Nudge(false, now);
		Check("user count: off and on again (no count), it's brought forward again", GamerFarm.Core.UserCount.Nudge(true, now));
	} finally {
		stopField.SetValue(null, stopBefore);
		nextField.SetValue(null, nextBefore);
		wasOnField.SetValue(null, wasOnBefore);
		GamerFarm.Core.UserCount.Forget();
		Environment.SetEnvironmentVariable("GAMERFARM_PING_URL", pingUrlBefore);
	}

	// Every config a test script or workflow writes switches the ping off, and the CI runs and test containers point it at a
	// dead port here as well - a test run never counts itself on gamer.mom. (The browser test points it at its stub.)
	string repo = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..");
	string workflows = Path.Combine(repo, ".github", "workflows");
	IEnumerable<string> scripts = Directory.GetFiles(Path.Combine(repo, "tests"), "*.sh")
		.Concat(Directory.GetFiles(Path.Combine(repo, "tools", "release-tests"), "*.ps1"))
		.Concat(Directory.Exists(workflows) ? Directory.GetFiles(workflows, "*.yml") : []);
	System.Text.RegularExpressions.Regex configLiteral = new(@"WebPort[\\""`']*\s*:");
	System.Text.RegularExpressions.Regex pingOff = new(@"CountMeAsUser[\\""`']*\s*:\s*false");
	List<string> counting = [];
	int literals = 0;
	foreach (string file in scripts) {
		string[] lines = File.ReadAllLines(file);
		for (int i = 0; i < lines.Length; i++) {
			if (configLiteral.IsMatch(lines[i]) && !lines[i].Contains("grep", StringComparison.Ordinal)) {
				literals++;
				if (!pingOff.IsMatch(lines[i])) {
					counting.Add($"{Path.GetFileName(file)}:{i + 1}");
				}
			}
		}
	}
	string install = File.ReadAllText(Path.Combine(repo, "tools", "release-tests", "install.ps1"));
	Check("user count: every config a test writes has Count me as a user off", (literals >= 10) && (counting.Count == 0)
		&& install.Contains("-NotePropertyName CountMeAsUser -NotePropertyValue $false", StringComparison.Ordinal),
		$"{literals} configs, on in: {string.Join(", ", counting)}");

	const string deadPort = "GAMERFARM_PING_URL: http://127.0.0.1:9/api/farm/ping";
	string Read(params string[] parts) => File.ReadAllText(Path.Combine([repo, .. parts])).Replace("\r\n", "\n");
	bool workflowsChecked = !Directory.Exists(workflows) || (Read(".github", "workflows", "linux.yml").Contains("\nenv:\n  " + deadPort + "\n", StringComparison.Ordinal)
		&& Read(".github", "workflows", "macos.yml").Contains("\nenv:\n  " + deadPort + "\n", StringComparison.Ordinal)
		&& Read(".github", "workflows", "linux.yml").Contains("docker run -d --name nf --init -e GAMERFARM_WEB_PASSWORD=a-long-test-password-123 -e TZ=Europe/London -e GAMERFARM_PING_URL ", StringComparison.Ordinal));
	Check("user count: the CI runs, their Docker container and the compose test ping a dead port here, not gamer.mom", workflowsChecked
		&& Read("tests", "docker-compose.sh").Contains("      " + deadPort + "\n", StringComparison.Ordinal)
		&& Read("tests", "update-from-release.sh").Contains("GAMERFARM_PING_URL=\"http://127.0.0.1:9/api/farm/ping\"", StringComparison.Ordinal)
		&& Read("tools", "release-tests", "update-from-release.ps1").Contains("$env:GAMERFARM_PING_URL = 'http://127.0.0.1:9/api/farm/ping'", StringComparison.Ordinal));
}
}
