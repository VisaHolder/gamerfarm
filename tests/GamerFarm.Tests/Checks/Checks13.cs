using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── trial: a key queue or Family View PIN that wasn't on disk yet is written plain while on trial ──────────────
internal static void Block211() {
	const BindingFlags AnyStatic = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
	Type su = typeof(GamerFarm.Core.SelfUpdate);
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-trialnew-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	string cfg = GamerFarm.Config.ConfigStore.ConfigDir;
	string keysFile = Path.Combine(cfg, "state", "keys.json");
	FieldInfo trialF = su.GetField("_trialOk", AnyStatic)!, confirmedF = su.GetField("_confirmed", AnyStatic)!;
	object? trialBefore = trialF.GetValue(null), confirmedBefore = confirmedF.GetValue(null);
	MethodInfo reload = typeof(GamerFarm.Core.KeyQueue).GetMethod("Reload", AnyStatic)!;
	bool Has(string file, string text) => File.Exists(file) && File.ReadAllText(file).Contains(text, StringComparison.Ordinal);

	try {
		reload.Invoke(null, []);
		trialF.SetValue(null, Path.Combine(tmpRoot, "started.txt"));
		confirmedF.SetValue(null, false);

		// No key queue yet, no account file yet, and an account file with no PIN in it.
		GamerFarm.Core.KeyQueue.Add(["TRIAL-NEW01-AAAAA"]);
		GamerFarm.Config.ConfigStore.SaveBot("trialnew", new GamerFarm.Config.BotConfig { SteamLogin = "trialnew", SteamParentalCode = "1357" });
		File.WriteAllText(Path.Combine(cfg, "trialnopin.json"), """{ "SteamLogin": "trialnopin" }""");
		GamerFarm.Config.ConfigStore.SaveBot("trialnopin", new GamerFarm.Config.BotConfig { SteamLogin = "trialnopin", SteamParentalCode = "8642" });
		Check("trial: a key queue that wasn't there yet is written plain - the version before reads it if the trial fails",
			GamerFarm.Core.SelfUpdate.OnTrial && Has(keysFile, "TRIAL-NEW01-AAAAA"));
		Check("trial: ...and a Family View PIN set where there was none, new account or not",
			Has(Path.Combine(cfg, "trialnew.json"), "\"1357\"") && Has(Path.Combine(cfg, "trialnopin.json"), "\"8642\""));
		GamerFarm.Core.SelfUpdate.ConfirmStarted();
		Check("trial: ...all encrypted once the trial says it's fine", !Has(keysFile, "TRIAL-NEW01-AAAAA")
			&& !Has(Path.Combine(cfg, "trialnew.json"), "\"1357\"") && !Has(Path.Combine(cfg, "trialnopin.json"), "\"8642\"")
			&& (GamerFarm.Config.ConfigStore.LoadBot("trialnopin")?.SteamParentalCode == "8642"));
	} finally {
		trialF.SetValue(null, trialBefore);
		confirmedF.SetValue(null, confirmedBefore);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		reload.Invoke(null, []);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 'update to' a newer version that doesn't start: a skip typed by hand stays, and the hint is 'update to' ────
internal static async Task Block212Async() {
if (GamerFarm.Core.SelfUpdate.Supported) {
	const BindingFlags AnyStatic = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
	Type su = typeof(GamerFarm.Core.SelfUpdate);
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-update-to-newer-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	string state = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state");
	string cur = Build.Version;
	int[] parts = [.. cur.Split('.').Select(int.Parse)];
	string newer = $"{parts[0]}.{parts[1]}.{parts[2] + 1}", newest = $"{parts[0]}.{parts[1]}.{parts[2] + 2}";
	PropertyInfo startP = su.GetProperty("StartSwap", AnyStatic)!, exitP = su.GetProperty("ExitForSwap", AnyStatic)!;
	object? startBefore = startP.GetValue(null), exitBefore = exitP.GetValue(null);
	Func<IEnumerable<GamerFarm.Core.Bot>>? fleetBefore = GamerFarm.Core.SelfUpdate.Fleet;
	string? skippedBefore = GamerFarm.Core.UpdateCheck.Skipped;
	string mine = OperatingSystem.IsWindows() ? $"gamer.farm-v{newer}-portable.zip" : $"gamer.farm-v{newer}_{GamerFarm.Core.Platform.ReleaseRid}.zip";
	byte[] zipBytes = FakeProgram.ZipBytes(Version.Parse(newer));

	// A pretend GitHub on this PC: the one release, by its tag, and its zip.
	System.Net.Sockets.TcpListener listener = new(System.Net.IPAddress.Loopback, 0);
	listener.Start();
	int port = ((System.Net.IPEndPoint) listener.LocalEndpoint).Port;
	Dictionary<string, byte[]> served = new(StringComparer.Ordinal) {
		["/zips/" + mine] = zipBytes,
		[$"/releases/tags/v{newer}"] = System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new {
			tag_name = "v" + newer, html_url = "https://example.invalid/", body = "- a test", draft = false, prerelease = false,
			assets = new[] { new { name = mine, browser_download_url = $"http://127.0.0.1:{port}/zips/{mine}", size = zipBytes.Length } }
		}))
	};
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

				bool found = served.TryGetValue(head.Split(' ').ElementAtOrDefault(1) ?? "", out byte[]? body);
				body ??= System.Text.Encoding.UTF8.GetBytes("{\"message\":\"Not Found\"}");
				await ns.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 {(found ? "200 OK" : "404 Not Found")}\r\nContent-Type: application/octet-stream\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
				await ns.WriteAsync(body);
			}
		}
	});
	Environment.SetEnvironmentVariable("GAMERFARM_UPDATE_FEED", $"http://127.0.0.1:{port}/latest.json");
	System.Diagnostics.ProcessStartInfo? swapped = null;

	try {
		startP.SetValue(null, (Action<System.Diagnostics.ProcessStartInfo>) (p => swapped = p));
		exitP.SetValue(null, (Action) (() => { }));
		GamerFarm.Core.SelfUpdate.Fleet = static () => [];

		// The newest is skipped by hand; the one before it is asked for by name, and doesn't start.
		GamerFarm.Core.UpdateCheck.Skipped = "v" + newest;
		string? going = await GamerFarm.Core.SelfUpdate.ApplyAsync(CancellationToken.None, toVersion: newer);
		Check("update to a newer version: the swap is marked as asked for by name, and the skip typed for another is left alone",
			(going == null) && (swapped?.Environment["NF_TAG"] == "to:" + newer) && (GamerFarm.Core.UpdateCheck.Skipped == "v" + newest),
			$"{going} | {swapped?.Environment["NF_TAG"]} | {GamerFarm.Core.UpdateCheck.Skipped}");
		su.GetField("_busy", AnyStatic)!.SetValue(null, 0);
		su.GetField("_handedOver", AnyStatic)!.SetValue(null, false);
		foreach (string left in new[] { "updated.txt", "update-verify.txt", "update-notes.txt" }) {
			File.Delete(Path.Combine(state, left));
		}

		File.WriteAllText(Path.Combine(state, "update-failed.txt"), "crashed " + swapped?.Environment["NF_TAG"]);
		GamerFarm.Core.SelfUpdate.AnnounceIfJustUpdated();
		string failure = GamerFarm.Core.SelfUpdate.LastFailure ?? "";
		Check("update to a newer version that didn't start: the skip typed by hand stays - the newest isn't put in by itself that night",
			GamerFarm.Core.UpdateCheck.Skipped == "v" + newest, GamerFarm.Core.UpdateCheck.Skipped ?? "null");
		Check("update to a newer version that didn't start: says 'update to' tries it again, not 'update accept'",
			failure.Contains($"'update to {newer}' tries it again", StringComparison.Ordinal) && !failure.Contains("update accept", StringComparison.Ordinal), failure);

		// Nothing skipped, and the one asked for is the newest: it didn't start, so it's skipped now - put back as nothing,
		// "Update by itself" installed the same broken version again that night.
		Type uc = typeof(GamerFarm.Core.UpdateCheck);
		bool Skips(string tag) => (bool) uc.GetMethod("IsSkipped", AnyStatic)!.Invoke(null, [tag])!;
		uc.GetField("_autoTriedAt", AnyStatic)!.SetValue(null, DateTime.MinValue);
		GamerFarm.Core.UpdateCheck.Skipped = null;
		if (swapped?.Environment["NF_WORK"] is { Length: > 0 } firstWork) {
			TestTemp.Gone(firstWork);   // the first try's work folder - the swap that would have removed it never ran
		}
		swapped = null;
		going = await GamerFarm.Core.SelfUpdate.ApplyAsync(CancellationToken.None, toVersion: newer);
		su.GetField("_busy", AnyStatic)!.SetValue(null, 0);
		su.GetField("_handedOver", AnyStatic)!.SetValue(null, false);
		foreach (string left in new[] { "updated.txt", "update-verify.txt", "update-notes.txt" }) {
			File.Delete(Path.Combine(state, left));
		}

		File.WriteAllText(Path.Combine(state, "update-failed.txt"), "crashed " + swapped?.Environment["NF_TAG"]);
		GamerFarm.Core.SelfUpdate.AnnounceIfJustUpdated();
		DateTime tried = (DateTime) uc.GetField("_autoTriedAt", AnyStatic)!.GetValue(null)!;
		Check("update to the newest, nothing skipped, didn't start: it's skipped now - not put in by itself that night",
			(going == null) && Skips("v" + newer), $"{going} | {GamerFarm.Core.UpdateCheck.Skipped ?? "null"}");
		Check("update to the newest that didn't start: noted as a failed install, so the night's retry waits",
			DateTime.UtcNow - tried < TimeSpan.FromMinutes(1), tried.ToString("O"));

		// A skip of an older version is no reason to leave this one open: it's the one that didn't start.
		GamerFarm.Core.UpdateCheck.Skipped = "v0.0.1";
		File.WriteAllText(Path.Combine(state, "update-failed.txt"), "crashed to:" + newer);
		GamerFarm.Core.SelfUpdate.AnnounceIfJustUpdated();
		Check("update to a newer version that didn't start, an older one skipped: this one is skipped instead",
			Skips("v" + newer), GamerFarm.Core.UpdateCheck.Skipped ?? "null");
		uc.GetField("_autoTriedAt", AnyStatic)!.SetValue(null, DateTime.MinValue);
	} finally {
		Environment.SetEnvironmentVariable("GAMERFARM_UPDATE_FEED", null);
		stopServing.Cancel();
		listener.Stop();
		startP.SetValue(null, startBefore);
		exitP.SetValue(null, exitBefore);
		GamerFarm.Core.SelfUpdate.Fleet = fleetBefore;
		GamerFarm.Core.UpdateCheck.Skipped = skippedBefore;
		su.GetField("_busy", AnyStatic)!.SetValue(null, 0);
		su.GetField("_handedOver", AnyStatic)!.SetValue(null, false);
		if (swapped?.Environment["NF_WORK"] is { Length: > 0 } work) {
			try {
				Directory.Delete(work, true);
			} catch (IOException) {
			}
		}
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}
}

// ── secrets in what's typed, one table: the log line, the reply and the up arrow, then chat, replies and the scrubber ──────
// An allowlist, not a guess at what looks secret: a command it knows shows only its secret slots masked, a word that is no
// command shows nothing of itself ("(not a command)"), and free text keeps everything but what is surely a secret.
internal static async Task Block213Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	GamerFarm.Core.BotManager? host = Commands.Host;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-secrets-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		bots["alt"] = new GamerFarm.Core.Bot("alt", new GamerFarm.Config.BotConfig());
		bots["kylro"] = new GamerFarm.Core.Bot("kylro", new GamerFarm.Config.BotConfig { SteamLogin = "kylrologin" });
		bots["robo"] = new GamerFarm.Core.Bot("robo", new GamerFarm.Config.BotConfig { SteamLogin = "ROBOLOGIN2024NAME" });
		bots["FARMBOT2024ALPHA"] = new GamerFarm.Core.Bot("FARMBOT2024ALPHA", new GamerFarm.Config.BotConfig());
		Commands.Host = mgr;
		MethodInfo exchange = typeof(Commands).GetMethod("ExchangeLines", BindingFlags.NonPublic | BindingFlags.Static)!;
		List<string> Logged(string line, string reply) => (List<string>) exchange.Invoke(null, ["window", line, reply])!;
		static string Shown(string s) => s.Replace("\t", "<tab>").Replace("\u00a0", "<nbsp>");
		static string[] Spaced(string s) => s.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries);

		// Each row: what was typed, the line the log (and the window, the chats, the dashboard) shows, whether the reply may say
		// it back, and whether the up arrow keeps it. A row that may not be said back: no piece of it the log line hides may be in
		// the reply - the real one for a word that is no command (it runs nothing), else a reply that says the whole line back.
		List<(string Group, string Line, string Log, bool Echo, bool Kept)> rows = [];
		void Row(string group, string line, string log, bool echo, bool kept) => rows.Add((group, line, log, echo, kept));
		void Plain(string group, string line) => Row(group, line, line.Trim(), true, true);
		void Hidden(string group, string line, string log) => Row(group, line, log, false, false);

		// ── passwords: alone, after 'answer', in a secret setting, on the end of 'add' - in every shape six reviews found ──
		string[] passwords = [
			"hunter2", "Summer2024", "!Summer2024", "#Hunter2!", "$ecret99", "!Pause1", "#Trade1", "@Start1", "!Level9", "!Hours7", "!Help1", "!Value1", "~Queue1",
			".Cards1", "-Stats1", "!Point5", "%Match1", "Help@123", "Backup@2024", "Update@2024", "Start@123", "Dark@2024", "Status@2024", "Stats@2024", "Trade@2024",
			"Admin@123", "P@ssw0rd", "!P@ssw0rd", "!Ca$h2024", "Pause!2024", "letmein", "Status1", "pause1", "pa ss word", "correct horse battery staple",
			"\"quoted pass\"", "ÄÖÜpass1", "密码123456", "-dashpass", "--long-dashed-password-123", "ABCDEFGHIJKLMNOPQ", "Answer@1", "status@Hunter2", "!status@Hunter2",
			"/Help@123", ".Pause1", "Trade1!", "Q1w2e3r4", "qwerty123", "1234567890", "!12345", "#2fa99", "set@bot", "Set@2024", "Log@1234", "Web@2024", "Link@2024",
			"Guard@2024", "Wallet@99", "Setup@2024", "Remote@1", "Light@2024", "Who@2024", "Q@2024", "s@cret12", "h@ckme22", "add@2024", ":hunter2", "$ecret99 more",
			"answer@hunter2", "S@mantha1 x", "h@ppy2024", "q@wsx123", "Summer2024!", "abcdefghijklmnopq",
		];

		foreach (string p in passwords) {
			string stars = string.Join(' ', Spaced(p).Select(static _ => "***"));
			Hidden("password alone", p, "(not a command)");
			Hidden("password", "answer " + p, "answer ***");
			Hidden("password", "answer\t" + p, "answer ***");
			Hidden("password", "answer:" + p, "(not a command)");
			Hidden("password", "/answer " + p, "/answer ***");
			Hidden("password", "!answer " + p, "!answer ***");
			Hidden("password", "anwser " + p, "anwser ***");
			Hidden("password", "answr " + p, "answr ***");
			Hidden("password", "set alt SteamPassword " + p, "set alt SteamPassword ***");
			Hidden("password", "set alt SteamPassword=" + p, "set alt SteamPassword ***");
			Hidden("password", "set alt steampassword " + p, "set alt steampassword ***");
			Hidden("password", "set alt SteamPasword " + p, "set alt (not a setting)");
			Hidden("password", "sett alt SteamPassword " + p, "sett ***");
			Hidden("password", "set alt \"SteamPassword\" " + p, "set alt SteamPassword ***");
			Hidden("password", "/set alt SteamPassword " + p, "/set alt SteamPassword ***");
			Hidden("password", "/set@nocatbot alt SteamPassword " + p, "(not a command)");
			Hidden("password", "set all SteamPassword " + p, "set all SteamPassword ***");
			Hidden("password", "set WebPassword " + p, "set WebPassword ***");
			Hidden("password", "set WebProxyPassword " + p, "set WebProxyPassword ***");
			Hidden("password", "set alt SteamParentalCode " + p, "set alt SteamParentalCode ***");
			Hidden("password", "add newbot newlogin " + p, "add newbot newlogin " + stars);
			Hidden("password", "add newbot newlogin human " + p, "add newbot newlogin human " + stars);
			Hidden("password", "ad newbot newlogin " + p, "(not a command)");
			Hidden("password", "add\talt\tlogin\t" + p, "add alt login " + stars);
			Hidden("password", "add	alt	login	" + p, "add alt login " + stars);
		}

		// ── Steam Guard codes, alone and answered ──
		foreach (string g in (string[]) ["B2C4D", "b2c4d", "XK7QR", "23456", "GHJKM", "/B2C4D"]) {
			Hidden("guard code", g, "(not a command)");
			Hidden("guard code", "answer " + g, "answer ***");
			Hidden("guard code", "/answer " + g, "/answer ***");
		}

		// ── product keys: alone, after 'redeem' in every way it's typed, and in another command ──
		string[] keys = [
			"AAAAA-BBBBB-CCCCC", "ABCDE-FGHIJ-KLMNO-PQRST-UVWXY", "AB3DEFG7HJKLM2P", "abcde-fghij-klmno", "AAAA-BBBB-CCCC-DDDD", "AAAAABBBBBCCCCC", "abcdefghijklmnopq",
			"Ab3dE6gH9jKlMn0p", "AB-CDEFGHIJKLMNOP", "ab-cdefghijklmnop", "A-B-C-D-EFGHIJKLMNOPQ", "AAAAA--BBBBB-CCCCC", "-AAAAABBBBBCCCCC", "AAAAABBBBBCCCCC-",
			"AAAAA-BBBBB-CCCCC-DDDDD-EEEEE", "ab3de-fg4ij-kl5no", "Abcde-Fghij-Klmno", "aaaa-bbbb-cccc-dddd", "AB3DE-FG4IJ-KL5NO-PQ", "ABCDEFGHIJKLMNOPQRSTUVWXYZABCD",
			"ABCDE-12345-FGHIJ", "1AAAA-2BBBB-3CCCC", "ÄBCDE-FGHIJ-KLMNO", "AAAAA_BBBBB_CCCCC", "AAAAA2BBBBBCCCC",
		];
		// Surely a key wherever it is: a digit in it, in Steam's dashed fives or a run of 15 to 25 (small letters: digits in two places).
		HashSet<string> surely = ["AB3DEFG7HJKLM2P", "Ab3dE6gH9jKlMn0p", "ab3de-fg4ij-kl5no", "ABCDE-12345-FGHIJ", "1AAAA-2BBBB-3CCCC", "AAAAA2BBBBBCCCC"];

		foreach (string k in keys) {
			string asKey = GamerFarm.Core.Redeeming.LooksLikeKey(k) ? "[key]" : "***";
			Hidden("key alone", k, "(not a command)");
			Hidden("key alone", k + ",", "(not a command)");
			Hidden("key alone", "\"" + k + "\"", "(not a command)");
			Hidden("key alone", "(" + k + ")", "(not a command)");
			Hidden("key alone", k + " AB3DEFG7HJKLM2Q", "(not a command)");
			Hidden("redeem", "redeem " + k, "redeem " + asKey);
			Hidden("redeem", "redeem alt " + k, "redeem alt " + asKey);
			Hidden("redeem", "redeem AB3DEFG7HJKLM2Q " + k, "redeem [key] " + asKey);
			Hidden("redeem", "/redeem " + k, "/redeem " + asKey);
			Hidden("redeem", "/redeem@nocatbot alt " + k, "(not a command)");
			Hidden("redeem", "redeem\t" + k, "redeem " + asKey);
			Hidden("redeem", "redem " + k, "redem ***");
			Hidden("redeem", "redee " + k, "redee ***");

			if (surely.Contains(k)) {
				Hidden("key in another command", "gamename alt " + k, "gamename alt [key]");
			} else {
				Plain("key-like name in another command", "gamename alt " + k);
			}
		}

		Hidden("redeem", "redeem alt AAAA-BBBB-CCCC", "redeem alt ***");
		Hidden("redeem", "redeem AAAAABBBBBCCCCC DDDDDEEEEEFFFFF", "redeem [key] [key]");
		Hidden("redeem", "redeem hunter2", "redeem ***");
		Hidden("redeem", "redeem AAAAAA-BBBBBB-CCCCCC", "redeem [key]");
		Plain("redeem", "redeem C:\\keys\\batch.txt");

		// ── secret settings in every way the key is written, and proxies with a password typed into the address ──
		const string token = "123456789:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
		Hidden("set", "set new SteamPasword hunter2", "set (not a setting)");
		Hidden("set", "set alt SteamPasword hunter2", "set alt (not a setting)");
		Hidden("set", "set hunter2", "set (not a setting)");
		Hidden("set", "set alt hunter2", "set alt (not a setting)");
		Hidden("set", "set \"hunter2\"", "set (not a setting)");
		Hidden("set", "set WebPassword=hunter2", "set WebPassword ***");
		Hidden("set", "set WebPassword \"hunter2\"", "set WebPassword ***");
		Hidden("set", "set WebPassword=hunter2 x", "set WebPassword ***");
		Hidden("set", "set new SteamPassword:hunter2", "set new SteamPassword ***");
		Hidden("set", $"set TelegramBotTokn {token}", "set (not a setting)");
		Hidden("set", $"set TelegramBotToken {token}", "set TelegramBotToken ***");
		Hidden("set", "set DiscordBotToken MTA5ODc2.discordbot.token-value", "set DiscordBotToken ***");
		Hidden("set", "set new SharedSecret c2hhcmVkc2VjcmV0eA==", "set new SharedSecret ***");
		Hidden("set", "set new SteamPassword\thunter2", "set new SteamPassword ***");
		Hidden("set", "set new SteamPassword\u00a0hunter2", "set new SteamPassword ***");
		Hidden("set", "set \"WebPassword\" hunter2", "set WebPassword ***");
		Hidden("set", "set WebPasword=hunter2", "set (not a setting)");
		Hidden("set", "set WebPasword hunter2", "set (not a setting)");
		Hidden("set", "/set WebPassword abc def", "/set WebPassword ***");
		Hidden("set", "set robo SteamPassword=hunter2xyz extra", "set robo SteamPassword ***");
		Hidden("set", "set robo \"SteamPassword:hunter2\" x", "set robo SteamPassword ***");
		Hidden("set", "set\tWebPassword\thunter2", "set WebPassword ***");
		Hidden("set", "set Theme hunter2", "set (not a setting)");
		Hidden("set", "set alt GameName meet me at 10:30@lunch", "set alt (not a setting)");
		Hidden("proxy", "set WebProxy robouser:hunter2@proxyhost", "set WebProxy http://proxyhost:80");
		Hidden("proxy", "set WebProxy 123456:hunter2@proxyhost:8080", "set WebProxy http://proxyhost:8080");
		Hidden("proxy", "set WebProxy http://:hunter2@proxyhost:8080", "set WebProxy http://proxyhost:8080");
		Hidden("proxy", "set WebProxy http://robo@mail.com:hunter2@proxyhost:8080", "set WebProxy ***");
		Hidden("proxy", "set WebProxy http://robouser:hun'ter2@proxyhost:8080", "set WebProxy http://proxyhost:8080");
		Hidden("proxy", "set WebProxy socks5://robouser:hunter2@proxyhost:1080", "set WebProxy socks5://proxyhost:1080");
		Hidden("proxy", "set WebProxy=robouser:hunter2@proxyhost:8080", "set WebProxy http://proxyhost:8080");
		Hidden("proxy", "set WebProxy user:hunter2@proxyhost:notaport", "set WebProxy ***");
		Hidden("proxy", "set alt AccountProxy robouser:hunter2@proxyhost", "set alt AccountProxy http://proxyhost:80");
		Hidden("proxy", "set alt AccountProxy robouser:hunter2@[::1]:8080", "set alt AccountProxy http://[::1]:8080");
		Hidden("proxy", "set WebProxy \"robouser:hunter2@proxyhost:8080\"", "set WebProxy http://proxyhost:8080");
		Hidden("proxy", "set alt AccountProxy 'robouser:hunter2@proxyhost:8080'", "set alt AccountProxy http://proxyhost:8080");
		Plain("proxy", "set WebProxy http://proxyhost:8080");
		Plain("proxy", "set alt AccountProxy socks5://10.0.0.2:1080");

		// ── Telegram's '/command@bot': the bot's name comes off on the Telegram path only (below) - anywhere else the '@' is
		// part of the word, and a password ending in "bot" is no command with a bot's name on it ──
		Hidden("telegram @", "/status@nocatbot", "(not a command)");
		Hidden("telegram @", "/pause@gamerfarmbot alt 30", "(not a command)");
		Hidden("telegram @", "/pause@mybot alt 30", "(not a command)");
		Hidden("telegram @", "/guard@GamerFarm_Bot alt", "(not a command)");
		Hidden("telegram @", "/answer@nocatbot hunter2", "(not a command)");
		Hidden("telegram @", "status@bot", "(not a command)");
		Hidden("telegram @", "s@cretbot", "(not a command)");
		Hidden("telegram @", "S@cretRobot", "(not a command)");

		// ── a word that is no command: one typo off a command's name is shown and kept, unless what follows may be a secret ──
		Row("one typo off", "stauts", "stauts", false, true);
		Row("one typo off", "satus", "satus", false, true);
		Row("one typo off", "pasue alt", "pasue ***", false, true);
		Row("one typo off", "!stauts", "!stauts", false, true);
		Row("one typo off", "stat alt", "stat ***", false, true);
		Row("one typo off", "wallt", "wallt", false, true);
		Row("one typo off", "2af", "2af", false, true);
		Hidden("one typo off", "2fa9", "(not a command)");
		Hidden("one typo off", "ans hunter2", "ans ***");
		Hidden("one typo off", "sett WebPassword hunter2", "sett ***");
		Hidden("one typo off", "redem AAAAABBBBBCCCCC", "redem ***");
		Hidden("one typo off", "redem abcdefghijklmnopq", "redem ***");
		Hidden("one typo off", "gamenam alt AB3DEFG7HJKLM2P", "gamenam ***");
		Hidden("not a command", ".status", "(not a command, nearest 'status')");
		Hidden("not a command", "\"status\"", "(not a command, nearest 'status')");
		Hidden("not a command", ".status alt", "(not a command, nearest 'status')");
		Hidden("not a command", ".stauts alt", "(not a command, nearest 'status')");
		Hidden("not a command", "set: WebPassword hunter2", "(not a command, nearest 'set')");
		Hidden("not a command", "!answer:hunter2", "(not a command)");
		Hidden("not a command", "ad robo login hunter2", "(not a command)");
		Hidden("not a command", "hunter", "(not a command, nearest 'hunt')");
		Hidden("not a command", "! hunter2", "(not a command)");
		Hidden("not a command", "hello there", "(not a command, nearest 'tells')");
		Hidden("not a command", "correct horse", "(not a command)");

		// ── ordinary lines: as typed, said back as typed, kept for the up arrow ──
		foreach (string line in (string[]) [
			"set alt HourTargets 730:100@2026-12-01", "set alt HourTargets \"730:100@2026-12-01, 440:50\"", "set alt HourTargets 730:100@2026-12-01,440:50@2027-01-01",
			"set alt HourTargets 730:100@2026-12-01T10:00", "set alt HourTargets tf2:100@2026-12-01", "pause alt 12:34", "pause kylro 30", "/pause kylro", "!status", "!status alt",
			"owns appid:440", "add newbot robologin2024name human", "add alt3 Login2024user99 robot", "add newbot qr", "add newbot newlogin robot", "set alt SteamLogin robologin2024name", "set alt SteamLogin Login2024user99", "set alt SteamLogin=Login2024user99",
			"set alt SteamLogin ROBOLOGIN2024NAME", "status robo", "status kylrologin", "status FARMBOT2024ALPHA", "persona alt ROBOLOGIN2024NAME",
			"joingroup alt gamerfarmofficialgroup2024", "joingroup alt https://steamcommunity.com/groups/gamerfarmofficial2024", "joingroup alt steam-cards-trade",
			"joingroup alt https://steamcommunity.com/groups/steam-cards-trade", "joingroup alt idle-games-group", "joingroup alt groups/run",
			"set GroupsToJoin steam-cards-trade", "set alt CustomGameName steam-cards-trade", "set alt CustomGameName PLAYERUNKNOWNS-BATTLEGROUNDS",
			"set alt CustomGameName meet 10:30@home", "set alt CustomGameName x", "set alt Notes nocat-farms-group is ours", "set alt Notes mailto:someone@example.com",
			"set WebPublicAddress https://farm.example.com:8443", "set new FarmCards on", "set DailyReportHour=8",
			"gamename alt NightRaid2024Edition", "gamename alt NIGHTRAID ULTIMATE EDITION", "gamename alt Counter-Strike 2", "gamename alt Hello-Neighbor-Hide-and-Seek",
			"gamename alt Grand Theft Auto V", "gamename alt S.T.A.L.K.E.R. 2", "gamename alt Half-Life: Alyx", "gamename alt NieR:Automata", "gamename alt a b",
			"gamename alt super-happy-funny-games", "gamename alt PLAYERUNKNOWNS-BATTLEGROUNDS", "gamename alt WARHAMMER-40000-DARKTIDE", "gamename alt BOOSTER-PACK-CARDS",
			"gamename alt Party@Home: 10:30", "gamename alt Ratio 3:1@arena:2", "gamename alt user:pass@host:port is a joke", "gamename alt DESKTOP-ABC1234",
			"gamename alt STEAM-SUMMER-SALE-2024", "gamename alt XCOM2-WAR-OF-CHOSEN", "gamename alt CALL-OF-DUTY-WW2", "gamename alt C:\\Games\\Portal2",
			"trade accept alt 71234567890123456", "status 76561190000000001", "play alt 730 440 570", "hours alt", "status", "status alt", "status\talt", "dlcach alt",
			"persona alt reap. @ home", "persona alt someone@example.com", "persona alt Ca$h", "nickname alt Mr. Smith", "notify test", "log 100", "2fa", "guard alt",
			"import asf C:\\asf\\config", "update file C:\\Downloads\\gamer.farm.zip", "redeem", "redeem alt", "answer",
		]) {
			Plain("ordinary", line);
		}

		Dictionary<string, List<string>> wrong = [];

		foreach ((string group, string line, string log, bool echo, bool kept) in rows) {
			List<string> problems = wrong.TryGetValue(group, out List<string>? had) ? had : wrong[group] = [];
			string logged = Commands.LineForLog(line);
			bool keptNow = !Commands.HoldsSecret(line);
			// The command word as the log reads it: '/set@nocatbot' is no command outside Telegram, 's@cret12' isn't 's'.
			string first = Spaced(line).FirstOrDefault() ?? "";
			bool known = Commands.Resolve(first) != null;
			// A word that is no command runs nothing, so its real reply is asked for. A command is only asked to say the line back.
			string reply = known ? "you typed: " + line : await Commands.RunAsync(mgr, line);
			List<string> replyLogged = Commands.ReplyForLog(line, reply);
			List<string> both = [.. Logged(line, reply), known ? string.Join(" | ", replyLogged) : reply, Commands.MessageForLog("/" + line.TrimStart('/', '!'))];

			if (logged != log) {
				problems.Add($"'{Shown(line)}' logged as '{Shown(logged)}', not '{Shown(log)}'");
			}

			if (keptNow != kept) {
				problems.Add($"'{Shown(line)}' {(keptNow ? "kept" : "not kept")} for the up arrow");
			}

			if (echo && (!known || !replyLogged.SequenceEqual([reply.Trim()]))) {
				problems.Add($"'{Shown(line)}': the reply isn't said back as typed: {string.Join(" | ", replyLogged)}");
			}

			// Whatever the log line hides - every piece of the line, cut at gaps and marks, that it doesn't show - is in no reply.
			if (!echo) {
				char[] cuts = [' ', '\t', '\u00a0', '=', ':', '@', '/', '"', '\'', ',', '.', '(', ')', '!', '#', '$', '%', '~', '-', ';'];
				string[] logPieces = log.Split(cuts, StringSplitOptions.RemoveEmptyEntries);
				IEnumerable<string> secret = line.Split(cuts, StringSplitOptions.RemoveEmptyEntries)
					.Where(w => (w.Length >= 3) && !logPieces.Contains(w, StringComparer.OrdinalIgnoreCase) && (Commands.Resolve(w) == null));

				foreach (string piece in secret) {
					// As a word of its own: 'word' of a password 'pa ss word' is in 'SteamPassword' anyway.
					var alone = new System.Text.RegularExpressions.Regex($@"(?<![\p{{L}}\p{{Nd}}]){System.Text.RegularExpressions.Regex.Escape(piece)}(?![\p{{L}}\p{{Nd}}])",
						System.Text.RegularExpressions.RegexOptions.IgnoreCase);

					if (both.FirstOrDefault(alone.IsMatch) is { } said) {
						problems.Add($"'{Shown(line)}': '{piece}' is in '{Shown(said)}'");

						break;
					}
				}
			}
		}

		foreach ((string group, List<string> problems) in wrong) {
			Check($"secrets table, {group}: {rows.Count(r => r.Group == group)} lines - the log line, the reply and the up arrow as each says", problems.Count == 0,
				string.Join(" || ", problems.Take(8)) + (problems.Count > 8 ? $" || ... {problems.Count - 8} more" : ""));
		}

		// The reply to a word that is no command: never the word, and a command that's near it named.
		Check("not a command: the reply never says the word, and names a command 1 or 2 typos off",
			(await Commands.RunAsync(mgr, ".status") == "That's not a command - did you mean 'status'?")
			&& (await Commands.RunAsync(mgr, "s@cret12") == "That's not a command - 'help' lists them.")
			&& (await Commands.RunAsync(mgr, "satsu") == "That's not a command - did you mean 'status'?")
			&& (await Commands.RunAsync(mgr, "the") == "That's not a command - 'help' lists them."),
			$"{await Commands.RunAsync(mgr, ".status")} / {await Commands.RunAsync(mgr, "s@cret12")} / {await Commands.RunAsync(mgr, "the")}");
		Check("not a command: the command word for the log is '(not a command)', not the word typed",
			(Commands.CommandForLog("hunter2 x") == "(not a command)") && (Commands.CommandForLog("answer\thunter2") == "answer") && (Commands.CommandForLog("pasue alt") == "pasue"));

		// ── chat: a Steam message that is no command stays readable, only what is surely a secret masked ──
		List<string> chatWrong = [];

		foreach ((string said, string want) in (ValueTuple<string, string>[]) [
			("meet at 10:30@home", "meet at 10:30@home"), ("see you at 12:34", "see you at 12:34"), ("mailto:someone@example.com", "mailto:someone@example.com"),
			("mail me at someone@example.com", "mail me at someone@example.com"), ("appid:440 is TF2", "appid:440 is TF2"),
			("CONGRATULATIONS on level 50", "CONGRATULATIONS on level 50"), ("NightRaid2024Edition is out", "NightRaid2024Edition is out"),
			("join steamcommunity.com/groups/gamerfarmofficial2024 please", "join steamcommunity.com/groups/gamerfarmofficial2024 please"),
			("gg wp", "gg wp"), ("lol that was CRAZY", "lol that was CRAZY"), ("trade me your BOOSTER-PACK-CARDS", "trade me your BOOSTER-PACK-CARDS"),
			("check https://store.steampowered.com/app/1091500/Cyberpunk_2077/", "check https://store.steampowered.com/app/1091500/Cyberpunk_2077/"),
			("steam-cards-trade group?", "steam-cards-trade group?"), ("join steam-cards-trade please", "join steam-cards-trade please"),
			("got PLAYERUNKNOWNS-BATTLEGROUNDS today", "got PLAYERUNKNOWNS-BATTLEGROUNDS today"), ("it costs $4.99 @ 10:30", "it costs $4.99 @ 10:30"),
			("user:me@host:8080 lol", "user:me@host:8080 lol"), ("ratio 3:1@arena:2", "ratio 3:1@arena:2"), ("my steamid is 76561190000000001", "my steamid is 76561190000000001"),
			("add me: idler240fps", "add me: idler240fps"), ("ok see u @ 9:30 at home:door", "ok see u @ 9:30 at home:door"), ("the code word is HORSE", "the code word is HORSE"),
			("https://youtube.com/watch?v=dQw4w9WgXcQ", "https://youtube.com/watch?v=dQw4w9WgXcQ"), ("I got LVL100 BADGE today", "I got LVL100 BADGE today"),
			("lmao WHATTHEHELLISGOINGON", "lmao WHATTHEHELLISGOINGON"), ("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "ABCDEFGHIJKLMNOPQRSTUVWXYZ"),
			("WOOOOOOOOOOOOOOOOOOW", "WOOOOOOOOOOOOOOOOOOW"), ("GGGGGGGGGGGGGGGGGG", "GGGGGGGGGGGGGGGGGG"), ("nice-to-meet-you", "nice-to-meet-you"),
			("happy-happy-happy", "happy-happy-happy"), ("BHGKM is a word", "BHGKM is a word"), ("price 23456 coins", "price 23456 coins"), ("my code 73245 lol", "my code 73245 lol"),
			("got abcde-fghij-klmno from a friend", "got abcde-fghij-klmno from a friend"), ("AAAAA-BBBBB-CCCCC", "AAAAA-BBBBB-CCCCC"),
			// surely a secret
			("got AB3DEFG7HJKLM2P from a friend", "got [key] from a friend"), ("got ab3de-fg4ij-kl5no ok", "got [key] ok"), ("ABCDE-12345-FGHIJ", "[key]"),
			("key Ab3dE6gH9jKlMn0p", "key [key]"), ("got AAAAA2BBBBBCCCC from a friend", "got [key] from a friend"), ("HAHAHAHAHAHAHAHAHA2", "[key]"),
			("B2C4D", "*****"), ("code is XK7QR", "code is *****"), ("alt          B2C4D  (12s left)", "alt          *****  (12s left)"),
			("old: BCDFG   (25s left)", "old: *****   (25s left)"), ("kylro        23456   (25s left)", "kylro        *****   (25s left)"),
			("proxy http://robouser:hunter2@proxyhost:8080", "proxy http://[hidden]@proxyhost:8080"),
			("https://steamcommunity.com/tradeoffer/new/?partner=12345&token=AbCdEfGh", "https://steamcommunity.com/tradeoffer/new/?partner=12345&token=[hidden]"),
			("https://discord.com/api/webhooks/123456789012345678/abcDEF123-_ghiJKL456", "https://discord.com/api/webhooks/123456789012345678/[hidden]"),
			// a command typed in a chat is masked as a command is
			("/answer hunter2", "/answer ***"), ("!set alt SteamPassword hunter2", "!set alt SteamPassword ***"), ("/redeem AAAAABBBBBCCCCC", "/redeem [key]"),
			("/hunter2", "(not a command)"), ("!status alt", "!status alt"),
		]) {
			if (Commands.MessageForLog(said) != want) {
				chatWrong.Add($"'{said}' -> '{Commands.MessageForLog(said)}'");
			}
		}

		Check("secrets table, chat: a message is as said, but for a key with a digit, a Guard code, a proxy password after a scheme, a token", chatWrong.Count == 0, string.Join(" || ", chatWrong));

		// ── replies: as said, but for 2fa's codes, redeem's key, what the line hid, and the scrubber's tokens ──
		List<string> replyWrong = [];

		foreach ((string line, string reply, string want) in (ValueTuple<string, string, string>[]) [
			("set alt HourTargets 730:100@2026-12-01", "HourTargets on alt is now 730:100@2026-12-01", "HourTargets on alt is now 730:100@2026-12-01"),
			("status", "robo signed in as ROBOLOGIN2024NAME, FARMBOT2024ALPHA is farming", "robo signed in as ROBOLOGIN2024NAME, FARMBOT2024ALPHA is farming"),
			("offers", "offer 71234567890123456 from 76561190000000001", "offer 71234567890123456 from 76561190000000001"),
			("gamename alt NightRaid2024Edition", "alt now shows NightRaid2024Edition", "alt now shows NightRaid2024Edition"),
			("joingroup alt steam-cards-trade", "alt joined steam-cards-trade", "alt joined steam-cards-trade"),
			("status", "alt  playing Hello-Neighbor-Hide-and-Seek", "alt  playing Hello-Neighbor-Hide-and-Seek"),
			("status", "alt  playing STEAM-SUMMER-SALE-2024", "alt  playing STEAM-SUMMER-SALE-2024"), ("status", "farming CALL-OF-DUTY-WW2", "farming CALL-OF-DUTY-WW2"),
			("value", "alt  BOOSTER-PACK-CARDS  12.34", "alt  BOOSTER-PACK-CARDS  12.34"), ("level", "alt is level 100, 23456 xp", "alt is level 100, 23456 xp"),
			("2fa", "alt  PANIC", "alt  PANIC"), ("status", "alt playing Counter-Strike 2, 1234.5h", "alt playing Counter-Strike 2, 1234.5h"),
			("log", "12:34:56 INFO  alt  connected via 10.0.0.2:8080", "12:34:56 INFO  alt  connected via 10.0.0.2:8080"),
			("log", "12:34:56 INFO  alt  proxy http://proxyhost:8080", "12:34:56 INFO  alt  proxy http://proxyhost:8080"),
			("status", "listing 1234567890123456789", "listing 1234567890123456789"),
			("redeem alt AB3DEFG7HJKLM2P", "  alt          OK - Portal 2 (package 12345)", "  alt          OK - Portal 2 (package 12345)"),
			("redeem alt AB3DEFG7HJKLM2P", "  alt          already owned: Counter-Strike-Global-Offensive", "  alt          already owned: Counter-Strike-Global-Offensive"),
			("redeem alt AB3DEFG7HJKLM2P", "  alt          activated: TheElderScrollsVSkyrim", "  alt          activated: TheElderScrollsVSkyrim"),
			// hidden
			("2fa", "Steam Guard codes (they change every 30 seconds):", "Steam Guard codes (they change every 30 seconds):"),
			("2fa", "  new          K7B2X   (12s left)", "  new          *****   (12s left)"), ("guard new", "new: CR4TF   (9s left)", "new: *****   (9s left)"),
			("2fa", "alt          GHJKM  (12s left)", "alt          *****  (12s left)"),
			("redeem ABCDE-FGHIJ-KLMNO", "ABCDE-FGHIJ-KLMNO: activated on new", "[key]: activated on new"),
			("redeem alt abcdefghijklmnopq", "abcdefghijklmnopq", "[key]"),
			("redeem", "AAAAA-BBBBB-CCCCC\n  alt          activated (Portal 2)", "[key] |   alt          activated (Portal 2)"),
			("redeem", "'aaaaabbbbbccccc' doesn't look like a Steam key", "'[key]' doesn't look like a Steam key"),
			("redeem hunter2", "There's no account called 'hunter2', and it isn't a key either", "There's no account called '***', and it isn't a key either"),
			("set WebProxy robouser:hunter2@proxyhost:8080", "WebProxy = robouser:hunter2@proxyhost:8080", "WebProxy = http://proxyhost:8080"),
			("set alt SteamPasword hunter2", "There's no per-account setting called 'SteamPasword'", "There's no per-account setting called '***'"),
			("set WebProxy \"robouser:hunter2@proxyhost:8080\"", "WebProxy = robouser:hunter2@proxyhost:8080", "WebProxy = http://proxyhost:8080"),
			("set hunter2", "There's no setting called 'hunter2'", "There's no setting called '***'"),
			("add alt altlogin MyPassw0rd", "Added 'alt' - it asks for MyPassw0rd", "Added 'alt' - it asks for ***"),
			("status", "got AB3DEFG7HJKLM2P in a message", "got [key] in a message"),
			("log 5", "GET /api?access_token=eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.sig", "GET /api?access_token=[hidden]"),
			("notify link", "open https://t.me/nftestbot?start=0123456789abcdef", "open https://t.me/nftestbot?start=[hidden]"),
		]) {
			string got = string.Join(" | ", Commands.ReplyForLog(line, reply));

			if (got != want) {
				replyWrong.Add($"'{line}': '{Shown(reply)}' -> '{Shown(got)}'");
			}
		}

		Check("secrets table, replies: as said, but for 2fa's codes, the key redeem was given, what the line hid and the tokens", replyWrong.Count == 0, string.Join(" || ", replyWrong));

		// ── a proxy with a password typed into it: 'set' and 'config' say where it goes, never the password ──
		const string proxied = "bob:s3cret@10.0.0.5:3128";
		List<string> proxySaid = [
			await Commands.RunAsync(mgr, "set WebProxy " + proxied), await Commands.RunAsync(mgr, "config all"),
			await Commands.RunAsync(mgr, "set alt AccountProxy " + proxied), await Commands.RunAsync(mgr, "config alt all"),
			await Commands.RunAsync(mgr, "set alt AccountProxy"), await Commands.RunAsync(mgr, "set WebProxy \"" + proxied + "\""),
		];
		Check("proxy: 'set' and 'config' say where it goes, never the password typed into it - and it's saved as typed",
			(mgr.Global.WebProxy == proxied) && (bots["alt"].Cfg.AccountProxy == proxied) && proxySaid.All(static s => !s.Contains("s3cret", StringComparison.Ordinal))
			&& proxySaid.All(static s => s.Contains("http://10.0.0.5:3128", StringComparison.Ordinal)), string.Join(" || ", proxySaid));

		// The dashboard: sent without it, and a page that sends that back unchanged - with a Base or without - keeps the real one.
		var web = new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = null, PropertyNameCaseInsensitive = true };
		MethodInfo redact = typeof(GamerFarm.Web.WebHost).GetMethod("Redact", BindingFlags.NonPublic | BindingFlags.Static)!;
		MethodInfo savePage = typeof(GamerFarm.Web.WebHost).GetMethod("SaveFromPage", BindingFlags.NonPublic | BindingFlags.Static)!;
		MethodInfo saveBotPage = typeof(GamerFarm.Web.WebHost).GetMethod("SaveBotFromPage", BindingFlags.NonPublic | BindingFlags.Static)!;
		var pageGlobal = (GamerFarm.Config.GlobalConfig) redact.MakeGenericMethod(typeof(GamerFarm.Config.GlobalConfig))
			.Invoke(null, [new GamerFarm.Config.GlobalConfig { WebProxy = proxied }, GamerFarm.Config.Settings.Global, null])!;
		var pageBot = (GamerFarm.Config.BotConfig) redact.MakeGenericMethod(typeof(GamerFarm.Config.BotConfig))
			.Invoke(null, [new GamerFarm.Config.BotConfig { AccountProxy = proxied }, GamerFarm.Config.Settings.Bot, null])!;
		var liveProxy = new GamerFarm.Config.GlobalConfig { WebProxy = proxied, Language = "en" };
		System.Text.Json.Nodes.JsonObject loadedPage = System.Text.Json.JsonSerializer.SerializeToNode(pageGlobal, web)!.AsObject();
		var withBase = (System.Text.Json.Nodes.JsonObject) loadedPage.DeepClone();
		withBase["Language"] = "de";
		withBase["Base"] = loadedPage.DeepClone();
		savePage.Invoke(null, [liveProxy, withBase, web]);
		bool keptWithBase = (liveProxy.WebProxy == proxied) && (liveProxy.Language == "de");
		var noBase = (System.Text.Json.Nodes.JsonObject) loadedPage.DeepClone();
		noBase["Language"] = "fr";
		savePage.Invoke(null, [liveProxy, noBase, web]);
		bool keptNoBase = (liveProxy.WebProxy == proxied) && (liveProxy.Language == "fr");
		var proxyBot = new GamerFarm.Core.Bot("pxbot", new GamerFarm.Config.BotConfig { AccountProxy = proxied });
		saveBotPage.Invoke(null, [proxyBot, new System.Text.Json.Nodes.JsonObject { ["AccountProxy"] = pageBot.AccountProxy, ["Notes"] = "x" }, web]);
		bool keptBot = (proxyBot.Cfg.AccountProxy == proxied) && (proxyBot.Cfg.Notes == "x");
		var edited = (System.Text.Json.Nodes.JsonObject) loadedPage.DeepClone();
		edited["WebProxy"] = "http://newhost:8080";
		savePage.Invoke(null, [liveProxy, edited, web]);
		Check("proxy: the dashboard is sent it without the password, an unchanged page keeps the real one, and it can still be changed there",
			!pageGlobal.WebProxy.Contains("s3cret", StringComparison.Ordinal) && pageGlobal.WebProxy.Contains("10.0.0.5", StringComparison.Ordinal)
			&& !pageBot.AccountProxy.Contains("s3cret", StringComparison.Ordinal) && keptWithBase && keptNoBase && keptBot && (liveProxy.WebProxy == "http://newhost:8080"),
			$"{pageGlobal.WebProxy} / {pageBot.AccountProxy} / {keptWithBase} {keptNoBase} {keptBot} / {liveProxy.WebProxy}");

		// ── 'set' with a word that is no setting: not said back. 'Key=value' and a quoted key are the setting they name ──
		string[] notSettings = [await Commands.RunAsync(mgr, "set hunter2"), await Commands.RunAsync(mgr, "set alt hunter2"), await Commands.RunAsync(mgr, "set alt hunter2 on"),
			await Commands.RunAsync(mgr, "set hunter2 on")];
		Check("set: a word that is no setting isn't said back, and the account named isn't blamed",
			notSettings.All(static s => !s.Contains("hunter2", StringComparison.Ordinal) && !s.Contains("'alt'", StringComparison.Ordinal) && s.StartsWith("That's not a", StringComparison.Ordinal)),
			string.Join(" || ", notSettings));
		string joinedOn = await Commands.RunAsync(mgr, "set alt AcceptFriendRequests=on");
		bool onAfterJoined = bots["alt"].Cfg.AcceptFriendRequests;
		string quotedOff = await Commands.RunAsync(mgr, "set alt \"AcceptFriendRequests\" off");
		string globalJoined = await Commands.RunAsync(mgr, "set DailyReportHour=7");
		Check("set: 'Key=value' and a quoted key are the setting they name, for an account and globally",
			onAfterJoined && !bots["alt"].Cfg.AcceptFriendRequests && joinedOn.StartsWith("alt.AcceptFriendRequests = true", StringComparison.Ordinal) && quotedOff.StartsWith("alt.AcceptFriendRequests = false", StringComparison.Ordinal)
			&& (mgr.Global.DailyReportTime == 7 * 60), $"{joinedOn} / {quotedOff} / {globalJoined}");

		// ── one typo off a command with a digit in its name, or a plugin's: shown, kept, and named in the reply ──
		string[] digitTypos = [await Commands.RunAsync(mgr, "2af")];
		Check("one typo off a command with a digit in it: 'did you mean' names it",
			digitTypos[0] == "That's not a command - did you mean '2fa'?", string.Join(" || ", digitTypos));
		Type pluginHostType = typeof(GamerFarm.Plugins.IPluginHost).Assembly.GetType("GamerFarm.Plugins.Host")!;
		var pluginHosts = (System.Collections.IList) typeof(GamerFarm.Plugins.PluginHost).GetField("Hosts", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
		object nightPlugin = Activator.CreateInstance(pluginHostType, [mgr, "harness-typos"])!;
		((GamerFarm.Plugins.IPluginHost) nightPlugin).AddCommand("nightjob", "", "", static _ => Task.FromResult("ran"));
		pluginHosts.Add(nightPlugin);

		try {
			string pluginTypo = await Commands.RunAsync(mgr, "nigthjob");
			Check("one typo off a plugin's command: shown, kept, and named in the reply",
				(Commands.LineForLog("nigthjob x") == "nigthjob ***") && !Commands.HoldsSecret("nigthjob x") && !Commands.HoldsSecret("nigthjob")
				&& (pluginTypo == "That's not a command - did you mean 'nightjob'?"), $"{Commands.LineForLog("nigthjob x")} / {pluginTypo}");
		} finally {
			pluginHosts.Remove(nightPlugin);
		}

		// ── Telegram's '/command@bot': taken off there, before anything reads the line - and only a bot's name, the connected one when known ──
		Type notifierType = typeof(GamerFarm.Core.Bot).Assembly.GetType("GamerFarm.Core.Notifier")!;
		MethodInfo telegramLine = notifierType.GetMethod("TelegramLine", BindingFlags.NonPublic | BindingFlags.Static)!;
		FieldInfo telegramBot = notifierType.GetField("_botName", BindingFlags.NonPublic | BindingFlags.Static)!;
		string Tg(string s) => (string) telegramLine.Invoke(null, [s])!;
		object? botNameBefore = telegramBot.GetValue(null);
		telegramBot.SetValue(null, "");
		bool anyBot = (Tg("/set@nocatbot alt SteamPassword hunter2") == "/set alt SteamPassword hunter2")
			&& (Commands.LineForLog(Tg("/set@nocatbot alt SteamPassword hunter2")) == "/set alt SteamPassword ***") && (Tg("/status@GamerFarm_Bot") == "/status")
			&& (Tg("s@cretbot") == "s@cretbot") && (Tg("/pause@mybot alt") == "/pause@mybot alt");
		telegramBot.SetValue(null, "@realfarmbot");
		bool ownBot = (Tg("/status@RealFarmBot new") == "/status new") && (Tg("/status@otherbot") == "/status@otherbot");
		telegramBot.SetValue(null, botNameBefore);
		string telegramSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "TelegramCommands.cs")).Replace("\r\n", "\n");
		Check("telegram: '/command@bot' comes off on the Telegram path, before the line is logged - the connected bot's name when it's known",
			anyBot && ownBot && telegramSource.Contains("string trimmed = TelegramLine(text);", StringComparison.Ordinal), $"{anyBot} {ownBot}");

		// ── chat: a Guard code from one of your own accounts is masked whatever it's made of ──
		string socialSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "Social.cs")).Replace("\r\n", "\n");
		Check("chat: a Guard code from one of your own accounts is masked - all letters or all digits too; a stranger's word isn't",
			(Commands.MessageForLog("BCDFG", fromOwn: true) == "*****") && (Commands.MessageForLog("old: 23456", fromOwn: true) == "old: *****")
			&& (Commands.MessageForLog("BHGKM is a word") == "BHGKM is a word") && (Commands.MessageForLog("price 23456 coins") == "price 23456 coins")
			&& socialSource.Contains("Commands.MessageForLog(text, own)", StringComparison.Ordinal),
			$"{Commands.MessageForLog("BCDFG", fromOwn: true)} / {Commands.MessageForLog("old: 23456", fromOwn: true)}");

		// ── a slow command's late answer: masked with what its line hid, as the reply in time is ──
		FieldInfo lateField = typeof(Commands).GetField("LateReply", BindingFlags.NonPublic | BindingFlags.Static)!;
		object late = lateField.GetValue(null)!;
		var answerNow = new TaskCompletionSource();
		long lateMark = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		string lateNow = await Task.Run(async () => {
			late.GetType().GetProperty("Value")!.SetValue(late, ((Action<string>?) null, ((string, string)[]) [("ABCDE-FGHIJ-KLMN", "***")]));

			return await Commands.SlowAsync(new Commands.Slow("redeem", "activating the keys", Key: "redeem late-probe"), async () => {
				await answerNow.Task;

				return "'ABCDE-FGHIJ-KLMN' doesn't look like a Steam key";
			}, TimeSpan.Zero);
		});
		answerNow.SetResult();
		List<string> lateLogged = [];

		for (int i = 0; (i < 100) && (lateLogged.Count == 0); i++) {
			await Task.Delay(50);
			lateLogged = [.. Log.Recent(500).Where(e => (e.Seq > lateMark) && e.Text.Contains("look like a Steam key", StringComparison.Ordinal)).Select(static e => e.Text)];
		}

		string commandsSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Commands.cs")).Replace("\r\n", "\n");
		Check("slow command: its late answer in the log is masked with what the typed line hid",
			(lateLogged.Count == 1) && !lateLogged[0].Contains("ABCDE-FGHIJ-KLMN", StringComparison.Ordinal) && !lateNow.Contains("ABCDE", StringComparison.Ordinal)
			&& commandsSource.Contains("LateReply.Value = (later, Masked(line).Hidden);", StringComparison.Ordinal), string.Join(" || ", lateLogged));

		// ── the log's scrubber: tokens, cookies and a proxy password after a scheme - and nothing else ──
		List<string> scrubWrong = [];

		foreach ((string text, string want) in (ValueTuple<string, string>[]) [
			("GET /IPlayerService/GetOwnedGames/v1/?access_token=eyJhbGciOiJFZERTQSJ9.eyJpc3MiOiJyOjE.c2ln&steamid=7656 -> 401", "GET /IPlayerService/GetOwnedGames/v1/?access_token=[hidden]&steamid=7656 -> 401"),
			("token was eyJhbGciOiJFZERTQSJ9.eyJpc3MiOiJyOjE.c2lnbmF0dXJl, refused", "token was [hidden], refused"),
			("Cookie: steamLoginSecure=76561190000000001%7C%7CeyJabc; sessionid=0123456789abcdef01234567", "Cookie: steamLoginSecure=[hidden]; sessionid=[hidden]"),
			("Authorization: Bot MTIzNDU2Nzg5MDEyMzQ1Njc4OTA.GhIjKl.abcdefghijklmnopqrstuvwxyz", "Authorization: Bot [hidden]"),
			("Authorization: Bearer abcdefghijklmnopqrstuvwxyz0123", "Authorization: Bearer [hidden]"),
			("POST apiToken body key=ABCDEF0123456789&password=hunter2&steamid=1", "POST apiToken body key=[hidden]&password=[hidden]&steamid=1"),
			("rep4rep said no to /pub-api/tasks?apiToken=abcdef123456&steamProfile=7656", "rep4rep said no to /pub-api/tasks?apiToken=[hidden]&steamProfile=7656"),
			("https://api.telegram.org/bot123456789:AAHdqTcvCH1vGWJxfSeofSAs0K5PALDsaw/getUpdates", "https://api.telegram.org/bot[hidden]/getUpdates"),
			("https://discord.com/api/webhooks/123456789012345678/abcDEF123-_ghiJKL456", "https://discord.com/api/webhooks/123456789012345678/[hidden]"),
			("access_token=abcdef0123456789", "access_token=[hidden]"),
			("bad proxy 'http://farmer:s3cret@10.0.0.2:8080' (UriFormatException)", "bad proxy 'http://[hidden]@10.0.0.2:8080' (UriFormatException)"),
			("http://robouser:hunter2@proxyhost:8080", "http://[hidden]@proxyhost:8080"), ("socks5://robouser:hunter2@proxyhost:1080", "socks5://[hidden]@proxyhost:1080"),
			("http://robouser:hun@ter2@proxyhost:8080", "http://[hidden]@proxyhost:8080"), ("http://robouser:hunter2@proxyhost", "http://[hidden]@proxyhost"),
			("http://:hunter2@proxyhost:8080", "http://[hidden]@proxyhost:8080"), ("http://robo@mail.com:hunter2@proxyhost:8080", "http://[hidden]@proxyhost:8080"),
			("http://robouser:hun'ter2@proxyhost:8080", "http://[hidden]@proxyhost:8080"), ("http://robouser:hun\"ter2@proxyhost:8080", "http://[hidden]@proxyhost:8080"),
			("http://robouser:hun<ter2@proxyhost:8080", "http://[hidden]@proxyhost:8080"), ("http://robouser:hunter2@[::1]:8080", "http://[hidden]@[::1]:8080"),
			("http://robouser:hunter2@proxyhost:8080/x", "http://[hidden]@proxyhost:8080/x"),
			("trade offer #123 refused: AccessDenied (15) on steamcommunity.com/tradeoffer/123/accept", "trade offer #123 refused: AccessDenied (15) on steamcommunity.com/tradeoffer/123/accept"),
			// No scheme: an hour target, a time, an email - left alone (a proxy typed so is masked where it's typed, and by the proxy code)
			("set alt HourTargets 730:100@2026-12-01", "set alt HourTargets 730:100@2026-12-01"), ("meet at 10:30@home", "meet at 10:30@home"),
			("mailto:someone@example.com", "mailto:someone@example.com"), ("user:me@host:8080 lol", "user:me@host:8080 lol"),
		]) {
			if (Log.Scrub(text) != want) {
				scrubWrong.Add($"'{text}' -> '{Log.Scrub(text)}'");
			}
		}

		Check("secrets table, the scrubber: tokens, cookies and a proxy password after a scheme hidden - an hour target, a time, an email not", scrubWrong.Count == 0,
			string.Join(" || ", scrubWrong));

		// A proxy with no scheme that won't parse is logged by the proxy code without its password.
		MethodInfo buildProxy = typeof(GamerFarm.Core.Bot).GetMethod("BuildProxyHandler", BindingFlags.NonPublic | BindingFlags.Static)!;
		List<string> proxyWrong = [];

		foreach (string bad in (string[]) ["user:hunter2@proxyhost:notaport", "robouser:hun@ter2@proxyhost:x", "http://user:hun/ter2@proxyhost:x", "http://robo@mail.com:hunter2@proxyhost:8080"]) {
			GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { WebEnabled = false, WebProxy = bad };
			long mark = Log.Recent(1).LastOrDefault()?.Seq ?? 0;

			using (var handler = (HttpClientHandler) buildProxy.Invoke(null, [null])!) {
				List<string> said = [.. Log.Recent(500).Where(e => e.Seq > mark).Select(static e => e.Text)];

				if ((said.Count == 0) || said.Any(static t => t.Contains("ter2", StringComparison.Ordinal)) || !said.Any(static t => t.Contains("proxyhost", StringComparison.Ordinal))) {
					proxyWrong.Add(string.Join(" | ", said));
				}
			}
		}

		Check("proxy: one that won't parse is logged with where it goes, never its password", proxyWrong.Count == 0, string.Join(" || ", proxyWrong));
	} finally {
		Commands.Host = host;
		GamerFarm.Config.Live.Global = realGlobal;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.0: scam watch + account health ───────────────────────────────
internal static async Task Block214Async() {
	string aSamples = Path.Combine(AppContext.BaseDirectory, "samples", "scamwatch");
	string APage(string name) => File.ReadAllText(Path.Combine(aSamples, name));
	const string AKey = "0123456789ABCDEF0123456789ABCDEF";
	BindingFlags aAny = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
	void ASet(object o, string prop, object? v) => o.GetType().GetProperty(prop, aAny)!.SetValue(o, v);
	object? ACall(object o, string method, params object?[] args) => o.GetType().GetMethod(method, aAny)!.Invoke(o, args);
	string ASrcRoot() => Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");

	string aRealRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig aRealGlobal = GamerFarm.Config.Live.Global;
	string aTmp = Path.Combine(Path.GetTempPath(), "nf-scamwatch-" + Guid.NewGuid().ToString("N"));
	List<(Topic Topic, string Source, string Text)> aPublished = [];
	Action<Topic, string, string> aListen = (topic, source, text) => {
		lock (aPublished) {
			aPublished.Add((topic, source, text));
		}
	};
	Log.Published += aListen;
	GamerFarm.Config.ConfigStore.UseRoot(aTmp);
	GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig();

	try {
		var aMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var aBots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(aMgr)!;

		// ── the pages ──
		var aNone = GamerFarm.Modules.ScamWatch.ParseApiKey(APage("apikey-none.html"));
		var key = GamerFarm.Modules.ScamWatch.ParseApiKey(APage("apikey-key.html"));
		Check("scam watch: the API key page with no key reads as none", aNone.State == GamerFarm.Modules.ScamWatch.KeyState.None, aNone.ToString());
		Check("scam watch: a key reads as a key, kept only as a fingerprint - never the key", (key.State == GamerFarm.Modules.ScamWatch.KeyState.Key)
			&& (key.Fingerprint.Length == 16) && !key.ToString().Contains(AKey, StringComparison.OrdinalIgnoreCase) && !AKey.Contains(key.Fingerprint, StringComparison.OrdinalIgnoreCase), key.ToString());
		Check("scam watch: access denied (no validated email) is neither key nor none",
			GamerFarm.Modules.ScamWatch.ParseApiKey(APage("apikey-denied.html")).State == GamerFarm.Modules.ScamWatch.KeyState.Denied
			&& GamerFarm.Modules.ScamWatch.ParseApiKey("<div id=\"bodyContents_ex\"><p>Your account requires Steam Guard Mobile Authenticator to access this page.</p></div>").State == GamerFarm.Modules.ScamWatch.KeyState.Denied);
		Check("scam watch: a sign-in page says nothing about the key", GamerFarm.Modules.ScamWatch.ParseApiKey(APage("signin.html")).State == GamerFarm.Modules.ScamWatch.KeyState.Unknown
			&& GamerFarm.Modules.ScamWatch.ParseApiKey(null).State == GamerFarm.Modules.ScamWatch.KeyState.Unknown);

		var devices = GamerFarm.Modules.ScamWatch.ParseDevices(APage("devices.html"));
		Check("scam watch: the authorized devices are read from the page's settings block", devices is { Count: 2 }
			&& (devices[0].Name == "FAKE-PC") && devices[0].ThisSession && (devices[1].Name == "Pixel 9") && !devices[1].ThisSession
			&& devices[0].Where.Contains("Fakeville", StringComparison.Ordinal), string.Join(" | ", devices ?? []) );
		Check("scam watch: a device's Steam id is kept only as a fingerprint", devices != null && devices.All(static d => !d.Id.Contains("1111111111", StringComparison.Ordinal)));
		Check("scam watch: no device list on a sign-in page", GamerFarm.Modules.ScamWatch.ParseDevices(APage("signin.html")) == null);

		var details = GamerFarm.Modules.ScamWatch.ParseDetails(APage("account.html"));
		Check("scam watch: the account page - email hidden, phone ending, Steam Guard from its shield", details is { Email: "fa***@example.com", Phone: "42", Guard: "phone app" }
			&& (details.EmailId.Length == 16) && !details.ToString().Contains("fakeuser", StringComparison.Ordinal), details?.ToString() ?? "");
		Check("scam watch: Steam Guard by email and off read from the shield",
			GamerFarm.Modules.ScamWatch.ParseDetails(APage("account.html").Replace("sg_good", "sg_fair"))?.Guard == "email"
			&& GamerFarm.Modules.ScamWatch.ParseDetails(APage("account.html").Replace("sg_good", "sg_poor").Replace("Mobile Authenticator", ""))?.Guard == "off");
		Check("scam watch: no phone reads as none", GamerFarm.Modules.ScamWatch.ParseDetails(APage("account.html")
			.Replace("<div class=\"phone_header_description\">Phone: <span class=\"account_data_field\">Ends in 42</span></div>", "<a href=\"https://store.steampowered.com/phone/add\">Add a phone</a>"))?.Phone == "none");
		Check("scam watch: no details on a sign-in page", GamerFarm.Modules.ScamWatch.ParseDetails(APage("signin.html")) == null);

		// ── gamer.farm's own sign-ins: the device name it gives Steam at login ──
		string botSrc = File.ReadAllText(Path.Combine(ASrcRoot(), "Core", "Bot.cs"));
		Check("scam watch: gamer.farm names its device the same at the sign-in and the logon (DeviceFriendlyName and MachineName are both DeviceName)",
			botSrc.Contains("DeviceFriendlyName = DeviceName", StringComparison.Ordinal) && botSrc.Contains("MachineName = DeviceName,", StringComparison.Ordinal));
		var ownCfg = new GamerFarm.Config.BotConfig();
		var own = new GamerFarm.Core.Bot("watch-own", ownCfg);
		HashSet<string> ours = GamerFarm.Modules.ScamWatch.OwnDeviceNames(own);
		Check("scam watch: its own device name is this PC's name by default", ours.Contains(Environment.MachineName) && (own.DeviceName == Environment.MachineName));
		Check("scam watch: its own sign-in is recognised by name, also with Steam's note after it, in any case",
			GamerFarm.Modules.ScamWatch.IsOurs(Environment.MachineName, ours) && GamerFarm.Modules.ScamWatch.IsOurs(Environment.MachineName.ToLowerInvariant() + " (SteamKit2)", ours)
			&& !GamerFarm.Modules.ScamWatch.IsOurs("DESKTOP-THIEF", ours));
		ownCfg.MachineName = "reap-farm-box";
		Check("scam watch: a device name set in the account's settings is recognised too", GamerFarm.Modules.ScamWatch.IsOurs("reap-farm-box", GamerFarm.Modules.ScamWatch.OwnDeviceNames(own)));
		ownCfg.MachineName = "";

		// ── a whole look, with faked pages ──
		Dictionary<string, string?> pages = new() {
			[GamerFarm.Modules.ScamWatch.ApiKeyPageUrl] = APage("apikey-none.html"),
			[GamerFarm.Modules.ScamWatch.DevicesPageUrl] = APage("devices.html"),
			[GamerFarm.Modules.ScamWatch.AccountPageUrl] = APage("account.html")
		};
		List<string> fetched = [];
		List<(string Url, Dictionary<string, string> Form)> posted = [];
		int cancels = 0;
		var cfg = new GamerFarm.Config.BotConfig();
		var bot = new GamerFarm.Core.Bot("watch-scam", cfg);
		var watch = new GamerFarm.Modules.ScamWatch(bot);
		bot.AddModule(watch);
		aBots[bot.Name] = bot;
		ASet(watch, "Fetch", (Func<Uri, CancellationToken, Task<string?>>) ((u, _) => {
			fetched.Add(u.ToString());

			return Task.FromResult(pages.GetValueOrDefault(u.ToString()));
		}));
		ASet(watch, "Post", (Func<Uri, Dictionary<string, string>, Uri, CancellationToken, Task<string?>>) ((u, form, _, _) => {
			posted.Add((u.ToString(), form));
			pages[GamerFarm.Modules.ScamWatch.ApiKeyPageUrl] = APage("apikey-none.html");   // Steam took the revoke

			return Task.FromResult<string?>("");
		}));
		ASet(watch, "CancelSent", (Func<CancellationToken, Task<bool?>>) (_ => {
			cancels++;

			return Task.FromResult<bool?>(true);
		}));
		int Published(string source, Topic topic) {
			lock (aPublished) {
				return aPublished.Count(p => (p.Source == source) && (p.Topic == topic));
			}
		}

		List<GamerFarm.Modules.ScamWatch.Hit> hits = await watch.CheckAsync();
		Check("scam watch: the first look is only a baseline - quiet", (hits.Count == 0) && (watch.Hits.Count == 0) && (Published(bot.Name, Topic.ScamWatch) == 0));
		Check("scam watch: it looked at all three pages", fetched.Count == 3);
		hits = await watch.CheckAsync();
		Check("scam watch: nothing changed - quiet", (hits.Count == 0) && (Published(bot.Name, Topic.ScamWatch) == 0) && !GamerFarm.Modules.ScamWatch.HoldsTrades(bot));

		// Its own new sign-in (gamer.farm signing in again with the password), and a trusted device of yours: quiet.
		string Add(string json, string id, string name) => json.Replace("data-revoked_devices", "data-x").Replace("}]\" data-x",
			"},{&quot;token_id&quot;:&quot;" + id + "&quot;,&quot;token_description&quot;:&quot;" + name + "&quot;}]\" data-x");
		pages[GamerFarm.Modules.ScamWatch.DevicesPageUrl] = Add(APage("devices.html"), "3333333333333333333", Environment.MachineName + " (SteamKit2)");
		hits = await watch.CheckAsync();
		Check("scam watch: its own new sign-in is never flagged", (hits.Count == 0) && (Published(bot.Name, Topic.ScamWatch) == 0), string.Join(",", hits));
		GamerFarm.Config.Live.Global.ScamWatchTrustedDevices = "My Laptop, Deck";
		pages[GamerFarm.Modules.ScamWatch.DevicesPageUrl] = Add(pages[GamerFarm.Modules.ScamWatch.DevicesPageUrl]!, "4444444444444444444", "my laptop");
		hits = await watch.CheckAsync();
		Check("scam watch: a device on the trusted list is never flagged", hits.Count == 0, string.Join(",", hits));

		// A sign-in page instead of a page (session gone for a moment): says nothing, and forgets nothing.
		var saved = new Dictionary<string, string?>(pages);
		foreach (string k in pages.Keys.ToList()) {
			pages[k] = APage("signin.html");
		}

		hits = await watch.CheckAsync();
		Check("scam watch: pages it couldn't read say nothing", hits.Count == 0);
		pages = saved;
		hits = await watch.CheckAsync();
		Check("scam watch: ...and the baseline survived them", hits.Count == 0, string.Join(",", hits));

		// A new device that isn't yours.
		pages[GamerFarm.Modules.ScamWatch.DevicesPageUrl] = Add(pages[GamerFarm.Modules.ScamWatch.DevicesPageUrl]!, "5555555555555555555", "DESKTOP-THIEF");
		long mark = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		hits = await watch.CheckAsync();
		Check("scam watch: a new device fires", (hits.Count == 1) && (hits[0].Kind == "device") && hits[0].Detail.Contains("DESKTOP-THIEF", StringComparison.Ordinal), string.Join(",", hits));
		Check("scam watch: it goes to the notifier under its own topic", Published(bot.Name, Topic.ScamWatch) == 1);
		List<Log.Entry> red = [.. Log.Recent(500).Where(e => (e.Seq > mark) && (e.Source == bot.Name) && (e.Level == "ERROR"))];
		Check("scam watch: a red line in the log says which account, what changed and what was done",
			red.Any(e => e.Said.ToEnglish().Contains("watch-scam", StringComparison.Ordinal) && e.Said.ToEnglish().Contains("DESKTOP-THIEF", StringComparison.Ordinal)
				&& e.Said.ToEnglish().Contains("trade auto-accept and sending stopped", StringComparison.Ordinal) && e.Said.ToEnglish().Contains("'scamwatch ok watch-scam'", StringComparison.Ordinal)),
			string.Join(" | ", red.Select(static e => e.Said.ToEnglish())));
		Check("scam watch: on a hit the account's trades are held", GamerFarm.Modules.ScamWatch.HoldsTrades(bot) && watch.HoldingTrades);
		Check("scam watch: on a hit its sent offers are cancelled - once", cancels == 1);
		hits = await watch.CheckAsync();
		Check("scam watch: the same device isn't said again, and offers aren't cancelled twice", (hits.Count == 0) && (Published(bot.Name, Topic.ScamWatch) == 1) && (cancels == 1));
		Check("scam watch: the warning stands until 'scamwatch ok'", watch.Hits.Count == 1);
		string swReply = await Commands.RunAsync(aMgr, "scamwatch watch-scam");
		Check("scam watch: 'scamwatch <account>' shows the warning and the held trades", swReply.Contains("WARNING", StringComparison.Ordinal)
			&& swReply.Contains("DESKTOP-THIEF", StringComparison.Ordinal) && swReply.Contains("trades on hold", StringComparison.Ordinal), swReply);
		string okReply = await Commands.RunAsync(aMgr, "scamwatch ok nosuchaccountA");
		Check("scam watch: 'scamwatch ok' wants a real account", !okReply.Contains("cleared", StringComparison.Ordinal) && (watch.Hits.Count == 1), okReply);
		okReply = await Commands.RunAsync(aMgr, "scamwatch ok watch-scam");
		Check("scam watch: 'scamwatch ok <account>' clears it and trades go back to normal", okReply.Contains("cleared", StringComparison.Ordinal)
			&& !GamerFarm.Modules.ScamWatch.HoldsTrades(bot) && (watch.Hits.Count == 0), okReply);
		swReply = await Commands.RunAsync(aMgr, "scamwatch watch-scam");
		Check("scam watch: 'scamwatch <account>' shows the last look when all is clear", swReply.Contains("all clear", StringComparison.Ordinal)
			&& swReply.Contains("fa***@example.com", StringComparison.Ordinal) && !swReply.Contains("fakeuser", StringComparison.Ordinal), swReply);

		// The email, the phone and Steam Guard, each.
		foreach ((string what, string aPg, string kind) in new[] {
			("email", APage("account.html").Replace("fakeuser@example.com", "thief@example.net"), "email"),
			("phone", APage("account.html").Replace("Ends in 42", "Ends in 77"), "phone"),
			("Steam Guard", APage("account.html").Replace("sg_good", "sg_poor").Replace("Mobile Authenticator", ""), "guard") }) {
			pages[GamerFarm.Modules.ScamWatch.AccountPageUrl] = aPg;
			hits = await watch.CheckAsync();
			Check($"scam watch: a changed {what} fires", (hits.Count == 1) && (hits[0].Kind == kind), string.Join(",", hits));
			Check($"scam watch: a changed {what} is said hidden - never the whole address", !hits.Any(static h => h.Detail.Contains("thief@", StringComparison.Ordinal)));
			watch.Clear();
			pages[GamerFarm.Modules.ScamWatch.AccountPageUrl] = APage("account.html");
			await watch.CheckAsync();
			watch.Clear();
		}

		// A key appearing: fires; the revoke is OFF by default, and never pressed then.
		pages[GamerFarm.Modules.ScamWatch.ApiKeyPageUrl] = APage("apikey-key.html");
		mark = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		hits = await watch.CheckAsync();
		Check("scam watch: an API key appearing fires", (hits.Count == 1) && (hits[0].Kind == "apikey"), string.Join(",", hits));
		Check("scam watch: revoking the key is off by default - nothing pressed", !cfg.ScamWatchRevokeKey && (posted.Count == 0));
		Check("scam watch: the key itself is never in the log", !Log.Recent(500).Where(e => e.Seq > mark).Any(static e => e.Text.Contains(AKey, StringComparison.OrdinalIgnoreCase)));
		string stateFile = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "scamwatch-watch-scam.json");
		Check("scam watch: the key itself is never saved", File.Exists(stateFile) && !File.ReadAllText(stateFile).Contains(AKey, StringComparison.OrdinalIgnoreCase));
		hits = await watch.CheckAsync();
		Check("scam watch: the same key isn't said again", hits.Count == 0);
		watch.Clear();
		pages[GamerFarm.Modules.ScamWatch.ApiKeyPageUrl] = APage("apikey-key.html").Replace(AKey, "FEDCBA9876543210FEDCBA9876543210");
		cfg.ScamWatchRevokeKey = true;
		hits = await watch.CheckAsync();
		Check("scam watch: a different key fires", (hits.Count == 1) && (hits[0].Kind == "apikey-changed"), string.Join(",", hits));
		Check("scam watch: with the revoke on, it presses Revoke on the key page", (posted.Count == 1) && posted[0].Url.EndsWith("/dev/revokekey", StringComparison.Ordinal)
			&& posted[0].Form.ContainsKey("sessionid") && posted[0].Form.ContainsKey("Revoke"));
		hits = await watch.CheckAsync();
		Check("scam watch: the revoked key gone is not a new warning", hits.Count == 0);
		watch.Clear();
		cfg.ScamWatchRevokeKey = false;

		// The reactions switched off: still warns, holds nothing, cancels nothing.
		cfg.ScamWatchStopTrades = false;
		cfg.ScamWatchCancelOffers = false;
		int cancelsBefore = cancels;
		pages[GamerFarm.Modules.ScamWatch.ApiKeyPageUrl] = APage("apikey-key.html");
		mark = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		hits = await watch.CheckAsync();
		Check("scam watch: with the reactions off it still warns, but holds no trades and cancels nothing", (hits.Count == 1) && !GamerFarm.Modules.ScamWatch.HoldsTrades(bot) && (cancels == cancelsBefore));
		Check("scam watch: ...and the red line says nothing was stopped", Log.Recent(500).Any(e => (e.Seq > mark) && (e.Level == "ERROR")
			&& e.Said.ToEnglish().Contains("nothing was stopped", StringComparison.Ordinal)));
		watch.Clear();
		cfg.ScamWatchStopTrades = true;
		cfg.ScamWatchCancelOffers = true;

		// Each check can be switched off: its page isn't even opened.
		cfg.ScamWatchApiKey = false;
		cfg.ScamWatchDevices = false;
		fetched.Clear();
		await watch.CheckAsync();
		Check("scam watch: a check switched off doesn't open its page", fetched.SequenceEqual([GamerFarm.Modules.ScamWatch.AccountPageUrl]), string.Join(",", fetched));
		cfg.ScamWatchApiKey = true;
		cfg.ScamWatchDevices = true;

		// Every session signed out.
		DateTime now = DateTime.UtcNow;
		Check("scam watch: a revoked saved login is told apart from a normal hiccup",
			GamerFarm.Modules.ScamWatch.IsRevoked(SteamKit2.EResult.AccessDenied, now.AddDays(100), now)
			&& GamerFarm.Modules.ScamWatch.IsRevoked(SteamKit2.EResult.InvalidPassword, null, now)
			&& GamerFarm.Modules.ScamWatch.IsRevoked(SteamKit2.EResult.Revoked, null, now)
			&& GamerFarm.Modules.ScamWatch.IsRevoked(SteamKit2.EResult.Expired, now.AddDays(100), now)
			&& !GamerFarm.Modules.ScamWatch.IsRevoked(SteamKit2.EResult.LoggedInElsewhere, null, now)
			&& !GamerFarm.Modules.ScamWatch.IsRevoked(SteamKit2.EResult.TryAnotherCM, null, now)
			&& !GamerFarm.Modules.ScamWatch.IsRevoked(SteamKit2.EResult.ServiceUnavailable, null, now)
			&& !GamerFarm.Modules.ScamWatch.IsRevoked(SteamKit2.EResult.RateLimitExceeded, null, now));
		Check("scam watch: a saved login that simply ran out (past its end date) is not a warning",
			!GamerFarm.Modules.ScamWatch.IsRevoked(SteamKit2.EResult.Expired, now.AddDays(-1), now) && !GamerFarm.Modules.ScamWatch.IsRevoked(SteamKit2.EResult.AccessDenied, now.AddDays(-1), now)
			&& !GamerFarm.Modules.ScamWatch.IsRevoked(SteamKit2.EResult.Expired, null, now));
		GamerFarm.Modules.ScamWatch.SavedLoginRefused(bot, SteamKit2.EResult.LoggedInElsewhere, null);
		Check("scam watch: you playing on the account is not a warning", watch.Hits.Count == 0);
		cfg.ScamWatchSessions = false;
		GamerFarm.Modules.ScamWatch.SavedLoginRefused(bot, SteamKit2.EResult.AccessDenied, null);
		Check("scam watch: with that check off, a revoked login says nothing", watch.Hits.Count == 0);
		cfg.ScamWatchSessions = true;
		GamerFarm.Modules.ScamWatch.SavedLoginRefused(bot, SteamKit2.EResult.AccessDenied, null);
		Check("scam watch: every session signed out fires", (watch.Hits.Count == 1) && (watch.Hits[0].Kind == "sessions")
			&& GamerFarm.Modules.ScamWatch.What(watch.Hits[0]).ToEnglish().Contains("every session", StringComparison.Ordinal));
		Check("scam watch: the logon handler tells scam watch when the saved login is refused",
			botSrc.Contains("ScamWatch.SavedLoginRefused(this, cb.Result", StringComparison.Ordinal));
		watch.Clear();
		cfg.WatchForScams = false;
		GamerFarm.Modules.ScamWatch.SavedLoginRefused(bot, SteamKit2.EResult.AccessDenied, null);
		Check("scam watch: switched off, it says nothing", watch.Hits.Count == 0);
		cfg.WatchForScams = true;

		// The warning survives a restart: a new module reads it from disk.
		GamerFarm.Modules.ScamWatch.SavedLoginRefused(bot, SteamKit2.EResult.Revoked, null);
		var again = new GamerFarm.Modules.ScamWatch(bot);
		Check("scam watch: a warning is kept over a restart", again.Hits.Count == 1);
		watch.Clear();

		// Trades and sends ask before acting by themselves.
		string tradingSrc = File.ReadAllText(Path.Combine(ASrcRoot(), "Modules", "Trading.cs"));
		string senderSrc = File.ReadAllText(Path.Combine(ASrcRoot(), "Modules", "Sender.cs"));
		Check("scam watch: trade auto-accept and timed sends stand still while a warning holds the trades",
			tradingSrc.Contains("ScamWatch.HoldsTrades(Bot)", StringComparison.Ordinal) && senderSrc.Contains("ScamWatch.HoldsTrades(Bot)", StringComparison.Ordinal));
		Check("scam watch: the wait between looks follows the settings, either way round",
			GamerFarm.Modules.ScamWatch.Gap(new GamerFarm.Config.BotConfig()) == (30, 60)
			&& GamerFarm.Modules.ScamWatch.Gap(new GamerFarm.Config.BotConfig { ScamWatchMinMinutes = 90, ScamWatchMaxMinutes = 40 }) == (40, 90)
			&& GamerFarm.Modules.ScamWatch.Gap(new GamerFarm.Config.BotConfig { ScamWatchMinMinutes = 1, ScamWatchMaxMinutes = 99999 }) == (10, 1440));

		// ── the notifier: its own topic, each channel its own switch ──
		var g = GamerFarm.Config.Live.Global;
		Check("notify: scam watch and health go through the notifier for every channel by default",
			GamerFarm.Core.Notifier.Wanted(Topic.ScamWatch) && GamerFarm.Core.Notifier.Wanted(Topic.Health)
			&& GamerFarm.Core.Notifier.OnChannel(Topic.ScamWatch, "discord") && GamerFarm.Core.Notifier.OnChannel(Topic.ScamWatch, "telegram")
			&& GamerFarm.Core.Notifier.OnChannel(Topic.Health, "discord") && GamerFarm.Core.Notifier.OnChannel(Topic.Health, "telegram"));
		g.ScamAlertDiscord = false;
		g.HealthAlertTelegram = false;
		Check("notify: a channel switched off for scam watch or health doesn't get it - the other channel still does",
			!GamerFarm.Core.Notifier.OnChannel(Topic.ScamWatch, "discord") && GamerFarm.Core.Notifier.OnChannel(Topic.ScamWatch, "telegram")
			&& !GamerFarm.Core.Notifier.OnChannel(Topic.Health, "telegram") && GamerFarm.Core.Notifier.OnChannel(Topic.Health, "discord")
			&& GamerFarm.Core.Notifier.OnChannel(Topic.Cards, "discord") && GamerFarm.Core.Notifier.OnChannel(Topic.Problems, "telegram"));
		g.ScamAlertDiscord = null;
		g.HealthAlertTelegram = null;
		Check("notify: scam watch and health have their own titles", (GamerFarm.Core.Notifier.Label(Topic.ScamWatch) == "Scam watch") && (GamerFarm.Core.Notifier.Label(Topic.Health) == "Account health"));

		// ── account health ──
		DateTime aT0 = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
		var aOpen = GamerFarm.Modules.AccountHealth.ParseMarket(APage("market-open.html"), aT0);
		var blocked = GamerFarm.Modules.AccountHealth.ParseMarket(APage("market-blocked.html"), aT0);
		var banned = GamerFarm.Modules.AccountHealth.ParseMarket(APage("market-banned.html"), aT0);
		Check("health: the market page, open", aOpen is { Allowed: true });
		Check("health: the market blocked for a new device, until a date", blocked is { Allowed: false, Why: "new device" } && (blocked.Until == new DateTime(2026, 10, 17, 17, 0, 0, DateTimeKind.Utc)), blocked?.ToString() ?? "");
		Check("health: the market blocked for good", banned is { Allowed: false, Why: "banned", Until: null }, banned?.ToString() ?? "");
		Check("health: a sign-in page says nothing about the market", GamerFarm.Modules.AccountHealth.ParseMarket(APage("market-login.html"), aT0) == null
			&& GamerFarm.Modules.AccountHealth.ParseMarket(APage("signin.html"), aT0) == null);
		Check("health: Steam's date formats read", GamerFarm.Modules.AccountHealth.When("Oct 17, 2026 10:00:00 GMT-0700") == new DateTime(2026, 10, 17, 17, 0, 0, DateTimeKind.Utc)
			&& GamerFarm.Modules.AccountHealth.When("2026-10-17T17:00:00Z") == new DateTime(2026, 10, 17, 17, 0, 0, DateTimeKind.Utc)
			&& GamerFarm.Modules.AccountHealth.When("not a date") == null);

		var clean = new GamerFarm.Modules.AccountHealth.Facts(12, new GamerFarm.Modules.BanWatch.Bans(0, 0, false, "none", 0), 0, aOpen, false, "phone app", "42");
		Check("health: everything fine is green and says so", GamerFarm.Modules.AccountHealth.Worst(GamerFarm.Modules.AccountHealth.Assess(clean, aT0)) == GamerFarm.Modules.AccountHealth.Level.Good
			&& GamerFarm.Modules.AccountHealth.Line(clean, aT0).ToEnglish() == "all good · level 12", GamerFarm.Modules.AccountHealth.Line(clean, aT0).ToEnglish());
		var marketDown = clean with { Market = blocked };
		Check("health: the market blocked for a while is amber, in plain words", GamerFarm.Modules.AccountHealth.Worst(GamerFarm.Modules.AccountHealth.Assess(marketDown, aT0)) == GamerFarm.Modules.AccountHealth.Level.Warn
			&& GamerFarm.Modules.AccountHealth.Line(marketDown, aT0).ToEnglish() == "market: blocked for 7 day(s) (new device)", GamerFarm.Modules.AccountHealth.Line(marketDown, aT0).ToEnglish());
		Check("health: Steam Guard off is red", GamerFarm.Modules.AccountHealth.Worst(GamerFarm.Modules.AccountHealth.Assess(clean with { Guard = "off" }, aT0)) == GamerFarm.Modules.AccountHealth.Level.Bad);
		Check("health: a trade hold, a limited account and no phone are amber", GamerFarm.Modules.AccountHealth.Assess(clean with { HoldDays = 15, Limited = true, Phone = "none" }, aT0)
			.Count(static i => i.Level == GamerFarm.Modules.AccountHealth.Level.Warn) == 3);
		Check("health: nothing known yet says so", GamerFarm.Modules.AccountHealth.Line(new GamerFarm.Modules.AccountHealth.Facts(null, null, null, null, null, "", ""), aT0).ToEnglish() == "not checked yet");

		// Alert exactly once on a worse change; better only logged.
		var hcfg = new GamerFarm.Config.BotConfig();
		var hbot = new GamerFarm.Core.Bot("watch-health", hcfg);
		var health = new GamerFarm.Modules.AccountHealth(hbot);
		hbot.AddModule(health);
		object Apply(GamerFarm.Modules.AccountHealth.Facts f) => ACall(health, "Apply", f, DateTime.UtcNow)!;
		Apply(clean with { Market = blocked });
		Check("health: the first check is a baseline - already blocked is said calmly, no alert", Published(hbot.Name, Topic.Health) == 0);
		Apply(clean);
		Check("health: getting better is only logged", Published(hbot.Name, Topic.Health) == 0);
		Apply(clean with { Guard = "email" });
		Check("health: getting worse alerts", Published(hbot.Name, Topic.Health) == 1);
		Apply(clean with { Guard = "email" });
		Apply(clean with { Guard = "email" });
		Check("health: the same worse state doesn't alert again", Published(hbot.Name, Topic.Health) == 1);
		Apply(clean with { Guard = "off" });
		Check("health: worse again (email to off) alerts once more", Published(hbot.Name, Topic.Health) == 2);
		var restarted = new GamerFarm.Modules.AccountHealth(hbot);
		ACall(restarted, "Apply", clean with { Guard = "off" }, DateTime.UtcNow);
		Check("health: no repeat after a restart either", Published(hbot.Name, Topic.Health) == 2);
		Apply(clean with { Guard = "off", SteamLevel = null, Market = null, HoldDays = null });
		Check("health: what wasn't read this time stays as it was", health.Last is { SteamLevel: 12, HoldDays: 0, Market.Allowed: true });
		Apply(clean);
		hcfg.HealthAlertMarket = false;
		Apply(clean with { Market = blocked });
		Check("health: an item switched off is only logged, not alerted", Published(hbot.Name, Topic.Health) == 2);
		hcfg.HealthAlertMarket = true;
		Apply(clean);

		// A new ban: ONE alert, not two - the ban watch already tells while it's on.
		var banned1 = clean with { Bans = new GamerFarm.Modules.BanWatch.Bans(1, 0, false, "none", 3) };
		Check("health: a ban is red", GamerFarm.Modules.AccountHealth.Worst(GamerFarm.Modules.AccountHealth.Assess(banned1, aT0)) == GamerFarm.Modules.AccountHealth.Level.Bad);
		// 1.8.2: one ban alert, account health's ("Alert on a new ban") - "Watch for bans" was a second switch for it.
		Check("health: a new ban is health's own alert", hcfg.HealthAlertBans && GamerFarm.Modules.AccountHealth.Alerts(hcfg, "bans"));
		Apply(banned1);
		Check("health: a new ban alerts - once", Published(hbot.Name, Topic.Health) == 3);
		Apply(clean);
		hcfg.HealthAlertBans = false;
		Apply(banned1);
		Check("health: with \"Alert on a new ban\" off, a new ban is only logged", Published(hbot.Name, Topic.Health) == 3);
		hcfg.HealthAlertBans = true;

		// A whole check with faked reads: level, hold, market, limited from the sign-in, Guard and phone from scam watch's read.
		var cbot = new GamerFarm.Core.Bot("watch-check", new GamerFarm.Config.BotConfig());
		var cscam = new GamerFarm.Modules.ScamWatch(cbot);
		var chealth = new GamerFarm.Modules.AccountHealth(cbot);
		cbot.AddModule(cscam);
		cbot.AddModule(chealth);
		aBots[cbot.Name] = cbot;
		int accountReads = 0;
		ASet(cscam, "Fetch", (Func<Uri, CancellationToken, Task<string?>>) ((u, _) => {
			accountReads += u.ToString() == GamerFarm.Modules.ScamWatch.AccountPageUrl ? 1 : 0;

			return Task.FromResult<string?>(u.ToString() == GamerFarm.Modules.ScamWatch.AccountPageUrl ? APage("account.html").Replace("sg_good", "sg_fair") : null);
		}));
		List<string> healthFetched = [];
		ASet(chealth, "Fetch", (Func<Uri, CancellationToken, Task<string?>>) ((u, _) => {
			healthFetched.Add(u.ToString());

			return Task.FromResult<string?>(APage("market-blocked.html"));
		}));
		ASet(chealth, "LevelOf", (Func<Task<uint?>>) (() => Task.FromResult<uint?>(33)));
		ASet(chealth, "HoldOf", (Func<CancellationToken, Task<TimeSpan?>>) (_ => Task.FromResult<TimeSpan?>(TimeSpan.FromDays(15))));
		cbot.GetType().GetProperty("Limited")!.SetValue(cbot, true);
		await cscam.CheckAsync();
		int readsBefore = accountReads;
		var facts = await chealth.CheckAsync();
		Check("health: a check gathers level, trade hold, market, limited and Steam Guard/phone", facts is { SteamLevel: 33, HoldDays: 15, Limited: true, Guard: "email", Phone: "42", Market.Allowed: false }, facts.ToString());
		Check("health: Steam Guard and phone come from scam watch's read - no second look at the account page", accountReads == readsBefore);
		Check("health: its own read is one look at the market page", healthFetched.SequenceEqual(["https://steamcommunity.com/market/"]));
		string healthReply = await Commands.RunAsync(aMgr, "health watch-check");
		Check("health: the 'health' command shows every item", healthReply.Contains("trade hold: 15 day(s)", StringComparison.Ordinal)
			&& healthReply.Contains("level 33", StringComparison.Ordinal) && healthReply.Contains("Steam Guard: email codes only", StringComparison.Ordinal), healthReply);
		Check("health: the wait between checks follows the settings", GamerFarm.Modules.AccountHealth.Gap(new GamerFarm.Config.BotConfig()) == (5, 7)
			&& GamerFarm.Modules.AccountHealth.Gap(new GamerFarm.Config.BotConfig { HealthMinHours = 9, HealthMaxHours = 2 }) == (2, 9));

		// ── settings and help ──
		Check("settings: scam watch and health are on by default, the key revoke off, reactions on",
			new GamerFarm.Config.BotConfig() is { WatchForScams: true, ScamWatchApiKey: true, ScamWatchDevices: true, ScamWatchDetails: true, ScamWatchSessions: true,
				ScamWatchStopTrades: true, ScamWatchCancelOffers: true, ScamWatchRevokeKey: false, WatchHealth: true, HealthAlertGuard: true }
			&& new GamerFarm.Config.GlobalConfig() is { SendScamWarnings: true, SendHealthAlerts: true, NotifyScam: true, NotifyHealth: true, ScamAlertTelegram: null, ScamWatchTrustedDevices: "" });
		string[] aSettings = ["WatchForScams", "ScamWatchStopTrades", "ScamWatchCancelOffers", "ScamWatchRevokeKey", "ScamWatchApiKey", "ScamWatchDevices", "ScamWatchDetails",
			"ScamWatchSessions", "ScamWatchMinMinutes", "ScamWatchMaxMinutes", "WatchHealth", "HealthAlertBans", "HealthAlertTradeHold", "HealthAlertMarket", "HealthAlertLimited",
			"HealthAlertGuard", "HealthAlertPhone", "HealthMinHours", "HealthMaxHours", "SendScamWarnings", "ScamWatchTrustedDevices", "SendHealthAlerts"];
		List<string> aNoHelp = [];

		foreach (string n in aSettings) {
			if ((GamerFarm.Config.Settings.Find(n) is not { } d) || (d.Tooltip.Length < 30)
				|| !(await Commands.RunAsync(aMgr, "help " + n)).Contains(d.Tooltip[..20], StringComparison.Ordinal)) {
				aNoHelp.Add(n);
			}
		}

		Check("settings: every scam watch and health setting is there, explained, and 'help <setting>' explains it", aNoHelp.Count == 0, string.Join(", ", aNoHelp));
		Check("settings: the most-needed switches are basic, the numbers advanced",
			!GamerFarm.Config.Settings.FindBot("WatchForScams")!.Advanced && !GamerFarm.Config.Settings.FindBot("WatchHealth")!.Advanced
			&& GamerFarm.Config.Settings.FindBot("ScamWatchMinMinutes")!.Advanced && GamerFarm.Config.Settings.FindBot("HealthMaxHours")!.Advanced
			&& GamerFarm.Config.Settings.FindBot("ScamWatchRevokeKey")!.Advanced);
		Check("settings: the scam watch and health wait pairs keep their order", GamerFarm.Config.Settings.RangePairs.Contains(("ScamWatchMinMinutes", "ScamWatchMaxMinutes"))
			&& GamerFarm.Config.Settings.RangePairs.Contains(("HealthMinHours", "HealthMaxHours")));
		Check("commands: 'scamwatch' and 'health' are listed with help", Commands.All.Any(static c => c.Name == "scamwatch" && c.Help.Contains("scamwatch ok", StringComparison.Ordinal))
			&& Commands.All.Any(static c => c.Name == "health"));

		// ── the dashboard ──
		hcfg.WatchHealth = false;
		MethodInfo healthCard = typeof(GamerFarm.Web.WebHost).GetMethod("HealthCard", BindingFlags.NonPublic | BindingFlags.Static)!;
		Check("dashboard: no Health line while it's off", healthCard.Invoke(null, [hbot]) == null);
		hcfg.WatchHealth = true;
		string card = System.Text.Json.JsonSerializer.Serialize(healthCard.Invoke(null, [cbot]));
		// The saved market page's block ends 2026-10-17 17:00 UTC: a warning until then, past it a block with no end ("bad").
		Check("dashboard: the Health line has its colour and words",
			card.Contains(DateTime.UtcNow < blocked!.Until ? "\"Colour\":\"warn\"" : "\"Colour\":\"bad\"", StringComparison.Ordinal) && card.Contains("market: blocked", StringComparison.Ordinal), card);
		string appJs = File.ReadAllText(Path.Combine(ASrcRoot(), "wwwroot", "app.js"));
		Check("dashboard: the Health line takes the bans line's place (bans show only while health is off)", appJs.Contains("${b.Bans && !b.Health ?", StringComparison.Ordinal));
		Check("dashboard: a scam warning is a banner with an 'It was me' button", appJs.Contains("scamOk(", StringComparison.Ordinal) && appJs.Contains("'It was me'", StringComparison.Ordinal));
	} finally {
		Log.Published -= aListen;
		GamerFarm.Config.Live.Global = aRealGlobal;
		GamerFarm.Config.ConfigStore.UseRoot(aRealRoot);

		TestTemp.Gone(aTmp);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.0: password-locked backups - the lock itself ──────────────────────────────────────────────────────
internal static void Block215() {
	byte[] plain = System.Text.Encoding.UTF8.GetBytes("a gamer.farm archive, pretend");
	const string Pw = "correct horse battery";
	byte[] locked = GamerFarm.Core.LockedBackup.Lock(plain, Pw);
	Check("locked backup: starts NOCATBAK, format 1, PBKDF2-SHA256, 600,000 rounds",
		GamerFarm.Core.LockedBackup.IsLocked(locked) && locked[8] == 1 && locked[9] == 1
		&& System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(locked.AsSpan(10, 4)) == 600_000);
	Check("locked backup: the content isn't in it readable", locked.AsSpan().IndexOf("pretend"u8) < 0);
	byte[]? back = GamerFarm.Core.LockedBackup.Unlock(locked, Pw, out var problem);
	Check("locked backup: the right password opens it, byte for byte", back != null && back.SequenceEqual(plain) && problem == GamerFarm.Core.LockedBackup.Problem.None);
	Check("locked backup: two locks of the same thing differ (new salt and nonce each time)", !GamerFarm.Core.LockedBackup.Lock(plain, Pw).SequenceEqual(locked));

	Check("locked backup: a wrong password is refused, and said plainly",
		GamerFarm.Core.LockedBackup.Unlock(locked, "correct horse battery!", out var wrong) == null && wrong == GamerFarm.Core.LockedBackup.Problem.WrongPassword
		&& GamerFarm.Core.LockedBackup.Says(wrong).ToEnglish() == "wrong backup password");

	byte[] Flip(int at) { byte[] c = (byte[]) locked.Clone(); c[at] ^= 0x01; return c; }
	int header = GamerFarm.Core.LockedBackup.HeaderBytes;
	Check("locked backup: a changed byte in the content is refused as changed, not opened",
		GamerFarm.Core.LockedBackup.Unlock(Flip(header + 3), Pw, out var t1) == null && t1 == GamerFarm.Core.LockedBackup.Problem.Damaged
		&& GamerFarm.Core.LockedBackup.Says(t1).ToEnglish().Contains("changed or damaged", StringComparison.Ordinal));
	Check("locked backup: a changed tag is refused", GamerFarm.Core.LockedBackup.Unlock(Flip(locked.Length - 1), Pw, out var t2) == null && t2 == GamerFarm.Core.LockedBackup.Problem.Damaged);
	Check("locked backup: a changed nonce (in the header, bound in) is refused", GamerFarm.Core.LockedBackup.Unlock(Flip(14 + 16 + 2), Pw, out var t3) == null && t3 == GamerFarm.Core.LockedBackup.Problem.Damaged);
	Check("locked backup: a changed salt is refused", GamerFarm.Core.LockedBackup.Unlock(Flip(14 + 1), Pw, out var t4) == null && t4 != GamerFarm.Core.LockedBackup.Problem.None);
	Check("locked backup: cut short is refused", GamerFarm.Core.LockedBackup.Unlock(locked[..(header + 5)], Pw, out var t5) == null && t5 == GamerFarm.Core.LockedBackup.Problem.Damaged);
	byte[] newer = (byte[]) locked.Clone(); newer[8] = 2;
	Check("locked backup: a later format is refused with 'update first'", GamerFarm.Core.LockedBackup.Unlock(newer, Pw, out var t6) == null && t6 == GamerFarm.Core.LockedBackup.Problem.Newer);
	byte[] slow = (byte[]) locked.Clone(); System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(slow.AsSpan(10, 4), int.MaxValue);
	Check("locked backup: a file asking for billions of rounds is refused without trying", GamerFarm.Core.LockedBackup.Unlock(slow, Pw, out var t7) == null && t7 == GamerFarm.Core.LockedBackup.Problem.Damaged);
	Check("locked backup: a zip isn't one", !GamerFarm.Core.LockedBackup.IsLocked("PK\u0003\u0004rest"u8) && GamerFarm.Core.LockedBackup.Unlock("PK\u0003\u0004"u8.ToArray(), Pw, out var t8) == null && t8 == GamerFarm.Core.LockedBackup.Problem.NotOurs);
}

// ── 1.8.0: the daily locked backup - a new PC gets everything back, and nothing secret is ever logged ─────────
internal static async Task Block216Async() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	string rootA = Path.Combine(Path.GetTempPath(), "nf-locked-a-" + Guid.NewGuid().ToString("N"));
	string rootB = Path.Combine(Path.GetTempPath(), "nf-locked-b-" + Guid.NewGuid().ToString("N"));
	string rootC = Path.Combine(Path.GetTempPath(), "nf-locked-c-" + Guid.NewGuid().ToString("N"));
	string outDir = Path.Combine(rootA, "onedrive", "gamer.farm");
	const string BackupPw = "my-own-backup-password-42";
	string[] secretsUsed = [BackupPw, "dash-pass-123456", "123456:telegram-token-ABC", "https://discord.com/api/webhooks/1/secret-hook",
		"steam-pass-alt", "c2hhcmVkLXNlY3JldA==", "aWRlbnRpdHktc2VjcmV0", "refresh-token-alt-eyJ", "access-token-alt-eyJ", "MAFILE-SECRET-BODY", "AAAAA-BBBBB-CCCCC"];
	List<string> heard = [];
	void Heard(GamerFarm.Log.Entry e) { lock (heard) { heard.Add(e.Source + " " + e.Text + " " + e.Said.English); } }
	List<(GamerFarm.Topic Topic, string Text)> published = [];
	void Published(GamerFarm.Topic topic, string source, string text) { lock (published) { published.Add((topic, text)); } }
	GamerFarm.Log.Written += Heard;
	GamerFarm.Log.Published += Published;

	try {
		// ── "this PC": settings with every kind of secret, an account with its password and authenticator secrets, its saved
		// logins, an authenticator file, the key queue, history - all sealed on disk the way the app seals them ──
		GamerFarm.Config.ConfigStore.UseRoot(rootA);
		GamerFarm.Core.BackupSchedule.Reset();
		Directory.CreateDirectory(Path.Combine(rootA, "onedrive"));   // the OneDrive folder is there; gamer.farm's own folder in it is made
		var gA = new GamerFarm.Config.GlobalConfig {
			WebEnabled = false, WebPassword = "dash-pass-123456", TelegramBotToken = "123456:telegram-token-ABC",
			DiscordWebhookUrl = "https://discord.com/api/webhooks/1/secret-hook", StatusEveryMinutes = 11,
			BackupAuto = true, BackupFolder = outDir, BackupPassword = BackupPw, BackupKeep = 3, BackupHour = 5
		};
		GamerFarm.Config.ConfigStore.SaveGlobal(gA);
		GamerFarm.Config.ConfigStore.SaveBot("alt", new GamerFarm.Config.BotConfig {
			Enabled = false, SteamLogin = "altlogin", SteamPassword = "steam-pass-alt", SharedSecret = "c2hhcmVkLXNlY3JldA==",
			IdentitySecret = "aWRlbnRpdHktc2VjcmV0", IdleGames = [730, 440], LegitMode = true
		});
		GamerFarm.Config.ConfigStore.SaveBot("zed", new GamerFarm.Config.BotConfig { Enabled = false, SteamLogin = "zedlogin", IdleGames = [570] });
		GamerFarm.Core.TokenStore.Save("alt", "refresh-token-alt-eyJ");
		GamerFarm.Core.TokenStore.SaveAccess("alt", "access-token-alt-eyJ");
		string cfgA = GamerFarm.Config.ConfigStore.ConfigDir;
		void PutA(string rel, string text) { string p = Path.Combine(cfgA, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, text); }
		PutA("authenticators/alt.maFile", GamerFarm.Core.Secrets.Protect("{\"shared_secret\":\"MAFILE-SECRET-BODY\"}", "alt"));
		PutA("state/keys.json", GamerFarm.Core.Secrets.Protect("[{\"Key\":\"AAAAA-BBBBB-CCCCC\"}]", "keys"));
		PutA("state/history/2026-09.json", """{"2026-09-01":{"alt":{"Minutes":60,"Cards":2}}}""");
		PutA("state/lifetime.json", """{"alt": 4321}""");
		PutA("state/human-alt.json", """{"Day":"2026-10-11"}""");
		Directory.CreateDirectory(Path.Combine(rootA, "logs"));
		File.WriteAllText(Path.Combine(rootA, "logs", "gamerFarm-2026-10-10.log"), "a log line from yesterday");
		GamerFarm.Config.Live.Global = GamerFarm.Config.ConfigStore.LoadGlobal();
		var settingsOnDisk = File.ReadAllText(GamerFarm.Config.ConfigStore.GlobalPath);
		Check("backup password: kept encrypted on disk like the other secrets, and reads back", !settingsOnDisk.Contains(BackupPw, StringComparison.Ordinal)
			&& GamerFarm.Config.Live.Global.BackupPassword == BackupPw);
		Check("backup password: never picked for anyone - a fresh install has none and daily backups off",
			new GamerFarm.Config.GlobalConfig() is { BackupPassword: "", BackupAuto: false, BackupKeep: 7, BackupHour: 4, BackupIncludeLogs: false, BackupMessages: 1 }
			&& !File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "LockedBackup.cs")).Contains("BackupPassword =", StringComparison.Ordinal));
		GamerFarm.Config.SettingDef pwDef = GamerFarm.Config.Settings.FindGlobal("BackupPassword")!;
		var probe = new GamerFarm.Config.GlobalConfig();
		Check("backup password: a secret setting, at least 12 characters", pwDef.Kind == GamerFarm.Config.SettingKind.Secret
			&& GamerFarm.Config.Settings.Apply(probe, pwDef, "short-11chr") != null && probe.BackupPassword == ""
			&& GamerFarm.Config.Settings.Apply(probe, pwDef, "twelve-chars") == null && probe.BackupPassword == "twelve-chars");
		Check("backup password: 'set BackupPassword ...' is hidden from the log like every secret",
			!GamerFarm.Commands.LineForLog("set BackupPassword my-secret-pass-99").Contains("my-secret-pass-99", StringComparison.Ordinal));

		// ── the daily one, written into the folder ──
		DateTime now = new(2026, 10, 11, 5, 40, 0);
		var (ok, said) = await GamerFarm.Core.BackupSchedule.RunAsync(now);
		string[] written = Directory.Exists(outDir) ? Directory.GetFiles(outDir) : [];
		Check("daily backup: written into the folder, named by the day", ok && written.Length == 1 && Path.GetFileName(written[0]) == "gamer.farm-backup-2026-10-11.nfbackup", said.ToEnglish());
		Check("daily backup: a copy kept next to the app too", Directory.GetFiles(GamerFarm.Core.Backup.Folder, "*.nfbackup").Length == 1);
		Check("daily backup: no half-written files left", !Directory.GetFiles(outDir, "*.tmp").Any() && !Directory.GetFiles(GamerFarm.Core.Backup.Folder, "*.tmp").Any());
		byte[] file = File.ReadAllBytes(written[0]);
		// This PC's key queue, opened here - with this PC's key (off Windows each config folder has its own).
		string keysA = GamerFarm.Core.Secrets.Unprotect(File.ReadAllText(Path.Combine(cfgA, "state", "keys.json")));
		Check("daily backup: no secret readable in the file", secretsUsed.All(s => file.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(s)) < 0));

		// Inside: every secret opened (no Windows/Linux seal left anywhere), the key file left out.
		byte[] inner = GamerFarm.Core.LockedBackup.Unlock(file, BackupPw, out _)!;
		List<string> names = [];
		bool sealedLeft = false;
		using (var z = new System.IO.Compression.ZipArchive(new MemoryStream(inner))) {
			foreach (var e in z.Entries) {
				names.Add(e.FullName);
				using var r = new StreamReader(e.Open());
				string text = r.ReadToEnd();
				sealedLeft |= text.Contains("nocat1:", StringComparison.Ordinal) || text.Contains("nocat-aes1:", StringComparison.Ordinal);
			}
		}
		Check("daily backup: inside, every secret is opened, so it carries to any PC", !sealedLeft, string.Join(",", names));
		Check("daily backup: holds settings, accounts, logins, authenticator, key queue, history - not the key file, not logs (off)",
			new[] { "config/gamerFarm.json", "config/alt.json", "config/zed.json", "config/tokens/alt.token", "config/tokens/alt.access", "config/authenticators/alt.maFile",
				"config/state/keys.json", "config/state/history/2026-09.json", "config/state/lifetime.json", "config/state/human-alt.json", "manifest.json" }.All(names.Contains)
			&& !names.Contains("config/state/secret.key") && !names.Any(n => n.StartsWith("logs/", StringComparison.Ordinal)), string.Join(",", names));

		// ── "a new PC": an empty folder, the file and the password ──
		GamerFarm.Config.ConfigStore.UseRoot(rootB);
		var opened = GamerFarm.Core.LockedBackup.Open(file, BackupPw);
		Check("restore: the password opens it on the new PC", opened.Ok && opened.Zip != null, opened.Error ?? "");
		Check("restore: what it opens is checked like any backup zip", GamerFarm.Core.Backup.Inspect(opened.Zip!) is { Ok: true, SameMachine: true } look
			&& look.Accounts.SequenceEqual(["alt", "zed"]));
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		string restoredSaid = await GamerFarm.Core.Backup.RestoreAsync(mgr, opened.Zip!);
		Check("restore: in the running app", restoredSaid.StartsWith("Restored", StringComparison.Ordinal), restoredSaid);
		var gB = GamerFarm.Config.ConfigStore.LoadGlobal();
		var json = new System.Text.Json.JsonSerializerOptions { WriteIndented = false };
		Check("restore: every global setting matches, secrets included",
			System.Text.Json.JsonSerializer.Serialize(gB, json) == System.Text.Json.JsonSerializer.Serialize(GamerFarm.Config.Live.Global, json),
			"differs");
		var botsB = GamerFarm.Config.ConfigStore.LoadBots();
		GamerFarm.Config.ConfigStore.UseRoot(rootA);
		var botsA = GamerFarm.Config.ConfigStore.LoadBots();
		GamerFarm.Config.ConfigStore.UseRoot(rootB);
		Check("restore: every account and every account setting matches, passwords and authenticator secrets included",
			botsB.Count == 2 && botsA.All(kv => botsB.TryGetValue(kv.Key, out var b) && System.Text.Json.JsonSerializer.Serialize(b, json) == System.Text.Json.JsonSerializer.Serialize(kv.Value, json))
			&& botsB["alt"].SteamPassword == "steam-pass-alt" && botsB["alt"].SharedSecret == "c2hhcmVkLXNlY3JldA==");
		Check("restore: the saved logins open on the new PC - the accounts sign straight in",
			GamerFarm.Core.TokenStore.Load("alt") == "refresh-token-alt-eyJ" && GamerFarm.Core.TokenStore.LoadAccess("alt") == "access-token-alt-eyJ");
		string cfgB = GamerFarm.Config.ConfigStore.ConfigDir;
		string Disk(string rel) => File.ReadAllText(Path.Combine(cfgB, rel));
		// The key queue on disk is whatever the app had in memory when the backup was made (it saves it first), so it's
		// compared with this PC's, opened.
		Check("restore: the authenticator and the key queue open on the new PC",
			GamerFarm.Core.Secrets.Unprotect(Disk("authenticators/alt.maFile")).Contains("MAFILE-SECRET-BODY", StringComparison.Ordinal)
			&& GamerFarm.Core.Secrets.Unprotect(Disk("state/keys.json")) == keysA
			&& GamerFarm.Core.Secrets.IsPlain(Disk("state/keys.json")) == false);
		Check("restore: history and state come back byte for byte",
			new[] { "state/history/2026-09.json", "state/lifetime.json", "state/human-alt.json" }.All(rel => Disk(rel) == File.ReadAllText(Path.Combine(cfgA, rel))));
		Check("restore: on the new PC every secret is sealed again with its own key, none left in the clear",
			secretsUsed.All(s => !Directory.GetFiles(cfgB, "*", SearchOption.AllDirectories).Any(f => File.ReadAllText(f).Contains(s, StringComparison.Ordinal))));
		Check("restore: the restored settings are the ones in use", mgr.Global.StatusEveryMinutes == 11 && mgr.Global.BackupPassword == BackupPw);
		await mgr.DisposeAsync();

		// ── wrong password, a tampered file, a file with something that isn't ours ──
		var wrongOpen = GamerFarm.Core.LockedBackup.Open(file, "not-the-password-at-all");
		Check("restore: a wrong password is refused clearly, nothing opened", !wrongOpen.Ok && wrongOpen.Problem == GamerFarm.Core.LockedBackup.Problem.WrongPassword
			&& wrongOpen.Zip == null && wrongOpen.Error == GamerFarm.Core.LockedBackup.Says(GamerFarm.Core.LockedBackup.Problem.WrongPassword).ToString());
		byte[] tampered = (byte[]) file.Clone();
		tampered[tampered.Length / 2] ^= 0x40;
		var tamperedOpen = GamerFarm.Core.LockedBackup.Open(tampered, BackupPw);
		Check("restore: a tampered file is refused", !tamperedOpen.Ok && tamperedOpen.Zip == null && tamperedOpen.Problem == GamerFarm.Core.LockedBackup.Problem.Damaged);
		byte[] InnerZip(params (string Name, string Text)[] entries) {
			using MemoryStream ms = new();
			using (var z = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true)) {
				foreach (var (name, text) in entries) { using var w = new StreamWriter(z.CreateEntry(name).Open()); w.Write(text); }
			}
			return ms.ToArray();
		}
		const string Man = """{"App":"nocat.farm","Format":1,"Version":"1.8.0","Created":"2026-10-11T00:00:00Z","Machine":"x","Accounts":[],"Parts":[],"Opened":{},"Files":1}""";
		foreach ((string what, byte[] zip) in new[] {
			("the key file", InnerZip(("manifest.json", Man), ("config/state/secret.key", "AAAA"))),
			("a path out of the folder", InnerZip(("manifest.json", Man), ("config/../../evil.json", "{}"))),
			("an unknown file", InnerZip(("manifest.json", Man), ("config/state/prices.json", "{}"))),
			("a log by another name", InnerZip(("manifest.json", Man), ("logs/../evil.log", "x"))),
			("no manifest", InnerZip(("config/alt.json", "{}"))),
			("a newer format inside", InnerZip(("manifest.json", Man.Replace("\"Format\":1", "\"Format\":9", StringComparison.Ordinal)), ("config/alt.json", "{}")))
		}) {
			var r = GamerFarm.Core.LockedBackup.Open(GamerFarm.Core.LockedBackup.Lock(zip, BackupPw, rounds: 100_000), BackupPw);
			Check($"restore refuses a locked backup holding {what}", !r.Ok && r.Zip == null, r.Error ?? "accepted!");
		}

		// ── what's included: each part its own switch ──
		GamerFarm.Config.ConfigStore.UseRoot(rootA);
		var partsZip = GamerFarm.Core.LockedBackup.Pack(new GamerFarm.Core.LockedBackup.Parts(Settings: false, Accounts: true, Authenticators: false, History: false, Logs: true)).Zip;
		List<string> partNames;
		using (var z = new System.IO.Compression.ZipArchive(new MemoryStream(partsZip))) { partNames = [.. z.Entries.Select(e => e.FullName)]; }
		Check("what's included: accounts and logs only - no settings, authenticators or history",
			partNames.Contains("config/alt.json") && partNames.Contains("config/tokens/alt.token") && partNames.Contains("logs/gamerFarm-2026-10-10.log")
			&& !partNames.Contains("config/gamerFarm.json") && !partNames.Contains("config/authenticators/alt.maFile") && !partNames.Any(n => n.Contains("history", StringComparison.Ordinal)),
			string.Join(",", partNames));
		GamerFarm.Config.ConfigStore.UseRoot(rootC);
		var withLogs = GamerFarm.Core.LockedBackup.Open(GamerFarm.Core.LockedBackup.Lock(partsZip, BackupPw, rounds: 100_000), BackupPw);
		Directory.CreateDirectory(Path.Combine(rootC, "logs"));
		File.WriteAllText(Path.Combine(rootC, "logs", "gamerFarm-2026-10-10.log"), "this PC's own");
		int putBack = GamerFarm.Core.LockedBackup.PutBackLogs(withLogs.Logs);
		Check("restore: logs come back only where there's none - never over one", withLogs.Ok && withLogs.Logs.Count == 1 && putBack == 0
			&& File.ReadAllText(Path.Combine(rootC, "logs", "gamerFarm-2026-10-10.log")) == "this PC's own");
		GamerFarm.Config.ConfigStore.UseRoot(rootA);

		// ── the keep count ──
		DirectoryInfo dir = new(outDir);
		for (int i = 1; i <= 6; i++) {
			// 2.0.0: the older half under the name before the rename - still its own, still counted and cleared.
			string old = Path.Combine(outDir, $"{(i <= 3 ? "nocat" : "gamer")}.farm-backup-2026-10-0{i}.nfbackup");
			File.WriteAllBytes(old, [1]);
			File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-20 + i));
		}
		File.WriteAllText(Path.Combine(outDir, "my notes.txt"), "mine");
		File.WriteAllBytes(Path.Combine(outDir, "gamer.farm-backup-2026-09-30.zip"), [1]);
		File.WriteAllBytes(Path.Combine(outDir, "something-else.nfbackup"), [1]);
		GamerFarm.Core.BackupSchedule.Reset();
		var (ok2, _) = await GamerFarm.Core.BackupSchedule.RunAsync(now.AddDays(1));
		List<string> left = [.. dir.GetFiles().Select(f => f.Name).Order()];
		Check("keep count: only the newest 3 of its own backups are left, the one just made among them", ok2
			&& left.Count(GamerFarm.Core.LockedBackup.IsOurs) == 3 && left.Contains("gamer.farm-backup-2026-10-12.nfbackup") && left.Contains("gamer.farm-backup-2026-10-11.nfbackup")
			&& left.Contains("gamer.farm-backup-2026-10-06.nfbackup"), string.Join(",", left));
		Check("keep count (2.0.0): the ones made before the rename, named nocat.farm-backup-*, are its own and went first",
			!left.Any(static n => n.StartsWith("nocat.farm-backup-2026-10-0", StringComparison.Ordinal))
			&& GamerFarm.Core.LockedBackup.IsOurs("nocat.farm-backup-2026-10-01.nfbackup") && GamerFarm.Core.LockedBackup.IsOurs("gamer.farm-backup-2026-10-01-120000.nfbackup")
			&& !GamerFarm.Core.LockedBackup.IsOurs("other.farm-backup-2026-10-01.nfbackup"), string.Join(",", left));
		Check("keep count: nothing that isn't its own backup is ever deleted",
			left.Contains("my notes.txt") && left.Contains("gamer.farm-backup-2026-09-30.zip") && left.Contains("something-else.nfbackup"));
		var (ok3, _) = await GamerFarm.Core.BackupSchedule.RunAsync(now.AddDays(1));
		Check("a second backup the same day gets a name of its own", ok3 && dir.GetFiles("gamer.farm-backup-2026-10-12-*.nfbackup").Length == 1);

		// ── failures: said, notified once per reason a day, and that it works again ──
		published.Clear();
		string gone = Path.Combine(rootA, "unplugged-drive", "gamer.farm");
		GamerFarm.Config.Live.Global.BackupFolder = gone;
		var (bad1, why1) = await GamerFarm.Core.BackupSchedule.RunAsync(now.AddDays(2));
		var (bad2, _) = await GamerFarm.Core.BackupSchedule.RunAsync(now.AddDays(2).AddHours(1));
		Check("failure: a folder that isn't there fails - not quietly made somewhere else", !bad1 && !bad2 && !Directory.Exists(gone)
			&& why1.ToEnglish().Contains("isn't there", StringComparison.Ordinal), why1.ToEnglish());
		Check("failure: notified once for the same reason that day, as a Backups event",
			published.Count(p => p.Topic == GamerFarm.Topic.Backups && p.Text.Contains("isn't there", StringComparison.Ordinal)) == 1, string.Join(" | ", published.Select(p => p.Text)));
		Check("failure: Backups events go to Telegram/Discord under their own switch", GamerFarm.Core.Notifier.Wanted(GamerFarm.Topic.Backups)
			&& GamerFarm.Core.Notifier.Label(GamerFarm.Topic.Backups) == "Backups");
		Check("failure: the dashboard and 'backup status' say why", GamerFarm.Core.BackupSchedule.LastWhy.Contains("isn't there", StringComparison.Ordinal)
			&& GamerFarm.Commands.BackupStatus(GamerFarm.Config.Live.Global, now.AddDays(2)).Contains("Last try failed", StringComparison.Ordinal));
		GamerFarm.Config.Live.Global.BackupFolder = outDir;
		var (good, _) = await GamerFarm.Core.BackupSchedule.RunAsync(now.AddDays(2).AddHours(2));
		Check("failure: the next one that works says backups work again", good && published.Any(p => p.Text.Contains("backups work again", StringComparison.Ordinal)));
		Check("failure: the reasons are plain - disk full, no permission",
			GamerFarm.Core.LockedBackup.Reason(new IOException("x", unchecked((int) 0x80070070)), "D:\\b").ToEnglish().Contains("is full", StringComparison.Ordinal)
			&& GamerFarm.Core.LockedBackup.Reason(new UnauthorizedAccessException("x"), "D:\\b").ToEnglish().Contains("no permission", StringComparison.Ordinal));
		GamerFarm.Config.Live.Global.BackupPassword = "";
		var (noPw, noPwWhy) = await GamerFarm.Core.BackupSchedule.RunAsync(now.AddDays(3));
		Check("failure: no backup password - no backup, and it says to pick one", !noPw && noPwWhy.ToEnglish().Contains("no backup password set", StringComparison.Ordinal));
		GamerFarm.Config.Live.Global.BackupPassword = BackupPw;
		GamerFarm.Config.Live.Global.BackupMessages = 2;
		await GamerFarm.Core.BackupSchedule.RunAsync(now.AddDays(4));   // after the failure: "backups work again"
		published.Clear();
		await GamerFarm.Core.BackupSchedule.RunAsync(now.AddDays(5));
		Check("notify on every backup: each one saved is sent", published.Any(p => p.Topic == GamerFarm.Topic.Backups && p.Text.Contains("backup saved", StringComparison.Ordinal)));

		// ── nothing secret ever in the log ──
		string all;
		lock (heard) { all = string.Join("\n", heard); }
		Check("nothing secret is ever logged - not the backup password, a login, a token or an authenticator", heard.Count > 0
			&& secretsUsed.All(s => !all.Contains(s, StringComparison.Ordinal)), secretsUsed.FirstOrDefault(s => all.Contains(s, StringComparison.Ordinal)) ?? "");
	} finally {
		GamerFarm.Log.Written -= Heard;
		GamerFarm.Log.Published -= Published;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;
		GamerFarm.Core.BackupSchedule.Reset();
		typeof(GamerFarm.Core.Lifetime).GetMethod("Reload", S)!.Invoke(null, null);
		typeof(GamerFarm.Core.History).GetMethod("Reload", S)!.Invoke(null, null);
		typeof(GamerFarm.Core.Secrets).GetMethod("ForgetKey", S)!.Invoke(null, null);

		foreach (string r in new[] { rootA, rootB, rootC }) {
			try { Directory.Delete(r, true); } catch { /* a temp folder */ }
		}
	}
}

// ── 1.8.0: when the daily backup runs ──────────────────────────────────────────────────────────────────────
internal static void Block217() {
	var g = new GamerFarm.Config.GlobalConfig { BackupAuto = true, BackupHour = 4, BackupJitterMinutes = 30, BackupRetryMinutes = 60 };
	DateTime day = new(2026, 10, 11);
	int j = GamerFarm.Core.BackupSchedule.Jitter(day, 30);
	Check("schedule: the few minutes later is the same all day, and never more than set",
		j == GamerFarm.Core.BackupSchedule.Jitter(day, 30) && Enumerable.Range(0, 60).All(i => GamerFarm.Core.BackupSchedule.Jitter(day.AddDays(i), 30) is >= 0 and <= 30)
		&& Enumerable.Range(0, 60).Select(i => GamerFarm.Core.BackupSchedule.Jitter(day.AddDays(i), 30)).Distinct().Count() > 5 && GamerFarm.Core.BackupSchedule.Jitter(day, 0) == 0);
	DateTime due = day.AddHours(4).AddMinutes(j);
	var fresh = new GamerFarm.Core.BackupSchedule.RunState();
	Check("schedule: off - never", !GamerFarm.Core.BackupSchedule.Due(due.AddHours(1), new GamerFarm.Config.GlobalConfig(), fresh));
	Check("schedule: not before its time", !GamerFarm.Core.BackupSchedule.Due(due.AddMinutes(-1), g, fresh));
	Check("schedule: at its time", GamerFarm.Core.BackupSchedule.Due(due, g, fresh));
	Check("schedule: the PC was off at 4 - it runs when it's back, later that day", GamerFarm.Core.BackupSchedule.Due(day.AddHours(19), g, fresh));
	Check("schedule: once a day", !GamerFarm.Core.BackupSchedule.Due(day.AddHours(23), g, new GamerFarm.Core.BackupSchedule.RunState { LastDay = "2026-10-11", LastOk = true }));
	var failed = new GamerFarm.Core.BackupSchedule.RunState { LastOk = false, LastTry = due };
	Check("schedule: after a failure, again once the wait is over", !GamerFarm.Core.BackupSchedule.Due(due.AddMinutes(30), g, failed) && GamerFarm.Core.BackupSchedule.Due(due.AddMinutes(61), g, failed));
	g.BackupRetryMinutes = 0;
	Check("schedule: no wait set - not again until tomorrow", !GamerFarm.Core.BackupSchedule.Due(due.AddHours(5), g, failed) && GamerFarm.Core.BackupSchedule.Due(day.AddDays(1).AddHours(5), g, failed));
	Check("schedule: tomorrow's is the next one once today's is done",
		GamerFarm.Core.BackupSchedule.DueOn(day.AddDays(1), g) > day.AddDays(1).AddHours(4).AddMinutes(-1));
	Check("backups: every setting has a plain description, in the Backups group",
		new[] { "BackupAuto", "BackupFolder", "BackupPassword", "BackupKeep", "BackupHour", "BackupJitterMinutes", "BackupIncludeSettings", "BackupIncludeAccounts",
			"BackupIncludeAuthenticators", "BackupIncludeHistory", "BackupIncludeLogs", "BackupMessages", "BackupLocalCopy", "BackupRetryMinutes" }
			.All(n => GamerFarm.Config.Settings.FindGlobal(n) is { Section: "Backups", Tooltip.Length: > 40 })
		&& GamerFarm.Config.Settings.FindGlobal("BackupAuto") is { Advanced: false } && GamerFarm.Config.Settings.FindGlobal("BackupKeep") is { Advanced: true });
}

// ── 1.8.0: the phone app - manifest, icons, the iPhone tags and a shell-only service worker, served to any address ──
internal static async Task Block218Async() {
	string repo = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..");
	string www = Path.Combine(repo, "src", "GamerFarm", "wwwroot");
	using var manifest = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(www, "manifest.webmanifest")));
	var m = manifest.RootElement;
	Check("phone app: the manifest opens it full screen as gamer.farm", m.GetProperty("name").GetString() == "gamer.farm" && m.GetProperty("display").GetString() == "standalone"
		&& m.GetProperty("start_url").GetString() == "./" && m.GetProperty("theme_color").GetString()!.StartsWith('#'));
	Check("phone app: every icon in it is there, a 192, a 512 and one for round masks",
		m.GetProperty("icons").EnumerateArray().All(i => File.Exists(Path.Combine(www, i.GetProperty("src").GetString()!)))
		&& m.GetProperty("icons").EnumerateArray().Select(i => i.GetProperty("sizes").GetString()).Distinct().Count() == 2
		&& m.GetProperty("icons").EnumerateArray().Any(i => i.GetProperty("purpose").GetString() == "maskable"));
	string sw = File.ReadAllText(Path.Combine(www, "sw.js"));
	Check("phone app: the service worker keeps the page only - never /api, never anything that isn't a GET",
		sw.Contains("if (path.startsWith('/api/') || path === '/api') return false;", StringComparison.Ordinal)
		&& sw.Contains("if (req.method !== 'GET') return;", StringComparison.Ordinal)
		&& !System.Text.RegularExpressions.Regex.IsMatch(sw, @"SHELL_FILES = \[[^\]]*api"));
	Check("phone app: the page fresh first, the copy only when the PC can't be reached", sw.Contains("event.respondWith(fetch(req).then(", StringComparison.Ordinal));
	string appJs = File.ReadAllText(Path.Combine(www, "app.js"));
	Check("phone app: the service worker is only asked for where the browser allows one, and can never break the page",
		appJs.Contains("if (!window.isSecureContext || !('serviceWorker' in navigator)) return;", StringComparison.Ordinal)
		&& appJs.Contains("navigator.serviceWorker.register('sw.js').catch(() => {});", StringComparison.Ordinal)
		&& appJs.Contains("  registerShell();", StringComparison.Ordinal));
	Check("phone app: the Phone page says alerts come through Telegram or Discord (no web push); from outside it's https with the app's own certificate (1.8.6)",
		appJs.Contains("Alerts on your phone come through Telegram or Discord - set them up under Notifications.", StringComparison.Ordinal)
		&& !appJs.Contains("PushManager", StringComparison.Ordinal) && appJs.Contains("'dashboard cert' sends it to Telegram to install on your phone once.", StringComparison.Ordinal));
	Check("phone app: no web push anywhere", !Directory.GetFiles(Path.Combine(repo, "src", "GamerFarm"), "*.cs", SearchOption.AllDirectories)
		.Any(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && File.ReadAllText(f).Contains("VAPID", StringComparison.OrdinalIgnoreCase)));
	Check("phone app: the install hint is a setting, on by default - in Dashboard & phone, behind Show advanced (1.8.2)",
		GamerFarm.Config.Settings.FindGlobal("PhoneInstallHint") is { Section: "Dashboard & phone", Group: "Phone app", Advanced: true }
		&& new GamerFarm.Config.GlobalConfig().PhoneInstallHint);
	var types = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
	Check("phone app: the manifest goes out as a manifest", types.TryGetContentType("manifest.webmanifest", out string? mt) && mt == "application/manifest+json", mt ?? "");

	// The real dashboard, on a free port with a copy of the page: the same files whether it's opened as localhost on this
	// PC or by the address "Open from anywhere" gives out (plain http, any name).
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	PropertyInfo currentWeb = typeof(GamerFarm.Web.WebHost).GetProperty("Current")!;
	object? realWeb = currentWeb.GetValue(null);
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-phoneapp-" + Guid.NewGuid().ToString("N"));
	string servedWww = Path.Combine(AppContext.BaseDirectory, "wwwroot");
	bool copied = !Directory.Exists(servedWww);
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	System.Net.Sockets.TcpListener free = new(System.Net.IPAddress.Loopback, 0);
	free.Start();
	int port = ((System.Net.IPEndPoint) free.LocalEndpoint).Port;
	free.Stop();
	GamerFarm.Web.WebHost? web = null;

	try {
		if (copied) {
			foreach (string f in Directory.GetFiles(www, "*", SearchOption.AllDirectories)) {
				string to = Path.Combine(servedWww, Path.GetRelativePath(www, f));
				Directory.CreateDirectory(Path.GetDirectoryName(to)!);
				File.Copy(f, to, true);
			}
		}

		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = true, WebHost = "0.0.0.0", WebPort = port, WebPassword = "phone-app-test-pass" });
		GamerFarm.Config.Live.Global = mgr.Global;
		web = new GamerFarm.Web.WebHost(mgr, mgr.Global);
		bool started = (bool) await (Task<bool>) typeof(GamerFarm.Web.WebHost).GetMethod("StartAsync", BindingFlags.NonPublic | BindingFlags.Instance, [typeof(string), typeof(int)])!
			.Invoke(web, ["127.0.0.1", port])!;
		using HttpClient http = new() { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(10) };

		foreach ((string host, string what) in new[] { ($"localhost:{port}", "on this PC (localhost)"), ($"203.0.113.7:{port}", "at the internet address, plain http") }) {
			async Task<(System.Net.HttpStatusCode Code, string Type, string Body)> PhoneGet(string path) {
				using HttpRequestMessage req = new(HttpMethod.Get, path);
				req.Headers.Host = host;
				using HttpResponseMessage r = await http.SendAsync(req);
				return (r.StatusCode, r.Content.Headers.ContentType?.MediaType ?? "", await r.Content.ReadAsStringAsync());
			}

			var phonePage = await PhoneGet("/");
			var man = await PhoneGet("/manifest.webmanifest");
			var worker = await PhoneGet("/sw.js");
			var icon = await PhoneGet("/apple-touch-icon.png");
			Check($"phone app {what}: the page links the manifest and has the iPhone home-screen tags", started && phonePage.Code == System.Net.HttpStatusCode.OK
				&& phonePage.Body.Contains("<link rel=\"manifest\" href=\"manifest.webmanifest\">", StringComparison.Ordinal)
				&& phonePage.Body.Contains("<meta name=\"apple-mobile-web-app-capable\" content=\"yes\">", StringComparison.Ordinal)
				&& phonePage.Body.Contains("<link rel=\"apple-touch-icon\" href=\"apple-touch-icon.png\">", StringComparison.Ordinal)
				&& phonePage.Body.Contains("<meta name=\"theme-color\"", StringComparison.Ordinal) && phonePage.Body.Contains("id=\"phoneApp\"", StringComparison.Ordinal), $"{phonePage.Code}");
			Check($"phone app {what}: the manifest is served as one, with addresses relative to wherever it's opened",
				man.Code == System.Net.HttpStatusCode.OK && man.Type == "application/manifest+json" && man.Body.Contains("\"start_url\": \"./\"", StringComparison.Ordinal), $"{man.Code} {man.Type}");
			Check($"phone app {what}: the service worker and the icon are served", worker.Code == System.Net.HttpStatusCode.OK && worker.Type.Contains("javascript", StringComparison.Ordinal)
				&& icon.Code == System.Net.HttpStatusCode.OK && icon.Type == "image/png", $"{worker.Code} {worker.Type} {icon.Code}");
		}
	} finally {
		if (web != null) {
			await web.DisposeAsync();
		}

		currentWeb.SetValue(null, realWeb);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;

		if (copied) {
			try { Directory.Delete(servedWww, true); } catch { /* left for the next build */ }
		}

		try { Directory.Delete(tmpRoot, true); } catch { /* a temp folder */ }
	}
}
}
