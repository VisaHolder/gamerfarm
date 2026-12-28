using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── "Who's been here": a visit from outside isn't drawn 480px tall by the log box's .out rule ──────────────────────
internal static void Block096() {
	string root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot");
	string js = File.ReadAllText(Path.Combine(root, "app.js"));
	string css = File.ReadAllText(Path.Combine(root, "style.css"));
	Check("visitors card: an outside visit is marked 'away', not 'out' (the log box's class)",
		js.Contains("x.Where === 'internet' ? 'away' : ''", StringComparison.Ordinal) && css.Contains(".ph-visit.away.ok", StringComparison.Ordinal) && !css.Contains(".ph-visit.out", StringComparison.Ordinal));
}

// ── races: an account's settings - a dashboard save and every other change take the account's lock ─────────────
internal static async Task Block097Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-cfggate-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		var web = new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = null, PropertyNameCaseInsensitive = true };
		MethodInfo saveBot = typeof(GamerFarm.Web.WebHost).GetMethod("SaveBotFromPage", BindingFlags.NonPublic | BindingFlags.Static)!;
		var gated = new GamerFarm.Core.Bot("gated", new GamerFarm.Config.BotConfig { Notes = "0" });
		GamerFarm.Config.ConfigStore.SaveBot("gated", gated.Cfg);
		const int Rounds = 200;

		// The dashboard saving one field while 'set'/enable/a learned ban change another, all at once.
		Task pages = Task.Run(() => Parallel.For(0, Rounds, i =>
			saveBot.Invoke(null, [gated, new System.Text.Json.Nodes.JsonObject { ["CustomGameName"] = $"page-{i}" }, web])));
		Task edits = Task.Run(() => Parallel.For(0, Rounds, _ => {
			lock (gated.CfgGate) {
				gated.Cfg.Notes = (int.Parse(gated.Cfg.Notes) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
				GamerFarm.Config.ConfigStore.SaveBot("gated", gated.Cfg);
			}
		}));
		await Task.WhenAll(pages, edits);
		GamerFarm.Config.BotConfig? onDisk = GamerFarm.Config.ConfigStore.LoadBot("gated");
		Check("account lock: 200 changes made beside 200 dashboard saves are all still there, in memory", gated.Cfg.Notes == "200", gated.Cfg.Notes);
		Check("account lock: ...and on disk", onDisk?.Notes == "200", onDisk?.Notes ?? "no file");
		Check("account lock: the dashboard's own change landed, and disk says what memory says",
			gated.Cfg.CustomGameName.StartsWith("page-", StringComparison.Ordinal) && (onDisk?.CustomGameName == gated.Cfg.CustomGameName), $"{gated.Cfg.CustomGameName} / {onDisk?.CustomGameName}");

		string host = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Web", "WebHost.cs"));
		string cmds = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Commands.cs"));
		Check("account lock: the dashboard's save writes onto the live settings under it, not a swapped-in copy",
			host.Contains("lock (bot.CfgGate) {", StringComparison.Ordinal) && host.Contains("CopyChanged(body, current, bot.Cfg);", StringComparison.Ordinal)
			&& !host.Contains("bot.Reconfigure(body);", StringComparison.Ordinal));
		Check("account lock: enable, play, name, persona and 'set' change and save under it",
			System.Text.RegularExpressions.Regex.Matches(cmds, @"lock \(bot\.CfgGate\) \{").Count >= 5);

		// 'reload' / an import reading every file while an account's settings are being changed and saved.
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		await mgr.AddAsync("synced", new GamerFarm.Config.BotConfig { Enabled = false, Notes = "0" });
		using (CancellationTokenSource stop = new()) {
			Task reloads = Task.Run(async () => {
				while (!stop.IsCancellationRequested) {
					await mgr.SyncFromDiskAsync();
				}
			});
			Task changes = Task.Run(() => {
				for (int i = 0; i < 150; i++) {
					GamerFarm.Core.Bot b = mgr.Get("synced")!;
					lock (b.CfgGate) {
						b.Cfg.Notes = (int.Parse(b.Cfg.Notes) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
						GamerFarm.Config.ConfigStore.SaveBot(b.Name, b.Cfg);
					}
				}
			});
			await changes;
			stop.Cancel();
			await reloads;
		}
		Check("reload: 150 changes made while the files are read again and again - none put back by an older read",
			(mgr.Get("synced")?.Cfg.Notes == "150") && (GamerFarm.Config.ConfigStore.LoadBot("synced")?.Notes == "150"), mgr.Get("synced")?.Cfg.Notes ?? "gone");
		string idler = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Config", "Import", "IdlerImport.cs")).Replace("\r\n", "\n");
		Check("import: every account's setting is read again, changed and saved under that account's lock",
			idler.Contains("lock (BotManager.GateFor(name)) {\n\t\t\t\t\tif (ConfigStore.LoadBot(name) is { } cfg) {", StringComparison.Ordinal));

		// Remove, add and reload of one name all at once: an account is running exactly when its file is there.
		int mismatched = 0;
		for (int i = 0; i < 25; i++) {
			await mgr.AddAsync("churn", new GamerFarm.Config.BotConfig { Enabled = false });
			await Task.WhenAll(Task.Run(() => mgr.RemoveAsync("churn")), Task.Run(() => mgr.AddAsync("churn", new GamerFarm.Config.BotConfig { Enabled = false })),
				Task.Run(() => mgr.SyncFromDiskAsync()));
			bool running = mgr.Get("churn") != null, file = File.Exists(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "churn.json"));
			mismatched += running == file ? 0 : 1;
			await mgr.RemoveAsync("churn");
		}
		Check("remove: never an account left running with its file deleted (or a file with nothing running it)", mismatched == 0, $"{mismatched} of 25");

		// A reload reading the file the moment it's removed. Read the way it reads, the read lets go of nothing: the file goes,
		// and an add of the same name right after saves over it - the reload still holding the old one open.
		string configs = GamerFarm.Config.ConfigStore.ConfigDir, stateDir = Path.Combine(configs, "state");
		await mgr.AddAsync("held", new GamerFarm.Config.BotConfig { Enabled = false });
		bool removedUnderRead, goneUnderRead;
		GamerFarm.Core.Bot? addedUnderRead;
		using (FileStream reading = new(Path.Combine(configs, "held.json"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
			removedUnderRead = await mgr.RemoveAsync("held");
			goneUnderRead = !File.Exists(Path.Combine(configs, "held.json")) && (mgr.Get("held") == null);
			addedUnderRead = await mgr.AddAsync("held", new GamerFarm.Config.BotConfig { Enabled = false, Notes = "again" });
		}
		Check("remove while a reload reads the file: removed, and the file is gone with it", removedUnderRead && goneUnderRead, $"{removedUnderRead} {goneUnderRead}");
		Check("remove while a reload reads the file: added again right after, the new file is the one on disk",
			(addedUnderRead != null) && (GamerFarm.Config.ConfigStore.LoadBot("held")?.Notes == "again"), GamerFarm.Config.ConfigStore.LoadBot("held")?.Notes ?? "no file");
		await mgr.RemoveAsync("held");
		string configsCode = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Config", "Configs.cs"));
		Check("remove: an account's file is read so it can still be deleted - never File.ReadAllText on it",
			!configsCode.Contains("File.ReadAllText(file)", StringComparison.Ordinal) && configsCode.Contains("FileShare.ReadWrite | FileShare.Delete", StringComparison.Ordinal));

		// Something else with it open for a moment (a virus scanner, a sync client): the delete waits for it, not given up.
		await mgr.AddAsync("scanned", new GamerFarm.Config.BotConfig { Enabled = false });
		Task<bool> removingScanned;
		using (FileStream scanning = new(Path.Combine(configs, "scanned.json"), FileMode.Open, FileAccess.Read, FileShare.Read)) {
			removingScanned = Task.Run(() => mgr.RemoveAsync("scanned"));
			await Task.Delay(150);
		}
		bool removedScanned = await removingScanned;
		Check("remove while the file is open elsewhere for a moment: tried again, and it's gone - not back at the next start",
			removedScanned && !File.Exists(Path.Combine(configs, "scanned.json")) && (mgr.Get("scanned") == null), $"{removedScanned}");

		// A file that can't be saved over: not added. Added, it ran on whatever the old file said.
		// Windows only: a file held open there can't be saved over. Linux and macOS replace it by renaming, open or not, so
		// the save goes through and there's nothing to refuse.
		if (OperatingSystem.IsWindows()) {
			string blockedFile = Path.Combine(configs, "blocked.json");
			File.WriteAllText(blockedFile, "{\"Notes\":\"old\"}");
			GamerFarm.Core.Bot? blocked;
			using (FileStream locked = new(blockedFile, FileMode.Open, FileAccess.Read, FileShare.Read)) {
				blocked = await mgr.AddAsync("blocked", new GamerFarm.Config.BotConfig { Enabled = false, Notes = "new" });
			}
			Check("add: its file couldn't be saved - not added, nothing running on the old file", (blocked == null) && (mgr.Get("blocked") == null), blocked?.Cfg.Notes ?? "");
			File.Delete(blockedFile);
		}

		// Hundreds of rounds at once, reloads reading every file all the while: an account runs exactly when its file is
		// there, and a removed one leaves nothing behind - no file, no overnight mark. On trial after an update, with a plain
		// Family View PIN, so every read saves the file again (see ConfigStore.Sealed): a reload's save lands right beside a
		// remove, and found the file there just before the remove deleted it - and wrote it back.
		int stressWrong = 0, stressLeft = 0;
		FieldInfo stressTrialF = typeof(GamerFarm.Core.SelfUpdate).GetField("_trialOk", BindingFlags.NonPublic | BindingFlags.Static)!;
		FieldInfo stressConfirmedF = typeof(GamerFarm.Core.SelfUpdate).GetField("_confirmed", BindingFlags.NonPublic | BindingFlags.Static)!;
		object? stressTrialBefore = stressTrialF.GetValue(null), stressConfirmedBefore = stressConfirmedF.GetValue(null);
		stressTrialF.SetValue(null, Path.Combine(tmpRoot, "started.txt"));
		stressConfirmedF.SetValue(null, false);
		bool stressResaves = false;
		System.Diagnostics.Stopwatch stressTook = System.Diagnostics.Stopwatch.StartNew();
		try {
			using (CancellationTokenSource stop = new()) {
				Task[] reloading = [.. Enumerable.Range(0, 2).Select(_ => Task.Run(async () => {
					while (!stop.IsCancellationRequested) {
						await mgr.SyncFromDiskAsync();
					}
				}))];
				await Task.WhenAll(Enumerable.Range(0, 6).Select(k => Task.Run(async () => {
					string n = "stress" + k;
					for (int r = 0; r < 50; r++) {
						await mgr.AddAsync(n, new GamerFarm.Config.BotConfig { Enabled = false, SteamParentalCode = "1234" });
						await Task.WhenAll(Task.Run(() => mgr.RemoveAsync(n)), Task.Run(() => mgr.AddAsync(n, new GamerFarm.Config.BotConfig { Enabled = false, SteamParentalCode = "1234" })),
							Task.Run(() => mgr.SyncFromDiskAsync()));
						if ((mgr.Get(n) != null) != File.Exists(Path.Combine(configs, n + ".json"))) {
							Interlocked.Increment(ref stressWrong);
						}
						await mgr.RemoveAsync(n);
						if ((mgr.Get(n) != null) || File.Exists(Path.Combine(configs, n + ".json"))) {
							Interlocked.Increment(ref stressLeft);
						}
					}
				})));
				stop.Cancel();
				await Task.WhenAll(reloading);
			}

			// The PIN stays plain through every save, so each read really did save again.
			await mgr.AddAsync("stresspin", new GamerFarm.Config.BotConfig { Enabled = false, SteamParentalCode = "1234" });
			stressResaves = File.ReadAllText(Path.Combine(configs, "stresspin.json")).Contains("\"1234\"", StringComparison.Ordinal);
			await mgr.RemoveAsync("stresspin");
		} finally {
			stressTrialF.SetValue(null, stressTrialBefore);
			stressConfirmedF.SetValue(null, stressConfirmedBefore);
		}
		int marks = Directory.Exists(stateDir) ? Directory.GetFiles(stateDir, "overnight-stress*.seen").Length : 0;
		Check("remove, 300 rounds beside reloads: on trial with a plain PIN, so every read saves the file again", stressResaves || !GamerFarm.Core.Secrets.Available);
		Check("remove, 300 rounds beside reloads: running exactly when the file is there", stressWrong == 0, $"{stressWrong} of 300");
		Check("remove, 300 rounds beside reloads: removed means gone - no file left to come back at the next start", stressLeft == 0, $"{stressLeft} of 300");
		Check("remove, 300 rounds beside reloads: no overnight mark left behind for a removed account", marks == 0, $"{marks} left");
		// GitHub's Intel Macs are several times slower at this than anything else (9-23s there, 2-6s elsewhere) - more room
		// there. Windows disks under Defender/AV contention took 24-73s for the same 300 rounds, so leave room there too;
		// the point of the check is that it finishes rather than deadlocks.
		bool slowMac = OperatingSystem.IsMacOS() && (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X64);
		int seconds = OperatingSystem.IsWindows() ? 120 : slowMac ? 45 : 20;
		Check("remove, 300 rounds beside reloads: done in a few seconds", stressTook.Elapsed < TimeSpan.FromSeconds(seconds), $"{stressTook.Elapsed.TotalSeconds:0.0}s");
		await mgr.RemoveAsync("synced");
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;

		try {
			Directory.Delete(tmpRoot, true);
		} catch (IOException) {
			// a temp folder - left for the OS
		}
	}
}

// ── races: an import's global blacklist is a new list, never added to in place ───────────────────────────────────
internal static async Task Block098Async() {
	string asfDir = Path.Combine(Path.GetTempPath(), "nf-asfbl-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(asfDir);

	try {
		File.WriteAllText(Path.Combine(asfDir, "ASF.json"), "{\"Blacklist\":[10,20]}");
		GamerFarm.Config.ImportSetting? blacklist = GamerFarm.Config.AsfImport.Read(asfDir).Settings.FirstOrDefault(static s => s.Name == "GlobalBlacklistedGames");
		var g = new GamerFarm.Config.GlobalConfig { GlobalBlacklistedGames = [10] };
		List<uint> before = g.GlobalBlacklistedGames;
		bool blThrew = false;

		// A save serialising the live list over and over while the import adds to it.
		using (CancellationTokenSource stop = new()) {
			Task reader = Task.Run(() => {
				while (!stop.IsCancellationRequested) {
					try {
						_ = System.Text.Json.JsonSerializer.Serialize(g);
					} catch (InvalidOperationException) {
						blThrew = true;
					}
				}
			});
			blacklist?.ToGlobal?.Invoke(g);
			stop.Cancel();
			await reader;
		}
		Check("import blacklist: the live list is replaced, not added to while a save reads it",
			(blacklist != null) && !ReferenceEquals(before, g.GlobalBlacklistedGames) && before.SequenceEqual([10u]) && g.GlobalBlacklistedGames.SequenceEqual([10u, 20u]) && !blThrew,
			string.Join(",", g.GlobalBlacklistedGames));
		string single = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Config", "Import", "SingleBoostrImport.cs"));
		Check("import blacklist: SingleBoostr's too", single.Contains("g.GlobalBlacklistedGames = [.. g.GlobalBlacklistedGames,", StringComparison.Ordinal)
			&& !single.Contains("GlobalBlacklistedGames.Add(", StringComparison.Ordinal));
	} finally {
		try {
			Directory.Delete(asfDir, true);
		} catch (IOException) {
			// a temp folder - left for the OS
		}
	}
}

// ── races: sign-in guesses sent all at once - each takes its place in the count before the password is compared ──
internal static async Task Block099Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	PropertyInfo currentWeb = typeof(GamerFarm.Web.WebHost).GetProperty("Current")!;
	object? realWeb = currentWeb.GetValue(null);
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-burst-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		const string Right = "burst-right-password-1234";
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false, WebPassword = Right, WebRemoteOffAfter = 0, WebSignInCode = false });
		var web = new GamerFarm.Web.WebHost(mgr, mgr.Global);
		const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
		MethodInfo tryLogin = typeof(GamerFarm.Web.WebHost).GetMethod("TryLogin", Inst)!;
		var failures = (System.Collections.Concurrent.ConcurrentDictionary<string, (int Count, DateTime Until)>) typeof(GamerFarm.Web.WebHost).GetField("_failures", Inst)!.GetValue(web)!;
		var sessions = (System.Collections.Concurrent.ConcurrentDictionary<string, DateTime>) typeof(GamerFarm.Web.WebHost).GetField("_sessions", Inst)!.GetValue(web)!;
		bool Guess(string from, string password) {
			var ctx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
			ctx.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(from);

			return (bool) tryLogin.Invoke(web, [ctx, password, null, null, null])!;
		}

		Parallel.For(0, 60, _ => Guess("127.0.0.1", "wrong"));
		Check("sign-in burst: 60 wrong passwords at once from one address - only 5 were tried", failures.TryGetValue("127.0.0.1", out var one) && (one.Count == 5), $"{one.Count}");
		Check("sign-in burst: ...and the right one waits out the lockout like any other", !Guess("127.0.0.1", Right) && sessions.IsEmpty);
		web.ClearLockouts();
		Check("sign-in burst: unlocked, the right one signs in", Guess("127.0.0.1", Right) && (sessions.Count == 1) && !failures.ContainsKey("127.0.0.1"));

		Parallel.For(0, 60, i => Guess($"203.0.113.{i + 1}", "wrong"));
		int tried = failures.Keys.Count(static k => k.StartsWith("203.0.113.", StringComparison.Ordinal));
		Check("internet brake: 60 wrong passwords at once from 60 addresses - no more than 10 were tried", (tried > 0) && (tried <= 10), $"{tried}");
		Check("internet brake: ...and it's on", !Guess("203.0.113.200", Right));
		web.ClearLockouts();

		// The code step: its try is counted before the code is compared, as a password's is.
		string src = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Web", "WebHost.cs"));
		int code = src.IndexOf("app.MapPost(\"/api/login/code\"", StringComparison.Ordinal);
		Check("sign-in code: its place in the lockout and brake is taken before the code is compared",
			(code > 0) && (src.IndexOf("Reserve(ip, thisPc, !thisPc && IsInternet(ip), device)", code, StringComparison.Ordinal) is > 0 and int reserved)
			&& (reserved < src.IndexOf("CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(typed.PadRight(6))", code, StringComparison.Ordinal)));

		// A password change while sign-ins with the old one are half way: none of them keeps a session.
		MethodInfo keyOf = typeof(GamerFarm.Web.WebHost).GetMethod("KeyOf", BindingFlags.NonPublic | BindingFlags.Static)!;
		MethodInfo newSession = typeof(GamerFarm.Web.WebHost).GetMethod("NewSession", Inst)!;
		web.SignOutAll();
		mgr.Global.WebPassword = "burst-second-password-5678";
		string? stale = (string?) newSession.Invoke(web, [new Microsoft.AspNetCore.Http.DefaultHttpContext(), keyOf.Invoke(null, [Right])]);
		Check("password change: a sign-in checked against the old password gets no session", (stale == null) && sessions.IsEmpty, $"{sessions.Count}");
		Check("password change: ...one checked against the new one does",
			newSession.Invoke(web, [new Microsoft.AspNetCore.Http.DefaultHttpContext(), keyOf.Invoke(null, ["burst-second-password-5678"])]) is string && (sessions.Count == 1));

		mgr.Global.WebPassword = Right;
		web.SignOutAll();
		web.ClearLockouts();
		int survivors = 0;
		for (int round = 0; round < 20; round++) {
			mgr.Global.WebPassword = Right;
			web.ClearLockouts();
			Task logins = Task.Run(() => Parallel.For(0, 8, i => Guess($"127.0.0.{i + 2}", Right)));
			Task change = Task.Run(() => {
				Thread.SpinWait(2000 * round);
				mgr.Global.WebPassword = "burst-changed-" + round.ToString(System.Globalization.CultureInfo.InvariantCulture);
				web.SignOutAll();
			});
			await Task.WhenAll(logins, change);
			survivors += sessions.Count;
			web.SignOutAll();
		}
		Check("password change: sign-ins with the old password racing the change - not one session outlives it", survivors == 0, $"{survivors}");
	} finally {
		currentWeb.SetValue(null, realWeb);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;

		try {
			Directory.Delete(tmpRoot, true);
		} catch (IOException) {
			// a temp folder - left for the OS
		}
	}
}

// ── races: a restore's files aren't saved over while it puts them back, and the accounts always start again ──────
internal static async Task Block100Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-restorehold-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		GamerFarm.Config.ConfigStore.SaveBot("held", new GamerFarm.Config.BotConfig { Notes = "restored" });
		TaskCompletionSource begun = new(TaskCreationOptions.RunContinuationsAsynchronously), done = new(TaskCreationOptions.RunContinuationsAsynchronously);
		bool restorerSaves = false;
		Task restore = Task.Run(async () => {
			using (GamerFarm.Config.ConfigStore.BeginRestore()) {
				restorerSaves = GamerFarm.Config.ConfigStore.SaveBot("held", new GamerFarm.Config.BotConfig { Notes = "restored" });
				begun.SetResult();
				await done.Task;
			}
		});
		await begun.Task;
		bool[] others = new bool[16];
		Parallel.For(0, others.Length, i => others[i] = GamerFarm.Config.ConfigStore.SaveBot("held", new GamerFarm.Config.BotConfig { Notes = "old" })
			|| GamerFarm.Config.ConfigStore.SaveGlobal(new GamerFarm.Config.GlobalConfig()));
		Check("restore: while it writes, every other save is refused and the restored file stays",
			restorerSaves && others.All(static o => !o) && (GamerFarm.Config.ConfigStore.LoadBot("held")?.Notes == "restored"));
		done.SetResult();
		await restore;
		Check("restore: once it's done, saves work again", GamerFarm.Config.ConfigStore.SaveBot("held", new GamerFarm.Config.BotConfig { Notes = "after" })
			&& (GamerFarm.Config.ConfigStore.LoadBot("held")?.Notes == "after"));

		string bk = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "Backup.cs")).Replace("\r\n", "\n");
		int restoreAt = bk.IndexOf("public static async Task<string> RestoreAsync(", StringComparison.Ordinal);
		int beginAt = bk.IndexOf("using (ConfigStore.BeginRestore()) {", restoreAt, StringComparison.Ordinal);
		Check("restore: the files are written, read again and the accounts rebuilt inside the hold",
			(beginAt > 0) && (bk.IndexOf("written = WriteFiles(bytes);", restoreAt, StringComparison.Ordinal) > beginAt)
			&& (bk.IndexOf("await mgr.ReplaceAllFromDiskAsync().ConfigureAwait(false);\n\t\t\t\t\treplaced = true;", restoreAt, StringComparison.Ordinal) > beginAt));
		Check("restore: the accounts start again whatever happened (in a finally), after a failed one reads the files again",
			bk.Contains("} finally {\n\t\t\t\t// Whatever happened, the accounts come back", StringComparison.Ordinal)
			&& bk.Contains("if (wrote && !replaced) {", StringComparison.Ordinal) && bk.Contains("\t\t\t\t_ = mgr.StartAllAsync();\n\t\t\t}", StringComparison.Ordinal));
		Check("restore: History is read again after the files are written", bk.IndexOf("History.Reload();", restoreAt, StringComparison.Ordinal) > bk.IndexOf("written = WriteFiles(bytes);", restoreAt, StringComparison.Ordinal));

		// Two backups into the folder at once: each its own temporary file.
		string[] paths = new string[6];
		Exception? backupFailed = null;
		Parallel.For(0, paths.Length, i => {
			try {
				paths[i] = GamerFarm.Core.Backup.WriteToFolder("-race");
			} catch (Exception e) {
				backupFailed = e;
			}
		});
		bool allLanded = (backupFailed == null) && paths.All(File.Exists) && (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() == paths.Length)
			&& !Directory.GetFiles(GamerFarm.Core.Backup.Folder, "*.tmp").Any();
		Check("backup: six written at once all land, each under its own name, none trips over another's temporary file", allLanded,
			allLanded ? "" : backupFailed?.ToString() ?? $"returned {string.Join(", ", paths.Select(static p => Path.GetFileName(p ?? "(null)")))}; in the folder {string.Join(", ", Directory.GetFiles(GamerFarm.Core.Backup.Folder).Select(Path.GetFileName))}");
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		try {
			Directory.Delete(tmpRoot, true);
		} catch (IOException) {
			// a temp folder - left for the OS
		}
	}
}

// ── races: the live global settings - plugin switches, 'reload', 'set', the catalogue ──
internal static void Block101() {
	string host = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Web", "WebHost.cs")).Replace("\r\n", "\n");
	string cmds = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Commands.cs")).Replace("\r\n", "\n");
	string catalog = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "GameCatalog.cs")).Replace("\r\n", "\n");
	Check("plugins: two switches at once - the list is copied, changed and put back under the settings lock",
		host.Contains("lock (GlobalSaveGate) {\n\t\t\t\tList<string> off = [.. Live.Global.DisabledPlugins];", StringComparison.Ordinal)
		&& host.Contains("private static Lock GlobalSaveGate => ConfigStore.GlobalEditGate;", StringComparison.Ordinal));
	Check("reload: the settings are read and swapped under the same lock as a dashboard save",
		cmds.Contains("lock (ConfigStore.GlobalEditGate) {\n\t\t\tpasswordBefore = mgr.Global.WebPassword;\n\t\t\tGlobalConfig loaded = ConfigStore.LoadGlobal();", StringComparison.Ordinal)
		&& host.Contains("lock (GlobalSaveGate) {\n\t\t\t\t\tsave = SaveFromPage(_mgr.Global, sent, JsonOptionsOf(ctx));", StringComparison.Ordinal));
	Check("set: a global setting is changed and saved under that lock too",
		cmds.Contains("lock (ConfigStore.GlobalEditGate) {\n\t\t\tpasswordBefore = mgr.Global.WebPassword;\n\t\t\tstring? failure = Settings.Apply(mgr.Global,", StringComparison.Ordinal));
	Check("game catalogue: the way-out save and a lookup's save take turns, the copy taken inside",
		catalog.Contains("await SaveGate.WaitAsync().ConfigureAwait(false);\n\n\t\ttry {\n\t\t\tif (_journal is not { } journal) {", StringComparison.Ordinal)
		&& catalog.Contains("lock (Cache) {\n\t\t\t\tsnapshot = new Dictionary<uint, Entry>(Cache);\n\t\t\t}\n\n\t\t\t_journal = journal = CacheJournal.Follow(", StringComparison.Ordinal));
}

// ── closing stops an update: every way out raises "closing" first, and the updater reads it ──────────────────────────
internal static async Task Block102Async() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	string Src(string rel) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", rel)).Replace("\r\n", "\n");
	FieldInfo exitFlag = typeof(Commands).GetField("_exitRequested", S)!;
	Action? handlerBefore = Commands.ExitHandler;
	bool flagSeenByHandler = false;
	int handled = 0;

	try {
		exitFlag.SetValue(null, false);
		Commands.ExitHandler = () => {
			flagSeenByHandler = Commands.ExitRequested;
			handled++;
		};
		Commands.RequestExit();
		Check("exit: the 'closing' flag is up BEFORE the host is told to cancel", flagSeenByHandler && Commands.ExitRequested && (handled == 1));
		Commands.RequestExit();
		Check("exit: asking twice is harmless", Commands.ExitRequested && (handled == 2));

		// The update's last step refuses once closing: no swap started, so nothing installs and restarts after the quit.
		bool started = false;
		bool handed = (bool) typeof(GamerFarm.Core.SelfUpdate).GetMethod("HandOver", S)!.Invoke(null, ["v99.0.0", (Action) (() => started = true)])!;
		Check("update: the handover to the swap script is refused while closing", !handed && !started);

		// Signing out one by one stops at once rather than counting down for ten seconds and more.
		bool quietBefore = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		var sw = System.Diagnostics.Stopwatch.StartNew();
		await (Task) typeof(GamerFarm.Core.SelfUpdate).GetMethod("SignOutOneByOneAsync", S)!.Invoke(null, ["v99.0.0", new List<GamerFarm.Core.Bot>(), CancellationToken.None])!;
		GamerFarm.Log.Suppressed = quietBefore;
		Check("update: the sign-out countdown stops as soon as the app is closing", sw.Elapsed < TimeSpan.FromSeconds(2), $"{sw.Elapsed.TotalSeconds:0.0}s");

		// Closing is never "all clear" for an install by itself (the manager isn't even looked at).
		var quiet = ((bool Quiet, string Why)) typeof(GamerFarm.Core.UpdateCheck).GetMethod("Quiet", S)!.Invoke(null, [null, null])!;
		Check("update: a closing app is never a quiet moment to install", !quiet.Quiet && (quiet.Why == "gamer.farm is closing"), quiet.Why);

		// No update timer is started once closing, and Stop takes one away.
		FieldInfo timerField = typeof(GamerFarm.Core.UpdateCheck).GetField("_timer", S)!;
		GamerFarm.Core.UpdateCheck.Start(null!);
		Check("update: no update timer is started once closing", timerField.GetValue(null) == null);
		exitFlag.SetValue(null, false);
		GamerFarm.Core.UpdateCheck.Start(null!);
		bool made = timerField.GetValue(null) != null;
		GamerFarm.Core.UpdateCheck.Stop();
		Check("update: Stop disposes the update timer at shutdown", made && (timerField.GetValue(null) == null));
	} finally {
		Commands.ExitHandler = handlerBefore;
		exitFlag.SetValue(null, false);
		typeof(GamerFarm.Core.UpdateCheck).GetField("_timer", S)!.SetValue(null, null);
	}

	string prog = Src("Program.cs");
	Check("exit: tray, Ctrl+C, SIGTERM, ProcessExit, the window and 'all finished' all go through Quit",
		prog.Contains("\tctx.Cancel = true;\n\tQuit();", StringComparison.Ordinal) && prog.Contains("\te.Cancel = true;\n\tQuit();", StringComparison.Ordinal)
		&& prog.Contains("AppDomain.CurrentDomain.ProcessExit += (_, _) => Quit();", StringComparison.Ordinal)
		&& prog.Contains("new MainWindow(manager, () => web?.Url ?? \"\", Quit);", StringComparison.Ordinal)
		&& prog.Contains("() => _ = mgr.StopAllAsync(),\n\t\tQuit)", StringComparison.Ordinal)
		&& prog.Contains("closing down as configured\");\n\t\t\tQuit();", StringComparison.Ordinal)
		&& prog.Contains("static void Quit() => Commands.RequestExit();", StringComparison.Ordinal));
	Check("exit: nothing cancels the shutdown token without the flag (Register), and only ExitHandler cancels it directly",
		prog.Contains("shutdown.Token.Register(static () => Commands.RequestExit());", StringComparison.Ordinal)
		&& (System.Text.RegularExpressions.Regex.Matches(prog, @"shutdown\.Cancel(Async)?\(").Count == 1));
	Check("exit: the update timer is stopped on the way out", prog.Contains("Log.Info(\"shutting down...\");\nGamerFarm.Core.RunState.End();   // closed, not crashed - the next start says nothing unless the system stopped it\n\n// No more update looks, reminders or installs by itself from here - the timer is gone, not just ignored.\nGamerFarm.Core.UpdateCheck.Stop();", StringComparison.Ordinal));
	Check("exit: closed while accounts start, the timers, the port forward and the browser tab aren't started",
		prog.Contains("if (!shutdown.IsCancellationRequested) {\n\t// Once-a-day", StringComparison.Ordinal) && prog.Contains("!GamerFarm.Core.SelfUpdate.OnTrial && !shutdown.IsCancellationRequested) {", StringComparison.Ordinal));
}

// ── the way out waits (a little) for replies on their way - "/exit confirm" gets its answer ─────────────────────────
internal static async Task Block103Async() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	Type notifier = typeof(GamerFarm.Core.Notifier);
	var tgLane = (GamerFarm.Core.CommandLane) notifier.GetField("TelegramLane", S)!.GetValue(null)!;
	var dcLane = (GamerFarm.Core.CommandLane) notifier.GetField("DiscordLane", S)!.GetValue(null)!;
	Func<TimeSpan, Task<bool>> settle = within => (Task<bool>) notifier.GetMethod("SettleAsync", S)!.Invoke(null, [within])!;

	// A reply on its way (the exit command's own): the way out waits for it, and goes the moment it's sent.
	var replying = tgLane.Take();
	Task stopping = GamerFarm.Core.Notifier.StopAsync();
	await Task.Delay(400);
	bool heldBack = !stopping.IsCompleted;
	var sw = System.Diagnostics.Stopwatch.StartNew();
	replying.Done();
	await stopping.WaitAsync(TimeSpan.FromSeconds(3));
	Check("notifications: closing waits for a command's reply still being sent", heldBack && (sw.Elapsed < TimeSpan.FromSeconds(1)), $"{sw.ElapsedMilliseconds}ms after the reply");

	// One that never finishes (a long '/start all') holds it up for a few seconds at most.
	var stuck = dcLane.Take();
	bool settled = await settle(TimeSpan.FromMilliseconds(200));
	stuck.Done();
	Check("notifications: a command that goes on doesn't hold closing up for ever", !settled && await settle(TimeSpan.FromSeconds(1)));

	// A batch taken off the queue counts too, until it has gone.
	FieldInfo sending = notifier.GetField("_sending", S)!;
	sending.SetValue(null, 1);
	bool waitsForBatch = !await settle(TimeSpan.FromMilliseconds(150));
	sending.SetValue(null, 0);
	Check("notifications: closing waits for a batch that is mid-send", waitsForBatch && await settle(TimeSpan.FromSeconds(1)));

	string nt = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "Notifier.cs")).Replace("\r\n", "\n");
	Check("notifications: the cancel comes after the wait, and every flush is counted", nt.Contains("await SettleAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);\n\n\t\t_stop?.Cancel();", StringComparison.Ordinal)
		&& nt.Contains("Interlocked.Increment(ref _sending);\n\n\t\ttry {\n\t\t\tawait SendBatchAsync(ct)", StringComparison.Ordinal));
}

// ── chat commands run in the order they were sent - a slow one doesn't hold the rest up ────────────────────────────
internal static async Task Block104Async() {
	List<string> order = [];
	void Did(string what) { lock (order) { order.Add(what); } }

	// "/pause kylro" (a moment's work) then "/resume kylro" (instant): resume can't overtake pause.
	var lane = new GamerFarm.Core.CommandLane(TimeSpan.FromSeconds(3));
	var pause = lane.Take();
	var resume = lane.Take();
	Task tResume = Task.Run(async () => { await resume.WaitTurnAsync(); Did("resume"); resume.Done(); });
	Task tPause = Task.Run(async () => { await pause.WaitTurnAsync(); await Task.Delay(300); Did("pause"); pause.Done(); });
	bool twoPending = lane.Pending == 2;
	await Task.WhenAll(tPause, tResume).WaitAsync(TimeSpan.FromSeconds(5));
	Check("chat: two commands run in the order sent, whichever thread gets going first", string.Join(",", order) == "pause,resume" && twoPending && (lane.Pending == 0), string.Join(",", order));

	// '/start all' (minutes) then '/stop all': the stop goes after a short wait, not after the start finishes.
	order.Clear();
	var quick = new GamerFarm.Core.CommandLane(TimeSpan.FromMilliseconds(300));
	TaskCompletionSource startAllMayEnd = new();
	Task tStart = quick.RunAsync(async () => { await startAllMayEnd.Task; Did("start all"); });
	var sw = System.Diagnostics.Stopwatch.StartNew();
	await quick.RunAsync(() => { Did("stop all"); return Task.CompletedTask; }).WaitAsync(TimeSpan.FromSeconds(3));
	TimeSpan stopAfter = sw.Elapsed;
	startAllMayEnd.SetResult();
	await tStart;
	Check("chat: a long command lets the next one go after a few seconds", (string.Join(",", order) == "stop all,start all") && (stopAfter < TimeSpan.FromSeconds(2)), $"{stopAfter.TotalMilliseconds:0}ms");

	// One turned away without running (not the owner) doesn't let the one after it jump the one before it.
	order.Clear();
	var third = new GamerFarm.Core.CommandLane(TimeSpan.FromSeconds(3));
	var a = third.Take();
	var refused = third.Take();
	var c = third.Take();
	refused.Done();
	Task tC = Task.Run(async () => { await c.WaitTurnAsync(); Did("c"); c.Done(); });
	await Task.Delay(150);
	Did("a");
	a.Done();
	await tC.WaitAsync(TimeSpan.FromSeconds(3));
	Check("chat: a command turned away keeps the rest in order", string.Join(",", order) == "a,c", string.Join(",", order));

	string tg = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "TelegramCommands.cs")).Replace("\r\n", "\n");
	string dc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "DiscordBot.cs")).Replace("\r\n", "\n");
	Check("chat: Telegram takes each command's place as it's read, and /console is toggled in turn",
		tg.Contains("CommandLane.Slot slot = TelegramLane.Take();\n\n\t\t\t\t\t\t_ = Task.Run(async () => {\n\t\t\t\t\t\t\ttry {\n\t\t\t\t\t\t\t\tawait slot.WaitTurnAsync()", StringComparison.Ordinal)
		&& tg.Contains("private static volatile bool _consoleMode;", StringComparison.Ordinal));
	Check("chat: Discord says 'thinking' at once, then runs the command in its turn",
		dc.Contains("CommandLane.Slot slot = DiscordLane.Take();\n\t\t\t\t_ = Task.Run(() => OnDiscordInteractionAsync(copy, slot, ct)", StringComparison.Ordinal)
		&& (dc.IndexOf("new { type = 5, data = new { flags } }", StringComparison.Ordinal) < dc.IndexOf("await slot.WaitTurnAsync()", StringComparison.Ordinal))
		&& dc.Contains("} finally {\n\t\t\t// Answered, turned away, or failed: the next command may go", StringComparison.Ordinal));
}

// ── the log file: switching file logging while lines are written never throws into the caller ─────────────────────
internal static async Task Block105Async() {
	string logRoot = Path.Combine(Path.GetTempPath(), "nf-lograce-" + Guid.NewGuid().ToString("N")[..8]);
	Directory.CreateDirectory(logRoot);
	string? folderBefore = GamerFarm.Log.Folder;
	bool debugBefore = GamerFarm.Log.DebugEnabled;
	bool suppressedBefore = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	int thrown = 0;
	string firstThrow = "";
	using CancellationTokenSource enough = new(TimeSpan.FromSeconds(1.5));

	Task[] writers = [.. Enumerable.Range(0, 4).Select(w => Task.Run(() => {
		while (!enough.IsCancellationRequested) {
			try {
				GamerFarm.Log.Debug($"log race {w}");
				GamerFarm.Log.StackToFile(new InvalidOperationException("log race"));
			} catch (Exception e) {
				if (Interlocked.Increment(ref thrown) == 1) {
					firstThrow = e.GetType().Name;
				}
			}
		}
	}))];

	Task toggler = Task.Run(() => {
		bool on = false;

		while (!enough.IsCancellationRequested) {
			GamerFarm.Log.Configure(on = !on, true, logRoot);
		}
	});

	await Task.WhenAll([.. writers, toggler]);
	GamerFarm.Log.Configure(folderBefore != null, debugBefore, folderBefore != null ? Path.GetDirectoryName(folderBefore)! : logRoot);
	GamerFarm.Log.Suppressed = suppressedBefore;
	Check("log: file logging switched on and off under four writers - no line throws into the caller", thrown == 0, $"{thrown} thrown, first {firstThrow}");

	try {
		Directory.Delete(logRoot, true);
	} catch (IOException) {
		// the temp folder has it
	}

	string lg = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Log.cs")).Replace("\r\n", "\n");
	Check("log: today's file is read once into a local, and Configure changes it under the lock",
		lg.Contains("string? dir = _logDir;\n\n\t\tif (dir == null) {\n\t\t\treturn null;\n\t\t}\n\n\t\tDateTime today = DateTime.Now.Date;\n\t\tDayFile? known = _today;", StringComparison.Ordinal)
		&& lg.Contains("lock (FileLock) {\n\t\t\t\t_logDir = null;", StringComparison.Ordinal));
}

// ── the console board: backfill under the lock, the question on its own line, the start lines before it ────────────
internal static void Block106() {
	string root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string lc = File.ReadAllText(Path.Combine(root, "Windows", "LiveConsole.cs")).Replace("\r\n", "\n");
	string prog = File.ReadAllText(Path.Combine(root, "Program.cs")).Replace("\r\n", "\n");
	Check("board: the lines it starts with are added under the lock the live lines take, in order",
		lc.Contains("lock (_recent) {\n\t\t\tHashSet<long> have = [.. _recent.Select(static e => e.Seq)];", StringComparison.Ordinal)
		&& lc.Contains("_recent.Sort(static (a, b) => a.Seq.CompareTo(b.Seq));", StringComparison.Ordinal));
	Check("board: a waiting question is painted on its own line above the input, and repaints when it changes",
		lc.Contains("Prompt.Question? asked = Prompt.Current;", StringComparison.Ordinal) && lc.Contains("Prompt.Changed += Repaint;", StringComparison.Ordinal)
		&& lc.Contains("Prompt.Changed -= Repaint;", StringComparison.Ordinal));
	int readyAt = prog.IndexOf("\tReady(web?.Url, manager.All.Count);\n\n\tif (manager.All.Count == 0) {\n\t\tFirstRunHint(web?.Url);\n\t}\n\n\tboard = new LiveConsole(manager);\n\tboard.Start();", StringComparison.Ordinal);
	Check("board: the 'where everything is' block and the first-run hint are written before the board starts painting", readyAt > 0);
}

// ── a question: asked on the board or the console, answered only as itself ─────────────────────────────────────────
internal static async Task Block107Async() {
	bool suppressedBefore = GamerFarm.Log.Suppressed;
	TextWriter outBefore = Console.Out;
	StringWriter screen = new();
	// Said once the console is back - Check writes to it, and it's swapped for a stand-in screen below.
	List<(string Name, bool Ok, string Detail)> results = [];
	void Note(string name, bool ok, string detail = "") => results.Add((name, ok, detail));
	List<string?> seen = [];
	void Changed() { lock (seen) { seen.Add(Prompt.Current?.Text); } }
	Prompt.Changed += Changed;

	try {
		// The board owns the screen: the question goes to it, not straight onto the console where it's painted over.
		GamerFarm.Log.Suppressed = true;
		Console.SetOut(screen);
		Task<string> first = Prompt.LineAsync("[race] Steam Guard code (mobile app)", "race");
		await Task.Delay(100);
		Prompt.Question? q1 = Prompt.Current;
		Note("prompt: the board hears the question go up, and nothing is written under it", (q1?.Text == "[race] Steam Guard code (mobile app)")
			&& seen.Contains(q1!.Text) && !screen.ToString().Contains("Steam Guard", StringComparison.Ordinal), screen.ToString());

		// Answered from the dashboard; the line typed for it in the window arrives just after, when the next is up.
		Prompt.Answer("AB12C");
		string got1 = await first.WaitAsync(TimeSpan.FromSeconds(2));
		Task<string> second = Prompt.SecretAsync("[race] Steam password", "race2");
		await Task.Delay(100);
		bool staleTaken = Prompt.Answer(q1!, "AB12C");
		Prompt.Question? q2 = Prompt.Current;
		Note("prompt: a line typed for an answered question doesn't answer the next one", (got1 == "AB12C") && !staleTaken && !second.IsCompleted && (q2?.Secret == true));
		Prompt.Answer(q2!, "hunter2");
		Note("prompt: the next question gets its own answer", await second.WaitAsync(TimeSpan.FromSeconds(2)) == "hunter2");
		await Task.Delay(50);
		Note("prompt: the board hears it come down", (Prompt.Current == null) && (seen.LastOrDefault() == null));

		// Nothing else owns the screen (Linux, --no-gui with no board): straight onto the console, as before.
		GamerFarm.Log.Suppressed = false;
		Task<string> plain = Prompt.LineAsync("[race] plain question", "race3");
		await Task.Delay(100);
		Prompt.Answer("x");
		await plain.WaitAsync(TimeSpan.FromSeconds(2));
		Note("prompt: with no board or window the question is written to the console", screen.ToString().Contains("[race] plain question: ", StringComparison.Ordinal));
	} finally {
		Console.SetOut(outBefore);
		GamerFarm.Log.Suppressed = suppressedBefore;
		Prompt.Changed -= Changed;
	}

	foreach ((string name, bool ok, string detail) in results) {
		Check(name, ok, detail);
	}

	string root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string mw = File.ReadAllText(Path.Combine(root, "Windows", "MainWindow.cs")).Replace("\r\n", "\n");
	string prog = File.ReadAllText(Path.Combine(root, "Program.cs")).Replace("\r\n", "\n");
	Check("prompt: the window and the console answer the question they read, not 'whatever is up now'",
		mw.Contains("Prompt.Question? question) = _question.Enter(Prompt.Current);", StringComparison.Ordinal) && mw.Contains("Prompt.Answer(question, line);", StringComparison.Ordinal)
		&& prog.Contains("Prompt.Answer(question, line);", StringComparison.Ordinal) && !mw.Contains("Prompt.Answer(line)", StringComparison.Ordinal));
}

// ── the tray: no icon means the window shows, whichever of the two threads gets there first ────────────────────────
internal static void Block108() {
	string root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string prog = File.ReadAllText(Path.Combine(root, "Program.cs")).Replace("\r\n", "\n");
	string tray = File.ReadAllText(Path.Combine(root, "Windows", "TrayIcon.cs")).Replace("\r\n", "\n");
	string mw = File.ReadAllText(Path.Combine(root, "Windows", "MainWindow.cs")).Replace("\r\n", "\n");
	Check("tray: only the tray thread says whether there's an icon", !prog.Contains("Commands.TrayPresent", StringComparison.Ordinal));
	Check("tray: no icon (or no tray thread) says so, fences, then asks for the window",
		tray.Contains("Commands.TrayPresent = false;\n\t\tUnavailable = true;\n\t\tInterlocked.MemoryBarrier();\n\t\tCommands.Window?.ShowIfReady();", StringComparison.Ordinal)
		&& (System.Text.RegularExpressions.Regex.Matches(tray, @"\bNoIcon\(\);").Count == 3));
	Check("tray: the window says it's ready, fences, then shows itself if there's no icon",
		mw.Contains("_ready = true;\n\t\tInterlocked.MemoryBarrier();\n\n\t\tif (_showOnCreate || TrayIcon.Unavailable) {", StringComparison.Ordinal));
}

// ── languages: two quick changes end on the last one picked ─────────────────────────────────────────────────────────
internal static async Task Block109Async() {
	string webDir = Path.Combine(AppContext.BaseDirectory, "wwwroot");
	string langDir = Path.Combine(webDir, "lang");
	bool madeWeb = !Directory.Exists(webDir), madeLang = !Directory.Exists(langDir);
	string de = Path.Combine(langDir, "de.json"), fr = Path.Combine(langDir, "fr.json");
	bool hadDe = File.Exists(de), hadFr = File.Exists(fr);
	string? langBefore = GamerFarm.Config.Live.Global.Language;

	if (!hadDe && !hadFr) {
		Directory.CreateDirectory(langDir);
		// German slow to read (a big pack), French quick - so the German load is still going when French is picked.
		System.Text.StringBuilder big = new("{\"ui\":{\"loc race check\":\"DE\"");
		for (int i = 0; i < 300_000; i++) {
			big.Append(",\"filler ").Append(i).Append("\":\"x\"");
		}
		File.WriteAllText(de, big.Append("}}").ToString());
		File.WriteAllText(fr, "{\"ui\":{\"loc race check\":\"FR\"}}");
		int wrong = 0;

		try {
			for (int round = 0; round < 5; round++) {
				GamerFarm.Config.Live.Global.Language = "en";
				GamerFarm.Core.Loc.T("loc race check");
				GamerFarm.Config.Live.Global.Language = "de";
				Task german = Task.Run(() => GamerFarm.Core.Loc.T("loc race check"));
				await Task.Delay(15);
				GamerFarm.Config.Live.Global.Language = "fr";
				Task french = Task.Run(() => GamerFarm.Core.Loc.T("loc race check"));
				await Task.WhenAll(german, french);

				if (GamerFarm.Core.Loc.T("loc race check") != "FR") {
					wrong++;
				}
			}

			Check("language: German then French in quick succession ends in French, every time", wrong == 0, $"{wrong} of 5 rounds ended in the wrong language");
		} finally {
			GamerFarm.Config.Live.Global.Language = langBefore;
			File.Delete(de);
			File.Delete(fr);

			if (madeWeb) {
				Directory.Delete(webDir, true);
			} else if (madeLang) {
				Directory.Delete(langDir, true);
			}

			GamerFarm.Core.Loc.T("loc race check");
		}
	} else {
		Check("language: (skipped - real packs in the test folder)", true);
	}
}

// ── the rest: skip file, held-back update failure, "open from anywhere" pokes, the bedtime queue, the mini row ──────
internal static async Task Block110Async() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	string root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");

	// 'update skip' from several places at once: what's remembered is what's in the file.
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmp = Path.Combine(Path.GetTempPath(), "nf-skip-" + Guid.NewGuid().ToString("N")[..8]);
	Directory.CreateDirectory(Path.Combine(tmp, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmp);
	FieldInfo skipRead = typeof(GamerFarm.Core.UpdateCheck).GetField("_skipRead", S)!;
	FieldInfo skipped = typeof(GamerFarm.Core.UpdateCheck).GetField("_skipped", S)!;
	object? skipBefore = skipped.GetValue(null);
	object? readBefore = skipRead.GetValue(null);
	int mismatched = 0;

	try {
		string file = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "update-skip.txt");

		for (int round = 0; round < 40; round++) {
			Directory.CreateDirectory(Path.GetDirectoryName(file)!);
			File.WriteAllText(file, "1.0.0");
			skipRead.SetValue(null, false);
			Task[] all = [.. Enumerable.Range(0, 6).Select(i => Task.Run(() => {
				if ((i % 2) == 0) {
					_ = GamerFarm.Core.UpdateCheck.Skipped;
				} else {
					GamerFarm.Core.UpdateCheck.Skipped = $"1.{round}.{i}";
				}
			}))];
			await Task.WhenAll(all);

			if (GamerFarm.Core.UpdateCheck.Skipped != File.ReadAllText(file).Trim()) {
				mismatched++;
			}
		}
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		skipped.SetValue(null, skipBefore);
		skipRead.SetValue(null, readBefore);

		try {
			Directory.Delete(tmp, true);
		} catch (IOException) {
			// the temp folder has it
		}
	}

	Check("update skip: read and written from several threads, the skipped version is the one in the file", mismatched == 0, $"{mismatched} of 40 differed");

	// An update failure said just as Telegram and Discord start listening is sent, never kept back for ever.
	Type su = typeof(GamerFarm.Core.SelfUpdate);
	FieldInfo ready = su.GetField("_notifierReady", S)!, held = su.GetField("_heldBack", S)!;
	MethodInfo fail = su.GetMethod("Fail", S)!;
	object? readyBefore = ready.GetValue(null);
	bool suppressedBefore = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	int lost = 0;

	try {
		for (int round = 0; round < 300; round++) {
			ready.SetValue(null, false);
			held.SetValue(null, null);
			using Barrier go = new(2);
			Task a = Task.Run(() => { go.SignalAndWait(); fail.Invoke(null, [new GamerFarm.Core.Said("race test failure")]); });
			Task b = Task.Run(() => { go.SignalAndWait(); GamerFarm.Core.SelfUpdate.NotifierReady(); });
			await Task.WhenAll(a, b);

			if (held.GetValue(null) != null) {
				lost++;
			}
		}
	} finally {
		ready.SetValue(null, readyBefore);
		held.SetValue(null, null);
		su.GetProperty("LastFailure", S)!.SetValue(null, null);
		GamerFarm.Log.Suppressed = suppressedBefore;
	}

	Check("update: a failure landing as the notifier starts is never left held back", lost == 0, $"{lost} of 300 left behind");

	// A poke while a look is running is remembered, so that look goes round again with the new settings.
	Type ra = typeof(GamerFarm.Core.RemoteAccess);
	FieldInfo busy = ra.GetField("_busy", S)!, again = ra.GetField("_again", S)!;
	object? busyBefore = busy.GetValue(null);
	busy.SetValue(null, 1);
	again.SetValue(null, 0);
	GamerFarm.Core.RemoteAccess.Poke();
	bool remembered = (int) again.GetValue(null)! == 1;
	busy.SetValue(null, busyBefore);
	again.SetValue(null, 0);
	string ras = File.ReadAllText(Path.Combine(root, "Core", "RemoteAccess.cs")).Replace("\r\n", "\n");
	Check("anywhere: a poke during a look is kept, and the look goes round again", remembered
		&& ras.Contains("if (Interlocked.Exchange(ref _again, 0) == 0) {\n\t\t\t\treturn;", StringComparison.Ordinal));

	string uc = File.ReadAllText(Path.Combine(root, "Core", "UpdateCheck.cs")).Replace("\r\n", "\n");
	Check("update: a queued install stays queued until its attempt is over, and starts once",
		uc.Contains("Interlocked.CompareExchange(ref _queuedInstalling, 1, 0) != 0", StringComparison.Ordinal)
		&& uc.Contains("} finally {\n\t\t\t\t// Only the version this was for: an 'update accept' for a newer one while it ran stays queued.\n\t\t\t\tInterlocked.CompareExchange(ref _queued, null, tag);", StringComparison.Ordinal)
		&& !uc.Contains("Queued = null;\n\t\tLog.Good(new Said(\"installing {0} - all clear", StringComparison.Ordinal));

	string mw = File.ReadAllText(Path.Combine(root, "Windows", "MainWindow.cs")).Replace("\r\n", "\n");
	Check("mini window: what an account plays is read once per row", mw.Contains("IReadOnlyList<uint> playing = bot.PlayingApps;", StringComparison.Ordinal)
		&& !mw.Contains("GameNames.Of(bot.PlayingApps[0])", StringComparison.Ordinal));
}

// ── a restore isn't undone by a timer save; keys pasted in the last moments are saved on the way out ────────────────
internal static void Block111() {
	string core = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core");
	Check("restore: history, lifetime totals and the key queue hold off while a restore writes its files",
		new[] { "History.cs", "Lifetime.cs", "KeyQueue.cs" }.All(f => File.ReadAllText(Path.Combine(core, f)).Contains("if (ConfigStore.RestoreWriting) {", StringComparison.Ordinal)));
	Check("shutdown: the key queue is saved with everything else", File.ReadAllText(Path.Combine(core, "BotManager.cs")).Contains("KeyQueue.Flush();", StringComparison.Ordinal));
	Check("restore: nothing is being restored now", !GamerFarm.Config.ConfigStore.RestoreWriting);
}

// ── Linux, Mac and Docker: one copy per folder, restarts on the same folder, names, env vars, proxies, updates ────────
internal static async Task Block112Async() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-platform-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	string root = GamerFarm.Config.ConfigStore.Root;
	string srcDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string Src(string rel) => File.ReadAllText(Path.Combine(srcDir, rel)).Replace("\r\n", "\n");

	try {
		// One copy per folder: a second claim (from another thread, as a mutex is the owning thread's own) is refused while
		// the first holds it, and goes through once it's let go. Off Windows that's a locked config/state/instance.lock.
		// On a thread of its own, never Task.Run(...).Result: a task waited on can be run inline on the waiting thread, and a
		// mutex taken there is the same thread's own - the second claim then went through and the check failed now and then.
		T OnItsOwnThread<T>(Func<T> work) {
			T result = default!;
			Thread t = new(() => result = work());
			t.Start();
			t.Join();

			return result;
		}

		IDisposable? first = GamerFarm.Core.AppInstance.TryClaim(root);
		IDisposable? second = OnItsOwnThread(() => GamerFarm.Core.AppInstance.TryClaim(root));
		Check("one copy per folder: a second copy on the same folder is refused", (first != null) && (second == null));
		Check("one copy per folder: off Windows the lock file says which process has it",
			OperatingSystem.IsWindows() || (GamerFarm.Core.AppInstance.HolderPid(root) == Environment.ProcessId));
		Check("one copy per folder: another folder isn't affected", OnItsOwnThread(() => {
			string other = Path.Combine(tmpRoot, "other");
			using IDisposable? claim = GamerFarm.Core.AppInstance.TryClaim(other);
			return claim != null;
		}));
		first?.Dispose();
		IDisposable? third = OnItsOwnThread(() => GamerFarm.Core.AppInstance.TryClaim(root));
		Check("one copy per folder: let go when the first one closes", third != null);
		// A mutex has to be let go by the thread that took it, so the one taken on the other thread is simply closed.
		third?.Dispose();
		Check("one copy per folder: the old per-session named mutex is gone from startup",
			Src("Program.cs").Contains("using IDisposable? singleInstance = AppInstance.TryClaim(ConfigStore.Root);", StringComparison.Ordinal)
			&& !Src("Program.cs").Contains("using Mutex singleInstance", StringComparison.Ordinal));

		// The restarted copy: --path made absolute, whatever the case of the flag; everything else as it was.
		var restartArgs = typeof(GamerFarm.Core.SelfUpdate).GetMethod("RestartArgs", S)!;
		List<string> Restart(string[] a, string r) => (List<string>) restartArgs.Invoke(null, [a, r])!;
		Check("restart: a relative --path comes back as the absolute folder",
			Restart(["--no-gui", "--path", "data"], "/home/me/gamer.farm (1)/data").SequenceEqual(["--no-gui", "--path", "/home/me/gamer.farm (1)/data"]));
		Check("restart: --PATH too, and nothing else is changed",
			Restart(["--PATH", @"..\data", "--minimized"], @"C:\farm\data").SequenceEqual(["--PATH", @"C:\farm\data", "--minimized"])
			&& Restart(["--no-web"], "/x").SequenceEqual(["--no-web"]) && Restart(["--path"], "/x").SequenceEqual(["--path"]));
		Check("restart: Windows gets the same absolute --path (quoted), Linux and a Mac each argument as it is",
			Src("Core/SelfUpdate.cs").Contains("RestartArgs([.. Environment.GetCommandLineArgs().Skip(1)], ConfigStore.Root).Select(QuoteArg)", StringComparison.Ordinal)
			&& Src("Core/SelfUpdate.cs").Contains("foreach (string arg in RestartArgs([.. Environment.GetCommandLineArgs().Skip(1)], ConfigStore.Root)) {\n\t\t\t\t\tswap.ArgumentList.Add(arg);", StringComparison.Ordinal));

		string swap = (string) typeof(GamerFarm.Core.SelfUpdate).GetField("UnixSwapScript", S)!.GetValue(null)!;
		string detached = (string) typeof(GamerFarm.Core.SelfUpdate).GetProperty("DetachedStart", S)!.GetValue(null)!;
		Check("swap script: no pattern matching on the folder (pgrep -f / pkill -f), the new copy known by its pid",
			!swap.Contains("pgrep", StringComparison.Ordinal) && !swap.Contains("pkill", StringComparison.Ordinal)
			&& swap.Contains("echo $! > \"$NF_WORK/started.pid\"", StringComparison.Ordinal) && swap.Contains("kill -0 \"$(cat \"$NF_WORK/started.pid\")\"", StringComparison.Ordinal));
		Check("swap script: files go in by copy-then-rename, never overwritten in place",
			!swap.Contains("cp -Rf", StringComparison.Ordinal) && swap.Contains("mv -f \"$NF_HERE/$f.nf-new\" \"$NF_HERE/$f\"", StringComparison.Ordinal));
		Check("swap script: another copy running from the folder stops it before anything is touched",
			swap.IndexOf("echo \"busy $other\"", StringComparison.Ordinal) is > 0 and int busyAt && busyAt < swap.IndexOf("install_from \"$NF_STAGED\"", StringComparison.Ordinal));
		Check("swap script: started with the options as its own arguments, in a session of its own",
			swap.Contains("nohup \"$NF_HERE/$prog\" \"$@\"", StringComparison.Ordinal) && !swap.Contains("$NF_ARGS", StringComparison.Ordinal)
			&& detached.Contains("setsid nohup /bin/sh \"$0\" \"$@\"", StringComparison.Ordinal) && detached.Contains("POSIX::setsid()", StringComparison.Ordinal));
		Check("update: the download folder is a fresh private one (mkdtemp), not a guessable name in /tmp",
			Src("Core/SelfUpdate.cs").Contains("work = Directory.CreateTempSubdirectory(UpdateWork).FullName;", StringComparison.Ordinal));
		Check("update: no other copy of gamer.farm is running from this test's folder", ((List<int>) typeof(GamerFarm.Core.SelfUpdate).GetMethod("OthersRunningHere", S)!.Invoke(null, [])!).Count == 0);

		// Names: one set of characters that can't be in one, on every system.
		Check("names: a : * ? \" < > | \\ / or a control character is refused on every system",
			new[] { "a:b", "why?", "st*r", "a\"b", "a<b", "a>b", "a|b", @"a\b", "a/b", "tab\there" }.All(static n => !GamerFarm.Config.ConfigStore.IsValidBotName(n)));
		Check("names: ordinary ones still pass", new[] { "main", "alt_2", "Old-Farm", "ünï" }.All(static n => GamerFarm.Config.ConfigStore.IsValidBotName(n)));

		// Environment variables: the public address and trusted proxies are applied and saved; a bad proxy list isn't.
		GamerFarm.Config.GlobalConfig g = new();
		Environment.SetEnvironmentVariable("GAMERFARM_PUBLIC_ADDRESS", " farm.example.com ");
		Environment.SetEnvironmentVariable("GAMERFARM_TRUSTED_PROXIES", "172.16.0.0/12, 10.0.0.5");
		GamerFarm.Core.Platform.ApplyEnvironment(g);
		Check("env: GAMERFARM_PUBLIC_ADDRESS sets the public address", g.WebPublicAddress == "farm.example.com", g.WebPublicAddress);
		Check("env: GAMERFARM_TRUSTED_PROXIES sets the trusted proxies", g.WebTrustedProxies == "172.16.0.0/12, 10.0.0.5", g.WebTrustedProxies);
		Check("env: and both are saved to the settings file", File.ReadAllText(GamerFarm.Config.ConfigStore.GlobalPath).Contains("farm.example.com", StringComparison.Ordinal)
			&& File.ReadAllText(GamerFarm.Config.ConfigStore.GlobalPath).Contains("172.16.0.0/12", StringComparison.Ordinal));
		GamerFarm.Config.GlobalConfig g2 = new();
		Environment.SetEnvironmentVariable("GAMERFARM_PUBLIC_ADDRESS", null);
		Environment.SetEnvironmentVariable("GAMERFARM_TRUSTED_PROXIES", "172.16.0.0/12, the-proxy");
		GamerFarm.Core.Platform.ApplyEnvironment(g2);
		Check("env: a proxy list with something unreadable in it is left out, not half-applied", g2.WebTrustedProxies == "" && g2.WebPublicAddress == "");
		Environment.SetEnvironmentVariable("GAMERFARM_TRUSTED_PROXIES", null);

		// Trusted proxies: addresses and ranges, host bits ignored, IPv4-mapped too; the setting refuses what it can't read.
		Check("proxies: a range with host bits set is the range", GamerFarm.Core.TrustedProxies.TryParse("172.18.0.1/16", out System.Net.IPNetwork n16) && n16.ToString() == "172.18.0.0/16", n16.ToString());
		Check("proxies: an address, a range, and an IPv4-mapped visitor all match",
			GamerFarm.Core.TrustedProxies.Contains("10.0.0.5 172.16.0.0/12", System.Net.IPAddress.Parse("172.20.3.4"))
			&& GamerFarm.Core.TrustedProxies.Contains("10.0.0.5;fd00::/8", System.Net.IPAddress.Parse("10.0.0.5"))
			&& GamerFarm.Core.TrustedProxies.Contains("172.16.0.0/12", System.Net.IPAddress.Parse("::ffff:172.17.0.1"))
			&& GamerFarm.Core.TrustedProxies.Contains("fd00::/8", System.Net.IPAddress.Parse("fd12::1")));
		Check("proxies: nothing listed trusts nothing; outside the range isn't trusted",
			!GamerFarm.Core.TrustedProxies.Contains("", System.Net.IPAddress.Parse("172.17.0.1"))
			&& !GamerFarm.Core.TrustedProxies.Contains("172.16.0.0/12", System.Net.IPAddress.Parse("192.168.1.1")));
		Check("proxies: an unreadable entry is named", GamerFarm.Core.TrustedProxies.Unreadable("172.16.0.0/12, bogus") == "bogus"
			&& GamerFarm.Core.TrustedProxies.Unreadable("1.2.3.4/33") == "1.2.3.4/33" && GamerFarm.Core.TrustedProxies.Unreadable("172.16.0.0/12 ::1") == null);
		GamerFarm.Config.SettingDef proxiesDef = GamerFarm.Config.Settings.FindGlobal("WebTrustedProxies")!;
		GamerFarm.Config.GlobalConfig g3 = new();
		Check("proxies: 'set WebTrustedProxies' refuses what isn't an address or range, and takes what is",
			(GamerFarm.Config.Settings.Apply(g3, proxiesDef, "not-an-ip") != null) && (g3.WebTrustedProxies == "")
			&& (GamerFarm.Config.Settings.Apply(g3, proxiesDef, "172.16.0.0/12") == null) && (g3.WebTrustedProxies == "172.16.0.0/12"));

		var whoFn = typeof(GamerFarm.Web.WebHost).GetMethod("WhoIsSigningIn", BindingFlags.NonPublic | BindingFlags.Static)!;
		(string Ip, bool ThisPc) Ask(string from, string? xff = null) {
			var ctx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
			ctx.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(from);
			if (xff != null) {
				ctx.Request.Headers["X-Forwarded-For"] = xff;
			}

			return ((string, bool)) whoFn.Invoke(null, [ctx])!;
		}

		string proxiesBefore = GamerFarm.Config.Live.Global.WebTrustedProxies;

		try {
			GamerFarm.Config.Live.Global.WebTrustedProxies = "";
			Check("proxies: untrusted, Docker's gateway is who asked - its X-Forwarded-For isn't believed",
				Ask("172.18.0.1", "134.41.250.88") == ("172.18.0.1", false));
			GamerFarm.Config.Live.Global.WebTrustedProxies = "172.16.0.0/12";
			Check("proxies: trusted, the visitor Caddy passes on is who asked - the internet, not home",
				Ask("172.18.0.1", "192.168.1.5, 134.41.250.88") == ("134.41.250.88", false) && GamerFarm.Web.WebHost.IsInternet(Ask("172.18.0.1", "134.41.250.88").Ip));
			Check("proxies: a trusted proxy is never 'this PC', even with nothing forwarded", Ask("172.18.0.1") == ("172.18.0.1", false));
			Check("proxies: loopback is still believed with none listed, and is still this PC without headers",
				Ask("127.0.0.1") == ("127.0.0.1", true) && Ask("127.0.0.1", "203.0.113.9") == ("203.0.113.9", false));
		} finally {
			GamerFarm.Config.Live.Global.WebTrustedProxies = proxiesBefore;
		}

		// Language: "pt-br" typed by hand is pt-BR, the pack's own file name, which off Windows is the only one that opens.
		File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, """{"Language":"pt-br"}""");
		Check("language: a code in the wrong case is read as the pack's own", GamerFarm.Config.ConfigStore.LoadGlobal().Language == "pt-BR");
		File.WriteAllText(GamerFarm.Config.ConfigStore.GlobalPath, """{"Language":"ZH-cn"}""");
		Check("language: ...zh-CN too", GamerFarm.Config.ConfigStore.LoadGlobal().Language == "zh-CN");

		// Backups: owner-only off Windows - the file, the folder, and what a restore writes.
		string backupFile = Path.Combine(tmpRoot, "b.zip");
		typeof(GamerFarm.Core.Backup).GetMethod("WriteOwnerOnly", S)!.Invoke(null, [backupFile, new byte[] { 1, 2, 3 }]);
		typeof(GamerFarm.Core.Backup).GetMethod("OwnerOnlyFolder", S)!.Invoke(null, [Path.Combine(tmpRoot, "backups")]);
		Check("backups: the zip is 0600 and the folder 0700 off Windows", OperatingSystem.IsWindows()
			|| ((File.GetUnixFileMode(backupFile) == (UnixFileMode.UserRead | UnixFileMode.UserWrite))
				&& (File.GetUnixFileMode(Path.Combine(tmpRoot, "backups")) == (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute))),
			OperatingSystem.IsWindows() ? "" : File.GetUnixFileMode(backupFile).ToString());
		Check("backups: the 'backup' command and a restore both write owner-only", Src("Core/Backup.cs").Contains("WriteOwnerOnly(tmp, zip);", StringComparison.Ordinal)
			&& Src("Core/Backup.cs").Contains("WriteOwnerOnly(tmp, data);", StringComparison.Ordinal) && Src("Core/Backup.cs").Contains("OwnerOnlyFolder(Folder);", StringComparison.Ordinal));

		// SIGHUP: the same clean shutdown as SIGTERM, unless started to ignore it (nohup).
		Check("SIGHUP: closing the terminal is a clean shutdown, through Quit", Src("Program.cs").Contains(
			"using PosixSignalRegistration? sighup = OperatingSystem.IsWindows() || Platform.HangupIgnored() ? null : PosixSignalRegistration.Create(PosixSignal.SIGHUP, ctx => {\n\tctx.Cancel = true;\n\tQuit();", StringComparison.Ordinal));
		bool ignored = GamerFarm.Core.Platform.HangupIgnored();
		Check("SIGHUP: whether it's ignored can be asked (never on Windows)", !OperatingSystem.IsWindows() || !ignored);

		// Docker: backups kept outside the container, a time zone from .env, the public address and proxies documented.
		string repo = Path.Combine(srcDir, "..", "..");
		string compose = File.ReadAllText(Path.Combine(repo, "docker-compose.example.yml"));
		string dockerfile = File.ReadAllText(Path.Combine(repo, "Dockerfile"));
		Check("docker: ./backups and ./plugins are mounted, and /data/backups and /data/plugins are volumes of the image",
			compose.Contains("- ./backups:/data/backups", StringComparison.Ordinal) && dockerfile.Contains("\"/data/backups\", \"/data/plugins\"]", StringComparison.Ordinal)
			&& compose.Contains("\n      - ./plugins:/data/plugins", StringComparison.Ordinal)
			&& dockerfile.Contains("mkdir -p /data/config /data/logs /data/backups", StringComparison.Ordinal));
		Check("docker: the time zone comes from .env, UTC without it", compose.Contains("TZ: ${TZ:-Etc/UTC}", StringComparison.Ordinal) && !compose.Contains("TZ: Europe/London", StringComparison.Ordinal));
		Check("docker: the public address and trusted proxies are in the compose file", compose.Contains("# GAMERFARM_PUBLIC_ADDRESS:", StringComparison.Ordinal)
			&& compose.Contains("# GAMERFARM_TRUSTED_PROXIES: 172.16.0.0/12", StringComparison.Ordinal));
		Check("docker: a health check that needs no curl", dockerfile.Contains("\"--ping\"]", StringComparison.Ordinal));
		Check("docker: the update message says git pull and a rebuild, not an image to pull",
			!Src("Core/UpdateCheck.cs").Contains("Pull the new image", StringComparison.Ordinal) && Src("Core/UpdateCheck.cs").Contains("SelfUpdate.ByHand(tag)", StringComparison.Ordinal));

		// An update is only out once it has a zip for this machine: a fake GitHub on this PC answers the update check.
		System.Net.Sockets.TcpListener feed = new(System.Net.IPAddress.Loopback, 0);
		feed.Start();
		int feedPort = ((System.Net.IPEndPoint) feed.LocalEndpoint).Port;
		string answer = "";
		CancellationTokenSource stopFeed = new();

		_ = Task.Run(async () => {
			while (!stopFeed.IsCancellationRequested) {
				System.Net.Sockets.TcpClient client;

				try {
					client = await feed.AcceptTcpClientAsync(stopFeed.Token);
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

					byte[] body = System.Text.Encoding.UTF8.GetBytes(answer);
					byte[] reply = System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
					await ns.WriteAsync(reply);
					await ns.WriteAsync(body);
				}
			}
		});

		string mine = OperatingSystem.IsWindows() ? "gamer.farm-v99.0.0-portable.zip" : $"gamer.farm-v99.0.0_{GamerFarm.Core.Platform.ReleaseRid}.zip";
		string notMine = OperatingSystem.IsWindows() ? "gamer.farm-v99.0.0_osx-arm64.zip" : "gamer.farm-v99.0.0-portable.zip";
		string Release(string tag, params string[] assets) => System.Text.Json.JsonSerializer.Serialize(new {
			tag_name = tag, html_url = "https://example.invalid/", body = "- a test",
			assets = assets.Select(a => new { name = a, browser_download_url = $"http://127.0.0.1:{feedPort}/{a}", size = 1234 }).ToArray()
		});

		Environment.SetEnvironmentVariable("GAMERFARM_UPDATE_FEED", $"http://127.0.0.1:{feedPort}/latest.json");

		try {
			answer = Release("v99.0.0", notMine, "gamer.farm-v99.0.0.tar.gz");
			string? problem = GamerFarm.Core.UpdateCheck.LookAsync(force: true, quiet: true).Result;
			Check("update check: a release with no zip for this machine yet isn't announced", (problem == null) && (GamerFarm.Core.UpdateCheck.Available == null), problem ?? GamerFarm.Core.UpdateCheck.Available ?? "");
			// ...but it isn't "you're on the newest" either: 'update' said exactly that on a Mac between the tag and its zips.
			Check("update check: ...it's remembered as out with no download here yet", GamerFarm.Core.UpdateCheck.NoDownloadYet == "v99.0.0", GamerFarm.Core.UpdateCheck.NoDownloadYet ?? "null");
			string updateSaid = await (Task<string>) typeof(Commands).GetMethod("Update", S)!.Invoke(null, [Array.Empty<string>()])!;
			Check("update: says a newer version is out with no download for this computer yet, not that this is the newest",
				updateSaid.Contains("v99.0.0", StringComparison.Ordinal) && updateSaid.Contains("no download for this computer yet", StringComparison.Ordinal)
				&& !updateSaid.Contains("newest release", StringComparison.Ordinal), updateSaid);
			GamerFarm.Core.UpdateCheck.Queue("v98.0.0");
			GamerFarm.Core.UpdateCheck.QueuedInstallIfDue(null!);   // returns before it would look at any account
			Check("update: an 'update accept' waiting for bedtime waits for the download too, not dropped", GamerFarm.Core.UpdateCheck.Queued != null);
			typeof(GamerFarm.Core.UpdateCheck).GetField("_queued", S)!.SetValue(null, null);
			answer = Release("v99.0.0", notMine, mine);
			problem = GamerFarm.Core.UpdateCheck.LookAsync(force: true, quiet: true).Result;
			Check("update check: ...and is, once its zip is there", (problem == null) && (GamerFarm.Core.UpdateCheck.Available == "v99.0.0") && (GamerFarm.Core.UpdateCheck.NoDownloadYet == null),
				problem ?? GamerFarm.Core.UpdateCheck.Available ?? "null");
			answer = Release("v99.0.1");
			problem = GamerFarm.Core.UpdateCheck.LookAsync(force: true, quiet: true).Result;
			Check("update check: a newer tag with nothing uploaded yet takes the announcement back", (problem == null) && (GamerFarm.Core.UpdateCheck.Available == null)
				&& (GamerFarm.Core.UpdateCheck.NoDownloadYet == "v99.0.1"));
			using System.Text.Json.JsonDocument rel = System.Text.Json.JsonDocument.Parse(Release("v99.0.0", notMine, mine));
			object? zip = typeof(GamerFarm.Core.SelfUpdate).GetMethod("ZipForThisMachine", S)!.Invoke(null, [rel.RootElement]);
			Check("update: the zip it installs is this machine's", zip?.ToString()?.Contains(mine, StringComparison.Ordinal) == true, zip?.ToString() ?? "null");
		} finally {
			answer = Release("v0.0.1");
			_ = GamerFarm.Core.UpdateCheck.LookAsync(force: true, quiet: true).Result;
			Environment.SetEnvironmentVariable("GAMERFARM_UPDATE_FEED", null);
			stopFeed.Cancel();
			feed.Stop();
		}
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		try {
			Directory.Delete(tmpRoot, true);
		} catch {
			// a temp folder
		}
	}
}

// ── the games-played message and the custom name, the same bytes on every OS ─────────────────────────────────
internal static void Block113() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	MethodInfo build = typeof(GamerFarm.Core.Bot).GetMethod("BuildGamesPlayed", S)!;
	SteamKit2.ClientMsgProtobuf<SteamKit2.Internal.CMsgClientGamesPlayed> Games(string? label, List<uint> apps, int device = 0) =>
		(SteamKit2.ClientMsgProtobuf<SteamKit2.Internal.CMsgClientGamesPlayed>) build.Invoke(null, [label, apps, device])!;
	SteamKit2.Internal.CMsgClientGamesPlayed RoundTrip(SteamKit2.ClientMsgProtobuf<SteamKit2.Internal.CMsgClientGamesPlayed> msg) =>
		new SteamKit2.ClientMsgProtobuf<SteamKit2.Internal.CMsgClientGamesPlayed>(new SteamKit2.PacketClientMsgProtobuf(msg.MsgType, msg.Serialize())).Body;
	static bool Has(byte[] hay, byte[] needle) => hay.AsSpan().IndexOf(needle) >= 0;

	const string skull = "\U0001F480nocat.lol\U0001F480";
	var sent = Games(skull, [730, 440]);
	var back = RoundTrip(sent);
	Check("games-played: the custom name leads, as a non-Steam shortcut, then the real games in order",
		back.games_played.Count == 3 && back.games_played[0].game_id == GamerFarm.Core.SteamIds.ShortcutGameId
		&& back.games_played.Skip(1).Select(static g => g.game_id).SequenceEqual([730UL, 440UL]), string.Join(",", back.games_played.Select(static g => g.game_id)));
	Check("games-played: an emoji name survives the wire exactly (UTF-8 F0 9F 92 80, not ? or U+FFFD)",
		back.games_played[0].game_extra_info == skull && Has(sent.Serialize(), [0xF0, 0x9F, 0x92, 0x80]) && !Has(sent.Serialize(), [0xEF, 0xBF, 0xBD]),
		back.games_played[0].game_extra_info);
	Check("games-played: half an emoji goes to Steam as U+FFFD - why the console's backspace must take the whole pair",
		Has(Games("nocat\uD83D", [730]).Serialize(), [0xEF, 0xBF, 0xBD]));
	Check("games-played: no name, just the games; nothing at all is an empty message (the stand-down)",
		RoundTrip(Games(null, [730])).games_played.Single().game_id == 730 && RoundTrip(Games(null, [])).games_played.Count == 0
		&& RoundTrip(Games("   ", [])).games_played.Count == 0);
	var many = RoundTrip(Games(skull, [.. Enumerable.Range(1, 40).Select(static i => (uint) i * 10)]));
	Check("games-played: cut at Steam's 32, the name counting as one", many.games_played.Count == GamerFarm.Core.SteamIds.GamesAtOnce
		&& many.games_played[0].game_extra_info == skull && many.games_played[^1].game_id == 310, $"{many.games_played.Count}");
	var deck = RoundTrip(Games(skull, [730], GamerFarm.Core.SteamIds.DeviceSteamDeck));
	Check("games-played: a Deck says Proton on every entry, the name too", deck.games_played.All(static g =>
		g.compat_tool_id == GamerFarm.Core.SteamIds.ProtonExperimental && g.game_os_platform == (int) SteamKit2.EOSType.Linux6x));

	// The connection an account is made with, as the settings say - the self-test connects with exactly this.
	int protocolWas = GamerFarm.Config.Live.Global.SteamProtocol;
	MethodInfo configure = typeof(GamerFarm.Core.Bot).GetMethod("BuildSteamConfiguration", S)!;
	SteamKit2.ProtocolTypes Transport(int setting) {
		GamerFarm.Config.Live.Global.SteamProtocol = setting;

		return ((SteamKit2.SteamConfiguration) configure.Invoke(null, [new GamerFarm.Config.BotConfig(), null])!).ProtocolTypes;
	}

	Check("connection: 'Connect using' picks the transport (either / WebSocket / TCP only connects like either: Steam lists no tcp servers)",
		Transport(0) == SteamKit2.ProtocolTypes.All && Transport(1) == SteamKit2.ProtocolTypes.WebSocket && Transport(2) == SteamKit2.ProtocolTypes.All);
	GamerFarm.Config.Live.Global.SteamProtocol = protocolWas;

	// The console's backspace: the whole emoji, and the right number of columns rubbed out.
	(string Left, int Columns) Back(string typed, bool masked = false) {
		System.Text.StringBuilder line = new(typed);
		int columns = GamerFarm.TypedLine.Backspace(line, masked);

		return (line.ToString(), columns);
	}

	Check("backspace: plain text loses one char, one column", Back("name kylro") == ("name kylr", 1));
	Check("backspace: an emoji goes whole - no half surrogate left behind", Back("nocat\U0001F480") == ("nocat", 2), Back("nocat\U0001F480").Left.Length.ToString());
	Check("backspace: an emoji with its variation selector goes whole", Back("x☠️") == ("x", 2));
	Check("backspace: a letter with its accent goes whole, one column", Back("caf" + "é") == ("caf", 1));
	Check("backspace: a masked answer rubs out one star per char it echoed", Back("pw\U0001F480", masked: true) == ("pw", 2));
	Check("backspace: an empty line stays empty", Back("") == ("", 0));
	static bool NoHalves(string s) {
		for (int i = 0; i < s.Length; i++) {
			if (char.IsHighSurrogate(s[i]) && (i + 1 < s.Length) && char.IsLowSurrogate(s[i + 1])) {
				i++;
			} else if (char.IsSurrogate(s[i])) {
				return false;
			}
		}

		return true;
	}

	System.Text.StringBuilder typing = new(skull);
	bool whole = true;
	int presses = 0;

	while (typing.Length > 0) {
		GamerFarm.TypedLine.Backspace(typing, false);
		whole &= NoHalves(typing.ToString());
		presses++;
	}

	Check("backspace: all the way through 💀nocat.lol💀, never half an emoji on the line - 11 presses for 11 things typed", whole && (presses == 11), $"{presses} presses");
}

// ── found testing on real accounts on Linux: grind takes "1h", and the self-check's advice fits the account ─────────
internal static void Block114() {
	bool H(string text, double want) => GamerFarm.Commands.TryHours(text, out double got) && Math.Abs(got - want) < 0.0001;
	Check("grind: hours as people type them - 6, 1.5, 1,5, 1h, 90m, 1h30m, 2h 15m",
		H("6", 6) && H("1.5", 1.5) && H("1,5", 1.5) && H("1h", 1) && H("90m", 1.5) && H("1h30m", 1.5) && H("2h 15m", 2.25) && H("45min", 0.75) && H("2 hours", 2));
	Check("grind: nonsense, zero and negatives are refused",
		!GamerFarm.Commands.TryHours("soon", out _) && !GamerFarm.Commands.TryHours("0", out _) && !GamerFarm.Commands.TryHours("-2", out _) && !GamerFarm.Commands.TryHours("", out _)
		&& !GamerFarm.Commands.TryHours("1h30", out _));
	Check("grind: '90m' is an hour and a half, not 9 hours; '45min' is 45 minutes, not 4 hours", H("90m", 1.5) && H("45min", 0.75) && H("10m", 1.0 / 6));
	var prev = System.Globalization.CultureInfo.CurrentCulture;
	System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
	Check("grind: '1.5' is an hour and a half on a German PC too", H("1.5", 1.5));
	System.Globalization.CultureInfo.CurrentCulture = prev;
	string sc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "SelfCheck.cs"));
	Check("self-check: hours from before human mode are said to be from before, not blamed on a one-game night list",
		sc.Contains("bool fromBefore = bot.Cfg.LegitMode", StringComparison.Ordinal) && sc.Contains("(listGames > 2", StringComparison.Ordinal));
}

// ── a new grind isn't ended by an old drop run, restores keep the environment, env values go with it, ─────
// ── the dashboard checks trusted proxies, an unwritable folder isn't a crash, update folders are tidied, CI checks fail ──
internal static async Task Block115Async() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig liveBefore = GamerFarm.Config.Live.Global;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-proxies-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	string srcDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string repo = Path.Combine(srcDir, "..", "..");
	string Src(string rel) => File.ReadAllText(Path.Combine(srcDir, rel)).Replace("\r\n", "\n");
	string[] envNames = ["GAMERFARM_PUBLIC_ADDRESS", "GAMERFARM_TRUSTED_PROXIES", "GAMERFARM_WEB_HOST", "GAMERFARM_WEB_PORT", "GAMERFARM_WEB_PASSWORD", "GAMERFARM_WEB_PASSWORD_FILE"];
	Dictionary<string, string?> envBefore = envNames.ToDictionary(static n => n, static n => Environment.GetEnvironmentVariable(n));

	void Env(string? publicAddress, string? proxies) {
		foreach (string n in envNames) {
			Environment.SetEnvironmentVariable(n, null);
		}

		Environment.SetEnvironmentVariable("GAMERFARM_PUBLIC_ADDRESS", publicAddress);
		Environment.SetEnvironmentVariable("GAMERFARM_TRUSTED_PROXIES", proxies);
	}

	try {
		// 3. Grinds by run: a drop run waiting on a badge page while another grind starts neither counts that one down nor ends it.
		var gb = new GamerFarm.Core.Bot("round2-grind", new GamerFarm.Config.BotConfig());
		string gbPath = (string) typeof(GamerFarm.Core.Bot).GetProperty("GrindPath", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(gb)!;
		gb.StartGrind(460920, TimeSpan.FromHours(1), drops: 3);
		long runA = gb.GrindRun;
		gb.StartGrind(730, TimeSpan.FromHours(2), drops: 2);
		long runB = gb.GrindRun;
		Check("grind runs: each start is a new run", runB != runA && gb.CurrentGrind == (730u, runB));
		Check("grind runs: a drop the old run counts (its own game) doesn't come off the new one", !gb.CountGrindDrops(1, 460920, runA) && gb.GrindDropsLeft == 2);
		Check("grind runs: the old drop run finishing doesn't end the grind started since", !gb.StopGrind(runA) && gb.GrindGame == 730 && gb.Grinding);
		gb.StartGrind(730, TimeSpan.FromHours(2), drops: 2);
		long runC = gb.GrindRun;
		Check("grind runs: nor does it on a new run of the same game", !gb.CountGrindDrops(1, 730, runB) && gb.GrindDropsLeft == 2 && !gb.StopGrind(runB) && gb.GrindGame == 730);
		Check("grind runs: its own drops are counted", gb.CountGrindDrops(1, 730, runC) && gb.GrindDropsLeft == 1);
		gb.StartGrind(730, TimeSpan.FromHours(1));   // a plain grind, no drops wanted
		long runD = gb.GrindRun;
		Check("grind runs: a plain grind on the drop run's game isn't ended by the drop run", !gb.StopGrind(runC) && gb.GrindGame == 730 && File.Exists(gbPath));
		Check("grind runs: the running one stops by its own number, on disk too", gb.StopGrind(runD) && gb.GrindGame == 0 && !File.Exists(gbPath) && !gb.StopGrind(runD));
		string farmer = Src("Modules/CardFarmer.cs");
		int dropRunAt = farmer.IndexOf("private async Task DropRunAsync(", StringComparison.Ordinal);
		int dropRunEnd = farmer.IndexOf("// ── bumping playtime", dropRunAt, StringComparison.Ordinal);
		string dropRun = farmer[dropRunAt..dropRunEnd];
		Check("grind runs: the drop run counts with its game and run, and only ever stops its own run",
			dropRun.Contains("(uint app, long run) = Bot.CurrentGrind;", StringComparison.Ordinal) && dropRun.Contains("Bot.CountGrindDrops(dropped, app, run)", StringComparison.Ordinal)
			&& !dropRun.Contains("Bot.StopGrind()", StringComparison.Ordinal) && !dropRun.Contains("Bot.GrindGame == app", StringComparison.Ordinal));

		// 8. Values from the environment go again once the variable does, unless changed in Settings since.
		Env("farm.example.com", "172.16.0.0/12");
		GamerFarm.Config.GlobalConfig e1 = new();
		GamerFarm.Core.Platform.ApplyEnvironment(e1);
		Check("env: applied, and remembered as the environment's", e1.WebPublicAddress == "farm.example.com" && e1.WebTrustedProxies == "172.16.0.0/12"
			&& File.ReadAllText(GamerFarm.Core.Platform.EnvAppliedPath).Contains("farm.example.com", StringComparison.Ordinal));
		Env(null, null);
		GamerFarm.Config.GlobalConfig e2 = GamerFarm.Config.ConfigStore.LoadGlobal();
		Check("env: (the settings file had them)", e2.WebPublicAddress == "farm.example.com" && e2.WebTrustedProxies == "172.16.0.0/12");
		GamerFarm.Core.Platform.ApplyEnvironment(e2);
		GamerFarm.Config.GlobalConfig e2File = GamerFarm.Config.ConfigStore.LoadGlobal();
		Check("env: GAMERFARM_PUBLIC_ADDRESS taken away - the internet is refused again, in memory and in the file",
			e2.WebPublicAddress == "" && e2File.WebPublicAddress == "", $"{e2.WebPublicAddress} / {e2File.WebPublicAddress}");
		Check("env: GAMERFARM_TRUSTED_PROXIES taken away - the proxy isn't trusted any more", e2.WebTrustedProxies == "" && e2File.WebTrustedProxies == "");
		Check("env: nothing left remembered", !File.Exists(GamerFarm.Core.Platform.EnvAppliedPath));
		Env("farm.example.com", "10.0.0.0/8");
		GamerFarm.Config.GlobalConfig e3 = GamerFarm.Config.ConfigStore.LoadGlobal();
		GamerFarm.Core.Platform.ApplyEnvironment(e3);
		e3.WebPublicAddress = "mine.example.com";   // typed in Settings afterwards
		GamerFarm.Config.ConfigStore.SaveGlobal(e3);
		Env(null, "not-a-range");
		GamerFarm.Config.GlobalConfig e4 = GamerFarm.Config.ConfigStore.LoadGlobal();
		GamerFarm.Core.Platform.ApplyEnvironment(e4);
		Check("env: an address changed in Settings since is the owner's own and stays", e4.WebPublicAddress == "mine.example.com", e4.WebPublicAddress);
		Check("env: a proxy list that can't be read changes nothing - the last good one stays", e4.WebTrustedProxies == "10.0.0.0/8", e4.WebTrustedProxies);
		Check("docker: the compose file says taking the address away closes it again",
			File.ReadAllText(Path.Combine(repo, "docker-compose.example.yml")).Contains("Taken away again, the next start clears it.", StringComparison.Ordinal));

		// 1. A restore puts the environment's values back on top of the backup's, as every start does.
		Env(null, null);
		GamerFarm.Config.ConfigStore.SaveGlobal(new GamerFarm.Config.GlobalConfig { WebEnabled = false, StatusEveryMinutes = 9 });   // a PC's settings: no public address, no proxy
		byte[] pcBackup = GamerFarm.Core.Backup.Create();
		Env("farm.example.com", "172.16.0.0/12");
		GamerFarm.Config.GlobalConfig vps = new() { WebEnabled = false };
		GamerFarm.Core.Platform.ApplyEnvironment(vps);
		var restoreMgr = new GamerFarm.Core.BotManager(vps);
		string restored = await GamerFarm.Core.Backup.RestoreAsync(restoreMgr, pcBackup);
		GamerFarm.Config.GlobalConfig afterFile = GamerFarm.Config.ConfigStore.LoadGlobal();
		Check("restore: the backup's settings are in use", restored.StartsWith("Restored", StringComparison.Ordinal) && restoreMgr.Global.StatusEveryMinutes == 9, restored);
		Check("restore: ...with the environment's public address and trusted proxies still on top, in memory and in the file",
			restoreMgr.Global.WebPublicAddress == "farm.example.com" && restoreMgr.Global.WebTrustedProxies == "172.16.0.0/12"
			&& afterFile.WebPublicAddress == "farm.example.com" && afterFile.WebTrustedProxies == "172.16.0.0/12",
			$"{restoreMgr.Global.WebPublicAddress} {restoreMgr.Global.WebTrustedProxies} / {afterFile.WebPublicAddress} {afterFile.WebTrustedProxies}");
		await restoreMgr.DisposeAsync();
		Env(null, null);

		// 2. The dashboard refuses a trusted proxy it can't read, as the console does.
		var web = new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = null, PropertyNameCaseInsensitive = true };
		MethodInfo save = typeof(GamerFarm.Web.WebHost).GetMethod("SaveFromPage", BindingFlags.NonPublic | BindingFlags.Static)!;
		var pageLive = new GamerFarm.Config.GlobalConfig { WebEnabled = false, WebTrustedProxies = "10.0.0.5" };
		string? SaveProxies(string value) {
			var sent = System.Text.Json.JsonSerializer.SerializeToNode(pageLive, web)!.AsObject();
			sent["Base"] = sent.DeepClone();
			sent["WebTrustedProxies"] = value;
			object result = save.Invoke(null, [pageLive, sent, web])!;
			return (string?) result.GetType().GetProperty("Error")!.GetValue(result);
		}
		string? rangeError = SaveProxies("172.16.0.0-172.31.255.255");
		string? maskError = SaveProxies("172.16.0.0/33");
		Check("dashboard save: a trusted proxy that isn't an address or a range is refused, with the console's words",
			(rangeError?.Contains("isn't an address or a range like 172.16.0.0/12", StringComparison.Ordinal) == true) && (maskError != null) && (pageLive.WebTrustedProxies == "10.0.0.5"),
			$"{rangeError} / {maskError} / {pageLive.WebTrustedProxies}");
		Check("dashboard save: a good one is saved", (SaveProxies("172.16.0.0/12") == null) && (pageLive.WebTrustedProxies == "172.16.0.0/12"), pageLive.WebTrustedProxies);

		// 4. The instance claim: a folder that can't be written isn't "already running", and isn't a crash.
		MethodInfo heldByAnother = typeof(GamerFarm.Core.AppInstance).GetMethod("IsHeldByAnother", S)!;
		int wouldBlock = OperatingSystem.IsLinux() ? 11 : 35;
		Check("instance: a lock another process has is told apart from a read-only disk or a missing file",
			(bool) heldByAnother.Invoke(null, [new IOException("held", wouldBlock)])!
			&& !(bool) heldByAnother.Invoke(null, [new IOException("read-only file system", 30)])!
			&& !(bool) heldByAnother.Invoke(null, [new FileNotFoundException("gone")])!);
		Check("instance: making the folder and opening the lock are both inside the try, and a refusal isn't a crash",
			Src("Core/AppInstance.cs").Contains("try {\n\t\t\tDirectory.CreateDirectory(Path.GetDirectoryName(path)!);\n\t\t\theld = new FileStream(", StringComparison.Ordinal)
			&& Src("Core/AppInstance.cs").Contains("catch (Exception e) when (e is UnauthorizedAccessException or IOException) {", StringComparison.Ordinal));

		if (!OperatingSystem.IsWindows() && (Environment.UserName != "root")) {
			string ro = Path.Combine(tmpRoot, "made-by-root");
			Directory.CreateDirectory(Path.Combine(ro, "config"));
			File.SetUnixFileMode(Path.Combine(ro, "config"), UnixFileMode.UserRead | UnixFileMode.UserExecute);

			try {
				IDisposable? a = null, b = null;
				Exception? crash = null;

				try {
					a = GamerFarm.Core.AppInstance.TryClaim(ro);
					b = GamerFarm.Core.AppInstance.TryClaim(ro);
				} catch (Exception e) {
					crash = e;
				}

				Check("instance: a config folder this user can't write runs on (so the chown fix is shown), not crash, not 'already running'",
					(crash == null) && (a != null) && (b != null), crash?.GetType().Name ?? "");
				a?.Dispose();
				b?.Dispose();
			} finally {
				File.SetUnixFileMode(Path.Combine(ro, "config"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}
		}

		// 5. Update folders: an old one left by a failed swap goes at the next update; a fresh one, and anything else, stays.
		string temp = Path.Combine(tmpRoot, "temp");
		string oldWork = Path.Combine(temp, "gamerfarm-update-old123");
		string newWork = Path.Combine(temp, "gamerfarm-update-new456");
		string notOurs = Path.Combine(temp, "something-else");
		foreach (string d in new[] { oldWork, newWork, notOurs }) {
			Directory.CreateDirectory(Path.Combine(d, "staged"));
			File.WriteAllText(Path.Combine(d, "release.zip"), "zip");
			Directory.SetLastWriteTimeUtc(d, d == newWork ? DateTime.UtcNow : DateTime.UtcNow.AddDays(-3));
		}
		int swept = GamerFarm.Core.SelfUpdate.SweepOldWork(temp, TimeSpan.FromDays(1));
		Check("update: a work folder a failed update left behind is removed at the next one; a fresh one and other folders stay",
			(swept == 1) && !Directory.Exists(oldWork) && Directory.Exists(newWork) && Directory.Exists(notOurs), $"{swept}");
		string upd = Src("Core/SelfUpdate.cs");
		Check("update: ApplyAsync tidies old ones before making its own",
			upd.IndexOf("SweepOldWork(Path.GetTempPath(), TimeSpan.FromDays(1));", StringComparison.Ordinal) is > 0 and int sweepAt
			&& sweepAt < upd.IndexOf("work = Directory.CreateTempSubdirectory(UpdateWork).FullName;", StringComparison.Ordinal));
		string winSwap = (string) typeof(GamerFarm.Core.SelfUpdate).GetMethod("SwapScript", S)!.Invoke(null, [12345])!;
		int winFail = winSwap.IndexOf("if %rc% GEQ 8 (", StringComparison.Ordinal);
		int winExit = winSwap.IndexOf("exit /b 1", winFail, StringComparison.Ordinal);
		Check("update: Windows - a copy that fails removes its work folder before it exits",
			(winFail > 0) && (winSwap.IndexOf("rmdir /s /q \"%NF_WORK%\"", winFail, StringComparison.Ordinal) is > 0 and int rmAt) && (rmAt < winExit));

		if (!OperatingSystem.IsWindows()) {
			// The real Unix swap script, on a copy that fails: an unreadable file in the new version.
			string unixSwap = (string) typeof(GamerFarm.Core.SelfUpdate).GetField("UnixSwapScript", S)!.GetValue(null)!;
			string here = Path.Combine(tmpRoot, "swap here"), work = Path.Combine(tmpRoot, "swap work");
			Directory.CreateDirectory(here);
			Directory.CreateDirectory(Path.Combine(work, "staged"));
			Directory.CreateDirectory(Path.Combine(work, "backup"));
			File.WriteAllText(Path.Combine(work, "release.zip"), "zip");
			string unreadable = Path.Combine(work, "staged", "locked.dll");
			File.WriteAllText(unreadable, "x");
			File.SetUnixFileMode(unreadable, UnixFileMode.None);
			string scriptPath = Path.Combine(work, "swap.sh");
			File.WriteAllText(scriptPath, unixSwap.Replace("\r\n", "\n"));
			string failFile = Path.Combine(tmpRoot, "swap-failed.txt");
			var psi = new System.Diagnostics.ProcessStartInfo("/bin/sh", [scriptPath]) { RedirectStandardOutput = true, RedirectStandardError = true };
			psi.Environment["NF_PID"] = "999999";
			psi.Environment["NF_HERE"] = here;
			psi.Environment["NF_EXE"] = Path.Combine(here, "gamerFarm");
			psi.Environment["NF_WORK"] = work;
			psi.Environment["NF_STAGED"] = Path.Combine(work, "staged");
			psi.Environment["NF_BACKUP"] = Path.Combine(work, "backup");
			psi.Environment["NF_FAIL"] = failFile;
			psi.Environment["NF_OK"] = Path.Combine(work, "started.txt");
			psi.Environment["NF_TAG"] = "v9.9.9";
			psi.Environment.Remove("NF_TERMINAL");
			using var sh = System.Diagnostics.Process.Start(psi)!;
			bool ended = sh.WaitForExit(60_000);
			Check("update: Linux/Mac - a copy that fails says so, and removes its work folder (the download and both copies)",
				ended && (sh.ExitCode == 1) && File.Exists(failFile) && (File.ReadAllText(failFile).Trim() == "8") && !Directory.Exists(work),
				ended ? $"exit {sh.ExitCode}, {sh.StandardError.ReadToEnd().Trim()}, work there: {Directory.Exists(work)}" : "still running");
		}

		// 7. The setup: when a kept config folder can't be set aside, nothing is copied into it - so nothing of it is deleted.
		string iss = File.ReadAllText(Path.Combine(repo, "tools", "installer", "code.iss")).Replace("\r\n", "\n");
		int moveAt = iss.IndexOf("function MoveIn: Boolean;", StringComparison.Ordinal);
		int renameAt = iss.IndexOf("if not RenameFile(ExpandConstant('{app}\\config'), Aside) then begin", moveAt, StringComparison.Ordinal);
		int copyAt = iss.IndexOf("Result := CopyTree(Portable + '\\config', ExpandConstant('{app}\\config'));", moveAt, StringComparison.Ordinal);
		int stopAt = iss.IndexOf("Result := False;", renameAt, StringComparison.Ordinal);
		int exitAt = iss.IndexOf("Exit;", renameAt, StringComparison.Ordinal);
		Check("setup: a kept config that can't be set aside stops the move before any copy (and so before any delete)",
			(moveAt > 0) && (renameAt > moveAt) && (stopAt > renameAt) && (exitAt > stopAt) && (exitAt < copyAt)
			&& !iss[moveAt..copyAt].Contains("then Aside := '';", StringComparison.Ordinal));

		// 6. The CI checks can fail: no bare "! cmd" and no "a && b" as a check - bash -e / sh -e stop for neither.
		List<string> cantFail = [];
		IEnumerable<string> scripts = Directory.GetFiles(Path.Combine(repo, "tests"), "*.sh")
			.Concat(Directory.Exists(Path.Combine(repo, ".github", "workflows")) ? Directory.GetFiles(Path.Combine(repo, ".github", "workflows"), "*.yml") : []);
		System.Text.RegularExpressions.Regex chained = new(@"^\s*(test|\[)\s.*&&\s*(test|\[|!)\s");
		foreach (string file in scripts) {
			string[] lines = File.ReadAllLines(file);
			for (int i = 0; i < lines.Length; i++) {
				string line = lines[i];
				if (line.TrimStart().StartsWith("! ", StringComparison.Ordinal) || (chained.IsMatch(line) && !line.Contains("||", StringComparison.Ordinal))) {
					cantFail.Add($"{Path.GetFileName(file)}:{i + 1}");
				}
			}
		}
		Check("CI: every check in the workflows and test scripts can fail", cantFail.Count == 0, string.Join(", ", cantFail));
	} finally {
		foreach ((string n, string? v) in envBefore) {
			Environment.SetEnvironmentVariable(n, v);
		}

		GamerFarm.Config.Live.Global = liveBefore;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		try {
			Directory.Delete(tmpRoot, true);
		} catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
			// a temp folder - left for the OS
		}
	}
}

// ── the console's command box: Tab completes what's typed, and an empty box lets the keyboard move on ──────────────
internal static void Block116() {
	string js = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot", "app.js"));
	int at = js.IndexOf("$('cmd').addEventListener('keydown'", StringComparison.Ordinal);
	string handler = at < 0 ? "" : js[at..Math.Min(js.Length, at + 1800)];
	// It took every Tab: once the box had the focus, Tab and Shift+Tab never left it again (a keyboard trap).
	Check("console: Tab completes only when something is typed, and Shift+Tab always moves on",
		handler.Contains("e.key === 'Tab' && !e.shiftKey && input.value.trim()", StringComparison.Ordinal)
		&& !System.Text.RegularExpressions.Regex.IsMatch(handler, @"e\.key === 'Tab'\)\s*\{\s*e\.preventDefault\(\)"), at < 0 ? "handler not found" : "");
}
}
