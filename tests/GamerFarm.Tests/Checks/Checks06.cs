using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── the Windows startup entry stays with the copy that has it; the main game can be taken out of the weights ─────
internal static void Block117() {
	string src = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string program = File.ReadAllText(Path.Combine(src, "Program.cs"));
	string wi = File.ReadAllText(Path.Combine(src, "Windows", "WindowsIntegration.cs"));
	int keep = wi.IndexOf("public static void KeepInStep(bool enabled)", StringComparison.Ordinal);
	string keepBody = keep < 0 ? "" : wi[keep..Math.Min(wi.Length, keep + 1200)];
	// Read, not run: a test that writes the real Run key is how a test copy took the owner's startup entry.
	// Every start pointed the entry at itself, so a test copy made from the real settings took it, and once its
	// folder was deleted the entry pointed at nothing and was cleared.
	Check("startup: a start leaves another copy's entry alone, and only takes one that's missing or points at nothing",
		program.Contains("WindowsIntegration.KeepInStep(global.StartWithWindows)", StringComparison.Ordinal)
		&& !program.Contains("WindowsIntegration.SetStartWithWindows(global.StartWithWindows)", StringComparison.Ordinal)
		&& keepBody.Contains("!StartsThisExe(current) && File.Exists(ExeOf(current))", StringComparison.Ordinal)
		&& keepBody.IndexOf("File.Exists", StringComparison.Ordinal) < keepBody.IndexOf("SetStartWithWindows(true)", StringComparison.Ordinal),
		keep < 0 ? "KeepInStep not found" : "");

	string js = File.ReadAllText(Path.Combine(src, "wwwroot", "app.js"));
	// No × on the main row: once the list had a game, nothing on the page could empty it again.
	Check("weights: the main game has a remove button, and the next game up keeps its share",
		js.Contains("onclick=\"dropWeight(0)\"", StringComparison.Ordinal)
		&& js.Contains("if (index === 0) rows[0].weight = before[0].weight;", StringComparison.Ordinal));
}

// ── grind lengths, closing during a handover, the swap script, the self-test's clock ─────────────────
internal static async Task Block118Async() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	string repo = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..");
	string Src(string rel) => File.ReadAllText(Path.Combine(repo, "src", "GamerFarm", rel)).Replace("\r\n", "\n");

	// Full-width digits: \d took them and double.Parse threw on them.
	bool digitsThrew = false;
	bool fullWidth = true;

	try {
		fullWidth = GamerFarm.Commands.TryHours("\uFF13", out _) || GamerFarm.Commands.TryHours("\uFF11h\uFF13\uFF10m", out _) || GamerFarm.Commands.TryHours("\u0663", out _);
	} catch (FormatException) {
		digitsThrew = true;
	}

	Check("grind: full-width or other scripts' digits are refused, not thrown on", !digitsThrew && !fullWidth);
	Check("grind: under a minute is refused - 0.5m, 0.01 hours, 30 seconds' worth",
		!GamerFarm.Commands.TryHours("0.5m", out _) && !GamerFarm.Commands.TryHours("0.01", out _) && !GamerFarm.Commands.TryHours("0.0001h", out _));
	Check("grind: ...and a minute exactly still counts", GamerFarm.Commands.TryHours("1m", out double oneMinute) && (Math.Abs(oneMinute - (1.0 / 60)) < 1e-9)
		&& GamerFarm.Commands.TryHours("1min", out _) && GamerFarm.Commands.TryHours("0.5h", out _));

	// Closing goes up under the handover's lock: while a handover holds it, the flag waits, so it can't slip in between
	// the check and the swap starting.
	FieldInfo exitFlag = typeof(Commands).GetField("_exitRequested", S)!;
	bool exitBefore = Commands.ExitRequested;
	Action? handlerBefore = Commands.ExitHandler;
	bool flagWhileHeld = true;

	try {
		exitFlag.SetValue(null, false);
		Commands.ExitHandler = null;
		using ManualResetEventSlim holding = new(), letGo = new();
		System.Threading.Lock gate = (System.Threading.Lock) typeof(GamerFarm.Core.SelfUpdate).GetField("HandoverGate", S)!.GetValue(null)!;
		Thread holder = new(() => {
			lock (gate) {
				holding.Set();
				letGo.Wait(TimeSpan.FromSeconds(10));
			}
		});
		holder.Start();
		holding.Wait(TimeSpan.FromSeconds(10));
		Task closing = Task.Run(Commands.RequestExit);
		Thread.Sleep(200);
		flagWhileHeld = Commands.ExitRequested;
		letGo.Set();
		holder.Join();
		await closing.WaitAsync(TimeSpan.FromSeconds(10));
		Check("exit: closing waits for a handover in progress, then goes up", !flagWhileHeld && Commands.ExitRequested);
	} finally {
		exitFlag.SetValue(null, exitBefore);
		Commands.ExitHandler = handlerBefore;
	}

	// The swap script: a stopped copy is waited for, then killed; the Terminal route keeps the options.
	string swap = ((string) typeof(GamerFarm.Core.SelfUpdate).GetField("UnixSwapScript", S)!.GetValue(null)!).Replace("\r\n", "\n");
	int stopAt = swap.IndexOf("stop_new() {", StringComparison.Ordinal);
	string stopBody = stopAt < 0 ? "" : swap[stopAt..swap.IndexOf("\n}\n", stopAt, StringComparison.Ordinal)];
	Check("swap script: a copy being put back is waited for (up to a minute), then killed, before the old one starts",
		stopBody.Contains("while kill -0 \"$p\" 2>/dev/null && [ \"$n\" -lt 60 ]; do sleep 1;", StringComparison.Ordinal) && stopBody.Contains("kill -9 \"$p\"", StringComparison.Ordinal)
		&& stopBody.Contains("while [ -n \"$(from_here)\" ] && [ \"$n\" -lt 60 ]", StringComparison.Ordinal) && stopBody.Contains("for p in $(from_here); do kill -9", StringComparison.Ordinal)
		&& !swap.Contains("sleep 3", StringComparison.Ordinal));
	string startCommand = File.ReadAllText(Path.Combine(repo, "tools", "macos", "start.command"));
	Check("swap script: the Terminal route hands its options over in restart-args.txt, and start.command reads them",
		swap.Contains("printf '%s\\n' \"$@\" > \"$NF_HERE/restart-args.txt\"", StringComparison.Ordinal)
		&& swap.Contains("grep -q 'restart-args.txt' \"$NF_HERE/start.command\"", StringComparison.Ordinal)
		&& startCommand.Contains("done < restart-args.txt", StringComparison.Ordinal) && startCommand.Contains("rm -f restart-args.txt", StringComparison.Ordinal)
		&& (startCommand.IndexOf("restart-args.txt", StringComparison.Ordinal) < startCommand.IndexOf("exec \"$PWD/gamerFarm\" \"$@\"", StringComparison.Ordinal)));

	// The self-test out of time before it began: one line saying so, not "after 3 attempts".
	List<(bool Ok, string What)> said = [];
	using (CancellationTokenSource spent = new()) {
		spent.Cancel();
		SteamKit2.SteamConfiguration config = SteamKit2.SteamConfiguration.Create(static _ => { });
		await (Task) typeof(GamerFarm.Core.SteamSelfTest).GetMethod("SessionAsync", S)!.Invoke(null, [config, "tcp", (Action<bool, string>) ((ok, what) => said.Add((ok, what))), spent.Token])!;
	}
	Check("self-test: out of time is said once, as that, with no attempt counted that never ran",
		(said.Count == 1) && !said[0].Ok && said[0].What.Contains("out of time", StringComparison.Ordinal) && !said[0].What.Contains("3 attempts", StringComparison.Ordinal),
		string.Join(" | ", said.Select(static s => s.What)));
	string selfTest = Src("Core/SteamSelfTest.cs");
	Check("self-test: the log-off runs on a short clock of its own, not the spent budget",
		selfTest.Contains("using CancellationTokenSource own = new(TimeSpan.FromSeconds(20));", StringComparison.Ordinal) && selfTest.Contains("bool steamClosed = LogOff(user);", StringComparison.Ordinal));

	// What changed, not what was asked: an achievement already unlocked by the time the write came is not unlocked twice.
	Check("achievements: the write says how many really changed, and 0 isn't taken as an unlock",
		Src("Core/Achievements.cs").Contains("return (true, \"nothing to change\", 0, Refusal.None);", StringComparison.Ordinal)
		&& Src("Modules/AchievementPacer.cs").Contains("if (changed == 0) {", StringComparison.Ordinal)
		&& Src("Core/UnlockEverything.cs").Contains("unlocked += changed;", StringComparison.Ordinal) && !Src("Core/UnlockEverything.cs").Contains("unlocked += locked.Count;", StringComparison.Ordinal));
	Check("cards: turning farming off clears the settling countdown", Src("Modules/CardFarmer.cs").Contains("_settling = false;\n\t\t\t\t_status = new Said(\"off\");", StringComparison.Ordinal));
	Check("console: the board clears below the prompt, so a shorter board leaves no old row behind",
		Src("Windows/LiveConsole.cs").Contains(".Append(_input).Append(\"\\x1b[J\");", StringComparison.Ordinal));
	Check("import: global settings go onto the live ones as they are under the lock, not the copy from the start",
		Src("Config/Import/IdlerImport.cs").Contains("GlobalConfig target = live ? Live.Global : global;", StringComparison.Ordinal));
}

// ── DLC achievements: never one from DLC the account doesn't own ─────────────
internal static void Block119() {
	string repo = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..");
	string Src(string rel) => File.ReadAllText(Path.Combine(repo, "src", "GamerFarm", rel)).Replace("\r\n", "\n");
	List<int> Range(int from, int count) => [.. Enumerable.Range(from, count)];
	List<int?> Anchored(int from, int count) => [.. Enumerable.Range(from, count).Select(static i => (int?) i)];
	const GamerFarm.Core.DlcAchievements.Hold None = GamerFarm.Core.DlcAchievements.Hold.None;
	const GamerFarm.Core.DlcAchievements.Hold NotOwned = GamerFarm.Core.DlcAchievements.Hold.NotOwned;
	const GamerFarm.Core.DlcAchievements.Hold Checking = GamerFarm.Core.DlcAchievements.Hold.Checking;
	const GamerFarm.Core.DlcAchievements.Hold Unmapped = GamerFarm.Core.DlcAchievements.Hold.Unmapped;
	GamerFarm.Core.DlcAchievements.Hold HoldOf(GamerFarm.Core.DlcAchievements.Map? m, string name, params uint[] owned) =>
		GamerFarm.Core.DlcAchievements.HoldOf(m, name, new HashSet<uint>(owned));

	// Call of Duty (1938090), as seen on the store: 157 achievements; Modern Warfare II has 24 and its ten highlighted
	// names are positions 0-9, Modern Warfare III has 39 and its names are 24-33.
	(List<int> mw2, bool mw2Exact) = GamerFarm.Core.DlcAchievements.Block(Anchored(0, 10), 24, 157);
	(List<int> mw3, bool mw3Exact) = GamerFarm.Core.DlcAchievements.Block(Anchored(24, 10), 39, 157);
	Check("dlc block: Modern Warfare II is 0-23", mw2Exact && mw2.SequenceEqual(Range(0, 24)), $"{mw2.FirstOrDefault()}-{mw2.LastOrDefault()} ({mw2.Count})");
	Check("dlc block: Modern Warfare III is 24-62", mw3Exact && mw3.SequenceEqual(Range(24, 39)), $"{mw3.FirstOrDefault()}-{mw3.LastOrDefault()} ({mw3.Count})");

	// Names that don't line up: every block any of them says, never the likeliest one.
	(List<int> stray, bool strayExact) = GamerFarm.Core.DlcAchievements.Block([10, 11, null, 50], 5, 100);
	Check("dlc block: a name missing and one far off - the block the others agree on AND the one the stray one says",
		!strayExact && stray.SequenceEqual([.. Range(10, 5), .. Range(47, 5)]), string.Join(",", stray));
	(List<int> wide, bool wideExact) = GamerFarm.Core.DlcAchievements.Block([0, 9], 5, 100);
	Check("dlc block: two names that disagree - both blocks, 0-4 and 8-12",
		!wideExact && wide.SequenceEqual([.. Range(0, 5), .. Range(8, 5)]), string.Join(",", wide));
	(List<int> offEnd, bool offEndExact) = GamerFarm.Core.DlcAchievements.Block(Anchored(95, 3), 10, 100);
	Check("dlc block: a block running off the end stops at the last one, not exact", !offEndExact && offEnd.SequenceEqual(Range(95, 5)), string.Join(",", offEnd));
	(List<int> nowhere, bool nowhereExact) = GamerFarm.Core.DlcAchievements.Block([null, null], 12, 100);
	Check("dlc block: no name found - no block", (nowhere.Count == 0) && !nowhereExact);
	List<bool> hiddenBefore = [.. Enumerable.Range(0, 30).Select(static i => i is 18 or 19)];
	(List<int> withHidden, _) = GamerFarm.Core.DlcAchievements.Block(Anchored(20, 3), 5, 30, hiddenBefore);
	Check("dlc block: hidden achievements just in front are taken in too", withHidden.SequenceEqual(Range(18, 7)), string.Join(",", withHidden));

	// The first name missing: the block starts where the others say, not at the first one found. 10-33, not 11-34.
	(List<int> firstMissing, bool firstMissingExact) = GamerFarm.Core.DlcAchievements.Block([null, .. Anchored(11, 9)], 24, 100);
	Check("dlc block: the first name missing - still 10-33, 10 included",
		!firstMissingExact && Range(10, 24).All(firstMissing.Contains) && !firstMissing.Contains(9), $"{firstMissing.FirstOrDefault()}-{firstMissing.LastOrDefault()} ({firstMissing.Count})");

	// A name the base game uses too: "Completionist" at 3 in the base game and at 40 in the DLC, whose block is 40-59.
	List<string> dupList = [.. Enumerable.Range(0, 100).Select(static i => i switch { 3 or 40 => "Completionist", _ => $"Achievement {i}" })];
	List<string> dupHighlighted = ["Completionist", .. Enumerable.Range(41, 9).Select(static i => $"Achievement {i}")];
	(List<int> dup, bool dupExact) = GamerFarm.Core.DlcAchievements.Locate(GamerFarm.Core.DlcAchievements.Places(dupList, dupHighlighted), 20, 100);
	Check("dlc block: a name also in the base game earlier is taken where the other names are - 40-59, not from 3",
		dup.SequenceEqual(Range(40, 20)) && !dupExact, $"{dup.FirstOrDefault()}-{dup.LastOrDefault()} ({dup.Count})");

	// Only one name found, and it's in two places: nothing to say which - both blocks.
	(List<int> either, _) = GamerFarm.Core.DlcAchievements.Locate([[3, 40]], 5, 100);
	Check("dlc block: one name in two places and nothing else - both places' blocks", either.SequenceEqual([.. Range(3, 5), .. Range(40, 5)]), string.Join(",", either));

	// The whole map, Call of Duty's shape.
	List<GamerFarm.Core.DlcAchievements.Entry> cod = [.. Enumerable.Range(0, 157).Select(static i => new GamerFarm.Core.DlcAchievements.Entry($"ACH_{i}", $"Achievement {i}", "Do a thing.", false))];
	List<GamerFarm.Core.DlcAchievements.Dlc> codDlc = GamerFarm.Core.DlcAchievements.Merge(1938090, [
		// The store sends both DLC ids to pages of type "game" (3595230, 3595270) - the page's type, not the DLC's.
		new(1962660, 3595230, "Call of Duty®: Modern Warfare® II", 24, [.. Enumerable.Range(0, 10).Select(static i => $"Achievement {i}")], Type: "game"),
		new(2519060, 3595270, "Call of Duty®: Modern Warfare® III", 39, [.. Enumerable.Range(24, 10).Select(static i => $"Achievement {i}")], Type: "game"),
		// Black Ops 6's campaign DLC opens the hub's own page: those figures are the whole game's, not the DLC's.
		new(2933620, 1938090, "Call of Duty®", 157, [.. Enumerable.Range(0, 10).Select(static i => $"Achievement {i}")], Type: "game"),
		// No figures, and nothing in its name says it's only looks: it may well add achievements.
		new(2127791, 2127791, "Call of Duty®: Black Ops 6 - Vault Edition Upgrade", 0, [], Type: "dlc"),
		// No figures, but plainly a skin pack: it holds nothing.
		new(2127790, 2127790, "Call of Duty®: Modern Warfare® II - Desert Rogue: Pro Pack", 0, [], Type: "dlc")
	]);
	Check("dlc merge: a page that is the base game's own says nothing about the DLC - and that DLC can't be placed",
		codDlc.Single(static d => d.App == 2933620) is { Total: 0, Highlighted.Count: 0, Unsure: GamerFarm.Core.DlcAchievements.Doubt.BasePage });
	Check("dlc merge: a DLC with no achievement figures can't be placed either",
		codDlc.Single(static d => d.App == 2127791).Unsure == GamerFarm.Core.DlcAchievements.Doubt.NoFigures);
	Check("dlc merge: a skin pack with no figures holds nothing",
		codDlc.Single(static d => d.App == 2127790).Unsure == GamerFarm.Core.DlcAchievements.Doubt.None);
	Check("dlc merge: owning the DLC or its store app is owning it", codDlc.Single(static d => d.App == 1962660).Ids.SequenceEqual([1962660u, 3595230u]));
	GamerFarm.Core.DlcAchievements.Map codMap = GamerFarm.Core.DlcAchievements.Assemble(1938090, "Call of Duty®", cod, codDlc, 96, 80, DateTime.UtcNow);
	Check("dlc map: Call of Duty - 63 placed with Modern Warfare II and III, two more DLC that can't be placed",
		(codMap.Owners.Count == 63) && (codMap.Groups.Count(static g => g.Unsure == GamerFarm.Core.DlcAchievements.Doubt.None) == 2)
		&& (codMap.Groups.Count(static g => g.Unsure != GamerFarm.Core.DlcAchievements.Doubt.None) == 2) && codMap.StoreSays
		&& codMap.Owners["ach_0"].SequenceEqual([1962660u]) && codMap.Owners["ach_62"].SequenceEqual([2519060u]) && !codMap.Owners.ContainsKey("ach_63")
		&& (codMap.Names?.Count == 157),
		$"{codMap.Owners.Count} owned, {codMap.Groups.Count} groups");

	// Not a DLC at all, though the game's DLC list has it. Portal (400) lists its soundtrack and Portal with RTX (2012840):
	// a free game of its own, type "game", with its own copy of Portal's 15 achievements - the store's figures for it are
	// Portal's own names. Taken as a DLC, all 15 were held on an account without it, and Portal was dropped from the hunt.
	List<string> portalNames = ["Lab Rat", "Fratricide", "Partygoer", "Heartbreaker", "Terminal Velocity", .. Enumerable.Range(5, 10).Select(static i => $"Portal {i}")];
	List<GamerFarm.Core.DlcAchievements.Entry> portal = [.. portalNames.Select(static (n, i) => new GamerFarm.Core.DlcAchievements.Entry($"PORTAL_{i}", n, "Do a thing.", false))];
	GamerFarm.Core.DlcAchievements.Page portalRtx = new(2012840, 2012840, "Portal with RTX", 15, [.. portalNames.Take(10)], Type: "game");
	List<GamerFarm.Core.DlcAchievements.Dlc> portalDlc = GamerFarm.Core.DlcAchievements.Merge(400, [
		new(323170, 323170, "Portal Soundtrack", 0, [], Type: "music"), portalRtx], "Portal");
	GamerFarm.Core.DlcAchievements.Map portalMap = GamerFarm.Core.DlcAchievements.Assemble(400, "Portal", portal, portalDlc, 2, 2, DateTime.UtcNow);
	bool NothingHeld(GamerFarm.Core.DlcAchievements.Map m) =>
		portal.All(e => (GamerFarm.Core.DlcAchievements.EffectiveHold(m, e.Name, new HashSet<uint>(), new HashSet<uint>()) == None) && (HoldOf(m, e.Name) == None)
			&& !GamerFarm.Core.DlcAchievements.CertainlyNotOwned(m, e.Name, new HashSet<uint>()));
	Check("dlc not a dlc: Portal with RTX (a game) and Portal's soundtrack aren't Portal's DLC - nothing in Portal is held",
		(portalDlc.Count == 0) && (portalMap.Groups.Count == 0) && (portalMap.Owners.Count == 0) && (portalMap.Sure?.Count == 0) && !portalMap.HasDlc
		&& NothingHeld(portalMap) && new GamerFarm.Core.DlcAchievements.View { Map = portalMap }.Allows(new() { Name = "PORTAL_3", Display = "Heartbreaker", StatId = 1, Bit = 3, Unlocked = false, Protected = false }),
		$"{portalDlc.Count} dlc, {portalMap.Owners.Count} held");
	Check("dlc not a dlc: a mod, a demo or a game with a page of its own is no DLC; a DLC sent to a game's page (Modern Warfare II) still is",
		GamerFarm.Core.DlcAchievements.NotDlc(220, new(2477290, 2477290, "Half-Life 2 RTX", 0, [], Type: "mod"))
		&& GamerFarm.Core.DlcAchievements.NotDlc(400, new(2410180, 2410180, "Portal: Prelude RTX", 0, [], Type: "mod"))
		&& GamerFarm.Core.DlcAchievements.NotDlc(400, new(2, 2, "Some Demo", 0, [], Type: "demo"))
		&& GamerFarm.Core.DlcAchievements.NotDlc(400, portalRtx)
		&& !GamerFarm.Core.DlcAchievements.NotDlc(1938090, new(1962660, 3595230, "Call of Duty®: Modern Warfare® II", 24, [], Type: "game"))
		&& !GamerFarm.Core.DlcAchievements.NotDlc(1938090, new(2933620, 1938090, "Call of Duty®", 157, [], Type: "game"))
		&& !GamerFarm.Core.DlcAchievements.NotDlc(400, new(3, 3, "Story Pack", 0, [], Type: "dlc"))
		&& !GamerFarm.Core.DlcAchievements.NotDlc(400, new(4, 4, "Story Pack", 0, [], Type: ""))
		&& !GamerFarm.Core.DlcAchievements.NotDlc(400, new(5, 0, "Gone", 0, [], Listed: false)));
	// Half-Life 2 RTX (a mod with no figures, its fullgame Half-Life 2) used to be a DLC that can't be placed: on a game
	// left alone ('dlc leave') all of Half-Life 2 was held for it, and anything with "DLC" in its API name was too.
	List<GamerFarm.Core.DlcAchievements.Entry> hl2 = [.. Enumerable.Range(0, 33).Select(static i => new GamerFarm.Core.DlcAchievements.Entry($"HL2_{i}", $"Achievement {i}", "Do a thing.", false))];
	GamerFarm.Core.DlcAchievements.Map hl2Map = GamerFarm.Core.DlcAchievements.Assemble(220, "Half-Life 2", hl2, GamerFarm.Core.DlcAchievements.Merge(220, [
		new(323140, 323140, "Half-Life 2 Soundtrack", 0, [], Type: "music"), new(2477290, 2477290, "Half-Life 2 RTX", 0, [], Type: "mod")], "Half-Life 2"), 2, 2, DateTime.UtcNow);
	Check("dlc not a dlc: Half-Life 2 RTX (a mod) holds nothing in Half-Life 2, even left alone",
		(hl2Map.Groups.Count == 0) && hl2.All(e => HoldOf(hl2Map, e.Name) == None)
		&& !GamerFarm.Core.DlcAchievements.NamedDlcHeld(hl2Map, "ACH_DLC_1", new HashSet<uint>()));

	// The same figures on a page that says nothing (facts kept before types were), or is a game's page the store sent a
	// DLC id to: a block that is the whole game is no DLC's.
	foreach (string type in (string[]) ["", "game"]) {
		GamerFarm.Core.DlcAchievements.Map whole = GamerFarm.Core.DlcAchievements.Assemble(400, "Portal", portal,
			GamerFarm.Core.DlcAchievements.Merge(400, [portalRtx with { Type = type }], "Portal"), 1, 1, DateTime.UtcNow);
		Check($"dlc whole game: figures as big as the game's whole list are another game's, not a DLC's - nothing held (type \"{type}\")",
			(whole.Groups.Count == 0) && (whole.Owners.Count == 0) && !whole.StoreSays && NothingHeld(whole), $"{whole.Owners.Count} held");
	}

	// Nearly the whole list from a page of unknown type: 18 of a 20-achievement game is no DLC's; 17 is, and its block is held.
	List<GamerFarm.Core.DlcAchievements.Entry> twenty = [.. Enumerable.Range(0, 20).Select(static i => new GamerFarm.Core.DlcAchievements.Entry($"A_{i}", $"Achievement {i}", "Do a thing.", false))];
	GamerFarm.Core.DlcAchievements.Map Twenty(int total, string type = "") => GamerFarm.Core.DlcAchievements.Assemble(70, "Game", twenty, GamerFarm.Core.DlcAchievements.Merge(70, [
		new(71, 71, "Game - The Story", total, [.. Enumerable.Range(20 - total, Math.Min(10, total)).Select(static i => $"Achievement {i}")], Type: type)]), 1, 1, DateTime.UtcNow);
	Check("dlc whole game: nearly all of the list is no DLC's (18 of 20, type unknown); a big block that isn't is still held (17 of 20)",
		(Twenty(18).Owners.Count == 0) && (Twenty(17).Owners.Count == 17) && (HoldOf(Twenty(17), "A_3") == NotOwned) && (HoldOf(Twenty(17), "A_2") == None),
		$"{Twenty(18).Owners.Count}, {Twenty(17).Owners.Count}");
	Check("dlc whole game: the line - all but under a tenth of the list (all of it under ten) when the page's type isn't known",
		GamerFarm.Core.DlcAchievements.WholeGame(15, 15) && GamerFarm.Core.DlcAchievements.WholeGame(14, 15) && !GamerFarm.Core.DlcAchievements.WholeGame(13, 15)
		&& GamerFarm.Core.DlcAchievements.WholeGame(142, 157) && !GamerFarm.Core.DlcAchievements.WholeGame(141, 157)
		&& !GamerFarm.Core.DlcAchievements.WholeGame(24, 157) && !GamerFarm.Core.DlcAchievements.WholeGame(39, 157)
		&& GamerFarm.Core.DlcAchievements.WholeGame(5, 5) && !GamerFarm.Core.DlcAchievements.WholeGame(4, 5) && !GamerFarm.Core.DlcAchievements.WholeGame(0, 0));

	// Call of Duty is untouched by both: on an account with Modern Warfare II but not III, the game earns anyway (what
	// can't be placed counted as owned) - II's block and the rest are fine, III's 39 (24-62) are held, and certainly.
	HashSet<uint> licMw2 = GamerFarm.Core.DlcAchievements.OwnedGroups(codMap, static id => id == 1962660);
	HashSet<uint> countedMw2 = GamerFarm.Core.DlcAchievements.Counted(codMap, licMw2, true);
	List<int> heldWithMw2 = [.. Enumerable.Range(0, 157).Where(i => GamerFarm.Core.DlcAchievements.EffectiveHold(codMap, $"ACH_{i}", countedMw2, licMw2) != None)];
	Check("dlc map: Call of Duty with Modern Warfare II and not III - exactly III's 24-62 held, and certainly",
		heldWithMw2.SequenceEqual(Range(24, 39)) && Range(24, 39).All(i => GamerFarm.Core.DlcAchievements.CertainlyNotOwned(codMap, $"ACH_{i}", countedMw2))
		&& codMap.Groups.Single(static g => g.App == 2519060) is { Exact: true, Located: 39 } && codMap.Groups.Single(static g => g.App == 1962660) is { Exact: true, Located: 24 },
		$"{heldWithMw2.FirstOrDefault()}-{heldWithMw2.LastOrDefault()} ({heldWithMw2.Count})");

	// A map built under the old rules is built again, and what it says about every achievement changes - which is what
	// lets a game held on it go (the pacer compares the two). The game's DLC ids are the same, so a 'dlc leave' kept
	// with them still matches.
	GamerFarm.Core.DlcAchievements.Map portalOld = new() {
		App = 400, BuiltAt = DateTime.UtcNow.AddDays(-1), Rule = 6, DlcCount = 2, OnStore = 2, StoreSays = true, SchemaCount = 15,
		Names = [.. portal.Select(static e => e.Name.ToLowerInvariant())], Dlc = [323170, 2012840],
		Groups = [new() { App = 2012840, Ids = [2012840], Name = "Portal with RTX", Total = 15, Located = 15, Exact = true }],
		Owners = portal.ToDictionary(static e => e.Name.ToLowerInvariant(), static _ => new List<uint> { 2012840 }),
		Sure = portal.ToDictionary(static e => e.Name.ToLowerInvariant(), static _ => new List<uint> { 2012840 })
	};
	portalMap.Dlc = [323170, 2012840];
	Check("dlc rules: a map built under the old rules (Portal held whole) is built again, and the new one says something else",
		(GamerFarm.Core.DlcAchievements.RuleNow >= 7) && GamerFarm.Core.DlcAchievements.Stale(portalOld) && !GamerFarm.Core.DlcAchievements.Stale(portalMap)
		&& (HoldOf(portalOld, "PORTAL_0") == NotOwned)
		&& (GamerFarm.Core.DlcAchievements.HoldKey(portalOld, new HashSet<uint>(), new HashSet<uint>()) != GamerFarm.Core.DlcAchievements.HoldKey(portalMap, new HashSet<uint>(), new HashSet<uint>()))
		&& (GamerFarm.Core.DlcAchievements.Stamp(portalOld) != GamerFarm.Core.DlcAchievements.Stamp(portalMap))
		&& (GamerFarm.Core.DlcAchievements.LicenceKey(portalOld, static id => id == 2012840) == "2012840")
		&& (GamerFarm.Core.DlcAchievements.LicenceKey(portalMap, static id => id == 2012840) == "2012840"));

	// The rule.
	HashSet<uint> ownsNothing = GamerFarm.Core.DlcAchievements.OwnedGroups(codMap, static _ => false);
	HashSet<uint> ownsMw2 = GamerFarm.Core.DlcAchievements.OwnedGroups(codMap, static id => id == 3595230);
	HashSet<uint> ownsAllButMw = GamerFarm.Core.DlcAchievements.OwnedGroups(codMap, static id => id is 2933620 or 2127791);
	Check("dlc rule: no map yet - checking, nothing unlocked", HoldOf(null, "ACH_100") == Checking);
	Check("dlc rule: from DLC it doesn't own - held, whatever the case of the name",
		(HoldOf(codMap, "ACH_0") == NotOwned) && (HoldOf(codMap, "ach_30") == NotOwned));

	// Fix: Black Ops 6's achievements (63-156) used to count as the base game's once its page turned out to be the
	// game's. Without it - or without the pro pack nothing says anything about - none of them is unlocked.
	Check("dlc rule: a DLC it doesn't own can't be placed - everything outside owned blocks is held (Black Ops 6's 63-156 too)",
		(HoldOf(codMap, "ACH_63") == Unmapped) && (HoldOf(codMap, "ACH_100") == Unmapped) && (HoldOf(codMap, "ACH_156") == Unmapped)
		&& (HoldOf(codMap, "ACH_100", 2933620) == Unmapped));
	Check("dlc rule: owning every DLC that can't be placed - the rest is the base game's again",
		(HoldOf(codMap, "ACH_100", [.. ownsAllButMw]) == None) && (HoldOf(codMap, "ACH_0", [.. ownsAllButMw]) == NotOwned));
	Check("dlc rule: owning the DLC (by its store app) - its block is fine, only that DLC's, the rest still held",
		ownsMw2.SetEquals([1962660u])
		&& (HoldOf(codMap, "ACH_5", [.. ownsMw2]) == None)
		&& (HoldOf(codMap, "ACH_30", [.. ownsMw2]) == NotOwned)
		&& (HoldOf(codMap, "ACH_100", [.. ownsMw2]) == Unmapped));
	Check("dlc rule: ownership that couldn't be read is owning nothing",
		GamerFarm.Core.DlcAchievements.OwnedGroups(codMap, new Dictionary<uint, GamerFarm.Core.AppOwnership>().ContainsKey).Count == 0);
	Check("dlc rule: a family member's copy isn't this account's",
		GamerFarm.Core.DlcAchievements.OwnedGroups(codMap, id => new Dictionary<uint, GamerFarm.Core.AppOwnership> {
			[1962660] = new(DateTime.UtcNow, true, Own: false)
		}.TryGetValue(id, out GamerFarm.Core.AppOwnership o) && o.Own).Count == 0);

	// Laid out the way Call of Duty's are (1938090's own stats): the first 24 in stat 1, then a jump - 68 on for the next
	// 39, 97 on for the rest. Anything not called ACH_<n> is in stat 1.
	static uint CodStat(string name) =>
		name.StartsWith("ACH_", StringComparison.Ordinal) && int.TryParse(name[4..], out int n)
			? (n < 24 ? 1u : n < 63 ? 68u + (uint) ((n - 24) / 32) : 97u + (uint) ((n - 63) / 32))
			: 1u;
	GamerFarm.Core.Achievement Ach(string name, bool unlocked = false) =>
		new() { Name = name, Display = name, StatId = CodStat(name), Bit = 0, Unlocked = unlocked, Protected = false };
	GamerFarm.Core.DlcAchievements.View view = new() { Map = codMap, Owned = ownsNothing };
	GamerFarm.Core.DlcAchievements.View viewAll = new() { Map = codMap, Owned = ownsAllButMw };
	GamerFarm.Core.DlcAchievements.View unknown = new() { Map = null };
	Check("dlc view: a pick from DLC it doesn't own is refused, and in a game it can't map so is a 'base' one",
		!view.Allows(Ach("ACH_3")) && !view.Allows(Ach("ACH_140")) && view.Unmapped && (view.Of(Ach("ACH_140")) == Unmapped));
	Check("dlc view: owning what can't be placed, a base one is fine again", viewAll.Allows(Ach("ACH_140")) && !viewAll.Allows(Ach("ACH_3")) && !viewAll.Unmapped);
	Check("dlc view: before the game is worked out, nothing is allowed", !unknown.Known && !unknown.Allows(Ach("ACH_140")));
	Check("dlc view: everything left alone is counted - 63 from DLC plus the 94 it can't place",
		(view.NotOwnedCount == 157) && (viewAll.NotOwnedCount == 63), $"{view.NotOwnedCount}, {viewAll.NotOwnedCount}");
	Check("dlc view: the DLC it's missing that stop the game being mapped are named",
		view.Unplaceable.Count == 2 && view.Missing(Ach("ACH_140")).Count == 2 && viewAll.Unplaceable.Count == 0);

	// Two DLC could both claim one: both have to be owned.
	GamerFarm.Core.DlcAchievements.Map two = new() { App = 1, Names = ["both", "base"], Groups = [new() { App = 10, Ids = [10] }, new() { App = 20, Ids = [20] }], Owners = new() { ["both"] = [10, 20] } };
	Check("dlc rule: claimed by two DLC - needs both",
		(HoldOf(two, "BOTH", 10) == NotOwned) && (HoldOf(two, "BOTH", 10, 20) == None) && (HoldOf(two, "BASE") == None));

	MethodInfo ceilingCount = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("CeilingCount", BindingFlags.Static | BindingFlags.NonPublic)!;
	int Ceiling(int reachableCount, int pct, int onboard) => (int) ceilingCount.Invoke(null, [reachableCount, pct, onboard])!;
	Check("dlc ceiling: the ceiling is of what it can reach - 60% of 94 is 56, not 94 of 157", (Ceiling(94, 60, 3) == 56) && (Ceiling(157, 60, 3) == 94), $"{Ceiling(94, 60, 3)}, {Ceiling(157, 60, 3)}");
	Check("dlc ceiling: at 100% it is done at 94, not stuck short of 157 for ever", Ceiling(94, 100, 3) == 94);

	// The older games: the store says nothing, and the wording is all there is.
	Check("dlc name: \"Fallout New Vegas: Dead Money\" is \"dead money\"", GamerFarm.Core.DlcAchievements.DistinctName("Fallout New Vegas: Dead Money", "Fallout: New Vegas") == "dead money");
	Check("dlc name: packaging words and the game's own name leave nothing",
		(GamerFarm.Core.DlcAchievements.DistinctName("Borderlands 2 Season Pass", "Borderlands 2") == null)
		&& (GamerFarm.Core.DlcAchievements.DistinctName("Call of Duty®: Modern Warfare® II - Desert Rogue: Pro Pack", "Call of Duty®") == null)
		&& (GamerFarm.Core.DlcAchievements.DistinctName("Borderlands 2 Ultra HD Texture Pack", "Borderlands 2") == null));
	Check("dlc name: \"Civilization V - Babylon (Nebuchadnezzar II)\" is \"babylon\"",
		GamerFarm.Core.DlcAchievements.DistinctName("Civilization V - Babylon (Nebuchadnezzar II)", "Sid Meier's Civilization® V") == "babylon");
	List<GamerFarm.Core.DlcAchievements.Entry> fnv = [
		new("A01", "New Kid", "Reached 10th level.", false),
		new("A64", "Outsmarted", "Complete Old World Blues.", false),
		new("A72", "Master of the Arsenal", "Caused 10,000 damage with Gun Runners’ Arsenal (GRA) Weapons.", false),
		new("A68", "Hometown Hero", "Completed Lonesome Road.", false),
		new("A11", "You Run Barter Town", "Sell 10,000 caps worth of goods.", false)
	];
	GamerFarm.Core.DlcAchievements.Map fnvMap = GamerFarm.Core.DlcAchievements.Assemble(22380, "Fallout: New Vegas", fnv, GamerFarm.Core.DlcAchievements.Merge(22380, [
		new(72750, 72750, "Fallout New Vegas: Old World Blues", 0, [], Type: "dlc"),
		new(72840, 72840, "Fallout New Vegas®: Gun Runners' Arsenal™", 0, [], Type: "dlc"),
		new(72760, 72760, "Fallout New Vegas®: Lonesome Road™", 0, [], Type: "dlc"),
		new(461160, 461160, "Fallout New Vegas - Soundtrack", 0, [], Type: "music")
	]), 9, 7, DateTime.UtcNow);
	Check("dlc map: with nothing from the store, an achievement naming a DLC is that DLC's",
		!fnvMap.StoreSays && fnvMap.Owners["a64"].SequenceEqual([72750u]) && fnvMap.Owners["a72"].SequenceEqual([72840u]) && fnvMap.Owners["a68"].SequenceEqual([72760u])
		&& !fnvMap.Owners.ContainsKey("a01") && !fnvMap.Owners.ContainsKey("a11") && fnvMap.Groups.All(static g => g.ByName),
		string.Join(", ", fnvMap.Owners.Select(static kv => kv.Key + "=" + string.Join("+", kv.Value))));
	Check("dlc map: but that can't be all of them - an older game without all its DLC is left alone, the soundtrack doesn't count",
		(HoldOf(fnvMap, "A01") == Unmapped) && (HoldOf(fnvMap, "A01", 72750, 72840) == Unmapped) && (HoldOf(fnvMap, "A01", 72750, 72840, 72760) == None)
		&& fnvMap.Groups.All(static g => g.App != 461160));

	// Fix 2: DLC the store gives no achievement numbers for. Cuphead's The Delicious Last Course has achievements, but its
	// page has no figures - just the "Steam Achievements" tag, which every DLC page carries (Borderlands 2's gun packs do).
	List<GamerFarm.Core.DlcAchievements.Entry> cup = [.. Enumerable.Range(0, 30).Select(static i => new GamerFarm.Core.DlcAchievements.Entry($"C{i}", $"Cup {i}", "Do a cup thing.", false))];
	GamerFarm.Core.DlcAchievements.Map cupMap = GamerFarm.Core.DlcAchievements.Assemble(268910, "Cuphead", cup, GamerFarm.Core.DlcAchievements.Merge(268910, [
		new(1117850, 1117850, "Cuphead - The Delicious Last Course", 0, [], Type: "dlc"),
		new(1117851, 1117851, "Cuphead - Official Soundtrack", 0, [], Type: "dlc")
	]), 2, 2, DateTime.UtcNow);
	Check("dlc no figures: Cuphead without The Delicious Last Course - the whole game left alone; with it, fine",
		(HoldOf(cupMap, "C0") == Unmapped) && (HoldOf(cupMap, "C29") == Unmapped) && (HoldOf(cupMap, "C0", 1117850) == None)
		&& (cupMap.Groups.Single().Unsure == GamerFarm.Core.DlcAchievements.Doubt.NoFigures));
	Check("dlc harmless: a soundtrack, an artbook, wallpapers never hold a game - a name with anything more does",
		GamerFarm.Core.DlcAchievements.Harmless("music", "Anything") && GamerFarm.Core.DlcAchievements.Harmless("dlc", "Cuphead - Official Soundtrack")
		&& GamerFarm.Core.DlcAchievements.Harmless("dlc", "Hollow Knight Wallpapers") && GamerFarm.Core.DlcAchievements.Harmless("dlc", "Game - Digital Artbook")
		&& !GamerFarm.Core.DlcAchievements.Harmless("dlc", "Deluxe Edition Upgrade (Soundtrack + Artbook)")
		&& !GamerFarm.Core.DlcAchievements.Harmless("dlc", "Gunzerker Madness Pack") && !GamerFarm.Core.DlcAchievements.Harmless("dlc", "The Lost Levels"));
	List<GamerFarm.Core.DlcAchievements.Dlc> odd = GamerFarm.Core.DlcAchievements.Merge(5, [
		new(51, 0, "", 0, [], Listed: false),
		new(52, 52, "Some Pack", 3, [], Type: "dlc"),
		new(53, 53, "Far Away", 3, ["Not Here", "Nor Here"], Type: "dlc"),
		new(54, 0, "Old Soundtrack", 0, [], Listed: false)
	]);
	GamerFarm.Core.DlcAchievements.Map oddMap = GamerFarm.Core.DlcAchievements.Assemble(5, "Game", cup, odd, 4, 2, DateTime.UtcNow);
	Check("dlc unsure: no store page, a count with no names, names found nowhere - each can't be placed; a delisted soundtrack is still harmless",
		(odd.Single(static d => d.App == 51).Unsure == GamerFarm.Core.DlcAchievements.Doubt.Delisted)
		&& (odd.Single(static d => d.App == 52).Unsure == GamerFarm.Core.DlcAchievements.Doubt.NoFigures)
		&& (oddMap.Groups.Single(static g => g.App == 53).Unsure == GamerFarm.Core.DlcAchievements.Doubt.NotFound)
		&& (odd.Single(static d => d.App == 54).Unsure == GamerFarm.Core.DlcAchievements.Doubt.None) && oddMap.Groups.All(static g => g.App != 54)
		&& (HoldOf(oddMap, "C3", 51, 52) == Unmapped) && (HoldOf(oddMap, "C3", 51, 52, 53) == None));

	// Fix 3: the map knows which achievements it was built from. One it has never seen waits; so does every one on a map
	// saved before this was kept. A game with no DLC at all still has its list kept.
	GamerFarm.Core.DlcAchievements.Map noDlc = GamerFarm.Core.DlcAchievements.Assemble(7, "Plain", cup, [], 0, 0, DateTime.UtcNow);
	GamerFarm.Core.DlcAchievements.Map oldSaved = new() { App = 7, BuiltAt = DateTime.UtcNow };
	Check("dlc names: a game with no DLC - its own are fine, one added since isn't until it's worked out again",
		!noDlc.HasDlc && (HoldOf(noDlc, "C4") == None) && (HoldOf(noDlc, "NEW_DLC_ACH") == Checking) && (HoldOf(codMap, "ACH_157", [.. ownsAllButMw]) == Checking));
	Check("dlc names: a map saved before the names were kept holds everything", HoldOf(oldSaved, "C4") == Checking);
	GamerFarm.Core.DlcAchievements.View fresh = new() { Map = noDlc };
	Check("dlc names: a view says 'checking' for one it has never seen", fresh.Known && fresh.Allows(Ach("C4")) && (fresh.Of(Ach("NEW_ONE")) == Checking) && !fresh.Allows(Ach("NEW_ONE")));

	// Fix 5: licences that couldn't be read are "checking", never "owns none of its DLC".
	GamerFarm.Core.DlcAchievements.View unread = new() { Map = codMap, OwnershipRead = false };
	GamerFarm.Core.DlcAchievements.View unreadPlain = new() { Map = noDlc, OwnershipRead = false };
	Check("dlc licences: couldn't read them - a game with DLC is checking (nothing unlocked, not done); one without is fine",
		!unread.Known && (unread.Of(Ach("ACH_140")) == Checking) && !unread.Unmapped
		&& unreadPlain.Known && unreadPlain.Allows(Ach("C1")));

	MethodInfo heldForDlc = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("HeldForDlc", BindingFlags.Static | BindingFlags.NonPublic)!;
	MethodInfo dlcChanged = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("DlcChanged", BindingFlags.Static | BindingFlags.NonPublic)!;
	bool HeldForDlc(GamerFarm.Modules.AchievementPacer.Outcome o) => (bool) heldForDlc.Invoke(null, [o])!;
	bool DlcChanged(List<uint>? before, params uint[] now) => (bool) dlcChanged.Invoke(null, [before, new HashSet<uint>(now)])!;
	Check("dlc licences: done for DLC, can't-map and capped are what a licence change can let go - finished and Steam-only aren't",
		HeldForDlc(GamerFarm.Modules.AchievementPacer.Outcome.DlcOnly) && HeldForDlc(GamerFarm.Modules.AchievementPacer.Outcome.DlcUnmapped)
		&& HeldForDlc(GamerFarm.Modules.AchievementPacer.Outcome.Capped) && !HeldForDlc(GamerFarm.Modules.AchievementPacer.Outcome.Complete)
		&& !HeldForDlc(GamerFarm.Modules.AchievementPacer.Outcome.SteamOnly));
	Check("dlc licences: a game is let go when the DLC it owns for it changed - not when some other licence did",
		DlcChanged([10], 10, 20) && DlcChanged([10, 20], 10) && !DlcChanged([20, 10], 10, 20) && !DlcChanged(null) && DlcChanged(null, 10));
	MethodInfo stampOf = typeof(GamerFarm.Core.Bot).GetMethod("StampOf", BindingFlags.Static | BindingFlags.NonPublic)!;
	long Stamp(params uint[] packages) => (long) stampOf.Invoke(null, [packages.AsEnumerable()])!;
	Check("dlc licences: the stamp is the same for the same licences in any order, different when one is added, never 0",
		(Stamp(3, 1, 2) == Stamp(1, 2, 3)) && (Stamp(1, 2, 3) != Stamp(1, 2, 3, 4)) && (Stamp() != 0) && (Stamp(1) != Stamp(2)));

	// Kept on disk: the map reads back the same.
	GamerFarm.Core.DlcAchievements.Map? back = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Core.DlcAchievements.Map>(System.Text.Json.JsonSerializer.Serialize(codMap));
	Check("dlc map: saved and read back, it says the same",
		(back != null) && (back.Owners.Count == 63) && (HoldOf(back, "ACH_1") == NotOwned) && (HoldOf(back, "ACH_100") == Unmapped)
		&& (HoldOf(back, "ACH_100", [.. ownsAllButMw]) == None) && (back.Names?.Count == 157));

	// Every way an achievement gets set asks first.
	string pacerSrc = Src("Modules/AchievementPacer.cs");
	Check("dlc: the pacer only picks what the DLC rule allows, and holds a game it hasn't worked out",
		pacerSrc.Contains("Sorted sorted = Sort(set, dlc, skipMultiplayer, refused);", StringComparison.Ordinal)
		&& pacerSrc.Contains("if (hold is DlcAchievements.Hold.NotOwned or DlcAchievements.Hold.Unmapped) {\n\t\t\t\theldDlc++;\n\n\t\t\t\tcontinue;", StringComparison.Ordinal)
		&& pacerSrc.Contains("List<Achievement> eligible = [.. Eligible(sorted, set.All, already, floor, hours, typical).Where(static a => TraitsOf(a).Meta == Meta.None)];", StringComparison.Ordinal)
		&& pacerSrc.Contains("List<Achievement> ready = ReadyMetas(sorted.Candidates, set.All, NoNames);", StringComparison.Ordinal)
		&& pacerSrc.Contains("if (!dlc.Known) {\n\t\t\tlock (_gate) {\n\t\t\t\tg.Last = Outcome.DlcChecking;", StringComparison.Ordinal)
		&& pacerSrc.Contains("Outcome.Complete or Outcome.SteamOnly or Outcome.Capped or Outcome.DlcOnly or Outcome.DlcUnmapped", StringComparison.Ordinal));
	Check("dlc: the pacer keeps the licence stamp and the DLC owned with what it concluded, saved, and re-reads them every tick",
		pacerSrc.Contains("g.Licences = dlc.Licences;\n\t\t\tg.DlcOwned = [.. dlc.Owned.Order()];", StringComparison.Ordinal)
		&& pacerSrc.Contains("\t\tawait RecheckLicencesAsync(ct).ConfigureAwait(false);", StringComparison.Ordinal)
		&& pacerSrc.Contains("Licences = s.Licences", StringComparison.Ordinal) && pacerSrc.Contains("DlcOwned = kv.Value.DlcOwned", StringComparison.Ordinal));
	Check("dlc: an achievement the map has never seen keeps the game 'checking', not done",
		pacerSrc.Contains("if (sorted.Checking > 0) {\n\t\t\t\tlock (_gate) {\n\t\t\t\t\tg.Last = Outcome.DlcChecking;", StringComparison.Ordinal)
		&& pacerSrc.Contains("if (hold == DlcAchievements.Hold.Checking) {\n\t\t\t\tchecking++;", StringComparison.Ordinal));
	string unlockSrc = Src("Core/UnlockEverything.cs");
	Check("dlc: unlock-everything leaves them, skips a game it can't work out, and doesn't say Steam sets what's held",
		unlockSrc.Contains("Modules.AchievementPacer.Sorted sorted = Modules.AchievementPacer.Sort(set, dlc, bot.Cfg.AchievementSkipMultiplayer, new HashSet<string>());", StringComparison.Ordinal)
		&& unlockSrc.Contains("counted += sorted.Counters;", StringComparison.Ordinal)
		&& unlockSrc.Contains("if (!dlc.Known) {\n\t\t\t\tunsure++;", StringComparison.Ordinal)
		&& unlockSrc.Contains("Log.Good(!heldBack && (steamOnly > 0)", StringComparison.Ordinal));
	string commandsSrc = Src("Commands.cs");
	Check("dlc: 'cheevo unlock' refuses one, and 'unlock all' leaves them out",
		commandsSrc.Contains("if ((dlc != null) && !dlc.Allows(one)) {", StringComparison.Ordinal)
		&& commandsSrc.Contains("(chosen, int metas) = AchievementPacer.WithoutWaitingMetas(set.All, sorted.Candidates);", StringComparison.Ordinal)
		&& commandsSrc.Contains("held = sorted.HeldDlc;", StringComparison.Ordinal)
		&& commandsSrc.Contains("return new Said(\"Still checking which of {0}'s achievements come with DLC", StringComparison.Ordinal));
	Check("dlc: dlcach never says a game's DLC have no achievements when the store just doesn't say, and says why a game is held",
		!commandsSrc.Contains("None of its DLC have achievements in its list.", StringComparison.Ordinal)
		&& commandsSrc.Contains("\"Held: {0} is missing DLC, and Steam doesn't list which achievements they add", StringComparison.Ordinal));
	string dlcSrc = Src("Core/DlcAchievements.cs");
	Check("dlc: app info answered without its access token is 'couldn't ask', never 'no DLC'",
		dlcSrc.Contains("if (product.MissingToken) {", StringComparison.Ordinal)
		&& dlcSrc[dlcSrc.IndexOf("if (product.MissingToken) {", StringComparison.Ordinal)..].Split("\n\t\t\t\t\t}")[0].Contains("return null;", StringComparison.Ordinal));
	Check("dlc: the game's list is read for every game, DLC or none",
		dlcSrc.Contains("List<Entry>? schema = await SchemaAsync(app, ct).ConfigureAwait(false);", StringComparison.Ordinal)
		&& !dlcSrc.Contains("if (listed.Count > 0) {", StringComparison.Ordinal));
	Check("dlc: 'dlc' is in the command list, with dlcach still reaching it",
		GamerFarm.Commands.All.Any(static c => (c.Name == "dlc") && c.Matches("dlcach") && c.Matches("dlcachievements")) && !GamerFarm.Commands.All.Any(static c => c.Name == "dlcach"));

	// Pure cosmetics never hold a game. Call of Duty has close to a hundred DLC, nearly all skins and points, and every
	// one of them used to hold the whole game on an account without it. Real store names.
	string[] cosmetic = [
		"Call of Duty®: Modern Warfare® II - Desert Rogue: Pro Pack",
		"Call of Duty®: Modern Warfare® II - Dune Stalker: Starter Pack",
		"Call of Duty®: Modern Warfare® II - BlackCell (Season 03)",
		"Call of Duty®: Black Ops 7 or Call of Duty®: Warzone™ Points",
		"Call of Duty®: Modern Warfare® III - Vault Edition Pack",
		"Call of Duty®: Modern Warfare® II - Tracer Pack: Dark Energy Ultra Skin",
		"Call of Duty®: Modern Warfare® II - Operator Bundle",
		"Call of Duty®: Black Ops 6 - BlackCell Battle Pass",
		"Game - 1,100 Gold",
		"Game - Weapon Camo and Calling Card Set",
		"Game - Supporter Pack",
		"Game - Avatars"
	];
	string[] content = [
		"Call of Duty®: Modern Warfare® II - Campaign",
		"Call of Duty®: Black Ops 6 - Vault Edition Upgrade",
		"Borderlands 2: Ultimate Vault Hunter Upgrade Pack 2",
		"Borderlands 2: Commander Lilith & the Fight for Sanctuary",
		"Borderlands 2: Gunzerker Madness Pack",
		"Borderlands 2: Headhunter 3: Mercenary Day",
		"Borderlands 2 Season Pass",
		"Cuphead - The Delicious Last Course",
		"Game - Zombies Skin Pack",
		"Game - Skins and Map Pack",
		"Game - DLC 2 Outfits",
		"Game - Season Pass Skin Bundle",
		"Game - Tracer Pack Bundle",
		"Game - Gold Edition",
		"Game - Complete Costume Collection",
		"Game - Story Expansion Cosmetic Pack",
		"Game - Deluxe Pack",
		"Game - Starter Bundle",
		"Game - Add-on Content: Skins"
	];
	Check("dlc cosmetic: skins, tracer packs, BlackCell, COD Points, a Vault Edition Pack never hold a game",
		cosmetic.All(static n => GamerFarm.Core.DlcAchievements.Cosmetic(n) && GamerFarm.Core.DlcAchievements.Harmless("dlc", n)),
		string.Join(" | ", cosmetic.Where(static n => !GamerFarm.Core.DlcAchievements.Cosmetic(n))));
	Check("dlc cosmetic: a campaign, an upgrade pack, a story DLC, a season pass - or a pack that doesn't say what's in it - still can",
		!content.Any(static n => GamerFarm.Core.DlcAchievements.Cosmetic(n) || GamerFarm.Core.DlcAchievements.Harmless("dlc", n)),
		string.Join(" | ", content.Where(static n => GamerFarm.Core.DlcAchievements.Harmless("dlc", n))));
	Check("dlc cosmetic: whole words, any case - 'Skinwalker' and 'Pointsman' aren't skins or points, 'SKINS' is",
		!GamerFarm.Core.DlcAchievements.Cosmetic("Game - Skinwalker") && !GamerFarm.Core.DlcAchievements.Cosmetic("Game - The Pointsman")
		&& GamerFarm.Core.DlcAchievements.Cosmetic("GAME - SKINS"));

	// A DLC the store gives figures for is placed by them, whatever it's called; a count with no names holds the game.
	List<GamerFarm.Core.DlcAchievements.Dlc> named = GamerFarm.Core.DlcAchievements.Merge(9, [
		new(91, 91, "Game - Skin Pack", 3, ["Cup 4", "Cup 5", "Cup 6"], Type: "dlc"),
		new(92, 92, "Game - Operator Bundle", 2, [], Type: "dlc"),
		new(93, 0, "Game - Outfits", 0, [], Listed: false)
	]);
	GamerFarm.Core.DlcAchievements.Map namedMap = GamerFarm.Core.DlcAchievements.Assemble(9, "Game", cup, named, 3, 2, DateTime.UtcNow);
	Check("dlc figures win: a 'skin pack' the store gives achievements for is placed by them; one with a count and no names holds the game; a delisted skin pack doesn't",
		namedMap.Owners["c4"].SequenceEqual([91u]) && namedMap.Owners["c6"].SequenceEqual([91u]) && !namedMap.Owners.ContainsKey("c7")
		&& (named.Single(static d => d.App == 92).Unsure == GamerFarm.Core.DlcAchievements.Doubt.NoFigures)
		&& (named.Single(static d => d.App == 93).Unsure == GamerFarm.Core.DlcAchievements.Doubt.None)
		&& (HoldOf(namedMap, "C0", 91) == Unmapped) && (HoldOf(namedMap, "C0", 91, 92) == None) && (HoldOf(namedMap, "C5", 92) == NotOwned));
	Check("dlc map: Call of Duty's skin pack isn't a group at all - only what could hold the game is",
		codMap.Groups.All(static g => g.App != 2127790) && (codMap.Rule == GamerFarm.Core.DlcAchievements.RuleNow));

	// A game that earns anyway (every game nobody left alone): the DLC that can't be placed count as owned, the ones
	// placed exactly still go by the licences.
	HashSet<uint> vouched = GamerFarm.Core.DlcAchievements.Counted(codMap, ownsNothing, anyway: true);
	GamerFarm.Core.DlcAchievements.View trustedView = new() { Map = codMap, Licensed = ownsNothing, Owned = vouched, Trusted = true };
	Check("dlc trusted: only what can't be placed is counted as owned - Black Ops 6's 63-156 unlockable, both Modern Warfares still held",
		vouched.SetEquals([2933620u, 2127791u]) && (HoldOf(codMap, "ACH_0", [.. vouched]) == NotOwned)
		&& (HoldOf(codMap, "ACH_30", [.. vouched]) == NotOwned) && (HoldOf(codMap, "ACH_140", [.. vouched]) == None),
		string.Join(",", vouched));
	Check("dlc trusted: the view isn't 'can't map', holds only the Modern Warfares' 63; an achievement the map has never seen still waits",
		trustedView.Known && !trustedView.Unmapped && (trustedView.NotOwnedCount == 63) && !trustedView.Allows(Ach("ACH_3"))
		&& trustedView.Allows(Ach("ACH_140")) && (trustedView.Of(Ach("ACH_157")) == Checking) && (trustedView.Unplaceable.Count == 0),
		$"{trustedView.NotOwnedCount}");
	Check("dlc trusted: not vouched for, the licences are all that count; no map, nothing is counted",
		GamerFarm.Core.DlcAchievements.Counted(codMap, ownsMw2, anyway: false).SetEquals(ownsMw2)
		&& (GamerFarm.Core.DlcAchievements.Counted(null, ownsNothing, anyway: true).Count == 0));
	GamerFarm.Core.DlcAchievements.View trustedUnread = new() { Map = codMap, OwnershipRead = false, Trusted = true };
	Check("dlc trusted: licences that couldn't be read are still 'checking' - vouching doesn't skip that",
		!trustedUnread.Known && (trustedUnread.Of(Ach("ACH_140")) == Checking));
	Check("dlc trusted: the left-alone list is kept per account, empty by default, not a setting anybody fills in - and the old 'carry on' list is gone",
		!GamerFarm.Config.Settings.Bot.Any(static d => d.Name is "AchievementDlcTrusted" or "AchievementDlcLeft")
		&& (typeof(GamerFarm.Config.BotConfig).GetProperty("AchievementDlcTrusted") == null) && (new GamerFarm.Config.BotConfig().AchievementDlcLeft.Count == 0));

	MethodInfo trustKey = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("TrustKey", BindingFlags.Static | BindingFlags.NonPublic)!;
	string TrustKey(List<uint>? apps) => (string) trustKey.Invoke(null, [apps])!;
	Check("dlc trusted: the list is the same in any order - a change is a game added or taken off",
		(TrustKey([10, 20]) == TrustKey([20, 10, 20])) && (TrustKey(null) == TrustKey([])) && (TrustKey([10]) != TrustKey([10, 20])));
	Check("dlc trusted: leaving a game alone, or taking that back, has held games looked at again - the pacer watches the left-alone list, the view reads it each time",
		pacerSrc.Contains("bool trustChanged = trusted != _trustSeen;", StringComparison.Ordinal)
		&& pacerSrc.Contains("string trusted = TrustKey(Bot.Cfg.AchievementDlcLeft.Keys);", StringComparison.Ordinal)
		&& pacerSrc.Contains("if (!trustChanged && (licences == stamp) && !mapChanged) {", StringComparison.Ordinal)
		&& dlcSrc.Contains("bool trusted = !bot.Cfg.AchievementDlcLeft.ContainsKey(app);", StringComparison.Ordinal)
		&& dlcSrc.Contains("Owned = Counted(map, licensed, trusted)", StringComparison.Ordinal));
	Check("dlc rules: a map built by older rules is built again",
		dlcSrc.Contains("(map.Rule < RuleNow)", StringComparison.Ordinal));

	// ── more add-on probes ──────────────────────────────────────────────────────────────

	// 1. Only a licence the account has for good is owning a DLC: not a free weekend, a timed trial, a guest pass, or
	// one that ran out, was cancelled or hasn't gone through yet.
	MethodInfo isPermanent = typeof(GamerFarm.Core.Bot).GetMethod("IsPermanent", BindingFlags.Static | BindingFlags.NonPublic)!;
	bool Permanent(SteamKit2.ELicenseFlags flags, int minutes = 0, SteamKit2.ELicenseType type = SteamKit2.ELicenseType.SinglePurchase,
		SteamKit2.EPaymentMethod method = SteamKit2.EPaymentMethod.CreditCard) => (bool) isPermanent.Invoke(null, [flags, minutes, type, method])!;
	Check("dlc own: a plain bought licence, one that renews, a subscription and a gift are for good",
		Permanent(SteamKit2.ELicenseFlags.None) && Permanent(SteamKit2.ELicenseFlags.Renew)
		&& Permanent(SteamKit2.ELicenseFlags.None, type: SteamKit2.ELicenseType.RecurringCharge)
		&& Permanent(SteamKit2.ELicenseFlags.None, method: SteamKit2.EPaymentMethod.GuestPass)
		&& Permanent(SteamKit2.ELicenseFlags.None, method: SteamKit2.EPaymentMethod.Complimentary));
	Check("dlc own: expired, pending, cancelled (by the user, by Steam, for fraud) and not activated are not",
		!Permanent(SteamKit2.ELicenseFlags.Expired) && !Permanent(SteamKit2.ELicenseFlags.Pending)
		&& !Permanent(SteamKit2.ELicenseFlags.CancelledByUser) && !Permanent(SteamKit2.ELicenseFlags.CancelledByAdmin)
		&& !Permanent(SteamKit2.ELicenseFlags.CancelledByFriendlyFraudLock) && !Permanent(SteamKit2.ELicenseFlags.NotActivated)
		&& !Permanent(SteamKit2.ELicenseFlags.Renew | SteamKit2.ELicenseFlags.Expired));
	Check("dlc own: a free weekend or timed trial (a minute limit, a limited-use licence, a guest pass that isn't a gift) is not",
		!Permanent(SteamKit2.ELicenseFlags.None, minutes: 120)
		&& !Permanent(SteamKit2.ELicenseFlags.None, type: SteamKit2.ELicenseType.SinglePurchaseLimitedUse)
		&& !Permanent(SteamKit2.ELicenseFlags.None, type: SteamKit2.ELicenseType.LimitedUseDelayedActivation)
		&& !Permanent(SteamKit2.ELicenseFlags.None, type: SteamKit2.ELicenseType.RecurringChargeLimitedUse)
		&& !Permanent(SteamKit2.ELicenseFlags.None, type: SteamKit2.ELicenseType.NoLicense)
		&& !Permanent(SteamKit2.ELicenseFlags.None, type: SteamKit2.ELicenseType.RecurringCharge, method: SteamKit2.EPaymentMethod.GuestPass));
	DateTime early = new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), late = early.AddYears(1);
	GamerFarm.Core.AppOwnership ownExpired = new(late, true, Own: true, Permanent: false);
	GamerFarm.Core.AppOwnership familyCopy = new(early, true, Own: false, Permanent: false);
	GamerFarm.Core.AppOwnership ownForGood = new(late, false, Own: true, Permanent: true);
	GamerFarm.Core.AppOwnership joinedFamily = ownExpired.Join(familyCopy), joinedGood = familyCopy.Join(ownForGood);
	Check("dlc own: two licences for one app - earliest date, paid if either, for good only from the account's own licence for good",
		joinedFamily is { Own: true, Permanent: false, Paid: true } && (joinedFamily.Since == early)
		&& joinedGood is { Own: true, Permanent: true, Paid: true } && (joinedGood.Since == early));
	Dictionary<uint, GamerFarm.Core.AppOwnership> expiredMw2 = new() { [1962660] = ownExpired, [3595230] = familyCopy };
	Dictionary<uint, GamerFarm.Core.AppOwnership> boughtMw2 = new() { [3595230] = ownForGood };
	Check("dlc own: a free-weekend or run-out Modern Warfare II isn't owning it; bought, it is",
		(GamerFarm.Core.DlcAchievements.OwnedGroups(codMap, id => expiredMw2.TryGetValue(id, out GamerFarm.Core.AppOwnership o) && o.Permanent).Count == 0)
		&& GamerFarm.Core.DlcAchievements.OwnedGroups(codMap, id => boughtMw2.TryGetValue(id, out GamerFarm.Core.AppOwnership o) && o.Permanent).SetEquals([1962660u]));
	string botSrc = Src("Core/Bot.cs");
	Check("dlc own: the DLC rule and the library's play history ask 'for good', and the licence stamp counts only those",
		dlcSrc.Contains("licences.TryGetValue(id, out AppOwnership o) && o.Permanent", StringComparison.Ordinal)
		&& Src("Core/Library.cs").Contains("licensed.TryGetValue(app, out AppOwnership o) && o.Permanent", StringComparison.Ordinal)
		&& botSrc.Contains("_licenseStamp = StampOf(_licenses.Where(static l => l.Value.Own && l.Value.Permanent)", StringComparison.Ordinal)
		&& botSrc.Contains("IsPermanent(license.LicenseFlags, license.MinuteLimit, license.LicenseType, license.PaymentMethod)", StringComparison.Ordinal)
		&& Src("Core/RefundGuard.cs").Contains("own.Refundable && ", StringComparison.Ordinal));

	// 2. A block drawn generously holds back; only its certain part lets an achievement go in a game that can't be
	// mapped. Base 0-4, a DLC nobody can place at 5-7 (hidden), an owned DLC at 8-11.
	GamerFarm.Core.DlcAchievements.Entry Row(int i, bool hide = false) => new($"E{i}", $"Probe {i}", "Do a probe thing.", hide);
	List<GamerFarm.Core.DlcAchievements.Entry> probe = [.. Enumerable.Range(0, 12).Select(i => Row(i, i is >= 5 and <= 7))];
	GamerFarm.Core.DlcAchievements.Map probeMap = GamerFarm.Core.DlcAchievements.Assemble(70, "Probe", probe, GamerFarm.Core.DlcAchievements.Merge(70, [
		new(100, 100, "Probe - Owned Story", 4, ["Probe 8", "Probe 9", "Probe 10", "Probe 11"], Type: "dlc"),
		new(200, 200, "Probe - Mystery Content", 0, [], Type: "dlc")
	], "Probe"), 2, 2, DateTime.UtcNow);
	(List<int> generous, bool probeExact, List<int> strictBlock) = GamerFarm.Core.DlcAchievements.LocateBoth(
		GamerFarm.Core.DlcAchievements.Places([.. probe.Select(static e => e.Display)], ["Probe 8", "Probe 9", "Probe 10", "Probe 11"]), 4, 12, [.. probe.Select(static e => e.Hidden)]);
	Check("dlc strict: the owned DLC's block is 5-11 to hold back, 8-11 for certain",
		probeExact && generous.SequenceEqual(Range(5, 7)) && strictBlock.SequenceEqual(Range(8, 4)), $"{string.Join(",", generous)} / {string.Join(",", strictBlock)}");
	Check("dlc strict: owning A but not the unplaceable B - B's hidden ones just before A are held, A's own are fine, the base game held",
		(HoldOf(probeMap, "E5", 100) == Unmapped) && (HoldOf(probeMap, "E6", 100) == Unmapped) && (HoldOf(probeMap, "E7", 100) == Unmapped)
		&& (HoldOf(probeMap, "E8", 100) == None) && (HoldOf(probeMap, "E11", 100) == None) && (HoldOf(probeMap, "E0", 100) == Unmapped));
	Check("dlc strict: without A the whole generous block is held; owning both, the game can be mapped and it's all fine",
		(HoldOf(probeMap, "E5") == NotOwned) && (HoldOf(probeMap, "E8") == NotOwned)
		&& (HoldOf(probeMap, "E5", 100, 200) == None) && (HoldOf(probeMap, "E0", 100, 200) == None));
	GamerFarm.Core.DlcAchievements.View probeView = new() { Map = probeMap, Owned = [100] };
	Check("dlc strict: a held one in an owned block names the DLC that can't be placed as the reason",
		probeView.Missing(Ach("E6")).SequenceEqual(["Probe - Mystery Content"]) && !probeView.Allows(Ach("E6")) && probeView.Allows(Ach("E9")));
	GamerFarm.Core.DlcAchievements.Map? probeBack = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Core.DlcAchievements.Map>(System.Text.Json.JsonSerializer.Serialize(probeMap));
	GamerFarm.Core.DlcAchievements.Map probeOld = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Core.DlcAchievements.Map>(System.Text.Json.JsonSerializer.Serialize(probeMap))!;
	probeOld.Sure = null;
	Check("dlc strict: kept on disk; a map saved before it was kept lets nothing go in a game it can't map",
		(probeBack != null) && (HoldOf(probeBack, "E8", 100) == None) && (HoldOf(probeBack, "E6", 100) == Unmapped)
		&& (HoldOf(probeOld, "E8", 100) == Unmapped) && (HoldOf(probeOld, "E8", 100, 200) == None));

	// Avatar: Frontiers of Pandora's shape: a run of hidden base-game ones right before an owned DLC's block, another DLC
	// placed after it, and one that can't be placed.
	List<GamerFarm.Core.DlcAchievements.Entry> pandora = [.. Enumerable.Range(0, 33).Select(i => Row(i, i is >= 20 and <= 22))];
	List<GamerFarm.Core.DlcAchievements.Dlc> pandoraDlc = GamerFarm.Core.DlcAchievements.Merge(2840770, [
		new(2840780, 2840780, "Avatar: Frontiers of Pandora™ – The Sky Breaker", 5, [.. Enumerable.Range(23, 5).Select(static i => $"Probe {i}")], Type: "dlc"),
		new(2840790, 2840790, "Avatar: Frontiers of Pandora™ – Secrets of The Spires", 5, [.. Enumerable.Range(28, 5).Select(static i => $"Probe {i}")], Type: "dlc"),
		new(2840800, 2840800, "Avatar: Frontiers of Pandora™ – Resistance Pack", 0, [], Type: "dlc")
	], "Avatar: Frontiers of Pandora™");
	GamerFarm.Core.DlcAchievements.Map pandoraMap = GamerFarm.Core.DlcAchievements.Assemble(2840770, "Avatar: Frontiers of Pandora™", pandora, pandoraDlc, 3, 3, DateTime.UtcNow);
	Check("dlc strict: Avatar-shaped - owning The Sky Breaker only: the hidden run before it held, its block fine, Spires' held, base held",
		(pandoraDlc.Single(static d => d.App == 2840800).Unsure == GamerFarm.Core.DlcAchievements.Doubt.NoFigures)
		&& (HoldOf(pandoraMap, "E20", 2840780) == Unmapped) && (HoldOf(pandoraMap, "E22", 2840780) == Unmapped)
		&& (HoldOf(pandoraMap, "E23", 2840780) == None) && (HoldOf(pandoraMap, "E27", 2840780) == None)
		&& (HoldOf(pandoraMap, "E28", 2840780) == NotOwned) && (HoldOf(pandoraMap, "E0", 2840780) == Unmapped));
	Check("dlc strict: Avatar-shaped - owning the unplaceable one too, the hidden run is the base game's again; without The Sky Breaker it's held",
		(HoldOf(pandoraMap, "E21", 2840780, 2840800) == None) && (HoldOf(pandoraMap, "E0", 2840780, 2840800) == None)
		&& (HoldOf(pandoraMap, "E21", 2840800) == NotOwned) && (HoldOf(pandoraMap, "E28", 2840780, 2840800) == NotOwned));

	// 3. Cosmetic: the game's own name is taken off first, words that can mean something else need a pack, more words
	// say there's something to play, and a name these lists can't read isn't called cosmetic.
	bool Cos(string n, string game = "") => GamerFarm.Core.DlcAchievements.Cosmetic(n, game);
	string[] notCosmetic = [
		"Survival Points: Arena Challenge", "Operator Pack: Heist Adventure", "Skin Pack + New Arena", "Coins & New Adventure",
		"Closing Credits", "Charm City", "The Profile of Evil", "Season 2 Gold Edition", "Skin Pack 新しいマップ",
		"Game - Second Skin", "Game - Tales of the Island", "Game - Act II", "Game - Operation Blackout", "Game - Trials Pack",
		"Game - Avatar", "Game - Emblem", "Game - 2,000 Gold Edition", "Game - Скины", "Game - Points of No Return"
	];
	Check("dlc cosmetic: these probes - none of them is cosmetic",
		!notCosmetic.Any(n => Cos(n) || GamerFarm.Core.DlcAchievements.Harmless("dlc", n)), string.Join(" | ", notCosmetic.Where(n => Cos(n))));
	Check("dlc cosmetic: Avatar: Frontiers of Pandora's story DLC aren't avatar packs - with the game's name or without",
		!Cos("Avatar: Frontiers of Pandora™ – The Sky Breaker", "Avatar: Frontiers of Pandora")
		&& !Cos("Avatar: Frontiers of Pandora™ – Secrets of The Spires", "Avatar: Frontiers of Pandora™")
		&& !Cos("Avatar: Frontiers of Pandora™ – The Sky Breaker") && !Cos("Avatar: Frontiers of Pandora™ – Secrets of The Spires")
		&& (pandoraDlc.Single(static d => d.App == 2840780).Unsure == GamerFarm.Core.DlcAchievements.Doubt.None));
	string[] codCosmetic = [
		"Call of Duty®: Modern Warfare® II - Desert Rogue: Pro Pack",
		"Call of Duty®: Modern Warfare® II - BlackCell (Season 03)",
		"Call of Duty®: Black Ops 7 or Call of Duty®: Warzone™ Points",
		"Call of Duty®: Modern Warfare® II - Tracer Pack: Dark Energy Ultra Skin",
		"Call of Duty®: Modern Warfare® III - Vault Edition Pack",
		"Call of Duty®: Modern Warfare® II - Khaled Al-Asad Operator Bundle",
		"Call of Duty®: Modern Warfare® III - 2,400 Call of Duty® Points",
		"Game - Charm Pack", "Game - Weapon Charms", "Game - Profile Backgrounds", "Game - Profile Pack", "Game - Avatar Pack",
		"Game - 500 Credits", "Game - Currency Pack", "Game - Skin Pack", "Game - Legendary Skin", "Game - Emblem Pack"
	];
	Check("dlc cosmetic: Call of Duty's skins, tracer packs, BlackCell, Points, operator bundles still are - with the game's name taken off too",
		codCosmetic.All(n => Cos(n) && Cos(n, "Call of Duty®") && GamerFarm.Core.DlcAchievements.Harmless("dlc", n, "Call of Duty®")),
		string.Join(" | ", codCosmetic.Where(n => !Cos(n) || !Cos(n, "Call of Duty®"))));
	// A number and a money word only make a currency pack at the end of the name or before "pack" - not in a story's title.
	Check("dlc cosmetic: \"1849 Gold Rush\" and \"2 Gems of Darkness\" are stories, \"1,100 Gold\" and \"500 Credits Pack\" are currency",
		!Cos("Game - 1849 Gold Rush") && !Cos("Game - 2 Gems of Darkness") && !Cos("Game - 300 Points of Light")
		&& !Cos("Game - 500 Gold Setup") && !Cos("Game - 300 Coins Settlers") && !Cos("Game - 1000 Credits Package")
		&& !Cos("Game - The 7 Gems") && !Cos("Game - Lost 3 Gold")
		&& Cos("Game - 1,100 Gold") && Cos("Game - 500 Credits Pack") && Cos("Game - 500 Credits") && Cos("Game - 2,000 Gems Bundle"));
	Check("dlc cosmetic: the game's own name comes off word by word, whatever its marks and separators",
		(GamerFarm.Core.DlcAchievements.WithoutGame("Avatar: Frontiers of Pandora™ – The Sky Breaker", "Avatar: Frontiers of Pandora") == "the sky breaker")
		&& (GamerFarm.Core.DlcAchievements.WithoutGame("Fallout New Vegas: Dead Money", "Fallout: New Vegas") == "dead money")
		&& (GamerFarm.Core.DlcAchievements.WithoutGame("Skins", "Zombie Game") == "skins")
		&& !Cos("Zombie Army 4", "Zombie Army 4") && Cos("Zombie Army 4: Skin Pack", "Zombie Army 4") && !Cos("Zombie Army 4: Skin Pack"));
	GamerFarm.Core.DlcAchievements.Map ruleTwo = new() { App = 7, BuiltAt = DateTime.UtcNow, Rule = 2, Names = ["c4"] };
	Check("dlc cosmetic: the rules moved on - a map built by the old ones is built again",
		(GamerFarm.Core.DlcAchievements.RuleNow == 8) && GamerFarm.Core.DlcAchievements.Stale(ruleTwo) && !GamerFarm.Core.DlcAchievements.Stale(noDlc));

	// 4. A game with DLC held back and some only Steam can award is held for DLC - so buying the DLC lets it go.
	Check("dlc steam-only: held for DLC whenever any are held, and a game saved as Steam-only with some held is moved over",
		pacerSrc.Contains("bool dlcOnly = !countersOnly && (held > 0);", StringComparison.Ordinal)
		&& pacerSrc.Contains("if ((g.Last == Outcome.SteamOnly) && (g.DlcHeld > 0)) {\n\t\t\t\t\t\tg.Last = g.Unmapped ? Outcome.DlcUnmapped : Outcome.DlcOnly;", StringComparison.Ordinal)
		&& pacerSrc.Contains("\"{0}: {1}/{2} - {3} are from DLC this account doesn't own, and only Steam can award the rest\"", StringComparison.Ordinal)
		&& Src("wwwroot/app.js").Contains("live.DlcHeld < live.Total - live.Unlocked", StringComparison.Ordinal));

	// 5. The map changing lets a held game go too, and a map built without every name is built again in an hour.
	GamerFarm.Core.DlcAchievements.Map hurriedNew = new() { App = 7, BuiltAt = DateTime.UtcNow.AddMinutes(-20), Rule = GamerFarm.Core.DlcAchievements.RuleNow, Names = ["c4"], Hurried = true };
	GamerFarm.Core.DlcAchievements.Map hurriedOld = new() { App = 7, BuiltAt = DateTime.UtcNow.AddMinutes(-70), Rule = GamerFarm.Core.DlcAchievements.RuleNow, Names = ["c4"], Hurried = true };
	GamerFarm.Core.DlcAchievements.Map dayOld = new() { App = 7, BuiltAt = DateTime.UtcNow.AddDays(-2), Rule = GamerFarm.Core.DlcAchievements.RuleNow, Names = ["c4"] };
	GamerFarm.Core.DlcAchievements.Map weekOld = new() { App = 7, BuiltAt = DateTime.UtcNow.AddDays(-8), Rule = GamerFarm.Core.DlcAchievements.RuleNow, Names = ["c4"] };
	Check("dlc map age: built without every name - again after an hour; otherwise after a week",
		!GamerFarm.Core.DlcAchievements.Stale(hurriedNew) && GamerFarm.Core.DlcAchievements.Stale(hurriedOld)
		&& !GamerFarm.Core.DlcAchievements.Stale(dayOld) && GamerFarm.Core.DlcAchievements.Stale(weekOld) && GamerFarm.Core.DlcAchievements.Stale(null));
	List<GamerFarm.Core.DlcAchievements.Dlc> nameless = GamerFarm.Core.DlcAchievements.Merge(268910, [new(1117851, 0, "", 0, [], Listed: false)]);
	List<GamerFarm.Core.DlcAchievements.Dlc> namedNow = GamerFarm.Core.DlcAchievements.Merge(268910, [new(1117851, 0, "Cuphead - Official Soundtrack", 0, [], Listed: false)]);
	GamerFarm.Core.DlcAchievements.Map before = GamerFarm.Core.DlcAchievements.Assemble(268910, "Cuphead", cup, nameless, 1, 0, DateTime.UtcNow.AddHours(-2));
	GamerFarm.Core.DlcAchievements.Map rebuiltSame = GamerFarm.Core.DlcAchievements.Assemble(268910, "Cuphead", cup, nameless, 1, 0, DateTime.UtcNow);
	GamerFarm.Core.DlcAchievements.Map rebuiltNamed = GamerFarm.Core.DlcAchievements.Assemble(268910, "Cuphead", cup, namedNow, 1, 0, DateTime.UtcNow);
	Check("dlc map change: a new build is a new stamp; what it says is the same when nothing changed, different once the DLC could be named",
		(GamerFarm.Core.DlcAchievements.Stamp(before) != GamerFarm.Core.DlcAchievements.Stamp(rebuiltSame)) && (GamerFarm.Core.DlcAchievements.Stamp(null) == 0)
		&& (GamerFarm.Core.DlcAchievements.HoldKey(before, new HashSet<uint>()) == GamerFarm.Core.DlcAchievements.HoldKey(rebuiltSame, new HashSet<uint>()))
		&& (GamerFarm.Core.DlcAchievements.HoldKey(before, new HashSet<uint>()) != GamerFarm.Core.DlcAchievements.HoldKey(rebuiltNamed, new HashSet<uint>()))
		&& (HoldOf(before, "C1") == Unmapped) && (HoldOf(rebuiltNamed, "C1") == None)
		&& (GamerFarm.Core.DlcAchievements.HoldKey(before, new HashSet<uint>()) != GamerFarm.Core.DlcAchievements.HoldKey(before, new HashSet<uint> { 1117851 })));
	Check("dlc map change: a held game is looked at again when its map is built again and says something else, and its map is kept fresh",
		pacerSrc.Contains("? (licences != 0) && DlcChanged(before, view.Owned)\n\t\t\t\t: (DlcChanged(before, view.Owned) || (key != holdKey));", StringComparison.Ordinal)
		// Held before any of this was recorded: noted down, not let go - and not asked for urgently every minute while a
		// rebuild is under way; a stale map whose rebuild failed is still looked at.
		&& pacerSrc.Contains("bool first = holdKey == 0;", StringComparison.Ordinal)
		&& pacerSrc.Contains("if ((map == null) || (DlcAchievements.Stale(map) && DlcAchievements.IsPending(app))) {", StringComparison.Ordinal)
		// ...and an undo made while it waits isn't marked as seen until the game has been looked at.
		&& pacerSrc.Contains("if (trustChanged && (map != null)) {\n\t\t\t\t\tall = false;\n\t\t\t\t}\n\n\t\t\t\tcontinue;", StringComparison.Ordinal)
		// A free weekend's licence looks like a purchase: the package says it's a free weekend. Not its end date - a
		// free-to-keep giveaway has one too.
		&& Src("Core/Bot.cs").Contains("bool timed = package.KeyValues[\"extended\"][\"freeweekend\"].AsInteger() != 0;", StringComparison.Ordinal)
		&& !Src("Core/Bot.cs").Contains("[\"expirytime\"]", StringComparison.Ordinal)
		// Part of Steam's answer is no answer, for ownership and for DLC names alike.
		&& Src("Core/Bot.cs").Contains("if ((pages == null) || !result.Complete) {", StringComparison.Ordinal)
		&& Src("Core/DlcAchievements.cs").Contains("if (info.Failed || (info.Results == null) || !info.Complete) {", StringComparison.Ordinal)
		// A grind that ends has the card farmer look again within the minute, not after its whole wait.
		&& Src("Modules/CardFarmer.cs").Contains("|| (grinding && !Bot.Grinding)", StringComparison.Ordinal)
		// dlcach with nothing left to hold says so, not "0 achievement(s) ... are left alone".
		&& Src("Commands.cs").Contains("? new Said(\"Held: {0} is missing DLC", StringComparison.Ordinal)
		&& Src("Commands.cs").Contains("so there's nothing to hold.\", bot.Name)", StringComparison.Ordinal)
		// No ownership answer keeps refund protection's holds rather than letting every game go.
		&& Src("Core/RefundGuard.cs").Contains("bool unanswered = owned.Count == 0;", StringComparison.Ordinal)
		&& Src("Core/RefundGuard.cs").Contains("if (unanswered) {\n\t\t\t\t\tif (_held.Contains(game.AppId)) {\n\t\t\t\t\t\theld.Add(game.AppId);", StringComparison.Ordinal)
		// ...while a family-shared game, judged from the library alone, is still held without that answer.
		&& (Src("Core/RefundGuard.cs").IndexOf("if (game.Shared) {", StringComparison.Ordinal) < Src("Core/RefundGuard.cs").IndexOf("if (unanswered) {\n\t\t\t\t\tif", StringComparison.Ordinal))
		&& !Src("Core/RefundGuard.cs").Contains("TimeSpan.FromMinutes(17);\n\n\t\t\t\treturn;", StringComparison.Ordinal)
		// A change to the vouched-for list stays unseen until a whole pass has seen it.
		&& pacerSrc.Contains("} else if (trustChanged) {\n\t\t\t_trustSeen = null;", StringComparison.Ordinal)
		&& pacerSrc.Contains("if (DlcAchievements.Stale(map)) {\n\t\t\t\tDlcAchievements.Request(Bot, app);", StringComparison.Ordinal)
		&& pacerSrc.Contains("g.MapStamp = mapStamp;\n\t\t\tg.HoldKey = holdKey;", StringComparison.Ordinal)
		&& pacerSrc.Contains("MapStamp = s.MapStamp,\n\t\t\t\t\t\tHoldKey = s.HoldKey", StringComparison.Ordinal)
		&& dlcSrc.Contains("map.Hurried = !answered;", StringComparison.Ordinal));

	// 6. Two pages that come to the same DLC are one, whichever came first.
	GamerFarm.Core.DlcAchievements.Page redirect = new(100, 200, "Game - Story One", 5, ["Cup 1", "Cup 2"], Type: "dlc");
	GamerFarm.Core.DlcAchievements.Page gone = new(200, 0, "", 0, [], Listed: false);
	GamerFarm.Core.DlcAchievements.Dlc one = GamerFarm.Core.DlcAchievements.Merge(9, [redirect, gone]).Single();
	GamerFarm.Core.DlcAchievements.Dlc other = GamerFarm.Core.DlcAchievements.Merge(9, [gone, redirect]).Single();
	Check("dlc merge: a page another DLC's page sends to - either order, every id kept, the figures kept, the doubt kept",
		one.Ids.Order().SequenceEqual([100u, 200u]) && other.Ids.Order().SequenceEqual([100u, 200u])
		&& (one.Total == 5) && (other.Total == 5) && (one.Highlighted.Count == 2) && (other.Highlighted.Count == 2)
		&& (one.Unsure == GamerFarm.Core.DlcAchievements.Doubt.Delisted) && (other.Unsure == GamerFarm.Core.DlcAchievements.Doubt.Delisted)
		&& (other.Name == "Game - Story One"), $"{string.Join(",", one.Ids)} {one.Total} {one.Unsure} / {string.Join(",", other.Ids)} {other.Total} {other.Unsure}");
	GamerFarm.Core.DlcAchievements.Dlc basePageAfter = GamerFarm.Core.DlcAchievements.Merge(9, [new(100, 300, "X", 4, ["Cup 3"], Type: "dlc"), new(300, 9, "Game", 30, [], Type: "game")]).Single();
	Check("dlc merge: a page that is the game's own, landing on one with figures, keeps both ids and can't be placed",
		basePageAfter.Ids.Order().SequenceEqual([100u, 300u]) && (basePageAfter.Unsure == GamerFarm.Core.DlcAchievements.Doubt.BasePage));

	// Harden: the DLC rule is asked again under the write's gate.
	string achSrc = Src("Core/Achievements.cs");
	Check("dlc write: licences and the left-alone list are asked again right before the write, by every caller",
		achSrc.Contains("if (unlock && (dlc != null) && !dlc.StillSo(bot)) {", StringComparison.Ordinal)
		&& (achSrc.IndexOf("!dlc.StillSo(bot)", StringComparison.Ordinal) > achSrc.IndexOf("await gate.WaitAsync(ct)", StringComparison.Ordinal))
		&& pacerSrc.Contains("SetCheckedAsync(Bot, set, [pick], true, ct, dlc)", StringComparison.Ordinal)
		&& commandsSrc.Contains("SetAsync(bot, set, chosen, unlock, dlc: dlc)", StringComparison.Ordinal)
		&& unlockSrc.Contains("SetAsync(bot, set, locked, true, dlc: dlc)", StringComparison.Ordinal)
		&& new GamerFarm.Core.DlcAchievements.View { Map = null }.StillSo(null!) && new GamerFarm.Core.DlcAchievements.View { Map = noDlc }.StillSo(null!));

	// ── a game with add-ons Steam doesn't explain, and what can never be lifted ─────────────────────────────────────
	// Call of Duty as on the owner's account: Modern Warfare II owned, III not; Black Ops 6 and 7 open the hub's own page
	// or none at all; a pile of packs with no figures, one of them named in a Black Ops 6 achievement's description.
	List<GamerFarm.Core.DlcAchievements.Entry> codFull = [.. Enumerable.Range(0, 157).Select(static i => new GamerFarm.Core.DlcAchievements.Entry(
		$"ACH_{i}", $"Achievement {i}", i == 100 ? "Win a match wearing the Pale Horse Pack." : "Do a thing.", false))];
	List<GamerFarm.Core.DlcAchievements.Dlc> codAll = GamerFarm.Core.DlcAchievements.Merge(1938090, [
		// The store sends both DLC ids to pages of type "game" (3595230, 3595270) - the page's type, not the DLC's.
		new(1962660, 3595230, "Call of Duty®: Modern Warfare® II", 24, [.. Enumerable.Range(0, 10).Select(static i => $"Achievement {i}")], Type: "game"),
		new(2519060, 3595270, "Call of Duty®: Modern Warfare® III", 39, [.. Enumerable.Range(24, 10).Select(static i => $"Achievement {i}")], Type: "game"),
		new(2933620, 1938090, "Call of Duty®", 157, [], Type: "game"),
		new(3606480, 0, "Call of Duty®: Black Ops 7", 0, [], Listed: false),
		new(2127791, 2127791, "Call of Duty®: Black Ops 6 - Vault Edition Upgrade", 0, [], Type: "dlc"),
		new(4000001, 4000001, "Call of Duty League™ - Atlanta FaZe Pack 2023", 0, [], Type: "dlc"),
		new(4000002, 4000002, "Call of Duty Endowment (C.O.D.E.) - Protector Pack", 0, [], Type: "dlc"),
		new(4000003, 4000003, "Call of Duty®: Black Ops 6 - Final Judgement Bundle", 0, [], Type: "dlc"),
		new(4000004, 4000004, "Call of Duty®: Black Ops 6 - Ghost Legacy Pack", 0, [], Type: "dlc"),
		new(4000005, 4000005, "Call of Duty®: Black Ops 6 - Pale Horse Pack", 0, [], Type: "dlc"),
		new(2127790, 2127790, "Call of Duty®: Modern Warfare® II - Desert Rogue: Pro Pack", 0, [], Type: "dlc")
	], "Call of Duty®");
	GamerFarm.Core.DlcAchievements.Map codFullMap = GamerFarm.Core.DlcAchievements.Assemble(1938090, "Call of Duty®", codFull, codAll, 96, 80, DateTime.UtcNow);
	HashSet<uint> mw2Licensed = GamerFarm.Core.DlcAchievements.OwnedGroups(codFullMap, static id => id == 3595230);
	HashSet<uint> mw2Trusted = GamerFarm.Core.DlcAchievements.Counted(codFullMap, mw2Licensed, anyway: true);
	Check("dlc anyway: the Pale Horse pack claims its achievement by name, and nothing about it is certain",
		codFullMap.Owners["ach_100"].SequenceEqual([4000005u]) && !(codFullMap.Sure?.ContainsKey("ach_100") ?? true)
		&& Enumerable.Range(24, 39).All(i => codFullMap.Sure!.TryGetValue($"ach_{i}", out List<uint>? s) && s.Contains(2519060u)),
		string.Join(",", codFullMap.Owners.GetValueOrDefault("ach_100") ?? []));
	Check("dlc anyway: by the licences alone - Modern Warfare II's fine, III held, Black Ops 6's range held whole, the Pale Horse one held",
		(HoldOf(codFullMap, "ACH_5", [.. mw2Licensed]) == None) && (HoldOf(codFullMap, "ACH_30", [.. mw2Licensed]) == NotOwned)
		&& (HoldOf(codFullMap, "ACH_120", [.. mw2Licensed]) == Unmapped) && (HoldOf(codFullMap, "ACH_100", [.. mw2Licensed]) == NotOwned));
	Check("dlc anyway: earning anyway - Modern Warfare II and Black Ops 6/7's range unlockable, Modern Warfare III's block (24-62) still held",
		(HoldOf(codFullMap, "ACH_5", [.. mw2Trusted]) == None) && (HoldOf(codFullMap, "ACH_23", [.. mw2Trusted]) == None)
		&& Enumerable.Range(24, 39).All(i => HoldOf(codFullMap, $"ACH_{i}", [.. mw2Trusted]) == NotOwned)
		&& Enumerable.Range(63, 94).All(i => HoldOf(codFullMap, $"ACH_{i}", [.. mw2Trusted]) == None)
		&& !mw2Trusted.Contains(2519060u),
		string.Join(",", mw2Trusted.Order()));
	GamerFarm.Core.DlcAchievements.View mw2View = new() { Map = codFullMap, Licensed = mw2Licensed, Owned = mw2Licensed };
	GamerFarm.Core.DlcAchievements.View mw2Vouched = new() { Map = codFullMap, Licensed = mw2Licensed, Owned = mw2Trusted, Trusted = true };
	Check("dlc anyway: earning anyway, the view isn't 'can't map', holds 40 (Modern Warfare III's, and the one naming the Pale Horse pack), and refuses them",
		!mw2Vouched.Unmapped && (mw2Vouched.NotOwnedCount == 40) && !mw2Vouched.Allows(Ach("ACH_40")) && !mw2Vouched.Allows(Ach("ACH_100"))
		&& mw2Vouched.Allows(Ach("ACH_150")), $"{mw2Vouched.NotOwnedCount}");

	// [X] "unlocked, but from DLC this account doesn't own" only for what's certain - Modern Warfare III's block. One held
	// on a guess (the Pale Horse one, claimed only by a pack named in its description) is "can't tell".
	Check("dlc certain: Modern Warfare III's are certainly not owned; the Pale Horse one and Black Ops 6's aren't certain",
		mw2View.Certain(Ach("ACH_30")) && !mw2View.Certain(Ach("ACH_100")) && !mw2View.Certain(Ach("ACH_120")) && !mw2View.Certain(Ach("ACH_5"))
		&& mw2View.SurelyIn(Ach("ACH_30"), 2519060) && !mw2View.SurelyIn(Ach("ACH_100"), 4000005));
	GamerFarm.Core.AchievementSet codSet = new() {
		AppId = 1938090, CrcStats = 0,
		All = [.. Enumerable.Range(0, 157).Select(i => Ach($"ACH_{i}", unlocked: i is 30 or 100 or 120 or 5))]
	};
	Check("dlc certain: only the one certainly from Modern Warfare III counts as 'unlocked without owning it'",
		(mw2View.UnlockedWithout(codSet) == 1) && (mw2Vouched.UnlockedWithout(codSet) == 1), $"{mw2View.UnlockedWithout(codSet)}");
	MethodInfo describe = typeof(GamerFarm.Commands).GetMethod("DescribeAchievements", BindingFlags.NonPublic | BindingFlags.Static)!;
	string listed = (string) describe.Invoke(null, [new GamerFarm.Core.Bot("marks", new GamerFarm.Config.BotConfig()), codSet, mw2View])!;
	string MarkOf(string name) => listed.Split('\n').FirstOrDefault(l => l.Contains($" {name} ", StringComparison.Ordinal))?.Trim()[..3] ?? "";
	Check("dlc marks: [X] only inside Modern Warfare III's exact block; the Pale Horse one unlocked is plain [x]; a locked one held on a guess [h], never [d] or [?]",
		(MarkOf("ACH_30") == "[X]") && (MarkOf("ACH_100") == "[x]") && (MarkOf("ACH_31") == "[d]") && (MarkOf("ACH_5") == "[x]")
		&& (MarkOf("ACH_121") == "[h]") && (MarkOf("ACH_120") == "[x]") && listed.Contains("[h] may come with DLC this account doesn't own - left alone", StringComparison.Ordinal),
		$"30 {MarkOf("ACH_30")} 100 {MarkOf("ACH_100")} 31 {MarkOf("ACH_31")} 5 {MarkOf("ACH_5")} 121 {MarkOf("ACH_121")} 120 {MarkOf("ACH_120")}");
	Check("dlc marks: 'dlc' counts 'unlocked without owning it' only from the certain block",
		commandsSrc.Contains("int without = owned ? 0 : set.All.Count(a => a.Unlocked && view.SurelyIn(a, g.App));", StringComparison.Ordinal));

	// ── earn anyway: no question any more - a game with add-ons Steam doesn't explain earns, base game first ─────────
	// As ViewAsync builds it for a game nobody left alone: the add-ons it can't place counted as owned, by default -
	// AchievementDlcTrusted plays no part. Modern Warfare II owned and exact (0-23), III not owned and exact (24-62),
	// 63-156 unplaceable (Black Ops 6/7 and the packs).
	GamerFarm.Core.DlcAchievements.View mw2Anyway = new() {
		Map = codFullMap, Licensed = mw2Licensed, Owned = GamerFarm.Core.DlcAchievements.Counted(codFullMap, mw2Licensed, anyway: true), Trusted = true
	};
	Check("dlc anyway: Call of Duty - Modern Warfare III (24-62) and the one naming the Pale Horse pack held, Modern Warfare II (0-23) and the rest of 63-156 allowed",
		Enumerable.Range(0, 24).All(i => mw2Anyway.Allows(Ach($"ACH_{i}"))) && Enumerable.Range(24, 39).All(i => !mw2Anyway.Allows(Ach($"ACH_{i}")))
		&& Enumerable.Range(63, 94).All(i => mw2Anyway.Allows(Ach($"ACH_{i}")) == (i != 100)) && !mw2Anyway.Unmapped && (mw2Anyway.NotOwnedCount == 40)
		&& Enumerable.Range(24, 39).All(i => mw2Anyway.Certain(Ach($"ACH_{i}"))), $"{mw2Anyway.NotOwnedCount}");
	Check("dlc anyway: the view earns anyway unless the game is left alone, and no trusted list is read",
		dlcSrc.Contains("bool trusted = !bot.Cfg.AchievementDlcLeft.ContainsKey(app);", StringComparison.Ordinal)
		&& dlcSrc.Contains("Owned = Counted(map, licensed, trusted)", StringComparison.Ordinal)
		&& !dlcSrc.Contains("bot.Cfg.AchievementDlcTrusted", StringComparison.Ordinal)
		&& !pacerSrc.Contains("AchievementDlcTrusted", StringComparison.Ordinal) && !commandsSrc.Contains("AchievementDlcTrusted", StringComparison.Ordinal));
	Check("dlc anyway: 0-23 are certain, 63-156 uncertain (earned last, [?]), 24-62 not allowed so not 'uncertain' either",
		Enumerable.Range(0, 24).All(i => !mw2Anyway.Uncertain(Ach($"ACH_{i}"))) && Enumerable.Range(63, 94).All(i => mw2Anyway.Uncertain(Ach($"ACH_{i}")) == (i != 100))
		&& Enumerable.Range(24, 39).All(i => !mw2Anyway.Uncertain(Ach($"ACH_{i}"))) && mw2Anyway.Unclear && mw2View.Unclear
		&& !mw2View.Uncertain(Ach("ACH_120")) && !new GamerFarm.Core.DlcAchievements.View { Map = noDlc, Trusted = true }.Unclear);
	Check("dlc anyway: owning every add-on, nothing is uncertain and the game isn't unclear",
		new GamerFarm.Core.DlcAchievements.View { Map = codFullMap, Licensed = [.. codFullMap.Groups.Select(static g => g.App)], Owned = [.. codFullMap.Groups.Select(static g => g.App)], Trusted = true }
			is { Unclear: false } ownsAll && !ownsAll.Uncertain(Ach("ACH_120")) && ownsAll.Allows(Ach("ACH_30")));

	// Left alone ('dlc leave'): the view isn't trusted - held as it used to be, but for Modern Warfare II's exact block.
	GamerFarm.Core.DlcAchievements.View mw2Left = new() { Map = codFullMap, Licensed = mw2Licensed, Owned = mw2Licensed, Trusted = false };
	Check("dlc left alone: 63-156 held (can't tell), 24-62 held, Modern Warfare II's own 0-23 still fine",
		mw2Left.Unmapped && Enumerable.Range(63, 94).All(i => !mw2Left.Allows(Ach($"ACH_{i}"))) && (mw2Left.Of(Ach("ACH_120")) == Unmapped)
		&& Enumerable.Range(0, 24).All(i => mw2Left.Allows(Ach($"ACH_{i}"))) && !mw2Left.Allows(Ach("ACH_40")) && !mw2Left.Uncertain(Ach("ACH_120")));
	var leftBot = new GamerFarm.Core.Bot("leftalone", new GamerFarm.Config.BotConfig { AchievementDlcLeft = new() { [1938090] = "3595230" } });
	var freeBot = new GamerFarm.Core.Bot("earns", new GamerFarm.Config.BotConfig());
	Check("dlc left alone: a write checks again - left alone since the look, what was allowed isn't any more (and back)",
		!new GamerFarm.Core.DlcAchievements.View { Map = codFullMap, Trusted = true }.StillSo(leftBot)
		&& new GamerFarm.Core.DlcAchievements.View { Map = codFullMap, Trusted = true }.StillSo(freeBot)
		&& new GamerFarm.Core.DlcAchievements.View { Map = codFullMap, Trusted = false }.StillSo(leftBot)
		&& !new GamerFarm.Core.DlcAchievements.View { Map = codFullMap, Trusted = false }.StillSo(freeBot));

	// The [?] mark in 'cheevo list': on a game that earns anyway, a locked one it can't place is [?] "earned after the
	// base game's"; Modern Warfare III's stay [d]; Modern Warfare II's are plain.
	string listedAnyway = (string) describe.Invoke(null, [new GamerFarm.Core.Bot("marks", new GamerFarm.Config.BotConfig()), codSet, mw2Anyway])!;
	string MarkAnyway(string name) => listedAnyway.Split('\n').FirstOrDefault(l => l.Contains($" {name} ", StringComparison.Ordinal))?.Trim()[..3] ?? "";
	Check("dlc marks (earns anyway): uncertain locked [?] 'probably DLC - earned last', MW3 [d], MW2 [ ], an unlocked uncertain one [x], never 'left alone' for [?]",
		(MarkAnyway("ACH_121") == "[?]") && (MarkAnyway("ACH_31") == "[d]") && (MarkAnyway("ACH_6") == "[ ]") && (MarkAnyway("ACH_120") == "[x]")
		&& (MarkAnyway("ACH_100") == "[x]") && listedAnyway.Contains("[?] probably DLC - earned last, after the base game's", StringComparison.Ordinal)
		&& !listedAnyway.Contains("left alone", StringComparison.Ordinal),
		$"121 {MarkAnyway("ACH_121")} 31 {MarkAnyway("ACH_31")} 6 {MarkAnyway("ACH_6")} 120 {MarkAnyway("ACH_120")}");

	// ── the order: base game first, uncertain last, and every order rule kept ──────────────────────────────────────
	const BindingFlags SP = BindingFlags.Static | BindingFlags.NonPublic;
	MethodInfo nextPick = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("NextPick", SP)!;
	MethodInfo inOrder = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("InOrder", SP)!;
	GamerFarm.Core.Achievement Pick(List<GamerFarm.Core.Achievement> eligible, Func<GamerFarm.Core.Achievement, bool> uncertain, bool wobble) =>
		(GamerFarm.Core.Achievement) nextPick.Invoke(null, [eligible, uncertain, wobble, null])!;
	GamerFarm.Core.Achievement G(string name, string desc, double pct) =>
		new() { Name = name, Display = name, Description = desc, StatId = 1, Bit = 0, Unlocked = false, Protected = false, GlobalPercent = pct };
	HashSet<string> unsureNames = ["RELIC_5", "RELIC_ALL", "EXPEDITION_OVER"];
	List<GamerFarm.Core.Achievement> game = [
		G("CH_1", "Complete Chapter 1", 80), G("CH_2", "Complete Chapter 2", 70), G("CH_3", "Complete Chapter 3", 60),
		G("THE_END", "Finish the story", 55), G("KILL_10", "Kill 10 enemies.", 90), G("KILL_50", "Kill 50 enemies.", 40),
		G("PERFECT", "Do something very hard.", 3),
		// Where Steam doesn't say: an add-on's, maybe - and more common than most of the base game's.
		G("RELIC_5", "Find 5 relics in the Lost Expedition", 85), G("RELIC_ALL", "Find all relics in the Lost Expedition", 50),
		G("EXPEDITION_OVER", "Finish the Lost Expedition DLC", 45)
	];

	// The pacer's own loop, cut down: what's eligible (above a 5% floor, every order rule), then the pick.
	List<string> Run(bool wobble) {
		List<GamerFarm.Core.Achievement> all = [.. game];
		List<string> order = [];

		for (int step = 0; step < 20; step++) {
			int already = all.Count(static a => a.Unlocked);
			List<GamerFarm.Core.Achievement> eligible = [.. all.Where(a => !a.Unlocked && (a.GlobalPercent >= 5)
				&& (bool) inOrder.Invoke(null, [a, all, all, already, 100.0, null])!)];

			if (eligible.Count == 0) {
				break;
			}

			GamerFarm.Core.Achievement pick = Pick(eligible, a => unsureNames.Contains(a.Name), wobble);
			order.Add(pick.Name);
			all[all.FindIndex(a => a.Name == pick.Name)] = pick with { Unlocked = true };
		}

		return order;
	}

	foreach (bool wobble in new[] { false, true }) {
		List<string> seq = Run(wobble);
		int lastSure = seq.FindLastIndex(n => !unsureNames.Contains(n)), firstUnsure = seq.FindIndex(unsureNames.Contains);
		Check($"dlc order{(wobble ? " (with the wobble)" : "")}: every eligible base-game one before any it can't place, though those are more common",
			(seq.Count == 9) && (lastSure == 5) && (firstUnsure == 6) && !seq.Contains("PERFECT"), string.Join(" ", seq));
		Check($"dlc order{(wobble ? " (with the wobble)" : "")}: the story ladder kept - chapters in order, the ending after them, a DLC's ending after the game's, rungs in order",
			(seq.IndexOf("CH_1") < seq.IndexOf("CH_2")) && (seq.IndexOf("CH_2") < seq.IndexOf("CH_3")) && (seq.IndexOf("CH_3") < seq.IndexOf("THE_END"))
			&& (seq.IndexOf("KILL_10") < seq.IndexOf("KILL_50")) && (seq.IndexOf("RELIC_5") < seq.IndexOf("RELIC_ALL"))
			&& (seq.IndexOf("THE_END") < seq.IndexOf("EXPEDITION_OVER")), string.Join(" ", seq));
	}

	Check("dlc order: no wobble - easiest first within each part",
		string.Join(" ", Run(false)) == "KILL_10 CH_1 CH_2 CH_3 THE_END KILL_50 RELIC_5 RELIC_ALL EXPEDITION_OVER", string.Join(" ", Run(false)));
	Check("dlc order: with nothing certain eligible (the rest too rare for the hours), the uncertain ones go, easiest first",
		Pick([G("RELIC_ALL", "y", 50), G("RELIC_5", "Find 5 relics in the Lost Expedition", 85)], a => unsureNames.Contains(a.Name), false).Name == "RELIC_5"
		&& Pick([G("RELIC_ALL", "y", 50), G("CH_9", "z", 2)], a => unsureNames.Contains(a.Name), true).Name == "CH_9"
		&& Pick([G("RELIC_5", "y", 85)], a => unsureNames.Contains(a.Name), true).Name == "RELIC_5");
	Check("dlc order: Call of Duty - Modern Warfare II's 10% one before Black Ops 6's 60% one; with only those left, Black Ops 6's go",
		(Pick([Ach("ACH_120") with { GlobalPercent = 60 }, Ach("ACH_5") with { GlobalPercent = 10 }], mw2Anyway.Uncertain, false).Name == "ACH_5")
		&& (Pick([Ach("ACH_120") with { GlobalPercent = 60 }, Ach("ACH_130") with { GlobalPercent = 20 }], mw2Anyway.Uncertain, false).Name == "ACH_120"));
	Check("dlc order: the pacer picks with NextPick, from what the order rules allow",
		pacerSrc.Contains("Func<Achievement, bool> later = a => sorted.Later.Contains(a.Name);", StringComparison.Ordinal)
		&& pacerSrc.Contains("Achievement pick = copyOrder != null ? FriendOrder.Pick(eligible, copyOrder, later, skip) : NextPick(eligible, later, _rng.Next(100) < 20, skip);", StringComparison.Ordinal)
		&& pacerSrc.Contains("&& InOrder(a, sorted.Reach, all, already, hours, typical))]", StringComparison.Ordinal)
		&& pacerSrc.Contains("List<Achievement> pool = sure.Count > 0 ? sure : [.. eligible];", StringComparison.Ordinal));

	// ── the pacer, on games as Steam really lays them out ───────────────────────────────────────────────────────────
	// Rows are the public list of each game (IPlayerService/GetGameAchievements): API name, the stat and bit it lives in
	// (internal_key >> 8 and & 255 - the same stat numbers the client's own schema uses), how many players have it, its
	// progress bar's count, its name and description.
	MethodInfo sortGame = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("Sort", SP)!;
	MethodInfo eligibleOf = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("Eligible", SP)!;
	MethodInfo isMultiplayer = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("IsMultiplayer", SP)!;
	MethodInfo rarityAllows = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("RarityAllows", SP)!;
	object SortIt(GamerFarm.Core.AchievementSet s, GamerFarm.Core.DlcAchievements.View v, bool skipMp, HashSet<string>? refused = null) =>
		sortGame.Invoke(null, [s, v, skipMp, refused ?? new HashSet<string>(StringComparer.Ordinal)])!;
	T Part<T>(object sorted, string name) => (T) sorted.GetType().GetProperty(name)!.GetValue(sorted)!;
	List<string> Names(object sorted, string name) => [.. Part<List<GamerFarm.Core.Achievement>>(sorted, name).Select(static a => a.Name)];
	GamerFarm.Core.AchievementSet SetOf(uint app, List<GamerFarm.Core.Achievement> all) => new() { AppId = app, All = all, CrcStats = 0 };
	List<GamerFarm.Core.Achievement> FromRows(string[] rows, Func<string, double>? counter = null) => [.. rows.Select(static r => r.Split('|')).Select(p => new GamerFarm.Core.Achievement {
		Name = p[0], StatId = uint.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture), Bit = int.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture),
		GlobalPercent = double.Parse(p[3], System.Globalization.CultureInfo.InvariantCulture), ProgressMax = double.Parse(p[4], System.Globalization.CultureInfo.InvariantCulture),
		ProgressNow = counter?.Invoke(p[0]) ?? 0, Display = p[5], Description = p[6], Unlocked = false, Protected = false })];

	// The pacer's loop, cut down: sort, what's eligible at a 1% floor and these hours, the pick (no wobble), unlocked.
	List<string> Earn(List<GamerFarm.Core.Achievement> game, GamerFarm.Core.DlcAchievements.View v, bool skipMp, double hours = 300) {
		List<GamerFarm.Core.Achievement> all = [.. game];
		List<string> order = [];

		for (int step = 0; step < 400; step++) {
			object sorted = SortIt(SetOf(v.Map?.App ?? 1, all), v, skipMp);
			int already = all.Count(static a => a.Unlocked);
			var eligible = (List<GamerFarm.Core.Achievement>) eligibleOf.Invoke(null, [sorted, all, already, 1, hours, null])!;

			if (eligible.Count == 0) {
				break;
			}

			HashSet<string> later = Part<HashSet<string>>(sorted, "Later");
			GamerFarm.Core.Achievement pick = Pick(eligible, a => later.Contains(a.Name), false);
			order.Add(pick.Name);
			all[all.FindIndex(a => a.Name == pick.Name)] = pick with { Unlocked = true };
		}

		return order;
	}

	// Cuphead (268910): the base game in stat 2, The Delicious Last Course in stat 5 - and Steam gives no achievement
	// figures for the add-on, so the map can't place it.
	string[] cupRows = [
		"DefeatBoss|2|4|76.6|0|Taking Names|Defeat a boss",
		"CompleteWorld1|2|5|53.4|0|A Walk in the Park|Defeat every boss in Inkwell Isle I",
		"CompleteWorld2|2|6|31.4|0|A Day at the Fair|Defeat every boss in Inkwell Isle II",
		"CompleteWorld3|2|7|22.0|0|A Trip Downtown|Defeat every boss in Inkwell Isle III",
		"CompleteDicePalace|2|8|18.6|0|Casino Night|Complete the Casino",
		"CompleteDevil|2|9|17.6|0|Swing You Sinner|Defeat the Devil",
		"BadEnding|2|10|11.3|0|Selling Out|Give in to the Devil",
		"SRank|2|11|9.0|0|Put On a Show|Get an S-Rank",
		"ARankWorld1|2|12|10.0|0|Sheriff|Obtain an A-Rank or higher on all bosses in Inkwell Isle I",
		"ARankWorld2|2|13|6.6|0|Boss|Obtain an A-Rank or higher on all bosses in Inkwell Isle II",
		"ARankWorld3|2|14|5.3|0|Mayor|Obtain an A-Rank or higher on all bosses in Inkwell Isle III",
		"ARankWorld4|2|15|9.7|0|King|Obtain an A-Rank or higher on all bosses in Inkwell Hell",
		"GoodEnding|2|16|17.6|0|Souls Saved|Complete the game on Normal",
		"NewGamePlus|2|17|3.6|0|Beat The Devil At His Own Game|Complete the game on Expert",
		"BoughtAllItems|2|18|10.2|0|Butter-and-Egg Man|Buy everything in Porkrind's Shop",
		"FoundSecretPassage|2|19|54.6|0|Cutting Corners|Find a shortcut",
		"ExWin|2|20|41.1|0|Ceramic Strike|Defeat a boss with an Extra Special move",
		"SuperWin|2|21|28.3|0|Porcelain Power|Defeat a boss with a Super Art",
		"SmallPlaneOnlyWin|2|22|3.9|0|Bravo Zulu P-26|Defeat a boss using only the mini-plane bullets",
		"UnlockedAllSupers|2|23|24.3|0|Magician Lord|Obtain all Super Arts",
		"NoHitsTaken|2|24|45.8|0|Perfect Run|Complete a level without getting hit",
		"FoundAllLevelMoney|2|25|13.1|0|Coffers Full|Get every coin in all of the levels",
		"ParryChain|2|26|21.7|0|Bouncing Ball|Parry five times before hitting the ground",
		"ParryApprentice|2|27|75.1|20|Parry Persistance|Complete 20 parries",
		"ParryMaster|2|28|59.1|100|Parry Performance|Complete 100 parries",
		"NoHitsTakenDicePalace|2|29|7.9|0|Rolling Sixes|Defeat King Dice without taking a hit",
		"FoundAllMoney|2|30|8.1|0|High Roller|Get every coin in the game",
		"PacifistRun|2|31|4.8|0|Pacifist|Complete all levels without killing an enemy",
		"CompleteWorldDLC|5|0|9.1|0|A Vacation in the Wilds|Defeat every boss in Inkwell Isle IV",
		"ARankWorldDLC|5|1|3.4|0|Ranger|Obtain an A-Rank or Higher on all bosses in Inkwell Isle IV",
		"DefeatBossAsChalice|5|2|13.4|0|Alive and Kicking|Defeat a boss with Ms. Chalice",
		"DefeatXBossesAsChalice|5|3|6.6|0|Decadent|Defeat 10 bosses with Ms. Chalice",
		"ChaliceSuperWin|5|4|6.6|0|The Golden Touch|Defeat a boss with one of Ms. Chalice's Super Arts",
		"DefeatBossDLCWeapon|5|5|12.4|0|The Latest Sensation|Defeat a boss with one of Porkrind's new weapons",
		"DefeatAllKOG|5|6|8.4|0|Checkmate|Defeat all of the King of Games' Champions",
		"DefeatKOGGauntlet|5|7|3.4|0|A King's Admiration|Defeat the King's Gauntlet",
		"DefeatSaltbaker|5|8|8.4|0|Compliments to the Chef|Complete your quest on Inkwell Isle IV",
		"SRankAnyDLC|5|9|2.9|0|Cooked to Perfection|Get an S-Rank on a stage of Inkwell Isle IV",
		"DefeatBossNoMinions|5|10|3.3|0|The High Hat|Defeat a boss on Inkwell Isle IV without killing any of its minions",
		"HP9|5|11|4.5|0|Hearty|Have 9HP at one time",
		"DefeatDevilPhase2|5|12|7.4|0|A Horrible Night To Have a Curse|Survive the nightmare",
		"Paladin|5|13|4.3|0|Paladin|Obtain great power",
	];
	List<GamerFarm.Core.Achievement> cupGame = FromRows(cupRows);
	GamerFarm.Core.DlcAchievements.Map cupDlcMap = new() {
		App = 268910, Rule = GamerFarm.Core.DlcAchievements.RuleNow, BuiltAt = DateTime.UtcNow, Sure = [],
		Names = [.. cupRows.Select(static r => r.Split('|')[0].ToLowerInvariant())],
		Groups = [new() { App = 1117850, Ids = [1117850], Name = "Cuphead - The Delicious Last Course", Unsure = GamerFarm.Core.DlcAchievements.Doubt.NoFigures }]
	};
	GamerFarm.Core.DlcAchievements.View cupView = new() {
		Map = cupDlcMap, Licensed = [], Owned = GamerFarm.Core.DlcAchievements.Counted(cupDlcMap, new HashSet<uint>(), anyway: true), Trusted = true
	};
	HashSet<string> cupDlc = [.. cupGame.Where(static a => a.StatId == 5).Select(static a => a.Name)];
	HashSet<string> cupAddOn = cupView.AddOnSet(cupGame);
	Check("pacer base game: Cuphead's add-on is read off its layout - the 14 after the jump from stat 2 to 5, nothing of the base game's",
		(cupDlc.Count == 14) && cupAddOn.SetEquals(cupDlc.Select(static n => n.ToLowerInvariant()))
		&& (GamerFarm.Core.DlcAchievements.BaseBlock(cupGame).Count == 28),
		string.Join(",", cupAddOn.Order()));
	Check("pacer base game: a game with no jump is one block; one empty stat is no jump (Stardew Valley's 1 and 3)",
		(GamerFarm.Core.DlcAchievements.BaseBlock([.. Enumerable.Range(0, 70).Select(i => G($"A{i}", "x", 10) with { StatId = (uint) (1 + (i / 32)) })]).Count == 70)
		&& (GamerFarm.Core.DlcAchievements.BaseBlock([G("S1", "x", 10) with { StatId = 1 }, G("S3", "x", 10) with { StatId = 3 }]).Count == 2)
		&& (GamerFarm.Core.DlcAchievements.BaseBlock([G("S1", "x", 10) with { StatId = 1 }, G("S4", "x", 10) with { StatId = 4 }]).Count == 1));
	Check("pacer base game: an achievement named DLC is an add-on's even inside the first block; a fully mapped game is left to its map",
		GamerFarm.Core.DlcAchievements.AddOnParts(cupDlcMap, [G("WIN", "x", 10) with { StatId = 2 }, G("WinDLC", "x", 10) with { StatId = 2 }]).Keys.SequenceEqual(["windlc"])
		&& (GamerFarm.Core.DlcAchievements.AddOnParts(new GamerFarm.Core.DlcAchievements.Map { App = 413150, Names = ["s1", "s3"] },
			[G("S1", "x", 10) with { StatId = 1 }, G("S3", "x", 10) with { StatId = 9 }]).Count == 0));

	List<string> cupRobot = Earn(cupGame, cupView, skipMp: false);
	int cupFirstDlc = cupRobot.FindIndex(cupDlc.Contains);
	Check("pacer base game: every base-game one it earns comes before the first add-on one - then the add-on's, easiest first; the two named DLC never",
		(cupFirstDlc > 0) && cupRobot.Skip(cupFirstDlc).All(cupDlc.Contains) && (cupRobot.Count(cupDlc.Contains) >= 10)
		&& (cupRobot[cupFirstDlc] == "DefeatBossAsChalice") && !cupRobot.Contains("CompleteWorldDLC") && !cupRobot.Contains("SRankAnyDLC"),
		string.Join(" ", cupRobot));
	object cupHumanSort = SortIt(SetOf(268910, cupGame), cupView, skipMp: true);
	List<string> cupHuman = Earn(cupGame, cupView, skipMp: true);
	Check("pacer base game (human mode, the same as a robot): Cuphead's after-gap ones go last, not held; only the 4 named DLC are held; the 2 short parry counters aren't reachable",
		cupHuman.SequenceEqual(cupRobot) && (Part<int>(cupHumanSort, "HeldDlc") == 4) && (Part<int>(cupHumanSort, "Counters") == 2)
		&& (Part<int>(cupHumanSort, "Reachable") == 42 - 4 - 2) && (Part<HashSet<string>>(cupHumanSort, "Later").Count == 10)
		&& !Names(cupHumanSort, "Candidates").Contains("CompleteWorldDLC"),
		$"held {Part<int>(cupHumanSort, "HeldDlc")} later {Part<HashSet<string>>(cupHumanSort, "Later").Count} reach {Part<int>(cupHumanSort, "Reachable")} :: " + string.Join(" ", cupHuman));
	GamerFarm.Core.DlcAchievements.View cupOwned = new() {
		Map = cupDlcMap, Licensed = [1117850], Owned = GamerFarm.Core.DlcAchievements.Counted(cupDlcMap, new HashSet<uint> { 1117850 }, anyway: true), Trusted = true
	};
	Check("pacer base game (human mode): owning the add-on, its achievements are earned like any other",
		Earn(cupGame, cupOwned, skipMp: true).Any(cupDlc.Contains)
		&& (Part<int>(SortIt(SetOf(268910, cupGame), cupOwned, skipMp: true), "HeldDlc") == 0)
		&& (Part<HashSet<string>>(SortIt(SetOf(268910, cupGame), cupOwned, skipMp: true), "Later").Count == 0));
	GamerFarm.Core.DlcAchievements.View cupLeft = new() { Map = cupDlcMap, Licensed = [], Owned = [], Trusted = false };
	Check("pacer base game: a game left alone ('dlc leave') is held whole as before, not split by its layout",
		(Earn(cupGame, cupLeft, skipMp: false).Count == 0) && (Part<int>(SortIt(SetOf(268910, cupGame), cupLeft, skipMp: false), "HeldDlc") == 42));

	// Progress counters: Cuphead's "Complete 20 parries" and "Complete 100 parries" (20 and 100 on their progress bars).
	Check("pacer counters: never unlocked short of the count - neither parry one with the counter at 0",
		!cupRobot.Contains("ParryApprentice") && !cupRobot.Contains("ParryMaster"), string.Join(" ", cupRobot));
	List<string> cupParried = Earn(FromRows(cupRows, static n => n.StartsWith("Parry", StringComparison.Ordinal) ? 37 : 0), cupView, skipMp: true);
	Check("pacer counters: at 37 parries the 20 one is earned, the 100 one still waits for the real count",
		cupParried.Contains("ParryApprentice") && !cupParried.Contains("ParryMaster"), string.Join(" ", cupParried));
	Check("pacer counters: a bar of 0-1 is only done/not done; a count reached or passed is fine",
		!new GamerFarm.Core.Achievement { Name = "F", Display = "F", StatId = 1, Bit = 0, Unlocked = false, Protected = false, ProgressMax = 1 }.CounterShort
		&& new GamerFarm.Core.Achievement { Name = "C", Display = "C", StatId = 1, Bit = 0, Unlocked = false, Protected = false, ProgressMax = 100, ProgressNow = 99 }.CounterShort
		&& !new GamerFarm.Core.Achievement { Name = "C", Display = "C", StatId = 1, Bit = 0, Unlocked = false, Protected = false, ProgressMax = 100, ProgressNow = 140 }.CounterShort);

	// The schema's progress block, as Team Fortress 2's has it: max_val and the stat it reads, by name.
	MethodInfo progressOf = typeof(GamerFarm.Core.Achievements).GetMethod("ProgressOf", BindingFlags.Static | BindingFlags.NonPublic)!;
	SteamKit2.KeyValue Progress(string max, string stat) {
		SteamKit2.KeyValue p = new("progress");
		p.Children.Add(new SteamKit2.KeyValue("min_val", "0"));
		p.Children.Add(new SteamKit2.KeyValue("max_val", max));
		SteamKit2.KeyValue value = new("value");
		value.Children.Add(new SteamKit2.KeyValue("operation", "statvalue"));
		value.Children.Add(new SteamKit2.KeyValue("operand1", stat));
		p.Children.Add(value);
		return p;
	}
	Dictionary<string, (uint Id, bool Float)> statNames = new() { ["Sniper.accum.iHeadshots"] = (256, false), ["Distance"] = (300, true) };
	Dictionary<uint, uint> statNow = new() { [256] = 12, [300] = (uint) BitConverter.SingleToInt32Bits(2.5f) };
	(double, double) ProgressRead(SteamKit2.KeyValue p) => ((double, double)) progressOf.Invoke(null, [p, statNames, statNow])!;
	Check("pacer counters: the progress bar reads its stat by name - 12 of 25 headshots, a float stat as a float, an unknown stat as 0, none as none",
		(ProgressRead(Progress("25", "Sniper.accum.iHeadshots")) == (25, 12)) && (ProgressRead(Progress("5", "Distance")) == (5, 2.5))
		&& (ProgressRead(Progress("10", "Nowhere")) == (10, 0)) && (ProgressRead(new SteamKit2.KeyValue("progress")) == (0, 0)),
		$"{ProgressRead(Progress("25", "Sniper.accum.iHeadshots"))} {ProgressRead(Progress("5", "Distance"))}");

	// Call of Duty (1938090): Modern Warfare II in stat 1 (owned, exact), Modern Warfare III from stat 1's last five bits
	// into 68-69 (not owned, exact), Black Ops 6 and 7 from 69 on (no store page of their own - can't be placed).
	string[] codRows = [
		"acrappywaytodie|1|3|1.0|1|A Crappy Way to Die|Kill the enemy in the porta-potty.",
		"backpackguy|1|4|0.5|1|Backpack Guy|Kill gassed or blinded enemies using a Molotov, Semtex and Frag in 'Prison Break'.",
		"crocodile|1|5|0.9|1|Crocodile|Shoot three enemies while underwater in 'Wetwork'.",
		"daredevil|1|6|1.1|1|Daredevil|While affected by one Flashbang, kill two enemies in the Campaign or in Co-op.",
		"gentlemanthief|1|7|0.9|1|Gentleman Thief|Open three safes in the Campaign.",
		"ghostintraining|1|8|0.7|1|Ghost-in-Training|Reach the penthouse in 'El Sin Nombre' without killing anyone or triggering the alarm.",
		"mustbewind|1|9|0.6|1|Must be Wind|Rescue the hostages in 'Countdown' without the enemies firing their weapons.",
		"nessy|1|10|1.0|1|Nessie|Reach the barge without being seen in 'Wetwork'.",
		"nobodywasthere|1|11|3.3|1|Nobody was There|Never trigger the alarm in 'Recon by Fire'.",
		"noshootwounded|1|12|0.7|1|Gunless|Finish 'Alone' without firing a gun.",
		"notimetolose|1|13|0.5|1|No time to lose|Complete the CCTV sequence in four minutes.",
		"onehijack|1|14|0.9|1|Keeping this One|Reach Price using the first vehicle you hijack.",
		"practicemakesperfect|1|15|0.5|1|Practice makes Perfect|Shoot all the targets in the training area in 'Ghost Team'.",
		"spfinish|1|16|5.3|1|Time for Pints|Finish the Campaign on any difficulty.",
		"testdrive|1|17|0.6|1|Test Drive|Drive five vehicle types in 'Violence and Timing'.",
		"thefloorislava|1|18|0.6|1|Don’t touch the deck!|In 'Dark Water' advance 90 meters towards the front of the ship without touching the deck.",
		"vetfinish|1|19|0.8|1|Cutting heads off Snakes|Finish all Campaign missions on Veteran or Realism difficulty.",
		"wallofduty|1|20|1.5|1|Wall of Duty|Kill three Enemies with the Riot Shield in the Campaign or in Co-op.",
		"fullsse|1|21|0.5|1|Full SSE|Find 20 intel fragments in Co-op.",
		"noalarmbadsit|1|22|0.5|1|Going Dark|Complete 'Low Profile' without triggering any Alarms.",
		"onestarcp|1|23|3.9|1|Only the Beginning|Earn at least one Star in Co-op.",
		"threestarbadsit|1|24|1.3|1|Night Fight|Earn three Stars in 'Low Profile'.",
		"threestarobservatory|1|25|1.2|1|Kings of the Mountain|Earn three Stars in 'Defender: Mt. Zaya'.",
		"threestarvehesc|1|26|0.5|1|Hellride|Earn three Stars in 'Denied Area'.",
		"jup_sp_boundandmagged|1|27|0.3|12|No Such Thing as Too Many|Find and use all Armaments in Open Combat Missions",
		"jup_sp_timeforanewplan|1|28|1.4|1|Dialed In|Customize your loadout in every Open Combat Mission",
		"jup_sp_professionalhoarder|1|29|0.4|1|Gearhead|Collect all Weapons and Field Upgrades from Supply Boxes in Open Combat Missions",
		"jup_sp_partyfavors|1|30|1.6|5|Sample Platter|Use 5 different Armaments in Open Combat Missions",
		"jup_sp_engineeringdegree|1|31|0.4|5|I Call Shotgun!|Drive a vehicle with a Sentry Gun on the back and have it kill 5 enemies",
		"jup_sp_iliketopretendihaveaplan|68|0|0.7|60|Tag, You're it!|Use the Spotter Scope to tag 60 enemies or items in Open Combat Missions",
		"jup_sp_suit_up|68|1|0.4|1|Bulletproof|Find all Plate Carrier Upgrades in Open Combat Missions",
		"jup_sp_haveyoutriedturningitoff|68|2|0.4|1|Have You Tried Turning it Off and On?|Use a Shock Stick to disable an enemy Sentry Gun",
		"jup_sp_thatsonewaytodoit|68|3|0.3|1|That's One Way to Do It...|Destroy an airborne enemy helicopter with a Mortar Strike",
		"jup_sp_heycatch|68|4|0.4|1|Hey, Catch!|Throw and hit an enemy directly with a Flammable Cannister then blow them up with it",
		"jup_sp_frequentflier|68|5|0.7|1|Frequent Flyer|BASE jump and travel more than 150 m with your parachute",
		"jup_sp_driveby|68|6|0.3|10|High Wire Act|Kill 10 enemies while using a zipline",
		"jup_sp_whatthehellkindofnameis|68|7|1.9|1|Never Bury Your Enemies Alive|Complete the campaign",
		"jup_sp_141ready|68|8|0.4|1|141 Ready|Complete the campaign on Veteran",
		"jup_sp_deathpenalty|68|9|2.6|1|Death Row|Kill 12 enemies while descending in the panopticon in 'Operation 627'",
		"jup_sp_fightorflight|68|10|0.6|1|Floater|Parachute off a Gantry Crane onto the roof of the Harbormaster's Building in 'Precious Cargo'",
		"jup_sp_jackofallweapons|68|11|0.4|1|Helo Hat Trick|Destroy each objective helicopter in 'Reactor' with a different Armament",
		"jup_sp_cccollateral|68|12|0.3|1|2-fer|Using the EBR-14, kill 2 enemies with 1 bullet 5 times in 'Payload' without sounding the alarm",
		"jup_sp_oldhabitsdiehard|68|13|0.3|1|Back in the Field|Acquire the Major's keycard in 'Deep Cover' within 90 seconds without being detected",
		"jup_sp_shotblocked|68|14|0.3|1|Shot Blocked|Shoot the gun out of the air in 'Flashpoint' before a terrorist catches it",
		"jup_sp_enjoythelittlethings|68|15|0.3|1|Think She'll Notice?|Destroy all of the cars in the mansion garage in 'Oligarch'",
		"jup_sp_fullsweep|68|16|0.3|1|Elevator Out of Order|Reach the roof in 'Highrise' under 45 seconds",
		"jup_sp_hushhush|68|17|0.3|1|Snow Angel|Execute the forest sniper in 'Frozen Tundra' with a takedown",
		"jup_sp_hitchhiker|68|18|0.4|1|Hitchhiker|Defuse the bomb on the truck in 'Gora Dam' while it is in motion",
		"jup_sp_yourtaxdollarsatwork|68|19|1.0|1|Your tax dollars at work|Use a missile to take out a single enemy in 'Danger Close'",
		"jup_mp_thefirststep|68|20|9.6|1|The First Step|Reach Level 55",
		"jup_ob_andsoitbegins|68|21|4.7|1|And So It Begins|Successfully Exfil in MWZ",
		"jup_ob_writeoff|68|22|2.5|500|Write Off|Kill 500 Enemies using an Insured Weapon in MWZ",
		"jup_ob_perkaholic|68|23|1.5|1|Perkaholic|Have 9 perks active at the same time in MWZ",
		"jup_ob_gravestone|68|24|0.7|100|Gravestone|Kill 100 Zombies with a vehicle in a single deployment in MWZ",
		"jup_ob_backfromthedead|68|25|1.0|1|Back From The Dead|Reclaim your gear from a Tombstone in MWZ",
		"jup_ob_helpfulstranger|68|26|1.9|1|Helpful Stranger|Revive a player from a different Squad in MWZ",
		"jup_ob_youcanpetthedog|68|27|1.3|1|You Can Pet The Dog|Pet a Hellhound in MWZ",
		"jup_ob_hiredgun|68|28|2.7|20|Hired Gun|Complete 20 Contracts in MWZ",
		"jup_ob_seeingred|68|29|1.2|5|Seeing Red|Complete 5 Contracts in the High Threat Zone in a single deployment in MWZ",
		"jup_ob_theend|68|30|0.7|1|The End?|Complete Act III in MWZ",
		"jup_ob_slaughterhouse|68|31|0.5|50000|Slaughterhouse|Kill 50,000 total Enemies in MWZ",
		"jup_ob_conqueror|69|0|1.4|1|Conqueror|Defeat a Warlord in MWZ",
		"jup_ob_oneagainstall|69|1|0.2|1|One Against All|Kill Orcus while in a 6 person squad in MWZ",
		"t10_sp_complete_any|69|2|1.5|1|Case Closed|Complete the Campaign on any difficulty",
		"t10_sp_complete_veteran|69|3|0.3|1|Case in Point|Complete the Campaign on Veteran difficulty",
		"t10_sp_mission_intro|69|4|3.3|1|Unexpected Move|Complete Bishop Takes Rook in Campaign on any difficulty",
		"t10_sp_mission_contract|69|5|2.9|1|Talent Acquisition|Complete Blood Feud in Campaign on any difficulty",
		"t10_sp_mission_union|69|7|2.4|1|Breaking News|Complete Most Wanted in Campaign on any difficulty",
		"t10_sp_mission_sandbox|69|8|2.0|1|Bunker Busters|Complete Hunting Season and The Cradle in Campaign on any difficulty",
		"t10_sp_mission_redacted|69|9|1.7|1|Head Games|Complete Emergence in Campaign on any difficulty",
		"t10_sp_mission_heist|69|11|1.6|1|Jackpot|Complete High Rollers in Campaign on any difficulty",
		"t10_sp_mission_storm|69|12|1.6|1|Grounded|Complete Ground Control in Campaign on any difficulty",
		"t10_sp_mission_sabotage|69|14|1.6|1|Consolation Prize|Complete Under the Radar in Campaign on any difficulty",
		"t10_sp_mission_interrogation|69|15|1.5|1|Capitol Punishment|Complete Separation Anxiety in Campaign on any difficulty",
		"t10_sp_mission_safehouse|69|16|1.5|1|Buried at Sea|Complete Checkmate in Campaign on any difficulty",
		"t10_sp_contract_covert|69|17|0.5|1|Covert Agent|In Blood Feud, reach the Guild meeting without ever breaking stealth",
		"t10_sp_union_takedowns|69|18|0.8|1|Party's Over|In Most Wanted, perform 5 takedowns on guards in the gala without being spotted",
		"t10_sp_sandbox_full|69|19|0.9|1|Full Clear|In Hunting Season, complete every POI on the Tac Map",
		"t10_sp_sabotage_target|69|20|0.4|1|Skewer the Winged Beast|In Under the Radar, have the SAM target itself and the helicopter",
		"t10_sp_storm_crush|69|21|0.2|1|Bulldozed|In Ground Control, crush 25 enemies while driving the tank",
		"t10_sp_safehouse_apc|69|22|0.2|1|David vs Goliath|In Checkmate, destroy the APC using an RC-XD",
		"t10_sp_safehouse_purchase|69|24|0.2|1|Dipped in Gold|Purchase all Safehouse and Player Upgrades in Campaign",
		"t10_sp_safehouse_puzzles|69|25|1.2|1|The Puzzles, Mason|Complete all Safehouse Puzzles in Campaign",
		"t10_sp_remote_knife|69|26|0.2|1|Seek & Destroy|Get 2 Kills with a single remote controlled Throwing Knife from at least 50 meters away in Campaign",
		"t10_sp_adrenaline|69|27|0.5|1|Rapid Reflexes|Get 5 Headshot Kills during a single use of the Adrenaline Stim in Campaign",
		"t10_sp_takedowns|69|28|2.3|10|Close Combat Specialist|Perform 10 takedowns in Campaign",
		"t10_sp_killstreak|69|29|1.8|1|Destructive Wake|Get 5 or more Kills with a single Scorestreak in Campaign",
		"t10_global_return_king|69|30|5.7|1|Return of the King|Enter Prestige 1",
		"t10_global_showoff|97|0|6.8|1|Show Off|Earn a Mastery Badge for any weapon",
		"t10_global_camosforever|97|1|2.7|1|Camos Are Forever|Unlock any Diamond or Opal Camo",
		"t10_mp_palehorse|97|2|5.7|500|The Pale Horse Arrives|Get 500 Eliminations in Multiplayer",
		"t10_mp_podiumfinish|97|3|4.9|25|Podium Finish|Win 25 Multiplayer Matches",
		"t10_mp_rushhour|97|4|1.0|1|Rush Hour|Get a Double Kill with the RC-XD in Multiplayer",
		"t10_mp_redcarpet|97|5|5.1|3|Red Carpet|Get featured in the Best Play 3 times in Multiplayer",
		"t10_mp_doingyourpart|97|6|1.2|1|Doing Your Part|Complete the Training Course in Multiplayer",
		"t10_mp_betrayal|97|7|1.3|1|Betrayal|Kill an enemy from behind at close range while disguised by the Sleeper Agent",
		"t10_mp_heavyordinance|97|8|0.9|50|Heavy Ordinance Specialist|Destroy 50 Aerial Scorestreaks with Launchers in Multiplayer",
		"t10_mp_stylishkill|97|9|5.5|75|Stylish Kill|Get 75 Eliminations while having an active Combat Speciality Perk in Multiplayer",
		"t10_zm_complete_quartz_mq|97|10|1.5|1|No Mo' Modi|Get out of jail, but not for free",
		"t10_zm_culinary_delight|97|11|0.3|1|Culinary Delight|In Terminus, consume a fish cooked with a special ingredient",
		"t10_zm_treasure_hunter|97|12|0.5|1|Treasure Hunter|In Terminus, find the final Talisman",
		"t10_zm_complete_garnet_mq|97|13|2.6|1|Bye-Bye, Dark Aether|Help the lost scientist complete his experiment",
		"t10_zm_world_domination|97|14|0.5|1|World Domination|In Liberty Falls, tap into your Supervillain side",
		"t10_zm_deadwood|97|15|0.7|1|Deadwood|In Liberty Falls, achieve a sporting high score",
		"t10_zm_knowyourenemy|97|16|2.3|100|To Know Your Enemy...|Get 100 Kills while using Mutant Injections in Zombies",
		"t10_zm_cyberized|97|17|1.0|1|Cyberized|Research all Augments for 10 Items in Zombies",
		"t10_zm_annihilation|97|18|1.6|100|Annihilation|Get 100 Elite Zombie Eliminations in Zombies",
		"sat_global_newdynasty|97|19|3.0|1|New Dynasty|Enter Prestige in Black Ops 7",
		"sat_global_myrifle|97|20|0.6|1|This is My Rifle|Earn any Arclight, Moonstone, or Bloodstone Camo",
		"sat_global_masterofarms|97|21|2.2|1|Master of Arms|Enter Weapon Prestige with any Weapon",
		"sat_global_drippedout|97|22|0.6|1|Dripped Out|Earn Diamond Badges for any category of Mastery Badges",
		"sat_global_decoratedveteran|97|23|0.6|100|Decorated Veteran|Earn 100 unique Medals across Multiplayer or Zombies",
		"sat_mp_maximumoverdrive|97|24|0.5|1|Maximum Overdrive|Equip an Overclock on a Lethal, Tactical, Field Upgrade and 3 Scorestreaks at once",
		"sat_mp_frontlineoffensive|97|25|1.2|25|Frontline Offensive|Win 25 Multiplayer Matches",
		"sat_mp_destroyer|97|26|1.2|1000|Destroyer|Get 1000 Eliminations in Multiplayer",
		"sat_mp_glamorshot|97|27|1.2|3|Glamor Shot|Get featured in the Best Play 3 times",
		"sat_mp_takingnames|97|28|1.8|1|Taking Names|Complete all 6 Calling Card Challenges in any Multiplayer Category",
		"sat_mp_archenemy|97|29|1.8|10|Archenemy|Kill your Nemesis 10 times",
		"sat_mp_perfected|97|30|1.5|100|Perfected|Get 100 Eliminations while having an active Combat Hybrid Perk in Multiplayer",
		"sat_mp_callingforbackup|97|31|1.4|50|Calling For Backup|Call in 50 Scorestreaks in Multiplayer",
		"sat_mp_notinmyhouse|135|0|0.1|1|Not In My House|Destroy 5 items with the Hunter Bot in a single match",
		"sat_mp_legitimatestrategy|135|2|1.3|1|Legitimate Strategy|Get 3 Kills while defending an Objective Zone without leaving it",
		"sat_mp_readyforaction|135|3|0.2|1|Ready For Action|Complete the Black Ops 7 Training Course",
		"sat_mp_pathfinder|135|4|0.1|1|Pathfinder|Get a Direct Hit Kill from at least 30 meters away with the Needle Drone.",
		"sat_mp_farsight|135|5|0.4|1|Farsight|Get 3 Kills with a single use of the Gravemaker Scorestreak",
		"sat_mp_freshmoves|135|6|1.1|1|Fresh Moves|Get a Kill while airborne from a wallhop",
		"sat_zm_dusttodust|135|7|0.2|1|Dust To Dust|Complete the Main Quest in Ashes Of The Damned",
		"sat_zm_corpseaplenty|135|8|0.6|10000|Corpse Aplenty|Eliminate 10,000 Zombies",
		"sat_zm_survivalfittest|135|9|0.6|1|Survival Of The Fittest|Reach Round 30 on a Survival Map",
		"sat_zm_expertcurator|135|10|0.1|1|Expert Curator|Unlock 3 Relics in Ashes of the Damned",
		"sat_zm_hoarder|135|11|0.8|1|Hoarder|Complete all 6 Calling Card Challenges in any Zombies Category",
		"sat_zm_mixologist|135|12|0.1|4|Mixologist|Drink 4 different well prepared drinks",
		"sat_zm_chewonthis|135|13|0.1|15|Chew On This|Consume 15 GobbleGums in a single match",
		"sat_zm_intesitea|135|14|0.2|1|Builder's Brew|Kill an Elite Zombie with the final hit coming from a Wisp",
		"sat_zm_youlikeupgrades|135|15|0.4|1|I Heard You Like Upgrades|Fully upgrade Ol' Tessie",
		"sat_zm_goodsoldiers|135|16|0.1|1|Good Soldiers|Discover the secrets of a war hero",
		"sat_zm_poisonparadise|135|17|0.3|50|Poison Paradise|Get 50 Critical Kills on Zombies slowed by Toxic Growth",
		"sat_zm_yoursoulismine|135|18|0.1|50|Soul Stealer|Kill 50 Zombies with the Life Drain from a Disciple Injection",
		"sat_zm_scientificbreakthrough|135|19|0.2|1|Scientific Breakthrough|Equip 2 Minor Augments each on a Field Upgrade, Perk, and Ammo Mod",
		"sat_zm_enforcedfreedom|135|20|0.6|100|Enforced Freedom|Kill 100 Zombies with explosions from Fire Works",
		"sat_doa_reunited|135|21|0.1|1|Reunited with Fidolina|Defeat the Papaback and save your dear friend in Dead Ops Arcade",
		"sat_doa_foreverfated|135|22|0.1|1|Forever Fated|Find your destiny in the Room of Fate in Dead Ops Arcade",
		"sat_doa_fowlfivepiece|135|23|0.1|1|Fowl Five Piece|Get a Chain of 5 chickens strung together in Dead Ops Arcade",
		"sat_wc_completecampaign|135|24|0.4|1|Nightmares To Dreams|Complete the Black Ops 7 Co-Op Campaign",
		"sat_wc_turbocharged|135|25|0.3|1|Turbocharged|Upgrade an Operator to max Combat Rating Co-Op Campaign",
		"sat_wc_loremaster|135|26|0.1|31|Loremaster|Collect all Intel in Co-Op Campaign",
		"sat_wc_purveyoroffinegoods|135|27|0.2|250|Purveyor Of Fine Goods|Get 250 Kills with Exotic Weapons in Co-Op Campaign",
		"sat_wc_mission1|135|28|0.7|1|A Familiar Face|Complete Exposure in Co-Op Campaign",
		"sat_wc_mission2and3|135|29|0.5|1|Heart of Darkness|Complete Inside and Distortion in Co-Op Campaign",
		"sat_wc_mission4and5|135|30|0.4|1|We Didn't Need a Bigger Boat|Complete Escalation and Disruption in Co-Op Campaign",
		"sat_wc_mission6and7|135|31|0.4|1|The Bigger They Are…|Complete Collapse and Fracture in Co-Op Campaign",
		"sat_wc_mission8and9|172|0|0.4|1|Prison Break|Complete Quarantine and Suppression in Co-Op Campaign",
		"sat_wc_mission10and11|172|1|0.4|1|Under Pressure|Complete Breakpoint and Containment in Co-Op Campaign",
		"sat_wc_dontdieonme|172|2|0.7|1|Don't You Die On Me|Revive a teammate in Co-Op Campaign",
		"sat_wc_glide800m|172|3|0.5|1|I Believe I Can Glide|Glide 800m continuously with the wingsuit in Co-Op Campaign",
		"sat_wc_capricorn_stealth|172|4|0.1|1|Spectral|Successfully Sneak Across the Yacht's Deck in Disruption",
		"sat_wc_complete10assignments|172|5|0.2|10|Checking Boxes|Complete 10 Assignments in Zone IV in Co-Op Campaign",
	];
	List<GamerFarm.Core.Achievement> codGame = FromRows(codRows);
	HashSet<string> codMw2 = [.. codGame.Where(static a => (a.StatId == 1) && !a.Name.StartsWith("jup_", StringComparison.Ordinal)).Select(static a => a.Name)];
	HashSet<string> codMw3 = [.. codGame.Where(static a => a.Name.StartsWith("jup_", StringComparison.Ordinal)).Select(static a => a.Name)];
	Dictionary<string, List<uint>> codOwners = [];
	foreach (string n in codMw2) { codOwners[n.ToLowerInvariant()] = [1962660u]; }
	foreach (string n in codMw3) { codOwners[n.ToLowerInvariant()] = [2519060u]; }
	GamerFarm.Core.DlcAchievements.Map codRealMap = new() {
		App = 1938090, Rule = GamerFarm.Core.DlcAchievements.RuleNow, BuiltAt = DateTime.UtcNow,
		Names = [.. codGame.Select(static a => a.Name.ToLowerInvariant())], Owners = codOwners,
		Sure = codOwners.ToDictionary(static kv => kv.Key, static kv => kv.Value.ToList()),
		Groups = [
			new() { App = 1962660, Ids = [1962660, 3595230], Name = "Modern Warfare II", Total = 24, Located = 24, Exact = true },
			new() { App = 2519060, Ids = [2519060, 3595270], Name = "Modern Warfare III", Total = 39, Located = 39, Exact = true },
			new() { App = 2933620, Ids = [2933620], Name = "", Unsure = GamerFarm.Core.DlcAchievements.Doubt.BasePage },
			new() { App = 3606480, Ids = [3606480], Name = "Call of Duty: Black Ops 7", Unsure = GamerFarm.Core.DlcAchievements.Doubt.Delisted }]
	};
	HashSet<uint> codLicensed = [1962660];
	GamerFarm.Core.DlcAchievements.View codView = new() {
		Map = codRealMap, Licensed = codLicensed, Owned = GamerFarm.Core.DlcAchievements.Counted(codRealMap, codLicensed, anyway: true), Trusted = true
	};
	object codHuman = SortIt(SetOf(1938090, codGame), codView, skipMp: true);
	Check("pacer Call of Duty (human mode): III's 39 held exactly, nothing else held - Black Ops 6/7's are candidates, after Modern Warfare II's",
		(codMw2.Count == 24) && (codMw3.Count == 39) && (Part<int>(codHuman, "HeldDlc") == 39)
		&& Names(codHuman, "Candidates").Any(n => !codMw2.Contains(n)) && Names(codHuman, "Candidates").All(n => !codMw3.Contains(n))
		&& (Part<int>(codHuman, "Reachable") == 157 - 39 - Part<int>(codHuman, "Multiplayer") - Part<int>(codHuman, "Counters")),
		$"held {Part<int>(codHuman, "HeldDlc")} mp {Part<int>(codHuman, "Multiplayer")} counters {Part<int>(codHuman, "Counters")} reach {Part<int>(codHuman, "Reachable")}");
	Check("pacer Call of Duty (human mode): Modern Warfare II's co-op-only ones are skipped, the campaign-or-co-op ones aren't",
		!Names(codHuman, "Candidates").Contains("fullsse") && !Names(codHuman, "Candidates").Contains("onestarcp")
		&& Names(codHuman, "Candidates").Contains("daredevil") && Names(codHuman, "Candidates").Contains("wallofduty"));
	object codRobot = SortIt(SetOf(1938090, codGame), codView, skipMp: false);
	List<string> codRobotOrder = Earn(codGame, codView, skipMp: false);
	int codFirstLater = codRobotOrder.FindIndex(n => !codMw2.Contains(n));
	Check("pacer Call of Duty (robot): III never; Black Ops 6/7's earned, but only once no Modern Warfare II one is eligible",
		!codRobotOrder.Any(codMw3.Contains) && (Part<HashSet<string>>(codRobot, "Later").Count == codGame.Count(a => !codMw2.Contains(a.Name) && !codMw3.Contains(a.Name) && !a.CounterShort))
		&& (Part<int>(codRobot, "Reachable") == 157 - 39 - Part<int>(codRobot, "Counters"))
		&& (codFirstLater > 0) && codRobotOrder.Skip(codFirstLater).All(n => !codMw2.Contains(n)),
		$"{codFirstLater} later {Part<HashSet<string>>(codRobot, "Later").Count} reach {Part<int>(codRobot, "Reachable")} :: " + string.Join(" ", codRobotOrder));
	object codRobotSkip = SortIt(SetOf(1938090, codGame), codView, skipMp: true);
	List<string> codRobotSkipNames = Names(codRobotSkip, "Candidates");
	Check("pacer multiplayer: Call of Duty's t10_mp_*, t10_zm_*, sat_mp_*, sat_zm_*, Co-Op Campaign and prestige are skipped, its campaign isn't",
		!codRobotSkipNames.Any(static n => n.StartsWith("t10_mp_", StringComparison.Ordinal) || n.StartsWith("t10_zm_", StringComparison.Ordinal)
			|| n.StartsWith("sat_mp_", StringComparison.Ordinal) || n.StartsWith("sat_zm_", StringComparison.Ordinal))
		&& !codRobotSkipNames.Contains("sat_wc_completecampaign") && !codRobotSkipNames.Contains("sat_wc_loremaster")
		&& !codRobotSkipNames.Contains("t10_global_return_king") && !codRobotSkipNames.Contains("sat_global_newdynasty")
		&& codRobotSkipNames.Contains("t10_sp_complete_any") && codRobotSkipNames.Contains("t10_sp_mission_contract")
		&& (Part<int>(codRobotSkip, "Reachable") == 157 - 39 - Part<int>(codRobotSkip, "Multiplayer") - Part<int>(codRobotSkip, "Counters")),
		$"{Part<int>(codRobotSkip, "Multiplayer")} skipped; kept: " + string.Join(" ", codRobotSkipNames.Where(static n => !n.StartsWith("t10_sp", StringComparison.Ordinal))));

	bool Mp(string name, string display, string desc, bool game = false) => (bool) isMultiplayer.Invoke(null, [G(name, desc, 10) with { Display = display }, game])!;
	Check("pacer multiplayer: by API name (jup_mp_, mp_, zm_) and by words; Portal 2's co-op course yes, its story no; Team Fortress 2's class ones no, its five-friends one yes",
		Mp("jup_mp_win25", "x", "Win 25 matches") && Mp("MP_FIRST_WIN", "x", "Win") && Mp("zm_round_10", "x", "Reach round 10")
		&& Mp("ACH.TEAM_BUILDING", "Team Building", "Complete all test chambers in the Team Building co-op course")
		&& !Mp("ACH.WAKE_UP", "You Monster", "Reunite with GLaDOS")
		&& !Mp("TF_SCOUT_DOUBLE_JUMPS", "Batter Up", "Perform 1000 double jumps.")
		&& !Mp("TF_GET_HEADSHOTS", "Be Polite", "Kill 25 enemies with headshots.")
		&& Mp("TF_PLAY_GAME_FRIENDSONLY", "With Friends Like these...", "Play in a game with five or more players from your Friends list.")
		&& Mp("ACHIEVEMENT_WIN_MULTIPLAYER", "Last Man Standing", "Win any Multiplayer Match.")
		&& !Mp("daredevil", "Daredevil", "While affected by one Flashbang, kill two enemies in the Campaign or in Co-op.")
		&& !Mp("t10_global_return_king", "Return of the King", "Enter Prestige 1") && Mp("t10_global_return_king", "Return of the King", "Enter Prestige 1", game: true)
		&& !Mp("p_story", "Again", "Enter Prestige in the campaign", game: true)
		&& !Mp("PlantsKill", "Lawn", "Kill 100 zombies"));

	// Steam's figures: a game with none at all isn't unlocked on a guess; one new achievement without one goes last.
	Check("pacer rarity: no figure passes only when anything is open (never under half an hour in), and goes after every one that has a figure",
		(bool) rarityAllows.Invoke(null, [G("N", "x", 1) with { GlobalPercent = null }, 40])! && !(bool) rarityAllows.Invoke(null, [G("N", "x", 1) with { GlobalPercent = null }, 101])!
		&& (Pick([G("NEW", "x", 1) with { GlobalPercent = null }, G("OLD", "x", 2)], static _ => false, false).Name == "OLD")
		&& pacerSrc.Contains("if (!set.All.Any(static a => a.GlobalPercent != null)) {\n\t\t\tlock (_gate) {\n\t\t\t\tg.Last = Outcome.NoRarity;", StringComparison.Ordinal));

	// "For having the others": God of War's Father and Son, Ghost of Tsushima's Living Legend.
	bool Ordered(GamerFarm.Core.Achievement a, List<GamerFarm.Core.Achievement> all) =>
		(bool) inOrder.Invoke(null, [a, all, all, all.Count(static x => x.Unlocked), 500.0, null])!;
	GamerFarm.Core.Achievement fatherAndSon = G("ACHIEVEMENT_ALL", "Obtain all other achievements", 6.6) with { Display = "Father and Son" };
	List<GamerFarm.Core.Achievement> gow = [fatherAndSon, G("ACHIEVEMENT_1", "Defend your home from The Stranger", 87), G("ACHIEVEMENT_24", "Collect all of the Artifacts", 8.2)];
	List<GamerFarm.Core.Achievement> gowDone = [fatherAndSon, .. gow.Skip(1).Select(static a => a with { Unlocked = true })];
	GamerFarm.Core.Achievement livingLegend = G("livinglegend", "Obtain all base game achievements.", 4.4) with { Display = "Living Legend" };
	GamerFarm.Core.Achievement ikiEnd = G("_autoGenTrophy_0063", "Liberate Iki Island by defeating the Eagle", 21.8);
	ikiEnd.AddOnPart = "?";
	List<GamerFarm.Core.Achievement> got = [livingLegend, G("_autoGenTrophy_0001", "Recover the katana of clan Sakai.", 92.9) with { Unlocked = true }, ikiEnd];
	List<GamerFarm.Core.Achievement> gotBaseLeft = [livingLegend, G("_autoGenTrophy_0001", "Recover the katana of clan Sakai.", 92.9), ikiEnd];
	Check("pacer metas: 'obtain all other achievements' waits for every other one; 'all base game achievements' for every base-game one, not the add-on's",
		!Ordered(fatherAndSon, gow) && Ordered(fatherAndSon, gowDone) && Ordered(livingLegend, got) && !Ordered(livingLegend, gotBaseLeft));
	Check("pacer metas: 'all I got was this lousy achievement' and 'Completionist: all Pirate's Booty side missions' are no such thing; a Platinum for all trophies is",
		Ordered(G("achievement_galatron", "I won the Galatron and all I got was this lousy achievement", 1.1), [G("achievement_galatron", "I won the Galatron and all I got was this lousy achievement", 1.1), G("OTHER", "x", 50)])
		&& Ordered(G("Achievement_53", "Completed all Pirate's Booty side missions.", 2.6) with { Display = "Completionist" }, [G("Achievement_53", "Completed all Pirate's Booty side missions.", 2.6), G("OTHER", "x", 50)])
		&& !Ordered(G("PLAT", "Obtain every trophy", 2) with { Display = "Platinum" }, [G("PLAT", "Obtain every trophy", 2), G("OTHER", "x", 50)]));

	// The wobble: only between two nearly as common, and never onto something with a place of its own.
	Check("pacer wobble: to the second only when it's nearly as common (39% after 40%), never 30% after 40%",
		(Pick([G("A", "Find a hat", 40), G("B", "Pet the dog", 39)], static _ => false, true).Name == "B")
		&& (Pick([G("A", "Find a hat", 40), G("B", "Pet the dog", 30)], static _ => false, true).Name == "A"));
	Check("pacer wobble: never onto an ending, a story step, a New Game+ one or a ladder's rung",
		(Pick([G("A", "Find a hat", 40), G("E", "Finish the game", 39)], static _ => false, true).Name == "A")
		&& (Pick([G("A", "Find a hat", 40), G("C", "Complete Chapter 3", 39)], static _ => false, true).Name == "A")
		&& (Pick([G("A", "Find a hat", 40), G("N", "Buy something in New Game+", 39)], static _ => false, true).Name == "A")
		&& (Pick([G("A", "Find a hat", 40), G("K", "Kill 10 enemies", 39)], static _ => false, true).Name == "A"));

	// New Game+: after the game's endings.
	GamerFarm.Core.Achievement grandOpening = G("_autoGenTrophy_0058", "Purchase something from Baku the Voiceless in New Game+.", 35.7);
	GamerFarm.Core.Achievement storyEnd = G("END", "Complete the story", 37.4);
	GamerFarm.Core.Achievement cupNormal = G("GoodEnding", "Complete the game on Normal", 17.6);
	GamerFarm.Core.Achievement cupExpert = G("NewGamePlus", "Complete the game on Expert", 3.6);
	Check("pacer New Game+: waits for every locked ending of the game (Ghost of Tsushima's, Cuphead's NewGamePlus), not after it",
		!Ordered(grandOpening, [grandOpening, storyEnd]) && Ordered(grandOpening, [grandOpening, storyEnd with { Unlocked = true }])
		&& !Ordered(cupExpert, [cupExpert, cupNormal]) && Ordered(cupExpert, [cupExpert, cupNormal with { Unlocked = true }]));

	// Difficulties: the wording made plain, and only an easier one at least about as common comes first.
	GamerFarm.Core.Achievement normal = G("NORMAL", "Complete the game on Normal", 20);
	GamerFarm.Core.Achievement hard = G("HARD", "Finish the campaign on Hard difficulty", 10);
	Check("pacer difficulty: 'Finish the campaign on Hard difficulty' waits for 'Complete the game on Normal' - the same thing, worded differently",
		!Ordered(hard, [hard, normal]) && Ordered(hard, [hard, normal with { Unlocked = true }]));
	GamerFarm.Core.Achievement easyRare = G("EASY", "Complete the game on Easy", 3);
	GamerFarm.Core.Achievement easyCommon = G("EASY", "Complete the game on Easy", 25);
	Check("pacer difficulty: Normal never waits for an Easy rarer than itself (3% vs 20%) - it does for one about as common",
		Ordered(normal, [normal, easyRare]) && !Ordered(normal, [normal, easyCommon]));

	// Add-on endings: the DLC map says which are an add-on's, not only the words DLC and expansion.
	GamerFarm.Core.Achievement baseFinish = G("FINISH", "Finish the game", 40);
	GamerFarm.Core.Achievement addOnStep = G("TEMPLE", "Complete the Lost Temple", 50);
	addOnStep.AddOnPart = "?";
	GamerFarm.Core.Achievement addOnEnd = G("DefeatSaltbaker", "Complete your quest on Inkwell Isle IV", 30);
	addOnEnd.AddOnPart = "?";
	Check("pacer add-on endings: an add-on's named step never holds the base game's ending; the add-on's ending waits for the base game's",
		Ordered(baseFinish, [baseFinish, addOnStep]) && !Ordered(addOnEnd, [addOnEnd, baseFinish]) && Ordered(addOnEnd, [addOnEnd, baseFinish with { Unlocked = true }]));

	// Steam's own: every permission bit, and one Steam refused is left alone for a week.
	Check("pacer server-only: any permission bit is Steam's own, and a refused write is remembered, saved and skipped",
		achSrc.Contains("bool locked = (bitNode[\"permission\"].AsInteger() & 3) != 0;", StringComparison.Ordinal)
		&& pacerSrc.Contains("g.Refused[name] = at;", StringComparison.Ordinal)
		&& pacerSrc.Contains("Refused = s.Refused ?? []", StringComparison.Ordinal)
		&& !Names(SortIt(SetOf(268910, cupGame), cupView, skipMp: true, new HashSet<string>(["DefeatBoss"], StringComparer.Ordinal)), "Candidates").Contains("DefeatBoss")
		&& (Part<int>(SortIt(SetOf(268910, cupGame), cupView, skipMp: true, new HashSet<string>(["DefeatBoss"], StringComparer.Ordinal)), "Refused") == 1));

	// Tiny games: the ceiling holds, rounded.
	Check("pacer ceiling: a 1-3 achievement game stops at the ceiling as it rounds - 3 at 90% is 3, 3 at 50% is 2, 1 at 40% is 0; Portal's 15 at 90% still 13",
		(Ceiling(3, 90, 3) == 3) && (Ceiling(3, 50, 3) == 2) && (Ceiling(1, 40, 3) == 0) && (Ceiling(2, 90, 3) == 2) && (Ceiling(15, 90, 5) == 13) && (Ceiling(15, 20, 5) == 3),
		$"{Ceiling(3, 90, 3)} {Ceiling(3, 50, 3)} {Ceiling(1, 40, 3)} {Ceiling(15, 20, 5)}");

	// The setting: on for human mode, off for a robot, follows the mode until chosen.
	GamerFarm.Config.BotConfig robotCfg = new();
	GamerFarm.Config.BotConfig humanCfg = new() { LegitMode = true };
	GamerFarm.Config.BotConfig chosenCfg = new() { LegitMode = true, AchievementSkipMultiplayer = false };
	GamerFarm.Config.BotConfig flipped = new() { LegitMode = true };
	flipped.AchievementSkipMultiplayer = false;
	flipped.LegitMode = false;
	GamerFarm.Config.Settings.ApplyLegitMode(flipped, wasLegit: true);
	GamerFarm.Config.BotConfig flippedOn = new();
	flippedOn.AchievementSkipMultiplayer = false;
	flippedOn.LegitMode = true;
	GamerFarm.Config.Settings.ApplyLegitMode(flippedOn, wasLegit: false);
	GamerFarm.Config.BotConfig fromFile = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>("{\"LegitMode\":true}")!;
	GamerFarm.Config.SettingDef? skipDef = GamerFarm.Config.Settings.FindBot("AchievementSkipMultiplayer");
	Check("pacer multiplayer setting: on for human mode, off for a robot, kept when chosen, set to match when human mode is switched, under Achievements",
		!robotCfg.AchievementSkipMultiplayer && humanCfg.AchievementSkipMultiplayer && !chosenCfg.AchievementSkipMultiplayer
		&& !flipped.AchievementSkipMultiplayer && flippedOn.AchievementSkipMultiplayer && fromFile.AchievementSkipMultiplayer
		&& (skipDef is { Section: GamerFarm.Config.Settings.SecAchievements, Kind: GamerFarm.Config.SettingKind.Bool, Advanced: true, ShowWhen: "UnlockAchievements=true" }));

	// ── certain holds only: the layout orders, it never holds ──────────────────────────────────────────────────────────
	// PAYDAY 2's shape: the base game in stats 1-2, free updates of the base game after a gap (6, then 12), a heist DLC
	// with no achievement figures (can't be placed), a skin pack and a soundtrack. An account owning no DLC.
	List<GamerFarm.Core.DlcAchievements.Page> paydayPages = [
		new(1001, 1001, "PAYDAY 2: The Bomb Heists", 0, [], Type: "dlc"),
		new(1002, 1002, "PAYDAY 2: Weapon Skin Pack", 0, [], Type: "dlc"),
		new(1003, 1003, "PAYDAY 2 - Original Soundtrack", 0, [], Type: "music")
	];
	List<GamerFarm.Core.Achievement> payday = [
		.. Enumerable.Range(0, 40).Select(i => G($"base_{i}", $"Complete heist {i} on Normal.", 50 - i) with { StatId = (uint) (1 + (i / 32)) }),
		.. Enumerable.Range(0, 10).Select(i => G($"upd_a_{i}", $"Steal {i} paintings from the gallery.", 60 - i) with { StatId = 6 }),
		.. Enumerable.Range(0, 10).Select(i => G($"upd_b_{i}", $"Find {i} gnomes in the bank.", 55 - i) with { StatId = 12 })
	];
	GamerFarm.Core.DlcAchievements.Map PaydayMap(IEnumerable<GamerFarm.Core.DlcAchievements.Page> pages) => GamerFarm.Core.DlcAchievements.Assemble(218620, "PAYDAY 2",
		[.. payday.Select(static a => new GamerFarm.Core.DlcAchievements.Entry(a.Name, a.Display, a.Description, false))],
		GamerFarm.Core.DlcAchievements.Merge(218620, pages, "PAYDAY 2"), pages.Count(), pages.Count(), DateTime.UtcNow);
	GamerFarm.Core.DlcAchievements.View Anyway(GamerFarm.Core.DlcAchievements.Map m, params uint[] licensed) =>
		new() { Map = m, Licensed = [.. licensed], Owned = GamerFarm.Core.DlcAchievements.Counted(m, new HashSet<uint>(licensed), anyway: true), Trusted = true };
	GamerFarm.Core.DlcAchievements.Map paydayMap = PaydayMap(paydayPages);
	object paydaySort = SortIt(SetOf(218620, payday), Anyway(paydayMap), skipMp: true);
	List<string> paydayOrder = Earn(payday, Anyway(paydayMap), skipMp: true);
	int paydayLastBase = paydayOrder.FindLastIndex(static n => n.StartsWith("base_", StringComparison.Ordinal));
	int paydayFirstUpd = paydayOrder.FindIndex(static n => n.StartsWith("upd_", StringComparison.Ordinal));
	Check("certain holds (PAYDAY 2 shape): free updates after gaps + a heist DLC Steam doesn't place + cosmetics - nothing held, all 60 reachable",
		(paydayMap.Groups.Count == 1) && (Part<int>(paydaySort, "HeldDlc") == 0) && (Part<int>(paydaySort, "Reachable") == 60)
		&& (Names(paydaySort, "Candidates").Count == 60),
		$"groups {paydayMap.Groups.Count} held {Part<int>(paydaySort, "HeldDlc")} reach {Part<int>(paydaySort, "Reachable")}");
	Check("certain holds (PAYDAY 2 shape): the 20 after the gaps go last, though more common - every base one first, then easiest first",
		(Part<HashSet<string>>(paydaySort, "Later").Count == 20) && (paydayOrder.Count == 60) && (paydayLastBase < paydayFirstUpd)
		&& (paydayOrder[paydayFirstUpd] == "upd_a_0") && (paydayOrder[0] == "base_0"),
		string.Join(" ", paydayOrder.Take(3)) + " ... " + string.Join(" ", paydayOrder.Skip(38).Take(4)));
	GamerFarm.Core.DlcAchievements.Map paydayCosmetic = PaydayMap(paydayPages.Skip(1));
	object paydayCosmeticSort = SortIt(SetOf(218620, payday), Anyway(paydayCosmetic), skipMp: true);
	Check("certain holds (PAYDAY 2 shape, only cosmetic DLC): nothing held, nothing put last - plain most-players-first",
		(paydayCosmetic.Groups.Count == 0) && (Part<int>(paydayCosmeticSort, "HeldDlc") == 0) && (Part<HashSet<string>>(paydayCosmeticSort, "Later").Count == 0)
		&& (Earn(payday, Anyway(paydayCosmetic), skipMp: true)[0] == "upd_a_0"));

	// The three certain holds, one by one.
	GamerFarm.Core.Achievement cupNamedDlc = cupGame.First(static a => a.Name == "CompleteWorldDLC");
	GamerFarm.Core.Achievement cupAfterGap = cupGame.First(static a => a.Name == "DefeatBossAsChalice");
	GamerFarm.Core.DlcAchievements.Map cupCosmeticOnly = new() {
		App = 268910, Rule = GamerFarm.Core.DlcAchievements.RuleNow, BuiltAt = DateTime.UtcNow, Sure = [], Names = cupDlcMap.Names, Groups = []
	};
	Check("certain holds: 'DLC' in the API name is held while any add-on that isn't only looks is missing - not when owned, not with only cosmetics missing",
		(cupView.Of(cupNamedDlc) == NotOwned) && cupView.HeldForName(cupNamedDlc) && (cupView.Missing(cupNamedDlc).Count == 1)
		&& (cupOwned.Of(cupNamedDlc) == None) && (Anyway(cupCosmeticOnly).Of(cupNamedDlc) == None)
		&& (cupView.Of(cupAfterGap) == None) && cupView.AddOnLikely(cupAfterGap, cupView.AddOnSet(cupGame)));
	Check("certain holds: an exact block of a DLC it doesn't own, and a DLC named in the text, stay held (Call of Duty)",
		(mw2Anyway.Of(Ach("ACH_30")) == NotOwned) && (mw2Anyway.Of(Ach("ACH_100")) == NotOwned) && (mw2Anyway.Of(Ach("ACH_120")) == None));
	Check("certain holds: a map's hold key sees the 'DLC'-named hold, so buying the add-on lets a game held only for it go",
		GamerFarm.Core.DlcAchievements.HoldKey(cupDlcMap, cupView.Owned, cupView.ByLicence) != GamerFarm.Core.DlcAchievements.HoldKey(cupDlcMap, cupOwned.Owned, cupOwned.ByLicence));
	Check("certain holds: the same on human and robot accounts - Sort has no human-mode rule any more, and nothing is said about it",
		(sortGame.GetParameters().Length == 4) && !pacerSrc.Contains("HeldLikely", StringComparison.Ordinal) && !pacerSrc.Contains("left alone (human mode)", StringComparison.Ordinal)
		&& !commandsSrc.Contains("left alone (human mode)", StringComparison.Ordinal) && !commandsSrc.Contains("it's a human-mode account", StringComparison.Ordinal) && !Src("wwwroot/app.js").Contains("live.Likely", StringComparison.Ordinal)
		&& unlockSrc.Contains("Sort(set, dlc, bot.Cfg.AchievementSkipMultiplayer, new HashSet<string>())", StringComparison.Ordinal));

	// ── counters: short of the count isn't reachable, and a stall ends ─────────────────────────────────────────────────
	List<GamerFarm.Core.Achievement> parries = [
		G("WIN", "Win", 80) with { Unlocked = true },
		G("P20", "Complete 20 parries", 70) with { ProgressMax = 20, ProgressNow = 5 },
		G("P100", "Complete 100 parries", 50) with { ProgressMax = 100, ProgressNow = 5 }
	];
	GamerFarm.Core.DlcAchievements.View noDlcView = new() { Map = new GamerFarm.Core.DlcAchievements.Map { App = 5, Rule = GamerFarm.Core.DlcAchievements.RuleNow, BuiltAt = DateTime.UtcNow, Names = ["win", "p20", "p100", "rare", "all", "held", "ok"] }, Trusted = true };
	object parrySort = SortIt(SetOf(5, parries), noDlcView, skipMp: false);
	Check("pacer counters: short of the count - not a candidate, not reachable (3 in the game, 1 reachable)",
		(Part<int>(parrySort, "Counters") == 2) && (Part<int>(parrySort, "Reachable") == 1) && (Names(parrySort, "Candidates").Count == 0)
		&& (Ceiling(Part<int>(parrySort, "Reachable"), 90, 3) == 1));
	MethodInfo canEverOpen = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("CanEverOpen", SP)!;
	bool CanOpen(List<GamerFarm.Core.Achievement> all) {
		object sorted = SortIt(SetOf(5, all), noDlcView, skipMp: false);
		return (bool) canEverOpen.Invoke(null, [sorted, all, all.Count(static a => a.Unlocked), 1, null])!;
	}
	Check("pacer stall: nothing could ever open - too rare for this account ever (0.4%), or 'all other achievements' waiting on one short of its counter",
		!CanOpen([G("WIN", "Win", 80) with { Unlocked = true }, G("RARE", "Beat it blindfolded", 0.4)])
		&& !CanOpen([G("ALL", "Obtain all other achievements", 5), G("P100", "Complete 100 parries", 50) with { ProgressMax = 100, ProgressNow = 5 }])
		&& CanOpen([G("OK", "Beat it", 2), G("RARE", "Beat it blindfolded", 0.4)]));
	MethodInfo ownerPlayed = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("OwnerPlayed", SP, [typeof(long), typeof(long), typeof(long), typeof(long)])!;
	bool Played(long steamNow, long steamThen, long oursThen, long oursNow) => (bool) ownerPlayed.Invoke(null, [steamNow, steamThen, oursThen, oursNow])!;
	Check("pacer stall: the owner playing it ends the stop - Steam's minutes up 30 more than this app played; this app's own play doesn't",
		Played(1000, 900, 50, 120) && !Played(1000, 900, 50, 140) && !Played(1000, 900, 50, 150) && !Played(1000, 1000, 0, 0) && !Played(5000, -1, 0, 0));
	Check("pacer stall: counters first, done for 3-5 days or until the owner plays; capped on counters and nothing-could-open ends too; the hunt sees it",
		pacerSrc.Contains("bool countersOnly = (already < total) && (sorted.Counters > 0);", StringComparison.Ordinal)
		&& pacerSrc.Contains("StopUntil(app, g, countersOnly ? RecheckSoon()", StringComparison.Ordinal)
		&& pacerSrc.Contains("StopUntil(app, g, sorted.Counters > 0 ? RecheckSoon() : DateTime.MinValue);", StringComparison.Ordinal)
		&& pacerSrc.Contains("g.Last = canOpen ? Outcome.NeedsHours : sorted.Counters > 0 ? Outcome.CountersOnly : Outcome.NothingOpen;", StringComparison.Ordinal)
		&& pacerSrc.Contains("or Outcome.Capped or Outcome.SteamOnly) && StopOver(g, DateTime.UtcNow) ? Outcome.Unknown", StringComparison.Ordinal)
		&& pacerSrc.Contains("or Outcome.CountersOnly or Outcome.NothingOpen);", StringComparison.Ordinal)
		&& pacerSrc.Contains("private DateTime RecheckSoon() => DateTime.UtcNow.AddHours(_rng.Next(72, 121));", StringComparison.Ordinal)
		&& pacerSrc.Contains("if ((g.Last == Outcome.CountersOnly) && (g.RecheckAt == DateTime.MinValue)) {", StringComparison.Ordinal)
		&& Src("wwwroot/app.js").Contains("case 'NothingOpen':", StringComparison.Ordinal));

	// ── metas: never with the others still locked ─────────────────────────────────────────────────────────────────────
	MethodInfo withoutMetas = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("WithoutWaitingMetas", SP)!;
	(List<GamerFarm.Core.Achievement> Go, int Waiting) Metas(List<GamerFarm.Core.Achievement> all, List<GamerFarm.Core.Achievement> going) {
		object r = withoutMetas.Invoke(null, [all, going])!;
		return ((List<GamerFarm.Core.Achievement>) r.GetType().GetField("Item1")!.GetValue(r)!, (int) r.GetType().GetField("Item2")!.GetValue(r)!);
	}
	GamerFarm.Core.Achievement metaAll = G("ALL", "Obtain all other achievements", 5);
	GamerFarm.Core.Achievement metaBase = G("BASE", "Obtain all base game achievements", 6);
	GamerFarm.Core.Achievement aOne = G("A", "Win", 80);
	GamerFarm.Core.Achievement shortOne = G("P100", "Complete 100 parries", 50) with { ProgressMax = 100, ProgressNow = 5 };
	GamerFarm.Core.Achievement addOnOne = G("DLC_X", "Beat the add-on", 30);
	addOnOne.AddOnPart = "?";
	Check("unlock everything metas: 'all other achievements' waits while one stays locked (short of its counter); goes when everything else goes",
		(Metas([metaAll, aOne, shortOne], [metaAll, aOne]) is { Waiting: 1 } m1 && m1.Go.Select(static a => a.Name).SequenceEqual(["A"]))
		&& (Metas([metaAll, aOne], [metaAll, aOne]).Waiting == 0));
	Check("unlock everything metas: two metas don't hold each other; 'all base game' isn't held by an add-on one, 'all' is",
		(Metas([metaAll, metaBase, aOne], [metaAll, metaBase, aOne]).Waiting == 0)
		&& (Metas([metaAll, metaBase, aOne, addOnOne], [metaAll, metaBase, aOne]) is { Waiting: 1 } m2 && m2.Go.Any(static a => a.Name == "BASE") && !m2.Go.Any(static a => a.Name == "ALL")));
	Check("unlock everything metas: unlock-everything and 'cheevo unlock all' both go through it, and say how many waited",
		unlockSrc.Contains("(List<Achievement> locked, int waitingMetas) = Modules.AchievementPacer.WithoutWaitingMetas(set.All, sorted.Candidates);", StringComparison.Ordinal)
		&& commandsSrc.Contains("(chosen, int metas) = AchievementPacer.WithoutWaitingMetas(set.All, sorted.Candidates);", StringComparison.Ordinal)
		&& unlockSrc.Contains("they're for having all the others, and some of those stay locked", StringComparison.Ordinal));

	// ── 'cheevo ... unlock': the pacer's rules, and why not ────────────────────────────────────────────────────────────
	MethodInfo whyNotOne = typeof(GamerFarm.Commands).GetMethod("WhyNotOne", BindingFlags.NonPublic | BindingFlags.Static)!;
	string WhyNot(GamerFarm.Config.BotConfig cfg, List<GamerFarm.Core.Achievement> all, GamerFarm.Core.Achievement one) =>
		whyNotOne.Invoke(null, [new GamerFarm.Core.Bot("why", cfg), SetOf(5, all), one])!.ToString()!;
	GamerFarm.Core.Achievement mpOne = G("MP_WIN", "Win 10 multiplayer matches", 20);
	Check("cheevo unlock: a multiplayer one is refused with the reason when the skip is on, and goes when it's off",
		WhyNot(new GamerFarm.Config.BotConfig { LegitMode = true }, [mpOne, aOne], mpOne).Contains("skips multiplayer achievements", StringComparison.Ordinal)
		&& (WhyNot(new GamerFarm.Config.BotConfig { LegitMode = false }, [mpOne, aOne], mpOne).Length == 0));
	Check("cheevo unlock: short of its counter says where the counter is; a meta with others locked says it waits; a plain one has nothing to say",
		WhyNot(new GamerFarm.Config.BotConfig(), [shortOne, aOne], shortOne).Contains("counter is at 5 of 100", StringComparison.Ordinal)
		&& WhyNot(new GamerFarm.Config.BotConfig(), [metaAll, aOne], metaAll).Contains("is for having the others", StringComparison.Ordinal)
		&& (WhyNot(new GamerFarm.Config.BotConfig(), [metaAll, aOne], aOne).Length == 0));
	Check("cheevo unlock all: sorted by the pacer's rules on the account's own multiplayer skip, with what it left said",
		commandsSrc.Contains("AchievementPacer.Sort(set, dlc, bot.Cfg.AchievementSkipMultiplayer, new HashSet<string>())", StringComparison.Ordinal)
		&& commandsSrc.Contains("if (unlock && (sorted != null) && (WhyNotOne(bot, set, one) is { IsEmpty: false } refusal)) {", StringComparison.Ordinal)
		&& commandsSrc.Contains("sorted.Counters > 0 ? new Said(\"{0} left locked - the game's own counter for them isn't there yet\", sorted.Counters) : default", StringComparison.Ordinal));

	// ── multiplayer words, off real schemas ────────────────────────────────────────────────────────────────────────────
	Check("pacer multiplayer words: also alone - The Forest, Halo's missions or multiplayer games, a campaign mission or a match of multiplayer, PAYDAY 2 on solo",
		!Mp("ACH_VEGAN", "Vegan", "Play through entire game without killing or eating animals. Alone in Single Player or together in Multiplayer.")
		&& !Mp("ACH_KILL_SHARK", "Bite me!", "Kill shark. Alone in Single Player or together in Multiplayer.")
		&& !Mp("1_15_WHERE_AM_I?", "Where Am I?", "Complete 10 missions or multiplayer games.")
		&& !Mp("1_26_YOUR_JOURNEY_BEGINS", "Your Journey Begins", "Complete a campaign mission or a match of multiplayer.")
		&& !Mp("corp_12", "Just Passing Through", "Complete the Hostile Takeover job in stealth within 7 minutes on solo, or 4 minutes on multiplayer, on the OVERKILL difficulty and above without killing any civilians."));
	Check("pacer multiplayer words: a word only where it means other players - not Man versus Machine, the chicken coop, a Master-ranked weapon, an online forum, co-op moves",
		!Mp("MAN_VERSUS_MACHINE", "Man versus Machine", "Alert the enemy helicopter in 'All Ghillied Up' and take it down.")
		&& !Mp("0002", "The Fox's Guidance", "The fox watches over the chicken coop.")
		&& !Mp("WEAPON_MASTER_EQUIP", "Where Does Power Lie, Stalker?", "Get a Master-ranked weapon")
		&& !Mp("FIREASS", "Butthurt", "The ignition of natural gas can cause not only a heated argument on some online forum but also a 20% increase in the flight speed with accelerators.")
		&& !Mp("43_It_Takes", "It Takes Two", "Defeat 3 foes using co-op moves with Oda or Tachibana."));
	Check("pacer multiplayer words: still caught - a co-op player, an online match, ranked matches, coop as play, Versus mode, co-op missions or multiplayer games",
		Mp("ACH_FIRST_RESPONDER", "First Responder", "Revive one co-op player") && Mp("X", "x", "Win an online match") && Mp("X", "x", "Play 10 ranked matches")
		&& Mp("X", "x", "Win a game in coop") && Mp("X", "x", "Reach rank 10 in Versus mode") && Mp("X", "x", "Complete 10 co-op missions or multiplayer games")
		&& Mp("X", "x", "Find 20 intel fragments in Co-op.") && Mp("COOP_WIN", "x", "Win"));

	// ── refusals: only what is about the achievement is parked ─────────────────────────────────────────────────────────
	MethodInfo parkRefusal = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("ParkRefusal", SP)!;
	MethodInfo refusalOf = typeof(GamerFarm.Core.Achievements).GetMethod("RefusalOf", BindingFlags.NonPublic | BindingFlags.Static)!;
	bool Park(GamerFarm.Core.Achievements.Refusal r, bool shared, int daysSinceOk) =>
		(bool) parkRefusal.Invoke(null, [r, shared, daysSinceOk < 0 ? DateTime.MinValue : DateTime.UtcNow.AddDays(-daysSinceOk), DateTime.UtcNow])!;
	GamerFarm.Core.Achievements.Refusal Kind(SteamKit2.EResult e) => (GamerFarm.Core.Achievements.Refusal) refusalOf.Invoke(null, [e])!;
	Check("refusals: what Steam's answer means - AccessDenied/InsufficientPrivilege can't be set; Fail, timeouts and 'not now' are nothing; InvalidParam is an answer",
		(Kind(SteamKit2.EResult.AccessDenied) == GamerFarm.Core.Achievements.Refusal.NotSettable) && (Kind(SteamKit2.EResult.InsufficientPrivilege) == GamerFarm.Core.Achievements.Refusal.NotSettable)
		&& (Kind(SteamKit2.EResult.Fail) == GamerFarm.Core.Achievements.Refusal.Transient) && (Kind(SteamKit2.EResult.Timeout) == GamerFarm.Core.Achievements.Refusal.Transient)
		&& (Kind(SteamKit2.EResult.Busy) == GamerFarm.Core.Achievements.Refusal.Transient) && (Kind(SteamKit2.EResult.InvalidParam) == GamerFarm.Core.Achievements.Refusal.Answered)
		&& (Kind(SteamKit2.EResult.OK) == GamerFarm.Core.Achievements.Refusal.None));
	Check("refusals: parked only when it's about the achievement - can't-set on an owned game, or another write in the game went through this month; never a transient one",
		Park(GamerFarm.Core.Achievements.Refusal.NotSettable, shared: false, -1) && !Park(GamerFarm.Core.Achievements.Refusal.NotSettable, shared: true, -1)
		&& Park(GamerFarm.Core.Achievements.Refusal.NotSettable, shared: true, 3)
		&& !Park(GamerFarm.Core.Achievements.Refusal.Answered, shared: false, -1) && Park(GamerFarm.Core.Achievements.Refusal.Answered, shared: false, 3)
		&& !Park(GamerFarm.Core.Achievements.Refusal.Answered, shared: false, 40) && !Park(GamerFarm.Core.Achievements.Refusal.Answered, shared: true, 3)
		&& !Park(GamerFarm.Core.Achievements.Refusal.Transient, shared: false, 1) && !Park(GamerFarm.Core.Achievements.Refusal.None, shared: false, 1));
	Check("refusals: Steam putting a stat back is read and counts as can't-set; 'Steam only' from refusals ends with the first of them",
		achSrc.Contains("List<uint> putBack = [.. (msg.Body.stats_failed_validation ?? []).Select(static f => f.stat_id)];", StringComparison.Ordinal)
		&& achSrc.Contains(": (false, \"Steam put it back - a client isn't allowed to set it\", 0, Refusal.PutBack);", StringComparison.Ordinal)
		&& pacerSrc.Contains(": (g.Last == Outcome.SteamOnly) && (sorted.Refused > 0) ? refusalEnds", StringComparison.Ordinal)
		&& pacerSrc.Contains("g.RecheckAt = g.Refused.Values.Min() + RefusedFor;", StringComparison.Ordinal)
		&& pacerSrc.Contains("if (ParkRefusal(refusal, shared, g.WroteOkAt, at) || StruckOut(strikes)) {", StringComparison.Ordinal));

	// ── one save switching human mode and the skip together keeps the skip as chosen ──────────────────────────────────
	GamerFarm.Config.BotConfig both = new();
	both.AchievementSkipMultiplayer = false;
	both.LegitMode = true;
	GamerFarm.Config.Settings.ApplyLegitMode(both, wasLegit: false, skipChosen: true);
	GamerFarm.Config.BotConfig bothOff = new() { LegitMode = true };
	bothOff.AchievementSkipMultiplayer = true;
	bothOff.LegitMode = false;
	GamerFarm.Config.Settings.ApplyLegitMode(bothOff, wasLegit: true, skipChosen: true);
	Check("pacer multiplayer setting: one save that turns human mode on and the skip off keeps it off (and the other way round); the dashboard tells it so",
		!both.AchievementSkipMultiplayer && bothOff.AchievementSkipMultiplayer
		&& Src("Web/WebHost.cs").Contains("Settings.ApplyLegitMode(body, current.LegitMode, skipChosen: body.AchievementSkipMultiplayer != current.AchievementSkipMultiplayer);", StringComparison.Ordinal)
		&& File.ReadAllText(Path.Combine(repo, "docs", "settings.md")).Contains("*Skip multiplayer achievements* (follows human mode)", StringComparison.Ordinal));

	// ── hours of the day: a list in the viewer's own clock, the same number underneath ─────────────────────────────────
	string[] hourNames = ["AutoUpdateFromHour", "AutoUpdateUntilHour", "WeeklyReportHour",
		"FarmFromHour", "FarmUntilHour", "SendAroundHour"];
	GamerFarm.Config.SettingDef? HourDef(string n) => GamerFarm.Config.Settings.FindBot(n) ?? GamerFarm.Config.Settings.Global.FirstOrDefault(d => d.Name == n);
	Check("hour settings: every hour of the day is an Hour, not a bare number - and durations stay numbers",
		hourNames.All(n => HourDef(n) is { Kind: GamerFarm.Config.SettingKind.Hour })
		&& (GamerFarm.Config.Settings.FindBot("LateNightExtraHours")?.Kind == GamerFarm.Config.SettingKind.Int)
		&& (GamerFarm.Config.Settings.FindBot("BoostSessionHours")?.Kind == GamerFarm.Config.SettingKind.Int),
		string.Join(",", hourNames.Where(n => HourDef(n)?.Kind != GamerFarm.Config.SettingKind.Hour)));
	int? Hr(string raw) => GamerFarm.Config.Settings.ParseHour(raw);
	Check("hour settings: the console takes a number, 9pm, 9 PM, 12am, 12pm, 9:00pm and 21:00 - and nothing else",
		(Hr("9") == 9) && (Hr("21") == 21) && (Hr("9pm") == 21) && (Hr("9 PM") == 21) && (Hr("12am") == 0) && (Hr("12pm") == 12) && (Hr("9:00pm") == 21)
		&& (Hr("21:00") == 21) && (Hr("09:00") == 9) && (Hr("24:00") == 24) && (Hr("-1") == -1) && (Hr("9a.m.") == 9)
		&& (Hr("13pm") == null) && (Hr("9:30") == null) && (Hr("soon") == null) && (Hr("") == null));
	GamerFarm.Config.BotConfig hourCfg = new();
	string? hourA = GamerFarm.Config.Settings.Apply(hourCfg, GamerFarm.Config.Settings.FindBot("DayStartHour")!, "9pm");
	int dayStart = hourCfg.DayStartHour;
	string? hourB = GamerFarm.Config.Settings.Apply(hourCfg, GamerFarm.Config.Settings.FindBot("DayStartHour")!, "24");
	string? hourC = GamerFarm.Config.Settings.Apply(hourCfg, GamerFarm.Config.Settings.FindBot("FarmUntilHour")!, "24:00");
	string? hourD = GamerFarm.Config.Settings.Apply(hourCfg, GamerFarm.Config.Settings.FindBot("SendAroundHour")!, "-1");
	Check("hour settings: kept as the same 0-23 number (24 and -1 where those mean something), its range still checked",
		(hourA == null) && (dayStart == 21) && (hourB != null) && (hourC == null) && (hourCfg.FarmUntilHour == 24) && (hourD == null) && (hourCfg.SendAroundHour == -1),
		$"{hourA} {dayStart} {hourB} {hourC} {hourD}");
	string appJs = Src("wwwroot/app.js");
	Check("hour settings: the dashboard shows a list of hours - 12-hour labels when the browser's clock is, 09:00 otherwise; the server clamps them like numbers; the e2e test changes and puts them back",
		appJs.Contains("case 'Hour': {", StringComparison.Ordinal) && appJs.Contains("hourClock.twelve = cycle === 'h11' || cycle === 'h12';", StringComparison.Ordinal)
		&& appJs.Contains("if (!twelveHourClock()) return `${String(h).padStart(2, '0')}:00`;", StringComparison.Ordinal)
		&& Src("Web/WebHost.cs").Contains("SettingKind.Int or SettingKind.Hour or SettingKind.Float", StringComparison.Ordinal)
		&& File.ReadAllText(Path.Combine(repo, "tests", "e2e", "dashboard.mjs")).Contains("} else if (kind === 'Hour') {", StringComparison.Ordinal)
		&& File.ReadAllText(Path.Combine(repo, "tests", "e2e", "dashboard.mjs")).Contains("} else if (def.Kind === 'Hour') {", StringComparison.Ordinal));

	// ── How fast is an everyday setting, right under "Earn achievements over time" ──────────────────────────────────
	int earnAt = GamerFarm.Config.Settings.Bot.ToList().FindIndex(static d => d.Name == "UnlockAchievements");
	Check("how fast: shown without Show advanced, directly under 'Earn achievements over time'",
		GamerFarm.Config.Settings.Bot[earnAt + 1] is { Name: "AchievementPace", Advanced: false, Kind: GamerFarm.Config.SettingKind.Choice }
		&& File.ReadAllText(Path.Combine(repo, "docs", "settings.md")).Contains("| Achievements | *Earn achievements over time*, and while it's on *How fast* and *Achievement hunt* |", StringComparison.Ordinal));

	// ── How fast: careful doubles every wait, brisk halves it, normal is as it was ───────────────────────────────────
	MethodInfo paceMinutes = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("PaceMinutes", SP)!;
	MethodInfo repace = typeof(GamerFarm.Modules.AchievementPacer).GetMethod("Repace", SP)!;
	int PaceM(int pace, int m) => (int) paceMinutes.Invoke(null, [pace, m])!;
	DateTime Re(DateTime from, DateTime next, int was, int now) => (DateTime) repace.Invoke(null, [from, next, was, now])!;
	int[] waits = [1, 4, 12, 20, 25, 60, 120, 150];
	Check("how fast: normal leaves every wait exactly; careful doubles, brisk halves (never under a minute) - gaps, play needed, bursts, grind gaps alike",
		waits.All(m => PaceM(1, m) == m) && waits.All(m => PaceM(0, m) == m * 2) && waits.All(m => PaceM(2, m) == Math.Max(1, m / 2))
		&& waits.All(m => PaceM(2, m) >= 1) && (PaceM(0, 20) == 40) && (PaceM(0, 120) == 240) && (PaceM(2, 60) == 30) && (PaceM(2, 150) == 75) && (PaceM(2, 25) == 12)
		&& (PaceM(7, 60) == 60) && (PaceM(-1, 60) == 60));
	DateTime paceT0 = new(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc);
	Check("how fast: changed half way through a wait, the rest of it is re-spaced at once - normal 60 to careful 120, to brisk 30; careful 120 to brisk 30",
		(Re(paceT0, paceT0.AddMinutes(60), 1, 0) == paceT0.AddMinutes(120)) && (Re(paceT0, paceT0.AddMinutes(60), 1, 2) == paceT0.AddMinutes(30))
		&& (Re(paceT0, paceT0.AddMinutes(120), 0, 2) == paceT0.AddMinutes(30)) && (Re(paceT0, paceT0.AddMinutes(60), 1, 1) == paceT0.AddMinutes(60)));
	Check("how fast: applied to the clock gap and the play needed (Due and the status line), re-spaced on the next look - and nowhere near the rarity floor, order rules, counters, holds or the skip",
		pacerSrc.Contains("int playedGate = PlayedGate(prof, onboarding, pace);", StringComparison.Ordinal)
		&& pacerSrc.Contains("int playedGate = PlayedGate(prof, onboarding, Bot.Cfg.AchievementPace);", StringComparison.Ordinal)
		&& pacerSrc.Contains("g.NextAllow = Respaced(g.PacedFrom, g.NextAllow, g.PaceUsed, pace, g.Pulled);", StringComparison.Ordinal)
		&& pacerSrc.Contains("g.NextAllow = DateTime.UtcNow.AddMinutes(Paced(gap));", StringComparison.Ordinal)
		&& pacerSrc.Contains("RepaceIfChanged(each, Bot.Cfg.AchievementPace);", StringComparison.Ordinal) && pacerSrc.Contains("RepaceIfChanged(g, pace);", StringComparison.Ordinal)
		&& pacerSrc.Contains("g.NextAllow = g.PacedFrom.AddMinutes(Paced(FullGap(grind, onboarding, prof)));", StringComparison.Ordinal)
		&& (System.Text.RegularExpressions.Regex.Matches(pacerSrc, @"Cfg\.AchievementPace\b").Count == 6)
		&& (sortGame.GetParameters().All(static p => p.Name != "pace")) && (eligibleOf.GetParameters().All(static p => p.Name != "pace")));

	// 'dlc leave' is kept with the licences among the game's DLC ids - the same whether the map was built in a hurry (a
	// nameless DLC taken as one that may have achievements, so a group of its own) or in full (named a soundtrack, so
	// no group).
	GamerFarm.Core.DlcAchievements.Map hurried = new() {
		App = 50, Dlc = [51, 52, 53, 54], Hurried = true, Groups = [
			new() { App = 51, Ids = [51], Name = "Story", Unsure = GamerFarm.Core.DlcAchievements.Doubt.NoFigures },
			new() { App = 52, Ids = [52], Name = "", Unsure = GamerFarm.Core.DlcAchievements.Doubt.Delisted }]
	};
	GamerFarm.Core.DlcAchievements.Map full = new() {
		App = 50, Dlc = [51, 52, 53, 54], Groups = [new() { App = 51, Ids = [51], Name = "Story", Unsure = GamerFarm.Core.DlcAchievements.Doubt.NoFigures }]
	};
	HashSet<uint> ownsThese = [52, 54, 999];
	string hurriedKey = GamerFarm.Core.DlcAchievements.LicenceKey(hurried, ownsThese.Contains);
	string fullKey = GamerFarm.Core.DlcAchievements.LicenceKey(full, ownsThese.Contains);
	Check("dlc leave key: a map built again (hurried, then in full) keeps the same key",
		(hurriedKey == "52,54") && (fullKey == hurriedKey), $"{hurriedKey} / {fullKey}");
	Check("dlc leave key: a map saved before the DLC list was kept uses its groups' ids", GamerFarm.Core.DlcAchievements.LicenceKey(
		new GamerFarm.Core.DlcAchievements.Map { App = 60, Groups = [new() { App = 61, Ids = [61, 6100] }] }, static id => id == 6100) == "6100");
}
}
