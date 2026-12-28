using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── stuck-account alarm: says so and restarts once when it should be banking - and never on a healthy account ──
internal static void Block075() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	const BindingFlags I = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
	Type sw = typeof(GamerFarm.Core.StuckWatch);
	Dictionary<string, double> bankedMins = new(StringComparer.OrdinalIgnoreCase);
	List<string> restarts = [];
	PropertyInfo bankedProp = sw.GetProperty("BankedMinutes", S)!;
	PropertyInfo restartProp = sw.GetProperty("Restart", S)!;
	object oldBanked = bankedProp.GetValue(null)!, oldRestart = restartProp.GetValue(null)!;
	bankedProp.SetValue(null, (Func<GamerFarm.Core.Bot, double>) (b => bankedMins.GetValueOrDefault(b.Name)));
	restartProp.SetValue(null, (Func<GamerFarm.Core.Bot, Task>) (b => { restarts.Add(b.Name); return Task.CompletedTask; }));
	MethodInfo step = sw.GetMethod("Step", S)!;
	void Reset() { sw.GetMethod("Reset", S)!.Invoke(null, null); restarts.Clear(); bankedMins.Clear(); }
	var g = new GamerFarm.Config.GlobalConfig { StuckAlarm = true, StuckAlarmHours = 3 };

	GamerFarm.Core.Bot MakeBot(string name, GamerFarm.Core.BotState state, GamerFarm.Config.BotConfig? cfg = null) {
		var b = new GamerFarm.Core.Bot(name, cfg ?? new GamerFarm.Config.BotConfig { IdleGames = [730], CustomGameNameEnabled = false });
		typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(b, state);
		return b;
	}
	void Set(GamerFarm.Core.Bot b, string prop, object? v) => typeof(GamerFarm.Core.Bot).GetProperty(prop)!.SetValue(b, v);
	int AlarmsOf(string name) {
		var watches = (System.Collections.IDictionary) sw.GetField("Watches", S)!.GetValue(null)!;
		object? w = watches[name];
		return w == null ? -1 : (int) w.GetType().GetProperty("Alarms")!.GetValue(w)!;
	}
	// Minute by minute, the way the timer does it; "tick" can change things along the way.
	DateTime Run(IEnumerable<GamerFarm.Core.Bot> bots, DateTime from, int minutes, Action<int>? tick = null) {
		for (int i = 0; i < minutes; i++) {
			tick?.Invoke(i);
			step.Invoke(null, [bots, g, from.AddMinutes(i)]);
		}
		return from.AddMinutes(minutes);
	}

	DateTime thu = new(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc);   // a Thursday, well clear of Steam's maintenance
	var stuck = MakeBot("sw-stuck", GamerFarm.Core.BotState.Reconnecting);

	try {
		// Healthy robot: online, games on, for two whole days.
		Reset();
		var healthy = MakeBot("sw-healthy", GamerFarm.Core.BotState.Online);
		Set(healthy, "PlayingApps", new List<uint> { 730 });
		Run([healthy], thu, 48 * 60);
		Check("stuck alarm: a robot playing for two days never trips it", restarts.Count == 0 && AlarmsOf("sw-healthy") == 0);

		// Banking seen only through the lifetime total (between re-asserts nothing shows as playing) still counts.
		Reset();
		var quiet = MakeBot("sw-banking", GamerFarm.Core.BotState.Online);
		Run([quiet], thu, 24 * 60, i => bankedMins["sw-banking"] = i);
		Check("stuck alarm: minutes rising in the lifetime total count as banking", restarts.Count == 0 && AlarmsOf("sw-banking") == 0);

		// Stuck reconnecting: nothing before the threshold, one restart at it, a second word after another threshold, no loop.
		Reset();
		Run([stuck], thu, 179);
		Check("stuck alarm: nothing said before 3h", restarts.Count == 0 && AlarmsOf("sw-stuck") == 0);
		DateTime t = Run([stuck], thu.AddMinutes(179), 2);
		Check("stuck alarm: at 3h it's said and restarted once", restarts.SequenceEqual(["sw-stuck"]) && AlarmsOf("sw-stuck") == 1);
		t = Run([stuck], t, 3 * 60);
		Check("stuck alarm: still stuck 3h later - said again, not restarted again", restarts.Count == 1 && AlarmsOf("sw-stuck") == 2);
		t = Run([stuck], t, 12 * 60);
		Check("stuck alarm: then quiet - no restart loop over the next 12h", restarts.Count == 1 && AlarmsOf("sw-stuck") == 2);

		// It recovers, then gets stuck again inside 12h of the restart: said, but not restarted.
		Reset();
		t = Run([stuck], thu, 181);
		bankedMins["sw-stuck"] = 5;
		t = Run([stuck], t, 1);
		Check("stuck alarm: banking again clears it", AlarmsOf("sw-stuck") == 0);
		t = Run([stuck], t, 181);
		Check("stuck alarm: stuck again within 12h of a restart - said, not restarted", restarts.Count == 1 && AlarmsOf("sw-stuck") == 1);
		t = Run([stuck], t, 12 * 60, _ => bankedMins["sw-stuck"] += 1);
		t = Run([stuck], t, 181);
		Check("stuck alarm: 12h later a fresh stuck spell may restart again", restarts.Count == 2);

		// Every "never" case, each held for a whole day.
		void Never(string what, GamerFarm.Core.Bot b, DateTime from, int minutes = 24 * 60) {
			Reset();
			Run([b], from, minutes);
			Check($"stuck alarm never fires: {what}", restarts.Count == 0 && AlarmsOf(b.Name) <= 0, $"restarts {restarts.Count}, alarms {AlarmsOf(b.Name)}");
		}

		Never("disabled account", MakeBot("sw-off", GamerFarm.Core.BotState.Reconnecting, new GamerFarm.Config.BotConfig { Enabled = false, IdleGames = [730] }), thu);
		Never("account you stopped", MakeBot("sw-stopped", GamerFarm.Core.BotState.Stopped), thu);
		var paused = MakeBot("sw-paused", GamerFarm.Core.BotState.Online);
		Set(paused, "Paused", true);
		Never("paused", paused, thu);
		var blocked = MakeBot("sw-blocked", GamerFarm.Core.BotState.Online);
		Set(blocked, "PlayingBlocked", true);
		Never("you playing on it", blocked, thu);
		var finishing = MakeBot("sw-finishing", GamerFarm.Core.BotState.Online);
		Set(finishing, "Stopping", true);
		Never("finishing up", finishing, thu);
		Never("robot with nothing to play", MakeBot("sw-nothing", GamerFarm.Core.BotState.Online, new GamerFarm.Config.BotConfig { CustomGameNameEnabled = false }), thu);
		g.StuckAlarm = false;
		Never("the alarm switched off", MakeBot("sw-disabledalarm", GamerFarm.Core.BotState.Reconnecting), thu);
		g.StuckAlarm = true;

		// Steam's weekly maintenance (Tuesday 21:00 UTC to Wednesday 02:00): five hours down, never counted.
		DateTime tue = new(2026, 10, 6, 21, 0, 0, DateTimeKind.Utc);
		Never("Steam's weekly maintenance", MakeBot("sw-maint", GamerFarm.Core.BotState.Reconnecting), tue, 5 * 60);
		Reset();
		var maint = MakeBot("sw-maint2", GamerFarm.Core.BotState.Reconnecting);
		t = Run([maint], tue, 5 * 60 + 179);
		Check("stuck alarm: after maintenance the clock starts again from zero", restarts.Count == 0);
		Run([maint], t, 2);
		Check("stuck alarm: ...and a full threshold after it, it fires", restarts.Count == 1);

		// The PC asleep: 2h50m stuck, then a 40-minute gap - that's the machine, not the account.
		Reset();
		var sleeper = MakeBot("sw-sleep", GamerFarm.Core.BotState.Reconnecting);
		t = Run([sleeper], thu, 170);
		t = Run([sleeper], t.AddMinutes(40), 170);
		Check("stuck alarm: the PC waking from sleep starts every clock again", restarts.Count == 0 && AlarmsOf("sw-sleep") == 0);
		Run([sleeper], t, 20);
		Check("stuck alarm: ...counting from the wake", restarts.Count == 1);

		// A Steam Guard code it's waiting on: said, but never restarted over the question.
		Reset();
		Run([MakeBot("sw-guard", GamerFarm.Core.BotState.NeedsGuard)], thu, 4 * 60);
		Check("stuck alarm: waiting for a code - said, not restarted", restarts.Count == 0 && AlarmsOf("sw-guard") == 1);

		// Human mode: resting by its own plan never counts; a day it should be playing does.
		GamerFarm.Core.Bot Human(string name, GamerFarm.Core.BotState state, GamerFarm.Modules.HumanMode.Phase phase) {
			var b = MakeBot(name, state, new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:100", CustomGameNameEnabled = false });
			var hm = new GamerFarm.Modules.HumanMode(b);
			b.AddModule(hm);
			typeof(GamerFarm.Modules.HumanMode).GetField("_ticked", I)!.SetValue(hm, true);
			typeof(GamerFarm.Modules.HumanMode).GetField("_phase", I)!.SetValue(hm, phase);
			return b;
		}

		Never("human mode asleep", Human("sw-asleep", GamerFarm.Core.BotState.Online, GamerFarm.Modules.HumanMode.Phase.Asleep), thu);
		Never("human mode done for today", Human("sw-done", GamerFarm.Core.BotState.Online, GamerFarm.Modules.HumanMode.Phase.DoneForToday), thu);
		Never("human mode day off", Human("sw-dayoff", GamerFarm.Core.BotState.Online, GamerFarm.Modules.HumanMode.Phase.DayOff), thu);
		Never("human mode standing down for you", Human("sw-stood", GamerFarm.Core.BotState.Online, GamerFarm.Modules.HumanMode.Phase.StoodDown), thu);
		Never("human mode asleep and disconnected for a night", Human("sw-asleepdown", GamerFarm.Core.BotState.Reconnecting, GamerFarm.Modules.HumanMode.Phase.Asleep), thu, 11 * 60);

		Reset();
		Run([Human("sw-stale", GamerFarm.Core.BotState.Reconnecting, GamerFarm.Modules.HumanMode.Phase.Asleep)], thu, 12 * 60 + 3 * 60 + 2);
		Check("stuck alarm: asleep but down for 12h+ - the old phase isn't trusted, and it fires", restarts.Count == 1);

		Reset();
		Run([Human("sw-dayshift", GamerFarm.Core.BotState.Online, GamerFarm.Modules.HumanMode.Phase.Playing)], thu, 3 * 60 + 2);
		Check("stuck alarm: human mode meant to be playing, nothing running for 3h - fires", restarts.Count == 1);

		Reset();
		Run([Human("sw-nightidle", GamerFarm.Core.BotState.Reconnecting, GamerFarm.Modules.HumanMode.Phase.NightIdle)], thu, 3 * 60 + 2);
		Check("stuck alarm: human mode banking the night, disconnected 3h - fires", restarts.Count == 1);

		// The whole fleet at once: only the stuck one is touched.
		Reset();
		var fine = MakeBot("sw-fine", GamerFarm.Core.BotState.Online);
		Set(fine, "PlayingApps", new List<uint> { 440 });
		Run([fine, stuck, MakeBot("sw-stopped2", GamerFarm.Core.BotState.Stopped)], thu, 3 * 60 + 2);
		Check("stuck alarm: in a fleet only the stuck account is restarted", restarts.SequenceEqual(["sw-stuck"]));

		var text = (string) typeof(GamerFarm.Core.StuckWatch).GetMethod("Text")!.Invoke(null, [new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false })])!;
		Check("stuck alarm: 'stuck' answers with the alarm's state", text.StartsWith("Stuck-account alarm: on", StringComparison.Ordinal), text);
		Check("stuck alarm: on by default, 3h", new GamerFarm.Config.GlobalConfig().StuckAlarm && new GamerFarm.Config.GlobalConfig().StuckAlarmHours == 3);
	} finally {
		bankedProp.SetValue(null, oldBanked);
		restartProp.SetValue(null, oldRestart);
		Reset();
	}
}

// ── weekly report: off by default, once a week on the day, this week next to last ────────────────────────────────
internal static async Task Block076Async() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	Type wr = typeof(GamerFarm.Core.WeeklyReport);
	DateTime LastDue(DateTime now, int day, int hour) => (DateTime) wr.GetMethod("LastDue", S)!.Invoke(null, [now, day, hour])!;
	DateTime? Due(DateTime now, int day, int hour, string last) => (DateTime?) wr.GetMethod("Due", S)!.Invoke(null, [now, day, hour, last]);

	Check("weekly report: off by default", !new GamerFarm.Config.GlobalConfig().WeeklyReport);
	DateTime wed = new(2026, 9, 30, 15, 0, 0);   // a Wednesday
	Check("weekly report: the last Monday 10:00 before a Wednesday", LastDue(wed, 1, 10) == new DateTime(2026, 9, 28, 10, 0, 0));
	Check("weekly report: on the day but before the hour, it's last week's", LastDue(new DateTime(2026, 9, 28, 9, 0, 0), 1, 10) == new DateTime(2026, 9, 21, 10, 0, 0));
	Check("weekly report: switched on mid-week, nothing is sent at once", Due(wed, 1, 10, "") == null);
	Check("weekly report: switched on on the day after the hour, it goes", Due(new DateTime(2026, 9, 28, 11, 0, 0), 1, 10, "") == new DateTime(2026, 9, 28));
	Check("weekly report: sent this week - not again", Due(wed, 1, 10, "2026-09-28") == null);
	Check("weekly report: last sent a week ago - due", Due(new DateTime(2026, 10, 5, 10, 0, 0), 1, 10, "2026-09-28") == new DateTime(2026, 10, 5));
	Check("weekly report: the PC off on the day - it goes when it's back", Due(new DateTime(2026, 10, 7, 8, 0, 0), 1, 10, "2026-09-28") == new DateTime(2026, 10, 5));

	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-weekly-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state", "history"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		// Two weeks of history for one account: 2h a day this week, 1h a day last week, 3 cards and a value going 10 -> 12.50.
		DateTime today = DateTime.Now.Date;
		int cur = GamerFarm.PriceBook.CurrencyId;
		Dictionary<string, Dictionary<string, Dictionary<string, object>>> months = [];
		void Day(DateTime d, double minutes, int cards, decimal? value) {
			string m = d.ToString("yyyy-MM"), k = d.ToString("yyyy-MM-dd");
			if (!months.TryGetValue(m, out var days)) months[m] = days = [];
			days[k] = new() { ["wk-a"] = new Dictionary<string, object?> { ["Minutes"] = minutes, ["Cards"] = cards, ["Value"] = value, ["Currency"] = cur } };
		}
		for (int i = 1; i <= 7; i++) Day(today.AddDays(-i), 120, i == 3 ? 3 : 0, i == 1 ? 12.5m : null);
		for (int i = 8; i <= 14; i++) Day(today.AddDays(-i), 60, 0, i == 8 ? 10m : null);
		foreach (var (m, days) in months) {
			File.WriteAllText(Path.Combine(tmpRoot, "config", "state", "history", m + ".json"), System.Text.Json.JsonSerializer.Serialize(days));
		}
		typeof(GamerFarm.Core.History).GetMethod("Reload", S)!.Invoke(null, null);

		var bot = new GamerFarm.Core.Bot("wk-a", new GamerFarm.Config.BotConfig());
		// The card's lines as the log has them: the account's row and the All accounts row.
		(string Row, string All) Rows(DateTime day, bool r4r) {
			var card = (GamerFarm.Core.ReportCard) wr.GetMethod("Build", S)!.Invoke(null, [new[] { bot }, r4r, day, null])!;
			List<string> got = [.. card.Lines().Select(static l => l.Line.ToString())];

			return (got.First(static l => l.StartsWith("◈ wk-a:", StringComparison.Ordinal)), got.First(static l => l.StartsWith("◈ All accounts:", StringComparison.Ordinal)));
		}

		(string row, string fleet) = Rows(today, false);
		Check("weekly report: this week's hours from the history", row.StartsWith("◈ wk-a: 14h played", StringComparison.Ordinal), row);
		Check("weekly report: next to last week's", row.Contains("(last week 7h)", StringComparison.Ordinal), row);
		Check("weekly report: cards dropped this week", row.Contains("· 3 cards", StringComparison.Ordinal), row);
		Check("weekly report: the inventory's change over the week", row.Contains("inventory +" + GamerFarm.PriceBook.Symbol + "2.50", StringComparison.Ordinal), row);
		Check("weekly report: an All accounts line last", fleet.StartsWith("◈ All accounts: 14h played (last week 7h)", StringComparison.Ordinal), fleet);
		Check("weekly report: no rep4rep, no comments part", !row.Contains("comment", StringComparison.Ordinal));
		Check("weekly report: nothing listed - the part is left out, not '0 listed'", !row.Contains("listed", StringComparison.Ordinal), row);

		// A week earlier, the history starts inside "this week": nothing before it - no comparison, not "last week 0h" (his
		// first report read "last week 0m" for accounts that had run all week - hours were only recorded from 1.5.5).
		(row, fleet) = Rows(today.AddDays(-7), false);
		Check("weekly report: no hours on record before the week -> no 'last week'",
			row.StartsWith("◈ wk-a: 7h played", StringComparison.Ordinal) && !row.Contains("last week", StringComparison.Ordinal) && !fleet.Contains("last week", StringComparison.Ordinal), row);

		GamerFarm.Stats.Record(GamerFarm.Stats.KindListed, "wk-a");
		(row, _) = Rows(today.AddDays(1), true);
		Check("weekly report: cards listed for sale are counted", row.Contains("· 1 listed", StringComparison.Ordinal), row);
		Check("weekly report: rep4rep on, but no comments that week - left out, not '0 comments'", !row.Contains("comment", StringComparison.Ordinal), row);
		Check("weekly report: nothing known about the value - a dash, not a made-up change",
			(string) wr.GetMethod("Money", S)!.Invoke(null, [null])! == "—");
		await bot.DisposeAsync();
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		typeof(GamerFarm.Core.History).GetMethod("Reload", S)!.Invoke(null, null);

		try {
			Directory.Delete(tmpRoot, true);
		} catch {
			// a temp folder
		}
	}
}

// ── backup & restore: every file round-trips, anything else is refused ──────────────────────────────────────────
internal static async Task Block077Async() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	Type bk = typeof(GamerFarm.Core.Backup);
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	string rootA = Path.Combine(Path.GetTempPath(), "nf-backup-a-" + Guid.NewGuid().ToString("N"));
	string rootB = Path.Combine(Path.GetTempPath(), "nf-backup-b-" + Guid.NewGuid().ToString("N"));
	string rootC = Path.Combine(Path.GetTempPath(), "nf-backup-c-" + Guid.NewGuid().ToString("N"));
	string? Kind(string rel) => (string?) bk.GetMethod("Kind", S)!.Invoke(null, [rel]);
	int WriteFiles(byte[] zip) => (int) bk.GetMethod("WriteFiles", S)!.Invoke(null, [zip])!;

	try {
		GamerFarm.Config.ConfigStore.UseRoot(rootA);
		string cfg = GamerFarm.Config.ConfigStore.ConfigDir;
		void Put(string rel, string text) { string p = Path.Combine(cfg, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, text); }

		GamerFarm.Config.ConfigStore.SaveGlobal(new GamerFarm.Config.GlobalConfig { WebEnabled = false, WebPassword = "backup-test-pass", StatusEveryMinutes = 7 });
		GamerFarm.Config.ConfigStore.SaveBot("alt", new GamerFarm.Config.BotConfig { Enabled = false, SteamLogin = "altlogin", SteamPassword = "pw-alt", IdleGames = [730] });
		string[] ours = [
			"tokens/alt.token", "tokens/alt.access", "authenticators/alt.maFile", "state/secret.key", "state/history/2026-09.json",
			"state/lifetime.json", "state/lifetime-games.json", "state/human-alt.json", "state/hunt-alt.json", "state/comments-alt.json", "plugins/rep4rep.settings.json",
			"state/keys.json", "state/report.json", "state/weekly-report.json"];
		foreach (string rel in ours) {
			// Off Windows the key file is real (saving the settings above made it) and the saved secrets need it: a
			// pretend one written over it would leave them unreadable wherever the backup goes.
			if ((rel == "state/secret.key") && File.Exists(Path.Combine(cfg, rel))) {
				continue;
			}

			Put(rel, rel switch {
				"state/lifetime.json" => """{"alt": 1234}""",
				"state/lifetime-games.json" => """{"alt": 5678}""",
				"state/history/2026-09.json" => """{"2026-09-01":{"alt":{"Minutes":60,"Cards":2}}}""",
				"state/keys.json" => "[]",
				_ => "{\"x\":\"" + rel + "\"}"
			});
		}
		string[] notOurs = ["state/prices.json", "state/gamecatalog.json", ".appnames.json", "state/web-sessions.json", "gamerFarm.json.broken",
			"alt.json.1234.tmp", "state/import-pending.json", "plugins/x.json", "state/cheevo-alt.json"];
		foreach (string rel in notOurs) {
			Put(rel, "{}");
		}
		Directory.CreateDirectory(Path.Combine(rootA, "logs"));
		File.WriteAllText(Path.Combine(rootA, "logs", "gamerFarm-2026-09-30.log"), "a log line");

		byte[] zip = GamerFarm.Core.Backup.Create();
		GamerFarm.Core.Backup.Inspection look = GamerFarm.Core.Backup.Inspect(zip);
		string[] expected = [.. ours, "gamerFarm.json", "alt.json"];
		Check("backup: a fresh one checks out", look.Ok, look.Error ?? "");
		Check("backup: holds every file it should", expected.All(look.Files.Contains) && look.Files.Count == expected.Length, string.Join(",", look.Files));
		Check("backup: nothing it shouldn't - caches, logs, sessions, temp files", !look.Files.Any(f => notOurs.Contains(f)));
		Check("backup: knows the account and says it was made here", look.Accounts.SequenceEqual(["alt"]) && look.SameMachine);
		using (var za = new System.IO.Compression.ZipArchive(new MemoryStream(zip))) {
			Check("backup: has a manifest and a README", za.GetEntry("manifest.json") != null && za.GetEntry("README.txt") != null);
			using var sr = new StreamReader(za.GetEntry("README.txt")!.Open());
			Check("backup: the README says how to restore", sr.ReadToEnd().Contains("How to restore", StringComparison.Ordinal));
		}
		Check("backup: named by the day", GamerFarm.Core.Backup.FileName(new DateTime(2026, 9, 30)) == "gamer.farm-backup-2026-09-30.zip");

		// Restored into an empty config folder, every file comes back byte for byte.
		GamerFarm.Config.ConfigStore.UseRoot(rootB);
		int wrote = WriteFiles(zip);
		string cfgB = GamerFarm.Config.ConfigStore.ConfigDir;
		bool same = expected.All(rel => File.Exists(Path.Combine(cfgB, rel)) && File.ReadAllBytes(Path.Combine(cfgB, rel)).SequenceEqual(File.ReadAllBytes(Path.Combine(cfg, rel))));
		Check("restore: every file round-trips byte for byte", same && wrote == expected.Length, $"wrote {wrote}");
		Check("restore: nothing else appears", !notOurs.Any(rel => File.Exists(Path.Combine(cfgB, rel))) && !Directory.Exists(Path.Combine(rootB, "logs")));
		var bots = GamerFarm.Config.ConfigStore.LoadBots();
		Check("restore: the account and its secrets read back (same Windows user)", bots.TryGetValue("alt", out var alt) && alt.SteamPassword == "pw-alt" && alt.IdleGames.SequenceEqual([730u]));
		Check("restore: the settings read back, dashboard password included", GamerFarm.Config.ConfigStore.LoadGlobal() is { StatusEveryMinutes: 7, WebPassword: "backup-test-pass" });

		// The whole restore, in the running app: a manager on an empty folder picks up the account and the totals.
		GamerFarm.Config.ConfigStore.UseRoot(rootC);
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		string said = await GamerFarm.Core.Backup.RestoreAsync(mgr, zip);
		Check("restore: in the running app - says what it did", said.StartsWith("Restored 16 file(s)", StringComparison.Ordinal), said);   // 1.9.0: + a plugin's settings
		Check("restore: the account is there, as a fresh object from the file", mgr.Get("alt") is { } restored && restored.Cfg.SteamLogin == "altlogin" && !restored.Cfg.Enabled);
		Check("restore: the lifetime totals in memory are the restored ones", GamerFarm.Core.Lifetime.For("alt") == 1234 && GamerFarm.Core.Lifetime.GamesFor("alt") == 5678);
		Check("restore: the settings in use are the restored ones", mgr.Global.StatusEveryMinutes == 7);
		Check("restore: what was there before is kept as a backup first",
			Directory.GetFiles(Path.Combine(rootC, "backups"), "*-before-restore.zip").Length == 1);
		await mgr.DisposeAsync();

		// Secrets that can't be opened here keep the ones in use.
		var restoredCfg = new GamerFarm.Config.GlobalConfig { WebPassword = "" };
		bool kept = (bool) bk.GetMethod("KeepSecrets", S)!.Invoke(null, [restoredCfg, new GamerFarm.Config.GlobalConfig { WebPassword = "still-mine" }])!;
		Check("restore: a dashboard password that won't open here keeps the current one", kept && restoredCfg.WebPassword == "still-mine");

		// ── zips it must refuse, and write nothing from ──
		byte[] Zip(params (string Name, byte[] Data)[] entries) {
			using MemoryStream ms = new();
			using (var z = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true)) {
				foreach (var (name, data) in entries) {
					using Stream s = z.CreateEntry(name).Open();
					s.Write(data);
				}
			}
			return ms.ToArray();
		}
		byte[] manifest = System.Text.Encoding.UTF8.GetBytes("""{"App":"nocat.farm","Format":1,"Version":"1.0.0","Created":"2026-09-30T00:00:00Z","Machine":"x","Windows":true,"Accounts":[],"Files":1}""");
		byte[] small = System.Text.Encoding.UTF8.GetBytes("{}");
		string rootD = Path.Combine(Path.GetTempPath(), "nf-backup-d-" + Guid.NewGuid().ToString("N"));
		GamerFarm.Config.ConfigStore.UseRoot(rootD);

		void Refused(string what, byte[] bad) {
			var r = GamerFarm.Core.Backup.Inspect(bad);
			bool threw = false;
			try { WriteFiles(bad); } catch (TargetInvocationException e) when (e.InnerException is InvalidDataException) { threw = true; }
			bool untouched = Directory.GetFileSystemEntries(GamerFarm.Config.ConfigStore.ConfigDir, "*", SearchOption.AllDirectories).Length == 0
				&& !File.Exists(Path.Combine(rootD, "evil.json")) && !File.Exists(Path.Combine(Path.GetTempPath(), "evil.json"));
			Check($"restore refuses: {what}", !r.Ok && threw && untouched, r.Error ?? "accepted!");
		}

		Refused("zip-slip with ../", Zip(("manifest.json", manifest), ("config/../../evil.json", small)));
		Refused("a path starting at the top", Zip(("manifest.json", manifest), ("../evil.json", small)));
		Refused("an absolute path", Zip(("manifest.json", manifest), ("/etc/evil.json", small)));
		Refused("a drive letter", Zip(("manifest.json", manifest), ("C:/evil.json", small)));
		Refused("backslashes", Zip(("manifest.json", manifest), ("config\\..\\..\\evil.json", small)));
		Refused("an unknown file", Zip(("manifest.json", manifest), ("config/state/prices.json", small)));
		Refused("a file outside config/", Zip(("manifest.json", manifest), ("run.bat", small)));
		Refused("a Windows device name as an account", Zip(("manifest.json", manifest), ("config/con.json", small)));
		Refused("a token for a name that walks out", Zip(("manifest.json", manifest), ("config/tokens/..token", small)));
		Refused("an oversized file (a zip bomb)", Zip(("manifest.json", manifest), ("config/alt.json", new byte[21 * 1024 * 1024])));
		Refused("too much in all", Zip([("manifest.json", manifest), .. Enumerable.Range(0, 6).Select(i => ($"config/a{i}.json", new byte[19 * 1024 * 1024]))]));
		Refused("the same file twice", Zip(("manifest.json", manifest), ("config/alt.json", small), ("config/alt.json", small)));
		Refused("no manifest", Zip(("config/alt.json", small)));
		Refused("somebody else's manifest", Zip(("manifest.json", System.Text.Encoding.UTF8.GetBytes("""{"App":"asf","Format":1}""")), ("config/alt.json", small)));
		Refused("a newer backup format", Zip(("manifest.json", System.Text.Encoding.UTF8.GetBytes("""{"App":"nocat.farm","Format":99}""")), ("config/alt.json", small)));
		Refused("not a zip at all", System.Text.Encoding.UTF8.GetBytes("this is not a zip"));

		Check("backup allow-list: history months only", Kind("state/history/2026-09.json") == "history" && Kind("state/history/notes.json") == null);
		Check("backup allow-list: a dot-file is no account", Kind(".appnames.json") == null && Kind("gamerFarm.json") == "settings");

		try {
			Directory.Delete(rootD, true);
		} catch {
			// a temp folder
		}
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;
		typeof(GamerFarm.Core.Lifetime).GetMethod("Reload", S)!.Invoke(null, null);
		typeof(GamerFarm.Core.History).GetMethod("Reload", S)!.Invoke(null, null);
		typeof(GamerFarm.Core.Secrets).GetMethod("ForgetKey", S)!.Invoke(null, null);

		foreach (string r in new[] { rootA, rootB, rootC }) {
			try {
				Directory.Delete(r, true);
			} catch {
				// a temp folder
			}
		}
	}
}

// ── old configs load unchanged: no new setting changes what a config written before them does ───────────────────
internal static void Block078() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-oldcfg-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, """{ "WebEnabled": false, "DailyReportHour": 8, "SendDailySummary": true }""");
		var g = GamerFarm.Config.ConfigStore.LoadGlobal();
		Check("old config: loads with the weekly report off and the alarm at its default", !g.WeeklyReport && g.StuckAlarm && g.StuckAlarmHours == 3 && g.DailyReportTime == (8 * 60) + 30);
		GamerFarm.Config.GlobalConfig live = GamerFarm.Config.Live.Global;
		GamerFarm.Config.Live.Global = g;
		bool quiet = !GamerFarm.Core.Notifier.Wanted(GamerFarm.Topic.Weekly);
		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { WeeklyReport = true };
		bool sent = GamerFarm.Core.Notifier.Wanted(GamerFarm.Topic.Weekly);
		GamerFarm.Config.Live.Global = live;
		Check("old config: nothing weekly is sent unless the weekly report is switched on", quiet && sent);
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		try {
			Directory.Delete(tmpRoot, true);
		} catch {
			// a temp folder
		}
	}
}

// ── help with only the start of a name: every command and setting that begins with it ────────────────────────────
internal static void Block079() {
	string HelpOf(params string[] args) => (string) typeof(GamerFarm.Commands).GetMethod("Help", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [args])!;
	string rot = HelpOf("rot");
	Check("help rot: finds the rotation command and the Rotate settings", rot.Contains("rotation") && rot.Contains("RotateIdleGames") && rot.Contains("'help <name>' explains one"), rot);
	string one = HelpOf("habi");
	Check("help habi: one command on its own is explained in full", one.StartsWith("habits [account]", StringComparison.Ordinal) && !one.Contains("starting with"), one);
	string slash = HelpOf("/rot");
	Check("help /rot: a leading slash (Telegram habit) is fine", slash.Contains("rotation"), slash);
	string nothing = HelpOf("zzqx");
	Check("help zzqx: nothing starts with it, and it says so", nothing.StartsWith("Nothing starts with 'zzqx'", StringComparison.Ordinal), nothing);
	string whole = HelpOf("rotation");
	Check("help rotation: a full command name still explains just that command", whole.StartsWith("rotation", StringComparison.Ordinal) && !whole.Contains("Settings starting with"), whole);
	string label = HelpOf("libr");
	Check("help libr: finds settings by a word of their label too", label.Contains("Idle my whole library"), label);
}

// ── a settings file from 1.5.9 still loads: the removed "PC is off" alert left 3 lines behind ──────────────────────
internal static void Block080() {
	var json = (System.Text.Json.JsonSerializerOptions) typeof(GamerFarm.Config.ConfigStore).GetField("Json", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
	var old = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.GlobalConfig>(
		"{\"AutoUpdate\": 1, \"StopAlert\": false, \"StopAlertPcName\": \"my PC\", \"StopAlertMinutes\": 20, \"WeeklyReport\": true}", json)!;
	Check("1.5.9 settings file: the old alert lines are ignored and everything else is read", old.AutoUpdate == 1 && old.WeeklyReport);
	Check("1.5.9 settings file: they're gone on the next save", !System.Text.Json.JsonSerializer.Serialize(old, json).Contains("StopAlert", StringComparison.Ordinal));
	Check("the alert is gone: no 'alert' command and no StopAlert setting",
		!GamerFarm.Commands.All.Any(static c => c.Matches("alert")) && GamerFarm.Config.Settings.FindGlobal("StopAlert") == null);
}

// ── "Open from anywhere" off: the internet is turned away on every request, home and VPNs are not ────────────────────
internal static void Block081() {
	bool Inet(string a) => GamerFarm.Core.RemoteAccess.FromTheInternet(System.Net.IPAddress.Parse(a));
	Check("internet check: a phone on mobile data is from the internet", Inet("134.41.250.88") && Inet("8.8.8.8") && Inet("2001:4860:4860::8888"));
	Check("internet check: this PC, home Wi-Fi and link-local are not",
		!Inet("127.0.0.1") && !Inet("::1") && !Inet("192.168.2.40") && !Inet("10.0.0.5") && !Inet("172.20.1.1") && !Inet("169.254.3.3") && !Inet("fe80::1") && !Inet("fd12:3456::1"));
	Check("internet check: Tailscale / VPN addresses (100.64.0.0/10) are not", !Inet("100.101.102.103") && Inet("100.128.0.1"));
	Check("internet check: an IPv4 address written as IPv6 is read as IPv4", !Inet("::ffff:192.168.2.40") && Inet("::ffff:134.41.250.88"));
	Check("internet check: no address at all (an in-process host) is not", !GamerFarm.Core.RemoteAccess.FromTheInternet(null));
	string app = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot", "app.js"));
	Check("phone page: 'Open to other devices' is a label, so clicking the switch reaches it",
		app.Contains("const openFix = `<label class=\"switch\"", StringComparison.Ordinal) && !app.Contains("<span class=\"switch\" ${lockedOn", StringComparison.Ordinal));
}

// ── the window's command box: up and down through what was typed, like a terminal ─────────────────────────────────
internal static void Block082() {
	var h = new GamerFarm.Windows.CommandHistory();
	Check("history: nothing typed yet - up does nothing", h.Step(true, "") == null && h.Step(false, "") == null);
	h.Add("status");
	h.Add("cards");
	h.Add("cards");   // twice in a row is kept once
	h.Add("version");
	Check("history: up gives the newest, then older", h.Step(true, "half-typed") == "version" && h.Step(true, "") == "cards" && h.Step(true, "") == "status");
	Check("history: up at the oldest stays there", h.Step(true, "") == null);
	Check("history: down comes forward again", h.Step(false, "") == "cards" && h.Step(false, "") == "version");
	Check("history: down past the newest gives back what was being typed", h.Step(false, "") == "half-typed" && h.Step(false, "") == null);
	h.Add("stuck");
	Check("history: after a new command, up starts from it", h.Step(true, "") == "stuck");
	for (int i = 0; i < 150; i++) {
		h.Add("c" + i);
	}

	int n = 0;
	h.Reset();

	while (h.Step(true, "") != null) {
		n++;
	}

	Check("history: keeps the last 100", n == GamerFarm.Windows.CommandHistory.Keep, n.ToString());
	string mw = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Windows", "MainWindow.cs"));
	Check("history: an answer to a question (a password, a Steam Guard code) or a line with a secret in it is never remembered",
		mw.Contains("Prompt.Question? question) = _question.Enter(Prompt.Current);", StringComparison.Ordinal)
		&& mw.Contains("if ((question == null) && !Commands.HoldsSecret(line)) {", StringComparison.Ordinal));
}

// ── who has been at the dashboard ──────────────────────────────────────────────────────────────────────────────────
internal static void Block083() {
	Check("visitors: an iPhone on Safari", GamerFarm.Core.Visitors.Device("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1") == "iPhone · Safari");
	Check("visitors: Android Chrome, Windows Edge, a Mac on Firefox",
		GamerFarm.Core.Visitors.Device("Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0 Mobile Safari/537.36") == "Android · Chrome"
		&& GamerFarm.Core.Visitors.Device("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0 Safari/537.36 Edg/129.0") == "Windows · Edge"
		&& GamerFarm.Core.Visitors.Device("Mozilla/5.0 (Macintosh; Intel Mac OS X 14.5; rv:130.0) Gecko/20100101 Firefox/130.0") == "Mac · Firefox");
	Check("visitors: no browser name at all", GamerFarm.Core.Visitors.Device(null) == "unknown" && GamerFarm.Core.Visitors.Device("curl/8.4.0") == "curl/8.4.0");
	Check("visitors: where - this PC, home, the internet",
		GamerFarm.Core.Visitors.WhereFrom("127.0.0.1", true) == "this PC" && GamerFarm.Core.Visitors.WhereFrom("192.168.2.40", false) == "home"
		&& GamerFarm.Core.Visitors.WhereFrom("134.41.250.88", false) == "internet" && GamerFarm.Core.Visitors.WhereFrom("not an address", false) == "internet");

	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-visitors-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	var published = new List<string>();
	Action<GamerFarm.Topic, string, string> onPub = (topic, src, text) => { if (topic is GamerFarm.Topic.Security or GamerFarm.Topic.BreakIn) published.Add(text); };
	GamerFarm.Log.Published += onPub;

	try {
		GamerFarm.Core.Visitors.Reload();
		Check("visitors: nothing yet says so", GamerFarm.Core.Visitors.Describe().StartsWith("Nobody", StringComparison.Ordinal));
		GamerFarm.Core.Visitors.Note(GamerFarm.Core.Visitors.What.SignedIn, "192.168.2.40", false, "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) Safari/604.1");
		Check("visitors: a sign-in at home is written down but not sent anywhere", (GamerFarm.Core.Visitors.Recent(5).Count == 1) && (published.Count == 0));
		GamerFarm.Core.Visitors.Note(GamerFarm.Core.Visitors.What.SignedIn, "134.41.250.88", false, "Mozilla/5.0 (Linux; Android 14) Chrome/129.0 Mobile Safari/537.36");
		Check("visitors: a sign-in from outside the home goes to Telegram and Discord, with the address and the device",
			(published.Count == 1) && published[0].Contains("134.41.250.88", StringComparison.Ordinal) && published[0].Contains("Android · Chrome", StringComparison.Ordinal)
			&& published[0].Contains("Send /visitors signout here", StringComparison.Ordinal), string.Join(" | ", published));
		GamerFarm.Core.Visitors.Note(GamerFarm.Core.Visitors.What.LockedOut, "8.8.8.8", false, null, 5, 60);
		Check("visitors: a lockout is sent too", (published.Count == 2) && published[1].Contains("locked out for 60 minutes", StringComparison.Ordinal), string.Join(" | ", published));
		GamerFarm.Core.Visitors.Note(GamerFarm.Core.Visitors.What.LockedOut, "127.0.0.1", true, null, 5, 1);
		Check("visitors: you mistyping on this PC is not", published.Count == 2);
		GamerFarm.Core.Visitors.Note(GamerFarm.Core.Visitors.What.Paused, "9.9.9.9", false, null, 10, 60);
		Check("visitors: the internet brake is sent", (published.Count == 3) && published[2].Contains("paused for 60 minutes", StringComparison.Ordinal));
		int before = GamerFarm.Core.Visitors.Recent(500).Count;
		GamerFarm.Core.Visitors.Note(GamerFarm.Core.Visitors.What.TurnedAway, "1.2.3.4", false, null);
		GamerFarm.Core.Visitors.Note(GamerFarm.Core.Visitors.What.TurnedAway, "1.2.3.4", false, null);
		GamerFarm.Core.Visitors.Note(GamerFarm.Core.Visitors.What.TurnedAway, "5.6.7.8", false, null);
		Check("visitors: the same address turned away over and over is written down once (per 10 minutes)", GamerFarm.Core.Visitors.Recent(500).Count == before + 2);
		List<GamerFarm.Core.Visitors.Visit> recent = GamerFarm.Core.Visitors.Recent(3);
		Check("visitors: newest first", (recent[0].Ip == "5.6.7.8") && (recent[1].Ip == "1.2.3.4"));
		GamerFarm.Core.Visitors.Reload();
		Check("visitors: kept on disk across a restart", GamerFarm.Core.Visitors.Recent(500).Count == before + 2);
		for (int i = 0; i < 250; i++) {
			GamerFarm.Core.Visitors.Note(GamerFarm.Core.Visitors.What.WrongPassword, "10.0.0." + (i % 250), false, null);
		}

		Check("visitors: only the last 200 are kept", GamerFarm.Core.Visitors.Recent(1000).Count == GamerFarm.Core.Visitors.Keep);
		string said = GamerFarm.Core.Visitors.Describe(3);
		Check("visitors: the command lists them and says how to sign everything out", said.Contains("wrong password", StringComparison.Ordinal) && said.Contains("visitors signout", StringComparison.Ordinal), said);
	} finally {
		GamerFarm.Log.Published -= onPub;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Core.Visitors.Reload();

		try {
			Directory.Delete(tmpRoot, true);
		} catch (IOException) {
			// best effort
		}
	}

	Check("visitors: 'Send dashboard sign-ins' is on by default", new GamerFarm.Config.GlobalConfig().SendSignIns);
	Check("visitors: 'visitors' is a command, 'who' too", GamerFarm.Commands.All.Any(static c => c.Matches("visitors")) && GamerFarm.Commands.All.Any(static c => c.Matches("who")));
}

// ── a code on Telegram for signing in from outside ─────────────────────────────────────────────────────────────────
internal static void Block084() {
	Check("sign-in code: on by default", new GamerFarm.Config.GlobalConfig().WebSignInCode);
	var def = GamerFarm.Config.Settings.FindGlobal("WebSignInCode");
	Check("sign-in code: next to Open from anywhere, behind Show advanced - it only matters from outside (still on)",
		(def != null) && def.Advanced && (def.Section == GamerFarm.Config.Settings.FindGlobal("WebRemoteAccess")!.Section) && (def.Group == "Open from outside"));
	Check("sign-in code: nothing to send it to without Telegram (then the password is enough, as before)",
		!GamerFarm.Core.Notifier.CanSendPrivately || (GamerFarm.Config.Live.Global.TelegramBotToken.Length > 0));
	string host = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Web", "WebHost.cs"));
	Check("sign-in code: only asked from the internet, and only when Telegram can take it",
		host.Contains("private bool NeedsCode(bool internet) => internet && _cfg.WebSignInCode && Notifier.CanSendPrivately;", StringComparison.Ordinal));
	Check("sign-in code: compared in constant time, bound to the address it was sent for, five tries",
		host.Contains("CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(typed.PadRight(6))", StringComparison.Ordinal)
		&& host.Contains("(pending.Ip != ip)", StringComparison.Ordinal) && host.Contains("private const int CodeTries = 5;", StringComparison.Ordinal));
	Check("sign-in code: a wrong code counts towards the same lockout and brake as a wrong password",
		host.Contains("Visitors.What.WrongCode);", StringComparison.Ordinal) && host.Contains("private void CountFailure(", StringComparison.Ordinal));
}

// ── who is asking: a proxy's forwarded address, read so nobody outside can pass for home ────────────────────────
internal static void Block085() {
	var whoFn = typeof(GamerFarm.Web.WebHost).GetMethod("WhoIsSigningIn", BindingFlags.NonPublic | BindingFlags.Static)!;
	(string Ip, bool ThisPc) Ask(string from, params (string Name, string Value)[] headers) {
		var ctx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
		ctx.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(from);
		foreach ((string n, string v) in headers) {
			ctx.Request.Headers[n] = v;
		}

		return ((string, bool)) whoFn.Invoke(null, [ctx])!;
	}

	Check("forwarded: a direct visitor is who they are", Ask("134.41.250.88") == ("134.41.250.88", false) && Ask("192.168.2.40") == ("192.168.2.40", false));
	Check("forwarded: this PC with no proxy is this PC", Ask("127.0.0.1") == ("127.0.0.1", true));
	Check("forwarded: the last X-Forwarded-For entry, not the first (the visitor writes the first)",
		Ask("127.0.0.1", ("X-Forwarded-For", "192.168.1.5, 134.41.250.88")) == ("134.41.250.88", false));
	Check("forwarded: a made-up home address in X-Real-IP can't hide an internet one the proxy added",
		Ask("127.0.0.1", ("X-Forwarded-For", "134.41.250.88"), ("X-Real-IP", "192.168.1.5")).Ip == "134.41.250.88");
	Check("forwarded: RFC 7239 Forwarded: for= is read, port and brackets and all",
		Ask("127.0.0.1", ("Forwarded", "for=\"[2001:db8:cafe::17]:4711\";proto=https")).Ip == "2001:db8:cafe::17"
		&& Ask("127.0.0.1", ("X-Real-IP", "203.0.113.9:5555")).Ip == "203.0.113.9");
	Check("forwarded: made-up text is one shared 'unknown' - no fresh key per guess, no words of the visitor's in the log",
		Ask("127.0.0.1", ("X-Forwarded-For", "<b>hi</b>")) == ("unknown", false) && Ask("127.0.0.1", ("X-Real-IP", "obfuscated_7f3a")).Ip == "unknown");
	Check("visitors: 'unknown' is logged as the internet, like the checks treat it", GamerFarm.Core.Visitors.WhereFrom("unknown", false) == "internet");
	Check("forwarded: an address that can't be read counts as the internet, never home",
		GamerFarm.Web.WebHost.IsInternet("unknown") && GamerFarm.Web.WebHost.IsInternet("") && !GamerFarm.Web.WebHost.IsInternet("10.1.2.3"));
	Check("visitors: IPv6 turned-away visitors are grouped by /64",
		GamerFarm.Core.Visitors.Neighbourhood("2001:db8:1:2::aaaa") == GamerFarm.Core.Visitors.Neighbourhood("2001:db8:1:2:ffff::1")
		&& GamerFarm.Core.Visitors.Neighbourhood("2001:db8:1:3::1") != GamerFarm.Core.Visitors.Neighbourhood("2001:db8:1:2::1")
		&& GamerFarm.Core.Visitors.Neighbourhood("134.41.250.88") == "134.41.250.88");
}

// ── Steam-chat masters can't see the dashboard's visitors or take a backup ───────────────────────────────────────────
internal static void Block086() {
	Check("steam chat: visitors, who, backup, report and stuck are refused",
		new[] { "visitors", "backup", "report", "stuck" }.All(GamerFarm.Commands.SteamChatRefuses));
	Check("steam chat: owns and rep4rep, which reach every account, are refused", new[] { "owns", "rep4rep" }.All(GamerFarm.Commands.SteamChatRefuses));
	string cmds = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Commands.cs"));
	Check("steam chat: refused by the command an alias reaches ('who' is 'visitors')", cmds.Contains("if ((Resolve(verb)?.Name is { } name && SteamChatRefuses(name)) || SteamChatRefusesAnswer(mgr, line)) {", StringComparison.Ordinal));
	Check("steam chat: a bare 'bots' means this account, like 'status' - by the command it reaches",
		GamerFarm.Commands.DefaultsToThisBot(GamerFarm.Commands.Resolve("bots")!.Name) && GamerFarm.Commands.DefaultsToThisBot(GamerFarm.Commands.Resolve("guard")!.Name)
		&& GamerFarm.Commands.DefaultsToThisBot(GamerFarm.Commands.Resolve("s")!.Name) && !GamerFarm.Commands.DefaultsToThisBot("trade")
		&& cmds.Contains("DefaultsToThisBot(Resolve(words[0])?.Name ?? \"\")", StringComparison.Ordinal));
}

// ── backups only at home; break-in alerts; switching itself off ─────────────────────────────────────────────────────
internal static void Block087() {
	string host = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Web", "WebHost.cs"));
	Check("backup: the download and both restore steps refuse the internet",
		System.Text.RegularExpressions.Regex.Matches(host, @"if \(FromOutside\(ctx\)\) \{\s+return HomeOnly\(\);").Count == 3);
	Check("break-ins: their own switch, on by default, and lockouts use it",
		new GamerFarm.Config.GlobalConfig().SendBreakIns && (GamerFarm.Config.Settings.FindGlobal("SendBreakIns") != null)
		&& GamerFarm.Core.Notifier.Wanted(GamerFarm.Topic.BreakIn) == GamerFarm.Config.Live.Global.SendBreakIns);
	var off = GamerFarm.Config.Settings.FindGlobal("WebRemoteOffAfter");
	Check("switching itself off: 5 wrong passwords or codes from the internet by default, 0 = never",
		(new GamerFarm.Config.GlobalConfig().WebRemoteOffAfter == 5) && (off != null) && (off.Min == 0));
	Check("switching itself off: it shuts a Public address set by hand too, until Open from anywhere is on again",
		host.Contains("|| ((direct || FromOutside(ctx)) && InternetShut())) {", StringComparison.Ordinal) && host.Contains("if (_internetShut && _cfg.WebRemoteAccess) {", StringComparison.Ordinal));
	string upd = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "UpdateCheck.cs"));
	Check("switching itself off: the setting goes off before the flag goes up, both under one lock",
		host.IndexOf("_cfg.WebRemoteAccess = false;", host.IndexOf("private void ShutToTheInternet(", StringComparison.Ordinal), StringComparison.Ordinal)
			< host.IndexOf("_internetShut = true;", host.IndexOf("private void ShutToTheInternet(", StringComparison.Ordinal), StringComparison.Ordinal)
		&& host.Contains("lock (_shutGate) {", StringComparison.Ordinal));
	Check("sign-in code: a try is spent (swapped in) before the code is compared, and only the request that takes the record signs in",
		host.Contains("if (!_pendingCodes.TryUpdate(body.Challenge!, spent, pending)) {", StringComparison.Ordinal)
		&& host.Contains("if (!_pendingCodes.TryRemove(new KeyValuePair<string, PendingCode>(body.Challenge!, spent))) {", StringComparison.Ordinal));
	Check("wrong guesses: counted atomically", host.Contains("_failures.AddOrUpdate(ip,", StringComparison.Ordinal));
	Check("updates: an account waiting for a Steam Guard code doesn't hold them for ever", upd.Contains("(b.State is BotState.Failed or BotState.NeedsGuard)", StringComparison.Ordinal));
}

// ── what the owner's log said wrong: idle count, trade names, doubled calls, licence spam, stale echoes, waits ─────
internal static async Task Block088Async() {
	string Src(string rel) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", rel)).Replace("\r\n", "\n");
	const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

	// "no cards left - idling 💀name💀 (+8)" on an account really idling 31.
	MethodInfo idleSummary = typeof(GamerFarm.Modules.CardFarmer).GetMethod("IdleSummary", Any)!;
	string IdleSays(string? name, int playing) => ((GamerFarm.Core.Said) idleSummary.Invoke(null, [name, playing])!).ToEnglish();
	Check("no cards left: the custom name with what's really playing", IdleSays("💀nocat.lol💀", 31) == "💀nocat.lol💀 +31", IdleSays("💀nocat.lol💀", 31));
	Check("no cards left: no name - the count playing; nothing - 'your games'", IdleSays(null, 31) == "31 game(s)" && IdleSays("", 0) == "your games" && IdleSays("x", 0) == "x");
	string farmer = Src(Path.Combine("Modules", "CardFarmer.cs"));
	int assertAt = farmer.IndexOf("BotManager.ModuleOf<Idler>(Bot)?.Assert();", StringComparison.Ordinal);
	int saidAt = farmer.IndexOf("new Said(\"no cards left · idling {0}{1}\"", StringComparison.Ordinal);
	Check("no cards left: said after the idler has put its games on, from what is playing",
		(assertAt > 0) && (saidAt > assertAt) && farmer.Contains("int idling = Bot.CanPlay ? Bot.PlayingApps.Count : Bot.Cfg.IdleGames.Count;", StringComparison.Ordinal));

	// Trades: the name is read before Finish forgets it.
	string trading = Src(Path.Combine("Modules", "Trading.cs"));
	Check("trades: 'accepted offer N from' uses the name read before Finish",
		trading.Contains("string who = Who(offer);\n\t\t\t\tFinish(offer.Id);", StringComparison.Ordinal)
		&& trading.Contains("NumberOf(offer.Id), who, offer.Receiving.Sum(", StringComparison.Ordinal)
		&& trading.Contains("Log.Trade(NeedsConfirming(offer, result, who), Bot.Name);", StringComparison.Ordinal));
	Check("trades: 'confirm it...' never reads Who after Finish",
		!trading.Contains("Finish(offer.Id);\n\t\t\t\t\t\tlines.Add(NeedsConfirming(", StringComparison.Ordinal)
		&& trading.Contains("Said confirm = NeedsConfirming(offer, result, Who(offer));", StringComparison.Ordinal));

	// Library: two modules asking at sign-in share one read.
	var lbot = new GamerFarm.Core.Bot("harness-lib-" + Guid.NewGuid().ToString("N")[..6], new GamerFarm.Config.BotConfig());
	GamerFarm.Core.Library lib = lbot.Library;
	FieldInfo refreshing = typeof(GamerFarm.Core.Library).GetField("_refreshing", Any)!;
	var inFlight = new TaskCompletionSource<bool>();
	refreshing.SetValue(lib, inFlight.Task);
	Task<bool> first = lib.RefreshIfStaleAsync(TimeSpan.FromHours(6), CancellationToken.None);
	Task<bool> second = lib.RefreshAsync(CancellationToken.None);
	Check("library: a second caller waits for the read already going, doesn't start its own",
		!first.IsCompleted && !second.IsCompleted && ReferenceEquals(refreshing.GetValue(lib), inFlight.Task));
	inFlight.SetResult(true);
	Check("library: both get that read's answer", first.Result && second.Result);
	var stopped = new TaskCompletionSource<bool>();
	refreshing.SetValue(lib, stopped.Task);
	Task<bool> joined = lib.RefreshAsync(CancellationToken.None);
	stopped.SetCanceled();
	Check("library: the first caller stopping is 'not read' for the one waiting, not a crash", !joined.Result);
	Check("library: with no read going (and signed out) it reads itself - and says no", !lib.RefreshAsync(CancellationToken.None).Result);
	await lbot.DisposeAsync();

	// Licences: each recent one once; the account's own copy wins over a family member's.
	MethodInfo newLic = typeof(GamerFarm.Core.Bot).GetMethod("NewLicences", Any)!;
	List<uint> NewLic(uint[] before, uint[] now) => (List<uint>) newLic.Invoke(null, [new HashSet<uint>(before), now])!;
	Check("licences: first push - every recent one", NewLic([], [1, 2, 3]).SequenceEqual([1u, 2u, 3u]));
	Check("licences: the same list again - nothing", NewLic([1, 2, 3], [1, 2, 3]).Count == 0);
	Check("licences: one added - only that one", NewLic([1, 2, 3], [1, 2, 3, 4]).SequenceEqual([4u]));
	MethodInfo replaces = typeof(GamerFarm.Core.Bot).GetMethod("Replaces", Any)!;
	bool Replaces(bool hadOwn, bool own) => (bool) replaces.Invoke(null, [hadOwn, own])!;
	Check("licences: a family copy never replaces the account's own", !Replaces(true, false));
	Check("licences: the account's own replaces a family copy; same kind, the later one", Replaces(false, true) && Replaces(true, true) && Replaces(false, false));
	string botSrc = Src(Path.Combine("Core", "Bot.cs"));
	Check("licences: the count and the recent list are only written when they change",
		botSrc.Contains("if (cb.LicenseList.Count != _licenceCountLogged) {", StringComparison.Ordinal)
		&& botSrc.Contains("recent.Where(l => fresh.Contains(l.PackageID))", StringComparison.Ordinal));

	// Gifts: the two pushes for one gift are one look.
	MethodInfo settle = typeof(GamerFarm.Modules.Gifts).GetMethod("SettleAsync", Any)!;
	var poke = new SemaphoreSlim(0);
	poke.Release();   // the gift count
	Task settling = (Task) settle.Invoke(null, [poke, TimeSpan.FromMilliseconds(300), CancellationToken.None])!;
	poke.Release();   // the guest-pass list, a moment later
	await settling;
	Check("gifts: a second wake-up inside the settle is the same look", poke.CurrentCount == 0);

	// Persona: the first echo after signing in is the last session's, not a fight.
	var pbot = new GamerFarm.Core.Bot("harness-persona-" + Guid.NewGuid().ToString("N")[..6], new GamerFarm.Config.BotConfig { OnlineStatus = 7 });
	void PSet(string name, object? value) => typeof(GamerFarm.Core.Bot).GetProperty(name)!.SetValue(pbot, value);
	const ulong me = 76561198000000001UL;
	PSet("State", GamerFarm.Core.BotState.Online);
	PSet("SteamId", me);

	void Put(object o, string name, object? value) {
		PropertyInfo? p = o.GetType().GetProperty(name, Any);

		if (p?.GetSetMethod(true) is { } set) {
			set.Invoke(o, [value]);
		} else {
			o.GetType().GetField($"<{name}>k__BackingField", Any)!.SetValue(o, value);
		}
	}

	object Echo(SteamKit2.EPersonaState state) {
		object cb = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SteamKit2.SteamFriends.PersonaStateCallback));
		Put(cb, "FriendID", new SteamKit2.SteamID(me));
		Put(cb, "State", state);
		Put(cb, "GameID", new SteamKit2.GameID(0));

		return cb;
	}

	MethodInfo onPersona = typeof(GamerFarm.Core.Bot).GetMethod("OnPersonaState", Any)!;
	onPersona.Invoke(pbot, [Echo(SteamKit2.EPersonaState.Online)]);
	Check("persona: the stale first echo after sign-in isn't a fight", !pbot.PersonaContested);
	onPersona.Invoke(pbot, [Echo(SteamKit2.EPersonaState.Online)]);
	Check("persona: still not ours on the next echo - that is one", pbot.PersonaContested);
	typeof(GamerFarm.Core.Bot).GetMethod("ForgetConnection", Any)!.Invoke(pbot, []);
	onPersona.Invoke(pbot, [Echo(SteamKit2.EPersonaState.Online)]);
	Check("persona: a new sign-in's first echo is stale again", !pbot.PersonaContested);
	await pbot.DisposeAsync();

	// The status says the real wait after you stop playing.
	MethodInfo picking = typeof(GamerFarm.Core.BotStatus).GetMethod("PickingBackUp", Any)!;

	string Picking(double minutes) {
		DateTime now = DateTime.UtcNow;

		return ((GamerFarm.Core.Said) picking.Invoke(null, [now.AddMinutes(minutes), now])!).ToEnglish();
	}

	Check("status: 'picking back up in 14m' while 14 minutes are left", Picking(13.5) == "picking back up in 14m", Picking(13.5));
	Check("status: 'in a moment' only for the last minute", Picking(0.5) == "picking back up in a moment" && Picking(-1) == "picking back up in a moment");
	Check("status: reads the Bot's own resume time", Src(Path.Combine("Core", "BotStatus.cs")).Contains("PickingBackUp(bot.ResumesAt, DateTime.UtcNow)", StringComparison.Ordinal));

	// "other session" only when it is another session.
	MethodInfo stateLine = typeof(GamerFarm.Core.Bot).GetMethod("SessionStateLine", Any)!;
	string StateLine(bool blocked, uint app) => ((GamerFarm.Core.Said) stateLine.Invoke(null, [blocked, app])!).ToEnglish();
	Check("session report: our own game list isn't 'another session'",
		!StateLine(false, 730).Contains("other", StringComparison.Ordinal) && StateLine(false, 730).Contains("this session is playing app 730", StringComparison.Ordinal));
	Check("session report: blocked is another session; nothing is nothing",
		StateLine(true, 730).Contains("another session is playing app 730", StringComparison.Ordinal) && (StateLine(false, 0) == "Steam says: not blocked - nothing playing"));

	// Rep4rep sleeps through the account's night (the app's RetryAt) instead of looking every few minutes.
	int DayWait(DateTime? retry, DateTime now) => GamerFarm.Addons.Rep4Rep.Commenter.NotNowWaitSeconds(retry, now, 300, 120);
	DateTime night = new(2026, 9, 30, 1, 0, 0, DateTimeKind.Utc);
	Check("rep4rep: asleep - until it gets up, and a little more", DayWait(night.AddHours(8), night) == (8 * 3600) + 120);
	Check("rep4rep: never past twelve hours", DayWait(night.AddHours(20), night) == 12 * 3600);
	Check("rep4rep: no wake time, or one gone by - the usual few minutes", (DayWait(null, night) == 300) && (DayWait(night.AddMinutes(-1), night) == 300));

	// The market: 90 seconds, 5, 15, 30, 60, 120, 240 minutes, then twice a day, said once.
	MethodInfo cool = typeof(GamerFarm.PriceBook).GetMethod("NextCoolSeconds", Any)!;
	int Cool(int now) => (int) cool.Invoke(null, [now])!;
	Check("market: 90s, then 5, 15, 30, 60, 120 and 240 minutes",
		(Cool(0) == 90) && (Cool(90) == 300) && (Cool(300) == 900) && (Cool(900) == 1800) && (Cool(1800) == 3600) && (Cool(3600) == 7200) && (Cool(7200) == 14400));
	Check("market: refused after the four-hour step - twice a day from then on", (Cool(14400) == 43200) && (Cool(43200) == 43200));
	Check("market: a pause remembered in whole minutes across a restart lands on the next step (90s kept as 2m -> 5m; an old 15m -> 30m)",
		(Cool(120) == 300) && (Cool(15 * 60) == 1800) && (Cool(720 * 60) == 43200));
	string book = Src(Path.Combine("Core", "PriceBook.cs"));
	Check("market: the refusal is said once, plainly, and the pause line isn't repeated with it",
		book.Contains("if (refused && !_saidRefused) {", StringComparison.Ordinal) && book.Contains("} else if (!refused) {", StringComparison.Ordinal)
		&& book.Contains("_saidRefused = _coolSeconds >= RefusedSeconds;", StringComparison.Ordinal));
}

// ── dashboard, idler, backup and stuck-alarm fixes ────────────────────────────────────────────────────────────────────
internal static void Block089() {
	string web = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string app = File.ReadAllText(Path.Combine(web, "wwwroot", "app.js"));
	string indexPage = File.ReadAllText(Path.Combine(web, "wwwroot", "index.html"));
	string host = File.ReadAllText(Path.Combine(web, "Web", "WebHost.cs"));
	string idlerSrc = File.ReadAllText(Path.Combine(web, "Modules", "Idler.cs"));
	// The body of one function in app.js, up to the next top-level function - enough to check what it does.
	string Fn(string head) {
		int at = app.IndexOf(head, StringComparison.Ordinal);
		if (at < 0) {
			return "";
		}

		int end = app.IndexOf("\nfunction ", at + head.Length, StringComparison.Ordinal);
		int endAsync = app.IndexOf("\nasync function ", at + head.Length, StringComparison.Ordinal);
		end = (end < 0) ? endAsync : (endAsync < 0) ? end : Math.Min(end, endAsync);
		return end < 0 ? app[at..] : app[at..end];
	}

	// 1. The plugin switch shows the saved choice, not what was loaded at start-up.
	Check("plugins: the switch reads the saved choice", host.Contains("Enabled = !Live.Global.DisabledPlugins.Contains(p.Name, StringComparer.OrdinalIgnoreCase)", StringComparison.Ordinal)
		&& !host.Contains("p.Name, p.Version, p.File, p.Enabled,", StringComparison.Ordinal));

	// 2. A settings switch redraws the form (Human mode brings in the human settings), keeping what was typed elsewhere.
	string editBool = Fn("function editBool(");
	Check("settings: an on/off switch redraws the form", editBool.Contains("editAndRender(name, el.checked);", StringComparison.Ordinal)
		&& !editBool.Contains("    edit(name, el.checked);", StringComparison.Ordinal));
	Check("settings: the redraw keeps other unsaved edits (it draws from pending)", Fn("function editAndRender(").Contains("pending[name] = value;", StringComparison.Ordinal)
		&& Fn("function liveValue(").Contains("pending[name] !== undefined ? pending[name] : values[name]", StringComparison.Ordinal));

	// 3. Settings on an account added since the indexPage read its settings opens that account, not Global.
	string openSet = Fn("async function openBotSettings(");
	Check("settings: an account's Settings button reads the settings again when that account is missing",
		openSet.Contains("await loadConfig()", StringComparison.Ordinal) && openSet.Contains("selectSettings(name);", StringComparison.Ordinal)
		&& app.Contains("case 'settings': closeModal(); openBotSettings(name); break;", StringComparison.Ordinal));
	Check("settings: adding an account (dialog or welcome) reads the settings again",
		Fn("async function createBot(").Contains("loadConfig()", StringComparison.Ordinal) && Fn("async function createFirstBot(").Contains("loadConfig()", StringComparison.Ordinal));

	// 4. The inventory Value button says what the server said.
	string inv = Fn("async function refreshInventory(");
	Check("inventory: Value shows the error instead of always 'reading'", inv.Contains("res.ok", StringComparison.Ordinal) && inv.Contains("res.error", StringComparison.Ordinal));

	// 5. A plugin's on/off setting stored as "True" shows as on.
	Check("plugins: a bool setting is read without caring about case", app.Contains("String(sett.Value).toLowerCase() === 'true'", StringComparison.Ordinal)
		&& !app.Contains("sett.Value === 'true'", StringComparison.Ordinal));

	// 6. Tab hotkeys: not with a modifier held, not behind a dialog or the walkthrough.
	int hk = app.IndexOf("// 1-9 are the tabs as they're shown", StringComparison.Ordinal);
	string hotkeys = hk < 0 ? "" : app[Math.Max(0, hk - 900)..hk];
	Check("hotkeys: ignored with Ctrl/Alt/Cmd, behind a dialog, the walkthrough or the sign-in screen",
		hotkeys.Contains("e.ctrlKey || e.altKey || e.metaKey", StringComparison.Ordinal) && hotkeys.Contains("tutorialOpen || !$('modal').classList.contains('hidden')", StringComparison.Ordinal));

	// 7. Everything clickable that isn't a button or a link with an address can be reached with Tab and pressed with Enter/Space.
	List<string> unreachable = [];
	foreach ((string file, string text) in new[] { ("app.js", app), ("index.html", indexPage) }) {
		foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"<(?:span|div|a|b|li|td|i|label)\b[^<>]*?onclick=")) {
			if (!m.Value.Contains("role=\"button\"", StringComparison.Ordinal) && !m.Value.Contains("href=", StringComparison.Ordinal)) {
				unreachable.Add(file + ": " + m.Value[..Math.Min(60, m.Value.Length)]);
			}
		}
	}

	Check("keyboard: no clickable span/div/link without role=button and tabindex", unreachable.Count == 0, string.Join(" | ", unreachable.Take(5)));
	Check("keyboard: the walkthrough links, account-type cards, auth picker and jump links are reachable",
		indexPage.Contains("role=\"button\" tabindex=\"0\" onclick=\"go('phone')\"", StringComparison.Ordinal) && indexPage.Contains("role=\"button\" tabindex=\"0\" onclick=\"startTutorial()\"", StringComparison.Ordinal)
		&& indexPage.Contains("id=\"w-type-human\" role=\"button\" tabindex=\"0\"", StringComparison.Ordinal) && app.Contains("id=\"a-type-robot\" role=\"button\" tabindex=\"0\"", StringComparison.Ordinal)
		&& app.Contains("data-auth-pick=\"${esc(a.Name)}\" role=\"button\" tabindex=\"0\"", StringComparison.Ordinal) && app.Contains("<a class=\"j\" role=\"button\" tabindex=\"0\" data-jump=", StringComparison.Ordinal));
	Check("keyboard: Enter and Space press anything with role=button (walkthrough cards included)",
		app.Contains("((e.key !== 'Enter') && (e.key !== ' ')) || e.isComposing || e.defaultPrevented", StringComparison.Ordinal)
		&& app.Contains("(el.getAttribute('role') !== 'button') || (el.tagName === 'BUTTON')) return;", StringComparison.Ordinal));

	// 9. Clear, then Undo, leaves nothing to save.
	Check("secrets: Undo after Clear takes the change away", Fn("function undoClearSecret(").Contains("delete pending[name];", StringComparison.Ordinal)
		&& app.Contains("onclick=\"undoClearSecret('${def.Name}')\"", StringComparison.Ordinal) && !app.Contains("onclick=\"editAndRender('${def.Name}','')\">${esc(t('Undo'))}", StringComparison.Ordinal));

	// 10. A code that ran out is fetched once, not once a second until the answer lands.
	string codes = Fn("async function loadAuthCodes(");
	Check("authenticator: one code request at a time", app.Contains("let authCodesLoading = false;", StringComparison.Ordinal)
		&& codes.Contains("if (authCodesLoading) return;", StringComparison.Ordinal) && codes.Contains("finally { authCodesLoading = false; }", StringComparison.Ordinal));

	// 11. Searching finds the Notifications and Discord chips.
	string render = Fn("function renderSettings(");
	Check("settings search: a chip setting's panel shows when the search matches it", render.Contains("PANEL_ROWS.has(d.Name) && found(d) && (!onlyChanged || isChanged(d, values, defaults))", StringComparison.Ordinal)
		&& render.Contains("!fields.length && !panelHit &&", StringComparison.Ordinal));

	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-uifix-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig();

	try {
		List<uint> forty = [.. Enumerable.Range(1, 40).Select(static i => (uint) i)];

		// 12. Both settings off: still no more than Steam plays at once.
		var cfg = new GamerFarm.Config.BotConfig { CustomGameName = "nocat.lol", CustomGameNameEnabled = true, IdleGames = [.. forty] };
		var bot = new GamerFarm.Core.Bot("uifix-idle", cfg);
		var idler = new GamerFarm.Modules.Idler(bot);
		bot.AddModule(idler);
		Check("idler, both off: 40 listed -> 31 beside a custom name, in list order", idler.Plan(DateTime.UtcNow).SequenceEqual(forty.Take(31)), $"{idler.Plan(DateTime.UtcNow).Count}");
		cfg.CustomGameNameEnabled = false;
		Check("idler, both off: 40 listed -> 32 with no custom name", idler.Plan(DateTime.UtcNow).SequenceEqual(forty.Take(32)));
		cfg.IdleGames = [730, 440, 730];
		Check("idler, both off: a short list plays whole (a repeat once)", idler.Plan(DateTime.UtcNow).SequenceEqual<uint>([730, 440]));

		// 13. The rotation card goes when something else owns the account.
		cfg.IdleGames = [.. forty];
		cfg.RotateIdleGames = true;
		idler.Plan(DateTime.UtcNow);
		bool wasRotating = idler.Rotating != null;
		cfg.LegitMode = true;
		idler.Assert();
		Check("idler: human mode owning the account clears the rotation card", wasRotating && (idler.Rotating == null));
		cfg.LegitMode = false;
		idler.Plan(DateTime.UtcNow);
		typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(bot, GamerFarm.Core.BotState.Online);
		typeof(GamerFarm.Core.Bot).GetProperty("IsFarming")!.SetValue(bot, true);
		idler.Assert();
		Check("idler: farming clears the rotation card", idler.Rotating == null);
		typeof(GamerFarm.Core.Bot).GetProperty("IsFarming")!.SetValue(bot, false);
		typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(bot, GamerFarm.Core.BotState.Stopped);
		int grind = idlerSrc.IndexOf("if (Bot.Grinding) {", idlerSrc.IndexOf("public void Assert()", StringComparison.Ordinal), StringComparison.Ordinal);
		Check("idler: a grind clears the rotation card", (grind > 0) && idlerSrc[grind..(grind + 400)].Contains("Rotating = null;", StringComparison.Ordinal));

		// 14. The rotation is made once, however many threads ask first.
		var fresh = new GamerFarm.Modules.Idler(new GamerFarm.Core.Bot("uifix-race", new GamerFarm.Config.BotConfig()));
		var made = new System.Collections.Concurrent.ConcurrentBag<GamerFarm.Modules.IdleRotation>();
		using (var go = new ManualResetEventSlim()) {
			Thread[] threads = [.. Enumerable.Range(0, 16).Select(_ => new Thread(() => { go.Wait(); made.Add(fresh.Rotation); }))];
			foreach (Thread th in threads) {
				th.Start();
			}

			go.Set();
			foreach (Thread th in threads) {
				th.Join();
			}
		}

		Check("idler: the rotation is created once when two threads ask together", (made.Count == 16) && made.All(r => ReferenceEquals(r, made.First()))
			&& idlerSrc.Contains("lock (_rotationGate) {", StringComparison.Ordinal));

		// 15. The backup keeps what "Learn from how I play" learned and where the rotation is.
		MethodInfo kind = typeof(GamerFarm.Core.Backup).GetMethod("Kind", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
		string? Kind(string rel) => (string?) kind.Invoke(null, [rel]);
		Check("backup: state/owner-<account>.json and state/rotation-<account>.json go in",
			(Kind("state/owner-new.json") == "state") && (Kind("state/rotation-kylro.json") == "state") && (Kind("state/owner-../x.json") == null));
		string ownerPath = (string) typeof(GamerFarm.Modules.OwnerHabits)
			.GetMethod("PathFor", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, ["new"])!;
		string rotPath = GamerFarm.Modules.IdleRotation.PathFor("new");
		string Rel(string full) => Path.GetRelativePath(GamerFarm.Config.ConfigStore.ConfigDir, full).Replace('\\', '/');
		Check("backup: ...under the names OwnerHabits and IdleRotation really use", (Kind(Rel(ownerPath)) == "state") && (Kind(Rel(rotPath)) == "state"), $"{Rel(ownerPath)}, {Rel(rotPath)}");

		// 16. "Idle my whole library" with an empty list has games to play - not banking is worth an alarm.
		Type sw = typeof(GamerFarm.Core.StuckWatch);
		Type watchT = sw.GetNestedType("Watch", BindingFlags.NonPublic | BindingFlags.Public)!;
		MethodInfo excuse = sw.GetMethod("Excuse", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
		string ExcuseOf(GamerFarm.Config.BotConfig c) {
			var b = new GamerFarm.Core.Bot("uifix-stuck", c);
			typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(b, GamerFarm.Core.BotState.Online);
			return ((GamerFarm.Core.Said) excuse.Invoke(null, [b, Activator.CreateInstance(watchT, true)!, new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc)])!).ToEnglish();
		}

		Check("stuck alarm: an empty list is still 'nothing to play'", ExcuseOf(new GamerFarm.Config.BotConfig { CustomGameNameEnabled = false }) == "nothing to play");
		string whole = ExcuseOf(new GamerFarm.Config.BotConfig { CustomGameNameEnabled = false, IdleWholeLibrary = true });
		Check("stuck alarm: an empty list with 'Idle my whole library' is not excused", whole.Length == 0, whole);
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 'report' says what it covers: "last 24h" only when it really is ───────────────────────────────────────────────
internal static void Block090() {
	Type dr = typeof(GamerFarm.Core.DailyReport);
	var stateField = dr.GetField("_state", BindingFlags.NonPublic | BindingFlags.Static)!;
	object saved = stateField.GetValue(null)!;
	object fresh = Activator.CreateInstance(saved.GetType())!;
	stateField.SetValue(null, fresh);
	DateTime now = DateTime.UtcNow;

	try {
		saved.GetType().GetProperty("LastAt")!.SetValue(fresh, now.AddHours(-3).AddMinutes(-47));
		string early = GamerFarm.Core.DailyReport.Note(false, now).ToEnglish();
		Check("report: asked 3h47m after the summary, it says since when - not 'last 24h'", early.Contains("since the daily summary at", StringComparison.Ordinal) && early.Contains("3h47m", StringComparison.Ordinal), early);
		saved.GetType().GetProperty("LastAt")!.SetValue(fresh, now.AddHours(-24));
		Check("report: the summary a day later is 'last 24h'", GamerFarm.Core.DailyReport.Note(false, now).ToEnglish() == "last 24h");
		saved.GetType().GetProperty("LastAt")!.SetValue(fresh, now.AddHours(-30));
		Check("report: a summary late after the PC was off says it covers more than a day", GamerFarm.Core.DailyReport.Note(false, now).ToEnglish().Contains("(30h", StringComparison.Ordinal),
			GamerFarm.Core.DailyReport.Note(false, now).ToEnglish());
		Check("report: the very first one says it starts counting now", GamerFarm.Core.DailyReport.Note(true, now).ToEnglish() == "counting starts now");
	} finally {
		stateField.SetValue(null, saved);
	}
}

// ── daily and weekly summaries: the site bot's look - no table, rounded hours, nothing that is nothing ──────────────
internal static void Block091() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	Type notifier = typeof(GamerFarm.Core.Notifier);
	string Html(GamerFarm.Core.ReportCard c, int max = 3900) => (string) notifier.GetMethod("CardHtml", S)!.Invoke(null, [c, max])!;
	string Md(GamerFarm.Core.ReportCard c) => (string) notifier.GetMethod("CardMarkdown", S)!.Invoke(null, [c, 4000])!;
	GamerFarm.Core.ReportCard? ReadCard(string s) => (GamerFarm.Core.ReportCard?) typeof(GamerFarm.Core.ReportCard).GetMethod("Read", S)!.Invoke(null, [s]);
	string Zone(TimeZoneInfo z, DateTime at) => (string) typeof(GamerFarm.Core.ReportCard).GetMethod("Zone", S)!.Invoke(null, [z, at])!;
	List<string> Plain(GamerFarm.Core.ReportCard c) => [.. c.Lines().Select(static l => l.Line.ToString())];
	bool NoEmoji(string s) => !s.Any(static ch => char.IsSurrogate(ch) || ch is >= '☀' and <= '➿' && ch is not ('◆' or '◈' or '▸'));
	string? Row(List<string> lines, string label) => lines.FirstOrDefault(l => l.StartsWith("◈ " + label + ":", StringComparison.Ordinal));

	// Hours: whole hours, minutes under one, nothing for none.
	Check("summary: hours are whole hours - 268h02m reads 268h", GamerFarm.Core.ReportCard.Hours(268 * 60 + 2) == "268h");
	Check("summary: under an hour is minutes", GamerFarm.Core.ReportCard.Hours(45) == "45m" && GamerFarm.Core.ReportCard.Hours(1) == "1m");
	Check("summary: rounded, not cut - 59.6 minutes is 1h, 1h30m is 2h", GamerFarm.Core.ReportCard.Hours(59.6) == "1h" && GamerFarm.Core.ReportCard.Hours(90) == "2h" && GamerFarm.Core.ReportCard.Hours(89) == "1h");
	Check("summary: no time at all is nothing, so the part is left out", GamerFarm.Core.ReportCard.Hours(0) == "" && GamerFarm.Core.ReportCard.Hours(0.4) == "");
	Check("summary: 1 card, 2 cards, none left out", GamerFarm.Core.ReportCard.Cards(1)!.Value.ToEnglish() == "1 card" && GamerFarm.Core.ReportCard.Cards(2)!.Value.ToEnglish() == "2 cards" && GamerFarm.Core.ReportCard.Cards(0) == null);
	Check("summary: 1 comment, 8 comments, none left out", GamerFarm.Core.ReportCard.Comments(1)!.Value.ToEnglish() == "1 comment" && GamerFarm.Core.ReportCard.Comments(8)!.Value.ToEnglish() == "8 comments" && GamerFarm.Core.ReportCard.Comments(0) == null);

	// The owner's fleet the morning he asked: kylro, new, old - plus one switched off all day and one with a name that is HTML and markdown.
	const string odd = "a<b&c_*";
	List<GamerFarm.Core.DailyReport.Day> days = [
		new("kylro", 268 * 60 + 2, 0, 8, 11868 * 60 + 6),
		new("new", 64 * 60, 3, 7, 5000 * 60),
		new("old", 268 * 60, 0, 10, 10000 * 60),
		new("quiet", 0, 0, 0, 120 * 60),
		new(odd, 60, 1, 1, 60)
	];
	DateTime morning = new(2026, 10, 1, 5, 0, 0, DateTimeKind.Local);
	GamerFarm.Core.ReportCard daily = GamerFarm.Core.DailyReport.Card(days, true, new GamerFarm.Core.Said("last 24h"), false, [], morning);
	List<string> plain = Plain(daily);

	Check("summary: titled with the date and the time", plain[0].StartsWith("── Daily summary · 2026-10-01 · 05:00 ", StringComparison.Ordinal), plain[0]);
	Check("summary: the accounts heading says what it covers", plain[1] == "// ACCOUNTS · last 24h", plain[1]);
	Check("summary: kylro - played and comments, no '0 card(s)'", Row(plain, "kylro") == "◈ kylro: 268h played · 8 comments", Row(plain, "kylro") ?? "");
	Check("summary: cards gained show on the account's line only when there are some", Row(plain, "new") == "◈ new: 64h played · 3 cards · 7 comments", Row(plain, "new") ?? "");
	Check("summary: one of each is singular", Row(plain, odd) == $"◈ {odd}: 1h played · 1 card · 1 comment", Row(plain, odd) ?? "");
	Check("summary: an account off all day says off", Row(plain, "quiet") == "◈ quiet: off", Row(plain, "quiet") ?? "");
	Check("summary: 'All accounts', not 'fleet', with every part added up", Row(plain, "All accounts") == "◈ All accounts: 601h played · 4 cards · 26 comments", Row(plain, "All accounts") ?? "");
	Check("summary: accounts in the order given (the dashboard's), All accounts after them",
		plain.FindIndex(static l => l.StartsWith("◈ kylro", StringComparison.Ordinal)) < plain.FindIndex(static l => l.StartsWith("◈ new", StringComparison.Ordinal))
		&& plain.FindIndex(static l => l.StartsWith("◈ old", StringComparison.Ordinal)) < plain.FindIndex(static l => l.StartsWith("◈ quiet", StringComparison.Ordinal))
		&& plain.FindIndex(static l => l.StartsWith("◈ All accounts", StringComparison.Ordinal)) == plain.FindIndex(l => l.StartsWith("◈ " + odd, StringComparison.Ordinal)) + 1);
	Check("summary: no lifetime total, no 'banked', no 'fleet', no '(s)'", !plain.Any(static l => l.Contains("total", StringComparison.Ordinal) || l.Contains("banked", StringComparison.Ordinal)
		|| l.Contains("fleet", StringComparison.Ordinal) || l.Contains("(s)", StringComparison.Ordinal)), string.Join(" | ", plain));
	Check("summary: the app itself - version and uptime", plain.Contains("// SYSTEM") && plain.Contains("◈ Version: " + GamerFarm.Build.Version) && (Row(plain, "Uptime") != null));
	Check("summary: nothing wants a look - no ATTENTION section", !plain.Any(static l => l.Contains("ATTENTION", StringComparison.Ordinal)));
	Check("summary: the log's copy has no markup in it", plain.Where(static l => !l.Contains(odd, StringComparison.Ordinal))
		.All(static l => !l.Contains('*') && !l.Contains('`') && !l.Contains("<b>", StringComparison.Ordinal) && !l.Contains("<code>", StringComparison.Ordinal)), string.Join(" | ", plain));

	// Telegram: bold figures, plain "off", every name escaped, the site bot's headings - and no table in a code block.
	string tg = Html(daily);
	Check("telegram summary: the boxed header, then the title and date in bold", tg.StartsWith("<pre>◆  GAMER.FARM · v" + GamerFarm.Build.Version + "  ◆</pre>\n▸ <b>Daily summary · 2026-10-01</b> · 05:00 ", StringComparison.Ordinal), tg[..Math.Min(80, tg.Length)]);
	Check("telegram summary: headings in code, the note after them", tg.Contains("\n\n<code>// ACCOUNTS  ·  last 24h</code>\n", StringComparison.Ordinal));
	Check("telegram summary: an account's figures in bold, the dot as it is (not &#183;)", tg.Contains("◈ kylro: <b>268h played · 8 comments</b>", StringComparison.Ordinal) && !tg.Contains("&#", StringComparison.Ordinal), tg);
	Check("telegram summary: off is plain, not bold", tg.Contains("◈ quiet: off\n", StringComparison.Ordinal) && !tg.Contains("<b>off", StringComparison.Ordinal));
	Check("telegram summary: an account name is escaped, never read as HTML", tg.Contains("◈ a&lt;b&amp;c_*: <b>", StringComparison.Ordinal) && !tg.Contains(odd, StringComparison.Ordinal));
	Check("telegram summary: the only code block is the header - the figures aren't monospace", (tg.Split("<pre>").Length == 2) && !tg.Contains("<pre>◈", StringComparison.Ordinal));
	Check("telegram summary: no emoji", NoEmoji(tg));

	// Discord: the same in markdown.
	string dc = Md(daily);
	Check("discord summary: the boxed header as the only code block, then the title and date", dc.StartsWith("```\n◆  GAMER.FARM · v" + GamerFarm.Build.Version + "  ◆\n```\n▸ **Daily summary · 2026-10-01** · 05:00 ", StringComparison.Ordinal) && (dc.Split("```").Length == 3), dc[..Math.Min(80, dc.Length)]);
	Check("discord summary: headings as inline code, figures in bold", dc.Contains("`// ACCOUNTS  ·  last 24h`", StringComparison.Ordinal) && dc.Contains("◈ kylro: **268h played · 8 comments**", StringComparison.Ordinal), dc);
	Check("discord summary: a name with * and _ stays as typed", dc.Contains(@"◈ a<b&c\_\*: **1h played · 1 card · 1 comment**", StringComparison.Ordinal), dc);
	Check("discord summary: off is plain", dc.Contains("◈ quiet: off\n", StringComparison.Ordinal));
	Check("discord summary: no emoji", NoEmoji(dc));

	// Something wants a look: its own section, with the site bot's " !".
	GamerFarm.Core.ReportCard alarmed = GamerFarm.Core.DailyReport.Card(days, true, new GamerFarm.Core.Said("last 24h"), false,
		[new(new GamerFarm.Core.Said("{0}", "old"), new GamerFarm.Core.Said("can't sign in"), Alert: true)], morning);
	Check("summary: something wrong - an ATTENTION section with ' !', before the accounts", Plain(alarmed).Contains("// ATTENTION") && Plain(alarmed).Contains("◈ old: can't sign in !")
		&& (Plain(alarmed).IndexOf("// ATTENTION") < Plain(alarmed).IndexOf("// ACCOUNTS · last 24h")));
	Check("telegram summary: the ' !' inside the bold", Html(alarmed).Contains("<code>// ATTENTION</code>\n◈ old: <b>can't sign in !</b>", StringComparison.Ordinal), Html(alarmed));

	// The other cases: rep4rep off, the very first summary, and the 'report' command's lifetime totals.
	List<string> noR4r = Plain(GamerFarm.Core.DailyReport.Card(days, false, new GamerFarm.Core.Said("last 24h"), false, [], morning));
	Check("summary: rep4rep off - no comments part", Row(noR4r, "kylro") == "◈ kylro: 268h played" && Row(noR4r, "new") == "◈ new: 64h played · 3 cards", Row(noR4r, "kylro") ?? "");
	List<string> firstOne = Plain(GamerFarm.Core.DailyReport.Card([new("fresh", null, 0, 0, 0), new("busy", null, 0, 2, 0)], true, new GamerFarm.Core.Said("counting starts now"), false, [], morning));
	Check("summary: the first one - nothing to count from is 'not counted yet', not 'off'", Row(firstOne, "fresh") == "◈ fresh: not counted yet" && Row(firstOne, "busy") == "◈ busy: 2 comments"
		&& Row(firstOne, "All accounts") == "◈ All accounts: 2 comments", string.Join(" | ", firstOne));
	List<string> asked = Plain(GamerFarm.Core.DailyReport.Card(days, true, new GamerFarm.Core.Said("last 24h"), true, [], morning));
	Check("'report': the lifetime total is there when asked for", Row(asked, "kylro") == "◈ kylro: 268h played · 8 comments · 11868h all time" && Row(asked, "quiet") == "◈ quiet: off · 120h all time", Row(asked, "kylro") ?? "");

	// On its way to the notifier: one line, and back into the same card.
	string wire = daily.Wire();
	Check("summary: goes to the notifier as one line", !wire.Contains('\n') && (ReadCard(wire) is not null));
	Check("summary: read back, it draws the same", Html(ReadCard(wire)!) == tg && Md(ReadCard(wire)!) == dc);
	Check("summary: an ordinary sentence isn't taken for a card", ReadCard("card dropped in Rust") == null && ReadCard(GamerFarm.Core.ReportCard.WirePrefix + "{broken") == null);
	Type blockType = notifier.GetNestedType("Block", BindingFlags.NonPublic | BindingFlags.Public)!;
	string Part(GamerFarm.Topic topic, List<string> lines) => (string) notifier.GetMethod("TelegramPart", S)!.Invoke(null, [Activator.CreateInstance(blockType, topic, "report", lines)])!;
	Check("telegram: a daily summary block is the card", Part(GamerFarm.Topic.Summary, [wire]) == tg);

	// A huge fleet, with one thing that wants a look: what needs a look first and whole, the account list cut with how many
	// were left out, the total and the app's lines kept - under Telegram's limit as Telegram counts it, every tag closed.
	List<GamerFarm.Core.DailyReport.Day> many = [.. Enumerable.Range(1, 400).Select(static i => new GamerFarm.Core.DailyReport.Day($"account{i} & co", 192, 4, 0, 0))];
	List<GamerFarm.Core.ReportCard.Row> banned = [new(new GamerFarm.Core.Said("{0}", "account400 & co"), new GamerFarm.Core.Said("new ban on record"), Alert: true)];
	GamerFarm.Core.ReportCard huge = GamerFarm.Core.DailyReport.Card(many, false, new GamerFarm.Core.Said("last 24h"), false, banned, morning);
	string big = Part(GamerFarm.Topic.Summary, [huge.Wire()]);
	int shown = (int) notifier.GetMethod("Shown", S)!.Invoke(null, [big])!;
	System.Text.RegularExpressions.Match more = System.Text.RegularExpressions.Regex.Match(big, @"\n…and (\d+) more\n");
	int listed = System.Text.RegularExpressions.Regex.Matches(big[Math.Max(0, big.IndexOf("// ACCOUNTS", StringComparison.Ordinal))..], @"◈ account\d+ &amp; co: <b>").Count;
	Check("telegram: a huge summary stays under Telegram's limit on what shows - the HTML around it doesn't count against it", (shown <= 3900) && (shown > 3600) && (big.Length > shown), $"{shown} shown, {big.Length} HTML");
	Check("telegram: ...ATTENTION first and whole, the cut account list says how many more, then All accounts and SYSTEM",
		big.Contains("<code>// ATTENTION</code>\n◈ account400 &amp; co: <b>new ban on record !</b>", StringComparison.Ordinal)
		&& (big.IndexOf("// ATTENTION", StringComparison.Ordinal) < big.IndexOf("// ACCOUNTS", StringComparison.Ordinal))
		&& more.Success && (int.Parse(more.Groups[1].Value) + listed == 400) && (listed > 30)
		&& big.Contains("…and " + more.Groups[1].Value + " more\n◈ All accounts: <b>", StringComparison.Ordinal)
		&& big.Contains("<code>// SYSTEM</code>", StringComparison.Ordinal) && !big.EndsWith("\n…", StringComparison.Ordinal), $"{listed} listed, {more.Groups[1].Value} more");
	Check("telegram: ...with every tag closed and no entity cut", (big.Split("<b>").Length == big.Split("</b>").Length) && (big.Split("<code>").Length == big.Split("</code>").Length) && !big.Contains("&am\n", StringComparison.Ordinal));
	string bigMd = Md(huge);
	Check("discord: a huge summary the same way - under 4000, ATTENTION kept, the list cut with how many more",
		(bigMd.Length <= 4000) && bigMd.Contains("◈ account400 & co: **new ban on record !**", StringComparison.Ordinal)
		&& System.Text.RegularExpressions.Regex.IsMatch(bigMd, @"\n…and \d+ more\n◈ All accounts: \*\*") && bigMd.Contains("`// SYSTEM`", StringComparison.Ordinal), $"{bigMd.Length}");

	// Weekly: the same look, with the week's extras.
	List<GamerFarm.Core.WeeklyReport.Week> weeks = [
		new("wk-a", 14 * 60, 7 * 60, 3, 1, 0, 2.5m),
		new("wk-off", 0, null, 0, 0, 0, null),
		new("wk-new", 30, null, 0, 0, 2, null, ValueGap: true)
	];
	GamerFarm.Core.ReportCard weekly = GamerFarm.Core.WeeklyReport.Card(weeks, true, new DateTime(2026, 9, 24), new DateTime(2026, 9, 30), [], morning);
	List<string> wk = Plain(weekly);
	Check("weekly summary: titled with the week", wk[0].StartsWith("── Weekly report · 2026-09-24 to 2026-09-30 · 05:00 ", StringComparison.Ordinal) && wk[1] == "// THIS WEEK", wk[0]);
	Check("weekly summary: the week next to the one before, the extras only when they're something",
		Row(wk, "wk-a") == "◈ wk-a: 14h played (last week 7h) · 3 cards · 1 listed · inventory +" + GamerFarm.PriceBook.Symbol + "2.50", Row(wk, "wk-a") ?? "");
	Check("weekly summary: an account off all week says off", Row(wk, "wk-off") == "◈ wk-off: off");
	Check("weekly summary: no hours before the week - no comparison, not 'last week 0h'", Row(wk, "wk-new") == "◈ wk-new: 30m played · 2 comments", Row(wk, "wk-new") ?? "");
	Check("weekly summary: All accounts, its inventory total marked partial when an account's change isn't known",
		Row(wk, "All accounts") == "◈ All accounts: 15h played (last week 7h) · 3 cards · 1 listed · inventory +" + GamerFarm.PriceBook.Symbol + "2.50 (partial) · 2 comments", Row(wk, "All accounts") ?? "");
	Check("weekly summary: Telegram and Discord the same way, titled so it isn't taken for a daily one", Html(weekly).Contains("<code>// THIS WEEK</code>", StringComparison.Ordinal) && Html(weekly).Contains("▸ <b>Weekly report · 2026-09-24 to 2026-09-30</b>", StringComparison.Ordinal)
		&& Md(weekly).Contains("▸ **Weekly report · 2026-09-24 to 2026-09-30**", StringComparison.Ordinal)
		&& Md(weekly).Contains("◈ wk-off: off", StringComparison.Ordinal) && NoEmoji(Html(weekly)) && NoEmoji(Md(weekly)));

	// The time zone beside the time: a short name where there is one, the offset where there isn't.
	Check("summary: UTC says UTC", Zone(TimeZoneInfo.Utc, new DateTime(2026, 7, 1)) == "UTC");
	Check("summary: a zone with only a long name gives its offset", Zone(TimeZoneInfo.CreateCustomTimeZone("nf-test", TimeSpan.FromHours(5.5), "Somewhere Standard Time", "Somewhere Standard Time"), new DateTime(2026, 7, 1)) == "UTC+5:30");
	TimeZoneInfo? stJohns = null;
	foreach (string id in new[] { "Newfoundland Standard Time", "America/St_Johns" }) {
		try { stJohns = TimeZoneInfo.FindSystemTimeZoneById(id); break; } catch (Exception) { /* not this machine's kind of id */ }
	}
	Check("summary: Newfoundland is NDT in summer and NST in winter", (stJohns == null) || ((Zone(stJohns, new DateTime(2026, 7, 1, 12, 0, 0)) == "NDT") && (Zone(stJohns, new DateTime(2026, 1, 15, 12, 0, 0)) == "NST")),
		stJohns == null ? "no such zone here" : Zone(stJohns, new DateTime(2026, 7, 1, 12, 0, 0)));

	// Lisbon and Dublin aren't London: WET/WEST and GMT/IST. Found by their IANA ids (which .NET takes on Windows too).
	string Seasons(string id) {
		try {
			TimeZoneInfo z = TimeZoneInfo.FindSystemTimeZoneById(id);
			return Zone(z, new DateTime(2026, 1, 15, 12, 0, 0)) + "/" + Zone(z, new DateTime(2026, 7, 1, 12, 0, 0));
		} catch (TimeZoneNotFoundException) {
			return "missing";
		}
	}
	Check("summary: Lisbon is WET/WEST, Dublin GMT/IST, London GMT/BST",
		(Seasons("Europe/Lisbon") is "WET/WEST" or "missing") && (Seasons("Europe/Dublin") is "GMT/IST" or "missing") && (Seasons("Europe/London") is "GMT/BST" or "missing")
		&& (Seasons("Europe/Lisbon") != "missing"), $"{Seasons("Europe/Lisbon")} {Seasons("Europe/Dublin")} {Seasons("Europe/London")}");

	// Stopped dead this week after a week of play: "off" alone lost the one comparison worth seeing.
	List<string> stopped = Plain(GamerFarm.Core.WeeklyReport.Card([
		new("wk-stopped", 0, 100 * 60, 0, 0, 0, null),
		new("wk-talking", 0, 100 * 60, 0, 0, 3, null),
		new("wk-never", 0, 0, 0, 0, 0, null)
	], true, new DateTime(2026, 9, 24), new DateTime(2026, 9, 30), [], morning));
	Check("weekly summary: no hours this week after some last week - 'off (last week 100h)', or 0h beside the other figures; nothing either week is just off",
		(Row(stopped, "wk-stopped") == "◈ wk-stopped: off (last week 100h)") && (Row(stopped, "wk-talking") == "◈ wk-talking: 0h played (last week 100h) · 3 comments")
		&& (Row(stopped, "wk-never") == "◈ wk-never: off"), string.Join(" | ", stopped));
}

// ── after an update: one short "what's new" line with where to read it, not every change strung across the window ──
internal static void Block092() {
	Check("what's new: the release's own page", GamerFarm.Core.SelfUpdate.ReleasePage("1.6.2") == "https://github.com/VisaHolder/gamerfarm/releases/tag/v1.6.2"
		&& GamerFarm.Core.SelfUpdate.ReleasePage("v1.6.2") == GamerFarm.Core.SelfUpdate.ReleasePage("1.6.2"));
	string su = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "SelfUpdate.cs"));
	Check("what's new: the log line is the version and the link, not the notes", su.Contains("Log.Info(new Said(\"what's new in {0}: {1}\", p[1], ReleasePage(p[1])));", StringComparison.Ordinal));
}

// ── links in the log are blue and open in the browser - in the window and on the dashboard ─────────────────────────
internal static void Block093() {
	string root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string mw = File.ReadAllText(Path.Combine(root, "Windows", "MainWindow.cs"));
	Check("window: log links are drawn blue and underlined, remembered for the click", mw.Contains("DrawLinks(dc, text, TextX, y, textRoom, shownTo);", StringComparison.Ordinal)
		&& mw.Contains("_fontMonoLink = CreateFont(13, 0, 0, 0, 400, 0, 1,", StringComparison.Ordinal) && mw.Contains("_links.Add((from, y, visible, shownH, url));", StringComparison.Ordinal));
	// A click on the "scrolled back" strip, or the question's, opened a link on the log line painted over underneath.
	Check("window: a link under the scrolled-back strip or the question's can't be clicked",
		mw.Contains("shownTo = Math.Min(shownTo, (top + height) - (LineH + 2));", StringComparison.Ordinal)
		&& mw.Contains("shownTo = Math.Min(shownTo, bottom - 20);", StringComparison.Ordinal)
		&& mw.Contains("int shownH = Math.Min(LineH, shownTo - y);", StringComparison.Ordinal) && mw.Contains("if (shownH > 0) {", StringComparison.Ordinal));
	Check("window: a click on one opens it, and the cursor is a hand over it", mw.Contains("if (LinkAt(mx, my) is { } link) {", StringComparison.Ordinal)
		&& mw.Contains("case WmSetCursor when _overLink", StringComparison.Ordinal));
	Check("window: only web addresses are links", mw.Contains("[System.Text.RegularExpressions.GeneratedRegex(@\"https?://", StringComparison.Ordinal));
	string js = File.ReadAllText(Path.Combine(root, "wwwroot", "app.js"));
	Check("dashboard: the log, the recent list and command replies link their web addresses",
		js.Contains("<span class=\"m\">${lead}${linked(text === null ? l.Text : text, q)}</span>", StringComparison.Ordinal) && js.Contains("<span>${linked(l.Text)}</span>", StringComparison.Ordinal)
		&& js.Contains("pushLocal(`<div class=\"reply\">${linked(res.output)}</div>`)", StringComparison.Ordinal));
	Check("dashboard: links open in a new tab with no way back to the page", js.Contains("target=\"_blank\" rel=\"noopener noreferrer\"", StringComparison.Ordinal));
}

// ── races in the account core: what's announced, the owner's session, restarts, comments, grinds, logons ──────────
internal static async Task Block094Async() {
	const BindingFlags RI = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
	Type bt = typeof(GamerFarm.Core.Bot);
	string botCs = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "Bot.cs")).Replace("\r\n", "\n");
	string stuckCs = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "StuckWatch.cs")).Replace("\r\n", "\n");
	string Between(string src, string from, string to) {
		int a = src.IndexOf(from, StringComparison.Ordinal);
		int b = a < 0 ? -1 : src.IndexOf(to, a + from.Length, StringComparison.Ordinal);
		return (a < 0) || (b < 0) ? "" : src[a..b];
	}
	object? Invoke(object target, string method, params object?[] args) => bt.GetMethod(method, RI)!.Invoke(target, args);
	T Field<T>(object target, string name) => (T) bt.GetField(name, RI)!.GetValue(target)!;
	void SetField(object target, string name, object? value) => bt.GetField(name, RI)!.SetValue(target, value);
	void SetProp(object target, string name, object? value) => bt.GetProperty(name, RI)!.SetValue(target, value);
	void Session(GamerFarm.Core.Bot b, bool blocked, uint app = 0) => Invoke(b, "NotePlayingSession", blocked, app);
	GamerFarm.Core.Bot Online(string name) {
		var b = new GamerFarm.Core.Bot(name, new GamerFarm.Config.BotConfig { CustomGameNameEnabled = false, ResumeDelayMinutes = 0 });
		SetProp(b, "State", GamerFarm.Core.BotState.Online);
		return b;
	}
	bool wasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;

	try {
		// A. games sent over the owner's own session: SetPlaying racing the stand-down never leaves our games "on" while he plays.
		var owner = Online("race-owner");
		int overOwner = 0, mismatched = 0;
		for (int i = 0; i < 400; i++) {
			Session(owner, false);
			using Barrier go = new(2);
			Task play = Task.Run(() => { go.SignalAndWait(); owner.SetPlaying([730, 440]); });
			Task stand = Task.Run(() => { go.SignalAndWait(); Session(owner, true, 730); });
			Task.WaitAll(play, stand);
			if (owner.PlayingBlocked && (owner.PlayingApps.Count != 0)) {
				overOwner++;
			}
		}
		Check("race A: a SetPlaying racing the stand-down never leaves games announced over the owner's session", overOwner == 0, $"{overOwner} of 400");
		Session(owner, false);
		for (int i = 0; i < 400; i++) {
			using Barrier go = new(2);
			Task one = Task.Run(() => { go.SignalAndWait(); owner.SetPlaying([1, 2]); });
			Task two = Task.Run(() => { go.SignalAndWait(); owner.SetPlaying([3, 4]); });
			Task.WaitAll(one, two);
			var announced = Field<List<uint>?>(owner, "_announcedApps");
			if ((announced == null) || !announced.SequenceEqual(owner.PlayingApps)) {
				mismatched++;
			}
		}
		Check("race A: two SetPlaying at once leave what we think we announced equal to what we sent last", mismatched == 0, $"{mismatched} of 400");
		Session(owner, true, 730);
		owner.SetPlaying([730]);
		Check("race A: after the stand-down nothing new is announced", owner.PlayingApps.Count == 0 && owner.Playing.Length == 0);
		Session(owner, false);
		Check("race A: the courtesy wait is set before the flag drops", Between(botCs, "internal void NotePlayingSession(", "YouPlayedAt = DateTime.UtcNow;")
			.Contains("_resumeAt = resumeAt;\n\t\t\t\tPlayingBlocked = false;", StringComparison.Ordinal));
		Check("race A: SetPlaying decides under the play lock, and so does its delayed second half",
			botCs.Contains("lock (_playGate) {\n\t\t\tSetPlayingLocked(appIds, overrideName, force);", StringComparison.Ordinal)
			&& Between(botCs, "private void SetPlayingLocked(", "public void StopPlaying()").Contains("lock (_playGate) {\n\t\t\t\t\t\tif ((Volatile.Read(ref _playSequence) != mine)", StringComparison.Ordinal));

		// B. the persona re-sent under the owner a few seconds after he started playing.
		var persona = Online("race-persona");
		int seq = Field<int>(persona, "_playSequence");
		bool free = (bool) Invoke(persona, "StillRePersona", seq)!;
		SetProp(persona, "PlayingBlocked", true);
		bool underOwner = (bool) Invoke(persona, "StillRePersona", seq)!;
		SetProp(persona, "PlayingBlocked", false);
		SetProp(persona, "Paused", true);
		bool whilePaused = (bool) Invoke(persona, "StillRePersona", seq)!;
		SetProp(persona, "Paused", false);
		Session(persona, true, 730);
		Session(persona, false);
		bool afterStandDown = (bool) Invoke(persona, "StillRePersona", seq)!;
		Check("race B: the delayed persona re-send goes ahead only while the account is still ours",
			free && !underOwner && !whilePaused && !afterStandDown, $"free {free}, owner {underOwner}, paused {whilePaused}, after a stand-down {afterStandDown}");
		Check("race B: the re-send checks that under the play lock", Between(botCs, "private void RePersonaShortly()", "private int _flagsAsSeen")
			.Contains("lock (_playGate) {\n\t\t\t\t\t\tif (!StillRePersona(mine)) {", StringComparison.Ordinal));

		// C. a removed account signing back in; a stop during the stuck alarm's restart undone.
		var ghost = new GamerFarm.Core.Bot("race-ghost", new GamerFarm.Config.BotConfig());
		await ghost.DisposeAsync();
		Task late = ghost.StartAsync();
		bool quick = await Task.WhenAny(late, Task.Delay(5000)) == late;
		Check("race C: a start after the dispose does nothing - no ghost sign-in", quick && ghost.Disposed && !ghost.Running && ghost.State == GamerFarm.Core.BotState.Stopped,
			$"returned {quick}, running {ghost.Running}, {ghost.State}");
		Type sw = typeof(GamerFarm.Core.StuckWatch);
		const BindingFlags SS = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
		var restarting = (HashSet<string>) sw.GetField("Restarting", SS)!.GetValue(null)!;
		object swGate = sw.GetField("Gate", SS)!.GetValue(null)!;
		void Restarting(string name, bool on) {
			lock (swGate) {
				if (on) { restarting.Add(name); } else { restarting.Remove(name); }
			}
		}
		MethodInfo still = sw.GetMethod("StillRestarting", SS)!;
		var restarted = new GamerFarm.Core.Bot("race-restart", new GamerFarm.Config.BotConfig { Enabled = true });
		Restarting(restarted.Name, true);
		long stops = restarted.StopCount;
		await restarted.StopAsync();   // the restart's own stop
		bool goesAhead = (bool) still.Invoke(null, [restarted, stops + 1])!;
		await restarted.StopAsync();   // somebody's 'stop' during the 1.5s
		bool afterUserStop = (bool) still.Invoke(null, [restarted, stops + 1])!;
		Restarting(restarted.Name, false);   // what Reset does after a restore
		bool afterReset = (bool) still.Invoke(null, [restarted, restarted.StopCount])!;
		Restarting(restarted.Name, true);
		restarted.Cfg.Enabled = false;
		bool afterDisable = (bool) still.Invoke(null, [restarted, restarted.StopCount])!;
		restarted.Cfg.Enabled = true;
		await restarted.DisposeAsync();
		bool afterDispose = (bool) still.Invoke(null, [restarted, restarted.StopCount])!;
		Restarting(restarted.Name, false);
		Check("race C: the stuck alarm starts it again only if nothing stopped, switched off, removed or called it off meanwhile",
			goesAhead && !afterUserStop && !afterReset && !afterDisable && !afterDispose,
			$"own stop {goesAhead}, user stop {afterUserStop}, reset {afterReset}, disabled {afterDisable}, disposed {afterDispose}");
		Check("race C: the restart asks before starting", Between(stuckCs, "internal static Func<Bot, Task> Restart", "internal static bool StillRestarting")
			.Contains("if (!StillRestarting(b, stops + 1)) {", StringComparison.Ordinal));
		Check("race C: the dispose is marked under the stop lock, and a start checks it there", Between(botCs, "public async ValueTask DisposeAsync()", "public readonly record struct AppOwnership")
			.Contains("Volatile.Write(ref _disposed, true);", StringComparison.Ordinal)
			&& Between(botCs, "private async Task StartCoreAsync()", "public bool Stopping").Contains("if (Volatile.Read(ref _disposed)) {", StringComparison.Ordinal));

		// D. two pushes, one comment - said once.
		var talky = Online("race-comments");
		SetField(talky, "_lastCommentAt", 50L);
		int said = 0;
		void Count(GamerFarm.Log.Entry e) {
			if ((e.Source == "race-comments") && e.Said.ToEnglish().StartsWith("new comment", StringComparison.Ordinal)) {
				Interlocked.Increment(ref said);
			}
		}
		GamerFarm.Log.Written += Count;
		try {
			List<GamerFarm.Core.Bot.ProfileComment> onProfile = [new("amy", "hi there", 100)];
			Func<Task<List<GamerFarm.Core.Bot.ProfileComment>>> read = async () => { await Task.Delay(100); return [.. onProfile]; };
			MethodInfo announce = bt.GetMethod("AnnounceCommentsAsync", RI)!;
			Task a1 = (Task) announce.Invoke(talky, [1, 50L, read])!;
			Task a2 = (Task) announce.Invoke(talky, [1, 50L, read])!;
			await Task.WhenAll(a1, a2);
			Check("race D: two pushes for one comment announce it once", said == 1, $"{said} lines");
			onProfile.Insert(0, new("bob", "second", 200));
			await (Task) announce.Invoke(talky, [1, 100L, read])!;
			Check("race D: a genuinely new comment after that is still announced", said == 2, $"{said} lines");
		} finally {
			GamerFarm.Log.Written -= Count;
		}

		// E. grind and drop run: a stop mid-count doesn't come back, counts aren't lost.
		var grinder = new GamerFarm.Core.Bot("race-grind", new GamerFarm.Config.BotConfig());
		string grindPath = (string) bt.GetProperty("GrindPath", RI)!.GetValue(grinder)!;
		int resurrected = 0;
		for (int i = 0; i < 200; i++) {
			grinder.StartGrind(460920, TimeSpan.FromHours(1), drops: 50);
			using Barrier go = new(3);
			Task counting = Task.Run(() => { go.SignalAndWait(); for (int k = 0; k < 5; k++) { grinder.CountGrindDrops(1); } });
			Task holding = Task.Run(() => { go.SignalAndWait(); grinder.HoldGrindStart(); });
			Task stopping = Task.Run(() => { go.SignalAndWait(); grinder.StopGrind(); });
			Task.WaitAll(counting, holding, stopping);
			if ((grinder.GrindGame != 0) || (grinder.GrindUntil != null) || File.Exists(grindPath)) {
				resurrected++;
			}
		}
		Check("race E: a grind stopped while drops were being counted stays stopped, on disk too", resurrected == 0, $"{resurrected} of 200");
		grinder.StartGrind(460920, TimeSpan.FromHours(1), drops: 3);
		grinder.CountGrindDrops(1, 730);
		Check("race E: drops from another game don't count against the run", grinder.GrindDropsLeft == 3);
		grinder.StopGrind();
		grinder.CountGrindDrops(1);
		Check("race E: counting after the stop writes nothing back", grinder.GrindGame == 0 && !File.Exists(grindPath));
		grinder.StartDropsFirst(460920, 1000);
		Parallel.For(0, 4, _ => { for (int k = 0; k < 100; k++) { grinder.CountDropsFirst(460920, 1); } });
		Check("race E: drops counted from four threads at once are all counted", grinder.DropsFirstGot == 400, $"{grinder.DropsFirstGot}");
		grinder.StopDropsFirst();
		DateTime until = DateTime.UtcNow.AddHours(2);
		SetProp(grinder, "GrindUntil", until);
		Check("race E: the grind's end is kept as ticks and reads back the same", grinder.GrindUntil == until && grinder.GrindUntil?.Kind == DateTimeKind.Utc);
		SetProp(grinder, "GrindUntil", null);
		Check("race E: ...and none reads back as none", grinder.GrindUntil == null && !grinder.Grinding);

		// F. an older logon's handler carrying on after a newer one.
		var relog = Online("race-logon");
		SetField(relog, "_running", true);
		SetField(relog, "_logonGen", 5L);
		bool current = (bool) Invoke(relog, "LogonStillCurrent", 5L)!;
		bool stale = (bool) Invoke(relog, "LogonStillCurrent", 4L)!;
		SetProp(relog, "State", GamerFarm.Core.BotState.Reconnecting);
		bool dropped = (bool) Invoke(relog, "LogonStillCurrent", 5L)!;
		SetField(relog, "_running", false);
		Check("race F: only the latest logon, on a running signed-in account, carries on", current && !stale && !dropped, $"current {current}, stale {stale}, dropped {dropped}");
		string logonBody = Between(botCs, "private async Task OnLoggedOnAsync(", "private void OnLoggedOff(");
		Check("race F: the logon takes its number first and checks it after the wait and before starting the modules",
			logonBody.StartsWith("private async Task OnLoggedOnAsync(SteamUser.LoggedOnCallback cb) {\n\t\tlong logon = Interlocked.Increment(ref _logonGen);", StringComparison.Ordinal)
			&& (logonBody.Split("if (!LogonStillCurrent(logon)) {").Length == 3)
			&& logonBody.Contains("await _stopGate.WaitAsync().ConfigureAwait(false);", StringComparison.Ordinal));

		// G. human mode banks the session in flight as it stops - the sign-in time must still be there.
		var banker = Online("race-bank");
		var probe = new RaceProbeModule(banker);
		banker.AddModule(probe);
		SetProp(banker, "OnlineSince", DateTime.UtcNow.AddMinutes(-3));
		await banker.StopAsync();
		Check("race G: a stop stops the modules while the sign-in time is still there, then clears it", probe.SawSignIn == true && banker.OnlineSince == null, $"saw {probe.SawSignIn}");
		probe.SawSignIn = null;
		SetProp(banker, "State", GamerFarm.Core.BotState.Online);
		SetProp(banker, "OnlineSince", DateTime.UtcNow.AddMinutes(-3));
		await (Task) Invoke(banker, "OnDisconnectedAsync", Field<long>(banker, "_session"))!;
		Check("race G: a disconnect does the same", probe.SawSignIn == true && banker.OnlineSince == null, $"saw {probe.SawSignIn}");
		Check("race G: a Steam log-off leaves the sign-in time for the disconnect to clear",
			!Between(botCs, "private void OnLoggedOff(", "private async void OnDisconnected(").Contains("OnlineSince = null;", StringComparison.Ordinal));
		await banker.DisposeAsync();

		// The rest: the reconnect's token read once, connects under the stop lock, sign-in waits tied to the run, a trade count
		// that can't overwrite a newer push, a stable web sessionid, no disposed lock to trip over.
		Check("race: the reconnect reads the run's token once", !botCs.Contains("_cts?.Token", StringComparison.Ordinal)
			&& Between(botCs, "private async Task OnDisconnectedAsync(long session)", "// ── heartbeat").Contains("CancellationToken ct = _runToken;", StringComparison.Ordinal));
		Check("race: both connects happen under the stop lock, after checking the run is still on",
			Between(botCs, "private async Task StartCoreAsync()", "public bool Stopping").Contains("await _stopGate.WaitAsync().ConfigureAwait(false);\n\n\t\ttry {\n\t\t\tif (!_running || (Interlocked.Read(ref _session) != session)) {", StringComparison.Ordinal)
			&& Between(botCs, "private async Task OnDisconnectedAsync(long session)", "// ── heartbeat").Contains("await _stopGate.WaitAsync(ct).ConfigureAwait(false);", StringComparison.Ordinal));
		Check("race: a password or QR sign-in stops waiting when its run is stopped",
			botCs.Contains("poll = await session.PollingWaitForResultAsync(ct).ConfigureAwait(false);", StringComparison.Ordinal)
			&& botCs.Contains("CancellationTokenSource.CreateLinkedTokenSource(giveUp.Token, ct);", StringComparison.Ordinal)
			&& botCs.Contains("} catch (Exception) when (ct.IsCancellationRequested || (Interlocked.Read(ref _session) != session)) {", StringComparison.Ordinal));
		Check("race: the QR sign-in's account name is saved under the config lock",
			Between(botCs, "private async Task<bool> SignInWithQrAsync(", "private void ShowQr(").Contains("lock (CfgGate) {", StringComparison.Ordinal)
			&& botCs.Contains("public Lock CfgGate { get; } = new();", StringComparison.Ordinal));
		var trades = new GamerFarm.Core.Bot("race-trades", new GamerFarm.Config.BotConfig());
		trades.NoteTradeOffersSeen(3);
		bool fromUnknown = trades.TradeOffersWaiting == 3;
		trades.NoteTradeOffersSeen(5);
		bool notRaised = trades.TradeOffersWaiting == 3;
		trades.NoteTradeOffersSeen(1);
		Check("race: the trade count read off the page only ever lowers (or fills in) the pushed one", fromUnknown && notRaised && trades.TradeOffersWaiting == 1);
		object web = bt.GetProperty("Web", RI)!.GetValue(trades)!;
		MethodInfo init = web.GetType().GetMethod("Init")!;
		init.Invoke(web, [76561198000000000UL, "a.eyJleHAiOjk5OTk5OTk5OTl9.c"]);
		string sid1 = (string) web.GetType().GetProperty("SessionId")!.GetValue(web)!;
		init.Invoke(web, [76561198000000000UL, "b.eyJleHAiOjk5OTk5OTk5OTl9.d"]);
		string sid2 = (string) web.GetType().GetProperty("SessionId")!.GetValue(web)!;
		Check("race: a token refresh keeps the web sessionid, so a POST on its way still matches its cookie", (sid1.Length == 24) && (sid1 == sid2));
		await trades.DisposeAsync();
		var tokenLock = Field<SemaphoreSlim>(trades, "_tokenLock");
		bool released;
		try {
			await tokenLock.WaitAsync();
			tokenLock.Release();
			released = true;
		} catch (ObjectDisposedException) {
			released = false;
		}
		Check("race: a token mint still running at the dispose can release its lock", released);
		string inventory = Between(botCs, "private void OnItemAnnouncements(", "private int _inventoryVisitQueued;");
		Check("race: the delayed inventory visit checks the account is still signed in, same run",
			inventory.Contains("if (!await HeldThroughQuietAsync(session).ConfigureAwait(false)) {", StringComparison.Ordinal)
			&& Between(botCs, "private async Task<bool> HeldThroughQuietAsync(long session) {", "if (!GamerFarm.Modules.HumanMode.QuietHours(this)) {")
				.Contains("if (!_running || (State != BotState.Online) || (Interlocked.Read(ref _session) != session)) {", StringComparison.Ordinal));
		await owner.DisposeAsync();
		await persona.DisposeAsync();
		await talky.DisposeAsync();
		await grinder.DisposeAsync();
		await relog.DisposeAsync();
	} finally {
		GamerFarm.Log.Suppressed = wasSuppressed;
	}
}

// ── races: claims, saves in order, one-at-a-time work, settings and wake-ups ────────────────────────────────────────
internal static async Task Block095Async() {
	string Src(string rel) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", rel)).Replace("\r\n", "\n");
	const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-claims-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		Type botT = typeof(GamerFarm.Core.Bot);
		MethodInfo claimM = botT.GetMethod("ClaimItems", Any)!;
		MethodInfo releaseM = botT.GetMethod("ReleaseItems", Any)!;
		HashSet<ulong> Claim(GamerFarm.Core.Bot b, params ulong[] ids) => (HashSet<ulong>) claimM.Invoke(b, [ids])!;
		void Release(GamerFarm.Core.Bot b, params ulong[] ids) => releaseM.Invoke(b, [ids]);

		// 1. A swap claims its cards on both sides and hands them back.
		var giver = new GamerFarm.Core.Bot("race3-a", new GamerFarm.Config.BotConfig());
		var taker = new GamerFarm.Core.Bot("race3-b", new GamerFarm.Config.BotConfig());
		GamerFarm.Core.Looting.Item SwapCard(ulong id) => new(id, 1, 0, 1, "Trading Card", "card " + id, 440, 6);
		Claim(taker, 2);
		var busy = await GamerFarm.Core.Looting.SwapAsync(giver, taker, [SwapCard(1)], [SwapCard(2)]);
		Check("swap: a card the other side is already moving stops the swap", !busy.Ok && busy.Message.Contains("already being sent, sold or swapped", StringComparison.Ordinal), busy.Message);
		Check("swap: ...and its own card is handed back", Claim(giver, 1).Count == 1);
		Release(giver, 1);
		Release(taker, 2);
		var swaps = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(() => GamerFarm.Core.Looting.SwapAsync(giver, taker, [SwapCard(1)], [SwapCard(2)]))));
		Check("swap: 32 at once, signed out - each refused, none leaves a card claimed", swaps.All(static s => !s.Ok) && (Claim(giver, 1).Count == 1) && (Claim(taker, 2).Count == 1));
		Release(giver, 1);
		Release(taker, 2);
		Check("swap: the claim comes before anything else; learned bans are saved under the account's config gate",
			Src(Path.Combine("Core", "Looting.cs")).Contains("HashSet<ulong> mine = bot.ClaimItems(giving.Select(static i => i.AssetId));", StringComparison.Ordinal)
			&& Src(Path.Combine("Core", "Looting.cs")).Contains("lock (bot.CfgGate) {", StringComparison.Ordinal) && Src(Path.Combine("Modules", "BanWatch.cs")).Contains("lock (Bot.CfgGate) {", StringComparison.Ordinal));

		// 2. Achievement writes: one per account and game, worked out from the stats as they are then.
		MethodInfo gateOf = typeof(GamerFarm.Core.Achievements).GetMethod("GateOf", Any)!;
		var gates = new System.Collections.Concurrent.ConcurrentBag<object>();
		Parallel.For(0, 64, _ => gates.Add(gateOf.Invoke(null, [giver, 440u])!));
		Check("achievements: every writer to one game gets the same gate", gates.Distinct().Count() == 1 && !ReferenceEquals(gateOf.Invoke(null, [giver, 730u]), gates.First())
			&& !ReferenceEquals(gateOf.Invoke(null, [taker, 440u]), gates.First()));
		string ach = Src(Path.Combine("Core", "Achievements.cs"));
		Check("achievements: the write waits its turn and re-reads the stats before changing them",
			ach.Contains("await gate.WaitAsync(ct).ConfigureAwait(false);", StringComparison.Ordinal) && ach.Contains("CMsgClientGetUserStatsResponse? latest = await bot.Stats.GetUserStatsAsync(set.AppId, bot.SteamId, ct)", StringComparison.Ordinal)
			&& ach.Contains(": now.GetValueOrDefault(achievement.StatId);", StringComparison.Ordinal));

		// 3. The key queue: what's on disk is what's in memory, however many change it at once.
		typeof(GamerFarm.Core.KeyQueue).GetMethod("Reload", Any)!.Invoke(null, []);
		Parallel.For(0, 16, t => {
			for (int i = 0; i < 20; i++) {
				GamerFarm.Core.KeyQueue.Add([$"RACE{t:00}-{i:000}"]);

				if (i % 3 == 0) {
					GamerFarm.Core.KeyQueue.Done($"RACE{t:00}-{i:000}");
				} else if (i % 5 == 0) {
					GamerFarm.Core.KeyQueue.Defer($"RACE{t:00}-{i:000}");
				}
			}
		});
		List<string> inMemory = [.. GamerFarm.Core.KeyQueue.Snapshot().Select(static k => k.Key).Order()];
		typeof(GamerFarm.Core.KeyQueue).GetMethod("Reload", Any)!.Invoke(null, []);
		List<string> onDisk = [.. GamerFarm.Core.KeyQueue.Snapshot().Select(static k => k.Key).Order()];
		Check("key queue: 16 threads adding, using and deferring keys - the file holds exactly what memory does", (inMemory.Count == 16 * 13) && inMemory.SequenceEqual(onDisk), $"{inMemory.Count} in memory, {onDisk.Count} on disk");
		Check("key queue: a Flush for shutdown, and saves one at a time", typeof(GamerFarm.Core.KeyQueue).GetMethod("Flush", Any) != null
			&& Src(Path.Combine("Core", "KeyQueue.cs")).Contains("lock (SaveGate) {", StringComparison.Ordinal));

		// 4. The app's comment count (Plugins/Comments.cs): 200 written at once, all 200 in the file.
		await Task.WhenAll(Enumerable.Range(0, 200).Select(i => Task.Run(() => GamerFarm.Plugins.Comments.Count("race3", DateTime.UtcNow.AddSeconds(-i)))));
		GamerFarm.Plugins.Comments.Forget();
		int back = GamerFarm.Plugins.Comments.Window("race3").Count;
		Check("comments: 200 counted at once - all 200 are in the file", back == 200, $"{back}");

		// 5. One key worker at a time.
		var working = (SemaphoreSlim) typeof(GamerFarm.Core.Redeeming).GetField("Working", Any)!.GetValue(null)!;
		working.Wait();
		Task queued = GamerFarm.Core.Redeeming.WorkQueueAsync([]);
		bool leftAtOnce = queued.IsCompleted && (working.CurrentCount == 0);
		working.Release();
		await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(() => GamerFarm.Core.Redeeming.WorkQueueAsync([]))));
		Check("keys: a second worker while one is working goes straight away, and the gate is free after", leftAtOnce && (working.CurrentCount == 1));

		// 6. Saves in order; a refresh pressed mid-read isn't swallowed; the total is read whole.
		typeof(GamerFarm.Core.Lifetime).GetMethod("Reload", Any)!.Invoke(null, []);
		Parallel.For(0, 32, t => {
			for (int i = 0; i < 25; i++) {
				GamerFarm.Core.Lifetime.Add("race3", 1);

				if (i % 5 == 0) {
					GamerFarm.Core.Lifetime.Save();
				}
			}
		});
		GamerFarm.Core.Lifetime.Save();
		typeof(GamerFarm.Core.Lifetime).GetMethod("Reload", Any)!.Invoke(null, []);
		Check("lifetime: 32 threads adding and saving - the file has every minute", GamerFarm.Core.Lifetime.For("race3") == 800, $"{GamerFarm.Core.Lifetime.For("race3")}");
		Check("lifetime, inventory history, price book: each save holds its gate from the snapshot to the file",
			Src(Path.Combine("Core", "Lifetime.cs")).Contains("lock (SaveGate) {\n\t\t\t\tWriteLocked();", StringComparison.Ordinal)
			&& Src(Path.Combine("Core", "InventoryHistory.cs")).Contains("lock (SaveGate) {\n\t\t\t\tDictionary<string, List<Point>> snapshot;", StringComparison.Ordinal)
			&& Src(Path.Combine("Core", "PriceBook.cs")).Contains("lock (SaveGate) {\n\t\t\t\tif (_journal is not { } journal) {", StringComparison.Ordinal)
			&& Src(Path.Combine("Core", "InventoryHistory.cs")).Contains("due = DateTime.UtcNow - _lastSave > TimeSpan.FromMinutes(5);", StringComparison.Ordinal)
			&& Src(Path.Combine("Core", "PriceBook.cs")).Contains("due = DateTime.UtcNow - _lastSave > TimeSpan.FromSeconds(30);", StringComparison.Ordinal));

		GamerFarm.Core.InventoryValue inv = giver.Inventory;
		Type invT = typeof(GamerFarm.Core.InventoryValue);
		FieldInfo readAt = invT.GetField("_readAt", Any)!;
		MethodInfo markRead = invT.GetMethod("MarkRead", Any)!;
		int refreshesBefore = (int) invT.GetField("_refreshes", Any)!.GetValue(inv)!;
		inv.ForceRefresh();   // pressed while a read that began before it is still going
		markRead.Invoke(inv, [refreshesBefore]);
		bool keptAsked = (DateTime) readAt.GetValue(inv)! == DateTime.MinValue;
		markRead.Invoke(inv, [(int) invT.GetField("_refreshes", Any)!.GetValue(inv)!]);
		Check("inventory value: refresh pressed mid-read gets its own read; a read with no press counts as fresh",
			keptAsked && (DateTime.UtcNow - (DateTime) readAt.GetValue(inv)! < TimeSpan.FromMinutes(1)));
		Check("inventory value: the total and its games are published as one object", Src(Path.Combine("Core", "InventoryValue.cs")).Contains("private volatile Figures _figures", StringComparison.Ordinal)
			&& Src(Path.Combine("Core", "InventoryValue.cs")).Contains("public decimal Total => _figures.Total;", StringComparison.Ordinal));

		// 7. Human mode.
		Lock reentry = new();
		bool again = false;

		lock (reentry) {
			lock (reentry) {
				again = true;
			}
		}

		Check("human: the step gate can be taken again by the thread holding it (a step may reroll the day)", again);
		string hm = Src(Path.Combine("Modules", "HumanMode.cs"));
		int Body(string sig) => hm.IndexOf(sig, StringComparison.Ordinal);
		Check("human: a tick and 'wake' / 'human reroll' / 'habits forget' never run together",
			hm.Contains("lock (_stepGate) {\n\t\t\tStepLocked();", StringComparison.Ordinal)
			&& new[] { "public void WakeNow() {", "public void RerollToday() {", "public void ForgetHabits() {" }.All(s => (Body(s) > 0) && hm[Body(s)..(Body(s) + 200)].Contains("lock (_stepGate) {", StringComparison.Ordinal)));
		Check("human: the hour targets reached are locked, the farm game read once",
			hm.Contains("lock (_targetsReached) {", StringComparison.Ordinal) && hm.Contains("(Bot.PlayingApps is [uint only])", StringComparison.Ordinal) && !hm.Contains("_game = Bot.PlayingApps[0];", StringComparison.Ordinal));

		var hmBot = new GamerFarm.Core.Bot("race3-human", new GamerFarm.Config.BotConfig());
		Type hmT = typeof(GamerFarm.Modules.HumanMode);
		GamerFarm.Modules.HumanMode Playing10() {
			var h = new GamerFarm.Modules.HumanMode(hmBot);
			hmT.GetField("_phase", Any)!.SetValue(h, GamerFarm.Modules.HumanMode.Phase.Playing);
			hmT.GetField("_dayStamp", Any)!.SetValue(h, -1);   // nothing written to disk
			hmT.GetField("_bankedForLogon", Any)!.SetValue(h, DateTime.UtcNow.AddHours(-1));
			hmT.GetField("_bankedTo", Any)!.SetValue(h, DateTime.UtcNow.AddMinutes(-10).AddSeconds(-5));
			hmT.GetField("_lastBankAt", Any)!.SetValue(h, DateTime.UtcNow.AddSeconds(-30));

			return h;
		}

		// The Bot clears the sign-in time only once the modules have stopped, so a stop that finds it gone is the second of
		// two: a disconnect stopped them and banked, and this is the stop (or restart) after. Crediting from the sign-in it
		// had recorded counted the minutes since the disconnect - signed out - as played.
		GamerFarm.Modules.HumanMode stopped = Playing10();
		await stopped.StopAsync();
		GamerFarm.Modules.HumanMode ticked = Playing10();
		hmT.GetMethod("BankSession", Any)!.Invoke(ticked, null);
		Check("human: a stop after a disconnect already banked the sign-in credits nothing more", stopped.PlayedMinutesToday == 0, $"{stopped.PlayedMinutesToday}");
		DateTime hmLogon = DateTime.UtcNow.AddHours(-1);
		typeof(GamerFarm.Core.Bot).GetProperty("OnlineSince")!.SetValue(hmBot, hmLogon);
		GamerFarm.Modules.HumanMode signedIn = Playing10();
		hmT.GetField("_bankedForLogon", Any)!.SetValue(signedIn, hmLogon);
		await signedIn.StopAsync();
		typeof(GamerFarm.Core.Bot).GetProperty("OnlineSince")!.SetValue(hmBot, null);
		Check("human: ...while a stop with the sign-in time still there banks the minutes in flight", signedIn.PlayedMinutesToday == 10, $"{signedIn.PlayedMinutesToday}");
		Check("human: ...while an ordinary tick with no sign-in time still credits nothing (an outage isn't play)", ticked.PlayedMinutesToday == 0, $"{ticked.PlayedMinutesToday}");

		// 8. Card farming: one count of slots, whatever the limit becomes.
		Type cf = typeof(GamerFarm.Modules.CardFarmer);
		MethodInfo take = cf.GetMethod("TakeSlotAsync", Any)!, give = cf.GetMethod("ReleaseSlot", Any)!;
		Task<bool> Take(CancellationToken c = default) => (Task<bool>) take.Invoke(null, [c])!;
		void Give() => give.Invoke(null, []);
		GamerFarm.Modules.CardFarmer.ApplyConcurrencyLimit(2);
		int inside = 0, most = 0;
		await Task.WhenAll(Enumerable.Range(0, 24).Select(_ => Task.Run(async () => {
			bool got = await Take();
			int n = Interlocked.Increment(ref inside);
			int seen;

			while (((seen = Volatile.Read(ref most)) < n) && (Interlocked.CompareExchange(ref most, n, seen) != seen)) {
				// someone else raised it - look again
			}

			await Task.Delay(5);
			Interlocked.Decrement(ref inside);

			if (got) {
				Give();
			}
		})));
		Check("farming slots: 24 accounts, limit 2 - never more than 2 at once", most is 1 or 2, $"{most}");
		bool a1 = await Take(), a2 = await Take();
		GamerFarm.Modules.CardFarmer.ApplyConcurrencyLimit(1);
		Task<bool> third = Take();
		await Task.Delay(100);
		bool heldBack = !third.IsCompleted;
		Give();
		await Task.Delay(100);
		bool stillHeld = !third.IsCompleted;   // one still farming on the old limit of 2 fills the new limit of 1
		Give();
		bool thirdGot = await third.WaitAsync(TimeSpan.FromSeconds(5));
		Check("farming slots: lowered from 2 to 1 with 2 farming - the next waits until both are done", a1 && a2 && heldBack && stillHeld && thirdGot);
		Give();
		GamerFarm.Modules.CardFarmer.ApplyConcurrencyLimit(0);
		Check("farming slots: no limit - nothing to take", !await Take());
		string farmer = Src(Path.Combine("Modules", "CardFarmer.cs"));
		int finished = farmer.IndexOf("\t\t\t\tFinishedGame = game.AppId;\n\t\t\t}\n\n\t\t\tgame.CardsRemaining = fresh.CardsRemaining;", StringComparison.Ordinal);
		Check("farming: the last card's game is named before its count goes to 0, and a farm game knocked off is put back",
			(finished > 0) && farmer.Contains("&& Bot.PlayingApps.Contains(game.AppId)) {", StringComparison.Ordinal));
		string idlerSrc3 = Src(Path.Combine("Modules", "Idler.cs"));
		Check("idler: the grind game is read once and 0 is never played", idlerSrc3.Contains("uint grind = Bot.GrindGame;", StringComparison.Ordinal)
			&& idlerSrc3.Contains("Bot.SetPlaying([grind]);", StringComparison.Ordinal) && !idlerSrc3.Contains("Bot.SetPlaying([Bot.GrindGame]);", StringComparison.Ordinal));

		// 9. Rep4rep: a wake before the sleep isn't lost.
		{
			var r4m = new GamerFarm.Addons.Rep4Rep.Commenter(new GamerFarm.Addons.Rep4Rep.Rep4RepAddon(), "giver");
			Type rt = typeof(GamerFarm.Addons.Rep4Rep.Commenter);
			rt.GetMethod("Wake", Any)!.Invoke(r4m, []);   // 'wake' lands between two sleeps
			var sleep = (Task<bool>) rt.GetMethod("SleepOrWake", Any)!.Invoke(r4m, [TimeSpan.FromMinutes(10), CancellationToken.None])!;
			bool wokeFirst = await Task.WhenAny(sleep, Task.Delay(3000)) == sleep;
			var sleep2 = (Task<bool>) rt.GetMethod("SleepOrWake", Any)!.Invoke(r4m, [TimeSpan.FromMinutes(10), CancellationToken.None])!;
			await Task.Delay(100);
			bool keptSleeping = !sleep2.IsCompleted;
			rt.GetMethod("Wake", Any)!.Invoke(r4m, []);
			bool wokeAgain = await Task.WhenAny(sleep2, Task.Delay(3000)) == sleep2;
			Check("rep4rep: a wake-up that arrives between sleeps cuts the next one short - once", wokeFirst && keptSleeping && wokeAgain);
		}

		string r4 = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "addons", "rep4rep", "Commenter.cs")).Replace("\r\n", "\n");
		Check("rep4rep: the retry looks again after its wait, the post after taking its turn, the profile id is looked up once",
			r4.Contains("if (!await Sleep(TimeSpan.FromSeconds(pause), ct).ConfigureAwait(false) || Stopped(state)) {", StringComparison.Ordinal)
			&& r4.Contains("// Stopped or spent while this step was fetching", StringComparison.Ordinal)
			&& r4.Contains("lookup = _resolving ??= Task.Run(", StringComparison.Ordinal) && !r4.Contains("_profileId ??= await", StringComparison.Ordinal));

		// 10. Social: what was waiting at sign-in is answered.
		var social = new GamerFarm.Modules.Social(giver);
		typeof(GamerFarm.Modules.Social).GetMethod("CatchUpWaiting", Any)!.Invoke(social, []);   // signed out: no friends list yet, nothing to do, nothing thrown
		string so = Src(Path.Combine("Modules", "Social.cs"));
		Check("social: requests and invites already waiting are walked once the handlers are on",
			so.Contains("Bot.ChatMessage += OnChatMessage;\n\n\t\ttry {\n\t\t\tCatchUpWaiting();", StringComparison.Ordinal)
			&& so.Contains("EFriendRelationship.RequestRecipient", StringComparison.Ordinal) && so.Contains("EClanRelationship.Invited) {\n\t\t\t\t\tgroups.Add", StringComparison.Ordinal)
			&& so.Contains("CancellationToken ct = _runToken;", StringComparison.Ordinal) && !so.Contains("Cts?.Token", StringComparison.Ordinal));

		// 11. Event items: one of sticker / shop / queue at a time.
		var events = new GamerFarm.Modules.EventItems(giver);
		var eventsBusy = (SemaphoreSlim) typeof(GamerFarm.Modules.EventItems).GetField("_busy", Any)!.GetValue(events)!;
		eventsBusy.Wait();   // the loop is in the shop
		using var giveUp = new CancellationTokenSource(300);
		Task<int> command = events.ShopAsync(giveUp.Token);
		bool waitedItsTurn = false;

		try {
			await command;
		} catch (OperationCanceledException) {
			waitedItsTurn = true;
		}

		eventsBusy.Release();
		Check("event items: 'freeitems' while the loop is in the shop waits its turn", waitedItsTurn && (eventsBusy.CurrentCount == 1));

		// 12. Plugin settings: a first save racing the first read keeps every other setting.
		Directory.CreateDirectory(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "plugins"));
		File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "plugins", "race3.settings.json"), "{\"keep\":\"1\",\"also\":\"2\"}");
		Type hostT = typeof(GamerFarm.Core.Bot).Assembly.GetType("GamerFarm.Plugins.Host")!;
		object host = Activator.CreateInstance(hostT, Any, null, [null, "race3"], null)!;
		MethodInfo setValue = hostT.GetMethod("SetValue", Any)!, setting = hostT.GetMethod("Setting", Any, [typeof(string)])!;
		Parallel.For(0, 16, i => {
			setValue.Invoke(host, [$"k{i}", i.ToString(System.Globalization.CultureInfo.InvariantCulture), null]);
			_ = setting.Invoke(host, ["keep"]);
		});
		string saved = File.ReadAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "plugins", "race3.settings.json"));
		Check("plugin settings: 16 first saves at once - the file keeps the plugin's other settings and every new one",
			saved.Contains("\"keep\":\"1\"", StringComparison.Ordinal) && saved.Contains("\"also\":\"2\"", StringComparison.Ordinal) && Enumerable.Range(0, 16).All(i => saved.Contains($"\"k{i}\"", StringComparison.Ordinal)), saved);

		// 13. Bans: one look at a time, a second caller joins it.
		var bans = new GamerFarm.Modules.BanWatch(giver);
		FieldInfo checking = typeof(GamerFarm.Modules.BanWatch).GetField("_checking", Any)!;
		var inFlight = new TaskCompletionSource<GamerFarm.Modules.BanWatch.Bans?>();
		checking.SetValue(bans, inFlight.Task);
		Task<GamerFarm.Modules.BanWatch.Bans?> first = bans.CheckAsync(), second = bans.CheckAsync();
		await Task.Delay(50);
		bool joined = !first.IsCompleted && !second.IsCompleted;
		inFlight.SetResult(null);
		Check("bans: 'bans' while the timed look runs joins it rather than reading twice", joined && (await first == null) && (await second == null));
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}
}
