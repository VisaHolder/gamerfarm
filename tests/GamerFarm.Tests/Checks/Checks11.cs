using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── going back and forth: the settings an older version didn't know come back, once, and only those ──────────────────
internal static void Block168() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-going-back-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	string cfg = GamerFarm.Config.ConfigStore.ConfigDir;
	string cur = Build.Version;

	// What an older version does to a file: reads the settings it knows, writes back only those.
	void OlderWrites(string file, string[] unknown, Action<System.Text.Json.Nodes.JsonObject>? change = null) {
		var json = (System.Text.Json.Nodes.JsonObject) System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
		foreach (string key in unknown) {
			json.Remove(key);
		}
		change?.Invoke(json);
		File.WriteAllText(file, json.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
	}
	List<string> Good(List<GamerFarm.Core.Rollback.Note> notes) => [.. notes.Where(static n => (n.Detail == null) && !n.Problem).Select(static n => n.Line.ToEnglish())];

	try {
		// On this version: settings set away from their defaults, an account to keep and one that goes.
		GamerFarm.Config.ConfigStore.SaveGlobal(new GamerFarm.Config.GlobalConfig {
			UpdateCheckHours = 7, UpdateReminders = false, AutoUpdateFromHour = 4, DisabledPlugins = ["one"], Tray = true
		});
		GamerFarm.Config.ConfigStore.SaveBot("rbkeep", new GamerFarm.Config.BotConfig {
			IdleGames = [440, 570], HoursUntilCardDrops = 5, ClaimEventItems = false, DiscoveryQueue = 2, CraftBadges = false
		});
		GamerFarm.Config.ConfigStore.SaveBot("rbgone", new GamerFarm.Config.BotConfig { DiscoveryQueue = 2 });

		string copy = GamerFarm.Core.Rollback.Snapshot("v1.0.1");
		Check("going back: the copy is named for both versions, in config/backups",
			Path.GetDirectoryName(copy) == Path.Combine(cfg, "backups")
			&& System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(copy), $@"^before-1\.0\.1-from-{System.Text.RegularExpressions.Regex.Escape(cur)}-\d{{8}}-\d{{6}}\.zip$"),
			copy);

		// On the older version: it drops what it doesn't know, a setting is changed there, an account removed, one added.
		OlderWrites(Path.Combine(cfg, "gamerFarm.json"), ["UpdateCheckHours", "UpdateReminders", "AutoUpdateFromHour", "DisabledPlugins"], static j => j["Tray"] = false);
		OlderWrites(Path.Combine(cfg, "rbkeep.json"), ["IdleGames", "HoursUntilCardDrops", "ClaimEventItems", "DiscoveryQueue"], static j => j["CraftBadges"] = true);
		File.Delete(Path.Combine(cfg, "rbgone.json"));
		string added = "{\n  \"SteamLogin\": \"rbnew\",\n  \"DiscoveryQueue\": 0\n}";
		File.WriteAllText(Path.Combine(cfg, "rbnew.json"), added);

		// A version in between - older than the one the copy came from: it fills in the settings it knows (here, all of them),
		// and the copy waits for a version that knows the rest.
		List<GamerFarm.Core.Rollback.Note> early = GamerFarm.Core.Rollback.RestoreMissing("1.0.2");
		Check("going back: a version in between fills in what it knows - and the copy waits, not marked as done",
			Good(early).SequenceEqual(["brought back 8 settings that 1.0.1 didn't know"]) && File.Exists(copy) && !File.Exists(copy[..^".zip".Length] + "-applied.zip")
			&& File.ReadAllText(Path.Combine(cfg, "gamerFarm.json")).Contains("UpdateCheckHours", StringComparison.Ordinal),
			string.Join(" | ", early.Select(static n => n.Detail ?? n.Line.ToEnglish())));

		// Dropped again, as the older version had them, for the rest.
		OlderWrites(Path.Combine(cfg, "gamerFarm.json"), ["UpdateCheckHours", "UpdateReminders", "AutoUpdateFromHour", "DisabledPlugins"]);
		OlderWrites(Path.Combine(cfg, "rbkeep.json"), ["IdleGames", "HoursUntilCardDrops", "ClaimEventItems", "DiscoveryQueue"]);

		// Started again as this version.
		List<GamerFarm.Core.Rollback.Note> notes = GamerFarm.Core.Rollback.RestoreMissing();
		Check("going back: back on this version, it says in plain words how many settings came back",
			Good(notes).SequenceEqual(["brought back 8 settings that 1.0.1 didn't know"]) && notes.Any(static n => n.Detail?.Contains("rbkeep.json: IdleGames", StringComparison.Ordinal) == true),
			string.Join(" | ", notes.Select(static n => n.Detail ?? n.Line.ToEnglish())));

		GamerFarm.Config.GlobalConfig g = GamerFarm.Config.ConfigStore.LoadGlobal();
		GamerFarm.Config.BotConfig? keep = GamerFarm.Config.ConfigStore.LoadBot("rbkeep");
		Check("going back: every global setting the older version dropped is back, as it was",
			(g.UpdateCheckHours == 7) && !g.UpdateReminders && (g.AutoUpdateFromHour == 4) && g.DisabledPlugins.SequenceEqual(["one"]));
		Check("going back: ...and every account setting", (keep != null) && keep.IdleGames.SequenceEqual([440u, 570u]) && (keep.HoursUntilCardDrops == 5)
			&& !keep.ClaimEventItems && (keep.DiscoveryQueue == 2));
		Check("going back: a setting changed on the older version keeps the change", !g.Tray && (keep?.CraftBadges == true));
		Check("going back: an account removed in between isn't brought back, and one added in between is left alone",
			!File.Exists(Path.Combine(cfg, "rbgone.json")) && (File.ReadAllText(Path.Combine(cfg, "rbnew.json")) == added));
		Check("going back: the copy is marked as done", !File.Exists(copy) && File.Exists(copy[..^".zip".Length] + "-applied.zip"));

		// Once only: dropped again later (an older version again, by hand), a done copy doesn't bring anything back.
		OlderWrites(Path.Combine(cfg, "rbkeep.json"), ["DiscoveryQueue"]);
		List<GamerFarm.Core.Rollback.Note> again = GamerFarm.Core.Rollback.RestoreMissing();
		Check("going back: done once - the next start brings nothing back from that copy",
			(Good(again).Count == 0) && !File.ReadAllText(Path.Combine(cfg, "rbkeep.json")).Contains("DiscoveryQueue", StringComparison.Ordinal),
			string.Join(" | ", again.Select(static n => n.Detail ?? n.Line.ToEnglish())));

		// Gone back to a version that knew every setting, and forward again by an update: nothing was missing, so nothing ever
		// marked the copy done - read at every start, with every saved login in it, and one more for each round trip.
		string full = GamerFarm.Core.Rollback.Snapshot("v1.6.1");
		GamerFarm.Core.Rollback.RestoreMissing("1.6.1");   // the older version starting: it knows them all, drops none
		GamerFarm.Core.Rollback.RestoreMissing();          // this one again
		bool waiting = File.Exists(full);
		string note = Path.Combine(cfg, "state", "updated.txt");
		File.WriteAllText(note, $"1.6.1|{cur}|12|3|{DateTime.UtcNow.Ticks}");
		GamerFarm.Core.SelfUpdate.AnnounceIfJustUpdated();
		Check("going back and forth: back from a version that knew every setting, the copy for that pair is done once the update is in",
			waiting && !File.Exists(full) && File.Exists(full[..^".zip".Length] + "-applied.zip"),
			string.Join(" ", Directory.GetFiles(GamerFarm.Core.Rollback.Folder).Select(Path.GetFileName)));

		// On trial, only once it has said it's fine: put back, the older version runs again and the copy is still needed then.
		const BindingFlags AnyStatic = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
		FieldInfo trialF = typeof(GamerFarm.Core.SelfUpdate).GetField("_trialOk", AnyStatic)!, confirmedF = typeof(GamerFarm.Core.SelfUpdate).GetField("_confirmed", AnyStatic)!;
		object? trialBefore = trialF.GetValue(null), confirmedBefore = confirmedF.GetValue(null);
		string trialCopy = GamerFarm.Core.Rollback.Snapshot("v1.6.2");
		GamerFarm.Core.Rollback.RestoreMissing();

		try {
			trialF.SetValue(null, Path.Combine(cfg, "state", "started.txt"));
			confirmedF.SetValue(null, false);
			typeof(GamerFarm.Core.Rollback).GetMethod("CameForward", AnyStatic)?.Invoke(null, ["1.6.2"]);
			bool heldOn = File.Exists(trialCopy);
			typeof(GamerFarm.Core.Rollback).GetMethod("ConfirmApplied", AnyStatic)!.Invoke(null, []);
			Check("going back and forth: on trial, the copy is done once the new version has said it's fine - not before",
				heldOn && !File.Exists(trialCopy) && File.Exists(trialCopy[..^".zip".Length] + "-applied.zip"), $"{heldOn}");
		} finally {
			trialF.SetValue(null, trialBefore);
			confirmedF.SetValue(null, confirmedBefore);
		}
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── human mode's wait, said as it is: the first sign-in since gamer.farm started is "signed in at", one after a reconnect
//    "signed in again at", each with when it opens ─────────────────────────────────────────────────────────────────
internal static async Task Block169Async() {
	var cfg = new GamerFarm.Config.BotConfig { LegitMode = true, WakeDelayMinMinutes = 30, WakeDelayMaxMinutes = 30 };
	var bot = new GamerFarm.Core.Bot("harness-gate-why", cfg);
	void SetProp(string name, object? value) => typeof(GamerFarm.Core.Bot).GetProperty(name)?.SetValue(bot, value);
	SetProp("State", GamerFarm.Core.BotState.Online);
	DateTime signedIn = DateTime.UtcNow.AddMinutes(-3);
	SetProp("SignIns", 1);
	SetProp("OnlineSince", signedIn);
	var gate = GamerFarm.Modules.HumanGate.OwnDay(bot);
	FieldInfo openAt = typeof(GamerFarm.Modules.HumanGate).GetField("_openAt", BindingFlags.NonPublic | BindingFlags.Instance)!;
	string why = gate.Waiting().ToEnglish();
	DateTime opens = (DateTime) openAt.GetValue(gate)!;
	Check("human gate: closed by the first sign-in since starting, it says so - when it signed in and when it can go ahead, not \"again\" or \"woken up\"",
		why.StartsWith($"it signed in at {Fmt.Clock(signedIn)} - human mode waits a little", StringComparison.Ordinal)
		&& why.EndsWith($"it can go ahead from about {Fmt.Clock(opens)}", StringComparison.Ordinal) && !why.Contains("woke", StringComparison.Ordinal)
		&& (opens > DateTime.UtcNow), why);
	Check("human gate: asking starts the wait the loop's next look would have", (opens != DateTime.MaxValue) && !gate.Open);

	var free = new GamerFarm.Modules.FreeGames(bot);
	string holding = free.Holding().ToEnglish();
	Check("freegames: holding says the same as the gate - signed in, with the times", holding.StartsWith($"it signed in at {Fmt.Clock(signedIn)}", StringComparison.Ordinal), holding);

	DateTime back = DateTime.UtcNow.AddMinutes(-1);
	SetProp("SignIns", 2);
	SetProp("OnlineSince", back);
	string again = gate.Waiting().ToEnglish();
	Check("human gate: a sign-in after a reconnect is \"signed in again\"", again.StartsWith($"it signed in again at {Fmt.Clock(back)} - human mode waits a little", StringComparison.Ordinal), again);

	openAt.SetValue(gate, DateTime.UtcNow.AddSeconds(-1));
	Check("human gate: open once its wait is over - nothing to say", gate.Waiting().IsEmpty);
	gate.Space(20, 20);
	string spaced = gate.Waiting().ToEnglish();
	Check("human gate: spaced out after doing something - said as that", spaced.StartsWith("it did something at ", StringComparison.Ordinal)
		&& spaced.Contains("human mode spaces things out; it can go ahead from about", StringComparison.Ordinal), spaced);

	await bot.DisposeAsync();
}

// ── every command typed goes in the log file with its reply, where it came from, and no secret ───────────────────
internal static async Task Block170Async() {
	string logRoot = Path.Combine(Path.GetTempPath(), "nf-cmdlog-" + Guid.NewGuid().ToString("N"));
	string? folderBefore = Log.Folder;
	bool debugBefore = Log.DebugEnabled;
	Log.Configure(fileLogging: true, debug: false, logRoot);
	var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
	// Every day's file: a run across midnight wrote to one and, named from the clock when it read, looked in the next.
	string File() => string.Concat(Directory.GetFiles(Path.Combine(logRoot, "logs"), "gamerFarm-*.log").Order(StringComparer.Ordinal).Select(static f => System.IO.File.ReadAllText(f)));

	try {
		string reply = await Commands.RunAtThisPcAsync(mgr, "version", "window");
		string firstLine = reply.ReplaceLineEndings("\n").Split('\n')[0];
		string text = File();
		Check("command log: a command typed in the window and its reply land in the log file, marked where it came from",
			text.Contains("|INFO|command|window> version", StringComparison.Ordinal) && text.Contains($"|INFO|command|window  {firstLine}", StringComparison.Ordinal), text);

		string web = System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Web", "WebHost.cs")).Replace("\r\n", "\n");
		string social = System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "Social.cs")).Replace("\r\n", "\n");
		string telegram = System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "TelegramCommands.cs")).Replace("\r\n", "\n");
		string discord = System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "DiscordBot.cs")).Replace("\r\n", "\n");
		Check("command log: the dashboard, Steam chat, Telegram and Discord write theirs too, each named",
			web.Contains("RunAtThisPcAsync(_mgr, body.Line, \"dashboard on this PC\")", StringComparison.Ordinal)
			&& web.Contains("RunLoggedAsync(_mgr, body.Line, \"dashboard from another device\")", StringComparison.Ordinal)
			&& social.Contains("Commands.LogExchange($\"steam chat {Bot.Name} from {who}\", command, answer);", StringComparison.Ordinal)
			&& telegram.Contains("EchoToLog(line, output, \"telegram\");", StringComparison.Ordinal) && discord.Contains("EchoToLog(line, output, \"discord\");", StringComparison.Ordinal)
			&& telegram.Contains("Commands.LineForLog(trimmed)", StringComparison.Ordinal) && discord.Contains("Commands.LineForLog(line)", StringComparison.Ordinal));

		// Secrets: typed as an argument, or said back in a reply.
		(string Line, string Reply, string Secret, string What)[] secrets = [
			("set new SteamPassword hunter2pass", "saved", "hunter2pass", "a Steam password"),
			("set WebPassword dashpw-91827", "saved", "dashpw-91827", "the dashboard password"),
			("set TelegramBotToken 123456789:AAbbCCddEEffGGhhIIjjKKllMMnnOOpp", "saved", "AAbbCCddEEffGGhhIIjjKKllMMnnOOpp", "the Telegram bot token"),
			("set DiscordBotToken MTA5ODc2.discordbot.token-value", "saved", "discordbot.token-value", "the Discord bot token"),
			("set new SharedSecret c2hhcmVkc2VjcmV0eA==", "saved", "c2hhcmVkc2VjcmV0eA==", "an authenticator secret"),
			("answer K7B2X", "thanks", "K7B2X", "a Steam Guard code given as an answer"),
			("/answer mypassw0rd!", "thanks", "mypassw0rd!", "a password given as an answer"),
			("add alt altlogin MyPassw0rd", "Added 'alt'", "MyPassw0rd", "a password typed after 'add'"),
			("2fa", "Steam Guard codes (they change every 30 seconds):\n  new          K7B2X   (12s left)", "K7B2X", "a Steam Guard code in what '2fa' says"),
			("guard new", "new: CR4TF   (9s left)", "CR4TF", "a Steam Guard code from '2fa' under another name"),
			("redeem ABCDE-FGHIJ-KLMNO", "ABCDE-FGHIJ-KLMNO: activated on new", "ABCDE-FGHIJ-KLMNO", "a product key, typed and said back"),
			("import asf C:\\asf\\config apikey=0123456789ABCDEF", "imported", "0123456789ABCDEF", "an API key in an import line"),
			("log 5", "GET /api?access_token=eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.sig", "eyJhbGciOiJIUzI1NiJ9", "a token in a reply")
		];

		foreach ((string line, string said, string secret, string what) in secrets) {
			Commands.LogExchange("telegram", line, said);
		}

		text = File();

		foreach ((string line, string said, string secret, string what) in secrets) {
			Check($"command log: {what} comes out masked", !text.Contains(secret, StringComparison.Ordinal)
				&& !Commands.LineForLog(line).Contains(secret, StringComparison.Ordinal) && !string.Join("\n", Commands.ReplyForLog(line, said)).Contains(secret, StringComparison.Ordinal),
				Commands.LineForLog(line) + " / " + string.Join(" | ", Commands.ReplyForLog(line, said)));
		}

		Check("command log: ...and what isn't secret is still there to read",
			text.Contains("telegram> set new SteamPassword ***", StringComparison.Ordinal) && text.Contains("telegram> add alt altlogin ***", StringComparison.Ordinal)
			&& text.Contains("new          *****   (12s left)", StringComparison.Ordinal) && text.Contains("telegram> redeem [key]", StringComparison.Ordinal), text);

		// A long reply: one entry per line, all at one time, and past 200 lines counted, not written.
		string longReply = string.Join("\n", Enumerable.Range(1, 250).Select(static i => $"row {i}"));
		Commands.LogExchange("dashboard on this PC", "status", longReply);
		string[] rows = [.. File().ReplaceLineEndings("\n").Split('\n').Where(static l => l.Contains("|command|dashboard on this PC", StringComparison.Ordinal))];
		Check("command log: a long reply - a line each, the same time on every one, capped at 200 with how many more",
			(rows.Length == 202) && rows[1].EndsWith("dashboard on this PC  row 1", StringComparison.Ordinal) && rows[200].EndsWith("row 200", StringComparison.Ordinal)
			&& rows[201].EndsWith("dashboard on this PC  … 50 more lines", StringComparison.Ordinal) && (rows.Select(static r => r[..19]).Distinct().Count() == 1),
			$"{rows.Length} {rows.LastOrDefault()}");
	} finally {
		Log.Configure(folderBefore != null, debugBefore, folderBefore != null ? Path.GetDirectoryName(folderBefore)! : logRoot);

		TestTemp.Gone(logRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── tables cut text on whole characters: an emoji at the cut is never left half there ───────────────────────────
internal static async Task Block171Async() {
	// A lone half of a surrogate pair is what a console draws as "�".
	static bool Whole(string s) {
		for (int i = 0; i < s.Length; i++) {
			if (char.IsHighSurrogate(s[i]) && (i + 1 < s.Length) && char.IsLowSurrogate(s[i + 1])) {
				i++;
			} else if (char.IsSurrogate(s[i]) || (s[i] == '�')) {
				return false;
			}
		}

		return true;
	}

	const string Skulls = "💀nocat.lol/gamerfarm💀 (+8)";
	Check("columns: an emoji is two columns, the rest one", (Columns.Width("💀nocat.lol/gamerfarm💀") == 23) && (Columns.Width("abc") == 3) && (Columns.Width("☠️x") == 3),
		$"{Columns.Width("💀nocat.lol/gamerfarm💀")} {Columns.Width("☠️x")}");

	bool fitOk = true, clipOk = true, charsOk = true;
	string fitBad = "", clipBad = "", charsBad = "";

	for (int w = 1; w <= 30; w++) {
		string fit = Columns.Fit(Skulls, w);

		if (!Whole(fit) || (Columns.Width(fit) != w)) {
			fitOk = false;
			fitBad = $"{w}: '{fit}' is {Columns.Width(fit)} wide";
		}

		string clip = Columns.Clip(Skulls, w);

		if (!Whole(clip) || (Columns.Width(clip) > w) || ((Columns.Width(Skulls) > w) && !clip.EndsWith('…'))) {
			clipOk = false;
			clipBad = $"{w}: '{clip}'";
		}

		string chars = Columns.ClipChars(Skulls, w);

		if (!Whole(chars) || (chars.Length > w)) {
			charsOk = false;
			charsBad = $"{w}: '{chars}'";
		}
	}

	Check("columns: cut to every width from 1 to 30, never half an emoji, always exactly that wide", fitOk, fitBad);
	Check("columns: clipped to every width, never half an emoji, never wider, '…' when cut", clipOk, clipBad);
	Check("columns: cut to a number of chars (a chat's limit), never half an emoji", charsOk, charsBad);
	Check("columns: the status table's cut is the whole skull or none of it", Columns.Fit(Skulls, 23) == "💀nocat.lol/gamerfarm… ", $"'{Columns.Fit(Skulls, 23)}'");
	Check("columns: what fits is left alone; padding counts the emoji as two", (Columns.Fit("💀ab", 6) == "💀ab  ") && (Columns.PadRight("💀", 4) == "💀  ") && (Columns.PadRight("toolong", 3) == "toolong"));

	var logPad = typeof(Log).GetMethod("Pad", BindingFlags.NonPublic | BindingFlags.Static)!;
	string padded = (string) logPad.Invoke(null, [Skulls, 23])!;
	Check("columns: Log.Pad (the status table's) cuts on the whole emoji", Whole(padded) && (Columns.Width(padded) == 23), padded);

	// The live board pads and trims with colour codes in the line, which take no columns.
	Type board = typeof(GamerFarm.Windows.LiveConsole);
	var boardPad = board.GetMethod("Pad", BindingFlags.NonPublic | BindingFlags.Static)!;
	var boardTrim = board.GetMethod("Trim", BindingFlags.NonPublic | BindingFlags.Static)!;
	var boardVisible = board.GetMethod("Visible", BindingFlags.NonPublic | BindingFlags.Static)!;
	string coloured = "\x1b[36m💀nocat\x1b[0m💀💀";
	bool boardOk = true;
	string boardBad = "";

	for (int w = 1; w <= 12; w++) {
		string p = (string) boardPad.Invoke(null, [coloured, w])!;
		string t = (string) boardTrim.Invoke(null, [coloured, w])!;

		if (!Whole(p) || !Whole(t) || ((int) boardVisible.Invoke(null, [p])! != w) || ((int) boardVisible.Invoke(null, [t])! > w)) {
			boardOk = false;
			boardBad = $"{w}: '{p.Replace("\x1b", "ESC")}' / '{t.Replace("\x1b", "ESC")}'";
		}
	}

	Check("live board: padded and trimmed around colour codes, never half an emoji, the width it was asked for", boardOk, boardBad);

	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-cut-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		var skull = new GamerFarm.Core.Bot("skull", new GamerFarm.Config.BotConfig());
		typeof(GamerFarm.Core.Bot).GetProperty("Playing")!.SetValue(skull, Skulls);
		bots["skull"] = skull;
		string table = await Commands.RunAsync(mgr, "status");
		string row = table.Split('\n').First(static l => l.TrimStart().StartsWith("skull ", StringComparison.Ordinal));
		Check("status: a custom name with an emoji at the cut - no '�', the emoji whole or gone, the next column still a space away",
			Whole(table) && row.Contains("💀nocat.lol/gamerfarm… ", StringComparison.Ordinal), row);
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── money that went down reads "-$98.82", not "$-98.82" ────────────────────────────────────────────────────────
internal static void Block172() {
	string s = GamerFarm.PriceBook.Symbol;
	Check("money: a fall has its minus in front of the symbol", GamerFarm.PriceBook.Signed(-98.82m) == "-" + s + "98.82", GamerFarm.PriceBook.Signed(-98.82m));
	Check("money: a rise has a plus", GamerFarm.PriceBook.Signed(12.3m) == "+" + s + "12.30", GamerFarm.PriceBook.Signed(12.3m));
	Check("money: no change has no sign", GamerFarm.PriceBook.Signed(0m) == s + "0.00", GamerFarm.PriceBook.Signed(0m));
	Check("money: a fall of a fraction of a cent is no change, not '-$0.00'", GamerFarm.PriceBook.Signed(-0.004m) == s + "0.00", GamerFarm.PriceBook.Signed(-0.004m));
	Check("money: thousands grouped, either way", (GamerFarm.PriceBook.Signed(-1234.5m) == "-" + s + "1,234.50") && (GamerFarm.PriceBook.Signed(1234.5m) == "+" + s + "1,234.50"),
		GamerFarm.PriceBook.Signed(-1234.5m));
	Check("money: percentages likewise - -5.5%, +5.5%, 0.0% (never -0.0%)",
		(GamerFarm.PriceBook.SignedPercent(-5.5) == "-5.5%") && (GamerFarm.PriceBook.SignedPercent(5.5) == "+5.5%")
		&& (GamerFarm.PriceBook.SignedPercent(0) == "0.0%") && (GamerFarm.PriceBook.SignedPercent(-0.04) == "0.0%"),
		$"{GamerFarm.PriceBook.SignedPercent(-5.5)} {GamerFarm.PriceBook.SignedPercent(5.5)} {GamerFarm.PriceBook.SignedPercent(0)} {GamerFarm.PriceBook.SignedPercent(-0.04)}");
	var weeklyMoney = typeof(GamerFarm.Core.WeeklyReport).GetMethod("Money", BindingFlags.NonPublic | BindingFlags.Static)!;
	Check("money: the weekly report (Telegram, Discord) the same way",
		((string) weeklyMoney.Invoke(null, [-2.5m])! == "-" + s + "2.50") && ((string) weeklyMoney.Invoke(null, [2.5m])! == "+" + s + "2.50"),
		(string) weeklyMoney.Invoke(null, [-2.5m])!);

	string app = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot", "app.js"));
	Check("money: the dashboard's money puts a minus in front of the symbol too",
		!app.Contains("cur() + (Number(n) || 0)", StringComparison.Ordinal) && app.Contains("(v < 0 && /[1-9]/.test(shown) ? '-' : '') + cur() + shown", StringComparison.Ordinal));
}

// ── help: a usage as wide as its column goes on its own line, never straight into the description ──────────────
internal static async Task Block173Async() {
	string help = await Commands.RunAsync(new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false }), "help");
	string[] helpLines = help.ReplaceLineEndings("\n").Split('\n');
	List<string> bad = [];

	foreach (CommandDef c in Commands.All) {
		string usage = (c.Display + " " + c.Args).TrimEnd();
		int at = Array.FindIndex(helpLines, l => l.StartsWith("  " + usage, StringComparison.Ordinal));

		if (at < 0) {
			bad.Add(usage + " (not found)");

			continue;
		}

		string line = helpLines[at];
		bool sameLine = line.EndsWith(c.Help, StringComparison.Ordinal) && line[..^c.Help.Length].EndsWith("  ", StringComparison.Ordinal)
			&& (line[..^c.Help.Length].TrimEnd() == "  " + usage);
		bool ownLine = (line == "  " + usage) && (at + 1 < helpLines.Length) && (helpLines[at + 1] == "  " + new string(' ', 44) + c.Help);

		if (!sameLine && !ownLine) {
			bad.Add(line);
		}
	}

	Check("help: every description at least two spaces after its usage, or on its own indented line below", bad.Count == 0, string.Join(" | ", bad));
	Check("help: joingroup's usage (exactly the column's width) wraps",
		helpLines.Contains("  joingroup <account|all> <group link or name>") && !help.Contains("<group link or name>Join", StringComparison.Ordinal));
	Check("help: a usage two short of the column fits with two spaces; one short wraps",
		(Commands.UsageLines(new string('x', 42), 44, "what").Single() == "  " + new string('x', 42) + "  what")
		&& (Commands.UsageLines(new string('x', 43), 44, "what").Length == 2) && (Commands.UsageLines(new string('x', 44), 44, "what")[1] == "  " + new string(' ', 44) + "what"));
}

// ── a '!' or '/' with no command after it says to type one, not "there's no '' command" ─────────────────────────
internal static async Task Block174Async() {
	var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
	string bang = await Commands.RunAsync(mgr, "!");
	string slash = await Commands.RunAsync(mgr, "/");
	string spaced = await Commands.RunAsync(mgr, "! status");
	Check("empty command: '!' alone, or '! status' with a space, says to type a command after the '!'",
		(bang == "Type a command after the '!' - 'help' lists them.") && (spaced == bang), $"{bang} / {spaced}");
	Check("empty command: '/' alone says the same with '/'", slash == "Type a command after the '/' - 'help' lists them.", slash);
}

// ── 2.0.7: a slow command's limit - given up with a warning, never held for ever - and a "still going" line meanwhile ──
internal static async Task Block175Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-slowlimit-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	TimeSpan everyWas = Commands.StillGoingEvery, letGoWas = Commands.LetGoAfter;

	try {
		var lim = new GamerFarm.Core.Bot("lima", new GamerFarm.Config.BotConfig());
		long seq = Log.Recent(1).LastOrDefault()?.Seq ?? 0;

		// Work that listens: stops at the limit, a warning in the log, and the reply says it was given up.
		var limitWatch = System.Diagnostics.Stopwatch.StartNew();
		string stopped = await Commands.SlowAsync(new Commands.Slow("testlimit", "working out what's spare", Key: "testlimit preview", Limit: TimeSpan.FromMilliseconds(300)), [lim],
			static async _ => { await Task.Delay(Timeout.Infinite, Commands.SlowToken); return "never"; }, TimeSpan.FromSeconds(10));
		limitWatch.Stop();
		List<Log.Entry> limitSaid = [.. Log.Since(seq).Where(static e => e.Source == "lima")];
		Check("2.0.7 slow limit: work that never ends is given up at its limit - the reply says so, at once",
			stopped.StartsWith("lima: testlimit preview: given up after", StringComparison.Ordinal) && (limitWatch.Elapsed < TimeSpan.FromSeconds(5)), $"{stopped} ({limitWatch.ElapsedMilliseconds} ms)");
		Check("2.0.7 slow limit: given up is a warning in the log, under the account, with no exception text",
			limitSaid.Any(static e => (e.Level == "WARN") && e.Text.StartsWith("testlimit preview: given up after", StringComparison.Ordinal))
			&& !limitSaid.Any(static e => e.Text.Contains("Exception", StringComparison.Ordinal) || e.Text.Contains("cancel", StringComparison.OrdinalIgnoreCase)),
			string.Join(" / ", limitSaid.Select(static e => $"{e.Level} {e.Text}")));
		string after = await Commands.SlowAsync(new Commands.Slow("testlimit", "working out what's spare", Key: "testlimit preview", Limit: TimeSpan.FromMinutes(5)), [lim],
			static _ => Task.FromResult("lima: done this time"), TimeSpan.FromSeconds(5));
		Check("2.0.7 slow limit: given up, the account isn't held - asking again starts it over", after == "lima: done this time", after);

		// Work that won't listen: let go a little after the limit, all the same.
		Commands.LetGoAfter = TimeSpan.FromMilliseconds(200);
		TaskCompletionSource<string> deaf = new(TaskCreationOptions.RunContinuationsAsynchronously);
		limitWatch.Restart();
		string letGo = await Commands.SlowAsync(new Commands.Slow("testdeaf", "working out what it would sell", Key: "testdeaf preview", Limit: TimeSpan.FromMilliseconds(200)), [lim],
			_ => deaf.Task, TimeSpan.FromSeconds(10));
		Check("2.0.7 slow limit: work that doesn't stop when told is let go soon after - never waited on for ever",
			letGo.StartsWith("lima: testdeaf preview: given up after", StringComparison.Ordinal) && (limitWatch.Elapsed < TimeSpan.FromSeconds(5)), $"{letGo} ({limitWatch.ElapsedMilliseconds} ms)");
		deaf.SetException(new InvalidOperationException("late"));   // its end, after it was let go, is looked at - no lost task
		string deafAgain = await Commands.SlowAsync(new Commands.Slow("testdeaf", "working out what it would sell", Key: "testdeaf preview"), [lim],
			static _ => Task.FromResult("lima: fine"), TimeSpan.FromSeconds(5));
		Check("2.0.7 slow limit: let go, the account isn't held either", deafAgain == "lima: fine", deafAgain);

		// No limit: the token is never cancelled, and quick work answers as ever.
		bool cancellable = true;
		string plain = await Commands.SlowAsync(new Commands.Slow("testplain", "doing it"), [lim],
			_ => { cancellable = Commands.SlowToken.CanBeCanceled; return Task.FromResult("lima: plain"); }, TimeSpan.FromSeconds(5));
		Check("2.0.7 slow limit: a command without a limit has a token that never cancels", (plain == "lima: plain") && !cancellable, $"{plain} {cancellable}");

		// Still going: a line every so often, with the time so far and the market lookups meanwhile, which stacks.
		Commands.StillGoingEvery = TimeSpan.FromMilliseconds(100);
		seq = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		string going = await Commands.SlowAsync(new Commands.Slow("testgoing", "working out what's spare", Key: "testgoing preview"), [lim],
			static async _ => { await Task.Delay(450); return "lima: took a while"; }, TimeSpan.FromSeconds(5));
		List<Log.Entry> goingSaid = [.. Log.Since(seq).Where(static e => (e.Source == "lima") && e.Text.StartsWith("testgoing preview: still going · ", StringComparison.Ordinal))];
		await Task.Delay(300);
		int goingAfter = Log.Since(seq).Count(static e => (e.Source == "lima") && e.Text.StartsWith("testgoing preview: still going · ", StringComparison.Ordinal));
		Check("2.0.7 still going: slow work says so in the log as it goes, with the market lookups meanwhile - and stops once done",
			(going == "lima: took a while") && (goingSaid.Count >= 2) && goingSaid.All(static e => (e.Level == "INFO") && e.Text.EndsWith("market lookup(s) sent meanwhile", StringComparison.Ordinal))
			&& (goingAfter == goingSaid.Count), string.Join(" / ", goingSaid.Select(static e => e.Text)) + $" (after: {goingAfter})");
		Check("2.0.7 still going: the line stacks in the log views", goingSaid.Count > 0 && GamerFarm.Core.LogStack.KindOf(goingSaid[0]) == GamerFarm.Core.LogStack.Heartbeat);
		Check("2.0.7 still going: every 3 minutes live, a preview given up after 30", (everyWas == TimeSpan.FromMinutes(3)) && (Commands.PreviewLimit == TimeSpan.FromMinutes(30))
			&& (letGoWas == TimeSpan.FromMinutes(1)));
	} finally {
		Commands.StillGoingEvery = everyWas;
		Commands.LetGoAfter = letGoWas;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		TestTemp.Gone(tmpRoot);
	}
}

// ── 2.0.7: 'spare preview' and 'sell <account> preview' have the limit, and read its token ───────────────────────────
internal static void Block176() {
	string root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string spareCmd = File.ReadAllText(Path.Combine(root, "Commands.Spare.cs"));
	string cmds = File.ReadAllText(Path.Combine(root, "Commands.cs"));
	Check("2.0.7: 'spare preview' is given up at the preview limit, and its look stops on the token",
		spareCmd.Contains("Key: \"spare preview\", Brief: SpareBrief, Limit: PreviewLimit), bots, static b => SpareRun.RunAsync(b, act: false, SlowToken)", StringComparison.Ordinal));
	Check("2.0.7: 'sell preview' too - and only the preview: listing has no limit",
		cmds.Contains("Key: \"sell \" + doing, Limit: doing == \"preview\" ? PreviewLimit : null);", StringComparison.Ordinal)
		&& cmds.Contains("Seller.PlanAsync(bot, count, ct, read: i => inventory = i)", StringComparison.Ordinal)
		&& cmds.Contains("buyer.WeighDearAsync(inventory, SlowToken)", StringComparison.Ordinal));
	Check("2.0.7: the live look passes its account, so it says how far it is",
		File.ReadAllText(Path.Combine(root, "Core", "SpareRun.cs")).Contains("(rules.Action is 0 or 1) || (GemsChoice(bot.Cfg) == 4), steam, ct, bot.Name)", StringComparison.Ordinal));
}

// ── slow commands answer at once, finish in the background, and aren't started twice ─────────────────────────────
internal static async Task Block177Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-slow-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		var slowA = new GamerFarm.Core.Bot("slowa", new GamerFarm.Config.BotConfig());
		var slowB = new GamerFarm.Core.Bot("slowb", new GamerFarm.Config.BotConfig());
		bots["slowa"] = slowA;
		bots["slowb"] = slowB;

		var watch = System.Diagnostics.Stopwatch.StartNew();
		string queueAll = await Commands.RunAsync(mgr, "queue all");
		Check("queue: an account that isn't signed in says so at once", (watch.Elapsed < TimeSpan.FromSeconds(3))
			&& queueAll.Contains("slowa: not logged in", StringComparison.Ordinal) && queueAll.Contains("slowb: not logged in", StringComparison.Ordinal), queueAll);

		Commands.Slow job = new("testqueue", "going through today's discovery queue", "about 4 minutes");
		TaskCompletionSource<string> finishA = new(TaskCreationOptions.RunContinuationsAsynchronously);
		TaskCompletionSource<string> finishB = new(TaskCreationOptions.RunContinuationsAsynchronously);
		watch.Restart();
		string first = await Commands.SlowAsync(job, [slowA, slowB], b => b == slowA ? finishA.Task : finishB.Task, TimeSpan.Zero);
		Check("slow: answers straight away, a line per account, saying how long and where the answer goes",
			(watch.Elapsed < TimeSpan.FromSeconds(2))
			&& first.Contains("slowa: going through today's discovery queue now - about 4 minutes; the log says when it's done", StringComparison.Ordinal)
			&& first.Contains("slowb: going through today's discovery queue now - about 4 minutes; the log says when it's done", StringComparison.Ordinal), first);

		string again = await Commands.SlowAsync(job, [slowA], static _ => Task.FromResult("started twice"), TimeSpan.Zero);
		Check("slow: a second one while the first is going says it's already going, and starts nothing",
			again == "slowa: already going through today's discovery queue - the log says when it's done", again);

		finishA.SetResult("slowa: looked through 12 game(s) in the discovery queue");
		finishB.SetResult("slowb: looked through 12 game(s) in the discovery queue");
		bool logged = false;

		for (int i = 0; (i < 50) && !logged; i++) {
			await Task.Delay(20);
			logged = Log.Recent(500).Any(static e => (e.Source == "slowa") && (e.Text == "looked through 12 game(s) in the discovery queue"));
		}

		Check("slow: the answer goes to the log under the account's name when it's done - the name said once, not again in the line", logged
			&& !Log.Recent(500).Any(static e => (e.Source == "slowa") && e.Text.StartsWith("slowa: looked through", StringComparison.Ordinal)));

		string after = await Commands.SlowAsync(job, [slowA], static _ => Task.FromResult("slowa: quick"), TimeSpan.FromSeconds(5));
		Check("slow: once it's done it can run again - and a quick one is the reply itself", after == "slowa: quick", after);

		string mixed = await Commands.SlowAsync(job, [slowA, slowB], static b => Task.FromResult($"{b.Name}: done"), TimeSpan.FromSeconds(5),
			oneAtATime: true, cannot: b => b == slowA ? "slowa: not logged in" : null);
		Check("slow: accounts that can't answer in their place, in order", mixed == "slowa: not logged in" + Environment.NewLine + "slowb: done", mixed);

		string failed = await Commands.SlowAsync(job, [slowB], static async _ => {
			await Task.Delay(300);

			throw new InvalidOperationException("Steam went away");
		}, TimeSpan.FromMilliseconds(50));
		Check("slow: past its wait it says it's still going", failed == "slowb: still going through today's discovery queue - the log says when it's done", failed);

		// Polled, not a fixed wait: on a busy machine the background failure took longer than 600 ms to land.
		var going = (IEnumerable) typeof(Commands).GetField("Going", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
		bool warned = false;

		for (int i = 0; (i < 250) && !warned; i++) {
			await Task.Delay(20);

			lock (going) {
				warned = !going.Cast<object>().Any(static o => o.ToString()!.Contains("testqueue slowb", StringComparison.Ordinal)) && Log.Recent(500).Any(static e => (e.Source == "slowb") && (e.Level == "WARN") && e.Text.Contains("Steam went away", StringComparison.Ordinal));
			}
		}

		string retried = await Commands.SlowAsync(job, [slowB], static _ => Task.FromResult("slowb: fine"), TimeSpan.FromSeconds(5));
		Check("slow: one that failed in the background is warned about and can be started again",
			(retried == "slowb: fine") && Log.Recent(500).Any(static e => (e.Source == "slowb") && (e.Level == "WARN") && e.Text.Contains("Steam went away", StringComparison.Ordinal)), retried);

		// From Steam chat the log can't be read - 'log' is refused there - so the answer goes back to the chat when it's done,
		// to every chat that asked. Anywhere else it still says the log has it.
		var lateReply = typeof(Commands).GetField("LateReply", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)
			as AsyncLocal<(Action<string>? Tell, (string Text, string As)[]? Hidden)>;
		List<string> told = [];

		async Task<string> FromChat(Func<Task<string>> run) {
			lateReply!.Value = (s => {
				lock (told) {
					told.Add(s);
				}
			}, null);

			return await run();
		}

		if (lateReply == null) {
			Check("slow: from Steam chat the answer is sent back there when it's done", false, "nothing to send it back with");
		} else {
			TaskCompletionSource<string> finishC = new(TaskCreationOptions.RunContinuationsAsynchronously);
			string chat = await FromChat(() => Commands.SlowAsync(job, [slowA], _ => finishC.Task, TimeSpan.Zero));
			string chatAgain = await FromChat(() => Commands.SlowAsync(job, [slowA], static _ => Task.FromResult("started twice"), TimeSpan.Zero));
			string pcAgain = await Commands.SlowAsync(job, [slowA], static _ => Task.FromResult("started twice"), TimeSpan.Zero);
			Check("slow: from Steam chat it says the answer comes back there, not that the log has it",
				(chat == "slowa: going through today's discovery queue now - about 4 minutes; the answer comes here when it's done")
				&& (chatAgain == "slowa: already going through today's discovery queue - the answer comes here when it's done"), $"{chat} / {chatAgain}");
			Check("slow: ...and from anywhere else, that the log has it", pcAgain == "slowa: already going through today's discovery queue - the log says when it's done", pcAgain);

			finishC.SetResult("slowa: looked through 9 game(s) in the discovery queue");
			int count = 0;

			for (int i = 0; (i < 250) && (count < 2); i++) {
				await Task.Delay(20);

				lock (told) {
					count = told.Count;
				}
			}

			await Task.Delay(100);   // and no third

			lock (told) {
				Check("slow: from Steam chat the answer is sent back when it's done - once to each chat that asked",
					(told.Count == 2) && told.All(static t => t == "slowa: looked through 9 game(s) in the discovery queue"), string.Join(" | ", told));
			}

			string quick = await FromChat(() => Commands.SlowAsync(job, [slowA], static _ => Task.FromResult("slowa: quick"), TimeSpan.FromSeconds(5)));
			await Task.Delay(100);

			lock (told) {
				Check("slow: one done within its wait is the reply itself, not sent again", (quick == "slowa: quick") && (told.Count == 2), $"{quick}; told {told.Count}");
			}
		}

		string social = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "Social.cs"));
		Check("steam chat: a command from it hands over where a late answer goes", social.Contains("Commands.RunAsync(command, Bot.Name, ", StringComparison.Ordinal));
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── persona <account> says what it shows, like gamename <account> ─────────────────────────────────────────────
internal static async Task Block178Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-persona-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	try {
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		var robot = new GamerFarm.Core.Bot("probot", new GamerFarm.Config.BotConfig { OnlineStatus = 7 });
		var person = new GamerFarm.Core.Bot("pperson", new GamerFarm.Config.BotConfig { LegitMode = true, OnlineStatus = 1 });
		bots["probot"] = robot;
		bots["pperson"] = person;

		string shown = await Commands.RunAsync(mgr, "persona probot");
		Check("persona: the account alone says what it shows and its setting, not the usage",
			shown.StartsWith("probot: signed out, so friends see it offline - set to invisible", StringComparison.Ordinal)
			&& shown.Contains("'persona probot <state>' changes it (online, offline, busy, away, snooze, looking to trade, looking to play, invisible)", StringComparison.Ordinal)
			&& !shown.Contains("Human mode", StringComparison.Ordinal), shown);
		string human = await Commands.RunAsync(mgr, "persona pperson");
		Check("persona: on a human-mode account it says human mode sets it through the day",
			human.Contains("set to online", StringComparison.Ordinal) && human.Contains("Human mode sets it through the day", StringComparison.Ordinal), human);
		string set = await Commands.RunAsync(mgr, "persona probot looking to trade");
		Check("persona: with a state it still sets it", (robot.Cfg.OnlineStatus == 5) && (set == "probot: looking to trade"), set);
		string bare = await Commands.RunAsync(mgr, "persona");
		Check("persona: bare, the usage", bare.StartsWith("persona <account>", StringComparison.Ordinal), bare);
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── a slow command cut short by a sign-out is said plainly, and leaves no lost task behind ─────────────────────────────
internal static async Task Block179Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-slowfail-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

	List<string> lost = [];
	void Lost(object? sender, UnobservedTaskExceptionEventArgs e) {
		string seen = e.Exception.ToString();

		if (seen.Contains("SlowAsync", StringComparison.Ordinal) || seen.Contains("slowfail marker", StringComparison.Ordinal)) {
			lock (lost) {
				lost.Add(seen.Split('\n')[0]);
			}
		}
	}

	TaskScheduler.UnobservedTaskException += Lost;

	try {
		// Never signed in, as an account that signed out partway is by the time Steam drops what it had out.
		var gone = new GamerFarm.Core.Bot("sfgone", new GamerFarm.Config.BotConfig());
		var other = new GamerFarm.Core.Bot("sfother", new GamerFarm.Config.BotConfig());
		long seq = Log.Recent(1).LastOrDefault()?.Seq ?? 0;

		// Past the hand-off: the reply has gone, and nothing but SlowAsync itself is left to see how it ended.
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
		static async Task<string> HandOff(GamerFarm.Core.Bot bot, Exception thrown, string what) =>
			await Commands.SlowAsync(new Commands.Slow(what, "going through today's discovery queue"), [bot], async _ => {
				await Task.Delay(150);

				throw thrown;
			}, TimeSpan.Zero);

		string cut = await HandOff(gone, new SteamKit2.AsyncJobFailedException(), "queue");
		string real = await HandOff(other, new InvalidOperationException("the market page said no (slowfail marker)"), "sell");
		string unnamed = await Commands.SlowAsync(new Commands.Slow("match", "working out card swaps"), static async () => {
			await Task.Delay(150);

			throw new SteamKit2.AsyncJobFailedException();
		}, TimeSpan.Zero);

		Check("slow: a job that goes on past the reply says so first", cut.StartsWith("sfgone: going through", StringComparison.Ordinal) && real.StartsWith("sfother: going through", StringComparison.Ordinal), cut + " / " + real);

		await Task.Delay(800);

		for (int i = 0; i < 3; i++) {
			GC.Collect();
			GC.WaitForPendingFinalizers();
		}

		await Task.Delay(100);
		Check("slow: a job that fails after the hand-off leaves no lost task behind", lost.Count == 0, string.Join(" / ", lost));

		List<Log.Entry> said = [.. Log.Since(seq)];
		List<Log.Entry> gones = [.. said.Where(static e => e.Source == "sfgone")];
		Check("slow: cut short by the account signing out is one plain INFO line, no warning or error",
			gones.Any(static e => (e.Level == "INFO") && (e.Text == "the discovery queue stopped - sfgone signed out before it was done; it's done again next time"))
			&& !gones.Any(static e => e.Level is "WARN" or "ERROR"), string.Join(" / ", gones.Select(static e => $"{e.Level} {e.Text}")));

		List<Log.Entry> others = [.. said.Where(static e => e.Source == "sfother")];
		Check("slow: a real failure is a warning with its cause in plain words",
			others.Any(static e => (e.Level == "WARN") && (e.Text == "'sell' stopped before it was done: the market page said no (slowfail marker)")), string.Join(" / ", others.Select(static e => $"{e.Level} {e.Text}")));

		List<Log.Entry> shown = [.. said.Where(static e => (e.Level != "DEBUG") && (e.Source is "sfgone" or "sfother" || e.Text.Contains("'match'", StringComparison.Ordinal)))];
		Check("slow: no 'Exception of type' text and no exception type in a line people see",
			shown.Count > 0 && !shown.Any(static e => e.Text.Contains("Exception", StringComparison.Ordinal)), string.Join(" / ", shown.Select(static e => $"{e.Level} {e.Text}")));
		Check("slow: Steam dropping a request with nobody signed out is a warning that says so",
			shown.Any(static e => (e.Source == "gamer.farm") && (e.Level == "WARN") && (e.Text == "'match' stopped before it was done: Steam dropped the request")), unnamed);

		string quick = await Commands.SlowAsync(new Commands.Slow("bans", "looking up its bans"), [gone], static _ => throw new SteamKit2.AsyncJobFailedException(), TimeSpan.FromSeconds(5));
		Check("slow: cut short inside the reply's wait, the reply says it plainly too",
			quick == "sfgone: the ban look stopped - sfgone signed out before it was done; 'bans' looks again once it's signed in", quick);

		// The lost-task handler: a cancellation is a warning saying where, not the red line.
		Exception where;

		try {
			Commands.UsageLines(null!, 44, "what");
			where = new InvalidOperationException("didn't throw");
		} catch (Exception e) {
			where = e;
		}

		long seq2 = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		Log.OnUnobservedTask(null, new UnobservedTaskExceptionEventArgs(new AggregateException(new SteamKit2.AsyncJobFailedException())));
		List<Log.Entry> handler = [.. Log.Since(seq2).Where(static e => e.Level != "DEBUG")];
		Check("lost task: one only cut off is a warning, not an error",
			handler.Count == 1 && (handler[0].Level == "WARN") && handler[0].Text.Contains("cut off partway", StringComparison.Ordinal), string.Join(" / ", handler.Select(static e => $"{e.Level} {e.Text}")));
		// Where the null is hit depends on what the JIT inlines: Commands.UsageLines on x64, the Columns.Width it calls on Apple silicon. Either is "where in gamer.farm".
		Check("lost task: it says where in gamer.farm it was when it can", Log.WhereFrom(where) is "Commands.UsageLines" or "Columns.Width", Log.WhereFrom(where) + " | " + where.StackTrace);
	} finally {
		TaskScheduler.UnobservedTaskException -= Lost;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── going back holds off the right version, keeps a skip, and puts it back if it doesn't go in ─────────────────────
internal static async Task Block180Async() {
	const BindingFlags AnyStatic = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
	Type su = typeof(GamerFarm.Core.SelfUpdate);
	Type uc = typeof(GamerFarm.Core.UpdateCheck);
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-hold-" + Guid.NewGuid().ToString("N"));
	string zips = Path.Combine(tmpRoot, "zips");
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	Directory.CreateDirectory(zips);
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	string state = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state");
	string exe = FakeProgram.ExeFor(FakeProgram.Here);
	string cur = Build.Version;
	int[] parts = [.. cur.Split('.').Select(int.Parse)];
	string newer = $"{parts[0]}.{parts[1]}.{parts[2] + 1}";
	PropertyInfo latestP = uc.GetProperty("Latest", AnyStatic)!;
	string? Hold(string? latest, string target) {
		latestP.SetValue(null, latest);

		return GamerFarm.Core.Rollback.HoldOff(target);
	}

	var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
	GamerFarm.Core.BotManager? hostBefore = Commands.Host;
	PropertyInfo startP = su.GetProperty("StartSwap", AnyStatic)!, exitP = su.GetProperty("ExitForSwap", AnyStatic)!;
	PropertyInfo pickerP = typeof(Commands).GetProperty("FilePicker", AnyStatic)!, pickingP = typeof(Commands).GetProperty("Picking", AnyStatic)!;
	object? startBefore = startP.GetValue(null), exitBefore = exitP.GetValue(null);
	Func<IEnumerable<GamerFarm.Core.Bot>>? fleetBefore = GamerFarm.Core.SelfUpdate.Fleet;
	long Mark() => Log.Recent(1).LastOrDefault()?.Seq ?? 0;
	bool Said(long since, string english) => Log.Since(since).Any(e => e.Said.ToEnglish().Contains(english, StringComparison.Ordinal));

	// A pretend GitHub on this PC, for the list of releases: the newest is newer than this build.
	System.Net.Sockets.TcpListener listener = new(System.Net.IPAddress.Loopback, 0);
	listener.Start();
	int port = ((System.Net.IPEndPoint) listener.LocalEndpoint).Port;
	List<string> askedFor = [];
	CancellationTokenSource stopServing = new();
	string Mine(string v) => OperatingSystem.IsWindows() ? $"gamer.farm-v{v}-portable.zip" : $"gamer.farm-v{v}_{GamerFarm.Core.Platform.ReleaseRid}.zip";
	byte[] releases = System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new[] {
		new { tag_name = "v" + newer, draft = false, prerelease = false, assets = new[] { new { name = Mine(newer), browser_download_url = $"http://127.0.0.1:{port}/zips/x.zip", size = 1234 } } }
	}));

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
				lock (askedFor) {
					askedFor.Add(path);
				}
				bool found = path == "/releases";
				byte[] body = found ? releases : System.Text.Encoding.UTF8.GetBytes("{\"message\":\"Not Found\"}");
				await ns.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 {(found ? "200 OK" : "404 Not Found")}\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
				await ns.WriteAsync(body);
			}
		}
	});

	Environment.SetEnvironmentVariable("GAMERFARM_UPDATE_FEED", $"http://127.0.0.1:{port}/latest.json");

	try {
		// Which version to hold off going back to 1.0.1.
		Check("hold off: the newest release newer than this one - nothing held off, so a skip typed for it stays", Hold("v" + newer, "1.0.1") == null);
		Check("hold off: the newest release in between (a build tried out from a file) - that release", Hold("v1.0.2", "1.0.1") == "v1.0.2");
		Check("hold off: the newest release is this one - this one", Hold("v" + cur, "1.0.1") == "v" + cur);
		Check("hold off: the newest release older than the target, or not known - this one", (Hold("v1.0.0", "1.0.1") == "v" + cur) && (Hold(null, "1.0.1") == "v" + cur));
		latestP.SetValue(null, null);

		// Going back that didn't go in: the skip goes back to what it was before going back held a version off.
		MethodInfo keep = su.GetMethod("KeepSkipBefore", AnyStatic)!;
		string skipBefore = Path.Combine(state, "update-skip-before.txt");
		string failed = Path.Combine(state, "update-failed.txt");
		GamerFarm.Core.UpdateCheck.Skipped = "v8.8.8";
		keep.Invoke(null, ["v1.0.1"]);
		GamerFarm.Core.UpdateCheck.Skipped = "v" + cur;   // as the handover holds it off
		File.WriteAllText(failed, "crashed back:1.0.1");
		GamerFarm.Core.SelfUpdate.AnnounceIfJustUpdated();
		Check("going back didn't start: the skip from before is put back, and its note goes",
			(GamerFarm.Core.UpdateCheck.Skipped == "v8.8.8") && !File.Exists(skipBefore), GamerFarm.Core.UpdateCheck.Skipped ?? "null");

		GamerFarm.Core.UpdateCheck.Skipped = null;
		keep.Invoke(null, ["1.0.1"]);
		GamerFarm.Core.UpdateCheck.Skipped = "v" + cur;
		File.WriteAllText(failed, "crashed back:1.0.1");
		GamerFarm.Core.SelfUpdate.AnnounceIfJustUpdated();
		Check("going back didn't start: nothing skipped before - nothing skipped now", GamerFarm.Core.UpdateCheck.Skipped == null, GamerFarm.Core.UpdateCheck.Skipped ?? "null");

		File.WriteAllText(skipBefore, $"{cur}|1.0.2|v8.8.8");
		GamerFarm.Core.UpdateCheck.Skipped = "v" + cur;
		File.WriteAllText(failed, "crashed back:1.0.1");
		GamerFarm.Core.SelfUpdate.AnnounceIfJustUpdated();
		Check("going back didn't start: a note for another version going back is never used", GamerFarm.Core.UpdateCheck.Skipped == "v" + cur, GamerFarm.Core.UpdateCheck.Skipped ?? "null");
		File.Delete(skipBefore);
		GamerFarm.Core.UpdateCheck.Skipped = null;

		// Docker and a service: the version asked for, by hand.
		string byHand = GamerFarm.Core.SelfUpdate.ByHandTo("v1.0.1").ToEnglish();
		Check("update to, by hand: that version's own way in - its tag in Docker, its release page and zip as a service",
			GamerFarm.Core.Platform.InContainer
				? byHand.Contains("git checkout v1.0.1", StringComparison.Ordinal)
				: byHand.Contains(GamerFarm.Core.SelfUpdate.ReleasePage("1.0.1"), StringComparison.Ordinal) && byHand.Contains("gamer.farm-v1.0.1_", StringComparison.Ordinal), byHand);
		string commands = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Commands.cs")).Replace("\r\n", "\n");
		int fromFile = commands.IndexOf("private static async Task<string> UpdateFromFile(", StringComparison.Ordinal);
		Check("update to, by hand: going back saves the settings first there too; update file says \"by hand\" before \"only at this PC\"",
			commands.Contains("if (!SelfUpdate.Supported) {\n\t\t\tif (!UpdateCheck.IsOlderThanThisBuild(version)) {\n\t\t\t\treturn SelfUpdate.ByHandTo(version).ToString();\n\t\t\t}\n\n\t\t\ttry {\n\t\t\t\tRollback.Snapshot(version);", StringComparison.Ordinal)
			&& (fromFile > 0) && (commands.IndexOf("if (!SelfUpdate.Supported) {", fromFile, StringComparison.Ordinal) < commands.IndexOf("if (!atThisPc) {", fromFile, StringComparison.Ordinal)));

		// "At this PC" stays with the command typed: a loop it starts doesn't carry it on. The window to pick a file is one -
		// started inside 'update file' typed here; a Steam-chat master's 'update file' from in there is still refused.
		string bot = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "Bot.cs")).Replace("\r\n", "\n");
		Check("at this PC: an account's loop is started clean, taking nothing from the command that started it",
			bot.Contains("ExecutionContext.SuppressFlow();\n\n\t\t\ttry {\n\t\t\t\t_pump = Task.Run(() => Pump(ct), CancellationToken.None);", StringComparison.Ordinal));
		Commands.Host = mgr;

		if (GamerFarm.Core.SelfUpdate.Supported) {
			string? fromSteam = null, fromChat = null;
			pickerP.SetValue(null, (Func<Task<string?>>) (async () => {
				fromSteam = await Commands.RunAsync("update file", "someaccount");
				fromChat = await Commands.RunAsync(mgr, "update file");

				return null;
			}));
			await Commands.RunAtThisPcAsync(mgr, "update file");
			await (Task) pickingP.GetValue(null)!;
			Check("at this PC: started inside a command typed here, Steam chat and Telegram still aren't at this PC",
				(fromSteam?.Contains("only works at this PC", StringComparison.Ordinal) == true) && (fromChat?.Contains("only works at this PC", StringComparison.Ordinal) == true),
				$"{fromSteam} / {fromChat}");
			pickerP.SetValue(null, null);

			// Going back from a file, the newest release not looked at yet and newer than this one - skipped by hand. And the
			// zip has a config/ and a logs/ of its own, as one made from somebody's folder would.
			string olderZip = FakeProgram.Zip(Path.Combine(zips, Mine("1.6.0")), new Version(1, 6, 0),
				extra: [("config/gamerFarm.json", "{}"), ("Logs/old.log", "someone else's log")]);

			System.Diagnostics.ProcessStartInfo? swapped = null;
			bool exited = false;
			startP.SetValue(null, (Action<System.Diagnostics.ProcessStartInfo>) (p => swapped = p));
			exitP.SetValue(null, (Action) (() => exited = true));
			GamerFarm.Core.SelfUpdate.Fleet = static () => [];
			uc.GetField("_releases", AnyStatic)!.SetValue(null, null);
			GamerFarm.Core.UpdateCheck.Skipped = "v" + newer;
			long before = Mark();
			string going = await Commands.RunAtThisPcAsync(mgr, $"update file {olderZip} force");
			for (int i = 0; (i < 120) && !exited; i++) {
				await Task.Delay(500);
			}

			string staged = swapped?.Environment["NF_STAGED"] ?? "";
			string work = swapped?.Environment["NF_WORK"] ?? "";
			Check("update file, going back: the newest release is asked for first when it isn't known", askedFor.Contains("/releases"), string.Join(" ", askedFor));
			Check("update file, going back: a newer release skipped by hand stays skipped, and nothing says this one is held off",
				exited && (GamerFarm.Core.UpdateCheck.Skipped == "v" + newer) && going.Contains("Your settings are saved first", StringComparison.Ordinal)
				&& !going.Contains("won't install by itself", StringComparison.Ordinal), $"{exited} {GamerFarm.Core.UpdateCheck.Skipped} | {going}");
			Check("update file, going back: the skip as it was is kept, to put back if it doesn't go in",
				File.Exists(skipBefore) && (File.ReadAllText(skipBefore) == $"{cur}|1.6.0|v{newer}"), File.Exists(skipBefore) ? File.ReadAllText(skipBefore) : "none");
			Check("update file: the zip's own config/ and logs/ are left out - never copied over these, never in the added list - and said",
				(staged.Length > 0) && File.Exists(Path.Combine(staged, exe))
				&& !Directory.GetDirectories(staged).Any(static d => Path.GetFileName(d).ToLowerInvariant() is "config" or "logs")
				&& !File.ReadAllLines(Path.Combine(work, "added.txt")).Any(static l => l.StartsWith("config", StringComparison.OrdinalIgnoreCase) || l.StartsWith("logs", StringComparison.OrdinalIgnoreCase))
				&& Said(before, "update: left out the config/ folder in the zip") && Said(before, "update: left out the Logs/ folder in the zip"), staged);

			su.GetField("_busy", AnyStatic)!.SetValue(null, 0);
			su.GetField("_handedOver", AnyStatic)!.SetValue(null, false);
			if (work.Length > 0) {
				try {
					Directory.Delete(work, true);
				} catch (IOException) {
				}
			}
			foreach (string left in new[] { "updated.txt", "update-verify.txt", "update-notes.txt", "update-skip-before.txt" }) {
				File.Delete(Path.Combine(state, left));
			}
		}
	} finally {
		Environment.SetEnvironmentVariable("GAMERFARM_UPDATE_FEED", null);
		stopServing.Cancel();
		listener.Stop();
		pickerP.SetValue(null, null);
		startP.SetValue(null, startBefore);
		exitP.SetValue(null, exitBefore);
		GamerFarm.Core.SelfUpdate.Fleet = fleetBefore;
		Commands.Host = hostBefore;
		GamerFarm.Core.UpdateCheck.Skipped = null;
		latestP.SetValue(null, null);
		uc.GetField("_releases", AnyStatic)!.SetValue(null, null);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── bringing settings back: a file that doesn't read, and a start that's a new version on trial ───────────────────────
internal static void Block181() {
	const BindingFlags AnyStatic = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
	Type su = typeof(GamerFarm.Core.SelfUpdate);
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-bring-back-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	string cfg = GamerFarm.Config.ConfigStore.ConfigDir;
	FieldInfo trialF = su.GetField("_trialOk", AnyStatic)!, confirmedF = su.GetField("_confirmed", AnyStatic)!;
	object? trialBefore = trialF.GetValue(null), confirmedBefore = confirmedF.GetValue(null);
	void Drop(string file, params string[] keys) {
		var json = (System.Text.Json.Nodes.JsonObject) System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
		foreach (string key in keys) {
			json.Remove(key);
		}
		File.WriteAllText(file, json.ToJsonString());
	}
	string Notes(List<GamerFarm.Core.Rollback.Note> notes) => string.Join(" | ", notes.Select(static n => n.Detail ?? n.Line.ToEnglish()));

	try {
		GamerFarm.Config.ConfigStore.SaveGlobal(new GamerFarm.Config.GlobalConfig { UpdateCheckHours = 7 });
		GamerFarm.Config.ConfigStore.SaveBot("rbdup", new GamerFarm.Config.BotConfig { DiscoveryQueue = 2 });
		GamerFarm.Config.ConfigStore.SaveBot("rbok", new GamerFarm.Config.BotConfig { DiscoveryQueue = 2 });
		string copy = GamerFarm.Core.Rollback.Snapshot("v1.0.1");
		string applied = copy[..^".zip".Length] + "-applied.zip";

		// Back on this version: one file not JSON at all, one with a name in it twice - and one fine, missing a setting.
		File.WriteAllText(Path.Combine(cfg, "gamerFarm.json"), "{ not json");
		File.WriteAllText(Path.Combine(cfg, "rbdup.json"), "{\"SteamLogin\": \"a\", \"SteamLogin\": \"b\"}");
		Drop(Path.Combine(cfg, "rbok.json"), "DiscoveryQueue");
		List<GamerFarm.Core.Rollback.Note> notes = [];
		Exception? thrown = null;

		try {
			notes = GamerFarm.Core.Rollback.RestoreMissing();
		} catch (Exception e) {
			thrown = e;
		}

		Check("bringing back: a file that doesn't read - not JSON, or a name in it twice - doesn't stop the start, and the rest come back",
			(thrown == null) && File.ReadAllText(Path.Combine(cfg, "rbok.json")).Contains("DiscoveryQueue", StringComparison.Ordinal)
			&& notes.Any(static n => n.Detail?.Contains("passed over gamerFarm.json", StringComparison.Ordinal) == true)
			&& notes.Any(static n => n.Detail?.Contains("passed over rbdup.json", StringComparison.Ordinal) == true), thrown?.ToString() ?? Notes(notes));
		Check("bringing back: ...and with a file passed over, the copy isn't marked as done - it tries again next start", File.Exists(copy) && !File.Exists(applied));
		string program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Program.cs")).Replace("\r\n", "\n");
		Check("bringing back: nothing it throws stops gamer.farm starting - said, and the settings load as they are",
			program.Contains("try {\n\tbroughtBack = Rollback.RestoreMissing();\n} catch (Exception e) {", StringComparison.Ordinal));

		// Fixed, and started as a new version on trial: filled in, but marked as done only once the trial is over - put back,
		// the version before drops them again and the copy has to still be there.
		GamerFarm.Config.ConfigStore.SaveGlobal(new GamerFarm.Config.GlobalConfig());
		Drop(Path.Combine(cfg, "gamerFarm.json"), "UpdateCheckHours");
		File.Delete(Path.Combine(cfg, "rbdup.json"));
		trialF.SetValue(null, Path.Combine(tmpRoot, "started.txt"));
		confirmedF.SetValue(null, false);
		List<GamerFarm.Core.Rollback.Note> onTrial = GamerFarm.Core.Rollback.RestoreMissing();
		Check("bringing back: on trial, the settings come back but the copy isn't marked as done yet",
			GamerFarm.Core.SelfUpdate.OnTrial && (GamerFarm.Config.ConfigStore.LoadGlobal().UpdateCheckHours == 7) && File.Exists(copy) && !File.Exists(applied), Notes(onTrial));
		GamerFarm.Core.SelfUpdate.ConfirmStarted();
		Check("bringing back: ...and once the trial says it's fine, it is", !File.Exists(copy) && File.Exists(applied));
	} finally {
		trialF.SetValue(null, trialBefore);
		confirmedF.SetValue(null, confirmedBefore);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── secrets while an update is on trial: an encrypted one isn't written plain, and a plain one is sealed once it's over ──
internal static void Block182() {
	const BindingFlags AnyStatic = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
	Type su = typeof(GamerFarm.Core.SelfUpdate);
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-trialsec-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	string cfg = GamerFarm.Config.ConfigStore.ConfigDir;
	string keysFile = Path.Combine(cfg, "state", "keys.json");
	FieldInfo trialF = su.GetField("_trialOk", AnyStatic)!, confirmedF = su.GetField("_confirmed", AnyStatic)!;
	object? trialBefore = trialF.GetValue(null), confirmedBefore = confirmedF.GetValue(null);
	MethodInfo reload = typeof(GamerFarm.Core.KeyQueue).GetMethod("Reload", AnyStatic)!;
	bool Has(string file, string text) => File.ReadAllText(file).Contains(text, StringComparison.Ordinal);

	try {
		// Encrypted before the update: saved during the trial, it stays encrypted.
		reload.Invoke(null, []);
		GamerFarm.Core.KeyQueue.Add(["TRIAL-ENC01-AAAAA"]);
		GamerFarm.Config.ConfigStore.SaveBot("trialenc", new GamerFarm.Config.BotConfig { SteamLogin = "trialenc", SteamParentalCode = "7391" });
		trialF.SetValue(null, Path.Combine(tmpRoot, "started.txt"));
		confirmedF.SetValue(null, false);
		GamerFarm.Core.KeyQueue.Add(["TRIAL-ENC02-BBBBB"]);
		GamerFarm.Config.ConfigStore.SaveBot("trialenc", new GamerFarm.Config.BotConfig { SteamLogin = "trialenc", SteamParentalCode = "7391" });
		Check("trial: the key queue encrypted before the update isn't written plain during it", GamerFarm.Core.SelfUpdate.OnTrial
			&& !Has(keysFile, "TRIAL-ENC01-AAAAA") && !Has(keysFile, "TRIAL-ENC02-BBBBB"));
		Check("trial: ...nor a Family View PIN that was encrypted", !Has(Path.Combine(cfg, "trialenc.json"), "\"7391\""));

		// Plain before the update (the version before wrote it so): left plain during the trial, encrypted once it's over.
		File.WriteAllText(keysFile, """[{"Key":"TRIAL-PLN01-CCCCC","AddedAt":1,"Tries":0,"NotBefore":0}]""");
		reload.Invoke(null, []);
		GamerFarm.Core.KeyQueue.Add(["TRIAL-PLN02-DDDDD"]);
		File.WriteAllText(Path.Combine(cfg, "trialpln.json"), """{ "SteamLogin": "trialpln", "SteamParentalCode": "2468" }""");
		GamerFarm.Config.BotConfig? pln = GamerFarm.Config.ConfigStore.LoadBot("trialpln");
		Check("trial: a key queue that was plain stays plain while on trial - the version before reads it", Has(keysFile, "TRIAL-PLN02-DDDDD"));
		Check("trial: ...and a plain Family View PIN too", (pln?.SteamParentalCode == "2468") && Has(Path.Combine(cfg, "trialpln.json"), "\"2468\""));
		GamerFarm.Core.SelfUpdate.ConfirmStarted();
		Check("trial: once the trial says it's fine, the key queue is encrypted", !Has(keysFile, "TRIAL-PLN01-CCCCC") && !Has(keysFile, "TRIAL-PLN02-DDDDD"));
		Check("trial: ...and every account's file too", !Has(Path.Combine(cfg, "trialpln.json"), "\"2468\"")
			&& (GamerFarm.Config.ConfigStore.LoadBot("trialpln")?.SteamParentalCode == "2468"));
	} finally {
		trialF.SetValue(null, trialBefore);
		confirmedF.SetValue(null, confirmedBefore);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		reload.Invoke(null, []);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── going back that started but didn't go in: the settings copy taken for it goes too ──────────────────────────────────
internal static void Block183() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-backgone-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	string state = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state");
	string backups = GamerFarm.Core.Rollback.Folder;
	Directory.CreateDirectory(backups);
	string cur = Build.Version;
	string? skippedBefore = GamerFarm.Core.UpdateCheck.Skipped;
	string Copy(string name) { string p = Path.Combine(backups, name); File.WriteAllText(p, "zip"); return p; }
	// The copy itself a real one, as 'update to' takes it: a start reads it through, finds nothing missing, and only then may
	// it go - one it couldn't read stays for the next start (see Rollback.DiscardPending).
	string taken = GamerFarm.Core.Rollback.Snapshot("v1.0.1");
	byte[] real = File.ReadAllBytes(taken);
	File.Delete(taken);
	string mine = $"before-1.0.1-from-{cur}-20261006-143000.zip";
	string Mine() { string p = Path.Combine(backups, mine); File.WriteAllBytes(p, real); GamerFarm.Core.Rollback.RestoreMissing(); return p; }
	// Left alone every time: one already used, one for another version, and one taken by another version going back.
	string done = Copy($"before-1.0.1-from-{cur}-20261001-120000-applied.zip");
	string other = Copy($"before-1.0.0-from-{cur}-20261002-120000.zip");
	string fromElse = Copy("before-1.0.1-from-0.0.1-20261003-120000.zip");
	bool Others() => File.Exists(done) && File.Exists(other) && File.Exists(fromElse);
	void Note(string to) => File.WriteAllText(Path.Combine(state, "updated.txt"), $"{cur}|{to}|1|1|{DateTime.UtcNow.Ticks}");
	void Failed(string code) => File.WriteAllText(Path.Combine(state, "update-failed.txt"), code);

	try {
		string copy = Mine();
		Failed("crashed back:1.0.1");
		GamerFarm.Core.SelfUpdate.AnnounceIfJustUpdated();
		Check("going back didn't start: the settings copy taken for it goes, the others stay", !File.Exists(copy) && Others());

		copy = Mine();
		Failed("crashed file:1.0.1");
		GamerFarm.Core.SelfUpdate.AnnounceIfJustUpdated();
		Check("going back from an older zip didn't start: its copy goes too", !File.Exists(copy) && Others());

		copy = Mine();
		Note("1.0.1");
		Failed("busy 1234");
		GamerFarm.Core.SelfUpdate.AnnounceIfJustUpdated();
		Check("going back stopped by another copy running: its copy goes", !File.Exists(copy) && Others());

		copy = Mine();
		Note("1.0.1");
		Failed("8");
		GamerFarm.Core.SelfUpdate.AnnounceIfJustUpdated();
		Check("going back whose files couldn't be copied in: its copy goes", !File.Exists(copy) && Others());

		copy = Mine();
		Note("1.0.1");
		GamerFarm.Core.SelfUpdate.AnnounceIfJustUpdated();
		Check("going back that didn't start, with no code left: its copy goes", !File.Exists(copy) && Others());
	} finally {
		GamerFarm.Core.UpdateCheck.Skipped = skippedBefore;
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── freegames: a look stopped by a sign-out still saves what it decided ──────────────────────────────────────────────
internal static async Task Block184Async() {
	const BindingFlags AnyInst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
	const BindingFlags AnyStatic = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
	Type fgT = typeof(GamerFarm.Modules.FreeGames);
	PropertyInfo fetchP = fgT.GetProperty("Fetch", AnyStatic)!, claimP = fgT.GetProperty("Claim", AnyStatic)!, pausesP = fgT.GetProperty("NoPauses", AnyStatic)!;
	object? fetchBefore = fetchP.GetValue(null), claimBefore = claimP.GetValue(null);
	FieldInfo giveawaysF = fgT.GetField("_giveaways", AnyStatic)!;
	var verdicts = (IDictionary) fgT.GetField("Verdicts", AnyStatic)!.GetValue(null)!;
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-freegames-save-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	string search = System.Text.Json.JsonSerializer.Serialize(new { success = 1, total_count = 2,
		results_html = "<a href=\"https://store.example/app/3999201/\" data-ds-appid=\"3999201\">x</a><a href=\"https://store.example/app/3999202/\" data-ds-appid=\"3999202\">y</a>" },
		new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
	Task<string?> FakeStore(string url, CancellationToken ct) {
		if (url.Contains("/search/results/", StringComparison.Ordinal)) {
			return Task.FromResult<string?>(search);
		}

		string id = url.Contains("3999201", StringComparison.Ordinal) ? "3999201" : "3999202";

		return Task.FromResult<string?>(url.Contains("filters=packages", StringComparison.Ordinal)
			? """{"ID":{"success":true,"data":{"package_groups":[{"subs":[{"packageid":5UB,"price_in_cents_with_discount":0}]}]}}}""".Replace("ID", id).Replace("5UB", "5" + id[1..])
			: """{"ID":{"success":true,"data":{"type":"game","name":"Fake Save Giveaway ID","is_free":false,"price_overview":{"discount_percent":100}}}}""".Replace("ID", id));
	}
	// The first claim goes through, and the account signs out while it's out: the look stops before the second.
	Task<GamerFarm.Modules.FreeGames.ClaimResult> FakeClaim(GamerFarm.Core.Bot b, uint id, bool app, CancellationToken ct) {
		typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(b, GamerFarm.Core.BotState.Stopped);

		return Task.FromResult(new GamerFarm.Modules.FreeGames.ClaimResult(true, SteamKit2.EPurchaseResultDetail.NoDetail, default));
	}
	var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
	var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager).GetField("_bots", AnyInst)!.GetValue(mgr)!;
	var b = new GamerFarm.Core.Bot("fgsave", new GamerFarm.Config.BotConfig { ClaimFree = GamerFarm.Modules.FreeClaims.Games });
	void Fresh() {
		giveawaysF.SetValue(null, (DateTime.MinValue, new List<string>()));
		lock (verdicts) {
			verdicts.Clear();
		}
	}

	try {
		fetchP.SetValue(null, (Func<string, CancellationToken, Task<string?>>) FakeStore);
		claimP.SetValue(null, (Func<GamerFarm.Core.Bot, uint, bool, CancellationToken, Task<GamerFarm.Modules.FreeGames.ClaimResult>>) FakeClaim);
		pausesP.SetValue(null, true);
		Fresh();
		typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(b, GamerFarm.Core.BotState.Online);
		typeof(GamerFarm.Core.WebSession).GetProperty("Ready")!.SetValue(typeof(GamerFarm.Core.Bot).GetProperty("Web", AnyInst)!.GetValue(b), true);
		var owned = new List<GamerFarm.Core.Library.Entry> { new(730, "CS2", 100, DateTime.MinValue, 0) };
		typeof(GamerFarm.Core.Library).GetField("_games", AnyInst)!.SetValue(b.Library, owned);
		typeof(GamerFarm.Core.Library).GetField("_byApp", AnyInst)!.SetValue(b.Library, owned.ToDictionary(static e => e.AppId));
		typeof(GamerFarm.Core.Library).GetProperty("Ready")!.SetValue(b.Library, true);
		b.AddModule(new GamerFarm.Modules.FreeGames(b));
		bots["fgsave"] = b;

		string said = await Commands.RunAsync(mgr, "freegames fgsave");
		string statePath = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "freegames-fgsave.json");
		Check("freegames: a look stopped by a sign-out still saves the game it had just claimed", File.Exists(statePath)
			&& File.ReadAllText(statePath).Contains("g/3999201", StringComparison.Ordinal), said);
	} finally {
		fetchP.SetValue(null, fetchBefore);
		claimP.SetValue(null, claimBefore);
		pausesP.SetValue(null, false);
		Fresh();
		await b.DisposeAsync();
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 'update to' in Docker: the way back to the newest is said in full - checking main out alone leaves the older one built ──
internal static void Block185() {
	// Only said inside a container, which this never is - so read from the source, as it's written.
	string selfUpdate = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "SelfUpdate.cs"));
	Check("update to, by hand in Docker: coming back is checkout main, then pull, then build again",
		selfUpdate.Contains("to come back: git checkout main, then git pull, then docker compose up -d --build\", v);", StringComparison.Ordinal)
		&& !selfUpdate.Contains("git checkout main brings back the newest", StringComparison.Ordinal));
}

// ── going back: a file that didn't start, a zip's own backups/, the copy by hand, a copy that doesn't read ──
internal static async Task Block186Async() {
	const BindingFlags AnyStatic = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
	Type su = typeof(GamerFarm.Core.SelfUpdate);
	Type uc = typeof(GamerFarm.Core.UpdateCheck);
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-going-back-files-" + Guid.NewGuid().ToString("N"));
	string zips = Path.Combine(tmpRoot, "zips");
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
	Directory.CreateDirectory(zips);
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	string cfg = GamerFarm.Config.ConfigStore.ConfigDir;
	string state = Path.Combine(cfg, "state");
	string cur = Build.Version;
	int[] parts = [.. cur.Split('.').Select(int.Parse)];
	string newer = $"{parts[0]}.{parts[1]}.{parts[2] + 1}";
	PropertyInfo latestP = uc.GetProperty("Latest", AnyStatic)!;
	PropertyInfo startP = su.GetProperty("StartSwap", AnyStatic)!, exitP = su.GetProperty("ExitForSwap", AnyStatic)!;
	object? startBefore = startP.GetValue(null), exitBefore = exitP.GetValue(null);
	Func<IEnumerable<GamerFarm.Core.Bot>>? fleetBefore = GamerFarm.Core.SelfUpdate.Fleet;
	var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
	long Mark() => Log.Recent(1).LastOrDefault()?.Seq ?? 0;
	bool Said(long since, string english) => Log.Since(since).Any(e => e.Said.ToEnglish().Contains(english, StringComparison.Ordinal));
	string Src(string rel) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", rel)).Replace("\r\n", "\n");

	// The program for each kind of computer, and a gamer.farm zip: see FakeProgram.
	byte[] Elf(ushort machine) => FakeProgram.Elf(machine);
	byte[] MachO(uint cpu) => FakeProgram.MachO(cpu);
	byte[] mz = FakeProgram.For("win-x64");
	byte[] Here() => FakeProgram.For(FakeProgram.Here);
	string exeHere = FakeProgram.ExeFor(FakeProgram.Here);
	string MakeZip(string file, Version v, string exe, byte[] program, params string[] extra)
		=> FakeProgram.Zip(Path.Combine(zips, file), v, exe: exe, program: program, extra: extra.Select(static n => (n, "someone else's")));
	(string? V, string Why) Look(string path, string rid) {
		var (v, why) = ((string?, GamerFarm.Core.Said)) su.GetMethod("LookInZipFor", AnyStatic)!.Invoke(null, [path, rid])!;
		return (v, why.ToEnglish());
	}

	try {
		// 1. Going back from a file ('update file <older zip> force') that didn't start: the skip from before goes back.
		MethodInfo keep = su.GetMethod("KeepSkipBefore", AnyStatic)!;
		string skipBefore = Path.Combine(state, "update-skip-before.txt");
		string failed = Path.Combine(state, "update-failed.txt");
		GamerFarm.Core.UpdateCheck.Skipped = "v8.8.8";
		keep.Invoke(null, ["1.0.0"]);
		GamerFarm.Core.UpdateCheck.Skipped = "v" + cur;   // as the handover holds it off
		File.WriteAllText(failed, "crashed file:1.0.0");
		GamerFarm.Core.SelfUpdate.AnnounceIfJustUpdated();
		Check("update file, going back didn't start: the skip from before is put back, and its note goes",
			(GamerFarm.Core.UpdateCheck.Skipped == "v8.8.8") && !File.Exists(skipBefore)
			&& (GamerFarm.Core.SelfUpdate.LastFailure?.Contains("gamer.farm 1.0.0 from the file didn't start", StringComparison.Ordinal) == true),
			$"{GamerFarm.Core.UpdateCheck.Skipped} {File.Exists(skipBefore)} {GamerFarm.Core.SelfUpdate.LastFailure}");

		File.WriteAllText(skipBefore, $"{cur}|1.0.0|v8.8.8");
		GamerFarm.Core.UpdateCheck.Skipped = null;
		File.WriteAllText(failed, "crashed file:9.9.9");
		GamerFarm.Core.SelfUpdate.AnnounceIfJustUpdated();
		Check("update file, a newer one didn't start: a note for another version going back isn't used, and doesn't stay behind",
			(GamerFarm.Core.UpdateCheck.Skipped == null) && !File.Exists(skipBefore), $"{GamerFarm.Core.UpdateCheck.Skipped} {File.Exists(skipBefore)}");
		File.Delete(skipBefore);

		// 2. A zip with a backups/ folder of its own: this install's backups (one a day, by date) aren't written over.
		if (GamerFarm.Core.SelfUpdate.Supported) {
			string withBackups = MakeZip(OperatingSystem.IsWindows() ? "gamer.farm-v9.9.9-portable.zip" : $"gamer.farm-v9.9.9_{GamerFarm.Core.Platform.ReleaseRid}.zip",
				new Version(9, 9, 9), exeHere, Here(), "Backups/gamer.farm-backup-2026-10-06.zip");
			System.Diagnostics.ProcessStartInfo? swapped = null;
			bool exited = false;
			startP.SetValue(null, (Action<System.Diagnostics.ProcessStartInfo>) (p => swapped = p));
			exitP.SetValue(null, (Action) (() => exited = true));
			GamerFarm.Core.SelfUpdate.Fleet = static () => [];
			long before = Mark();
			string going = await Commands.RunAtThisPcAsync(mgr, $"update file {withBackups}");
			for (int i = 0; (i < 120) && !exited; i++) {
				await Task.Delay(500);
			}

			string staged = swapped?.Environment["NF_STAGED"] ?? "";
			string work = swapped?.Environment["NF_WORK"] ?? "";
			Check("update file: the zip's own backups/ is left out too - this install's backup of the day isn't written over - and said",
				exited && (staged.Length > 0) && File.Exists(Path.Combine(staged, exeHere))
				&& !Directory.GetDirectories(staged).Any(static d => Path.GetFileName(d).Equals("backups", StringComparison.OrdinalIgnoreCase))
				&& !File.ReadAllLines(Path.Combine(work, "added.txt")).Any(static l => l.StartsWith("backups", StringComparison.OrdinalIgnoreCase))
				&& Said(before, "update: left out the Backups/ folder in the zip"), $"{exited} {staged} | {going}");

			su.GetField("_busy", AnyStatic)!.SetValue(null, 0);
			su.GetField("_handedOver", AnyStatic)!.SetValue(null, false);
			if (work.Length > 0) {
				try {
					Directory.Delete(work, true);
				} catch (IOException) {
				}
			}
			foreach (string left in new[] { "updated.txt", "update-verify.txt", "update-notes.txt", "update-skip-before.txt" }) {
				File.Delete(Path.Combine(state, left));
			}
		}

		// 3. 'update to' in Docker or as a service: the copy is taken, and the older version goes in by hand - later. The same
		// version starting again first (a restart, the PC rebooting) leaves the copy for after the older one has been.
		GamerFarm.Config.ConfigStore.SaveGlobal(new GamerFarm.Config.GlobalConfig { UpdateCheckHours = 7 });
		string copy = GamerFarm.Core.Rollback.Snapshot("v1.0.1");
		string applied = copy[..^".zip".Length] + "-applied.zip";
		GamerFarm.Core.Rollback.RestoreMissing(cur);
		Check("going back by hand: this same version starting again first leaves the copy waiting", File.Exists(copy) && !File.Exists(applied));
		var global = (System.Text.Json.Nodes.JsonObject) System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(cfg, "gamerFarm.json")))!;
		global.Remove("UpdateCheckHours");   // what the older version does to it
		File.WriteAllText(Path.Combine(cfg, "gamerFarm.json"), global.ToJsonString());
		GamerFarm.Core.Rollback.RestoreMissing(cur);
		Check("going back by hand: ...so once the older one has been, the setting it dropped comes back - and then the copy is done",
			(GamerFarm.Config.ConfigStore.LoadGlobal().UpdateCheckHours == 7) && !File.Exists(copy) && File.Exists(applied));

		// 4. The copy's own file has a name in it twice: passed over, and the copy is done anyway - tried again at every start,
		// it kept every saved login in config/backups for good.
		Directory.Delete(GamerFarm.Core.Rollback.Folder, true);
		GamerFarm.Config.ConfigStore.SaveBot("rbtwice", new GamerFarm.Config.BotConfig { DiscoveryQueue = 2 });
		string copy4 = GamerFarm.Core.Rollback.Snapshot("v1.0.1");

		using (var z = System.IO.Compression.ZipFile.Open(copy4, System.IO.Compression.ZipArchiveMode.Update)) {
			z.GetEntry("config/rbtwice.json")!.Delete();
			using StreamWriter w = new(z.CreateEntry("config/rbtwice.json").Open());
			w.Write("{\"DiscoveryQueue\": 2, \"DiscoveryQueue\": 3}");
		}

		List<GamerFarm.Core.Rollback.Note> twice = GamerFarm.Core.Rollback.RestoreMissing(newer);
		Check("bringing back: a file in the copy that doesn't read - the copy is done anyway, and the log says which file",
			!File.Exists(copy4) && File.Exists(copy4[..^".zip".Length] + "-applied.zip") && twice.Any(static n => n.Detail?.Contains("rbtwice.json", StringComparison.Ordinal) == true),
			string.Join(" | ", twice.Select(static n => n.Detail ?? n.Line.ToEnglish())));

		// 5. 'update file' off Windows: the zip is judged by what's in it, not its name - a download renamed "(1)" goes in.
		string linuxRenamed = MakeZip("gamer.farm-v1.7.4_linux-x64 (1).zip", new Version(1, 7, 4), "gamerFarm", Elf(62));
		string anyName = MakeZip("download.zip", new Version(1, 7, 4), "gamerFarm", Elf(62));
		string linuxArm = MakeZip("gamer.farm-v1.7.4_linux-arm64.zip", new Version(1, 7, 4), "gamerFarm", Elf(183));
		string mac = MakeZip("gamer.farm-v1.7.4_osx-arm64 (2).zip", new Version(1, 7, 4), "gamerFarm", MachO(0x0100000C));
		string windowsZip = MakeZip("gamer.farm-v1.7.4-portable.zip", new Version(1, 7, 4), "gamerFarm.exe", mz);
		Check("update file off Windows: a renamed zip, or any name, with the program for this computer is taken",
			(Look(linuxRenamed, "linux-x64").V == "1.7.4") && (Look(anyName, "linux-x64").V == "1.7.4") && (Look(mac, "osx-arm64").V == "1.7.4"),
			$"{Look(linuxRenamed, "linux-x64").Why} | {Look(anyName, "linux-x64").Why} | {Look(mac, "osx-arm64").Why}");
		Check("update file off Windows: what really is for another kind of computer still says so - another chip, a Mac, Windows",
			Look(linuxArm, "linux-x64").Why.Contains("another kind of computer", StringComparison.Ordinal)
			&& Look(mac, "linux-arm64").Why.Contains("another kind of computer", StringComparison.Ordinal)
			&& Look(mac, "osx-x64").Why.Contains("another kind of computer", StringComparison.Ordinal)
			&& Look(linuxRenamed, "osx-x64").Why.Contains("another kind of computer", StringComparison.Ordinal)
			&& Look(windowsZip, "linux-x64").Why.Contains("another kind of computer", StringComparison.Ordinal)
			&& (Look(linuxArm, "linux-arm64").V == "1.7.4"),
			$"{Look(linuxArm, "linux-x64").Why} | {Look(mac, "linux-arm64").Why} | {Look(windowsZip, "linux-x64").Why}");
		Check("update file on Windows: as it was - by its name",
			(Look(windowsZip, "win-x64").V == "1.7.4") && Look(linuxRenamed, "win-x64").Why.Contains("another kind of computer", StringComparison.Ordinal));

		// 6. ~ is the home folder, as a shell has it.
		if (GamerFarm.Core.SelfUpdate.Supported) {
			string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			string name = "nf-tilde-" + Guid.NewGuid().ToString("N") + ".zip";
			string slash = await Commands.RunAtThisPcAsync(mgr, $"update file ~/{name}");
			string back = OperatingSystem.IsWindows() ? await Commands.RunAtThisPcAsync(mgr, $"update file ~\\{name}") : slash;
			Check("update file: ~/ (and ~\\ on Windows) is the home folder",
				slash.Contains("there's no file at " + Path.Combine(home, name), StringComparison.Ordinal)
				&& back.Contains("there's no file at " + Path.Combine(home, name), StringComparison.Ordinal), $"{slash} | {back}");
		}

		// 7. The dashboard's "go back": what it says is held off is what will be, for each version.
		MethodInfo? holdsFor = typeof(GamerFarm.Web.WebHost).GetMethod("HoldsFor", AnyStatic);
		Dictionary<string, string?>? Holds(string? latest, params string[] older) {
			latestP.SetValue(null, latest);
			return (Dictionary<string, string?>?) holdsFor?.Invoke(null, [older]);
		}
		var nothing = Holds("v" + newer, "1.0.1");
		var between = Holds("v1.0.2", "1.0.1", "1.0.0");
		var self = Holds("v" + cur, "1.0.1");
		latestP.SetValue(null, null);
		Check("go back, dashboard: the server says what each version would hold off - nothing, the newest release, or this one",
			(nothing != null) && nothing.ContainsKey("1.0.1") && (nothing["1.0.1"] == null)
			&& (between?["1.0.1"] == "1.0.2") && (between["1.0.0"] == "1.0.2") && (self?["1.0.1"] == cur));
		string js = Src("src/GamerFarm/wwwroot/app.js");
		int ask = js.IndexOf("async function askGoBack(", StringComparison.Ordinal);
		string askBody = ask < 0 ? "" : js[ask..js.IndexOf("\nasync function goBack(", ask, StringComparison.Ordinal)];
		Check("go back, dashboard: the dialog words it from that, never as this version whatever is held",
			Src("src/GamerFarm/Web/WebHost.cs").Contains("Holds = HoldsFor(older),", StringComparison.Ordinal)
			&& askBody.Contains("r.Holds", StringComparison.Ordinal) && !js.Contains("update accept brings it back.\", r.Current", StringComparison.Ordinal), askBody);

		// 8. The words: Docker can't 'update file', and the console counts as this PC.
		string startHere = System.Text.RegularExpressions.Regex.Replace(Src("docs/start-here.md"), @"\s+", " ");   // as it reads, not as it's wrapped
		Check("docs: a path is typed on Linux or a Mac, and Docker is updated by hand",
			!startHere.Contains("On Linux, a Mac or in Docker, type the path", StringComparison.Ordinal) && startHere.Contains("On Linux or a Mac, type the path", StringComparison.Ordinal));
		string commandsSrc = Src("src/GamerFarm/Commands.cs");
		Check("update file: the help, the refusal, the command list and the guide count the console as this PC",
			commandsSrc.Contains("Only in the gamer.farm window or its console, or the dashboard on this PC.", StringComparison.Ordinal)
			&& commandsSrc.Contains("\"update file only works at this PC - in the gamer.farm window or its console, or the dashboard opened on this PC.", StringComparison.Ordinal)
			&& Src("docs/COMMANDS.md").Contains("Only in the gamer.farm window or its console, or the dashboard on this PC.", StringComparison.Ordinal)
			&& startHere.Contains("only works in the gamer.farm window or its console, or the dashboard opened on this PC", StringComparison.Ordinal));
	} finally {
		startP.SetValue(null, startBefore);
		exitP.SetValue(null, exitBefore);
		GamerFarm.Core.SelfUpdate.Fleet = fleetBefore;
		GamerFarm.Core.UpdateCheck.Skipped = null;
		latestP.SetValue(null, null);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── the window: the line shown is masked as the log masks it (what's masked: the secrets table) ─────────────────────────
internal static void Block187() {
	string mw = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Windows", "MainWindow.cs"));
	Check("window: the line shown and the up-arrow history are masked as the log masks them - 'add ... password', a product key",
		mw.Contains("new Core.Said(\"> \" + Commands.LineForLog(line))", StringComparison.Ordinal) && !mw.Contains("Commands.ForLog(", StringComparison.Ordinal)
		&& (Commands.LineForLog("add alt login hunter2") != "add alt login hunter2") && (Commands.LineForLog("redeem ABCDE-FGHIJ-KLMNO") != "redeem ABCDE-FGHIJ-KLMNO"));
}

// ── 'freegames <account>' with claiming off: the gate's wait runs from the real sign-in, not the first time it's asked ──
internal static async Task Block188Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-freeoff-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	var bot = new GamerFarm.Core.Bot("harness-free-off", new GamerFarm.Config.BotConfig {
		LegitMode = true, ClaimFree = GamerFarm.Modules.FreeClaims.Off, WakeDelayMinMinutes = 30, WakeDelayMaxMinutes = 30
	});

	try {
		typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(bot, GamerFarm.Core.BotState.Online);
		typeof(GamerFarm.Core.Bot).GetProperty("OnlineSince")!.SetValue(bot, DateTime.UtcNow.AddMinutes(-1));
		var free = new GamerFarm.Modules.FreeGames(bot);
		await free.StartAsync();

		// Until the wait has started, not just until the gate is there: the gate is made a moment before its wait starts, and
		// a second was too little on a busy machine.
		object? gate = null;
		FieldInfo openAt = typeof(GamerFarm.Modules.HumanGate).GetField("_openAt", BindingFlags.NonPublic | BindingFlags.Instance)!;
		bool waitStarted = false;

		for (int i = 0; (i < 500) && !waitStarted; i++) {
			await Task.Delay(20);
			gate = typeof(GamerFarm.Modules.FreeGames).GetField("_gate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(free);
			waitStarted = (gate != null) && ((DateTime) openAt.GetValue(gate)! != DateTime.MaxValue);
		}

		await free.StopAsync();
		Check("freegames off: the loop still starts the gate's wait once it's signed in, as it does when on", waitStarted);

		if (gate != null) {
			openAt.SetValue(gate, DateTime.UtcNow.AddSeconds(-1));
		}

		Check("freegames off: asked once that wait is over, it can go ahead - not a fresh wait the first time", waitStarted && free.Holding().IsEmpty, free.Holding().ToEnglish());
	} finally {
		await bot.DisposeAsync();
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── human mode's wait after a break spent offline says "back from a break", not "signed in again" ─────────────────────
internal static async Task Block189Async() {
	const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Instance;
	var bot = new GamerFarm.Core.Bot("harness-gate-back", new GamerFarm.Config.BotConfig { LegitMode = true, WakeDelayMinMinutes = 30, WakeDelayMaxMinutes = 30 });
	DateTime signedIn = DateTime.UtcNow.AddHours(-2);
	typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(bot, GamerFarm.Core.BotState.Online);
	typeof(GamerFarm.Core.Bot).GetProperty("OnlineSince")!.SetValue(bot, signedIn);
	var hm = new GamerFarm.Modules.HumanMode(bot);
	bot.AddModule(hm);
	void HSet(string name, object value) => typeof(GamerFarm.Modules.HumanMode).GetField(name, I)!.SetValue(hm, value);
	HSet("_ticked", true);
	HSet("_phase", GamerFarm.Modules.HumanMode.Phase.ShortBreak);
	HSet("_warmedUp", true);
	HSet("_gateArmedFor", signedIn);
	HSet("_offlineBreak", true);

	var gate = GamerFarm.Modules.HumanGate.OwnDay(bot);
	bool shut = !gate.Open;
	Check("offline break: human mode says it's on one", GamerFarm.Modules.HumanMode.OnOfflineBreak(bot) && shut);
	HSet("_offlineBreak", false);
	DateTime back = DateTime.UtcNow;
	string why = gate.Waiting().ToEnglish();
	Check("offline break: the wait after it is 'back from a break' with the time it came back, not 'signed in again'",
		!GamerFarm.Modules.HumanMode.OnOfflineBreak(bot) && why.StartsWith("it was back from a break at ", StringComparison.Ordinal)
		&& (why.Contains(Fmt.Clock(back), StringComparison.Ordinal) || why.Contains(Fmt.Clock(back.AddMinutes(1)), StringComparison.Ordinal))
		&& !why.Contains("signed in again", StringComparison.Ordinal), why);
	Check("offline break: none without human mode", !GamerFarm.Modules.HumanMode.OnOfflineBreak(new GamerFarm.Core.Bot("harness-gate-robot", new GamerFarm.Config.BotConfig())));
	await bot.DisposeAsync();
}
}
