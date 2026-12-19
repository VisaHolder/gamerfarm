using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── Telegram and Discord in the log: "… and N more" counts the reply, not the log file's cut of it ───────────────────
internal static void Block190() {
	MethodInfo echo = typeof(GamerFarm.Core.Notifier).GetMethod("EchoToLog", BindingFlags.NonPublic | BindingFlags.Static)!;
	long seq = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
	string reply = string.Join("\n", Enumerable.Range(1, 250).Select(static i => $"line {i}"));
	echo.Invoke(null, ["status", reply, "echo-count"]);
	List<Log.Entry> echoed = [.. Log.Since(seq).Where(static e => e.Source == "echo-count")];
	Check("echo: 250 lines, 40 on screen, '… and 210 more' - not 161",
		(echoed.Count == 41) && (echoed[^1].Text == "  ... and 210 more line(s)"), echoed.LastOrDefault()?.Text ?? "");

	long seq2 = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
	echo.Invoke(null, ["status", "one\n\ntwo", "echo-short"]);
	Check("echo: a short reply has no 'more' line", Log.Since(seq2).Count(static e => e.Source == "echo-short") == 2);
}

// ── table widths: the emoji a terminal draws two wide ─────────────────────────────────────────────────────────────
internal static void Block191() {
	string[] wide = ["✅", "❌", "⚡", "⭐", "⌛", "⏳", "☔", "♈", "⚽", "⛔", "❓", "➕", "⭕", "\U0001F7E0", "\U0001F7EB"];
	string narrow = string.Join(" ", wide.Where(static w => Columns.Width(w) != 2).Select(static w => $"U+{char.ConvertToUtf32(w, 0):X4}"));
	Check("columns: the BMP emoji and the coloured circles are two wide", narrow.Length == 0, narrow);
	Check("columns: a flag is one picture, two wide", Columns.Width("\U0001F1FA\U0001F1F8") == 2 && Columns.Width("\U0001F1FA\U0001F1F8\U0001F1E9\U0001F1EA") == 4);
	Check("columns: a narrow symbol asked for as a picture is two wide, as text one", Columns.Width("☠️") == 2 && Columns.Width("☠") == 1);
	Check("columns: plain text and the symbols around them stay one wide", Columns.Width("ab") == 2 && Columns.Width("→") == 1 && Columns.Width("◆") == 1);
	Check("columns: padding a row with one in it ends where the rest do", Columns.Width(Columns.PadRight("✅ ok", 8)) == 8);
}

// ── stats: the hour bars add up to the totals line; the daily summary counts cards from the last summary ──────────────
internal static void Block192() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-stathours-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	_ = GamerFarm.Stats.Recent(1);   // loaded first, so what goes in below isn't read over
	var cache = (List<GamerFarm.Stats.Event>) typeof(GamerFarm.Stats).GetField("Cache", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
	Type dr = typeof(GamerFarm.Core.DailyReport);
	FieldInfo stateField = dr.GetField("_state", BindingFlags.NonPublic | BindingFlags.Static)!;
	object savedState = stateField.GetValue(null)!;
	DateTime now = DateTime.UtcNow;
	List<GamerFarm.Stats.Event> added = [
		new(now.AddHours(-24).AddSeconds(30), GamerFarm.Stats.KindCard, "hrs-a"),
		new(now.AddHours(-24).AddSeconds(40), GamerFarm.Stats.KindComment, "hrs-a"),
		new(now.AddHours(-24).AddSeconds(-30), GamerFarm.Stats.KindCard, "hrs-a"),
		new(now.AddHours(-20), GamerFarm.Stats.KindCard, "hrs-a"),
		new(now.AddHours(-1), GamerFarm.Stats.KindCard, "hrs-a"),
		new(now.AddHours(-1), GamerFarm.Stats.KindComment, "hrs-a")
	];

	try {
		lock (cache) {
			cache.AddRange(added);
		}

		List<(DateTime Hour, int Cards, int Comments)> bars = GamerFarm.Stats.ByHour(24);
		(int cards, int comments) = GamerFarm.Stats.Totals(24);
		Check("stats: the hour bars add up to the totals for the same hours - the window's first part-hour is a bar too",
			(bars.Sum(static b => b.Cards) == cards) && (bars.Sum(static b => b.Comments) == comments) && (bars.Count == 25),
			$"bars {bars.Sum(static b => b.Cards)}/{bars.Sum(static b => b.Comments)}, totals {cards}/{comments}, {bars.Count} bars");

		// The summary 3 hours ago: one card and one comment since, not the day's three cards.
		object fresh = Activator.CreateInstance(savedState.GetType())!;
		savedState.GetType().GetProperty("LastAt")!.SetValue(fresh, now.AddHours(-3));
		savedState.GetType().GetProperty("Lifetime")!.SetValue(fresh, new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["hrs-a"] = 0 });
		stateField.SetValue(null, fresh);
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		// Comments are shown when the install posts any (1.9.0: a count on disk, from an add-on).
		Directory.CreateDirectory(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state"));
		File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "comments-hrs-a.json"), """{"Posts":[]}""");
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		bots["hrs-a"] = new GamerFarm.Core.Bot("hrs-a", new GamerFarm.Config.BotConfig());
		MethodInfo build = dr.GetMethod("Build", BindingFlags.NonPublic | BindingFlags.Static)!;
		string Summary() {
			object built = build.Invoke(null, [mgr, false, now])!;

			return ((GamerFarm.Core.ReportCard) built.GetType().GetProperty("Card")!.GetValue(built)!).Text();
		}

		// The heading's own rule: the time alone today, with the date on another day.
		string SummaryAt(DateTime utc) => utc.ToLocalTime().Date == now.ToLocalTime().Date
			? utc.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)
			: utc.ToLocalTime().ToString("MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);

		string text = Summary();
		string row = text.ReplaceLineEndings("\n").Split('\n').FirstOrDefault(static l => l.Contains("hrs-a", StringComparison.Ordinal))?.Trim() ?? "";
		Check("summary: cards and comments counted from the last summary, like its hours and heading",
			row.Contains("1 card", StringComparison.Ordinal) && !row.Contains("cards", StringComparison.Ordinal)
			&& row.Contains("1 comment", StringComparison.Ordinal) && !row.Contains("comments", StringComparison.Ordinal)
			&& text.Contains($"since the daily summary at {SummaryAt(now.AddHours(-3))}", StringComparison.Ordinal), text);

		savedState.GetType().GetProperty("LastAt")!.SetValue(fresh, now.AddHours(-30));
		string late = Summary();
		string lateRow = late.ReplaceLineEndings("\n").Split('\n').FirstOrDefault(static l => l.Contains("hrs-a", StringComparison.Ordinal))?.Trim() ?? "";
		Check("summary: a summary late after the PC was off counts every card since the last one, past 24h too",
			lateRow.Contains("4 cards", StringComparison.Ordinal), late);
	} finally {
		lock (cache) {
			cache.RemoveAll(added.Contains);
		}

		stateField.SetValue(null, savedState);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── rep4rep points: an impossible balance is said to be one, not shown as if it were true ───────────────────────
internal static void Block193() {
	Check("rep4rep points: v1's answer read - and a negative pending one is still a balance (rep4rep sends -16 and the like)",
		(GamerFarm.Addons.Rep4Rep.Rep4RepApi.ReadUser("""{"data":{"points":12,"pendingPoints":-107}}""") == (12, -107)) && GamerFarm.Addons.Rep4Rep.Rep4RepAddon.Believable((12, -107)));
	Check("rep4rep points: negative spendable points, or points that aren't a number, are impossible",
		!GamerFarm.Addons.Rep4Rep.Rep4RepAddon.Believable(((int, int)?) (-5, 3)) && !GamerFarm.Addons.Rep4Rep.Rep4RepAddon.Believable(GamerFarm.Addons.Rep4Rep.Rep4RepApi.ReadUser("""{"data":{"points":"lots","pendingPoints":3}}""")));
	Check("rep4rep points: a 200 with an error and no balance (a bad key) is no answer", GamerFarm.Addons.Rep4Rep.Rep4RepApi.ReadUser("""{"error":"Invalid api token"}""") == null);
}

// ── 'dlc <account>': a game with no achievements at all is never uncertain ───────────────────────────────────────────
internal static void Block194() {
	var unsure = new GamerFarm.Core.DlcAchievements.Group { App = 4242, Ids = [4242], Name = "Some DLC", Unsure = GamerFarm.Core.DlcAchievements.Doubt.Delisted };
	var noAch = new GamerFarm.Core.DlcAchievements.Map { App = 4241, Names = [], Groups = [unsure] };
	var some = new GamerFarm.Core.DlcAchievements.Map { App = 4241, Names = ["ach_1"], Groups = [unsure] };
	var old = new GamerFarm.Core.DlcAchievements.Map { App = 4241, Names = null, Groups = [unsure] };
	HashSet<uint> owned = [];
	Check("dlc: no achievements at all - nothing a DLC could add, so not uncertain", !GamerFarm.Core.DlcAchievements.Unplaced(noAch, owned));
	Check("dlc: with achievements and a DLC that can't be placed, still uncertain - and a map from before names were kept too",
		GamerFarm.Core.DlcAchievements.Unplaced(some, owned) && GamerFarm.Core.DlcAchievements.Unplaced(old, owned) && !GamerFarm.Core.DlcAchievements.Unplaced(null, owned));
}

// ── the command log: a tab or a no-break space after the command word, and a command word that is no command ────────
internal static async Task Block195Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-gaps-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	GamerFarm.Core.BotManager? host = Commands.Host;
	static string Shown(string s) => s.Replace("\t", "<tab>").Replace(" ", "<nbsp>");

	try {
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		bots["alt"] = new GamerFarm.Core.Bot("alt", new GamerFarm.Config.BotConfig());
		bots["other"] = new GamerFarm.Core.Bot("other", new GamerFarm.Config.BotConfig());

		// Typed at the PC, Telegram, Discord or the dashboard: the line and its reply, as the log file, the chats and the window get them.
		foreach (string line in (string[]) ["answer\thunter2", "/answer hunter2", "set\tWebPassword\thunter2", "set alt SteamPassword Hunter2",
			"answer:hunter2", "sett WebPassword hunter2", "set: WebPassword hunter2"]) {
			string reply = await Commands.RunAsync(mgr, line);
			var logged = (List<string>) typeof(Commands).GetMethod("ExchangeLines", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, ["window", line, reply])!;
			Check($"command log: '{Shown(line)}' - the secret is in neither the line nor the reply",
				!reply.Contains("hunter2", StringComparison.OrdinalIgnoreCase) && !logged.Any(static l => l.Contains("hunter2", StringComparison.OrdinalIgnoreCase)),
				string.Join(" | ", logged));
		}

		Check("set: a tab between the words is a gap, as a space is", mgr.Global.WebPassword == "hunter2", mgr.Global.WebPassword);
		Check("set: no-break spaces between the words are gaps too", bots["alt"].Cfg.SteamPassword == "Hunter2", bots["alt"].Cfg.SteamPassword);

		// Steam chat: its guards read the words as the dispatcher does, or a tab walked past them.
		Commands.Host = mgr;
		mgr.Global.WebPassword = "kept-password";
		string chatSet = await Commands.RunAsync("set\tWebPassword\tstolen1", "alt");
		Check("guards: 'set<tab>WebPassword' from Steam chat is refused like 'set WebPassword'",
			chatSet.Contains("at the PC", StringComparison.Ordinal) && (mgr.Global.WebPassword == "kept-password"), chatSet);
		string chatPast = await Commands.RunAsync("pause other", "alt");
		Check("guards: 'pause<nbsp>other' from one account's Steam chat doesn't reach another account",
			chatPast.Contains("only takes commands for itself", StringComparison.Ordinal) && !bots["other"].Paused, chatPast);

		// Telegram and Discord: the confirm guard reads the command word as the dispatcher does.
		Type notifier = typeof(GamerFarm.Core.Bot).Assembly.GetType("GamerFarm.Core.Notifier")!;
		MethodInfo? words = notifier.GetMethod("CommandWords", BindingFlags.NonPublic | BindingFlags.Static);
		MethodInfo guard = notifier.GetMethod("ConfirmGuard", BindingFlags.NonPublic | BindingFlags.Static)!;
		string? Needs(string line) {
			var (first, rest) = ((string, string)) words!.Invoke(null, [line])!;

			return (((string?, string)) guard.Invoke(null, [first, rest])!).Item1;
		}

		Check("guards: '/remove<tab>alt' and '/exit<nbsp>now' on Telegram or Discord still ask for confirm",
			(words != null) && (Needs("remove\talt") == "remove") && (Needs("exit now") == "exit") && (Needs("remove alt\tconfirm") == null));

		string social = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "Social.cs"));
		Check("steam chat: 'answered ... (<command>)' in the log names the command as the log masks it, not the first space-split word",
			!social.Contains("command.Split(' ')[0]", StringComparison.Ordinal));
	} finally {
		Commands.Host = host;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── the daily summary: a last summary 'in the future' (the clock put back) counts the last 24h, not nothing ────────────
internal static void Block196() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-futuresum-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	_ = GamerFarm.Stats.Recent(1);
	var cache = (List<GamerFarm.Stats.Event>) typeof(GamerFarm.Stats).GetField("Cache", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
	Type dr = typeof(GamerFarm.Core.DailyReport);
	FieldInfo stateField = dr.GetField("_state", BindingFlags.NonPublic | BindingFlags.Static)!;
	object savedState = stateField.GetValue(null)!;
	DateTime now = DateTime.UtcNow;
	List<GamerFarm.Stats.Event> added = [
		new(now.AddHours(-30), GamerFarm.Stats.KindCard, "fut-a"),
		new(now.AddHours(-20), GamerFarm.Stats.KindCard, "fut-a"),
		new(now.AddHours(-2), GamerFarm.Stats.KindCard, "fut-a"),
		new(now.AddHours(-1), GamerFarm.Stats.KindComment, "fut-a")
	];

	try {
		lock (cache) {
			cache.AddRange(added);
		}

		object fresh = Activator.CreateInstance(savedState.GetType())!;
		savedState.GetType().GetProperty("LastAt")!.SetValue(fresh, now.AddHours(5));
		savedState.GetType().GetProperty("Lifetime")!.SetValue(fresh, new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["fut-a"] = 0 });
		stateField.SetValue(null, fresh);
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		Directory.CreateDirectory(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state"));
		File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "comments-fut-a.json"), """{"Posts":[]}""");
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		bots["fut-a"] = new GamerFarm.Core.Bot("fut-a", new GamerFarm.Config.BotConfig());
		object built = dr.GetMethod("Build", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [mgr, false, now])!;
		string text = ((GamerFarm.Core.ReportCard) built.GetType().GetProperty("Card")!.GetValue(built)!).Text();
		string row = text.ReplaceLineEndings("\n").Split('\n').FirstOrDefault(static l => l.Contains("fut-a", StringComparison.Ordinal))?.Trim() ?? "";
		Check("summary: a last summary later than now (the clock put back) counts the last 24h - 2 cards and a comment, not none",
			row.Contains("2 cards", StringComparison.Ordinal) && row.Contains("1 comment", StringComparison.Ordinal), text);
		Check("summary: ...and its heading says the same 24h, not a time still to come", GamerFarm.Core.DailyReport.Note(false, now).ToEnglish() == "last 24h",
			GamerFarm.Core.DailyReport.Note(false, now).ToEnglish());
	} finally {
		lock (cache) {
			cache.RemoveAll(added.Contains);
		}

		stateField.SetValue(null, savedState);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 'stats' hour bars: the window's first part-hour is labelled with when it starts, not the hour it shares with now ───
// The clock is pinned: on the real one the first minute of an hour (22:00:30 - the start read "22:00", as did the hour now
// under way) came round about one run in 60.
internal static void Block197() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-statlabels-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	_ = GamerFarm.Stats.Recent(1);
	var cache = (List<GamerFarm.Stats.Event>) typeof(GamerFarm.Stats).GetField("Cache", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
	PropertyInfo clockProp = typeof(GamerFarm.Stats).GetProperty("UtcNow", BindingFlags.NonPublic | BindingFlags.Static)!;
	object realClock = clockProp.GetValue(null)!;

	try {
		// A mid-January day, so no clock change falls inside the 24h anywhere.
		foreach ((int hour, int minute, int second, string first) in new[] { (22, 0, 30, "22:01"), (22, 59, 30, "22:59"), (14, 37, 0, "14:37") }) {
			DateTime now = new DateTime(2026, 1, 14, hour, minute, second, DateTimeKind.Local).ToUniversalTime();
			DateTime start = now.AddHours(-24);
			string at = $"{hour:00}:{minute:00}:{second:00}";
			List<GamerFarm.Stats.Event> added = [
				new(start.AddSeconds(10), GamerFarm.Stats.KindCard, "lbl-a"),   // in the first part-hour
				new(start.AddHours(1), GamerFarm.Stats.KindCard, "lbl-a"),      // in the bar after it
				new(now.AddHours(-5), GamerFarm.Stats.KindComment, "lbl-a"),
				new(now.AddSeconds(-2), GamerFarm.Stats.KindCard, "lbl-a")      // in the hour now under way
			];
			clockProp.SetValue(null, (Func<DateTime>) (() => now));

			try {
				lock (cache) {
					cache.AddRange(added);
				}

				string text = (string) typeof(Commands).GetMethod("StatsText", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [new[] { "24" }])!;
				List<string> labels = [.. text.ReplaceLineEndings("\n").Split('\n').Where(static l => l.StartsWith("  ", StringComparison.Ordinal) && l.Contains(" card(s), ", StringComparison.Ordinal))
					.Select(static l => l.Trim().Split(' ')[0])];
				List<(DateTime Hour, int Cards, int Comments)> bars = GamerFarm.Stats.ByHour(24);
				(int cards, int comments) = GamerFarm.Stats.Totals(24);
				Check($"stats at {at}: no two hour bars carry the same time, and the first starts when the 24h do ({first})",
					(labels.Count == 4) && (labels.Distinct().Count() == labels.Count) && (labels[0] == first), string.Join(", ", labels));
				Check($"stats at {at}: ...and the bars still add up to the totals", (bars.Sum(static b => b.Cards) == cards) && (bars.Sum(static b => b.Comments) == comments) && (cards == 3) && (comments == 1),
					$"bars {bars.Sum(static b => b.Cards)}/{bars.Sum(static b => b.Comments)}, totals {cards}/{comments}");
			} finally {
				clockProp.SetValue(null, realClock);

				lock (cache) {
					cache.RemoveAll(added.Contains);
				}
			}
		}
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 'stats' hour bars across a clock change: each bar is one real hour, and the first starts when the 24h do ───────────
// Stepped on the local clock, the bars ran an hour off the window's start the day the clocks went back or forward: the
// first bar was empty, or the window's first minutes were in no bar at all. A made-up zone keeping UK hours, so it's the
// same on every computer - no Windows or IANA zone name to look up.
internal static void Block198() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-statdst-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	_ = GamerFarm.Stats.Recent(1);
	var cache = (List<GamerFarm.Stats.Event>) typeof(GamerFarm.Stats).GetField("Cache", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
	PropertyInfo clockProp = typeof(GamerFarm.Stats).GetProperty("UtcNow", BindingFlags.NonPublic | BindingFlags.Static)!;
	PropertyInfo? zoneProp = typeof(GamerFarm.Stats).GetProperty("Zone", BindingFlags.NonPublic | BindingFlags.Static);
	object realClock = clockProp.GetValue(null)!;
	object? realZone = zoneProp?.GetValue(null);
	TimeZoneInfo uk = TimeZoneInfo.CreateCustomTimeZone("nf-test-uk", TimeSpan.Zero, "test UK", "test GMT", "test BST", [
		TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2000, 1, 1), new DateTime(2099, 12, 31), TimeSpan.FromHours(1),
			TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 1, 0, 0), 3, 5, DayOfWeek.Sunday),
			TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 10, 5, DayOfWeek.Sunday))
	]);
	static string Hm(DateTime t) => t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

	try {
		Check("stats across a clock change: the time zone can be set for the check", zoneProp != null);

		// Clocks back on 25 October 2026 (02:00 BST is 01:00 GMT, so 01:xx comes twice); forward on 29 March (01:00 GMT is 02:00 BST).
		foreach ((string when, DateTime now, string first, string second, DateTime twiceA, DateTime twiceB) in new[] {
			("back", new DateTime(2026, 10, 25, 12, 20, 0, DateTimeKind.Utc), "13:20", "14:00", new DateTime(2026, 10, 25, 0, 30, 0, DateTimeKind.Utc), new DateTime(2026, 10, 25, 1, 30, 0, DateTimeKind.Utc)),
			("forward", new DateTime(2026, 3, 29, 12, 20, 0, DateTimeKind.Utc), "12:20", "13:00", new DateTime(2026, 3, 29, 0, 30, 0, DateTimeKind.Utc), new DateTime(2026, 3, 29, 1, 30, 0, DateTimeKind.Utc))
		}) {
			if (zoneProp == null) {
				break;
			}

			DateTime start = now.AddHours(-24);
			List<GamerFarm.Stats.Event> added = [
				new(start.AddSeconds(10), GamerFarm.Stats.KindCard, "dst-a"),   // in the first part-hour
				new(twiceA, GamerFarm.Stats.KindCard, "dst-a"),                 // the hour either side of the change
				new(twiceB, GamerFarm.Stats.KindCard, "dst-a"),
				new(now.AddSeconds(-2), GamerFarm.Stats.KindComment, "dst-a")   // in the hour now under way
			];
			clockProp.SetValue(null, (Func<DateTime>) (() => now));
			zoneProp.SetValue(null, uk);

			try {
				lock (cache) {
					cache.AddRange(added);
				}

				List<(DateTime Hour, int Cards, int Comments)> bars = GamerFarm.Stats.ByHour(24);
				(int cards, int comments) = GamerFarm.Stats.Totals(24);
				string seen = string.Join(" ", bars.Select(static b => $"{Hm(b.Hour)}={b.Cards}/{b.Comments}"));
				Check($"stats, clocks {when}: 25 bars, the first starting when the 24h do ({first}) with the window's first card in it, then {second}",
					(bars.Count == 25) && (Hm(bars[0].Hour) == first) && (bars[0].Cards == 1) && (Hm(bars[1].Hour) == second), seen);
				Check($"stats, clocks {when}: the hour either side of the change is a bar each, and the bars add up to the totals",
					(bars.Sum(static b => b.Cards) == cards) && (bars.Sum(static b => b.Comments) == comments) && (cards == 3) && (comments == 1) && bars.All(static b => b.Cards <= 1)
					&& (bars[^1].Comments == 1), seen);
			} finally {
				clockProp.SetValue(null, realClock);
				zoneProp.SetValue(null, realZone);

				lock (cache) {
					cache.RemoveAll(added.Contains);
				}
			}
		}
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── slow commands: a second, different request for the same account runs; only the same one is turned away ────────────
internal static async Task Block199Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-slowkeys-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	TimeSpan replyWithin = Commands.ReplyWithin;
	Commands.ReplyWithin = TimeSpan.FromMilliseconds(300);
	const BindingFlags AnyInst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

	// Every web request the account makes waits here until let go, and then fails - nothing reaches Steam.
	var hold = new HoldHandler();
	var going = (System.Collections.IEnumerable) typeof(Commands).GetField("Going", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
	int Going() {
		lock (going) {
			return going.Cast<object>().Count();
		}
	}

	try {
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		// Signed in as far as the commands can tell, with a made-up Steam ID and token, and its web requests held.
		GamerFarm.Core.Bot Held(string name, ulong id) {
			var b = new GamerFarm.Core.Bot(name, new GamerFarm.Config.BotConfig());
			typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(b, GamerFarm.Core.BotState.Online);
			typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(b, id);
			typeof(GamerFarm.Core.Bot).GetProperty("WalletCurrency")!.SetValue(b, SteamKit2.ECurrencyCode.USD);
			var web = (GamerFarm.Core.WebSession) typeof(GamerFarm.Core.Bot).GetProperty("Web", AnyInst)!.GetValue(b)!;
			web.Init(id, "test-token");
			typeof(GamerFarm.Core.WebSession).GetField("_http", AnyInst)!.SetValue(web, new HttpClient(hold, disposeHandler: false));
			b.AddModule(new GamerFarm.Modules.Trading(b));
			bots[name] = b;

			return b;
		}

		Held("slowpoke", 1);
		Held("receiver", 2);

		async Task<(string First, string Second)> Both(string first, string second) =>
			(await Commands.RunAsync(mgr, first), await Commands.RunAsync(mgr, second));

		var trade = await Both("trade accept slowpoke 3", "trade decline slowpoke 5");
		Check("trade: 'trade decline 5' while 'trade accept 3' is going runs - it isn't 'already declining'",
			trade.First.Contains("still accepting", StringComparison.Ordinal) && trade.Second.Contains("still declining", StringComparison.Ordinal), $"{trade.First} / {trade.Second}");
		string again = await Commands.RunAsync(mgr, "trade accept slowpoke 3");
		Check("trade: the same 'trade accept 3' again is still not started twice", again.Contains("already accepting", StringComparison.Ordinal), again);

		// Booster packs one batch at a time an account: every batch spends the same gems, and two at once on '440 730' and '730'
		// made 730's pack in one and had it "refused by Steam" in the other. The "already" names the games being made.
		var booster = await Both("booster slowpoke 440 730", "booster slowpoke 730");
		string otherGame = await Commands.RunAsync(mgr, "booster slowpoke 570");
		Check("booster: a second batch on the same account while one is being made is turned away, naming the games going",
			booster.First.Contains("still making booster packs for 440, 730", StringComparison.Ordinal)
			&& booster.Second.Contains("already making booster packs for 440, 730", StringComparison.Ordinal)
			&& otherGame.Contains("already making booster packs for 440, 730", StringComparison.Ordinal), $"{booster.First} / {booster.Second} / {otherGame}");

		var licence = await Both("addlicense slowpoke 123", "addlicense slowpoke 456");
		Check("addlicense: other IDs while one batch is going are added too",
			licence.First.Contains("still adding", StringComparison.Ordinal) && licence.Second.Contains("still adding", StringComparison.Ordinal), $"{licence.First} / {licence.Second}");

		var sell = await Both("sell slowpoke do", "sell slowpoke preview");
		string relist = await Commands.RunAsync(mgr, "sell slowpoke relist");
		Check("sell: a preview or a relist while 'sell do' is going runs, and says what it's doing",
			sell.First.Contains("still listing", StringComparison.Ordinal) && sell.Second.Contains("still working out", StringComparison.Ordinal)
			&& relist.Contains("still taking down", StringComparison.Ordinal), $"{sell.First} / {sell.Second} / {relist}");

		// Sending stays one at a time an account - two sends at once could put the same items in two offers - but the
		// "already" names the send that is going, not the one just asked for.
		var send = await Both("send slowpoke to receiver", "send slowpoke");
		Check("send: a second send from the same account while one is going names the one going",
			send.First.Contains("still sending its items to receiver", StringComparison.Ordinal) && send.Second.Contains("already sending its items to receiver", StringComparison.Ordinal),
			$"{send.First} / {send.Second}");

		var match = await Both("match", "match do");
		string matchAgain = await Commands.RunAsync(mgr, "match do");
		Check("match: 'match do' while the plan is being worked out sends - it isn't 'already working out card swaps'; a second 'match do' is",
			match.First.Contains("still working out", StringComparison.Ordinal) && match.Second.Contains("still sending the card swaps", StringComparison.Ordinal)
			&& matchAgain.Contains("already sending the card swaps", StringComparison.Ordinal), $"{match.First} / {match.Second} / {matchAgain}");
	} finally {
		hold.Release();

		// Let what was started finish (each fails at once now) before the next check reads anything.
		for (int i = 0; (i < 300) && (Going() > 0); i++) {
			await Task.Delay(100);
		}

		Commands.ReplyWithin = replyWithin;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── going back: a copy for a going back that never happened, a damaged copy, other chips, an Intel Mac zip,
// a skip kept over a file, and what a package may never have in it ──────────────────────────────────────────────────
internal static async Task Block200Async() {
	const BindingFlags AnyStatic = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
	Type su = typeof(GamerFarm.Core.SelfUpdate);
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-going-back-copies-" + Guid.NewGuid().ToString("N"));
	string zips = Path.Combine(tmpRoot, "zips");
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	Directory.CreateDirectory(zips);
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	string cfg = GamerFarm.Config.ConfigStore.ConfigDir;
	string state = Path.Combine(cfg, "state");
	string cur = Build.Version;
	int[] parts = [.. cur.Split('.').Select(int.Parse)];
	string newer = $"{parts[0]}.{parts[1]}.{parts[2] + 1}";
	PropertyInfo startP = su.GetProperty("StartSwap", AnyStatic)!, exitP = su.GetProperty("ExitForSwap", AnyStatic)!;
	object? startBefore = startP.GetValue(null), exitBefore = exitP.GetValue(null);
	Func<IEnumerable<GamerFarm.Core.Bot>>? fleetBefore = GamerFarm.Core.SelfUpdate.Fleet;
	FieldInfo exitFlag = typeof(Commands).GetField("_exitRequested", AnyStatic)!;
	bool exitFlagBefore = Commands.ExitRequested;
	GamerFarm.Core.BotManager? hostBefore = Commands.Host;
	var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
	long Mark() => Log.Recent(1).LastOrDefault()?.Seq ?? 0;
	bool Said(long since, string english) => Log.Since(since).Any(e => e.Said.ToEnglish().Contains(english, StringComparison.Ordinal));
	string Src(string rel) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", rel)).Replace("\r\n", "\n");
	string Mine(string v) => OperatingSystem.IsWindows() ? $"gamer.farm-v{v}-portable.zip" : $"gamer.farm-v{v}_{GamerFarm.Core.Platform.ReleaseRid}.zip";

	// The start of a program file - Linux's ELF (either byte order), a Mac's Mach-O, a Mac's universal one - and a
	// gamer.farm zip: see FakeProgram.
	byte[] Elf(ushort machine, bool bigEndian = false) => FakeProgram.Elf(machine, bigEndian);
	byte[] MachO(uint cpu) => FakeProgram.MachO(cpu);
	byte[] Fat(bool wide, params uint[] cpus) => FakeProgram.Fat(wide, cpus);
	const uint Intel = FakeProgram.Intel, AppleSilicon = FakeProgram.AppleSilicon;
	byte[] Here() => FakeProgram.For(FakeProgram.Here);
	string exeHere = FakeProgram.ExeFor(FakeProgram.Here);
	string MakeZip(string file, Version v, string exe, byte[] program) => FakeProgram.Zip(Path.Combine(zips, file), v, exe: exe, program: program);
	(string? V, string Why) Look(string path, string rid) {
		var (v, why) = ((string?, GamerFarm.Core.Said)) su.GetMethod("LookInZipFor", AnyStatic)!.Invoke(null, [path, rid])!;
		return (v, why.ToEnglish());
	}

	// The copies still waiting to be brought back - not the ones that are done.
	string[] Waiting() => Directory.Exists(GamerFarm.Core.Rollback.Folder)
		? [.. Directory.GetFiles(GamerFarm.Core.Rollback.Folder, "before-*.zip").Where(static f => !f.EndsWith("-applied.zip", StringComparison.Ordinal))]
		: [];

	// What a handover leaves for the next start, and the busy flag: back as they were, nothing having been started.
	void Settle(System.Diagnostics.ProcessStartInfo? swapped) {
		su.GetField("_busy", AnyStatic)!.SetValue(null, 0);
		su.GetField("_handedOver", AnyStatic)!.SetValue(null, false);
		if (swapped?.Environment["NF_WORK"] is { Length: > 0 } work) {
			try {
				Directory.Delete(work, true);
			} catch (IOException) {
			}
		}
		foreach (string left in new[] { "updated.txt", "update-verify.txt", "update-notes.txt", "update-skip-before.txt", "update-failed.txt" }) {
			File.Delete(Path.Combine(state, left));
		}
	}

	// A pretend GitHub on this PC, for 'update to': one release by its tag, and its zip.
	System.Net.Sockets.TcpListener listener = new(System.Net.IPAddress.Loopback, 0);
	listener.Start();
	int port = ((System.Net.IPEndPoint) listener.LocalEndpoint).Port;
	Dictionary<string, byte[]> served = new(StringComparer.Ordinal);
	CancellationTokenSource stopServing = new();

	_ = Task.Run(async () => {
		while (!stopServing.IsCancellationRequested) {
			System.Net.Sockets.TcpClient client;

			try {
				client = await listener.AcceptTcpClientAsync(stopServing.Token);
			} catch {
				break;
			}

			using (client) {
				System.Net.Sockets.NetworkStream ns = client.GetStream();
				byte[] buffer = new byte[8192];
				string head = "";

				while (!head.Contains("\r\n\r\n", StringComparison.Ordinal)) {
					int read = await ns.ReadAsync(buffer);
					if (read <= 0) {
						break;
					}

					head += System.Text.Encoding.ASCII.GetString(buffer, 0, read);
				}

				string path = head.Split(' ').ElementAtOrDefault(1) ?? "";
				bool found = served.TryGetValue(path, out byte[]? body);
				body ??= System.Text.Encoding.UTF8.GetBytes("{\"message\":\"Not Found\"}");
				await ns.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 {(found ? "200 OK" : "404 Not Found")}\r\nContent-Type: application/octet-stream\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
				await ns.WriteAsync(body);
			}
		}
	});

	Environment.SetEnvironmentVariable("GAMERFARM_UPDATE_FEED", $"http://127.0.0.1:{port}/latest.json");

	try {
		GamerFarm.Config.ConfigStore.SaveGlobal(new GamerFarm.Config.GlobalConfig { UpdateCheckHours = 7 });

		// 1. Going back that never happened: the copy of the settings it took goes again - it holds every saved login, and was
		// re-read at every start for good. Closed while the accounts signed out, a skip just before the hand-over, a surprise.
		if (GamerFarm.Core.SelfUpdate.Supported) {
			string older = MakeZip(Mine("1.6.0"), new Version(1, 6, 0), exeHere, Here());
			System.Diagnostics.ProcessStartInfo? swapped = null;
			startP.SetValue(null, (Action<System.Diagnostics.ProcessStartInfo>) (p => swapped = p));
			exitP.SetValue(null, (Action) (() => { }));

			GamerFarm.Core.SelfUpdate.Fleet = () => {
				exitFlag.SetValue(null, true);   // closed while the accounts sign out
				return [];
			};
			string? closed = await GamerFarm.Core.SelfUpdate.ApplyAsync(CancellationToken.None, fromFile: older);
			exitFlag.SetValue(null, false);
			Check("going back that stopped - closed while the accounts signed out: the copy it took of the settings goes again",
				(closed?.Contains("gamer.farm was closed first", StringComparison.Ordinal) == true) && (swapped == null) && (Waiting().Length == 0),
				$"{closed} | {string.Join(" ", Waiting().Select(Path.GetFileName))}");
			Settle(swapped);

			GamerFarm.Core.SelfUpdate.Fleet = static () => [];
			startP.SetValue(null, (Action<System.Diagnostics.ProcessStartInfo>) (_ => throw new InvalidOperationException("no shell here")));
			string? surprise = await GamerFarm.Core.SelfUpdate.ApplyAsync(CancellationToken.None, fromFile: older);
			Check("going back that stopped - something unexpected before the swap started: the copy goes again",
				(surprise?.Contains("no shell here", StringComparison.Ordinal) == true) && (Waiting().Length == 0),
				$"{surprise} | {string.Join(" ", Waiting().Select(Path.GetFileName))}");
			Settle(swapped);

			// 'update to' an older release, skipped just before the hand-over: not started, and the copy goes.
			byte[] olderBytes = File.ReadAllBytes(older);
			served["/zips/" + Mine("1.6.0")] = olderBytes;
			served["/releases/tags/v1.6.0"] = System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new {
				tag_name = "v1.6.0", html_url = "https://example.invalid/", body = "- a test", draft = false, prerelease = false,
				assets = new[] { new { name = Mine("1.6.0"), browser_download_url = $"http://127.0.0.1:{port}/zips/{Mine("1.6.0")}", size = olderBytes.Length } }
			}));
			startP.SetValue(null, (Action<System.Diagnostics.ProcessStartInfo>) (p => swapped = p));
			GamerFarm.Core.SelfUpdate.Fleet = static () => {
				GamerFarm.Core.UpdateCheck.Skipped = "v1.6.0";   // 'update skip' while the accounts sign out
				return [];
			};
			string? skipped = await GamerFarm.Core.SelfUpdate.ApplyAsync(CancellationToken.None, toVersion: "1.6.0");
			Check("going back that stopped - skipped just before the hand-over: not started, and the copy goes again",
				(skipped?.Contains("1.6.0 was skipped", StringComparison.Ordinal) == true) && (swapped == null) && (Waiting().Length == 0),
				$"{skipped} | {string.Join(" ", Waiting().Select(Path.GetFileName))}");
			GamerFarm.Core.UpdateCheck.Skipped = null;
			Settle(swapped);
		}

		// ...and by hand (Docker, a service), where nothing ever says the older version went in: typed again, the copy for the
		// same two versions replaces the one before rather than piling up. Another pair, and copies that are done, stay.
		if (Directory.Exists(GamerFarm.Core.Rollback.Folder)) {
			Directory.Delete(GamerFarm.Core.Rollback.Folder, true);
		}
		string first = GamerFarm.Core.Rollback.Snapshot("v1.0.1");
		string earlier = Path.Combine(GamerFarm.Core.Rollback.Folder, $"before-1.0.1-from-{cur}-20000101-000000.zip");
		File.Move(first, earlier);
		string otherPair = Path.Combine(GamerFarm.Core.Rollback.Folder, $"before-1.0.0-from-{cur}-20000101-000000.zip");
		string done = Path.Combine(GamerFarm.Core.Rollback.Folder, $"before-1.0.1-from-{cur}-19990101-000000-applied.zip");
		File.Copy(earlier, otherPair);
		File.Copy(earlier, done);
		MethodInfo? byHand = typeof(GamerFarm.Core.Rollback).GetMethod("Snapshot", AnyStatic, [typeof(string), typeof(bool)]);
		string? again = (string?) byHand?.Invoke(null, ["v1.0.1", true]);
		Check("going back by hand, typed again: the copy for the same two versions replaces the one before - another pair, and done ones, stay",
			(again != null) && Waiting().Order(StringComparer.Ordinal).SequenceEqual(new[] { again, otherPair }.Order(StringComparer.Ordinal)) && File.Exists(done),
			string.Join(" ", Waiting().Select(Path.GetFileName)));
		Check("going back by hand: Docker and a service are the ones that replace", Src("src/GamerFarm/Core/Rollback.cs").Contains("Snapshot(older, !SelfUpdate.Supported)", StringComparison.Ordinal));

		// 2. A damaged entry in a copy - a broken header, or packed bytes that don't unpack: passed over like a file that
		// doesn't read, said in the log once, and the copy is done. Escaping, it was a red line at every start for good.
		Directory.Delete(GamerFarm.Core.Rollback.Folder, true);
		GamerFarm.Config.ConfigStore.SaveBot("rbheader", new GamerFarm.Config.BotConfig { DiscoveryQueue = 2 });
		GamerFarm.Config.ConfigStore.SaveBot("rbpacked", new GamerFarm.Config.BotConfig { DiscoveryQueue = 2 });
		GamerFarm.Config.ConfigStore.SaveBot("rbfine", new GamerFarm.Config.BotConfig { DiscoveryQueue = 2 });
		string damaged = GamerFarm.Core.Rollback.Snapshot("v1.0.1");
		byte[] bytes = File.ReadAllBytes(damaged);
		int Named(string entry) => bytes.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(entry));   // the local header's copy comes first
		int header = Named("config/rbheader.json") - 30;
		bytes[header] = 0;   // its signature, broken
		int packed = Named("config/rbpacked.json");
		bool deflated = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(packed - 30 + 8)) == 8;
		bytes[packed + "config/rbpacked.json".Length + System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(packed - 2))] = 0xFF;   // a block of no kind there is
		File.WriteAllBytes(damaged, bytes);
		var rbfine = (System.Text.Json.Nodes.JsonObject) System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(cfg, "rbfine.json")))!;
		rbfine.Remove("DiscoveryQueue");
		File.WriteAllText(Path.Combine(cfg, "rbfine.json"), rbfine.ToJsonString());

		List<GamerFarm.Core.Rollback.Note> brokenNotes = [];
		Exception? brokenThrew = null;
		try {
			brokenNotes = GamerFarm.Core.Rollback.RestoreMissing(newer);
		} catch (Exception e) {
			brokenThrew = e;
		}
		string brokenSaid = brokenThrew?.ToString() ?? string.Join(" | ", brokenNotes.Select(static n => (n.Problem ? "PROBLEM " : "") + (n.Detail ?? n.Line.ToEnglish())));
		Check("bringing back: a damaged entry in the copy is passed over, not a red 'tries again next start' - and the rest still come back",
			(brokenThrew == null) && !brokenNotes.Any(static n => n.Problem) && File.ReadAllText(Path.Combine(cfg, "rbfine.json")).Contains("DiscoveryQueue", StringComparison.Ordinal)
			&& brokenNotes.Any(static n => n.Detail?.Contains("passed over rbheader.json in the copy", StringComparison.Ordinal) == true)
			&& (!deflated || brokenNotes.Any(static n => n.Detail?.Contains("passed over rbpacked.json in the copy", StringComparison.Ordinal) == true)), brokenSaid);
		Check("bringing back: ...and the copy with it is done, so it's said once", !File.Exists(damaged) && File.Exists(damaged[..^".zip".Length] + "-applied.zip"), brokenSaid);

		// 3. 'update file' on a chip the list didn't have: the program's own machine for the ones .NET runs on, and the name
		// for any other. Every one of them was refused, "needs gamer.farm-v<version>_linux-riscv64.zip" - the name it had.
		(string Rid, byte[] Program)[] chips = [("linux-riscv64", Elf(243)), ("linux-loongarch64", Elf(258)), ("linux-s390x", Elf(22, bigEndian: true)), ("linux-ppc64le", Elf(21))];
		List<string> chipsSaid = [];
		foreach ((string rid, byte[] program) in chips) {
			string named = MakeZip($"gamer.farm-v1.7.4_{rid}.zip", new Version(1, 7, 4), "gamerFarm", program);
			string renamed = MakeZip($"download-{rid}.zip", new Version(1, 7, 4), "gamerFarm", program);
			(string? v, string why) = Look(named, rid);
			(string? v2, string why2) = Look(renamed, rid);
			(string? onX64, _) = Look(named, "linux-x64");
			if ((v != "1.7.4") || (v2 != "1.7.4") || (onX64 != null)) {
				chipsSaid.Add($"{rid}: {why} / {why2} / x64 {onX64}");
			}
		}
		Check("update file on RISC-V, LoongArch, s390x, ppc64le: the zip with that chip's program is taken - named or not - and refused on another chip",
			chipsSaid.Count == 0, string.Join(" | ", chipsSaid));
		string mipsNamed = MakeZip("gamer.farm-v1.7.4_linux-mips64.zip", new Version(1, 7, 4), "gamerFarm", Elf(8));
		string mipsOther = MakeZip("gamer.farm-v1.7.4_linux-x64 (3).zip", new Version(1, 7, 4), "gamerFarm", Elf(8));
		Check("update file on a chip not in the list: by its name, as an update picks its download",
			(Look(mipsNamed, "linux-mips64").V == "1.7.4") && Look(mipsOther, "linux-mips64").Why.Contains("another kind of computer", StringComparison.Ordinal),
			$"{Look(mipsNamed, "linux-mips64").Why} | {Look(mipsOther, "linux-mips64").Why}");

		// 4. Apple silicon runs an Intel program too (Rosetta), and a trial that fails puts the old one back: an Intel Mac
		// zip is taken there, plain or universal, with the universal list in 32 or 64 bits. An Intel Mac still can't run Apple's.
		string intelMac = MakeZip("gamer.farm-v1.7.4_osx-x64.zip", new Version(1, 7, 4), "gamerFarm", MachO(Intel));
		string intelFat = MakeZip("intel-fat.zip", new Version(1, 7, 4), "gamerFarm", Fat(false, Intel));
		string wideBoth = MakeZip("wide-both.zip", new Version(1, 7, 4), "gamerFarm", Fat(true, Intel, AppleSilicon));
		string wideApple = MakeZip("wide-apple.zip", new Version(1, 7, 4), "gamerFarm", Fat(true, AppleSilicon));
		string appleMac = MakeZip("gamer.farm-v1.7.4_osx-arm64.zip", new Version(1, 7, 4), "gamerFarm", MachO(AppleSilicon));
		Check("update file on Apple silicon: an Intel Mac zip is taken - plain, universal, or universal with the 64-bit list",
			(Look(intelMac, "osx-arm64").V == "1.7.4") && (Look(intelFat, "osx-arm64").V == "1.7.4") && (Look(wideBoth, "osx-arm64").V == "1.7.4")
			&& (Look(wideApple, "osx-arm64").V == "1.7.4") && (Look(wideBoth, "osx-x64").V == "1.7.4"),
			$"{Look(intelMac, "osx-arm64").Why} | {Look(intelFat, "osx-arm64").Why} | {Look(wideBoth, "osx-arm64").Why} | {Look(wideApple, "osx-arm64").Why} | {Look(wideBoth, "osx-x64").Why}");
		Check("update file on an Intel Mac: Apple silicon's program is still for another kind of computer, universal or not, and a Mac zip isn't Linux's",
			Look(appleMac, "osx-x64").Why.Contains("another kind of computer", StringComparison.Ordinal) && Look(wideApple, "osx-x64").Why.Contains("another kind of computer", StringComparison.Ordinal)
			&& Look(intelMac, "linux-x64").Why.Contains("another kind of computer", StringComparison.Ordinal),
			$"{Look(appleMac, "osx-x64").Why} | {Look(wideApple, "osx-x64").Why}");

		// 5. 'update file' with a newer test build doesn't throw away a skip of that release: it goes in skipped or not, and if
		// it crashes - or stops before the swap - the release stays skipped and "install at night" leaves it alone.
		if (GamerFarm.Core.SelfUpdate.Supported) {
			string newerZip = MakeZip(Mine(newer), Version.Parse(newer), exeHere, Here());
			System.Diagnostics.ProcessStartInfo? swapped = null;
			bool exited = false;
			startP.SetValue(null, (Action<System.Diagnostics.ProcessStartInfo>) (p => swapped = p));
			exitP.SetValue(null, (Action) (() => exited = true));
			GamerFarm.Core.SelfUpdate.Fleet = static () => [];
			Commands.Host = mgr;

			GamerFarm.Core.UpdateCheck.Skipped = "v" + newer;
			string going = await Commands.RunAtThisPcAsync(mgr, $"update file {newerZip}");
			for (int i = 0; (i < 120) && !exited; i++) {
				await Task.Delay(500);
			}
			Check("update file, a newer test build of a skipped release: it goes in, and the skip stays as it was",
				exited && (swapped?.Environment["NF_TAG"] == "file:" + newer) && (GamerFarm.Core.UpdateCheck.Skipped == "v" + newer),
				$"{exited} {swapped?.Environment["NF_TAG"]} {GamerFarm.Core.UpdateCheck.Skipped} | {going}");
			Settle(swapped);
			File.WriteAllText(Path.Combine(state, "update-failed.txt"), "crashed file:" + newer);
			GamerFarm.Core.SelfUpdate.AnnounceIfJustUpdated();
			Check("update file, the newer test build crashed and was put back: the release is still skipped",
				(GamerFarm.Core.UpdateCheck.Skipped == "v" + newer) && (GamerFarm.Core.SelfUpdate.LastFailure?.Contains("from the file didn't start", StringComparison.Ordinal) == true),
				$"{GamerFarm.Core.UpdateCheck.Skipped} | {GamerFarm.Core.SelfUpdate.LastFailure}");

			swapped = null;
			exited = false;
			GamerFarm.Core.SelfUpdate.Fleet = () => {
				exitFlag.SetValue(null, true);   // closed while the accounts sign out
				return [];
			};
			long before = Mark();
			await Commands.RunAtThisPcAsync(mgr, $"update file {newerZip}");
			for (int i = 0; (i < 120) && !Said(before, "gamer.farm was closed first"); i++) {
				await Task.Delay(100);
			}
			exitFlag.SetValue(null, false);
			Check("update file, a newer test build that stopped before the swap: the release is still skipped",
				Said(before, "gamer.farm was closed first") && !exited && (GamerFarm.Core.UpdateCheck.Skipped == "v" + newer),
				$"{exited} {GamerFarm.Core.UpdateCheck.Skipped}");
			for (int i = 0; (i < 50) && GamerFarm.Core.SelfUpdate.Busy; i++) {
				await Task.Delay(100);
			}
			Settle(swapped);
			GamerFarm.Core.UpdateCheck.Skipped = null;
		}

		// 6. A package never has a backups/ folder (the 'backup' command's, every saved login in it) or a zip in it - on
		// Windows, Linux or a Mac.
		string ps1 = Src("tools/package-release.ps1");
		int fn = ps1.IndexOf("function Assert-Clean(", StringComparison.Ordinal);
		string assertClean = fn < 0 ? "" : ps1[fn..(ps1.IndexOf("\n}\n", fn, StringComparison.Ordinal) + 2)];
		string? shell = OperatingSystem.IsWindows() ? "powershell.exe"
			: (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Select(static d => Path.Combine(d, "pwsh")).FirstOrDefault(File.Exists);
		int Package(params string[] files) {
			string dir = Path.Combine(tmpRoot, "pkg-" + Guid.NewGuid().ToString("N")[..8]);
			foreach (string f in files) {
				Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir, f))!);
				File.WriteAllText(Path.Combine(dir, f), "x");
			}
			string script = dir + ".ps1";
			File.WriteAllText(script, "$ErrorActionPreference = 'Stop'\n" + assertClean + "\nAssert-Clean '" + dir.Replace("'", "''") + "'\n");
			var psi = new System.Diagnostics.ProcessStartInfo(shell!) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
			foreach (string a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script }) {
				psi.ArgumentList.Add(a);
			}
			using var p = System.Diagnostics.Process.Start(psi)!;
			_ = p.StandardOutput.ReadToEndAsync();
			_ = p.StandardError.ReadToEndAsync();
			return p.WaitForExit(60_000) ? p.ExitCode : -1;
		}
		if ((shell != null) && (assertClean.Length > 0)) {
			int clean = Package("gamerFarm.exe", "wwwroot/app.js", "README.md");
			int backups = Package("gamerFarm.exe", "backups/gamer.farm-backup-2026-10-06.zip");
			int strayZip = Package("gamerFarm.exe", "gamer.farm-v1.7.2-portable.zip");
			int deepZip = Package("gamerFarm.exe", "wwwroot/old.zip");
			Check("packaging: a clean build packs; a top-level backups/ or any zip in it is refused",
				(clean == 0) && (backups != 0) && (strayZip != 0) && (deepZip != 0), $"clean {clean}, backups {backups}, zip {strayZip}, deep zip {deepZip}");
		}
		const string ZipCheck = "| grep -E '^(config|logs|backups|tokens|state|authenticators)/|\\.zip$'; then echo \"FAIL: personal folders or a zip in the zip\"; exit 1; fi";
		Check("packaging: the Linux and Mac jobs refuse the same in what they zip",
			Src(".github/workflows/linux.yml").Contains("if unzip -Z1 \"$zip\" " + ZipCheck, StringComparison.Ordinal)
			&& Src(".github/workflows/macos.yml").Contains("if unzip -Z1 \"$name\" " + ZipCheck, StringComparison.Ordinal));
	} finally {
		Environment.SetEnvironmentVariable("GAMERFARM_UPDATE_FEED", null);
		stopServing.Cancel();
		listener.Stop();
		exitFlag.SetValue(null, exitFlagBefore);
		Commands.Host = hostBefore;
		startP.SetValue(null, startBefore);
		exitP.SetValue(null, exitBefore);
		GamerFarm.Core.SelfUpdate.Fleet = fleetBefore;
		GamerFarm.Core.UpdateCheck.Skipped = null;
		su.GetField("_busy", AnyStatic)!.SetValue(null, 0);
		su.GetField("_handedOver", AnyStatic)!.SetValue(null, false);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── Steam chat: a command sent to an account goes in the log masked, as 'command from' has it - never word for word ─────
internal static async Task Block201Async() {
	const BindingFlags AnyInst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
	var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
	var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
		.GetField("_bots", AnyInst)!.GetValue(mgr)!;
	var me = new GamerFarm.Core.Bot("chatme", new GamerFarm.Config.BotConfig());
	var other = new GamerFarm.Core.Bot("chatfrom", new GamerFarm.Config.BotConfig());
	const ulong From = 900001;   // made up - one of "your own accounts", so its name needs no lookup
	typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(other, From);
	bots["chatme"] = me;
	bots["chatfrom"] = other;
	var social = new GamerFarm.Modules.Social(me);
	MethodInfo onChat = typeof(GamerFarm.Modules.Social).GetMethod("OnChatMessage", AnyInst)!;
	string[] sent = ["/set new SteamPassword hunter2", "/answer hunter2", "!redeem AAAAA-BBBBB-CCCCC", "!set\tWebPassword\thunter2", "/anwser hunter2", "alt: 2BCDF"];
	long seq = Log.Recent(1).LastOrDefault()?.Seq ?? 0;

	foreach (string s in sent) {
		onChat.Invoke(social, [From, s]);
	}

	List<string> Said() => [.. Log.Since(seq).Where(static e => e.Source == "chatme").Select(static e => e.Text)];
	SpinWait.SpinUntil(() => Said().Count(static l => l.Contains("message from", StringComparison.Ordinal)) >= sent.Length, 5000);
	List<string> said = Said();
	Check("steam chat: a command's 'message from' line has the secret masked - a password, an answer, a product key",
		(said.Count(static l => l.Contains("message from", StringComparison.Ordinal)) == sent.Length)
		&& !said.Any(static l => l.Contains("hunter2", StringComparison.Ordinal) || l.Contains("AAAAA-BBBBB", StringComparison.Ordinal)), string.Join(" | ", said));
	Check("steam chat: one of your own accounts answering '/2fa' - its Steam Guard code stays out of the log",
		said.Any(static l => l.Contains("message from chatfrom: alt: *****", StringComparison.Ordinal)) && !said.Any(static l => l.Contains("2BCDF", StringComparison.Ordinal)),
		string.Join(" | ", said));
	Check("steam chat: ...and still says which command it was", said.Any(static l => l.Contains("message from chatfrom: /set new SteamPassword ***", StringComparison.Ordinal)),
		string.Join(" | ", said));
	await me.DisposeAsync();
	await other.DisposeAsync();
}

// ── free text keeps the spaces it was typed with: the command word and the account split at any white space, not the rest ──
internal static async Task Block202Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-tail-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	GamerFarm.Core.BotManager? host = Commands.Host;
	Type hostType = typeof(GamerFarm.Plugins.IPluginHost).Assembly.GetType("GamerFarm.Plugins.Host")!;
	var hosts = (IList) typeof(GamerFarm.Plugins.PluginHost).GetField("Hosts", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
	object? plugin = null;

	try {
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		var robo = new GamerFarm.Core.Bot("robo", new GamerFarm.Config.BotConfig());
		bots["robo"] = robo;

		const string Odd = "a\u3000b\u00a0c  d";
		await Commands.RunAsync(mgr, "gamename robo " + Odd);
		Check("gamename: a no-break space, an ideographic space and two spaces in the name are kept as typed", robo.Cfg.CustomGameName == Odd, robo.Cfg.CustomGameName);
		await Commands.RunAsync(mgr, "set robo CustomGameName x\u00a0y  z");
		Check("set <account> CustomGameName: the value keeps its spaces", robo.Cfg.CustomGameName == "x\u00a0y  z", robo.Cfg.CustomGameName);
		await Commands.RunAsync(mgr, "set robo AutoReply hi\u00a0there  you");
		Check("set <account> AutoReply: the value keeps its spaces", robo.Cfg.AutoReply == "hi\u00a0there  you", robo.Cfg.AutoReply);
		await Commands.RunAsync(mgr, "set WebPassword pa\u00a0ss  w\u3000rd");
		Check("set WebPassword: a password with a no-break space in it is the password typed", mgr.Global.WebPassword == "pa\u00a0ss  w\u3000rd", mgr.Global.WebPassword);
		await Commands.RunAsync(mgr, "set\tWebPassword\thunter2");
		Check("set: a tab between the words is still a gap", mgr.Global.WebPassword == "hunter2", mgr.Global.WebPassword);

		string redeem = await Commands.RunAsync(mgr, "redeem C:\\no\u00a0such  folder\\keys.txt");
		Check("redeem <file>: the path is the one typed", redeem.Contains("'C:\\no\u00a0such  folder\\keys.txt'", StringComparison.Ordinal), redeem);
		string import = await Commands.RunAsync(mgr, "import asf C:\\no\u00a0such\u3000dir force");
		Check("import <tool> <path>: the path is the one typed", import == "There's no folder at C:\\no\u00a0such\u3000dir", import);

		// A Telegram message on two lines: the line break is a gap between words, not part of the path or the group.
		string asfDir = Path.Combine(tmpRoot, "asf\u00a0here");
		Directory.CreateDirectory(asfDir);
		string twoLines = await Commands.RunAsync(mgr, "import asf " + asfDir + "\nforce");
		Check("import <tool> <path>\\nforce: the path stops at the line break, and 'force' on the next line is still 'force'",
			!twoLines.StartsWith("There's no folder", StringComparison.Ordinal) && !twoLines.Contains("force", StringComparison.Ordinal), twoLines);
		string group = await Commands.RunAsync(mgr, "joingroup all gamerfarm\r\nthanks");
		Check("joingroup all <group>\\n...: the group is the group, not run into the next line", !group.Contains("doesn't look like a Steam group", StringComparison.Ordinal), group);

		// Steam chat: the line isn't put back together with one space between the words.
		Commands.Host = mgr;
		await Commands.RunAsync("gamename robo q\u00a0r  s", "robo");
		Check("steam chat: gamename keeps the spaces too", robo.Cfg.CustomGameName == "q\u00a0r  s", robo.Cfg.CustomGameName);
		Check("steam chat: this account put in after the command keeps the rest as typed",
			Commands.ThisBotFilledIn(mgr, "human  week\u00a0y", "robo") == "human robo week\u00a0y", Commands.ThisBotFilledIn(mgr, "human  week\u00a0y", "robo"));

		// Telegram and Discord: the rest of the line, as typed.
		Type notifier = typeof(GamerFarm.Core.Bot).Assembly.GetType("GamerFarm.Core.Notifier")!;
		var (first, rest) = ((string, string)) notifier.GetMethod("CommandWords", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, ["gamename\trobo a\u3000b  c"])!;
		Check("telegram/discord: the command word split at a tab, the rest as typed", (first == "gamename") && (rest == "robo a\u3000b  c"), $"{first} / {rest}");

		// A plugin's command gets its words as it always did: split at spaces, a no-break space inside a word.
		plugin = Activator.CreateInstance(hostType, [mgr, "harness-tail"])!;
		((GamerFarm.Plugins.IPluginHost) plugin).AddCommand("echoargs", "", "", static a => Task.FromResult(string.Join("|", a)));
		hosts.Add(plugin);
		string echoed = await Commands.RunAsync(mgr, "echoargs a\u00a0b c");
		Check("plugin command: its words are split at spaces, as before", echoed == "a\u00a0b|c", echoed);
	} finally {
		if (plugin != null) {
			hosts.Remove(plugin);
		}

		Commands.Host = host;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── the window's up arrow: it asks whether a line holds a secret (which do: the secrets table) ───────────────────────────────
internal static void Block203() {
	string window = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Windows", "MainWindow.cs"));
	Check("history: the window asks whether the line holds a secret, not whether the log changed it",
		window.Contains("Commands.HoldsSecret(line)", StringComparison.Ordinal) && !window.Contains("Commands.LineForLog(line) == line", StringComparison.Ordinal));
}

// ── a punctuation mark before the command word: '!' is a prefix like '/' (anything else: the secrets table) ────────────────
internal static async Task Block204Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-bang-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	GamerFarm.Core.BotManager? host = Commands.Host;

	try {
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		bots["alt"] = new GamerFarm.Core.Bot("alt", new GamerFarm.Config.BotConfig());

		string bang = await Commands.RunAsync(mgr, "!status");
		Check("'!status' runs status, as ArchiSteamFarm's habit is", !bang.Contains("not a command", StringComparison.Ordinal) && bang.Contains("alt", StringComparison.Ordinal), bang);
		Commands.Host = mgr;
		string exit = await Commands.RunAsync("!exit", "alt");
		string set = await Commands.RunAsync("!set WebPassword stolen1", "alt");
		Check("guards: '!exit' and '!set' from Steam chat meet the same guards as '/exit' and '/set'",
			exit.Contains("at the PC", StringComparison.Ordinal) && set.Contains("at the PC", StringComparison.Ordinal), $"{exit} / {set}");
		Type notifier = typeof(GamerFarm.Core.Bot).Assembly.GetType("GamerFarm.Core.Notifier")!;
		string? needs = (((string?, string)) notifier.GetMethod("ConfirmGuard", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, ["!remove", "alt"])!).Item1;
		Check("guards: '!remove alt' on Telegram or Discord still asks for confirm", needs == "remove", needs ?? "null");
	} finally {
		Commands.Host = host;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 'set' with the value stuck on the key by '=': the "no such setting" reply doesn't say the value back ────────────────
internal static async Task Block205Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-seteq-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		bots["robo"] = new GamerFarm.Core.Bot("robo", new GamerFarm.Config.BotConfig());

		foreach (string line in (string[]) ["set robo SteamPassword=hunter2xyz extra", "set WebPassword=hunter2 x", "set robo \"SteamPassword:hunter2\" x", "set WebPassword:hunter2"]) {
			string reply = await Commands.RunAsync(mgr, line);
			var logged = (List<string>) typeof(Commands).GetMethod("ExchangeLines", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, ["window", line, reply])!;
			Check($"set: '{line}' - the value is in neither the reply nor the log", !reply.Contains("hunter2", StringComparison.Ordinal)
				&& !logged.Any(static l => l.Contains("hunter2", StringComparison.Ordinal)), string.Join(" | ", logged));
		}

		string named = await Commands.RunAsync(mgr, "set robo SteamPassword=hunter2xyz extra");
		Check("set: ...'Key=value' is the setting it names, and the reply names the key", named.StartsWith("robo.SteamPassword = (set)", StringComparison.Ordinal), named);
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── addlicense: an ID already being added to an account by another addlicense isn't asked for twice ──────────────────────
internal static async Task Block206Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-licclaim-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	TimeSpan replyWithin = Commands.ReplyWithin;
	Commands.ReplyWithin = TimeSpan.FromMilliseconds(300);
	const BindingFlags AnyInst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
	var hold = new HoldHandler();
	var going = (IEnumerable) typeof(Commands).GetField("Going", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
	int Going() {
		lock (going) {
			return going.Cast<object>().Count();
		}
	}
	long seq = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
	GamerFarm.Core.Bot? b = null;

	try {
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", AnyInst)!.GetValue(mgr)!;
		b = new GamerFarm.Core.Bot("licclaim", new GamerFarm.Config.BotConfig());
		typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(b, GamerFarm.Core.BotState.Online);
		typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(b, 3UL);
		var web = (GamerFarm.Core.WebSession) typeof(GamerFarm.Core.Bot).GetProperty("Web", AnyInst)!.GetValue(b)!;
		web.Init(3, "test-token");
		typeof(GamerFarm.Core.WebSession).GetField("_http", AnyInst)!.SetValue(web, new HttpClient(hold, disposeHandler: false));
		bots["licclaim"] = b;

		string first = await Commands.RunAsync(mgr, "addlicense licclaim 71123,71456");
		string second = await Commands.RunAsync(mgr, "addlicense licclaim 71456 71789");
		hold.Release();

		for (int i = 0; (i < 300) && (Going() > 0); i++) {
			await Task.Delay(100);
		}

		int asked456;

		lock (hold.Asked) {
			asked456 = hold.Asked.Count(static u => u.Contains("/addfreelicense/71456", StringComparison.Ordinal));
		}

		// The second batch's answer goes in the log just after its work is done - polled for, not read at once.
		List<string> said = [];

		for (int i = 0; (i < 150) && !said.Any(static l => l.Contains("71456 - already being added", StringComparison.Ordinal)); i++) {
			await Task.Delay(20);
			said = [.. Log.Since(seq).Where(static e => e.Source == "licclaim").Select(static e => e.Text)];
		}

		Check("addlicense: overlapping batches on one account ask for the shared ID once",
			first.Contains("still adding", StringComparison.Ordinal) && second.Contains("still adding", StringComparison.Ordinal) && (asked456 == 1)
			&& hold.Asked.Any(static u => u.Contains("/addfreelicense/71789", StringComparison.Ordinal)), $"{asked456} asks for 71456; {first} / {second}");
		Check("addlicense: ...and the second says the shared one was already being added",
			said.Any(static l => l.Contains("71456 - already being added", StringComparison.Ordinal)), string.Join(" | ", said));
	} finally {
		hold.Release();

		for (int i = 0; (i < 300) && (Going() > 0); i++) {
			await Task.Delay(100);
		}

		if (b != null) {
			await b.DisposeAsync();
		}

		Commands.ReplyWithin = replyWithin;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 'freegames all': an account that signed out before its turn, or during its claim, isn't claimed for or put off 2 hours ──
internal static async Task Block207Async() {
	const BindingFlags AnyInst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
	const BindingFlags AnyStatic = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
	Type fgT = typeof(GamerFarm.Modules.FreeGames);
	PropertyInfo fetchP = fgT.GetProperty("Fetch", AnyStatic)!, claimP = fgT.GetProperty("Claim", AnyStatic)!, pausesP = fgT.GetProperty("NoPauses", AnyStatic)!;
	object? fetchBefore = fetchP.GetValue(null), claimBefore = claimP.GetValue(null);
	FieldInfo giveawaysF = fgT.GetField("_giveaways", AnyStatic)!;
	var verdicts = (IDictionary) fgT.GetField("Verdicts", AnyStatic)!.GetValue(null)!;
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-freegames-signout-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	List<GamerFarm.Core.Bot> made = [];
	string search = System.Text.Json.JsonSerializer.Serialize(new { success = 1, results_html = "<a href=\"https://store.example/app/3999101/\" data-ds-appid=\"3999101\">x</a>", total_count = 1 },
		new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
	Task<string?> FakeStore(string url, CancellationToken ct) =>
		Task.FromResult<string?>(url.Contains("/search/results/", StringComparison.Ordinal) ? search
			: url.Contains("filters=packages", StringComparison.Ordinal) ? """{"3999101":{"success":true,"data":{"package_groups":[{"subs":[{"packageid":5999101,"price_in_cents_with_discount":0}]}]}}}"""
			: """{"3999101":{"success":true,"data":{"type":"game","name":"Fake Out Giveaway","is_free":false,"price_overview":{"discount_percent":100}}}}""");
	List<string> claims = [];
	Func<GamerFarm.Core.Bot, Task<GamerFarm.Modules.FreeGames.ClaimResult>> onClaim = null!;
	Task<GamerFarm.Modules.FreeGames.ClaimResult> FakeClaim(GamerFarm.Core.Bot b, uint id, bool app, CancellationToken ct) {
		lock (claims) {
			claims.Add(b.Name);
		}

		return onClaim(b);
	}
	var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
	var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager).GetField("_bots", AnyInst)!.GetValue(mgr)!;
	void SignOut(GamerFarm.Core.Bot b) => typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(b, GamerFarm.Core.BotState.Stopped);
	GamerFarm.Modules.FreeGames Ready(string name) {
		var b = new GamerFarm.Core.Bot(name, new GamerFarm.Config.BotConfig { ClaimFree = GamerFarm.Modules.FreeClaims.Games });
		typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(b, GamerFarm.Core.BotState.Online);
		typeof(GamerFarm.Core.WebSession).GetProperty("Ready")!.SetValue(typeof(GamerFarm.Core.Bot).GetProperty("Web", AnyInst)!.GetValue(b), true);
		var owned = new List<GamerFarm.Core.Library.Entry> { new(730, "CS2", 100, DateTime.MinValue, 0) };
		typeof(GamerFarm.Core.Library).GetField("_games", AnyInst)!.SetValue(b.Library, owned);
		typeof(GamerFarm.Core.Library).GetField("_byApp", AnyInst)!.SetValue(b.Library, owned.ToDictionary(static e => e.AppId));
		typeof(GamerFarm.Core.Library).GetProperty("Ready")!.SetValue(b.Library, true);
		var free = new GamerFarm.Modules.FreeGames(b);
		b.AddModule(free);
		bots[name] = b;
		made.Add(b);

		return free;
	}
	void Fresh() {
		giveawaysF.SetValue(null, (DateTime.MinValue, new List<string>()));
		lock (verdicts) {
			verdicts.Clear();
		}
		lock (claims) {
			claims.Clear();
		}
	}
	int Failed(GamerFarm.Modules.FreeGames f) => ((IDictionary) fgT.GetField("_failed", AnyInst)!.GetValue(f)!).Count;
	var nothing = new GamerFarm.Modules.FreeGames.ClaimResult(false, SteamKit2.EPurchaseResultDetail.Timeout, new GamerFarm.Core.Said("no usable answer from Steam"));

	try {
		fetchP.SetValue(null, (Func<string, CancellationToken, Task<string?>>) FakeStore);
		claimP.SetValue(null, (Func<GamerFarm.Core.Bot, uint, bool, CancellationToken, Task<GamerFarm.Modules.FreeGames.ClaimResult>>) FakeClaim);
		pausesP.SetValue(null, true);

		// 1. Two accounts, one after the other: the first one's claim signs the other out before its turn.
		Fresh();
		var one = Ready("fgout1");
		var two = Ready("fgout2");
		// Answered a moment later, as Steam does - so the second account's turn is already lined up when the first signs it out.
		onClaim = async b => {
			await Task.Delay(50);

			foreach (GamerFarm.Core.Bot x in made.Where(x => x != b)) {
				SignOut(x);
			}

			return new GamerFarm.Modules.FreeGames.ClaimResult(true, SteamKit2.EPurchaseResultDetail.NoDetail, default);
		};
		string all = await Commands.RunAsync(mgr, "freegames all");
		string later = claims.Count > 0 ? (claims[0] == "fgout1" ? "fgout2" : "fgout1") : "";
		Check("freegames all: an account signed out before its turn isn't claimed for, and says it's not logged in",
			(claims.Count == 1) && all.Contains($"{later}: not logged in", StringComparison.Ordinal) && (Failed(one) + Failed(two) == 0), $"{string.Join(",", claims)}: {all}");

		// 2. One account, signed out while its own claim was out: no 2-hour wait saved, and the reply says it signed out.
		Fresh();
		var third = Ready("fgout3");
		onClaim = b => {
			SignOut(b);

			return Task.FromResult(nothing);
		};
		string cut = await Commands.RunAsync(mgr, "freegames fgout3");
		Check("freegames: a claim cut by a sign-out isn't put off for 2 hours, and the reply says it signed out - not 'no usable answer'",
			(Failed(third) == 0) && cut.Contains("signed out", StringComparison.Ordinal) && !cut.Contains("no usable answer", StringComparison.Ordinal), cut);
	} finally {
		fetchP.SetValue(null, fetchBefore);
		claimP.SetValue(null, claimBefore);
		pausesP.SetValue(null, false);
		Fresh();

		foreach (GamerFarm.Core.Bot b in made) {
			await b.DisposeAsync();
		}

		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── secrets: what a pasted password, a product key, a proxy password or the Telegram link could still reach ──────
internal static async Task Block208Async() {
	string SrcS4(string rel) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", rel)).Replace("\r\n", "\n");
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	GamerFarm.Core.BotManager? host = Commands.Host;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-secrets-pasted-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	Type notifierS4 = typeof(GamerFarm.Core.Bot).Assembly.GetType("GamerFarm.Core.Notifier")!;
	FieldInfo nHttp = notifierS4.GetField("Http", BindingFlags.NonPublic | BindingFlags.Static)!;
	FieldInfo nBotName = notifierS4.GetField("_botName", BindingFlags.NonPublic | BindingFlags.Static)!;
	object? nHttpBefore = nHttp.GetValue(null);
	long LastSeq() => Log.Recent(1).LastOrDefault()?.Seq ?? 0;

	try {
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		bots["alt"] = new GamerFarm.Core.Bot("alt", new GamerFarm.Config.BotConfig());
		Commands.Host = mgr;
		List<string> Logged(string line, string reply) =>
			(List<string>) typeof(Commands).GetMethod("ExchangeLines", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, ["window", line, reply])!;

		// 1. The dashboard's console: the server says whether a line holds a secret and how it may be shown, and the page
		// keeps (and shows) only that.
		Type webT = typeof(GamerFarm.Web.WebHost);
		MethodInfo? answerM = webT.GetMethod("CommandAnswer", BindingFlags.NonPublic | BindingFlags.Static);
		object? answered = answerM?.Invoke(null, ["set WebPassword hunter2", "WebPassword is set"]);
		string PropS4(object? o, string name) => o?.GetType().GetProperty(name)?.GetValue(o)?.ToString() ?? "";
		Check("dashboard console: /api/command says the line holds a secret, and gives it masked",
			(PropS4(answered, "holdsSecret") == "True") && (PropS4(answered, "line") == "set WebPassword ***") && (PropS4(answered, "output") == "WebPassword is set"),
			answerM == null ? "no CommandAnswer" : $"{PropS4(answered, "holdsSecret")} / {PropS4(answered, "line")}");
		object? plain = answerM?.Invoke(null, ["status alt", "fine"]);
		Check("dashboard console: ...and a line with none as typed", (PropS4(plain, "holdsSecret") == "False") && (PropS4(plain, "line") == "status alt"));
		MethodInfo? keptM = webT.GetMethod("HistoryKept", BindingFlags.NonPublic | BindingFlags.Static);
		var keptS4 = keptM?.Invoke(null, [new List<string?> { "status alt", "set WebPassword hunter2", "redeem AAAAABBBBBCCCCC", "pasue alt", "$ecret99", null, "answer 12345" }]) as List<string>;
		Check("dashboard console: a saved list is checked once signed in - only the lines with no secret stay",
			keptS4?.SequenceEqual(["status alt", "pasue alt"]) == true, keptS4 == null ? "no HistoryKept" : string.Join(" | ", keptS4));
		string js = SrcS4("wwwroot/app.js");
		string host4 = SrcS4("Web/WebHost.cs");
		int sendAt = js.IndexOf("function sendCommand(", StringComparison.Ordinal);
		string sendFn = sendAt < 0 ? "" : js[sendAt..js.IndexOf("\n}\n", sendAt, StringComparison.Ordinal)];
		int runAt = js.IndexOf("async function run(line)", StringComparison.Ordinal);
		string runFn = runAt < 0 ? "" : js[runAt..js.IndexOf("\n}\n", runAt, StringComparison.Ordinal)];
		Check("dashboard console: a line goes under the up arrow only once the server says it holds no secret",
			(sendFn.IndexOf("!res.holdsSecret", StringComparison.Ordinal) is > 0 and int heldAt) && (sendFn.IndexOf("history.unshift(line)", StringComparison.Ordinal) > heldAt)
			&& !js.Contains("let history = JSON.parse(localStorage.getItem('gamerfarm-history')", StringComparison.Ordinal), sendFn);
		Check("dashboard console: the echo is the masked line the server sends back, never the line as typed",
			!runFn.Contains("&gt; ${esc(line)}", StringComparison.Ordinal) && runFn.Contains("res.line", StringComparison.Ordinal));
		Check("dashboard console: the saved list is asked about once signed in, and goes on sign-out",
			js.Contains("'/api/command/history'", StringComparison.Ordinal) && host4.Contains("app.MapPost(\"/api/command/history\"", StringComparison.Ordinal)
			&& js.Contains("localStorage.removeItem('gamerfarm-history')", StringComparison.Ordinal)
			&& js.Contains("if (res.status === 401) { forgetHistory();", StringComparison.Ordinal));

		// 2 and 3, what a key or a password pasted shows: the secrets table.

		// 4. The window: the question is the one up at the first key, and a line typed while one was up is never run.
		Type? watchT = typeof(Commands).Assembly.GetType("GamerFarm.Windows.QuestionWatch");
		ConstructorInfo questionCtor = typeof(Prompt.Question).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance)[0];
		Prompt.Question q1 = (Prompt.Question) questionCtor.Invoke(["Steam password", true, "alt"]);
		Prompt.Question q2 = (Prompt.Question) questionCtor.Invoke(["Steam Guard code", false, "other"]);
		string Line4(Action<object> typing, Prompt.Question? atEnter) {
			if (watchT == null) {
				return "no QuestionWatch";
			}

			object w = Activator.CreateInstance(watchT)!;
			typing(w);
			object result = watchT.GetMethod("Enter")!.Invoke(w, [atEnter])!;
			object? verdict = result.GetType().GetField("Item1")!.GetValue(result);
			object? question = result.GetType().GetField("Item2")!.GetValue(result);

			return $"{verdict}{(question == null ? "" : ":" + ((Prompt.Question) question).Text)}";
		}

		void Key(object w, bool empty, Prompt.Question? up) => watchT!.GetMethod("Key")!.Invoke(w, [empty, up]);
		void Changed(object w, Prompt.Question? up) => watchT!.GetMethod("Changed")!.Invoke(w, [up]);
		string answeredElsewhere = Line4(w => { Key(w, true, q1); Key(w, false, q1); Changed(w, null); }, null);
		string cameAndWent = Line4(w => { Key(w, true, null); Changed(w, q1); Changed(w, null); Key(w, false, null); }, null);
		string forIt = Line4(w => { Key(w, true, q1); Key(w, false, q1); }, q1);
		string forAnother = Line4(w => { Key(w, true, q1); Changed(w, null); Changed(w, q2); }, q2);
		string command = Line4(w => { Key(w, true, null); Key(w, false, null); }, null);
		string upMidway = Line4(w => { Key(w, true, null); Changed(w, q1); }, q1);
		Check("window: a password typed for a question answered elsewhere before Enter is dropped, not run", answeredElsewhere == "Drop", answeredElsewhere);
		Check("window: ...and so is a line typed while a question came and went", cameAndWent == "Drop", cameAndWent);
		Check("window: a line typed for the question up answers it, and only that one",
			(forIt == "Answer:Steam password") && (forAnother == "Drop") && (upMidway == "Answer:Steam password"), $"{forIt} / {forAnother} / {upMidway}");
		Check("window: with no question up at all, it's a command", command == "Run", command);
		string mw = SrcS4("Windows/MainWindow.cs");
		Check("window: the box tells the watch about every key, and Enter asks it rather than reading the question then",
			mw.Contains("_question.Key(", StringComparison.Ordinal) && mw.Contains("_question.Enter(Prompt.Current)", StringComparison.Ordinal)
			&& !mw.Contains("Prompt.Question? question = Prompt.Current;", StringComparison.Ordinal));

		// 5. The console: no secret under the up arrow, and the board shows the line masked.
		string program = SrcS4("Program.cs");
		Check("console: a line holding a secret isn't kept for the up arrow", program.Contains("&& !Commands.HoldsSecret(result)", StringComparison.Ordinal));
		Check("console: the live board shows the line as the log has it", program.Contains("showing.Show(Commands.LineForLog(line), output);", StringComparison.Ordinal)
			&& !program.Contains("showing.Show(line, output);", StringComparison.Ordinal));

		// 6. A proxy address with its password in it.
		MethodInfo buildProxy = typeof(GamerFarm.Core.Bot).GetMethod("BuildProxyHandler", BindingFlags.NonPublic | BindingFlags.Static)!;
		foreach (string bad in new[] { "user:hunter2@proxyhost:notaport", "http://user:hun/ter2@proxyhost:x" }) {
			GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { WebEnabled = false, WebProxy = bad };
			long mark = LastSeq();
			using (var handler = (HttpClientHandler) buildProxy.Invoke(null, [null])!) {
				List<string> said = [.. Log.Recent(500).Where(e => e.Seq > mark).Select(static e => e.Text)];
				Check($"proxy: '{bad.Replace("hunter2", "…", StringComparison.Ordinal).Replace("hun/ter2", "…", StringComparison.Ordinal)}' that won't parse is logged without its password",
					(said.Count > 0) && !said.Any(static t => t.Contains("hunter2", StringComparison.Ordinal) || t.Contains("ter2", StringComparison.Ordinal)), string.Join(" | ", said));
			}

			string? refused = GamerFarm.Config.Settings.Apply(new GamerFarm.Config.GlobalConfig(), GamerFarm.Config.Settings.FindGlobal("WebProxy")!, bad);
			string? refusedBot = GamerFarm.Config.Settings.Apply(new GamerFarm.Config.BotConfig(), GamerFarm.Config.Settings.FindBot("AccountProxy")!, bad);
			Check("proxy: set to one that won't parse, it's refused - without saying the password back",
				(refused != null) && (refusedBot != null) && !refused.Contains("ter2", StringComparison.Ordinal) && !refusedBot.Contains("ter2", StringComparison.Ordinal),
				$"{refused} / {refusedBot}");
		}

		GamerFarm.Config.Live.Global = mgr.Global;
		Check("proxy: a good one, or none, is still taken",
			(GamerFarm.Config.Settings.Apply(new GamerFarm.Config.GlobalConfig(), GamerFarm.Config.Settings.FindGlobal("WebProxy")!, "http://127.0.0.1:8080") == null)
			&& (GamerFarm.Config.Settings.Apply(new GamerFarm.Config.GlobalConfig(), GamerFarm.Config.Settings.FindGlobal("WebProxy")!, "") == null)
			&& (GamerFarm.Config.Settings.Apply(new GamerFarm.Config.BotConfig(), GamerFarm.Config.Settings.FindBot("AccountProxy")!, "socks5://10.0.0.2:1080") == null));
		string setReply = await Commands.RunAsync(mgr, "set WebProxy user:hunter2@proxyhost:notaport");
		Check("proxy: 'set WebProxy' with a bad one changes nothing, and neither the reply nor the log has the password",
			(mgr.Global.WebProxy.Length == 0) && !setReply.Contains("hunter2", StringComparison.Ordinal)
			&& !Logged("set WebProxy user:hunter2@proxyhost:notaport", setReply).Any(static l => l.Contains("hunter2", StringComparison.Ordinal)), setReply);

		// 7. The Telegram connect link: whoever opens it first is the owner, so its code stays out of the log.
		bool swapped = false;

		try {
			nHttp.SetValue(null, new HttpClient(new FakePing((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) {
				Content = new StringContent("{\"ok\":true,\"result\":{\"username\":\"nftestbot\"}}")
			}))));
			swapped = true;
		} catch (FieldAccessException) {
			// a readonly field: the check below fails, as it should
		}

		mgr.Global.TelegramBotToken = "123456:not-a-real-token-for-the-checks";
		mgr.Global.TelegramChatId = "";
		long tgMark = LastSeq();

		if (swapped) {
			await (Task<bool>) notifierS4.GetMethod("CheckTelegramTokenAsync", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [CancellationToken.None])!;
		}

		string pair = (string) notifierS4.GetField("PairCode", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
		List<string> tgSaid = [.. Log.Recent(500).Where(e => (e.Seq > tgMark) && (e.Source == "telegram")).Select(static e => e.Text)];
		Check("telegram: the bot found is said, but the connect link's code isn't in the log",
			swapped && (tgSaid.Count > 0) && !tgSaid.Any(t => t.Contains(pair, StringComparison.Ordinal)) && tgSaid.Any(static t => t.Contains("notify link", StringComparison.Ordinal)),
			string.Join(" | ", tgSaid));
		nBotName.SetValue(null, "@nftestbot");
		string here = await Commands.RunAtThisPcAsync(mgr, "notify link");
		string away = await Commands.RunAsync(mgr, "notify link");
		Check("telegram: 'notify link' at this PC gives the whole link; anywhere else it doesn't",
			here.Contains("https://t.me/nftestbot?start=" + pair, StringComparison.Ordinal) && !away.Contains(pair, StringComparison.Ordinal), $"{here} / {away}");
		Check("telegram: ...and the log file has it without the code",
			!Logged("notify link", here).Any(l => l.Contains(pair, StringComparison.Ordinal)) && !Log.Scrub("open https://t.me/nftestbot?start=" + pair).Contains(pair, StringComparison.Ordinal));
	} finally {
		nBotName.SetValue(null, "");

		try {
			nHttp.SetValue(null, nHttpBefore);
		} catch (FieldAccessException) {
			// never swapped
		}

		Commands.Host = host;
		GamerFarm.Config.Live.Global = realGlobal;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── free games: a look still out writes nothing after 'remove', or over a backup being restored ──────────────
internal static async Task Block209Async() {
	const BindingFlags AnyInst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
	const BindingFlags AnyStatic = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
	Type fgT = typeof(GamerFarm.Modules.FreeGames);
	PropertyInfo fetchP = fgT.GetProperty("Fetch", AnyStatic)!, claimP = fgT.GetProperty("Claim", AnyStatic)!, pausesP = fgT.GetProperty("NoPauses", AnyStatic)!;
	object? fetchBefore = fetchP.GetValue(null), claimBefore = claimP.GetValue(null);
	FieldInfo giveawaysF = fgT.GetField("_giveaways", AnyStatic)!;
	var verdicts = (IDictionary) fgT.GetField("Verdicts", AnyStatic)!.GetValue(null)!;
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-freegames-remove-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	List<GamerFarm.Core.Bot> made = [];
	string search = System.Text.Json.JsonSerializer.Serialize(new { success = 1, results_html = "<a href=\"https://store.example/app/3999301/\" data-ds-appid=\"3999301\">x</a>", total_count = 1 },
		new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
	Task<string?> FakeStore(string url, CancellationToken ct) =>
		Task.FromResult<string?>(url.Contains("/search/results/", StringComparison.Ordinal) ? search
			: url.Contains("filters=packages", StringComparison.Ordinal) ? """{"3999301":{"success":true,"data":{"package_groups":[{"subs":[{"packageid":5999301,"price_in_cents_with_discount":0}]}]}}}"""
			: """{"3999301":{"success":true,"data":{"type":"game","name":"Fake Stop Giveaway","is_free":false,"price_overview":{"discount_percent":100}}}}""");
	TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously), answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
	async Task<GamerFarm.Modules.FreeGames.ClaimResult> FakeClaim(GamerFarm.Core.Bot b, uint id, bool app, CancellationToken ct) {
		asked.TrySetResult();
		await answer.Task;

		return new GamerFarm.Modules.FreeGames.ClaimResult(true, SteamKit2.EPurchaseResultDetail.NoDetail, default);
	}
	var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
	var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager).GetField("_bots", AnyInst)!.GetValue(mgr)!;
	GamerFarm.Modules.FreeGames Ready(string name) {
		var b = new GamerFarm.Core.Bot(name, new GamerFarm.Config.BotConfig { ClaimFree = GamerFarm.Modules.FreeClaims.Games });
		typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(b, GamerFarm.Core.BotState.Online);
		typeof(GamerFarm.Core.WebSession).GetProperty("Ready")!.SetValue(typeof(GamerFarm.Core.Bot).GetProperty("Web", AnyInst)!.GetValue(b), true);
		var owned = new List<GamerFarm.Core.Library.Entry> { new(730, "CS2", 100, DateTime.MinValue, 0) };
		typeof(GamerFarm.Core.Library).GetField("_games", AnyInst)!.SetValue(b.Library, owned);
		typeof(GamerFarm.Core.Library).GetField("_byApp", AnyInst)!.SetValue(b.Library, owned.ToDictionary(static e => e.AppId));
		typeof(GamerFarm.Core.Library).GetProperty("Ready")!.SetValue(b.Library, true);
		var free = new GamerFarm.Modules.FreeGames(b);
		b.AddModule(free);
		bots[name] = b;
		made.Add(b);

		return free;
	}
	void Fresh() {
		giveawaysF.SetValue(null, (DateTime.MinValue, new List<string>()));
		lock (verdicts) {
			verdicts.Clear();
		}
		asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
		answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
	}
	string StateOf(string name) => Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", $"freegames-{name}.json");
	async Task Done(Task<int> look) {
		try {
			await look.WaitAsync(TimeSpan.FromSeconds(20));
		} catch (Exception e) when (e is not TimeoutException) {
			// how it ended isn't the point - what it wrote is
		}
	}

	try {
		fetchP.SetValue(null, (Func<string, CancellationToken, Task<string?>>) FakeStore);
		claimP.SetValue(null, (Func<GamerFarm.Core.Bot, uint, bool, CancellationToken, Task<GamerFarm.Modules.FreeGames.ClaimResult>>) FakeClaim);
		pausesP.SetValue(null, true);

		// 1. 'remove' while a claim is out: the account's files go, and the look finishing after doesn't write its state back.
		Fresh();
		GamerFarm.Config.ConfigStore.SaveBot("fgremoved", new GamerFarm.Config.BotConfig { ClaimFree = GamerFarm.Modules.FreeClaims.Games });
		Task<int> look = Ready("fgremoved").CheckAsync(true, CancellationToken.None);
		await asked.Task.WaitAsync(TimeSpan.FromSeconds(20));
		bool removed = await mgr.RemoveAsync("fgremoved");
		answer.TrySetResult();
		await Done(look);
		Check("free games: a look that ends after 'remove' doesn't write the removed account's state back",
			removed && !File.Exists(StateOf("fgremoved")), File.Exists(StateOf("fgremoved")) ? File.ReadAllText(StateOf("fgremoved")) : "removed: " + removed);

		// 2. A backup restored while a claim is out: the restored state is what's left, not this look's.
		Fresh();
		look = Ready("fgrestored").CheckAsync(true, CancellationToken.None);
		await asked.Task.WaitAsync(TimeSpan.FromSeconds(20));
		IDisposable restoring = await Task.Run(GamerFarm.Config.ConfigStore.BeginRestore);
		string restored = """{"Seen":["a/111"],"Failed":{},"QuietUntilTicks":0}""";
		File.WriteAllText(StateOf("fgrestored"), restored);
		answer.TrySetResult();
		await Done(look);
		string after = File.ReadAllText(StateOf("fgrestored"));
		restoring.Dispose();
		Check("free games: a look that ends while a backup is being restored doesn't write over the restored state", after == restored, after);
	} finally {
		fetchP.SetValue(null, fetchBefore);
		claimP.SetValue(null, claimBefore);
		pausesP.SetValue(null, false);
		answer.TrySetResult();
		giveawaysF.SetValue(null, (DateTime.MinValue, new List<string>()));
		lock (verdicts) {
			verdicts.Clear();
		}

		foreach (GamerFarm.Core.Bot b in made) {
			await b.DisposeAsync();
		}

		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── settings copies: a going back that didn't happen removes only the copies a start found nothing to do with ──
internal static void Block210() {
	const BindingFlags AnyStatic = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-settings-copies-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	string cfg = GamerFarm.Config.ConfigStore.ConfigDir;
	string cur = Build.Version;
	MethodInfo discard = typeof(GamerFarm.Core.Rollback).GetMethod("DiscardPending", AnyStatic)!;
	string Left() => string.Join(" ", Directory.GetFiles(GamerFarm.Core.Rollback.Folder).Select(Path.GetFileName));

	try {
		GamerFarm.Config.ConfigStore.SaveGlobal(new GamerFarm.Config.GlobalConfig());
		GamerFarm.Config.ConfigStore.SaveBot("rb5", new GamerFarm.Config.BotConfig { DiscoveryQueue = 2 });
		string taken = GamerFarm.Core.Rollback.Snapshot("v1.0.1");
		byte[] real = File.ReadAllBytes(taken);
		File.Delete(taken);
		string Copy(string at, byte[] bytes) {
			string p = Path.Combine(GamerFarm.Core.Rollback.Folder, $"before-1.0.1-from-{cur}-{at}.zip");
			File.WriteAllBytes(p, bytes);
			return p;
		}

		// 1. A copy that isn't a zip, one another program had open (antivirus, OneDrive) while the start read it, and one that
		// came after the start had looked: each was left to try again, and stays. Only the one found to need nothing goes.
		string notZip = Copy("20261006-140001", "zip"u8.ToArray());
		string locked = Copy("20261006-140002", real);
		string fine = Copy("20261006-140003", real);
		List<GamerFarm.Core.Rollback.Note> notes;

		using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None)) {
			notes = GamerFarm.Core.Rollback.RestoreMissing();
		}

		string later = Copy("20261006-140004", real);
		discard.Invoke(null, ["1.0.1"]);
		Check("settings copies: one that couldn't be read (not a zip, or held open by another program) stays for the next start",
			File.Exists(notZip) && File.Exists(locked), Left() + " | " + string.Join(" | ", notes.Select(static n => n.Detail ?? n.Line.ToEnglish())));
		Check("settings copies: ...and one the start never looked at stays", File.Exists(later), Left());
		Check("settings copies: one the start found nothing missing for still goes", !File.Exists(fine), Left());
		File.Delete(notZip);
		File.Delete(locked);
		File.Delete(later);

		// 2. A settings file of this install's that doesn't read: the copy was left to try again, so it stays.
		string held = Copy("20261006-140005", real);
		string good = File.ReadAllText(Path.Combine(cfg, "rb5.json"));
		File.WriteAllText(Path.Combine(cfg, "rb5.json"), "{ not json");
		GamerFarm.Core.Rollback.RestoreMissing();
		File.WriteAllText(Path.Combine(cfg, "rb5.json"), good);
		discard.Invoke(null, ["1.0.1"]);
		Check("settings copies: one passed over for a file of this install's that didn't read stays for the next start", File.Exists(held), Left());
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}
}
